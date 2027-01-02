using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bim.Core;

// P3-104: the P3-14 diff_intent plan and its typed refusals over the real Release Bim.Mcp.dll process (stdio), not in
// process only. Fixture: the P3-14 one (head = IntentCompiler.Compile of two rooms r0/r1 with a shared door and two
// windows; intent step 1 moves w0, deletes w1 and creates zz, a non-empty ExecutionPlan). One server process (no
// DOTNET_STARTUP_HOOKS, none of the StartupHook variables passed on, as the P1-95 launch) is driven one request line at a
// time, each response line read as raw bytes up to its '\n' before the next request is written:
//   1. initialize (id 10401): one JSON-RPC result line echoing the id.
//   2. notifications/initialized: no line.
//   3. the plan (id 10410): the stdio line is byte-equal to the in-process McpServer.Handle line of the same request,
//      isError false, the text is the library plan (IntentEdits.FromStored + IncrementalDiff.Diff with OrderOf placement)
//      and that plan holds at least one operation.
//   4. four typed refusals, each isError true and each whole stdio line byte-equal to the in-process line: a malformed
//      intent (diff_intent_intent_invalid), overlapping rooms (diff_intent_intent_refused), a project that is not JSON
//      (exactly {"status":"failed","code":"diff_intent_project_invalid"}) and a missing intent file (exactly
//      {"status":"failed","code":"input_not_found"}). After each probe (the plan included) the plan request again (next
//      id) answers the in-process line byte for byte (liveness by the next answer, not by sampling HasExited).
//   5. tools/list (id 10430) answers one result listing diff_intent once.
//   6. stdin closed: the process exits by itself with exit code 0, nothing more on stdout, stderr exactly empty.
// Registered in tests/mcp/Program.cs right before the P3-14 in-process diff_intent block, so a mutation of the tool is
// named by the stdio pins first. macOS CI runs only section 9 of tests/mcp, so there the test is compiled, not run (core
// and core-windows run it).
internal static class DiffIntentStdioTests
{
    const int LineMs = 60000;

    public static void Run(string work, string dotnet, string mcpDll, Func<string, string?> handle, Action<bool, string> check)
    {
        void Check(bool condition, string name) => check(condition, "P3-104 diff_intent stdio: " + name);
        static string Short(string? text) => text is null ? "<null>" : text.Length > 900 ? text[..900] + "..." : text;
        static JsonObject? Parse(string? line)
        {
            if (line is null) return null;
            try { return JsonNode.Parse(line) as JsonObject; }
            catch (JsonException) { return null; }
        }
        static string? TextOf(string? line)
        {
            try { return Parse(line)?["result"]?["content"]?[0]?["text"]?.GetValue<string>(); }
            catch (InvalidOperationException) { return null; }
        }
        static bool? IsErrorOf(string? line)
        {
            try { return Parse(line)?["result"]?["isError"]?.GetValue<bool>(); }
            catch (InvalidOperationException) { return null; }
        }

        Check(File.Exists(mcpDll), "fixture: the Release Bim.Mcp.dll exists (" + mcpDll + ")");

        // ---- fixture (the P3-14 one) ----
        var fixtures = Path.Combine(work, "p3-104-diff-intent-stdio");
        if (Directory.Exists(fixtures)) Directory.Delete(fixtures, true);
        Directory.CreateDirectory(fixtures);
        var source = new Provenance("mcp diff_intent stdio fixture", "specified");
        static IntentRoom Room(string key, double x, double y, double width, double depth) => new(key, "Room " + key, "l0", "a", x, y, width, depth);
        static IntentOpening Window(string key, IntentHost host, double offset, double width = 1.2) => new(key, IntentOpeningKind.Window, host, offset, width, 1.2, 0.9);
        static IntentOpening Door(string key, IntentHost host, double offset) => new(key, IntentOpeningKind.Door, host, offset, 0.9, 2.1, 0);
        var baseIntent = new LayoutIntent(LayoutIntent.CurrentVersion, source, [new IntentLevel("l0", "Ground", 0)], [new IntentWallType("a", "A", 0.2, 2.8)],
            [Room("r0", 0, 0, 4, 3), Room("r1", 4, 0, 3, 3)],
            [Door("d0", new IntentSharedWall("r0", "r1"), 0.8), Window("w0", new IntentRoomSide("r0", IntentSide.South), 1.0), Window("w1", new IntentRoomSide("r1", IntentSide.North), 0.8, 1.0)]);
        var step1 = baseIntent with { Openings = [Door("d0", new IntentSharedWall("r0", "r1"), 0.8), Window("w0", new IntentRoomSide("r0", IntentSide.South), 1.5), Window("zz", new IntentRoomSide("r0", IntentSide.West), 0.8)] };
        var overlap = baseIntent with { Rooms = [Room("r0", 0, 0, 4, 3), Room("r1", 3, 0, 3, 3)], Openings = [] };
        var head = IntentCompiler.Compile(Guid.Parse("00000000-0000-0000-0000-0000000104c3"), 0, baseIntent);
        string Write(string name, string content)
        {
            var path = Path.Combine(fixtures, name);
            File.WriteAllText(path, content, new UTF8Encoding(false));
            return path;
        }
        var headPath = Write("head.project.json", JsonSerializer.Serialize(head));
        var intentPath = Write("step1.intent.json", IntentJson.Serialize(step1));
        var malformedIntent = Write("bad.intent.json", "{");
        var overlapIntent = Write("overlap.intent.json", IntentJson.Serialize(overlap));
        var badProject = Write("bad.project.json", "{");
        var absentIntent = Path.Combine(fixtures, "absent.intent.json");
        var set = IntentEdits.FromStored(head, step1);
        var plan = IncrementalDiff.Diff(head, set.Edits, createOrder: IncrementalDiff.OrderOf(set.After)).Plan;
        var library = JsonSerializer.Serialize(plan);
        Check(plan.Operations.Length > 0, "fixture: the library plan of step 1 over the head is non-empty (" + plan.Operations.Length.ToString(CultureInfo.InvariantCulture) + " operations)");

        string Call(int id, string projectPath, string intentFile) => "{\"jsonrpc\":\"2.0\",\"id\":" + id.ToString(CultureInfo.InvariantCulture)
            + ",\"method\":\"tools/call\",\"params\":{\"name\":\"diff_intent\",\"arguments\":{\"project_path\":" + JsonSerializer.Serialize(projectPath)
            + ",\"intent_path\":" + JsonSerializer.Serialize(intentFile) + "}}}";
        const string ProjectInvalid = "{\"status\":\"failed\",\"code\":\"diff_intent_project_invalid\"}";
        const string NotFound = "{\"status\":\"failed\",\"code\":\"input_not_found\"}";
        // (label, probe request, refused, a check of the probe text)
        var probes = new (string Label, string Probe, bool Refused, Func<string?, bool> Text, string Want)[]
        {
            ("the step 1 plan", Call(10410, headPath, intentPath), false, t => t == library, "the library plan"),
            ("a malformed intent", Call(10412, headPath, malformedIntent), true,
                t => t is not null && t.StartsWith("{\"status\":\"failed\",\"code\":\"diff_intent_intent_invalid\"", StringComparison.Ordinal), "diff_intent_intent_invalid"),
            ("overlapping rooms", Call(10414, headPath, overlapIntent), true,
                t => t is not null && t.StartsWith("{\"status\":\"failed\",\"code\":\"diff_intent_intent_refused\",\"refusals\":[", StringComparison.Ordinal), "diff_intent_intent_refused with refusals"),
            ("a project that is not JSON", Call(10416, badProject, intentPath), true, t => t == ProjectInvalid, ProjectInvalid),
            ("a missing intent", Call(10418, headPath, absentIntent), true, t => t == NotFound, NotFound),
        };
        string Valid(int k) => Call(10411 + 2 * k, headPath, intentPath);

        const string Initialize = "{\"jsonrpc\":\"2.0\",\"id\":10401,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2024-11-05\",\"capabilities\":{},\"clientInfo\":{\"name\":\"p3-104\",\"version\":\"0\"}}}";
        const string Initialized = "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}";
        const string ToolsList = "{\"jsonrpc\":\"2.0\",\"id\":10430,\"method\":\"tools/list\"}";

        // In-process lines (the P3-14 path); compared after the explicit stdio pins, so a red run names those first.
        var inProbes = probes.Select(p => handle(p.Probe)).ToArray();
        var inValids = probes.Select((_, k) => handle(Valid(k))).ToArray();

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
            for (var k = 0; k < probes.Length; k++) { script.Add((probes[k].Probe, true)); script.Add((Valid(k), true)); }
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

        var init = Parse(lines[0]);
        Check(init is not null && init["id"]?.GetValue<int>() == 10401 && init["result"]?["protocolVersion"]?.GetValue<string>() == "2024-11-05" && !init.ContainsKey("error"),
            "initialize: one result line echoing id 10401 | " + Short(lines[0]));
        for (var k = 0; k < probes.Length; k++)
        {
            var (label, _, refused, text, want) = probes[k];
            var line = lines[1 + 2 * k];
            var probeId = 10410 + 2 * k;
            Check(Parse(line)?["id"]?.GetValue<int>() == probeId && IsErrorOf(line) == refused,
                label + " over stdio (id " + probeId.ToString(CultureInfo.InvariantCulture) + ") answers isError " + (refused ? "true" : "false") + " | " + Short(line));
            Check(text(TextOf(line)), label + " over stdio: the text is " + want + " | " + Short(line));
            Check(line == inProbes[k], label + " over stdio is byte-equal to the in-process McpServer.Handle line of the same request | got " + Short(line) + " | want " + Short(inProbes[k]));
            Check(lines[2 + 2 * k] == inValids[k] && IsErrorOf(lines[2 + 2 * k]) == false && TextOf(lines[2 + 2 * k]) == library,
                "the server stays alive after " + label + ": the next plan request (id " + (probeId + 1).ToString(CultureInfo.InvariantCulture)
                + ") answers the in-process line byte for byte (the library plan) | " + Short(lines[2 + 2 * k]));
        }
        var last = Parse(lines[^1]);
        var listed = last?["result"]?["tools"] as JsonArray;
        Check(listed is not null && last?["id"]?.GetValue<int>() == 10430
            && listed.Count(t => t?["name"]?.GetValue<string>() == "diff_intent") == 1,
            "the server stays alive: tools/list (id 10430) answers and lists diff_intent once | " + Short(lines[^1]));
        Check(exitCode == 0 && rest.Length == 0 && stderrText.Length == 0,
            "stdin closed: the process exits by itself with code 0, nothing more on stdout, stderr exactly empty | exit "
            + (exitCode?.ToString(CultureInfo.InvariantCulture) ?? "<none>") + " rest [" + Short(rest) + "] stderr [" + Short(stderrText) + "] in "
            + clock.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture) + " ms");
        Check(!File.Exists(absentIntent), "diff_intent over stdio creates no missing input");
    }
}
