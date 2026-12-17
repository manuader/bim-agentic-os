using Bim.Core;
using System.Globalization;
using System.Text;
using System.Text.Json;
namespace Bim.Revit;

// railing.create (P9-20) and its P9-24 follow-ups (the host floor's level, the flipped side, railing.create_on_host on a
// stair or ramp), P9-27 ones (the placement position, the top rails and handrails Place on Host returns) and P9-30 ones
// (the position evidence in the reply, the rails re-read at readback; P9-33: a host railing id naming no element rolls
// back): the type choice, the host checks, the path readback comparison and the readback JSON, in millimetres. Autodesk-free on purpose: tests/revit-commands source-links this file. CommandsExecutorRailing.cs reads
// the Revit facts (the railing types, the host element, the created railing and its path).

// An element type a type reference may name. IsRailing: a RailingType; Kind: what any other type is, for the refusal.
public sealed record RailingTypeCandidate(string UniqueId, string Name, string Family, bool IsRailing, string Kind);
// One curve of the railing's path as Revit gives it back (Railing.GetPath), plan millimetres. Kind: "line", "arc" or the
// Revit class of any other curve; Mid: the point at half its length (arcs); Center and RadiusMm: arcs only; Quarter and
// ThreeQuarter: the points at a quarter and three quarters of its length from Start (arcs).
public sealed record ObservedRailingCurve(string Kind, PlanPoint Start, PlanPoint End, PlanPoint? Mid, PlanPoint? Center, double? RadiusMm, PlanPoint? Quarter = null, PlanPoint? ThreeQuarter = null);
// A created railing as read after the write; null where Revit gives nothing to read. HostUid: null when unhosted.
// Flipped: Revit's Railing.Flipped, read along the path as Revit gives it back (P9-24).
public sealed record ObservedRailing(string UniqueId, string? TypeUid, string? LevelUid, double? BaseOffsetMm, string? HostUid, IReadOnlyList<ObservedRailingCurve> Path, bool? Flipped = null);
// A railing Place on Host made (P9-24): its type, host and Flipped as read, and how many curves its path has.
// Position (P9-27): its placement position as read ("treads", "stringer" or Revit's own name), null when Revit gives none to read.
// PositionValue (P9-30): the raw value Revit gives when it is no RailingPlacementPosition member (Position is then null).
public sealed record ObservedHostedRailing(string UniqueId, string? TypeUid, string? HostUid, bool? Flipped, int PathCurves, string? Position = null, int? PositionValue = null);
// P9-27: one id Place on Host returned. Id: its UniqueId (or the ElementId when Revit gives no element); Kind: "railing",
// "top_rail", "handrail" or what any other element is (its Revit class).
public sealed record ReturnedElement(string Id, string Kind);
// P9-30: a top rail or handrail Place on Host returned, as re-read before commit. Kind: as returned; KindNow: what the id
// is now (null when the element no longer exists); HostRailingUid: its host railing (ContinuousRail.HostRailingId), null
// when Revit gives none to read. MissingHostRailingId (P9-33): the HostRailingId Revit gave when it is a valid id that
// names no element (HostRailingUid is then null); null when the id was InvalidElementId or there is none to read.
public sealed record ObservedRail(string UniqueId, string Kind, string? KindNow, string? HostRailingUid, long? MissingHostRailingId = null);
// A railing the host had before Place on Host, by UniqueId, and as read after the write (Now: null when it no longer exists).
public sealed record ExistingRailing(string UniqueId, ObservedHostedRailing? Now);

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

    // P9-24: the host floor must stand on the railing's level (args.level); hostLevelUid: the floor's level, null when
    // Revit gives none to read.
    public static void CheckHostLevel(string hostUid, string? hostLevelUid, string levelUid)
    {
        if (hostLevelUid is null)
            throw new RevitCommandException(RevitRailingCodes.HostLevelMismatch, "args.host_floor_uid", "the floor " + hostUid + " gives no level to read (its level cannot be read); host_floor_uid takes a floor on args.level " + levelUid);
        if (!string.Equals(hostLevelUid, levelUid, StringComparison.OrdinalIgnoreCase))
            throw new RevitCommandException(RevitRailingCodes.HostLevelMismatch, "args.host_floor_uid", "the floor " + hostUid + " is on level " + hostLevelUid + ", not on the railing's level " + levelUid + "; host_floor_uid takes a floor on args.level");
    }

    // P9-24 railing.create_on_host: Place on Host takes a stair or a ramp. builtInCategory: the host's BuiltInCategory
    // name, null when it has none; what: its Revit class (and category), for the refusal.
    public static readonly IReadOnlyList<string> StairOrRampCategories = new[] { "OST_Stairs", "OST_Ramps" };
    public static void CheckStairOrRamp(string uniqueId, string? builtInCategory, string what)
    {
        if (builtInCategory is null || !StairOrRampCategories.Contains(builtInCategory, StringComparer.Ordinal))
            throw new RevitCommandException(RevitRailingCodes.HostNotStairOrRamp, "args.host_uid", "the element " + uniqueId + " is a " + what + ", not a stair or ramp; host_uid takes a stair or a ramp (Place on Host)");
    }

    // P9-24 review: Place on Host only on a stair or ramp without railings (Revit refuses one that has some). railings: the
    // railings the host has (Stairs.GetAssociatedRailings and every railing whose HostId is the host).
    public static void CheckHostBare(string uniqueId, IReadOnlyList<string> railings)
    {
        if (railings.Count > 0)
            throw new RevitCommandException(RevitRailingCodes.HostHasRailings, "args.host_uid", "the stair or ramp " + uniqueId + " already has " + railings.Count.ToString(CultureInfo.InvariantCulture)
                + " railing(s) (" + string.Join(", ", railings) + "); delete them first (element.delete) to place railings of another type on it");
    }

    // P9-27 kinds of the ids Place on Host returns that are kept: railings, and the top rails and handrails Revit makes with them.
    public const string RailingKind = "railing";
    public const string TopRailKind = "top_rail";
    public const string HandRailKind = "handrail";

    // P9-27: the ids Place on Host returned, split into railings and rails (top rails, handrails); any other element is
    // transaction_failed (rolled back).
    public static (IReadOnlyList<string> Railings, IReadOnlyList<ReturnedElement> Rails) SplitReturned(IReadOnlyList<ReturnedElement> returned)
    {
        var others = returned.Where(item => item.Kind is not (RailingKind or TopRailKind or HandRailKind)).Select(item => item.Id + " (" + item.Kind + ")").ToArray();
        if (others.Length > 0)
            throw new RevitCommandException(RevitCommandCodes.TransactionFailed, "args.host_uid", "Place on Host returned elements that are not railings, top rails or handrails: " + string.Join(", ", others));
        return (returned.Where(item => item.Kind == RailingKind).Select(item => item.Id).ToArray(), returned.Where(item => item.Kind != RailingKind).ToArray());
    }

    // P9-27: the BuiltInParameter names the placement position of a railing on a stair or ramp is looked for under (the
    // add-in parses each with Enum.TryParse, so a name Revit 2025 does not have is skipped, not a compile error).
    public static readonly IReadOnlyList<string> PositionParameterNames = new[] { "STAIRS_RAILING_PLACEMENT_POSITION" };

    // P9-30: whether a railing's placement position was verified (read back as the one asked), and the note the reply
    // carries either way: a defined other position (the readback rolls that back), an undefined value Revit gave (no
    // RailingPlacementPosition member) or no value to read at all are each named, never left as a bare null.
    public static (bool Verified, string Note) PositionEvidence(string requested, ObservedHostedRailing railing)
    {
        if (railing.Position is { } placed)
            return string.Equals(placed, requested, StringComparison.Ordinal) ? (true, "read back as " + placed) : (false, "read back as " + placed + ", expected " + requested);
        if (railing.PositionValue is { } value)
            return (false, "Revit gave placement value " + value.ToString(CultureInfo.InvariantCulture) + ", which is no RailingPlacementPosition member: " + requested + " unverified");
        return (false, "Revit gives no placement position to read (" + string.Join(", ", PositionParameterNames) + "): " + requested + " unverified");
    }

    // Revit refused Place on Host on the stair or ramp, or made no railing (nothing is kept).
    public static RevitCommandException OnHostRefused(string uniqueId, string message) =>
        new(RevitRailingCodes.HostRefused, "args.host_uid", "Revit placed no railing on " + uniqueId + ": " + message);

    // Whether the path read back runs the other way round from the one asked: true when every curve of the matching order
    // runs end to start, false when every one runs start to end, null when the path does not match or its curves run
    // both ways (then no side can be told).
    public static bool? Reversed(IReadOnlyList<RailingPathSegment> path, bool closed, IReadOnlyList<ObservedRailingCurve> observed)
    {
        var want = Expected(path);
        var n = want.Count;
        if (n == 0 || observed.Count != n) return null;
        foreach (var order in Orders(n, closed))
        {
            if (!Enumerable.Range(0, n).All(i => Curve(want[i], observed[order(i)], i) is null)) continue;
            var forward = Enumerable.Range(0, n).Select(i => Forward(want[i], observed[order(i)])).ToArray();
            if (forward.All(way => way)) return false;
            if (forward.All(way => !way)) return true;
        }
        return null;
    }

    // Whether the railing is flipped once (Railing.Flip) to stand on the side asked: Flipped read along the path asked is
    // Flipped as read, the other way when Revit gave the path back reversed. A path with no direction is left (the
    // readback refuses it).
    public static bool FlipNeeded(bool requested, bool flipped, bool? reversed) => reversed is { } back && (flipped ^ back) != requested;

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

    // Whether a curve that matches runs from the start asked to the end asked; when both end orders fit (an arc whose ends
    // lie within 0.5 mm of each other), its quarter points tell.
    static bool Forward(ObservedRailingCurve want, ObservedRailingCurve got)
    {
        var forward = Near(got.Start, want.Start) && Near(got.End, want.End);
        var backward = Near(got.Start, want.End) && Near(got.End, want.Start);
        if (forward && backward && want.Quarter is { } quarter && want.ThreeQuarter is { } threeQuarter && got.Quarter is { } first && got.ThreeQuarter is { } second)
            return Near(first, quarter) && Near(second, threeQuarter);
        return forward;
    }

    // The orders a path may be read back in: as asked or reversed, and for a closed path from any curve.
    static List<Func<int, int>> Orders(int n, bool closed)
    {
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
        return orders;
    }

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
        foreach (var order in Orders(n, closed))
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
        // P9-24: the side. Flipped read along the path asked is Flipped as read, the other way when the path came back reversed.
        if (observed.Flipped is not { } flipped) return "the railing's Flipped cannot be read, so its side is unknown";
        if (CommandRulesRailing.Reversed(args.Path, args.Closed, observed.Path) is not { } reversed) return "the railing path's curves do not all run one way, so its side cannot be told";
        var side = flipped ^ reversed;
        if (side != args.Flipped) return "the railing is on the other side of its path: flipped read along the path asked for is " + (side ? "true" : "false") + ", expected " + (args.Flipped ? "true" : "false");
        return null;
    }

    // P9-24 Place on Host: at least one railing, each hosted by the stair or ramp asked and of the type asked, and (P9-27)
    // placed at the position asked when Revit gives its position to read.
    // existing: the railings the host had before (none when the host-bare check held), re-read: each must still exist on the
    // same host and none may be reported as new.
    public static string? OnHost(string hostUid, string typeUid, IReadOnlyList<ObservedHostedRailing> created, IReadOnlyList<ExistingRailing> existing, string position = RevitRailingRules.Treads, IReadOnlyList<ObservedRail>? rails = null)
    {
        if (created.Count == 0) return "Revit made no railing on " + hostUid;
        foreach (var railing in created)
        {
            if (railing.HostUid is null) return "railing " + railing.UniqueId + " has no host, expected " + hostUid;
            if (!string.Equals(railing.HostUid, hostUid, StringComparison.OrdinalIgnoreCase)) return "railing " + railing.UniqueId + " is hosted by " + railing.HostUid + ", expected " + hostUid;
            if (!string.Equals(railing.TypeUid, typeUid, StringComparison.OrdinalIgnoreCase)) return "railing " + railing.UniqueId + " is of type " + (railing.TypeUid ?? "unreadable") + ", expected " + typeUid;
            if (existing.Any(before => string.Equals(before.UniqueId, railing.UniqueId, StringComparison.OrdinalIgnoreCase))) return "railing " + railing.UniqueId + " was already on the host before Place on Host";
            // P9-27: the position asked, where Revit gives one to read (null is reported, not compared).
            if (railing.Position is { } placed && !string.Equals(placed, position, StringComparison.Ordinal)) return "railing " + railing.UniqueId + " is placed on the " + placed + ", expected the " + position;
        }
        foreach (var before in existing)
        {
            if (before.Now is not { } now) return "railing " + before.UniqueId + " the host had before no longer exists";
            if (!string.Equals(now.HostUid, hostUid, StringComparison.OrdinalIgnoreCase)) return "railing " + before.UniqueId + " the host had before is now hosted by " + (now.HostUid ?? "nothing") + ", expected " + hostUid;
        }
        // P9-30: every rail returned, re-read: still there, the kind it was returned as, and hosted (where Revit gives its
        // host railing) by one of the railings placed.
        foreach (var rail in rails ?? Array.Empty<ObservedRail>())
        {
            if (rail.KindNow is not { } now) return "rail " + rail.UniqueId + " (" + rail.Kind + ") returned by Place on Host no longer exists";
            if (!string.Equals(now, rail.Kind, StringComparison.Ordinal)) return "rail " + rail.UniqueId + " was returned as a " + rail.Kind + " but is now a " + now;
            // P9-33: a host railing id that names no element is not a host Revit gives none for: it rolls back.
            if (rail.MissingHostRailingId is { } missing) return "rail " + rail.UniqueId + " names host railing id " + missing.ToString(CultureInfo.InvariantCulture) + ", which is no element in the document";
            if (rail.HostRailingUid is { } railing && !RailHostVerified(rail, created)) return "rail " + rail.UniqueId + " is hosted by " + railing + ", not by a railing placed on " + hostUid;
        }
        return null;
    }

    // P9-30: whether a rail's host railing, as re-read, is one of the railings placed.
    public static bool RailHostVerified(ObservedRail rail, IReadOnlyList<ObservedHostedRailing> created) =>
        rail.HostRailingUid is { } host && created.Any(railing => string.Equals(railing.UniqueId, host, StringComparison.OrdinalIgnoreCase));

    // The P9-27 form: the rails as returned (not re-read) and the default position asked, the treads.
    public static string OnHostJson(IReadOnlyList<ObservedHostedRailing> created, IReadOnlyList<string> existing, IReadOnlyList<ReturnedElement>? rails = null) =>
        OnHostJson(created, existing, (rails ?? Array.Empty<ReturnedElement>()).Select(rail => new ObservedRail(rail.Id, rail.Kind, rail.Kind, null)).ToArray(), RevitRailingRules.Treads);

    // Readback JSON of Place on Host: the position asked and whether every railing was verified on it (P9-30), every new
    // railing as read with its own position evidence, the railings the host already had (untouched) and (P9-27) the top
    // rails and handrails returned with the new railings, as re-read with their host railing (P9-30).
    public static string OnHostJson(IReadOnlyList<ObservedHostedRailing> created, IReadOnlyList<string> existing, IReadOnlyList<ObservedRail> rails, string position)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("position_requested", position);
            writer.WriteBoolean("position_verified", created.Count > 0 && created.All(railing => CommandRulesRailing.PositionEvidence(position, railing).Verified));
            writer.WriteStartArray("railings");
            foreach (var railing in created)
            {
                writer.WriteStartObject();
                writer.WriteString("unique_id", railing.UniqueId);
                Text(writer, "type_unique_id", railing.TypeUid);
                Text(writer, "host_unique_id", railing.HostUid);
                if (railing.Flipped is { } flipped) writer.WriteBoolean("flipped", flipped);
                else writer.WriteNull("flipped");
                writer.WriteNumber("path_curves", railing.PathCurves);
                Text(writer, "position", railing.Position);
                if (railing.PositionValue is { } value) writer.WriteNumber("position_value", value);
                else writer.WriteNull("position_value");
                var (verified, note) = CommandRulesRailing.PositionEvidence(position, railing);
                writer.WriteBoolean("position_verified", verified);
                writer.WriteString("position_note", note);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteStartArray("existing_railing_unique_ids");
            foreach (var uid in existing) writer.WriteStringValue(uid);
            writer.WriteEndArray();
            // P9-27: the top rails and handrails Place on Host returned with the railings.
            writer.WriteStartArray("rails");
            foreach (var rail in rails)
            {
                writer.WriteStartObject();
                writer.WriteString("unique_id", rail.UniqueId);
                writer.WriteString("kind", rail.Kind);
                Text(writer, "host_railing_unique_id", rail.HostRailingUid);
                writer.WriteBoolean("host_verified", RailHostVerified(rail, created));
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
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

    // pathReversed (P9-24): whether Revit gave the path back the other way round from the one asked
    // (CommandRulesRailing.Reversed), null when not worked out.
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
            if (observed.Flipped is { } flipped) writer.WriteBoolean("flipped", flipped);
            else writer.WriteNull("flipped");
            if (pathReversed is { } reversed) writer.WriteBoolean("path_reversed", reversed);
            else writer.WriteNull("path_reversed");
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
