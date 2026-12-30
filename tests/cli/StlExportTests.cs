using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Bim.Core;
using Bim.Gltf;

// P8-73 `export-stl project.json output.stl`: BIM-IR to a new binary STL file built from the glTF exporter's triangles.
// Oracles, all against the real Release CLI process unless marked in process; the expected geometry is decoded from
// GltfExporter.ExportGltf of the same project (its accessors and embedded base64 buffer) and from the export-obj file of
// the same project, never from the STL writer:
//   1. For examples/after.json, tests/gltf/validator/fixtures/walls.json and .../openings.json: the file is 80 + 4 + 50 * n
//      bytes; the header is the ASCII "bim-agentic-os.stl/1 <project id> r<revision>" padded with spaces to 80 bytes; the
//      little-endian uint32 count n equals the glTF triangle count and the export-obj face count; triangle k's three
//      float32 vertices are bit-equal to the glTF positions of its indices (meshes in order, index order) and within 1e-8 m
//      of the export-obj vertices of face k; its normal is the unit (b - a) x (c - a) recomputed here (within 1e-6, zero
//      only for a degenerate triangle, no -0 components); its uint16 attribute is 0.
//   2. stdout is one line {"status":"succeeded","format":"stl","output","bytes","sha256","elements","groups","triangles"}
//      matching the file bytes and the glTF totals; a second run to a new path writes identical bytes (sha256 equal).
//   3. Refusals, exit 1, one {"status":"failed","code"[,"detail"]} line and no file written: wrong argument count (usage),
//      .obj/.stlx/no extension (output_extension_unsupported), an existing file (left untouched) or directory
//      (output_exists), a missing parent (output_directory_not_found), an empty path (output_path_invalid), malformed JSON
//      (bim_ir_json_invalid), JSON null (bim_ir_invalid, detail "project is null"), an over-cap input (input_too_large), a
//      missing input (input_not_found) and an exporter refusal (the in-process GltfExportException code and detail).
//   4. In process: StlExporter.FacetNormal gives the right-hand unit normal, +0 components, and the zero vector for
//      coincident and collinear vertices.
//   5. Static: Program.cs dispatches the verb on the line right after export-obj; the command reads through BoundedInput.
//   6. P8-74 `--z-up` (last argument only): for the same three projects the file has the default's length, header and
//      count; triangle k's float32 vertex (x, y, z) equals the default's (x', y', z') as BIM-native x = x', y = -z',
//      z = y' (no -0), its normal equals the default's normal rotated the same way (within 1e-6) and the unit
//      (b - a) x (c - a) of its own vertices (winding kept), attributes 0; the default bytes equal StlExporter.Export in
//      process; stdout is the default line plus a final "up":"z". Refused with the usage: a repeated --z-up, an unknown
//      option, --z-up before or between the paths, and a case variant.
internal static class StlExportTests
{
    const string Usage = "usage: export-stl project.json output.stl [--z-up]";

    public static void Run(string root, string work, string dotnet, string cliDll, byte[] overCap, Action<bool, string, string> check)
    {
        var scratch = Path.Combine(work, "export-stl");
        Directory.CreateDirectory(scratch);
        void Check(bool condition, string name, string detail = "") => check(condition, "export-stl: " + name, detail);
        try { Checks(root, scratch, dotnet, cliDll, overCap, Check); }
        catch (Exception error) { Check(false, "oracle threw", error.GetType().Name + ": " + error.Message); }
    }

    sealed record Mesh(float[] Positions, uint[] Indices);

    // The glTF meshes of a project, decoded from the .gltf text: POSITION floats and triangle indices.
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
            meshes.Add(new Mesh(positions, indices));
        }
        return meshes;
    }

    // The faces of an OBJ text as triangles of vertex coordinates (9 doubles each), in file order.
    static List<double[]> ObjFaces(string text)
    {
        var vertices = new List<double[]>();
        var faces = new List<double[]>();
        foreach (var line in text.Split('\n'))
        {
            var parts = line.Split(' ');
            if (parts[0] == "v") vertices.Add(parts.Skip(1).Select(p => double.Parse(p, CultureInfo.InvariantCulture)).ToArray());
            else if (parts[0] == "f") faces.Add(parts.Skip(1).SelectMany(p => vertices[int.Parse(p, CultureInfo.InvariantCulture) - 1]).ToArray());
        }
        return faces;
    }

    static (double X, double Y, double Z, bool Degenerate) ExpectedNormal(float[] t)
    {
        double ux = (double)t[3] - t[0], uy = (double)t[4] - t[1], uz = (double)t[5] - t[2];
        double vx = (double)t[6] - t[0], vy = (double)t[7] - t[1], vz = (double)t[8] - t[2];
        double x = uy * vz - uz * vy, y = uz * vx - ux * vz, z = ux * vy - uy * vx, length = Math.Sqrt(x * x + y * y + z * z);
        return length > 0 ? (x / length, y / length, z / length, false) : (0, 0, 0, true);
    }

    static bool NegativeZero(float value) => value == 0f && float.IsNegative(value);

    // Compares the STL bytes with the glTF meshes and OBJ faces; returns "" when they agree, else the first difference.
    static string Compare(byte[] bytes, Project project, List<Mesh> meshes, List<double[]> objFaces)
    {
        var expectedCount = meshes.Sum(m => m.Indices.Length / 3);
        if (bytes.Length < 84) return "shorter than header and count: " + bytes.Length;
        var header = Encoding.ASCII.GetBytes(("bim-agentic-os.stl/1 " + project.Id.ToString("D") + " r" + project.Revision.ToString(CultureInfo.InvariantCulture)).PadRight(80, ' '));
        if (header.Length != 80 || !bytes.AsSpan(0, 80).SequenceEqual(header)) return "header differs: '" + Encoding.ASCII.GetString(bytes, 0, 80) + "'";
        var count = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(80));
        if (count != expectedCount) return "count " + count + " != glTF triangles " + expectedCount;
        if (count != objFaces.Count) return "count " + count + " != OBJ faces " + objFaces.Count;
        if (bytes.Length != 84 + 50L * count) return "length " + bytes.Length + " != 84 + 50 * " + count;
        var at = 84; var k = 0;
        foreach (var mesh in meshes)
        {
            for (var t = 0; t < mesh.Indices.Length; t += 3, k++)
            {
                var start = at;
                float F(int i) => BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(start + i * 4, 4));
                var vertex = new float[9];
                for (var c = 0; c < 3; c++)
                    for (var d = 0; d < 3; d++)
                    {
                        var expected = mesh.Positions[mesh.Indices[t + c] * 3 + d];
                        vertex[c * 3 + d] = F(3 + c * 3 + d);
                        if (BitConverter.SingleToInt32Bits(vertex[c * 3 + d]) != BitConverter.SingleToInt32Bits(expected)) return "triangle " + k + " vertex " + c + " differs from glTF";
                        if (Math.Abs(vertex[c * 3 + d] - objFaces[k][c * 3 + d]) > 1e-8) return "triangle " + k + " vertex " + c + " differs from OBJ face";
                    }
                var (nx, ny, nz, degenerate) = ExpectedNormal(vertex);
                float gx = F(0), gy = F(1), gz = F(2);
                if (NegativeZero(gx) || NegativeZero(gy) || NegativeZero(gz)) return "triangle " + k + " normal has -0";
                if (Math.Abs(gx - nx) > 1e-6 || Math.Abs(gy - ny) > 1e-6 || Math.Abs(gz - nz) > 1e-6) return "triangle " + k + " normal (" + gx + "," + gy + "," + gz + ") != (" + nx + "," + ny + "," + nz + ")";
                var length = Math.Sqrt((double)gx * gx + (double)gy * gy + (double)gz * gz);
                if (degenerate ? length != 0 : Math.Abs(length - 1) > 1e-6) return "triangle " + k + " normal length " + length;
                if (BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(start + 48, 2)) != 0) return "triangle " + k + " attribute not 0";
                at += 50;
            }
        }
        return "";
    }

    // P8-74: compares a --z-up STL with the default STL of the same project; "" when every vertex is the default's
    // rotated back to BIM Z-up (x, y, z) = (x', -z', y') and every normal matches, else the first difference.
    static string CompareZUp(byte[] zUp, byte[] baseline)
    {
        if (baseline.Length < 84) return "default shorter than header and count";
        if (zUp.Length != baseline.Length) return "length " + zUp.Length + " != default " + baseline.Length;
        if (!zUp.AsSpan(0, 84).SequenceEqual(baseline.AsSpan(0, 84))) return "header or count differs from the default";
        var count = BinaryPrimitives.ReadUInt32LittleEndian(baseline.AsSpan(80));
        if (baseline.Length != 84 + 50L * count) return "default length " + baseline.Length + " != 84 + 50 * " + count;
        for (var k = 0; k < count; k++)
        {
            var start = 84 + 50 * k;
            float Z(int i) => BinaryPrimitives.ReadSingleLittleEndian(zUp.AsSpan(start + i * 4, 4));
            float B(int i) => BinaryPrimitives.ReadSingleLittleEndian(baseline.AsSpan(start + i * 4, 4));
            var vertex = new float[9];
            for (var c = 0; c < 3; c++)
            {
                int o = 3 + c * 3;
                float x = Z(o), y = Z(o + 1), z = Z(o + 2);
                if (NegativeZero(x) || NegativeZero(y) || NegativeZero(z)) return "triangle " + k + " vertex " + c + " has -0";
                if (!(x == B(o) && y == -B(o + 2) && z == B(o + 1))) return "triangle " + k + " vertex " + c + " (" + x + "," + y + "," + z + ") is not the default (" + B(o) + "," + B(o + 1) + "," + B(o + 2) + ") in BIM Z-up";
                vertex[c * 3] = x; vertex[c * 3 + 1] = y; vertex[c * 3 + 2] = z;
            }
            float gx = Z(0), gy = Z(1), gz = Z(2);
            if (NegativeZero(gx) || NegativeZero(gy) || NegativeZero(gz)) return "triangle " + k + " normal has -0";
            if (Math.Abs(gx - B(0)) > 1e-6 || Math.Abs(gy + B(2)) > 1e-6 || Math.Abs(gz - B(1)) > 1e-6) return "triangle " + k + " normal (" + gx + "," + gy + "," + gz + ") is not the default normal rotated";
            var (nx, ny, nz, degenerate) = ExpectedNormal(vertex);
            if (Math.Abs(gx - nx) > 1e-6 || Math.Abs(gy - ny) > 1e-6 || Math.Abs(gz - nz) > 1e-6) return "triangle " + k + " normal is not the winding normal of its vertices";
            var length = Math.Sqrt((double)gx * gx + (double)gy * gy + (double)gz * gz);
            if (degenerate ? length != 0 : Math.Abs(length - 1) > 1e-6) return "triangle " + k + " normal length " + length;
            if (BinaryPrimitives.ReadUInt16LittleEndian(zUp.AsSpan(start + 48, 2)) != 0) return "triangle " + k + " attribute not 0";
        }
        return "";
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
            var triangles = meshes.Sum(m => m.Indices.Length / 3);
            var obj = Next(Path.ChangeExtension(label, ".obj"));
            var objRun = Cli("export-obj", fixture, obj);
            Check(objRun.Exit == 0 && File.Exists(obj), label + ": export-obj of the same project succeeds (reference)", D(objRun));
            var objFaces = File.Exists(obj) ? ObjFaces(File.ReadAllText(obj)) : [];
            var first = Next(Path.ChangeExtension(label, ".stl"));
            var run = Cli("export-stl", fixture, first);
            var bytes = File.Exists(first) ? File.ReadAllBytes(first) : [];
            var expected = JsonSerializer.Serialize(new
            {
                status = "succeeded", format = "stl", output = first, bytes = (long)bytes.Length, sha256 = Convert.ToHexString(SHA256.HashData(bytes)),
                elements = project.Elements.Length, groups = meshes.Count, triangles,
            });
            Check(run.Exit == 0 && run.Out == expected, label + ": one succeeded line with the file's bytes, sha256 and the glTF counts", D(run) + " expected " + expected);
            var problem = bytes.Length > 0 ? Compare(bytes, project, meshes, objFaces) : "no output file";
            Check(problem == "", label + ": header, count, glTF-exact vertices equal to the OBJ faces, winding normals, zero attributes", problem);
            var second = Next(Path.ChangeExtension(label, ".stl"));
            var rerun = Cli("export-stl", fixture, second);
            var again = File.Exists(second) ? File.ReadAllBytes(second) : [];
            Check(rerun.Exit == 0 && bytes.Length > 0 && Convert.ToHexString(SHA256.HashData(again)) == Convert.ToHexString(SHA256.HashData(bytes)) && again.SequenceEqual(bytes),
                label + ": a second run writes identical bytes (sha256 equal)", D(rerun));
            // 6. P8-74 --z-up.
            Check(bytes.Length > 0 && StlExporter.Export(project).Bytes.SequenceEqual(bytes), label + ": the default file equals StlExporter.Export in process (default unchanged by --z-up)");
            var zPath = Next(Path.ChangeExtension(label, ".zup.stl"));
            var zRun = Cli("export-stl", fixture, zPath, "--z-up");
            var zBytes = File.Exists(zPath) ? File.ReadAllBytes(zPath) : [];
            var zExpected = JsonSerializer.Serialize(new
            {
                status = "succeeded", format = "stl", output = zPath, bytes = (long)zBytes.Length, sha256 = Convert.ToHexString(SHA256.HashData(zBytes)),
                elements = project.Elements.Length, groups = meshes.Count, triangles, up = "z",
            });
            Check(zRun.Exit == 0 && zRun.Out == zExpected, label + ": --z-up prints the default line plus \"up\":\"z\"", D(zRun) + " expected " + zExpected);
            var zProblem = zBytes.Length > 0 ? CompareZUp(zBytes, bytes) : "no --z-up output file";
            Check(zProblem == "", label + ": --z-up vertices are the default's in BIM Z-up (x, -z', y'), normals rotated, counts and header equal", zProblem);
        }
        var upper = Next("upper.STL");
        var upperRun = Cli("export-stl", fixtures[0], upper);
        Check(upperRun.Exit == 0 && File.Exists(upper), "accepts an upper-case .STL extension", D(upperRun));

        // 3. Refusals.
        var input = fixtures[2];
        var fresh = Path.Combine(scratch, "never.stl");
        ExpectFailure("two arguments print the usage", Usage, null, "export-stl", input);
        ExpectFailure("one argument prints the usage", Usage, null, "export-stl");
        ExpectFailure("four arguments print the usage", Usage, null, "export-stl", input, fresh, "extra");
        ExpectFailure("a repeated --z-up prints the usage", Usage, null, "export-stl", input, fresh, "--z-up", "--z-up");
        ExpectFailure("an unknown option prints the usage", Usage, null, "export-stl", input, fresh, "--y-up");
        ExpectFailure("an upper-case --Z-UP prints the usage", Usage, null, "export-stl", input, fresh, "--Z-UP");
        ExpectFailure("--z-up before the paths prints the usage", Usage, null, "export-stl", "--z-up", input, fresh);
        ExpectFailure("--z-up between the paths prints the usage", Usage, null, "export-stl", input, "--z-up", fresh);
        ExpectFailure("--z-up alone after the input prints the usage", Usage, null, "export-stl", input, "--z-up");
        ExpectFailure("refuses an .obj output", "output_extension_unsupported", null, "export-stl", input, Path.Combine(scratch, "model.obj"));
        ExpectFailure("refuses an .stlx output", "output_extension_unsupported", null, "export-stl", input, Path.Combine(scratch, "model.stlx"));
        ExpectFailure("refuses an output without extension", "output_extension_unsupported", null, "export-stl", input, Path.Combine(scratch, "model"));
        var existing = Next("existing.stl");
        File.WriteAllBytes(existing, [1, 2, 3]);
        ExpectFailure("refuses an existing output file", "output_exists", null, "export-stl", input, existing);
        Check(File.ReadAllBytes(existing).SequenceEqual(new byte[] { 1, 2, 3 }), "leaves an existing output file untouched");
        var directory = Next("dir.stl");
        Directory.CreateDirectory(directory);
        ExpectFailure("refuses an existing directory as output", "output_exists", null, "export-stl", input, directory);
        ExpectFailure("refuses an output in a missing directory", "output_directory_not_found", null, "export-stl", input, Path.Combine(scratch, "no-such-dir", "model.stl"));
        ExpectFailure("refuses an empty output path", "output_path_invalid", null, "export-stl", input, "");
        ExpectFailure("refuses malformed JSON", "bim_ir_json_invalid", null, "export-stl", Input("bad.json", "{\"Id\":"), fresh);
        ExpectFailure("refuses a null project", "bim_ir_invalid", "project is null", "export-stl", Input("null.json", "null"), fresh);
        var big = Next("over-cap.json");
        File.WriteAllBytes(big, overCap);
        ExpectFailure("refuses an over-cap input", "input_too_large", null, "export-stl", big, fresh);
        ExpectFailure("refuses a missing input", "input_not_found", null, "export-stl", Path.Combine(scratch, "missing.json"), fresh);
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
        ExpectFailure("reports exporter refusals with the library code and detail", code ?? "gltf_opening_overlap", detail, "export-stl", Input("overlap.json", JsonSerializer.Serialize(overlap)), fresh);
        Check(!File.Exists(fresh), "no refusal created the output path");

        // 4. In process: facet normals.
        static bool Bits((float X, float Y, float Z) n, float x, float y, float z) =>
            BitConverter.SingleToInt32Bits(n.X) == BitConverter.SingleToInt32Bits(x) && BitConverter.SingleToInt32Bits(n.Y) == BitConverter.SingleToInt32Bits(y) && BitConverter.SingleToInt32Bits(n.Z) == BitConverter.SingleToInt32Bits(z);
        var up = StlExporter.FacetNormal(0, 0, 0, 1, 0, 0, 0, 1, 0);
        Check(Bits(up, 0f, 0f, 1f), "counter-clockwise winding in the xy plane gives +z with +0 components", up.ToString());
        var down = StlExporter.FacetNormal(0, 0, 0, 0, 1, 0, 1, 0, 0);
        Check(Bits(down, 0f, 0f, -1f), "the reversed winding gives -z with +0 components", down.ToString());
        var scaled = StlExporter.FacetNormal(0, 0, 0, 0, 0, 5, 0, 3, 0);
        Check(Bits(scaled, -1f, 0f, 0f), "the normal is unit length whatever the triangle size", scaled.ToString());
        var collinear = StlExporter.FacetNormal(0, 0, 0, 1, 1, 1, 2, 2, 2);
        Check(Bits(collinear, 0f, 0f, 0f), "collinear vertices give the zero vector", collinear.ToString());
        var coincident = StlExporter.FacetNormal(1, 2, 3, 1, 2, 3, 1, 2, 3);
        Check(Bits(coincident, 0f, 0f, 0f), "coincident vertices give the zero vector", coincident.ToString());

        // 5. Static.
        var program = File.ReadAllText(Path.Combine(root, "interfaces", "cli", "Program.cs")).ReplaceLineEndings("\n");
        Check(program.Contains("        case \"export-obj\": ObjExportCommand.Run(args); break;\n        case \"export-stl\": StlExportCommand.Run(args); break;\n", StringComparison.Ordinal), "Program.cs dispatches export-stl right after export-obj");
        var command = Path.Combine(root, "interfaces", "cli", "StlExportCommand.cs");
        Check(File.Exists(command) && File.ReadAllText(command).Contains("BoundedInput.ReadText", StringComparison.Ordinal), "the command reads its input through BoundedInput");
    }
}
