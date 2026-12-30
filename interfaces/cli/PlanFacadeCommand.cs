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

// P7-97 `plan-facade brief.json plan.json output.json --pack id [--plan-index i]`: the facade layout (FacadePlanner.Place
// with the default FacadeOptions and no parameter overrides) of one space plan for the illumination / ventilation ratio
// rules of a code skill pack, written as the canonical FacadeSerializer JSON to a NEW file (UTF-8, no BOM, exactly the
// serializer's string). Diagnostic only: nothing is persisted to a project store, no BIM-IR is produced, the inputs are
// only read. The plan input is taken exactly as analyze-circulation (P7-96) takes it, brief included:
//   brief.json   read through BoundedInput (8 MiB, input_* codes), BriefParser.Parse (strict), no BriefValidator error.
//                FacadePlanner does not read the brief; it is required so the plan is checked against its programme.
//   plan.json    read through BoundedInput, then one of the two canonical shapes the generative verbs write, read by the
//                shared GenerativePlanReader (P7-98, also analyze-circulation's; it accepts exactly the serializers' member
//                sets in their order; an unknown, missing or repeated member is refused):
//                - an alternatives set (AlternativeSetSerializer, alternatives_version 1, as plan-layouts writes): without
//                  --plan-index the plan of its rank-1 alternative (status "ranked", rank 1; none is plan_facade_plan_none),
//                  with --plan-index i the plan of alternatives[i] (0-based array position; i >= the count is
//                  plan_facade_plan_index_out_of_range; a duplicate or infeasible alternative is written with a null plan,
//                  so selecting one is plan_facade_plan_none, detail "alternatives[i] is <status> and carries no plan");
//                - a bare space plan (SpacePlanSerializer, plan_version 1), a set of one: --plan-index may only be 0.
//                Numbers are read back bit for bit; a null number (the serializer's non-finite) is NaN. area_m2 is derived
//                and only type-checked.
//   output.json  GltfExportCommand.OutputProblem with .json, checked before any input is read; created exclusively by
//                GltfExporter.WriteNew (removed again if the write fails).
//   --pack id    required; a SkillParser.IsId pack id, loaded by SkillPackLookup.Load(id, packageFirst: true) (the release
//                package's skills/, else the repository's), as generate-prototypes and plan-layouts --pack load it.
//   --plan-index i  optional; decimal digits only, an int32 >= 0.
// Plan and brief must match (as analyze-circulation): the plan's brief name is the brief's name ("" for a name that is not
// text), and every planned room's room id is a brief room id with the same name; otherwise plan_facade_plan_mismatch.
// A Refused layout (an infeasible plan or one without rooms, overlapping or non-finite rooms, a pack that does not resolve
// on its own) is not written: plan_facade_refused with "refusals":[{"code","subject","detail"}], FacadePlanner's checks in
// layout order (facade_plan_invalid / facade_pack_invalid / ...). A Complete or Incomplete layout is a written result (exit 0).
// Success, exit 0, one line: {"status":"succeeded","kind":"plan-facade","scope":"diagnostic","persisted":false,
//   "output":path,"source":"alternatives"|"plan","plan_index":i,"pack":id,"facade_status":"complete"|"incomplete",
//   "rooms":n,"windows":n,"failed_rooms":n,"bytes":b,"sha256":lower-case hex of the written bytes}.
// Failures, exit 1, one line {"status":"failed","code"[,"detail"]}, nothing written, first failure in this precedence:
//   plan_facade_usage (fewer than three positional arguments, or one empty or starting with "--"; detail: the usage),
//   options in argument order: plan_facade_option_unknown, plan_facade_option_duplicate, plan_facade_option_value_missing
//   (detail: the option), plan_facade_pack_id_invalid / plan_facade_plan_index_invalid (detail: the value);
//   plan_facade_pack_required (no --pack), output_*, input_* (brief), plan_facade_brief_invalid (detail "<code> at <field>"),
//   input_* (plan), plan_facade_plan_invalid (detail: the JSON path), plan_facade_plan_none,
//   plan_facade_plan_index_out_of_range (detail "<i> of <count>"), plan_facade_plan_mismatch,
//   plan_facade_pack_repository_not_found, plan_facade_pack_unavailable (detail: the manifest's input_* code, e.g.
//   input_not_found for an unknown pack), plan_facade_pack_invalid (detail: the SkillCodes code, or "id"),
//   plan_facade_refused, output_exists / output_io_error at the write, plan_facade_internal_error (IntentPlan.Internal;
//   type and message on stderr).
internal static class PlanFacadeCommand
{
    public const string Verb = "plan-facade";
    public const string Usage = "usage: plan-facade brief.json plan.json output.json --pack id [--plan-index i] (plan.json: a plan-layouts alternatives set, "
        + "whose rank-1 plan or alternatives[i] is used, or a space plan)";
    public const string UsageCode = "plan_facade_usage";
    public const string OptionUnknown = "plan_facade_option_unknown";
    public const string OptionDuplicate = "plan_facade_option_duplicate";
    public const string OptionValueMissing = "plan_facade_option_value_missing";
    public const string PackIdInvalid = "plan_facade_pack_id_invalid";
    public const string PlanIndexInvalid = "plan_facade_plan_index_invalid";
    public const string PackRequired = "plan_facade_pack_required";
    public const string BriefInvalid = "plan_facade_brief_invalid";
    public const string PlanInvalid = "plan_facade_plan_invalid";
    public const string PlanNone = "plan_facade_plan_none";
    public const string PlanIndexOutOfRange = "plan_facade_plan_index_out_of_range";
    public const string PlanMismatch = "plan_facade_plan_mismatch";
    public const string PackRepositoryNotFound = "plan_facade_pack_repository_not_found";
    public const string PackUnavailable = "plan_facade_pack_unavailable";
    public const string PackInvalid = "plan_facade_pack_invalid";
    public const string Refused = "plan_facade_refused";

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
        var (packId, planIndex) = ParseOptions(args);
        if (packId is null) throw new Refusal(PackRequired);
        if (GltfExportCommand.OutputProblem(output, [".json"], out _) is string badOutput) throw new Refusal(badOutput);

        var brief = ReadBrief(briefPath);
        var (plan, source, index) = ReadPlan(Read(planPath), planIndex);
        Match(brief, plan);
        var pack = LoadPack(packId);

        var layout = FacadePlanner.Place(plan, pack);
        if (layout.Status == FacadeStatus.Refused)
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                status = "failed",
                code = Refused,
                refusals = layout.Checks.Select(check => new { code = check.Code, subject = check.Subject, detail = check.Detail }),
            }));
            Environment.ExitCode = 1;
            return;
        }
        var bytes = new UTF8Encoding(false).GetBytes(FacadeSerializer.Serialize(layout));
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
            plan_index = index,
            pack = pack.Id,
            facade_status = layout.IsComplete ? "complete" : "incomplete",
            rooms = layout.Rooms.Count,
            windows = layout.Windows.Count,
            failed_rooms = layout.Rooms.Count(room => room.Status == FacadeRoomStatus.Failed),
            bytes = bytes.LongLength,
            sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
        }));
    }

    static (string? Pack, int? PlanIndex) ParseOptions(string[] args)
    {
        string? pack = null;
        int? planIndex = null;
        for (var at = 4; at < args.Length; at++)
        {
            var name = args[at];
            if (name is not ("--pack" or "--plan-index")) throw new Refusal(OptionUnknown, name);
            if (name == "--pack" ? pack is not null : planIndex is not null) throw new Refusal(OptionDuplicate, name);
            if (at + 1 >= args.Length) throw new Refusal(OptionValueMissing, name);
            var value = args[++at];
            if (name == "--pack") pack = SkillParser.IsId(value) ? value : throw new Refusal(PackIdInvalid, value);
            else planIndex = Digits.IsMatch(value) && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed : throw new Refusal(PlanIndexInvalid, value);
        }
        return (pack, planIndex);
    }

    static SkillManifest LoadPack(string packId)
    {
        try { return SkillPackLookup.Load(packId, packageFirst: true); }
        catch (SkillPackException error)
        {
            throw error.Problem switch
            {
                SkillPackProblem.RepositoryNotFound => new Refusal(PackRepositoryNotFound),
                SkillPackProblem.Unavailable => new Refusal(PackUnavailable, error.Detail),
                _ => new Refusal(PackInvalid, error.Detail),
            };
        }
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

    // The shared P7-98 reader (GenerativePlanReader), with --plan-index on top: a bare plan is a set of one; in a set the
    // indexed alternative (or, without --plan-index, the first rank-1 ranked one), refused when it carries no plan.
    static (SpacePlan Plan, string Source, int Index) ReadPlan(string text, int? planIndex)
    {
        try
        {
            var input = GenerativePlanReader.Read(text, PlanInvalid);
            if (input.Plan is { } bare)
            {
                if (planIndex is { } asked && asked != 0) throw new Refusal(PlanIndexOutOfRange, asked.ToString(CultureInfo.InvariantCulture) + " of 1");
                return (bare, input.Source, 0);
            }
            var alternatives = input.Alternatives;
            var chosen = planIndex is { } index
                ? index < alternatives.Count ? alternatives[index] : null
                : alternatives.FirstOrDefault(alternative => alternative.Status == "ranked" && alternative.Rank == 1);
            if (chosen is null)
            {
                if (planIndex is { } asked) throw new Refusal(PlanIndexOutOfRange, asked.ToString(CultureInfo.InvariantCulture) + " of " + alternatives.Count.ToString(CultureInfo.InvariantCulture));
                throw new Refusal(PlanNone, "no rank-1 ranked alternative");
            }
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
