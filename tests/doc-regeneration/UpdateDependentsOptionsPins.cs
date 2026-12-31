using Bim.Core;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

// P4-84 absolute pins of DocUpdateDependents.Plan(..., accepted, options) (P4-81) and Update(..., accepted, options)
// (P4-83). The P4-83 oracle compares default options with the 6-argument overloads (which now delegate to them, so the
// comparison is circular) and Sections = true with DocUpdate.Plan(..., options) (the same library, so relative). Here
// every expected value is a literal written below, not recomputed by Bim.Core:
//   one building (walls a0..a3, a loop 8 x 5 m on the ground level, a hosted door in a0) lengthened to 10 x 5 m, so its
//   building section's box changes; the stale section reports its stale placement and an accepted annotation as
//   dependents;
//   - Plan with Sections = true: the exact ordered dry-run requests (pass operation id and target), the replanned plan
//     (forced, retired, gone, dependents, every replacement and every step with its args) and a SHA-256 of every result
//     byte;
//   - Update with Sections = true: every request in order (dry runs, then writes), the executed writes, the report and the
//     final realized entries that changed, and a SHA-256 of every result byte;
//   - the same pins with Sections = false over the same input: no section request or step at all;
//   - null options: ArgumentNullException (parameter options) with zero sends.
// UniqueIds and keys are printed through labels the test assigns (stale:<key>, element:<name>, note, new:<n>; every BIM-IR
// id as {name}), so a literal stays readable; the SHA-256 pins cover the raw bytes.
static class UpdateDependentsOptionsPinsTests
{
    static readonly Provenance provenance = new("doc-update-dependents-options-pins-tests", "unit");
    static readonly RevitDocumentRef document = new(@"C:\Repo\.bim\native-runs\p4-84\copy.rvt", "60f91daf-3dd7-4283-a86d-24137b73f3da-0001fd54");
    static Guid Id(string name) => new(SHA256.HashData(Encoding.UTF8.GetBytes("doc-update-dependents-options-pins:" + name)).Take(16).ToArray());
    static readonly string[] names = { "project", "ground", "a0", "a1", "a2", "a3", "door" };
    static readonly Guid projectId = Id("project");
    static readonly Guid ground = Id("ground");
    static string Json(object? value) => JsonSerializer.Serialize(value);
    static string Sha(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
    static readonly DocDefaultsOptions On = new() { Sections = true };
    static readonly DocDefaultsOptions Off = new() { Sections = false };

    static string Fake(string source)
    {
        var hex = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source))).ToLowerInvariant();
        return hex[..8] + "-" + hex[8..12] + "-" + hex[12..16] + "-" + hex[16..20] + "-" + hex[20..32] + "-" + hex[32..40];
    }

    // The ground level, a closed loop of four walls (0,0) (length,0) (length,5) (0,5) and a hosted door [1.0, 0.9] in a0.
    static Project Building(double length)
    {
        Element Wall(string name, double ax, double ay, double bx, double by) => new(Id(name), "wall", new[] { ax, ay, bx, by, 3.0, 0.2 }, new[] { ground }, provenance);
        return new(projectId, 0, new[]
        {
            new Element(ground, "level", new[] { 0.0 }, Array.Empty<Guid>(), provenance),
            Wall("a0", 0, 0, length, 0), Wall("a1", length, 0, length, 5), Wall("a2", length, 5, 0, 5), Wall("a3", 0, 5, 0, 0),
            new Element(Id("door"), "door", new[] { 1.0, 0.9 }, new[] { Id("a0"), ground }, provenance),
        });
    }
    static RevitBindings Bindings(Project project) => new(document,
        project.Elements.Where(element => element.Kind == "level").ToDictionary(element => element.Id, element => "Level " + element.Id.ToString("N")[..8]),
        Array.Empty<RevitWallTypeBinding>(), null, null);
    static IEnumerable<string> Keys(DocumentationSet set) =>
        set.Views.Select(item => item.Key).Concat(set.Tags.Select(item => item.Key)).Concat(set.Dimensions.Select(item => item.Key))
            .Concat(set.Schedules.Select(item => item.Key)).Concat(set.Sheets.Select(item => item.Key)).Concat(set.Placements.Select(item => item.Key));

    // Readable text: every BIM-IR id as {name}, every known UniqueId as its label, every fake-created one as new:<n>.
    sealed class Labels
    {
        readonly List<(string Text, string Label)> pairs = new();
        public void Add(string text, string label) => pairs.Add((text, label));
        public string Of(string? text)
        {
            if (text is null) return "null";
            foreach (var (from, to) in pairs) text = text.Replace(from, to, StringComparison.OrdinalIgnoreCase);
            return text.Replace(ReplaceFakeTransport.Episode, "new:", StringComparison.Ordinal);
        }
    }

    static string Plan(DocUpdatePlan? plan, Labels labels)
    {
        if (plan is null) return "no plan";
        var parts = new List<string>
        {
            "forced=[" + string.Join(",", plan.Forced) + "]",
            "retired=[" + string.Join(",", plan.Retired) + "]",
            "gone=[" + string.Join(",", plan.Gone) + "]",
            "dependents={" + string.Join(",", plan.Dependents.Select(pair => pair.Key + ":[" + string.Join(",", pair.Value) + "]")) + "}",
        };
        parts.AddRange(plan.Replacement.Replacements.Select(item => "replace " + item.Key + " " + item.ItemKind + " " + (item.StaleUniqueId ?? "null") + " " + (item.DeleteOperation ?? "null") + " " + (item.CreateOperation ?? "null")));
        parts.AddRange(plan.Replacement.Commands.Steps.Select(step => "step " + step.Command + " " + step.OperationId + " " + step.ArgsJson));
        return labels.Of(string.Join(" ; ", parts));
    }

    static string Requests(DependentsFakeTransport fake, Labels labels) =>
        labels.Of(string.Join(" ; ", fake.Calls) + " ;; " + string.Join(" ; ", fake.Inner.Log));

    static string Results(DocUpdateDependentsRun run, IReadOnlyDictionary<string, string> realized, Labels labels)
    {
        if (run.Run is null) return "no run " + (run.Planned.Failed?.Code ?? "none");
        var report = run.Run.Report;
        var parts = new List<string> { "status " + report.Status, "failed " + (report.Failed?.Code ?? "none"), "pending " + report.Pending.Count };
        parts.AddRange(report.Completed.Select(step => "done " + step.Command + " " + step.OperationId + " [" + string.Join(",", step.Created) + "]"));
        var final = run.Run.Realized ?? new Dictionary<string, string>();
        parts.AddRange(final.Where(pair => !realized.TryGetValue(pair.Key, out var old) || old != pair.Value).OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => "realized " + pair.Key + "=" + pair.Value));
        parts.AddRange(realized.Keys.Where(key => !final.ContainsKey(key)).Order(StringComparer.Ordinal).Select(key => "dropped " + key));
        return labels.Of(string.Join(" ; ", parts));
    }

    static string Bytes(DocUpdateDependentsResult outcome) => Json(outcome.First) + "\n" + Json(outcome.Probes) + "\n" + Json(outcome.Dependents)
        + "\n" + Json(outcome.Plan) + "\n" + Json(outcome.Failed);
    static string Bytes(DocUpdateDependentsRun outcome) => Bytes(outcome.Planned) + "\n" + (outcome.Run is null ? "no run"
        : Json(outcome.Run.Plan) + "\n" + outcome.Run.Report.ToJson() + "\n" + Json(outcome.Run.Realized));
    static string Traffic(DependentsFakeTransport fake) => string.Join("\n", fake.DryRuns.Select(envelope => envelope.CanonicalJson))
        + "\n--\n" + string.Join("\n", fake.Inner.Sent.Select(envelope => envelope.CanonicalJson)) + "\n--\n" + string.Join("\n", fake.Inner.Log);

    // ---- Literal expectations (written once; never recomputed by Bim.Core) ----
    const string OnPlanRequests = "TODO";
    const string OnPlan = "TODO";
    const string OnPlanSha = "TODO";
    const string OnUpdateRequests = "TODO";
    const string OnUpdateResults = "TODO";
    const string OnUpdateSha = "TODO";
    const string OffPlanRequests = "TODO";
    const string OffPlan = "TODO";
    const string OffUpdateRequests = "TODO";
    const string OffUpdateResults = "TODO";
    const string OffUpdateSha = "TODO";
    const string NullOptions = "plan ArgumentNullException options sends 0 ; update ArgumentNullException options sends 0 writes 0";

    public static void Run(Checker check)
    {
        void Check(bool condition, string name, string detail = "") => check(condition, "update dependents options pins: " + name, detail);
        string Pin(string actual, string expected) => actual == expected ? "" : actual;

        var before = Building(8);
        var after = Building(10);
        var bindings = Bindings(after);
        var labels = new Labels();
        // Ids first in D form (hyphenated), then N form, so no partial replacement remains.
        foreach (var name in names) labels.Add(Id(name).ToString("D"), "{" + name + "}");
        foreach (var name in names) labels.Add(Id(name).ToString("N"), "{" + name + "}");
        var realized = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var key in Keys(DocDefaults.From(before, On)))
        {
            realized[DocRegeneration.ItemSource(key)] = Fake("stale:" + key);
            labels.Add(Fake("stale:" + key), "stale:" + labels.Of(key));
        }
        foreach (var element in before.Elements)
        {
            realized[DocRegeneration.ElementSource(element.Id)] = Fake("element:" + element.Id.ToString("D"));
            labels.Add(Fake("element:" + element.Id.ToString("D")), "element:" + names.Single(name => Id(name) == element.Id));
        }
        var note = Fake("annotation:section");
        labels.Add(note, "note");
        // The section key is the building's first wall by id ("D", ordinal); its stale instances are the fixture's own.
        var keyWall = new[] { "a0", "a1", "a2", "a3" }.OrderBy(name => Id(name).ToString("D"), StringComparer.Ordinal).First();
        var sectionStale = Fake("stale:section-" + Id(keyWall).ToString("N"));
        var placeStale = Fake("stale:place-section-" + Id(keyWall).ToString("N"));
        DependentsFakeTransport Revit()
        {
            var inner = new ReplaceFakeTransport(realized.Values.Append(note));
            inner.DependentsOf[sectionStale] = new[] { placeStale, note };
            return new DependentsFakeTransport(inner);
        }
        var accepted = new[] { note };

        // ---- Sections = true ----
        var onPlanFake = Revit();
        var onPlan = DocUpdateDependents.Plan(before, after, bindings, realized, onPlanFake, accepted, On);
        var onPlanRequests = Requests(onPlanFake, labels);
        Check(onPlanRequests == OnPlanRequests, "Plan with sections: the exact ordered dry-run requests (collect pass, then confirm pass)", Pin(onPlanRequests, OnPlanRequests));
        var onPlanText = (onPlan.Failed is null ? "" : "failed " + onPlan.Failed.Code + " ; ") + Plan(onPlan.Plan, labels);
        Check(onPlanText == OnPlan, "Plan with sections: the replanned plan's dependents, replacements and steps", Pin(onPlanText, OnPlan));
        var onPlanSha = Sha(Bytes(onPlan) + "\n" + Traffic(onPlanFake));
        Check(onPlanSha == OnPlanSha, "Plan with sections: SHA-256 of every result byte and every request", Pin(onPlanSha, OnPlanSha));

        var onRunFake = Revit();
        var onRun = DocUpdateDependents.Update(before, after, bindings, realized, onRunFake, accepted, On);
        var onRunRequests = Requests(onRunFake, labels);
        Check(onRunRequests == OnUpdateRequests, "Update with sections: every request in order (dry runs, then writes) and the executed writes", Pin(onRunRequests, OnUpdateRequests));
        var onRunResults = Results(onRun, realized, labels);
        Check(onRunResults == OnUpdateResults, "Update with sections: the report and the realized entries that changed", Pin(onRunResults, OnUpdateResults));
        var onRunSha = Sha(Bytes(onRun) + "\n" + Traffic(onRunFake));
        Check(onRunSha == OnUpdateSha, "Update with sections: SHA-256 of every result byte and every request", Pin(onRunSha, OnUpdateSha));

        // ---- Sections = false over the same input ----
        var offPlanFake = Revit();
        var offPlan = DocUpdateDependents.Plan(before, after, bindings, realized, offPlanFake, accepted, Off);
        var offPlanRequests = Requests(offPlanFake, labels);
        var offPlanText = (offPlan.Failed is null ? "" : "failed " + offPlan.Failed.Code + " ; ") + Plan(offPlan.Plan, labels);
        Check(offPlanRequests == OffPlanRequests && offPlanText == OffPlan, "Plan without sections: the dry-run requests and the replanned plan (no section request or step)",
            Pin(offPlanRequests, OffPlanRequests) + " || " + Pin(offPlanText, OffPlan));
        var offRunFake = Revit();
        var offRun = DocUpdateDependents.Update(before, after, bindings, realized, offRunFake, accepted, Off);
        var offRunRequests = Requests(offRunFake, labels);
        var offRunResults = Results(offRun, realized, labels);
        var offRunSha = Sha(Bytes(offRun) + "\n" + Traffic(offRunFake));
        Check(offRunRequests == OffUpdateRequests && offRunResults == OffUpdateResults && offRunSha == OffUpdateSha,
            "Update without sections: every request, the report, the realized changes and the SHA-256 (no section)",
            Pin(offRunRequests, OffUpdateRequests) + " || " + Pin(offRunResults, OffUpdateResults) + " || " + Pin(offRunSha, OffUpdateSha));

        // ---- Null options ----
        string Null(Action call)
        {
            try { call(); return "no exception"; }
            catch (ArgumentNullException error) { return "ArgumentNullException " + error.ParamName; }
            catch (Exception error) { return error.GetType().Name; }
        }
        var nullPlanFake = Revit();
        var nullRunFake = Revit();
        var nullText = "plan " + Null(() => DocUpdateDependents.Plan(before, after, bindings, realized, nullPlanFake, accepted, null!)) + " sends " + (nullPlanFake.Calls.Count + nullPlanFake.Inner.Sent.Count)
            + " ; update " + Null(() => DocUpdateDependents.Update(before, after, bindings, realized, nullRunFake, accepted, null!)) + " sends " + (nullRunFake.Calls.Count + nullRunFake.Inner.Sent.Count)
            + " writes " + nullRunFake.Inner.Log.Count;
        Check(nullText == NullOptions, "null options: ArgumentNullException (options) from Plan and Update with zero sends", Pin(nullText, NullOptions));
    }
}
