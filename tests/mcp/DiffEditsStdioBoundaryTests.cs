using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bim.Core;

// P1-98: the max_affected boundary values over the real Release Bim.Mcp.dll process (stdio), not in process only. One
// server process (no DOTNET_STARTUP_HOOKS, none of the StartupHook variables passed on, as section 9's launch helper) is
// driven one request line at a time, each response line read as raw bytes up to its '\n' before the next request is
// written (the P1-95 harness of DiffEditsStdioExponentTests.cs):
//   1. initialize (id 9801): one JSON-RPC result line echoing the id.
//   2. notifications/initialized: no line.
//   3. For each case, in order (request id 9810 + 2k), over a fixture whose edit sets have the dirty closures 0 (empty),
//      1 (a lone wall E), 2 (wall D with one plan) and 4 (wall A with three plans), so the closure bound is pinned on both
//      sides of each value (the library rule: a closure larger than max_affected is edit_bound_exceeded):
//        empty,   0           -> plan        (the library plan of the empty edit set)
//        E,       0           -> exceeded    (closure 1 > 0)
//        E,       1           -> plan
//        D,       1           -> exceeded    (closure 2 > 1)
//        D,       2           -> plan
//        A,       2147483647  -> plan        (int.MaxValue, the listed maximum)
//        A,       2147483648  -> -32602      (int32 overflow)
//        A,       -1          -> -32602      (negative)
//        empty,   -0          -> -32602      (a sign, although 0 succeeds on the same edits)
//        empty,   0.0         -> -32602      (fractional form, although 0 succeeds on the same edits)
//        E,       1.0         -> -32602      (fractional form, although 1 succeeds on the same edits)
//      plan is exactly {"jsonrpc","id","result":{"content":[{"type":"text","text":<library plan>}],"isError":false}};
//      exceeded is the same shape with text {"status":"failed","code":"edit_bound_exceeded"} and isError true; -32602 is
//      exactly the whole line {"jsonrpc":"2.0","id":<id>,"error":{"code":-32602,"message":"invalid_params:
//      diff_edits_usage: usage: diff-edits --project project.json --edits edits.json [--max-affected n]"}}. The request bytes
//      hold the raw max_affected verbatim. Liveness: right after each case a valid diff_edits on A with max_affected 5 (id
//      9811 + 2k) answers the in-process line byte for byte (closure 4 within 5: the library plan of A). Then
//      (checked after all stdio pins) the in-process McpServer.Handle line for every case equals its stdio line.
//   4. tools/list (id 9840) answers one result listing diff_edits once.
//   5. stdin closed: exit code 0, nothing more on stdout, stderr exactly empty.
// Registered in tests/mcp/Program.cs right before the P1-97 and P1-95 stdio blocks and the P1-92 DiffEditsToolTests block:
// the runner stops at the first failed check, and the P1-92 in-process bound pins would otherwise name a mutation first.
// macOS CI runs only section 9 of tests/mcp, so there the test is compiled, not run (core and core-windows run it).
internal static class DiffEditsStdioBoundaryTests
{
    const string Usage = "invalid_params: diff_edits_usage: usage: diff-edits --project project.json --edits edits.json [--max-affected n]";
    const string Exceeded = "{\"status\":\"failed\",\"code\":\"edit_bound_exceeded\"}";
    const int LineMs = 60000;

    enum Outcome { Plan, BoundExceeded, InvalidParams }

    public static void Run(string work, string dotnet, string mcpDll, Func<string, string?> handle, Action<bool, string> check)
    {
        void Check(bool condition, string name) => check(condition, "P1-98 diff_edits stdio max_affected boundary: " + name);
        static string Short(string? text) => text is null ? "<null>" : text.Length > 600 ? text[..600] + "..." : text;
        static string Refusal(int id) => "{\"jsonrpc\":\"2.0\",\"id\":" + id.ToString(CultureInfo.InvariantCulture)
            + ",\"error\":{\"code\":-32602,\"message\":\"" + Usage + "\"}}";

        Check(File.Exists(mcpDll), "fixture: the Release Bim.Mcp.dll exists (" + mcpDll + ")");

        // ---- fixture: the P1-94 project plus a lone wall E ----
        var fixtures = Path.Combine(work, "p1-98-diff-edits-stdio");
        Directory.CreateDirectory(fixtures);
        static Guid G(int n) => Guid.Parse("00000000-0000-0000-0000-" + n.ToString("x12", CultureInfo.InvariantCulture));
        var provenance = new Provenance("mcp diff_edits stdio fixture", "specified");
        Element Wall(Guid wallId, double x) => new(wallId, "wall", new[] { x, 0, x + 5, 0, 3, 0.2 }, Array.Empty<Guid>(), provenance);
        Element PlanDoc(Guid planId, Guid wall) => new(planId, "plan", Array.Empty<double>(), new[] { wall }, provenance);
        var a = Wall(G(0x10), 0);
        var d = Wall(G(0x20), 20);
        var e = Wall(G(0x30), 40);
        var project = new Project(G(1), 3, new[] { a, PlanDoc(G(0x11), a.Id), PlanDoc(G(0x12), a.Id), PlanDoc(G(0x13), a.Id), d, PlanDoc(G(0x21), d.Id), e });
        ElementEdit[] Move(Element wall) => new[] { ElementEdit.Update(wall with { GeometryMetres = new[] { wall.GeometryMetres[0], 0, wall.GeometryMetres[2] + 0.4, 0, 3, 0.2 } }) };
        var editSets = new Dictionary<string, ElementEdit[]>
        {
            ["empty"] = Array.Empty<ElementEdit>(), ["E"] = Move(e), ["D"] = Move(d), ["A"] = Move(a),
        };
        var projectPath = Path.Combine(fixtures, "project.json");
        File.WriteAllText(projectPath, JsonSerializer.Serialize(project), new UTF8Encoding(false));
        var editPaths = new Dictionary<string, string>();
        var plans = new Dictionary<string, string>();
        foreach (var (key, edits) in editSets)
        {
            var path = Path.Combine(fixtures, key + ".edits.json");
            File.WriteAllText(path, JsonSerializer.Serialize(edits), new UTF8Encoding(false));
            editPaths[key] = path;
            plans[key] = JsonSerializer.Serialize(IncrementalDiff.Diff(project, edits).Plan);
        }
        var closures = editSets.ToDictionary(p => p.Key, p => IncrementalDiff.Diff(project, p.Value).Plan.DirtyIds.Length);
        Check(closures["empty"] == 0 && closures["E"] == 1 && closures["D"] == 2 && closures["A"] == 4,
            "fixture: the dirty closures are empty 0, E 1, D 2, A 4 | " + string.Join(",", closures.Select(p => p.Key + "=" + p.Value.ToString(CultureInfo.InvariantCulture))));

        string Call(int id, string edits, string bound) => "{\"jsonrpc\":\"2.0\",\"id\":" + id.ToString(CultureInfo.InvariantCulture)
            + ",\"method\":\"tools/call\",\"params\":{\"name\":\"diff_edits\",\"arguments\":{\"project_path\":" + JsonSerializer.Serialize(projectPath)
            + ",\"edits_path\":" + JsonSerializer.Serialize(editPaths[edits]) + ",\"max_affected\":" + bound + "}}}";
        const string Initialize = "{\"jsonrpc\":\"2.0\",\"id\":9801,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2024-11-05\",\"capabilities\":{},\"clientInfo\":{\"name\":\"p1-98\",\"version\":\"0\"}}}";
        const string Initialized = "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}";
        const string ToolsList = "{\"jsonrpc\":\"2.0\",\"id\":9840,\"method\":\"tools/list\"}";
        var cases = new (string Edits, string Bound, Outcome Expect)[]
        {
            ("empty", "0", Outcome.Plan),
            ("E", "0", Outcome.BoundExceeded),
            ("E", "1", Outcome.Plan),
            ("D", "1", Outcome.BoundExceeded),
            ("D", "2", Outcome.Plan),
            ("A", "2147483647", Outcome.Plan),
            ("A", "2147483648", Outcome.InvalidParams),
            ("A", "-1", Outcome.InvalidParams),
            ("empty", "-0", Outcome.InvalidParams),
            ("empty", "0.0", Outcome.InvalidParams),
            ("E", "1.0", Outcome.InvalidParams),
        };
        static string Label((string Edits, string Bound, Outcome Expect) c) => "max_affected " + c.Bound + " on edit set " + c.Edits;
        var requests = cases.Select((c, k) => Call(9810 + 2 * k, c.Edits, c.Bound)).ToArray();
        var valids = cases.Select((_, k) => Call(9811 + 2 * k, "A", "5")).ToArray();
        for (var k = 0; k < cases.Length; k++)
            Check(requests[k].Contains(",\"max_affected\":" + cases[k].Bound + "}}}", StringComparison.Ordinal),
                "the request line holds the raw max_affected " + cases[k].Bound + " verbatim (not re-serialised) | " + Short(requests[k]));
        static bool IsToolResult(JsonObject? response, int id, string text, bool isError) => response is not null && response.Count == 3
            && response["jsonrpc"]?.GetValue<string>() == "2.0" && response["id"]?.GetValue<int>() == id
            && response["result"] is JsonObject result && result.Count == 2
            && result["content"] is JsonArray content && content.Count == 1 && content[0] is JsonObject entry && entry.Count == 2
            && entry["type"]?.GetValue<string>() == "text" && entry["text"]?.GetValue<string>() == text && result["isError"]?.GetValue<bool>() == isError;

        // In-process lines for the very same requests; checked after the stdio pins, so a red run names the stdio pin first.
        var inCases = requests.Select(handle).ToArray();
        var inValids = valids.Select(handle).ToArray();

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
            for (var k = 0; k < cases.Length; k++) { script.Add((requests[k], true)); script.Add((valids[k], true)); }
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
        var expected = 2 + 2 * cases.Length;
        Check(problem.Length == 0 && lines.Count == expected,
            "the real process answered " + expected.ToString(CultureInfo.InvariantCulture) + " lines, one per request (the notification none) | " + seen);
        if (lines.Count != expected) return;

        var init = JsonNode.Parse(lines[0]) as JsonObject;
        Check(init is not null && init["id"]?.GetValue<int>() == 9801 && init["result"]?["protocolVersion"]?.GetValue<string>() == "2024-11-05" && !init.ContainsKey("error"),
            "initialize: one result line echoing id 9801 | " + Short(lines[0]));
        for (var k = 0; k < cases.Length; k++)
        {
            var id = 9810 + 2 * k;
            var line = lines[1 + 2 * k];
            var c = cases[k];
            switch (c.Expect)
            {
                case Outcome.Plan:
                    Check(IsToolResult(JsonNode.Parse(line) as JsonObject, id, plans[c.Edits], false),
                        Label(c) + " (closure " + closures[c.Edits].ToString(CultureInfo.InvariantCulture) + ") over stdio is exactly the tool result with the library plan, isError false (id "
                        + id.ToString(CultureInfo.InvariantCulture) + ") | " + Short(line));
                    break;
                case Outcome.BoundExceeded:
                    Check(IsToolResult(JsonNode.Parse(line) as JsonObject, id, Exceeded, true),
                        Label(c) + " (closure " + closures[c.Edits].ToString(CultureInfo.InvariantCulture) + ") over stdio is exactly the tool result " + Exceeded + ", isError true (id "
                        + id.ToString(CultureInfo.InvariantCulture) + ") | " + Short(line));
                    break;
                default:
                    Check(line == Refusal(id), Label(c) + " over stdio is exactly the whole line " + Refusal(id) + " | " + Short(line));
                    break;
            }
            Check(lines[2 + 2 * k] == inValids[k] && IsToolResult(JsonNode.Parse(lines[2 + 2 * k]) as JsonObject, id + 1, plans["A"], false),
                "the server stays alive after " + Label(c) + ": the next valid diff_edits on A with max_affected 5 (id "
                + (id + 1).ToString(CultureInfo.InvariantCulture) + ") answers the in-process line byte for byte (the library plan) | " + Short(lines[2 + 2 * k]));
        }
        for (var k = 0; k < cases.Length; k++)
            Check(inCases[k] == lines[1 + 2 * k],
                "the in-process McpServer.Handle line for the same " + Label(cases[k]) + " request equals the stdio line | " + Short(inCases[k]));
        var last = JsonNode.Parse(lines[^1]) as JsonObject;
        var listed = last?["result"]?["tools"] as JsonArray;
        Check(listed is not null && last?["id"]?.GetValue<int>() == 9840
            && listed.Count(t => t?["name"]?.GetValue<string>() == "diff_edits") == 1,
            "the server stays alive: tools/list (id 9840) answers and lists diff_edits once | " + Short(lines[^1]));
        Check(exitCode == 0 && rest.Length == 0 && stderrText.Length == 0,
            "stdin closed: the process exits by itself with code 0, nothing more on stdout, stderr exactly empty | exit "
            + (exitCode?.ToString(CultureInfo.InvariantCulture) ?? "<none>") + " rest [" + Short(rest) + "] stderr [" + Short(stderrText) + "] in "
            + clock.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture) + " ms");
    }
}
