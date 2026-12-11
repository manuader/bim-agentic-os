using System.Text.Json;
namespace Bim.Core;

// slab_edge.create (P9-19): signatures only (red); the contract follows.
public sealed record SlabEdgeRef(string FloorUid, int? Index, Point2? Start, Point2? End);
public sealed record SlabEdgeCreateArgs(string Type, IReadOnlyList<SlabEdgeRef> Edges, Length? VerticalOffset, Length? HorizontalOffset) : RevitCommandArgs;

public static class RevitSlabEdgeRules
{
    public const int MaxEdges = 64;
    public const int MaxIndex = 9999;
    public static void CheckDistinct(IReadOnlyList<SlabEdgeRef> edges) { }
}

public static class RevitSlabEdgeCodes
{
    public const string EdgeNotFloorTopEdge = "edge_not_floor_top_edge";
    public const string TypeNotSlabEdge = "type_not_slab_edge";
}

public static partial class RevitCommandCatalogue
{
    public static IReadOnlyList<RevitCommandSpec> SlabEdges => Array.Empty<RevitCommandSpec>();
}
