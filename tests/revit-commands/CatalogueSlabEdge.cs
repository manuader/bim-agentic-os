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
    // P9-39: the fake executor's index_note for an edge of an element that is not a floor (only under its SlabEdgeUnchecked
    // fault). P9-41: this note exists only in the fake (the add-in refuses a non-floor edge), so it has no text of its own.
    const string FakeNonFloorNote = "the element is not a floor, so it has no sketch edges to number";
    // P9-43: the one phrase saying so, required in the comment directly above FakeNonFloorNote and in the comment
    // directly above the fake's non-floor reply.
    const string FakeOnlyPhrase = "exists only in the fake (the add-in refuses a non-floor edge)";
    // P9-45: the IsDeclaration comment's two phrases on what stands before a dotted name: inside the walk only a
    // type-closing > may stand where a name part should; before the whole name a type-closing >, ], ? or ) is a type.
    const string WalkPhrase = "a non-word character other than a type-closing > where a name part should stand before a dot makes it a call";
    const string TypePhrase = "before the whole dotted name a type-closing >, ], ? or ) is a type";
    // P9-47: the HandWrap comment's phrase on what counts as a full line and which lines start a block.
    const string HandWrapPhrase = "a heading or list line followed by paragraph text counts as a full line, and a -, * or + list item starts a block";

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
        LabelFuzz();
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
        Check(spec is not null && spec.ArgsSchemaJson.Contains("index of the edge in the floor's outer boundary", StringComparison.Ordinal) && spec.ArgsSchemaJson.Contains("edges of openings, or of separate outlines within the outer boundary's box, in the floor's sketch are not numbered: pick them by line", StringComparison.Ordinal)
            && spec.ArgsSchemaJson.Contains("each end within 1 mm of the edge's end (a distance in plan)", StringComparison.Ordinal),
            "slab_edge.create says an index counts the outer boundary only, not openings or separate outlines (P9-28), and that the 1 mm is a distance from each end (P9-22)", spec?.ArgsSchemaJson ?? "");
        var all = RevitCommandCatalogue.All.ToList();
        var calloutAt = all.FindIndex(candidate => candidate.Name == "view.create_callout");
        Check(calloutAt >= 0 && all.Skip(calloutAt + 1).SequenceEqual(RevitCommandCatalogue.SlabEdges.Concat(RevitCommandCatalogue.Arrays).Concat(RevitCommandCatalogue.Railings).Concat(RevitCommandCatalogue.WallOpenings).Concat(RevitCommandCatalogue.WallAttaches).Concat(RevitCommandCatalogue.FoundationSlabs).Concat(RevitCommandCatalogue.Batch)), "All lists slab_edge.create after the callout commands (P9-18), then element.array (P9-21) and railing.create (P9-20), before command.batch");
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
    static SlabEdgeSketchCurve S(double x0, double y0, double x1, double y1, bool straight = true, int loop = 0) => new(straight, P(x0, y0), P(x1, y1), loop);
    static SlabEdgeTopEdge T(int key, double x0, double y0, double x1, double y1, double z = 3000) => new(key, new Vec3(x0, y0, z), new Vec3(x1, y1, z));
    static SlabEdgeRef I(int index, string floor = FloorUid) => new(floor, index, null, null);
    static SlabEdgeRef L(double x0, double y0, double x1, double y1, string floor = FloorUid) =>
        new(floor, null, new Point2(Length.FromMillimetres(x0), Length.FromMillimetres(y0)), new Point2(Length.FromMillimetres(x1), Length.FromMillimetres(y1)));

    // A 4000 x 3000 floor whose top face is at 3000; Revit's top edges run the other way round and start elsewhere.
    static SlabEdgeFloorFacts Bay() => new(FloorUid, null,
        new[] { S(0, 0, 4000, 0), S(4000, 0, 4000, 3000), S(4000, 3000, 0, 3000), S(0, 3000, 0, 0) },
        new[] { T(0, 0, 3000, 4000, 3000), T(1, 0, 0, 0, 3000), T(2, 4000, 0, 0, 0), T(3, 4000, 3000, 4000, 0) }, 1);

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
        Refuses("an element that is not a floor", () => CommandRulesSlabEdge.Pick(new SlabEdgeFloorFacts(WallUid, "Wall (Walls)", Array.Empty<SlabEdgeSketchCurve>(), Array.Empty<SlabEdgeTopEdge>(), 0), I(0, WallUid), "args.edges[0]"),
            RevitSlabEdgeCodes.EdgeNotFloorTopEdge, "args.edges[0].floor_uid", "Wall (Walls), not a floor");
        var stepped = bay with { TopEdges = bay.TopEdges.Append(T(4, 0, 0, 4000, 0, 3300)).ToArray() };
        Check(CommandRulesSlabEdge.Pick(stepped, I(0), "args.edges[0]") is { Edge.Key: 4 }, "of two top edges over one boundary edge the higher one is taken");
        var bare = bay with { Sketch = Array.Empty<SlabEdgeSketchCurve>() };
        Check(CommandRulesSlabEdge.Pick(bare, L(0, 0, 4000, 0), "args.edges[0]") is { SketchIndex: null, Edge.Key: 2 }, "a picked line needs no sketch; its index is then unknown");

        Tolerance(bay);
        Holes(bay);
        Sketches(bay);
        Arcs();
        Outlines(bay);
        Wording(bay);
        ApexExtent();
        EllipseExtent();
        SubMillimetreArcs(bay);

        var picked = new[] { first, CommandRulesSlabEdge.Pick(bay, L(4000, 3000, 0, 3000), "args.edges[1]"), CommandRulesSlabEdge.Pick(bay, L(4000, 0, 0, 0), "args.edges[2]") };
        Refuses("an index and a line naming the same edge", () => CommandRulesSlabEdge.CheckDistinct(picked), RevitCommandCodes.ArgsInvalid, "args.edges[2]", "args.edges[0]");
        var other = CommandRulesSlabEdge.Pick(bay with { UniqueId = OtherFloorUid }, I(0, OtherFloorUid), "args.edges[1]");
        CommandRulesSlabEdge.CheckDistinct(new[] { first, other });
        Check(CommandRulesSlabEdge.Floors(new[] { first, picked[1], other }).SequenceEqual(new[] { FloorUid, OtherFloorUid }), "the same edge key on two floors is two edges; the floors are listed once each, in request order");
    }

    // P9-22: the 1 mm the schema states is a distance from each end in plan, not 1 mm along x and 1 mm along y.
    static void Tolerance(SlabEdgeFloorFacts bay)
    {
        Refuses("a picked line whose ends are each 0.9 mm off in x and y (1.27 mm away)", () => CommandRulesSlabEdge.Pick(bay, L(4000.9, 3000.9, 3999.1, -0.9), "args.edges[0]"),
            RevitSlabEdgeCodes.EdgeNotFloorTopEdge, "args.edges[0].line", "no straight top edge of the floor runs from (4000.9, 3000.9) to (3999.1, -0.9) in plan (each end within 1 mm, either way)");
        Refuses("the same line reversed is refused too", () => CommandRulesSlabEdge.Pick(bay, L(3999.1, -0.9, 4000.9, 3000.9), "args.edges[0]"), RevitSlabEdgeCodes.EdgeNotFloorTopEdge, "args.edges[0].line");
        Refuses("one end 1.27 mm away and the other exact", () => CommandRulesSlabEdge.Pick(bay, L(4000, 3000, 4000.9, 0.9), "args.edges[0]"), RevitSlabEdgeCodes.EdgeNotFloorTopEdge, "args.edges[0].line");
        Check(CommandRulesSlabEdge.Pick(bay, L(4000.7, 3000.7, 3999.3, -0.7), "args.edges[0]") is { SketchIndex: 1, Edge.Key: 3 }, "ends each 0.7 mm off in x and y (0.99 mm away) pick the edge");
        Check(CommandRulesSlabEdge.Pick(bay, L(4000.999, 3000, 4000, -0.999), "args.edges[0]") is { SketchIndex: 1 }, "ends 0.999 mm away along one axis pick the edge");
        var shifted = bay with { TopEdges = bay.TopEdges.Where(edge => edge.Key != 2).Append(T(2, 4000.9, 0.9, 0.9, 0.9)).ToArray() };
        Refuses("an index whose top edge is 0.9 mm off in x and y at both ends", () => CommandRulesSlabEdge.Pick(shifted, I(0), "args.edges[0]"), RevitSlabEdgeCodes.EdgeNotFloorTopEdge, "args.edges[0].index", "no straight top edge of the floor lies over edge 0");
        var near = bay with { TopEdges = bay.TopEdges.Where(edge => edge.Key != 2).Append(T(2, 4000.7, 0.7, 0.7, 0.7)).ToArray() };
        Check(CommandRulesSlabEdge.Pick(near, I(0), "args.edges[0]") is { SketchIndex: 0, Edge.Key: 2 }, "an index whose top edge is 0.99 mm from the boundary edge's ends finds it");
    }

    // P9-22: an index counts the outer boundary only, whatever order Revit lists the sketch's loops in; an opening drawn
    // in the floor's sketch is reached by line.
    static void Holes(SlabEdgeFloorFacts bay)
    {
        var hole = new[] { S(1000, 1000, 1000, 2000, loop: 0), S(1000, 2000, 2000, 2000, loop: 0), S(2000, 2000, 2000, 1000, loop: 0), S(2000, 1000, 1000, 1000, loop: 0) };
        var holed = bay with
        {
            Sketch = hole.Concat(bay.Sketch.Select(curve => curve with { Loop = 1 })).ToArray(),
            TopEdges = bay.TopEdges.Concat(new[] { T(4, 1000, 2000, 1000, 1000), T(5, 2000, 2000, 1000, 2000), T(6, 2000, 1000, 2000, 2000), T(7, 1000, 1000, 2000, 1000) }).ToArray(),
        };
        Check(CommandRulesSlabEdge.Pick(holed, I(0), "args.edges[0]") is { SketchIndex: 0, Edge.Key: 2 }, "on a floor with a hole listed first, index 0 is still the first edge of the outer boundary");
        Check(CommandRulesSlabEdge.Pick(holed, I(3), "args.edges[0]") is { SketchIndex: 3, Edge.Key: 1 }, "on a floor with a hole the last index is the outer boundary's closing edge");
        Refuses("an index into the hole", () => CommandRulesSlabEdge.Pick(holed, I(4), "args.edges[0]"), RevitSlabEdgeCodes.EdgeNotFloorTopEdge, "args.edges[0].index",
            "the floor's outer boundary has 4 edges (index 0 to 3); the 4 edges of the 1 other loop in its sketch (an opening, or a separate outline within the outer boundary's box) are not numbered: pick them by line");
        Refuses("an index past the outer boundary and the hole", () => CommandRulesSlabEdge.Pick(holed, I(9), "args.edges[0]"), RevitSlabEdgeCodes.EdgeNotFloorTopEdge, "args.edges[0].index", "pick them by line");
        var inHole = CommandRulesSlabEdge.Pick(holed, L(1000, 1000, 2000, 1000), "args.edges[0]");
        Check(inHole is { SketchIndex: null, Edge.Key: 7 }, "a hole edge picked by line is found, with no index (an index counts the outer boundary only)", inHole.ToString());
        Check((inHole.NoIndex ?? "").Contains("the edge is not on the floor's outer boundary, whose edges alone are numbered", StringComparison.Ordinal), "a hole edge picked by line says it is not on the outer boundary (P9-34)", inHole.ToString());
        Check(CommandRulesSlabEdge.Pick(holed, L(4000, 0, 4000, 3000), "args.edges[0]") is { SketchIndex: 1, Edge.Key: 3 }, "an outer edge picked by line on a floor with a hole gets its outer boundary index");
        var twoHoles = holed with { Sketch = holed.Sketch.Concat(new[] { S(3000, 500, 3500, 500, loop: 2), S(3500, 500, 3500, 900, loop: 2), S(3500, 900, 3000, 500, loop: 2) }).ToArray() };
        Refuses("an index into one of two holes", () => CommandRulesSlabEdge.Pick(twoHoles, I(5), "args.edges[0]"), RevitSlabEdgeCodes.EdgeNotFloorTopEdge, "args.edges[0].index", "the 7 edges of the 2 other loops in its sketch (openings, or separate outlines within the outer boundary's box) are not numbered");
        var apart = bay with { Sketch = bay.Sketch.Concat(new[] { S(6000, 0, 8000, 0, loop: 1), S(8000, 0, 8000, 2000, loop: 1), S(8000, 2000, 6000, 0, loop: 1) }).ToArray() };
        var refused = Thrown(() => CommandRulesSlabEdge.Pick(apart, I(0), "args.edges[0]"));
        Check(refused is { Code: RevitSlabEdgeCodes.EdgeNotFloorTopEdge, Field: "args.edges[0].index" } && (refused.Detail ?? "").Contains("2 separate outlines", StringComparison.Ordinal) && (refused.Detail ?? "").Contains("pick the edge by line", StringComparison.Ordinal),
            "a floor sketch of two separate outlines has no single outer boundary to number: an index is refused, saying to pick by line", refused is null ? "accepted" : refused.Code + " at " + refused.Field + " (" + refused.Detail + ")");
        var apartLine = CommandRulesSlabEdge.Pick(apart, L(0, 0, 4000, 0), "args.edges[0]");
        Check(apartLine is { SketchIndex: null, Edge.Key: 2 } && (apartLine.NoIndex ?? "").Contains("the floor's sketch has 2 separate outlines, so its edges are not numbered", StringComparison.Ordinal),
            "on a floor of two outlines a picked line has no index and says why (P9-34)", apartLine.ToString());
    }

    // P9-22 review: an arc's box is not the box of its ends. A round floor (R 2000, two arcs ending at 45 and 225 degrees)
    // around a diamond hole wider than the arcs' ends: the outer loop is the round one, from the points along the arcs.
    static SlabEdgeSketchCurve Arc(double x0, double y0, double x1, double y1, int loop, params (double X, double Y)[] through) =>
        new(false, P(x0, y0), P(x1, y1), loop, through.Select(point => P(point.X, point.Y)).ToArray());
    static SlabEdgeFloorFacts Round(params SlabEdgeSketchCurve[] hole) => new(FloorUid, null,
        hole.Concat(new[]
        {
            Arc(1414.2, 1414.2, -1414.2, -1414.2, 1, (0, 2000), (-1414.2, 1414.2), (-2000, 0)),
            Arc(-1414.2, -1414.2, 1414.2, 1414.2, 1, (0, -2000), (1414.2, -1414.2), (2000, 0)),
        }).ToArray(),
        hole.Select((curve, i) => T(10 + i, curve.Start.X, curve.Start.Y, curve.End.X, curve.End.Y)).ToArray(), 1);

    static void Arcs()
    {
        var round = Round(S(1440, 0, 0, 1440), S(0, 1440, -1440, 0), S(-1440, 0, 0, -1440), S(0, -1440, 1440, 0));
        var outer = CommandRulesSlabEdge.Outer(round.Sketch, out var outlines);
        Check(outer is { Count: 2 } && outer.All(curve => curve.Loop == 1) && outlines == 1, "the round loop around a diamond hole wider than the arcs' ends is the outer boundary", "outlines " + outlines + ", outer loop " + (outer is null ? "none" : outer[0].Loop.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        Refuses("index 0 on a round floor with a diamond hole is its curved edge, never a hole edge", () => CommandRulesSlabEdge.Pick(round, I(0), "args.edges[0]"),
            RevitSlabEdgeCodes.EdgeNotFloorTopEdge, "args.edges[0].index", "edge 0 of the floor's outer boundary is curved");
        Refuses("index 2 on the round floor is past its 2 edges; the hole's 4 are not numbered", () => CommandRulesSlabEdge.Pick(round, I(2), "args.edges[0]"),
            RevitSlabEdgeCodes.EdgeNotFloorTopEdge, "args.edges[0].index", "the floor's outer boundary has 2 edges (index 0 to 1); the 4 edges of the 1 other loop in its sketch (an opening, or a separate outline within the outer boundary's box) are not numbered: pick them by line");
        var holeEdge = CommandRulesSlabEdge.Pick(round, L(1440, 0, 0, 1440), "args.edges[0]");
        Check(holeEdge is { SketchIndex: null, Edge.Key: 10 }, "a hole edge of the round floor picked by line has no index", holeEdge.ToString());
        // A hole wide in x and low in y: by the arcs' ends alone neither box holds the other (two outlines).
        var wide = Round(S(1440, 0, 0, 1000), S(0, 1000, -1440, 0), S(-1440, 0, 0, -1000), S(0, -1000, 1440, 0));
        Refuses("a round floor whose arcs bulge around a wide hole is one outline, not two", () => CommandRulesSlabEdge.Pick(wide, I(1), "args.edges[0]"),
            RevitSlabEdgeCodes.EdgeNotFloorTopEdge, "args.edges[0].index", "edge 1 of the floor's outer boundary is curved");
    }

    // Every loop whose box lies inside another's (within the 1 mm plan tolerance) is left unnumbered, an opening or a
    // separate outline such as a square in an L's notch, and is named a loop, not an opening; two loops whose boxes hold
    // each other (the same box, or boxes that differ only by rounding) leave no one outer boundary.
    static void Outlines(SlabEdgeFloorFacts bay)
    {
        var ell = bay with
        {
            Sketch = new[] { S(0, 0, 4000, 0), S(4000, 0, 4000, 1000), S(4000, 1000, 1000, 1000), S(1000, 1000, 1000, 3000), S(1000, 3000, 0, 3000), S(0, 3000, 0, 0) }
                .Concat(new[] { S(3000, 2000, 3500, 2000, loop: 1), S(3500, 2000, 3500, 2500, loop: 1), S(3500, 2500, 3000, 2500, loop: 1), S(3000, 2500, 3000, 2000, loop: 1) }).ToArray(),
            TopEdges = new[] { T(0, 0, 0, 4000, 0) },
        };
        Check(CommandRulesSlabEdge.Pick(ell, I(0), "args.edges[0]") is { SketchIndex: 0, Edge.Key: 0 }, "an L floor with a separate square in its notch numbers the L");
        // P9-25: the square is a separate outline, not a hole: the refusal names it a loop, never "1 opening".
        var notch = Thrown(() => CommandRulesSlabEdge.Pick(ell, I(6), "args.edges[0]"));
        Check(notch is { Code: RevitSlabEdgeCodes.EdgeNotFloorTopEdge, Field: "args.edges[0].index" }
            && (notch.Detail ?? "").Contains("the floor's outer boundary has 6 edges (index 0 to 5); the 4 edges of the 1 other loop in its sketch (an opening, or a separate outline within the outer boundary's box) are not numbered: pick them by line", StringComparison.Ordinal)
            && !(notch.Detail ?? "").Contains("1 opening", StringComparison.Ordinal),
            "the square in the L's notch is named a loop or outline, not an opening", notch is null ? "accepted" : notch.Code + " at " + notch.Field + " (" + notch.Detail + ")");
        var twin = bay with { Sketch = bay.Sketch.Concat(new[] { S(2000, 0, 4000, 1500, loop: 1), S(4000, 1500, 2000, 3000, loop: 1), S(2000, 3000, 0, 1500, loop: 1), S(0, 1500, 2000, 0, loop: 1) }).ToArray() };
        Refuses("two loops with the same box leave no one outer boundary", () => CommandRulesSlabEdge.Pick(twin, I(0), "args.edges[0]"), RevitSlabEdgeCodes.EdgeNotFloorTopEdge, "args.edges[0].index",
            "the floor's sketch has no one outer boundary, so its edges are not numbered; pick the edge by line");
        // P9-25: a diamond whose box differs from the bay's by 0.4 mm (rounding) is no outer boundary of its own, and
        // the bay is none either: boxes are compared within the 1 mm plan tolerance.
        var rounded = bay with { Sketch = bay.Sketch.Concat(new[] { S(2000, -0.4, 4000.4, 1500, loop: 1), S(4000.4, 1500, 2000, 3000.4, loop: 1), S(2000, 3000.4, -0.4, 1500, loop: 1), S(-0.4, 1500, 2000, -0.4, loop: 1) }).ToArray() };
        Check(CommandRulesSlabEdge.Outer(rounded.Sketch, out _) is null, "two outlines whose boxes differ only by rounding have no one outer boundary");
        Refuses("two outlines whose boxes differ only by rounding refuse an index", () => CommandRulesSlabEdge.Pick(rounded, I(0), "args.edges[0]"), RevitSlabEdgeCodes.EdgeNotFloorTopEdge, "args.edges[0].index",
            "the floor's sketch has no one outer boundary, so its edges are not numbered; pick the edge by line");
        var under = bay with { Sketch = bay.Sketch.Concat(new[] { S(2000, 0.4, 3999.6, 1500, loop: 1), S(3999.6, 1500, 2000, 2999.6, loop: 1), S(2000, 2999.6, 0.4, 1500, loop: 1), S(0.4, 1500, 2000, 0.4, loop: 1) }).ToArray() };
        Check(CommandRulesSlabEdge.Outer(under.Sketch, out _) is null, "a diamond 0.4 mm inside the bay's box is no hole of it either: no one outer boundary");
    }

    // P9-25: curved edges and loops are named the way the out-of-range message names them.
    static void Wording(SlabEdgeFloorFacts bay)
    {
        Refuses("on a floor of one loop the out-of-range message says boundary", () => CommandRulesSlabEdge.Pick(bay, I(4), "args.edges[0]"), RevitSlabEdgeCodes.EdgeNotFloorTopEdge, "args.edges[0].index", "the floor's boundary has 4 edges (index 0 to 3)");
        var curved = bay with { Sketch = new[] { S(0, 0, 4000, 0, straight: false) }.Concat(bay.Sketch.Skip(1)).ToArray() };
        Refuses("on a floor of one loop the curved-edge message says boundary too", () => CommandRulesSlabEdge.Pick(curved, I(0), "args.edges[0]"), RevitSlabEdgeCodes.EdgeNotFloorTopEdge, "args.edges[0].index",
            "edge 0 of the floor's boundary is curved; slab_edge.create takes straight edges only");
        var hole = new[] { S(1000, 1000, 1000, 2000, loop: 1), S(1000, 2000, 2000, 2000, loop: 1), S(2000, 2000, 2000, 1000, loop: 1), S(2000, 1000, 1000, 1000, loop: 1) };
        Refuses("on a floor with a hole the curved-edge message says outer boundary, like the out-of-range one", () => CommandRulesSlabEdge.Pick(curved with { Sketch = curved.Sketch.Concat(hole).ToArray() }, I(0), "args.edges[0]"),
            RevitSlabEdgeCodes.EdgeNotFloorTopEdge, "args.edges[0].index", "edge 0 of the floor's outer boundary is curved; slab_edge.create takes straight edges only");
        var cut = bay with { Sketch = bay.Sketch.Concat(hole).ToArray(), TopEdges = bay.TopEdges.Where(edge => edge.Key != 2).Append(T(2, 4000, 0, 1000, 0)).ToArray() };
        Refuses("on a floor with a hole a boundary edge no top edge follows is an edge of its outer boundary", () => CommandRulesSlabEdge.Pick(cut, I(0), "args.edges[0]"),
            RevitSlabEdgeCodes.EdgeNotFloorTopEdge, "args.edges[0].index", "no straight top edge of the floor lies over edge 0 of its outer boundary");
    }

    // P9-25: a round floor (R 2000 about the origin, two semicircles) whose tessellated points miss the apex (0, 2000)
    // by 2 mm, around a diamond hole whose top vertex is just below the apex. Arc(through) points stop at y 1998.
    static SlabEdgeFloorFacts Apex(double holeTop, bool withCentre) => new(FloorUid, null,
        new[] { S(0, holeTop, -500, 1000), S(-500, 1000, 0, 500), S(0, 500, 500, 1000), S(500, 1000, 0, holeTop) }
            .Concat(new[]
            {
                new SlabEdgeSketchCurve(false, P(2000, 0), P(-2000, 0), 1, new[] { P(1414.2, 1414.2), P(89.4, 1998), P(-89.4, 1998), P(-1414.2, 1414.2) }, withCentre ? P(0, 0) : null, withCentre ? 2000 : null),
                new SlabEdgeSketchCurve(false, P(-2000, 0), P(2000, 0), 1, new[] { P(-1414.2, -1414.2), P(-89.4, -1998), P(89.4, -1998), P(1414.2, -1414.2) }, withCentre ? P(0, 0) : null, withCentre ? 2000 : null),
            }).ToArray(),
        Array.Empty<SlabEdgeTopEdge>(), 1);

    static void ApexExtent()
    {
        void Numbers(string name, SlabEdgeFloorFacts round)
        {
            var outer = CommandRulesSlabEdge.Outer(round.Sketch, out var outlines);
            Check(outer is { Count: 2 } && outer.All(curve => curve.Loop == 1) && outlines == 1, name, "outlines " + outlines + ", outer loop " + (outer is null ? "none" : outer[0].Loop.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            Refuses(name + ": index 0 is its curved edge", () => CommandRulesSlabEdge.Pick(round, I(0), "args.edges[0]"), RevitSlabEdgeCodes.EdgeNotFloorTopEdge, "args.edges[0].index", "edge 0 of the floor's outer boundary is curved");
        }
        Numbers("a round floor whose arcs carry centre and radius numbers the outer loop around a hole vertex 0.5 mm below the apex its tessellation misses by 2 mm", Apex(1999.5, true));
        Numbers("a round floor whose tessellation misses the apex by 2 mm numbers the outer loop around a hole vertex 0.6 mm above the last point (1 mm tolerance)", Apex(1998.6, false));
        var lower = new SlabEdgeSketchCurve(false, P(-2000, 0), P(2000, 0), 1, new[] { P(0, -2000) }, P(0, 0), 2000);
        Check(CommandRulesSlabEdge.Outer(new[] { S(0, 1999.5, -500, 1000, loop: 0), S(-500, 1000, 500, 1000, loop: 0), S(500, 1000, 0, 1999.5, loop: 0), lower, S(2000, 0, -2000, 0, loop: 1) }, out var bowl) is null && bowl == 2,
            "an arc's extremes count only on its own side of its chord: a half-round floor below y 0 does not hold a hole up to y 1999.5", "outlines " + bowl);
    }

    // P9-28: a floor bounded by a half-ellipse (centre (0, 0), radius 3000 along a major axis turned 30 degrees, 1500
    // across it, from (2598.076, 1500) to (-2598.076, -1500) on the axis's left) and its chord. Its apex (1472.971,
    // 1984.313) is at parameter 40.9 degrees, not at the midpoint (-750, 1299.038) Curve.Evaluate(0.5) gives; its
    // tessellated points stop 2 mm short, at y 1982.313; its leftmost point (-2704.163, -1080.865) is 106 mm past them.
    // A triangular hole is listed first, its vertex at (x, y). extremes false: the edge carries no centre, radii or axis.
    static SlabEdgeFloorFacts HalfEllipse(double x, double y, bool leftward = false, bool extremes = true) => new(FloorUid, null,
        (leftward ? new[] { S(x, y, -2300, -900), S(-2300, -900, -2300, -1200), S(-2300, -1200, x, y) } : new[] { S(x, y, x - 300, 1484.313), S(x - 300, 1484.313, x + 300, 1484.313), S(x + 300, 1484.313, x, y) })
            .Concat(new[]
            {
                new SlabEdgeSketchCurve(false, P(2598.076, 1500), P(-2598.076, -1500), 1,
                    new[] { P(2598.076, 1500), P(1573.279, 1982.313), P(1369.693, 1982.313), P(1306.787, 1979.219), P(-2367.447, -142.102), P(-2598.076, -1500), P(-750, 1299.038) },
                    extremes ? P(0, 0) : null, extremes ? 3000 : null, extremes ? 1500 : null, extremes ? P(Math.Cos(Math.PI / 6), Math.Sin(Math.PI / 6)) : null),
                S(-2598.076, -1500, 2598.076, 1500, loop: 1),
            }).ToArray(),
        Array.Empty<SlabEdgeTopEdge>(), 1);

    static void EllipseExtent()
    {
        void Numbers(string name, SlabEdgeFloorFacts floor)
        {
            var outer = CommandRulesSlabEdge.Outer(floor.Sketch, out var outlines);
            Check(outer is { Count: 2 } && outer.All(curve => curve.Loop == 1) && outlines == 1, name, "outlines " + outlines + ", outer loop " + (outer is null ? "none" : outer[0].Loop.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            Refuses(name + ": index 0 is its elliptical edge", () => CommandRulesSlabEdge.Pick(floor, I(0), "args.edges[0]"), RevitSlabEdgeCodes.EdgeNotFloorTopEdge, "args.edges[0].index", "edge 0 of the floor's outer boundary is curved");
        }
        // P9-31: this first case is 0.5 mm above the tessellated points, so the 1 mm box tolerance alone covers it (pinned
        // below without centre, radii or axis); the next two need the ellipse's extremes.
        Numbers("a rotated half-ellipse floor whose tessellation stops 2 mm short of its off-midpoint apex numbers the outer loop around a hole vertex 1.5 mm below the apex, 0.5 mm above its tessellated points (covered by the 1 mm tolerance alone)", HalfEllipse(1472.971, 1982.813));
        Numbers("the half-ellipse floor without centre, radii or axis still numbers the outer loop around a hole vertex 0.5 mm above its tessellated points (the 1 mm tolerance alone)", HalfEllipse(1472.971, 1982.813, extremes: false));
        Check(CommandRulesSlabEdge.Outer(HalfEllipse(1472.971, 1983.813, extremes: false).Sketch, out var bare) is null && bare == 2,
            "without centre, radii or axis a hole vertex 1.5 mm above the half-ellipse's tessellated points is outside its box: the next case needs the extremes", "outlines " + bare);
        Numbers("the half-ellipse floor numbers the outer loop around a hole vertex 0.5 mm below the apex, 1.5 mm above its tessellated points (the ellipse's extremes from centre, radii and axis)", HalfEllipse(1472.971, 1983.813));
        Numbers("the half-ellipse floor numbers the outer loop around a hole vertex 0.66 mm inside its leftmost point, 105 mm past its tessellated points", HalfEllipse(-2703.5, -1080.865, leftward: true));
        Check(CommandRulesSlabEdge.Outer(HalfEllipse(1472.971, 1985.813).Sketch, out var above) is null && above == 2,
            "the ellipse's extremes are not overstated: a hole vertex 1.5 mm above the half-ellipse's apex is outside its box (a circle of radius 3000 would hold it)", "outlines " + above);
    }

    // P9-31: a sub-millimetre arc of a large circle or ellipse is not a closed curve: its chord is under 1 mm, but so is
    // every point along it from its start, so it adds no extremes and its loop is not boxed as the whole curve. Closure
    // needs a small chord and a point along it far from the start. The bay's square hole (1000 to 2000), listed first,
    // ends its bottom edge in a 0.5 mm arc from (1000.5, 1000) to (1000, 1000) whose whole curve would reach far outside
    // the bay (a circle R 3000 centred (1000.25, 4000) or an ellipse 3000 by 1500 centred (1000.25, 2500)).
    static SlabEdgeFloorFacts Notched(SlabEdgeFloorFacts bay, PlanPoint centre, double radius, double? across = null, PlanPoint? axis = null) => bay with
    {
        Sketch = new[]
        {
            S(1000, 1000, 1000, 2000, loop: 1), S(1000, 2000, 2000, 2000, loop: 1), S(2000, 2000, 2000, 1000, loop: 1), S(2000, 1000, 1000.5, 1000, loop: 1),
            new SlabEdgeSketchCurve(false, P(1000.5, 1000), P(1000, 1000), 1, new[] { P(1000.5, 1000), P(1000, 1000), P(1000.25, 1000) }, centre, radius, across, axis),
        }.Concat(bay.Sketch).ToArray(),
    };

    static void SubMillimetreArcs(SlabEdgeFloorFacts bay)
    {
        void StaysHole(string name, SlabEdgeFloorFacts floor)
        {
            var outer = CommandRulesSlabEdge.Outer(floor.Sketch, out var outlines);
            Check(outer is { Count: 4 } && outer.All(curve => curve.Loop == 0) && outlines == 1, name, "outlines " + outlines + ", outer loop " + (outer is null ? "none" : outer[0].Loop.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            // P9-34: the pick runs inside Thrown, and its result is checked outside it.
            ResolvedSlabEdge? picked = null;
            var refused = Thrown(() => picked = CommandRulesSlabEdge.Pick(floor, I(0), "args.edges[0]"));
            Check(refused is null && picked is { SketchIndex: 0, Edge.Key: 2 }, name + ": index 0 is accepted as the bay's first edge",
                refused is null ? picked?.ToString() ?? "" : refused.Code + " at " + refused.Field + " (" + refused.Detail + ")");
            Refuses(name + ": the hole's 5 edges are not numbered", () => CommandRulesSlabEdge.Pick(floor, I(4), "args.edges[0]"), RevitSlabEdgeCodes.EdgeNotFloorTopEdge, "args.edges[0].index",
                "the floor's outer boundary has 4 edges (index 0 to 3); the 5 edges of the 1 other loop in its sketch");
        }
        StaysHole("a hole whose 0.5 mm arc belongs to a circle R 3000 reaching past the bay stays a hole of the bay", Notched(bay, P(1000.25, 4000), 3000));
        StaysHole("a hole whose 0.5 mm arc belongs to an ellipse 3000 by 1500 reaching past the bay stays a hole of the bay", Notched(bay, P(1000.25, 2500), 3000, 1500, P(1, 0)));
        // P9-34: a separate small outline beside the bay (6000 to 6500 by 1000 to 1500) whose left side holds a 0.5 mm arc
        // of a circle R 3000 centred (3000, 1250.25): that whole circle (x 0 to 6000, y -1749.75 to 4250.25) would hold
        // the bay, so boxed as the whole curve the outline would swallow the bay and become the outer boundary. Its arc
        // is not closed (no point along it is far from its start), so the floor stays two separate outlines.
        SlabEdgeFloorFacts Beside(bool closed) => bay with
        {
            Sketch = bay.Sketch.Concat(new[]
            {
                S(6000, 1000, 6500, 1000, loop: 1), S(6500, 1000, 6500, 1500, loop: 1), S(6500, 1500, 6000, 1500, loop: 1), S(6000, 1500, 6000, 1250.5, loop: 1),
                new SlabEdgeSketchCurve(false, P(6000, 1250.5), P(6000, 1250), 1,
                    closed ? new[] { P(6000, 1250.5), P(3000, 4250.25), P(0, 1250.25), P(3000, -1749.75), P(6000, 1250) } : new[] { P(6000, 1250.5), P(6000, 1250), P(6000, 1250.25) },
                    P(3000, 1250.25), 3000),
                S(6000, 1250, 6000, 1000, loop: 1),
            }).ToArray(),
        };
        var beside = CommandRulesSlabEdge.Outer(Beside(false).Sketch, out var besideOutlines);
        Check(beside is null && besideOutlines == 2, "a separate small outline whose 0.5 mm arc belongs to a circle that would hold the bay does not become the outer boundary: two separate outlines",
            "outlines " + besideOutlines + ", outer loop " + (beside is null ? "none" : beside[0].Loop.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        Refuses("an index on the bay beside that small outline is refused as two separate outlines", () => CommandRulesSlabEdge.Pick(Beside(false), I(0), "args.edges[0]"), RevitSlabEdgeCodes.EdgeNotFloorTopEdge, "args.edges[0].index",
            "the floor's sketch has 2 separate outlines, so its edges are not numbered; pick the edge by line");
        var swallowed = CommandRulesSlabEdge.Outer(Beside(true).Sketch, out var swallowedOutlines);
        Check(swallowed is { Count: 6 } && swallowed.All(curve => curve.Loop == 1) && swallowedOutlines == 1, "contrast: the same outline whose arc truly goes round that circle (points along it far from its start) holds the bay and is the outer boundary",
            "outlines " + swallowedOutlines);
        // A closed arc (chord 0, its points reaching the far side) still adds all four extremes: a full circle R 2000 whose
        // tessellation (22.5 + 45k degrees) stops at y 1847.759 holds a diamond hole up to y 1999.5.
        var points = Enumerable.Range(0, 8).Select(k => (22.5 + 45 * k) * Math.PI / 180).Select(t => P(2000 * Math.Cos(t), 2000 * Math.Sin(t))).Prepend(P(2000, 0)).Append(P(2000, 0)).Append(P(-2000, 0)).ToArray();
        SlabEdgeSketchCurve[] Circle(bool extremes) => new[] { S(0, 1999.5, -500, 1000), S(-500, 1000, 0, 500), S(0, 500, 500, 1000), S(500, 1000, 0, 1999.5),
            new SlabEdgeSketchCurve(false, P(2000, 0), P(2000, 0), 1, points, extremes ? P(0, 0) : null, extremes ? 2000 : null) };
        var full = CommandRulesSlabEdge.Outer(Circle(true), out var fullOutlines);
        Check(full is { Count: 1 } && full[0].Loop == 1 && fullOutlines == 1, "a closed circle whose tessellation misses its apex by 152 mm still holds a hole up to y 1999.5 by its extremes", "outlines " + fullOutlines);
        Check(CommandRulesSlabEdge.Outer(Circle(false), out var plain) is null && plain == 2, "without centre and radius the closed circle's points alone do not hold that hole", "outlines " + plain);
    }

    // P9-22: a floor that does not own exactly one sketch has no boundary to number; the refusal prints no range.
    static void Sketches(SlabEdgeFloorFacts bay)
    {
        void NoRange(string name, SlabEdgeFloorFacts floor, string detail)
        {
            var error = Thrown(() => CommandRulesSlabEdge.Pick(floor, I(0), "args.edges[0]"));
            Check(error is { Code: RevitSlabEdgeCodes.EdgeNotFloorTopEdge, Field: "args.edges[0].index" } && (error.Detail ?? "").Contains(detail, StringComparison.Ordinal) && !(error.Detail ?? "").Contains("-1", StringComparison.Ordinal) && !(error.Detail ?? "").Contains("index 0 to", StringComparison.Ordinal),
                name, error is null ? "accepted" : error.Code + " at " + error.Field + " (" + error.Detail + ")");
        }
        NoRange("a floor that owns no sketch is refused without an index range", bay with { Sketch = Array.Empty<SlabEdgeSketchCurve>(), Sketches = 0 }, "the floor owns no sketch, so its edges are not numbered; pick the edge by line");
        NoRange("a floor that owns two sketches is refused without an index range", bay with { Sketch = Array.Empty<SlabEdgeSketchCurve>(), Sketches = 2 }, "the floor owns 2 sketches, not one, so its edges are not numbered; pick the edge by line");
        NoRange("a floor whose one sketch has no edges is refused without an index range", bay with { Sketch = Array.Empty<SlabEdgeSketchCurve>() }, "the floor's sketch has no edges; pick the edge by line");
        Check(CommandRulesSlabEdge.Pick(bay with { Sketches = 2 }, L(0, 0, 4000, 0), "args.edges[0]") is { SketchIndex: null, Edge.Key: 2 }, "a floor of two sketches: a picked line is found with no index");
        // P9-31: a sketch curve without ends (Curve.IsBound false, such as a full circle or ellipse) has no GetEndPoint;
        // the executor reads none of the sketch and counts it, and an index is refused with a message, never a throw.
        NoRange("a floor whose sketch has an unbound curve is refused without an index range", bay with { Sketch = Array.Empty<SlabEdgeSketchCurve>(), Unbound = 1 },
            "the floor's sketch has 1 curve without ends (an unbound curve, such as a full circle or ellipse), so its edges are not numbered; pick the edge by line");
        NoRange("two unbound curves are counted", bay with { Sketch = Array.Empty<SlabEdgeSketchCurve>(), Unbound = 2 }, "the floor's sketch has 2 curves without ends");
        Check(CommandRulesSlabEdge.Pick(bay with { Sketch = Array.Empty<SlabEdgeSketchCurve>(), Unbound = 1 }, L(0, 0, 4000, 0), "args.edges[0]") is { SketchIndex: null, Edge.Key: 2 }, "a floor whose sketch has an unbound curve: a picked line is found with no index");
        // P9-34: a line pick with no index says why, in the words an index refusal would use.
        void Why(string name, SlabEdgeFloorFacts floor, SlabEdgeRef line, string detail)
        {
            var picked = CommandRulesSlabEdge.Pick(floor, line, "args.edges[0]");
            Check(picked.SketchIndex is null && (picked.NoIndex ?? "").Contains(detail, StringComparison.Ordinal), name, picked.ToString());
        }
        Why("a line picked on a floor whose sketch has an unbound curve says why it has no index", bay with { Sketch = Array.Empty<SlabEdgeSketchCurve>(), Unbound = 1 }, L(0, 0, 4000, 0),
            "the floor's sketch has 1 curve without ends (an unbound curve, such as a full circle or ellipse), so its edges are not numbered");
        Why("two unbound curves are counted in a line pick's reason too", bay with { Sketch = Array.Empty<SlabEdgeSketchCurve>(), Unbound = 2 }, L(4000, 0, 4000, 3000), "the floor's sketch has 2 curves without ends");
        Why("a line picked on a floor of two sketches says why it has no index", bay with { Sketches = 2 }, L(0, 0, 4000, 0), "the floor owns 2 sketches, not one, so its edges are not numbered");
        Why("a line picked on a floor that owns no sketch says why it has no index", bay with { Sketch = Array.Empty<SlabEdgeSketchCurve>(), Sketches = 0 }, L(0, 0, 4000, 0), "the floor owns no sketch");
        Why("a line picked on a floor whose sketch has no edges says why it has no index", bay with { Sketch = Array.Empty<SlabEdgeSketchCurve>() }, L(0, 0, 4000, 0), "the floor's sketch has no edges");
        var numbered = CommandRulesSlabEdge.Pick(bay, L(0, 0, 4000, 0), "args.edges[0]");
        Check(numbered is { SketchIndex: 0, NoIndex: null }, "a line picked on a numbered boundary edge has its index and no reason", numbered.ToString());
        Check(CommandRulesSlabEdge.Pick(bay, I(0), "args.edges[0]") is { SketchIndex: 0, NoIndex: null }, "an index pick carries no reason");
        // P9-37: a floor of one loop has no openings or separate outlines, so the reason for a line off its boundary
        // names neither (a join or cut that shortened a top edge is what leaves it unnumbered).
        var cut = bay with { TopEdges = bay.TopEdges.Where(edge => edge.Key != 2).Append(T(2, 4000, 0, 1000, 0)).ToArray() };
        var shortened = CommandRulesSlabEdge.Pick(cut, L(4000, 0, 1000, 0), "args.edges[0]");
        var note = shortened.NoIndex ?? "";
        Check(shortened is { SketchIndex: null, Edge.Key: 2 } && note.Contains("the floor's boundary", StringComparison.Ordinal) && note.Contains("a join or cut", StringComparison.Ordinal)
            && !note.Contains("opening", StringComparison.Ordinal) && !note.Contains("separate outline", StringComparison.Ordinal) && !note.Contains("outer", StringComparison.Ordinal),
            "on a floor with one loop a line off the boundary says so without naming openings, separate outlines or an outer boundary (P9-37)", shortened.ToString());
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
        Check(text.Contains("is Ellipse", StringComparison.Ordinal) && text.Contains(".RadiusX", StringComparison.Ordinal) && text.Contains(".RadiusY", StringComparison.Ordinal) && text.Contains(".XDirection", StringComparison.Ordinal),
            "the slab edge executor gives an elliptical sketch edge its centre, radii and axis, so its extremes count (P9-28)");
        Check(BoundBeforeEnds(text), "the slab edge executor's FloorSketch checks a sketch curve is bound before reading its ends, in code (P9-31, P9-34)");
        // P9-34: planted sources: a comment or a string naming Curve.IsBound does not satisfy the check; code does.
        const string Header = "//   Curve.IsBound (P9-31: an unbound sketch curve has no ends and is counted, not read),\n";
        const string Next = "\n    static (SlabEdgeTopEdge[] Edges, Reference[] References) FloorTopEdges(Document d, Floor floor) { var line = curve.IsBound; }\n";
        string Sketch(string body) => "    static (SlabEdgeSketchCurve[] Curves, int Sketches, int Unbound) FloorSketch(Floor floor)\n    {\n" + body + "    }\n";
        const string Read = "        foreach (Curve curve in loop) curves.Add(new SlabEdgeSketchCurve(curve is Line, Plan(curve.GetEndPoint(0)), Plan(curve.GetEndPoint(1)), number));\n";
        Check(!BoundBeforeEnds(Header + Sketch(Read) + Next), "planted: a header comment naming Curve.IsBound before a FloorSketch that never checks it fails the check");
        Check(!BoundBeforeEnds(Sketch("        // skip curves whose curve.IsBound is false\n" + Read) + Next), "planted: a comment inside FloorSketch naming curve.IsBound fails the check");
        Check(!BoundBeforeEnds(Sketch("        /* curve.IsBound */ var note = \"curve.IsBound\";\n" + Read) + Next), "planted: a block comment and a string naming curve.IsBound fail the check");
        Check(!BoundBeforeEnds(Sketch(Read + "        foreach (Curve curve in loop) if (!curve.IsBound) unbound++;\n") + Next), "planted: an IsBound check after the ends are read fails the check");
        Check(BoundBeforeEnds(Header + Sketch("        foreach (Curve curve in loop)\n        {\n            if (!curve.IsBound) { unbound++; continue; } // \"\n" + Read + "        }\n") + Next),
            "planted: an IsBound check in code before the ends are read passes the check");
        // P9-37: Method() ends a member at its closing brace, whatever modifiers the next member has.
        const string EndsBody = "        foreach (Curve curve in loop) curves.Add(Ends(curve));\n";
        foreach (var modifiers in new[] { "internal static", "private static", "public", "static" })
        {
            var follower = "    " + modifiers + " SlabEdgeSketchCurve Ends(Curve curve)\n    {\n        if (!curve.IsBound) return null;\n        return new SlabEdgeSketchCurve(true, Plan(curve.GetEndPoint(0)), Plan(curve.GetEndPoint(1)));\n    }\n";
            var planted = Sketch(EndsBody) + follower;
            var member = Method(planted, "FloorSketch(Floor floor)");
            Check(member == "FloorSketch(Floor floor)\n    {\n" + EndsBody + "    }", "planted: Method() stops FloorSketch at its closing brace when the next member is " + modifiers + " (P9-37)", member);
            Check(!BoundBeforeEnds(planted), "planted: a FloorSketch that reads no IsBound itself fails the check though the next member, " + modifiers + ", does (P9-37)");
        }
        Check(Method("    static int Twice(int x) => x * 2;\n    internal static int Other() { return 1; }\n", "Twice(int x)") == "Twice(int x) => x * 2;", "planted: Method() ends an expression-bodied member at its semicolon (P9-37)");
        Check(Method("    static int[] Lambda() => new[] { 1 }.Select(x => { return x; }).ToArray();\n    private static int Other() { return 1; }\n", "Lambda()") == "Lambda() => new[] { 1 }.Select(x => { return x; }).ToArray();",
            "planted: Method() ends an expression body at its own semicolon, past the braces of a lambda within it (P9-37)");
        Check(Method("    static int Nested()\n    {\n        if (true) { return 1; }\n        return 2;\n    }\n    private static int Other() { return 3; }\n", "Nested()") == "Nested()\n    {\n        if (true) { return 1; }\n        return 2;\n    }",
            "planted: Method() counts nested braces to the member's own closing brace (P9-37)");
        // P9-34: FloorSketch's unbound/bound choice is braced, so a later line cannot fall outside the else unseen.
        var sketchCode = System.Text.RegularExpressions.Regex.Replace(Method(CodeOnly(text), "FloorSketch(Floor floor)"), @"\s+", "");
        Check(sketchCode.Contains("foreach(Curvecurveinloop){if(!curve.IsBound){unbound++;}else{curves.Add(", StringComparison.Ordinal),
            "the slab edge executor's FloorSketch braces its foreach and its if/else on IsBound (P9-34)", sketchCode.Length > 400 ? sketchCode[..400] : sketchCode);
        var contracts = root is null ? "" : File.ReadAllLines(Path.Combine(root, "docs", "contracts", "module-contracts.md")).FirstOrDefault(line => line.StartsWith("Slab edges (`RevitCommandCatalogue.SlabEdges`", StringComparison.Ordinal)) ?? "";
        var playbook = root is null ? "" : File.ReadAllText(Path.Combine(root, "docs", "revit-playbook.md"));
        var slabEdges = playbook.IndexOf("- **Slab edges**", StringComparison.Ordinal);
        var paragraph = slabEdges < 0 ? "" : playbook[slabEdges..(playbook.IndexOf("\n- **", slabEdges + 1, StringComparison.Ordinal) is var next and > 0 ? next : playbook.Length)];
        Check(new[] { contracts, paragraph }.All(doc => doc.Contains("arc extremes", StringComparison.Ordinal) && doc.Contains("1 mm box tolerance", StringComparison.Ordinal) && doc.Contains("separate outline", StringComparison.Ordinal)),
            "the slab edge paragraphs of module-contracts.md and revit-playbook.md name arc extremes, the 1 mm box tolerance and separate outlines (P9-28)", "contracts " + contracts.Length + " chars, playbook " + paragraph.Length + " chars");
        Check(new[] { contracts, paragraph }.All(doc => doc.Contains("`index_note`", StringComparison.Ordinal) && doc.Contains("null when the edge has an index", StringComparison.Ordinal)),
            "the slab edge paragraphs of module-contracts.md and revit-playbook.md name index_note and when it is null (P9-37)", "contracts " + contracts.Length + " chars, playbook " + paragraph.Length + " chars");
        // P9-37: the fake add-in's slab edge reply carries index_note on every edge, null beside a found index.
        var fake = root is null ? "" : File.ReadAllText(Path.Combine(root, "tests", "integration", "fake-revit-command-executor.ps1"));
        var block = fake.IndexOf("# --- P9-19 slab edges:", StringComparison.Ordinal) is var at and >= 0 ? fake[at..(fake.IndexOf("[ordered]@{ slab_edge = ", at, StringComparison.Ordinal) is var stop and > 0 ? stop : fake.Length)] : "";
        var adds = System.Text.RegularExpressions.Regex.Matches(block, @"\$read\.Add\(\[ordered\]@\{[^\n]*").Select(match => match.Value).ToArray();
        Check(adds.Length >= 3 && adds.All(add => add.Contains("index_note = ", StringComparison.Ordinal)) && adds.Any(add => add.Contains("index = $found; index_note = $null", StringComparison.Ordinal)),
            "the fake executor's slab edge reply carries index_note on every edge, null beside a found index (P9-37)", adds.Length + " edges: " + string.Join(" | ", adds.Select(add => add.Length > 120 ? add[..120] : add)));
        // P9-39: the fake's notes are pinned. Its one-loop note is the add-in's own text for a line off a one-loop floor's
        // boundary; its non-floor note (the add-in refuses a non-floor, so it has no note of its own) is FakeNonFloorNote.
        var oneLoop = System.Text.RegularExpressions.Regex.Match(block, @"index = \$null; index_note = ""([^""$`]*)""");
        var oneLoopBay = Bay();
        var oneLoopCut = oneLoopBay with { TopEdges = oneLoopBay.TopEdges.Where(edge => edge.Key != 2).Append(T(2, 4000, 0, 1000, 0)).ToArray() };
        var addInNote = CommandRulesSlabEdge.Pick(oneLoopCut, L(4000, 0, 1000, 0), "args.edges[0]").NoIndex;
        Check(oneLoop.Success && addInNote is not null && oneLoop.Groups[1].Value == addInNote, "the fake executor's one-loop index_note is the add-in's own text for a line off a one-loop floor's boundary (P9-39)",
            "fake: " + (oneLoop.Success ? oneLoop.Groups[1].Value : "not found") + " / add-in: " + addInNote);
        var nonFloor = System.Text.RegularExpressions.Regex.Match(block, @"index_note = \$\(if \(\$null -eq \$index\) \{ '([^']*)' \} else \{ \$null \}\)");
        var wallRefusal = Thrown(() => CommandRulesSlabEdge.Pick(new SlabEdgeFloorFacts(WallUid, "Wall (Walls)", Array.Empty<SlabEdgeSketchCurve>(), Array.Empty<SlabEdgeTopEdge>(), 0), I(0, WallUid), "args.edges[0]"));
        Check(nonFloor.Success && nonFloor.Groups[1].Value == FakeNonFloorNote && (wallRefusal?.Detail ?? "").Contains("not a floor", StringComparison.Ordinal),
            "the fake executor's non-floor index_note is FakeNonFloorNote, in the words of the add-in's non-floor refusal (P9-39)", "fake: " + (nonFloor.Success ? nonFloor.Groups[1].Value : "not found"));
        // P9-39: the playbook names the reasons an index_note gives in plain sentences.
        Check(paragraph.Contains("the edge belongs to a hole or a separate outline rather than the outer boundary", StringComparison.Ordinal) && !paragraph.Contains("a hole or separate outline off the outer boundary", StringComparison.Ordinal),
            "the playbook's slab edge paragraph says an edge of a hole or separate outline is not on the outer boundary in a clean sentence (P9-39)", paragraph.Length + " chars");
        // P9-39: Method() takes the declaration, never a call of the same text before it.
        const string TwiceDeclared = "    static int Twice(int x)\n    {\n        return x * 2;\n    }\n";
        // P9-45: each unqualified call is labelled with the rule that rejects it, and Rejection names that rule.
        foreach (var (call, rule) in new[] { ("var y = Twice(int x);", NoBody), ("return Twice(int x);", NoBody), ("Func<int> f = () => Twice(int x);", NoBody), ("Use(Twice(int x));", NoBody),
            ("y = a.Twice(int x);", NoBody), ("OnceTwice(int x) { }", RunsInto) })
        {
            var planted = "    static void Caller()\n    {\n        " + call + "\n    }\n" + TwiceDeclared;
            var why = Rejection(planted, planted.IndexOf("Twice(int x)", StringComparison.Ordinal), "Twice(int x)".Length);
            Check(why == rule && Method(planted, "Twice(int x)") == "Twice(int x)\n    {\n        return x * 2;\n    }", "planted: Method() skips '" + call + "' before the declaration, rejected by " + rule + " (P9-39, P9-45)",
                "rejected by " + (why ?? "nothing") + "; Method: " + Method(planted, "Twice(int x)"));
        }
        const string OnlyCall = "    static void Caller() { var y = Twice(int x); }\n";
        Check(Method(OnlyCall, "Twice(int x)") == "" && Rejection(OnlyCall, OnlyCall.IndexOf("Twice(int x)", StringComparison.Ordinal), "Twice(int x)".Length) == NoBody,
            "planted: Method() finds nothing when only a call has the signature's text, rejected by " + NoBody + " (P9-39, P9-45)");
        foreach (var type in new[] { "List<int>", "int[]", "int?", "(int A, int B)", "public override string" })
            Check(Method("    " + type + " Twice(int x) => default;\n", "Twice(int x)") == "Twice(int x) => default;", "planted: Method() takes a declaration whose return type ends '" + type + "' (P9-39)");
        Check(!BoundBeforeEnds("    static void Caller() { Use(FloorSketch(Floor floor), curve.IsBound, curve.GetEndPoint(0)); }\n" + Sketch(Read) + Next),
            "planted: a call of FloorSketch(Floor floor) that reads IsBound before a FloorSketch that never checks it fails the check (P9-39)");
        // P9-39: a raw string literal (three or more quotes, may span lines) is emptied by CodeOnly, braces and all.
        const string Raw = "    static string Raw()\n    {\n        var s = \"\"\"\n            { a brace in a raw string \"\" still in it\n            \"\"\";\n        var t = $\"\"\"\"{ also {{x}} raw }\"\"\"\";\n        return s + t;\n    }\n    private static int Other() { return 1; }\n";
        var rawMember = Method(CodeOnly(Raw), "Raw()");
        Check(rawMember.StartsWith("Raw()", StringComparison.Ordinal) && rawMember.EndsWith("return s + t;\n    }", StringComparison.Ordinal) && !rawMember.Contains("brace", StringComparison.Ordinal) && !rawMember.Contains("also", StringComparison.Ordinal) && !rawMember.Contains("Other", StringComparison.Ordinal),
            "planted: CodeOnly empties raw string literals holding braces, so Method() ends the member at its own closing brace (P9-39)", rawMember);
        Check(!BoundBeforeEnds(Sketch("        var note = \"\"\"\n            curve.IsBound\n            \"\"\";\n" + Read) + Next), "planted: a raw string naming curve.IsBound fails the check (P9-39)");
        Check(CodeOnly("var v = @\"\"\"\"; var w = Brace(\"{\");") == "var v = @\"\"; var w = Brace(\"\");", "planted: a verbatim string of one escaped quote is no raw string (P9-39)", CodeOnly("var v = @\"\"\"\"; var w = Brace(\"{\");"));
        // P9-41: an explicit interface implementation is a declaration; a where clause may follow a newline or a tab.
        // P9-43: so is an explicit implementation of a generic interface, its type arguments (nested ones counted) walked.
        foreach (var qualified in new[] { "int IFoo.Twice(int x)", "int Outer.IFoo.Twice(int x)", "public int IFoo . Twice(int x)", "int IFoo<T>.Twice(int x)", "int IFoo<T> . Twice(int x)", "int Outer.IFoo<List<T>, int[]>.Twice(int x)", "List<T> Outer<A>.IFoo<T>.Twice(int x)",
            "int[] IFoo.Twice(int x)", "int? IFoo.Twice(int x)", "(int A, int B) IFoo.Twice(int x)", "List<List<int>> IFoo.Twice(int x)",
            // P9-47: a function pointer return type, tuples inside type arguments, and nullable names after a modifier
            // or a dotted type name stay declarations.
            "delegate*<int, int> IFoo.Twice(int x)", "delegate* managed<int, int> IFoo.Twice(int x)", "List<(int A, int B)> IFoo.Twice(int x)", "int IFoo<(int, (int, int))>.Twice(int x)",
            "public static int? IFoo.Twice(int x)", "System.Int32? IFoo.Twice(int x)", "int ? IFoo.Twice(int x)",
            // P9-47 review: a nullable type after the new or ref modifier, or whose qualifier has type arguments.
            "new int? IFoo.Twice(int x)", "public ref int? IFoo.Twice(int x)", "Outer<int>.Inner? IFoo.Twice(int x)" })
        {
            var planted = "    static void Caller() { var y = Twice(int x); }\n    " + qualified + " {\n        return x * 2;\n    }\n";
            var twiceAt = planted.IndexOf(qualified, StringComparison.Ordinal) + qualified.IndexOf("Twice(int x)", StringComparison.Ordinal);
            Check(Rejection(planted, twiceAt, "Twice(int x)".Length) is null && Method(planted, "Twice(int x)") == "Twice(int x) {\n        return x * 2;\n    }",
                "planted: Method() takes the explicit interface implementation '" + qualified + "' (P9-41, P9-43, P9-45)", "rejected by " + (Rejection(planted, twiceAt, "Twice(int x)".Length) ?? "nothing") + "; Method: " + Method(planted, "Twice(int x)"));
        }
        // P9-43: each qualified call is labelled with the rule that rejects it, and Rejection names that rule.
        foreach (var (call, rule) in new[] { ("x switch { a.Twice(int x) => 1 }", NoType), ("Use(a).Twice(int x) => 1", DottedWalk), ("y = IFoo.Twice(int x) => 1", NoType), ("a[0].Twice(int x) => 1", DottedWalk),
            ("x?.Twice(int x) => 1", DottedWalk), ("Use<T>(a).Twice(int x) => 1", DottedWalk), ("y = IFoo<T>.Twice(int x) => 1", NoType), ("b >.Twice(int x) => 1", DottedWalk),
            // P9-45: a shift or a comparison before a qualified call: the walk passes the name y or x, and the > before it
            // closes no type arguments, so the type rule rejects it.
            ("x >> y.Twice(int x) => 1", NoType), ("Foo(a) > x.Twice(int x) => 1", NoType), ("Foo<T>(a) > x.Twice(int x) => 1", NoType) })
        {
            var planted = "    static void Caller() { var y = " + call + "; }\n" + TwiceDeclared;
            var why = Rejection(planted, planted.IndexOf("Twice(int x)", StringComparison.Ordinal), "Twice(int x)".Length);
            Check(why == rule && Method(planted, "Twice(int x)") == "Twice(int x)\n    {\n        return x * 2;\n    }",
                "planted: Method() skips the qualified call '" + call + "', rejected by " + rule + " (P9-41, P9-43, P9-45)", "rejected by " + (why ?? "nothing") + "; Method: " + Method(planted, "Twice(int x)"));
        }
        // P9-47: a comparison after an earlier <, or a conditional ?, before a qualified call. The > closes no type
        // arguments: between it and the < stands a ) whose ( is not there, or a ( after a name (a call, never a tuple),
        // and the name before the ? stands where no type can (after =). So the type rule rejects each. Red run
        // 51374979030: all three were taken as declarations, delegate*<int, int> was refused, and HandWrap took a
        // + list item for paragraph text.
        foreach (var statement in new[] { "if (a < b) return c > x.Twice(int x) => 1;", "Use(a < b, Foo(c) > x.Twice(int x) => 1);", "var y = c ? a.Twice(int x) => 1 : 0;" })
        {
            var planted = "    static void Caller() { " + statement + " }\n" + TwiceDeclared;
            var why = Rejection(planted, planted.IndexOf("Twice(int x)", StringComparison.Ordinal), "Twice(int x)".Length);
            Check(why == NoType && Method(planted, "Twice(int x)") == "Twice(int x)\n    {\n        return x * 2;\n    }",
                "planted: Method() skips the qualified call in '" + statement + "', rejected by " + NoType + " (P9-47)", "rejected by " + (why ?? "nothing") + "; Method: " + Method(planted, "Twice(int x)"));
        }
        // P9-47 review: a nullable return type after a modifier (new and ref too, though they are statement words) or
        // with a qualifier's type arguments stays a declaration, whatever ends the member before it. Red run
        // 51419228303: main accepted each; the first P9-47 fix refused those after new or ref and with Outer<...>.
        foreach (var type in new[] { "public new string?", "public new int?", "new int?", "public ref int?", "public ref readonly int?", "public static unsafe int?", "protected internal override int?",
            "Outer<int>.Inner?", "public Outer<List<int>, int>.Inner?" })
        foreach (var lead in new[] { "    static void Caller() { var y = Twice(int x); }\n    ", "    int a;\n    ", "" })
        {
            var planted = lead + type + " Twice(int x) {\n        return x * 2;\n    }\n";
            var twiceAt = planted.LastIndexOf("Twice(int x)", StringComparison.Ordinal);
            var why = Rejection(planted, twiceAt, "Twice(int x)".Length);
            // P9-49: and Method() finds that declaration, past a call of the same text in the lead.
            Check(why is null && Method(planted, "Twice(int x)") == "Twice(int x) {\n        return x * 2;\n    }",
                "planted: Rejection takes the nullable return type '" + type + "' after '" + lead.Trim() + "' as a declaration, and Method() finds it (P9-47 review, P9-49)", "rejected by " + (why ?? "nothing") + "; Method: " + Method(planted, "Twice(int x)"));
        }
        // P9-49: a ref before a conditional's name (the ? closes no nullable type: ref follows = or return, where no
        // modifier stands), a generic-looking comparison whose name stands after ( (Use(a < b, c > x is no type, nor
        // with (c) or (c, d) or && between), a cast's ) (no comma: no tuple) and an index's ] (not [] or [,], nor an
        // attribute) before a qualified call: the type rule rejects each. Red run 51478196329: main took each as a
        // declaration and refused delegate* unmanaged[Cdecl]<int, int>.
        foreach (var statement in new[] { "x = ref c ? a.Twice(int x) => 1;", "return ref c ? a.Twice(int x) => 1;", "Use(a < b, (c) > x.Twice(int x) => 1);", "Use(a < b, (c, d) > x.Twice(int x) => 1);",
            "Use(a < b, c > x.Twice(int x) => 1);", "if (a < b && c > x.Twice(int x) => 1) { }", "var y = (T) x.Twice(int x) => 1;", "var y = (T)x.Twice(int x) => 1;", "var y = a[0] x.Twice(int x) => 1;" })
        {
            var planted = "    static void Caller() { " + statement + " }\n" + TwiceDeclared;
            var why = Rejection(planted, planted.IndexOf("Twice(int x)", StringComparison.Ordinal), "Twice(int x)".Length);
            Check(why == NoType && Method(planted, "Twice(int x)") == "Twice(int x)\n    {\n        return x * 2;\n    }",
                "planted: Method() skips the qualified call in '" + statement + "', rejected by " + NoType + " (P9-49)", "rejected by " + (why ?? "nothing") + "; Method: " + Method(planted, "Twice(int x)"));
        }
        // P9-49: an unmanaged function pointer (its calling convention in brackets or not), rank specifiers, tuples
        // after ref, a generic-qualified generic return type, new and ref before a generic one, and an attribute before
        // a constructor-like name stay declarations.
        foreach (var declared in new[] { "delegate* unmanaged[Cdecl]<int, int> IFoo.Twice(int x)", "delegate* unmanaged<int, int> IFoo.Twice(int x)", "delegate* unmanaged[Cdecl, SuppressGCTransition]<int, int> IFoo.Twice(int x)",
            "public static delegate* unmanaged[Stdcall]<int> Twice(int x)", "int[,] IFoo.Twice(int x)", "(int, int)[] IFoo.Twice(int x)", "public ref (int A, int B) IFoo.Twice(int x)", "Outer<int>.Inner<T> IFoo.Twice(int x)",
            "public new List<int> IFoo.Twice(int x)", "public new ref List<int> Twice(int x)", "[Pure] List<int> IFoo<T>.Twice(int x)", "[Obsolete] Twice(int x)", "[Pure] (int A, int B) Twice(int x)" })
        {
            var planted = "    static void Caller() { var y = Twice(int x); }\n    " + declared + " {\n        return x * 2;\n    }\n";
            var twiceAt = planted.LastIndexOf("Twice(int x)", StringComparison.Ordinal);
            var why = Rejection(planted, twiceAt, "Twice(int x)".Length);
            Check(why is null && Method(planted, "Twice(int x)") == "Twice(int x) {\n        return x * 2;\n    }",
                "planted: Method() takes the declaration '" + declared + "' (P9-49)", "rejected by " + (why ?? "nothing") + "; Method: " + Method(planted, "Twice(int x)"));
        }
        // P9-49 review: a local function in a switch section or after a label, and a member after a preprocessor line
        // (CodeOnly keeps directives, whatever they end with), stays a declaration with a generic, tuple, function
        // pointer or nullable return type, or an attribute. Red run 51500966297: the first P9-49 fix refused them.
        foreach (var lead in new[] { "switch (k)\n        {\n            case 1:\n                ", "switch (k)\n        {\n            case 1: case 2:\n                ", "switch (k)\n        {\n            default:\n                ",
            "switch (k)\n        {\n            case Kind.A when k > 0:\n                ", "switch (k)\n        {\n            case 1: { }\n            case \"a\":\n                ", "done:\n        ",
            "}\n    #region Helpers (slab edge)\n    ", "}\n#if (DEBUG)\n    ", "}\n#line default\n    ", "}\n    #region R\n    ", "}\n#endif\n    ", "switch (k)\n        {\n            case 1:\n#if (DEBUG)\n                " })
        foreach (var declared in new[] { "List<int> Twice(int x)", "(int A, int B) Twice(int x)", "Dictionary<string, int> Twice(int x)", "delegate*<int, int> Twice(int x)", "int? Twice(int x)", "[Obsolete] Twice(int x)", "[Pure] List<int> Twice(int x)" })
        {
            var planted = "    static void Caller(int k)\n    {\n        var y = Twice(int x);\n        " + lead + declared + " {\n        return x * 2;\n    }\n";
            var twiceAt = planted.LastIndexOf("Twice(int x)", StringComparison.Ordinal);
            var why = Rejection(planted, twiceAt, "Twice(int x)".Length);
            Check(why is null && Method(planted, "Twice(int x)") == "Twice(int x) {\n        return x * 2;\n    }",
                "planted: Method() takes the declaration '" + declared + "' after '" + lead.Trim().Replace("\n", " ") + "' (P9-49 review)", "rejected by " + (why ?? "nothing") + "; Method: " + Method(planted, "Twice(int x)"));
        }
        // P9-49 review: the : of a conditional or a named argument is no label: the type rule still rejects each.
        foreach (var statement in new[] { "var y = c ? a : List<int> x.Twice(int x) => 1;", "Use(a: List<int> x.Twice(int x) => 1);", "var y = c ? a : (b, d) x.Twice(int x) => 1;", "var y = c ? a : [A] x.Twice(int x) => 1;" })
        {
            var planted = "    static void Caller() { " + statement + " }\n" + TwiceDeclared;
            var why = Rejection(planted, planted.IndexOf("Twice(int x)", StringComparison.Ordinal), "Twice(int x)".Length);
            Check(why == NoType && Method(planted, "Twice(int x)") == "Twice(int x)\n    {\n        return x * 2;\n    }",
                "planted: Method() skips the qualified call in '" + statement + "', rejected by " + NoType + " (P9-49 review)", "rejected by " + (why ?? "nothing") + "; Method: " + Method(planted, "Twice(int x)"));
        }
        // P9-49 review 2: after case 1: the label is only case 1, so a conditional's or a named argument's : later in
        // that section is still no label: the type rule rejects each. Red run 51515015996: the round 1 fix took each.
        foreach (var statement in new[] { "y = c ? a : List<int> x.Twice(int x) => 1;", "Use(a: List<int> x.Twice(int x) => 1);", "return c ? a : (b, d) x.Twice(int x) => 1;", "y = c ? a : int? x.Twice(int x) => 1;" })
        {
            var planted = "    static void Caller(int k) { switch (k) { case 1: " + statement + " } }\n" + TwiceDeclared;
            var why = Rejection(planted, planted.IndexOf("Twice(int x)", StringComparison.Ordinal), "Twice(int x)".Length);
            Check(why == NoType && Method(planted, "Twice(int x)") == "Twice(int x)\n    {\n        return x * 2;\n    }",
                "planted: Method() skips the qualified call in 'case 1: " + statement + "', rejected by " + NoType + " (P9-49 review 2)", "rejected by " + (why ?? "nothing") + "; Method: " + Method(planted, "Twice(int x)"));
        }
        // P9-51: a property pattern's { A: is no label, a tuple-looking ( after a name other than a modifier is a call's
        // or a statement's argument list, and the [] of new int[] closes a type standing where none can: the type rule
        // rejects each.
        foreach (var statement in new[] { "y = x is { A: List<int> z.Twice(int x) => 1 };", "y = x is { A: (b, d) z.Twice(int x) => 1 };", "C() : base(a, b) x.Twice(int x) => 1;",
            "Use(a, b) x.Twice(int x) => 1;", "if (a, b) x.Twice(int x) => 1;", "switch (a, b) x.Twice(int x) => 1;", "var y = new int[] x.Twice(int x) => 1;" })
        {
            var planted = "    static void Caller() { " + statement + " }\n" + TwiceDeclared;
            var why = Rejection(planted, planted.IndexOf("Twice(int x)", StringComparison.Ordinal), "Twice(int x)".Length);
            Check(why == NoType && Method(planted, "Twice(int x)") == "Twice(int x)\n    {\n        return x * 2;\n    }",
                "planted: Method() skips the qualified call in '" + statement + "', rejected by " + NoType + " (P9-51)", "rejected by " + (why ?? "nothing") + "; Method: " + Method(planted, "Twice(int x)"));
        }
        // P9-51: a pointer return type, and a declaration after a case label whose pattern is a property pattern, stay
        // declarations.
        foreach (var (lead, declared) in new[] { ("}\n    ", "unsafe int* Twice(int x)"), ("}\n    ", "public static unsafe int** Twice(int x)"), ("}\n    ", "unsafe void* IFoo.Twice(int x)"), ("}\n    ", "unsafe int*[] Twice(int x)"),
            ("switch (k)\n        {\n            case { A: 1 } x when x.B:\n                ", "List<int> Twice(int x)"), ("switch (k)\n        {\n            case { A: 1 } x when x.B:\n                ", "int[] Twice(int x)") })
        {
            var planted = "    static void Caller(int k)\n    {\n        var y = Twice(int x);\n        " + lead + declared + " {\n        return x * 2;\n    }\n";
            var twiceAt = planted.LastIndexOf("Twice(int x)", StringComparison.Ordinal);
            var why = Rejection(planted, twiceAt, "Twice(int x)".Length);
            Check(why is null && Method(planted, "Twice(int x)") == "Twice(int x) {\n        return x * 2;\n    }",
                "planted: Method() takes the declaration '" + declared + "' after '" + lead.Trim().Replace("\n", " ") + "' (P9-51)", "rejected by " + (why ?? "nothing") + "; Method: " + Method(planted, "Twice(int x)"));
        }
        // P9-51: known limits, pinned as they stand (documented-accepted): the label scan stops at a conditional's lone
        // :, so case c ? a : b: reads as the label b, and any lone name is a label, a statement word too (return:).
        foreach (var statement in new[] { "switch (k) { case c ? a : b: List<int> x.Twice(int x) => 1; }", "return: List<int> x.Twice(int x) => 1;" })
        {
            var planted = "    static void Caller(int k) { " + statement + " }\n" + TwiceDeclared;
            var why = Rejection(planted, planted.IndexOf("Twice(int x)", StringComparison.Ordinal), "Twice(int x)".Length);
            Check(why is null && Method(planted, "Twice(int x)") == "Twice(int x) => 1;",
                "planted: the known limit '" + statement + "' is taken as a declaration, as documented (P9-51)", "rejected by " + (why ?? "nothing") + "; Method: " + Method(planted, "Twice(int x)"));
        }
        // P9-53: and a typed pattern after a comma is not recognised (a base list's IA, IB { looks the same), so
        // Method() takes the call, its expression body running past the pattern's }.
        const string CommaTyped = "y = x is (1, Point { A: List<int> z.Twice(int x) => 1 });";
        var commaPlanted = "    static void Caller(int k) { " + CommaTyped + " }\n" + TwiceDeclared;
        var commaWhy = Rejection(commaPlanted, commaPlanted.IndexOf("Twice(int x)", StringComparison.Ordinal), "Twice(int x)".Length);
        Check(commaWhy is null && Method(commaPlanted, "Twice(int x)").StartsWith("Twice(int x) => 1 })", StringComparison.Ordinal),
            "planted: the known limit '" + CommaTyped + "' is taken as a declaration, as documented (P9-53)", "rejected by " + (commaWhy ?? "nothing") + "; Method: " + Method(commaPlanted, "Twice(int x)"));
        // P9-53: a typed property pattern (a type name after is, and, or, not, case or () and a pattern nested at a
        // pattern's own : are no labels either: the type rule rejects each. Red: main took each as a declaration.
        foreach (var statement in new[] { "y = x is Point { A: List<int> z.Twice(int x) => 1 };", "y = x is { A: { B: List<int> z.Twice(int x) => 1 } };", "y = x is { A: Point { B: List<int> z.Twice(int x) => 1 } };",
            "y = x is not Outer.Point<int> { A: List<int> z.Twice(int x) => 1 };", "y = x is (Point { A: List<int> z.Twice(int x) => 1 }, 1);", "y = x is { A: 1, B: { C: int? z.Twice(int x) => 1 } };" })
        {
            var planted = "    static void Caller() { " + statement + " }\n" + TwiceDeclared;
            var why = Rejection(planted, planted.IndexOf("Twice(int x)", StringComparison.Ordinal), "Twice(int x)".Length);
            Check(why == NoType && Method(planted, "Twice(int x)") == "Twice(int x)\n    {\n        return x * 2;\n    }",
                "planted: Method() skips the qualified call in '" + statement + "', rejected by " + NoType + " (P9-53)", "rejected by " + (why ?? "nothing") + "; Method: " + Method(planted, "Twice(int x)"));
        }
        // P9-53: a block's } is decided by a bounded look that stops at the block's last ; (a pattern holds none), so the
        // label after a 200-line block reads as after a one-line one, even when the block's { follows is (planted, not
        // C#: main walked back to that { and took the block for a pattern); a declaration after a typed or nested
        // pattern's case label stays a declaration.
        string Block(string opener, int count) => opener + "\n        {\n" + string.Concat(Enumerable.Repeat("            k--;\n", count)) + "        }\n        done:\n                ";
        foreach (var lead in new[] { Block("if (k > 0)", 1), Block("if (k > 0)", 200), Block("y = x is", 200), "switch (k)\n        {\n            case Point { A: 1 } p when p.B:\n                ",
            "switch (k)\n        {\n            case Outer.Point<int> { A: 1 }:\n                ", "switch (k)\n        {\n            case (Point { A: 1 }, 1):\n                ", "switch (k)\n        {\n            case { A: { B: 1 } } p:\n                " })
        foreach (var declared in new[] { "List<int> Twice(int x)", "int[] Twice(int x)", "(int A, int B) Twice(int x)" })
        {
            var planted = "    static void Caller(int k)\n    {\n        var y = Twice(int x);\n        " + lead + declared + " {\n        return x * 2;\n    }\n";
            var twiceAt = planted.LastIndexOf("Twice(int x)", StringComparison.Ordinal);
            var why = Rejection(planted, twiceAt, "Twice(int x)".Length);
            var shown = lead.Length > 200 ? lead[..40].Replace("\n", " ") + "... (" + lead.Split('\n').Length + " lines)" : lead.Trim().Replace("\n", " ");
            Check(why is null && Method(planted, "Twice(int x)") == "Twice(int x) {\n        return x * 2;\n    }",
                "planted: Method() takes the declaration '" + declared + "' after '" + shown + "' (P9-53)", "rejected by " + (why ?? "nothing") + "; Method: " + Method(planted, "Twice(int x)"));
        }
        // P9-53 review: a keyword before a { is no pattern's type name, so a label straight after an anonymous method's {
        // (Run(delegate {), also inside a first local function with a where clause, stays a label. Red: the round 1
        // fix read delegate as the type name after ( and refused each.
        foreach (var lead in new[] { "Run(delegate\n        {\n            done:\n            ", "Run(checked(delegate\n        {\n            done:\n            ",
            "Run(delegate\n        {\n            void L<T>() where T : Foo\n            {\n                done:\n                " })
        foreach (var (declared, body) in new[] { ("List<int> Twice(int x)", " {\n        return x * 2;\n    }\n"), ("int[] Twice(int x)", " => x * 2;\n"), ("(int A, int B) Twice<T>(int x)", " where T : struct {\n    }\n") })
        {
            var planted = "    static void Caller(int k)\n    {\n        var y = Twice(int x);\n        " + lead + declared + body;
            var signature = declared[declared.IndexOf("Twice", StringComparison.Ordinal)..];
            var why = Rejection(planted, planted.LastIndexOf(signature, StringComparison.Ordinal), signature.Length);
            Check(why is null, "planted: Rejection takes the declaration '" + declared + "' after '" + lead.Trim().Replace("\n", " ") + "' (P9-53 review)", "rejected by " + (why ?? "nothing"));
        }
        // P9-55: a positional pattern's (...) before a property pattern's { (case Point(1, 2) { A: 1 }:, case (1, 2)
        // { A: 1 }:) and a switch expression's arms in a when clause are stepped over like a pattern, so a declaration
        // after either label stays a declaration; a statement's (...) before a block's { (if, catch ... when,
        // delegate (int a)) still opens a block. Red: main read each new label's } as a block's and refused the
        // declaration.
        foreach (var lead in new[] { "switch (k)\n        {\n            case Point(1, 2) { A: 1 }:\n                ", "switch (k)\n        {\n            case (1, 2) { A: 1 }:\n                ",
            "switch (k)\n        {\n            case Point(1, 2) { A: 1 } p when p.B:\n                ", "switch (k)\n        {\n            case int n when n switch { 1 => true, _ => false }:\n                ",
            "Run(delegate (int a)\n        {\n            done:\n            ", "if (x is (1, 2))\n        {\n            done:\n            ", "try { } catch (E e) when (e is X)\n        {\n            done:\n            " })
        foreach (var declared in new[] { "List<int> Twice(int x)", "int[] Twice(int x)", "(int A, int B) Twice(int x)" })
        {
            var planted = "    static void Caller(int k)\n    {\n        var y = Twice(int x);\n        " + lead + declared + " {\n        return x * 2;\n    }\n";
            var why = Rejection(planted, planted.LastIndexOf("Twice(int x)", StringComparison.Ordinal), "Twice(int x)".Length);
            Check(why is null && Method(planted, "Twice(int x)") == "Twice(int x) {\n        return x * 2;\n    }",
                "planted: Method() takes the declaration '" + declared + "' after '" + lead.Trim().Replace("\n", " ") + "' (P9-55)", "rejected by " + (why ?? "nothing") + "; Method: " + Method(planted, "Twice(int x)"));
        }
        // P9-55: so a positional pattern's property pattern is no label either: the type rule rejects the call in it.
        foreach (var statement in new[] { "y = x is Point(1, 2) { A: List<int> z.Twice(int x) => 1 };", "y = x is (1, 2) { A: List<int> z.Twice(int x) => 1 };" })
        {
            var planted = "    static void Caller() { " + statement + " }\n" + TwiceDeclared;
            var why = Rejection(planted, planted.IndexOf("Twice(int x)", StringComparison.Ordinal), "Twice(int x)".Length);
            Check(why == NoType && Method(planted, "Twice(int x)") == "Twice(int x)\n    {\n        return x * 2;\n    }",
                "planted: Method() skips the qualified call in '" + statement + "', rejected by " + NoType + " (P9-55)", "rejected by " + (why ?? "nothing") + "; Method: " + Method(planted, "Twice(int x)"));
        }
        // P9-61: an accessor word (get, set, init, add, remove) after a ( or a pattern's : is a typed pattern's type
        // name (x is (get {, { A: get {): no block's keyword follows there, as delegate does (Run(delegate {). The type
        // rule rejects the call in each. Red: main read each { as a block's and took the call (the P9-55 known limit).
        const string Sig = "Twice(int x)";
        const string Taken = "Twice(int x) {\n        return x * 2;\n    }";
        const string Skipped = "Twice(int x)\n    {\n        return x * 2;\n    }";
        string Got(string? why, string planted) =>
            "rejected by " + (why ?? "nothing") + "; Method: " + Method(planted, Sig);
        var shapes = new[] { "List<int> Twice(int x)", "int[] Twice(int x)", "(int A, int B) Twice(int x)" };
        foreach (var statement in AccessorCalls)
        {
            var planted = "    static void Caller(int k) { " + statement + " }\n" + TwiceDeclared;
            var why = Rejection(planted, planted.IndexOf(Sig, StringComparison.Ordinal), Sig.Length);
            Check(why == NoType && Method(planted, Sig) == Skipped,
                "planted: Method() skips the qualified call in '" + statement + "', rejected by " + NoType + " (P9-61)",
                Got(why, planted));
        }
        // P9-63: so is any other BlockWords word there (async, await, when, scoped, yield, partial: x is (async {,
        // { A: await {): only delegate, checked, unchecked and new open a block or an initializer after a ( or a
        // pattern's :. The type rule rejects the call in each. Red: main read each { as a block's and took the call
        // (the P9-61 review known limit).
        foreach (var statement in ContextualCalls)
        {
            var planted = "    static void Caller(int k) { " + statement + " }\n" + TwiceDeclared;
            var why = Rejection(planted, planted.IndexOf(Sig, StringComparison.Ordinal), Sig.Length);
            Check(why == NoType && Method(planted, Sig) == Skipped,
                "planted: Method() skips the qualified call in '" + statement + "', rejected by " + NoType + " (P9-63)",
                Got(why, planted));
        }
        // P9-63: so a declaration after a case label holding such a pattern stays a declaration (red: main refused
        // each whose pattern stands in a (), and one after a label in a delegate, checked, unchecked or new block
        // after a ( or a conditional's : still follows a label (regression guards: main accepted them).
        foreach (var lead in ContextualCases.Concat(OpenerLeads))
        foreach (var declared in shapes)
        {
            var opened = lead.Replace(" { case ", "\n        {\n            case ", StringComparison.Ordinal);
            var label = lead.Contains("case ", StringComparison.Ordinal) ? "" : "done:\n            ";
            var planted = "    static void Caller(int k)\n    {\n        var y = Twice(int x);\n        " + opened
                + "\n                " + label + declared + " {\n        return x * 2;\n    }\n";
            var why = Rejection(planted, planted.LastIndexOf(Sig, StringComparison.Ordinal), Sig.Length);
            Check(why is null && Method(planted, Sig) == Taken,
                "planted: Method() takes the declaration '" + declared + "' after '" + lead.Replace("\n", " ")
                    + "' (P9-63)",
                Got(why, planted));
        }
        // P9-63: NameStandsAsType steps over an escaped name's @, so an escaped return type name before a ?, type
        // arguments, a rank specifier or a pointer's * (@Foo? Twice(, @Outer.Inner? Twice(, @Foo<int> Twice(, @Foo[]
        // Twice() is a type, as a member or after a label; red: main refused each but the bare @Foo. A conditional
        // whose condition is escaped (var y = @c ? a.Twice() is still a call.
        foreach (var type in EscapedTypes)
        foreach (var lead in new[] { "    static void Caller() { var y = Twice(int x); }\n    ",
            "    static void Caller(int k)\n    {\n        var y = Twice(int x);\n"
                + "        switch (k) { case 1:\n            " })
        {
            var planted = lead + type + " Twice(int x) {\n        return x * 2;\n    }\n";
            var why = Rejection(planted, planted.LastIndexOf(Sig, StringComparison.Ordinal), Sig.Length);
            Check(why is null && Method(planted, Sig) == Taken,
                "planted: Method() takes the declaration '" + type + " Twice(int x)' after '"
                    + lead.Trim().Replace("\n", " ") + "' (P9-63)",
                Got(why, planted));
        }
        foreach (var statement in EscapedCalls)
        {
            var planted = "    static void Caller(int k) { " + statement + " }\n" + TwiceDeclared;
            var why = Rejection(planted, planted.IndexOf(Sig, StringComparison.Ordinal), Sig.Length);
            Check(why == NoType && Method(planted, Sig) == Skipped,
                "planted: Method() skips the escaped call '" + statement + "', rejected by " + NoType + " (P9-63)",
                Got(why, planted));
        }
        // P9-65: TypeEnds' word branch reads an escaped NotTypes word as a type name (@var Twice(, @new Twice(), as a
        // member or after a label, and TypeStandsAfter reads an escaped word before a type as a name, never a
        // modifier or a statement word (@new int? Twice( reads as Foo int? Twice( does). Red: main refused each but
        // the three @public ones (regression guards: public is no statement word).
        var memberLeads = new[] { "    static void Caller() { var y = Twice(int x); }\n    ",
            "    static void Caller(int k)\n    {\n        var y = Twice(int x);\n"
                + "        switch (k) { case 1:\n            " };
        var escapedReturns = EscapedWordTypes
            .Concat(EscapedLeadWords.SelectMany(word => new[] { word + " int?", word + " List<int>",
                word + " int[]" }));
        foreach (var type in escapedReturns)
        foreach (var lead in memberLeads)
        {
            var planted = lead + type + " Twice(int x) {\n        return x * 2;\n    }\n";
            var why = Rejection(planted, planted.LastIndexOf(Sig, StringComparison.Ordinal), Sig.Length);
            Check(why is null && Method(planted, Sig) == Taken,
                "planted: Method() takes the declaration '" + type + " Twice(int x)' after '"
                    + lead.Trim().Replace("\n", " ") + "' (P9-65)",
                Got(why, planted));
        }
        // P9-65: a bare NotTypes word is still no return type (var Twice(, new Twice(): the type rule refuses it.
        foreach (var type in new[] { "var", "new", "return" })
        foreach (var lead in memberLeads)
        {
            var planted = lead + type + " Twice(int x) {\n        return x * 2;\n    }\n";
            var why = Rejection(planted, planted.LastIndexOf(Sig, StringComparison.Ordinal), Sig.Length);
            Check(why == NoType, "planted: '" + type + " Twice(int x)' after '" + lead.Trim().Replace("\n", " ")
                + "' is refused by " + NoType + " (P9-65)", Got(why, planted));
        }
        // P9-65: an escaped modifier before a tuple-looking (...) is a call's name (@public(a, b) x.Twice(), as
        // Use(a, b) x.Twice( is. Red: main took each but @new(a, b) and @ref (a, b) (refused, its walk stopped at @).
        foreach (var statement in EscapedModifierCalls)
        {
            var planted = "    static void Caller(int k) { " + statement + " }\n" + TwiceDeclared;
            var why = Rejection(planted, planted.IndexOf(Sig, StringComparison.Ordinal), Sig.Length);
            Check(why == NoType && Method(planted, Sig) == Skipped,
                "planted: Method() skips the call '" + statement + "', rejected by " + NoType + " (P9-65)",
                Got(why, planted));
        }
        // P9-65: a statement block after a case label (case 1: try {, default: try {, case 1: lock (o) {) is a
        // block: a label in it and a declaration after that label stay so. Regression guards: main accepted them.
        foreach (var lead in CaseBlocks)
        foreach (var declared in shapes)
        {
            var opened = lead.Replace(" { case ", "\n        {\n            case ", StringComparison.Ordinal)
                .Replace(" { default:", "\n        {\n            default:", StringComparison.Ordinal);
            var planted = "    static void Caller(int k)\n    {\n        var y = Twice(int x);\n        " + opened
                + "\n                done:\n                " + declared + " {\n        return x * 2;\n    }\n";
            var why = Rejection(planted, planted.LastIndexOf(Sig, StringComparison.Ordinal), Sig.Length);
            Check(why is null && Method(planted, Sig) == Taken,
                "planted: Method() takes the declaration '" + declared + "' after a label in '" + lead + "' (P9-65)",
                Got(why, planted));
        }
        // P9-67 pinned a declaration pattern before a conditional's ? as taken: f? read as a nullable type after the
        // name @var (TypeStandsAfter stopped at the escaped word) and f.Twice as the call's dotted name. P9-69: a name
        // after is, and, or, not or case is a pattern's type, so the name after it is its designation, never a type;
        // the four P9-67 plants flip to refused. The Foo control (x is Foo f ?) is no escaped word: there the walk
        // stops at a type-like name (Foo, int, Outer.Foo) too, and asks what stands before it; so with Foo[] (its ]
        // was an attribute's Boundary). Foo<int> (no name before f) was refused by main too: a regression guard.
        foreach (var statement in PatternCalls)
        {
            var planted = "    static void Caller(int k) { " + statement + " }\n" + TwiceDeclared;
            var why = Rejection(planted, planted.IndexOf(Sig, StringComparison.Ordinal), Sig.Length);
            Check(why == NoType && Method(planted, Sig) == Skipped,
                "planted: Method() skips the call after a declaration pattern in '" + statement + "', rejected by "
                    + NoType + " (P9-67, P9-69)",
                Got(why, planted));
        }
        // P9-69: a declaration after a declaration pattern (y = x is Foo f;, case int f:, if (x is not Foo f) {)
        // stays a declaration: a Boundary stands before its type. Regression guards: main accepted them.
        foreach (var lead in PatternLeads)
        foreach (var declared in shapes.Append("int? Twice(int x)").Append("Foo Twice(int x)"))
        {
            var opened = lead.Replace(" { case ", "\n        {\n            case ", StringComparison.Ordinal);
            var planted = "    static void Caller(int k)\n    {\n        var y = Twice(int x);\n        " + opened
                + "\n                " + declared + " {\n        return x * 2;\n    }\n";
            var why = Rejection(planted, planted.LastIndexOf(Sig, StringComparison.Ordinal), Sig.Length);
            Check(why is null && Method(planted, Sig) == Taken,
                "planted: Method() takes the declaration '" + declared + "' after '" + lead + "' (P9-69)",
                Got(why, planted));
        }
        // P9-71: so with a nullable array type (x is int?[] f ?, the ? before the rank stepped over), a property
        // pattern (x is Foo { } f ?, x is { } f ?: its } closes a pattern's {, PatternOpen) and a list pattern (x is
        // [] f ?, x is [1, 2] f ?: its [ follows is, and, or, not or case): f is the designation, never a type.
        foreach (var statement in ShapedCalls)
        {
            var planted = "    static void Caller(int k) { " + statement + " }\n" + TwiceDeclared;
            var why = Rejection(planted, planted.IndexOf(Sig, StringComparison.Ordinal), Sig.Length);
            Check(why == NoType && Method(planted, Sig) == Skipped,
                "planted: Method() skips the call after a shaped declaration pattern in '" + statement
                    + "', rejected by " + NoType + " (P9-71)",
                Got(why, planted));
        }
        // P9-71: a declaration after such a pattern (y = x is { } f;, if (x is [1, 2] f) {) stays a declaration, as
        // does one after a block's } (if (a) { }, try { } finally { }). Regression guards: main accepted them.
        foreach (var lead in ShapedLeads)
        foreach (var declared in shapes.Append("int? Twice(int x)").Append("Foo? Twice(int x)"))
        {
            var opened = lead.Replace(" { case ", "\n        {\n            case ", StringComparison.Ordinal);
            var planted = "    static void Caller(int k)\n    {\n        var y = Twice(int x);\n        " + opened
                + "\n                " + declared + " {\n        return x * 2;\n    }\n";
            var why = Rejection(planted, planted.LastIndexOf(Sig, StringComparison.Ordinal), Sig.Length);
            Check(why is null && Method(planted, Sig) == Taken,
                "planted: Method() takes the declaration '" + declared + "' after '" + lead + "' (P9-71)",
                Got(why, planted));
        }
        // P9-71 pinned x is (Foo f) ? f.Twice(...) as taken under the documented ? after ) rule. P9-73: a ? after a )
        // closes a nullable type only when TupleType takes that ) (a comma directly within it, standing where a type
        // can), so the parenthesised pattern's ) (no comma) and a positional pattern's (after is) make calls; and a ?
        // after a } never closes a type (no type ends in a }), so x is { } ? a.Twice(...) is a call too.
        foreach (var statement in BraceParenCalls)
        {
            var planted = "    static void Caller(int k) { " + statement + " }\n" + TwiceDeclared;
            var why = Rejection(planted, planted.IndexOf(Sig, StringComparison.Ordinal), Sig.Length);
            Check(why == NoType && Method(planted, Sig) == Skipped,
                "planted: Method() skips the call after a ? that follows a pattern's } or ) in '" + statement
                    + "', rejected by " + NoType + " (P9-73)",
                Got(why, planted));
        }
        // P9-73: a nullable tuple type before the signature still closes at its ) (TupleType takes it). Regression
        // guards: main accepted them (NullableName asked nothing of the ) there).
        foreach (var declared in new[] { "(int A, int B)? Twice(int x)", "(int A, int B)? I.Twice(int x)",
            "static (int, int)? Twice(int x)", "[Pure] (int, int)? Twice(int x)", "((int, int), int)? Twice(int x)",
            "(int, int)?[] Twice(int x)", "public new (int, int)? Twice(int x)" })
        {
            var planted = "    static void Caller(int k)\n    {\n        var y = Twice(int x);\n        if (a) { }\n"
                + "        " + declared + " {\n        return x * 2;\n    }\n";
            var why = Rejection(planted, planted.LastIndexOf(Sig, StringComparison.Ordinal), Sig.Length);
            Check(why is null && Method(planted, Sig) == Taken,
                "planted: Method() takes the nullable tuple declaration '" + declared + "' (P9-73)", Got(why, planted));
        }
        // P9-73: known limit, pinned as it stands: a property named and, or or not whose accessors hold no ; reads
        // its { as a property pattern's (PatternBrace: and, or and not are pattern leads), so its last } closes a
        // pattern for TypeStandsAfter and a typed member after it (Foo?, List<int>) is refused; a bare Foo is taken.
        // P9-75: kept as a limit: telling the property from a pattern (x is Action or { } is one) would drop this
        // rejection, which needs the owner's approval; the plants pin it until then.
        foreach (var member in BracePatternMembers)
        {
            foreach (var declared in new[] { "Foo? Twice(int x)", "List<int> Twice(int x)" })
            {
                var planted = "class C\n{\n    " + member + "\n    " + declared + " {\n        return x * 2;\n    }\n";
                Check(Rejection(planted, planted.LastIndexOf(Sig, StringComparison.Ordinal), Sig.Length) == NoType,
                    "planted: the known limit '" + member + " " + declared + "' is refused by " + NoType
                        + ", as documented (P9-73)");
            }
            var bare = "class C\n{\n    " + member + "\n    Foo Twice(int x) {\n        return x * 2;\n    }\n";
            var bareWhy = Rejection(bare, bare.LastIndexOf(Sig, StringComparison.Ordinal), Sig.Length);
            Check(bareWhy is null && Method(bare, Sig) == Taken,
                "planted: Method() takes 'Foo Twice(int x)' after '" + member + "' (P9-73)", Got(bareWhy, bare));
        }
        // P9-75: a ? after a ] or a > closes a nullable type only when the type rule takes that ] or > (TypeEnds): a
        // list pattern's ] after is goes through RankOrAttribute (no rank specifier's [ follows is, no attribute's
        // follows it either), and a type pattern's > or rank specifier through the type rule too (P9-77: the type
        // before a rank by TypeBefore, the type rule again when it is no name, as in x is int?[] ?; the name before a
        // < by TypeEnds' > branch; after is, either is a pattern's type), so x is [1, 2] ?, x is Foo<int> ?, x is
        // int[] ? and x is int?[] ? make calls, as does an index's a[0] ?.
        foreach (var statement in ListCalls)
        {
            var planted = "    static void Caller(int k) { " + statement + " }\n" + TwiceDeclared;
            var why = Rejection(planted, planted.IndexOf(Sig, StringComparison.Ordinal), Sig.Length);
            Check(why == NoType && Method(planted, Sig) == Skipped,
                "planted: Method() skips the call after a ? that follows a pattern's ] or > in '" + statement
                    + "', rejected by " + NoType + " (P9-75)",
                Got(why, planted));
        }
        // P9-75: a nullable type closing at a > or a ] before the signature still closes there (List<int>? Twice(,
        // int[]? Twice(, as a member, after a label, a list pattern or a generic type pattern). Regression guards:
        // main accepted them (NullableName asked nothing of the > or ] there).
        foreach (var type in ClosedNullableTypes.Concat(new[] { "[Pure] List<int>?", "public new List<int>?",
            "ref List<int>?", "static int[][]?", "global::Foo<int>?", "@Foo<int>?" }))
        foreach (var lead in memberLeads.Concat(ListLeads.Select(listLead => "    static void Caller(int k)\n    {\n"
            + "        var y = Twice(int x);\n        " + listLead + "\n            ")))
        foreach (var qualifier in new[] { "", "I." })
        {
            var planted = lead + type + " " + qualifier + "Twice(int x) {\n        return x * 2;\n    }\n";
            var why = Rejection(planted, planted.LastIndexOf(Sig, StringComparison.Ordinal), Sig.Length);
            Check(why is null && Method(planted, Sig) == Taken,
                "planted: Method() takes the declaration '" + type + " " + qualifier + "Twice(int x)' after '"
                    + lead.Trim().Replace("\n", " ") + "' (P9-75)",
                Got(why, planted));
        }
        // P9-77: modifier leads before a nullable generic: ref readonly and the contextual modifiers (scoped, required,
        // file), alone or after another modifier, are names to TypeStandsAfter (ref is stepped over), so the type
        // after them still closes at its > or ]. Regression guards: main accepted them too. P9-79: the file and
        // required leads inside a method body (the Caller lead), like scoped, new and public there, are not valid C#
        // local functions: they guard the detector's heuristic, which reads a modifier word as a name, not C# itself.
        foreach (var modifier in ModifierLeads.Where(modifier => modifier.Length > 0))
        foreach (var type in new[] { "List<int>?", "Foo<int>[]?" })
        foreach (var lead in memberLeads.Append("    static void Caller(int k)\n    {\n        var y = Twice(int x);\n"
            + "        y = x is [1, 2];\n            "))
        {
            var planted = lead + modifier + type + " Twice(int x) {\n        return x * 2;\n    }\n";
            var why = Rejection(planted, planted.LastIndexOf(Sig, StringComparison.Ordinal), Sig.Length);
            Check(why is null && Method(planted, Sig) == Taken,
                "planted: Method() takes the declaration '" + modifier + type + " Twice(int x)' after '"
                    + lead.Trim().Replace("\n", " ") + "' (P9-77)",
                Got(why, planted));
        }
        // P9-77: a ? after a ? or a * closes no type (int?? and int*? are not C#), so the ? of a ?? operator or of a
        // conditional after is int? (a ?? b.Twice(...), x is int? ? a.Twice(...)) makes a call, rejected by NoType.
        foreach (var statement in MarkCalls)
        {
            var planted = "    static void Caller(int k) { " + statement + " }\n" + TwiceDeclared;
            var why = Rejection(planted, planted.IndexOf(Sig, StringComparison.Ordinal), Sig.Length);
            Check(why == NoType && Method(planted, Sig) == Skipped,
                "planted: Method() skips the call after a ? that follows a ? in '" + statement + "', rejected by "
                    + NoType + " (P9-77)",
                Got(why, planted));
        }
        foreach (var type in new[] { "int??", "int*?", "List<int>??" })
        {
            var planted = memberLeads[0] + type + " Twice(int x) {\n        return x * 2;\n    }\n";
            var why = Rejection(planted, planted.LastIndexOf(Sig, StringComparison.Ordinal), Sig.Length);
            Check(why == NoType, "planted: the return type '" + type + "' (no C# type: a ? after a ? or a *) is refused"
                + " by " + NoType + " (P9-77)", Got(why, planted));
        }
        // P9-61: so a declaration after a case label holding such a pattern stays a declaration, and one in an
        // anonymous method's block after a ( or a conditional's : (k switch { 1 => c ? a : delegate {, a : inside a
        // pattern's braces) still follows a label: delegate is no accessor word. Red: main refused the first group.
        foreach (var lead in AccessorCases.Concat(ConditionalLeads))
        foreach (var declared in shapes)
        {
            var opened = lead.Replace(" { case ", "\n        {\n            case ", StringComparison.Ordinal);
            var label = lead.Contains("case ", StringComparison.Ordinal) ? "" : "done:\n            ";
            var planted = "    static void Caller(int k)\n    {\n        var y = Twice(int x);\n        " + opened
                + "\n                " + label + declared + " {\n        return x * 2;\n    }\n";
            var why = Rejection(planted, planted.LastIndexOf(Sig, StringComparison.Ordinal), Sig.Length);
            Check(why is null && Method(planted, Sig) == Taken,
                "planted: Method() takes the declaration '" + declared + "' after '" + lead.Replace("\n", " ")
                    + "' (P9-61)",
                Got(why, planted));
        }
        // P9-61: a property named and, or or not (int not { get {) keeps its accessor's block, though its { follows a
        // pattern's lead word, and an escaped label (@done:, done: @again:) is a label: a declaration after either
        // stays a declaration. Regression guards for the properties (main accepted them); red: main refused the
        // escaped labels.
        var opening = AccessorMembers.Select(member => (Member: member, Label: "done:"))
            .Concat(EscapedLabels.Select(label => (Member: "static void Caller(int k) {", Label: label)));
        foreach (var (member, label) in opening)
        foreach (var declared in shapes)
        {
            var planted = "class C\n{\n    " + member + "\n        " + label + "\n        " + declared
                + " {\n        return x * 2;\n    }\n";
            var why = Rejection(planted, planted.LastIndexOf(Sig, StringComparison.Ordinal), Sig.Length);
            Check(why is null && Method(planted, Sig) == Taken,
                "planted: Method() takes the declaration '" + declared + "' after '" + label + "' at the start of '"
                    + member.Replace("\n", " ") + "' (P9-61)",
                Got(why, planted));
        }
        // P9-61: the dotted-name walk steps over an escaped part's @ and over ::, so an explicit implementation of an
        // escaped or global:: interface name is a declaration, while a call so named is still rejected by the type
        // rule. Red: main refused each declaration.
        foreach (var qualifier in EscapedQualifiers.Where(qualifier => qualifier.Length > 0))
        {
            var planted = "    static void Caller() { var y = Twice(int x); }\n    int " + qualifier
                + "Twice(int x) {\n        return x * 2;\n    }\n";
            var why = Rejection(planted, planted.LastIndexOf(Sig, StringComparison.Ordinal), Sig.Length);
            Check(why is null && Method(planted, Sig) == Taken,
                "planted: Method() takes the explicit interface implementation 'int " + qualifier
                    + "Twice(int x)' (P9-61)",
                Got(why, planted));
        }
        foreach (var (call, rule) in new[] { ("y = @a.Twice(int x) => 1", NoType),
            ("x switch { @a.Twice(int x) => 1 }", NoType), ("Use(@a).Twice(int x) => 1", DottedWalk),
            ("y = @IFoo<T>.Twice(int x) => 1", NoType),
            ("y = global::IFoo.Twice(int x) => 1", NoType), ("x switch { global::a.Twice(int x) => 1 }", NoType),
            ("y = global :: IFoo . Twice(int x) => 1", NoType) })
        {
            var planted = "    static void Caller() { var y = " + call + "; }\n" + TwiceDeclared;
            var why = Rejection(planted, planted.IndexOf(Sig, StringComparison.Ordinal), Sig.Length);
            Check(why == rule && Method(planted, Sig) == Skipped,
                "planted: Method() skips the escaped or global:: qualified call '" + call + "', rejected by " + rule
                    + " (P9-61)",
                Got(why, planted));
        }
        // P9-59: an escaped word (@get, Outer.@set) is a verbatim identifier, never a keyword, so it is a typed
        // pattern's type name wherever it stands; and a bare BlockWords word directly after is, and, or, not or case is
        // one too (no block's keyword follows a pattern's lead: x is get {, case not set {). The type rule rejects the
        // call in each. Red: main read each { as a block's and took the call.
        foreach (var statement in KeywordCalls)
        {
            var planted = "    static void Caller() { " + statement + " }\n" + TwiceDeclared;
            var why = Rejection(planted, planted.IndexOf("Twice(int x)", StringComparison.Ordinal), "Twice(int x)".Length);
            Check(why == NoType && Method(planted, "Twice(int x)") == "Twice(int x)\n    {\n        return x * 2;\n    }",
                "planted: Method() skips the qualified call in '" + statement + "', rejected by " + NoType + " (P9-59)", "rejected by " + (why ?? "nothing") + "; Method: " + Method(planted, "Twice(int x)"));
        }
        // P9-59: so a declaration after a case label whose typed pattern's type name is escaped, or a bare keyword after
        // the pattern's lead, stays a declaration. Red: main read each pattern's } as a block's and refused it.
        foreach (var lead in KeywordCases)
        foreach (var declared in new[] { "List<int> Twice(int x)", "int[] Twice(int x)", "(int A, int B) Twice(int x)" })
        {
            var planted = "    static void Caller(int k)\n    {\n        var y = Twice(int x);\n        " + lead.Replace(" { case ", "\n        {\n            case ", StringComparison.Ordinal) + "\n                " + declared + " {\n        return x * 2;\n    }\n";
            var why = Rejection(planted, planted.LastIndexOf("Twice(int x)", StringComparison.Ordinal), "Twice(int x)".Length);
            Check(why is null && Method(planted, "Twice(int x)") == "Twice(int x) {\n        return x * 2;\n    }",
                "planted: Method() takes the declaration '" + declared + "' after '" + lead + "' (P9-59)", "rejected by " + (why ?? "nothing") + "; Method: " + Method(planted, "Twice(int x)"));
        }
        // P9-59: an explicit interface member named by an accessor word (int I.set, void I.add, event Action I.remove)
        // still opens a block, and so do its own accessors: a label at the start of the body stays a label. These are
        // regression guards, not fixes: main accepted them before P9-59 too.
        foreach (var member in new[] { "int I.set { get {", "void I.add(int v) {", "event Action I.remove { add {", "int IFoo<T>.init\n    {\n        get\n        {", "event Action global::I.add { remove {", "int I.@get { set {", "int @set { get {" })
        foreach (var declared in new[] { "List<int> Twice(int x)", "int[] Twice(int x)", "(int A, int B) Twice(int x)" })
        {
            var planted = "class C\n{\n    " + member + "\n        done:\n        " + declared + " {\n        return x * 2;\n    }\n";
            var why = Rejection(planted, planted.LastIndexOf("Twice(int x)", StringComparison.Ordinal), "Twice(int x)".Length);
            Check(why is null && Method(planted, "Twice(int x)") == "Twice(int x) {\n        return x * 2;\n    }",
                "planted: Method() takes the declaration '" + declared + "' after 'done:' at the start of '" + member.Replace("\n", " ") + "' (P9-59)", "rejected by " + (why ?? "nothing") + "; Method: " + Method(planted, "Twice(int x)"));
        }
        // P9-57: a keyword after a dot or :: is the last part of a dotted type name, never a block's keyword (no
        // accessor or statement word follows a dot), so the { after x is Outer.set opens a typed pattern: the type rule
        // rejects the call in it. Red: main read each { as a block's and took the call.
        foreach (var statement in new[] { "y = x is Outer.set { A: List<int> z.Twice(int x) => 1 };", "y = x is Outer.get { A: List<int> z.Twice(int x) => 1 };", "y = x is global::init { A: List<int> z.Twice(int x) => 1 };",
            "y = x is not Outer.Inner.add { A: List<int> z.Twice(int x) => 1 };", "y = x is Outer<int>.remove { A: List<int> z.Twice(int x) => 1 };", "y = x is (Outer.set { A: List<int> z.Twice(int x) => 1 }, 1);",
            "y = x is { A: Outer.get { B: List<int> z.Twice(int x) => 1 } };", "y = x is Outer.set(1, 2) { A: List<int> z.Twice(int x) => 1 };", "y = x is Outer . var { B: int? z.Twice(int x) => 1 };" })
        {
            var planted = "    static void Caller() { " + statement + " }\n" + TwiceDeclared;
            var why = Rejection(planted, planted.IndexOf("Twice(int x)", StringComparison.Ordinal), "Twice(int x)".Length);
            Check(why == NoType && Method(planted, "Twice(int x)") == "Twice(int x)\n    {\n        return x * 2;\n    }",
                "planted: Method() skips the qualified call in '" + statement + "', rejected by " + NoType + " (P9-57)", "rejected by " + (why ?? "nothing") + "; Method: " + Method(planted, "Twice(int x)"));
        }
        // P9-57: so a declaration after a case label whose typed pattern's dotted type name ends in a keyword stays a
        // declaration, while an accessor's own get, set, init, add or remove (no dot before it) still opens a block.
        // Red: main read each pattern's } as a block's and refused the declaration.
        foreach (var lead in new[] { "switch (k)\n        {\n            case Outer.set { A: 1 }:\n                ", "switch (k)\n        {\n            case global::Outer.get { A: 1 } p when p.B:\n                ",
            "switch (k)\n        {\n            case not Outer.init { A: 1 }:\n                ", "switch (k)\n        {\n            case (Outer.add { A: 1 }, 1):\n                ",
            "switch (k)\n        {\n            case Outer<int>.remove { A: 1 }:\n                ", "switch (k)\n        {\n            case Outer.set(1, 2) { A: 1 }:\n                " })
        foreach (var declared in new[] { "List<int> Twice(int x)", "int[] Twice(int x)", "(int A, int B) Twice(int x)" })
        {
            var planted = "    static void Caller(int k)\n    {\n        var y = Twice(int x);\n        " + lead + declared + " {\n        return x * 2;\n    }\n";
            var why = Rejection(planted, planted.LastIndexOf("Twice(int x)", StringComparison.Ordinal), "Twice(int x)".Length);
            Check(why is null && Method(planted, "Twice(int x)") == "Twice(int x) {\n        return x * 2;\n    }",
                "planted: Method() takes the declaration '" + declared + "' after '" + lead.Trim().Replace("\n", " ") + "' (P9-57)", "rejected by " + (why ?? "nothing") + "; Method: " + Method(planted, "Twice(int x)"));
        }
        foreach (var accessor in new[] { "public int P\n    {\n        get", "public int this[int i] { set", "public int Q { private init", "public event Action E { add", "public event Action F { [A] remove" })
        {
            var planted = "class C\n{\n    " + accessor + "\n        {\n            done:\n            List<int> Twice(int x) {\n        return x * 2;\n    }\n";
            var why = Rejection(planted, planted.LastIndexOf("Twice(int x)", StringComparison.Ordinal), "Twice(int x)".Length);
            Check(why is null, "planted: Rejection takes the declaration after 'done:' at the start of the accessor '" + accessor.Replace("\n", " ") + " {' (P9-57)", "rejected by " + (why ?? "nothing"));
        }
        // P9-55 review: an operator member's (...) is no positional pattern's, though its operator ends in = (operator
        // ==(, !=(, <=(, >=(, C# 14 +=(), so a label at the start of its body stays a label. Red: the round 1 fix read
        // that = as a pattern's lead and refused each declaration.
        foreach (var op in new[] { "public static bool operator ==(C a, C b)", "public static bool operator !=(C a, C b)", "public static bool operator <=(C a, C b)", "public static bool operator >=(C a, C b)",
            "public void operator +=(C b)", "public void operator >>>=(int b)", "public static C operator +(C a, C b)" })
        foreach (var declared in new[] { "List<int> Twice(int x)", "int[] Twice(int x)", "(int A, int B) Twice(int x)" })
        {
            var planted = "class C {\n    " + op + " {\n        done:\n        " + declared + " {\n        return x * 2;\n    }\n";
            var why = Rejection(planted, planted.LastIndexOf("Twice(int x)", StringComparison.Ordinal), "Twice(int x)".Length);
            Check(why is null && Method(planted, "Twice(int x)") == "Twice(int x) {\n        return x * 2;\n    }",
                "planted: Method() takes the declaration '" + declared + "' after 'done:' at the start of '" + op + " {' (P9-55 review)", "rejected by " + (why ?? "nothing") + "; Method: " + Method(planted, "Twice(int x)"));
        }
        // P9-55 review: known limit, pinned as it stands: an anonymous method's block in a case label's when clause
        // ends the label scan at its }, so a declaration after case Point(1, 2) { A: 1 } when F(delegate (int a) { }):
        // is refused (main refuses it too).
        var whenDelegate = "    static void Caller(int k)\n    {\n        switch (k)\n        {\n            case Point(1, 2) { A: 1 } when F(delegate (int a) { }):\n                List<int> Twice(int x) {\n        return x * 2;\n    }\n";
        Check(Rejection(whenDelegate, whenDelegate.LastIndexOf("Twice(int x)", StringComparison.Ordinal), "Twice(int x)".Length) == NoType,
            "planted: the known limit 'case Point(1, 2) { A: 1 } when F(delegate (int a) { }): List<int> Twice(int x)' is refused by " + NoType + ", as documented (P9-55 review)");
        // P9-53: known limit, pinned as it stands: a conditional's : in a case label's when clause ends the label scan,
        // so a declaration after case { A: 1 } when (c ? a : b): is refused.
        var whenConditional = "    static void Caller(int k)\n    {\n        switch (k)\n        {\n            case { A: 1 } when (c ? a : b):\n                List<int> Twice(int x) {\n        return x * 2;\n    }\n";
        Check(Rejection(whenConditional, whenConditional.LastIndexOf("Twice(int x)", StringComparison.Ordinal), "Twice(int x)".Length) == NoType,
            "planted: the known limit 'case { A: 1 } when (c ? a : b): List<int> Twice(int x)' is refused by " + NoType + ", as documented (P9-53)");
        foreach (var gap in new[] { "\n        where\tT : struct\n    {", "\twhere\nT : struct {", " where\tT : struct {", "\n\twhere T : struct\n    {" })
        {
            var generic = "    static int Twice<T>(int x)" + gap + "\n        return x * 2;\n    }\n";
            Check(Method(generic, "Twice<T>(int x)").StartsWith("Twice<T>(int x)", StringComparison.Ordinal) && Method(generic, "Twice<T>(int x)").EndsWith("return x * 2;\n    }", StringComparison.Ordinal),
                "planted: Method() takes a declaration whose where clause is set off by a newline or a tab (" + gap.Replace("\n", "\\n").Replace("\t", "\\t") + ") (P9-41)", Method(generic, "Twice<T>(int x)"));
        }
        Check(Method("    static void Caller() { var y = x is wherever; int Twice(int x) whereabouts; }\n", "Twice(int x)") == "", "planted: a word that only begins with 'where' is no where clause (P9-41)");
        // P9-41: a switch-expression arm has the signature's text followed by => and no name running into it, so only the
        // rule that a type or modifier stands before a declaration rejects it (P9-43: Rejection names that rule).
        foreach (var arm in new[] { "x switch { Twice(int x) => 1, _ => 0 }", "x switch { 0 => 2, Twice(int x) => 1 }", "x switch\n        {\n            Twice(int x) => 1\n        }" })
        {
            var planted = "    static void Caller() { var y = " + arm + "; }\n" + TwiceDeclared;
            var why = Rejection(planted, planted.IndexOf("Twice(int x)", StringComparison.Ordinal), "Twice(int x)".Length);
            Check(why == NoType && Method(planted, "Twice(int x)") == "Twice(int x)\n    {\n        return x * 2;\n    }",
                "planted: Method() skips the switch-expression arm '" + arm.Replace("\n", " ") + "', rejected by " + NoType + " alone (P9-41, P9-43)", "rejected by " + (why ?? "nothing") + "; Method: " + Method(planted, "Twice(int x)"));
        }
        var self = root is null ? "" : File.ReadAllText(Path.Combine(root, "tests", "revit-commands", "CatalogueSlabEdge.cs"));
        // P9-43, P9-45: the IsDeclaration doc comment states the dotted-name walk's rule honestly: a type's closing >, ],
        // ? or ) before the dotted name is a type, so not every non-word character there makes it a call.
        var declarationDoc = CommentAbove(self, "//", "static bool IsDeclaration(");
        Check(declarationDoc.Contains(WalkPhrase, StringComparison.Ordinal) && declarationDoc.Contains(TypePhrase, StringComparison.Ordinal)
            && !declarationDoc.Contains("any non-word character before the dotted name", StringComparison.Ordinal),
            "the IsDeclaration doc comment says " + WalkPhrase + ", and " + TypePhrase + " (P9-45)", declarationDoc);
        // P9-53: the comment's known limits stand in a short block of their own, starting a comment line, and the rules
        // above it name none. P9-57: why 600: the block is read as one sentence list beside the rules, and 600
        // characters is about five comment lines, past which it would read as more rules; it is held to LimitsRoom
        // under that cap, so the next limit found (one about 120 characters, a comment line) fits without rewording.
        // P9-61: the headroom left (LimitsCap minus the block's length) is named in the check and must be LimitsRoom or
        // more; an accessor-word pattern after a ( or a pattern's : is no limit now (read as a type name), so the block
        // names no get {. P9-63: nor one named by another contextual keyword (x is (async {, read as a type name too).
        const int LimitsCap = 600;
        const int LimitsRoom = 120;
        var limitsAt = declarationDoc.IndexOf("Known limits:", StringComparison.Ordinal);
        var limitsText = limitsAt < 0 ? "" : declarationDoc[limitsAt..];
        var headroom = LimitsCap - limitsText.Length;
        bool Names(string phrase) => limitsText.Contains(phrase, StringComparison.Ordinal);
        Check(limitsAt > 0 && headroom >= LimitsRoom
            && !declarationDoc[..limitsAt].Contains("limit", StringComparison.OrdinalIgnoreCase)
            && self.Contains("\n    // Known limits:", StringComparison.Ordinal)
            && Names("case c ? a : b:") && Names("return:")
            && Names("(1, Point {") && !Names("get {") && !Names("async {") && !Names("Outer.set")
            && Names("false acceptance of a call") && Names("F(delegate (int a) { })"),
            "the IsDeclaration comment ends with a short Known limits block of its own, " + limitsText.Length
                + " characters, leaving " + headroom + " of headroom under its " + LimitsCap
                + " cap (at least LimitsRoom, " + LimitsRoom + ", P9-57, P9-61), naming the conditional label, the"
                + " statement-word label, the typed pattern after a comma (P9-53), a false acceptance of a call"
                + " (P9-55) and the anonymous method in a when clause (P9-55 review); no keyword-named pattern after"
                + " a ( or a pattern's : (an accessor word or async {, read as a type name, P9-61, P9-63)",
            limitsText.Length + " chars: " + limitsText);
        // P9-67 named the declaration pattern before a conditional's ? in the block; P9-69 reads the name after is,
        // and, or, not or case as a pattern's type, so the block names it no more (nor a ?: of a pattern) and the
        // rules above name it in its place: x is Foo f ? (f? read as a type), as x is @var f ? was.
        var rulesText = declarationDoc[..Math.Max(limitsAt, 0)];
        Check(!Names("x is @var f") && !Names("x is Foo f") && !Names("?:") && headroom >= LimitsRoom
            && rulesText.Contains("x is Foo f ? (f? read as a type", StringComparison.Ordinal)
            && rulesText.Contains("x is @var f ?", StringComparison.Ordinal),
            "the Known limits block names no declaration pattern before a conditional's ? and no ?:, leaving "
                + headroom + " of headroom; the rules name x is Foo f ? (f? read as a type) and x is @var f ? (P9-69)",
            limitsText);
        var patternPlantDoc = CommentAbove(self, "//", "foreach (var statement in PatternCalls)");
        Check(patternPlantDoc.Contains("The Foo control (x is Foo f ?)", StringComparison.Ordinal)
            && patternPlantDoc.Contains("the walk stops at a type-like name", StringComparison.Ordinal),
            "the pattern-conditional plant comment covers the Foo control: the walk stops at a type-like name (P9-69)",
            patternPlantDoc);
        // P9-71: PatternType's comment says a declaration's own ] goes to RankOrAttribute (TypeEnds), never to it; the
        // parenthesised-pattern plant names the rule it stands under; TypeStandsAfter names the property pattern's }.
        var patternTypeDoc = CommentAbove(self, "//", "static bool PatternType(");
        Check(patternTypeDoc.Contains("P9-71", StringComparison.Ordinal)
            && patternTypeDoc.Contains("RankOrAttribute (TypeEnds)", StringComparison.Ordinal)
            && patternTypeDoc.Contains("list pattern", StringComparison.Ordinal),
            "the PatternType comment names RankOrAttribute for the declaration path and the list pattern (P9-71)",
            patternTypeDoc);
        // P9-73: the ? after ) rule P9-71 pinned is gone: the IsDeclaration comment takes a ? after a ) only when
        // TupleType takes the ), never after a } (x is (Foo f) ? and x is { } ? make calls), and the plant says so.
        var parenPlantDoc = CommentAbove(self, "//", "foreach (var statement in BraceParenCalls)");
        Check(parenPlantDoc.Contains("only when TupleType takes that )", StringComparison.Ordinal)
            && parenPlantDoc.Contains("a ? after a } never closes a type", StringComparison.Ordinal)
            && !declarationDoc.Contains("A ? after >, ] or ) is still taken as a type", StringComparison.Ordinal)
            && rulesText.Contains("P9-73: a ? after a ) only when TupleType takes it", StringComparison.Ordinal)
            && rulesText.Contains("x is (Foo f) ?", StringComparison.Ordinal)
            && rulesText.Contains("never after a } (x is { } ?", StringComparison.Ordinal),
            "the IsDeclaration rules take a ? after a ) only through TupleType and never after a } (x is (Foo f) ?,"
                + " x is { } ?), and the plant says so (P9-73)", parenPlantDoc + " || " + rulesText);
        // P9-73: the and, or or not property whose accessors hold no ; is named in the Known limits block, which
        // keeps LimitsRoom of headroom; its plant names the limit.
        Check(Names("event Action or { add { } remove { } }") && Names("refusing a typed member after it")
            && headroom >= LimitsRoom,
            "the Known limits block names the and, or or not property read as a pattern (event Action or { add { }"
                + " remove { } }), " + limitsText.Length + " characters, " + headroom + " of headroom (P9-73)",
            limitsText);
        var braceLimitDoc = CommentAbove(self, "//", "foreach (var member in BracePatternMembers)");
        Check(braceLimitDoc.Contains("known limit, pinned as it stands", StringComparison.Ordinal)
            && braceLimitDoc.Contains("PatternBrace", StringComparison.Ordinal),
            "the and, or or not property plant is a pinned known limit naming PatternBrace (P9-73)", braceLimitDoc);
        // P9-73: PatternType's comment names its ;-bounded bracket scan.
        Check(patternTypeDoc.Contains("P9-73: the bracket scan stops at the first ;", StringComparison.Ordinal),
            "the PatternType comment names its ;-bounded bracket scan (P9-73)", patternTypeDoc);
        // P9-73: the P9-71 fuzz comment's 'accepted by main too' is backed by the main-side count of its red run
        // (main's rules with the P9-71 runs: d0e55755, run 52078239343), and the P9-73 comment records its own.
        var shapedFuzzDoc = CommentAbove(self, "//", "var shaped = patterned with");
        Check(shapedFuzzDoc.Contains("red run 52078239343 (d0e55755)", StringComparison.Ordinal)
            && shapedFuzzDoc.Contains("3000 declarations below, 0 refused or misread", StringComparison.Ordinal),
            "the P9-71 fuzz comment backs 'accepted by main too' with the main-side count of red run 52078239343"
                + " (3000 declarations, 0 refused or misread) (P9-73)", shapedFuzzDoc);
        var tupleFuzzDoc = CommentAbove(self, "//", "var tupleDeclarations = Declarations(");
        Check(tupleFuzzDoc.Contains("accepted by main too: red run", StringComparison.Ordinal)
            && tupleFuzzDoc.Contains("0 refused or misread", StringComparison.Ordinal),
            "the P9-73 fuzz comment records the main-side count of its own red run (P9-73)", tupleFuzzDoc);
        // P9-75: the ? after > or ] rule is gone too: the IsDeclaration comment takes a ? after a > or ] only when the
        // type rule takes it (x is [1, 2] ? and x is Foo<int> ? make calls), NullableName says so, and the plant names
        // RankOrAttribute for the list pattern's ].
        var listPlantDoc = CommentAbove(self, "//", "foreach (var statement in ListCalls)");
        var nullableDoc = CommentAbove(self, "//", "static bool NullableName(");
        Check(!rulesText.Contains("A ? after > or ] is still taken as a type", StringComparison.Ordinal)
            && rulesText.Contains("P9-75: a ? after a > or ] only when the type rule takes it", StringComparison.Ordinal)
            && rulesText.Contains("x is [1, 2] ?", StringComparison.Ordinal)
            && rulesText.Contains("x is Foo<int> ?", StringComparison.Ordinal)
            && nullableDoc.Contains("P9-75: a > or ] only when the type rule takes it", StringComparison.Ordinal)
            && listPlantDoc.Contains("RankOrAttribute", StringComparison.Ordinal)
            && listPlantDoc.Contains("x is [1, 2] ?, x is Foo<int> ?", StringComparison.Ordinal),
            "the IsDeclaration rules and NullableName take a ? after a > or ] only through the type rule (x is [1, 2] ?,"
                + " x is Foo<int> ?), and the plant names RankOrAttribute (P9-75)",
            listPlantDoc + " || " + nullableDoc + " || " + rulesText);
        // P9-75: the BraceParenCalls comment says which positional pattern's ) is no tuple type: one with no comma, or
        // a comma tuple whose ( follows is or a name (TupleType).
        var braceParenDoc = CommentAbove(self, "//", "static readonly string[] BraceParenCalls");
        Check(braceParenDoc.Contains("a comma tuple whose ( follows is or a name", StringComparison.Ordinal),
            "the BraceParenCalls comment says a comma tuple whose ( follows is or a name is no tuple type (P9-75)",
            braceParenDoc);
        // P9-75: the and, or or not property read as a pattern stays a named known limit (P9-73): a fix would drop a
        // rejection, which needs the owner's approval; the block still names it and the plant comment says why.
        Check(Names("event Action or { add { } remove { } }") && headroom >= LimitsRoom
            && braceLimitDoc.Contains("P9-75: kept as a limit", StringComparison.Ordinal)
            && braceLimitDoc.Contains("the owner's approval", StringComparison.Ordinal),
            "the and, or or not property read as a pattern stays named in Known limits (" + headroom + " of headroom)"
                + " and its plant says a fix dropping the rejection needs the owner's approval (P9-75)",
            braceLimitDoc);
        var listFuzzDoc = CommentAbove(self, "//", "var listDeclarations = Declarations(");
        Check(listFuzzDoc.Contains("accepted by main too: red run", StringComparison.Ordinal)
            && listFuzzDoc.Contains("3000 declarations, 0 refused or misread", StringComparison.Ordinal),
            "the P9-75 fuzz comment records the main-side count of its own red run (P9-75)", listFuzzDoc);
        // P9-77: the P9-75 fuzz comment cites CI lines, never a local replay: what red run 52191682138 showed (its
        // first 10 FAIL lines, GitHub's cap) and the PASS and FAIL lines of a probe run on the same rules.
        Check(listFuzzDoc.Contains("red run 52191682138", StringComparison.Ordinal)
            && !listFuzzDoc.Contains("replayed locally", StringComparison.Ordinal)
            && listFuzzDoc.Contains("first 10 FAIL lines", StringComparison.Ordinal)
            && listFuzzDoc.Contains("probe run", StringComparison.Ordinal)
            && listFuzzDoc.Contains("PASS 3000 declarations, 0 refused or misread", StringComparison.Ordinal)
            && listFuzzDoc.Contains("FAIL 2000 calls", StringComparison.Ordinal),
            "the P9-75 fuzz comment cites red run 52191682138's FAIL lines and a probe run's PASS and FAIL lines on"
                + " main's rules, no local replay (P9-77)", listFuzzDoc);
        // P9-77: the IsDeclaration comment is hand-wrapped: every line but a paragraph's last (the rules, then Known
        // limits) is 100 to 120 columns, so no line is left ragged by an edit.
        var declarationLines = CommentLines(self, "static bool IsDeclaration(");
        var ragged = RaggedLines(declarationLines);
        Check(declarationLines.Length > 40 && ragged.Length == 0,
            "the IsDeclaration comment's " + declarationLines.Length + " lines are hand-wrapped: every line but a"
                + " paragraph's last is 100 to 120 columns, " + ragged.Length + " ragged (P9-77)",
            string.Join(" || ", ragged.Select(line => line.Length + ": " + line.Trim())));
        // P9-79: a paragraph's last line is also the one before a blank // line or a line that starts a P9- paragraph,
        // so either break may run short; a short line mid-paragraph is still ragged. Plants on the comment's own lines.
        var shortEnd = "    // a paragraph's short last line.";
        var wide = "    // P9-99: " + new string('x', 100);
        var breaks = new[]
        {
            ("blank // line", declarationLines[..3].Append(shortEnd).Append("    //").Concat(declarationLines[3..8])),
            ("P9- paragraph start", declarationLines[..3].Append(shortEnd).Append(wide).Concat(declarationLines[3..8])),
        };
        foreach (var (name, planted) in breaks)
        {
            var plantRagged = RaggedLines(planted.ToArray());
            Check(plantRagged.Length == 0, "planted: a short line before a " + name + " ends a paragraph, not ragged"
                + " (P9-79)", string.Join(" || ", plantRagged.Select(line => line.Length + ": " + line.Trim())));
        }
        var midRagged = RaggedLines(declarationLines[..3].Append(shortEnd).Concat(declarationLines[3..8]).ToArray());
        Check(midRagged.SequenceEqual(new[] { shortEnd }), "planted: a short line mid-paragraph is ragged (P9-79)",
            string.Join(" || ", midRagged.Select(line => line.Length + ": " + line.Trim())));
        // P9-77: NullableName and the list plant say the type before a > or a rank goes through the type rule
        // (TypeBefore, TypeEnds: int?[] asks its ? too), not NameStandsAsType alone; the rules and NullableName take
        // no ? after a ? or a * (a ?? b, x is int? ?), and the plants say so.
        var markPlantDoc = CommentAbove(self, "//", "foreach (var statement in MarkCalls)");
        var modifierPlantDoc = CommentAbove(self, "//", "foreach (var modifier in ModifierLeads");
        Check(!nullableDoc.Contains("the type before the > or rank by NameStandsAsType", StringComparison.Ordinal)
            && nullableDoc.Contains("the type before a rank by TypeBefore", StringComparison.Ordinal)
            && nullableDoc.Contains("TypeEnds", StringComparison.Ordinal)
            && !listPlantDoc.Contains("rank specifier through NameStandsAsType", StringComparison.Ordinal)
            && listPlantDoc.Contains("the type before a rank by TypeBefore", StringComparison.Ordinal)
            && listPlantDoc.Contains("x is int?[] ?", StringComparison.Ordinal),
            "NullableName and the list plant say the type before a > or rank goes through the type rule (TypeBefore,"
                + " TypeEnds), not NameStandsAsType alone (P9-77)", nullableDoc + " || " + listPlantDoc);
        Check(nullableDoc.Contains("P9-77: a ? or a * before it closes no type", StringComparison.Ordinal)
            && rulesText.Contains("P9-77: never after a ? or a *", StringComparison.Ordinal)
            && rulesText.Contains("a ?? b.Twice(...)", StringComparison.Ordinal)
            && markPlantDoc.Contains("int?? and int*? are not C#", StringComparison.Ordinal)
            && modifierPlantDoc.Contains("Regression guards: main accepted them too", StringComparison.Ordinal),
            "the IsDeclaration rules and NullableName take no ? after a ? or a * (a ?? b.Twice(...)), and the plants"
                + " say why (P9-77)", nullableDoc + " || " + rulesText);
        var markFuzzDoc = CommentAbove(self, "//", "var modifierDeclarations = Declarations(");
        Check(markFuzzDoc.Contains("probe run", StringComparison.Ordinal)
            && markFuzzDoc.Contains("on main's rules", StringComparison.Ordinal)
            && markFuzzDoc.Contains("0 refused or misread", StringComparison.Ordinal),
            "the P9-77 fuzz comment records the main-side counts from a probe run's CI lines (P9-77)", markFuzzDoc);
        // P9-79: the fuzz comments name the probe runs' commits exactly: each ran a red commit plus annotation-only
        // Program.cs probe commits, its core job's lines read, and 52266086080 ended cancelled (macOS).
        Check(listFuzzDoc.Contains("probe run 52266086080", StringComparison.Ordinal)
            && listFuzzDoc.Contains("ran 9555ece4 plus annotation-only Program.cs probe commits",
                StringComparison.Ordinal)
            && listFuzzDoc.Contains("2852e011", StringComparison.Ordinal)
            && listFuzzDoc.Contains("core job's lines read", StringComparison.Ordinal)
            && listFuzzDoc.Contains("ended cancelled", StringComparison.Ordinal)
            && listFuzzDoc.Contains("macOS", StringComparison.Ordinal),
            "the P9-75 fuzz comment says probe run 52266086080 ran 9555ece4 plus annotation-only Program.cs probe"
                + " commits (2852e011), its core job's lines read, and that the run ended cancelled on macOS (P9-79)",
            listFuzzDoc);
        Check(markFuzzDoc.Contains("probe run 52266090479", StringComparison.Ordinal)
            && markFuzzDoc.Contains("ran 2ab8b336 plus annotation-only Program.cs probe commits",
                StringComparison.Ordinal)
            && markFuzzDoc.Contains("0f71f2e7", StringComparison.Ordinal)
            && markFuzzDoc.Contains("core job's lines read", StringComparison.Ordinal),
            "the P9-77 fuzz comment says probe run 52266090479 ran 2ab8b336 plus annotation-only Program.cs probe"
                + " commits (0f71f2e7), its core job's lines read (P9-79)", markFuzzDoc);
        // P9-79: the modifier plant says why its method-body leads hold leads C# refuses there.
        Check(modifierPlantDoc.Contains("the file and required leads inside a method body", StringComparison.Ordinal)
            && modifierPlantDoc.Contains("guard the detector's heuristic", StringComparison.Ordinal)
            && modifierPlantDoc.Contains("not valid C# local functions", StringComparison.Ordinal),
            "the modifier plant says the file and required leads inside a method body guard the detector's heuristic"
                + " and are not valid C# local functions (P9-79)", modifierPlantDoc);
        var standsAfterDoc = CommentAbove(self, "//", "static bool TypeStandsAfter(");
        Check(standsAfterDoc.Contains("P9-69: a name after is, and, or, not or case", StringComparison.Ordinal)
            && standsAfterDoc.Contains("is a pattern's type (PatternType)", StringComparison.Ordinal),
            "the TypeStandsAfter comment says a name after is, and, or, not or case is a pattern's type (P9-69)",
            standsAfterDoc);
        Check(standsAfterDoc.Contains("the walk stops at the escaped word", StringComparison.Ordinal)
            && standsAfterDoc.Contains("the word before it is not checked", StringComparison.Ordinal),
            "the TypeStandsAfter comment says the walk stops at the escaped word, the word before it not checked"
                + " (P9-67)", standsAfterDoc);
        Check(standsAfterDoc.Contains("P9-71: nor after a property pattern's } (PatternOpen)",
            StringComparison.Ordinal),
            "the TypeStandsAfter comment says no type follows a property pattern's } (P9-71)", standsAfterDoc);
        // P9-65: the P9-63 fuzz comment says the bare @Foo is accepted by main too (only the other escaped return
        // types were refused by main), and the BlockOpeners comment names the real forms (Run(async delegate {).
        var openerFuzzDoc = CommentAbove(self, "//", "var opener = wide with");
        Check(openerFuzzDoc.Contains("but the bare @Foo, accepted by main too", StringComparison.Ordinal),
            "the P9-63 fuzz comment says the bare @Foo is accepted by main too (P9-65)", openerFuzzDoc);
        var openersDoc = CommentAbove(self, "//", "static readonly HashSet<string> BlockOpeners =");
        Check(openersDoc.Contains("Run(async delegate {", StringComparison.Ordinal)
            && openersDoc.Contains("c ? a : new { F = delegate {", StringComparison.Ordinal),
            "the BlockOpeners comment names the real forms Run(async delegate { and c ? a : new { F = delegate {"
                + " (P9-65)", openersDoc);
        // P9-55: BlockWords' comment says its is, and, or, not and case never act (PatternLead runs first), and
        // PatternOpen's says a block holding no ; is still walked whole, its cost bounded by that block.
        var blockWordsDoc = CommentAbove(self, "//", "static readonly HashSet<string> BlockWords =");
        Check(blockWordsDoc.Contains("never act", StringComparison.Ordinal) && blockWordsDoc.Contains("PatternLead runs first", StringComparison.Ordinal),
            "the BlockWords comment says its NotTypes entries that PatternLead takes never act, as PatternLead runs first (P9-55)", blockWordsDoc);
        // P9-61: the comment above the explicit-interface accessor-word plants says they are regression guards (main
        // accepted them before P9-59 too), so they are not read as fixes.
        var guardsDoc = CommentAbove(self, "//", "foreach (var member in new[] { \"int I.set { get {\"");
        Check(guardsDoc.Contains("regression guards", StringComparison.Ordinal)
            && guardsDoc.Contains("main accepted them", StringComparison.Ordinal),
            "the comment above the explicit-interface accessor-word plants says they are regression guards, main"
                + " accepting them too (P9-61)", guardsDoc);
        // P9-59: Qualified's comment says it holds for unescaped words, an escaped one (@set) never being a keyword.
        var qualifiedDoc = CommentAbove(self, "//", "static bool Qualified(");
        Check(qualifiedDoc.Contains("unescaped", StringComparison.Ordinal) && qualifiedDoc.Contains("@set", StringComparison.Ordinal),
            "the Qualified comment says it holds for unescaped words, an escaped one (@set) being an identifier wherever it stands (P9-59)", qualifiedDoc);
        var patternOpenDoc = CommentAbove(self, "//", "static int PatternOpen(");
        Check(patternOpenDoc.Contains("a block holding no ; is still walked whole", StringComparison.Ordinal) && patternOpenDoc.Contains("bounded by that block", StringComparison.Ordinal)
            && !patternOpenDoc.Contains("never whole", StringComparison.Ordinal),
            "the PatternOpen comment says a block holding no ; is still walked whole, its cost bounded by that block (P9-55)", patternOpenDoc);
        // P9-51: Boundary reads a label in one pass over its characters, building no label string per :. P9-53: only
        // Split and string.Join are refused (the P9-49 label read split and joined the text); a range slice is harmless.
        var boundaryCode = Method(CodeOnly(self), "Boundary(string code, int at)");
        Check(boundaryCode.Length > 0 && !boundaryCode.Contains(".Split(", StringComparison.Ordinal) && !boundaryCode.Contains("string.Join(", StringComparison.Ordinal),
            "Boundary reads a label in place, building no Split/Join label string per : (P9-51, P9-53)", boundaryCode.Length + " chars");
        // P9-41, P9-43: the fake's non-floor note exists only in the fake; the comment directly above the fake's non-floor
        // reply and the comment directly above FakeNonFloorNote each say so in the words of FakeOnlyPhrase.
        var fakeAbove = CommentAbove(block, "#", "$read.Add(", "'" + FakeNonFloorNote + "'");
        var selfAbove = CommentAbove(self, "//", "const string FakeNonFloorNote =");
        Check(fakeAbove.Contains(FakeOnlyPhrase, StringComparison.Ordinal) && selfAbove.Contains(FakeOnlyPhrase, StringComparison.Ordinal),
            "the comments directly above the fake executor's non-floor reply and above FakeNonFloorNote each say the note " + FakeOnlyPhrase + " (P9-41, P9-43)", "fake: " + fakeAbove + " / test: " + selfAbove);
        // P9-43: planted: the phrase counts only in the comment block directly above the anchor, wrapped or not.
        const string Declared = "    const string FakeNonFloorNote = \"n\";\n";
        string Above(string source) => CommentAbove(source, "//", "const string FakeNonFloorNote =");
        Check(Above("    // P9-41: this note " + FakeOnlyPhrase + ".\n" + Declared).Contains(FakeOnlyPhrase, StringComparison.Ordinal), "planted: the fake-only phrase in the comment directly above FakeNonFloorNote passes (P9-43)");
        Check(Above("    // P9-41: this note exists only in the fake (the add-in\n    // refuses a non-floor edge), wrapped.\n" + Declared).Contains(FakeOnlyPhrase, StringComparison.Ordinal), "planted: the fake-only phrase wrapped over two comment lines passes (P9-43)");
        Check(Above(("    // P9-41: this note " + FakeOnlyPhrase + ".\n" + Declared).Replace("\n", "\r\n", StringComparison.Ordinal)).Contains(FakeOnlyPhrase, StringComparison.Ordinal), "planted: the fake-only phrase above FakeNonFloorNote passes with Windows line endings (P9-43)");
        Check(!Above("    // P9-41: this note " + FakeOnlyPhrase + ".\n    const string Other = \"o\";\n    // the fake's note\n" + Declared).Contains(FakeOnlyPhrase, StringComparison.Ordinal),
            "planted: the fake-only phrase moved to the comment above another member fails (P9-43)");
        Check(!Above("    // P9-41: this note " + FakeOnlyPhrase + ".\n\n" + Declared).Contains(FakeOnlyPhrase, StringComparison.Ordinal), "planted: the fake-only phrase above a blank line before FakeNonFloorNote fails (P9-43)");
        Check(!Above(Declared + "    // P9-41: this note " + FakeOnlyPhrase + ".\n").Contains(FakeOnlyPhrase, StringComparison.Ordinal), "planted: the fake-only phrase below FakeNonFloorNote fails (P9-43)");
        // P9-41: the slab edge paragraph of the playbook is wrapped to its width: no line past PlaybookWidth
        // characters, and no line that could take the next line's first word within it. P9-43: why 120: the
        // playbook states no width of its own and .editorconfig sets none for Markdown, but its paragraphs are
        // hand-wrapped at 120 columns (most of its full lines are 111 to 120 characters long), the width the
        // repository's other wrap checks hold comments to (tests/mirror-journal/MirrorDriftLoopChecks.cs). Some
        // older playbook lines run past it, so only this paragraph is held to it. P9-45: the hand wrap is checked
        // below: most full lines of the whole playbook (a line its paragraph continues past) are 111 to 120 long.
        const int PlaybookWidth = 120;
        var (full, within) = HandWrap(playbook, PlaybookWidth);
        Check(full >= 20 && within * 2 > full, "most full lines of the playbook are " + (PlaybookWidth - 9) + " to " + PlaybookWidth + " characters long, so " + PlaybookWidth + " is its hand-wrapped width (P9-45)", within + " of " + full + " full lines");
        string Lines(int width, string newline) => string.Join(newline, new[] { "- **Planted** paragraph" }.Concat(Enumerable.Range(0, 30).Select(i => new string((char)('a' + i % 26), width))).Append("- **Next**"));
        Check(HandWrap(Lines(120, "\n"), PlaybookWidth) is { Full: 30, Within: 29 }, "planted: a playbook wrapped at 120 has its full lines of text 111 to 120 long, its short heading line aside (P9-45)", HandWrap(Lines(120, "\n"), PlaybookWidth).ToString());
        Check(HandWrap(Lines(120, "\r\n"), PlaybookWidth) is { Full: 30, Within: 29 }, "planted: with Windows line endings the \\r is no character of a line (P9-45)", HandWrap(Lines(120, "\r\n"), PlaybookWidth).ToString());
        Check(HandWrap(Lines(80, "\n"), PlaybookWidth) is { Full: 30, Within: 0 }, "planted: a playbook wrapped at 80 has no full line 111 to 120 long (P9-45)", HandWrap(Lines(80, "\n"), PlaybookWidth).ToString());
        // P9-47: a + list item starts a block like - and *, so the text line above it is no full line.
        var plus = Lines(120, "\n").Replace("\n- **Next**", "\n+ a plus item\n- **Next**", StringComparison.Ordinal);
        Check(HandWrap(plus, PlaybookWidth) is { Full: 30, Within: 29 }, "planted: a + list item starts a block, so the line above it is no full line (P9-47)", HandWrap(plus, PlaybookWidth).ToString());
        var handWrapDoc = CommentAbove(self, "//", "static (int Full, int Within) HandWrap(");
        Check(handWrapDoc.Contains(HandWrapPhrase, StringComparison.Ordinal), "the HandWrap comment says " + HandWrapPhrase + " (P9-47)", handWrapDoc);
        // A Windows checkout ends each line with \r\n: the \r is no character of the line.
        var lines = paragraph.Replace("\r", "", StringComparison.Ordinal).TrimEnd('\n').Split('\n');
        var unwrapped = lines.Select((line, i) => (line, i)).Where(entry => entry.line.Length > PlaybookWidth || (entry.i + 1 < lines.Length && entry.line.Length + 1 + lines[entry.i + 1].TrimStart().Split(' ')[0].Length <= PlaybookWidth)).Select(entry => entry.i + ": " + entry.line.Length).ToArray();
        Check(lines.Length > 5 && unwrapped.Length == 0, "the playbook's slab edge paragraph is wrapped to " + PlaybookWidth + " characters, each line as full as the next word allows (P9-41)", string.Join(", ", unwrapped));
    }

    // P9-57: a seeded fuzz of IsDeclaration run by CI on the real rules, its counts in the check names. Each program
    // opens a class member whose body starts with labels (operators ending in = among them: ==(, !=(, +=(, >>>=(, so
    // their (...) is never read as a pattern's), then 0 to 3 leads (case labels with typed, positional and nested
    // patterns, anonymous methods, keyword blocks, lambdas, preprocessor lines, labels, statements), then a local
    // declaration (attributes, modifiers, generic, tuple, nullable, pointer and function pointer types, three body
    // forms) or a call the type rule must reject. The red commit ran these programs on main's rules, the fix on the
    // branch's: well-formed declarations are refused by neither (DottedKeywords aside, refused by main only). P9-59:
    // explicit interface members named by an accessor word (int I.set { get, void I.add(...)) and escaped names open
    // member bodies too, leads add bare and escaped keyword-named patterns, KeywordCases joins the leads like
    // DottedKeywords (refused by main only), and each dotted or keyword-named call must be rejected by NoType.
    static readonly string[] FuzzMembers =
    {
        "public static bool operator ==(C a, C b)", "public static bool operator !=(C a, C b)", "public static bool operator <=(C a, C b)", "public static bool operator >=(C a, C b)",
        "public static bool operator <(C a, C b)", "public static bool operator >(C a, C b)", "public void operator +=(C b)", "public void operator -=(C b)", "public void operator *=(C b)",
        "public void operator /=(C b)", "public void operator %=(C b)", "public void operator &=(C b)", "public void operator |=(C b)", "public void operator ^=(C b)", "public void operator <<=(int b)",
        "public void operator >>=(int b)", "public void operator >>>=(int b)", "public void operator checked +=(C b)", "public void operator ++()", "public static C operator +(C a, C b)",
        "public static C operator >>>(C a, int b)", "public static C operator checked -(C a, C b)", "public static bool operator true(C a)", "public static C operator ++(C a)", "public static C operator !(C a)",
        "public static implicit operator int(C a)", "public static explicit operator checked C(int a)", "static void Caller(int k)", "public C(int k) : base(k)", "~C()",
        "public int P\n    {\n        get", "public int this[int i] { set", "public int Q { private init", "public event Action E { add", "public event Action F { [A] remove",
        "int I.set { get", "void I.add(int v)", "event Action I.remove { add", "int I.get\n    {\n        set", "int IFoo<T>.init { get", "event Action global::I.add { remove", "void I.remove()",
        "int @set { get", "int I.@get { set",
    };
    static readonly string[] FuzzLabels = { "done:", "again:", "L1:", "_x:", "done: again:" };
    static readonly string[] FuzzLeads =
    {
        "switch (k)\n        {\n            case 1:", "switch (k) { case 1: case 2:", "switch (k) { default:", "switch (k) { case Kind.A when k > 0:", "switch (k) { case Point(1, 2) { A: 1 }:",
        "switch (k) { case (1, 2) { A: 1 }:", "switch (k) { case { A: 1 } p when p.B:", "switch (k) { case Point { A: 1 } p when p.B:", "switch (k) { case (Point { A: 1 }, 1):",
        "switch (k) { case { A: { B: 1 } } p:", "switch (k) { case int n when n switch { 1 => true, _ => false }:", "switch (k) { case 1: break; }",
        "if (k > 0)\n        {", "if (x is (1, 2)) {", "if (o is { A: 1 }) {", "if (a) { } else {", "if (a) { k--; }\n        next:", "checked { }\n        next:",
        "Run(delegate\n        {", "Run(delegate (int a) {", "Run(checked(delegate {", "Run(new { A = 1 }, delegate {", "Run(() => {", "Run(async x => {", "Run(delegate { });",
        "checked\n        {", "unchecked {", "unsafe {", "fixed (int* p = &k) {", "lock (o) {", "using (var d = D()) {", "try {", "try { } finally {", "try { } catch (E e) when (e is X) {",
        "do {", "while (k > 0) {", "for (var i = 0; i < k; i++) {", "foreach (var (a, b) in xs) {", "{", "{ { } }\n        inner:",
        "#if DEBUG", "#region Helpers (slab edge)", "#pragma warning disable CS0168", "again:", "L2: L3:",
        "k--;", "var o = new { A = 1 };", "var p = new Point { A = 1 };", "y = x is Point { A: 1 };", "int[] a = { 1, 2 };", "y = x is Outer.set { A: 1 };",
        "y = x is get { A: 1 };", "if (x is not @set { A: 1 }) {", "Run(x is or { A: 1 }, delegate {", "switch (k) { case 1: checked {", "switch (k) { case 1: unsafe {", "if (a) { } else checked {",
    };
    // P9-57: case labels whose typed pattern's dotted type name ends in a keyword; main refused a declaration after it.
    static readonly string[] DottedKeywords =
    {
        "switch (k) { case Outer.set { A: 1 }:", "switch (k) { case global::Outer.get { A: 1 } p when p.B:", "switch (k) { case not Outer.init { A: 1 }:", "switch (k) { case (Outer.add { A: 1 }, 1):",
        "switch (k) { case Outer<int>.remove { A: 1 }:", "switch (k) { case Outer.set(1, 2) { A: 1 }:", "switch (k) { case Outer . var { A: 1 } or Outer.get { B: 2 }:",
    };
    static readonly string[] FuzzTypes = { "List<int>", "int[]", "(int A, int B)", "int?", "Dictionary<string, int>", "delegate*<int, int>", "void", "int", "Outer.Inner", "Outer<int>.Inner?", "global::System.Int32", "int[,]", "int*", "(int, int)[]", "List<(int A, int B)>" };
    static readonly string[] FuzzModifiers = { "", "", "static ", "async ", "unsafe ", "static async " };
    static readonly string[] FuzzAttributes = { "", "", "[Pure] ", "[A, B] ", "[A][B] " };
    static readonly string[] FuzzCalls =
    {
        "y = x is Point { A: List<int> z.Twice(int x) => 1 };", "y = x is { A: { B: List<int> z.Twice(int x) => 1 } };", "y = x is Point(1, 2) { A: List<int> z.Twice(int x) => 1 };",
        "y = x is (1, 2) { A: List<int> z.Twice(int x) => 1 };", "var y = c ? a : List<int> x.Twice(int x) => 1;", "Use(a: List<int> x.Twice(int x) => 1);", "var y = x >> y.Twice(int x) => 1;",
        "Use(a, b) x.Twice(int x) => 1;", "var y = new int[] x.Twice(int x) => 1;", "y = x is not Outer.Point<int> { A: List<int> z.Twice(int x) => 1 };",
        "y = x is (Point { A: List<int> z.Twice(int x) => 1 }, 1);", "var y = (T) x.Twice(int x) => 1;", "var y = Twice(int x);", "Use(Twice(int x));",
    };
    static readonly string[] DottedCalls =
    {
        "y = x is Outer.set { A: List<int> z.Twice(int x) => 1 };", "y = x is Outer.get { A: List<int> z.Twice(int x) => 1 };", "y = x is global::init { A: List<int> z.Twice(int x) => 1 };",
        "y = x is not Outer.Inner.add { A: List<int> z.Twice(int x) => 1 };", "y = x is Outer<int>.remove { A: List<int> z.Twice(int x) => 1 };", "y = x is (Outer.set { A: List<int> z.Twice(int x) => 1 }, 1);",
        "y = x is { A: Outer.get { B: List<int> z.Twice(int x) => 1 } };", "y = x is Outer.set(1, 2) { A: List<int> z.Twice(int x) => 1 };", "y = x is Outer . var { B: int? z.Twice(int x) => 1 };",
    };
    // P9-59: case labels whose typed pattern's type name is escaped (@get, Outer.@set) or a bare keyword after the
    // pattern's lead (case get {, case not set {); main refused a declaration after each.
    static readonly string[] KeywordCases =
    {
        "switch (k) { case @get { A: 1 }:", "switch (k) { case Outer.@set { A: 1 }:", "switch (k) { case get { A: 1 }:", "switch (k) { case not set { A: 1 } p when p.B:",
        "switch (k) { case int or init { A: 1 }:", "switch (k) { case (@add { A: 1 }, 1):", "switch (k) { case global::@remove { A: 1 }:", "switch (k) { case @set(1, 2) { A: 1 }:",
        "switch (k) { case A and @var { B: 2 } or remove { C: 3 }:",
    };
    // P9-59: calls in typed patterns whose type name is escaped, or a bare keyword after is, and, or, not or case.
    static readonly string[] KeywordCalls =
    {
        "y = x is Outer.@set { A: List<int> z.Twice(int x) => 1 };", "y = x is @get { A: List<int> z.Twice(int x) => 1 };", "y = x is get { A: List<int> z.Twice(int x) => 1 };",
        "y = x is not set { A: List<int> z.Twice(int x) => 1 };", "y = x is int or init { A: List<int> z.Twice(int x) => 1 };", "y = x is A and add { A: List<int> z.Twice(int x) => 1 };",
        "y = x is not @remove { A: List<int> z.Twice(int x) => 1 };", "y = x is global::@init { A: List<int> z.Twice(int x) => 1 };", "y = x is @Outer.@get { A: List<int> z.Twice(int x) => 1 };",
        "y = x is (@add { A: List<int> z.Twice(int x) => 1 }, 1);", "y = x is { A: @set { B: List<int> z.Twice(int x) => 1 } };", "y = x is Outer<int>.@remove { A: List<int> z.Twice(int x) => 1 };",
        "y = x is @set(1, 2) { A: List<int> z.Twice(int x) => 1 };", "y = x is get(1, 2) { A: List<int> z.Twice(int x) => 1 };", "y = x is @var { B: int? z.Twice(int x) => 1 };",
    };
    // P9-61: calls in typed patterns whose type name is an accessor word after a ( or a pattern's :.
    static readonly string[] AccessorCalls =
    {
        "y = x is (get { A: List<int> z.Twice(int x) => 1 }, 1);",
        "y = x is { A: get { B: List<int> z.Twice(int x) => 1 } };",
        "y = x is (set(1, 2) { A: List<int> z.Twice(int x) => 1 }, 1);",
        "y = x is not (add { A: List<int> z.Twice(int x) => 1 });",
        "y = x is { A: 1, B: init { C: List<int> z.Twice(int x) => 1 } };",
        "y = x is { A: remove { B: int? z.Twice(int x) => 1 } };",
        "y = x is ((get { A: List<int> z.Twice(int x) => 1 }), 1);",
        "y = x is { A: { B: set { C: List<int> z.Twice(int x) => 1 } } };",
    };
    // P9-61: case labels holding such a pattern; main refused a declaration after each.
    static readonly string[] AccessorCases =
    {
        "switch (k) { case (get { A: 1 }, 1):", "switch (k) { case { A: set { B: 1 } } p when p.B:",
        "switch (k) { case not (add { A: 1 }):", "switch (k) { case (init(1, 2) { A: 1 }, 1):",
        "switch (k) { case { A: 1, B: remove { C: 2 } }:", "switch (k) { case { A: get { B: 1 } }:",
    };
    // P9-61: anonymous methods after a ( or a conditional's : (inside a switch expression's braces, which PatternBrace
    // takes for a pattern's, so that : is read as a pattern's): their { opens a block, delegate being no accessor word.
    static readonly string[] ConditionalLeads =
    {
        "y = k switch { 1 => c ? a : delegate {", "y = k switch { 1 => c ? a : delegate (int v) {",
        "y = k switch { 1 => c ? a : checked(delegate {", "Run((delegate {", "Use(a: delegate {",
        "y = x is { A: 1 } ? a : delegate {",
    };
    // P9-61: members named and, or or not, whose { follows a pattern's lead word (PatternLead takes that property's {
    // for a pattern's), while the accessor's { still opens a block, the character before it being {, never a ( or a
    // pattern's :; and member bodies opened by escaped labels.
    static readonly string[] AccessorMembers =
    {
        "int not { get {", "int and { set {", "int or\n    {\n        get\n        {", "int not { init {",
        "event Action or { add {", "int and { private get {", "int not { [A] get {", "int I.not { get {",
        "public int and { get; set; }\n    int or { get {",
    };
    static readonly string[] EscapedLabels =
    {
        "@done:", "@done: again:", "done: @again:", "@_x:", "switch (k) { case 1: @L1:",
        "if (a) { k--; }\n        @next:",
    };
    // P9-61: explicit interface names with an escaped part or global:: before the member's name (empty: none).
    static readonly string[] EscapedQualifiers =
    {
        "", "@I.", "@I<T>.", "Outer.@I.", "@Outer.@I.", "@I . ", "global::I.", "global::@I.", "global :: I . ",
        "global::Outer.I<T>.",
    };
    // P9-63: calls in typed patterns whose type name is a BlockWords word other than delegate, checked, unchecked or
    // new after a ( or a pattern's : (contextual keywords async, await, when, scoped, yield, partial).
    static readonly string[] ContextualCalls =
    {
        "y = x is (async { A: List<int> z.Twice(int x) => 1 }, 1);",
        "y = x is { A: await { B: List<int> z.Twice(int x) => 1 } };",
        "y = x is { A: when { B: List<int> z.Twice(int x) => 1 } };",
        "y = x is (scoped { A: List<int> z.Twice(int x) => 1 }, 1);",
        "y = x is not (async(1, 2) { A: List<int> z.Twice(int x) => 1 });",
        "y = x is { A: 1, B: scoped { C: int? z.Twice(int x) => 1 } };",
        "y = x is ((await { A: List<int> z.Twice(int x) => 1 }), 1);",
        "y = x is { A: { B: when { C: List<int> z.Twice(int x) => 1 } } };",
        "y = x is (yield { A: List<int> z.Twice(int x) => 1 }, 1);",
        "y = x is { A: partial { B: List<int> z.Twice(int x) => 1 } };",
    };
    // P9-63: case labels holding such a pattern; main refused a declaration after each whose pattern stands in a (
    // (a pattern nested in a property pattern is stepped over whole with its enclosing one, by main too).
    static readonly string[] ContextualCases =
    {
        "switch (k) { case (async { A: 1 }, 1):", "switch (k) { case { A: await { B: 1 } } p when p.B:",
        "switch (k) { case not (when { A: 1 }):", "switch (k) { case (scoped(1, 2) { A: 1 }, 1):",
        "switch (k) { case { A: 1, B: yield { C: 2 } }:", "switch (k) { case { A: partial { B: 1 } }:",
    };
    // P9-63: delegate, checked, unchecked and new after a ( or a conditional's : (inside a switch expression's braces,
    // read as a pattern's :) still open a block or an initializer: a label in it stays a label.
    static readonly string[] OpenerLeads =
    {
        "y = k switch { 1 => c ? a : checked {", "y = k switch { 1 => c ? a : unchecked {",
        "y = k switch { 1 => c ? a : new {", "y = k switch { 1 => c ? a : delegate {", "Run((checked {",
        "Run((unchecked {", "Run((new {", "Run((delegate {",
        // P9-65: real anonymous-method leads, a label standing in each block: an async delegate as an argument and
        // a delegate in an anonymous object after a conditional's :.
        "Run(async delegate {", "Run(async delegate (int a) {", "y = c ? a : new { F = delegate {",
        "y = k switch { 1 => c ? a : new { F = delegate {",
    };
    // P9-65: statement blocks after a case label: each { opens a block, so a label in it is a label.
    static readonly string[] CaseBlocks =
    {
        "switch (k) { case 1: try {", "switch (k) { default: try {", "switch (k) { case { A: 1 }: try {",
        "switch (k) { case (1, 2): try { } finally {", "switch (k) { case 1: lock (o) {", "switch (k) { case 1: {",
    };
    // P9-65: escaped return type names spelled as NotTypes words (TypeEnds' word branch): an escaped word is a
    // verbatim identifier, never a keyword.
    static readonly string[] EscapedWordTypes = { "@var", "@new", "@return", "@await", "@is", "@ref", "@default" };
    // P9-65: escaped words before a return type (TypeStandsAfter): each is a name, never a statement word or a
    // modifier, so it reads as Foo int? Twice( does.
    static readonly string[] EscapedLeadWords = { "@public", "@new", "@ref", "@return", "@await" };
    // P9-65: calls after a tuple-looking (...) whose name is an escaped modifier: @public(a, b) is a call, as
    // Use(a, b) is (TupleType); the type rule rejects each.
    static readonly string[] EscapedModifierCalls =
    {
        "@public(a, b) x.Twice(int x) => 1;", "@static(a, b) x.Twice(int x) => 1;", "@new(a, b) x.Twice(int x) => 1;",
        "@async(a, b) x.Twice(int x) => 1;", "y = @readonly(a, b) x.Twice(int x) => 1;",
        "@ref (a, b) x.Twice(int x) => 1;",
    };
    // P9-63: escaped return type names before a ?, type arguments, a rank specifier or a pointer's *
    // (NameStandsAsType).
    static readonly string[] EscapedTypes =
    {
        "@Foo?", "@Outer.Inner?", "@Foo<int>", "@Foo[]", "@Foo*", "Outer.@Inner?", "@Outer<int>.Inner[]", "@Foo",
        "global::@Foo?",
    };
    // P9-63: calls after a conditional's ? whose condition or qualifier is escaped; the type rule rejects each.
    static readonly string[] EscapedCalls =
    {
        "var y = @c ? a.Twice(int x) => 1;", "var y = @c ? @a.Twice(int x) => 1;",
        "return @c ? @Outer.a.Twice(int x) => 1;",
        "Use(@a < b, @c > x.Twice(int x) => 1);", "y = x is { A: @c ? a.Twice(int x) => 1 };",
    };
    // P9-67, P9-69: calls after a conditional's ? whose condition ends in a declaration pattern (x is Foo f ?): the
    // name after is, and, or, not or case is the pattern's type, so f is no type and the type rule rejects each.
    static readonly string[] PatternCalls =
    {
        "y = x is @var f ? f.Twice(int x) => 1;", "y = x is @new f ? f.Twice(int x) => 1;",
        "return x is @var f ? f.Twice(int x) => 1;", "y = x is Foo f ? f.Twice(int x) => 1;",
        "y = x is int f ? f.Twice(int x) => 1;", "y = x is Foo<int> f ? f.Twice(int x) => 1;",
        "y = x is Foo[] f ? f.Twice(int x) => 1;", "y = x is Outer.Foo f ? f.Twice(int x) => 1;",
        "y = x is global::Foo f ? f.Twice(int x) => 1;", "y = x is Outer<int>.Foo f ? f.Twice(int x) => 1;",
        "y = x is A and Foo f ? f.Twice(int x) => 1;", "y = x is A or int f ? f.Twice(int x) => 1;",
        "y = x is not null and @Foo f ? f.Twice(int x) => 1;", "y = x is Foo @f ? @f.Twice(int x) => 1;",
        "y = x is @Outer.@Foo f ? f.Twice(int x) => 1;", "return x is string f ? f.Twice(int x) => 1;",
    };
    // P9-69: statements holding a declaration pattern, ending where a statement starts.
    static readonly string[] PatternLeads =
    {
        "y = x is Foo f;", "switch (k) { case int f:", "switch (k) { case Foo f when f.A:", "if (x is not Foo f) {",
        "y = x is A or Foo f ? 1 : 2;", "switch (k) { case Outer.Foo f:", "if (x is @var f && f > 0) {",
        "y = o is int f ? f : 0;",
    };
    // P9-71: calls after a conditional's ? whose condition ends in a nullable array type's, a property pattern's or a
    // list pattern's designation (x is int?[] f ?, x is Foo { } f ?, x is [1, 2] f ?); the type rule rejects each.
    static readonly string[] ShapedCalls =
    {
        "y = x is int?[] f ? f.Twice(int x) => 1;", "y = x is Foo { } f ? f.Twice(int x) => 1;",
        "y = x is { } f ? f.Twice(int x) => 1;", "y = x is [] f ? f.Twice(int x) => 1;",
        "y = x is [1, 2] f ? f.Twice(int x) => 1;", "y = x is Foo { A: 1 } f ? f.Twice(int x) => 1;",
        "y = x is { A: { B: 1 } } f ? f.Twice(int x) => 1;", "y = x is [[1], { A: 1 }] f ? f.Twice(int x) => 1;",
        "return x is int?[,][] f ? f.Twice(int x) => 1;", "y = x is A and [1, .. var r] f ? f.Twice(int x) => 1;",
        "y = x is Point(1, 2) { } f ? f.Twice(int x) => 1;", "return x is List<int>?[] f ? f.Twice(int x) => 1;",
        "y = x is not null and { } f ? f.Twice(int x) => 1;", "y = x is Outer.Foo?[] f ? f.Twice(int x) => 1;",
    };
    // P9-71: statements holding such a pattern, or ending in a block's }, ending where a statement starts.
    static readonly string[] ShapedLeads =
    {
        "y = x is { } f;", "if (x is [1, 2] f) {", "switch (k) { case int?[] f:", "y = x is Foo { A: 1 } f;",
        "switch (k) { case [] f when f.A:", "if (a) { }", "try { } finally { }", "{ }", "if (x is { } f) { }",
        "y = k switch { 1 => 2, _ => 3 };", "Run(() => { });",
    };
    // P9-73: calls after a conditional's ? that follows a property pattern's } (no designation) or a parenthesised
    // or positional pattern's ) (no tuple type: no comma, or a comma tuple whose ( follows is or a name, P9-75: x is
    // (1, 2) ?, x is Point(1, 2) ?, TupleType asking a modifier or a Boundary there); the type rule rejects each.
    static readonly string[] BraceParenCalls =
    {
        "y = x is { } ? a.Twice(int x) => 1;", "return x is { } ? a.Twice(int x) => 1;",
        "y = x is { } ? Twice(int x) => 1;", "y = x is Foo { A: 1 } ? a.Twice(int x) => 1;",
        "y = x is not null and { } ? a.Twice(int x) => 1;", "y = x is Point(1, 2) { } ? a.Twice(int x) => 1;",
        "y = x is { A: { B: 1 } } ? a.Twice(int x) => 1;", "y = x is (Foo f) ? f.Twice(int x) => 1;",
        "return x is (Foo f) ? f.Twice(int x) => 1;", "y = x is (Foo) ? a.Twice(int x) => 1;",
        "y = x is (A or B) ? a.Twice(int x) => 1;", "y = x is ((Foo f)) ? f.Twice(int x) => 1;",
        "y = x is (1, 2) ? a.Twice(int x) => 1;", "y = x is (Foo f, Bar g) ? f.Twice(int x) => 1;",
        "y = x is Point(1, 2) ? a.Twice(int x) => 1;", "y = x is not (Foo) ? Twice(int x) => 1;",
    };
    // P9-73: properties named and, or or not whose accessors hold no ;, so the look back from their last } reaches
    // their { (the P9-73 known limit).
    static readonly string[] BracePatternMembers =
    {
        "event Action or { add { } remove { } }", "event Action and { add { } remove { } }", "int not { set { } }",
    };
    // P9-73: nullable tuple return types (and a bare and a nullable name) for the P9-73 declaration run.
    static readonly string[] NullableTupleTypes =
    {
        "(int, int)?", "(int A, int B)?", "((int, int), int)?", "(int, int)?[]", "List<(int, int)?>", "Foo?", "int?",
    };
    // P9-75: calls after a conditional's ? that follows a list pattern's ] or a type pattern's > or rank specifier
    // (x is [1, 2] ?, x is Foo<int> ?, x is int[] ?), or an index's ] (a[0] ?): the type rule rejects each.
    static readonly string[] ListCalls =
    {
        "y = x is [1, 2] ? a.Twice(int x) => 1;", "return x is [1, 2] ? a.Twice(int x) => 1;",
        "y = x is [] ? a.Twice(int x) => 1;", "y = x is [_, .. var r] ? r.Twice(int x) => 1;",
        "y = x is not [] ? Twice(int x) => 1;", "y = x is A or [1] ? a.Twice(int x) => 1;",
        "y = x is [[1], [2]] ? a.Twice(int x) => 1;", "y = x is [1, { A: 1 }] ? a.Twice(int x) => 1;",
        "y = x is not null and [1] ? a.Twice(int x) => 1;", "y = x is Foo<int> ? a.Twice(int x) => 1;",
        "return x is List<int> ? a.Twice(int x) => 1;", "y = x is Dictionary<string, int> ? a.Twice(int x) => 1;",
        "y = x is Outer<int>.Inner<T> ? a.Twice(int x) => 1;", "y = x is not Foo<int> ? Twice(int x) => 1;",
        "y = x is A and List<int> ? a.Twice(int x) => 1;", "y = x is global::Foo<int> ? a.Twice(int x) => 1;",
        "y = x is @Foo<int> ? a.Twice(int x) => 1;", "y = x is Foo<int> or Bar<int> ? a.Twice(int x) => 1;",
        "y = x is Foo<int>[] ? a.Twice(int x) => 1;", "y = x is int[] ? a.Twice(int x) => 1;",
        "y = x is int?[] ? a.Twice(int x) => 1;", "y = x is (int, int)[] ? a.Twice(int x) => 1;",
        "y = a[0] ? b.Twice(int x) => 1;", "y = x is { A: [1] ? b.Twice(int x) => 1 };",
    };
    // P9-75: statements holding a list or a generic type pattern, ending where a statement starts.
    static readonly string[] ListLeads =
    {
        "y = x is [1, 2];", "if (x is [] or [1]) {", "y = x is Foo<int>;", "switch (k) { case [1, ..]:",
        "y = x is List<int> ? 1 : 2;", "y = x is [1] ? 1 : 2;", "if (x is int[] a) {", "y = a[0] ? b : c;",
    };
    // P9-75: nullable return types whose ? follows a > or a ] (asked of the type rule now) and a nullable name.
    static readonly string[] ClosedNullableTypes =
    {
        "List<int>?", "int[]?", "Foo<int>[]?", "int?[]?", "Dictionary<string, int>?", "Outer<int>.Inner<T>?",
        "int[,]?", "(int, int)[]?", "List<int>?[]", "delegate*<int, int>[]?", "Foo?",
    };
    // P9-77: modifier leads for the P9-77 declaration run and plants: ref readonly and the contextual modifiers.
    static readonly string[] ModifierLeads =
    {
        "", "ref readonly ", "static ref readonly ", "scoped ref ", "scoped ", "required ", "file ",
        "unsafe ref readonly ", "new ref readonly ", "public ref ",
    };
    // P9-77: calls after a ? that follows a ? (a ?? operator, or a conditional after is int?).
    static readonly string[] MarkCalls =
    {
        "y = a ?? b.Twice(int x) => 1;", "y = a ?? Twice(int x) => 1;", "return a ?? b.Twice(int x) => 1;",
        "y = a?.b ?? c.Twice(int x) => 1;", "y = x is int? ? a.Twice(int x) => 1;",
        "y = x is int? ? Twice(int x) => 1;",
    };

    static string FuzzPick(Random random, string[] pool) => pool[random.Next(pool.Length)];

    // P9-61: the member, label and lead pools a fuzz run's programs are drawn from.
    record struct FuzzPools(string[] Members, string[] Labels, string[] Leads);

    // The member, its labels and 0 to 3 leads (one from dotted when given), each ending where a statement starts.
    // P9-61: drawn from pools when given (the P9-57 and P9-59 runs keep the original pools).
    static string FuzzPrefix(Random random, string[]? dotted, bool call, FuzzPools? pools = null)
    {
        var (members, labels, leadPool) = pools ?? new FuzzPools(FuzzMembers, FuzzLabels, FuzzLeads);
        var text = new System.Text.StringBuilder("class C\n{\n    " + FuzzPick(random, members) + "\n    {\n        "
            + FuzzPick(random, labels) + "\n        ");
        if (call) text.Append("var y = Twice(int x);\n        ");
        var leads = Enumerable.Range(0, random.Next(4)).Select(_ => FuzzPick(random, leadPool)).ToList();
        if (dotted is not null) leads.Insert(random.Next(leads.Count + 1), FuzzPick(random, dotted));
        foreach (var lead in leads) text.Append(lead).Append("\n            ");
        return text.ToString();
    }

    static void LabelFuzz()
    {
        const int Seed = 5707;
        var random = new Random(Seed);
        // P9-77: modifiers, when given, replace FuzzModifiers (one draw either way, so the stream is unchanged).
        (int Count, List<string> Missed) Declarations(int count, string[]? dotted, FuzzPools? pools = null,
            string[]? qualifiers = null, string[]? types = null, string[]? modifiers = null)
        {
            var missed = new List<string>();
            for (var n = 0; n < count; n++)
            {
                var generic = random.Next(3) == 0;
                var signature = generic ? "Twice<T>(int x)" : "Twice(int x)";
                var bodies = generic ? new[] { " {\n        return x * 2;\n    }\n", " => x * 2;\n", "\n        {\n            return x;\n        }\n", " where T : struct {\n    }\n", "\n        where T : struct\n        {\n        }\n" }
                    : new[] { " {\n        return x * 2;\n    }\n", " => x * 2;\n", "\n        {\n            return x;\n        }\n" };
                var planted = FuzzPrefix(random, dotted, random.Next(2) == 0, pools) + FuzzPick(random, FuzzAttributes)
                    + FuzzPick(random, modifiers ?? FuzzModifiers) + FuzzPick(random, types ?? FuzzTypes) + " "
                    + (qualifiers is null ? "" : FuzzPick(random, qualifiers)) + signature + FuzzPick(random, bodies);
                var at = planted.LastIndexOf(signature, StringComparison.Ordinal);
                var why = Rejection(planted, at, signature.Length);
                var member = Method(planted, signature);
                if (why is not null || member != planted[at..].TrimEnd('\n')) missed.Add("rejected by " + (why ?? "nothing") + ", Method " + member.Length + " chars: " + planted.Replace("\n", " "));
            }
            return (count, missed);
        }
        // P9-59: with a rule given, a call rejected by any other rule (or taken) is missed too.
        (int Count, List<string> Missed) Calls(int count, string[] pool, string? rule = null, FuzzPools? pools = null)
        {
            var missed = new List<string>();
            for (var n = 0; n < count; n++)
            {
                var planted = FuzzPrefix(random, null, false, pools) + FuzzPick(random, pool) + "\n        }\n";
                var at = planted.LastIndexOf("Twice(int x)", StringComparison.Ordinal);
                var why = Rejection(planted, at, "Twice(int x)".Length);
                if (rule is null ? why is null : why != rule) missed.Add("rejected by " + (why ?? "nothing") + ": " + planted.Replace("\n", " "));
            }
            return (count, missed);
        }
        string Shown(List<string> missed) => string.Join(" || ", missed.Take(3));
        var members = Declarations(4000, null);
        Check(members.Missed.Count == 0, "fuzz (P9-57, P9-59, seed " + Seed + "): " + members.Count + " local declarations after label-first member bodies (operators ==(, +=(, >>>=(, explicit interface members I.set, I.add, I.remove among them) and leads, " + members.Missed.Count + " refused or misread", Shown(members.Missed));
        var dottedDeclarations = Declarations(1500, DottedKeywords);
        Check(dottedDeclarations.Missed.Count == 0, "fuzz (P9-57, seed " + Seed + "): " + dottedDeclarations.Count + " local declarations with a dotted keyword-named case pattern among the leads, " + dottedDeclarations.Missed.Count + " refused or misread", Shown(dottedDeclarations.Missed));
        var calls = Calls(2000, FuzzCalls);
        Check(calls.Missed.Count == 0, "fuzz (P9-57, seed " + Seed + "): " + calls.Count + " calls after label-first member bodies and leads, " + calls.Missed.Count + " taken as declarations", Shown(calls.Missed));
        var dottedCalls = Calls(1500, DottedCalls, NoType);
        Check(dottedCalls.Missed.Count == 0, "fuzz (P9-57, P9-59, seed " + Seed + "): " + dottedCalls.Count + " calls in dotted keyword-named typed patterns after label-first member bodies and leads, " + dottedCalls.Missed.Count + " not rejected by " + NoType, Shown(dottedCalls.Missed));
        var keywordDeclarations = Declarations(2000, KeywordCases);
        Check(keywordDeclarations.Missed.Count == 0, "fuzz (P9-59, seed " + Seed + "): " + keywordDeclarations.Count + " local declarations with an escaped or lead-following keyword-named case pattern among the leads, " + keywordDeclarations.Missed.Count + " refused or misread", Shown(keywordDeclarations.Missed));
        var keywordCalls = Calls(2000, KeywordCalls, NoType);
        Check(keywordCalls.Missed.Count == 0, "fuzz (P9-59, seed " + Seed + "): " + keywordCalls.Count + " calls in escaped or lead-following keyword-named typed patterns after label-first member bodies and leads, " + keywordCalls.Missed.Count + " not rejected by " + NoType, Shown(keywordCalls.Missed));
        // P9-61: the same random stream continues, so the runs above keep their programs. Members add properties
        // named and, or and not, labels and leads add escaped labels, leads add anonymous methods after a ( or a
        // conditional's :; the accessor-word case patterns and escaped or global:: interface names join like
        // KeywordCases (refused by main only); calls in accessor-word patterns must be rejected by NoType.
        var properties = AccessorMembers.Select(member => member.TrimEnd('{').TrimEnd());
        var wide = new FuzzPools(FuzzMembers.Concat(properties).ToArray(), FuzzLabels.Concat(EscapedLabels).ToArray(),
            FuzzLeads.Concat(ConditionalLeads).Concat(EscapedLabels).ToArray());
        string Named(string runs, (int Count, List<string> Missed) run, string what) =>
            "fuzz (" + runs + ", seed " + Seed + "): " + run.Count + " " + what + ", " + run.Missed.Count;
        var wideDeclarations = Declarations(3000, null, wide);
        Check(wideDeclarations.Missed.Count == 0, Named("P9-61", wideDeclarations, "local declarations after properties"
            + " named and, or, not, escaped labels and anonymous methods after a conditional's :")
            + " refused or misread",
            Shown(wideDeclarations.Missed));
        var accessorDeclarations = Declarations(2000, AccessorCases, wide);
        Check(accessorDeclarations.Missed.Count == 0, Named("P9-61", accessorDeclarations, "local declarations with an"
            + " accessor-word case pattern after a ( or a pattern's : among the leads") + " refused or misread",
            Shown(accessorDeclarations.Missed));
        var qualifiedDeclarations = Declarations(2000, null, wide, EscapedQualifiers);
        Check(qualifiedDeclarations.Missed.Count == 0, Named("P9-61", qualifiedDeclarations, "local declarations, most"
            + " named with an escaped or global:: interface name (int @I.Twice)") + " refused or misread",
            Shown(qualifiedDeclarations.Missed));
        var accessorCalls = Calls(2000, AccessorCalls, NoType, wide);
        Check(accessorCalls.Missed.Count == 0, Named("P9-61", accessorCalls, "calls in accessor-word typed patterns"
            + " after a ( or a pattern's :") + " not rejected by " + NoType, Shown(accessorCalls.Missed));
        var wideCalls = Calls(2000, FuzzCalls.Concat(DottedCalls).Concat(KeywordCalls).ToArray(), null, wide);
        Check(wideCalls.Missed.Count == 0, Named("P9-61", wideCalls, "calls after the wider members, labels and leads")
            + " taken as declarations", Shown(wideCalls.Missed));
        // P9-63: the stream continues again. Leads add delegate, checked, unchecked and new blocks after a ( or a
        // conditional's : (accepted by main too); ContextualCases joins like AccessorCases and escaped return type
        // names (@Foo?, @Foo<int>, @Foo[]) replace the types (each refused by main only, but the bare @Foo, accepted by
        // main too); calls in contextual-keyword patterns and after an escaped conditional must be rejected by NoType.
        // P9-65: OpenerLeads grew (Run(async delegate {), so these runs draw other programs from the same stream.
        var opener = wide with { Leads = wide.Leads.Concat(OpenerLeads).ToArray() };
        var openerDeclarations = Declarations(3000, null, opener);
        Check(openerDeclarations.Missed.Count == 0, Named("P9-63", openerDeclarations, "local declarations after"
            + " delegate, checked, unchecked and new blocks after a ( or a conditional's :") + " refused or misread",
            Shown(openerDeclarations.Missed));
        var contextualDeclarations = Declarations(2000, ContextualCases, opener);
        Check(contextualDeclarations.Missed.Count == 0, Named("P9-63", contextualDeclarations, "local declarations"
            + " with a contextual-keyword case pattern after a ( or a pattern's : among the leads")
            + " refused or misread", Shown(contextualDeclarations.Missed));
        var escapedDeclarations = Declarations(2000, null, opener, null, EscapedTypes);
        Check(escapedDeclarations.Missed.Count == 0, Named("P9-63", escapedDeclarations, "local declarations with an"
            + " escaped return type name (@Foo?, @Outer.Inner?, @Foo<int>, @Foo[])") + " refused or misread",
            Shown(escapedDeclarations.Missed));
        var contextualCalls = Calls(2000, ContextualCalls, NoType, opener);
        Check(contextualCalls.Missed.Count == 0, Named("P9-63", contextualCalls, "calls in contextual-keyword typed"
            + " patterns after a ( or a pattern's :") + " not rejected by " + NoType, Shown(contextualCalls.Missed));
        var escapedCalls = Calls(2000, EscapedCalls, NoType, opener);
        Check(escapedCalls.Missed.Count == 0, Named("P9-63", escapedCalls, "calls after an escaped conditional or"
            + " escaped type arguments") + " not rejected by " + NoType, Shown(escapedCalls.Missed));
        // P9-65: the stream continues. Leads add statement blocks after a case label (case 1: try {, accepted by main
        // too); return types are escaped NotTypes words (@var, @new) or a type after an escaped word (@new int?),
        // each refused by main but those after @public; calls after an escaped modifier's (...) (@public(a, b)
        // x.Twice() must be rejected by NoType, and no call in the earlier pools may be taken.
        var cased = opener with { Leads = opener.Leads.Concat(CaseBlocks).ToArray() };
        var caseDeclarations = Declarations(3000, null, cased);
        Check(caseDeclarations.Missed.Count == 0, Named("P9-65", caseDeclarations, "local declarations after real"
            + " anonymous-method leads and statement blocks after a case label") + " refused or misread",
            Shown(caseDeclarations.Missed));
        // P9-67: the pool also draws a rank specifier after an escaped word (@new int[], as planted), so this run and
        // its counts draw other return types from the same stream (the number of draws is unchanged).
        var escapedReturns = EscapedWordTypes.Concat(EscapedLeadWords.Select(word => word + " int?"))
            .Concat(EscapedLeadWords.Select(word => word + " List<int>"))
            .Concat(EscapedLeadWords.Select(word => word + " int[]")).ToArray();
        var wordDeclarations = Declarations(2000, null, cased, null, escapedReturns);
        Check(wordDeclarations.Missed.Count == 0, Named("P9-65, P9-67", wordDeclarations, "local declarations with an"
            + " escaped NotTypes return type name (@var, @new) or a type after an escaped word (@new int?, @new int[])")
            + " refused or misread", Shown(wordDeclarations.Missed));
        var modifierCalls = Calls(2000, EscapedModifierCalls, NoType, cased);
        Check(modifierCalls.Missed.Count == 0, Named("P9-65", modifierCalls, "calls after an escaped modifier's"
            + " (...) (@public(a, b) x.Twice()") + " not rejected by " + NoType, Shown(modifierCalls.Missed));
        var casedCalls = Calls(2000, FuzzCalls.Concat(KeywordCalls).Concat(ContextualCalls).Concat(EscapedCalls)
            .ToArray(), null, cased);
        Check(casedCalls.Missed.Count == 0, Named("P9-65", casedCalls, "calls after the case-block leads")
            + " taken as declarations", Shown(casedCalls.Missed));
        // P9-69: the stream continues. Leads add declaration patterns (y = x is Foo f;, case int f:, accepted by main
        // too) before declarations of every return type, int? and a bare Foo among them; calls after a declaration
        // pattern's conditional (x is Foo f ? f.Twice(), x is @var f ?) must be rejected by NoType (main took most).
        var patterned = cased with { Leads = cased.Leads.Concat(PatternLeads).ToArray() };
        var patternDeclarations = Declarations(3000, PatternLeads, patterned, null, FuzzTypes.Append("Foo").ToArray());
        Check(patternDeclarations.Missed.Count == 0, Named("P9-69", patternDeclarations, "local declarations after"
            + " declaration patterns (y = x is Foo f;, case int f:)") + " refused or misread",
            Shown(patternDeclarations.Missed));
        var patternCalls = Calls(2000, PatternCalls, NoType, patterned);
        Check(patternCalls.Missed.Count == 0, Named("P9-69", patternCalls, "calls after a declaration pattern's"
            + " conditional (x is Foo f ? f.Twice(), x is @var f ?)") + " not rejected by " + NoType,
            Shown(patternCalls.Missed));
        // P9-71: the stream continues. Leads add nullable array, property and list declaration patterns and blocks
        // ending in a } (accepted by main too: on main's rules, red run 52078239343 (d0e55755), the 3000 declarations
        // below, 0 refused or misread) before declarations of every return type, Foo? and (int, int)? among
        // them (a type before the signature that asks what stands before a }); calls after such a pattern's
        // conditional (x is int?[] f ?, x is { } f ?, x is [1, 2] f ?) must be rejected by NoType (main took most).
        var shaped = patterned with { Leads = patterned.Leads.Concat(ShapedLeads).ToArray() };
        var shapedTypes = FuzzTypes.Concat(new[] { "Foo", "Foo?", "(int, int)?", "int?[]", "Foo[]" }).ToArray();
        var shapedDeclarations = Declarations(3000, ShapedLeads, shaped, null, shapedTypes);
        Check(shapedDeclarations.Missed.Count == 0, Named("P9-71", shapedDeclarations, "local declarations after"
            + " nullable array, property and list patterns and blocks ending in a } (y = x is { } f;, if (a) { })")
            + " refused or misread", Shown(shapedDeclarations.Missed));
        var shapedCalls = Calls(2000, ShapedCalls, NoType, shaped);
        Check(shapedCalls.Missed.Count == 0, Named("P9-71", shapedCalls, "calls after a nullable array, property or"
            + " list pattern's conditional (x is int?[] f ?, x is { } f ?, x is [1, 2] f ?)") + " not rejected by "
            + NoType, Shown(shapedCalls.Missed));
        var shapedOthers = Calls(2000, FuzzCalls.Concat(PatternCalls).Concat(EscapedCalls).ToArray(), null, shaped);
        Check(shapedOthers.Missed.Count == 0, Named("P9-71", shapedOthers, "earlier calls after the shaped leads")
            + " taken as declarations", Shown(shapedOthers.Missed));
        // P9-73: the stream continues. Return types add nullable tuples ((int, int)?, now asked of TupleType) after
        // the shaped leads (accepted by main too: red run 52126522021 (6f71dd24), on main's rules, 3000 declarations,
        // 0 refused or misread; the 2000 earlier calls, 0 taken); calls after a ? that follows a pattern's } or ) (x
        // is { } ?, x is (Foo f) ?) must be rejected by NoType (main took all 2000); no earlier call may be taken.
        var tupleDeclarations = Declarations(3000, ShapedLeads, shaped, null, NullableTupleTypes);
        Check(tupleDeclarations.Missed.Count == 0, Named("P9-73", tupleDeclarations, "local declarations of nullable"
            + " tuple and nullable name return types ((int, int)?, (int, int)?[]) after the shaped leads")
            + " refused or misread", Shown(tupleDeclarations.Missed));
        var braceCalls = Calls(2000, BraceParenCalls, NoType, shaped);
        Check(braceCalls.Missed.Count == 0, Named("P9-73", braceCalls, "calls after a ? that follows a pattern's } or )"
            + " (x is { } ?, x is (Foo f) ?)") + " not rejected by " + NoType, Shown(braceCalls.Missed));
        var braceOthers = Calls(2000, FuzzCalls.Concat(PatternCalls).Concat(ShapedCalls).Concat(EscapedCalls)
            .ToArray(), null, shaped);
        Check(braceOthers.Missed.Count == 0, Named("P9-73", braceOthers, "earlier calls after the shaped leads, the"
            + " shaped calls among them") + " taken as declarations", Shown(braceOthers.Missed));
        var listed = shaped with { Leads = shaped.Leads.Concat(ListLeads).ToArray() };
        // P9-75: the stream continues. Leads add list and generic type patterns (y = x is [1, 2];, y = x is Foo<int>;)
        // before declarations whose nullable return type closes at a > or a ] (List<int>?, int[]?, now asked of the
        // type rule); calls after a ? that follows a pattern's ] or > (x is [1, 2] ?, x is Foo<int> ?) must be rejected
        // by NoType; no earlier call may be taken. The declarations are accepted by main too: red run 52191682138
        // (9555ece4, main's rules) showed on core and core-windows only its first 10 FAIL lines (ListCalls plants,
        // rejected by nothing: GitHub's cap of 10 error annotations a step), so P9-77 probe run 52266086080 ran
        // 9555ece4 plus annotation-only Program.cs probe commits (cf6ceca3, then 2852e011, the run's head) with these
        // runs' lines annotated, its core job's lines read (the run ended cancelled: its macOS ifc-portable job was
        // cancelled): PASS 3000 declarations, 0 refused or misread; FAIL 2000 calls, 2000 not rejected by NoType; PASS
        // 2000 earlier calls, 0 taken as declarations.
        var listDeclarations = Declarations(3000, ListLeads, listed, null, ClosedNullableTypes);
        Check(listDeclarations.Missed.Count == 0, Named("P9-75", listDeclarations, "local declarations of nullable"
            + " return types closing at a > or a ] (List<int>?, int[]?) after list and generic type patterns")
            + " refused or misread", Shown(listDeclarations.Missed));
        var listCalls = Calls(2000, ListCalls, NoType, listed);
        Check(listCalls.Missed.Count == 0, Named("P9-75", listCalls, "calls after a ? that follows a pattern's ] or >"
            + " (x is [1, 2] ?, x is Foo<int> ?)") + " not rejected by " + NoType, Shown(listCalls.Missed));
        var listOthers = Calls(2000, FuzzCalls.Concat(PatternCalls).Concat(ShapedCalls).Concat(BraceParenCalls)
            .Concat(EscapedCalls).ToArray(), null, listed);
        Check(listOthers.Missed.Count == 0, Named("P9-75", listOthers, "earlier calls after the list leads, the brace"
            + " and paren calls among them") + " taken as declarations", Shown(listOthers.Missed));
        // P9-77: the stream continues. Modifier leads (ref readonly, scoped ref, required, file, from ModifierLeads in
        // place of FuzzModifiers) stand before the nullable return types of the P9-75 run; calls after a ? that follows
        // a ? (a ?? b, x is int? ?) must be rejected by NoType; no earlier call, the list calls among them, may be
        // taken. The red commit 2ab8b336, on main's rules: P9-77 probe run 52266090479 ran 2ab8b336 plus
        // annotation-only Program.cs probe commits (4ab54473, then 0f71f2e7, the run's head) with the fuzz lines
        // annotated, its core job's lines read: PASS 3000 declarations, 0 refused or misread; FAIL 2000 calls, 2000 not
        // rejected by NoType; PASS 2000 earlier calls, 0 taken as declarations; no other fuzz run failed there.
        var modifierDeclarations = Declarations(3000, ListLeads, listed, null, ClosedNullableTypes, ModifierLeads);
        Check(modifierDeclarations.Missed.Count == 0, Named("P9-77", modifierDeclarations, "local declarations of"
            + " nullable return types after ref readonly and contextual modifier leads (ref readonly List<int>?,"
            + " scoped ref Foo<int>[]?)") + " refused or misread", Shown(modifierDeclarations.Missed));
        var markCalls = Calls(2000, MarkCalls, NoType, listed);
        Check(markCalls.Missed.Count == 0, Named("P9-77", markCalls, "calls after a ? that follows a ? (a ?? b,"
            + " x is int? ?)") + " not rejected by " + NoType, Shown(markCalls.Missed));
        var markOthers = Calls(2000, FuzzCalls.Concat(PatternCalls).Concat(ShapedCalls).Concat(BraceParenCalls)
            .Concat(ListCalls).Concat(EscapedCalls).ToArray(), null, listed);
        Check(markOthers.Missed.Count == 0, Named("P9-77", markOthers, "earlier calls after the list leads, the list"
            + " calls among them") + " taken as declarations", Shown(markOthers.Missed));
    }

    // C# source without comments, with string and char literals emptied (P9-34): a check of the code is satisfied by
    // code only, never by a comment or a string naming a call.
    static string CodeOnly(string source)
    {
        var code = new System.Text.StringBuilder(source.Length);
        for (var i = 0; i < source.Length; i++)
        {
            var c = source[i];
            var next = i + 1 < source.Length ? source[i + 1] : '\0';
            if (c == '/' && next == '/')
            {
                while (i < source.Length && source[i] != '\n') i++;
                code.Append('\n');
                continue;
            }
            if (c == '/' && next == '*')
            {
                var close = source.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = close < 0 ? source.Length : close + 1;
                code.Append(' ');
                continue;
            }
            if (c is '"' or '\'')
            {
                var verbatim = c == '"' && ((i > 0 && source[i - 1] == '@') || (i > 1 && source[i - 2] == '@'));
                // P9-39: a raw string literal opens with three or more quotes and closes with as many; it may span lines
                // and hold braces and shorter runs of quotes. Emptied whole, like any other string.
                var run = 0;
                while (c == '"' && !verbatim && i + run < source.Length && source[i + run] == '"') run++;
                if (run >= 3)
                {
                    var close = source.IndexOf(new string('"', run), i + run, StringComparison.Ordinal);
                    i = close < 0 ? source.Length : close + run - 1;
                    code.Append("\"\"");
                    continue;
                }
                code.Append(c);
                for (i++; i < source.Length; i++)
                {
                    if (verbatim && source[i] == '"' && i + 1 < source.Length && source[i + 1] == '"') { i++; continue; }
                    if (!verbatim && source[i] == '\\') { i++; continue; }
                    if (source[i] == c || (!verbatim && source[i] == '\n')) break;
                }
                code.Append(c);
                continue;
            }
            code.Append(c);
        }
        return code.ToString();
    }

    // The code of one member, from its signature to its own end (P9-37: whatever modifiers the next member has): the
    // brace that closes its block body, braces counted, or the semicolon of an expression body (braces of a lambda
    // within it counted, not taken as its end); the rest of the text when it
    // has no end, empty when the signature is not found. Run on CodeOnly text, so no brace in a comment or string counts.
    static string Method(string code, string signature)
    {
        var start = code.IndexOf(signature, StringComparison.Ordinal);
        while (start >= 0 && !IsDeclaration(code, start, signature.Length)) start = code.IndexOf(signature, start + 1, StringComparison.Ordinal);
        if (start < 0) return "";
        var depth = 0;
        var expression = false;
        for (var i = start + signature.Length; i < code.Length; i++)
        {
            if (depth == 0 && code[i] == '=' && i + 1 < code.Length && code[i + 1] == '>') expression = true;
            if (code[i] == '{') depth++;
            else if (code[i] == '}' && --depth == 0 && !expression) return code[start..(i + 1)];
            else if (code[i] == ';' && depth == 0) return code[start..(i + 1)];
        }
        return code[start..];
    }

    // Words that can stand before a call but never end a return type or a modifier list.
    static readonly HashSet<string> NotTypes = new(StringComparer.Ordinal) { "return", "await", "new", "throw", "yield", "case", "in", "is", "as", "else", "when", "and", "or", "not", "goto", "do", "nameof", "typeof", "sizeof", "default", "checked", "unchecked", "lock", "using", "out", "ref", "params", "var" };

    // P9-51: the modifiers that may stand before a tuple return type; any other name before a tuple-looking ( makes it
    // a call's or a statement's argument list (Use(a, b), if (a, b), switch (a, b), base(a, b)).
    static readonly HashSet<string> Modifiers = new(StringComparer.Ordinal) { "public", "private", "protected", "internal", "static", "readonly", "unsafe", "async", "extern", "override", "virtual", "abstract", "sealed", "partial", "volatile", "required", "file", "new", "ref", "scoped" };

    // P9-39: the signature's text at start is a declaration, not a call: no longer name runs into it, a body follows it
    // ({, => or a where clause, P9-41: set off by any space, tab or newline), and a type or modifier stands before it
    // (a name other than a statement word, or a type's closing >, ], ? or ), but not the => of a lambda). P9-41: an
    // explicit interface implementation (int IFoo.Twice(int x)) is one too: the dotted-name walk steps back over the
    // interface's dotted name, each part a name (P9-43: with its type arguments, int IFoo<T>.Twice(int x)), and the
    // type or modifier must stand before that name. P9-45: the walk needs a name part before each dot, so a non-word
    // character other than a type-closing > where a name part should stand before a dot makes it a call (the ) of
    // Use(a).Twice(...), the ] of a[0].Twice(...), the ? of x?.Twice(...)); before the whole dotted name a type-closing
    // >, ], ? or ) is a type (int[] IFoo.Twice(...), int? IFoo.Twice(...), (int A, int B) IFoo.Twice(...)), and there
    // the type rule decides. A > is type-closing only when it closes type arguments opened by a < after a name (or
    // after delegate*, a function pointer), with no ;, {, } or = between them (List<List<int>> is a type): the > of x
    // >> y.Twice(...) or of Foo(a) > x.Twice(...) closes none, so either is a call by the type rule, as a.Twice(...)
    // after =, { or ( is. P9-47: nor does a > with a ) whose ( is not between it and the <, or a ( not after <, , or (
    // there (a call; a tuple's ( follows <, , or (): if (a < b) return c > x.Twice(...) and Use(a < b, Foo(c) >
    // x.Twice(...)) are calls. A ? after a name is type-closing only when that name, with its dots and its qualifiers'
    // type arguments, stands where a type can (at the start, after ;, {, }, ] or a name other than a statement word, or
    // after the modifier new or ref): var y = c ? a.Twice(...) is a call. P9-49: new or ref counts only where a
    // modifier can stand, so x = ref c ? a.Twice(...) and return ref c ? a.Twice(...) are calls; a > counts only when
    // the type it closes stands where a type can too, so Use(a < b, c > x.Twice(...)), with (c) or (c, d) for c, and if
    // (a < b && c > x.Twice(...)) are calls; a ) only when it closes a tuple (a comma directly within it) standing
    // where a type can, so the ) of the cast (T) x.Twice(...) makes a call; a ] only when it closes a rank specifier
    // ([] or [,]) or an attribute, so the ] of a[0] x.Twice(...) makes a call; a function pointer's type arguments may
    // follow its calling convention (delegate* unmanaged[Cdecl]<int, int>). P9-49 review: where a type can stand
    // includes after a preprocessor line and after a label's : (case 1:, default:, done:), never a conditional's :.
    // P9-51: nor a property pattern's : (y = x is { A: List<int> z.Twice(...) is a call); a tuple's ( after a name only
    // when that name is a modifier, so Use(a, b), if (a, b), switch (a, b) and base(a, b) before x.Twice(...) make
    // calls; a rank specifier or a pointer's * only when the type before it stands where a type can, so var y = new
    // int[] x.Twice(...) is a call and unsafe int* Twice(...) a declaration. P9-53: nor a typed property pattern's : (x
    // is Point { A: List<int> z.Twice(...) is a call) or a nested one's (x is { A: { B: ...). P9-57: nor one whose
    // dotted type name ends in a keyword (x is Outer.set { A: List<int> z.Twice(...) is a call). P9-59: nor one whose
    // type name is escaped (x is @get {) or a bare keyword after is, and, or, not or case (case not set {). P9-61: nor
    // one whose type name is an accessor word (get, set, init, add, remove) after a ( or a pattern's : (x is (get {, {
    // A: get {), where no accessor's block can open; an escaped label (@done:) is a label; the dotted-name walk steps
    // over an escaped part's @ and over :: (int @I.Twice(...), int global::I.Twice(...) are declarations). P9-63: nor
    // one whose type name is any other keyword but delegate, checked, unchecked or new there (x is (async {, { A: await
    // {); an escaped name before a ?, type arguments, a rank specifier or a * is a type (@Foo? Twice(...), @Foo<int>
    // Twice(...)). P9-65: an escaped word is a name wherever it stands: a return type (@var Twice(...), @new
    // Twice(...)), and before a type a name, never a statement word or a modifier (@new int? Twice(...) reads as Foo
    // int? Twice(...) does; @public(a, b) x.Twice(...) is a call, as Use(a, b) x.Twice(...) is). P9-69: nor a name
    // after a pattern's type, its designation (x is Foo f ? (f? read as a type before), x is @var f ?, x is int f ?
    // f.Twice(...) are calls). P9-71: so after a nullable array type, a property pattern or a list pattern (x is int?[]
    // f ?, x is { } f ?, x is [1, 2] f ?). P9-73: a ? after a ) only when TupleType takes it ((int, int)? Twice(...); x
    // is (Foo f) ? f.Twice(...) is a call), and never after a } (x is { } ? a.Twice(...) is a call). P9-75: a ? after a
    // > or ] only when the type rule takes it (List<int>? Twice(...), int[]? Twice(...); x is [1, 2] ? and x is
    // Foo<int> ? a.Twice(...) are calls). P9-77: never after a ? or a * (int?? and int*? are not C#; a ?? b.Twice(...)
    // and x is int? ? a.Twice(...) are calls). Like Method(), these rules assume CodeOnly text: a comment before the
    // name is not skipped. Rejection names the rule that rejects a call.
    // Known limits: a conditional's lone : ends the label scan (case c ? a : b: is the label b; when (c ? a : b):
    // refuses what follows); any lone name is a label (return:); a typed pattern after a comma ((1, Point { A:) reads
    // as a base list: a false acceptance of a call in it; a block in a when clause (F(delegate (int a) { })) ends
    // that scan, refusing what follows; event Action or { add { } remove { } } (so and, not) reads as a pattern,
    // refusing a typed member after it.
    static bool IsDeclaration(string code, int start, int length) => Rejection(code, start, length) is null;

    // P9-43: the rules IsDeclaration applies, named so a planted call can say which one rejects it.
    const string RunsInto = "a longer name runs into it";
    const string NoBody = "no body follows it";
    const string DottedWalk = "the dotted-name walk";
    const string NoType = "no type or modifier stands before it";

    // The rule of IsDeclaration's comment that rejects the signature's text at start, null for a declaration.
    static string? Rejection(string code, int start, int length)
    {
        if (start > 0 && Word(code[start - 1])) return RunsInto;
        var after = start + length;
        while (after < code.Length && char.IsWhiteSpace(code[after])) after++;
        var rest = code[after..];
        var where = rest.StartsWith("where", StringComparison.Ordinal) && rest.Length > 5 && char.IsWhiteSpace(rest[5]);
        if (!(rest.StartsWith('{') || rest.StartsWith("=>", StringComparison.Ordinal) || where)) return NoBody;
        var before = start - 1;
        while (before >= 0 && char.IsWhiteSpace(code[before])) before--;
        // The interface's dotted name: each part a name, with or without type arguments, the whole followed by a dot.
        // P9-61: a part may be escaped (@I) and follow :: (global::I).
        while (before >= 0 && (code[before] == '.' || (code[before] == ':' && before > 0 && code[before - 1] == ':')))
        {
            before -= code[before] == '.' ? 1 : 2;
            while (before >= 0 && char.IsWhiteSpace(code[before])) before--;
            if (before >= 0 && code[before] == '>')
            {
                var open = TypeArgumentsOpen(code, before);
                if (open < 0) return DottedWalk;
                before = open - 1;
                while (before >= 0 && char.IsWhiteSpace(code[before])) before--;
            }
            if (before < 0 || !Word(code[before])) return DottedWalk;
            while (before >= 0 && Word(code[before])) before--;
            if (before >= 0 && code[before] == '@') before--;
            while (before >= 0 && char.IsWhiteSpace(code[before])) before--;
        }
        return before >= 0 && TypeEnds(code, before) ? null : NoType;
    }

    // The type rule: the type ending at at (its closing >, ?, ], ) or *, or a name) is one IsDeclaration takes.
    // P9-51: a pointer's * closes a type only when the type before it stands where a type can (TypeBefore). P9-65: an
    // escaped word (@var, @new) is a type name, never a keyword (Verbatim); a bare NotTypes word is none (var Twice().
    static bool TypeEnds(string code, int at)
    {
        var c = code[at];
        if (c == '>')
        {
            var open = TypeArgumentsOpen(code, at);
            if (open < 0) return false;
            var pointer = FunctionPointerStart(code, open);
            return pointer >= 0 ? TypeStandsAfter(code, Back(code, pointer - 1)) : NameStandsAsType(code, Back(code, open - 1));
        }
        if (c == '?') return NullableName(code, at);
        if (c == ']') return RankOrAttribute(code, at);
        if (c == ')') return TupleType(code, at);
        if (c == '*') return TypeBefore(code, Back(code, at - 1));
        return Word(c) && (Verbatim(code, at) || !NotTypes.Contains(WordEndingAt(code, at)));
    }

    // P9-51: the type ending at at (before a rank specifier or a pointer's *) stands where a type can: a name by
    // NameStandsAsType, anything else by the type rule (int?[], List<int>[], int*[], (int, int)[]).
    static bool TypeBefore(string code, int at) => at >= 0 && (Word(code[at]) ? NameStandsAsType(code, at) : TypeEnds(code, at));

    // The word that ends at at.
    static string WordEndingAt(string code, int at)
    {
        var end = at + 1;
        while (at >= 0 && Word(code[at])) at--;
        return code[(at + 1)..end];
    }

    static bool Word(char c) => char.IsLetterOrDigit(c) || c == '_';
    static int Back(string code, int at)
    {
        while (at >= 0 && char.IsWhiteSpace(code[at])) at--;
        return at;
    }

    // P9-47: the ? at mark closes a nullable type: what stands before it is not a name, or the name stands where a type
    // can (NameStandsAsType). The ? of var y = c ? a or return c ? a is a conditional. P9-73: a } before it closes no
    // type (x is { } ? a is a conditional), and a ) only a tuple type (TupleType: x is (Foo f) ? a is a conditional).
    // P9-75: a > or ] only when the type rule takes it (TypeEnds: x is Foo<int> ? a and x is [1, 2] ? a are
    // conditionals, the list pattern's ] read by RankOrAttribute; P9-77: the type before a rank by TypeBefore, so by
    // the type rule again when it is no name (x is int?[] ? asks TypeEnds of its ?), and the name before a <, or a
    // function pointer, by the > branch of TypeEnds). P9-77: a ? or a * before it closes no type (int?? and int*?
    // are not C#: a ?? b and x is int? ? a are an operator and a conditional).
    static bool NullableName(string code, int mark)
    {
        var at = Back(code, mark - 1);
        if (at >= 0 && code[at] is '?' or '*') return false;
        if (at >= 0 && code[at] == '}') return false;
        if (at >= 0 && code[at] == ')') return TupleType(code, at);
        if (at >= 0 && code[at] is '>' or ']') return TypeEnds(code, at);
        return at < 0 || !Word(code[at]) || NameStandsAsType(code, at);
    }

    // P9-47, P9-49: the name ending at at, its dots and :: (never a lone :) walked, and a qualifier's type arguments
    // (Outer<int>.Inner), is no statement word and stands where a type can (TypeStandsAfter). P9-63: an escaped part's
    // @ is stepped over (@Foo?, @Outer.Inner?, Outer.@Inner?), and an escaped word is never a statement word.
    static bool NameStandsAsType(string code, int at)
    {
        while (true)
        {
            var end = at + 1;
            while (at >= 0 && Word(code[at])) at--;
            var escaped = at >= 0 && code[at] == '@';
            if (!escaped && NotTypes.Contains(code[(at + 1)..end])) return false;
            at = Back(code, escaped ? at - 1 : at);
            if (at < 0 || code[at] is not ('.' or ':')) break;
            // P9-49 review: a lone : (a label's, or a conditional's) is no qualifier; TypeStandsAfter decides.
            if (code[at] == ':')
            {
                if (at < 1 || code[at - 1] != ':') break;
                at -= 2;
            }
            else at--;
            at = Back(code, at);
            if (at >= 0 && code[at] == '>')
            {
                var open = TypeArgumentsOpen(code, at);
                if (open < 0) return false;
                at = Back(code, open - 1);
            }
            if (at < 0 || !Word(code[at])) return false;
        }
        return TypeStandsAfter(code, at);
    }

    // P9-47, P9-49: a type can follow what ends at at: a Boundary or a name other than a statement word, or the
    // modifier new or ref when they in turn follow one of those (public new string?, public ref int?, new ref
    // List<int>), never when they follow = or return (x = ref c ? a, return ref c ? a are conditionals). P9-65: an
    // escaped word (@public, @new, @return) is a name, never a modifier or a statement word, so a type can follow it.
    // P9-67: the walk stops at the escaped word (the word before it is not checked as a modifier or a statement
    // word). P9-69: a name after is, and, or, not or case, escaped or not, dotted or with type arguments, is a
    // pattern's type (PatternType): the name after it is the pattern's designation, so no type follows it (x is Foo
    // f ? and x is @var f ? f.Twice(...) are calls, f? no nullable type). P9-71: nor after a property pattern's }
    // (PatternOpen), as in x is Foo { } f ? and x is { } f ?: no declaration follows that }.
    static bool TypeStandsAfter(string code, int at)
    {
        while (true)
        {
            if (at >= 0 && code[at] == ']' && PatternType(code, at)) return false;
            if (at >= 0 && code[at] == '}' && PatternOpen(code, at) >= 0) return false;
            if (Boundary(code, at)) return true;
            if (!Word(code[at])) return false;
            if (PatternType(code, at)) return false;
            var last = at + 1;
            while (at >= 0 && Word(code[at])) at--;
            var word = code[(at + 1)..last];
            if (at >= 0 && code[at] == '@') return true;
            if (word is not ("new" or "ref")) return !NotTypes.Contains(word);
            at = Back(code, at);
        }
    }

    // P9-69: the type ending at at is a declaration pattern's type: what stands before its dotted name (TypeNameStart,
    // type arguments, :: and an escaped part's @ walked, rank specifiers stepped over first) is is, and, or, not or
    // case (x is Outer<int>.Foo f, x is Foo[] f, whose ] Boundary would take for an attribute's). P9-71: a nullable
    // ? before a rank specifier is stepped over too (x is int?[] f), and a [...] whose [ follows is, and, or, not or
    // case is a list pattern (x is [] f, x is [1, 2] f), nested brackets paired. Only TypeStandsAfter asks this: on
    // the declaration path a ] before the signature (int[] Twice(...)) goes to RankOrAttribute (TypeEnds), never here.
    // P9-73: the bracket scan stops at the first ; (a pattern holds none), so it reads back no further than the
    // statement holding the ] and a [ before that ; is never paired with it: the ] is then no pattern's.
    static bool PatternType(string code, int at)
    {
        while (at >= 0 && code[at] == ']')
        {
            var open = at;
            for (var depth = 0; open >= 0; open--)
            {
                if (code[open] == ';') return false;
                if (code[open] == ']') depth++;
                else if (code[open] == '[' && --depth == 0) break;
            }
            if (open < 0) return false;
            var prior = Back(code, open - 1);
            if (prior >= 0 && Word(code[prior]) && PatternLead(code, prior)) return true;
            if (code[(open + 1)..at].Any(c => c != ',' && !char.IsWhiteSpace(c))) return false;
            at = prior >= 0 && code[prior] == '?' ? Back(code, prior - 1) : prior;
        }
        var lead = TypeNameStart(code, at);
        return lead >= 0 && Word(code[lead]) && PatternLead(code, lead);
    }

    // P9-49 review: what ends at at lets a member or a local function start after it: nothing (the start), ;, {, }
    // or ], a preprocessor line (CodeOnly keeps directives, so #region Helpers (slab edge), #if (DEBUG) and #line
    // default end where a member may start), or the : of a label (case ...:, default: or a lone name), never the : of
    // a conditional, a named argument or a base list. P9-51: nor of a property pattern ({ A: after is, and, or, not,
    // case, a comma, (, =, [ or ?, PatternBrace); a label's scan steps over such a pattern (case { A: 1 } x when x.B:),
    // and reads the label in one pass over its characters, directive lines skipped, building no string per :. P9-53:
    // typed and nested patterns count too (x is Point { A:, x is { A: { B:), and a block's } stops the scan after a
    // bounded look (PatternOpen), never a walk back over the whole block.
    static bool Boundary(string code, int at)
    {
        if (at < 0 || code[at] is ';' or '{' or '}' or ']') return true;
        var line = code.LastIndexOf('\n', at) + 1;
        while (line < at && code[line] is ' ' or '\t') line++;
        if (code[line] == '#') return true;
        if (code[at] != ':' || (at > 0 && code[at - 1] == ':')) return false;
        // P9-49 review 2: the label is the text after the previous ;, {, } or lone : (case 1: case 2 is case 2), so the
        // : of a conditional or a named argument after case 1: is no label.
        var from = at - 1;
        while (from >= 0)
        {
            if (code[from] == '}')
            {
                var open = PatternOpen(code, from);
                if (open < 0) break;
                from = open - 1;
                continue;
            }
            if (code[from] is ';' or '{' || (code[from] == ':' && (from == 0 || code[from - 1] != ':') && code[from + 1] != ':')) break;
            from--;
        }
        if (from >= 0 && code[from] == '{' && PatternBrace(code, from)) return false;
        // The label's first and last characters outside blanks and directive lines; spaced when a blank or a line
        // stands between them; a label is case followed by a non-word character, or one run of word characters
        // (default, done, case 1 and case Kind.A when k > 0 included). P9-61: the run may open with an escaped
        // identifier's @ (@done), which adds no acceptance beyond the known limit that any lone name is a label.
        int first = -1, last = -1;
        bool spaced = false, gap = false, word = true, lineStart = true, directive = false;
        for (var i = from + 1; i < at; i++)
        {
            var ch = code[i];
            if (ch == '\n') { lineStart = true; directive = false; gap = true; continue; }
            if (lineStart)
            {
                if (ch is ' ' or '\t') continue;
                lineStart = false;
                directive = ch == '#';
            }
            if (directive) continue;
            if (char.IsWhiteSpace(ch)) { gap = true; continue; }
            if (first < 0) first = i;
            else if (gap) spaced = true;
            gap = false;
            last = i;
            if (!Word(ch) && !(ch == '@' && i == first && i + 1 < at && Word(code[i + 1]))) word = false;
        }
        if (first < 0) return false;
        if (last > first + 3 && code[first] == 'c' && code[first + 1] == 'a' && code[first + 2] == 's' && code[first + 3] == 'e' && !Word(code[first + 4])) return true;
        return !spaced && word;
    }

    // P9-51: the { at brace opens a property pattern, never a block: it follows is, and, or, not, case, a comma, (, =,
    // [ or ? (x is { A: 1 }, case { A: 1 }:). P9-53: or a property pattern's own : (x is { A: { B: 1 } }), or a type
    // name (dotted, with type arguments) after one of those words, a pattern's : or a ( (x is Point { A: 1 }, case
    // (Point { A: 1 }, 1):), never a type name after a comma (class C : IA, IB { is a block). P9-53 review: nor a
    // keyword (BlockWords) read as that type name, so the { of Run(delegate { opens a block. P9-55: a positional
    // pattern's (...) before the { is stepped over (ParenOpen) and what stands before its ( decides as above
    // (case Point(1, 2) { A: 1 }:, case (1, 2) { A: 1 }:), so a statement's (...) still opens a block (if (a) {,
    // catch (E e) when (e is X) {, Run(delegate (int a) {); and the { after switch (n switch { 1 => true, _ =>
    // false }, a switch expression's arms, never a statement's switch (k) {) counts as a pattern's too. P9-55 review:
    // an = before that ( is an operator's (operator ==(C a, C b) {), never a pattern's, so that { opens a block.
    // P9-57: a BlockWords keyword after a dot or :: is a dotted type name's last part (x is Outer.set {), never a
    // block's keyword (no accessor or statement word follows a dot), so the type name decides as above. P9-59: so is
    // an escaped word (x is @get {, Outer.@set {: Verbatim); and a bare one directly after is, and, or, not or case
    // is a type name (x is get {, case not set {), as no block's keyword follows a pattern's lead; after a ( or a
    // pattern's : it still opens a block (Run(delegate {). P9-61: unless it is an accessor word (AccessorWords: x is
    // (get {, { A: get {), as an accessor's block opens only after a property's { or another accessor, never after a
    // ( or a :; delegate, checked and the rest still open a block there (k switch { 1 => c ? a : delegate {). P9-63:
    // only BlockOpeners do (delegate, checked, unchecked, new); any other BlockWords word there is a type name too
    // (x is (async {, { A: await {, { A: when {, (scoped {), as no other keyword stands before a { after ( or :.
    static bool PatternBrace(string code, int brace)
    {
        var prior = Back(code, brace - 1);
        if (prior < 0) return false;
        if (Word(code[prior]) && WordEndingAt(code, prior) == "switch") return true;
        if (code[prior] == ')')
        {
            var open = ParenOpen(code, prior);
            prior = open < 0 ? -1 : Back(code, open - 1);
            // P9-55 review: a positional pattern's ( never follows a bare = (y = (1, 2) { is no C#); there the =
            // ends an operator (operator ==(, !=(, <=(, >=(, +=(), so the { opens the operator's body.
            if (prior < 0 || code[prior] == '=') return false;
        }
        if (code[prior] is ',' or '(' or '=' or '[' or '?') return true;
        if (PatternLead(code, prior)) return true;
        if (Word(code[prior]) && BlockWords.Contains(WordEndingAt(code, prior)) && !Verbatim(code, prior) && !Qualified(code, prior))
        {
            var before = TypeNameStart(code, prior);
            if (before < 0) return false;
            if (Word(code[before])) return PatternLead(code, before);
            return !BlockOpeners.Contains(WordEndingAt(code, prior))
                && (code[before] == '(' || PatternLead(code, before));
        }
        var lead = TypeNameStart(code, prior);
        return lead >= 0 && (code[lead] == '(' || PatternLead(code, lead));
    }

    // P9-61: the accessor words, keywords only where an accessor's block opens (after a property's { or another
    // accessor), so after a ( or a pattern's : they name a typed pattern's type (PatternBrace; P9-63: as every
    // BlockWords word but BlockOpeners does). Declared before BlockWords, which takes them in at type initialization.
    static readonly HashSet<string> AccessorWords =
        new(StringComparer.Ordinal) { "get", "set", "init", "add", "remove" };

    // P9-63: the BlockWords words that open a block or an initializer after a ( or a pattern's : (Run(delegate {,
    // c ? a : checked {, Run((new {); any other there names a typed pattern's type (PatternBrace). P9-65: in real code
    // an anonymous method (Run(async delegate {, async before it: PatternLead decides), an anonymous object holding
    // one (c ? a : new { F = delegate {) or a checked or unchecked expression; a label stands only in a delegate's.
    static readonly HashSet<string> BlockOpeners =
        new(StringComparer.Ordinal) { "delegate", "checked", "unchecked", "new" };

    // P9-53 review: keywords that may stand before a block's or an initializer's { and so are never a pattern's type
    // name: the statement words, the modifiers and delegate, stackalloc, fixed, checked, unchecked, else, try, finally
    // and the accessors. P9-55: its is, and, or, not and case (from NotTypes) never act, as PatternLead runs first in
    // PatternBrace and takes each as a pattern's lead.
    static readonly HashSet<string> BlockWords = new(NotTypes.Concat(Modifiers)
        .Concat(new[] { "delegate", "stackalloc", "fixed", "checked", "unchecked", "else", "try", "finally" })
        .Concat(AccessorWords), StringComparer.Ordinal);

    // P9-57: the name ending at at follows a dot or :: (Outer.set, global::init), so it is a dotted name's last part.
    // P9-59: this holds for unescaped words; an escaped one (@set, Outer.@set) is an identifier wherever it stands,
    // never a keyword (Verbatim), so PatternBrace asks Verbatim first and the @ stops this walk.
    static bool Qualified(string code, int at)
    {
        while (at >= 0 && Word(code[at])) at--;
        at = Back(code, at);
        return at >= 0 && (code[at] == '.' || (code[at] == ':' && at > 0 && code[at - 1] == ':'));
    }

    // P9-59: the name ending at at is escaped (@get, Outer.@set): a verbatim identifier, never a keyword.
    static bool Verbatim(string code, int at)
    {
        while (at >= 0 && Word(code[at])) at--;
        return at >= 0 && code[at] == '@';
    }

    // P9-53: is, and, or, not or case ends at at, or a property pattern's lone : (PatternColon) stands there.
    static bool PatternLead(string code, int at)
    {
        if (Word(code[at])) return WordEndingAt(code, at) is "is" or "and" or "or" or "not" or "case";
        return code[at] == ':' && (at == 0 || code[at - 1] != ':') && code[at + 1] != ':' && PatternColon(code, at);
    }

    // P9-53: the lone : at colon is a property pattern's: the { enclosing it (balanced braces stepped over) opens a
    // property pattern. The look stops at a ; (a pattern holds none); the : of case 1: or of a base list is no
    // pattern's.
    static bool PatternColon(string code, int colon)
    {
        var depth = 0;
        for (var i = colon - 1; i >= 0; i--)
        {
            if (code[i] == ';') return false;
            if (code[i] == '}') depth++;
            else if (code[i] == '{' && depth-- == 0) return PatternBrace(code, i);
        }
        return false;
    }

    // P9-53: where what stands before the type name ending at at ends (its dots, :: and type arguments walked); -1 when
    // no name ends at at or nothing stands before it. P9-59: an escaped part's @ (Outer.@set) is stepped over.
    static int TypeNameStart(string code, int at)
    {
        while (true)
        {
            if (at >= 0 && code[at] == '>')
            {
                var open = TypeArgumentsOpen(code, at);
                if (open < 0) return -1;
                at = Back(code, open - 1);
            }
            if (at < 0 || !Word(code[at])) return -1;
            while (at >= 0 && Word(code[at])) at--;
            if (at >= 0 && code[at] == '@') at--;
            at = Back(code, at);
            if (at >= 1 && code[at] == ':' && code[at - 1] == ':') at = Back(code, at - 2);
            else if (at >= 0 && code[at] == '.') at = Back(code, at - 1);
            else return at;
        }
    }

    // P9-53: the { of the property pattern that the } at close closes, nested braces counted; -1 when that } closes a
    // block. A bounded look: it stops at the first ; (a pattern holds none), so a block is read back no further than
    // its last statement (a 200-line block costs what a one-line one does). P9-55: a block holding no ; is still
    // walked whole ({ { } }, a block of labels or empty blocks), its cost bounded by that block.
    static int PatternOpen(string code, int close)
    {
        var depth = 0;
        for (var i = close; i >= 0; i--)
        {
            if (code[i] == ';') return -1;
            if (code[i] == '}') depth++;
            else if (code[i] == '{' && --depth == 0) return PatternBrace(code, i) ? i : -1;
        }
        return -1;
    }

    // P9-55: the ( that the ) at close closes, nested ones counted; -1 when a ; stands first (a pattern holds none, so
    // the look is bounded like PatternOpen's).
    static int ParenOpen(string code, int close)
    {
        var depth = 0;
        for (var i = close; i >= 0; i--)
        {
            if (code[i] == ';') return -1;
            if (code[i] == ')') depth++;
            else if (code[i] == '(' && --depth == 0) return i;
        }
        return -1;
    }

    // P9-49: the ] at close ends a rank specifier ([] or [,], so int[] is a type) or an attribute (its [ after a
    // Boundary, as in [Obsolete] Twice(...)); the ] of an index (a[0]) is neither. P9-51: a rank specifier only when
    // the type before it stands where a type can (TypeBefore), so the [] of var y = new int[] x is none.
    static bool RankOrAttribute(string code, int close)
    {
        var depth = 0;
        var rank = true;
        for (var i = close; i >= 0; i--)
        {
            if (code[i] == ']') depth++;
            else if (code[i] == '[' && --depth == 0)
            {
                var prior = Back(code, i - 1);
                return rank ? TypeBefore(code, prior) : Boundary(code, prior);
            }
            else if (code[i] != ',' && !char.IsWhiteSpace(code[i])) rank = false;
        }
        return false;
    }

    // P9-49: the ) at close ends a tuple type: its ( pairs with it, a comma stands directly within them (a cast's (T)
    // has none), and the tuple stands where a type can (TypeStandsAfter). P9-51: a name directly before the ( must be
    // a modifier (Modifiers), so Use(a, b), if (a, b), switch (a, b) and base(a, b) are no tuple types. P9-65: nor is
    // an escaped one (@public(a, b), @new(a, b): a call's name, Verbatim).
    static bool TupleType(string code, int close)
    {
        var depth = 0;
        var commas = 0;
        for (var i = close; i >= 0; i--)
        {
            if (code[i] is ';' or '{' or '}') return false;
            if (code[i] == ')') depth++;
            else if (code[i] == '(' && --depth == 0)
            {
                var prior = Back(code, i - 1);
                return commas > 0 && (Boundary(code, prior) || !Word(code[prior])
                    || (Modifiers.Contains(WordEndingAt(code, prior)) && !Verbatim(code, prior)))
                    && TypeStandsAfter(code, prior);
            }
            else if (code[i] == ',' && depth == 1) commas++;
        }
        return false;
    }

    // P9-49: the start of the delegate* whose type arguments the < at open opens, its calling convention (managed,
    // unmanaged or unmanaged[...], as in delegate* unmanaged[Cdecl]<int, int>) between them; -1 when none.
    static int FunctionPointerStart(string code, int open)
    {
        var at = Back(code, open - 1);
        var bracket = at >= 0 && code[at] == ']';
        if (bracket) at = Back(code, code.LastIndexOf('[', at) - 1);
        if (at >= 0 && Word(code[at]))
        {
            var end = at + 1;
            while (at >= 0 && Word(code[at])) at--;
            var convention = code[(at + 1)..end];
            if (convention != "unmanaged" && (bracket || convention != "managed")) return -1;
            at = Back(code, at);
        }
        else if (bracket) return -1;
        if (at < 0 || code[at] != '*') return -1;
        at = Back(code, at - 1);
        var stop = at + 1;
        while (at >= 0 && Word(code[at])) at--;
        return code[(at + 1)..stop] == "delegate" ? at + 1 : -1;
    }

    // P9-43, P9-45: the < that opens the type arguments the > at close closes, nested ones counted, with no ;, braces
    // or = between them (so never the > of =>) and a name before the < (P9-47: or delegate*, a function pointer, P9-49:
    // with its calling convention, FunctionPointerStart); -1 when that > closes no type arguments (a shift or a
    // comparison, as in x >> y or Foo(a) > x). P9-47: parentheses between them must pair up, each ( after <, , or ( (a
    // tuple, never a call), so the > of if (a < b) return c > x or of Use(a < b, Foo(c) > x closes none.
    static int TypeArgumentsOpen(string code, int close)
    {
        var depth = 0;
        var parens = 0;
        for (var i = close; i >= 0; i--)
        {
            if (code[i] is ';' or '{' or '}' or '=') return -1;
            if (code[i] == ')') parens++;
            else if (code[i] == '(')
            {
                var prior = i - 1;
                while (prior >= 0 && char.IsWhiteSpace(code[prior])) prior--;
                if (--parens < 0 || prior < 0 || code[prior] is not ('<' or ',' or '(')) return -1;
            }
            else if (code[i] == '>') depth++;
            else if (code[i] == '<' && --depth == 0)
            {
                if (parens != 0) return -1;
                var name = Back(code, i - 1);
                return FunctionPointerStart(code, i) >= 0 || (name >= 0 && Word(code[name])) ? i : -1;
            }
        }
        return -1;
    }

    // P9-43: the comment block directly above the first line that starts (indent aside) with start and holds holding,
    // its lines' marker stripped and joined by spaces so a wrapped phrase reads whole; empty when no comment line is
    // directly above it. Line-ending agnostic (a Windows checkout's \r is dropped).
    static string CommentAbove(string source, string marker, string start, string holding = "")
    {
        var lines = source.Replace("\r", "", StringComparison.Ordinal).Split('\n');
        var anchor = Array.FindIndex(lines, line => line.TrimStart().StartsWith(start, StringComparison.Ordinal) && line.Contains(holding, StringComparison.Ordinal));
        var comment = new List<string>();
        for (var i = anchor - 1; anchor > 0 && i >= 0 && lines[i].TrimStart().StartsWith(marker, StringComparison.Ordinal); i--)
            comment.Insert(0, lines[i].TrimStart()[marker.Length..].Trim());
        return string.Join(" ", comment);
    }

    // P9-79: a hand-wrapped comment's ragged lines: any but the last outside 100 to 120 columns, save a blank // line
    // and a paragraph's last line, which may run short: the one before a blank // line or before a line that starts a
    // P9- paragraph or Known limits:. A line over 120 columns is ragged wherever it stands.
    static string[] RaggedLines(string[] lines) => lines.Where((line, i) => i + 1 < lines.Length
        && line.Trim() != "//" && (line.Length > 120 || (line.Length < 100 && !ParagraphStarts(lines[i + 1]))))
        .ToArray();

    static bool ParagraphStarts(string line) => line.Trim() == "//"
        || line.TrimStart().StartsWith("// Known limits:", StringComparison.Ordinal)
        || line.TrimStart().StartsWith("// P9-", StringComparison.Ordinal);

    // P9-77: the raw comment lines directly above the first line that starts (indent aside) with start, indent and
    // marker kept, so a check can measure each line's width. Line-ending agnostic (a Windows checkout's \r is dropped).
    static string[] CommentLines(string source, string start)
    {
        var lines = source.Replace("\r", "", StringComparison.Ordinal).Split('\n');
        var anchor = Array.FindIndex(lines, line => line.TrimStart().StartsWith(start, StringComparison.Ordinal));
        var first = anchor;
        while (first > 0 && lines[first - 1].TrimStart().StartsWith("//", StringComparison.Ordinal)) first--;
        return anchor < 0 ? Array.Empty<string>() : lines[first..anchor];
    }

    // P9-45: a Markdown text's hand wrap: its full lines (a non-blank line followed by a non-blank line that continues
    // its paragraph, not a list item, heading, table row, quote or fence) and how many are width - 9 to width long.
    // P9-47: a heading or list line followed by paragraph text counts as a full line, and a -, * or + list item
    // starts a block (as does a numbered item, a heading, a table row, a quote or a fence). Line-ending agnostic (a
    // Windows checkout's \r is dropped).
    static (int Full, int Within) HandWrap(string text, int width)
    {
        var lines = text.Replace("\r", "", StringComparison.Ordinal).Split('\n');
        var starts = new System.Text.RegularExpressions.Regex(@"^\s*([-*+#|>]|\d+\.|```)");
        var full = Enumerable.Range(0, lines.Length - 1).Where(i => lines[i].Trim().Length > 0 && lines[i + 1].Trim().Length > 0 && !starts.IsMatch(lines[i + 1])).Select(i => lines[i].Length).ToArray();
        return (full.Length, full.Count(length => length > width - 10 && length <= width));
    }

    // FloorSketch, in code alone, reads Curve.IsBound before any GetEndPoint (P9-31, P9-34).
    static bool BoundBeforeEnds(string source)
    {
        var body = Method(CodeOnly(source), "FloorSketch(Floor floor)");
        var bound = body.IndexOf(".IsBound", StringComparison.Ordinal);
        var ends = body.IndexOf(".GetEndPoint(", StringComparison.Ordinal);
        return bound >= 0 && ends >= 0 && bound < ends;
    }

    static void Json()
    {
        var json = JsonNode.Parse(CommandReadbackSlabEdge.SlabEdgeJson(new[] { South, East with { SketchIndex = null } }, Seen))!["slab_edge"]!;
        var edges = json["edges"]!.AsArray();
        Check((string?)json["unique_id"] == EdgeUid && (string?)json["type_unique_id"] == TypeUid && json["host_floor_unique_ids"]!.ToJsonString() == "[\"" + FloorUid + "\"]"
            && (double?)json["vertical_offset_mm"] == -50 && (double?)json["horizontal_offset_mm"] == 0 && edges.Count == 2
            && (string?)edges[0]!["floor_unique_id"] == FloorUid && (int?)edges[0]!["index"] == 0 && edges[0]!["start"]!.ToJsonString() == "[4000,0,3000]" && edges[0]!["end"]!.ToJsonString() == "[0,0,3000]"
            && edges[1]!["index"] is null && edges[1]!.AsObject().ContainsKey("index") && edges[0]!["index_note"] is null && edges[0]!.AsObject().ContainsKey("index_note") && json["box_min"]!.ToJsonString() == "[0,-300,2650]" && json["box_max"]!.ToJsonString() == "[4300,3000,2950]",
            "readback JSON: the slab edge, its type, hosts, offsets, the edges as read from the floor and its box", json.ToJsonString());
        var noted = JsonNode.Parse(CommandReadbackSlabEdge.SlabEdgeJson(new[] { East with { SketchIndex = null, NoIndex = "the floor's sketch has 1 curve without ends" } }, Seen))!["slab_edge"]!["edges"]![0]!;
        Check(noted["index"] is null && (string?)noted["index_note"] == "the floor's sketch has 1 curve without ends", "readback JSON: an edge with no index carries index_note saying why (P9-34)", noted.ToJsonString());
        var unread = JsonNode.Parse(CommandReadbackSlabEdge.SlabEdgeJson(new[] { South }, Seen with { TypeUid = null, VerticalOffsetMm = null, HorizontalOffsetMm = null, BoxMin = null, BoxMax = null, HostFloorUids = Array.Empty<string>() }))!["slab_edge"]!;
        Check(unread["type_unique_id"] is null && unread.AsObject().ContainsKey("type_unique_id") && unread["vertical_offset_mm"] is null && unread["horizontal_offset_mm"] is null && unread["box_min"] is null && unread["box_max"] is null && unread["host_floor_unique_ids"]!.AsArray().Count == 0,
            "what cannot be read is written as null or empty, never the request", unread.ToJsonString());
    }
}
