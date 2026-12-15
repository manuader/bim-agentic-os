using Bim.Core;
using Bim.Revit;
using System.Text.Json;
using System.Text.Json.Nodes;
// slab_edge.create (P9-19) contract oracle: catalogue entry, binding and refusals, the guarded client path, command.batch
// steps, the slab_edge category of query.family_symbols and the Autodesk-free type choice, edge choice, readback and JSON
// of runtimes/revit-native/CommandsSlabEdge.cs. No Revit is involved: a passing run is unit-tested evidence only;
// CommandsExecutorSlabEdge.cs is compiled, not run.
static class CatalogueSlabEdgeChecks
{
    const string Uid = "60f91daf-3dd7-4283-a86d-24137b73f3da-0001fd0b";
    const string FloorUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000f10";
    const string OtherFloorUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000f11";
    const string WallUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000a10";
    const string TypeUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000e01";
    const string OtherTypeUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000e02";
    const string FloorTypeUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000e03";
    const string EdgeUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-0003f400";
    const string FixturePath = @"C:\Repo\.bim\native-runs\run-1\BIM-Agentic-Test.rvt";
    const string RealPath = @"C:\Projects\Real\Tower.rvt";
    const string Command = "slab_edge.create";

    static Action<bool, string, string> check = (_, _, _) => { };
    static void Check(bool condition, string name, string detail = "") => check(condition, name, detail);
    static bool Near(double a, double b) => Math.Abs(a - b) <= 1e-6;

    static JsonObject Envelope(string command, JsonNode args, string path = FixturePath) => new()
    {
        ["protocol_version"] = 1,
        ["operation_id"] = "op-slab-edge",
        ["document"] = new JsonObject { ["path"] = path, ["unique_id"] = Uid },
        ["command"] = command,
        ["args"] = args.DeepClone(),
    };
    static JsonObject ByIndex(string floor, int index) => new() { ["floor_uid"] = floor, ["index"] = index };
    static JsonObject ByLine(string floor, double x0, double y0, double x1, double y1) => new() { ["floor_uid"] = floor, ["line"] = new JsonArray(new JsonArray(x0, y0), new JsonArray(x1, y1)) };
    static JsonObject Request(params JsonObject[] edges) => new() { ["type"] = "Slab Edge: Thickened 300", ["edges"] = new JsonArray(edges.Select(edge => (JsonNode?)edge).ToArray()) };
    static JsonObject Sample() => Request(ByIndex(FloorUid, 0), ByLine(FloorUid, 4000, 3000, 4000, 0));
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
    static void Rejects(string name, JsonObject args, string code, string field, string detail = "") => Refuses(name, () => Parse(Command, args), code, field, detail);
    static SlabEdgeCreateArgs? Accepts(string name, JsonObject args)
    {
        SlabEdgeCreateArgs? bound = null;
        var error = Thrown(() => bound = Parse(Command, args) as SlabEdgeCreateArgs);
        Check(bound is not null, name, error is null ? "" : error.Code + " at " + error.Field + " (" + error.Detail + ")");
        return bound;
    }

    public static void Run(Action<bool, string, string> checker)
    {
        check = checker;
        Contract();
        Binding();
        ClientPath();
        Symbols();
        Types();
        Edges();
        Readback();
        Hosts();
        NativeSource();
        Json();
    }

    static void Contract()
    {
        Check(RevitCommandCatalogue.SlabEdges.Select(spec => (spec.Name, spec.ToolName, spec.Writes)).SequenceEqual(new[] { (Command, "revit_slab_edge_create", true) })
            && RevitCommandCatalogue.SlabEdges.All(spec => ReferenceEquals(RevitCommandCatalogue.Find(spec.Name), spec) && RevitCommandCatalogue.BatchStepCommands.Contains(spec) && !RevitCommandCatalogue.IsDestructive(spec.Name) && !RevitCommandCatalogue.WritesFiles(spec.Name)),
            "the catalogue has the additive write and batch step slab_edge.create");
        var spec = RevitCommandCatalogue.Find(Command);
        string? problem = null;
        try { using var schema = JsonDocument.Parse(spec!.ArgsSchemaJson); RevitCommandSchema.CheckSupported(schema.RootElement); }
        catch (Exception error) when (error is JsonException or InvalidOperationException or NullReferenceException) { problem = error.Message; }
        Check(problem is null && spec is not null && !spec.ArgsSchemaJson.Contains('@'), "slab_edge.create args schema uses only enforced keywords", problem ?? "");
        Check(spec is not null && spec.ArgsSchemaJson.Contains("category slab_edge", StringComparison.Ordinal) && spec.ArgsSchemaJson.Contains("edge i runs from vertex i to vertex i + 1", StringComparison.Ordinal),
            "slab_edge.create says where its types come from and what an edge index counts");
        var all = RevitCommandCatalogue.All.ToList();
        var calloutAt = all.FindIndex(candidate => candidate.Name == "view.create_callout");
        Check(calloutAt >= 0 && all.Skip(calloutAt + 1).SequenceEqual(RevitCommandCatalogue.SlabEdges.Concat(RevitCommandCatalogue.Arrays).Concat(RevitCommandCatalogue.Railings).Concat(RevitCommandCatalogue.Batch)), "All lists slab_edge.create after the callout commands (P9-18), then element.array (P9-21) and railing.create (P9-20), before command.batch");
        Check(RevitSlabEdgeCodes.EdgeNotFloorTopEdge == "edge_not_floor_top_edge" && RevitSlabEdgeCodes.TypeNotSlabEdge == "type_not_slab_edge"
            && new[] { RevitSlabEdgeCodes.EdgeNotFloorTopEdge, RevitSlabEdgeCodes.TypeNotSlabEdge }.All(code => !RevitCommandCodes.ClientSide.Contains(code) && !RevitCommandCodes.ExecutorReserved.Contains(code)),
            "a wrong edge and a wrong type have codes of their own, never answered by the client");
    }

    static void Binding()
    {
        var bound = Accepts("an edge by index and an edge by line are accepted", With(With(Sample(), "vertical_offset_mm", -50), "horizontal_offset_mm", 25.5));
        Check(bound is { Type: "Slab Edge: Thickened 300", Edges.Count: 2 } && bound.Edges[0] is { FloorUid: FloorUid, Index: 0, Start: null, End: null }
            && bound.Edges[1] is { Index: null, Start: { } start, End: { } end } && Near(start.X.Millimetres, 4000) && Near(start.Y.Millimetres, 3000) && Near(end.Y.Millimetres, 0)
            && bound.VerticalOffset is { } vertical && Near(vertical.Millimetres, -50) && bound.HorizontalOffset is { } horizontal && Near(horizontal.Millimetres, 25.5), "type, edges in request order and both offsets bind");
        Check(Accepts("no offsets", Sample()) is { VerticalOffset: null, HorizontalOffset: null }, "omitted offsets bind as null (Revit's value kept)");
        Accepts("64 edges", Request(Enumerable.Range(0, 64).Select(i => ByIndex(FloorUid, i)).ToArray()));
        Rejects("65 edges", Request(Enumerable.Range(0, 65).Select(i => ByIndex(FloorUid, i)).ToArray()), RevitCommandCodes.ArgsInvalid, "args.edges");
        Rejects("no edges", Request(), RevitCommandCodes.ArgsInvalid, "args.edges");
        Rejects("no type", With(Sample(), "type", null), RevitCommandCodes.ArgsInvalid, "args.type");
        Rejects("no edges member", With(Sample(), "edges", null), RevitCommandCodes.ArgsInvalid, "args.edges");
        Rejects("an edge with both index and line", Request(With(ByIndex(FloorUid, 0), "line", new JsonArray(new JsonArray(0, 0), new JsonArray(10, 0)))), RevitCommandCodes.ArgsInvalid, "args.edges[0].line");
        Rejects("an edge with neither", Request(new JsonObject { ["floor_uid"] = FloorUid }), RevitCommandCodes.ArgsInvalid, "args.edges[0].index");
        Rejects("a floor given by name", Request(ByIndex("Floor 1", 0)), RevitCommandCodes.ArgsInvalid, "args.edges[0].floor_uid");
        Rejects("a negative index", Request(ByIndex(FloorUid, -1)), RevitCommandCodes.ArgsInvalid, "args.edges[0].index", "0 to 9999");
        Rejects("an index past 9999", Request(ByIndex(FloorUid, 10000)), RevitCommandCodes.ArgsInvalid, "args.edges[0].index");
        Rejects("a fractional index", Request(new JsonObject { ["floor_uid"] = FloorUid, ["index"] = 1.5 }), RevitCommandCodes.ArgsInvalid, "args.edges[0].index");
        Rejects("a line of one point", Request(new JsonObject { ["floor_uid"] = FloorUid, ["line"] = new JsonArray(new JsonArray(0, 0)) }), RevitCommandCodes.ArgsInvalid, "args.edges[0].line");
        Rejects("a line 1.1 mm long", Request(ByLine(FloorUid, 0, 0, 1.1, 0)), RevitCommandCodes.CurveTooShort, "args.edges[0].line");
        Accepts("a line 1.2 mm long", Request(ByLine(FloorUid, 0, 0, 1.2, 0)));
        Rejects("a line end beyond 1e8 mm", Request(ByLine(FloorUid, 0, 0, 2e8, 0)), RevitCommandCodes.LengthInvalid, "args.edges[0].line[1][0]");
        Rejects("the same index twice", Request(ByIndex(FloorUid, 2), ByIndex(OtherFloorUid, 2), ByIndex(FloorUid.ToUpperInvariant(), 2)), RevitCommandCodes.ArgsInvalid, "args.edges[2]", "args.edges[0]");
        Rejects("the same line twice, reversed", Request(ByLine(FloorUid, 0, 0, 4000, 0), ByLine(FloorUid, 4000, 0, 0, 0)), RevitCommandCodes.ArgsInvalid, "args.edges[1]", "name each edge once");
        Accepts("the same index on two floors", Request(ByIndex(FloorUid, 2), ByIndex(OtherFloorUid, 2)));
        Rejects("a vertical offset beyond Revit's limit", With(Sample(), "vertical_offset_mm", 9_144_001), RevitCommandCodes.LengthInvalid, "args.vertical_offset_mm");
        Rejects("a horizontal offset that is not a number", With(Sample(), "horizontal_offset_mm", "10"), RevitCommandCodes.ArgsInvalid, "args.horizontal_offset_mm");
        Rejects("an unknown member", With(Sample(), "level", "Level 1"), RevitCommandCodes.ArgsInvalid, "args.level");
    }

    static void ClientPath()
    {
        var policy = new RevitCommandPolicy(new[] { @"C:\Repo\.bim\native-runs" });
        var forwarded = new List<string>();
        string? Transport(string pipe, string line) { forwarded.Add(line); return null; }
        var noLinks = new RevitFileSystemProbe(_ => false, _ => null);
        Check(RevitCommandService.Run("bim-agentic-os-2025-4242", Envelope(Command, Sample()).ToJsonString(), policy, Transport, noLinks).Forwarded && forwarded.Count == 1, "slab_edge.create on an enabled copy is forwarded");
        var refused = RevitCommandService.Run("bim-agentic-os-2025-4242", Envelope(Command, Sample(), RealPath).ToJsonString(), policy, Transport, noLinks);
        Check(refused.IsError && !refused.Forwarded && forwarded.Count == 1 && (string?)JsonNode.Parse(refused.Line)!["code"] == RevitCommandCodes.DocumentNotEnabled, "slab_edge.create on a real project is document_not_enabled and never forwarded", refused.Line);
        JsonObject Batch(JsonObject args) => new() { ["steps"] = new JsonArray(new JsonObject { ["operation_id"] = "s-0", ["command"] = Command, ["args"] = args }) };
        Check(RevitCommandProtocol.Parse(Envelope("command.batch", Batch(Sample())).ToJsonString()).Args is CommandBatchArgs { Steps: [{ Args: SlabEdgeCreateArgs }] }, "slab_edge.create binds as a command.batch step");
        Refuses("an edge named twice is refused under its step", () => RevitCommandProtocol.Parse(Envelope("command.batch", Batch(Request(ByIndex(FloorUid, 1), ByIndex(FloorUid, 1)))).ToJsonString()), RevitCommandCodes.ArgsInvalid, "args.steps[0].args.edges[1]");
    }

    static void Symbols()
    {
        Check(RevitFamilyRules.SymbolCategories.Contains("slab_edge") && RevitFamilyRules.SlabEdge == "slab_edge" && RevitFamilyRules.BuiltInCategory("slab_edge") == "OST_EdgeSlab" && RevitFamilyRules.FriendlyCategory("OST_EdgeSlab") == "slab_edge"
            && !RevitFamilyRules.PlaceableCategories.Contains("slab_edge"), "query.family_symbols lists slab edge types (OST_EdgeSlab); family_instance.place does not place them");
        Check(RevitCommandProtocol.Parse(Envelope("query.family_symbols", new JsonObject { ["category"] = "slab_edge" }).ToJsonString()).Args is FamilySymbolQueryArgs { Category: "slab_edge" }, "query.family_symbols binds category slab_edge");
        Check(RevitCommandCatalogue.Find("query.family_symbols")!.Description.Contains("slab edge", StringComparison.Ordinal), "query.family_symbols says it lists slab edge types");
        var rows = JsonNode.Parse(CommandReadback.SymbolsJson("slab_edge", new[] { new SymbolRow("Slab Edge", "Thickened 300", TypeUid, true, false) }))!;
        var row = rows["family_symbols"]![0]!;
        Check((string?)rows["category"] == "slab_edge" && (string?)row["reference"] == "Slab Edge: Thickened 300" && (string?)row["unique_id"] == TypeUid && row.AsObject().ContainsKey("placement_type") == false,
            "a slab edge type row has its Family: Type reference and no placement type", rows.ToJsonString());
    }

    static SlabEdgeTypeCandidate[] TypeCandidates() => new[]
    {
        new SlabEdgeTypeCandidate(TypeUid, "Thickened 300", "Slab Edge", true, "Slab Edges type"),
        new SlabEdgeTypeCandidate(OtherTypeUid, "Rectangular", "Slab Edge", true, "Slab Edges type"),
        new SlabEdgeTypeCandidate(FloorTypeUid, "Generic 150mm", "Floor", false, "Floors type"),
        new SlabEdgeTypeCandidate(WallUid, "Rectangular", "Basic Wall", false, "Walls type"),
    };

    static void Types()
    {
        var types = TypeCandidates();
        int Pick(string reference) { try { return CommandRulesSlabEdge.PickType(types, reference); } catch (RevitCommandException) { return -1; } }
        Check(Pick("Slab Edge: Thickened 300") == 0 && Pick("Thickened 300") == 0 && Pick(OtherTypeUid.ToUpperInvariant()) == 1, "a slab edge type is picked by Family: Type, name or UniqueId");
        Check(Pick("Rectangular") == 1, "a wall type of the same name does not make a slab edge type ambiguous");
        void RefusesType(string name, string reference, string code, string detail) => Refuses(name, () => CommandRulesSlabEdge.PickType(types, reference), code, "args.type", detail);
        RefusesType("a floor type by UniqueId", FloorTypeUid, RevitSlabEdgeCodes.TypeNotSlabEdge, "Floors type, not a slab edge type");
        RefusesType("a floor type by name", "Floor: Generic 150mm", RevitSlabEdgeCodes.TypeNotSlabEdge, "category slab_edge");
        RefusesType("a missing type", "Slab Edge: Nothing", RevitCommandCodes.ReferenceNotFound, "Nothing");
        RefusesType("a missing UniqueId", EdgeUid, RevitCommandCodes.ReferenceNotFound, EdgeUid);
        var twins = types.Append(new SlabEdgeTypeCandidate(EdgeUid, "Thickened 300", "Slab Edge Copy", true, "Slab Edges type")).ToArray();
        Refuses("an ambiguous slab edge type name", () => CommandRulesSlabEdge.PickType(twins, "Thickened 300"), RevitCommandCodes.ReferenceNotFound, "args.type", "2 slab edge types match");
    }

    static PlanPoint P(double x, double y) => new(x, y);
    static SlabEdgeSketchCurve S(double x0, double y0, double x1, double y1, bool straight = true) => new(straight, P(x0, y0), P(x1, y1));
    static SlabEdgeTopEdge T(int key, double x0, double y0, double x1, double y1, double z = 3000) => new(key, new Vec3(x0, y0, z), new Vec3(x1, y1, z));
    static SlabEdgeRef I(int index, string floor = FloorUid) => new(floor, index, null, null);
    static SlabEdgeRef L(double x0, double y0, double x1, double y1, string floor = FloorUid) =>
        new(floor, null, new Point2(Length.FromMillimetres(x0), Length.FromMillimetres(y0)), new Point2(Length.FromMillimetres(x1), Length.FromMillimetres(y1)));

    // A 4000 x 3000 floor whose top face is at 3000; Revit's top edges run the other way round and start elsewhere.
    static SlabEdgeFloorFacts Bay() => new(FloorUid, null,
        new[] { S(0, 0, 4000, 0), S(4000, 0, 4000, 3000), S(4000, 3000, 0, 3000), S(0, 3000, 0, 0) },
        new[] { T(0, 0, 3000, 4000, 3000), T(1, 0, 0, 0, 3000), T(2, 4000, 0, 0, 0), T(3, 4000, 3000, 4000, 0) });

    static void Edges()
    {
        var bay = Bay();
        var first = CommandRulesSlabEdge.Pick(bay, I(0), "args.edges[0]");
        Check(first is { FloorUid: FloorUid, SketchIndex: 0, Edge.Key: 2 }, "index 0 is the top edge over the first boundary edge, whatever direction Revit gives it", first.ToString());
        Check(CommandRulesSlabEdge.Pick(bay, I(3), "args.edges[0]") is { SketchIndex: 3, Edge.Key: 1 }, "the last index is the closing edge");
        var east = CommandRulesSlabEdge.Pick(bay, L(4000.6, 3000, 4000, -0.7), "args.edges[1]");
        Check(east is { SketchIndex: 1, Edge.Key: 3 }, "a line within 1 mm picks the top edge and finds its boundary index", east.ToString());
        Check(CommandRulesSlabEdge.Pick(bay, L(0, 3000, 4000, 3000), "args.edges[0]") is { SketchIndex: 2, Edge.Key: 0 }, "a line in the top edge's own direction picks it too");
        Refuses("a line 1.5 mm off", () => CommandRulesSlabEdge.Pick(bay, L(4001.5, 3000, 4000, 0), "args.edges[1]"), RevitSlabEdgeCodes.EdgeNotFloorTopEdge, "args.edges[1].line", "(4001.5, 3000) to (4000, 0)");
        Refuses("the diagonal", () => CommandRulesSlabEdge.Pick(bay, L(0, 0, 4000, 3000), "args.edges[0]"), RevitSlabEdgeCodes.EdgeNotFloorTopEdge, "args.edges[0].line", "top edges: (0, 3000) to (4000, 3000)");
        Refuses("half an edge", () => CommandRulesSlabEdge.Pick(bay, L(0, 0, 2000, 0), "args.edges[0]"), RevitSlabEdgeCodes.EdgeNotFloorTopEdge, "args.edges[0].line");
        Refuses("an index past the boundary", () => CommandRulesSlabEdge.Pick(bay, I(4), "args.edges[0]"), RevitSlabEdgeCodes.EdgeNotFloorTopEdge, "args.edges[0].index", "4 edges (index 0 to 3)");
        var curved = bay with { Sketch = new[] { S(0, 0, 4000, 0, straight: false) }.Concat(bay.Sketch.Skip(1)).ToArray() };
        Refuses("a curved boundary edge", () => CommandRulesSlabEdge.Pick(curved, I(0), "args.edges[0]"), RevitSlabEdgeCodes.EdgeNotFloorTopEdge, "args.edges[0].index", "curved");
        var cut = bay with { TopEdges = bay.TopEdges.Where(edge => edge.Key != 2).Append(T(2, 4000, 0, 1000, 0)).ToArray() };
        Refuses("a boundary edge no top edge follows", () => CommandRulesSlabEdge.Pick(cut, I(0), "args.edges[0]"), RevitSlabEdgeCodes.EdgeNotFloorTopEdge, "args.edges[0].index", "no straight top edge of the floor lies over edge 0");
        Refuses("an element that is not a floor", () => CommandRulesSlabEdge.Pick(new SlabEdgeFloorFacts(WallUid, "Wall (Walls)", Array.Empty<SlabEdgeSketchCurve>(), Array.Empty<SlabEdgeTopEdge>()), I(0, WallUid), "args.edges[0]"),
            RevitSlabEdgeCodes.EdgeNotFloorTopEdge, "args.edges[0].floor_uid", "Wall (Walls), not a floor");
        var stepped = bay with { TopEdges = bay.TopEdges.Append(T(4, 0, 0, 4000, 0, 3300)).ToArray() };
        Check(CommandRulesSlabEdge.Pick(stepped, I(0), "args.edges[0]") is { Edge.Key: 4 }, "of two top edges over one boundary edge the higher one is taken");
        var bare = bay with { Sketch = Array.Empty<SlabEdgeSketchCurve>() };
        Check(CommandRulesSlabEdge.Pick(bare, L(0, 0, 4000, 0), "args.edges[0]") is { SketchIndex: null, Edge.Key: 2 }, "a picked line needs no sketch; its index is then unknown");

        var picked = new[] { first, CommandRulesSlabEdge.Pick(bay, L(4000, 3000, 0, 3000), "args.edges[1]"), CommandRulesSlabEdge.Pick(bay, L(4000, 0, 0, 0), "args.edges[2]") };
        Refuses("an index and a line naming the same edge", () => CommandRulesSlabEdge.CheckDistinct(picked), RevitCommandCodes.ArgsInvalid, "args.edges[2]", "args.edges[0]");
        var other = CommandRulesSlabEdge.Pick(bay with { UniqueId = OtherFloorUid }, I(0, OtherFloorUid), "args.edges[1]");
        CommandRulesSlabEdge.CheckDistinct(new[] { first, other });
        Check(CommandRulesSlabEdge.Floors(new[] { first, picked[1], other }).SequenceEqual(new[] { FloorUid, OtherFloorUid }), "the same edge key on two floors is two edges; the floors are listed once each, in request order");
    }

    static readonly ResolvedSlabEdge South = new(FloorUid, 0, T(2, 4000, 0, 0, 0));
    static readonly ResolvedSlabEdge East = new(FloorUid, 1, T(3, 4000, 3000, 4000, 0));
    static SlabEdgeCreateArgs Args(double? vertical = null, double? horizontal = null) =>
        new("Slab Edge: Thickened 300", new[] { I(0), L(4000, 3000, 4000, 0) }, vertical is { } v ? Length.FromMillimetres(v) : null, horizontal is { } h ? Length.FromMillimetres(h) : null);
    // The box of a 300 mm deep edge hanging under and outside the south and east edges.
    static readonly ObservedSlabEdge Seen = new(EdgeUid, TypeUid, new[] { FloorUid }, -50, 0, new Vec3(0, -300, 2650), new Vec3(4300, 3000, 2950));

    static void Matches(string name, string? mismatch) => Check(mismatch is null, name, mismatch ?? "");
    static void Differs(string name, string? mismatch, string text) => Check(mismatch is not null && mismatch.Contains(text, StringComparison.Ordinal), name, mismatch ?? "matched");

    static void Readback()
    {
        string? Compare(ObservedSlabEdge observed, SlabEdgeCreateArgs? args = null) => CommandReadbackSlabEdge.SlabEdge(args ?? Args(-50), TypeUid, new[] { South, East }, observed);
        Matches("a slab edge read back as requested matches", Compare(Seen));
        Matches("without offsets in the request any offsets match", Compare(Seen with { VerticalOffsetMm = 12, HorizontalOffsetMm = 7 }, Args()));
        Matches("a vertical offset 0.005 mm off matches", Compare(Seen with { VerticalOffsetMm = -50.005 }));
        Differs("another vertical offset is a mismatch", Compare(Seen with { VerticalOffsetMm = 0 }), "vertical profile offset is 0 mm, expected -50");
        Differs("an unreadable vertical offset is a mismatch", Compare(Seen with { VerticalOffsetMm = null }), "cannot be read");
        Differs("another horizontal offset is a mismatch", Compare(Seen with { HorizontalOffsetMm = 0 }, Args(-50, 100)), "horizontal profile offset is 0 mm, expected 100");
        Differs("another type is a mismatch", Compare(Seen with { TypeUid = OtherTypeUid }), "expected " + TypeUid);
        Differs("an unreadable type is a mismatch", Compare(Seen with { TypeUid = null }), "unreadable");
        Differs("a slab edge no floor hosts is a mismatch", Compare(Seen with { HostFloorUids = Array.Empty<string>() }), "not hosted by floor " + FloorUid);
        Differs("a slab edge hosted by another floor too is a mismatch", Compare(Seen with { HostFloorUids = new[] { FloorUid, OtherFloorUid } }), "also hosted by floor " + OtherFloorUid);
        Matches("a host UniqueId in other capitals matches", Compare(Seen with { HostFloorUids = new[] { FloorUid.ToUpperInvariant() } }));
        Differs("a slab edge without a box is a mismatch", Compare(Seen with { BoxMax = null }), "no bounding box");
        Differs("a slab edge along the north edge only is a mismatch", Compare(Seen with { BoxMin = new Vec3(0, 2700, 2650), BoxMax = new Vec3(4000, 3300, 2950) }), "does not reach (4000, 0)");
        Differs("a slab edge along the south edge only is a mismatch", Compare(Seen with { BoxMax = new Vec3(4000, 300, 2950) }), "does not reach (4000, 3000)");
        Matches("a box pushed out by the horizontal offset still holds the edges", Compare(Seen with { HorizontalOffsetMm = 400, BoxMin = new Vec3(400, -700, 2650), BoxMax = new Vec3(4700, 2600, 2950) }, Args(-50, 400)));
    }

    // The host floors are read from the whole document, not only the requested floors, so an unasked host shows.
    static void Hosts()
    {
        var floors = new[]
        {
            new SlabEdgeFloorDependents(FloorUid, new[] { WallUid, EdgeUid.ToUpperInvariant() }),
            new SlabEdgeFloorDependents(OtherFloorUid, new[] { EdgeUid }),
            new SlabEdgeFloorDependents(TypeUid, new[] { WallUid }),
        };
        var hosts = CommandRulesSlabEdge.Hosts(floors, EdgeUid);
        Check(hosts.SequenceEqual(new[] { FloorUid, OtherFloorUid }), "every floor of the document that lists the slab edge among its dependents is a host, ignoring case, in document order", string.Join(",", hosts));
        Check(CommandRulesSlabEdge.Hosts(floors, OtherTypeUid).Count == 0, "a slab edge no floor lists has no host");
        Differs("a host the request did not name is a mismatch", CommandReadbackSlabEdge.SlabEdge(Args(-50), TypeUid, new[] { South, East }, Seen with { HostFloorUids = hosts }), "also hosted by floor " + OtherFloorUid);
    }

    // No Revit runs here: the add-in source is checked for the filters Revit refuses at run time. HostedSweep subclasses
    // (SlabEdge, Fascia, Gutter) and their types are not supported by ElementClassFilter or OfClass (ArgumentException).
    static void NativeSource()
    {
        var root = RevitCommandPolicy.RepositoryRoot(AppContext.BaseDirectory);
        var directory = root is null ? null : Path.Combine(root, "runtimes", "revit-native");
        var files = directory is not null && Directory.Exists(directory) ? Directory.GetFiles(directory, "*.cs") : Array.Empty<string>();
        var unsupported = new System.Text.RegularExpressions.Regex(@"(ElementClassFilter|OfClass)\s*\(\s*typeof\s*\(\s*(SlabEdge|Fascia|Gutter)(Type)?\s*\)");
        var hits = files.SelectMany(file => unsupported.Matches(File.ReadAllText(file)).Select(match => Path.GetFileName(file) + ": " + match.Value)).ToArray();
        Check(files.Length > 0 && hits.Length == 0, "the add-in never filters SlabEdge, Fascia, Gutter or their types by class (Revit refuses it at run time)", files.Length == 0 ? "source not found" : string.Join("; ", hits));
        var executor = files.FirstOrDefault(file => Path.GetFileName(file) == "CommandsExecutorSlabEdge.cs");
        var text = executor is null ? "" : File.ReadAllText(executor);
        Check(text.Contains("BuiltInCategory.OST_EdgeSlab", StringComparison.Ordinal) && text.Contains("CommandRulesSlabEdge.Hosts(", StringComparison.Ordinal) && text.Contains("OfClass(typeof(Floor))", StringComparison.Ordinal),
            "the slab edge executor finds slab edges and their types by category and reads the hosts among every floor of the document");
    }

    static void Json()
    {
        var json = JsonNode.Parse(CommandReadbackSlabEdge.SlabEdgeJson(new[] { South, East with { SketchIndex = null } }, Seen))!["slab_edge"]!;
        var edges = json["edges"]!.AsArray();
        Check((string?)json["unique_id"] == EdgeUid && (string?)json["type_unique_id"] == TypeUid && json["host_floor_unique_ids"]!.ToJsonString() == "[\"" + FloorUid + "\"]"
            && (double?)json["vertical_offset_mm"] == -50 && (double?)json["horizontal_offset_mm"] == 0 && edges.Count == 2
            && (string?)edges[0]!["floor_unique_id"] == FloorUid && (int?)edges[0]!["index"] == 0 && edges[0]!["start"]!.ToJsonString() == "[4000,0,3000]" && edges[0]!["end"]!.ToJsonString() == "[0,0,3000]"
            && edges[1]!["index"] is null && edges[1]!.AsObject().ContainsKey("index") && json["box_min"]!.ToJsonString() == "[0,-300,2650]" && json["box_max"]!.ToJsonString() == "[4300,3000,2950]",
            "readback JSON: the slab edge, its type, hosts, offsets, the edges as read from the floor and its box", json.ToJsonString());
        var unread = JsonNode.Parse(CommandReadbackSlabEdge.SlabEdgeJson(new[] { South }, Seen with { TypeUid = null, VerticalOffsetMm = null, HorizontalOffsetMm = null, BoxMin = null, BoxMax = null, HostFloorUids = Array.Empty<string>() }))!["slab_edge"]!;
        Check(unread["type_unique_id"] is null && unread.AsObject().ContainsKey("type_unique_id") && unread["vertical_offset_mm"] is null && unread["horizontal_offset_mm"] is null && unread["box_min"] is null && unread["box_max"] is null && unread["host_floor_unique_ids"]!.AsArray().Count == 0,
            "what cannot be read is written as null or empty, never the request", unread.ToJsonString());
    }
}
