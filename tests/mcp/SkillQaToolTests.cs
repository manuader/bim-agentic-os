using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Bim.Core;

// P5-83: the read-only MCP tool skill_qa, the MCP face of the P5-81 CLI verb `skill-qa project.json [--skills dir]
// [--pack id]...` without the P5-82 --bcf options, run through the verb's shared read-only handler SkillQaReport.Query
// (interfaces/cli/SkillQaReport.cs, split from SkillQaCommand.cs so that the server compiles no BCF writer and no Bim.Gltf
// output rule).
// Oracles:
//   1. tools/list: listed once right after graph_query, read-only (description names the CLI verb skill-qa), _meta
//      permission_level read and annotations readOnlyHint true only; the schema has exactly project_path (string),
//      skills_path (string), pack (array), required [project_path], no other property (no bcf).
//   2. Byte equality with the real CLI process: for every pinned argument set (a clean fixture with the default skills
//      directory, exit 0; a failing fixture, a succeeded line with exit 1 so isError true; a hostless door with the
//      element pack, not evaluable error, exit 1; the element pack alone; both qa packs; an explicit skills_path with a
//      trailing separator; examples/after.json; a relative project path) and every typed non-usage refusal (an unknown
//      pack, a non-qa pack, a missing project file, a file that is not JSON, an element with a null kind, duplicated
//      element ids, a missing skills directory, an empty skills directory) the tool text equals the CLI stdout line
//      without its newline and isError equals (CLI exit 1); each pinned code and exit is checked.
//   3. What the CLI refuses as skill_qa_usage is JSON-RPC -32602 (never a tool result) with the message
//      "invalid_params: skill_qa_usage: " + the MCP usage detail (P5-84; formerly the CLI's detail) for the same argument list (a blank or flag-shaped project,
//      "--bcf" as project, a blank or flag-shaped skills path, a repeated pack, a blank or flag-shaped pack); MCP-only
//      shapes are -32602 too (a NUL project path or pack with the usage detail, an empty or non-string pack array, a
//      lone-surrogate string, a missing project_path, null or wrongly typed values, the unknown arguments bcf and
//      bcf_timestamp).
//   4. Read-only: examples/after.json, the fixture directory and the repository skills/ are unchanged (paths and bytes);
//      a missing project or skills directory is not created; no .bcf/.bcfzip file appears.
//   5. The real Release Bim.Mcp.dll over stdio answers one success, one refusal and one -32602 with the CLI bytes.
//   6. Static: the tool calls SkillQaReport.Query once and has no loader, resolver, validator, reader, serializer, file,
//      path, BCF, glTF or Console.Out path of its own; no interfaces/mcp source names SkillQaCommand; SkillQaReport.cs
//      names no Gltf/Bcf type, no WriteNew and no file write; SkillQaCommand.cs runs SkillQaReport.Parse and
//      SkillQaReport.Evaluate once each and duplicates no QA step; Bim.Mcp.csproj compiles SkillQaReport.cs and does NOT
//      compile SkillQaCommand.cs (self-tested on synthetic csprojs), and the three test csprojs compiling McpServer.cs
//      link SkillQaReport.cs and SkillQaTool.cs but not SkillQaCommand.cs; the Release Bim.Mcp.dll defines
//      Bim.Cli.SkillQaReport with Query and Evaluate and has no Bim.Cli.SkillQaCommand type.
internal static class SkillQaToolTests
{
    const string ToolName = "skill_qa";
    const string UsagePrefix = "invalid_params: skill_qa_usage: ";
    // P5-84: the -32602 usage detail is the MCP tool's own (tests/mcp/SkillQaRefusalToolTests.cs pins it), not the CLI's --bcf usage text.
    const string McpUsage = "usage: skill_qa {project_path, skills_path?, pack?}: project_path and skills_path are paths, pack a non-empty array of distinct pack ids; every value is non-blank text without NUL that does not start with --";
    const string ElementPack = "bim.qa.element-basics";
    const string RoomPack = "bim.qa.room-basics";
    static readonly Provenance Origin = new("skill-qa-tool-tests", "unit");
    static readonly Guid LevelId = Guid.Parse("00000000-0000-4000-8000-000000000b01");
    static readonly Guid WallId = Guid.Parse("00000000-0000-4000-8000-000000000b10");
    static readonly Guid Wall2Id = Guid.Parse("00000000-0000-4000-8000-000000000b11");
    static readonly Guid DoorId = Guid.Parse("00000000-0000-4000-8000-000000000b20");
    static readonly Guid WindowId = Guid.Parse("00000000-0000-4000-8000-000000000b30");
    static readonly Guid SpaceId = Guid.Parse("00000000-0000-4000-8000-000000000b40");

    static Element Level() => new(LevelId, "level", new[] { 0.0 }, Array.Empty<Guid>(), Origin);
    static Element Wall(Guid id, double ax, double ay, double bx, double by, double thickness) =>
        new(id, "wall", new[] { ax, ay, bx, by, 2.7, thickness }, new[] { LevelId }, Origin);
    static Element Opening(string kind, Guid id, double ax, double bx, double sill, double height, params Guid[] dependencies) =>
        new(id, kind, new[] { ax, 0, bx, 0, sill, height }, dependencies.Length == 0 ? new[] { LevelId, WallId } : dependencies, Origin);
    static Element Space() => new(SpaceId, "space", new[] { 0.1, 0.1, 3.8, 3.8 }, new[] { LevelId, WallId, Wall2Id }, Origin);
    static Project Model(params Element[] elements) => new(Guid.Parse("00000000-0000-4000-8000-000000000bff"), 0, elements);

    public static void Run(string root, string work, string dotnet, string cliDll, Func<string, JsonObject> call, Func<string, string> mcpProcess, Action<bool, string> check)
    {
        void Check(bool condition, string name) => check(condition, "skill_qa: " + name);
        try { Checks(root, work, dotnet, cliDll, call, mcpProcess, Check); }
        catch (Exception error) { Check(false, "oracle threw " + error.GetType().Name + ": " + error.Message); }
    }

    static void Checks(string root, string work, string dotnet, string cliDll, Func<string, JsonObject> call, Func<string, string> mcpProcess, Action<bool, string> Check)
    {
        static string Short(string text) => text.Length > 600 ? text[..600] + "..." : text;
        var scratch = Path.Combine(work, "skill-qa-mcp");
        var fixtures = Path.Combine(scratch, "fixtures");
        Directory.CreateDirectory(fixtures);
        var example = Path.GetFullPath(Path.Combine(root, "examples", "after.json"));
        byte[] exampleBytes = File.Exists(example) ? File.ReadAllBytes(example) : [];
        var skills = Path.GetFullPath(Path.Combine(root, "skills"));
        var skillsDigest = TreeDigest(skills);

        (int Exit, string Out, string Err) Cli(params string[] arguments)
        {
            var start = new ProcessStartInfo(dotnet) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = new UTF8Encoding(false) };
            start.ArgumentList.Add(cliDll);
            start.ArgumentList.Add("skill-qa");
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
        var id = 8300;
        string Line(JsonObject arguments) => new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = ++id, ["method"] = "tools/call",
            ["params"] = new JsonObject { ["name"] = ToolName, ["arguments"] = arguments },
        }.ToJsonString();
        string RawLine(string arguments) => "{\"jsonrpc\":\"2.0\",\"id\":" + (++id).ToString(CultureInfo.InvariantCulture)
            + ",\"method\":\"tools/call\",\"params\":{\"name\":\"skill_qa\",\"arguments\":" + arguments + "}}";
        static string Text(JsonObject response) => response["result"]!["content"]![0]!["text"]!.GetValue<string>();
        static bool IsError(JsonObject response) => response["result"]!["isError"]!.GetValue<bool>();
        static bool IsResult(JsonObject response) => response["result"] is JsonObject result && result["content"] is JsonArray && !response.ContainsKey("error");
        static int? ErrorCode(JsonObject response) => response["error"]?["code"]?.GetValue<int>();
        static string? ErrorMessage(JsonObject response) => response["error"]?["message"]?.GetValue<string>();
        static JsonObject A(params (string Key, JsonNode? Value)[] pairs) { var o = new JsonObject(); foreach (var (k, v) in pairs) o[k] = v; return o; }
        static JsonArray Packs(params string[] packs) => new(packs.Select(p => (JsonNode?)JsonValue.Create(p)).ToArray());

        // ---- 1. tools/list ----
        var listed = call(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 2, ["method"] = "tools/list" }.ToJsonString())["result"]!["tools"]!.AsArray();
        var names = listed.Select(t => t!["name"]!.GetValue<string>()).ToArray();
        Check(names.Count(n => n == ToolName) == 1 && Array.IndexOf(names, ToolName) == Array.IndexOf(names, "graph_query") + 1,
            "listed once, right after graph_query [" + string.Join(",", names.Take(20)) + "]");
        var tool = listed.FirstOrDefault(t => t!["name"]!.GetValue<string>() == ToolName);
        if (tool is not null)
        {
            var description = tool["description"]!.GetValue<string>();
            Check(description.Contains("skill-qa", StringComparison.Ordinal) && description.Contains("read-only", StringComparison.OrdinalIgnoreCase),
                "described read-only, naming the CLI verb skill-qa");
            Check(tool["_meta"]?["bim-agentic-os/permission_level"]?.GetValue<string>() == "read" && tool["annotations"]?["readOnlyHint"]?.GetValue<bool>() == true
                && tool["annotations"]!.AsObject().Count == 1, "lists _meta permission_level read and annotations readOnlyHint true only");
            var schema = tool["inputSchema"]!.AsObject();
            var properties = schema["properties"]!.AsObject();
            Check(string.Join(",", properties.Select(p => p.Key + ":" + p.Value!["type"]!.GetValue<string>())) == "project_path:string,skills_path:string,pack:array"
                && string.Join(",", schema["required"]!.AsArray().Select(r => r!.GetValue<string>())) == "project_path" && schema["additionalProperties"]!.GetValue<bool>() == false,
                "schema: project_path (string) required, optional skills_path (string) and pack (array), no other property | " + schema.ToJsonString());
        }

        // ---- fixtures ----
        string Write(string name, Project project) { var path = Path.Combine(fixtures, name); File.WriteAllText(path, JsonSerializer.Serialize(project), new UTF8Encoding(false)); return path; }
        var clean = Write("clean.json", Model(Level(), Wall(WallId, 0, 0, 4, 0, 0.2), Wall(Wall2Id, 0, 0, 0, 4, 0.2),
            Opening("door", DoorId, 0.5, 1.4, 0, 2.1), Opening("window", WindowId, 2, 3.2, 0.9, 1.2), Space()));
        var failing = Write("failing.json", Model(Level(), Wall(WallId, 0, 0, 4, 0, 0.05), Wall(Wall2Id, 0, 0, 0, 4, 0.2),
            Opening("door", DoorId, 0.5, 0.9, 0, 2.1), Opening("window", WindowId, 2, 3.2, 0.9, 1.2)));
        var hostless = Write("hostless.json", Model(Level(), Wall(WallId, 0, 0, 4, 0, 0.2), Opening("door", DoorId, 0.5, 1.4, 0, 2.1, LevelId)));
        var nullKind = Write("null-kind.json", Model(Level(), new Element(WallId, null!, new[] { 0.0, 0, 4, 0, 2.7, 0.2 }, new[] { LevelId }, Origin)));
        var duplicate = Write("duplicate.json", Model(Level(), Wall(WallId, 0, 0, 4, 0, 0.2), Wall(WallId, 0, 0, 0, 4, 0.2)));
        var notJson = Path.Combine(fixtures, "not-json.json");
        File.WriteAllText(notJson, "{oops", new UTF8Encoding(false));
        var emptySkills = Path.Combine(fixtures, "empty-skills");
        Directory.CreateDirectory(emptySkills);
        var missing = Path.Combine(fixtures, "absent", "project.json");
        var noSkills = Path.Combine(fixtures, "no-skills");
        var fixtureDigest = TreeDigest(fixtures);
        var relative = Path.GetRelativePath(Environment.CurrentDirectory, clean);
        var trailing = skills + Path.DirectorySeparatorChar;

        // ---- 2. byte equality with the CLI process ----
        // (label, tool arguments, CLI arguments, pinned code (null: a succeeded line), pinned exit (null: not pinned))
        var cases = new (string Label, JsonObject Arguments, string[] CliArguments, string? Code, int? Exit)[]
        {
            ("clean fixture, default skills", A(("project_path", clean)), [clean], null, 0),
            ("failing fixture, default skills (exit 1)", A(("project_path", failing)), [failing], null, 1),
            ("hostless door, element pack (not evaluable error, exit 1)", A(("project_path", hostless), ("pack", Packs(ElementPack))), [hostless, "--pack", ElementPack], null, 1),
            ("failing fixture, element pack only", A(("project_path", failing), ("pack", Packs(ElementPack))), [failing, "--pack", ElementPack], null, 1),
            ("clean fixture, both packs", A(("project_path", clean), ("pack", Packs(RoomPack, ElementPack))), [clean, "--pack", RoomPack, "--pack", ElementPack], null, 0),
            ("clean fixture, explicit skills_path with a trailing separator", A(("project_path", clean), ("skills_path", trailing)), [clean, "--skills", trailing], null, 0),
            ("examples/after.json", A(("project_path", example)), [example], null, null),
            ("relative project path", A(("project_path", relative)), [relative], null, 0),
            ("an unknown pack", A(("project_path", clean), ("pack", Packs("xx.no.such-pack"))), [clean, "--pack", "xx.no.such-pack"], "skill_qa_pack_unknown", 1),
            ("a non-qa pack", A(("project_path", clean), ("pack", Packs("bim.style.compact-modern"))), [clean, "--pack", "bim.style.compact-modern"], "skill_qa_pack_not_qa", 1),
            ("a missing project file", A(("project_path", missing)), [missing], "input_not_found", 1),
            ("a file that is not JSON", A(("project_path", notJson)), [notJson], "skill_qa_project_invalid", 1),
            ("an element with a null kind", A(("project_path", nullKind)), [nullKind], "skill_qa_project_invalid", 1),
            ("duplicated element ids", A(("project_path", duplicate)), [duplicate], "skill_qa_project_invalid", 1),
            ("a missing skills directory", A(("project_path", clean), ("skills_path", noSkills)), [clean, "--skills", noSkills], "root_missing", 1),
            ("an empty skills directory", A(("project_path", clean), ("skills_path", emptySkills)), [clean, "--skills", emptySkills], "skill_qa_no_packs", 1),
        };
        string? successLine = null, refusalLine = null;
        foreach (var (label, arguments, cliArguments, code, exit) in cases)
        {
            var cli = Cli(cliArguments);
            var response = call(Line(arguments));
            var ok = IsResult(response) && Text(response) == cli.Out && IsError(response) == (cli.Exit != 0) && (cli.Exit is 0 or 1);
            Check(ok, label + ": text byte-equal to the CLI stdout, isError = (exit 1) | mcp " + Short(response.ToJsonString()) + " | cli exit " + cli.Exit.ToString(CultureInfo.InvariantCulture) + " " + Short(cli.Out));
            if (code is null) Check(cli.Out.StartsWith("{\"status\":\"succeeded\",\"skills_path\":", StringComparison.Ordinal), label + ": a succeeded report | " + Short(cli.Out));
            else Check(cli.Out.StartsWith("{\"status\":\"failed\",\"code\":\"" + code + "\"", StringComparison.Ordinal), label + ": pinned code " + code + " | " + Short(cli.Out));
            if (exit is { } expected) Check(cli.Exit == expected, label + ": CLI exit " + expected.ToString(CultureInfo.InvariantCulture) + " | exit " + cli.Exit.ToString(CultureInfo.InvariantCulture) + " " + Short(cli.Out));
            if (label == "clean fixture, default skills") successLine = cli.Out;
            if (label == "an unknown pack") refusalLine = cli.Out;
        }
        Check(successLine is not null && successLine.Contains("\"skills_path\":" + JsonSerializer.Serialize(skills) + ",", StringComparison.Ordinal),
            "the default skills directory of the tool and the CLI is the repository skills/ | " + Short(successLine ?? ""));

        // ---- 3. usage-equivalent arguments are -32602 with the CLI's skill_qa_usage detail ----
        string? usageDetail = null;
        var usage = new (string Label, JsonObject Arguments, string[] CliArguments)[]
        {
            ("a blank project path", A(("project_path", " ")), [" "]),
            ("a flag-shaped project path", A(("project_path", "--x")), ["--x"]),
            ("--bcf as the project path", A(("project_path", "--bcf")), ["--bcf"]),
            ("a blank skills path", A(("project_path", clean), ("skills_path", " ")), [clean, "--skills", " "]),
            ("a flag-shaped skills path", A(("project_path", clean), ("skills_path", "--pack")), [clean, "--skills", "--pack"]),
            ("a repeated pack", A(("project_path", clean), ("pack", Packs(ElementPack, ElementPack))), [clean, "--pack", ElementPack, "--pack", ElementPack]),
            ("a blank pack", A(("project_path", clean), ("pack", Packs(""))), [clean, "--pack", ""]),
            ("a flag-shaped pack", A(("project_path", clean), ("pack", Packs("--bcf"))), [clean, "--pack", "--bcf"]),
        };
        foreach (var (label, arguments, cliArguments) in usage)
        {
            var cli = Cli(cliArguments);
            string? detail = null;
            try { detail = JsonNode.Parse(cli.Out)?["detail"]?.GetValue<string>(); } catch (JsonException) { }
            Check(cli.Exit == 1 && cli.Out.StartsWith("{\"status\":\"failed\",\"code\":\"skill_qa_usage\",\"detail\":", StringComparison.Ordinal) && detail is not null,
                "fixture: the CLI refuses " + label + " as skill_qa_usage | exit " + cli.Exit.ToString(CultureInfo.InvariantCulture) + " " + Short(cli.Out));
            usageDetail ??= detail;
            var response = call(Line(arguments));
            Check(ErrorCode(response) == -32602 && response["result"] is null && ErrorMessage(response) == UsagePrefix + McpUsage,
                label + " is -32602 \"" + UsagePrefix + "<the MCP usage detail>\" | " + Short(response.ToJsonString()) + " | cli " + Short(cli.Out));
        }
        foreach (var (label, arguments) in new (string, JsonObject)[]
        {
            ("a NUL project path", A(("project_path", Path.Combine(fixtures, "a\0b.json")))),
            ("a NUL pack", A(("project_path", clean), ("pack", Packs("a\0b")))),
        })
        {
            var response = call(Line(arguments));
            Check(ErrorCode(response) == -32602 && response["result"] is null && ErrorMessage(response) == UsagePrefix + McpUsage,
                label + " (no CLI argument carries NUL) is -32602 with the MCP usage detail | " + Short(response.ToJsonString()));
        }
        var project = JsonSerializer.Serialize(clean);
        var mcpOnly = new (string Label, string Arguments)[]
        {
            ("an empty pack array", "{\"project_path\":" + project + ",\"pack\":[]}"),
            ("a numeric pack entry", "{\"project_path\":" + project + ",\"pack\":[1]}"),
            ("a null pack entry", "{\"project_path\":" + project + ",\"pack\":[null]}"),
            ("a lone-surrogate pack entry", "{\"project_path\":" + project + ",\"pack\":[\"\\ud800\"]}"),
            ("a lone-surrogate project path", "{\"project_path\":\"\\ud800\"}"),
            ("a lone-surrogate skills path", "{\"project_path\":" + project + ",\"skills_path\":\"\\ud800\"}"),
            ("no project path", "{\"pack\":[\"" + ElementPack + "\"]}"),
            ("no arguments", "{}"),
            ("a null skills path", "{\"project_path\":" + project + ",\"skills_path\":null}"),
            ("a string pack", "{\"project_path\":" + project + ",\"pack\":\"" + ElementPack + "\"}"),
            ("a numeric project path", "{\"project_path\":1}"),
            ("the unknown argument bcf", "{\"project_path\":" + project + ",\"bcf\":" + JsonSerializer.Serialize(Path.Combine(fixtures, "out.bcfzip")) + "}"),
            ("the unknown argument bcf_timestamp", "{\"project_path\":" + project + ",\"bcf_timestamp\":\"2026-01-01T00:00:00Z\"}"),
        };
        foreach (var (label, arguments) in mcpOnly)
        {
            var response = call(RawLine(arguments));
            Check(ErrorCode(response) == -32602 && response["result"] is null && (ErrorMessage(response) ?? "").StartsWith("invalid_params", StringComparison.Ordinal),
                label + " is -32602 | " + Short(response.ToJsonString()));
        }

        // ---- 4. read-only ----
        Check(exampleBytes.Length > 0 && File.ReadAllBytes(example).AsSpan().SequenceEqual(exampleBytes), "examples/after.json is unchanged");
        Check(TreeDigest(fixtures) == fixtureDigest, "the fixture directory is unchanged (paths and bytes): no report, no .bcf/.bcfzip");
        Check(TreeDigest(skills) == skillsDigest, "the repository skills tree is unchanged");
        Check(!File.Exists(missing) && !Directory.Exists(Path.GetDirectoryName(missing)) && !Directory.Exists(noSkills), "a missing project file or skills directory is not created");

        // ---- 5. the real Release Bim.Mcp.dll over stdio ----
        {
            var stdin = Line(A(("project_path", clean))) + "\n" + Line(A(("project_path", clean), ("pack", Packs("xx.no.such-pack")))) + "\n"
                + Line(A(("project_path", clean), ("pack", Packs(ElementPack, ElementPack)))) + "\n";
            var lines = mcpProcess(stdin).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();
            Check(lines.Length == 3, "the real Bim.Mcp.dll answers three lines | " + Short(string.Join(" / ", lines)));
            if (lines.Length == 3)
            {
                var parsed = lines.Select(l => JsonNode.Parse(l)!.AsObject()).ToArray();
                Check(successLine is not null && IsResult(parsed[0]) && !IsError(parsed[0]) && Text(parsed[0]) == successLine, "real server: a clean report equals the CLI stdout | " + Short(lines[0]));
                Check(refusalLine is not null && IsResult(parsed[1]) && IsError(parsed[1]) && Text(parsed[1]) == refusalLine, "real server: skill_qa_pack_unknown equals the CLI stdout | " + Short(lines[1]));
                Check(usageDetail is not null && ErrorCode(parsed[2]) == -32602 && ErrorMessage(parsed[2]) == UsagePrefix + McpUsage, "real server: a repeated pack is -32602 with the MCP usage detail | " + Short(lines[2]));
            }
            Check(TreeDigest(fixtures) == fixtureDigest, "the fixture directory is unchanged after the real server ran");
        }

        // ---- 6. static ----
        {
            static string CodeOf(string text) => DocUpdateLinkTests.CodeOf(text);
            var cliSource = Path.Combine(root, "interfaces", "cli");
            var toolPath = Path.Combine(root, "interfaces", "mcp", "SkillQaTool.cs");
            var reportPath = Path.Combine(cliSource, "SkillQaReport.cs");
            Check(File.Exists(toolPath), "interfaces/mcp/SkillQaTool.cs exists");
            Check(File.Exists(reportPath), "interfaces/cli/SkillQaReport.cs exists (the read-only half of the verb)");
            var toolCode = File.Exists(toolPath) ? CodeOf(File.ReadAllText(toolPath)) : "";
            Check(Regex.Matches(toolCode, @"\bSkillQaReport\s*\.\s*Query\s*\(").Count == 1, "the tool calls the shared handler SkillQaReport.Query once");
            var inlined = new[] { "SkillLoader", "SkillResolver", "SkillElementValidator", "SkillRoomValidator", "RoomFacts", "BoundedInput", "Deserialize", "JsonSerializer", "JsonObject",
                "Utf8JsonWriter", "File.", "FileStream", "Directory.", "Path.", "Console.SetOut", "Console.Out", "Environment.ExitCode", "SkillQaCommand", "IntentPlan.", "Bcf", "Gltf", "WriteNew", "Evaluate(" }
                .Where(api => toolCode.Contains(api, StringComparison.Ordinal)).ToArray();
            Check(inlined.Length == 0, "the tool has no loader, resolver, validator, reader, serializer, path, file, BCF, glTF or Console.Out path of its own [" + string.Join(", ", inlined) + "]");
            var mcpDir = Path.Combine(root, "interfaces", "mcp");
            var commandUsers = Directory.GetFiles(mcpDir, "*.cs", SearchOption.AllDirectories)
                .Where(f => !Path.GetRelativePath(mcpDir, f).Split(Path.DirectorySeparatorChar).Any(s => s is "bin" or "obj"))
                .Where(f => Regex.IsMatch(CodeOf(File.ReadAllText(f)), @"\bSkillQaCommand\b"))
                .Select(f => Path.GetFileName(f)).ToArray();
            Check(commandUsers.Length == 0, "no interfaces/mcp source names SkillQaCommand (the verb with the --bcf writer) [" + string.Join(", ", commandUsers) + "]");
            var reportCode = File.Exists(reportPath) ? CodeOf(File.ReadAllText(reportPath)) : "";
            var writers = new[] { @"\bGltf\w*", @"\bBcf\w*", @"\bWriteNew\b", @"\bFile\s*\.\s*(?:Write|Create|Open|Append|Move|Copy|Delete|Replace)\w*", @"\bFileStream\b",
                    @"\bDirectory\s*\.\s*(?:Create|Delete|Move)\w*", @"\bSkillQaCommand\b", @"\bConsole\s*\.\s*(?:Write|Out|SetOut)" }
                .SelectMany(pattern => Regex.Matches(reportCode, pattern).Select(m => m.Value)).Distinct().ToArray();
            Check(reportCode.Length > 0 && writers.Length == 0, "SkillQaReport.cs names no Gltf/Bcf type, WriteNew, file write, SkillQaCommand or Console output [" + string.Join(", ", writers) + "]");
            Check(Regex.Matches(reportCode, @"\bpublic\s+static\s+IntentEnvelope\s+Query\s*\(\s*string\s*\[\s*\]\s+args\s*,\s*out\s+string\s*\?\s+usage\s*\)").Count == 1,
                "SkillQaReport declares public static IntentEnvelope Query(string[] args, out string? usage)");
            var commandPath = Path.Combine(cliSource, "SkillQaCommand.cs");
            var commandCode = CodeOf(File.ReadAllText(commandPath));
            Check(Regex.Matches(commandCode, @"\bSkillQaReport\s*\.\s*Parse\s*\(").Count == 1 && Regex.Matches(commandCode, @"\bSkillQaReport\s*\.\s*Evaluate\s*\(").Count == 1,
                "the CLI verb parses with SkillQaReport.Parse and evaluates with SkillQaReport.Evaluate, once each (one QA path for the CLI and the tool)");
            var duplicated = new[] { "SkillLoader", "SkillResolver", "SkillElementValidator", "SkillRoomValidator", "RoomFacts", "BoundedInput", "Deserialize<Project>", "SkillPackLookup" }
                .Where(api => commandCode.Contains(api, StringComparison.Ordinal)).ToArray();
            Check(duplicated.Length == 0, "SkillQaCommand.cs duplicates no QA step of SkillQaReport.cs [" + string.Join(", ", duplicated) + "]");

            static bool Compiles(string projectXml, string projectDir, string file) =>
                DocUpdateLinkTests.Compiled(projectXml, projectDir).SelectMany(c => c.Files.Select(f => f.Replace('\\', '/')).Append((c.Link ?? "").Replace('\\', '/')))
                    .Any(f => f.EndsWith("/" + file, StringComparison.OrdinalIgnoreCase) || string.Equals(f, file, StringComparison.OrdinalIgnoreCase));
            // Self-test of the link reader on synthetic project texts.
            var synthetic = Path.Combine(root, "interfaces", "mcp");
            Check(Compiles("<Project><ItemGroup><Compile Include=\"../cli/SkillQaCommand.cs\" Link=\"SkillQaCommand.cs\" /></ItemGroup></Project>", synthetic, "SkillQaCommand.cs")
                && Compiles("<Project><ItemGroup><Compile Include=\"..\\CLI\\skillqacommand.cs\" /></ItemGroup></Project>", synthetic, "SkillQaCommand.cs")
                && Compiles("<Project><ItemGroup><Compile Include=\"../cli/BoundedInput.cs;../cli/SkillQaCommand.cs\" /></ItemGroup></Project>", synthetic, "SkillQaCommand.cs")
                && Compiles("<Project><ItemGroup><Compile Include=\"../cli/Other.cs\" Link=\"SkillQaCommand.cs\" /></ItemGroup></Project>", synthetic, "SkillQaCommand.cs")
                && !Compiles("<Project><ItemGroup><Compile Include=\"../cli/SkillQaReport.cs\" Link=\"SkillQaReport.cs\" /><!-- <Compile Include=\"../cli/SkillQaCommand.cs\" /> --></ItemGroup></Project>", synthetic, "SkillQaCommand.cs"),
                "self-test: the link reader finds SkillQaCommand.cs by Include (any separator or case, in a ';' list) or Link, and ignores a commented-out item");
            foreach (var csproj in new[] { Path.Combine(root, "interfaces", "mcp", "Bim.Mcp.csproj"), Path.Combine(root, "tests", "mcp", "Bim.Mcp.Tests.csproj"),
                Path.Combine(root, "tests", "cli", "Bim.Cli.Tests.csproj"), Path.Combine(root, "tests", "revit-commands", "Bim.RevitCommands.Tests.csproj") })
            {
                var xml = File.ReadAllText(csproj);
                var dir = Path.GetDirectoryName(csproj)!;
                var server = Path.GetFileName(csproj) == "Bim.Mcp.csproj";
                Check(Compiles(xml, dir, "SkillQaReport.cs") && (server ? File.Exists(toolPath) : Compiles(xml, dir, "SkillQaTool.cs")),
                    Path.GetFileName(csproj) + " compiles the CLI SkillQaReport.cs and the tool (shared source, not a copy)");
                Check(!Compiles(xml, dir, "SkillQaCommand.cs"), Path.GetFileName(csproj) + " does not compile interfaces/cli/SkillQaCommand.cs (the --bcf writer stays out of the MCP server)");
            }
            var mcpDll = Path.Combine(root, "interfaces", "mcp", "bin", "Release", "net8.0", "Bim.Mcp.dll");
            var methods = File.Exists(mcpDll) ? PlanLayoutsWriteLinkTests.MethodsOf(mcpDll, "Bim.Cli", "SkillQaReport") : null;
            Check(methods is not null && methods.Contains("Query") && methods.Contains("Evaluate"),
                "the Release Bim.Mcp.dll defines Bim.Cli.SkillQaReport with Query and Evaluate [" + string.Join(", ", methods ?? []) + "]");
            Check(File.Exists(mcpDll) && PlanLayoutsWriteLinkTests.MethodsOf(mcpDll, "Bim.Cli", "SkillQaCommand") is null, "the Release Bim.Mcp.dll has no Bim.Cli.SkillQaCommand type");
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
