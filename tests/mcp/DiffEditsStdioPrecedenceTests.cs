using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bim.Core;

// P1-97: the P1-93 flag-shaped-path precedence pins over the real Release Bim.Mcp.dll process (stdio), not in process only.
// One server process (no DOTNET_STARTUP_HOOKS, none of the StartupHook variables passed on, as section 9's launch helper)
// is driven one request line at a time, each response line read as raw bytes up to its '\n' before the next request is
// written (the P1-95 harness of DiffEditsStdioExponentTests.cs):
//   1. initialize (id 9701): one JSON-RPC result line echoing the id.
//   2. notifications/initialized: no line.
//   3. For each P1-93 case, in order (request id 9710 + 2k):
//        project_path "--max-affected", max_affected -1          -> tool result
//        edits_path "--store",          max_affected 5.0         -> tool result
//        project_path "--store",        max_affected 2147483648  -> tool result
//        project_path "--max-affected", max_affected "5" (string) -> -32602
//      a tool result is exactly {"jsonrpc","id","result":{"content":[{"type":"text","text":
//      "{\"status\":\"failed\",\"code\":\"diff_edits_usage\"}"}],"isError":true}} (the P1-93 in-process shape), and the
//      -32602 line is exactly {"jsonrpc":"2.0","id":<id>,"error":{"code":-32602,"message":"invalid_params: diff_edits_usage:
//      usage: diff-edits --project project.json --edits edits.json [--max-affected n]"}}. The request bytes hold the raw
//      max_affected verbatim. Liveness: right after each case a valid diff_edits with max_affected 5 (id 9711 + 2k) answers
//      the success plan line, byte-equal to the in-process McpServer.Handle line (the library plan, dirty closure 4). Then
//      (checked after all stdio pins) the in-process McpServer.Handle line for every case equals its stdio line.
//   4. tools/list (id 9730) answers one result listing diff_edits once.
//   5. stdin closed: exit code 0, nothing more on stdout, stderr exactly empty.
// Registered in tests/mcp/Program.cs right before the P1-95 stdio block and the P1-92 DiffEditsToolTests block: the runner
// stops at the first failed check, and the P1-93 in-process pins would otherwise name a mutation first. macOS CI runs only
// section 9 of tests/mcp, so there the test is compiled, not run (core and core-windows run it).
internal static class DiffEditsStdioPrecedenceTests
{
    const string Usage = "invalid_params: diff_edits_usage: usage: diff-edits --project project.json --edits edits.json [--max-affected n]";
    const int LineMs = 60000;

    public static void Run(string work, string dotnet, string mcpDll, Func<string, string?> handle, Action<bool, string> check)
    {
        void Check(bool condition, string name) => check(condition, "P1-97 diff_edits stdio flag-shaped precedence: " + name);
        static string Short(string? text) => text is null ? "<null>" : text.Length > 600 ? text[..600] + "..." : text;
        static string Refusal(int id) => "{\"jsonrpc\":\"2.0\",\"id\":" + id.ToString(CultureInfo.InvariantCulture)
            + ",\"error\":{\"code\":-32602,\"message\":\"" + Usage + "\"}}";

        Check(File.Exists(mcpDll), "fixture: the Release Bim.Mcp.dll exists (" + mcpDll + ")");

        // ---- fixture (the P1-94 one) ----
        var fixtures = Path.Combine(work, "p1-97-diff-edits-stdio");
        Directory.CreateDirectory(fixtures);
        static Guid G(int n) => Guid.Parse("00000000-0000-0000-0000-" + n.ToString("x12", CultureInfo.InvariantCulture));
        var provenance = new Provenance("mcp diff_edits stdio fixture", "specified");
        Element Wall(Guid wallId, double x) => new(wallId, "wall", new[] { x, 0, x + 5, 0, 3, 0.2 }, Array.Empty<Guid>(), provenance);
        Element PlanDoc(Guid planId, Guid wall) => new(planId, "plan", Array.Empty<double>(), new[] { wall }, provenance);
        var a = Wall(G(0x10), 0);
        var d = Wall(G(0x20), 20);
        var project = new Project(G(1), 3, new[] { a, PlanDoc(G(0x11), a.Id), PlanDoc(G(0x12), a.Id), PlanDoc(G(0x13), a.Id), d, PlanDoc(G(0x21), d.Id) });
        var updateA = new[] { ElementEdit.Update(a with { GeometryMetres = new[] { 0, 0, 5.4, 0, 3, 0.2 } }) };
        var projectPath = Path.Combine(fixtures, "project.json");
        var editsPath = Path.Combine(fixtures, "update-a.edits.json");
        File.WriteAllText(projectPath, JsonSerializer.Serialize(project), new UTF8Encoding(false));
        File.WriteAllText(editsPath, JsonSerializer.Serialize(updateA), new UTF8Encoding(false));
        var diff = IncrementalDiff.Diff(project, updateA);
        var library = JsonSerializer.Serialize(diff.Plan);
        Check(diff.Plan.DirtyIds.Length == 4, "fixture: updating wall A has the dirty closure 4");

        string Call(int id, string projectArgument, string editsArgument, string bound) => "{\"jsonrpc\":\"2.0\",\"id\":" + id.ToString(CultureInfo.InvariantCulture)
            + ",\"method\":\"tools/call\",\"params\":{\"name\":\"diff_edits\",\"arguments\":{\"project_path\":" + JsonSerializer.Serialize(projectArgument)
            + ",\"edits_path\":" + JsonSerializer.Serialize(editsArgument) + ",\"max_affected\":" + bound + "}}}";
        const string Initialize = "{\"jsonrpc\":\"2.0\",\"id\":9701,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2024-11-05\",\"capabilities\":{},\"clientInfo\":{\"name\":\"p1-97\",\"version\":\"0\"}}}";
        const string Initialized = "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}";
        const string ToolsList = "{\"jsonrpc\":\"2.0\",\"id\":9730,\"method\":\"tools/list\"}";
        const string UsageText = "{\"status\":\"failed\",\"code\":\"diff_edits_usage\"}";
        // (label, project_path, edits_path, raw max_affected, expects the usage tool result rather than -32602)
        var cases = new (string Label, string Project, string Edits, string Bound, bool ToolResult)[]
        {
            ("a flag-shaped project_path --max-affected with max_affected -1", "--max-affected", editsPath, "-1", true),
            ("a flag-shaped edits_path --store with max_affected 5.0", projectPath, "--store", "5.0", true),
            ("a flag-shaped project_path --store with max_affected 2147483648", "--store", editsPath, "2147483648", true),
            ("a flag-shaped project_path --max-affected with max_affected \"5\" (not a number)", "--max-affected", editsPath, "\"5\"", false),
        };
        var requests = cases.Select((c, k) => Call(9710 + 2 * k, c.Project, c.Edits, c.Bound)).ToArray();
        var valids = cases.Select((_, k) => Call(9711 + 2 * k, projectPath, editsPath, "5")).ToArray();
        for (var k = 0; k < cases.Length; k++)
            Check(requests[k].Contains(",\"max_affected\":" + cases[k].Bound + "}}}", StringComparison.Ordinal),
                "the request line holds the raw max_affected " + cases[k].Bound + " verbatim (not re-serialised) | " + Short(requests[k]));
        static bool IsUsageResult(JsonObject? response, int id) => response is not null && response.Count == 3
            && response["jsonrpc"]?.GetValue<string>() == "2.0" && response["id"]?.GetValue<int>() == id
            && response["result"] is JsonObject result && result.Count == 2
            && result["content"] is JsonArray content && content.Count == 1 && content[0] is JsonObject entry && entry.Count == 2
            && entry["type"]?.GetValue<string>() == "text" && entry["text"]?.GetValue<string>() == UsageText && result["isError"]?.GetValue<bool>() == true;

        // In-process lines for the very same requests (the P1-93 path); checked after the stdio pins, so a red run names
        // the stdio pin first.
        var inCases = requests.Select(handle).ToArray();
        var inValids = valids.Select(handle).ToArray();
        var validTexts = inValids.Select(v => v is null ? null : JsonNode.Parse(v)?["result"]?["content"]?[0]?["text"]?.GetValue<string>()).ToArray();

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
        Check(init is not null && init["id"]?.GetValue<int>() == 9701 && init["result"]?["protocolVersion"]?.GetValue<string>() == "2024-11-05" && !init.ContainsKey("error"),
            "initialize: one result line echoing id 9701 | " + Short(lines[0]));
        for (var k = 0; k < cases.Length; k++)
        {
            var caseId = 9710 + 2 * k;
            var reply = lines[1 + 2 * k];
            if (cases[k].ToolResult)
                Check(IsUsageResult(JsonNode.Parse(reply) as JsonObject, caseId),
                    cases[k].Label + " over stdio is exactly the tool result " + UsageText + " (isError true, id "
                    + caseId.ToString(CultureInfo.InvariantCulture) + "), not -32602 | " + Short(reply));
            else
                Check(reply == Refusal(caseId),
                    cases[k].Label + " over stdio is exactly the whole line " + Refusal(caseId) + " | " + Short(reply));
            Check(lines[2 + 2 * k] == inValids[k] && validTexts[k] == library,
                "the server stays alive after " + cases[k].Label + ": the next valid diff_edits with max_affected 5 (id "
                + (caseId + 1).ToString(CultureInfo.InvariantCulture) + ") answers the in-process line byte for byte (the library plan) | " + Short(lines[2 + 2 * k]));
        }
        for (var k = 0; k < cases.Length; k++)
            Check(inCases[k] == lines[1 + 2 * k],
                "the in-process McpServer.Handle line for the same request (" + cases[k].Label + ") equals the stdio line | " + Short(inCases[k]));
        var last = JsonNode.Parse(lines[^1]) as JsonObject;
        var listed = last?["result"]?["tools"] as JsonArray;
        Check(listed is not null && last?["id"]?.GetValue<int>() == 9730
            && listed.Count(t => t?["name"]?.GetValue<string>() == "diff_edits") == 1,
            "the server stays alive: tools/list (id 9730) answers and lists diff_edits once | " + Short(lines[^1]));
        Check(exitCode == 0 && rest.Length == 0 && stderrText.Length == 0,
            "stdin closed: the process exits by itself with code 0, nothing more on stdout, stderr exactly empty | exit "
            + (exitCode?.ToString(CultureInfo.InvariantCulture) ?? "<none>") + " rest [" + Short(rest) + "] stderr [" + Short(stderrText) + "] in "
            + clock.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture) + " ms");
    }
}
