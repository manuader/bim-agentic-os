using Bim.Core;
using System.Globalization;
using System.Text;
using System.Text.Json;
namespace Bim.Revit;

// element.array (P9-21) executor decisions, expected copy locations, readback checks and readback JSON, in millimetres
// (project coordinates). Autodesk-free on purpose: tests/revit-commands source-links this file. CommandsExecutorArray.cs
// reads the Revit facts (with the move/copy readers in CommandsExecutorTransform.cs) and calls the Revit API. Locations
// are the move/copy TransformLocation (CommandsTransform.cs); radial copies are turned with the element.rotate rules
// (CommandsRotateMirror.cs). Every copy is compared within 0.5 mm (RevitArrayRules.ToleranceMm). P9-23: before the write,
// the active view (CheckView: type, direction, perspective; first, in CheckPlan), the new elements with the inserts copied with each target (CheckPlanned), the farthest
// point of an arc or curve in a radial array (Reach) and face-hosted targets alone (CheckTargets).

// Count members in all; Vector: the linear step [dx, dy, dz] mm, or Turn: the radial step (centre and angle per member).
// Exactly one of Vector and Turn is set.
public sealed record ArrayPattern(int Count, double[]? Vector, PlanRotation? Turn);
// One copy: Step is the member it belongs to (1 is the member next to the originals, count - 1 the last).
public sealed record ArrayCopy(string SourceUid, int Step, string CopyUid);
// Copies: one per source and step, step by step, sources in request order within a step. AlsoCreated: new elements that
// are no source's copy (hosted doors and windows Revit copied with their walls), in Revit's order. Mismatch: why a copy
// is missing, else null.
public sealed record ArrayMapping(IReadOnlyList<ArrayCopy> Copies, IReadOnlyList<string> AlsoCreated, string? Mismatch);
// One member of a grouped array: UniqueId is the member (a model group), ElementUids the elements it holds (the member
// itself when it is not a group).
public sealed record ArrayMemberFacts(string UniqueId, IReadOnlyList<string> ElementUids);
// A grouped array as read after the write: its element (null when Revit made none or it is gone), the number of members
// it reports, the member holding the originals and the copied members.
public sealed record ArrayGroupFacts(string? ArrayUid, int? NumMembers, IReadOnlyList<ArrayMemberFacts> Originals, IReadOnlyList<ArrayMemberFacts> Copied);

// P9-23: a horizontal arc location curve in plan: its centre, radius and a point between its ends (which of the two arcs
// of the circle it is), in millimetres.
public sealed record ArrayArc(double CenterX, double CenterY, double RadiusMm, double[] Mid);
// P9-23: a target's array facts beyond the move/copy ones. InsertUids: the elements Revit copies with it (a wall's doors,
// windows, openings and embedded walls; HostObject.FindInserts). Arc: its location curve when that is a horizontal arc;
// CurvePoints: the tessellated points of any other curve that is no line (null for lines and other locations).
// FaceHosted: a family instance hosted on a face of its host (FamilyInstance.HostFace); HostIsDatum: that host is a
// level, reference plane or grid (a work-plane instance placed on a datum, free to array alone).
public sealed record ArrayTargetFacts(TransformTargetFacts Transform, IReadOnlyList<string> InsertUids, ArrayArc? Arc = null, IReadOnlyList<double[]>? CurvePoints = null, bool FaceHosted = false, bool HostIsDatum = false);
// P9-23: the active view: its Revit ViewType name, its view direction (toward the viewer) and whether it is a
// perspective 3D view.
public sealed record ArrayViewFacts(string ViewType, double[] ViewDirection, bool Perspective);

public static class CommandRulesArray
{
    // Revit ViewType names of the views an array of model elements is made in: plans and 3D views take both layouts;
    // sections, elevations and detail views (which look along a horizontal direction) only a linear one, since a radial
    // array turns about a vertical axis. Sheets, schedules, legends, drafting views and the rest hold no model element.
    static readonly string[] PlanViews = { "FloorPlan", "CeilingPlan", "EngineeringPlan", "AreaPlan", "ThreeD" };
    static readonly string[] VerticalViews = { "Section", "Elevation", "Detail" };

    // A linear step in a section, elevation or detail view must lie in the view's plane: the last member's offset along
    // the view direction, (count - 1) x |step . direction|, at most RevitArrayRules.ToleranceMm (0.5 mm, the readback
    // tolerance), an absolute bound so a step rounded to 0.1 mm along a skewed view is accepted.
    public const double MaxOffPlaneMm = RevitArrayRules.ToleranceMm;
    // A detail view whose direction is vertical within this fraction (a plan detail callout) is held like a plan.
    const double VerticalDirectionRatio = 1e-6;

    // P9-29: the smallest normal double. A view direction whose largest component is under it is made only of subnormal
    // components: it carries a few significant bits at most, so its direction is rounding noise, not a view; unreadable.
    const double SmallestNormal = 2.2250738585072014E-308;

    // P9-26: value (above limit) in millimetres to 0.001 mm, or to as many more places as it takes to print it above the
    // limit (0.5004 is "0.5004", not "0.5", the limit itself). P9-29: shared with the client (RevitArrayRules.Above).
    // P9-32: callers pass only a finite value already found above its limit (Above throws ArgumentOutOfRangeException
    // otherwise): CheckView's offset and Reach's reach (P9-35: also checked finite) are printed after their "> limit" test.
    static string Above(double value, double limit) => RevitArrayRules.Above(value, limit);

    // The active view (null: none) must hold the array: view_cannot_hold_array at the target list, before the write.
    // Plans, orthographic 3D views and detail views looking straight down or up take both layouts; sections, elevations
    // and other detail views a linear step in their plane (their view direction must be readable: not zero, every
    // component finite, its largest component at least the smallest normal double (P9-29: not only subnormal
    // components); it need not be a unit vector);
    // perspective 3D views and every other view (sheets, schedules, legends, drafting views...) none.
    public static void CheckView(ArrayViewFacts? view, ArrayPattern pattern)
    {
        const string field = "args.element_uids";
        if (view is null)
            throw new RevitCommandException(RevitArrayCodes.ViewCannotHoldArray, field, "Revit has no active view to array in; open a plan or 3D view of the document");
        var radial = pattern.Turn is not null;
        var kind = radial ? "a radial" : "a linear";
        if (view.Perspective)
            throw new RevitCommandException(RevitArrayCodes.ViewCannotHoldArray, field, "the active view is a perspective 3D view, which cannot hold " + kind + " array: open a plan or an orthographic 3D view and try again; nothing was arrayed");
        if (PlanViews.Contains(view.ViewType, StringComparer.Ordinal)) return;
        if (VerticalViews.Contains(view.ViewType, StringComparer.Ordinal))
        {
            // P9-26: Revit's direction need not be a unit vector; it is scaled by its largest component first, so a huge or
            // tiny but readable direction neither overflows nor underflows, and every component must be finite.
            var raw = view.ViewDirection;
            var scale = raw is { Length: 3 } && raw.All(double.IsFinite) ? raw.Max(value => Math.Abs(value)) : double.NaN;
            if (!(scale >= SmallestNormal) || !double.IsFinite(scale))
                throw new RevitCommandException(RevitArrayCodes.ViewCannotHoldArray, field, "the view direction of the " + view.ViewType + " view could not be read, so whether it can hold " + kind + " array is unknown: open a plan or 3D view and try again; nothing was arrayed");
            var direction = raw.Select(value => value / scale).ToArray();
            var unit = Math.Sqrt(direction.Sum(value => value * value));
            var level = Math.Sqrt(direction[0] * direction[0] + direction[1] * direction[1]) / unit;
            if (view.ViewType == "Detail" && level <= VerticalDirectionRatio) return;
            if (!radial)
            {
                var step = pattern.Vector!;
                var along = Math.Abs(step[0] * direction[0] + step[1] * direction[1] + step[2] * direction[2]) / unit;
                var offset = (pattern.Count - 1) * along;
                if (offset <= MaxOffPlaneMm) return;
                throw new RevitCommandException(RevitArrayCodes.ViewCannotHoldArray, field, "the step leaves the plane of the " + view.ViewType + " view: the last member would be " + Above(offset, MaxOffPlaneMm)
                    + " mm out of its plane (" + RevitArrayRules.PerStep(along, pattern.Count - 1, MaxOffPlaneMm) + " mm along its view direction per step, at most " + MaxOffPlaneMm.ToString("0.###", CultureInfo.InvariantCulture)
                    + " mm in all): give a step parallel to the view, or open a plan or 3D view, and try again; nothing was arrayed");
            }
        }
        var open = radial ? "open a plan or 3D view (a radial array turns about a vertical axis)" : "open a plan, 3D, section or elevation view";
        throw new RevitCommandException(RevitArrayCodes.ViewCannotHoldArray, field, "the active view is a " + view.ViewType + " view, which cannot hold " + kind + " array: " + open + " and try again; nothing was arrayed");
    }

    // Everything before the write, in order: the active view; then the targets' facts are read (read: resolving the
    // targets, their inserts, arcs and face hosts) and each target checked; then the planned new elements. Returns the
    // facts read.
    public static IReadOnlyList<ArrayTargetFacts> CheckPlan(ArrayViewFacts? view, Func<IReadOnlyList<ArrayTargetFacts>> read, ArrayPattern pattern, bool grouped)
    {
        CheckView(view, pattern);
        var facts = read();
        CheckTargets(facts, pattern, grouped);
        CheckPlanned(facts, pattern.Count);
        return facts;
    }

    // The new elements the write will make: every target and every insert Revit copies with one (each counted once), per
    // copied member.
    public static long PlannedNewElements(IReadOnlyList<ArrayTargetFacts> targets, int count)
    {
        var made = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var target in targets)
        {
            made.Add(target.Transform.Uid);
            foreach (var insert in target.InsertUids) made.Add(insert);
        }
        return (long)made.Count * (count - 1);
    }

    // Above RevitArrayRules.MaxNewElements before the write: array_too_large at args.count, nothing arrayed.
    public static void CheckPlanned(IReadOnlyList<ArrayTargetFacts> targets, int count)
    {
        var planned = PlannedNewElements(targets, count);
        if (planned <= RevitArrayRules.MaxNewElements) return;
        var perMember = count > 1 ? planned / (count - 1) : 0;
        throw new RevitCommandException(RevitArrayCodes.ArrayTooLarge, "args.count", "the array would make " + planned.ToString(CultureInfo.InvariantCulture) + " new elements ("
            + perMember.ToString(CultureInfo.InvariantCulture) + " per member: the elements and the doors, windows and openings Revit copies with them, x " + (count - 1).ToString(CultureInfo.InvariantCulture)
            + " copied members); at most 1000 in one request: array fewer elements or members at a time; nothing was arrayed");
    }

    // Every target in request order (fields args.element_uids[i]), with the array facts.
    public static void CheckTargets(IReadOnlyList<ArrayTargetFacts> facts, ArrayPattern pattern, bool grouped)
    {
        var uids = facts.Select(fact => fact.Transform.Uid).ToArray();
        for (var i = 0; i < facts.Count; i++) CheckTarget(facts[i], uids, pattern, grouped, "args.element_uids[" + i.ToString(CultureInfo.InvariantCulture) + "]");
    }

    public const double ToleranceMm = RevitArrayRules.ToleranceMm;
    public const double RotationToleranceRad = 1e-6;

    public static ArrayPattern PatternOf(ElementArrayArgs args) => args.Layout switch
    {
        LinearArrayLayout linear => new ArrayPattern(args.Count, CommandRulesTransform.Vector(linear.Vector), null),
        RadialArrayLayout radial => new ArrayPattern(args.Count, null, new PlanRotation(radial.Center.X.Millimetres, radial.Center.Y.Millimetres, radial.Angle.Radians, radial.AngleDeg)),
        _ => throw new ArgumentException("unknown array layout", nameof(args)),
    };

    // Refusal order: pinned, view-specific, group member, hosted without host (the move/copy codes), then
    // element_not_arrayable: no location; in a radial or grouped array a hosted or face-hosted element whose host is not
    // a target; in a grouped array a hosted or face-hosted element whose host is also a target (the array call gets only
    // the host, which carries it, while Revit would group its inserts with it); in a radial array a box-only location (a
    // box does not turn), a point of it (the farthest point of an arc or curve included) farther than 1 km from the axis
    // or at no finite distance, or a copy the 0.5 mm readback could not tell from the original.
    public static void CheckTarget(ArrayTargetFacts target, IReadOnlyCollection<string> targetUids, ArrayPattern pattern, bool grouped, string field)
    {
        var facts = target.Transform;
        if (facts.Pinned) throw new RevitCommandException(RevitTransformCodes.ElementPinned, field, facts.Uid + " is pinned; unpin it in Revit first");
        if (facts.ViewSpecific) throw new RevitCommandException(RevitTransformCodes.ElementViewSpecific, field, facts.Uid + " is view-specific (annotation or detail); only model elements are arrayed");
        if (facts.Grouped) throw new RevitCommandException(RevitTransformCodes.ElementInGroup, field, facts.Uid + " is a group member; edit or ungroup the group in Revit first");
        if (facts.HostedPlacement && !facts.HostPresent) throw new RevitCommandException(RevitTransformCodes.HostMissing, field, facts.Uid + " is a hosted element whose host is missing");
        if (Unarrayable(target, targetUids, pattern, grouped) is { } reason) throw new RevitCommandException(RevitArrayCodes.ElementNotArrayable, field, facts.Uid + " " + reason);
    }

    // Revit's own refusal of the array call, answered with the array code at the whole target list.
    public static RevitCommandException RevitRefused(string message) =>
        new(RevitArrayCodes.ElementNotArrayable, "args.element_uids", "Revit refused to array these elements: " + message);

    // The new elements the write made (the copies, and the doors and windows Revit copied with their walls; not the member
    // groups or the array element) above RevitArrayRules.MaxNewElements: array_too_large, and the write is rolled back.
    // A backstop for CheckPlanned, which counts the inserts before the write.
    public static void CheckTotal(int newElements)
    {
        if (newElements > RevitArrayRules.MaxNewElements)
            throw new RevitCommandException(RevitArrayCodes.ArrayTooLarge, "args.count", "the array made " + newElements.ToString(CultureInfo.InvariantCulture) + " new elements (the copies and the doors and windows copied with them); at most 1000 in one request: array fewer elements or members at a time; nothing was kept");
    }

    // Every target in request order (fields args.element_uids[i]), with only the move/copy facts (no inserts, arc, curve
    // points or face host).
    public static void CheckTargets(IReadOnlyList<TransformTargetFacts> facts, ArrayPattern pattern, bool grouped) =>
        CheckTargets(facts.Select(fact => new ArrayTargetFacts(fact, Array.Empty<string>())).ToArray(), pattern, grouped);

    static string? Unarrayable(ArrayTargetFacts target, IReadOnlyCollection<string> targetUids, ArrayPattern pattern, bool grouped)
    {
        var facts = target.Transform;
        if (facts.Location is not { } location) return "has no location point, location curve, sketch profile or bounding box to array and read back";
        var radial = pattern.Turn is not null;
        var layout = radial ? "radial" : "grouped";
        var hostTargeted = facts.HostUid is not null && targetUids.Contains(facts.HostUid, StringComparer.OrdinalIgnoreCase);
        if ((radial || grouped) && facts.HostedPlacement && !hostTargeted)
            return "is hosted by " + (facts.HostUid ?? "another element") + ", which is not a target: in a " + layout + " array a hosted element goes only with its host; include the host";
        if ((radial || grouped) && FaceHostedOnElement(target) && !hostTargeted)
            return "is face-hosted on " + (facts.HostUid ?? "a face of another element") + ", which is not a target: in a " + layout + " array a face-hosted element goes only with its host; include the host";
        if (grouped && facts.HostedPlacement && hostTargeted)
            return "is hosted by " + facts.HostUid + ", which is also a target: in a grouped array Revit groups a host's doors and windows with it; array the host alone";
        if (grouped && FaceHostedOnElement(target) && hostTargeted)
            return "is face-hosted on " + facts.HostUid + ", which is also a target: in a grouped array Revit groups a host's face-hosted elements with it; array the host alone";
        if (!radial) return null;
        if (location.Kind == TransformLocationKinds.Box) return "is read back only by its bounding box, which does not turn with the element: it cannot be arrayed radially";
        var turn = pattern.Turn!;
        var reach = Reach(target, turn.CenterX, turn.CenterY);
        // P9-35: Above takes finite values only.
        if (!double.IsFinite(reach)) return "has a location whose distance from the radial axis is not a finite number";
        if (reach > RevitArrayRules.MaxExtentMm)
            return "reaches " + Above(reach, RevitArrayRules.MaxExtentMm) + " mm from the radial axis; at most 1000000 mm (1 km)";
        for (var step = 1; step < pattern.Count; step++)
            if (Compare(Expected(location, pattern, step), location, "x") is null)
                return "would have copy " + step.ToString(CultureInfo.InvariantCulture) + " within 0.5 mm of itself and no readable rotation: the readback could not tell the copy from the original; use another angle or a centre farther from it";
        return null;
    }

    // Face-hosted on an element it goes with; a work-plane instance on a level, reference plane or grid is free.
    static bool FaceHostedOnElement(ArrayTargetFacts target) => target.FaceHosted && !target.HostIsDatum;

    static double PlanDistance(double[] point, double x, double y) => RevitArrayRules.Norm(point[0] - x, point[1] - y);

    // Angle in [0, 2 pi) from a to b, counter-clockwise.
    static double Sweep(double from, double to)
    {
        var turn = 2 * Math.PI;
        var sweep = (to - from) % turn;
        return sweep < 0 ? sweep + turn : sweep;
    }

    // The largest plan distance from the vertical axis through (x, y) to any point of the target's location: its points,
    // the tessellated points of a curve, and for an arc the point of its circle farthest from the axis when that point is
    // on the arc (the arc from its start to its end through Mid). P9-35: not finite when a point is not or it overflows.
    public static double Reach(ArrayTargetFacts target, double x, double y)
    {
        var location = target.Transform.Location;
        // Math.Max keeps a NaN, Enumerable.Max drops it.
        var reach = location is null ? 0 : PointsOf(location).Select(point => PlanDistance(point, x, y)).Aggregate(0.0, Math.Max);
        if (location is null || location.Kind != TransformLocationKinds.Curve) return reach;
        foreach (var point in target.CurvePoints ?? Array.Empty<double[]>()) reach = Math.Max(reach, PlanDistance(point, x, y));
        if (target.Arc is not { } arc || location.B is null) return reach;
        reach = Math.Max(reach, PlanDistance(arc.Mid, x, y));
        var offset = RevitArrayRules.Norm(arc.CenterX - x, arc.CenterY - y);
        // Centred on the axis: every point of the arc is RadiusMm away.
        if (offset < 1e-9) return Math.Max(reach, arc.RadiusMm);
        double Angle(double px, double py) => Math.Atan2(py - arc.CenterY, px - arc.CenterX);
        var start = Angle(location.A[0], location.A[1]);
        var span = Sweep(start, Angle(location.B[0], location.B[1]));
        var counterClockwise = Sweep(start, Angle(arc.Mid[0], arc.Mid[1])) <= span;
        var farthest = Sweep(start, Math.Atan2(arc.CenterY - y, arc.CenterX - x));
        if ((farthest <= span) == counterClockwise) reach = Math.Max(reach, offset + arc.RadiusMm);
        return reach;
    }

    // Where copy `step` of a location belongs: shifted by step x the vector, or turned by step x the angle (a point's own
    // rotation grown by it).
    public static TransformLocation Expected(TransformLocation location, ArrayPattern pattern, int step)
    {
        if (pattern.Vector is { } vector) return CommandRulesTransform.Shift(location, vector.Select(value => value * step).ToArray());
        var turn = pattern.Turn!;
        return CommandRulesRotateMirror.Rotate(location, turn with { AngleRad = turn.AngleRad * step, AngleDeg = turn.AngleDeg is { } degrees ? degrees * step : null });
    }

    static double Distance(double[] a, double[] b)
    {
        double dx = a[0] - b[0], dy = a[1] - b[1], dz = a[2] - b[2];
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    static string Format(double[] point) =>
        "(" + string.Join(", ", point.Select(value => value.ToString("0.###", CultureInfo.InvariantCulture))) + ")";

    // Null when observed is the expected location within 0.5 mm (points in order; a rotation read before must still be
    // readable and within 1e-6 rad, modulo a full turn), else what differs.
    public static string? Compare(TransformLocation expected, TransformLocation? observed, string what)
    {
        if (observed is null) return what + " has no readable location";
        if (observed.Kind != expected.Kind) return what + " has a location " + observed.Kind + " where a location " + expected.Kind + " is expected";
        if (expected.Kind == TransformLocationKinds.Profile)
        {
            var wanted = expected.Points ?? Array.Empty<double[]>();
            var seen = observed.Points ?? Array.Empty<double[]>();
            if (seen.Count != wanted.Count) return what + " sketch profile has " + seen.Count + " curve end points where " + wanted.Count + " are expected";
            for (var i = 0; i < wanted.Count; i++)
                if (!(Distance(seen[i], wanted[i]) <= ToleranceMm))
                    return what + " sketch profile point " + i + " is at " + Format(seen[i]) + " mm, expected " + Format(wanted[i]) + " within 0.5 mm";
            return null;
        }
        if (!(Distance(observed.A, expected.A) <= ToleranceMm))
            return what + " location " + expected.Kind + (expected.Kind == TransformLocationKinds.Point ? "" : expected.Kind == TransformLocationKinds.Curve ? " start" : " min") + " is at " + Format(observed.A) + " mm, expected " + Format(expected.A) + " within 0.5 mm";
        if (expected.B is not null && (observed.B is null || !(Distance(observed.B, expected.B) <= ToleranceMm)))
            return what + " location " + expected.Kind + (expected.Kind == TransformLocationKinds.Curve ? " end" : " max") + " is at " + (observed.B is null ? "nothing" : Format(observed.B)) + " mm, expected " + Format(expected.B) + " within 0.5 mm";
        if (expected.RotationRad is { } read && observed.RotationRad is null) return what + " rotation (" + Degrees(read) + " degrees expected) cannot be read";
        if (expected.RotationRad is { } rotation && observed.RotationRad is { } turned && !(Math.Abs(CommandRulesTransform.AngleDifference(turned, rotation)) <= RotationToleranceRad))
            return what + " rotation is " + Degrees(turned) + " degrees, expected " + Degrees(rotation);
        return null;
    }

    static string Degrees(double radians)
    {
        var degrees = radians * 180 / Math.PI % 360;
        if (degrees < 0) degrees += 360;
        return degrees.ToString("0.###", CultureInfo.InvariantCulture);
    }

    static IEnumerable<double[]> PointsOf(TransformLocation location)
    {
        yield return location.A;
        if (location.B is not null) yield return location.B;
        foreach (var point in location.Points ?? Array.Empty<double[]>()) yield return point;
    }

    // Largest distance between corresponding points (ranks candidate copies).
    static double Deviation(TransformLocation expected, TransformLocation observed) =>
        PointsOf(expected).Zip(PointsOf(observed), Distance).DefaultIfEmpty(0).Max();

    // Every (source, step) slot is matched to one new element of the same key at the slot's expected location within
    // 0.5 mm: nearest first (ties by step, source, then new element order), slots left over then by augmenting paths.
    // A slot left without a copy is a mismatch (the first, step by step, is named); new elements no slot takes are
    // AlsoCreated.
    public static ArrayMapping MapCopies(IReadOnlyList<TransformCandidate> sources, IReadOnlyList<TransformCandidate> created, ArrayPattern pattern)
    {
        var slots = new List<(int Source, int Step, TransformLocation Expected)>();
        for (var step = 1; step < pattern.Count; step++)
            for (var s = 0; s < sources.Count; s++)
            {
                if (sources[s].Location is not { } location) return new ArrayMapping(Array.Empty<ArrayCopy>(), Array.Empty<string>(), "source " + sources[s].Uid + " has no location to map its copies by");
                slots.Add((s, step, Expected(location, pattern, step)));
            }
        var candidates = new List<(double Deviation, int Slot, int Copy)>();
        for (var slot = 0; slot < slots.Count; slot++)
            for (var c = 0; c < created.Count; c++)
                if (string.Equals(created[c].Key, sources[slots[slot].Source].Key, StringComparison.Ordinal) && created[c].Location is { } observed && Compare(slots[slot].Expected, observed, "copy") is null)
                    candidates.Add((Deviation(slots[slot].Expected, observed), slot, c));
        var ranked = candidates.OrderBy(candidate => candidate.Deviation).ThenBy(candidate => candidate.Slot).ThenBy(candidate => candidate.Copy).ToArray();
        var copyOf = Enumerable.Repeat(-1, slots.Count).ToArray();
        var slotOf = Enumerable.Repeat(-1, created.Count).ToArray();
        foreach (var (_, slot, copy) in ranked)
        {
            if (copyOf[slot] >= 0 || slotOf[copy] >= 0) continue;
            copyOf[slot] = copy;
            slotOf[copy] = slot;
        }
        var options = Enumerable.Range(0, slots.Count).Select(slot => ranked.Where(candidate => candidate.Slot == slot).Select(candidate => candidate.Copy).ToArray()).ToArray();
        bool Augment(int slot, bool[] visited)
        {
            foreach (var copy in options[slot])
            {
                if (visited[copy]) continue;
                visited[copy] = true;
                if (slotOf[copy] < 0 || Augment(slotOf[copy], visited))
                {
                    copyOf[slot] = copy;
                    slotOf[copy] = slot;
                    return true;
                }
            }
            return false;
        }
        for (var slot = 0; slot < slots.Count; slot++)
            if (copyOf[slot] < 0) Augment(slot, new bool[created.Count]);
        for (var slot = 0; slot < slots.Count; slot++)
            if (copyOf[slot] < 0)
                return new ArrayMapping(Array.Empty<ArrayCopy>(), Array.Empty<string>(), "no new element of the same kind sits where copy " + slots[slot].Step.ToString(CultureInfo.InvariantCulture) + " of " + sources[slots[slot].Source].Uid
                    + " belongs, at " + Format(slots[slot].Expected.A) + " mm (within 0.5 mm)");
        return new ArrayMapping(slots.Select((slot, i) => new ArrayCopy(sources[slot.Source].Uid, slot.Step, created[copyOf[i]].Uid)).ToArray(),
            created.Where((_, c) => slotOf[c] < 0).Select(copy => copy.Uid).ToArray(), null);
    }

    // A grouped array: an array element with count members, count - 1 copied members, every source in the originals'
    // member, and the copies of one step all in one copied member, a different one for each step.
    public static string? CheckGroups(ArrayMapping mapping, IReadOnlyList<string> sourceUids, ArrayGroupFacts groups, int count)
    {
        if (groups.ArrayUid is null) return "no array element was read: Revit made no grouped array";
        if (groups.NumMembers != count) return "the array has " + (groups.NumMembers?.ToString(CultureInfo.InvariantCulture) ?? "an unreadable number of") + " members, expected " + count.ToString(CultureInfo.InvariantCulture);
        if (groups.Copied.Count != count - 1) return "the array has " + groups.Copied.Count.ToString(CultureInfo.InvariantCulture) + " copied members, expected " + (count - 1).ToString(CultureInfo.InvariantCulture);
        static bool Holds(ArrayMemberFacts member, string uid) => member.ElementUids.Contains(uid, StringComparer.OrdinalIgnoreCase);
        foreach (var source in sourceUids)
            if (!groups.Originals.Any(member => Holds(member, source))) return "source " + source + " is not in the array's first member";
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var step in mapping.Copies.GroupBy(copy => copy.Step))
        {
            var members = step.Select(copy => groups.Copied.FirstOrDefault(member => Holds(member, copy.CopyUid))?.UniqueId).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (members.Length != 1 || members[0] is null) return "the copies of member " + (step.Key + 1).ToString(CultureInfo.InvariantCulture) + " are not together in one copied member of the array";
            if (!used.Add(members[0]!)) return "the copies of member " + (step.Key + 1).ToString(CultureInfo.InvariantCulture) + " are in the same array member as those of another member";
        }
        return null;
    }

    // The reply's created list: the copies, step by step, then the extra copies, then (grouped) the member groups that
    // are not copies themselves, the originals' group and the array element.
    public static IReadOnlyList<string> Created(ArrayMapping mapping, ArrayGroupFacts? groups)
    {
        var created = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? uid) { if (uid is not null && seen.Add(uid)) created.Add(uid); }
        foreach (var copy in mapping.Copies) Add(copy.CopyUid);
        foreach (var uid in mapping.AlsoCreated) Add(uid);
        if (groups is null) return created;
        var sources = new HashSet<string>(mapping.Copies.Select(copy => copy.SourceUid), StringComparer.OrdinalIgnoreCase);
        foreach (var member in groups.Copied) Add(member.UniqueId);
        foreach (var member in groups.Originals.Where(member => !sources.Contains(member.UniqueId))) Add(member.UniqueId);
        Add(groups.ArrayUid);
        return created;
    }
}

public static class CommandReadbackArray
{
    // Sources unchanged within 0.5 mm, every (source, step) mapped to a copy where the array puts it, and for a grouped
    // array (groups not null) the array's members as CommandRulesArray.CheckGroups expects.
    public static string? Arrayed(IReadOnlyList<TransformCandidate> sources, IReadOnlyList<TransformLocation?> sourcesAfter, IReadOnlyList<TransformCandidate> created, ArrayPattern pattern, ArrayGroupFacts? groups)
    {
        for (var i = 0; i < sources.Count; i++)
        {
            if (sources[i].Location is not { } before) return "source " + sources[i].Uid + " has no location";
            if (CommandRulesArray.Compare(before, sourcesAfter[i], "source " + sources[i].Uid) is { } moved) return moved;
        }
        var mapping = CommandRulesArray.MapCopies(sources, created, pattern);
        if (mapping.Mismatch is not null) return mapping.Mismatch;
        return groups is null ? null : CommandRulesArray.CheckGroups(mapping, sources.Select(source => source.Uid).ToArray(), groups, pattern.Count);
    }

    // {kind, count, grouped, vector_mm | center_mm + angle_deg, copies[{source_unique_id, step, copy_unique_id, location}],
    // also_created, array: null | {unique_id, num_members, original_member_unique_ids, copied_member_unique_ids}}.
    public static string ArrayJson(ArrayPattern pattern, bool grouped, ArrayMapping mapping, IReadOnlyList<TransformCandidate> created, ArrayGroupFacts? groups) => Write(writer =>
    {
        writer.WriteString("kind", pattern.Vector is null ? "radial" : "linear");
        writer.WriteNumber("count", pattern.Count);
        writer.WriteBoolean("grouped", grouped);
        if (pattern.Vector is { } vector) Numbers(writer, "vector_mm", vector);
        else
        {
            var turn = pattern.Turn!;
            Numbers(writer, "center_mm", new[] { turn.CenterX, turn.CenterY });
            writer.WriteNumber("angle_deg", turn.AngleDeg ?? turn.AngleRad * 180 / Math.PI);
        }
        writer.WriteStartArray("copies");
        foreach (var copy in mapping.Copies)
        {
            writer.WriteStartObject();
            writer.WriteString("source_unique_id", copy.SourceUid);
            writer.WriteNumber("step", copy.Step);
            writer.WriteString("copy_unique_id", copy.CopyUid);
            Location(writer, "location", created.FirstOrDefault(candidate => candidate.Uid == copy.CopyUid)?.Location);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteStartArray("also_created");
        foreach (var uid in mapping.AlsoCreated) writer.WriteStringValue(uid);
        writer.WriteEndArray();
        if (groups is null) { writer.WriteNull("array"); return; }
        writer.WriteStartObject("array");
        if (groups.ArrayUid is null) writer.WriteNull("unique_id"); else writer.WriteString("unique_id", groups.ArrayUid);
        if (groups.NumMembers is { } members) writer.WriteNumber("num_members", members); else writer.WriteNull("num_members");
        writer.WriteStartArray("original_member_unique_ids");
        foreach (var member in groups.Originals) writer.WriteStringValue(member.UniqueId);
        writer.WriteEndArray();
        writer.WriteStartArray("copied_member_unique_ids");
        foreach (var member in groups.Copied) writer.WriteStringValue(member.UniqueId);
        writer.WriteEndArray();
        writer.WriteEndObject();
    });

    static string Write(Action<Utf8JsonWriter> body)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            body(writer);
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    static void Numbers(Utf8JsonWriter writer, string name, IEnumerable<double> values)
    {
        writer.WriteStartArray(name);
        foreach (var value in values) writer.WriteNumberValue(value);
        writer.WriteEndArray();
    }

    static void Location(Utf8JsonWriter writer, string name, TransformLocation? location)
    {
        if (location is null) { writer.WriteNull(name); return; }
        writer.WriteStartObject(name);
        writer.WriteString("kind", location.Kind);
        switch (location.Kind)
        {
            case TransformLocationKinds.Point:
                Numbers(writer, "point", location.A);
                if (location.RotationRad is { } rotation) writer.WriteNumber("rotation_deg", rotation * 180 / Math.PI);
                break;
            case TransformLocationKinds.Curve:
                Numbers(writer, "start", location.A);
                if (location.B is not null) Numbers(writer, "end", location.B);
                break;
            case TransformLocationKinds.Profile:
                writer.WriteStartArray("points");
                foreach (var point in location.Points ?? Array.Empty<double[]>())
                {
                    writer.WriteStartArray();
                    foreach (var value in point) writer.WriteNumberValue(value);
                    writer.WriteEndArray();
                }
                writer.WriteEndArray();
                break;
            default:
                Numbers(writer, "min", location.A);
                if (location.B is not null) Numbers(writer, "max", location.B);
                break;
        }
        writer.WriteEndObject();
    }
}
