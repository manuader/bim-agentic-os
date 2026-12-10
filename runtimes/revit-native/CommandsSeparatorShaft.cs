using Bim.Core;
using System.Globalization;
using System.Text;
using System.Text.Json;
namespace Bim.Revit;

// room_separator.create and shaft.create (P9-11): plan view choice, shaft height, readback checks and readback JSON, in
// millimetres. Autodesk-free on purpose: tests/revit-commands source-links this file. CommandsExecutorSeparatorShaft.cs
// reads the Revit facts.

// A plan view of the document; LevelUid is the level it was made from (null when it has none). IsDependent: it has a
// primary view.
public sealed record PlanViewCandidate(string UniqueId, string Name, string ViewType, bool IsTemplate, string? LevelUid, bool IsDependent = false);
// One straight line as Revit holds it; Category is the BuiltInCategory name, Z the two end heights in model millimetres.
public sealed record ObservedSeparatorLine(string UniqueId, string? Category, bool Straight, PlanPoint Start, double StartZ, PlanPoint End, double EndZ);
// Nullable values are parameters that could not be read. HeightMm: Unconnected Height, which Revit computes for a shaft
// constrained to a top level.
public sealed record ObservedShaft(string UniqueId, string? Category, string? HostUid, string? BaseLevelUid, string? TopLevelUid, double? BaseOffsetMm, double? TopOffsetMm, double? HeightMm, IReadOnlyList<(PlanPoint Start, PlanPoint End)> Edges);

public static class CommandRulesSeparatorShaft
{
    public const string SeparatorCategory = "OST_RoomSeparationLines";
    public const string ShaftCategory = "OST_ShaftOpening";

    // NewRoomBoundaryLines (and an elevation marker, P9-14) needs a view: the level's floor plan, the first by name so a
    // retry picks the same one, and a dependent view (which may be cropped to a part of the level) only when there is no other. Revit gives new separation lines that view's phase.
    public static int PickPlan(IReadOnlyList<PlanViewCandidate> views, string levelUid)
    {
        var plans = Enumerable.Range(0, views.Count).Where(i => views[i] is { ViewType: "FloorPlan", IsTemplate: false } && views[i].LevelUid == levelUid)
            .OrderBy(i => views[i].IsDependent).ThenBy(i => views[i].Name, StringComparer.Ordinal).ThenBy(i => views[i].UniqueId, StringComparer.Ordinal).ToArray();
        return plans.Length > 0 ? plans[0] : throw new RevitCommandException(RevitCommandCodes.ReferenceNotFound, "args.level", "this level has no floor plan view; create one with view.create_plan");
    }

    // After level resolution (two references may name one level). Elevations are project elevations in millimetres.
    public static double ShaftHeightMm(string baseUid, double baseElevationMm, double baseOffsetMm, string topUid, double topElevationMm, double topOffsetMm)
    {
        if (string.Equals(baseUid, topUid, StringComparison.OrdinalIgnoreCase)) throw new RevitCommandException(RevitCommandCodes.LevelsNotDistinct, "args.top_level", "base_level and top_level resolve to the same level");
        if (!(topElevationMm - baseElevationMm >= RevitCommandGeometry.MinSegmentMm)) throw new RevitCommandException(RevitCommandCodes.LevelsNotDistinct, "args.top_level", "the top level must be above the base level");
        var height = topElevationMm + topOffsetMm - (baseElevationMm + baseOffsetMm);
        if (!(height >= RevitCommandGeometry.MinSegmentMm)) throw new RevitCommandException(RevitCommandCodes.LengthInvalid, "args.top_offset_mm", "the offsets leave the shaft's top (top level plus top offset) less than 1.2 mm above its bottom (base level plus base offset)");
        if (height > RevitCommandGeometry.MaxRevitLengthMm) throw new RevitCommandException(RevitCommandCodes.LengthInvalid, "args.top_offset_mm", "shaft taller than 9144000 mm (Revit's 30000 ft limit)");
        return height;
    }

    // The requested lines in order: point i to point i + 1, then the closing one when closed.
    public static IReadOnlyList<(PlanPoint Start, PlanPoint End)> Lines(IReadOnlyList<Point2> points, bool closed) =>
        Enumerable.Range(0, closed ? points.Count : points.Count - 1).Select(i => (At(points[i]), At(points[(i + 1) % points.Count]))).ToArray();

    static PlanPoint At(Point2 point) => new(point.X.Millimetres, point.Y.Millimetres);

    // The four edges of the axis-aligned rectangle between two opposite corners (Opening.BoundaryRect).
    public static IReadOnlyList<(PlanPoint Start, PlanPoint End)> RectangleEdges(PlanPoint a, PlanPoint b)
    {
        PlanPoint p = new(b.X, a.Y), q = new(a.X, b.Y);
        return new[] { (a, p), (p, b), (b, q), (q, a) };
    }

    // For each observed line the requested line it lies on (same end points, either direction); every requested line must
    // be covered exactly once, else a plain-English mismatch. Revit's order is not trusted.
    public static (int[]? Indices, string? Mismatch) Match(IReadOnlyList<(PlanPoint Start, PlanPoint End)> requested, IReadOnlyList<(PlanPoint Start, PlanPoint End)> observed, string what)
    {
        if (observed.Count != requested.Count) return (null, what + " has " + observed.Count + " lines, expected " + requested.Count);
        var indices = new int[observed.Count];
        var taken = new HashSet<int>();
        for (var k = 0; k < observed.Count; k++)
        {
            var (start, end) = observed[k];
            var index = -1;
            for (var i = 0; i < requested.Count && index < 0; i++)
            {
                var (a, b) = requested[i];
                if ((CommandGeometry.Near(start, a) && CommandGeometry.Near(end, b)) || (CommandGeometry.Near(start, b) && CommandGeometry.Near(end, a))) index = i;
            }
            var name = what + " line from (" + F(start) + ") to (" + F(end) + ")";
            if (index < 0) return (null, name + " matches no requested line");
            if (!taken.Add(index)) return (null, name + " repeats requested line " + index);
            indices[k] = index;
        }
        return (indices, null);
    }

    static string F(PlanPoint point) => point.X.ToString("R", CultureInfo.InvariantCulture) + ", " + point.Y.ToString("R", CultureInfo.InvariantCulture);
}

// Each check returns null when the readback matches, else a plain-English mismatch; the executor then rolls the whole
// transaction group back and answers transaction_failed with that text.
public static class CommandReadbackSeparatorShaft
{
    static string F(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    public static string? Separator(RoomSeparatorCreateArgs args, double levelElevationMm, IReadOnlyList<ObservedSeparatorLine> observed)
    {
        foreach (var line in observed)
        {
            if (line.Category != CommandRulesSeparatorShaft.SeparatorCategory) return "a created line has category " + (line.Category ?? "none") + ", expected " + CommandRulesSeparatorShaft.SeparatorCategory;
            if (!line.Straight) return "a created room separator is not a straight line";
            if (!CommandGeometry.Near(line.StartZ, levelElevationMm) || !CommandGeometry.Near(line.EndZ, levelElevationMm))
                return "a room separator is at height " + F(line.StartZ) + " to " + F(line.EndZ) + " mm, expected the level at " + F(levelElevationMm);
        }
        return CommandRulesSeparatorShaft.Match(CommandRulesSeparatorShaft.Lines(args.Points, args.Closed), Ends(observed), "room separator").Mismatch;
    }

    static (PlanPoint Start, PlanPoint End)[] Ends(IReadOnlyList<ObservedSeparatorLine> lines) => lines.Select(line => (line.Start, line.End)).ToArray();

    public static string? Shaft(string baseLevelUid, string topLevelUid, double heightMm, ShaftCreateArgs args, ObservedShaft observed)
    {
        if (observed.Category != CommandRulesSeparatorShaft.ShaftCategory) return "the opening has category " + (observed.Category ?? "none") + ", expected " + CommandRulesSeparatorShaft.ShaftCategory;
        if (observed.HostUid is { } host) return "the opening is hosted by " + host + ", expected a shaft without a host";
        if (observed.BaseLevelUid != baseLevelUid) return "shaft base level is " + (observed.BaseLevelUid ?? "unreadable") + ", expected " + baseLevelUid;
        if (observed.TopLevelUid != topLevelUid) return "shaft top level is " + (observed.TopLevelUid ?? "unreadable") + ", expected " + topLevelUid;
        if (observed.BaseOffsetMm is not { } bottom || !CommandGeometry.Near(bottom, args.BaseOffset.Millimetres)) return "shaft base offset is " + Text(observed.BaseOffsetMm) + " mm, expected " + F(args.BaseOffset.Millimetres);
        if (observed.TopOffsetMm is not { } top || !CommandGeometry.Near(top, args.TopOffset.Millimetres)) return "shaft top offset is " + Text(observed.TopOffsetMm) + " mm, expected " + F(args.TopOffset.Millimetres);
        // Computed by Revit from levels and offsets; only reported when a shaft does not carry it.
        if (observed.HeightMm is { } height && !CommandGeometry.Near(height, heightMm)) return "shaft height is " + F(height) + " mm, expected " + F(heightMm);
        return CommandRulesSeparatorShaft.Match(CommandRulesSeparatorShaft.Lines(args.Boundary, closed: true), observed.Edges, "shaft outline").Mismatch;
    }

    static string Text(double? value) => value is { } number ? F(number) : "unreadable";

    // ---- Readback JSON (snake_case, millimetres) ----
    static string Json(Action<Utf8JsonWriter> write)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer)) write(writer);
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    static void Number(Utf8JsonWriter writer, string name, double? value)
    {
        if (value is { } number && double.IsFinite(number)) writer.WriteNumber(name, number); else writer.WriteNull(name);
    }

    static void Point(Utf8JsonWriter writer, string name, PlanPoint point)
    {
        writer.WriteStartArray(name);
        writer.WriteNumberValue(point.X);
        writer.WriteNumberValue(point.Y);
        writer.WriteEndArray();
    }

    // After a passed check: the lines in request order, as read from Revit.
    public static string SeparatorJson(RoomSeparatorCreateArgs args, string levelUid, string planViewUid, IReadOnlyList<ObservedSeparatorLine> observed) => Json(writer =>
    {
        var ends = Ends(observed);
        var indices = CommandRulesSeparatorShaft.Match(CommandRulesSeparatorShaft.Lines(args.Points, args.Closed), ends, "room separator").Indices ?? Enumerable.Range(0, observed.Count).ToArray();
        writer.WriteStartObject();
        writer.WriteStartObject("room_separator");
        writer.WriteString("level_unique_id", levelUid);
        Number(writer, "elevation_mm", observed.Count > 0 ? observed[0].StartZ : null);
        writer.WriteString("plan_view_unique_id", planViewUid);
        writer.WriteBoolean("closed", args.Closed);
        Number(writer, "length_mm", ends.Sum(line => RevitCommandGeometry.Distance(line.Start.X, line.Start.Y, line.End.X, line.End.Y)));
        writer.WriteStartArray("lines");
        foreach (var k in Enumerable.Range(0, observed.Count).OrderBy(i => indices[i]))
        {
            writer.WriteStartObject();
            writer.WriteString("unique_id", observed[k].UniqueId);
            Point(writer, "start", observed[k].Start);
            Point(writer, "end", observed[k].End);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.WriteEndObject();
    });

    // area_mm2: the requested outline's plan area; the check has matched every edge of it.
    public static string ShaftJson(ShaftCreateArgs args, ObservedShaft shaft) => Json(writer =>
    {
        writer.WriteStartObject();
        writer.WriteStartObject("shaft");
        writer.WriteString("unique_id", shaft.UniqueId);
        writer.WriteString("base_level_unique_id", shaft.BaseLevelUid);
        writer.WriteString("top_level_unique_id", shaft.TopLevelUid);
        Number(writer, "base_offset_mm", shaft.BaseOffsetMm);
        Number(writer, "top_offset_mm", shaft.TopOffsetMm);
        Number(writer, "height_mm", shaft.HeightMm);
        Number(writer, "area_mm2", CommandGeometry.PolygonAreaMm2(args.Boundary));
        writer.WriteStartArray("edges");
        foreach (var edge in shaft.Edges)
        {
            writer.WriteStartObject();
            Point(writer, "start", edge.Start);
            Point(writer, "end", edge.End);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.WriteEndObject();
    });
}
