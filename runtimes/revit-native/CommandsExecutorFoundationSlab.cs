using Autodesk.Revit.DB;
using Bim.Core;
namespace Bim.Revit;

// foundation.create_slab (P9-82) Revit executor: one structural foundation slab from a closed outline on a level.
// Same admission, receipts, transaction group, single write transaction, failure handling and readback-before-receipt
// as every write (CommandsExecutor.cs Write); the type rule and the readback check are in CommandsFoundationSlab.cs
// (unit-tested). Evidence level: compiled against the Revit 2025 reference assemblies in CI; it has not run in Revit.
//
// Revit 2025 API used (https://www.revitapidocs.com/2025/):
//   FloorType.IsFoundationSlab (the foundation slab types; floor.create never offers them, CommandsGate.cs)
//   Floor.Create(Document, IList<CurveLoop>, ElementId, ElementId, bool isStructural, Line slopeArrow, double slope)
//     0013a9e5-a9c4-bb2c-f29d-aa4b732b815a (2022+): isStructural true, no slope arrow (null) and slope 0: a flat slab
//   BoundaryValidation.IsValidHorizontalBoundary (through OutlineLoops, as floor.create)
//   BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM (Height Offset From Level) and HOST_AREA_COMPUTED
// Unverified in Revit (owner session required): that Floor.Create with a foundation slab type makes a Structural
//   Foundation slab (not a floor); that its Height Offset From Level is FLOOR_HEIGHTABOVELEVEL_PARAM and can be set
//   right after Create; that HOST_AREA_COMPUTED is the outline's area. Each is read back from the created slab and rolls
//   back on a difference instead of reporting success.
internal static partial class CommandExecutor
{
    static WritePlan FoundationSlabWrite(Document d, FoundationSlabCreateArgs args)
    {
        var level = ResolveLevel(d, args.Level, "args.level");
        var all = new FilteredElementCollector(d).OfClass(typeof(FloorType)).Cast<FloorType>().ToArray();
        var slabs = all.Where(type => type.IsFoundationSlab).ToArray();
        var floors = all.Where(type => !type.IsFoundationSlab).ToArray();
        var type = slabs[CommandRulesFoundationSlab.PickType(args.Type,
            slabs.Select(slab => new CommandCandidate(slab.UniqueId, slab.Name)).ToArray(),
            floors.Select(floor => new CommandCandidate(floor.UniqueId, floor.Name)).ToArray())];
        var loops = OutlineLoops(args.Boundary, level.ProjectElevation);
        var expectedArea = CommandGeometry.PolygonAreaMm2(args.Boundary);
        Floor? slab = null;
        ObservedFoundationSlab Observe(Floor created) => new(created.UniqueId, UniqueIdOf(d, created.LevelId), created.FloorType.UniqueId, created.FloorType.Name,
            created.FloorType.IsFoundationSlab, AreaParameter(created), LengthParameter(created, BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM));
        return new WritePlan(
            () =>
            {
                var created = Floor.Create(d, loops, type.Id, level.Id, true, null, 0.0);
                slab = created;
                if (args.HeightOffset is { } offset) SetHeightOffset(created, BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM, offset, "foundation slab");
            },
            () => slab is { IsValidObject: true } created
                ? CommandReadbackFoundationSlab.Slab(level.UniqueId, type.UniqueId, expectedArea, args.HeightOffset?.Millimetres, Observe(created))
                : "the foundation slab no longer exists",
            () => CommandReadbackFoundationSlab.SlabJson(Observe(slab!)),
            () => new[] { slab!.UniqueId },
            Array.Empty<string>);
    }
}
