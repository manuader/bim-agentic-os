using Bim.Cad;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

// P6-96 classic POLYLINE/VERTEX/SEQEND oracle (the only polyline of R12 files). Main check: Twin() rewrites every
// LWPOLYLINE of a drawing as a POLYLINE chain and pads the shorter record with 999 comments, so both files have every
// entity on the same line; the reader, exploder, CadToBimIr and BriefExtract outputs must then be byte-identical after
// spelling LWPOLYLINE as POLYLINE, and the elevations (not serialized) equal. Run over the LWPOLYLINE fixtures and a
// generated drawing with bulges, elevations, every OCS kind, blocks, MINSERT and a non-uniform scale. Also: 3D, mesh,
// polyface and fitted polylines, malformed chains, limits and a mutation fuzz. The chains are hand-written from the DXF
// reference; the world points of a closed, elevated POLYLINE under near +-Z inserts are checked against ezdxf 1.4.2 in
// MinsertEzdxfTests (LeafPoints rows LH). Unit-tested evidence only.
internal static class PolylineTests
{
    private static string F(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    private static string I(int value) => value.ToString(CultureInfo.InvariantCulture);
    private static string G(string spec) => string.Concat(spec.Split('|').Select(item => { var space = item.IndexOf(' ', StringComparison.Ordinal); return item[..space] + "\n" + item[(space + 1)..] + "\n"; }));
    private static string Doc(string entities, string blocks = "") =>
        G("0 SECTION|2 HEADER|9 $INSUNITS|70 4|0 ENDSEC")
        + (blocks.Length > 0 ? G("0 SECTION|2 BLOCKS") + blocks + G("0 ENDSEC") : "")
        + G("0 SECTION|2 ENTITIES") + entities + G("0 ENDSEC|0 EOF");
    private static DxfDrawing Read(string entities, string blocks = "") => DxfReader.Parse(Doc(entities, blocks), "polyline.dxf");
    private static string Vertex(double x, double y, string extra = "") => G("0 VERTEX|8 0|10 " + F(x) + "|20 " + F(y) + "|30 0" + (extra.Length > 0 ? "|" + extra : ""));
    private static string Head(string handle, string layer, int flags, string extra = "") => G("0 POLYLINE|5 " + handle + "|8 " + layer + "|66 1|10 0|20 0|30 0|70 " + I(flags) + (extra.Length > 0 ? "|" + extra : ""));
    private static string Seqend() => G("0 SEQEND|8 0");
    private static string Line(string handle) => G("0 LINE|5 " + handle + "|8 0|10 0|20 0|11 10|21 0");
    private static string Rect(string handle, string layer, double x0, double y0, double x1, double y1) =>
        Head(handle, layer, 1) + Vertex(x0, y0) + Vertex(x1, y0) + Vertex(x1, y1) + Vertex(x0, y1) + Seqend();

    private static string Points(DxfEntity? e) => e is DxfPolyline p ? (p.Closed ? "closed " : "open ") + string.Join(";", p.Vertices.Select(v => F(v.Point.X) + "," + F(v.Point.Y) + "," + F(v.Bulge))) : e?.GetType().Name ?? "none";
    private static string Handles(DxfDrawing d) => string.Join(",", d.Entities.Select(e => e.Provenance.Handle));
    private static string Codes(DxfDrawing d) => string.Join(",", d.Warnings.Select(w => w.Code));
    private static string Unsupported(DxfDrawing d) => string.Join(",", d.Unsupported.Select(u => u.Handle + ":" + u.EntityType + ":" + (u.Reason ?? "null")));
    private static string State(DxfDrawing d) => "entities " + Handles(d) + " warnings " + string.Join(";", d.Warnings.Select(w => w.Code + "@" + I(w.Line) + " " + w.Message)) + " unsupported " + Unsupported(d) + " | " + string.Join(" | ", d.Entities.OfType<DxfPolyline>().Select(Points));
    private static string Elevations(IEnumerable<DxfEntity> entities) => string.Join(",", entities.OfType<DxfPolyline>().Select(p => F(p.Elevation)));

    private static string Safe(Func<string> output)
    {
        try { return output(); }
        catch (CadDraftException error) { return "E-" + error.Code; }
        catch (DxfFormatException error) { return "E-" + error.Code; }
    }

    private static readonly (string Name, Func<DxfDrawing, string> Of)[] Outputs =
    {
        ("reader JSON", DxfJson.Serialize),
        ("elevations", d => Elevations(d.Entities) + "/" + string.Join("/", d.Blocks.Select(b => Elevations(b.Entities)))),
        ("exploded JSON", d => { var x = d.Explode(); return DxfJson.Serialize(d with { Entities = x.Entities, Warnings = x.Warnings }); }),
        // A drawing without units (blocks.dxf) is drafted at 1 mm per unit, so no output is an error.
        ("cad-draft", d => JsonSerializer.Serialize(CadToBimIr.FromDxf(d, new CadToBimIrOptions(Guid.Parse("6f0c6a52-4d3b-4a8e-9b51-2f6f9d0e7a11")) { WallsFromUnmatchedBlocks = true, MillimetresPerUnit = d.MetresPerUnit is null ? 1 : null }))),
        ("cad-brief", d => JsonSerializer.Serialize(BriefExtract.FromDxf(d, new BriefExtractOptions { IncludeBlockRegions = true }))),
    };

    // The same drawing twice: Light with its LWPOLYLINEs, Heavy with each one as POLYLINE, VERTEX..., SEQEND. The
    // shorter of the two records gets 999 comment pairs, so every other entity keeps its line.
    private static (string Light, string Heavy, int Count) Twin(string text)
    {
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var pairs = new List<(int Code, string Value)>();
        for (var k = 0; k + 1 < lines.Length; k += 2) pairs.Add((int.Parse(lines[k], NumberStyles.Integer, CultureInfo.InvariantCulture), lines[k + 1]));
        var light = new List<(int Code, string Value)>();
        var heavy = new List<(int Code, string Value)>();
        var count = 0;
        for (var i = 0; i < pairs.Count;)
        {
            var end = i + 1;
            while (end < pairs.Count && pairs[end].Code != 0) end++;
            var record = pairs.GetRange(i, end - i);
            i = end;
            light.AddRange(record);
            if (record[0] != (0, "LWPOLYLINE")) { heavy.AddRange(record); continue; }
            count++;
            var layer = record.First(g => g.Code == 8).Value;
            var head = new List<(int Code, string Value)> { (0, "POLYLINE") };
            head.AddRange(record.Skip(1).Where(g => g.Code is not (10 or 20 or 38 or 42 or 90 or 100)));
            head.AddRange(new[] { (66, "1"), (10, "0.0"), (20, "0.0"), (30, record.FirstOrDefault(g => g.Code == 38).Value ?? "0.0") });
            var chain = new List<(int Code, string Value)>();
            foreach (var group in record)
            {
                if (group.Code == 10) { chain.Add((0, "VERTEX")); chain.Add((8, layer)); chain.Add((30, "0.0")); }
                if (group.Code is 10 or 20 or 42) chain.Add(group);
            }
            chain.Add((0, "SEQEND"));
            chain.Add((8, layer));
            var extra = head.Count + chain.Count - record.Count;
            for (var k = 0; k < extra; k++) light.Add((999, "pad"));
            for (var k = 0; k < -extra; k++) head.Add((999, "pad"));
            heavy.AddRange(head);
            heavy.AddRange(chain);
        }
        static string Join(List<(int Code, string Value)> all) => string.Concat(all.Select(g => I(g.Code) + "\n" + g.Value + "\n"));
        return (Join(light), Join(heavy), count);
    }

    private static string Light(string handle, string layer, int flags, string points, string extra = "") =>
        G("0 LWPOLYLINE|5 " + handle + "|8 " + layer + "|90 " + I(points.Split(';').Length) + "|70 " + I(flags) + (extra.Length > 0 ? "|" + extra : "")
            + string.Concat(points.Split(';').Select(p => { var v = p.Split(','); return "|10 " + v[0] + "|20 " + v[1] + (v.Length > 2 ? "|42 " + v[2] : ""); })));

    private static string Generated() => Doc(
        Light("A1", "WALLS", 1, "0,0;5000,0;5000,4000;0,4000", "38 250") + Light("A2", "WALLS", 1, "200,200;4800,200;4800,3800;200,3800", "38 250")
        + G("0 TEXT|5 A3|8 T|10 1000|20 1000|40 200|1 Cocina")
        + Light("B1", "CURVES", 1, "8000,0,0.5;9000,0,-0.25;9000,1000;8000,1000,1") + Light("B2", "CURVES", 0, "8000,3000,1;9000,3000,0.3")
        + Light("O1", "OCS", 1, "100,0,0.4;900,0;900,500", "38 70|210 0|220 0|230 -1") + Light("O2", "OCS", 0, "100,0,0.4;900,0;900,500", "38 1500|210 3e-7|220 -2e-7|230 1")
        + Light("O3", "OCS", 1, "100,0,0.4;900,0;900,500", "38 1500|210 -2e-7|220 1e-7|230 -1") + Light("O4", "OCS", 0, "100,500;1300,500", "38 200|210 0.6|220 0|230 0.8")
        + Light("O5", "OCS", 0, "100,500;1300,700", "38 200|210 0.6|220 0|230 0.8") + Light("O6", "OCS", 0, "100,500,0.2;1300,500", "38 200|210 0.6|220 0|230 0.8") + Light("O7", "OCS", 0, "0,0;1,0", "210 0|220 0|230 0")
        + G("0 INSERT|5 I1|8 ROOMS|2 ROOM|10 20000|20 0|30 100|50 30") + G("0 INSERT|5 I2|8 ROOMS|2 ROOM|10 40000|20 0|41 -1|42 1|210 3e-7|220 -2e-7|230 1")
        + G("0 INSERT|5 I3|8 ROOMS|2 ROOM|10 60000|20 0|41 2|42 0.5") + G("0 INSERT|5 I4|8 ROOMS|2 ROOM|10 0|20 20000|50 90|70 3|71 2|44 8000|45 6000")
        + G("0 TEXT|5 T1|8 T|10 20500|20 1500|40 200|1 Dormitorio") + Line("Z9"),
        G("0 BLOCK|5 R0|8 0|2 ROOM|70 0|10 100|20 50|30 25") + Light("R1", "0", 1, "0,0,0.2;4000,0;4000,3000,-0.5;0,3000", "38 900") + Line("R2") + Light("R3", "INNER", 0, "0,0;1000,0;1000,1000") + G("0 ENDBLK|5 R9|8 0"));

    public static void Run(Action<bool, string, string> check, string fixtures)
    {
        void C(bool condition, string name, string detail = "") => check(condition, "polyline " + name, detail);

        // ---------- the same DxfPolyline an equivalent LWPOLYLINE gives, through every output ----------
        try
        {
            var chain = G("0 POLYLINE|5 A1|8 WALLS|66 1|10 0|20 0|30 250|70 1|67 1|60 1") + Vertex(0, 0, "42 0.5|70 0") + Vertex(4000, 0) + Vertex(4000, 3000, "42 -0.25") + Seqend() + Line("L1");
            var d = Read(chain);
            var p = d.Entities.Count > 0 ? d.Entities[0] as DxfPolyline : null;
            C(p is { Closed: true } && Points(p) == "closed 0,0,0.5;4000,0,0;4000,3000,-0.25" && p.Elevation == 250 && Handles(d) == "A1,L1" && d.Warnings.Count == 0 && d.Unsupported.Count == 0,
                "closed flag, bulges, elevation and following LINE read", State(d));
            C(p?.Provenance is { SourceFile: "polyline.dxf", Handle: "A1", Layer: "WALLS", EntityType: "POLYLINE", Line: 15, PaperSpace: true, Invisible: true, Reason: null, InsertPath.Count: 0 }, "provenance of the POLYLINE record", p?.Provenance.ToString() ?? "null");
            C(string.Join(",", d.Layers.Select(l => l.Name)) == "0,WALLS", "only the POLYLINE's layer is referenced, not its vertices'", string.Join(",", d.Layers.Select(l => l.Name)));
            var r12 = Read(G("0 POLYLINE|8 W|66 1|70 1") + G("0 VERTEX|8 OTHER|10 0|20 0|0 VERTEX|8 OTHER|10 5|20 0|0 VERTEX|8 OTHER|10 5|20 5|0 SEQEND"));
            C(r12.Entities.Count == 1 && Points(r12.Entities[0]) == "closed 0,0,0;5,0,0;5,5,0" && r12.Entities[0].Provenance.Handle is null && r12.Warnings.Count == 0 && string.Join(",", r12.Layers.Select(l => l.Name)) == "W",
                "R12 chain without handles, dummy point or elevation", State(r12));
            var noFlag = Read(G("0 POLYLINE|5 N|8 0") + Vertex(1, 2) + Vertex(3, 4) + Seqend());
            C(noFlag.Entities.Count == 1 && Points(noFlag.Entities[0]) == "open 1,2,0;3,4,0" && noFlag.Warnings.Count == 0, "chain without groups 66 and 70 is an open polyline", State(noFlag));
            // The plane height is the POLYLINE's group 30; a 2D VERTEX's own group 30 is not read.
            var vertexZ = Read(Head("H", "0", 0) + G("0 VERTEX|8 0|10 1|20 2|30 77|0 VERTEX|8 0|10 3|20 4|30 x") + Seqend());
            C(vertexZ.Entities.Count == 1 && vertexZ.Entities[0] is DxfPolyline { Elevation: 0 } && vertexZ.Warnings.Count == 0, "a 2D VERTEX's group 30 is ignored", State(vertexZ));

            var sources = new List<(string Name, string Text, int Expected)> { ("generated drawing", Generated(), 13) };
            foreach (var name in new[] { "blocks.dxf", "brief-plan.dxf", "minsert-ocs.dxf", "room-tags.dxf", "simple-plan.dxf", "walls.dxf" })
                sources.Add((name, File.ReadAllText(Path.Combine(fixtures, name)), -1));
            foreach (var (name, text, expected) in sources)
            {
                var (light, heavy, count) = Twin(text);
                var a = DxfReader.Parse(light, name);
                var b = DxfReader.Parse(heavy, name);
                foreach (var (output, of) in Outputs)
                {
                    var want = Safe(() => of(a)).Replace("LWPOLYLINE", "POLYLINE", StringComparison.Ordinal);
                    var got = Safe(() => of(b));
                    var at = Enumerable.Range(0, Math.Min(want.Length, got.Length)).FirstOrDefault(k => want[k] != got[k], Math.Min(want.Length, got.Length));
                    string Around(string s) => s.Substring(Math.Max(0, Math.Min(at, s.Length) - 60), Math.Min(120, s.Length - Math.Max(0, Math.Min(at, s.Length) - 60)));
                    C(count > 0 && (expected < 0 || count == expected) && !want.StartsWith("E-", StringComparison.Ordinal) && want == got, name + " " + output + " equals the LWPOLYLINE form", I(count) + " polylines; at " + I(at) + " want ..." + Around(want) + "... got ..." + Around(got));
                }
            }
            var generated = DxfReader.Parse(Twin(Generated()).Heavy, "generated.dxf");
            C(Unsupported(generated) == "O5:POLYLINE:ocs-non-planar,O6:POLYLINE:ocs-non-planar,O7:POLYLINE:ocs-invalid" && Codes(generated) == "ocs-non-planar,ocs-non-planar,ocs-invalid", "OCS refusals typed as for LWPOLYLINE", State(generated));
            var cells = generated.Explode().Entities.Where(e => e.Provenance.Handle == "R1").Select(e => string.Join(">", e.Provenance.InsertPath) + ":" + e.Provenance.EntityType + ":" + e.Provenance.Layer).ToList();
            C(string.Join(" ", cells) == "I1:POLYLINE:ROOMS I2:POLYLINE:ROOMS I3:POLYLINE:ROOMS I4[0,0]:POLYLINE:ROOMS I4[0,1]:POLYLINE:ROOMS I4[0,2]:POLYLINE:ROOMS I4[1,0]:POLYLINE:ROOMS I4[1,1]:POLYLINE:ROOMS I4[1,2]:POLYLINE:ROOMS",
                "block POLYLINE placed by INSERT and every MINSERT cell", string.Join(" ", cells));
        }
        catch (Exception error) { C(false, "equivalence unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- cad-draft walls and cad-brief regions ----------
        try
        {
            var plan = Read(Rect("P1", "WALLS", 0, 0, 5000, 4000) + Rect("P2", "WALLS", 200, 200, 4800, 3800) + G("0 TEXT|5 T|8 T|10 1000|20 1000|40 200|1 Cocina"));
            var draft = CadToBimIr.FromDxf(plan, new CadToBimIrOptions(Guid.Parse("6f0c6a52-4d3b-4a8e-9b51-2f6f9d0e7a11")));
            C(draft.Walls.Count == 4 && draft.Walls.All(w => Math.Abs(w.ThicknessMillimetres - 200) < 1e-6 && w.Sources.Count == 2 && w.Sources.All(s => s.EntityType == "POLYLINE" && s.SegmentIndex is not null && s.Handle is "P1" or "P2"))
                && draft.Uncertainties.Count == 0, "cad-draft: two nested closed POLYLINEs give four 200 mm walls with segment sources", I(draft.Walls.Count) + " walls " + string.Join(";", draft.Uncertainties.Select(u => u.Code)));
            var brief = BriefExtract.FromDxf(plan);
            C(brief.Rooms.Count == 1 && brief.Rooms[0].Region is { Handle: "P2", EntityType: "POLYLINE", Layer: "WALLS" } && brief.Rooms[0].RegionAreaSquareMetres is { } area && Math.Abs(area - 16.56) < 1e-9, "cad-brief: the smallest closed POLYLINE around a label is its region (4.6 m x 3.6 m)",
                string.Join(";", brief.Rooms.Select(r => r.Region + " " + r.RegionAreaSquareMetres)));
        }
        catch (Exception error) { C(false, "consumers unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- 3D, mesh, polyface and fitted polylines ----------
        try
        {
            string V3(double x, double y, double z) => G("0 VERTEX|8 0|10 " + F(x) + "|20 " + F(y) + "|30 " + F(z) + "|70 32");
            var level = Read(Head("D1", "W", 9, "210 0|220 0|230 -1") + V3(0, 0, 900) + V3(100, 0, 900) + V3(100, 50, 900 + 1e-8) + Seqend() + Line("L"));
            C(Handles(level) == "D1,L" && Points(level.Entities[0]) == "closed 0,0,0;100,0,0;100,50,0" && level.Entities[0] is DxfPolyline { Elevation: 900 } && level.Warnings.Count == 0 && level.Unsupported.Count == 0,
                "level 3D polyline is a plan polyline in world coordinates at its height", State(level));
            var sloped = Read(Head("D2", "W", 8) + V3(0, 0, 900) + V3(100, 0, 901) + V3(100, 50, 900) + Seqend() + Line("L"));
            C(Handles(sloped) == "L" && Unsupported(sloped) == "D2:POLYLINE:polyline-3d" && Codes(sloped) == "polyline-3d" && sloped.Warnings[0].Line == sloped.Unsupported[0].Line, "3D polyline with two heights is typed unsupported once", State(sloped));
            var meshes = Read(Head("M1", "W", 16, "71 2|72 2") + string.Concat(Enumerable.Range(0, 4).Select(k => G("0 VERTEX|8 0|10 " + I(k) + "|20 0|30 x|70 64"))) + Seqend()
                + Head("M2", "W", 64, "71 3|72 1") + Vertex(0, 0, "70 192") + Vertex(1, 0, "70 192") + Vertex(1, 1, "70 192") + Vertex(0, 0, "70 128|71 1|72 2|73 3") + Seqend() + Line("L"));
            C(Handles(meshes) == "L" && Unsupported(meshes) == "M1:POLYLINE:polyline-mesh,M2:POLYLINE:polyline-polyface" && Codes(meshes) == "polyline-mesh,polyline-polyface", "polygon mesh and polyface mesh are typed unsupported once each", State(meshes));
            C(DxfJson.Serialize(meshes).Contains("\"reason\":\"polyline-polyface\"", StringComparison.Ordinal), "the reason is in the model JSON");
            var spline = Read(Head("S1", "W", 5, "75 6") + Vertex(0, 0, "70 16") + Vertex(0, 0, "70 8") + Vertex(5, 4, "70 8") + Vertex(5, 10, "70 16") + Vertex(10, 0, "70 8") + Vertex(10, 0, "70 16") + Seqend());
            C(spline.Entities.Count == 1 && Points(spline.Entities[0]) == "closed 0,0,0;5,4,0;10,0,0" && spline.Warnings.Count == 0, "spline-fit polyline keeps the fitted vertices without the frame control points", State(spline));
            var curve = Read(Head("S2", "W", 2) + Vertex(0, 0, "42 0.2|70 2|50 45") + Vertex(5, 2, "42 0.3|70 1") + Vertex(10, 0, "70 2") + Vertex(99, 99, "70 16") + Seqend());
            C(curve.Entities.Count == 1 && Points(curve.Entities[0]) == "open 0,0,0.2;5,2,0.3;10,0,0" && curve.Warnings.Count == 0, "curve-fit polyline keeps every vertex on the curve with its bulge", State(curve));
            var spline3 = Read(Head("S3", "W", 12) + G("0 VERTEX|8 0|10 7|20 7|30 500|70 48") + V3(0, 0, 10) + V3(5, 5, 10) + Seqend());
            C(spline3.Entities.Count == 1 && Points(spline3.Entities[0]) == "open 0,0,0;5,5,0", "a control point's height does not count for a 3D spline-fit polyline", State(spline3));
            var frame = Read(Head("S4", "W", 4) + Vertex(0, 0, "70 16") + Vertex(5, 10, "70 16") + Seqend() + Line("L"));
            C(Handles(frame) == "L" && Codes(frame) == "entity-invalid", "a spline frame without fitted vertices is entity-invalid", State(frame));
        }
        catch (Exception error) { C(false, "kinds unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- malformed chains: a typed warning, and the following entities are still read ----------
        try
        {
            var two = Vertex(0, 0) + Vertex(5, 0);
            foreach (var (name, entities, handles, codes) in new[]
            {
                ("missing SEQEND before a LINE", Head("U1", "0", 0) + two + Line("L"), "U1,L", "polyline-unterminated"),
                ("missing SEQEND before another POLYLINE", Head("U1", "0", 0) + two + Head("U2", "0", 0) + two + Seqend() + Line("L"), "U1,U2,L", "polyline-unterminated"),
                ("missing SEQEND at the end of the section", Head("U1", "0", 0) + two, "U1", "polyline-unterminated"),
                ("a LINE inside the chain", Head("U1", "0", 0) + two + Line("L") + Vertex(9, 9) + Seqend() + Line("M"), "U1,L,M", "polyline-unterminated,vertex-orphan"),
                ("orphan VERTEX", Line("L") + Vertex(1, 1) + Vertex(2, 2, "10 x") + Seqend() + Line("M"), "L,M", "vertex-orphan,vertex-orphan"),
                ("no vertices and no SEQEND", Head("U1", "0", 1) + Line("L"), "L", "polyline-unterminated,entity-invalid"),
                ("no vertices", Head("U1", "0", 1) + Seqend() + Line("L"), "L", "entity-invalid"),
                ("one vertex", Head("U1", "0", 1) + Vertex(0, 0) + Seqend() + Line("L"), "L", "entity-invalid"),
                ("excessive bulge", Head("U1", "0", 0) + Vertex(0, 0, "42 1e300") + Vertex(5, 0) + Seqend() + Line("L"), "L", "entity-invalid"),
                ("bad vertex x", Head("U1", "0", 0) + two + G("0 VERTEX|8 0|10 1.2.3|20 0") + Seqend() + Line("L"), "L", "entity-invalid"),
                ("bad vertex y", Head("U1", "0", 0) + two + G("0 VERTEX|8 0|10 1|20 NaN") + Seqend() + Line("L"), "L", "entity-invalid"),
                ("bad bulge", Head("U1", "0", 0) + two + Vertex(1, 1, "42 z") + Seqend() + Line("L"), "L", "entity-invalid"),
                ("bad vertex flags", Head("U1", "0", 0) + two + Vertex(1, 1, "70 1.5") + Seqend() + Line("L"), "L", "entity-invalid"),
                ("bad 3D height", Head("U1", "0", 8) + two + G("0 VERTEX|8 0|10 1|20 1|30 z|70 32") + Seqend() + Line("L"), "L", "entity-invalid"),
                ("vertex without y", Head("U1", "0", 0) + two + G("0 VERTEX|8 0|10 1") + Seqend() + Line("L"), "L", "entity-invalid"),
                ("bad elevation", G("0 POLYLINE|5 U1|8 0|66 1|30 x|70 0") + two + Seqend() + Line("L"), "L", "entity-invalid"),
                ("bad polyline flags", G("0 POLYLINE|5 U1|8 0|66 1|70 x") + two + Seqend() + Line("L"), "L", "entity-invalid"),
                ("bad extrusion", Head("U1", "0", 0, "210 x") + two + Seqend() + Line("L"), "L", "entity-invalid"),
                ("bad paper-space flag", Head("U1", "0", 0, "67 x") + two + Seqend() + Line("L"), "L", "entity-invalid"),
                ("stray SEQEND stays silent", Line("L") + Seqend() + Line("M"), "L,M", ""),
            })
            {
                var d = Read(entities);
                C(Handles(d) == handles && Codes(d) == codes && d.Unsupported.Count == 0 && d.Warnings.All(w => w.Line > 0), name + " gives " + (codes.Length > 0 ? codes : "no warning") + " and " + handles, State(d));
            }
            var block = DxfReader.Parse(Doc(G("0 INSERT|5 I|8 0|2 B|10 0|20 0"), G("0 BLOCK|2 B|10 0|20 0") + Head("U1", "0", 0) + two + G("0 ENDBLK|0 BLOCK|2 C|10 0|20 0") + Line("L") + G("0 ENDBLK")), "block.dxf");
            C(Codes(block) == "polyline-unterminated" && string.Join(",", block.Blocks.Select(b => b.Name + I(b.Entities.Count))) == "B1,C1" && block.Explode().Entities.Count == 1, "missing SEQEND at the end of a block does not swallow ENDBLK", State(block));
            var mixed = Read(Head("U1", "0", 0) + two + Seqend() + G("0 INSERT|5 I|8 0|66 1|2 B|10 0|20 0|0 ATTRIB|5 A|8 0|10 0|20 0|40 1|1 V|2 NAME|0 SEQEND|8 0") + Head("U2", "0", 0) + two + Seqend() + Line("L"), G("0 BLOCK|2 B|10 0|20 0|0 ENDBLK"));
            C(Handles(mixed) == "U1,I,U2,L" && mixed.Warnings.Count == 0 && mixed.Entities[1] is DxfInsert { Attributes.Count: 1 }, "an ATTRIB chain and its SEQEND between two POLYLINE chains", State(mixed));
        }
        catch (Exception error) { C(false, "malformed unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- limits and fuzz ----------
        try
        {
            string Many(int count) => string.Concat(Enumerable.Range(0, count).Select(k => "0\nVERTEX\n10\n" + I(k) + "\n20\n" + I(k % 7) + "\n"));
            var clock = Stopwatch.StartNew();
            var large = Read(Head("V", "0", 0) + Many(200_000) + Seqend() + Line("L"));
            C(large.Entities.Count == 2 && large.Entities[0] is DxfPolyline { Vertices.Count: 200_000 } && clock.ElapsedMilliseconds < 20_000, "200000 vertices read in linear time", clock.ElapsedMilliseconds + " ms " + I(large.Entities.Count));
            string? Code(Func<object?> action) { try { action(); return null; } catch (DxfFormatException error) { return error.Code; } }
            var text = Doc(Head("V", "0", 0) + Many(1000) + Seqend());
            C(Code(() => DxfReader.Parse(text, "v.dxf", new DxfReadOptions(MaxBytes: text.Length - 1))) == "too-large" && Code(() => DxfReader.Parse(text, "v.dxf", new DxfReadOptions(MaxBytes: text.Length))) is null, "MaxBytes bounds the vertices");
            // 100 cells of a 1000-vertex POLYLINE: 100 entities, 100000 vertices.
            // A model-space POLYLINE is not placed, so its vertices are not charged (nor are an LWPOLYLINE's).
            var flat = Read(Head("V", "0", 0) + Many(1000) + Seqend());
            C(Code(() => flat.Explode(new DxfExplodeOptions(MaxWork: 500))) is null, "a model-space POLYLINE of 1000 vertices explodes under MaxWork 500, like its LWPOLYLINE twin",
                Code(() => flat.Explode(new DxfExplodeOptions(MaxWork: 500))) ?? "no error");
            var array = Read(G("0 INSERT|5 I|8 0|2 B|10 0|20 0|70 10|71 10|44 1|45 1"), G("0 BLOCK|2 B|10 0|20 0") + Head("V", "0", 0) + Many(1000) + Seqend() + G("0 ENDBLK"));
            C(Code(() => array.Explode(new DxfExplodeOptions(MaxWork: 50_000))) == "explode-limit" && array.Explode(new DxfExplodeOptions(MaxWork: 150_000)).Entities.Count == 100, "MaxWork counts the vertices of every POLYLINE placed by an INSERT",
                Code(() => array.Explode(new DxfExplodeOptions(MaxWork: 50_000))) ?? "no error");

            var lines = Doc(Head("F1", "W", 1) + Vertex(0, 0, "42 0.5") + Vertex(5, 0) + Vertex(5, 5) + Seqend() + Head("F2", "W", 8) + Vertex(0, 0) + Vertex(1, 1) + Seqend() + Line("L"),
                G("0 BLOCK|2 B|10 0|20 0") + Head("F3", "0", 4) + Vertex(0, 0, "70 16") + Vertex(1, 1, "70 8") + Vertex(2, 1, "70 8") + Seqend() + G("0 ENDBLK")).Split('\n');
            var random = new Random(6096);
            var unexpected = new List<string>();
            for (var iteration = 0; iteration < 400; iteration++)
            {
                var mutated = lines.ToList();
                for (var m = 0; m < 1 + random.Next(3); m++)
                {
                    var at = random.Next(mutated.Count);
                    switch (random.Next(4))
                    {
                        case 0: mutated.RemoveAt(at); break;
                        case 1: mutated.Insert(at, mutated[at]); break;
                        case 2: mutated[at] = new[] { "0", "70", "VERTEX", "SEQEND", "POLYLINE", "ENDBLK", "16", "64", "8", "1e309", "x", "42" }[random.Next(12)]; break;
                        default: var other = random.Next(mutated.Count); (mutated[at], mutated[other]) = (mutated[other], mutated[at]); break;
                    }
                }
                try
                {
                    var parsed = DxfReader.Parse(string.Join("\n", mutated), "fuzz.dxf");
                    DxfJson.Serialize(parsed);
                    parsed.Explode();
                    BriefExtract.FromDxf(parsed);
                }
                catch (DxfFormatException) { }
                catch (Exception error) { unexpected.Add(I(iteration) + " " + error.GetType().Name + ": " + error.Message); }
            }
            C(unexpected.Count == 0, "fuzz raises only DxfFormatException", string.Join(" | ", unexpected.Take(3)));
        }
        catch (Exception error) { C(false, "limits unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }
    }
}
