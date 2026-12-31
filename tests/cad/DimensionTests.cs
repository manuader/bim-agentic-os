using Bim.Cad;
using System.Globalization;
using System.Text.Json;

// P6-116 DIMENSION oracle. The reader keeps a DIMENSION as one typed annotation with its provenance, in ENTITIES and
// BLOCKS: block name 2, style 3, dimension type 70 (kind from its low three bits: 0 linear, 1 aligned, 2 angular, 3
// diameter, 4 radius, 5 angular3p, 6 ordinate; flags 32/64/128 kept in the raw value), the WCS definition points
// 10/20/30, 13/23/33, 14/24/34 and 15/25/35, the OCS text midpoint 11/21/31 and arc point 16/26/36, measurement 42, text
// override 1, rotation 50 and extrusion 210/220/230. WCS points stay where they are under every extrusion; OCS points
// go through it (x mirrored under an exact -Z one, the arbitrary axes under a near +-Z one); a tilted or zero extrusion
// is typed unsupported. Placed copies go through every INSERT and MINSERT cell; the anonymous *D block a DIMENSION
// names is never exploded into plan entities. These tests read dimensions through the model JSON (kind "dimension"),
// so they compile against the model before P6-116. Also: groups that are not finite numbers skip the dimension with
// dimension-non-finite; the output is deterministic; wall detection, cad-draft and cad-brief of every fixture are
// unchanged by added dimensions. P6-117 adds the clone point 12/22/32 (OCS), leader length 40, line spacing factor 41,
// horizontal direction 51 (a direction like 50), text rotation 53 (relative to 50), attachment point 71 and line spacing
// style 72 (kept as read), each emitted only when present. Unit-tested evidence only.
internal static class DimensionTests
{
    private static string F(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    private static string I(int value) => value.ToString(CultureInfo.InvariantCulture);
    private static string G(string spec) => string.Concat(spec.Split('|').Select(item => { var space = item.IndexOf(' ', StringComparison.Ordinal); return item[..space] + "\n" + item[(space + 1)..] + "\n"; }));
    private static string Doc(string entities, string blocks = "") =>
        G("0 SECTION|2 HEADER|9 $INSUNITS|70 4|0 ENDSEC")
        + (blocks.Length > 0 ? G("0 SECTION|2 BLOCKS") + blocks + G("0 ENDSEC") : "")
        + G("0 SECTION|2 ENTITIES") + entities + G("0 ENDSEC|0 EOF");
    private static DxfDrawing Read(string entities, string blocks = "") => DxfReader.Parse(Doc(entities, blocks), "dim.dxf");
    private static string Line(string handle, string layer = "0") => G("0 LINE|5 " + handle + "|8 " + layer + "|10 0|20 0|11 10|21 0");
    private static string Codes(IEnumerable<DxfWarning> warnings) => string.Join(",", warnings.Select(w => w.Code));
    private static string Handles(IEnumerable<DxfEntity> entities) => string.Join(",", entities.Select(e => e.Provenance.Handle));
    private static string Unsupported(DxfDrawing d) => string.Join(",", d.Unsupported.Select(u => u.Handle + ":" + u.EntityType + ":" + (u.Reason ?? "null")));
    private static string State(DxfDrawing d) => "entities " + Handles(d.Entities) + " warnings " + string.Join(";", d.Warnings.Select(w => w.Code + "@" + I(w.Line) + " " + w.Message)) + " unsupported " + Unsupported(d);

    // A DIMENSION record with its subclass markers; groups is the "|"-separated rest.
    private static string Dim(string handle, string layer, string groups) =>
        G("0 DIMENSION|5 " + handle + "|330 1F|100 AcDbEntity|8 " + layer + "|100 AcDbDimension" + (groups.Length > 0 ? "|" + groups : ""));

    // A full linear dimension: block *D1, style STANDARD, type 32 (linear, block exclusive to it), its points and values.
    private const string Linear = "2 *D1|3 STANDARD|10 4000|20 1500|30 0|11 2000|21 1700|31 0|70 32|1 <> mm|100 AcDbAlignedDimension|13 0|23 0|33 0|14 4000|24 0|34 0|42 4000|50 0|100 AcDbRotatedDimension";

    private static string DBlock(string name, string handle) =>
        G("0 BLOCK|5 " + handle + "|8 0|2 " + name + "|70 1|10 0|20 0|30 0")
        + G("0 LINE|5 " + handle + "L1|8 0|10 0|20 1500|11 4000|21 1500")
        + G("0 LINE|5 " + handle + "L2|8 0|10 0|20 0|11 0|21 1600")
        + G("0 LINE|5 " + handle + "L3|8 0|10 4000|20 0|11 4000|21 1600")
        + G("0 MTEXT|5 " + handle + "T|8 0|10 2000|20 1700|40 100|1 4000")
        + G("0 ENDBLK|5 " + handle + "E|8 0");

    private sealed record Dm(string? Handle, string Layer, string Type, int Line, string Path, bool Paper, bool Invisible, string? Block, string? Style, int DimensionType, string Kind,
        double[] Definition, double[]? Text, double[]? P2, double[]? P3, double[]? P4, double[]? P5, double? Measurement, string? Override, double Rotation, double Elevation, double[] Extrusion,
        string Members)
    {
        public override string ToString() => (Handle ?? "-") + "@" + Path + " " + Layer + " " + Kind + "/" + I(DimensionType) + " block " + (Block ?? "null") + " d " + P(Definition) + " t " + P(Text)
            + " 13 " + P(P2) + " 14 " + P(P3) + " 15 " + P(P4) + " 16 " + P(P5) + " m " + (Measurement is { } m ? F(m) : "-") + " o " + (Override ?? "-") + " r " + F(Rotation) + " z " + F(Elevation) + " n " + P(Extrusion);
    }

    private static string P(double[]? p) => p is null ? "null" : "(" + string.Join(",", p.Select(F)) + ")";
    private static double[] Pt2(JsonElement e) => e.EnumerateArray().Select(v => v.ValueKind == JsonValueKind.Null ? double.NaN : v.GetDouble()).ToArray();
    private static double[]? OptPt(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind != JsonValueKind.Null ? Pt2(v) : null;

    private static string Json(IReadOnlyList<DxfEntity> entities) =>
        DxfJson.Serialize(new DxfDrawing("d.dxf", 4, DxfUnits.Millimetres, 0.001, Array.Empty<DxfLayer>(), Array.Empty<DxfBlock>(), entities, Array.Empty<DxfProvenance>(), Array.Empty<DxfWarning>()));

    private static string PathOf(JsonElement e) => string.Join(">", e.GetProperty("insert_path").EnumerateArray().Select(p => p.GetString()));

    private static List<Dm> Dims(IReadOnlyList<DxfEntity> entities)
    {
        using var document = JsonDocument.Parse(Json(entities));
        var list = new List<Dm>();
        foreach (var e in document.RootElement.GetProperty("entities").EnumerateArray())
        {
            if (e.GetProperty("kind").GetString() != "dimension") continue;
            list.Add(new Dm(e.GetProperty("handle").GetString(), e.GetProperty("layer").GetString() ?? "", e.GetProperty("type").GetString() ?? "", e.GetProperty("line").GetInt32(), PathOf(e),
                e.GetProperty("paper_space").GetBoolean(), e.GetProperty("invisible").GetBoolean(), e.GetProperty("block").GetString(), e.GetProperty("style").GetString(),
                e.GetProperty("dimension_type").GetInt32(), e.GetProperty("dimension_kind").GetString() ?? "", Pt2(e.GetProperty("defpoint")), OptPt(e, "text_midpoint"),
                OptPt(e, "defpoint2"), OptPt(e, "defpoint3"), OptPt(e, "defpoint4"), OptPt(e, "defpoint5"),
                e.TryGetProperty("measurement", out var m) ? m.GetDouble() : null, e.TryGetProperty("text_override", out var o) ? o.GetString() : null,
                e.GetProperty("rotation_deg").GetDouble(), e.GetProperty("elevation").GetDouble(), Pt2(e.GetProperty("extrusion")),
                string.Join(",", e.EnumerateObject().Select(p => p.Name))));
        }
        return list;
    }

    private static string Kinds(IReadOnlyList<DxfEntity> entities)
    {
        using var document = JsonDocument.Parse(Json(entities));
        return string.Join(",", document.RootElement.GetProperty("entities").EnumerateArray().Select(e => e.GetProperty("kind").GetString()));
    }

    private static bool Near(double[]? actual, (double X, double Y) expected, double eps = 1e-9) =>
        actual is { Length: 2 } && Math.Abs(actual[0] - expected.X) <= eps * Math.Max(1, Math.Abs(expected.X)) && Math.Abs(actual[1] - expected.Y) <= eps * Math.Max(1, Math.Abs(expected.Y));

    private static bool NearAngle(double actual, double expected, double eps = 1e-9)
    {
        var d = Math.Abs(actual - expected) % 360;
        return Math.Min(d, 360 - d) <= eps;
    }

    // An independent block-to-world map: insertion + R(rotation) ((column spacing, row spacing) + S (p - base)).
    private static (double X, double Y) Place((double X, double Y) p, (double X, double Y) insertion, double sx, double sy, double degrees, (double X, double Y) basePoint = default, (double X, double Y) cell = default)
    {
        var a = degrees * Math.PI / 180;
        var lx = cell.X + sx * (p.X - basePoint.X);
        var ly = cell.Y + sy * (p.Y - basePoint.Y);
        return (insertion.X + Math.Cos(a) * lx - Math.Sin(a) * ly, insertion.Y + Math.Sin(a) * lx + Math.Cos(a) * ly);
    }

    // The angle, in [0, 360), of the direction at angle degrees through a map (its image of p + direction minus that of p).
    private static double MapAngle(Func<(double X, double Y), (double X, double Y)> map, double degrees)
    {
        var a = degrees * Math.PI / 180;
        var o = map((0, 0));
        var t = map((Math.Cos(a), Math.Sin(a)));
        var angle = Math.Atan2(t.Y - o.Y, t.X - o.X) * 180 / Math.PI;
        return angle < 0 ? angle + 360 : angle;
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
        void C(bool condition, string name, string detail = "") => check(condition, "dimension " + name, detail);
        var project = Guid.Parse("0b7e4c1d-3f62-4a9e-8d15-6c2a9f4e7b30");

        // ---------- ENTITIES: every group, provenance, the *D block is not exploded ----------
        try
        {
            var d = Read(Dim("D1", "DIMS", Linear + "|67 1|60 1") + Line("L1"), DBlock("*D1", "B1"));
            var dims = Dims(d.Entities);
            var m = dims.Count == 1 ? dims[0] : null;
            C(Handles(d.Entities) == "D1,L1" && Kinds(d.Entities) == "dimension,line" && d.Warnings.Count == 0 && d.Unsupported.Count == 0
                && m is { Handle: "D1", Layer: "DIMS", Type: "DIMENSION", Line: 99, Path: "", Paper: true, Invisible: true, Block: "*D1", Style: "STANDARD", DimensionType: 32, Kind: "linear",
                    Measurement: 4000, Override: "<> mm", Rotation: 0, Elevation: 0 }
                && Near(m.Definition, (4000, 1500)) && Near(m.Text, (2000, 1700)) && Near(m.P2, (0, 0)) && Near(m.P3, (4000, 0)) && m.P4 is null && m.P5 is null
                && m.Extrusion.SequenceEqual(new[] { 0.0, 0.0, 1.0 }),
                "a DIMENSION is read as one typed dimension with its handle, layer, line, flags, block name, style, type, points, measurement, text override, rotation and extrusion; the next entity is read",
                State(d) + " " + string.Join(";", dims));
            C(m is not null && m.Members == "type,handle,layer,line,paper_space,invisible,insert_path,kind,block,style,dimension_type,dimension_kind,defpoint,text_midpoint,defpoint2,defpoint3,measurement,text_override,rotation_deg,elevation,extrusion",
                "dimension JSON members in fixed order, optional ones only when present", m?.Members ?? "null");
            var prov = d.Entities.Count > 0 ? d.Entities[0].Provenance : null;
            C(prov is { SourceFile: "dim.dxf", Handle: "D1", Layer: "DIMS", EntityType: "DIMENSION", Line: 99, Reason: null, InsertPath.Count: 0 }, "provenance of the DIMENSION record", prov?.ToString() ?? "null");
            var block = d.Blocks.SingleOrDefault(b => b.Name == "*D1");
            var exploded = d.Explode();
            C(block is { Entities.Count: 4 } && Handles(exploded.Entities) == "D1,L1" && exploded.Warnings.Count == 0 && Kinds(exploded.Entities) == "dimension,line",
                "the anonymous *D1 block is read as a block, but exploding gives the dimension and the line only: none of the *D1 lines or text become plan entities",
                Handles(exploded.Entities) + " block " + (block is null ? "missing" : I(block.Entities.Count)) + " warnings " + Codes(exploded.Warnings));

            var defaults = Read(G("0 DIMENSION|8 0|10 1|20 2"));
            var q = Dims(defaults.Entities);
            C(defaults.Warnings.Count == 0 && q.Count == 1 && q[0] is { Handle: null, Block: null, Style: null, DimensionType: 0, Kind: "linear", Text: null, P2: null, P3: null, P4: null, P5: null, Measurement: null, Override: null, Rotation: 0, Elevation: 0 }
                && Near(q[0].Definition, (1, 2)) && q[0].Extrusion.SequenceEqual(new[] { 0.0, 0.0, 1.0 })
                && q[0].Members == "type,handle,layer,line,paper_space,invisible,insert_path,kind,block,style,dimension_type,dimension_kind,defpoint,text_midpoint,rotation_deg,elevation,extrusion",
                "a DIMENSION with only its definition point reads null block, style and text midpoint, type 0 linear, rotation 0, extrusion (0, 0, 1) and no optional members", State(defaults) + " " + string.Join(";", q) + " " + (q.Count > 0 ? q[0].Members : ""));

            var radial = Read(Dim("R1", "0", "2 *D2|10 100|20 200|11 150|21 260|70 4|15 130|25 240|35 0|40 0") + Dim("A1", "0", "2 *D3|10 0|20 500|11 50|21 550|70 5|13 0|23 0|14 100|24 0|15 0|25 100|16 70|26 70|36 0"));
            var r = Dims(radial.Entities);
            C(radial.Warnings.Count == 0 && r.Count == 2 && r[0] is { Kind: "radius", P2: null, P3: null, P5: null } && Near(r[0].P4, (130, 240))
                && r[1] is { Kind: "angular3p" } && Near(r[1].P2, (0, 0)) && Near(r[1].P3, (100, 0)) && Near(r[1].P4, (0, 100)) && Near(r[1].P5, (70, 70)),
                "a radius dimension keeps its point 15/25 and a three-point angular one its points 13, 14, 15 and 16", State(radial) + " " + string.Join(";", r));
        }
        catch (Exception error) { C(false, "entities unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- dimension kinds and flags ----------
        try
        {
            var types = new[] { 0, 1, 2, 3, 4, 5, 6, 32 + 1, 64 + 6, 128 + 2, 160 + 3, 7 };
            var d = Read(string.Concat(types.Select((t, k) => Dim("K" + I(k), "0", "10 0|20 0|70 " + I(t)))));
            var kinds = string.Join(",", Dims(d.Entities).Select(x => I(x.DimensionType) + ":" + x.Kind));
            C(d.Warnings.Count == 0 && kinds == "0:linear,1:aligned,2:angular,3:diameter,4:radius,5:angular3p,6:ordinate,33:aligned,70:ordinate,130:angular,163:diameter,7:unknown",
                "the kind is the low three bits of group 70 (0..6; 7 unknown) and the raw type keeps the 32/64/128 flags", kinds + " " + State(d));
        }
        catch (Exception error) { C(false, "kinds unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- in BLOCKS ----------
        try
        {
            var d = Read(Line("L"), G("0 BLOCK|5 B0|8 0|2 PB|70 0|10 0|20 0|30 0") + Dim("BD", "0", "2 *D9|10 1|20 2|11 3|21 4|70 1|13 0|23 0|14 5|24 0") + Line("BL") + G("0 ENDBLK|5 B1|8 0"));
            var inBlock = d.Blocks.Count == 1 ? d.Blocks[0].Entities : Array.Empty<DxfEntity>();
            var b = Dims(inBlock);
            C(Kinds(inBlock) == "dimension,line" && Handles(inBlock) == "BD,BL" && d.Unsupported.Count == 0 && d.Warnings.Count == 0 && b.Count == 1 && b[0] is { Kind: "aligned", Block: "*D9" } && Near(b[0].Text, (3, 4)),
                "a DIMENSION in a BLOCK is read with the block, and the block's next entity is read", State(d) + " " + Kinds(inBlock));
        }
        catch (Exception error) { C(false, "blocks unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- OCS: exact -Z, near +Z, tilted and zero extrusions ----------
        try
        {
            const string points = "10 4000|20 1500|30 7|11 2000|21 1700|31 7|13 100|23 200|33 7|14 300|24 400|34 7|15 500|25 600|35 7|16 700|26 800|36 7|50 30";
            var mirrored = Read(Dim("Z1", "0", points + "|210 0|220 0|230 -1"));
            var z = Dims(mirrored.Entities);
            C(mirrored.Warnings.Count == 0 && z.Count == 1 && Near(z[0].Definition, (4000, 1500)) && Near(z[0].P2, (100, 200)) && Near(z[0].P3, (300, 400)) && Near(z[0].P4, (500, 600))
                && Near(z[0].Text, (-2000, 1700)) && Near(z[0].P5, (-700, 800)) && NearAngle(z[0].Rotation, 150) && z[0].Elevation == 7 && z[0].Extrusion.SequenceEqual(new[] { 0.0, 0.0, -1.0 }),
                "under an exact -Z extrusion the WCS points 10, 13, 14 and 15 stay, the OCS text midpoint 11 and arc point 16 are mirrored in x, and the rotation 30 becomes 150", State(mirrored) + " " + string.Join(";", z));
            var near = Read(Dim("Z2", "0", points + "|210 1e-7|220 2e-7|230 1"));
            var n = Dims(near.Entities);
            var text = Ocs(1e-7, 2e-7, 1, 2000, 1700, 7);
            var arc = Ocs(1e-7, 2e-7, 1, 700, 800, 7);
            C(near.Warnings.Count == 0 && n.Count == 1 && Near(n[0].Definition, (4000, 1500), 0) && Near(n[0].P2, (100, 200), 0) && Near(n[0].P3, (300, 400), 0) && Near(n[0].P4, (500, 600), 0)
                && Near(n[0].Text, (text.X, text.Y), 1e-12) && Near(n[0].P5, (arc.X, arc.Y), 1e-12) && NearAngle(n[0].Rotation, 30),
                "under a near +Z extrusion the WCS points stay exactly and the OCS points 11 and 16 (with their z) go through the arbitrary-axis OCS", State(near) + " " + string.Join(";", n));
            var tilted = Read(Dim("Z3", "0", points + "|210 0.6|220 0|230 0.8") + Dim("Z4", "0", points + "|210 0|220 0|230 0") + Line("L"));
            C(Handles(tilted.Entities) == "L" && Unsupported(tilted) == "Z3:DIMENSION:ocs-non-planar,Z4:DIMENSION:ocs-invalid" && Codes(tilted.Warnings) == "ocs-non-planar,ocs-invalid",
                "a tilted or zero DIMENSION extrusion is typed unsupported once each", State(tilted));
        }
        catch (Exception error) { C(false, "ocs unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- placed through INSERT and MINSERT: non-uniform, mirrored, arrays, -Z inserts ----------
        try
        {
            var block = G("0 BLOCK|5 B0|8 0|2 PD|70 0|10 5|20 5|30 0")
                + Dim("BD", "0", "2 *D7|3 ISO|10 110|20 60|11 60|21 70|70 0|1 X|13 10|23 10|14 110|24 10|15 30|25 40|16 50|26 20|42 100|50 25")
                + Dim("BK", "KEEP", "2 *D8|10 0|20 0|11 1|21 1|70 1")
                + G("0 ENDBLK|5 B1|8 0");
            var drawing = Read(G("0 INSERT|5 I1|8 A|2 PD|10 1000|20 2000|41 2|42 -0.5|50 30") + G("0 INSERT|5 I2|8 A|2 PD|10 0|20 5000|41 -1.5|42 1.5")
                + G("0 INSERT|5 I3|8 A|2 PD|10 0|20 9000|41 1|42 3|50 90|70 2|71 3|44 400|45 -700") + G("0 INSERT|5 I4|8 A|2 PD|10 300|20 400|41 2|42 1|50 20|210 0|220 0|230 -1"),
                block + DBlock("*D7", "X7") + DBlock("*D8", "X8"));
            var x = drawing.Explode();
            var dims = Dims(x.Entities);
            var paths = string.Join(" ", x.Entities.Select(e => string.Join(">", e.Provenance.InsertPath) + ":" + e.Provenance.Handle + ":" + e.Provenance.Layer));
            var cells = string.Join(" ", new[] { "[0,0]", "[0,1]", "[1,0]", "[1,1]", "[2,0]", "[2,1]" }.Select(c => "I3" + c + ":BD:A I3" + c + ":BK:KEEP"));
            C(x.Warnings.Count == 0 && paths == "I1:BD:A I1:BK:KEEP I2:BD:A I2:BK:KEEP " + cells + " I4:BD:A I4:BK:KEEP" && dims.All(e => e.Elevation == 0 && e.Type == "DIMENSION"),
                "every block DIMENSION is placed once per INSERT and MINSERT cell, layer 0 taking the insert's layer, with its insert path; none of its *D block's lines or text is exploded", paths + " warnings " + Codes(x.Warnings));
            var misses = new List<string>();
            void Expect(string path, Func<(double X, double Y), (double X, double Y)> map)
            {
                var m = dims.SingleOrDefault(e => e.Path == path && e.Handle == "BD");
                if (m is null || !Near(m.Definition, map((110, 60))) || !Near(m.Text, map((60, 70))) || !Near(m.P2, map((10, 10))) || !Near(m.P3, map((110, 10)))
                    || !Near(m.P4, map((30, 40))) || !Near(m.P5, map((50, 20))) || !NearAngle(m.Rotation, MapAngle(map, 25))
                    || m is not { Block: "*D7", Style: "ISO", DimensionType: 0, Measurement: 100, Override: "X" } || !m.Extrusion.SequenceEqual(new[] { 0.0, 0.0, 1.0 }))
                    misses.Add(path + " " + m + " expected rotation " + F(MapAngle(map, 25)));
            }
            Expect("I1", c => Place(c, (1000, 2000), 2, -0.5, 30, (5, 5)));
            Expect("I2", c => Place(c, (0, 5000), -1.5, 1.5, 0, (5, 5)));
            for (var row = 0; row < 3; row++)
                for (var column = 0; column < 2; column++)
                {
                    var (rr, cc) = (row, column);
                    Expect("I3[" + I(rr) + "," + I(cc) + "]", c => Place(c, (0, 9000), 1, 3, 90, (5, 5), (cc * 400.0, rr * -700.0)));
                }
            Expect("I4", c => { var o = Place(c, (300, 400), 2, 1, 20, (5, 5)); return (-o.X, o.Y); });
            C(misses.Count == 0, "placed dimension points and rotation match an independent insertion + R (cell + S (p - base)) map, mirrored in x for the -Z insert; block name, style, type, measurement, override and extrusion are kept", string.Join("; ", misses));
            var huge = Read(G("0 INSERT|5 X1|8 0|2 BIG|10 0|20 0|41 1e200|42 1e200") + Line("L"),
                G("0 BLOCK|5 B0|8 0|2 BIG|70 0|10 0|20 0|30 0") + Dim("XD", "0", "10 1e200|20 0|11 0|21 0") + G("0 ENDBLK|5 B1|8 0"));
            var hx = huge.Explode();
            C(Handles(hx.Entities) == "L" && Codes(hx.Warnings) == "dimension-non-finite",
                "a placed DIMENSION whose points overflow is dropped with the explode warning dimension-non-finite", Handles(hx.Entities) + " " + Codes(hx.Warnings));
        }
        catch (Exception error) { C(false, "explode unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- malformed group values: the dimension alone is skipped, the file is read ----------
        try
        {
            var misses = new List<string>();
            var cases = new[]
            {
                "10 abc|20 0", "10 0|20 1e999", "10 0|20 0|30 nan", "10 0|20 0|11 x|21 0", "10 0|20 0|11 0|21 0|31 q", "10 0|20 0|13 q|23 0", "10 0|20 0|13 0|23 0|33 q",
                "10 0|20 0|14 0|24 inf", "10 0|20 0|14 0|24 0|34 q", "10 0|20 0|15 q|25 0", "10 0|20 0|16 0|26 q", "10 0|20 0|36 q", "10 0|20 0|42 x", "10 0|20 0|50 -",
                "10 0|20 0|70 1.5", "10 0|20 0|70 x", "10 0|20 0|210 q", "10 0|20 0|230 inf", "67 x|10 0|20 0", "60 1.5|10 0|20 0",
            };
            foreach (var groups in cases)
            {
                string got;
                try
                {
                    var d = DxfReader.Parse(Doc(Dim("Q", "0", groups) + Line("L")), "bad.dxf");
                    got = Handles(d.Entities) + " " + Codes(d.Warnings) + " " + Unsupported(d);
                }
                catch (DxfFormatException error) { got = "E-" + error.Code; }
                if (got != "L dimension-non-finite ") misses.Add(groups + " gave " + got);
            }
            C(misses.Count == 0, "a group that is not a finite number or integer skips that DIMENSION with dimension-non-finite (the file is not refused, the next entity is read)", string.Join("; ", misses));
            var overflow = Read(Dim("Q", "0", "10 0|20 0|11 1.7976931348623157e308|21 0|31 1.7976931348623157e308|210 5e-7|220 0|230 1") + Line("L"));
            C(Handles(overflow.Entities) == "L" && Codes(overflow.Warnings) == "dimension-non-finite", "an OCS point that overflows through a near +Z extrusion skips the DIMENSION with dimension-non-finite", State(overflow));
            var inBlock = DxfReader.Parse(Doc(Line("L"), G("0 BLOCK|5 B0|8 0|2 Q|70 0|10 0|20 0") + Dim("Q1", "0", "10 x|20 0") + Line("QL") + G("0 ENDBLK|5 B1|8 0")), "bad.dxf");
            C(inBlock.Blocks.Count == 1 && Handles(inBlock.Blocks[0].Entities) == "QL" && Codes(inBlock.Warnings) == "dimension-non-finite", "in a BLOCK the malformed DIMENSION alone is skipped", State(inBlock));
            var missing = Read(Dim("Q", "0", "2 *D1|11 1|21 1") + Dim("Q2", "0", "10 1") + Line("L"));
            C(Handles(missing.Entities) == "L" && Codes(missing.Warnings) == "entity-invalid,entity-invalid" && missing.Unsupported.Count == 0, "a DIMENSION without 10/20 is skipped with entity-invalid", State(missing));
            string refused;
            try { DxfReader.Parse(Doc(Dim("D", "0", "10 0|20 0") + G("0 LINE|5 L|8 0|10 x|20 0|11 1|21 0")), "bad.dxf"); refused = "read"; }
            catch (DxfFormatException error) { refused = error.Code; }
            C(refused == "bad-number", "a LINE with a bad number after a DIMENSION still refuses the file with bad-number", refused);
        }
        catch (Exception error) { C(false, "malformed unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- determinism ----------
        try
        {
            var text = Doc(Dim("D1", "A", "2 *D1|3 ST|10 0.1|20 0.2|30 0|11 0.3|21 0.4|31 0|70 33|1 a\u00f1o|13 0.5|23 0.6|14 0.7|24 0.8|42 1.25|50 12.5"), DBlock("*D1", "X1"));
            var lf = DxfJson.Serialize(DxfReader.Parse(text, "det.dxf"));
            var crlf = DxfJson.Serialize(DxfReader.Parse(text.Replace("\n", "\r\n", StringComparison.Ordinal), "det.dxf"));
            var previous = CultureInfo.CurrentCulture;
            string de;
            try { CultureInfo.CurrentCulture = new CultureInfo("de-DE"); de = DxfJson.Serialize(DxfReader.Parse(text, "det.dxf")); }
            finally { CultureInfo.CurrentCulture = previous; }
            C(lf == crlf && lf == de && lf == DxfJson.Serialize(DxfReader.Parse(text, "det.dxf"))
                && lf.Contains("\"kind\":\"dimension\",\"block\":\"*D1\",\"style\":\"ST\",\"dimension_type\":33,\"dimension_kind\":\"aligned\",\"defpoint\":[0.1,0.2],\"text_midpoint\":[0.3,0.4],\"defpoint2\":[0.5,0.6],\"defpoint3\":[0.7,0.8],\"measurement\":1.25,\"text_override\":\"a\\u00F1o\",\"rotation_deg\":12.5,\"elevation\":0,\"extrusion\":[0,0,1]", StringComparison.Ordinal),
                "model JSON of a dimension is the same for LF, CRLF, de-DE and repeated reads, with fixed member order", lf);
            var d = DxfReader.Parse(text, "det.dxf");
            C(DxfJson.Serialize(d with { Entities = d.Explode().Entities }) == DxfJson.Serialize(d with { Entities = d.Explode().Entities }), "exploded output is deterministic", "");
        }
        catch (Exception error) { C(false, "determinism unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- wall detection, cad-draft and cad-brief: dimensions are never walls, regions or labels ----------
        try
        {
            var walls = G("0 LINE|5 W1|8 WALLS|10 0|20 0|11 5000|21 0|0 LINE|5 W2|8 WALLS|10 0|20 200|11 5000|21 200");
            var dims = Dim("F1", "WALLS", "2 *D1|10 5000|20 1000|11 2500|21 1100|70 0|13 0|23 1000|14 5000|24 1000|42 5000")
                + Dim("F2", "WALLS", "2 *D2|10 5000|20 1200|11 2500|21 1300|70 1|13 0|23 1200|14 5000|24 1200|1 Kitchen 12 m2")
                + Dim("F3", "ROOMS", "2 *D3|10 0|20 0|11 100|21 100|70 3|15 3000|25 3000|1 Bedroom 14 m2");
            var withBlocks = DBlock("*D1", "Y1") + DBlock("*D2", "Y2") + DBlock("*D3", "Y3");
            var options = new CadToBimIrOptions(project);
            var plain = CadToBimIr.FromDxf(Read(walls, withBlocks), options);
            var drawn = CadToBimIr.FromDxf(Read(walls + dims, withBlocks), options);
            C(Kinds(Read(dims).Entities) == "dimension,dimension,dimension" && JsonSerializer.Serialize(drawn) == JsonSerializer.Serialize(plain) && plain.Walls.Count == 1,
                "cad-draft keeps dimensions on the wall layer (and their *D blocks) out of the walls and reports", JsonSerializer.Serialize(drawn.Uncertainties));
            var pairs = WallPairDetector.Detect(Read(dims, withBlocks), new WallPairOptions(100, 300, 1000));
            C(pairs.Count == 0, "wall-pair detection finds no pair in two parallel dimensions 200 apart or in their *D blocks", I(pairs.Count));
            var brief = BriefExtract.FromDxf(Read(dims, withBlocks));
            var briefPlain = BriefExtract.FromDxf(Read("", withBlocks));
            C(JsonSerializer.Serialize(brief) == JsonSerializer.Serialize(briefPlain) && brief.Rooms.Count == 0, "cad-brief reads no room, label or uncertainty from dimensions or their text overrides", JsonSerializer.Serialize(brief));

            var added = Read(dims.Replace("WALLS", "0", StringComparison.Ordinal) + Dim("G1", "ROOMS", "10 100|20 100|11 200|21 200|70 2|1 Living 30 m2")
                + Dim("G2", "WALLS", "2 *D4|10 0|20 0|11 50|21 50|12 10|22 20|32 0|70 3|15 300|25 300|40 80|41 1.2|51 15|53 30|71 5|72 2|1 Hall 9 m2"));
            var changed = new List<string>();
            foreach (var name in new[] { "blocks.dxf", "brief-plan.dxf", "draft-plan.dxf", "minsert-ocs.dxf", "room-tags.dxf", "simple-plan.dxf", "walls.dxf" })
            {
                var d = DxfReader.ReadFile(Path.Combine(fixtures, name));
                var with = d with { Entities = d.Entities.Concat(added.Entities).ToArray() };
                var draftOptions = new CadToBimIrOptions(project) { WallsFromUnmatchedBlocks = true, MillimetresPerUnit = d.MetresPerUnit is null ? 1 : null };
                string Draft(DxfDrawing x) { try { return JsonSerializer.Serialize(CadToBimIr.FromDxf(x, draftOptions)); } catch (CadDraftException error) { return "E-" + error.Code; } }
                string Brief(DxfDrawing x) => JsonSerializer.Serialize(BriefExtract.FromDxf(x, new BriefExtractOptions { IncludeBlockRegions = true, RegionLayers = new[] { "ROOMS", "0" } }));
                string Pairs(DxfDrawing x) { try { return DxfJson.Serialize(WallPairDetector.Detect(x, new WallPairOptions(50, 500, 100))); } catch (DxfFormatException error) { return "E-" + error.Code; } }
                if (Draft(with) != Draft(d)) changed.Add(name + " cad-draft");
                if (Brief(with) != Brief(d)) changed.Add(name + " cad-brief");
                if (Pairs(with) != Pairs(d)) changed.Add(name + " wall-pairs");
                // No checked-in fixture has a DIMENSION, so none of their model JSON changes with P6-116.
                if (d.Unsupported.Any(u => u.EntityType == "DIMENSION") || d.Entities.Any(e => e.Provenance.EntityType == "DIMENSION")) changed.Add(name + " has a DIMENSION");
            }
            C(changed.Count == 0, "dimensions added to every fixture leave cad-draft, cad-brief and wall-pair bytes unchanged; no fixture has a DIMENSION", string.Join(",", changed));
            C(Objs(added.Entities).Count(e => e.TryGetProperty("clone_point", out _) && e.TryGetProperty("attachment_point", out _)) == 1,
                "P6-117: the dimension added to every fixture carries the groups 12, 40, 41, 51, 53, 71 and 72", Json(added.Entities));
        }
        catch (Exception error) { C(false, "draft unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        RunP6117(C);
        RunP6119(C);
    }

    // ---------- P6-117: groups 12, 40, 41, 51, 53, 71, 72 ----------
    private static readonly string[] NewMembers = { "clone_point", "horizontal_direction_deg", "text_rotation_deg", "leader_length", "line_spacing_factor", "attachment_point", "line_spacing_style" };

    private static List<JsonElement> Objs(IReadOnlyList<DxfEntity> entities)
    {
        using var document = JsonDocument.Parse(Json(entities));
        return document.RootElement.GetProperty("entities").EnumerateArray().Where(e => e.GetProperty("kind").GetString() == "dimension").Select(e => e.Clone()).ToList();
    }

    private static string Members(JsonElement e) => string.Join(",", e.EnumerateObject().Select(p => p.Name));

    // The P6-117 members present, "name:raw JSON", in output order.
    private static string Extra(JsonElement e) => string.Join(" ", e.EnumerateObject().Where(p => NewMembers.Contains(p.Name)).Select(p => p.Name + ":" + p.Value.GetRawText()));

    private static double Num(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : double.NaN;

    private static double Norm(double degrees) { var v = degrees % 360; if (v < 0) v += 360; return v >= 360 ? 0 : v; }

    private static void RunP6117(Action<bool, string, string> C)
    {
        // Every group read, in ENTITIES, with the members in fixed order.
        try
        {
            var d = Read(Dim("N1", "0", "2 *D1|10 4000|20 1500|30 0|11 2000|21 1700|31 0|12 100|22 200|32 0|70 4|15 3000|25 1000|35 0|40 25|41 1.5|42 400|50 10|51 -30|53 15|71 5|72 2") + Line("L"));
            var o = Objs(d.Entities);
            var e = o.Count == 1 ? o[0] : default;
            C(o.Count == 1 && d.Warnings.Count == 0 && Handles(d.Entities) == "N1,L"
                && Extra(e) == "clone_point:[100,200] horizontal_direction_deg:330 text_rotation_deg:15 leader_length:25 line_spacing_factor:1.5 attachment_point:5 line_spacing_style:2"
                && Members(e) == "type,handle,layer,line,paper_space,invisible,insert_path,kind,block,style,dimension_type,dimension_kind,defpoint,text_midpoint,defpoint4,clone_point,measurement,rotation_deg,horizontal_direction_deg,text_rotation_deg,leader_length,line_spacing_factor,attachment_point,line_spacing_style,elevation,extrusion",
                "P6-117 reads the clone insertion point 12, leader length 40, line spacing factor 41, horizontal direction 51 (normalised to [0, 360)), text rotation 53, attachment point 71 and line spacing style 72 in fixed member order",
                State(d) + " " + (o.Count == 1 ? Members(e) + " | " + Extra(e) : "count " + I(o.Count)));

            // Each group alone adds only its own member.
            var singles = new (string Groups, string Expected)[]
            {
                ("12 -5|22 7", "clone_point:[-5,7]"), ("40 12.5", "leader_length:12.5"), ("41 0.75", "line_spacing_factor:0.75"), ("51 400", "horizontal_direction_deg:40"),
                ("53 -90", "text_rotation_deg:270"), ("71 9", "attachment_point:9"), ("72 1", "line_spacing_style:1"),
            };
            var misses = new List<string>();
            foreach (var (groups, expected) in singles)
            {
                var s = Read(Dim("S", "0", "10 1|20 2|" + groups));
                var so = Objs(s.Entities);
                var got = so.Count == 1 ? Extra(so[0]) : "count " + I(so.Count);
                if (got != expected || s.Warnings.Count != 0) misses.Add(groups + " gave " + got + " " + State(s));
            }
            C(misses.Count == 0, "P6-117: each new group alone emits only its own member", string.Join("; ", misses));

            // A 12 without 22 is absent (like the other optional points); 32 alone emits nothing.
            var half = Read(Dim("H", "0", "10 1|20 2|12 5|32 9"));
            var ho = Objs(half.Entities);
            C(half.Warnings.Count == 0 && ho.Count == 1 && Extra(ho[0]) == "", "P6-117: a clone point without both 12 and 22 is absent", State(half) + " " + (ho.Count == 1 ? Extra(ho[0]) : ""));

            // 71 outside 1..9 and 72 outside 1..2 are kept as read (no warning).
            var range = Read(Dim("R", "0", "10 1|20 2|71 0|72 3") + Dim("R2", "0", "10 1|20 2|71 12|72 -1"));
            var ro = Objs(range.Entities);
            C(range.Warnings.Count == 0 && ro.Count == 2 && Extra(ro[0]) == "attachment_point:0 line_spacing_style:3" && Extra(ro[1]) == "attachment_point:12 line_spacing_style:-1",
                "P6-117: an attachment point outside 1..9 or a line spacing style outside 1..2 is kept as read", State(range) + " " + string.Join(";", ro.Select(Extra)));
        }
        catch (Exception error) { C(false, "p6-117 groups unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // Absent groups: the P6-116 bytes are unchanged.
        try
        {
            var json = Json(Read(G("0 DIMENSION|8 0|10 1|20 2")).Entities);
            const string expected = "{\"type\":\"DIMENSION\",\"handle\":null,\"layer\":\"0\",\"line\":15,\"paper_space\":false,\"invisible\":false,\"insert_path\":[],\"kind\":\"dimension\",\"block\":null,\"style\":null,\"dimension_type\":0,\"dimension_kind\":\"linear\",\"defpoint\":[1,2],\"text_midpoint\":null,\"rotation_deg\":0,\"elevation\":0,\"extrusion\":[0,0,1]}";
            var full = Json(Read(Dim("D1", "DIMS", Linear)).Entities);
            const string fullExpected = "\"kind\":\"dimension\",\"block\":\"*D1\",\"style\":\"STANDARD\",\"dimension_type\":32,\"dimension_kind\":\"linear\",\"defpoint\":[4000,1500],\"text_midpoint\":[2000,1700],\"defpoint2\":[0,0],\"defpoint3\":[4000,0],\"measurement\":4000,\"text_override\":\"\\u003C\\u003E mm\",\"rotation_deg\":0,\"elevation\":0,\"extrusion\":[0,0,1]}";
            C(json.Contains(expected, StringComparison.Ordinal) && full.Contains(fullExpected, StringComparison.Ordinal),
                "P6-117: a DIMENSION without the groups 12, 40, 41, 51, 53, 71 and 72 serialises to the P6-116 bytes", json + " | " + full);
        }
        catch (Exception error) { C(false, "p6-117 absent unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // OCS: 12 is an OCS point (with its z 32); 51 is a direction like 50 (180 - r under exact -Z), 53 is relative to 50 (-r under exact -Z).
        try
        {
            const string groups = "10 4000|20 1500|30 7|11 2000|21 1700|31 7|12 300|22 900|32 7|50 30|51 40|53 20|40 5|41 2|71 7|72 1";
            var mirrored = Read(Dim("Z1", "0", groups + "|210 0|220 0|230 -1"));
            var z = Objs(mirrored.Entities);
            C(mirrored.Warnings.Count == 0 && z.Count == 1 && Extra(z[0]) == "clone_point:[-300,900] horizontal_direction_deg:140 text_rotation_deg:340 leader_length:5 line_spacing_factor:2 attachment_point:7 line_spacing_style:1"
                && NearAngle(Num(z[0], "rotation_deg"), 150),
                "P6-117: under an exact -Z extrusion the clone point 12 is mirrored in x, the horizontal direction 40 becomes 140 and the text rotation 20 becomes 340", State(mirrored) + " " + (z.Count == 1 ? Extra(z[0]) : ""));
            var near = Read(Dim("Z2", "0", groups + "|210 1e-7|220 2e-7|230 1"));
            var n = Objs(near.Entities);
            var clone = Ocs(1e-7, 2e-7, 1, 300, 900, 7);
            C(near.Warnings.Count == 0 && n.Count == 1 && Near(OptPt(n[0], "clone_point"), (clone.X, clone.Y), 1e-12) && NearAngle(Num(n[0], "horizontal_direction_deg"), 40) && NearAngle(Num(n[0], "text_rotation_deg"), 20),
                "P6-117: under a near +Z extrusion the clone point 12 (with its z 32) goes through the arbitrary-axis OCS; 51 and 53 are kept like 50", State(near) + " " + (n.Count == 1 ? Extra(n[0]) : ""));
            var overflow = Read(Dim("Q", "0", "10 0|20 0|12 1.7976931348623157e308|22 0|32 1.7976931348623157e308|210 5e-7|220 0|230 1") + Line("L"));
            C(Handles(overflow.Entities) == "L" && Codes(overflow.Warnings) == "dimension-non-finite", "P6-117: a clone point that overflows through a near +Z extrusion skips the DIMENSION with dimension-non-finite", State(overflow));
        }
        catch (Exception error) { C(false, "p6-117 ocs unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // Explode: 12 through the map, 51 like 50, 53 relative to the placed 50; 40, 41, 71, 72 kept as read.
        try
        {
            var block = G("0 BLOCK|5 B0|8 0|2 PD|70 0|10 5|20 5|30 0")
                + Dim("BD", "0", "2 *D7|10 110|20 60|11 60|21 70|12 40|22 50|70 0|50 25|51 35|53 10|40 7|41 0.8|71 2|72 1")
                + G("0 ENDBLK|5 B1|8 0");
            var drawing = Read(G("0 INSERT|5 I1|8 A|2 PD|10 1000|20 2000|41 2|42 -0.5|50 30") + G("0 INSERT|5 I2|8 A|2 PD|10 0|20 5000|41 -1.5|42 1.5")
                + G("0 INSERT|5 I3|8 A|2 PD|10 0|20 9000|41 1|42 3|50 90|70 2|71 3|44 400|45 -700") + G("0 INSERT|5 I4|8 A|2 PD|10 300|20 400|41 2|42 1|50 20|210 0|220 0|230 -1"), block);
            var x = drawing.Explode();
            var placed = Objs(x.Entities);
            var misses = new List<string>();
            void Expect(string path, Func<(double X, double Y), (double X, double Y)> map)
            {
                var m = placed.Where(item => PathOf(item) == path).ToList();
                if (m.Count != 1) { misses.Add(path + " count " + I(m.Count)); return; }
                var e = m[0];
                var rotation = MapAngle(map, 25);
                var text = Norm(MapAngle(map, 35) - rotation);
                if (!Near(OptPt(e, "clone_point"), map((40, 50))) || !NearAngle(Num(e, "horizontal_direction_deg"), MapAngle(map, 35)) || !NearAngle(Num(e, "text_rotation_deg"), text)
                    || Num(e, "leader_length") != 7 || Num(e, "line_spacing_factor") != 0.8 || Num(e, "attachment_point") != 2 || Num(e, "line_spacing_style") != 1)
                    misses.Add(path + " " + Extra(e) + " expected clone " + P(new[] { map((40, 50)).X, map((40, 50)).Y }) + " h " + F(MapAngle(map, 35)) + " t " + F(text));
            }
            Expect("I1", c => Place(c, (1000, 2000), 2, -0.5, 30, (5, 5)));
            Expect("I2", c => Place(c, (0, 5000), -1.5, 1.5, 0, (5, 5)));
            for (var row = 0; row < 3; row++)
                for (var column = 0; column < 2; column++)
                {
                    var (rr, cc) = (row, column);
                    Expect("I3[" + I(rr) + "," + I(cc) + "]", c => Place(c, (0, 9000), 1, 3, 90, (5, 5), (cc * 400.0, rr * -700.0)));
                }
            Expect("I4", c => { var o = Place(c, (300, 400), 2, 1, 20, (5, 5)); return (-o.X, o.Y); });
            C(x.Warnings.Count == 0 && misses.Count == 0,
                "P6-117: placed copies carry the clone point through each INSERT and MINSERT cell, the horizontal direction like the rotation, the text rotation relative to the placed rotation, and the leader length, spacing factor, attachment point and spacing style as read",
                string.Join("; ", misses) + " warnings " + Codes(x.Warnings));
            var huge = Read(G("0 INSERT|5 X1|8 0|2 BIG|10 0|20 0|41 1e200|42 1e200") + Line("L"),
                G("0 BLOCK|5 B0|8 0|2 BIG|70 0|10 0|20 0|30 0") + Dim("XD", "0", "10 0|20 0|12 1e200|22 0") + G("0 ENDBLK|5 B1|8 0"));
            var hx = huge.Explode();
            C(Handles(hx.Entities) == "L" && Codes(hx.Warnings) == "dimension-non-finite", "P6-117: a placed DIMENSION whose clone point overflows is dropped with dimension-non-finite", Handles(hx.Entities) + " " + Codes(hx.Warnings));
        }
        catch (Exception error) { C(false, "p6-117 explode unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // P6-118: 51 != 50 + 53 (50 20, 51 70, 53 15), so the placed 53 must come from the placed 50 + 53, not from the
        // placed 51. Literal expectations: a rotated uniform INSERT turns every direction by 30 (50 50, 51 100, 53 15); a
        // MINSERT rotated 90 turns them by 90 in each cell (110, 160, 15); a -Z INSERT rotated 20 maps a to 160 - a
        // (140, 90, and the text at 125 is 345 relative to 140). Deriving 53 from the placed 51 would give 50, 50 and 310.
        try
        {
            var block = G("0 BLOCK|5 C0|8 0|2 PT|70 0|10 5|20 5|30 0")
                + Dim("CD", "0", "2 *D8|10 110|20 60|11 60|21 70|70 0|50 20|51 70|53 15")
                + G("0 ENDBLK|5 C1|8 0");
            var drawing = Read(G("0 INSERT|5 R1|8 A|2 PT|10 1000|20 2000|41 2|42 2|50 30")
                + G("0 INSERT|5 R2|8 A|2 PT|10 0|20 9000|41 1|42 1|50 90|70 2|71 1|44 400")
                + G("0 INSERT|5 R3|8 A|2 PT|10 300|20 400|41 1|42 1|50 20|210 0|220 0|230 -1"), block);
            var x = drawing.Explode();
            var placed = Objs(x.Entities);
            var misses = new List<string>();
            void Expect(string path, double rotation, double horizontal, double text)
            {
                var m = placed.Where(item => PathOf(item) == path).ToList();
                if (m.Count != 1) { misses.Add(path + " count " + I(m.Count)); return; }
                var e = m[0];
                if (!NearAngle(Num(e, "rotation_deg"), rotation) || !NearAngle(Num(e, "horizontal_direction_deg"), horizontal) || !NearAngle(Num(e, "text_rotation_deg"), text))
                    misses.Add(path + " r " + F(Num(e, "rotation_deg")) + " " + Extra(e) + " expected r " + F(rotation) + " h " + F(horizontal) + " t " + F(text));
            }
            Expect("R1", 50, 100, 15);
            Expect("R2[0,0]", 110, 160, 15);
            Expect("R2[0,1]", 110, 160, 15);
            Expect("R3", 140, 90, 345);
            C(x.Warnings.Count == 0 && misses.Count == 0,
                "P6-118: with 51 different from 50 + 53, placed copies through a rotated INSERT, a rotated MINSERT and a -Z INSERT carry 53 relative to the placed 50, not derived from the placed 51",
                string.Join("; ", misses) + " warnings " + Codes(x.Warnings));
        }
        catch (Exception error) { C(false, "p6-118 explode unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // Malformed values skip the dimension with dimension-non-finite.
        try
        {
            var misses = new List<string>();
            foreach (var groups in new[] { "10 0|20 0|12 x|22 0", "10 0|20 0|12 0|22 1e999", "10 0|20 0|12 0|22 0|32 q", "10 0|20 0|32 q", "10 0|20 0|40 x", "10 0|20 0|41 inf", "10 0|20 0|51 q", "10 0|20 0|53 nan", "10 0|20 0|71 1.5", "10 0|20 0|72 x" })
            {
                string got;
                try
                {
                    var d = DxfReader.Parse(Doc(Dim("Q", "0", groups) + Line("L")), "bad.dxf");
                    got = Handles(d.Entities) + " " + Codes(d.Warnings) + " " + Unsupported(d);
                }
                catch (DxfFormatException error) { got = "E-" + error.Code; }
                if (got != "L dimension-non-finite ") misses.Add(groups + " gave " + got);
            }
            C(misses.Count == 0, "P6-117: a group 12, 22, 32, 40, 41, 51, 53 that is not a finite number, or 71/72 that is not an integer, skips that DIMENSION with dimension-non-finite", string.Join("; ", misses));
        }
        catch (Exception error) { C(false, "p6-117 malformed unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // Determinism with the new groups.
        try
        {
            var text = Doc(Dim("D1", "A", "2 *D1|10 0.1|20 0.2|11 0.3|21 0.4|12 0.5|22 0.6|70 3|15 1|25 1|40 0.25|41 1.25|51 12.5|53 7.5|71 8|72 2"));
            var lf = DxfJson.Serialize(DxfReader.Parse(text, "det.dxf"));
            var crlf = DxfJson.Serialize(DxfReader.Parse(text.Replace("\n", "\r\n", StringComparison.Ordinal), "det.dxf"));
            var previous = CultureInfo.CurrentCulture;
            string de;
            try { CultureInfo.CurrentCulture = new CultureInfo("de-DE"); de = DxfJson.Serialize(DxfReader.Parse(text, "det.dxf")); }
            finally { CultureInfo.CurrentCulture = previous; }
            C(lf == crlf && lf == de && lf.Contains("\"defpoint4\":[1,1],\"clone_point\":[0.5,0.6],\"rotation_deg\":0,\"horizontal_direction_deg\":12.5,\"text_rotation_deg\":7.5,\"leader_length\":0.25,\"line_spacing_factor\":1.25,\"attachment_point\":8,\"line_spacing_style\":2,\"elevation\":0", StringComparison.Ordinal),
                "P6-117: model JSON with the new groups is the same for LF, CRLF and de-DE, with fixed member order", lf);
        }
        catch (Exception error) { C(false, "p6-117 determinism unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }
    }

    // ---------- P6-119: measurement 42 and text override 1 kept as read on placed copies ----------
    // A block DIMENSION with 42 1234.5 and 1 "<> mm" (and one without either) is placed through a uniform INSERT scaled 2
    // rotated 30, a non-uniform INSERT (2, 3), both cells of a uniform MINSERT scaled 1.5 and an exact -Z INSERT scaled 2
    // rotated 20: every placed copy carries 1234.5 and "<> mm" literally (not rescaled by any scale), and the one without
    // 42/1 stays without them.
    private static void RunP6119(Action<bool, string, string> C)
    {
        try
        {
            var block = G("0 BLOCK|5 M0|8 0|2 PM|70 0|10 0|20 0|30 0")
                + Dim("M1", "0", "2 *D5|10 100|20 50|11 50|21 60|70 0|1 <> mm|13 0|23 0|14 100|24 0|42 1234.5|50 0")
                + Dim("M2", "0", "10 10|20 20|11 5|21 5|70 1")
                + G("0 ENDBLK|5 M9|8 0");
            var drawing = Read(G("0 INSERT|5 U1|8 A|2 PM|10 1000|20 2000|41 2|42 2|50 30")
                + G("0 INSERT|5 N1|8 A|2 PM|10 0|20 5000|41 2|42 3")
                + G("0 INSERT|5 A1|8 A|2 PM|10 0|20 9000|41 1.5|42 1.5|70 2|71 1|44 400")
                + G("0 INSERT|5 Z1|8 A|2 PM|10 300|20 400|41 2|42 2|50 20|210 0|220 0|230 -1"), block);
            var x = drawing.Explode();
            var dims = Dims(x.Entities);
            var typed = x.Entities.OfType<DxfDimension>().ToList();
            var order = string.Join(" ", dims.Select(e => e.Path + ":" + (e.Handle ?? "-")));
            var misses = new List<string>();
            foreach (var copy in dims.Where(item => item.Handle == "M1"))
                if (copy.Measurement != 1234.5 || copy.Override != "<> mm") misses.Add(copy.Path + " m " + (copy.Measurement is { } mv ? F(mv) : "-") + " o " + (copy.Override ?? "-"));
            foreach (var t in typed.Where(item => item.Provenance.Handle == "M1"))
                if (t.Measurement != 1234.5 || t.TextOverride != "<> mm")
                    misses.Add("typed " + string.Join(">", t.Provenance.InsertPath) + " m " + (t.Measurement is { } tv ? F(tv) : "-") + " o " + (t.TextOverride ?? "-"));
            C(x.Warnings.Count == 0 && order == "U1:M1 U1:M2 N1:M1 N1:M2 A1[0,0]:M1 A1[0,0]:M2 A1[0,1]:M1 A1[0,1]:M2 Z1:M1 Z1:M2"
                && typed.Count(t => t.Provenance.Handle == "M1") == 5 && misses.Count == 0,
                "P6-119: placed copies through a uniform INSERT scaled 2 rotated 30, a non-uniform INSERT (2, 3), both cells of a MINSERT scaled 1.5 and an exact -Z INSERT keep the measurement 42 1234.5 and the text override 1 \"<> mm\" literally (not rescaled)",
                order + " | " + string.Join("; ", misses) + " warnings " + Codes(x.Warnings));
            var bare = dims.Where(e => e.Handle == "M2").ToList();
            var bareTyped = typed.Where(t => t.Provenance.Handle == "M2").ToList();
            C(bare.Count == 5 && bare.All(e => e.Measurement is null && e.Override is null && !e.Members.Contains("measurement", StringComparison.Ordinal) && !e.Members.Contains("text_override", StringComparison.Ordinal))
                && bareTyped.Count == 5 && bareTyped.All(t => t.Measurement is null && t.TextOverride is null),
                "P6-119: a block DIMENSION without 42 and 1 has a null measurement and text override (and no such JSON members) on every placed copy",
                string.Join("; ", bare.Select(e => e.Path + " " + e.Members)));
            var u1 = Objs(x.Entities).Where(e => PathOf(e) == "U1" && e.GetProperty("handle").GetString() == "M1").Select(e => e.GetRawText()).ToList();
            C(u1.Count == 1 && u1[0].Contains("\"measurement\":1234.5,\"text_override\":\"\\u003C\\u003E mm\",\"rotation_deg\":", StringComparison.Ordinal),
                "P6-119: the model JSON of the copy placed by the uniform INSERT scaled 2 carries \"measurement\":1234.5 and the text override as read",
                string.Join(" | ", u1));
        }
        catch (Exception error) { C(false, "p6-119 explode unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }
    }
}
