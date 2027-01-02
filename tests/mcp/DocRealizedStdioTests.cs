using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bim.Core;

// P4-90: the P4-21 doc_realized map and its typed refusals over the real Release Bim.Mcp.dll process (stdio), as whole
// response lines (the P4-21 section 6 stdio check reads only the success text of one call). Same launch and raw-line reading
// as P4-89 (tests/mcp/DocUpdateStdioDependentsTests.cs): one server process (no DOTNET_STARTUP_HOOKS, none of the
// StartupHook variables passed on), one request line at a time, each response line read as raw bytes up to its '\n' before
// the next request is written:
//   1. initialize (id 9001): one JSON-RPC result line echoing the id.
//   2. notifications/initialized: no line.
//   3. tools/call doc_realized on the P4-21 fixture (one room with a door; every doc item and element assigned to its own
//      succeeded catalogue step; document = the record's revit-unique-id) (id 9010): isError false and the text's UTF-8 bytes
//      are UTF-8(DocRealized.Canonical(DocRealized.FromRecord(...))) and the file the real Release CLI `doc-realized` writes.
//   4. refusals, each exactly the whole line {"jsonrpc":"2.0","id":<id>,"result":{"content":[{"type":"text","text":
//      "{\"status\":\"failed\",\"code\":\"<code>\",\"detail\":\"<detail>\"}"}],"isError":true}}, each followed by the map
//      call again (liveness: the same map line with its own id):
//        id 9011 an assignment to an unknown step     realized_step_unknown        detail the source;
//        id 9013 an assignment to a failed step       realized_step_not_succeeded  detail the source;
//        id 9015 another document UniqueId            realized_document_mismatch   detail document_unique_id;
//        id 9017 a missing record file                input_not_found              detail record.
//   5. tools/list (id 9020) answers one result listing doc_realized once.
//   6. stdin closed: exit code 0, nothing more on stdout, stderr exactly empty.
// Every stdio line is byte-equal to the in-process McpServer.Handle line for the same request (checked after the stdio pins).
// Registered in tests/mcp/Program.cs right before the P4-21 in-process DocRealizedToolTests (the runner stops at the first
// failed check). macOS CI runs only section 9 of tests/mcp, so there it is compiled only.
internal static class DocRealizedStdioTests
{
    const int LineMs = 60000;
    const string RecordDocument = "0a1b2c3d-4e5f-6071-8293-a4b5c6d7e8f9-0000abcd";
    const string OtherDocument = "11111111-2222-3333-4444-555555555555-00000001";
    static readonly Provenance provenance = new("mcp-doc-realized-stdio-tests", "unit");
    sealed record S(string Key, bool Passed, bool Blocked, string? Status, string[] Created);

    static Guid Id(string name) => new(SHA256.HashData(Encoding.UTF8.GetBytes("mcp-doc-realized-stdio:" + name)).Take(16).ToArray());
    static string N(int value) => value.ToString(CultureInfo.InvariantCulture);

    static string Uid(string source)
    {
        var hex = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source))).ToLowerInvariant();
        return hex[..8] + "-" + hex[8..12] + "-" + hex[12..16] + "-" + hex[16..20] + "-" + hex[20..32] + "-" + hex[32..40];
    }

    // A run record as the owner session writes it (the P4-21 shape).
    static string Record(IEnumerable<S> steps)
    {
        var list = steps.ToArray();
        var rows = list.Select((step, i) => new Dictionary<string, object?>
        {
            ["index"] = i + 1,
            ["group"] = "documentacion",
            ["key"] = step.Key,
            ["command"] = "doc.create",
            ["request"] = new { command = "doc.create", args = new { dry_run = false } },
            ["response"] = step.Status is null ? null : new Dictionary<string, object?>
            {
                ["status"] = step.Status, ["code"] = step.Status == "succeeded" ? "ok" : "refused",
                ["created"] = step.Created, ["modified"] = Array.Empty<string>(), ["deleted"] = Array.Empty<string>(),
            },
            ["raw_response"] = null,
            ["passed"] = step.Passed,
            ["blocked"] = step.Blocked,
            ["reason"] = step.Passed ? null : "fallo",
        }).ToArray();
        return JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["schema_version"] = 1, ["run"] = 1, ["document_unique_id"] = RecordDocument, ["document_path"] = "C:/x/BIM-Agentic-Test.rvt",
            ["all_passed"] = list.All(step => step.Passed), ["steps"] = rows,
        });
    }

    static string MapJson(IEnumerable<KeyValuePair<string, string>> map) =>
        "{" + string.Join(",", map.Select(pair => JsonSerializer.Serialize(pair.Key) + ":" + JsonSerializer.Serialize(pair.Value))) + "}";

    public static void Run(string work, string dotnet, string mcpDll, Func<string, string?> handle, Action<bool, string> check)
    {
        void Check(bool condition, string name) => check(condition, "P4-90 doc_realized stdio: " + name);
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
        // The Release CLI next to the server: <root>/interfaces/mcp/bin/Release/net8.0 -> <root>/interfaces/cli/bin/Release/net8.0.
        var cliDll = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(mcpDll)!, "..", "..", "..", "..", "cli", "bin", "Release", "net8.0", "Bim.Cli.dll"));
        Check(File.Exists(cliDll), "fixture: the Release Bim.Cli.dll exists (" + cliDll + ")");

        // ---- fixture (the P4-21 one) ----
        var inputs = Path.Combine(work, "p4-90-doc-realized-stdio");
        Directory.CreateDirectory(inputs);
        string Input(string name, string content)
        {
            var path = Path.Combine(inputs, name);
            File.WriteAllText(path, content, new UTF8Encoding(false));
            return path;
        }
        var projectId = Id("project"); var roomId = Id("room0"); var doorId = Id("door0");
        var elements = new List<Element>(RoomCompiler.Compile(projectId, 0, new RoomIntent(roomId, 4, 3, 2.8, 0.2, 0, 0, "m", provenance)).Elements);
        elements.Add(new(doorId, "door", new[] { 1.1, 0.1, 1.9, 0.1, 0, 2.1 }, new[] { RoomCompiler.Id(roomId, "south"), RoomCompiler.Id(roomId, "level") }, provenance));
        var fixture = new Project(projectId, 0, elements.ToArray());
        var set = DocDefaults.From(fixture);
        var docKeys = set.Views.Select(i => i.Key).Concat(set.Tags.Select(i => i.Key)).Concat(set.Dimensions.Select(i => i.Key))
            .Concat(set.Schedules.Select(i => i.Key)).Concat(set.Sheets.Select(i => i.Key)).Concat(set.Placements.Select(i => i.Key)).ToArray();
        var sources = docKeys.Select(DocRegeneration.ItemSource).Concat(fixture.Elements.Select(e => DocRegeneration.ElementSource(e.Id))).ToArray();
        var steps = new List<S> { new("q-levels", true, false, "succeeded", Array.Empty<string>()) };
        var assigned = new List<KeyValuePair<string, string>>();
        for (var i = 0; i < sources.Length; i++)
        {
            var key = "doc-up-" + N(i);
            steps.Add(new(key, true, false, "succeeded", new[] { Uid("created:" + sources[i]), Uid("extra:" + sources[i]) }));
            assigned.Add(new(sources[i], key));
        }
        steps.Add(new("doc-up-failed", false, false, "failed", Array.Empty<string>()));
        var recordText = Record(steps);
        var assignmentsText = MapJson(assigned);
        var fixtureText = JsonSerializer.Serialize(fixture);
        var recordPath = Input("run.json", recordText);
        var fixturePath = Input("ir.json", fixtureText);
        var assignmentsPath = Input("assignments.json", assignmentsText);
        var unknownText = MapJson(new[] { new KeyValuePair<string, string>(sources[0], "no-such-step") });
        var failedText = MapJson(new[] { new KeyValuePair<string, string>(sources[0], "doc-up-failed") });
        var unknownPath = Input("assignments-unknown.json", unknownText);
        var failedPath = Input("assignments-failed.json", failedText);
        var missingRecord = Path.Combine(inputs, "absent-run.json");
        Check(sources.Length > 4 && sources.Any(s => s.StartsWith("doc:", StringComparison.Ordinal)) && sources.Any(s => s.StartsWith("element:", StringComparison.Ordinal))
            && !File.Exists(missingRecord), "fixture: doc items and elements to realize, and no record at " + missingRecord);
        var expectedMap = Utf8(DocRealized.Canonical(DocRealized.FromRecord(fixture, recordText, assignmentsText, RecordDocument)));
        static string LibraryText(Project f, string record, string assignments, string document)
        {
            try { DocRealized.Canonical(DocRealized.FromRecord(f, record, assignments, document)); return "succeeded"; }
            catch (DocRealizedException error) { return "{\"status\":\"failed\",\"code\":\"" + error.Code + "\",\"detail\":\"" + error.Detail + "\"}"; }
        }
        static string RefusalText(string code, string detail) => "{\"status\":\"failed\",\"code\":\"" + code + "\",\"detail\":\"" + detail + "\"}";
        static string RefusalLine(int id, string code, string detail) => "{\"jsonrpc\":\"2.0\",\"id\":" + N(id) + ",\"result\":{\"content\":[{\"type\":\"text\",\"text\":\""
            + RefusalText(code, detail).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"}],\"isError\":true}}";
        // The typed refusals pinned here (hard-coded codes and details), cross-checked against the library.
        var refusals = new (int Id, string Code, string Detail, string Label)[]
        {
            (9011, "realized_step_unknown", sources[0], "an assignment to an unknown step"),
            (9013, "realized_step_not_succeeded", sources[0], "an assignment to a failed step"),
            (9015, "realized_document_mismatch", "document_unique_id", "another document UniqueId"),
            (9017, "input_not_found", "record", "a missing record file"),
        };
        Check(LibraryText(fixture, recordText, unknownText, RecordDocument) == RefusalText(refusals[0].Code, refusals[0].Detail)
            && LibraryText(fixture, recordText, failedText, RecordDocument) == RefusalText(refusals[1].Code, refusals[1].Detail)
            && LibraryText(fixture, recordText, assignmentsText, OtherDocument) == RefusalText(refusals[2].Code, refusals[2].Detail),
            "fixture: the library refuses the unknown step, the failed step and the other document with the pinned codes and details");
        Check(!sources[0].Contains('"') && !sources[0].Contains('\\'), "fixture: the pinned source needs no JSON escape | " + sources[0]);

        // The real CLI for the success inputs: the file it writes.
        byte[]? cliFile = null;
        {
            var output = Path.Combine(work, "p4-90-doc-realized-stdio-realized.json");
            if (File.Exists(output)) File.Delete(output);
            var start = new ProcessStartInfo(dotnet) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = new UTF8Encoding(false) };
            start.ArgumentList.Add(cliDll);
            foreach (var argument in new[] { "doc-realized", "--record", recordPath, "--fixture", fixturePath, "--assignments", assignmentsPath, "--document", RecordDocument, "--output", output })
                start.ArgumentList.Add(argument);
            using var cli = Process.Start(start) ?? throw new InvalidOperationException("CLI process did not start: " + dotnet);
            var cliOut = cli.StandardOutput.ReadToEndAsync();
            var cliErr = cli.StandardError.ReadToEndAsync();
            if (!cli.WaitForExit(180000)) { cli.Kill(true); throw new InvalidOperationException("CLI timed out: doc-realized"); }
            cli.WaitForExit();
            _ = cliOut.Result; _ = cliErr.Result;
            if (cli.ExitCode == 0 && File.Exists(output)) cliFile = File.ReadAllBytes(output);
            Check(cliFile is not null && cliFile.AsSpan().SequenceEqual(expectedMap), "fixture: the Release CLI doc-realized writes the library map | exit " + N(cli.ExitCode));
        }

        string Call(int id, string record, string assignments, string document) => "{\"jsonrpc\":\"2.0\",\"id\":" + N(id)
            + ",\"method\":\"tools/call\",\"params\":{\"name\":\"doc_realized\",\"arguments\":{\"record\":" + JsonSerializer.Serialize(record)
            + ",\"fixture\":" + JsonSerializer.Serialize(fixturePath) + ",\"assignments\":" + JsonSerializer.Serialize(assignments)
            + ",\"document\":" + JsonSerializer.Serialize(document) + "}}}";
        const string Initialize = "{\"jsonrpc\":\"2.0\",\"id\":9001,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2024-11-05\",\"capabilities\":{},\"clientInfo\":{\"name\":\"p4-90\",\"version\":\"0\"}}}";
        const string Initialized = "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}";
        const string ToolsList = "{\"jsonrpc\":\"2.0\",\"id\":9020,\"method\":\"tools/list\"}";
        // Map, then each refusal followed by the map again (ids 9010..9018).
        var requests = new[]
        {
            Call(9010, recordPath, assignmentsPath, RecordDocument),
            Call(9011, recordPath, unknownPath, RecordDocument), Call(9012, recordPath, assignmentsPath, RecordDocument),
            Call(9013, recordPath, failedPath, RecordDocument), Call(9014, recordPath, assignmentsPath, RecordDocument),
            Call(9015, recordPath, assignmentsPath, OtherDocument), Call(9016, recordPath, assignmentsPath, RecordDocument),
            Call(9017, missingRecord, assignmentsPath, RecordDocument), Call(9018, recordPath, assignmentsPath, RecordDocument),
        };
        var labels = new[] { "the map", refusals[0].Label, "the map after it", refusals[1].Label, "the map after it", refusals[2].Label, "the map after it",
            refusals[3].Label, "the map after it" };

        // In-process lines for the very same requests; compared after the stdio pins.
        var inProcess = requests.Select(handle).ToArray();

        // ---- the real process ----
        var start2 = new ProcessStartInfo(dotnet)
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
            StandardInputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false),
        };
        start2.ArgumentList.Add(mcpDll);
        start2.Environment.Remove("DOTNET_STARTUP_HOOKS");
        foreach (var name in StartupHook.Variables) start2.Environment.Remove(name);
        var clock = Stopwatch.StartNew();
        using var process = Process.Start(start2) ?? throw new InvalidOperationException("MCP process did not start: " + dotnet);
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
        Check(init is not null && init["id"]?.GetValue<int>() == 9001 && init["result"]?["protocolVersion"]?.GetValue<string>() == "2024-11-05" && !init.ContainsKey("error"),
            "initialize: one result line echoing id 9001 | " + Short(lines[0]));
        var mapText = TextOf(lines[1]);
        Check(IsErrorOf(lines[1]) == false && mapText is not null && Utf8(mapText).AsSpan().SequenceEqual(expectedMap),
            "the map over stdio (id 9010): isError false, the text's UTF-8 bytes are DocRealized.Canonical(FromRecord) | " + Short(lines[1]));
        Check(mapText is not null && cliFile is not null && Utf8(mapText).AsSpan().SequenceEqual(cliFile),
            "the map over stdio (id 9010): the text's UTF-8 bytes are the file the Release CLI doc-realized writes");
        for (var r = 0; r < refusals.Length; r++)
        {
            var (id, code, detail, label) = refusals[r];
            var want = RefusalLine(id, code, detail);
            Check(lines[2 + 2 * r] == want, label + " over stdio is exactly the whole line " + want + " | " + Short(lines[2 + 2 * r]));
            var again = lines[3 + 2 * r];
            var againText = TextOf(again);
            var againId = (JsonNode.Parse(again) as JsonObject)?["id"]?.GetValue<int>();
            Check(againId == id + 1 && IsErrorOf(again) == false && againText is not null && Utf8(againText).AsSpan().SequenceEqual(expectedMap),
                "the server stays alive after " + label + ": the map call (id " + N(id + 1) + ") answers the map | " + Short(again));
        }
        var mapLine = "{\"jsonrpc\":\"2.0\",\"id\":9010,";
        Check(lines[1].StartsWith(mapLine, StringComparison.Ordinal) && lines[1][mapLine.Length..] == lines[3][(mapLine.Length)..],
            "the map line after a refusal differs from the first map line only in its id");
        for (var k = 0; k < requests.Length; k++)
            Check(inProcess[k] == lines[1 + k], "the in-process McpServer.Handle line for " + labels[k] + " equals the stdio line byte for byte | " + Short(inProcess[k]));
        var last = JsonNode.Parse(lines[^1]) as JsonObject;
        var listed = last?["result"]?["tools"] as JsonArray;
        Check(listed is not null && last?["id"]?.GetValue<int>() == 9020 && listed.Count(t => t?["name"]?.GetValue<string>() == "doc_realized") == 1,
            "the server stays alive: tools/list (id 9020) answers and lists doc_realized once | " + Short(lines[^1]));
        Check(exitCode == 0 && rest.Length == 0 && stderrText.Length == 0,
            "stdin closed: the process exits by itself with code 0, nothing more on stdout, stderr exactly empty | exit "
            + (exitCode?.ToString(CultureInfo.InvariantCulture) ?? "<none>") + " rest [" + Short(rest) + "] stderr [" + Short(stderrText) + "] in "
            + N((int)clock.ElapsedMilliseconds) + " ms");
    }
}
