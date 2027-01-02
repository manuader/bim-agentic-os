using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bim.Core;

// P4-89: the P4-20/P4-82 doc_update dependents argument over the real Release Bim.Mcp.dll process (stdio), not in process
// only (the P4-88 gap). Same launch and raw-line reading as P4-88 (tests/mcp/DocUpdateStdioSectionsTests.cs): one server
// process (no DOTNET_STARTUP_HOOKS, none of the StartupHook variables passed on), one request line at a time, each response
// line read as raw bytes up to its '\n' before the next request is written:
//   1. initialize (id 8901): one JSON-RPC result line echoing the id.
//   2. notifications/initialized: no line.
//   3. tools/call doc_update on the P4-82 fixture (campus: building A, building B, a lone wall; building A stretched to 10 m)
//      plus a door in the lone wall moved 2 m along it, with a dependents file: sections true with {section-A: [uid]} (id 8910) is UTF-8(JsonSerializer.Serialize(
//      DocUpdate.Plan(before, after, bindings, realized, dependents, { Sections = true }))); sections false (id 8911) and
//      sections omitted (id 8912) with {tag-door-<door>: [uid]} (the moved door's tag, regenerated with a stale
//      instance) are UTF-8(JsonSerializer.Serialize(DocUpdate.Plan(before, after, bindings, realized, dependents))). Each
//      differs from the same plan without dependents (computed independently, so a tool that ignores dependents fails here
//      even though the stdio and in-process paths would agree) and names its dependent UniqueId.
//   4. a dependents file whose values are strings, not lists (id 8913, sections true): exactly the whole line
//      {"jsonrpc":"2.0","id":8913,"result":{"content":[{"type":"text","text":"{\"status\":\"failed\",\"code\":
//      \"doc_update_dependents_invalid\"}"}],"isError":true}}; liveness by the next answer: sections true with dependents
//      again (id 8914) answers the dependents sections plan line.
//   5. tools/list (id 8920) answers one result listing doc_update once.
//   6. stdin closed: exit code 0, nothing more on stdout, stderr exactly empty.
// Every stdio line is byte-equal to the in-process McpServer.Handle line for the same request (checked after the stdio pins).
// Registered in tests/mcp/Program.cs right after the P4-88 DocUpdateStdioSectionsTests block, before the P4-82 in-process
// pins (the runner stops at the first failed check). macOS CI runs only section 9 of tests/mcp, so there it is compiled only.
internal static class DocUpdateStdioDependentsTests
{
    const int LineMs = 60000;
    static readonly Provenance provenance = new("mcp-doc-update-sections-tests", "unit");
    static readonly RevitDocumentRef document = new(@"C:\Repo\.bim\native-runs\p4-82\copy.rvt", "60f91daf-3dd7-4283-a86d-24137b73f3da-0001fd52");
    static readonly DocDefaultsOptions On = new() { Sections = true };
    static Guid Id(string name) => new(SHA256.HashData(Encoding.UTF8.GetBytes("mcp-doc-update-sections:" + name)).Take(16).ToArray());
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

    static IEnumerable<string> Keys(DocumentationSet set) =>
        set.Views.Select(item => item.Key).Concat(set.Tags.Select(item => item.Key)).Concat(set.Dimensions.Select(item => item.Key))
            .Concat(set.Schedules.Select(item => item.Key)).Concat(set.Sheets.Select(item => item.Key)).Concat(set.Placements.Select(item => item.Key));

    public static void Run(string work, string dotnet, string mcpDll, Func<string, string?> handle, Action<bool, string> check)
    {
        void Check(bool condition, string name) => check(condition, "P4-89 doc_update stdio dependents: " + name);
        static string Short(string? text) => text is null ? "<null>" : text.Length > 600 ? text[..600] + "..." : text;
        static byte[] Utf8(string text) => new UTF8Encoding(false).GetBytes(text);
        static string? TextOf(string? line)
        {
            if (line is null) return null;
            try { return JsonNode.Parse(line)?["result"]?["content"]?[0]?["text"]?.GetValue<string>(); }
            catch (Exception error) when (error is JsonException or InvalidOperationException) { return null; }
        }
        static bool? IsErrorOf(string? line)
        {
            if (line is null) return null;
            try { return JsonNode.Parse(line)?["result"]?["isError"]?.GetValue<bool>(); }
            catch (Exception error) when (error is JsonException or InvalidOperationException) { return null; }
        }

        Check(File.Exists(mcpDll), "fixture: the Release Bim.Mcp.dll exists (" + mcpDll + ")");

        // ---- fixture (the P4-82 one) ----
        var inputs = Path.Combine(work, "p4-89-doc-update-stdio-dependents");
        Directory.CreateDirectory(inputs);
        string Input(string name, string content)
        {
            var path = Path.Combine(inputs, name);
            File.WriteAllText(path, content, new UTF8Encoding(false));
            return path;
        }
        var ground = Id("level-ground");
        var wallsA = Loop(ground, "a", (0, 0), (8, 0), (8, 5), (0, 5));
        var wallsB = Loop(ground, "b", (20, 0), (24, 0), (24, 10), (20, 10));
        // P4-89: the P4-82 campus plus one door in the lone wall, moved 2 m along it in after, so the plan without sections
        // regenerates the door tag (a key with a stale instance to carry dependents); building A is stretched as in P4-82.
        var door = Id("p4-89-door");
        var campus = new Project(Id("project"), 0, new[] { Level(ground, 0) }.Concat(wallsA).Concat(wallsB).Append(Wall(Id("lone"), ground, 0, 30, 6, 30))
            .Append(new Element(door, "door", new[] { 1.0, 30, 1.9, 30, 0, 2.1 }, new[] { Id("lone"), ground }, provenance)).ToArray());
        var stretched = Move(Move(Move(Move(campus, Id("a0"), 0, 0, 10, 0, 3, 0.2), Id("a1"), 10, 0, 10, 5, 3, 0.2), Id("a2"), 10, 5, 0, 5, 3, 0.2), door, 3.0, 30, 3.9, 30, 0, 2.1);
        var realized = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var key in Keys(DocDefaults.From(campus, On))) realized[DocRegeneration.ItemSource(key)] = Fake("stale:" + key);
        foreach (var element in campus.Elements) realized[DocRegeneration.ElementSource(element.Id)] = Fake("element:" + D(element.Id));
        var bindings = new RevitBindings(document,
            stretched.Elements.Where(element => element.Kind == "level").ToDictionary(element => element.Id, element => "Level " + element.Id.ToString("N")[..8]),
            Array.Empty<RevitWallTypeBinding>(), null, null);
        var beforeText = JsonSerializer.Serialize(campus);
        var afterText = JsonSerializer.Serialize(stretched);
        var before = Input("before.json", beforeText);
        var after = Input("after.json", afterText);
        var realizedPath = Input("realized.json", "{" + string.Join(",", realized.Select(pair => JsonSerializer.Serialize(pair.Key) + ":" + JsonSerializer.Serialize(pair.Value))) + "}");
        var bindingsPath = Input("bindings.json", "{\"document\":{\"path\":" + JsonSerializer.Serialize(bindings.Document.Path) + ",\"unique_id\":" + JsonSerializer.Serialize(bindings.Document.UniqueId) + "},\"levels\":{"
            + string.Join(",", bindings.Levels.Select(pair => JsonSerializer.Serialize(pair.Key.ToString("D")) + ":" + JsonSerializer.Serialize(pair.Value))) + "}}");
        var readBefore = JsonSerializer.Deserialize<Project>(beforeText)!;
        var readAfter = JsonSerializer.Deserialize<Project>(afterText)!;
        var sectionA = "section-" + K(wallsA.Select(wall => wall.Id).OrderBy(D, StringComparer.Ordinal).First());
        // Without dependents (the controls the dependents plans must differ from).
        var sectioned = DocUpdate.Plan(readBefore, readAfter, bindings, realized, null, On);
        var plain = DocUpdate.Plan(readBefore, readAfter, bindings, realized);
        var sectionsBytes = Utf8(JsonSerializer.Serialize(sectioned));
        var plainBytes = Utf8(JsonSerializer.Serialize(plain));
        Check(sectioned.Regeneration.Regenerated.Contains(sectionA), "fixture: the stretch regenerates building A's section | " + string.Join(",", sectioned.Regeneration.Regenerated));
        // Sections false: building A's section is not regenerated, so the dependents key is the moved door's tag, which has a
        // stale instance in the realized map.
        var plainKey = "tag-door-" + K(door);
        Check(plain.Regeneration.Regenerated.Contains(plainKey) && realized.ContainsKey(DocRegeneration.ItemSource(plainKey)) && !plain.Regeneration.Regenerated.Contains(sectionA),
            "fixture: the plain plan regenerates the door tag " + plainKey + " (realized) and no section | " + string.Join(",", plain.Regeneration.Regenerated));
        var sectionUid = Fake("annotation:p4-89:sectionA");
        var plainUid = Fake("annotation:p4-89:" + plainKey);
        var sectionDependents = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { [sectionA] = new[] { sectionUid } };
        var plainDependents = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { [plainKey] = new[] { plainUid } };
        var sectionDependentsPath = Input("section.dependents.json", "{" + JsonSerializer.Serialize(sectionA) + ":[" + JsonSerializer.Serialize(sectionUid) + "]}");
        var plainDependentsPath = Input("plain.dependents.json", "{" + JsonSerializer.Serialize(plainKey) + ":[" + JsonSerializer.Serialize(plainUid) + "]}");
        var stringsDependentsPath = Input("strings.dependents.json", "{" + JsonSerializer.Serialize(sectionA) + ":" + JsonSerializer.Serialize(sectionUid) + "}");
        byte[] sectionsDependentsBytes, plainDependentsBytes;
        try
        {
            sectionsDependentsBytes = Utf8(JsonSerializer.Serialize(DocUpdate.Plan(readBefore, readAfter, bindings, realized, sectionDependents, On)));
            plainDependentsBytes = Utf8(JsonSerializer.Serialize(DocUpdate.Plan(readBefore, readAfter, bindings, realized, plainDependents)));
        }
        catch (ArgumentException error)
        {
            Check(false, "fixture: DocUpdate.Plan accepts both dependents maps | " + error.Message);
            return;
        }
        Check(!sectionsDependentsBytes.AsSpan().SequenceEqual(sectionsBytes) && Encoding.UTF8.GetString(sectionsDependentsBytes).Contains("\"" + sectionUid + "\"", StringComparison.Ordinal)
            && !Encoding.UTF8.GetString(sectionsBytes).Contains(sectionUid, StringComparison.Ordinal),
            "fixture: the sections plan with dependents names " + sectionUid + " and differs from the sections plan without dependents");
        Check(!plainDependentsBytes.AsSpan().SequenceEqual(plainBytes) && Encoding.UTF8.GetString(plainDependentsBytes).Contains("\"" + plainUid + "\"", StringComparison.Ordinal)
            && !Encoding.UTF8.GetString(plainBytes).Contains(plainUid, StringComparison.Ordinal) && !Encoding.UTF8.GetString(plainDependentsBytes).Contains("\"section-", StringComparison.Ordinal),
            "fixture: the plain plan with dependents (" + plainKey + ") names " + plainUid + ", has no section item and differs from the plain plan without dependents");

        string Call(int id, string dependents, string? sections) => "{\"jsonrpc\":\"2.0\",\"id\":" + N(id)
            + ",\"method\":\"tools/call\",\"params\":{\"name\":\"doc_update\",\"arguments\":{\"before\":" + JsonSerializer.Serialize(before)
            + ",\"after\":" + JsonSerializer.Serialize(after) + ",\"realized\":" + JsonSerializer.Serialize(realizedPath) + ",\"bindings\":" + JsonSerializer.Serialize(bindingsPath)
            + ",\"dependents\":" + JsonSerializer.Serialize(dependents) + (sections is null ? "" : ",\"sections\":" + sections) + "}}}";
        const string Initialize = "{\"jsonrpc\":\"2.0\",\"id\":8901,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2024-11-05\",\"capabilities\":{},\"clientInfo\":{\"name\":\"p4-89\",\"version\":\"0\"}}}";
        const string Initialized = "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}";
        const string ToolsList = "{\"jsonrpc\":\"2.0\",\"id\":8920,\"method\":\"tools/list\"}";
        var requests = new[] { Call(8910, sectionDependentsPath, "true"), Call(8911, plainDependentsPath, "false"), Call(8912, plainDependentsPath, null),
            Call(8913, stringsDependentsPath, "true"), Call(8914, sectionDependentsPath, "true") };
        var labels = new[] { "sections true with dependents", "sections false with dependents", "sections omitted with dependents",
            "dependents whose values are strings", "sections true with dependents after the refusal" };
        var expectedRefusal = "{\"jsonrpc\":\"2.0\",\"id\":8913,\"result\":{\"content\":[{\"type\":\"text\",\"text\":\"{\\\"status\\\":\\\"failed\\\",\\\"code\\\":\\\"doc_update_dependents_invalid\\\"}\"}],\"isError\":true}}";

        // In-process lines for the very same requests; compared after the stdio pins.
        var inProcess = requests.Select(handle).ToArray();

        // ---- the real process ----
        var start = new ProcessStartInfo(dotnet)
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
            StandardInputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false),
        };
        start.ArgumentList.Add(mcpDll);
        start.Environment.Remove("DOTNET_STARTUP_HOOKS");
        foreach (var name in StartupHook.Variables) start.Environment.Remove(name);
        var clock = Stopwatch.StartNew();
        using var process = Process.Start(start) ?? throw new InvalidOperationException("MCP process did not start: " + dotnet);
        var stderr = process.StandardError.ReadToEndAsync();
        var stdout = process.StandardOutput.BaseStream;
        var lines = new List<string>();
        var problem = "";
        int? exitCode = null;
        var rest = "";
        var stderrText = "";
        try
        {
            void Send(string line)
            {
                var bytes = new UTF8Encoding(false).GetBytes(line + "\n");
                process.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
                process.StandardInput.BaseStream.Flush();
            }
            // One response line: its bytes up to (not including) '\n', read as UTF-8; null at EOF or past LineMs.
            string? Receive()
            {
                var read = Task.Run<string?>(() =>
                {
                    var buffer = new List<byte>();
                    var one = new byte[1];
                    while (stdout.Read(one, 0, 1) == 1)
                    {
                        if (one[0] == (byte)'\n') return new UTF8Encoding(false, true).GetString(buffer.ToArray());
                        buffer.Add(one[0]);
                    }
                    return null;
                });
                return read.Wait(LineMs) ? read.Result : null;
            }
            var script = new List<(string, bool)> { (Initialize, true), (Initialized, false) };
            foreach (var request in requests) script.Add((request, true));
            script.Add((ToolsList, true));
            foreach (var (request, answers) in script)
            {
                Send(request);
                if (!answers) continue;
                var line = Receive();
                if (line is null) { problem = "no response line within " + N(LineMs) + " ms to " + Short(request); break; }
                lines.Add(line);
            }
            process.StandardInput.Close();
            // After a missed line a reader task may still hold stdout: the exit is not awaited then (the process is killed).
            var inTime = problem.Length == 0 && process.WaitForExit(LineMs);
            if (inTime)
            {
                process.WaitForExit();
                exitCode = process.ExitCode;
                using var tail = new MemoryStream();
                stdout.CopyTo(tail);
                rest = Encoding.UTF8.GetString(tail.ToArray());
                if (stderr.Wait(LineMs)) stderrText = stderr.Result;
                else problem += " stderr not closed";
            }
            else if (problem.Length == 0) problem = "no exit within " + N(LineMs) + " ms after stdin closed";
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or AggregateException or DecoderFallbackException)
        {
            problem += " " + error.GetType().Name + ": " + error.Message;
        }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(true); }
                catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
        }
        clock.Stop();
        var seen = string.Join(" / ", lines.Select(l => Short(l))) + " | problem [" + problem.Trim() + "]";
        var expected = 2 + requests.Length;
        Check(problem.Length == 0 && lines.Count == expected, "the real process answered " + N(expected) + " lines, one per request (the notification none) | " + seen);
        if (lines.Count != expected) return;

        var init = JsonNode.Parse(lines[0]) as JsonObject;
        Check(init is not null && init["id"]?.GetValue<int>() == 8901 && init["result"]?["protocolVersion"]?.GetValue<string>() == "2024-11-05" && !init.ContainsKey("error"),
            "initialize: one result line echoing id 8901 | " + Short(lines[0]));
        var trueLine = lines[1];
        var falseLine = lines[2];
        var omittedLine = lines[3];
        var trueText = TextOf(trueLine);
        var falseText = TextOf(falseLine);
        var omittedText = TextOf(omittedLine);
        Check(IsErrorOf(trueLine) == false && trueText is not null && Utf8(trueText).AsSpan().SequenceEqual(sectionsDependentsBytes),
            "sections true with dependents over stdio: the text's UTF-8 bytes are DocUpdate.Plan with the dependents (" + sectionA + ": " + sectionUid + ") and Sections = true | " + Short(trueLine));
        Check(trueText is not null && !Utf8(trueText).AsSpan().SequenceEqual(sectionsBytes),
            "sections true with dependents over stdio: not the sections plan without dependents");
        Check(IsErrorOf(falseLine) == false && falseText is not null && Utf8(falseText).AsSpan().SequenceEqual(plainDependentsBytes),
            "sections false with dependents over stdio: the text's UTF-8 bytes are DocUpdate.Plan with the dependents (" + plainKey + ": " + plainUid + ") | " + Short(falseLine));
        Check(falseText is not null && !Utf8(falseText).AsSpan().SequenceEqual(plainBytes),
            "sections false with dependents over stdio: not the plain plan without dependents");
        Check(IsErrorOf(omittedLine) == false && omittedText is not null && Utf8(omittedText).AsSpan().SequenceEqual(plainDependentsBytes),
            "sections omitted with dependents over stdio: the text's UTF-8 bytes are the plain plan with the dependents | " + Short(omittedLine));
        Check(falseText == omittedText && trueText != falseText,
            "sections false and omitted with dependents give the same text over stdio; sections true differs from both");
        Check(lines[4] == expectedRefusal, "dependents whose values are strings over stdio is exactly the whole line " + expectedRefusal + " | " + Short(lines[4]));
        var againText = TextOf(lines[5]);
        Check(IsErrorOf(lines[5]) == false && againText is not null && Utf8(againText).AsSpan().SequenceEqual(sectionsDependentsBytes),
            "the server stays alive after the refusal: sections true with dependents (id 8914) answers the dependents sections plan | " + Short(lines[5]));
        for (var k = 0; k < requests.Length; k++)
            Check(inProcess[k] == lines[1 + k], "the in-process McpServer.Handle line for " + labels[k] + " equals the stdio line byte for byte | " + Short(inProcess[k]));
        var last = JsonNode.Parse(lines[^1]) as JsonObject;
        var listed = last?["result"]?["tools"] as JsonArray;
        Check(listed is not null && last?["id"]?.GetValue<int>() == 8920 && listed.Count(t => t?["name"]?.GetValue<string>() == "doc_update") == 1,
            "the server stays alive: tools/list (id 8920) answers and lists doc_update once | " + Short(lines[^1]));
        Check(exitCode == 0 && rest.Length == 0 && stderrText.Length == 0,
            "stdin closed: the process exits by itself with code 0, nothing more on stdout, stderr exactly empty | exit "
            + (exitCode?.ToString(CultureInfo.InvariantCulture) ?? "<none>") + " rest [" + Short(rest) + "] stderr [" + Short(stderrText) + "] in "
            + N((int)clock.ElapsedMilliseconds) + " ms");
    }
}
