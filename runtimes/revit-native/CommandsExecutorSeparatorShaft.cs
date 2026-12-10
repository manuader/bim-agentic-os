using Autodesk.Revit.DB;
using Bim.Core;
using RevitElement = Autodesk.Revit.DB.Element;
namespace Bim.Revit;

// room_separator.create and shaft.create (P9-11) Revit executor. Same admission, receipts, transaction group, failure
// handling and readback-before-receipt as every write (CommandsExecutor.cs Write); the plan view choice, the shaft height
// and the readback rules are in CommandsSeparatorShaft.cs (unit-tested). Evidence level: compiled against the Revit 2025
// reference assemblies in CI; it has not run in Revit.
//
// Revit 2025 API used (https://www.revitapidocs.com/2025/):
//   SketchPlane.Create(Document, ElementId) (a plane on the level), Document.Create.NewRoomBoundaryLines(SketchPlane,
//     CurveArray, View) returning a ModelCurveArray; ModelCurve.GeometryCurve, Category.BuiltInCategory
//   Document.Create.NewOpening(Level bottomLevel, Level topLevel, CurveArray profile) (a shaft), Opening.Host /
//     IsRectBoundary / BoundaryRect / BoundaryCurves
//   BuiltInParameter.WALL_BASE_CONSTRAINT / WALL_HEIGHT_TYPE (base and top level), WALL_BASE_OFFSET / WALL_TOP_OFFSET,
//     WALL_USER_HEIGHT_PARAM
// Unverified in Revit (owner session required): that a shaft carries those five wall parameters and lets the offsets be
//   set (a missing or read-only one rolls back, a missing height is only reported); that Revit keeps the outline's
//   edges as drawn; that the lines of NewRoomBoundaryLines carry the Room Separation category and sit at the level's
//   project elevation. The plan view's phase is the phase of the new lines. The sketch plane Revit keeps for the lines
//   is not listed in created; the floors, roofs and ceilings a shaft cuts are not listed in modified.
internal static partial class CommandExecutor
{
    // The rules' name when the element is of that category, else Revit's own text for what it is.
    static string? CategoryName(RevitElement element, BuiltInCategory expected, string name) =>
        element.Category is not { } category ? null : category.BuiltInCategory == expected ? name : category.BuiltInCategory.ToString();

    static WritePlan RoomSeparatorWrite(Document d, RoomSeparatorCreateArgs args)
    {
        var level = ResolveLevel(d, args.Level, "args.level");
        var elevation = Mm(level.ProjectElevation);
        var views = new FilteredElementCollector(d).OfClass(typeof(ViewPlan)).Cast<ViewPlan>().ToArray();
        var view = views[CommandRulesSeparatorShaft.PickPlan(views.Select(plan => new PlanViewCandidate(plan.UniqueId, plan.Name, plan.ViewType.ToString(), plan.IsTemplate, plan.GenLevel?.UniqueId)).ToArray(), level.UniqueId)];
        var curves = new CurveArray();
        for (var i = 0; i + 1 < args.Points.Count; i++) curves.Append(Line.CreateBound(At(args.Points[i], level.ProjectElevation), At(args.Points[i + 1], level.ProjectElevation)));
        if (args.Closed) curves.Append(Line.CreateBound(At(args.Points[^1], level.ProjectElevation), At(args.Points[0], level.ProjectElevation)));
        var lines = new List<ModelCurve>();
        ObservedSeparatorLine[] Observe() => lines.Select(line =>
        {
            XYZ start = line.GeometryCurve.GetEndPoint(0), end = line.GeometryCurve.GetEndPoint(1);
            return new ObservedSeparatorLine(line.UniqueId, CategoryName(line, BuiltInCategory.OST_RoomSeparationLines, CommandRulesSeparatorShaft.SeparatorCategory),
                line.GeometryCurve is Line, Plan(start), Mm(start.Z), Plan(end), Mm(end.Z));
        }).ToArray();
        return new WritePlan(
            () =>
            {
                foreach (ModelCurve line in d.Create.NewRoomBoundaryLines(SketchPlane.Create(d, level.Id), curves, view)) lines.Add(line);
            },
            () => lines.All(line => line.IsValidObject) ? CommandReadbackSeparatorShaft.Separator(args, elevation, Observe()) : "a room separator no longer exists",
            () => CommandReadbackSeparatorShaft.SeparatorJson(args, level.UniqueId, view.UniqueId, Observe()),
            () => lines.Select(line => line.UniqueId).ToArray(),
            Array.Empty<string>);
    }

    static WritePlan ShaftWrite(Document d, ShaftCreateArgs args)
    {
        var baseLevel = ResolveLevel(d, args.BaseLevel, "args.base_level");
        var topLevel = ResolveLevel(d, args.TopLevel, "args.top_level");
        var height = CommandRulesSeparatorShaft.ShaftHeightMm(baseLevel.UniqueId, Mm(baseLevel.ProjectElevation), args.BaseOffset.Millimetres, topLevel.UniqueId, Mm(topLevel.ProjectElevation), args.TopOffset.Millimetres);
        var profile = Polygon(args.Boundary, baseLevel.ProjectElevation);
        Opening? shaft = null;
        ObservedShaft Observe(Opening created)
        {
            IReadOnlyList<(PlanPoint Start, PlanPoint End)> edges;
            if (created.IsRectBoundary) edges = CommandRulesSeparatorShaft.RectangleEdges(Plan(created.BoundaryRect[0]), Plan(created.BoundaryRect[1]));
            else edges = created.BoundaryCurves.Cast<Curve>().Select(curve => (Plan(curve.GetEndPoint(0)), Plan(curve.GetEndPoint(1)))).ToArray();
            return new ObservedShaft(created.UniqueId, CategoryName(created, BuiltInCategory.OST_ShaftOpening, CommandRulesSeparatorShaft.ShaftCategory), created.Host?.UniqueId,
                LevelParameterUid(d, created, BuiltInParameter.WALL_BASE_CONSTRAINT), LevelParameterUid(d, created, BuiltInParameter.WALL_HEIGHT_TYPE),
                LengthParameter(created, BuiltInParameter.WALL_BASE_OFFSET), LengthParameter(created, BuiltInParameter.WALL_TOP_OFFSET), LengthParameter(created, BuiltInParameter.WALL_USER_HEIGHT_PARAM), edges);
        }
        void SetOffset(Opening created, BuiltInParameter parameter, Length offset, string field)
        {
            // A new shaft starts and ends at its levels; the readback checks that too when no offset is asked for.
            if (offset.Millimetres == 0) return;
            var value = created.get_Parameter(parameter);
            if (value is null || value.IsReadOnly || !value.Set(U(offset.Millimetres))) throw new RevitCommandException(RevitCommandCodes.TransactionFailed, field, "this offset of the shaft cannot be set");
        }
        return new WritePlan(
            () =>
            {
                var created = d.Create.NewOpening(baseLevel, topLevel, profile);
                shaft = created;
                SetOffset(created, BuiltInParameter.WALL_TOP_OFFSET, args.TopOffset, "args.top_offset_mm");
                SetOffset(created, BuiltInParameter.WALL_BASE_OFFSET, args.BaseOffset, "args.base_offset_mm");
            },
            () => shaft is { IsValidObject: true } created ? CommandReadbackSeparatorShaft.Shaft(baseLevel.UniqueId, topLevel.UniqueId, height, args, Observe(created)) : "the shaft no longer exists",
            () => CommandReadbackSeparatorShaft.ShaftJson(args, Observe(shaft!)),
            () => new[] { shaft!.UniqueId },
            Array.Empty<string>);
    }
}
