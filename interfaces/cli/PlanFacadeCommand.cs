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
//   plan.json    read through BoundedInput, then one of the two canonical shapes the generative verbs write (the reader
//                accepts exactly the serializers' member sets in their order; an unknown, missing or repeated member is
//                refused):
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
    const int MaxDepth = 64;

    static readonly Regex Digits = new(@"\A[0-9]{1,10}\z", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    static readonly string[] SetMembers = ["alternatives_version", "status", "brief", "requested", "weights", "summary", "refusals", "alternatives"];
    static readonly string[] AlternativeMembers = ["index", "seed", "status", "rank", "total", "duplicate_of_index", "criteria", "reasons", "plan"];
    static readonly string[] PlanMembers = ["plan_version", "status", "brief", "seed", "levels", "footprint", "door_width_m", "score", "rooms", "constraints"];
    static readonly string[] FootprintMembers = ["width_m", "depth_m"];
    static readonly string[] RoomMembers = ["instance", "room", "name", "index", "level", "x_m", "y_m", "width_m", "depth_m", "area_m2"];
    static readonly string[] ConstraintMembers = ["code", "subject", "hard", "satisfied", "detail"];

    sealed class Refusal(string code, string? detail = null) : Exception(code)
    {
        public string Code { get; } = code;
        public string? Detail { get; } = detail;
    }

    sealed class Malformed(string path) : Exception(path)
    {
        public string Path { get; } = path;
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

    static (SpacePlan Plan, string Source, int Index) ReadPlan(string text, int? planIndex)
    {
        try
        {
            using var document = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = MaxDepth });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new Malformed("$");
            var first = root.EnumerateObject().Select(member => member.Name).FirstOrDefault();
            if (first == "plan_version")
            {
                var bare = Plan(root, "$");
                if (planIndex is { } asked && asked != 0) throw new Refusal(PlanIndexOutOfRange, asked.ToString(CultureInfo.InvariantCulture) + " of 1");
                return (bare, "plan", 0);
            }
            if (first != "alternatives_version") throw new Malformed("$");
            Members(root, SetMembers, "$");
            if (Int(root.GetProperty("alternatives_version"), "$.alternatives_version") != AlternativeSet.CurrentVersion) throw new Malformed("$.alternatives_version");
            var alternatives = root.GetProperty("alternatives");
            if (alternatives.ValueKind != JsonValueKind.Array) throw new Malformed("$.alternatives");
            var count = 0;
            int? chosen = null;
            JsonElement chosenPlan = default;
            var chosenStatus = "";
            foreach (var alternative in alternatives.EnumerateArray())
            {
                var position = count++;
                var path = "$.alternatives[" + position.ToString(CultureInfo.InvariantCulture) + "]";
                Members(alternative, AlternativeMembers, path);
                var status = Str(alternative.GetProperty("status"), path + ".status");
                var rank = Int(alternative.GetProperty("rank"), path + ".rank");
                var wanted = planIndex is { } asked ? asked == position : status == "ranked" && rank == 1;
                if (chosen is null && wanted) (chosen, chosenPlan, chosenStatus) = (position, alternative.GetProperty("plan"), status);
            }
            if (chosen is not { } index)
            {
                if (planIndex is { } asked) throw new Refusal(PlanIndexOutOfRange, asked.ToString(CultureInfo.InvariantCulture) + " of " + count.ToString(CultureInfo.InvariantCulture));
                throw new Refusal(PlanNone, "no rank-1 ranked alternative");
            }
            if (chosenPlan.ValueKind == JsonValueKind.Null)
                throw new Refusal(PlanNone, "alternatives[" + index.ToString(CultureInfo.InvariantCulture) + "] is " + chosenStatus + " and carries no plan");
            return (Plan(chosenPlan, "$.alternatives[" + index.ToString(CultureInfo.InvariantCulture) + "].plan"), "alternatives", index);
        }
        catch (Malformed error) { throw new Refusal(PlanInvalid, error.Path); }
        catch (JsonException) { throw new Refusal(PlanInvalid, "json"); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or FormatException) { throw new Refusal(PlanInvalid, "json"); }
    }

    static SpacePlan Plan(JsonElement element, string path)
    {
        Members(element, PlanMembers, path);
        if (Int(element.GetProperty("plan_version"), path + ".plan_version") != SpacePlan.CurrentVersion) throw new Malformed(path + ".plan_version");
        var status = Str(element.GetProperty("status"), path + ".status") switch
        {
            "feasible" => SpacePlanStatus.Feasible,
            "infeasible" => SpacePlanStatus.Infeasible,
            _ => throw new Malformed(path + ".status"),
        };
        PlanFootprint? footprint = null;
        var footprintElement = element.GetProperty("footprint");
        if (footprintElement.ValueKind != JsonValueKind.Null)
        {
            Members(footprintElement, FootprintMembers, path + ".footprint");
            footprint = new PlanFootprint(Num(footprintElement.GetProperty("width_m"), path + ".footprint.width_m"), Num(footprintElement.GetProperty("depth_m"), path + ".footprint.depth_m"));
        }
        var rooms = new List<PlannedRoom>();
        var roomArray = element.GetProperty("rooms");
        if (roomArray.ValueKind != JsonValueKind.Array) throw new Malformed(path + ".rooms");
        foreach (var room in roomArray.EnumerateArray())
        {
            var at = path + ".rooms[" + rooms.Count.ToString(CultureInfo.InvariantCulture) + "]";
            Members(room, RoomMembers, at);
            Num(room.GetProperty("area_m2"), at + ".area_m2");
            rooms.Add(new PlannedRoom(Str(room.GetProperty("instance"), at + ".instance"), Str(room.GetProperty("room"), at + ".room"), Str(room.GetProperty("name"), at + ".name"),
                Int(room.GetProperty("index"), at + ".index"), Int(room.GetProperty("level"), at + ".level"),
                new PlanRect(Num(room.GetProperty("x_m"), at + ".x_m"), Num(room.GetProperty("y_m"), at + ".y_m"), Num(room.GetProperty("width_m"), at + ".width_m"), Num(room.GetProperty("depth_m"), at + ".depth_m"))));
        }
        var constraints = new List<PlanConstraint>();
        var constraintArray = element.GetProperty("constraints");
        if (constraintArray.ValueKind != JsonValueKind.Array) throw new Malformed(path + ".constraints");
        foreach (var constraint in constraintArray.EnumerateArray())
        {
            var at = path + ".constraints[" + constraints.Count.ToString(CultureInfo.InvariantCulture) + "]";
            Members(constraint, ConstraintMembers, at);
            constraints.Add(new PlanConstraint(Str(constraint.GetProperty("code"), at + ".code"), Str(constraint.GetProperty("subject"), at + ".subject"),
                Bool(constraint.GetProperty("hard"), at + ".hard"), Bool(constraint.GetProperty("satisfied"), at + ".satisfied"), Str(constraint.GetProperty("detail"), at + ".detail")));
        }
        return new SpacePlan(status, Str(element.GetProperty("brief"), path + ".brief"), Int(element.GetProperty("seed"), path + ".seed"), Int(element.GetProperty("levels"), path + ".levels"),
            footprint, Num(element.GetProperty("door_width_m"), path + ".door_width_m"), rooms, constraints, Num(element.GetProperty("score"), path + ".score"));
    }

    // Exactly the serializer's members, in its order (no unknown, missing or repeated member).
    static void Members(JsonElement element, string[] names, string path)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.EnumerateObject().Select(member => member.Name).SequenceEqual(names, StringComparer.Ordinal))
            throw new Malformed(path);
    }

    static string Str(JsonElement element, string path) => element.ValueKind == JsonValueKind.String ? element.GetString()! : throw new Malformed(path);

    static int Int(JsonElement element, string path) =>
        element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out var value) ? value : throw new Malformed(path);

    static bool Bool(JsonElement element, string path) => element.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => throw new Malformed(path),
    };

    // A null number is the serializer's non-finite value (NaN here); a number must be finite.
    static double Num(JsonElement element, string path)
    {
        if (element.ValueKind == JsonValueKind.Null) return double.NaN;
        return element.ValueKind == JsonValueKind.Number && element.TryGetDouble(out var value) && double.IsFinite(value) ? value : throw new Malformed(path);
    }

    static void Fail(string code, string? detail)
    {
        Console.WriteLine(detail is null ? JsonSerializer.Serialize(new { status = "failed", code }) : JsonSerializer.Serialize(new { status = "failed", code, detail }));
        Environment.ExitCode = 1;
    }
}
