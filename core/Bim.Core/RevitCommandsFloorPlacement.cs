using System.Globalization;
using System.Text.Json;
namespace Bim.Core;

// floor.create height_offset_mm and slope (P9-10): a floor raised or lowered from its level, and one slope for the whole
// floor drawn as a slope arrow. Both are optional; a request without them binds, hashes and runs as before. The height
// offset rule is shared with ceiling.create (RevitCommandsCeiling.cs). Vendor-free like every RevitCommands*.cs file.

// The floor's top face passes through the level (plus the height offset) under Tail and rises from Tail towards Head at
// Slope from the horizontal. Only Tail and the direction to Head matter, not the arrow's length.
public sealed record FloorSlope(Point2 Tail, Point2 Head, Angle Slope)
{
    // Signed plan distance from the tail to the point, along the arrow, in millimetres.
    public double RunMm(double xMm, double yMm)
    {
        double dx = Head.X.Millimetres - Tail.X.Millimetres, dy = Head.Y.Millimetres - Tail.Y.Millimetres;
        return ((xMm - Tail.X.Millimetres) * dx + (yMm - Tail.Y.Millimetres) * dy) / Math.Sqrt(dx * dx + dy * dy);
    }

    // Height of the top face at the point over its height at the tail.
    public double RiseMm(double xMm, double yMm) => Math.Tan(Slope.Radians) * RunMm(xMm, yMm);
}

public static class RevitFloorPlacementRules
{
    // Same cap as roof slopes: near 90 degrees the rise explodes.
    public const double MaxSlopeDeg = RevitCommandGeometryV2.MaxRoofSlopeDeg;

    // Height Offset From Level: the wall base offset rule (either sign, at most 9144000 mm either way).
    public static Length HeightOffset(double value, string field)
    {
        var offset = RevitUnits.Millimetres(value, field, allowNegative: true, allowZero: true);
        if (Math.Abs(value) > RevitCommandGeometry.MaxRevitLengthMm) throw new RevitCommandException(RevitCommandCodes.LengthInvalid, field, "height offset beyond 9144000 mm (Revit's 30000 ft limit)");
        return offset;
    }

    public static Angle SlopeAngle(double degrees, string field)
    {
        var angle = RevitUnits.Degrees(degrees, field);
        if (!(degrees > 0 && degrees <= MaxSlopeDeg)) throw new RevitCommandException(RevitCommandCodes.AngleInvalid, field, "slope must be greater than 0 and at most 85 degrees; omit slope for a flat floor, swap tail and head to slope the other way");
        return angle;
    }

    // Every outline vertex of the sloped top face within 9144000 mm of the level, offset included.
    public static void CheckExtent(FloorSlope slope, double offsetMm, IReadOnlyList<Point2> boundary, string field)
    {
        foreach (var point in boundary)
        {
            var height = offsetMm + slope.RiseMm(point.X.Millimetres, point.Y.Millimetres);
            if (!(Math.Abs(height) <= RevitCommandGeometry.MaxRevitLengthMm))
                throw new RevitCommandException(RevitCommandCodes.AngleInvalid, field, "the floor would reach " + height.ToString("R", CultureInfo.InvariantCulture) + " mm from its level, beyond 9144000 mm (Revit's 30000 ft limit)");
        }
    }
}

public static partial class RevitCommandCatalogue
{
    static (Length? HeightOffset, FloorSlope? Slope) BindFloorPlacement(JsonElement args, IReadOnlyList<Point2> boundary)
    {
        Length? heightOffset = args.TryGetProperty("height_offset_mm", out var offset) ? RevitFloorPlacementRules.HeightOffset(Number(offset), "args.height_offset_mm") : null;
        if (!args.TryGetProperty("slope", out var element)) return (heightOffset, null);
        var tail = Coordinates(element, "tail", "args.slope.tail");
        var head = Coordinates(element, "head", "args.slope.head");
        RevitCommandGeometry.CheckLine(tail.X, tail.Y, head.X, head.Y, "args.slope");
        if (RevitCommandGeometry.Distance(tail.X, tail.Y, head.X, head.Y) > RevitCommandGeometry.MaxRevitLengthMm)
            throw new RevitCommandException(RevitCommandCodes.LengthInvalid, "args.slope", "slope arrow longer than 9144000 mm (Revit's 30000 ft limit); its length does not change the slope");
        var slope = new FloorSlope(ToPoint(tail), ToPoint(head), RevitFloorPlacementRules.SlopeAngle(Number(element.GetProperty("slope_deg")), "args.slope.slope_deg"));
        RevitFloorPlacementRules.CheckExtent(slope, heightOffset?.Millimetres ?? 0, boundary, "args.slope.slope_deg");
        return (heightOffset, slope);
    }
}
