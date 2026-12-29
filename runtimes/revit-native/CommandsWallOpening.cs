using Bim.Core;
using System.Globalization;
using System.Text;
using System.Text.Json;
namespace Bim.Revit;

// wall_opening.create (P9-80) executor decisions, readback check and readback JSON, in millimetres in the wall's own
// frame: u along the location line from its start, z above the wall's base (its base level's project elevation plus its
// Base Offset). Autodesk-free on purpose: tests/revit-commands source-links this file. CommandsExecutorWallOpening.cs
// reads the Revit facts (lengths converted with UnitUtils) and calls the Revit API.

// What the add-in finds at the wall_uid. NotWallKind: null for a Wall, else what the element is ("Floor (Floors)");
// WallKind: WallType.Kind (Basic, Curtain, Stacked); HasLocationCurve: the wall has a LocationCurve; Straight: that
// curve is a Line.
public sealed record WallOpeningHostFacts(string UniqueId, string? NotWallKind, string? WallKind, bool HasLocationCurve, bool Straight);
// An opening box in the wall's frame, in millimetres.
public sealed record WallOpeningBoxMm(double UMin, double UMax, double ZMin, double ZMax);
// What Revit reports for the opening made. HostUid: Opening.Host; IsRectBoundary: Opening.IsRectBoundary; BoxSource:
// where Box was read (boundary_rect, the two corners of Opening.BoundaryRect, or bounding_box, the element's bounding
// box), null with no box.
public sealed record ObservedWallOpening(string UniqueId, string? HostUid, bool IsRectBoundary, string? BoxSource, WallOpeningBoxMm? Box);

public static class CommandRulesWallOpening
{
    public const string BoundaryRectSource = "boundary_rect";
    public const string BoundingBoxSource = "bounding_box";
    // The box is checked against the wall's length and height without slack beyond rounding: an opening that ends
    // exactly at the wall's end or top is allowed.
    const double BoundsSlackMm = 1e-6;

    static string F(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    // Refuses, before any write, an element that is not a straight wall that can take a rectangular opening.
    public static void CheckHost(WallOpeningHostFacts host)
    {
        if (host.NotWallKind is { } kind)
            throw new RevitCommandException(RevitWallOpeningCodes.HostNotWall, "args.wall_uid", "the element is a " + kind + ", not a wall; wall_opening.create cuts openings in straight walls only");
        if (host.WallKind == "Curtain")
            throw new RevitCommandException(RevitWallOpeningCodes.HostNotWall, "args.wall_uid", "the wall is a curtain wall, which takes no wall opening (change a panel to an empty panel or a door panel instead)");
        if (!host.HasLocationCurve)
            throw new RevitCommandException(RevitWallOpeningCodes.HostNotWall, "args.wall_uid", "the wall has no location line to measure the opening along");
        if (!host.Straight)
            throw new RevitCommandException(RevitWallOpeningCodes.HostWallCurved, "args.wall_uid", "the wall is curved (its location line is not a straight line); wall_opening.create cuts openings in straight walls only");
    }

    // The requested box: u from offset_mm to offset_mm + width_mm, z from bottom_mm to top_mm.
    public static WallOpeningBoxMm Requested(WallOpeningCreateArgs args) =>
        new(args.Offset.Millimetres, args.Offset.Millimetres + args.Width.Millimetres, args.Bottom.Millimetres, args.Top.Millimetres);

    // Refuses, before any write, a box that runs past the wall's length along its location line or above its height
    // (heightMm: the wall's height above its base; null when Revit gives none).
    public static void CheckBox(WallOpeningBoxMm box, double wallLengthMm, double? wallHeightMm)
    {
        if (box.UMax > wallLengthMm + BoundsSlackMm)
            throw new RevitCommandException(RevitWallOpeningCodes.OpeningOutsideWall, box.UMin >= wallLengthMm ? "args.offset_mm" : "args.width_mm",
                "the opening runs along the wall from " + F(box.UMin) + " to " + F(box.UMax) + " mm, past the wall's length " + F(wallLengthMm) + " mm (its location line); move it or make it narrower");
        if (wallHeightMm is not { } height)
            throw new RevitCommandException(RevitCommandCodes.ArgsInvalid, "args.wall_uid", "Revit gives no height for the wall, so the opening's top cannot be checked against it");
        if (box.ZMax > height + BoundsSlackMm)
            throw new RevitCommandException(RevitWallOpeningCodes.OpeningOutsideWall, "args.top_mm",
                "the opening's top " + F(box.ZMax) + " mm is above the wall's height " + F(height) + " mm (above its base: base level plus Base Offset); lower it or make it shorter");
    }

    // The u/z box of a set of corners (two diagonal corners, or the eight corners of a bounding box).
    public static WallOpeningBoxMm Box(IEnumerable<(double U, double Z)> corners)
    {
        var points = corners.ToArray();
        if (points.Length == 0) throw new ArgumentException("no corners", nameof(corners));
        return new WallOpeningBoxMm(points.Min(p => p.U), points.Max(p => p.U), points.Min(p => p.Z), points.Max(p => p.Z));
    }
}

// Returns null when the readback matches, else a plain-English mismatch; the executor then rolls the whole transaction
// group back and answers transaction_failed with that text.
public static class CommandReadbackWallOpening
{
    static string F(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    static string Box(WallOpeningBoxMm box) => "u " + F(Math.Round(box.UMin, 1)) + " to " + F(Math.Round(box.UMax, 1)) + ", z " + F(Math.Round(box.ZMin, 1)) + " to " + F(Math.Round(box.ZMax, 1)) + " mm";

    public static string? Opening(string wallUid, WallOpeningBoxMm requested, ObservedWallOpening observed)
    {
        if (!string.Equals(observed.HostUid, wallUid, StringComparison.OrdinalIgnoreCase)) return "the opening's host is " + (observed.HostUid ?? "none") + ", expected wall " + wallUid;
        if (observed.Box is not { } box) return "the opening has neither a rectangular boundary nor a bounding box to read its box from";
        var t = RevitWallOpeningRules.ToleranceMm;
        if (!(Math.Abs(box.UMin - requested.UMin) <= t && Math.Abs(box.UMax - requested.UMax) <= t && Math.Abs(box.ZMin - requested.ZMin) <= t && Math.Abs(box.ZMax - requested.ZMax) <= t))
            return "the opening reads back as " + Box(box) + " (" + (observed.BoxSource ?? "no source") + "), expected " + Box(requested) + " within " + F(t) + " mm on each side";
        return null;
    }

    // ---- Readback JSON (snake_case, millimetres in the wall's frame) ----

    public static string OpeningJson(ObservedWallOpening observed, double wallLengthMm, double? wallHeightMm)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartObject("wall_opening");
            writer.WriteString("unique_id", observed.UniqueId);
            if (observed.HostUid is null) writer.WriteNull("host_wall_unique_id"); else writer.WriteString("host_wall_unique_id", observed.HostUid);
            writer.WriteBoolean("rect_boundary", observed.IsRectBoundary);
            if (observed.BoxSource is null) writer.WriteNull("box_source"); else writer.WriteString("box_source", observed.BoxSource);
            var box = observed.Box;
            Number(writer, "offset_mm", box?.UMin);
            Number(writer, "width_mm", box is null ? null : box.UMax - box.UMin);
            Number(writer, "bottom_mm", box?.ZMin);
            Number(writer, "top_mm", box?.ZMax);
            Number(writer, "wall_length_mm", wallLengthMm);
            Number(writer, "wall_height_mm", wallHeightMm);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    static void Number(Utf8JsonWriter writer, string name, double? value)
    {
        if (value is { } number && double.IsFinite(number)) writer.WriteNumber(name, number);
        else writer.WriteNull(name);
    }
}
