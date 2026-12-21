using Bim.Cad;
using System.Globalization;
using System.Text;
using System.Text.Json;

// P6-98 SPLINE oracle. The reader keeps a SPLINE (flags 70: 1 closed, 2 periodic, 4 rational, 8 planar; degree 71; knot,
// control point and fit point counts 72/73/74; knots 40; weights 41; WCS control points 10/20/30; WCS fit points
// 11/21/31; normal 210/220/230, which does not move the WCS points) as a DxfSpline in ENTITIES and BLOCKS, with its
// provenance, knots as written and its fit points; the exploder places it through every INSERT and MINSERT cell by its
// control (and fit) points, never re-fitted (a B-spline is affine invariant, so non-uniform and mirrored scales stay
// exact). The points of every placed spline of SplineDrawing() at the fractions 0, 1/4, 1/2, 3/4 and 1 of its domain,
// evaluated here from the model JSON, equal ezdxf 1.4.2 within 1e-6 (SplinePoints, printed by the spline_main section
// of tests/cad/tools/minsert_ezdxf_centres.py, whose --check reads this table in CI). These tests read the splines
// through the model JSON (kind "spline"), so they compile against the model before P6-98. Also: a closed planar spline
// on a region layer is a cad-brief region whose area is that of its flattening (chords every curve point of which is
// within 1e-5 of the control points' largest extent of the chord segment, P6-99), checked against
// ezdxf's area within that tolerance times the perimeter; an open one is reported spline-open, one with the closed flag
// but drawn ends apart spline-ends-apart (P6-99), one needing more than 16384 flattening points spline-flattening-limit,
// one with a curve point that overflows between finite ends spline-non-finite without counting its vertices; cad-draft
// reports spline-not-wall and keeps splines out of wall pairs; typed warnings for
// inconsistent knots, weights, degrees and counts, values that are not finite numbers, fit-point-only and non-planar
// splines, and placed copies that overflow, each without swallowing the next entity; drawings without a visible SPLINE
// give the same cad-draft and cad-brief bytes. P6-100: a curve jump at an interior knot of multiplicity p + 1 farther than
// the flattening distance is spline-discontinuous (pieces that meet stay a region); a closed outline whose area overflows
// is region-area-non-finite and counts no region vertices, with or without a scale. P6-101: the shoelace is taken
// relative to the first vertex (a 1 m square at 1e155 is a region of area 1; the last-place rounding change is pinned),
// an ellipse whose pi a overflows but pi a b does not is a region, and the report code lists of BriefExtractUncertainty
// and DxfSpline.Flatten are checked against the source. P6-102: a wide thin outline whose width overflows has its finite
// area (the shoelace halved when it overflows), a bulged segment whose chord length squares to an overflow keeps its arc
// and one whose arc cannot be drawn is region-area-non-finite, and the code list is checked against every code that
// reaches the report (helpers, ternaries, locals, new BriefExtractUncertainty), none stale. P6-103: a chord whose squared
// length underflows gradually has its exact length, a non-finite vertex is reported as a vertex (not a bulge), arc points
// of a huge-radius bulge are taken from the chord and a subnormal bulge is refused as a nearly straight arc. P6-104: the
// segment area of a bulge is taken from the chord without squaring the radius (unit squares with one bulge 1e-160 or
// 1e-300 have area 1), a bulge on a chord that overflows is refused named for its chord, and the exploder takes the arc
// points of a bulge up to 1 from the chord under a non-uniform insert scale. P6-105: a unit square with one bulge 1e-310
// stays refused as nearly straight (its centre and radius overflow, so its segment has no arc), a bulge-1 chord of about
// 1e-323 reaches the radius-underflow branch (finite centre, radius 0), a bulge on an overflowing chord stays refused
// for its chord (no centre at half scale either), and the exploder reports a bulged segment without a finite centre
// under a non-uniform insert scale as arc-drawn-straight. P6-106: under a uniform insert scale (mirrored or not) that
// bulge-1e-310 polyline keeps its bulge with no arc-drawn-straight and no arc-tessellated warning, the arc-drawn-straight
// message says the chord, centre or radius is not finite, and the BriefExtract comment scopes the straight drawing to
// a non-uniform insert scale. P6-107: a bulge 1e-300 on a unit chord under a uniform insert scale 1e10 (a centre before,
// none after) keeps its bulge with one arc-centre-lost warning and its brief refuses it as nearly straight; a rotated
// uniform insert of the bulge-1e-310 square keeps its bulge with corners within 1e-12 and no arc-drawn-straight; the
// briefs of the exploded uniform-scale results are pinned; the overflowing-chord check asserts only product values.
// P6-108: the bulge-1e-300 square under a mirrored scale (-1e10, 1e10) warns arc-centre-lost once; the bulge-1e-310
// square under a uniform scale 1e-10 still has no centre (its centre offset factor (1 - b^2) / (2 b) overflows whatever
// the chord), while a bulge-1e-300 square of side 1e10 gains one under 1e-10, unwarned, and is a region; a bulge 1e-8
// that loses its centre under a uniform scale 1e150 is refused with the message of an arc that cannot be computed.
// P6-109: a uniform insert scale whose matrix entries square to an overflow (1e200, mirrored or not) is still read as
// uniform: a circle stays a circle of radius 1e200, a bulge 0.5 keeps its arc, the bulge-1e-300 square warns
// arc-centre-lost once (never arc-tessellated or arc-drawn-straight) and the bulge-1e-310 square keeps its bulge
// unwarned; a centre that appears under a downscale (side 1e10, bulge 1e-300, scale 1e-10, mirrored or not) is pinned
// with its vertex bulges; the BriefExtract comment check of P6-106 is replaced by the brief of a non-uniform explode.
// P6-110: Affine.Determinant keeps its sign when its products overflow; a rotated insert scaled 1e200 (mirrored or
// not) and a mirrored one scaled 1e-200 keep circles, arcs (ends swapped under the mirror) and negated bulges; text and
// attribute heights under an insert scaled 1e200 are 1e200 times theirs, not infinite; a uniform scale 1e-200 keeps a
// circle and (1e300, 1e-300) tessellates it; the SegmentArea and BriefExtract source checks become behaviour checks.
// P6-111: Affine.Determinant and IsMirrored are pinned for subnormal and plus or minus double.MaxValue entries; the
// determinant is the exact A D - B C rounded once (a product that rounds twice into the subnormal range, and a
// cancellation, are pinned), a nonzero one too small to round is the signed step double.Epsilon; the P6-101/P6-102
// code-list checks state why they read source (they check comments, which no behaviour shows).
// P6-112: a determinant of exactly half of double.Epsilon is plus or minus double.Epsilon (the tie included); an exactly
// zero determinant is +0 also where A * D - B * C gives -0 ((-1, 0, 0, 0)); Determinant differs from A * D - B * C in
// the normal range where it cancels an inexact product (P6-110's bit-identical reading corrected); the Determinant
// comment states both. Its value checks pin behaviour that already held; only its source check (the comment and the
// once-each Magnitude reads, counted by P6-113 since) was red.
// P6-113: Affine.Determinant and IsMirrored take their sign from one exact difference: each product is split in one place
// (a source check, the only red one). A determinant that is zero with -0 entries ((-0.0, 0, 0, 1)) is +0, and both signs
// equal the exact one over a random sample of finite entries: value checks that pin behaviour that already held.
// Unit-tested evidence only.
internal static class SplineTests
{
    private const double Eps = 1e-6;
    private const double FlatteningTolerance = 1e-5;
    private static string F(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    private static string I(int value) => value.ToString(CultureInfo.InvariantCulture);
    private static string G(string spec) => string.Concat(spec.Split('|').Select(item => { var space = item.IndexOf(' ', StringComparison.Ordinal); return item[..space] + "\n" + item[(space + 1)..] + "\n"; }));
    private static string Doc(string entities, string blocks = "") =>
        G("0 SECTION|2 HEADER|9 $INSUNITS|70 4|0 ENDSEC")
        + (blocks.Length > 0 ? G("0 SECTION|2 BLOCKS") + blocks + G("0 ENDSEC") : "")
        + G("0 SECTION|2 ENTITIES") + entities + G("0 ENDSEC|0 EOF");
    private static DxfDrawing Read(string entities, string blocks = "") => DxfReader.Parse(Doc(entities, blocks), "spline.dxf");
    private static string Line(string handle, string layer = "0") => G("0 LINE|5 " + handle + "|8 " + layer + "|10 0|20 0|11 10|21 0");
    private static string Codes(DxfDrawing d) => string.Join(",", d.Warnings.Select(w => w.Code));
    private static string Handles(IEnumerable<DxfEntity> entities) => string.Join(",", entities.Select(e => e.Provenance.Handle));
    private static string Unsupported(DxfDrawing d) => string.Join(",", d.Unsupported.Select(u => u.Handle + ":" + u.EntityType + ":" + (u.Reason ?? "null")));
    private static string State(DxfDrawing d) => "entities " + Handles(d.Entities) + " warnings " + string.Join(";", d.Warnings.Select(w => w.Code + "@" + I(w.Line) + " " + w.Message)) + " unsupported " + Unsupported(d);

    private static (double X, double Y, double Z)[] P(params double[] xy)
    {
        var points = new (double, double, double)[xy.Length / 2];
        for (var k = 0; k < points.Length; k++) points[k] = (xy[2 * k], xy[2 * k + 1], 0);
        return points;
    }

    // A SPLINE record in the order ezdxf writes one: extra groups, flags, degree, counts (as found unless given), knots,
    // weights, control points, fit points.
    private static string Spline(string handle, string layer, int degree, int flags, (double X, double Y, double Z)[] control, double[] knots,
        double[]? weights = null, (double X, double Y, double Z)[]? fit = null, string extra = "", string? counts = null)
    {
        weights ??= Array.Empty<double>();
        fit ??= Array.Empty<(double, double, double)>();
        var b = new StringBuilder("0 SPLINE|5 " + handle + "|8 " + layer);
        if (extra.Length > 0) b.Append('|').Append(extra);
        b.Append("|70 ").Append(I(flags)).Append("|71 ").Append(I(degree));
        b.Append(counts ?? "|72 " + I(knots.Length) + "|73 " + I(control.Length) + "|74 " + I(fit.Length));
        foreach (var k in knots) b.Append("|40 ").Append(F(k));
        foreach (var w in weights) b.Append("|41 ").Append(F(w));
        foreach (var (x, y, z) in control) b.Append("|10 ").Append(F(x)).Append("|20 ").Append(F(y)).Append("|30 ").Append(F(z));
        foreach (var (x, y, z) in fit) b.Append("|11 ").Append(F(x)).Append("|21 ").Append(F(y)).Append("|31 ").Append(F(z));
        return G(b.ToString());
    }

    // One spline of the model JSON with its provenance.
    private sealed record Shape(string? Handle, string Layer, string Type, string Path, int Degree, bool Closed, bool Periodic, double[] Knots,
        (double X, double Y)[] Control, double[] Weights, (double X, double Y)[] Fit)
    {
        public double Lo => Knots[Degree];
        public double Hi => Knots[Control.Length];

        // de Boor's algorithm on the homogeneous control points; the span is the last one starting at or before t, kept
        // inside the domain.
        public (double X, double Y) At(double t)
        {
            var p = Degree;
            var k = p;
            while (k < Control.Length - 1 && !(t < Knots[k + 1])) k++;
            while (k > p && !(Knots[k] < Knots[k + 1])) k--;
            var d = new double[p + 1, 3];
            for (var j = 0; j <= p; j++)
            {
                var i = k - p + j;
                var w = Weights.Length > 0 ? Weights[i] : 1;
                d[j, 0] = Control[i].X * w;
                d[j, 1] = Control[i].Y * w;
                d[j, 2] = w;
            }
            for (var r = 1; r <= p; r++)
            {
                for (var j = p; j >= r; j--)
                {
                    var i = k - p + j;
                    var den = Knots[i + p - r + 1] - Knots[i];
                    var a = den == 0 ? 0 : (t - Knots[i]) / den;
                    for (var c = 0; c < 3; c++) d[j, c] = (1 - a) * d[j - 1, c] + a * d[j, c];
                }
            }
            return (d[p, 0] / d[p, 2], d[p, 1] / d[p, 2]);
        }

        public double Extent => Math.Max(Control.Max(c => c.X) - Control.Min(c => c.X), Control.Max(c => c.Y) - Control.Min(c => c.Y));

        // The curve length from 4096 chords (a lower bound close to it).
        public double Length
        {
            get
            {
                var total = 0.0;
                var previous = At(Lo);
                for (var j = 1; j <= 4096; j++)
                {
                    var next = At(Lo + (Hi - Lo) * j / 4096);
                    total += Math.Sqrt((next.X - previous.X) * (next.X - previous.X) + (next.Y - previous.Y) * (next.Y - previous.Y));
                    previous = next;
                }
                return total;
            }
        }

        public override string ToString() => (Handle ?? "-") + "@" + Path + " p " + I(Degree) + (Closed ? " closed" : "") + (Periodic ? " periodic" : "") + " knots " + string.Join(" ", Knots.Select(F))
            + " control " + string.Join(" ", Control.Select(c => "(" + F(c.X) + "," + F(c.Y) + ")")) + (Weights.Length > 0 ? " weights " + string.Join(" ", Weights.Select(F)) : "")
            + (Fit.Length > 0 ? " fit " + string.Join(" ", Fit.Select(c => "(" + F(c.X) + "," + F(c.Y) + ")")) : "");
    }

    private static (double, double)[] Points(JsonElement e, string name) =>
        e.TryGetProperty(name, out var array) ? array.EnumerateArray().Select(p => (p[0].GetDouble(), p[1].GetDouble())).ToArray() : Array.Empty<(double, double)>();

    private static double[] Numbers(JsonElement e, string name) =>
        e.TryGetProperty(name, out var array) ? array.EnumerateArray().Select(v => v.GetDouble()).ToArray() : Array.Empty<double>();

    private static string Json(IReadOnlyList<DxfEntity> entities) =>
        DxfJson.Serialize(new DxfDrawing("s.dxf", 4, DxfUnits.Millimetres, 0.001, Array.Empty<DxfLayer>(), Array.Empty<DxfBlock>(), entities, Array.Empty<DxfProvenance>(), Array.Empty<DxfWarning>()));

    private static List<Shape> Shapes(IReadOnlyList<DxfEntity> entities)
    {
        using var document = JsonDocument.Parse(Json(entities));
        var shapes = new List<Shape>();
        foreach (var e in document.RootElement.GetProperty("entities").EnumerateArray())
        {
            if (e.GetProperty("kind").GetString() != "spline") continue;
            shapes.Add(new Shape(e.GetProperty("handle").GetString(), e.GetProperty("layer").GetString() ?? "", e.GetProperty("type").GetString() ?? "",
                string.Join(">", e.GetProperty("insert_path").EnumerateArray().Select(p => p.GetString())),
                e.GetProperty("degree").GetInt32(), e.GetProperty("closed").GetBoolean(), e.GetProperty("periodic").GetBoolean(),
                Numbers(e, "knots"), Points(e, "control_points"), Numbers(e, "weights"), Points(e, "fit_points")));
        }
        return shapes;
    }

    private static string Kinds(IReadOnlyList<DxfEntity> entities)
    {
        using var document = JsonDocument.Parse(Json(entities));
        return string.Join(",", document.RootElement.GetProperty("entities").EnumerateArray().Select(e => e.GetProperty("kind").GetString()));
    }

    private static (double X, double Y, double Z)[] Circle(double cx, double cy, double r) =>
        new[] { (cx + r, cy, 0.0), (cx + r, cy + r, 0.0), (cx, cy + r, 0.0), (cx - r, cy + r, 0.0), (cx - r, cy, 0.0), (cx - r, cy - r, 0.0), (cx, cy - r, 0.0), (cx + r, cy - r, 0.0), (cx + r, cy, 0.0) };

    private static readonly double HalfRoot = Math.Sqrt(0.5);
    private static readonly double[] CircleWeights = { 1, HalfRoot, 1, HalfRoot, 1, HalfRoot, 1, HalfRoot, 1 };
    private static readonly double[] CircleKnots = { 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 4 };

    // Same parameters as SPLINE_BASE, SPLINES, SPLINE_CASES and SPLINE_MODEL in tests/cad/tools/minsert_ezdxf_centres.py.
    private static string SplineDrawing()
    {
        var ring = P(-600, -200, -300, -500, 0, -250, -100, 150, -500, 100);
        return G("0 SECTION|2 HEADER|9 $INSUNITS|70 4|0 ENDSEC")
            + G("0 SECTION|2 BLOCKS|0 BLOCK|5 B0|8 0|2 SPL|70 0|10 40|20 -30|30 0")
            + Spline("SA", "0", 3, 8, P(0, 0, 300, 400, 700, -200, 1000, 300, 1300, 100, 1500, 600), new double[] { 0, 0, 0, 0, 1, 3, 4, 4, 4, 4 }, fit: P(0, 0, 1500, 600))
            + Spline("SB", "0", 3, 11, ring.Concat(ring.Take(3)).ToArray(), Enumerable.Range(0, 12).Select(k => (double)k).ToArray())
            + Spline("SC", "0", 2, 13, Circle(-400, 600, 200), CircleKnots, CircleWeights)
            + Spline("SD", "0", 1, 24, P(800, 800, 1100, 900, 1000, 1200, 900, 1000), new double[] { 0, 0, 1, 2, 3, 3 })
            + Spline("SE", "0", 2, 0, P(1200, -400, 1500, -300, 1600, -600, 1400, -800, 1100, -700), new double[] { 2, 3, 4, 5, 6, 7, 8, 9 })
            + Spline("SF", "0", 3, 8, new[] { (0.0, 900.0, 500.0), (200.0, 1100.0, 500.0), (400.0, 800.0, 500.0), (600.0, 1000.0, 500.0) }, new double[] { 0, 0, 0, 0, 1, 1, 1, 1 })
            + G("0 ENDBLK|5 B1|8 0|0 ENDSEC")
            + G("0 SECTION|2 ENTITIES")
            + G("0 INSERT|5 SP1|8 ROOMS|2 SPL|10 1000|20 2000|30 0|41 1.5|42 1.5|50 30")
            + G("0 INSERT|5 SP2|8 ROOMS|2 SPL|10 20000|20 3000|30 0|41 2|42 0.5|50 20")
            + G("0 INSERT|5 SP3|8 ROOMS|2 SPL|10 -15000|20 8000|30 0|41 -1.2|42 0.8|50 45")
            + G("0 INSERT|5 SP4|8 ROOMS|2 SPL|10 5000|20 -20000|30 0|41 1|42 1.7|50 15|70 2|71 2|44 3000|45 2000")
            + G("0 INSERT|5 SP5|8 ROOMS|2 SPL|10 7000|20 9000|30 0|41 1.3|42 0.9|50 10|210 0|220 0|230 -1")
            + G("0 INSERT|5 SP6|8 ROOMS|2 SPL|10 -30000|20 -6000|30 0|41 1.2|42 1.2|50 25|210 3e-07|220 -2e-07|230 1")
            + Spline("SMS", "ROOMS", 2, 8, P(100, 100, 200, 50, 250, 150, 150, 250), new double[] { 0, 0, 0, 1, 2, 2, 2 }, extra: "210 0|220 0|230 -1")
            + G("0 ENDSEC|0 EOF");
    }

    // ezdxf 1.4.2 points of every placed spline (generator section P6-98 spline_main): (insert path, handle, label, x, y),
    // rounded to 7 decimals; "u0".."u4" the points at the fractions 0, 1/4, 1/2, 3/4 and 1 of the domain, "fit0" and
    // "fit1" the placed fit points, "area" (x, rounded to 4 decimals; y 0) the area the closed curve bounds.
    private static readonly (string Path, string Handle, string Label, double X, double Y)[] SplinePoints =
    {
        ("SP1", "SA", "u0", 925.5384758, 2008.9711432),
        ("SP1", "SA", "u1", 1555.1509947, 2560.116938),
        ("SP1", "SA", "u2", 1968.3373206, 2736.1238952),
        ("SP1", "SA", "u3", 2238.2223762, 3060.3359333),
        ("SP1", "SA", "u4", 2424.0956343, 3913.3940066),
        ("SP1", "SA", "fit0", 925.5384758, 2008.9711432),
        ("SP1", "SA", "fit1", 2424.0956343, 3913.3940066),
        ("SP1", "SB", "u0", 842.0770441, 1253.5305834),
        ("SP1", "SB", "u1", 960.9809529, 1785.8642221),
        ("SP1", "SB", "u2", 453.0145441, 1927.4066007),
        ("SP1", "SB", "u3", 310.3801665, 1436.1753395),
        ("SP1", "SB", "u4", 842.0770441, 1253.5305834),
        ("SP1", "SB", "area", 449296.875, 0.0),
        ("SP1", "SC", "u0", 215.7308546, 2638.3940066),
        ("SP1", "SC", "u1", -194.0767665, 2748.2016277),
        ("SP1", "SC", "u2", -303.8843876, 2338.3940066),
        ("SP1", "SC", "u3", 105.9232335, 2228.5863854),
        ("SP1", "SC", "u4", 215.7308546, 2638.3940066),
        ("SP1", "SC", "area", 282743.3388, 0.0),
        ("SP1", "SD", "u0", 1364.7689603, 3648.2016277),
        ("SP1", "SD", "u1", 1600.8025341, 3914.3794856),
        ("SP1", "SD", "u2", 1502.0284867, 4160.4611541),
        ("SP1", "SD", "u3", 1329.6006288, 4234.1149647),
        ("SP1", "SD", "u4", 1344.6727709, 3983.0092488),
        ("SP1", "SE", "u0", 2941.7399184, 2566.8078062),
        ("SP1", "SE", "u1", 3189.0775988, 2644.6563772),
        ("SP1", "SE", "u2", 3395.9105159, 2417.6612561),
        ("SP1", "SE", "u3", 3360.5529849, 2132.0272962),
        ("SP1", "SE", "u4", 3111.8361079, 1972.1925639),
        ("SP1", "SF", "u0", 250.5384758, 3178.1054383),
        ("SP1", "SF", "u1", 391.4879416, 3383.9738021),
        ("SP1", "SF", "u2", 602.7499075, 3468.0573436),
        ("SP1", "SF", "u3", 814.0118733, 3552.140885),
        ("SP1", "SF", "u4", 954.9613392, 3758.0092488),
        ("SP2", "SA", "u0", 19919.6942882, 2986.7337778),
        ("SP2", "SA", "u1", 20929.6095654, 3411.9558406),
        ("SP2", "SA", "u2", 21494.379987, 3598.3011423),
        ("SP2", "SA", "u3", 21973.702891, 3824.4912759),
        ("SP2", "SA", "u4", 22636.1661075, 4294.7019941),
        ("SP2", "SA", "fit0", 19919.6942882, 2986.7337778),
        ("SP2", "SA", "fit1", 22636.1661075, 4294.7019941),
        ("SP2", "SB", "u0", 19425.7078283, 2589.6677818),
        ("SP2", "SB", "u1", 19842.4319688, 2883.7875937),
        ("SP2", "SB", "u2", 19336.9963536, 2833.4005553),
        ("SP2", "SB", "u3", 18914.8613476, 2554.1469742),
        ("SP2", "SB", "u4", 19425.7078283, 2589.6677818),
        ("SP2", "SB", "area", 199687.5, 0.0),
        ("SP2", "SC", "u0", 19441.2111969, 3131.8335068),
        ("SP2", "SC", "u1", 19031.1321342, 3088.9947115),
        ("SP2", "SC", "u2", 18689.4571002, 2858.2173921),
        ("SP2", "SC", "u3", 19099.5361629, 2901.0561873),
        ("SP2", "SC", "u4", 19441.2111969, 3131.8335068),
        ("SP2", "SC", "area", 125663.7061, 0.0),
        ("SP2", "SD", "u0", 21286.3944241, 3909.8430555),
        ("SP2", "SD", "u1", 21696.4303481, 4098.9905933),
        ("SP2", "SD", "u2", 21713.4882166, 4198.3147047),
        ("SP2", "SD", "u3", 21555.4333163, 4193.9963143),
        ("SP2", "SD", "u4", 21440.1309339, 4072.2163462),
        ("SP2", "SE", "u0", 22516.7178894, 3745.7419562),
        ("SP2", "SE", "u1", 22840.2770266, 3843.5545179),
        ("SP2", "SE", "u2", 22956.7021452, 3779.5120184),
        ("SP2", "SE", "u3", 22765.5841439, 3628.474644),
        ("SP2", "SE", "u4", 22397.1833939, 3489.3994034),
        ("SP2", "SF", "u0", 19765.7852237, 3409.5954572),
        ("SP2", "SF", "u1", 20035.401661, 3545.9717038),
        ("SP2", "SF", "u2", 20321.0502926, 3638.2998587),
        ("SP2", "SF", "u3", 20606.6989241, 3730.6280137),
        ("SP2", "SF", "u4", 20876.3153615, 3867.0042602),
        ("SP3", "SA", "u0", -14983.0294373, 8050.9116882),
        ("SP3", "SA", "u1", -15508.6454779, 7647.860823),
        ("SP3", "SA", "u2", -15740.4193673, 7375.2318751),
        ("SP3", "SA", "u3", -16019.3337088, 7206.3119218),
        ("SP3", "SA", "u4", -16595.2328984, 7117.5307371),
        ("SP3", "SA", "fit0", -14983.0294373, 8050.9116882),
        ("SP3", "SA", "fit1", -16595.2328984, 7117.5307371),
        ("SP3", "SB", "u0", -14497.4827808, 8074.4819143),
        ("SP3", "SB", "u1", -14857.7389545, 8017.1031453),
        ("SP3", "SB", "u2", -14790.932095, 8367.9312285),
        ("SP3", "SB", "u3", -14448.5745618, 8443.2086379),
        ("SP3", "SB", "u4", -14497.4827808, 8074.4819143),
        ("SP3", "SB", "area", 191700.0, 0.0),
        ("SP3", "SC", "u0", -15152.7350647, 8560.0285707),
        ("SP3", "SC", "u1", -15096.1665222, 8842.8712832),
        ("SP3", "SC", "u2", -14813.3238098, 8899.4398257),
        ("SP3", "SC", "u3", -14869.8923523, 8616.5971132),
        ("SP3", "SC", "u4", -15152.7350647, 8560.0285707),
        ("SP3", "SC", "area", 120637.1579, 0.0),
        ("SP3", "SD", "u0", -16114.4002871, 7824.6375183),
        ("SP3", "SD", "u1", -16347.7455249, 7676.1450942),
        ("SP3", "SD", "u2", -16467.9536777, 7753.9268401),
        ("SP3", "SD", "u3", -16460.8826099, 7874.1349929),
        ("SP3", "SD", "u4", -16312.3901859, 7852.9217895),
        ("SP3", "SE", "u0", -15930.552524, 6707.408804),
        ("SP3", "SE", "u1", -16052.5284438, 6543.0064774),
        ("SP3", "SE", "u2", -15976.5144648, 6392.7462864),
        ("SP3", "SE", "u3", -15791.7828182, 6404.2367716),
        ("SP3", "SE", "u4", -15619.4255403, 6565.9874478),
        ("SP3", "SF", "u0", -15492.1463197, 8560.0285707),
        ("SP3", "SF", "u1", -15660.0841802, 8473.40799),
        ("SP3", "SF", "u2", -15774.9890322, 8333.7544007),
        ("SP3", "SF", "u3", -15889.8938841, 8194.1008114),
        ("SP3", "SF", "u4", -16057.8317447, 8107.4802307),
        ("SP4[0,0]", "SA", "u0", 4948.1631956, -19961.0905447),
        ("SP4[0,0]", "SA", "u1", 5429.073432, -19641.567672),
        ("SP4[0,0]", "SA", "u2", 5732.0566662, -19623.9380135),
        ("SP4[0,0]", "SA", "u3", 5944.1767226, -19395.9924692),
        ("SP4[0,0]", "SA", "u4", 6133.0565091, -18587.6176342),
        ("SP4[0,0]", "SA", "fit0", 4948.1631956, -19961.0905447),
        ("SP4[0,0]", "SA", "fit1", 6133.0565091, -18587.6176342),
        ("SP4[0,0]", "SB", "u0", 4838.0490016, -20709.2497693),
        ("SP4[0,0]", "SB", "u1", 4957.9676845, -20205.9591517),
        ("SP4[0,0]", "SB", "u2", 4609.8029562, -19857.4239312),
        ("SP4[0,0]", "SB", "u3", 4475.9626394, -20308.7583042),
        ("SP4[0,0]", "SB", "u4", 4838.0490016, -20709.2497693),
        ("SP4[0,0]", "SB", "area", 339468.75, 0.0),
        ("SP4[0,0]", "SC", "u0", 4490.9826044, -19027.6100109),
        ("SP4[0,0]", "SC", "u1", 4209.7989638, -18750.959039),
        ("SP4[0,0]", "SC", "u2", 4104.6122739, -19131.1376289),
        ("SP4[0,0]", "SC", "u3", 4385.7959145, -19407.7886008),
        ("SP4[0,0]", "SC", "u4", 4490.9826044, -19027.6100109),
        ("SP4[0,0]", "SC", "area", 213628.3004, 0.0),
        ("SP4[0,0]", "SD", "u0", 5368.9099553, -18440.3761848),
        ("SP4[0,0]", "SD", "u1", 5553.243838, -18258.9863568),
        ("SP4[0,0]", "SD", "u2", 5500.3933177, -17965.1529474),
        ("SP4[0,0]", "SD", "u3", 5383.9496431, -17820.3569853),
        ("SP4[0,0]", "SD", "u4", 5377.5040626, -18086.0794994),
        ("SP4[0,0]", "SE", "u0", 6406.160393, -20186.4107004),
        ("SP4[0,0]", "SE", "u1", 6585.6600903, -20204.312758),
        ("SP4[0,0]", "SE", "u2", 6715.9178205, -20521.4042057),
        ("SP4[0,0]", "SE", "u3", 6671.6064795, -20802.7727244),
        ("SP4[0,0]", "SE", "u4", 6485.564761, -20869.1221668),
        ("SP4[0,0]", "SF", "u0", 4552.1700566, -18483.2240304),
        ("SP4[0,0]", "SF", "u1", 4665.4344785, -18326.3771118),
        ("SP4[0,0]", "SF", "u2", 4819.9481857, -18323.4746217),
        ("SP4[0,0]", "SF", "u3", 4974.4618929, -18320.5721316),
        ("SP4[0,0]", "SF", "u4", 5087.7263147, -18163.7252129),
        ("SP4[0,1]", "SA", "u0", 7845.9406745, -19184.6334094),
        ("SP4[0,1]", "SA", "u1", 8326.8509109, -18865.1105367),
        ("SP4[0,1]", "SA", "u2", 8629.8341451, -18847.4808782),
        ("SP4[0,1]", "SA", "u3", 8841.9542015, -18619.5353339),
        ("SP4[0,1]", "SA", "u4", 9030.8339879, -17811.1604989),
        ("SP4[0,1]", "SA", "fit0", 7845.9406745, -19184.6334094),
        ("SP4[0,1]", "SA", "fit1", 9030.8339879, -17811.1604989),
        ("SP4[0,1]", "SB", "u0", 7735.8264804, -19932.792634),
        ("SP4[0,1]", "SB", "u1", 7855.7451634, -19429.5020164),
        ("SP4[0,1]", "SB", "u2", 7507.580435, -19080.9667959),
        ("SP4[0,1]", "SB", "u3", 7373.7401183, -19532.3011689),
        ("SP4[0,1]", "SB", "u4", 7735.8264804, -19932.792634),
        ("SP4[0,1]", "SB", "area", 339468.75, 0.0),
        ("SP4[0,1]", "SC", "u0", 7388.7600833, -18251.1528756),
        ("SP4[0,1]", "SC", "u1", 7107.5764427, -17974.5019036),
        ("SP4[0,1]", "SC", "u2", 7002.3897527, -18354.6804936),
        ("SP4[0,1]", "SC", "u3", 7283.5733933, -18631.3314655),
        ("SP4[0,1]", "SC", "u4", 7388.7600833, -18251.1528756),
        ("SP4[0,1]", "SC", "area", 213628.3004, 0.0),
        ("SP4[0,1]", "SD", "u0", 8266.6874342, -17663.9190495),
        ("SP4[0,1]", "SD", "u1", 8451.0213169, -17482.5292215),
        ("SP4[0,1]", "SD", "u2", 8398.1707966, -17188.6958121),
        ("SP4[0,1]", "SD", "u3", 8281.727122, -17043.89985),
        ("SP4[0,1]", "SD", "u4", 8275.2815415, -17309.6223641),
        ("SP4[0,1]", "SE", "u0", 9303.9378718, -19409.9535651),
        ("SP4[0,1]", "SE", "u1", 9483.4375692, -19427.8556227),
        ("SP4[0,1]", "SE", "u2", 9613.6952994, -19744.9470704),
        ("SP4[0,1]", "SE", "u3", 9569.3839584, -20026.3155891),
        ("SP4[0,1]", "SE", "u4", 9383.3422399, -20092.6650315),
        ("SP4[0,1]", "SF", "u0", 7449.9475355, -17706.7668951),
        ("SP4[0,1]", "SF", "u1", 7563.2119574, -17549.9199765),
        ("SP4[0,1]", "SF", "u2", 7717.7256646, -17547.0174864),
        ("SP4[0,1]", "SF", "u3", 7872.2393717, -17544.1149963),
        ("SP4[0,1]", "SF", "u4", 7985.5037936, -17387.2680776),
        ("SP4[1,0]", "SA", "u0", 4430.5251054, -18029.2388921),
        ("SP4[1,0]", "SA", "u1", 4911.4353418, -17709.7160194),
        ("SP4[1,0]", "SA", "u2", 5214.418576, -17692.0863609),
        ("SP4[1,0]", "SA", "u3", 5426.5386324, -17464.1408166),
        ("SP4[1,0]", "SA", "u4", 5615.4184189, -16655.7659816),
        ("SP4[1,0]", "SA", "fit0", 4430.5251054, -18029.2388921),
        ("SP4[1,0]", "SA", "fit1", 5615.4184189, -16655.7659816),
        ("SP4[1,0]", "SB", "u0", 4320.4109114, -18777.3981167),
        ("SP4[1,0]", "SB", "u1", 4440.3295943, -18274.1074991),
        ("SP4[1,0]", "SB", "u2", 4092.164866, -17925.5722786),
        ("SP4[1,0]", "SB", "u3", 3958.3245492, -18376.9066516),
        ("SP4[1,0]", "SB", "u4", 4320.4109114, -18777.3981167),
        ("SP4[1,0]", "SB", "area", 339468.75, 0.0),
        ("SP4[1,0]", "SC", "u0", 3973.3445142, -17095.7583583),
        ("SP4[1,0]", "SC", "u1", 3692.1608736, -16819.1073864),
        ("SP4[1,0]", "SC", "u2", 3586.9741837, -17199.2859763),
        ("SP4[1,0]", "SC", "u3", 3868.1578243, -17475.9369482),
        ("SP4[1,0]", "SC", "u4", 3973.3445142, -17095.7583583),
        ("SP4[1,0]", "SC", "area", 213628.3004, 0.0),
        ("SP4[1,0]", "SD", "u0", 4851.2718651, -16508.5245323),
        ("SP4[1,0]", "SD", "u1", 5035.6057478, -16327.1347043),
        ("SP4[1,0]", "SD", "u2", 4982.7552275, -16033.3012948),
        ("SP4[1,0]", "SD", "u3", 4866.3115529, -15888.5053327),
        ("SP4[1,0]", "SD", "u4", 4859.8659724, -16154.2278468),
        ("SP4[1,0]", "SE", "u0", 5888.5223028, -18254.5590478),
        ("SP4[1,0]", "SE", "u1", 6068.0220001, -18272.4611054),
        ("SP4[1,0]", "SE", "u2", 6198.2797303, -18589.5525531),
        ("SP4[1,0]", "SE", "u3", 6153.9683893, -18870.9210719),
        ("SP4[1,0]", "SE", "u4", 5967.9266708, -18937.2705142),
        ("SP4[1,0]", "SF", "u0", 4034.5319664, -16551.3723779),
        ("SP4[1,0]", "SF", "u1", 4147.7963883, -16394.5254592),
        ("SP4[1,0]", "SF", "u2", 4302.3100955, -16391.6229691),
        ("SP4[1,0]", "SF", "u3", 4456.8238027, -16388.720479),
        ("SP4[1,0]", "SF", "u4", 4570.0882245, -16231.8735603),
        ("SP4[1,1]", "SA", "u0", 7328.3025843, -17252.7817568),
        ("SP4[1,1]", "SA", "u1", 7809.2128207, -16933.2588841),
        ("SP4[1,1]", "SA", "u2", 8112.1960549, -16915.6292256),
        ("SP4[1,1]", "SA", "u3", 8324.3161113, -16687.6836813),
        ("SP4[1,1]", "SA", "u4", 8513.1958977, -15879.3088463),
        ("SP4[1,1]", "SA", "fit0", 7328.3025843, -17252.7817568),
        ("SP4[1,1]", "SA", "fit1", 8513.1958977, -15879.3088463),
        ("SP4[1,1]", "SB", "u0", 7218.1883902, -18000.9409814),
        ("SP4[1,1]", "SB", "u1", 7338.1070732, -17497.6503638),
        ("SP4[1,1]", "SB", "u2", 6989.9423448, -17149.1151433),
        ("SP4[1,1]", "SB", "u3", 6856.1020281, -17600.4495163),
        ("SP4[1,1]", "SB", "u4", 7218.1883902, -18000.9409814),
        ("SP4[1,1]", "SB", "area", 339468.75, 0.0),
        ("SP4[1,1]", "SC", "u0", 6871.121993, -16319.301223),
        ("SP4[1,1]", "SC", "u1", 6589.9383525, -16042.6502511),
        ("SP4[1,1]", "SC", "u2", 6484.7516625, -16422.828841),
        ("SP4[1,1]", "SC", "u3", 6765.9353031, -16699.4798129),
        ("SP4[1,1]", "SC", "u4", 6871.121993, -16319.301223),
        ("SP4[1,1]", "SC", "area", 213628.3004, 0.0),
        ("SP4[1,1]", "SD", "u0", 7749.049344, -15732.0673969),
        ("SP4[1,1]", "SD", "u1", 7933.3832267, -15550.6775689),
        ("SP4[1,1]", "SD", "u2", 7880.5327064, -15256.8441595),
        ("SP4[1,1]", "SD", "u3", 7764.0890318, -15112.0481974),
        ("SP4[1,1]", "SD", "u4", 7757.6434513, -15377.7707115),
        ("SP4[1,1]", "SE", "u0", 8786.2997816, -17478.1019125),
        ("SP4[1,1]", "SE", "u1", 8965.7994789, -17496.0039701),
        ("SP4[1,1]", "SE", "u2", 9096.0572092, -17813.0954178),
        ("SP4[1,1]", "SE", "u3", 9051.7458682, -18094.4639366),
        ("SP4[1,1]", "SE", "u4", 8865.7041497, -18160.8133789),
        ("SP4[1,1]", "SF", "u0", 6932.3094453, -15774.9152426),
        ("SP4[1,1]", "SF", "u1", 7045.5738672, -15618.0683239),
        ("SP4[1,1]", "SF", "u2", 7200.0875744, -15615.1658338),
        ("SP4[1,1]", "SF", "u3", 7354.6012815, -15612.2633437),
        ("SP4[1,1]", "SF", "u4", 7467.8657034, -15455.416425),
        ("SP5", "SA", "u0", -6944.101496, 9017.5601041),
        ("SP5", "SA", "u1", -7627.7520919, 9237.1102442),
        ("SP5", "SA", "u2", -8013.9144311, 9272.1997186),
        ("SP5", "SA", "u3", -8336.5639864, 9417.9413691),
        ("SP5", "SA", "u4", -8770.7065985, 9887.9702372),
        ("SP5", "SA", "fit0", -6944.101496, 9017.5601041),
        ("SP5", "SA", "fit1", -8770.7065985, 9887.9702372),
        ("SP5", "SB", "u0", -6623.8421777, 8587.9204656),
        ("SP5", "SB", "u1", -6897.0653627, 8880.7514342),
        ("SP5", "SB", "u2", -6542.7701847, 9047.7025853),
        ("SP5", "SB", "u3", -6264.6020965, 8782.9155562),
        ("SP5", "SB", "u4", -6623.8421777, 8587.9204656),
        ("SP5", "SB", "area", 233634.375, 0.0),
        ("SP5", "SC", "u0", -6594.2814643, 9504.2077645),
        ("SP5", "SC", "u1", -6306.9747766, 9636.3246339),
        ("SP5", "SC", "u2", -6082.1814328, 9413.9107121),
        ("SP5", "SC", "u3", -6369.4881205, 9281.7938428),
        ("SP5", "SC", "u4", -6594.2814643, 9504.2077645),
        ("SP5", "SC", "area", 147026.5362, 0.0),
        ("SP5", "SD", "u0", -7843.2748713, 9907.215791),
        ("SP5", "SD", "u1", -8119.609887, 10024.4824063),
        ("SP5", "SD", "u2", -8124.266551, 10185.2331932),
        ("SP5", "SD", "u3", -8012.6194591, 10256.9351937),
        ("SP5", "SD", "u4", -7940.0432072, 10107.0554497),
        ("SP5", "SE", "u0", -8727.1382785, 9012.0982137),
        ("SP5", "SE", "u1", -8949.0411054, 9016.955021),
        ("SP5", "SE", "u2", -9036.3087183, 8849.5658656),
        ("SP5", "SE", "u3", -8912.2106924, 8687.7455554),
        ("SP5", "SE", "u4", -8661.6266146, 8634.9931595),
        ("SP5", "SF", "u0", -6803.4464721, 9815.254384),
        ("SP5", "SF", "u1", -6984.2511175, 9912.8205302),
        ("SP5", "SF", "u2", -7179.7073278, 9927.2935222),
        ("SP5", "SF", "u3", -7375.1635382, 9941.7665142),
        ("SP5", "SF", "u4", -7555.9681835, 10039.3326604),
        ("SP6", "SA", "u0", -30058.7170312, -5987.6585962),
        ("SP6", "SA", "u1", -29518.5152917, -5592.3192587),
        ("SP6", "SA", "u2", -29176.9520564, -5480.8587495),
        ("SP6", "SA", "u3", -28939.2600543, -5241.2937248),
        ("SP6", "SA", "u4", -28731.648163, -4574.4041184),
        ("SP6", "SA", "fit0", -30058.7170312, -5987.6585962),
        ("SP6", "SA", "fit1", -28731.648163, -4574.4041184),
        ("SP6", "SB", "u0", -30177.9048863, -6583.8919861),
        ("SP6", "SB", "u1", -30046.0269845, -6167.9361541),
        ("SP6", "SB", "u2", -30440.9847542, -6019.7153887),
        ("SP6", "SB", "u3", -30588.9089431, -6401.2598469),
        ("SP6", "SB", "u4", -30177.9048863, -6583.8919861),
        ("SP6", "SB", "area", 287550.0, 0.0),
        ("SP6", "SC", "u0", -30580.5160485, -5436.5453724),
        ("SP6", "SC", "u1", -30899.4583002, -5320.4598863),
        ("SP6", "SC", "u2", -31015.5437863, -5639.402138),
        ("SP6", "SC", "u3", -30696.6015346, -5755.4876241),
        ("SP6", "SC", "u4", -30580.5160485, -5436.5453724),
        ("SP6", "SC", "area", 180955.7368, 0.0),
        ("SP6", "SD", "u0", -29594.3750869, -4711.8895894),
        ("SP6", "SD", "u1", -29387.707628, -4516.2149579),
        ("SP6", "SD", "u2", -29449.2682293, -4313.2117748),
        ("SP6", "SD", "u3", -29581.5501216, -4242.4904839),
        ("SP6", "SD", "u4", -29587.0465353, -4443.6615291),
        ("SP6", "SE", "u0", -28412.9987463, -5683.6662828),
        ("SP6", "SE", "u1", -28210.4535976, -5638.8699352),
        ("SP6", "SE", "u2", -28061.444056, -5834.1963453),
        ("SP6", "SE", "u3", -28109.5381558, -6059.368685),
        ("SP6", "SE", "u4", -28318.8989151, -6169.408212),
        ("SP6", "SF", "u0", -30515.1446039, -5008.8462862),
        ("SP6", "SF", "u1", -30388.4600273, -4854.6059525),
        ("SP6", "SF", "u2", -30214.2308963, -4802.3252448),
        ("SP6", "SF", "u3", -30040.0017652, -4750.0445371),
        ("SP6", "SF", "u4", -29913.3171886, -4595.8042033),
        ("SMS", "SMS", "u0", 100.0, 100.0),
        ("SMS", "SMS", "u1", 181.25, 75.0),
        ("SMS", "SMS", "u2", 225.0, 100.0),
        ("SMS", "SMS", "u3", 218.75, 162.5),
        ("SMS", "SMS", "u4", 150.0, 250.0),
    };

    public static void Run(Action<bool, string, string> check, string fixtures)
    {
        void C(bool condition, string name, string detail = "") => check(condition, "spline " + name, detail);
        var project = Guid.Parse("8b1d2e4f-3a5c-4e6d-9f70-1a2b3c4d5e6f");
        var line01 = new double[] { 0, 0, 1, 1 };

        // ---------- reader: ENTITIES and BLOCKS, provenance, model JSON, WCS points under any normal ----------
        try
        {
            var d = Read(Spline("S1", "ROOMS", 2, 8, P(100, 100, 200, 50, 250, 150, 150, 250), new double[] { 0, 0, 0, 1, 2, 2, 2 }, extra: "67 1|60 1|210 0|220 0|230 -1") + Line("L1"));
            var shapes = Shapes(d.Entities);
            var s = shapes.Count == 1 ? shapes[0] : null;
            C(Handles(d.Entities) == "S1,L1" && d.Warnings.Count == 0 && d.Unsupported.Count == 0 && s is { Degree: 2, Closed: false, Periodic: false } && s.Knots.SequenceEqual(new double[] { 0, 0, 0, 1, 2, 2, 2 })
                && s.Control.SequenceEqual(new[] { (100.0, 100.0), (200.0, 50.0), (250.0, 150.0), (150.0, 250.0) }) && s.Weights.Length == 0 && s.Fit.Length == 0,
                "a SPLINE keeps its degree, knots as written and WCS control points (a -Z normal does not move them)", State(d) + " " + string.Join(";", shapes));
            var p = d.Entities.Count > 0 ? d.Entities[0].Provenance : null;
            C(p is { SourceFile: "spline.dxf", Handle: "S1", Layer: "ROOMS", EntityType: "SPLINE", Line: 15, PaperSpace: true, Invisible: true, Reason: null, InsertPath.Count: 0 }, "provenance of the SPLINE record", p?.ToString() ?? "null");
            var json = DxfJson.Serialize(d);
            C(json.Contains("\"kind\":\"spline\",\"degree\":2,\"closed\":false,\"periodic\":false,\"knots\":[0,0,0,1,2,2,2],\"control_points\":[[100,100],[200,50],[250,150],[150,250]]}", StringComparison.Ordinal),
                "model JSON: kind spline with degree, closed, periodic, knots and control_points (weights and fit_points only when present)", json);
            var blocks = Read(Line("L"), G("0 BLOCK|5 B0|8 0|2 CURVES|70 0|10 0|20 0|30 0")
                + Spline("S2", "0", 2, 13, Circle(0, 0, 100), CircleKnots, CircleWeights, fit: P(100, 0, -100, 0))
                + Spline("S3", "0", 3, 11, P(0, 0, 100, 0, 100, 100, 0, 100, 0, 0, 100, 0, 100, 100), Enumerable.Range(0, 11).Select(k => (double)k).ToArray())
                + Spline("S4", "0", 1, 8, new[] { (0.0, 0.0, 5.0), (10.0, 0.0, 5.0) }, line01)
                + G("0 ENDBLK|5 B1|8 0"));
            var inBlock = blocks.Blocks.Count == 1 ? Shapes(blocks.Blocks[0].Entities) : new List<Shape>();
            C(inBlock.Count == 3 && inBlock[0] is { Handle: "S2", Type: "SPLINE", Closed: true, Periodic: false, Degree: 2 } && inBlock[0].Weights.SequenceEqual(CircleWeights) && inBlock[0].Fit.SequenceEqual(new[] { (100.0, 0.0), (-100.0, 0.0) })
                && inBlock[1] is { Handle: "S3", Closed: true, Periodic: true, Degree: 3 } && inBlock[2] is { Handle: "S4", Degree: 1 } && blocks.Warnings.Count == 0 && blocks.Unsupported.Count == 0,
                "SPLINEs in a BLOCK are read with the block: closed and periodic flags, weights, fit points, a plane at z 5", State(blocks) + " " + string.Join(";", inBlock));
            var rational = DxfJson.Serialize(blocks);
            C(rational.Contains("\"control_points\":[[100,0],[100,100],[0,100],[-100,100],[-100,0],[-100,-100],[0,-100],[100,-100],[100,0]],\"weights\":[1," + F(HalfRoot) + ",1,", StringComparison.Ordinal)
                && rational.Contains("],\"fit_points\":[[100,0],[-100,0]]}", StringComparison.Ordinal), "model JSON: weights and fit_points follow control_points when present", rational);
        }
        catch (Exception error) { C(false, "reader unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- placed through INSERT and MINSERT by control points: ezdxf 1.4.2 within 1e-6 ----------
        try
        {
            var drawing = DxfReader.Parse(new UTF8Encoding(false).GetBytes(SplineDrawing()), "spline-ezdxf.dxf");
            var x = drawing.Explode();
            C(drawing.Warnings.Count == 0 && x.Warnings.Count == 0 && drawing.Unsupported.Count == 0,
                "ezdxf drawing: no reader or explode warning, nothing unsupported", State(drawing) + " explode " + string.Join(",", x.Warnings.Select(w => w.Code)));
            var shapes = Shapes(x.Entities);
            var paths = string.Join(" ", shapes.Where(s => s.Handle == "SA").Select(s => s.Path + ":" + s.Layer + ":" + s.Type));
            C(shapes.Count == 6 * 9 + 1 && paths == "SP1:ROOMS:SPLINE SP2:ROOMS:SPLINE SP3:ROOMS:SPLINE SP4[0,0]:ROOMS:SPLINE SP4[0,1]:ROOMS:SPLINE SP4[1,0]:ROOMS:SPLINE SP4[1,1]:ROOMS:SPLINE SP5:ROOMS:SPLINE SP6:ROOMS:SPLINE"
                && Kinds(x.Entities).Split(',').All(k => k == "spline"),
                "every block spline is placed once per INSERT and MINSERT cell as a spline (never tessellated), on the insert's layer, with its insert path", I(shapes.Count) + " " + paths + " kinds " + Kinds(x.Entities));
            var sb = shapes.FirstOrDefault(s => s.Handle == "SB" && s.Path == "SP2");
            C(sb is { Degree: 3, Closed: true, Periodic: true } && sb.Knots.SequenceEqual(Enumerable.Range(0, 12).Select(k => (double)k)) && sb.Control.Length == 8,
                "a placed spline keeps its degree, flags and knots; only its control points move", sb?.ToString() ?? "missing");
            var checkedRows = 0;
            foreach (var group in SplinePoints.Where(r => r.Label != "area").GroupBy(r => (r.Path, r.Handle)))
            {
                var (path, handle) = group.Key;
                var found = shapes.Where(s => s.Handle == handle && s.Path == (handle == "SMS" ? "" : path)).ToList();
                var name = "ezdxf: " + path + " " + handle;
                if (found.Count != 1)
                {
                    C(false, name + " equals ezdxf 1.4.2 within 1e-6", "found " + I(found.Count) + " splines");
                    continue;
                }
                var shape = found[0];
                var got = new Dictionary<string, (double X, double Y)>(StringComparer.Ordinal);
                for (var j = 0; j <= 4; j++) got["u" + I(j)] = shape.At(shape.Lo + (shape.Hi - shape.Lo) * j / 4);
                for (var j = 0; j < shape.Fit.Length; j++) got["fit" + I(j)] = shape.Fit[j];
                var worst = 0.0;
                foreach (var (_, _, label, ex, ey) in group)
                {
                    worst = got.TryGetValue(label, out var point) ? Math.Max(worst, Math.Max(Math.Abs(point.X - ex), Math.Abs(point.Y - ey))) : double.PositiveInfinity;
                    checkedRows++;
                }
                C(worst <= Eps && got.Count == group.Count(), name + " equals ezdxf 1.4.2 within 1e-6",
                    shape + " " + string.Join(" ", got.Select(kv => kv.Key + "=(" + F(kv.Value.X) + "," + F(kv.Value.Y) + ")")) + " max error " + F(worst));
            }
            var areaRows = SplinePoints.Where(r => r.Label == "area").ToList();
            C(checkedRows + areaRows.Count == SplinePoints.Length && SplinePoints.Length == 311 && areaRows.Count == 18, "every SplinePoints row is checked", I(checkedRows) + " + " + I(areaRows.Count));

            // Closed splines are cad-brief regions (with IncludeBlockRegions): the area of the flattening is within the
            // tolerance (1e-5 of the control points' extent) times the perimeter of ezdxf's area of the curve.
            var brief = BriefExtract.FromDxf(drawing, new BriefExtractOptions { IncludeBlockRegions = true, MinRegionAreaSquareMetres = 0 });
            var regions = brief.Uncertainties.Where(u => u.Code == "unlabelled-region").ToList();
            var open = brief.Uncertainties.Where(u => u.Code == "spline-open").ToList();
            C(regions.Count == 18 && regions.All(u => u.Sources.Single().EntityType == "SPLINE" && u.Sources.Single().Handle is "SB" or "SC") && open.Count == 37,
                "the 18 placed closed splines are regions; the 37 open ones on a region layer are reported spline-open", string.Join(";", brief.Uncertainties.GroupBy(u => u.Code).Select(g => g.Key + " " + I(g.Count()))));
            foreach (var row in areaRows)
            {
                var region = regions.Where(u => u.Sources.Single().Handle == row.Handle && string.Join(">", u.Sources.Single().InsertPath) == row.Path).ToList();
                var shape = shapes.SingleOrDefault(s => s.Handle == row.Handle && s.Path == row.Path);
                if (region.Count != 1 || shape is null || region[0].ValueSquareMetres is not { } m2)
                {
                    C(false, "area " + row.Path + " " + row.Handle + " within the flattening tolerance of ezdxf", "regions " + I(region.Count));
                    continue;
                }
                var bound = FlatteningTolerance * shape.Extent * shape.Length;
                var error = Math.Abs(m2 * 1e6 - row.X);
                C(error <= bound && bound < 1e-3 * row.X, "area " + row.Path + " " + row.Handle + " within the flattening tolerance of ezdxf",
                    "area " + F(m2 * 1e6) + " mm2, ezdxf " + F(row.X) + ", error " + F(error) + ", bound " + F(bound));
            }
            var plain = BriefExtract.FromDxf(drawing, new BriefExtractOptions { MinRegionAreaSquareMetres = 0 });
            C(plain.Uncertainties.Count(u => u.Code == "unlabelled-region") == 0 && plain.Uncertainties.Count(u => u.Code == "spline-open") == 1,
                "without IncludeBlockRegions block splines are neither regions nor reported; the model-space open spline is", string.Join(",", plain.Uncertainties.Select(u => u.Code)));
        }
        catch (Exception error) { C(false, "ezdxf unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- cad-brief rooms: closed planar splines, open ones, the flattening limit ----------
        try
        {
            var room = Read(Spline("R1", "ROOMS", 2, 13, Circle(0, 0, 2000), CircleKnots, CircleWeights) + G("0 TEXT|5 T1|8 T|10 500|20 200|40 200|1 Dormitorio"));
            var brief = BriefExtract.FromDxf(room, new BriefExtractOptions { RegionLayers = new[] { "ROOMS" } });
            var bound = FlatteningTolerance * 4000 * 2 * Math.PI * 2000 * 1e-6;
            C(brief.Rooms.Count == 1 && brief.Rooms[0].Region is { Handle: "R1", EntityType: "SPLINE", Layer: "ROOMS" } && brief.Rooms[0].RegionAreaSquareMetres is { } area && area < 4 * Math.PI && 4 * Math.PI - area <= bound
                && Math.Abs(brief.Rooms[0].Region!.At.X) <= 1e-6 && Math.Abs(brief.Rooms[0].Region!.At.Y) <= 1e-6,
                "a closed rational circle spline of radius 2 m around a label is its region, its area within the stated bound below 4 pi m2", string.Join(";", brief.Rooms.Select(r => r.Region + " " + r.RegionAreaSquareMetres)) + " bound " + F(bound) + " " + string.Join(",", brief.Uncertainties.Select(u => u.Code)));
            // Not flagged closed, but its ends meet: a region too.
            var ends = BriefExtract.FromDxf(Read(Spline("R2", "ROOMS", 2, 12, Circle(0, 0, 2000), CircleKnots, CircleWeights) + G("0 TEXT|5 T2|8 T|10 0|20 0|40 200|1 Cocina")));
            C(ends.Rooms.Count == 1 && ends.Rooms[0].Region is { Handle: "R2" } && ends.Rooms[0].RegionAreaSquareMetres is { } a2 && Math.Abs(a2 - 4 * Math.PI) <= bound,
                "a spline whose ends meet is a region without the closed flag", string.Join(";", ends.Rooms.Select(r => r.Region + " " + r.RegionAreaSquareMetres)));
            var open = Read(Spline("R5", "ROOMS", 3, 8, P(0, 0, 3000, 4000, 6000, -1000, 8000, 2000), new double[] { 0, 0, 0, 0, 1, 1, 1, 1 })
                + Spline("R6", "OTHER", 3, 8, P(0, 0, 3000, 4000, 6000, -1000, 8000, 2000), new double[] { 0, 0, 0, 0, 1, 1, 1, 1 }) + G("0 TEXT|5 T1|8 T|10 500|20 200|40 200|1 Dormitorio"));
            var openBrief = BriefExtract.FromDxf(open, new BriefExtractOptions { RegionLayers = new[] { "ROOMS" } });
            var report = openBrief.Uncertainties.Where(u => u.Code == "spline-open").ToList();
            C(openBrief.Rooms.Count == 1 && openBrief.Rooms[0].Region is null && report.Count == 1 && report[0].Sources.Count == 1 && report[0].Sources[0] is { Handle: "R5", EntityType: "SPLINE", Layer: "ROOMS" }
                && Math.Abs(report[0].Sources[0].At.X) <= 1e-9 && Math.Abs(report[0].Sources[0].At.Y) <= 1e-9,
                "an open spline on a region layer is reported spline-open at its start and is not a region", string.Join(",", openBrief.Uncertainties.Select(u => u.Code)) + " " + string.Join(";", report.Select(u => u.Message + " " + u.Sources[0])));
            // A degree-1 closed spline of 5000 control points needs 4 chords per knot span: 19997 points, over 16384. P6-99:
            // its last control point repeats the first, so its drawn ends meet (the closed flag alone no longer closes it).
            var many = new (double X, double Y, double Z)[5000];
            for (var k = 0; k < many.Length; k++) many[k] = (3000 * Math.Cos(2 * Math.PI * k / (many.Length - 1)), 3000 * Math.Sin(2 * Math.PI * k / (many.Length - 1)), 0);
            many[^1] = many[0];
            var knots = new double[5002];
            for (var k = 1; k < knots.Length - 1; k++) knots[k] = k - 1;
            knots[^1] = 4999;
            var dense = BriefExtract.FromDxf(Read(Spline("R7", "ROOMS", 1, 9, many, knots) + Spline("R8", "ROOMS", 2, 13, Circle(10000, 0, 2000), CircleKnots, CircleWeights) + G("0 TEXT|5 T3|8 T|10 0|20 0|40 200|1 Cocina")));
            var limit = dense.Uncertainties.Where(u => u.Code == "spline-flattening-limit").ToList();
            C(limit.Count == 1 && limit[0].Sources.Single().Handle == "R7" && dense.Rooms.Count == 1 && dense.Rooms[0].Region is null && dense.Uncertainties.Count(u => u.Code == "unlabelled-region") == 1,
                "a spline needing more than 16384 flattening points is reported spline-flattening-limit and is not a region; the next spline still is", string.Join(",", dense.Uncertainties.Select(u => u.Code + " " + u.Message)));
        }
        catch (Exception error) { C(false, "brief unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- P6-99: the flattening bound at quarter points, mid-curve overflow, closed flag with far ends ----------
        try
        {
            // One cubic span over [0, 4] with x = 3000 t and y = 300 t (t - 1/2) (t - 1): its first chord [0, 1] is an S
            // symmetric about t = 1/2, whose curve point lies on the chord while the quarter points are 14.06 off it. The
            // parameter of a flattening point is its x / 3000.
            var s = Read(Spline("Q1", "ROOMS", 3, 8, P(0, 0, 4000, 200, 8000, -2000, 12000, 12600), new double[] { 0, 0, 0, 0, 4, 4, 4, 4 })).Entities.OfType<DxfSpline>().Single();
            var distance = FlatteningTolerance * s.Extent;
            var flat = s.Flatten(distance, 16_384);
            var worst = 0.0;
            var at = "";
            if (flat is not null)
            {
                for (var k = 1; k < flat.Count; k++)
                {
                    var (a, b) = (flat[k - 1], flat[k]);
                    double t0 = a.X / 3000, t1 = b.X / 3000;
                    var chord = b - a;
                    foreach (var f in new[] { 0.25, 0.5, 0.75 })
                    {
                        var off = s.PointAt(t0 + (t1 - t0) * f) - a;
                        var deviation = Math.Abs(off.X * chord.Y - off.Y * chord.X) / chord.Length;
                        if (deviation > worst) (worst, at) = (deviation, F(t0) + ".." + F(t1) + " at " + F(f));
                    }
                }
            }
            C(flat is not null && worst <= distance && Math.Abs(s.PointAt(0.25).Y - 14.0625) <= 1e-9,
                "P6-99: an S-shaped span whose midpoint is on its chord is flattened within 1e-5 of the extent at the quarter points of every chord",
                "points " + I(flat?.Count ?? -1) + " worst " + F(worst) + " on " + at + " distance " + F(distance));

            // The stated bound holds for any degree: 65 curve points per chord (both ends and 63 between) are within the
            // distance of the chord segment (a relative 1e-9 more for rounding), for the S cubic and for one degree-11
            // span over [0, 4] with x = 3000 t and y = 10 (t - r) over r in {0, .25, .5, .75, 1, 1.5, ..., 4}, whose chord
            // deviations vanish at 1/4, 1/2 and 3/4 of its first chords (review finding of P6-99).
            static string Dense(DxfSpline spline)
            {
                var distance = FlatteningTolerance * spline.Extent;
                var flat = spline.Flatten(distance, 16_384, out var failure);
                if (flat is null) return "null " + (failure ?? "-");
                var worst = 0.0;
                var at = "";
                for (var k = 1; k < flat.Count; k++)
                {
                    var (a, b) = (flat[k - 1], flat[k]);
                    double t0 = a.X / 3000, t1 = b.X / 3000;
                    var chord = b - a;
                    var squared = chord.X * chord.X + chord.Y * chord.Y;
                    for (var j = 0; j <= 64; j++)
                    {
                        var off = spline.PointAt(t0 + (t1 - t0) * j / 64) - a;
                        var along = squared > 0 ? Math.Clamp((off.X * chord.X + off.Y * chord.Y) / squared, 0, 1) : 0;
                        var gap = (off - new Point2(chord.X * along, chord.Y * along)).Length;
                        if (gap > worst) (worst, at) = (gap, F(t0) + ".." + F(t1) + " at " + I(j) + "/64");
                    }
                }
                return worst <= distance * (1 + 1e-9) ? "ok" : "points " + I(flat.Count) + " worst " + F(worst) + " on " + at + " distance " + F(distance);
            }
            var y11 = new[] { 0, 107.386, -710.386, 2820.636, -8043.470, 17278.782, -28195.146, 34679.106, -31364.636, 19600.568, -6980.114, 0 };
            var c11 = Enumerable.Range(0, 12).Select(k => (12000.0 * k / 11, y11[k], 0.0)).ToArray();
            var s11 = Read(Spline("Q11", "ROOMS", 11, 8, c11, Enumerable.Repeat(0.0, 12).Concat(Enumerable.Repeat(4.0, 12)).ToArray())).Entities.OfType<DxfSpline>().Single();
            var dense3 = Dense(s);
            var dense11 = Dense(s11);
            C(dense3 == "ok" && dense11 == "ok" && Math.Abs(s11.PointAt(0.1).Y - 8.6166) <= 1e-3,
                "P6-99: every curve point of a chord lies within 1e-5 of the extent of the chord segment (65 samples per chord), for a cubic S and a degree-11 span",
                "cubic " + dense3 + " / degree 11 " + dense11 + " y(0.1) " + F(s11.PointAt(0.1).Y));

            // A rational quadratic with weights 1e12, 1e12, 1e-12 turns within less than 2^-12 of its span: after 10 halvings
            // a chord still strays farther than the distance, so it is reported spline-flattening-limit, never kept.
            var turn = Read(Spline("Q3", "ROOMS", 2, 12, P(0, 0, 1000, 0, 1000, 1000), new double[] { 0, 0, 0, 1, 1, 1 }, new[] { 1e12, 1e12, 1e-12 })).Entities.OfType<DxfSpline>().Single();
            var turned = turn.Flatten(FlatteningTolerance * turn.Extent, 16_384, out var turnFailure);
            C(turned is null && turnFailure == "spline-flattening-limit",
                "P6-99: a chord that still strays from the curve after the last halving gives spline-flattening-limit",
                (turned is null ? "null" : I(turned.Count) + " points") + " " + (turnFailure ?? "-"));

            // A closed rational spline whose ends and control points are finite but whose middle control point times its
            // weight overflows: every curve point of the middle spans is not finite. It is reported and its points do not
            // count towards MaxRegionVertices, so the 4-vertex room after it is still read.
            var overflow = Spline("X1", "ROOMS", 1, 13, P(0, 0, 1000, 0, 1e300, 500, 0, 1000, 0, 0), new double[] { 0, 0, 1, 2, 3, 4, 4 }, new double[] { 1, 1, 1e10, 1, 1 });
            var square = G("0 LWPOLYLINE|5 Q2|8 ROOMS|90 4|70 1|10 10000|20 0|10 14000|20 0|10 14000|20 4000|10 10000|20 4000") + G("0 TEXT|5 T4|8 T|10 12000|20 2000|40 200|1 Cocina");
            var od = Read(overflow + square);
            var ob = BriefExtract.FromDxf(od, new BriefExtractOptions { RegionLayers = new[] { "ROOMS" }, MaxRegionVertices = 4 });
            var bad = ob.Uncertainties.Where(u => u.Code is "spline-non-finite" or "spline-flattening-limit").ToList();
            C(Handles(od.Entities) == "X1,Q2,T4" && bad.Count == 1 && bad[0].Sources.Single() is { Handle: "X1", EntityType: "SPLINE" } && !ob.Uncertainties.Any(u => u.Code == "region-limit")
                && ob.Rooms.Count == 1 && ob.Rooms[0].Region is { Handle: "Q2" },
                "P6-99: a spline with finite ends whose mid-curve points overflow is reported spline-non-finite and adds nothing to the region vertex count",
                State(od) + " / " + string.Join(";", ob.Uncertainties.Select(u => u.Code + " " + string.Join(",", u.Sources.Select(x => x.Handle)))) + " rooms " + string.Join(";", ob.Rooms.Select(r => r.Region?.Handle ?? "-")));
            var obDefault = BriefExtract.FromDxf(Read(overflow + G("0 TEXT|5 T5|8 T|10 500|20 300|40 200|1 Cocina")), new BriefExtractOptions { RegionLayers = new[] { "ROOMS" } });
            C(obDefault.Uncertainties.Count(u => u.Code is "spline-non-finite" or "spline-flattening-limit") == 1,
                "P6-99: that spline is never dropped silently", string.Join(",", obDefault.Uncertainties.Select(u => u.Code)));

            // The closed flag on a spline whose drawn ends are 2000 apart: a typed report at its start, never a region
            // closed by an undrawn straight line. A flagged spline whose ends meet is still a region.
            var horseshoe = Read(Spline("U1", "ROOMS", 2, 9, P(0, 0, 2000, 0, 2000, 2000, 0, 2000), new double[] { 0, 0, 0, 1, 2, 2, 2 }) + G("0 TEXT|5 T6|8 T|10 1000|20 1000|40 200|1 Dormitorio"));
            var hb = BriefExtract.FromDxf(horseshoe, new BriefExtractOptions { RegionLayers = new[] { "ROOMS" } });
            var apart = hb.Uncertainties.Where(u => u.Code == "spline-ends-apart").ToList();
            C(hb.Rooms.Count == 1 && hb.Rooms[0].Region is null && apart.Count == 1 && apart[0].Sources.Single() is { Handle: "U1", EntityType: "SPLINE" }
                && Math.Abs(apart[0].Sources[0].At.X) <= 1e-9 && Math.Abs(apart[0].Sources[0].At.Y) <= 1e-9 && !hb.Uncertainties.Any(u => u.Code == "unlabelled-region"),
                "P6-99: a spline with the closed flag whose drawn ends are farther apart than the closing tolerance is reported spline-ends-apart at its start and is not a region",
                string.Join(";", hb.Uncertainties.Select(u => u.Code + " " + u.Message)) + " rooms " + string.Join(";", hb.Rooms.Select(r => r.Region?.Handle ?? "-")));
        }
        catch (Exception error) { C(false, "P6-99 unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- P6-100: knot jumps (interior knot of multiplicity p + 1) and region areas that overflow ----------
        try
        {
            // A degree-1 closed spline over knots 0 0 1 2 2 3 4 4: the knot 2 has multiplicity 2 = p + 1, so the curve ends
            // its second span at control point 2 and starts its third at control point 3. Its ends meet at (0, 0).
            static string Jump(string handle, double x3, double y3) =>
                Spline(handle, "ROOMS", 1, 9, P(0, 0, 2000, 0, 2000, 2000, x3, y3, 0, 2000, 0, 0), new double[] { 0, 0, 1, 2, 2, 3, 4, 4 });
            var label = G("0 TEXT|5 T7|8 T|10 1000|20 1000|40 200|1 Dormitorio");
            // A jump of 100 sideways (a chord that never flattens) and one of 100 along the next span (a chord that would
            // flatten over the jump): both are spline-discontinuous at the spline's start, never a region nor a flattening limit.
            foreach (var (handle, x3, y3) in new[] { ("J1", 2100.0, 2000.0), ("J2", 2000.0, 2100.0) })
            {
                var d = Read(Jump(handle, x3, y3) + label);
                var s = d.Entities.OfType<DxfSpline>().Single();
                var flat = s.Flatten(FlatteningTolerance * s.Extent, 16_384, out var failure);
                var b = BriefExtract.FromDxf(d, new BriefExtractOptions { RegionLayers = new[] { "ROOMS" } });
                var jump = b.Uncertainties.Where(u => u.Code == "spline-discontinuous").ToList();
                C(flat is null && failure == "spline-discontinuous" && s.IsClosedCurve
                    && jump.Count == 1 && jump[0].Sources.Single() is { Handle: var h, EntityType: "SPLINE" } && h == handle && Math.Abs(jump[0].Sources[0].At.X) <= 1e-9 && Math.Abs(jump[0].Sources[0].At.Y) <= 1e-9
                    && !b.Uncertainties.Any(u => u.Code is "spline-flattening-limit" or "unlabelled-region") && b.Rooms.Count == 1 && b.Rooms[0].Region is null,
                    "P6-100: a closed spline whose curve jumps " + F(x3 - 2000 + y3 - 2000) + " at a knot of multiplicity p + 1 is reported spline-discontinuous at its start and is not a region (" + handle + ")",
                    (flat is null ? "null" : I(flat.Count) + " points") + " " + (failure ?? "-") + " / " + string.Join(";", b.Uncertainties.Select(u => u.Code + " " + string.Join(",", u.Sources.Select(x => x.Handle + "@" + x.At)))) + " rooms " + string.Join(";", b.Rooms.Select(r => r.Region?.Handle ?? "-")));
            }
            // Pieces that meet (control points 2 and 3 equal), or are closer than the flattening distance (0.01 < 0.021),
            // still bound the 2 m x 2 m room, its area within the flattening distance times the perimeter.
            foreach (var (handle, x3, y3) in new[] { ("J3", 2000.0, 2000.0), ("J4", 2000.01, 2000.0) })
            {
                var d = Read(Jump(handle, x3, y3) + label);
                var s = d.Entities.OfType<DxfSpline>().Single();
                var flat = s.Flatten(FlatteningTolerance * s.Extent, 16_384, out var failure);
                var b = BriefExtract.FromDxf(d, new BriefExtractOptions { RegionLayers = new[] { "ROOMS" } });
                C(flat is not null && failure is null && b.Rooms.Count == 1 && b.Rooms[0].Region is { Handle: var h } && h == handle && b.Rooms[0].RegionAreaSquareMetres is { } m2 && Math.Abs(m2 - 4) <= FlatteningTolerance * s.Extent * 8000 * 1e-6
                    && !b.Uncertainties.Any(u => u.Code is "spline-discontinuous" or "spline-flattening-limit"),
                    "P6-100: a spline whose pieces meet within the flattening distance at a knot of multiplicity p + 1 stays a region (" + handle + ")",
                    (flat is null ? "null" : I(flat.Count) + " points") + " " + (failure ?? "-") + " / " + string.Join(";", b.Uncertainties.Select(u => u.Code)) + " rooms " + string.Join(";", b.Rooms.Select(r => (r.Region?.Handle ?? "-") + " " + r.RegionAreaSquareMetres)));
            }
            // A rational quadratic with an interior knot of multiplicity 3 whose pieces are 50 apart: discontinuous too.
            var q = Read(Spline("J5", "ROOMS", 2, 13, P(0, 0, 1000, 0, 1000, 1000, 1000, 1050, 0, 1000, 0, 0), new double[] { 0, 0, 0, 1, 1, 1, 2, 2, 2 }, new double[] { 1, 2, 1, 1, 2, 1 })).Entities.OfType<DxfSpline>().Single();
            var qFlat = q.Flatten(FlatteningTolerance * q.Extent, 16_384, out var qFailure);
            C(qFlat is null && qFailure == "spline-discontinuous", "P6-100: a rational quadratic that jumps 50 at a knot of multiplicity 3 gives spline-discontinuous", (qFlat is null ? "null" : I(qFlat.Count) + " points") + " " + (qFailure ?? "-"));

            // Finite but huge coordinates: the square at +-1e154 has an area of 4e308 drawing units, which is not a finite
            // number (its flattening chords, 5e153 long, still square to finite numbers). It is reported region-area-non-finite at its first vertex and its vertices do not count towards
            // MaxRegionVertices, so the room after it is still read, with a scale (millimetres) and without one.
            static DxfDrawing Bare(string entities) => DxfReader.Parse(G("0 SECTION|2 ENTITIES") + entities + G("0 ENDSEC|0 EOF"), "spline.dxf");
            var room = G("0 LWPOLYLINE|5 Q2|8 ROOMS|90 4|70 1|10 10000|20 0|10 14000|20 0|10 14000|20 4000|10 10000|20 4000") + G("0 TEXT|5 T8|8 T|10 12000|20 2000|40 200|1 Cocina");
            var hugeSquare = G("0 LWPOLYLINE|5 P1|8 ROOMS|90 4|70 1|10 -1e154|20 -1e154|10 1e154|20 -1e154|10 1e154|20 1e154|10 -1e154|20 1e154");
            var hugeSpline = Spline("P2", "ROOMS", 1, 9, P(-1e154, -1e154, 1e154, -1e154, 1e154, 1e154, -1e154, 1e154, -1e154, -1e154), new double[] { 0, 0, 1, 2, 3, 4, 4 });
            foreach (var (name, entities, type, vertices) in new[] { ("polyline", hugeSquare, "LWPOLYLINE", 4), ("spline", hugeSpline, "SPLINE", 17) })
            {
                foreach (var scaled in new[] { true, false })
                {
                    var d = scaled ? Read(entities + room) : Bare(entities + room);
                    var b = BriefExtract.FromDxf(d, new BriefExtractOptions { RegionLayers = new[] { "ROOMS" }, MaxRegionVertices = vertices + 4 - 1 });
                    var over = b.Uncertainties.Where(u => u.Code == "region-area-non-finite").ToList();
                    C((b.MetresPerUnit is not null) == scaled && over.Count == 1 && over[0].Sources.Single() is { EntityType: var t, Handle: "P1" or "P2" } && t == type
                        && over[0].Sources[0].At.X == -1e154 && over[0].Sources[0].At.Y == -1e154 && over[0].ValueSquareMetres is null
                        && !b.Uncertainties.Any(u => u.Code is "region-limit" or "unlabelled-region") && b.Rooms.Count == 1 && b.Rooms[0].Region is { Handle: "Q2" },
                        "P6-100: a closed " + name + " whose area overflows is reported region-area-non-finite and adds nothing to the region vertex count (" + (scaled ? "with" : "without") + " a scale)",
                        State(d) + " / " + string.Join(";", b.Uncertainties.Select(u => u.Code + " " + string.Join(",", u.Sources.Select(x => x.Handle + "@" + x.At)))) + " rooms " + string.Join(";", b.Rooms.Select(r => r.Region?.Handle ?? "-")));
                }
            }
            // After a room, the overflowing square is still reported and never trips the limits: with MaxRegionVertices 7
            // the triangle room after it (4 + 3 vertices) is read; with MaxRegions 1 the square is reported and the
            // region-limit comes at the triangle. With a scale and without one (review finding of P6-100).
            var triangle = G("0 LWPOLYLINE|5 Q3|8 ROOMS|90 3|70 1|10 20000|20 0|10 24000|20 0|10 20000|20 4000") + G("0 TEXT|5 T9|8 T|10 21000|20 1000|40 200|1 Dormitorio");
            foreach (var scaled in new[] { true, false })
            {
                var d = scaled ? Read(room + hugeSquare + triangle) : Bare(room + hugeSquare + triangle);
                var vb = BriefExtract.FromDxf(d, new BriefExtractOptions { RegionLayers = new[] { "ROOMS" }, MaxRegionVertices = 7 });
                C(vb.Uncertainties.Count(u => u.Code == "region-area-non-finite" && u.Sources.Single().Handle == "P1") == 1 && !vb.Uncertainties.Any(u => u.Code == "region-limit")
                    && vb.Rooms.Count == 2 && vb.Rooms[0].Region is { Handle: "Q2" } && vb.Rooms[1].Region is { Handle: "Q3" },
                    "P6-100: an overflowing outline after a room does not trip MaxRegionVertices and the room after it is read (" + (scaled ? "with" : "without") + " a scale)",
                    string.Join(";", vb.Uncertainties.Select(u => u.Code + " " + string.Join(",", u.Sources.Select(x => x.Handle)))) + " rooms " + string.Join(";", vb.Rooms.Select(r => r.Region?.Handle ?? "-")));
                var rb = BriefExtract.FromDxf(d, new BriefExtractOptions { RegionLayers = new[] { "ROOMS" }, MaxRegions = 1 });
                C(rb.Uncertainties.Count(u => u.Code == "region-area-non-finite" && u.Sources.Single().Handle == "P1") == 1 && rb.Uncertainties.Count(u => u.Code == "region-limit") == 1
                    && rb.Rooms.Count == 2 && rb.Rooms[0].Region is { Handle: "Q2" } && rb.Rooms[1].Region is null,
                    "P6-100: with MaxRegions 1 an overflowing outline after a room is reported region-area-non-finite and the limit is reached at the next region (" + (scaled ? "with" : "without") + " a scale)",
                    string.Join(";", rb.Uncertainties.Select(u => u.Code + " " + string.Join(",", u.Sources.Select(x => x.Handle)))) + " rooms " + string.Join(";", rb.Rooms.Select(r => r.Region?.Handle ?? "-")));
            }
            // Over the limit, an outline that overflows only in square metres (finite in drawing units) is reported too, and
            // the limit comes at the next region.
            var metresOver = Read(room + G("0 LWPOLYLINE|5 P4|8 ROOMS|90 4|70 1|10 -9e153|20 -9e153|10 0|20 -9e153|10 0|20 0|10 -9e153|20 0") + triangle);
            var mo = BriefExtract.FromDxf(metresOver, new BriefExtractOptions { RegionLayers = new[] { "ROOMS" }, MaxRegions = 1, MetresPerUnit = 1000 });
            C(mo.Uncertainties.Count(u => u.Code == "region-area-non-finite" && u.Sources.Single().Handle == "P4") == 1 && mo.Uncertainties.Count(u => u.Code == "region-limit") == 1
                && mo.Rooms.Count == 2 && mo.Rooms[0].Region is { Handle: "Q2" } && mo.Rooms[1].Region is null,
                "P6-100: over MaxRegions an outline whose area overflows only in square metres is reported region-area-non-finite and the limit comes at the next region",
                string.Join(";", mo.Uncertainties.Select(u => u.Code + " " + string.Join(",", u.Sources.Select(x => x.Handle)))) + " rooms " + string.Join(";", mo.Rooms.Select(r => r.Region?.Handle ?? "-")));
            // Over MaxRegions, building the outlines that overflow is charged to MaxWork: ten huge squares at +-1e154 of
            // eight semicircular sides (each chord 1e154 long, so its length squares to a finite number; 8 + 8 x 15 points
            // each) after the room exhaust MaxWork 300, which is reported work-limit.
            var bulged = string.Concat(Enumerable.Range(0, 10).Select(k => G("0 LWPOLYLINE|5 B" + I(k) + "|8 ROOMS|90 8|70 1|10 -1e154|20 -1e154|42 1|10 0|20 -1e154|42 1|10 1e154|20 -1e154|42 1|10 1e154|20 0|42 1"
                + "|10 1e154|20 1e154|42 1|10 0|20 1e154|42 1|10 -1e154|20 1e154|42 1|10 -1e154|20 0|42 1")));
            var wb = BriefExtract.FromDxf(Read(room + bulged), new BriefExtractOptions { RegionLayers = new[] { "ROOMS" }, MaxRegions = 1, MaxWork = 300 });
            var wOver = wb.Uncertainties.Count(u => u.Code == "region-area-non-finite");
            C(wb.Uncertainties.Any(u => u.Code == "work-limit") && wOver is > 0 and < 10 && !wb.Uncertainties.Any(u => u.Code == "region-limit") && wb.Rooms.Count == 1,
                "P6-100: over MaxRegions, overflowing bulged outlines are built within MaxWork and exhaust it (work-limit)",
                string.Join(";", wb.Uncertainties.Select(u => u.Code + " " + string.Join(",", u.Sources.Select(x => x.Handle)))));
            // An area finite in drawing units (8.1e307) that overflows in square metres (MetresPerUnit 1000) is reported too.
            var metres = Read(G("0 LWPOLYLINE|5 P3|8 ROOMS|90 4|70 1|10 -9e153|20 -9e153|10 0|20 -9e153|10 0|20 0|10 -9e153|20 0") + room);
            var mb = BriefExtract.FromDxf(metres, new BriefExtractOptions { RegionLayers = new[] { "ROOMS" }, MaxRegionVertices = 7, MetresPerUnit = 1000 });
            C(mb.Uncertainties.Count(u => u.Code == "region-area-non-finite" && u.Sources.Single().Handle == "P3") == 1 && !mb.Uncertainties.Any(u => u.Code == "region-limit") && mb.Rooms.Count == 1 && mb.Rooms[0].Region is { Handle: "Q2" },
                "P6-100: a region whose area in square metres overflows is reported region-area-non-finite and adds nothing to the region vertex count",
                string.Join(";", mb.Uncertainties.Select(u => u.Code + " " + string.Join(",", u.Sources.Select(x => x.Handle)))) + " rooms " + string.Join(";", mb.Rooms.Select(r => r.Region?.Handle ?? "-")));
            // A full ellipse of semi-axes 1e200 overflows (pi a b is not finite) and is reported; one of semi-axes 1e200 and
            // 1e10 has the finite area pi 1e210 even though a squared overflows, so it is a region.
            var ellipses = Read(G("0 ELLIPSE|5 E1|8 ROOMS|10 0|20 0|30 0|11 1e200|21 0|31 0|40 1|41 0|42 " + F(2 * Math.PI))
                + G("0 ELLIPSE|5 E2|8 ROOMS|10 0|20 0|30 0|11 1e200|21 0|31 0|40 1e-190|41 0|42 " + F(2 * Math.PI)));
            var eb = BriefExtract.FromDxf(ellipses, new BriefExtractOptions { RegionLayers = new[] { "ROOMS" }, MinRegionAreaSquareMetres = 0 });
            var eOver = eb.Uncertainties.Where(u => u.Code == "region-area-non-finite").ToList();
            var eRegion = eb.Uncertainties.Where(u => u.Code == "unlabelled-region").ToList();
            C(Handles(ellipses.Entities) == "E1,E2" && eOver.Count == 1 && eOver[0].Sources.Single().Handle == "E1" && eRegion.Count == 1 && eRegion[0].Sources.Single().Handle == "E2"
                && eRegion[0].ValueSquareMetres is { } ea && Math.Abs(ea / (Math.PI * 1e204) - 1) <= 1e-12,
                "P6-100: a full ellipse whose area overflows is reported region-area-non-finite; one whose area is finite is a region of area pi a b",
                State(ellipses) + " / " + string.Join(";", eb.Uncertainties.Select(u => u.Code + " " + string.Join(",", u.Sources.Select(x => x.Handle)) + " " + u.ValueSquareMetres)));
        }
        catch (Exception error) { C(false, "P6-100 unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- P6-101: shoelace from the first vertex, pi a b ordering, report code lists ----------
        try
        {
            static DxfDrawing Bare(string entities) => DxfReader.Parse(G("0 SECTION|2 ENTITIES") + entities + G("0 ENDSEC|0 EOF"), "spline.dxf");
            static string Brief(BriefDraft b) => string.Join(";", b.Uncertainties.Select(u => u.Code + " " + string.Join(",", u.Sources.Select(x => x.Handle + "@" + x.At)) + " " + u.ValueSquareMetres))
                + " rooms " + string.Join(";", b.Rooms.Select(r => (r.Region?.Handle ?? "-") + " " + (r.RegionAreaSquareMetres is { } m2 ? F(m2) : "null")));
            // A 1 m x 1 m square with its corner at (1e155, 1e155): its side is 4 units in the last place there (2^464 drawing
            // units, MetresPerUnit 2^-464, both exact), so the corner products (about 1e310) overflow while the area, taken
            // relative to the first vertex, is exactly 2^928 drawing units = 1 m2.
            const double corner = 1e155;
            var side = Math.ScaleB(1, 464);
            var far = corner + side;
            var middle = corner + side / 2;
            var square = G("0 LWPOLYLINE|5 F1|8 ROOMS|90 4|70 1|10 " + F(corner) + "|20 " + F(corner) + "|10 " + F(far) + "|20 " + F(corner) + "|10 " + F(far) + "|20 " + F(far) + "|10 " + F(corner) + "|20 " + F(far))
                + G("0 TEXT|5 T1|8 T|10 " + F(middle) + "|20 " + F(middle) + "|40 200|1 Cocina");
            var sb = BriefExtract.FromDxf(Bare(square), new BriefExtractOptions { RegionLayers = new[] { "ROOMS" }, MetresPerUnit = Math.ScaleB(1, -464) });
            C(far - corner == side && middle - corner == side / 2 && double.IsInfinity(corner * far)
                && sb.Rooms.Count == 1 && sb.Rooms[0].Region is { Handle: "F1" } && sb.Rooms[0].RegionAreaSquareMetres == 1.0 && !sb.Uncertainties.Any(u => u.Code == "region-area-non-finite"),
                "P6-101: a 1 m x 1 m square polyline at (1e155, 1e155) is a region of area exactly 1 m2 (shoelace relative to its first vertex)", Brief(sb));
            // The same as a closed degree-1 spline of side 2^490 drawing units (MetresPerUnit 2^-490): its flattened points
            // are evaluated near 1e155, so its area is 1 m2 up to their rounding (a 2^-28 part of the side).
            var big = Math.ScaleB(1, 490);
            var far2 = corner + big;
            var hugeLoop = Spline("F2", "ROOMS", 1, 9, P(corner, corner, far2, corner, far2, far2, corner, far2, corner, corner), new double[] { 0, 0, 1, 2, 3, 4, 4 })
                + G("0 TEXT|5 T2|8 T|10 " + F(corner + big / 2) + "|20 " + F(corner + big / 2) + "|40 200|1 Cocina");
            var lb = BriefExtract.FromDxf(Bare(hugeLoop), new BriefExtractOptions { RegionLayers = new[] { "ROOMS" }, MetresPerUnit = Math.ScaleB(1, -490), MinRegionAreaSquareMetres = 0 });
            C(lb.Rooms.Count == 1 && lb.Rooms[0].Region is { Handle: "F2" } && lb.Rooms[0].RegionAreaSquareMetres is { } loopArea && Math.Abs(loopArea - 1) <= 1e-6
                && !lb.Uncertainties.Any(u => u.Code is "region-area-non-finite" or "spline-flattening-limit" or "spline-non-finite"),
                "P6-101: a closed 1 m x 1 m spline at (1e155, 1e155) is a region of area 1 m2 (shoelace relative to its first point)", Brief(lb));
            // The rounding change: for coordinates that are integers (every DXF fixture is drawn in whole millimetres),
            // absolute and relative products are exact, so those areas are byte-identical (the raw brief digests of the
            // fixtures stay pinned in BriefNonAsciiTests.Pins and MinsertOcsTests). Off-grid coordinates may round
            // differently in the last place, pinned here: the square 0.3 .. 0.6 has the relative shoelace area 0.09 where
            // the absolute one was 0.09000000000000001.
            var low = 0.3;
            var high = low + 0.3;
            var shifted = BriefExtract.FromDxf(Bare(G("0 LWPOLYLINE|5 F3|8 ROOMS|90 4|70 1|10 " + F(low) + "|20 " + F(low) + "|10 " + F(high) + "|20 " + F(low) + "|10 " + F(high) + "|20 " + F(high) + "|10 " + F(low) + "|20 " + F(high))
                + G("0 TEXT|5 T3|8 T|10 0.45|20 0.45|40 0.01|1 Cocina")), new BriefExtractOptions { RegionLayers = new[] { "ROOMS" }, MetresPerUnit = 1, MinRegionAreaSquareMetres = 0 });
            var absolute = Math.Abs((low * low - high * low + (high * high - high * low) + (high * high - low * high) + (low * low - low * high)) / 2);
            C(F(high) == "0.6" && F(absolute) == "0.09000000000000001" && shifted.Rooms.Count == 1 && shifted.Rooms[0].RegionAreaSquareMetres is { } shiftedArea && F(shiftedArea) == "0.09",
                "P6-101: pinned rounding change: the square 0.3 .. 0.6 has the area 0.09 (relative shoelace), not the absolute 0.09000000000000001", Brief(shifted) + " absolute " + F(absolute));

            // pi a b ordering: semi-axes a = 1e308 (between MaxValue / pi and MaxValue, so pi a overflows) and b = a x 1e-309
            // (a subnormal ratio) have the finite area pi a b, so the ellipse is a region; with millimetres its area is pi a
            // b 1e-6 m2. Semi-axes a = b = 1e154 have a b = 1e308, between MaxValue / pi and MaxValue: pi a b is not a
            // finite number of drawing units, which stays region-area-non-finite (the P6-100 contract).
            var ellipses = Read(G("0 ELLIPSE|5 E3|8 ROOMS|10 0|20 0|30 0|11 1e308|21 0|31 0|40 1e-309|41 0|42 " + F(2 * Math.PI))
                + G("0 ELLIPSE|5 E4|8 ROOMS|10 5|20 5|30 0|11 1e154|21 0|31 0|40 1|41 0|42 " + F(2 * Math.PI)));
            var eb = BriefExtract.FromDxf(ellipses, new BriefExtractOptions { RegionLayers = new[] { "ROOMS" }, MinRegionAreaSquareMetres = 0 });
            var expected = Math.PI * (1e308 * (1e308 * 1e-309)) * 1e-6;
            var eRegion = eb.Uncertainties.Where(u => u.Code == "unlabelled-region").ToList();
            var eOver = eb.Uncertainties.Where(u => u.Code == "region-area-non-finite").ToList();
            C(Handles(ellipses.Entities) == "E3,E4" && double.IsInfinity(Math.PI * 1e308) && double.IsFinite(expected)
                && eRegion.Count == 1 && eRegion[0].Sources.Single().Handle == "E3" && eRegion[0].ValueSquareMetres is { } ea && Math.Abs(ea / expected - 1) <= 1e-12
                && eOver.Count == 1 && eOver[0].Sources.Single().Handle == "E4",
                "P6-101: an ellipse whose semi-axis a lies between MaxValue/pi and MaxValue and whose pi a b is finite is a region (pi times a b); one whose a b does is region-area-non-finite",
                State(ellipses) + " / " + Brief(eb) + " expected " + F(expected));

            // The report code lists in the model comments, read from the source: every code cad-brief reports appears in the
            // BriefExtractUncertainty comment in ordinal order, and every spline-* code (those cad-brief reports and the
            // flattening failures of DxfGeometry), spline-discontinuous and region-area-non-finite appear in it and in the
            // comment of DxfSpline.Flatten.
            // Why this reads source (P6-111): what it checks is a comment, the list of codes documented beside
            // BriefExtractUncertainty and DxfSpline.Flatten, and a comment shows in no behaviour; nor can a behaviour
            // check enumerate every code cad-brief can report, which the list must cover. The codes themselves are
            // pinned by behaviour in the checks that raise them.
            var adapter = Path.Combine(fixtures, "..", "..", "..", "adapters", "cad", "Bim.Cad");
            var extractSource = File.ReadAllText(Path.Combine(adapter, "BriefExtract.cs")).Replace("\r\n", "\n", StringComparison.Ordinal);
            var geometrySource = File.ReadAllText(Path.Combine(adapter, "DxfGeometry.cs")).Replace("\r\n", "\n", StringComparison.Ordinal);
            var modelSource = File.ReadAllText(Path.Combine(adapter, "BriefExtractModel.cs")).Replace("\r\n", "\n", StringComparison.Ordinal);
            var dxfModelSource = File.ReadAllText(Path.Combine(adapter, "DxfModel.cs")).Replace("\r\n", "\n", StringComparison.Ordinal);
            static string CommentAbove(string source, string declaration)
            {
                var at = source.IndexOf(declaration, StringComparison.Ordinal);
                if (at < 0) return "";
                var lines = source[..at].Split('\n');
                var comment = new List<string>();
                for (var k = lines.Length - 2; k >= 0 && lines[k].TrimStart().StartsWith("//", StringComparison.Ordinal); k--) comment.Insert(0, lines[k].TrimStart()[2..]);
                return string.Join(" ", comment);
            }
            static List<string> Found(string text, string pattern) =>
                System.Text.RegularExpressions.Regex.Matches(text, pattern).Select(m => m.Groups[1].Value).ToList();
            var reported = Found(extractSource, "report\\.Add\\(\"([a-z-]+)\"").Distinct().Append("uncertainty-limit").ToList();
            var splineCodes = Found(extractSource, "\"(spline-[a-z-]+)\"").Concat(Found(geometrySource, "failure = \"(spline-[a-z-]+)\"")).Concat(Found(geometrySource, "return \"(spline-[a-z-]+)\""))
                .Append("spline-discontinuous").Append("region-area-non-finite").Distinct().OrderBy(c => c, StringComparer.Ordinal).ToList();
            var uncertaintyComment = CommentAbove(modelSource, "public sealed record BriefExtractUncertainty(");
            var listStart = uncertaintyComment.IndexOf("Codes (ordinal order):", StringComparison.Ordinal);
            var listEnd = listStart < 0 ? -1 : uncertaintyComment.IndexOf("uncertainty-limit", listStart, StringComparison.Ordinal);
            var codeList = listStart < 0 || listEnd < 0 ? "" : uncertaintyComment[listStart..(listEnd + "uncertainty-limit".Length)];
            var listed = Found(codeList, "\\b([a-z]+(?:-[a-z]+)*)\\b").Where(c => reported.Contains(c)).ToList();
            var missing = reported.Where(c => !listed.Contains(c)).ToList();
            var ordered = listed.Take(listed.Count - (listed.LastOrDefault() == "uncertainty-limit" ? 1 : 0)).ToList();
            var unordered = ordered.Zip(ordered.Skip(1)).Where(p => string.CompareOrdinal(p.First, p.Second) >= 0).Select(p => p.First + ">" + p.Second).ToList();
            var flattenComment = CommentAbove(dxfModelSource, "    public IReadOnlyList<Point2>? Flatten(double distance, int maxPoints, out string? failure)");
            var flattenMissing = splineCodes.Where(c => !System.Text.RegularExpressions.Regex.IsMatch(flattenComment, "\\b" + c + "\\b")).ToList();
            var uncertaintySplineMissing = splineCodes.Where(c => !listed.Contains(c)).ToList();
            C(reported.Count >= 25 && splineCodes.Count >= 6 && uncertaintyComment.Length > 0 && missing.Count == 0 && unordered.Count == 0 && listed.LastOrDefault() == "uncertainty-limit" && uncertaintySplineMissing.Count == 0,
                "P6-101: the BriefExtractUncertainty comment lists every code cad-brief reports, in ordinal order, uncertainty-limit last",
                "missing " + string.Join(",", missing) + " / spline codes missing " + string.Join(",", uncertaintySplineMissing) + " / out of order " + string.Join(",", unordered) + " / listed " + string.Join(",", listed) + " / reported " + string.Join(",", reported));
            C(flattenComment.Length > 0 && flattenMissing.Count == 0,
                "P6-101: the DxfSpline.Flatten comment lists every spline-* code, spline-discontinuous and region-area-non-finite",
                "missing " + string.Join(",", flattenMissing) + " / codes " + string.Join(",", splineCodes) + " / comment " + flattenComment);
        }
        catch (Exception error) { C(false, "P6-101 unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- P6-102: wide thin outlines, bulged segments that overflow, a sturdier code-list check ----------
        try
        {
            static DxfDrawing Bare(string entities) => DxfReader.Parse(G("0 SECTION|2 ENTITIES") + entities + G("0 ENDSEC|0 EOF"), "spline.dxf");
            static string Brief(BriefDraft b) => string.Join(";", b.Uncertainties.Select(u => u.Code + " " + string.Join(",", u.Sources.Select(x => x.Handle + "@" + x.At)) + " " + u.ValueSquareMetres + " '" + u.Message + "'"))
                + " rooms " + string.Join(";", b.Rooms.Select(r => (r.Region?.Handle ?? "-") + " " + (r.RegionAreaSquareMetres is { } m2 ? F(m2) : "null")));
            var regionOptions = new BriefExtractOptions { RegionLayers = new[] { "ROOMS" }, MinRegionAreaSquareMetres = 0 };

            // A closed polyline 2e308 drawing units wide and 1e-300 high (millimetres): its width, a difference of two
            // finite coordinates, overflows, but its area is 2e8 drawing units = 200 m2, so it is a region of that area.
            var wide = Read(G("0 LWPOLYLINE|5 W1|8 ROOMS|90 4|70 1|10 -1e308|20 0|10 1e308|20 0|10 1e308|20 1e-300|10 -1e308|20 1e-300"));
            var wb = BriefExtract.FromDxf(wide, regionOptions);
            var wRegion = wb.Uncertainties.Where(u => u.Code == "unlabelled-region").ToList();
            C(wide.MetresPerUnit == 0.001 && double.IsInfinity(1e308 - -1e308) && wRegion.Count == 1 && wRegion[0].Sources.Single().Handle == "W1"
                && wRegion[0].ValueSquareMetres is { } wideArea && Math.Abs(wideArea / 200 - 1) <= 1e-12 && !wb.Uncertainties.Any(u => u.Code == "region-area-non-finite"),
                "P6-102: a closed polyline (-1e308,0) (1e308,0) (1e308,1e-300) (-1e308,1e-300) at 0.001 m per unit is a region of its finite area 200 m2", State(wide) + " / " + Brief(wb));
            // An outline whose area does overflow (a square of side 2e154) is still region-area-non-finite, with a message
            // about its extent, not its coordinates (a 1 m square at 1e155 is a region since P6-101).
            var hb = BriefExtract.FromDxf(Bare(G("0 LWPOLYLINE|5 P1|8 ROOMS|90 4|70 1|10 -1e154|20 -1e154|10 1e154|20 -1e154|10 1e154|20 1e154|10 -1e154|20 1e154")), regionOptions);
            var hOver = hb.Uncertainties.Where(u => u.Code == "region-area-non-finite").ToList();
            C(hOver.Count == 1 && hOver[0].Message.Contains("extent", StringComparison.Ordinal) && !hOver[0].Message.Contains("coordinates", StringComparison.Ordinal)
                && !hOver[0].Message.Contains("is not a finite number", StringComparison.Ordinal),
                "P6-102: region-area-non-finite says the outline's extent is too large, not its coordinates, and does not claim the area is not finite", Brief(hb));
            // The row's outline with a height of 1.5e-323 (three subnormal units, which do not halve exactly): the half-scale
            // area would be wrong (by a third), so the outline is reported instead.
            var thin = Read(G("0 LWPOLYLINE|5 W2|8 ROOMS|90 4|70 1|10 -1e308|20 0|10 1e308|20 0|10 1e308|20 1.5e-323|10 -1e308|20 1.5e-323"));
            var tb = BriefExtract.FromDxf(thin, regionOptions);
            var tOver = tb.Uncertainties.Where(u => u.Code == "region-area-non-finite").ToList();
            C((1.5e-323 * 0.5) * 2 != 1.5e-323 && tOver.Count == 1 && tOver[0].Sources.Single().Handle == "W2" && tOver[0].Message.Contains("extent", StringComparison.Ordinal)
                && !tb.Uncertainties.Any(u => u.Code == "unlabelled-region"),
                "P6-102: a wide outline whose subnormal height does not halve exactly is reported region-area-non-finite, never a wrong finite area", State(thin) + " / " + Brief(tb));
            // The row's outline as a closed degree-1 spline: its control points' extent (2e308) overflows, so the reader
            // skips it with spline-non-finite and it never reaches the region code.
            var wideSpline = Read(Spline("WS", "ROOMS", 1, 9, P(-1e308, 0, 1e308, 0, 1e308, 1e-300, -1e308, 1e-300, -1e308, 0), new double[] { 0, 0, 1, 2, 3, 4, 4 }));
            var wsb = BriefExtract.FromDxf(wideSpline, regionOptions);
            C(wideSpline.Entities.Count == 0 && Codes(wideSpline) == "spline-non-finite" && !wsb.Uncertainties.Any(u => u.Code is "unlabelled-region" or "region-area-non-finite"),
                "P6-102: the row's wide outline as a closed degree-1 spline has an extent that overflows: the reader skips it with spline-non-finite", State(wideSpline) + " / " + Brief(wsb));
            // The half-scale area is reached by splines too: a right triangle of legs E = 1.5e154 (E^2 overflows, its area
            // E^2 / 2 does not), as a polyline and as a closed degree-1 spline, is a region of area E^2 / 2 drawing units.
            const double leg = 1.5e154;
            var triangleArea = 0.5 * leg * leg * 1e-6;
            var triangles = Read(G("0 LWPOLYLINE|5 R1|8 ROOMS|90 3|70 1|10 0|20 0|10 " + F(leg) + "|20 0|10 " + F(leg) + "|20 " + F(leg))
                + Spline("R2", "ROOMS", 1, 9, P(0, 0, leg, 0, leg, leg, 0, 0), new double[] { 0, 0, 1, 2, 3, 3 }));
            var rtb = BriefExtract.FromDxf(triangles, regionOptions);
            var rRegions = rtb.Uncertainties.Where(u => u.Code == "unlabelled-region").ToList();
            C(double.IsInfinity(leg * leg) && double.IsFinite(triangleArea) && Handles(triangles.Entities) == "R1,R2" && rRegions.Count == 2
                && rRegions.All(u => u.ValueSquareMetres is { } v && Math.Abs(v / triangleArea - 1) <= 1e-12) && string.Join(",", rRegions.Select(u => u.Sources.Single().Handle).Order(StringComparer.Ordinal)) == "R1,R2"
                && !rtb.Uncertainties.Any(u => u.Code is "region-area-non-finite" or "spline-flattening-limit" or "spline-non-finite"),
                "P6-102: a triangle of legs 1.5e154 (polyline and closed spline) whose corner products overflow is a region of area leg^2 / 2 (half-scale shoelace)",
                State(triangles) + " / " + Brief(rtb) + " expected " + F(triangleArea));

            // A bulged segment (0,0) -> (1e154,1e154), bulge 0.5, closed by a straight chord: its chord length squares to
            // an overflow (2e308), so the length is taken without squares and the arc stays: the region has the area of
            // the circular segment r^2/2 (theta - sin theta), r = c (1 + b^2) / (4 b), theta = 4 atan b, c = sqrt 2 1e154.
            var arc = Read(G("0 LWPOLYLINE|5 A1|8 ROOMS|90 2|70 1|10 0|20 0|42 0.5|10 1e154|20 1e154"));
            var arcSegments = arc.Entities.OfType<DxfPolyline>().Single().Segments();
            var chord = Math.Sqrt(2) * 1e154;
            var radius = chord * (1 + 0.25) / (4 * 0.5);
            var theta = 4 * Math.Atan(0.5);
            var arcArea = radius * radius / 2 * (theta - Math.Sin(theta)) * 1e-6;
            var ab = BriefExtract.FromDxf(arc, regionOptions);
            var aRegion = ab.Uncertainties.Where(u => u.Code == "unlabelled-region").ToList();
            C(double.IsInfinity(new Point2(1e154, 1e154).Length) && double.IsFinite(arcArea) && arcSegments.Count == 2 && arcSegments[0].IsArc && Math.Abs(arcSegments[0].Radius / radius - 1) <= 1e-12
                && arcSegments[0].Center is { } centre && double.IsFinite(centre.X) && double.IsFinite(centre.Y)
                && aRegion.Count == 1 && aRegion[0].Sources.Single().Handle == "A1" && aRegion[0].ValueSquareMetres is { } aArea && Math.Abs(aArea / arcArea - 1) <= 1e-12
                && !ab.Uncertainties.Any(u => u.Code == "region-area-non-finite"),
                "P6-102: a bulged segment (0,0) to (1e154,1e154) with bulge 0.5 keeps its arc (chord length without squares): the region has the circular segment area",
                State(arc) + " / segments " + string.Join(";", arcSegments.Select(s => s.IsArc + " r " + F(s.Radius) + " c " + s.Center)) + " / " + Brief(ab) + " expected " + F(arcArea));
            // A bulged segment whose radius overflows ((0,0) -> (1e100,0), bulge 1e-210: r = 2.5e309) cannot be drawn as an
            // arc; the outline is reported region-area-non-finite at its first vertex, with a message about the bulged
            // segment, instead of becoming the straight triangle without a report.
            var bent = Read(G("0 LWPOLYLINE|5 A2|8 ROOMS|90 3|70 1|10 0|20 0|42 1e-210|10 1e100|20 0|10 1e100|20 1e100"));
            var bb = BriefExtract.FromDxf(bent, regionOptions);
            var bOver = bb.Uncertainties.Where(u => u.Code == "region-area-non-finite").ToList();
            C(double.IsInfinity(1e100 / (4 * 1e-210)) && bOver.Count == 1 && bOver[0].Sources.Single() is { Handle: "A2", At: { X: 0, Y: 0 } } && bOver[0].Message.Contains("bulge", StringComparison.Ordinal)
                && !bb.Uncertainties.Any(u => u.Code == "unlabelled-region"),
                "P6-102: a bulged segment whose radius overflows does not drop its arc silently: the outline is reported region-area-non-finite (bulge message)", State(bent) + " / " + Brief(bb));
            // The same over MaxRegions 0 (the outline built as a probe): reported with the bulge message, no region-limit.
            var pb = BriefExtract.FromDxf(bent, new BriefExtractOptions { RegionLayers = new[] { "ROOMS" }, MinRegionAreaSquareMetres = 0, MaxRegions = 0 });
            var pOver = pb.Uncertainties.Where(u => u.Code == "region-area-non-finite").ToList();
            C(pOver.Count == 1 && pOver[0].Sources.Single().Handle == "A2" && pOver[0].Message.Contains("bulge", StringComparison.Ordinal) && !pb.Uncertainties.Any(u => u.Code is "region-limit" or "unlabelled-region"),
                "P6-102: over MaxRegions 0 an outline whose arc overflows is reported region-area-non-finite with the bulge message and does not trip region-limit", Brief(pb));
            // A negative (clockwise) bulge whose radius overflows, and a bulge-1 arc on a chord of one subnormal unit
            // (5e-324) whose radius rounds to 0 at a finite centre: neither arc is dropped silently.
            var negative = Read(G("0 LWPOLYLINE|5 A4|8 ROOMS|90 3|70 1|10 0|20 0|42 -1e-210|10 1e100|20 0|10 1e100|20 1e100"));
            var nb = BriefExtract.FromDxf(negative, regionOptions);
            var tiny = Read(G("0 LWPOLYLINE|5 A3|8 ROOMS|90 3|70 1|10 0|20 0|42 1|10 5e-324|20 0|10 0|20 1"));
            var tinySegments = tiny.Entities.OfType<DxfPolyline>().Single().Segments();
            var yb = BriefExtract.FromDxf(tiny, regionOptions);
            bool Bulged(BriefDraft b, string handle) => b.Uncertainties.Count(u => u.Code == "region-area-non-finite" && u.Sources.Single().Handle == handle && u.Message.Contains("bulge", StringComparison.Ordinal)) == 1
                && !b.Uncertainties.Any(u => u.Code == "unlabelled-region");
            C(Bulged(nb, "A4"), "P6-102: a negative bulge whose radius overflows is reported region-area-non-finite (bulge message)", State(negative) + " / " + Brief(nb));
            C(tinySegments[0].IsArc && tinySegments[0].Radius == 0 && Bulged(yb, "A3"),
                "P6-102: an arc whose radius underflows to 0 at a finite centre is reported region-area-non-finite (bulge message), not skipped",
                State(tiny) + " / segments " + string.Join(";", tinySegments.Select(x => x.IsArc + " r " + F(x.Radius) + " c " + x.Center)) + " / " + Brief(yb));

            // The code-list check, from the source: codes reach the report through report.Add (or any Report-typed
            // variable's Add), new BriefExtractUncertainty, ternaries, locals and helpers that pass a string parameter on.
            static List<string> Args(string s, int open)
            {
                var args = new List<string>();
                var depth = 0;
                var start = open + 1;
                for (var k = open + 1; k < s.Length; k++)
                {
                    var ch = s[k];
                    if (ch is '"' or '\'')
                    {
                        for (k++; k < s.Length && s[k] != ch; k++) if (s[k] == '\\') k++;
                        continue;
                    }
                    if (ch is '(' or '[' or '{') depth++;
                    else if (ch is ')' or ']' or '}')
                    {
                        if (depth == 0) { args.Add(s[start..k].Trim()); return args; }
                        depth--;
                    }
                    else if (ch == ',' && depth == 0) { args.Add(s[start..k].Trim()); start = k + 1; }
                }
                return args;
            }
            // Top-level branches of an expression: the values of c ? a : b (not c) and of a ?? b, parentheses removed.
            static List<string> Branches(string expr)
            {
                expr = expr.Trim();
                while (expr.StartsWith('(') && Args(expr, 0) is { Count: 1 } inner && inner[0].Length == expr.Length - 2) expr = inner[0];
                int depth = 0, question = -1, coalesce = -1;
                for (var k = 0; k < expr.Length; k++)
                {
                    var ch = expr[k];
                    if (ch is '"' or '\'') { for (k++; k < expr.Length && expr[k] != ch; k++) if (expr[k] == '\\') k++; continue; }
                    if (ch is '(' or '[' or '{') depth++;
                    else if (ch is ')' or ']' or '}') depth--;
                    else if (ch == '?' && depth == 0)
                    {
                        if (k + 1 < expr.Length && expr[k + 1] == '?') { if (coalesce < 0) coalesce = k; k++; }
                        else if (k + 1 < expr.Length && expr[k + 1] is '.' or '[') { }
                        else { question = k; break; }
                    }
                }
                if (question >= 0)
                {
                    var rest = expr[(question + 1)..];
                    int nested = 0, d = 0;
                    for (var k = 0; k < rest.Length; k++)
                    {
                        var ch = rest[k];
                        if (ch is '"' or '\'') { for (k++; k < rest.Length && rest[k] != ch; k++) if (rest[k] == '\\') k++; continue; }
                        if (ch is '(' or '[' or '{') d++;
                        else if (ch is ')' or ']' or '}') d--;
                        else if (d == 0 && ch == '?' && !(k + 1 < rest.Length && rest[k + 1] is '?' or '.' or '[') && !(k > 0 && rest[k - 1] == '?')) nested++;
                        else if (d == 0 && ch == ':')
                        {
                            if (nested == 0) return Branches(rest[..k]).Concat(Branches(rest[(k + 1)..])).ToList();
                            nested--;
                        }
                    }
                    return new List<string> { expr };
                }
                if (coalesce >= 0) return Branches(expr[..coalesce]).Concat(Branches(expr[(coalesce + 2)..])).ToList();
                return new List<string> { expr };
            }
            // Comments removed (line and block), string and char literals kept.
            static string Strip(string src)
            {
                var b = new StringBuilder(src.Length);
                for (var k = 0; k < src.Length; k++)
                {
                    var ch = src[k];
                    if (ch == '/' && k + 1 < src.Length && src[k + 1] == '/')
                    {
                        while (k < src.Length && src[k] != '\n') k++;
                        if (k < src.Length) b.Append('\n');
                        continue;
                    }
                    if (ch == '/' && k + 1 < src.Length && src[k + 1] == '*')
                    {
                        var close = src.IndexOf("*/", k + 2, StringComparison.Ordinal);
                        k = close < 0 ? src.Length : close + 1;
                        b.Append(' ');
                        continue;
                    }
                    if (ch == '@' && k + 1 < src.Length && src[k + 1] == '"')
                    {
                        var first = k;
                        for (k += 2; k < src.Length && !(src[k] == '"' && !(k + 1 < src.Length && src[k + 1] == '"')); k++) if (src[k] == '"') k++;
                        b.Append(src, first, Math.Min(k + 1, src.Length) - first);
                        continue;
                    }
                    if (ch is '"' or '\'')
                    {
                        var first = k;
                        for (k++; k < src.Length && src[k] != ch; k++) if (src[k] == '\\') k++;
                        b.Append(src, first, Math.Min(k + 1, src.Length) - first);
                        continue;
                    }
                    b.Append(ch);
                }
                return b.ToString();
            }
            // The innermost { } block holding position pos (the whole text when none).
            static (int Open, int Close) Block(string s, int pos)
            {
                var stack = new Stack<int>();
                for (var k = 0; k < pos && k < s.Length; k++)
                {
                    var ch = s[k];
                    if (ch is '"' or '\'') { for (k++; k < s.Length && s[k] != ch; k++) if (s[k] == '\\') k++; continue; }
                    if (ch == '{') stack.Push(k);
                    else if (ch == '}' && stack.Count > 0) stack.Pop();
                }
                if (stack.Count == 0) return (-1, s.Length);
                var open = stack.Peek();
                var depth = 0;
                for (var k = open; k < s.Length; k++)
                {
                    var ch = s[k];
                    if (ch is '"' or '\'') { for (k++; k < s.Length && s[k] != ch; k++) if (s[k] == '\\') k++; continue; }
                    if (ch == '{') depth++;
                    else if (ch == '}' && --depth == 0) return (open, k);
                }
                return (open, s.Length);
            }
            static void Resolve(string s, string expr, int at, int depth, HashSet<string> codes, List<string> unresolved)
            {
                foreach (var branch in Branches(expr))
                {
                    var literal = System.Text.RegularExpressions.Regex.Match(branch, "^\"([^\"\\\\]*)\"$");
                    if (literal.Success)
                    {
                        if (System.Text.RegularExpressions.Regex.IsMatch(literal.Groups[1].Value, "^[a-z]+(-[a-z]+)*$")) codes.Add(literal.Groups[1].Value);
                        else unresolved.Add(branch);
                        continue;
                    }
                    if (depth > 6 || !System.Text.RegularExpressions.Regex.IsMatch(branch, "^[A-Za-z_]\\w*$")) { unresolved.Add(branch); continue; }
                    var name = System.Text.RegularExpressions.Regex.Escape(branch);
                    // The nearest declaration before the use: a string parameter, or a local (var / string) whose block holds the use.
                    var parameter = System.Text.RegularExpressions.Regex.Matches(s[..at], "(\\w+)\\s*\\(([^()]*\\bstring\\??\\s+" + name + "\\b[^()]*)\\)").LastOrDefault();
                    var local = System.Text.RegularExpressions.Regex.Matches(s[..at], "\\b(?:var|string\\??)\\s+" + name + "\\b(?!\\s*[,)])")
                        .Where(m => Block(s, m.Index) is var b && b.Open < at && at < b.Close).LastOrDefault();
                    if (parameter is not null && (local is null || local.Index < parameter.Index))
                    {
                        var helper = parameter.Groups[1].Value;
                        if (helper == "Add") continue; // the report's own Add: its callers are sinks themselves
                        var index = parameter.Groups[2].Value.Split(',').ToList().FindIndex(p => System.Text.RegularExpressions.Regex.IsMatch(p, "\\bstring\\??\\s+" + name + "\\b"));
                        foreach (System.Text.RegularExpressions.Match call in System.Text.RegularExpressions.Regex.Matches(s, "\\b" + System.Text.RegularExpressions.Regex.Escape(helper) + "\\s*\\("))
                        {
                            if (call.Index == parameter.Index) continue;
                            var args = Args(s, call.Index + call.Length - 1);
                            if (args.Count > index) Resolve(s, args[index], call.Index, depth + 1, codes, unresolved);
                            else unresolved.Add(helper + " call without argument " + index);
                        }
                        continue;
                    }
                    if (local is null) { unresolved.Add(branch); continue; }
                    // Its assignments from the declaration to the use.
                    var assignments = System.Text.RegularExpressions.Regex.Matches(s[..at], "\\b" + name + "\\s*=(?![=>])\\s*([^;]+);").Where(m => m.Index >= local.Index).ToList();
                    if (assignments.Count == 0) { unresolved.Add(branch); continue; }
                    foreach (var assignment in assignments) Resolve(s, assignment.Groups[1].Value, assignment.Index, depth + 1, codes, unresolved);
                }
            }
            static (HashSet<string> Codes, List<string> Unresolved) ReportCodes(string source)
            {
                var s = Strip(source);
                // Sinks: report, every Report-typed name, and (to a fixed point) every variable a sink is assigned to.
                var sinks = System.Text.RegularExpressions.Regex.Matches(s, "\\bReport\\s+(\\w+)\\b").Select(m => m.Groups[1].Value)
                    .Concat(System.Text.RegularExpressions.Regex.Matches(s, "(\\w+)\\s*=\\s*new\\s+Report\\s*\\(").Select(m => m.Groups[1].Value)).Append("report").Distinct().ToList();
                for (var grown = true; grown;)
                {
                    var aliases = System.Text.RegularExpressions.Regex.Matches(s, "\\b(\\w+)\\s*=\\s*(" + string.Join("|", sinks.Select(System.Text.RegularExpressions.Regex.Escape)) + ")\\s*;")
                        .Select(m => m.Groups[1].Value).Where(a => !sinks.Contains(a)).Distinct().ToList();
                    sinks.AddRange(aliases);
                    grown = aliases.Count > 0;
                }
                var pattern = "(?:\\b(?:" + string.Join("|", sinks.Select(System.Text.RegularExpressions.Regex.Escape)) + ")\\s*\\.\\s*Add|\\bnew\\s+BriefExtractUncertainty)\\s*\\(";
                var codes = new HashSet<string>(StringComparer.Ordinal);
                var unresolved = new List<string>();
                foreach (System.Text.RegularExpressions.Match sink in System.Text.RegularExpressions.Regex.Matches(s, pattern))
                {
                    var args = Args(s, sink.Index + sink.Length - 1);
                    if (args.Count == 0 || args[0].Length == 0) { unresolved.Add("empty call at " + sink.Index); continue; }
                    Resolve(s, args[0], sink.Index, 0, codes, unresolved);
                }
                // A target-typed new whose first argument is a string, and a with expression that sets Code, may build an
                // uncertainty the scanner cannot see: each is named (so the check fails until the scanner learns it).
                foreach (System.Text.RegularExpressions.Match made in System.Text.RegularExpressions.Regex.Matches(s, "\\bnew\\s*\\("))
                    if (Args(s, made.Index + made.Length - 1) is { Count: > 0 } args && args[0].StartsWith('"')) unresolved.Add("new(" + args[0] + ")");
                foreach (System.Text.RegularExpressions.Match copy in System.Text.RegularExpressions.Regex.Matches(s, "\\bwith\\s*\\{([^{}]*)\\}"))
                    if (System.Text.RegularExpressions.Regex.IsMatch(copy.Groups[1].Value, "\\bCode\\s*=")) unresolved.Add("with { " + copy.Groups[1].Value.Trim() + " }");
                return (codes, unresolved);
            }
            static List<string> Listed(string comment)
            {
                var start = comment.IndexOf("Codes (ordinal order):", StringComparison.Ordinal);
                var end = start < 0 ? -1 : comment.IndexOf("uncertainty-limit", start, StringComparison.Ordinal);
                if (start < 0 || end < 0) return new List<string>();
                var body = comment[(start + "Codes (ordinal order):".Length)..(end + "uncertainty-limit".Length)];
                body = System.Text.RegularExpressions.Regex.Replace(body, "\\([^)]*\\)", " ");
                return body.Split(',').Select(item => System.Text.RegularExpressions.Regex.Replace(item.Trim(), "^and\\s+", "")).ToList();
            }

            // The scanner itself on a sample: a helper, nested ternaries, new BriefExtractUncertainty, a local, another
            // Report variable, a commented-out call and a code it cannot see (a method call) that it must name.
            var sample = string.Join("\n",
                "class X {",
                "  void Warn(int n, string code) => report.Add(code, \"m\", null, null);",
                "  void Run(bool flag, int n, Report other) {",
                "    Warn(1, \"alpha-one\");",
                "    report.Add(flag ? \"beta-two\" : (n > 1 ? \"gamma-three\" : \"delta-four\"), \"m, with a comma\", null, null);",
                "    items.Add(new BriefExtractUncertainty(\"epsilon-five\", \"m\", null, null, none));",
                "    var picked = flag ? \"zeta-six\" : \"eta-seven\";",
                "    other.Add(picked, \"m\", null, null);",
                "    report.Add(Pick(flag), \"m\", null, null);",
                "    // report.Add(\"commented-out\", \"m\", null, null);",
                "  }",
                "  void Old() {",
                "    /* report.Add(\"old-one\", \"m\", null, null); */",
                "    Touch(); // was report.Add(\"old-two\", \"m\", null, null);",
                "    var alias = report;",
                "    alias.Add(\"theta-eight\", \"m\", null, null);",
                "    items.Add(new(\"iota-nine\", \"m\", null, null, none));",
                "    var copy = u with { Code = \"kappa-ten\" };",
                "  }",
                "  void Scoped() { var label = \"not-a-code\"; }",
                "  void Other() { report.Add(label, \"m\", null, null); }",
                "}");
            var (sampleCodes, sampleUnresolved) = ReportCodes(sample);
            var sampleListed = Listed(" One entry. Codes (ordinal order): alpha-one, beta-two (P1), old-code, old-one, old-two, and uncertainty-limit (last).");
            var sampleStale = sampleListed.Where(c => c != "uncertainty-limit" && !sampleCodes.Contains(c)).ToList();
            C(string.Join(",", sampleCodes.OrderBy(c => c, StringComparer.Ordinal)) == "alpha-one,beta-two,delta-four,epsilon-five,eta-seven,gamma-three,theta-eight,zeta-six"
                && string.Join("|", sampleUnresolved.OrderBy(c => c, StringComparer.Ordinal)) == "Pick(flag)|label|new(\"iota-nine\")|with { Code = \"kappa-ten\" }"
                && string.Join(",", sampleListed) == "alpha-one,beta-two,old-code,old-one,old-two,uncertainty-limit" && string.Join(",", sampleStale) == "old-code,old-one,old-two",
                "P6-102: the code scanner finds codes through helpers, ternaries, scoped locals, aliased and other Report variables and new BriefExtractUncertainty; names a target-typed new, a with { Code = } and an out-of-scope local; commented-out calls (line, block, trailing) leave their codes stale",
                "codes " + string.Join(",", sampleCodes.OrderBy(c => c, StringComparer.Ordinal)) + " / unresolved " + string.Join("|", sampleUnresolved.OrderBy(c => c, StringComparer.Ordinal)) + " / listed " + string.Join("|", sampleListed) + " / stale " + string.Join(",", sampleStale));

            // The real source: every code is resolved, every reported code is listed, every listed code is reported, the
            // list is in ordinal order with uncertainty-limit last, and the always-reported codes are reported codes.
            // Why this reads source (P6-111): the code list is a comment, so no behaviour shows it, and the set of codes
            // cad-brief can report is a property of every report.Add in BriefExtract.cs, not of any one drawing; a
            // behaviour check sees only the codes a fixture happens to raise.
            var adapter = Path.Combine(fixtures, "..", "..", "..", "adapters", "cad", "Bim.Cad");
            var extractSource = File.ReadAllText(Path.Combine(adapter, "BriefExtract.cs")).Replace("\r\n", "\n", StringComparison.Ordinal);
            var modelSource = File.ReadAllText(Path.Combine(adapter, "BriefExtractModel.cs")).Replace("\r\n", "\n", StringComparison.Ordinal);
            // No other file names the uncertainty type (the model only declares it and lists it in BriefDraft), so no
            // other file builds one, by name or by a target-typed new.
            var otherSinks = Directory.GetFiles(adapter, "*.cs").Where(f => Path.GetFileName(f) is not ("BriefExtract.cs" or "BriefExtractModel.cs") && Strip(File.ReadAllText(f)).Contains("BriefExtractUncertainty", StringComparison.Ordinal))
                .Select(Path.GetFileName).ToList();
            var modelMentions = System.Text.RegularExpressions.Regex.Matches(Strip(modelSource), "\\bBriefExtractUncertainty\\b").Count;
            if (modelMentions != 2) otherSinks.Add("BriefExtractModel.cs mentions " + modelMentions);
            var (codes, unresolved) = ReportCodes(extractSource);
            var at = modelSource.IndexOf("public sealed record BriefExtractUncertainty(", StringComparison.Ordinal);
            var commentLines = new List<string>();
            var modelLines = at < 0 ? Array.Empty<string>() : modelSource[..at].Split('\n');
            for (var k = modelLines.Length - 2; k >= 0 && modelLines[k].TrimStart().StartsWith("//", StringComparison.Ordinal); k--) commentLines.Insert(0, modelLines[k].TrimStart()[2..]);
            var listed = Listed(string.Join(" ", commentLines));
            var malformed = listed.Where(c => !System.Text.RegularExpressions.Regex.IsMatch(c, "^[a-z]+(-[a-z]+)*$")).ToList();
            var missing = codes.Where(c => !listed.Contains(c)).OrderBy(c => c, StringComparer.Ordinal).ToList();
            var stale = listed.Where(c => !codes.Contains(c)).ToList();
            var ordered = listed.Take(Math.Max(listed.Count - 1, 0)).ToList();
            var unordered = ordered.Zip(ordered.Skip(1)).Where(p => string.CompareOrdinal(p.First, p.Second) >= 0).Select(p => p.First + ">" + p.Second).ToList();
            var alwaysDeclaration = System.Text.RegularExpressions.Regex.Match(extractSource, "AlwaysReported\\s*=\\s*new[^{]*\\{([^}]*)\\}");
            var always = System.Text.RegularExpressions.Regex.Matches(alwaysDeclaration.Groups[1].Value, "\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToList();
            C(codes.Count >= 26 && unresolved.Count == 0 && otherSinks.Count == 0 && malformed.Count == 0 && missing.Count == 0 && stale.Count == 0 && unordered.Count == 0
                && listed.LastOrDefault() == "uncertainty-limit" && codes.Contains("uncertainty-limit") && always.Count >= 6 && always.All(codes.Contains),
                "P6-102: the BriefExtractUncertainty code list matches the codes cad-brief reports (through helpers, ternaries and new BriefExtractUncertainty), none stale, ordinal order, uncertainty-limit last",
                "unresolved " + string.Join("|", unresolved) + " / other files " + string.Join(",", otherSinks) + " / malformed " + string.Join("|", malformed) + " / missing " + string.Join(",", missing)
                + " / stale " + string.Join(",", stale) + " / out of order " + string.Join(",", unordered) + " / always " + string.Join(",", always) + " / codes " + string.Join(",", codes.OrderBy(c => c, StringComparer.Ordinal)) + " / listed " + string.Join(",", listed));
        }
        catch (Exception error) { C(false, "P6-102 unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- P6-103: gradual-underflow chords, vertex messages, huge-radius arc points ----------
        try
        {
            static string Brief(BriefDraft b) => string.Join(";", b.Uncertainties.Select(u => u.Code + " " + string.Join(",", u.Sources.Select(x => x.Handle + "@" + x.At)) + " " + u.ValueSquareMetres + " '" + u.Message + "'"))
                + " rooms " + string.Join(";", b.Rooms.Select(r => (r.Region?.Handle ?? "-") + "@" + r.Region?.At + " " + (r.RegionAreaSquareMetres is { } m2 ? F(m2) : "null")));
            var regionOptions = new BriefExtractOptions { RegionLayers = new[] { "ROOMS" }, MinRegionAreaSquareMetres = 0 };

            // A chord (0,0) -> (3e-162,3e-162): its squared length (1.8e-323) is subnormal, so the plain length is off by
            // about 5 %; the length is taken without squares, so a bulge-1 arc on it has radius exactly half the chord.
            var exact = Math.Sqrt(2) * 3e-162;
            var gradual = DxfGeometry.Segment(0, new Point2(0, 0), new Point2(3e-162, 3e-162), 1);
            C(Math.Abs(new Point2(3e-162, 3e-162).Length / exact - 1) > 1e-3 && gradual.IsArc && Math.Abs(gradual.Radius / (exact / 2) - 1) <= 1e-12,
                "P6-103: a chord (3e-162, 3e-162) whose squared length underflows gradually has its length within 1e-12 relative of the exact value (bulge-1 radius = length / 2)",
                "plain " + F(new Point2(3e-162, 3e-162).Length) + " radius " + F(gradual.Radius) + " expected " + F(exact / 2));

            // A closed polyline with a bulged segment and a vertex that is not a finite number (as an insert whose scale
            // overflows can place one) is reported region-area-non-finite with a message about a vertex, not about a
            // bulge, at its first finite vertex (a non-finite point cannot be a report location).
            var parsed = Read(G("0 LWPOLYLINE|5 V1|8 ROOMS|90 3|70 1|10 0|20 0|42 0.5|10 1|20 0|10 0|20 1"));
            var polyline = parsed.Entities.OfType<DxfPolyline>().Single();
            var inner = parsed with { Entities = new DxfEntity[] { polyline with { Vertices = new[] { new DxfVertex(new Point2(0, 0), 0.5), new DxfVertex(new Point2(double.PositiveInfinity, 0), 0), new DxfVertex(new Point2(0, 1), 0) } } } };
            var first = parsed with { Entities = new DxfEntity[] { polyline with { Provenance = polyline.Provenance with { Handle = "V2" }, Vertices = new[] { new DxfVertex(new Point2(double.NaN, 0), 0.5), new DxfVertex(new Point2(1, 0), 0.5), new DxfVertex(new Point2(0, 1), 0) } } } };
            var ib = BriefExtract.FromDxf(inner, regionOptions);
            var fb = BriefExtract.FromDxf(first, regionOptions);
            bool Vertex(BriefDraft b, string handle, Point2 at) => b.Uncertainties.Count(u => u.Code == "region-area-non-finite") == 1
                && b.Uncertainties.Single(u => u.Code == "region-area-non-finite") is { } v && v.Sources.Single().Handle == handle && v.Sources.Single().At == at
                && v.Message.Contains("vertex", StringComparison.Ordinal) && !v.Message.Contains("bulge", StringComparison.Ordinal) && !b.Uncertainties.Any(u => u.Code == "unlabelled-region");
            C(Vertex(ib, "V1", new Point2(0, 0)) && Vertex(fb, "V2", new Point2(1, 0)),
                "P6-103: a closed outline with a non-finite vertex is reported region-area-non-finite as a vertex, not as a bulge, at its first finite vertex",
                Brief(ib) + " / " + Brief(fb));

            // A unit square whose bottom edge has bulge 1e-100 (radius 2.5e99): its arc points are taken from the chord,
            // not as centre + radius (cos, sin), so every one is within 1e-9 of the chord: the region's box centre is
            // (0.5, 0.5), a label 0.001 above the chord is in it and its area is 1 (the segment area is below rounding).
            var flat = Read(G("0 LWPOLYLINE|5 Q1|8 ROOMS|90 4|70 1|10 0|20 0|42 1e-100|10 1|20 0|10 1|20 1|10 0|20 1") + G("0 TEXT|5 T1|8 T|10 0.5|20 0.001|40 0.01|1 Cocina"));
            var flatSegments = flat.Entities.OfType<DxfPolyline>().Single().Segments();
            var qb = BriefExtract.FromDxf(flat, regionOptions);
            var qRooms = qb.Rooms.Where(r => r.Region?.Handle == "Q1").ToList();
            C(flatSegments[0].IsArc && flatSegments[0].Radius > 1e99 && qRooms.Count == 1 && qRooms[0].Region is { } qRegion
                && Math.Abs(qRegion.At.X - 0.5) <= 1e-9 && Math.Abs(qRegion.At.Y - 0.5) <= 1e-9
                && qRooms[0].RegionAreaSquareMetres is { } qArea && Math.Abs(qArea / 1e-6 - 1) <= 1e-12 && !qb.Uncertainties.Any(u => u.Code == "region-area-non-finite"),
                "P6-103: a unit chord with bulge 1e-100 gives region points within 1e-9 of the chord (box centre (0.5, 0.5), a label 0.001 above it inside, area 1)",
                State(flat) + " / " + Brief(qb));

            // A unit square whose bottom edge has bulge 1e-310 (subnormal; radius 2.5e309 overflows): pinned as a
            // refusal named as a nearly straight arc (region-area-non-finite, the message names a nearly straight bulged
            // segment), never a silent straight edge.
            var subnormal = Read(G("0 LWPOLYLINE|5 Q2|8 ROOMS|90 4|70 1|10 0|20 0|42 1e-310|10 1|20 0|10 1|20 1|10 0|20 1"));
            var sb = BriefExtract.FromDxf(subnormal, regionOptions);
            var sOver = sb.Uncertainties.Where(u => u.Code == "region-area-non-finite").ToList();
            C(sOver.Count == 1 && sOver[0].Sources.Single() is { Handle: "Q2", At: { X: 0, Y: 0 } } && sOver[0].Message.Contains("nearly straight", StringComparison.Ordinal)
                && sOver[0].Message.Contains("bulge", StringComparison.Ordinal) && !sb.Uncertainties.Any(u => u.Code == "unlabelled-region"),
                "P6-103: a unit square with one bulge 1e-310 is pinned: region-area-non-finite named as a nearly straight bulged segment, not a region",
                State(subnormal) + " / " + Brief(sb));
        }
        catch (Exception error) { C(false, "P6-103 unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- P6-104: segment area without squaring the radius, chord-named refusals, exploder arc points ----------
        try
        {
            static string Brief(BriefDraft b) => string.Join(";", b.Uncertainties.Select(u => u.Code + " " + string.Join(",", u.Sources.Select(x => x.Handle + "@" + x.At)) + " " + u.ValueSquareMetres + " '" + u.Message + "'"))
                + " rooms " + string.Join(";", b.Rooms.Select(r => (r.Region?.Handle ?? "-") + "@" + r.Region?.At + " " + (r.RegionAreaSquareMetres is { } m2 ? F(m2) : "null")));
            var regionOptions = new BriefExtractOptions { RegionLayers = new[] { "ROOMS" }, MinRegionAreaSquareMetres = 0 };

            // A unit square (mm, so 1e-6 m2) whose bottom edge has bulge 1e-160 or 1e-300: the radius (2.5e159, 2.5e299)
            // squares to an overflow while theta - sin theta is 0, so R^2 / 2 (theta - sin theta) was NaN. The segment
            // area is taken from the chord without squaring the radius: each is a region of area 1 within 1e-12.
            foreach (var (handle, bulge) in new[] { ("K1", "1e-160"), ("K2", "1e-300"), ("K3", "-1e-160"), ("K4", "-1e-300") })
            {
                var square = Read(G("0 LWPOLYLINE|5 " + handle + "|8 ROOMS|90 4|70 1|10 0|20 0|42 " + bulge + "|10 1|20 0|10 1|20 1|10 0|20 1"));
                var kb = BriefExtract.FromDxf(square, regionOptions);
                var kRegion = kb.Uncertainties.Where(u => u.Code == "unlabelled-region").ToList();
                C(kRegion.Count == 1 && kRegion[0].Sources.Single().Handle == handle && kRegion[0].ValueSquareMetres is { } kArea && Math.Abs(kArea / 1e-6 - 1) <= 1e-12
                    && !kb.Uncertainties.Any(u => u.Code == "region-area-non-finite"),
                    "P6-104: a unit square with one bulge " + bulge + " is a region of area 1 within 1e-12 (segment area from the chord, the radius not squared)",
                    State(square) + " / " + Brief(kb));
            }

            // The segment area from the chord equals R^2 / 2 (theta - sin theta) where that is accurate (theta - sin theta
            // loses about 6e-16 / theta^2 relative to cancellation, so from bulge 0.1 up): bulges 0.1 to 10 (both signs) on
            // a chord of 3 within 1e-12; a bulge-1 arc is a half disc, and a bulge b near 0 on a unit chord has area b / 3.
            foreach (var b in new[] { 0.1, 0.25, 0.5, 0.75, 1, 2, 10, -0.3, -1, -5 })
            {
                var r = 3 * (1 + b * b) / (4 * Math.Abs(b));
                var t = Math.Abs(4 * Math.Atan(b));
                var expected = Math.Sign(b) * r * r / 2 * (t - Math.Sin(t));
                var got = DxfGeometry.SegmentArea(new Point2(1, 1), new Point2(1, 4), b);
                C(Math.Abs(got / expected - 1) <= 1e-12, "P6-104: the segment area of bulge " + F(b) + " on a chord of 3 matches R^2 / 2 (theta - sin theta) within 1e-12",
                    F(got) + " expected " + F(expected));
            }
            C(Math.Abs(DxfGeometry.SegmentArea(new Point2(0, 0), new Point2(2, 0), 1) / (Math.PI / 2) - 1) <= 1e-14
                && Math.Abs(DxfGeometry.SegmentArea(new Point2(0, 0), new Point2(1, 0), 1e-160) / (1e-160 / 3) - 1) <= 1e-12
                && Math.Abs(DxfGeometry.SegmentArea(new Point2(0, 0), new Point2(1, 0), 1e-8) / (1e-8 / 3) - 1) <= 1e-12,
                "P6-104: a bulge-1 segment on a chord of 2 (a half disc of radius 1) has area pi / 2; a bulge b near 0 on a unit chord has area b / 3 within 1e-12",
                F(DxfGeometry.SegmentArea(new Point2(0, 0), new Point2(2, 0), 1)) + " " + F(DxfGeometry.SegmentArea(new Point2(0, 0), new Point2(1, 0), 1e-160)) + " " + F(DxfGeometry.SegmentArea(new Point2(0, 0), new Point2(1, 0), 1e-8)));

            // A tiny bulge on a chord that overflows ((-1e308, 0) -> (1e308, 0)) is refused named for its chord, not as a
            // nearly straight arc whose radius is too large.
            var wideBulge = Read(G("0 LWPOLYLINE|5 K5|8 ROOMS|90 4|70 1|10 -1e308|20 0|42 1e-12|10 1e308|20 0|10 1e308|20 1|10 -1e308|20 1"));
            var wbb = BriefExtract.FromDxf(wideBulge, regionOptions);
            var wbOver = wbb.Uncertainties.Where(u => u.Code == "region-area-non-finite").ToList();
            C(double.IsInfinity(1e308 - -1e308) && wbOver.Count == 1 && wbOver[0].Sources.Single() is { Handle: "K5", At: { X: -1e308, Y: 0 } }
                && wbOver[0].Message.Contains("chord", StringComparison.Ordinal) && wbOver[0].Message.Contains("bulge", StringComparison.Ordinal)
                && !wbOver[0].Message.Contains("nearly straight", StringComparison.Ordinal) && !wbb.Uncertainties.Any(u => u.Code == "unlabelled-region"),
                "P6-104: a tiny bulge on a chord that overflows is refused region-area-non-finite named for its chord, not as nearly straight",
                State(wideBulge) + " / " + Brief(wbb));

            // The exploder tessellates bulges under a non-uniform insert scale: for |bulge| up to 1 the arc points come
            // from the chord, so a bulge 1e-100 (radius 2.5e99) on a unit chord, scaled (2, 1), stays within 1e-9 of its
            // chord (0,0) -> (2,0), where centre + radius (cos, sin) made a full circle of radius 2.5e99. Bulges 0.5 and
            // -0.5 stay on their scaled circles within 1e-9.
            foreach (var (bulge, name) in new[] { (1e-100, "1e-100"), (-1e-100, "-1e-100"), (0.5, "0.5"), (-0.5, "-0.5") })
            {
                var block = G("0 BLOCK|5 B1|8 0|2 FLAT|70 0|10 0|20 0|30 0") + G("0 LWPOLYLINE|5 B3|8 0|90 4|70 1|10 0|20 0|42 " + name + "|10 1|20 0|10 1|20 1|10 0|20 1") + G("0 ENDBLK|5 B2|8 0");
                var placed = Read(G("0 INSERT|5 I1|8 ROOMS|2 FLAT|10 0|20 0|30 0|41 2|42 1"), block);
                var exploded = placed.Explode();
                var outline = exploded.Entities.OfType<DxfPolyline>().ToList();
                var pts = outline.Count == 1 ? outline[0].Vertices.Select(v => v.Point).ToList() : new List<Point2>();
                // Points of the first segment: the vertices between (0,0) and (2,0) in order.
                var edge = pts.TakeWhile(p => p != new Point2(2, 0)).ToList();
                var radius = (1 + bulge * bulge) / (4 * Math.Abs(bulge));
                var offset = (1 - bulge * bulge) / (4 * bulge);
                bool OnArc(Point2 q) => Math.Abs(bulge) < 1e-50
                    ? Math.Abs(q.Y) <= 1e-9 && q.X >= -1e-9 && q.X <= 2 + 1e-9
                    : Math.Abs(Math.Sqrt((q.X / 2 - 0.5) * (q.X / 2 - 0.5) + (q.Y - offset) * (q.Y - offset)) - radius) <= 1e-9 && (bulge > 0 ? q.Y <= 1e-9 : q.Y >= -1e-9);
                C(outline.Count == 1 && exploded.Warnings.Any(w => w.Code == "arc-tessellated") && edge.Count >= 4 && edge[0] == new Point2(0, 0) && pts.Contains(new Point2(2, 0))
                    && edge.All(OnArc) && pts.All(p => double.IsFinite(p.X) && double.IsFinite(p.Y)) && edge.Zip(edge.Skip(1)).All(z => z.Second.X > z.First.X),
                    "P6-104: a polyline with bulge " + name + " under a non-uniform insert scale (2, 1) is tessellated on its arc within 1e-9 (points from the chord), in order",
                    string.Join(" ", pts.Select(p => F(p.X) + "," + F(p.Y))));
            }
        }
        catch (Exception error) { C(false, "P6-104 unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- P6-105: arcs without a finite centre, the radius-underflow branch, exploder straight-drawn bulges ----------
        try
        {
            static string Brief(BriefDraft b) => string.Join(";", b.Uncertainties.Select(u => u.Code + " " + string.Join(",", u.Sources.Select(x => x.Handle + "@" + x.At)) + " " + u.ValueSquareMetres + " '" + u.Message + "'"))
                + " rooms " + string.Join(";", b.Rooms.Select(r => (r.Region?.Handle ?? "-") + "@" + r.Region?.At + " " + (r.RegionAreaSquareMetres is { } m2 ? F(m2) : "null")));
            static string Seg(DxfPolylineSegment s) => s.IsArc + " c " + s.Center + " r " + F(s.Radius);
            var regionOptions = new BriefExtractOptions { RegionLayers = new[] { "ROOMS" }, MinRegionAreaSquareMetres = 0 };

            // A unit square whose bottom edge has bulge 1e-310 stays refused as a nearly straight arc, and the reason is
            // pinned: its centre offset c / 2 (1 - b^2) / (2 b) = 2.5e309 and its radius c (1 + b^2) / (4 b) = 2.5e309
            // overflow, so DxfGeometry.Segment gives the segment no arc (no centre, IsArc false): every reader of the
            // outline's segments sees a straight edge (the exploder keeps the bulge under a uniform insert scale and draws
            // it straight, saying so, only under a non-uniform one), and the brief measures only arcs that the segments have.
            var subnormal = DxfGeometry.Segment(0, new Point2(0, 0), new Point2(1, 0), 1e-310);
            var square = Read(G("0 LWPOLYLINE|5 S1|8 ROOMS|90 4|70 1|10 0|20 0|42 1e-310|10 1|20 0|10 1|20 1|10 0|20 1"));
            var sb = BriefExtract.FromDxf(square, regionOptions);
            var sOver = sb.Uncertainties.Where(u => u.Code == "region-area-non-finite").ToList();
            // P6-106: the overflow is shown by product code, not plain arithmetic: the same chord with bulge 1e-300 still
            // has a centre and a finite radius of about 2.5e299, while bulge 1e-310 has neither (no centre, radius 0).
            var bent = DxfGeometry.Segment(0, new Point2(0, 0), new Point2(1, 0), 1e-300);
            C(subnormal.Center is null && !subnormal.IsArc && subnormal.Radius == 0
                && bent.Center is { } bc && double.IsFinite(bc.X) && double.IsFinite(bc.Y) && double.IsFinite(bent.Radius) && Math.Abs(bent.Radius / 2.5e299 - 1) < 1e-12
                && square.Entities.OfType<DxfPolyline>().Single().Segments()[0].Center is null
                && sOver.Count == 1 && sOver[0].Sources.Single() is { Handle: "S1", At: { X: 0, Y: 0 } } && sOver[0].Message.Contains("nearly straight", StringComparison.Ordinal)
                && sOver[0].Message.Contains("arc radius is too large", StringComparison.Ordinal) && !sb.Uncertainties.Any(u => u.Code == "unlabelled-region"),
                "P6-105: a unit square with one bulge 1e-310 stays refused as nearly straight: its centre and radius (2.5e309) overflow, so its segment has no arc",
                Seg(subnormal) + " / bulge 1e-300 " + Seg(bent) + " / " + Brief(sb));

            // The radius-underflow branch: a bulge-1 chord (0,0) -> (5e-324, 5e-324), about 7e-324 long (its length rounds
            // to one subnormal unit): the radius, length (1 + 1) / 4, is half a unit and rounds to 0, while the centre is
            // finite (for bulge 1 the offset c / 2 (1 - b^2) / (2 b) is exactly 0, so the centre is the chord midpoint).
            // The outline is refused with the message of an arc that cannot be computed, not the nearly straight one.
            var under = DxfGeometry.Segment(0, new Point2(0, 0), new Point2(5e-324, 5e-324), 1);
            var tiny = Read(G("0 LWPOLYLINE|5 U1|8 ROOMS|90 3|70 1|10 0|20 0|42 1|10 5e-324|20 5e-324|10 0|20 1"));
            var ub = BriefExtract.FromDxf(tiny, regionOptions);
            var uOver = ub.Uncertainties.Where(u => u.Code == "region-area-non-finite").ToList();
            C(under.Center is { } uc && double.IsFinite(uc.X) && double.IsFinite(uc.Y) && under.Radius == 0 && tiny.Entities.OfType<DxfPolyline>().Single().Segments()[0] is { Center: not null, Radius: 0 }
                && uOver.Count == 1 && uOver[0].Sources.Single() is { Handle: "U1", At: { X: 0, Y: 0 } } && uOver[0].Message.Contains("arc cannot be computed", StringComparison.Ordinal)
                && !uOver[0].Message.Contains("nearly straight", StringComparison.Ordinal) && !ub.Uncertainties.Any(u => u.Code == "unlabelled-region"),
                "P6-105: a bulge-1 chord of about 1e-323 has a finite centre and a radius that underflows to 0: refused with the arc message (radius-underflow branch)",
                Seg(under) + " / " + Brief(ub));

            // A bulged segment on a chord that overflows ((-1e308, 0) -> (1e308, 0), bulge 1e-310) in an outline whose
            // straight area is finite (height 1e-300) and whose segment area at half scale is finite too: the refusal
            // named for its chord is pinned, as at half scale the segment still has no centre (its radius 1e308 / (4
            // 1e-310) overflows). No bulge can be measured there with a finite centre: on a chord c above MaxValue the
            // segment area is at least about |b| c^2 / 3, finite only for |b| below about 3 / MaxValue, and then even
            // the half-scale radius (c / 2) / (4 |b|) is far above MaxValue.
            var halfChord = DxfGeometry.Segment(0, new Point2(-5e307, 0), new Point2(5e307, 0), 1e-310);
            var halfArea = 4 * DxfGeometry.SegmentArea(new Point2(-5e307, 0), new Point2(5e307, 0), 1e-310);
            var wide = Read(G("0 LWPOLYLINE|5 W1|8 ROOMS|90 4|70 1|10 -1e308|20 0|42 1e-310|10 1e308|20 0|10 1e308|20 1e-300|10 -1e308|20 1e-300"));
            var wb = BriefExtract.FromDxf(wide, regionOptions);
            var wOver = wb.Uncertainties.Where(u => u.Code == "region-area-non-finite").ToList();
            // P6-106: the outline's own segment (product code) has no arc. P6-107: only product values are asserted (Center
            // null, IsArc false, Radius 0); the chord's overflow is shown by the brief's chord-named refusal below.
            var wideSegment = wide.Entities.OfType<DxfPolyline>().Single().Segments()[0];
            C(wideSegment is { Center: null, IsArc: false, Radius: 0 } && halfChord.Center is null && double.IsFinite(halfArea) && halfArea > 0
                && wOver.Count == 1 && wOver[0].Sources.Single() is { Handle: "W1", At: { X: -1e308, Y: 0 } } && wOver[0].Message.Contains("chord", StringComparison.Ordinal)
                && !wOver[0].Message.Contains("nearly straight", StringComparison.Ordinal) && !wb.Uncertainties.Any(u => u.Code == "unlabelled-region"),
                "P6-105: a bulged segment on an overflowing chord (finite area at half scale) stays refused for its chord: at half scale it has no centre either",
                Seg(wideSegment) + " / half " + Seg(halfChord) + " half area " + F(halfArea) + " / " + Brief(wb));

            // P6-110: the SegmentArea comment check of P6-105 is replaced by a behaviour check of the product order below, in P6-110.

            // The exploder under a non-uniform insert scale draws a bulged segment without a finite centre straight (its
            // arc points cannot be placed) and reports it as drawn straight, one warning per segment at the polyline's
            // line: a unit chord with bulge 1e-310 scaled (2, 1) and a chord that overflows scaled (0.5, 1). A bulge 0.5
            // (with a centre) is tessellated without that warning.
            foreach (var (vertices, scale, expected, name) in new (string Vertices, string Scale, Point2[]? Expected, string Name)[]
            {
                ("10 0|20 0|42 1e-310|10 1|20 0|10 1|20 1|10 0|20 1", "41 2|42 1", new[] { new Point2(0, 0), new Point2(2, 0), new Point2(2, 1), new Point2(0, 1) }, "bulge 1e-310"),
                ("10 -1e308|20 0|42 0.5|10 1e308|20 0|10 1e308|20 1|10 -1e308|20 1", "41 0.5|42 1", new[] { new Point2(-5e307, 0), new Point2(5e307, 0), new Point2(5e307, 1), new Point2(-5e307, 1) }, "an overflowing chord"),
                ("10 0|20 0|42 0.5|10 1|20 0|10 1|20 1|10 0|20 1", "41 2|42 1", null, "bulge 0.5"),
            })
            {
                var block = G("0 BLOCK|5 B1|8 0|2 BENT|70 0|10 0|20 0|30 0") + G("0 LWPOLYLINE|5 B3|8 0|90 4|70 1|" + vertices) + G("0 ENDBLK|5 B2|8 0");
                var placed = Read(G("0 INSERT|5 I1|8 ROOMS|2 BENT|10 0|20 0|30 0|" + scale), block);
                var exploded = placed.Explode();
                var outline = exploded.Entities.OfType<DxfPolyline>().ToList();
                var pts = outline.Count == 1 ? outline[0].Vertices.Select(v => v.Point).ToList() : new List<Point2>();
                var tessellated = exploded.Warnings.Where(w => w.Code == "arc-tessellated").ToList();
                var straight = exploded.Warnings.Where(w => w.Code == "arc-drawn-straight").ToList();
                var ok = expected is null
                    ? outline.Count == 1 && tessellated.Count == 1 && straight.Count == 0 && pts.Count > 4
                    : outline.Count == 1 && tessellated.Count == 1 && pts.SequenceEqual(expected) && straight.Count == 1 && straight[0].Line == tessellated[0].Line
                        && straight[0].Message.Contains("drawn straight", StringComparison.Ordinal) && straight[0].Message.Contains("segment 0", StringComparison.Ordinal);
                C(ok, "P6-105: under a non-uniform insert scale a polyline with " + name + (expected is null ? " is tessellated without arc-drawn-straight" : " is drawn straight and reported arc-drawn-straight"),
                    string.Join(" ", pts.Select(p => F(p.X) + "," + F(p.Y))) + " / " + string.Join(";", exploded.Warnings.Select(w => w.Code + "@" + I(w.Line) + " " + w.Message)));
            }
        }
        catch (Exception error) { C(false, "P6-105 unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- P6-106: uniform-scale pin, arc-drawn-straight wording, comment scope ----------
        try
        {
            var block = G("0 BLOCK|5 B1|8 0|2 BENT|70 0|10 0|20 0|30 0") + G("0 LWPOLYLINE|5 B3|8 0|90 4|70 1|10 0|20 0|42 1e-310|10 1|20 0|10 1|20 1|10 0|20 1") + G("0 ENDBLK|5 B2|8 0");
            static string Warnings(DxfExplodedDrawing x) => string.Join(";", x.Warnings.Select(w => w.Code + "@" + w.Line.ToString(CultureInfo.InvariantCulture) + " " + w.Message));

            // Under a uniform insert scale (a similarity, mirrored or not) the exploder keeps the polyline's bulges and
            // tessellates nothing: the unit square with one bulge 1e-310 gets neither arc-drawn-straight nor
            // arc-tessellated. Its vertices are scaled exactly, its bulge is kept (negated under the mirror) and its placed
            // segment still has no centre, so every reader sees the same straight edge as before the insert.
            foreach (var (scale, expected, bulge, name) in new (string Scale, Point2[] Expected, double Bulge, string Name)[]
            {
                ("41 2|42 2", new[] { new Point2(0, 0), new Point2(2, 0), new Point2(2, 2), new Point2(0, 2) }, 1e-310, "scale (2, 2)"),
                ("41 -2|42 2", new[] { new Point2(0, 0), new Point2(-2, 0), new Point2(-2, 2), new Point2(0, 2) }, -1e-310, "mirrored scale (-2, 2)"),
            })
            {
                var placed = Read(G("0 INSERT|5 I1|8 ROOMS|2 BENT|10 0|20 0|30 0|" + scale), block);
                var exploded = placed.Explode();
                var outline = exploded.Entities.OfType<DxfPolyline>().ToList();
                var pts = outline.Count == 1 ? outline[0].Vertices.Select(v => v.Point).ToList() : new List<Point2>();
                var bulges = outline.Count == 1 ? outline[0].Vertices.Select(v => v.Bulge).ToList() : new List<double>();
                var ok = outline.Count == 1 && pts.SequenceEqual(expected) && bulges.SequenceEqual(new[] { bulge, 0.0, 0.0, 0.0 })
                    && outline[0].Segments()[0] is { Center: null, IsArc: false }
                    && !exploded.Warnings.Any(w => w.Code == "arc-drawn-straight" || w.Code == "arc-tessellated");
                C(ok, "P6-106: under a uniform insert scale, " + name + ", the bulge-1e-310 polyline keeps its bulge with no arc-drawn-straight and no arc-tessellated warning",
                    string.Join(" ", pts.Select(p => F(p.X) + "," + F(p.Y))) + " bulges " + string.Join(",", bulges.Select(b => F(b))) + " / " + Warnings(exploded));
            }

            // Under a non-uniform insert scale the arc-drawn-straight message says the segment's chord, centre or radius
            // is not finite (the overflowing-chord case of P6-105 is reported with the same code).
            var bentPlaced = Read(G("0 INSERT|5 I1|8 ROOMS|2 BENT|10 0|20 0|30 0|41 2|42 1"), block).Explode();
            var drawnStraight = bentPlaced.Warnings.Where(w => w.Code == "arc-drawn-straight").ToList();
            C(drawnStraight.Count == 1 && drawnStraight[0].Message.Contains("its chord, centre or radius is not finite", StringComparison.Ordinal)
                && drawnStraight[0].Message.Contains("segment 0", StringComparison.Ordinal) && drawnStraight[0].Message.Contains("drawn straight under a non-uniform insert scale", StringComparison.Ordinal)
                && !drawnStraight[0].Message.Contains("centre or radius overflows", StringComparison.Ordinal),
                "P6-106: the arc-drawn-straight message says its chord, centre or radius is not finite", Warnings(bentPlaced));

            // P6-109 (replaces the P6-106 BriefExtract comment check): the exploder draws such a segment straight only under
            // a non-uniform insert scale, so the brief of that drawing reads the straight outline as a region (no
            // region-area-non-finite) and lists the arc-tessellated and arc-drawn-straight explode-warnings, in that order;
            // under a uniform scale the brief has no explode-warning (pinned in P6-107).
            var bentBrief = BriefExtract.FromDxf(Read(G("0 INSERT|5 I1|8 ROOMS|2 BENT|10 0|20 0|30 0|41 2|42 1"), block),
                new BriefExtractOptions { RegionLayers = new[] { "ROOMS" }, MinRegionAreaSquareMetres = 0, IncludeBlockRegions = true });
            var bentOutline = bentPlaced.Entities.OfType<DxfPolyline>().ToList();
            C(bentOutline.Count == 1 && bentOutline[0].Vertices.All(v => v.Bulge == 0)
                && bentBrief.Uncertainties.Where(e => e.Code == "explode-warning").Select(e => e.Message.Split(" at line ", 2)[0])
                    .SequenceEqual(new[] { "arc-tessellated", "arc-drawn-straight" })
                && !bentBrief.Uncertainties.Any(e => e.Code == "region-area-non-finite")
                && bentBrief.Uncertainties.Count(e => e.Code == "unlabelled-region") == 1,
                "P6-109: under a non-uniform insert scale the bulge-1e-310 square is drawn straight, and its brief reads a region after the arc-tessellated and arc-drawn-straight explode-warnings",
                string.Join(";", bentBrief.Uncertainties.Select(e => e.Code + " '" + e.Message + "'")));
        }
        catch (Exception error) { C(false, "P6-106 unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- P6-107: uniform scales that remove a centre, a rotated uniform insert, briefs of exploded results ----------
        try
        {
            static string XWarnings(DxfExplodedDrawing x) => string.Join(";", x.Warnings.Select(w => w.Code + "@" + w.Line.ToString(CultureInfo.InvariantCulture) + " " + w.Message));
            static string XBrief(BriefDraft b) => string.Join(";", b.Uncertainties.Select(e => e.Code + " " + string.Join(",", e.Sources.Select(x => x.Handle + "@" + x.At)) + " '" + e.Message + "'"))
                + " rooms " + string.Join(";", b.Rooms.Select(r => (r.Region?.Handle ?? "-") + " " + (r.RegionAreaSquareMetres is { } m2 ? F(m2) : "null")));
            static string XBlock(string bulge) => G("0 BLOCK|5 B1|8 0|2 BENT|70 0|10 0|20 0|30 0") + G("0 LWPOLYLINE|5 B3|8 0|90 4|70 1|10 0|20 0|42 " + bulge + "|10 1|20 0|10 1|20 1|10 0|20 1") + G("0 ENDBLK|5 B2|8 0");
            // Block regions are read (IncludeBlockRegions): the outlines here are all drawn through an insert.
            var xOptions = new BriefExtractOptions { RegionLayers = new[] { "ROOMS" }, MinRegionAreaSquareMetres = 0, IncludeBlockRegions = true };
            // The brief of an exploded outline whose bottom segment has no centre: one region-area-non-finite at the
            // placed polyline's first vertex (0, 0), named as nearly straight, and no region.
            static bool NearlyStraightRefusal(BriefDraft b) =>
                b.Uncertainties.Count(e => e.Code == "region-area-non-finite") == 1
                && b.Uncertainties.Single(e => e.Code == "region-area-non-finite") is { } refusal
                && refusal.Sources.Single() is { Handle: "B3", At: { X: 0, Y: 0 } }
                && refusal.Message.Contains("nearly straight", StringComparison.Ordinal) && refusal.Message.Contains("arc radius is too large", StringComparison.Ordinal)
                && !b.Rooms.Any(r => r.Region is not null) && !b.Uncertainties.Any(e => e.Code == "unlabelled-region");

            // A unit square with bulge 1e-300 has a centre in its block (radius about 2.5e299); a uniform insert scale 1e10
            // keeps the bulge but makes the chord 1e10 long, so the placed centre offset and radius (about 2.5e309)
            // overflow and the placed segment has no centre. The exploder says so with one arc-centre-lost warning for
            // segment 0 at the polyline's line, and the brief of the drawing refuses the outline as a nearly straight arc.
            var xBefore = DxfGeometry.Segment(0, new Point2(0, 0), new Point2(1, 0), 1e-300);
            var xLarge = Read(G("0 INSERT|5 I1|8 ROOMS|2 BENT|10 0|20 0|30 0|41 1e10|42 1e10"), XBlock("1e-300"));
            var xLargeExploded = xLarge.Explode();
            var xLargeOutline = xLargeExploded.Entities.OfType<DxfPolyline>().ToList();
            var xLost = xLargeExploded.Warnings.Where(w => w.Code == "arc-centre-lost").ToList();
            var xLargeBrief = BriefExtract.FromDxf(xLarge, xOptions);
            // Without IncludeBlockRegions the outline is not read as a region, but the warning still reaches the brief.
            var xDefaultBrief = BriefExtract.FromDxf(xLarge, new BriefExtractOptions { RegionLayers = new[] { "ROOMS" }, MinRegionAreaSquareMetres = 0 });
            C(xBefore.Center is not null && xLargeOutline.Count == 1
                && xLargeOutline[0].Vertices.Select(v => v.Point).SequenceEqual(new[] { new Point2(0, 0), new Point2(1e10, 0), new Point2(1e10, 1e10), new Point2(0, 1e10) })
                && xLargeOutline[0].Vertices.Select(v => v.Bulge).SequenceEqual(new[] { 1e-300, 0.0, 0.0, 0.0 })
                && xLargeOutline[0].Segments()[0] is { Center: null, IsArc: false }
                && xLost.Count == 1 && xLost[0].Line == xLargeOutline[0].Provenance.Line && xLost[0].Message.Contains("segment 0", StringComparison.Ordinal)
                && xLost[0].Message.Contains("centre or radius is not finite", StringComparison.Ordinal)
                && !xLargeExploded.Warnings.Any(w => w.Code == "arc-drawn-straight" || w.Code == "arc-tessellated")
                && NearlyStraightRefusal(xLargeBrief)
                && xLargeBrief.Uncertainties.Count(e => e.Code == "explode-warning") == 1
                && xLargeBrief.Uncertainties.Single(e => e.Code == "explode-warning").Message.StartsWith("arc-centre-lost at line ", StringComparison.Ordinal)
                && xDefaultBrief.Uncertainties.Count(e => e.Code == "explode-warning") == 1 && !xDefaultBrief.Uncertainties.Any(e => e.Code == "region-area-non-finite"),
                "P6-107: a bulge 1e-300 under a uniform insert scale 1e10 (finite centre before, none after) is warned arc-centre-lost and its brief refuses it as nearly straight",
                XWarnings(xLargeExploded) + " / " + XBrief(xLargeBrief) + " / default " + XBrief(xDefaultBrief));

            // A uniform scale that keeps every centre gives no arc-centre-lost: bulge 1e-300 scaled (2, 2) and bulge 0.5
            // scaled (1e10, 1e10) keep their arcs; and the bulge-1e-310 square, which has no centre in its block either,
            // gets no such warning under (2, 2).
            foreach (var (xBulge, xScale) in new[] { ("1e-300", "41 2|42 2"), ("0.5", "41 1e10|42 1e10"), ("1e-310", "41 2|42 2") })
            {
                var xKept = Read(G("0 INSERT|5 I1|8 ROOMS|2 BENT|10 0|20 0|30 0|" + xScale), XBlock(xBulge)).Explode();
                C(!xKept.Warnings.Any(w => w.Code == "arc-centre-lost" || w.Code == "arc-drawn-straight" || w.Code == "arc-tessellated"),
                    "P6-107: bulge " + xBulge + " under the uniform insert scale " + xScale + " gives no arc-centre-lost warning", XWarnings(xKept));
            }

            // A rotated uniform insert (rotation 30, scale (2, 2)) of the bulge-1e-310 square: the polyline keeps its bulge,
            // its vertices are the rotated and scaled corners within 1e-12, segment 0 has no centre and there is no
            // arc-drawn-straight, arc-tessellated or arc-centre-lost warning; its brief refuses it as nearly straight.
            var xRotated = Read(G("0 INSERT|5 I1|8 ROOMS|2 BENT|10 0|20 0|30 0|41 2|42 2|50 30"), XBlock("1e-310"));
            var xRotatedExploded = xRotated.Explode();
            var xRotatedOutline = xRotatedExploded.Entities.OfType<DxfPolyline>().ToList();
            var xRoot3 = Math.Sqrt(3);
            var xCorners = new[] { new Point2(0, 0), new Point2(xRoot3, 1), new Point2(xRoot3 - 1, 1 + xRoot3), new Point2(-1, xRoot3) };
            var xRotatedPoints = xRotatedOutline.Count == 1 ? xRotatedOutline[0].Vertices.Select(v => v.Point).ToList() : new List<Point2>();
            var xRotatedBrief = BriefExtract.FromDxf(xRotated, xOptions);
            C(xRotatedOutline.Count == 1 && xRotatedPoints.Count == 4
                && xRotatedPoints.Zip(xCorners).All(z => Math.Abs(z.First.X - z.Second.X) <= 1e-12 && Math.Abs(z.First.Y - z.Second.Y) <= 1e-12)
                && xRotatedPoints[0] == new Point2(0, 0)
                && xRotatedOutline[0].Vertices.Select(v => v.Bulge).SequenceEqual(new[] { 1e-310, 0.0, 0.0, 0.0 })
                && xRotatedOutline[0].Segments()[0] is { Center: null, IsArc: false }
                && !xRotatedExploded.Warnings.Any(w => w.Code == "arc-drawn-straight" || w.Code == "arc-tessellated" || w.Code == "arc-centre-lost")
                && NearlyStraightRefusal(xRotatedBrief) && !xRotatedBrief.Uncertainties.Any(e => e.Code == "explode-warning"),
                "P6-107: a rotated uniform insert (30 degrees, scale 2) of the bulge-1e-310 square keeps its bulge, corners within 1e-12, with no arc-drawn-straight",
                string.Join(" ", xRotatedPoints.Select(p => F(p.X) + "," + F(p.Y))) + " / " + XWarnings(xRotatedExploded) + " / " + XBrief(xRotatedBrief));

            // BriefExtract on the exploded uniform-scale (2, 2) result of P6-106 (mirrored or not): the outline is refused
            // as nearly straight at the placed first vertex, with no explode-warning (the exploder said nothing).
            foreach (var xScale in new[] { "41 2|42 2", "41 -2|42 2" })
            {
                var xUniformBrief = BriefExtract.FromDxf(Read(G("0 INSERT|5 I1|8 ROOMS|2 BENT|10 0|20 0|30 0|" + xScale), XBlock("1e-310")), xOptions);
                C(NearlyStraightRefusal(xUniformBrief) && !xUniformBrief.Uncertainties.Any(e => e.Code == "explode-warning"),
                    "P6-107: BriefExtract on the bulge-1e-310 square exploded under the uniform insert scale " + xScale + " refuses it as nearly straight, without explode-warning",
                    XBrief(xUniformBrief));
            }

        }
        catch (Exception error) { C(false, "P6-107 unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- P6-108: mirrored lost centres, centres that appear, the refusal of a bulge above 1e-9 ----------
        try
        {
            static string YWarnings(DxfExplodedDrawing x) => string.Join(";", x.Warnings.Select(w => w.Code + "@" + w.Line.ToString(CultureInfo.InvariantCulture) + " " + w.Message));
            static string YBrief(BriefDraft b) => string.Join(";", b.Uncertainties.Select(e => e.Code + " " + string.Join(",", e.Sources.Select(x => x.Handle + "@" + x.At)) + " '" + e.Message + "'"));
            static string YSeg(DxfPolylineSegment s) => "centre " + (s.Center is { } c ? F(c.X) + "," + F(c.Y) : "null") + " radius " + F(s.Radius) + " arc " + s.IsArc;
            // A closed square of the given side whose bottom edge has the given bulge, in block BENT.
            static string YBlock(string side, string bulge) => G("0 BLOCK|5 B1|8 0|2 BENT|70 0|10 0|20 0|30 0")
                + G("0 LWPOLYLINE|5 B3|8 0|90 4|70 1|10 0|20 0|42 " + bulge + "|10 " + side + "|20 0|10 " + side + "|20 " + side + "|10 0|20 " + side) + G("0 ENDBLK|5 B2|8 0");
            static DxfDrawing YPlaced(string scale, string block) => Read(G("0 INSERT|5 I1|8 ROOMS|2 BENT|10 0|20 0|30 0|" + scale), block);
            var yOptions = new BriefExtractOptions { RegionLayers = new[] { "ROOMS" }, MinRegionAreaSquareMetres = 0, IncludeBlockRegions = true };
            static bool Lost(DxfExplodedDrawing x, DxfPolyline outline) =>
                x.Warnings.Count(w => w.Code == "arc-centre-lost") == 1 && x.Warnings.Single(w => w.Code == "arc-centre-lost") is { } lost
                && lost.Line == outline.Provenance.Line && lost.Message.Contains("segment 0", StringComparison.Ordinal)
                && !x.Warnings.Any(w => w.Code == "arc-drawn-straight" || w.Code == "arc-tessellated");
            static bool Refused(BriefDraft b, string phrase) =>
                b.Uncertainties.Count(e => e.Code == "region-area-non-finite") == 1
                && b.Uncertainties.Single(e => e.Code == "region-area-non-finite") is { } refusal
                && refusal.Sources.Single() is { Handle: "B3", At: { X: 0, Y: 0 } } && refusal.Message == phrase
                && !b.Uncertainties.Any(e => e.Code == "unlabelled-region");
            const string NearlyStraight = "a closed outline has a nearly straight bulged segment (bulge at most 1e-9 in size) whose arc radius is too large for double precision, so it is not a region";
            const string ArcNotComputed = "a closed outline has a bulged segment whose arc cannot be computed in double precision (its centre, radius or points overflow or underflow), so it is not a region";

            // The unit square with bulge 1e-300 under a mirrored uniform scale (-1e10, 1e10): the corners are mirrored, the
            // bulge negated, and the placed segment 0 has no centre (offset -2.5e309 overflows), so it is warned
            // arc-centre-lost once at the polyline's line, and the brief refuses it as nearly straight with the warning.
            var yMirror = YPlaced("41 -1e10|42 1e10", YBlock("1", "1e-300"));
            var yMirrorExploded = yMirror.Explode();
            var yMirrorOutline = yMirrorExploded.Entities.OfType<DxfPolyline>().ToList();
            var yMirrorBrief = BriefExtract.FromDxf(yMirror, yOptions);
            C(yMirrorOutline.Count == 1
                && yMirrorOutline[0].Vertices.Select(v => v.Point).SequenceEqual(new[] { new Point2(0, 0), new Point2(-1e10, 0), new Point2(-1e10, 1e10), new Point2(0, 1e10) })
                && yMirrorOutline[0].Vertices.Select(v => v.Bulge).SequenceEqual(new[] { -1e-300, 0.0, 0.0, 0.0 })
                && yMirrorOutline[0].Segments()[0] is { Center: null, IsArc: false, Radius: 0 }
                && Lost(yMirrorExploded, yMirrorOutline[0])
                && Refused(yMirrorBrief, NearlyStraight)
                && yMirrorBrief.Uncertainties.Count(e => e.Code == "explode-warning") == 1
                && yMirrorBrief.Uncertainties.Single(e => e.Code == "explode-warning").Message.StartsWith("arc-centre-lost at line ", StringComparison.Ordinal),
                "P6-108: the bulge-1e-300 square under the mirrored scale (-1e10, 1e10) warns arc-centre-lost once and is refused nearly straight",
                (yMirrorOutline.Count == 1 ? YSeg(yMirrorOutline[0].Segments()[0]) : "outlines " + I(yMirrorOutline.Count)) + " / " + YWarnings(yMirrorExploded) + " / " + YBrief(yMirrorBrief));

            // The unit square with bulge 1e-310 under a uniform scale 1e-10: its block segment has no centre, and the placed
            // one has none either, because the centre offset factor (1 - b^2) / (2 b) = 1 / 2e-310 overflows whatever the
            // chord (its radius 1e-10 / 4e-310 = 2.5e299 alone would be finite). The reading: corners scaled exactly, the
            // bulge kept, no arc warning, refused nearly straight without explode-warning.
            var yBlockSubnormal = DxfGeometry.Segment(0, new Point2(0, 0), new Point2(1, 0), 1e-310);
            var yDown = YPlaced("41 1e-10|42 1e-10", YBlock("1", "1e-310"));
            var yDownExploded = yDown.Explode();
            var yDownOutline = yDownExploded.Entities.OfType<DxfPolyline>().ToList();
            var yDownBrief = BriefExtract.FromDxf(yDown, yOptions);
            C(yBlockSubnormal is { Center: null, Radius: 0 } && yDownOutline.Count == 1
                && yDownOutline[0].Vertices.Select(v => v.Point).SequenceEqual(new[] { new Point2(0, 0), new Point2(1e-10, 0), new Point2(1e-10, 1e-10), new Point2(0, 1e-10) })
                && yDownOutline[0].Vertices.Select(v => v.Bulge).SequenceEqual(new[] { 1e-310, 0.0, 0.0, 0.0 })
                && yDownOutline[0].Segments()[0] is { Center: null, IsArc: false, Radius: 0 }
                && !yDownExploded.Warnings.Any(w => w.Code == "arc-centre-lost" || w.Code == "arc-drawn-straight" || w.Code == "arc-tessellated")
                && Refused(yDownBrief, NearlyStraight) && !yDownBrief.Uncertainties.Any(e => e.Code == "explode-warning"),
                "P6-108: the bulge-1e-310 square under the uniform scale 1e-10 gains no centre (its offset factor overflows), gives no arc warning and is refused nearly straight",
                (yDownOutline.Count == 1 ? YSeg(yDownOutline[0].Segments()[0]) : "outlines " + I(yDownOutline.Count)) + " / " + YWarnings(yDownExploded) + " / " + YBrief(yDownBrief));

            // A centre that does appear: a square of side 1e10 with bulge 1e-300 has none in its block (offset 2.5e309
            // overflows); under a uniform scale 1e-10 its chord is 1 and its placed segment has the centre (0.5, 2.5e299)
            // and radius 2.5e299 (within 1e-12). The exploder does not warn (only lost centres are reported) and the brief
            // reads it as a region (unlabelled) with no refusal.
            var yWide = YPlaced("41 1e-10|42 1e-10", YBlock("1e10", "1e-300"));
            var yWideBlock = DxfGeometry.Segment(0, new Point2(0, 0), new Point2(1e10, 0), 1e-300);
            var yWideExploded = yWide.Explode();
            var yWideOutline = yWideExploded.Entities.OfType<DxfPolyline>().ToList();
            var yWideBrief = BriefExtract.FromDxf(yWide, yOptions);
            var yWideSegment = yWideOutline.Count == 1 ? yWideOutline[0].Segments()[0] : null;
            C(yWideBlock.Center is null && yWideSegment is { Center: { } yc, IsArc: true }
                && yWideOutline[0].Vertices.Select(v => v.Point).SequenceEqual(new[] { new Point2(0, 0), new Point2(1e10 * 1e-10, 0), new Point2(1e10 * 1e-10, 1e10 * 1e-10), new Point2(0, 1e10 * 1e-10) })
                && Math.Abs(yc.X - 0.5) <= 1e-12 && Math.Abs(yc.Y / 2.5e299 - 1) <= 1e-12 && Math.Abs(yWideSegment.Radius / 2.5e299 - 1) <= 1e-12
                && !yWideExploded.Warnings.Any(w => w.Code == "arc-centre-lost" || w.Code == "arc-drawn-straight" || w.Code == "arc-tessellated")
                && !yWideBrief.Uncertainties.Any(e => e.Code == "region-area-non-finite" || e.Code == "explode-warning")
                && yWideBrief.Uncertainties.Count(e => e.Code == "unlabelled-region") == 1
                && yWideBrief.Uncertainties.Single(e => e.Code == "unlabelled-region").Sources.Single().Handle == "B3",
                "P6-108: a bulge-1e-300 square of side 1e10 gains a centre under the uniform scale 1e-10, unwarned, and its brief reads a region",
                (yWideSegment is null ? "outlines " + I(yWideOutline.Count) : YSeg(yWideSegment)) + " / block " + YSeg(yWideBlock) + " / " + YWarnings(yWideExploded) + " / " + YBrief(yWideBrief));

            // A bulge above 1e-9 that loses its centre: a square of side 1e151 with bulge 1e-8 has a centre in its block
            // (radius 2.5e158); under a uniform scale 1e150 its chord is 1e301 and its offset and radius (2.5e308)
            // overflow. It is warned arc-centre-lost once, and the brief refuses it with the message of an arc that cannot
            // be computed (not as nearly straight, its bulge being above 1e-9), after the explode-warning.
            var yHuge = YPlaced("41 1e150|42 1e150", YBlock("1e151", "1e-8"));
            var yHugeBlock = DxfGeometry.Segment(0, new Point2(0, 0), new Point2(1e151, 0), 1e-8);
            var yHugeExploded = yHuge.Explode();
            var yHugeOutline = yHugeExploded.Entities.OfType<DxfPolyline>().ToList();
            var yHugeBrief = BriefExtract.FromDxf(yHuge, yOptions);
            C(yHugeBlock.Center is not null && yHugeOutline.Count == 1
                && yHugeOutline[0].Vertices.Select(v => v.Point).SequenceEqual(new[] { new Point2(0, 0), new Point2(1e150 * 1e151, 0), new Point2(1e150 * 1e151, 1e150 * 1e151), new Point2(0, 1e150 * 1e151) })
                && yHugeOutline[0].Vertices.Select(v => v.Bulge).SequenceEqual(new[] { 1e-8, 0.0, 0.0, 0.0 })
                && yHugeOutline[0].Segments()[0] is { Center: null, IsArc: false, Radius: 0 }
                && Lost(yHugeExploded, yHugeOutline[0])
                && Refused(yHugeBrief, ArcNotComputed)
                && yHugeBrief.Uncertainties.Count(e => e.Code == "explode-warning") == 1
                && yHugeBrief.Uncertainties.Single(e => e.Code == "explode-warning").Message.StartsWith("arc-centre-lost at line ", StringComparison.Ordinal),
                "P6-108: a bulge 1e-8 that loses its centre under the uniform scale 1e150 is warned arc-centre-lost and refused as an arc that cannot be computed",
                "block " + YSeg(yHugeBlock) + " / " + (yHugeOutline.Count == 1 ? YSeg(yHugeOutline[0].Segments()[0]) : "outlines " + I(yHugeOutline.Count)) + " / " + YWarnings(yHugeExploded) + " / " + YBrief(yHugeBrief));

            // P6-110: the BriefExtract phrase check of P6-108 is replaced by a behaviour check of the brief below, in P6-110.
        }
        catch (Exception error) { C(false, "P6-108 unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- P6-109: huge uniform scales read as conformal, centres that appear under a downscale ----------
        try
        {
            static string ZWarnings(DxfExplodedDrawing x) => string.Join(";", x.Warnings.Select(w => w.Code + "@" + w.Line.ToString(CultureInfo.InvariantCulture) + " " + w.Message));
            static string ZSeg(DxfPolylineSegment s) => "centre " + (s.Center is { } c ? F(c.X) + "," + F(c.Y) : "null") + " radius " + F(s.Radius) + " arc " + s.IsArc;
            static string ZOutline(DxfPolyline o) => string.Join(" ", o.Vertices.Select(v => F(v.Point.X) + "," + F(v.Point.Y) + " b " + F(v.Bulge))) + " / " + ZSeg(o.Segments()[0]);
            // A closed square of the given side whose bottom edge has the given bulge, in block BENT.
            static string ZBlock(string side, string bulge) => G("0 BLOCK|5 B1|8 0|2 BENT|70 0|10 0|20 0|30 0")
                + G("0 LWPOLYLINE|5 B3|8 0|90 4|70 1|10 0|20 0|42 " + bulge + "|10 " + side + "|20 0|10 " + side + "|20 " + side + "|10 0|20 " + side) + G("0 ENDBLK|5 B2|8 0");
            static DxfExplodedDrawing ZExplode(string scale, string block) => Read(G("0 INSERT|5 I1|8 ROOMS|2 BENT|10 0|20 0|30 0|" + scale), block).Explode();
            static bool ZNoArcWarning(DxfExplodedDrawing x) => !x.Warnings.Any(w => w.Code is "arc-centre-lost" or "arc-drawn-straight" or "arc-tessellated");

            // A uniform insert scale of 1e200 squares to an overflow (1e400) in its matrix entries; it is still a similarity,
            // so a circle of radius 1 stays a circle (centre (0, 0), radius 1e200), never tessellated.
            var zCircle = ZExplode("41 1e200|42 1e200", G("0 BLOCK|5 B1|8 0|2 BENT|70 0|10 0|20 0|30 0|0 CIRCLE|5 B3|8 0|10 0|20 0|30 0|40 1|0 ENDBLK|5 B2|8 0"));
            var zCircles = zCircle.Entities.OfType<DxfCircle>().ToList();
            C(zCircles.Count == 1 && !zCircle.Entities.OfType<DxfPolyline>().Any() && zCircles[0].Center == new Point2(0, 0) && zCircles[0].Radius == 1e200 && ZNoArcWarning(zCircle),
                "P6-109: a circle of radius 1 under the uniform insert scale 1e200 stays a circle of radius 1e200 without arc-tessellated",
                string.Join(";", zCircle.Entities.Select(e => e.GetType().Name + (e is DxfCircle c ? " " + F(c.Center.X) + "," + F(c.Center.Y) + " r " + F(c.Radius) : ""))) + " / " + ZWarnings(zCircle));

            // The squares under 1e200 (and mirrored, -1e200 in x): corners scaled exactly, bulges kept (negated under the
            // mirror), nothing tessellated and never arc-drawn-straight. Bulge 0.5 keeps its arc (radius 6.25e199);
            // bulge 1e-300 had a centre in its block and loses it (offset about 2.5e499), so arc-centre-lost once at the
            // polyline's line; bulge 1e-310 had none in its block, so no warning.
            foreach (var (zScale, zSign, zBulge, zArc, zLost) in new (string Scale, double Sign, double Bulge, bool Arc, bool Lost)[]
            {
                ("41 1e200|42 1e200", 1, 0.5, true, false),
                ("41 1e200|42 1e200", 1, 1e-300, false, true),
                ("41 1e200|42 1e200", 1, 1e-310, false, false),
                ("41 -1e200|42 1e200", -1, 0.5, true, false),
                ("41 -1e200|42 1e200", -1, 1e-300, false, true),
            })
            {
                var zExploded = ZExplode(zScale, ZBlock("1", zBulge.ToString("R", CultureInfo.InvariantCulture)));
                var zOutline = zExploded.Entities.OfType<DxfPolyline>().ToList();
                var zLostWarnings = zExploded.Warnings.Where(w => w.Code == "arc-centre-lost").ToList();
                var zOk = zOutline.Count == 1
                    && zOutline[0].Vertices.Select(v => v.Point).SequenceEqual(new[] { new Point2(0, 0), new Point2(zSign * 1e200, 0), new Point2(zSign * 1e200, 1e200), new Point2(0, 1e200) })
                    && zOutline[0].Vertices.Select(v => v.Bulge).SequenceEqual(new[] { zSign * zBulge, 0.0, 0.0, 0.0 })
                    && zOutline[0].Segments()[0].IsArc == zArc && (zOutline[0].Segments()[0].Center is not null) == zArc
                    && !zExploded.Warnings.Any(w => w.Code is "arc-drawn-straight" or "arc-tessellated")
                    && zLostWarnings.Count == (zLost ? 1 : 0)
                    && zLostWarnings.All(w => w.Line == zOutline[0].Provenance.Line && w.Message.Contains("segment 0", StringComparison.Ordinal));
                C(zOk, "P6-109: under the uniform insert scale " + zScale + " the square with bulge " + F(zBulge) + " is kept as a similarity"
                    + (zArc ? " with its arc" : zLost ? " with one arc-centre-lost" : " without warning") + ", never arc-tessellated or arc-drawn-straight",
                    (zOutline.Count == 1 ? ZOutline(zOutline[0]) : "outlines " + I(zOutline.Count)) + " / " + ZWarnings(zExploded));
            }

            // A centre that appears under a downscale: the square of side 1e10 with bulge 1e-300 has no centre in its block
            // (offset 2.5e309 overflows); under (1e-10, 1e-10) or the mirrored (-1e-10, 1e-10) its chord is 1 and its
            // placed segment has the centre (+-0.5, 2.5e299) and radius 2.5e299 (within 1e-12), its vertex bulges are
            // 1e-300 (negated under the mirror), 0, 0, 0, and nothing is warned (only lost centres are reported); the brief
            // reads it as one unlabelled region, without refusal or explode-warning.
            foreach (var (zScale, zSign) in new[] { ("41 1e-10|42 1e-10", 1.0), ("41 -1e-10|42 1e-10", -1.0) })
            {
                var zDrawing = Read(G("0 INSERT|5 I1|8 ROOMS|2 BENT|10 0|20 0|30 0|" + zScale), ZBlock("1e10", "1e-300"));
                var zExploded = zDrawing.Explode();
                var zOutline = zExploded.Entities.OfType<DxfPolyline>().ToList();
                var zSegment = zOutline.Count == 1 ? zOutline[0].Segments()[0] : null;
                var zBrief = BriefExtract.FromDxf(zDrawing, new BriefExtractOptions { RegionLayers = new[] { "ROOMS" }, MinRegionAreaSquareMetres = 0, IncludeBlockRegions = true });
                var zSide = 1e10 * 1e-10;
                C(DxfGeometry.Segment(0, new Point2(0, 0), new Point2(1e10, 0), 1e-300).Center is null
                    && zSegment is { Center: { } zc, IsArc: true }
                    && zOutline[0].Vertices.Select(v => v.Point).SequenceEqual(new[] { new Point2(0, 0), new Point2(zSign * zSide, 0), new Point2(zSign * zSide, zSide), new Point2(0, zSide) })
                    && zOutline[0].Vertices.Select(v => v.Bulge).SequenceEqual(new[] { zSign * 1e-300, 0.0, 0.0, 0.0 })
                    && Math.Abs(zc.X - zSign * 0.5) <= 1e-12 && Math.Abs(zc.Y / 2.5e299 - 1) <= 1e-12 && Math.Abs(zSegment.Radius / 2.5e299 - 1) <= 1e-12
                    && ZNoArcWarning(zExploded)
                    && !zBrief.Uncertainties.Any(e => e.Code is "region-area-non-finite" or "explode-warning")
                    && zBrief.Uncertainties.Count(e => e.Code == "unlabelled-region") == 1,
                    "P6-109: a centre appears under the downscale " + zScale + " (side 1e10, bulge 1e-300), unwarned, with its vertex bulges kept, and the brief reads a region",
                    (zOutline.Count == 1 ? ZOutline(zOutline[0]) : "outlines " + I(zOutline.Count)) + " / " + ZWarnings(zExploded)
                    + " / " + string.Join(";", zBrief.Uncertainties.Select(e => e.Code + " '" + e.Message + "'")));
            }
        }
        catch (Exception error) { C(false, "P6-109 unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- P6-110: determinant sign, rotated huge inserts, huge text heights, tiny uniform scales ----------
        try
        {
            static string TWarnings(DxfExplodedDrawing x) => string.Join(";", x.Warnings.Select(w => w.Code + "@" + w.Line.ToString(CultureInfo.InvariantCulture) + " " + w.Message));
            static bool TNear(double got, double expected) => Math.Abs(got / expected - 1) <= 1e-12;
            static bool TAngle(double got, double expected) { var d = Math.Abs(got - expected) % 360; return Math.Min(d, 360 - d) <= 1e-9; }
            static string TEntity(DxfEntity e) => e switch
            {
                DxfCircle c => "CIRCLE " + F(c.Center.X) + "," + F(c.Center.Y) + " r " + F(c.Radius),
                DxfArc a => "ARC " + F(a.Center.X) + "," + F(a.Center.Y) + " r " + F(a.Radius) + " " + F(a.StartAngleDegrees) + ".." + F(a.EndAngleDegrees),
                DxfPolyline o => "POLY " + string.Join(" ", o.Vertices.Select(v => F(v.Point.X) + "," + F(v.Point.Y) + " b " + F(v.Bulge))) + " arc0 " + o.Segments()[0].IsArc,
                DxfAttribute t => "ATTRIB " + F(t.Insertion.X) + "," + F(t.Insertion.Y) + " h " + F(t.Height) + " rot " + F(t.RotationDegrees),
                DxfText t => "TEXT " + F(t.Insertion.X) + "," + F(t.Insertion.Y) + " h " + F(t.Height) + " rot " + F(t.RotationDegrees),
                _ => e.GetType().Name,
            };
            static string TAll(DxfExplodedDrawing x) => string.Join(" ; ", x.Entities.Select(TEntity)) + " / " + TWarnings(x);
            static DxfExplodedDrawing TExplode(string scale, string block) => Read(G("0 INSERT|5 I1|8 ROOMS|2 SHAPES|10 0|20 0|30 0|" + scale), block).Explode();
            // Block SHAPES: a unit circle centred (1, 0), a unit arc 0..90 centred (0, 0) and a unit square whose bottom
            // edge has bulge 0.5.
            var tShapes = G("0 BLOCK|5 B1|8 0|2 SHAPES|70 0|10 0|20 0|30 0") + G("0 CIRCLE|5 B3|8 0|10 1|20 0|30 0|40 1") + G("0 ARC|5 B4|8 0|10 0|20 0|30 0|40 1|50 0|51 90")
                + G("0 LWPOLYLINE|5 B5|8 0|90 4|70 1|10 0|20 0|42 0.5|10 1|20 0|10 1|20 1|10 0|20 1") + G("0 ENDBLK|5 B2|8 0");

            // Affine.Determinant keeps its sign when the products of its entries overflow: (1e200, 1e200, 1e200, 2e200)
            // has determinant 1e400 (positive, never inf - inf = NaN) and (1e200, 2e200, 1e200, 1e200) -1e400.
            var tPositive = new Affine(1e200, 1e200, 1e200, 2e200, 0, 0).Determinant;
            var tNegative = new Affine(1e200, 2e200, 1e200, 1e200, 0, 0).Determinant;
            C(tPositive > 0 && tNegative < 0,
                "P6-110: Affine.Determinant keeps its sign when its products overflow (1e400 positive, -1e400 negative, never NaN)",
                F(tPositive) + " / " + F(tNegative));
            // The sign is exact for any finite entries, also when they span a wide range or both products overflow or
            // underflow: (1e300, 0, 0, -1e-300) has determinant -1 and (2^1000, 2, 2, 2^-1000) -3 (both mirrored);
            // with e = 1 + 2^-52, (1e200, 1e200 e, 1e200, 1e200) and (1e-200, 1e-200, 1e-200 e, 1e-200) are mirrored
            // (their products differ in the last place only) and (1e200, 1e200, 1e200, 1e200 e) is not.
            var tUlp = 1 + Math.ScaleB(1.0, -52);
            var tSigns = new (Affine M, bool Mirrored)[]
            {
                (new Affine(1e300, 0, 0, -1e-300, 0, 0), true),
                (new Affine(Math.ScaleB(1.0, 1000), 2, 2, Math.ScaleB(1.0, -1000), 0, 0), true),
                (new Affine(1e200, 1e200 * tUlp, 1e200, 1e200, 0, 0), true),
                (new Affine(1e-200, 1e-200, 1e-200 * tUlp, 1e-200, 0, 0), true),
                (new Affine(1e200, 1e200, 1e200, 1e200 * tUlp, 0, 0), false),
                (new Affine(1e-200, 1e-200, 1e-200, 1e-200 * tUlp, 0, 0), false),
            };
            var tSignMisses = tSigns.Where(x => x.M.IsMirrored != x.Mirrored || !(x.Mirrored ? x.M.Determinant < 0 : x.M.Determinant > 0))
                .Select(x => "(" + F(x.M.A) + ", " + F(x.M.B) + ", " + F(x.M.C) + ", " + F(x.M.D) + ") mirrored " + x.M.IsMirrored + " det " + F(x.M.Determinant)).ToList();
            C(tSignMisses.Count == 0,
                "P6-110: Affine.IsMirrored and the sign of Affine.Determinant are exact for entries over a wide range and for products that both overflow or underflow",
                string.Join("; ", tSignMisses));

            // A rotated (30 degrees) insert scaled 1e200, plain, mirrored in x, and the mirrored one scaled 1e-200 (whose
            // determinant products underflow to zero): the circle stays a circle (radius s, centre s (cos 30, sin 30),
            // mirrored -s (cos 30, sin 30)), the arc keeps its arc (30..120; mirrored 120..210, ends swapped), the square
            // keeps bulge 0.5 (negated under the mirror) with its arc, and nothing is warned.
            var tCos = Math.Cos(Math.PI / 6);
            foreach (var (tScale, tSign, tSize) in new[] { ("41 1e200|42 1e200|50 30", 1.0, 1e200), ("41 -1e200|42 1e200|50 30", -1.0, 1e200), ("41 -1e-200|42 1e-200|50 30", -1.0, 1e-200) })
            {
                var tExploded = TExplode(tScale, tShapes);
                var tCircles = tExploded.Entities.OfType<DxfCircle>().ToList();
                var tArcs = tExploded.Entities.OfType<DxfArc>().ToList();
                var tOutlines = tExploded.Entities.OfType<DxfPolyline>().ToList();
                C(tCircles.Count == 1 && tArcs.Count == 1 && tOutlines.Count == 1 && tExploded.Warnings.Count == 0
                    && TNear(tCircles[0].Radius, tSize) && TNear(tCircles[0].Center.X, tSign * tSize * tCos) && TNear(tCircles[0].Center.Y, tSign * tSize * 0.5)
                    && TNear(tArcs[0].Radius, tSize) && TAngle(tArcs[0].StartAngleDegrees, tSign > 0 ? 30 : 120) && TAngle(tArcs[0].EndAngleDegrees, tSign > 0 ? 120 : 210)
                    && tOutlines[0].Vertices.Select(v => v.Bulge).SequenceEqual(new[] { tSign * 0.5, 0.0, 0.0, 0.0 }) && tOutlines[0].Segments()[0].IsArc,
                    "P6-110: under the rotated insert " + tScale + " a circle, an arc and a bulge-0.5 square keep their arcs, " + (tSign > 0 ? "unmirrored" : "mirrored") + ", without warning",
                    TAll(tExploded));
            }

            // Text and attribute heights under an insert scaled 1e200 (rotated 30, plain and mirrored): a TEXT of height
            // 2 and a constant ATTDEF of height 3 at (1, 0) are placed at s (cos 30, sin 30) (mirrored -s (cos 30, sin 30))
            // with heights 2e200 and 3e200 (not infinite) and rotation 30 (mirrored 210).
            var tLabels = G("0 BLOCK|5 B1|8 0|2 SHAPES|70 2|10 0|20 0|30 0") + G("0 TEXT|5 B3|8 0|10 1|20 0|30 0|40 2|1 Cocina")
                + G("0 ATTDEF|5 B4|8 0|10 1|20 0|30 0|40 3|1 Living|3 Name|2 NAME|70 2") + G("0 ENDBLK|5 B2|8 0");
            foreach (var (tScale, tSign) in new[] { ("41 1e200|42 1e200|50 30", 1.0), ("41 -1e200|42 1e200|50 30", -1.0) })
            {
                var tExploded = TExplode(tScale, tLabels);
                var tTexts = tExploded.Entities.OfType<DxfText>().ToList();
                var tAttributes = tExploded.Entities.OfType<DxfAttribute>().ToList();
                C(tTexts.Count == 1 && tAttributes.Count == 1
                    && TNear(tTexts[0].Height, 2e200) && TNear(tAttributes[0].Height, 3e200)
                    && TNear(tTexts[0].Insertion.X, tSign * 1e200 * tCos) && TNear(tTexts[0].Insertion.Y, tSign * 0.5e200)
                    && TNear(tAttributes[0].Insertion.X, tSign * 1e200 * tCos) && TNear(tAttributes[0].Insertion.Y, tSign * 0.5e200)
                    && TAngle(tTexts[0].RotationDegrees, tSign > 0 ? 30 : 210) && TAngle(tAttributes[0].RotationDegrees, tSign > 0 ? 30 : 210),
                    "P6-110: under the insert " + tScale + " a TEXT of height 2 and a constant ATTDEF of height 3 have heights 2e200 and 3e200",
                    TAll(tExploded));
            }

            // A uniform scale 1e-200 is a similarity (a circle stays a circle of radius 1e-200, unwarned); (1e300, 1e-300)
            // is not (the circle is tessellated with one arc-tessellated warning).
            var tTiny = TExplode("41 1e-200|42 1e-200", tShapes);
            var tTinyCircles = tTiny.Entities.OfType<DxfCircle>().ToList();
            C(Affine.Scale(1e-200, 1e-200).IsConformal && tTinyCircles.Count == 1 && TNear(tTinyCircles[0].Radius, 1e-200) && TNear(tTinyCircles[0].Center.X, 1e-200) && tTinyCircles[0].Center.Y == 0
                && tTiny.Entities.OfType<DxfArc>().Count() == 1 && tTiny.Warnings.Count == 0,
                "P6-110: a circle under the uniform insert scale 1e-200 stays a circle of radius 1e-200, unwarned", TAll(tTiny));
            var tSkew = TExplode("41 1e300|42 1e-300", tShapes);
            C(!Affine.Scale(1e300, 1e-300).IsConformal && !tSkew.Entities.OfType<DxfCircle>().Any() && !tSkew.Entities.OfType<DxfArc>().Any()
                && tSkew.Warnings.Count(w => w.Code == "arc-tessellated") >= 2,
                "P6-110: the insert scale (1e300, 1e-300) is not a similarity: its circle and arc are tessellated with arc-tessellated", TAll(tSkew));

            // The SegmentArea product order, by behaviour: a chord of 1e200 with bulge 1e-250 has the finite area
            // c^2 b / 3 = 1e150 / 3 (c^2 alone overflows).
            var tArea = DxfGeometry.SegmentArea(new Point2(0, 0), new Point2(1e200, 0), 1e-250);
            C(TNear(tArea, 1e150 / 3), "P6-110: a chord of 1e200 with bulge 1e-250 has the segment area 1e150 / 3 (its square alone overflows)", F(tArea));

            // The arc-centre-lost explode-warning in the brief, by behaviour: the bulge-1e-300 unit square under the
            // uniform insert scale 1e200 is listed once as an explode-warning starting "arc-centre-lost at line ".
            var tLost = Read(G("0 INSERT|5 I1|8 ROOMS|2 BENT|10 0|20 0|30 0|41 1e200|42 1e200"),
                G("0 BLOCK|5 B1|8 0|2 BENT|70 0|10 0|20 0|30 0") + G("0 LWPOLYLINE|5 B3|8 0|90 4|70 1|10 0|20 0|42 1e-300|10 1|20 0|10 1|20 1|10 0|20 1") + G("0 ENDBLK|5 B2|8 0"));
            var tLostBrief = BriefExtract.FromDxf(tLost, new BriefExtractOptions { RegionLayers = new[] { "ROOMS" }, MinRegionAreaSquareMetres = 0, IncludeBlockRegions = true });
            var tLostWarnings = tLostBrief.Uncertainties.Where(e => e.Code == "explode-warning").ToList();
            C(tLostWarnings.Count == 1 && tLostWarnings[0].Message.StartsWith("arc-centre-lost at line ", StringComparison.Ordinal),
                "P6-110: the brief lists the centre lost under the uniform insert scale 1e200 once as an arc-centre-lost explode-warning",
                string.Join(";", tLostBrief.Uncertainties.Select(e => e.Code + " '" + e.Message + "'")));
        }
        catch (Exception error) { C(false, "P6-110 unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- P6-111: subnormal and extreme determinant entries, one rounding, signed tiny steps ----------
        try
        {
            static string UMatrix(Affine m) => "(" + F(m.A) + ", " + F(m.B) + ", " + F(m.C) + ", " + F(m.D) + ")";
            var uEps = double.Epsilon;
            var uMax = double.MaxValue;
            var uBelow = Math.BitDecrement(uMax);
            // Subnormal and plus or minus MaxValue entries: Determinant is exact A D - B C rounded once (an infinity past
            // MaxValue, plus or minus double.Epsilon when it is nonzero but rounds to zero) and IsMirrored is its sign.
            // (eps, eps, eps, 3 eps) has determinant 2 eps^2, which rounds to zero: it is eps, not mirrored.
            var uCases = new (Affine M, double Det, bool Mirrored)[]
            {
                (new Affine(uEps, uEps, uEps, 3 * uEps, 0, 0), uEps, false),
                (new Affine(uEps, 3 * uEps, uEps, uEps, 0, 0), -uEps, true),
                (new Affine(uEps, uEps, uEps, uEps, 0, 0), 0, false),
                (new Affine(uEps, 0, 0, -uEps, 0, 0), -uEps, true),
                (new Affine(uMax, 0, 0, uEps, 0, 0), uMax * uEps, false),
                (new Affine(-uMax, 0, 0, uEps, 0, 0), -(uMax * uEps), true),
                (new Affine(uMax, uEps, uMax, uEps, 0, 0), 0, false),
                (new Affine(uMax, uEps, uMax, 2 * uEps, 0, 0), uMax * uEps, false),
                (new Affine(uMax, -uMax, uMax, uMax, 0, 0), double.PositiveInfinity, false),
                (new Affine(uMax, uMax, uMax, -uMax, 0, 0), double.NegativeInfinity, true),
                (new Affine(uMax, uMax, uMax, uMax, 0, 0), 0, false),
                (new Affine(-uMax, uMax, uMax, -uMax, 0, 0), 0, false),
                (new Affine(uMax, uMax, uMax, uBelow, 0, 0), double.NegativeInfinity, true),
                (new Affine(uMax, uBelow, uMax, uMax, 0, 0), double.PositiveInfinity, false),
                (new Affine(uMax, 0, 0, uMax, 0, 0), double.PositiveInfinity, false),
                (new Affine(uMax, 0, 0, -uMax, 0, 0), double.NegativeInfinity, true),
                (new Affine(0, uMax, uMax, 0, 0, 0), double.NegativeInfinity, true),
            };
            var uMisses = uCases.Where(x => !x.M.Determinant.Equals(x.Det) || x.M.IsMirrored != x.Mirrored)
                .Select(x => UMatrix(x.M) + " det " + F(x.M.Determinant) + " (expected " + F(x.Det) + ") mirrored " + x.M.IsMirrored).ToList();
            C(uMisses.Count == 0,
                "P6-111: Affine.Determinant and IsMirrored for subnormal and plus or minus MaxValue entries ((eps, eps, eps, 3 eps) has det eps, not mirrored; MaxValue products saturate to a signed infinity)",
                string.Join("; ", uMisses));

            // One rounding where the result underflows. (a 2^-537, 0, 0, d 2^-537) with a = 0x12265C 2^-20 and
            // d = 0x15283EE6665579 2^-52 has a d just below 1.5 (it rounds to 1.5), so its determinant is just below
            // 1.5 eps: rounded once it is eps (as A * D is), rounded twice it would be 2 eps. With p = (1 + 2^-52) 2^-480,
            // q = 2^-480 and r = (1 + 2^-51) 2^-480, (p, q, r, p) has the determinant 2^-1064 exactly (p^2 rounded alone
            // would be q r and the difference 0) and (q, p, p, r) -2^-1064.
            var uA = Math.ScaleB(0x12265C, -557);
            var uD = Math.ScaleB(0x15283EE6665579L, -589);
            var uTwice = new Affine(uA, 0, 0, uD, 0, 0);
            var uP = Math.ScaleB(1 + Math.ScaleB(1.0, -52), -480);
            var uQ = Math.ScaleB(1.0, -480);
            var uR = Math.ScaleB(1 + Math.ScaleB(1.0, -51), -480);
            var uCancel = new Affine(uP, uQ, uR, uP, 0, 0);
            var uCancelMirror = new Affine(uQ, uP, uP, uR, 0, 0);
            C(uA * uD == uEps && uTwice.Determinant == uEps && !uTwice.IsMirrored
                && uCancel.Determinant == Math.ScaleB(1.0, -1064) && !uCancel.IsMirrored
                && uCancelMirror.Determinant == -Math.ScaleB(1.0, -1064) && uCancelMirror.IsMirrored,
                "P6-111: Affine.Determinant rounds once where its result underflows (a product just below 1.5 eps is eps, not 2 eps) and keeps a cancellation exact (2^-1064, not eps)",
                F(uA * uD) + " / " + F(uTwice.Determinant) + " / " + F(uCancel.Determinant) + " / " + F(uCancelMirror.Determinant));

            // A deterministic sample whose oracle is IEEE arithmetic itself: with B = C = 0 the determinant is A * D (one
            // rounding; plus or minus eps where A * D rounds to zero), the products spanning the subnormal range; and with
            // 26-bit mantissas both products are exact, so A * D - B * C is rounded once (near cancellations included).
            var uRandom = new Random(111);
            var uSampleMisses = new List<string>();
            for (var uK = 0; uK < 4000; uK++)
            {
                var uEa = uRandom.Next(-560, -479);
                var uEd = uRandom.Next(-1100, -979) - uEa;
                var uX = Math.ScaleB((double)uRandom.NextInt64(1L << 52, 1L << 53) * (uRandom.Next(2) == 0 ? -1 : 1), uEa - 52);
                var uY = Math.ScaleB((double)uRandom.NextInt64(1L << 52, 1L << 53) * (uRandom.Next(2) == 0 ? -1 : 1), uEd - 52);
                var uOne = new Affine(uX, 0, 0, uY, 0, 0);
                var uOneExpected = uX * uY == 0 ? Math.Sign(uX) * Math.Sign(uY) * uEps : uX * uY;
                if (!uOne.Determinant.Equals(uOneExpected) || uOne.IsMirrored != uOneExpected < 0)
                    uSampleMisses.Add(UMatrix(uOne) + " det " + F(uOne.Determinant) + " (expected " + F(uOneExpected) + ")");
                var uMa = uRandom.Next(1 << 25, 1 << 26);
                var uMd = uRandom.Next(1 << 25, 1 << 26);
                var uDelta = uRandom.Next(-8, 9);
                var uS = uRandom.Next(-1073, -1039);
                var uKa = uRandom.Next(-560, -499);
                var uKb = uRandom.Next(-560, -499);
                var uTwo = new Affine(Math.ScaleB(uMa, uKa), Math.ScaleB(uMa, uKb), Math.ScaleB(uMd + uDelta, uS - uKb), Math.ScaleB(uMd, uS - uKa), 0, 0);
                var uTwoExpected = uTwo.A * uTwo.D - uTwo.B * uTwo.C;
                if (!uTwo.Determinant.Equals(uTwoExpected) || uTwo.IsMirrored != uTwoExpected < 0)
                    uSampleMisses.Add(UMatrix(uTwo) + " det " + F(uTwo.Determinant) + " (expected " + F(uTwoExpected) + ")");
            }
            C(uSampleMisses.Count == 0,
                "P6-111: Affine.Determinant is A * D rounded once over 4000 products spanning the subnormal range, and A D - B C rounded once over 4000 exact-product near cancellations",
                I(uSampleMisses.Count) + " misses: " + string.Join("; ", uSampleMisses.Take(5)));
        }
        catch (Exception error) { C(false, "P6-111 unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- P6-112: half-epsilon ties, signed zero determinants, normal-range cancellation, one magnitude read ----------
        try
        {
            static string VMatrix(Affine m) => "(" + F(m.A) + ", " + F(m.B) + ", " + F(m.C) + ", " + F(m.D) + ")";
            static string VBits(double x) => F(x) + (double.IsNegative(x) ? " (negative)" : " (positive)");
            var vEps = double.Epsilon;

            // A nonzero determinant of at most half of double.Epsilon, ties included, is plus or minus double.Epsilon:
            // (eps, 0, 0, 1/2) has the determinant eps/2 exactly, which IEEE rounds to zero (ties to even, as eps * 0.5
            // is 0), and it is eps; (eps, 0, 0, -1/2) and (0, eps, 1/2, 0) are -eps and mirrored; (eps, 0, 0, 3/2) is the
            // tie 1.5 eps, which rounds to even 2 eps.
            var vCases = new (Affine M, double Det, bool Mirrored)[]
            {
                (new Affine(vEps, 0, 0, 0.5, 0, 0), vEps, false),
                (new Affine(vEps, 0, 0, -0.5, 0, 0), -vEps, true),
                (new Affine(0, vEps, 0.5, 0, 0, 0), -vEps, true),
                (new Affine(vEps, 0, 0, 1.5, 0, 0), 2 * vEps, false),
            };
            var vMisses = vCases.Where(x => !x.M.Determinant.Equals(x.Det) || x.M.IsMirrored != x.Mirrored)
                .Select(x => VMatrix(x.M) + " det " + F(x.M.Determinant) + " (expected " + F(x.Det) + ") mirrored " + x.M.IsMirrored).ToList();
            C(vEps * 0.5 == 0 && vMisses.Count == 0,
                "P6-112: an Affine.Determinant of exactly half of double.Epsilon is plus or minus double.Epsilon (the tie is included), and 1.5 eps rounds to even 2 eps",
                F(vEps * 0.5) + " / " + string.Join("; ", vMisses));

            // An exactly zero determinant is +0, also where the plain A * D - B * C gives -0: (-1, 0, 0, 0) has
            // -1 * 0 - 0 * 0 = -0 - 0 = -0, and (0, 0, 0, -1) too; none is mirrored.
            var vZeros = new[]
            {
                new Affine(-1, 0, 0, 0, 0, 0),
                new Affine(0, 0, 0, -1, 0, 0),
                new Affine(1, 1, 1, 1, 0, 0),
                new Affine(-1, 1, 1, -1, 0, 0),
                new Affine(-double.MaxValue, 0, 0, 0, 0, 0),
                new Affine(-vEps, 0, 0, 0, 0, 0),
            };
            static double VPlain(Affine m) => m.A * m.D - m.B * m.C;
            var vPlainNegative = double.IsNegative(VPlain(vZeros[0])) && double.IsNegative(VPlain(vZeros[1]));
            var vZeroMisses = vZeros.Where(m => m.Determinant != 0 || double.IsNegative(m.Determinant) || m.IsMirrored)
                .Select(m => VMatrix(m) + " det " + VBits(m.Determinant) + " mirrored " + m.IsMirrored).ToList();
            C(vPlainNegative && vZeroMisses.Count == 0,
                "P6-112: an exactly zero Affine.Determinant is +0, also where A * D - B * C gives -0 ((-1, 0, 0, 0) and (0, 0, 0, -1)), and is not mirrored",
                "plain " + VBits(VPlain(vZeros[0])) + " / " + string.Join("; ", vZeroMisses));

            // P6-110's review read Determinant as bit-identical to A * D - B * C whenever no product over- or underflows;
            // that is not so where the difference cancels an inexact product, also in the normal range: with
            // p = 1 + 2^-52 and r = 1 + 2^-51, (p, 1, r, p) has the determinant 2^-104 exactly (p^2 rounds to r, so
            // A * D - B * C is 0) and (1, p, p, r) -2^-104. Where both products are exact the two agree (P6-111 sample).
            var vP = 1 + Math.ScaleB(1.0, -52);
            var vR = 1 + Math.ScaleB(1.0, -51);
            var vCancel = new Affine(vP, 1, vR, vP, 0, 0);
            var vCancelMirror = new Affine(1, vP, vP, vR, 0, 0);
            C(VPlain(vCancel) == 0
                && vCancel.Determinant == Math.ScaleB(1.0, -104) && !vCancel.IsMirrored
                && vCancelMirror.Determinant == -Math.ScaleB(1.0, -104) && vCancelMirror.IsMirrored,
                "P6-112: Affine.Determinant is the exact A D - B C rounded once, not A * D - B * C, also in the normal range ((1 + 2^-52, 1, 1 + 2^-51, 1 + 2^-52) has det 2^-104, the plain formula 0)",
                F(VPlain(vCancel)) + " / " + F(vCancel.Determinant) + " / " + F(vCancelMirror.Determinant));

            // Why this reads source: what it checks is the comment beside Determinant (the half-epsilon tie and the +0
            // choice are stated there), which no behaviour shows; the values are pinned by the behaviour checks above.
            // How many times each product is split is counted by P6-113 below, over the whole file.
            var vAdapter = Path.Combine(fixtures, "..", "..", "..", "adapters", "cad", "Bim.Cad");
            var vSource = File.ReadAllText(Path.Combine(vAdapter, "DxfGeometry.cs")).Replace("\r\n", "\n", StringComparison.Ordinal);
            var vAt = vSource.IndexOf("    public double Determinant\n", StringComparison.Ordinal);
            var vCommentLines = new List<string>();
            if (vAt >= 0)
            {
                var vLines = vSource[..vAt].TrimEnd('\n').Split('\n');
                for (var vK = vLines.Length - 1; vK >= 0 && vLines[vK].TrimStart().StartsWith("//", StringComparison.Ordinal); vK--)
                    vCommentLines.Insert(0, vLines[vK].TrimStart()[2..].Trim());
            }
            var vComment = string.Join(" ", vCommentLines);
            C(vAt >= 0
                && vComment.Contains("at most half of double.Epsilon (ties included)", StringComparison.Ordinal)
                && !vComment.Contains("below half of double.Epsilon", StringComparison.Ordinal)
                && vComment.Contains("exactly zero determinant is +0", StringComparison.Ordinal),
                "P6-112: the Determinant comment states the half-epsilon tie and the +0 choice",
                "comment: " + vComment);
        }
        catch (Exception error) { C(false, "P6-112 unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- P6-113: one exact sign source, -0 entries, the sign over random finite entries ----------
        try
        {
            static string WMatrix(Affine m) => "(" + F(m.A) + ", " + F(m.B) + ", " + F(m.C) + ", " + F(m.D) + ")";

            // -0 entries: the plain A * D - B * C of the first two is -0; every determinant is +0 and none is mirrored.
            var wZeros = new[]
            {
                new Affine(-0.0, 0, 0, 1, 0, 0),
                new Affine(1, 0, 0, -0.0, 0, 0),
                new Affine(0, -0.0, 1, 0, 0, 0),
                new Affine(0, 1, -0.0, 0, 0, 0),
                new Affine(-0.0, -0.0, -0.0, -0.0, 0, 0),
                new Affine(-0.0, -0.0, double.MaxValue, -double.MaxValue, 0, 0),
            };
            static double WPlain(Affine m) => m.A * m.D - m.B * m.C;
            var wPlainNegative = double.IsNegative(WPlain(wZeros[0])) && double.IsNegative(WPlain(wZeros[1]));
            var wZeroMisses = wZeros.Where(m => m.Determinant != 0 || double.IsNegative(m.Determinant) || m.IsMirrored)
                .Select(m => WMatrix(m) + " det " + F(m.Determinant) + " mirrored " + m.IsMirrored).ToList();
            C(wPlainNegative && wZeroMisses.Count == 0,
                "P6-113: a zero Affine.Determinant with -0 entries is +0, also where A * D - B * C gives -0 ((-0.0, 0, 0, 1) and (1, 0, 0, -0.0)), and is not mirrored",
                "plain " + F(WPlain(wZeros[0])) + " " + F(WPlain(wZeros[1])) + " / " + string.Join("; ", wZeroMisses));

            // The signs of Determinant and IsMirrored against an oracle that shares no code with them: every finite double
            // is an integer times 2^-1074, so the sign of A D - B C is that of an integer. The entries are random bit
            // patterns (any exponent) or signed zeros, subnormals and MaxValue; every other matrix is a near cancellation
            // (B and C are A and D or a neighbour).
            static System.Numerics.BigInteger WInteger(double x)
            {
                var bits = BitConverter.DoubleToInt64Bits(x);
                var at = (int)((bits >> 52) & 0x7FF);
                var mantissa = (bits & ((1L << 52) - 1)) | (at == 0 ? 0L : 1L << 52);
                return new System.Numerics.BigInteger(bits < 0 ? -mantissa : mantissa) << (Math.Max(at, 1) - 1);
            }
            var wRandom = new Random(113);
            var wSpecial = new[] { 0.0, -0.0, double.Epsilon, -double.Epsilon, double.MaxValue, -double.MaxValue };
            double WEntry()
            {
                if (wRandom.Next(8) == 0) return wSpecial[wRandom.Next(wSpecial.Length)];
                while (true)
                {
                    var x = BitConverter.Int64BitsToDouble(wRandom.NextInt64(long.MinValue, long.MaxValue));
                    if (double.IsFinite(x)) return x;
                }
            }
            double WNear(double x)
            {
                var y = wRandom.Next(3) switch { 0 => Math.BitDecrement(x), 1 => Math.BitIncrement(x), _ => x };
                return double.IsFinite(y) ? y : x;
            }
            var wMisses = new List<string>();
            int wPositive = 0, wNegative = 0, wZero = 0;
            for (var wK = 0; wK < 4000; wK++)
            {
                double wA = WEntry(), wD = WEntry();
                var wM = wK % 2 == 0 ? new Affine(wA, WEntry(), WEntry(), wD, 0, 0) : new Affine(wA, WNear(wA), WNear(wD), wD, 0, 0);
                var wSign = (WInteger(wM.A) * WInteger(wM.D) - WInteger(wM.B) * WInteger(wM.C)).Sign;
                if (wSign > 0) wPositive++;
                else if (wSign < 0) wNegative++;
                else wZero++;
                if (Math.Sign(wM.Determinant) != wSign || wM.IsMirrored != wSign < 0)
                    wMisses.Add(WMatrix(wM) + " det " + F(wM.Determinant) + " mirrored " + wM.IsMirrored + " (expected sign " + I(wSign) + ")");
            }
            C(wPositive > 100 && wNegative > 100 && wZero > 100 && wMisses.Count == 0,
                "P6-113: the sign of Affine.Determinant and Affine.IsMirrored are the exact sign of A D - B C over 4000 random finite matrices (near cancellations, signed zeros, subnormals and MaxValue included)",
                I(wPositive) + " / " + I(wNegative) + " / " + I(wZero) + ", " + I(wMisses.Count) + " misses: " + string.Join("; ", wMisses.Take(5)));

            // Why this reads source: that Determinant and IsMirrored share one exact difference, so each product is split
            // in one place, shows in no behaviour. Comments and all white space are dropped first, so spacing is free.
            var wSource = File.ReadAllText(Path.Combine(fixtures, "..", "..", "..", "adapters", "cad", "Bim.Cad", "DxfGeometry.cs"));
            var wCode = string.Concat(string.Concat(wSource.Split('\n')
                .Select(l => { var k = l.IndexOf("//", StringComparison.Ordinal); return k < 0 ? l : l[..k]; })).Where(ch => !char.IsWhiteSpace(ch)));
            int WCount(string part) => wCode.Split(part).Length - 1;
            C(WCount("Magnitude(A,D)") == 1 && WCount("Magnitude(B,C)") == 1,
                "P6-113: Affine.Determinant and Affine.IsMirrored share one exact difference: Magnitude(A, D) and Magnitude(B, C) are each read in one place",
                "Magnitude(A, D) " + I(WCount("Magnitude(A,D)")) + " Magnitude(B, C) " + I(WCount("Magnitude(B,C)")));
        }
        catch (Exception error) { C(false, "P6-113 unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- typed warnings: knots, weights, degrees, counts, not finite, fit points only, non-planar ----------
        try
        {
            var kinds = Read(Spline("N1", "0", 1, 8, new[] { (0.0, 0.0, 0.0), (100.0, 0.0, 10.0) }, line01) + Spline("N2", "0", 1, 8, new[] { (0.0, 0.0, 5.0), (100.0, 0.0, 5.0) }, line01)
                + Spline("F1", "0", 3, 8, Array.Empty<(double, double, double)>(), Array.Empty<double>(), fit: P(0, 0, 100, 0, 200, 50)) + G("0 SPLINE|5 E1|8 0|70 8|71 3|72 0|73 0|74 0") + Line("L"));
            C(Handles(kinds.Entities) == "N2,L" && Unsupported(kinds) == "N1:SPLINE:spline-non-planar,F1:SPLINE:spline-fit-only" && Codes(kinds) == "spline-non-planar,spline-fit-only,entity-invalid",
                "a spline off a horizontal plane and a fit-point-only spline are typed unsupported once each; one without points is entity-invalid", State(kinds));
            var degrees = Read(Spline("D1", "0", 0, 8, P(0, 0, 100, 0), new double[] { 0, 1, 2 }) + Spline("D2", "0", 12, 8, P(0, 0, 100, 0), Enumerable.Range(0, 15).Select(k => (double)k).ToArray())
                + Spline("D3", "0", 3, 8, P(0, 0, 100, 0, 200, 50), new double[] { 0, 0, 0, 0, 1, 1, 1 }) + Spline("D4", "0", 2, 8, P(0, 0, 100, 0, 200, 50), new double[] { 0, 0, 0, 1, 1, 1 }) + Line("L"));
            C(Handles(degrees.Entities) == "D4,L" && Codes(degrees) == "spline-degree-invalid,spline-degree-invalid,spline-degree-invalid" && degrees.Unsupported.Count == 0,
                "a degree outside 1..11 or fewer control points than degree + 1 skips the spline with spline-degree-invalid", State(degrees));
            var knots = Read(Spline("K1", "0", 1, 8, P(0, 0, 100, 0), new double[] { 0, 0, 1 }) + Spline("K2", "0", 1, 8, P(0, 0, 100, 0), new double[] { 0, 1, 0, 1 })
                + Spline("K3", "0", 1, 8, P(0, 0, 100, 0), new double[] { 1, 1, 1, 1 }) + Spline("K4", "0", 1, 8, P(0, 0, 100, 0), Array.Empty<double>()) + Spline("K5", "0", 1, 8, P(0, 0, 100, 0), line01) + Line("L"));
            C(Handles(knots.Entities) == "K5,L" && Codes(knots) == "spline-knots-invalid,spline-knots-invalid,spline-knots-invalid,spline-knots-invalid" && knots.Unsupported.Count == 0,
                "a knot vector of the wrong length, decreasing, with an empty domain or missing skips the spline with spline-knots-invalid", State(knots));
            var weights = Read(Spline("W1", "0", 1, 12, P(0, 0, 100, 0), line01, new double[] { 1 }) + Spline("W2", "0", 1, 12, P(0, 0, 100, 0), line01, new double[] { 1, 0 })
                + Spline("W3", "0", 1, 12, P(0, 0, 100, 0), line01, new double[] { 1, -2 }) + Spline("W4", "0", 1, 12, P(0, 0, 100, 0), line01, new double[] { 2, 3 }) + Line("L"));
            C(Handles(weights.Entities) == "W4,L" && Codes(weights) == "spline-weights-invalid,spline-weights-invalid,spline-weights-invalid" && weights.Unsupported.Count == 0,
                "weights not one per control point or not positive skip the spline with spline-weights-invalid", State(weights));
            var counts = Read(Spline("C1", "0", 1, 8, P(0, 0, 100, 0), line01, counts: "|72 4|73 3|74 0") + Spline("C2", "0", 1, 8, P(0, 0, 100, 0), line01, counts: "|72 5|73 2|74 0")
                + Spline("C3", "0", 1, 8, P(0, 0, 100, 0), line01, counts: "|72 4|73 2|74 1") + Spline("C4", "0", 1, 8, P(0, 0, 100, 0), line01, counts: "") + Line("L"));
            C(Handles(counts.Entities) == "C4,L" && Codes(counts) == "spline-count-mismatch,spline-count-mismatch,spline-count-mismatch" && counts.Unsupported.Count == 0
                && counts.Warnings.Select(w => w.Line).SequenceEqual(new[] { 15, 51, 87 }),
                "declared knot, control or fit point counts (72/73/74) that differ skip the spline with spline-count-mismatch at its line; absent counts are not checked", State(counts));
            static string Bad(string code, string value)
            {
                var groups = new List<(string Code, string Value)>
                {
                    ("0", "SPLINE"), ("5", "N1"), ("8", "0"), ("70", "8"), ("71", "1"), ("72", "4"), ("73", "2"), ("74", "0"), ("40", "0"), ("40", "0"), ("40", "1"), ("40", "1"),
                    ("10", "0"), ("20", "0"), ("30", "0"), ("10", "100"), ("20", "0"), ("30", "0"),
                };
                var k = groups.FindIndex(g => g.Code == code);
                if (k >= 0) groups[k] = (code, value);
                else groups.Add((code, value));
                return string.Concat(groups.Select(g => g.Code + "\n" + g.Value + "\n"));
            }
            var bad = new[] { ("10", "nan"), ("20", "inf"), ("30", "nan"), ("40", "x"), ("41", "NaN"), ("11", "1e999"), ("70", "x"), ("71", "1.5"), ("72", "x"), ("210", "nan"), ("67", "x"), ("12", "inf"), ("42", "-Infinity") };
            var misses = new List<string>();
            foreach (var (code, value) in bad)
            {
                string got;
                try
                {
                    var d = DxfReader.Parse(Doc(Bad(code, value) + Line("L")), "bad.dxf");
                    got = Handles(d.Entities) + " " + Codes(d) + " " + Unsupported(d);
                }
                catch (DxfFormatException error) { got = "E-" + error.Code; }
                if (got != "L spline-non-finite ") misses.Add(code + " " + value + " gave " + got);
            }
            var good = DxfReader.Parse(Doc(Bad("5", "N1") + Line("L")), "bad.dxf");
            C(misses.Count == 0 && Handles(good.Entities) == "N1,L" && good.Warnings.Count == 0,
                "a group that is not a finite number skips that spline with spline-non-finite (the file is not refused, the next entity is read)", string.Join("; ", misses) + " / " + State(good));
            // A placed copy that overflows is dropped with spline-non-finite (counted as explode work), and cad-brief lists it.
            var huge = Read(G("0 INSERT|5 H1|8 ROOMS|2 BIG|10 0|20 0|41 1e200|42 1e200") + Line("L"),
                G("0 BLOCK|5 B0|8 0|2 BIG|70 0|10 0|20 0|30 0") + Spline("H2", "0", 1, 8, P(0, 0, 1e200, 0), line01) + G("0 ENDBLK|5 B1|8 0"));
            var exploded = huge.Explode();
            C(Handles(exploded.Entities) == "L" && string.Join(",", exploded.Warnings.Select(w => w.Code)) == "spline-non-finite" && exploded.Warnings[0].Line == 31,
                "a placed spline whose control points overflow is dropped with the explode warning spline-non-finite at its line", Handles(exploded.Entities) + " " + string.Join(";", exploded.Warnings.Select(w => w.Code + "@" + I(w.Line) + " " + w.Message)));
            var hugeBrief = BriefExtract.FromDxf(huge);
            C(hugeBrief.Uncertainties.Any(u => u.Code == "explode-warning" && u.Message.StartsWith("spline-non-finite at line 31", StringComparison.Ordinal)), "cad-brief lists it as explode-warning", string.Join(";", hugeBrief.Uncertainties.Select(u => u.Code + " " + u.Message)));
        }
        catch (Exception error) { C(false, "warnings unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- cad-draft: splines are never wall sides; each is reported ----------
        try
        {
            var walls = G("0 LINE|5 W1|8 WALLS|10 0|20 0|11 5000|21 0|0 LINE|5 W2|8 WALLS|10 0|20 200|11 5000|21 200");
            var curves = Spline("C1", "WALLS", 3, 8, P(500, 1000, 1500, 1800, 3000, 1200, 4500, 1500), new double[] { 0, 0, 0, 0, 1, 1, 1, 1 })
                + Spline("C2", "WALLS", 2, 13, Circle(2500, -1500, 400), CircleKnots, CircleWeights) + Spline("C3", "WALLS", 1, 8, P(0, 100, 5000, 100), line01, extra: "67 1");
            var options = new CadToBimIrOptions(project);
            var plain = CadToBimIr.FromDxf(Read(walls), options);
            var drawn = CadToBimIr.FromDxf(Read(walls + curves), options);
            var notes = drawn.Uncertainties.Where(u => u.Code == "spline-not-wall").ToList();
            C(JsonSerializer.Serialize(drawn.Walls) == JsonSerializer.Serialize(plain.Walls) && plain.Walls.Count == 1 && drawn.Walls.All(w => w.Sources.All(s => s.EntityType == "LINE"))
                && notes.Count == 2 && notes.Select(n => n.Sources.Single().Handle).SequenceEqual(new[] { "C1", "C2" }) && notes.All(n => n.Sources.Single().EntityType == "SPLINE")
                && notes[0].At is { } at && Math.Abs(at.X - 500) <= 1e-9 && Math.Abs(at.Y - 1000) <= 1e-9
                && drawn.Uncertainties.Count == plain.Uncertainties.Count + 2,
                "cad-draft keeps splines out of wall pairs and reports each visible one as spline-not-wall at its start point", string.Join(";", drawn.Uncertainties.Select(u => u.Code + " " + string.Join(",", u.Sources.Select(s => s.Handle)) + " " + u.At)));
            var pairs = WallPairDetector.Detect(Read(walls + curves).Explode().Entities, new WallPairOptions(100, 300, 1000));
            C(pairs.Count == 1 && pairs.All(p => p.A.Source.EntityType == "LINE" && p.B.Source.EntityType == "LINE"), "wall-pair detection pairs the two LINEs only", I(pairs.Count));
        }
        catch (Exception error) { C(false, "draft unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- MaxWork: a placed spline costs one unit plus its control and fit points ----------
        try
        {
            static int Threshold(DxfDrawing d)
            {
                for (var work = 1; work <= 2000; work++)
                {
                    try { d.Explode(new DxfExplodeOptions(MaxWork: work)); return work; }
                    catch (DxfFormatException error) when (error.Code == "explode-limit") { }
                }
                return -1;
            }
            var block = "0 BLOCK|5 B0|8 0|2 CELL|70 0|10 0|20 0|30 0";
            var minsert = G("0 INSERT|5 M1|8 0|2 CELL|10 0|20 0|70 10|71 10|44 100|45 100");
            var withLine = Read(minsert, G(block) + Line("K1") + G("0 ENDBLK|5 B1|8 0"));
            var withSpline = Read(minsert, G(block) + Spline("K1", "0", 3, 8, P(0, 0, 10, 10, 20, 0, 30, 10), new double[] { 0, 0, 0, 0, 1, 1, 1, 1 }) + G("0 ENDBLK|5 B1|8 0"));
            var withFit = Read(minsert, G(block) + Spline("K1", "0", 3, 8, P(0, 0, 10, 10, 20, 0, 30, 10), new double[] { 0, 0, 0, 0, 1, 1, 1, 1 }, fit: P(0, 0, 30, 10)) + G("0 ENDBLK|5 B1|8 0"));
            var lineWork = Threshold(withLine);
            var splineWork = Threshold(withSpline);
            var fitWork = Threshold(withFit);
            C(lineWork == 200 && splineWork == 600 && fitWork == 800, "a MINSERT of 100 cells holding one spline of 4 control points needs MaxWork 600 (200 for a LINE), 800 with 2 fit points more",
                I(lineWork) + " / " + I(splineWork) + " / " + I(fitWork));
        }
        catch (Exception error) { C(false, "work unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- drawings without a visible SPLINE: cad-draft and cad-brief bytes unchanged ----------
        try
        {
            var hidden = Read(Spline("HZ1", "WALLS", 2, 13, Circle(0, 0, 3000), CircleKnots, CircleWeights, extra: "67 1") + Spline("HZ2", "ROOMS", 2, 13, Circle(0, 0, 3000), CircleKnots, CircleWeights, extra: "60 1"));
            C(Shapes(hidden.Entities).Count == 2, "the paper-space and invisible splines are read", State(hidden));
            var misses = new List<string>();
            foreach (var name in new[] { "blocks.dxf", "brief-plan.dxf", "draft-plan.dxf", "minsert-ocs.dxf", "room-tags.dxf", "simple-plan.dxf", "walls.dxf" })
            {
                var d = DxfReader.ReadFile(Path.Combine(fixtures, name));
                var with = d with { Entities = d.Entities.Concat(hidden.Entities).ToArray() };
                var options = new CadToBimIrOptions(project) { WallsFromUnmatchedBlocks = true, MillimetresPerUnit = d.MetresPerUnit is null ? 1 : null };
                string Draft(DxfDrawing x) { try { return JsonSerializer.Serialize(CadToBimIr.FromDxf(x, options)); } catch (CadDraftException error) { return "E-" + error.Code; } }
                string Brief(DxfDrawing x) => JsonSerializer.Serialize(BriefExtract.FromDxf(x, new BriefExtractOptions { IncludeBlockRegions = true }));
                if (Draft(with) != Draft(d) || Draft(d).StartsWith("E-", StringComparison.Ordinal)) misses.Add(name + " cad-draft");
                if (Brief(with) != Brief(d)) misses.Add(name + " cad-brief");
            }
            C(misses.Count == 0, "a paper-space and an invisible spline added to every fixture leave cad-draft and cad-brief bytes unchanged", string.Join(",", misses));
        }
        catch (Exception error) { C(false, "unchanged unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }
    }
}
