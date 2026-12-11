using Autodesk.Revit.DB;
using Bim.Core;
namespace Bim.Revit;

// text_note.create, detail_line.create and filled_region.create (P9-16) Revit executor. Same admission, receipts,
// transaction group, failure handling and readback-before-receipt as every write (CommandsExecutor.cs Write); the view
// choice, the point mapping and the readback rules are in CommandsDetailItems.cs (unit-tested). Evidence level: compiled
// against the Revit 2025 reference assemblies in CI; it has not run in Revit.
//
// Revit 2025 API used (https://www.revitapidocs.com/2025/):
//   View.Origin / RightDirection / UpDirection / ViewDirection, View.GetPrimaryViewId
//   TextNote.Create(Document, ElementId viewId, XYZ, string, TextNoteOptions) with Left / Top alignment,
//     TextElement.Coord / Text / HorizontalAlignment / VerticalAlignment
//   Document.Create.NewDetailCurve(View, Curve), CurveElement.LineStyle / GetLineStyleIds, GraphicsStyle.GraphicsStyleCategory
//   FilledRegion.Create(Document, ElementId typeId, ElementId viewId, IList<CurveLoop>), FilledRegion.GetBoundaries
//   Document.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType / FilledRegionType), Element.OwnerViewId
// Unverified in Revit (owner session required): that View.Origin lies on the plane Revit draws a plan's detail items in;
//   that Coord is the top left corner of a Left / Top text (both alignments are read back); that Revit keeps the \r
//   paragraph separators it is given and reads Coord back where it was asked; that a filled region keeps every edge of
//   the outline (vertices on the line of their neighbours are refused before). Each is read back and
//   rolls back on a difference. Points outside the crop region are not refused: the item exists but may not show.
internal static partial class CommandExecutor
{
    static (View View, DetailViewFrame Frame) DetailView(Document d, string reference)
    {
        var views = AllViews(d);
        // A sheet goes by "number - name", as in the other view commands.
        var view = views[CommandRulesDetailItems.PickView(views.Select(candidate => new DetailViewCandidate(candidate.UniqueId,
            candidate is ViewSheet sheet ? CommandRulesExportSave.SheetReferenceName(sheet.SheetNumber, sheet.Name) : candidate.Name, candidate.ViewType.ToString(), candidate.IsTemplate,
            !candidate.IsTemplate && CommandRulesDetailItems.Kind(candidate.ViewType.ToString()) is not null && candidate.GetPrimaryViewId() is { } primary && primary != ElementId.InvalidElementId ? d.GetElement(primary)?.Name : null)).ToArray(), reference)];
        // Not Position: it rounds conversion noise away, and a curve has to lie on the plane of the view.
        static double Exact(double length) => UnitUtils.ConvertFromInternalUnits(length, UnitTypeId.Millimeters);
        return (view, new DetailViewFrame(new Vec3(Exact(view.Origin.X), Exact(view.Origin.Y), Exact(view.Origin.Z)), Direction(view.RightDirection), Direction(view.UpDirection), Direction(view.ViewDirection)));
    }

    static XYZ At(Vec3 point) => new(U(point.X), U(point.Y), U(point.Z));

    // The requested type of that class, else the document's default one.
    static T DetailType<T>(Document d, string? reference, ElementTypeGroup group, string kind) where T : ElementType
    {
        if (reference is not null)
            return Resolve(new FilteredElementCollector(d).OfClass(typeof(T)).Cast<T>().ToArray(), type => new CommandCandidate(type.UniqueId, type.Name), reference, "args.type", kind);
        return d.GetElement(d.GetDefaultElementTypeId(group)) as T ?? throw new RevitCommandException(RevitCommandCodes.ReferenceNotFound, "args.type", "the document has no default " + kind + "; give type");
    }

    static WritePlan TextNoteWrite(Document d, TextNoteCreateArgs args)
    {
        var (view, frame) = DetailView(d, args.View);
        var point = CommandRulesDetailItems.OnPlane(frame, args.Point, "args.point");
        var type = DetailType<TextNoteType>(d, args.Type, ElementTypeGroup.TextNoteType, "text type");
        TextNote? note = null;
        ObservedTextNote Observe(TextNote created) => new(created.UniqueId, UniqueIdOf(d, created.OwnerViewId), UniqueIdOf(d, created.GetTypeId()), created.Text, Position(created.Coord), created.HorizontalAlignment.ToString(), created.VerticalAlignment.ToString());
        return new WritePlan(
            () => note = TextNote.Create(d, view.Id, At(point), CommandRulesDetailItems.RevitText(args.Text),
                new TextNoteOptions(type.Id) { HorizontalAlignment = HorizontalTextAlignment.Left, VerticalAlignment = VerticalTextAlignment.Top }),
            () => note is { IsValidObject: true } created ? CommandReadbackDetailItems.Text(view.UniqueId, type.UniqueId, args.Text, frame, point, Observe(created)) : "the text note no longer exists",
            () => CommandReadbackDetailItems.TextJson(frame, Observe(note!)),
            () => new[] { note!.UniqueId },
            Array.Empty<string>);
    }

    // The line styles of Object Styles, Lines: one projection style per subcategory.
    static GraphicsStyle[] LineStyles(Document d) => new FilteredElementCollector(d).OfClass(typeof(GraphicsStyle)).Cast<GraphicsStyle>()
        .Where(style => style.GraphicsStyleType == GraphicsStyleType.Projection && style.GraphicsStyleCategory?.Parent?.BuiltInCategory == BuiltInCategory.OST_Lines).ToArray();

    static WritePlan DetailLineWrite(Document d, DetailLineCreateArgs args)
    {
        var (view, frame) = DetailView(d, args.View);
        var points = CommandRulesDetailItems.LinesOnPlane(frame, args);
        var style = args.LineStyle is { } reference ? Resolve(LineStyles(d), candidate => new CommandCandidate(candidate.UniqueId, candidate.Name), reference, "args.line_style", "line style") : null;
        var lines = new List<DetailCurve>();
        ObservedDetailLine[] Observe() => lines.Select(line => new ObservedDetailLine(line.UniqueId, UniqueIdOf(d, line.OwnerViewId), line.LineStyle?.UniqueId, line.LineStyle?.Name,
            line.GeometryCurve is Line, Position(line.GeometryCurve.GetEndPoint(0)), Position(line.GeometryCurve.GetEndPoint(1)))).ToArray();
        return new WritePlan(
            () =>
            {
                for (var i = 0; i < (args.Closed ? points.Count : points.Count - 1); i++)
                {
                    var line = d.Create.NewDetailCurve(view, Line.CreateBound(At(points[i]), At(points[(i + 1) % points.Count])));
                    lines.Add(line);
                    if (style is null) continue;
                    // Some line styles of the document are for other lines (room separation, sketches).
                    if (!line.GetLineStyleIds().Contains(style.Id)) throw new RevitCommandException(RevitCommandCodes.ArgsInvalid, "args.line_style", "Revit does not offer the line style '" + style.Name + "' for detail lines");
                    line.LineStyle = style;
                }
            },
            () => lines.All(line => line.IsValidObject) ? CommandReadbackDetailItems.Lines(view.UniqueId, style?.UniqueId, frame, points, args.Closed, Observe()) : "a detail line no longer exists",
            () => CommandReadbackDetailItems.LinesJson(frame, points, args.Closed, Observe()),
            () => lines.Select(line => line.UniqueId).ToArray(),
            Array.Empty<string>);
    }

    static WritePlan FilledRegionWrite(Document d, FilledRegionCreateArgs args)
    {
        var (view, frame) = DetailView(d, args.View);
        var boundary = CommandRulesDetailItems.RegionOnPlane(frame, args);
        var type = DetailType<FilledRegionType>(d, args.Type, ElementTypeGroup.FilledRegionType, "filled region type");
        FilledRegion? region = null;
        ObservedFilledRegion Observe(FilledRegion created) => new(created.UniqueId, UniqueIdOf(d, created.OwnerViewId), UniqueIdOf(d, created.GetTypeId()),
            created.GetBoundaries().Select(loop => loop.Select(edge => new ObservedRegionEdge(edge is Line, Position(edge.GetEndPoint(0)), Position(edge.GetEndPoint(1)))).ToArray()).ToArray());
        return new WritePlan(
            () =>
            {
                var loop = new CurveLoop();
                for (var i = 0; i < boundary.Count; i++) loop.Append(Line.CreateBound(At(boundary[i]), At(boundary[(i + 1) % boundary.Count])));
                region = FilledRegion.Create(d, type.Id, view.Id, new List<CurveLoop> { loop });
            },
            () => region is { IsValidObject: true } created ? CommandReadbackDetailItems.Region(view.UniqueId, type.UniqueId, frame, boundary, Observe(created)) : "the filled region no longer exists",
            () => CommandReadbackDetailItems.RegionJson(frame, boundary, Observe(region!)),
            () => new[] { region!.UniqueId },
            Array.Empty<string>);
    }
}
