using Bim.Cad;
using System.Globalization;
using System.Text;
using System.Text.Json;

// P6-114 HATCH oracle. The reader keeps a HATCH (pattern name 2, solid fill 70, associativity 71, elevation point
// 10/20/30, extrusion 210/220/230, boundary paths 91/92: polyline paths 72/73/93 with 10/20/42 vertices, edge paths 93
// with 72 = 1 line, 2 circular arc, 3 elliptic arc, 4 spline edges; 97 + 330 source boundaries; 75/76 style and pattern
// type; pattern definition lines 53/43/44/45/46/79/49; 98 seed points) as one entity with its provenance, in ENTITIES
// and BLOCKS; its closed loops are placed exactly through every INSERT and MINSERT cell (non-uniform and mirrored scales
// included). These tests read hatches through the model JSON (kind "hatch"), so they compile against the model before
// P6-114. Also: the outer loop of a hatch on a region layer is a cad-brief region whose area is exact, with islands
// subtracted by the hatch style; typed warnings for open, degenerate, spline-edged, truncated and non-finite boundary
// data, never swallowing the next entity; cad-draft keeps hatches out of wall pairs; drawings without a visible HATCH
// give the same cad-draft and cad-brief bytes. Unit-tested evidence only.
internal static class HatchTests
{
    private static string F(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    private static string I(int value) => value.ToString(CultureInfo.InvariantCulture);
    private static string G(string spec) => string.Concat(spec.Split('|').Select(item => { var space = item.IndexOf(' ', StringComparison.Ordinal); return item[..space] + "\n" + item[(space + 1)..] + "\n"; }));
    private static string Doc(string entities, string blocks = "") =>
        G("0 SECTION|2 HEADER|9 $INSUNITS|70 4|0 ENDSEC")
        + (blocks.Length > 0 ? G("0 SECTION|2 BLOCKS") + blocks + G("0 ENDSEC") : "")
        + G("0 SECTION|2 ENTITIES") + entities + G("0 ENDSEC|0 EOF");
    private static DxfDrawing Read(string entities, string blocks = "") => DxfReader.Parse(Doc(entities, blocks), "hatch.dxf");
    private static string Line(string handle, string layer = "0") => G("0 LINE|5 " + handle + "|8 " + layer + "|10 0|20 0|11 10|21 0");
    private static string Text(string handle, double x, double y, string value) => G("0 TEXT|5 " + handle + "|8 T|10 " + F(x) + "|20 " + F(y) + "|40 200|1 " + value);
    private static string Codes(DxfDrawing d) => string.Join(",", d.Warnings.Select(w => w.Code));
    private static string Handles(IEnumerable<DxfEntity> entities) => string.Join(",", entities.Select(e => e.Provenance.Handle));
    private static string Unsupported(DxfDrawing d) => string.Join(",", d.Unsupported.Select(u => u.Handle + ":" + u.EntityType + ":" + (u.Reason ?? "null")));
    private static string State(DxfDrawing d) => "entities " + Handles(d.Entities) + " warnings " + string.Join(";", d.Warnings.Select(w => w.Code + "@" + I(w.Line) + " " + w.Message)) + " unsupported " + Unsupported(d);

    private const string Plane = "10 0|20 0|30 0|210 0|220 0|230 1";
    private const string SolidTail = "75 0|76 1|98 1|10 0|20 0";

    // A HATCH record: the header (extra entity groups after the layer, the elevation point and extrusion), the boundary
    // paths ("|"-joined group specs) and the groups after them.
    private static string Hatch(string handle, string layer, string[] paths, string pattern = "SOLID", int solid = 1, string plane = Plane, string tail = SolidTail, int? declared = null, string extra = "") =>
        G("0 HATCH|5 " + handle + "|330 1F|100 AcDbEntity|8 " + layer + (extra.Length > 0 ? "|" + extra : "") + "|100 AcDbHatch|" + plane + "|2 " + pattern + "|70 " + I(solid) + "|71 0|91 " + I(declared ?? paths.Length)
            + (paths.Length > 0 ? "|" + string.Join("|", paths) : "") + (tail.Length > 0 ? "|" + tail : ""));

    private static string Poly(int flags, params (double X, double Y, double B)[] vertices) => PolyPath(flags, true, vertices);

    private static string PolyPath(int flags, bool closed, (double X, double Y, double B)[] vertices)
    {
        var bulged = vertices.Any(v => v.B != 0);
        var text = new StringBuilder("92 " + I(flags) + "|72 " + (bulged ? "1" : "0") + "|73 " + (closed ? "1" : "0") + "|93 " + I(vertices.Length));
        foreach (var v in vertices) text.Append("|10 " + F(v.X) + "|20 " + F(v.Y) + (bulged ? "|42 " + F(v.B) : ""));
        return text + "|97 0";
    }

    private static (double X, double Y, double B)[] Rect(double x0, double y0, double x1, double y1) => new[] { (x0, y0, 0.0), (x1, y0, 0.0), (x1, y1, 0.0), (x0, y1, 0.0) };
    private static string Edges(int flags, params string[] edges) => "92 " + I(flags) + "|93 " + I(edges.Length) + "|" + string.Join("|", edges) + "|97 0";
    private static string LineEdge(double x1, double y1, double x2, double y2) => "72 1|10 " + F(x1) + "|20 " + F(y1) + "|11 " + F(x2) + "|21 " + F(y2);
    private static string ArcEdge(double cx, double cy, double r, double a0, double a1, bool ccw) =>
        "72 2|10 " + F(cx) + "|20 " + F(cy) + "|40 " + F(r) + "|50 " + F(a0) + "|51 " + F(a1) + "|73 " + (ccw ? "1" : "0");
    private static string EllipseEdge(double cx, double cy, double ux, double uy, double ratio, double a0, double a1, bool ccw) =>
        "72 3|10 " + F(cx) + "|20 " + F(cy) + "|11 " + F(ux) + "|21 " + F(uy) + "|40 " + F(ratio) + "|50 " + F(a0) + "|51 " + F(a1) + "|73 " + (ccw ? "1" : "0");

    // A "D": a 4000 x 2000 rectangle closed on the right by a half circle of radius 1000 and on the left by a half
    // ellipse of semi-axes 1000 (vertical) and 500, counter-clockwise; area 8e6 + 0.75 pi 1e6 mm2.
    private static string DShape() => Edges(1, LineEdge(0, 0, 4000, 0), ArcEdge(4000, 1000, 1000, 270, 90, true), LineEdge(4000, 2000, 0, 2000), EllipseEdge(0, 1000, 0, 1000, 0.5, 0, 180, true));
    // The same outline traced clockwise, its arcs written with 73 = 0 (angles of the clockwise form).
    private static string DShapeClockwise() => Edges(1, EllipseEdge(0, 1000, 0, 1000, 0.5, 180, 360, false), LineEdge(0, 2000, 4000, 2000), ArcEdge(4000, 1000, 1000, 270, 90, false), LineEdge(4000, 0, 0, 0));
    private static readonly double DArea = 8 + 0.75 * Math.PI;
    // A circle of radius 2000 as a polyline path of two bulge-1 vertices: 4 pi m2.
    private static string Circle() => Poly(3, (2000, 0, 1), (-2000, 0, 1));

    private sealed record Edge(string Type, int Source, double[] Start, double[] End, double Bulge, double[]? Center, double[]? U, double[]? V, double T0, double T1)
    {
        public (double X, double Y) At(double t) => (Center![0] + U![0] * Math.Cos(t) + V![0] * Math.Sin(t), Center[1] + U[1] * Math.Cos(t) + V[1] * Math.Sin(t));
        public override string ToString() => Type + " " + P(Start) + "->" + P(End) + (Type == "bulge" ? " b " + F(Bulge) : Type == "arc" ? " c" + P(Center!) + " u" + P(U!) + " v" + P(V!) + " t " + F(T0) + ".." + F(T1) : "");
    }

    private sealed record Loop(int Flags, int Sources, List<Edge> Edges)
    {
        public override string ToString() => "[" + I(Flags) + ": " + string.Join("; ", Edges) + "]";
    }

    private sealed record Shape(string? Handle, string Layer, string Type, string Path, string Pattern, bool Solid, bool Associative, int Style, double Elevation, double[] Extrusion, int Seeds, List<Loop> Loops)
    {
        public override string ToString() => (Handle ?? "-") + "@" + Path + " " + Layer + " " + Pattern + " loops " + string.Join(" ", Loops);
    }

    private static string P(double[] p) => "(" + string.Join(",", p.Select(F)) + ")";
    private static double[] Pt(JsonElement e) => e.EnumerateArray().Select(v => v.GetDouble()).ToArray();

    private static string Json(IReadOnlyList<DxfEntity> entities) =>
        DxfJson.Serialize(new DxfDrawing("h.dxf", 4, DxfUnits.Millimetres, 0.001, Array.Empty<DxfLayer>(), Array.Empty<DxfBlock>(), entities, Array.Empty<DxfProvenance>(), Array.Empty<DxfWarning>()));

    private static List<Shape> Shapes(IReadOnlyList<DxfEntity> entities)
    {
        using var document = JsonDocument.Parse(Json(entities));
        var shapes = new List<Shape>();
        foreach (var e in document.RootElement.GetProperty("entities").EnumerateArray())
        {
            if (e.GetProperty("kind").GetString() != "hatch") continue;
            var loops = new List<Loop>();
            foreach (var l in e.GetProperty("loops").EnumerateArray())
            {
                var edges = new List<Edge>();
                foreach (var g in l.GetProperty("edges").EnumerateArray())
                {
                    var type = g.GetProperty("type").GetString() ?? "";
                    edges.Add(new Edge(type, g.GetProperty("source").GetInt32(), Pt(g.GetProperty("start")), Pt(g.GetProperty("end")),
                        type == "bulge" ? g.GetProperty("bulge").GetDouble() : 0,
                        type == "arc" ? Pt(g.GetProperty("center")) : null, type == "arc" ? Pt(g.GetProperty("axis_u")) : null, type == "arc" ? Pt(g.GetProperty("axis_v")) : null,
                        type == "arc" ? g.GetProperty("start_param").GetDouble() : 0, type == "arc" ? g.GetProperty("end_param").GetDouble() : 0));
                }
                loops.Add(new Loop(l.GetProperty("flags").GetInt32(), l.GetProperty("source_boundaries").GetInt32(), edges));
            }
            shapes.Add(new Shape(e.GetProperty("handle").GetString(), e.GetProperty("layer").GetString() ?? "", e.GetProperty("type").GetString() ?? "",
                string.Join(">", e.GetProperty("insert_path").EnumerateArray().Select(p => p.GetString())), e.GetProperty("pattern").GetString() ?? "",
                e.GetProperty("solid").GetBoolean(), e.GetProperty("associative").GetBoolean(), e.GetProperty("style").GetInt32(), e.GetProperty("elevation").GetDouble(),
                Pt(e.GetProperty("extrusion")), e.GetProperty("seed_points").GetInt32(), loops));
        }
        return shapes;
    }

    private static string Kinds(IReadOnlyList<DxfEntity> entities)
    {
        using var document = JsonDocument.Parse(Json(entities));
        return string.Join(",", document.RootElement.GetProperty("entities").EnumerateArray().Select(e => e.GetProperty("kind").GetString()));
    }

    // Points along an edge, densely, for an area check independent of the reader's formulas (shoelace of the samples).
    private static IEnumerable<(double X, double Y)> Samples(Edge e, int n)
    {
        if (e.Type == "line") { yield return (e.Start[0], e.Start[1]); yield break; }
        if (e.Type == "arc")
        {
            for (var k = 0; k < n; k++) yield return e.At(e.T0 + (e.T1 - e.T0) * k / n);
            yield break;
        }
        var sx = e.Start[0]; var sy = e.Start[1]; var ex = e.End[0]; var ey = e.End[1];
        var theta = 4 * Math.Atan(e.Bulge);
        var chord = Math.Sqrt((ex - sx) * (ex - sx) + (ey - sy) * (ey - sy));
        var offset = chord / 2 * (1 - e.Bulge * e.Bulge) / (2 * e.Bulge);
        var cx = (sx + ex) / 2 - (ey - sy) / chord * offset;
        var cy = (sy + ey) / 2 + (ex - sx) / chord * offset;
        for (var k = 0; k < n; k++)
        {
            var a = theta * k / n;
            yield return (cx + (sx - cx) * Math.Cos(a) - (sy - cy) * Math.Sin(a), cy + (sx - cx) * Math.Sin(a) + (sy - cy) * Math.Cos(a));
        }
    }

    private static double SampledArea(Loop loop)
    {
        var points = loop.Edges.SelectMany(e => Samples(e, 4096)).ToList();
        double sum = 0;
        for (var i = 0; i < points.Count; i++)
        {
            var a = points[i];
            var b = points[(i + 1) % points.Count];
            sum += (a.X - points[0].X) * (b.Y - points[0].Y) - (b.X - points[0].X) * (a.Y - points[0].Y);
        }
        return Math.Abs(sum / 2);
    }

    // Largest distance between an edge's end and the next edge's start (the last edge returning to the first), and
    // between an arc edge's stored ends and its parametric ends.
    private static double Gap(Loop loop)
    {
        var worst = 0.0;
        for (var k = 0; k < loop.Edges.Count; k++)
        {
            var e = loop.Edges[k];
            var next = loop.Edges[(k + 1) % loop.Edges.Count];
            worst = Math.Max(worst, Math.Max(Math.Abs(e.End[0] - next.Start[0]), Math.Abs(e.End[1] - next.Start[1])));
            if (e.Type != "arc") continue;
            var s = e.At(e.T0);
            var t = e.At(e.T1);
            worst = Math.Max(worst, Math.Max(Math.Max(Math.Abs(s.X - e.Start[0]), Math.Abs(s.Y - e.Start[1])), Math.Max(Math.Abs(t.X - e.End[0]), Math.Abs(t.Y - e.End[1]))));
        }
        return worst;
    }

    public static void Run(Action<bool, string, string> check, string fixtures)
    {
        void C(bool condition, string name, string detail = "") => check(condition, "hatch " + name, detail);
        var project = Guid.Parse("6f0c6a52-4d3b-4a8e-9b51-2f6f9d0e7a11");

        // ---------- reader: ENTITIES and BLOCKS, provenance, polyline and edge paths ----------
        try
        {
            var d = Read(Hatch("H1", "ROOMS", new[] { Poly(3, Rect(0, 0, 4000, 3000)) }, extra: "67 1|60 1") + Line("L1"));
            var shapes = Shapes(d.Entities);
            var h = shapes.Count == 1 ? shapes[0] : null;
            C(Handles(d.Entities) == "H1,L1" && d.Warnings.Count == 0 && d.Unsupported.Count == 0 && h is { Pattern: "SOLID", Solid: true, Associative: false, Style: 0, Seeds: 1, Elevation: 0 }
                && h.Extrusion.SequenceEqual(new[] { 0.0, 0.0, 1.0 }) && h.Loops.Count == 1 && h.Loops[0].Flags == 3 && h.Loops[0].Sources == 0
                && string.Join(",", h.Loops[0].Edges.Select(e => e.Type + P(e.Start))) == "line(0,0),line(4000,0),line(4000,3000),line(0,3000)" && h.Loops[0].Edges.All(e => e.Source == 0) && Gap(h.Loops[0]) == 0,
                "a HATCH with a polyline path is read as one hatch with its pattern, solid flag, extrusion and a closed loop of four line edges, and the next entity is read", State(d) + " " + string.Join(";", shapes));
            var p = d.Entities.Count > 0 ? d.Entities[0].Provenance : null;
            C(p is { SourceFile: "hatch.dxf", Handle: "H1", Layer: "ROOMS", EntityType: "HATCH", Line: 15, PaperSpace: true, Invisible: true, Reason: null, InsertPath.Count: 0 }, "provenance of the HATCH record", p?.ToString() ?? "null");
            var edges = Read(Hatch("H2", "0", new[] { DShape() }) + Hatch("H3", "0", new[] { DShapeClockwise() }));
            var dShapes = Shapes(edges.Entities);
            var ccw = dShapes.Count == 2 ? dShapes[0].Loops.Single() : null;
            var cw = dShapes.Count == 2 ? dShapes[1].Loops.Single() : null;
            var arcMid = ccw is not null && ccw.Edges.Count == 4 && ccw.Edges[1].Type == "arc" ? ccw.Edges[1].At((ccw.Edges[1].T0 + ccw.Edges[1].T1) / 2) : (double.NaN, double.NaN);
            var ellipseMid = ccw is not null && ccw.Edges.Count == 4 && ccw.Edges[3].Type == "arc" ? ccw.Edges[3].At((ccw.Edges[3].T0 + ccw.Edges[3].T1) / 2) : (double.NaN, double.NaN);
            var cwArcMid = cw is not null && cw.Edges.Count == 4 && cw.Edges[2].Type == "arc" ? cw.Edges[2].At((cw.Edges[2].T0 + cw.Edges[2].T1) / 2) : (double.NaN, double.NaN);
            var cwEllipseMid = cw is not null && cw.Edges.Count == 4 && cw.Edges[0].Type == "arc" ? cw.Edges[0].At((cw.Edges[0].T0 + cw.Edges[0].T1) / 2) : (double.NaN, double.NaN);
            C(edges.Warnings.Count == 0 && ccw is not null && cw is not null && string.Join(",", ccw.Edges.Select(e => e.Type + ":" + I(e.Source))) == "line:1,arc:2,line:1,arc:3"
                && string.Join(",", cw.Edges.Select(e => e.Type + ":" + I(e.Source))) == "arc:3,line:1,arc:2,line:1" && Gap(ccw) <= 1e-9 && Gap(cw) <= 1e-9
                && Math.Abs(arcMid.Item1 - 5000) <= 1e-9 && Math.Abs(arcMid.Item2 - 1000) <= 1e-9 && Math.Abs(ellipseMid.Item1 + 500) <= 1e-9 && Math.Abs(ellipseMid.Item2 - 1000) <= 1e-9
                && Math.Abs(cwArcMid.Item1 - 5000) <= 1e-9 && Math.Abs(cwArcMid.Item2 - 1000) <= 1e-9 && Math.Abs(cwEllipseMid.Item1 + 500) <= 1e-9 && Math.Abs(cwEllipseMid.Item2 - 1000) <= 1e-9,
                "edge paths of line, circular-arc and elliptic-arc edges (counter-clockwise and clockwise, 73 = 1 / 0) become closed loops whose arcs bulge the right way",
                State(edges) + " " + string.Join(";", dShapes) + " mids " + arcMid + ellipseMid + cwArcMid + cwEllipseMid);
            C(ccw is not null && cw is not null && Math.Abs(SampledArea(ccw) * 1e-6 - DArea) <= 1e-5 && Math.Abs(SampledArea(cw) * 1e-6 - DArea) <= 1e-5,
                "the sampled outline of both D loops has the D's area", ccw is null || cw is null ? "missing" : F(SampledArea(ccw)) + " " + F(SampledArea(cw)));
            var blocks = Read(Line("L"), G("0 BLOCK|5 B0|8 0|2 HB|70 0|10 0|20 0|30 0") + Hatch("H4", "0", new[] { Circle() }) + G("0 ENDBLK|5 B1|8 0"));
            var inBlock = blocks.Blocks.Count == 1 ? Shapes(blocks.Blocks[0].Entities) : new List<Shape>();
            C(inBlock.Count == 1 && inBlock[0] is { Handle: "H4", Type: "HATCH" } && inBlock[0].Loops.Count == 1 && string.Join(",", inBlock[0].Loops[0].Edges.Select(e => e.Type + ":" + F(e.Bulge))) == "bulge:1,bulge:1"
                && blocks.Unsupported.Count == 0 && blocks.Warnings.Count == 0, "a HATCH in a BLOCK is read with the block; a bulged polyline path keeps its bulges", State(blocks) + " " + string.Join(";", inBlock));
            C(DxfJson.Serialize(d).Contains("\"kind\":\"hatch\",\"pattern\":\"SOLID\",\"solid\":true,\"associative\":false,", StringComparison.Ordinal),
                "model JSON: kind hatch with pattern, solid and associative first", DxfJson.Serialize(d));
            // Pattern definition lines, a pixel size, several seed points, gradient groups and XDATA after the paths
            // are read past without desynchronising the reader.
            var patternTail = "75 1|76 1|52 0|41 1|77 0|78 2|53 45|43 0|44 0|45 -2.245|46 2.245|79 0|53 135|43 10|44 20|45 1|46 3|79 2|49 5|49 -3|47 0.5|98 2|10 100|20 100|10 200|20 200"
                + "|450 0|451 0|452 0|453 0|460 0|461 0|470 LINEAR|1001 ACAD|1010 0|1020 0|1030 0";
            var patterned = Read(Hatch("H5", "0", new[] { Poly(3, Rect(0, 0, 1000, 1000)), Edges(0, LineEdge(200, 200, 400, 200), LineEdge(400, 200, 400, 400), LineEdge(400, 400, 200, 200)) }, "ANSI31", 0, tail: patternTail, extra: "62 3")
                + Line("L2"));
            var hp = Shapes(patterned.Entities);
            C(Handles(patterned.Entities) == "H5,L2" && patterned.Warnings.Count == 0 && hp.Count == 1 && hp[0] is { Pattern: "ANSI31", Solid: false, Style: 1, Seeds: 2 } && hp[0].Loops.Count == 2
                && hp[0].Loops[1].Edges.Count == 3,
                "pattern definition lines (53/43/44/45/46/79/49), 47, seed points (98 + 10/20), gradient and XDATA groups are read past; both paths are kept and the next entity is read", State(patterned) + " " + string.Join(";", hp));
            // Source boundary references (97 + 330) and a spline edge are read past; the spline-edged loop is not used.
            var spline = "72 4|94 3|73 0|74 0|95 8|96 4|40 0|40 0|40 0|40 0|40 1|40 1|40 1|40 1|10 0|20 0|10 300|20 600|10 600|20 600|10 900|20 0|97 2|11 0|21 0|11 900|21 0|12 1|22 0|13 1|23 0";
            var splined = Read(Hatch("H6", "0", new[] { "92 1|93 2|" + spline + "|" + LineEdge(900, 0, 0, 0) + "|97 1|330 2A", Poly(2, Rect(2000, 0, 3000, 1000)).Replace("97 0", "97 2|330 2B|330 2C", StringComparison.Ordinal),
                "92 1|93 2|" + LineEdge(5000, 0, 6000, 0) + "|72 4|94 3|73 0|74 0|95 8|96 4|40 0|40 0|40 0|40 0|40 1|40 1|40 1|40 1|10 6000|20 0|10 6000|20 300|10 5500|20 600|10 5000|20 0|97 1|330 2D",
                Poly(2, Rect(8000, 0, 9000, 1000)) }) + Line("L3"));
            var hs = Shapes(splined.Entities);
            C(Handles(splined.Entities) == "H6,L3" && Codes(splined) == "hatch-edge-spline,hatch-edge-spline" && hs.Count == 1 && hs[0].Loops.Count == 2
                && hs[0].Loops[0].Sources == 2 && P(hs[0].Loops[0].Edges[0].Start) == "(2000,0)" && P(hs[0].Loops[1].Edges[0].Start) == "(8000,0)" && hs[0].Loops[1].Sources == 0,
                "spline edges (with and without fit data, a last-edge spline followed by its path's 97/330) are read past with hatch-edge-spline and their loops dropped; source boundaries are counted, the other paths read",
                State(splined) + " " + string.Join(";", hs));
        }
        catch (Exception error) { C(false, "reader unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- OCS: exact -Z (mirrored in X), tilted and zero extrusions ----------
        try
        {
            var mirrored = Read(Hatch("Z1", "ROOMS", new[] { Poly(3, Rect(1000, 0, 3000, 2000)), Edges(0, ArcEdge(6000, 1000, 1000, 0, 360, true)) }, plane: "10 0|20 0|30 50|210 0|220 0|230 -1"));
            var z = Shapes(mirrored.Entities);
            C(mirrored.Warnings.Count == 0 && z.Count == 1 && z[0].Elevation == -50 && z[0].Extrusion.SequenceEqual(new[] { 0.0, 0.0, -1.0 }) && z[0].Loops.Count == 2
                && string.Join(",", z[0].Loops[0].Edges.Select(e => P(e.Start))) == "(-1000,0),(-3000,0),(-3000,2000),(-1000,2000)"
                && z[0].Loops[1].Edges.Count == 1 && z[0].Loops[1].Edges[0].Type == "arc" && P(z[0].Loops[1].Edges[0].Center!) == "(-6000,1000)" && Gap(z[0].Loops[1]) <= 1e-9,
                "under an exact -Z extrusion the OCS x is mirrored and the elevation is the world z (-50)", State(mirrored) + " " + string.Join(";", z));
            var brief = BriefExtract.FromDxf(mirrored, new BriefExtractOptions { RegionLayers = new[] { "ROOMS" } });
            var areas = brief.Uncertainties.Where(u => u.Code == "unlabelled-region").Select(u => u.ValueSquareMetres ?? double.NaN).ToList();
            C(areas.Count == 1 && Math.Abs(areas[0] - 4) <= 1e-9, "the mirrored hatch is a region of its exact area (the full-circle loop, not inside the outer one, adds nothing)", string.Join(",", brief.Uncertainties.Select(u => u.Code + " " + u.ValueSquareMetres)));
            var tilted = Read(Hatch("Z2", "0", new[] { Poly(3, Rect(0, 0, 10, 10)) }, plane: "10 0|20 0|30 0|210 0.6|220 0|230 0.8") + Hatch("Z3", "0", new[] { Poly(3, Rect(0, 0, 10, 10)) }, plane: "10 0|20 0|30 0|210 0|220 0|230 0") + Line("L"));
            C(Handles(tilted.Entities) == "L" && Unsupported(tilted) == "Z2:HATCH:ocs-non-planar,Z3:HATCH:ocs-invalid" && Codes(tilted) == "ocs-non-planar,ocs-invalid",
                "a tilted or zero extrusion is typed unsupported once each", State(tilted));
        }
        catch (Exception error) { C(false, "ocs unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- placed through INSERT and MINSERT: non-uniform, mirrored, arrays ----------
        try
        {
            var block = G("0 BLOCK|5 B0|8 0|2 HB|70 0|10 0|20 0|30 0") + Hatch("HD", "0", new[] { DShape() }, plane: "10 0|20 0|30 100|210 0|220 0|230 1") + Hatch("HC", "0", new[] { Circle() }) + G("0 ENDBLK|5 B1|8 0");
            var placed = Read(G("0 INSERT|5 I1|8 ROOMS|2 HB|10 20000|20 0|41 2|42 0.5|50 30") + G("0 INSERT|5 I2|8 ROOMS|2 HB|10 0|20 20000|41 -1.5|42 1.5")
                + G("0 INSERT|5 I3|8 ROOMS|2 HB|10 0|20 40000|70 2|71 1|44 20000"), block);
            var x = placed.Explode();
            var shapes = Shapes(x.Entities);
            var paths = string.Join(" ", shapes.Select(s => s.Path + ":" + s.Handle + ":" + s.Layer));
            C(x.Warnings.Count == 0 && Kinds(x.Entities).Split(',').All(k => k == "hatch") && paths == "I1:HD:ROOMS I1:HC:ROOMS I2:HD:ROOMS I2:HC:ROOMS I3[0,0]:HD:ROOMS I3[0,0]:HC:ROOMS I3[0,1]:HD:ROOMS I3[0,1]:HC:ROOMS"
                && shapes.All(s => s.Elevation == 0),
                "every block hatch is placed once per INSERT and MINSERT cell as a hatch, on the insert's layer, with its insert path and a consumed elevation", paths + " warnings " + string.Join(",", x.Warnings.Select(w => w.Code)));
            Shape? Find(string path, string handle) => shapes.SingleOrDefault(s => s.Path == path && s.Handle == handle);
            var d1 = Find("I1", "HD");
            var c1 = Find("I1", "HC");
            var c2 = Find("I2", "HC");
            var d2 = Find("I2", "HD");
            C(d1 is not null && string.Join(",", d1.Loops[0].Edges.Select(e => e.Type)) == "line,arc,line,arc" && Math.Abs(d1.Loops[0].Edges[0].Start[0] - 20000) <= 1e-9 && Math.Abs(d1.Loops[0].Edges[0].Start[1]) <= 1e-9
                && Gap(d1.Loops[0]) <= 1e-6 && c1 is not null && string.Join(",", c1.Loops[0].Edges.Select(e => e.Type)) == "arc,arc" && Gap(c1.Loops[0]) <= 1e-6,
                "under a rotated non-uniform insert the arcs stay exact arc edges (bulges become arc edges) and the loops stay closed", string.Join(";", new[] { d1, c1 }.Select(s => s?.ToString() ?? "null")));
            C(c2 is not null && string.Join(",", c2.Loops[0].Edges.Select(e => e.Type + ":" + F(e.Bulge))) == "bulge:-1,bulge:-1" && d2 is not null && Gap(d2.Loops[0]) <= 1e-6
                && P(c2.Loops[0].Edges[0].Start) == "(-3000,20000)",
                "under a mirrored uniform insert (-1.5, 1.5) a bulged path keeps its vertices mirrored with negated bulges", string.Join(";", new[] { d2, c2 }.Select(s => s?.ToString() ?? "null")));
            var sampled = new List<string>();
            foreach (var (path, handle, area) in new[] { ("I1", "HD", DArea), ("I1", "HC", 4 * Math.PI), ("I2", "HD", 2.25 * DArea), ("I2", "HC", 9 * Math.PI), ("I3[0,1]", "HD", DArea) })
            {
                var s = Find(path, handle);
                if (s is null || Math.Abs(SampledArea(s.Loops[0]) * 1e-6 - area) > 1e-5 * area) sampled.Add(path + " " + handle + " " + (s is null ? "missing" : F(SampledArea(s.Loops[0]) * 1e-6)));
            }
            C(sampled.Count == 0, "the sampled outline of every placed loop has the source area times |sx sy|", string.Join("; ", sampled));
            var withBlocks = BriefExtract.FromDxf(placed, new BriefExtractOptions { IncludeBlockRegions = true });
            var regions = withBlocks.Uncertainties.Where(u => u.Code == "unlabelled-region").Select(u => (Path: string.Join(">", u.Sources[0].InsertPath), u.Sources[0].Handle, u.Sources[0].EntityType, Area: u.ValueSquareMetres ?? double.NaN)).ToList();
            var expected = new[] { ("I1", "HD", DArea), ("I1", "HC", 4 * Math.PI), ("I2", "HD", 2.25 * DArea), ("I2", "HC", 9 * Math.PI), ("I3[0,0]", "HD", DArea), ("I3[0,1]", "HD", DArea), ("I3[0,0]", "HC", 4 * Math.PI), ("I3[0,1]", "HC", 4 * Math.PI) };
            var misses = expected.Where(e => !regions.Any(r => r.Path == e.Item1 && r.Handle == e.Item2 && r.EntityType == "HATCH" && Math.Abs(r.Area - e.Item3) <= 1e-9 * e.Item3)).Select(e => e.Item1 + " " + e.Item2).ToList();
            C(regions.Count == 8 && misses.Count == 0, "with IncludeBlockRegions every placed hatch is a region whose area is exactly the source area times |sx sy|",
                "missing " + string.Join(",", misses) + " got " + string.Join("; ", regions.Select(r => r.Path + " " + r.Handle + " " + F(r.Area))));
            var withoutBlocks = BriefExtract.FromDxf(placed);
            C(!withoutBlocks.Uncertainties.Any(u => u.Code == "unlabelled-region"), "without IncludeBlockRegions a block hatch is not a region", string.Join(",", withoutBlocks.Uncertainties.Select(u => u.Code)));
            // A placed copy whose points overflow is dropped with the explode warning hatch-non-finite.
            var huge = Read(G("0 INSERT|5 X1|8 0|2 BIG|10 0|20 0|41 1e200|42 1e200") + Line("L"), G("0 BLOCK|5 B0|8 0|2 BIG|70 0|10 0|20 0|30 0") + Hatch("XH", "0", new[] { Poly(2, Rect(0, 0, 1e200, 1e200)) }) + G("0 ENDBLK|5 B1|8 0"));
            var exploded = huge.Explode();
            C(Handles(exploded.Entities) == "L" && string.Join(",", exploded.Warnings.Select(w => w.Code)) == "hatch-non-finite",
                "a placed hatch whose points overflow is dropped with the explode warning hatch-non-finite", Handles(exploded.Entities) + " " + string.Join(";", exploded.Warnings.Select(w => w.Code + " " + w.Message)));
        }
        catch (Exception error) { C(false, "placed unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- cad-brief rooms: the outer loop with its exact area, islands by the hatch style ----------
        try
        {
            var room = Read(Hatch("R1", "ROOMS", new[] { DShape() }) + Text("T1", 2000, 1000, "Dormitorio"));
            var brief = BriefExtract.FromDxf(room, new BriefExtractOptions { RegionLayers = new[] { "ROOMS" } });
            C(brief.Rooms.Count == 1 && brief.Rooms[0].Region is { Handle: "R1", EntityType: "HATCH", Layer: "ROOMS" } && brief.Rooms[0].RegionAreaSquareMetres is { } area && Math.Abs(area - DArea) <= 1e-9,
                "a hatch on a region layer around a label is its room region with the exact area 8 + 0.75 pi m2", string.Join(";", brief.Rooms.Select(r => r.Region + " " + r.RegionAreaSquareMetres)) + " " + string.Join(",", brief.Uncertainties.Select(u => u.Code)));
            var clockwise = BriefExtract.FromDxf(Read(Hatch("R2", "ROOMS", new[] { DShapeClockwise() }) + Text("T1", 2000, 1000, "Dormitorio")));
            C(clockwise.Rooms.Count == 1 && clockwise.Rooms[0].RegionAreaSquareMetres is { } cwArea && Math.Abs(cwArea - DArea) <= 1e-9, "the clockwise D has the same region area", string.Join(";", clockwise.Rooms.Select(r => r.RegionAreaSquareMetres)));
            var circle = BriefExtract.FromDxf(Read(Hatch("R3", "ROOMS", new[] { Circle() }) + Text("T2", 0, 0, "Cocina")));
            C(circle.Rooms.Count == 1 && circle.Rooms[0].RegionAreaSquareMetres is { } ca && Math.Abs(ca - 4 * Math.PI) <= 1e-9, "a bulged polyline path circle is a region of 4 pi m2", string.Join(";", circle.Rooms.Select(r => r.RegionAreaSquareMetres)));
            double? Island(int style)
            {
                var paths = new[] { Poly(2, Rect(2000, 2000, 4000, 4000)), Poly(19, Rect(0, 0, 10000, 8000)), Poly(2, Rect(2500, 2500, 3500, 3500)) };
                var b = BriefExtract.FromDxf(Read(Hatch("R4", "ROOMS", paths, tail: "75 " + I(style) + "|76 1|98 1|10 7000|20 6000") + Text("T3", 7000, 6000, "Estudio")));
                return b.Rooms.Count == 1 && b.Rooms[0].Region is { Handle: "R4" } ? b.Rooms[0].RegionAreaSquareMetres : null;
            }
            var normal = Island(0);
            var outer = Island(1);
            var ignore = Island(2);
            C(normal is { } n && Math.Abs(n - 77) <= 1e-9 && outer is { } o && Math.Abs(o - 76) <= 1e-9 && ignore is { } g && Math.Abs(g - 80) <= 1e-9,
                "the outermost loop (flag 16) is the region; islands are subtracted by the style: normal 80 - 4 + 1, outer 80 - 4, ignore 80 m2", normal + " / " + outer + " / " + ignore);
            var largest = BriefExtract.FromDxf(Read(Hatch("R5", "ROOMS", new[] { Poly(2, Rect(1000, 1000, 2000, 2000)), Poly(2, Rect(0, 0, 6000, 5000)) }) + Text("T4", 4000, 4000, "Estudio")));
            C(largest.Rooms.Count == 1 && largest.Rooms[0].RegionAreaSquareMetres is { } la && Math.Abs(la - 29) <= 1e-9, "without external or outermost flags the largest loop is the outer one, the loop inside it an island (30 - 1 m2)",
                string.Join(";", largest.Rooms.Select(r => r.RegionAreaSquareMetres)));
            var external = BriefExtract.FromDxf(Read(Hatch("R6", "ROOMS", new[] { Poly(3, Rect(0, 0, 3000, 3000)), Poly(2, Rect(10000, 0, 20000, 10000)) }) + Text("T5", 1500, 1500, "Estudio")));
            C(external.Rooms.Count == 1 && external.Rooms[0].RegionAreaSquareMetres is { } ea && Math.Abs(ea - 9) <= 1e-9, "the external-flagged loop is the outer one even when another loop is larger",
                string.Join(";", external.Rooms.Select(r => r.RegionAreaSquareMetres)));
            var layered = BriefExtract.FromDxf(Read(Hatch("R7", "OTHER", new[] { DShape() }) + Text("T1", 2000, 1000, "Dormitorio")), new BriefExtractOptions { RegionLayers = new[] { "ROOMS" } });
            C(layered.Rooms.Count == 1 && layered.Rooms[0].Region is null, "a hatch on another layer is not a region", string.Join(";", layered.Rooms.Select(r => r.Region)));
            var empty = BriefExtract.FromDxf(Read(Hatch("R8", "ROOMS", new[] { Edges(0, LineEdge(0, 0, 1000, 0), LineEdge(1000, 0, 1000, 1000), LineEdge(1000, 1000, 0, 1000)) }) + Text("T1", 500, 500, "Dormitorio")),
                new BriefExtractOptions { RegionLayers = new[] { "ROOMS" } });
            var plainBrief = BriefExtract.FromDxf(Read(Text("T1", 500, 500, "Dormitorio")), new BriefExtractOptions { RegionLayers = new[] { "ROOMS" } });
            C(empty.Rooms.Count == 1 && empty.Rooms[0].Region is null && string.Join(",", empty.Uncertainties.Select(u => u.Code)) == string.Join(",", plainBrief.Uncertainties.Select(u => u.Code)),
                "a hatch on a region layer with no usable loop (a reader warning) is not a region and adds no cad-brief entry", string.Join(",", empty.Uncertainties.Select(u => u.Code)));
        }
        catch (Exception error) { C(false, "brief unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- typed warnings: open, degenerate, truncated, invalid, non-finite ----------
        try
        {
            var open = Read(Hatch("W1", "0", new[] { Edges(0, LineEdge(0, 0, 1000, 0), LineEdge(1000, 0, 1000, 1000), LineEdge(1000, 1000, 0, 1000)), PolyPath(2, false, Rect(0, 0, 10, 10)),
                PolyPath(2, false, new[] { (0.0, 0.0, 0.0), (10.0, 0.0, 0.0), (10.0, 10.0, 0.0), (0.0, 0.0, 0.0) }), Poly(2, Rect(5000, 0, 6000, 1000)) }) + Line("L"));
            var wo = Shapes(open.Entities);
            C(Handles(open.Entities) == "W1,L" && Codes(open) == "hatch-loop-open,hatch-loop-open" && wo.Count == 1 && wo[0].Loops.Count == 2 && wo[0].Loops[0].Edges.Count == 3,
                "an edge loop with a gap and an open polyline path whose ends are apart are hatch-loop-open and dropped; an open path ending on its start is a closed loop", State(open) + " " + string.Join(";", wo));
            var degenerate = Read(Hatch("W2", "0", new[] { Poly(2, (0, 0, 0), (1000, 0, 0), (2000, 0, 0)), Edges(0, ArcEdge(0, 0, 0, 0, 360, true)), Edges(0, EllipseEdge(0, 0, 100, 0, 1.5, 0, 360, true)),
                Edges(0, EllipseEdge(0, 0, 0, 0, 0.5, 0, 360, true)), Poly(2, Rect(0, 0, 1000, 1000)) }) + Line("L"));
            var wd = Shapes(degenerate.Entities);
            C(Handles(degenerate.Entities) == "W2,L" && Codes(degenerate) == "hatch-loop-degenerate,hatch-loop-degenerate,hatch-loop-degenerate,hatch-loop-degenerate" && wd.Count == 1 && wd[0].Loops.Count == 1,
                "a loop without area, a zero radius, an axis ratio above 1 and a zero major axis are hatch-loop-degenerate and dropped", State(degenerate) + " " + string.Join(";", wd));
            var shortPath = "92 2|72 0|73 1|93 4|10 0|20 0|10 100|20 0|10 100|20 100|97 0";
            var truncated = Read(Hatch("W3", "0", new[] { shortPath, Poly(2, Rect(0, 0, 1000, 1000)) }) + Hatch("W4", "0", new[] { "92 2|72 0|73 1|93 4|10 0|20 0|10 100" }, tail: "") + Line("L"));
            var wt = Shapes(truncated.Entities);
            C(Handles(truncated.Entities) == "W3,W4,L" && Codes(truncated) == "hatch-truncated,hatch-truncated" && wt.Count == 2 && wt[0].Loops.Count == 1 && wt[1].Loops.Count == 0,
                "a path with fewer vertices than declared and a hatch whose groups end inside a path are hatch-truncated; the next path and the next entity are read", State(truncated) + " " + string.Join(";", wt));
            var extra = Read(Hatch("W5", "0", new[] { "92 2|72 0|73 1|93 3|10 0|20 0|10 100|20 0|10 100|20 100|10 0|20 100|97 0", Poly(2, Rect(0, 0, 1000, 1000)) }) + Line("L"));
            C(Handles(extra.Entities) == "W5,L" && Codes(extra) == "hatch-truncated" && Shapes(extra.Entities).Single().Loops.Count == 1,
                "a path with more vertices than declared is hatch-truncated and dropped; the next path is read", State(extra));
            var counts = Read(Hatch("W6", "0", new[] { Poly(2, Rect(0, 0, 1000, 1000)) }, declared: 2) + Hatch("W7", "0", new[] { Edges(0, "72 7|10 0|20 0"), Poly(2, Rect(0, 0, 1000, 1000)) })
                + G("0 HATCH|5 W8|8 0|100 AcDbHatch|10 0|20 0|30 0|2 SOLID|70 1|71 0|75 0|76 1") + Line("L"));
            C(Handles(counts.Entities) == "W6,W7,W8,L" && Codes(counts) == "hatch-path-count-mismatch,hatch-edge-invalid,hatch-truncated" && Shapes(counts.Entities).Select(s => s.Loops.Count).SequenceEqual(new[] { 1, 1, 0 }),
                "a path count (91) other than the paths found is hatch-path-count-mismatch, an unknown edge type hatch-edge-invalid (its path dropped), a hatch without 91 hatch-truncated", State(counts));
            // The probe hatch: a polyline circle (bulges) and a full-ellipse edge path. A probe replaces the group at an
            // index of this list, or (index -1) inserts a group after the layer.
            static string Bad(int index, string code, string value)
            {
                var groups = new List<(string Code, string Value)>
                {
                    ("0", "HATCH"), ("5", "N1"), ("8", "0"), ("10", "0"), ("20", "0"), ("30", "0"), ("2", "SOLID"), ("70", "1"), ("71", "0"), ("91", "2"),
                    ("92", "2"), ("72", "1"), ("73", "1"), ("93", "2"), ("10", "1000"), ("20", "0"), ("42", "1"), ("10", "-1000"), ("20", "0"), ("42", "1"), ("97", "0"),
                    ("92", "1"), ("93", "1"), ("72", "3"), ("10", "0"), ("20", "0"), ("11", "100"), ("21", "0"), ("40", "0.5"), ("50", "0"), ("51", "360"), ("73", "1"), ("97", "0"),
                    ("75", "0"), ("76", "1"), ("98", "1"), ("10", "0"), ("20", "0"),
                };
                if (index >= 0)
                {
                    if (groups[index].Code != code) throw new InvalidOperationException("probe " + I(index) + " is group " + groups[index].Code + ", not " + code);
                    groups[index] = (code, value);
                }
                else groups.Insert(3, (code, value));
                return string.Concat(groups.Select(g => g.Code + "\n" + g.Value + "\n"));
            }
            var good = Read(Bad(1, "5", "N1") + Line("L"));
            C(Handles(good.Entities) == "N1,L" && good.Warnings.Count == 0 && Shapes(good.Entities).Single().Loops.Count == 2, "the base case of the non-finite probes is two closed loops", State(good));
            var bad = new[]
            {
                (3, "10", "nan"), (5, "30", "nan"), (-1, "210", "nan"), (-1, "230", "inf"), (-1, "67", "x"), (10, "92", "2.5"), (13, "93", "x"), (14, "10", "nan"), (15, "20", "inf"),
                (16, "42", "1e999"), (24, "10", "NaN"), (26, "11", "-Infinity"), (28, "40", "x"), (29, "50", "1e400"), (30, "51", "nan"), (31, "73", "x"),
            };
            var misses = new List<string>();
            foreach (var (index, code, value) in bad)
            {
                string got;
                try
                {
                    var d = DxfReader.Parse(Doc(Bad(index, code, value) + Line("L")), "bad.dxf");
                    got = Handles(d.Entities) + " " + Codes(d) + " " + Unsupported(d);
                }
                catch (DxfFormatException error) { got = "E-" + error.Code; }
                if (got != "L hatch-non-finite ") misses.Add(code + " " + value + " gave " + got);
            }
            C(misses.Count == 0, "a group that is not a finite number skips that hatch with hatch-non-finite (the file is not refused, the next entity is read)", string.Join("; ", misses));
        }
        catch (Exception error) { C(false, "warnings unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- cad-draft: hatches are never wall sides ----------
        try
        {
            var walls = G("0 LINE|5 W1|8 WALLS|10 0|20 0|11 5000|21 0|0 LINE|5 W2|8 WALLS|10 0|20 200|11 5000|21 200");
            var fill = Hatch("F1", "WALLS", new[] { Poly(3, Rect(0, 1000, 5000, 1200)) }) + Hatch("F2", "WALLS", new[] { Edges(1, LineEdge(0, 3000, 5000, 3000), LineEdge(5000, 3000, 5000, 3200), LineEdge(5000, 3200, 0, 3200), LineEdge(0, 3200, 0, 3000)) });
            var options = new CadToBimIrOptions(project);
            var plain = CadToBimIr.FromDxf(Read(walls), options);
            var drawn = CadToBimIr.FromDxf(Read(walls + fill), options);
            C(Shapes(Read(fill).Entities).Count == 2 && JsonSerializer.Serialize(drawn.Walls) == JsonSerializer.Serialize(plain.Walls) && plain.Walls.Count == 1 && drawn.Walls.All(w => w.Sources.All(s => s.EntityType == "LINE"))
                && drawn.Uncertainties.Count == plain.Uncertainties.Count,
                "cad-draft keeps 200 mm thick hatches on the wall layer out of the walls", string.Join(";", drawn.Uncertainties.Select(u => u.Code)));
            var pairs = WallPairDetector.Detect(Read(fill).Explode().Entities, new WallPairOptions(100, 300, 1000));
            var outline = WallPairDetector.Detect(Read(G("0 LWPOLYLINE|5 P1|8 WALLS|90 4|70 1|10 0|20 1000|10 5000|20 1000|10 5000|20 1200|10 0|20 1200")).Explode().Entities, new WallPairOptions(100, 300, 1000));
            C(pairs.Count == 0 && outline.Count >= 1, "wall-pair detection finds no pair in the hatches, but one in the same outline drawn as a closed LWPOLYLINE", I(pairs.Count) + " / " + I(outline.Count));
        }
        catch (Exception error) { C(false, "draft unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- MaxWork: a placed hatch costs one unit plus one per edge ----------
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
            var withLine = Read(G("0 INSERT|5 M1|8 0|2 CELL|10 0|20 0|70 10|71 10|44 100|45 100"), G(block) + Line("K1") + G("0 ENDBLK|5 B1|8 0"));
            var withHatch = Read(G("0 INSERT|5 M1|8 0|2 CELL|10 0|20 0|70 10|71 10|44 100|45 100"), G(block) + Hatch("K1", "0", new[] { Poly(2, Rect(0, 0, 10, 10)) }) + G("0 ENDBLK|5 B1|8 0"));
            var lineWork = Threshold(withLine);
            var hatchWork = Threshold(withHatch);
            C(lineWork == 200 && hatchWork == 600, "a MINSERT of 100 cells holding one four-edge hatch needs MaxWork 600 (one LINE: 200)", I(lineWork) + " / " + I(hatchWork));
        }
        catch (Exception error) { C(false, "work unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- drawings without a visible HATCH: cad-draft and cad-brief bytes unchanged ----------
        try
        {
            var hidden = Read(Hatch("HZ1", "WALLS", new[] { Poly(3, Rect(0, 0, 5000, 200)) }, extra: "67 1") + Hatch("HZ2", "ROOMS", new[] { DShape() }, extra: "60 1"));
            C(Shapes(hidden.Entities).Count == 2, "the paper-space and invisible hatches are read", State(hidden));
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
            C(misses.Count == 0, "a paper-space and an invisible hatch added to every fixture leave cad-draft and cad-brief bytes unchanged", string.Join(",", misses));
        }
        catch (Exception error) { C(false, "unchanged unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }
    }
}
