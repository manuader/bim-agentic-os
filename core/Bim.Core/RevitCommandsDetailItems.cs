using System.Globalization;
using System.Text.Json;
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
    // A filled region vertex this close to the line through its two neighbours is refused: Revit may merge the two edges,
    // and the readback, at 0.5 mm, could not tell.
    public const double CollinearToleranceMm = 0.5;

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
        var n = checkedPoints.Length;
        for (var i = 0; i < n; i++)
        {
            var (a, b, c) = (checkedPoints[(i + n - 1) % n], checkedPoints[i], checkedPoints[(i + 1) % n]);
            double cx = c.X - a.X, cy = c.Y - a.Y, bx = b.X - a.X, by = b.Y - a.Y;
            if (Math.Abs(cx * by - cy * bx) / Math.Sqrt(cx * cx + cy * cy) <= CollinearToleranceMm)
                throw new RevitCommandException(RevitCommandCodes.BoundaryCollinearVertices, field + "[" + i.ToString(CultureInfo.InvariantCulture) + "]", "the vertex lies on the line through its two neighbours (within 0.5 mm); leave it out");
        }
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
    // Built on first use, after every static field of every part exists (the v1 schema helpers are reused).
    static readonly Lazy<IReadOnlyList<RevitCommandSpec>> DetailItemSpecs = new(BuildDetailItems);

    public static IReadOnlyList<RevitCommandSpec> DetailItems => DetailItemSpecs.Value;

    static IReadOnlyList<RevitCommandSpec> BuildDetailItems()
    {
        const string ViewPoint = """{"type":"array","description":"[x, y] in a plan, drafting view or legend; [x, y, z] in a section, elevation or vertical detail view; millimetres","items":{"type":"number"},"minItems":2,"maxItems":3}""";
        const string Mapping = "Points are model millimetres: [x, y] in a plan (a drafting view or legend uses its own coordinates), [x, y, z] in a section, elevation or vertical detail view (z as a level's project elevation), moved straight onto the view's plane. ";
        static string Count(int value) => value.ToString(CultureInfo.InvariantCulture);
        var view = Reference("View to draw in: name, kind: name (for example section: Corte A) or UniqueId; plans, sections, elevations, detail and drafting views and legends; not 3D views, sheets, schedules, view templates or dependent views");
        var text = Fill("""{"type":"object","properties":{"view":@0@,"point":@1@,"text":{"type":"string","description":"The text, 1 to @2@ characters; \\n starts a new line; no white space at either end","minLength":1,"maxLength":@2@,"pattern":"^[^\\u0000-\\u0009\\u000b\\u000c\\u000e-\\u001f\\u007f]+$"},"type":@3@},"required":["view","point","text"],"additionalProperties":false}""",
            view, ViewPoint, Count(RevitDetailItemRules.MaxTextLength), Reference("Text type: name or UniqueId; optional, default: the document's default text type"));
        var lines = Fill("""{"type":"object","properties":{"view":@0@,"points":{"type":"array","description":"The lines as points in order, at most @2@ lines; each line at least 1.2 mm long as seen in the view; lines must not cross or touch each other (draw a crossing line as a second command)","items":@1@,"minItems":2,"maxItems":@3@},"closed":{"type":"boolean","description":"Also draw the line from the last point back to the first, for a loop of at least 3 points (repeating the first point at the end is then allowed); default false"},"line_style":@4@},"required":["view","points"],"additionalProperties":false}""",
            view, ViewPoint, Count(RevitDetailItemRules.MaxLines), Count(RevitDetailItemRules.MaxLines + 1), Reference("Line style, as in Revit's Line Styles list: name or UniqueId; optional, default: the one Revit gives"));
        var region = Fill("""{"type":"object","properties":{"view":@0@,"boundary":{"type":"array","description":"One closed outline of at most @2@ distinct vertices; the closing edge is implicit; must not self-intersect as seen in the view; no holes","items":@1@,"minItems":3,"maxItems":@3@},"type":@4@},"required":["view","boundary"],"additionalProperties":false}""",
            view, ViewPoint, Count(RevitDetailItemRules.MaxVertices), Count(RevitDetailItemRules.MaxVertices + 1), Reference("Filled region type: name or UniqueId; optional, default: the document's default filled region type"));
        return new[]
        {
            new RevitCommandSpec("text_note.create", true, "Place a text note, one line or several, with its top left corner at a point of a view, with an optional text type. "
                + Mapping + "The view, type, point and text are read back. Allowed only on enabled test copies.", text, BindTextNote),
            new RevitCommandSpec("detail_line.create", true, "Draw straight detail lines along a polyline or closed loop in one view (they show only there), with an optional line style. "
                + Mapping + "The view, style and ends of every line are read back. Allowed only on enabled test copies.", lines, BindDetailLine),
            new RevitCommandSpec("filled_region.create", true, "Create a filled region (hatch or solid fill) from a closed, non-self-intersecting outline in one view, with an optional filled region type. "
                + Mapping + "The view, type and outline are read back. Allowed only on enabled test copies.", region, BindFilledRegion),
        };
    }

    static DetailPoint BindDetailPoint(JsonElement point, string field)
    {
        var (x, y) = Coordinates(point, field);
        return new DetailPoint(Length.FromMillimetres(x), Length.FromMillimetres(y),
            point.GetArrayLength() > 2 ? RevitUnits.Millimetres(Number(point[2]), field + "[2]", allowNegative: true, allowZero: true) : null);
    }

    static DetailPoint[] BindDetailPoints(JsonElement args, string name)
    {
        var points = new List<DetailPoint>();
        foreach (var item in args.GetProperty(name).EnumerateArray())
        {
            var field = "args." + name + "[" + points.Count.ToString(CultureInfo.InvariantCulture) + "]";
            var point = BindDetailPoint(item, field);
            if (points.Count > 0 && (points[0].Z is null) != (point.Z is null))
                throw new RevitCommandException(RevitCommandCodes.ArgsInvalid, field, "all points are [x, y] or all are [x, y, z]");
            points.Add(point);
        }
        return points.ToArray();
    }

    static (double X, double Y)[] Flat(IEnumerable<DetailPoint> points) => points.Select(point => (point.X.Millimetres, point.Y.Millimetres)).ToArray();

    static RevitCommandArgs BindTextNote(JsonElement args) =>
        new TextNoteCreateArgs(args.GetProperty("view").GetString()!, BindDetailPoint(args.GetProperty("point"), "args.point"),
            RevitDetailItemRules.CheckText(args.GetProperty("text").GetString()!, "args.text"), OptionalText(args, "type"));

    static RevitCommandArgs BindDetailLine(JsonElement args)
    {
        IReadOnlyList<DetailPoint> points = BindDetailPoints(args, "points");
        var closed = args.TryGetProperty("closed", out var flag) && flag.GetBoolean();
        points = points[0].Z is null
            ? points.Take(RevitDetailItemRules.CheckLines(Flat(points), closed, "args.points").Count).ToArray()
            : RevitDetailItemRules.CheckInSpace(points, closed, RevitDetailItemRules.MaxLines, "lines", "args.points");
        return new DetailLineCreateArgs(args.GetProperty("view").GetString()!, points, closed, OptionalText(args, "line_style"));
    }

    static RevitCommandArgs BindFilledRegion(JsonElement args)
    {
        IReadOnlyList<DetailPoint> boundary = BindDetailPoints(args, "boundary");
        boundary = boundary[0].Z is null
            ? boundary.Take(RevitDetailItemRules.CheckRegion(Flat(boundary), "args.boundary").Count).ToArray()
            : RevitDetailItemRules.CheckInSpace(boundary, closed: true, RevitDetailItemRules.MaxVertices, "distinct vertices", "args.boundary");
        return new FilledRegionCreateArgs(args.GetProperty("view").GetString()!, boundary, OptionalText(args, "type"));
    }
}
