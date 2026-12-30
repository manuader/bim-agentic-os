using System.Globalization;
namespace Bim.Cad;

// P6-114: the HATCH entity's groups, read in order (the DXF reference order of AcDbHatch): before the boundary path
// count 91, the elevation point 10/20/30 (only its z is used), the extrusion 210/220/230 (read by OcsFrame), the pattern
// name 2, the solid fill flag 70 and the associativity 71; then one boundary path per group 92 (path type flags):
// - polyline path (92 bit 2): 72 has-bulge, 73 is-closed (default closed), 93 vertex count, then per vertex 10/20 and
//   an optional 42 bulge. A closed path gets a closing segment from the last vertex to the first; an open one (73 = 0)
//   does not, so it is a closed loop only when its last vertex returns to its first.
// - edge path: 93 edge count, then per edge 72 the edge type: 1 line 10/20 11/21; 2 circular arc 10/20 centre, 40
//   radius, 50/51 angles in degrees, 73 counter-clockwise (default 1); 3 elliptic arc 10/20 centre, 11/21 major axis
//   end point relative to it, 40 axis ratio, 50/51 angles, 73 counter-clockwise; 4 spline 94 degree, 73 rational, 74
//   periodic, 95 knot count, 96 control point count, the 40 knots, the 10/20 (and 42 weight) control points, and the
//   optional fit data 97 count with its 11/21 points and the 12/22, 13/23 tangents. A clockwise arc keeps the angles of
//   its file (ezdxf: the counter-clockwise arc from 360 - end to 360 - start, traced backwards).
// - after either: 97 the source boundary object count and its 330 handles.
// After the paths: 75 style, 76 pattern type and 98 seed point count are read as integers; every other group (pattern
// angle 52, scale 41, double 77, line count 78 and the pattern definition lines 53/43/44/45/46/79/49, pixel size 47,
// the seed points 10/20, gradient 450-470/421/463, XDATA) is read past without being interpreted, so it can never move
// the reader off the boundary data, which precedes it.
// A spline edge is read past and its loop is not used (hatch-edge-spline). A group that is not a finite number (any
// group interpreted above, and the entity's 67/60) skips the whole hatch (hatch-non-finite, see DxfReader.Next). Each
// of these skips one path, with a warning, the next path and the next entity being read: hatch-truncated (the groups
// of a path end, or a declared count is short or long: a group of a path follows where the next path, 92, or the tail
// was due), hatch-edge-invalid (an edge type other than 1-4); after them the reader resumes at the next group 92 or at
// the first group that cannot belong to a path. hatch-path-count-mismatch: 91 differs from the paths found (all are
// read); a hatch without 91 is hatch-truncated and has no loops. A path that is read becomes a loop unless it is
// hatch-loop-open (an edge's end farther than DxfGeometry.HatchClosure of the loop's extent from the next edge's start,
// or the last edge's end from the first edge's start) or hatch-loop-degenerate (no edge of non-zero length, an arc
// radius that is not positive, an elliptic arc with a zero major axis or a ratio outside (0, 1], a bulge above
// DxfGeometry.MaxBulge, or an area within 1e-12 of the loop's extent squared). Every step consumes at least one group,
// so a declared count never makes the reader loop.
internal static class DxfHatchReader
{
    // Groups that belong to a boundary path; a path ends at its 92 or at the first group outside this set.
    private static readonly HashSet<int> PathCodes = new() { 10, 20, 11, 21, 12, 22, 13, 23, 40, 42, 50, 51, 72, 73, 74, 93, 94, 95, 96, 97, 330 };

    public static DxfHatch Read(DxfRecord r, DxfProvenance p, OcsFrame frame, Action<string, int, string> warn)
    {
        var c = new Cursor(r.Groups);
        string pattern = "";
        bool solid = false, associative = false;
        double elevation = 0;
        int? declared = null;
        while (!c.End)
        {
            var group = c.Current;
            c.K++;
            if (group.Code == 91) { declared = DxfValues.Int(group); break; }
            switch (group.Code)
            {
                case 2: pattern = group.Value.Trim(); break;
                case 70: solid = DxfValues.Int(group) == 1; break;
                case 71: associative = DxfValues.Int(group) != 0; break;
                case 10: case 20: DxfValues.Number(group); break;
                case 30: elevation = DxfValues.Number(group); break;
                default: break;
            }
        }
        var ex = r.First(210) is { } gx ? DxfValues.Number(gx) : 0;
        var ey = r.First(220) is { } gy ? DxfValues.Number(gy) : 0;
        var ez = r.First(230) is { } gz ? DxfValues.Number(gz) : 1;
        var loops = new List<DxfHatchLoop>();
        int style = 0, patternType = 0, seeds = 0;
        if (declared is null) warn("hatch-truncated", r.Line, "HATCH has no boundary path count (91); it has no loops");
        else
        {
            var map = Map(frame, elevation);
            var found = 0;
            while (c.At(92))
            {
                found++;
                var start = c.K;
                var line = c.Current.Line;
                var path = ReadPath(c, out var code, out var problem);
                if (path is null)
                {
                    warn(code!, line, "HATCH boundary path " + I(found) + " " + problem + "; path skipped");
                    c.K = start + 1;
                    while (!c.End && c.Current.Code != 92 && PathCodes.Contains(c.Current.Code)) c.K++;
                    continue;
                }
                if (path.Spline)
                {
                    warn("hatch-edge-spline", line, "HATCH boundary path " + I(found) + " has a spline edge (72 = 4), which is read past and not used; loop skipped");
                    continue;
                }
                if (Check(path, out code, out problem) is not { } edges)
                {
                    warn(code!, line, "HATCH boundary path " + I(found) + " " + problem + "; loop skipped");
                    continue;
                }
                var placed = map is { } m ? edges.Select(e => MapEdge(e, m, out _)).ToArray() : edges.ToArray();
                loops.Add(new DxfHatchLoop(path.Flags, placed) { SourceBoundaryCount = path.Sources });
            }
            if (found != declared)
                warn("hatch-path-count-mismatch", r.Line, "HATCH declares " + I(declared.Value) + " boundary paths (91) but has " + I(found));
            for (; !c.End; c.K++)
            {
                var group = c.Current;
                if (group.Code == 75) style = DxfValues.Int(group);
                else if (group.Code == 76) patternType = DxfValues.Int(group);
                else if (group.Code == 98) seeds = DxfValues.Int(group);
            }
        }
        return new DxfHatch(p, pattern, solid, associative, loops.ToArray())
        {
            Style = style,
            PatternType = patternType,
            SeedPointCount = seeds,
            Elevation = frame.ToWorld(0, 0, elevation).Z,
            ExtrusionX = ex,
            ExtrusionY = ey,
            ExtrusionZ = ez,
        };
    }

    // OCS to world XY for a World/Mirrored frame: null for exact +Z, x mirrored for exact -Z, else through the axes at the
    // hatch's elevation.
    private static Affine? Map(OcsFrame frame, double elevation)
    {
        if (frame.Exact) return frame.Kind == OcsKind.Mirrored ? new Affine(-1, 0, 0, 1, 0, 0) : null;
        return new Affine(frame.AxisX.X, frame.AxisX.Y, frame.AxisY.X, frame.AxisY.Y, elevation * frame.Normal.X, elevation * frame.Normal.Y);
    }

    private sealed record RawPath(int Flags, List<DxfHatchEdge> Edges, bool Spline, int Sources, string? Invalid);

    // One boundary path at its group 92; null, with the warning code and reason, when its groups are short or out of
    // place or an edge type is unknown.
    private static RawPath? ReadPath(Cursor c, out string? code, out string problem)
    {
        code = null;
        problem = "";
        var flags = c.Int(92)!.Value;
        var edges = new List<DxfHatchEdge>();
        var spline = false;
        string? invalid = null;
        if ((flags & 2) != 0)
        {
            c.Int(72);
            var closed = (c.Int(73) ?? 1) != 0;
            if (c.Int(93) is not { } count) return Short(out code, out problem, "is a polyline path without its vertex count (93)");
            var vertices = new List<DxfVertex>();
            for (var i = 0; i < count; i++)
            {
                if (c.Number(10) is not { } x || c.Number(20) is not { } y)
                    return Short(out code, out problem, "declares " + I(count) + " vertices (93) but has " + I(i) + " complete 10/20 points");
                vertices.Add(new DxfVertex(new Point2(x, y), c.Number(42) ?? 0));
            }
            var segments = closed ? vertices.Count : vertices.Count - 1;
            for (var i = 0; i < segments; i++)
            {
                var from = vertices[i];
                var to = vertices[(i + 1) % vertices.Count].Point;
                if (Math.Abs(from.Bulge) > DxfGeometry.MaxBulge) invalid ??= "has a bulge above " + DxfGeometry.MaxBulge.ToString(CultureInfo.InvariantCulture) + " in size";
                edges.Add(from.Bulge == 0
                    ? new DxfHatchEdge(DxfHatchEdgeKind.Line, 0, from.Point, to)
                    : new DxfHatchEdge(DxfHatchEdgeKind.Bulge, 0, from.Point, to) { Bulge = from.Bulge });
            }
        }
        else
        {
            if (c.Int(93) is not { } count) return Short(out code, out problem, "is an edge path without its edge count (93)");
            for (var i = 0; i < count; i++)
            {
                if (c.Int(72) is not { } type) return Short(out code, out problem, "declares " + I(count) + " edges (93) but has " + I(i));
                switch (type)
                {
                    case 1:
                        {
                            if (c.Number(10) is not { } x1 || c.Number(20) is not { } y1 || c.Number(11) is not { } x2 || c.Number(21) is not { } y2)
                                return Short(out code, out problem, "has a line edge without both end points (10/20, 11/21)");
                            edges.Add(new DxfHatchEdge(DxfHatchEdgeKind.Line, 1, new Point2(x1, y1), new Point2(x2, y2)));
                            break;
                        }
                    case 2:
                        {
                            if (c.Number(10) is not { } cx || c.Number(20) is not { } cy || c.Number(40) is not { } radius || c.Number(50) is not { } a0 || c.Number(51) is not { } a1)
                                return Short(out code, out problem, "has a circular arc edge without its centre, radius and angles (10/20, 40, 50/51)");
                            var ccw = (c.Int(73) ?? 1) != 0;
                            if (!(radius > 0)) { invalid ??= "has a circular arc edge whose radius is not positive"; break; }
                            edges.Add(Arc(2, new Point2(cx, cy), new Point2(radius, 0), new Point2(0, ccw ? radius : -radius), a0 * Math.PI / 180, a1 * Math.PI / 180));
                            break;
                        }
                    case 3:
                        {
                            if (c.Number(10) is not { } cx || c.Number(20) is not { } cy || c.Number(11) is not { } ux || c.Number(21) is not { } uy
                                || c.Number(40) is not { } ratio || c.Number(50) is not { } a0 || c.Number(51) is not { } a1)
                                return Short(out code, out problem, "has an elliptic arc edge without its centre, major axis, ratio and angles (10/20, 11/21, 40, 50/51)");
                            var ccw = (c.Int(73) ?? 1) != 0;
                            if (!(ratio > 0 && ratio <= 1) || (ux == 0 && uy == 0)) { invalid ??= "has an elliptic arc edge with a zero major axis or an axis ratio outside (0, 1]"; break; }
                            var minor = new Point2(-uy * ratio, ux * ratio);
                            edges.Add(Arc(3, new Point2(cx, cy), new Point2(ux, uy), ccw ? minor : minor * -1, Parameter(a0, ratio), Parameter(a1, ratio)));
                            break;
                        }
                    case 4:
                        spline = true;
                        if (!SkipSpline(c)) return Short(out code, out problem, "has a spline edge whose knots, control points or fit points are short");
                        break;
                    default:
                        code = "hatch-edge-invalid";
                        problem = "has edge type (72) " + I(type) + ", not 1 line, 2 circular arc, 3 elliptic arc or 4 spline";
                        return null;
                }
            }
        }
        var sources = 0;
        if (c.Int(97) is { } boundaries)
        {
            sources = boundaries;
            while (c.At(330)) c.K++;
        }
        if (!c.End && !c.At(92) && PathCodes.Contains(c.Current.Code))
            return Short(out code, out problem, "has group " + I(c.Current.Code) + " after its declared vertices or edges and source boundaries");
        return new RawPath(flags, edges, spline, sources, invalid);
    }

    private static RawPath? Short(out string? code, out string problem, string message)
    {
        code = "hatch-truncated";
        problem = message;
        return null;
    }

    // A spline edge read past: 94, 73, 74, 95 knot count, 96 control point count, the knots, the control points (with
    // weights), then the fit data (97 + 11/21) and the tangents 12/22, 13/23 when present. A 97 belongs to the fit data
    // when fit points, tangents or another 97 follow, or when it is 0 and no 330 follows; otherwise it is the path's
    // source boundary count.
    private static bool SkipSpline(Cursor c)
    {
        c.Int(94);
        c.Int(73);
        c.Int(74);
        if (c.Int(95) is not { } knots || c.Int(96) is not { } control) return false;
        for (var k = 0; k < knots; k++) if (c.Number(40) is null) return false;
        for (var k = 0; k < control; k++)
        {
            if (c.Number(10) is null || c.Number(20) is null) return false;
            c.Number(42);
        }
        if (c.At(97))
        {
            var count = DxfValues.Int(c.Current);
            var next = c.Peek(1);
            if (next is 11 or 12 or 13 or 97 || (count == 0 && next != 330))
            {
                c.K++;
                for (var k = 0; k < count; k++) if (c.Number(11) is null || c.Number(21) is null) return false;
            }
        }
        if (c.Number(12) is not null && c.Number(22) is null) return false;
        if (c.Number(13) is not null && c.Number(23) is null) return false;
        return true;
    }

    // An arc edge from t0 counter-clockwise (in parameter) to t1; equal parameters (or a whole turn) are the full curve.
    private static DxfHatchEdge Arc(int source, Point2 center, Point2 u, Point2 v, double t0, double t1)
    {
        var t2 = t0 + DxfGeometry.RadianSpan(t0, t1);
        return new DxfHatchEdge(DxfHatchEdgeKind.Arc, source, center + u * Math.Cos(t0) + v * Math.Sin(t0), center + u * Math.Cos(t2) + v * Math.Sin(t2))
        {
            Center = center,
            AxisU = u,
            AxisV = v,
            StartParameter = t0,
            EndParameter = t2,
        };
    }

    // The ellipse parameter of an angle (degrees) measured in the ellipse's own frame (ezdxf angle_to_param).
    private static double Parameter(double degrees, double ratio)
    {
        var radians = degrees * Math.PI / 180;
        return Math.Atan2(Math.Sin(radians) / ratio, Math.Cos(radians));
    }

    // The loop's edges (zero-length straight ones dropped) when it is closed and has an area; else null with the reason.
    private static List<DxfHatchEdge>? Check(RawPath path, out string? code, out string problem)
    {
        code = "hatch-loop-degenerate";
        problem = "";
        if (path.Invalid is { } reason) { problem = reason; return null; }
        var edges = path.Edges.Where(e => e.Kind == DxfHatchEdgeKind.Arc || e.Start != e.End).ToList();
        if (edges.Count == 0) { problem = "has no edge of non-zero length"; return null; }
        var extent = DxfHatchGeometry.Extent(edges);
        if (!(extent > 0)) { problem = "has no extent"; return null; }
        for (var k = 0; k < edges.Count; k++)
        {
            var next = edges[(k + 1) % edges.Count];
            var gap = DxfGeometry.ChordLength(next.Start - edges[k].End);
            if (!(gap <= DxfGeometry.HatchClosure * extent))
            {
                code = "hatch-loop-open";
                problem = k + 1 < edges.Count
                    ? "is open: edge " + I(k) + " ends " + gap.ToString("R", CultureInfo.InvariantCulture) + " away from where edge " + I(k + 1) + " starts"
                    : "is open: its last edge ends " + gap.ToString("R", CultureInfo.InvariantCulture) + " away from where its first edge starts";
                return null;
            }
        }
        var area = Math.Abs(DxfHatchGeometry.Area(edges));
        if (area == 0 || (double.IsFinite(area) && area / extent / extent <= 1e-12)) { problem = "encloses no area"; return null; }
        code = null;
        return edges;
    }

    // An edge through an affine map (exact: points and axes map, a bulge is negated by a mirror). A bulge under a map that
    // is not a similarity becomes an arc edge from its centre; one without a finite centre becomes a straight edge
    // (straight = true; the caller reports it).
    internal static DxfHatchEdge MapEdge(DxfHatchEdge e, Affine m, out bool straight)
    {
        straight = false;
        switch (e.Kind)
        {
            case DxfHatchEdgeKind.Bulge:
                {
                    if (m.IsConformal) return e with { Start = m.Apply(e.Start), End = m.Apply(e.End), Bulge = m.IsMirrored ? -e.Bulge : e.Bulge };
                    var segment = DxfGeometry.Segment(0, e.Start, e.End, e.Bulge);
                    if (segment.Center is not { } center)
                    {
                        straight = true;
                        return new DxfHatchEdge(DxfHatchEdgeKind.Line, e.SourceType, m.Apply(e.Start), m.Apply(e.End));
                    }
                    var u = e.Start - center;
                    var v = e.Bulge > 0 ? new Point2(-u.Y, u.X) : new Point2(u.Y, -u.X);
                    return new DxfHatchEdge(DxfHatchEdgeKind.Arc, e.SourceType, m.Apply(e.Start), m.Apply(e.End))
                    {
                        Center = m.Apply(center),
                        AxisU = m.ApplyVector(u),
                        AxisV = m.ApplyVector(v),
                        StartParameter = 0,
                        EndParameter = Math.Abs(4 * Math.Atan(e.Bulge)),
                    };
                }
            case DxfHatchEdgeKind.Arc:
                return e with { Start = m.Apply(e.Start), End = m.Apply(e.End), Center = m.Apply(e.Center), AxisU = m.ApplyVector(e.AxisU), AxisV = m.ApplyVector(e.AxisV) };
            default:
                return e with { Start = m.Apply(e.Start), End = m.Apply(e.End) };
        }
    }

    private static string I(int value) => value.ToString(CultureInfo.InvariantCulture);

    private sealed class Cursor(List<DxfPair> groups)
    {
        public int K;
        public bool End => K >= groups.Count;
        public DxfPair Current => groups[K];
        public bool At(int code) => K < groups.Count && groups[K].Code == code;
        public int? Peek(int offset) => K + offset < groups.Count ? groups[K + offset].Code : null;

        public double? Number(int code)
        {
            if (!At(code)) return null;
            return DxfValues.Number(groups[K++]);
        }

        public int? Int(int code)
        {
            if (!At(code)) return null;
            return DxfValues.Int(groups[K++]);
        }
    }
}

// P6-114: geometry of hatch loops (see DxfHatchLoop and DxfHatchEdge).
internal static class DxfHatchGeometry
{
    // Twice the signed area by Green's theorem, relative to the first edge's start o: a straight or bulged edge adds the
    // cross product of its ends (and twice its segment area); an arc c + u cos t + v sin t over [t0, t1] adds
    // (c x u)(cos t1 - cos t0) + (c x v)(sin t1 - sin t0) + (u x v)(t1 - t0), with c taken relative to o.
    public static double Area(IReadOnlyList<DxfHatchEdge> edges)
    {
        if (edges.Count == 0) return 0;
        var o = edges[0].Start;
        double sum = 0;
        foreach (var e in edges)
        {
            var a = e.Start - o;
            var b = e.End - o;
            switch (e.Kind)
            {
                case DxfHatchEdgeKind.Line:
                    sum += Cross(a, b);
                    break;
                case DxfHatchEdgeKind.Bulge:
                    sum += Cross(a, b) + 2 * DxfGeometry.SegmentArea(e.Start, e.End, e.Bulge);
                    break;
                default:
                    {
                        var c = e.Center - o;
                        double t0 = e.StartParameter, t1 = e.EndParameter;
                        sum += Cross(c, e.AxisU) * (Math.Cos(t1) - Math.Cos(t0)) + Cross(c, e.AxisV) * (Math.Sin(t1) - Math.Sin(t0)) + Cross(e.AxisU, e.AxisV) * (t1 - t0);
                        break;
                    }
            }
        }
        return sum / 2;
    }

    private static double Cross(Point2 a, Point2 b) => a.X * b.Y - a.Y * b.X;

    // Points per quarter turn of an arc or bulge in Flatten.
    private const int QuarterSteps = 16;

    public static IReadOnlyList<Point2> Flatten(IReadOnlyList<DxfHatchEdge> edges)
    {
        var points = new List<Point2>();
        foreach (var e in edges)
        {
            points.Add(e.Start);
            if (e.Kind == DxfHatchEdgeKind.Bulge)
            {
                var steps = Steps(Math.Abs(4 * Math.Atan(e.Bulge)));
                for (var k = 1; k < steps; k++) points.Add(DxfGeometry.ArcPoint(e.Start, e.End, e.Bulge, (double)k / steps));
            }
            else if (e.Kind == DxfHatchEdgeKind.Arc)
            {
                var span = e.EndParameter - e.StartParameter;
                var steps = Steps(span);
                for (var k = 1; k < steps; k++) points.Add(e.PointAt(e.StartParameter + span * k / steps));
            }
        }
        return points;
    }

    private static int Steps(double radians) => Math.Max(2, (int)Math.Ceiling(QuarterSteps * radians / (Math.PI / 2)));

    // The largest side of the bounding box of the edges' ends and, for curved edges, their midpoints.
    public static double Extent(IReadOnlyList<DxfHatchEdge> edges)
    {
        var points = new List<Point2>(edges.Count * 3);
        foreach (var e in edges)
        {
            points.Add(e.Start);
            points.Add(e.End);
            if (e.Kind == DxfHatchEdgeKind.Arc) points.Add(e.PointAt((e.StartParameter + e.EndParameter) / 2));
            else if (e.Kind == DxfHatchEdgeKind.Bulge) points.Add(DxfGeometry.ArcPoint(e.Start, e.End, e.Bulge, 0.5));
        }
        return DxfGeometry.Extent(points);
    }

    // Whether every point and axis of the hatch is a finite number.
    public static bool Finite(DxfHatch hatch)
    {
        static bool F(Point2 p) => double.IsFinite(p.X) && double.IsFinite(p.Y);
        return hatch.Loops.All(l => l.Edges.All(e => F(e.Start) && F(e.End) && F(e.Center) && F(e.AxisU) && F(e.AxisV) && double.IsFinite(e.Bulge)));
    }
}
