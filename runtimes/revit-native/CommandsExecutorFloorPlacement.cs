using Autodesk.Revit.DB;
using Bim.Core;
using RevitElement = Autodesk.Revit.DB.Element;
namespace Bim.Revit;

// floor.create with height_offset_mm or slope (P9-10) Revit executor. Same admission, receipts, transaction group,
// failure handling and readback-before-receipt as every write (CommandsExecutor.cs Write); the expected heights and area
// are in CommandsFloorPlacement.cs (unit-tested). Evidence level: compiled against the Revit 2025 reference assemblies
// in CI; it has not run in Revit.
//
// Revit 2025 API used (https://www.revitapidocs.com/2025/):
//   Floor.Create(Document, IList<CurveLoop>, ElementId, ElementId, bool isStructural, Line slopeArrow, double slope)
//     0013a9e5-a9c4-bb2c-f29d-aa4b732b815a (2022+; the arrow must be horizontal). isStructural false: the overload used
//     without a slope creates an architectural floor
//   BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM (the a9c74a9f-46eb-a1b7-608e-2039f06be579 sample sets it after Create)
//   HostObjectUtils.GetTopFaces(HostObject), Element.GetGeometryObjectFromReference, PlanarFace.Origin / FaceNormal
// Unverified in Revit (owner session required): that the slope number is rise over run (see
//   CommandRulesFloorPlacement.SlopeNumber); that the top face is at the level (plus the offset) under the arrow's tail
//   and rises towards its head; whether Revit needs the tail on an outline edge; that HOST_AREA_COMPUTED is the sloped
//   face's area. Each is read back from the created floor and rolls back on a difference instead of reporting success.
internal static partial class CommandExecutor
{
    // Shared with ceiling.create.
    static void SetHeightOffset(RevitElement element, BuiltInParameter parameter, Length offset, string what)
    {
        var value = element.get_Parameter(parameter);
        if (value is null || value.IsReadOnly || !value.Set(U(offset.Millimetres)))
            throw new RevitCommandException(RevitCommandCodes.TransactionFailed, "args.height_offset_mm", "the height offset of this " + what + " cannot be set");
    }

    static double? AreaParameter(RevitElement element) =>
        element.get_Parameter(BuiltInParameter.HOST_AREA_COMPUTED) is { HasValue: true, StorageType: StorageType.Double } area ? Mm2(area.AsDouble()) : null;

    static PlaneMm?[] TopPlanes(Floor floor) => HostObjectUtils.GetTopFaces(floor)
        .Select(reference => floor.GetGeometryObjectFromReference(reference) is PlanarFace face
            ? new PlaneMm(Mm(face.Origin.X), Mm(face.Origin.Y), Mm(face.Origin.Z), face.FaceNormal.X, face.FaceNormal.Y, face.FaceNormal.Z) : null).ToArray();

    static WritePlan FloorPlacementPlan(Document d, FloorCreateArgs args, Level level, FloorType type, IList<CurveLoop> loops)
    {
        var elevation = Mm(level.ProjectElevation);
        Floor? floor = null;
        ObservedFloor Observe(Floor created) => new(created.UniqueId, UniqueIdOf(d, created.LevelId), created.FloorType.UniqueId, AreaParameter(created));
        ObservedFloorPlacement Placement(Floor created) => new(LengthParameter(created, BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM), args.Slope is null ? Array.Empty<PlaneMm?>() : TopPlanes(created));
        return new WritePlan(
            () =>
            {
                var created = args.Slope is { } slope
                    ? Floor.Create(d, loops, type.Id, level.Id, false, Line.CreateBound(At(slope.Tail, level.ProjectElevation), At(slope.Head, level.ProjectElevation)), CommandRulesFloorPlacement.SlopeNumber(slope.Slope))
                    : Floor.Create(d, loops, type.Id, level.Id);
                floor = created;
                if (args.HeightOffset is { } offset) SetHeightOffset(created, BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM, offset, "floor");
            },
            () => floor is { IsValidObject: true } created
                ? CommandReadbackFloorPlacement.Placed(level.UniqueId, type.UniqueId, elevation, args, Observe(created), Placement(created))
                : "the floor no longer exists",
            () => CommandReadbackFloorPlacement.FloorJson(args, Observe(floor!), Placement(floor!)),
            () => new[] { floor!.UniqueId },
            Array.Empty<string>);
    }
}
