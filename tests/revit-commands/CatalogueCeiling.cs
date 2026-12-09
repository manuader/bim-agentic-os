using Bim.Core;
using Bim.Revit;
using System.Text.Json.Nodes;
// query.ceiling_types and ceiling.create (P9-10) contract oracle: catalogue entry, binding and refusals, the guarded
// client path, command.batch steps and the Autodesk-free readback of runtimes/revit-native/CommandsCeiling.cs. No Revit
// is involved: a passing run is unit-tested evidence only; CommandsExecutorCeiling.cs is compiled, not run.
static class CatalogueCeilingChecks
{
    const string Uid = "60f91daf-3dd7-4283-a86d-24137b73f3da-0001fd0b";
    const string LevelUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000137";
    const string TypeUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000ce1";
    const string CeilingUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-0002f201";
    const string FixturePath = @"C:\Repo\.bim\native-runs\run-1\BIM-Agentic-Test.rvt";
    const string RealPath = @"C:\Projects\Real\Tower.rvt";

    static Action<bool, string, string> check = (_, _, _) => { };
    static void Check(bool condition, string name, string detail = "") => check(condition, name, detail);

    static JsonObject Envelope(JsonNode args, string command = "ceiling.create", string path = FixturePath) => new()
    {
        ["protocol_version"] = 1,
        ["operation_id"] = "op-ceiling",
        ["document"] = new JsonObject { ["path"] = path, ["unique_id"] = Uid },
        ["command"] = command,
        ["args"] = args.DeepClone(),
    };
    static JsonArray Outline(params (double X, double Y)[] points) => new(points.Select(p => (JsonNode?)new JsonArray(p.X, p.Y)).ToArray());
    // 4000 x 3000 mm at 2600 above Level 1.
    static JsonObject Ceiling() => new() { ["level"] = "Level 1", ["type"] = "Compound Ceiling: GWB on Metal Stud", ["boundary"] = Outline((0, 0), (4000, 0), (4000, 3000), (0, 3000)), ["height_offset_mm"] = 2600 };
    static JsonObject With(string member, JsonNode? value) { var args = Ceiling(); if (value is null) args.Remove(member); else args[member] = value; return args; }

    static void Rejects(string name, JsonNode envelope, string code, string field)
    {
        try { RevitCommandProtocol.Parse(envelope.ToJsonString()); Check(false, name, "accepted"); }
        catch (RevitCommandException error) { Check(error.Code == code && error.Field == field, name, error.Code + " at " + error.Field + " (" + error.Detail + ")"); }
    }

    public static void Run(Action<bool, string, string> checker)
    {
        check = checker;
        Check(RevitCommandCatalogue.Ceilings.Select(spec => (spec.Name, spec.Writes)).SequenceEqual(new[] { ("query.ceiling_types", false), ("ceiling.create", true) })
            && RevitCommandCatalogue.Ceilings.All(spec => ReferenceEquals(RevitCommandCatalogue.Find(spec.Name), spec)) && !RevitCommandCatalogue.IsDestructive("ceiling.create"), "the catalogue has the ceiling type query and the additive write ceiling.create");
        Binding();
        ClientPath();
        Readback();
    }

    static void Binding()
    {
        var bound = RevitCommandProtocol.Parse(Envelope(Ceiling()).ToJsonString()).Args as CeilingCreateArgs;
        Check(bound is { Level: "Level 1", Type: "Compound Ceiling: GWB on Metal Stud", Boundary.Count: 4 } && Math.Abs(bound.HeightOffset.Millimetres - 2600) < 1e-6 && Math.Abs(bound.Boundary[2].Y.Millimetres - 3000) < 1e-6, "level, type, outline and height offset bind in millimetres");
        Check(RevitCommandProtocol.Parse(Envelope(With("height_offset_mm", -300)).ToJsonString()).Args is CeilingCreateArgs below && Math.Abs(below.HeightOffset.Millimetres + 300) < 1e-6, "a ceiling below its level binds");
        Check(RevitCommandProtocol.Parse(Envelope(new JsonObject(), "query.ceiling_types").ToJsonString()).Args is EmptyQueryArgs, "query.ceiling_types takes no arguments");
        Rejects("ceiling without a height offset", Envelope(With("height_offset_mm", null)), RevitCommandCodes.ArgsInvalid, "args.height_offset_mm");
        Rejects("ceiling offset beyond Revit's limit", Envelope(With("height_offset_mm", 9_144_001)), RevitCommandCodes.LengthInvalid, "args.height_offset_mm");
        Rejects("ceiling without a type", Envelope(With("type", null)), RevitCommandCodes.ArgsInvalid, "args.type");
        Rejects("ceiling with two vertices", Envelope(With("boundary", Outline((0, 0), (4000, 0)))), RevitCommandCodes.ArgsInvalid, "args.boundary");
        Rejects("bow-tie ceiling outline", Envelope(With("boundary", Outline((0, 0), (2000, 2000), (2000, 0), (0, 2000)))), RevitCommandCodes.BoundarySelfIntersecting, "args.boundary[0]");
        Rejects("ceiling with a slope", Envelope(With("slope", new JsonObject())), RevitCommandCodes.ArgsInvalid, "args.slope");
        JsonObject Batch(JsonObject args) => Envelope(new JsonObject { ["steps"] = new JsonArray(new JsonObject { ["operation_id"] = "s-0", ["command"] = "ceiling.create", ["args"] = args }) }, "command.batch");
        Check(RevitCommandProtocol.Parse(Batch(Ceiling()).ToJsonString()).Args is CommandBatchArgs { Steps: [{ Args: CeilingCreateArgs }] }, "ceiling.create binds as a command.batch step");
        Rejects("a ceiling step is refused under its step", Batch(With("height_offset_mm", 9_144_001)), RevitCommandCodes.LengthInvalid, "args.steps[0].args.height_offset_mm");
    }

    static void ClientPath()
    {
        var policy = new RevitCommandPolicy(new[] { @"C:\Repo\.bim\native-runs" });
        var forwarded = new List<string>();
        string? Transport(string pipe, string line) { forwarded.Add(line); return null; }
        var noLinks = new RevitFileSystemProbe(_ => false, _ => null);
        Check(RevitCommandService.Run("bim-agentic-os-2025-4242", Envelope(Ceiling()).ToJsonString(), policy, Transport, noLinks).Forwarded && forwarded.Count == 1, "ceiling.create on an enabled copy is forwarded");
        var refused = RevitCommandService.Run("bim-agentic-os-2025-4242", Envelope(Ceiling(), path: RealPath).ToJsonString(), policy, Transport, noLinks);
        Check(refused.IsError && !refused.Forwarded && forwarded.Count == 1 && (string?)JsonNode.Parse(refused.Line)!["code"] == RevitCommandCodes.DocumentNotEnabled, "ceiling.create on a real project is document_not_enabled and never forwarded", refused.Line);
        Check(RevitCommandService.Run("bim-agentic-os-2025-4242", Envelope(new JsonObject(), "query.ceiling_types", RealPath).ToJsonString(), policy, Transport, noLinks).Forwarded, "query.ceiling_types is read on a real project");
    }

    static void Readback()
    {
        var args = (CeilingCreateArgs)RevitCommandProtocol.Parse(Envelope(Ceiling()).ToJsonString()).Args;
        var observed = new ObservedCeiling(CeilingUid, LevelUid, TypeUid, 12e6, 2600);
        string? Compare(ObservedCeiling seen) => CommandReadbackCeiling.Ceiling(LevelUid, TypeUid, args, seen);
        Check(Compare(observed) is null, "a ceiling read back as requested matches", Compare(observed) ?? "");
        Check(Compare(observed with { HeightOffsetMm = 0 }) is { } low && low.Contains("height offset", StringComparison.Ordinal) && Compare(observed with { HeightOffsetMm = null }) is not null, "another or an unreadable height offset is a mismatch");
        Check(Compare(observed with { AreaMm2 = 11.9e6 }) is not null && Compare(observed with { AreaMm2 = null }) is not null, "another or an unreadable area is a mismatch");
        Check(Compare(observed with { LevelUid = TypeUid }) is not null && Compare(observed with { TypeUid = LevelUid }) is not null, "another level or type is a mismatch");
        var json = JsonNode.Parse(CommandReadbackCeiling.CeilingJson(observed))!["ceiling"]!;
        Check((string?)json["unique_id"] == CeilingUid && (string?)json["level_unique_id"] == LevelUid && (string?)json["type_unique_id"] == TypeUid && (double?)json["area_mm2"] == 12e6 && (double?)json["height_offset_mm"] == 2600, "ceiling readback JSON", json.ToJsonString());
        var types = JsonNode.Parse(CommandReadbackCeiling.CeilingTypesJson(new[] { new CeilingTypeRow("Compound Ceiling", "Plain", TypeUid, 57), new CeilingTypeRow("Basic Ceiling", "Generic", LevelUid, null) }))!["ceiling_types"]!.AsArray();
        Check(types.Count == 2 && (string?)types[0]!["reference"] == "Basic Ceiling: Generic" && types[0]!["width_mm"] is null && (string?)types[1]!["family"] == "Compound Ceiling" && (string?)types[1]!["name"] == "Plain" && (double?)types[1]!["width_mm"] == 57, "ceiling types readback JSON, sorted by family then name", types.ToJsonString());
    }
}
