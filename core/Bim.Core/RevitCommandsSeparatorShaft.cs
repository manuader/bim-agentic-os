using System.Globalization;
using System.Text.Json;
namespace Bim.Core;

// room_separator.create and shaft.create (P9-11): room separation lines along a polyline or closed loop on a level's
// floor plan, and a shaft opening from a closed outline between two levels with offsets. Same envelope
// (protocol_version 1), schema subset, unit rules, copies-only guard and operation_id receipts as the earlier catalogue
// parts. Vendor-free like every RevitCommands*.cs file; the add-in executor (CommandsExecutorSeparatorShaft.cs)
// consumes these types.

// Points in order, in plan; Closed adds the line from the last point back to the first (a repeated closing point is
// already dropped).
public sealed record RoomSeparatorCreateArgs(string Level, IReadOnlyList<Point2> Points, bool Closed) : RevitCommandArgs;
// The shaft runs from BaseLevel + BaseOffset up to TopLevel + TopOffset; Boundary has an implicit closing edge.
public sealed record ShaftCreateArgs(string BaseLevel, string TopLevel, Length BaseOffset, Length TopOffset, IReadOnlyList<Point2> Boundary) : RevitCommandArgs;

public static class RevitSeparatorShaftRules
{
    // Every separation line is an element of its own, listed in the reply and the stored receipt.
    public const int MaxSeparatorLines = 100;
    public const int MaxShaftVertices = 256;

    // Open polyline: lines of at least 1.2 mm that neither cross, touch nor come within 1.2 mm of each other.
    public static void CheckPolyline(IReadOnlyList<(double X, double Y)> points, string field)
    {
        if (points.Count > 3 && RevitCommandGeometry.Distance(points[0].X, points[0].Y, points[^1].X, points[^1].Y) < RevitCommandGeometry.MinSegmentMm)
            throw new RevitCommandException(RevitCommandCodes.BoundarySelfIntersecting, field, "the last point returns to the first one; pass closed true for a loop");
        RevitCommandGeometry.CheckOpenPath(points, field);
    }

    // At most 9144000 mm from corner to corner of the extents, so no single line is longer either.
    public static void CheckSpan(IReadOnlyList<(double X, double Y)> points, string field)
    {
        double width = points.Max(p => p.X) - points.Min(p => p.X), depth = points.Max(p => p.Y) - points.Min(p => p.Y);
        if (!(Math.Sqrt(width * width + depth * depth) <= RevitCommandGeometry.MaxRevitLengthMm))
            throw new RevitCommandException(RevitCommandCodes.LengthInvalid, field, "the points span more than 9144000 mm (Revit's 30000 ft limit)");
    }
}

public static partial class RevitCommandCatalogue
{
    // Built on first use, after every static field of every part exists (the v1 schema helpers are reused).
    static readonly Lazy<IReadOnlyList<RevitCommandSpec>> SeparatorShaftSpecs = new(BuildSeparatorShaft);

    public static IReadOnlyList<RevitCommandSpec> SeparatorShaft => SeparatorShaftSpecs.Value;

    static IReadOnlyList<RevitCommandSpec> BuildSeparatorShaft()
    {
        static string Count(int value) => value.ToString(CultureInfo.InvariantCulture);
        var separator = Fill("""{"type":"object","properties":{"level":@0@,"points":{"type":"array","description":"The separation lines as [x, y] millimetre points in order, at most @2@ lines; each line at least 1.2 mm long; lines must not cross or touch each other (draw a T junction as a second command)","items":@1@,"minItems":2,"maxItems":@3@},"closed":{"type":"boolean","description":"Also draw the line from the last point back to the first, for a loop of at least 3 points (repeating the first point at the end is then allowed); default false"}},"required":["level","points"],"additionalProperties":false}""",
            Reference("Level: name or UniqueId from revit_query_levels; it needs a floor plan view"), Point, Count(RevitSeparatorShaftRules.MaxSeparatorLines), Count(RevitSeparatorShaftRules.MaxSeparatorLines + 1));
        const string Offset = """{"type":"number","description":"@D@ in millimetres; may be negative, at most 9144000 either way; default 0"}""";
        var shaft = Fill("""{"type":"object","properties":{"base_level":@0@,"top_level":@1@,"base_offset_mm":@2@,"top_offset_mm":@3@,"boundary":{"type":"array","description":"Closed outline of at most @5@ distinct [x, y] millimetre vertices; the closing edge is implicit; must not self-intersect","items":@4@,"minItems":3,"maxItems":@6@}},"required":["base_level","top_level","boundary"],"additionalProperties":false}""",
            Reference("Bottom level: name or UniqueId from revit_query_levels"), Reference("Top level, above the bottom level: name or UniqueId from revit_query_levels"),
            Offset.Replace("@D@", "Bottom of the shaft above the base level; negative to also cut the floor of the base level", StringComparison.Ordinal),
            Offset.Replace("@D@", "Top of the shaft above the top level", StringComparison.Ordinal),
            Point, Count(RevitSeparatorShaftRules.MaxShaftVertices), Count(RevitSeparatorShaftRules.MaxShaftVertices + 1));
        return new[]
        {
            new RevitCommandSpec("room_separator.create", true, "Draw room separation lines along a polyline or closed loop in millimetres on a level, in its floor plan view, to bound rooms where there is no wall. Allowed only on enabled test copies.", separator, BindRoomSeparator),
            new RevitCommandSpec("shaft.create", true, "Create a shaft opening from a closed, non-self-intersecting outline in millimetres between a base and a top level, with optional offsets; it cuts every floor, roof and ceiling it passes through. Allowed only on enabled test copies.", shaft, BindShaft),
        };
    }

    static RevitCommandArgs BindRoomSeparator(JsonElement args)
    {
        var points = OutlinePoints(args, "points");
        var closed = args.TryGetProperty("closed", out var flag) && flag.GetBoolean();
        if (closed) points = RevitCommandGeometry.CheckBoundary(points, "args.points");
        else RevitSeparatorShaftRules.CheckPolyline(points, "args.points");
        // The schema allows one extra item: the last point of an open polyline or the repeated first point of a loop.
        if (closed && points.Count > RevitSeparatorShaftRules.MaxSeparatorLines)
            throw new RevitCommandException(RevitCommandCodes.ArgsInvalid, "args.points", "at most " + RevitSeparatorShaftRules.MaxSeparatorLines + " lines");
        RevitSeparatorShaftRules.CheckSpan(points, "args.points");
        return new RoomSeparatorCreateArgs(args.GetProperty("level").GetString()!, points.Select(ToPoint).ToArray(), closed);
    }

    static RevitCommandArgs BindShaft(JsonElement args)
    {
        var baseLevel = args.GetProperty("base_level").GetString()!;
        var topLevel = args.GetProperty("top_level").GetString()!;
        if (string.Equals(baseLevel, topLevel, StringComparison.Ordinal)) throw new RevitCommandException(RevitCommandCodes.LevelsNotDistinct, "args.top_level", "base_level and top_level must name different levels");
        var baseOffset = OptionalOffset(args, "base_offset_mm");
        var topOffset = OptionalOffset(args, "top_offset_mm");
        var boundary = RevitCommandGeometry.CheckBoundary(OutlinePoints(args, "boundary"), "args.boundary");
        if (boundary.Length > RevitSeparatorShaftRules.MaxShaftVertices)
            throw new RevitCommandException(RevitCommandCodes.ArgsInvalid, "args.boundary", "at most " + RevitSeparatorShaftRules.MaxShaftVertices + " distinct vertices");
        RevitSeparatorShaftRules.CheckSpan(boundary, "args.boundary");
        return new ShaftCreateArgs(baseLevel, topLevel, baseOffset, topOffset, boundary.Select(ToPoint).ToArray());
    }
}
