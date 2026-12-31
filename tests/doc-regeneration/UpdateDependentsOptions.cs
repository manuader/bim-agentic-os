using Bim.Core;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

// P4-83 oracle: DocUpdateDependents.Plan(..., accepted, options) (P4-81) and Update(..., accepted, options) run the
// P4-09 two passes with both plans made by DocUpdate.Plan(..., options) (P4-80). Default options give exactly the
// 6-argument Plan / Update over the UpdateDependents.cs scenarios (every request sent, in order, and every result byte);
// Sections = true dry-runs exactly the element.delete steps of DocUpdate.Plan(..., null, options) (the stale section of a
// building whose box changed among them), replans with DocUpdate.Plan(..., collected dependents, options) and Update
// runs that plan only when both passes succeed; null options are ArgumentNullException with nothing sent.
static class UpdateDependentsOptionsTests
{
    static readonly Provenance provenance = new("doc-update-dependents-options-tests", "unit");
    static readonly RevitDocumentRef document = new(@"C:\Repo\.bim\native-runs\p4-83\copy.rvt", "60f91daf-3dd7-4283-a86d-24137b73f3da-0001fd53");
    static Guid Id(string name) => new(SHA256.HashData(Encoding.UTF8.GetBytes("doc-update-dependents-options:" + name)).Take(16).ToArray());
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

    static RevitBindings Bindings(Project project) => new(document,
        project.Elements.Where(element => element.Kind == "level").ToDictionary(element => element.Id, element => "Level " + element.Id.ToString("N")[..8]),
        Array.Empty<RevitWallTypeBinding>(), null, null);
    static IEnumerable<string> Keys(DocumentationSet set) =>
        set.Views.Select(item => item.Key).Concat(set.Tags.Select(item => item.Key)).Concat(set.Dimensions.Select(item => item.Key))
            .Concat(set.Schedules.Select(item => item.Key)).Concat(set.Sheets.Select(item => item.Key)).Concat(set.Placements.Select(item => item.Key));
    static Dictionary<string, string> RealizedOf(Project project, DocDefaultsOptions options)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var key in Keys(DocDefaults.From(project, options))) map[DocRegeneration.ItemSource(key)] = Fake("stale:" + key);
        foreach (var element in project.Elements) map[DocRegeneration.ElementSource(element.Id)] = Fake("element:" + D(element.Id));
        return map;
    }
    static Project Remove(Project project, Guid id) => project with { Elements = project.Elements.Where(element => element.Id != id).ToArray() };

    // The UpdateDependents.cs rooms: a RoomCompiler slice per room (own level at the given elevation) plus a door.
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

    // The DocUpdateSections.cs campus: building A (8 x 5 m plus a partition), building B (4 x 10 m), a lone wall.
    static readonly Guid ground = Id("level-ground");
    static Element Wall(Guid id, double ax, double ay, double bx, double by) => new(id, "wall", new[] { ax, ay, bx, by, 3.0, 0.2 }, new[] { ground }, provenance);
    static Element[] Loop(string prefix, params (double X, double Y)[] points) => points.Select((point, index) =>
    {
        var next = points[(index + 1) % points.Length];
        return Wall(Id(prefix + N(index)), point.X, point.Y, next.X, next.Y);
    }).ToArray();
    static Project Campus(double length) => new(projectId, 0, new[] { new Element(ground, "level", new[] { 0.0 }, Array.Empty<Guid>(), provenance) }
        .Concat(Loop("a", (0, 0), (length, 0), (length, 5), (0, 5))).Append(Wall(Id("partition"), 4, 0, 4, 5))
        .Concat(Loop("b", (20, 0), (24, 0), (24, 10), (20, 10))).Append(Wall(Id("lone"), 0, 30, 6, 30)).ToArray());

    // Every request a fake saw, in order (dry runs and writes, canonical bytes), then the inner log.
    static string Traffic(DependentsFakeTransport fake) => string.Join("\n", fake.Calls) + "\n--\n" + string.Join("\n", fake.DryRuns.Select(envelope => envelope.CanonicalJson))
        + "\n--\n" + string.Join("\n", fake.Inner.Sent.Select(envelope => envelope.CanonicalJson)) + "\n--\n" + string.Join("\n", fake.Inner.Log);
    static string Bytes(DocUpdateDependentsResult outcome) => Json(outcome.First) + "\n" + Json(outcome.Probes) + "\n" + Json(outcome.Dependents)
        + "\n" + Json(outcome.Plan) + "\n" + Json(outcome.Failed);
    static string Bytes(DocUpdateDependentsRun outcome) => Bytes(outcome.Planned) + "\n" + (outcome.Run is null ? "no run"
        : Json(outcome.Run.Plan) + "\n" + outcome.Run.Report.ToJson() + "\n" + Json(outcome.Run.Realized));
    static string Outcome<T>(Func<T> call, Func<T, string> bytes)
    {
        try { return "ok:" + bytes(call()); }
        catch (Exception error) { return "error:" + error.GetType().Name + ":" + error.Message; }
    }
    static string Failure(DocUpdateDependentsResult result) => result.Failed is null ? "none" : result.Failed.Code + " " + result.Failed.Key + " " + result.Failed.Field + " " + result.Failed.Detail;
    static string Args(RevitCommandEnvelope envelope)
    {
        using var canonical = JsonDocument.Parse(envelope.CanonicalJson);
        return canonical.RootElement.GetProperty("args").GetRawText();
    }

    public static void Run(Checker check)
    {
        void Check(bool condition, string name, string detail = "") => check(condition, "update dependents options: " + name, detail);

        // ---- Default options are the 6-argument Plan / Update over the UpdateDependents.cs scenarios ----
        var before = Rooms(0, 3);
        var realized = RealizedOf(before, new DocDefaultsOptions());
        var inserted = Rooms(0, 3, -3);
        var bindings = Bindings(inserted);
        var insertedRealized = new Dictionary<string, string>(realized, StringComparer.Ordinal);
        foreach (var element in inserted.Elements) insertedRealized.TryAdd(DocRegeneration.ElementSource(element.Id), Fake("element:" + D(element.Id)));
        var plan0Stale = realized[DocRegeneration.ItemSource("plan-" + K(Role(0, "level")))];
        var sheet0Stale = realized[DocRegeneration.ItemSource("sheet-" + K(Role(0, "level")))];
        var tagRoom0Stale = realized[DocRegeneration.ItemSource("tag-room-" + K(Role(0, "space")))];
        var annotation = Fake("annotation:plan0");
        var reported = new[] { tagRoom0Stale, realized[DocRegeneration.ItemSource("tag-door-" + K(Door(0)))], realized[DocRegeneration.ItemSource("place-plan-" + K(Role(0, "level")))], annotation };
        var wallUid = insertedRealized[DocRegeneration.ElementSource(Role(0, "west"))];
        var extra = Fake("annotation:late");
        var shared = Fake("viewport:shared");
        var removed = Remove(before, Door(1));
        var doorUid = realized[DocRegeneration.ElementSource(Door(1))];
        var tagUid = realized[DocRegeneration.ItemSource("tag-door-" + K(Door(1)))];

        DependentsFakeTransport Revit(IReadOnlyDictionary<string, string> map, params string[] dependents)
        {
            var inner = new ReplaceFakeTransport(map.Values.Append(annotation));
            inner.DependentsOf[plan0Stale] = dependents.Length > 0 ? dependents : reported;
            return new DependentsFakeTransport(inner);
        }
        var scenarios = new (string Name, Project Before, Project After, IReadOnlyDictionary<string, string> Realized, string[]? Accepted, Func<DependentsFakeTransport> Fake)[]
        {
            ("level inserted, annotation accepted", before, inserted, insertedRealized, new[] { annotation }, () => Revit(insertedRealized)),
            ("dependent_unknown", before, inserted, insertedRealized, null, () => Revit(insertedRealized)),
            ("dependent_kept", before, inserted, insertedRealized, new[] { annotation, wallUid }, () => Revit(insertedRealized, reported.Append(wallUid).ToArray())),
            ("dependents_changed", before, inserted, insertedRealized, new[] { annotation, extra }, () =>
            {
                var grown = Revit(insertedRealized);
                grown.Inner.Existing.Add(extra);
                grown.OnDryRun = (args, count) => { if (count == 2 && args.ElementUids[0] == plan0Stale) grown.Inner.DependentsOf[plan0Stale] = reported.Append(extra).ToArray(); };
                return grown;
            }),
            ("dependent_shared", before, inserted, insertedRealized, new[] { annotation, shared }, () =>
            {
                var both = Revit(insertedRealized, reported.Append(shared).ToArray());
                both.Inner.Existing.Add(shared);
                both.Inner.DependentsOf[sheet0Stale] = new[] { shared };
                return both;
            }),
            ("dependent_planned", before, inserted, insertedRealized, new[] { annotation }, () =>
            {
                var later = Revit(insertedRealized);
                later.Inner.DependentsOf[tagRoom0Stale] = new[] { plan0Stale };
                return later;
            }),
            ("missing reply", before, inserted, insertedRealized, new[] { annotation }, () =>
            {
                var lost = Revit(insertedRealized);
                lost.Rewrite = (envelope, reply) => ((ElementDeleteArgs)envelope.Args).ElementUids[0] == plan0Stale ? null : reply;
                return lost;
            }),
            ("stale instance already gone", before, removed, realized, null, () => new DependentsFakeTransport(new ReplaceFakeTransport(realized.Values.Where(uid => uid != doorUid && uid != tagUid)))),
            ("no edit", before, before, realized, null, () => Revit(realized)),
            ("malformed accepted", before, inserted, insertedRealized, new[] { "not-a-unique-id" }, () => Revit(insertedRealized)),
        };
        var successes = 0;
        var refusals = 0;
        foreach (var (name, b, a, map, accepted, make) in scenarios)
        {
            var oldPlan = make();
            var newPlan = make();
            var plain = Outcome<DocUpdateDependentsResult>(() => DocUpdateDependents.Plan(b, a, Bindings(a), map, oldPlan, accepted), Bytes);
            var optioned = Outcome<DocUpdateDependentsResult>(() => DocUpdateDependents.Plan(b, a, Bindings(a), map, newPlan, accepted, new DocDefaultsOptions()), Bytes);
            Check(plain == optioned && Traffic(oldPlan) == Traffic(newPlan), "Plan with default options equals the 6-argument Plan: results and requests (" + name + ")",
                "results " + (plain == optioned) + " requests " + (Traffic(oldPlan) == Traffic(newPlan)) + " " + plain[..Math.Min(plain.Length, 160)]);
            var oldRun = make();
            var newRun = make();
            var plainRun = Outcome<DocUpdateDependentsRun>(() => DocUpdateDependents.Update(b, a, Bindings(a), map, oldRun, accepted), Bytes);
            var optionedRun = Outcome<DocUpdateDependentsRun>(() => DocUpdateDependents.Update(b, a, Bindings(a), map, newRun, accepted, new DocDefaultsOptions()), Bytes);
            var offRun = make();
            var offOutcome = Outcome<DocUpdateDependentsRun>(() => DocUpdateDependents.Update(b, a, Bindings(a), map, offRun, accepted, new DocDefaultsOptions { Sections = false }), Bytes);
            Check(plainRun == optionedRun && Traffic(oldRun) == Traffic(newRun) && offOutcome == plainRun && Traffic(offRun) == Traffic(oldRun),
                "Update with default (or Sections = false) options equals the 6-argument Update: results and requests (" + name + ")",
                "results " + (plainRun == optionedRun) + " requests " + (Traffic(oldRun) == Traffic(newRun)) + " off " + (offOutcome == plainRun) + " " + plainRun[..Math.Min(plainRun.Length, 160)]);
            try
            {
                var typed = DocUpdateDependents.Update(b, a, Bindings(a), map, make(), accepted);
                if (typed.Run is { Report.Status: RevitPlanRunStatus.Completed }) successes++;
                if (typed.Run is null) refusals++;
            }
            catch (ArgumentException) { refusals++; }
        }
        Check(successes >= 3 && refusals >= 5, "the default-options scenarios cover completed runs and refusals", "completed " + N(successes) + " refused " + N(refusals));

        // ---- Sections = true: the dry runs are the deletes of the sectioned plan; the replan uses the options ----
        var campus = Campus(8);
        var stretched = Campus(10);
        var campusBindings = Bindings(stretched);
        var sectionRealized = RealizedOf(campus, On);
        var keyA = new[] { "a0", "a1", "a2", "a3", "partition" }.Select(Id).OrderBy(D, StringComparer.Ordinal).First();
        var sectionA = "section-" + K(keyA);
        var placeA = "place-section-" + K(keyA);
        var sectionAStale = sectionRealized[DocRegeneration.ItemSource(sectionA)];
        var placeAStale = sectionRealized[DocRegeneration.ItemSource(placeA)];
        var sectionNote = Fake("annotation:section-a");
        DependentsFakeTransport Sectioned()
        {
            var inner = new ReplaceFakeTransport(sectionRealized.Values.Append(sectionNote));
            inner.DependentsOf[sectionAStale] = new[] { placeAStale, sectionNote };
            return new DependentsFakeTransport(inner);
        }
        var dry = DocUpdate.Plan(campus, stretched, campusBindings, sectionRealized, null, On);
        var staleByDelete = dry.Replacement.Replacements.Where(item => item.DeleteOperation is not null).ToDictionary(item => item.DeleteOperation!, item => item.StaleUniqueId!, StringComparer.Ordinal);
        var dryDeletes = dry.Replacement.Commands.Steps.Where(step => step.Command == DocReplace.DeleteCommand).Select(step => staleByDelete[step.OperationId]).ToArray();
        var planFake = Sectioned();
        var planned = DocUpdateDependents.Plan(campus, stretched, campusBindings, sectionRealized, planFake, new[] { sectionNote }, On);
        Check(planned.Failed is null && planned.Plan is not null && Json(planned.First) == Json(dry), "with sections the first pass is DocUpdate.Plan(..., null, options)", Failure(planned));
        var collect = planFake.DryRuns.Take(dryDeletes.Length).ToArray();
        Check(dryDeletes.Contains(sectionAStale, StringComparer.Ordinal) && planFake.DryRuns.Count == 2 * dryDeletes.Length
            && collect.Select(envelope => ((ElementDeleteArgs)envelope.Args).ElementUids.Single()).SequenceEqual(dryDeletes, StringComparer.Ordinal)
            && collect.All(envelope => Args(envelope) == "{\"dry_run\":true,\"element_uids\":[\"" + ((ElementDeleteArgs)envelope.Args).ElementUids[0] + "\"]}")
            && planFake.Inner.Sent.Count == 0 && planFake.Calls.All(call => call.StartsWith("dry ", StringComparison.Ordinal)),
            "with sections the first-pass dry runs are exactly the sectioned plan's element.delete steps (the stale section among them), bare, in order, nothing written",
            N(dryDeletes.Length) + " | " + string.Join(" | ", planFake.DryRuns.Select(Args)));
        var replanned = DocUpdate.Plan(campus, stretched, campusBindings, sectionRealized, planned.Dependents, On);
        Check(planned.Dependents.GetValueOrDefault(sectionA) is { } sectionDependents && sectionDependents.SequenceEqual(new[] { placeAStale, sectionNote }.OrderBy(uid => uid, StringComparer.Ordinal), StringComparer.Ordinal)
            && Json(planned.Plan) == Json(replanned),
            "with sections the replanned update is DocUpdate.Plan with the collected dependents and the options, byte-identical", Json(planned.Dependents));
        var plainFake = Sectioned();
        var plainPlanned = DocUpdateDependents.Plan(campus, stretched, campusBindings, sectionRealized, plainFake, new[] { sectionNote });
        Check(plainPlanned.Failed is null && plainFake.DryRuns.All(envelope => ((ElementDeleteArgs)envelope.Args).ElementUids[0] != sectionAStale) && !plainPlanned.Dependents.ContainsKey(sectionA),
            "without options the same edit never dry-runs the section", Failure(plainPlanned));

        var runFake = Sectioned();
        var update = DocUpdateDependents.Update(campus, stretched, campusBindings, sectionRealized, runFake, new[] { sectionNote }, On);
        var firstWrite = runFake.Calls.FindIndex(call => call.StartsWith("write ", StringComparison.Ordinal));
        var lastDry = runFake.Calls.FindLastIndex(call => call.StartsWith("dry ", StringComparison.Ordinal));
        Check(update.Planned.Failed is null && update.Run is { Report.Status: RevitPlanRunStatus.Completed } && Bytes(update.Planned) == Bytes(planned),
            "Update with sections plans as Plan with sections and runs to completion", update.Run?.Report.Failed is { } failedRun ? failedRun.Code + " " + failedRun.Detail : Failure(update.Planned));
        var direct = new ReplaceFakeTransport(sectionRealized.Values.Append(sectionNote));
        direct.DependentsOf[sectionAStale] = new[] { placeAStale, sectionNote };
        var directRun = DocUpdate.Run(replanned, direct);
        Check(update.Run is not null && Json(update.Run.Plan) == Json(replanned) && update.Run.Report.ToJson() == directRun.Report.ToJson()
            && Json(update.Run.Realized) == Json(directRun.Realized)
            && runFake.Inner.Sent.Select(envelope => envelope.CanonicalJson).SequenceEqual(direct.Sent.Select(envelope => envelope.CanonicalJson), StringComparer.Ordinal),
            "the run is DocUpdate.Run of DocUpdate.Plan(..., collected dependents, options): same writes, report and realized map");
        Check(lastDry >= 0 && firstWrite > lastDry && runFake.Inner.Log.Contains("delete " + sectionNote) && !runFake.Inner.Existing.Contains(sectionNote)
            && update.Run?.Realized?.GetValueOrDefault(DocRegeneration.ItemSource(sectionA)) is { } newSection && newSection != sectionAStale,
            "every dry run precedes the first write; the stale section is replaced and takes its confirmed annotation", N(firstWrite) + " " + N(lastDry));

        var refusedFake = Sectioned();
        var refused = DocUpdateDependents.Update(campus, stretched, campusBindings, sectionRealized, refusedFake, null, On);
        Check(refused.Run is null && refused.Planned.Failed is { Code: DocUpdateDependentsCodes.DependentUnknown, Key: var refusedKey, Detail: var refusedDetail }
            && refusedKey == sectionA && refusedDetail == sectionNote && refusedFake.Inner.Sent.Count == 0 && refusedFake.Inner.Log.Count == 0
            && refusedFake.Calls.All(call => call.StartsWith("dry ", StringComparison.Ordinal)),
            "with sections a refused first pass (an unaccepted dependent of the section) does not run: nothing written", Failure(refused.Planned));
        var changedFake = Sectioned();
        changedFake.OnDryRun = (args, count) => { if (count == 2 && args.ElementUids[0] == sectionAStale) changedFake.Inner.Existing.Remove(sectionNote); };
        var changed = DocUpdateDependents.Update(campus, stretched, campusBindings, sectionRealized, changedFake, new[] { sectionNote }, On);
        Check(changed.Run is null && changed.Planned.Failed is { Code: DocUpdateDependentsCodes.DependentsChanged, Key: var changedKey } && changedKey == sectionA
            && changedFake.Inner.Sent.Count == 0 && changedFake.Inner.Log.Count == 0,
            "with sections a failed confirm pass does not run: nothing written", Failure(changed.Planned));
        Check(Bytes(DocUpdateDependents.Update(campus, stretched, campusBindings, sectionRealized, Sectioned(), new[] { sectionNote }, new DocDefaultsOptions { Sections = true })) == Bytes(update),
            "the same sectioned input twice gives byte-identical results");

        // ---- Null options: ArgumentNullException, nothing sent ----
        var nullPlan = Sectioned();
        var nullUpdate = Sectioned();
        var planError = Outcome<DocUpdateDependentsResult>(() => DocUpdateDependents.Plan(campus, stretched, campusBindings, sectionRealized, nullPlan, new[] { sectionNote }, null!), Bytes);
        var updateError = Outcome<DocUpdateDependentsRun>(() => DocUpdateDependents.Update(campus, stretched, campusBindings, sectionRealized, nullUpdate, new[] { sectionNote }, null!), Bytes);
        Check(planError.StartsWith("error:ArgumentNullException:", StringComparison.Ordinal) && nullPlan.Calls.Count == 0 && nullPlan.Inner.Sent.Count == 0,
            "Plan with null options is ArgumentNullException and sends nothing", planError);
        Check(updateError.StartsWith("error:ArgumentNullException:", StringComparison.Ordinal) && nullUpdate.Calls.Count == 0 && nullUpdate.Inner.Sent.Count == 0 && nullUpdate.Inner.Log.Count == 0,
            "Update with null options is ArgumentNullException and sends nothing", updateError);
    }
}
