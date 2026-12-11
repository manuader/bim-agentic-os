using Bim.Cad;
using System.Globalization;
using System.Text;
using System.Text.Json;

// P6-97 ELLIPSE oracle. The reader keeps an ELLIPSE (WCS centre 10/20/30, WCS major axis end point relative to it
// 11/21/31, axis ratio 40, start and end parameters 41/42, extrusion 210/220/230) as a DxfEllipse traced counter-clockwise
// seen from +Z, in ENTITIES and BLOCKS, with its provenance; the exploder places it exactly through every INSERT and
// MINSERT cell (an affine image of an ellipse is an ellipse, so non-uniform and mirrored scales are not tessellated).
// The points of every placed ellipse of EllipseDrawing() equal ezdxf 1.4.2 within 1e-6 (EllipsePoints, printed by the
// ellipse_main section of tests/cad/tools/minsert_ezdxf_centres.py, whose --check reads this table in CI). These tests
// read the ellipses through the model JSON (kind "ellipse"), so they compile against the model before P6-97. Also: a
// full ellipse on a region layer is a cad-brief region of area pi a b (scaled), an open one is reported ellipse-open;
// cad-draft reports ellipse-not-wall and keeps ellipses out of wall pairs; typed warnings for tilted ellipses, ratios
// outside (0, 1], values that are not finite numbers and placed copies that overflow; drawings without a visible ELLIPSE
// give the same cad-draft and cad-brief bytes. Unit-tested evidence only.
internal static class EllipseTests
{
    private const double Eps = 1e-6;
    private static string F(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    private static string I(int value) => value.ToString(CultureInfo.InvariantCulture);
    private static string G(string spec) => string.Concat(spec.Split('|').Select(item => { var space = item.IndexOf(' ', StringComparison.Ordinal); return item[..space] + "\n" + item[(space + 1)..] + "\n"; }));
    private static string Doc(string entities, string blocks = "") =>
        G("0 SECTION|2 HEADER|9 $INSUNITS|70 4|0 ENDSEC")
        + (blocks.Length > 0 ? G("0 SECTION|2 BLOCKS") + blocks + G("0 ENDSEC") : "")
        + G("0 SECTION|2 ENTITIES") + entities + G("0 ENDSEC|0 EOF");
    private static DxfDrawing Read(string entities, string blocks = "") => DxfReader.Parse(Doc(entities, blocks), "ellipse.dxf");
    private static string Line(string handle, string layer = "0") => G("0 LINE|5 " + handle + "|8 " + layer + "|10 0|20 0|11 10|21 0");
    private static string Ellipse(string handle, string layer, double cx, double cy, double ux, double uy, double ratio, double start, double end, string extra = "") =>
        G("0 ELLIPSE|5 " + handle + "|8 " + layer + "|10 " + F(cx) + "|20 " + F(cy) + "|30 0|11 " + F(ux) + "|21 " + F(uy) + "|31 0|40 " + F(ratio) + "|41 " + F(start) + "|42 " + F(end) + (extra.Length > 0 ? "|" + extra : ""));
    private static string Codes(DxfDrawing d) => string.Join(",", d.Warnings.Select(w => w.Code));
    private static string Handles(IEnumerable<DxfEntity> entities) => string.Join(",", entities.Select(e => e.Provenance.Handle));
    private static string Unsupported(DxfDrawing d) => string.Join(",", d.Unsupported.Select(u => u.Handle + ":" + u.EntityType + ":" + (u.Reason ?? "null")));
    private static string State(DxfDrawing d) => "entities " + Handles(d.Entities) + " warnings " + string.Join(";", d.Warnings.Select(w => w.Code + "@" + I(w.Line) + " " + w.Message)) + " unsupported " + Unsupported(d);

    // One ellipse of the model JSON: centre, major axis, ratio and parameters, with its provenance.
    private sealed record Shape(string? Handle, string Layer, string Type, string Path, double Cx, double Cy, double Ux, double Uy, double Ratio, double Start, double End)
    {
        public bool Full => Start == End;
        public double Span => Full ? 2 * Math.PI : ((End - Start) % (2 * Math.PI) + 2 * Math.PI) % (2 * Math.PI);
        public (double X, double Y) At(double t) => (Cx + Ux * Math.Cos(t) - Uy * Ratio * Math.Sin(t), Cy + Uy * Math.Cos(t) + Ux * Ratio * Math.Sin(t));
        public double A => Math.Sqrt(Ux * Ux + Uy * Uy);
        public double B => A * Ratio;
        public override string ToString() => (Handle ?? "-") + "@" + Path + " c(" + F(Cx) + "," + F(Cy) + ") u(" + F(Ux) + "," + F(Uy) + ") r " + F(Ratio) + " t " + F(Start) + ".." + F(End);
    }

    private static List<Shape> Shapes(IReadOnlyList<DxfEntity> entities)
    {
        var json = DxfJson.Serialize(new DxfDrawing("e.dxf", 4, DxfUnits.Millimetres, 0.001, Array.Empty<DxfLayer>(), Array.Empty<DxfBlock>(), entities, Array.Empty<DxfProvenance>(), Array.Empty<DxfWarning>()));
        using var document = JsonDocument.Parse(json);
        var shapes = new List<Shape>();
        foreach (var e in document.RootElement.GetProperty("entities").EnumerateArray())
        {
            if (e.GetProperty("kind").GetString() != "ellipse") continue;
            var c = e.GetProperty("center");
            var u = e.GetProperty("major_axis");
            shapes.Add(new Shape(e.GetProperty("handle").GetString(), e.GetProperty("layer").GetString() ?? "", e.GetProperty("type").GetString() ?? "",
                string.Join(">", e.GetProperty("insert_path").EnumerateArray().Select(p => p.GetString())),
                c[0].GetDouble(), c[1].GetDouble(), u[0].GetDouble(), u[1].GetDouble(), e.GetProperty("ratio").GetDouble(), e.GetProperty("start_param").GetDouble(), e.GetProperty("end_param").GetDouble()));
        }
        return shapes;
    }

    private static string Kinds(IReadOnlyList<DxfEntity> entities)
    {
        var json = DxfJson.Serialize(new DxfDrawing("e.dxf", 4, DxfUnits.Millimetres, 0.001, Array.Empty<DxfLayer>(), Array.Empty<DxfBlock>(), entities, Array.Empty<DxfProvenance>(), Array.Empty<DxfWarning>()));
        using var document = JsonDocument.Parse(json);
        return string.Join(",", document.RootElement.GetProperty("entities").EnumerateArray().Select(e => e.GetProperty("kind").GetString()));
    }

    // Same parameters as ELLIPSE_BASE, ELLIPSES, ELLIPSE_CASES and ELLIPSE_MODEL in tests/cad/tools/minsert_ezdxf_centres.py.
    private static string EllipseDrawing() =>
        G("0 SECTION|2 HEADER|9 $INSUNITS|70 4|0 ENDSEC")
        + G("0 SECTION|2 BLOCKS|0 BLOCK|5 B0|8 0|2 ELL|70 0|10 40|20 -30|30 0")
        + G("0 ELLIPSE|5 EA|8 0|10 300|20 200|30 0|11 400|21 150|31 0|40 0.5|41 0|42 6.283185307179586")
        + G("0 ELLIPSE|5 EB|8 0|10 -200|20 100|30 0|11 0|21 250|31 0|40 0.3|41 0.5|42 4")
        + G("0 ELLIPSE|5 EC|8 0|10 100|20 -300|30 0|11 200|21 -100|31 0|40 0.6|41 1|42 2.5|210 0|220 0|230 -1")
        + G("0 ELLIPSE|5 ED|8 0|10 500|20 -100|30 0|11 -150|21 90|31 0|40 0.8|41 5.5|42 1")
        + G("0 ELLIPSE|5 EF|8 0|10 -300|20 -200|30 0|11 300|21 100|31 -1e-05|40 0.7|41 2|42 5|210 1e-07|220 -2e-07|230 1")
        + G("0 ELLIPSE|5 EG|8 0|10 0|20 400|30 500|11 120|21 0|31 0|40 0.5|41 0|42 3.141592653589793")
        + G("0 ENDBLK|5 B1|8 0|0 ENDSEC")
        + G("0 SECTION|2 ENTITIES")
        + G("0 INSERT|5 EL1|8 ROOMS|2 ELL|10 1000|20 2000|30 0|41 1.5|42 1.5|50 30")
        + G("0 INSERT|5 EL2|8 ROOMS|2 ELL|10 20000|20 3000|30 0|41 2|42 0.5|50 20")
        + G("0 INSERT|5 EL3|8 ROOMS|2 ELL|10 -15000|20 8000|30 0|41 -1.2|42 0.8|50 45")
        + G("0 INSERT|5 EL4|8 ROOMS|2 ELL|10 5000|20 -20000|30 0|41 1|42 1.7|50 15|70 2|71 2|44 3000|45 2000")
        + G("0 INSERT|5 EL5|8 ROOMS|2 ELL|10 7000|20 9000|30 0|41 1.3|42 0.9|50 10|210 0|220 0|230 -1")
        + G("0 INSERT|5 EL6|8 ROOMS|2 ELL|10 -30000|20 -6000|30 0|41 1.2|42 1.2|50 25|210 3e-07|220 -2e-07|230 1")
        + G("0 ELLIPSE|5 EMS|8 ROOMS|10 100|20 100|30 0|11 50|21 20|31 0|40 0.4|41 0.3|42 2|210 0|220 0|230 -1")
        + G("0 ENDSEC|0 EOF");

    // ezdxf 1.4.2 points of every placed ellipse (generator section P6-97 ellipse_main): (insert path, handle, label, x,
    // y), rounded to 7 decimals; "axes" holds the semi-axes (a, b) of a full ellipse; an arc's start, mid and end run
    // counter-clockwise from +Z.
    private static readonly (string Path, string Handle, string Label, double X, double Y)[] EllipsePoints =
    {
        ("EL1", "EA", "center", 1165.2499075, 2493.7787643),
        ("EL1", "EA", "axes", 640.8002809, 320.4001404),
        ("EL1", "EB", "center", 590.7308546, 1988.8749537),
        ("EL1", "EB", "start", 379.474721, 2246.9105644),
        ("EL1", "EB", "mid", 632.707404, 1741.1029682),
        ("EL1", "EB", "end", 787.0226795, 1819.1681013),
        ("EL1", "EC", "center", 1280.4422863, 1694.2597115),
        ("EL1", "EC", "start", 1019.429504, 1557.9359567),
        ("EL1", "EC", "mid", 1232.6287693, 1493.0100485),
        ("EL1", "EC", "end", 1471.4858322, 1536.0791897),
        ("EL1", "ED", "center", 1650.0575286, 2254.0673326),
        ("EL1", "ED", "start", 1466.6250447, 2405.2770264),
        ("EL1", "ED", "mid", 1388.8599165, 2235.7463643),
        ("EL1", "ED", "end", 1505.3351121, 2079.8401407),
        ("EL1", "EF", "center", 685.8270441, 1524.163522),
        ("EL1", "EF", "start", 328.9616921, 1576.7878305),
        ("EL1", "EF", "mid", 478.2594322, 1114.534631),
        ("EL1", "EF", "end", 1013.326892, 1413.5872106),
        ("EL1", "EG", "center", 625.5384758, 2528.5863854),
        ("EL1", "EG", "start", 781.4230485, 2618.5863854),
        ("EL1", "EG", "mid", 580.5384758, 2606.5286718),
        ("EL1", "EG", "end", 469.6539031, 2438.5863854),
        ("EL2", "EA", "center", 20449.3078463, 3285.9151259),
        ("EL2", "EA", "axes", 815.8525789, 111.8461869),
        ("EL2", "EB", "center", 19526.7162327, 2896.9103516),
        ("EL2", "EB", "start", 19421.6204724, 2975.396605),
        ("EL2", "EB", "mid", 19443.8997905, 2783.2065809),
        ("EL2", "EB", "end", 19661.3354014, 2858.9585953),
        ("EL2", "EC", "center", 20158.9358338, 2914.1839134),
        ("EL2", "EC", "start", 19788.8997624, 2783.916914),
        ("EL2", "EC", "mid", 19998.1243064, 2802.3094202),
        ("EL2", "EC", "end", 20293.643896, 2880.73627),
        ("EL2", "ED", "center", 20876.4879161, 3281.7692901),
        ("EL2", "ED", "start", 20746.7934879, 3313.5503766),
        ("EL2", "ED", "mid", 20568.5142536, 3210.3745943),
        ("EL2", "ED", "end", 20619.2604818, 3160.2916742),
        ("EL2", "EF", "center", 19390.08073, 2687.5524298),
        ("EL2", "EF", "start", 19010.2879879, 2628.7801473),
        ("EL2", "EF", "mid", 18936.8515644, 2433.5666347),
        ("EL2", "EF", "end", 19705.7531464, 2710.3922234),
        ("EL2", "EG", "center", 19851.2902595, 3174.672302),
        ("EL2", "EG", "start", 20076.8164885, 3256.7571364),
        ("EL2", "EG", "mid", 19841.0296552, 3202.8630806),
        ("EL2", "EG", "end", 19625.7640305, 3092.5874676),
        ("EL3", "EA", "center", -15350.7249635, 7909.490332),
        ("EL3", "EA", "axes", 497.4878692, 176.0846956),
        ("EL3", "EB", "center", -14869.8923523, 8277.1858582),
        ("EL3", "EB", "start", -14825.6158008, 8136.584075),
        ("EL3", "EB", "mid", -14731.5389115, 8237.8649676),
        ("EL3", "EB", "end", -14963.4908139, 8431.8052288),
        ("EL3", "EC", "center", -14898.1766235, 7796.353247),
        ("EL3", "EC", "start", -14859.3431984, 7659.8165551),
        ("EL3", "EC", "mid", -14761.1188176, 7819.9869301),
        ("EL3", "EC", "end", -14736.4427067, 7967.4749446),
        ("EL3", "ED", "center", -15350.7249635, 7570.079077),
        ("EL3", "ED", "start", -15200.9336149, 7660.6439415),
        ("EL3", "ED", "mid", -15260.8511276, 7746.4894946),
        ("EL3", "ED", "end", -15387.6035659, 7701.1469547),
        ("EL3", "EF", "center", -14615.333911, 8192.3330445),
        ("EL3", "EF", "start", -14646.6316752, 7965.2992091),
        ("EL3", "EF", "mid", -14303.1415058, 8315.235627),
        ("EL3", "EF", "end", -14539.8689126, 8436.7544494),
        ("EL3", "EG", "center", -15209.3036072, 8277.1858582),
        ("EL3", "EG", "start", -15107.4802307, 8379.0092347),
        ("EL3", "EG", "mid", -15243.2447327, 8311.1269837),
        ("EL3", "EG", "end", -15311.1269837, 8175.3624817),
        ("EL4[0,0]", "EA", "center", 5149.9424682, -19555.0300502),
        ("EL4[0,0]", "EA", "axes", 499.9917678, 310.2551082),
        ("EL4[0,0]", "EB", "center", 4710.9787927, -19848.6469632),
        ("EL4[0,0]", "EB", "start", 4579.7146702, -19497.6894417),
        ("EL4[0,0]", "EB", "mid", 4723.7096194, -20121.6273537),
        ("EL4[0,0]", "EB", "end", 4837.704476, -20102.289129),
        ("EL4[0,0]", "EC", "center", 5176.7534913, -20427.8308116),
        ("EL4[0,0]", "EC", "start", 4983.6487209, -20464.9693724),
        ("EL4[0,0]", "EC", "mid", 5129.4024185, -20616.9619624),
        ("EL4[0,0]", "EC", "end", 5300.5657559, -20667.4625664),
        ("EL4[0,0]", "ED", "center", 5475.1253465, -19995.8884126),
        ("EL4[0,0]", "ED", "start", 5356.200233, -19766.4954183),
        ("EL4[0,0]", "ED", "mid", 5289.908158, -19910.9002128),
        ("EL4[0,0]", "ED", "end", 5361.3533553, -20118.5067162),
        ("EL4[0,0]", "EF", "center", 4746.3839231, -20367.1510391),
        ("EL4[0,0]", "EF", "start", 4498.6043762, -20170.7134367),
        ("EL4[0,0]", "EF", "mid", 4572.3529428, -20708.2432558),
        ("EL4[0,0]", "EF", "end", 4969.5425408, -20611.8444594),
        ("EL4[0,0]", "EG", "center", 4772.166245, -19304.2609828),
        ("EL4[0,0]", "EG", "start", 4888.0773441, -19273.2026974),
        ("EL4[0,0]", "EG", "mid", 4745.7667024, -19205.7365485),
        ("EL4[0,0]", "EG", "end", 4656.2551458, -19335.3192682),
        ("EL4[0,1]", "EA", "center", 8047.7199471, -18778.5729149),
        ("EL4[0,1]", "EA", "axes", 499.9917678, 310.2551082),
        ("EL4[0,1]", "EB", "center", 7608.7562716, -19072.1898279),
        ("EL4[0,1]", "EB", "start", 7477.4921491, -18721.2323064),
        ("EL4[0,1]", "EB", "mid", 7621.4870982, -19345.1702184),
        ("EL4[0,1]", "EB", "end", 7735.4819548, -19325.8319937),
        ("EL4[0,1]", "EC", "center", 8074.5309701, -19651.3736763),
        ("EL4[0,1]", "EC", "start", 7881.4261997, -19688.5122371),
        ("EL4[0,1]", "EC", "mid", 8027.1798974, -19840.5048271),
        ("EL4[0,1]", "EC", "end", 8198.3432348, -19891.0054311),
        ("EL4[0,1]", "ED", "center", 8372.9028253, -19219.4312773),
        ("EL4[0,1]", "ED", "start", 8253.9777119, -18990.0382829),
        ("EL4[0,1]", "ED", "mid", 8187.6856369, -19134.4430775),
        ("EL4[0,1]", "ED", "end", 8259.1308342, -19342.0495809),
        ("EL4[0,1]", "EF", "center", 7644.161402, -19590.6939038),
        ("EL4[0,1]", "EF", "start", 7396.3818551, -19394.2563014),
        ("EL4[0,1]", "EF", "mid", 7470.1304217, -19931.7861205),
        ("EL4[0,1]", "EF", "end", 7867.3200197, -19835.3873241),
        ("EL4[0,1]", "EG", "center", 7669.9437238, -18527.8038475),
        ("EL4[0,1]", "EG", "start", 7785.854823, -18496.7455621),
        ("EL4[0,1]", "EG", "mid", 7643.5441812, -18429.2794132),
        ("EL4[0,1]", "EG", "end", 7554.0326247, -18558.8621329),
        ("EL4[1,0]", "EA", "center", 4632.304378, -17623.1783976),
        ("EL4[1,0]", "EA", "axes", 499.9917678, 310.2551082),
        ("EL4[1,0]", "EB", "center", 4193.3407025, -17916.7953106),
        ("EL4[1,0]", "EB", "start", 4062.07658, -17565.8377891),
        ("EL4[1,0]", "EB", "mid", 4206.0715292, -18189.7757011),
        ("EL4[1,0]", "EB", "end", 4320.0663857, -18170.4374764),
        ("EL4[1,0]", "EC", "center", 4659.1154011, -18495.979159),
        ("EL4[1,0]", "EC", "start", 4466.0106307, -18533.1177198),
        ("EL4[1,0]", "EC", "mid", 4611.7643283, -18685.1103098),
        ("EL4[1,0]", "EC", "end", 4782.9276657, -18735.6109138),
        ("EL4[1,0]", "ED", "center", 4957.4872563, -18064.03676),
        ("EL4[1,0]", "ED", "start", 4838.5621428, -17834.6437657),
        ("EL4[1,0]", "ED", "mid", 4772.2700678, -17979.0485602),
        ("EL4[1,0]", "ED", "end", 4843.7152651, -18186.6550636),
        ("EL4[1,0]", "EF", "center", 4228.7458329, -18435.2993866),
        ("EL4[1,0]", "EF", "start", 3980.966286, -18238.8617841),
        ("EL4[1,0]", "EF", "mid", 4054.7148526, -18776.3916033),
        ("EL4[1,0]", "EF", "end", 4451.9044506, -18679.9928068),
        ("EL4[1,0]", "EG", "center", 4254.5281548, -17372.4093302),
        ("EL4[1,0]", "EG", "start", 4370.4392539, -17341.3510448),
        ("EL4[1,0]", "EG", "mid", 4228.1286122, -17273.8848959),
        ("EL4[1,0]", "EG", "end", 4138.6170556, -17403.4676156),
        ("EL4[1,1]", "EA", "center", 7530.0818569, -16846.7212623),
        ("EL4[1,1]", "EA", "axes", 499.9917678, 310.2551082),
        ("EL4[1,1]", "EB", "center", 7091.1181814, -17140.3381753),
        ("EL4[1,1]", "EB", "start", 6959.8540589, -16789.3806538),
        ("EL4[1,1]", "EB", "mid", 7103.849008, -17413.3185658),
        ("EL4[1,1]", "EB", "end", 7217.8438646, -17393.9803411),
        ("EL4[1,1]", "EC", "center", 7556.8928799, -17719.5220237),
        ("EL4[1,1]", "EC", "start", 7363.7881095, -17756.6605845),
        ("EL4[1,1]", "EC", "mid", 7509.5418072, -17908.6531745),
        ("EL4[1,1]", "EC", "end", 7680.7051446, -17959.1537785),
        ("EL4[1,1]", "ED", "center", 7855.2647351, -17287.5796247),
        ("EL4[1,1]", "ED", "start", 7736.3396217, -17058.1866304),
        ("EL4[1,1]", "ED", "mid", 7670.0475466, -17202.5914249),
        ("EL4[1,1]", "ED", "end", 7741.492744, -17410.1979283),
        ("EL4[1,1]", "EF", "center", 7126.5233118, -17658.8422512),
        ("EL4[1,1]", "EF", "start", 6878.7437649, -17462.4046488),
        ("EL4[1,1]", "EF", "mid", 6952.4923315, -17999.9344679),
        ("EL4[1,1]", "EF", "end", 7349.6819295, -17903.5356715),
        ("EL4[1,1]", "EG", "center", 7152.3056336, -16595.9521949),
        ("EL4[1,1]", "EG", "start", 7268.2167328, -16564.8939095),
        ("EL4[1,1]", "EG", "mid", 7125.906091, -16497.4277606),
        ("EL4[1,1]", "EG", "end", 7036.3945345, -16627.0104803),
        ("EL5", "EA", "center", -7296.9198477, 9262.5482889),
        ("EL5", "EA", "axes", 539.8317257, 197.7699622),
        ("EL5", "EB", "center", -6672.4231443, 9061.0442757),
        ("EL5", "EB", "start", -6770.6287837, 8929.0219759),
        ("EL5", "EB", "mid", -6622.256795, 8908.6791468),
        ("EL5", "EB", "end", -6592.1014127, 9247.3835419),
        ("EL5", "EC", "center", -7119.0115119, 8774.2362739),
        ("EL5", "EC", "start", -7216.9433037, 8649.8461111),
        ("EL5", "EC", "mid", -7013.4547077, 8664.0035065),
        ("EL5", "EC", "end", -6866.6102428, 8737.3142589),
        ("EL5", "ED", "center", -7599.8548715, 9041.7987218),
        ("EL5", "ED", "start", -7426.71277, 8963.427903),
        ("EL5", "ED", "mid", -7387.0176289, 9074.1711618),
        ("EL5", "ED", "end", -7505.5994895, 9160.8405665),
        ("EL5", "EF", "center", -6591.2831444, 8772.5719193),
        ("EL5", "EF", "start", -6813.2053591, 8653.5936693),
        ("EL5", "EF", "mid", -6289.1976297, 8566.4040348),
        ("EL5", "EF", "end", -6326.6235617, 8862.3826908),
        ("EL5", "EG", "center", -6881.5881521, 9372.0908952),
        ("EL5", "EG", "start", -6727.9581426, 9345.0017795),
        ("EL5", "EG", "mid", -6872.2111505, 9425.2705138),
        ("EL5", "EG", "end", -7035.2181616, 9399.1800109),
        ("EL6", "EA", "center", -29833.8746107, -5618.0021531),
        ("EL6", "EA", "axes", 512.6402247, 256.3201124),
        ("EL6", "EB", "center", -30326.9450915, -5980.3300446),
        ("EL6", "EB", "start", -30477.3154555, -5759.9573306),
        ("EL6", "EB", "mid", -30310.7674399, -6180.7201531),
        ("EL6", "EB", "end", -30182.3419327, -6129.2652657),
        ("EL6", "EC", "center", -29797.8175225, -6263.2152082),
        ("EL6", "EC", "start", -30015.3382809, -6353.6601992),
        ("EL6", "EC", "mid", -29849.9548314, -6420.2685079),
        ("EL6", "EC", "end", -29656.5933412, -6402.5985195),
        ("EL6", "ED", "center", -29464.2181676, -5842.8445736),
        ("EL6", "ED", "start", -29599.8627074, -5709.5473819),
        ("EL6", "ED", "mid", -29673.6585307, -5839.2336773),
        ("EL6", "ED", "end", -29591.7034511, -5971.6052258),
        ("EL6", "EF", "center", -30283.5594517, -6357.3150393),
        ("EL6", "EF", "start", -30564.2961404, -6290.4935018),
        ("EL6", "EF", "mid", -30477.5428635, -6669.2985754),
        ("EL6", "EF", "end", -30030.2664505, -6468.2742615),
        ("EL6", "EG", "center", -30261.5736468, -5552.6309585),
        ("EL6", "EG", "start", -30131.0653255, -5491.7739288),
        ("EL6", "EG", "mid", -30292.0021617, -5487.3767978),
        ("EL6", "EG", "end", -30392.0819682, -5613.4879881),
        ("EMS", "EMS", "center", 100.0, 100.0),
        ("EMS", "EMS", "start", 86.4670376, 73.4911147),
        ("EMS", "EMS", "mid", 127.7264836, 89.91447),
        ("EMS", "EMS", "end", 150.1309861, 113.1963256),
    };

    public static void Run(Action<bool, string, string> check, string fixtures)
    {
        void C(bool condition, string name, string detail = "") => check(condition, "ellipse " + name, detail);
        var project = Guid.Parse("6f0c6a52-4d3b-4a8e-9b51-2f6f9d0e7a11");

        // ---------- reader: ENTITIES and BLOCKS, provenance, -Z extrusion, defaults ----------
        try
        {
            var d = Read(Ellipse("E1", "ROOMS", 100, 100, 50, 20, 0.4, 0.3, 2, "67 1|60 1|210 0|220 0|230 -1") + Line("L1"));
            var shapes = Shapes(d.Entities);
            var e = shapes.Count == 1 ? shapes[0] : null;
            C(Handles(d.Entities) == "E1,L1" && d.Warnings.Count == 0 && d.Unsupported.Count == 0 && e is not null && e.Cx == 100 && e.Cy == 100 && e.Ux == 50 && e.Uy == 20 && e.Ratio == 0.4
                && Math.Abs(e.Start - (2 * Math.PI - 2)) <= 1e-12 && Math.Abs(e.End - (2 * Math.PI - 0.3)) <= 1e-12,
                "an ELLIPSE under an exact -Z extrusion keeps its WCS centre and major axis and runs from -end to -start (counter-clockwise from +Z)", State(d) + " " + string.Join(";", shapes));
            var p = d.Entities.Count > 0 ? d.Entities[0].Provenance : null;
            C(p is { SourceFile: "ellipse.dxf", Handle: "E1", Layer: "ROOMS", EntityType: "ELLIPSE", Line: 15, PaperSpace: true, Invisible: true, Reason: null, InsertPath.Count: 0 }, "provenance of the ELLIPSE record", p?.ToString() ?? "null");
            var defaults = Read(G("0 ELLIPSE|5 E2|8 0|10 1|20 2|11 3|21 0"));
            var full = Shapes(defaults.Entities);
            C(full.Count == 1 && full[0].Ratio == 1 && full[0].Full && full[0].Start == 0 && defaults.Warnings.Count == 0, "groups 40, 41 and 42 default to 1, 0 and 2 pi: a full circle", State(defaults) + " " + string.Join(";", full));
            var wrap = Shapes(Read(Ellipse("E3", "0", 0, 0, 10, 0, 0.5, 1, 1)).Entities);
            var nearly = Shapes(Read(Ellipse("E4", "0", 0, 0, 10, 0, 0.5, 0.25, 0.25 + 2 * Math.PI - 1e-12)).Entities);
            var arc = Shapes(Read(Ellipse("E5", "0", 0, 0, 10, 0, 0.5, 5.5, 1)).Entities);
            C(wrap.Count == 1 && wrap[0].Full && nearly.Count == 1 && nearly[0].Full && arc.Count == 1 && !arc[0].Full && arc[0].Start == 5.5 && arc[0].End == 1,
                "equal parameters (or a span within 1e-9 of a turn) are a full ellipse; an arc keeps its parameters, the end may be below the start", string.Join(";", wrap.Concat(nearly).Concat(arc)));
            var blocks = Read(Line("L"), G("0 BLOCK|5 B0|8 0|2 OVAL|70 0|10 0|20 0|30 0") + Ellipse("E6", "0", 1, 2, 30, 40, 0.5, 0, 6.283185307179586) + G("0 ENDBLK|5 B1|8 0"));
            var inBlock = blocks.Blocks.Count == 1 ? Shapes(blocks.Blocks[0].Entities) : new List<Shape>();
            C(inBlock.Count == 1 && inBlock[0] is { Handle: "E6", Type: "ELLIPSE", Full: true, Ux: 30, Uy: 40 } && blocks.Unsupported.Count == 0 && blocks.Warnings.Count == 0, "an ELLIPSE in a BLOCK is read with the block", State(blocks) + " " + string.Join(";", inBlock));
            C(DxfJson.Serialize(d).Contains("\"kind\":\"ellipse\",\"center\":[100,100],\"major_axis\":[50,20],\"ratio\":0.4,\"start_param\":", StringComparison.Ordinal),
                "model JSON: kind ellipse with center, major_axis, ratio, start_param and end_param", DxfJson.Serialize(d));
        }
        catch (Exception error) { C(false, "reader unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- placed through INSERT and MINSERT: ezdxf 1.4.2 within 1e-6 ----------
        try
        {
            var drawing = DxfReader.Parse(new UTF8Encoding(false).GetBytes(EllipseDrawing()), "ellipse-ezdxf.dxf");
            var x = drawing.Explode();
            C(drawing.Warnings.Count == 0 && x.Warnings.Count == 0 && drawing.Unsupported.Count == 0,
                "ezdxf drawing: no reader or explode warning, nothing unsupported", State(drawing) + " explode " + string.Join(",", x.Warnings.Select(w => w.Code)));
            var shapes = Shapes(x.Entities);
            var paths = string.Join(" ", shapes.Where(s => s.Handle == "EA").Select(s => s.Path + ":" + s.Layer + ":" + s.Type));
            C(shapes.Count == 6 * 9 + 1 && paths == "EL1:ROOMS:ELLIPSE EL2:ROOMS:ELLIPSE EL3:ROOMS:ELLIPSE EL4[0,0]:ROOMS:ELLIPSE EL4[0,1]:ROOMS:ELLIPSE EL4[1,0]:ROOMS:ELLIPSE EL4[1,1]:ROOMS:ELLIPSE EL5:ROOMS:ELLIPSE EL6:ROOMS:ELLIPSE"
                && Kinds(x.Entities).Split(',').All(k => k == "ellipse"),
                "every block ellipse is placed once per INSERT and MINSERT cell as an ellipse (never tessellated), on the insert's layer, with its insert path", shapes.Count.ToString(CultureInfo.InvariantCulture) + " " + paths + " kinds " + Kinds(x.Entities));
            var checkedRows = 0;
            foreach (var group in EllipsePoints.GroupBy(r => (r.Path, r.Handle)))
            {
                var (path, handle) = group.Key;
                var found = shapes.Where(s => s.Handle == handle && s.Path == (handle == "EMS" ? "" : path)).ToList();
                var name = "ezdxf: " + path + " " + handle;
                if (found.Count != 1)
                {
                    C(false, name + " equals ezdxf 1.4.2 within 1e-6", "found " + I(found.Count) + " ellipses");
                    continue;
                }
                var shape = found[0];
                var got = new Dictionary<string, (double X, double Y)>(StringComparer.Ordinal) { ["center"] = (shape.Cx, shape.Cy) };
                if (shape.Full) got["axes"] = (shape.A, shape.B);
                else
                {
                    got["start"] = shape.At(shape.Start);
                    got["mid"] = shape.At(shape.Start + shape.Span / 2);
                    got["end"] = shape.At(shape.Start + shape.Span);
                }
                var worst = 0.0;
                foreach (var (_, _, label, ex, ey) in group)
                {
                    worst = got.TryGetValue(label, out var point) ? Math.Max(worst, Math.Max(Math.Abs(point.X - ex), Math.Abs(point.Y - ey))) : double.PositiveInfinity;
                    checkedRows++;
                }
                C(worst <= Eps && got.Count == group.Count(), name + " equals ezdxf 1.4.2 within 1e-6",
                    shape + " " + string.Join(" ", got.Select(kv => kv.Key + "=(" + F(kv.Value.X) + "," + F(kv.Value.Y) + ")")) + " max error " + F(worst));
            }
            C(checkedRows == EllipsePoints.Length && EllipsePoints.Length == 202, "every EllipsePoints row is checked", I(checkedRows));
            // EG's centre is at z 500: under the near +Z insert EL6 that moves it in XY by more than 1e-6 (ezdxf includes it).
            var eg = shapes.Where(s => s.Handle == "EG" && s.Path == "EL6").ToList();
            C(eg.Count == 1 && Math.Abs(eg[0].Cx - EllipsePoints.Single(r => r.Path == "EL6" && r.Handle == "EG" && r.Label == "center").X) <= Eps,
                "a centre z (group 30) moves the ellipse under a near +Z insert like other leaves", string.Join(";", eg));
        }
        catch (Exception error) { C(false, "ezdxf unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- cad-brief regions: a full ellipse is a region of area pi a b, scaled ----------
        try
        {
            var room = Read(Ellipse("R1", "ROOMS", 0, 0, 4000, 0, 0.625, 0, 2 * Math.PI) + G("0 TEXT|5 T1|8 T|10 500|20 200|40 200|1 Dormitorio"));
            var brief = BriefExtract.FromDxf(room, new BriefExtractOptions { RegionLayers = new[] { "ROOMS" } });
            C(brief.Rooms.Count == 1 && brief.Rooms[0].Region is { Handle: "R1", EntityType: "ELLIPSE", Layer: "ROOMS" } && brief.Rooms[0].RegionAreaSquareMetres is { } area && Math.Abs(area - Math.PI * 10) <= 1e-9
                && Math.Abs(brief.Rooms[0].Region!.At.X) <= 1e-9 && Math.Abs(brief.Rooms[0].Region!.At.Y) <= 1e-9,
                "a full ellipse 8 m by 5 m around a label is its region of pi x 4 x 2.5 m2, centred on the ellipse", string.Join(";", brief.Rooms.Select(r => r.Region + " " + r.RegionAreaSquareMetres)) + " " + string.Join(",", brief.Uncertainties.Select(u => u.Code)));
            // A circle drawn as a ratio-1 ellipse and as a closed LWPOLYLINE of two semicircles: the same region area.
            var circle = BriefExtract.FromDxf(Read(Ellipse("R2", "ROOMS", 0, 0, 2000, 0, 1, 0, 0) + G("0 TEXT|5 T2|8 T|10 0|20 0|40 200|1 Cocina")));
            var twin = BriefExtract.FromDxf(Read(G("0 LWPOLYLINE|5 R3|8 ROOMS|90 2|70 1|10 2000|20 0|42 1|10 -2000|20 0|42 1") + G("0 TEXT|5 T2|8 T|10 0|20 0|40 200|1 Cocina")));
            C(circle.Rooms.Count == 1 && twin.Rooms.Count == 1 && circle.Rooms[0].RegionAreaSquareMetres is { } ca && twin.Rooms[0].RegionAreaSquareMetres is { } ta && Math.Abs(ca - ta) <= 1e-9 && Math.Abs(ca - 4 * Math.PI) <= 1e-9,
                "a ratio-1 ellipse and a bulged circle give the same region area (4 pi m2)", string.Join(";", circle.Rooms.Concat(twin.Rooms).Select(r => r.RegionAreaSquareMetres)));
            // Placed by a non-uniform INSERT and by a MINSERT: the area scales by |sx sy|; only with IncludeBlockRegions.
            var placed = Read(G("0 INSERT|5 I1|8 ROOMS|2 OVAL|10 10000|20 0|41 3|42 0.5|50 30") + G("0 TEXT|5 T3|8 T|10 10000|20 0|40 200|1 Cocina")
                + G("0 INSERT|5 I2|8 ROOMS|2 OVAL|10 0|20 20000|41 1|42 2|70 2|71 1|44 6000") + G("0 TEXT|5 T4|8 T|10 0|20 20000|40 200|1 Estudio") + G("0 TEXT|5 T5|8 T|10 6000|20 20000|40 200|1 Bano"),
                G("0 BLOCK|5 B0|8 0|2 OVAL|70 0|10 0|20 0|30 0") + Ellipse("R4", "0", 0, 0, 1000, 1000, 0.5, 0, 0) + G("0 ENDBLK|5 B1|8 0"));
            var withBlocks = BriefExtract.FromDxf(placed, new BriefExtractOptions { IncludeBlockRegions = true });
            var unit = Math.PI * 2e6 * 0.5 * 1e-6;
            var areas = withBlocks.Rooms.Select(r => r.RegionAreaSquareMetres ?? double.NaN).ToArray();
            C(withBlocks.Rooms.Count == 3 && Math.Abs(areas[0] - unit * 1.5) <= 1e-9 && Math.Abs(areas[1] - unit * 2) <= 1e-9 && Math.Abs(areas[2] - unit * 2) <= 1e-9
                && string.Join(" ", withBlocks.Rooms.Select(r => string.Join(">", r.Region?.InsertPath ?? Array.Empty<string>()) + ":" + r.Region?.EntityType)) == "I1:ELLIPSE I2[0,0]:ELLIPSE I2[0,1]:ELLIPSE",
                "a block ellipse placed by a non-uniform INSERT and by MINSERT cells is a region scaled exactly by |sx sy|", string.Join(";", withBlocks.Rooms.Select(r => r.Name + " " + r.RegionAreaSquareMetres + " " + r.Region)));
            var withoutBlocks = BriefExtract.FromDxf(placed);
            C(withoutBlocks.Rooms.Count == 3 && withoutBlocks.Rooms.All(r => r.Region is null), "without IncludeBlockRegions a block ellipse is not a region, like a block polyline", string.Join(";", withoutBlocks.Rooms.Select(r => r.Name + " " + r.Region)));
            // An open elliptical arc on a region layer is reported, not a region; on another layer it is not.
            var open = Read(Ellipse("R5", "ROOMS", 0, 0, 4000, 0, 0.625, 0, 3) + Ellipse("R6", "OTHER", 0, 0, 4000, 0, 0.625, 0, 3) + G("0 TEXT|5 T1|8 T|10 500|20 200|40 200|1 Dormitorio"));
            var openBrief = BriefExtract.FromDxf(open, new BriefExtractOptions { RegionLayers = new[] { "ROOMS" } });
            var report = openBrief.Uncertainties.Where(u => u.Code == "ellipse-open").ToList();
            C(openBrief.Rooms.Count == 1 && openBrief.Rooms[0].Region is null && report.Count == 1 && report[0].Sources.Count == 1 && report[0].Sources[0] is { Handle: "R5", EntityType: "ELLIPSE", Layer: "ROOMS" },
                "an open elliptical arc on a region layer is reported ellipse-open and is not a region", string.Join(",", openBrief.Uncertainties.Select(u => u.Code)) + " " + string.Join(";", report.Select(u => u.Message)));
        }
        catch (Exception error) { C(false, "brief unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- typed warnings: tilted, ratio outside (0, 1], not finite, malformed ----------
        try
        {
            var tilted = Read(Ellipse("X1", "0", 0, 0, 100, 0, 0.5, 0, 1, "210 0.6|220 0|230 0.8") + Ellipse("X2", "0", 0, 0, 100, 0, 0.5, 0, 1, "210 0|220 0|230 0")
                + G("0 ELLIPSE|5 X3|8 0|10 0|20 0|30 0|11 100|21 0|31 50|40 0.5") + Line("L"));
            C(Handles(tilted.Entities) == "L" && Unsupported(tilted) == "X1:ELLIPSE:ocs-non-planar,X2:ELLIPSE:ocs-invalid,X3:ELLIPSE:ellipse-tilted" && Codes(tilted) == "ocs-non-planar,ocs-invalid,ellipse-tilted",
                "a tilted extrusion, a zero extrusion and a major axis out of the extrusion's plane are typed unsupported once each", State(tilted));
            var ratios = Read(Ellipse("Q1", "0", 0, 0, 100, 0, 0, 0, 1) + Ellipse("Q2", "0", 0, 0, 100, 0, -0.5, 0, 1) + Ellipse("Q3", "0", 0, 0, 100, 0, 1.5, 0, 1)
                + Ellipse("Q4", "0", 0, 0, 100, 0, 1.0000001, 0, 1) + Ellipse("Q5", "0", 0, 0, 100, 0, 1, 0, 1) + Line("L"));
            C(Handles(ratios.Entities) == "Q5,L" && Codes(ratios) == "ellipse-ratio-invalid,ellipse-ratio-invalid,ellipse-ratio-invalid,ellipse-ratio-invalid" && ratios.Unsupported.Count == 0
                && ratios.Warnings.Select(w => w.Line).SequenceEqual(new[] { 15, 39, 63, 87 }),
                "a ratio outside (0, 1] skips the ellipse with ellipse-ratio-invalid at its line; ratio 1 is read", State(ratios));
            static string Bad(string code, string value)
            {
                var groups = new List<(string Code, string Value)>
                {
                    ("0", "ELLIPSE"), ("5", "N1"), ("8", "0"), ("10", "0"), ("20", "0"), ("30", "0"), ("11", "100"), ("21", "0"), ("31", "0"), ("40", "0.5"), ("41", "0"), ("42", "1"),
                };
                var k = groups.FindIndex(g => g.Code == code);
                if (k >= 0) groups[k] = (code, value);
                else groups.Add((code, value));
                return string.Concat(groups.Select(g => g.Code + "\n" + g.Value + "\n"));
            }
            var bad = new[] { ("10", "nan"), ("20", "inf"), ("11", "1e999"), ("21", "-Infinity"), ("40", "x"), ("41", "NaN"), ("42", "1e400"), ("230", "nan"), ("67", "x"), ("30", "nan"), ("31", "inf") };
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
                if (got != "L ellipse-non-finite ") misses.Add(code + " " + value + " gave " + got);
            }
            C(misses.Count == 0, "a group that is not a finite number skips that ellipse with ellipse-non-finite (the file is not refused, the next entity is read)", string.Join("; ", misses));
            var malformed = Read(G("0 ELLIPSE|5 M1|8 0|10 0|20 0|40 0.5") + Ellipse("M2", "0", 0, 0, 0, 0, 0.5, 0, 1) + Line("L"));
            C(Handles(malformed.Entities) == "L" && Codes(malformed) == "entity-invalid,entity-invalid" && malformed.Unsupported.Count == 0, "an ELLIPSE without a major axis, or with a zero one, is entity-invalid", State(malformed));
            // A placed copy that overflows is dropped with ellipse-non-finite (counted as explode work), and cad-brief lists it.
            var huge = Read(G("0 INSERT|5 H1|8 ROOMS|2 BIG|10 0|20 0|41 1e200|42 1e200") + Line("L"),
                G("0 BLOCK|5 B0|8 0|2 BIG|70 0|10 0|20 0|30 0") + Ellipse("H2", "0", 0, 0, 1e200, 0, 0.5, 0, 0) + G("0 ENDBLK|5 B1|8 0"));
            var exploded = huge.Explode();
            C(Handles(exploded.Entities) == "L" && string.Join(",", exploded.Warnings.Select(w => w.Code)) == "ellipse-non-finite" && exploded.Warnings[0].Line == 31,
                "a placed ellipse whose axes overflow is dropped with the explode warning ellipse-non-finite at its line", Handles(exploded.Entities) + " " + string.Join(";", exploded.Warnings.Select(w => w.Code + "@" + I(w.Line) + " " + w.Message)));
            var hugeBrief = BriefExtract.FromDxf(huge);
            C(hugeBrief.Uncertainties.Any(u => u.Code == "explode-warning" && u.Message.StartsWith("ellipse-non-finite at line 31", StringComparison.Ordinal)), "cad-brief lists it as explode-warning", string.Join(";", hugeBrief.Uncertainties.Select(u => u.Code + " " + u.Message)));
        }
        catch (Exception error) { C(false, "warnings unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- cad-draft: ellipses are never wall sides; each is reported ----------
        try
        {
            var walls = G("0 LINE|5 W1|8 WALLS|10 0|20 0|11 5000|21 0|0 LINE|5 W2|8 WALLS|10 0|20 200|11 5000|21 200");
            var curves = Ellipse("C1", "WALLS", 2500, 1500, 2000, 0, 0.1, 0, 0) + Ellipse("C2", "WALLS", 2500, -1500, 2000, 0, 0.1, 0, 3.141592653589793) + Ellipse("C3", "WALLS", 0, 0, 10, 0, 0.5, 0, 0, "67 1");
            var options = new CadToBimIrOptions(project);
            var plain = CadToBimIr.FromDxf(Read(walls), options);
            var drawn = CadToBimIr.FromDxf(Read(walls + curves), options);
            var notes = drawn.Uncertainties.Where(u => u.Code == "ellipse-not-wall").ToList();
            C(JsonSerializer.Serialize(drawn.Walls) == JsonSerializer.Serialize(plain.Walls) && plain.Walls.Count == 1 && drawn.Walls.All(w => w.Sources.All(s => s.EntityType == "LINE"))
                && notes.Count == 2 && notes.Select(n => n.Sources.Single().Handle).SequenceEqual(new[] { "C1", "C2" }) && notes.All(n => n.Sources.Single().EntityType == "ELLIPSE")
                && notes[0].At is { } at && Math.Abs(at.X - 2500) <= 1e-9 && Math.Abs(at.Y - 1500) <= 1e-9
                && drawn.Uncertainties.Count == plain.Uncertainties.Count + 2,
                "cad-draft keeps ellipses out of wall pairs and reports each visible one as ellipse-not-wall at its centre", string.Join(";", drawn.Uncertainties.Select(u => u.Code + " " + string.Join(",", u.Sources.Select(s => s.Handle)))));
            var pairs = WallPairDetector.Detect(Read(walls + curves).Explode().Entities, new WallPairOptions(100, 300, 1000));
            C(pairs.Count == 1 && pairs.All(p => p.A.Source.EntityType == "LINE" && p.B.Source.EntityType == "LINE"), "wall-pair detection pairs the two LINEs only", I(pairs.Count));
        }
        catch (Exception error) { C(false, "draft unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- MaxWork: an ellipse costs one unit, like a LINE ----------
        try
        {
            static int Threshold(DxfDrawing d)
            {
                for (var work = 1; work <= 1000; work++)
                {
                    try { d.Explode(new DxfExplodeOptions(MaxWork: work)); return work; }
                    catch (DxfFormatException error) when (error.Code == "explode-limit") { }
                }
                return -1;
            }
            var block = "0 BLOCK|5 B0|8 0|2 CELL|70 0|10 0|20 0|30 0";
            var withLine = Read(G("0 INSERT|5 M1|8 0|2 CELL|10 0|20 0|70 10|71 10|44 100|45 100"), G(block) + Line("K1") + G("0 ENDBLK|5 B1|8 0"));
            var withEllipse = Read(G("0 INSERT|5 M1|8 0|2 CELL|10 0|20 0|70 10|71 10|44 100|45 100"), G(block) + Ellipse("K1", "0", 0, 0, 10, 0, 0.5, 0, 0) + G("0 ENDBLK|5 B1|8 0"));
            var lineWork = Threshold(withLine);
            var ellipseWork = Threshold(withEllipse);
            C(lineWork == 200 && ellipseWork == lineWork, "a MINSERT of 100 cells holding one ellipse needs the same MaxWork (200) as one holding a LINE", I(lineWork) + " / " + I(ellipseWork));
        }
        catch (Exception error) { C(false, "work unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- drawings without a visible ELLIPSE: cad-draft and cad-brief bytes unchanged ----------
        try
        {
            var hidden = Read(Ellipse("HZ1", "WALLS", 0, 0, 3000, 0, 0.5, 0, 0, "67 1") + Ellipse("HZ2", "ROOMS", 0, 0, 3000, 0, 0.5, 0, 2, "60 1"));
            C(Shapes(hidden.Entities).Count == 2, "the paper-space and invisible ellipses are read", State(hidden));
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
            C(misses.Count == 0, "a paper-space and an invisible ellipse added to every fixture leave cad-draft and cad-brief bytes unchanged", string.Join(",", misses));
        }
        catch (Exception error) { C(false, "unchanged unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }
    }
}
