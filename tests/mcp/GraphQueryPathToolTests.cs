using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bim.Core;

// P1-91: the MCP graph_query tool's optional string argument path, the MCP face of the P2-87 CLI option
// `graph-query project.json --id A --path B [--direction prerequisites|dependents|both] [--kind k]...`
// (interfaces/cli/GraphQueryCommand.cs), passed as `--path B` to the verb's shared handler GraphQueryCommand.Query.
// Oracles, on the P2-87 fixture (S (beam) needs P1, R (window) and Q (door); P1 -> P2 -> P3 -> T (wall); R and Q are
// hosted by T; W (wall) and D (door) need each other with two edge kinds):
//   1. tools/list: graph_query lists path (string), optional, after closure; the description shows the CLI usage
//      [--closure | --path guid].
//   2. Byte equality with the real CLI process (text == CLI stdout without its newline, isError == (CLI exit 1)): a found
//      path (default both, with an upper-case target and prerequisites, with kind [depends_on], dependents with the edges
//      as stored, the depends_on/hosted_by kind tie-break), unreachable targets (found false, empty nodes and edges,
//      not isError), A == B, closure false with a path, a relative project path; an unknown target, an unknown id with an
//      unknown or known target (graph_query_id_unknown, isError, the CLI detail); a missing project with a path.
//   3. A call without path is byte-identical to the CLI without --path (no "path" or "found" member).
//   4. -32602 "invalid_params: graph_query_usage: " + the CLI detail for the same argument list: closure true with a
//      path ("conflicting options: --closure and --path", pinned), a malformed, non-hyphenated, blank or flag-shaped path
//      (each detail pinned too); a lone-surrogate path is -32602 with that prefix; a numeric, null, array or object path
//      is -32602 "invalid_params: path must be string" from McpServer.CallTool before the tool runs.
//   5. Read-only: the fixture directory keeps its files and bytes.
//   6. The real Release Bim.Mcp.dll over stdio answers a path query with the CLI bytes and closure+path with -32602.
//   7. Static: the tool maps path to "--path" and still calls GraphQueryCommand.Query exactly once.
internal static class GraphQueryPathToolTests
{
    const string ToolName = "graph_query";
    const string UsagePrefix = "invalid_params: graph_query_usage: ";
    const string P1 = "01000000-0000-4000-8000-000000000001";
    const string P2 = "02000000-0000-4000-8000-000000000002";
    const string P3 = "03000000-0000-4000-8000-000000000003";
    const string R = "a1000000-0000-4000-8000-00000000000a";
    const string Q = "b2000000-0000-4000-8000-00000000000b";
    const string S = "c3000000-0000-4000-8000-00000000000c";
    const string T = "d4000000-0000-4000-8000-00000000000d";
    const string W = "e5000000-0000-4000-8000-00000000000e";
    const string D = "f6000000-0000-4000-8000-00000000000f";
    const string Absent = "99000000-0000-4000-8000-000000000099";
    const string Other = "98000000-0000-4000-8000-000000000098";

    public static void Run(string root, string work, string dotnet, string cliDll, Func<string, JsonObject> call, Func<string, string> mcpProcess, Action<bool, string> check)
    {
        void Check(bool condition, string name) => check(condition, "graph_query path: " + name);
        try { Checks(root, work, dotnet, cliDll, call, mcpProcess, Check); }
        catch (Exception error) { Check(false, "oracle threw " + error.GetType().Name + ": " + error.Message); }
    }

    static Element E(string id, string kind, params string[] dependencies) =>
        new(Guid.Parse(id), kind, [0.0], dependencies.Select(Guid.Parse).ToArray(), new Provenance("graph-query-path-tool-tests", "unit"));

    static void Checks(string root, string work, string dotnet, string cliDll, Func<string, JsonObject> call, Func<string, string> mcpProcess, Action<bool, string> Check)
    {
        static string Short(string text) => text.Length > 700 ? text[..700] + "..." : text;
        var fixtures = Path.Combine(work, "graph-query-path-mcp", "fixtures");
        Directory.CreateDirectory(fixtures);

        (int Exit, string Out, string Err) Cli(params string[] arguments)
        {
            var start = new ProcessStartInfo(dotnet) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = new UTF8Encoding(false) };
            start.ArgumentList.Add(cliDll);
            start.ArgumentList.Add("graph-query");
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
        var id = 9100;
        string Line(JsonObject arguments) => new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = ++id, ["method"] = "tools/call",
            ["params"] = new JsonObject { ["name"] = ToolName, ["arguments"] = arguments },
        }.ToJsonString();
        string RawLine(string arguments) => "{\"jsonrpc\":\"2.0\",\"id\":" + (++id).ToString(CultureInfo.InvariantCulture)
            + ",\"method\":\"tools/call\",\"params\":{\"name\":\"graph_query\",\"arguments\":" + arguments + "}}";
        static string Text(JsonObject response) => response["result"]!["content"]![0]!["text"]!.GetValue<string>();
        static bool IsError(JsonObject response) => response["result"]!["isError"]!.GetValue<bool>();
        static bool IsResult(JsonObject response) => response["result"] is JsonObject result && result["content"] is JsonArray && !response.ContainsKey("error");
        static int? ErrorCode(JsonObject response) => response["error"]?["code"]?.GetValue<int>();
        static string? ErrorMessage(JsonObject response) => response["error"]?["message"]?.GetValue<string>();
        static JsonObject A(params (string Key, JsonNode? Value)[] pairs) { var o = new JsonObject(); foreach (var (k, v) in pairs) o[k] = v; return o; }
        static JsonArray Kinds(params string[] kinds) => new(kinds.Select(k => (JsonNode?)JsonValue.Create(k)).ToArray());

        // ---- 1. tools/list ----
        var listed = call(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 2, ["method"] = "tools/list" }.ToJsonString())["result"]!["tools"]!.AsArray();
        var tool = listed.FirstOrDefault(t => t!["name"]!.GetValue<string>() == ToolName);
        Check(tool is not null, "graph_query is listed");
        if (tool is null) return;
        var schema = tool["inputSchema"]!.AsObject();
        var properties = schema["properties"]!.AsObject();
        Check(properties["path"]?["type"]?.GetValue<string>() == "string" && properties.Last().Key == "path"
            && !schema["required"]!.AsArray().Any(r => r!.GetValue<string>() == "path"),
            "the schema lists path (string), optional, after closure | " + schema.ToJsonString());
        Check((properties["path"]?["description"]?.GetValue<string>() ?? "").Contains("closure", StringComparison.Ordinal),
            "the path description says it does not combine with closure | " + properties["path"]?.ToJsonString());
        var description = tool["description"]!.GetValue<string>();
        Check(description.Contains("[--closure | --path guid]", StringComparison.Ordinal) && description.Contains("found", StringComparison.Ordinal),
            "the description shows the CLI usage [--closure | --path guid] and the path envelope's found | " + description);

        // ---- fixture (the P2-87 CLI fixture) ----
        var project = new Project(Guid.Parse("6b000000-0000-4000-8000-000000000099"), 1,
        [
            E(T, "wall"), E(Q, "door", T), E(S, "beam", Q, R, P1), E(P3, "beam", T), E(R, "window", T),
            E(P2, "beam", P3), E(P1, "beam", P2), E(D, "door", W), E(W, "wall", D),
        ]);
        var projectPath = Path.Combine(fixtures, "project.json");
        File.WriteAllText(projectPath, JsonSerializer.Serialize(project), new UTF8Encoding(false));
        var projectBytes = File.ReadAllBytes(projectPath);
        var missing = Path.Combine(fixtures, "absent", "project.json");
        var relative = Path.GetRelativePath(Environment.CurrentDirectory, projectPath);

        // ---- 2. byte equality with the CLI process ----
        var cases = new (string Label, JsonObject Arguments, string[] CliArguments, string? Code, string? Contains)[]
        {
            ("S -> T, default both (R before Q by id)", A(("project_path", projectPath), ("id", S), ("path", T)), [projectPath, "--id", S, "--path", T], null,
                "\"path\":\"" + T + "\",\"found\":true,\"nodes\":[{\"id\":\"" + S + "\",\"kind\":\"beam\"},{\"id\":\"" + R + "\",\"kind\":\"window\"},{\"id\":\"" + T + "\",\"kind\":\"wall\"}]"),
            ("S -> T, upper-case target, prerequisites", A(("project_path", projectPath), ("id", S), ("direction", "prerequisites"), ("path", T.ToUpperInvariant())),
                [projectPath, "--id", S, "--direction", "prerequisites", "--path", T.ToUpperInvariant()], null, "\"direction\":\"prerequisites\""),
            ("S -> T, kind depends_on (the chain)", A(("project_path", projectPath), ("id", S), ("kind", Kinds("depends_on")), ("path", T)),
                [projectPath, "--id", S, "--kind", "depends_on", "--path", T], null, "{\"id\":\"" + P3 + "\",\"kind\":\"beam\"},{\"id\":\"" + T + "\""),
            ("S -> T, kind hosted_by: unreachable", A(("project_path", projectPath), ("id", S), ("kind", Kinds("hosted_by")), ("path", T)),
                [projectPath, "--id", S, "--kind", "hosted_by", "--path", T], null, "\"found\":false,\"nodes\":[],\"edges\":[]"),
            ("R -> Q, prerequisites: unreachable", A(("project_path", projectPath), ("id", R), ("direction", "prerequisites"), ("path", Q)),
                [projectPath, "--id", R, "--direction", "prerequisites", "--path", Q], null, "\"found\":false,\"nodes\":[],\"edges\":[]"),
            ("T -> S, dependents, edges as stored", A(("project_path", projectPath), ("id", T), ("direction", "dependents"), ("path", S)),
                [projectPath, "--id", T, "--direction", "dependents", "--path", S], null, "\"edges\":[{\"dependent\":\"" + R + "\",\"prerequisite\":\"" + T + "\",\"kind\":\"hosted_by\"}"),
            ("W -> D, dependents, kinds hosted_by and depends_on", A(("project_path", projectPath), ("id", W), ("direction", "dependents"), ("kind", Kinds("hosted_by", "depends_on")), ("path", D)),
                [projectPath, "--id", W, "--direction", "dependents", "--kind", "hosted_by", "--kind", "depends_on", "--path", D], null,
                "\"edges\":[{\"dependent\":\"" + D + "\",\"prerequisite\":\"" + W + "\",\"kind\":\"hosted_by\"}]"),
            ("S -> S, A == B", A(("project_path", projectPath), ("id", S), ("path", S)), [projectPath, "--id", S, "--path", S], null,
                "\"found\":true,\"nodes\":[{\"id\":\"" + S + "\",\"kind\":\"beam\"}],\"edges\":[]"),
            ("closure false with a path", A(("project_path", projectPath), ("id", R), ("closure", false), ("path", Q)), [projectPath, "--id", R, "--path", Q], null, "\"found\":true"),
            ("relative project path with a path", A(("project_path", relative), ("id", R), ("path", Q)), [relative, "--id", R, "--path", Q], null, "\"path\":\"" + Q + "\""),
            ("an unknown path target", A(("project_path", projectPath), ("id", S), ("path", Absent)), [projectPath, "--id", S, "--path", Absent], "graph_query_id_unknown", "\"detail\":\"" + Absent + "\""),
            ("an unknown id with an unknown target", A(("project_path", projectPath), ("id", Other), ("path", Absent)), [projectPath, "--id", Other, "--path", Absent], "graph_query_id_unknown", "\"detail\":\"" + Other + "\""),
            ("an unknown id with a known target", A(("project_path", projectPath), ("id", Other), ("path", T)), [projectPath, "--id", Other, "--path", T], "graph_query_id_unknown", "\"detail\":\"" + Other + "\""),
            ("a missing project with a path", A(("project_path", missing), ("id", S), ("path", T)), [missing, "--id", S, "--path", T], "input_not_found", null),
            // ---- 3. without path: the P2-86 bytes ----
            ("S without path", A(("project_path", projectPath), ("id", S)), [projectPath, "--id", S], null, "\"closure\":false,\"nodes\":["),
            ("S closure without path", A(("project_path", projectPath), ("id", S), ("closure", true)), [projectPath, "--id", S, "--closure"], null, "\"closure\":true,\"nodes\":["),
        };
        string? pathLine = null;
        foreach (var (label, arguments, cliArguments, code, contains) in cases)
        {
            var cli = Cli(cliArguments);
            var response = call(Line(arguments));
            var ok = IsResult(response) && Text(response) == cli.Out && IsError(response) == (cli.Exit != 0) && (cli.Exit is 0 or 1);
            Check(ok, label + ": text byte-equal to the CLI stdout, isError = (exit 1) | mcp " + Short(response.ToJsonString()) + " | cli exit " + cli.Exit.ToString(CultureInfo.InvariantCulture) + " " + Short(cli.Out));
            if (code is null) Check(cli.Exit == 0 && cli.Out.StartsWith("{\"status\":\"succeeded\",\"id\":", StringComparison.Ordinal), label + ": succeeds | " + Short(cli.Out));
            else Check(cli.Exit == 1 && cli.Out.StartsWith("{\"status\":\"failed\",\"code\":\"" + code + "\"", StringComparison.Ordinal), label + ": pinned code " + code + " | " + Short(cli.Out));
            if (contains is not null) Check(cli.Out.Contains(contains, StringComparison.Ordinal), label + ": names " + contains + " | " + Short(cli.Out));
            if (!arguments.ContainsKey("path") && code is null)
                Check(!cli.Out.Contains("\"path\"", StringComparison.Ordinal) && !cli.Out.Contains("\"found\"", StringComparison.Ordinal), label + ": no path or found member | " + Short(cli.Out));
            if (label.StartsWith("S -> T, default both", StringComparison.Ordinal)) pathLine = cli.Out;
        }

        // ---- 4. usage-equivalent path arguments are -32602 with the CLI's graph_query_usage detail ----
        var bare = T.Replace("-", "", StringComparison.Ordinal);
        var usage = new (string Label, JsonObject Arguments, string[] CliArguments, string Detail)[]
        {
            ("closure true with a path", A(("project_path", projectPath), ("id", S), ("closure", true), ("path", T)), [projectPath, "--id", S, "--path", T, "--closure"], "conflicting options: --closure and --path"),
            ("a malformed path", A(("project_path", projectPath), ("id", S), ("path", "not-a-guid")), [projectPath, "--id", S, "--path", "not-a-guid"], "malformed guid: not-a-guid"),
            ("a non-hyphenated path", A(("project_path", projectPath), ("id", S), ("path", bare)), [projectPath, "--id", S, "--path", bare], "malformed guid: " + bare),
            ("a blank path", A(("project_path", projectPath), ("id", S), ("path", " ")), [projectPath, "--id", S, "--path", " "], "blank value: --path"),
            ("an empty path", A(("project_path", projectPath), ("id", S), ("path", "")), [projectPath, "--id", S, "--path", ""], "blank value: --path"),
            ("a flag-shaped path", A(("project_path", projectPath), ("id", S), ("path", "--closure")), [projectPath, "--id", S, "--path", "--closure"], "missing value: --path"),
            ("closure true with a malformed path", A(("project_path", projectPath), ("id", S), ("closure", true), ("path", "x")), [projectPath, "--id", S, "--path", "x", "--closure"], "malformed guid: x"),
        };
        foreach (var (label, arguments, cliArguments, pinned) in usage)
        {
            var cli = Cli(cliArguments);
            string? detail = null;
            try { detail = JsonNode.Parse(cli.Out)?["detail"]?.GetValue<string>(); } catch (JsonException) { }
            Check(cli.Exit == 1 && cli.Out.StartsWith("{\"status\":\"failed\",\"code\":\"graph_query_usage\",\"detail\":", StringComparison.Ordinal) && detail == pinned,
                "fixture: the CLI refuses " + label + " as graph_query_usage: " + pinned + " | exit " + cli.Exit.ToString(CultureInfo.InvariantCulture) + " " + Short(cli.Out));
            var response = call(Line(arguments));
            Check(ErrorCode(response) == -32602 && response["result"] is null && ErrorMessage(response) == UsagePrefix + detail,
                label + " is -32602 \"" + UsagePrefix + "<the CLI detail>\" | " + Short(response.ToJsonString()) + " | cli " + Short(cli.Out));
        }
        var typed = new (string Label, string Arguments, string Message)[]
        {
            ("a lone-surrogate path", "{\"project_path\":" + JsonSerializer.Serialize(projectPath) + ",\"id\":\"" + S + "\",\"path\":\"\\ud800\"}", UsagePrefix + "path is not valid text"),
            ("a numeric path", "{\"project_path\":" + JsonSerializer.Serialize(projectPath) + ",\"id\":\"" + S + "\",\"path\":1}", "invalid_params: path must be string"),
            ("a null path", "{\"project_path\":" + JsonSerializer.Serialize(projectPath) + ",\"id\":\"" + S + "\",\"path\":null}", "invalid_params: path must be string"),
            ("an array path", "{\"project_path\":" + JsonSerializer.Serialize(projectPath) + ",\"id\":\"" + S + "\",\"path\":[\"" + T + "\"]}", "invalid_params: path must be string"),
            ("an object path", "{\"project_path\":" + JsonSerializer.Serialize(projectPath) + ",\"id\":\"" + S + "\",\"path\":{}}", "invalid_params: path must be string"),
        };
        foreach (var (label, arguments, message) in typed)
        {
            var response = call(RawLine(arguments));
            Check(ErrorCode(response) == -32602 && response["result"] is null && ErrorMessage(response) == message, label + " is -32602 \"" + message + "\" | " + Short(response.ToJsonString()));
        }

        // ---- 5. read-only ----
        Check(File.ReadAllBytes(projectPath).AsSpan().SequenceEqual(projectBytes)
            && Directory.GetFileSystemEntries(fixtures, "*", SearchOption.AllDirectories).Select(entry => Path.GetFileName(entry)).SequenceEqual(["project.json"], StringComparer.Ordinal),
            "the fixture directory keeps exactly project.json with its bytes; a missing project is not created");

        // ---- 6. the real Release Bim.Mcp.dll over stdio ----
        {
            var stdin = Line(A(("project_path", projectPath), ("id", S), ("path", T))) + "\n"
                + Line(A(("project_path", projectPath), ("id", S), ("path", T), ("closure", true))) + "\n";
            var lines = mcpProcess(stdin).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();
            Check(lines.Length == 2, "the real Bim.Mcp.dll answers two lines | " + Short(string.Join(" / ", lines)));
            if (lines.Length == 2)
            {
                var parsed = lines.Select(l => JsonNode.Parse(l)!.AsObject()).ToArray();
                Check(pathLine is not null && IsResult(parsed[0]) && !IsError(parsed[0]) && Text(parsed[0]) == pathLine, "real server: a path query equals the CLI stdout | " + Short(lines[0]));
                Check(ErrorCode(parsed[1]) == -32602 && ErrorMessage(parsed[1]) == UsagePrefix + "conflicting options: --closure and --path",
                    "real server: closure with path is -32602 with the CLI detail | " + Short(lines[1]));
            }
        }

        // ---- 7. static ----
        {
            var toolPath = Path.Combine(root, "interfaces", "mcp", "GraphQueryTool.cs");
            var toolCode = File.Exists(toolPath) ? DocUpdateLinkTests.CodeOf(File.ReadAllText(toolPath)) : "";
            Check(toolCode.Contains("\"--path\"", StringComparison.Ordinal) && toolCode.Contains("PathParameter = \"path\"", StringComparison.Ordinal),
                "the tool maps its path argument to the verb's --path option");
            Check(System.Text.RegularExpressions.Regex.Matches(toolCode, @"\bGraphQueryCommand\s*\.\s*Query\s*\(").Count == 1, "the tool still calls GraphQueryCommand.Query exactly once");
        }
    }
}
