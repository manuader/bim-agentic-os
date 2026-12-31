using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Bim.Core;

// P3-97 `apply-edits --store store-directory --edits edits.json [--expected-revision n] [--max-affected n]`: the P3-96
// diff-edits bound on the committing verb. The library's existing maxAffected (core/Bim.Core/IncrementalDiff.cs: a dirty
// closure larger than n is edit_bound_exceeded) runs before ProjectStore.Commit, so a refused bound writes nothing.
// Oracles, all against real Release CLI processes run from an empty working directory:
//   1. Fixture (the P3-96 one): wall A with three plans depending on it, an unrelated wall D with one plan; updating A has
//      a hand-counted dirty closure of 4, updating D 2, the empty edit set 0, and the in-process library agrees.
//   2. Without the flag, on a fresh store, stdout is the P3-08 success line (its "plan" the library plan), exit 0, no
//      stderr, the store head the library's After at head + 1. With n >= the closure (n, n + 1, zero-padded, int32 max) in
//      three flag positions, and together with --expected-revision, each run on its own fresh store prints the same stdout
//      bytes, the same stderr and exit, and leaves the same head and the same store file names.
//   3. With n < the closure (n - 1 and 0) stdout is {"status":"failed","code":"edit_bound_exceeded"} plus the newline,
//      exit 1, no stderr, in every flag position, matching diff-edits on the same head and edits; every store file (names,
//      bytes, mtimes) and the revision are unchanged. A stale --expected-revision still wins over the bound.
//   4. Usage: malformed values, missing values, repeats, mis-cased and single-dash flags and extra tokens are
//      apply_edits_usage before any read (usage wins over a missing store); a valid n with a missing store is still
//      input_not_found; apply-intent parses the flag too since P3-98 (not apply_intent_usage; tests/cli/ApplyIntentMaxAffectedTests.cs).
//   5. Static: ApplyEditsCommand.Usage is the new shape, ApplyIntentCommand.Usage names [--max-affected n] too since
//      P3-98, the value is parsed with NumberStyles.None in the invariant culture and passed to IncrementalDiff.Diff, and
//      (P3-99) this header no longer says the apply-intent usage is unchanged.
internal static class ApplyEditsMaxAffectedTests
{
    public static void Run(string root, string work, string dotnet, string cliDll, Action<bool, string, string> check)
    {
        var scratch = Path.Combine(work, "apply-edits-max-affected");
        Directory.CreateDirectory(scratch);
        void Check(bool condition, string name, string detail = "") => check(condition, "apply-edits --max-affected: " + name, detail);
        try { Checks(root, scratch, dotnet, cliDll, Check); }
        catch (Exception error) { Check(false, "oracle threw", error.GetType().Name + ": " + error.Message); }
    }

    static void Checks(string root, string scratch, string dotnet, string cliDll, Action<bool, string, string> report)
    {
        void Check(bool condition, string name, string detail = "") => report(condition, name, detail);
        var fixtures = Path.Combine(scratch, "fixtures");
        var stores = Path.Combine(scratch, "stores");
        var cwd = Path.Combine(scratch, "cwd");
        Directory.CreateDirectory(fixtures);
        Directory.CreateDirectory(stores);
        Directory.CreateDirectory(cwd);
        (int Exit, string Raw, string Err) Cli(string verb, params string[] arguments)
        {
            var start = new ProcessStartInfo(dotnet)
            {
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
                StandardOutputEncoding = new UTF8Encoding(false), WorkingDirectory = cwd,
            };
            start.ArgumentList.Add(cliDll);
            start.ArgumentList.Add(verb);
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("CLI process did not start: " + dotnet);
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(120000)) { process.Kill(true); return (-1, "<timed out>", ""); }
            process.WaitForExit();
            return (process.ExitCode, stdout.Result, stderr.Result);
        }
        static string R((int Exit, string Raw, string Err) r) => "exit " + r.Exit + " [" + (r.Raw.Length > 300 ? r.Raw[..300] + "..." : r.Raw) + "]" + (r.Err.Length > 0 ? " stderr " + r.Err : "");
        static string Failed(string code) => JsonSerializer.Serialize(new { status = "failed", code });
        static string I(int n) => n.ToString(CultureInfo.InvariantCulture);
        var nl = Environment.NewLine;
        var counter = 0;
        string Fixture(string name, string text) { var path = Path.Combine(fixtures, I(++counter) + "-" + name); File.WriteAllText(path, text); return path; }
        static SortedDictionary<string, (byte[] Bytes, DateTime Time)> Snapshot(string directory)
        {
            var result = new SortedDictionary<string, (byte[], DateTime)>(StringComparer.Ordinal);
            foreach (var file in Directory.GetFiles(directory, "*", SearchOption.AllDirectories))
                result[Path.GetRelativePath(directory, file)] = (File.ReadAllBytes(file), File.GetLastWriteTimeUtc(file));
            return result;
        }
        static bool Same(SortedDictionary<string, (byte[] Bytes, DateTime Time)> a, SortedDictionary<string, (byte[] Bytes, DateTime Time)> b) =>
            a.Keys.SequenceEqual(b.Keys) && a.All(kv => b[kv.Key].Bytes.AsSpan().SequenceEqual(kv.Value.Bytes) && b[kv.Key].Time == kv.Value.Time);

        // 1. Fixture.
        Guid G(int n) => Guid.Parse("00000000-0000-0000-0000-" + n.ToString("x12", CultureInfo.InvariantCulture));
        var provenance = new Provenance("apply-edits max-affected fixture", "specified");
        Element Wall(Guid id, double x) => new(id, "wall", new[] { x, 0, x + 5, 0, 3, 0.2 }, Array.Empty<Guid>(), provenance);
        Element PlanDoc(Guid id, Guid wall) => new(id, "plan", Array.Empty<double>(), new[] { wall }, provenance);
        var a = Wall(G(0x10), 0);
        var d = Wall(G(0x20), 20);
        var project = new Project(G(1), 3, new[] { a, PlanDoc(G(0x11), a.Id), PlanDoc(G(0x12), a.Id), PlanDoc(G(0x13), a.Id), d, PlanDoc(G(0x21), d.Id) });
        string NewStore()
        {
            var directory = Path.Combine(stores, "store-" + I(++counter));
            new ProjectStore(directory).Initialize(project);
            foreach (var file in Directory.GetFiles(directory)) File.SetLastWriteTimeUtc(file, new DateTime(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc));
            return directory;
        }
        var head = new ProjectStore(NewStore()).Read();
        var headPath = Fixture("head.json", JsonSerializer.Serialize(head));
        var headRevision = I(head.Revision);
        var missing = Path.Combine(fixtures, "does-not-exist");

        // (name, edits, hand-counted closure)
        var cases = new (string Name, ElementEdit[] Edits, int Closure)[]
        {
            ("update A", new[] { ElementEdit.Update(a with { GeometryMetres = new[] { 0, 0, 5.4, 0, 3, 0.2 } }) }, 4),
            ("update D", new[] { ElementEdit.Update(d with { GeometryMetres = new[] { 20, 0, 26, 0, 3, 0.2 } }) }, 2),
            ("empty", Array.Empty<ElementEdit>(), 0),
        };
        foreach (var (name, edits, closure) in cases)
        {
            var editsPath = Fixture(name.Replace(' ', '-') + ".edits.json", JsonSerializer.Serialize(edits));
            var library = IncrementalDiff.Diff(head, edits);
            var libraryPlan = JsonSerializer.Serialize(library.Plan);
            Check(library.Plan.DirtyIds.Length == closure, "fixture: the library's dirty closure is the hand-counted " + closure + " (" + name + ")", I(library.Plan.DirtyIds.Length));
            if (closure > 0)
            {
                string libraryCode;
                try { IncrementalDiff.Diff(head, edits, closure - 1); libraryCode = "succeeded"; }
                catch (ArgumentException error) { libraryCode = error.Message; }
                Check(libraryCode == "edit_bound_exceeded", "fixture: the library refuses maxAffected " + (closure - 1) + " as edit_bound_exceeded (" + name + ")", libraryCode);
            }
            string Shown(string[] args, string store) => string.Join(" ", args.Select(x => x == store ? "<s>" : x == editsPath ? "<e>" : x));

            // 2. Without the flag: the P3-08 success line on a fresh store.
            var baselineStore = NewStore();
            var baseline = Cli("apply-edits", "--store", baselineStore, "--edits", editsPath);
            var expectedLine = JsonSerializer.Serialize(new { status = "succeeded", scope = "intended_state_only", native_verification = "unverified", revision = head.Revision + 1, plan = library.Plan });
            Check(baseline.Exit == 0 && baseline.Raw == expectedLine + nl && baseline.Err.Length == 0, "without the flag stdout is the success line carrying the library plan (" + name + ")", R(baseline));
            var baselineHead = JsonSerializer.Serialize(new ProjectStore(baselineStore).Read());
            Check(baselineHead == JsonSerializer.Serialize(library.After with { Revision = head.Revision + 1 }), "without the flag the store head is the library's After at head + 1 (" + name + ")", baselineHead);
            var baselineFiles = Snapshot(baselineStore).Keys.ToArray();

            string[][] Placements(string store, string value) => new[]
            {
                new[] { "--store", store, "--edits", editsPath, "--max-affected", value },
                new[] { "--max-affected", value, "--store", store, "--edits", editsPath },
                new[] { "--edits", editsPath, "--max-affected", value, "--store", store },
                new[] { "--store", store, "--max-affected", value, "--edits", editsPath, "--expected-revision", headRevision },
                new[] { "--expected-revision", headRevision, "--edits", editsPath, "--store", store, "--max-affected", value },
            };
            var accepted = new[] { I(closure), I(closure + 1), "000" + I(closure), I(int.MaxValue) };
            foreach (var value in accepted)
                for (var p = 0; p < 5; p++)
                {
                    var store = NewStore();
                    var args = Placements(store, value)[p];
                    var r = Cli("apply-edits", args);
                    var label = "--max-affected " + value + " >= closure " + closure + " (" + name + ", " + Shown(args, store) + ")";
                    Check(r.Exit == baseline.Exit && r.Raw == baseline.Raw && r.Err == baseline.Err, label + " prints the bytes printed without the flag", R(r));
                    Check(JsonSerializer.Serialize(new ProjectStore(store).Read()) == baselineHead && Snapshot(store).Keys.SequenceEqual(baselineFiles), label + " commits the head and files committed without the flag");
                }

            // 3. Below the closure: edit_bound_exceeded, nothing written.
            var refused = new List<string>();
            if (closure > 0) { refused.Add(I(closure - 1)); refused.Add("0"); }
            var refusedStore = NewStore();
            foreach (var value in refused.Distinct())
            {
                var diffEdits = Cli("diff-edits", "--project", headPath, "--edits", editsPath, "--max-affected", value);
                foreach (var args in Placements(refusedStore, value))
                {
                    var before = Snapshot(refusedStore);
                    var r = Cli("apply-edits", args);
                    var label = "--max-affected " + value + " < closure " + closure + " (" + name + ", " + Shown(args, refusedStore) + ")";
                    Check(r.Exit == 1 && r.Raw == Failed("edit_bound_exceeded") + nl && r.Err.Length == 0, label + " is edit_bound_exceeded", R(r));
                    Check(r.Exit == diffEdits.Exit && r.Raw == diffEdits.Raw, label + " matches diff-edits on the same head and edits", R(diffEdits));
                    Check(Same(before, Snapshot(refusedStore)) && new ProjectStore(refusedStore).Read().Revision == head.Revision, label + " writes nothing to the store");
                }
            }
            if (closure > 0)
            {
                var before = Snapshot(refusedStore);
                var stale = Cli("apply-edits", "--store", refusedStore, "--edits", editsPath, "--expected-revision", I(head.Revision + 1), "--max-affected", "0");
                Check(stale.Exit == 1 && stale.Raw == Failed("apply_edits_stale_head") + nl && Same(before, Snapshot(refusedStore)), "a stale --expected-revision wins over the bound (" + name + ")", R(stale));
            }
        }

        // 4. Usage.
        var usageStore = NewStore();
        var anyEdits = Fixture("usage.edits.json", JsonSerializer.Serialize(cases[0].Edits));
        var usageBefore = Snapshot(usageStore);
        var badValues = new[] { "", "-1", "+1", " 1", "1 ", "1.0", "1,0", "1e3", "0x10", "abc", "\u0663", "\uFF11", "2147483648", "99999999999999999999", "-0", "--store", "--max-affected" };
        foreach (var value in badValues)
        {
            var r = Cli("apply-edits", "--store", usageStore, "--edits", anyEdits, "--max-affected", value);
            Check(r.Exit == 1 && r.Raw == Failed("apply_edits_usage") + nl && r.Err.Length == 0, "value [" + value + "] is apply_edits_usage", R(r));
        }
        var badShapes = new (string Name, string[] Args)[]
        {
            ("missing value at the end", new[] { "--store", usageStore, "--edits", anyEdits, "--max-affected" }),
            ("missing value in the middle", new[] { "--store", usageStore, "--max-affected", "--edits", anyEdits }),
            ("missing value with --expected-revision", new[] { "--store", usageStore, "--edits", anyEdits, "--expected-revision", "0", "--max-affected" }),
            ("repeated", new[] { "--store", usageStore, "--edits", anyEdits, "--max-affected", "5", "--max-affected", "5" }),
            ("repeated, differing", new[] { "--max-affected", "5", "--store", usageStore, "--max-affected", "6", "--edits", anyEdits }),
            ("repeated with --expected-revision", new[] { "--store", usageStore, "--edits", anyEdits, "--max-affected", "5", "--expected-revision", "0", "--max-affected", "5" }),
            ("mis-cased flag", new[] { "--store", usageStore, "--edits", anyEdits, "--Max-Affected", "5" }),
            ("upper-cased flag", new[] { "--store", usageStore, "--edits", anyEdits, "--MAX-AFFECTED", "5" }),
            ("single-dash flag", new[] { "--store", usageStore, "--edits", anyEdits, "-max-affected", "5" }),
            ("flag without store", new[] { "--edits", anyEdits, "--max-affected", "5" }),
            ("flag alone", new[] { "--max-affected", "5" }),
            ("extra token", new[] { "--store", usageStore, "--edits", anyEdits, "--max-affected", "5", "extra" }),
            ("extra token with --expected-revision", new[] { "--store", usageStore, "--edits", anyEdits, "--max-affected", "5", "--expected-revision", "0", "extra" }),
            ("extra pair after all three", new[] { "--store", usageStore, "--edits", anyEdits, "--max-affected", "5", "--expected-revision", "0", "--x", "1" }),
            ("bad value wins over a missing store", new[] { "--store", missing, "--edits", missing, "--max-affected", "-1" }),
            ("repeat wins over a missing store", new[] { "--store", missing, "--edits", missing, "--max-affected", "1", "--max-affected", "1" }),
        };
        foreach (var (name, args) in badShapes)
        {
            var r = Cli("apply-edits", args);
            Check(r.Exit == 1 && r.Raw == Failed("apply_edits_usage") + nl && r.Err.Length == 0, name + " is apply_edits_usage", R(r));
        }
        Check(Same(usageBefore, Snapshot(usageStore)) && new ProjectStore(usageStore).Read().Revision == head.Revision, "no usage refusal writes to the store");
        var notFound = Cli("apply-edits", "--store", missing, "--edits", anyEdits, "--max-affected", "5");
        Check(notFound.Exit == 1 && notFound.Raw == Failed("input_not_found") + nl, "a valid --max-affected with a missing store is still input_not_found", R(notFound));
        var intent = Cli("apply-intent", "--store", usageStore, "--intent", headPath, "--max-affected", "5");
        Check(intent.Exit == 1 && intent.Raw != Failed("apply_intent_usage") + nl && Same(usageBefore, Snapshot(usageStore)), "apply-intent parses --max-affected since P3-98 (a non-intent file is refused past usage, nothing written)", R(intent));
        Check(Directory.GetFileSystemEntries(cwd).Length == 0, "nothing is written to the working directory", string.Join(", ", Directory.GetFileSystemEntries(cwd)));

        // 5. Static.
        Check(Bim.Cli.ApplyEditsCommand.Usage == "usage: apply-edits --store store-directory --edits edits.json [--expected-revision n] [--max-affected n]", "ApplyEditsCommand.Usage names [--max-affected n]", Bim.Cli.ApplyEditsCommand.Usage);
        Check(Bim.Cli.ApplyIntentCommand.Usage == "usage: apply-intent --store store-directory --intent after.json [--expected-revision n] [--max-affected n]", "ApplyIntentCommand.Usage names [--max-affected n] (P3-98)", Bim.Cli.ApplyIntentCommand.Usage);
        var source = File.ReadAllText(Path.Combine(root, "interfaces", "cli", "ApplyEditsCommand.cs"));
        Check(source.Contains("int.TryParse(", StringComparison.Ordinal) && source.Contains("NumberStyles.None, CultureInfo.InvariantCulture", StringComparison.Ordinal),
            "the value is parsed as NumberStyles.None in the invariant culture");
        Check(source.Contains("IncrementalDiff.Diff(head, edits, maxAffected)", StringComparison.Ordinal), "the parsed bound is passed to IncrementalDiff.Diff");
        var self = File.ReadAllText(Path.Combine(root, "tests", "cli", "ApplyEditsMaxAffectedTests.cs"));
        var header = self[..Math.Max(0, self.IndexOf("internal static class ApplyEditsMaxAffectedTests", StringComparison.Ordinal))];
        var staleClaim = "ApplyIntentCommand.Usage is " + "unchanged";
        Check(header.Length > 0 && !header.Contains(staleClaim, StringComparison.Ordinal) && header.Contains("ApplyIntentCommand.Usage names [--max-affected n] too since", StringComparison.Ordinal),
            "the header comment no longer claims ApplyIntentCommand.Usage is unchanged (P3-99)");
    }
}
