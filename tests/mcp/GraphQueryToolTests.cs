using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bim.Core;

// P2-86: the read-only MCP tool graph_query, the MCP face of the P2-85 CLI verb `graph-query project.json --id guid
// [--direction prerequisites|dependents|both] [--kind k]... [--closure]` (interfaces/cli/GraphQueryCommand.cs), run
// through the verb's shared handler GraphQueryCommand.Query.
// Oracles:
//   1. tools/list: listed once right after skill_list, read-only (description names the CLI verb graph-query),
//      _meta permission_level read and annotations readOnlyHint true only; the schema has exactly project_path (string),
//      id (string), direction (string), kind (array), closure (boolean) and (P1-91, tests/mcp/GraphQueryPathToolTests.cs)
//      path (string), required [project_path, id], no other property.
//   2. Byte equality with the real CLI process: for every pinned argument set (examples/after.json: the wall with the
//      default direction both, the plan's prerequisites, the wall's dependents with kind [depends_on]; a generated
//      fixture: the level, wall 1 with two kinds, the door's prerequisites closure with an upper-case id, wall 1's
//      hosted_by dependents, a relative project path) and every typed non-usage refusal (an unknown id, a missing project
//      file, a file that is not JSON, a JSON file that is not a Project, a dangling dependency, a duplicated id) the tool
//      text equals the CLI stdout line without its newline and isError equals (CLI exit 1); each pinned code is checked.
//   3. What the CLI refuses as graph_query_usage is JSON-RPC -32602 (never a tool result) with the message
//      "invalid_params: graph_query_usage: " + the CLI's detail for the same argument list (malformed and non-hyphenated
//      guids, a bad direction, a bad kind, a repeated kind, a blank or flag-shaped id, a blank or flag-shaped project, a
//      flag-shaped direction); MCP-only shapes are -32602 too (an empty or non-string kind array, a lone-surrogate string,
//      a missing id or project_path, null or wrongly typed values, an unknown argument).
//   4. A NUL project path (cannot travel in a process argument) is the CLI's input_path_invalid line, isError.
//   5. Read-only: examples/after.json and the fixture directory are unchanged (paths and bytes); a missing project is
//      not created.
//   6. The real Release Bim.Mcp.dll over stdio answers one success, one refusal and one -32602 with the CLI bytes.
//   7. Static: the tool calls GraphQueryCommand.Query once and has no graph, reader, serializer, file, path or Console.Out
//      path of its own; no interfaces/mcp source calls GraphQueryCommand.Run; the CLI Run prints Query's envelope; the four
//      csprojs compiling McpServer.cs compile the CLI GraphQueryCommand.cs and the tool; the Release Bim.Mcp.dll defines
//      Bim.Cli.GraphQueryCommand with Query.
internal static class GraphQueryToolTests
{
    const string ToolName = "graph_query";
    const string UsagePrefix = "invalid_params: graph_query_usage: ";
    const string Level = "0a000000-0000-4000-8000-000000000001";
    const string Wall1 = "1b000000-0000-4000-8000-000000000002";
    const string Wall2 = "2c000000-0000-4000-8000-000000000003";
    const string Door = "3d000000-0000-4000-8000-000000000004";
    const string Space = "4e000000-0000-4000-8000-000000000005";
    const string Absent = "5f000000-0000-4000-8000-000000000006";
    const string ExampleWall = "00000000-0000-0000-0000-000000000002";
    const string ExamplePlan = "00000000-0000-0000-0000-000000000003";

    public static void Run(string root, string work, string dotnet, string cliDll, Func<string, JsonObject> call, Func<string, string> mcpProcess, Action<bool, string> check)
    {
        void Check(bool condition, string name) => check(condition, "graph_query: " + name);
        try { Checks(root, work, dotnet, cliDll, call, mcpProcess, Check); }
        catch (Exception error) { Check(false, "oracle threw " + error.GetType().Name + ": " + error.Message); }
    }

    static Element E(string id, string kind, params string[] dependencies) =>
        new(Guid.Parse(id), kind, [0.0], dependencies.Select(Guid.Parse).ToArray(), new Provenance("graph-query-tool-tests", "unit"));

    static void Checks(string root, string work, string dotnet, string cliDll, Func<string, JsonObject> call, Func<string, string> mcpProcess, Action<bool, string> Check)
    {
        static string Short(string text) => text.Length > 600 ? text[..600] + "..." : text;
        var scratch = Path.Combine(work, "graph-query-mcp");
        var fixtures = Path.Combine(scratch, "fixtures");
        Directory.CreateDirectory(fixtures);
        var example = Path.GetFullPath(Path.Combine(root, "examples", "after.json"));
        byte[] exampleBytes = File.Exists(example) ? File.ReadAllBytes(example) : [];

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
        var id = 8600;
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
        var names = listed.Select(t => t!["name"]!.GetValue<string>()).ToArray();
        Check(names.Count(n => n == ToolName) == 1 && Array.IndexOf(names, ToolName) == Array.IndexOf(names, "skill_list") + 1,
            "listed once, right after skill_list [" + string.Join(",", names.Take(19)) + "]");
        var tool = listed.FirstOrDefault(t => t!["name"]!.GetValue<string>() == ToolName);
        if (tool is null) return;
        var description = tool["description"]!.GetValue<string>();
        Check(description.Contains("graph-query", StringComparison.Ordinal) && description.Contains("read-only", StringComparison.OrdinalIgnoreCase),
            "described read-only, naming the CLI verb graph-query");
        Check(tool["_meta"]?["bim-agentic-os/permission_level"]?.GetValue<string>() == "read" && tool["annotations"]?["readOnlyHint"]?.GetValue<bool>() == true
            && tool["annotations"]!.AsObject().Count == 1, "lists _meta permission_level read and annotations readOnlyHint true only");
        var schema = tool["inputSchema"]!.AsObject();
        var properties = schema["properties"]!.AsObject();
        Check(string.Join(",", properties.Select(p => p.Key + ":" + p.Value!["type"]!.GetValue<string>())) == "project_path:string,id:string,direction:string,kind:array,closure:boolean,path:string"
            && string.Join(",", schema["required"]!.AsArray().Select(r => r!.GetValue<string>())) == "project_path,id" && schema["additionalProperties"]!.GetValue<bool>() == false,
            "schema: project_path and id (strings) required, optional direction (string), kind (array), closure (boolean), path (string), no other property | " + schema.ToJsonString());

        // ---- fixtures ----
        var project = new Project(Guid.Parse("6a000000-0000-4000-8000-000000000099"), 1,
        [
            E(Space, "space", Wall2, Wall1, Level),
            E(Door, "door", Wall1, Level),
            E(Wall2, "wall", Level),
            E(Wall1, "wall", Level),
            E(Level, "level"),
        ]);
        var projectPath = Path.Combine(fixtures, "project.json");
        File.WriteAllText(projectPath, JsonSerializer.Serialize(project), new UTF8Encoding(false));
        var notJson = Path.Combine(fixtures, "not-json.json");
        File.WriteAllText(notJson, "{ \"Id\": ", new UTF8Encoding(false));
        var notProject = Path.Combine(fixtures, "not-project.json");
        File.WriteAllText(notProject, "{\"Id\":\"6a000000-0000-4000-8000-000000000099\",\"Revision\":1}", new UTF8Encoding(false));
        var dangling = Path.Combine(fixtures, "dangling.json");
        File.WriteAllText(dangling, JsonSerializer.Serialize(new Project(project.Id, 1, [E(Wall1, "wall", Absent)])), new UTF8Encoding(false));
        var duplicate = Path.Combine(fixtures, "duplicate.json");
        File.WriteAllText(duplicate, JsonSerializer.Serialize(new Project(project.Id, 1, [E(Wall1, "wall"), E(Wall1, "wall")])), new UTF8Encoding(false));
        var missing = Path.Combine(fixtures, "absent", "project.json");
        var fixtureDigest = TreeDigest(fixtures);
        var relative = Path.GetRelativePath(Environment.CurrentDirectory, projectPath);

        // ---- 2. byte equality with the CLI process ----
        var cases = new (string Label, JsonObject Arguments, string[] CliArguments, string? Code, string? Contains)[]
        {
            ("after.json wall, default direction both", A(("project_path", example), ("id", ExampleWall)), [example, "--id", ExampleWall], null,
                "\"direction\":\"both\",\"edge_kinds\":[\"bounds\",\"depends_on\",\"hosted_by\",\"on_level\"],\"closure\":false,\"nodes\":[{\"id\":\"" + ExamplePlan + "\",\"kind\":\"plan\"}]"),
            ("after.json plan prerequisites", A(("project_path", example), ("id", ExamplePlan), ("direction", "prerequisites")), [example, "--id", ExamplePlan, "--direction", "prerequisites"], null,
                "\"edges\":[{\"dependent\":\"" + ExamplePlan + "\",\"prerequisite\":\"" + ExampleWall + "\",\"kind\":\"depends_on\"}]"),
            ("after.json wall dependents, kind depends_on", A(("project_path", example), ("id", ExampleWall), ("direction", "dependents"), ("kind", Kinds("depends_on"))),
                [example, "--id", ExampleWall, "--direction", "dependents", "--kind", "depends_on"], null, "\"edge_kinds\":[\"depends_on\"]"),
            ("after.json wall, kind on_level only (no edges)", A(("project_path", example), ("id", ExampleWall), ("kind", Kinds("on_level"))),
                [example, "--id", ExampleWall, "--kind", "on_level"], null, "\"nodes\":[],\"edges\":[]"),
            ("generated level, defaults", A(("project_path", projectPath), ("id", Level)), [projectPath, "--id", Level], null, "\"kind\":\"level\",\"direction\":\"both\""),
            ("generated wall 1, two kinds", A(("project_path", projectPath), ("id", Wall1), ("kind", Kinds("on_level", "bounds"))),
                [projectPath, "--id", Wall1, "--kind", "on_level", "--kind", "bounds"], null, "\"edge_kinds\":[\"bounds\",\"on_level\"]"),
            ("generated door prerequisites closure, upper-case id", A(("project_path", projectPath), ("id", Door.ToUpperInvariant()), ("direction", "prerequisites"), ("closure", true)),
                [projectPath, "--id", Door.ToUpperInvariant(), "--direction", "prerequisites", "--closure"], null, "\"id\":\"" + Door + "\",\"kind\":\"door\""),
            ("generated wall 1 hosted_by dependents", A(("project_path", projectPath), ("id", Wall1), ("direction", "dependents"), ("kind", Kinds("hosted_by"))),
                [projectPath, "--id", Wall1, "--direction", "dependents", "--kind", "hosted_by"], null, "\"nodes\":[{\"id\":\"" + Door + "\",\"kind\":\"door\"}]"),
            ("closure false adds nothing", A(("project_path", projectPath), ("id", Wall2), ("closure", false)), [projectPath, "--id", Wall2], null, "\"closure\":false"),
            ("relative project path", A(("project_path", relative), ("id", Space)), [relative, "--id", Space], null, "\"kind\":\"space\""),
            ("an unknown id", A(("project_path", projectPath), ("id", Absent)), [projectPath, "--id", Absent], "graph_query_id_unknown", "\"detail\":\"" + Absent + "\""),
            ("a missing project file", A(("project_path", missing), ("id", Level)), [missing, "--id", Level], "input_not_found", null),
            ("a file that is not JSON", A(("project_path", notJson), ("id", Level)), [notJson, "--id", Level], "graph_query_project_invalid", null),
            ("a JSON file that is not a Project", A(("project_path", notProject), ("id", Level)), [notProject, "--id", Level], "graph_query_project_invalid", null),
            ("a dangling dependency", A(("project_path", dangling), ("id", Wall1)), [dangling, "--id", Wall1], "missing_dependency", null),
            ("a duplicated id", A(("project_path", duplicate), ("id", Wall1)), [duplicate, "--id", Wall1], "duplicate_id", null),
        };
        string? successLine = null, refusalLine = null;
        foreach (var (label, arguments, cliArguments, code, contains) in cases)
        {
            var cli = Cli(cliArguments);
            var response = call(Line(arguments));
            var ok = IsResult(response) && Text(response) == cli.Out && IsError(response) == (cli.Exit != 0) && (cli.Exit is 0 or 1);
            Check(ok, label + ": text byte-equal to the CLI stdout, isError = (exit 1) | mcp " + Short(response.ToJsonString()) + " | cli exit " + cli.Exit.ToString(CultureInfo.InvariantCulture) + " " + Short(cli.Out));
            if (code is null) Check(cli.Exit == 0 && cli.Out.StartsWith("{\"status\":\"succeeded\",\"id\":", StringComparison.Ordinal), label + ": succeeds | " + Short(cli.Out));
            else Check(cli.Exit == 1 && cli.Out.StartsWith("{\"status\":\"failed\",\"code\":\"" + code + "\"", StringComparison.Ordinal), label + ": pinned code " + code + " | " + Short(cli.Out));
            if (contains is not null) Check(cli.Out.Contains(contains, StringComparison.Ordinal), label + ": names " + contains + " | " + Short(cli.Out));
            if (label == "generated level, defaults") successLine = cli.Out;
            if (label == "an unknown id") refusalLine = cli.Out;
        }

        // ---- 3. usage-equivalent arguments are -32602 with the CLI's graph_query_usage detail ----
        var usage = new (string Label, JsonObject Arguments, string[] CliArguments)[]
        {
            ("a malformed guid", A(("project_path", projectPath), ("id", "not-a-guid")), [projectPath, "--id", "not-a-guid"]),
            ("a non-hyphenated guid", A(("project_path", projectPath), ("id", Wall1.Replace("-", "", StringComparison.Ordinal))), [projectPath, "--id", Wall1.Replace("-", "", StringComparison.Ordinal)]),
            ("a blank id", A(("project_path", projectPath), ("id", " ")), [projectPath, "--id", " "]),
            ("a flag-shaped id", A(("project_path", projectPath), ("id", "--closure")), [projectPath, "--id", "--closure"]),
            ("a bad direction", A(("project_path", projectPath), ("id", Wall1), ("direction", "up")), [projectPath, "--id", Wall1, "--direction", "up"]),
            ("a flag-shaped direction", A(("project_path", projectPath), ("id", Wall1), ("direction", "--x")), [projectPath, "--id", Wall1, "--direction", "--x"]),
            ("a bad kind", A(("project_path", projectPath), ("id", Wall1), ("kind", Kinds("hosts"))), [projectPath, "--id", Wall1, "--kind", "hosts"]),
            ("a repeated kind", A(("project_path", projectPath), ("id", Wall1), ("kind", Kinds("bounds", "bounds"))), [projectPath, "--id", Wall1, "--kind", "bounds", "--kind", "bounds"]),
            ("a blank project path", A(("project_path", " "), ("id", Wall1)), [" ", "--id", Wall1]),
            ("a flag-shaped project path", A(("project_path", "--x"), ("id", Wall1)), ["--x", "--id", Wall1]),
        };
        foreach (var (label, arguments, cliArguments) in usage)
        {
            var cli = Cli(cliArguments);
            string? detail = null;
            try { detail = JsonNode.Parse(cli.Out)?["detail"]?.GetValue<string>(); } catch (JsonException) { }
            Check(cli.Exit == 1 && cli.Out.StartsWith("{\"status\":\"failed\",\"code\":\"graph_query_usage\",\"detail\":", StringComparison.Ordinal) && detail is not null,
                "fixture: the CLI refuses " + label + " as graph_query_usage | exit " + cli.Exit.ToString(CultureInfo.InvariantCulture) + " " + Short(cli.Out));
            var response = call(Line(arguments));
            Check(ErrorCode(response) == -32602 && response["result"] is null && ErrorMessage(response) == UsagePrefix + detail,
                label + " is -32602 \"" + UsagePrefix + "<the CLI detail>\" | " + Short(response.ToJsonString()) + " | cli " + Short(cli.Out));
        }
        var mcpOnly = new (string Label, string Arguments)[]
        {
            ("an empty kind array", "{\"project_path\":" + JsonSerializer.Serialize(projectPath) + ",\"id\":\"" + Wall1 + "\",\"kind\":[]}"),
            ("a numeric kind entry", "{\"project_path\":" + JsonSerializer.Serialize(projectPath) + ",\"id\":\"" + Wall1 + "\",\"kind\":[1]}"),
            ("a null kind entry", "{\"project_path\":" + JsonSerializer.Serialize(projectPath) + ",\"id\":\"" + Wall1 + "\",\"kind\":[null]}"),
            ("a lone-surrogate kind entry", "{\"project_path\":" + JsonSerializer.Serialize(projectPath) + ",\"id\":\"" + Wall1 + "\",\"kind\":[\"\\ud800\"]}"),
            ("a lone-surrogate id", "{\"project_path\":" + JsonSerializer.Serialize(projectPath) + ",\"id\":\"\\ud800\"}"),
            ("a lone-surrogate project path", "{\"project_path\":\"\\ud800\",\"id\":\"" + Wall1 + "\"}"),
            ("a lone-surrogate direction", "{\"project_path\":" + JsonSerializer.Serialize(projectPath) + ",\"id\":\"" + Wall1 + "\",\"direction\":\"\\ud800\"}"),
            ("no id", "{\"project_path\":" + JsonSerializer.Serialize(projectPath) + "}"),
            ("no project path", "{\"id\":\"" + Wall1 + "\"}"),
            ("no arguments", "{}"),
            ("a null direction", "{\"project_path\":" + JsonSerializer.Serialize(projectPath) + ",\"id\":\"" + Wall1 + "\",\"direction\":null}"),
            ("a string kind", "{\"project_path\":" + JsonSerializer.Serialize(projectPath) + ",\"id\":\"" + Wall1 + "\",\"kind\":\"bounds\"}"),
            ("a string closure", "{\"project_path\":" + JsonSerializer.Serialize(projectPath) + ",\"id\":\"" + Wall1 + "\",\"closure\":\"true\"}"),
            ("an unknown argument", "{\"project_path\":" + JsonSerializer.Serialize(projectPath) + ",\"id\":\"" + Wall1 + "\",\"depth\":2}"),
        };
        foreach (var (label, arguments) in mcpOnly)
        {
            var response = call(RawLine(arguments));
            Check(ErrorCode(response) == -32602 && response["result"] is null && (ErrorMessage(response) ?? "").StartsWith("invalid_params", StringComparison.Ordinal),
                label + " is -32602 | " + Short(response.ToJsonString()));
        }

        // ---- 4. a NUL project path: the CLI's input_path_invalid line ----
        {
            var response = call(Line(A(("project_path", Path.Combine(fixtures, "a\0b.json")), ("id", Level))));
            Check(IsResult(response) && IsError(response) && Text(response) == "{\"status\":\"failed\",\"code\":\"input_path_invalid\"}",
                "a NUL project path is the CLI's input_path_invalid line, isError | " + Short(response.ToJsonString()));
        }

        // ---- 5. read-only ----
        Check(exampleBytes.Length > 0 && File.ReadAllBytes(example).AsSpan().SequenceEqual(exampleBytes), "examples/after.json is unchanged");
        Check(TreeDigest(fixtures) == fixtureDigest, "the fixture directory is unchanged (paths and bytes)");
        Check(!File.Exists(missing) && !Directory.Exists(Path.GetDirectoryName(missing)), "a missing project file is not created");

        // ---- 6. the real Release Bim.Mcp.dll over stdio ----
        {
            var stdin = Line(A(("project_path", projectPath), ("id", Level))) + "\n" + Line(A(("project_path", projectPath), ("id", Absent))) + "\n"
                + Line(A(("project_path", projectPath), ("id", Wall1), ("direction", "up"))) + "\n";
            var lines = mcpProcess(stdin).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();
            Check(lines.Length == 3, "the real Bim.Mcp.dll answers three lines | " + Short(string.Join(" / ", lines)));
            if (lines.Length == 3)
            {
                var parsed = lines.Select(l => JsonNode.Parse(l)!.AsObject()).ToArray();
                Check(successLine is not null && IsResult(parsed[0]) && !IsError(parsed[0]) && Text(parsed[0]) == successLine, "real server: a query equals the CLI stdout | " + Short(lines[0]));
                Check(refusalLine is not null && IsResult(parsed[1]) && IsError(parsed[1]) && Text(parsed[1]) == refusalLine, "real server: graph_query_id_unknown equals the CLI stdout | " + Short(lines[1]));
                Check(ErrorCode(parsed[2]) == -32602 && ErrorMessage(parsed[2]) == UsagePrefix + "invalid direction: up", "real server: a bad direction is -32602 with the CLI detail | " + Short(lines[2]));
            }
            Check(TreeDigest(fixtures) == fixtureDigest, "the fixture directory is unchanged after the real server ran");
        }

        // ---- 7. static ----
        {
            static string CodeOf(string text) => DocUpdateLinkTests.CodeOf(text);
            var toolPath = Path.Combine(root, "interfaces", "mcp", "GraphQueryTool.cs");
            Check(File.Exists(toolPath), "interfaces/mcp/GraphQueryTool.cs exists");
            var toolCode = File.Exists(toolPath) ? CodeOf(File.ReadAllText(toolPath)) : "";
            Check(System.Text.RegularExpressions.Regex.Matches(toolCode, @"\bGraphQueryCommand\s*\.\s*Query\s*\(").Count == 1, "the tool calls the CLI handler GraphQueryCommand.Query once");
            var inlined = new[] { "SemanticGraph", "BoundedInput", "Deserialize", "JsonSerializer", "JsonObject", "Utf8JsonWriter", "Guid.", "EdgesOf", "Closure(", "Neighbours(",
                "File.", "FileStream", "Directory.", "Path.", "Console.SetOut", "Console.Out", "Environment.ExitCode", "GraphQueryCommand.Run(", "IntentPlan.", "WriteDiagnostic" }
                .Where(api => toolCode.Contains(api, StringComparison.Ordinal)).ToArray();
            Check(inlined.Length == 0, "the tool has no graph, reader, serializer, path, file or Console.Out path of its own [" + string.Join(", ", inlined) + "]");
            var mcpDir = Path.Combine(root, "interfaces", "mcp");
            var runUsers = Directory.GetFiles(mcpDir, "*.cs", SearchOption.AllDirectories)
                .Where(f => !Path.GetRelativePath(mcpDir, f).Split(Path.DirectorySeparatorChar).Any(s => s is "bin" or "obj"))
                .Where(f => System.Text.RegularExpressions.Regex.IsMatch(CodeOf(File.ReadAllText(f)), @"\bGraphQueryCommand\s*\.\s*Run\b|\busing\s+static\s+(?:global\s*::\s*)?(?:Bim\s*\.\s*Cli\s*\.\s*)?GraphQueryCommand\b"))
                .Select(f => Path.GetFileName(f)).ToArray();
            Check(runUsers.Length == 0, "no interfaces/mcp source calls GraphQueryCommand.Run or imports it with using static [" + string.Join(", ", runUsers) + "]");
            var command = System.Text.RegularExpressions.Regex.Replace(CodeOf(File.ReadAllText(Path.Combine(root, "interfaces", "cli", "GraphQueryCommand.cs"))), @"\s+", "");
            Check(command.Contains("varenvelope=Query(args,out_);", StringComparison.Ordinal) && command.Contains("publicstaticIntentEnvelopeQuery(string[]args,outstring?usage)", StringComparison.Ordinal),
                "the CLI verb prints the envelope of the very handler the tool runs (Run prints Query(args))");
            foreach (var csproj in new[] { Path.Combine(root, "interfaces", "mcp", "Bim.Mcp.csproj"), Path.Combine(root, "tests", "mcp", "Bim.Mcp.Tests.csproj"),
                Path.Combine(root, "tests", "cli", "Bim.Cli.Tests.csproj"), Path.Combine(root, "tests", "revit-commands", "Bim.RevitCommands.Tests.csproj") })
            {
                var files = DocUpdateLinkTests.Compiled(File.ReadAllText(csproj), Path.GetDirectoryName(csproj)!).SelectMany(c => c.Files).Select(f => f.Replace('\\', '/')).ToArray();
                var server = Path.GetFileName(csproj) == "Bim.Mcp.csproj";
                Check(files.Any(f => f.EndsWith("interfaces/cli/GraphQueryCommand.cs", StringComparison.Ordinal))
                    && (server ? File.Exists(toolPath) : files.Any(f => f.EndsWith("interfaces/mcp/GraphQueryTool.cs", StringComparison.Ordinal))),
                    Path.GetFileName(csproj) + " compiles the CLI GraphQueryCommand.cs and the tool (shared source, not a copy)");
            }
            var mcpDll = Path.Combine(root, "interfaces", "mcp", "bin", "Release", "net8.0", "Bim.Mcp.dll");
            var methods = PlanLayoutsWriteLinkTests.MethodsOf(mcpDll, "Bim.Cli", "GraphQueryCommand");
            Check(methods is not null && methods.Contains("Query"), "the Release Bim.Mcp.dll defines Bim.Cli.GraphQueryCommand with Query [" + string.Join(", ", methods ?? []) + "]");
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
