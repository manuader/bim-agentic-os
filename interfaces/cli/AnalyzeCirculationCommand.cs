#nullable enable
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Bim.Core;
using Bim.Generative;
using Bim.Gltf;

namespace Bim.Cli;

// P7-96 `analyze-circulation brief.json plan.json output.json`: the circulation model (CirculationAnalyzer.Analyze with
// the default CirculationOptions) of one space plan of a P6-03 project brief, written as the canonical
// CirculationSerializer JSON to a NEW file (UTF-8, no BOM, exactly the serializer's string). Diagnostic only: nothing is
// persisted to a project store, no BIM-IR is produced, the inputs are only read.
//   brief.json   read through BoundedInput (8 MiB, input_* codes), BriefParser.Parse (strict), no BriefValidator error;
//                a site is not required (the analyzer falls back to the plan footprint for the lot).
//   plan.json    read through BoundedInput, then one of the two canonical shapes the generative verbs write, read by the
//                shared GenerativePlanReader (P7-98, also plan-facade's; it accepts exactly the serializers' member sets in
//                their order, so an unknown, missing or repeated member is refused):
//                - an alternatives set (AlternativeSetSerializer, alternatives_version 1, as plan-layouts writes): the
//                  plan of its rank-1 alternative (status "ranked", rank 1) is analysed; none is analyze_circulation_plan_none;
//                - a bare space plan (SpacePlanSerializer, plan_version 1).
//                Numbers are read back bit for bit (shortest round-trip); a null number (the serializer's non-finite)
//                is NaN, which the analyzer refuses where it matters. area_m2 is derived and only type-checked.
//   output.json  GltfExportCommand.OutputProblem with .json, checked before any input is read; created exclusively by
//                GltfExporter.WriteNew (removed again if the write fails).
// Plan and brief must match: the plan's brief name is the brief's name (the AlternativeRanker name: "" for a name that
// is not text), and every planned room's room id is a brief room id with the same name; otherwise
// analyze_circulation_plan_mismatch (detail: the first difference). A Refused model (an infeasible plan, overlapping
// rooms, a non-finite rectangle, no lot, ...) is not written: analyze_circulation_refused with "refusals":[{"code",
// "subject","detail"}], the analyzer's checks in model order (codes circulation_plan_invalid / circulation_options_invalid).
// A Valid or Invalid model is a written result (exit 0).
// Success, exit 0, one line: {"status":"succeeded","kind":"analyze-circulation","scope":"diagnostic","persisted":false,
//   "output":path,"source":"alternatives"|"plan","circulation_status":"valid"|"invalid","doors":n,"routes":n,
//   "reachable":n,"violations":n,"bytes":b,"sha256":lower-case hex of the written bytes}.
// Failures, exit 1, one line {"status":"failed","code"[,"detail"]}, nothing written, first failure in this precedence:
//   analyze_circulation_usage (not exactly three non-empty, non "--" arguments; detail: the usage), output_*, input_*
//   (brief), analyze_circulation_brief_invalid (detail "<code> at <field>"), input_* (plan),
//   analyze_circulation_plan_invalid (detail: the JSON path), analyze_circulation_plan_none,
//   analyze_circulation_plan_mismatch, analyze_circulation_refused, output_exists / output_io_error at the write,
//   analyze_circulation_internal_error (IntentPlan.Internal; type and message on stderr).
internal static class AnalyzeCirculationCommand
{
    public const string Verb = "analyze-circulation";
    public const string Usage = "usage: analyze-circulation brief.json plan.json output.json (plan.json: a plan-layouts alternatives set, whose rank-1 plan is analysed, or a space plan)";
    public const string UsageCode = "analyze_circulation_usage";
    public const string BriefInvalid = "analyze_circulation_brief_invalid";
    public const string PlanInvalid = "analyze_circulation_plan_invalid";
    public const string PlanNone = "analyze_circulation_plan_none";
    public const string PlanMismatch = "analyze_circulation_plan_mismatch";
    public const string Refused = "analyze_circulation_refused";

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
        if (args.Length != 4 || args.Skip(1).Any(arg => arg.Length == 0 || arg.StartsWith("--", StringComparison.Ordinal)))
            throw new Refusal(UsageCode, Usage);
        var (briefPath, planPath, output) = (args[1], args[2], args[3]);
        if (GltfExportCommand.OutputProblem(output, [".json"], out _) is string badOutput) throw new Refusal(badOutput);

        var brief = ReadBrief(briefPath);
        var (plan, source) = ReadPlan(Read(planPath));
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
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            status = "succeeded",
            kind = Verb,
            scope = "diagnostic",
            persisted = false,
            output,
            source,
            circulation_status = model.IsValid ? "valid" : "invalid",
            doors = model.Doors.Count,
            routes = model.Routes.Count,
            reachable = model.Routes.Count(route => route.Reachable),
            violations = model.Violations.Count,
            bytes = bytes.LongLength,
            sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
        }));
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

    // The shared P7-98 reader (GenerativePlanReader): a bare plan as it is, else the first rank-1 ranked alternative's plan.
    static (SpacePlan Plan, string Source) ReadPlan(string text)
    {
        try
        {
            var input = GenerativePlanReader.Read(text, PlanInvalid);
            if (input.Plan is { } bare) return (bare, input.Source);
            var chosen = input.Alternatives.FirstOrDefault(alternative => alternative.Status == "ranked" && alternative.Rank == 1)
                ?? throw new Refusal(PlanNone, "no rank-1 ranked alternative");
            return (GenerativePlanReader.Plan(chosen, PlanInvalid), input.Source);
        }
        catch (GenerativePlanException error) { throw new Refusal(error.Code, error.Detail); }
    }

    static void Fail(string code, string? detail)
    {
        Console.WriteLine(detail is null ? JsonSerializer.Serialize(new { status = "failed", code }) : JsonSerializer.Serialize(new { status = "failed", code, detail }));
        Environment.ExitCode = 1;
    }
}
