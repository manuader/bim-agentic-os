using Bim.Core;
using Bim.Revit;
using System.Text.Json.Nodes;
// room_separator.create and shaft.create (P9-11) contract oracle: catalogue entries, binding and refusals, the guarded
// client path, command.batch steps and the Autodesk-free rules, readback and JSON of
// runtimes/revit-native/CommandsSeparatorShaft.cs. No Revit is involved: a passing run is unit-tested evidence only;
// CommandsExecutorSeparatorShaft.cs is compiled, not run.
static class CatalogueSeparatorShaftChecks
{
    const string Uid = "60f91daf-3dd7-4283-a86d-24137b73f3da-0001fd0b";
    const string LevelUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000137";
    const string TopUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-000002b3";
    const string PlanUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000e11";
    const string ElementUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-0002f30";
    const string FixturePath = @"C:\Repo\.bim\native-runs\run-1\BIM-Agentic-Test.rvt";
    const string RealPath = @"C:\Projects\Real\Tower.rvt";

    static Action<bool, string, string> check = (_, _, _) => { };
    static void Check(bool condition, string name, string detail = "") => check(condition, name, detail);
    static bool Near(double a, double b) => Math.Abs(a - b) <= 1e-6;

    static JsonObject Envelope(JsonNode args, string command, string path = FixturePath) => new()
    {
        ["protocol_version"] = 1,
        ["operation_id"] = "op-separator",
        ["document"] = new JsonObject { ["path"] = path, ["unique_id"] = Uid },
        ["command"] = command,
        ["args"] = args.DeepClone(),
    };
    static JsonArray Points(params (double X, double Y)[] points) => new(points.Select(p => (JsonNode?)new JsonArray(p.X, p.Y)).ToArray());
    static JsonArray Rectangle() => Points((0, 0), (4000, 0), (4000, 3000), (0, 3000));
    static JsonObject Separator(JsonArray points, bool? closed = null)
    {
        var args = new JsonObject { ["level"] = "Level 1", ["points"] = points };
        if (closed is { } flag) args["closed"] = flag;
        return args;
    }
    static JsonObject Shaft() => new() { ["base_level"] = "Level 1", ["top_level"] = "Level 2", ["base_offset_mm"] = -200, ["top_offset_mm"] = 300, ["boundary"] = Rectangle() };
    static JsonObject ShaftWith(string member, JsonNode? value) { var args = Shaft(); if (value is null) args.Remove(member); else args[member] = value; return args; }

    static T? Accepts<T>(string name, string command, JsonObject args) where T : RevitCommandArgs
    {
        try
        {
            var bound = RevitCommandProtocol.Parse(Envelope(args, command).ToJsonString()).Args as T;
            Check(bound is not null, name);
            return bound;
        }
        catch (RevitCommandException error) { Check(false, name, error.Code + " at " + error.Field + " (" + error.Detail + ")"); return null; }
    }
    static void RejectsText(string name, string json, string code, string field, string detail = "")
    {
        try { RevitCommandProtocol.Parse(json); Check(false, name, "accepted"); }
        catch (RevitCommandException error) { Check(error.Code == code && error.Field == field && (error.Detail ?? "").Contains(detail, StringComparison.Ordinal), name, error.Code + " at " + error.Field + " (" + error.Detail + ")"); }
    }
    static void RejectsSeparator(string name, JsonObject args, string code, string field, string detail = "") => RejectsText(name, Envelope(args, "room_separator.create").ToJsonString(), code, field, detail);
    static void RejectsShaft(string name, JsonObject args, string code, string field) => RejectsText(name, Envelope(args, "shaft.create").ToJsonString(), code, field);

    public static void Run(Action<bool, string, string> checker)
    {
        check = checker;
        Check(RevitCommandCatalogue.SeparatorShaft.Select(spec => (spec.Name, spec.ToolName, spec.Writes)).SequenceEqual(new[] { ("room_separator.create", "revit_room_separator_create", true), ("shaft.create", "revit_shaft_create", true) })
            && RevitCommandCatalogue.SeparatorShaft.All(spec => ReferenceEquals(RevitCommandCatalogue.Find(spec.Name), spec) && RevitCommandCatalogue.BatchStepCommands.Contains(spec) && !RevitCommandCatalogue.IsDestructive(spec.Name)),
            "the catalogue has the additive writes and batch steps room_separator.create and shaft.create");
        SeparatorBinding();
        ShaftBinding();
        ClientPath();
        Rules();
        SeparatorReadback();
        ShaftReadback();
    }

    static void SeparatorBinding()
    {
        var open = Accepts<RoomSeparatorCreateArgs>("an open polyline is accepted", "room_separator.create", Separator(Points((0, 0), (2000, 0), (2000, 1500.5))));
        Check(open is { Level: "Level 1", Closed: false, Points.Count: 3 } && Near(open.Points[2].Y.Millimetres, 1500.5), "an open polyline binds its points in millimetres and is not closed by default");
        Check(Accepts<RoomSeparatorCreateArgs>("a single line is accepted", "room_separator.create", Separator(Points((0, 0), (2000, 0)), false)) is { Points.Count: 2, Closed: false }, "a single line binds");
        Check(Accepts<RoomSeparatorCreateArgs>("a loop is accepted", "room_separator.create", Separator(Rectangle(), true)) is { Points.Count: 4, Closed: true }, "a closed loop binds");
        Check(Accepts<RoomSeparatorCreateArgs>("a loop repeating its first point is accepted", "room_separator.create", Separator(Points((0, 0), (4000, 0), (4000, 3000), (0, 0)), true)) is { Points.Count: 3 }, "the repeated first point of a loop is dropped");
        Accepts<RoomSeparatorCreateArgs>("a U shape whose ends are 1.2 mm apart is accepted", "room_separator.create", Separator(Points((0, 0), (0, 1000), (1000, 1000), (1000, -1.2), (0, -1.2))));
        Accepts<RoomSeparatorCreateArgs>("collinear points are accepted", "room_separator.create", Separator(Points((0, 0), (1000, 0), (2000, 0))));

        // 101 points are 100 lines open, 101 lines closed: a zigzag, and a convex loop.
        JsonArray Zigzag(int count) => Points(Enumerable.Range(0, count).Select(i => (i * 100.0, i % 2 * 100.0)).ToArray());
        JsonArray Circle(int count) => Points(Enumerable.Range(0, count).Select(i => (10000 * Math.Cos(2 * Math.PI * i / count), 10000 * Math.Sin(2 * Math.PI * i / count))).ToArray());
        Check(Accepts<RoomSeparatorCreateArgs>("100 open lines are accepted", "room_separator.create", Separator(Zigzag(101))) is { Points.Count: 101 }, "100 open lines bind");
        RejectsSeparator("101 open lines", Separator(Zigzag(102)), RevitCommandCodes.ArgsInvalid, "args.points");
        Check(Accepts<RoomSeparatorCreateArgs>("a loop of 100 lines is accepted", "room_separator.create", Separator(Circle(100), true)) is { Points.Count: 100 }, "a loop of 100 lines binds");
        RejectsSeparator("a loop of 101 lines", Separator(Circle(101), true), RevitCommandCodes.ArgsInvalid, "args.points");

        RejectsSeparator("one point", Separator(Points((0, 0))), RevitCommandCodes.ArgsInvalid, "args.points");
        RejectsSeparator("a loop of two points", Separator(Points((0, 0), (1000, 0)), true), RevitCommandCodes.BoundaryTooFewPoints, "args.points");
        RejectsSeparator("a repeated consecutive point", Separator(Points((0, 0), (1000, 0), (1000, 0), (1000, 500))), RevitCommandCodes.BoundaryEdgeTooShort, "args.points[1]");
        RejectsSeparator("a line under 1.2 mm", Separator(Points((0, 0), (1.1, 0))), RevitCommandCodes.BoundaryEdgeTooShort, "args.points[0]");
        RejectsSeparator("a polyline that crosses itself", Separator(Points((0, 0), (2000, 0), (2000, 1000), (1000, -1000))), RevitCommandCodes.BoundarySelfIntersecting, "args.points[0]");
        RejectsSeparator("a polyline that turns back on itself", Separator(Points((0, 0), (2000, 0), (1000, 0))), RevitCommandCodes.BoundarySelfIntersecting, "args.points[0]");
        RejectsSeparator("a polyline that ends on its first line", Separator(Points((0, 0), (2000, 0), (2000, 1000), (1000, 1000), (1000, 0))), RevitCommandCodes.BoundarySelfIntersecting, "args.points[0]");
        RejectsSeparator("an open polyline back at its first point names closed", Separator(Points((0, 0), (4000, 0), (4000, 3000), (0, 0))), RevitCommandCodes.BoundarySelfIntersecting, "args.points", "closed true");
        RejectsSeparator("a crossed loop", Separator(Points((0, 0), (2000, 2000), (2000, 0), (0, 2000)), true), RevitCommandCodes.BoundarySelfIntersecting, "args.points[0]");
        RejectsSeparator("a coordinate beyond 1e8 mm", Separator(Points((0, 0), (2e8, 0))), RevitCommandCodes.LengthInvalid, "args.points[1][0]");
        RejectsText("a coordinate overflowing to infinity", Envelope(Separator(Points((0, 0), (77, 0))), "room_separator.create").ToJsonString().Replace("[77,", "[1e400,"), RevitCommandCodes.LengthInvalid, "args.points[1][0]");
        Accepts<RoomSeparatorCreateArgs>("a line at Revit's length limit is accepted", "room_separator.create", Separator(Points((0, 0), (9_144_000, 0))));
        // 9899495 mm from end to end; each coordinate alone is under the limit.
        RejectsSeparator("a line over Revit's length limit", Separator(Points((0, 0), (7_000_000, 7_000_000))), RevitCommandCodes.LengthInvalid, "args.points");
        RejectsSeparator("closed as text", new JsonObject { ["level"] = "Level 1", ["points"] = Rectangle(), ["closed"] = "yes" }, RevitCommandCodes.ArgsInvalid, "args.closed");
        RejectsSeparator("an unknown member", new JsonObject { ["level"] = "Level 1", ["points"] = Rectangle(), ["view"] = "Level 1" }, RevitCommandCodes.ArgsInvalid, "args.view");
    }

    static void ShaftBinding()
    {
        var shaft = Accepts<ShaftCreateArgs>("a shaft is accepted", "shaft.create", Shaft());
        Check(shaft is { BaseLevel: "Level 1", TopLevel: "Level 2", Boundary.Count: 4 } && Near(shaft.BaseOffset.Millimetres, -200) && Near(shaft.TopOffset.Millimetres, 300) && Near(shaft.Boundary[2].Y.Millimetres, 3000), "levels, offsets and outline bind in millimetres");
        var plain = ShaftWith("base_offset_mm", null);
        plain.Remove("top_offset_mm");
        Check(Accepts<ShaftCreateArgs>("a shaft without offsets is accepted", "shaft.create", plain) is { BaseOffset.Millimetres: 0, TopOffset.Millimetres: 0 }, "both offsets default to zero");
        RejectsShaft("the same level twice", ShaftWith("top_level", "Level 1"), RevitCommandCodes.LevelsNotDistinct, "args.top_level");
        RejectsShaft("no top level", ShaftWith("top_level", null), RevitCommandCodes.ArgsInvalid, "args.top_level");
        RejectsShaft("a base offset beyond Revit's limit", ShaftWith("base_offset_mm", -9_144_001), RevitCommandCodes.LengthInvalid, "args.base_offset_mm");
        RejectsShaft("a top offset beyond Revit's limit", ShaftWith("top_offset_mm", 9_144_001), RevitCommandCodes.LengthInvalid, "args.top_offset_mm");
        RejectsText("a top offset overflowing to infinity", Envelope(ShaftWith("top_offset_mm", 77), "shaft.create").ToJsonString().Replace(":77", ":1e400"), RevitCommandCodes.LengthInvalid, "args.top_offset_mm");
        RejectsShaft("two vertices", ShaftWith("boundary", Points((0, 0), (1000, 0))), RevitCommandCodes.ArgsInvalid, "args.boundary");
        RejectsShaft("a crossed outline", ShaftWith("boundary", Points((0, 0), (2000, 2000), (2000, 0), (0, 2000))), RevitCommandCodes.BoundarySelfIntersecting, "args.boundary[0]");
        RejectsShaft("a repeated vertex", ShaftWith("boundary", Points((0, 0), (1000, 0), (1000, 0), (0, 1000))), RevitCommandCodes.BoundaryEdgeTooShort, "args.boundary[1]");
        RejectsShaft("a flat outline", ShaftWith("boundary", Points((0, 0), (1000, 0), (2000, 0))), RevitCommandCodes.BoundarySelfIntersecting, "args.boundary[0]");
        RejectsShaft("an outline wider than Revit's limit", ShaftWith("boundary", Points((0, 0), (9_144_001, 0), (0, 1000))), RevitCommandCodes.LengthInvalid, "args.boundary");
        JsonArray Ring(int count) => Points(Enumerable.Range(0, count).Select(i => (50000 * Math.Cos(2 * Math.PI * i / count), 50000 * Math.Sin(2 * Math.PI * i / count))).ToArray());
        Check(Accepts<ShaftCreateArgs>("256 vertices are accepted", "shaft.create", ShaftWith("boundary", Ring(256))) is { Boundary.Count: 256 }, "256 vertices bind");
        RejectsShaft("257 vertices", ShaftWith("boundary", Ring(257)), RevitCommandCodes.ArgsInvalid, "args.boundary");
        RejectsShaft("a host", ShaftWith("host_uid", Uid), RevitCommandCodes.ArgsInvalid, "args.host_uid");
    }

    static void ClientPath()
    {
        var policy = new RevitCommandPolicy(new[] { @"C:\Repo\.bim\native-runs" });
        var forwarded = new List<string>();
        string? Transport(string pipe, string line) { forwarded.Add(line); return null; }
        var noLinks = new RevitFileSystemProbe(_ => false, _ => null);
        foreach (var (command, args) in new[] { ("room_separator.create", Separator(Rectangle(), true)), ("shaft.create", Shaft()) })
        {
            var before = forwarded.Count;
            Check(RevitCommandService.Run("bim-agentic-os-2025-4242", Envelope(args, command).ToJsonString(), policy, Transport, noLinks).Forwarded && forwarded.Count == before + 1, command + " on an enabled copy is forwarded");
            var refused = RevitCommandService.Run("bim-agentic-os-2025-4242", Envelope(args, command, RealPath).ToJsonString(), policy, Transport, noLinks);
            Check(refused.IsError && !refused.Forwarded && forwarded.Count == before + 1 && (string?)JsonNode.Parse(refused.Line)!["code"] == RevitCommandCodes.DocumentNotEnabled, command + " on a real project is document_not_enabled and never forwarded", refused.Line);
        }
        JsonObject Step(string id, string command, JsonObject args) => new() { ["operation_id"] = id, ["command"] = command, ["args"] = args };
        var batch = Accepts<CommandBatchArgs>("both commands are accepted as batch steps", "command.batch", new JsonObject { ["steps"] = new JsonArray(Step("s-0", "room_separator.create", Separator(Rectangle(), true)), Step("s-1", "shaft.create", Shaft())) });
        Check(batch is { Steps: [{ Args: RoomSeparatorCreateArgs }, { Args: ShaftCreateArgs }] }, "both commands bind as command.batch steps");
        RejectsText("a shaft step is refused under its step", Envelope(new JsonObject { ["steps"] = new JsonArray(Step("s-0", "shaft.create", ShaftWith("top_level", "Level 1"))) }, "command.batch").ToJsonString(), RevitCommandCodes.LevelsNotDistinct, "args.steps[0].args.top_level");
    }

    static void Refuses(string name, Action action, string code, string field)
    {
        try { action(); Check(false, name, "accepted"); }
        catch (RevitCommandException error) { Check(error.Code == code && error.Field == field, name, error.Code + " at " + error.Field + " (" + error.Detail + ")"); }
    }

    static void Rules()
    {
        // Only Level 1 floor plans that are no template count; the first by name whatever the document's order.
        var views = new[]
        {
            new PlanViewCandidate("a", "A ceiling", "CeilingPlan", false, LevelUid), new PlanViewCandidate("b", "A template", "FloorPlan", true, LevelUid),
            new PlanViewCandidate("c", "A other", "FloorPlan", false, TopUid), new PlanViewCandidate("d", "Level 1 - furniture", "FloorPlan", false, LevelUid),
            new PlanViewCandidate("e", "Level 1", "FloorPlan", false, LevelUid), new PlanViewCandidate("f", "A area", "AreaPlan", false, LevelUid), new PlanViewCandidate("g", "A", "FloorPlan", false, null),
        };
        int Pick(PlanViewCandidate[] candidates, string level) { try { return CommandRulesSeparatorShaft.PickPlan(candidates, level); } catch (RevitCommandException) { return -1; } }
        Check(Pick(views, LevelUid) == 4 && Pick(views.Reverse().ToArray(), LevelUid) == 2, "room separators are drawn in the level's first floor plan by name, in any document order");
        // A dependent view (P9-15) may be cropped to a part of the level.
        PlanViewCandidate Dependent(string uid, string name) => new(uid, name, "FloorPlan", false, LevelUid, IsDependent: true);
        Check(Pick(new[] { Dependent("a", "A part"), views[3], views[4] }, LevelUid) == 2, "an independent floor plan is picked before a dependent one that is first by name", Pick(new[] { Dependent("a", "A part"), views[3], views[4] }, LevelUid).ToString());
        Check(Pick(new[] { Dependent("b", "B part"), Dependent("a", "A part") }, LevelUid) == 1, "with only dependent floor plans the first by name is picked");
        Refuses("a level without a floor plan", () => CommandRulesSeparatorShaft.PickPlan(views, PlanUid), RevitCommandCodes.ReferenceNotFound, "args.level");

        // Levels at 0 and 4000: from -200 to 4300.
        double Height(double baseOffset, double top, double topOffset) { try { return CommandRulesSeparatorShaft.ShaftHeightMm(LevelUid, 0, baseOffset, TopUid, top, topOffset); } catch (RevitCommandException) { return double.NaN; } }
        Check(Near(Height(-200, 4000, 300), 4500) && Near(Height(0, 4000, 0), 4000) && Near(Height(3998, 4000, 0), 2), "the shaft height counts both levels and both offsets");
        Refuses("two references to one level", () => CommandRulesSeparatorShaft.ShaftHeightMm(LevelUid, 0, 0, LevelUid.ToUpperInvariant(), 0, 500), RevitCommandCodes.LevelsNotDistinct, "args.top_level");
        Refuses("the top level under the base level, whatever the offsets", () => CommandRulesSeparatorShaft.ShaftHeightMm(LevelUid, 4000, 0, TopUid, 0, 9000), RevitCommandCodes.LevelsNotDistinct, "args.top_level");
        Refuses("offsets that leave no height", () => CommandRulesSeparatorShaft.ShaftHeightMm(LevelUid, 0, 3000, TopUid, 4000, -1000), RevitCommandCodes.LengthInvalid, "args.top_offset_mm");
        Refuses("a shaft taller than Revit's limit", () => CommandRulesSeparatorShaft.ShaftHeightMm(LevelUid, 0, -9_000_000, TopUid, 4000, 9_000_000), RevitCommandCodes.LengthInvalid, "args.top_offset_mm");
        Refuses("a level without a readable elevation", () => CommandRulesSeparatorShaft.ShaftHeightMm(LevelUid, 0, 0, TopUid, double.NaN, 0), RevitCommandCodes.LevelsNotDistinct, "args.top_level");
    }

    static Point2 P(double x, double y) => new(Length.FromMillimetres(x), Length.FromMillimetres(y));
    static readonly Point2[] Corners = { P(0, 0), P(4000, 0), P(4000, 3000), P(0, 3000) };
    static ObservedSeparatorLine Line(int n, double x1, double y1, double x2, double y2, double z = 3000) => new(ElementUid + n, "OST_RoomSeparationLines", true, new PlanPoint(x1, y1), z, new PlanPoint(x2, y2), z);

    static void SeparatorReadback()
    {
        var loop = new RoomSeparatorCreateArgs("Level 1", Corners, true);
        var open = new RoomSeparatorCreateArgs("Level 1", Corners, false);
        // Level at 3000. Revit's order shuffled and one line reversed.
        var seen = new[] { Line(3, 0, 3000, 0, 0), Line(1, 4000, 3000, 4000, 0), Line(0, 0, 0, 4000, 0), Line(2, 4000, 3000, 0, 3000) };
        string? Compare(RoomSeparatorCreateArgs args, params ObservedSeparatorLine[] lines) => CommandReadbackSeparatorShaft.Separator(args, 3000, lines);
        ObservedSeparatorLine[] With(ObservedSeparatorLine first) => new[] { first }.Concat(seen.Skip(1)).ToArray();
        Check(Compare(loop, seen) is null, "a loop read back in another order and direction matches", Compare(loop, seen) ?? "");
        Check(Compare(open, seen.Skip(1).ToArray()) is null && Compare(open, seen) is not null && Compare(loop, seen.Skip(1).ToArray()) is not null, "an open polyline has no closing line and a loop needs it");
        Check(Compare(loop, With(Line(3, 0, 3000, 0, 0.01))) is { } moved && moved.Contains("0.01", StringComparison.Ordinal), "a line that Revit moved is a mismatch naming where it is");
        Check(Compare(loop, With(seen[1])) is not null, "a line drawn twice is a mismatch");
        Check(Compare(loop, With(Line(3, 0, 3000, 0, 0, 0))) is { } height && height.Contains("3000", StringComparison.Ordinal), "a line away from the level's height is a mismatch");
        Check(Compare(loop, With(seen[0] with { EndZ = 2999 })) is not null, "a line that is not horizontal is a mismatch");
        Check(Compare(loop, With(seen[0] with { Category = "OST_Lines" })) is { } category && category.Contains("OST_Lines", StringComparison.Ordinal) && Compare(loop, With(seen[0] with { Category = null })) is not null, "a plain model line is a mismatch");
        Check(Compare(loop, With(seen[0] with { Straight = false })) is not null && Compare(loop) is not null, "a curve or no line at all is a mismatch");

        var json = JsonNode.Parse(CommandReadbackSeparatorShaft.SeparatorJson(loop, LevelUid, PlanUid, seen))?["room_separator"];
        Check(json is not null && (string?)json["level_unique_id"] == LevelUid && (string?)json["plan_view_unique_id"] == PlanUid && (bool?)json["closed"] == true && (double?)json["elevation_mm"] == 3000 && (double?)json["length_mm"] == 14000, "room separator readback JSON", json?.ToJsonString() ?? "none");
        Check(json?["lines"] is JsonArray { Count: 4 } lines && string.Join(",", lines.Select(line => ((string)line!["unique_id"]!)[^1])) == "0,1,2,3" && lines[1]!["start"]!.ToJsonString() == "[4000,3000]" && lines[1]!["end"]!.ToJsonString() == "[4000,0]", "the lines are listed in request order as Revit holds them", json?.ToJsonString() ?? "none");
    }

    static void ShaftReadback()
    {
        var args = new ShaftCreateArgs("Level 1", "Level 2", Length.FromMillimetres(-200), Length.FromMillimetres(300), Corners);
        (PlanPoint, PlanPoint)[] edges = { (new(4000, 0), new(4000, 3000)), (new(0, 0), new(4000, 0)), (new(0, 3000), new(4000, 3000)), (new(0, 3000), new(0, 0)) };
        var observed = new ObservedShaft(ElementUid + 9, "OST_ShaftOpening", null, LevelUid, TopUid, -200, 300, 4500, edges);
        string? Compare(ObservedShaft seen) => CommandReadbackSeparatorShaft.Shaft(LevelUid, TopUid, 4500, args, seen);
        Check(Compare(observed) is null, "a shaft read back as requested matches", Compare(observed) ?? "");
        Check(Compare(observed with { BaseOffsetMm = 0 }) is { } ignored && ignored.Contains("base offset", StringComparison.Ordinal) && Compare(observed with { BaseOffsetMm = null }) is not null, "another or an unreadable base offset is a mismatch");
        Check(Compare(observed with { TopOffsetMm = 0 }) is { } low && low.Contains("top offset", StringComparison.Ordinal) && Compare(observed with { TopOffsetMm = null }) is not null, "another or an unreadable top offset is a mismatch");
        Check(Compare(observed with { BaseLevelUid = TopUid }) is not null && Compare(observed with { TopLevelUid = null }) is { } unconnected && unconnected.Contains("top level", StringComparison.Ordinal), "another or no level is a mismatch");
        Check(Compare(observed with { HeightMm = 4000 }) is { } height && height.Contains("4500", StringComparison.Ordinal) && Compare(observed with { HeightMm = null }) is null, "another computed height is a mismatch; a missing one is not");
        Check(Compare(observed with { Category = "OST_FloorOpening" }) is not null && Compare(observed with { HostUid = Uid }) is not null, "a hosted opening or another kind of opening is a mismatch");
        Check(Compare(observed with { Edges = edges[..3] }) is not null && Compare(observed with { Edges = new[] { (new PlanPoint(4000, 0), new PlanPoint(4000, 2900)) }.Concat(edges.Skip(1)).ToArray() }) is not null, "a missing or moved outline edge is a mismatch");
        Check(Compare(observed with { Edges = CommandRulesSeparatorShaft.RectangleEdges(new PlanPoint(4000, 3000), new PlanPoint(0, 0)) }) is null, "a rectangle Revit reports by two corners matches the rectangle requested");
        var json = JsonNode.Parse(CommandReadbackSeparatorShaft.ShaftJson(args, observed))?["shaft"];
        Check(json is not null && (string?)json["unique_id"] == ElementUid + 9 && (string?)json["base_level_unique_id"] == LevelUid && (string?)json["top_level_unique_id"] == TopUid && (double?)json["base_offset_mm"] == -200 && (double?)json["top_offset_mm"] == 300
            && (double?)json["height_mm"] == 4500 && (double?)json["area_mm2"] == 12e6 && json["edges"] is JsonArray { Count: 4 }, "shaft readback JSON", json?.ToJsonString() ?? "none");
    }
}
