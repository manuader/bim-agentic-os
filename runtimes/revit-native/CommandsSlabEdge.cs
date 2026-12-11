using Bim.Core;
namespace Bim.Revit;

// slab_edge.create (P9-19): signatures only (red); the rules follow.
public sealed record SlabEdgeTypeCandidate(string UniqueId, string Name, string Family, bool IsSlabEdge, string Kind);
public sealed record SlabEdgeSketchCurve(bool Straight, PlanPoint Start, PlanPoint End);
public sealed record SlabEdgeTopEdge(int Key, Vec3 Start, Vec3 End);
public sealed record SlabEdgeFloorFacts(string UniqueId, string? NotFloor, IReadOnlyList<SlabEdgeSketchCurve> Sketch, IReadOnlyList<SlabEdgeTopEdge> TopEdges);
public sealed record ResolvedSlabEdge(string FloorUid, int? SketchIndex, SlabEdgeTopEdge Edge);
public sealed record ObservedSlabEdge(string UniqueId, string? TypeUid, IReadOnlyList<string> HostFloorUids, double? VerticalOffsetMm, double? HorizontalOffsetMm, Vec3? BoxMin, Vec3? BoxMax);

public static class CommandRulesSlabEdge
{
    public const double PlanToleranceMm = 1.0;
    public static int PickType(IReadOnlyList<SlabEdgeTypeCandidate> types, string reference) => -1;
    public static ResolvedSlabEdge Pick(SlabEdgeFloorFacts floor, SlabEdgeRef edge, string field) => new(floor.UniqueId, null, new SlabEdgeTopEdge(-1, new Vec3(0, 0, 0), new Vec3(0, 0, 0)));
    public static void CheckDistinct(IReadOnlyList<ResolvedSlabEdge> edges) { }
    public static IReadOnlyList<string> Floors(IReadOnlyList<ResolvedSlabEdge> edges) => Array.Empty<string>();
}

public static class CommandReadbackSlabEdge
{
    public const double OffsetToleranceMm = 0.01;
    public const double BoxToleranceMm = 1.0;
    public static string? SlabEdge(SlabEdgeCreateArgs args, string typeUid, IReadOnlyList<ResolvedSlabEdge> edges, ObservedSlabEdge observed) => null;
    public static string SlabEdgeJson(IReadOnlyList<ResolvedSlabEdge> edges, ObservedSlabEdge observed) => """{"slab_edge":{"edges":[]}}""";
}
