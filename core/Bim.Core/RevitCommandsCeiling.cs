using System.Globalization;
using System.Text.Json;
namespace Bim.Core;

// Ceiling commands (P9-10): query.ceiling_types and ceiling.create, a flat ceiling from a closed outline at a height
// above its level. Same envelope (protocol_version 1), schema subset, unit rules, copies-only guard and operation_id
// receipts as the earlier catalogue parts. Vendor-free like every RevitCommands*.cs file; the add-in executor
// (CommandsExecutorCeiling.cs) consumes these types.

// HeightOffset: Revit's Height Offset From Level; required, because a ceiling left at its level lies on the floor.
public sealed record CeilingCreateArgs(string Level, string Type, IReadOnlyList<Point2> Boundary, Length HeightOffset) : RevitCommandArgs;

public static partial class RevitCommandCatalogue
{
    // Built on first use, after every static field of every part exists (the v1 schema helpers are reused).
    static readonly Lazy<IReadOnlyList<RevitCommandSpec>> CeilingSpecs = new(BuildCeilings);

    public static IReadOnlyList<RevitCommandSpec> Ceilings => CeilingSpecs.Value;

    static IReadOnlyList<RevitCommandSpec> BuildCeilings()
    {
        var ceiling = Fill("""{"type":"object","properties":{"level":@0@,"type":@1@,"boundary":{"type":"array","description":"Closed outline as [x, y] millimetre vertices; the closing edge is implicit; must not self-intersect","items":@2@,"minItems":3,"maxItems":@3@},"height_offset_mm":{"type":"number","description":"Height Offset From Level in millimetres, for example 2600; may be negative, at most 9144000 either way"}},"required":["level","type","boundary","height_offset_mm"],"additionalProperties":false}""",
            Reference("Level: name or UniqueId from revit_query_levels"), Reference("Ceiling type: name, 'Family: Type' reference or UniqueId from revit_query_ceiling_types"), Point, MaxBoundaryPoints.ToString(CultureInfo.InvariantCulture));
        return new[]
        {
            new RevitCommandSpec("query.ceiling_types", false, "List the ceiling types available in the document with family, name, UniqueId and thickness in millimetres (null when the type has no layer structure). Read-only.", EmptySchema, _ => new EmptyQueryArgs()),
            new RevitCommandSpec("ceiling.create", true, "Create a flat ceiling of a given type from a closed, non-self-intersecting outline in millimetres, at a height offset from its level. Allowed only on enabled test copies.", ceiling, BindCeiling),
        };
    }

    static RevitCommandArgs BindCeiling(JsonElement args) =>
        new CeilingCreateArgs(args.GetProperty("level").GetString()!, args.GetProperty("type").GetString()!, BindOutline(args, "boundary"),
            RevitFloorPlacementRules.HeightOffset(Number(args.GetProperty("height_offset_mm")), "args.height_offset_mm"));
}
