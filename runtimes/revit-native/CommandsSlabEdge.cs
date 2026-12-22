using Bim.Core;
using System.Globalization;
using System.Text;
using System.Text.Json;
namespace Bim.Revit;

// slab_edge.create (P9-19): the type choice, the floor top edge each request names, readback checks and readback JSON,
// in millimetres. Autodesk-free on purpose: tests/revit-commands source-links this file. CommandsExecutorSlabEdge.cs
// reads the Revit facts (the floor's sketch, its top faces' edges, the created slab edge).

// An element type a type reference may name. IsSlabEdge: a SlabEdgeType; Kind: what any other type is, for the refusal.
public sealed record SlabEdgeTypeCandidate(string UniqueId, string Name, string Family, bool IsSlabEdge, string Kind);
// One edge of the floor's sketch boundary, in sketch order: its plan ends, or Straight false for an arc or spline. Loop:
// which closed loop of the sketch it belongs to (0 for the first loop Revit lists, which need not be the outer one).
// Through: plan points along a curved edge (its tessellation, ends included, then its parameter midpoint), so its extent
// and the side of its chord it bulges to show; null for a line.
// Centre and Radius: a circular arc's plan centre and radius in millimetres (P9-25); for an elliptical edge (P9-28) Radius
// is its radius along Axis (a plan direction, any length; null means +x) and RadiusAcross its radius across it (null:
// equal to Radius, a circle). All null for a line, a spline or any other curve.
public sealed record SlabEdgeSketchCurve(bool Straight, PlanPoint Start, PlanPoint End, int Loop = 0, IReadOnlyList<PlanPoint>? Through = null, PlanPoint? Centre = null, double? Radius = null, double? RadiusAcross = null, PlanPoint? Axis = null);
// One straight edge of a top face of the floor as Revit's geometry gives it, ends in model millimetres. Key: the
// executor's handle on the edge's Reference.
public sealed record SlabEdgeTopEdge(int Key, Vec3 Start, Vec3 End);
// What the floor reference names. NotFloor: the Revit class (and category) of an element that is not a floor, else null.
// Sketches: how many sketches the floor owns; Sketch holds the curves of the one sketch, empty unless there is exactly one.
// Unbound (P9-31): how many curves of that sketch have no ends (Curve.IsBound false, such as a full circle or ellipse,
// whose GetEndPoint throws); Sketch is then empty, and an index is refused.
public sealed record SlabEdgeFloorFacts(string UniqueId, string? NotFloor, IReadOnlyList<SlabEdgeSketchCurve> Sketch, IReadOnlyList<SlabEdgeTopEdge> TopEdges, int Sketches, int Unbound = 0);
// The top edge a request item named. SketchIndex: the sketch edge it lies over (null when none does). NoIndex (P9-34):
// for an edge picked by line with no index, why it has none (the floor's edges are not numbered, such as a sketch with
// an unbound curve, or the edge is not on the outer boundary; on a sketch of one loop, P9-37, it does not follow a
// straight boundary edge end to end); null when it has an index or was picked by index.
public sealed record ResolvedSlabEdge(string FloorUid, int? SketchIndex, SlabEdgeTopEdge Edge, string? NoIndex = null);
// A created slab edge. TypeUid null: unreadable. HostFloorUids: the requested floors that list it among their
// dependents. Offsets null: unreadable. BoxMin and BoxMax: its model bounding box, null when Revit gives none.
// A floor of the document and the UniqueIds of its dependent slab edges.
public sealed record SlabEdgeFloorDependents(string FloorUid, IReadOnlyList<string> SlabEdgeUids);
public sealed record ObservedSlabEdge(string UniqueId, string? TypeUid, IReadOnlyList<string> HostFloorUids, double? VerticalOffsetMm, double? HorizontalOffsetMm, Vec3? BoxMin, Vec3? BoxMax);

public static class CommandRulesSlabEdge
{
    // How close, in plan, the ends of a top edge must be to the ends asked for (or to the ends of its sketch edge).
    public const double PlanToleranceMm = 1.0;

    static string F(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
    static string F(PlanPoint point) => "(" + F(point.X) + ", " + F(point.Y) + ")";
    static PlanPoint Plan(Vec3 point) => new(point.X, point.Y);
    // A distance in plan (P9-22): ends 0.9 mm off along both x and y are 1.27 mm away and do not match.
    static bool Near(PlanPoint a, PlanPoint b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)) <= PlanToleranceMm;
    // The same plan segment, in either direction.
    static bool Over(SlabEdgeTopEdge edge, PlanPoint start, PlanPoint end) =>
        (Near(Plan(edge.Start), start) && Near(Plan(edge.End), end)) || (Near(Plan(edge.Start), end) && Near(Plan(edge.End), start));

    // The slab edge type a reference names. A reference only another kind of type answers to is refused saying what it
    // is, not as missing; an ambiguous name among slab edge types stays reference_not_found.
    public static int PickType(IReadOnlyList<SlabEdgeTypeCandidate> types, string reference)
    {
        static CommandCandidate Candidate(SlabEdgeTypeCandidate type) => new(type.UniqueId, type.Name, CommandReferences.Qualified(type.Family, type.Name));
        var slabEdges = Enumerable.Range(0, types.Count).Where(i => types[i].IsSlabEdge).ToArray();
        try { return slabEdges[CommandReferences.Resolve(reference, slabEdges.Select(i => Candidate(types[i])).ToArray(), "args.type", "slab edge type")]; }
        catch (RevitCommandException)
        {
            if (slabEdges.Any(i => CommandReferences.Count(reference, new[] { Candidate(types[i]) }) > 0)) throw;
            var other = types.FirstOrDefault(type => !type.IsSlabEdge && CommandReferences.Count(reference, new[] { Candidate(type) }) > 0);
            if (other is null) throw;
            throw new RevitCommandException(RevitSlabEdgeCodes.TypeNotSlabEdge, "args.type", "'" + reference + "' is a " + other.Kind + ", not a slab edge type; pick one from revit_query_family_symbols with category slab_edge");
        }
    }

    // The top edge one request item names; field: "args.edges[i]".
    public static ResolvedSlabEdge Pick(SlabEdgeFloorFacts floor, SlabEdgeRef edge, string field)
    {
        if (floor.NotFloor is { } what)
            throw new RevitCommandException(RevitSlabEdgeCodes.EdgeNotFloorTopEdge, field + ".floor_uid", "the element is a " + what + ", not a floor; a slab edge runs along the top edges of floors");
        if (edge.Index is { } index)
        {
            const string ByLine = "pick the edge by line";
            if (Unnumbered(floor, out var found) is { } why)
                throw new RevitCommandException(RevitSlabEdgeCodes.EdgeNotFloorTopEdge, field + ".index", why + "; " + ByLine);
            var outer = found!;
            // Every other loop: a hole, or a separate outline whose box lies within the outer one's (an island in an L's
            // notch); both are named loops (P9-25). The boundary is called outer whenever there are other loops.
            var others = floor.Sketch.Select(item => item.Loop).Distinct().Count() - 1;
            var named = others > 0 ? "outer boundary" : "boundary";
            if (index >= outer.Count)
            {
                var otherEdges = floor.Sketch.Count - outer.Count;
                throw new RevitCommandException(RevitSlabEdgeCodes.EdgeNotFloorTopEdge, field + ".index", "the floor's " + named + " has " + outer.Count.ToString(CultureInfo.InvariantCulture) + " edges (index 0 to " + (outer.Count - 1).ToString(CultureInfo.InvariantCulture) + ")"
                    + (others > 0 ? "; the " + otherEdges.ToString(CultureInfo.InvariantCulture) + " edges of the " + others.ToString(CultureInfo.InvariantCulture)
                        + (others == 1 ? " other loop in its sketch (an opening, or a separate outline" : " other loops in its sketch (openings, or separate outlines") + " within the outer boundary's box) are not numbered: pick them by line" : ""));
            }
            var curve = outer[index];
            if (!curve.Straight)
                throw new RevitCommandException(RevitSlabEdgeCodes.EdgeNotFloorTopEdge, field + ".index", "edge " + index.ToString(CultureInfo.InvariantCulture) + " of the floor's " + named + " is curved; slab_edge.create takes straight edges only");
            var over = floor.TopEdges.Where(top => Over(top, curve.Start, curve.End)).ToArray();
            if (over.Length == 0)
                throw new RevitCommandException(RevitSlabEdgeCodes.EdgeNotFloorTopEdge, field + ".index", "no straight top edge of the floor lies over edge " + index.ToString(CultureInfo.InvariantCulture) + " of its " + named + ", " + F(curve.Start) + " to " + F(curve.End) + " (a join or cut may have changed it); top edges: " + List(floor));
            return new ResolvedSlabEdge(floor.UniqueId, index, Highest(over));
        }
        if (edge.Start is not { } first || edge.End is not { } last) throw new RevitCommandException(RevitCommandCodes.ArgsInvalid, field, "an edge needs index or line");
        var start = new PlanPoint(first.X.Millimetres, first.Y.Millimetres);
        var end = new PlanPoint(last.X.Millimetres, last.Y.Millimetres);
        var picked = floor.TopEdges.Where(top => Over(top, start, end)).ToArray();
        if (picked.Length == 0)
            throw new RevitCommandException(RevitSlabEdgeCodes.EdgeNotFloorTopEdge, field + ".line", "no straight top edge of the floor runs from " + F(start) + " to " + F(end) + " in plan (each end within 1 mm, either way); top edges: " + List(floor));
        var chosen = Highest(picked);
        // The index it has, counted as an index request counts it: the outer boundary of the floor's one sketch only.
        // With none, the reply says why (P9-34): the reason an index would be refused, or the edge is off that boundary.
        if (Unnumbered(floor, out var boundary) is { } unnumbered) return new ResolvedSlabEdge(floor.UniqueId, null, chosen, unnumbered);
        var outerEdges = boundary!;
        var sketch = Enumerable.Range(0, outerEdges.Count).Where(i => outerEdges[i].Straight && Over(chosen, outerEdges[i].Start, outerEdges[i].End)).Cast<int?>().FirstOrDefault();
        // P9-37: a sketch of one loop has no openings or separate outlines, so its reason names neither: the top edge
        // does not follow a straight boundary edge end to end, such as one a join or cut has shortened.
        if (sketch is not null) return new ResolvedSlabEdge(floor.UniqueId, sketch, chosen);
        return new ResolvedSlabEdge(floor.UniqueId, null, chosen, floor.Sketch.Select(item => item.Loop).Distinct().Count() > 1
            ? "the edge is not on the floor's outer boundary, whose edges alone are numbered (the edges of openings, or of separate outlines within the outer boundary's box, are not)"
            : "the edge does not run end to end (each end within 1 mm) along a straight edge of the floor's boundary, whose edges alone are numbered; a join or cut may have changed it");
    }

    // Why the floor's edges are not numbered (P9-34: shared by an index refusal and a line pick's reply), or null with
    // its outer boundary. The text stops where an index refusal adds "; pick the edge by line".
    static string? Unnumbered(SlabEdgeFloorFacts floor, out IReadOnlyList<SlabEdgeSketchCurve>? outer)
    {
        outer = null;
        if (floor.Sketches == 0) return "the floor owns no sketch, so its edges are not numbered";
        if (floor.Sketches != 1) return "the floor owns " + floor.Sketches.ToString(CultureInfo.InvariantCulture) + " sketches, not one, so its edges are not numbered";
        if (floor.Unbound > 0)
            return "the floor's sketch has " + floor.Unbound.ToString(CultureInfo.InvariantCulture) + (floor.Unbound == 1 ? " curve" : " curves")
                + " without ends (an unbound curve, such as a full circle or ellipse), so its edges are not numbered";
        if (floor.Sketch.Count == 0) return "the floor's sketch has no edges";
        outer = Outer(floor.Sketch, out var outlines);
        if (outer is null)
            return (outlines > 1 ? "the floor's sketch has " + outlines.ToString(CultureInfo.InvariantCulture) + " separate outlines" : "the floor's sketch has no one outer boundary") + ", so its edges are not numbered";
        return null;
    }

    // The outer boundary of a sketch, its curves in sketch order: the one loop whose plan box (of the curve ends, the
    // points along its curved edges and a circular or elliptical arc's extremes) lies inside no other loop's box, within
    // the 1 mm plan tolerance; the other loops (holes, or an island in an L's notch) are not numbered. Null when there is
    // not exactly one such loop (two separate outlines, or two loops whose boxes differ by no more than rounding);
    // outlines: how many such loops there are.
    public static IReadOnlyList<SlabEdgeSketchCurve>? Outer(IReadOnlyList<SlabEdgeSketchCurve> sketch, out int outlines)
    {
        var loops = sketch.GroupBy(curve => curve.Loop).Select(group => group.ToArray()).ToArray();
        static (double MinX, double MinY, double MaxX, double MaxY) Box(SlabEdgeSketchCurve[] loop)
        {
            var points = loop.SelectMany(curve => new[] { curve.Start, curve.End }.Concat(curve.Through ?? Array.Empty<PlanPoint>()).Concat(Extremes(curve))).ToArray();
            return (points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X), points.Max(p => p.Y));
        }
        var boxes = loops.Select(Box).ToArray();
        // P9-25: within the tolerance, so boxes that differ only by rounding hold each other (and neither is outer).
        static bool Inside((double MinX, double MinY, double MaxX, double MaxY) a, (double MinX, double MinY, double MaxX, double MaxY) b) =>
            a.MinX >= b.MinX - PlanToleranceMm && a.MinY >= b.MinY - PlanToleranceMm && a.MaxX <= b.MaxX + PlanToleranceMm && a.MaxY <= b.MaxY + PlanToleranceMm;
        var outermost = Enumerable.Range(0, loops.Length).Where(i => !Enumerable.Range(0, loops.Length).Any(j => j != i && Inside(boxes[i], boxes[j]))).ToArray();
        outlines = outermost.Length;
        return outermost.Length == 1 ? loops[outermost[0]] : null;
    }

    // The points of a circular or elliptical arc furthest along +x, -x, +y and -y (P9-25, P9-28: a tessellation can miss
    // the apex, and an ellipse's apex need not be at its parameter midpoint): each such point of its whole circle or
    // ellipse that lies on the arc's side of its chord, that side shown by the point along it furthest from the chord.
    // On the ellipse centre + a cos t u + b sin t v (u the axis, v across it) x is furthest at t = atan2(b vx, a ux) and
    // t + pi, y at t = atan2(b vy, a uy) and t + pi. None without a centre and radius, or with no point along it off the
    // chord; all four for a closed arc: one whose chord is within 1 mm and a point along it more than 1 mm from its start
    // (P9-31: a sub-millimetre arc of a large circle or ellipse has neither far point nor extremes, so its loop is not
    // boxed as the whole curve; the 1 mm tolerance covers its own extent).
    static IEnumerable<PlanPoint> Extremes(SlabEdgeSketchCurve curve)
    {
        if (curve.Straight || curve.Centre is not { } centre || curve.Radius is not { } a || !(a > 0)) return Array.Empty<PlanPoint>();
        var b = curve.RadiusAcross ?? a;
        var direction = curve.Axis ?? new PlanPoint(1, 0);
        var length = Math.Sqrt(direction.X * direction.X + direction.Y * direction.Y);
        if (!(b > 0) || !(length > 1e-9)) return Array.Empty<PlanPoint>();
        var (ux, uy) = (direction.X / length, direction.Y / length);
        var (vx, vy) = (-uy, ux);
        PlanPoint At(double t) => new(centre.X + a * Math.Cos(t) * ux + b * Math.Sin(t) * vx, centre.Y + a * Math.Cos(t) * uy + b * Math.Sin(t) * vy);
        var tx = Math.Atan2(b * vx, a * ux);
        var ty = Math.Atan2(b * vy, a * uy);
        var axis = new[] { At(tx), At(tx + Math.PI), At(ty), At(ty + Math.PI) };
        var chord = Math.Sqrt((curve.End.X - curve.Start.X) * (curve.End.X - curve.Start.X) + (curve.End.Y - curve.Start.Y) * (curve.End.Y - curve.Start.Y));
        var through = curve.Through ?? Array.Empty<PlanPoint>();
        if (chord <= PlanToleranceMm) return through.Any(point => !Near(point, curve.Start)) ? axis : Array.Empty<PlanPoint>();
        // Signed distance from the chord's line, positive on its left.
        double Side(PlanPoint p) => ((curve.End.X - curve.Start.X) * (p.Y - curve.Start.Y) - (curve.End.Y - curve.Start.Y) * (p.X - curve.Start.X)) / chord;
        var along = through.Select(Side).OrderByDescending(distance => Math.Abs(distance)).FirstOrDefault();
        if (Math.Abs(along) <= PlanToleranceMm) return Array.Empty<PlanPoint>();
        return axis.Where(point => Side(point) * along > 0 && Math.Abs(Side(point)) > 1e-9).ToArray();
    }

    // Two top faces can share a plan segment only on a stepped floor: the upper one is the edge a slab edge would follow.
    static SlabEdgeTopEdge Highest(IReadOnlyList<SlabEdgeTopEdge> edges) => edges.OrderByDescending(edge => edge.Start.Z + edge.End.Z).ThenBy(edge => edge.Key).First();

    static string List(SlabEdgeFloorFacts floor) => floor.TopEdges.Count == 0 ? "none"
        : string.Join(", ", floor.TopEdges.Take(8).Select(edge => F(Plan(edge.Start)) + " to " + F(Plan(edge.End)))) + (floor.TopEdges.Count > 8 ? " ..." : "");

    // Two request items that name the same top edge of the same floor (an index and a line, for example).
    public static void CheckDistinct(IReadOnlyList<ResolvedSlabEdge> edges)
    {
        for (var j = 1; j < edges.Count; j++)
            for (var i = 0; i < j; i++)
                if (string.Equals(edges[i].FloorUid, edges[j].FloorUid, StringComparison.OrdinalIgnoreCase) && edges[i].Edge.Key == edges[j].Edge.Key)
                    throw new RevitCommandException(RevitCommandCodes.ArgsInvalid, "args.edges[" + j.ToString(CultureInfo.InvariantCulture) + "]", "the same top edge as args.edges[" + i.ToString(CultureInfo.InvariantCulture) + "]; name each edge once");
    }

    // The host floors of a slab edge: every floor (of the whole document) whose dependents include it, in the order given.
    public static IReadOnlyList<string> Hosts(IEnumerable<SlabEdgeFloorDependents> floors, string slabEdgeUid) =>
        floors.Where(floor => floor.SlabEdgeUids.Contains(slabEdgeUid, StringComparer.OrdinalIgnoreCase)).Select(floor => floor.FloorUid).ToArray();

    // The floors the request names, each once, in request order (UniqueId as Revit spells it).
    public static IReadOnlyList<string> Floors(IReadOnlyList<ResolvedSlabEdge> edges) =>
        edges.Select(edge => edge.FloorUid).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
}

// Each check returns null when the readback matches, else a plain-English mismatch; the executor then rolls the whole
// transaction group back and answers transaction_failed with that text.
public static class CommandReadbackSlabEdge
{
    // Offsets are set through UnitUtils and read back the same way.
    public const double OffsetToleranceMm = 0.01;
    // The sweep's box must hold every edge it runs along, in plan, grown by this and by the horizontal offset.
    public const double BoxToleranceMm = 1.0;

    static string F(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    public static string? SlabEdge(SlabEdgeCreateArgs args, string typeUid, IReadOnlyList<ResolvedSlabEdge> edges, ObservedSlabEdge observed)
    {
        if (!string.Equals(observed.TypeUid, typeUid, StringComparison.OrdinalIgnoreCase)) return "the slab edge type is " + (observed.TypeUid ?? "unreadable") + ", expected " + typeUid;
        var floors = CommandRulesSlabEdge.Floors(edges);
        var missing = floors.Where(floor => !observed.HostFloorUids.Contains(floor, StringComparer.OrdinalIgnoreCase)).ToArray();
        var extra = observed.HostFloorUids.Where(floor => !floors.Contains(floor, StringComparer.OrdinalIgnoreCase)).ToArray();
        if (missing.Length > 0) return "the slab edge is not hosted by floor " + string.Join(", ", missing);
        if (extra.Length > 0) return "the slab edge is also hosted by floor " + string.Join(", ", extra) + ", which was not asked for";
        if (Offset("vertical", args.VerticalOffset, observed.VerticalOffsetMm) is { } vertical) return vertical;
        if (Offset("horizontal", args.HorizontalOffset, observed.HorizontalOffsetMm) is { } horizontal) return horizontal;
        if (observed.BoxMin is not { } min || observed.BoxMax is not { } max) return "the slab edge has no bounding box: it has no geometry";
        var grow = BoxToleranceMm + Math.Abs(observed.HorizontalOffsetMm ?? 0);
        foreach (var edge in edges)
            foreach (var point in new[] { edge.Edge.Start, edge.Edge.End })
                if (point.X < Math.Min(min.X, max.X) - grow || point.X > Math.Max(min.X, max.X) + grow || point.Y < Math.Min(min.Y, max.Y) - grow || point.Y > Math.Max(min.Y, max.Y) + grow)
                    return "the slab edge does not reach (" + F(point.X) + ", " + F(point.Y) + ") of the floor edge it was asked along; its box spans (" + F(min.X) + ", " + F(min.Y) + ") to (" + F(max.X) + ", " + F(max.Y) + ") in plan";
        return null;
    }

    static string? Offset(string which, Length? requested, double? observed)
    {
        if (requested is not { } wanted) return null;
        if (observed is not { } read) return "the " + which + " profile offset cannot be read";
        return Math.Abs(read - wanted.Millimetres) <= OffsetToleranceMm ? null : "the " + which + " profile offset is " + F(read) + " mm, expected " + F(wanted.Millimetres);
    }

    // ---- Readback JSON (snake_case, millimetres): what was read from Revit; the edges as read from the floors before
    // the write, in request order, with the sketch edge each lies over (index) or why none is given (index_note). ----
    static void Point(Utf8JsonWriter writer, string name, Vec3? point)
    {
        if (point is null) { writer.WriteNull(name); return; }
        writer.WriteStartArray(name);
        writer.WriteNumberValue(LengthUnits.NormalizeMillimetres(point.X));
        writer.WriteNumberValue(LengthUnits.NormalizeMillimetres(point.Y));
        writer.WriteNumberValue(LengthUnits.NormalizeMillimetres(point.Z));
        writer.WriteEndArray();
    }

    static void Number(Utf8JsonWriter writer, string name, double? value)
    {
        if (value is { } number) writer.WriteNumber(name, LengthUnits.NormalizeMillimetres(number));
        else writer.WriteNull(name);
    }

    public static string SlabEdgeJson(IReadOnlyList<ResolvedSlabEdge> edges, ObservedSlabEdge observed)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartObject("slab_edge");
            writer.WriteString("unique_id", observed.UniqueId);
            if (observed.TypeUid is { } type) writer.WriteString("type_unique_id", type);
            else writer.WriteNull("type_unique_id");
            writer.WriteStartArray("host_floor_unique_ids");
            foreach (var floor in observed.HostFloorUids) writer.WriteStringValue(floor);
            writer.WriteEndArray();
            Number(writer, "vertical_offset_mm", observed.VerticalOffsetMm);
            Number(writer, "horizontal_offset_mm", observed.HorizontalOffsetMm);
            writer.WriteStartArray("edges");
            foreach (var edge in edges)
            {
                writer.WriteStartObject();
                writer.WriteString("floor_unique_id", edge.FloorUid);
                if (edge.SketchIndex is { } index) writer.WriteNumber("index", index);
                else writer.WriteNull("index");
                if (edge.NoIndex is { } why) writer.WriteString("index_note", why);
                else writer.WriteNull("index_note");
                Point(writer, "start", edge.Edge.Start);
                Point(writer, "end", edge.Edge.End);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            Point(writer, "box_min", observed.BoxMin);
            Point(writer, "box_max", observed.BoxMax);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }
}
