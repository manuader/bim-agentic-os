using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Bim.Core;
using Bim.Generative;

// P7-96 `analyze-circulation brief.json plan.json output.json`: the read-only CLI face of the circulation analysis
// (core/Bim.Generative/CirculationAnalyzer.cs, CirculationSerializer.cs). Oracles, all against real Release CLI processes:
//   1. The example brief (examples/brief/apartment-2br.json) is planned by the real plan-layouts verb; analyze-circulation
//      on that alternatives file writes exactly CirculationSerializer.Serialize(CirculationAnalyzer.Analyze(brief, plan))
//      of the rank-1 plan computed in process (UTF-8, no BOM), byte-identical over two runs; a bare canonical space plan
//      (SpacePlanSerializer) of the same plan gives the same bytes. stdout is one succeeded line with the output path,
//      the model's status and counts, the byte count and the SHA-256 of the written bytes.
//   2. Refusals, exit 1, one {"status":"failed","code":...} line, no output file: usage, output path (existing output
//      left byte-identical, unsupported extension, missing directory), input (missing brief), malformed brief, malformed
//      plan (not JSON, wrong root, unknown or missing member, wrong version), an alternatives set without a ranked plan,
//      a plan of another brief or with a room the brief does not have, and the analyzer's own refusal (an infeasible or
//      overlapping plan: analyze_circulation_refused with the analyzer's refusal codes, in model order).
//   3. Static: Program.cs dispatches the verb directly after plan-layouts; the command reads through BoundedInput and
//      writes with GltfExporter.WriteNew after GltfExportCommand.OutputProblem.
internal static class AnalyzeCirculationTests
{
    public static void Run(string root, string work, string dotnet, string cliDll, Action<bool, string, string> check)
    {
        var scratch = Path.Combine(work, "analyze-circulation");
        Directory.CreateDirectory(scratch);
        void Check(bool condition, string name, string detail = "") => check(condition, "analyze-circulation: " + name, detail);
        try { Checks(root, scratch, dotnet, cliDll, Check); }
        catch (Exception error) { Check(false, "oracle threw", error.GetType().Name + ": " + error.Message); }
    }

    static byte[] Utf8(string text) => new UTF8Encoding(false).GetBytes(text);
    static string Hex(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    static void Checks(string root, string scratch, string dotnet, string cliDll, Action<bool, string, string> report)
    {
        void Check(bool condition, string name, string detail = "") => report(condition, name, detail);
        (int Exit, string Out, string Err) Cli(params string[] arguments)
        {
            var start = new ProcessStartInfo(dotnet) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = new UTF8Encoding(false) };
            start.ArgumentList.Add(cliDll);
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("CLI process did not start: " + dotnet);
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(180000)) { process.Kill(true); return (-1, "<timed out>", ""); }
            process.WaitForExit();
            var text = stdout.Result;
            if (text.EndsWith('\n')) text = text[..^1];
            if (text.EndsWith('\r')) text = text[..^1];
            return (process.ExitCode, text, stderr.Result.ReplaceLineEndings(" ").Trim());
        }
        static string D((int Exit, string Out, string Err) r) => "exit " + r.Exit.ToString(CultureInfo.InvariantCulture) + " " + (r.Out.Length > 600 ? r.Out[..600] + "..." : r.Out) + (r.Err.Length > 0 ? " stderr " + r.Err : "");
        var counter = 0;
        string Input(string name, string content)
        {
            var path = Path.Combine(scratch, (++counter).ToString(CultureInfo.InvariantCulture) + "-" + name);
            File.WriteAllText(path, content, new UTF8Encoding(false));
            return path;
        }
        string Output(string name = "out.json") => Path.Combine(scratch, (++counter).ToString(CultureInfo.InvariantCulture) + "-" + name);
        static JsonElement? Parse(string text)
        {
            try { using var document = JsonDocument.Parse(text); return document.RootElement.Clone(); }
            catch (JsonException) { return null; }
        }
        static string? Str(JsonElement? element, string name) =>
            element is { ValueKind: JsonValueKind.Object } e && e.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        static long? Int(JsonElement? element, string name) =>
            element is { ValueKind: JsonValueKind.Object } e && e.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) ? number : null;
        byte[] Written(string path) => File.Exists(path) ? File.ReadAllBytes(path) : [];
        JsonElement? Fail(string label, string code, params string[] arguments)
        {
            var output = arguments.Length >= 4 ? arguments[3] : Path.Combine(scratch, "never.json");
            var existed = File.Exists(output);
            var result = Cli(arguments);
            var envelope = Parse(result.Out);
            Check(result.Exit == 1 && Str(envelope, "status") == "failed" && Str(envelope, "code") == code && (existed || (!File.Exists(output) && !Directory.Exists(output)))
                && !result.Out.Contains('\n'),
                label + " -> " + code + ", exit 1, one line, no output file", D(result));
            return envelope;
        }

        // ---- 1. success: plan-layouts output analysed, equal to the in-process analyzer ----
        var briefText = File.ReadAllText(Path.Combine(root, "examples", "brief", "apartment-2br.json"));
        var brief = BriefParser.Parse(briefText);
        var briefPath = Input("apartment-2br.json", briefText);
        var setPath = Output("alternatives.json");
        var planned = Cli("plan-layouts", briefPath, setPath);
        var set = AlternativeGenerator.Generate(brief, new AlternativeOptions(4, 0));
        Check(planned.Exit == 0 && Written(setPath).SequenceEqual(Utf8(AlternativeSetSerializer.Serialize(set))) && set.Ranked.Count >= 1,
            "fixture: the real plan-layouts run writes the in-process alternatives set with at least one ranked plan", D(planned));
        var plan = set.Alternatives[0].Plan;
        Check(set.Alternatives[0].Status == AlternativeStatus.Ranked && set.Alternatives[0].Rank == 1, "fixture: the first alternative is rank 1");
        var model = CirculationAnalyzer.Analyze(brief, plan);
        var expected = Utf8(CirculationSerializer.Serialize(model));
        Check(model.Status != CirculationStatus.Refused, "fixture: the analyzer does not refuse the rank-1 plan", model.Status.ToString());

        var out1 = Output();
        var run1 = Cli("analyze-circulation", briefPath, setPath, out1);
        var written1 = Written(out1);
        Check(run1.Exit == 0 && written1.SequenceEqual(expected), "the written file equals CirculationSerializer of CirculationAnalyzer.Analyze of the rank-1 plan, byte for byte",
            D(run1) + " written " + written1.Length + " expected " + expected.Length);
        Check(written1.Length > 3 && !(written1[0] == 0xEF && written1[1] == 0xBB && written1[2] == 0xBF), "the output has no byte order mark");
        var success = Parse(run1.Out);
        var statusName = model.Status == CirculationStatus.Valid ? "valid" : "invalid";
        Check(Str(success, "status") == "succeeded" && Str(success, "kind") == "analyze-circulation" && Str(success, "output") == out1
            && Str(success, "source") == "alternatives" && Str(success, "circulation_status") == statusName
            && Int(success, "doors") == model.Doors.Count && Int(success, "routes") == model.Routes.Count
            && Int(success, "reachable") == model.Routes.Count(route => route.Reachable) && Int(success, "violations") == model.Violations.Count
            && Int(success, "bytes") == expected.LongLength && Str(success, "sha256") == Hex(expected)
            && success is { } s && s.TryGetProperty("persisted", out var persisted) && persisted.ValueKind == JsonValueKind.False,
            "stdout is one succeeded line with output, source, model status, door/route/reachable/violation counts, bytes and SHA-256", D(run1));
        var out2 = Output();
        var run2 = Cli("analyze-circulation", briefPath, setPath, out2);
        Check(run2.Exit == 0 && Written(out2).SequenceEqual(written1) && run2.Out == run1.Out.Replace(JsonSerializer.Serialize(out1)[1..^1], JsonSerializer.Serialize(out2)[1..^1], StringComparison.Ordinal),
            "a second run writes byte-identical output and the same stdout (but the JSON-escaped path)", D(run2));

        var barePath = Input("plan.json", SpacePlanSerializer.Serialize(plan));
        var out3 = Output();
        var run3 = Cli("analyze-circulation", briefPath, barePath, out3);
        Check(run3.Exit == 0 && Written(out3).SequenceEqual(expected) && Str(Parse(run3.Out), "source") == "plan",
            "a bare canonical space plan of the same plan writes the same bytes (source plan)", D(run3));

        // ---- 2. refusals ----
        Fail("no arguments", "analyze_circulation_usage", "analyze-circulation");
        Fail("two arguments", "analyze_circulation_usage", "analyze-circulation", briefPath, setPath);
        var extraOut = Output();
        var extra = Fail("an extra argument (P7-99: an unknown option)", "analyze_circulation_option_unknown", "analyze-circulation", briefPath, setPath, extraOut, "--seed");
        Check(!File.Exists(extraOut) && Str(extra, "detail") == "--seed", "an extra argument writes nothing and names the option", extra?.ToString() ?? "");
        Fail("an option in place of the output", "analyze_circulation_usage", "analyze-circulation", briefPath, setPath, "--x");

        var existing = Output();
        File.WriteAllText(existing, "keep", new UTF8Encoding(false));
        Fail("an existing output", "output_exists", "analyze-circulation", briefPath, setPath, existing);
        Check(File.ReadAllText(existing) == "keep", "an existing output keeps its bytes");
        Fail("a .txt output", "output_extension_unsupported", "analyze-circulation", briefPath, setPath, Output("out.txt"));
        Fail("a missing output directory", "output_directory_not_found", "analyze-circulation", briefPath, setPath, Path.Combine(scratch, "missing-dir", "out.json"));
        Fail("a missing brief", "input_not_found", "analyze-circulation", Path.Combine(scratch, "absent.json"), setPath, Output());
        Fail("a missing plan", "input_not_found", "analyze-circulation", briefPath, Path.Combine(scratch, "absent-plan.json"), Output());

        var badBrief = Fail("a malformed brief", "analyze_circulation_brief_invalid", "analyze-circulation", Input("bad-brief.json", "{}"), setPath, Output());
        Check(Str(badBrief, "detail") is { Length: > 0 }, "a malformed brief carries a detail", badBrief?.ToString() ?? "");
        Fail("a brief that is not JSON", "analyze_circulation_brief_invalid", "analyze-circulation", Input("bad-brief2.json", "{"), setPath, Output());

        var bare = SpacePlanSerializer.Serialize(plan);
        Fail("a plan that is not JSON", "analyze_circulation_plan_invalid", "analyze-circulation", briefPath, Input("p1.json", "{"), Output());
        Fail("a plan that is an array", "analyze_circulation_plan_invalid", "analyze-circulation", briefPath, Input("p2.json", "[]"), Output());
        Fail("an empty plan object", "analyze_circulation_plan_invalid", "analyze-circulation", briefPath, Input("p3.json", "{}"), Output());
        Fail("plan_version 2", "analyze_circulation_plan_invalid", "analyze-circulation", briefPath, Input("p4.json", bare.Replace("\"plan_version\":1", "\"plan_version\":2", StringComparison.Ordinal)), Output());
        Fail("an unknown plan member", "analyze_circulation_plan_invalid", "analyze-circulation", briefPath, Input("p5.json", bare.Replace("\"plan_version\":1,", "\"plan_version\":1,\"extra\":0,", StringComparison.Ordinal)), Output());
        Fail("a room without x_m", "analyze_circulation_plan_invalid", "analyze-circulation", briefPath, Input("p6.json", bare.Replace("\"x_m\":", "\"xx_m\":", StringComparison.Ordinal)), Output());
        Fail("a string seed", "analyze_circulation_plan_invalid", "analyze-circulation", briefPath, Input("p7.json", bare.Replace("\"seed\":" + plan.Seed.ToString(CultureInfo.InvariantCulture), "\"seed\":\"0\"", StringComparison.Ordinal)), Output());
        Fail("a duplicated plan member", "analyze_circulation_plan_invalid", "analyze-circulation", briefPath, Input("p8.json", bare.Replace("\"plan_version\":1,", "\"plan_version\":1,\"plan_version\":1,", StringComparison.Ordinal)), Output());

        const string cramped = "{\"brief_version\":1,\"name\":\"Cramped\",\"constraints\":{\"site\":{\"width_m\":2,\"depth_m\":2}},"
            + "\"rooms\":[{\"id\":\"living\",\"name\":\"Living\",\"min_area_m2\":15}]}";
        var crampedBrief = Input("cramped.json", cramped);
        var crampedSet = Output("cramped-set.json");
        var crampedRun = Cli("plan-layouts", crampedBrief, crampedSet, "--alternatives", "1");
        Check(crampedRun.Exit == 0 && File.Exists(crampedSet), "fixture: plan-layouts writes an infeasible set for a cramped brief", D(crampedRun));
        Fail("an alternatives set without a ranked plan", "analyze_circulation_plan_none", "analyze-circulation", crampedBrief, crampedSet, Output());

        var otherBrief = Input("other-brief.json", briefText.Replace("\"Two-bedroom apartment, CABA\"", "\"Another apartment\"", StringComparison.Ordinal));
        var mismatch = Fail("a plan of another brief", "analyze_circulation_plan_mismatch", "analyze-circulation", otherBrief, setPath, Output());
        Check(Str(mismatch, "detail") is { Length: > 0 }, "a plan mismatch carries a detail", mismatch?.ToString() ?? "");
        var foreignRoom = Input("p9.json", bare.Replace("\"room\":\"kitchen\"", "\"room\":\"garage\"", StringComparison.Ordinal));
        Check(File.ReadAllText(foreignRoom) != bare, "fixture: the plan has a kitchen room to rename");
        Fail("a plan room the brief does not have", "analyze_circulation_plan_mismatch", "analyze-circulation", briefPath, foreignRoom, Output());

        var infeasible = plan with { Status = SpacePlanStatus.Infeasible };
        var refusedModel = CirculationAnalyzer.Analyze(brief, infeasible);
        var refused = Fail("an infeasible plan with rooms", "analyze_circulation_refused", "analyze-circulation", briefPath, Input("p10.json", SpacePlanSerializer.Serialize(infeasible)), Output());
        string[] Codes(JsonElement? envelope) => envelope is { ValueKind: JsonValueKind.Object } e && e.TryGetProperty("refusals", out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Select(item => item.TryGetProperty("code", out var code) ? code.GetString() ?? "" : "").ToArray() : [];
        Check(refusedModel.Status == CirculationStatus.Refused && Codes(refused).SequenceEqual(refusedModel.Checks.Select(c => c.Code))
            && Codes(refused).Contains(CirculationCodes.PlanInvalid),
            "the analyzer's refusal is surfaced with its codes in model order (circulation_plan_invalid)", refused?.ToString() ?? "");
        var rooms = plan.Rooms.ToArray();
        rooms[1] = rooms[1] with { Rect = rooms[0].Rect };
        var overlapping = plan with { Rooms = rooms };
        var overlapModel = CirculationAnalyzer.Analyze(brief, overlapping);
        var overlap = Fail("two overlapping rooms", "analyze_circulation_refused", "analyze-circulation", briefPath, Input("p11.json", SpacePlanSerializer.Serialize(overlapping)), Output());
        Check(overlapModel.Status == CirculationStatus.Refused && Codes(overlap).SequenceEqual(overlapModel.Checks.Select(c => c.Code)),
            "an overlapping plan is the analyzer's refusal, its codes in model order", overlap?.ToString() ?? "");

        // ---- 3. static ----
        var program = File.ReadAllText(Path.Combine(root, "interfaces", "cli", "Program.cs"));
        const string Planned = "        case \"plan-layouts\": PlanLayoutsCommand.Run(args); break;\n";
        const string Dispatch = "        case \"analyze-circulation\": AnalyzeCirculationCommand.Run(args); break;\n";
        Check(program.ReplaceLineEndings("\n").Contains(Planned + Dispatch, StringComparison.Ordinal), "Program.cs dispatches analyze-circulation directly after plan-layouts");
        var commandPath = Path.Combine(root, "interfaces", "cli", "AnalyzeCirculationCommand.cs");
        var command = File.Exists(commandPath) ? File.ReadAllText(commandPath) : "";
        Check(command.Contains("BoundedInput.ReadText(", StringComparison.Ordinal) && command.Contains("GltfExportCommand.OutputProblem(", StringComparison.Ordinal)
            && command.Contains("GltfExporter.WriteNew(", StringComparison.Ordinal) && command.Contains("CirculationAnalyzer.Analyze(", StringComparison.Ordinal)
            && command.Contains("CirculationSerializer.Serialize(", StringComparison.Ordinal)
            && !new[] { "File.Write", "File.Create", "ProjectStore", "NamedPipe" }.Any(api => command.Contains(api, StringComparison.Ordinal)),
            "the command reads through BoundedInput, writes only through OutputProblem + GltfExporter.WriteNew, and uses the core analyzer and serializer");
    }
}
