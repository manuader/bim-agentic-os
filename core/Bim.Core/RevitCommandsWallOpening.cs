using System.Globalization;
using System.Text.Json;
namespace Bim.Core;

// wall_opening.create (P9-80): one rectangular opening cut through an existing straight wall (Revit's Wall Opening,
// Document.Create.NewOpening(wall, p1, p2)). Same envelope (protocol_version 1), schema subset, unit rules, copies-only
// guard and operation_id receipts as the earlier catalogue parts. Vendor-free like every RevitCommands*.cs file; the
// add-in executor (CommandsExecutorWallOpening.cs) consumes these types, and the Autodesk-free host and box rules and the
// readback are in runtimes/revit-native/CommandsWallOpening.cs.

// The opening in the wall's own frame, in millimetres: Offset along the wall's location line from its start (its first
// end), Width along it from there; Bottom and Top above the wall's base (its base level plus its Base Offset).
public sealed record WallOpeningCreateArgs(string WallUid, Length Offset, Length Width, Length Bottom, Length Top) : RevitCommandArgs;

public static class RevitWallOpeningRules
{
    public const string Command = "wall_opening.create";
    // Width and height of the opening: at least Revit's shortest curve, as for every other catalogue length.
    public const double MinSizeMm = RevitCommandGeometry.MinSegmentMm;
    // The opening box is read back within this distance on each of its four sides.
    public const double ToleranceMm = 1.0;
}

// Executor-produced: only Revit knows what the host is, its location line and its height.
public static class RevitWallOpeningCodes
{
    // The element is not a wall (a floor, a door ...) or is a curtain wall, or the wall has no location line.
    public const string HostNotWall = "host_not_wall";
    // The wall's location line is not a straight line (an arc or another curve).
    public const string HostWallCurved = "host_wall_curved";
    // The box runs past the wall's length along its location line, or its top is above the wall's height.
    public const string OpeningOutsideWall = "opening_outside_wall";

    public static IReadOnlyList<string> All { get; } = new[] { HostNotWall, HostWallCurved, OpeningOutsideWall };
}

public static partial class RevitCommandCatalogue
{
    // Built on first use, after every static field of every part exists (the v1 schema helpers are reused).
    static readonly Lazy<IReadOnlyList<RevitCommandSpec>> WallOpeningSpecs = new(BuildWallOpenings);

    public static IReadOnlyList<RevitCommandSpec> WallOpenings => WallOpeningSpecs.Value;

    static IReadOnlyList<RevitCommandSpec> BuildWallOpenings()
    {
        const string Size = """{"type":"number","description":"@D@ in millimetres, 0 or more, at most 9144000"}""";
        var schema = Fill("""{"type":"object","properties":{"wall_uid":@0@,"offset_mm":@1@,"width_mm":@2@,"bottom_mm":@3@,"top_mm":@4@},"required":["wall_uid","offset_mm","width_mm","bottom_mm","top_mm"],"additionalProperties":false}""",
            UniqueIdSchema,
            Size.Replace("@D@", "Where the opening starts: the distance along the wall's location line from its start (the wall's first end)", StringComparison.Ordinal),
            Size.Replace("@D@", "Opening width along the location line, at least 1.2 mm; offset_mm + width_mm must not pass the wall's length", StringComparison.Ordinal),
            Size.Replace("@D@", "Bottom of the opening above the wall's base (its base level plus its Base Offset)", StringComparison.Ordinal),
            Size.Replace("@D@", "Top of the opening above the wall's base, at least 1.2 mm above bottom_mm and not above the wall's height", StringComparison.Ordinal));
        return new[]
        {
            new RevitCommandSpec(RevitWallOpeningRules.Command, true, "Cut one rectangular opening (Revit's Wall Opening) through an existing straight wall, given by the wall's UniqueId, where the opening starts along the wall's location line (offset_mm from its start), its width, and its bottom and top above the wall's base (base level plus Base Offset), all in millimetres; "
                + "for example a 1200 x 1200 opening 1000 mm from the start of a 3000 mm high wall with its sill at 900 is {offset_mm: 1000, width_mm: 1200, bottom_mm: 900, top_mm: 2100}. "
                + "A width or height under 1.2 mm is refused before Revit; an element that is not a wall or a curtain wall (host_not_wall), a curved wall (host_wall_curved), and a box past the wall's length or above its height (opening_outside_wall) are refused by the add-in before any write. "
                + "The host wall and the opening box are read back within 1 mm. Allowed only on enabled test copies.", schema, BindWallOpening),
        };
    }

    static RevitCommandArgs BindWallOpening(JsonElement args)
    {
        Length Size(string name)
        {
            var field = "args." + name;
            var value = RevitUnits.Millimetres(Number(args.GetProperty(name)), field, allowNegative: false, allowZero: true);
            if (value.Millimetres > RevitCommandGeometry.MaxRevitLengthMm) throw new RevitCommandException(RevitCommandCodes.LengthInvalid, field, "beyond 9144000 mm (Revit's 30000 ft limit)");
            return value;
        }
        var offset = Size("offset_mm");
        var width = Size("width_mm");
        var bottom = Size("bottom_mm");
        var top = Size("top_mm");
        if (width.Millimetres < RevitWallOpeningRules.MinSizeMm) throw new RevitCommandException(RevitCommandCodes.LengthInvalid, "args.width_mm", "width under 1.2 mm");
        if (top.Millimetres - bottom.Millimetres < RevitWallOpeningRules.MinSizeMm)
            throw new RevitCommandException(RevitCommandCodes.LengthInvalid, "args.top_mm", "top_mm " + OpeningMm(top.Millimetres) + " is not at least 1.2 mm above bottom_mm " + OpeningMm(bottom.Millimetres) + ": the opening's height is under 1.2 mm");
        if (offset.Millimetres + width.Millimetres > RevitCommandGeometry.MaxRevitLengthMm) throw new RevitCommandException(RevitCommandCodes.LengthInvalid, "args.width_mm", "offset_mm + width_mm beyond 9144000 mm (Revit's 30000 ft limit)");
        return new WallOpeningCreateArgs(args.GetProperty("wall_uid").GetString()!, offset, width, bottom, top);
    }

    static string OpeningMm(double value) => value.ToString("R", CultureInfo.InvariantCulture);
}
