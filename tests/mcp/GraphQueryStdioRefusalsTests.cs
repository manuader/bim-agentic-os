using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bim.Core;

// P2-95: the P2-86/P1-91 graph_query typed refusals (tool results, isError true) over the real Release Bim.Mcp.dll
// process (stdio), not in process only. Before P2-95 only one refusal travelled through the real server (P2-86 section 6:
// an unknown --id with the default direction, its text compared with the CLI stdout); this pins the rest. Fixture: the
// P2-89 literal one (L level; W wall needs L on_level; D door needs W hosted_by; B beam needs D depends_on; X column
// without edges) plus four broken project files (not JSON, JSON that is not a Project, a dangling dependency, a duplicated
// id) and a path under a directory that does not exist. One server process (no DOTNET_STARTUP_HOOKS, none of the
// StartupHook variables passed on, as the P1-95 launch) is driven one request line at a time, each response line read as
// raw bytes up to its '\n' before the next request is written:
//   1. initialize (id 9501): one JSON-RPC result line echoing the id.
//   2. notifications/initialized: no line.
//   3. eight tools/call graph_query refusals (ids 9510, 9512, ... 9524), each exactly the whole line
//      {"jsonrpc":"2.0","id":<id>,"result":{"content":[{"type":"text","text":"<the CLI envelope, quotes escaped>"}],
//      "isError":true}}:
//        graph_query_id_unknown, detail the --path target (B -> an absent well-formed guid);
//        graph_query_id_unknown, detail the --id when both the --id and the --path target are absent;
//        graph_query_id_unknown, detail the lower-case id for an upper-case absent --id with closure;
//        graph_query_project_invalid for a JSON file that is not a Project and for a file that is not JSON;
//        missing_dependency (a dangling dependency); duplicate_id (a duplicated id);
//        input_not_found (a project file under a directory that does not exist).
//      Right after each, the closure of L (dependents, kind depends_on hosted_by on_level) (ids 9511, ... 9525) answers
//      the in-process line byte for byte and its text is the P2-91 literal (liveness by the next answer).
//   4. tools/list (id 9530) answers one result listing graph_query once.
//   5. stdin closed: the process exits by itself with exit code 0, nothing more on stdout, stderr exactly empty.
//   Then (after all stdio pins) the in-process McpServer.Handle line of every request equals its stdio line.
// Shown red over stdio by its own mutation: with GraphQueryCommand.IdUnknown renamed, the first refusal pin here fails
// first (core and core-windows). Registered in tests/mcp/Program.cs right after the P2-93 GraphQueryStdioKindsTests block,
// before the P2-89/P2-86 in-process pins (the runner stops at the first failed check). macOS CI runs only section 9 of
// tests/mcp, so there the test is compiled, not run (core and core-windows run it).
internal static class GraphQueryStdioRefusalsTests
{
    const string L = "10000000-0000-4000-8000-000000000001";
    const string W = "20000000-0000-4000-8000-000000000002";
    const string D = "30000000-0000-4000-8000-000000000003";
    const string B = "40000000-0000-4000-8000-000000000004";
    const string X = "50000000-0000-4000-8000-000000000005";
    const string Absent = "9f000000-0000-4000-8000-0000000000aa";
    const string Other = "9e000000-0000-4000-8000-0000000000bb";
    const string Gone = "9d000000-0000-4000-8000-0000000000cc";
    const string ClosureLiteral = """{"status":"succeeded","id":"10000000-0000-4000-8000-000000000001","kind":"level","direction":"dependents","edge_kinds":["depends_on","hosted_by","on_level"],"closure":true,"nodes":[{"id":"20000000-0000-4000-8000-000000000002","kind":"wall"},{"id":"30000000-0000-4000-8000-000000000003","kind":"door"},{"id":"40000000-0000-4000-8000-000000000004","kind":"beam"}]}""";
    const int LineMs = 60000;

    static Element E(string id, string kind, params string[] dependencies) =>
        new(Guid.Parse(id), kind, [0.0], dependencies.Select(Guid.Parse).ToArray(), new Provenance("graph-query-stdio-refusals-tests", "unit"));

    public static void Run(string work, string dotnet, string mcpDll, Func<string, string?> handle, Action<bool, string> check)
    {
        void Check(bool condition, string name) => check(condition, "P2-95 graph_query stdio refusals: " + name);
        static string Short(string? text) => text is null ? "<null>" : text.Length > 900 ? text[..900] + "..." : text;
        static string N(int value) => value.ToString(CultureInfo.InvariantCulture);
        static string? TextOf(string? line)
        {
            if (line is null) return null;
            try { return JsonNode.Parse(line)?["result"]?["content"]?[0]?["text"]?.GetValue<string>(); }
            catch (Exception error) when (error is JsonException or InvalidOperationException) { return null; }
        }
        // The whole tools/call line of a refusal: the CLI envelope {"status":"failed","code"[,"detail"]} as the text
        // (its quotes escaped, nothing else to escape), isError true.
        static string Refusal(int id, string code, string? detail)
        {
            var text = "{\"status\":\"failed\",\"code\":\"" + code + "\"" + (detail is null ? "" : ",\"detail\":\"" + detail + "\"") + "}";
            return "{\"jsonrpc\":\"2.0\",\"id\":" + N(id) + ",\"result\":{\"content\":[{\"type\":\"text\",\"text\":\""
                + text.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"}],\"isError\":true}}";
        }

        Check(File.Exists(mcpDll), "fixture: the Release Bim.Mcp.dll exists (" + mcpDll + ")");

        // ---- fixtures ----
        var fixtures = Path.Combine(work, "p2-95-graph-query-stdio-refusals");
        if (Directory.Exists(fixtures)) Directory.Delete(fixtures, true);
        Directory.CreateDirectory(fixtures);
        var projectId = Guid.Parse("6c000000-0000-4000-8000-000000000095");
        var utf8 = new UTF8Encoding(false);
        var projectPath = Path.Combine(fixtures, "project.json");
        File.WriteAllText(projectPath, JsonSerializer.Serialize(new Project(projectId, 1,
            [E(B, "beam", D), E(X, "column"), E(D, "door", W), E(W, "wall", L), E(L, "level")])), utf8);
        var notProject = Path.Combine(fixtures, "not-project.json");
        File.WriteAllText(notProject, "{\"Id\":\"6c000000-0000-4000-8000-000000000096\",\"Revision\":1}", utf8);
        var notJson = Path.Combine(fixtures, "not-json.json");
        File.WriteAllText(notJson, "{ \"Id\": ", utf8);
        var dangling = Path.Combine(fixtures, "dangling.json");
        File.WriteAllText(dangling, JsonSerializer.Serialize(new Project(projectId, 1, [E(W, "wall", Gone), E(L, "level")])), utf8);
        var duplicate = Path.Combine(fixtures, "duplicate.json");
        File.WriteAllText(duplicate, JsonSerializer.Serialize(new Project(projectId, 1, [E(W, "wall"), E(W, "wall")])), utf8);
        var missing = Path.Combine(fixtures, "absent", "project.json");

        string Call(int id, string project, string arguments) => "{\"jsonrpc\":\"2.0\",\"id\":" + N(id)
            + ",\"method\":\"tools/call\",\"params\":{\"name\":\"graph_query\",\"arguments\":{\"project_path\":" + JsonSerializer.Serialize(project)
            + "," + arguments + "}}}";
        string Valid(int id) => Call(id, projectPath, "\"id\":\"" + L + "\",\"direction\":\"dependents\",\"closure\":true,\"kind\":[\"depends_on\",\"hosted_by\",\"on_level\"]");

        const string Initialize = "{\"jsonrpc\":\"2.0\",\"id\":9501,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2024-11-05\",\"capabilities\":{},\"clientInfo\":{\"name\":\"p2-95\",\"version\":\"0\"}}}";
        const string Initialized = "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}";
        const string ToolsList = "{\"jsonrpc\":\"2.0\",\"id\":9530,\"method\":\"tools/list\"}";
        // (label, probe request, the pinned code, the pinned detail or null)
        var probes = new (string Label, string Probe, string Code, string? Detail)[]
        {
            ("an absent --path target (B -> absent)", Call(9510, projectPath, "\"id\":\"" + B + "\",\"direction\":\"prerequisites\",\"path\":\"" + Absent + "\""), "graph_query_id_unknown", Absent),
            ("an absent --id with an absent --path target", Call(9512, projectPath, "\"id\":\"" + Other + "\",\"path\":\"" + Absent + "\""), "graph_query_id_unknown", Other),
            ("an upper-case absent --id with closure", Call(9514, projectPath, "\"id\":\"" + Absent.ToUpperInvariant() + "\",\"direction\":\"dependents\",\"closure\":true"), "graph_query_id_unknown", Absent),
            ("a JSON file that is not a Project", Call(9516, notProject, "\"id\":\"" + L + "\""), "graph_query_project_invalid", null),
            ("a file that is not JSON", Call(9518, notJson, "\"id\":\"" + L + "\""), "graph_query_project_invalid", null),
            ("a dangling dependency", Call(9520, dangling, "\"id\":\"" + W + "\""), "missing_dependency", null),
            ("a duplicated id", Call(9522, duplicate, "\"id\":\"" + W + "\""), "duplicate_id", null),
            ("a project file under an absent directory", Call(9524, missing, "\"id\":\"" + L + "\""), "input_not_found", null),
        };
        var valids = probes.Select((_, k) => Valid(9511 + 2 * k)).ToArray();

        // In-process lines; compared after the stdio pins, so a red run names the stdio pin first.
        var inProbes = probes.Select(p => handle(p.Probe)).ToArray();
        var inValids = valids.Select(v => handle(v)).ToArray();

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
            for (var k = 0; k < probes.Length; k++) { script.Add((probes[k].Probe, true)); script.Add((valids[k], true)); }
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
        var expected = 2 + 2 * probes.Length;
        Check(problem.Length == 0 && lines.Count == expected,
            "the real process answered " + N(expected) + " lines, one per request (the notification none) | " + seen);
        if (lines.Count != expected) return;

        var init = JsonNode.Parse(lines[0]) as JsonObject;
        Check(init is not null && init["id"]?.GetValue<int>() == 9501 && init["result"]?["protocolVersion"]?.GetValue<string>() == "2024-11-05" && !init.ContainsKey("error"),
            "initialize: one result line echoing id 9501 | " + Short(lines[0]));
        for (var k = 0; k < probes.Length; k++)
        {
            var (label, _, code, detail) = probes[k];
            var line = lines[1 + 2 * k];
            var probeId = 9510 + 2 * k;
            var want = Refusal(probeId, code, detail);
            Check(line == want, label + " over stdio is exactly the whole line " + want + " (" + code + ", isError true) | got " + Short(line));
            Check(lines[2 + 2 * k] == inValids[k] && TextOf(lines[2 + 2 * k]) == ClosureLiteral,
                "the server stays alive after " + label + ": the closure of L (id " + N(probeId + 1)
                + ") answers the in-process line byte for byte (the P2-91 literal) | " + Short(lines[2 + 2 * k]));
        }
        for (var k = 0; k < probes.Length; k++)
            Check(inProbes[k] == lines[1 + 2 * k],
                "the in-process McpServer.Handle line for the same " + probes[k].Label + " request equals the stdio line | " + Short(inProbes[k]));
        var last = JsonNode.Parse(lines[^1]) as JsonObject;
        var listed = last?["result"]?["tools"] as JsonArray;
        Check(listed is not null && last?["id"]?.GetValue<int>() == 9530
            && listed.Count(t => t?["name"]?.GetValue<string>() == "graph_query") == 1,
            "the server stays alive: tools/list (id 9530) answers and lists graph_query once | " + Short(lines[^1]));
        Check(!File.Exists(missing) && !Directory.Exists(Path.GetDirectoryName(missing)), "the missing project file (and its directory) was not created");
        Check(exitCode == 0 && rest.Length == 0 && stderrText.Length == 0,
            "stdin closed: the process exits by itself with code 0, nothing more on stdout, stderr exactly empty | exit "
            + (exitCode?.ToString(CultureInfo.InvariantCulture) ?? "<none>") + " rest [" + Short(rest) + "] stderr [" + Short(stderrText) + "] in "
            + clock.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture) + " ms");
    }
}
