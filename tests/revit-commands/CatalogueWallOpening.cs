using Bim.Core;
using Bim.Revit;
using System.Text.Json;
using System.Text.Json.Nodes;
// wall_opening.create (P9-80) contract oracle: one rectangular opening cut through a straight wall, given by the wall's
// UniqueId, offset_mm along its location line from its start, width_mm, and bottom_mm and top_mm above the wall's base.
// Covers the catalogue entry, the schema, the typed binder (sizes under 1.2 mm, negatives, bounds), the guarded client
// path (fake transport), command.batch steps, and the Autodesk-free host and box rules, readback check and JSON of
// runtimes/revit-native/CommandsWallOpening.cs, plus the add-in source, the contract and playbook paragraphs and the
// census entry. Expected numbers are worked out by hand in the comments, not with the implementation. No Revit is
// involved: a passing run is unit-tested evidence only; CommandsExecutorWallOpening.cs is compiled, never run.
static class CatalogueWallOpeningChecks
{
    const string Uid = "60f91daf-3dd7-4283-a86d-24137b73f3da-0001fd0b";
    const string WallUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000a10";
    const string OtherWallUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000a11";
    const string OpeningUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-0007b001";
    const string FixturePath = @"C:\Repo\.bim\native-runs\run-1\BIM-Agentic-Test.rvt";
    const string RealPath = @"C:\Projects\Real\Tower.rvt";
    const string Command = "wall_opening.create";

    static Action<bool, string, string> check = (_, _, _) => { };
    static void Check(bool condition, string name, string detail = "") => check(condition, name, detail);
    static bool Near(double a, double b, double tolerance = 1e-9) => Math.Abs(a - b) <= tolerance;

    static JsonObject Envelope(string command, JsonNode args, string path = FixturePath) => new()
    {
        ["protocol_version"] = 1,
        ["operation_id"] = "op-wall-opening",
        ["document"] = new JsonObject { ["path"] = path, ["unique_id"] = Uid },
        ["command"] = command,
        ["args"] = args.DeepClone(),
    };
    // A 1200 x 1200 opening 1000 mm from the wall's start, sill at 900: u 1000 to 2200, z 900 to 2100.
    static JsonObject Sample() => new() { ["wall_uid"] = WallUid, ["offset_mm"] = 1000, ["width_mm"] = 1200, ["bottom_mm"] = 900, ["top_mm"] = 2100 };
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
    static void Passes(string name, Action action)
    {
        var error = Thrown(action);
        Check(error is null, name, error is null ? "" : error.Code + " at " + error.Field + " (" + error.Detail + ")");
    }
    static RevitCommandArgs Parse(JsonObject args) => RevitCommandProtocol.Parse(Envelope(Command, args).ToJsonString()).Args;
    static void Rejects(string name, JsonObject args, string code, string? field, string detail = "") => Refuses(name, () => Parse(args), code, field, detail);
    static WallOpeningCreateArgs? Accepts(string name, JsonObject args)
    {
        WallOpeningCreateArgs? bound = null;
        var error = Thrown(() => bound = Parse(args) as WallOpeningCreateArgs);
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
        Hosts();
        Boxes();
        Readback();
        Json();
        NativeSource();
        Documents();
        Census();
    }

    static void Contract()
    {
        Check(RevitCommandCatalogue.WallOpenings.Select(spec => (spec.Name, spec.ToolName, spec.Writes)).SequenceEqual(new[] { (Command, "revit_wall_opening_create", true) })
            && RevitCommandCatalogue.WallOpenings.All(spec => ReferenceEquals(RevitCommandCatalogue.Find(spec.Name), spec) && RevitCommandCatalogue.BatchStepCommands.Contains(spec) && !RevitCommandCatalogue.IsDestructive(spec.Name) && !RevitCommandCatalogue.WritesFiles(spec.Name)),
            "the catalogue has the additive write and batch step wall_opening.create");
        var spec = RevitCommandCatalogue.Find(Command);
        string? problem = null;
        try { using var schema = JsonDocument.Parse(spec!.ArgsSchemaJson); RevitCommandSchema.CheckSupported(schema.RootElement); }
        catch (Exception error) when (error is JsonException or InvalidOperationException or NullReferenceException) { problem = error.Message; }
        Check(problem is null && spec is not null && !spec.ArgsSchemaJson.Contains('@'), "wall_opening.create args schema uses only enforced keywords", problem ?? "");
        var properties = spec is null ? null : JsonNode.Parse(spec.ArgsSchemaJson)?["properties"]?.AsObject();
        Check(properties is not null && properties.Select(member => member.Key).SequenceEqual(new[] { "wall_uid", "offset_mm", "width_mm", "bottom_mm", "top_mm" })
            && new[] { "offset_mm", "width_mm", "bottom_mm", "top_mm" }.All(name => (string?)properties[name]?["type"] == "number") && (int?)properties["wall_uid"]?["minLength"] == 45
            && JsonNode.Parse(spec!.ArgsSchemaJson)?["required"]?.AsArray().Count == 5,
            "wall_opening.create takes the wall's UniqueId and four millimetre numbers, all required");
        Check(spec is not null && spec.Description.Contains("location line", StringComparison.Ordinal) && spec.Description.Contains("Base Offset", StringComparison.Ordinal) && spec.Description.Contains("within 1 mm", StringComparison.Ordinal)
            && spec.Description.Contains("host_not_wall", StringComparison.Ordinal) && spec.Description.Contains("host_wall_curved", StringComparison.Ordinal) && spec.Description.Contains("opening_outside_wall", StringComparison.Ordinal)
            && spec.Description.Contains("under 1.2 mm", StringComparison.Ordinal) && spec.Description.Contains("{offset_mm: 1000, width_mm: 1200, bottom_mm: 900, top_mm: 2100}", StringComparison.Ordinal),
            "wall_opening.create says how the box is measured, what is refused and how close it is read back, with a worked example");
        var all = RevitCommandCatalogue.All.ToList();
        var onHostAt = all.FindIndex(candidate => candidate.Name == "railing.create_on_host");
        Check(onHostAt >= 0 && all.Skip(onHostAt + 1).SequenceEqual(RevitCommandCatalogue.WallOpenings.Concat(RevitCommandCatalogue.WallAttaches).Concat(RevitCommandCatalogue.FoundationSlabs).Concat(RevitCommandCatalogue.Batch)), "All lists wall_opening.create after railing.create_on_host (P9-24), before command.batch");
        Check(RevitWallOpeningCodes.HostNotWall == "host_not_wall" && RevitWallOpeningCodes.HostWallCurved == "host_wall_curved" && RevitWallOpeningCodes.OpeningOutsideWall == "opening_outside_wall"
            && RevitWallOpeningCodes.All.SequenceEqual(new[] { "host_not_wall", "host_wall_curved", "opening_outside_wall" })
            && RevitWallOpeningCodes.All.All(code => !RevitCommandCodes.ClientSide.Contains(code) && !RevitCommandCodes.ExecutorReserved.Contains(code) && !RevitRailingCodes.All.Contains(code) && code != RevitSlabEdgeCodes.EdgeNotFloorTopEdge),
            "a host that is not a wall, a curved wall and a box outside the wall have codes of their own, never answered by the client");
        Check(RevitWallOpeningRules.Command == Command && RevitWallOpeningRules.MinSizeMm == 1.2 && RevitWallOpeningRules.ToleranceMm == 1.0, "the wall opening bounds: width and height at least 1.2 mm, read back within 1 mm");
    }

    static void Binding()
    {
        var bound = Accepts("the sample opening is accepted", Sample());
        Check(bound is { WallUid: WallUid } && Near(bound.Offset.Millimetres, 1000) && Near(bound.Width.Millimetres, 1200) && Near(bound.Bottom.Millimetres, 900) && Near(bound.Top.Millimetres, 2100),
            "wall, offset, width, bottom and top bind in millimetres", bound?.ToString() ?? "");
        // An opening from the wall's start, at its base: offset 0 and bottom 0 are allowed.
        var corner = Accepts("an opening at the wall's start and base", With(With(Sample(), "offset_mm", 0), "bottom_mm", 0));
        Check(corner is not null && corner.Offset.Millimetres == 0 && corner.Bottom.Millimetres == 0, "offset 0 and bottom 0 bind as 0");
        Accepts("a width of exactly 1.2 mm", With(Sample(), "width_mm", 1.2));
        Rejects("a width of 1.1 mm", With(Sample(), "width_mm", 1.1), RevitCommandCodes.LengthInvalid, "args.width_mm", "width under 1.2 mm");
        Rejects("a width of 0", With(Sample(), "width_mm", 0), RevitCommandCodes.LengthInvalid, "args.width_mm", "width under 1.2 mm");
        // 901.2 - 900 = 1.2000000000000455, at least 1.2; 901.1 - 900 = 1.1000000000000227, under it.
        Accepts("a height of 1.2 mm", With(Sample(), "top_mm", 901.2));
        Rejects("a height of 1.1 mm", With(Sample(), "top_mm", 901.1), RevitCommandCodes.LengthInvalid, "args.top_mm", "under 1.2 mm");
        Rejects("a top below the bottom", With(With(Sample(), "bottom_mm", 2100), "top_mm", 900), RevitCommandCodes.LengthInvalid, "args.top_mm", "under 1.2 mm");
        Rejects("a top equal to the bottom", With(Sample(), "top_mm", 900), RevitCommandCodes.LengthInvalid, "args.top_mm", "under 1.2 mm");
        Rejects("a negative offset", With(Sample(), "offset_mm", -1), RevitCommandCodes.LengthInvalid, "args.offset_mm", "negative");
        Rejects("a negative bottom", With(Sample(), "bottom_mm", -10), RevitCommandCodes.LengthInvalid, "args.bottom_mm", "negative");
        Rejects("a negative width", With(Sample(), "width_mm", -1200), RevitCommandCodes.LengthInvalid, "args.width_mm", "negative");
        Rejects("an offset beyond 9144000 mm", With(Sample(), "offset_mm", 9144001), RevitCommandCodes.LengthInvalid, "args.offset_mm", "9144000");
        Rejects("a top beyond 9144000 mm", With(Sample(), "top_mm", 9144001), RevitCommandCodes.LengthInvalid, "args.top_mm", "9144000");
        // 9000000 + 200000 = 9200000, past Revit's 9144000 mm.
        Rejects("an opening ending beyond 9144000 mm", With(With(Sample(), "offset_mm", 9000000), "width_mm", 200000), RevitCommandCodes.LengthInvalid, "args.width_mm", "offset_mm + width_mm");
        Rejects("a missing top", With(Sample(), "top_mm", null), RevitCommandCodes.ArgsInvalid, null);
        Rejects("a missing wall", With(Sample(), "wall_uid", null), RevitCommandCodes.ArgsInvalid, null);
        Rejects("an extra member", With(Sample(), "height_mm", 1200), RevitCommandCodes.ArgsInvalid, null);
        Rejects("a wall given by name", With(Sample(), "wall_uid", "Wall 1"), RevitCommandCodes.ArgsInvalid, null);
        Rejects("a width given as text", With(Sample(), "width_mm", "1200"), RevitCommandCodes.ArgsInvalid, null);
    }

    static void ClientPath()
    {
        var policy = new RevitCommandPolicy(new[] { @"C:\Repo\.bim\native-runs" });
        var forwarded = new List<string>();
        string? Transport(string pipe, string line) { forwarded.Add(line); return null; }
        var noLinks = new RevitFileSystemProbe(_ => false, _ => null);
        Check(RevitCommandService.Run("bim-agentic-os-2025-4242", Envelope(Command, Sample()).ToJsonString(), policy, Transport, noLinks).Forwarded && forwarded.Count == 1, "wall_opening.create on an enabled copy is forwarded");
        var refused = RevitCommandService.Run("bim-agentic-os-2025-4242", Envelope(Command, Sample(), RealPath).ToJsonString(), policy, Transport, noLinks);
        Check(refused.IsError && !refused.Forwarded && forwarded.Count == 1 && (string?)JsonNode.Parse(refused.Line)!["code"] == RevitCommandCodes.DocumentNotEnabled, "wall_opening.create on a real project is document_not_enabled and never forwarded", refused.Line);
        var narrow = RevitCommandService.Run("bim-agentic-os-2025-4242", Envelope(Command, With(Sample(), "width_mm", 1)).ToJsonString(), policy, Transport, noLinks);
        Check(narrow.IsError && !narrow.Forwarded && forwarded.Count == 1 && (string?)JsonNode.Parse(narrow.Line)!["code"] == RevitCommandCodes.LengthInvalid && (string?)JsonNode.Parse(narrow.Line)!["field"] == "args.width_mm",
            "a width under 1.2 mm is refused length_invalid before the pipe", narrow.Line);
        var flat = RevitCommandService.Run("bim-agentic-os-2025-4242", Envelope(Command, With(Sample(), "top_mm", 901)).ToJsonString(), policy, Transport, noLinks);
        Check(flat.IsError && !flat.Forwarded && forwarded.Count == 1 && (string?)JsonNode.Parse(flat.Line)!["code"] == RevitCommandCodes.LengthInvalid && (string?)JsonNode.Parse(flat.Line)!["field"] == "args.top_mm",
            "a height under 1.2 mm is refused length_invalid before the pipe", flat.Line);
        JsonObject Batch(JsonObject args) => new() { ["steps"] = new JsonArray(new JsonObject { ["operation_id"] = "s-0", ["command"] = Command, ["args"] = args }) };
        Check(Safe("batch step", () => RevitCommandProtocol.Parse(Envelope("command.batch", Batch(Sample())).ToJsonString()).Args as CommandBatchArgs) is { Steps: [{ Args: WallOpeningCreateArgs { WallUid: WallUid } }] }, "wall_opening.create binds as a command.batch step");
        Refuses("a narrow opening is refused under its step", () => RevitCommandProtocol.Parse(Envelope("command.batch", Batch(With(Sample(), "width_mm", 1))).ToJsonString()),
            RevitCommandCodes.LengthInvalid, "args.steps[0].args.width_mm");
    }

    static WallOpeningHostFacts Straight(string kind = "Basic") => new(WallUid, null, kind, true, true);

    static void Hosts()
    {
        Passes("a straight basic wall takes an opening", () => CommandRulesWallOpening.CheckHost(Straight()));
        Passes("a straight stacked wall takes an opening", () => CommandRulesWallOpening.CheckHost(Straight("Stacked")));
        Refuses("a floor is not a wall", () => CommandRulesWallOpening.CheckHost(new WallOpeningHostFacts(WallUid, "Floor (Floors)", null, false, false)),
            RevitWallOpeningCodes.HostNotWall, "args.wall_uid", "the element is a Floor (Floors), not a wall");
        Refuses("a curtain wall takes no wall opening", () => CommandRulesWallOpening.CheckHost(Straight("Curtain")), RevitWallOpeningCodes.HostNotWall, "args.wall_uid", "curtain wall");
        Refuses("a wall without a location line", () => CommandRulesWallOpening.CheckHost(new WallOpeningHostFacts(WallUid, null, "Basic", false, false)), RevitWallOpeningCodes.HostNotWall, "args.wall_uid", "no location line");
        Refuses("a curved wall", () => CommandRulesWallOpening.CheckHost(new WallOpeningHostFacts(WallUid, null, "Basic", true, false)), RevitWallOpeningCodes.HostWallCurved, "args.wall_uid", "curved");
        // A curved curtain wall: the curtain rule is named first.
        Refuses("a curved curtain wall is refused as a curtain wall", () => CommandRulesWallOpening.CheckHost(new WallOpeningHostFacts(WallUid, null, "Curtain", true, false)), RevitWallOpeningCodes.HostNotWall, "args.wall_uid", "curtain wall");
    }

    static WallOpeningBoxMm BoxOf(double offset, double width, double bottom, double top) => new(offset, offset + width, bottom, top);

    static void Boxes()
    {
        var bound = Accepts("the sample binds for the box rules", Sample());
        var requested = bound is null ? null : Safe("requested box", () => CommandRulesWallOpening.Requested(bound));
        Check(requested == new WallOpeningBoxMm(1000, 2200, 900, 2100), "the requested box is u 1000 to 2200, z 900 to 2100", requested?.ToString() ?? "");
        // A wall 4000 long and 3000 high.
        Passes("the sample fits a 4000 x 3000 wall", () => CommandRulesWallOpening.CheckBox(BoxOf(1000, 1200, 900, 2100), 4000, 3000));
        Passes("an opening ending exactly at the wall's end and top fits", () => CommandRulesWallOpening.CheckBox(BoxOf(3000, 1000, 0, 3000), 4000, 3000));
        // 3500 + 1000 = 4500, past 4000; it starts inside the wall, so the width is named.
        Refuses("an opening running past the wall's end", () => CommandRulesWallOpening.CheckBox(BoxOf(3500, 1000, 900, 2100), 4000, 3000),
            RevitWallOpeningCodes.OpeningOutsideWall, "args.width_mm", "from 3500 to 4500 mm, past the wall's length 4000 mm");
        Refuses("an opening starting at the wall's end", () => CommandRulesWallOpening.CheckBox(BoxOf(4000, 100, 900, 2100), 4000, 3000),
            RevitWallOpeningCodes.OpeningOutsideWall, "args.offset_mm", "past the wall's length");
        Refuses("an opening 0.5 mm past the wall's top", () => CommandRulesWallOpening.CheckBox(BoxOf(1000, 1200, 900, 3000.5), 4000, 3000),
            RevitWallOpeningCodes.OpeningOutsideWall, "args.top_mm", "top 3000.5 mm is above the wall's height 3000 mm");
        Refuses("a wall with no height", () => CommandRulesWallOpening.CheckBox(BoxOf(1000, 1200, 900, 2100), 4000, null), RevitCommandCodes.ArgsInvalid, "args.wall_uid", "no height");
        // Past the end and above the top: the length is named first.
        Refuses("an opening past both the end and the top names the length", () => CommandRulesWallOpening.CheckBox(BoxOf(3500, 1000, 900, 3500), 4000, 3000), RevitWallOpeningCodes.OpeningOutsideWall, "args.width_mm");
        Check(Safe("diagonal corners", () => CommandRulesWallOpening.Box(new[] { (2200.0, 2100.0), (1000.0, 900.0) })) == new WallOpeningBoxMm(1000, 2200, 900, 2100), "two diagonal corners in either order give the box");
        Check(Safe("any corners", () => CommandRulesWallOpening.Box(new[] { (1000.0, 900.0), (2200.0, 900.0), (2200.0, 2100.0), (1000.0, 2100.0), (1500.0, 1500.0) })) == new WallOpeningBoxMm(1000, 2200, 900, 2100), "any corners give their extents");
    }

    // The readback check runs in a lambda: an unexpected exception is a failed check, not a crash of the whole run.
    static (bool Threw, string? Mismatch) Read(Func<string?> readback)
    {
        try { return (false, readback()); }
        catch (Exception error) { return (true, error.GetType().Name + ": " + error.Message); }
    }
    static void Matches(string name, Func<string?> readback) { var (threw, mismatch) = Read(readback); Check(!threw && mismatch is null, name, mismatch ?? ""); }
    static void Differs(string name, Func<string?> readback, string text) { var (threw, mismatch) = Read(readback); Check(!threw && mismatch is not null && mismatch.Contains(text, StringComparison.Ordinal), name, mismatch ?? "matched"); }
    static ObservedWallOpening Seen(WallOpeningBoxMm? box, string? host = WallUid) => new(OpeningUid, host, true, CommandRulesWallOpening.BoundaryRectSource, box);

    static void Readback()
    {
        var requested = new WallOpeningBoxMm(1000, 2200, 900, 2100);
        Matches("the requested box on the wall matches", () => CommandReadbackWallOpening.Opening(WallUid, requested, Seen(requested)));
        Matches("the host UniqueId is compared ignoring case", () => CommandReadbackWallOpening.Opening(WallUid, requested, Seen(requested, WallUid.ToUpperInvariant())));
        Matches("each side 0.9 mm off is within 1 mm", () => CommandReadbackWallOpening.Opening(WallUid, requested, Seen(new WallOpeningBoxMm(1000.9, 2199.1, 899.1, 2100.9))));
        Differs("another host is a mismatch", () => CommandReadbackWallOpening.Opening(WallUid, requested, Seen(requested, OtherWallUid)), "the opening's host is " + OtherWallUid + ", expected wall " + WallUid);
        Differs("no host is a mismatch", () => CommandReadbackWallOpening.Opening(WallUid, requested, Seen(requested, null)), "the opening's host is none");
        Differs("no box is a mismatch", () => CommandReadbackWallOpening.Opening(WallUid, requested, Seen(null)), "neither a rectangular boundary nor a bounding box");
        // One side 1.5 mm off at a time; a readback that repeats the request cannot hide any of them.
        foreach (var (what, box) in new (string, WallOpeningBoxMm)[]
        {
            ("the start", new WallOpeningBoxMm(1001.5, 2200, 900, 2100)),
            ("the end", new WallOpeningBoxMm(1000, 2198.5, 900, 2100)),
            ("the bottom", new WallOpeningBoxMm(1000, 2200, 901.5, 2100)),
            ("the top", new WallOpeningBoxMm(1000, 2200, 900, 2101.5)),
        })
            Differs(what + " 1.5 mm off is a mismatch naming both boxes", () => CommandReadbackWallOpening.Opening(WallUid, requested, Seen(box)), "expected u 1000 to 2200, z 900 to 2100 mm within 1 mm on each side");
        // The same box moved 5 mm along the wall: offset and end both off.
        Differs("a box moved along the wall says what was read and from where", () => CommandReadbackWallOpening.Opening(WallUid, requested, Seen(new WallOpeningBoxMm(1005, 2205, 900, 2100))), "reads back as u 1005 to 2205, z 900 to 2100 mm (boundary_rect)");
    }

    static void Json()
    {
        var text = Safe("readback JSON", () => CommandReadbackWallOpening.OpeningJson(new ObservedWallOpening(OpeningUid, WallUid, true, CommandRulesWallOpening.BoundaryRectSource, new WallOpeningBoxMm(1001, 2201, 900, 2100)), 4000, 3000));
        var json = text is null ? null : JsonNode.Parse(text)?["wall_opening"]?.AsObject();
        // Width 2201 - 1001 = 1200.
        Check(json is not null && json.Select(member => member.Key).SequenceEqual(new[] { "unique_id", "host_wall_unique_id", "rect_boundary", "box_source", "offset_mm", "width_mm", "bottom_mm", "top_mm", "wall_length_mm", "wall_height_mm" })
            && (string?)json["unique_id"] == OpeningUid && (string?)json["host_wall_unique_id"] == WallUid && (bool?)json["rect_boundary"] == true && (string?)json["box_source"] == "boundary_rect"
            && (double?)json["offset_mm"] == 1001 && (double?)json["width_mm"] == 1200 && (double?)json["bottom_mm"] == 900 && (double?)json["top_mm"] == 2100 && (double?)json["wall_length_mm"] == 4000 && (double?)json["wall_height_mm"] == 3000,
            "the readback JSON names the opening, its host, where its box was read, the box as offset, width, bottom and top, and the wall's length and height", text ?? "");
        var empty = Safe("readback JSON without a box", () => CommandReadbackWallOpening.OpeningJson(new ObservedWallOpening(OpeningUid, null, false, null, null), 4000, null));
        var none = empty is null ? null : JsonNode.Parse(empty)?["wall_opening"]?.AsObject();
        Check(none is not null && none["host_wall_unique_id"] is null && none.ContainsKey("host_wall_unique_id") && none["box_source"] is null && none["offset_mm"] is null && none["width_mm"] is null && none["top_mm"] is null && none["wall_height_mm"] is null && (double?)none["wall_length_mm"] == 4000 && (bool?)none["rect_boundary"] == false,
            "an opening with no host and no box reads back with nulls, not made-up numbers", empty ?? "");
    }

    static void NativeSource()
    {
        var root = Root();
        var path = root is null ? null : Path.Combine(root, "runtimes", "revit-native", "CommandsExecutorWallOpening.cs");
        var text = path is not null && File.Exists(path) ? File.ReadAllText(path) : "";
        Check(text.Contains("d.Create.NewOpening(host, first, second)", StringComparison.Ordinal) && text.Contains("CommandRulesWallOpening.CheckHost(", StringComparison.Ordinal) && text.Contains("CommandRulesWallOpening.CheckBox(", StringComparison.Ordinal)
            && text.IndexOf("CommandRulesWallOpening.CheckBox(", StringComparison.Ordinal) < text.IndexOf("new WritePlan(", StringComparison.Ordinal)
            && text.Contains("CommandReadbackWallOpening.Opening(", StringComparison.Ordinal) && text.Contains("CommandReadbackWallOpening.OpeningJson(", StringComparison.Ordinal),
            "the wall opening executor checks the host and the box before its write plan, cuts the opening with NewOpening(wall, p1, p2) and reads it back", path ?? "source not found");
        Check(text.Contains(".BoundaryRect", StringComparison.Ordinal) && text.Contains(".IsRectBoundary", StringComparison.Ordinal) && text.Contains("get_BoundingBox(null)", StringComparison.Ordinal) && text.Contains("created.Host?.UniqueId", StringComparison.Ordinal)
            && text.Contains("BuiltInParameter.WALL_BASE_OFFSET", StringComparison.Ordinal) && text.Contains("BuiltInParameter.WALL_HEIGHT_TYPE", StringComparison.Ordinal) && text.Contains("BuiltInParameter.WALL_USER_HEIGHT_PARAM", StringComparison.Ordinal)
            && text.Contains("level.ProjectElevation", StringComparison.Ordinal) && text.Contains("is Line", StringComparison.Ordinal),
            "the wall opening executor reads the box from BoundaryRect (else the bounding box) and the host, above the wall's base level plus Base Offset, against the wall's height", path ?? "source not found");
        // One write transaction: WritePlan's own (CommandsExecutor.cs Write); this file opens none.
        Check(text.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(text, @"\bnew\s+(Transaction|TransactionGroup|SubTransaction)\b"), "the wall opening executor opens no transaction of its own: the one write transaction is WritePlan's", path ?? "source not found");
        var dispatch = root is null ? "" : File.ReadAllText(Path.Combine(root, "runtimes", "revit-native", "CommandsExecutor.cs"));
        Check(dispatch.Contains("WallOpeningCreateArgs wallOpening => WallOpeningWrite(d, wallOpening)", StringComparison.Ordinal), "the add-in dispatches wall_opening.create to its write plan");
    }

    static void Documents()
    {
        var root = Root();
        var contracts = root is null ? "" : File.ReadAllLines(Path.Combine(root, "docs", "contracts", "module-contracts.md")).FirstOrDefault(line => line.StartsWith("Wall openings (`RevitCommandCatalogue.WallOpenings`", StringComparison.Ordinal)) ?? "";
        var undocumented = new[] { "P9-80", "`wall_opening.create {wall_uid, offset_mm, width_mm, bottom_mm, top_mm}`", "`host_not_wall`", "`host_wall_curved`", "`opening_outside_wall`", "`length_invalid`", "`NewOpening(wall, p1, p2)`",
            "`BoundaryRect`", "`box_source`", "Base Offset", "within 1 mm", "`aberturas`" }.Where(text => !contracts.Contains(text, StringComparison.Ordinal)).ToArray();
        Check(contracts.Length > 0 && undocumented.Length == 0, "module-contracts.md has a wall opening paragraph naming the command, its codes, the Revit call, the readback and the owner group", string.Join(",", undocumented));
        var playbook = root is null ? "" : File.ReadAllText(Path.Combine(root, "docs", "revit-playbook.md"));
        var at = playbook.IndexOf("- **Wall openings**", StringComparison.Ordinal);
        var next = at < 0 ? -1 : playbook.IndexOf("\n- **", at + 1, StringComparison.Ordinal);
        var paragraph = at < 0 ? "" : next < 0 ? playbook[at..] : playbook[at..next];
        Check(new[] { "`wall_opening.create", "location line", "Base Offset", "`host_wall_curved`", "`opening_outside_wall`", "`aberturas`" }.All(text => paragraph.Contains(text, StringComparison.Ordinal)),
            "the playbook has a wall opening paragraph: how the box is measured, what is refused and the owner group", paragraph.Length > 0 ? "" : "paragraph not found");
    }

    static void Census()
    {
        var root = Root();
        JsonNode? census = null;
        try { census = root is null ? null : JsonNode.Parse(File.ReadAllText(Path.Combine(root, "capabilities", "revit-parity-census.json"))); }
        catch (Exception error) when (error is IOException or JsonException) { }
        var entries = census?["entries"]?.AsArray().OfType<JsonObject>().ToArray() ?? Array.Empty<JsonObject>();
        var opening = entries.FirstOrDefault(entry => (string?)entry["id"] == "arch.wall.opening");
        var commands = opening?["commands"]?.AsArray().Select(node => (string?)node).ToArray() ?? Array.Empty<string?>();
        var evidence = opening?["evidence"]?.AsArray().Select(node => (string?)node).ToArray() ?? Array.Empty<string?>();
        Check(commands.SequenceEqual(new[] { Command }) && (string?)opening?["state"] == "compiled" && evidence.Contains("tests/revit-commands/CatalogueWallOpening.cs") && evidence.Contains("runtimes/revit-native/CommandsExecutorWallOpening.cs")
            && ((string?)opening?["notes"] ?? "").Contains("P9-80", StringComparison.Ordinal),
            "census arch.wall.opening: wall_opening.create, compiled, with its tests and executor", opening?.ToJsonString() ?? "missing");
        Check(entries.Count(entry => entry["commands"]?.AsArray().Any(node => (string?)node == Command) == true) == 1, "wall_opening.create is in one census entry only");
    }
}
