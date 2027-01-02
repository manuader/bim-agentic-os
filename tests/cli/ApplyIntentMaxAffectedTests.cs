using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Bim.Core;

// P3-98 `apply-intent --store store-directory --intent after.json [--expected-revision n] [--max-affected n]`: the P3-97
// apply-edits bound on the intent verb. The library's maxAffected (core/Bim.Core/IncrementalDiff.cs: a dirty closure
// larger than n is edit_bound_exceeded) is passed by IntentPlan.Build to IncrementalDiff.Diff, after the
// --expected-revision check and before ProjectStore.Commit, so a refused bound writes nothing.
// Oracles, all against real Release CLI processes run from an empty working directory (mirroring
// tests/cli/ApplyEditsMaxAffectedTests.cs):
//   1. Fixture: a store initialized from compile(base intent) (two rooms, a shared door, two windows). Three target
//      intents: the base itself (an empty edit set, closure 0), a moved window and a widened second room; the in-process library
//      plan IncrementalDiff.Diff(head, FromStored(head, intent).Edits, createOrder: OrderOf(set.After)) gives each
//      closure, the two moves have a positive closure, and the library refuses closure - 1 as edit_bound_exceeded.
//   2. Without the flag, on a fresh store, stdout is the P3-11 success line (its "plan" the library plan), exit 0, no
//      stderr, the store head the library's After at head + 1. With n >= the closure (n, n + 1, zero-padded, int32 max) in
//      five flag positions (two with --expected-revision) each run on its own fresh store prints the same stdout bytes,
//      the same stderr and exit, and leaves the same head and the same store file names.
//   3. With n < the closure (n - 1 and 0) stdout is {"status":"failed","code":"edit_bound_exceeded"} plus the newline,
//      exit 1, no stderr, in every flag position; every store file (names, bytes, mtimes) and the revision are unchanged.
//      A stale --expected-revision still wins over the bound.
//   4. Usage: malformed values, missing values, repeats, mis-cased and single-dash flags and extra tokens are
//      apply_intent_usage before any read (usage wins over a missing store); a valid n with a missing store is still
//      input_not_found; diff-intent does not take the flag (diff_intent_usage) and prints, without it, the same plan as
//      before on the same head and intent.
//   5. Static: ApplyIntentCommand.Usage is the new shape, the parse is apply-edits' bound-allowing TryParse, the bound
//      reaches IncrementalDiff.Diff through IntentPlan.Build after the stale check, and diff-intent still calls the
//      four-argument IntentPlan.Build.
//   P3-99: before these, a hand-counted fixture (widening r1, closure the literal 5, listed in the comment there): the
//      library's closure and dirty ids equal the literal, n = 5 prints the no-flag bytes, n = 4 is edit_bound_exceeded.
//   P3-100: there too, w1's geometry is checked unchanged (dirty only as a dependent), n = 4 is refused in two more flag placements (flag first, with
//      --expected-revision) and n = 3 is refused; a static check pins the hand-counted comment on w1.
//   P3-101: there too, n = 1 and n = 2 are refused, n = 6 and int.MaxValue print the no-flag bytes and head, and
//      2147483648 (int32 overflow) is apply_intent_usage before any read.
//   P3-102: there too, the P3-101 values with the flag first and in the middle print the flag-last bytes and leave its
//      store files; 2147483648 is apply_intent_usage before any read in every placement.
//   P3-103: there too, a committed run's store mtimes: the files keeping NewStore's stamp are the same set with the flag
//      first, in the middle and last, and every other file was written during its own run.
internal static class ApplyIntentMaxAffectedTests
{
    static readonly Guid ProjectId = Guid.Parse("00000000-0000-0000-0000-0000000000c1");
    static readonly Provenance Source = new("cli apply-intent max-affected fixture", "specified");

    static IntentRoom Room(string key, double x, double y, double width, double depth) => new(key, "Room " + key, "l0", "a", x, y, width, depth);
    static IntentOpening Window(string key, IntentHost host, double offset, double width = 1.2) => new(key, IntentOpeningKind.Window, host, offset, width, 1.2, 0.9);
    static IntentOpening Door(string key, IntentHost host, double offset) => new(key, IntentOpeningKind.Door, host, offset, 0.9, 2.1, 0);
    static LayoutIntent Intent(double r1Width, double w0Offset) => new(LayoutIntent.CurrentVersion, Source,
        new[] { new IntentLevel("l0", "Ground", 0) }, new[] { new IntentWallType("a", "A", 0.2, 2.8) },
        new[] { Room("r0", 0, 0, 4, 3), Room("r1", 4, 0, r1Width, 3) },
        new[] { Door("d0", new IntentSharedWall("r0", "r1"), 0.8), Window("w0", new IntentRoomSide("r0", IntentSide.South), w0Offset), Window("w1", new IntentRoomSide("r1", IntentSide.North), 0.8, 1.0) });

    public static void Run(string root, string work, string dotnet, string cliDll, Action<bool, string, string> check)
    {
        var scratch = Path.Combine(work, "apply-intent-max-affected");
        Directory.CreateDirectory(scratch);
        void Check(bool condition, string name, string detail = "") => check(condition, "apply-intent --max-affected: " + name, detail);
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
        var baseIntent = Intent(3, 1.0);
        var project = IntentCompiler.Compile(ProjectId, 0, baseIntent);
        var freshStamp = new DateTime(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc);
        string NewStore()
        {
            var directory = Path.Combine(stores, "store-" + I(++counter));
            new ProjectStore(directory).Initialize(project);
            foreach (var file in Directory.GetFiles(directory)) File.SetLastWriteTimeUtc(file, freshStamp);
            return directory;
        }
        var head = new ProjectStore(NewStore()).Read();
        var headPath = Fixture("head.json", JsonSerializer.Serialize(head));
        var headRevision = I(head.Revision);
        var missing = Path.Combine(fixtures, "does-not-exist");

        // P3-99: a hand-counted closure, so the boundary below does not rest on the library's own count.
        // Base: r0 = [0,4] x [0,3], r1 = [4,7] x [0,3] (wall type 0.2 m), on level l0. Widening r1 to 3.5 m moves its east
        // side from x = 7 to x = 7.5. Compiled elements and dependencies (core/Bim.Core/IntentCompiler.cs): wall -> [level],
        // space -> [level, its bounding walls], opening -> [level, host wall]; nothing depends on a space or an opening.
        // Changed by the widening (geometry): wall:r1:south (x 4..7 -> 4..7.5), wall:r1:east (on x = 7 -> 7.5) and
        // wall:r1:north (x 7..4 -> 7.5..4) = 3, and space:r1 (clear width 2.8 -> 3.3) = 4. Dependents of a changed element:
        // space:r1 (already counted, bounded by the three walls) and opening:w1 (hosted by wall:r1:north) = 5. w1's own
        // geometry does not change: a room-side offset is measured from the room's west edge (x = 4, fixed), and the
        // opening stores world endpoints (x 5.8 -> 4.8 at y = 3), so w1 is dirty only as a dependent of its moved host
        // wall (P3-100, pinned below). Unchanged and not dependent on a changed element: level:l0,
        // wall:r0:south, wall:r0:west, wall:r0:north, the shared wall:r0|r1 (x = 4, y 0..3), space:r0 (bounded only by
        // r0's walls and the shared one), opening:d0 (hosted by the shared wall), opening:w0 (hosted by wall:r0:south).
        const int WidenedR1Closure = 5;
        {
            var widened = Intent(3.5, 1.0);
            var widenedPath = Fixture("hand-counted-widened-r1.intent.json", IntentJson.Serialize(widened));
            var set = IntentEdits.FromStored(head, widened);
            var library = IncrementalDiff.Diff(head, set.Edits, createOrder: IncrementalDiff.OrderOf(set.After));
            var expectedDirty = new[] { "wall:r1:south", "wall:r1:east", "wall:r1:north", "space:r1", "opening:w1" }
                .Select(key => IntentCompiler.Id(ProjectId, key)).OrderBy(id => id).ToArray();
            Check(library.Plan.DirtyIds.Length == WidenedR1Closure, "hand-counted: the library's dirty closure for widening r1 is the literal " + WidenedR1Closure, I(library.Plan.DirtyIds.Length));
            Check(library.Plan.DirtyIds.OrderBy(id => id).SequenceEqual(expectedDirty), "hand-counted: the library's dirty ids for widening r1 are the five hand-listed elements",
                string.Join(", ", library.Plan.DirtyIds));
            // P3-100: w1's geometry does not change (the comment above says so; the comment is pinned in section 5), so it
            // is in the closure only as a dependent of wall:r1:north.
            var w1Id = IntentCompiler.Id(ProjectId, "opening:w1");
            var w1Before = head.Elements.Single(e => e.Id == w1Id).GeometryMetres;
            var w1After = library.After.Elements.Single(e => e.Id == w1Id).GeometryMetres;
            Check(w1Before.SequenceEqual(w1After) && w1Before.Length >= 4 && w1Before.Take(4).Zip(new[] { 5.8, 3, 4.8, 3 }).All(pair => Math.Abs(pair.First - pair.Second) < 1e-9),
                "hand-counted: widening r1 leaves opening:w1's geometry unchanged (world x 5.8 -> 4.8 at y = 3; P3-100)",
                string.Join(",", w1Before.Select(v => v.ToString("R", CultureInfo.InvariantCulture))) + " -> " + string.Join(",", w1After.Select(v => v.ToString("R", CultureInfo.InvariantCulture))));

            var baselineStore = NewStore();
            var baseline = Cli("apply-intent", "--store", baselineStore, "--intent", widenedPath);
            Check(baseline.Exit == 0 && baseline.Raw.StartsWith("{\"status\":\"succeeded\"", StringComparison.Ordinal) && baseline.Err.Length == 0,
                "hand-counted: without the flag widening r1 succeeds", R(baseline));
            var baselineHead = JsonSerializer.Serialize(new ProjectStore(baselineStore).Read());

            var atBound = NewStore();
            var accepted = Cli("apply-intent", "--store", atBound, "--intent", widenedPath, "--max-affected", I(WidenedR1Closure));
            Check(accepted.Exit == baseline.Exit && accepted.Raw == baseline.Raw && accepted.Err == baseline.Err,
                "hand-counted: --max-affected " + WidenedR1Closure + " (= the literal closure) prints the bytes printed without the flag", R(accepted));
            Check(JsonSerializer.Serialize(new ProjectStore(atBound).Read()) == baselineHead,
                "hand-counted: --max-affected " + WidenedR1Closure + " commits the head committed without the flag");

            var belowBound = NewStore();
            var before = Snapshot(belowBound);
            var refusedRun = Cli("apply-intent", "--store", belowBound, "--intent", widenedPath, "--max-affected", I(WidenedR1Closure - 1));
            Check(refusedRun.Exit == 1 && refusedRun.Raw == Failed("edit_bound_exceeded") + nl && refusedRun.Err.Length == 0,
                "hand-counted: --max-affected " + (WidenedR1Closure - 1) + " (= the literal closure - 1) is edit_bound_exceeded", R(refusedRun));
            Check(Same(before, Snapshot(belowBound)) && new ProjectStore(belowBound).Read().Revision == head.Revision,
                "hand-counted: --max-affected " + (WidenedR1Closure - 1) + " writes nothing to the store");

            // P3-100: the n = 4 refusal in two more flag placements (flag first; with --expected-revision), and n = 3.
            var belowPlacements = new (string Value, Func<string, string[]> Args, string Shown)[]
            {
                (I(WidenedR1Closure - 1), s => new[] { "--max-affected", I(WidenedR1Closure - 1), "--store", s, "--intent", widenedPath }, "flag first"),
                (I(WidenedR1Closure - 1), s => new[] { "--expected-revision", headRevision, "--store", s, "--max-affected", I(WidenedR1Closure - 1), "--intent", widenedPath }, "with --expected-revision"),
                (I(WidenedR1Closure - 2), s => new[] { "--store", s, "--intent", widenedPath, "--max-affected", I(WidenedR1Closure - 2) }, "flag last"),
            };
            foreach (var (value, args, shown) in belowPlacements)
            {
                var store = NewStore();
                var snapshot = Snapshot(store);
                var r = Cli("apply-intent", args(store));
                var label = "hand-counted: --max-affected " + value + " (" + shown + ", < the literal closure " + WidenedR1Closure + ")";
                Check(r.Exit == 1 && r.Raw == Failed("edit_bound_exceeded") + nl && r.Err.Length == 0, label + " is edit_bound_exceeded (P3-100)", R(r));
                Check(Same(snapshot, Snapshot(store)) && new ProjectStore(store).Read().Revision == head.Revision, label + " writes nothing to the store (P3-100)");
            }

            // P3-101: the rest of the value range on the same literal closure. n = 1 and n = 2 are refused like n = 4 (flag
            // last); n = 6 and int.MaxValue are accepted with the no-flag bytes, head and file names; 2147483648 overflows
            // int32, so ApplyEditsCommand.TryParse (int.TryParse, NumberStyles.None) fails and the run is apply_intent_usage
            // before any read, also with a missing store.
            var baselineFiles = Snapshot(baselineStore).Keys.ToArray();
            foreach (var value in new[] { 1, 2 })
            {
                var store = NewStore();
                var snapshot = Snapshot(store);
                var r = Cli("apply-intent", "--store", store, "--intent", widenedPath, "--max-affected", I(value));
                var label = "hand-counted: --max-affected " + I(value) + " (flag last, < the literal closure " + WidenedR1Closure + ")";
                Check(r.Exit == 1 && r.Raw == Failed("edit_bound_exceeded") + nl && r.Err.Length == 0, label + " is edit_bound_exceeded (P3-101)", R(r));
                Check(Same(snapshot, Snapshot(store)) && new ProjectStore(store).Read().Revision == head.Revision, label + " writes nothing to the store (P3-101)");
            }
            foreach (var value in new[] { I(WidenedR1Closure + 1), I(int.MaxValue) })
            {
                var store = NewStore();
                var r = Cli("apply-intent", "--store", store, "--intent", widenedPath, "--max-affected", value);
                var label = "hand-counted: --max-affected " + value + " (> the literal closure " + WidenedR1Closure + ")";
                Check(r.Exit == baseline.Exit && r.Raw == baseline.Raw && r.Err == baseline.Err, label + " prints the bytes printed without the flag (P3-101)", R(r));
                Check(JsonSerializer.Serialize(new ProjectStore(store).Read()) == baselineHead && Snapshot(store).Keys.SequenceEqual(baselineFiles),
                    label + " commits the head and files committed without the flag (P3-101)");
            }
            {
                const string Overflow = "2147483648";
                Check(!int.TryParse(Overflow, NumberStyles.None, CultureInfo.InvariantCulture, out _) && long.Parse(Overflow, CultureInfo.InvariantCulture) == (long)int.MaxValue + 1,
                    "hand-counted: 2147483648 is int.MaxValue + 1 and does not parse as int32 (P3-101)");
                var store = NewStore();
                var snapshot = Snapshot(store);
                var r = Cli("apply-intent", "--store", store, "--intent", widenedPath, "--max-affected", Overflow);
                Check(r.Exit == 1 && r.Raw == Failed("apply_intent_usage") + nl && r.Err.Length == 0,
                    "hand-counted: --max-affected 2147483648 (int32 overflow) is the whole line apply_intent_usage (P3-101)", R(r));
                Check(Same(snapshot, Snapshot(store)) && new ProjectStore(store).Read().Revision == head.Revision,
                    "hand-counted: --max-affected 2147483648 writes nothing to the store (P3-101)");
                var beforeRead = Cli("apply-intent", "--store", missing, "--intent", missing, "--max-affected", Overflow);
                Check(beforeRead.Exit == 1 && beforeRead.Raw == Failed("apply_intent_usage") + nl && beforeRead.Err.Length == 0,
                    "hand-counted: --max-affected 2147483648 is apply_intent_usage before any read (missing store and intent; P3-101)", R(beforeRead));
            }

            // P3-102: the P3-101 values with the flag first and in the middle. Each run is compared with a flag-last run of
            // the same value on its own fresh store: the same stdout, stderr and exit, and the same store file names and
            // bytes. A refused run's store files are compared exactly (names, bytes and mtimes): fresh stores are
            // byte-identical (ProjectStore.Initialize of one project) with every mtime set to freshStamp by NewStore, so a
            // refused run's store equals the untouched flag-last one. A committed run's bytes are compared with the per-run
            // random idempotency key "apply-intent:<rev>:<guid, format N>" replaced, the only per-run byte difference; its
            // mtimes are wall-clock write times, not equal between two runs, so they are not compared for equality
            // (Keyless drops them). P3-103 compares them instead as: every file of a committed store either was in the fresh
            // store and still has freshStamp (not written by the run), or has an mtime within that run's wall-clock window
            // (start - 2 s .. end + 2 s; written by it), and the set of freshStamp files is the same with the flag first, in
            // the middle and last (and does not hold project.json, which every commit rewrites). 2147483648 is the whole line
            // apply_intent_usage in every placement, also with a missing store and intent (before any read).
            static SortedDictionary<string, (byte[] Bytes, DateTime Time)> Keyless(SortedDictionary<string, (byte[] Bytes, DateTime Time)> files)
            {
                var result = new SortedDictionary<string, (byte[] Bytes, DateTime Time)>(StringComparer.Ordinal);
                foreach (var (name, file) in files)
                    result[name] = (Encoding.UTF8.GetBytes(System.Text.RegularExpressions.Regex.Replace(Encoding.UTF8.GetString(file.Bytes), "apply-intent:[0-9]+:[0-9a-f]{32}", "apply-intent:<key>")), default);
                return result;
            }
            // P3-103: null when a file's mtime is neither freshStamp on a file of the fresh store nor within [start - 2 s,
            // end + 2 s]; otherwise the names still at freshStamp.
            string[]? Untouched(SortedDictionary<string, (byte[] Bytes, DateTime Time)> fresh, SortedDictionary<string, (byte[] Bytes, DateTime Time)> after, DateTime start, DateTime end)
            {
                var slack = TimeSpan.FromSeconds(2);
                if (!after.All(kv => (fresh.ContainsKey(kv.Key) && kv.Value.Time == freshStamp) || (kv.Value.Time >= start - slack && kv.Value.Time <= end + slack))) return null;
                return after.Where(kv => kv.Value.Time == freshStamp).Select(kv => kv.Key).ToArray();
            }
            static string Times(SortedDictionary<string, (byte[] Bytes, DateTime Time)> files) =>
                string.Join(", ", files.Select(kv => kv.Key + " " + kv.Value.Time.ToString("O", CultureInfo.InvariantCulture)));
            var placed = new (string Shown, Func<string, string, string[]> Args)[]
            {
                ("flag first", (s, v) => new[] { "--max-affected", v, "--store", s, "--intent", widenedPath }),
                ("flag in the middle", (s, v) => new[] { "--store", s, "--max-affected", v, "--intent", widenedPath }),
            };
            foreach (var (value, refuses) in new[] { (I(1), true), (I(2), true), (I(WidenedR1Closure + 1), false), (I(int.MaxValue), false), ("2147483648", true) })
            {
                var lastStore = NewStore();
                var lastBefore = Snapshot(lastStore);
                var lastStart = DateTime.UtcNow;
                var last = Cli("apply-intent", "--store", lastStore, "--intent", widenedPath, "--max-affected", value);
                var lastEnd = DateTime.UtcNow;
                var lastAfter = Snapshot(lastStore);
                var lastUntouched = refuses ? null : Untouched(lastBefore, lastAfter, lastStart, lastEnd);
                if (!refuses)
                    Check(lastUntouched is not null && lastUntouched.Length > 0 && !lastUntouched.Contains("project.json") && lastBefore.Values.All(f => f.Time == freshStamp),
                        "hand-counted: --max-affected " + value + " (flag last) keeps freshStamp on at least one file it does not write and writes the others during the run (P3-103)",
                        Times(lastBefore) + " -> " + Times(lastAfter) + " (run " + lastStart.ToString("O", CultureInfo.InvariantCulture) + " .. " + lastEnd.ToString("O", CultureInfo.InvariantCulture) + ")");
                var lastHead = JsonSerializer.Serialize(new ProjectStore(lastStore).Read());
                var expectedLast = value == "2147483648" ? (1, Failed("apply_intent_usage") + nl) : refuses ? (1, Failed("edit_bound_exceeded") + nl) : (baseline.Exit, baseline.Raw);
                Check(last.Exit == expectedLast.Item1 && last.Raw == expectedLast.Item2 && last.Err.Length == 0 && (!refuses || Same(lastBefore, lastAfter)),
                    "hand-counted: --max-affected " + value + " (flag last) is the P3-101 result (P3-102)", R(last));
                foreach (var (shown, args) in placed)
                {
                    var store = NewStore();
                    var fresh = Snapshot(store);
                    var start = DateTime.UtcNow;
                    var r = Cli("apply-intent", args(store, value));
                    var end = DateTime.UtcNow;
                    var after = Snapshot(store);
                    var label = "hand-counted: --max-affected " + value + " (" + shown + ")";
                    Check(r.Exit == last.Exit && r.Raw == last.Raw && r.Err == last.Err, label + " prints the stdout, stderr and exit of the flag-last run (P3-102)", R(r) + " vs " + R(last));
                    Check(refuses ? Same(after, lastAfter) : Keyless(after).Keys.SequenceEqual(Keyless(lastAfter).Keys) && Keyless(after).All(kv => kv.Value.Bytes.AsSpan().SequenceEqual(Keyless(lastAfter)[kv.Key].Bytes)),
                        label + " leaves the store files of the flag-last run (P3-102)", string.Join(", ", after.Keys) + " vs " + string.Join(", ", lastAfter.Keys)
                        + "; differing: " + string.Join(", ", Keyless(after).Where(kv => !Keyless(lastAfter).TryGetValue(kv.Key, out var other) || !kv.Value.Bytes.AsSpan().SequenceEqual(other.Bytes)).Select(kv => kv.Key)));
                    Check(JsonSerializer.Serialize(new ProjectStore(store).Read()) == lastHead, label + " leaves the head of the flag-last run (P3-102)");
                    if (!refuses)
                    {
                        var untouched = Untouched(fresh, after, start, end);
                        Check(untouched is not null && lastUntouched is not null && untouched.SequenceEqual(lastUntouched),
                            label + " keeps freshStamp on the same store files as the flag-last run and writes the others during the run (P3-103)",
                            Times(after) + " (run " + start.ToString("O", CultureInfo.InvariantCulture) + " .. " + end.ToString("O", CultureInfo.InvariantCulture) + ") vs flag last " + Times(lastAfter));
                    }
                }
            }
            foreach (var (shown, args) in placed)
            {
                var r = Cli("apply-intent", args(missing, "2147483648").Select(x => x == widenedPath ? missing : x).ToArray());
                Check(r.Exit == 1 && r.Raw == Failed("apply_intent_usage") + nl && r.Err.Length == 0,
                    "hand-counted: --max-affected 2147483648 (" + shown + ") is apply_intent_usage before any read (missing store and intent; P3-102)", R(r));
            }
        }

        var cases = new (string Name, LayoutIntent Intent, bool Moves)[]
        {
            ("unchanged", baseIntent, false),
            ("moved window", Intent(3, 1.6), true),
            ("widened room", Intent(3.5, 1.0), true),
        };
        foreach (var (name, intent, moves) in cases)
        {
            var intentPath = Fixture(name.Replace(' ', '-') + ".intent.json", IntentJson.Serialize(intent));
            var set = IntentEdits.FromStored(head, intent);
            var library = IncrementalDiff.Diff(head, set.Edits, createOrder: IncrementalDiff.OrderOf(set.After));
            var closure = library.Plan.DirtyIds.Length;
            Check(moves ? closure > 0 : closure == 0 && set.Edits.Length == 0, "fixture: the library's dirty closure is " + (moves ? "positive" : "0") + " (" + name + ")", I(closure));
            if (closure > 0)
            {
                string libraryCode;
                try { IncrementalDiff.Diff(head, set.Edits, closure - 1, IncrementalDiff.OrderOf(set.After)); libraryCode = "succeeded"; }
                catch (ArgumentException error) { libraryCode = error.Message; }
                Check(libraryCode == "edit_bound_exceeded", "fixture: the library refuses maxAffected " + (closure - 1) + " as edit_bound_exceeded (" + name + ")", libraryCode);
            }
            string Shown(string[] args, string store) => string.Join(" ", args.Select(x => x == store ? "<s>" : x == intentPath ? "<i>" : x));

            // 2. Without the flag: the P3-11 success line on a fresh store.
            var baselineStore = NewStore();
            var baseline = Cli("apply-intent", "--store", baselineStore, "--intent", intentPath);
            var expectedLine = JsonSerializer.Serialize(new { status = "succeeded", scope = "intended_state_only", native_verification = "unverified", revision = head.Revision + 1, plan = library.Plan });
            Check(baseline.Exit == 0 && baseline.Raw == expectedLine + nl && baseline.Err.Length == 0, "without the flag stdout is the success line carrying the library plan (" + name + ")", R(baseline));
            var baselineHead = JsonSerializer.Serialize(new ProjectStore(baselineStore).Read());
            Check(baselineHead == JsonSerializer.Serialize(library.After with { Revision = head.Revision + 1 }), "without the flag the store head is the library's After at head + 1 (" + name + ")", baselineHead);
            var baselineFiles = Snapshot(baselineStore).Keys.ToArray();

            string[][] Placements(string store, string value) => new[]
            {
                new[] { "--store", store, "--intent", intentPath, "--max-affected", value },
                new[] { "--max-affected", value, "--store", store, "--intent", intentPath },
                new[] { "--intent", intentPath, "--max-affected", value, "--store", store },
                new[] { "--store", store, "--max-affected", value, "--intent", intentPath, "--expected-revision", headRevision },
                new[] { "--expected-revision", headRevision, "--intent", intentPath, "--store", store, "--max-affected", value },
            };
            var accepted = new[] { I(closure), I(closure + 1), "000" + I(closure), I(int.MaxValue) };
            foreach (var value in accepted)
                for (var p = 0; p < 5; p++)
                {
                    var store = NewStore();
                    var args = Placements(store, value)[p];
                    var r = Cli("apply-intent", args);
                    var label = "--max-affected " + value + " >= closure " + closure + " (" + name + ", " + Shown(args, store) + ")";
                    Check(r.Exit == baseline.Exit && r.Raw == baseline.Raw && r.Err == baseline.Err, label + " prints the bytes printed without the flag", R(r));
                    Check(JsonSerializer.Serialize(new ProjectStore(store).Read()) == baselineHead && Snapshot(store).Keys.SequenceEqual(baselineFiles), label + " commits the head and files committed without the flag");
                }

            // 3. Below the closure: edit_bound_exceeded, nothing written.
            var refused = new List<string>();
            if (closure > 0) { refused.Add(I(closure - 1)); refused.Add("0"); }
            var refusedStore = NewStore();
            foreach (var value in refused.Distinct())
                foreach (var args in Placements(refusedStore, value))
                {
                    var before = Snapshot(refusedStore);
                    var r = Cli("apply-intent", args);
                    var label = "--max-affected " + value + " < closure " + closure + " (" + name + ", " + Shown(args, refusedStore) + ")";
                    Check(r.Exit == 1 && r.Raw == Failed("edit_bound_exceeded") + nl && r.Err.Length == 0, label + " is edit_bound_exceeded", R(r));
                    Check(Same(before, Snapshot(refusedStore)) && new ProjectStore(refusedStore).Read().Revision == head.Revision, label + " writes nothing to the store");
                }
            if (closure > 0)
            {
                var before = Snapshot(refusedStore);
                var stale = Cli("apply-intent", "--store", refusedStore, "--intent", intentPath, "--expected-revision", I(head.Revision + 1), "--max-affected", "0");
                Check(stale.Exit == 1 && stale.Raw == Failed("apply_intent_stale_head") + nl && Same(before, Snapshot(refusedStore)), "a stale --expected-revision wins over the bound (" + name + ")", R(stale));
            }

            // diff-intent without the flag still prints the library plan; with it, diff_intent_usage.
            var diff = Cli("diff-intent", "--project", headPath, "--intent", intentPath);
            Check(diff.Exit == 0 && diff.Raw == JsonSerializer.Serialize(library.Plan) + nl && diff.Err.Length == 0, "diff-intent without the flag prints the library plan (" + name + ")", R(diff));
        }

        // 4. Usage.
        var usageStore = NewStore();
        var anyIntent = Fixture("usage.intent.json", IntentJson.Serialize(cases[1].Intent));
        var usageBefore = Snapshot(usageStore);
        var badValues = new[] { "", "-1", "+1", " 1", "1 ", "1.0", "1,0", "1e3", "0x10", "abc", "\u0663", "\uFF11", "2147483648", "99999999999999999999", "-0", "--store", "--max-affected" };
        foreach (var value in badValues)
        {
            var r = Cli("apply-intent", "--store", usageStore, "--intent", anyIntent, "--max-affected", value);
            Check(r.Exit == 1 && r.Raw == Failed("apply_intent_usage") + nl && r.Err.Length == 0, "value [" + value + "] is apply_intent_usage", R(r));
        }
        var badShapes = new (string Name, string[] Args)[]
        {
            ("missing value at the end", new[] { "--store", usageStore, "--intent", anyIntent, "--max-affected" }),
            ("missing value in the middle", new[] { "--store", usageStore, "--max-affected", "--intent", anyIntent }),
            ("missing value with --expected-revision", new[] { "--store", usageStore, "--intent", anyIntent, "--expected-revision", "0", "--max-affected" }),
            ("repeated", new[] { "--store", usageStore, "--intent", anyIntent, "--max-affected", "5", "--max-affected", "5" }),
            ("repeated, differing", new[] { "--max-affected", "5", "--store", usageStore, "--max-affected", "6", "--intent", anyIntent }),
            ("repeated with --expected-revision", new[] { "--store", usageStore, "--intent", anyIntent, "--max-affected", "5", "--expected-revision", "0", "--max-affected", "5" }),
            ("mis-cased flag", new[] { "--store", usageStore, "--intent", anyIntent, "--Max-Affected", "5" }),
            ("upper-cased flag", new[] { "--store", usageStore, "--intent", anyIntent, "--MAX-AFFECTED", "5" }),
            ("single-dash flag", new[] { "--store", usageStore, "--intent", anyIntent, "-max-affected", "5" }),
            ("--edits instead of --intent", new[] { "--store", usageStore, "--edits", anyIntent, "--max-affected", "5" }),
            ("flag without store", new[] { "--intent", anyIntent, "--max-affected", "5" }),
            ("flag alone", new[] { "--max-affected", "5" }),
            ("extra token", new[] { "--store", usageStore, "--intent", anyIntent, "--max-affected", "5", "extra" }),
            ("extra token with --expected-revision", new[] { "--store", usageStore, "--intent", anyIntent, "--max-affected", "5", "--expected-revision", "0", "extra" }),
            ("extra pair after all three", new[] { "--store", usageStore, "--intent", anyIntent, "--max-affected", "5", "--expected-revision", "0", "--x", "1" }),
            ("bad value wins over a missing store", new[] { "--store", missing, "--intent", missing, "--max-affected", "-1" }),
            ("repeat wins over a missing store", new[] { "--store", missing, "--intent", missing, "--max-affected", "1", "--max-affected", "1" }),
        };
        foreach (var (name, args) in badShapes)
        {
            var r = Cli("apply-intent", args);
            Check(r.Exit == 1 && r.Raw == Failed("apply_intent_usage") + nl && r.Err.Length == 0, name + " is apply_intent_usage", R(r));
        }
        Check(Same(usageBefore, Snapshot(usageStore)) && new ProjectStore(usageStore).Read().Revision == head.Revision, "no usage refusal writes to the store");
        var notFound = Cli("apply-intent", "--store", missing, "--intent", anyIntent, "--max-affected", "5");
        Check(notFound.Exit == 1 && notFound.Raw == Failed("input_not_found") + nl, "a valid --max-affected with a missing store is still input_not_found", R(notFound));
        foreach (var args in new[] { new[] { "--project", headPath, "--intent", anyIntent, "--max-affected", "5" }, new[] { "--max-affected", "5", "--project", headPath, "--intent", anyIntent } })
        {
            var r = Cli("diff-intent", args);
            Check(r.Exit == 1 && r.Raw == Failed("diff_intent_usage") + nl && r.Err.Length == 0, "diff-intent does not take --max-affected (diff_intent_usage, " + string.Join(" ", args.Select(x => x == headPath ? "<p>" : x == anyIntent ? "<i>" : x)) + ")", R(r));
        }
        Check(Directory.GetFileSystemEntries(cwd).Length == 0, "nothing is written to the working directory", string.Join(", ", Directory.GetFileSystemEntries(cwd)));

        // 5. Static.
        Check(Bim.Cli.ApplyIntentCommand.Usage == "usage: apply-intent --store store-directory --intent after.json [--expected-revision n] [--max-affected n]", "ApplyIntentCommand.Usage names [--max-affected n]", Bim.Cli.ApplyIntentCommand.Usage);
        var program = File.ReadAllText(Path.Combine(root, "interfaces", "cli", "Program.cs"));
        Check(program.Contains("| apply-intent --store store-directory --intent after.json [--expected-revision n] [--max-affected n] | diff-intent --project project.json --intent after.json |", StringComparison.Ordinal),
            "the default usage lists apply-intent with [--max-affected n] and diff-intent without it");
        var command = File.ReadAllText(Path.Combine(root, "interfaces", "cli", "ApplyIntentCommand.cs"));
        var parse = "ApplyEditsCommand.TryParse(args, \"--intent\", true, out var storePath, out var intentPath, out var expectedRevision, out var maxAffected)";
        var staleCheck = "expected != head.Revision";
        var build = "IntentPlan.Build(head, intent, Verb, IntentRefused, maxAffected)";
        var commit = "ApplyEditsCommand.Commit(storePath, result, Verb)";
        var order = new[] { parse, staleCheck, build, commit }.Select(step => (Step: step, At: command.IndexOf(step, StringComparison.Ordinal))).ToArray();
        Check(order.All(o => o.At >= 0) && order.Zip(order.Skip(1)).All(pair => pair.First.At < pair.Second.At),
            "apply-intent parses the bound with apply-edits' parser, then checks the revision, then builds the plan with the bound, then commits",
            string.Join("; ", order.Select(o => o.Step + " at " + o.At)));
        var applyEdits = File.ReadAllText(Path.Combine(root, "interfaces", "cli", "ApplyEditsCommand.cs"));
        Check(applyEdits.Contains("NumberStyles.None, CultureInfo.InvariantCulture, out maxAffected", StringComparison.Ordinal), "the value is parsed as NumberStyles.None in the invariant culture");
        var helper = File.ReadAllText(Path.Combine(root, "interfaces", "cli", "IntentPlan.cs"));
        Check(helper.Contains("IncrementalDiff.Diff(head, set.Edits, maxAffected, createOrder: IncrementalDiff.OrderOf(set.After))", StringComparison.Ordinal)
            && helper.Contains("Build(head, intent, verb, refusedCode, int.MaxValue)", StringComparison.Ordinal),
            "IntentPlan.Build passes the bound to IncrementalDiff.Diff and its four-argument form passes int.MaxValue");
        var self = File.ReadAllText(Path.Combine(root, "tests", "cli", "ApplyIntentMaxAffectedTests.cs"));
        Check(self.Contains("// geometry does not change: a room-side offset is measured from the room's west edge (x = 4, fixed)", StringComparison.Ordinal)
            && !self.Contains("may or may " + "not change", StringComparison.Ordinal) && !self.Contains("// or may " + "not change", StringComparison.Ordinal),
            "the hand-counted comment states that opening:w1's geometry does not change (P3-100)");
        var diffIntent = File.ReadAllText(Path.Combine(root, "interfaces", "cli", "DiffIntentCommand.cs"));
        Check(diffIntent.Contains("IntentPlan.Build(head, intent, Verb, IntentRefused)", StringComparison.Ordinal) && !diffIntent.Contains("max-affected", StringComparison.Ordinal),
            "diff-intent (and the MCP diff_intent tool running it) still calls the unbounded IntentPlan.Build");
    }
}
