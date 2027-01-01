using Bim.Cad;
using System.Globalization;
using System.Text.Json;

// P6-120 POINT group 50 oracle. A POINT's 50 (angle of the X axis of the UCS in effect when it was drawn, degrees; it
// orients only the point's display symbol) is read as DxfPoint.AngleDegrees, normalised to [0, 360), null when absent,
// and serialised as the model JSON member "angle_deg" (after "thickness") only when present, so a POINT without 50 keeps
// the P6-115 bytes. A placed copy's angle is the direction of the block's X-axis direction mapped by the insert, exactly
// as a DIMENSION's 50/51 (P6-116/P6-117): a uniform INSERT adds its rotation, a mirror reflects it (180 - a for a mirror
// in x), a non-uniform scale bends it (atan2(sy sin a, sx cos a) + rotation). A 50 that is not a finite number skips
// the POINT with point-non-finite like every other POINT group. The typed member is read by reflection, so this file
// compiles against the model before P6-120. Expected angles are computed independently here. Unit-tested evidence only.
internal static class PointAngleTests
{
    private static string F(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    private static string G(string spec) => string.Concat(spec.Split('|').Select(item => { var space = item.IndexOf(' ', StringComparison.Ordinal); return item[..space] + "\n" + item[(space + 1)..] + "\n"; }));
    private static string Doc(string entities, string blocks = "") =>
        G("0 SECTION|2 HEADER|9 $INSUNITS|70 4|0 ENDSEC")
        + (blocks.Length > 0 ? G("0 SECTION|2 BLOCKS") + blocks + G("0 ENDSEC") : "")
        + G("0 SECTION|2 ENTITIES") + entities + G("0 ENDSEC|0 EOF");
    private static DxfDrawing Read(string entities, string blocks = "") => DxfReader.Parse(Doc(entities, blocks), "pa.dxf");
    private static string Line(string handle) => G("0 LINE|5 " + handle + "|8 0|10 0|20 0|11 10|21 0");
    private static string Codes(IEnumerable<DxfWarning> warnings) => string.Join(",", warnings.Select(w => w.Code));
    private static string Handles(IEnumerable<DxfEntity> entities) => string.Join(",", entities.Select(e => e.Provenance.Handle));

    private static string Json(IReadOnlyList<DxfEntity> entities) =>
        DxfJson.Serialize(new DxfDrawing("p.dxf", 4, DxfUnits.Millimetres, 0.001, Array.Empty<DxfLayer>(), Array.Empty<DxfBlock>(), entities, Array.Empty<DxfProvenance>(), Array.Empty<DxfWarning>()));

    // The typed member, by reflection: "missing" before P6-120, else its value ("null" when absent).
    private static string Typed(DxfEntity? entity)
    {
        if (entity is not DxfPoint point) return "not a point";
        var property = typeof(DxfPoint).GetProperty("AngleDegrees");
        if (property is null) return "missing";
        return property.GetValue(point) is double value ? F(value) : "null";
    }

    private static double? TypedValue(DxfEntity? entity) =>
        entity is DxfPoint point && typeof(DxfPoint).GetProperty("AngleDegrees")?.GetValue(point) is double value ? value : null;

    // The "angle_deg" member of each point of the model JSON, by insert path ("absent" when the member is not written).
    private static Dictionary<string, string> JsonAngles(IReadOnlyList<DxfEntity> entities)
    {
        using var document = JsonDocument.Parse(Json(entities));
        var result = new Dictionary<string, string>();
        foreach (var e in document.RootElement.GetProperty("entities").EnumerateArray())
        {
            if (e.GetProperty("kind").GetString() != "point") continue;
            var path = string.Join(">", e.GetProperty("insert_path").EnumerateArray().Select(p => p.GetString())) + ":" + e.GetProperty("handle").GetString();
            result[path] = e.TryGetProperty("angle_deg", out var angle) ? F(angle.GetDouble()) : "absent";
        }
        return result;
    }

    // Independent: the direction of (sx cos a, sy sin a) rotated by r, in [0, 360).
    private static double Expected(double a, double sx, double sy, double r)
    {
        var t = a * Math.PI / 180;
        var degrees = Math.Atan2(sy * Math.Sin(t), sx * Math.Cos(t)) * 180 / Math.PI + r;
        degrees %= 360;
        if (degrees < 0) degrees += 360;
        return degrees >= 360 ? 0 : degrees;
    }

    private static bool NearAngle(double? actual, double expected)
    {
        if (actual is not { } value || !(value >= 0 && value < 360)) return false;
        var d = Math.Abs(value - expected);
        return Math.Min(d, 360 - d) <= 1e-9;
    }

    public static void Run(Action<bool, string, string> check)
    {
        void C(bool condition, string name, string detail = "") => check(condition, "point-angle " + name, detail);

        // ---------- read: 50 typed and in the model JSON; absent keeps null and the P6-115 bytes ----------
        try
        {
            var d = Read(G("0 POINT|5 A1|8 0|10 4|20 5|50 30") + G("0 POINT|5 A2|8 0|10 4|20 5") + G("0 POINT|5 A3|8 0|10 4|20 5|50 -30") + G("0 POINT|5 A4|8 0|10 4|20 5|50 750") + Line("L"));
            var byHandle = d.Entities.ToDictionary(e => e.Provenance.Handle ?? "-");
            C(Handles(d.Entities) == "A1,A2,A3,A4,L" && d.Warnings.Count == 0, "points with and without 50 are read without warnings", Handles(d.Entities) + " " + Codes(d.Warnings));
            C(Typed(byHandle.GetValueOrDefault("A1")) == "30", "a POINT with 50 = 30 reads AngleDegrees 30", Typed(byHandle.GetValueOrDefault("A1")));
            C(Typed(byHandle.GetValueOrDefault("A2")) == "null", "a POINT without 50 keeps AngleDegrees null", Typed(byHandle.GetValueOrDefault("A2")));
            C(Typed(byHandle.GetValueOrDefault("A3")) == "330" && Typed(byHandle.GetValueOrDefault("A4")) == "30", "50 = -30 and 750 read normalised to [0, 360) as 330 and 30",
                Typed(byHandle.GetValueOrDefault("A3")) + " " + Typed(byHandle.GetValueOrDefault("A4")));
            var with = Json(new[] { byHandle["A1"] });
            var without = Json(new[] { byHandle["A2"] });
            const string withExpected = "{\"type\":\"POINT\",\"handle\":\"A1\",\"layer\":\"0\",\"line\":15,\"paper_space\":false,\"invisible\":false,\"insert_path\":[],\"kind\":\"point\",\"location\":[4,5],\"elevation\":0,\"thickness\":0,\"angle_deg\":30,\"extrusion\":[0,0,1]}";
            const string withoutExpected = "{\"type\":\"POINT\",\"handle\":\"A2\",\"layer\":\"0\",\"line\":27,\"paper_space\":false,\"invisible\":false,\"insert_path\":[],\"kind\":\"point\",\"location\":[4,5],\"elevation\":0,\"thickness\":0,\"extrusion\":[0,0,1]}";
            C(with.Contains(withExpected, StringComparison.Ordinal), "model JSON of a POINT with 50 = 30 carries \"angle_deg\":30 after thickness", with);
            C(without.Contains(withoutExpected, StringComparison.Ordinal) && !without.Contains("angle_deg", StringComparison.Ordinal),
                "model JSON of a POINT without 50 has no angle_deg member (the P6-115 bytes)", without);
        }
        catch (Exception error) { C(false, "read unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- a 50 that is not a finite number: point-non-finite, the POINT alone skipped ----------
        try
        {
            var misses = new List<string>();
            foreach (var value in new[] { "nan", "inf", "1e999", "x", "-" })
            {
                string got;
                try
                {
                    var d = Read(G("0 POINT|5 Q|8 0|10 0|20 0|50 " + value) + Line("L"));
                    got = Handles(d.Entities) + " " + Codes(d.Warnings) + " " + d.Unsupported.Count.ToString(CultureInfo.InvariantCulture);
                }
                catch (DxfFormatException error) { got = "E-" + error.Code; }
                if (got != "L point-non-finite 0") misses.Add("50 " + value + " gave " + got);
            }
            C(misses.Count == 0, "a POINT whose 50 is not a finite number is skipped with point-non-finite (the file is not refused, the next entity is read)", string.Join("; ", misses));
        }
        catch (Exception error) { C(false, "non-finite unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }

        // ---------- placed copies: the block X-axis direction mapped by the insert ----------
        try
        {
            var block = G("0 BLOCK|5 B0|8 0|2 PA|70 0|10 0|20 0|30 0|0 POINT|5 BP|8 0|10 1|20 2|50 30|0 POINT|5 BN|8 0|10 3|20 4|0 ENDBLK|5 B1|8 0");
            var drawing = Read(
                G("0 INSERT|5 R40|8 0|2 PA|10 100|20 0|50 40")
                + G("0 INSERT|5 R350|8 0|2 PA|10 200|20 0|50 350")
                + G("0 INSERT|5 U2|8 0|2 PA|10 300|20 0|41 2|42 2|50 40")
                + G("0 INSERT|5 MX|8 0|2 PA|10 400|20 0|41 -1|42 1")
                + G("0 INSERT|5 MXR|8 0|2 PA|10 500|20 0|41 -1|42 1|50 40")
                + G("0 INSERT|5 NU|8 0|2 PA|10 600|20 0|41 2|42 1")
                + G("0 INSERT|5 NUR|8 0|2 PA|10 700|20 0|41 1|42 3|50 90")
                + G("0 INSERT|5 ZM|8 0|2 PA|10 800|20 0|50 20|210 0|220 0|230 -1")
                + G("0 INSERT|5 MI|8 0|2 PA|10 900|20 0|50 40|70 2|71 1|44 10|45 0"), block);
            var x = drawing.Explode();
            var placed = x.Entities.Where(e => e is DxfPoint).ToDictionary(e => string.Join(">", e.Provenance.InsertPath) + ":" + e.Provenance.Handle);
            var json = JsonAngles(x.Entities);
            string Show(string key) => key + " typed " + Typed(placed.GetValueOrDefault(key)) + " json " + json.GetValueOrDefault(key, "none");
            bool Pinned(string key, double expected) =>
                NearAngle(TypedValue(placed.GetValueOrDefault(key)), expected) && json.TryGetValue(key, out var j) && j != "absent" && NearAngle(double.Parse(j, CultureInfo.InvariantCulture), expected);
            C(x.Warnings.Count == 0 && placed.Count == 20, "every block POINT is placed once per INSERT and MINSERT cell without warnings", placed.Count.ToString(CultureInfo.InvariantCulture) + " " + Codes(x.Warnings));
            C(Pinned("R40:BP", 70), "through a uniform INSERT rotated 40 the placed angle is 70 (typed and angle_deg)", Show("R40:BP"));
            C(Pinned("R350:BP", 20), "through a uniform INSERT rotated 350 the placed angle is 20, normalised to [0, 360)", Show("R350:BP"));
            C(Pinned("U2:BP", 70), "a uniform scale 2 rotated 40 gives 70 too", Show("U2:BP"));
            C(Pinned("MI[0,0]:BP", 70) && Pinned("MI[0,1]:BP", 70), "both cells of a MINSERT rotated 40 give 70", Show("MI[0,0]:BP") + "; " + Show("MI[0,1]:BP"));
            C(Pinned("MX:BP", 150) && Math.Abs(Expected(30, -1, 1, 0) - 150) <= 1e-9, "a mirror in x (-1, 1) reflects the angle: 180 - 30 = 150", Show("MX:BP"));
            C(Pinned("MXR:BP", 190), "a mirror in x (-1, 1) rotated 40 gives 150 + 40 = 190", Show("MXR:BP"));
            C(Pinned("NU:BP", Expected(30, 2, 1, 0)) && !NearAngle(TypedValue(placed.GetValueOrDefault("NU:BP")), 30),
                "a non-uniform scale (2, 1) gives the direction of the mapped X axis, atan2(sin 30, 2 cos 30) = " + F(Expected(30, 2, 1, 0)), Show("NU:BP"));
            C(Pinned("NUR:BP", Expected(30, 1, 3, 90)), "a non-uniform scale (1, 3) rotated 90 gives atan2(3 sin 30, cos 30) + 90 = " + F(Expected(30, 1, 3, 90)), Show("NUR:BP"));
            C(Pinned("ZM:BP", 130), "an exact -Z INSERT rotated 20 places in its OCS (30 + 20 = 50) mirrored in world x: 180 - 50 = 130", Show("ZM:BP"));
            var absent = placed.Keys.Where(k => k.EndsWith(":BN", StringComparison.Ordinal)).ToList();
            C(absent.Count == 10 && absent.All(k => Typed(placed[k]) == "null" && json.GetValueOrDefault(k) == "absent"),
                "a block POINT without 50 keeps AngleDegrees null and no angle_deg member on every placed copy", string.Join("; ", absent.Select(Show)));
            C(DxfJson.Serialize(drawing with { Entities = drawing.Explode().Entities }) == DxfJson.Serialize(drawing with { Entities = drawing.Explode().Entities }), "exploded point angles are deterministic", "");
        }
        catch (Exception error) { C(false, "explode unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }
    }
}
