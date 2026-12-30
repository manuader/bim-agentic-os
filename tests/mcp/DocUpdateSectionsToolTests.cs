using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bim.Core;

// P4-82 doc_update sections: the read-only MCP tool doc_update (interfaces/mcp/DocUpdateTool.cs) takes the optional boolean
// sections, the MCP face of the P4-80 CLI flag `doc-update ... --sections` (interfaces/cli/DocUpdateCommand.cs). Oracles:
//   1. tools/list: the doc_update inputSchema lists sections, type boolean, optional (required stays before, after,
//      realized, bindings), after dependents; additionalProperties false.
//   2. sections true: the tool text's UTF-8 bytes equal the file the real Release CLI writes with --sections for the same
//      input files and UTF-8(JsonSerializer.Serialize(DocUpdate.Plan(before, after, bindings, realized, dependents,
//      new DocDefaultsOptions { Sections = true }))) in process, with and without dependents; the same call twice gives
//      the same bytes.
//   3. sections false or absent: the bytes equal the CLI file without --sections (the existing overload, no section item),
//      unchanged from before P4-82, and differ from the sections bytes on this fixture.
//   4. A sections that is not a JSON boolean (a string, a number, null, an array, an object) is -32602.
//   5. Refusals with sections true are isError and byte-equal to the CLI --sections stdout line (input_not_found for each
//      input, doc_update_project_invalid for a lone surrogate, doc_update_dependents_invalid, a library code); the
//      MCP-only path guard still answers doc_update_path_invalid first.
//   6. It writes nothing and leaves the exit code and Console.Out untouched; the real Release Bim.Mcp.dll returns the
//      sections bytes over stdio.
internal static class DocUpdateSectionsToolTests
{
    static readonly Provenance provenance = new("mcp-doc-update-sections-tests", "unit");
    static readonly RevitDocumentRef document = new(@"C:\Repo\.bim\native-runs\p4-82\copy.rvt", "60f91daf-3dd7-4283-a86d-24137b73f3da-0001fd52");
    static readonly DocDefaultsOptions On = new() { Sections = true };
    static Guid Id(string name) => new(SHA256.HashData(Encoding.UTF8.GetBytes("mcp-doc-update-sections:" + name)).Take(16).ToArray());
    static readonly Guid projectId = Id("project");
    static string N(int value) => value.ToString(CultureInfo.InvariantCulture);
    static string K(Guid id) => id.ToString("N");
    static string D(Guid id) => id.ToString("D");

    static string Fake(string source)
    {
        var hex = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source))).ToLowerInvariant();
        return hex[..8] + "-" + hex[8..12] + "-" + hex[12..16] + "-" + hex[16..20] + "-" + hex[20..32] + "-" + hex[32..40];
    }

    static Element Level(Guid id, double elevation) => new(id, "level", new[] { elevation }, Array.Empty<Guid>(), provenance);
    static Element Wall(Guid id, Guid level, double ax, double ay, double bx, double by) => new(id, "wall", new[] { ax, ay, bx, by, 3.0, 0.2 }, new[] { level }, provenance);
    static Element[] Loop(Guid level, string prefix, params (double X, double Y)[] points) => points.Select((point, index) =>
    {
        var next = points[(index + 1) % points.Length];
        return Wall(Id(prefix + N(index)), level, point.X, point.Y, next.X, next.Y);
    }).ToArray();
    static Project Move(Project project, Guid id, params double[] geometry) =>
        project with { Elements = project.Elements.Select(element => element.Id == id ? element with { GeometryMetres = geometry } : element).ToArray() };

    static readonly Guid ground = Id("level-ground");
    static readonly Guid lone = Id("lone");
    static readonly Element[] wallsA = Loop(ground, "a", (0, 0), (8, 0), (8, 5), (0, 5));
    static readonly Element[] wallsB = Loop(ground, "b", (20, 0), (24, 0), (24, 10), (20, 10));
    // Building A (8 x 5 m), building B (4 x 10 m) and a lone free-standing wall, one level (the P4-80 CLI fixture).
    static Project Campus() => new(projectId, 0, new[] { Level(ground, 0) }.Concat(wallsA).Concat(wallsB).Append(Wall(lone, ground, 0, 30, 6, 30)).ToArray());

    static RevitBindings Bindings(Project project) => new(document,
        project.Elements.Where(element => element.Kind == "level").ToDictionary(element => element.Id, element => "Level " + element.Id.ToString("N")[..8]),
        Array.Empty<RevitWallTypeBinding>(), null, null);

    static IEnumerable<string> Keys(DocumentationSet set) =>
        set.Views.Select(item => item.Key).Concat(set.Tags.Select(item => item.Key)).Concat(set.Dimensions.Select(item => item.Key))
            .Concat(set.Schedules.Select(item => item.Key)).Concat(set.Sheets.Select(item => item.Key)).Concat(set.Placements.Select(item => item.Key));

    static Dictionary<string, string> RealizedOf(Project project, DocDefaultsOptions options)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var key in Keys(DocDefaults.From(project, options))) map[DocRegeneration.ItemSource(key)] = Fake("stale:" + key);
        foreach (var element in project.Elements) map[DocRegeneration.ElementSource(element.Id)] = Fake("element:" + D(element.Id));
        return map;
    }

    static string BindingsJson(RevitBindings bindings) =>
        "{\"document\":{\"path\":" + JsonSerializer.Serialize(bindings.Document.Path) + ",\"unique_id\":" + JsonSerializer.Serialize(bindings.Document.UniqueId) + "},\"levels\":{"
        + string.Join(",", bindings.Levels.Select(pair => JsonSerializer.Serialize(pair.Key.ToString("D")) + ":" + JsonSerializer.Serialize(pair.Value))) + "}}";

    static string MapJson(IEnumerable<KeyValuePair<string, string>> map) =>
        "{" + string.Join(",", map.Select(pair => JsonSerializer.Serialize(pair.Key) + ":" + JsonSerializer.Serialize(pair.Value))) + "}";

    public static void Run(string root, string work, string dotnet, string cliDll, Func<string, JsonObject> call, Func<string, string> mcpProcess, Action<bool, string> check)
    {
        void Check(bool condition, string name) => check(condition, "doc_update sections: " + name);
        var scratch = Path.Combine(work, "doc-update-sections-mcp");
        var inputs = Path.Combine(scratch, "in");
        var outputs = Path.Combine(scratch, "cli-out");
        Directory.CreateDirectory(inputs);
        Directory.CreateDirectory(outputs);
        var counter = 0;
        string Next() => N(++counter);
        string Input(string name, string content)
        {
            var path = Path.Combine(inputs, Next() + "-" + name);
            File.WriteAllText(path, content, new UTF8Encoding(false));
            return path;
        }
        string Listing() => string.Join("\n", Directory.GetFileSystemEntries(inputs, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
            .Select(e => Path.GetRelativePath(inputs, e) + (File.Exists(e) ? ":" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(e))) + ":" + File.GetLastWriteTimeUtc(e).Ticks.ToString(CultureInfo.InvariantCulture) : "/")));
        static byte[] Utf8(string text) => new UTF8Encoding(false).GetBytes(text);
        static string Short(string text) => text.Length > 400 ? text[..400] + "..." : text;
        static string Failed(string code, string? detail = null) =>
            detail is null ? JsonSerializer.Serialize(new { status = "failed", code }) : JsonSerializer.Serialize(new { status = "failed", code, detail });

        // The real CLI process with a fresh output path: (exit, stdout line, written bytes or null).
        (int Exit, string Out, byte[]? File) Cli(string before, string after, string realized, string bindings, string? dependents, bool sections)
        {
            var output = Path.Combine(outputs, Next() + "-plan.json");
            var start = new ProcessStartInfo(dotnet) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = new UTF8Encoding(false) };
            start.ArgumentList.Add(cliDll);
            foreach (var argument in new[] { "doc-update", "--before", before, "--after", after, "--realized", realized, "--bindings", bindings, "--output", output }) start.ArgumentList.Add(argument);
            if (dependents is not null) { start.ArgumentList.Add("--dependents"); start.ArgumentList.Add(dependents); }
            if (sections) start.ArgumentList.Add("--sections");
            using var process = Process.Start(start) ?? throw new Exception("CLI process did not start: " + dotnet);
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(180000)) { process.Kill(true); throw new Exception("CLI timed out: doc-update " + before); }
            process.WaitForExit();
            _ = stderr.Result;
            var text = stdout.Result;
            if (text.EndsWith('\n')) text = text[..^1];
            if (text.EndsWith('\r')) text = text[..^1];
            return (process.ExitCode, text, File.Exists(output) ? File.ReadAllBytes(output) : null);
        }
        JsonObject Arguments(string before, string after, string realized, string bindings, string? dependents, JsonNode? sections)
        {
            var arguments = new JsonObject { ["before"] = before, ["after"] = after, ["realized"] = realized, ["bindings"] = bindings };
            if (dependents is not null) arguments["dependents"] = dependents;
            if (sections is not null) arguments["sections"] = sections;
            return arguments;
        }
        string ToolLine(JsonObject arguments) => new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 82, ["method"] = "tools/call", ["params"] = new JsonObject { ["name"] = "doc_update", ["arguments"] = arguments } }.ToJsonString();
        static string Text(JsonObject response) => response["result"]?["content"]?[0]?["text"]?.GetValue<string>() ?? "<no result: " + response.ToJsonString() + ">";
        static bool IsError(JsonObject response) => response["result"]?["isError"]?.GetValue<bool>() ?? true;
        static int? ErrorCode(JsonObject response) => response["error"]?["code"]?.GetValue<int>();

        var exitBefore = Environment.ExitCode;
        JsonObject Call(string label, JsonObject arguments)
        {
            var before = Listing();
            var stdout = Console.Out;
            var response = call(ToolLine(arguments));
            Check(Listing() == before && Environment.ExitCode == exitBefore && ReferenceEquals(Console.Out, stdout), label + ": writes nothing, exit code and Console.Out untouched");
            return response;
        }

        // ---- 1. tools/list ----
        var listed = call(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 2, ["method"] = "tools/list" }.ToJsonString())["result"]!["tools"]!.AsArray();
        var tool = listed.SingleOrDefault(t => t!["name"]!.GetValue<string>() == "doc_update");
        var schema = tool?["inputSchema"];
        var properties = schema?["properties"]?.AsObject();
        Check(properties is not null && properties["sections"]?["type"]?.GetValue<string>() == "boolean"
            && string.Join(",", properties.Select(p => p.Key)) == "before,after,realized,bindings,dependents,sections"
            && string.Join(",", schema!["required"]!.AsArray().Select(x => x!.GetValue<string>())) == "before,after,realized,bindings"
            && schema["additionalProperties"]?.GetValue<bool>() == false,
            "tools/list: the inputSchema lists sections as an optional boolean after dependents; required stays before, after, realized, bindings | " + Short(schema?.ToJsonString() ?? "<none>"));
        Check(tool?["_meta"]?["bim-agentic-os/permission_level"]?.GetValue<string>() == "read" && tool["annotations"]?["readOnlyHint"]?.GetValue<bool>() == true,
            "tools/list: still permission level read with readOnlyHint true");

        // ---- 2/3. bytes: tool text == CLI file == in-process DocUpdate.Plan ----
        var campus = Campus();
        var keyA = wallsA.Select(wall => wall.Id).OrderBy(D, StringComparer.Ordinal).First();
        var keyB = wallsB.Select(wall => wall.Id).OrderBy(D, StringComparer.Ordinal).First();
        var sectionA = "section-" + K(keyA);
        // Building A grows to 10 m along x: its box changes, so its section regenerates.
        var stretched = Move(Move(Move(campus, Id("a0"), 0, 0, 10, 0, 3, 0.2), Id("a1"), 10, 0, 10, 5, 3, 0.2), Id("a2"), 10, 5, 0, 5, 3, 0.2);
        var realized = RealizedOf(campus, On);
        var bindings = Bindings(stretched);
        var beforeText = JsonSerializer.Serialize(campus);
        var afterText = JsonSerializer.Serialize(stretched);
        var before = Input("before.json", beforeText);
        var after = Input("after.json", afterText);
        var realizedPath = Input("realized.json", MapJson(realized));
        var bindingsPath = Input("bindings.json", BindingsJson(bindings));
        var readBefore = JsonSerializer.Deserialize<Project>(beforeText)!;
        var readAfter = JsonSerializer.Deserialize<Project>(afterText)!;
        var dependents = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { [sectionA] = new[] { Fake("annotation:sectionA") } };
        var dependentsPath = Input("dependents.json", "{" + JsonSerializer.Serialize(sectionA) + ":[" + JsonSerializer.Serialize(dependents[sectionA][0]) + "]}");

        var sectioned = DocUpdate.Plan(readBefore, readAfter, bindings, realized, null, On);
        Check(sectioned.Regeneration.Regenerated.Contains(sectionA) && !sectioned.Regeneration.Regenerated.Contains("section-" + K(keyB)),
            "fixture: the stretch regenerates building A's section only | " + string.Join(",", sectioned.Regeneration.Regenerated));
        var sectionsBytes = Utf8(JsonSerializer.Serialize(sectioned));
        var sectionsDependentsBytes = Utf8(JsonSerializer.Serialize(DocUpdate.Plan(readBefore, readAfter, bindings, realized, dependents, On)));
        var plainBytes = Utf8(JsonSerializer.Serialize(DocUpdate.Plan(readBefore, readAfter, bindings, realized)));
        // Without sections building A's section is not a regenerated key, so the plain runs take an empty dependents file.
        var emptyDependentsPath = Input("empty.dependents.json", "{}");
        var plainDependentsBytes = Utf8(JsonSerializer.Serialize(DocUpdate.Plan(readBefore, readAfter, bindings, realized, new Dictionary<string, IReadOnlyList<string>>())));
        Check(!plainBytes.AsSpan().SequenceEqual(sectionsBytes) && !Encoding.UTF8.GetString(plainBytes).Contains("\"section-", StringComparison.Ordinal),
            "fixture: the plain plan differs from the sections plan and has no section item");

        void Same(string name, string? dependentsFile, JsonNode? sections, bool cliSections, byte[] expected)
        {
            var cli = Cli(before, after, realizedPath, bindingsPath, dependentsFile, cliSections);
            var response = Call(name, Arguments(before, after, realizedPath, bindingsPath, dependentsFile, sections));
            Check(cli.Exit == 0 && cli.File is not null && cli.File.AsSpan().SequenceEqual(expected), name + ": the CLI" + (cliSections ? " --sections" : "") + " writes the library plan | exit " + N(cli.Exit) + " " + Short(cli.Out));
            Check(!IsError(response) && Utf8(Text(response)).AsSpan().SequenceEqual(expected) && cli.File is not null && Utf8(Text(response)).AsSpan().SequenceEqual(cli.File),
                name + ": the tool text is byte-equal to the CLI output file and DocUpdate.Plan | " + Short(Text(response)));
        }
        Same("sections true", null, true, true, sectionsBytes);
        Same("sections true with dependents", dependentsPath, true, true, sectionsDependentsBytes);
        Same("sections false", null, false, false, plainBytes);
        Same("sections absent", null, null, false, plainBytes);
        Same("sections false with dependents", emptyDependentsPath, false, false, plainDependentsBytes);
        Same("sections absent with dependents", emptyDependentsPath, null, false, plainDependentsBytes);
        var first = Text(Call("sections true again", Arguments(before, after, realizedPath, bindingsPath, null, true)));
        Check(Utf8(first).AsSpan().SequenceEqual(sectionsBytes), "sections true twice gives the same bytes");
        {
            // Member order: sections before the paths gives the same bytes.
            var reordered = new JsonObject { ["sections"] = true, ["bindings"] = bindingsPath, ["realized"] = realizedPath, ["after"] = after, ["before"] = before };
            var response = Call("sections first", reordered);
            Check(!IsError(response) && Utf8(Text(response)).AsSpan().SequenceEqual(sectionsBytes), "sections given first among the arguments gives the same bytes");
        }

        // ---- 4. a sections that is not a JSON boolean is -32602 ----
        foreach (var (label, value) in new (string, JsonNode?)[] { ("the string \"true\"", "true"), ("the string \"false\"", "false"), ("the number 1", 1), ("the number 0", 0),
            ("an array", new JsonArray(JsonValue.Create(true))), ("an object", new JsonObject()) })
        {
            var arguments = Arguments(before, after, realizedPath, bindingsPath, null, value);
            var response = call(ToolLine(arguments));
            Check(ErrorCode(response) == -32602 && response["result"] is null, "a sections that is " + label + " is -32602 | " + Short(response.ToJsonString()));
        }
        {
            var line = "{\"jsonrpc\":\"2.0\",\"id\":83,\"method\":\"tools/call\",\"params\":{\"name\":\"doc_update\",\"arguments\":{\"before\":" + JsonSerializer.Serialize(before)
                + ",\"after\":" + JsonSerializer.Serialize(after) + ",\"realized\":" + JsonSerializer.Serialize(realizedPath) + ",\"bindings\":" + JsonSerializer.Serialize(bindingsPath) + ",\"sections\":null}}}";
            var response = call(line);
            Check(ErrorCode(response) == -32602 && response["result"] is null, "a sections that is null is -32602 | " + Short(response.ToJsonString()));
        }

        // ---- 5. refusals with sections true: tool text == CLI --sections stdout line ----
        void Refused(string name, string expected, string? b = null, string? a = null, string? r = null, string? g = null, string? d = null)
        {
            var bp = b ?? before; var ap = a ?? after; var rp = r ?? realizedPath; var gp = g ?? bindingsPath;
            var cli = Cli(bp, ap, rp, gp, d, true);
            var response = Call(name, Arguments(bp, ap, rp, gp, d, true));
            Check(cli.Exit == 1 && cli.File is null && cli.Out == expected, name + ": the CLI --sections refuses with " + expected + " | " + Short(cli.Out));
            Check(IsError(response) && Text(response) == cli.Out, name + ": the sections tool text is the CLI refusal line, isError | " + Short(Text(response)));
        }
        var missing = Path.Combine(inputs, "absent.json");
        Refused("a missing before", Failed("input_not_found", "before"), b: missing);
        Refused("a missing after", Failed("input_not_found", "after"), a: missing);
        Refused("a missing realized map", Failed("input_not_found", "realized"), r: missing);
        Refused("a missing bindings file", Failed("input_not_found", "bindings"), g: missing);
        Refused("a missing dependents file", Failed("input_not_found", "dependents"), d: missing);
        const string source = "\"mcp-doc-update-sections-tests\"";
        Check(beforeText.Contains(source, StringComparison.Ordinal) && afterText.Contains(source, StringComparison.Ordinal), "fixture: the provenance source appears in both files");
        Refused("a before with a lone surrogate", Failed("doc_update_project_invalid", "before"), b: Input("lone.before.json", beforeText.Replace(source, "\"x\\ud800\"", StringComparison.Ordinal)));
        Refused("an after with a lone surrogate", Failed("doc_update_project_invalid", "after"), a: Input("lone.after.json", afterText.Replace(source, "\"x\\udc00\"", StringComparison.Ordinal)));
        Refused("dependents that are a string list", Failed("doc_update_dependents_invalid"), d: Input("strings.dependents.json", "{\"k\":\"x\"}"));
        Refused("dependents of a key not regenerated", Failed("dependents_unknown_key"), d: Input("unknown.dependents.json", "{\"section-" + K(keyB) + "\":[\"" + Fake("x") + "\"]}"));
        Refused("an after at another revision", Failed("revision_conflict"), a: Input("revision.after.json", JsonSerializer.Serialize(stretched with { Revision = 1 })));
        foreach (var parameter in new[] { "before", "dependents" })
        {
            var arguments = Arguments(before, after, realizedPath, bindingsPath, null, true);
            arguments[parameter] = "";
            var response = Call("an empty " + parameter + " path with sections", arguments);
            Check(IsError(response) && Text(response) == Failed("doc_update_path_invalid", parameter), "an empty " + parameter + " path with sections true is doc_update_path_invalid (" + parameter + ") | " + Short(Text(response)));
        }

        // ---- 6. the real Release Bim.Mcp.dll over stdio ----
        var processOut = mcpProcess(ToolLine(Arguments(before, after, realizedPath, bindingsPath, null, true)) + "\n");
        var processResponse = JsonNode.Parse(processOut.Split('\n')[0])!.AsObject();
        Check(!IsError(processResponse) && Utf8(Text(processResponse)).AsSpan().SequenceEqual(sectionsBytes), "the real Bim.Mcp.dll process returns the sections plan bytes | " + Short(processOut));
        Check(!File.Exists(missing), "creates no missing input");
    }
}
