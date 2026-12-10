using Bim.Core;
using System.Globalization;
using System.Text;
using System.Text.Json;
namespace Bim.Revit;

// floor.create with height_offset_mm or slope (P9-10): expected heights and area, readback checks and readback JSON, in
// millimetres. Autodesk-free on purpose: tests/revit-commands source-links this file. CommandsExecutorFloorPlacement.cs
// reads the Revit facts. A floor.create without either argument never comes here: CommandReadback.Floor / FloorJson.

// A plane as Revit reports a planar face: a point in model millimetres and the outward unit normal.
public sealed record PlaneMm(double X, double Y, double Z, double NormalX, double NormalY, double NormalZ);
// HeightOffsetMm: the floor's Height Offset From Level parameter, null when unreadable. TopFaces: every top face of the
// created solid, null for one that is not planar.
public sealed record ObservedFloorPlacement(double? HeightOffsetMm, IReadOnlyList<PlaneMm?> TopFaces);

public static class CommandRulesFloorPlacement
{
    // Largest distance between the requested and the observed top face, measured vertically at every outline vertex and
    // at both arrow ends.
    public const double HeightToleranceMm = 0.1;
    // A sloped area goes through the cosine twice (Revit's and ours).
    public const double SlopedAreaRelativeTolerance = 1e-6;

    // The slope number passed to Floor.Create: rise over run, the tangent of the angle (45 degrees = 1), not radians.
    // Evidence, in decreasing order: the Revit API Developer's Guide says of the predecessor NewSlab(slopedArrow, slope)
    // "the unit for the slope parameter in NewSlab() is rise/run", and The Building Coder 1121 shows a slab made with
    // 0.5; ROOF_SLOPE and FootPrintRoof.SlopeAngle hold the same ratio. The reference page of Floor.Create itself only
    // says "The slope angle" and its sample passes Math.PI / 2, which as radians would be a vertical floor. So the
    // reading is inferred, not documented, for this overload: the readback measures the created top face instead of
    // trusting the number, and a wrong reading rolls the floor back.
    public static double SlopeNumber(Angle slope) => Math.Tan(slope.Radians);

    // Area of the sloped top face (what HOST_AREA_COMPUTED reports): the plan area over the cosine of the slope.
    public static double ExpectedAreaMm2(FloorCreateArgs args)
    {
        var plan = CommandGeometry.PolygonAreaMm2(args.Boundary);
        return args.Slope is { } slope ? plan / Math.Cos(slope.Slope.Radians) : plan;
    }

    // Model height of the requested top face at a plan point.
    public static double ExpectedTopMm(FloorCreateArgs args, double levelElevationMm, double xMm, double yMm) =>
        levelElevationMm + (args.HeightOffset?.Millimetres ?? 0) + (args.Slope?.RiseMm(xMm, yMm) ?? 0);

    // Height of the plane at a plan point; NaN for a vertical plane.
    public static double HeightAtMm(PlaneMm plane, double xMm, double yMm) =>
        Math.Abs(plane.NormalZ) > 1e-9 ? plane.Z - (plane.NormalX * (xMm - plane.X) + plane.NormalY * (yMm - plane.Y)) / plane.NormalZ : double.NaN;

    public static double SlopeDegrees(PlaneMm plane) =>
        Math.Atan2(Math.Sqrt(plane.NormalX * plane.NormalX + plane.NormalY * plane.NormalY), Math.Abs(plane.NormalZ)) * 180 / Math.PI;
}

// The check returns null when the readback matches, else a plain-English mismatch; the executor then rolls the whole
// transaction group back and answers transaction_failed with that text.
public static class CommandReadbackFloorPlacement
{
    static string F(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    static string R(double value) => F(Math.Round(value, 4));

    public static string? Placed(string levelUid, string typeUid, double levelElevationMm, FloorCreateArgs args, ObservedFloor observed, ObservedFloorPlacement placement)
    {
        // A requested offset must read back; without one the parameter is only reported. Either way the measured top face
        // pins the heights (P9-13: also for a flat floor, so a parameter that did not move the floor is a mismatch).
        if (args.HeightOffset is { } offset && (placement.HeightOffsetMm is not { } actual || !CommandGeometry.Near(actual, offset.Millimetres)))
            return "floor height offset is " + (placement.HeightOffsetMm is { } o ? F(o) : "unreadable") + " mm, expected " + F(offset.Millimetres);
        if (args.Slope is null)
            return CommandReadback.Floor(levelUid, typeUid, CommandRulesFloorPlacement.ExpectedAreaMm2(args), observed) ?? TopFace(levelElevationMm, args, placement.TopFaces);
        if (observed.LevelUid != levelUid) return "floor level is " + observed.LevelUid + ", expected " + levelUid;
        if (observed.TypeUid != typeUid) return "floor type is " + observed.TypeUid + ", expected " + typeUid;
        if (TopFace(levelElevationMm, args, placement.TopFaces) is { } mismatch) return mismatch;
        var expected = CommandRulesFloorPlacement.ExpectedAreaMm2(args);
        if (observed.AreaMm2 is not { } area || !(Math.Abs(area - expected) <= 1 + CommandRulesFloorPlacement.SlopedAreaRelativeTolerance * expected))
            return "floor area is " + (observed.AreaMm2 is { } a ? F(a) : "unreadable") + " mm2, expected " + F(expected) + " (the plan area over the cosine of the slope)";
        return null;
    }

    static string? TopFace(double levelElevationMm, FloorCreateArgs args, IReadOnlyList<PlaneMm?> faces)
    {
        if (faces.Count == 0) return "the floor has no readable top face";
        var points = (args.Slope is { } slope ? args.Boundary.Append(slope.Tail).Append(slope.Head) : args.Boundary).Select(point => (X: point.X.Millimetres, Y: point.Y.Millimetres)).ToArray();
        foreach (var face in faces)
        {
            if (face is null) return "the top face of the floor is not planar";
            foreach (var (x, y) in points)
            {
                double expected = CommandRulesFloorPlacement.ExpectedTopMm(args, levelElevationMm, x, y), actual = CommandRulesFloorPlacement.HeightAtMm(face, x, y);
                if (!(Math.Abs(actual - expected) <= CommandRulesFloorPlacement.HeightToleranceMm))
                    return "the floor's top face slopes " + R(CommandRulesFloorPlacement.SlopeDegrees(face)) + " degrees and is at " + R(actual) + " mm at (" + F(x) + ", " + F(y) + "), expected "
                        + (args.Slope is { } requested ? F(requested.Slope.Degrees) + " degrees rising from tail to head" : "a flat floor") + " and " + R(expected) + " mm";
            }
        }
        return null;
    }

    // ---- Readback JSON (snake_case, millimetres): the floor.create members, then height_offset_mm and, with a slope,
    // what was measured on the top face (heights in the frame of a level's project elevation) ----
    public static string FloorJson(FloorCreateArgs args, ObservedFloor floor, ObservedFloorPlacement placement)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            void Number(string name, double? value)
            {
                if (value is { } number && double.IsFinite(number)) writer.WriteNumber(name, number); else writer.WriteNull(name);
            }
            writer.WriteStartObject();
            writer.WriteStartObject("floor");
            writer.WriteString("unique_id", floor.UniqueId);
            writer.WriteString("level_unique_id", floor.LevelUid);
            writer.WriteString("type_unique_id", floor.TypeUid);
            Number("area_mm2", floor.AreaMm2);
            Number("height_offset_mm", placement.HeightOffsetMm);
            if (args.Slope is { } slope)
            {
                var top = placement.TopFaces.FirstOrDefault();
                double? At(Point2 point) => top is null ? null : CommandRulesFloorPlacement.HeightAtMm(top, point.X.Millimetres, point.Y.Millimetres);
                writer.WriteStartObject("slope");
                Number("slope_deg", top is null ? null : CommandRulesFloorPlacement.SlopeDegrees(top));
                Number("top_at_tail_mm", At(slope.Tail));
                Number("top_at_head_mm", At(slope.Head));
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }
}
