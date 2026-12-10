using Bim.Core;
using Bim.Revit;
using System.Text.Json;
using System.Text.Json.Nodes;
// text_note.create, detail_line.create and filled_region.create (P9-16) contract oracle: catalogue entries, binding and
// refusals, the guarded client path, command.batch steps and the Autodesk-free rules, readback and JSON of
// runtimes/revit-native/CommandsDetailItems.cs. No Revit is involved: a passing run is unit-tested evidence only;
// CommandsExecutorDetailItems.cs is compiled, not run.
static class CatalogueDetailItemsChecks
{
    const string Uid = "60f91daf-3dd7-4283-a86d-24137b73f3da-0001fd0b";
    const string ViewUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000e11";
    const string OtherViewUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000e12";
    const string TypeUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000906";
    const string ItemUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000a01";
    const string FixturePath = @"C:\Repo\.bim\native-runs\run-1\BIM-Agentic-Test.rvt";
    const string RealPath = @"C:\Projects\Real\Tower.rvt";
    const string Text = "text_note.create", Line = "detail_line.create", Region = "filled_region.create";

    static Action<bool, string, string> check = (_, _, _) => { };
    static void Check(bool condition, string name, string detail = "") => check(condition, name, detail);
    static bool Near(double a, double b) => Math.Abs(a - b) <= 1e-6;
    static bool Near(Vec3 a, Vec3 b) => Near(a.X, b.X) && Near(a.Y, b.Y) && Near(a.Z, b.Z);

    static JsonObject Envelope(string command, JsonNode args, string path = FixturePath) => new()
    {
        ["protocol_version"] = 1,
        ["operation_id"] = "op-detail",
        ["document"] = new JsonObject { ["path"] = path, ["unique_id"] = Uid },
        ["command"] = command,
        ["args"] = args.DeepClone(),
    };
    static JsonArray Points(params double[][] points) => new(points.Select(point => (JsonNode?)new JsonArray(point.Select(value => (JsonNode?)value).ToArray())).ToArray());
    static JsonArray Triangle() => Points(new double[] { 0, 0 }, new double[] { 2000, 0 }, new double[] { 2000, 1500 });
    static JsonObject Note() => new() { ["view"] = "floor_plan: Level 1", ["point"] = new JsonArray(1000, 2000), ["text"] = "Ver detalle 3" };
    static JsonObject Lines(JsonArray points, bool? closed = null)
    {
        var args = new JsonObject { ["view"] = "floor_plan: Level 1", ["points"] = points };
        if (closed is { } flag) args["closed"] = flag;
        return args;
    }
    static JsonObject Fill(JsonArray boundary) => new() { ["view"] = "floor_plan: Level 1", ["boundary"] = boundary };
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
        TextBinding();
        LineBinding();
        RegionBinding();
        ClientPath();
        Views();
        Mapping();
        ViewOutlines();
        TextReadback();
        LineReadback();
        RegionReadback();
    }

    static void Contract()
    {
        Check(RevitCommandCatalogue.DetailItems.Select(spec => (spec.Name, spec.ToolName, spec.Writes)).SequenceEqual(new[] { (Text, "revit_text_note_create", true), (Line, "revit_detail_line_create", true), (Region, "revit_filled_region_create", true) })
            && RevitCommandCatalogue.DetailItems.All(spec => ReferenceEquals(RevitCommandCatalogue.Find(spec.Name), spec) && RevitCommandCatalogue.BatchStepCommands.Contains(spec) && !RevitCommandCatalogue.IsDestructive(spec.Name) && !RevitCommandCatalogue.WritesFiles(spec.Name)),
            "the catalogue has the additive writes and batch steps of detail items");
        foreach (var spec in RevitCommandCatalogue.DetailItems)
        {
            string? problem = null;
            try { using var schema = JsonDocument.Parse(spec.ArgsSchemaJson); RevitCommandSchema.CheckSupported(schema.RootElement); }
            catch (Exception error) when (error is JsonException or InvalidOperationException) { problem = error.Message; }
            Check(problem is null, spec.Name + " args schema uses only enforced keywords", problem ?? "");
            Check(spec.ArgsSchemaJson.Contains("[x, y, z] in a section", StringComparison.Ordinal) && !spec.ArgsSchemaJson.Contains('@'), spec.Name + " says how its points map to each view");
        }
        Check(RevitDetailItemCodes.ViewNotDetailCapable == "view_cannot_hold_detail_items" && RevitDetailItemCodes.PointNotMapped == "point_not_mapped_in_view"
            && !RevitCommandCodes.ClientSide.Contains(RevitDetailItemCodes.ViewNotDetailCapable) && !RevitCommandCodes.ClientSide.Contains(RevitDetailItemCodes.PointNotMapped), "a view without detail items and an unmapped point have codes of their own, never answered by the client");
        Check(RevitCommandCodes.BoundaryCollinearVertices == "boundary_collinear_vertices" && RevitCommandCodes.ClientSide.Contains(RevitCommandCodes.BoundaryCollinearVertices), "a vertex on the line of its neighbours has a client-side code of its own");
    }

    static void TextBinding()
    {
        Check(Accepts<TextNoteCreateArgs>("a text note is accepted", Text, Note()) is { View: "floor_plan: Level 1", Text: "Ver detalle 3", Type: null, Point.Z: null } note && Near(note.Point.X.Millimetres, 1000) && Near(note.Point.Y.Millimetres, 2000), "view, point and text bind");
        Check(Accepts<TextNoteCreateArgs>("a text note with a type and height is accepted", Text, With(With(Note(), "type", "3 mm Arial"), "point", new JsonArray(1000, 2000, -300.5))) is { Type: "3 mm Arial", Point.Z: { } z } && Near(z.Millimetres, -300.5), "type and z bind");
        foreach (var lineBreak in new[] { "\n", "\r\n", "\r" })
            Check(Accepts<TextNoteCreateArgs>("a line break is accepted", Text, With(Note(), "text", "uno" + lineBreak + lineBreak + "dos")) is { Text: "uno\n\ndos" }, "line breaks become \\n: " + JsonSerializer.Serialize(lineBreak));
        Check(!RevitCommandProtocol.WireLine(RevitCommandProtocol.Parse(Envelope(Text, With(Note(), "text", "uno\ndos")).ToJsonString())).Contains('\n'), "a text with a line break still travels as one wire line");
        Accepts<TextNoteCreateArgs>("2000 characters are accepted", Text, With(Note(), "text", new string('a', 2000)));
        foreach (var (what, text) in new[] { ("empty", ""), ("blank", "   "), ("led by a space", " a"), ("ended by a line break", "a\n"), ("with a tab", "a\tb"), ("with a vertical tab", "a\vb"), ("of 2001 characters", new string('a', 2001)) })
            Rejects("a text " + what, Text, With(Note(), "text", text), RevitCommandCodes.ArgsInvalid, "args.text");
        foreach (var member in new[] { "view", "point", "text" }) Rejects("no " + member, Text, With(Note(), member, null), RevitCommandCodes.ArgsInvalid, "args." + member);
        Rejects("a point of one number", Text, With(Note(), "point", new JsonArray(1)), RevitCommandCodes.ArgsInvalid, "args.point");
        Rejects("a point of four numbers", Text, With(Note(), "point", new JsonArray(1, 2, 3, 4)), RevitCommandCodes.ArgsInvalid, "args.point");
        Rejects("a height beyond 1e8 mm", Text, With(Note(), "point", new JsonArray(1, 2, 2e8)), RevitCommandCodes.LengthInvalid, "args.point[2]");
        Rejects("a size", Text, With(Note(), "size_mm", 3), RevitCommandCodes.ArgsInvalid, "args.size_mm");
    }

    static void LineBinding()
    {
        Check(Accepts<DetailLineCreateArgs>("open lines are accepted", Line, With(Lines(Triangle()), "line_style", "<Hidden>")) is { Points.Count: 3, Closed: false, LineStyle: "<Hidden>" }, "points and line style bind, not closed by default");
        Check(Accepts<DetailLineCreateArgs>("a loop repeating its first point is accepted", Line, Lines(Points(new double[] { 0, 0 }, new double[] { 2000, 0 }, new double[] { 2000, 1500 }, new double[] { 0, 0 }), true)) is { Points.Count: 3, Closed: true, LineStyle: null }, "the repeated first point of a loop is dropped");
        Check(Accepts<DetailLineCreateArgs>("a loop in space is accepted", Line, Lines(Points(new double[] { 0, 5, 0 }, new double[] { 2000, 5, 0 }, new double[] { 2000, 9, 1500 }, new double[] { 0, 5, 0 }), true)) is { Points.Count: 3 }, "the repeated first point of a loop in space is dropped");

        Rejects("[x, y] and [x, y, z] together", Line, Lines(Points(new double[] { 0, 0 }, new double[] { 2000, 0, 0 })), RevitCommandCodes.ArgsInvalid, "args.points[1]", "all points");
        Rejects("a line under 1.2 mm", Line, Lines(Points(new double[] { 0, 0 }, new double[] { 1.1, 0 })), RevitCommandCodes.BoundaryEdgeTooShort, "args.points[0]");
        Rejects("a line under 1.2 mm in space", Line, Lines(Points(new double[] { 0, 0, 0 }, new double[] { 0, 0, 500 }, new double[] { 0, 0, 501.1 })), RevitCommandCodes.BoundaryEdgeTooShort, "args.points[1]");
        Accepts<DetailLineCreateArgs>("a vertical line is not short in space", Line, Lines(Points(new double[] { 0, 0, 0 }, new double[] { 0, 0, 500 })));
        Rejects("lines that cross", Line, Lines(Points(new double[] { 0, 0 }, new double[] { 2000, 2000 }, new double[] { 2000, 0 }, new double[] { 0, 2000 })), RevitCommandCodes.BoundarySelfIntersecting, "args.points[0]");
        Rejects("an open polyline back at its first point", Line, Lines(Points(new double[] { 0, 0 }, new double[] { 2000, 0 }, new double[] { 2000, 1500 }, new double[] { 0, 0 })), RevitCommandCodes.BoundarySelfIntersecting, "args.points", "closed true");
        Rejects("a loop of two points in space", Line, Lines(Points(new double[] { 0, 0, 0 }, new double[] { 2000, 0, 0 }), true), RevitCommandCodes.BoundaryTooFewPoints, "args.points");
        JsonArray Zigzag(int count, bool space) => Points(Enumerable.Range(0, count).Select(i => space ? new[] { i * 100.0, 0, i % 2 * 100.0 } : new[] { i * 100.0, i % 2 * 100.0 }).ToArray());
        JsonArray Circle(int count, bool space) => Points(Enumerable.Range(0, count).Select(i => (X: 10000 * Math.Cos(2 * Math.PI * i / count), Y: 10000 * Math.Sin(2 * Math.PI * i / count))).Select(p => space ? new[] { p.X, 0, p.Y } : new[] { p.X, p.Y }).ToArray());
        foreach (var space in new[] { false, true })
        {
            var where = space ? " in space" : "";
            Check(Accepts<DetailLineCreateArgs>("100 lines are accepted" + where, Line, Lines(Zigzag(101, space))) is { Points.Count: 101 }, "100 lines bind" + where);
            Rejects("101 lines" + where, Line, Lines(Zigzag(102, space)), RevitCommandCodes.ArgsInvalid, "args.points");
            Rejects("a loop of 101 lines" + where, Line, Lines(Circle(101, space), true), RevitCommandCodes.ArgsInvalid, "args.points", "100 lines");
        }
        Rejects("a line over Revit's length limit", Line, Lines(Points(new double[] { 0, 0 }, new double[] { 7_000_000, 7_000_000 })), RevitCommandCodes.LengthInvalid, "args.points");
        Rejects("a coordinate beyond 1e8 mm", Line, Lines(Points(new double[] { 0, 0, 0 }, new double[] { 0, 2e8, 0 })), RevitCommandCodes.LengthInvalid, "args.points[1][1]");
    }

    static void RegionBinding()
    {
        Check(Accepts<FilledRegionCreateArgs>("a region is accepted", Region, With(Fill(Triangle()), "type", "Solid Black")) is { Boundary.Count: 3, Type: "Solid Black" }, "outline and type bind");
        Check(Accepts<FilledRegionCreateArgs>("a region repeating its first vertex is accepted", Region, Fill(Points(new double[] { 0, 0 }, new double[] { 2000, 0 }, new double[] { 2000, 1500 }, new double[] { 0, 0 }))) is { Boundary.Count: 3, Type: null }, "the repeated first vertex is dropped");
        Rejects("two vertices", Region, Fill(Points(new double[] { 0, 0 }, new double[] { 2000, 0 })), RevitCommandCodes.ArgsInvalid, "args.boundary");
        Rejects("two distinct vertices", Region, Fill(Points(new double[] { 0, 0 }, new double[] { 2000, 0 }, new double[] { 0, 0 })), RevitCommandCodes.BoundaryTooFewPoints, "args.boundary");
        Rejects("two distinct vertices in space", Region, Fill(Points(new double[] { 0, 0, 0 }, new double[] { 2000, 0, 0 }, new double[] { 0, 0, 0 })), RevitCommandCodes.BoundaryTooFewPoints, "args.boundary");
        Rejects("a crossed outline", Region, Fill(Points(new double[] { 0, 0 }, new double[] { 2000, 2000 }, new double[] { 2000, 0 }, new double[] { 0, 2000 })), RevitCommandCodes.BoundarySelfIntersecting, "args.boundary[0]");
        Rejects("a flat outline", Region, Fill(Points(new double[] { 0, 0 }, new double[] { 1000, 0 }, new double[] { 2000, 0 })), RevitCommandCodes.BoundarySelfIntersecting, "args.boundary[0]");
        Rejects("a vertex in the middle of an edge", Region, Fill(Points(new double[] { 0, 0 }, new double[] { 1000, 0 }, new double[] { 2000, 0 }, new double[] { 2000, 2000 }, new double[] { 0, 2000 })), RevitCommandCodes.BoundaryCollinearVertices, "args.boundary[1]");
        Rejects("a closing vertex in the middle of an edge", Region, Fill(Points(new double[] { 0, 1000 }, new double[] { 0, 0 }, new double[] { 2000, 0 }, new double[] { 2000, 2000 }, new double[] { 0, 2000 })), RevitCommandCodes.BoundaryCollinearVertices, "args.boundary[0]");
        Rejects("a vertex 0.4 mm off the line of its neighbours", Region, Fill(Points(new double[] { 0, 0 }, new double[] { 1000, 0.4 }, new double[] { 2000, 0 }, new double[] { 2000, 2000 }, new double[] { 0, 2000 })), RevitCommandCodes.BoundaryCollinearVertices, "args.boundary[1]");
        Accepts<FilledRegionCreateArgs>("a vertex 0.6 mm off the line of its neighbours is accepted", Region, Fill(Points(new double[] { 0, 0 }, new double[] { 1000, 0.6 }, new double[] { 2000, 0 }, new double[] { 2000, 2000 }, new double[] { 0, 2000 })));
        Accepts<DetailLineCreateArgs>("detail lines may have collinear points", Line, Lines(Points(new double[] { 0, 0 }, new double[] { 1000, 0 }, new double[] { 2000, 0 }, new double[] { 2000, 2000 }), true));
        Rejects("a repeated vertex", Region, Fill(Points(new double[] { 0, 0 }, new double[] { 1000, 0 }, new double[] { 1000, 0 }, new double[] { 0, 1000 })), RevitCommandCodes.BoundaryEdgeTooShort, "args.boundary[1]");
        JsonArray Ring(int count) => Points(Enumerable.Range(0, count).Select(i => new[] { 50000 * Math.Cos(2 * Math.PI * i / count), 50000 * Math.Sin(2 * Math.PI * i / count) }).ToArray());
        Check(Accepts<FilledRegionCreateArgs>("256 vertices are accepted", Region, Fill(Ring(256))) is { Boundary.Count: 256 }, "256 vertices bind");
        Rejects("257 vertices", Region, Fill(Ring(257)), RevitCommandCodes.ArgsInvalid, "args.boundary");
        Rejects("holes", Region, With(Fill(Triangle()), "holes", new JsonArray()), RevitCommandCodes.ArgsInvalid, "args.holes");
    }

    static void ClientPath()
    {
        var policy = new RevitCommandPolicy(new[] { @"C:\Repo\.bim\native-runs" });
        var forwarded = new List<string>();
        string? Transport(string pipe, string line) { forwarded.Add(line); return null; }
        var noLinks = new RevitFileSystemProbe(_ => false, _ => null);
        foreach (var (command, args) in new[] { (Text, Note()), (Line, Lines(Triangle())), (Region, Fill(Triangle())) })
        {
            var before = forwarded.Count;
            Check(RevitCommandService.Run("bim-agentic-os-2025-4242", Envelope(command, args).ToJsonString(), policy, Transport, noLinks).Forwarded && forwarded.Count == before + 1, command + " on an enabled copy is forwarded");
            var refused = RevitCommandService.Run("bim-agentic-os-2025-4242", Envelope(command, args, RealPath).ToJsonString(), policy, Transport, noLinks);
            Check(refused.IsError && !refused.Forwarded && forwarded.Count == before + 1 && (string?)JsonNode.Parse(refused.Line)!["code"] == RevitCommandCodes.DocumentNotEnabled, command + " on a real project is document_not_enabled and never forwarded", refused.Line);
        }
        JsonObject Step(string id, string command, JsonObject args) => new() { ["operation_id"] = id, ["command"] = command, ["args"] = args };
        var batch = Accepts<CommandBatchArgs>("the three commands are accepted as batch steps", "command.batch", new JsonObject { ["steps"] = new JsonArray(Step("s-0", Text, Note()), Step("s-1", Line, Lines(Triangle())), Step("s-2", Region, Fill(Triangle()))) });
        Check(batch is { Steps: [{ Args: TextNoteCreateArgs }, { Args: DetailLineCreateArgs }, { Args: FilledRegionCreateArgs }] }, "the three commands bind as command.batch steps");
        Rejects("a bad text is refused under its step", "command.batch", new JsonObject { ["steps"] = new JsonArray(Step("s-0", Text, With(Note(), "text", " "))) }, RevitCommandCodes.ArgsInvalid, "args.steps[0].args.text");
    }

    static void Views()
    {
        foreach (var (viewType, kind) in new[] { ("FloorPlan", "floor_plan"), ("CeilingPlan", "ceiling_plan"), ("EngineeringPlan", "structural_plan"), ("AreaPlan", "area_plan"), ("Section", "section"), ("Elevation", "elevation"), ("Detail", "detail"), ("DraftingView", "drafting"), ("Legend", "legend") })
            Check(CommandRulesDetailItems.Kind(viewType) == kind, "a " + viewType + " view takes detail items", CommandRulesDetailItems.Kind(viewType) ?? "none");

        string Id(int i) => ViewUid[..^1] + i;
        var views = new[]
        {
            new DetailViewCandidate(Id(0), "Level 1", "FloorPlan", false),
            new DetailViewCandidate(Id(1), "Level 1", "CeilingPlan", false),
            new DetailViewCandidate(Id(2), "Corte A", "Section", false),
            new DetailViewCandidate(Id(3), "Corte A", "ThreeD", false),
            new DetailViewCandidate(Id(4), "{3D}", "ThreeD", false),
            new DetailViewCandidate(Id(5), "A101 - Planta", "DrawingSheet", false),
            new DetailViewCandidate(Id(6), "Puertas", "Schedule", false),
            new DetailViewCandidate(Id(7), "Plantilla", "FloorPlan", true),
            new DetailViewCandidate(Id(8), "Sector A", "FloorPlan", false, "Level 1"),
        };
        int Pick(string reference) { try { return CommandRulesDetailItems.PickView(views, reference); } catch (RevitCommandException) { return -1; } }
        Check(Pick("floor_plan: Level 1") == 0 && Pick("ceiling_plan: Level 1") == 1 && Pick("section: Corte A") == 2 && Pick(Id(1).ToUpperInvariant()) == 1, "a view is picked by kind: name or UniqueId");
        Check(Pick("Corte A") == 2, "a 3D view of the same name does not make a section ambiguous");
        void RefusesView(string name, string reference, string code, string detail) => Refuses(name, () => CommandRulesDetailItems.PickView(views, reference), code, "args.view", detail);
        RefusesView("an ambiguous name", "Level 1", RevitCommandCodes.ReferenceNotFound, "2 views match");
        RefusesView("a missing view", "Corte B", RevitCommandCodes.ReferenceNotFound, "Corte B");
        RefusesView("a missing UniqueId", Uid, RevitCommandCodes.ReferenceNotFound, Uid);
        foreach (var (what, reference, detail) in new[] { ("a 3D view", "3d: {3D}", "ThreeD"), ("a 3D view by UniqueId", Id(3), "ThreeD"), ("a sheet", "A101 - Planta", "DrawingSheet"), ("a schedule", "Puertas", "Schedule"), ("a view template", "Plantilla", "template"), ("a view template by UniqueId", Id(7), "template"), ("a dependent view names its primary view", "Sector A", "'Level 1'") })
            RefusesView(what, reference, RevitDetailItemCodes.ViewNotDetailCapable, detail);
    }

    static DetailPoint P(double x, double y, double? z = null) => new(Length.FromMillimetres(x), Length.FromMillimetres(y), z is { } height ? Length.FromMillimetres(height) : null);
    // A plan of a level at 4000; a section along y = 700 that looks north; an elevation in plan at 45 degrees.
    static readonly DetailViewFrame Plan = new(new(10, 20, 4000), new(1, 0, 0), new(0, 1, 0), new(0, 0, 1));
    static readonly DetailViewFrame Section = new(new(3000, 700, -500), new(1, 0, 0), new(0, 0, 1), new(0, -1, 0));
    static readonly double H = Math.Sqrt(0.5);
    static readonly DetailViewFrame Oblique = new(new(1000, 0, 0), new(H, H, 0), new(0, 0, 1), new(H, -H, 0));

    static void Mapping()
    {
        Check(Near(CommandRulesDetailItems.OnPlane(Plan, P(1500, -250), "args.point"), new Vec3(1500, -250, 4000)), "a plan point keeps x and y, at the height of the view's plane");
        Check(CommandRulesDetailItems.InView(Plan, new Vec3(1500, -250, 4000)) == new PlanPoint(1500, -250), "a plan shows a point at its project x and y");
        Check(Near(CommandRulesDetailItems.OnPlane(Plan with { Direction = new(0, 0, -1) }, P(1, 2), "args.point"), new Vec3(1, 2, 4000)), "a view from below is mapped as a plan");
        Check(Near(CommandRulesDetailItems.OnPlane(Section, P(1500, 2900, 2500), "args.point"), new Vec3(1500, 700, 2500)), "a section point moves straight onto the section plane, x and z kept");
        var shown = CommandRulesDetailItems.InView(Section, new Vec3(1500, 700, 2500));
        Check(Near(shown.X, -1500) && Near(shown.Y, 3000), "a section shows a point right and up of its origin", shown.ToString());
        // x - y = 1000 on the plane; (3000, 0) is 2000 off along x: its foot is halfway, at (2000, 1000).
        Check(Near(CommandRulesDetailItems.OnPlane(Oblique, P(3000, 0, 800), "args.point"), new Vec3(2000, 1000, 800)), "an oblique elevation takes the foot of the perpendicular");
        Refuses("[x, y] in a section", () => CommandRulesDetailItems.OnPlane(Section, P(1500, 700), "args.point"), RevitDetailItemCodes.PointNotMapped, "args.point", "[x, y, z]");
        Refuses("[x, y, z] in a plan", () => CommandRulesDetailItems.OnPlane(Plan, P(1500, 700, 4000), "args.point"), RevitDetailItemCodes.PointNotMapped, "args.point", "give [x, y]");
    }

    static DetailLineCreateArgs LineArgs(bool closed, params DetailPoint[] points) => new("v", points, closed, null);
    static FilledRegionCreateArgs RegionArgs(params DetailPoint[] points) => new("v", points, null);

    static void ViewOutlines()
    {
        var lines = CommandRulesDetailItems.LinesOnPlane(Section, LineArgs(false, P(0, 0, 0), P(3000, 900, 0), P(3000, -900, 1000)));
        Check(lines.Count == 3 && Near(lines[1], new Vec3(3000, 700, 0)) && Near(lines[2], new Vec3(3000, 700, 1000)), "every point of the lines is moved onto the plane");
        Refuses("[x, y] lines in a section", () => CommandRulesDetailItems.LinesOnPlane(Section, LineArgs(false, P(0, 0), P(3000, 0))), RevitDetailItemCodes.PointNotMapped, "args.points[0]");
        Refuses("a line seen end on", () => CommandRulesDetailItems.LinesOnPlane(Section, LineArgs(false, P(0, 0, 0), P(1000, 0, 0), P(1000, 5000, 0))), RevitCommandCodes.BoundaryEdgeTooShort, "args.points[1]");
        Refuses("lines that cross only as seen in the view", () => CommandRulesDetailItems.LinesOnPlane(Section, LineArgs(false, P(0, 0, 0), P(1000, 0, 1000), P(1000, 500, 0), P(0, 500, 1000))), RevitCommandCodes.BoundarySelfIntersecting, "args.points[0]");
        Check(CommandRulesDetailItems.LinesOnPlane(Section, LineArgs(true, P(0, 0, 0), P(1000, 0, 0), P(1000, 0, 800), P(0, 90, 0))).Count == 3, "a last point that falls on the first one in the view is dropped from a loop");
        Refuses("lines wider than Revit's limit in the view", () => CommandRulesDetailItems.LinesOnPlane(Section, LineArgs(false, P(0, 0, 0), P(9_144_001, 0, 0))), RevitCommandCodes.LengthInvalid, "args.points");

        var region = CommandRulesDetailItems.RegionOnPlane(Oblique, RegionArgs(P(1000, 0, 0), P(3000, 0, 0), P(3000, 0, 500)));
        Check(region.Count == 3 && Near(region[2], new Vec3(2000, 1000, 500)), "every vertex of the outline is moved onto the plane");
        Refuses("an outline with a vertex on its neighbours' line only as seen in the view", () => CommandRulesDetailItems.RegionOnPlane(Section, RegionArgs(P(0, 0, 0), P(1000, 3000, 0), P(2000, 0, 0), P(2000, 0, 1000), P(0, 0, 1000))), RevitCommandCodes.BoundaryCollinearVertices, "args.boundary[1]");
        Refuses("an outline seen edge on", () => CommandRulesDetailItems.RegionOnPlane(Section, RegionArgs(P(0, 0, 0), P(1000, 0, 0), P(500, 800, 0))), RevitCommandCodes.BoundarySelfIntersecting, "args.boundary[0]");
        Refuses("an outline crossed as seen in the view", () => CommandRulesDetailItems.RegionOnPlane(Section, RegionArgs(P(0, 0, 0), P(1000, 0, 1000), P(1000, 500, 0), P(0, 500, 1000))), RevitCommandCodes.BoundarySelfIntersecting, "args.boundary[0]");
        Check(CommandRulesDetailItems.RegionOnPlane(Plan, RegionArgs(P(0, 0), P(1000, 0), P(0, 1000))).Count == 3, "a plan outline passes the same checks");
    }

    static void Matches(string name, string? mismatch) => Check(mismatch is null, name, mismatch ?? "");
    static void Differs(string name, string? mismatch, string text) => Check(mismatch is not null && mismatch.Contains(text, StringComparison.Ordinal), name, mismatch ?? "matched");

    static void TextReadback()
    {
        var point = new Vec3(1500, 700, 2500);
        var good = new ObservedTextNote(ItemUid, ViewUid, TypeUid, "uno\rdos", point, "Left", "Top");
        string? Compare(ObservedTextNote observed, string text = "uno\ndos") => CommandReadbackDetailItems.Text(ViewUid, TypeUid, text, Section, point, observed);
        Matches("a text note with Revit's paragraph breaks matches", Compare(good));
        Check(CommandRulesDetailItems.RevitText("uno\n\ndos") == "uno\r\rdos", "a text goes to Revit with its paragraph separator, \\r");
        Matches("one paragraph end Revit adds is dropped", Compare(good with { Text = "uno\rdos\r" }));
        foreach (var stored in new[] { "uno\ndos", "uno\r\ndos", "uno\ndos\r", "uno\rdos\r\r" }) Differs("a text stored as " + JsonSerializer.Serialize(stored) + " is a mismatch", Compare(good with { Text = stored }), "text");
        Differs("another horizontal alignment is a mismatch", Compare(good with { HorizontalAlignment = "Center" }), "Center");
        Differs("another vertical alignment is a mismatch", Compare(good with { VerticalAlignment = "Middle" }), "Middle");
        Differs("an unreadable alignment is a mismatch", Compare(good with { HorizontalAlignment = null }), "alignment");
        Differs("a lost line break is a mismatch", Compare(good with { Text = "uno dos" }), "uno dos");
        Differs("an added blank line is a mismatch", Compare(good with { Text = "uno\r\rdos" }), "text");
        Differs("a text in another case is a mismatch", Compare(good with { Text = "UNO\rdos" }), "UNO");
        Differs("another view is a mismatch", Compare(good with { ViewUid = OtherViewUid }), OtherViewUid);
        Differs("no view is a mismatch", Compare(good with { ViewUid = null }), "none");
        Differs("another type is a mismatch", Compare(good with { TypeUid = Uid }), Uid);
        Matches("0.4 mm off is the same point", Compare(good with { Point = point with { X = 1500.4 } }));
        Differs("0.6 mm off is a mismatch", Compare(good with { Point = point with { Z = 2500.6 } }), "expected (-1500, 3000)");
        Matches("depth does not count: the view does not show it", Compare(good with { Point = point with { Y = 0 } }));

        var json = JsonNode.Parse(CommandReadbackDetailItems.TextJson(Section, good with { Text = "uno\rdos\r" }))!["text_note"]!;
        Check((string?)json["unique_id"] == ItemUid && (string?)json["view_unique_id"] == ViewUid && (string?)json["type_unique_id"] == TypeUid && (string?)json["text"] == "uno\rdos" && (string?)json["horizontal_alignment"] == "Left" && (string?)json["vertical_alignment"] == "Top" && json["point"]!.ToJsonString() == "[1500,700,2500]", "readback JSON of a text note in a section", json.ToJsonString());
        Check(JsonNode.Parse(CommandReadbackDetailItems.TextJson(Plan, good))!["text_note"]!["point"]!.ToJsonString() == "[1500,700]", "a point in a plan is [x, y]");
    }

    static readonly Vec3[] Loop = { new(0, 700, 0), new(2000, 700, 0), new(2000, 700, 1500) };
    static ObservedDetailLine Drawn(int i, int from, int to) => new(ItemUid[..^1] + i, ViewUid, TypeUid, "Hidden", true, Loop[from], Loop[to]);

    static void LineReadback()
    {
        // Another order than the request, the last line the other way round.
        var good = new[] { Drawn(1, 1, 2), Drawn(2, 0, 1), Drawn(3, 0, 2) };
        string? Compare(IReadOnlyList<ObservedDetailLine> observed, bool closed = true, string? style = null) => CommandReadbackDetailItems.Lines(ViewUid, style, Section, Loop, closed, observed);
        Matches("the lines of a loop match in any order and direction", Compare(good));
        Matches("open lines match without the closing one", Compare(good.Take(2).ToArray(), closed: false));
        Matches("the requested style matches", Compare(good, style: TypeUid));
        ObservedDetailLine[] Changed(Func<ObservedDetailLine, ObservedDetailLine> change) => new[] { good[0], change(good[1]), good[2] };
        Differs("a lost line", Compare(good.Take(2).ToArray()), "2 detail lines, expected 3");
        Differs("a line drawn twice", Compare(new[] { good[0], good[1], good[1] }), "two detail lines");
        Differs("a line that ends elsewhere", Compare(Changed(line => line with { End = new Vec3(1999, 700, 0) })), "none was requested");
        Matches("a line that ends 0.4 mm off", Compare(Changed(line => line with { End = new Vec3(1999.6, 700, 0) })));
        Differs("a curve", Compare(Changed(line => line with { Straight = false })), "not straight");
        Differs("a line in another view", Compare(Changed(line => line with { ViewUid = OtherViewUid })), OtherViewUid);
        Differs("a line with another style", Compare(Changed(line => line with { StyleUid = Uid }), style: TypeUid), Uid);
        Matches("without a requested style any style is taken", Compare(Changed(line => line with { StyleUid = Uid })));

        var json = JsonNode.Parse(CommandReadbackDetailItems.LinesJson(Section, Loop, true, good))!["detail_line"]!;
        var rows = json["lines"]!.AsArray();
        Check((string?)json["view_unique_id"] == ViewUid && (bool?)json["closed"] == true && Near((double)json["length_mm"]!, 6000) && rows.Count == 3, "readback JSON of detail lines", json.ToJsonString());
        Check(string.Join(" ", rows.Select(row => row!["start"]!.ToJsonString() + row["end"]!.ToJsonString())) == "[0,700,0][2000,700,0] [2000,700,0][2000,700,1500] [2000,700,1500][0,700,0]"
            && (string?)rows[0]!["unique_id"] == good[1].UniqueId && (string?)rows[2]!["unique_id"] == good[2].UniqueId && (string?)rows[0]!["line_style_unique_id"] == TypeUid && (string?)rows[0]!["line_style"] == "Hidden", "lines are listed in the order and direction of the request", json.ToJsonString());
    }

    static void RegionReadback()
    {
        ObservedRegionEdge Edge(int from, int to) => new(true, Loop[from], Loop[to]);
        ObservedFilledRegion Region(params ObservedRegionEdge[] edges) => new(ItemUid, ViewUid, TypeUid, new[] { edges });
        var good = Region(Edge(0, 2), Edge(2, 1), Edge(1, 0));
        string? Compare(ObservedFilledRegion observed) => CommandReadbackDetailItems.Region(ViewUid, TypeUid, Section, Loop, observed);
        Matches("an outline read the other way round matches", Compare(good));
        Differs("another view", Compare(good with { ViewUid = OtherViewUid }), OtherViewUid);
        Differs("another type", Compare(good with { TypeUid = Uid }), Uid);
        Differs("no outline", Compare(good with { Loops = Array.Empty<IReadOnlyList<ObservedRegionEdge>>() }), "0 outlines");
        Differs("a second outline", Compare(good with { Loops = new[] { good.Loops[0], good.Loops[0] } }), "2 outlines");
        Differs("a lost edge", Compare(Region(Edge(0, 2), Edge(2, 1))), "2 filled region edges, expected 3");
        Differs("a moved vertex", Compare(Region(Edge(0, 1), Edge(1, 2) with { End = new Vec3(2000, 700, 1501) }, Edge(2, 0))), "none was requested");
        Differs("a curved edge", Compare(Region(Edge(0, 1), Edge(1, 2) with { Straight = false }, Edge(2, 0))), "not straight");

        var json = JsonNode.Parse(CommandReadbackDetailItems.RegionJson(Section, Loop, good))!["filled_region"]!;
        Check((string?)json["unique_id"] == ItemUid && (string?)json["view_unique_id"] == ViewUid && (string?)json["type_unique_id"] == TypeUid
            && string.Join(" ", json["edges"]!.AsArray().Select(row => row!["start"]!.ToJsonString() + row["end"]!.ToJsonString())) == "[0,700,0][2000,700,0] [2000,700,0][2000,700,1500] [2000,700,1500][0,700,0]", "readback JSON of a filled region, edges in the order and direction of the request", json.ToJsonString());
    }
}
