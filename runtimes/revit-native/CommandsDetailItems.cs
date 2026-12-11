using Bim.Core;
using System.Globalization;
using System.Text;
using System.Text.Json;
namespace Bim.Revit;

// text_note.create, detail_line.create and filled_region.create (P9-16): view choice, where the requested points lie on
// the view's plane, readback checks and readback JSON, in millimetres. Autodesk-free on purpose: tests/revit-commands
// source-links this file. CommandsExecutorDetailItems.cs reads the Revit facts.

// A view of the document. PrimaryName: the view it is a dependent of, null when it is independent.
public sealed record DetailViewCandidate(string UniqueId, string Name, string ViewType, bool IsTemplate, string? PrimaryName = null);
// View.Origin (mm), RightDirection, UpDirection and ViewDirection (unit vectors, the last one toward the viewer).
public sealed record DetailViewFrame(Vec3 Origin, Vec3 Right, Vec3 Up, Vec3 Direction);
// What Revit holds. ViewUid: OwnerViewId. Points in model millimetres.
// Text: TextNote.Text as Revit stores it. HorizontalAlignment / VerticalAlignment: the TextNote members' names, null when unread.
public sealed record ObservedTextNote(string UniqueId, string? ViewUid, string? TypeUid, string Text, Vec3 Point, string? HorizontalAlignment, string? VerticalAlignment);
public sealed record ObservedDetailLine(string UniqueId, string? ViewUid, string? StyleUid, string? StyleName, bool Straight, Vec3 Start, Vec3 End);
public sealed record ObservedRegionEdge(bool Straight, Vec3 Start, Vec3 End);
public sealed record ObservedFilledRegion(string UniqueId, string? ViewUid, string? TypeUid, IReadOnlyList<IReadOnlyList<ObservedRegionEdge>> Loops);

public static class CommandRulesDetailItems
{
    // The anchor set on every text note (TextNoteOptions) and read back: the point is the text's top left corner.
    public const string HorizontalAlignment = "Left";
    public const string VerticalAlignment = "Top";

    // The text as handed to TextNote.Create: Revit separates paragraphs with \r (the request's \n).
    public static string RevitText(string text) => text.Replace('\n', '\r');

    // Revit ViewType member name -> kind in a "kind: name" reference, for the views that take detail items here: those of
    // view.export_pdf but 3D views, which Revit gives none, and sheets, whose points are paper, not model, millimetres.
    public static string? Kind(string revitViewType) => CommandRulesExportPdf.PdfKind(revitViewType) is { } kind && kind is not ("3d" or "sheet") ? kind : null;

    // Why the view takes no detail items, or null.
    public static string? Refusal(DetailViewCandidate view) =>
        view.IsTemplate ? "a view template shows no elements; pick a view"
        : Kind(view.ViewType) is null ? "a " + view.ViewType + " view takes no detail items from this command; pick a plan, section, elevation, detail or drafting view or legend"
        // Whether Revit gives the item to the dependent or to its primary view has not been seen; the primary shows it in both.
        : view.PrimaryName is { } primary ? "the view is dependent on '" + primary + "' and shows the annotations of that view; draw in '" + primary + "'"
        : null;

    // The view a reference names. A name goes to the views that take detail items first, so a sheet or 3D view of the
    // same name is no ambiguity; a reference only another view answers to is refused saying why, not as missing.
    public static int PickView(IReadOnlyList<DetailViewCandidate> views, string reference)
    {
        static CommandCandidate Candidate(DetailViewCandidate view) =>
            new(view.UniqueId, view.Name, (Kind(view.ViewType) ?? CommandRulesExportPdf.PdfKind(view.ViewType)) is { } kind ? CommandRulesExportSave.ViewReferenceName(kind, view.Name) : null);
        var capable = Enumerable.Range(0, views.Count).Where(i => Refusal(views[i]) is null).ToArray();
        try { return capable[CommandReferences.Resolve(reference, capable.Select(i => Candidate(views[i])).ToArray(), "args.view", "view")]; }
        catch (RevitCommandException)
        {
            // An ambiguous name stays ambiguous; only a name or UniqueId none of them has is looked up in the others.
            if (capable.Any(i => Answers(Candidate(views[i]), reference))) throw;
            var other = views.FirstOrDefault(view => Refusal(view) is not null && Answers(Candidate(view), reference));
            if (other is null) throw;
            throw new RevitCommandException(RevitDetailItemCodes.ViewNotDetailCapable, "args.view", Refusal(other));
        }
    }

    static bool Answers(CommandCandidate view, string reference) =>
        string.Equals(view.UniqueId, reference, StringComparison.OrdinalIgnoreCase) || view.Name == reference || view.QualifiedName == reference;

    // Seen from above or below (plans, ceiling plans, drafting views, legends, horizontal details): [x, y] views.
    public static bool Horizontal(DetailViewFrame frame) => Math.Abs(frame.Direction.X) <= CommandReadbackViews.DirectionTolerance && Math.Abs(frame.Direction.Y) <= CommandReadbackViews.DirectionTolerance;

    // The model point drawn for a requested one: in a horizontal view the same x and y at the height of the view's
    // plane, in any other view the foot of the perpendicular on that plane.
    public static Vec3 OnPlane(DetailViewFrame frame, DetailPoint point, string field)
    {
        if (Horizontal(frame))
        {
            if (point.Z is not null) throw new RevitCommandException(RevitDetailItemCodes.PointNotMapped, field, "this view is seen from above: give [x, y]");
            return new Vec3(point.X.Millimetres, point.Y.Millimetres, frame.Origin.Z);
        }
        if (point.Z is not { } z) throw new RevitCommandException(RevitDetailItemCodes.PointNotMapped, field, "this view is not seen from above: give [x, y, z], z as a level's project elevation");
        var p = new Vec3(point.X.Millimetres, point.Y.Millimetres, z.Millimetres);
        var depth = Dot(Minus(p, frame.Origin), frame.Direction);
        return new Vec3(p.X - depth * frame.Direction.X, p.Y - depth * frame.Direction.Y, p.Z - depth * frame.Direction.Z);
    }

    // Where the view shows a model point: x and y in a horizontal view, else millimetres right and up of the view's origin.
    public static PlanPoint InView(DetailViewFrame frame, Vec3 point)
    {
        if (Horizontal(frame)) return new PlanPoint(point.X, point.Y);
        var offset = Minus(point, frame.Origin);
        return new PlanPoint(Dot(offset, frame.Right), Dot(offset, frame.Up));
    }

    // The points of the lines or the outline on the view's plane, checked again as the view shows them: an outline in
    // space can be short, flat or crossed there. closed drops a point that falls on the first one.
    public static IReadOnlyList<Vec3> LinesOnPlane(DetailViewFrame frame, DetailLineCreateArgs args) =>
        Checked(frame, args.Points, "args.points", points => RevitDetailItemRules.CheckLines(points, args.Closed, "args.points"));

    public static IReadOnlyList<Vec3> RegionOnPlane(DetailViewFrame frame, FilledRegionCreateArgs args) =>
        Checked(frame, args.Boundary, "args.boundary", points => RevitDetailItemRules.CheckRegion(points, "args.boundary"));

    static IReadOnlyList<Vec3> Checked(DetailViewFrame frame, IReadOnlyList<DetailPoint> points, string field, Func<IReadOnlyList<(double X, double Y)>, IReadOnlyList<(double X, double Y)>> check)
    {
        var mapped = points.Select((point, i) => OnPlane(frame, point, field + "[" + i.ToString(CultureInfo.InvariantCulture) + "]")).ToArray();
        var shown = mapped.Select(point => InView(frame, point)).Select(point => (point.X, point.Y)).ToArray();
        return mapped.Take(check(shown).Count).ToArray();
    }

    static double Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    static Vec3 Minus(Vec3 a, Vec3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
}

// Each check returns null when the readback matches, else a plain-English mismatch; the executor then rolls the whole
// transaction group back and answers transaction_failed with that text.
public static class CommandReadbackDetailItems
{
    // Under half of the shortest edge (1.2 mm), so a point never matches two requested ones.
    public const double ToleranceMm = 0.5;

    static string F(PlanPoint point) => "(" + point.X.ToString("0.###", CultureInfo.InvariantCulture) + ", " + point.Y.ToString("0.###", CultureInfo.InvariantCulture) + ")";
    static bool Same(string? a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    static bool Near(PlanPoint a, PlanPoint b) => RevitCommandGeometry.Distance(a.X, a.Y, b.X, b.Y) <= ToleranceMm;

    static string? Owner(string what, string? observed, string viewUid) => Same(observed, viewUid) ? null : "the " + what + " is in view " + (observed ?? "none") + ", expected " + viewUid;

    // The text as Revit stores it, without the one paragraph end (\r) Revit may add. Nothing else is rewritten, so a \n
    // Revit kept is a mismatch, not a line break.
    public static string StoredText(string text) => text.EndsWith('\r') ? text[..^1] : text;

    // point: CommandRulesDetailItems.OnPlane of the request. typeUid: the type resolved before the write.
    public static string? Text(string viewUid, string typeUid, string text, DetailViewFrame frame, Vec3 point, ObservedTextNote observed)
    {
        if (Owner("text note", observed.ViewUid, viewUid) is { } elsewhere) return elsewhere;
        if (!Same(observed.TypeUid, typeUid)) return "the text type is " + (observed.TypeUid ?? "none") + ", expected " + typeUid;
        if (StoredText(observed.Text) != CommandRulesDetailItems.RevitText(text)) return "the text is " + JsonSerializer.Serialize(StoredText(observed.Text)) + ", expected " + JsonSerializer.Serialize(CommandRulesDetailItems.RevitText(text));
        if (observed.HorizontalAlignment != CommandRulesDetailItems.HorizontalAlignment || observed.VerticalAlignment != CommandRulesDetailItems.VerticalAlignment)
            return "the text alignment is " + (observed.HorizontalAlignment ?? "unreadable") + "/" + (observed.VerticalAlignment ?? "unreadable") + ", expected " + CommandRulesDetailItems.HorizontalAlignment + "/" + CommandRulesDetailItems.VerticalAlignment;
        PlanPoint at = CommandRulesDetailItems.InView(frame, observed.Point), expected = CommandRulesDetailItems.InView(frame, point);
        return Near(at, expected) ? null : "the text note is at " + F(at) + " in the view, expected " + F(expected);
    }

    // styleUid: null when no line style was requested.
    public static string? Lines(string viewUid, string? styleUid, DetailViewFrame frame, IReadOnlyList<Vec3> points, bool closed, IReadOnlyList<ObservedDetailLine> observed)
    {
        foreach (var line in observed)
        {
            if (Owner("detail line", line.ViewUid, viewUid) is { } elsewhere) return elsewhere;
            if (!line.Straight) return "a created detail line is not straight";
            if (styleUid is not null && !Same(line.StyleUid, styleUid)) return "the line style is " + (line.StyleUid ?? "none") + ", expected " + styleUid;
        }
        return Match(frame, points, closed, observed.Select(line => (line.Start, line.End)).ToArray(), "detail line").Mismatch;
    }

    public static string? Region(string viewUid, string typeUid, DetailViewFrame frame, IReadOnlyList<Vec3> boundary, ObservedFilledRegion observed)
    {
        if (Owner("filled region", observed.ViewUid, viewUid) is { } elsewhere) return elsewhere;
        if (!Same(observed.TypeUid, typeUid)) return "the filled region type is " + (observed.TypeUid ?? "none") + ", expected " + typeUid;
        if (observed.Loops.Count != 1) return "the filled region has " + observed.Loops.Count + " outlines, expected one";
        if (observed.Loops[0].Any(edge => !edge.Straight)) return "an edge of the filled region is not straight";
        return Match(frame, boundary, true, Ends(observed), "filled region edge").Mismatch;
    }

    static (Vec3 Start, Vec3 End)[] Ends(ObservedFilledRegion region) => region.Loops[0].Select(edge => (edge.Start, edge.End)).ToArray();

    // Every requested segment (point i to i + 1, and back to the first when closed) drawn exactly once, in either
    // direction. Order: for each requested segment the observed one and whether it runs the other way; Revit's order is not trusted.
    static ((int Index, bool Reversed)[]? Order, string? Mismatch) Match(DetailViewFrame frame, IReadOnlyList<Vec3> points, bool closed, IReadOnlyList<(Vec3 Start, Vec3 End)> observed, string what)
    {
        var count = closed ? points.Count : points.Count - 1;
        if (observed.Count != count) return (null, observed.Count + " " + what + "s, expected " + count);
        var order = new (int, bool)[count];
        var found = new bool[count];
        for (var k = 0; k < count; k++)
        {
            PlanPoint start = CommandRulesDetailItems.InView(frame, observed[k].Start), end = CommandRulesDetailItems.InView(frame, observed[k].End);
            var at = -1;
            var reversed = false;
            for (var i = 0; i < count && at < 0; i++)
            {
                PlanPoint a = CommandRulesDetailItems.InView(frame, points[i]), b = CommandRulesDetailItems.InView(frame, points[(i + 1) % points.Count]);
                reversed = Near(start, b) && Near(end, a);
                if (reversed || (Near(start, a) && Near(end, b))) at = i;
            }
            if (at < 0) return (null, "a " + what + " runs from " + F(start) + " to " + F(end) + " in the view, where none was requested");
            if (found[at]) return (null, "two " + what + "s run from " + F(start) + " to " + F(end) + " in the view");
            found[at] = true;
            order[at] = (k, reversed);
        }
        return (order, null);
    }

    // ---- Readback JSON (snake_case, millimetres): as read from Revit, segments in request order and direction. Points are
    // [x, y] in a horizontal view and [x, y, z] in any other, as in the request. ----
    static string Json(string name, Action<Utf8JsonWriter> members)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartObject(name);
            members(writer);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    static void Point(Utf8JsonWriter writer, string name, DetailViewFrame frame, Vec3 point)
    {
        writer.WriteStartArray(name);
        writer.WriteNumberValue(point.X);
        writer.WriteNumberValue(point.Y);
        if (!CommandRulesDetailItems.Horizontal(frame)) writer.WriteNumberValue(point.Z);
        writer.WriteEndArray();
    }

    public static string TextJson(DetailViewFrame frame, ObservedTextNote observed) => Json("text_note", writer =>
    {
        writer.WriteString("unique_id", observed.UniqueId);
        writer.WriteString("view_unique_id", observed.ViewUid);
        writer.WriteString("type_unique_id", observed.TypeUid);
        writer.WriteString("text", StoredText(observed.Text));
        writer.WriteString("horizontal_alignment", observed.HorizontalAlignment);
        writer.WriteString("vertical_alignment", observed.VerticalAlignment);
        Point(writer, "point", frame, observed.Point);
    });

    public static string LinesJson(DetailViewFrame frame, IReadOnlyList<Vec3> points, bool closed, IReadOnlyList<ObservedDetailLine> observed) => Json("detail_line", writer =>
    {
        var segments = observed.Select(line => (line.Start, line.End)).ToArray();
        writer.WriteString("view_unique_id", observed[0].ViewUid);
        writer.WriteBoolean("closed", closed);
        writer.WriteNumber("length_mm", segments.Sum(line => Length(frame, line)));
        writer.WriteStartArray("lines");
        foreach (var (k, reversed) in InOrder(frame, points, closed, segments))
        {
            var line = observed[k];
            writer.WriteStartObject();
            writer.WriteString("unique_id", line.UniqueId);
            writer.WriteString("line_style_unique_id", line.StyleUid);
            writer.WriteString("line_style", line.StyleName);
            Ends(writer, frame, segments[k], reversed);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    });

    public static string RegionJson(DetailViewFrame frame, IReadOnlyList<Vec3> boundary, ObservedFilledRegion observed) => Json("filled_region", writer =>
    {
        var segments = Ends(observed);
        writer.WriteString("unique_id", observed.UniqueId);
        writer.WriteString("view_unique_id", observed.ViewUid);
        writer.WriteString("type_unique_id", observed.TypeUid);
        writer.WriteStartArray("edges");
        foreach (var (k, reversed) in InOrder(frame, boundary, true, segments))
        {
            writer.WriteStartObject();
            Ends(writer, frame, segments[k], reversed);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    });

    // After a passed check there is always an order.
    static (int Index, bool Reversed)[] InOrder(DetailViewFrame frame, IReadOnlyList<Vec3> points, bool closed, (Vec3 Start, Vec3 End)[] segments) =>
        Match(frame, points, closed, segments, "segment").Order ?? segments.Select((_, k) => (k, false)).ToArray();

    static void Ends(Utf8JsonWriter writer, DetailViewFrame frame, (Vec3 Start, Vec3 End) segment, bool reversed)
    {
        Point(writer, "start", frame, reversed ? segment.End : segment.Start);
        Point(writer, "end", frame, reversed ? segment.Start : segment.End);
    }

    static double Length(DetailViewFrame frame, (Vec3 Start, Vec3 End) segment)
    {
        PlanPoint a = CommandRulesDetailItems.InView(frame, segment.Start), b = CommandRulesDetailItems.InView(frame, segment.End);
        return RevitCommandGeometry.Distance(a.X, a.Y, b.X, b.Y);
    }
}
