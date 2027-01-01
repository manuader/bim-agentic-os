using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bim.Core;

// P1-92: the read-only MCP tool diff_edits, the MCP face of the P3-07/P3-96 CLI verb `diff-edits --project project.json
// --edits edits.json [--max-affected n]` (interfaces/cli/DiffEditsCommand.cs), run through the verb's own envelope seam
// DiffEditsCommand.Envelope. Oracles:
//   1. tools/list: listed once, right after skill_qa (the last core tool), read-only (the description cites the CLI usage
//      "diff-edits --project project.json --edits edits.json [--max-affected n]"), _meta permission_level read and
//      annotations readOnlyHint true only; the inputSchema is pinned exactly: project_path and edits_path strings required,
//      max_affected an optional integer 0..2147483647, no other property.
//   2. Byte equality with the real CLI process (fixture of tests/cli/DiffEditsMaxAffectedTests.cs: wall A with three plans,
//      an unrelated wall D with one; updating A has a dirty closure of 4): the success plan (also equal to the in-process
//      library plan), max_affected within the bound (4, 5, int.MaxValue: the bytes without the bound), max_affected
//      exceeded (3, 0: edit_bound_exceeded), the empty edit set with max_affected 0, a relative project path, and the CLI
//      refusals input_not_found (project, edits), diff_edits_project_invalid, diff_edits_edits_invalid, edit_unknown_id,
//      edit_create_exists, edit_duplicate_id (and, unpinned, an unknown id under max_affected 0); the text equals the CLI stdout line without its newline, isError = (CLI exit 1),
//      each pinned code checked; Environment.ExitCode and Console.Out are untouched by the tool.
//   3. A flag-shaped project_path or edits_path is the CLI's diff_edits_usage line (a tool result, isError), byte-equal.
//   4. max_affected the CLI refuses is JSON-RPC -32602 with "invalid_params: diff_edits_usage: " + the CLI usage text:
//      negative, fractional, exponent and int32-overflowing numbers (the CLI with the same text refuses diff_edits_usage),
//      and non-numbers (string, boolean, null, array, object).
//   5. A blank, whitespace, NUL-holding, over-long (4097 characters) or lone-surrogate path is the MCP-only
//      {"status":"failed","code":"diff_edits_path_invalid","detail":"project"|"edits"}, isError, project_path first;
//      missing, non-string and unknown arguments are -32602.
//   6. Read-only: the fixture directory is unchanged (paths and bytes); a missing input is not created.
//   7. The real Release Bim.Mcp.dll over stdio answers a success, an edit_bound_exceeded and a -32602 with the CLI bytes.
//   8. Static: the tool calls DiffEditsCommand.Envelope once and has no diff, reader, serializer, Console.Out capture,
//      lock or exit-code path of its own; DiffEditsCommand.Run is Envelope(args).Print(); no interfaces/mcp source calls
//      DiffEditsCommand.Run; the four csprojs compiling McpServer.cs compile DiffEditsCommand.cs and the tool; the Release
//      Bim.Mcp.dll defines Bim.Cli.DiffEditsCommand with Envelope.
internal static class DiffEditsToolTests
{
    const string ToolName = "diff_edits";
    const string CliUsage = "usage: diff-edits --project project.json --edits edits.json [--max-affected n]";
    const string UsageMessage = "invalid_params: diff_edits_usage: " + CliUsage;

    public static void Run(string root, string work, string dotnet, string cliDll, Func<string, JsonObject> call, Func<string, string> mcpProcess, Action<bool, string> check)
    {
        void Check(bool condition, string name) => check(condition, "diff_edits: " + name);
        try { Checks(root, work, dotnet, cliDll, call, mcpProcess, Check); }
        catch (Exception error) { Check(false, "oracle threw " + error.GetType().Name + ": " + error.Message); }
    }

    static void Checks(string root, string work, string dotnet, string cliDll, Func<string, JsonObject> call, Func<string, string> mcpProcess, Action<bool, string> Check)
    {
        static string Short(string text) => text.Length > 600 ? text[..600] + "..." : text;
        var scratch = Path.Combine(work, "diff-edits-mcp");
        var fixtures = Path.Combine(scratch, "fixtures");
        Directory.CreateDirectory(fixtures);

        (int Exit, string Out, string Err) Cli(params string[] arguments)
        {
            var start = new ProcessStartInfo(dotnet) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = new UTF8Encoding(false) };
            start.ArgumentList.Add(cliDll);
            start.ArgumentList.Add("diff-edits");
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("CLI process did not start: " + dotnet);
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(120000)) { process.Kill(true); return (-1, "<timed out>", ""); }
            process.WaitForExit();
            var text = stdout.Result;
            if (text.EndsWith('\n')) text = text[..^1];
            if (text.EndsWith('\r')) text = text[..^1];
            return (process.ExitCode, text, stderr.Result);
        }
        var id = 9200;
        string Line(JsonObject arguments) => new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = ++id, ["method"] = "tools/call",
            ["params"] = new JsonObject { ["name"] = ToolName, ["arguments"] = arguments },
        }.ToJsonString();
        string RawLine(string arguments) => "{\"jsonrpc\":\"2.0\",\"id\":" + (++id).ToString(CultureInfo.InvariantCulture)
            + ",\"method\":\"tools/call\",\"params\":{\"name\":\"diff_edits\",\"arguments\":" + arguments + "}}";
        static string Text(JsonObject response) => response["result"]!["content"]![0]!["text"]!.GetValue<string>();
        static bool IsError(JsonObject response) => response["result"]!["isError"]!.GetValue<bool>();
        static bool IsResult(JsonObject response) => response["result"] is JsonObject result && result["content"] is JsonArray && !response.ContainsKey("error");
        static int? ErrorCode(JsonObject response) => response["error"]?["code"]?.GetValue<int>();
        static string? ErrorMessage(JsonObject response) => response["error"]?["message"]?.GetValue<string>();
        static JsonObject A(params (string Key, JsonNode? Value)[] pairs) { var o = new JsonObject(); foreach (var (k, v) in pairs) o[k] = v; return o; }
        static string Failed(string code) => JsonSerializer.Serialize(new { status = "failed", code });
        static string PathInvalid(string detail) => "{\"status\":\"failed\",\"code\":\"diff_edits_path_invalid\",\"detail\":\"" + detail + "\"}";

        // ---- 1. tools/list ----
        var listed = call(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 2, ["method"] = "tools/list" }.ToJsonString())["result"]!["tools"]!.AsArray();
        var names = listed.Select(t => t!["name"]!.GetValue<string>()).ToArray();
        Check(names.Count(n => n == ToolName) == 1 && Array.IndexOf(names, ToolName) == Array.IndexOf(names, "skill_qa") + 1
            && Array.IndexOf(names, ToolName) + 1 < names.Length && names[Array.IndexOf(names, ToolName) + 1].StartsWith("revit_", StringComparison.Ordinal),
            "listed once, right after skill_qa and before the revit_* tools [" + string.Join(",", names.Take(21)) + "]");
        var tool = listed.FirstOrDefault(t => t!["name"]!.GetValue<string>() == ToolName);
        if (tool is null) return;
        var description = tool["description"]!.GetValue<string>();
        Check(description.Contains("read-only", StringComparison.OrdinalIgnoreCase) && description.Contains("(CLI: " + CliUsage["usage: ".Length..] + ")", StringComparison.Ordinal),
            "described read-only, citing the CLI usage " + CliUsage + " | " + Short(description));
        Check(tool["_meta"]?["bim-agentic-os/permission_level"]?.GetValue<string>() == "read" && tool["annotations"]?["readOnlyHint"]?.GetValue<bool>() == true
            && tool["annotations"]!.AsObject().Count == 1, "lists _meta permission_level read and annotations readOnlyHint true only");
        var schema = tool["inputSchema"]!.AsObject();
        var properties = schema["properties"]!.AsObject();
        var bound = properties["max_affected"];
        Check(string.Join(",", properties.Select(p => p.Key + ":" + p.Value!["type"]!.GetValue<string>())) == "project_path:string,edits_path:string,max_affected:integer"
            && string.Join(",", schema["required"]!.AsArray().Select(r => r!.GetValue<string>())) == "project_path,edits_path" && schema["additionalProperties"]!.GetValue<bool>() == false
            && schema["type"]!.GetValue<string>() == "object" && bound?["minimum"]?.GetValue<long>() == 0 && bound["maximum"]?.GetValue<long>() == int.MaxValue
            && properties.All(p => p.Value!.AsObject().Count == (p.Key == "max_affected" ? 4 : 2) && !string.IsNullOrWhiteSpace(p.Value!["description"]?.GetValue<string>())),
            "inputSchema: project_path and edits_path (strings) required, optional max_affected integer minimum 0 maximum 2147483647, each described, no other property | " + schema.ToJsonString());

        // ---- fixtures ----
        Guid G(int n) => Guid.Parse("00000000-0000-0000-0000-" + n.ToString("x12", CultureInfo.InvariantCulture));
        var provenance = new Provenance("mcp diff_edits fixture", "specified");
        Element Wall(Guid wallId, double x) => new(wallId, "wall", new[] { x, 0, x + 5, 0, 3, 0.2 }, Array.Empty<Guid>(), provenance);
        Element PlanDoc(Guid planId, Guid wall) => new(planId, "plan", Array.Empty<double>(), new[] { wall }, provenance);
        var a = Wall(G(0x10), 0);
        var d = Wall(G(0x20), 20);
        var project = new Project(G(1), 3, new[] { a, PlanDoc(G(0x11), a.Id), PlanDoc(G(0x12), a.Id), PlanDoc(G(0x13), a.Id), d, PlanDoc(G(0x21), d.Id) });
        string Fixture(string name, string text) { var path = Path.Combine(fixtures, name); File.WriteAllText(path, text, new UTF8Encoding(false)); return path; }
        var projectPath = Fixture("project.json", JsonSerializer.Serialize(project));
        var updateA = new[] { ElementEdit.Update(a with { GeometryMetres = new[] { 0, 0, 5.4, 0, 3, 0.2 } }) };
        var updateAPath = Fixture("update-a.edits.json", JsonSerializer.Serialize(updateA));
        var emptyPath = Fixture("empty.edits.json", "[]");
        var unknownPath = Fixture("unknown.edits.json", JsonSerializer.Serialize(new[] { ElementEdit.Update(Wall(G(0x99), 40)) }));
        var existsPath = Fixture("exists.edits.json", JsonSerializer.Serialize(new[] { ElementEdit.Create(a) }));
        var duplicatePath = Fixture("duplicate.edits.json", JsonSerializer.Serialize(new[] { updateA[0], updateA[0] }));
        var notJsonProject = Fixture("not-json.project.json", "{ \"Id\": ");
        var notArrayEdits = Fixture("not-array.edits.json", "{\"Action\":\"update\"}");
        var missingProject = Path.Combine(fixtures, "absent", "project.json");
        var missingEdits = Path.Combine(fixtures, "absent", "edits.json");
        var library = JsonSerializer.Serialize(IncrementalDiff.Diff(project, updateA).Plan);
        Check(IncrementalDiff.Diff(project, updateA).Plan.DirtyIds.Length == 4, "fixture: updating wall A has the dirty closure 4");
        var fixtureDigest = TreeDigest(fixtures);
        var relative = Path.GetRelativePath(Environment.CurrentDirectory, projectPath);
        var max = int.MaxValue.ToString(CultureInfo.InvariantCulture);

        // ---- P1-93. a flag-shaped path with a bad max_affected (whole-text literals) ----
        // Before the older checks: the runner stops at the first failed check, and section 3 would also catch a
        // precedence flip. A number the CLI refuses beside a flag-shaped path is the CLI's usage tool result; a
        // non-number is still -32602 first; with no flag-shaped path the same number is -32602.
        {
            const string usageText = "{\"status\":\"failed\",\"code\":\"diff_edits_usage\"}";
            string Refusal(int requestId) => "{\"jsonrpc\":\"2.0\",\"id\":" + requestId.ToString(CultureInfo.InvariantCulture)
                + ",\"error\":{\"code\":-32602,\"message\":\"invalid_params: diff_edits_usage: usage: diff-edits --project project.json --edits edits.json [--max-affected n]\"}}";
            bool IsUsageResult(JsonObject response) => response.Count == 3 && response["result"] is JsonObject result && result.Count == 2
                && result["content"] is JsonArray content && content.Count == 1 && content[0] is JsonObject entry && entry.Count == 2
                && entry["type"]?.GetValue<string>() == "text" && entry["text"]?.GetValue<string>() == usageText && result["isError"]?.GetValue<bool>() == true;
            var edits = JsonSerializer.Serialize(updateAPath);
            var proj = JsonSerializer.Serialize(projectPath);
            foreach (var (label, arguments, cliArguments) in new (string, string, string[])[]
            {
                ("a flag-shaped project_path --max-affected with max_affected -1", "{\"project_path\":\"--max-affected\",\"edits_path\":" + edits + ",\"max_affected\":-1}",
                    ["--project", "--max-affected", "--edits", updateAPath, "--max-affected", "-1"]),
                ("a flag-shaped edits_path --store with max_affected 5.0", "{\"project_path\":" + proj + ",\"edits_path\":\"--store\",\"max_affected\":5.0}",
                    ["--project", projectPath, "--edits", "--store", "--max-affected", "5.0"]),
                ("a flag-shaped project_path --store with max_affected 2147483648", "{\"project_path\":\"--store\",\"edits_path\":" + edits + ",\"max_affected\":2147483648}",
                    ["--project", "--store", "--edits", updateAPath, "--max-affected", "2147483648"]),
            })
            {
                var cli = Cli(cliArguments);
                var response = call(RawLine(arguments));
                Check(IsUsageResult(response) && cli.Exit == 1 && cli.Out == usageText && Text(response) == cli.Out,
                    "P1-93 " + label + " is exactly the tool result " + usageText + " (isError true), byte-equal to the CLI stdout | " + Short(response.ToJsonString()) + " | cli " + cli.Exit.ToString(CultureInfo.InvariantCulture) + " " + Short(cli.Out));
            }
            foreach (var (label, arguments) in new (string, string)[]
            {
                ("a flag-shaped project_path --max-affected with max_affected \"5\" (not a number)", "{\"project_path\":\"--max-affected\",\"edits_path\":" + edits + ",\"max_affected\":\"5\"}"),
                ("a normal path with max_affected -1", "{\"project_path\":" + proj + ",\"edits_path\":" + edits + ",\"max_affected\":-1}"),
                ("a normal path with max_affected 5.0", "{\"project_path\":" + proj + ",\"edits_path\":" + edits + ",\"max_affected\":5.0}"),
            })
            {
                var response = call(RawLine(arguments));
                Check(response.ToJsonString() == Refusal(id), "P1-93 " + label + " is exactly " + Refusal(id) + " | " + Short(response.ToJsonString()));
            }
            {
                var cli = Cli("--project", projectPath, "--edits", updateAPath, "--max-affected", "-1");
                Check(cli.Exit == 1 && cli.Out == usageText, "P1-93 the CLI refuses a normal path with --max-affected -1 as " + usageText + " | " + Short(cli.Out));
            }
            var contractPath = Path.Combine(root, "docs", "contracts", "module-contracts.md");
            var contract = File.Exists(contractPath) ? File.ReadAllText(contractPath).Replace("\r\n", "\n") : "";
            const string sentence = """- Precedence with a flag-shaped path: a `max_affected` that is not a JSON number (string, boolean, null, array, object) is still -32602 first, whatever the paths; a number the CLI grammar refuses (negative, fractional, exponent, int32-overflowing) beside a flag-shaped `project_path` or `edits_path` (one starting `--`, e.g. `--max-affected` or `--store`) is not -32602 but the CLI's `{"status":"failed","code":"diff_edits_usage"}` tool result, isError true, byte-equal to the CLI stdout for the same argument list (the usage refusal can then come from the path, as on the CLI); with no flag-shaped path the same number is -32602.""";
            var section = contract.IndexOf("\n## P1-93 ", StringComparison.Ordinal);
            Check(section >= 0 && contract.IndexOf("\n" + sentence + "\n", section, StringComparison.Ordinal) > section,
                "P1-93 the contract's P1-93 section states the flag-shaped-path precedence sentence");
        }

        // ---- P1-94. exponent-form max_affected (whole-text literals) ----
        // Before section 4: the runner stops at the first failed check, and its 1e3 case would also catch a tool that
        // accepts an integral exponent. The CLI's --max-affected grammar is decimal digits only, so 5e0, 5E0, 5e+0 and
        // 1e1 (integral values within the closure bound or not) are its diff_edits_usage; the tool answers exactly the
        // -32602 line. Beside a flag-shaped path the same number is the CLI's usage tool result (the P1-93 precedence).
        {
            const string usageText = "{\"status\":\"failed\",\"code\":\"diff_edits_usage\"}";
            string Refusal(int requestId) => "{\"jsonrpc\":\"2.0\",\"id\":" + requestId.ToString(CultureInfo.InvariantCulture)
                + ",\"error\":{\"code\":-32602,\"message\":\"invalid_params: diff_edits_usage: usage: diff-edits --project project.json --edits edits.json [--max-affected n]\"}}";
            var edits = JsonSerializer.Serialize(updateAPath);
            var proj = JsonSerializer.Serialize(projectPath);
            {
                var cli = Cli("--project", projectPath, "--edits", updateAPath, "--max-affected", "5e0");
                Check(cli.Exit == 1 && cli.Out == usageText, "P1-94 the CLI refuses --max-affected 5e0 as " + usageText + " | " + cli.Exit.ToString(CultureInfo.InvariantCulture) + " " + Short(cli.Out));
            }
            foreach (var raw in new[] { "5e0", "5E0", "5e+0", "1e1" })
            {
                var cli = Cli("--project", projectPath, "--edits", updateAPath, "--max-affected", raw);
                var response = call(RawLine("{\"project_path\":" + proj + ",\"edits_path\":" + edits + ",\"max_affected\":" + raw + "}"));
                Check(response.ToJsonString() == Refusal(id) && cli.Exit == 1 && cli.Out == usageText,
                    "P1-94 max_affected " + raw + " is exactly " + Refusal(id) + ", as the CLI refuses --max-affected " + raw + " with " + usageText + " | " + Short(response.ToJsonString())
                    + " | cli " + cli.Exit.ToString(CultureInfo.InvariantCulture) + " " + Short(cli.Out));
            }
            {
                var cli = Cli("--project", "--store", "--edits", updateAPath, "--max-affected", "5e0");
                var response = call(RawLine("{\"project_path\":\"--store\",\"edits_path\":" + edits + ",\"max_affected\":5e0}"));
                var exact = response.Count == 3 && response["id"]?.GetValue<int>() == id && response["result"] is JsonObject result && result.Count == 2
                    && result["content"] is JsonArray content && content.Count == 1 && content[0] is JsonObject entry && entry.Count == 2
                    && entry["type"]?.GetValue<string>() == "text" && entry["text"]?.GetValue<string>() == usageText && result["isError"]?.GetValue<bool>() == true;
                Check(exact && cli.Exit == 1 && cli.Out == usageText && Text(response) == cli.Out,
                    "P1-94 a flag-shaped project_path --store with max_affected 5e0 is exactly the tool result " + usageText + " (isError true), byte-equal to the CLI stdout | "
                    + Short(response.ToJsonString()) + " | cli " + cli.Exit.ToString(CultureInfo.InvariantCulture) + " " + Short(cli.Out));
            }
        }

        // ---- 2. byte equality with the CLI process ----
        var cases = new (string Label, JsonObject Arguments, string[] CliArguments, string? Code)[]
        {
            ("the success plan", A(("project_path", projectPath), ("edits_path", updateAPath)), ["--project", projectPath, "--edits", updateAPath], null),
            ("max_affected 4 (= the closure)", A(("project_path", projectPath), ("edits_path", updateAPath), ("max_affected", 4)), ["--project", projectPath, "--edits", updateAPath, "--max-affected", "4"], null),
            ("max_affected 5", A(("project_path", projectPath), ("edits_path", updateAPath), ("max_affected", 5)), ["--project", projectPath, "--edits", updateAPath, "--max-affected", "5"], null),
            ("max_affected int.MaxValue", A(("project_path", projectPath), ("edits_path", updateAPath), ("max_affected", int.MaxValue)), ["--project", projectPath, "--edits", updateAPath, "--max-affected", max], null),
            ("max_affected 3 (exceeded)", A(("project_path", projectPath), ("edits_path", updateAPath), ("max_affected", 3)), ["--project", projectPath, "--edits", updateAPath, "--max-affected", "3"], "edit_bound_exceeded"),
            ("max_affected 0 (exceeded)", A(("project_path", projectPath), ("edits_path", updateAPath), ("max_affected", 0)), ["--project", projectPath, "--edits", updateAPath, "--max-affected", "0"], "edit_bound_exceeded"),
            ("the empty edit set with max_affected 0", A(("project_path", projectPath), ("edits_path", emptyPath), ("max_affected", 0)), ["--project", projectPath, "--edits", emptyPath, "--max-affected", "0"], null),
            ("a relative project path", A(("project_path", relative), ("edits_path", updateAPath)), ["--project", relative, "--edits", updateAPath], null),
            ("a missing project file", A(("project_path", missingProject), ("edits_path", updateAPath)), ["--project", missingProject, "--edits", updateAPath], "input_not_found"),
            ("a missing edits file", A(("project_path", projectPath), ("edits_path", missingEdits)), ["--project", projectPath, "--edits", missingEdits], "input_not_found"),
            ("a project that is not JSON", A(("project_path", notJsonProject), ("edits_path", updateAPath)), ["--project", notJsonProject, "--edits", updateAPath], "diff_edits_project_invalid"),
            ("edits that are not an array", A(("project_path", projectPath), ("edits_path", notArrayEdits)), ["--project", projectPath, "--edits", notArrayEdits], "diff_edits_edits_invalid"),
            ("an update of an unknown id", A(("project_path", projectPath), ("edits_path", unknownPath)), ["--project", projectPath, "--edits", unknownPath], "edit_unknown_id"),
            ("a create of an existing id", A(("project_path", projectPath), ("edits_path", existsPath)), ["--project", projectPath, "--edits", existsPath], "edit_create_exists"),
            ("the same id edited twice", A(("project_path", projectPath), ("edits_path", duplicatePath)), ["--project", projectPath, "--edits", duplicatePath], "edit_duplicate_id"),
            ("an exceeded bound with an unknown id", A(("project_path", projectPath), ("edits_path", unknownPath), ("max_affected", 0)), ["--project", projectPath, "--edits", unknownPath, "--max-affected", "0"], null),
        };
        var exitBefore = Environment.ExitCode;
        var stdoutBefore = Console.Out;
        string? successLine = null, boundLine = null;
        foreach (var (label, arguments, cliArguments, code) in cases)
        {
            var cli = Cli(cliArguments);
            var response = call(Line(arguments));
            var ok = IsResult(response) && Text(response) == cli.Out && IsError(response) == (cli.Exit != 0) && (cli.Exit is 0 or 1);
            Check(ok, label + ": text byte-equal to the CLI stdout, isError = (exit 1) | mcp " + Short(response.ToJsonString()) + " | cli exit " + cli.Exit.ToString(CultureInfo.InvariantCulture) + " " + Short(cli.Out));
            if (code is not null) Check(cli.Exit == 1 && cli.Out == Failed(code), label + ": the CLI refuses " + code + " | " + Short(cli.Out));
            else if (label != "an exceeded bound with an unknown id") Check(cli.Exit == 0 && cli.Out.StartsWith("{", StringComparison.Ordinal) && !cli.Out.Contains("\"status\":\"failed\"", StringComparison.Ordinal), label + ": the CLI succeeds | " + Short(cli.Out));
            Check(Environment.ExitCode == exitBefore && ReferenceEquals(Console.Out, stdoutBefore), label + ": the tool leaves Environment.ExitCode and Console.Out untouched");
            if (label == "the success plan" && ok) successLine = cli.Out;
            if (label == "max_affected 3 (exceeded)" && ok) boundLine = cli.Out;
        }
        Check(successLine == library, "the success text is the in-process library plan JSON.Serialize(IncrementalDiff.Diff(project, edits).Plan)");
        foreach (var within in new[] { 4, 5, int.MaxValue })
            Check(Text(call(Line(A(("project_path", projectPath), ("edits_path", updateAPath), ("max_affected", within))))) == successLine,
                "max_affected " + within.ToString(CultureInfo.InvariantCulture) + " within the bound gives the same bytes as without it");

        // ---- 3. a flag-shaped path is the CLI's diff_edits_usage line ----
        foreach (var (label, arguments, cliArguments) in new (string, JsonObject, string[])[]
        {
            ("a flag-shaped project_path", A(("project_path", "--edits"), ("edits_path", updateAPath)), ["--project", "--edits", "--edits", updateAPath]),
            ("a flag-shaped edits_path", A(("project_path", projectPath), ("edits_path", "--x")), ["--project", projectPath, "--edits", "--x"]),
            ("a flag-shaped project_path with max_affected", A(("project_path", "--max-affected"), ("edits_path", updateAPath), ("max_affected", 5)), ["--project", "--max-affected", "--edits", updateAPath, "--max-affected", "5"]),
        })
        {
            var cli = Cli(cliArguments);
            var response = call(Line(arguments));
            Check(cli.Exit == 1 && cli.Out == Failed("diff_edits_usage") && IsResult(response) && IsError(response) && Text(response) == cli.Out,
                label + " is the CLI's diff_edits_usage line, isError | " + Short(response.ToJsonString()) + " | cli " + Short(cli.Out));
        }

        // ---- 4. max_affected usage: JSON-RPC -32602 with the CLI usage detail ----
        foreach (var raw in new[] { "-1", "-0", "1.5", "4.0", "1e3", "2147483648", "99999999999999999999" })
        {
            var cli = Cli("--project", projectPath, "--edits", updateAPath, "--max-affected", raw);
            var response = call(RawLine("{\"project_path\":" + JsonSerializer.Serialize(projectPath) + ",\"edits_path\":" + JsonSerializer.Serialize(updateAPath) + ",\"max_affected\":" + raw + "}"));
            Check(cli.Exit == 1 && cli.Out == Failed("diff_edits_usage") && ErrorCode(response) == -32602 && ErrorMessage(response) == UsageMessage && !response.ContainsKey("result"),
                "max_affected " + raw + " (the CLI refuses diff_edits_usage) is -32602 " + UsageMessage + " | " + Short(response.ToJsonString()) + " | cli " + Short(cli.Out));
        }
        foreach (var raw in new[] { "\"5\"", "\"\"", "true", "false", "null", "[5]", "{}" })
        {
            var response = call(RawLine("{\"project_path\":" + JsonSerializer.Serialize(projectPath) + ",\"edits_path\":" + JsonSerializer.Serialize(updateAPath) + ",\"max_affected\":" + raw + "}"));
            Check(ErrorCode(response) == -32602 && ErrorMessage(response) == UsageMessage && !response.ContainsKey("result"),
                "a non-number max_affected " + raw + " is -32602 " + UsageMessage + " | " + Short(response.ToJsonString()));
        }
        {
            // The non-number refusal comes first; a negative bound with missing files is still usage (as on the CLI).
            var response = call(RawLine("{\"project_path\":\"\",\"edits_path\":\"\",\"max_affected\":\"x\"}"));
            Check(ErrorCode(response) == -32602 && ErrorMessage(response) == UsageMessage, "a non-number max_affected is refused before the path checks | " + Short(response.ToJsonString()));
            var cli = Cli("--project", missingProject, "--edits", missingEdits, "--max-affected", "-1");
            var negative = call(RawLine("{\"project_path\":" + JsonSerializer.Serialize(missingProject) + ",\"edits_path\":" + JsonSerializer.Serialize(missingEdits) + ",\"max_affected\":-1}"));
            Check(cli.Out == Failed("diff_edits_usage") && ErrorCode(negative) == -32602 && ErrorMessage(negative) == UsageMessage, "a negative max_affected wins over missing files, as on the CLI | " + Short(negative.ToJsonString()));
        }

        // ---- 5. MCP-only path refusals and CallTool's -32602 ----
        foreach (var side in new[] { "project", "edits" })
        {
            foreach (var (label, value) in new (string, string)[] { ("blank", ""), ("whitespace", "  \t"), ("NUL-holding", Path.Combine(fixtures, "a\0b.json")), ("over-long", new string('a', 4097)) })
            {
                var arguments = side == "project" ? A(("project_path", value), ("edits_path", updateAPath)) : A(("project_path", projectPath), ("edits_path", value));
                var response = call(Line(arguments));
                Check(IsResult(response) && IsError(response) && Text(response) == PathInvalid(side) && Environment.ExitCode == exitBefore,
                    "a " + label + " " + side + "_path is diff_edits_path_invalid (" + side + ") | " + Short(response.ToJsonString()));
            }
            var surrogate = side == "project"
                ? "{\"project_path\":\"a\\ud800b.json\",\"edits_path\":" + JsonSerializer.Serialize(updateAPath) + "}"
                : "{\"project_path\":" + JsonSerializer.Serialize(projectPath) + ",\"edits_path\":\"a\\ud800b.json\"}";
            var lone = call(RawLine(surrogate));
            Check(IsResult(lone) && IsError(lone) && Text(lone) == PathInvalid(side), "a lone-surrogate " + side + "_path is diff_edits_path_invalid (" + side + "), never a crash | " + Short(lone.ToJsonString()));
        }
        Check(Text(call(Line(A(("project_path", ""), ("edits_path", ""))))) == PathInvalid("project"), "project_path is checked before edits_path");
        Check(Text(call(Line(A(("project_path", new string('a', 4096) ), ("edits_path", missingEdits))))) != PathInvalid("project"), "a 4096-character project_path is not diff_edits_path_invalid");
        Check(ErrorCode(call(Line(A(("project_path", projectPath))))) == -32602, "a missing edits_path is -32602");
        Check(ErrorCode(call(Line(A(("edits_path", updateAPath))))) == -32602, "a missing project_path is -32602");
        Check(ErrorCode(call(Line(A(("project_path", projectPath), ("edits_path", 1))))) == -32602, "a non-string edits_path is -32602");
        Check(ErrorCode(call(Line(A(("project_path", projectPath), ("edits_path", updateAPath), ("store_path", fixtures))))) == -32602, "diff_edits takes no store_path (-32602): it never commits");

        // ---- 6. read-only ----
        Check(TreeDigest(fixtures) == fixtureDigest, "the fixture directory is unchanged (paths and bytes)");
        Check(!File.Exists(missingProject) && !File.Exists(missingEdits) && !Directory.Exists(Path.GetDirectoryName(missingProject)), "a missing input is not created");

        // ---- 7. the real Release Bim.Mcp.dll over stdio ----
        {
            var stdin = Line(A(("project_path", projectPath), ("edits_path", updateAPath))) + "\n"
                + Line(A(("project_path", projectPath), ("edits_path", updateAPath), ("max_affected", 3))) + "\n"
                + Line(A(("project_path", projectPath), ("edits_path", updateAPath), ("max_affected", -1))) + "\n";
            var lines = mcpProcess(stdin).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();
            Check(lines.Length == 3, "the real Bim.Mcp.dll answers three lines | " + Short(string.Join(" / ", lines)));
            if (lines.Length == 3)
            {
                var parsed = lines.Select(l => JsonNode.Parse(l)!.AsObject()).ToArray();
                Check(successLine is not null && IsResult(parsed[0]) && !IsError(parsed[0]) && Text(parsed[0]) == successLine, "real server: the plan equals the CLI stdout | " + Short(lines[0]));
                Check(boundLine is not null && IsResult(parsed[1]) && IsError(parsed[1]) && Text(parsed[1]) == boundLine, "real server: edit_bound_exceeded equals the CLI stdout | " + Short(lines[1]));
                Check(ErrorCode(parsed[2]) == -32602 && ErrorMessage(parsed[2]) == UsageMessage, "real server: a negative max_affected is -32602 with the CLI usage | " + Short(lines[2]));
            }
            Check(TreeDigest(fixtures) == fixtureDigest, "the fixture directory is unchanged after the real server ran");
        }

        // ---- 8. static ----
        {
            static string CodeOf(string text) => DocUpdateLinkTests.CodeOf(text);
            var toolPath = Path.Combine(root, "interfaces", "mcp", "DiffEditsTool.cs");
            Check(File.Exists(toolPath), "interfaces/mcp/DiffEditsTool.cs exists");
            var toolCode = File.Exists(toolPath) ? CodeOf(File.ReadAllText(toolPath)) : "";
            Check(System.Text.RegularExpressions.Regex.Matches(toolCode, @"\bDiffEditsCommand\s*\.\s*Envelope\s*\(").Count == 1, "the tool calls the CLI seam DiffEditsCommand.Envelope once");
            var inlined = new[] { "IncrementalDiff", "BoundedInput", "EditsInput", "Deserialize", "JsonSerializer", "File.", "FileStream", "Directory.", "Console.SetOut", "Console.Out",
                "Console.Write", "Environment.ExitCode", "lock (", "lock(", "DiffEditsCommand.Run(", "ApplyEditsCommand", "ProjectStore", ".Print(" }
                .Where(api => toolCode.Contains(api, StringComparison.Ordinal)).ToArray();
            Check(inlined.Length == 0, "the tool has no diff, reader, serializer, file, Console.Out, exit-code or lock path of its own [" + string.Join(", ", inlined) + "]");
            Check(toolCode.Contains("Console.Error.WriteLine(detail)", StringComparison.Ordinal), "the tool forwards the envelope's internal-error detail to stderr");
            var mcpDir = Path.Combine(root, "interfaces", "mcp");
            var runUsers = Directory.GetFiles(mcpDir, "*.cs", SearchOption.AllDirectories)
                .Where(f => !Path.GetRelativePath(mcpDir, f).Split(Path.DirectorySeparatorChar).Any(s => s is "bin" or "obj"))
                .Where(f => System.Text.RegularExpressions.Regex.IsMatch(CodeOf(File.ReadAllText(f)), @"\bDiffEditsCommand\s*\.\s*Run\b|\busing\s+static\s+(?:global\s*::\s*)?(?:Bim\s*\.\s*Cli\s*\.\s*)?DiffEditsCommand\b"))
                .Select(f => Path.GetFileName(f)).ToArray();
            Check(runUsers.Length == 0, "no interfaces/mcp source calls DiffEditsCommand.Run or imports it with using static [" + string.Join(", ", runUsers) + "]");
            var command = System.Text.RegularExpressions.Regex.Replace(CodeOf(File.ReadAllText(Path.Combine(root, "interfaces", "cli", "DiffEditsCommand.cs"))), @"\s+", "");
            Check(command.Contains("publicstaticvoidRun(string[]args)=>Envelope(args).Print();", StringComparison.Ordinal) && command.Contains("publicstaticIntentEnvelopeEnvelope(string[]args)", StringComparison.Ordinal),
                "the CLI verb prints the envelope of the very seam the tool runs (Run is Envelope(args).Print())");
            foreach (var csproj in new[] { Path.Combine(root, "interfaces", "mcp", "Bim.Mcp.csproj"), Path.Combine(root, "tests", "mcp", "Bim.Mcp.Tests.csproj"),
                Path.Combine(root, "tests", "cli", "Bim.Cli.Tests.csproj"), Path.Combine(root, "tests", "revit-commands", "Bim.RevitCommands.Tests.csproj") })
            {
                var files = DocUpdateLinkTests.Compiled(File.ReadAllText(csproj), Path.GetDirectoryName(csproj)!).SelectMany(c => c.Files).Select(f => f.Replace('\\', '/')).ToArray();
                var server = Path.GetFileName(csproj) == "Bim.Mcp.csproj";
                Check(files.Any(f => f.EndsWith("interfaces/cli/DiffEditsCommand.cs", StringComparison.Ordinal))
                    && (server ? File.Exists(toolPath) : files.Any(f => f.EndsWith("interfaces/mcp/DiffEditsTool.cs", StringComparison.Ordinal))),
                    Path.GetFileName(csproj) + " compiles the CLI DiffEditsCommand.cs and the tool (shared source, not a copy)");
            }
            var mcpDll = Path.Combine(root, "interfaces", "mcp", "bin", "Release", "net8.0", "Bim.Mcp.dll");
            var methods = PlanLayoutsWriteLinkTests.MethodsOf(mcpDll, "Bim.Cli", "DiffEditsCommand");
            Check(methods is not null && methods.Contains("Envelope"), "the Release Bim.Mcp.dll defines Bim.Cli.DiffEditsCommand with Envelope [" + string.Join(", ", methods ?? []) + "]");
        }
    }

    // Ordinal relative paths with the SHA-256 of each file's bytes (directories listed too).
    static string TreeDigest(string directory)
    {
        if (!Directory.Exists(directory)) return "<absent>";
        var builder = new StringBuilder();
        foreach (var entry in Directory.GetFileSystemEntries(directory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            builder.Append(Path.GetRelativePath(directory, entry).Replace('\\', '/'));
            if (File.Exists(entry)) builder.Append(' ').Append(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(entry))));
            builder.Append('\n');
        }
        return builder.ToString();
    }
}
