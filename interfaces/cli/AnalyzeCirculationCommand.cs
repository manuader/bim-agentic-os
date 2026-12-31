#nullable enable
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Bim.Core;
using Bim.Generative;
using Bim.Gltf;

namespace Bim.Cli;

// P7-96 `analyze-circulation brief.json plan.json output.json [--plan-index i]` (--plan-index: P7-99): the circulation model (CirculationAnalyzer.Analyze with
// the default CirculationOptions) of one space plan of a P6-03 project brief, written as the canonical
// CirculationSerializer JSON to a NEW file (UTF-8, no BOM, exactly the serializer's string). Diagnostic only: nothing is
// persisted to a project store, no BIM-IR is produced, the inputs are only read.
//   brief.json   read through BoundedInput (8 MiB, input_* codes), BriefParser.Parse (strict), no BriefValidator error;
//                a site is not required (the analyzer falls back to the plan footprint for the lot).
//   plan.json    read through BoundedInput, then one of the two canonical shapes the generative verbs write, read by the
//                shared GenerativePlanReader (P7-98, also plan-facade's; it accepts exactly the serializers' member sets in
//                their order, so an unknown, missing or repeated member is refused):
//                - an alternatives set (AlternativeSetSerializer, alternatives_version 1, as plan-layouts writes): without
//                  --plan-index the plan of its rank-1 alternative (status "ranked", rank 1) is analysed (none is
//                  analyze_circulation_plan_none; a null rank-1 plan is analyze_circulation_plan_invalid at its path, as
//                  in P7-96); with --plan-index i the plan of alternatives[i] (0-based array position; i >= the count is
//                  analyze_circulation_plan_index_out_of_range "<i> of <count>"; a duplicate or infeasible alternative is
//                  written with a null plan, so selecting one is analyze_circulation_plan_none, detail "alternatives[i] is
//                  <status> and carries no plan"), exactly plan-facade's --plan-index (P7-97) under this verb's prefix;
//                - a bare space plan (SpacePlanSerializer, plan_version 1), a set of one: --plan-index may only be 0.
//                Numbers are read back bit for bit (shortest round-trip); a null number (the serializer's non-finite)
//                is NaN, which the analyzer refuses where it matters. area_m2 is derived and only type-checked.
//   output.json  GltfExportCommand.OutputProblem with .json, checked before any input is read; created exclusively by
//                GltfExporter.WriteNew (removed again if the write fails).
//   --plan-index i  optional, at most once, after the three paths; decimal digits only (leading zeros accepted), an
//                int32 >= 0. Without it every stdout byte and written byte is the P7-96 / P7-98 one.
// Plan and brief must match: the plan's brief name is the brief's name (the AlternativeRanker name: "" for a name that
// is not text), and every planned room's room id is a brief room id with the same name; otherwise
// analyze_circulation_plan_mismatch (detail: the first difference). A Refused model (an infeasible plan, overlapping
// rooms, a non-finite rectangle, no lot, ...) is not written: analyze_circulation_refused with "refusals":[{"code",
// "subject","detail"}], the analyzer's checks in model order (codes circulation_plan_invalid / circulation_options_invalid).
// A Valid or Invalid model is a written result (exit 0).
// Success, exit 0, one line: {"status":"succeeded","kind":"analyze-circulation","scope":"diagnostic","persisted":false,
//   "output":path,"source":"alternatives"|"plan"[,"plan_index":i only when --plan-index is given],"circulation_status":"valid"|"invalid","doors":n,"routes":n,
//   "reachable":n,"violations":n,"bytes":b,"sha256":lower-case hex of the written bytes}.
// Failures, exit 1, one line {"status":"failed","code"[,"detail"]}, nothing written, first failure in this precedence:
//   analyze_circulation_usage (fewer than three positional arguments, or one empty or starting with "--"; detail: the
//   usage), options in argument order: analyze_circulation_option_unknown (any argument after the paths but --plan-index),
//   analyze_circulation_option_duplicate, analyze_circulation_option_value_missing (detail: the option),
//   analyze_circulation_plan_index_invalid (detail: the value); output_*, input_* (brief),
//   analyze_circulation_brief_invalid (detail "<code> at <field>"), input_* (plan), analyze_circulation_plan_invalid
//   (detail: the JSON path; the whole input is checked before any index or none refusal), analyze_circulation_plan_none,
//   analyze_circulation_plan_index_out_of_range (detail "<i> of <count>"), analyze_circulation_plan_mismatch, analyze_circulation_refused, output_exists / output_io_error at the write,
//   analyze_circulation_internal_error (IntentPlan.Internal; type and message on stderr).
internal static class AnalyzeCirculationCommand
{
    public const string Verb = "analyze-circulation";
    public const string Usage = "usage: analyze-circulation brief.json plan.json output.json [--plan-index i] (plan.json: a plan-layouts alternatives set, "
        + "whose rank-1 plan or alternatives[i] is analysed, or a space plan)";
    public const string UsageCode = "analyze_circulation_usage";
    public const string OptionUnknown = "analyze_circulation_option_unknown";
    public const string OptionDuplicate = "analyze_circulation_option_duplicate";
    public const string OptionValueMissing = "analyze_circulation_option_value_missing";
    public const string PlanIndexInvalid = "analyze_circulation_plan_index_invalid";
    public const string PlanIndexOutOfRange = "analyze_circulation_plan_index_out_of_range";
    public const string BriefInvalid = "analyze_circulation_brief_invalid";
    public const string PlanInvalid = "analyze_circulation_plan_invalid";
    public const string PlanNone = "analyze_circulation_plan_none";
    public const string PlanMismatch = "analyze_circulation_plan_mismatch";
    public const string Refused = "analyze_circulation_refused";

    static readonly Regex Digits = new(@"\A[0-9]{1,10}\z", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    sealed class Refusal(string code, string? detail = null) : Exception(code)
    {
        public string Code { get; } = code;
        public string? Detail { get; } = detail;
    }

    public static void Run(string[] args)
    {
        try { Execute(args); }
        catch (Refusal refusal) { Fail(refusal.Code, refusal.Detail); }
        catch (Exception error) { IntentPlan.Internal(Verb, error).Print(); }
    }

    static void Execute(string[] args)
    {
        if (args.Length < 4 || args.Skip(1).Take(3).Any(arg => arg.Length == 0 || arg.StartsWith("--", StringComparison.Ordinal)))
            throw new Refusal(UsageCode, Usage);
        var (briefPath, planPath, output) = (args[1], args[2], args[3]);
        var planIndex = ParseOptions(args);
        if (GltfExportCommand.OutputProblem(output, [".json"], out _) is string badOutput) throw new Refusal(badOutput);

        var brief = ReadBrief(briefPath);
        var (plan, source, index) = ReadPlan(Read(planPath), planIndex);
        Match(brief, plan);

        var model = CirculationAnalyzer.Analyze(brief, plan);
        if (model.Status == CirculationStatus.Refused)
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                status = "failed",
                code = Refused,
                refusals = model.Checks.Select(check => new { code = check.Code, subject = check.Subject, detail = check.Detail }),
            }));
            Environment.ExitCode = 1;
            return;
        }
        var bytes = new UTF8Encoding(false).GetBytes(CirculationSerializer.Serialize(model));
        try { GltfExporter.WriteNew(bytes, output); }
        catch (GltfExportException error) { throw new Refusal(error.Code); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw new Refusal("output_io_error", error.GetType().Name); }
        var circulationStatus = model.IsValid ? "valid" : "invalid";
        var reachable = model.Routes.Count(route => route.Reachable);
        var sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        // Without --plan-index the P7-96 line exactly; with it "plan_index" right after "source" (as plan-facade).
        Console.WriteLine(index is { } at
            ? JsonSerializer.Serialize(new
            {
                status = "succeeded",
                kind = Verb,
                scope = "diagnostic",
                persisted = false,
                output,
                source,
                plan_index = at,
                circulation_status = circulationStatus,
                doors = model.Doors.Count,
                routes = model.Routes.Count,
                reachable,
                violations = model.Violations.Count,
                bytes = bytes.LongLength,
                sha256,
            })
            : JsonSerializer.Serialize(new
            {
                status = "succeeded",
                kind = Verb,
                scope = "diagnostic",
                persisted = false,
                output,
                source,
                circulation_status = circulationStatus,
                doors = model.Doors.Count,
                routes = model.Routes.Count,
                reachable,
                violations = model.Violations.Count,
                bytes = bytes.LongLength,
                sha256,
            }));
    }

    // plan-facade's option loop (P7-97) with --plan-index as the only option.
    static int? ParseOptions(string[] args)
    {
        int? planIndex = null;
        for (var at = 4; at < args.Length; at++)
        {
            var name = args[at];
            if (name != "--plan-index") throw new Refusal(OptionUnknown, name);
            if (planIndex is not null) throw new Refusal(OptionDuplicate, name);
            if (at + 1 >= args.Length) throw new Refusal(OptionValueMissing, name);
            var value = args[++at];
            planIndex = Digits.IsMatch(value) && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed : throw new Refusal(PlanIndexInvalid, value);
        }
        return planIndex;
    }

    static string Read(string path)
    {
        try { return BoundedInput.ReadText(path); }
        catch (InputRejectedException error) { throw new Refusal(error.Message); }
    }

    static ProjectBrief ReadBrief(string path)
    {
        var text = Read(path);
        ProjectBrief brief;
        try { brief = BriefParser.Parse(text); }
        catch (BriefException error) { throw new Refusal(BriefInvalid, error.Code + " at " + (error.Field ?? "brief")); }
        if (BriefValidator.Validate(brief).FirstOrDefault(issue => issue.Severity == BriefSeverity.Error) is { } issue)
            throw new Refusal(BriefInvalid, issue.Code + " at " + issue.Field);
        return brief;
    }

    // The plan and brief describe the same programme (see the header).
    static void Match(ProjectBrief brief, SpacePlan plan)
    {
        var name = BriefParser.IsText(brief.Name) ? brief.Name : "";
        if (!string.Equals(plan.BriefName, name, StringComparison.Ordinal))
            throw new Refusal(PlanMismatch, "the plan is of brief '" + plan.BriefName + "', not '" + name + "'");
        foreach (var room in plan.Rooms)
        {
            var match = brief.Rooms.FirstOrDefault(candidate => string.Equals(candidate.Id, room.RoomId, StringComparison.Ordinal));
            if (match is null) throw new Refusal(PlanMismatch, "planned room '" + room.InstanceId + "' has room id '" + room.RoomId + "', which the brief does not have");
            if (!string.Equals(match.Name, room.Name, StringComparison.Ordinal))
                throw new Refusal(PlanMismatch, "planned room '" + room.InstanceId + "' is named '" + room.Name + "', the brief room '" + match.Id + "' '" + match.Name + "'");
        }
    }

    // The shared P7-98 reader (GenerativePlanReader). Without --plan-index: a bare plan as it is, else the first rank-1
    // ranked alternative's plan (P7-96). With it, plan-facade's selection (P7-97): a bare plan is a set of one; in a set the
    // indexed alternative, refused when it carries no plan. The index returned is null without --plan-index.
    static (SpacePlan Plan, string Source, int? Index) ReadPlan(string text, int? planIndex)
    {
        try
        {
            var input = GenerativePlanReader.Read(text, PlanInvalid);
            if (planIndex is not { } index)
            {
                if (input.Plan is { } plan) return (plan, input.Source, null);
                var ranked = input.Alternatives.FirstOrDefault(alternative => alternative.Status == "ranked" && alternative.Rank == 1)
                    ?? throw new Refusal(PlanNone, "no rank-1 ranked alternative");
                return (GenerativePlanReader.Plan(ranked, PlanInvalid), input.Source, null);
            }
            if (input.Plan is { } bare)
            {
                if (index != 0) throw new Refusal(PlanIndexOutOfRange, index.ToString(CultureInfo.InvariantCulture) + " of 1");
                return (bare, input.Source, 0);
            }
            var alternatives = input.Alternatives;
            if (index >= alternatives.Count)
                throw new Refusal(PlanIndexOutOfRange, index.ToString(CultureInfo.InvariantCulture) + " of " + alternatives.Count.ToString(CultureInfo.InvariantCulture));
            var chosen = alternatives[index];
            if (chosen.Plan.ValueKind == JsonValueKind.Null)
                throw new Refusal(PlanNone, "alternatives[" + chosen.Position.ToString(CultureInfo.InvariantCulture) + "] is " + chosen.Status + " and carries no plan");
            return (GenerativePlanReader.Plan(chosen, PlanInvalid), input.Source, chosen.Position);
        }
        catch (GenerativePlanException error) { throw new Refusal(error.Code, error.Detail); }
    }

    static void Fail(string code, string? detail)
    {
        Console.WriteLine(detail is null ? JsonSerializer.Serialize(new { status = "failed", code }) : JsonSerializer.Serialize(new { status = "failed", code, detail }));
        Environment.ExitCode = 1;
    }
}
