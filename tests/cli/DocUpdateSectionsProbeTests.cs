using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bim.Cli;
using Bim.Core;

// P4-81 `doc-update ... --sections --probe-dependents process-pipe-name [--accept uid]... [--execute --expected-document
// sha]`: the P4-80 sections plan with its dependents probed (P4-10) and, with --execute, run (P4-12). Oracles, all
// independent of the probe library call:
//   1. In process (DocUpdateCommand.Execute with a fake executor behind the pipe function): with --sections the dry runs
//      are exactly one element.delete dry run per delete of first = DocUpdate.Plan(before, after, bindings, realized, null,
//      new DocDefaultsOptions { Sections = true }) (the dry --sections plan), in its order, then one per delete of the
//      replanned update; the file holds exactly UTF-8(JsonSerializer.Serialize(DocUpdate.Plan(before, after, bindings,
//      realized, dependents, sections options))) where dependents maps every probed key of first to what the fake reports
//      for its stale target; the summary is the probe summary of that plan. The flag in any position gives the same bytes.
//   2. Without --sections the same probe gives the non-sections bytes (DocUpdate.Plan's default overload with its own
//      dependents), which differ.
//   3. --execute --expected-document <sha of the sections plan> writes that plan and runs it: the writes are exactly the
//      wire lines DocUpdate.Run sends for that plan on an independent fake, the realized map is that run's. The sha of the
//      non-sections plan is refused doc_update_plan_changed (detail the sections plan's sha, no file, no write), and the
//      reverse.
//   4. A sections-only dependent not accepted is the probe's typed dependent_unknown with the section key; --sections
//      twice is still doc_update_usage before the policy or the pipe; the real Release CLI refuses a document outside the
//      enabled roots (document_not_enabled), not usage.
// Unit-tested only; no Revit.
internal static class DocUpdateSectionsProbeTests
{
    const string Pipe = "bim-agentic-os-2025-4281";
    const string PlanChanged = "doc_update_plan_changed";
    static readonly Provenance provenance = new("cli-doc-update-sections-probe-tests", "unit");
    static readonly RevitDocumentRef document = new(@"C:\Repo\.bim\native-runs\p4-81\copy.rvt", "60f91daf-3dd7-4283-a86d-24137b73f3da-0001fd81");
    static readonly RevitCommandPolicy enabled = new(new[] { @"C:\Repo\.bim\native-runs" });
    static readonly DocDefaultsOptions On = new() { Sections = true };
    static Guid Id(string name) => new(SHA256.HashData(Encoding.UTF8.GetBytes("cli-doc-update-sections-probe:" + name)).Take(16).ToArray());
    static readonly Guid projectId = Id("project");
    static string N(int value) => value.ToString(CultureInfo.InvariantCulture);
    static string K(Guid id) => id.ToString("N");
    static string D(Guid id) => id.ToString("D");

    static string Fake(string source)
    {
        var hex = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source))).ToLowerInvariant();
        return hex[..8] + "-" + hex[8..12] + "-" + hex[12..16] + "-" + hex[16..20] + "-" + hex[20..32] + "-" + hex[32..40];
    }

    static Element Level(Guid id, double elevation) => new(id, "level", new[] { elevation }, Array.Empty<Guid>(), provenance);
    static Element Wall(Guid id, Guid level, double ax, double ay, double bx, double by) => new(id, "wall", new[] { ax, ay, bx, by, 3.0, 0.2 }, new[] { level }, provenance);
    static Element[] Loop(Guid level, string prefix, params (double X, double Y)[] points) => points.Select((point, index) =>
    {
        var next = points[(index + 1) % points.Length];
        return Wall(Id(prefix + N(index)), level, point.X, point.Y, next.X, next.Y);
    }).ToArray();
    static Project Move(Project project, Guid id, params double[] geometry) =>
        project with { Elements = project.Elements.Select(element => element.Id == id ? element with { GeometryMetres = geometry } : element).ToArray() };

    static readonly Guid ground = Id("level-ground");
    static readonly Element[] wallsA = Loop(ground, "a", (0, 0), (8, 0), (8, 5), (0, 5));
    static readonly Element[] wallsB = Loop(ground, "b", (20, 0), (24, 0), (24, 10), (20, 10));
    static Project Campus() => new(projectId, 0, new[] { Level(ground, 0) }.Concat(wallsA).Concat(wallsB).ToArray());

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

    static string BindingsJson(RevitBindings bindings) =>
        "{\"document\":{\"path\":" + JsonSerializer.Serialize(bindings.Document.Path) + ",\"unique_id\":" + JsonSerializer.Serialize(bindings.Document.UniqueId) + "},\"levels\":{"
        + string.Join(",", bindings.Levels.Select(pair => JsonSerializer.Serialize(pair.Key.ToString("D")) + ":" + JsonSerializer.Serialize(pair.Value))) + "}}";

    static string MapJson(IEnumerable<KeyValuePair<string, string>> map) =>
        "{" + string.Join(",", map.Select(pair => JsonSerializer.Serialize(pair.Key) + ":" + JsonSerializer.Serialize(pair.Value))) + "}";

    static string DeleteReadback(IReadOnlyList<string> targets, IReadOnlyList<string> dependents, bool dryRun)
    {
        var text = string.Join("\n", dependents.Select(uid => uid.ToLowerInvariant()).OrderBy(uid => uid, StringComparer.Ordinal));
        var sha = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartObject("delete");
            writer.WriteBoolean("dry_run", dryRun);
            writer.WriteStartArray("targets");
            foreach (var uid in targets) writer.WriteStringValue(uid);
            writer.WriteEndArray();
            writer.WriteStartArray("dependents");
            foreach (var uid in dependents) writer.WriteStringValue(uid);
            writer.WriteEndArray();
            writer.WriteNumber("dependents_count", dependents.Count);
            writer.WriteString("dependents_sha256", sha);
            writer.WriteBoolean("dependents_listed", true);
            writer.WriteNumber("deleted_count", targets.Count + dependents.Count);
            writer.WriteBoolean("confirmed", !dryRun);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    // The add-in behind the process pipe (as tests/cli/DocUpdateExecuteTests.cs): delete dry runs (rolled back, no
    // receipt), real deletes (refused unless confirm_dependents names exactly the dependents present now) and any other
    // command as a create (one new UniqueId); a write that ran stores a receipt by operation id.
    sealed class FakeExecutor
    {
        public readonly HashSet<string> Existing = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, string[]> DependentsOf = new(StringComparer.OrdinalIgnoreCase);
        public readonly List<string> Lines = new();
        public readonly List<RevitCommandEnvelope> Envelopes = new();
        public readonly List<string> Executed = new();
        public readonly List<string> Violations = new();
        readonly Dictionary<string, (string Sha, string[] Created, string[] Deleted)> receipts = new(StringComparer.Ordinal);

        public string? Send(string pipe, string line)
        {
            Lines.Add(line);
            if (pipe != Pipe) Violations.Add("pipe " + pipe);
            RevitCommandEnvelope envelope;
            try { using var wire = JsonDocument.Parse(line); envelope = RevitCommandProtocol.Parse(wire.RootElement.GetProperty("Command").GetRawText()); }
            catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or RevitCommandException) { Violations.Add("not a wire line"); return null; }
            Envelopes.Add(envelope);
            return Answer(envelope);
        }

        string Answer(RevitCommandEnvelope envelope)
        {
            if (envelope.Args is ElementDeleteArgs { DryRun: true } dry)
            {
                if (Missing(dry.ElementUids) is { } missing) return missing;
                return RevitCommandResponse.Success(Receipt(envelope, false), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(),
                    DeleteReadback(dry.ElementUids, DependentsNow(dry.ElementUids), true), Array.Empty<string>()).ToJson();
            }
            if (receipts.TryGetValue(envelope.OperationId, out var stored))
            {
                if (stored.Sha != envelope.RequestSha256) return RevitCommandResponse.Failure(RevitCommandCodes.OperationIdConflict, "operation_id", "another request with this operation id ran").ToJson();
                return RevitCommandResponse.Success(Receipt(envelope, true), stored.Created, Array.Empty<string>(), stored.Deleted, null, Array.Empty<string>()).ToJson();
            }
            string[] created;
            string[] deleted;
            if (envelope.Args is ElementDeleteArgs delete)
            {
                if (Missing(delete.ElementUids) is { } missing) return missing;
                var dependents = DependentsNow(delete.ElementUids);
                var confirmed = delete.ConfirmDependents;
                if (confirmed.Count != dependents.Length || !confirmed.All(uid => dependents.Contains(uid, StringComparer.OrdinalIgnoreCase)))
                    return RevitCommandResponse.Failure(RevitCommandCodes.ArgsInvalid, "args.confirm_dependents", "confirm_dependents does not name the dependents Revit would delete now").ToJson();
                deleted = delete.ElementUids.Concat(dependents).ToArray();
                foreach (var uid in deleted) Existing.Remove(uid);
                created = Array.Empty<string>();
            }
            else
            {
                var uid = Fake("created:" + envelope.OperationId);
                Existing.Add(uid);
                created = new[] { uid };
                deleted = Array.Empty<string>();
            }
            Executed.Add(envelope.OperationId);
            receipts[envelope.OperationId] = (envelope.RequestSha256, created, deleted);
            return RevitCommandResponse.Success(Receipt(envelope, false), created, Array.Empty<string>(), deleted,
                envelope.Args is ElementDeleteArgs real ? DeleteReadback(real.ElementUids, deleted.Skip(real.ElementUids.Count).ToArray(), false) : null, Array.Empty<string>()).ToJson();
        }

        string? Missing(IReadOnlyList<string> targets)
        {
            for (var i = 0; i < targets.Count; i++)
                if (!Existing.Contains(targets[i]))
                    return RevitCommandResponse.Failure(RevitCommandCodes.ReferenceNotFound, "args.element_uids[" + N(i) + "]", "no element with UniqueId " + targets[i]).ToJson();
            return null;
        }

        public string[] DependentsNow(IReadOnlyList<string> targets) => targets.SelectMany(uid => DependentsOf.TryGetValue(uid, out var list) ? list : Array.Empty<string>())
            .Where(Existing.Contains).Where(uid => !targets.Contains(uid, StringComparer.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(uid => uid, StringComparer.Ordinal).ToArray();

        static RevitCommandReceipt Receipt(RevitCommandEnvelope envelope, bool replayed) =>
            new(envelope.OperationId, envelope.Command, envelope.Document.UniqueId, envelope.RequestSha256, replayed);

        public RevitCommandEnvelope[] DryRuns => Envelopes.Where(envelope => envelope.Args is ElementDeleteArgs { DryRun: true }).ToArray();
        public RevitCommandEnvelope[] Writes => Envelopes.Where(envelope => envelope.Args is not ElementDeleteArgs { DryRun: true }).ToArray();
        public string[] WriteLines => Lines.Where((_, index) => index < Envelopes.Count && Envelopes[index].Args is not ElementDeleteArgs { DryRun: true }).ToArray();
    }

    // The fake as an IRevitCommandTransport for the DocUpdate.Run oracle (envelope in, reply out).
    sealed class LibraryTransport(FakeExecutor fake) : IRevitCommandTransport
    {
        public string? Send(string envelopeJson) => fake.Send(Pipe, RevitCommandProtocol.WireLine(RevitCommandProtocol.Parse(envelopeJson)));
    }

    // The plan's deletes in run order with their key and stale target (as the probe dry-runs them).
    static (string OperationId, string Key, string Stale)[] Deletes(DocUpdatePlan plan)
    {
        var byOperation = plan.Replacement.Replacements.Where(item => item.DeleteOperation is not null && item.StaleUniqueId is not null).ToDictionary(item => item.DeleteOperation!, StringComparer.Ordinal);
        return plan.Replacement.Commands.Steps.Where(step => step.Command == DocReplace.DeleteCommand && byOperation.ContainsKey(step.OperationId))
            .Select(step => (step.OperationId, byOperation[step.OperationId].Key, byOperation[step.OperationId].StaleUniqueId!)).ToArray();
    }

    public static void Run(string root, string work, string dotnet, string cliDll, Action<bool, string, string> check)
    {
        var scratch = Path.Combine(work, "doc-update-sections-probe");
        Directory.CreateDirectory(scratch);
        void Check(bool condition, string name, string detail = "") => check(condition, "doc-update sections probe: " + name, detail);
        var counter = 0;
        string Input(string name, string content) { var path = Path.Combine(scratch, N(++counter) + "-" + name); File.WriteAllText(path, content); return path; }
        string NewOutput() => Path.Combine(scratch, "plan-" + N(++counter) + ".json");
        static byte[] Utf8(string text) => new UTF8Encoding(false).GetBytes(text);
        static string Sha(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
        (int Exit, string Out) Execute(string[] arguments, DocUpdateRevit revit)
        {
            var stdout = new StringWriter { NewLine = "\n" };
            var exit = DocUpdateCommand.Execute(arguments, stdout, revit);
            var text = stdout.ToString();
            if (text.EndsWith('\n')) text = text[..^1];
            return (exit, text);
        }
        (int Exit, string Out, string Err) Cli(params string[] arguments)
        {
            var start = new ProcessStartInfo(dotnet) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = new UTF8Encoding(false) };
            start.ArgumentList.Add(cliDll);
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("CLI process did not start: " + dotnet);
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(120000)) { process.Kill(true); return (-1, "<timed out>", ""); }
            process.WaitForExit();
            var text = stdout.Result;
            if (text.EndsWith('\n')) text = text[..^1];
            if (text.EndsWith('\r')) text = text[..^1];
            return (process.ExitCode, text, stderr.Result.ReplaceLineEndings(" ").Trim());
        }
        static string Show((int Exit, string Out) r) => "exit " + N(r.Exit) + " " + (r.Out.Length > 700 ? r.Out[..700] + "..." : r.Out);
        static JsonObject? Parse(string json)
        {
            try { return JsonNode.Parse(json) as JsonObject; }
            catch (JsonException) { return null; }
        }
        static string? Member(string json, string name) => Parse(json)?[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

        // Fixture (as P4-80): building A grows to 10 m along x, so its section regenerates; deleting A's stale section
        // takes one annotation the documentation set does not track (a human accepts it).
        var campus = Campus();
        var keyA = wallsA.Select(wall => wall.Id).OrderBy(D, StringComparer.Ordinal).First();
        var sectionA = "section-" + K(keyA);
        var stretched = Move(Move(Move(campus, Id("a0"), 0, 0, 10, 0, 3, 0.2), Id("a1"), 10, 0, 10, 5, 3, 0.2), Id("a2"), 10, 5, 0, 5, 3, 0.2);
        var realized = RealizedOf(campus, On);
        var bindings = Bindings(stretched);
        var sectionAStale = realized[DocRegeneration.ItemSource(sectionA)];
        var annotation = Fake("annotation:sectionA");
        FakeExecutor Revit()
        {
            var fake = new FakeExecutor();
            foreach (var uid in realized.Values.Append(annotation)) fake.Existing.Add(uid);
            fake.DependentsOf[sectionAStale] = new[] { annotation };
            return fake;
        }
        DocUpdateRevit Host(FakeExecutor fake, Action? onPolicy = null) => new(() => { onPolicy?.Invoke(); return enabled; }, fake.Send);

        var beforeText = JsonSerializer.Serialize(campus);
        var afterText = JsonSerializer.Serialize(stretched);
        var beforePath = Input("before.json", beforeText);
        var afterPath = Input("after.json", afterText);
        var realizedPath = Input("realized.json", MapJson(realized));
        var bindingsPath = Input("bindings.json", BindingsJson(bindings));
        var readBefore = JsonSerializer.Deserialize<Project>(beforeText)!;
        var readAfter = JsonSerializer.Deserialize<Project>(afterText)!;
        string[] Args(string output, params string[] extra) =>
            new[] { "doc-update", "--before", beforePath, "--after", afterPath, "--realized", realizedPath, "--bindings", bindingsPath, "--output", output }.Concat(extra).ToArray();

        // ---- Independent oracle: the dry --sections plan, its deletes' reported dependents, the replanned update ----
        Dictionary<string, IReadOnlyList<string>> Reported(DocUpdatePlan first)
        {
            var fake = Revit();
            var map = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
            foreach (var (_, key, stale) in Deletes(first)) map[key] = fake.DependentsNow(new[] { stale });
            return map;
        }
        var first = DocUpdate.Plan(readBefore, readAfter, bindings, realized, null, On);
        var dependents = Reported(first);
        var plan = DocUpdate.Plan(readBefore, readAfter, bindings, realized, dependents, On);
        var expected = Utf8(JsonSerializer.Serialize(plan));
        var sha = Sha(expected);
        var plainFirst = DocUpdate.Plan(readBefore, readAfter, bindings, realized);
        var plainDependents = Reported(plainFirst);
        var plainPlan = DocUpdate.Plan(readBefore, readAfter, bindings, realized, plainDependents);
        var plainExpected = Utf8(JsonSerializer.Serialize(plainPlan));
        var plainSha = Sha(plainExpected);
        Check(plan.Regeneration.Regenerated.Contains(sectionA) && dependents.TryGetValue(sectionA, out var aDependents) && aDependents.SequenceEqual(new[] { annotation })
            && Deletes(first).Length >= 1 && Deletes(plan).Length == Deletes(first).Length,
            "fixture: the sections plan deletes A's stale section, which reports the annotation", string.Join(",", plan.Regeneration.Regenerated));
        Check(sha != plainSha && !plainPlan.After.Views.Any(view => view.Key.StartsWith("section-", StringComparison.Ordinal)),
            "fixture: the sections plan and the non-sections plan differ", sha + " " + plainSha);

        // ---- 1. --sections --probe-dependents: the sections plan with the probed dependents ----
        var probeLines = Array.Empty<string>();
        {
            var fake = Revit();
            var output = NewOutput();
            var policyReads = 0;
            var run = Execute(Args(output, "--sections", "--probe-dependents", Pipe, "--accept", annotation), Host(fake, () => policyReads++));
            var written = File.Exists(output) ? File.ReadAllBytes(output) : Array.Empty<byte>();
            Check(run.Exit == 0 && written.AsSpan().SequenceEqual(expected),
                "writes exactly JsonSerializer.Serialize(DocUpdate.Plan(..., probed dependents, new DocDefaultsOptions { Sections = true }))", Show(run) + " bytes " + N(written.Length) + "/" + N(expected.Length));
            var summary = JsonSerializer.Serialize(new
            {
                status = "succeeded", output, bytes = (long)expected.Length, sha256 = sha,
                regenerated = plan.Regeneration.Regenerated.Count, steps = plan.Replacement.Commands.Steps.Count, forced = plan.Forced.Count, retired = plan.Retired.Count,
                probed = Deletes(first).Length, dependents = dependents.Values.Sum(list => list.Count), applied = false,
            });
            Check(run.Out == summary, "prints the probe summary of the sections plan", Show(run) + " expected " + summary);
            var targets = fake.DryRuns.Select(envelope => ((ElementDeleteArgs)envelope.Args).ElementUids[0]).ToArray();
            var expectedTargets = Deletes(first).Select(item => item.Stale).Concat(Deletes(plan).Select(item => item.Stale)).ToArray();
            Check(fake.Violations.Count == 0 && fake.Writes.Length == 0 && targets.SequenceEqual(expectedTargets, StringComparer.Ordinal),
                "dry-runs exactly the deletes of the dry --sections plan, then those of the replanned update, and nothing else", N(targets.Length) + " vs " + N(expectedTargets.Length) + " " + string.Join(";", fake.Violations));
            Check(fake.DryRuns.Any(envelope => ((ElementDeleteArgs)envelope.Args).ElementUids[0] == sectionAStale) && policyReads == 1,
                "the stale section of A is dry-run and the policy is read once", N(policyReads));
            probeLines = fake.Lines.ToArray();
        }
        {
            var fake = Revit();
            var output = NewOutput();
            var reordered = new[] { "doc-update", "--accept", annotation.ToUpperInvariant(), "--probe-dependents", Pipe, "--output", output, "--bindings", bindingsPath, "--sections",
                "--realized", realizedPath, "--after", afterPath, "--before", beforePath };
            var run = Execute(reordered, Host(fake));
            Check(run.Exit == 0 && File.Exists(output) && File.ReadAllBytes(output).AsSpan().SequenceEqual(expected) && fake.Lines.SequenceEqual(probeLines, StringComparer.Ordinal),
                "--sections in any position with the probe flags reordered gives the same bytes and dry runs", Show(run));
        }

        // ---- 2. Without --sections: the non-sections probe, other bytes ----
        {
            var fake = Revit();
            var output = NewOutput();
            var run = Execute(Args(output, "--probe-dependents", Pipe, "--accept", annotation), Host(fake));
            var written = File.Exists(output) ? File.ReadAllBytes(output) : Array.Empty<byte>();
            Check(run.Exit == 0 && written.AsSpan().SequenceEqual(plainExpected) && !written.AsSpan().SequenceEqual(expected) && Parse(run.Out)?["sha256"]?.GetValue<string>() == plainSha,
                "without --sections the probe writes the default-overload plan with its dependents", Show(run));
        }

        // ---- 3. --execute --expected-document: the sections plan's sha runs it; the non-sections sha is refused ----
        {
            var oracleFake = Revit();
            var oracleRun = DocUpdate.Run(plan, new LibraryTransport(oracleFake));
            Check(oracleRun.Report.Status == RevitPlanRunStatus.Completed && oracleRun.Realized is not null && oracleFake.Violations.Count == 0,
                "fixture: DocUpdate.Run completes the sections plan on an independent fake", oracleRun.Report.Failed?.Code ?? "");
            var fake = Revit();
            var output = NewOutput();
            var run = Execute(Args(output, "--sections", "--probe-dependents", Pipe, "--accept", annotation, "--execute", "--expected-document", sha.ToLowerInvariant()), Host(fake));
            var written = File.Exists(output) ? File.ReadAllBytes(output) : Array.Empty<byte>();
            var parsed = Parse(run.Out);
            Check(run.Exit == 0 && Member(run.Out, "status") == "succeeded" && parsed?["applied"]?.GetValue<bool>() == true && Member(run.Out, "sha256") == sha && written.AsSpan().SequenceEqual(expected),
                "--sections --execute with the sections plan's sha writes that plan and runs it", Show(run));
            Check(fake.Violations.Count == 0 && fake.WriteLines.SequenceEqual(oracleFake.Lines, StringComparer.Ordinal) && fake.Executed.SequenceEqual(oracleFake.Executed, StringComparer.Ordinal),
                "the writes are exactly those DocUpdate.Run sends for the sections plan", N(fake.WriteLines.Length) + " vs " + N(oracleFake.Lines.Count));
            var map = parsed?["realized"] as JsonObject;
            Check(map is not null && oracleRun.Realized is { } oracleRealized && map.Count == oracleRealized.Count && oracleRealized.All(pair => map[pair.Key]?.GetValue<string>() == pair.Value),
                "prints the realized map of that run", Show(run));
            Check(fake.DryRuns.Length == Deletes(first).Length + Deletes(plan).Length, "the run is preceded by the sections probe's dry runs only", N(fake.DryRuns.Length));
        }
        {
            var fake = Revit();
            var output = NewOutput();
            var run = Execute(Args(output, "--sections", "--probe-dependents", Pipe, "--accept", annotation, "--execute", "--expected-document", plainSha), Host(fake));
            Check(run.Exit == 1 && Member(run.Out, "status") == "failed" && Member(run.Out, "code") == PlanChanged && Member(run.Out, "field") == "expected_document"
                && Member(run.Out, "detail") == sha && !File.Exists(output) && fake.Writes.Length == 0,
                "--sections --execute with the non-sections plan's sha is doc_update_plan_changed (detail the sections sha), no file, no write", Show(run));
        }
        {
            var fake = Revit();
            var output = NewOutput();
            var run = Execute(Args(output, "--probe-dependents", Pipe, "--accept", annotation, "--execute", "--expected-document", sha), Host(fake));
            Check(run.Exit == 1 && Member(run.Out, "code") == PlanChanged && Member(run.Out, "detail") == plainSha && !File.Exists(output) && fake.Writes.Length == 0,
                "--execute without --sections and the sections plan's sha is doc_update_plan_changed (detail the non-sections sha)", Show(run));
        }

        // ---- 4. Refusals ----
        {
            var fake = Revit();
            var output = NewOutput();
            var run = Execute(Args(output, "--sections", "--probe-dependents", Pipe), Host(fake));
            Check(run.Exit == 1 && Member(run.Out, "code") == DocUpdateDependentsCodes.DependentUnknown && Member(run.Out, "key") == sectionA && Member(run.Out, "detail") == annotation
                && Member(run.Out, "field") == "dependents" && !File.Exists(output) && fake.Writes.Length == 0,
                "an unaccepted dependent of the stale section is dependent_unknown with the section key", Show(run));
        }
        foreach (var (name, extra) in new (string, string[])[]
        {
            ("--sections twice with --probe-dependents", new[] { "--sections", "--probe-dependents", Pipe, "--sections" }),
            ("--sections twice with --execute", new[] { "--sections", "--sections", "--probe-dependents", Pipe, "--execute", "--expected-document", sha }),
            ("--sections with --dependents and --probe-dependents", new[] { "--sections", "--probe-dependents", Pipe, "--dependents", realizedPath }),
            ("--sections --execute without --probe-dependents", new[] { "--sections", "--execute", "--expected-document", sha }),
        })
        {
            var fake = Revit();
            var output = NewOutput();
            var policyReads = 0;
            var run = Execute(Args(output, extra), Host(fake, () => policyReads++));
            Check(run.Exit == 1 && run.Out == JsonSerializer.Serialize(new { status = "failed", code = DocUpdateCommand.UsageCode }) && !File.Exists(output) && fake.Lines.Count == 0 && policyReads == 0,
                "usage refused: " + name, Show(run));
        }
        {
            var output = NewOutput();
            var r = Cli(Args(output, "--sections", "--probe-dependents", "bim-agentic-os-2025-1", "--accept", annotation));
            Check(r.Exit == 1 && Member(r.Out, "code") == RevitCommandCodes.DocumentNotEnabled && Member(r.Out, "field") == "document.path" && !File.Exists(output),
                "the real CLI probes with --sections and refuses a document outside the enabled roots before the pipe", "exit " + N(r.Exit) + " " + r.Out + " " + r.Err);
        }
    }
}
