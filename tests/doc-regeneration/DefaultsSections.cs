using Bim.Core;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

// P4-79 oracle: DocDefaults.From(project, new DocDefaultsOptions { Sections = true }) adds, per building (walls joined
// into components as P4-06 joins a level's walls, over every wall of the project; a component of two or more walls),
// one "section" DocView "section-<first wall id:N>" over the building's walls, named "Section i" in key order, placed on
// one A300 sheet "Sections" ("sheet-sections", "place-section-<id:N>"). Its full regeneration is one catalogue-valid
// view.create_section cut through the middle of the walls' plan bounding box (axes +- half thickness) along its longer
// side, deep enough to cover the box, from the lowest wall base to the highest wall top. From(project) and
// Sections = false stay byte-identical to a frozen copy of today's implementation.
static class DefaultsSectionsTests
{
    static readonly Provenance provenance = new("doc-defaults-sections-tests", "unit");
    static readonly RevitDocumentRef document = new(@"C:\Repo\.bim\native-runs\p4-79\copy.rvt", "60f91daf-3dd7-4283-a86d-24137b73f3da-0001fd4f");
    static Guid Id(string name) => new(SHA256.HashData(Encoding.UTF8.GetBytes("doc-defaults-sections:" + name)).Take(16).ToArray());
    static readonly Guid projectId = Id("project");
    static Guid RoomOf(int room) => Id("room" + room.ToString(CultureInfo.InvariantCulture));
    static Guid Role(int room, string role) => RoomCompiler.Id(RoomOf(room), role);
    static string K(Guid id) => id.ToString("N");
    static string D(Guid id) => id.ToString("D");
    static string Json(object? value) => JsonSerializer.Serialize(value);
    static readonly DocDefaultsOptions On = new() { Sections = true };

    static string Fake(string source)
    {
        var hex = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source))).ToLowerInvariant();
        return hex[..8] + "-" + hex[8..12] + "-" + hex[12..16] + "-" + hex[16..20] + "-" + hex[20..32] + "-" + hex[32..40];
    }

    static string? Code(Action action)
    {
        try { action(); return null; }
        catch (ArgumentNullException) { return "null"; }
        catch (ArgumentException error) { return "argument:" + error.Message; }
        catch (InvalidOperationException error) { return "state:" + error.Message; }
        catch (Exception error) { return "unexpected " + error.GetType().Name + ": " + error.Message; }
    }

    static RevitBindings Bindings(Project project) => new(document,
        project.Elements.Where(element => element.Kind == "level").ToDictionary(element => element.Id, element => "Level " + element.Id.ToString("N")[..8]),
        Array.Empty<RevitWallTypeBinding>(), null, null);
    static Element Level(Guid id, double elevation) => new(id, "level", new[] { elevation }, Array.Empty<Guid>(), provenance);
    static Element Wall(Guid id, Guid level, double ax, double ay, double bx, double by, double height = 3.0, double thickness = 0.2) =>
        new(id, "wall", new[] { ax, ay, bx, by, height, thickness }, new[] { level }, provenance);
    static Element[] Loop(Guid level, string prefix, double height, params (double X, double Y)[] points) => points.Select((point, index) =>
    {
        var next = points[(index + 1) % points.Length];
        return Wall(Id(prefix + index.ToString(CultureInfo.InvariantCulture)), level, point.X, point.Y, next.X, next.Y, height);
    }).ToArray();
    static Project Replace(Project project, Guid id, Func<Element, Element> change) => project with { Elements = project.Elements.Select(element => element.Id == id ? change(element) : element).ToArray() };
    static Project Add(Project project, params Element[] added) => project with { Elements = project.Elements.Concat(added).ToArray() };
    static Guid First(IEnumerable<Element> walls) => walls.Select(wall => wall.Id).OrderBy(D, StringComparer.Ordinal).First();
    static IEnumerable<string> Keys(DocumentationSet set) =>
        set.Views.Select(item => item.Key).Concat(set.Tags.Select(item => item.Key)).Concat(set.Dimensions.Select(item => item.Key))
            .Concat(set.Schedules.Select(item => item.Key)).Concat(set.Sheets.Select(item => item.Key)).Concat(set.Placements.Select(item => item.Key));
    // The set without its section items (views "section-", sheet "sheet-sections", placements "place-section-").
    static DocumentationSet WithoutSections(DocumentationSet set) => set with
    {
        Views = set.Views.Where(view => !view.Key.StartsWith("section-", StringComparison.Ordinal)).ToArray(),
        Sheets = set.Sheets.Where(sheet => sheet.Key != "sheet-sections").ToArray(),
        Placements = set.Placements.Where(placement => !placement.Key.StartsWith("place-section-", StringComparison.Ordinal)).ToArray(),
    };

    // RoomCompiler rooms (4 x 3 m clear, 0.2 m walls, 2.8 m high, room i at x = 10 i on its own level), each with an
    // absolute door; with a window: room 0 a hosted window in its east wall (so P4-06 dimensions are exercised).
    static Project Rooms(bool window, params double[] elevations)
    {
        var elements = new List<Element>();
        for (var room = 0; room < elevations.Length; room++)
        {
            foreach (var element in RoomCompiler.Compile(projectId, 0, new RoomIntent(RoomOf(room), 4, 3, 2.8, 0.2, room * 10, 0, "m", provenance)).Elements)
                elements.Add(element.Kind == "level" ? element with { GeometryMetres = new[] { elevations[room] } } : element);
            var x = room * 10 + 0.1;
            elements.Add(new(Id("door" + room.ToString(CultureInfo.InvariantCulture)), "door", new[] { x + 1, 0.1, x + 1.9, 0.1, 0, 2.1 }, new[] { Role(room, "south"), Role(room, "level") }, provenance));
        }
        if (window) elements.Add(new(Id("window"), "window", new[] { 1.0, 1.2 }, new[] { Role(0, "east"), Role(0, "level") }, provenance));
        return new(projectId, 0, elements.ToArray());
    }

    static readonly Guid ground = Id("level-ground");
    static readonly Guid upper = Id("level-upper");
    static readonly Guid partition = Id("partition");
    // Building A: two storeys (levels 0 and 3 m) of an 8 x 5 m rectangle of 3 m walls (axes), plus an interior partition
    // at x = 4 touching the south and north walls; its plan box is x -0.1..8.1, y -0.1..5.1 (longer along x).
    // Building B: one storey of a 4 x 10 m rectangle at x = 20 (longer along y), box x 19.9..24.1, y -0.1..10.1.
    // A lone free-standing wall at y = 30 is not a building.
    static readonly Element[] groundA = Loop(ground, "a-ground", 3.0, (0, 0), (8, 0), (8, 5), (0, 5));
    static readonly Element[] upperA = Loop(upper, "a-upper", 3.0, (0, 0), (8, 0), (8, 5), (0, 5));
    static readonly Element[] wallsB = Loop(ground, "b", 3.0, (20, 0), (24, 0), (24, 10), (20, 10));
    static readonly Element lone = Wall(Id("lone"), ground, 0, 30, 6, 30);
    static Project Campus() => new(projectId, 0, new[] { Level(ground, 0), Level(upper, 3) }
        .Concat(groundA).Concat(upperA).Append(Wall(partition, ground, 4, 0, 4, 5)).Concat(wallsB).Append(lone).ToArray());
    static Element[] BuildingA(Project project) => project.Elements.Where(element => groundA.Concat(upperA).Any(wall => wall.Id == element.Id) || element.Id == partition).ToArray();

    // Each step, its inputs filled, validated against its catalogue entry's args schema and re-parsed by the protocol.
    static string CatalogueProblem(DocRegenerationPlan plan)
    {
        foreach (var step in plan.Steps)
        {
            var spec = RevitCommandCatalogue.Find(step.Command);
            if (spec is null || !spec.Writes) return step.Key + ": " + step.Command + " is not a catalogue write";
            var ids = step.Inputs.ToDictionary(input => input.Source, input => Fake(input.Source), StringComparer.Ordinal);
            var args = (JsonObject)JsonNode.Parse(step.ArgsJson)!;
            foreach (var input in step.Inputs) args[input.Field["args.".Length..]] = ids[input.Source];
            using var value = JsonDocument.Parse(args.ToJsonString());
            using var schema = JsonDocument.Parse(spec.ArgsSchemaJson);
            if (RevitCommandSchema.Validate(value.RootElement, schema.RootElement, "args") is { } failure) return step.Key + ": schema " + failure.Field + " " + failure.Detail;
            var error = Code(() =>
            {
                var envelope = DocRegeneration.Envelope(plan, step, ids);
                if (envelope.Command != step.Command || envelope.OperationId != step.OperationId) throw new InvalidOperationException("envelope_mismatch");
            });
            if (error is not null) return step.Key + ": " + error;
        }
        return "";
    }

    // A view.create_section step as "x1,y1>x2,y2|depth|bottom|top" in mm (rounded to 1e-3), or its command if another.
    static string Section(DocCommandStep? step)
    {
        if (step is null) return "missing";
        if (step.Command != "view.create_section") return step.Command;
        var args = JsonNode.Parse(step.ArgsJson)!;
        string F(JsonNode? value) => value is null ? "null" : Math.Round(value.GetValue<double>(), 3).ToString("0.###", CultureInfo.InvariantCulture);
        string P(string name) => args["line"]?[name] is JsonArray point ? string.Join(",", point.Select(F)) : "null";
        return P("start") + ">" + P("end") + "|" + F(args["depth_mm"]) + "|" + F(args["bottom_elevation_mm"]) + "|" + F(args["top_elevation_mm"]);
    }

    public static void Run(Checker check)
    {
        // ---- Regression pin: From(project) and Sections = false are byte-identical to the frozen pre-P4-79 defaults ----
        var campus = Campus();
        var rooms = Rooms(true, 0, 3, 6);
        var pinned = new (string Name, Project Project)[]
        {
            ("rooms with doors", Rooms(false, 0, 3, 6)),
            ("rooms with a window", rooms),
            ("reversed element order", rooms with { Elements = Enumerable.Reverse(rooms.Elements).ToArray() }),
            ("two buildings and a lone wall", campus),
            ("a bare level", new Project(projectId, 0, new[] { Level(Id("level-bare"), 0) })),
        };
        foreach (var (name, project) in pinned)
        {
            var frozen = Json(DocDefaultsP479Reference.From(project));
            var current = Json(DocDefaults.From(project));
            var off = Json(DocDefaults.From(project, new DocDefaultsOptions { Sections = false }));
            var initial = Json(DocDefaults.From(project, new DocDefaultsOptions()));
            check(current == frozen && off == frozen && initial == frozen, "sections: From(project) and Sections = false are byte-identical to the frozen defaults (" + name + ")",
                "current=" + (current == frozen) + " off=" + (off == frozen) + " default-options=" + (initial == frozen));
        }
        check(Code(() => DocDefaults.From(campus, null!)) == "null", "sections: null options are refused with ArgumentNullException", Code(() => DocDefaults.From(campus, null!)) ?? "accepted");
        check(Code(() => DocDefaults.From(null!, On)) == "null", "sections: a null project is refused with ArgumentNullException");
        check(Code(() => DocDefaults.From(new Project(projectId, 0, Array.Empty<Element>()), On)) == "state:" + DocDefaultsCodes.NoLevel, "sections: refusals are unchanged with sections on");

        // ---- Shape: one section per building, on one A300 sheet ----
        var set = DocDefaults.From(campus, On);
        var keyA = First(BuildingA(campus));
        var keyB = First(wallsB);
        var ordered = new[] { keyA, keyB }.OrderBy(id => "section-" + K(id), StringComparer.Ordinal).ToArray();
        var sections = set.Views.Where(view => view.Kind == "section").ToArray();
        var expectedSections = ordered.Select((id, index) => Json(new DocView("section-" + K(id), "section",
            (id == keyA ? BuildingA(campus) : wallsB).Select(wall => wall.Id).OrderBy(D, StringComparer.Ordinal).ToArray(),
            "Section " + (index + 1).ToString(CultureInfo.InvariantCulture), 100, 0, null))).ToArray();
        check(sections.Select(view => Json(view)).SequenceEqual(expectedSections),
            "sections: one section view per building of two or more walls (none for the lone wall), key section-<first wall id:N>, its walls by id, named Section i in key order, scale 100",
            Json(sections));
        check(set.Sheets.Count(sheet => sheet.Key == "sheet-sections") == 1 && Json(set.Sheets.Single(sheet => sheet.Key == "sheet-sections")) == Json(new DocSheet("sheet-sections", "A300", "Sections")),
            "sections: one sheet-sections sheet, number A300, name Sections", Json(set.Sheets));
        var expectedPlacements = ordered.Select((id, index) => Json(new DocPlacement("place-section-" + K(id), "sheet-sections", "section-" + K(id), 150 + 250 * index, 300))).ToArray();
        check(set.Placements.Where(placement => placement.Key.StartsWith("place-section-", StringComparison.Ordinal)).Select(placement => Json(placement)).SequenceEqual(expectedPlacements),
            "sections: each section placed on sheet-sections as place-section-<id:N>, 250 mm apart from (150, 300) in key order", Json(set.Placements));
        check(Json(WithoutSections(set)) == Json(DocDefaults.From(campus)), "sections: every other item is the default set unchanged");
        check(set.Views.Select(item => item.Key).SequenceEqual(set.Views.Select(item => item.Key).OrderBy(key => key, StringComparer.Ordinal))
            && set.Sheets.Select(item => item.Key).SequenceEqual(set.Sheets.Select(item => item.Key).OrderBy(key => key, StringComparer.Ordinal))
            && set.Placements.Select(item => item.Key).SequenceEqual(set.Placements.Select(item => item.Key).OrderBy(key => key, StringComparer.Ordinal)),
            "sections: views, sheets and placements stay sorted by key");

        // ---- Full regeneration: catalogue-valid view.create_section through the middle of each box ----
        var full = DocRegeneration.Full(campus, set, Bindings(campus));
        var problem = CatalogueProblem(full);
        check(full.Unsupported.Count == 0 && full.Steps.Count == full.TotalItems && problem.Length == 0,
            "sections: full regeneration has no unsupported entry and every step validates against its catalogue args schema", Json(full.Unsupported) + " " + problem);
        var sectionA = Section(full.Steps.SingleOrDefault(step => step.Key == "section-" + K(keyA)));
        check(sectionA == "-100,2500>8100,2500|2600|0|6000",
            "sections: an x-long building is cut along x through the middle of its box, depth to the box edge, bottom at the lowest level, top at the highest wall top", sectionA);
        var sectionB = Section(full.Steps.SingleOrDefault(step => step.Key == "section-" + K(keyB)));
        check(sectionB == "22000,-100>22000,10100|2100|0|3000", "sections: a y-long building is cut along y through the middle of its box, depth to the box edge", sectionB);
        var roomSet = DocDefaults.From(rooms, On);
        var roomFull = DocRegeneration.Full(rooms, roomSet, Bindings(rooms));
        var roomSections = new[] { 0, 1, 2 }.Select(room => Section(roomFull.Steps.SingleOrDefault(step => step.Key == "section-" + K(First(rooms.Elements.Where(element => element.Kind == "wall" && element.Dependencies.Contains(Role(room, "level")))))))).ToArray();
        var expectedRooms = new[] { "0,1700>4400,1700|1700|0|2800", "10000,1700>14400,1700|1700|3000|5800", "20000,1700>24400,1700|1700|6000|8800" };
        check(roomSections.SequenceEqual(expectedRooms) && roomFull.Unsupported.Count == 0 && CatalogueProblem(roomFull).Length == 0,
            "sections: RoomCompiler rooms each get a catalogue-valid section on their own level", string.Join(" ", roomSections) + " " + Json(roomFull.Unsupported) + " " + CatalogueProblem(roomFull));
        var tie = new Project(projectId, 0, new[] { Level(ground, 0) }.Concat(Loop(ground, "square", 3.0, (0, 0), (4, 0), (4, 4), (0, 4))).ToArray());
        var tieSection = Section(DocRegeneration.Full(tie, DocDefaults.From(tie, On), Bindings(tie)).Steps.SingleOrDefault(step => step.Command == "view.create_section"));
        check(tieSection == "-100,2000>4100,2000|2100|0|3000", "sections: a square box is cut along x", tieSection);

        // ---- Stability ----
        check(Json(DocDefaults.From(Campus(), On)) == Json(set), "sections: same input twice gives byte-identical JSON");
        check(Json(DocRegeneration.Full(campus, DocDefaults.From(campus, On), Bindings(campus))) == Json(full), "sections: full regeneration is byte-identical for the same input");
        check(Json(DocDefaults.From(campus with { Elements = Enumerable.Reverse(campus.Elements).ToArray() }, On)) == Json(set), "sections: element order does not change the set");
        var slid = Replace(campus, partition, wall => wall with { GeometryMetres = new[] { 3.0, 0, 3.0, 5, 3.0, 0.2 } });
        var slidSet = DocDefaults.From(slid, On);
        var slidFull = DocRegeneration.Full(slid, slidSet, Bindings(slid));
        check(Json(slidSet) == Json(set) && Section(slidFull.Steps.SingleOrDefault(step => step.Key == "section-" + K(keyA))) == sectionA,
            "sections: moving a wall inside the box keeps the set byte-identical and the cut unchanged", Json(slidSet.Views.Where(view => view.Kind == "section")));
        var stretched = Replace(Replace(campus, Id("a-ground0"), wall => wall with { GeometryMetres = new[] { 0.0, 0, 10, 0, 3.0, 0.2 } }), Id("a-ground1"), wall => wall with { GeometryMetres = new[] { 10.0, 0, 10, 5, 3.0, 0.2 } });
        stretched = Replace(stretched, Id("a-ground2"), wall => wall with { GeometryMetres = new[] { 10.0, 5, 0, 5, 3.0, 0.2 } });
        var stretchedSet = DocDefaults.From(stretched, On);
        var stretchedSection = Section(DocRegeneration.Full(stretched, stretchedSet, Bindings(stretched)).Steps.SingleOrDefault(step => step.Key == "section-" + K(keyA)));
        check(Keys(stretchedSet).SequenceEqual(Keys(set)) && stretchedSection == "-100,2500>10100,2500|2600|0|6000",
            "sections: growing the building keeps every key and widens the cut", stretchedSection);
        check(DocRegeneration.Agrees(campus, stretched, Compiler.Diff(campus, stretched), set, Bindings(campus)),
            "sections: affected-only regeneration of a stretched building merges to full regeneration");
        var affected = DocRegeneration.Affected(campus, stretched, Compiler.Diff(campus, stretched), set, Bindings(campus));
        check(affected.Regenerated.Contains("section-" + K(keyA)) && !affected.Regenerated.Contains("section-" + K(keyB)),
            "sections: a wall edit regenerates its building's section only", string.Join(",", affected.Regenerated));

        // ---- No buildings ----
        var bare = new Project(projectId, 0, new[] { Level(ground, 0) });
        var bareSet = DocDefaults.From(bare, On);
        check(Json(bareSet) == Json(DocDefaults.From(bare)) && !Keys(bareSet).Any(key => key.Contains("section", StringComparison.Ordinal)),
            "sections: a project with no walls adds no section and no sheet", Json(bareSet.Sheets));
        var lonely = new Project(projectId, 0, new[] { Level(ground, 0), lone });
        check(Json(DocDefaults.From(lonely, On)) == Json(DocDefaults.From(lonely)), "sections: a lone free-standing wall is no building (no section, no sheet)");
        check(DocDefaults.From(Rooms(false, 0), On).Views.Count(view => view.Kind == "section") == 1,
            "sections: one room gives one section");
    }
}

// P4-79 regression pin: a frozen copy of DocDefaults.From and DocDefaultsDimensions (origin/main 2c6fc3c1, before
// sections). DocDefaults.From(project) and Sections = false must stay byte-identical to it. Never edit this copy to
// follow the implementation.
static class DocDefaultsP479Reference
{
    public const int PlanScale = 100;
    public const string DoorSchedule = "schedule-doors";
    public const string RoomSchedule = "schedule-rooms";
    public const string SchedulesSheet = "sheet-schedules";

    static string K(Guid id) => id.ToString("N");
    static string D(Guid id) => id.ToString("D");

    // Levels are numbered 1..n by (elevation, id): plan "Level i Plan", sheet "A1" + i (two digits at least) "Level i";
    // inserting or raising a level past another renumbers names and sheet numbers (keys stay).
    // A space or absolute door is tagged in the plan of the level it stands on: its first dependency that is a level,
    // else the level of its first wall dependency that has one. A hosted door [offset, width] is tagged only when it has
    // exactly one wall dependency (its host; DocRegeneration refuses none or several), in the plan of that wall's level,
    // else its own first level dependency. An element on no level, or a hosted door without one host, is not tagged (it
    // is still scheduled). Bound (when present, the first by id, ordinal over the "D" form): a plan view to a BIM-IR
    // "plan" element whose first level dependency is its level; a level sheet, levels taken by id, to a BIM-IR "sheet"
    // element depending on that plan element and not bound to an earlier level; the room (door) schedule to a BIM-IR
    // "schedule" element whose dependencies are all spaces (doors), at least one.
    public static DocumentationSet From(Project project)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (project.Elements is null || project.Elements.Any(element => element is null || element.GeometryMetres is null || element.Dependencies is null || element.Kind is null))
            throw new InvalidOperationException(DocDefaultsCodes.InvalidIr);
        if (Compiler.Validate(project).Length > 0) throw new InvalidOperationException(DocDefaultsCodes.InvalidIr);
        var elements = project.Elements.ToDictionary(element => element.Id);
        var byId = project.Elements.OrderBy(element => D(element.Id), StringComparer.Ordinal).ToArray();
        var levels = byId.Where(element => element.Kind == "level").ToArray();
        if (levels.Any(level => level.GeometryMetres.Length != 1)) throw new InvalidOperationException(DocDefaultsCodes.LevelInvalid);
        if (levels.Length == 0) throw new InvalidOperationException(DocDefaultsCodes.NoLevel);
        var ordered = levels.OrderBy(level => level.GeometryMetres[0]).ThenBy(level => D(level.Id), StringComparer.Ordinal).ToArray();

        Guid? DirectLevel(Element element)
        {
            foreach (var dependency in element.Dependencies)
                if (elements.TryGetValue(dependency, out var level) && level.Kind == "level") return level.Id;
            return null;
        }
        Guid? LevelOf(Element element)
        {
            if (element.Kind is "door" or "window" && element.GeometryMetres.Length == 2)
            {
                var hosts = element.Dependencies.Distinct().Where(dependency => elements.TryGetValue(dependency, out var wall) && wall.Kind == "wall").ToArray();
                if (hosts.Length != 1) return null;
                return DirectLevel(elements[hosts[0]]) ?? DirectLevel(element);
            }
            if (DirectLevel(element) is Guid direct) return direct;
            foreach (var dependency in element.Dependencies)
                if (elements.TryGetValue(dependency, out var wall) && wall.Kind == "wall" && DirectLevel(wall) is Guid level) return level;
            return null;
        }
        bool Schedules(Element schedule, string kind) => schedule.Dependencies.Length > 0
            && schedule.Dependencies.All(dependency => elements.TryGetValue(dependency, out var target) && target.Kind == kind);

        // Bindings by level id, so a BIM-IR sheet depending on several plans is bound once and elevation edits keep them.
        var planBound = new Dictionary<Guid, Guid?>();
        var sheetBound = new Dictionary<Guid, Guid?>();
        var usedSheets = new HashSet<Guid>();
        foreach (var level in levels)
        {
            var planElement = byId.FirstOrDefault(element => element.Kind == "plan" && DirectLevel(element) == level.Id);
            var sheetElement = planElement is null ? null : byId.FirstOrDefault(element => element.Kind == "sheet" && !usedSheets.Contains(element.Id) && element.Dependencies.Contains(planElement.Id));
            if (sheetElement is not null) usedSheets.Add(sheetElement.Id);
            planBound[level.Id] = planElement?.Id;
            sheetBound[level.Id] = sheetElement?.Id;
        }

        var views = new List<DocView>();
        var sheets = new List<DocSheet>();
        var placements = new List<DocPlacement>();
        for (var i = 0; i < ordered.Length; i++)
        {
            var level = ordered[i];
            var number = (i + 1).ToString("00", CultureInfo.InvariantCulture);
            var label = "Level " + (i + 1).ToString(CultureInfo.InvariantCulture);
            views.Add(new DocView("plan-" + K(level.Id), "floor_plan", new[] { level.Id }, label + " Plan", PlanScale, 0, planBound[level.Id]));
            sheets.Add(new DocSheet("sheet-" + K(level.Id), "A1" + number, label, null, sheetBound[level.Id]));
            placements.Add(new DocPlacement("place-plan-" + K(level.Id), "sheet-" + K(level.Id), "plan-" + K(level.Id), 400, 300));
        }

        var tags = new List<DocTag>();
        var windowLevels = new HashSet<Guid>();
        foreach (var element in byId)
        {
            var prefix = element.Kind switch { "space" => "tag-room-", "door" => "tag-door-", "window" => "tag-window-", _ => null };
            if (prefix is null || LevelOf(element) is not Guid level) continue;
            tags.Add(new DocTag(prefix + K(element.Id), "plan-" + K(level), element.Id));
            if (element.Kind == "window") windowLevels.Add(level);
        }

        var dimensions = new List<DocDimension>();
        foreach (var level in levels)
        {
            if (!windowLevels.Contains(level.Id)) continue;
            var walls = byId.Where(element => element.Kind == "wall" && DirectLevel(element) == level.Id).ToArray();
            dimensions.AddRange(DocDefaultsDimensionsP479Reference.Chains("plan-" + K(level.Id), walls));
        }

        var doorBound = byId.FirstOrDefault(element => element.Kind == "schedule" && Schedules(element, "door"))?.Id;
        var roomBound = byId.FirstOrDefault(element => element.Kind == "schedule" && Schedules(element, "space"))?.Id;
        var schedules = new List<DocSchedule>
        {
            new(DoorSchedule, "door", "door", new[] { "Mark", "Width" }, "Mark", "Door Schedule", doorBound),
            new(RoomSchedule, "space", "room", new[] { "Number", "Name", "Area" }, "Number", "Room Schedule", roomBound),
        };
        sheets.Add(new DocSheet(SchedulesSheet, "A900", "Schedules"));
        placements.Add(new DocPlacement("place-schedule-doors", SchedulesSheet, DoorSchedule, 200, 400));
        placements.Add(new DocPlacement("place-schedule-rooms", SchedulesSheet, RoomSchedule, 600, 400));

        return new DocumentationSet(
            views.OrderBy(item => item.Key, StringComparer.Ordinal).ToArray(),
            tags.OrderBy(item => item.Key, StringComparer.Ordinal).ToArray(),
            dimensions.OrderBy(item => item.Key, StringComparer.Ordinal).ToArray(),
            schedules.OrderBy(item => item.Key, StringComparer.Ordinal).ToArray(),
            sheets.OrderBy(item => item.Key, StringComparer.Ordinal).ToArray(),
            placements.OrderBy(item => item.Key, StringComparer.Ordinal).ToArray());
    }
}

static class DocDefaultsDimensionsP479Reference
{
    public const double ClearanceMetres = 1.0;
    const double Tolerance = 1e-6;
    const double ParallelTolerance = 1e-9;

    static string K(Guid id) => id.ToString("N");
    static double Length(double[] g) => Math.Sqrt((g[2] - g[0]) * (g[2] - g[0]) + (g[3] - g[1]) * (g[3] - g[1]));

    static bool OnSegment(double px, double py, double[] g)
    {
        double rx = g[2] - g[0], ry = g[3] - g[1];
        var t = Math.Clamp(((px - g[0]) * rx + (py - g[1]) * ry) / (rx * rx + ry * ry), 0, 1);
        double cx = g[0] + rx * t - px, cy = g[1] + ry * t - py;
        return Math.Sqrt(cx * cx + cy * cy) <= Tolerance;
    }

    static bool Touch(double[] a, double[] b) =>
        OnSegment(a[0], a[1], b) || OnSegment(a[2], a[3], b) || OnSegment(b[0], b[1], a) || OnSegment(b[2], b[3], a);

    // Whether the ray from (px, py) along the unit (mx, my), beyond Tolerance, meets the axis of the wall g.
    static bool Hits(double px, double py, double mx, double my, double[] g)
    {
        double rx = g[2] - g[0], ry = g[3] - g[1], wx = g[0] - px, wy = g[1] - py, r = Math.Sqrt(rx * rx + ry * ry);
        var denominator = mx * ry - my * rx;
        if (Math.Abs(denominator) <= 1e-12 * r)
        {
            if (Math.Abs(wx * my - wy * mx) > Tolerance) return false;
            return Math.Max(wx * mx + wy * my, (g[2] - px) * mx + (g[3] - py) * my) > Tolerance;
        }
        var s = (wx * ry - wy * rx) / denominator;
        var v = (wx * my - wy * mx) / denominator;
        return s > Tolerance && v >= -Tolerance / r && v <= 1 + Tolerance / r;
    }

    // walls: the walls standing on one level, ordered by id ("D", ordinal), each with valid wall geometry.
    public static IEnumerable<DocDimension> Chains(string view, IReadOnlyList<Element> walls)
    {
        var usable = walls.Where(wall => Length(wall.GeometryMetres) > Tolerance).ToArray();
        var parent = Enumerable.Range(0, usable.Length).ToArray();
        int Root(int index)
        {
            while (parent[index] != index) index = parent[index] = parent[parent[index]];
            return index;
        }
        for (var i = 0; i < usable.Length; i++)
            for (var j = i + 1; j < usable.Length; j++)
                if (Touch(usable[i].GeometryMetres, usable[j].GeometryMetres)) parent[Root(i)] = Root(j);
        var component = Enumerable.Range(0, usable.Length).Select(Root).ToArray();

        var assigned = new bool[usable.Length];
        var result = new List<DocDimension>();
        for (var i = 0; i < usable.Length; i++)
        {
            if (assigned[i]) continue;
            var g = usable[i].GeometryMetres;
            var length = Length(g);
            double lx = g[0], ly = g[1], ldx = (g[2] - g[0]) / length, ldy = (g[3] - g[1]) / length;
            double Across(double x, double y) => -(x - lx) * ldy + (y - ly) * ldx;
            double Along(double x, double y) => (x - lx) * ldx + (y - ly) * ldy;
            var collinear = Enumerable.Range(i, usable.Length - i).Where(candidate => !assigned[candidate]
                && Math.Abs(Across(usable[candidate].GeometryMetres[0], usable[candidate].GeometryMetres[1])) <= Tolerance
                && Math.Abs(Across(usable[candidate].GeometryMetres[2], usable[candidate].GeometryMetres[3])) <= Tolerance).ToArray();
            foreach (var member in collinear) assigned[member] = true;
            double Low(int index) => Math.Min(Along(usable[index].GeometryMetres[0], usable[index].GeometryMetres[1]), Along(usable[index].GeometryMetres[2], usable[index].GeometryMetres[3]));
            double High(int index) => Math.Max(Along(usable[index].GeometryMetres[0], usable[index].GeometryMetres[1]), Along(usable[index].GeometryMetres[2], usable[index].GeometryMetres[3]));
            var runs = new List<List<int>>();
            var reach = double.NegativeInfinity;
            foreach (var member in collinear.OrderBy(Low).ThenBy(index => index))
            {
                if (runs.Count == 0 || Low(member) > reach + Tolerance)
                {
                    runs.Add(new List<int>());
                    reach = High(member);
                }
                else reach = Math.Max(reach, High(member));
                runs[^1].Add(member);
            }
            foreach (var run in runs)
                if (Chain(view, usable, component, run.Order().ToArray()) is { } dimension) result.Add(dimension);
        }
        return result;
    }

    // run: indices into usable, ascending (so run[0] is the first wall by id).
    static DocDimension? Chain(string view, Element[] usable, int[] component, int[] run)
    {
        var key = usable[run[0]];
        var g = key.GeometryMetres;
        var length = Length(g);
        double ox = g[0], oy = g[1], dx = (g[2] - g[0]) / length, dy = (g[3] - g[1]) / length, nx = -dy, ny = dx;
        double Along(double x, double y) => (x - ox) * dx + (y - oy) * dy;
        var others = Enumerable.Range(0, usable.Length).Where(index => component[index] == component[run[0]] && !run.Contains(index)).ToArray();

        bool Free(double side) => run.All(member =>
        {
            var w = usable[member].GeometryMetres;
            double mx = (w[0] + w[2]) / 2, my = (w[1] + w[3]) / 2;
            return !others.Any(index => Hits(mx, my, nx * side, ny * side, usable[index].GeometryMetres));
        });
        bool plus = Free(1), minus = Free(-1);
        if (plus == minus) return null;
        double outX = plus ? nx : -nx, outY = plus ? ny : -ny;

        var along = run.SelectMany(member => new[] { Along(usable[member].GeometryMetres[0], usable[member].GeometryMetres[1]), Along(usable[member].GeometryMetres[2], usable[member].GeometryMetres[3]) }).ToArray();
        double t0 = along.Min(), t1 = along.Max();
        if (!(t1 - t0 > Tolerance)) return null;
        Element? EndWall(double x, double y) => others.Select(index => usable[index]).FirstOrDefault(other =>
        {
            var o = other.GeometryMetres;
            var l = Length(o);
            if (Math.Abs((o[2] - o[0]) / l * dx + (o[3] - o[1]) / l * dy) > Tolerance) return false;
            return (Math.Abs(o[0] - x) <= Tolerance && Math.Abs(o[1] - y) <= Tolerance) || (Math.Abs(o[2] - x) <= Tolerance && Math.Abs(o[3] - y) <= Tolerance);
        });
        double e0x = ox + dx * t0, e0y = oy + dy * t0, e1x = ox + dx * t1, e1y = oy + dy * t1;
        var first = EndWall(e0x, e0y);
        var second = EndWall(e1x, e1y);
        if (first is null || second is null || first.Id == second.Id) return null;
        var a = first.GeometryMetres;
        var b = second.GeometryMetres;
        double la = Length(a), lb = Length(b), ux = (a[2] - a[0]) / la, uy = (a[3] - a[1]) / la;
        if (Math.Abs(ux * ((b[3] - b[1]) / lb) - uy * ((b[2] - b[0]) / lb)) > ParallelTolerance) return null;

        // The face (true: Revit exterior, left of start -> end) bounding the line's outside at an end; away is the unit
        // pointing from the run past that end (-d at the first end, +d at the second).
        bool Exterior(double[] wall, double endX, double endY, double awayX, double awayY)
        {
            var l = Length(wall);
            double wx = (wall[2] - wall[0]) / l, wy = (wall[3] - wall[1]) / l;
            var far = Math.Abs(wall[0] - endX) <= Tolerance && Math.Abs(wall[1] - endY) <= Tolerance ? (X: wall[2], Y: wall[3]) : (X: wall[0], Y: wall[1]);
            var reentrant = (far.X - endX) * outX + (far.Y - endY) * outY > 0;
            double wantX = reentrant ? -awayX : awayX, wantY = reentrant ? -awayY : awayY;
            return -wy * wantX + wx * wantY > 0;
        }
        var firstExterior = Exterior(a, e0x, e0y, -dx, -dy);
        if (firstExterior != Exterior(b, e1x, e1y, dx, dy)) return null;

        double sx = e0x + outX * ClearanceMetres, sy = e0y + outY * ClearanceMetres;
        var offset = Math.Round((sx - (a[0] + a[2]) / 2) * ux + (sy - (a[1] + a[3]) / 2) * uy, 9, MidpointRounding.ToEven);
        if (offset == 0) offset = 0.0;
        return new DocDimension("dim-wall-" + K(key.Id), view, first.Id, second.Id, offset, firstExterior ? "exterior" : "interior");
    }
}
