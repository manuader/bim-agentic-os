namespace Bim.Cad;

public static class DxfGeometry
{
    // Largest accepted |bulge|: 1e6 is already a full circle to within 1e-12 of a turn; larger values are rejected.
    public const double MaxBulge = 1e6;

    // Polyline segments in order (closing segment last for a closed polyline). A bulged segment becomes an arc whose
    // StartAngleDegrees..EndAngleDegrees is the counter-clockwise span: from the start vertex for a positive bulge,
    // from the end vertex for a negative (clockwise) bulge. A zero-length chord is always straight.
    public static IReadOnlyList<DxfPolylineSegment> Segments(DxfPolyline polyline)
    {
        ArgumentNullException.ThrowIfNull(polyline);
        var vertices = polyline.Vertices;
        var count = polyline.Closed ? vertices.Count : vertices.Count - 1;
        var segments = new List<DxfPolylineSegment>(Math.Max(count, 0));
        for (var i = 0; i < count; i++)
        {
            var start = vertices[i];
            var end = vertices[(i + 1) % vertices.Count].Point;
            segments.Add(Segment(i, start.Point, end, start.Bulge));
        }
        return segments;
    }

    internal static DxfPolylineSegment Segment(int index, Point2 start, Point2 end, double bulge)
    {
        var chord = end - start;
        // P6-102: a chord whose squared length overflows (or underflows to zero) has its length taken without squares, so
        // its arc is not dropped: (0,0) -> (1e154,1e154) is sqrt 2 1e154 long. A centre or radius that is still not finite
        // leaves the segment without an arc (Center null; cad-brief reports such an outline region-area-non-finite).
        // P6-103: so is one whose squared length underflows gradually (a subnormal sum of squares, below 1e-150 for the
        // length), whose plain length is off by several per cent: (3e-162, 3e-162) is sqrt 2 3e-162 long.
        var length = ChordLength(chord);
        if (bulge == 0 || !(length > 0) || !double.IsFinite(bulge)) return new DxfPolylineSegment(index, start, end, bulge, null, 0, 0, 0);
        var mid = (start + end) * 0.5;
        var normal = new Point2(-chord.Y / length, chord.X / length);
        var offset = length / 2 * ((1 - bulge * bulge) / (2 * bulge));
        var center = mid + normal * offset;
        var radius = length * (1 + bulge * bulge) / (4 * Math.Abs(bulge));
        if (!double.IsFinite(center.X) || !double.IsFinite(center.Y) || !double.IsFinite(radius)) return new DxfPolylineSegment(index, start, end, bulge, null, 0, 0, 0);
        var a0 = Degrees(start - center);
        var a1 = Degrees(end - center);
        return bulge > 0
            ? new DxfPolylineSegment(index, start, end, bulge, center, radius, a0, a1)
            : new DxfPolylineSegment(index, start, end, bulge, center, radius, a1, a0);
    }

    // P6-103: below this length a chord's sum of squares may be subnormal (it is below 2.2e-308 under about 1.5e-154), so
    // its length is taken without squares.
    internal const double SmallChord = 1e-150;

    // P6-103: the point at fraction t (0 to 1) of the arc of a bulged segment start -> end, taken from its chord without
    // a centre or radius: with the signed sweep theta = 4 atan bulge, the chord from the start to that point is the
    // segment's chord turned by -theta (1 - t) / 2 and scaled by sin(theta t / 2) / sin(theta / 2) (inscribed angles).
    // A nearly straight arc (radius 2.5e99 for a unit chord with bulge 1e-100) keeps its points within rounding of the
    // chord, where centre + radius (cos, sin) loses them to cancellation. Used for |bulge| at most 1 (half a turn).
    internal static Point2 ArcPoint(Point2 start, Point2 end, double bulge, double t)
    {
        var chord = end - start;
        var sweep = 4 * Math.Atan(bulge);
        var turn = -sweep * (1 - t) / 2;
        var scale = Math.Sin(sweep * t / 2) / Math.Sin(sweep / 2);
        double cos = Math.Cos(turn), sin = Math.Sin(turn);
        return new Point2(start.X + scale * (chord.X * cos - chord.Y * sin), start.Y + scale * (chord.X * sin + chord.Y * cos));
    }

    // P6-104: the signed area between a bulged segment's arc and its chord (positive for a positive bulge), taken from
    // the chord without squaring the radius. With theta = 4 atan |bulge|, R = c (1 + b^2) / (4 |b|) and
    // g = (theta - sin theta) / theta^3, the area R^2 / 2 (theta - sin theta) is c^2 theta (theta / b)^2 g (1 + b^2)^2 / 32:
    // for |bulge| up to 1 every factor but c is of order 1 (theta / b is 4 for a tiny bulge), so a unit chord with bulge
    // 1e-160 (R^2 = 6.25e318 overflows, theta - sin theta is 0) has area b / 3, not NaN. g is summed from its series
    // (sum of (-1)^k theta^2k / (2k + 3)!) below theta 1, where theta - sin theta cancels, and taken directly above.
    // (c times factor) times c is multiplied in that order, so the area overflows only when it is too large itself.
    internal static double SegmentArea(Point2 start, Point2 end, double bulge)
    {
        if (bulge == 0 || !double.IsFinite(bulge)) return 0;
        var length = ChordLength(end - start);
        var theta = Math.Abs(4 * Math.Atan(bulge));
        double g;
        if (theta < 1)
        {
            var t2 = theta * theta;
            g = 1.0 / 6.0 + t2 * (-1.0 / 120.0 + t2 * (1.0 / 5040.0 + t2 * (-1.0 / 362880.0 + t2 * (1.0 / 39916800.0 + t2 * (-1.0 / 6227020800.0
                + t2 * (1.0 / 1307674368000.0 + t2 * (-1.0 / 355687428096000.0 + t2 * (1.0 / 121645100408832000.0 + t2 * (-1.0 / 51090942171709440000.0)))))))));
        }
        else g = (theta - Math.Sin(theta)) / (theta * theta * theta);
        var ratio = theta / Math.Abs(bulge);
        var widen = 1 + bulge * bulge;
        var factor = theta * ratio * ratio * g * (widen * widen) / 32;
        return Math.Sign(bulge) * (length * factor) * length;
    }

    // P6-102/P6-103: the length of a chord, taken without squares when its squared length overflows or underflows.
    internal static double ChordLength(Point2 chord)
    {
        var length = chord.Length;
        return !double.IsFinite(length) || (length < SmallChord && (chord.X != 0 || chord.Y != 0)) ? Hypot(chord) : length;
    }

    // P6-102: the length of v without squaring a component: infinite only when a component is.
    internal static double Hypot(Point2 v)
    {
        var size = Math.Max(Math.Abs(v.X), Math.Abs(v.Y));
        if (size == 0 || !double.IsFinite(size)) return size;
        var x = v.X / size;
        var y = v.Y / size;
        return size * Math.Sqrt(x * x + y * y);
    }

    public static Point2 SegmentMidpoint(DxfPolylineSegment segment)
    {
        ArgumentNullException.ThrowIfNull(segment);
        if (segment.Center is not { } center) return (segment.Start + segment.End) * 0.5;
        var mid = segment.StartAngleDegrees + Span(segment.StartAngleDegrees, segment.EndAngleDegrees) / 2;
        return PointAt(center, segment.Radius, mid);
    }

    // Counter-clockwise span from start to end in (0, 360]; equal angles mean a full turn.
    internal static double Span(double startDegrees, double endDegrees)
    {
        var span = (endDegrees - startDegrees) % 360;
        if (span <= 0) span += 360;
        return span;
    }

    internal static Point2 PointAt(Point2 center, double radius, double degrees)
    {
        var radians = degrees * Math.PI / 180;
        return new Point2(center.X + radius * Math.Cos(radians), center.Y + radius * Math.Sin(radians));
    }

    internal static double Degrees(Point2 v) => DxfValues.NormaliseDegrees(Math.Atan2(v.Y, v.X) * 180 / Math.PI);

    // P6-97: largest distance, in radians, of an ellipse's parameter span from 0 or a full turn for it to be the full ellipse.
    public const double FullEllipseTolerance = 1e-9;

    // Counter-clockwise span from start to end radians in (0, 2 pi]; equal parameters mean a full turn.
    internal static double RadianSpan(double start, double end)
    {
        var span = (end - start) % (2 * Math.PI);
        if (span <= 0) span += 2 * Math.PI;
        return span;
    }

    // Whether the parameters start..end (radians, any values) cover the whole ellipse, within FullEllipseTolerance.
    internal static bool IsFullTurn(double start, double end)
    {
        var span = (end - start) % (2 * Math.PI);
        if (span < 0) span += 2 * Math.PI;
        return span <= FullEllipseTolerance || span >= 2 * Math.PI - FullEllipseTolerance;
    }

    internal static double NormaliseRadians(double radians)
    {
        var value = radians % (2 * Math.PI);
        if (value < 0) value += 2 * Math.PI;
        if (value >= 2 * Math.PI || value == 0) value = 0;
        return value;
    }

    // P6-97: the ellipse center + a cos t + b sin t, t from start to end, with conjugate semi-diameters a and b (any two
    // vectors, as an affine map or a projection leaves the axes of an ellipse), in DxfEllipse form: the principal axes
    // are found at t0 = atan2(2 a.b, |a|^2 - |b|^2) / 2, where |a cos t + b sin t| is largest; the parameters shift by
    // -t0, and when b points clockwise of a (a mirror) the sense is turned, so the span runs from t0 - end to t0 - start.
    // Null when the result is not finite or has no length (an overflow). full keeps the full ellipse (both parameters 0).
    // The axes are found on a and b divided by their largest component, so squares do not overflow before the result does.
    internal static DxfEllipse? Ellipse(DxfProvenance provenance, Point2 center, Point2 a, Point2 b, double start, double end, bool full)
    {
        var size = Math.Max(Math.Max(Math.Abs(a.X), Math.Abs(a.Y)), Math.Max(Math.Abs(b.X), Math.Abs(b.Y)));
        if (!(size > 0) || !double.IsFinite(size) || !double.IsFinite(center.X) || !double.IsFinite(center.Y)) return null;
        a *= 1 / size;
        b *= 1 / size;
        var t0 = 0.5 * Math.Atan2(2 * (a.X * b.X + a.Y * b.Y), (a.X * a.X + a.Y * a.Y) - (b.X * b.X + b.Y * b.Y));
        double cos = Math.Cos(t0), sin = Math.Sin(t0);
        var unitMajor = a * cos + b * sin;
        var minor = b * cos - a * sin;
        var ratio = minor.Length / unitMajor.Length;
        var major = unitMajor * size;
        if (!(ratio > 0) || !double.IsFinite(ratio) || !double.IsFinite(major.X) || !double.IsFinite(major.Y) || !(major.Length > 0)) return null;
        var turned = unitMajor.X * minor.Y - unitMajor.Y * minor.X < 0;
        var (from, to) = turned ? (t0 - end, t0 - start) : (start - t0, end - t0);
        return Normalised(provenance, center, major, Math.Min(ratio, 1), from, to, full);
    }

    // A DxfEllipse with its parameters normalised to [0, 2 pi), both 0 when full.
    internal static DxfEllipse Normalised(DxfProvenance provenance, Point2 center, Point2 major, double ratio, double start, double end, bool full) =>
        full ? new DxfEllipse(provenance, center, major, ratio, 0, 0) : new DxfEllipse(provenance, center, major, ratio, NormaliseRadians(start), NormaliseRadians(end));

    // P6-98: relative distance (of the control points' extent) within which a spline's ends meet, so that it bounds a region.
    public const double SplineClosure = 1e-9;

    // P6-98: the chords a spline is first cut into per non-empty knot span of its domain, and how many times a chord is
    // halved at most (so at most SplineSegments * 2^SplineDepth chords per span).
    public const int SplineSegments = 4;
    public const int SplineDepth = 10;

    // P6-98: whether a spline's control and fit points, its ends and its extent are finite numbers (an overflow is not).
    internal static bool SplineFinite(DxfSpline spline)
    {
        static bool Finite(Point2 p) => double.IsFinite(p.X) && double.IsFinite(p.Y);
        return spline.ControlPoints.All(Finite) && spline.FitPoints.All(Finite) && Finite(spline.Start) && Finite(spline.End) && double.IsFinite(spline.Extent);
    }

    internal static double Extent(IReadOnlyList<Point2> points)
    {
        if (points.Count == 0) return 0;
        double minX = points[0].X, maxX = minX, minY = points[0].Y, maxY = minY;
        foreach (var p in points)
        {
            minX = Math.Min(minX, p.X);
            maxX = Math.Max(maxX, p.X);
            minY = Math.Min(minY, p.Y);
            maxY = Math.Max(maxY, p.Y);
        }
        return Math.Max(maxX - minX, maxY - minY);
    }

    // P6-98: de Boor's algorithm on the homogeneous control points (x w, y w, w); t is clamped to the domain, and the
    // knot span used is the last non-empty one starting at or before t, so the domain end evaluates the last span.
    internal static Point2 SplinePoint(DxfSpline spline, double t)
    {
        var p = spline.Degree;
        var knots = spline.Knots;
        var control = spline.ControlPoints;
        var n = control.Count;
        t = Math.Clamp(t, knots[p], knots[n]);
        var k = p;
        while (k < n - 1 && t >= knots[k + 1]) k++;
        while (k > p && !(knots[k] < knots[k + 1])) k--;
        Span<double> d = stackalloc double[3 * (p + 1)];
        for (var j = 0; j <= p; j++)
        {
            var i = k - p + j;
            var w = spline.IsRational ? spline.Weights[i] : 1;
            d[3 * j] = control[i].X * w;
            d[3 * j + 1] = control[i].Y * w;
            d[3 * j + 2] = w;
        }
        for (var r = 1; r <= p; r++)
        {
            for (var j = p; j >= r; j--)
            {
                var i = k - p + j;
                var den = knots[i + p - r + 1] - knots[i];
                var a = den == 0 ? 0 : (t - knots[i]) / den;
                for (var c = 0; c < 3; c++) d[3 * j + c] = (1 - a) * d[3 * (j - 1) + c] + a * d[3 * j + c];
            }
        }
        return new Point2(d[3 * p] / d[3 * p + 2], d[3 * p + 1] / d[3 * p + 2]);
    }

    // P6-98, P6-99: the flattening of a spline: its start point, then for every non-empty knot span of the domain, in
    // order, SplineSegments chords at equal parameter steps, each halved (depth first) while one of the Bezier control
    // points of the curve over its parameter interval (blossoms of that knot span, projected from homogeneous
    // coordinates) is farther than distance from the chord segment (from its start when its ends coincide). The curve
    // over the interval lies in the convex hull of those points (weights are positive), so every curve point of a kept
    // chord is within distance of that chord segment, for any degree and for rational splines, up to rounding. Null with
    // failure "spline-flattening-limit" when more than maxPoints points would be needed or a chord still fails after
    // SplineDepth halvings, or "spline-non-finite" as soon as a point evaluated is not finite (a curve whose ends are
    // finite can overflow in between). The points are on the curve.
    // P6-100: at an interior knot of multiplicity at least p + 1 the curve may jump: the end of the span before it and
    // the start of the span after it are compared first, for every such knot, and when one pair is farther apart than
    // distance the result is null with failure "spline-discontinuous" (a jump is not a curve to flatten). Pieces that
    // meet within distance are flattened span by span from their own ends; when the start of the next span differs from
    // the end of the previous one, it is added as a point of its own (the short jump becomes a chord). Splines without
    // such knots are flattened exactly as before.
    internal static IReadOnlyList<Point2>? FlattenSpline(DxfSpline spline, double distance, int maxPoints, out string? failure)
    {
        failure = null;
        var knots = spline.Knots;
        var p = spline.Degree;
        var start = spline.PointAt(spline.DomainStart);
        if (!PointFinite(start))
        {
            failure = "spline-non-finite";
            return null;
        }
        // The non-empty knot spans in order; a jump may happen between two of them at least p + 1 knots apart.
        var spans = new List<int>();
        for (var i = p; i < spline.ControlPoints.Count; i++)
            if (knots[i + 1] > knots[i]) spans.Add(i);
        for (var s = 1; s < spans.Count; s++)
        {
            if (spans[s] - spans[s - 1] < p + 1) continue;
            var before = SpanPoint(spline, spans[s - 1], knots[spans[s]]);
            var after = SpanPoint(spline, spans[s], knots[spans[s]]);
            if (!PointFinite(before) || !PointFinite(after))
            {
                failure = "spline-non-finite";
                return null;
            }
            if (!((after - before).Length <= distance))
            {
                failure = "spline-discontinuous";
                return null;
            }
        }
        var points = new List<Point2> { start };
        for (var s = 0; s < spans.Count; s++)
        {
            var i = spans[s];
            double a = knots[i], b = knots[i + 1];
            if (s > 0 && i - spans[s - 1] >= p + 1)
            {
                var first = SpanPoint(spline, i, a);
                if (first != points[^1])
                {
                    if (points.Count >= maxPoints)
                    {
                        failure = "spline-flattening-limit";
                        return null;
                    }
                    points.Add(first);
                }
            }
            // The last chord ends at this span's own end when a jump may follow, else at the curve point there.
            var jumpAfter = s + 1 < spans.Count && spans[s + 1] - i >= p + 1;
            var t0 = a;
            for (var j = 1; j <= SplineSegments; j++)
            {
                var t1 = j == SplineSegments ? b : a + (b - a) * j / SplineSegments;
                var end = j == SplineSegments && jumpAfter ? SpanPoint(spline, i, b) : spline.PointAt(t1);
                failure = Subdivide(spline, i, points, t0, t1, end, distance, 0, maxPoints);
                if (failure is not null) return null;
                t0 = t1;
            }
        }
        return points;
    }

    // P6-100: the point at t of the polynomial piece of knot span k (t may be an end of the span; at a knot where the
    // curve jumps, the span before and the span after give its two sides).
    private static Point2 SpanPoint(DxfSpline spline, int k, double t) => Blossom(spline, k, t, t, 0);

    // See FlattenSpline(spline, distance, maxPoints, out failure); null on either failure.
    internal static IReadOnlyList<Point2>? FlattenSpline(DxfSpline spline, double distance, int maxPoints) => FlattenSpline(spline, distance, maxPoints, out _);

    private static bool PointFinite(Point2 p) => double.IsFinite(p.X) && double.IsFinite(p.Y);

    // The chord [t0, t1] (inside knot span k) from the last point to end; null when added.
    private static string? Subdivide(DxfSpline spline, int k, List<Point2> points, double t0, double t1, Point2 end, double distance, int depth, int maxPoints)
    {
        var start = points[^1];
        if (!PointFinite(end)) return "spline-non-finite";
        var chord = end - start;
        var squared = chord.X * chord.X + chord.Y * chord.Y;
        var flat = true;
        for (var r = 0; r <= spline.Degree; r++)
        {
            var q = Blossom(spline, k, t0, t1, spline.Degree - r);
            if (!PointFinite(q)) return "spline-non-finite";
            var off = q - start;
            var along = squared > 0 ? Math.Clamp((off.X * chord.X + off.Y * chord.Y) / squared, 0, 1) : 0;
            if (!((off - new Point2(chord.X * along, chord.Y * along)).Length <= distance)) flat = false;
        }
        if (!flat)
        {
            if (depth >= SplineDepth) return "spline-flattening-limit";
            var mid = (t0 + t1) / 2;
            return Subdivide(spline, k, points, t0, mid, spline.PointAt(mid), distance, depth + 1, maxPoints) ?? Subdivide(spline, k, points, mid, t1, end, distance, depth + 1, maxPoints);
        }
        if (points.Count >= maxPoints) return "spline-flattening-limit";
        points.Add(end);
        return null;
    }

    // The blossom of knot span k at (u0 repeated low times, u1 the rest): a Bezier control point of the curve over
    // [u0, u1], by de Boor's recurrence on the homogeneous control points with those arguments.
    private static Point2 Blossom(DxfSpline spline, int k, double u0, double u1, int low)
    {
        var p = spline.Degree;
        var knots = spline.Knots;
        var control = spline.ControlPoints;
        Span<double> d = stackalloc double[3 * (p + 1)];
        for (var j = 0; j <= p; j++)
        {
            var i = k - p + j;
            var w = spline.IsRational ? spline.Weights[i] : 1;
            d[3 * j] = control[i].X * w;
            d[3 * j + 1] = control[i].Y * w;
            d[3 * j + 2] = w;
        }
        for (var r = 1; r <= p; r++)
        {
            var u = r <= low ? u0 : u1;
            for (var j = p; j >= r; j--)
            {
                var i = k - p + j;
                var den = knots[i + p - r + 1] - knots[i];
                var a = den == 0 ? 0 : (u - knots[i]) / den;
                for (var c = 0; c < 3; c++) d[3 * j + c] = (1 - a) * d[3 * (j - 1) + c] + a * d[3 * j + c];
            }
        }
        return new Point2(d[3 * p] / d[3 * p + 2], d[3 * p + 1] / d[3 * p + 2]);
    }
}

// 2D affine map: x' = A x + C y + E, y' = B x + D y + F.
internal readonly record struct Affine(double A, double B, double C, double D, double E, double F)
{
    public static Affine Identity => new(1, 0, 0, 1, 0, 0);

    public static Affine Translate(Point2 t) => new(1, 0, 0, 1, t.X, t.Y);

    public static Affine Rotate(double degrees)
    {
        var r = degrees * Math.PI / 180;
        double cos = Math.Cos(r), sin = Math.Sin(r);
        // Exact quarter turns keep axis-aligned geometry exact.
        var quarter = degrees / 90;
        if (quarter == Math.Floor(quarter))
        {
            var q = (((int)(quarter % 4)) + 4) % 4;
            (cos, sin) = q switch { 0 => (1.0, 0.0), 1 => (0.0, 1.0), 2 => (-1.0, 0.0), _ => (0.0, -1.0) };
        }
        return new Affine(cos, sin, -sin, cos, 0, 0);
    }

    public static Affine Scale(double sx, double sy) => new(sx, 0, 0, sy, 0, 0);

    // this ∘ inner: apply inner first, then this.
    public Affine Compose(Affine inner) => new(
        A * inner.A + C * inner.B,
        B * inner.A + D * inner.B,
        A * inner.C + C * inner.D,
        B * inner.C + D * inner.D,
        A * inner.E + C * inner.F + E,
        B * inner.E + D * inner.F + F);

    public Point2 Apply(Point2 p) => new(A * p.X + C * p.Y + E, B * p.X + D * p.Y + F);

    public Point2 ApplyVector(Point2 v) => new(A * v.X + C * v.Y, B * v.X + D * v.Y);

    // P6-110: the sign is exact for any finite entries (DeterminantSign compares A D with B C exactly), so it is never
    // NaN (no inf - inf under a rotated insert scaled 1e200) and never lost when the entries span a wide range
    // ((1e300, 0, 0, -1e-300) is -1) or both products overflow or underflow. P6-111: the value is the exact A D - B C
    // (each product an exact 106-bit integer times a power of two) rounded once to the nearest double, ties to even:
    // within half an ulp also where it underflows (no product rounded first and then rounded again into the subnormal
    // range) or cancels (it can differ there from A * D - B * C, which rounds each product first). Past MaxValue it is
    // a signed infinity; a nonzero value of at most half of double.Epsilon (ties included), which rounds to zero, is
    // the signed tiny step plus or minus double.Epsilon, so its sign is never lost. P6-112: an exactly zero determinant
    // is +0, also where A * D - B * C gives -0 ((-1, 0, 0, 0): -0 - 0): an exact zero has no sign, and IsMirrored reads
    // it as not mirrored. Each product is split once (Magnitude(A, D) and Magnitude(B, C) below), and the sign is that
    // of the exact difference, the same sign DeterminantSign gives IsMirrored. Scope: no product code reads it
    // (IsMirrored reads DeterminantSign directly); it states the determinant for tests and diagnostics.
    public double Determinant
    {
        get
        {
            if (!(double.IsFinite(A) && double.IsFinite(B) && double.IsFinite(C) && double.IsFinite(D))) return A * D - B * C;
            (UInt128 Mantissa, int Exponent)? ad = A != 0 && D != 0 ? Magnitude(A, D) : null;
            (UInt128 Mantissa, int Exponent)? bc = B != 0 && C != 0 ? Magnitude(B, C) : null;
            if (ad is null && bc is null) return 0.0;
            var exponent = Math.Min(ad?.Exponent ?? int.MaxValue, bc?.Exponent ?? int.MaxValue);
            var exact = System.Numerics.BigInteger.Zero;
            if (ad is { } p) exact += Math.Sign(A) * Math.Sign(D) * ((System.Numerics.BigInteger)p.Mantissa << (p.Exponent - exponent));
            if (bc is { } q) exact -= Math.Sign(B) * Math.Sign(C) * ((System.Numerics.BigInteger)q.Mantissa << (q.Exponent - exponent));
            if (exact.IsZero) return 0.0;
            var value = Round(System.Numerics.BigInteger.Abs(exact), exponent);
            return exact.Sign * (value == 0 ? double.Epsilon : value);
        }
    }

    // m 2^e (m > 0) rounded once to the nearest double, ties to even (an infinity past MaxValue): the kept bits end at
    // the last place of a double of that size (2^-1074 for a subnormal), so q 2^low below is exact.
    private static double Round(System.Numerics.BigInteger m, int e)
    {
        var top = (int)m.GetBitLength() - 1 + e;
        if (top > 1023) return double.PositiveInfinity;
        var low = Math.Max(top - 52, -1074);
        var shift = low - e;
        if (shift <= 0) return Math.ScaleB((double)(m << -shift), low);
        var q = m >> shift;
        var rest = m - (q << shift);
        var half = System.Numerics.BigInteger.One << (shift - 1);
        if (rest > half || (rest == half && !q.IsEven)) q += 1;
        return Math.ScaleB((double)q, low);
    }

    // A mirror: a negative determinant, read with its exact sign, so a mirrored insert scaled 1e-200 (whose determinant
    // underflows) or (1e300, -1e-300) (whose entries span a wide range) is still mirrored.
    public bool IsMirrored => double.IsFinite(A) && double.IsFinite(B) && double.IsFinite(C) && double.IsFinite(D) ? DeterminantSign() < 0 : A * D - B * C < 0;

    // The exact sign of A D - B C for finite entries: each entry is split exactly into a 53-bit integer mantissa (its
    // value scaled into [1, 2)) and a power of two, so each product's magnitude is a 106-bit integer in [2^104, 2^106)
    // times a power of two, compared exactly.
    private int DeterminantSign()
    {
        int ad = Math.Sign(A) * Math.Sign(D), bc = Math.Sign(B) * Math.Sign(C);
        if (bc == 0) return ad;
        if (ad == 0) return -bc;
        if (ad != bc) return ad;
        var (adMantissa, adExponent) = Magnitude(A, D);
        var (bcMantissa, bcExponent) = Magnitude(B, C);
        int compare;
        if (adExponent - bcExponent >= 2) compare = 1;
        else if (bcExponent - adExponent >= 2) compare = -1;
        else if (adExponent > bcExponent) compare = (adMantissa << 1).CompareTo(bcMantissa);
        else if (bcExponent > adExponent) compare = adMantissa.CompareTo(bcMantissa << 1);
        else compare = adMantissa.CompareTo(bcMantissa);
        return ad * compare;
    }

    private static (UInt128 Mantissa, int Exponent) Magnitude(double x, double y)
    {
        var (mx, ex) = Split(x);
        var (my, ey) = Split(y);
        return ((UInt128)mx * my, ex + ey);
    }

    // |x| (finite, non-zero) as m 2^e with m a 53-bit integer in [2^52, 2^53): exact, also for subnormals.
    private static (ulong Mantissa, int Exponent) Split(double x)
    {
        var e = Math.ILogB(x);
        var bits = (ulong)BitConverter.DoubleToInt64Bits(Math.Abs(Math.ScaleB(x, -e)));
        return ((bits & ((1UL << 52) - 1)) | (1UL << 52), e - 52);
    }

    public bool IsIdentity => A == 1 && B == 0 && C == 0 && D == 1 && E == 0 && F == 0;

    // Similarity (uniform scale, rotation, optional mirror): circles stay circles. P6-109: the entries are first scaled by
    // the power of two that brings the largest to [1, 2) (exact), so a uniform scale whose squares would overflow (1e200;
    // from about 1.34e154) or underflow (1e-200; below about 1e-154) is read as a similarity, and (1e300, 1e-300) is not.
    // The test compares the scaled squares relative to each other, so for entries whose raw squares are normal numbers
    // it gives the verdict of the raw entries (only an entry far below the largest can round differently).
    public bool IsConformal
    {
        get
        {
            var largest = Math.Max(Math.Max(Math.Abs(A), Math.Abs(B)), Math.Max(Math.Abs(C), Math.Abs(D)));
            if (!(largest > 0) || !double.IsFinite(largest)) return false;
            var shift = -Math.ILogB(largest);
            double a = Math.ScaleB(A, shift), b = Math.ScaleB(B, shift), c = Math.ScaleB(C, shift), d = Math.ScaleB(D, shift);
            var u = a * a + b * b;
            var v = c * c + d * d;
            var dot = a * c + b * d;
            var scale = Math.Max(u, v);
            return scale > 0 && Math.Abs(u - v) <= 1e-12 * scale && Math.Abs(dot) <= 1e-12 * scale;
        }
    }

    // P6-109: the length of the first column without squaring an entry that overflows (scaled by a power of two, exact,
    // so the result is the plain square root whenever that does not overflow or underflow).
    public double UniformScale
    {
        get
        {
            var largest = Math.Max(Math.Abs(A), Math.Abs(B));
            if (!(largest > 0) || !double.IsFinite(largest)) return Math.Sqrt(A * A + B * B);
            var shift = Math.ILogB(largest);
            double a = Math.ScaleB(A, -shift), b = Math.ScaleB(B, -shift);
            return Math.ScaleB(Math.Sqrt(a * a + b * b), shift);
        }
    }
}
