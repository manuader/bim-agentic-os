using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bim.Core;
using Bim.Generative;

// P7-99 `analyze-circulation brief.json plan.json output.json [--plan-index i]`: analyse alternatives[i] of a plan-layouts
// set, with plan-facade's (P7-97) --plan-index semantics, codes and details under the verb's own prefix. Oracles, all
// against real Release CLI processes, each comparing the whole stdout byte for byte (exit code, empty stderr, file outcome):
//   1. Without --plan-index nothing changes: the canonical set, the bare plan, an empty set, a null rank-1 plan (still
//      analyze_circulation_plan_invalid at its path) and a set without rank 1 print the P7-96/P7-98 lines.
//   2. --plan-index i on a set: every position is the in-process CirculationSerializer of CirculationAnalyzer.Analyze of
//      that alternative's plan with "plan_index":i right after "source" (ranked), else analyze_circulation_plan_none
//      "alternatives[i] is <status> and carries no plan"; the count, int32 max and 0 on an empty set are
//      analyze_circulation_plan_index_out_of_range "<i> of <count>"; a selected null rank-1 plan is plan_none.
//   3. A bare space plan is a set of one, exactly as plan-facade: --plan-index 0 analyses it (source plan, plan_index 0),
//      1 is out of range "1 of 1".
//   4. Options, in argument order before the output path is checked: unknown (named), a stray positional, duplicate,
//      value-less, and malformed values (sign, fraction, over int32, empty, space) are typed refusals; usage still wins
//      over options; a malformed plan wins over any index refusal; input_* (brief) wins over an out-of-range index.
//   5. Parity: on every refusal case above shared with plan-facade, analyze-circulation's line is plan-facade's line
//      (run with --pack) with "plan_facade_" replaced by "analyze_circulation_".
//   6. Static: the Usage const and the analyze-circulation segment of the Program.cs default usage carry [--plan-index i].
internal static class AnalyzeCirculationPlanIndexTests
{
    const string Pack = "ar.caba.codigo-edificacion";
    const string Verb = "analyze-circulation";

    public static void Run(string root, string work, string dotnet, string cliDll, Action<bool, string, string> check)
    {
        var scratch = Path.Combine(work, "analyze-circulation-plan-index");
        Directory.CreateDirectory(scratch);
        void Check(bool condition, string name, string detail = "") => check(condition, "analyze-circulation --plan-index: " + name, detail);
        try { Checks(root, scratch, dotnet, cliDll, Check); }
        catch (Exception error) { Check(false, "oracle threw", error.GetType().Name + ": " + error.Message); }
    }

    static byte[] Utf8(string text) => new UTF8Encoding(false).GetBytes(text);
    static string Hex(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    static string I(int value) => value.ToString(CultureInfo.InvariantCulture);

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
            return (process.ExitCode, stdout.Result, stderr.Result);
        }
        var counter = 0;
        string Input(string name, string content)
        {
            var path = Path.Combine(scratch, I(++counter) + "-" + name);
            File.WriteAllText(path, content, new UTF8Encoding(false));
            return path;
        }
        string Output() => Path.Combine(scratch, I(++counter) + "-out.json");
        static string Cut(string text) => text.Length > 600 ? text[..600] + "..." : text;
        string Mutate(string text, Action<JsonObject> change)
        {
            var node = JsonNode.Parse(text)!.AsObject();
            change(node);
            return node.ToJsonString();
        }

        // Fixture: the example brief and its in-process alternatives set, as plan-layouts writes it.
        var briefText = File.ReadAllText(Path.Combine(root, "examples", "brief", "apartment-2br.json"));
        var brief = BriefParser.Parse(briefText);
        var briefPath = Input("apartment-2br.json", briefText);
        var set = AlternativeGenerator.Generate(brief, new AlternativeOptions(4, 0));
        var setText = AlternativeSetSerializer.Serialize(set);
        var count = set.Alternatives.Count;
        var rank1 = Enumerable.Range(0, count).FirstOrDefault(i => set.Alternatives[i].Status == AlternativeStatus.Ranked && set.Alternatives[i].Rank == 1, -1);
        var other = Enumerable.Range(0, count).FirstOrDefault(i => i != rank1 && set.Alternatives[i].Status == AlternativeStatus.Ranked, -1);
        Check(rank1 >= 0 && other >= 0 && count >= 2, "fixture: the example set has a rank-1 and another ranked alternative", I(rank1) + " " + I(other) + " of " + I(count));
        if (rank1 < 0 || other < 0) return;
        var plan = set.Alternatives[rank1].Plan;
        var bareText = SpacePlanSerializer.Serialize(plan);
        var setPath = Input("alternatives.json", setText);
        var barePath = Input("plan.json", bareText);
        string StatusOf(int position) => JsonNode.Parse(setText)!["alternatives"]![position]!["status"]!.GetValue<string>();

        static string Failed(string code, string? detail = null) =>
            detail is null ? JsonSerializer.Serialize(new { status = "failed", code }) : JsonSerializer.Serialize(new { status = "failed", code, detail });
        (string Line, bool Written, byte[] Bytes) Refusal(string code, string? detail = null) => (Failed(code, detail), false, Array.Empty<byte>());
        // The success line: the P7-96 shape, with "plan_index" right after "source" only when --plan-index is given.
        (string Line, bool Written, byte[] Bytes) Circulation(SpacePlan chosen, string source, int? index, string output)
        {
            var model = CirculationAnalyzer.Analyze(brief, chosen);
            if (model.Status == CirculationStatus.Refused)
                return (JsonSerializer.Serialize(new { status = "failed", code = "analyze_circulation_refused", refusals = model.Checks.Select(c => new { code = c.Code, subject = c.Subject, detail = c.Detail }) }), false, Array.Empty<byte>());
            var bytes = Utf8(CirculationSerializer.Serialize(model));
            var status = model.IsValid ? "valid" : "invalid";
            var reachable = model.Routes.Count(route => route.Reachable);
            var line = index is { } at
                ? JsonSerializer.Serialize(new
                {
                    status = "succeeded", kind = Verb, scope = "diagnostic", persisted = false, output, source, plan_index = at,
                    circulation_status = status, doors = model.Doors.Count, routes = model.Routes.Count, reachable, violations = model.Violations.Count,
                    bytes = bytes.LongLength, sha256 = Hex(bytes),
                })
                : JsonSerializer.Serialize(new
                {
                    status = "succeeded", kind = Verb, scope = "diagnostic", persisted = false, output, source,
                    circulation_status = status, doors = model.Doors.Count, routes = model.Routes.Count, reachable, violations = model.Violations.Count,
                    bytes = bytes.LongLength, sha256 = Hex(bytes),
                });
            return (line, true, bytes);
        }

        // One run of the given positional arguments + options: whole stdout, exit, stderr, file outcome.
        (int Exit, string Out, string Err) Run(string label, string[] positional, Func<string, (string Line, bool Written, byte[] Bytes)> expectedFor, params string[] options)
        {
            var output = positional.Length >= 3 ? positional[2] : Path.Combine(scratch, "never.json");
            var existed = File.Exists(output);
            var before = existed ? File.ReadAllBytes(output) : null;
            var expected = expectedFor(output);
            var result = Cli(new[] { Verb }.Concat(positional).Concat(options).ToArray());
            var written = File.Exists(output) ? File.ReadAllBytes(output) : null;
            var fileOk = expected.Written ? written is not null && written.SequenceEqual(expected.Bytes)
                : existed ? written is not null && written.SequenceEqual(before!) : written is null && !Directory.Exists(output);
            Check(result.Out == expected.Line + Environment.NewLine && result.Exit == (expected.Written ? 0 : 1) && result.Err.Length == 0 && fileOk,
                label + (expected.Written ? ": the expected line, exit 0, the expected bytes written" : ": the expected line, exit 1, nothing written"),
                "exit " + I(result.Exit) + " out " + Cut(result.Out) + " expected " + Cut(expected.Line) + (result.Err.Length > 0 ? " stderr " + Cut(result.Err) : "") + " file " + (written is null ? "absent" : I(written.Length)));
            return result;
        }
        (int Exit, string Out, string Err) Pin(string label, string planPath, Func<string, (string Line, bool Written, byte[] Bytes)> expectedFor, params string[] options) =>
            Run(label, new[] { briefPath, planPath, Output() }, expectedFor, options);
        // Parity: plan-facade on the same input and options (with --pack) prints the same refusal under its own prefix.
        void Parity(string label, string[] positional, (int Exit, string Out, string Err) circulation, params string[] options)
        {
            var facade = Cli(new[] { "plan-facade" }.Concat(positional).Concat(new[] { "--pack", Pack }).Concat(options).ToArray());
            Check(facade.Exit == 1 && circulation.Exit == 1 && facade.Out.Contains("plan_facade_", StringComparison.Ordinal)
                && facade.Out.Replace("plan_facade_", "analyze_circulation_", StringComparison.Ordinal) == circulation.Out,
                label + ": the same refusal as plan-facade under the verb's own prefix", "plan-facade " + Cut(facade.Out) + " analyze-circulation " + Cut(circulation.Out));
        }
        void Refused(string label, string planPath, (string Line, bool Written, byte[] Bytes) expected, params string[] options)
        {
            var positional = new[] { briefPath, planPath, Output() };
            var result = Run(label, positional, _ => expected, options);
            Parity(label, new[] { briefPath, planPath, Output() }, result, options);
        }

        // ---- 1. without --plan-index: the P7-96 / P7-98 lines ----
        Pin("no index, the canonical set", setPath, output => Circulation(plan, "alternatives", null, output));
        Pin("no index, the canonical bare plan", barePath, output => Circulation(plan, "plan", null, output));
        var emptySet = Input("set-empty.json", Mutate(setText, node => node["alternatives"] = new JsonArray()));
        Pin("no index, an empty set", emptySet, _ => Refusal("analyze_circulation_plan_none", "no rank-1 ranked alternative"));
        var nullPlan = Input("set-null-plan.json", Mutate(setText, node => node["alternatives"]![rank1]!["plan"] = null));
        Pin("no index, a null rank-1 plan (still plan_invalid at its path)", nullPlan, _ => Refusal("analyze_circulation_plan_invalid", "$.alternatives[" + I(rank1) + "].plan"));
        var unranked = Input("set-unranked.json", Mutate(setText, node => { foreach (var alternative in node["alternatives"]!.AsArray()) alternative!["rank"] = 0; }));
        Pin("no index, a set without rank 1", unranked, _ => Refusal("analyze_circulation_plan_none", "no rank-1 ranked alternative"));

        // ---- 2. --plan-index on a set ----
        for (var position = 0; position < count; position++)
        {
            var at = position;
            var alternative = set.Alternatives[at];
            if (alternative.Status == AlternativeStatus.Ranked)
                Pin("--plan-index " + I(at) + " (ranked)", setPath, output => Circulation(alternative.Plan, "alternatives", at, output), "--plan-index", I(at));
            else
                Refused("--plan-index " + I(at) + " (" + StatusOf(at) + ")", setPath, Refusal("analyze_circulation_plan_none", "alternatives[" + I(at) + "] is " + StatusOf(at) + " and carries no plan"), "--plan-index", I(at));
        }
        Pin("--plan-index of a ranked alternative other than rank 1, options after the output", setPath, output => Circulation(set.Alternatives[other].Plan, "alternatives", other, output), "--plan-index", I(other));
        Pin("--plan-index 0 written as 00 (leading zeros accepted)", setPath, output => set.Alternatives[0].Status == AlternativeStatus.Ranked
            ? Circulation(set.Alternatives[0].Plan, "alternatives", 0, output)
            : Refusal("analyze_circulation_plan_none", "alternatives[0] is " + StatusOf(0) + " and carries no plan"), "--plan-index", "00");
        Refused("--plan-index = the count", setPath, Refusal("analyze_circulation_plan_index_out_of_range", I(count) + " of " + I(count)), "--plan-index", I(count));
        Refused("--plan-index 2147483647", setPath, Refusal("analyze_circulation_plan_index_out_of_range", "2147483647 of " + I(count)), "--plan-index", "2147483647");
        Refused("--plan-index 0 on an empty set", emptySet, Refusal("analyze_circulation_plan_index_out_of_range", "0 of 0"), "--plan-index", "0");
        Refused("a null rank-1 plan selected by --plan-index", nullPlan, Refusal("analyze_circulation_plan_none", "alternatives[" + I(rank1) + "] is ranked and carries no plan"), "--plan-index", I(rank1));
        var crampedBrief = Input("cramped.json", "{\"brief_version\":1,\"name\":\"Cramped\",\"constraints\":{\"site\":{\"width_m\":2,\"depth_m\":2}},"
            + "\"rooms\":[{\"id\":\"living\",\"name\":\"Living\",\"min_area_m2\":15}]}");
        var crampedSet = Path.Combine(scratch, I(++counter) + "-cramped-set.json");
        var crampedRun = Cli("plan-layouts", crampedBrief, crampedSet, "--alternatives", "1");
        Check(crampedRun.Exit == 0 && File.Exists(crampedSet), "fixture: plan-layouts writes an infeasible set for a cramped brief", crampedRun.Out);
        var crampedResult = Run("the infeasible alternative of a cramped set by --plan-index", new[] { crampedBrief, crampedSet, Output() },
            _ => Refusal("analyze_circulation_plan_none", "alternatives[0] is infeasible and carries no plan"), "--plan-index", "0");
        Parity("the infeasible alternative of a cramped set by --plan-index", new[] { crampedBrief, crampedSet, Output() }, crampedResult, "--plan-index", "0");

        // ---- 3. a bare plan is a set of one ----
        Pin("--plan-index 0 on a bare plan", barePath, output => Circulation(plan, "plan", 0, output), "--plan-index", "0");
        Refused("--plan-index 1 on a bare plan", barePath, Refusal("analyze_circulation_plan_index_out_of_range", "1 of 1"), "--plan-index", "1");

        // ---- 4. options and precedence ----
        Refused("an unknown option (named)", setPath, Refusal("analyze_circulation_option_unknown", "--seed"), "--seed", "1");
        Pin("an unknown option after --plan-index", setPath, _ => Refusal("analyze_circulation_option_unknown", "--pack"), "--plan-index", "0", "--pack", Pack);
        Refused("a stray positional argument", setPath, Refusal("analyze_circulation_option_unknown", "extra"), "extra", "--plan-index", "0");
        Refused("a repeated --plan-index", setPath, Refusal("analyze_circulation_option_duplicate", "--plan-index"), "--plan-index", "0", "--plan-index", "0");
        Refused("--plan-index without a value", setPath, Refusal("analyze_circulation_option_value_missing", "--plan-index"), "--plan-index");
        foreach (var value in new[] { "-1", "+1", "1.5", "9999999999", "2147483648", "", " 1", "1e0", "0x1", "--pack" })
            Refused("a malformed plan index '" + value + "'", setPath, Refusal("analyze_circulation_plan_index_invalid", value), "--plan-index", value);
        var existing = Output();
        File.WriteAllText(existing, "keep", new UTF8Encoding(false));
        Run("a malformed index before an existing output (options first)", new[] { briefPath, setPath, existing }, _ => Refusal("analyze_circulation_plan_index_invalid", "x"), "--plan-index", "x");
        Run("an existing output with a valid index", new[] { briefPath, setPath, existing }, _ => Refusal("output_exists"), "--plan-index", "0");
        Check(File.ReadAllText(existing) == "keep", "an existing output keeps its bytes");
        Run("usage wins over options", new[] { briefPath, setPath, "--plan-index" }, _ => Refusal("analyze_circulation_usage", AnalyzeCirculationUsage(root)), "0");
        Run("a missing brief wins over an out-of-range index", new[] { Path.Combine(scratch, "absent.json"), setPath, Output() }, _ => Refusal("input_not_found"), "--plan-index", "99");
        var laterBad = Input("set-later.json", Mutate(setText, node => node["alternatives"]![count - 1]!["status"] = 5));
        var lastPath = "$.alternatives[" + I(count - 1) + "].status";
        Refused("--plan-index 0 with a malformed last alternative (the whole set first)", laterBad, Refusal("analyze_circulation_plan_invalid", lastPath), "--plan-index", "0");
        Refused("--plan-index past the count with a malformed last alternative", laterBad, Refusal("analyze_circulation_plan_invalid", lastPath), "--plan-index", I(count + 5));
        var badBare = Input("plan-extra.json", bareText.Replace("\"plan_version\":1,", "\"plan_version\":1,\"extra\":0,", StringComparison.Ordinal));
        Refused("--plan-index 1 on a malformed bare plan (the plan first)", badBare, Refusal("analyze_circulation_plan_invalid", "$"), "--plan-index", "1");
        var otherBrief = Input("other-brief.json", briefText.Replace("\"Two-bedroom apartment, CABA\"", "\"Another apartment\"", StringComparison.Ordinal));
        var mismatch = Run("a plan of another brief by --plan-index", new[] { otherBrief, setPath, Output() },
            _ => Refusal("analyze_circulation_plan_mismatch", "the plan is of brief '" + set.Alternatives[other].Plan.BriefName + "', not 'Another apartment'"), "--plan-index", I(other));
        Parity("a plan of another brief by --plan-index", new[] { otherBrief, setPath, Output() }, mismatch, "--plan-index", I(other));

        // ---- 6. static ----
        var cli = Path.Combine(root, "interfaces", "cli");
        var usage = AnalyzeCirculationUsage(root);
        Check(usage.StartsWith("usage: analyze-circulation brief.json plan.json output.json [--plan-index i] (", StringComparison.Ordinal),
            "the Usage const names [--plan-index i]", usage);
        var program = File.ReadAllText(Path.Combine(cli, "Program.cs")).ReplaceLineEndings("\n");
        var catalogue = UsageCatalogueTests.DefaultUsage(program) ?? "";
        Check(catalogue.Contains(" | analyze-circulation brief.json plan.json output.json [--plan-index i] | plan-facade ", StringComparison.Ordinal),
            "the Program.cs default usage has the analyze-circulation segment with [--plan-index i]");
        var command = ApplyIntentTests.CodeOf(File.ReadAllText(Path.Combine(cli, "AnalyzeCirculationCommand.cs")), blankStrings: false);
        Check(new[] { "analyze_circulation_option_unknown", "analyze_circulation_option_duplicate", "analyze_circulation_option_value_missing",
                "analyze_circulation_plan_index_invalid", "analyze_circulation_plan_index_out_of_range" }.All(code => command.Contains("\"" + code + "\"", StringComparison.Ordinal))
            && command.Contains("GenerativePlanReader.Read(text, PlanInvalid)", StringComparison.Ordinal),
            "the command declares the five --plan-index codes and still reads through GenerativePlanReader");
    }

    static string AnalyzeCirculationUsage(string root) =>
        UsageCatalogueTests.ConstUsage(File.ReadAllText(Path.Combine(root, "interfaces", "cli", "AnalyzeCirculationCommand.cs")), "Usage") ?? "<no Usage const>";
}
