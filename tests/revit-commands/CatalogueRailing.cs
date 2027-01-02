using Bim.Core;
using Bim.Revit;
using System.Text.Json;
using System.Text.Json.Nodes;
// railing.create (P9-20) and its P9-24 follow-ups (path_not_continuous, the flipped side, the host floor's level and
// railing.create_on_host on a stair or ramp, P9-27 its position and the rails it returns) contract oracle: one sketched railing of a railing type along an open or closed path of lines
// and arcs in plan on a level, with a base offset and an optional host floor. Covers the catalogue entry, the schema, the
// typed binder (continuity with its 0.5 mm snap, closed paths, self-intersection, short segments, arcs, bounds), the
// guarded client path (fake transport), command.batch steps, the railing category of query.family_symbols, and the
// Autodesk-free type choice, host check, path comparison (every curve within 0.5 mm), readback and JSON of
// runtimes/revit-native/CommandsRailing.cs, plus the census entry. Expected coordinates are worked out by hand in the
// comments, not with the implementation. No Revit is involved: a passing run is unit-tested evidence only;
// CommandsExecutorRailing.cs is compiled, never run.
static class CatalogueRailingChecks
{
    const string Uid = "60f91daf-3dd7-4283-a86d-24137b73f3da-0001fd0b";
    const string LevelUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000137";
    const string OtherLevelUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000138";
    const string FloorUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000f10";
    const string OtherFloorUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000f11";
    const string WallUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000a10";
    const string TypeUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000e21";
    const string OtherTypeUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000e22";
    const string FloorTypeUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000e03";
    const string WallTypeUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000e04";
    const string RailingUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-0006a001";
    const string OtherRailingUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-0006a002";
    const string StairUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000d10";
    const string RampUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-00000d11";
    const string FixturePath = @"C:\Repo\.bim\native-runs\run-1\BIM-Agentic-Test.rvt";
    const string RealPath = @"C:\Projects\Real\Tower.rvt";
    const string Command = "railing.create";
    const string OnHost = "railing.create_on_host";
    // sin 45 x 1000 mm, the offset of an arc's midpoint at a quarter turn of radius 1000.
    const double Diagonal = 707.10678118654752;

    static Action<bool, string, string> check = (_, _, _) => { };
    static void Check(bool condition, string name, string detail = "") => check(condition, name, detail);
    static bool Near(double a, double b, double tolerance = 1e-6) => Math.Abs(a - b) <= tolerance;
    static bool At(Point2 point, double x, double y, double tolerance = 1e-6) => Near(point.X.Millimetres, x, tolerance) && Near(point.Y.Millimetres, y, tolerance);

    static JsonObject Envelope(string command, JsonNode args, string path = FixturePath) => new()
    {
        ["protocol_version"] = 1,
        ["operation_id"] = "op-railing",
        ["document"] = new JsonObject { ["path"] = path, ["unique_id"] = Uid },
        ["command"] = command,
        ["args"] = args.DeepClone(),
    };
    static JsonArray Xy(double x, double y) => new(x, y);
    static JsonObject L(double x0, double y0, double x1, double y1) => new() { ["kind"] = "line", ["start"] = Xy(x0, y0), ["end"] = Xy(x1, y1) };
    static JsonObject A(double x0, double y0, double x1, double y1, double tx, double ty) => new() { ["kind"] = "arc", ["start"] = Xy(x0, y0), ["end"] = Xy(x1, y1), ["through"] = Xy(tx, ty) };
    static JsonObject C(double cx, double cy, double radius, double from, double to) => new() { ["kind"] = "arc", ["center"] = Xy(cx, cy), ["radius_mm"] = radius, ["start_angle_deg"] = from, ["end_angle_deg"] = to };
    static JsonObject Request(params JsonObject[] path) => new() { ["level"] = "Level 1", ["type"] = "Railing: 1100mm", ["path"] = new JsonArray(path.Select(segment => (JsonNode?)segment.DeepClone()).ToArray()) };
    // A line east (0,0)-(4000,0), a quarter arc about (4000,1000) from -90 to 0 degrees, (4000,0) to (5000,1000) through
    // (4000 + 707.107, 1000 - 707.107), and a line north (5000,1000)-(5000,3000).
    static JsonObject Sample() => Request(L(0, 0, 4000, 0), C(4000, 1000, 1000, -90, 0), L(5000, 1000, 5000, 3000));
    // A 4000 x 3000 rectangle, counter-clockwise, its last line back to the first point.
    static JsonObject Rectangle() => Request(L(0, 0, 4000, 0), L(4000, 0, 4000, 3000), L(4000, 3000, 0, 3000), L(0, 3000, 0, 0));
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
    static void Refuses(string name, Action action, string code, string field, string detail = "")
    {
        var error = Thrown(action);
        Check(error is not null && error.Code == code && error.Field == field && (error.Detail ?? "").Contains(detail, StringComparison.Ordinal), name, error is null ? "accepted" : error.Code + " at " + error.Field + " (" + error.Detail + ")");
    }
    static RevitCommandArgs Parse(string command, JsonObject args) => RevitCommandProtocol.Parse(Envelope(command, args).ToJsonString()).Args;
    static void Rejects(string name, JsonObject args, string code, string field, string detail = "") => Refuses(name, () => Parse(Command, args), code, field, detail);
    static RailingCreateArgs? Accepts(string name, JsonObject args)
    {
        RailingCreateArgs? bound = null;
        var error = Thrown(() => bound = Parse(Command, args) as RailingCreateArgs);
        Check(bound is not null, name, error is null ? "" : error.Code + " at " + error.Field + " (" + error.Detail + ")");
        return bound;
    }
    // Runs a rule that returns a value; an unexpected exception is a failed check, not a crash of the whole run.
    static T? Safe<T>(string name, Func<T?> call) where T : class
    {
        try { return call(); }
        catch (Exception error) { Check(false, name, error.GetType().Name + ": " + error.Message); return null; }
    }

    public static void Run(Action<bool, string, string> checker)
    {
        check = checker;
        Contract();
        Binding();
        Paths();
        ClientPath();
        Symbols();
        Types();
        Hosts();
        Compare();
        Readback();
        Offsets();
        Json();
        Sides();
        HostLevels();
        OnHosts();
        Positions();
        Rails();
        Evidence();
        RailsRechecked();
        HostsUnresolved();
        NativeSource();
        Census();
    }

    static void Contract()
    {
        Check(RevitCommandCatalogue.Railings.Select(spec => (spec.Name, spec.ToolName, spec.Writes)).SequenceEqual(new[] { (Command, "revit_railing_create", true), (OnHost, "revit_railing_create_on_host", true) })
            && RevitCommandCatalogue.Railings.All(spec => ReferenceEquals(RevitCommandCatalogue.Find(spec.Name), spec) && RevitCommandCatalogue.BatchStepCommands.Contains(spec) && !RevitCommandCatalogue.IsDestructive(spec.Name) && !RevitCommandCatalogue.WritesFiles(spec.Name)),
            "the catalogue has the additive writes and batch steps railing.create and railing.create_on_host (P9-24)");
        var spec = RevitCommandCatalogue.Find(Command);
        string? problem = null;
        try { using var schema = JsonDocument.Parse(spec!.ArgsSchemaJson); RevitCommandSchema.CheckSupported(schema.RootElement); }
        catch (Exception error) when (error is JsonException or InvalidOperationException or NullReferenceException) { problem = error.Message; }
        Check(problem is null && spec is not null && !spec.ArgsSchemaJson.Contains('@'), "railing.create args schema uses only enforced keywords", problem ?? "");
        Check(spec is not null && spec.ArgsSchemaJson.Contains("category railing", StringComparison.Ordinal) && spec.ArgsSchemaJson.Contains("so the path is continuous", StringComparison.Ordinal)
            && spec.ArgsSchemaJson.Contains("closed when the last segment ends where the first starts", StringComparison.Ordinal) && spec.ArgsSchemaJson.Contains("at least 1.2 mm long", StringComparison.Ordinal)
            && spec.Description.Contains("within 0.5 mm", StringComparison.Ordinal) && spec.Description.Contains("stair", StringComparison.Ordinal),
            "railing.create says where its types come from, that the path is continuous and when it is closed, the shortest segment, how close the path is read back and that stair railings are left alone");
        var onHost = RevitCommandCatalogue.Find(OnHost);
        string? onHostProblem = null;
        try { using var schema = JsonDocument.Parse(onHost!.ArgsSchemaJson); RevitCommandSchema.CheckSupported(schema.RootElement); }
        catch (Exception error) when (error is JsonException or InvalidOperationException or NullReferenceException) { onHostProblem = error.Message; }
        Check(onHostProblem is null && onHost is not null && !onHost.ArgsSchemaJson.Contains('@'), "railing.create_on_host args schema uses only enforced keywords", onHostProblem ?? "");
        Check(onHost is not null && onHost.Description.Contains("Place on Host", StringComparison.Ordinal) && onHost.Description.Contains("stair or ramp", StringComparison.Ordinal)
            && onHost.ArgsSchemaJson.Contains("category railing", StringComparison.Ordinal) && onHost.ArgsSchemaJson.Contains("\"host_uid\"", StringComparison.Ordinal),
            "railing.create_on_host says it is Revit's Place on Host on a stair or ramp, takes the host by UniqueId and a railing type from category railing");
        Check(spec is not null && spec.ArgsSchemaJson.Contains("\"flipped\":{\"type\":\"boolean\"", StringComparison.Ordinal) && spec.Description.Contains("flipped", StringComparison.Ordinal),
            "railing.create takes flipped, the side of its path, as a boolean");
        var all = RevitCommandCatalogue.All.ToList();
        var arrayAt = all.FindIndex(candidate => candidate.Name == "element.array");
        Check(arrayAt >= 0 && all.Skip(arrayAt + 1).SequenceEqual(RevitCommandCatalogue.Railings.Concat(RevitCommandCatalogue.WallOpenings).Concat(RevitCommandCatalogue.WallAttaches).Concat(RevitCommandCatalogue.FoundationSlabs).Concat(RevitCommandCatalogue.Batch)), "All lists railing.create after element.array (P9-21), then wall_opening.create (P9-80), before command.batch");
        Check(RevitRailingCodes.TypeNotRailing == "type_not_railing" && RevitRailingCodes.HostNotFloor == "host_not_floor" && RevitRailingCodes.HostLevelMismatch == "host_level_mismatch"
            && RevitRailingCodes.HostNotStairOrRamp == "host_not_stair_or_ramp" && RevitRailingCodes.HostRefused == "railing_host_refused" && RevitRailingCodes.HostHasRailings == "host_has_railings"
            && RevitRailingCodes.All.SequenceEqual(new[] { "type_not_railing", "host_not_floor", "host_level_mismatch", "host_not_stair_or_ramp", "railing_host_refused", "host_has_railings" })
            && RevitRailingCodes.All.All(code => !RevitCommandCodes.ClientSide.Contains(code) && !RevitCommandCodes.ExecutorReserved.Contains(code) && code != RevitSlabEdgeCodes.TypeNotSlabEdge && code != RevitSlabEdgeCodes.EdgeNotFloorTopEdge),
            "a type that is not a railing type, a host that is not a floor, a host floor on another level, a host that is not a stair or ramp and Revit's refusal of one have codes of their own, never answered by the client");
        Check(RevitCommandCodes.PathNotContinuous == "path_not_continuous" && RevitCommandCodes.ClientSide.Contains(RevitCommandCodes.PathNotContinuous) && !RevitCommandCodes.ExecutorReserved.Contains(RevitCommandCodes.PathNotContinuous)
            && !RevitRailingCodes.All.Contains(RevitCommandCodes.PathNotContinuous), "a path with a gap has its own client-side code path_not_continuous (P9-24)");
        var root = RevitCommandPolicy.RepositoryRoot(AppContext.BaseDirectory);
        var contracts = root is null ? "" : File.ReadAllLines(Path.Combine(root, "docs", "contracts", "module-contracts.md")).FirstOrDefault(line => line.StartsWith("Railings (`RevitCommandCatalogue.Railings`", StringComparison.Ordinal)) ?? "";
        var undocumented = new[] { "`path_not_continuous`", "`railing.create_on_host", "`host_level_mismatch`", "`host_not_stair_or_ramp`", "`railing_host_refused`", "`host_has_railings`", "`flipped`", "`path_reversed`",
            "`position`", "`stringer`", "`rails`", "`top_rail`", "`handrail`", "`RailingPlacementPosition.Stringer`",
            "`position_requested`", "`position_verified`", "`position_value`", "`position_note`", "`host_railing_unique_id`", "`host_verified`", "`ContinuousRail.HostRailingId`", "`IsValidObject`" }.Where(text => !contracts.Contains(text, StringComparison.Ordinal)).ToArray();
        var clientCodes = root is null ? "" : File.ReadAllLines(Path.Combine(root, "docs", "contracts", "module-contracts.md")).FirstOrDefault(line => line.StartsWith("Client codes: ", StringComparison.Ordinal)) ?? "";
        Check(clientCodes.Contains("`path_not_continuous`", StringComparison.Ordinal), "the general client code list of module-contracts.md names path_not_continuous");
        // The gap is recognised by Connect's own detail, not by any args_invalid (P9-24 review).
        Check(RevitRoofExtrusionRules.GapDetail == "each segment must start where the previous one ends (within 0.5 mm), in order", "Connect names its gap refusal with a detail of its own");
        Check(contracts.Length > 0 && undocumented.Length == 0, "the railing paragraph of module-contracts.md documents the P9-24 codes, railing.create_on_host, the flipped side, the P9-27 position and rails and the P9-30 position evidence and rails re-read", string.Join(",", undocumented));
        // P9-30: the playbook's railing paragraph (from "- **Railings**" to the next "- **") names the position and its evidence.
        var playbook = root is null ? "" : File.ReadAllText(Path.Combine(root, "docs", "revit-playbook.md"));
        var railingsAt = playbook.IndexOf("- **Railings**", StringComparison.Ordinal);
        var nextAt = railingsAt < 0 ? -1 : playbook.IndexOf("\n- **", railingsAt + 1, StringComparison.Ordinal);
        var railingParagraph = railingsAt < 0 ? "" : nextAt < 0 ? playbook[railingsAt..] : playbook[railingsAt..nextAt];
        Check(new[] { "`position`", "`stringer`", "`treads`", "`position_verified`", "`rails`" }.All(text => railingParagraph.Contains(text, StringComparison.Ordinal)) && !railingParagraph.Contains("always on the treads", StringComparison.Ordinal),
            "the playbook railing paragraph names position (treads or stringer), position_verified and rails, and no longer says Place on Host is always on the treads (P9-30)", railingParagraph.Length > 0 ? "" : "paragraph not found");
        // P9-33: the playbook's position_note wording covers an undefined placement value, not only a missing one.
        Check(new[] { "`position_note`", "`position_value`", "no `RailingPlacementPosition` member", "names no element" }.All(text => railingParagraph.Contains(text, StringComparison.Ordinal)),
            "the playbook railing paragraph says position_note also covers a value that is no RailingPlacementPosition member (position_value) and that a rail whose host railing id names no element is rolled back (P9-33)", railingParagraph.Length > 0 ? "" : "paragraph not found");
        Check(RevitRailingRules.Command == Command && RevitRailingRules.MinSegments == 1 && RevitRailingRules.MaxSegments == 100 && RevitRailingRules.ConnectToleranceMm == 0.5 && RevitRailingRules.MinSegmentMm == 1.2 && RevitRailingRules.ToleranceMm == 0.5,
            "the railing bounds: 1 to 100 segments, joined within 0.5 mm, each at least 1.2 mm, read back within 0.5 mm");
    }

    static void Binding()
    {
        var bound = Accepts("a line, a centre arc and a line are accepted", With(With(Sample(), "base_offset_mm", 150), "host_floor_uid", FloorUid));
        Check(bound is { Level: "Level 1", Type: "Railing: 1100mm", Closed: false, HostFloorUid: FloorUid, Path.Count: 3 } && bound.BaseOffset is { } sent && Near(sent.Millimetres, 150)
            && bound.Path[0] is RailingPathLine first && At(first.Start, 0, 0) && At(first.End, 4000, 0)
            && bound.Path[1] is RailingPathArc { CounterClockwise: true } arc && At(arc.Start, 4000, 0) && At(arc.End, 5000, 1000) && At(arc.Mid, 4000 + Diagonal, 1000 - Diagonal) && At(arc.Center, 4000, 1000)
            && Near(arc.Radius.Millimetres, 1000) && Near(arc.Sweep.Degrees, 90)
            && bound.Path[2] is RailingPathLine last && At(last.Start, 5000, 1000) && At(last.End, 5000, 3000),
            "level, type, the path in order (the arc with its centre, midpoint, radius and sweep), the base offset and the host bind", bound?.ToString() ?? "");
        var plain = Accepts("no offset and no host", Sample());
        Check(plain is { HostFloorUid: null, BaseOffset: null }, "an omitted base offset binds as none (Revit's value is kept) and an omitted host as none");
        var through = Accepts("the same arc through its midpoint", Request(L(0, 0, 4000, 0), A(4000, 0, 5000, 1000, 4000 + Diagonal, 1000 - Diagonal), L(5000, 1000, 5000, 3000)));
        Check(through?.Path[1] is RailingPathArc { CounterClockwise: true } same && At(same.Center, 4000, 1000, 1e-6) && Near(same.Radius.Millimetres, 1000, 1e-6) && At(same.Mid, 4000 + Diagonal, 1000 - Diagonal, 1e-6),
            "a three-point arc binds to the same centre, radius and midpoint as the centre arc");
        // Clockwise seen from above: (0,0) to (2000,0) over the top through (1000,1000); centre (1000,0), midpoint (1000,1000).
        var clockwise = Accepts("a clockwise arc", Request(A(0, 0, 2000, 0, 1000, 1000)));
        Check(clockwise?.Path[0] is RailingPathArc { CounterClockwise: false } cw && At(cw.Center, 1000, 0, 1e-6) && At(cw.Mid, 1000, 1000, 1e-6), "a clockwise arc keeps its turn and midpoint");
        Accepts("a single line 1.2 mm long", Request(L(0, 0, 1.2, 0)));
        Rejects("a line 1.1 mm long", Request(L(0, 0, 1.1, 0)), RevitCommandCodes.CurveTooShort, "args.path[0]");
        Rejects("an arc 1 mm long", Request(C(0, 0, 100, 0, 0.5)), RevitCommandCodes.CurveTooShort, "args.path[0]");
        Rejects("a collinear three-point arc", Request(A(0, 0, 2000, 0, 1000, 0)), RevitCommandCodes.ArcCollinear, "args.path[0]");
        Rejects("an arc of a full turn", Request(C(0, 0, 1000, 0, 360)), RevitCommandCodes.ArcSweepInvalid, "args.path[0]");
        Rejects("an empty path", Request(), RevitCommandCodes.ArgsInvalid, "args.path");
        var zigzag = Enumerable.Range(0, 100).Select(i => L(i * 100, i % 2 * 100, (i + 1) * 100, (i + 1) % 2 * 100)).ToArray();
        Check(Accepts("100 segments", Request(zigzag)) is { Path.Count: 100 }, "100 segments bind");
        Rejects("101 segments", Request(zigzag.Append(L(10000, 0, 10100, 100)).ToArray()), RevitCommandCodes.ArgsInvalid, "args.path");
        Rejects("no level", With(Sample(), "level", null), RevitCommandCodes.ArgsInvalid, "args.level");
        Rejects("no type", With(Sample(), "type", null), RevitCommandCodes.ArgsInvalid, "args.type");
        Rejects("a segment of another kind", Request(new JsonObject { ["kind"] = "spline", ["start"] = Xy(0, 0), ["end"] = Xy(10, 0) }), RevitCommandCodes.ArgsInvalid, "args.path[0].kind");
        Rejects("a point beyond Revit's limit", Request(L(0, 0, 9_144_001, 0)), RevitCommandCodes.LengthInvalid, "args.path[0].end[0]");
        Rejects("a base offset beyond Revit's limit", With(Sample(), "base_offset_mm", -9_144_001), RevitCommandCodes.LengthInvalid, "args.base_offset_mm");
        Rejects("a base offset that is not a number", With(Sample(), "base_offset_mm", "100"), RevitCommandCodes.ArgsInvalid, "args.base_offset_mm");
        Rejects("a host given by name", With(Sample(), "host_floor_uid", "Floor 1"), RevitCommandCodes.ArgsInvalid, "args.host_floor_uid");
        Rejects("an unknown member", With(Sample(), "closed", true), RevitCommandCodes.ArgsInvalid, "args.closed");
        Check(Accepts("a negative base offset", With(Sample(), "base_offset_mm", -300)) is { } negative && negative.BaseOffset?.Millimetres is { } down && Near(down, -300), "a negative base offset binds");
        Check(plain is { Flipped: false } && Accepts("flipped", With(Sample(), "flipped", true)) is { Flipped: true } && Accepts("flipped false", With(Sample(), "flipped", false)) is { Flipped: false },
            "flipped binds as sent and an omitted flipped as false (P9-24)");
        Rejects("flipped that is not a boolean", With(Sample(), "flipped", "yes"), RevitCommandCodes.ArgsInvalid, "args.flipped");
    }

    static void Paths()
    {
        // Continuity: a start 0.4 mm from the previous end is snapped onto it; 0.6 mm is a gap.
        var snapped = Accepts("a start 0.4 mm from the previous end", Request(L(0, 0, 4000, 0), L(4000.4, 0, 4000.4, 2000)));
        Check(snapped?.Path[1] is RailingPathLine next && At(next.Start, 4000, 0) && At(next.End, 4000.4, 2000) && snapped.Closed == false, "a start within 0.5 mm is snapped onto the previous end; the end stays");
        Rejects("a start 0.6 mm from the previous end", Request(L(0, 0, 4000, 0), L(4000.6, 0, 4000.6, 2000)), RevitCommandCodes.PathNotContinuous, "args.path[1]", "not continuous");
        Rejects("segments out of order", Request(L(0, 0, 4000, 0), L(5000, 1000, 5000, 3000), C(4000, 1000, 1000, -90, 0)), RevitCommandCodes.PathNotContinuous, "args.path[1]", "not continuous");
        Rejects("an arc that does not start where the line ends", Request(L(0, 0, 4000, 0), C(4000, 1010, 1000, -90, 0)), RevitCommandCodes.PathNotContinuous, "args.path[1]", "10 mm away");
        Rejects("a gap names Connect's own detail", Request(L(0, 0, 4000, 0), L(4000.6, 0, 4000.6, 2000)), RevitCommandCodes.PathNotContinuous, "args.path[1]", RevitRoofExtrusionRules.GapDetail);
        // Snapping (3999.6,0)-(4001,0) onto (4000,0) leaves 1 mm.
        Rejects("a segment snapped below 1.2 mm", Request(L(0, 0, 4000, 0), L(3999.6, 0, 4001, 0)), RevitCommandCodes.CurveTooShort, "args.path[1]");
        // Self-intersection: (4000,2000)-(2000,-1000) crosses the first line at (2666.7, 0).
        Rejects("a path crossing itself", Request(L(0, 0, 4000, 0), L(4000, 0, 4000, 2000), L(4000, 2000, 2000, -1000)), RevitCommandCodes.BoundarySelfIntersecting, "args.path[2]", "segments 0 and 2");
        Rejects("a path folding back on itself", Request(L(0, 0, 4000, 0), L(4000, 0, 2000, 0)), RevitCommandCodes.BoundarySelfIntersecting, "args.path[1]");
        Rejects("a line passing 1 mm from an earlier one", Request(L(0, 0, 4000, 0), L(4000, 0, 4000, 2000), L(4000, 2000, 2000, 2000), L(2000, 2000, 2000, 1)), RevitCommandCodes.BoundarySelfIntersecting, "args.path[3]");
        Rejects("an arc crossing an earlier line", Request(L(0, 0, 4000, 0), L(4000, 0, 4000, 1000), A(4000, 1000, 2000, 1000, 3000, -1000)), RevitCommandCodes.BoundarySelfIntersecting, "args.path[2]");
        // Closed: the last end back on the first start.
        var rectangle = Accepts("a closed rectangle", Rectangle());
        Check(rectangle is { Closed: true, Path.Count: 4 } && At(rectangle.Path[3].End, 0, 0), "a path whose last end is its first start is closed");
        var nearly = Accepts("a last end 0.42 mm from the first start", Request(L(0, 0, 4000, 0), L(4000, 0, 4000, 3000), L(4000, 3000, 0, 3000), L(0, 3000, 0.3, 0.3)));
        Check(nearly is { Closed: true } && At(nearly.Path[3].End, 0, 0) && At(nearly.Path[3].Start, 0, 3000), "a last end within 0.5 mm of the first start closes the path and is snapped onto it");
        // 0.8 mm: open, and its last end lies on the first line.
        Rejects("a last end 0.8 mm from the first start", Request(L(0, 0, 4000, 0), L(4000, 0, 4000, 3000), L(4000, 3000, 0, 3000), L(0, 3000, 0.8, 0)), RevitCommandCodes.BoundarySelfIntersecting, "args.path[3]");
        var circle = Accepts("a circle of two half arcs", Request(C(0, 0, 1000, 0, 180), C(0, 0, 1000, 180, 360)));
        Check(circle is { Closed: true, Path.Count: 2 }, "two half arcs make a closed circle");
        var d = Accepts("a D of an arc and its chord", Request(A(0, 0, 2000, 0, 1000, 1000), L(2000, 0, 0, 0)));
        Check(d is { Closed: true, Path.Count: 2 }, "an arc closed by its chord is a closed path");
        Rejects("a line there and back", Request(L(0, 0, 1000, 0), L(1000, 0, 0, 0)), RevitCommandCodes.BoundarySelfIntersecting, "args.path[1]");
        Rejects("a closed figure eight", Request(L(0, 0, 2000, 2000), L(2000, 2000, 2000, 0), L(2000, 0, 0, 2000), L(0, 2000, 0, 0)), RevitCommandCodes.BoundarySelfIntersecting, "args.path[2]");
        // Closed paths keep the extrusion roof's open-profile rule: a closed roof profile is still refused there.
        Refuses("an extrusion roof profile still refuses a closed profile", () => Parse("roof.create_extrusion", new JsonObject
        {
            ["level"] = "Level 1", ["type"] = "Generic - 400mm", ["plane"] = new JsonObject { ["start"] = Xy(0, 0), ["end"] = Xy(6000, 0) },
            ["profile"] = new JsonArray(L(0, 0, 3000, 1000), L(3000, 1000, 6000, 0), L(6000, 0, 0, 0)), ["extrusion_start_mm"] = 0, ["extrusion_end_mm"] = 4000,
        }), RevitCommandCodes.ArgsInvalid, "args.profile", "closed");
        Check(RevitRailingRules.LengthMm(new RailingPathLine(P2(0, 0), P2(3000, 4000))) == 5000, "a line's length");
    }

    static Point2 P2(double x, double y) => new(Length.FromMillimetres(x), Length.FromMillimetres(y));

    static void ClientPath()
    {
        var policy = new RevitCommandPolicy(new[] { @"C:\Repo\.bim\native-runs" });
        var forwarded = new List<string>();
        string? Transport(string pipe, string line) { forwarded.Add(line); return null; }
        var noLinks = new RevitFileSystemProbe(_ => false, _ => null);
        Check(RevitCommandService.Run("bim-agentic-os-2025-4242", Envelope(Command, Sample()).ToJsonString(), policy, Transport, noLinks).Forwarded && forwarded.Count == 1, "railing.create on an enabled copy is forwarded");
        var refused = RevitCommandService.Run("bim-agentic-os-2025-4242", Envelope(Command, Sample(), RealPath).ToJsonString(), policy, Transport, noLinks);
        Check(refused.IsError && !refused.Forwarded && forwarded.Count == 1 && (string?)JsonNode.Parse(refused.Line)!["code"] == RevitCommandCodes.DocumentNotEnabled, "railing.create on a real project is document_not_enabled and never forwarded", refused.Line);
        var gap = RevitCommandService.Run("bim-agentic-os-2025-4242", Envelope(Command, Request(L(0, 0, 4000, 0), L(4010, 0, 4010, 2000))).ToJsonString(), policy, Transport, noLinks);
        Check(gap.IsError && !gap.Forwarded && forwarded.Count == 1 && (string?)JsonNode.Parse(gap.Line)!["code"] == RevitCommandCodes.PathNotContinuous, "a path that is not continuous is refused path_not_continuous before the pipe", gap.Line);
        Check(RevitCommandService.Run("bim-agentic-os-2025-4242", Envelope(OnHost, OnHostRequest()).ToJsonString(), policy, Transport, noLinks).Forwarded && forwarded.Count == 2, "railing.create_on_host on an enabled copy is forwarded");
        var onReal = RevitCommandService.Run("bim-agentic-os-2025-4242", Envelope(OnHost, OnHostRequest(), RealPath).ToJsonString(), policy, Transport, noLinks);
        Check(onReal.IsError && !onReal.Forwarded && forwarded.Count == 2 && (string?)JsonNode.Parse(onReal.Line)!["code"] == RevitCommandCodes.DocumentNotEnabled, "railing.create_on_host on a real project is document_not_enabled and never forwarded", onReal.Line);
        JsonObject Batch(JsonObject args) => new() { ["steps"] = new JsonArray(new JsonObject { ["operation_id"] = "s-0", ["command"] = Command, ["args"] = args }) };
        Check(RevitCommandProtocol.Parse(Envelope("command.batch", Batch(Rectangle())).ToJsonString()).Args is CommandBatchArgs { Steps: [{ Args: RailingCreateArgs { Closed: true } }] }, "railing.create binds as a command.batch step");
        JsonObject OnHostBatch() => new() { ["steps"] = new JsonArray(new JsonObject { ["operation_id"] = "s-0", ["command"] = OnHost, ["args"] = OnHostRequest() }) };
        Check(RevitCommandProtocol.Parse(Envelope("command.batch", OnHostBatch()).ToJsonString()).Args is CommandBatchArgs { Steps: [{ Args: RailingOnHostArgs { Host: StairUid } }] }, "railing.create_on_host binds as a command.batch step");
        Refuses("a gap is refused under its step", () => RevitCommandProtocol.Parse(Envelope("command.batch", Batch(Request(L(0, 0, 4000, 0), L(4010, 0, 4010, 2000)))).ToJsonString()),
            RevitCommandCodes.PathNotContinuous, "args.steps[0].args.path[1]");
        Refuses("a crossing path is refused under its step", () => RevitCommandProtocol.Parse(Envelope("command.batch", Batch(Request(L(0, 0, 4000, 0), L(4000, 0, 4000, 2000), L(4000, 2000, 2000, -1000)))).ToJsonString()),
            RevitCommandCodes.BoundarySelfIntersecting, "args.steps[0].args.path[2]");
    }

    static void Symbols()
    {
        Check(RevitFamilyRules.SymbolCategories.Contains("railing") && RevitFamilyRules.Railing == "railing" && RevitFamilyRules.BuiltInCategory("railing") == "OST_StairsRailing" && RevitFamilyRules.FriendlyCategory("OST_StairsRailing") == "railing"
            && !RevitFamilyRules.PlaceableCategories.Contains("railing"), "query.family_symbols lists railing types (OST_StairsRailing); family_instance.place does not place them");
        Check(RevitCommandProtocol.Parse(Envelope("query.family_symbols", new JsonObject { ["category"] = "railing" }).ToJsonString()).Args is FamilySymbolQueryArgs { Category: "railing" }, "query.family_symbols binds category railing");
        Check(RevitCommandCatalogue.Find("query.family_symbols")!.Description.Contains("railing types (category railing)", StringComparison.Ordinal), "query.family_symbols says it lists railing types");
        var rows = JsonNode.Parse(CommandReadback.SymbolsJson("railing", new[] { new SymbolRow("Railing", "1100mm", TypeUid, true, false) }))!;
        var row = rows["family_symbols"]![0]!;
        Check((string?)rows["category"] == "railing" && (string?)row["reference"] == "Railing: 1100mm" && (string?)row["unique_id"] == TypeUid && row.AsObject().ContainsKey("placement_type") == false,
            "a railing type row has its Family: Type reference and no placement type", rows.ToJsonString());
    }

    static JsonObject OnHostRequest(string host = StairUid) => new() { ["host_uid"] = host, ["type"] = "Railing: 1100mm" };

    static RailingTypeCandidate[] TypeCandidates() => new[]
    {
        new RailingTypeCandidate(TypeUid, "1100mm", "Railing", true, "Railings type"),
        new RailingTypeCandidate(OtherTypeUid, "900mm Pipe", "Railing", true, "Railings type"),
        new RailingTypeCandidate(FloorTypeUid, "Generic 150mm", "Floor", false, "Floors type"),
        new RailingTypeCandidate(WallTypeUid, "900mm Pipe", "Basic Wall", false, "Walls type"),
    };

    static void Types()
    {
        var types = TypeCandidates();
        int Pick(string reference) { try { return CommandRulesRailing.PickType(types, reference); } catch (RevitCommandException) { return -1; } }
        Check(Pick("Railing: 1100mm") == 0 && Pick("1100mm") == 0 && Pick(OtherTypeUid.ToUpperInvariant()) == 1, "a railing type is picked by Family: Type, name or UniqueId");
        Check(Pick("900mm Pipe") == 1, "a wall type of the same name does not make a railing type ambiguous");
        void RefusesType(string name, string reference, string code, string detail) => Refuses(name, () => CommandRulesRailing.PickType(types, reference), code, "args.type", detail);
        RefusesType("a floor type by UniqueId", FloorTypeUid, RevitRailingCodes.TypeNotRailing, "Floors type, not a railing type");
        RefusesType("a floor type by name", "Floor: Generic 150mm", RevitRailingCodes.TypeNotRailing, "category railing");
        RefusesType("a missing type", "Railing: Nothing", RevitCommandCodes.ReferenceNotFound, "Nothing");
        RefusesType("a missing UniqueId", RailingUid, RevitCommandCodes.ReferenceNotFound, RailingUid);
        var twins = types.Append(new RailingTypeCandidate(RailingUid, "1100mm", "Railing Copy", true, "Railings type")).ToArray();
        Refuses("an ambiguous railing type name", () => CommandRulesRailing.PickType(twins, "1100mm"), RevitCommandCodes.ReferenceNotFound, "args.type", "2 railing types match");
    }

    static void Hosts()
    {
        Refuses("a wall as host", () => CommandRulesRailing.CheckHost(WallUid, "Wall (Walls)"), RevitRailingCodes.HostNotFloor, "args.host_floor_uid", "Wall (Walls), not a floor");
        Check(Thrown(() => CommandRulesRailing.CheckHost(FloorUid, null)) is null, "a floor is a host");
        var refused = CommandRulesRailing.HostRefused(FloorUid, "The host is not valid.");
        Check(refused.Code == RevitRailingCodes.HostNotFloor && refused.Field == "args.host_floor_uid" && (refused.Detail ?? "").Contains("Revit refused floor " + FloorUid, StringComparison.Ordinal) && (refused.Detail ?? "").Contains("The host is not valid.", StringComparison.Ordinal),
            "Revit's own refusal of a floor as host is host_not_floor with Revit's words", refused.Detail ?? "");
    }

    static PlanPoint P(double x, double y) => new(x, y);
    static ObservedRailingCurve OL(double x0, double y0, double x1, double y1) => new("line", P(x0, y0), P(x1, y1), null, null, null);
    static ObservedRailingCurve OA(double x0, double y0, double x1, double y1, double mx, double my, double cx, double cy, double radius, PlanPoint? quarter = null, PlanPoint? threeQuarter = null) => new("arc", P(x0, y0), P(x1, y1), P(mx, my), P(cx, cy), radius, quarter, threeQuarter);
    // A curve read the other way round: its ends swap and it meets its three-quarter point first.
    static ObservedRailingCurve Reverse(ObservedRailingCurve curve) => curve with { Start = curve.End, End = curve.Start, Quarter = curve.ThreeQuarter, ThreeQuarter = curve.Quarter };
    // The sample arc runs counter-clockwise about (4000,1000) from -90 to 0 degrees: a quarter of its length is at -67.5
    // degrees, (4000 + 382.683, 1000 - 923.880); three quarters at -22.5 degrees, (4000 + 923.880, 1000 - 382.683).
    const double Cos675 = 382.68343236508977, Sin675 = 923.87953251128676;
    static readonly PlanPoint SampleQuarter = new(4000 + Cos675, 1000 - Sin675), SampleThreeQuarter = new(4000 + Sin675, 1000 - Cos675);
    // The sample path as Revit would give it back.
    static ObservedRailingCurve[] SamplePath() => new[] { OL(0, 0, 4000, 0), OA(4000, 0, 5000, 1000, 4000 + Diagonal, 1000 - Diagonal, 4000, 1000, 1000, SampleQuarter, SampleThreeQuarter), OL(5000, 1000, 5000, 3000) };
    static ObservedRailingCurve[] RectanglePath() => new[] { OL(0, 0, 4000, 0), OL(4000, 0, 4000, 3000), OL(4000, 3000, 0, 3000), OL(0, 3000, 0, 0) };

    static void Matches(string name, string? mismatch) => Check(mismatch is null, name, mismatch ?? "");
    static void Differs(string name, string? mismatch, string text) => Check(mismatch is not null && mismatch.Contains(text, StringComparison.Ordinal), name, mismatch ?? "matched");

    static void Compare()
    {
        var sample = Safe("sample binds", () => Parse(Command, Sample()) as RailingCreateArgs);
        var rectangle = Safe("rectangle binds", () => Parse(Command, Rectangle()) as RailingCreateArgs);
        if (sample is null || rectangle is null) { Check(false, "the railing path comparison needs the sample and the rectangle bound"); return; }
        var expected = CommandRulesRailing.Expected(sample.Path);
        Check(expected.Count == 3 && expected[1] is { Kind: "arc", Mid: { } mid, Center: { } center, RadiusMm: { } radius } && Near(mid.X, 4000 + Diagonal) && Near(mid.Y, 1000 - Diagonal) && Near(center.X, 4000) && Near(center.Y, 1000) && Near(radius, 1000)
            && expected[0] is { Kind: "line", Mid: null } && Near(expected[2].End.Y, 3000), "the expected curves are the path asked for, arcs with their midpoint, centre and radius");
        string? Path(RailingCreateArgs args, IReadOnlyList<ObservedRailingCurve> observed) => CommandRulesRailing.ComparePath(args.Path, args.Closed, observed);
        var seen = SamplePath();
        Matches("the path as asked matches", Path(sample, seen));
        Matches("every curve 0.4 mm off matches", Path(sample, new[] { OL(0.4, 0, 4000, 0.4), OA(4000, 0.4, 5000.4, 1000, 4000 + Diagonal + 0.4, 1000 - Diagonal, 4000, 1000, 1000, P(SampleQuarter.X + 0.4, SampleQuarter.Y), P(SampleThreeQuarter.X, SampleThreeQuarter.Y - 0.4)), OL(5000, 1000.4, 5000.4, 3000) }));
        Check(expected[1] is { Quarter: { } q1, ThreeQuarter: { } q3 } && Near(q1.X, SampleQuarter.X) && Near(q1.Y, SampleQuarter.Y) && Near(q3.X, SampleThreeQuarter.X) && Near(q3.Y, SampleThreeQuarter.Y) && expected[0].Quarter is null,
            "an expected arc carries its quarter and three-quarter points; a line none");
        Differs("an arc whose quarter points cannot be read is a mismatch", Path(sample, new[] { seen[0], seen[1] with { Quarter = null }, seen[2] }), "quarter points cannot be read");
        // A half circle over the top, (0,0) to (2000,0) through (1000,1000), clockwise about (1000,0): its quarter points are
        // (1000 - 707.107, 707.107) and (1000 + 707.107, 707.107). A wide curve through the same ends and midpoint whose
        // quarter point is 0.9 mm off is not that arc.
        var half = Safe("half circle binds", () => Parse(Command, Request(A(0, 0, 2000, 0, 1000, 1000))) as RailingCreateArgs);
        if (half is not null)
        {
            var round = OA(0, 0, 2000, 0, 1000, 1000, 1000, 0, 1000, P(1000 - Diagonal, Diagonal), P(1000 + Diagonal, Diagonal));
            Matches("the half circle read back matches", Path(half, new[] { round }));
            Matches("the half circle read back the other way round matches", Path(half, new[] { Reverse(round) }));
            Differs("a wide arc through the same ends and midpoint but off at a quarter is a mismatch", Path(half, new[] { round with { Quarter = P(1000 - Diagonal, Diagonal + 0.9) } }), "path curve 0 passes through (292.893, 708.007) at a quarter of its length");
            Differs("a wide arc off at three quarters is a mismatch", Path(half, new[] { round with { ThreeQuarter = P(1000 + Diagonal + 0.6, Diagonal) } }), "at three quarters of its length");
            // Nearly a full circle about (0,1000), radius 1000, counter-clockwise from (0,0) through 359.98 degrees: its two
            // ends lie 0.35 mm apart, so both end orders fit and only its quarter points tell which way it runs.
            static PlanPoint On(double degrees) => new(1000 * Math.Cos(degrees * Math.PI / 180), 1000 + 1000 * Math.Sin(degrees * Math.PI / 180));
            const double sweep = 359.98;
            static Point2 Q(PlanPoint p) => new(Length.FromMillimetres(p.X), Length.FromMillimetres(p.Y));
            var loop = new RailingPathArc(Q(On(-90)), Q(On(-90 + sweep)), Q(On(-90 + sweep / 2)), Q(new PlanPoint(0, 1000)), Length.FromMillimetres(1000), Angle.FromDegrees(sweep), true);
            var ring = new ObservedRailingCurve("arc", On(-90), On(-90 + sweep), On(-90 + sweep / 2), new PlanPoint(0, 1000), 1000, On(-90 + sweep / 4), On(-90 + sweep * 3 / 4));
            Matches("a nearly closed arc read back as asked matches", CommandRulesRailing.ComparePath(new[] { loop }, false, new[] { ring }));
            Matches("a nearly closed arc read back the other way round matches", CommandRulesRailing.ComparePath(new[] { loop }, false, new[] { Reverse(ring) }));
            Differs("a nearly closed arc with its quarter points crossed over is a mismatch", CommandRulesRailing.ComparePath(new[] { loop }, false, new[] { ring with { Quarter = ring.ThreeQuarter } }), "at three quarters of its length");
            Differs("a reversed arc whose quarter points were not swapped is a mismatch", Path(half, new[] { round with { Start = round.End, End = round.Start, Quarter = P(1000 - Diagonal, Diagonal), ThreeQuarter = P(1000 + Diagonal, Diagonal) } }), "at a quarter of its length");
        }
        Matches("each curve running the other way matches", Path(sample, seen.Select(Reverse).ToArray()));
        Matches("the whole path in reverse matches", Path(sample, Enumerable.Reverse(seen).Select(Reverse).ToArray()));
        Differs("an end 0.6 mm off is a mismatch", Path(sample, new[] { OL(0, 0.6, 4000, 0), seen[1], seen[2] }), "path curve 0 runs from (0, 0.6) to (4000, 0), expected (0, 0) to (4000, 0)");
        Differs("an arc bulging the other way is a mismatch", Path(sample, new[] { seen[0], seen[1] with { Mid = P(5000 - Diagonal, Diagonal) }, seen[2] }), "path curve 1 passes through (4292.893, 707.107) halfway");
        Differs("an arc read without a midpoint is a mismatch", Path(sample, new[] { seen[0], seen[1] with { Mid = null }, seen[2] }), "midpoint cannot be read");
        Differs("a line instead of the arc is a mismatch", Path(sample, new[] { seen[0], OL(4000, 0, 5000, 1000), seen[2] }), "path curve 1 is a line, expected an arc");
        Differs("a spline is named by its class", Path(sample, new[] { seen[0], seen[1] with { Kind = "NurbSpline" }, seen[2] }), "path curve 1 is a NurbSpline, expected an arc");
        Differs("a curve missing is a mismatch", Path(sample, seen.Take(2).ToArray()), "the railing path has 2 curves, expected 3");
        Differs("a curve more is a mismatch", Path(sample, seen.Append(OL(5000, 3000, 6000, 3000)).ToArray()), "has 4 curves, expected 3");
        Differs("an open path started elsewhere is a mismatch", Path(sample, new[] { seen[1], seen[2], seen[0] }), "path curve 0 is an arc, expected a line");
        var square = RectanglePath();
        Matches("the rectangle as asked matches", Path(rectangle, square));
        Matches("the rectangle from its third corner matches", Path(rectangle, square.Skip(2).Concat(square.Take(2)).ToArray()));
        Matches("the rectangle the other way round matches", Path(rectangle, Enumerable.Reverse(square).Select(Reverse).ToArray()));
        Differs("the rectangle with a corner moved is a mismatch", Path(rectangle, new[] { square[0], OL(4000, 0, 4000, 3001), OL(4000, 3001, 0, 3000), square[3] }), "path curve 1 runs from");
        Check(CommandRulesRailing.IsClosed(square) && CommandRulesRailing.IsClosed(square.Select(Reverse).ToArray()) && !CommandRulesRailing.IsClosed(seen) && !CommandRulesRailing.IsClosed(seen.Take(1).ToArray())
            && !CommandRulesRailing.IsClosed(Array.Empty<ObservedRailingCurve>()) && CommandRulesRailing.IsClosed(new[] { OA(1000, 0, -1000, 0, 0, 1000, 0, 0, 1000), OA(-1000, 0, 1000, 0, 0, -1000, 0, 0, 1000) }),
            "a path read back is closed when its ends pair up within 0.5 mm, whatever way each curve runs");
    }

    static ObservedRailing Seen(IReadOnlyList<ObservedRailingCurve>? path = null) => new(RailingUid, TypeUid, LevelUid, 150, null, path ?? SamplePath(), false);

    static void Readback()
    {
        var args = Safe("sample binds", () => Parse(Command, With(Sample(), "base_offset_mm", 150)) as RailingCreateArgs);
        var hosted = Safe("hosted sample binds", () => Parse(Command, With(Sample(), "host_floor_uid", FloorUid)) as RailingCreateArgs);
        if (args is null || hosted is null) { Check(false, "the railing readback needs the sample bound"); return; }
        string? Compare(ObservedRailing observed, RailingCreateArgs? request = null, string? host = null) => CommandReadbackRailing.Railing(request ?? args, LevelUid, TypeUid, host, observed);
        Matches("a railing read back as requested matches", Compare(Seen()));
        Matches("a base offset 0.005 mm off matches", Compare(Seen() with { BaseOffsetMm = 150.005 }));
        Differs("another base offset is a mismatch", Compare(Seen() with { BaseOffsetMm = 0 }), "base offset is 0 mm, expected 150");
        Differs("an unreadable base offset is a mismatch", Compare(Seen() with { BaseOffsetMm = null }), "base offset cannot be read");
        Differs("another type is a mismatch", Compare(Seen() with { TypeUid = OtherTypeUid }), "railing type is " + OtherTypeUid + ", expected " + TypeUid);
        Differs("an unreadable type is a mismatch", Compare(Seen() with { TypeUid = null }), "unreadable");
        Matches("a type UniqueId in other capitals matches", Compare(Seen() with { TypeUid = TypeUid.ToUpperInvariant() }));
        Differs("another level is a mismatch", Compare(Seen() with { LevelUid = OtherLevelUid }), "base level is " + OtherLevelUid + ", expected " + LevelUid);
        Differs("an unreadable level is a mismatch", Compare(Seen() with { LevelUid = null }), "base level is unreadable");
        Differs("a path off by 0.6 mm is a mismatch", Compare(Seen(new[] { OL(0, 0, 4000.6, 0) }.Concat(SamplePath().Skip(1)).ToArray())), "path curve 0");
        var unhosted = Seen() with { BaseOffsetMm = 0 };
        Matches("a hosted railing read back on its floor matches", Compare(unhosted with { HostUid = FloorUid.ToUpperInvariant() }, hosted, FloorUid));
        Differs("a railing left without its host is a mismatch", Compare(unhosted, hosted, FloorUid), "has no host, expected floor " + FloorUid);
        Differs("a railing on another floor is a mismatch", Compare(unhosted with { HostUid = OtherFloorUid }, hosted, FloorUid), "hosted by " + OtherFloorUid + ", expected floor " + FloorUid);
        Differs("a host Revit gives that was not asked for is a mismatch", Compare(Seen() with { HostUid = OtherFloorUid }), "hosted by " + OtherFloorUid + ", which was not asked for");
        Matches("without a base offset in the request Revit's offset is reported, not compared", Compare(Seen() with { BaseOffsetMm = 37 }, args with { BaseOffset = null }));
        Matches("without a base offset in the request an unreadable offset is no mismatch", Compare(Seen() with { BaseOffsetMm = null }, args with { BaseOffset = null }));
        var rectangle = Safe("rectangle binds", () => Parse(Command, Rectangle()) as RailingCreateArgs);
        if (rectangle is null) return;
        Matches("a closed railing read back closed matches", Compare(Seen(RectanglePath()) with { BaseOffsetMm = 0 }, rectangle));
        Differs("a path read back open when asked closed is a mismatch", Compare(Seen(SamplePath()) with { BaseOffsetMm = 0 }, args with { Closed = true, BaseOffset = Length.FromMillimetres(0) }), "path is open, expected closed");
    }

    // The base offset is written only when sent and different from Revit's value; a read-only one is refused only then.
    static void Offsets()
    {
        bool? Writes(double? requested, double? current, bool readOnly, bool exists = true) { try { return CommandRulesRailing.WritesOffset(requested is { } r ? Length.FromMillimetres(r) : null, exists, current, readOnly); } catch (RevitCommandException) { return null; } }
        Check(Writes(null, 0, true) == false && Writes(null, null, true) == false && Writes(null, null, true, exists: false) == false, "a base offset not sent is never written, whatever Revit has");
        Check(Writes(0, 0.004, true) == false && Writes(150, 150.009, true) == false, "a read-only base offset that already has the value sent (within 0.01 mm) is not written and not refused");
        Check(Writes(150, 0, false) == true && Writes(-20, 0.02, false) == true, "a writable base offset that differs is written");
        Refuses("a read-only base offset that differs is refused", () => CommandRulesRailing.WritesOffset(Length.FromMillimetres(150), true, 0, true), RevitCommandCodes.TransactionFailed, "args.base_offset_mm", "read-only at 0 mm");
        Refuses("a missing base offset parameter is refused when an offset is sent", () => CommandRulesRailing.WritesOffset(Length.FromMillimetres(150), false, null, false), RevitCommandCodes.TransactionFailed, "args.base_offset_mm", "no Base Offset parameter");
        Check(Writes(150, null, false) == true, "a writable base offset with no value to read is written (the readback checks it)");
        Refuses("a read-only base offset with no value to read is refused when an offset is sent", () => CommandRulesRailing.WritesOffset(Length.FromMillimetres(150), true, null, true), RevitCommandCodes.TransactionFailed, "args.base_offset_mm", "read-only, with no value to read");
    }

    static void Json()
    {
        var json = JsonNode.Parse(CommandReadbackRailing.RailingJson(Seen() with { HostUid = FloorUid }))!["railing"]!;
        var path = json["path"]!.AsArray();
        Check((string?)json["unique_id"] == RailingUid && (string?)json["type_unique_id"] == TypeUid && (string?)json["level_unique_id"] == LevelUid && (double?)json["base_offset_mm"] == 150 && (string?)json["host_unique_id"] == FloorUid
            && (bool?)json["closed"] == false && path.Count == 3 && (string?)path[0]!["kind"] == "line" && path[0]!["start"]!.ToJsonString() == "[0,0]" && path[0]!["end"]!.ToJsonString() == "[4000,0]" && !path[0]!.AsObject().ContainsKey("mid")
            && (string?)path[1]!["kind"] == "arc" && path[1]!["center"]!.ToJsonString() == "[4000,1000]" && (double?)path[1]!["radius_mm"] == 1000 && Near((double)path[1]!["mid"]![0]!, 4000 + Diagonal, 1e-3) && Near((double)path[1]!["mid"]![1]!, 1000 - Diagonal, 1e-3)
            && path[2]!["end"]!.ToJsonString() == "[5000,3000]" && Near((double)path[1]!["quarter"]![0]!, SampleQuarter.X, 1e-3) && Near((double)path[1]!["three_quarter"]![1]!, SampleThreeQuarter.Y, 1e-3) && !path[0]!.AsObject().ContainsKey("quarter"),
            "readback JSON: the railing, its type, level, base offset, host, closed flag and every path curve as read", json.ToJsonString());
        Check(json.AsObject().ContainsKey("flipped") && (bool?)json["flipped"] == false && json.AsObject().ContainsKey("path_reversed") && json["path_reversed"] is null,
            "readback JSON reports Revit's Flipped as read, and path_reversed as null when not worked out (P9-24)", json.ToJsonString());
        var turned = JsonNode.Parse(CommandReadbackRailing.RailingJson(Seen() with { Flipped = true }, true))!["railing"]!;
        Check((bool?)turned["flipped"] == true && (bool?)turned["path_reversed"] == true, "readback JSON reports flipped and a path Revit gives back reversed", turned.ToJsonString());
        var closed = JsonNode.Parse(CommandReadbackRailing.RailingJson(Seen(RectanglePath())))!["railing"]!;
        Check((bool?)closed["closed"] == true && closed["path"]!.AsArray().Count == 4, "a closed path read back is reported closed", closed.ToJsonString());
        var unread = JsonNode.Parse(CommandReadbackRailing.RailingJson(new ObservedRailing(RailingUid, null, null, null, null, new[] { SamplePath()[1] with { Mid = null, Center = null, RadiusMm = null, Quarter = null, ThreeQuarter = null } })))!["railing"]!;
        Check(unread["type_unique_id"] is null && unread.AsObject().ContainsKey("type_unique_id") && unread["level_unique_id"] is null && unread.AsObject().ContainsKey("level_unique_id") && unread["base_offset_mm"] is null && unread.AsObject().ContainsKey("base_offset_mm")
            && unread["host_unique_id"] is null && unread.AsObject().ContainsKey("host_unique_id") && unread["flipped"] is null && unread.AsObject().ContainsKey("flipped") && unread["path"]![0]!["mid"] is null && unread["path"]![0]!.AsObject().ContainsKey("mid") && unread["path"]![0]!["radius_mm"] is null && unread["path"]![0]!["quarter"] is null && unread["path"]![0]!.AsObject().ContainsKey("quarter"),
            "what cannot be read is written as null, never the request", unread.ToJsonString());
    }

    // P9-24: the side of the path. Revit's Flipped is read along the path as Revit gives it back; when Revit gives the path
    // back the other way round, the side seen along the path asked for is the other one. The executor flips the railing
    // once when the side differs from the one asked; the readback refuses a side that still differs.
    static void Sides()
    {
        var sample = Safe("sample binds", () => Parse(Command, Sample()) as RailingCreateArgs);
        var rectangle = Safe("rectangle binds", () => Parse(Command, Rectangle()) as RailingCreateArgs);
        if (sample is null || rectangle is null) { Check(false, "the railing side checks need the sample and the rectangle bound"); return; }
        var seen = SamplePath();
        var backwards = Enumerable.Reverse(seen).Select(Reverse).ToArray();
        var square = RectanglePath();
        bool? Reversed(RailingCreateArgs args, IReadOnlyList<ObservedRailingCurve> observed) { try { return CommandRulesRailing.Reversed(args.Path, args.Closed, observed); } catch (Exception error) { Check(false, "Reversed throws", error.GetType().Name + ": " + error.Message); return null; } }
        Check(Reversed(sample, seen) == false && Reversed(sample, backwards) == true, "an open path read back as asked is not reversed; read back end to start it is");
        Check(Reversed(rectangle, square) == false && Reversed(rectangle, square.Skip(2).Concat(square.Take(2)).ToArray()) == false && Reversed(rectangle, Enumerable.Reverse(square).Select(Reverse).ToArray()) == true,
            "a closed path read back from another corner keeps its direction; read back the other way round it is reversed");
        Check(Reversed(sample, new[] { seen[0], Reverse(seen[1]), seen[2] }) is null, "a path whose curves run both ways has no direction");
        Check(Reversed(sample, new[] { OL(0, 0.6, 4000, 0), seen[1], seen[2] }) is null, "a path that is not the one asked for has no direction");
        var half = Safe("half circle binds", () => Parse(Command, Request(A(0, 0, 2000, 0, 1000, 1000))) as RailingCreateArgs);
        var round = OA(0, 0, 2000, 0, 1000, 1000, 1000, 0, 1000, P(1000 - Diagonal, Diagonal), P(1000 + Diagonal, Diagonal));
        Check(half is not null && Reversed(half, new[] { round }) == false && Reversed(half, new[] { Reverse(round) }) == true, "a single arc read back end to start is reversed");

        bool? Flip(bool requested, bool flipped, bool? reversed) { try { return CommandRulesRailing.FlipNeeded(requested, flipped, reversed); } catch (Exception error) { Check(false, "FlipNeeded throws", error.GetType().Name + ": " + error.Message); return null; } }
        Check(Flip(false, false, false) == false && Flip(false, true, false) == true && Flip(false, false, true) == true && Flip(false, true, true) == false
            && Flip(true, false, false) == true && Flip(true, true, false) == false && Flip(true, false, true) == false && Flip(true, true, true) == true,
            "the railing is flipped once exactly when Flipped, read along the path asked for, is not the side asked");
        Check(Flip(false, false, null) == false && Flip(true, false, null) == false, "a path with no direction is not flipped (the readback refuses it)");

        string? Side(ObservedRailing observed, RailingCreateArgs args) { try { return CommandReadbackRailing.Railing(args, LevelUid, TypeUid, null, observed); } catch (Exception error) { return "throws " + error.GetType().Name + ": " + error.Message; } }
        var unflipped = Seen() with { BaseOffsetMm = 0 };
        var asked = sample with { BaseOffset = null };
        Matches("an unflipped railing asked unflipped matches", Side(unflipped, asked));
        Differs("a flipped railing asked unflipped is a mismatch", Side(unflipped with { Flipped = true }, asked), "on the other side of its path: flipped read along the path asked for is true, expected false");
        Matches("a flipped railing asked flipped matches", Side(unflipped with { Flipped = true }, asked with { Flipped = true }));
        Differs("an unflipped railing asked flipped is a mismatch", Side(unflipped, asked with { Flipped = true }), "flipped read along the path asked for is false, expected true");
        Differs("a path given back reversed, not flipped, is on the other side", Side(unflipped with { Path = backwards }, asked), "flipped read along the path asked for is true, expected false");
        Matches("a path given back reversed and flipped keeps the side asked", Side(unflipped with { Path = backwards, Flipped = true }, asked));
        Matches("a path given back reversed, not flipped, is the flipped side asked", Side(unflipped with { Path = backwards }, asked with { Flipped = true }));
        Differs("an unreadable Flipped is a mismatch", Side(unflipped with { Flipped = null }, asked), "Flipped cannot be read");
        Differs("a path whose curves run both ways is a mismatch", Side(unflipped with { Path = new[] { seen[0], Reverse(seen[1]), seen[2] } }, asked), "do not all run one way");
    }

    // P9-24: a host floor on another level than args.level is refused before the write.
    static void HostLevels()
    {
        Check(Thrown(() => CommandRulesRailing.CheckHostLevel(FloorUid, LevelUid.ToUpperInvariant(), LevelUid)) is null, "a host floor on the railing's level is accepted (UniqueIds in any capitals)");
        Refuses("a host floor on another level", () => CommandRulesRailing.CheckHostLevel(FloorUid, OtherLevelUid, LevelUid), RevitRailingCodes.HostLevelMismatch, "args.host_floor_uid",
            "floor " + FloorUid + " is on level " + OtherLevelUid + ", not on the railing's level " + LevelUid);
        Refuses("a host floor whose level cannot be read", () => CommandRulesRailing.CheckHostLevel(FloorUid, null, LevelUid), RevitRailingCodes.HostLevelMismatch, "args.host_floor_uid", "level cannot be read");
    }

    static ObservedHostedRailing Hosted(string uid = RailingUid, string? host = StairUid, string? type = TypeUid) => new(uid, type, host, false, 3);

    // P9-24: railing.create_on_host, Revit's Place on Host on a stair or ramp.
    static void OnHosts()
    {
        var bound = Accepts2("a stair host and a railing type", OnHostRequest());
        Check(bound is { Host: StairUid, Type: "Railing: 1100mm" }, "railing.create_on_host binds its host and type", bound?.ToString() ?? "");
        Check(Accepts2("a ramp host by UniqueId in capitals", OnHostRequest(RampUid.ToUpperInvariant())) is { Host: { } ramp } && ramp == RampUid.ToUpperInvariant(), "a host UniqueId binds as sent");
        RejectsOnHost("no host", With(OnHostRequest(), "host_uid", null), RevitCommandCodes.ArgsInvalid, "args.host_uid");
        RejectsOnHost("no type", With(OnHostRequest(), "type", null), RevitCommandCodes.ArgsInvalid, "args.type");
        RejectsOnHost("a host given by name", With(OnHostRequest(), "host_uid", "Stair 1"), RevitCommandCodes.ArgsInvalid, "args.host_uid");
        RejectsOnHost("a level is not taken", With(OnHostRequest(), "level", "Level 1"), RevitCommandCodes.ArgsInvalid, "args.level");
        RejectsOnHost("a path is not taken", With(OnHostRequest(), "path", new JsonArray(L(0, 0, 1000, 0))), RevitCommandCodes.ArgsInvalid, "args.path");

        Check(Thrown(() => CommandRulesRailing.CheckStairOrRamp(StairUid, "OST_Stairs", "Stairs (Stairs)")) is null && Thrown(() => CommandRulesRailing.CheckStairOrRamp(RampUid, "OST_Ramps", "Element (Ramps)")) is null,
            "a stair and a ramp are hosts for Place on Host");
        Refuses("a floor as stair host", () => CommandRulesRailing.CheckStairOrRamp(FloorUid, "OST_Floors", "Floor (Floors)"), RevitRailingCodes.HostNotStairOrRamp, "args.host_uid", "the element " + FloorUid + " is a Floor (Floors), not a stair or ramp");
        Refuses("an element without a category as stair host", () => CommandRulesRailing.CheckStairOrRamp(WallUid, null, "Element"), RevitRailingCodes.HostNotStairOrRamp, "args.host_uid", "not a stair or ramp");
        var refused = CommandRulesRailing.OnHostRefused(StairUid, "The stairs already has railings.");
        Check(refused.Code == RevitRailingCodes.HostRefused && refused.Field == "args.host_uid" && (refused.Detail ?? "").Contains("Revit placed no railing on " + StairUid, StringComparison.Ordinal) && (refused.Detail ?? "").Contains("The stairs already has railings.", StringComparison.Ordinal),
            "Revit's own refusal of Place on Host is railing_host_refused with Revit's words", refused.Detail ?? "");

        // P9-24 review: a host that already has railings is refused before the write (Revit refuses Place on Host there).
        Check(Thrown(() => CommandRulesRailing.CheckHostBare(StairUid, Array.Empty<string>())) is null, "a stair without railings takes Place on Host");
        Refuses("a stair that already has railings", () => CommandRulesRailing.CheckHostBare(StairUid, new[] { RailingUid, OtherRailingUid }), RevitRailingCodes.HostHasRailings, "args.host_uid",
            "the stair or ramp " + StairUid + " already has 2 railing(s) (" + RailingUid + ", " + OtherRailingUid + ")");

        string? Read(IReadOnlyList<ObservedHostedRailing> created, string host = StairUid, IReadOnlyList<ExistingRailing>? existing = null) { try { return CommandReadbackRailing.OnHost(host, TypeUid, created, existing ?? Array.Empty<ExistingRailing>()); } catch (Exception error) { return "throws " + error.GetType().Name + ": " + error.Message; } }
        Matches("two railings on the stair of the type asked match", Read(new[] { Hosted(), Hosted(OtherRailingUid) }));
        Matches("a host and type UniqueId in other capitals match", Read(new[] { Hosted(host: StairUid.ToUpperInvariant(), type: TypeUid.ToUpperInvariant()) }));
        Differs("no railing is a mismatch", Read(Array.Empty<ObservedHostedRailing>()), "Revit made no railing on " + StairUid);
        Differs("a railing on another host is a mismatch", Read(new[] { Hosted(), Hosted(OtherRailingUid, host: FloorUid) }), "railing " + OtherRailingUid + " is hosted by " + FloorUid + ", expected " + StairUid);
        Differs("a railing without a host is a mismatch", Read(new[] { Hosted(host: null) }), "railing " + RailingUid + " has no host, expected " + StairUid);
        Differs("a railing of another type is a mismatch", Read(new[] { Hosted(type: OtherTypeUid) }), "railing " + RailingUid + " is of type " + OtherTypeUid + ", expected " + TypeUid);
        Differs("a railing of an unreadable type is a mismatch", Read(new[] { Hosted(type: null) }), "is of type unreadable");
        // P9-24 review: the railings the host had before are re-read: still there on the same host, none of them reported as new.
        const string Before = "60f91daf-3dd7-4283-a86d-24137b73f3da-0006a000";
        Matches("a railing the host had before, still on it, matches", Read(new[] { Hosted() }, existing: new[] { new ExistingRailing(Before, Hosted(Before)) }));
        Differs("a new railing that the host had before is a mismatch", Read(new[] { Hosted(), Hosted(OtherRailingUid) }, existing: new[] { new ExistingRailing(OtherRailingUid.ToUpperInvariant(), Hosted(OtherRailingUid)) }),
            "railing " + OtherRailingUid + " was already on the host");
        Differs("a railing the host had before that is gone is a mismatch", Read(new[] { Hosted() }, existing: new[] { new ExistingRailing(Before, null) }), "railing " + Before + " the host had before no longer exists");
        Differs("a railing the host had before now on another host is a mismatch", Read(new[] { Hosted() }, existing: new[] { new ExistingRailing(Before, Hosted(Before, host: FloorUid)) }),
            "railing " + Before + " the host had before is now hosted by " + FloorUid);

        JsonNode? json = null;
        try { json = JsonNode.Parse(CommandReadbackRailing.OnHostJson(new[] { Hosted(), Hosted(OtherRailingUid) with { Flipped = null } }, new[] { "60f91daf-3dd7-4283-a86d-24137b73f3da-0006a000" })); }
        catch (Exception error) { Check(false, "OnHostJson throws", error.GetType().Name + ": " + error.Message); }
        var railings = json?["railings"]?.AsArray();
        Check(railings is { Count: 2 } && (string?)railings[0]!["unique_id"] == RailingUid && (string?)railings[0]!["type_unique_id"] == TypeUid && (string?)railings[0]!["host_unique_id"] == StairUid
            && (bool?)railings[0]!["flipped"] == false && (int?)railings[0]!["path_curves"] == 3 && railings[1]!["flipped"] is null && railings[1]!.AsObject().ContainsKey("flipped")
            && json?["existing_railing_unique_ids"]?.AsArray().Select(node => (string?)node).SequenceEqual(new[] { "60f91daf-3dd7-4283-a86d-24137b73f3da-0006a000" }) == true,
            "readback JSON of Place on Host: every new railing with its type, host, Flipped and path curve count as read, and the railings the host had before", json?.ToJsonString() ?? "");
    }

    static RailingOnHostArgs? Accepts2(string name, JsonObject args)
    {
        RailingOnHostArgs? bound = null;
        var error = Thrown(() => bound = Parse(OnHost, args) as RailingOnHostArgs);
        Check(bound is not null, name, error is null ? "" : error.Code + " at " + error.Field + " (" + error.Detail + ")");
        return bound;
    }
    static void RejectsOnHost(string name, JsonObject args, string code, string field, string detail = "") => Refuses(name, () => Parse(OnHost, args), code, field, detail);

    // P9-27: railing.create_on_host takes a position, treads (the default) or stringer, read back where Revit gives it.
    static void Positions()
    {
        var onHost = RevitCommandCatalogue.Find(OnHost);
        Check(onHost is not null && onHost.ArgsSchemaJson.Contains("\"position\":{\"type\":\"string\",\"enum\":[\"treads\",\"stringer\"]", StringComparison.Ordinal) && onHost.Description.Contains("stringer", StringComparison.Ordinal)
            && RevitRailingRules.Treads == "treads" && RevitRailingRules.Stringer == "stringer" && RevitRailingRules.Positions.SequenceEqual(new[] { "treads", "stringer" }),
            "railing.create_on_host takes position, treads or stringer, and says so (P9-27)", onHost?.ArgsSchemaJson ?? "missing");
        Check(Accepts2("position stringer", With(OnHostRequest(), "position", "stringer")) is { Position: "stringer" }, "position stringer binds as sent");
        Check(Accepts2("position treads", With(OnHostRequest(), "position", "treads")) is { Position: "treads" } && Accepts2("no position", OnHostRequest()) is { Position: "treads" },
            "position treads binds as sent and an omitted position as treads");
        RejectsOnHost("a position that is neither", With(OnHostRequest(), "position", "riser"), RevitCommandCodes.ArgsInvalid, "args.position");
        RejectsOnHost("a position that is not a string", With(OnHostRequest(), "position", 1), RevitCommandCodes.ArgsInvalid, "args.position");

        string? Read(IReadOnlyList<ObservedHostedRailing> created, string position) { try { return CommandReadbackRailing.OnHost(StairUid, TypeUid, created, Array.Empty<ExistingRailing>(), position); } catch (Exception error) { return "throws " + error.GetType().Name + ": " + error.Message; } }
        Matches("railings read on the stringer when asked on the stringer match", Read(new[] { Hosted() with { Position = "stringer" }, Hosted(OtherRailingUid) with { Position = "stringer" } }, "stringer"));
        Matches("railings read on the treads when asked on the treads match", Read(new[] { Hosted() with { Position = "treads" } }, "treads"));
        Differs("a railing read on the treads when asked on the stringer is a mismatch", Read(new[] { Hosted() with { Position = "stringer" }, Hosted(OtherRailingUid) with { Position = "treads" } }, "stringer"),
            "railing " + OtherRailingUid + " is placed on the treads, expected the stringer");
        Differs("a railing read on the stringer when asked on the treads is a mismatch", Read(new[] { Hosted() with { Position = "stringer" } }, "treads"), "railing " + RailingUid + " is placed on the stringer, expected the treads");
        Matches("a position Revit gives no value for is reported null, not a mismatch", Read(new[] { Hosted() with { Position = null } }, "stringer"));
        Matches("the default position asked is the treads", Safe("OnHost default", () => CommandReadbackRailing.OnHost(StairUid, TypeUid, new[] { Hosted() with { Position = "treads" } }, Array.Empty<ExistingRailing>())));
        JsonNode? json = null;
        try { json = JsonNode.Parse(CommandReadbackRailing.OnHostJson(new[] { Hosted() with { Position = "stringer" }, Hosted(OtherRailingUid) }, Array.Empty<string>())); }
        catch (Exception error) { Check(false, "OnHostJson throws", error.GetType().Name + ": " + error.Message); }
        var railings = json?["railings"]?.AsArray();
        Check(railings is { Count: 2 } && (string?)railings[0]!["position"] == "stringer" && railings[1]!.AsObject().ContainsKey("position") && railings[1]!["position"] is null,
            "readback JSON of Place on Host reports each railing's position as read, null when unreadable", json?.ToJsonString() ?? "");
    }

    const string TopRailUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-0006b001";
    const string HandRailUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-0006b002";

    // P9-27: the ids Place on Host returns that are top rails or handrails are reported with the railings, not refused;
    // any other element still rolls the write back.
    static void Rails()
    {
        (IReadOnlyList<string> Railings, IReadOnlyList<ReturnedElement> Rails)? Split(params ReturnedElement[] returned)
        {
            try { return CommandRulesRailing.SplitReturned(returned); }
            catch (Exception error) { Check(false, "SplitReturned throws", error.GetType().Name + ": " + error.Message); return null; }
        }
        Check(CommandRulesRailing.RailingKind == "railing" && CommandRulesRailing.TopRailKind == "top_rail" && CommandRulesRailing.HandRailKind == "handrail", "the kinds of the ids Place on Host returns");
        var split = Split(new ReturnedElement(RailingUid, "railing"), new ReturnedElement(TopRailUid, "top_rail"), new ReturnedElement(OtherRailingUid, "railing"), new ReturnedElement(HandRailUid, "handrail"));
        Check(split is { } parts && parts.Railings.SequenceEqual(new[] { RailingUid, OtherRailingUid }) && parts.Rails.SequenceEqual(new[] { new ReturnedElement(TopRailUid, "top_rail"), new ReturnedElement(HandRailUid, "handrail") }),
            "railings, a top rail and a handrail returned: the railings are the railings, the top rail and handrail are reported as rails, in the order returned");
        Check(Split(new ReturnedElement(RailingUid, "railing")) is { } only && only.Rails.Count == 0 && only.Railings.Count == 1, "railings alone: no rails");
        Refuses("a floor among the ids returned rolls back", () => CommandRulesRailing.SplitReturned(new[] { new ReturnedElement(RailingUid, "railing"), new ReturnedElement(TopRailUid, "top_rail"), new ReturnedElement(FloorUid, "Floor") }),
            RevitCommandCodes.TransactionFailed, "args.host_uid", "Place on Host returned elements that are not railings, top rails or handrails: " + FloorUid + " (Floor)");
        Refuses("an id Revit gives no element for rolls back", () => CommandRulesRailing.SplitReturned(new[] { new ReturnedElement(RailingUid, "railing"), new ReturnedElement("123456", "missing") }),
            RevitCommandCodes.TransactionFailed, "args.host_uid", "123456 (missing)");
        JsonNode? json = null;
        try { json = JsonNode.Parse(CommandReadbackRailing.OnHostJson(new[] { Hosted() }, Array.Empty<string>(), new[] { new ReturnedElement(TopRailUid, "top_rail"), new ReturnedElement(HandRailUid, "handrail") })); }
        catch (Exception error) { Check(false, "OnHostJson throws", error.GetType().Name + ": " + error.Message); }
        var rails = json?["rails"]?.AsArray();
        Check(rails is { Count: 2 } && (string?)rails[0]!["unique_id"] == TopRailUid && (string?)rails[0]!["kind"] == "top_rail" && (string?)rails[1]!["unique_id"] == HandRailUid && (string?)rails[1]!["kind"] == "handrail"
            && json?["railings"]?.AsArray().Count == 1, "readback JSON of Place on Host reports the top rails and handrails returned under rails, apart from the railings", json?.ToJsonString() ?? "");
        JsonNode? none = null;
        try { none = JsonNode.Parse(CommandReadbackRailing.OnHostJson(new[] { Hosted() }, Array.Empty<string>())); }
        catch (Exception error) { Check(false, "OnHostJson throws", error.GetType().Name + ": " + error.Message); }
        Check(none?["rails"] is JsonArray { Count: 0 }, "no rails returned: rails is an empty list", none?.ToJsonString() ?? "");
    }

    // P9-30: the reply names the position asked and, for every railing, whether it was verified (read back as asked),
    // never a bare null: a railing whose position Revit gives no value for, or a value that is no RailingPlacementPosition
    // member, is reported unverified with why; a defined position other than the one asked still rolls back.
    static void Evidence()
    {
        var onHost = RevitCommandCatalogue.Find(OnHost);
        Check(onHost is not null && onHost.Description.Contains("position_verified", StringComparison.Ordinal) && !onHost.Description.Contains("null where Revit gives none", StringComparison.Ordinal),
            "railing.create_on_host says each railing's position is reported with position_verified, not as a bare null (P9-30)", onHost?.Description ?? "missing");
        (bool Verified, string Note)? Evidence(string requested, ObservedHostedRailing railing)
        {
            try { return CommandRulesRailing.PositionEvidence(requested, railing); }
            catch (Exception error) { Check(false, "PositionEvidence throws", error.GetType().Name + ": " + error.Message); return null; }
        }
        Check(Evidence("stringer", Hosted() with { Position = "stringer" }) is { Verified: true } read && read.Note.Contains("read back as stringer", StringComparison.Ordinal),
            "a position read back as asked is verified");
        Check(Evidence("stringer", Hosted() with { Position = null }) is { Verified: false } none && none.Note.Contains("no placement position to read", StringComparison.Ordinal) && none.Note.Contains("unverified", StringComparison.Ordinal),
            "a position Revit gives no value for is unverified, saying so");
        Check(Evidence("stringer", Hosted() with { Position = null, PositionValue = 7 }) is { Verified: false } undefined && undefined.Note.Contains("placement value 7", StringComparison.Ordinal)
            && undefined.Note.Contains("no RailingPlacementPosition", StringComparison.Ordinal) && undefined.Note.Contains("unverified", StringComparison.Ordinal),
            "an undefined placement value is unverified, naming the value read");
        Check(Evidence("treads", Hosted() with { Position = "stringer" }) is { Verified: false } other && other.Note.Contains("read back as stringer, expected treads", StringComparison.Ordinal),
            "a defined position other than the one asked is not verified");

        string? Read(IReadOnlyList<ObservedHostedRailing> created, string position) { try { return CommandReadbackRailing.OnHost(StairUid, TypeUid, created, Array.Empty<ExistingRailing>(), position); } catch (Exception error) { return "throws " + error.GetType().Name + ": " + error.Message; } }
        Matches("an undefined placement value is reported unverified, not a mismatch", Read(new[] { Hosted() with { Position = null, PositionValue = 7 } }, "stringer"));
        Differs("a defined other position still rolls back", Read(new[] { Hosted() with { Position = "treads" } }, "stringer"), "is placed on the treads, expected the stringer");

        JsonNode? Json(IReadOnlyList<ObservedHostedRailing> created, string position)
        {
            try { return JsonNode.Parse(CommandReadbackRailing.OnHostJson(created, Array.Empty<string>(), Array.Empty<ObservedRail>(), position)); }
            catch (Exception error) { Check(false, "OnHostJson with a position throws", error.GetType().Name + ": " + error.Message); return null; }
        }
        var verified = Json(new[] { Hosted() with { Position = "stringer" }, Hosted(OtherRailingUid) with { Position = "stringer" } }, "stringer");
        var railings = verified?["railings"]?.AsArray();
        Check((string?)verified?["position_requested"] == "stringer" && (bool?)verified?["position_verified"] == true && railings is { Count: 2 }
            && (string?)railings[0]!["position"] == "stringer" && (bool?)railings[0]!["position_verified"] == true && ((string?)railings[0]!["position_note"] ?? "").Contains("read back as stringer", StringComparison.Ordinal)
            && railings[0]!.AsObject().ContainsKey("position_value") && railings[0]!["position_value"] is null,
            "the reply names the position asked and, every railing read back on it, verified true", verified?.ToJsonString() ?? "");
        var mixed = Json(new[] { Hosted() with { Position = "stringer" }, Hosted(OtherRailingUid) with { Position = null } }, "stringer");
        var mixedRailings = mixed?["railings"]?.AsArray();
        Check((string?)mixed?["position_requested"] == "stringer" && (bool?)mixed?["position_verified"] == false && mixedRailings is { Count: 2 } && (bool?)mixedRailings[0]!["position_verified"] == true
            && mixedRailings[1]!["position"] is null && (bool?)mixedRailings[1]!["position_verified"] == false && ((string?)mixedRailings[1]!["position_note"] ?? "").Contains("no placement position to read", StringComparison.Ordinal),
            "one railing without a position to read: that railing and the reply are unverified, with why, never a bare null", mixed?.ToJsonString() ?? "");
        var undefinedJson = Json(new[] { Hosted() with { Position = null, PositionValue = 7 } }, "treads");
        var undefinedRailing = undefinedJson?["railings"]?[0];
        Check((string?)undefinedJson?["position_requested"] == "treads" && (bool?)undefinedJson?["position_verified"] == false && undefinedRailing?["position"] is null && (int?)undefinedRailing?["position_value"] == 7
            && (bool?)undefinedRailing?["position_verified"] == false && ((string?)undefinedRailing?["position_note"] ?? "").Contains("placement value 7", StringComparison.Ordinal),
            "an undefined placement value: position null, position_value the value read, unverified", undefinedJson?.ToJsonString() ?? "");
        var empty = Json(Array.Empty<ObservedHostedRailing>(), "stringer");
        Check((string?)empty?["position_requested"] == "stringer" && (bool?)empty?["position_verified"] == false, "no railing: the position is not verified", empty?.ToJsonString() ?? "");
        // The P9-27 form (no position given) still answers, naming the default position asked.
        JsonNode? old = null;
        try { old = JsonNode.Parse(CommandReadbackRailing.OnHostJson(new[] { Hosted() with { Position = "treads" } }, Array.Empty<string>())); }
        catch (Exception error) { Check(false, "OnHostJson throws", error.GetType().Name + ": " + error.Message); }
        Check((string?)old?["position_requested"] == "treads" && (bool?)old?["position_verified"] == true, "the reply without a position named defaults to the treads asked", old?.ToJsonString() ?? "");
    }

    // P9-30: the top rails and handrails Place on Host returned are re-read before commit (IsValidObject): each must still
    // exist as the kind it was returned as, and its host railing (ContinuousRail.HostRailingId), where Revit gives one,
    // must be one of the railings placed; reported with host_railing_unique_id and host_verified.
    static void RailsRechecked()
    {
        string? Read(IReadOnlyList<ObservedRail> rails) { try { return CommandReadbackRailing.OnHost(StairUid, TypeUid, new[] { Hosted(), Hosted(OtherRailingUid) }, Array.Empty<ExistingRailing>(), RevitRailingRules.Treads, rails); } catch (Exception error) { return "throws " + error.GetType().Name + ": " + error.Message; } }
        Matches("rails still there, hosted by the railings placed, match", Read(new[] { new ObservedRail(TopRailUid, "top_rail", "top_rail", RailingUid), new ObservedRail(HandRailUid, "handrail", "handrail", OtherRailingUid.ToUpperInvariant()) }));
        Matches("a rail whose host railing Revit gives none to read is reported, not a mismatch", Read(new[] { new ObservedRail(TopRailUid, "top_rail", "top_rail", null) }));
        Matches("no rails match", Read(Array.Empty<ObservedRail>()));
        Differs("a rail that no longer exists is a mismatch", Read(new[] { new ObservedRail(TopRailUid, "top_rail", null, null) }), "rail " + TopRailUid + " (top_rail) returned by Place on Host no longer exists");
        Differs("a rail now of another kind is a mismatch", Read(new[] { new ObservedRail(HandRailUid, "handrail", "top_rail", RailingUid) }), "rail " + HandRailUid + " was returned as a handrail but is now a top_rail");
        Differs("a rail hosted by a railing not placed on the host is a mismatch", Read(new[] { new ObservedRail(TopRailUid, "top_rail", "top_rail", StairUid) }), "rail " + TopRailUid + " is hosted by " + StairUid + ", not by a railing placed on " + StairUid);
        // The P9-27 form without rails still matches.
        Matches("the readback without rails still matches", Safe("OnHost without rails", () => CommandReadbackRailing.OnHost(StairUid, TypeUid, new[] { Hosted() }, Array.Empty<ExistingRailing>(), RevitRailingRules.Treads)));

        JsonNode? json = null;
        try { json = JsonNode.Parse(CommandReadbackRailing.OnHostJson(new[] { Hosted() }, Array.Empty<string>(), new[] { new ObservedRail(TopRailUid, "top_rail", "top_rail", RailingUid), new ObservedRail(HandRailUid, "handrail", "handrail", null) }, RevitRailingRules.Treads)); }
        catch (Exception error) { Check(false, "OnHostJson with rails throws", error.GetType().Name + ": " + error.Message); }
        var rails = json?["rails"]?.AsArray();
        Check(rails is { Count: 2 } && (string?)rails[0]!["unique_id"] == TopRailUid && (string?)rails[0]!["kind"] == "top_rail" && (string?)rails[0]!["host_railing_unique_id"] == RailingUid && (bool?)rails[0]!["host_verified"] == true
            && (string?)rails[1]!["kind"] == "handrail" && rails[1]!.AsObject().ContainsKey("host_railing_unique_id") && rails[1]!["host_railing_unique_id"] is null && (bool?)rails[1]!["host_verified"] == false,
            "readback JSON reports each rail's host railing as re-read and whether it is one of the railings placed", json?.ToJsonString() ?? "");
    }

    // P9-33: a rail whose ContinuousRail.HostRailingId is a valid id naming no element is told apart from one Revit gives
    // no host railing for (InvalidElementId, or not a continuous rail): the first rolls back, the second stays reported
    // host_verified false.
    static void HostsUnresolved()
    {
        string? Read(IReadOnlyList<ObservedRail> rails) { try { return CommandReadbackRailing.OnHost(StairUid, TypeUid, new[] { Hosted(), Hosted(OtherRailingUid) }, Array.Empty<ExistingRailing>(), RevitRailingRules.Treads, rails); } catch (Exception error) { return "throws " + error.GetType().Name + ": " + error.Message; } }
        Differs("a rail whose host railing id names no element is a mismatch (rolled back)", Read(new[] { new ObservedRail(TopRailUid, "top_rail", "top_rail", null, MissingHostRailingId: 424242) }),
            "rail " + TopRailUid + " names host railing id 424242, which is no element");
        Differs("a dangling host railing id is a mismatch even beside a resolved one", Read(new[] { new ObservedRail(HandRailUid, "handrail", "handrail", RailingUid), new ObservedRail(TopRailUid, "top_rail", "top_rail", null, MissingHostRailingId: 7) }),
            "names host railing id 7, which is no element");
        Matches("a rail with no host railing to read (an invalid id) stays reported, not a mismatch", Read(new[] { new ObservedRail(TopRailUid, "top_rail", "top_rail", null, MissingHostRailingId: null) }));
        // A rail gone is named as gone first, whatever its host id.
        Differs("a rail that no longer exists is named gone before any host id", Read(new[] { new ObservedRail(TopRailUid, "top_rail", null, null, MissingHostRailingId: 9) }), "no longer exists");
        Check(new ObservedRail(TopRailUid, "top_rail", "top_rail", null).MissingHostRailingId is null, "a rail observed without a host id has no missing host railing id by default");
    }

    // No Revit runs here: the add-in source is checked for the calls this contract describes.
    static void NativeSource()
    {
        var root = RevitCommandPolicy.RepositoryRoot(AppContext.BaseDirectory);
        var path = root is null ? null : Path.Combine(root, "runtimes", "revit-native", "CommandsExecutorRailing.cs");
        var text = path is not null && File.Exists(path) ? File.ReadAllText(path) : "";
        Check(text.Contains("Railing.Create(d, loop, railingType.Id, level.Id)", StringComparison.Ordinal) && text.Contains("BuiltInCategory.OST_StairsRailing", StringComparison.Ordinal) && !text.Contains("OfClass(typeof(RailingType))", StringComparison.Ordinal)
            && text.Contains("CommandRulesRailing.PickType(", StringComparison.Ordinal) && text.Contains("CommandRulesRailing.CheckHost(", StringComparison.Ordinal) && text.Contains(".HostId = host.Id", StringComparison.Ordinal)
            && text.Contains("GetPath()", StringComparison.Ordinal) && text.Contains("CommandReadbackRailing.Railing(", StringComparison.Ordinal) && text.Contains("BuiltInParameter.STAIRS_RAILING_HEIGHT_OFFSET", StringComparison.Ordinal)
            && text.Contains("CommandRulesRailing.WritesOffset(", StringComparison.Ordinal) && text.Contains("Evaluate(0.25, true)", StringComparison.Ordinal) && text.Contains("Evaluate(0.75, true)", StringComparison.Ordinal),
            "the railing executor creates a sketched railing of a type found by category, hosts it, sets its base offset and reads it back", path ?? "source not found");
        Check(text.Contains("CommandRulesRailing.CheckHostLevel(", StringComparison.Ordinal) && text.Contains("CommandRulesRailing.FlipNeeded(", StringComparison.Ordinal) && text.Contains(".Flip()", StringComparison.Ordinal)
            && text.Contains(".Flipped", StringComparison.Ordinal) && text.Contains("CommandRulesRailing.Reversed(", StringComparison.Ordinal)
            && text.Contains("Railing.Create(d, stairOrRamp.Id, railingType.Id, placement)", StringComparison.Ordinal) && text.Contains("CommandRulesRailing.CheckStairOrRamp(", StringComparison.Ordinal)
            && text.Contains("CommandRulesRailing.OnHostRefused(", StringComparison.Ordinal) && text.Contains("CommandRulesRailing.CheckHostBare(", StringComparison.Ordinal) && text.Contains("GetAssociatedRailings()", StringComparison.Ordinal)
            && text.Contains("new ExistingRailing(", StringComparison.Ordinal) && text.Contains("CommandRulesRailing.SplitReturned(", StringComparison.Ordinal) && text.Contains("CommandReadbackRailing.OnHost(", StringComparison.Ordinal) && text.Contains("CommandReadbackRailing.OnHostJson(", StringComparison.Ordinal),
            "the railing executor checks the host floor's level, keeps the side asked for (Flip), and places railings on a stair or ramp with Place on Host, read back (P9-24)", path ?? "source not found");
        Check(text.Contains("RailingPlacementPosition.Stringer", StringComparison.Ordinal) && text.Contains("RailingPlacementPosition.Treads", StringComparison.Ordinal) && text.Contains("RevitRailingRules.Stringer", StringComparison.Ordinal)
            && text.Contains("CommandRulesRailing.PositionParameterNames", StringComparison.Ordinal) && text.Contains("Enum.TryParse<BuiltInParameter>(", StringComparison.Ordinal)
            && text.Contains("CommandRulesRailing.SplitReturned(", StringComparison.Ordinal) && text.Contains("TopRail => CommandRulesRailing.TopRailKind", StringComparison.Ordinal) && text.Contains("HandRail => CommandRulesRailing.HandRailKind", StringComparison.Ordinal)
            && text.Contains("args.Position", StringComparison.Ordinal) && !text.Contains("\"that are not railings: \"", StringComparison.Ordinal),
            "the railing executor places on the treads or the stringer as asked, reads the position back, and splits the ids Place on Host returns into railings and top rails or handrails (P9-27)", path ?? "source not found");
        Check(text.Contains("new ObservedRail(", StringComparison.Ordinal) && text.Contains("ContinuousRail", StringComparison.Ordinal) && text.Contains(".HostRailingId", StringComparison.Ordinal)
            && text.Contains("IsValidObject: true } element", StringComparison.Ordinal) && text.Contains("PositionValue:", StringComparison.Ordinal)
            && text.Contains("CommandReadbackRailing.OnHostJson(created.Select(Observe).ToArray(), existing, rails.Select(ObserveRail).ToArray(), args.Position)", StringComparison.Ordinal)
            && text.Contains("args.Position, rails.Select(ObserveRail).ToArray())", StringComparison.Ordinal),
            "the railing executor re-reads every rail returned (IsValidObject, its kind and ContinuousRail.HostRailingId), keeps an undefined placement value and passes the position asked to the reply (P9-30)", path ?? "source not found");
        Check(text.Contains("HostRailingId == ElementId.InvalidElementId", StringComparison.Ordinal) && text.Contains("MissingHostRailingId:", StringComparison.Ordinal),
            "the railing executor tells a host railing id naming no element (MissingHostRailingId) from an invalid one (P9-33)", path ?? "source not found");
        var dispatch = root is null ? "" : File.ReadAllText(Path.Combine(root, "runtimes", "revit-native", "CommandsExecutor.cs"));
        Check(dispatch.Contains("RailingCreateArgs railing => RailingWrite(d, railing)", StringComparison.Ordinal) && dispatch.Contains("RailingOnHostArgs onHost => RailingOnHostWrite(d, onHost)", StringComparison.Ordinal) && dispatch.Contains("FamilySymbolQueryArgs { Category: RevitFamilyRules.Railing } => QueryRailingTypes(d)", StringComparison.Ordinal),
            "the add-in dispatches railing.create and the railing types query");
    }

    // The census names railing.create under arch.railing.sketch; the stair entry keeps stair.create (its railings stay).
    static void Census()
    {
        var root = RevitCommandPolicy.RepositoryRoot(AppContext.BaseDirectory);
        JsonNode? census = null;
        try { census = root is null ? null : JsonNode.Parse(File.ReadAllText(Path.Combine(root, "capabilities", "revit-parity-census.json"))); }
        catch (Exception error) when (error is IOException or JsonException) { }
        var entries = census?["entries"]?.AsArray().OfType<JsonObject>().ToArray() ?? Array.Empty<JsonObject>();
        var railing = entries.FirstOrDefault(entry => (string?)entry["id"] == "arch.railing.sketch");
        var commands = railing?["commands"]?.AsArray().Select(node => (string?)node).ToArray() ?? Array.Empty<string?>();
        var evidence = railing?["evidence"]?.AsArray().Select(node => (string?)node).ToArray() ?? Array.Empty<string?>();
        Check(commands.SequenceEqual(new[] { "railing.create", "railing.create_on_host" }) && (string?)railing?["state"] == "compiled" && evidence.Contains("tests/revit-commands/CatalogueRailing.cs") && evidence.Contains("runtimes/revit-native/CommandsExecutorRailing.cs")
            && ((string?)railing?["notes"] ?? "").Contains("stair.create", StringComparison.Ordinal) && ((string?)railing?["notes"] ?? "").Contains("P9-24", StringComparison.Ordinal),
            "census arch.railing.sketch: railing.create and railing.create_on_host, compiled, with its tests and executor; stair railings named as before", railing?.ToJsonString() ?? "missing");
        Check(entries.Any(entry => entry["commands"]?.AsArray().Any(node => (string?)node == "stair.create") == true && (string?)entry["id"] != "arch.railing.sketch"), "stair.create stays with the stair entry");
    }
}
