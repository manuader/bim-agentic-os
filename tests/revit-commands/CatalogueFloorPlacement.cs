using Bim.Core;
using Bim.Revit;
using System.Text.Json.Nodes;
// floor.create height_offset_mm and slope (P9-10) contract oracle: binding and refusals before the pipe, an unchanged
// request without them, and the Autodesk-free expected heights, readback and JSON of
// runtimes/revit-native/CommandsFloorPlacement.cs. Expected values are worked out by hand in the comments. No Revit is
// involved: a passing run is unit-tested evidence only; CommandsExecutorFloorPlacement.cs is compiled, not run.
static class CatalogueFloorPlacementChecks
{
    const string Uid = "60f91daf-3dd7-4283-a86d-24137b73f3da-0001fd0b";
    const string LevelUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000137";
    const string TypeUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000aa1";
    const string FloorUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-0002f101";
    const string FixturePath = @"C:\Repo\.bim\native-runs\run-1\BIM-Agentic-Test.rvt";

    static Action<bool, string, string> check = (_, _, _) => { };
    static void Check(bool condition, string name, string detail = "") => check(condition, name, detail);
    static bool Near(double a, double b, double tolerance = 1e-6) => Math.Abs(a - b) <= tolerance;

    static JsonObject Envelope(JsonNode args) => new()
    {
        ["protocol_version"] = 1,
        ["operation_id"] = "op-floor",
        ["document"] = new JsonObject { ["path"] = FixturePath, ["unique_id"] = Uid },
        ["command"] = "floor.create",
        ["args"] = args.DeepClone(),
    };
    static JsonArray P(double x, double y) => new(x, y);
    // 4000 x 3000 mm.
    static JsonObject Floor() => new() { ["level"] = "Level 1", ["type"] = "Generic 150mm", ["boundary"] = new JsonArray(P(0, 0), P(4000, 0), P(4000, 3000), P(0, 3000)) };
    static JsonObject Arrow(JsonNode slopeDeg, double headX = 1000, double headY = 0) => new() { ["tail"] = P(0, 0), ["head"] = P(headX, headY), ["slope_deg"] = slopeDeg };
    static JsonObject With(JsonObject args, string member, JsonNode? value) { if (value is null) args.Remove(member); else args[member] = value; return args; }
    static JsonObject Sloped(JsonNode slopeDeg, double? offset = null) => With(With(Floor(), "slope", Arrow(slopeDeg)), "height_offset_mm", offset);

    static FloorCreateArgs? Accepts(string name, JsonObject args)
    {
        try
        {
            var parsed = RevitCommandProtocol.Parse(Envelope(args).ToJsonString()).Args as FloorCreateArgs;
            Check(parsed is not null, name);
            return parsed;
        }
        catch (RevitCommandException error) { Check(false, name, error.Code + " at " + error.Field + " (" + error.Detail + ")"); return null; }
    }
    static void RejectsText(string name, string json, string code, string field)
    {
        try { RevitCommandProtocol.Parse(json); Check(false, name, "accepted"); }
        catch (RevitCommandException error) { Check(error.Code == code && error.Field == field, name, error.Code + " at " + error.Field + " (" + error.Detail + ")"); }
    }
    static void Rejects(string name, JsonObject args, string code, string field) => RejectsText(name, Envelope(args).ToJsonString(), code, field);
    static FloorCreateArgs Parsed(JsonObject args) => (FloorCreateArgs)RevitCommandProtocol.Parse(Envelope(args).ToJsonString()).Args;

    public static void Run(Action<bool, string, string> checker)
    {
        check = checker;
        Unchanged();
        Binding();
        Refusals();
        Expected();
        Readback();
        ReadbackJson();
    }

    static void Unchanged()
    {
        var plain = RevitCommandProtocol.Parse(Envelope(Floor()).ToJsonString());
        Check(plain.Args is FloorCreateArgs { HeightOffset: null, Slope: null }, "floor.create without the new arguments binds neither");
        // The canonical text and its SHA-256 written out by hand (sha256sum), so a stored receipt still replays.
        Check(plain.CanonicalJson == """{"args":{"boundary":[[0,0],[4000,0],[4000,3000],[0,3000]],"level":"Level 1","type":"Generic 150mm"},"command":"floor.create","document":{"path":"C:\\Repo\\.bim\\native-runs\\run-1\\BIM-Agentic-Test.rvt","unique_id":"60f91daf-3dd7-4283-a86d-24137b73f3da-0001fd0b"},"operation_id":"op-floor","protocol_version":1}"""
            && plain.RequestSha256 == "8754e43c10359f9c471561148289b69d8355de4b85a04408914d5ad627a0ce4f", "a floor.create request without the new arguments keeps its canonical text and hash", plain.RequestSha256 + " " + plain.CanonicalJson);
        Check(RevitCommandProtocol.Parse(Envelope(With(Floor(), "height_offset_mm", 2400)).ToJsonString()).RequestSha256 != plain.RequestSha256
            && RevitCommandProtocol.Parse(Envelope(Sloped(2)).ToJsonString()).RequestSha256 != RevitCommandProtocol.Parse(Envelope(Sloped(3)).ToJsonString()).RequestSha256, "the offset and the slope are part of the request hash");
    }

    static void Binding()
    {
        Check(Accepts("a floor above its level is accepted", With(Floor(), "height_offset_mm", 2400)) is { Slope: null, HeightOffset: { } up } && Near(up.Millimetres, 2400), "a positive height offset binds in millimetres");
        Check(Accepts("a floor below its level is accepted", With(Floor(), "height_offset_mm", -150.5))?.HeightOffset is { } down && Near(down.Millimetres, -150.5), "a negative height offset binds");
        Check(Accepts("an explicit zero offset is accepted", With(Floor(), "height_offset_mm", 0))?.HeightOffset is { Millimetres: 0 }, "an explicit zero offset binds as zero, not as absent");
        Accepts("an offset at Revit's limit is accepted", With(Floor(), "height_offset_mm", -9_144_000));
        var sloped = Accepts("a sloped floor is accepted", Sloped(2, 100));
        Check(sloped is { HeightOffset: { } offset, Slope: { } slope } && Near(offset.Millimetres, 100) && Near(slope.Slope.Degrees, 2) && Near(slope.Tail.X.Millimetres, 0) && Near(slope.Head.X.Millimetres, 1000), "tail, head, slope and offset bind together");
        Accepts("a slope of 85 degrees is accepted", Sloped(85));
        Accepts("an arrow of 1.2 mm is accepted", With(Floor(), "slope", Arrow(2, 1.2)));
        Accepts("an arrow at Revit's length limit is accepted", With(Floor(), "slope", Arrow(2, 9_144_000)));
    }

    static void Refusals()
    {
        Rejects("offset beyond Revit's limit", With(Floor(), "height_offset_mm", 9_144_001), RevitCommandCodes.LengthInvalid, "args.height_offset_mm");
        Rejects("offset below Revit's limit", With(Floor(), "height_offset_mm", -9_144_001), RevitCommandCodes.LengthInvalid, "args.height_offset_mm");
        RejectsText("offset overflowing to infinity", Envelope(With(Floor(), "height_offset_mm", 77)).ToJsonString().Replace(":77", ":1e400"), RevitCommandCodes.LengthInvalid, "args.height_offset_mm");
        Rejects("offset as text", With(Floor(), "height_offset_mm", "2400"), RevitCommandCodes.ArgsInvalid, "args.height_offset_mm");
        Rejects("zero slope", Sloped(0), RevitCommandCodes.AngleInvalid, "args.slope.slope_deg");
        Rejects("negative slope", Sloped(-2), RevitCommandCodes.AngleInvalid, "args.slope.slope_deg");
        Rejects("slope over 85 degrees", Sloped(85.1), RevitCommandCodes.AngleInvalid, "args.slope.slope_deg");
        RejectsText("slope overflowing to infinity", Envelope(Sloped(77)).ToJsonString().Replace(":77", ":1e400"), RevitCommandCodes.AngleInvalid, "args.slope.slope_deg");
        Rejects("arrow without length", With(Floor(), "slope", Arrow(2, 0)), RevitCommandCodes.CurveTooShort, "args.slope");
        Rejects("arrow under 1.2 mm", With(Floor(), "slope", Arrow(2, 1.1)), RevitCommandCodes.CurveTooShort, "args.slope");
        Rejects("arrow just over Revit's length limit", With(Floor(), "slope", Arrow(2, 9_144_001)), RevitCommandCodes.LengthInvalid, "args.slope");
        // 9899495 mm from tail to head; each coordinate alone is under the limit.
        Rejects("diagonal arrow over Revit's length limit", With(Floor(), "slope", Arrow(2, 7_000_000, 7_000_000)), RevitCommandCodes.LengthInvalid, "args.slope");
        var forwarded = 0;
        string? Transport(string pipe, string line) { forwarded++; return null; }
        var overlong = RevitCommandService.Run("bim-agentic-os-2025-4242", Envelope(With(Floor(), "slope", Arrow(2, 9_144_001))).ToJsonString(), new RevitCommandPolicy(new[] { @"C:\Repo\.bim\native-runs" }), Transport, new RevitFileSystemProbe(_ => false, _ => null));
        Check(overlong.IsError && !overlong.Forwarded && forwarded == 0 && (string?)JsonNode.Parse(overlong.Line)!["code"] == RevitCommandCodes.LengthInvalid, "an overlong slope arrow is refused before the pipe", overlong.Line);
        Rejects("arrow head beyond 1e8 mm", With(Floor(), "slope", Arrow(2, 0, 2e8)), RevitCommandCodes.LengthInvalid, "args.slope.head[1]");
        Rejects("slope without head", With(Floor(), "slope", With(Arrow(2), "head", null)), RevitCommandCodes.ArgsInvalid, "args.slope.head");
        Rejects("slope with an unknown member", With(Floor(), "slope", With(Arrow(2), "rise", 1)), RevitCommandCodes.ArgsInvalid, "args.slope.rise");
        Rejects("slope as a bare number", With(Floor(), "slope", 2), RevitCommandCodes.ArgsInvalid, "args.slope");
        // tan 85 = 11.43: 4000 mm of run on top of a 9100000 mm offset rises 45720 mm, to 9145720 mm.
        Rejects("a slope that leaves Revit's limit on top of the offset", Sloped(85, 9_100_000), RevitCommandCodes.AngleInvalid, "args.slope.slope_deg");
    }

    // 3-4-5 slope: rise 3 over run 4, so the number is 0.75 and the cosine 0.8; the angle is 36.8698976458 degrees.
    static readonly double Degrees345 = Math.Atan2(3, 4) * 180 / Math.PI;

    static void Expected()
    {
        Check(Near(CommandRulesFloorPlacement.SlopeNumber(Angle.FromDegrees(45)), 1, 1e-12) && Near(CommandRulesFloorPlacement.SlopeNumber(Angle.FromDegrees(Degrees345)), 0.75, 1e-12), "the slope number for Floor.Create is rise over run (45 degrees is 1)");
        var args = Parsed(Sloped(Degrees345, 100));
        // 12000000 mm2 in plan over cosine 0.8.
        Check(Near(CommandRulesFloorPlacement.ExpectedAreaMm2(args), 15e6, 1e-3) && Near(CommandRulesFloorPlacement.ExpectedAreaMm2(Parsed(With(Floor(), "height_offset_mm", 100))), 12e6, 1e-3), "a sloped floor's area is its plan area over the cosine, a flat one's is its plan area");
        // Level at 3000, offset 100: 3100 at the tail, +3000 at x 4000 whatever y is, and lower behind the tail.
        Check(Near(CommandRulesFloorPlacement.ExpectedTopMm(args, 3000, 0, 3000), 3100) && Near(CommandRulesFloorPlacement.ExpectedTopMm(args, 3000, 4000, 1234), 6100) && Near(CommandRulesFloorPlacement.ExpectedTopMm(args, 3000, -400, 0), 2800), "the top is at level plus offset under the tail and rises along the arrow");
        // Diagonal arrow (0,0)->(300,400): 500 mm of run at its head and 4000 x 0.6 + 3000 x 0.8 = 4800 at the far corner.
        var diagonal = Parsed(With(Floor(), "slope", Arrow(45, 300, 400)));
        Check(Near(CommandRulesFloorPlacement.ExpectedTopMm(diagonal, 0, 300, 400), 500) && Near(CommandRulesFloorPlacement.ExpectedTopMm(diagonal, 0, 4000, 3000), 4800), "a diagonal arrow measures the run along its direction");
        // Plane through (4000, 0, 6100) with normal (-0.6, 0, 0.8): rises 3 per 4 in x.
        var plane = new PlaneMm(4000, 0, 6100, -0.6, 0, 0.8);
        Check(Near(CommandRulesFloorPlacement.HeightAtMm(plane, 0, 500), 3100) && Near(CommandRulesFloorPlacement.SlopeDegrees(plane), Degrees345) && double.IsNaN(CommandRulesFloorPlacement.HeightAtMm(new PlaneMm(0, 0, 0, 1, 0, 0), 5, 5)), "height and slope of an observed plane; a vertical plane has no height");
    }

    static ObservedFloor Seen(double areaMm2) => new(FloorUid, LevelUid, TypeUid, areaMm2);
    // The top face rising at degrees along +x from topAtTail at x 0.
    static PlaneMm Rising(double degrees, double topAtTail) => new(0, 0, topAtTail, -Math.Sin(degrees * Math.PI / 180), 0, Math.Cos(degrees * Math.PI / 180));
    static ObservedFloorPlacement At(double? offset, params PlaneMm?[] faces) => new(offset, faces);

    static void Readback()
    {
        var raised = Parsed(With(Floor(), "height_offset_mm", 2400));
        // Level at 3000, offset 2400: the flat top face is at 5400.
        string? RaisedTop(ObservedFloor observed, double? offset, params PlaneMm?[] faces) => CommandReadbackFloorPlacement.Placed(LevelUid, TypeUid, 3000, raised, observed, At(offset, faces));
        string? Raised(ObservedFloor observed, double? offset) => RaisedTop(observed, offset, Rising(0, 5400));
        Check(Raised(Seen(12e6), 2400) is null, "a raised floor read back as requested matches");
        Check(Raised(Seen(12e6), 0) is { } ignored && ignored.Contains("height offset", StringComparison.Ordinal), "an offset Revit ignored is a mismatch");
        Check(Raised(Seen(12e6), null) is not null, "an unreadable requested offset is a mismatch");
        Check(Raised(Seen(11.9e6), 2400) is not null && Raised(Seen(12e6) with { LevelUid = TypeUid }, 2400) is not null && Raised(Seen(12e6) with { TypeUid = LevelUid }, 2400) is not null, "area, level and type are still checked with an offset");
        Check(RaisedTop(Seen(12e6), 2400, Rising(0, 3000)) is { } atLevel && atLevel.Contains("3000", StringComparison.Ordinal) && atLevel.Contains("5400", StringComparison.Ordinal), "a top face left at the level where an offset was requested is a mismatch naming both heights, whatever the parameter says");
        Check(RaisedTop(Seen(12e6), 2400, Rising(0, 5400.09)) is null && RaisedTop(Seen(12e6), 2400, Rising(0, 5400.11)) is not null, "the measured top of a raised floor is compared within 0.1 mm");
        Check(RaisedTop(Seen(12e6), 2400, Rising(1, 5400)) is not null, "a tilted top face where a flat raised floor was requested is a mismatch");
        Check(RaisedTop(Seen(12e6), 2400, Rising(0, 5400), Rising(0, 3000)) is not null, "every top face of a raised floor must be at the requested height");
        Check(RaisedTop(Seen(12e6), 2400) is not null && RaisedTop(Seen(12e6), 2400, (PlaneMm?)null) is not null, "a raised floor without a readable, planar top face is a mismatch");
        string? Lowered(double offset, double top) => CommandReadbackFloorPlacement.Placed(LevelUid, TypeUid, 3000, Parsed(With(Floor(), "height_offset_mm", offset)), Seen(12e6), At(offset, Rising(0, top)));
        Check(Lowered(-150, 2850) is null && Lowered(-150, 3150) is not null && Lowered(0, 3000) is null && Lowered(0, 3150) is not null, "a lowered floor's top is below its level and an explicit zero offset is measured at the level");

        var sloped = Parsed(Sloped(Degrees345, 100));
        string? Sloping(ObservedFloor observed, ObservedFloorPlacement placement) => CommandReadbackFloorPlacement.Placed(LevelUid, TypeUid, 3000, sloped, observed, placement);
        Check(Sloping(Seen(15e6), At(100, Rising(Degrees345, 3100))) is null, "a sloped floor read back as requested matches", Sloping(Seen(15e6), At(100, Rising(Degrees345, 3100))) ?? "");
        // Were the number 0.75 taken as radians the floor would rise at 42.97 degrees.
        Check(Sloping(Seen(15e6), At(100, Rising(0.75 * 180 / Math.PI, 3100))) is { } radians && radians.Contains("42.97", StringComparison.Ordinal), "a slope number read as radians is a mismatch naming the observed slope");
        Check(Sloping(Seen(15e6), At(100, Rising(-Degrees345, 3100))) is not null, "a floor falling from tail to head is a mismatch");
        Check(Sloping(Seen(15e6), At(100, Rising(Degrees345, 3000))) is not null, "a sloped floor anchored without its offset is a mismatch");
        Check(Sloping(Seen(15e6), At(100, Rising(0, 3100))) is not null, "a flat floor where a slope was requested is a mismatch");
        Check(Sloping(Seen(15e6), At(100)) is not null && Sloping(Seen(15e6), At(100, (PlaneMm?)null)) is not null, "no top face or a non-planar one is a mismatch");
        Check(Sloping(Seen(15e6), At(100, Rising(Degrees345, 3100), Rising(0, 3100))) is not null, "every top face must lie on the requested plane");
        Check(Sloping(Seen(12e6), At(100, Rising(Degrees345, 3100))) is { } plan && plan.Contains("area", StringComparison.Ordinal), "the plan area where the sloped area is expected is a mismatch");
        Check(Sloping(Seen(15e6) with { AreaMm2 = null }, At(100, Rising(Degrees345, 3100))) is not null && Sloping(Seen(15e6) with { LevelUid = TypeUid }, At(100, Rising(Degrees345, 3100))) is not null && Sloping(Seen(15e6) with { TypeUid = LevelUid }, At(100, Rising(Degrees345, 3100))) is not null, "area, level and type are still checked with a slope");
    }

    static void ReadbackJson()
    {
        var raised = JsonNode.Parse(CommandReadbackFloorPlacement.FloorJson(Parsed(With(Floor(), "height_offset_mm", 2400)), Seen(12e6), At(2400)))!["floor"]!.AsObject();
        Check(string.Join(",", raised.Select(member => member.Key)) == "unique_id,level_unique_id,type_unique_id,area_mm2,height_offset_mm" && (double?)raised["height_offset_mm"] == 2400, "an offset adds height_offset_mm to the floor readback", raised.ToJsonString());
        var sloped = JsonNode.Parse(CommandReadbackFloorPlacement.FloorJson(Parsed(Sloped(Degrees345, 100)), Seen(15e6), At(100, Rising(Degrees345, 3100))))!["floor"]!;
        // 1000 mm of arrow rises 750 mm.
        Check(sloped["slope"] is { } slope && Near((double)slope["slope_deg"]!, Degrees345) && Near((double)slope["top_at_tail_mm"]!, 3100) && Near((double)slope["top_at_head_mm"]!, 3850), "a slope adds the measured angle and top heights", sloped.ToJsonString());
    }
}
