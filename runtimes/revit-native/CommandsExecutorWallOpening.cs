using Autodesk.Revit.DB;
using Bim.Core;
namespace Bim.Revit;

// wall_opening.create (P9-80) Revit executor: one rectangular Wall Opening cut through a straight wall. Same admission,
// receipts, transaction group, single write transaction, failure handling and readback-before-receipt as every write
// (CommandsExecutor.cs Write); the host and box rules and the readback check are in CommandsWallOpening.cs
// (unit-tested). Evidence level: compiled against the Revit 2025 reference assemblies in CI; it has not run in Revit.
//
// Revit 2025 API used (https://www.revitapidocs.com/2025/):
//   Autodesk.Revit.Creation.Document.NewOpening(Wall, XYZ pntStart, XYZ pntEnd) (a rectangular opening in a wall,
//     between two diagonal corners), Opening.Host, Opening.IsRectBoundary, Opening.BoundaryRect (its two corners when
//     the boundary is a rectangle), Element.get_BoundingBox(null) and BoundingBoxXYZ.Transform (fallback)
//   Wall.Location (LocationCurve, Line), Wall.WallType.Kind, Wall.LevelId, Level.ProjectElevation,
//   BuiltInParameter.WALL_BASE_OFFSET, WALL_HEIGHT_TYPE (top constraint level), WALL_TOP_OFFSET, WALL_USER_HEIGHT_PARAM
// Unverified in Revit (owner session required): that NewOpening takes the two corners in model coordinates on the
//   wall's vertical plane (they are put on the location line's vertical plane, at the wall's base plus bottom_mm and
//   top_mm); that BoundaryRect gives back those two corners for an opening made this way; that a top-constrained wall's
//   height is its top level plus Top Offset minus its base, as computed here. A difference beyond 1 mm on any side rolls
//   back; Revit's own refusal is answered transaction_failed with nothing kept.
internal static partial class CommandExecutor
{
    static WritePlan WallOpeningWrite(Document d, WallOpeningCreateArgs args)
    {
        var element = d.GetElement(args.WallUid) ?? throw new RevitCommandException(RevitCommandCodes.ReferenceNotFound, "args.wall_uid", "no element with UniqueId " + args.WallUid);
        var wall = element as Wall;
        var curve = (wall?.Location as LocationCurve)?.Curve;
        CommandRulesWallOpening.CheckHost(new WallOpeningHostFacts(element.UniqueId,
            wall is null ? element.GetType().Name + (element.Category is { } category ? " (" + category.Name + ")" : "") : null,
            wall?.WallType.Kind.ToString(), curve is not null, curve is Line));
        var host = wall!;
        var line = (Line)curve!;
        var level = d.GetElement(host.LevelId) as Level ?? throw new RevitCommandException(RevitCommandCodes.TransactionFailed, "args.wall_uid", "the wall has no base level");
        // The wall's base: its base level plus its Base Offset; u along the horizontal location line from its start.
        var baseZ = level.ProjectElevation + U(LengthParameter(host, BuiltInParameter.WALL_BASE_OFFSET) ?? 0);
        var origin = line.GetEndPoint(0);
        var direction = new XYZ(line.Direction.X, line.Direction.Y, 0).Normalize();
        var lengthMm = Mm(line.Length);
        var heightMm = WallOpeningHeight(d, host, baseZ);
        var requested = CommandRulesWallOpening.Requested(args);
        CommandRulesWallOpening.CheckBox(requested, lengthMm, heightMm);
        XYZ ModelAt(double u, double z) => new XYZ(origin.X, origin.Y, baseZ) + direction * U(u) + XYZ.BasisZ * U(z);
        (double U, double Z) UzOf(XYZ point) => (Mm((point - origin).DotProduct(direction)), Mm(point.Z - baseZ));
        var first = ModelAt(requested.UMin, requested.ZMin);
        var second = ModelAt(requested.UMax, requested.ZMax);

        Opening? opening = null;
        ObservedWallOpening Observe(Opening created)
        {
            WallOpeningBoxMm? box = null;
            string? source = null;
            if (created.IsRectBoundary && created.BoundaryRect is { Count: 2 } rect)
            {
                box = CommandRulesWallOpening.Box(rect.Select(UzOf));
                source = CommandRulesWallOpening.BoundaryRectSource;
            }
            else if (created.get_BoundingBox(null) is { } bounds)
            {
                var corners = new[] { bounds.Min.X, bounds.Max.X }.SelectMany(x => new[] { bounds.Min.Y, bounds.Max.Y }.SelectMany(y => new[] { bounds.Min.Z, bounds.Max.Z }.Select(z => UzOf(bounds.Transform.OfPoint(new XYZ(x, y, z))))));
                box = CommandRulesWallOpening.Box(corners);
                source = CommandRulesWallOpening.BoundingBoxSource;
            }
            return new ObservedWallOpening(created.UniqueId, created.Host?.UniqueId, created.IsRectBoundary, source, box);
        }
        return new WritePlan(
            () => opening = d.Create.NewOpening(host, first, second) ?? throw new RevitCommandException(RevitCommandCodes.TransactionFailed, "args.wall_uid", "Revit made no opening in this wall"),
            () => opening is { IsValidObject: true } created
                ? CommandReadbackWallOpening.Opening(host.UniqueId, requested, Observe(created))
                : "the wall opening no longer exists",
            () => CommandReadbackWallOpening.OpeningJson(Observe(opening!), lengthMm, heightMm),
            () => new[] { opening!.UniqueId },
            () => new[] { host.UniqueId });
    }

    // The wall's height above its base: up to its top level plus Top Offset when it has a top constraint, else its
    // Unconnected Height, else its bounding box top; null when none is known.
    static double? WallOpeningHeight(Document d, Wall wall, double baseZ)
    {
        var top = wall.get_Parameter(BuiltInParameter.WALL_HEIGHT_TYPE) is { HasValue: true, StorageType: StorageType.ElementId } constraint ? constraint.AsElementId() : ElementId.InvalidElementId;
        if (top != ElementId.InvalidElementId && d.GetElement(top) is Level topLevel)
            return Mm(topLevel.ProjectElevation + U(LengthParameter(wall, BuiltInParameter.WALL_TOP_OFFSET) ?? 0) - baseZ);
        if (LengthParameter(wall, BuiltInParameter.WALL_USER_HEIGHT_PARAM) is { } height) return height;
        return wall.get_BoundingBox(null) is { } box ? Mm(box.Max.Z - baseZ) : null;
    }
}
