using System.Globalization;
using System.Text.Json;
namespace Bim.Core;

// slab_edge.create (P9-19): one slab edge (a hosted sweep of a slab edge type's profile) along one or more straight top
// edges of floors. Same envelope (protocol_version 1), schema subset, unit rules, copies-only guard and operation_id
// receipts as the earlier catalogue parts. Vendor-free like every RevitCommands*.cs file; the add-in executor
// (CommandsExecutorSlabEdge.cs) consumes these types and finds the edges on the floors.

// One floor top edge: Index of the floor's outer boundary curve it lies over (0 is the first edge of the boundary as
// floor.create was given it; openings in the sketch, and separate outlines within the boundary's box, are not
// numbered), or Start and End, its two ends in plan, each within 1 mm (a distance) of the edge's ends. Exactly one of
// the two forms is set.
public sealed record SlabEdgeRef(string FloorUid, int? Index, Point2? Start, Point2? End);
// Offsets: Vertical and Horizontal Profile Offset in millimetres; null leaves the value Revit gives.
public sealed record SlabEdgeCreateArgs(string Type, IReadOnlyList<SlabEdgeRef> Edges, Length? VerticalOffset, Length? HorizontalOffset) : RevitCommandArgs;

public static class RevitSlabEdgeRules
{
    public const int MaxEdges = 64;
    public const int MaxIndex = 9999;

    // A floor and an edge of it named twice in one request: same floor (UniqueId ignoring case) and same index, or the
    // same two ends in either order. An index and a line naming the same edge are found by the add-in.
    public static void CheckDistinct(IReadOnlyList<SlabEdgeRef> edges)
    {
        for (var j = 1; j < edges.Count; j++)
            for (var i = 0; i < j; i++)
                if (Same(edges[i], edges[j]))
                    throw new RevitCommandException(RevitCommandCodes.ArgsInvalid, "args.edges[" + j.ToString(CultureInfo.InvariantCulture) + "]", "the same floor edge as args.edges[" + i.ToString(CultureInfo.InvariantCulture) + "]; name each edge once");
    }

    static bool Same(SlabEdgeRef a, SlabEdgeRef b)
    {
        if (!string.Equals(a.FloorUid, b.FloorUid, StringComparison.OrdinalIgnoreCase)) return false;
        if (a.Index is { } first && b.Index is { } second) return first == second;
        if (a.Start is { } aStart && a.End is { } aEnd && b.Start is { } bStart && b.End is { } bEnd)
            return (Equal(aStart, bStart) && Equal(aEnd, bEnd)) || (Equal(aStart, bEnd) && Equal(aEnd, bStart));
        return false;
    }

    static bool Equal(Point2 a, Point2 b) => a.X.Millimetres == b.X.Millimetres && a.Y.Millimetres == b.Y.Millimetres;
}

// Executor-produced: only Revit knows what a floor's top edges are and what kind of type a reference names.
public static class RevitSlabEdgeCodes
{
    // The element is not a floor, the index is past the floor's sketch, the sketch edge is curved, or no straight top
    // edge of the floor lies there; nothing is created.
    public const string EdgeNotFloorTopEdge = "edge_not_floor_top_edge";
    // The type reference names an element type that is not a slab edge type (a floor type, a wall type ...).
    public const string TypeNotSlabEdge = "type_not_slab_edge";
}

public static partial class RevitCommandCatalogue
{
    // Built on first use, after every static field of every part exists (the v1 schema helpers are reused).
    static readonly Lazy<IReadOnlyList<RevitCommandSpec>> SlabEdgeSpecs = new(BuildSlabEdges);

    public static IReadOnlyList<RevitCommandSpec> SlabEdges => SlabEdgeSpecs.Value;

    static IReadOnlyList<RevitCommandSpec> BuildSlabEdges()
    {
        static string Count(int value) => value.ToString(CultureInfo.InvariantCulture);
        const string Offset = """{"type":"number","description":"@D@ in millimetres; may be negative, at most 9144000 either way; omit to keep the value Revit gives (0)"}""";
        var byIndex = Fill("""{"type":"object","description":"A top edge by its place in the floor's boundary","properties":{"floor_uid":@0@,"index":{"type":"integer","description":"0-based index of the edge in the floor's outer boundary, in the order floor.create was given it (edge i runs from vertex i to vertex i + 1), 0 to @1@; edges of openings, or of separate outlines within the outer boundary's box, in the floor's sketch are not numbered: pick them by line"}},"required":["floor_uid","index"],"additionalProperties":false}""",
            UniqueIdSchema, Count(RevitSlabEdgeRules.MaxIndex));
        var byLine = Fill("""{"type":"object","description":"A straight top edge picked by its two ends in plan, in either order, each end within 1 mm of the edge's end (a distance in plan)","properties":{"floor_uid":@0@,"line":{"type":"array","description":"[[x, y], [x, y]] in millimetres, at least 1.2 mm apart","items":@1@,"minItems":2,"maxItems":2}},"required":["floor_uid","line"],"additionalProperties":false}""",
            UniqueIdSchema, Point);
        var schema = Fill("""{"type":"object","properties":{"type":@0@,"edges":{"type":"array","description":"The floor top edges the slab edge runs along, 1 to @3@, each named once; straight edges only","items":{"oneOf":[@1@,@2@]},"minItems":1,"maxItems":@3@},"vertical_offset_mm":@4@,"horizontal_offset_mm":@5@},"required":["type","edges"],"additionalProperties":false}""",
            Reference("Slab edge type: Family: Type, type name or UniqueId from revit_query_family_symbols with category slab_edge"), byIndex, byLine, Count(RevitSlabEdgeRules.MaxEdges),
            Offset.Replace("@D@", "Vertical Profile Offset: the profile moved up (down when negative) from the edge", StringComparison.Ordinal),
            Offset.Replace("@D@", "Horizontal Profile Offset: the profile moved out from (into, when negative) the floor", StringComparison.Ordinal));
        return new[]
        {
            new RevitCommandSpec("slab_edge.create", true, "Create one slab edge of a slab edge type along one or more straight top edges of floors, each given by the floor's UniqueId and the edge's index in the floor's boundary or its two ends in plan, with optional vertical and horizontal profile offsets in millimetres. "
                + "An element that is not a floor, an edge that is not a straight top edge of the floor, or a type that is not a slab edge type is refused. The host floors, the edges, the type and the profile offsets are read back. Allowed only on enabled test copies.", schema, BindSlabEdge),
        };
    }

    static RevitCommandArgs BindSlabEdge(JsonElement args)
    {
        var edges = new List<SlabEdgeRef>();
        foreach (var item in args.GetProperty("edges").EnumerateArray())
        {
            var field = "args.edges[" + edges.Count.ToString(CultureInfo.InvariantCulture) + "]";
            var floor = item.GetProperty("floor_uid").GetString()!;
            if (item.TryGetProperty("index", out var indexElement))
            {
                if (!indexElement.TryGetInt32(out var index) || index < 0 || index > RevitSlabEdgeRules.MaxIndex)
                    throw new RevitCommandException(RevitCommandCodes.ArgsInvalid, field + ".index", "an edge index from 0 to " + RevitSlabEdgeRules.MaxIndex.ToString(CultureInfo.InvariantCulture));
                edges.Add(new SlabEdgeRef(floor, index, null, null));
                continue;
            }
            var line = item.GetProperty("line");
            var start = Coordinates(line[0], field + ".line[0]");
            var end = Coordinates(line[1], field + ".line[1]");
            if (!(RevitCommandGeometry.Distance(start.X, start.Y, end.X, end.Y) >= RevitCommandGeometry.MinSegmentMm))
                throw new RevitCommandException(RevitCommandCodes.CurveTooShort, field + ".line", "the two ends are less than 1.2 mm apart");
            edges.Add(new SlabEdgeRef(floor, null, ToPoint(start), ToPoint(end)));
        }
        RevitSlabEdgeRules.CheckDistinct(edges);
        return new SlabEdgeCreateArgs(args.GetProperty("type").GetString()!, edges, NullableOffset(args, "vertical_offset_mm"), NullableOffset(args, "horizontal_offset_mm"));
    }

    static Length? NullableOffset(JsonElement args, string name) => args.TryGetProperty(name, out _) ? OptionalOffset(args, name) : null;
}
