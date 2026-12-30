using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bim.Core;

// P3-95 `validate-change before.json after.json output.json`: the CLI face of the P3-04 localized validation
// (core/Bim.Core/LocalValidation.cs). Oracles, all against real Release CLI processes run from an empty working directory:
//   1. Fixture: three RoomCompiler rooms, each with a door on its south wall and a window on its east wall (the
//      tests/local-validation layout), before at revision 4. For each pair the written file is, byte for byte,
//      UTF-8(JSON {"version":1,"before_sha256","after_sha256","total_elements","affected","revalidated","findings":[{element,
//      code,message}],"local_findings"}) built in process from Compiler.Hash, Compiler.Diff(before, after re-stamped to
//      before.Revision) and LocalValidation.Validate/Merge; the merged findings equal LocalValidation.ValidateAll(after);
//      the stdout line is {"status":"ok"|"findings","output","sha256","findings","revalidated","total"}; exit 0 without
//      findings, 1 with findings. Cases: a clean change (a window moved, after at revision 5), a change that introduces
//      host_extent on a door (revalidated strictly fewer than total), an unchanged pair (affected empty), and a change
//      beside a door that already exceeds its wall (the finding is carried from before, local_findings 0).
//      Determinism: a second run to another path writes the same bytes.
//   2. Refusals, exit 1, one line {"status":"failed","code"[,"detail"]}, nothing written: validate_change_usage (arity),
//      the output codes (output_exists keeps the existing bytes and wins over bad inputs, output_directory_not_found,
//      output_extension_unsupported), input_not_found (detail before/after), validate_change_project_invalid (malformed
//      JSON, not a Project, null elements, a lone surrogate; detail before/after), invalid_ir (detail "<which>: <code>
//      <id>" of the first Compiler.Validate issue), validate_change_project_mismatch, validate_change_revision_regressed.
//   3. Static: Program.cs dispatches the verb right after validate; the command reads only through BoundedInput, writes
//      only through GltfExporter.WriteNew, and names no pipe, store or Revit transport.
internal static class ValidateChangeTests
{
    public static void Run(string root, string work, string dotnet, string cliDll, Action<bool, string, string> check)
    {
        var scratch = Path.Combine(work, "validate-change");
        Directory.CreateDirectory(scratch);
        void Check(bool condition, string name, string detail = "") => check(condition, "validate-change: " + name, detail);
        try { Checks(root, scratch, dotnet, cliDll, Check); }
        catch (Exception error) { Check(false, "oracle threw", error.GetType().Name + ": " + error.Message); }
    }

    static void Checks(string root, string scratch, string dotnet, string cliDll, Action<bool, string, string> report)
    {
        void Check(bool condition, string name, string detail = "") => report(condition, name, detail);
        var fixtures = Path.Combine(scratch, "fixtures");
        var outputs = Path.Combine(scratch, "outputs");
        var cwd = Path.Combine(scratch, "cwd");
        Directory.CreateDirectory(fixtures);
        Directory.CreateDirectory(outputs);
        Directory.CreateDirectory(cwd);
        (int Exit, string Raw, string Err) Cli(params string[] arguments)
        {
            var start = new ProcessStartInfo(dotnet)
            {
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
                StandardOutputEncoding = new UTF8Encoding(false), WorkingDirectory = cwd,
            };
            start.ArgumentList.Add(cliDll);
            start.ArgumentList.Add("validate-change");
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("CLI process did not start: " + dotnet);
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(120000)) { process.Kill(true); return (-1, "<timed out>", ""); }
            process.WaitForExit();
            return (process.ExitCode, stdout.Result, stderr.Result.ReplaceLineEndings(" ").Trim());
        }
        static string Line(string raw) => raw.TrimEnd('\n').TrimEnd('\r');
        static string R((int Exit, string Raw, string Err) r) => "exit " + r.Exit + " " + Line(r.Raw) + (r.Err.Length > 0 ? " stderr " + r.Err : "");
        var counter = 0;
        string Fixture(string name, string text) { var path = Path.Combine(fixtures, (++counter) + "-" + name); File.WriteAllText(path, text); return path; }
        string Save(string name, Project project) => Fixture(name, JsonSerializer.Serialize(project));
        string Out(string name) => Path.Combine(outputs, name);

        // The fixture (tests/local-validation layout, every door fitting its wall).
        var provenance = new Provenance("validate-change-tests", "unit");
        Guid Id(string name) => new(SHA256.HashData(Encoding.UTF8.GetBytes("validate-change:" + name)).Take(16).ToArray());
        var projectId = Id("project");
        Guid RoomOf(int room) => Id("room" + room);
        Guid Role(int room, string role) => RoomCompiler.Id(RoomOf(room), role);
        Guid Door(int room) => Id("door" + room);
        Guid Window(int room) => Id("window" + room);
        Project Build(int revision)
        {
            var elements = new List<Element>();
            for (var room = 0; room < 3; room++)
            {
                elements.AddRange(RoomCompiler.Compile(projectId, 0, new RoomIntent(RoomOf(room), 4, 3, 2.8, 0.2, room * 10, 0, "m", provenance)).Elements);
                elements.Add(new(Door(room), "door", new[] { 1.0, 0.9 }, new[] { Role(room, "south"), Role(room, "level") }, provenance));
                elements.Add(new(Window(room), "window", new[] { 0.5, 1.2 }, new[] { Role(room, "east"), Role(room, "level") }, provenance));
            }
            return new(projectId, revision, elements.ToArray());
        }
        Project Replace(Project project, Guid id, double[] geometry) =>
            project with { Elements = project.Elements.Select(element => element.Id == id ? element with { GeometryMetres = geometry } : element).ToArray() };

        var before = Build(4);
        Check(LocalValidation.ValidateAll(before).Length == 0, "fixture: the base project has no finding", string.Join(";", LocalValidation.ValidateAll(before).Select(i => i.Code)));
        var beforePath = Save("before.json", before);

        static string Hex(Guid id) => id.ToString("D");
        byte[] ExpectedBytes(Project b, Project a)
        {
            var stamped = a with { Revision = b.Revision };
            var plan = Compiler.Diff(b, stamped);
            var local = LocalValidation.Validate(b, stamped, plan);
            var merged = LocalValidation.Merge(LocalValidation.ValidateAll(b), local);
            var document = JsonSerializer.Serialize(new
            {
                version = 1,
                before_sha256 = Compiler.Hash(b),
                after_sha256 = Compiler.Hash(a),
                total_elements = local.TotalElements,
                affected = local.Affected.Select(Hex).ToArray(),
                revalidated = local.Revalidated.Select(Hex).ToArray(),
                findings = merged.Select(issue => new { element = Hex(issue.Id!.Value), code = issue.Code, message = issue.Message }).ToArray(),
                local_findings = local.Findings.Length,
            });
            return new UTF8Encoding(false).GetBytes(document);
        }
        string SuccessLine(string output, byte[] bytes, int findings, int revalidated, int total) => JsonSerializer.Serialize(new
        {
            status = findings == 0 ? "ok" : "findings", output, sha256 = Convert.ToHexString(SHA256.HashData(bytes)), findings, revalidated, total,
        });
        JsonObject? Parse(byte[] bytes) { try { return JsonNode.Parse(bytes) as JsonObject; } catch (JsonException) { return null; } }

        // One accepted pair: the file bytes, the line, the exit code, the merge equals ValidateAll(after).
        JsonObject? Accepted(string name, Project b, Project a, string output, Func<JsonObject, bool> extra, string extraName)
        {
            var bPath = ReferenceEquals(b, before) ? beforePath : Save(name + "-before.json", b);
            var aPath = Save(name + "-after.json", a);
            var expected = ExpectedBytes(b, a);
            var full = LocalValidation.ValidateAll(a);
            var result = Cli(bPath, aPath, output);
            var written = File.Exists(output) ? File.ReadAllBytes(output) : Array.Empty<byte>();
            Check(written.SequenceEqual(expected), name + ": the written file is the in-process localized validation, byte for byte",
                R(result) + " written " + Encoding.UTF8.GetString(written) + " expected " + Encoding.UTF8.GetString(expected));
            var parsed = Parse(written);
            var findings = parsed?["findings"] as JsonArray;
            var revalidated = parsed?["revalidated"] as JsonArray;
            var merged = findings?.Select(f => new ValidationIssue(f!["code"]!.GetValue<string>(), Guid.Parse(f["element"]!.GetValue<string>()), f["message"]!.GetValue<string>())).ToArray();
            Check(merged is not null && merged.SequenceEqual(full), name + ": the merged findings equal LocalValidation.ValidateAll(after)",
                string.Join(";", full.Select(i => i.Code + "@" + i.Id)));
            Check(parsed is not null && Line(result.Raw) == SuccessLine(output, written, full.Length, revalidated!.Count, a.Elements.Length) && !Line(result.Raw).Contains('\n')
                && result.Exit == (full.Length == 0 ? 0 : 1) && result.Err.Length == 0,
                name + ": one stdout line {status,output,sha256,findings,revalidated,total}, exit " + (full.Length == 0 ? 0 : 1), R(result));
            Check(parsed is not null && extra(parsed), name + ": " + extraName, parsed?.ToJsonString() ?? "<not JSON>");
            return parsed;
        }

        // 1a. A clean change: a window moved, after committed at revision 5.
        var moved = Replace(before, Window(0), new[] { 0.6, 1.2 }) with { Revision = 5 };
        var cleanPath = Out("clean.json");
        Accepted("clean change", before, moved, cleanPath,
            p => p["findings"]!.AsArray().Count == 0 && p["affected"]!.AsArray().Select(n => n!.GetValue<string>()).Contains(Hex(Window(0)))
                && p["revalidated"]!.AsArray().Count < p["total_elements"]!.GetValue<int>(),
            "no findings; the moved window is affected; fewer elements revalidated than total");
        // Determinism.
        var cleanBytes = File.Exists(cleanPath) ? File.ReadAllBytes(cleanPath) : Array.Empty<byte>();
        var againPath = Out("clean-again.json");
        var again = Cli(beforePath, Save("moved-again.json", moved), againPath);
        Check(again.Exit == 0 && File.Exists(againPath) && File.ReadAllBytes(againPath).SequenceEqual(cleanBytes) && cleanBytes.Length > 0
            && Line(again.Raw) == SuccessLine(againPath, cleanBytes, 0, Parse(cleanBytes)?["revalidated"]?.AsArray().Count ?? -1, moved.Elements.Length),
            "a second run of the same pair to another path writes the same bytes and the same sha256", R(again));

        // 1b. A change that introduces host_extent on a door.
        var tooWide = Replace(before, Door(2), new[] { 3.5, 0.9 }) with { Revision = 5 };
        Accepted("host_extent change", before, tooWide, Out("extent.json"),
            p => p["findings"]!.AsArray().Any(f => f!["code"]!.GetValue<string>() == LocalValidation.HostExtent && f["element"]!.GetValue<string>() == Hex(Door(2)))
                && p["local_findings"]!.GetValue<int>() == 1
                && p["revalidated"]!.AsArray().Count > 0 && p["revalidated"]!.AsArray().Count < p["total_elements"]!.GetValue<int>(),
            "host_extent on the door; one local finding; revalidated strictly fewer than total");

        // 1c. An unchanged pair.
        Accepted("unchanged pair", before, before, Out("unchanged.json"),
            p => p["affected"]!.AsArray().Count == 0 && p["revalidated"]!.AsArray().Count == 0 && p["local_findings"]!.GetValue<int>() == 0
                && p["before_sha256"]!.GetValue<string>() == p["after_sha256"]!.GetValue<string>(),
            "affected and revalidated empty; the two hashes are equal");

        // 1d. A finding already in before, unrelated change elsewhere: carried by the merge, not revalidated.
        var broken = Replace(before, Door(1), new[] { 3.5, 0.9 });
        var brokenMoved = Replace(broken, Window(0), new[] { 0.6, 1.2 }) with { Revision = 6 };
        Accepted("carried finding", broken, brokenMoved, Out("carried.json"),
            p => p["local_findings"]!.GetValue<int>() == 0 && p["findings"]!.AsArray().Count == 1
                && !p["revalidated"]!.AsArray().Select(n => n!.GetValue<string>()).Contains(Hex(Door(1))),
            "the door finding of before is carried; no local finding; the door is not revalidated");

        // 2. Refusals: one line, exit 1, nothing written.
        void Refused(string name, string code, string? detail, params string[] arguments)
        {
            var entries = Directory.GetFileSystemEntries(outputs).Length;
            var result = Cli(arguments);
            JsonObject? parsed = null;
            try { parsed = JsonNode.Parse(Line(result.Raw)) as JsonObject; } catch (JsonException) { }
            var keys = parsed is null ? "" : string.Join(",", parsed.Select(pair => pair.Key));
            var detailOk = detail is null ? keys == "status,code" : keys == "status,code,detail" && parsed!["detail"]?.GetValue<string>() == detail;
            Check(result.Exit == 1 && !Line(result.Raw).Contains('\n') && parsed is not null && parsed["status"]?.GetValue<string>() == "failed"
                && parsed["code"]?.GetValue<string>() == code && detailOk && Directory.GetFileSystemEntries(outputs).Length == entries && result.Err.Length == 0,
                name + " is refused with " + code + (detail is null ? "" : " (" + detail + ")") + " and writes nothing", R(result));
        }
        const string Usage = "usage: validate-change before.json after.json output.json (output.json: a new file, never overwritten)";
        var movedPath = Save("moved.json", moved);
        Refused("no arguments", "validate_change_usage", Usage);
        Refused("two arguments", "validate_change_usage", Usage, beforePath, movedPath);
        Refused("four arguments", "validate_change_usage", Usage, beforePath, movedPath, Out("x.json"), Out("y.json"));

        var malformed = Fixture("malformed.json", "{");
        Refused("an existing output (before bad inputs)", "output_exists", null, malformed, malformed, cleanPath);
        Check(File.ReadAllBytes(cleanPath).SequenceEqual(cleanBytes), "the existing output keeps its bytes");
        Refused("a missing output parent", "output_directory_not_found", null, beforePath, movedPath, Path.Combine(outputs, "absent", "r.json"));
        Check(!Directory.Exists(Path.Combine(outputs, "absent")), "the missing output parent is not created");
        Refused("a non-.json output", "output_extension_unsupported", null, beforePath, movedPath, Out("r.txt"));
        Refused("a missing before file", "input_not_found", "before", Path.Combine(fixtures, "absent.json"), movedPath, Out("a.json"));
        Refused("a missing after file", "input_not_found", "after", beforePath, Path.Combine(fixtures, "absent.json"), Out("b.json"));

        Refused("a malformed before", "validate_change_project_invalid", "before", malformed, movedPath, Out("c.json"));
        Refused("a malformed after", "validate_change_project_invalid", "after", beforePath, malformed, Out("d.json"));
        Refused("an after that is not a Project", "validate_change_project_invalid", "after", beforePath, Fixture("array.json", "[1,2,3]"), Out("e.json"));
        Refused("an after with null elements", "validate_change_project_invalid", "after", beforePath,
            Fixture("null-elements.json", "{\"Id\":\"" + Hex(projectId) + "\",\"Revision\":5,\"Elements\":null}"), Out("f.json"));
        var movedText = JsonSerializer.Serialize(moved);
        Refused("an after with a lone surrogate", "validate_change_project_invalid", "after", beforePath,
            Fixture("surrogate.json", movedText.Replace("validate-change-tests", "validate \\ud800 tests", StringComparison.Ordinal)), Out("g.json"));

        var dangling = before with { Elements = before.Elements.Select(e => e.Id == Door(0) ? e with { Dependencies = new[] { Id("nowhere") } } : e).ToArray() };
        var firstIssue = Compiler.Validate(dangling)[0];
        Refused("a before failing Compiler.Validate", "invalid_ir", "before: " + firstIssue.Code + " " + Hex(firstIssue.Id!.Value), Save("dangling-before.json", dangling), movedPath, Out("h.json"));
        Refused("an after failing Compiler.Validate", "invalid_ir", "after: " + firstIssue.Code + " " + Hex(firstIssue.Id!.Value), beforePath, Save("dangling-after.json", dangling with { Revision = 5 }), Out("i.json"));
        Refused("different project ids", "validate_change_project_mismatch", null, beforePath, Save("other.json", moved with { Id = Id("other") }), Out("j.json"));
        Refused("an after revision before the before revision", "validate_change_revision_regressed", null, beforePath, Save("older.json", moved with { Revision = 3 }), Out("k.json"));

        Check(Directory.GetFileSystemEntries(cwd).Length == 0, "the working directory gets no new file");
        Check(Directory.GetFileSystemEntries(outputs).Select(entry => Path.GetFileName(entry)).Order(StringComparer.Ordinal)
                .SequenceEqual(new[] { "carried.json", "clean-again.json", "clean.json", "extent.json", "unchanged.json" }, StringComparer.Ordinal),
            "only the five accepted runs wrote files", string.Join(",", Directory.GetFileSystemEntries(outputs).Select(entry => Path.GetFileName(entry))));

        // 3. Static.
        var program = File.ReadAllText(Path.Combine(root, "interfaces", "cli", "Program.cs")).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var validateAt = Array.FindIndex(program, line => line.StartsWith("        case \"validate\":", StringComparison.Ordinal));
        Check(validateAt >= 0 && validateAt + 1 < program.Length && program[validateAt + 1] == "        case \"validate-change\": ValidateChangeCommand.Run(args); break;",
            "Program.cs dispatches validate-change right after validate");
        var commandPath = Path.Combine(root, "interfaces", "cli", "ValidateChangeCommand.cs");
        var command = File.Exists(commandPath) ? File.ReadAllText(commandPath) : "";
        Check(command.Contains("BoundedInput.ReadText(", StringComparison.Ordinal) && command.Contains("LocalValidation.Validate(", StringComparison.Ordinal)
            && command.Contains("LocalValidation.Merge(", StringComparison.Ordinal) && command.Contains("GltfExporter.WriteNew(", StringComparison.Ordinal)
            && new[] { "File.", "Directory.", "FileStream", "ProjectStore", "NamedPipe", "RevitCommandService", "IRevitCommandTransport", "PlanRunner" }
                .All(name => !command.Contains(name, StringComparison.Ordinal)),
            "the command reads through BoundedInput, validates locally, writes only through GltfExporter.WriteNew and names no pipe or store");
    }
}
