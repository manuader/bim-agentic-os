using Bim.Core;
using Bim.Revit;
using System.Text.Json;
using System.Text.Json.Nodes;
// wall.attach (P9-81) contract oracle: attach the top or the base of a wall to a roof or a floor, given by the wall's
// UniqueId, the target's UniqueId and location top or base. Covers the catalogue entry, the schema, the typed binder
// (missing and blank ids, a bad location, the wall as its own target), the guarded client path (fake transport),
// command.batch steps, and the Autodesk-free wall, target and API rules, readback check and JSON of
// runtimes/revit-native/CommandsWallAttach.cs, plus the add-in source, the playbook paragraph and the census entry. No
// Revit is involved: a passing run is unit-tested evidence only; CommandsExecutorWallAttach.cs is compiled, never run.
static class CatalogueWallAttachChecks
{
    const string Uid = "60f91daf-3dd7-4283-a86d-24137b73f3da-0001fd0b";
    const string WallUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000a10";
    const string RoofUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000c20";
    const string FloorUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000c21";
    const string FixturePath = @"C:\Repo\.bim\native-runs\run-1\BIM-Agentic-Test.rvt";
    const string RealPath = @"C:\Projects\Real\Tower.rvt";
    const string Command = "wall.attach";

    static Action<bool, string, string> check = (_, _, _) => { };
    static void Check(bool condition, string name, string detail = "") => check(condition, name, detail);

    static JsonObject Envelope(string command, JsonNode args, string path = FixturePath) => new()
    {
        ["protocol_version"] = 1,
        ["operation_id"] = "op-wall-attach",
        ["document"] = new JsonObject { ["path"] = path, ["unique_id"] = Uid },
        ["command"] = command,
        ["args"] = args.DeepClone(),
    };
    static JsonObject Sample() => new() { ["wall_uid"] = WallUid, ["target_uid"] = RoofUid, ["location"] = "top" };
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
    static WallAttachArgs? Accepts(string name, JsonObject args)
    {
        WallAttachArgs? bound = null;
        var error = Thrown(() => bound = Parse(args) as WallAttachArgs);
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
        Rules();
        Readback();
        Json();
        NativeSource();
        Documents();
        Census();
    }

    static void Contract()
    {
        Check(RevitCommandCatalogue.WallAttaches.Select(spec => (spec.Name, spec.ToolName, spec.Writes)).SequenceEqual(new[] { (Command, "revit_wall_attach", true) })
            && RevitCommandCatalogue.WallAttaches.All(spec => ReferenceEquals(RevitCommandCatalogue.Find(spec.Name), spec) && RevitCommandCatalogue.BatchStepCommands.Contains(spec) && !RevitCommandCatalogue.IsDestructive(spec.Name) && !RevitCommandCatalogue.WritesFiles(spec.Name)),
            "the catalogue has the additive write and batch step wall.attach");
        var spec = RevitCommandCatalogue.Find(Command);
        string? problem = null;
        try { using var schema = JsonDocument.Parse(spec!.ArgsSchemaJson); RevitCommandSchema.CheckSupported(schema.RootElement); }
        catch (Exception error) when (error is JsonException or InvalidOperationException or NullReferenceException) { problem = error.Message; }
        Check(problem is null && spec is not null && !spec.ArgsSchemaJson.Contains('@'), "wall.attach args schema uses only enforced keywords", problem ?? "");
        var properties = spec is null ? null : JsonNode.Parse(spec.ArgsSchemaJson)?["properties"]?.AsObject();
        Check(properties is not null && properties.Select(member => member.Key).SequenceEqual(new[] { "wall_uid", "target_uid", "location" })
            && (int?)properties["wall_uid"]?["minLength"] == 45 && (int?)properties["target_uid"]?["minLength"] == 45
            && properties["location"]?["enum"]?.AsArray().Select(node => (string?)node).SequenceEqual(new[] { "top", "base" }) == true
            && JsonNode.Parse(spec!.ArgsSchemaJson)?["required"]?.AsArray().Count == 3,
            "wall.attach takes the wall's and the target's UniqueIds and location top or base, all required");
        Check(spec is not null && spec.Description.Contains("Attach Top/Base", StringComparison.Ordinal) && spec.Description.Contains("attach_not_wall", StringComparison.Ordinal)
            && spec.Description.Contains("target_not_roof_or_floor", StringComparison.Ordinal) && spec.Description.Contains("attach_api_unavailable", StringComparison.Ordinal)
            && spec.Description.Contains("2025.3", StringComparison.Ordinal) && spec.Description.Contains("must contain the target", StringComparison.Ordinal),
            "wall.attach says what is refused, that the API needs Revit 2025.3 and how it is read back");
        var all = RevitCommandCatalogue.All.ToList();
        var openingAt = all.FindIndex(candidate => candidate.Name == "wall_opening.create");
        Check(openingAt >= 0 && all.Skip(openingAt + 1).SequenceEqual(RevitCommandCatalogue.WallAttaches.Concat(RevitCommandCatalogue.FoundationSlabs).Concat(RevitCommandCatalogue.Batch)), "All lists wall.attach after wall_opening.create (P9-80), before command.batch");
        Check(RevitWallAttachCodes.ElementNotWall == "attach_not_wall" && RevitWallAttachCodes.TargetNotRoofOrFloor == "target_not_roof_or_floor" && RevitWallAttachCodes.ApiUnavailable == "attach_api_unavailable"
            && RevitWallAttachCodes.All.SequenceEqual(new[] { "attach_not_wall", "target_not_roof_or_floor", "attach_api_unavailable" })
            && RevitWallAttachCodes.All.All(code => !RevitCommandCodes.ClientSide.Contains(code) && !RevitCommandCodes.ExecutorReserved.Contains(code) && !RevitWallOpeningCodes.All.Contains(code) && !RevitRailingCodes.All.Contains(code)),
            "a wall_uid that is not a wall, a target that is neither a roof nor a floor and a Revit without the attach call have codes of their own, never answered by the client");
        Check(RevitWallAttachRules.Command == Command && RevitWallAttachRules.Locations.SequenceEqual(new[] { "top", "base" }), "the wall attach locations are top and base");
    }

    static void Binding()
    {
        var bound = Accepts("the sample attach is accepted", Sample());
        Check(bound is { WallUid: WallUid, TargetUid: RoofUid, Location: "top" }, "wall, target and location bind as given", bound?.ToString() ?? "");
        Check(Accepts("a base attach to a floor", With(With(Sample(), "target_uid", FloorUid), "location", "base")) is { TargetUid: FloorUid, Location: "base" }, "location base binds");
        Rejects("a missing wall", With(Sample(), "wall_uid", null), RevitCommandCodes.ArgsInvalid, null);
        Rejects("a missing target", With(Sample(), "target_uid", null), RevitCommandCodes.ArgsInvalid, null);
        Rejects("a missing location", With(Sample(), "location", null), RevitCommandCodes.ArgsInvalid, null);
        Rejects("a blank wall", With(Sample(), "wall_uid", ""), RevitCommandCodes.ArgsInvalid, null);
        Rejects("a blank target", With(Sample(), "target_uid", "   "), RevitCommandCodes.ArgsInvalid, null);
        Rejects("a target given by name", With(Sample(), "target_uid", "Basic Roof"), RevitCommandCodes.ArgsInvalid, null);
        Rejects("location middle", With(Sample(), "location", "middle"), RevitCommandCodes.ArgsInvalid, null);
        Rejects("location Top (case matters)", With(Sample(), "location", "Top"), RevitCommandCodes.ArgsInvalid, null);
        Rejects("location as a number", With(Sample(), "location", 1), RevitCommandCodes.ArgsInvalid, null);
        Rejects("an extra member", With(Sample(), "offset_mm", 0), RevitCommandCodes.ArgsInvalid, null);
        Rejects("the wall as its own target", With(Sample(), "target_uid", WallUid), RevitCommandCodes.ArgsInvalid, "args.target_uid", "the target is the wall itself");
        Rejects("the wall as its own target in other case", With(Sample(), "target_uid", WallUid.ToUpperInvariant()), RevitCommandCodes.ArgsInvalid, "args.target_uid", "the target is the wall itself");
    }

    static void ClientPath()
    {
        var policy = new RevitCommandPolicy(new[] { @"C:\Repo\.bim\native-runs" });
        var forwarded = new List<string>();
        string? Transport(string pipe, string line) { forwarded.Add(line); return null; }
        var noLinks = new RevitFileSystemProbe(_ => false, _ => null);
        Check(RevitCommandService.Run("bim-agentic-os-2025-4242", Envelope(Command, Sample()).ToJsonString(), policy, Transport, noLinks).Forwarded && forwarded.Count == 1, "wall.attach on an enabled copy is forwarded");
        var refused = RevitCommandService.Run("bim-agentic-os-2025-4242", Envelope(Command, Sample(), RealPath).ToJsonString(), policy, Transport, noLinks);
        Check(refused.IsError && !refused.Forwarded && forwarded.Count == 1 && (string?)JsonNode.Parse(refused.Line)!["code"] == RevitCommandCodes.DocumentNotEnabled, "wall.attach on a real project is document_not_enabled and never forwarded", refused.Line);
        var self = RevitCommandService.Run("bim-agentic-os-2025-4242", Envelope(Command, With(Sample(), "target_uid", WallUid)).ToJsonString(), policy, Transport, noLinks);
        Check(self.IsError && !self.Forwarded && forwarded.Count == 1 && (string?)JsonNode.Parse(self.Line)!["code"] == RevitCommandCodes.ArgsInvalid && (string?)JsonNode.Parse(self.Line)!["field"] == "args.target_uid",
            "the wall as its own target is refused args_invalid before the pipe", self.Line);
        JsonObject Batch(JsonObject args) => new() { ["steps"] = new JsonArray(new JsonObject { ["operation_id"] = "s-0", ["command"] = Command, ["args"] = args }) };
        Check(Safe("batch step", () => RevitCommandProtocol.Parse(Envelope("command.batch", Batch(Sample())).ToJsonString()).Args as CommandBatchArgs) is { Steps: [{ Args: WallAttachArgs { WallUid: WallUid } }] }, "wall.attach binds as a command.batch step");
        Refuses("the wall as its own target is refused under its step", () => RevitCommandProtocol.Parse(Envelope("command.batch", Batch(With(Sample(), "target_uid", WallUid))).ToJsonString()),
            RevitCommandCodes.ArgsInvalid, "args.steps[0].args.target_uid");
    }

    static void Rules()
    {
        Passes("a wall is a wall", () => CommandRulesWallAttach.CheckWall(null));
        Refuses("a floor as the wall", () => CommandRulesWallAttach.CheckWall("Floor (Floors)"), RevitWallAttachCodes.ElementNotWall, "args.wall_uid", "the element is a Floor (Floors), not a wall");
        Passes("a roof target", () => CommandRulesWallAttach.CheckTarget(RoofUid, CommandRulesWallAttach.Roof, "FootPrintRoof (Roofs)"));
        Passes("a floor target", () => CommandRulesWallAttach.CheckTarget(FloorUid, CommandRulesWallAttach.Floor, "Floor (Floors)"));
        Refuses("a wall target", () => CommandRulesWallAttach.CheckTarget(WallUid, null, "Wall (Walls)"), RevitWallAttachCodes.TargetNotRoofOrFloor, "args.target_uid", "the element " + WallUid + " is a Wall (Walls), neither a roof nor a floor");
        Refuses("a ceiling target", () => CommandRulesWallAttach.CheckTarget(FloorUid, "ceiling", "Ceiling (Ceilings)"), RevitWallAttachCodes.TargetNotRoofOrFloor, "args.target_uid", "neither a roof nor a floor");
        Passes("a Revit with the attach call", () => CommandRulesWallAttach.CheckApi(null));
        Refuses("a Revit without Wall.AddAttachment", () => CommandRulesWallAttach.CheckApi("Wall.AddAttachment"), RevitWallAttachCodes.ApiUnavailable, null, "this Revit has no Wall.AddAttachment (Wall.AddAttachment exists from Revit 2025.3); nothing was changed");
    }

    // The readback check runs in a lambda: an unexpected exception is a failed check, not a crash of the whole run.
    static (bool Threw, string? Mismatch) Read(Func<string?> readback)
    {
        try { return (false, readback()); }
        catch (Exception error) { return (true, error.GetType().Name + ": " + error.Message); }
    }
    static void Matches(string name, Func<string?> readback) { var (threw, mismatch) = Read(readback); Check(!threw && mismatch is null, name, mismatch ?? ""); }
    static void Differs(string name, Func<string?> readback, string text) { var (threw, mismatch) = Read(readback); Check(!threw && mismatch is not null && mismatch.Contains(text, StringComparison.Ordinal), name, mismatch ?? "matched"); }
    static ObservedWallAttach Ids(params string[] ids) => new(WallUid, "top", CommandRulesWallAttach.AttachmentIdsSource, ids, null);

    static void Readback()
    {
        Matches("the roof among the top attachments matches", () => CommandReadbackWallAttach.Attach(RoofUid, "top", Ids(FloorUid, RoofUid)));
        Matches("the target is compared ignoring case", () => CommandReadbackWallAttach.Attach(RoofUid, "top", Ids(RoofUid.ToUpperInvariant())));
        Differs("another attachment only is a mismatch", () => CommandReadbackWallAttach.Attach(RoofUid, "top", Ids(FloorUid)), "the wall's top attachments are [" + FloorUid + "], expected them to contain " + RoofUid);
        Differs("no attachment is a mismatch", () => CommandReadbackWallAttach.Attach(RoofUid, "top", Ids()), "the wall's top attachments are [], expected them to contain " + RoofUid);
        Differs("a readback of the other end is a mismatch", () => CommandReadbackWallAttach.Attach(RoofUid, "base", Ids(RoofUid)), "the readback is for the wall's top, expected its base");
        Matches("the attached flag set matches when no ids can be read", () => CommandReadbackWallAttach.Attach(RoofUid, "top", new ObservedWallAttach(WallUid, "top", CommandRulesWallAttach.AttachedFlagSource, null, true)));
        Differs("the attached flag clear is a mismatch", () => CommandReadbackWallAttach.Attach(RoofUid, "top", new ObservedWallAttach(WallUid, "top", CommandRulesWallAttach.AttachedFlagSource, null, false)), "the wall's top is not attached");
        Differs("nothing readable is a mismatch", () => CommandReadbackWallAttach.Attach(RoofUid, "top", new ObservedWallAttach(WallUid, "top", null, null, null)), "attachments cannot be read");
    }

    static void Json()
    {
        var text = Safe("readback JSON", () => CommandReadbackWallAttach.AttachJson(RoofUid, Ids(RoofUid)));
        var json = text is null ? null : JsonNode.Parse(text)?["wall_attach"]?.AsObject();
        Check(json is not null && json.Select(member => member.Key).SequenceEqual(new[] { "wall_unique_id", "target_unique_id", "location", "attachment_source", "attachment_unique_ids", "attached", "target_attached" })
            && (string?)json["wall_unique_id"] == WallUid && (string?)json["target_unique_id"] == RoofUid && (string?)json["location"] == "top" && (string?)json["attachment_source"] == "attachment_ids"
            && json["attachment_unique_ids"]?.AsArray().Select(node => (string?)node).SequenceEqual(new[] { RoofUid }) == true && (bool?)json["attached"] == true && (bool?)json["target_attached"] == true,
            "the readback JSON names the wall, the target, the end, where the attachments were read, the attachments and whether the target is among them", text ?? "");
        var flag = Safe("readback JSON from the flag", () => CommandReadbackWallAttach.AttachJson(RoofUid, new ObservedWallAttach(WallUid, "base", CommandRulesWallAttach.AttachedFlagSource, null, true)));
        var flagged = flag is null ? null : JsonNode.Parse(flag)?["wall_attach"]?.AsObject();
        Check(flagged is not null && flagged.ContainsKey("attachment_unique_ids") && flagged["attachment_unique_ids"] is null && flagged.ContainsKey("target_attached") && flagged["target_attached"] is null && (bool?)flagged["attached"] == true && (string?)flagged["attachment_source"] == "attached_flag",
            "a flag-only readback says attached but leaves the ids and target_attached null, not made up", flag ?? "");
    }

    static void NativeSource()
    {
        var root = Root();
        var path = root is null ? null : Path.Combine(root, "runtimes", "revit-native", "CommandsExecutorWallAttach.cs");
        var text = path is not null && File.Exists(path) ? File.ReadAllText(path) : "";
        var plan = text.IndexOf("new WritePlan(", StringComparison.Ordinal);
        Check(text.Contains("\"AddAttachment\"", StringComparison.Ordinal) && text.Contains("\"GetAttachmentIds\"", StringComparison.Ordinal) && text.Contains("\"Autodesk.Revit.DB.AttachmentLocation\"", StringComparison.Ordinal)
            && new[] { "CommandRulesWallAttach.CheckWall(", "CommandRulesWallAttach.CheckTarget(", "CommandRulesWallAttach.CheckApi(" }.All(call => text.IndexOf(call, StringComparison.Ordinal) is var at && at >= 0 && at < plan)
            && text.Contains("CommandReadbackWallAttach.Attach(", StringComparison.Ordinal) && text.Contains("CommandReadbackWallAttach.AttachJson(", StringComparison.Ordinal)
            && text.Contains("is RoofBase", StringComparison.Ordinal) && text.Contains("is Floor", StringComparison.Ordinal) && text.Contains("WALL_TOP_IS_ATTACHED", StringComparison.Ordinal),
            "the wall attach executor checks the wall, the target and the API before its write plan, attaches through AddAttachment and reads the attachments back", path ?? "source not found");
        Check(text.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(text, @"\bnew\s+(Transaction|TransactionGroup|SubTransaction)\b"), "the wall attach executor opens no transaction of its own: the one write transaction is WritePlan's", path ?? "source not found");
        var dispatch = root is null ? "" : File.ReadAllText(Path.Combine(root, "runtimes", "revit-native", "CommandsExecutor.cs"));
        Check(dispatch.Contains("WallAttachArgs wallAttach => WallAttachWrite(d, wallAttach)", StringComparison.Ordinal), "the add-in dispatches wall.attach to its write plan");
    }

    static void Documents()
    {
        var root = Root();
        var playbook = root is null ? "" : File.ReadAllText(Path.Combine(root, "docs", "revit-playbook.md"));
        var at = playbook.IndexOf("- **Wall attach**", StringComparison.Ordinal);
        var next = at < 0 ? -1 : playbook.IndexOf("\n- **", at + 1, StringComparison.Ordinal);
        var paragraph = at < 0 ? "" : next < 0 ? playbook[at..] : playbook[at..next];
        Check(new[] { "`wall.attach", "2025.3", "`attach_api_unavailable`", "`target_not_roof_or_floor`", "`enlazar`" }.All(text => paragraph.Contains(text, StringComparison.Ordinal)),
            "the playbook has a wall attach paragraph: the Revit version it needs, what is refused and the owner group", paragraph.Length > 0 ? "" : "paragraph not found");
    }

    static void Census()
    {
        var root = Root();
        JsonNode? census = null;
        try { census = root is null ? null : JsonNode.Parse(File.ReadAllText(Path.Combine(root, "capabilities", "revit-parity-census.json"))); }
        catch (Exception error) when (error is IOException or JsonException) { }
        var entries = census?["entries"]?.AsArray().OfType<JsonObject>().ToArray() ?? Array.Empty<JsonObject>();
        var attach = entries.FirstOrDefault(entry => (string?)entry["id"] == "arch.wall.attach_top_base");
        var commands = attach?["commands"]?.AsArray().Select(node => (string?)node).ToArray() ?? Array.Empty<string?>();
        var evidence = attach?["evidence"]?.AsArray().Select(node => (string?)node).ToArray() ?? Array.Empty<string?>();
        Check(commands.SequenceEqual(new[] { Command }) && (string?)attach?["state"] == "compiled" && evidence.Contains("tests/revit-commands/CatalogueWallAttach.cs") && evidence.Contains("runtimes/revit-native/CommandsExecutorWallAttach.cs")
            && ((string?)attach?["notes"] ?? "").Contains("P9-81", StringComparison.Ordinal),
            "census arch.wall.attach_top_base: wall.attach, compiled, with its tests and executor", attach?.ToJsonString() ?? "missing");
        Check(entries.Count(entry => entry["commands"]?.AsArray().Any(node => (string?)node == Command) == true) == 1, "wall.attach is in one census entry only");
    }
}
