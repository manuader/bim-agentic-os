using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Bim.Core;
using Bim.Gltf;

// P8-72 `export-obj project.json output.obj`: BIM-IR to a new Wavefront OBJ text file built from the glTF exporter's
// triangles. Oracles, all against the real Release CLI process; the expected geometry is decoded in process from
// GltfExporter.ExportGltf of the same project (its accessors and its embedded base64 buffer), never from the OBJ writer:
//   1. For examples/after.json, tests/gltf/validator/fixtures/walls.json and .../openings.json: one `o` and one `g` line
//      "<kind>_<id>" per glTF mesh, in mesh order; each group's vertex and face counts equal the mesh's POSITION count and
//      index count / 3; every `v` equals the glTF float32 position (within 1e-8 m); every `f` is the glTF triangle shifted
//      by the vertices of earlier groups plus 1, so every index is in [1, vertex count]. No other line kinds than '#',
//      o, g, v, f; "\n" only, final newline, UTF-8 without BOM.
//   2. stdout is one line {"status":"succeeded","format":"obj","output","bytes","sha256","elements","groups","vertices",
//      "faces"} matching the file bytes and the glTF totals; a second run to a new path writes identical bytes.
//   3. Refusals, exit 1, one {"status":"failed","code"[,"detail"]} line and no file written: wrong argument count (usage),
//      .glb/.OBJX/no extension (output_extension_unsupported), an existing file (left untouched) or directory
//      (output_exists), a missing parent (output_directory_not_found), malformed JSON (bim_ir_json_invalid), JSON null
//      (bim_ir_invalid, detail "project is null", the exporter's), an over-cap input (input_too_large), a missing input (input_not_found) and an exporter refusal
//      (the in-process GltfExportException code and detail).
//   4. Static: Program.cs dispatches the verb on the line right after export-gltf; the command reads through BoundedInput.
//   5. P8-74 `--z-up` (last argument only): for the same three projects the file has the default's lines except the
//      second comment line ("...; units m; up Z (BIM x, y, z)") and the `v` lines; vertex and face counts, o/g and f lines
//      are equal, and every `v x y z` equals the default's `v x' y' z'` as BIM-native x = x', y = -z', z = y' (never
//      "-0"); the default bytes equal ObjExporter.Export in process; stdout is the default line plus a final "up":"z".
//      Refused with the usage: a repeated --z-up, an unknown option, --z-up before or between the paths, a case variant.
internal static class ObjExportTests
{
    const string Usage = "usage: export-obj project.json output.obj [--z-up]";

    public static void Run(string root, string work, string dotnet, string cliDll, byte[] overCap, Action<bool, string, string> check)
    {
        var scratch = Path.Combine(work, "export-obj");
        Directory.CreateDirectory(scratch);
        void Check(bool condition, string name, string detail = "") => check(condition, "export-obj: " + name, detail);
        try { Checks(root, scratch, dotnet, cliDll, overCap, Check); }
        catch (Exception error) { Check(false, "oracle threw", error.GetType().Name + ": " + error.Message); }
    }

    sealed record Mesh(string Name, float[] Positions, uint[] Indices);

    // The glTF meshes of a project, decoded from the .gltf text: names, POSITION floats and triangle indices.
    static List<Mesh> GltfMeshes(Project project)
    {
        using var doc = JsonDocument.Parse(GltfExporter.ExportGltf(project));
        var rootElement = doc.RootElement;
        var meshes = new List<Mesh>();
        if (!rootElement.TryGetProperty("meshes", out var meshArray)) return meshes;
        var uri = rootElement.GetProperty("buffers")[0].GetProperty("uri").GetString()!;
        var bin = Convert.FromBase64String(uri[(uri.IndexOf(',') + 1)..]);
        var accessors = rootElement.GetProperty("accessors");
        var views = rootElement.GetProperty("bufferViews");
        int Offset(JsonElement accessor) => views[accessor.GetProperty("bufferView").GetInt32()].GetProperty("byteOffset").GetInt32() + accessor.GetProperty("byteOffset").GetInt32();
        foreach (var mesh in meshArray.EnumerateArray())
        {
            var primitive = mesh.GetProperty("primitives")[0];
            var position = accessors[primitive.GetProperty("attributes").GetProperty("POSITION").GetInt32()];
            var index = accessors[primitive.GetProperty("indices").GetInt32()];
            var positions = new float[position.GetProperty("count").GetInt32() * 3];
            for (int i = 0, at = Offset(position); i < positions.Length; i++, at += 4) positions[i] = BinaryPrimitives.ReadSingleLittleEndian(bin.AsSpan(at));
            var indices = new uint[index.GetProperty("count").GetInt32()];
            for (int i = 0, at = Offset(index); i < indices.Length; i++, at += 4) indices[i] = BinaryPrimitives.ReadUInt32LittleEndian(bin.AsSpan(at));
            meshes.Add(new Mesh(mesh.GetProperty("name").GetString()!.Replace(' ', '_'), positions, indices));
        }
        return meshes;
    }

    // Compares the OBJ text with the glTF meshes; returns "" when they agree, else the first difference.
    static string Compare(string text, List<Mesh> meshes)
    {
        if (text.Contains('\r')) return "carriage return in output";
        if (!text.EndsWith('\n')) return "no final newline";
        var lines = text[..^1].Split('\n');
        var mi = -1; var vertexBase = 0; int seenV = 0, seenF = 0, total = meshes.Sum(m => m.Positions.Length / 3);
        for (var n = 0; n < lines.Length; n++)
        {
            var line = lines[n];
            var parts = line.Split(' ');
            string Where() => "line " + (n + 1).ToString(CultureInfo.InvariantCulture) + " '" + line + "'";
            switch (parts[0])
            {
                case "#": continue;
                case "o":
                    if (mi >= 0) { if (seenV != meshes[mi].Positions.Length / 3 || seenF != meshes[mi].Indices.Length / 3) return "group " + meshes[mi].Name + " has " + seenV + " v / " + seenF + " f"; vertexBase += seenV; }
                    mi++; seenV = 0; seenF = 0;
                    if (mi >= meshes.Count || parts.Length != 2 || parts[1] != meshes[mi].Name) return "unexpected object " + Where();
                    if (n + 1 >= lines.Length || lines[n + 1] != "g " + meshes[mi].Name) return "o not followed by its g, " + Where();
                    n++;
                    continue;
                case "v":
                {
                    if (mi < 0 || parts.Length != 4 || seenV * 3 >= meshes[mi].Positions.Length) return "unexpected vertex " + Where();
                    for (var c = 0; c < 3; c++)
                    {
                        if (!double.TryParse(parts[c + 1], NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)) return "bad number " + Where();
                        if (Math.Abs(value - meshes[mi].Positions[seenV * 3 + c]) > 1e-8) return "vertex differs from glTF " + Where();
                        if (parts[c + 1] == "-0") return "negative zero " + Where();
                    }
                    seenV++;
                    continue;
                }
                case "f":
                {
                    if (mi < 0 || parts.Length != 4 || seenF * 3 >= meshes[mi].Indices.Length) return "unexpected face " + Where();
                    for (var c = 0; c < 3; c++)
                    {
                        if (!long.TryParse(parts[c + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var value)) return "bad index " + Where();
                        if (value < 1 || value > total) return "index out of range " + Where();
                        if (value != vertexBase + meshes[mi].Indices[seenF * 3 + c] + 1) return "face differs from glTF " + Where();
                    }
                    seenF++;
                    continue;
                }
                default: return "unexpected line kind " + Where();
            }
        }
        if (mi >= 0 && (seenV != meshes[mi].Positions.Length / 3 || seenF != meshes[mi].Indices.Length / 3)) return "last group " + meshes[mi].Name + " has " + seenV + " v / " + seenF + " f";
        if (mi + 1 != meshes.Count) return "groups " + (mi + 1) + " != meshes " + meshes.Count;
        return "";
    }

    // P8-74: compares a --z-up OBJ text with the default OBJ text of the same project; "" when they agree, else the first
    // difference.
    static string CompareZUp(string zUp, string baseline)
    {
        var z = zUp.Split('\n');
        var b = baseline.Split('\n');
        if (z.Length != b.Length) return "line count " + z.Length + " != default " + b.Length;
        if (b.Length < 2 || !b[1].EndsWith("; units m; up Y (BIM x, y, z -> x, z, -y)", StringComparison.Ordinal)) return "default second line unexpected: " + (b.Length > 1 ? b[1] : "");
        var second = b[1][..^"; units m; up Y (BIM x, y, z -> x, z, -y)".Length] + "; units m; up Z (BIM x, y, z)";
        if (z[1] != second) return "second line '" + z[1] + "' != '" + second + "'";
        int vertices = 0, faces = 0;
        for (var n = 0; n < b.Length; n++)
        {
            if (n == 1) continue;
            if (!b[n].StartsWith("v ", StringComparison.Ordinal))
            {
                if (z[n] != b[n]) return "line " + (n + 1) + " '" + z[n] + "' != default '" + b[n] + "'";
                if (b[n].StartsWith("f ", StringComparison.Ordinal)) faces++;
                continue;
            }
            var zp = z[n].Split(' ');
            var bp = b[n].Split(' ');
            if (zp.Length != 4 || zp[0] != "v" || bp.Length != 4) return "line " + (n + 1) + " '" + z[n] + "' is not a vertex like the default";
            if (zp.Skip(1).Any(p => p == "-0")) return "line " + (n + 1) + " has -0";
            double P(string text) => double.Parse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
            if (!(P(zp[1]) == P(bp[1]) && P(zp[2]) == -P(bp[3]) && P(zp[3]) == P(bp[2]))) return "line " + (n + 1) + " '" + z[n] + "' is not default '" + b[n] + "' in BIM Z-up";
            vertices++;
        }
        return vertices > 0 && faces > 0 ? "" : "no vertices or faces compared";
    }

    static void Checks(string root, string scratch, string dotnet, string cliDll, byte[] overCap, Action<bool, string, string> report)
    {
        void Check(bool condition, string name, string detail = "") => report(condition, name, detail);
        (int Exit, string Out, string Err) Cli(params string[] arguments)
        {
            var start = new ProcessStartInfo(dotnet) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = new UTF8Encoding(false) };
            start.ArgumentList.Add(cliDll);
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("CLI process did not start: " + dotnet);
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(120000)) { process.Kill(true); return (-1, "<timed out>", ""); }
            process.WaitForExit();
            var text = stdout.Result;
            if (text.EndsWith('\n')) text = text[..^1];
            if (text.EndsWith('\r')) text = text[..^1];
            return (process.ExitCode, text, stderr.Result.ReplaceLineEndings(" ").Trim());
        }
        static string D((int Exit, string Out, string Err) r) => "exit " + r.Exit.ToString(CultureInfo.InvariantCulture) + " " + (r.Out.Length > 600 ? r.Out[..600] + "..." : r.Out) + (r.Err.Length > 0 ? " stderr " + r.Err : "");
        var counter = 0;
        string Next(string name) => Path.Combine(scratch, (++counter).ToString(CultureInfo.InvariantCulture) + "-" + name);
        string Input(string name, string content) { var path = Next(name); File.WriteAllText(path, content, new UTF8Encoding(false)); return path; }
        string[] Listing() => Directory.GetFileSystemEntries(scratch).Order(StringComparer.Ordinal).ToArray();
        static string Envelope(string code, string? detail) =>
            detail is null ? JsonSerializer.Serialize(new { status = "failed", code }) : JsonSerializer.Serialize(new { status = "failed", code, detail });
        void ExpectFailure(string name, string code, string? detail, params string[] arguments)
        {
            var before = Listing();
            var result = Cli(arguments);
            Check(result.Exit == 1 && result.Out == Envelope(code, detail), name + " -> " + Envelope(code, detail), D(result));
            Check(Listing().SequenceEqual(before), name + ": nothing is written", string.Join(",", Listing().Except(before)));
        }

        // 1-2. Success on three projects.
        var fixtures = new[]
        {
            Path.Combine(root, "examples", "after.json"),
            Path.Combine(root, "tests", "gltf", "validator", "fixtures", "walls.json"),
            Path.Combine(root, "tests", "gltf", "validator", "fixtures", "openings.json"),
        };
        foreach (var fixture in fixtures)
        {
            var label = Path.GetFileName(fixture);
            var project = JsonSerializer.Deserialize<Project>(File.ReadAllText(fixture))!;
            var meshes = GltfMeshes(project);
            Check(meshes.Count > 0, label + ": the glTF export has at least one mesh (fixture sanity)", meshes.Count.ToString(CultureInfo.InvariantCulture));
            int vertices = meshes.Sum(m => m.Positions.Length / 3), faces = meshes.Sum(m => m.Indices.Length / 3);
            var first = Next(Path.ChangeExtension(label, ".obj"));
            var run = Cli("export-obj", fixture, first);
            var bytes = File.Exists(first) ? File.ReadAllBytes(first) : [];
            var expected = JsonSerializer.Serialize(new
            {
                status = "succeeded", format = "obj", output = first, bytes = (long)bytes.Length, sha256 = Convert.ToHexString(SHA256.HashData(bytes)),
                elements = project.Elements.Length, groups = meshes.Count, vertices, faces,
            });
            Check(run.Exit == 0 && run.Out == expected, label + ": one succeeded line with the file's bytes, sha256 and the glTF counts", D(run) + " expected " + expected);
            Check(bytes.Length > 0 && !(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), label + ": UTF-8 without BOM", bytes.Length.ToString(CultureInfo.InvariantCulture));
            var problem = bytes.Length > 0 ? Compare(new UTF8Encoding(false, true).GetString(bytes), meshes) : "no output file";
            Check(problem == "", label + ": one o/g group per glTF mesh with its exact vertices and in-range triangles", problem);
            var second = Next(Path.ChangeExtension(label, ".obj"));
            var rerun = Cli("export-obj", fixture, second);
            Check(rerun.Exit == 0 && File.Exists(second) && bytes.Length > 0 && File.ReadAllBytes(second).SequenceEqual(bytes), label + ": a second run writes identical bytes", D(rerun));
            // 5. P8-74 --z-up.
            Check(bytes.Length > 0 && ObjExporter.Export(project).Bytes.SequenceEqual(bytes), label + ": the default file equals ObjExporter.Export in process (default unchanged by --z-up)");
            var zPath = Next(Path.ChangeExtension(label, ".zup.obj"));
            var zRun = Cli("export-obj", fixture, zPath, "--z-up");
            var zBytes = File.Exists(zPath) ? File.ReadAllBytes(zPath) : [];
            var zExpected = JsonSerializer.Serialize(new
            {
                status = "succeeded", format = "obj", output = zPath, bytes = (long)zBytes.Length, sha256 = Convert.ToHexString(SHA256.HashData(zBytes)),
                elements = project.Elements.Length, groups = meshes.Count, vertices, faces, up = "z",
            });
            Check(zRun.Exit == 0 && zRun.Out == zExpected, label + ": --z-up prints the default line plus \"up\":\"z\"", D(zRun) + " expected " + zExpected);
            var zProblem = zBytes.Length > 0 && bytes.Length > 0 ? CompareZUp(new UTF8Encoding(false, true).GetString(zBytes), new UTF8Encoding(false, true).GetString(bytes)) : "no output file";
            Check(zProblem == "", label + ": --z-up vertices are the default's in BIM Z-up (x, -z', y'), other lines equal but the up comment", zProblem);
        }
        var upper = Next("upper.OBJ");
        var upperRun = Cli("export-obj", fixtures[0], upper);
        Check(upperRun.Exit == 0 && File.Exists(upper), "accepts an upper-case .OBJ extension", D(upperRun));

        // 3. Refusals.
        var input = fixtures[2];
        var fresh = Path.Combine(scratch, "never.obj");
        ExpectFailure("two arguments print the usage", Usage, null, "export-obj", input);
        ExpectFailure("one argument prints the usage", Usage, null, "export-obj");
        ExpectFailure("four arguments print the usage", Usage, null, "export-obj", input, fresh, "extra");
        ExpectFailure("a repeated --z-up prints the usage", Usage, null, "export-obj", input, fresh, "--z-up", "--z-up");
        ExpectFailure("an unknown option prints the usage", Usage, null, "export-obj", input, fresh, "--y-up");
        ExpectFailure("an upper-case --Z-UP prints the usage", Usage, null, "export-obj", input, fresh, "--Z-UP");
        ExpectFailure("--z-up before the paths prints the usage", Usage, null, "export-obj", "--z-up", input, fresh);
        ExpectFailure("--z-up between the paths prints the usage", Usage, null, "export-obj", input, "--z-up", fresh);
        ExpectFailure("--z-up alone after the input prints the usage", Usage, null, "export-obj", input, "--z-up");
        ExpectFailure("refuses a .glb output", "output_extension_unsupported", null, "export-obj", input, Path.Combine(scratch, "model.glb"));
        ExpectFailure("refuses an .objx output", "output_extension_unsupported", null, "export-obj", input, Path.Combine(scratch, "model.objx"));
        ExpectFailure("refuses an output without extension", "output_extension_unsupported", null, "export-obj", input, Path.Combine(scratch, "model"));
        var existing = Next("existing.obj");
        File.WriteAllBytes(existing, [1, 2, 3]);
        ExpectFailure("refuses an existing output file", "output_exists", null, "export-obj", input, existing);
        Check(File.ReadAllBytes(existing).SequenceEqual(new byte[] { 1, 2, 3 }), "leaves an existing output file untouched");
        var directory = Next("dir.obj");
        Directory.CreateDirectory(directory);
        ExpectFailure("refuses an existing directory as output", "output_exists", null, "export-obj", input, directory);
        ExpectFailure("refuses an output in a missing directory", "output_directory_not_found", null, "export-obj", input, Path.Combine(scratch, "no-such-dir", "model.obj"));
        ExpectFailure("refuses an empty output path", "output_path_invalid", null, "export-obj", input, "");
        ExpectFailure("refuses malformed JSON", "bim_ir_json_invalid", null, "export-obj", Input("bad.json", "{\"Id\":"), fresh);
        ExpectFailure("refuses a null project", "bim_ir_invalid", "project is null", "export-obj", Input("null.json", "null"), fresh);
        var big = Next("over-cap.json");
        File.WriteAllBytes(big, overCap);
        ExpectFailure("refuses an over-cap input", "input_too_large", null, "export-obj", big, fresh);
        ExpectFailure("refuses a missing input", "input_not_found", null, "export-obj", Path.Combine(scratch, "missing.json"), fresh);
        var prov = new Provenance("test", "approved");
        Guid level = Guid.Parse("0a000000-0000-4000-8000-000000000001"), wall = Guid.Parse("0b000000-0000-4000-8000-000000000001");
        var overlap = new Project(Guid.Parse("3f0c1d2e-0000-4000-8000-0000000000d1"), 1, [
            new Element(level, "level", [0], [], prov),
            new Element(wall, "wall", [0, 0, 6, 0, 3, 0.2], [level], prov),
            new Element(Guid.Parse("0e000000-0000-4000-8000-000000000001"), "window", [1, 0, 2.5, 0, 1, 1], [level, wall], prov),
            new Element(Guid.Parse("0e000000-0000-4000-8000-000000000002"), "window", [2, 0, 3, 0, 1, 1], [level, wall], prov)]);
        string? code = null, detail = null;
        try { GltfExporter.ExportGltf(overlap); } catch (GltfExportException e) { code = e.Code; detail = e.Detail; }
        Check(code == "gltf_opening_overlap", "fixture: the overlapping windows are refused in process", code ?? "<none>");
        ExpectFailure("reports exporter refusals with the library code and detail", code ?? "gltf_opening_overlap", detail, "export-obj", Input("overlap.json", JsonSerializer.Serialize(overlap)), fresh);
        Check(!File.Exists(fresh), "no refusal created the output path");

        // 4. Static.
        var program = File.ReadAllText(Path.Combine(root, "interfaces", "cli", "Program.cs")).ReplaceLineEndings("\n");
        Check(program.Contains("        case \"export-gltf\": GltfExportCommand.Run(args); break;\n        case \"export-obj\": ObjExportCommand.Run(args); break;\n", StringComparison.Ordinal), "Program.cs dispatches export-obj right after export-gltf");
        var command = Path.Combine(root, "interfaces", "cli", "ObjExportCommand.cs");
        Check(File.Exists(command) && File.ReadAllText(command).Contains("BoundedInput.ReadText", StringComparison.Ordinal), "the command reads its input through BoundedInput");
    }
}
