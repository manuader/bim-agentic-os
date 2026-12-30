using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Bim.Core;
using Bim.Generative;

// P7-97 `plan-facade brief.json plan.json output.json --pack id [--plan-index i]`: the read-only CLI face of the facade
// planner (core/Bim.Generative/FacadePlanner.cs, FacadeSerializer.cs). Oracles, all against real Release CLI processes:
//   1. The example brief (examples/brief/apartment-2br.json) is planned by the real plan-layouts verb; plan-facade on that
//      alternatives file with --pack ar.caba.codigo-edificacion (the generate-prototypes default pack) writes exactly
//      FacadeSerializer.Serialize(FacadePlanner.Place(plan, pack)) of the rank-1 plan computed in process (UTF-8, no BOM),
//      with at least one window, byte-identical over two runs; --plan-index of a ranked alternative and a bare canonical space plan
//      (SpacePlanSerializer) give the in-process bytes of their plans. stdout is one succeeded line with the output path,
//      the layout's status and counts, the byte count and the SHA-256 of the written bytes.
//   2. Refusals, exit 1, one {"status":"failed","code":...} line, no output file: usage, unknown / duplicate / value-less
//      options, an invalid pack id or plan index, no --pack, output path problems (existing output left byte-identical,
//      unsupported extension, missing directory), missing inputs, a malformed brief or plan, an alternatives set without a
//      ranked plan or an indexed alternative without a plan, an index out of range, a plan of another brief, an unknown pack, and the planner's own refusal (an
//      infeasible plan: plan_facade_refused with facade_plan_invalid, in layout order).
//   3. Static: Program.cs dispatches the verb directly after analyze-circulation; the command reads through BoundedInput,
//      loads the pack through SkillPackLookup and writes with GltfExporter.WriteNew after GltfExportCommand.OutputProblem.
internal static class PlanFacadeTests
{
    const string Pack = "ar.caba.codigo-edificacion";

    public static void Run(string root, string work, string dotnet, string cliDll, Action<bool, string, string> check)
    {
        var scratch = Path.Combine(work, "plan-facade");
        Directory.CreateDirectory(scratch);
        void Check(bool condition, string name, string detail = "") => check(condition, "plan-facade: " + name, detail);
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
            var output = arguments.Length >= 4 && !arguments[3].StartsWith("--", StringComparison.Ordinal) && arguments[3].Length > 0 ? arguments[3] : Path.Combine(scratch, "never.json");
            var existed = File.Exists(output);
            var result = Cli(arguments);
            var envelope = Parse(result.Out);
            Check(result.Exit == 1 && Str(envelope, "status") == "failed" && Str(envelope, "code") == code && (existed || (!File.Exists(output) && !Directory.Exists(output)))
                && !result.Out.Contains('\n'),
                label + " -> " + code + ", exit 1, one line, no output file", D(result));
            return envelope;
        }

        // ---- 1. success: plan-layouts output, equal to the in-process planner ----
        var pack = SkillParser.Parse(File.ReadAllText(Path.Combine(root, "skills", Pack, "skill.json")));
        var briefText = File.ReadAllText(Path.Combine(root, "examples", "brief", "apartment-2br.json"));
        var brief = BriefParser.Parse(briefText);
        var briefPath = Input("apartment-2br.json", briefText);
        var setPath = Output("alternatives.json");
        var planned = Cli("plan-layouts", briefPath, setPath);
        var set = AlternativeGenerator.Generate(brief, new AlternativeOptions(4, 0));
        Check(planned.Exit == 0 && Written(setPath).SequenceEqual(Utf8(AlternativeSetSerializer.Serialize(set))) && set.Ranked.Count >= 1,
            "fixture: the real plan-layouts run writes the in-process alternatives set with at least one ranked plan", D(planned));
        Check(set.Alternatives[0].Status == AlternativeStatus.Ranked && set.Alternatives[0].Rank == 1, "fixture: the first alternative is rank 1");
        var plan = set.Alternatives[0].Plan;
        var layout = FacadePlanner.Place(plan, pack);
        var expected = Utf8(FacadeSerializer.Serialize(layout));
        Check(layout.Status != FacadeStatus.Refused && layout.Windows.Count > 0, "fixture: the planner places at least one window on the rank-1 plan",
            layout.Status + " " + layout.Windows.Count.ToString(CultureInfo.InvariantCulture));

        var out1 = Output();
        var run1 = Cli("plan-facade", briefPath, setPath, out1, "--pack", Pack);
        var written1 = Written(out1);
        Check(run1.Exit == 0 && written1.SequenceEqual(expected), "the written file equals FacadeSerializer of FacadePlanner.Place of the rank-1 plan, byte for byte",
            D(run1) + " written " + written1.Length + " expected " + expected.Length);
        Check(written1.Length > 3 && !(written1[0] == 0xEF && written1[1] == 0xBB && written1[2] == 0xBF), "the output has no byte order mark");
        var success = Parse(run1.Out);
        Check(Str(success, "status") == "succeeded" && Str(success, "kind") == "plan-facade" && Str(success, "scope") == "diagnostic" && Str(success, "output") == out1
            && Str(success, "source") == "alternatives" && Int(success, "plan_index") == 0 && Str(success, "pack") == Pack
            && Str(success, "facade_status") == (layout.IsComplete ? "complete" : "incomplete")
            && Int(success, "rooms") == layout.Rooms.Count && Int(success, "windows") == layout.Windows.Count && Int(success, "windows") > 0
            && Int(success, "failed_rooms") == layout.Rooms.Count(room => room.Status == FacadeRoomStatus.Failed)
            && Int(success, "bytes") == expected.LongLength && Str(success, "sha256") == Hex(expected)
            && success is { } s && s.TryGetProperty("persisted", out var persisted) && persisted.ValueKind == JsonValueKind.False,
            "stdout is one succeeded line with output, source, plan index, pack, layout status, room/window/failed counts, bytes and SHA-256", D(run1));
        var out2 = Output();
        var run2 = Cli("plan-facade", briefPath, setPath, out2, "--pack", Pack);
        Check(run2.Exit == 0 && Written(out2).SequenceEqual(written1) && run2.Out == run1.Out.Replace(JsonSerializer.Serialize(out1)[1..^1], JsonSerializer.Serialize(out2)[1..^1], StringComparison.Ordinal),
            "a second run writes byte-identical output and the same stdout (but the JSON-escaped path)", D(run2));

        var last = set.Alternatives.Count - 1;
        var out3 = Output();
        var run3 = Cli("plan-facade", briefPath, setPath, out3, "--plan-index", last.ToString(CultureInfo.InvariantCulture), "--pack", Pack);
        var lastRanked = set.Alternatives[last].Status == AlternativeStatus.Ranked;
        Check(lastRanked
                ? run3.Exit == 0 && Written(out3).SequenceEqual(Utf8(FacadeSerializer.Serialize(FacadePlanner.Place(set.Alternatives[last].Plan, pack)))) && Int(Parse(run3.Out), "plan_index") == last
                : run3.Exit == 1 && Str(Parse(run3.Out), "code") == "plan_facade_plan_none" && !File.Exists(out3),
            "--plan-index (options in any order) of the last alternative: its in-process layout when ranked, else plan_facade_plan_none (no plan is written for it)", D(run3));
        var otherRanked = Enumerable.Range(1, last).LastOrDefault(i => set.Alternatives[i].Status == AlternativeStatus.Ranked);
        if (otherRanked > 0)
        {
            var out5 = Output();
            var run5 = Cli("plan-facade", briefPath, setPath, out5, "--pack", Pack, "--plan-index", otherRanked.ToString(CultureInfo.InvariantCulture));
            Check(run5.Exit == 0 && Written(out5).SequenceEqual(Utf8(FacadeSerializer.Serialize(FacadePlanner.Place(set.Alternatives[otherRanked].Plan, pack))))
                && Int(Parse(run5.Out), "plan_index") == otherRanked,
                "--plan-index of a ranked alternative other than rank 1 writes the in-process layout of that plan", D(run5));
        }

        var barePath = Input("plan.json", SpacePlanSerializer.Serialize(plan));
        var out4 = Output();
        var run4 = Cli("plan-facade", briefPath, barePath, out4, "--pack", Pack, "--plan-index", "0");
        Check(run4.Exit == 0 && Written(out4).SequenceEqual(expected) && Str(Parse(run4.Out), "source") == "plan",
            "a bare canonical space plan of the same plan writes the same bytes (source plan, --plan-index 0 allowed)", D(run4));

        // ---- 2. refusals ----
        Fail("no arguments", "plan_facade_usage", "plan-facade");
        Fail("two arguments", "plan_facade_usage", "plan-facade", briefPath, setPath);
        Fail("an option in place of the output", "plan_facade_usage", "plan-facade", briefPath, setPath, "--pack", Pack);
        Fail("an empty brief path", "plan_facade_usage", "plan-facade", "", setPath, Output(), "--pack", Pack);
        var unknown = Fail("an unknown option", "plan_facade_option_unknown", "plan-facade", briefPath, setPath, Output(), "--pack", Pack, "--seed", "1");
        Check(Str(unknown, "detail") == "--seed", "an unknown option names it", unknown?.ToString() ?? "");
        Fail("a stray positional argument", "plan_facade_option_unknown", "plan-facade", briefPath, setPath, Output(), "extra", "--pack", Pack);
        Fail("a repeated --pack", "plan_facade_option_duplicate", "plan-facade", briefPath, setPath, Output(), "--pack", Pack, "--pack", Pack);
        Fail("a repeated --plan-index", "plan_facade_option_duplicate", "plan-facade", briefPath, setPath, Output(), "--plan-index", "0", "--pack", Pack, "--plan-index", "0");
        Fail("--pack without a value", "plan_facade_option_value_missing", "plan-facade", briefPath, setPath, Output(), "--pack");
        Fail("--plan-index without a value", "plan_facade_option_value_missing", "plan-facade", briefPath, setPath, Output(), "--pack", Pack, "--plan-index");
        var badId = Fail("an invalid pack id", "plan_facade_pack_id_invalid", "plan-facade", briefPath, setPath, Output(), "--pack", "Not A Pack");
        Check(Str(badId, "detail") == "Not A Pack", "an invalid pack id carries the value", badId?.ToString() ?? "");
        Fail("a negative plan index", "plan_facade_plan_index_invalid", "plan-facade", briefPath, setPath, Output(), "--pack", Pack, "--plan-index", "-1");
        Fail("a fractional plan index", "plan_facade_plan_index_invalid", "plan-facade", briefPath, setPath, Output(), "--pack", Pack, "--plan-index", "1.5");
        Fail("a plan index over int32", "plan_facade_plan_index_invalid", "plan-facade", briefPath, setPath, Output(), "--pack", Pack, "--plan-index", "9999999999");
        Fail("no --pack", "plan_facade_pack_required", "plan-facade", briefPath, setPath, Output());
        Fail("no --pack with only --plan-index", "plan_facade_pack_required", "plan-facade", briefPath, setPath, Output(), "--plan-index", "0");

        var existing = Output();
        File.WriteAllText(existing, "keep", new UTF8Encoding(false));
        Fail("an existing output", "output_exists", "plan-facade", briefPath, setPath, existing, "--pack", Pack);
        Check(File.ReadAllText(existing) == "keep", "an existing output keeps its bytes");
        Fail("a .txt output", "output_extension_unsupported", "plan-facade", briefPath, setPath, Output("out.txt"), "--pack", Pack);
        Fail("a missing output directory", "output_directory_not_found", "plan-facade", briefPath, setPath, Path.Combine(scratch, "missing-dir", "out.json"), "--pack", Pack);
        Fail("a missing brief", "input_not_found", "plan-facade", Path.Combine(scratch, "absent.json"), setPath, Output(), "--pack", Pack);
        Fail("a missing plan", "input_not_found", "plan-facade", briefPath, Path.Combine(scratch, "absent-plan.json"), Output(), "--pack", Pack);

        var badBrief = Fail("a malformed brief", "plan_facade_brief_invalid", "plan-facade", Input("bad-brief.json", "{}"), setPath, Output(), "--pack", Pack);
        Check(Str(badBrief, "detail") is { Length: > 0 }, "a malformed brief carries a detail", badBrief?.ToString() ?? "");

        var bare = SpacePlanSerializer.Serialize(plan);
        Fail("a plan that is not JSON", "plan_facade_plan_invalid", "plan-facade", briefPath, Input("p1.json", "{"), Output(), "--pack", Pack);
        Fail("a plan that is an array", "plan_facade_plan_invalid", "plan-facade", briefPath, Input("p2.json", "[]"), Output(), "--pack", Pack);
        Fail("an empty plan object", "plan_facade_plan_invalid", "plan-facade", briefPath, Input("p3.json", "{}"), Output(), "--pack", Pack);
        Fail("plan_version 2", "plan_facade_plan_invalid", "plan-facade", briefPath, Input("p4.json", bare.Replace("\"plan_version\":1", "\"plan_version\":2", StringComparison.Ordinal)), Output(), "--pack", Pack);
        Fail("an unknown plan member", "plan_facade_plan_invalid", "plan-facade", briefPath, Input("p5.json", bare.Replace("\"plan_version\":1,", "\"plan_version\":1,\"extra\":0,", StringComparison.Ordinal)), Output(), "--pack", Pack);
        Fail("a room without x_m", "plan_facade_plan_invalid", "plan-facade", briefPath, Input("p6.json", bare.Replace("\"x_m\":", "\"xx_m\":", StringComparison.Ordinal)), Output(), "--pack", Pack);
        var setText = File.ReadAllText(setPath);
        Fail("an alternatives set with an unknown member", "plan_facade_plan_invalid", "plan-facade", briefPath,
            Input("p7.json", setText.Replace("\"alternatives_version\":1,", "\"alternatives_version\":1,\"extra\":0,", StringComparison.Ordinal)), Output(), "--pack", Pack);

        var outOfRange = Fail("a plan index past the alternatives", "plan_facade_plan_index_out_of_range", "plan-facade", briefPath, setPath, Output(), "--pack", Pack, "--plan-index", "99");
        Check(Str(outOfRange, "detail") == "99 of " + set.Alternatives.Count.ToString(CultureInfo.InvariantCulture), "an index out of range says the index and the count", outOfRange?.ToString() ?? "");
        Fail("a plan index 1 on a bare plan", "plan_facade_plan_index_out_of_range", "plan-facade", briefPath, barePath, Output(), "--pack", Pack, "--plan-index", "1");

        const string cramped = "{\"brief_version\":1,\"name\":\"Cramped\",\"constraints\":{\"site\":{\"width_m\":2,\"depth_m\":2}},"
            + "\"rooms\":[{\"id\":\"living\",\"name\":\"Living\",\"min_area_m2\":15}]}";
        var crampedBrief = Input("cramped.json", cramped);
        var crampedSet = Output("cramped-set.json");
        var crampedRun = Cli("plan-layouts", crampedBrief, crampedSet, "--alternatives", "1");
        Check(crampedRun.Exit == 0 && File.Exists(crampedSet), "fixture: plan-layouts writes an infeasible set for a cramped brief", D(crampedRun));
        Fail("an alternatives set without a ranked plan", "plan_facade_plan_none", "plan-facade", crampedBrief, crampedSet, Output(), "--pack", Pack);

        var otherBrief = Input("other-brief.json", briefText.Replace("\"Two-bedroom apartment, CABA\"", "\"Another apartment\"", StringComparison.Ordinal));
        var mismatch = Fail("a plan of another brief", "plan_facade_plan_mismatch", "plan-facade", otherBrief, setPath, Output(), "--pack", Pack);
        Check(Str(mismatch, "detail") is { Length: > 0 }, "a plan mismatch carries a detail", mismatch?.ToString() ?? "");

        var noPack = Fail("an unknown pack", "plan_facade_pack_unavailable", "plan-facade", briefPath, setPath, Output(), "--pack", "xx.no-such.pack");
        Check(Str(noPack, "detail") == "input_not_found", "an unknown pack carries input_not_found", noPack?.ToString() ?? "");

        var infeasible = plan with { Status = SpacePlanStatus.Infeasible };
        var refusedLayout = FacadePlanner.Place(infeasible, pack);
        var refused = Fail("an infeasible plan", "plan_facade_refused", "plan-facade", briefPath, Input("p8.json", SpacePlanSerializer.Serialize(infeasible)), Output(), "--pack", Pack);
        string[] Codes(JsonElement? envelope) => envelope is { ValueKind: JsonValueKind.Object } e && e.TryGetProperty("refusals", out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Select(item => item.TryGetProperty("code", out var code) ? code.GetString() ?? "" : "").ToArray() : [];
        Check(refusedLayout.Status == FacadeStatus.Refused && Codes(refused).SequenceEqual(refusedLayout.Checks.Select(c => c.Code)) && Codes(refused).Contains(FacadeCodes.PlanInvalid),
            "the planner's refusal is surfaced with its codes in layout order (facade_plan_invalid)", refused?.ToString() ?? "");
        var crampedIndexed = Fail("the infeasible alternative of a cramped set by --plan-index", "plan_facade_plan_none", "plan-facade", crampedBrief, crampedSet, Output(), "--pack", Pack, "--plan-index", "0");
        Check(Str(crampedIndexed, "detail") == "alternatives[0] is infeasible and carries no plan", "an infeasible alternative selected by index says it carries no plan", crampedIndexed?.ToString() ?? "");

        // ---- 3. static ----
        var program = File.ReadAllText(Path.Combine(root, "interfaces", "cli", "Program.cs"));
        const string Previous = "        case \"analyze-circulation\": AnalyzeCirculationCommand.Run(args); break;\n";
        const string Dispatch = "        case \"plan-facade\": PlanFacadeCommand.Run(args); break;\n";
        Check(program.ReplaceLineEndings("\n").Contains(Previous + Dispatch, StringComparison.Ordinal), "Program.cs dispatches plan-facade directly after analyze-circulation");
        var commandPath = Path.Combine(root, "interfaces", "cli", "PlanFacadeCommand.cs");
        var command = File.Exists(commandPath) ? File.ReadAllText(commandPath) : "";
        Check(command.Contains("BoundedInput.ReadText(", StringComparison.Ordinal) && command.Contains("GltfExportCommand.OutputProblem(", StringComparison.Ordinal)
            && command.Contains("GltfExporter.WriteNew(", StringComparison.Ordinal) && command.Contains("FacadePlanner.Place(", StringComparison.Ordinal)
            && command.Contains("FacadeSerializer.Serialize(", StringComparison.Ordinal) && command.Contains("SkillPackLookup.Load(packId, packageFirst: true)", StringComparison.Ordinal)
            && !new[] { "File.Write", "File.Create", "ProjectStore", "NamedPipe" }.Any(api => command.Contains(api, StringComparison.Ordinal)),
            "the command reads through BoundedInput, loads the pack through SkillPackLookup, writes only through OutputProblem + GltfExporter.WriteNew, and uses the core planner and serializer");
    }
}
