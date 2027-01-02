using Bim.Core;
using Bim.Revit;
using System.Text.Json;
using System.Text.Json.Nodes;
// foundation.create_slab (P9-82) contract oracle: one structural foundation slab on a level from a closed outline, of a
// foundation slab type (FloorType.IsFoundationSlab), optionally offset from its level. Covers the catalogue entry, the
// schema, the typed binder (missing level, too few points, a crossed outline, non-finite and out-of-range numbers, an
// extra member), the guarded client path (fake transport), command.batch steps, and the Autodesk-free type rule,
// readback check and JSON of runtimes/revit-native/CommandsFoundationSlab.cs, plus the add-in source, the playbook
// paragraph and the census entry. No Revit is involved: a passing run is unit-tested evidence only;
// CommandsExecutorFoundationSlab.cs is compiled, never run.
static class CatalogueFoundationSlabChecks
{
    const string Uid = "60f91daf-3dd7-4283-a86d-24137b73f3da-0001fd0b";
    const string LevelUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000b01";
    const string SlabTypeUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000d10";
    const string OtherSlabTypeUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000d11";
    const string FloorTypeUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000d20";
    const string SlabUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000e30";
    const string FixturePath = @"C:\Repo\.bim\native-runs\run-1\BIM-Agentic-Test.rvt";
    const string RealPath = @"C:\Projects\Real\Tower.rvt";
    const string Command = "foundation.create_slab";

    static Action<bool, string, string> check = (_, _, _) => { };
    static void Check(bool condition, string name, string detail = "") => check(condition, name, detail);

    static JsonObject Envelope(string command, JsonNode args, string path = FixturePath) => new()
    {
        ["protocol_version"] = 1,
        ["operation_id"] = "op-foundation-slab",
        ["document"] = new JsonObject { ["path"] = path, ["unique_id"] = Uid },
        ["command"] = command,
        ["args"] = args.DeepClone(),
    };
    static JsonArray Rectangle() => new(new JsonArray(0, 0), new JsonArray(4000, 0), new JsonArray(4000, 3000), new JsonArray(0, 3000));
    static JsonObject Sample() => new() { ["level"] = "Level 1", ["boundary"] = Rectangle() };
    static JsonObject With(JsonObject args, string member, JsonNode? value)
    {
        if (value is null) args.Remove(member); else args[member] = value;
        return args;
    }

    static RevitCommandException? Thrown(Action action)
    {
        try { action(); return null; }
        catch (RevitCommandException error) { return error; }
        catch (Exception error) { return new RevitCommandException("unexpected " + error.GetType().Name, null, error.Message); }
    }
    static void Refuses(string name, Action action, string code, string? field, string detail = "")
    {
        var error = Thrown(action);
        Check(error is not null && error.Code == code && (field is null || error.Field == field) && (error.Detail ?? "").Contains(detail, StringComparison.Ordinal), name, error is null ? "accepted" : error.Code + " at " + error.Field + " (" + error.Detail + ")");
    }
    static RevitCommandArgs Parse(JsonObject args) => RevitCommandProtocol.Parse(Envelope(Command, args).ToJsonString()).Args;
    static void Rejects(string name, JsonObject args, string code, string? field, string detail = "") => Refuses(name, () => Parse(args), code, field, detail);
    static void RejectsText(string name, string envelope, string code, string? field) => Refuses(name, () => RevitCommandProtocol.Parse(envelope), code, field);
    static FoundationSlabCreateArgs? Accepts(string name, JsonObject args)
    {
        FoundationSlabCreateArgs? bound = null;
        var error = Thrown(() => bound = Parse(args) as FoundationSlabCreateArgs);
        Check(bound is not null, name, error is null ? "" : error.Code + " at " + error.Field + " (" + error.Detail + ")");
        return bound;
    }
    static T? Safe<T>(string name, Func<T?> call) where T : class
    {
        try { return call(); }
        catch (Exception error) { Check(false, name, error.GetType().Name + ": " + error.Message); return null; }
    }
    static string? Root() => RevitCommandPolicy.RepositoryRoot(AppContext.BaseDirectory);

    public static void Run(Action<bool, string, string> checker)
    {
        check = checker;
        Contract();
        Binding();
        ClientPath();
        Types();
        Readback();
        Json();
        NativeSource();
        Documents();
        Census();
    }

    static void Contract()
    {
        Check(RevitCommandCatalogue.FoundationSlabs.Select(spec => (spec.Name, spec.ToolName, spec.Writes)).SequenceEqual(new[] { (Command, "revit_foundation_create_slab", true) })
            && RevitCommandCatalogue.FoundationSlabs.All(spec => ReferenceEquals(RevitCommandCatalogue.Find(spec.Name), spec) && RevitCommandCatalogue.BatchStepCommands.Contains(spec) && !RevitCommandCatalogue.IsDestructive(spec.Name) && !RevitCommandCatalogue.WritesFiles(spec.Name)),
            "the catalogue has the additive write and batch step foundation.create_slab");
        var spec = RevitCommandCatalogue.Find(Command);
        string? problem = null;
        try { using var schema = JsonDocument.Parse(spec!.ArgsSchemaJson); RevitCommandSchema.CheckSupported(schema.RootElement); }
        catch (Exception error) when (error is JsonException or InvalidOperationException or NullReferenceException) { problem = error.Message; }
        Check(problem is null && spec is not null && !spec.ArgsSchemaJson.Contains('@'), "foundation.create_slab args schema uses only enforced keywords", problem ?? "");
        var root = spec is null ? null : JsonNode.Parse(spec.ArgsSchemaJson);
        var properties = root?["properties"]?.AsObject();
        Check(properties is not null && properties.Select(member => member.Key).SequenceEqual(new[] { "level", "type", "boundary", "height_offset_mm" })
            && (int?)properties["boundary"]?["minItems"] == 3 && (int?)properties["boundary"]?["maxItems"] == RevitCommandCatalogue.MaxBoundaryPoints
            && root?["required"]?.AsArray().Select(node => (string?)node).SequenceEqual(new[] { "level", "boundary" }) == true
            && ((string?)properties["type"]?["description"] ?? "").Contains("optional", StringComparison.Ordinal),
            "foundation.create_slab takes a level and an outline, an optional foundation slab type and an optional height offset");
        Check(spec is not null && spec.Description.Contains("Structural Foundation: Slab", StringComparison.Ordinal) && spec.Description.Contains("foundation_slab_type_missing", StringComparison.Ordinal)
            && spec.Description.Contains("type_not_foundation_slab", StringComparison.Ordinal) && spec.Description.Contains("height_offset_mm", StringComparison.Ordinal)
            && spec.Description.Contains("read back", StringComparison.Ordinal) && spec.Description.Contains("for example", StringComparison.Ordinal),
            "foundation.create_slab says what is refused, how it is read back, with a worked example");
        var all = RevitCommandCatalogue.All.ToList();
        var attachAt = all.FindIndex(candidate => candidate.Name == "wall.attach");
        Check(attachAt >= 0 && all.Skip(attachAt + 1).SequenceEqual(RevitCommandCatalogue.FoundationSlabs.Concat(RevitCommandCatalogue.Batch)), "All lists foundation.create_slab after wall.attach (P9-81), before command.batch");
        Check(RevitFoundationSlabCodes.TypeMissing == "foundation_slab_type_missing" && RevitFoundationSlabCodes.TypeNotFoundationSlab == "type_not_foundation_slab"
            && RevitFoundationSlabCodes.All.SequenceEqual(new[] { "foundation_slab_type_missing", "type_not_foundation_slab" })
            && RevitFoundationSlabCodes.All.All(code => !RevitCommandCodes.ClientSide.Contains(code) && !RevitCommandCodes.ExecutorReserved.Contains(code) && !RevitWallAttachCodes.All.Contains(code) && !RevitRailingCodes.All.Contains(code)),
            "a document without a foundation slab type and an ordinary floor type have codes of their own, never answered by the client");
        Check(RevitFoundationSlabRules.Command == Command && RevitFoundationSlabRules.OffsetToleranceMm == 0.5, "the foundation slab offset is read back within 0.5 mm");
    }

    static void Binding()
    {
        var bound = Accepts("the sample slab is accepted", Sample());
        Check(bound is { Level: "Level 1", Type: null, HeightOffset: null } && bound.Boundary.Count == 4 && bound.Boundary[2].X.Millimetres == 4000 && bound.Boundary[2].Y.Millimetres == 3000,
            "level and outline bind as given, no type and no offset", bound?.ToString() ?? "");
        var typed = Accepts("a type and an offset", With(With(Sample(), "type", "Foundation Slab: 300mm"), "height_offset_mm", -300));
        Check(typed is { Type: "Foundation Slab: 300mm", HeightOffset: { } offset } && Math.Abs(offset.Millimetres + 300) < 1e-9, "type and a negative height offset bind", typed?.ToString() ?? "");
        var closed = Accepts("a repeated first vertex is dropped", With(Sample(), "boundary", new JsonArray(new JsonArray(0, 0), new JsonArray(4000, 0), new JsonArray(4000, 3000), new JsonArray(0, 3000), new JsonArray(0, 0))));
        Check(closed?.Boundary.Count == 4, "a closed outline binds as four vertices");
        Rejects("a missing level", With(Sample(), "level", null), RevitCommandCodes.ArgsInvalid, null);
        Rejects("a missing boundary", With(Sample(), "boundary", null), RevitCommandCodes.ArgsInvalid, null);
        Rejects("a blank type", With(Sample(), "type", ""), RevitCommandCodes.ArgsInvalid, null);
        Rejects("two points", With(Sample(), "boundary", new JsonArray(new JsonArray(0, 0), new JsonArray(4000, 0))), RevitCommandCodes.ArgsInvalid, "args.boundary", "at least 3 items");
        Rejects("three points, two the same", With(Sample(), "boundary", new JsonArray(new JsonArray(0, 0), new JsonArray(4000, 0), new JsonArray(0, 0))), RevitCommandCodes.BoundaryTooFewPoints, "args.boundary");
        Rejects("a crossed (bow-tie) outline", With(Sample(), "boundary", new JsonArray(new JsonArray(0, 0), new JsonArray(4000, 3000), new JsonArray(4000, 0), new JsonArray(0, 3000))), RevitCommandCodes.BoundarySelfIntersecting, "args.boundary[0]", "edges 0 and 2");
        RejectsText("an overflowing coordinate", Envelope(Command, Sample()).ToJsonString().Replace("[4000,0]", "[1e400,0]"), RevitCommandCodes.LengthInvalid, "args.boundary[1][0]");
        Rejects("a coordinate given as text", With(Sample(), "boundary", JsonNode.Parse("""[[0,0],["4000",0],[4000,3000]]""")), RevitCommandCodes.ArgsInvalid, null);
        RejectsText("an overflowing offset", Envelope(Command, With(Sample(), "height_offset_mm", 77)).ToJsonString().Replace(":77", ":1e400"), RevitCommandCodes.LengthInvalid, "args.height_offset_mm");
        Rejects("an offset beyond Revit's limit", With(Sample(), "height_offset_mm", 9144001), RevitCommandCodes.LengthInvalid, "args.height_offset_mm", "9144000");
        Rejects("a slope (foundation slabs are flat)", With(Sample(), "slope", new JsonObject { ["tail"] = new JsonArray(0, 0), ["head"] = new JsonArray(1000, 0), ["slope_deg"] = 5 }), RevitCommandCodes.ArgsInvalid, null);
        Rejects("an extra member", With(Sample(), "structural", true), RevitCommandCodes.ArgsInvalid, null);
    }

    static void ClientPath()
    {
        var policy = new RevitCommandPolicy(new[] { @"C:\Repo\.bim\native-runs" });
        var forwarded = new List<string>();
        string? Transport(string pipe, string line) { forwarded.Add(line); return null; }
        var noLinks = new RevitFileSystemProbe(_ => false, _ => null);
        Check(RevitCommandService.Run("bim-agentic-os-2025-4242", Envelope(Command, Sample()).ToJsonString(), policy, Transport, noLinks).Forwarded && forwarded.Count == 1, "foundation.create_slab on an enabled copy is forwarded");
        var refused = RevitCommandService.Run("bim-agentic-os-2025-4242", Envelope(Command, Sample(), RealPath).ToJsonString(), policy, Transport, noLinks);
        Check(refused.IsError && !refused.Forwarded && forwarded.Count == 1 && (string?)JsonNode.Parse(refused.Line)!["code"] == RevitCommandCodes.DocumentNotEnabled, "foundation.create_slab on a real project is document_not_enabled and never forwarded", refused.Line);
        var crossed = RevitCommandService.Run("bim-agentic-os-2025-4242", Envelope(Command, With(Sample(), "boundary", new JsonArray(new JsonArray(0, 0), new JsonArray(4000, 3000), new JsonArray(4000, 0), new JsonArray(0, 3000)))).ToJsonString(), policy, Transport, noLinks);
        Check(crossed.IsError && !crossed.Forwarded && forwarded.Count == 1 && (string?)JsonNode.Parse(crossed.Line)!["code"] == RevitCommandCodes.BoundarySelfIntersecting,
            "a crossed outline is refused before the pipe", crossed.Line);
        JsonObject Batch(JsonObject args) => new() { ["steps"] = new JsonArray(new JsonObject { ["operation_id"] = "s-0", ["command"] = Command, ["args"] = args }) };
        Check(Safe("batch step", () => RevitCommandProtocol.Parse(Envelope("command.batch", Batch(Sample())).ToJsonString()).Args as CommandBatchArgs) is { Steps: [{ Args: FoundationSlabCreateArgs { Level: "Level 1" } }] }, "foundation.create_slab binds as a command.batch step");
        Refuses("two points are refused under its step", () => RevitCommandProtocol.Parse(Envelope("command.batch", Batch(With(Sample(), "boundary", new JsonArray(new JsonArray(0, 0), new JsonArray(4000, 0))))).ToJsonString()),
            RevitCommandCodes.ArgsInvalid, "args.steps[0].args.boundary");
    }

    static readonly CommandCandidate[] Slabs = { new(SlabTypeUid, "Foundation Slab 300mm"), new(OtherSlabTypeUid, "Foundation Slab 250mm") };
    static readonly CommandCandidate[] Floors = { new(FloorTypeUid, "Generic 150mm") };

    static int? Picked(string? reference, CommandCandidate[] slabs, CommandCandidate[] floors)
    {
        try { return CommandRulesFoundationSlab.PickType(reference, slabs, floors); }
        catch (RevitCommandException) { return null; }
    }

    static void Types()
    {
        Check(Picked(null, Slabs, Floors) == 1, "without a type the first foundation slab type by name is used (250mm before 300mm)");
        Check(Picked("Foundation Slab 300mm", Slabs, Floors) == 0 && Picked(SlabTypeUid.ToUpperInvariant(), Slabs, Floors) == 0, "a foundation slab type by name or UniqueId is used");
        Refuses("no foundation slab type", () => CommandRulesFoundationSlab.PickType(null, Array.Empty<CommandCandidate>(), Floors), RevitFoundationSlabCodes.TypeMissing, "args.type", "this document has no foundation slab type");
        Refuses("no foundation slab type for a named one", () => CommandRulesFoundationSlab.PickType("Foundation Slab 300mm", Array.Empty<CommandCandidate>(), Floors), RevitFoundationSlabCodes.TypeMissing, "args.type");
        Refuses("an ordinary floor type", () => CommandRulesFoundationSlab.PickType("Generic 150mm", Slabs, Floors), RevitFoundationSlabCodes.TypeNotFoundationSlab, "args.type", "'Generic 150mm' is a floor type, not a foundation slab type; foundation slab types: Foundation Slab 250mm, Foundation Slab 300mm");
        Refuses("an ordinary floor type by UniqueId", () => CommandRulesFoundationSlab.PickType(FloorTypeUid, Slabs, Floors), RevitFoundationSlabCodes.TypeNotFoundationSlab, "args.type");
        Refuses("an ordinary floor type with no foundation slab type", () => CommandRulesFoundationSlab.PickType("Generic 150mm", Array.Empty<CommandCandidate>(), Floors), RevitFoundationSlabCodes.TypeNotFoundationSlab, "args.type", "the document has no foundation slab type");
        Refuses("an unknown type", () => CommandRulesFoundationSlab.PickType("Platea 400", Slabs, Floors), RevitCommandCodes.ReferenceNotFound, "args.type", "no foundation slab type named Platea 400; foundation slab types: Foundation Slab 250mm, Foundation Slab 300mm");
        Refuses("two foundation slab types of one name", () => CommandRulesFoundationSlab.PickType("Twin", new CommandCandidate[] { new(SlabTypeUid, "Twin"), new(OtherSlabTypeUid, "Twin") }, Floors), RevitCommandCodes.ReferenceNotFound, "args.type", "pass the UniqueId");
    }

    // The readback check runs in a lambda: an unexpected exception is a failed check, not a crash of the whole run.
    static (bool Threw, string? Mismatch) Read(Func<string?> readback)
    {
        try { return (false, readback()); }
        catch (Exception error) { return (true, error.GetType().Name + ": " + error.Message); }
    }
    static void Matches(string name, Func<string?> readback) { var (threw, mismatch) = Read(readback); Check(!threw && mismatch is null, name, mismatch ?? ""); }
    static void Differs(string name, Func<string?> readback, string text) { var (threw, mismatch) = Read(readback); Check(!threw && mismatch is not null && mismatch.Contains(text, StringComparison.Ordinal), name, mismatch ?? "matched"); }
    static ObservedFoundationSlab Slab(string level = LevelUid, string type = SlabTypeUid, bool? isSlab = true, double? area = 12e6, double? offset = 0) =>
        new(SlabUid, level, type, "Foundation Slab 300mm", isSlab, area, offset);

    static void Readback()
    {
        Matches("the slab as asked matches", () => CommandReadbackFoundationSlab.Slab(LevelUid, SlabTypeUid, 12e6, null, Slab()));
        Matches("the area within 1 mm2 matches", () => CommandReadbackFoundationSlab.Slab(LevelUid, SlabTypeUid, 12e6, null, Slab(area: 12e6 + 0.9)));
        Matches("an offset within 0.5 mm matches", () => CommandReadbackFoundationSlab.Slab(LevelUid, SlabTypeUid, 12e6, -300, Slab(offset: -300.4)));
        Matches("no offset asked: the offset is not compared", () => CommandReadbackFoundationSlab.Slab(LevelUid, SlabTypeUid, 12e6, null, Slab(offset: null)));
        Differs("another level is a mismatch", () => CommandReadbackFoundationSlab.Slab(LevelUid, SlabTypeUid, 12e6, null, Slab(level: Uid)), "foundation slab level is " + Uid + ", expected " + LevelUid);
        Differs("another type is a mismatch", () => CommandReadbackFoundationSlab.Slab(LevelUid, SlabTypeUid, 12e6, null, Slab(type: FloorTypeUid)), "foundation slab type is " + FloorTypeUid + ", expected " + SlabTypeUid);
        Differs("a type that is not a foundation slab is a mismatch", () => CommandReadbackFoundationSlab.Slab(LevelUid, SlabTypeUid, 12e6, null, Slab(isSlab: false)), "the slab's type Foundation Slab 300mm is not a foundation slab type");
        Differs("an unreadable foundation slab flag is a mismatch", () => CommandReadbackFoundationSlab.Slab(LevelUid, SlabTypeUid, 12e6, null, Slab(isSlab: null)), "not readable as a foundation slab type");
        Differs("another area is a mismatch", () => CommandReadbackFoundationSlab.Slab(LevelUid, SlabTypeUid, 12e6, null, Slab(area: 12e6 + 5)), "foundation slab area is 12000005 mm2, expected 12000000");
        Differs("an unreadable area is a mismatch", () => CommandReadbackFoundationSlab.Slab(LevelUid, SlabTypeUid, 12e6, null, Slab(area: null)), "foundation slab area is unreadable");
        Differs("an offset 1 mm off is a mismatch", () => CommandReadbackFoundationSlab.Slab(LevelUid, SlabTypeUid, 12e6, -300, Slab(offset: -299)), "foundation slab height offset is -299 mm, expected -300");
        Differs("an unreadable offset asked for is a mismatch", () => CommandReadbackFoundationSlab.Slab(LevelUid, SlabTypeUid, 12e6, -300, Slab(offset: null)), "foundation slab height offset is unreadable");
    }

    static void Json()
    {
        var text = Safe("readback JSON", () => CommandReadbackFoundationSlab.SlabJson(Slab(offset: -300)));
        var json = text is null ? null : JsonNode.Parse(text)?["foundation_slab"]?.AsObject();
        Check(json is not null && json.Select(member => member.Key).SequenceEqual(new[] { "unique_id", "level_unique_id", "type_unique_id", "type_name", "is_foundation_slab", "area_mm2", "height_offset_mm" })
            && (string?)json["unique_id"] == SlabUid && (string?)json["level_unique_id"] == LevelUid && (string?)json["type_unique_id"] == SlabTypeUid && (string?)json["type_name"] == "Foundation Slab 300mm"
            && (bool?)json["is_foundation_slab"] == true && (double?)json["area_mm2"] == 12e6 && (double?)json["height_offset_mm"] == -300,
            "the readback JSON names the slab, its level, its type and whether it is a foundation slab type, its area and its height offset", text ?? "");
        var unread = Safe("readback JSON with nothing readable", () => CommandReadbackFoundationSlab.SlabJson(new ObservedFoundationSlab(SlabUid, LevelUid, SlabTypeUid, null, null, null, null)));
        var nulls = unread is null ? null : JsonNode.Parse(unread)?["foundation_slab"]?.AsObject();
        Check(nulls is not null && new[] { "type_name", "is_foundation_slab", "area_mm2", "height_offset_mm" }.All(member => nulls.ContainsKey(member) && nulls[member] is null),
            "what Revit does not give is null in the JSON, not made up", unread ?? "");
    }

    static void NativeSource()
    {
        var root = Root();
        var path = root is null ? null : Path.Combine(root, "runtimes", "revit-native", "CommandsExecutorFoundationSlab.cs");
        var text = path is not null && File.Exists(path) ? File.ReadAllText(path) : "";
        var plan = text.IndexOf("new WritePlan(", StringComparison.Ordinal);
        var pick = text.IndexOf("CommandRulesFoundationSlab.PickType(", StringComparison.Ordinal);
        Check(pick >= 0 && pick < plan && text.Contains("IsFoundationSlab", StringComparison.Ordinal) && text.Contains("Floor.Create(d, loops, type.Id, level.Id, true, null, 0.0)", StringComparison.Ordinal)
            && text.Contains("OutlineLoops(", StringComparison.Ordinal) && text.Contains("FLOOR_HEIGHTABOVELEVEL_PARAM", StringComparison.Ordinal)
            && text.Contains("CommandReadbackFoundationSlab.Slab(", StringComparison.Ordinal) && text.Contains("CommandReadbackFoundationSlab.SlabJson(", StringComparison.Ordinal),
            "the foundation slab executor picks a foundation slab type before its write plan, creates a structural flat slab and reads it back", path ?? "source not found");
        Check(text.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(text, @"\bnew\s+(Transaction|TransactionGroup|SubTransaction)\b"), "the foundation slab executor opens no transaction of its own: the one write transaction is WritePlan's", path ?? "source not found");
        var dispatch = root is null ? "" : File.ReadAllText(Path.Combine(root, "runtimes", "revit-native", "CommandsExecutor.cs"));
        Check(dispatch.Contains("FoundationSlabCreateArgs foundationSlab => FoundationSlabWrite(d, foundationSlab)", StringComparison.Ordinal), "the add-in dispatches foundation.create_slab to its write plan");
    }

    static void Documents()
    {
        var root = Root();
        var playbook = root is null ? "" : File.ReadAllText(Path.Combine(root, "docs", "revit-playbook.md"));
        var at = playbook.IndexOf("- **Foundation slab**", StringComparison.Ordinal);
        var next = at < 0 ? -1 : playbook.IndexOf("\n- **", at + 1, StringComparison.Ordinal);
        var paragraph = at < 0 ? "" : next < 0 ? playbook[at..] : playbook[at..next];
        Check(new[] { "`foundation.create_slab", "`foundation_slab_type_missing`", "`type_not_foundation_slab`", "`platea`" }.All(text => paragraph.Contains(text, StringComparison.Ordinal)),
            "the playbook has a foundation slab paragraph: what is refused and the owner group", paragraph.Length > 0 ? "" : "paragraph not found");
    }

    static void Census()
    {
        var root = Root();
        JsonNode? census = null;
        try { census = root is null ? null : JsonNode.Parse(File.ReadAllText(Path.Combine(root, "capabilities", "revit-parity-census.json"))); }
        catch (Exception error) when (error is IOException or JsonException) { }
        var entries = census?["entries"]?.AsArray().OfType<JsonObject>().ToArray() ?? Array.Empty<JsonObject>();
        var slab = entries.FirstOrDefault(entry => (string?)entry["id"] == "struct.foundation.slab");
        var commands = slab?["commands"]?.AsArray().Select(node => (string?)node).ToArray() ?? Array.Empty<string?>();
        var evidence = slab?["evidence"]?.AsArray().Select(node => (string?)node).ToArray() ?? Array.Empty<string?>();
        Check(commands.SequenceEqual(new[] { Command }) && (string?)slab?["state"] == "compiled" && evidence.Contains("tests/revit-commands/CatalogueFoundationSlab.cs") && evidence.Contains("runtimes/revit-native/CommandsExecutorFoundationSlab.cs")
            && ((string?)slab?["notes"] ?? "").Contains("P9-82", StringComparison.Ordinal),
            "census struct.foundation.slab: foundation.create_slab, compiled, with its tests and executor", slab?.ToJsonString() ?? "missing");
        Check(entries.Count(entry => entry["commands"]?.AsArray().Any(node => (string?)node == Command) == true) == 1, "foundation.create_slab is in one census entry only");
    }
}
