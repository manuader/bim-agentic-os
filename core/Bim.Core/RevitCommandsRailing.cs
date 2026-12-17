using System.Globalization;
using System.Text.Json;
namespace Bim.Core;

// railing.create (P9-20): one sketched railing (Revit's Railing: Sketch Path) of a railing type along an open or closed
// path of lines and arcs in plan on a level, with a base offset and optionally hosted by a floor. Same envelope
// (protocol_version 1), schema subset, unit rules, copies-only guard and operation_id receipts as the earlier catalogue
// parts, which are unchanged. A command.batch step. Vendor-free like every RevitCommands*.cs file; the add-in executor
// (CommandsExecutorRailing.cs) consumes these types. Railings Revit creates with a stair (stair.create) are not touched.
//
// The path: segments in order, each starting where the previous one ends (within 0.5 mm; it is then snapped onto that
// end), closed when the last one ends where the first starts (within 0.5 mm, snapped too). Refused before the pipe: a
// segment that does not start where the previous one ends (path_not_continuous since P9-24, "not continuous"), a segment shorter than
// 1.2 mm (curve_too_short), segments that cross, overlap, fold back or come within 1.2 mm of each other
// (boundary_self_intersecting), and the arc rules of wall.create (arc_collinear, arc_sweep_invalid, arc_radius_invalid).

// One path segment in plan, millimetres. Start is snapped to the previous segment's End.
public abstract record RailingPathSegment(Point2 Start, Point2 End);
public sealed record RailingPathLine(Point2 Start, Point2 End) : RailingPathSegment(Start, End);
// Mid is the arc's own midpoint (half its sweep), whichever form the request used; Sweep is strictly between 0 and 360
// degrees; CounterClockwise is the turn from Start to End seen from above.
public sealed record RailingPathArc(Point2 Start, Point2 End, Point2 Mid, Point2 Center, Length Radius, Angle Sweep, bool CounterClockwise) : RailingPathSegment(Start, End);
// Closed: the last segment ends where the first starts. BaseOffset: Revit's Base Offset as sent, null when not sent (the
// add-in then leaves Revit's value, written only when it differs from the one sent).
// HostFloorUid: the floor asked to host the railing (on args.level), else null (an unhosted railing).
// Flipped (P9-24): the side of the path asked, as Revit's Flipped read along the path in the order sent; false when not sent.
public sealed record RailingCreateArgs(string Level, string Type, IReadOnlyList<RailingPathSegment> Path, bool Closed, Length? BaseOffset, string? HostFloorUid, bool Flipped = false) : RevitCommandArgs;
// railing.create_on_host (P9-24): Revit's Place on Host. Host: the UniqueId of a stair or ramp, as sent; Type: a railing type reference.
// Position (P9-27): Revit's placement position, RevitRailingRules.Treads (the default when not sent) or Stringer; the reply
// names it and whether each railing was verified on it (P9-30).
public sealed record RailingOnHostArgs(string Host, string Type, string Position = RevitRailingRules.Treads) : RevitCommandArgs;

public static class RevitRailingRules
{
    public const string Command = "railing.create";
    public const string OnHostCommand = "railing.create_on_host";
    // P9-27: railing.create_on_host's position, Revit's RailingPlacementPosition by name.
    public const string Treads = "treads";
    public const string Stringer = "stringer";
    public static IReadOnlyList<string> Positions { get; } = new[] { Treads, Stringer };
    public const int MinSegments = 1;
    public const int MaxSegments = 100;
    // A segment must start within this distance of the previous end (and a closed path's last end within it of the first
    // start); it is then snapped onto that point.
    public const double ConnectToleranceMm = RevitRoofExtrusionRules.ConnectToleranceMm;
    // Revit's short-curve tolerance: every segment at least this long.
    public const double MinSegmentMm = RevitCommandGeometry.MinSegmentMm;
    // Every path curve is read back within this distance of the one asked for.
    public const double ToleranceMm = 0.5;

    static ProfileVertex Vertex(Point2 point) => new(point.X, point.Y);
    static Point2 Plan(ProfileVertex vertex) => new(vertex.U, vertex.Z);

    // The plan path as profile segments in (u, z) = (x, y): the extrusion roof's chain rules apply unchanged.
    static RoofProfileSegment ToProfile(RailingPathSegment segment) => segment switch
    {
        RailingPathArc arc => new RoofProfileArc(Vertex(arc.Start), Vertex(arc.End), Vertex(arc.Mid), Vertex(arc.Center), arc.Radius, arc.Sweep, arc.CounterClockwise),
        _ => new RoofProfileLine(Vertex(segment.Start), Vertex(segment.End)),
    };

    static RailingPathSegment ToPlan(RoofProfileSegment segment) => segment switch
    {
        RoofProfileArc arc => new RailingPathArc(Plan(arc.Start), Plan(arc.End), Plan(arc.Mid), Plan(arc.Center), arc.Radius, arc.Sweep, arc.CounterClockwise),
        _ => new RailingPathLine(Plan(segment.Start), Plan(segment.End)),
    };

    // The path as Revit will be given it: continuous (each start snapped onto the previous end), closed when its last end
    // returns to its first start (snapped too), and simple. field: "args.path".
    public static (IReadOnlyList<RailingPathSegment> Path, bool Closed) CheckPath(IReadOnlyList<RailingPathSegment> segments, string field)
    {
        IReadOnlyList<RoofProfileSegment> profile;
        try { profile = RevitRoofExtrusionRules.Connect(segments.Select(ToProfile).ToArray(), field); }
        catch (RevitCommandException error) when (error.Code == RevitCommandCodes.ArgsInvalid && (error.Detail ?? "").EndsWith(RevitRoofExtrusionRules.GapDetail, StringComparison.Ordinal))
        {
            // Connect's gap refusal (recognised by its own detail): a railing path names it with a code of its own (P9-24).
            throw new RevitCommandException(RevitCommandCodes.PathNotContinuous, error.Field, "the path is not continuous: " + error.Detail);
        }
        var closed = false;
        if (profile.Count >= 2)
        {
            var first = profile[0].Start;
            var last = profile[^1];
            var gap = RevitCommandGeometry.Distance(last.End.U.Millimetres, last.End.Z.Millimetres, first.U.Millimetres, first.Z.Millimetres);
            if (gap <= ConnectToleranceMm)
            {
                closed = true;
                if (last.End != first)
                {
                    var at = field + "[" + (profile.Count - 1).ToString(CultureInfo.InvariantCulture) + "]";
                    RoofProfileSegment snapped;
                    if (last is RoofProfileArc arc) snapped = RevitRoofExtrusionRules.Through(arc.Start, first, arc.Mid, at);
                    else
                    {
                        RevitCommandGeometry.CheckLine(last.Start.U.Millimetres, last.Start.Z.Millimetres, first.U.Millimetres, first.Z.Millimetres, at);
                        snapped = new RoofProfileLine(last.Start, first);
                    }
                    profile = profile.Take(profile.Count - 1).Append(snapped).ToArray();
                }
            }
        }
        RevitRoofExtrusionRules.CheckSimple(profile, field, closed, RevitCommandCodes.BoundarySelfIntersecting);
        return (profile.Select(ToPlan).ToArray(), closed);
    }

    // Length of one segment in millimetres.
    public static double LengthMm(RailingPathSegment segment) => segment is RailingPathArc arc
        ? arc.Radius.Millimetres * arc.Sweep.Radians
        : RevitCommandGeometry.Distance(segment.Start.X.Millimetres, segment.Start.Y.Millimetres, segment.End.X.Millimetres, segment.End.Y.Millimetres);
}

// Executor-produced: only Revit knows what kind of type a reference names and what an element is.
public static class RevitRailingCodes
{
    // The type reference names an element type that is not a railing type (a floor type, a wall type ...).
    public const string TypeNotRailing = "type_not_railing";
    // host_floor_uid names an element that is not a floor, or Revit refused the floor as the railing's host; nothing is created.
    public const string HostNotFloor = "host_not_floor";
    // P9-24: host_floor_uid names a floor whose level is not args.level (or cannot be read); nothing is created.
    public const string HostLevelMismatch = "host_level_mismatch";
    // P9-24 railing.create_on_host: host_uid names an element that is not a stair or ramp; nothing is created.
    public const string HostNotStairOrRamp = "host_not_stair_or_ramp";
    // P9-24 railing.create_on_host: Revit refused Place on Host on the stair or ramp, or made no railing; nothing is kept.
    public const string HostRefused = "railing_host_refused";
    // P9-24 review, railing.create_on_host: the stair or ramp already has railings (Revit refuses Place on Host there);
    // refused before the write, nothing is created.
    public const string HostHasRailings = "host_has_railings";
    public static IReadOnlyList<string> All { get; } = new[] { TypeNotRailing, HostNotFloor, HostLevelMismatch, HostNotStairOrRamp, HostRefused, HostHasRailings };
}

public static partial class RevitCommandCatalogue
{
    // Built on first use, after every static field of every part exists (the v1 schema helpers are reused).
    static readonly Lazy<IReadOnlyList<RevitCommandSpec>> RailingSpecs = new(BuildRailings);

    public static IReadOnlyList<RevitCommandSpec> Railings => RailingSpecs.Value;

    static IReadOnlyList<RevitCommandSpec> BuildRailings()
    {
        static string Count(int value) => value.ToString(CultureInfo.InvariantCulture);
        var line = Fill("""{"type":"object","description":"Straight path segment from start to end, at least 1.2 mm long","properties":{"kind":{"type":"string","enum":["line"]},"start":@0@,"end":@0@},"required":["kind","start","end"],"additionalProperties":false}""", Point);
        var arcThrough = Fill("""{"type":"object","description":"Arc path segment from start to end passing through a third point (not collinear)","properties":{"kind":{"type":"string","enum":["arc"]},"start":@0@,"end":@0@,"through":@0@},"required":["kind","start","end","through"],"additionalProperties":false}""", Point);
        var arcCenter = Fill("""{"type":"object","description":"Arc path segment around a centre, counter-clockwise seen from above from start_angle_deg to end_angle_deg (0 degrees = +x, 90 = +y); sweep strictly between 0 and 360; it starts at the start angle","properties":{"kind":{"type":"string","enum":["arc"]},"center":@0@,"radius_mm":{"type":"number","description":"Radius in millimetres, greater than 0 and at most 9144000 (Revit limit)"},"start_angle_deg":{"type":"number","description":"Start angle in degrees"},"end_angle_deg":{"type":"number","description":"End angle in degrees, greater than start_angle_deg"}},"required":["kind","center","radius_mm","start_angle_deg","end_angle_deg"],"additionalProperties":false}""", Point);
        var schema = Fill("""{"type":"object","properties":{"level":@0@,"type":@1@,"flipped":{"type":"boolean","description":"The side of the path: Revit's Flipped, read along the path in the order sent; omit for false"},"path":{"type":"array","description":"The railing's path in plan, in millimetres: @2@ to @3@ line or arc segments in order, each starting where the previous one ends (within 0.5 mm), so the path is continuous; it is closed when the last segment ends where the first starts (within 0.5 mm); every segment at least 1.2 mm long; segments must not cross, overlap or touch each other","items":{"oneOf":[@4@,@5@,@6@]},"minItems":@2@,"maxItems":@3@},"base_offset_mm":{"type":"number","description":"Base Offset: the railing's base above its level in millimetres; may be negative, at most 9144000 either way; omit to keep the value Revit gives"},"host_floor_uid":@7@},"required":["level","type","path"],"additionalProperties":false}""",
            Reference("Base level: name or UniqueId from revit_query_levels"), Reference("Railing type: Family: Type, type name or UniqueId from revit_query_family_symbols with category railing"),
            Count(RevitRailingRules.MinSegments), Count(RevitRailingRules.MaxSegments), line, arcThrough, arcCenter,
            UniqueIdSchema.Replace("Revit element UniqueId, as returned by a query", "Optional host: the UniqueId of a floor (from revit_query_elements with category floor) the railing is placed on; omit for a railing on its level", StringComparison.Ordinal));
        var onHostSchema = Fill("""{"type":"object","properties":{"host_uid":@0@,"type":@1@,"position":{"type":"string","enum":["treads","stringer"],"description":"Where on the stair or ramp the railings go (Revit's placement position): treads or stringer; omit for treads"}},"required":["host_uid","type"],"additionalProperties":false}""",
            UniqueIdSchema.Replace("Revit element UniqueId, as returned by a query", "The stair or ramp to place the railings on: its UniqueId (from revit_query_elements)", StringComparison.Ordinal),
            Reference("Railing type: Family: Type, type name or UniqueId from revit_query_family_symbols with category railing"));
        return new[]
        {
            new RevitCommandSpec(RevitRailingRules.Command, true,
                "Create one railing of a railing type along a sketched path in plan (Revit's Railing: Sketch Path): 1 to 100 line and arc segments in millimetres on a level, open or closed, with an optional base offset in millimetres, an optional host floor on that level and an optional flipped side. "
                + "The path must be continuous (each segment starting where the previous one ends, else path_not_continuous), must not cross itself, and every segment must be at least 1.2 mm long; otherwise it is refused before Revit is touched. "
                + "A type that is not a railing type, a host that is not a floor or a host floor on another level is refused. The level, the type, the path (every curve within 0.5 mm), the base offset, the host and the side (flipped, read along the path as sent, even when Revit gives the path back reversed) are read back. Railings Revit made with a stair are left as they are. Allowed only on enabled test copies.",
                schema, BindRailing),
            new RevitCommandSpec(RevitRailingRules.OnHostCommand, true,
                "Place railings of a railing type on an existing stair or ramp (Revit's Railing: Place on Host), on the treads (the default) or the stringer (position), on every side Revit chooses. "
                + "A host that is not a stair or ramp, a host that already has railings (delete them first) or a type that is not a railing type is refused; Revit's own refusal keeps nothing. Every new railing is read back with its host, type and position; the reply names the position asked and, per railing, position_verified (false, with a note, when Revit gives no position or an undefined one to read). The top rails and handrails Revit returns with them are re-read and reported with their host railing. Allowed only on enabled test copies.",
                onHostSchema, BindRailingOnHost),
        };
    }

    static RevitCommandArgs BindRailing(JsonElement args)
    {
        var segments = new List<RailingPathSegment>();
        foreach (var segment in args.GetProperty("path").EnumerateArray())
            segments.Add(BindRailingSegment(segment, "args.path[" + segments.Count.ToString(CultureInfo.InvariantCulture) + "]"));
        var (path, closed) = RevitRailingRules.CheckPath(segments, "args.path");
        Length? baseOffset = args.TryGetProperty("base_offset_mm", out _) ? OptionalOffset(args, "base_offset_mm") : null;
        var host = args.TryGetProperty("host_floor_uid", out var hostElement) ? hostElement.GetString() : null;
        var flipped = args.TryGetProperty("flipped", out var side) && side.GetBoolean();
        return new RailingCreateArgs(args.GetProperty("level").GetString()!, args.GetProperty("type").GetString()!, path, closed, baseOffset, host, flipped);
    }

    static RevitCommandArgs BindRailingOnHost(JsonElement args) => new RailingOnHostArgs(args.GetProperty("host_uid").GetString()!, args.GetProperty("type").GetString()!,
        args.TryGetProperty("position", out var position) ? position.GetString()! : RevitRailingRules.Treads);

    // A plan point of the path within Revit's 30000 ft limit.
    static (double X, double Y) RailingPoint(JsonElement parent, string name, string field)
    {
        var (x, y) = Coordinates(parent, name, field);
        if (Math.Abs(x) > RevitCommandGeometry.MaxRevitLengthMm) throw new RevitCommandException(RevitCommandCodes.LengthInvalid, field + "[0]", "x beyond 9144000 mm (Revit's 30000 ft limit)");
        if (Math.Abs(y) > RevitCommandGeometry.MaxRevitLengthMm) throw new RevitCommandException(RevitCommandCodes.LengthInvalid, field + "[1]", "y beyond 9144000 mm (Revit's 30000 ft limit)");
        return (x, y);
    }

    static RailingPathArc PlanArc(RoofProfileArc arc) => new(new Point2(arc.Start.U, arc.Start.Z), new Point2(arc.End.U, arc.End.Z), new Point2(arc.Mid.U, arc.Mid.Z), new Point2(arc.Center.U, arc.Center.Z), arc.Radius, arc.Sweep, arc.CounterClockwise);

    static RailingPathSegment BindRailingSegment(JsonElement segment, string field)
    {
        if (segment.GetProperty("kind").GetString() == "line")
        {
            var start = RailingPoint(segment, "start", field + ".start");
            var end = RailingPoint(segment, "end", field + ".end");
            RevitCommandGeometry.CheckLine(start.X, start.Y, end.X, end.Y, field);
            return new RailingPathLine(ToPoint(start), ToPoint(end));
        }
        if (segment.TryGetProperty("through", out _))
        {
            var start = RailingPoint(segment, "start", field + ".start");
            var end = RailingPoint(segment, "end", field + ".end");
            var through = RailingPoint(segment, "through", field + ".through");
            return PlanArc(RevitRoofExtrusionRules.Through(Vertex(start.X, start.Y), Vertex(end.X, end.Y), Vertex(through.X, through.Y), field));
        }
        var center = RailingPoint(segment, "center", field + ".center");
        var radius = Number(segment.GetProperty("radius_mm"));
        var startAngle = Number(segment.GetProperty("start_angle_deg"));
        var endAngle = Number(segment.GetProperty("end_angle_deg"));
        RevitCommandGeometry.CheckArcCenter(center.X, center.Y, radius, startAngle, endAngle, field);
        double a0 = startAngle * Math.PI / 180, a1 = endAngle * Math.PI / 180;
        double sx = center.X + radius * Math.Cos(a0), sy = center.Y + radius * Math.Sin(a0);
        var sweep = Angle.FromRadians(a1 - a0);
        var centred = new RoofProfileArc(Vertex(sx, sy), Vertex(center.X + radius * Math.Cos(a1), center.Y + radius * Math.Sin(a1)),
            RevitRoofExtrusionRules.ArcMid(center.X, center.Y, radius, sx, sy, sweep.Radians, true), Vertex(center.X, center.Y), Length.FromMillimetres(radius), sweep, true);
        RevitRoofExtrusionRules.CheckExtent(centred, field);
        return PlanArc(centred);
    }
}
