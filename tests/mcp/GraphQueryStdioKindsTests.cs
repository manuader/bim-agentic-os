using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bim.Core;

// P2-93 (P2-94 adds two duplicate shapes, 4b): the P2-91 graph_query kind pins (unsorted kinds printed sorted, a
// duplicate kind refused), over the real Release
// Bim.Mcp.dll process (stdio), not in process only. Fixture: the P2-89 literal one (L level; W wall needs L on_level; D door
// needs W hosted_by; B beam needs D depends_on; X column without edges). One server process (no DOTNET_STARTUP_HOOKS, none
// of the StartupHook variables passed on, as the P1-95 launch) is driven one request line at a time, each response line
// read as raw bytes up to its '\n' before the next request is written:
//   1. initialize (id 9301): one JSON-RPC result line echoing the id.
//   2. notifications/initialized: no line.
//   3. path B -> W (prerequisites) with kind ["hosted_by","depends_on"] (id 9310) and closure of L (dependents) with kind
//      ["on_level","depends_on","hosted_by"] (id 9312), the request bytes holding the kinds verbatim in that order: each
//      stdio line is byte-equal to the in-process McpServer.Handle line of the same request (same id) with the kinds given
//      sorted, and its text is the P2-91 literal (edge_kinds sorted). Right after each, the sorted-kinds request (id 9311,
//      9313) answers the in-process line byte for byte (liveness by the next answer, not by sampling HasExited).
//   4. the same path and closure with kind ["hosted_by","depends_on","hosted_by"] (ids 9314, 9316): exactly the whole line
//      {"jsonrpc":"2.0","id":<id>,"error":{"code":-32602,"message":"invalid_params: graph_query_usage: duplicate kind:
//      hosted_by"}}, each followed by the sorted-kinds request (ids 9315, 9317) answering the in-process line.
//   4b. P2-94: the path with kind ["depends_on","on_level","bounds","depends_on"] (id 9318) and the closure with kind
//      ["depends_on","depends_on"] (id 9320): exactly the whole -32602 line naming the first repeated value as given,
//      "duplicate kind: depends_on", each followed by the sorted-kinds request (ids 9319, 9321) answering the in-process
//      line. Shown red over stdio by its own mutation: with the duplicate-kind check in GraphQueryCommand disabled, the
//      duplicate probes answer a success line instead and the stdio refusal pins fail first (core and core-windows).
//   5. tools/list (id 9330) answers one result listing graph_query once.
//   6. stdin closed: the process exits by itself with exit code 0, nothing more on stdout, stderr exactly empty.
//   Then (after all stdio pins) the in-process McpServer.Handle line of every request equals its stdio line.
// Registered in tests/mcp/Program.cs right before the P2-89 GraphQueryLiteralToolTests block: the runner stops at the
// first failed check, and the P2-91 in-process pins would otherwise name a mutation first. macOS CI runs only section 9 of
// tests/mcp, so there the test is compiled, not run (core and core-windows run it).
internal static class GraphQueryStdioKindsTests
{
    const string L = "10000000-0000-4000-8000-000000000001";
    const string W = "20000000-0000-4000-8000-000000000002";
    const string D = "30000000-0000-4000-8000-000000000003";
    const string B = "40000000-0000-4000-8000-000000000004";
    const string X = "50000000-0000-4000-8000-000000000005";
    const string DuplicatePrefix = "invalid_params: graph_query_usage: duplicate kind: ";
    const string PathLiteral = """{"status":"succeeded","id":"40000000-0000-4000-8000-000000000004","kind":"beam","direction":"prerequisites","edge_kinds":["depends_on","hosted_by"],"closure":false,"path":"20000000-0000-4000-8000-000000000002","found":true,"nodes":[{"id":"40000000-0000-4000-8000-000000000004","kind":"beam"},{"id":"30000000-0000-4000-8000-000000000003","kind":"door"},{"id":"20000000-0000-4000-8000-000000000002","kind":"wall"}],"edges":[{"dependent":"40000000-0000-4000-8000-000000000004","prerequisite":"30000000-0000-4000-8000-000000000003","kind":"depends_on"},{"dependent":"30000000-0000-4000-8000-000000000003","prerequisite":"20000000-0000-4000-8000-000000000002","kind":"hosted_by"}]}""";
    const string ClosureLiteral = """{"status":"succeeded","id":"10000000-0000-4000-8000-000000000001","kind":"level","direction":"dependents","edge_kinds":["depends_on","hosted_by","on_level"],"closure":true,"nodes":[{"id":"20000000-0000-4000-8000-000000000002","kind":"wall"},{"id":"30000000-0000-4000-8000-000000000003","kind":"door"},{"id":"40000000-0000-4000-8000-000000000004","kind":"beam"}]}""";
    const int LineMs = 60000;

    static Element E(string id, string kind, params string[] dependencies) =>
        new(Guid.Parse(id), kind, [0.0], dependencies.Select(Guid.Parse).ToArray(), new Provenance("graph-query-stdio-kinds-tests", "unit"));

    public static void Run(string work, string dotnet, string mcpDll, Func<string, string?> handle, Action<bool, string> check)
    {
        void Check(bool condition, string name) => check(condition, "P2-93 graph_query stdio kinds: " + name);
        static string Short(string? text) => text is null ? "<null>" : text.Length > 900 ? text[..900] + "..." : text;
        static string Refusal(int id, string kind) => "{\"jsonrpc\":\"2.0\",\"id\":" + id.ToString(CultureInfo.InvariantCulture)
            + ",\"error\":{\"code\":-32602,\"message\":\"" + DuplicatePrefix + kind + "\"}}";
        static string? TextOf(string? line)
        {
            if (line is null) return null;
            try { return JsonNode.Parse(line)?["result"]?["content"]?[0]?["text"]?.GetValue<string>(); }
            catch (Exception error) when (error is JsonException or InvalidOperationException) { return null; }
        }

        Check(File.Exists(mcpDll), "fixture: the Release Bim.Mcp.dll exists (" + mcpDll + ")");

        // ---- fixture (the P2-89 one) ----
        var fixtures = Path.Combine(work, "p2-93-graph-query-stdio");
        Directory.CreateDirectory(fixtures);
        var project = new Project(Guid.Parse("6c000000-0000-4000-8000-000000000093"), 1,
            [E(B, "beam", D), E(X, "column"), E(D, "door", W), E(W, "wall", L), E(L, "level")]);
        var projectPath = Path.Combine(fixtures, "project.json");
        File.WriteAllText(projectPath, JsonSerializer.Serialize(project), new UTF8Encoding(false));

        static string KindsJson(params string[] kinds) => "[" + string.Join(",", kinds.Select(k => "\"" + k + "\"")) + "]";
        string Call(int id, string arguments) => "{\"jsonrpc\":\"2.0\",\"id\":" + id.ToString(CultureInfo.InvariantCulture)
            + ",\"method\":\"tools/call\",\"params\":{\"name\":\"graph_query\",\"arguments\":{\"project_path\":" + JsonSerializer.Serialize(projectPath)
            + "," + arguments + "}}}";
        string PathArgs(string kinds) => "\"id\":\"" + B + "\",\"direction\":\"prerequisites\",\"path\":\"" + W + "\",\"kind\":" + kinds;
        string ClosureArgs(string kinds) => "\"id\":\"" + L + "\",\"direction\":\"dependents\",\"closure\":true,\"kind\":" + kinds;
        var pathUnsorted = KindsJson("hosted_by", "depends_on");
        var pathSorted = KindsJson("depends_on", "hosted_by");
        var closureUnsorted = KindsJson("on_level", "depends_on", "hosted_by");
        var closureSorted = KindsJson("depends_on", "hosted_by", "on_level");
        var duplicate = KindsJson("hosted_by", "depends_on", "hosted_by");
        var duplicateLate = KindsJson("depends_on", "on_level", "bounds", "depends_on");
        var duplicateAdjacent = KindsJson("depends_on", "depends_on");

        const string Initialize = "{\"jsonrpc\":\"2.0\",\"id\":9301,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2024-11-05\",\"capabilities\":{},\"clientInfo\":{\"name\":\"p2-93\",\"version\":\"0\"}}}";
        const string Initialized = "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}";
        const string ToolsList = "{\"jsonrpc\":\"2.0\",\"id\":9330,\"method\":\"tools/list\"}";
        // (label, probe request, the same request with the kinds sorted (its in-process line is the expected answer for an
        // unsorted probe), the valid follow-up, its literal text, the kind the duplicate refusal names or null when the
        // probe succeeds)
        var probes = new (string Label, string Probe, string SortedTwin, string Valid, string Literal, string? Refused)[]
        {
            ("path B -> W, kind hosted_by depends_on (unsorted)", Call(9310, PathArgs(pathUnsorted)), Call(9310, PathArgs(pathSorted)), Call(9311, PathArgs(pathSorted)), PathLiteral, null),
            ("closure of L, kind on_level depends_on hosted_by (unsorted)", Call(9312, ClosureArgs(closureUnsorted)), Call(9312, ClosureArgs(closureSorted)), Call(9313, ClosureArgs(closureSorted)), ClosureLiteral, null),
            ("path B -> W, kind hosted_by depends_on hosted_by (duplicate)", Call(9314, PathArgs(duplicate)), "", Call(9315, PathArgs(pathSorted)), PathLiteral, "hosted_by"),
            ("closure of L, kind hosted_by depends_on hosted_by (duplicate)", Call(9316, ClosureArgs(duplicate)), "", Call(9317, ClosureArgs(closureSorted)), ClosureLiteral, "hosted_by"),
            ("P2-94 path B -> W, kind depends_on on_level bounds depends_on (late duplicate)", Call(9318, PathArgs(duplicateLate)), "", Call(9319, PathArgs(pathSorted)), PathLiteral, "depends_on"),
            ("P2-94 closure of L, kind depends_on depends_on (adjacent duplicate)", Call(9320, ClosureArgs(duplicateAdjacent)), "", Call(9321, ClosureArgs(closureSorted)), ClosureLiteral, "depends_on"),
        };
        Check(probes[0].Probe.Contains(",\"kind\":[\"hosted_by\",\"depends_on\"]}}}", StringComparison.Ordinal)
            && probes[1].Probe.Contains(",\"kind\":[\"on_level\",\"depends_on\",\"hosted_by\"]}}}", StringComparison.Ordinal)
            && probes[2].Probe.Contains(",\"kind\":[\"hosted_by\",\"depends_on\",\"hosted_by\"]}}}", StringComparison.Ordinal)
            && probes[3].Probe.Contains(",\"kind\":[\"hosted_by\",\"depends_on\",\"hosted_by\"]}}}", StringComparison.Ordinal)
            && probes[4].Probe.Contains(",\"kind\":[\"depends_on\",\"on_level\",\"bounds\",\"depends_on\"]}}}", StringComparison.Ordinal)
            && probes[5].Probe.Contains(",\"kind\":[\"depends_on\",\"depends_on\"]}}}", StringComparison.Ordinal),
            "the request lines hold the kinds verbatim in the given order (not re-serialised) | " + Short(probes[0].Probe));

        // In-process lines (the P2-91 path); compared after the stdio pins, so a red run names the stdio pin first.
        var inProbes = probes.Select(p => handle(p.Probe)).ToArray();
        var inTwins = probes.Select(p => p.Refused is not null ? null : handle(p.SortedTwin)).ToArray();
        var inValids = probes.Select(p => handle(p.Valid)).ToArray();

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
            foreach (var p in probes) { script.Add((p.Probe, true)); script.Add((p.Valid, true)); }
            script.Add((ToolsList, true));
            foreach (var (request, answers) in script)
            {
                Send(request);
                if (!answers) continue;
                var line = Receive();
                if (line is null) { problem = "no response line within " + LineMs.ToString(CultureInfo.InvariantCulture) + " ms to " + Short(request); break; }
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
            else if (problem.Length == 0) problem = "no exit within " + LineMs.ToString(CultureInfo.InvariantCulture) + " ms after stdin closed";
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
        var expected = 2 + 2 * probes.Length;
        Check(problem.Length == 0 && lines.Count == expected,
            "the real process answered " + expected.ToString(CultureInfo.InvariantCulture) + " lines, one per request (the notification none) | " + seen);
        if (lines.Count != expected) return;

        var init = JsonNode.Parse(lines[0]) as JsonObject;
        Check(init is not null && init["id"]?.GetValue<int>() == 9301 && init["result"]?["protocolVersion"]?.GetValue<string>() == "2024-11-05" && !init.ContainsKey("error"),
            "initialize: one result line echoing id 9301 | " + Short(lines[0]));
        for (var k = 0; k < probes.Length; k++)
        {
            var (label, _, _, _, literal, refused) = probes[k];
            var line = lines[1 + 2 * k];
            var probeId = 9310 + 2 * k;
            if (refused is not null)
                Check(line == Refusal(probeId, refused), label + " over stdio is exactly the whole line " + Refusal(probeId, refused) + " | " + Short(line));
            else
            {
                Check(line == inTwins[k], label + " over stdio is byte-equal to the in-process line of the same request with the kinds sorted | got " + Short(line) + " | want " + Short(inTwins[k]));
                Check(TextOf(line) == literal, label + " over stdio: the text is the P2-91 literal, edge_kinds sorted | " + Short(line));
            }
            Check(lines[2 + 2 * k] == inValids[k] && TextOf(lines[2 + 2 * k]) == literal,
                "the server stays alive after " + label + ": the next sorted-kinds request (id " + (probeId + 1).ToString(CultureInfo.InvariantCulture)
                + ") answers the in-process line byte for byte (the literal) | " + Short(lines[2 + 2 * k]));
        }
        for (var k = 0; k < probes.Length; k++)
            Check(inProbes[k] == lines[1 + 2 * k],
                "the in-process McpServer.Handle line for the same " + probes[k].Label + " request equals the stdio line | " + Short(inProbes[k]));
        var last = JsonNode.Parse(lines[^1]) as JsonObject;
        var listed = last?["result"]?["tools"] as JsonArray;
        Check(listed is not null && last?["id"]?.GetValue<int>() == 9330
            && listed.Count(t => t?["name"]?.GetValue<string>() == "graph_query") == 1,
            "the server stays alive: tools/list (id 9330) answers and lists graph_query once | " + Short(lines[^1]));
        Check(exitCode == 0 && rest.Length == 0 && stderrText.Length == 0,
            "stdin closed: the process exits by itself with code 0, nothing more on stdout, stderr exactly empty | exit "
            + (exitCode?.ToString(CultureInfo.InvariantCulture) ?? "<none>") + " rest [" + Short(rest) + "] stderr [" + Short(stderrText) + "] in "
            + clock.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture) + " ms");
    }
}
