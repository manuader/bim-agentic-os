using Bim.Cad;
using System.Globalization;

// P6-121 oracle: the placed-copy point-non-finite path of a POINT whose mapped X-axis direction is not finite while its
// placed location is. P6-120 skips such a copy in DxfExploder (the POINT case of Transform) with point-non-finite, but
// only the source value (a non-finite 50) was pinned. One INSERT cannot reach this path: a single insert maps a unit
// direction to at most max(|sx|, |sy|), so the mapped axis is finite whenever the scales are. Two nested inserts can:
// an outer INSERT scaled (1e300, 1) around an inner INSERT scaled 2e8 and rotated 45 give a composed map whose first
// row is about (1.414e308, -1.414e308), both finite, so a block POINT at the origin lands at the outer insertion
// (100, 0) (every entry times zero), while its X axis at 50 = 315, (cos 315, sin 315), has first component about
// 1e308 + 1e308, which overflows to +infinity. Without the axis check the copy would be kept with the angle of
// (inf, ~0), that is 0. The same block POINT with 50 = 45 (first component about 1e308 - 1e308) and without 50 is
// kept, and a plain INSERT of the block places all three. Preconditions (finite composed entries, finite location,
// infinite axis) are computed independently here. Unit-tested evidence only.
internal static class PointPlacedAxisNonFiniteTests
{
    private const string Message = "POINT placed by an insert has a location or X-axis direction that is not finite; entity skipped";

    private static string F(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    private static string G(string spec) => string.Concat(spec.Split('|').Select(item => { var space = item.IndexOf(' ', StringComparison.Ordinal); return item[..space] + "\n" + item[(space + 1)..] + "\n"; }));
    private static string Doc(string entities, string blocks) =>
        G("0 SECTION|2 HEADER|9 $INSUNITS|70 4|0 ENDSEC")
        + G("0 SECTION|2 BLOCKS") + blocks + G("0 ENDSEC")
        + G("0 SECTION|2 ENTITIES") + entities + G("0 ENDSEC|0 EOF");
    private static string Codes(IEnumerable<DxfWarning> warnings) => string.Join(",", warnings.Select(w => w.Code));
    private static string Keys(IEnumerable<DxfEntity> entities) => string.Join(",", entities.Select(e => string.Join(">", e.Provenance.InsertPath) + ":" + e.Provenance.Handle));

    // 1-based line of the "0" group code that starts the entity whose handle 5 is the given one (independent of the reader).
    private static int EntityLine(string document, string handle)
    {
        var lines = document.Split('\n');
        for (var i = 0; i + 1 < lines.Length; i++)
            if (lines[i] == "5" && lines[i + 1] == handle) return i - 1;
        return -1;
    }

    // The typed AngleDegrees of a point, by reflection ("null" when absent, "missing" without the member).
    private static string Angle(DxfEntity? entity)
    {
        if (entity is not DxfPoint point) return "not a point";
        var property = typeof(DxfPoint).GetProperty("AngleDegrees");
        if (property is null) return "missing";
        return property.GetValue(point) is double value ? F(value) : "null";
    }

    // The full exploded output of a fresh read: every key in order with its location and angle ("R"), then every
    // warning (code, line, message) in order.
    private static string Dump(string document)
    {
        var exploded = DxfReader.Parse(document, "ppa.dxf").Explode();
        var parts = exploded.Entities.Select(e => string.Join(">", e.Provenance.InsertPath) + ":" + e.Provenance.Handle
            + (e is DxfPoint p ? " " + F(p.Location.X) + " " + F(p.Location.Y) + " " + Angle(p) : ""));
        var warnings = exploded.Warnings.Select(w => w.Code + "@" + w.Line.ToString(CultureInfo.InvariantCulture) + "@" + w.Message);
        return string.Join(";", parts) + "|" + string.Join(";", warnings);
    }

    // P6-123: the exploder's angle rule written out here (the direction of the mapped X axis, atan2 in degrees,
    // normalised to [0, 360)). Since P6-124 it is only a consistency check: the expected dumps use the hand-derived
    // literals below.
    private static string Degrees(double x, double y)
    {
        var value = Math.Atan2(y, x) * 180 / Math.PI % 360;
        if (value < 0) value += 360;
        if (value >= 360 || value == 0) value = 0;
        return F(value);
    }

    // P6-124: the expected angles pinned as literals derived by hand, not by the exploder's atan2 rule above.
    // Nested 45 copy. In exact arithmetic the composed map (1e300, 1) o rotate 45 o 2e8 sends the axis (cos 45, sin 45)
    // to (1e300, 1) o 2e8 (cos 90, sin 90) = (0, 2e8), angle 90. In doubles the result hangs on the two math-library
    // values c = Math.Cos(45 pi / 180) and s = Math.Sin(45 pi / 180), which both the exploder and this test take as
    // inputs (the reader's 50 and Affine.Rotate(45) use that same expression); .NET does not promise them correctly
    // rounded, and CI sees two libraries:
    // - Correctly rounded (glibc, Linux): c = 0.7071067811865476 and s = 0.7071067811865475 differ by one ulp (2^-53).
    //   The composed first row is a = 1e300 * (2e8 c) = 1.4142135623730951e308 and -1e300 * (2e8 s) =
    //   -1.414213562373095e308; a c = 1.0000000000000002e308 and the other product -9.999999999999998e307 sit two ulps of
    //   1e308 (ulp 2^971) apart, so the mapped X is exactly 2 * 2^971 = 2^972 (Sterbenz: the sum is exact). The second
    //   row 141421356.2373095 c + 141421356.23730952 s rounds to exactly 2e8. The direction (2^972, 2e8) is in the first
    //   quadrant with slope t = 2e8 * 2^-972 = 5.010420900022432e-285 (exact: a power-of-two scaling well above the
    //   subnormal range), and atan t = t to the last bit for |t| < 1e-8 (t^3 / 3 is far below half an ulp), so the angle
    //   is t * 180 / pi = 2.8707597115542475e-283 degrees (bits 0x05455826BDF4EE85), not 90: the one-ulp cos/sin
    //   residue, times 1e308, dominates 2e8.
    // - Equal values (Windows CRT, c = s = 0.7071067811865476): both first-row terms are fl(a c) with opposite signs, so
    //   the mapped X is exactly 0 and the mapped Y is 2 fl(141421356.23730952 c) = 200000000.00000003 > 0: the axis
    //   points straight up, atan2 gives exactly fl(pi / 2) and fl(pi / 2) * 180 / pi = 90 exactly.
    // Computed with Python IEEE doubles, independent of the product. Any other library pair fails the precondition.
    private const string NestedKeptAngle = "2.8707597115542475E-283";
    private const long NestedKeptAngleBits = 0x05455826BDF4EE85;
    private const string NestedKeptAngleEqualCosSin = "90";
    // Plain copies: the plain INSERT has no scale or rotation (identity linear part), so the placed axis of 50 = 315 is
    // (cos 315, sin 315) = (0.7071067811865474, -0.7071067811865477), whose direction is -45 exactly in doubles, i.e.
    // 315; of 50 = 45 it is 45 exactly.
    private const string PlainSkippedAngle = "315";
    private const string PlainKeptAngle = "45";

    private static string Expected(IEnumerable<string> entities, int line) =>
        string.Join(";", entities) + "|point-non-finite@" + line.ToString(CultureInfo.InvariantCulture) + "@" + Message;

    public static void Run(Action<bool, string, string> check)
    {
        void C(bool condition, string name, string detail = "") => check(condition, "point-placed-axis " + name, detail);

        try
        {
            // ---------- independent preconditions: the composed map of the nested inserts, as written out here ----------
            var r = 45 * Math.PI / 180;
            double ia = 2e8 * Math.Cos(r), ib = 2e8 * Math.Sin(r), ic = -2e8 * Math.Sin(r), id = 2e8 * Math.Cos(r);
            double a = 1e300 * ia, b = ib, c = 1e300 * ic, d = id;
            double locationX = a * 0 + c * 0 + 100, locationY = b * 0 + d * 0 + 0;
            var t = 315 * Math.PI / 180;
            double axisX = a * Math.Cos(t) + c * Math.Sin(t), axisY = b * Math.Cos(t) + d * Math.Sin(t);
            var k = 45 * Math.PI / 180;
            double keptX = a * Math.Cos(k) + c * Math.Sin(k), keptY = b * Math.Cos(k) + d * Math.Sin(k);
            C(double.IsFinite(a) && double.IsFinite(b) && double.IsFinite(c) && double.IsFinite(d) && Math.Abs(a) > 1e308 && Math.Abs(c) > 1e308,
                "precondition: the composed map of (1e300, 1) around (2e8, 45 degrees) has finite entries above 1e308",
                F(a) + " " + F(b) + " " + F(c) + " " + F(d));
            C(locationX == 100 && locationY == 0, "precondition: a block POINT at the origin is placed at the finite (100, 0)", F(locationX) + " " + F(locationY));
            C(double.IsPositiveInfinity(axisX) && double.IsFinite(axisY), "precondition: the mapped X axis of 50 = 315 has an infinite first component", F(axisX) + " " + F(axisY));
            C(double.IsFinite(keptX) && double.IsFinite(keptY), "precondition: the mapped X axis of 50 = 45 is finite", F(keptX) + " " + F(keptY));
            // P6-124: the exact expected angles are the hand-derived literals above. A second independent method checks the
            // nested one: the mapped axis is exactly (2^972, 2e8), and the small-angle closed form (2e8 * 2^-972) * 180 / pi
            // gives the same bits. The exploder's own rule (Degrees, atan2 of the mapped axis) is only a consistency check.
            var c45 = Math.Cos(45 * Math.PI / 180);
            var s45 = Math.Sin(45 * Math.PI / 180);
            var roundedLibrary = c45 == 0.7071067811865476 && s45 == 0.7071067811865475;
            var equalLibrary = c45 == 0.7071067811865476 && s45 == 0.7071067811865476;
            C(roundedLibrary || equalLibrary, "P6-124 precondition: Math.Cos and Math.Sin of 45 degrees are one of the two hand-derived library pairs", F(c45) + " " + F(s45));
            var nestedK = equalLibrary ? NestedKeptAngleEqualCosSin : NestedKeptAngle;
            var plainS = PlainSkippedAngle;
            var plainK = PlainKeptAngle;
            if (roundedLibrary)
            {
                C(keptX == Math.ScaleB(1.0, 972) && keptY == 2e8, "P6-124 precondition (rounded cos/sin): the mapped X axis of 50 = 45 under the nested inserts is exactly (2^972, 2e8)", F(keptX) + " " + F(keptY));
                var smallAngle = Math.ScaleB(2e8, -972) * 180 / Math.PI;
                C(F(smallAngle) == NestedKeptAngle && BitConverter.DoubleToInt64Bits(smallAngle) == NestedKeptAngleBits
                    && BitConverter.DoubleToInt64Bits(double.Parse(NestedKeptAngle, CultureInfo.InvariantCulture)) == NestedKeptAngleBits,
                    "P6-124 precondition (rounded cos/sin): the small-angle closed form (2e8 * 2^-972) * 180 / pi has the bits of the hand-derived literal", F(smallAngle) + " " + NestedKeptAngle);
            }
            if (equalLibrary)
            {
                C(keptX == 0 && keptY == 200000000.00000003, "P6-124 precondition (equal cos/sin): the mapped X axis of 50 = 45 under the nested inserts is exactly (0, 200000000.00000003)", F(keptX) + " " + F(keptY));
                C(Math.PI / 2 * 180 / Math.PI == 90, "P6-124 precondition (equal cos/sin): a straight-up axis, fl(pi / 2) in degrees, is exactly 90", F(Math.PI / 2 * 180 / Math.PI));
            }
            C(Degrees(keptX, keptY) == nestedK && Degrees(Math.Cos(t), Math.Sin(t)) == PlainSkippedAngle && Degrees(Math.Cos(k), Math.Sin(k)) == PlainKeptAngle,
                "P6-124 consistency: the exploder's atan2 rule applied here agrees with the hand-derived literals",
                Degrees(keptX, keptY) + " " + Degrees(Math.Cos(t), Math.Sin(t)) + " " + Degrees(Math.Cos(k), Math.Sin(k)));
            C(double.Parse(nestedK, CultureInfo.InvariantCulture) is >= 0 and < 360 && Math.Abs(double.Parse(plainS, CultureInfo.InvariantCulture) - 315) <= 1e-9 && Math.Abs(double.Parse(plainK, CultureInfo.InvariantCulture) - 45) <= 1e-9,
                "precondition: the expected angles are the nested 45 copy in [0, 360) and the plain 315 and 45 within 1e-9", nestedK + " " + plainS + " " + plainK);

            // ---------- the exploder: only the 315 copy under the nested inserts is skipped, with one exact warning ----------
            var blocks =
                G("0 BLOCK|5 B0|8 0|2 PIN|70 0|10 0|20 0|30 0")
                + G("0 POINT|5 S|8 0|10 0|20 0|50 315")
                + G("0 POINT|5 K|8 0|10 0|20 0|50 45")
                + G("0 POINT|5 N|8 0|10 0|20 0")
                + G("0 ENDBLK|5 B1|8 0")
                + G("0 BLOCK|5 B2|8 0|2 POUT|70 0|10 0|20 0|30 0")
                + G("0 INSERT|5 I1|8 0|2 PIN|10 0|20 0|41 2e8|42 2e8|50 45")
                + G("0 ENDBLK|5 B3|8 0");
            var entities =
                G("0 INSERT|5 O|8 0|2 POUT|10 100|20 0|41 1e300|42 1")
                + G("0 INSERT|5 P|8 0|2 PIN|10 0|20 0")
                + G("0 LINE|5 L|8 0|10 0|20 0|11 10|21 0");
            var document = Doc(entities, blocks);
            var drawing = DxfReader.Parse(document, "ppa.dxf");
            var sourceLine = EntityLine(document, "S");
            var source = drawing.Blocks.SelectMany(block => block.Entities).FirstOrDefault(e => e.Provenance.Handle == "S");
            C(drawing.Warnings.Count == 0 && source is DxfPoint && source.Provenance.Line == sourceLine && sourceLine > 0 && Angle(source) == "315",
                "the block POINT S (50 = 315) is read without warnings at its own line", Codes(drawing.Warnings) + " line " + sourceLine.ToString(CultureInfo.InvariantCulture) + " read " + (source?.Provenance.Line.ToString(CultureInfo.InvariantCulture) ?? "none") + " angle " + Angle(source));

            var x = drawing.Explode();
            C(Keys(x.Entities) == "O>I1:K,O>I1:N,P:S,P:K,P:N,:L",
                "under the nested inserts the 315 copy alone is skipped; its block siblings, the plain insert's three copies and the next entity are kept in order", Keys(x.Entities));
            C(x.Warnings.Count == 1, "exactly one warning", x.Warnings.Count.ToString(CultureInfo.InvariantCulture) + " " + Codes(x.Warnings));
            var warning = x.Warnings.FirstOrDefault();
            C(warning is not null && warning.Code == "point-non-finite" && warning.Line == sourceLine && warning.Message == Message,
                "the warning is point-non-finite at the block POINT's line with the exact message",
                warning is null ? "none" : warning.Code + " " + warning.Line.ToString(CultureInfo.InvariantCulture) + " " + warning.Message);

            var placed = x.Entities.ToDictionary(e => string.Join(">", e.Provenance.InsertPath) + ":" + e.Provenance.Handle);
            var kept = placed.GetValueOrDefault("O>I1:K") as DxfPoint;
            C(kept is not null && kept.Location.X == 100 && kept.Location.Y == 0 && double.TryParse(Angle(kept), NumberStyles.Float, CultureInfo.InvariantCulture, out var keptAngle) && keptAngle >= 0 && keptAngle < 360,
                "the 50 = 45 copy under the nested inserts is placed at (100, 0) with a finite angle in [0, 360)",
                kept is null ? "none" : F(kept.Location.X) + " " + F(kept.Location.Y) + " angle " + Angle(kept));
            C(kept is not null && Angle(kept) == nestedK && kept.AngleDegrees is { } nestedBits
                && BitConverter.DoubleToInt64Bits(nestedBits) == (equalLibrary ? BitConverter.DoubleToInt64Bits(90.0) : NestedKeptAngleBits),
                "P6-124 independent pin: the nested 50 = 45 copy carries exactly the hand-derived angle for this math library (2.8707597115542475E-283 with rounded cos/sin, 90 with equal ones; never 45)",
                kept is null ? "none" : Angle(kept) + " expected " + nestedK);
            C(placed.GetValueOrDefault("P:S") is DxfPoint { AngleDegrees: 315.0 } && placed.GetValueOrDefault("P:K") is DxfPoint { AngleDegrees: 45.0 },
                "P6-124 independent pin: the plain copies carry exactly 315 and 45", Angle(placed.GetValueOrDefault("P:S")) + " " + Angle(placed.GetValueOrDefault("P:K")));
            var bare = placed.GetValueOrDefault("O>I1:N") as DxfPoint;
            C(bare is not null && bare.Location.X == 100 && bare.Location.Y == 0 && Angle(bare) == "null",
                "the copy without 50 under the nested inserts is placed at (100, 0) with no angle", bare is null ? "none" : F(bare.Location.X) + " " + F(bare.Location.Y) + " angle " + Angle(bare));
            var plain = placed.GetValueOrDefault("P:S") as DxfPoint;
            C(plain is not null && plain.Location.X == 0 && plain.Location.Y == 0 && double.TryParse(Angle(plain), NumberStyles.Float, CultureInfo.InvariantCulture, out var plainAngle) && Math.Abs(plainAngle - 315) <= 1e-9,
                "control: a plain INSERT places the same POINT S at (0, 0) with angle 315 (within 1e-9)", plain is null ? "none" : F(plain.Location.X) + " " + F(plain.Location.Y) + " angle " + Angle(plain));
            C(DxfJson.Serialize(drawing with { Entities = drawing.Explode().Entities }) == DxfJson.Serialize(drawing with { Entities = x.Entities }), "the skip is deterministic", "");

            // ---------- P6-122: full-output determinism over fresh reads, and source-line tracking when lines shift ----------
            // Two separate reads of the same text explode to the same full dump (keys, warnings, locations and angles
            // written with "R"), equal to the expected dump built here from the independently computed source line.
            // P6-123: the expected dumps carry the exact "R" angles computed above (no longer masked), and the same-text
            // equality is its own check: only the first dump is compared with the expected one, so a difference that
            // appears only on a repeat read is caught by the same-text checks alone.
            var first = Dump(document);
            var second = Dump(document);
            var expected = Expected(new[] { "O>I1:K 100 0 " + nestedK, "O>I1:N 100 0 null", "P:S 0 0 " + plainS, "P:K 0 0 " + plainK, "P:N 0 0 null", ":L" }, sourceLine);
            C(first == second, "same text: two fresh reads explode to string-identical full dumps (keys, every warning with line and message, locations and angles in round-trip form)", first + " || " + second);
            C(first == expected, "the fresh-read dump has the expected keys, one point-non-finite warning at S's line with the exact message, and the exact expected locations and angles", first + " || " + expected);

            // Shifted: an unrelated block defined before PIN and an unrelated LINE before the INSERTs move S's source line
            // down; the skip and its single warning follow S to its new line, and the new LINE is placed first.
            var padBlock = G("0 BLOCK|5 Q0|8 0|2 PAD|70 0|10 0|20 0|30 0") + G("0 LINE|5 QL|8 0|10 0|20 0|11 1|21 1") + G("0 ENDBLK|5 Q1|8 0");
            var shifted = Doc(G("0 LINE|5 U|8 0|10 5|20 5|11 6|21 6") + entities, padBlock + blocks);
            var shiftedLine = EntityLine(shifted, "S");
            C(shiftedLine > sourceLine, "precondition: the shifted text moves S to a later line", sourceLine.ToString(CultureInfo.InvariantCulture) + " -> " + shiftedLine.ToString(CultureInfo.InvariantCulture));
            var shiftedDump = Dump(shifted);
            var shiftedExpected = Expected(new[] { ":U", "O>I1:K 100 0 " + nestedK, "O>I1:N 100 0 null", "P:S 0 0 " + plainS, "P:K 0 0 " + plainK, "P:N 0 0 null", ":L" }, shiftedLine);
            C(shiftedDump == shiftedExpected, "with lines shifted the skip warning lands on S's own new line and siblings keep their order", shiftedDump + " || " + shiftedExpected);
            C(shiftedDump == Dump(shifted), "same text (shifted): a second fresh read of the shifted text gives the string-identical full dump", shiftedDump);

            // Reordered: S moved after its siblings in PIN and the plain INSERT before the nested one; the warning follows S.
            var reorderedBlocks = blocks.Replace(G("0 POINT|5 S|8 0|10 0|20 0|50 315"), "", StringComparison.Ordinal)
                .Replace(G("0 POINT|5 N|8 0|10 0|20 0"), G("0 POINT|5 N|8 0|10 0|20 0") + G("0 POINT|5 S|8 0|10 0|20 0|50 315"), StringComparison.Ordinal);
            var reordered = Doc(G("0 INSERT|5 P|8 0|2 PIN|10 0|20 0") + G("0 INSERT|5 O|8 0|2 POUT|10 100|20 0|41 1e300|42 1") + G("0 LINE|5 L|8 0|10 0|20 0|11 10|21 0"), reorderedBlocks);
            var reorderedLine = EntityLine(reordered, "S");
            C(reorderedLine > 0 && reorderedLine != sourceLine && reorderedLine != shiftedLine, "precondition: the reordered text puts S on a third line", reorderedLine.ToString(CultureInfo.InvariantCulture));
            var reorderedDump = Dump(reordered);
            var reorderedExpected = Expected(new[] { "P:K 0 0 " + plainK, "P:N 0 0 null", "P:S 0 0 " + plainS, "O>I1:K 100 0 " + nestedK, "O>I1:N 100 0 null", ":L" }, reorderedLine);
            C(reorderedDump == reorderedExpected, "with entities reordered the skip warning lands on S's own line and the kept copies follow the new order", reorderedDump + " || " + reorderedExpected);
            C(Dump(document) == first, "exploding the original text again after the shifted and reordered ones gives the first dump unchanged", Dump(document) + " || " + first);
        }
        catch (Exception error) { C(false, "unexpected", error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }
    }
}
