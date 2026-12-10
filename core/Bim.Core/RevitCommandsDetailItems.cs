using System.Globalization;
namespace Bim.Core;

// Detail items (P9-16): text_note.create, detail_line.create and filled_region.create draw in one named view. Same
// envelope (protocol_version 1), schema subset, unit rules, copies-only guard and operation_id receipts as the earlier
// catalogue parts. Vendor-free like every RevitCommands*.cs file; the add-in executor (CommandsExecutorDetailItems.cs)
// consumes these types.
//
// Points are model millimetres. A view seen from above (plans; drafting views and legends in their own coordinates)
// takes [x, y]; any other view (section, elevation, vertical detail) takes [x, y, z], z in the frame of a level's
// project_elevation_mm, and the point is moved straight onto the view's plane. Only Revit knows which one a view is, so
// the client checks what does not depend on it and the add-in repeats the outline checks on the points as the view
// shows them, before it writes.

// Z null: an [x, y] point.
public sealed record DetailPoint(Length X, Length Y, Length? Z);

// View: name, "kind: name" or UniqueId. Type and LineStyle: name or UniqueId, null for the document default.
// Text: line breaks are \n, whatever the request used.
public sealed record TextNoteCreateArgs(string View, DetailPoint Point, string Text, string? Type) : RevitCommandArgs;
// Points in order; Closed adds the line from the last point back to the first (a repeated closing point is already dropped).
public sealed record DetailLineCreateArgs(string View, IReadOnlyList<DetailPoint> Points, bool Closed, string? LineStyle) : RevitCommandArgs;
// Boundary has an implicit closing edge.
public sealed record FilledRegionCreateArgs(string View, IReadOnlyList<DetailPoint> Boundary, string? Type) : RevitCommandArgs;

public static class RevitDetailItemRules
{
    public const int MaxTextLength = 2000;
    // Every detail line is an element of its own, listed in the reply and the stored receipt.
    public const int MaxLines = 100;
    public const int MaxVertices = 256;

    // \r\n and \r become \n: one form to compare with what Revit stores.
    public static string LineBreaks(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    // White space around the text could be dropped by Revit, and a final line break is how it ends a paragraph.
    public static string CheckText(string text, string field)
    {
        var lines = LineBreaks(text);
        if (lines.Trim().Length != lines.Length || lines.Length == 0)
            throw new RevitCommandException(RevitCommandCodes.ArgsInvalid, field, "the text must not be blank or start or end with white space or a line break");
        return lines;
    }

    // points: where the view shows them. Returns them without a repeated closing point. Used by the client for [x, y]
    // points and by the add-in for every view.
    public static IReadOnlyList<(double X, double Y)> CheckLines(IReadOnlyList<(double X, double Y)> points, bool closed, string field)
    {
        if (closed) points = RevitCommandGeometry.CheckBoundary(points, field);
        else RevitSeparatorShaftRules.CheckPolyline(points, field);
        CheckCount(points.Count - (closed ? 0 : 1), MaxLines, "lines", field);
        RevitSeparatorShaftRules.CheckSpan(points, field);
        return points;
    }

    public static IReadOnlyList<(double X, double Y)> CheckRegion(IReadOnlyList<(double X, double Y)> boundary, string field)
    {
        var checkedPoints = RevitCommandGeometry.CheckBoundary(boundary, field);
        CheckCount(checkedPoints.Length, MaxVertices, "distinct vertices", field);
        RevitSeparatorShaftRules.CheckSpan(checkedPoints, field);
        return checkedPoints;
    }

    // [x, y, z] points: the view plane is unknown here, so only what is wrong in every view is refused: too few points
    // and an edge too short in space, which is at least as short on the plane. Returns them without a repeated closing point.
    public static IReadOnlyList<DetailPoint> CheckInSpace(IReadOnlyList<DetailPoint> points, bool closed, int max, string what, string field)
    {
        var open = closed && points.Count >= 2 && Distance(points[0], points[^1]) < RevitCommandGeometry.MinSegmentMm ? points.Take(points.Count - 1).ToArray() : points;
        if (open.Count < (closed ? 3 : 2)) throw new RevitCommandException(RevitCommandCodes.BoundaryTooFewPoints, field, closed ? "at least 3 distinct vertices" : "at least 2 points");
        var edges = closed ? open.Count : open.Count - 1;
        CheckCount(edges, max, what, field);
        for (var i = 0; i < edges; i++)
            if (!(Distance(open[i], open[(i + 1) % open.Count]) >= RevitCommandGeometry.MinSegmentMm))
                throw new RevitCommandException(RevitCommandCodes.BoundaryEdgeTooShort, field + "[" + i.ToString(CultureInfo.InvariantCulture) + "]", "edge shorter than 1.2 mm");
        return open;
    }

    // The schema allows one extra item: the last point of open lines or the repeated first point of a loop.
    static void CheckCount(int count, int max, string what, string field)
    {
        if (count > max) throw new RevitCommandException(RevitCommandCodes.ArgsInvalid, field, "at most " + max.ToString(CultureInfo.InvariantCulture) + " " + what);
    }

    static double Distance(DetailPoint a, DetailPoint b)
    {
        double dx = b.X.Millimetres - a.X.Millimetres, dy = b.Y.Millimetres - a.Y.Millimetres, dz = (b.Z?.Millimetres ?? 0) - (a.Z?.Millimetres ?? 0);
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }
}

// Executor-produced: only Revit knows what kind of view the reference names.
public static class RevitDetailItemCodes
{
    // The view takes no detail items from these commands (3D view, sheet, schedule, view template, dependent view ...).
    public const string ViewNotDetailCapable = "view_cannot_hold_detail_items";
    // [x, y] in a view that is not seen from above, or [x, y, z] in one that is.
    public const string PointNotMapped = "point_not_mapped_in_view";
}

public static partial class RevitCommandCatalogue
{
    public static IReadOnlyList<RevitCommandSpec> DetailItems { get; } = Array.Empty<RevitCommandSpec>();
}
