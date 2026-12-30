using Bim.Core;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

// P4-80 oracle: DocUpdate.Plan(before, after, bindings, realized, dependents, options) derives both states' default
// documentation with DocDefaults.From(state, options). With Sections = true (P4-79) a wall edit that changes a
// building's plan box regenerates that building's section-<first wall id:N> view (and its placement), never another
// building's; an edit outside every building (a lone free-standing wall) or one that keeps the box regenerates no
// section. A realized map without the section items forces them (created). The existing overload, and the options
// overload with default or Sections = false options, stay byte-identical to a frozen copy of today's DocUpdate.Plan.
static class DocUpdateSectionsTests
{
    static readonly Provenance provenance = new("doc-update-sections-tests", "unit");
    static readonly RevitDocumentRef document = new(@"C:\Repo\.bim\native-runs\p4-80\copy.rvt", "60f91daf-3dd7-4283-a86d-24137b73f3da-0001fd50");
    static Guid Id(string name) => new(SHA256.HashData(Encoding.UTF8.GetBytes("doc-update-sections:" + name)).Take(16).ToArray());
    static readonly Guid projectId = Id("project");
    static string N(int value) => value.ToString(CultureInfo.InvariantCulture);
    static string K(Guid id) => id.ToString("N");
    static string D(Guid id) => id.ToString("D");
    static string Json(object? value) => JsonSerializer.Serialize(value);
    static readonly DocDefaultsOptions On = new() { Sections = true };

    static string Fake(string source)
    {
        var hex = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source))).ToLowerInvariant();
        return hex[..8] + "-" + hex[8..12] + "-" + hex[12..16] + "-" + hex[16..20] + "-" + hex[20..32] + "-" + hex[32..40];
    }

    // "ok:<plan json>" or the refusal (exception type and message), so a pinned refusal is compared too.
    static string Outcome(Func<DocUpdatePlan> plan)
    {
        try { return "ok:" + Json(plan()); }
        catch (Exception error) { return "error:" + error.GetType().Name + ":" + error.Message; }
    }

    static RevitBindings Bindings(Project project) => new(document,
        project.Elements.Where(element => element.Kind == "level").ToDictionary(element => element.Id, element => "Level " + element.Id.ToString("N")[..8]),
        Array.Empty<RevitWallTypeBinding>(), null, null);
    static Element Level(Guid id, double elevation) => new(id, "level", new[] { elevation }, Array.Empty<Guid>(), provenance);
    static Element Wall(Guid id, Guid level, double ax, double ay, double bx, double by, double height = 3.0, double thickness = 0.2) =>
        new(id, "wall", new[] { ax, ay, bx, by, height, thickness }, new[] { level }, provenance);
    static Element[] Loop(Guid level, string prefix, params (double X, double Y)[] points) => points.Select((point, index) =>
    {
        var next = points[(index + 1) % points.Length];
        return Wall(Id(prefix + N(index)), level, point.X, point.Y, next.X, next.Y);
    }).ToArray();
    static Project Replace(Project project, Guid id, Func<Element, Element> change) => project with { Elements = project.Elements.Select(element => element.Id == id ? change(element) : element).ToArray() };
    static Project Move(Project project, Guid id, params double[] geometry) => Replace(project, id, element => element with { GeometryMetres = geometry });
    static Project Remove(Project project, Guid id) => project with { Elements = project.Elements.Where(element => element.Id != id).ToArray() };
    static IEnumerable<string> Keys(DocumentationSet set) =>
        set.Views.Select(item => item.Key).Concat(set.Tags.Select(item => item.Key)).Concat(set.Dimensions.Select(item => item.Key))
            .Concat(set.Schedules.Select(item => item.Key)).Concat(set.Sheets.Select(item => item.Key)).Concat(set.Placements.Select(item => item.Key));
    static bool IsSection(string key) => key.StartsWith("section-", StringComparison.Ordinal) || key.StartsWith("place-section-", StringComparison.Ordinal) || key == "sheet-sections";

    // What is realized after a full documentation of project under options: every default item and every model element.
    static Dictionary<string, string> RealizedOf(Project project, DocDefaultsOptions options)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var key in Keys(DocDefaults.From(project, options))) map[DocRegeneration.ItemSource(key)] = Fake("stale:" + key);
        foreach (var element in project.Elements) map[DocRegeneration.ElementSource(element.Id)] = Fake("element:" + D(element.Id));
        return map;
    }

    // Building A: an 8 x 5 m rectangle of 3 m walls on the ground level plus a partition at x = 4 (box x -0.1..8.1,
    // y -0.1..5.1). Building B: a 4 x 10 m rectangle at x = 20. A lone free-standing wall at y = 30 is no building.
    // Rooms (RoomCompiler, own level each) give doors, tags, schedules and dimensions to the pinned scenarios.
    static readonly Guid ground = Id("level-ground");
    static readonly Guid partition = Id("partition");
    static readonly Guid lone = Id("lone");
    static readonly Element[] wallsA = Loop(ground, "a", (0, 0), (8, 0), (8, 5), (0, 5));
    static readonly Element[] wallsB = Loop(ground, "b", (20, 0), (24, 0), (24, 10), (20, 10));
    static Project Campus() => new(projectId, 0, new[] { Level(ground, 0) }.Concat(wallsA).Append(Wall(partition, ground, 4, 0, 4, 5)).Concat(wallsB)
        .Append(Wall(lone, ground, 0, 30, 6, 30)).ToArray());
    static Guid First(IEnumerable<Guid> ids) => ids.OrderBy(D, StringComparer.Ordinal).First();
    static readonly Guid keyA = First(wallsA.Select(wall => wall.Id).Append(partition));
    static readonly Guid keyB = First(wallsB.Select(wall => wall.Id));

    static Guid RoomOf(int room) => Id("room" + N(room));
    static Guid Role(int room, string role) => RoomCompiler.Id(RoomOf(room), role);
    static Guid Door(int room) => Id("door" + N(room));
    static Project Rooms(params double[] elevations)
    {
        var elements = new List<Element>();
        for (var room = 0; room < elevations.Length; room++)
        {
            foreach (var element in RoomCompiler.Compile(projectId, 0, new RoomIntent(RoomOf(room), 4, 3, 2.8, 0.2, room * 10, 0, "m", provenance)).Elements)
                elements.Add(element.Kind == "level" ? element with { GeometryMetres = new[] { elevations[room] } } : element);
            var x = room * 10 + 0.1;
            elements.Add(new(Door(room), "door", new[] { x + 1, 0.1, x + 1.9, 0.1, 0, 2.1 }, new[] { Role(room, "south"), Role(room, "level") }, provenance));
        }
        return new(projectId, 0, elements.ToArray());
    }

    public static void Run(Checker check)
    {
        void Check(bool condition, string name, string detail = "") => check(condition, "update-sections: " + name, detail);
        var campus = Campus();
        var rooms = Rooms(0, 3);
        var plainRealized = RealizedOf(campus, new DocDefaultsOptions());
        var sectionRealized = RealizedOf(campus, On);
        var roomsRealized = RealizedOf(rooms, new DocDefaultsOptions());
        var sectionA = "section-" + K(keyA);
        var sectionB = "section-" + K(keyB);

        // Building A grows to 10 m along x: its box changes, its walls and keys do not.
        var stretched = Move(Move(Move(campus, Id("a0"), 0, 0, 10, 0, 3, 0.2), Id("a1"), 10, 0, 10, 5, 3, 0.2), Id("a2"), 10, 5, 0, 5, 3, 0.2);
        // The lone wall moves 1 m north: outside every building.
        var loneMoved = Move(campus, lone, 0, 31, 6, 31, 3, 0.2);
        // The partition slides inside building A's box: the cut does not change.
        var slid = Move(campus, partition, 3, 0, 3, 5, 3, 0.2);
        var doorMoved = Replace(rooms, Door(1), door => door with { GeometryMetres = new[] { door.GeometryMetres[0] + 0.2, door.GeometryMetres[1], door.GeometryMetres[2] + 0.2, door.GeometryMetres[3], door.GeometryMetres[4], door.GeometryMetres[5] } });
        var inserted = Rooms(0, 3, 6);

        // ---- Regression pin: the existing overload and default / Sections = false options are today's DocUpdate.Plan ----
        var pinned = new (string Name, Project Before, Project After, IReadOnlyDictionary<string, string> Realized, IReadOnlyDictionary<string, IReadOnlyList<string>>? Dependents)[]
        {
            ("rooms door move", rooms, doorMoved, roomsRealized, null),
            ("rooms door move with dependents", rooms, doorMoved, roomsRealized, new Dictionary<string, IReadOnlyList<string>> { ["tag-door-" + K(Door(1))] = Array.Empty<string>() }),
            ("rooms no edit", rooms, rooms, roomsRealized, null),
            ("rooms level inserted", rooms, inserted, roomsRealized, null),
            ("rooms door removed", rooms, Remove(rooms, Door(1)), roomsRealized, null),
            ("rooms empty realized map", rooms, doorMoved, new Dictionary<string, string>(), null),
            ("campus stretched", campus, stretched, plainRealized, null),
            ("campus stretched with a section realized map", campus, stretched, sectionRealized, null),
            ("campus lone wall moved", campus, loneMoved, plainRealized, null),
            ("campus invalid realized UniqueId", campus, stretched, new Dictionary<string, string> { ["doc:" + "plan-" + K(ground)] = "not-a-uid" }, null),
        };
        foreach (var (name, before, after, realized, dependents) in pinned)
        {
            var frozen = Outcome(() => DocUpdateP480Reference.Plan(before, after, Bindings(after), realized, dependents));
            var current = Outcome(() => DocUpdate.Plan(before, after, Bindings(after), realized, dependents));
            var initial = Outcome(() => DocUpdate.Plan(before, after, Bindings(after), realized, dependents, new DocDefaultsOptions()));
            var off = Outcome(() => DocUpdate.Plan(before, after, Bindings(after), realized, dependents, new DocDefaultsOptions { Sections = false }));
            Check(current == frozen && initial == frozen && off == frozen, "the existing overload, default options and Sections = false are byte-identical to the frozen DocUpdate.Plan (" + name + ")",
                "current=" + (current == frozen) + " default-options=" + (initial == frozen) + " off=" + (off == frozen) + " frozen=" + frozen[..Math.Min(frozen.Length, 160)]);
        }
        var nullOptions = Outcome(() => DocUpdate.Plan(campus, stretched, Bindings(stretched), sectionRealized, null, null!));
        Check(nullOptions.StartsWith("error:ArgumentNullException:", StringComparison.Ordinal), "null options are refused with ArgumentNullException", nullOptions);
        var noLevel = new Project(projectId, 0, Array.Empty<Element>());
        var refusedOn = Outcome(() => DocUpdate.Plan(noLevel, noLevel, Bindings(noLevel), new Dictionary<string, string>(), null, On));
        var refusedOff = Outcome(() => DocUpdate.Plan(noLevel, noLevel, Bindings(noLevel), new Dictionary<string, string>(), null));
        Check(refusedOn == refusedOff && refusedOn == "error:InvalidOperationException:" + DocDefaultsCodes.NoLevel, "refusals are unchanged with sections on", refusedOn);

        // ---- Sections on: a wall edit that changes a building's box regenerates its section ----
        var grown = DocUpdate.Plan(campus, stretched, Bindings(stretched), sectionRealized, null, On);
        Check(Json(grown.Before) == Json(DocDefaults.From(campus, On)) && Json(grown.After) == Json(DocDefaults.From(stretched, On)),
            "both default sets are DocDefaults.From(state, options)", Json(grown.After.Views.Select(view => view.Key)));
        Check(grown.Regeneration.Regenerated.Contains(sectionA) && grown.Regeneration.Regenerated.Contains("place-section-" + K(keyA))
            && !grown.Regeneration.Regenerated.Contains(sectionB) && !grown.Regeneration.Regenerated.Contains("place-section-" + K(keyB)),
            "stretching building A regenerates section-<A> and its placement, never building B's", string.Join(",", grown.Regeneration.Regenerated));
        var fullStretched = DocRegeneration.Full(stretched, DocDefaults.From(stretched, On), Bindings(stretched));
        var grownStep = grown.Regeneration.Steps.SingleOrDefault(step => step.Key == sectionA);
        var fullStep = fullStretched.Steps.SingleOrDefault(step => step.Key == sectionA);
        Check(grownStep is not null && fullStep is not null && grownStep.Command == "view.create_section" && Json(grownStep) == Json(fullStep),
            "the regenerated section step is byte-identical to full regeneration of after", grownStep is null ? "missing" : grownStep.ArgsJson);
        var replacementA = grown.Replacement.Replacements.SingleOrDefault(item => item.Key == sectionA);
        Check(replacementA is not null && replacementA.StaleUniqueId == sectionRealized[DocRegeneration.ItemSource(sectionA)] && replacementA.DeleteOperation is not null
            && grown.Forced.Count == 0 && grown.Retired.Count == 0,
            "the stale section is deleted and re-created; nothing forced or retired", Json(grown.Forced) + " " + Json(grown.Retired));
        var plainGrown = DocUpdate.Plan(campus, stretched, Bindings(stretched), plainRealized);
        Check(!plainGrown.Regeneration.Regenerated.Any(IsSection) && !Keys(plainGrown.After).Any(IsSection), "without sections the same edit has no section item", string.Join(",", plainGrown.Regeneration.Regenerated));

        // ---- Sections on: an edit outside every building, or one that keeps the box, regenerates no section ----
        var outside = DocUpdate.Plan(campus, loneMoved, Bindings(loneMoved), sectionRealized, null, On);
        Check(!outside.Regeneration.Regenerated.Any(IsSection) && !outside.Replacement.Replacements.Any(item => IsSection(item.Key)) && outside.Forced.Count == 0,
            "moving the lone free-standing wall regenerates no section", string.Join(",", outside.Regeneration.Regenerated));
        var inside = DocUpdate.Plan(campus, slid, Bindings(slid), sectionRealized, null, On);
        Check(!inside.Regeneration.Regenerated.Any(IsSection) && inside.Forced.Count == 0, "sliding a partition inside the box regenerates no section", string.Join(",", inside.Regeneration.Regenerated));
        var quiet = DocUpdate.Plan(campus, campus, Bindings(campus), sectionRealized, null, On);
        Check(quiet.Replacement.Commands.Steps.Count == 0 && quiet.Regeneration.Regenerated.Count == 0, "no edit with every section realized plans nothing", string.Join(",", quiet.Regeneration.Regenerated));

        // ---- Sections on over a map without them: the section items are forced (created) ----
        var first = DocUpdate.Plan(campus, campus, Bindings(campus), plainRealized, null, On);
        var expectedForced = new[] { sectionA, sectionB, "place-section-" + K(keyA), "place-section-" + K(keyB), "sheet-sections" }.OrderBy(key => key, StringComparer.Ordinal).ToArray();
        Check(first.Forced.SequenceEqual(expectedForced, StringComparer.Ordinal) && first.Replacement.Replacements.All(item => IsSection(item.Key) && item.StaleUniqueId is null),
            "turning sections on over an unsectioned map creates exactly the sections, their sheet and placements", Json(first.Forced));
        var off2 = DocUpdate.Plan(campus, campus, Bindings(campus), sectionRealized, null, new DocDefaultsOptions());
        Check(off2.Forced.Count == 0 && off2.Retired.Count == 0 && off2.Replacement.Commands.Steps.Count == 0,
            "turning sections off never retires realized sections (they are not in before's default set)", Json(off2.Retired));

        // ---- Run through the fake transport ----
        var fake = new ReplaceFakeTransport(sectionRealized.Values);
        var run = DocUpdate.Run(grown, fake);
        var newSection = run.Realized?.GetValueOrDefault(DocRegeneration.ItemSource(sectionA));
        Check(run.Report.Status == RevitPlanRunStatus.Completed && run.Realized is not null && newSection is not null
            && newSection != sectionRealized[DocRegeneration.ItemSource(sectionA)] && fake.Existing.Contains(newSection)
            && run.Realized[DocRegeneration.ItemSource(sectionB)] == sectionRealized[DocRegeneration.ItemSource(sectionB)]
            && fake.Sent.Any(envelope => envelope.Command == "view.create_section"),
            "the sectioned plan runs: section A is re-created with a new UniqueId, section B keeps its own", run.Report.Status.ToString());

        // ---- Deterministic ----
        Check(Json(DocUpdate.Plan(Campus(), stretched, Bindings(stretched), RealizedOf(campus, On), null, new DocDefaultsOptions { Sections = true })) == Json(grown),
            "the same input twice gives byte-identical plans");
        var reversed = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in sectionRealized.Reverse()) reversed[pair.Key] = pair.Value;
        Check(Json(DocUpdate.Plan(campus, stretched, Bindings(stretched), reversed, null, On)) == Json(grown), "realized map order does not change a byte");
    }
}

// P4-80 regression pin: a frozen copy of DocUpdate.Plan (origin/main d8b18680, before P4-80), which derives both
// default sets with DocDefaults.From(state) (itself pinned by DocDefaultsP479Reference).
static class DocUpdateP480Reference
{
    public static DocUpdatePlan Plan(Project before, Project after, RevitBindings bindings, IReadOnlyDictionary<string, string> realized, IReadOnlyDictionary<string, IReadOnlyList<string>>? dependents = null)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        ArgumentNullException.ThrowIfNull(bindings);
        ArgumentNullException.ThrowIfNull(realized);
        var setBefore = DocDefaults.From(before);
        var setAfter = DocDefaults.From(after);

        var live = after.Elements.Select(element => DocRegeneration.ElementSource(element.Id)).ToHashSet(StringComparer.Ordinal);
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in realized.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            if (!pair.Key.StartsWith("element:", StringComparison.Ordinal) || live.Contains(pair.Key)) map[pair.Key] = pair.Value;

        var regeneration = DocRegeneration.Affected(before, after, Compiler.Diff(before, after), setAfter, bindings);
        var itemsBefore = Items(setBefore);
        var itemsAfter = Items(setAfter);
        var changed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (key, item) in itemsAfter)
            if (!itemsBefore.TryGetValue(key, out var prior) || prior.Kind != item.Kind || prior.Spec != item.Spec) changed.Add(key);
        var unrealized = itemsAfter.Keys.Where(key => !changed.Contains(key) && !map.ContainsKey(DocRegeneration.ItemSource(key))).ToArray();
        var forcedKeys = Array.Empty<string>();
        if (changed.Count > 0 || unrealized.Length > 0)
        {
            var full = DocRegeneration.Full(after, setAfter, bindings);
            var supported = full.Steps.Select(step => step.Key).ToHashSet(StringComparer.Ordinal);
            var forced = new HashSet<string>(changed.Concat(unrealized.Where(supported.Contains)), StringComparer.Ordinal);
            var parents = forced.ToArray();
            foreach (var (key, item) in itemsAfter)
                if (item.Parents.Any(parent => parents.Contains(parent, StringComparer.Ordinal))) forced.Add(key);
            forcedKeys = forced.OrderBy(key => key, StringComparer.Ordinal).ToArray();
            if (forcedKeys.Length > 0)
            {
                var supplement = full with
                {
                    Regenerated = forcedKeys,
                    Steps = full.Steps.Where(step => forced.Contains(step.Key)).ToArray(),
                    Unsupported = full.Unsupported.Where(entry => forced.Contains(entry.Key)).ToArray(),
                };
                regeneration = DocRegeneration.Merge(supplement, regeneration);
            }
        }

        var retired = itemsBefore.Where(pair => !itemsAfter.ContainsKey(pair.Key) && map.ContainsKey(DocRegeneration.ItemSource(pair.Key)))
            .Select(pair => pair.Key).OrderBy(key => key, StringComparer.Ordinal).ToArray();
        if (retired.Length > 0)
        {
            var entries = retired.Select(key => new DocUnsupported(key, itemsBefore[key].Kind, DocUpdateCodes.Retired, "item no longer in the default documentation set", Array.Empty<Guid>()));
            regeneration = regeneration with
            {
                Regenerated = regeneration.Regenerated.Concat(retired).OrderBy(key => key, StringComparer.Ordinal).ToArray(),
                Unsupported = regeneration.Unsupported.Concat(entries).OrderBy(entry => entry.Key, StringComparer.Ordinal).ToArray(),
            };
        }

        var copied = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        if (dependents is not null)
            foreach (var pair in dependents.OrderBy(pair => pair.Key, StringComparer.Ordinal)) copied[pair.Key] = pair.Value?.ToArray()!;
        var replacement = DocReplace.Plan(regeneration, map, copied);
        return new DocUpdatePlan(setBefore, setAfter, regeneration, replacement, forcedKeys, retired, new ReadOnlyDictionary<string, string>(map), Array.Empty<string>(),
            new ReadOnlyDictionary<string, IReadOnlyList<string>>(copied));
    }

    sealed record Item(string Kind, string Spec, string[] Parents);

    static Dictionary<string, Item> Items(DocumentationSet set)
    {
        var items = new Dictionary<string, Item>(StringComparer.Ordinal);
        void Add(string key, string kind, object spec, params string[] parents) => items[key] = new Item(kind, JsonSerializer.Serialize(spec, spec.GetType()), parents);
        foreach (var view in set.Views) Add(view.Key, DocRegeneration.View, view);
        foreach (var schedule in set.Schedules) Add(schedule.Key, DocRegeneration.Schedule, schedule);
        foreach (var sheet in set.Sheets) Add(sheet.Key, DocRegeneration.Sheet, sheet);
        foreach (var tag in set.Tags) Add(tag.Key, DocRegeneration.Tag, tag, tag.View);
        foreach (var dimension in set.Dimensions) Add(dimension.Key, DocRegeneration.Dimension, dimension, dimension.View);
        foreach (var placement in set.Placements) Add(placement.Key, DocRegeneration.Placement, placement, placement.Sheet, placement.View);
        return items;
    }
}
