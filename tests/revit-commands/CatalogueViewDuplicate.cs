using Bim.Core;
using Bim.Revit;
using System.Text.Json;
using System.Text.Json.Nodes;
// view.duplicate (P9-15) contract oracle: catalogue entry, binding and refusals, the guarded client path, command.batch
// steps and the Autodesk-free rules, readback and JSON of runtimes/revit-native/CommandsViewDuplicate.cs. No Revit is
// involved: a passing run is unit-tested evidence only; CommandsExecutorViewDuplicate.cs is compiled, not run.
static class CatalogueViewDuplicateChecks
{
    const string Uid = "60f91daf-3dd7-4283-a86d-24137b73f3da-0001fd0b";
    const string LevelUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000137";
    const string SourceUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000e11";
    const string CopyUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000e12";
    const string TypeUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000906";
    const string TemplateUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000a02";
    const string FixturePath = @"C:\Repo\.bim\native-runs\run-1\BIM-Agentic-Test.rvt";
    const string RealPath = @"C:\Projects\Real\Tower.rvt";
    const string Command = "view.duplicate";

    static Action<bool, string, string> check = (_, _, _) => { };
    static void Check(bool condition, string name, string detail = "") => check(condition, name, detail);

    static JsonObject Envelope(JsonNode args, string command = Command, string path = FixturePath) => new()
    {
        ["protocol_version"] = 1,
        ["operation_id"] = "op-duplicate",
        ["document"] = new JsonObject { ["path"] = path, ["unique_id"] = Uid },
        ["command"] = command,
        ["args"] = args.DeepClone(),
    };
    static JsonObject Args(string mode = "duplicate") => new() { ["view"] = "floor_plan: Level 1", ["mode"] = mode };
    static JsonObject With(string member, JsonNode? value)
    {
        var args = Args();
        if (value is null) args.Remove(member); else args[member] = value;
        return args;
    }

    static RevitCommandException? Thrown(Action action)
    {
        try { action(); return null; }
        catch (RevitCommandException error) { return error; }
    }
    static RevitCommandArgs Parse(JsonObject args) => RevitCommandProtocol.Parse(Envelope(args).ToJsonString()).Args;
    static void Refuses(string name, Action action, string code, string field, string detail = "")
    {
        var error = Thrown(action);
        Check(error is not null && error.Code == code && error.Field == field && (error.Detail ?? "").Contains(detail, StringComparison.Ordinal), name, error is null ? "accepted" : error.Code + " at " + error.Field + " (" + error.Detail + ")");
    }
    static void Rejects(string name, JsonObject args, string field) => Refuses(name, () => Parse(args), RevitCommandCodes.ArgsInvalid, field);

    public static void Run(Action<bool, string, string> checker)
    {
        check = checker;
        Contract();
        ClientPath();
        Rules();
        Readback();
        Json();
    }

    static void Contract()
    {
        var spec = RevitCommandCatalogue.ViewDuplicates.Single();
        Check(spec is { Name: Command, ToolName: "revit_view_duplicate", Writes: true } && ReferenceEquals(RevitCommandCatalogue.Find(Command), spec)
            && RevitCommandCatalogue.BatchStepCommands.Contains(spec) && !RevitCommandCatalogue.IsDestructive(Command) && !RevitCommandCatalogue.WritesFiles(Command), "the catalogue has the additive write and batch step view.duplicate");
        string? problem = null;
        try { using var schema = JsonDocument.Parse(spec.ArgsSchemaJson); RevitCommandSchema.CheckSupported(schema.RootElement); }
        catch (Exception error) when (error is JsonException or InvalidOperationException) { problem = error.Message; }
        Check(problem is null, "view.duplicate args schema uses only enforced keywords", problem ?? "");
        Check(RevitViewDuplicateCodes.ModeNotAllowed == "view_duplicate_mode_not_allowed" && !RevitCommandCodes.ClientSide.Contains(RevitViewDuplicateCodes.ModeNotAllowed), "a mode the view does not allow has a code of its own, never answered by the client");

        foreach (var mode in new[] { "duplicate", "with_detailing", "as_dependent" })
            Check(Parse(Args(mode)) is ViewDuplicateArgs { View: "floor_plan: Level 1", Name: null } bound && bound.Mode == mode, "mode " + mode + " binds without a name");
        Check(Parse(With("name", "Planta cotas")) is ViewDuplicateArgs { Name: "Planta cotas" }, "the name binds");
        Rejects("no view", With("view", null), "args.view");
        Rejects("an empty view", With("view", ""), "args.view");
        Rejects("no mode", With("mode", null), "args.mode");
        foreach (var mode in new[] { "dependent", "Duplicate", "" }) Rejects("mode '" + mode + "'", Args(mode), "args.mode");
        foreach (var name in new[] { "A:B", "A{B", " A", "   ", "", new string('n', 257) })
            Rejects("view name '" + name[..Math.Min(5, name.Length)] + "' refused", With("name", name), "args.name");
        Rejects("a scale is not accepted", With("scale", 50), "args.scale");
    }

    static void ClientPath()
    {
        var policy = new RevitCommandPolicy(new[] { @"C:\Repo\.bim\native-runs" });
        var forwarded = new List<string>();
        string? Transport(string pipe, string line) { forwarded.Add(line); return null; }
        var noLinks = new RevitFileSystemProbe(_ => false, _ => null);
        Check(RevitCommandService.Run("bim-agentic-os-2025-4242", Envelope(Args()).ToJsonString(), policy, Transport, noLinks).Forwarded && forwarded.Count == 1, "view.duplicate on an enabled copy is forwarded");
        var refused = RevitCommandService.Run("bim-agentic-os-2025-4242", Envelope(Args(), path: RealPath).ToJsonString(), policy, Transport, noLinks);
        Check(refused.IsError && !refused.Forwarded && forwarded.Count == 1 && (string?)JsonNode.Parse(refused.Line)!["code"] == RevitCommandCodes.DocumentNotEnabled, "view.duplicate on a real project is document_not_enabled and never forwarded", refused.Line);
        JsonObject Batch(JsonObject args) => new() { ["steps"] = new JsonArray(new JsonObject { ["operation_id"] = "s-0", ["command"] = Command, ["args"] = args }) };
        Check(RevitCommandProtocol.Parse(Envelope(Batch(Args()), "command.batch").ToJsonString()).Args is CommandBatchArgs { Steps: [{ Args: ViewDuplicateArgs }] }, "view.duplicate binds as a command.batch step");
        Refuses("a bad name is refused under its step", () => RevitCommandProtocol.Parse(Envelope(Batch(With("name", "A:B")), "command.batch").ToJsonString()), RevitCommandCodes.ArgsInvalid, "args.steps[0].args.name");
    }

    static void Rules()
    {
        Check(CommandRulesViewDuplicate.RevitOption("duplicate") == "Duplicate" && CommandRulesViewDuplicate.RevitOption("with_detailing") == "WithDetailing" && CommandRulesViewDuplicate.RevitOption("as_dependent") == "AsDependent", "each mode is its ViewDuplicateOption");

        Check(CommandRulesViewDuplicate.Kind("FloorPlan") == "floor_plan" && CommandRulesViewDuplicate.Kind("ThreeD") == "3d" && CommandRulesViewDuplicate.Kind("DraftingView") == "drafting" && CommandRulesViewDuplicate.Kind("Legend") == "legend", "the kinds are those of view.export_pdf");
        Check(Thrown(() => CommandRulesViewDuplicate.CheckSource("FloorPlan", false)) is null, "a floor plan can be a source");
        Refuses("a view template", () => CommandRulesViewDuplicate.CheckSource("FloorPlan", true), RevitCommandCodes.ArgsInvalid, "args.view", "template");
        foreach (var viewType in new[] { "DrawingSheet", "Schedule", "ProjectBrowser" })
            Refuses("a " + viewType, () => CommandRulesViewDuplicate.CheckSource(viewType, false), RevitCommandCodes.ArgsInvalid, "args.view", viewType);

        foreach (var hidden in new[] { "OST_Constraints", "OST_WeakDims" })
            Check(!CommandRulesViewDuplicate.CountsAsAnnotation(true, hidden), "a dimension of " + hidden + " (a lock or an automatic sketch dimension) is not an annotation");
        Check(CommandRulesViewDuplicate.CountsAsAnnotation(true, "OST_Dimensions") && CommandRulesViewDuplicate.CountsAsAnnotation(true, "OST_DoorTags") && CommandRulesViewDuplicate.CountsAsAnnotation(true, null) && !CommandRulesViewDuplicate.CountsAsAnnotation(false, "OST_Dimensions"), "other elements of the annotation classes count, and only those");

        Check(Thrown(() => CommandRulesViewDuplicate.CheckMode("as_dependent", new[] { "duplicate", "as_dependent" }, "floor_plan: Level 1")) is null, "a mode Revit allows passes");
        Refuses("a mode the view does not allow names the view and what it allows", () => CommandRulesViewDuplicate.CheckMode("as_dependent", new[] { "duplicate", "with_detailing" }, "3d: {3D}"), RevitViewDuplicateCodes.ModeNotAllowed, "args.mode", "as_dependent for 3d: {3D}; it allows duplicate, with_detailing");
        Refuses("a view that allows no mode", () => CommandRulesViewDuplicate.CheckMode("duplicate", Array.Empty<string>(), "legend: L"), RevitViewDuplicateCodes.ModeNotAllowed, "args.mode", "no mode");
    }

    static readonly ObservedView Source = new(SourceUid, "FloorPlan", TypeUid, "Level 1", 50, null, false, LevelUid);
    static ObservedViewDuplicate Copy(string? primary = null, int detailing = 0) => new(Source with { UniqueId = CopyUid, Name = "Planta cotas" }, primary, detailing);

    static string? Compare(string mode, ObservedViewDuplicate observed, ObservedView? source = null, int sourceDetailing = 3, string? name = "Planta cotas") =>
        CommandReadbackViewDuplicate.Duplicate(new ViewDuplicateArgs("Level 1", mode, name), source ?? Source, sourceDetailing, observed);

    static void Readback()
    {
        void Matches(string name, string? mismatch) => Check(mismatch is null, name, mismatch ?? "");
        void Differs(string name, string? mismatch, string text) => Check(mismatch is not null && mismatch.Contains(text, StringComparison.Ordinal), name, mismatch ?? "matched");
        Matches("a plain duplicate without annotations matches", Compare("duplicate", Copy()));
        Matches("a duplicate with the annotations of its source matches", Compare("with_detailing", Copy(detailing: 3)));
        Matches("a dependent view of the source matches", Compare("as_dependent", Copy(SourceUid)));
        Matches("with_detailing of a view without annotations matches", Compare("with_detailing", Copy(), sourceDetailing: 0));

        Differs("the source itself is not a duplicate", Compare("duplicate", Copy() with { View = Source }, name: null), "source view");
        Differs("a plain duplicate with annotations is a mismatch", Compare("duplicate", Copy(detailing: 3)), "3 annotations");
        // What Revit does not copy cannot be copied by asking again: the view is kept and the reply warns.
        foreach (var copied in new[] { 0, 2 })
        {
            Matches("with_detailing that copied " + copied + " of 3 annotations keeps the view", Compare("with_detailing", Copy(detailing: copied)));
            var warnings = CommandReadbackViewDuplicate.Warnings("with_detailing", 3, copied);
            Check(warnings.Count == 1 && warnings[0].Contains(copied + " of the 3 annotations", StringComparison.Ordinal), "and warns with both counts", string.Join("; ", warnings));
        }
        foreach (var (mode, had, has) in new[] { ("with_detailing", 3, 3), ("with_detailing", 0, 0), ("duplicate", 3, 0), ("as_dependent", 3, 0) })
            Check(CommandReadbackViewDuplicate.Warnings(mode, had, has).Count == 0, mode + " with " + has + " of " + had + " annotations has nothing to warn about");
        foreach (var mode in new[] { "duplicate", "with_detailing" })
            Differs(mode + " that made a dependent view is a mismatch", Compare(mode, Copy(SourceUid, mode == "duplicate" ? 0 : 3)), "dependent");
        Differs("as_dependent without a primary view is a mismatch", Compare("as_dependent", Copy()), "primary view is none");
        Differs("as_dependent of another primary view is a mismatch", Compare("as_dependent", Copy(Uid)), Uid);

        ObservedViewDuplicate Changed(Func<ObservedView, ObservedView> change) => Copy() with { View = change(Copy().View) };
        Differs("another name", Compare("duplicate", Changed(view => view with { Name = "Level 1 Copy 1" })), "Planta cotas");
        Matches("without a name Revit names the view", Compare("duplicate", Changed(view => view with { Name = "Level 1 Copy 1" }), name: null));
        Differs("another view type", Compare("duplicate", Changed(view => view with { ViewType = "CeilingPlan" })), "FloorPlan");
        Differs("another view family type", Compare("duplicate", Changed(view => view with { TypeUid = Uid })), "type");
        Differs("another level", Compare("duplicate", Changed(view => view with { LevelUid = Uid })), "level");
        Differs("another scale", Compare("duplicate", Changed(view => view with { Scale = 100 })), "1:50");
        Differs("a lost view template", Compare("duplicate", Copy(), Source with { TemplateUid = TemplateUid }), "template");
        Matches("a template Revit added may set another scale", Compare("duplicate", Changed(view => view with { TemplateUid = TemplateUid, Scale = 100 })));
    }

    static void Json()
    {
        var plain = JsonNode.Parse(CommandReadbackViewDuplicate.DuplicateJson(SourceUid, 3, Copy()))!["view"]!;
        Check((string?)plain["unique_id"] == CopyUid && (string?)plain["name"] == "Planta cotas" && (string?)plain["view_type"] == "FloorPlan" && (string?)plain["type_unique_id"] == TypeUid && (int?)plain["scale"] == 50 && (string?)plain["level_unique_id"] == LevelUid, "readback JSON of the new view", plain.ToJsonString());
        Check((string?)plain["source_view_unique_id"] == SourceUid && plain.AsObject().ContainsKey("primary_view_unique_id") && plain["primary_view_unique_id"] is null && (int?)plain["annotations"] == 0 && (int?)plain["source_annotations"] == 3, "an independent duplicate has no primary view", plain.ToJsonString());
        var dependent = JsonNode.Parse(CommandReadbackViewDuplicate.DuplicateJson(SourceUid, 3, Copy(Uid, 2)))!["view"]!;
        Check((string?)dependent["primary_view_unique_id"] == Uid && (int?)dependent["annotations"] == 2, "the primary view and the annotations are the ones read", dependent.ToJsonString());
    }
}
