using Bim.Core;
using System.Globalization;
using System.Text;
using System.Text.Json;
namespace Bim.Revit;

// railing.create (P9-20): the type choice, the host check, the path readback comparison and the readback JSON, in
// millimetres. Autodesk-free on purpose: tests/revit-commands source-links this file. CommandsExecutorRailing.cs reads
// the Revit facts (the railing types, the host element, the created railing and its path).

// An element type a type reference may name. IsRailing: a RailingType; Kind: what any other type is, for the refusal.
public sealed record RailingTypeCandidate(string UniqueId, string Name, string Family, bool IsRailing, string Kind);
// One curve of the railing's path as Revit gives it back (Railing.GetPath), plan millimetres. Kind: "line", "arc" or the
// Revit class of any other curve; Mid: the point at half its length (arcs); Center and RadiusMm: arcs only; Quarter and
// ThreeQuarter: the points at a quarter and three quarters of its length from Start (arcs).
public sealed record ObservedRailingCurve(string Kind, PlanPoint Start, PlanPoint End, PlanPoint? Mid, PlanPoint? Center, double? RadiusMm, PlanPoint? Quarter = null, PlanPoint? ThreeQuarter = null);
// A created railing as read after the write; null where Revit gives nothing to read. HostUid: null when unhosted.
public sealed record ObservedRailing(string UniqueId, string? TypeUid, string? LevelUid, double? BaseOffsetMm, string? HostUid, IReadOnlyList<ObservedRailingCurve> Path, bool? Flipped = null);
public sealed record ObservedHostedRailing(string UniqueId, string? TypeUid, string? HostUid, bool? Flipped, int PathCurves);

public static class CommandRulesRailing
{
    public const double ToleranceMm = RevitRailingRules.ToleranceMm;

    static string F(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
    static string F(PlanPoint point) => "(" + F(point.X) + ", " + F(point.Y) + ")";
    static PlanPoint P(Point2 point) => new(point.X.Millimetres, point.Y.Millimetres);
    static bool Near(PlanPoint a, PlanPoint b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)) <= ToleranceMm;

    // The railing type a reference names. A reference only another kind of type answers to is refused saying what it is,
    // not as missing; an ambiguous name among railing types stays reference_not_found.
    public static int PickType(IReadOnlyList<RailingTypeCandidate> types, string reference)
    {
        static CommandCandidate Candidate(RailingTypeCandidate type) => new(type.UniqueId, type.Name, CommandReferences.Qualified(type.Family, type.Name));
        var railings = Enumerable.Range(0, types.Count).Where(i => types[i].IsRailing).ToArray();
        try { return railings[CommandReferences.Resolve(reference, railings.Select(i => Candidate(types[i])).ToArray(), "args.type", "railing type")]; }
        catch (RevitCommandException)
        {
            if (railings.Any(i => CommandReferences.Count(reference, new[] { Candidate(types[i]) }) > 0)) throw;
            var other = types.FirstOrDefault(type => !type.IsRailing && CommandReferences.Count(reference, new[] { Candidate(type) }) > 0);
            if (other is null) throw;
            throw new RevitCommandException(RevitRailingCodes.TypeNotRailing, "args.type", "'" + reference + "' is a " + other.Kind + ", not a railing type; pick one from revit_query_family_symbols with category railing");
        }
    }

    // host_floor_uid names an element; notFloor: its Revit class (and category) when it is not a floor, else null.
    public static void CheckHost(string uniqueId, string? notFloor)
    {
        if (notFloor is { } what)
            throw new RevitCommandException(RevitRailingCodes.HostNotFloor, "args.host_floor_uid", "the element " + uniqueId + " is a " + what + ", not a floor; host_floor_uid takes a floor");
    }

    // Revit refused the floor as the railing's host (nothing is kept).
    public static RevitCommandException HostRefused(string uniqueId, string message) =>
        new(RevitRailingCodes.HostNotFloor, "args.host_floor_uid", "Revit refused floor " + uniqueId + " as the railing's host: " + message);

    // P9-24 red: signatures only.
    public static void CheckHostLevel(string hostUid, string? hostLevelUid, string levelUid) { }
    public static void CheckStairOrRamp(string uniqueId, string? builtInCategory, string what) { }
    public static RevitCommandException OnHostRefused(string uniqueId, string message) => new(RevitCommandCodes.TransactionFailed, null, message);
    public static bool? Reversed(IReadOnlyList<RailingPathSegment> path, bool closed, IReadOnlyList<ObservedRailingCurve> observed) => null;
    public static bool FlipNeeded(bool requested, bool flipped, bool? reversed) => false;

    // The point of an arc at a fraction of its length from its start.
    static PlanPoint Along(RailingPathArc arc, double fraction)
    {
        double cx = arc.Center.X.Millimetres, cy = arc.Center.Y.Millimetres, radius = arc.Radius.Millimetres;
        var angle = Math.Atan2(arc.Start.Y.Millimetres - cy, arc.Start.X.Millimetres - cx) + (arc.CounterClockwise ? 1 : -1) * arc.Sweep.Radians * fraction;
        return new PlanPoint(cx + radius * Math.Cos(angle), cy + radius * Math.Sin(angle));
    }

    // The path asked for, as the curves the readback must find.
    public static IReadOnlyList<ObservedRailingCurve> Expected(IReadOnlyList<RailingPathSegment> path) => path.Select(segment => segment is RailingPathArc arc
        ? new ObservedRailingCurve("arc", P(arc.Start), P(arc.End), P(arc.Mid), P(arc.Center), arc.Radius.Millimetres, Along(arc, 0.25), Along(arc, 0.75))
        : new ObservedRailingCurve("line", P(segment.Start), P(segment.End), null, null, null)).ToArray();

    // Whether the base offset is written: not when it was not sent or Revit already has it (within 0.01 mm), so a
    // parameter Revit keeps read-only (a hosted railing) is only refused when it really has to change. exists: the railing
    // has the Base Offset parameter; currentMm: its value, null when it has none to read (a writable one is then written
    // and the readback checks it); readOnly: Revit keeps it read-only.
    public static bool WritesOffset(Length? requested, bool exists, double? currentMm, bool readOnly)
    {
        if (requested is not { } wanted) return false;
        if (!exists) throw new RevitCommandException(RevitCommandCodes.TransactionFailed, "args.base_offset_mm", "the base offset of this railing cannot be set: Revit gives it no Base Offset parameter");
        if (currentMm is { } current && Math.Abs(current - wanted.Millimetres) <= CommandReadbackRailing.OffsetToleranceMm) return false;
        if (readOnly)
            throw new RevitCommandException(RevitCommandCodes.TransactionFailed, "args.base_offset_mm", "the base offset of this railing cannot be set (Revit keeps it read-only" + (currentMm is { } now ? " at " + F(now) + " mm)" : ", with no value to read)"));
        return true;
    }

    // Whether a path read back is closed: two or more curves whose ends pair up (within 0.5 mm), whatever way each runs.
    public static bool IsClosed(IReadOnlyList<ObservedRailingCurve> path)
    {
        if (path.Count < 2) return false;
        var ends = path.SelectMany(curve => new[] { curve.Start, curve.End }).ToList();
        while (ends.Count > 0)
        {
            var point = ends[0];
            var same = ends.Where(other => Near(other, point)).ToList();
            if (same.Count != 2) return false;
            foreach (var other in same) ends.Remove(other);
        }
        return true;
    }

    static string Article(string kind) => ("aeiouAEIOU".Contains(kind.Length > 0 ? kind[0] : 'x') ? "an " : "a ") + kind;

    // Why one curve read back is not the one asked for (ends in either order, an arc's midpoint and quarter points), or null.
    static string? Curve(ObservedRailingCurve want, ObservedRailingCurve got, int index)
    {
        var at = "path curve " + index.ToString(CultureInfo.InvariantCulture);
        if (got.Kind != want.Kind) return at + " is " + Article(got.Kind) + ", expected " + Article(want.Kind);
        if (!(Near(got.Start, want.Start) && Near(got.End, want.End)) && !(Near(got.Start, want.End) && Near(got.End, want.Start)))
            return at + " runs from " + F(got.Start) + " to " + F(got.End) + ", expected " + F(want.Start) + " to " + F(want.End) + " (within 0.5 mm, either way)";
        if (want.Mid is { } mid)
        {
            if (got.Mid is not { } seen) return at + ": the arc's midpoint cannot be read";
            if (!Near(seen, mid)) return at + " passes through " + F(seen) + " halfway, expected " + F(mid) + " (within 0.5 mm)";
        }
        if (want.Quarter is { } quarter && want.ThreeQuarter is { } threeQuarter)
        {
            // A curve read back the other way round meets the three-quarter point first. When both end orders fit (an arc
            // whose ends lie within 0.5 mm of each other), its quarter points tell which way it runs.
            var forward = Near(got.Start, want.Start) && Near(got.End, want.End);
            var backward = Near(got.Start, want.End) && Near(got.End, want.Start);
            if (got.Quarter is not { } first || got.ThreeQuarter is not { } second) return at + ": the arc's quarter points cannot be read";
            if (forward && backward) forward = Near(first, quarter) && Near(second, threeQuarter);
            var (a, b) = forward ? (quarter, threeQuarter) : (threeQuarter, quarter);
            if (!Near(first, a)) return at + " passes through " + F(first) + " at a quarter of its length, expected " + F(a) + " (within 0.5 mm)";
            if (!Near(second, b)) return at + " passes through " + F(second) + " at three quarters of its length, expected " + F(b) + " (within 0.5 mm)";
        }
        return null;
    }

    // The path read back against the path asked for, curve by curve within 0.5 mm: in the order asked or the reverse
    // order, and for a closed path from any curve; each curve may run either way. Null when one order matches; else why the
    // order asked does not.
    public static string? ComparePath(IReadOnlyList<RailingPathSegment> path, bool closed, IReadOnlyList<ObservedRailingCurve> observed)
    {
        var want = Expected(path);
        var n = want.Count;
        if (observed.Count != n) return "the railing path has " + observed.Count.ToString(CultureInfo.InvariantCulture) + " curves, expected " + n.ToString(CultureInfo.InvariantCulture);
        if (n == 0) return null;
        var orders = new List<Func<int, int>>();
        if (closed)
        {
            for (var k = 0; k < n; k++)
            {
                var shift = k;
                orders.Add(i => (i + shift) % n);
                orders.Add(i => ((shift - i) % n + n) % n);
            }
        }
        else
        {
            orders.Add(i => i);
            orders.Add(i => n - 1 - i);
        }
        foreach (var order in orders)
            if (Enumerable.Range(0, n).All(i => Curve(want[i], observed[order(i)], i) is null)) return null;
        for (var i = 0; i < n; i++)
            if (Curve(want[i], observed[i], i) is { } why) return why;
        return "the railing path's curves are not in the order asked";
    }
}

// Each check returns null when the readback matches, else a plain-English mismatch; the executor then rolls the whole
// transaction group back and answers transaction_failed with that text.
public static class CommandReadbackRailing
{
    // The base offset is set through UnitUtils and read back the same way.
    public const double OffsetToleranceMm = 0.01;

    static string F(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    public static string? Railing(RailingCreateArgs args, string levelUid, string typeUid, string? hostUid, ObservedRailing observed)
    {
        if (!string.Equals(observed.TypeUid, typeUid, StringComparison.OrdinalIgnoreCase)) return "the railing type is " + (observed.TypeUid ?? "unreadable") + ", expected " + typeUid;
        if (!string.Equals(observed.LevelUid, levelUid, StringComparison.OrdinalIgnoreCase)) return "the railing's base level is " + (observed.LevelUid ?? "unreadable") + ", expected " + levelUid;
        if (args.BaseOffset is { } wanted)
        {
            if (observed.BaseOffsetMm is not { } offset) return "the railing's base offset cannot be read";
            if (!(Math.Abs(offset - wanted.Millimetres) <= OffsetToleranceMm)) return "the railing's base offset is " + F(offset) + " mm, expected " + F(wanted.Millimetres);
        }
        if (hostUid is null && observed.HostUid is { } unasked) return "the railing is hosted by " + unasked + ", which was not asked for";
        if (hostUid is not null && !string.Equals(observed.HostUid, hostUid, StringComparison.OrdinalIgnoreCase))
            return observed.HostUid is null ? "the railing has no host, expected floor " + hostUid : "the railing is hosted by " + observed.HostUid + ", expected floor " + hostUid;
        if (CommandRulesRailing.ComparePath(args.Path, args.Closed, observed.Path) is { } path) return path;
        var closed = CommandRulesRailing.IsClosed(observed.Path);
        if (closed != args.Closed) return "the railing path is " + (closed ? "closed" : "open") + ", expected " + (args.Closed ? "closed" : "open");
        return null;
    }

    // ---- Readback JSON (snake_case, millimetres): what was read from Revit, never the request. ----
    static void Point(Utf8JsonWriter writer, string name, PlanPoint? point)
    {
        if (point is null) { writer.WriteNull(name); return; }
        writer.WriteStartArray(name);
        writer.WriteNumberValue(LengthUnits.NormalizeMillimetres(point.X));
        writer.WriteNumberValue(LengthUnits.NormalizeMillimetres(point.Y));
        writer.WriteEndArray();
    }

    static void Text(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is null) writer.WriteNull(name);
        else writer.WriteString(name, value);
    }

    // P9-24 red: signatures only.
    public static string? OnHost(string hostUid, string typeUid, IReadOnlyList<ObservedHostedRailing> created) => null;
    public static string OnHostJson(IReadOnlyList<ObservedHostedRailing> created, IReadOnlyList<string> existing) => "{}";

    public static string RailingJson(ObservedRailing observed, bool? pathReversed = null)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartObject("railing");
            writer.WriteString("unique_id", observed.UniqueId);
            Text(writer, "type_unique_id", observed.TypeUid);
            Text(writer, "level_unique_id", observed.LevelUid);
            if (observed.BaseOffsetMm is { } offset) writer.WriteNumber("base_offset_mm", LengthUnits.NormalizeMillimetres(offset));
            else writer.WriteNull("base_offset_mm");
            Text(writer, "host_unique_id", observed.HostUid);
            writer.WriteBoolean("closed", CommandRulesRailing.IsClosed(observed.Path));
            writer.WriteStartArray("path");
            foreach (var curve in observed.Path)
            {
                writer.WriteStartObject();
                writer.WriteString("kind", curve.Kind);
                Point(writer, "start", curve.Start);
                Point(writer, "end", curve.End);
                if (curve.Kind == "arc")
                {
                    Point(writer, "mid", curve.Mid);
                    Point(writer, "center", curve.Center);
                    if (curve.RadiusMm is { } radius) writer.WriteNumber("radius_mm", LengthUnits.NormalizeMillimetres(radius));
                    else writer.WriteNull("radius_mm");
                    Point(writer, "quarter", curve.Quarter);
                    Point(writer, "three_quarter", curve.ThreeQuarter);
                }
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }
}
