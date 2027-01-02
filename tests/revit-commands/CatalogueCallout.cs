using Bim.Core;
using Bim.Revit;
using System.Text.Json;
using System.Text.Json.Nodes;
// view.create_drafting and view.create_callout (P9-18) contract oracle: catalogue entries, binding and refusals, the
// guarded client path, command.batch steps and the Autodesk-free rules, readback and JSON of
// runtimes/revit-native/CommandsCallout.cs and the drafting family of CommandsViews.cs. No Revit is involved: a passing
// run is unit-tested evidence only; CommandsExecutorCallout.cs is compiled, not run.
static class CatalogueCalloutChecks
{
    const string Uid = "60f91daf-3dd7-4283-a86d-24137b73f3da-0001fd0b";
    const string LevelUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000137";
    const string PlanUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000e11";
    const string TypeUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000906";
    const string DetailTypeUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000907";
    const string TemplateUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000a02";
    const string CalloutUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-0003f300";
    const string FixturePath = @"C:\Repo\.bim\native-runs\run-1\BIM-Agentic-Test.rvt";
    const string RealPath = @"C:\Projects\Real\Tower.rvt";
    const string Drafting = "view.create_drafting", Callout = "view.create_callout";

    static Action<bool, string, string> check = (_, _, _) => { };
    static void Check(bool condition, string name, string detail = "") => check(condition, name, detail);
    static bool Near(double a, double b) => Math.Abs(a - b) <= 1e-6;
    static bool Near(Vec3 a, Vec3 b) => Near(a.X, b.X) && Near(a.Y, b.Y) && Near(a.Z, b.Z);

    static JsonObject Envelope(string command, JsonNode args, string path = FixturePath) => new()
    {
        ["protocol_version"] = 1,
        ["operation_id"] = "op-callout",
        ["document"] = new JsonObject { ["path"] = path, ["unique_id"] = Uid },
        ["command"] = command,
        ["args"] = args.DeepClone(),
    };
    static JsonArray Corners(params double[][] corners) => new(corners.Select(corner => (JsonNode?)new JsonArray(corner.Select(value => (JsonNode?)value).ToArray())).ToArray());
    static JsonObject Sheet() => new() { ["name"] = "Detalle encuentro", ["scale"] = 5 };
    static JsonObject Plan() => new() { ["parent"] = "floor_plan: Level 1", ["rectangle"] = Corners(new double[] { 4000, 3000 }, new double[] { 1000, 1000 }) };
    static JsonObject With(JsonObject args, string member, JsonNode? value)
    {
        if (value is null) args.Remove(member); else args[member] = value;
        return args;
    }

    static RevitCommandException? Thrown(Action action)
    {
        try { action(); return null; }
        catch (RevitCommandException error) { return error; }
    }
    static void Refuses(string name, Action action, string code, string field, string detail = "")
    {
        var error = Thrown(action);
        Check(error is not null && error.Code == code && error.Field == field && (error.Detail ?? "").Contains(detail, StringComparison.Ordinal), name, error is null ? "accepted" : error.Code + " at " + error.Field + " (" + error.Detail + ")");
    }
    static RevitCommandArgs Parse(string command, JsonObject args) => RevitCommandProtocol.Parse(Envelope(command, args).ToJsonString()).Args;
    static void Rejects(string name, string command, JsonObject args, string code, string field, string detail = "") => Refuses(name, () => Parse(command, args), code, field, detail);
    static T? Accepts<T>(string name, string command, JsonObject args) where T : RevitCommandArgs
    {
        T? bound = null;
        var error = Thrown(() => bound = Parse(command, args) as T);
        Check(bound is not null, name, error is null ? "" : error.Code + " at " + error.Field + " (" + error.Detail + ")");
        return bound;
    }

    public static void Run(Action<bool, string, string> checker)
    {
        check = checker;
        Contract();
        DraftingBinding();
        CalloutBinding();
        ClientPath();
        DraftingRules();
        Parents();
        CalloutTypes();
        Rectangles();
        Readback();
        Json();
    }

    static void Contract()
    {
        Check(RevitCommandCatalogue.Callouts.Select(spec => (spec.Name, spec.ToolName, spec.Writes)).SequenceEqual(new[] { (Drafting, "revit_view_create_drafting", true), (Callout, "revit_view_create_callout", true) })
            && RevitCommandCatalogue.Callouts.All(spec => ReferenceEquals(RevitCommandCatalogue.Find(spec.Name), spec) && RevitCommandCatalogue.BatchStepCommands.Contains(spec) && !RevitCommandCatalogue.IsDestructive(spec.Name) && !RevitCommandCatalogue.WritesFiles(spec.Name)),
            "the catalogue has the additive writes and batch steps view.create_drafting and view.create_callout");
        foreach (var spec in RevitCommandCatalogue.Callouts)
        {
            string? problem = null;
            try { using var schema = JsonDocument.Parse(spec.ArgsSchemaJson); RevitCommandSchema.CheckSupported(schema.RootElement); }
            catch (Exception error) when (error is JsonException or InvalidOperationException) { problem = error.Message; }
            Check(problem is null && !spec.ArgsSchemaJson.Contains('@'), spec.Name + " args schema uses only enforced keywords", problem ?? "");
        }
        Check(RevitCommandCatalogue.Find(Callout)!.ArgsSchemaJson.Contains("[x, y, z] for a section", StringComparison.Ordinal), "view.create_callout says how its corners map to each parent");
        var all = RevitCommandCatalogue.All.ToList();
        var detailAt = all.FindIndex(spec => spec.Name == "filled_region.create");
        Check(detailAt >= 0 && all.Skip(detailAt + 1).SequenceEqual(RevitCommandCatalogue.Callouts.Concat(RevitCommandCatalogue.SlabEdges).Concat(RevitCommandCatalogue.Arrays).Concat(RevitCommandCatalogue.Railings).Concat(RevitCommandCatalogue.WallOpenings).Concat(RevitCommandCatalogue.WallAttaches).Concat(RevitCommandCatalogue.FoundationSlabs).Concat(RevitCommandCatalogue.Batch)), "All lists the drafting and callout commands after the detail item commands (P9-16), then slab_edge.create (P9-19), element.array (P9-21) and railing.create (P9-20), before command.batch");
        Check(RevitCalloutCodes.ParentNotCalloutCapable == "view_cannot_hold_callout" && !RevitCommandCodes.ClientSide.Contains(RevitCalloutCodes.ParentNotCalloutCapable) && !RevitCommandCodes.ExecutorReserved.Contains(RevitCalloutCodes.ParentNotCalloutCapable)
            && RevitCalloutCodes.ParentNotCalloutCapable != RevitDetailItemCodes.ViewNotDetailCapable, "a parent without callouts has a code of its own, never answered by the client");
    }

    static void DraftingBinding()
    {
        Check(Accepts<ViewDraftingCreateArgs>("a drafting view is accepted", Drafting, Sheet()) is { Options: { Name: "Detalle encuentro", Scale: 5, Type: null, Template: null } }, "name and scale bind");
        Check(Accepts<ViewDraftingCreateArgs>("a drafting view with a type and template is accepted", Drafting, With(With(new JsonObject { ["name"] = "D2" }, "type", "Drafting View"), "view_template", TemplateUid)) is { Options: { Name: "D2", Type: "Drafting View", Template: TemplateUid, Scale: null } }, "type and template bind");
        Rejects("a drafting view without a name", Drafting, With(Sheet(), "name", null), RevitCommandCodes.ArgsInvalid, "args.name");
        foreach (var name in new[] { "A:B", "A|B", " A", "" })
            Rejects("drafting view name '" + name + "' refused", Drafting, With(Sheet(), "name", name), RevitCommandCodes.ArgsInvalid, "args.name");
        foreach (var scale in new[] { 0, 24001 }) Rejects("drafting scale " + scale, Drafting, With(Sheet(), "scale", scale), RevitCommandCodes.ArgsInvalid, "args.scale");
        Rejects("a scale with a view template", Drafting, With(Sheet(), "view_template", TemplateUid), RevitCommandCodes.ArgsInvalid, "args.scale");
        Rejects("a drafting view takes no level", Drafting, With(Sheet(), "level", "Level 1"), RevitCommandCodes.ArgsInvalid, "args.level");
    }

    static void CalloutBinding()
    {
        var plan = Accepts<ViewCalloutCreateArgs>("a plan callout is accepted", Callout, With(With(Plan(), "name", "Llamada A"), "scale", 20));
        Check(plan is { Parent: "floor_plan: Level 1", First.Z: null, Second.Z: null, Options: { Name: "Llamada A", Scale: 20, Type: null, Template: null } } && Near(plan.First.X.Millimetres, 4000) && Near(plan.Second.Y.Millimetres, 1000), "parent, corners in request order, name and scale bind");
        var section = Accepts<ViewCalloutCreateArgs>("a section callout is accepted", Callout, With(With(Plan(), "rectangle", Corners(new double[] { 1000, 800, 0 }, new double[] { 3000, -400, 2500 })), "type", "Detail"));
        Check(section is { Options.Type: "Detail", First.Z: { } z } && Near(z.Millimetres, 0) && section.Second.Z is { } top && Near(top.Millimetres, 2500), "corners in space bind with their height");
        Accepts<ViewCalloutCreateArgs>("corners in space that are flat as seen in no view yet are left to the add-in", Callout, With(Plan(), "rectangle", Corners(new double[] { 1000, 0, 0 }, new double[] { 1000, 500, 2500 })));

        Rejects("no parent", Callout, With(Plan(), "parent", null), RevitCommandCodes.ArgsInvalid, "args.parent");
        Rejects("no rectangle", Callout, With(Plan(), "rectangle", null), RevitCommandCodes.ArgsInvalid, "args.rectangle");
        Rejects("one corner", Callout, With(Plan(), "rectangle", Corners(new double[] { 0, 0 })), RevitCommandCodes.ArgsInvalid, "args.rectangle");
        Rejects("three corners", Callout, With(Plan(), "rectangle", Corners(new double[] { 0, 0 }, new double[] { 10, 10 }, new double[] { 20, 0 })), RevitCommandCodes.ArgsInvalid, "args.rectangle");
        Rejects("a corner of four numbers", Callout, With(Plan(), "rectangle", Corners(new double[] { 0, 0, 0, 0 }, new double[] { 10, 10 })), RevitCommandCodes.ArgsInvalid, "args.rectangle[0]");
        Rejects("[x, y] and [x, y, z] together", Callout, With(Plan(), "rectangle", Corners(new double[] { 0, 0 }, new double[] { 1000, 1000, 0 })), RevitCommandCodes.ArgsInvalid, "args.rectangle[1]", "all points");
        Rejects("a rectangle with no width", Callout, With(Plan(), "rectangle", Corners(new double[] { 1000, 1000 }, new double[] { 1000, 3000 })), RevitCommandCodes.LengthInvalid, "args.rectangle", "wide");
        Rejects("a rectangle 1.1 mm high", Callout, With(Plan(), "rectangle", Corners(new double[] { 1000, 1000 }, new double[] { 3000, 1001.1 })), RevitCommandCodes.LengthInvalid, "args.rectangle", "1.1 mm high");
        Accepts<ViewCalloutCreateArgs>("a rectangle 1.2 mm high is accepted", Callout, With(Plan(), "rectangle", Corners(new double[] { 1000, 1000 }, new double[] { 3000, 1001.2 })));
        Rejects("a rectangle wider than Revit's limit", Callout, With(Plan(), "rectangle", Corners(new double[] { -5_000_000, 0 }, new double[] { 5_000_000, 1000 })), RevitCommandCodes.LengthInvalid, "args.rectangle", "9144000");
        Rejects("a corner beyond 1e8 mm", Callout, With(Plan(), "rectangle", Corners(new double[] { 0, 2e8 }, new double[] { 10, 10 })), RevitCommandCodes.LengthInvalid, "args.rectangle[0][1]");
        Rejects("a height beyond 1e8 mm", Callout, With(Plan(), "rectangle", Corners(new double[] { 0, 0, 0 }, new double[] { 10, 10, -2e8 })), RevitCommandCodes.LengthInvalid, "args.rectangle[1][2]");
        Rejects("a callout name with a colon", Callout, With(Plan(), "name", "A:B"), RevitCommandCodes.ArgsInvalid, "args.name");
        Rejects("a callout scale of 0", Callout, With(Plan(), "scale", 0), RevitCommandCodes.ArgsInvalid, "args.scale");
        Rejects("a callout scale with a view template", Callout, With(With(Plan(), "scale", 20), "view_template", TemplateUid), RevitCommandCodes.ArgsInvalid, "args.scale");
        Rejects("a callout takes no level", Callout, With(Plan(), "level", "Level 1"), RevitCommandCodes.ArgsInvalid, "args.level");
    }

    static void ClientPath()
    {
        var policy = new RevitCommandPolicy(new[] { @"C:\Repo\.bim\native-runs" });
        var forwarded = new List<string>();
        string? Transport(string pipe, string line) { forwarded.Add(line); return null; }
        var noLinks = new RevitFileSystemProbe(_ => false, _ => null);
        foreach (var (command, args) in new[] { (Drafting, Sheet()), (Callout, Plan()) })
        {
            var before = forwarded.Count;
            Check(RevitCommandService.Run("bim-agentic-os-2025-4242", Envelope(command, args).ToJsonString(), policy, Transport, noLinks).Forwarded && forwarded.Count == before + 1, command + " on an enabled copy is forwarded");
            var refused = RevitCommandService.Run("bim-agentic-os-2025-4242", Envelope(command, args, RealPath).ToJsonString(), policy, Transport, noLinks);
            Check(refused.IsError && !refused.Forwarded && forwarded.Count == before + 1 && (string?)JsonNode.Parse(refused.Line)!["code"] == RevitCommandCodes.DocumentNotEnabled, command + " on a real project is document_not_enabled and never forwarded", refused.Line);
        }
        JsonObject Batch(string command, JsonObject args) => new() { ["steps"] = new JsonArray(new JsonObject { ["operation_id"] = "s-0", ["command"] = command, ["args"] = args }) };
        Check(RevitCommandProtocol.Parse(Envelope("command.batch", Batch(Drafting, Sheet())).ToJsonString()).Args is CommandBatchArgs { Steps: [{ Args: ViewDraftingCreateArgs }] }
            && RevitCommandProtocol.Parse(Envelope("command.batch", Batch(Callout, Plan())).ToJsonString()).Args is CommandBatchArgs { Steps: [{ Args: ViewCalloutCreateArgs }] }, "both bind as command.batch steps");
        Refuses("a flat rectangle is refused under its step", () => RevitCommandProtocol.Parse(Envelope("command.batch", Batch(Callout, With(Plan(), "rectangle", Corners(new double[] { 0, 0 }, new double[] { 0, 1000 })))).ToJsonString()), RevitCommandCodes.LengthInvalid, "args.steps[0].args.rectangle");
    }

    static void DraftingRules()
    {
        Check(CommandRulesViews.ViewFamily("drafting") == "Drafting" && CommandRulesViews.ViewType("drafting") == "DraftingView", "a drafting view is of the Drafting family and the DraftingView view type");
        var types = new[] { new ViewTypeCandidate(TypeUid, "Floor Plan", "FloorPlan"), new ViewTypeCandidate(DetailTypeUid, "Drafting View", "Drafting") };
        Check(CommandRulesViews.PickType(types, null, null, "Drafting", "args.type") == 1, "the only Drafting type is picked without a default");
        Refuses("a document without a Drafting type", () => CommandRulesViews.PickType(types[..1], null, null, "Drafting", "args.type"), RevitCommandCodes.ReferenceNotFound, "args.type", "no Drafting");
        Refuses("two Drafting types and none named", () => CommandRulesViews.PickType(types.Append(new ViewTypeCandidate(Uid, "Detalles", "Drafting")).ToArray(), null, null, "Drafting", "args.type"), RevitCommandCodes.ReferenceNotFound, "args.type", "pass args.type");
        Refuses("a floor plan type for a drafting view", () => CommandRulesViews.PickType(types, "Floor Plan", null, "Drafting", "args.type"), RevitCommandCodes.ArgsInvalid, "args.type");
        Refuses("a floor plan template for a drafting view", () => CommandRulesViews.CheckTemplate("FloorPlan", "DraftingView"), RevitCommandCodes.ArgsInvalid, "args.view_template");
        var observed = new ObservedView(CalloutUid, "DraftingView", DetailTypeUid, "Detalle encuentro", 5, null, false, null);
        var options = new ViewOptions(null, "Detalle encuentro", null, 5);
        Check(CommandReadbackViews.View("DraftingView", DetailTypeUid, options, null, null, observed) is null, "a drafting view read back as requested matches");
        Check(CommandReadbackViews.View("DraftingView", DetailTypeUid, options, null, null, observed with { Scale = 10 }) is { } scale && scale.Contains("1:5", StringComparison.Ordinal), "another drafting scale is a mismatch");
        Check(CommandReadbackViews.View("DraftingView", DetailTypeUid, options, null, null, observed with { ViewType = "Legend" }) is { } legend && legend.Contains("DraftingView", StringComparison.Ordinal), "a legend is not a drafting view");
    }

    static string Id(int n) => "60f91daf-3dd7-4283-a86d-24137b73f3da-0000c0" + n.ToString("00", System.Globalization.CultureInfo.InvariantCulture);

    static void Parents()
    {
        var views = new[]
        {
            new CalloutParentCandidate(Id(0), "Level 1", "FloorPlan", false),
            new CalloutParentCandidate(Id(1), "Level 1", "CeilingPlan", false),
            new CalloutParentCandidate(Id(2), "Corte A", "Section", false),
            new CalloutParentCandidate(Id(3), "Corte A", "ThreeD", false),
            new CalloutParentCandidate(Id(4), "{3D}", "ThreeD", false),
            new CalloutParentCandidate(Id(5), "North", "Elevation", false),
            new CalloutParentCandidate(Id(6), "Detalle encuentro", "DraftingView", false),
            new CalloutParentCandidate(Id(7), "Leyenda", "Legend", false),
            new CalloutParentCandidate(Id(8), "A101 - Planta", "DrawingSheet", false),
            new CalloutParentCandidate(Id(9), "Puertas", "Schedule", false),
            new CalloutParentCandidate(Id(10), "Plantilla", "FloorPlan", true),
        };
        int Pick(string reference) { try { return CommandRulesCallout.PickParent(views, reference); } catch (RevitCommandException) { return -1; } }
        Check(Pick("floor_plan: Level 1") == 0 && Pick("ceiling_plan: Level 1") == 1 && Pick("section: Corte A") == 2 && Pick(Id(1).ToUpperInvariant()) == 1, "a parent is picked by kind: name or UniqueId");
        Check(Pick("Corte A") == 2, "a 3D view of the same name does not make a section ambiguous");
        void RefusesParent(string name, string reference, string code, string detail) => Refuses(name, () => CommandRulesCallout.PickParent(views, reference), code, "args.parent", detail);
        RefusesParent("an ambiguous name", "Level 1", RevitCommandCodes.ReferenceNotFound, "2 views match");
        RefusesParent("a missing view", "Corte B", RevitCommandCodes.ReferenceNotFound, "Corte B");
        RefusesParent("a missing UniqueId", Uid, RevitCommandCodes.ReferenceNotFound, Uid);
        foreach (var (what, reference, detail) in new[] { ("a 3D view", "3d: {3D}", "ThreeD"), ("a 3D view by UniqueId", Id(3), "ThreeD"), ("an elevation", "elevation: North", "Elevation"), ("a drafting view", "Detalle encuentro", "DraftingView"), ("a legend", "legend: Leyenda", "Legend"), ("a sheet", "A101 - Planta", "DrawingSheet"), ("a schedule", "Puertas", "Schedule"), ("a view template", "Plantilla", "template"), ("a view template by UniqueId", Id(10), "template") })
            RefusesParent(what + " takes no callout", reference, RevitCalloutCodes.ParentNotCalloutCapable, detail);
        Check(views.Where(view => CommandRulesCallout.Refusal(view) is null).Select(view => view.ViewType).SequenceEqual(new[] { "FloorPlan", "CeilingPlan", "Section" }), "only floor plans, ceiling plans and sections take a callout");
    }

    static void CalloutTypes()
    {
        Check(CommandRulesCallout.CalloutViewType("Detail", "FloorPlan", "Detail") == "Detail" && CommandRulesCallout.CalloutViewType("Detail", "Section", "Detail") == "Detail", "a Detail type makes a detail view of a plan or a section");
        Check(CommandRulesCallout.CalloutViewType("FloorPlan", "FloorPlan", "Floor Plan") == "FloorPlan" && CommandRulesCallout.CalloutViewType("CeilingPlan", "CeilingPlan", "Ceiling Plan") == "CeilingPlan" && CommandRulesCallout.CalloutViewType("Section", "Section", "Building Section") == "Section", "a type of the parent's family makes a view like the parent");
        foreach (var (family, parent) in new[] { ("Section", "FloorPlan"), ("FloorPlan", "CeilingPlan"), ("Elevation", "Section"), ("Drafting", "FloorPlan"), ("ThreeDimensional", "ThreeD") })
            Refuses("a " + family + " type for a callout of a " + parent, () => CommandRulesCallout.CalloutViewType(family, parent, "Tipo X"), RevitCommandCodes.ArgsInvalid, "args.type", "'Tipo X' is a " + family + " type");
    }

    static DetailPoint P(double x, double y, double? z = null) => new(Length.FromMillimetres(x), Length.FromMillimetres(y), z is { } height ? Length.FromMillimetres(height) : null);
    static ViewCalloutCreateArgs Request(DetailPoint first, DetailPoint second, ViewOptions? options = null) => new("p", first, second, options ?? new ViewOptions(null, null, null, null));
    // A plan whose plane is at 4000; a section along y = 0 that looks north (the section of the vistas group); an oblique one.
    static readonly DetailViewFrame PlanFrame = new(new(500, -300, 4000), new(1, 0, 0), new(0, 1, 0), new(0, 0, 1));
    static readonly DetailViewFrame SectionFrame = new(new(3000, 0, -500), new(1, 0, 0), new(0, 0, 1), new(0, -1, 0));
    static readonly double H = Math.Sqrt(0.5);
    static readonly DetailViewFrame Oblique = new(new(1000, 0, 0), new(H, H, 0), new(0, 0, 1), new(H, -H, 0));

    static void Rectangles()
    {
        var plan = CommandRulesCallout.Rectangle(PlanFrame, Request(P(4000, 3000), P(1000, 1000)));
        Check(Near(plan.Min, new Vec3(1000, 1000, 4000)) && Near(plan.Max, new Vec3(4000, 3000, 4000)), "a plan rectangle has its low and high corners on the plan's plane, whatever order they were given in", plan.ToString());
        var crossed = CommandRulesCallout.Rectangle(PlanFrame, Request(P(1000, 3000), P(4000, 1000)));
        Check(Near(crossed.Min, plan.Min) && Near(crossed.Max, plan.Max), "the other diagonal gives the same rectangle");
        var section = CommandRulesCallout.Rectangle(SectionFrame, Request(P(1000, 800, 0), P(3000, -400, 2500)));
        Check(Near(section.Min, new Vec3(1000, 0, 0)) && Near(section.Max, new Vec3(3000, 0, 2500)), "a section rectangle is moved onto the section's plane", section.ToString());
        Refuses("[x, y] corners for a section", () => CommandRulesCallout.Rectangle(SectionFrame, Request(P(1000, 0), P(3000, 0))), RevitDetailItemCodes.PointNotMapped, "args.rectangle[0]", "[x, y, z]");
        Refuses("[x, y, z] corners for a plan", () => CommandRulesCallout.Rectangle(PlanFrame, Request(P(1000, 0, 0), P(3000, 2000, 0))), RevitDetailItemCodes.PointNotMapped, "args.rectangle[0]", "give [x, y]");
        Refuses("corners in space that are flat as the section shows them", () => CommandRulesCallout.Rectangle(SectionFrame, Request(P(1000, 0, 0), P(1000, 500, 2500))), RevitCommandCodes.LengthInvalid, "args.rectangle", "0 mm wide");
        Refuses("corners at one height in a section", () => CommandRulesCallout.Rectangle(SectionFrame, Request(P(1000, 0, 700), P(3000, 900, 700))), RevitCommandCodes.LengthInvalid, "args.rectangle", "0 mm high");
        foreach (var (frame, name) in new[] { (PlanFrame, "plan"), (SectionFrame, "section"), (Oblique, "oblique view") })
        {
            var onPlane = CommandRulesCallout.FromView(frame, new PlanPoint(-1234.5, 678));
            var back = CommandRulesDetailItems.InView(frame, onPlane);
            Check(Near(back.X, -1234.5) && Near(back.Y, 678) && Near(CommandRulesDetailItems.OnPlane(frame, P(onPlane.X, onPlane.Y, CommandRulesDetailItems.Horizontal(frame) ? null : onPlane.Z), "p"), onPlane), "FromView is the inverse of InView on the plane of a " + name, onPlane.ToString());
        }
    }

    static void Matches(string name, string? mismatch) => Check(mismatch is null, name, mismatch ?? "");
    static void Differs(string name, string? mismatch, string text) => Check(mismatch is not null && mismatch.Contains(text, StringComparison.Ordinal), name, mismatch ?? "matched");

    static readonly ViewCalloutCreateArgs PlanRequest = Request(P(4000, 3000), P(1000, 1000), new ViewOptions(null, "Llamada A", null, 20));
    static readonly CalloutRectangle PlanRectangle = new(new Vec3(1000, 1000, 4000), new Vec3(4000, 3000, 4000));
    // The crop box of a plan reaches from below to above the cut plane.
    static readonly ObservedCallout PlanSeen = new(new ObservedView(CalloutUid, "FloorPlan", TypeUid, "Llamada A", 20, null, false, LevelUid), "Level 1", true, new Vec3(1000, 1000, -1000), new Vec3(4000, 3000, 9000));
    static readonly ViewCalloutCreateArgs SectionRequest = Request(P(1000, 800, 0), P(3000, -400, 2500));
    static readonly CalloutRectangle SectionRectangle = new(new Vec3(1000, 0, 0), new Vec3(3000, 0, 2500));
    // A detail callout's crop box: its corners on and behind the section's plane.
    static readonly ObservedCallout SectionSeen = new(new ObservedView(CalloutUid, "Detail", DetailTypeUid, "Detail 1", 10, null, false, null), "Corte A", true, new Vec3(3000, -1500, 2500), new Vec3(1000, 0, 0));

    static string? ComparePlan(ObservedCallout observed, ViewCalloutCreateArgs? args = null, string? templateUid = null) =>
        CommandReadbackCallout.Callout(args ?? PlanRequest, "FloorPlan", TypeUid, templateUid, LevelUid, "Level 1", PlanFrame, PlanRectangle, observed);
    static string? CompareSection(ObservedCallout observed) => CommandReadbackCallout.Callout(SectionRequest, "Detail", DetailTypeUid, null, null, "Corte A", SectionFrame, SectionRectangle, observed);

    static void Readback()
    {
        Matches("a plan callout read back as requested matches", ComparePlan(PlanSeen));
        Matches("a section callout read back as requested matches, its depth aside", CompareSection(SectionSeen));
        Matches("a crop box 0.3 mm off matches", ComparePlan(PlanSeen with { CropMin = new Vec3(1000.3, 999.7, 0) }));
        Differs("a crop box 1 mm off is a mismatch", ComparePlan(PlanSeen with { CropMin = new Vec3(1001, 1000, 0) }), "(1001, 1000) to (4000, 3000)");
        Differs("a crop box of another size is a mismatch", ComparePlan(PlanSeen with { CropMax = new Vec3(5000, 3000, 0) }), "expected (1000, 1000) to (4000, 3000)");
        Differs("a section crop box higher than asked is a mismatch", CompareSection(SectionSeen with { CropMin = new Vec3(3000, -1500, 2600) }), "expected (-2000, 500) to (0, 3000)");
        Differs("an inactive crop is a mismatch", ComparePlan(PlanSeen with { CropActive = false }), "not active");
        Differs("an unreadable crop box is a mismatch", ComparePlan(PlanSeen with { CropMax = null }), "cannot be read");
        Differs("another parent is a mismatch", ComparePlan(PlanSeen with { ParentName = "Level 2" }), "'Level 2', expected 'Level 1'");
        Differs("a parent of another case is a mismatch", ComparePlan(PlanSeen with { ParentName = "level 1" }), "'level 1'");
        Differs("an unreadable parent is a mismatch", ComparePlan(PlanSeen with { ParentName = null }), "unreadable");
        Differs("a detail view where a plan was asked is a mismatch", ComparePlan(PlanSeen with { View = PlanSeen.View with { ViewType = "Detail" } }), "expected FloorPlan");
        Differs("another view family type is a mismatch", ComparePlan(PlanSeen with { View = PlanSeen.View with { TypeUid = DetailTypeUid } }), DetailTypeUid);
        Differs("another name is a mismatch", ComparePlan(PlanSeen with { View = PlanSeen.View with { Name = "Callout of Level 1" } }), "'Llamada A'");
        Differs("another scale is a mismatch", ComparePlan(PlanSeen with { View = PlanSeen.View with { Scale = 100 } }), "1:20");
        Differs("a plan callout of another level is a mismatch", ComparePlan(PlanSeen with { View = PlanSeen.View with { LevelUid = PlanUid } }), "plan level");
        Differs("a view template Revit did not apply is a mismatch", ComparePlan(PlanSeen, PlanRequest with { Options = new ViewOptions(null, "Llamada A", TemplateUid, null) }, TemplateUid), "template");
        Matches("without a scale in the request any scale matches", CompareSection(SectionSeen with { View = SectionSeen.View with { Scale = 25 } }));
    }

    static void Json()
    {
        var plan = JsonNode.Parse(CommandReadbackCallout.CalloutJson(PlanUid, PlanFrame, PlanSeen))!["view"]!;
        Check((string?)plan["unique_id"] == CalloutUid && (string?)plan["view_type"] == "FloorPlan" && (string?)plan["name"] == "Llamada A" && (int?)plan["scale"] == 20 && (string?)plan["type_unique_id"] == TypeUid && (string?)plan["level_unique_id"] == LevelUid
            && (string?)plan["parent_view_unique_id"] == PlanUid && (string?)plan["parent_view_name"] == "Level 1" && (bool?)plan["crop_box_active"] == true
            && plan["crop_min"]!.ToJsonString() == "[1000,1000]" && plan["crop_max"]!.ToJsonString() == "[4000,3000]", "readback JSON of a plan callout: view, parent and crop corners [x, y]", plan.ToJsonString());
        var section = JsonNode.Parse(CommandReadbackCallout.CalloutJson(PlanUid, SectionFrame, SectionSeen))!["view"]!;
        Check((string?)section["view_type"] == "Detail" && (string?)section["parent_view_name"] == "Corte A" && section["crop_min"]!.ToJsonString() == "[1000,0,0]" && section["crop_max"]!.ToJsonString() == "[3000,0,2500]",
            "readback JSON of a section callout: crop corners [x, y, z] on the section's plane", section.ToJsonString());
        // What is written is what was read, never the request.
        var other = JsonNode.Parse(CommandReadbackCallout.CalloutJson(PlanUid, PlanFrame, PlanSeen with { ParentName = null, CropActive = false, CropMin = new Vec3(4100, 900, 0), CropMax = null }))!["view"]!;
        Check(other["parent_view_name"] is null && (bool?)other["crop_box_active"] == false && other["crop_min"] is null && other["crop_max"] is null, "an unread parent and crop box are written as null", other.ToJsonString());
        var moved = JsonNode.Parse(CommandReadbackCallout.CalloutJson(PlanUid, PlanFrame, PlanSeen with { CropMin = new Vec3(4100, 3200, 0), CropMax = new Vec3(900, 950, 0) }))!["view"]!;
        Check(moved["crop_min"]!.ToJsonString() == "[900,950]" && moved["crop_max"]!.ToJsonString() == "[4100,3200]", "the crop corners read are written low and high, as the parent shows them", moved.ToJsonString());
    }
}
