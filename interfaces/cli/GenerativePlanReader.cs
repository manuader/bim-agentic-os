#nullable enable
using System.Globalization;
using System.Text.Json;
using Bim.Generative;

namespace Bim.Cli;

// P7-98 the one plan.json reader of the generative CLI verbs that take a space plan (analyze-circulation P7-96,
// plan-facade P7-97). Behaviour-preserving extraction: every stdout byte, refusal code and detail of both verbs is what
// their own copies of this reader produced (tests/cli/GenerativePlanReaderTests.cs pins it on a matrix of inputs).
//   Read(text, invalidCode)  parses the text once (JsonDocument, MaxDepth 64) and accepts exactly the two canonical
//     shapes the generative verbs write, each with exactly the serializers' member sets in their order (an unknown,
//     missing or repeated member is refused):
//     - a bare space plan (SpacePlanSerializer, plan_version 1; first member "plan_version"): parsed at once and returned
//       as Plan, Source "plan", no alternatives;
//     - an alternatives set (AlternativeSetSerializer, alternatives_version 1; first member "alternatives_version"):
//       every alternative's member set, status (string) and rank (int32) is checked in array order and returned as an
//       Alternative (array position, status, rank, a clone of its plan element, which may be null), Source
//       "alternatives", Plan null. No alternative's plan is parsed here: the verb selects one (rank 1 by default,
//       plan-facade's --plan-index on top) and parses only that one with Plan(alternative, invalidCode).
//     Any other root (not an object, no or another first member) is malformed at "$".
//   Plan(alternative, invalidCode)  parses the selected alternative's plan at "$.alternatives[i].plan" (a null plan is
//     malformed at that path; plan-facade refuses a null plan itself before calling this).
// A malformed input throws GenerativePlanException(invalidCode, detail): detail is the JSON path of the first malformed
// element ("$", "$.alternatives[1].status", "$.rooms[0].x_m", ...), or "json" for text that is not JSON, nests deeper than
// 64, or trips an ArgumentException / InvalidOperationException / FormatException. Numbers are read back bit for bit; a
// null number (the serializer's non-finite) is NaN; area_m2 is derived and only type-checked. The caller passes its own
// code (analyze_circulation_plan_invalid / plan_facade_plan_invalid) and maps the exception to its own refusal.
internal sealed class GenerativePlanException(string code, string detail) : Exception(code)
{
    public string Code { get; } = code;
    public string Detail { get; } = detail;
}

// One alternative of a read alternatives set: its 0-based array position, status and rank, and its (cloned) plan element.
internal sealed record GenerativePlanAlternative(int Position, string Status, int Rank, JsonElement Plan);

// The shape read: Source "plan" with the parsed Plan, or Source "alternatives" with the alternatives in array order.
internal sealed record GenerativePlanInput(string Source, SpacePlan? Plan, IReadOnlyList<GenerativePlanAlternative> Alternatives);

internal static class GenerativePlanReader
{
    public const int MaxDepth = 64;
    public const string PlanSource = "plan";
    public const string AlternativesSource = "alternatives";

    static readonly string[] SetMembers = ["alternatives_version", "status", "brief", "requested", "weights", "summary", "refusals", "alternatives"];
    static readonly string[] AlternativeMembers = ["index", "seed", "status", "rank", "total", "duplicate_of_index", "criteria", "reasons", "plan"];
    static readonly string[] PlanMembers = ["plan_version", "status", "brief", "seed", "levels", "footprint", "door_width_m", "score", "rooms", "constraints"];
    static readonly string[] FootprintMembers = ["width_m", "depth_m"];
    static readonly string[] RoomMembers = ["instance", "room", "name", "index", "level", "x_m", "y_m", "width_m", "depth_m", "area_m2"];
    static readonly string[] ConstraintMembers = ["code", "subject", "hard", "satisfied", "detail"];

    sealed class Malformed(string path) : Exception(path)
    {
        public string Path { get; } = path;
    }

    public static GenerativePlanInput Read(string text, string invalidCode) => Guard(invalidCode, () =>
    {
        using var document = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = MaxDepth });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new Malformed("$");
        var first = root.EnumerateObject().Select(member => member.Name).FirstOrDefault();
        if (first == "plan_version") return new GenerativePlanInput(PlanSource, Parse(root, "$"), []);
        if (first != "alternatives_version") throw new Malformed("$");
        Members(root, SetMembers, "$");
        if (Int(root.GetProperty("alternatives_version"), "$.alternatives_version") != AlternativeSet.CurrentVersion) throw new Malformed("$.alternatives_version");
        var alternatives = root.GetProperty("alternatives");
        if (alternatives.ValueKind != JsonValueKind.Array) throw new Malformed("$.alternatives");
        var read = new List<GenerativePlanAlternative>();
        foreach (var alternative in alternatives.EnumerateArray())
        {
            var path = AlternativePath(read.Count);
            Members(alternative, AlternativeMembers, path);
            var status = Str(alternative.GetProperty("status"), path + ".status");
            var rank = Int(alternative.GetProperty("rank"), path + ".rank");
            read.Add(new GenerativePlanAlternative(read.Count, status, rank, alternative.GetProperty("plan").Clone()));
        }
        return new GenerativePlanInput(AlternativesSource, null, read);
    });

    public static SpacePlan Plan(GenerativePlanAlternative alternative, string invalidCode) =>
        Guard(invalidCode, () => Parse(alternative.Plan, AlternativePath(alternative.Position) + ".plan"));

    static string AlternativePath(int position) => "$.alternatives[" + position.ToString(CultureInfo.InvariantCulture) + "]";

    static T Guard<T>(string invalidCode, Func<T> read)
    {
        try { return read(); }
        catch (Malformed error) { throw new GenerativePlanException(invalidCode, error.Path); }
        catch (JsonException) { throw new GenerativePlanException(invalidCode, "json"); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or FormatException) { throw new GenerativePlanException(invalidCode, "json"); }
    }

    static SpacePlan Parse(JsonElement element, string path)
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
}
