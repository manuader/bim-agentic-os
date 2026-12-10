using Bim.Core;
using System.Globalization;
using System.Text;
using System.Text.Json;
namespace Bim.Revit;

// view.create_elevation (P9-14): marker sides, name check, readback checks and readback JSON, in millimetres.
// Autodesk-free on purpose: tests/revit-commands source-links this file. CommandsExecutorElevation.cs reads the Revit
// facts.

// The marker as Revit holds it. Point: its location point, null when Revit gives none (the API documents no position for
// an ElevationMarker); then BoxMin/BoxMax, its box in the floor plan, place it. ViewCount: CurrentViewCount.
public sealed record ObservedElevationMarker(string UniqueId, int ViewCount, PlanPoint? Point, PlanPoint? BoxMin, PlanPoint? BoxMax);
// OnMarker: the marker reports this view at the index it was created with. ViewDirection points toward the viewer.
public sealed record ObservedElevation(ObservedView View, Vec3 ViewDirection, Vec3 Up, bool OnMarker);

public static class CommandRulesElevation
{
    // Index of ElevationMarker.CreateElevation expected to look that way. Not documented by the API ("the index must be
    // valid and unused"), so it is only a first guess: CheckSide compares the view Revit made.
    public static int MarkerIndex(string looking) => looking switch
    {
        "west" => 0,
        "north" => 1,
        "east" => 2,
        "south" => 3,
        _ => throw new RevitCommandException(RevitCommandCodes.ArgsInvalid, "args.sides", "unknown direction " + looking),
    };

    // View.ViewDirection of a view that looks that way: it points back toward the viewer.
    public static Vec3 ViewDirection(string looking) => looking switch
    {
        "north" => new(0, -1, 0),
        "east" => new(-1, 0, 0),
        "south" => new(0, 1, 0),
        "west" => new(1, 0, 0),
        _ => throw new RevitCommandException(RevitCommandCodes.ArgsInvalid, "args.sides", "unknown direction " + looking),
    };

    // Where a view really looks, or null when it looks along no project axis.
    public static string? Looking(Vec3 viewDirection) =>
        RevitElevationRules.Directions.FirstOrDefault(direction => CommandReadbackViews.SameDirection(viewDirection, ViewDirection(direction)));

    public static void CheckSide(ElevationSide side, Vec3 viewDirection, string field)
    {
        var looking = Looking(viewDirection);
        if (looking == side.Looking) return;
        throw new RevitCommandException(RevitElevationCodes.SideMismatch, field + ".looking", "side " + MarkerIndex(side.Looking).ToString(CultureInfo.InvariantCulture) + " of the marker looks "
            + (looking ?? "along no project axis") + " (View.ViewDirection " + CommandReadbackViews.F(viewDirection) + "), not " + side.Looking + "; nothing was created");
    }

    // The scale set on every new view and checked in the readback; null (neither set nor checked) when a template may
    // control it. Set explicitly because a new elevation may inherit the plan's scale instead of the marker's.
    public static int? EffectiveScale(int? requested, bool templateRequested, bool typeHasDefaultTemplate) =>
        templateRequested || typeHasDefaultTemplate ? null : requested ?? RevitElevationRules.DefaultScale;

    // ElevationMarker.CreateElevation threw: the request does not choose the plan, so the detail names it.
    public static RevitCommandException NotCreated(ElevationSide side, string planName, string reason) =>
        new(RevitCommandCodes.TransactionFailed, null, "Revit did not create the elevation looking " + side.Looking + " from floor plan '" + planName + "' (the level's first by name; the marker must be visible in it): " + reason);

    // existing: names of the document's elevations and view templates.
    public static void CheckNamesFree(IReadOnlyList<ElevationSide> sides, IReadOnlyCollection<string> existing)
    {
        for (var i = 0; i < sides.Count; i++) CommandRulesViews.CheckNameFree(sides[i].Name, existing, "args.sides[" + i + "].name");
    }
}

public static class CommandReadbackElevation
{
    static string F(PlanPoint point) => "(" + point.X.ToString("R", CultureInfo.InvariantCulture) + ", " + point.Y.ToString("R", CultureInfo.InvariantCulture) + ")";

    // Null when the marker is where it was asked and every view is as requested, else a plain-English mismatch.
    // observed: in request order. planName: the floor plan used. typeHasDefaultTemplate: the view family type applies a
    // template to new views, which may control the scale.
    public static string? Elevation(ViewElevationCreateArgs args, string typeUid, string? templateUid, bool typeHasDefaultTemplate, string planName, ObservedElevationMarker marker, IReadOnlyList<ObservedElevation> observed)
    {
        if (observed.Count != args.Sides.Count) return observed.Count + " elevation views, expected " + args.Sides.Count;
        if (marker.ViewCount != args.Sides.Count) return "the marker holds " + marker.ViewCount + " views, expected " + args.Sides.Count;
        if (Marker(new PlanPoint(args.Point.X.Millimetres, args.Point.Y.Millimetres), marker, planName) is { } misplaced) return misplaced;
        var scale = CommandRulesElevation.EffectiveScale(args.Options.Scale, templateUid is not null, typeHasDefaultTemplate);
        for (var i = 0; i < observed.Count; i++)
        {
            var view = observed[i];
            var side = args.Sides[i];
            var what = "elevation " + i + " (" + side.Looking + "): ";
            if (CommandReadbackViews.View(CommandRulesViews.ViewType("elevation"), typeUid, args.Options with { Name = side.Name, Scale = scale }, templateUid, null, view.View) is { } mismatch) return what + mismatch;
            if (!view.OnMarker) return what + "the view is not on the new marker";
            if (CommandRulesElevation.Looking(view.ViewDirection) != side.Looking) return what + "view direction is " + CommandReadbackViews.F(view.ViewDirection) + ", expected " + CommandReadbackViews.F(CommandRulesElevation.ViewDirection(side.Looking));
            if (!CommandReadbackViews.SameDirection(view.Up, new Vec3(0, 0, 1))) return what + "up direction is " + CommandReadbackViews.F(view.Up) + ", expected vertical";
        }
        return null;
    }

    // With a location point the marker must be exactly there. Its box in the plan only has to hold the point: the symbol
    // is as large as its family and the plan's scale make it, and its arrows may make it asymmetric.
    static string? Marker(PlanPoint requested, ObservedElevationMarker marker, string planName)
    {
        if (marker.Point is { } point) return CommandGeometry.Near(point, requested) ? null : "the marker is at " + F(point) + " mm, expected " + F(requested);
        if (marker.BoxMin is not { } min || marker.BoxMax is not { } max) return "the position of the marker cannot be read: it has no location point and no box in floor plan '" + planName + "' (is it visible there?)";
        bool Holds(double low, double value, double high) => (low < value || CommandGeometry.Near(low, value)) && (value < high || CommandGeometry.Near(high, value));
        return Holds(min.X, requested.X, max.X) && Holds(min.Y, requested.Y, max.Y) ? null : "the marker covers " + F(min) + " to " + F(max) + " mm in floor plan '" + planName + "', expected to hold " + F(requested);
    }

    // ---- Readback JSON (snake_case, millimetres), only what was read from Revit ----
    static void Point(Utf8JsonWriter writer, string name, PlanPoint? point)
    {
        if (point is null) { writer.WriteNull(name); return; }
        writer.WriteStartArray(name);
        writer.WriteNumberValue(point.X);
        writer.WriteNumberValue(point.Y);
        writer.WriteEndArray();
    }

    // marker.point is the location point (point_source "location") or else the centre of the box ("plan_box").
    public static string ElevationJson(string levelUid, string planViewUid, ObservedElevationMarker marker, IReadOnlyList<ObservedElevation> observed)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartObject("elevation");
            writer.WriteString("level_unique_id", levelUid);
            writer.WriteString("plan_view_unique_id", planViewUid);
            writer.WriteStartObject("marker");
            writer.WriteString("unique_id", marker.UniqueId);
            var centre = marker is { BoxMin: { } min, BoxMax: { } max } ? new PlanPoint((min.X + max.X) / 2, (min.Y + max.Y) / 2) : null;
            Point(writer, "point", marker.Point ?? centre);
            writer.WriteString("point_source", marker.Point is null ? "plan_box" : "location");
            Point(writer, "box_min", marker.BoxMin);
            Point(writer, "box_max", marker.BoxMax);
            writer.WriteEndObject();
            writer.WriteStartArray("views");
            foreach (var view in observed)
            {
                writer.WriteStartObject();
                CommandReadbackViews.ViewMembers(writer, view.View);
                CommandReadbackViews.Text(writer, "looking", CommandRulesElevation.Looking(view.ViewDirection));
                CommandReadbackViews.Vector(writer, "view_direction", view.ViewDirection);
                CommandReadbackViews.Vector(writer, "up_direction", view.Up);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }
}
