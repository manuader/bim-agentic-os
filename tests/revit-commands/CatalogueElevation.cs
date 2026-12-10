using Bim.Core;
using Bim.Revit;
using System.Text.Json;
using System.Text.Json.Nodes;
// view.create_elevation (P9-14) contract oracle: catalogue entry, binding and refusals, the guarded client path,
// command.batch steps and the Autodesk-free rules, readback and JSON of runtimes/revit-native/CommandsElevation.cs. No
// Revit is involved: a passing run is unit-tested evidence only; CommandsExecutorElevation.cs is compiled, not run.
static class CatalogueElevationChecks
{
    const string Uid = "60f91daf-3dd7-4283-a86d-24137b73f3da-0001fd0b";
    const string LevelUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000137";
    const string PlanUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000e11";
    const string PlanName = "Planta baja - obra";
    const string TypeUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000906";
    const string TemplateUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000a02";
    const string MarkerUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-0003f100";
    const string ViewUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-0003f20";
    const string FixturePath = @"C:\Repo\.bim\native-runs\run-1\BIM-Agentic-Test.rvt";
    const string RealPath = @"C:\Projects\Real\Tower.rvt";
    const string Command = "view.create_elevation";

    static Action<bool, string, string> check = (_, _, _) => { };
    static void Check(bool condition, string name, string detail = "") => check(condition, name, detail);
    // Lengths are held in metres.
    static bool Near(double a, double b) => Math.Abs(a - b) <= 1e-6;

    static JsonObject Envelope(JsonNode args, string command = Command, string path = FixturePath) => new()
    {
        ["protocol_version"] = 1,
        ["operation_id"] = "op-elevation",
        ["document"] = new JsonObject { ["path"] = path, ["unique_id"] = Uid },
        ["command"] = command,
        ["args"] = args.DeepClone(),
    };
    static JsonObject Side(string looking, string? name = null)
    {
        var side = new JsonObject { ["looking"] = looking };
        if (name is not null) side["name"] = name;
        return side;
    }
    static JsonObject Args(params JsonObject[] sides) => new() { ["level"] = "Level 1", ["point"] = new JsonArray(1000, -2000.5), ["sides"] = new JsonArray(sides) };
    static JsonObject With(string member, JsonNode? value)
    {
        var args = Args(Side("north"));
        if (value is null) args.Remove(member); else args[member] = value;
        return args;
    }

    static RevitCommandException? Thrown(Action action)
    {
        try { action(); return null; }
        catch (RevitCommandException error) { return error; }
    }
    static ViewElevationCreateArgs? Accepts(string name, JsonObject args)
    {
        ViewElevationCreateArgs? bound = null;
        var error = Thrown(() => bound = RevitCommandProtocol.Parse(Envelope(args).ToJsonString()).Args as ViewElevationCreateArgs);
        Check(bound is not null, name, error is null ? "" : error.Code + " at " + error.Field + " (" + error.Detail + ")");
        return bound;
    }
    static void Refuses(string name, Action action, string code, string field)
    {
        var error = Thrown(action);
        Check(error is not null && error.Code == code && error.Field == field, name, error is null ? "accepted" : error.Code + " at " + error.Field + " (" + error.Detail + ")");
    }
    static void Rejects(string name, JsonObject args, string field, string code = RevitCommandCodes.ArgsInvalid) =>
        Refuses(name, () => RevitCommandProtocol.Parse(Envelope(args).ToJsonString()), code, field);

    public static void Run(Action<bool, string, string> checker)
    {
        check = checker;
        Catalogue();
        Binding();
        ClientPath();
        Rules();
        Readback();
        Json();
    }

    static void Catalogue()
    {
        var spec = RevitCommandCatalogue.Elevations.Single();
        Check(spec is { Name: Command, ToolName: "revit_view_create_elevation", Writes: true } && ReferenceEquals(RevitCommandCatalogue.Find(Command), spec)
            && RevitCommandCatalogue.BatchStepCommands.Contains(spec) && !RevitCommandCatalogue.IsDestructive(Command) && !RevitCommandCatalogue.WritesFiles(Command), "the catalogue has the additive write and batch step view.create_elevation");
        string? problem = null;
        try { using var schema = JsonDocument.Parse(spec.ArgsSchemaJson); RevitCommandSchema.CheckSupported(schema.RootElement); }
        catch (Exception error) when (error is JsonException or InvalidOperationException) { problem = error.Message; }
        Check(problem is null, "view.create_elevation args schema uses only enforced keywords", problem ?? "");
        Check(!RevitCommandCodes.ClientSide.Contains(RevitElevationCodes.SideMismatch) && !RevitCommandCodes.ExecutorReserved.Contains(RevitElevationCodes.SideMismatch), "the side mismatch has a code of its own, never answered by the client");
    }

    static void Binding()
    {
        var one = Accepts("one side accepted", Args(Side("north")));
        Check(one is { Level: "Level 1", Sides: [{ Looking: "north", Name: null }] } && one.Options == new ViewOptions(null, null, null, null) && Near(one.Point.X.Millimetres, 1000) && Near(one.Point.Y.Millimetres, -2000.5), "level, point in millimetres and side bind with no options");
        var full = Args(Side("south", "Fachada norte"), Side("west"), Side("north", "Fachada sur"), Side("east", "Fachada oeste"));
        full["type"] = "Building Elevation";
        full["scale"] = 50;
        var four = Accepts("four sides accepted", full);
        Check(four is { Options: { Type: "Building Elevation", Scale: 50, Template: null } } && four.Sides.Select(side => side.Looking).SequenceEqual(new[] { "south", "west", "north", "east" }) && four.Sides.Select(side => side.Name).SequenceEqual(new[] { "Fachada norte", null, "Fachada sur", "Fachada oeste" }), "the sides keep the request order with their names");
        Check(Accepts("a view template accepted", With("view_template", TemplateUid)) is { Options: { Template: TemplateUid, Scale: null } }, "a view template binds");

        Rejects("no side", Args(), "args.sides");
        Rejects("missing sides", With("sides", null), "args.sides");
        Rejects("five sides", Args(Side("north"), Side("south"), Side("east"), Side("west"), Side("north")), "args.sides");
        Rejects("a repeated side names the second one", Args(Side("north", "A"), Side("south", "B"), Side("north", "C")), "args.sides[2].looking");
        Rejects("an unknown direction", Args(Side("up")), "args.sides[0].looking");
        Rejects("a side without direction", Args(new JsonObject { ["name"] = "A" }), "args.sides[0].looking");
        Rejects("two sides with one name ignoring case", Args(Side("north", "Fachada"), Side("south", "FACHADA")), "args.sides[1].name");
        foreach (var name in new[] { "A:B", "A{B", " A", "   ", "", new string('n', 257) })
            Rejects("view name '" + name[..Math.Min(5, name.Length)] + "' refused", Args(Side("east"), Side("north", name)), "args.sides[1].name");
        Rejects("a name for all sides is not accepted", With("name", "Fachada"), "args.name");
        Rejects("no point", With("point", null), "args.point");
        Rejects("a point with a height", With("point", new JsonArray(0, 0, 0)), "args.point");
        Rejects("a point beyond 1e8 mm", With("point", new JsonArray(0, 2e8)), "args.point[1]", RevitCommandCodes.LengthInvalid);
        Rejects("no level", With("level", null), "args.level");
        foreach (var scale in new[] { 0, 24001 }) Rejects("scale " + scale, With("scale", scale), "args.scale");
        var both = With("scale", 50);
        both["view_template"] = TemplateUid;
        Rejects("a scale with a view template", both, "args.scale");
    }

    static void ClientPath()
    {
        var policy = new RevitCommandPolicy(new[] { @"C:\Repo\.bim\native-runs" });
        var forwarded = new List<string>();
        string? Transport(string pipe, string line) { forwarded.Add(line); return null; }
        var noLinks = new RevitFileSystemProbe(_ => false, _ => null);
        Check(RevitCommandService.Run("bim-agentic-os-2025-4242", Envelope(Args(Side("north"))).ToJsonString(), policy, Transport, noLinks).Forwarded && forwarded.Count == 1, "view.create_elevation on an enabled copy is forwarded");
        var refused = RevitCommandService.Run("bim-agentic-os-2025-4242", Envelope(Args(Side("north")), path: RealPath).ToJsonString(), policy, Transport, noLinks);
        Check(refused.IsError && !refused.Forwarded && forwarded.Count == 1 && (string?)JsonNode.Parse(refused.Line)!["code"] == RevitCommandCodes.DocumentNotEnabled, "view.create_elevation on a real project is document_not_enabled and never forwarded", refused.Line);
        JsonObject Batch(JsonObject args) => new() { ["steps"] = new JsonArray(new JsonObject { ["operation_id"] = "s-0", ["command"] = Command, ["args"] = args }) };
        Check(RevitCommandProtocol.Parse(Envelope(Batch(Args(Side("north"))), "command.batch").ToJsonString()).Args is CommandBatchArgs { Steps: [{ Args: ViewElevationCreateArgs }] }, "view.create_elevation binds as a command.batch step");
        Refuses("a repeated side is refused under its step", () => RevitCommandProtocol.Parse(Envelope(Batch(Args(Side("north"), Side("north"))), "command.batch").ToJsonString()), RevitCommandCodes.ArgsInvalid, "args.steps[0].args.sides[1].looking");
    }

    static Vec3 Toward(string looking) => looking switch { "north" => new(0, -1, 0), "south" => new(0, 1, 0), "east" => new(-1, 0, 0), _ => new(1, 0, 0) };

    static void Rules()
    {
        foreach (var looking in RevitElevationRules.Directions)
            Check(CommandRulesElevation.Looking(Toward(looking)) == looking, "a view whose ViewDirection points back from the " + looking + " looks " + looking);
        var slanted = new Vec3(Math.Sqrt(0.5), Math.Sqrt(0.5), 0);
        Check(CommandRulesElevation.Looking(slanted) is null && CommandRulesElevation.Looking(new Vec3(0, 0, 1)) is null && CommandRulesElevation.Looking(new Vec3(0, -0.9999, 0.0141)) is null, "a view along no project axis has no direction name");
        Check(RevitElevationRules.Directions.Select(CommandRulesElevation.MarkerIndex).OrderBy(index => index).SequenceEqual(new[] { 0, 1, 2, 3 }), "the four directions use the four sides of the marker");

        var side = new ElevationSide("north", "Norte");
        Check(Thrown(() => CommandRulesElevation.CheckSide(side, Toward("north"), "args.sides[2]")) is null, "a view that looks as asked passes");
        Refuses("a view that looks the other way", () => CommandRulesElevation.CheckSide(side, Toward("south"), "args.sides[2]"), RevitElevationCodes.SideMismatch, "args.sides[2].looking");
        Check(Thrown(() => CommandRulesElevation.CheckSide(side, Toward("south"), "args.sides[0]"))?.Detail is { } detail && detail.Contains("looks south", StringComparison.Ordinal) && detail.Contains("not north", StringComparison.Ordinal), "the refusal says where the view looks and what was asked");
        Refuses("a view along no axis", () => CommandRulesElevation.CheckSide(side, slanted, "args.sides[0]"), RevitElevationCodes.SideMismatch, "args.sides[0].looking");

        var notCreated = CommandRulesElevation.NotCreated(side, PlanName, "The marker is not visible.");
        Check(notCreated.Code == RevitCommandCodes.TransactionFailed && new[] { "north", "'" + PlanName + "'", "The marker is not visible." }.All(text => notCreated.Detail!.Contains(text, StringComparison.Ordinal)), "a side Revit does not create names the side, the floor plan used and Revit's reason", notCreated.Detail ?? "");

        var sides = new[] { new ElevationSide("north", null), new ElevationSide("south", "Fachada") };
        Refuses("a name an elevation already has, ignoring case", () => CommandRulesElevation.CheckNamesFree(sides, new[] { "Norte", "FACHADA" }), RevitCommandCodes.ArgsInvalid, "args.sides[1].name");
        Check(Thrown(() => CommandRulesElevation.CheckNamesFree(sides, new[] { "Norte", "Sur" })) is null, "free names pass");

        var types = new[] { new ViewTypeCandidate(Uid, "Building Section", "Section"), new ViewTypeCandidate(TypeUid, "Building Elevation", "Elevation") };
        Check(CommandRulesViews.PickType(types, null, null, CommandRulesViews.ViewFamily("elevation"), "args.type") == 1, "the elevation type is picked by its view family");
        Refuses("a document without an elevation type", () => CommandRulesViews.PickType(types[..1], null, null, CommandRulesViews.ViewFamily("elevation"), "args.type"), RevitCommandCodes.ReferenceNotFound, "args.type");
        Refuses("a section type for an elevation", () => CommandRulesViews.PickType(types, "Building Section", null, CommandRulesViews.ViewFamily("elevation"), "args.type"), RevitCommandCodes.ArgsInvalid, "args.type");
        Refuses("a floor plan template for an elevation", () => CommandRulesViews.CheckTemplate("FloorPlan", CommandRulesViews.ViewType("elevation")), RevitCommandCodes.ArgsInvalid, "args.view_template");
    }

    static Point2 P(double x, double y) => new(Length.FromMillimetres(x), Length.FromMillimetres(y));
    static readonly ViewElevationCreateArgs Request = new("Level 1", P(1000, 2000), new[] { new ElevationSide("south", "Fachada norte"), new ElevationSide("west", null) }, new ViewOptions(null, null, null, 50));
    static readonly ObservedElevationMarker AtPoint = new(MarkerUid, 2, new PlanPoint(1000, 2000), null, null);
    static readonly ObservedElevationMarker InBox = new(MarkerUid, 2, null, new PlanPoint(400, 1300), new PlanPoint(1800, 2500));
    static ObservedElevation View(int n, string looking, string name) => new(new ObservedView(ViewUid + n, "Elevation", TypeUid, name, 50, null, false, null), Toward(looking), new Vec3(0, 0, 1), true);
    static readonly ObservedElevation[] Seen = { View(0, "south", "Fachada norte"), View(1, "west", "Elevation 1 - a") };

    static void Readback()
    {
        string? Compare(ObservedElevationMarker? marker = null, ObservedElevation? first = null) => CommandReadbackElevation.Elevation(Request, TypeUid, null, false, PlanName, marker ?? AtPoint, new[] { first ?? Seen[0], Seen[1] });
        void Differs(string name, string? mismatch, string text) => Check(mismatch is not null && mismatch.Contains(text, StringComparison.Ordinal), name, mismatch ?? "matched");
        Check(Compare() is null, "a marker and views read back as requested match", Compare() ?? "");

        Check(Compare(InBox) is null, "a marker without a location point matches when its box in the plan holds the point", Compare(InBox) ?? "");
        Differs("a marker at another point is a mismatch", Compare(AtPoint with { Point = new PlanPoint(1000, 2002) }), "2002");
        Differs("a marker at another point is a mismatch even when its box holds the point", Compare(InBox with { Point = new PlanPoint(0, 0) }), "(0, 0)");
        Differs("a box beside the point is a mismatch", Compare(InBox with { BoxMin = new PlanPoint(1100, 1300) }), "1100");
        Differs("a box above the point is a mismatch", Compare(InBox with { BoxMin = new PlanPoint(400, 2100) }), "2100");
        Differs("a marker whose position cannot be read is a mismatch", Compare(InBox with { BoxMin = null, BoxMax = null }), "cannot be read");
        Differs("the unreadable position names the floor plan to fix", Compare(InBox with { BoxMin = null, BoxMax = null }), "'" + PlanName + "'");
        Differs("a box beside the point names the floor plan it was read in", Compare(InBox with { BoxMin = new PlanPoint(1100, 1300) }), "'" + PlanName + "'");
        Differs("a marker with another number of views is a mismatch", Compare(AtPoint with { ViewCount = 3 }), "3 views");

        Differs("a view that looks another way is a mismatch", Compare(first: Seen[0] with { ViewDirection = Toward("north") }), "view direction");
        Differs("a tilted view is a mismatch", Compare(first: Seen[0] with { Up = new Vec3(0, 1, 0) }), "up direction");
        Differs("a view of another marker is a mismatch", Compare(first: Seen[0] with { OnMarker = false }), "marker");
        Differs("another name is a mismatch", Compare(first: Seen[0] with { View = Seen[0].View with { Name = "Elevation 1 - b" } }), "Fachada norte");
        Differs("another scale is a mismatch", Compare(first: Seen[0] with { View = Seen[0].View with { Scale = 100 } }), "1:50");
        Differs("another view family type is a mismatch", Compare(first: Seen[0] with { View = Seen[0].View with { TypeUid = Uid } }), "type");
        Differs("a section is a mismatch", Compare(first: Seen[0] with { View = Seen[0].View with { ViewType = "Section" } }), "Elevation");
        Differs("a lost view is a mismatch", CommandReadbackElevation.Elevation(Request, TypeUid, null, false, PlanName, AtPoint, Seen[..1]), "expected 2");
        Differs("swapped views are a mismatch", CommandReadbackElevation.Elevation(Request, TypeUid, null, false, PlanName, AtPoint, new[] { Seen[1], Seen[0] }), "elevation 0");
        // Without a scale in the request the documented 1:100 must hold, unless a template may control it.
        var unscaled = Request with { Options = new ViewOptions(null, null, null, null) };
        string? Scaled(int scale, bool typeHasDefaultTemplate) => CommandReadbackElevation.Elevation(unscaled, TypeUid, null, typeHasDefaultTemplate, PlanName, AtPoint, Seen.Select(view => view with { View = view.View with { Scale = scale } }).ToArray());
        Differs("another scale than the default is a mismatch when none was requested", Scaled(50, false), "expected 1:100");
        Check(Scaled(100, false) is null, "the default scale matches when none was requested", Scaled(100, false) ?? "");
        Check(Scaled(50, true) is null, "a view family type with a default template may set another scale", Scaled(50, true) ?? "");
        // One rule says which scale the views get and which one is checked.
        foreach (var (requested, templateUid, typeHasDefaultTemplate, effective) in new (int?, string?, bool, int?)[] { (null, null, false, 100), (50, null, false, 50), (null, TemplateUid, false, null), (null, null, true, null), (null, TemplateUid, true, null) })
        {
            var what = "scale " + (requested?.ToString() ?? "none") + ", view template " + (templateUid is null ? "none" : "requested") + ", type default template " + typeHasDefaultTemplate;
            var got = CommandRulesElevation.EffectiveScale(requested, templateUid is not null, typeHasDefaultTemplate);
            Check(got == effective, what + ": the effective scale is " + (effective?.ToString() ?? "left to the template"), got?.ToString() ?? "null");
            var scaled = Request with { Options = new ViewOptions(null, null, templateUid, requested) };
            string? At(int scale) => CommandReadbackElevation.Elevation(scaled, TypeUid, templateUid, typeHasDefaultTemplate, PlanName, AtPoint, Seen.Select(view => view with { View = view.View with { Scale = scale, TemplateUid = templateUid } }).ToArray());
            Check(At(effective ?? 75) is null && (At(20) is null) == (effective is null), what + ": the readback checks the effective scale", At(effective ?? 75) ?? "matched");
        }
        var template = Request with { Options = new ViewOptions(null, null, TemplateUid, null) };
        Differs("a template Revit did not apply is a mismatch", CommandReadbackElevation.Elevation(template, TypeUid, TemplateUid, false, PlanName, AtPoint, Seen), "template");
        Check(CommandReadbackElevation.Elevation(template, TypeUid, TemplateUid, false, PlanName, AtPoint, Seen.Select(view => view with { View = view.View with { TemplateUid = TemplateUid, Scale = 200 } }).ToArray()) is null, "with a template any scale it sets is accepted");
    }

    static void Json()
    {
        var json = JsonNode.Parse(CommandReadbackElevation.ElevationJson(LevelUid, PlanUid, AtPoint, Seen))!["elevation"]!;
        Check((string?)json["level_unique_id"] == LevelUid && (string?)json["plan_view_unique_id"] == PlanUid && (string?)json["marker"]!["unique_id"] == MarkerUid && (string?)json["marker"]!["point_source"] == "location" && json["marker"]!["point"]!.ToJsonString() == "[1000,2000]" && json["marker"]!["box_min"] is null, "readback JSON of the level, plan and marker", json.ToJsonString());
        var first = json["views"]![0]!;
        Check(json["views"]!.AsArray().Count == 2 && (string?)first["unique_id"] == ViewUid + 0 && (string?)first["name"] == "Fachada norte" && (string?)first["view_type"] == "Elevation" && (int?)first["scale"] == 50 && (string?)first["looking"] == "south" && first["view_direction"]!.ToJsonString() == "[0,1,0]" && (string?)json["views"]![1]!["looking"] == "west", "readback JSON of the views in request order", json.ToJsonString());
        // What is written is what was read, never the request.
        var other = JsonNode.Parse(CommandReadbackElevation.ElevationJson(LevelUid, PlanUid, InBox, new[] { Seen[0] with { ViewDirection = new Vec3(0.6, 0.8, 0) } }))!["elevation"]!;
        Check((string?)other["marker"]!["point_source"] == "plan_box" && other["marker"]!["point"]!.ToJsonString() == "[1100,1900]" && other["marker"]!["box_max"]!.ToJsonString() == "[1800,2500]" && other["views"]![0]!["looking"] is null && other["views"]![0]!["view_direction"]!.ToJsonString() == "[0.6,0.8,0]", "a marker read by its box gives the box and its centre, an oblique view no direction name", other.ToJsonString());
    }
}
