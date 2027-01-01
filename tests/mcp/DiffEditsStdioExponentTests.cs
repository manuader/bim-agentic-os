using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bim.Core;

// P1-95: the P1-94 exponent-form max_affected pins, over the real Release Bim.Mcp.dll process (stdio), not in process only.
// One server process (no DOTNET_STARTUP_HOOKS, none of the StartupHook variables passed on, as section 9's launch helper)
// is driven one request line at a time, each response line read as raw bytes up to its '\n' before the next request is
// written:
//   1. initialize (id 9501): one JSON-RPC result line echoing the id.
//   2. notifications/initialized: no line.
//   3. tools/call diff_edits with max_affected written as the raw JSON number 5e0 (id 9502), then 1e1 (id 9503): the
//      request bytes hold "max_affected":5e0 / 1e1 verbatim (not re-serialised); each response line is exactly
//      {"jsonrpc":"2.0","id":<id>,"error":{"code":-32602,"message":"invalid_params: diff_edits_usage: usage: diff-edits
//      --project project.json --edits edits.json [--max-affected n]"}} (the P1-94 in-process expected text), equal to the
//      in-process McpServer.Handle line for the same request, and the process has not exited.
//   4. The server stays alive: a valid diff_edits with max_affected 5 (id 9504) answers the success plan line, equal to the
//      in-process line (text = the library plan of the P1-94 fixture: wall A with three plans, wall D with one, dirty
//      closure 4); tools/list (id 9505) answers one result listing diff_edits once.
//   5. stdin closed: the process exits by itself with exit code 0, nothing more on stdout, stderr exactly empty (the
//      section 9 convention for a case with no forced diagnostic).
// Registered in tests/mcp/Program.cs right before the P1-92 DiffEditsToolTests block: the runner stops at the first failed
// check, and the P1-94 in-process pins would otherwise name a mutation first. macOS CI runs only section 9 of tests/mcp,
// so there the test is compiled, not run (core and core-windows run it).
internal static class DiffEditsStdioExponentTests
{
    const string Usage = "invalid_params: diff_edits_usage: usage: diff-edits --project project.json --edits edits.json [--max-affected n]";
    const int LineMs = 60000;

    public static void Run(string work, string dotnet, string mcpDll, Func<string, string?> handle, Action<bool, string> check)
    {
        void Check(bool condition, string name) => check(condition, "P1-95 diff_edits stdio exponent: " + name);
        static string Short(string? text) => text is null ? "<null>" : text.Length > 600 ? text[..600] + "..." : text;
        static string Refusal(int id) => "{\"jsonrpc\":\"2.0\",\"id\":" + id.ToString(CultureInfo.InvariantCulture)
            + ",\"error\":{\"code\":-32602,\"message\":\"" + Usage + "\"}}";

        Check(File.Exists(mcpDll), "fixture: the Release Bim.Mcp.dll exists (" + mcpDll + ")");

        // ---- fixture (the P1-94 one) ----
        var fixtures = Path.Combine(work, "p1-95-diff-edits-stdio");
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

        string Call(int id, string bound) => "{\"jsonrpc\":\"2.0\",\"id\":" + id.ToString(CultureInfo.InvariantCulture)
            + ",\"method\":\"tools/call\",\"params\":{\"name\":\"diff_edits\",\"arguments\":{\"project_path\":" + JsonSerializer.Serialize(projectPath)
            + ",\"edits_path\":" + JsonSerializer.Serialize(editsPath) + ",\"max_affected\":" + bound + "}}}";
        const string Initialize = "{\"jsonrpc\":\"2.0\",\"id\":9501,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2024-11-05\",\"capabilities\":{},\"clientInfo\":{\"name\":\"p1-95\",\"version\":\"0\"}}}";
        const string Initialized = "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}";
        const string ToolsList = "{\"jsonrpc\":\"2.0\",\"id\":9505,\"method\":\"tools/list\"}";
        var e0 = Call(9502, "5e0");
        var e1 = Call(9503, "1e1");
        var valid = Call(9504, "5");
        Check(e0.Contains(",\"max_affected\":5e0}}}", StringComparison.Ordinal) && e1.Contains(",\"max_affected\":1e1}}}", StringComparison.Ordinal),
            "the request lines hold the raw JSON numbers 5e0 and 1e1 verbatim (not re-serialised) | " + Short(e0));

        // In-process expectations for the very same request lines (the P1-94 path).
        var inE0 = handle(e0);
        var inE1 = handle(e1);
        var inValid = handle(valid);
        Check(inE0 == Refusal(9502) && inE1 == Refusal(9503), "in process: max_affected 5e0 and 1e1 are exactly the P1-94 -32602 lines | " + Short(inE0) + " / " + Short(inE1));
        var validText = inValid is null ? null : JsonNode.Parse(inValid)?["result"]?["content"]?[0]?["text"]?.GetValue<string>();
        Check(validText == library, "in process: max_affected 5 answers the library plan | " + Short(inValid));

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
        var exited = new List<bool>();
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
            foreach (var (request, answers) in new (string, bool)[] { (Initialize, true), (Initialized, false), (e0, true), (e1, true), (valid, true), (ToolsList, true) })
            {
                Send(request);
                if (!answers) continue;
                var line = Receive();
                if (line is null) { problem = "no response line within " + LineMs.ToString(CultureInfo.InvariantCulture) + " ms to " + Short(request); break; }
                lines.Add(line);
                exited.Add(process.HasExited);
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
        Check(problem.Length == 0 && lines.Count == 5, "the real process answered five lines, one per request (the notification none) | " + seen);
        if (lines.Count != 5) return;

        var init = JsonNode.Parse(lines[0]) as JsonObject;
        Check(init is not null && init["id"]?.GetValue<int>() == 9501 && init["result"]?["protocolVersion"]?.GetValue<string>() == "2024-11-05" && !init.ContainsKey("error"),
            "initialize: one result line echoing id 9501 | " + Short(lines[0]));
        Check(lines[1] == Refusal(9502) && lines[1] == inE0 && !exited[1],
            "max_affected 5e0 over stdio is exactly the whole line " + Refusal(9502) + " (the in-process P1-94 text); the server is still running | " + Short(lines[1]));
        Check(lines[2] == Refusal(9503) && lines[2] == inE1 && !exited[2],
            "max_affected 1e1 over stdio is exactly the whole line " + Refusal(9503) + " (the in-process P1-94 text); the server is still running | " + Short(lines[2]));
        Check(lines[3] == inValid && validText == library && !exited[3],
            "the server stays alive: a following valid diff_edits with max_affected 5 answers the in-process line byte for byte (the library plan) | " + Short(lines[3]));
        var listed = (JsonNode.Parse(lines[4]) as JsonObject)?["result"]?["tools"] as JsonArray;
        Check(listed is not null && (JsonNode.Parse(lines[4]) as JsonObject)?["id"]?.GetValue<int>() == 9505
            && listed.Count(t => t?["name"]?.GetValue<string>() == "diff_edits") == 1,
            "the server stays alive: tools/list (id 9505) answers and lists diff_edits once | " + Short(lines[4]));
        Check(exitCode == 0 && rest.Length == 0 && stderrText.Length == 0,
            "stdin closed: the process exits by itself with code 0, nothing more on stdout, stderr exactly empty | exit "
            + (exitCode?.ToString(CultureInfo.InvariantCulture) ?? "<none>") + " rest [" + Short(rest) + "] stderr [" + Short(stderrText) + "] in "
            + clock.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture) + " ms");
    }
}
