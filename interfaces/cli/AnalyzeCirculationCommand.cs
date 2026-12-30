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
//   plan.json    read through BoundedInput, then one of the two canonical shapes the generative verbs write (no core
//                reader exists; the reader below accepts exactly the serializers' member sets in their order, so an
//                unknown, missing or repeated member is refused):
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
    const int MaxDepth = 64;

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

    static (SpacePlan Plan, string Source) ReadPlan(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = MaxDepth });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new Malformed("$");
            var first = root.EnumerateObject().Select(member => member.Name).FirstOrDefault();
            if (first == "plan_version") return (Plan(root, "$"), "plan");
            if (first != "alternatives_version") throw new Malformed("$");
            Members(root, SetMembers, "$");
            if (Int(root.GetProperty("alternatives_version"), "$.alternatives_version") != AlternativeSet.CurrentVersion) throw new Malformed("$.alternatives_version");
            var alternatives = root.GetProperty("alternatives");
            if (alternatives.ValueKind != JsonValueKind.Array) throw new Malformed("$.alternatives");
            var index = 0;
            JsonElement? chosen = null;
            string? chosenPath = null;
            foreach (var alternative in alternatives.EnumerateArray())
            {
                var path = "$.alternatives[" + index++ + "]";
                Members(alternative, AlternativeMembers, path);
                var status = Str(alternative.GetProperty("status"), path + ".status");
                var rank = Int(alternative.GetProperty("rank"), path + ".rank");
                if (chosen is null && status == "ranked" && rank == 1) (chosen, chosenPath) = (alternative.GetProperty("plan"), path + ".plan");
            }
            if (chosen is not { } plan) throw new Refusal(PlanNone, "no rank-1 ranked alternative");
            return (Plan(plan, chosenPath!), "alternatives");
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
            var at = path + ".rooms[" + rooms.Count + "]";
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
            var at = path + ".constraints[" + constraints.Count + "]";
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
