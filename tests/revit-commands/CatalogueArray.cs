using Bim.Core;
using Bim.Revit;
using System.Text.Json;
using System.Text.Json.Nodes;
// element.array (P9-21) contract oracle: Revit's Array of 1 to 100 elements, linear by a step vector or radial about a
// vertical axis by a step angle, count members in all (the originals first), grouped or not. Covers the catalogue entry,
// the schema, the typed binder (count, new element bound, one layout, zero or short step, zero or full-turn angle), the
// guarded client path (fake transport), command.batch steps and the Autodesk-free executor rules and readback in
// runtimes/revit-native/CommandsArray.cs (typed refusals for elements that cannot be arrayed; every copy at its expected
// point or rotation within 0.5 mm; copies mapped to their source and member; the grouped array's members). Expected
// coordinates are computed by hand in the comments, not with the implementation. No Revit is involved: a passing run is
// unit-tested evidence only; CommandsExecutorArray.cs is compiled, never run.
static class CatalogueArrayChecks
{
    const string Uid = "60f91daf-3dd7-4283-a86d-24137b73f3da-0001fd0b";
    const string WallUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-0005a001";
    const string ChairUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-0005a002";
    const string DoorUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-0005a003";
    const string BoxUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-0005a004";
    const string Copy1 = "60f91daf-3dd7-4283-a86d-24137b73f3da-0005b001";
    const string Copy2 = "60f91daf-3dd7-4283-a86d-24137b73f3da-0005b002";
    const string Copy3 = "60f91daf-3dd7-4283-a86d-24137b73f3da-0005b003";
    const string Copy4 = "60f91daf-3dd7-4283-a86d-24137b73f3da-0005b004";
    const string DoorCopy = "60f91daf-3dd7-4283-a86d-24137b73f3da-0005b005";
    const string ArrayUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-0005c001";
    const string Group0 = "60f91daf-3dd7-4283-a86d-24137b73f3da-0005c010";
    const string Group1 = "60f91daf-3dd7-4283-a86d-24137b73f3da-0005c011";
    const string Group2 = "60f91daf-3dd7-4283-a86d-24137b73f3da-0005c012";
    const string FixturePath = @"C:\Repo\.bim\native-runs\run-1\BIM-Agentic-Test.rvt";
    const string RealPath = @"C:\Projects\Real\Tower.rvt";
    const string Command = "element.array";
    const string WallKey = "Wall|-2000011|type-200";
    const string ChairKey = "FamilyInstance|-2000080|type-chair";
    const string DoorKey = "FamilyInstance|-2000023|type-door";

    static Action<bool, string, string> check = (_, _, _) => { };
    static void Check(bool condition, string name, string detail = "") => check(condition, name, detail);
    static bool Near(double a, double b, double tolerance = 1e-6) => Math.Abs(a - b) <= tolerance;
    static string Numbered(int i) => "60f91daf-3dd7-4283-a86d-24137b73f3da-" + i.ToString("x8", System.Globalization.CultureInfo.InvariantCulture);

    static JsonObject Envelope(string command, JsonNode args, string path = FixturePath) => new()
    {
        ["protocol_version"] = 1,
        ["operation_id"] = "op-array",
        ["document"] = new JsonObject { ["path"] = path, ["unique_id"] = Uid },
        ["command"] = command,
        ["args"] = args.DeepClone(),
    };
    static JsonArray Uids(params string[] uids) => new(uids.Select(uid => (JsonNode?)JsonValue.Create(uid)).ToArray());
    static JsonObject Linear(JsonArray uids, int count, double dx, double dy, double dz, bool grouped = false) =>
        new() { ["element_uids"] = uids, ["count"] = count, ["grouped"] = grouped, ["linear"] = new JsonObject { ["vector_mm"] = new JsonArray(dx, dy, dz) } };
    static JsonObject Radial(JsonArray uids, int count, double cx, double cy, double angle, bool grouped = false) =>
        new() { ["element_uids"] = uids, ["count"] = count, ["grouped"] = grouped, ["radial"] = new JsonObject { ["center"] = new JsonArray(cx, cy), ["angle_deg"] = angle } };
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
    static RevitCommandArgs Parse(JsonObject args) => RevitCommandProtocol.Parse(Envelope(Command, args).ToJsonString()).Args;
    static void Rejects(string name, JsonObject args, string code, string field, string detail = "") => Refuses(name, () => Parse(args), code, field, detail);
    static ElementArrayArgs? Accepts(string name, JsonObject args)
    {
        ElementArrayArgs? bound = null;
        var error = Thrown(() => bound = Parse(args) as ElementArrayArgs);
        Check(bound is not null, name, error is null ? "" : error.Code + " at " + error.Field + " (" + error.Detail + ")");
        return bound;
    }
    // Runs a rule that returns a value; an unexpected exception is a failed check, not a crash of the whole run.
    static T? Safe<T>(string name, Func<T> call) where T : class
    {
        try { return call(); }
        catch (Exception error) { Check(false, name, error.GetType().Name + ": " + error.Message); return null; }
    }

    public static void Run(Action<bool, string, string> checker)
    {
        check = checker;
        Contract();
        Binding();
        ClientPath();
        Targets();
        Expected();
        Mapping();
        Total();
        Planned();
        Reach();
        FaceHosted();
        Views();
        Printing();
        Groups();
        Readback();
        Json();
        NativeSource();
    }

    static void Contract()
    {
        Check(RevitCommandCatalogue.Arrays.Select(spec => (spec.Name, spec.ToolName, spec.Writes)).SequenceEqual(new[] { (Command, "revit_element_array", true) })
            && RevitCommandCatalogue.Arrays.All(spec => ReferenceEquals(RevitCommandCatalogue.Find(spec.Name), spec) && RevitCommandCatalogue.BatchStepCommands.Contains(spec) && !RevitCommandCatalogue.IsDestructive(spec.Name) && !RevitCommandCatalogue.WritesFiles(spec.Name)),
            "the catalogue has the additive write and batch step element.array");
        var spec = RevitCommandCatalogue.Find(Command);
        string? problem = null;
        try { using var schema = JsonDocument.Parse(spec!.ArgsSchemaJson); RevitCommandSchema.CheckSupported(schema.RootElement); }
        catch (Exception error) when (error is JsonException or InvalidOperationException or NullReferenceException) { problem = error.Message; }
        Check(problem is null && spec is not null && !spec.ArgsSchemaJson.Contains('@'), "element.array args schema uses only enforced keywords", problem ?? "");
        Check(spec is not null && spec.ArgsSchemaJson.Contains("the originals being the first one", StringComparison.Ordinal) && spec.ArgsSchemaJson.Contains("Group and Associate", StringComparison.Ordinal)
            && spec.ArgsSchemaJson.Contains("give linear or radial, not both", StringComparison.Ordinal) && spec.Description.Contains("within 0.5 mm", StringComparison.Ordinal),
            "element.array says what count counts, what grouped means, that one layout is given and how close each copy is read back");
        var all = RevitCommandCatalogue.All.ToList();
        var slabEdgeAt = all.FindIndex(candidate => candidate.Name == "slab_edge.create");
        Check(slabEdgeAt >= 0 && all.Skip(slabEdgeAt + 1).SequenceEqual(RevitCommandCatalogue.Arrays.Concat(RevitCommandCatalogue.Railings).Concat(RevitCommandCatalogue.WallOpenings).Concat(RevitCommandCatalogue.WallAttaches).Concat(RevitCommandCatalogue.FoundationSlabs).Concat(RevitCommandCatalogue.Batch)), "All lists element.array after slab_edge.create (P9-19), then railing.create (P9-20), before command.batch");
        // P9-23 adds view_cannot_hold_array: an active view that cannot hold the array is not the elements' fault.
        Check(RevitArrayCodes.ElementNotArrayable == "element_not_arrayable" && RevitArrayCodes.ArrayTooLarge == "array_too_large" && RevitArrayCodes.ViewCannotHoldArray == "view_cannot_hold_array"
            && RevitArrayCodes.All.SequenceEqual(new[] { "element_not_arrayable", "array_too_large", "view_cannot_hold_array" })
            && RevitArrayCodes.All.All(code => !RevitCommandCodes.ClientSide.Contains(code) && !RevitCommandCodes.ExecutorReserved.Contains(code) && !RevitTransformCodes.All.Contains(code) && !RevitRotateMirrorCodes.All.Contains(code))
            && RevitArrayCodes.ViewCannotHoldArray != RevitCalloutCodes.ParentNotCalloutCapable && RevitArrayCodes.ViewCannotHoldArray != RevitDetailItemCodes.ViewNotDetailCapable,
            "an element that cannot be arrayed, a result above the bound and a view that cannot hold the array have codes of their own, never answered by the client", string.Join(",", RevitArrayCodes.All));
        Check(spec is not null && spec.Description.Contains("view_cannot_hold_array", StringComparison.Ordinal) && spec.Description.Contains("face-hosted", StringComparison.Ordinal) && spec.Description.Contains("counted before the write", StringComparison.Ordinal)
            && spec.Description.Contains("embedded walls", StringComparison.Ordinal) && spec.Description.Contains("after the write", StringComparison.Ordinal),
            "element.array says which views are refused, that face-hosted families go only with their host and that inserts are counted before the write", spec?.Description ?? "");
        // P9-26: a detail view looking up is held like a plan as well as one looking down (CheckView), and the text says so.
        Check(spec is not null && spec.Description.Contains("a detail view looking straight down or up is held like a plan", StringComparison.Ordinal),
            "element.array says a detail view looking straight down or up is held like a plan", spec?.Description ?? "");
        // P9-32: a view direction made only of subnormal components is named as unreadable, like CheckView refuses it.
        Check(spec is not null && spec.Description.Contains("a section, elevation or detail view whose direction cannot be read (zero, not finite or made only of subnormal components)", StringComparison.Ordinal),
            "element.array names a view direction made only of subnormal components as unreadable", spec?.Description ?? "");
        Check(RevitArrayRules.MinCount == 2 && RevitArrayRules.MaxCount == 100 && RevitArrayRules.MaxNewElements == 1000 && RevitArrayRules.ToleranceMm == 0.5 && RevitArrayRules.NewElements(11, 100) == 1089,
            "the array bounds: 2 to 100 members, at most 1000 new elements, copies read back within 0.5 mm");
    }

    static void Binding()
    {
        var linear = Accepts("a linear array is accepted", Linear(Uids(WallUid, ChairUid), 3, 0, 1500, 0));
        Check(linear is { Count: 3, Grouped: false, ElementUids: [WallUid, ChairUid], Layout: LinearArrayLayout { Vector: var vector } } && Near(vector.Dx.Millimetres, 0) && Near(vector.Dy.Millimetres, 1500) && Near(vector.Dz.Millimetres, 0),
            "uids, count, grouped and the step vector bind");
        var radial = Accepts("a radial array is accepted", Radial(Uids(ChairUid), 8, 100, -200, 45, grouped: true));
        Check(radial is { Count: 8, Grouped: true, Layout: RadialArrayLayout { AngleDeg: 45 } layout } && Near(layout.Center.X.Millimetres, 100) && Near(layout.Center.Y.Millimetres, -200) && Near(layout.Angle.Radians, Math.PI / 4),
            "the centre, the step angle (as sent and in radians) and grouped bind");
        Rejects("a count of 1", Linear(Uids(WallUid), 1, 1000, 0, 0), RevitCommandCodes.ArgsInvalid, "args.count", "count under 2");
        Rejects("a count of 0", Linear(Uids(WallUid), 0, 1000, 0, 0), RevitCommandCodes.ArgsInvalid, "args.count");
        Rejects("a count of 101", Linear(Uids(WallUid), 101, 10, 0, 0), RevitCommandCodes.ArgsInvalid, "args.count", "2 to 100");
        Rejects("a fractional count", With(Linear(Uids(WallUid), 2, 1000, 0, 0), "count", 2.5), RevitCommandCodes.ArgsInvalid, "args.count");
        Rejects("a count given as text", With(Linear(Uids(WallUid), 2, 1000, 0, 0), "count", "3"), RevitCommandCodes.ArgsInvalid, "args.count");
        Accepts("a count of 2", Linear(Uids(WallUid), 2, 1000, 0, 0));
        Accepts("10 elements x 99 copies (990 new elements)", Linear(Uids(Enumerable.Range(1, 10).Select(Numbered).ToArray()), 100, 10, 0, 0));
        Rejects("11 elements x 99 copies (1089 new elements)", Linear(Uids(Enumerable.Range(1, 11).Select(Numbered).ToArray()), 100, 10, 0, 0), RevitCommandCodes.ArgsInvalid, "args.count", "would add 1089 elements (11 x 99)");
        // Review P9-23: 100 walls in 100 members never reach the add-in: the client bound (100 x 99 = 9900) refuses them.
        Rejects("100 elements x 99 copies (9900 new elements) stay args_invalid", Linear(Uids(Enumerable.Range(1, 100).Select(Numbered).ToArray()), 100, 10, 0, 0), RevitCommandCodes.ArgsInvalid, "args.count", "would add 9900 elements (100 x 99)");
        // 1 wall in 100 members passes the client (99); holding 15 windows, the add-in's planned bound refuses it (16 x 99).
        var walled = Accepts("1 wall in 100 members passes the client bound", Linear(Uids(WallUid), 100, 10, 0, 0));
        if (walled is not null)
            Refuses("the same request with the wall holding 15 windows is array_too_large before the write", () => CommandRulesArray.CheckPlan(new ArrayViewFacts("FloorPlan", new[] { 0.0, 0, -1 }, false),
                () => new[] { new ArrayTargetFacts(Facts(WallUid, Curve(0, 0, 2000, 0)), Enumerable.Range(1, 15).Select(Numbered).ToArray()) }, CommandRulesArray.PatternOf(walled), walled.Grouped), RevitArrayCodes.ArrayTooLarge, "args.count", "would make 1584 new elements (16 per member");
        Rejects("101 elements", Linear(Uids(Enumerable.Range(1, 101).Select(Numbered).ToArray()), 2, 10, 0, 0), RevitCommandCodes.ArgsInvalid, "args.element_uids");
        Rejects("no elements", Linear(Uids(), 2, 10, 0, 0), RevitCommandCodes.ArgsInvalid, "args.element_uids");
        Rejects("an element twice (other capitals)", Linear(Uids(WallUid, WallUid.ToUpperInvariant()), 2, 10, 0, 0), RevitCommandCodes.ArgsInvalid, "args.element_uids[1]", "listed twice");
        Rejects("an element by name", Linear(Uids("Wall 1"), 2, 10, 0, 0), RevitCommandCodes.ArgsInvalid, "args.element_uids[0]");
        Rejects("no grouped", With(Linear(Uids(WallUid), 2, 1000, 0, 0), "grouped", null), RevitCommandCodes.ArgsInvalid, "args.grouped");
        Rejects("no count", With(Linear(Uids(WallUid), 2, 1000, 0, 0), "count", null), RevitCommandCodes.ArgsInvalid, "args.count");
        Rejects("neither linear nor radial", With(Linear(Uids(WallUid), 2, 1000, 0, 0), "linear", null), RevitCommandCodes.ArgsInvalid, "args.linear", "give linear {vector_mm} or radial");
        Rejects("both linear and radial", With(Linear(Uids(WallUid), 2, 1000, 0, 0), "radial", new JsonObject { ["center"] = new JsonArray(0, 0), ["angle_deg"] = 90 }), RevitCommandCodes.ArgsInvalid, "args.radial", "not both");
        Rejects("an unknown member", With(Linear(Uids(WallUid), 2, 1000, 0, 0), "mode", "linear"), RevitCommandCodes.ArgsInvalid, "args.mode");
        Rejects("an unknown member of linear", With(Linear(Uids(WallUid), 2, 1000, 0, 0), "linear", new JsonObject { ["vector_mm"] = new JsonArray(1000, 0, 0), ["spacing_mm"] = 1000 }), RevitCommandCodes.ArgsInvalid, "args.linear.spacing_mm");
        Rejects("a two-component vector", With(Linear(Uids(WallUid), 2, 1000, 0, 0), "linear", new JsonObject { ["vector_mm"] = new JsonArray(1000, 0) }), RevitCommandCodes.ArgsInvalid, "args.linear.vector_mm");
        Rejects("a zero vector", Linear(Uids(WallUid), 3, 0, 0, 0), RevitCommandCodes.LengthInvalid, "args.linear.vector_mm", "zero vector");
        Rejects("a 1.1 mm step", Linear(Uids(WallUid), 3, 1.1, 0, 0), RevitCommandCodes.LengthInvalid, "args.linear.vector_mm", "shorter than 1.2 mm");
        Accepts("a 1.2 mm step", Linear(Uids(WallUid), 3, 1.2, 0, 0));
        // P9-32: a step just under the minimum is printed under it, never as the minimum itself (1.19996 to 0.001 is 1.2).
        Rejects("a 1.19996 mm step is printed below the 1.2 mm minimum", Linear(Uids(WallUid), 3, 1.19996, 0, 0), RevitCommandCodes.LengthInvalid, "args.linear.vector_mm", "step shorter than 1.2 mm (1.19996 mm)");
        Rejects("a 1.1 mm step is still printed to 0.001", Linear(Uids(WallUid), 3, 1.1, 0, 0), RevitCommandCodes.LengthInvalid, "args.linear.vector_mm", "step shorter than 1.2 mm (1.1 mm)");
        // P9-35: a step too small for its squares (1e-200) is too short, not a zero vector, and no positive step prints as 0 mm.
        foreach (var (step, printed) in new[] { (0.0004, "0.0004"), (1e-150, "1E-150"), (1e-200, "1E-200"), (double.Epsilon, "5E-324") })
        {
            Rejects("a " + printed + " mm step along x is too short, not zero", Linear(Uids(WallUid), 3, step, 0, 0), RevitCommandCodes.LengthInvalid, "args.linear.vector_mm", "step shorter than 1.2 mm (" + printed + " mm)");
            Rejects("a " + printed + " mm step down is too short, not zero", Linear(Uids(WallUid), 3, 0, 0, -step), RevitCommandCodes.LengthInvalid, "args.linear.vector_mm", "step shorter than 1.2 mm (" + printed + " mm)");
        }
        Rejects("a step of three 1e-200 mm components is too short, not zero", Linear(Uids(WallUid), 3, 1e-200, -1e-200, 1e-200), RevitCommandCodes.LengthInvalid, "args.linear.vector_mm", "step shorter than 1.2 mm (1.7");
        Rejects("a negative-zero vector is still a zero vector", Linear(Uids(WallUid), 3, -0.0, 0, -0.0), RevitCommandCodes.LengthInvalid, "args.linear.vector_mm", "zero vector");
        // 280000^2 + 960000^2 = 1000000^2: exactly the 1 km limit.
        Accepts("a slanted step exactly 1 km long", Linear(Uids(WallUid), 2, 280_000, 960_000, 0));
        Rejects("a component beyond 1e8 mm", Linear(Uids(WallUid), 2, 2e8, 0, 0), RevitCommandCodes.LengthInvalid, "args.linear.vector_mm[0]");
        Accepts("the last member 1 km away", Linear(Uids(WallUid), 3, 0, 500_000, 0));
        Rejects("the last member past 1 km", Linear(Uids(WallUid), 3, 0, 500_001, 0), RevitCommandCodes.LengthInvalid, "args.linear.vector_mm", "1000002 mm from the originals");
        // P9-29: an extent just past 1 km is printed past it, never rounded to the limit itself (500000.0002 x 2).
        Rejects("the last member 1000000.0004 mm away is printed above the 1 km limit", Linear(Uids(WallUid), 3, 0, 500_000.0002, 0), RevitCommandCodes.LengthInvalid, "args.linear.vector_mm", "the last member would be 1000000.0004 mm from the originals; at most 1000000 mm");
        Rejects("a zero angle", Radial(Uids(ChairUid), 4, 0, 0, 0), RevitCommandCodes.AngleInvalid, "args.radial.angle_deg", "zero angle");
        Rejects("an angle under 0.01 degrees", Radial(Uids(ChairUid), 4, 0, 0, 0.005), RevitCommandCodes.AngleInvalid, "args.radial.angle_deg", "under 0.01");
        // P9-35: an angle just under the minimum is printed under it, with its sign, never as 0.01 or 0.
        foreach (var (angle, printed) in new[] { (0.0099999999, "0.0099999999"), (0.009999999999999998, "0.009999999999999998"), (0.005, "0.005"), (0.000004, "0.000004"), (1e-150, "1E-150") })
        {
            Rejects("an angle of " + printed + " degrees is printed below the minimum", Radial(Uids(ChairUid), 4, 0, 0, angle), RevitCommandCodes.AngleInvalid, "args.radial.angle_deg", "angle under 0.01 degrees (" + printed + ")");
            Rejects("an angle of -" + printed + " degrees is printed below the minimum with its sign", Radial(Uids(ChairUid), 4, 0, 0, -angle), RevitCommandCodes.AngleInvalid, "args.radial.angle_deg", "angle under 0.01 degrees (-" + printed + ")");
        }
        // Review P9-35: an angle is printed to 0.00001 degrees at least, so every hundred-thousandth under 0.01 reads as sent.
        foreach (var (angle, printed) in new[] { (0.0012, "0.0012"), (-0.0012, "-0.0012"), (0.0005, "0.0005"), (-0.0005, "-0.0005"), (0.0049, "0.0049"), (0.0094, "0.0094") })
            Rejects("an angle of " + printed + " degrees is printed as sent", Radial(Uids(ChairUid), 4, 0, 0, angle), RevitCommandCodes.AngleInvalid, "args.radial.angle_deg", "angle under 0.01 degrees (" + printed + ")");
        var misprinted = Enumerable.Range(1, 999).Where(i => Thrown(() => Parse(Radial(Uids(ChairUid), 4, 0, 0, i / 100000.0)))?.Detail != "angle under 0.01 degrees (" + (i / 100000.0).ToString("0.#####", System.Globalization.CultureInfo.InvariantCulture) + ")").ToArray();
        Check(misprinted.Length == 0, "every hundred-thousandth of a degree under 0.01 is printed as sent", misprinted.Length + " misprinted, first " + misprinted.FirstOrDefault() + "/100000");
        Accepts("an angle of 0.01 degrees", Radial(Uids(ChairUid), 4, 0, 0, 0.01));
        Accepts("an angle of -0.01 degrees", Radial(Uids(ChairUid), 4, 0, 0, -0.01));
        Rejects("4 members 120 degrees apart (a full turn)", Radial(Uids(ChairUid), 4, 0, 0, 120), RevitCommandCodes.AngleInvalid, "args.radial.angle_deg", "a full turn or more: (count - 1) x angle_deg is 360");
        Rejects("3 members -200 degrees apart", Radial(Uids(ChairUid), 3, 0, 0, -200), RevitCommandCodes.AngleInvalid, "args.radial.angle_deg", "is 400 degrees");
        Accepts("4 members -119.9 degrees apart", Radial(Uids(ChairUid), 4, 0, 0, -119.9));
        Accepts("8 members 45 degrees apart round a circle", Radial(Uids(ChairUid), 8, 0, 0, 45));
        Rejects("a centre beyond 1e8 mm", Radial(Uids(ChairUid), 2, 0, 2e8, 45), RevitCommandCodes.LengthInvalid, "args.radial.center[1]");
        Rejects("a radial array without its angle", With(Radial(Uids(ChairUid), 2, 0, 0, 45), "radial", new JsonObject { ["center"] = new JsonArray(0, 0) }), RevitCommandCodes.ArgsInvalid, "args.radial.angle_deg");
    }

    static void ClientPath()
    {
        var policy = new RevitCommandPolicy(new[] { @"C:\Repo\.bim\native-runs" });
        var forwarded = new List<string>();
        string? Transport(string pipe, string line) { forwarded.Add(line); return null; }
        var noLinks = new RevitFileSystemProbe(_ => false, _ => null);
        var sample = Linear(Uids(WallUid), 3, 0, 1500, 0);
        Check(RevitCommandService.Run("bim-agentic-os-2025-4242", Envelope(Command, sample).ToJsonString(), policy, Transport, noLinks).Forwarded && forwarded.Count == 1, "element.array on an enabled copy is forwarded");
        var refused = RevitCommandService.Run("bim-agentic-os-2025-4242", Envelope(Command, sample, RealPath).ToJsonString(), policy, Transport, noLinks);
        Check(refused.IsError && !refused.Forwarded && forwarded.Count == 1 && (string?)JsonNode.Parse(refused.Line)!["code"] == RevitCommandCodes.DocumentNotEnabled, "element.array on a real project is document_not_enabled and never forwarded", refused.Line);
        var single = RevitCommandService.Run("bim-agentic-os-2025-4242", Envelope(Command, Linear(Uids(WallUid), 1, 0, 1500, 0)).ToJsonString(), policy, Transport, noLinks);
        Check(single.IsError && !single.Forwarded && forwarded.Count == 1 && (string?)JsonNode.Parse(single.Line)!["code"] == RevitCommandCodes.ArgsInvalid, "a count under 2 is refused before the pipe", single.Line);
        JsonObject Batch(JsonObject args) => new() { ["steps"] = new JsonArray(new JsonObject { ["operation_id"] = "s-0", ["command"] = Command, ["args"] = args }) };
        Check(RevitCommandProtocol.Parse(Envelope("command.batch", Batch(sample)).ToJsonString()).Args is CommandBatchArgs { Steps: [{ Args: ElementArrayArgs { Count: 3 } }] }, "element.array binds as a command.batch step");
        Refuses("a zero angle is refused under its step", () => RevitCommandProtocol.Parse(Envelope("command.batch", Batch(Radial(Uids(ChairUid), 3, 0, 0, 0))).ToJsonString()), RevitCommandCodes.AngleInvalid, "args.steps[0].args.radial.angle_deg");
    }

    static TransformLocation Curve(double x0, double y0, double x1, double y1, double z = 0) => new(TransformLocationKinds.Curve, new[] { x0, y0, z }, new[] { x1, y1, z });
    static TransformLocation PointAt(double x, double y, double? rotation = null, double z = 0) => new(TransformLocationKinds.Point, new[] { x, y, z }, null, rotation);
    static TransformLocation Box(double x0, double y0, double x1, double y1) => new(TransformLocationKinds.Box, new[] { x0, y0, 0.0 }, new[] { x1, y1, 3000.0 });
    static TransformTargetFacts Facts(string uid, TransformLocation? location, bool pinned = false, bool viewSpecific = false, bool grouped = false, bool hosted = false, bool hostPresent = true, string? host = null) =>
        new(uid, pinned, viewSpecific, grouped, hosted, hostPresent, location, host);
    // Linear: one step (0, 1500, 0); radial: about (-1000, 0) by 90 degrees; both 3 members.
    static readonly ArrayPattern Along = new(3, new[] { 0.0, 1500, 0 }, null);
    static readonly ArrayPattern Round = new(3, null, new PlanRotation(-1000, 0, Math.PI / 2, 90));
    static readonly TransformTargetFacts Wall = Facts(WallUid, Curve(0, 0, 2000, 0));
    static readonly TransformTargetFacts Door = Facts(DoorUid, PointAt(1000, 0, 0), hosted: true, host: WallUid);

    static void Targets()
    {
        void RefusesTargets(string name, TransformTargetFacts[] facts, ArrayPattern pattern, bool grouped, string code, string field, string detail) =>
            Refuses(name, () => CommandRulesArray.CheckTargets(facts, pattern, grouped), code, field, detail);
        void AcceptsTargets(string name, TransformTargetFacts[] facts, ArrayPattern pattern, bool grouped)
        {
            var error = Thrown(() => CommandRulesArray.CheckTargets(facts, pattern, grouped));
            Check(error is null, name, error is null ? "" : error.Code + " at " + error.Field + " (" + error.Detail + ")");
        }
        RefusesTargets("a pinned element", new[] { Wall, Facts(ChairUid, PointAt(0, 0), pinned: true) }, Along, false, RevitTransformCodes.ElementPinned, "args.element_uids[1]", ChairUid + " is pinned");
        RefusesTargets("a view-specific element", new[] { Facts(ChairUid, PointAt(0, 0), viewSpecific: true) }, Along, false, RevitTransformCodes.ElementViewSpecific, "args.element_uids[0]", "view-specific");
        RefusesTargets("a group member", new[] { Facts(ChairUid, PointAt(0, 0), grouped: true) }, Along, true, RevitTransformCodes.ElementInGroup, "args.element_uids[0]", "group member");
        RefusesTargets("a hosted element whose host is gone", new[] { Facts(DoorUid, PointAt(0, 0), hosted: true, hostPresent: false) }, Along, false, RevitTransformCodes.HostMissing, "args.element_uids[0]", "host is missing");
        RefusesTargets("an element without a location", new[] { Facts(ChairUid, null) }, Along, false, RevitArrayCodes.ElementNotArrayable, "args.element_uids[0]", "no location point");
        RefusesTargets("a pinned element without a location is pinned first", new[] { Facts(ChairUid, null, pinned: true) }, Along, false, RevitTransformCodes.ElementPinned, "args.element_uids[0]", "pinned");
        AcceptsTargets("a wall in a linear array", new[] { Wall }, Along, false);
        AcceptsTargets("a box-only element in a linear array", new[] { Facts(BoxUid, Box(0, 0, 500, 500)) }, Along, false);
        RefusesTargets("a box-only element in a radial array", new[] { Facts(BoxUid, Box(0, 0, 500, 500)) }, Round, false, RevitArrayCodes.ElementNotArrayable, "args.element_uids[0]", "bounding box");
        AcceptsTargets("a door alone along its wall, ungrouped", new[] { Door }, new ArrayPattern(3, new[] { 1000.0, 0, 0 }, null), false);
        RefusesTargets("a door alone in a grouped array", new[] { Door }, new ArrayPattern(3, new[] { 1000.0, 0, 0 }, null), true, RevitArrayCodes.ElementNotArrayable, "args.element_uids[0]", "in a grouped array a hosted element goes only with its host; include the host");
        RefusesTargets("a door alone in a radial array", new[] { Door }, Round, false, RevitArrayCodes.ElementNotArrayable, "args.element_uids[0]", "in a radial array a hosted element goes only with its host");
        // Review P9-21: in a grouped array Revit would group the host's doors and windows with it, but the array call
        // receives only the host (a carried hosted target is left out of the ids): a hosted target and its host together
        // are refused in a grouped array, linear or radial; ungrouped they stay accepted as in element.copy, the door
        // copied with its wall and read back as its own copy.
        RefusesTargets("a door with its wall in a radial grouped array", new[] { Door, Wall }, Round, true, RevitArrayCodes.ElementNotArrayable, "args.element_uids[0]", "which is also a target: in a grouped array Revit groups a host's doors and windows with it; array the host alone");
        RefusesTargets("a wall with its door in a linear grouped array", new[] { Wall, Door }, Along, true, RevitArrayCodes.ElementNotArrayable, "args.element_uids[1]", "array the host alone");
        AcceptsTargets("a door with its wall in a radial array, ungrouped", new[] { Door, Wall }, Round, false);
        AcceptsTargets("a wall with its door in a linear array, ungrouped", new[] { Wall, Door }, Along, false);
        Check(CommandRulesTransform.TransformIds(new[] { Door, Wall }).Transformed.SequenceEqual(new[] { WallUid }), "ungrouped, the door goes with its wall: the array call gets the wall only");
        AcceptsTargets("a door with its wall, its host named in other capitals", new[] { Door with { HostUid = WallUid.ToUpperInvariant() }, Wall }, Round, false);
        // A chair at the centre without a readable rotation: every radial copy lands on it.
        RefusesTargets("a chair on the axis without a rotation", new[] { Facts(ChairUid, PointAt(-1000, 0)) }, Round, false, RevitArrayCodes.ElementNotArrayable, "args.element_uids[0]", "copy 1 within 0.5 mm");
        AcceptsTargets("a chair on the axis with a rotation (the copies turn)", new[] { Facts(ChairUid, PointAt(-1000, 0, 0)) }, Round, false);
        // A chair 0.3 mm off the axis turned by 90 degrees moves 0.42 mm: still unreadable.
        RefusesTargets("a chair 0.3 mm off the axis without a rotation", new[] { Facts(ChairUid, PointAt(-999.7, 0)) }, Round, false, RevitArrayCodes.ElementNotArrayable, "args.element_uids[0]", "0.5 mm");
        AcceptsTargets("a chair 1 mm off the axis without a rotation (moves 1.41 mm)", new[] { Facts(ChairUid, PointAt(-999, 0)) }, Round, false);
        // Review P9-21: a later radial copy back within 0.5 mm of the original. (1000, 0) about (0, 0): copy 2 of 179.99
        // degrees turns it 359.98 degrees, 2 x 1000 x sin(0.01 degrees) = 0.349 mm from where it was.
        var halfTurn = new ArrayPattern(3, null, new PlanRotation(0, 0, 179.99 * Math.PI / 180, 179.99));
        RefusesTargets("copy 2 of a 179.99 degree array back on the original", new[] { Facts(ChairUid, PointAt(1000, 0)) }, halfTurn, false, RevitArrayCodes.ElementNotArrayable, "args.element_uids[0]", "copy 2 within 0.5 mm");
        AcceptsTargets("2 members 179.99 degrees apart", new[] { Facts(ChairUid, PointAt(1000, 0)) }, halfTurn with { Count = 2 }, false);
        AcceptsTargets("copy 2 back near the original with a rotation that differs", new[] { Facts(ChairUid, PointAt(1000, 0, 0)) }, halfTurn, false);
        // Review P9-21: a radial reach like the linear 1 km: no point of a target farther than 1000000 mm from the axis.
        var far = new ArrayPattern(2, null, new PlanRotation(0, 0, Math.PI / 2, 90));
        RefusesTargets("a wall reaching 1000000.5 mm from the axis", new[] { Facts(WallUid, Curve(0, 10, 1_000_000.5, 0)) }, far, false, RevitArrayCodes.ElementNotArrayable, "args.element_uids[0]", "1000000.5 mm from the radial axis; at most 1000000 mm");
        // P9-29: a reach just past 1 km is printed past it, never as the limit itself: 1000000.0004 mm, and the double right
        // after 1000000 (1000000.0000000001, past the 15 digits of a custom format) through the round-trip fallback.
        RefusesTargets("a wall reaching 1000000.0004 mm is printed above the 1 km limit", new[] { Facts(WallUid, Curve(0, 10, 1_000_000.0004, 0)) }, far, false, RevitArrayCodes.ElementNotArrayable, "args.element_uids[0]", "reaches 1000000.0004 mm from the radial axis; at most 1000000 mm");
        RefusesTargets("a wall reaching the double after 1000000 mm is printed above the 1 km limit", new[] { Facts(WallUid, Curve(0, 10, Math.BitIncrement(1_000_000.0), 0)) }, far, false, RevitArrayCodes.ElementNotArrayable, "args.element_uids[0]", "reaches 1000000.0000000001 mm from the radial axis");
        AcceptsTargets("a wall reaching 999999 mm from the axis", new[] { Facts(WallUid, Curve(0, 10, 999_999, 0)) }, far, false);
        AcceptsTargets("a linear array is not bound by a radial reach", new[] { Facts(WallUid, Curve(0, 10, 2_000_000, 0)) }, Along, false);
        var revit = CommandRulesArray.RevitRefused("One or more elements cannot be arrayed.");
        Check(revit.Code == RevitArrayCodes.ElementNotArrayable && revit.Field == "args.element_uids" && revit.Detail == "Revit refused to array these elements: One or more elements cannot be arrayed.", "Revit's own refusal of the array call is element_not_arrayable at the target list");
        var pattern = Safe("the pattern of a linear request", () => CommandRulesArray.PatternOf((ElementArrayArgs)Parse(Linear(Uids(WallUid), 3, 0, 1500, 0))));
        var turn = Safe("the pattern of a radial request", () => CommandRulesArray.PatternOf((ElementArrayArgs)Parse(Radial(Uids(WallUid), 4, -1000, 0, -90))));
        Check(pattern is { Count: 3, Turn: null, Vector: [0, 1500, 0] } && turn is { Count: 4, Vector: null, Turn: { CenterX: -1000, CenterY: 0, AngleDeg: -90, AngleRad: var angleRad } } && Near(angleRad, -Math.PI / 2),
            "the executor's pattern is the request's count and step");
    }

    static bool At(double[] point, params double[] expected) => point.Length == expected.Length && point.Zip(expected).All(pair => Near(pair.First, pair.Second, 1e-6));

    static void Expected()
    {
        // Linear (0, 1500, 0): member 2 of the wall (0,0)-(2000,0) at (0,3000)-(2000,3000).
        var shifted = CommandRulesArray.Expected(Wall.Location!, Along, 2);
        Check(At(shifted.A, 0, 3000, 0) && At(shifted.B!, 2000, 3000, 0), "a linear copy is shifted by step x the vector");
        // Radial about (-1000, 0) by 90: (0,0) is (1000, 0) from the centre -> (0, 1000) -> (-1000, 1000); (2000,0) -> (-1000, 3000).
        var turned = CommandRulesArray.Expected(Wall.Location!, Round, 1);
        Check(At(turned.A, -1000, 1000, 0) && At(turned.B!, -1000, 3000, 0), "a radial copy is turned by the angle about the centre");
        // Step 2 (180 degrees): (0,0) -> (-2000, 0), (2000,0) -> (-4000, 0).
        var opposite = CommandRulesArray.Expected(Wall.Location!, Round, 2);
        Check(At(opposite.A, -2000, 0, 0) && At(opposite.B!, -4000, 0, 0), "radial copy 2 is turned by twice the angle");
        // A chair at (5000, 0) turned 0.5 rad, about (0, 0) by 30 degrees: (4330.127, 2500), rotation 0.5 + pi/6.
        var chair = CommandRulesArray.Expected(PointAt(5000, 0, 0.5), new ArrayPattern(2, null, new PlanRotation(0, 0, Math.PI / 6, 30)), 1);
        Check(Near(chair.A[0], 4330.127, 1e-3) && Near(chair.A[1], 2500, 1e-9) && chair.RotationRad is { } rotation && Near(rotation, 0.5 + Math.PI / 6), "a radial copy of a point instance turns its rotation by the angle");
        Check(CommandRulesArray.Compare(shifted, shifted with { A = new[] { 0.3, 3000.3, 0.0 } }, "copy") is null, "0.42 mm off is within 0.5 mm");
        Check(CommandRulesArray.Compare(shifted, shifted with { A = new[] { 0.0, 3000.6, 0.0 } }, "copy") is { } far && far.Contains("expected (0, 3000, 0) within 0.5 mm", StringComparison.Ordinal), "0.6 mm off is a mismatch naming the expected point");
        Check(CommandRulesArray.Compare(chair, chair with { RotationRad = 0.5 }, "copy") is { } spun && spun.Contains("rotation is 28.648 degrees, expected 58.648", StringComparison.Ordinal), "a copy whose rotation did not turn is a mismatch");
        Check(CommandRulesArray.Compare(chair, chair with { RotationRad = null }, "copy") is { } lost && lost.Contains("cannot be read", StringComparison.Ordinal), "a copy whose rotation cannot be read is a mismatch");
        Check(CommandRulesArray.Compare(chair, chair with { RotationRad = 0.5 + Math.PI / 6 + 2 * Math.PI }, "copy") is null, "rotations compare modulo a full turn");
        Check(CommandRulesArray.Compare(shifted, null, "copy") is { } none && none.Contains("no readable location", StringComparison.Ordinal), "a copy without a location is a mismatch");
        Check(CommandRulesArray.Compare(shifted, PointAt(0, 3000), "copy") is { } kind && kind.Contains("location point where a location curve", StringComparison.Ordinal), "a copy of another location kind is a mismatch");
    }

    static TransformCandidate Candidate(string uid, string key, TransformLocation? location) => new(uid, key, location);

    static void Mapping()
    {
        var sources = new[] { Candidate(WallUid, WallKey, Wall.Location), Candidate(ChairUid, ChairKey, PointAt(500, -500, 0)) };
        // Linear (0, 1500, 0), 3 members: the wall at y 1500 and 3000, the chair at (500, 1000) and (500, 2500); Revit's
        // order mixed up, a door copied with the wall, each copy within 0.5 mm.
        var created = new[]
        {
            Candidate(Copy4, ChairKey, PointAt(500, 2500.2, 0)),
            Candidate(DoorCopy, DoorKey, PointAt(1000, 1500, 0)),
            Candidate(Copy2, WallKey, Curve(0, 3000, 2000, 3000.3)),
            Candidate(Copy1, WallKey, Curve(0, 1500, 2000, 1500)),
            Candidate(Copy3, ChairKey, PointAt(500, 1000, 0)),
        };
        var mapping = Safe("map a linear array", () => CommandRulesArray.MapCopies(sources, created, Along));
        Check(mapping is { Mismatch: null } && mapping.Copies.SequenceEqual(new[] { new ArrayCopy(WallUid, 1, Copy1), new ArrayCopy(ChairUid, 1, Copy3), new ArrayCopy(WallUid, 2, Copy2), new ArrayCopy(ChairUid, 2, Copy4) }) && mapping.AlsoCreated.SequenceEqual(new[] { DoorCopy }),
            "every copy is mapped to its source and member, step by step; the door is also created", mapping is null ? "" : string.Join(",", mapping.Copies) + " / " + mapping.Mismatch);
        Check(CommandRulesArray.Created(mapping!, null).SequenceEqual(new[] { Copy1, Copy3, Copy2, Copy4, DoorCopy }), "created lists the copies step by step, then the extra copies");
        // Member 2 of the wall at 1.5 x the step (a step read as half again): no copy where member 2 belongs.
        var off = created.Select(candidate => candidate.Uid == Copy2 ? candidate with { Location = Curve(0, 4500, 2000, 4500) } : candidate).ToArray();
        Check(CommandRulesArray.MapCopies(sources, off, Along).Mismatch is { } missing && missing.Contains("copy 2 of " + WallUid + " belongs, at (0, 3000, 0)", StringComparison.Ordinal), "a copy away from its member is a mismatch naming the source and member");
        Check(CommandRulesArray.MapCopies(sources, created.Where(candidate => candidate.Uid != Copy3).ToArray(), Along).Mismatch is { } lostCopy && lostCopy.Contains("copy 1 of " + ChairUid, StringComparison.Ordinal), "a missing copy is a mismatch");
        var otherKind = created.Select(candidate => candidate.Uid == Copy1 ? candidate with { Key = "Wall|-2000011|type-300" } : candidate).ToArray();
        Check(CommandRulesArray.MapCopies(sources, otherKind, Along).Mismatch is not null, "a copy of another type does not count");
        var tooFar = created.Select(candidate => candidate.Uid == Copy4 ? candidate with { Location = PointAt(500, 2500.6, 0) } : candidate).ToArray();
        Check(CommandRulesArray.MapCopies(sources, tooFar, Along).Mismatch is not null, "a copy 0.6 mm off does not count");
        // Radial about (-1000, 0) by 90: the wall's copies at (-1000,1000)-(-1000,3000) and (-2000,0)-(-4000,0).
        var round = new[] { Candidate(Copy2, WallKey, Curve(-2000, 0, -4000, 0)), Candidate(Copy1, WallKey, Curve(-1000, 1000, -1000, 3000)) };
        Check(Safe("map a radial array", () => CommandRulesArray.MapCopies(sources.Take(1).ToArray(), round, Round)) is { Mismatch: null } radial && radial.Copies.SequenceEqual(new[] { new ArrayCopy(WallUid, 1, Copy1), new ArrayCopy(WallUid, 2, Copy2) }),
            "radial copies are mapped by member");
        // Turned the wrong way (clockwise): the first copy at (-1000,-1000)-(-1000,-3000).
        var clockwise = new[] { Candidate(Copy2, WallKey, Curve(-2000, 0, -4000, 0)), Candidate(Copy1, WallKey, Curve(-1000, -1000, -1000, -3000)) };
        Check(CommandRulesArray.MapCopies(sources.Take(1).ToArray(), clockwise, Round).Mismatch is { } wrongWay && wrongWay.Contains("copy 1 of " + WallUid + " belongs, at (-1000, 1000, 0)", StringComparison.Ordinal), "a radial array turned the wrong way is a mismatch");
        // Nearest first would strand a slot: copies expected at x = 0 (A) and x = 0.4 (B); c1 at 0.2 suits both, c2 at
        // -0.3 suits A only. Augmenting paths give A c2 and B c1.
        var near = new[] { Candidate(ChairUid, ChairKey, PointAt(-1000, 0)), Candidate(BoxUid, ChairKey, PointAt(-999.6, 0)) };
        var crowded = new[] { Candidate(Copy1, ChairKey, PointAt(0.2, 0)), Candidate(Copy2, ChairKey, PointAt(-0.3, 0)) };
        Check(Safe("map crowded copies", () => CommandRulesArray.MapCopies(near, crowded, new ArrayPattern(2, new[] { 1000.0, 0, 0 }, null))) is { Mismatch: null } paths
            && paths.Copies.SequenceEqual(new[] { new ArrayCopy(ChairUid, 1, Copy2), new ArrayCopy(BoxUid, 1, Copy1) }), "a copy taken by a nearer slot is re-paired so every slot gets one");
        Check(CommandRulesArray.MapCopies(new[] { Candidate(ChairUid, ChairKey, null) }, crowded, Along).Mismatch is { } unlocated && unlocated.Contains("no location", StringComparison.Ordinal), "a source without a location cannot be mapped");
    }

    // Review P9-21: the new elements the write made (copies and the hosted elements copied with them, not the member groups
    // or the array element) are bounded after the write too: 1 wall with 15 windows in 100 members is 99 x 16 = 1584.
    static void Total()
    {
        Refuses("1584 new elements after the write", () => CommandRulesArray.CheckTotal(1584), RevitArrayCodes.ArrayTooLarge, "args.count", "1584 new elements (the copies and the doors and windows copied with them); at most 1000");
        Refuses("1001 new elements after the write", () => CommandRulesArray.CheckTotal(1001), RevitArrayCodes.ArrayTooLarge, "args.count", "1001");
        var error = Thrown(() => CommandRulesArray.CheckTotal(1000));
        Check(error is null, "1000 new elements after the write are accepted", error?.Code ?? "");
    }

    static void AcceptsArray(string name, Action action)
    {
        var error = Thrown(action);
        Check(error is null, name, error is null ? "" : error.Code + " at " + error.Field + " (" + error.Detail + ")");
    }

    static ArrayTargetFacts Plain(TransformTargetFacts facts, params string[] inserts) => new(facts, inserts);

    // P9-23: the new elements counted before the write, with the hosted inserts (doors, windows, openings) Revit copies
    // with each target, each counted once: (targets and their inserts) x (count - 1).
    static void Planned()
    {
        // Wall i at Numbered(i x 1000), its windows Numbered(i x 1000 + 1 ... + n).
        static ArrayTargetFacts WallWith(int i, int windows) =>
            Plain(Facts(Numbered(i * 1000), Curve(0, i * 1000, 2000, i * 1000)), Enumerable.Range(1, windows).Select(w => Numbered(i * 1000 + w)).ToArray());
        // 100 walls each holding 50 windows: 100 + 5000 = 5100 per member, x 99 = 504900.
        var hundred = Enumerable.Range(1, 100).Select(i => WallWith(i, 50)).ToArray();
        Check(CommandRulesArray.PlannedNewElements(hundred, 100) == 504900, "100 walls each holding 50 windows in 100 members make 504900 new elements", CommandRulesArray.PlannedNewElements(hundred, 100).ToString(System.Globalization.CultureInfo.InvariantCulture));
        Refuses("100 walls each holding 50 windows, count 100, refused before the write", () => CommandRulesArray.CheckPlanned(hundred, 100), RevitArrayCodes.ArrayTooLarge, "args.count", "would make 504900 new elements (5100 per member");
        // 1 wall holding 15 windows in 100 members: the client sees 1 x 99 = 99, the add-in 16 x 99 = 1584.
        Refuses("1 wall holding 15 windows in 100 members (1584) refused before the write", () => CommandRulesArray.CheckPlanned(new[] { WallWith(1, 15) }, 100), RevitArrayCodes.ArrayTooLarge, "args.count", "would make 1584 new elements (16 per member");
        Refuses("the planned bound says nothing was arrayed", () => CommandRulesArray.CheckPlanned(new[] { WallWith(1, 15) }, 100), RevitArrayCodes.ArrayTooLarge, "args.count", "nothing was arrayed");
        // 1 wall holding 9 windows in 100 members: 10 x 99 = 990.
        Check(CommandRulesArray.PlannedNewElements(new[] { WallWith(1, 9) }, 100) == 990, "1 wall holding 9 windows in 100 members make 990 new elements");
        AcceptsArray("1 wall holding 9 windows in 100 members (990) is accepted", () => CommandRulesArray.CheckPlanned(new[] { WallWith(1, 9) }, 100));
        // 1 wall holding 999 inserts in 2 members: 1000 accepted; 1000 inserts: 1001 refused.
        AcceptsArray("exactly 1000 new elements planned are accepted", () => CommandRulesArray.CheckPlanned(new[] { WallWith(1, 999) }, 2));
        Refuses("1001 new elements planned are refused", () => CommandRulesArray.CheckPlanned(new[] { WallWith(1, 1000) }, 2), RevitArrayCodes.ArrayTooLarge, "args.count", "1001");
        // The wall and its door both targets, the wall holding the door and a window: the door is counted once (3 per member).
        var wall = Plain(Wall, DoorUid.ToUpperInvariant(), Copy1);
        Check(CommandRulesArray.PlannedNewElements(new[] { wall, Plain(Door) }, 4) == 9, "a door that is a target and an insert of its wall is counted once", CommandRulesArray.PlannedNewElements(new[] { wall, Plain(Door) }, 4).ToString(System.Globalization.CultureInfo.InvariantCulture));
        // Two walls sharing an insert (a window in a wall joint is reported by both): counted once.
        Check(CommandRulesArray.PlannedNewElements(new[] { Plain(Wall, Copy1), Plain(Facts(BoxUid, Curve(2000, 0, 4000, 0)), Copy1) }, 2) == 3, "an insert reported by two targets is counted once");
    }

    static double[] OnCircle(double cx, double cy, double r, double degrees) => new[] { cx + r * Math.Cos(degrees * Math.PI / 180), cy + r * Math.Sin(degrees * Math.PI / 180), 0 };
    static ArrayTargetFacts ArcWall(double cx, double r, double from, double to, double through) =>
        new(Facts(WallUid, new TransformLocation(TransformLocationKinds.Curve, OnCircle(cx, 0, r, from), OnCircle(cx, 0, r, to))), Array.Empty<string>(), new ArrayArc(cx, 0, r, OnCircle(cx, 0, r, through)));

    // P9-23: the radial reach is the farthest point of a curve location, not only its ends.
    static void Reach()
    {
        var far = new ArrayPattern(2, null, new PlanRotation(0, 0, Math.PI / 2, 90));
        // An arc wall about (980000, 0) of radius 20100 from -80 to 40 degrees counter-clockwise (through -20): from the
        // axis at (0, 0) its ends are about 983690 and 995481 mm away and its middle about 998912 mm, but its point at 0
        // degrees, (1000100, 0), is 980000 + 20100 = 1000100 mm away.
        Refuses("an arc bulging past 1 km from the axis", () => CommandRulesArray.CheckTargets(new[] { ArcWall(980000, 20100, -80, 40, -20) }, far, false), RevitArrayCodes.ElementNotArrayable, "args.element_uids[0]", "reaches 1000100 mm from the radial axis; at most 1000000 mm");
        Refuses("the same arc drawn the other way", () => CommandRulesArray.CheckTargets(new[] { ArcWall(980000, 20100, 40, -80, -20) }, far, false), RevitArrayCodes.ElementNotArrayable, "args.element_uids[0]", "reaches 1000100 mm");
        // The same circle, the other arc (through 160 degrees): its farthest point is its end at 40 degrees, about 995481 mm.
        AcceptsArray("the other arc of the same circle stays within 1 km", () => CommandRulesArray.CheckTargets(new[] { ArcWall(980000, 20100, -80, 40, 160) }, far, false));
        // About (979800, 0): 979800 + 20100 = 999900 mm.
        AcceptsArray("an arc reaching 999900 mm is accepted", () => CommandRulesArray.CheckTargets(new[] { ArcWall(979800, 20100, -80, 40, -20) }, far, false));
        // A curve that is no arc (a spline) is read by its tessellated points: one at (1000200, 0).
        var spline = new ArrayTargetFacts(Facts(WallUid, Curve(990000, -5000, 990000, 5000)), Array.Empty<string>(), null, new[] { new[] { 990000.0, -5000, 0 }, new[] { 1000200.0, 0, 0 }, new[] { 990000.0, 5000, 0 } });
        Refuses("a spline bulging past 1 km from the axis", () => CommandRulesArray.CheckTargets(new[] { spline }, far, false), RevitArrayCodes.ElementNotArrayable, "args.element_uids[0]", "reaches 1000200 mm");
        // Review P9-23: an arc centred on the axis is everywhere its radius away: radius 1000001 refused (and 999999 accepted).
        ArrayTargetFacts Centred(double r) => new(Facts(WallUid, new TransformLocation(TransformLocationKinds.Curve, OnCircle(0, 0, r, 0), OnCircle(0, 0, r, 30))), Array.Empty<string>(), new ArrayArc(0, 0, r, OnCircle(0, 0, r, 15)));
        Refuses("an arc of radius 1000001 mm about the axis", () => CommandRulesArray.CheckTargets(new[] { Centred(1_000_001) }, far, false), RevitArrayCodes.ElementNotArrayable, "args.element_uids[0]", "reaches 1000001 mm");
        AcceptsArray("an arc of radius 999999 mm about the axis", () => CommandRulesArray.CheckTargets(new[] { Centred(999_999) }, far, false));
        // An axis inside the circle: centre (0, 900000), radius 150000, axis (0, 0). The arc from 0 to 180 degrees through
        // 90 passes (0, 1050000), 900000 + 150000 = 1050000 mm away; its ends are about 912414 mm away.
        ArrayTargetFacts Inside(double through) => new(Facts(WallUid, new TransformLocation(TransformLocationKinds.Curve, new[] { 150000.0, 900000, 0 }, new[] { -150000.0, 900000, 0 })), Array.Empty<string>(), new ArrayArc(0, 900000, 150000, new[] { 150000 * Math.Cos(through * Math.PI / 180), 900000 + 150000 * Math.Sin(through * Math.PI / 180), 0 }));
        Refuses("an arc through the far side of a circle round the axis's side", () => CommandRulesArray.CheckTargets(new[] { Inside(90) }, far, false), RevitArrayCodes.ElementNotArrayable, "args.element_uids[0]", "reaches 1050000 mm");
        AcceptsArray("the near arc of that circle (through 270 degrees, 750000 mm at its nearest)", () => CommandRulesArray.CheckTargets(new[] { Inside(270) }, far, false));
        AcceptsArray("a linear array is not bound by the arc's reach", () => CommandRulesArray.CheckTargets(new[] { ArcWall(980000, 20100, -80, 40, -20) }, Along, false));
        // P9-35: a reach whose squares overflow is still its own distance (3-4-5 triangle x 1e200), printed in few digits.
        static bool Close(double value, double expected) => Math.Abs(value / expected - 1) < 1e-12;
        ArrayTargetFacts To(double x, double y) => Plain(Facts(WallUid, Curve(0, 10, x, y)));
        Check(Close(CommandRulesArray.Reach(To(3e200, 4e200), 0, 0), 5e200), "a point at (3e200, 4e200) is 5e200 mm from the axis", CommandRulesArray.Reach(To(3e200, 4e200), 0, 0).ToString("R", System.Globalization.CultureInfo.InvariantCulture));
        Refuses("a wall reaching 1e200 mm from the axis", () => CommandRulesArray.CheckTargets(new[] { To(1e200, 0) }, far, false), RevitArrayCodes.ElementNotArrayable, "args.element_uids[0]", "reaches 1E+200 mm from the radial axis; at most 1000000 mm");
        // An arc about (3e200, 4e200) of radius 1e200 from 0 to 90 degrees passes its farthest point (53.13 degrees): 5e200 + 1e200.
        var huge = new ArrayTargetFacts(Facts(WallUid, Curve(4e200, 4e200, 3e200, 5e200)), Array.Empty<string>(), new ArrayArc(3e200, 4e200, 1e200, new[] { 3.8e200, 4.6e200, 0 }));
        Check(Close(CommandRulesArray.Reach(huge, 0, 0), 6e200), "an arc about (3e200, 4e200) of radius 1e200 reaches 6e200 mm", CommandRulesArray.Reach(huge, 0, 0).ToString("R", System.Globalization.CultureInfo.InvariantCulture));
        // A reach past double's range, or of a point that is not a number, is refused with its code, never printed or accepted.
        foreach (var (x, y) in new[] { (1.7e308, 1.7e308), (double.PositiveInfinity, 0.0), (double.NaN, 0.0) })
            Refuses("a wall end at (" + x + ", " + y + ") has no finite reach", () => CommandRulesArray.CheckTargets(new[] { To(x, y) }, far, false), RevitArrayCodes.ElementNotArrayable, "args.element_uids[0]", "distance from the radial axis is not a finite number");
    }

    // P9-23: a face-hosted family (a light on a ceiling, a fixture on a wall face) goes only with its host in a radial or
    // grouped array, like a door or window.
    static void FaceHosted()
    {
        const string LightUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-0005a005";
        ArrayTargetFacts Light(string? host) => new(Facts(LightUid, PointAt(500, 0, 0), host: host), Array.Empty<string>(), FaceHosted: true);
        var wall = Plain(Wall);
        Refuses("a face-hosted light alone in a radial array", () => CommandRulesArray.CheckTargets(new[] { Light(WallUid) }, Round, false), RevitArrayCodes.ElementNotArrayable, "args.element_uids[0]", "face-hosted");
        Refuses("a face-hosted light alone in a radial array names its host", () => CommandRulesArray.CheckTargets(new[] { Light(WallUid) }, Round, false), RevitArrayCodes.ElementNotArrayable, "args.element_uids[0]", WallUid + ", which is not a target: in a radial array a face-hosted element goes only with its host; include the host");
        Refuses("a face-hosted light alone in a grouped linear array", () => CommandRulesArray.CheckTargets(new[] { wall with { Transform = Facts(ChairUid, PointAt(0, 0)) }, Light(WallUid) }, Along, true), RevitArrayCodes.ElementNotArrayable, "args.element_uids[1]", "in a grouped array a face-hosted element goes only with its host");
        Refuses("a face-hosted light without a host element in a radial array", () => CommandRulesArray.CheckTargets(new[] { Light(null) }, Round, false), RevitArrayCodes.ElementNotArrayable, "args.element_uids[0]", "face-hosted");
        Refuses("a face-hosted light with its host in a grouped array", () => CommandRulesArray.CheckTargets(new[] { wall, Light(WallUid) }, Along, true), RevitArrayCodes.ElementNotArrayable, "args.element_uids[1]", "array the host alone");
        AcceptsArray("a face-hosted light alone in a linear array, ungrouped", () => CommandRulesArray.CheckTargets(new[] { Light(WallUid) }, Along, false));
        AcceptsArray("a face-hosted light with its host in a radial array, ungrouped", () => CommandRulesArray.CheckTargets(new[] { wall, Light(WallUid.ToUpperInvariant()) }, Round, false));
        AcceptsArray("a light that is not face-hosted, alone in a radial array", () => CommandRulesArray.CheckTargets(new[] { Light(WallUid) with { FaceHosted = false } }, Round, false));
        // Review P9-23: a work-plane-based instance placed on a level or reference plane also reports a host face; its
        // host is a datum, not an element it goes with: accepted alone like any free instance.
        AcceptsArray("a work-plane instance on a level alone in a radial array", () => CommandRulesArray.CheckTargets(new[] { Light(Numbered(77)) with { HostIsDatum = true } }, Round, false));
        AcceptsArray("a work-plane instance on a reference plane alone in a grouped array", () => CommandRulesArray.CheckTargets(new[] { Light(Numbered(78)) with { HostIsDatum = true } }, Along, true));
        // The P1-09 refusals still come first.
        Refuses("a pinned face-hosted light is pinned first", () => CommandRulesArray.CheckTargets(new[] { Light(WallUid) with { Transform = Facts(LightUid, PointAt(500, 0, 0), pinned: true, host: WallUid) } }, Round, false), RevitTransformCodes.ElementPinned, "args.element_uids[0]", "pinned");
    }

    // P9-23: the active view must be able to hold the array (Revit's ViewType names), with a code of its own.
    static ArrayViewFacts ViewOf(string type, double[]? direction = null, bool perspective = false) => new(type, direction ?? new[] { 0.0, 0, -1 }, perspective);

    // P9-23: the active view must be able to hold the array (Revit's ViewType names, view direction and perspective),
    // with a code of its own.
    static void Views()
    {
        // A section or elevation looking north (its view direction (0, -1, 0) toward the viewer, either sign): a step
        // along x or z stays in its plane, one along y leaves it.
        var north = new[] { 0.0, -1, 0 };
        var east = new ArrayPattern(3, new[] { 3000.0, 0, 0 }, null);
        var up = new ArrayPattern(3, new[] { 0.0, 0, 3000 }, null);
        foreach (var type in new[] { "FloorPlan", "CeilingPlan", "EngineeringPlan", "AreaPlan", "ThreeD" })
            foreach (var pattern in new[] { Along, Round })
                AcceptsArray("a " + (pattern.Turn is null ? "linear" : "radial") + " array in a " + type + " view", () => CommandRulesArray.CheckView(ViewOf(type), pattern));
        foreach (var type in new[] { "Section", "Elevation", "Detail" })
        {
            AcceptsArray("a linear array along x in a " + type + " view looking north", () => CommandRulesArray.CheckView(ViewOf(type, north), east));
            AcceptsArray("a linear array up in a " + type + " view looking north", () => CommandRulesArray.CheckView(ViewOf(type, new[] { 0.0, 1, 0 }), up));
            Refuses("a linear array along the view direction of a " + type + " view", () => CommandRulesArray.CheckView(ViewOf(type, north), Along), RevitArrayCodes.ViewCannotHoldArray, "args.element_uids", "the step leaves the plane of the " + type + " view");
            Refuses("a radial array in a " + type + " view", () => CommandRulesArray.CheckView(ViewOf(type, north), Round), RevitArrayCodes.ViewCannotHoldArray, "args.element_uids", "the active view is a " + type + " view, which cannot hold a radial array");
        }
        // Looking north 0.001 rad off: a 3000 mm step along x has 3 mm along the view direction per step, so the last of
        // 3 members is 6 mm out of the plane, more than the 0.5 mm absolute bound.
        var slanted = new[] { 0.001, -1, 0 }.Select(value => value / Math.Sqrt(1 + 1e-6)).ToArray();
        Refuses("a step 0.001 rad out of the plane of a section", () => CommandRulesArray.CheckView(ViewOf("Section", slanted), east), RevitArrayCodes.ViewCannotHoldArray, "args.element_uids", "the last member would be 6 mm out of its plane");
        // 1e-9 rad off (noise in Revit's direction): 0.000003 mm along it per step, 0.000006 mm for the last member, well
        // within the 0.5 mm bound, accepted.
        AcceptsArray("a step 1e-9 rad off the plane of a section", () => CommandRulesArray.CheckView(ViewOf("Section", new[] { 1e-9, -1, 0 }), east));
        // P9-26: an offset just past the bound is printed past it, never rounded to the bound itself: 0.2502 mm per step,
        // 3 members, the last member 0.5004 mm out (not "0.5 mm ... at most 0.5 mm").
        Refuses("a last member 0.5004 mm out of the plane is reported above the 0.5 mm limit", () => CommandRulesArray.CheckView(ViewOf("Section", north), new ArrayPattern(3, new[] { 3000.0, 0.2502, 0 }, null)), RevitArrayCodes.ViewCannotHoldArray, "args.element_uids", "the last member would be 0.5004 mm out of its plane");
        // P9-29: the per-step figure is printed precisely enough that steps x figure exceeds the limit: 0.2502 mm, never
        // 0.25 mm (2 x 0.25 is the 0.5 mm limit itself).
        Refuses("the 0.5004 mm refusal prints 0.2502 mm per step", () => CommandRulesArray.CheckView(ViewOf("Section", north), new ArrayPattern(3, new[] { 3000.0, 0.2502, 0 }, null)), RevitArrayCodes.ViewCannotHoldArray, "args.element_uids", "(0.2502 mm along its view direction per step, at most 0.5 mm in all)");
        // P9-26: the view direction need not be a unit vector. (0, -2, 0) is north: 0.2 mm along it per step, 3 members,
        // the last 0.4 mm out of the plane, accepted (not 0.8 mm from the unnormalised dot product).
        AcceptsArray("a view direction (0, -2, 0) with 3 members and step [3000, 0.2, 0] (0.4 mm off the plane)", () => CommandRulesArray.CheckView(ViewOf("Section", new[] { 0.0, -2, 0 }), new ArrayPattern(3, new[] { 3000.0, 0.2, 0 }, null)));
        Refuses("a view direction (0, -2, 0) with 4 members and step [3000, 0.2, 0] (0.6 mm off the plane)", () => CommandRulesArray.CheckView(ViewOf("Section", new[] { 0.0, -2, 0 }), new ArrayPattern(4, new[] { 3000.0, 0.2, 0 }, null)), RevitArrayCodes.ViewCannotHoldArray, "args.element_uids", "0.6 mm out of its plane");
        // Huge or tiny but readable directions are scaled before their length is taken, so they neither overflow nor
        // underflow into an unreadable direction.
        foreach (var scale in new[] { 1e200, 1e-200 })
        {
            AcceptsArray("a view direction north scaled by " + scale + " holds a step along x", () => CommandRulesArray.CheckView(ViewOf("Section", new[] { 0.0, -scale, 0 }), east));
            Refuses("a view direction north scaled by " + scale + " refuses a step along it", () => CommandRulesArray.CheckView(ViewOf("Section", new[] { 0.0, -scale, 0 }), Along), RevitArrayCodes.ViewCannotHoldArray, "args.element_uids", "the step leaves the plane of the Section view");
        }
        AcceptsArray("a radial array in a detail view looking down, direction scaled by 1e200", () => CommandRulesArray.CheckView(ViewOf("Detail", new[] { 0.0, 0, 1e200 }), Round));
        // Review P9-23: an absolute bound, not a ratio. A section on the line (0,0)-(3000,1000) looks along
        // (-0.316228, 0.948683, 0); a 1 m step rounded to 0.1 mm, [948.7, 316.2, 0], has
        // -0.316228 x 948.7 + 0.948683 x 316.2 = -300.004 + 299.974 = -0.0316 mm along it per step: 2 steps 0.063 mm, accepted.
        var skew = new[] { -0.316228, 0.948683, 0 };
        AcceptsArray("a rounded 1 m step along a skewed section (0.032 mm off its plane per step)", () => CommandRulesArray.CheckView(ViewOf("Section", skew), new ArrayPattern(3, new[] { 948.7, 316.2, 0 }, null)));
        // 1 mm along the view direction per step, 3 members: the last member 2 mm out of the plane (at most 0.5 mm).
        Refuses("a step 1 mm off the plane of a section, 3 members", () => CommandRulesArray.CheckView(ViewOf("Section", north), new ArrayPattern(3, new[] { 3000.0, 1, 0 }, null)), RevitArrayCodes.ViewCannotHoldArray, "args.element_uids", "the last member would be 2 mm out of its plane");
        // 0.2 mm per step: 2 members 0.2 mm out, accepted; 4 members 0.6 mm out, refused.
        AcceptsArray("0.2 mm off the plane per step, 2 members", () => CommandRulesArray.CheckView(ViewOf("Elevation", north), new ArrayPattern(2, new[] { 3000.0, 0.2, 0 }, null)));
        Refuses("0.2 mm off the plane per step, 4 members", () => CommandRulesArray.CheckView(ViewOf("Elevation", north), new ArrayPattern(4, new[] { 3000.0, 0.2, 0 }, null)), RevitArrayCodes.ViewCannotHoldArray, "args.element_uids", "0.6 mm out of its plane");
        // A view direction that could not be read (zero or not a number) says so.
        // P9-26: an infinite component is unreadable too (pinned).
        foreach (var unreadable in new[] { new[] { 0.0, 0, 0 }, new[] { double.NaN, 0, 0 }, new[] { double.PositiveInfinity, 0, 0 }, new[] { 0.0, double.NegativeInfinity, 0 } })
            Refuses("a section whose view direction could not be read (" + string.Join(", ", unreadable) + ")", () => CommandRulesArray.CheckView(ViewOf("Section", unreadable), east), RevitArrayCodes.ViewCannotHoldArray, "args.element_uids", "the view direction of the Section view could not be read");
        // P9-29: a direction made only of subnormal components (largest under 2.2250738585072014E-308, double's smallest
        // normal) is unreadable: it carries a few bits at most, so its direction is rounding noise, not Revit's view
        // (4.9e-324 and 1e-323 are 1 and 2 units of the last place). Refused, while the smallest normal scale is read.
        foreach (var subnormal in new[] { new[] { 0.0, -double.Epsilon, 0 }, new[] { double.Epsilon, -2 * double.Epsilon, 0 }, new[] { 0.0, -1e-310, 1e-315 } })
            Refuses("a section whose view direction is only subnormal components (" + string.Join(", ", subnormal) + ")", () => CommandRulesArray.CheckView(ViewOf("Section", subnormal), east), RevitArrayCodes.ViewCannotHoldArray, "args.element_uids", "the view direction of the Section view could not be read");
        Refuses("a detail view whose direction is a subnormal straight down is not held like a plan", () => CommandRulesArray.CheckView(ViewOf("Detail", new[] { 0.0, 0, -double.Epsilon }), Round), RevitArrayCodes.ViewCannotHoldArray, "args.element_uids", "could not be read");
        AcceptsArray("a view direction north scaled to double's smallest normal holds a step along x", () => CommandRulesArray.CheckView(ViewOf("Section", new[] { 0.0, -2.2250738585072014E-308, 0 }), east));
        // A detail view looking straight down or up (a plan detail callout) is a plan: radial and any step accepted.
        AcceptsArray("a radial array in a detail view looking down", () => CommandRulesArray.CheckView(ViewOf("Detail", new[] { 0.0, 0, 1 }), Round));
        AcceptsArray("a linear array across levels in a detail view looking down", () => CommandRulesArray.CheckView(ViewOf("Detail", new[] { 0.0, 0, -1 }), new ArrayPattern(3, new[] { 1000.0, 0, 3000 }, null)));
        Refuses("a radial array in a section looking down is still refused", () => CommandRulesArray.CheckView(ViewOf("Section", new[] { 0.0, 0, 1 }), Round), RevitArrayCodes.ViewCannotHoldArray, "args.element_uids", "cannot hold a radial array");
        foreach (var pattern in new[] { Along, Round })
            Refuses("a " + (pattern.Turn is null ? "linear" : "radial") + " array in a perspective 3D view", () => CommandRulesArray.CheckView(ViewOf("ThreeD", new[] { 0.5, 0.5, -0.7071 }, perspective: true), pattern), RevitArrayCodes.ViewCannotHoldArray, "args.element_uids", "perspective");
        foreach (var type in new[] { "DrawingSheet", "Schedule", "PanelSchedule", "ColumnSchedule", "Legend", "DraftingView", "Walkthrough", "Rendering", "Report", "CostReport", "LoadsReport", "ProjectBrowser", "SystemBrowser", "Internal", "Undefined" })
            foreach (var pattern in new[] { Along, Round })
                Refuses("a " + (pattern.Turn is null ? "linear" : "radial") + " array in a " + type + " view", () => CommandRulesArray.CheckView(ViewOf(type), pattern), RevitArrayCodes.ViewCannotHoldArray, "args.element_uids", "the active view is a " + type + " view, which cannot hold " + (pattern.Turn is null ? "a linear" : "a radial") + " array");
        Refuses("no active view", () => CommandRulesArray.CheckView(null, Along), RevitArrayCodes.ViewCannotHoldArray, "args.element_uids", "no active view");
        Refuses("a sheet names the views that can hold the array", () => CommandRulesArray.CheckView(ViewOf("DrawingSheet"), Along), RevitArrayCodes.ViewCannotHoldArray, "args.element_uids", "open a plan, 3D, section or elevation view");
        Refuses("a section names the views that can hold a radial array", () => CommandRulesArray.CheckView(ViewOf("Section", north), Round), RevitArrayCodes.ViewCannotHoldArray, "args.element_uids", "open a plan or 3D view");
        // Review P9-23: the view is checked first, before the targets' facts are read: a sheet and a pinned target is
        // view_cannot_hold_array, and the facts (FindInserts and the rest) are never read.
        var read = false;
        IReadOnlyList<ArrayTargetFacts> Read() { read = true; return new[] { Plain(Facts(ChairUid, PointAt(0, 0), pinned: true)) }; }
        Refuses("a sheet with a pinned target is refused for the view first", () => CommandRulesArray.CheckPlan(ViewOf("DrawingSheet"), Read, Along, false), RevitArrayCodes.ViewCannotHoldArray, "args.element_uids", "DrawingSheet");
        Check(!read, "the targets' facts are not read when the view cannot hold the array");
        Refuses("in a plan the pinned target is refused", () => CommandRulesArray.CheckPlan(ViewOf("FloorPlan"), Read, Along, false), RevitTransformCodes.ElementPinned, "args.element_uids[0]", "pinned");
        // Then the targets, then the planned bound: a wall holding 15 windows in 100 members.
        IReadOnlyList<ArrayTargetFacts> Windows() => new[] { Plain(Wall, Enumerable.Range(1, 15).Select(Numbered).ToArray()) };
        Refuses("in a plan a wall holding 15 windows in 100 members is array_too_large", () => CommandRulesArray.CheckPlan(ViewOf("FloorPlan"), Windows, new ArrayPattern(100, new[] { 10.0, 0, 0 }, null), false), RevitArrayCodes.ArrayTooLarge, "args.count", "1584");
        Check(Safe("a plan with targets that pass", () => CommandRulesArray.CheckPlan(ViewOf("FloorPlan"), () => new[] { Plain(Wall) }, Along, false)) is { Count: 1 }, "CheckPlan returns the targets' facts it checked");
    }

    static ArrayGroupFacts GoodGroups() => new(ArrayUid, 3,
        new[] { new ArrayMemberFacts(Group0, new[] { WallUid, ChairUid }) },
        new[] { new ArrayMemberFacts(Group1, new[] { Copy1, Copy3 }), new ArrayMemberFacts(Group2, new[] { Copy2, Copy4 }) });
    static readonly ArrayMapping Mapped = new(new[] { new ArrayCopy(WallUid, 1, Copy1), new ArrayCopy(ChairUid, 1, Copy3), new ArrayCopy(WallUid, 2, Copy2), new ArrayCopy(ChairUid, 2, Copy4) }, Array.Empty<string>(), null);

    // P9-32: Below, Above and PerStep print a figure past its limit; each states its precondition (a finite value past a
    // finite limit; PerStep a whole number of steps from 1 whose total is above the limit) and refuses a call that breaks
    // it with ArgumentOutOfRangeException instead of silently returning the round-trip text.
    static bool OutOfRange(Func<string> print)
    {
        try { print(); return false; }
        catch (ArgumentOutOfRangeException) { return true; }
        catch (Exception) { return false; }
    }
    static string Printed(Func<string> print)
    {
        try { return print(); }
        catch (Exception error) { return error.GetType().Name + ": " + error.Message; }
    }
    static void Printing()
    {
        const System.Globalization.NumberStyles Float = System.Globalization.NumberStyles.Float;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        Check(Printed(() => RevitArrayRules.Below(1.19996, 1.2)) == "1.19996", "Below prints 1.19996 under 1.2 as 1.19996 (never 1.2)", Printed(() => RevitArrayRules.Below(1.19996, 1.2)));
        Check(Printed(() => RevitArrayRules.Below(1.1, 1.2)) == "1.1", "Below prints 1.1 under 1.2 as 1.1", Printed(() => RevitArrayRules.Below(1.1, 1.2)));
        Check(Printed(() => RevitArrayRules.Below(0.5, 1.2)) == "0.5", "Below prints 0.5 under 1.2 as 0.5", Printed(() => RevitArrayRules.Below(0.5, 1.2)));
        // P9-35: a value that is not zero is never printed as zero; zero is.
        foreach (var (value, text) in new[] { (0.0004, "0.0004"), (-0.0004, "-0.0004"), (1e-150, "1E-150"), (0.0, "0") })
            Check(Printed(() => RevitArrayRules.Below(value, 1.2)) == text, "Below prints " + text + " under 1.2 as itself", Printed(() => RevitArrayRules.Below(value, 1.2)));
        // The double right under 1.2 needs more than 15 places: its round-trip text, which is still under 1.2.
        var under = Printed(() => RevitArrayRules.Below(Math.BitDecrement(1.2), 1.2));
        Check(under != "1.2" && double.TryParse(under, Float, inv, out var underValue) && underValue < 1.2, "Below prints the double right under 1.2 under it", under);
        Check(Printed(() => RevitArrayRules.Above(0.5004, 0.5)) == "0.5004" && Printed(() => RevitArrayRules.PerStep(0.2502, 2, 0.5)) == "0.2502"
            && Printed(() => RevitArrayRules.Above(1_000_000.0004, 1_000_000)) == "1000000.0004", "Above and PerStep still print 0.5004, 0.2502 and 1000000.0004");
        var above = Printed(() => RevitArrayRules.Above(Math.BitIncrement(0.5), 0.5));
        Check(above != "0.5" && double.TryParse(above, Float, inv, out var aboveValue) && aboveValue > 0.5, "Above prints the double right over 0.5 over it", above);
        foreach (var (name, print) in new (string, Func<string>)[]
        {
            ("Below of the limit itself (1.2, 1.2)", () => RevitArrayRules.Below(1.2, 1.2)),
            ("Below of a value over the limit (1.3, 1.2)", () => RevitArrayRules.Below(1.3, 1.2)),
            ("Below of NaN", () => RevitArrayRules.Below(double.NaN, 1.2)),
            ("Below of negative infinity", () => RevitArrayRules.Below(double.NegativeInfinity, 1.2)),
            ("Below under a NaN limit", () => RevitArrayRules.Below(1.1, double.NaN)),
            ("Below under an infinite limit", () => RevitArrayRules.Below(1.1, double.PositiveInfinity)),
            ("Above of the limit itself (0.5, 0.5)", () => RevitArrayRules.Above(0.5, 0.5)),
            ("Above of a value under the limit (0.4, 0.5)", () => RevitArrayRules.Above(0.4, 0.5)),
            ("Above of NaN", () => RevitArrayRules.Above(double.NaN, 0.5)),
            ("Above of positive infinity", () => RevitArrayRules.Above(double.PositiveInfinity, 0.5)),
            ("Above over a NaN limit", () => RevitArrayRules.Above(0.6, double.NaN)),
            ("Above over an infinite limit", () => RevitArrayRules.Above(0.6, double.NegativeInfinity)),
            ("PerStep whose total is the limit itself (0.25 x 2, 0.5)", () => RevitArrayRules.PerStep(0.25, 2, 0.5)),
            ("PerStep whose total is under the limit (0.2 x 2, 0.5)", () => RevitArrayRules.PerStep(0.2, 2, 0.5)),
            ("PerStep of NaN", () => RevitArrayRules.PerStep(double.NaN, 2, 0.5)),
            ("PerStep of positive infinity", () => RevitArrayRules.PerStep(double.PositiveInfinity, 2, 0.5)),
            ("PerStep over zero steps", () => RevitArrayRules.PerStep(0.6, 0, 0.5)),
            ("PerStep over a NaN limit", () => RevitArrayRules.PerStep(0.6, 2, double.NaN)),
            ("PerStep whose total overflows (1e308 x 10, 0.5)", () => RevitArrayRules.PerStep(1e308, 10, 0.5)),
        })
            Check(OutOfRange(print), name + " breaks the precondition: ArgumentOutOfRangeException", Printed(print));
    }

    static void Groups()
    {
        var sources = new[] { WallUid, ChairUid };
        string? Of(ArrayGroupFacts groups) => CommandRulesArray.CheckGroups(Mapped, sources, groups, 3);
        Check(Of(GoodGroups()) is null, "a grouped array with its members as expected matches", Of(GoodGroups()) ?? "");
        Check(Of(GoodGroups() with { Originals = new[] { new ArrayMemberFacts(Group0, new[] { WallUid.ToUpperInvariant(), ChairUid }) } }) is null, "member UniqueIds compare ignoring case");
        Check(Of(GoodGroups() with { ArrayUid = null }) is { } none && none.Contains("no array element", StringComparison.Ordinal), "no array element is a mismatch");
        Check(Of(GoodGroups() with { NumMembers = 2 }) is { } members && members.Contains("2 members, expected 3", StringComparison.Ordinal), "another member count is a mismatch");
        Check(Of(GoodGroups() with { NumMembers = null }) is { } unread && unread.Contains("unreadable number of members", StringComparison.Ordinal), "an unreadable member count is a mismatch");
        Check(Of(GoodGroups() with { Copied = GoodGroups().Copied.Take(1).ToArray() }) is { } copied && copied.Contains("1 copied members, expected 2", StringComparison.Ordinal), "a missing copied member is a mismatch");
        Check(Of(GoodGroups() with { Originals = new[] { new ArrayMemberFacts(Group0, new[] { WallUid }) } }) is { } source && source.Contains("source " + ChairUid + " is not in the array's first member", StringComparison.Ordinal), "a source outside the originals' member is a mismatch");
        Check(Of(GoodGroups() with { Copied = new[] { new ArrayMemberFacts(Group1, new[] { Copy1, Copy4 }), new ArrayMemberFacts(Group2, new[] { Copy2, Copy3 }) } }) is { } split && split.Contains("copies of member 2 are not together", StringComparison.Ordinal), "the copies of one member split over two groups is a mismatch");
        Check(Of(GoodGroups() with { Copied = new[] { new ArrayMemberFacts(Group1, new[] { Copy1, Copy3, Copy2, Copy4 }), new ArrayMemberFacts(Group2, Array.Empty<string>()) } }) is { } merged && merged.Contains("same array member as those of another member", StringComparison.Ordinal), "the copies of two members in one group is a mismatch");
        Check(CommandRulesArray.Created(Mapped, GoodGroups()).SequenceEqual(new[] { Copy1, Copy3, Copy2, Copy4, Group1, Group2, Group0, ArrayUid }), "a grouped array also creates its member groups, the originals' group and the array element");
        // A member that is not a group holds itself: it is a copy, listed once.
        var plain = new ArrayGroupFacts(ArrayUid, 2, new[] { new ArrayMemberFacts(WallUid, new[] { WallUid }) }, new[] { new ArrayMemberFacts(Copy1, new[] { Copy1 }) });
        var single = new ArrayMapping(new[] { new ArrayCopy(WallUid, 1, Copy1) }, Array.Empty<string>(), null);
        Check(CommandRulesArray.CheckGroups(single, new[] { WallUid }, plain, 2) is null && CommandRulesArray.Created(single, plain).SequenceEqual(new[] { Copy1, ArrayUid }), "members that are the elements themselves are accepted and not listed twice");
    }

    static void Readback()
    {
        var sources = new[] { Candidate(WallUid, WallKey, Wall.Location) };
        var created = new[] { Candidate(Copy1, WallKey, Curve(0, 1500, 2000, 1500)), Candidate(Copy2, WallKey, Curve(0, 3000, 2000, 3000)) };
        Check(CommandReadbackArray.Arrayed(sources, new[] { Wall.Location }, created, Along, null) is null, "an ungrouped array read back as requested matches");
        Check(CommandReadbackArray.Arrayed(sources, new[] { (TransformLocation?)Curve(0, 0.6, 2000, 0.6) }, created, Along, null) is { } moved && moved.Contains("source " + WallUid, StringComparison.Ordinal), "a source that moved 0.6 mm is a mismatch");
        Check(CommandReadbackArray.Arrayed(sources, new TransformLocation?[] { null }, created, Along, null) is not null, "a source that is gone is a mismatch");
        Check(CommandReadbackArray.Arrayed(sources, new[] { Wall.Location }, created.Take(1).ToArray(), Along, null) is { } missing && missing.Contains("copy 2", StringComparison.Ordinal), "a missing copy is a mismatch");
        var groups = new ArrayGroupFacts(ArrayUid, 3, new[] { new ArrayMemberFacts(Group0, new[] { WallUid }) }, new[] { new ArrayMemberFacts(Group1, new[] { Copy1 }), new ArrayMemberFacts(Group2, new[] { Copy2 }) });
        Check(CommandReadbackArray.Arrayed(sources, new[] { Wall.Location }, created, Along, groups) is null, "a grouped array read back as requested matches");
        Check(CommandReadbackArray.Arrayed(sources, new[] { Wall.Location }, created, Along, groups with { ArrayUid = null }) is not null, "a grouped request without an array is a mismatch");
    }

    static void Json()
    {
        var created = new[] { Candidate(Copy1, WallKey, Curve(0, 1500, 2000, 1500)), Candidate(Copy3, ChairKey, PointAt(500, 1000, 0.25)) };
        var mapping = new ArrayMapping(new[] { new ArrayCopy(WallUid, 1, Copy1), new ArrayCopy(ChairUid, 1, Copy3) }, new[] { DoorCopy }, null);
        var json = JsonNode.Parse(CommandReadbackArray.ArrayJson(new ArrayPattern(2, new[] { 0.0, 1500, 0 }, null), false, mapping, created, null))!;
        var copies = json["copies"]!.AsArray();
        Check((string?)json["kind"] == "linear" && (int?)json["count"] == 2 && (bool?)json["grouped"] == false && json["vector_mm"]!.ToJsonString() == "[0,1500,0]" && json["array"] is null && json.AsObject().ContainsKey("array")
            && copies.Count == 2 && (string?)copies[0]!["source_unique_id"] == WallUid && (int?)copies[0]!["step"] == 1 && (string?)copies[0]!["copy_unique_id"] == Copy1
            && copies[0]!["location"]!.ToJsonString() == "{\"kind\":\"curve\",\"start\":[0,1500,0],\"end\":[2000,1500,0]}" && (string?)copies[1]!["location"]!["kind"] == "point"
            && Near((double)copies[1]!["location"]!["rotation_deg"]!, 0.25 * 180 / Math.PI) && json["also_created"]!.ToJsonString() == "[\"" + DoorCopy + "\"]",
            "linear readback JSON: kind, count, grouped, the step, each copy with its source, member and location, the extra copies", json.ToJsonString());
        var groups = new ArrayGroupFacts(ArrayUid, 3, new[] { new ArrayMemberFacts(Group0, new[] { WallUid }) }, new[] { new ArrayMemberFacts(Group1, new[] { Copy1 }), new ArrayMemberFacts(Group2, new[] { Copy2 }) });
        var radial = JsonNode.Parse(CommandReadbackArray.ArrayJson(new ArrayPattern(3, null, new PlanRotation(-1000, 0, Math.PI / 2, 90)), true, mapping, created, groups))!;
        var array = radial["array"]!;
        Check((string?)radial["kind"] == "radial" && radial["center_mm"]!.ToJsonString() == "[-1000,0]" && (double?)radial["angle_deg"] == 90 && !radial.AsObject().ContainsKey("vector_mm") && (bool?)radial["grouped"] == true
            && (string?)array["unique_id"] == ArrayUid && (int?)array["num_members"] == 3 && array["original_member_unique_ids"]!.ToJsonString() == "[\"" + Group0 + "\"]" && array["copied_member_unique_ids"]!.AsArray().Count == 2,
            "radial grouped readback JSON: the centre, the angle as sent and the array with its members", radial.ToJsonString());
        var gone = JsonNode.Parse(CommandReadbackArray.ArrayJson(new ArrayPattern(3, null, new PlanRotation(0, 0, 1, null)), true, new ArrayMapping(Array.Empty<ArrayCopy>(), Array.Empty<string>(), null), created, new ArrayGroupFacts(null, null, Array.Empty<ArrayMemberFacts>(), Array.Empty<ArrayMemberFacts>())))!;
        Check(gone["array"]!["unique_id"] is null && gone["array"]!.AsObject().ContainsKey("unique_id") && gone["array"]!["num_members"] is null && Near((double)gone["angle_deg"]!, 180 / Math.PI),
            "what cannot be read is written as null, never the request", gone.ToJsonString());
    }

    // No Revit runs here: the add-in source is checked for the calls and the anchor this contract describes.
    static void NativeSource()
    {
        var root = RevitCommandPolicy.RepositoryRoot(AppContext.BaseDirectory);
        var path = root is null ? null : Path.Combine(root, "runtimes", "revit-native", "CommandsExecutorArray.cs");
        var text = path is not null && File.Exists(path) ? File.ReadAllText(path) : "";
        Check(text.Contains("LinearArray.ArrayElementsWithoutAssociation(", StringComparison.Ordinal) && text.Contains("RadialArray.ArrayElementsWithoutAssociation(", StringComparison.Ordinal)
            && text.Contains("LinearArray.Create(", StringComparison.Ordinal) && text.Contains("RadialArray.Create(", StringComparison.Ordinal)
            && System.Text.RegularExpressions.Regex.Matches(text, @"ArrayAnchorMember\.Second\)").Count == 4 && !text.Contains("ArrayAnchorMember.Last", StringComparison.Ordinal)
            && text.Contains("CommandRulesArray.CheckPlan(", StringComparison.Ordinal) && text.Contains("CommandReadbackArray.Arrayed(", StringComparison.Ordinal)
            && System.Text.RegularExpressions.Regex.IsMatch(text, @"CommandRulesArray\.CheckTotal\(\s*Created\(\)\.Length\s*\)"),
            "the array executor arrays with and without association, the step reaching the second member, after the target checks, bounds the new elements it made and reads them back", path ?? "source not found");
        // P9-23: before the write the executor checks the active view, reads each target's inserts, arc or curve points and
        // face host, and bounds the planned new elements; no active view is no longer args_invalid.
        var plan = text.IndexOf("static WritePlan ArrayPlan(", StringComparison.Ordinal);
        var write = plan < 0 ? -1 : text.IndexOf("new WritePlan(", plan, StringComparison.Ordinal);
        int Before(string call) { var at = plan < 0 ? -1 : text.IndexOf(call, plan, StringComparison.Ordinal); return at >= 0 && at < write ? at : -1; }
        // Review P9-23: one CheckPlan call (view, then the targets' facts read lazily, then the targets, then the planned
        // bound) before the write and before the targets are resolved.
        var resolve = plan < 0 ? -1 : text.IndexOf("PlanTargets(", plan, StringComparison.Ordinal);
        Check(Before("CommandRulesArray.CheckPlan(") >= 0 && resolve > Before("CommandRulesArray.CheckPlan(") && resolve < write && !text.Contains("CommandRulesArray.CheckTargets(", StringComparison.Ordinal) && !text.Contains("CommandRulesArray.CheckPlanned(", StringComparison.Ordinal)
            && text.Contains("ViewType.ToString()", StringComparison.Ordinal) && text.Contains("ViewDirection", StringComparison.Ordinal) && text.Contains("IsPerspective", StringComparison.Ordinal)
            && text.Contains("FindInserts(", StringComparison.Ordinal) && text.Contains("HostFace", StringComparison.Ordinal) && text.Contains("Host: Level or ReferencePlane or Grid", StringComparison.Ordinal)
            && text.Contains("new ArrayArc(", StringComparison.Ordinal) && text.Contains("Tessellate()", StringComparison.Ordinal) && text.Contains("new ArrayTargetFacts(", StringComparison.Ordinal)
            && text.Contains("new ArrayViewFacts(", StringComparison.Ordinal) && !text.Contains("RevitCommandCodes.ArgsInvalid", StringComparison.Ordinal),
            "before the write the array executor checks the active view (type, direction, perspective), then reads each target's inserts, arc or curve points and face host, then bounds the planned new elements",
            "CheckPlan " + Before("CommandRulesArray.CheckPlan(") + ", PlanTargets " + resolve + ", WritePlan " + write);
    }
}
