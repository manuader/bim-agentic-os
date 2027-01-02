using System.Globalization;
using System.Text.Json;
namespace Bim.Core;

// foundation.create_slab (P9-82): one structural foundation slab (Revit's Structural Foundation: Slab) from a closed
// outline on a level, of a floor type that is a foundation slab type (FloorType.IsFoundationSlab), through
// Floor.Create(..., isStructural: true, ...). Same envelope (protocol_version 1), schema subset, outline rules as
// floor.create, copies-only guard and operation_id receipts as the earlier catalogue parts. Vendor-free like every
// RevitCommands*.cs file; the add-in executor (CommandsExecutorFoundationSlab.cs) consumes these types, and the
// vendor-free type rule and the readback are in the add-in's CommandsFoundationSlab.cs.

// Type: a foundation slab type by name or UniqueId, or null for the first foundation slab type by name (ordinal).
// HeightOffset: Height Offset From Level, null when not asked (Revit's default, 0).
public sealed record FoundationSlabCreateArgs(string Level, string? Type, IReadOnlyList<Point2> Boundary, Length? HeightOffset = null) : RevitCommandArgs;

public static class RevitFoundationSlabRules
{
    public const string Command = "foundation.create_slab";
    // The Height Offset From Level is read back within this distance.
    public const double OffsetToleranceMm = 0.5;
}

// Executor-produced: only Revit knows which floor types are foundation slab types.
public static class RevitFoundationSlabCodes
{
    // The document has no floor type that is a foundation slab type (nothing was written).
    public const string TypeMissing = "foundation_slab_type_missing";
    // The type asked for is a floor type, but not a foundation slab type.
    public const string TypeNotFoundationSlab = "type_not_foundation_slab";

    public static IReadOnlyList<string> All { get; } = new[] { TypeMissing, TypeNotFoundationSlab };
}

public static partial class RevitCommandCatalogue
{
    // Built on first use, after every static field of every part exists (the v1 schema helpers are reused).
    static readonly Lazy<IReadOnlyList<RevitCommandSpec>> FoundationSlabSpecs = new(BuildFoundationSlabs);

    public static IReadOnlyList<RevitCommandSpec> FoundationSlabs => FoundationSlabSpecs.Value;

    static IReadOnlyList<RevitCommandSpec> BuildFoundationSlabs()
    {
        var schema = Fill("""{"type":"object","properties":{"level":@0@,"type":@1@,"boundary":{"type":"array","description":"Closed outline as [x, y] millimetre vertices; the closing edge is implicit; must not self-intersect","items":@2@,"minItems":3,"maxItems":@3@},"height_offset_mm":{"type":"number","description":"Height Offset From Level in millimetres: the slab's top face above the level; may be negative (a slab below the level), at most 9144000 either way; default 0"}},"required":["level","boundary"],"additionalProperties":false}""",
            Reference("Level: name or UniqueId from revit_query_levels"),
            Reference("Foundation slab type (a floor type whose Foundation Slab flag is set, for example Foundation Slab: 300mm): name or UniqueId; optional, default the first foundation slab type by name. Ordinary floor types are refused"),
            Point, MaxBoundaryPoints.ToString(CultureInfo.InvariantCulture));
        return new[]
        {
            new RevitCommandSpec(RevitFoundationSlabRules.Command, true, "Create one structural foundation slab (Revit's Structural Foundation: Slab) on a level from a closed, non-self-intersecting outline in millimetres, of a foundation slab type (omit type for the first one by name), optionally offset from its level (height_offset_mm); "
                + "for example a 4000 x 3000 platform slab 300 mm below Level 1 is {level: \"Level 1\", boundary: [[0,0],[4000,0],[4000,3000],[0,3000]], height_offset_mm: -300}. "
                + "An outline of fewer than 3 points, crossing itself or of zero area is refused before Revit; a document without a foundation slab type (foundation_slab_type_missing) and an ordinary floor type (type_not_foundation_slab) are refused by the add-in before any write. "
                + "The slab's level, its type (a foundation slab type), its area within 1 mm2 and its height offset within 0.5 mm are read back. Allowed only on enabled test copies.", schema, BindFoundationSlab),
        };
    }

    static RevitCommandArgs BindFoundationSlab(JsonElement args)
    {
        var points = new List<(double X, double Y)>();
        var index = 0;
        foreach (var vertex in args.GetProperty("boundary").EnumerateArray())
        {
            points.Add(Coordinates(vertex, "args.boundary[" + index + "]"));
            index++;
        }
        var outline = RevitCommandGeometry.CheckBoundary(points, "args.boundary").Select(ToPoint).ToArray();
        Length? heightOffset = args.TryGetProperty("height_offset_mm", out var offset) ? RevitFloorPlacementRules.HeightOffset(Number(offset), "args.height_offset_mm") : null;
        var type = args.TryGetProperty("type", out var typeElement) ? typeElement.GetString() : null;
        return new FoundationSlabCreateArgs(args.GetProperty("level").GetString()!, type, outline, heightOffset);
    }
}
