using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bim.Core;

// P3-94 `plan-commands --project compiled.json --bindings bindings.json --output plan.json`: the read-only CLI face of the
// P3-02 compiler -> command bridge (core/Bim.Core/PlanToCommands.cs, PlanToCommands.Translate(Project, RevitBindings)).
// Oracles, all against real Release CLI processes run from an empty working directory:
//   1. Fixture: the tests/plan-to-commands layout (two levels, three rooms, a door and two windows) compiled with
//      IntentCompiler, its bindings from RevitBindings.FromIntent written in the doc-update bindings file format. The
//      written plan equals UTF-8(PlanToCommands.Translate(compiled, bindings).ToJson()) byte for byte; the success line is
//      {"status":"succeeded","output","steps","preconditions","unsupported","bytes","sha256"} with the in-process counts
//      and the upper-case SHA-256 of the written bytes. A second run to another path writes the same bytes. Unbound
//      window symbol: the plan still writes, its unsupported entries carry PlanToCommandsCodes.SymbolUnbound.
//   2. Refusals, exit 1, one line {"status":"failed","code"[,"detail"]}, nothing written: usage (no arguments, missing
//      --output, duplicate --project, unknown option, flag-shaped value), output_exists (the existing file keeps its
//      bytes), output_directory_not_found, output_extension_unsupported, input_not_found, malformed project and bindings
//      JSON, bindings with an unknown member or a duplicate key, invalid_ir (dangling dependency), and the translation
//      refusals document_path_invalid (detail document.path) and wall_type_binding_duplicate.
//   3. Static: Program.cs dispatches the verb right after diff-intent; the command reads only through BoundedInput, writes
//      only through GltfExporter.WriteNew, and names no pipe, store or Revit transport.
internal static class PlanCommandsTests
{
    public static void Run(string root, string work, string dotnet, string cliDll, Action<bool, string, string> check)
    {
        var scratch = Path.Combine(work, "plan-commands");
        Directory.CreateDirectory(scratch);
        void Check(bool condition, string name, string detail = "") => check(condition, "plan-commands: " + name, detail);
        try { Checks(root, scratch, dotnet, cliDll, Check); }
        catch (Exception error) { Check(false, "oracle threw", error.GetType().Name + ": " + error.Message); }
    }

    static string BindingsJson(RevitBindings bindings, Func<JsonObject, JsonObject>? edit = null)
    {
        var levels = new JsonObject();
        foreach (var pair in bindings.Levels.OrderBy(pair => pair.Key.ToString("D"), StringComparer.Ordinal)) levels[pair.Key.ToString("D")] = pair.Value;
        var types = new JsonArray();
        foreach (var type in bindings.WallTypes) types.Add(new JsonObject { ["thickness_metres"] = type.ThicknessMetres, ["type"] = type.Type });
        var root = new JsonObject
        {
            ["document"] = new JsonObject { ["path"] = bindings.Document.Path, ["unique_id"] = bindings.Document.UniqueId },
            ["levels"] = levels,
            ["wall_types"] = types,
            ["door_symbol"] = bindings.DoorSymbol,
            ["window_symbol"] = bindings.WindowSymbol,
        };
        return (edit?.Invoke(root) ?? root).ToJsonString();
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
            start.ArgumentList.Add("plan-commands");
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

        // The tests/plan-to-commands fixture.
        var provenance = new Provenance("plan-commands-tests", "unit");
        var projectId = Guid.Parse("3d0c8a5e-6f1b-4c2d-9e7a-1b2c3d4e5f60");
        var document = new RevitDocumentRef(@"C:\Repo\.bim\native-runs\p3-94\copy.rvt", "60f91daf-3dd7-4283-a86d-24137b73f3da-0001fd0b");
        IntentRoom Rm(string key, double x, double y, double width, double depth, string level = "l1") => new(key, "Room " + key, level, "std", x, y, width, depth);
        IntentOpening Op(string key, IntentOpeningKind kind, IntentHost host, double offset, double width, double height, double sill) => new(key, kind, host, offset, width, height, sill);
        var intent = new LayoutIntent(LayoutIntent.CurrentVersion, provenance,
            new[] { new IntentLevel("l1", "L1", 0), new IntentLevel("l2", "L2", 3) },
            new[] { new IntentWallType("std", "Generic 200", 0.2, 2.8) },
            new[] { Rm("a", 0, 0, 4, 3), Rm("b", 4, 0, 3, 3), Rm("u", 0, 0, 4, 3, "l2") },
            new[]
            {
                Op("d1", IntentOpeningKind.Door, new IntentSharedWall("b", "a"), 1, 0.9, 2.1, 0),
                Op("w1", IntentOpeningKind.Window, new IntentRoomSide("b", IntentSide.South), 0.5, 1.2, 1.2, 0.9),
                Op("w3", IntentOpeningKind.Window, new IntentRoomSide("a", IntentSide.West), 1, 1, 1.2, 0.9),
            });
        var compiled = IntentCompiler.Compile(projectId, 5, intent);
        var bindings = RevitBindings.FromIntent(projectId, intent, document, "Single-Flush: 0915 x 2134mm", "Fixed: 0915 x 1220mm");
        var projectPath = Path.Combine(fixtures, "compiled.json");
        var bindingsPath = Path.Combine(fixtures, "bindings.json");
        File.WriteAllText(projectPath, JsonSerializer.Serialize(compiled));
        File.WriteAllText(bindingsPath, BindingsJson(bindings));
        string Fixture(string name, string text) { var path = Path.Combine(fixtures, name); File.WriteAllText(path, text); return path; }

        // 1. The written plan is the in-process translation, byte for byte.
        var expected = PlanToCommands.Translate(compiled, bindings);
        var expectedBytes = new UTF8Encoding(false).GetBytes(expected.ToJson());
        string SuccessLine(string output, RevitCommandPlan plan, byte[] bytes) => JsonSerializer.Serialize(new
        {
            status = "succeeded", output, steps = plan.Steps.Count, preconditions = plan.Preconditions.Count, unsupported = plan.Unsupported.Count,
            bytes = bytes.LongLength, sha256 = Convert.ToHexString(SHA256.HashData(bytes)),
        });
        Check(expected.Steps.Count > 0 && expected.Unsupported.Count == 0, "fixture: the in-process translation has steps and nothing unsupported",
            expected.Steps.Count + " steps " + expected.Unsupported.Count + " unsupported");
        var firstPath = Path.Combine(outputs, "plan-1.json");
        var first = Cli("--project", projectPath, "--bindings", bindingsPath, "--output", firstPath);
        var written = File.Exists(firstPath) ? File.ReadAllBytes(firstPath) : Array.Empty<byte>();
        Check(first.Exit == 0 && first.Err.Length == 0 && written.SequenceEqual(expectedBytes),
            "the written plan equals UTF-8(PlanToCommands.Translate(compiled, bindings).ToJson()) byte for byte", R(first) + " bytes " + written.Length + "/" + expectedBytes.Length);
        Check(first.Raw == SuccessLine(firstPath, expected, expectedBytes) + Environment.NewLine,
            "the success line is one JSON line with the output, the step, precondition and unsupported counts, the bytes and the sha256", R(first));
        var secondPath = Path.Combine(outputs, "plan-2.json");
        var second = Cli("--output", secondPath, "--bindings", bindingsPath, "--project", projectPath);
        Check(second.Exit == 0 && File.Exists(secondPath) && File.ReadAllBytes(secondPath).SequenceEqual(written),
            "a second run (options in another order, another output) writes the same bytes", R(second));

        var noWindowBindings = bindings with { WindowSymbol = null };
        var noWindowPath = Fixture("bindings-no-window.json", BindingsJson(noWindowBindings));
        var noWindowExpected = PlanToCommands.Translate(compiled, noWindowBindings);
        var noWindowBytes = new UTF8Encoding(false).GetBytes(noWindowExpected.ToJson());
        var noWindowOut = Path.Combine(outputs, "plan-no-window.json");
        var noWindow = Cli("--project", projectPath, "--bindings", noWindowPath, "--output", noWindowOut);
        Check(noWindowExpected.Unsupported.Count == 2 && noWindowExpected.Unsupported.All(item => item.Code == PlanToCommandsCodes.SymbolUnbound)
            && noWindow.Exit == 0 && Line(noWindow.Raw) == SuccessLine(noWindowOut, noWindowExpected, noWindowBytes)
            && File.Exists(noWindowOut) && File.ReadAllBytes(noWindowOut).SequenceEqual(noWindowBytes),
            "an unbound window symbol still writes the plan; its unsupported entries carry symbol_unbound", R(noWindow));

        // 2. Refusals: one line, exit 1, nothing written.
        void Refused(string name, string code, string? detail, params string[] arguments)
        {
            var before = Directory.GetFileSystemEntries(outputs).Length;
            var result = Cli(arguments);
            JsonObject? parsed = null;
            try { parsed = JsonNode.Parse(Line(result.Raw)) as JsonObject; } catch (JsonException) { }
            var keys = parsed is null ? "" : string.Join(",", parsed.Select(pair => pair.Key));
            var detailOk = detail is null ? keys == "status,code" : keys == "status,code,detail" && (detail == "*" || parsed!["detail"]?.GetValue<string>() == detail);
            Check(result.Exit == 1 && !Line(result.Raw).Contains('\n') && parsed is not null && parsed["status"]?.GetValue<string>() == "failed"
                && parsed["code"]?.GetValue<string>() == code && detailOk && Directory.GetFileSystemEntries(outputs).Length == before,
                name + " is refused with " + code + " and writes nothing", R(result));
        }
        string Out(string name) => Path.Combine(outputs, name);
        Refused("no arguments", "plan_commands_usage", "*");
        Refused("a missing --output", "plan_commands_usage", "*", "--project", projectPath, "--bindings", bindingsPath);
        Refused("a duplicate --project", "plan_commands_usage", "*", "--project", projectPath, "--project", projectPath, "--bindings", bindingsPath, "--output", Out("dup.json"));
        Refused("an unknown option", "plan_commands_usage", "*", "--project", projectPath, "--bindings", bindingsPath, "--output", Out("unknown.json"), "--pipe", "x");
        Refused("a flag-shaped value", "plan_commands_usage", "*", "--project", "--bindings", bindingsPath, "--output", Out("flag.json"));
        Refused("a positional argument", "plan_commands_usage", "*", projectPath, "--bindings", bindingsPath, "--output", Out("positional.json"));

        Refused("an existing output", "output_exists", null, "--project", projectPath, "--bindings", bindingsPath, "--output", firstPath);
        Check(File.ReadAllBytes(firstPath).SequenceEqual(written), "the existing output keeps its bytes");
        Refused("a missing output parent", "output_directory_not_found", null, "--project", projectPath, "--bindings", bindingsPath, "--output", Path.Combine(outputs, "absent", "plan.json"));
        Check(!Directory.Exists(Path.Combine(outputs, "absent")), "the missing output parent is not created");
        Refused("a non-.json output", "output_extension_unsupported", null, "--project", projectPath, "--bindings", bindingsPath, "--output", Out("plan.txt"));
        Refused("a missing project file", "input_not_found", "project", "--project", Path.Combine(fixtures, "absent.json"), "--bindings", bindingsPath, "--output", Out("a.json"));
        Refused("a missing bindings file", "input_not_found", "bindings", "--project", projectPath, "--bindings", Path.Combine(fixtures, "absent.json"), "--output", Out("b.json"));

        Refused("a malformed project", "plan_commands_project_invalid", null, "--project", Fixture("bad-project.json", "{\"Id\":"), "--bindings", bindingsPath, "--output", Out("c.json"));
        Refused("a project that is not a Project", "plan_commands_project_invalid", null, "--project", Fixture("array-project.json", "[1,2,3]"), "--bindings", bindingsPath, "--output", Out("d.json"));
        Refused("malformed bindings", "plan_commands_bindings_invalid", null, "--project", projectPath, "--bindings", Fixture("bad-bindings.json", "{\"document\":"), "--output", Out("e.json"));
        Refused("bindings with an unknown member", "plan_commands_bindings_invalid", null, "--project", projectPath,
            "--bindings", Fixture("extra-bindings.json", BindingsJson(bindings, node => { node["pipe"] = "x"; return node; })), "--output", Out("f.json"));
        var bindingsText = BindingsJson(bindings);
        Refused("bindings with a duplicate key", "plan_commands_bindings_invalid", null, "--project", projectPath,
            "--bindings", Fixture("duplicate-bindings.json", "{\"door_symbol\":\"X\"," + bindingsText[1..]), "--output", Out("g.json"));

        var wall = compiled.Elements.First(element => element.Kind == "wall");
        var dangling = new Project(projectId, 5, new[] { wall });
        Refused("a dangling dependency", "invalid_ir", null, "--project", Fixture("dangling.json", JsonSerializer.Serialize(dangling)), "--bindings", bindingsPath, "--output", Out("h.json"));
        Refused("a relative document path (translation refusal)", RevitCommandCodes.DocumentPathInvalid, "document.path", "--project", projectPath,
            "--bindings", Fixture("relative-bindings.json", BindingsJson(bindings with { Document = new RevitDocumentRef("relative.rvt", document.UniqueId) })), "--output", Out("i.json"));
        var near = BindingsJson(bindings with { WallTypes = new[] { new RevitWallTypeBinding(0.2, "A"), new RevitWallTypeBinding(0.2 + 1e-12, "B") } });
        Refused("two wall types within the binding tolerance (translation refusal)", "wall_type_binding_duplicate", null, "--project", projectPath,
            "--bindings", Fixture("near-bindings.json", near), "--output", Out("j.json"));

        Check(Directory.GetFileSystemEntries(cwd).Length == 0, "the working directory gets no new file");
        Check(Directory.GetFileSystemEntries(outputs).Select(entry => Path.GetFileName(entry)).Order(StringComparer.Ordinal)
                .SequenceEqual(new[] { "plan-1.json", "plan-2.json", "plan-no-window.json" }, StringComparer.Ordinal),
            "only the three successful runs wrote files", string.Join(",", Directory.GetFileSystemEntries(outputs).Select(entry => Path.GetFileName(entry))));

        // 3. Static.
        var program = File.ReadAllText(Path.Combine(root, "interfaces", "cli", "Program.cs"));
        Check(program.Contains("case \"diff-intent\": DiffIntentCommand.Run(args); break;" + "\n" + "        case \"plan-commands\": PlanCommandsCommand.Run(args); break;", StringComparison.Ordinal)
            || program.Contains("case \"diff-intent\": DiffIntentCommand.Run(args); break;" + "\r\n" + "        case \"plan-commands\": PlanCommandsCommand.Run(args); break;", StringComparison.Ordinal),
            "Program.cs dispatches plan-commands right after diff-intent");
        var commandPath = Path.Combine(root, "interfaces", "cli", "PlanCommandsCommand.cs");
        var command = File.Exists(commandPath) ? File.ReadAllText(commandPath) : "";
        Check(command.Contains("BoundedInput.ReadText(", StringComparison.Ordinal) && command.Contains("PlanToCommands.Translate(", StringComparison.Ordinal)
            && command.Contains("GltfExporter.WriteNew(", StringComparison.Ordinal)
            && new[] { "File.", "Directory.", "FileStream", "ProjectStore", "NamedPipe", "RevitCommandService", "IRevitCommandTransport", "PlanRunner" }
                .All(name => !command.Contains(name, StringComparison.Ordinal)),
            "the command reads through BoundedInput, translates, writes only through GltfExporter.WriteNew and names no pipe or store");
    }
}
