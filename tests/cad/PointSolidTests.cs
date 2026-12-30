using Bim.Cad;
using System.Globalization;
using System.Text.Json;

// P6-115 POINT, SOLID and TRACE oracle. The reader keeps a POINT (WCS location 10/20/30, thickness 39, extrusion
// 210/220/230) and a SOLID or TRACE (OCS corners 10/20/30, 11/21/31, 12/22/32 and the optional 13/23/33, thickness 39,
// extrusion 210/220/230) as one entity with its provenance, in ENTITIES and BLOCKS; placed copies go through every
// INSERT and MINSERT cell (non-uniform and mirrored scales, and an exact -Z insert, included). A SOLID/TRACE keeps its
// four corners in file order and its closed loop in drawing order 1-2-4-3, a triangle 1-2-3 when corners 3 and 4
// coincide (13/23 absent or equal to 12/22). These tests read the entities through the model JSON (kinds "point",
// "solid" and "trace"), so they compile against the model before P6-115. Also: groups that are not finite numbers skip
// the entity with point-/solid-/trace-non-finite (never refusing the file or swallowing the next entity); a tilted or
// zero SOLID extrusion is typed unsupported; the output is deterministic; wall detection, cad-draft and cad-brief of
// every fixture are unchanged by added points and solids. Unit-tested evidence only.
internal static class PointSolidTests
{
    private static string F(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    private static string I(int value) => value.ToString(CultureInfo.InvariantCulture);
    private static string G(string spec) => string.Concat(spec.Split('|').Select(item => { var space = item.IndexOf(' ', StringComparison.Ordinal); return item[..space] + "\n" + item[(space + 1)..] + "\n"; }));
    private static string Doc(string entities, string blocks = "") =>
        G("0 SECTION|2 HEADER|9 $INSUNITS|70 4|0 ENDSEC")
        + (blocks.Length > 0 ? G("0 SECTION|2 BLOCKS") + blocks + G("0 ENDSEC") : "")
        + G("0 SECTION|2 ENTITIES") + entities + G("0 ENDSEC|0 EOF");
    private static DxfDrawing Read(string entities, string blocks = "") => DxfReader.Parse(Doc(entities, blocks), "ps.dxf");
    private static string Line(string handle, string layer = "0") => G("0 LINE|5 " + handle + "|8 " + layer + "|10 0|20 0|11 10|21 0");
    private static string Codes(IEnumerable<DxfWarning> warnings) => string.Join(",", warnings.Select(w => w.Code));
    private static string Handles(IEnumerable<DxfEntity> entities) => string.Join(",", entities.Select(e => e.Provenance.Handle));
    private static string Unsupported(DxfDrawing d) => string.Join(",", d.Unsupported.Select(u => u.Handle + ":" + u.EntityType + ":" + (u.Reason ?? "null")));
    private static string State(DxfDrawing d) => "entities " + Handles(d.Entities) + " warnings " + string.Join(";", d.Warnings.Select(w => w.Code + "@" + I(w.Line) + " " + w.Message)) + " unsupported " + Unsupported(d);

    private static string Point(string handle, string layer, double x, double y, double z, string extra = "") =>
        G("0 POINT|5 " + handle + "|330 1F|100 AcDbEntity|8 " + layer + "|100 AcDbPoint|10 " + F(x) + "|20 " + F(y) + "|30 " + F(z) + (extra.Length > 0 ? "|" + extra : ""));

    // A SOLID or TRACE with corners 1..3 and, when given, corner 4; extra groups go after the corners.
    private static string Solid(string type, string handle, string layer, (double X, double Y)[] corners, double z = 0, string extra = "")
    {
        var groups = "0 " + type + "|5 " + handle + "|100 AcDbEntity|8 " + layer + "|100 AcDbTrace";
        for (var k = 0; k < corners.Length; k++)
            groups += "|1" + I(k) + " " + F(corners[k].X) + "|2" + I(k) + " " + F(corners[k].Y) + "|3" + I(k) + " " + F(z);
        return G(groups + (extra.Length > 0 ? "|" + extra : ""));
    }

    private sealed record Pt(string? Handle, string Layer, string Type, int Line, string Path, bool Paper, bool Invisible, double[] Location, double Elevation, double Thickness, double[] Extrusion)
    {
        public override string ToString() => (Handle ?? "-") + "@" + Path + " " + Layer + " " + Type + " " + P(Location) + " z " + F(Elevation) + " t " + F(Thickness) + " n " + P(Extrusion);
    }

    private sealed record Sd(string? Handle, string Layer, string Type, string Kind, int Line, string Path, List<double[]> Corners, List<double[]> Loop, bool Closed, double Elevation, double Thickness, double[] Extrusion)
    {
        public override string ToString() => (Handle ?? "-") + "@" + Path + " " + Layer + " " + Kind + " corners " + string.Join("", Corners.Select(P)) + " loop " + string.Join("", Loop.Select(P)) + " z " + F(Elevation) + " t " + F(Thickness) + " n " + P(Extrusion);
    }

    private static string P(double[] p) => "(" + string.Join(",", p.Select(F)) + ")";
    private static double[] Pt2(JsonElement e) => e.EnumerateArray().Select(v => v.ValueKind == JsonValueKind.Null ? double.NaN : v.GetDouble()).ToArray();

    private static string Json(IReadOnlyList<DxfEntity> entities) =>
        DxfJson.Serialize(new DxfDrawing("p.dxf", 4, DxfUnits.Millimetres, 0.001, Array.Empty<DxfLayer>(), Array.Empty<DxfBlock>(), entities, Array.Empty<DxfProvenance>(), Array.Empty<DxfWarning>()));

    private static string PathOf(JsonElement e) => string.Join(">", e.GetProperty("insert_path").EnumerateArray().Select(p => p.GetString()));

    private static List<Pt> Points(IReadOnlyList<DxfEntity> entities)
    {
        using var document = JsonDocument.Parse(Json(entities));
        var list = new List<Pt>();
        foreach (var e in document.RootElement.GetProperty("entities").EnumerateArray())
        {
            if (e.GetProperty("kind").GetString() != "point") continue;
            list.Add(new Pt(e.GetProperty("handle").GetString(), e.GetProperty("layer").GetString() ?? "", e.GetProperty("type").GetString() ?? "", e.GetProperty("line").GetInt32(), PathOf(e),
                e.GetProperty("paper_space").GetBoolean(), e.GetProperty("invisible").GetBoolean(), Pt2(e.GetProperty("location")), e.GetProperty("elevation").GetDouble(),
                e.GetProperty("thickness").GetDouble(), Pt2(e.GetProperty("extrusion"))));
        }
        return list;
    }

    private static List<Sd> Solids(IReadOnlyList<DxfEntity> entities)
    {
        using var document = JsonDocument.Parse(Json(entities));
        var list = new List<Sd>();
        foreach (var e in document.RootElement.GetProperty("entities").EnumerateArray())
        {
            var kind = e.GetProperty("kind").GetString() ?? "";
            if (kind is not ("solid" or "trace")) continue;
            list.Add(new Sd(e.GetProperty("handle").GetString(), e.GetProperty("layer").GetString() ?? "", e.GetProperty("type").GetString() ?? "", kind, e.GetProperty("line").GetInt32(), PathOf(e),
                e.GetProperty("corners").EnumerateArray().Select(Pt2).ToList(), e.GetProperty("loop").EnumerateArray().Select(Pt2).ToList(), e.GetProperty("closed").GetBoolean(),
                e.GetProperty("elevation").GetDouble(), e.GetProperty("thickness").GetDouble(), Pt2(e.GetProperty("extrusion"))));
        }
        return list;
    }

    private static string Kinds(IReadOnlyList<DxfEntity> entities)
    {
        using var document = JsonDocument.Parse(Json(entities));
        return string.Join(",", document.RootElement.GetProperty("entities").EnumerateArray().Select(e => e.GetProperty("kind").GetString()));
    }

    private static bool Near(double[] actual, (double X, double Y) expected, double eps = 1e-9) =>
        actual.Length == 2 && Math.Abs(actual[0] - expected.X) <= eps * Math.Max(1, Math.Abs(expected.X)) && Math.Abs(actual[1] - expected.Y) <= eps * Math.Max(1, Math.Abs(expected.Y));

    private static bool Same(List<double[]> actual, (double X, double Y)[] expected, double eps = 1e-9) =>
        actual.Count == expected.Length && actual.Zip(expected).All(pair => Near(pair.First, pair.Second, eps));

    // The 1-2-4-3 drawing order of four corners, a triangle when the third and fourth are equal.
    private static (double X, double Y)[] Loop((double X, double Y)[] c) => c[2] == c[3] ? new[] { c[0], c[1], c[2] } : new[] { c[0], c[1], c[3], c[2] };

    // An independent block-to-world map: insertion + R(rotation) ((column spacing, row spacing) + S (p - base)).
    private static (double X, double Y) Place((double X, double Y) p, (double X, double Y) insertion, double sx, double sy, double degrees, (double X, double Y) basePoint = default, (double X, double Y) cell = default)
    {
        var a = degrees * Math.PI / 180;
        var lx = cell.X + sx * (p.X - basePoint.X);
        var ly = cell.Y + sy * (p.Y - basePoint.Y);
        return (insertion.X + Math.Cos(a) * lx - Math.Sin(a) * ly, insertion.Y + Math.Sin(a) * lx + Math.Cos(a) * ly);
    }

    // The arbitrary axis algorithm, written out here: an OCS point (x, y, z) in world coordinates for normal n.
    private static (double X, double Y, double Z) Ocs(double nx, double ny, double nz, double x, double y, double z)
    {
        var length = Math.Sqrt(nx * nx + ny * ny + nz * nz);
        nx /= length; ny /= length; nz /= length;
        double ax, ay, az;
        if (Math.Abs(nx) < 1.0 / 64 && Math.Abs(ny) < 1.0 / 64) (ax, ay, az) = (nz, 0, -nx); // Wy x N
        else (ax, ay, az) = (-ny, nx, 0); // Wz x N
        var la = Math.Sqrt(ax * ax + ay * ay + az * az);
        ax /= la; ay /= la; az /= la;
        double bx = ny * az - nz * ay, by = nz * ax - nx * az, bz = nx * ay - ny * ax; // N x Ax
        return (x * ax + y * bx + z * nx, x * ay + y * by + z * ny, x * az + y * bz + z * nz);
    }

    public static void Run(Action<bool, string, string> check, string fixtures)
    {
        void C(bool condition, string name, string detail = "") => check(condition, "point-solid " + name, detail);
        var project = Guid.Parse("6f0c6a52-4d3b-4a8e-9b51-2f6f9d0e7a11");

        // ---------- POINT: ENTITIES and BLOCKS, provenance, z, thickness, extrusion ----------
        try
        {
            var d = Read(Point("P1", "ANNO", 1.5, -2.5, 3.25, "39 7|210 0|220 0|230 1|50 30|67 1|60 1") + Line("L1"));
            var points = Points(d.Entities);
            var p = points.Count == 1 ? points[0] : null;
            C(Handles(d.Entities) == "P1,L1" && Kinds(d.Entities) == "point,line" && d.Warnings.Count == 0 && d.Unsupported.Count == 0
                && p is { Handle: "P1", Layer: "ANNO", Type: "POINT", Line: 15, Path: "", Paper: true, Invisible: true, Elevation: 3.25, Thickness: 7 } && Near(p.Location, (1.5, -2.5))
                && p.Extrusion.SequenceEqual(new[] { 0.0, 0.0, 1.0 }),
                "a POINT is read as one point with its handle, layer, line, paper-space and invisible flags, WCS location, z, thickness and extrusion; the next entity is read", State(d) + " " + string.Join(";", points));
            var prov = d.Entities.Count > 0 ? d.Entities[0].Provenance : null;
            C(prov is { SourceFile: "ps.dxf", Handle: "P1", Layer: "ANNO", EntityType: "POINT", Line: 15, Reason: null, InsertPath.Count: 0 }, "provenance of the POINT record", prov?.ToString() ?? "null");
            var defaults = Read(G("0 POINT|8 0|10 4|20 5"));
            var q = Points(defaults.Entities);
            C(defaults.Warnings.Count == 0 && q.Count == 1 && q[0] is { Handle: null, Elevation: 0, Thickness: 0 } && Near(q[0].Location, (4, 5)) && q[0].Extrusion.SequenceEqual(new[] { 0.0, 0.0, 1.0 }),
                "a POINT without handle, z, thickness or extrusion reads them as null, 0, 0 and (0, 0, 1)", State(defaults) + " " + string.Join(";", q));
            // The POINT location is a WCS point: no extrusion moves it; the extrusion is kept as read.
            var ocs = Read(Point("N1", "0", 10, 20, 5, "210 0|220 0|230 -1") + Point("N2", "0", 10, 20, 5, "210 0.6|220 0|230 0.8") + Point("N3", "0", 10, 20, 5, "210 1e-8|220 0|230 1") + Point("N4", "0", 10, 20, 5, "210 0|220 0|230 0"));
            var r = Points(ocs.Entities);
            C(ocs.Warnings.Count == 0 && ocs.Unsupported.Count == 0 && r.Count == 4 && r.All(x => Near(x.Location, (10, 20)) && x.Elevation == 5)
                && string.Join(" ", r.Select(x => P(x.Extrusion))) == "(0,0,-1) (0.6,0,0.8) (1E-08,0,1) (0,0,0)",
                "a POINT location is in WCS: -Z, tilted, near +Z and zero extrusions leave it where it is and are kept as read", State(ocs) + " " + string.Join(";", r));
            var blocks = Read(Line("L"), G("0 BLOCK|5 B0|8 0|2 PB|70 0|10 0|20 0|30 0") + Point("BP", "0", 1, 2, 3) + Solid("SOLID", "BS", "S", new[] { (0.0, 0.0), (1.0, 0.0), (0.0, 1.0) }) + G("0 ENDBLK|5 B1|8 0"));
            var inBlock = blocks.Blocks.Count == 1 ? blocks.Blocks[0].Entities : Array.Empty<DxfEntity>();
            C(Kinds(inBlock) == "point,solid" && Handles(inBlock) == "BP,BS" && blocks.Unsupported.Count == 0 && blocks.Warnings.Count == 0,
                "a POINT and a SOLID in a BLOCK are read with the block", State(blocks) + " " + Kinds(inBlock));
        }
        catch (Exception error) { C(false, "point unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- SOLID and TRACE: corners, drawing order, triangles ----------
        try
        {
            var quad = new[] { (0.0, 0.0), (4000.0, 0.0), (0.0, 3000.0), (4000.0, 3000.0) };
            var d = Read(Solid("SOLID", "S1", "FILL", quad, 0, "39 2") + Solid("TRACE", "T1", "FILL", quad) + Solid("SOLID", "S2", "FILL", new[] { (0.0, 0.0), (10.0, 0.0), (5.0, 8.0) })
                + Solid("SOLID", "S3", "FILL", new[] { (0.0, 0.0), (10.0, 0.0), (5.0, 8.0), (5.0, 8.0) }) + Line("L1"));
            var s = Solids(d.Entities);
            Sd? Find(string handle) => s.SingleOrDefault(x => x.Handle == handle);
            var s1 = Find("S1");
            var t1 = Find("T1");
            var s2 = Find("S2");
            var s3 = Find("S3");
            C(Handles(d.Entities) == "S1,T1,S2,S3,L1" && Kinds(d.Entities) == "solid,trace,solid,solid,line" && d.Warnings.Count == 0 && d.Unsupported.Count == 0,
                "SOLID and TRACE records are read as kinds solid and trace, and the next entity is read", State(d));
            C(s1 is { Type: "SOLID", Layer: "FILL", Line: 15, Closed: true, Thickness: 2, Elevation: 0 } && Same(s1.Corners, quad) && Same(s1.Loop, Loop(quad)) && s1.Extrusion.SequenceEqual(new[] { 0.0, 0.0, 1.0 })
                && t1 is { Type: "TRACE", Closed: true } && Same(t1.Corners, quad) && Same(t1.Loop, Loop(quad)),
                "a four-corner SOLID or TRACE keeps its corners in file order and its closed loop in the 1-2-4-3 drawing order", string.Join(";", s));
            var tri = new[] { (0.0, 0.0), (10.0, 0.0), (5.0, 8.0) };
            C(s2 is { Closed: true } && Same(s2.Corners, new[] { tri[0], tri[1], tri[2], tri[2] }) && Same(s2.Loop, tri) && s3 is not null && Same(s3.Loop, tri),
                "a SOLID without corner 4 (13/23), or with corner 4 equal to corner 3, is a closed triangle 1-2-3 (corner 4 reads as corner 3)", string.Join(";", s));
            var prov = d.Entities.Count > 1 ? d.Entities[1].Provenance : null;
            C(prov is { SourceFile: "ps.dxf", Handle: "T1", Layer: "FILL", EntityType: "TRACE", Reason: null, InsertPath.Count: 0 }, "provenance of the TRACE record", prov?.ToString() ?? "null");
            // Missing corners are entity-invalid; a lone 13 or 23 too.
            var missing = Read(G("0 SOLID|5 M1|8 0|10 0|20 0|11 1|21 0") + G("0 TRACE|5 M2|8 0|10 0|20 0|11 1|21 0|12 0|22 1|13 1") + G("0 SOLID|5 M3|8 0|10 0|20 0|12 1|22 1|13 2|23 2") + Line("L"));
            C(Handles(missing.Entities) == "L" && Codes(missing.Warnings) == "entity-invalid,entity-invalid,entity-invalid" && missing.Unsupported.Count == 0,
                "a SOLID or TRACE without corners 1-3, or with only one of 13/23, is skipped with entity-invalid", State(missing));
        }
        catch (Exception error) { C(false, "solid unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- SOLID OCS: exact -Z, near +Z, tilted and zero extrusions ----------
        try
        {
            var quad = new[] { (1000.0, 0.0), (3000.0, 0.0), (1000.0, 2000.0), (3000.0, 2000.0) };
            var mirrored = Read(Solid("SOLID", "Z1", "0", quad, 50, "210 0|220 0|230 -1"));
            var z = Solids(mirrored.Entities);
            var flipped = quad.Select(c => (-c.Item1, c.Item2)).ToArray();
            C(mirrored.Warnings.Count == 0 && z.Count == 1 && z[0].Elevation == -50 && z[0].Extrusion.SequenceEqual(new[] { 0.0, 0.0, -1.0 }) && Same(z[0].Corners, flipped) && Same(z[0].Loop, Loop(flipped)),
                "under an exact -Z extrusion the OCS x of every corner is mirrored and the elevation is the world z (-50)", State(mirrored) + " " + string.Join(";", z));
            var near = Read(Solid("TRACE", "Z2", "0", quad, 100, "210 1e-7|220 2e-7|230 1"));
            var n = Solids(near.Entities);
            var world = quad.Select(c => Ocs(1e-7, 2e-7, 1, c.Item1, c.Item2, 100)).ToArray();
            var expected = world.Select(w => (w.X, w.Y)).ToArray();
            C(near.Warnings.Count == 0 && n.Count == 1 && Same(n[0].Corners, expected, 1e-12) && Same(n[0].Loop, Loop(expected), 1e-12) && Math.Abs(n[0].Elevation - world[0].Z) <= 1e-9,
                "under a near +Z extrusion every corner (with its z) goes through the arbitrary-axis OCS", State(near) + " " + string.Join(";", n) + " expected " + string.Join("", expected.Select(e => "(" + F(e.X) + "," + F(e.Y) + ")")));
            var tilted = Read(Solid("SOLID", "Z3", "0", quad, 0, "210 0.6|220 0|230 0.8") + Solid("TRACE", "Z4", "0", quad, 0, "210 0|220 0|230 0") + Line("L"));
            C(Handles(tilted.Entities) == "L" && Unsupported(tilted) == "Z3:SOLID:ocs-non-planar,Z4:TRACE:ocs-invalid" && Codes(tilted.Warnings) == "ocs-non-planar,ocs-invalid",
                "a tilted or zero SOLID/TRACE extrusion is typed unsupported once each", State(tilted));
        }
        catch (Exception error) { C(false, "ocs unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- placed through INSERT and MINSERT: non-uniform, mirrored, arrays, -Z inserts ----------
        try
        {
            var corners = new[] { (10.0, 10.0), (110.0, 10.0), (10.0, 60.0), (110.0, 80.0) };
            var block = G("0 BLOCK|5 B0|8 0|2 PS|70 0|10 5|20 5|30 0") + Point("BP", "0", 25, 35, 9) + Solid("SOLID", "BS", "0", corners, 4) + Solid("TRACE", "BT", "KEEP", new[] { (0.0, 0.0), (20.0, 0.0), (10.0, 30.0) }) + G("0 ENDBLK|5 B1|8 0");
            var drawing = Read(G("0 INSERT|5 I1|8 A|2 PS|10 1000|20 2000|41 2|42 -0.5|50 30") + G("0 INSERT|5 I2|8 A|2 PS|10 0|20 5000|41 -1.5|42 1.5")
                + G("0 INSERT|5 I3|8 A|2 PS|10 0|20 9000|41 1|42 3|50 90|70 2|71 3|44 400|45 -700") + G("0 INSERT|5 I4|8 A|2 PS|10 300|20 400|41 2|42 1|50 20|210 0|220 0|230 -1"), block);
            var x = drawing.Explode();
            var pts = Points(x.Entities);
            var sds = Solids(x.Entities);
            var paths = string.Join(" ", x.Entities.Select(e => string.Join(">", e.Provenance.InsertPath) + ":" + e.Provenance.Handle + ":" + e.Provenance.Layer));
            var cells = string.Join(" ", new[] { "[0,0]", "[0,1]", "[1,0]", "[1,1]", "[2,0]", "[2,1]" }.Select(c => "I3" + c + ":BP:A I3" + c + ":BS:A I3" + c + ":BT:KEEP"));
            C(x.Warnings.Count == 0 && paths == "I1:BP:A I1:BS:A I1:BT:KEEP I2:BP:A I2:BS:A I2:BT:KEEP " + cells + " I4:BP:A I4:BS:A I4:BT:KEEP"
                && pts.All(e => e.Elevation == 0) && sds.All(e => e.Elevation == 0 && e.Closed),
                "every block POINT, SOLID and TRACE is placed once per INSERT and MINSERT cell, layer 0 taking the insert's layer, with its insert path and a consumed elevation", paths + " warnings " + Codes(x.Warnings));
            var misses = new List<string>();
            void Expect(string path, Func<(double X, double Y), (double X, double Y)> map)
            {
                var point = pts.SingleOrDefault(e => e.Path == path);
                if (point is null || !Near(point.Location, map((25, 35)))) misses.Add(path + " point " + point);
                var solid = sds.SingleOrDefault(e => e.Path == path && e.Handle == "BS");
                var placed = corners.Select(map).ToArray();
                if (solid is null || !Same(solid.Corners, placed) || !Same(solid.Loop, Loop(placed))) misses.Add(path + " solid " + solid);
                var trace = sds.SingleOrDefault(e => e.Path == path && e.Handle == "BT");
                var triangle = new[] { (0.0, 0.0), (20.0, 0.0), (10.0, 30.0) }.Select(map).ToArray();
                if (trace is null || trace.Kind != "trace" || trace.Loop.Count != 3 || !Same(trace.Loop, triangle)) misses.Add(path + " trace " + trace);
            }
            Expect("I1", c => Place(c, (1000, 2000), 2, -0.5, 30, (5, 5)));
            Expect("I2", c => Place(c, (0, 5000), -1.5, 1.5, 0, (5, 5)));
            for (var row = 0; row < 3; row++)
                for (var column = 0; column < 2; column++)
                {
                    var (rr, cc) = (row, column);
                    Expect("I3[" + I(rr) + "," + I(cc) + "]", c => Place(c, (0, 9000), 1, 3, 90, (5, 5), (cc * 400.0, rr * -700.0)));
                }
            // An exact -Z insert: its OCS placement mirrored in world x.
            Expect("I4", c => { var o = Place(c, (300, 400), 2, 1, 20, (5, 5)); return (-o.X, o.Y); });
            C(misses.Count == 0, "placed points and corners match an independent insertion + R (cell + S (p - base)) map, mirrored in x for the -Z insert; loops keep 1-2-4-3 order and the triangle stays a triangle", string.Join("; ", misses));
            var ps = x.Entities.FirstOrDefault(e => e.Provenance.Handle == "BP")?.Provenance;
            C(ps is { EntityType: "POINT", Line: > 0, SourceFile: "ps.dxf" } && ps.InsertPath.SequenceEqual(new[] { "I1" }), "a placed POINT keeps its source provenance with the insert path", ps?.ToString() ?? "null");
            // Extrusion stays the source's on a placed copy.
            C(pts.All(e => e.Extrusion.SequenceEqual(new[] { 0.0, 0.0, 1.0 })) && sds.All(e => e.Extrusion.SequenceEqual(new[] { 0.0, 0.0, 1.0 })), "placed copies keep the source extrusion", string.Join(";", pts.Take(2)));
            // A placed copy whose coordinates overflow is dropped with point-non-finite / solid-non-finite / trace-non-finite.
            var huge = Read(G("0 INSERT|5 X1|8 0|2 BIG|10 0|20 0|41 1e200|42 1e200") + Line("L"),
                G("0 BLOCK|5 B0|8 0|2 BIG|70 0|10 0|20 0|30 0") + Point("XP", "0", 1e200, 0, 0) + Solid("SOLID", "XS", "0", new[] { (0.0, 0.0), (1e200, 0.0), (0.0, 1.0) }) + Solid("TRACE", "XT", "0", new[] { (0.0, 0.0), (1.0, 0.0), (0.0, 1e200) }) + G("0 ENDBLK|5 B1|8 0"));
            var exploded = huge.Explode();
            C(Handles(exploded.Entities) == "L" && Codes(exploded.Warnings) == "point-non-finite,solid-non-finite,trace-non-finite",
                "a placed POINT, SOLID or TRACE whose coordinates overflow is dropped with its own non-finite explode warning", Handles(exploded.Entities) + " " + Codes(exploded.Warnings));
        }
        catch (Exception error) { C(false, "explode unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- malformed group values: the entity alone is skipped, the file is read ----------
        try
        {
            var misses = new List<string>();
            var cases = new (string Type, string Record)[]
            {
                ("point", "0 POINT|5 Q|8 0|10 abc|20 0"), ("point", "0 POINT|5 Q|8 0|10 0|20 1e999"), ("point", "0 POINT|5 Q|8 0|10 0|20 0|30 nan"),
                ("point", "0 POINT|5 Q|8 0|10 0|20 0|39 x"), ("point", "0 POINT|5 Q|8 0|10 0|20 0|210 inf"), ("point", "0 POINT|5 Q|8 0|10 0|20 0|230 -"),
                ("point", "0 POINT|5 Q|8 0|67 x|10 0|20 0"), ("point", "0 POINT|5 Q|8 0|60 1.5|10 0|20 0"),
                ("solid", "0 SOLID|5 Q|8 0|10 0|20 0|11 1|21 x|12 0|22 1"), ("solid", "0 SOLID|5 Q|8 0|10 0|20 0|11 1|21 0|12 0|22 1|13 nan|23 1"),
                ("solid", "0 SOLID|5 Q|8 0|10 0|20 0|30 q|11 1|21 0|12 0|22 1"), ("solid", "0 SOLID|5 Q|8 0|10 0|20 0|11 1|21 0|31 q|12 0|22 1"),
                ("solid", "0 SOLID|5 Q|8 0|10 0|20 0|11 1|21 0|12 0|22 1|32 q"), ("solid", "0 SOLID|5 Q|8 0|10 0|20 0|11 1|21 0|12 0|22 1|13 1|23 1|33 q"),
                ("solid", "0 SOLID|5 Q|8 0|10 0|20 0|11 1|21 0|12 0|22 1|39 q"), ("solid", "0 SOLID|5 Q|8 0|10 0|20 0|11 1|21 0|12 0|22 1|220 q"),
                ("trace", "0 TRACE|5 Q|8 0|10 0|20 0|11 1e400|21 0|12 0|22 1"), ("trace", "0 TRACE|5 Q|8 0|67 z|10 0|20 0|11 1|21 0|12 0|22 1"),
            };
            foreach (var (type, record) in cases)
            {
                string got;
                try
                {
                    var d = DxfReader.Parse(Doc(G(record) + Line("L")), "bad.dxf");
                    got = Handles(d.Entities) + " " + Codes(d.Warnings) + " " + Unsupported(d);
                }
                catch (DxfFormatException error) { got = "E-" + error.Code; }
                if (got != "L " + type + "-non-finite ") misses.Add(record + " gave " + got);
            }
            C(misses.Count == 0, "a group that is not a finite number or integer skips that POINT/SOLID/TRACE with point-/solid-/trace-non-finite (the file is not refused, the next entity is read)", string.Join("; ", misses));
            var inBlock = DxfReader.Parse(Doc(Line("L"), G("0 BLOCK|5 B0|8 0|2 Q|70 0|10 0|20 0|0 POINT|5 Q1|8 0|10 x|20 0|0 LINE|5 QL|8 0|10 0|20 0|11 1|21 1|0 ENDBLK|5 B1|8 0")), "bad.dxf");
            C(inBlock.Blocks.Count == 1 && Handles(inBlock.Blocks[0].Entities) == "QL" && Codes(inBlock.Warnings) == "point-non-finite", "in a BLOCK the malformed POINT alone is skipped", State(inBlock));
            var missingPoint = Read(G("0 POINT|5 Q|8 0|10 1") + Line("L"));
            C(Handles(missingPoint.Entities) == "L" && Codes(missingPoint.Warnings) == "entity-invalid" && missingPoint.Unsupported.Count == 0, "a POINT without 10/20 is skipped with entity-invalid", State(missingPoint));
            // A LINE with a bad number still refuses the file as before.
            string refused;
            try { DxfReader.Parse(Doc(Point("P", "0", 0, 0, 0) + G("0 LINE|5 L|8 0|10 x|20 0|11 1|21 0")), "bad.dxf"); refused = "read"; }
            catch (DxfFormatException error) { refused = error.Code; }
            C(refused == "bad-number", "a LINE with a bad number after a POINT still refuses the file with bad-number", refused);
        }
        catch (Exception error) { C(false, "malformed unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- determinism ----------
        try
        {
            var text = Doc(Point("P1", "A", 0.1, 0.2, 0.3, "39 0.7") + Solid("SOLID", "S1", "B", new[] { (0.1, 0.2), (1.3, 0.2), (0.1, 2.7), (1.9, 3.1) }, 0.5) + Solid("TRACE", "T1", "B", new[] { (0.0, 0.0), (1.0, 0.0), (0.5, 0.9) }),
                G("0 BLOCK|5 B0|8 0|2 PB|70 0|10 0|20 0|30 0") + Point("BP", "0", 1.25, 2.5, 0) + G("0 ENDBLK|5 B1|8 0"));
            var lf = DxfJson.Serialize(DxfReader.Parse(text, "det.dxf"));
            var crlf = DxfJson.Serialize(DxfReader.Parse(text.Replace("\n", "\r\n", StringComparison.Ordinal), "det.dxf"));
            var previous = CultureInfo.CurrentCulture;
            string de;
            try { CultureInfo.CurrentCulture = new CultureInfo("de-DE"); de = DxfJson.Serialize(DxfReader.Parse(text, "det.dxf")); }
            finally { CultureInfo.CurrentCulture = previous; }
            C(lf == crlf && lf == de && lf == DxfJson.Serialize(DxfReader.Parse(text, "det.dxf"))
                && lf.Contains("\"kind\":\"point\",\"location\":[0.1,0.2],\"elevation\":0.3,\"thickness\":0.7,\"extrusion\":[0,0,1]", StringComparison.Ordinal)
                && lf.Contains("\"kind\":\"solid\",\"corners\":[[0.1,0.2],[1.3,0.2],[0.1,2.7],[1.9,3.1]],\"loop\":[[0.1,0.2],[1.3,0.2],[1.9,3.1],[0.1,2.7]],\"closed\":true,\"elevation\":0.5,\"thickness\":0,\"extrusion\":[0,0,1]", StringComparison.Ordinal)
                && lf.Contains("\"kind\":\"trace\",\"corners\":[[0,0],[1,0],[0.5,0.9],[0.5,0.9]],\"loop\":[[0,0],[1,0],[0.5,0.9]],\"closed\":true", StringComparison.Ordinal),
                "model JSON of points, solids and traces is the same for LF, CRLF, de-DE and repeated reads, with fixed member order", lf);
            var d = DxfReader.Parse(text, "det.dxf");
            C(DxfJson.Serialize(d with { Entities = d.Explode().Entities }) == DxfJson.Serialize(d with { Entities = d.Explode().Entities }), "exploded output is deterministic", "");
        }
        catch (Exception error) { C(false, "determinism unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- wall detection, cad-draft and cad-brief: points and solids are never walls ----------
        try
        {
            var walls = G("0 LINE|5 W1|8 WALLS|10 0|20 0|11 5000|21 0|0 LINE|5 W2|8 WALLS|10 0|20 200|11 5000|21 200");
            var fill = Solid("SOLID", "F1", "WALLS", new[] { (0.0, 1000.0), (5000.0, 1000.0), (0.0, 1200.0), (5000.0, 1200.0) }) + Solid("TRACE", "F2", "WALLS", new[] { (0.0, 3000.0), (5000.0, 3000.0), (0.0, 3200.0), (5000.0, 3200.0) })
                + Point("F3", "WALLS", 0, 5000, 0) + Point("F4", "WALLS", 5000, 5000, 0);
            var options = new CadToBimIrOptions(project);
            var plain = CadToBimIr.FromDxf(Read(walls), options);
            var drawn = CadToBimIr.FromDxf(Read(walls + fill), options);
            C(Kinds(Read(fill).Entities) == "solid,trace,point,point" && JsonSerializer.Serialize(drawn) == JsonSerializer.Serialize(plain) && plain.Walls.Count == 1,
                "cad-draft keeps 200 mm thick solids and traces and points on the wall layer out of the walls and reports", JsonSerializer.Serialize(drawn.Uncertainties));
            var pairs = WallPairDetector.Detect(Read(fill).Explode().Entities, new WallPairOptions(100, 300, 1000));
            var outline = WallPairDetector.Detect(Read(G("0 LWPOLYLINE|5 P1|8 WALLS|90 4|70 1|10 0|20 1000|10 5000|20 1000|10 5000|20 1200|10 0|20 1200")).Explode().Entities, new WallPairOptions(100, 300, 1000));
            C(pairs.Count == 0 && outline.Count >= 1, "wall-pair detection finds no pair in the solids and traces, but one in the same outline drawn as a closed LWPOLYLINE", I(pairs.Count) + " / " + I(outline.Count));

            var added = Read(fill.Replace("WALLS", "0", StringComparison.Ordinal) + Point("G1", "ROOMS", 100, 100, 0) + Solid("SOLID", "G2", "ROOMS", new[] { (0.0, 0.0), (9000.0, 0.0), (0.0, 9000.0), (9000.0, 9000.0) }));
            var changed = new List<string>();
            foreach (var name in new[] { "blocks.dxf", "brief-plan.dxf", "draft-plan.dxf", "minsert-ocs.dxf", "room-tags.dxf", "simple-plan.dxf", "walls.dxf" })
            {
                var d = DxfReader.ReadFile(Path.Combine(fixtures, name));
                d = d with { Entities = d.Entities.Where(e => e.Provenance.EntityType is not ("POINT" or "SOLID" or "TRACE")).ToArray() };
                var with = d with { Entities = d.Entities.Concat(added.Entities).ToArray() };
                var draftOptions = new CadToBimIrOptions(project) { WallsFromUnmatchedBlocks = true, MillimetresPerUnit = d.MetresPerUnit is null ? 1 : null };
                string Draft(DxfDrawing x) { try { return JsonSerializer.Serialize(CadToBimIr.FromDxf(x, draftOptions)); } catch (CadDraftException error) { return "E-" + error.Code; } }
                string Brief(DxfDrawing x) => JsonSerializer.Serialize(BriefExtract.FromDxf(x, new BriefExtractOptions { IncludeBlockRegions = true, RegionLayers = new[] { "ROOMS", "0" } }));
                string Pairs(DxfDrawing x) { try { return DxfJson.Serialize(WallPairDetector.Detect(x, new WallPairOptions(50, 500, 100))); } catch (DxfFormatException error) { return "E-" + error.Code; } }
                if (Draft(with) != Draft(d)) changed.Add(name + " cad-draft");
                if (Brief(with) != Brief(d)) changed.Add(name + " cad-brief");
                if (Pairs(with) != Pairs(d)) changed.Add(name + " wall-pairs");
            }
            C(changed.Count == 0, "visible points, solids and traces added to every fixture leave cad-draft, cad-brief and wall-pair bytes unchanged", string.Join(",", changed));
        }
        catch (Exception error) { C(false, "draft unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- simple-plan.dxf: its POINT is now read ----------
        try
        {
            var d = DxfReader.ReadFile(Path.Combine(fixtures, "simple-plan.dxf"));
            var points = Points(d.Entities);
            C(d.Unsupported.Count == 0 && points.Count == 1 && points[0] is { Handle: "10B", Layer: "ANNO", Line: 351, Type: "POINT" } && Near(points[0].Location, (1, 2)),
                "the simple-plan POINT 10B (ANNO, line 351) is read as a point at (1, 2) instead of being listed unsupported", State(d) + " " + string.Join(";", points));
        }
        catch (Exception error) { C(false, "fixture unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }
    }
}
