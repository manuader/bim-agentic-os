using Bim.Core;
using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
// P2-14 / P2-16 drift loop end to end on the fake add-in: real processes only. A fake add-in pipe
// (tests/integration/fake-revit-command-pipe.ps1, the headless stand-in the catalogue session test uses) answers the real
// Release CLI (interfaces/cli/bin/Release/net8.0/Bim.Cli.dll), and the chain
//   revit-command query.snapshot -> mirror-drift -> mirror-drift-select -> mirror-drift-adopt -> revit-command query.snapshot
//   -> mirror-drift
// runs over files exactly as an operator would. Two scenarios, each run twice:
// P2-14 (no journal, update adopt only). Oracles:
//   1. Baseline: walls created through the CLI, a Core store seeded with the CLI init verb from that first snapshot (own
//      Core ids, a map Core id -> UniqueId) and mirror-drift reports no drift (the fixture is consistent).
//   2. An external edit (element.move of one wall through the CLI) is reported as one changed finding with an adopt
//      proposal; mirror-drift-select with {adopt} writes one BIM-IR operation; mirror-drift-adopt commits revision 2.
//   3. The store head is the adopted state: the moved wall's Core element has the Revit geometry, every other element
//      is untouched; a replay prints replayed; the pre-adopt mirror is refused stale.
//   4. A fresh query.snapshot (same readback as before the adopt) against the mirror at the new revision reports no drift
//      for the adopted element (no drift at all).
//   5. The fake add-in serves exactly the nine expected requests (operation ids in order, one journal.read wire line)
//      and exits 0 by itself. Its journal.read without the external-edit option is the pre-P2-18 reply: no entries,
//      sequences 0 (after_sequence ignored), every CLI write counted in skipped_add_in.
//   6. Deterministic: a second complete run (new fake add-in, new store) produces byte-identical snapshot readbacks,
//      files and outputs.
// P2-16 / P2-18 (journal; update, create and delete adopts). The mirror request carries the journal.read reply the fake
// add-in answers through its pipe (peek, complete, attached) naming the external edits; options.journal_after_sequence
// is the commit point. The fake is started with -ExternalEdits naming the three edit operation ids, so it records them
// as external journal entries (as Revit's DocumentChanged would for edits made in Revit) instead of add-in writes.
// Oracles:
//   1. Baseline as above, with an empty journal: no drift.
//   2. Three external edits through the CLI (element.move of wall B, wall.create of wall C, element.delete of wall A) are
//      reported as exactly three findings, each external_edit with its journal evidence: B changed (journal:1:external),
//      C extra (journal:2:external), A missing (journal:3:external:deleted_id_match); evidence complete; every proposal
//      recommends adopt (update, create, delete). Core's MirrorDrift.ParseJournal reads the fake's reply as three
//      external entries, and the reply equals, member for member with the snapshot diff included (P2-20), the production
//      serializer (RevitJournalQuery.RawRead over a Core MirrorJournal holding the same changes). Negative: the same
//      edits with the fake's reply after sequence 3 (no entries) give B and A unknown and C out of scope (no
//      external_edit); the P2-14 run (no journal) asserts its finding unknown.
//   3. mirror-drift-select {adopt x3} writes three operations, one map add (C) and one map removal (A); mirror-drift-adopt
//      commits revision 2: B at the Revit geometry, C created under its snapshot id (Revit geometry, Level 1 dependency,
//      adopt provenance), A gone, the levels untouched; replay prints replayed; the revision-1 mirror is refused stale.
//   4. A fresh query.snapshot against the mirror at revision 2 (map updated from the selection's map_adds/map_removals,
//      and a fresh peek reply after sequence 3 with no entries) reports no drift at all, evidence complete, no notes.
//   5. The fake's journal.read pages (max_entries, has_more, next_after_sequence), moves its baseline only without peek
//      (baseline_sequence, baseline_existed) and refuses an after_sequence past its last sequence like JournalRecorder.
//   6. The fake add-in serves exactly the expected requests (journal.read wire lines included) and exits 0; two runs are
//      byte-identical (journal replies included).
// The CLI has no journal verb: the test sends the journal.read wire line ({"DocumentPath","Operation","Journal"}) to the
// fake's pipe itself. The deletion entry carries the element id Revit's UniqueId convention puts in the hex suffix.
// Bounded: 5 minutes per run, 60 s per process, the fake add-in gives up after the run budget. Needs pwsh (BIM_PWSH, set by
// scripts/verify.ps1, else pwsh on PATH; a bare local run without pwsh skips, verify.ps1 and CI fail) and the built
// CLI (scripts/verify.ps1 builds interfaces/cli before this project). No Revit is involved: a
// passing run is unit-tested evidence only.
// P2-57/P2-58: in the write-progress per-OS gate, CliReachedBreak decides whether the CLI process reached the fake's
// break on every OS (Linux and Windows too, not only macOS) and fails closed: a CLI read as not reached, or an
// over-count of broken-after lines, hands the gate one line fewer, so its two-lines check goes red, never green.
static class MirrorDriftLoopChecks
{
    const string DocumentUid = "5e1f0a2b-3c4d-4e5f-8a9b-0c1d2e3f4a5b-0000e2e1";
    const string WallType = "Generic - 200mm";
    static readonly Guid ProjectId = Guid.Parse("a0000000-0000-4000-8000-0000000000e2");
    static readonly UTF8Encoding Utf8 = new(false);

    static Action<bool, string, string> check = (_, _, _) => { };
    static void Check(bool condition, string name, string detail = "") => check(condition, "drift-loop: " + name, detail);
    static readonly List<string> Temporary = new();

    // P2-33: writeProgressOnly runs only the per-OS write-progress section (the macOS CI step; Program.cs --write-progress-only).
    public static void Run(Action<bool, string, string> checker, bool writeProgressOnly = false)
    {
        check = checker;
        try { Checks(writeProgressOnly); }
        catch (Exception error) { Check(false, "oracle threw", error.GetType().Name + ": " + error.Message); }
        finally { foreach (var directory in Temporary) try { Directory.Delete(directory, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "global.json"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repository root with global.json not found");
    }

    // What one complete run leaves behind, compared byte for byte between two runs.
    sealed record Loop(string Snapshot0, string Snapshot1, string Drift1, string Selection, string Adopt, string ProjectJson, string Snapshot2, string Drift2, string Journal = "");

    // The fake add-in serves exactly these requests, in this order, and then exits by itself.
    const string JournalWire = "journal.read";
    static readonly string[] ExpectedRequests = { "p2-14-levels", "p2-14-wall-types", "p2-14-wall-a", "p2-14-wall-b", "p2-14-snapshot-0", "p2-14-move-b", "p2-14-snapshot-1", JournalWire, "p2-14-snapshot-2" };
    // The three operations the fake add-in records as external edits (its -ExternalEdits option).
    static readonly string[] ExternalEdits = { "p2-16-move-b", "p2-16-wall-c", "p2-16-delete-a" };
    static readonly string[] JournalRequests = { "p2-16-levels", "p2-16-wall-types", "p2-16-wall-a", "p2-16-wall-b", "p2-16-snapshot-0", JournalWire, "p2-16-move-b", "p2-16-wall-c", "p2-16-delete-a",
        "p2-16-snapshot-1", JournalWire, JournalWire, "p2-16-snapshot-2", JournalWire, JournalWire, JournalWire, JournalWire, JournalWire, JournalWire, JournalWire };
    // Bounds: the whole run, each CLI or pwsh process, and the fake add-in's own lifetime.
    static readonly TimeSpan RunBudget = TimeSpan.FromMinutes(5);
    const int CallTimeoutMs = 60000;
    static readonly int FakeTimeoutSeconds = (int)RunBudget.TotalSeconds;

    static void Checks(bool writeProgressOnly)
    {
        var root = FindRoot();
        var cliDll = Path.Combine(root, "interfaces", "cli", "bin", "Release", "net8.0", "Bim.Cli.dll");
        if (!File.Exists(cliDll)) { Check(false, "CLI binary present (build interfaces/cli --configuration Release first, as scripts/verify.ps1 does)", cliDll); return; }
        var dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } host ? host : "dotnet";
        // scripts/verify.ps1 sets BIM_PWSH to the pwsh running it; otherwise pwsh on PATH.
        var configured = Environment.GetEnvironmentVariable("BIM_PWSH") is { Length: > 0 } configuredPwsh ? configuredPwsh : null;
        var pwsh = configured ?? "pwsh";
        if (!PwshAvailable(pwsh, out var why))
        {
            // Under verify.ps1 (BIM_PWSH set) and on every CI runner the loop must run; only a bare local run may skip.
            if (configured is not null || Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true") Check(false, "pwsh runnable (" + pwsh + ")", why);
            else Console.WriteLine("SKIP drift-loop: pwsh not found (" + why + ")");
            return;
        }
        // The document must sit under the repository's .bim/native-runs (the CLI's default enabled root) for writes; both
        // runs of a scenario name the same document path (it is in every restore envelope), one after the other.
        var runDirectory = Path.Combine(root, ".bim", "native-runs", "mirror-drift-loop-" + Guid.NewGuid().ToString("N"));
        Temporary.Add(runDirectory);
        if (writeProgressOnly) { RunWriteProgressPerOsLoop(root, dotnet, pwsh, cliDll, runDirectory); return; }
        var first = RunLoop(root, dotnet, pwsh, cliDll, runDirectory, 1, report: true);
        var second = RunLoop(root, dotnet, pwsh, cliDll, runDirectory, 2, report: false);
        Same(first, second, "");
        var journalFirst = RunJournalLoop(root, dotnet, pwsh, cliDll, runDirectory, 1, report: true);
        var journalSecond = RunJournalLoop(root, dotnet, pwsh, cliDll, runDirectory, 2, report: false);
        Same(journalFirst, journalSecond, "journal: ");
        FakeOptionChecks(root, pwsh);
        FakeDiffChecks(root, pwsh);
        FakeBaselineChecks(root, pwsh);
        FakeFailureChecks(root, pwsh);
        FakeRetentionChecks(root, pwsh);
        RunFailureLoop(root, dotnet, pwsh, cliDll, runDirectory);
        FailureOptionChecks(root, pwsh);
        RunFailureGateLoop(root, dotnet, pwsh, cliDll, runDirectory);
        RunUnmatchedFailureLoops(root, dotnet, pwsh, cliDll, runDirectory);
        RunDroppedFailureLoop(root, dotnet, pwsh, cliDll, runDirectory);
        RunBrokenPipeLoop(root, dotnet, pwsh, cliDll, runDirectory);
        RunMidArgsBreakLoop(root, dotnet, pwsh, cliDll, runDirectory);
        RunWriteProgressLoop(root, dotnet, pwsh, cliDll, runDirectory);
        RunWriteProgressPerOsLoop(root, dotnet, pwsh, cliDll, runDirectory);
    }

    static void Same(Loop? first, Loop? second, string scenario)
    {
        if (first is null || second is null) { Check(false, scenario + "both runs completed", first is null ? "run 1 stopped" : "run 2 stopped"); return; }
        Check(first.Snapshot0 == second.Snapshot0, scenario + "deterministic: the first query.snapshot readback is identical in both runs");
        Check(first.Snapshot2 == second.Snapshot2, scenario + "deterministic: the post-adopt query.snapshot readback is identical in both runs");
        Check(first.Snapshot1 == second.Snapshot1, scenario + "deterministic: the edited query.snapshot readback is identical in both runs");
        Check(first.Drift1 == second.Drift1, scenario + "deterministic: the mirror-drift file is byte-identical in both runs");
        Check(first.Selection == second.Selection, scenario + "deterministic: the mirror-drift-select file is byte-identical in both runs");
        Check(first.Adopt == second.Adopt, scenario + "deterministic: mirror-drift-adopt prints the same outcome, revision and key", first.Adopt + " vs " + second.Adopt);
        Check(first.ProjectJson == second.ProjectJson, scenario + "deterministic: the adopted store project.json is byte-identical in both runs");
        Check(first.Drift2 == second.Drift2, scenario + "deterministic: the second mirror-drift file is byte-identical in both runs");
        Check(first.Journal == second.Journal, scenario + "deterministic: the fake add-in's journal.read replies are byte-identical in both runs");
    }

    static bool PwshAvailable(string pwsh, out string why)
    {
        why = "";
        try
        {
            var start = new ProcessStartInfo(pwsh) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var argument in new[] { "-NoProfile", "-Command", "$PSVersionTable.PSVersion.Major" }) start.ArgumentList.Add(argument);
            using var process = Process.Start(start);
            if (process is null) { why = "pwsh did not start"; return false; }
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(CallTimeoutMs)) { Kill(process); why = "pwsh timed out"; return false; }
            process.WaitForExit();
            if (process.ExitCode != 0) why = "exit " + process.ExitCode + " " + stdout.Result.Trim() + " " + stderr.Result.ReplaceLineEndings(" ").Trim();
            return process.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception error) { why = error.Message; return false; }
    }

    // Best effort: the process may already have exited (or never be killable); a failed kill is not a test result.
    static void Kill(Process process)
    {
        try { if (!process.HasExited) process.Kill(true); }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
        catch (NotSupportedException) { }
    }

    // .NET pipes on Unix are sockets under the temp directory; both processes use the same short one (108-byte limit).
    const string UnixTemp = "/tmp";
    // .NET names a pipe's Unix socket <temp>/CoreFxPipe_<name>; with TMPDIR=UnixTemp both sides agree on it.
    const string UnixPipePrefix = UnixTemp + "/CoreFxPipe_";
    static void Unix(ProcessStartInfo start) { if (!OperatingSystem.IsWindows()) start.Environment["TMPDIR"] = UnixTemp; }

    // One run's processes and files: a scratch directory, an empty document under the run directory, the fake add-in
    // behind a fresh pipe (serving exactly maxRequests requests and logging their operation ids) and the CLI calls, all
    // within the run budget. Disposing it kills a fake add-in a failed run left running.
    sealed class Harness : IDisposable
    {
        readonly string dotnet, cliDll, ready, log;
        readonly DateTime deadline = DateTime.UtcNow + RunBudget;
        readonly Process server;
        readonly Task<string> serverOut, serverErr;
        readonly string pipe = "bim-agentic-os-2025-" + Random.Shared.Next(100000, 999999).ToString(CultureInfo.InvariantCulture);
        int n;
        public string Document { get; }
        public string Scratch { get; }
        // P2-33: the fake's pipe name, read-only (the CLI is given it; in-process clients connect to it).
        public string Pipe => pipe;

        public Harness(string root, string dotnet, string pwsh, string cliDll, string runDirectory, string documentName, int maxRequests, string? externalEdits = null, string? recorderFailures = null, string? dropReplyCommand = null, bool noColor = false, string? breakPipeCommand = null, int? breakAfterBytes = null)
        {
            this.dotnet = dotnet;
            this.cliDll = cliDll;
            Scratch = Path.Combine(Path.GetTempPath(), "bim-drift-loop-" + Guid.NewGuid().ToString("N"));
            Temporary.Add(Scratch);
            Directory.CreateDirectory(runDirectory);
            Directory.CreateDirectory(Scratch);
            Document = Path.GetFullPath(Path.Combine(runDirectory, documentName));
            File.WriteAllBytes(Document, Array.Empty<byte>());
            ready = Path.Combine(Scratch, "ready.txt");
            log = Path.Combine(Scratch, "received.txt");
            var serverStart = new ProcessStartInfo(pwsh) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var argument in new[] { "-NoProfile", "-File", Path.Combine(root, "tests", "integration", "fake-revit-command-pipe.ps1"), "-PipeName", pipe, "-DocumentUid", DocumentUid,
                "-ReadyFile", ready, "-LogFile", log, "-MaxRequests", maxRequests.ToString(CultureInfo.InvariantCulture), "-TimeoutSeconds", FakeTimeoutSeconds.ToString(CultureInfo.InvariantCulture) }) serverStart.ArgumentList.Add(argument);
            // Test-only: the operation ids the fake records as external journal entries (comma-separated).
            if (externalEdits is not null) { serverStart.ArgumentList.Add("-ExternalEdits"); serverStart.ArgumentList.Add(externalEdits); }
            // Test-only (P2-24): "<operation_id>:<count>,..." recorder failures the fake injects after those commands.
            if (recorderFailures is not null) { serverStart.ArgumentList.Add("-RecorderFailures"); serverStart.ArgumentList.Add(recorderFailures); }
            // Test-only (P4-14, P2-28): a write of this command runs, then its connection is closed without a reply.
            if (dropReplyCommand is not null) { serverStart.ArgumentList.Add("-DropReplyCommand"); serverStart.ArgumentList.Add(dropReplyCommand); }
            // Test-only (P2-30): a request of this command has its connection closed before its line is fully read.
            if (breakPipeCommand is not null) { serverStart.ArgumentList.Add("-BreakPipeCommand"); serverStart.ArgumentList.Add(breakPipeCommand); }
            // Test-only (P2-31): a request line longer than this many bytes has its connection closed after that many.
            if (breakAfterBytes is { } breakAfter) { serverStart.ArgumentList.Add("-BreakAfterBytes"); serverStart.ArgumentList.Add(breakAfter.ToString(CultureInfo.InvariantCulture)); }
            Unix(serverStart);
            // P2-28: plain error text (no ANSI colour) for runs that read the fake's error record.
            if (noColor) serverStart.Environment["NO_COLOR"] = "1";
            server = Process.Start(serverStart) ?? throw new InvalidOperationException("fake add-in pipe did not start");
            serverOut = server.StandardOutput.ReadToEndAsync();
            serverErr = server.StandardError.ReadToEndAsync();
        }

        public int Budget() => (int)Math.Max(0, Math.Min(CallTimeoutMs, (deadline - DateTime.UtcNow).TotalMilliseconds));

        public bool WaitReady(out string detail)
        {
            while (!File.Exists(ready) && Budget() > 0 && !server.HasExited) Thread.Sleep(100);
            var isReady = File.Exists(ready);
            detail = isReady ? "" : server.HasExited ? serverErr.Result : "timed out";
            return isReady;
        }

        public string NewPath(string stem) => Path.Combine(Scratch, (++n).ToString("D2", CultureInfo.InvariantCulture) + "-" + stem + ".json");
        public string Write(string stem, string content) { var path = NewPath(stem); File.WriteAllText(path, content, Utf8); return path; }

        public (int Exit, string Out, string Err) Cli(params string[] arguments)
        {
            var start = new ProcessStartInfo(dotnet) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = Utf8 };
            start.ArgumentList.Add(cliDll);
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            Unix(start);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("CLI process did not start: " + dotnet);
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(Budget())) { Kill(process); return (-1, "<timed out (60 s per call, 5 min per run)>", ""); }
            process.WaitForExit();
            return (process.ExitCode, stdout.Result.TrimEnd('\r', '\n'), stderr.Result.ReplaceLineEndings(" ").Trim());
        }

        string Envelope(string operationId, string command, Action<Utf8JsonWriter> args)
        {
            using var buffer = new MemoryStream();
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteNumber("protocol_version", 1);
                writer.WriteString("operation_id", operationId);
                writer.WriteStartObject("document");
                writer.WriteString("path", Document);
                writer.WriteString("unique_id", DocumentUid);
                writer.WriteEndObject();
                writer.WriteString("command", command);
                writer.WriteStartObject("args");
                args(writer);
                writer.WriteEndObject();
                writer.WriteEndObject();
            }
            return Utf8.GetString(buffer.ToArray());
        }

        public (int Exit, string Out, string Err) Command(string operationId, string command, Action<Utf8JsonWriter> args) =>
            Cli("revit-command", Write("envelope-" + command, Envelope(operationId, command, args)), pipe);

        // The journal.read wire line (the add-in Request record, as scripts/owner-catalogue-steps.ps1 New-CatalogueWireLine
        // writes it) with the Journal options, sent straight to the fake's pipe; returns the one reply line.
        public string Journal(long? after, bool peek = true, int? maxEntries = null)
        {
            using var buffer = new MemoryStream();
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteString("DocumentPath", Document);
                writer.WriteString("Operation", JournalWire);
                writer.WriteNull("UniqueId");
                writer.WriteStartArray("Metres"); writer.WriteEndArray();
                writer.WriteStartObject("Journal");
                writer.WriteBoolean("peek", peek);
                if (after is { } a) writer.WriteNumber("after_sequence", a);
                if (maxEntries is { } m) writer.WriteNumber("max_entries", m);
                writer.WriteEndObject();
                writer.WriteEndObject();
            }
            return Raw(Utf8.GetString(buffer.ToArray()));
        }

        // Any wire line as it is; a transport failure (no listener, broken pipe, timeout) answers a "<wire failed: ...>"
        // marker instead of throwing, so the check that reads the reply fails by name.
        public string Raw(string line)
        {
            Write("journal-read", line);
            string reply;
            try { reply = Wire(line); }
            catch (Exception error) when (error is IOException or SocketException or TimeoutException or UnauthorizedAccessException or InvalidOperationException)
            { reply = "<wire failed: " + error.GetType().Name + ": " + error.Message + ">"; }
            Write("journal-reply", reply);
            return reply;
        }

        // One line out, one line back. Windows: the named pipe through Core's transport. Elsewhere .NET pipes are Unix
        // sockets named <temp>/CoreFxPipe_<name>; the fake listens under TMPDIR=UnixTemp (Unix above), so connect there.
        string Wire(string line)
        {
            var wait = TimeSpan.FromMilliseconds(Math.Max(1, Budget()));
            if (OperatingSystem.IsWindows()) return RevitCommandService.PipeTransport(pipe, line, wait) ?? "";
            var endpoint = new UnixDomainSocketEndPoint(UnixPipePrefix + pipe);
            var until = DateTime.UtcNow.AddSeconds(5);
            while (true)
            {
                var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                try { socket.Connect(endpoint); }
                catch (SocketException) when (DateTime.UtcNow < until) { socket.Dispose(); Thread.Sleep(50); continue; }
                using var stream = new NetworkStream(socket, true) { ReadTimeout = (int)wait.TotalMilliseconds };
                stream.Write(Utf8.GetBytes(line + "\n"));
                using var reader = new StreamReader(stream, Utf8, false, 4096, leaveOpen: true);
                return reader.ReadLine() ?? "";
            }
        }

        // The fake add-in exits 0 by itself after its last request; the detail says how it ended otherwise.
        public (bool Ok, string Detail) Finish()
        {
            var exited = server.WaitForExit(30000);
            if (exited) server.WaitForExit();
            return (exited && server.ExitCode == 0, exited ? "exit " + server.ExitCode + " " + serverErr.Result.ReplaceLineEndings(" ").Trim() : "still running");
        }

        // P2-26: how the fake add-in ended, for runs that expect a non-zero exit: exited, exit code, stderr.
        public (bool Exited, int Exit, string Error) End()
        {
            var exited = server.WaitForExit(30000);
            if (exited) server.WaitForExit();
            return (exited, exited ? server.ExitCode : -1, exited ? serverErr.Result.ReplaceLineEndings(" ").Trim() : "still running");
        }

        public string[] Received() => File.Exists(log) ? File.ReadAllLines(log) : Array.Empty<string>();

        public void Dispose()
        {
            // Only a failed run leaves the fake add-in running.
            Kill(server);
            server.WaitForExit(10000);
            _ = serverOut.Wait(5000);
            _ = serverErr.Wait(5000);
            server.Dispose();
        }
    }

    static string R((int Exit, string Out, string Err) r) => "exit " + r.Exit + " " + (r.Out.Length > 1500 ? r.Out[..1500] + "..." : r.Out) + (r.Err.Length > 0 ? " stderr " + r.Err : "");
    static bool Succeeded((int Exit, string Out, string Err) r) => r.Exit == 0 && Status(r.Out) == "succeeded";
    static string Head(string text) => text.Length > 1500 ? text[..1500] : text;

    static void WallArgs(Utf8JsonWriter w, string level, string type, double ax, double ay, double bx, double by)
    {
        w.WriteString("level", level);
        w.WriteString("type", type);
        w.WriteNumber("height_mm", 3000);
        w.WriteStartObject("curve");
        w.WriteString("kind", "line");
        w.WriteStartArray("start"); w.WriteNumberValue(ax); w.WriteNumberValue(ay); w.WriteEndArray();
        w.WriteStartArray("end"); w.WriteNumberValue(bx); w.WriteNumberValue(by); w.WriteEndArray();
        w.WriteEndObject();
    }

    static void MoveArgs(Utf8JsonWriter w, string uid)
    {
        w.WriteStartArray("element_uids"); w.WriteStringValue(uid); w.WriteEndArray();
        w.WriteStartArray("vector_mm"); w.WriteNumberValue(500); w.WriteNumberValue(0); w.WriteNumberValue(0); w.WriteEndArray();
    }

    static Loop? RunLoop(string root, string dotnet, string pwsh, string cliDll, string runDirectory, int run, bool report)
    {
        void Check(bool condition, string name, string detail = "") { if (report || !condition) MirrorDriftLoopChecks.Check(condition, "run " + run + ": " + name, detail); }
        using var h = new Harness(root, dotnet, pwsh, cliDll, runDirectory, "Drift-Loop.rvt", ExpectedRequests.Length);
        var document = h.Document;
        if (!h.WaitReady(out var notReady)) { Check(false, "fake add-in pipe ready", notReady); return null; }

        // ---- Seed the fake document through the CLI: two walls on Level 1 ----
        var levels = h.Command("p2-14-levels", "query.levels", _ => { });
        var types = h.Command("p2-14-wall-types", "query.wall_types", _ => { });
        if (!Succeeded(levels) || !Succeeded(types)) { Check(false, "query.levels and query.wall_types succeed", R(levels) + " | " + R(types)); return null; }
        var level = Pick(levels.Out, "levels", "name", "Level 1");
        var type = Pick(types.Out, "wall_types", "name", WallType);
        var wallA = h.Command("p2-14-wall-a", "wall.create", w => WallArgs(w, level, type, 0, 0, 5000, 0));
        var wallB = h.Command("p2-14-wall-b", "wall.create", w => WallArgs(w, level, type, 5000, 0, 5000, 4000));
        if (!Succeeded(wallA) || !Succeeded(wallB)) { Check(false, "two wall.create commands succeed through the CLI", R(wallA) + " | " + R(wallB)); return null; }
        var uidA = Created(wallA.Out);
        var uidB = Created(wallB.Out);

        // ---- Core store at revision 1 = the first snapshot, with its own Core ids and the add-in map ----
        var snapshot0 = h.Command("p2-14-snapshot-0", "query.snapshot", _ => { });
        if (!Succeeded(snapshot0)) { Check(false, "the first query.snapshot succeeds", R(snapshot0)); return null; }
        var (project, map, levelNames) = CoreFrom(snapshot0.Out, levels.Out);
        var coreB = map.Single(pair => pair.Value == uidB).Key;
        var store = Path.Combine(h.Scratch, "store");
        var init = h.Cli("init", store, h.Write("project-r1", JsonSerializer.Serialize(project)));
        if (init.Exit != 0 || Status(init.Out) != "succeeded") { Check(false, "the CLI init verb seeds the store at revision 1", R(init)); return null; }
        Check(new ProjectStore(store).Read() is { Revision: 1 } seeded && seeded.Elements.Length == project.Elements.Length, "the CLI init verb seeds the store at revision 1");
        string Mirror(int revision) => MirrorJson(document, revision, map, levelNames);
        var mirror1 = h.Write("mirror-r1", Mirror(1));
        var snapshot0Path = h.Write("snapshot-0", snapshot0.Out);
        var baseline = h.Cli("mirror-drift", store, snapshot0Path, mirror1, h.NewPath("drift-baseline"));
        Check(baseline.Exit == 0 && Number(baseline.Out, "drift") == 0 && Number(baseline.Out, "proposals") == 0,
            "baseline: the store built from the first snapshot has no drift", R(baseline));

        // ---- External edit: wall B moved 500 mm east in the (fake) Revit document ----
        var move = h.Command("p2-14-move-b", "element.move", w => MoveArgs(w, uidB));
        if (!Succeeded(move)) { Check(false, "element.move of wall B succeeds through the CLI", R(move)); return null; }
        var snapshot1 = h.Command("p2-14-snapshot-1", "query.snapshot", _ => { });
        if (!Succeeded(snapshot1)) { Check(false, "the query.snapshot after the edit succeeds", R(snapshot1)); return null; }
        var snapshot1Path = h.Write("snapshot-1", snapshot1.Out);
        var observedB = SnapshotGeometry(snapshot1.Out, uidB);
        Check(observedB.SequenceEqual(new[] { 5.5, 0, 5.5, 4, 3, 0.2 }), "the edited snapshot reports wall B 500 mm east", string.Join(",", observedB));
        // P2-18 default: without -ExternalEdits the fake's journal.read is the pre-P2-18 reply, byte for byte up to the
        // diff: no entries, every sequence 0 (the after_sequence asked for is ignored), the three CLI writes skipped as add-in.
        var defaultJournal = h.Journal(5);
        var defaultExpected = "{\"status\":\"succeeded\",\"verification\":\"unverified\",\"attached\":true,\"dropped\":0,\"skipped_add_in\":3,\"failures\":0,\"unidentified\":0,"
            + "\"report\":{\"journal_version\":1,\"document_unique_id\":\"" + DocumentUid + "\",\"document_path\":" + JsonSerializer.Serialize(document, Relaxed)
            + ",\"baseline_sequence\":0,\"current_sequence\":0,\"after_sequence\":0,\"baseline_existed\":false,\"peek\":true,\"journal_complete\":true,\"failures_since_baseline\":0,"
            + "\"has_more\":false,\"next_after_sequence\":0,\"entries\":[],\"diff\":{";
        Check(defaultJournal.StartsWith(defaultExpected, StringComparison.Ordinal), "without -ExternalEdits the fake's journal.read reply is unchanged: no entries, sequences 0, skipped_add_in 3", Head(defaultJournal));

        // ---- mirror-drift: one changed finding, an adopt proposal for wall B ----
        var drift1Path = h.NewPath("drift-1");
        var drift1 = h.Cli("mirror-drift", store, snapshot1Path, mirror1, drift1Path);
        if (drift1.Exit != 0 || !File.Exists(drift1Path)) { Check(false, "mirror-drift after the edit succeeds", R(drift1)); return null; }
        var drift1Text = File.ReadAllText(drift1Path, Utf8);
        using (var parsed = JsonDocument.Parse(drift1Text))
        {
            var reportElement = parsed.RootElement.GetProperty("report");
            var findings = reportElement.GetProperty("findings").EnumerateArray().ToArray();
            var proposals = parsed.RootElement.GetProperty("resolution").GetProperty("proposals").EnumerateArray().ToArray();
            Check(reportElement.GetProperty("summary").GetProperty("drift").GetInt32() == 1 && findings.Length == 1
                && findings[0].GetProperty("kind").GetString() == "changed" && findings[0].GetProperty("unique_id").GetString() == uidB
                && findings[0].GetProperty("core_id").GetString() == coreB.ToString("D"),
                "mirror-drift reports exactly one changed finding: wall B, by UniqueId and Core id", Head(drift1Text));
            var summary1 = reportElement.GetProperty("summary");
            Check(findings.Length == 1 && findings[0].GetProperty("classification").GetString() == MirrorDriftClasses.Unknown
                && summary1.GetProperty("unknown").GetInt32() == 1 && summary1.GetProperty("external_edit").GetInt32() == 0,
                "without a journal the finding is unknown (no external_edit)", summary1.GetRawText());
            Check(proposals.Length == 1 && proposals[0].GetProperty("unique_id").GetString() == uidB
                && proposals[0].GetProperty("adopt").GetProperty("status").GetString() == MirrorDriftResolveStatus.Proposed
                && proposals[0].GetProperty("adopt").GetProperty("action").GetString() == MirrorDriftAdoptActions.Update,
                "the resolution proposes adopt (update) for wall B");
            Check(parsed.RootElement.GetProperty("applied").GetBoolean() == false && parsed.RootElement.GetProperty("core_store").GetProperty("revision").GetInt32() == 1,
                "mirror-drift applies nothing and names the store at revision 1");
        }
        Check(new ProjectStore(store).Read().Revision == 1, "mirror-drift leaves the store at revision 1");

        // ---- mirror-drift-select: adopt wall B ----
        var choices = h.Write("choices", Choices(uidB));
        var selectionPath = h.NewPath("selection");
        var select = h.Cli("mirror-drift-select", store, snapshot1Path, mirror1, choices, selectionPath);
        Check(select.Exit == 0 && Number(select.Out, "operations") == 1 && File.Exists(selectionPath), "mirror-drift-select writes a selection with one BIM-IR operation", R(select));
        if (!File.Exists(selectionPath)) return null;
        var selectionText = File.ReadAllText(selectionPath, Utf8);
        Check(new ProjectStore(store).Read().Revision == 1, "mirror-drift-select leaves the store at revision 1");

        // ---- mirror-drift-adopt: one Core revision ----
        var adopt = h.Cli("mirror-drift-adopt", store, selectionPath);
        Check(adopt.Exit == 0 && Status(adopt.Out) == "succeeded" && Text(adopt.Out, "outcome") == "committed" && Number(adopt.Out, "revision") == 2,
            "mirror-drift-adopt commits the selection as revision 2", R(adopt));
        var head = new ProjectStore(store).Read();
        var adoptedB = head.Elements.SingleOrDefault(element => element.Id == coreB);
        Check(head.Revision == 2 && adoptedB is not null && adoptedB.GeometryMetres.SequenceEqual(observedB) && adoptedB.Kind == "wall",
            "the store head holds wall B at the Revit geometry under its Core id", adoptedB is null ? "missing" : string.Join(",", adoptedB.GeometryMetres));
        Check(adoptedB is not null && adoptedB.Provenance == MirrorDriftResolve.AdoptProvenance, "the adopted wall carries the adopt provenance", adoptedB?.Provenance.ToString() ?? "");
        Check(head.Id == ProjectId && head.Elements.Length == project.Elements.Length && Unchanged(project, head, new[] { coreB }), "every other Core element is unchanged by the adopt");
        var projectJson = File.ReadAllText(Path.Combine(store, "project.json"), Utf8);
        var replay = h.Cli("mirror-drift-adopt", store, selectionPath);
        Check(replay.Exit == 0 && Text(replay.Out, "outcome") == "replayed" && Number(replay.Out, "revision") == 2 && File.ReadAllText(Path.Combine(store, "project.json"), Utf8) == projectJson,
            "a replay of the same selection prints replayed and writes nothing", R(replay));
        var stale = h.Cli("mirror-drift", store, snapshot1Path, mirror1, h.NewPath("drift-stale"));
        Check(stale.Exit == 1 && Text(stale.Out, "code") == MirrorDriftResolveCodes.ReportStale, "the pre-adopt mirror (revision 1) is refused stale against the new head", R(stale));

        // ---- Second loop pass: a fresh snapshot against the mirror at revision 2 has no drift ----
        var snapshot2 = h.Command("p2-14-snapshot-2", "query.snapshot", _ => { });
        if (!Succeeded(snapshot2)) { Check(false, "the query.snapshot after the adopt succeeds", R(snapshot2)); return null; }
        Check(Readback(snapshot2.Out) == Readback(snapshot1.Out), "the Revit side is unchanged by the adopt (same snapshot readback)");
        var mirror2 = h.Write("mirror-r2", Mirror(2));
        var drift2Path = h.NewPath("drift-2");
        var drift2 = h.Cli("mirror-drift", store, h.Write("snapshot-2", snapshot2.Out), mirror2, drift2Path);
        if (drift2.Exit != 0 || !File.Exists(drift2Path)) { Check(false, "the second mirror-drift succeeds", R(drift2)); return null; }
        var drift2Text = File.ReadAllText(drift2Path, Utf8);
        using (var parsed = JsonDocument.Parse(drift2Text))
        {
            var reportElement = parsed.RootElement.GetProperty("report");
            var summary = reportElement.GetProperty("summary");
            Check(!reportElement.GetProperty("findings").EnumerateArray().Any(finding => finding.GetProperty("unique_id").GetString() == uidB),
                "the second mirror-drift reports no drift for the adopted wall B", Head(drift2Text));
            Check(summary.GetProperty("drift").GetInt32() == 0 && summary.GetProperty("unchanged").GetInt32() == project.Elements.Length
                && parsed.RootElement.GetProperty("resolution").GetProperty("proposals").GetArrayLength() == 0 && parsed.RootElement.GetProperty("core_store").GetProperty("revision").GetInt32() == 2,
                "the second mirror-drift reports no drift at all: every element unchanged, no proposals, store at revision 2", summary.GetRawText());
        }
        Check(Number(drift2.Out, "drift") == 0 && Number(drift2.Out, "proposals") == 0, "the second mirror-drift prints drift 0 and proposals 0", R(drift2));
        Check(uidA != uidB, "two distinct walls were created");

        // ---- The fake add-in served exactly the expected requests and exited by itself ----
        var (finished, how) = h.Finish();
        Check(finished, "the fake add-in exits 0 after exactly " + ExpectedRequests.Length + " requests", how);
        var received = h.Received();
        Check(received.SequenceEqual(ExpectedRequests), "the fake add-in received the expected operation ids in order", string.Join(",", received));
        return new Loop(Readback(snapshot0.Out), Readback(snapshot1.Out), drift1Text, selectionText, adopt.Out, projectJson, Readback(snapshot2.Out), drift2Text);
    }

    // P2-16: the same loop with the journal in the mirror request and three external edits (move B, create C, delete A),
    // all adopted in one selection.
    static Loop? RunJournalLoop(string root, string dotnet, string pwsh, string cliDll, string runDirectory, int run, bool report)
    {
        void Check(bool condition, string name, string detail = "") { if (report || !condition) MirrorDriftLoopChecks.Check(condition, "journal run " + run + ": " + name, detail); }
        using var h = new Harness(root, dotnet, pwsh, cliDll, runDirectory, "Drift-Journal.rvt", JournalRequests.Length, string.Join(",", ExternalEdits));
        var replies = new StringBuilder();
        string Journal(long? after, bool peek = true, int? maxEntries = null) { var reply = h.Journal(after, peek, maxEntries); replies.Append(reply).Append('\n'); return reply; }
        var document = h.Document;
        if (!h.WaitReady(out var notReady)) { Check(false, "fake add-in pipe ready", notReady); return null; }

        // ---- Seed: walls A and B on Level 1, the store at revision 1 from the first snapshot ----
        var levels = h.Command("p2-16-levels", "query.levels", _ => { });
        var types = h.Command("p2-16-wall-types", "query.wall_types", _ => { });
        if (!Succeeded(levels) || !Succeeded(types)) { Check(false, "query.levels and query.wall_types succeed", R(levels) + " | " + R(types)); return null; }
        var level = Pick(levels.Out, "levels", "name", "Level 1");
        var type = Pick(types.Out, "wall_types", "name", WallType);
        var wallA = h.Command("p2-16-wall-a", "wall.create", w => WallArgs(w, level, type, 0, 0, 5000, 0));
        var wallB = h.Command("p2-16-wall-b", "wall.create", w => WallArgs(w, level, type, 5000, 0, 5000, 4000));
        if (!Succeeded(wallA) || !Succeeded(wallB)) { Check(false, "two wall.create commands succeed through the CLI", R(wallA) + " | " + R(wallB)); return null; }
        var uidA = Created(wallA.Out);
        var uidB = Created(wallB.Out);
        var snapshot0 = h.Command("p2-16-snapshot-0", "query.snapshot", _ => { });
        if (!Succeeded(snapshot0)) { Check(false, "the first query.snapshot succeeds", R(snapshot0)); return null; }
        var (project, map, levelNames) = CoreFrom(snapshot0.Out, levels.Out);
        var coreA = map.Single(pair => pair.Value == uidA).Key;
        var coreB = map.Single(pair => pair.Value == uidB).Key;
        var coreLevel = map.Single(pair => pair.Value == level).Key;
        var store = Path.Combine(h.Scratch, "store");
        var init = h.Cli("init", store, h.Write("project-r1", JsonSerializer.Serialize(project)));
        if (init.Exit != 0 || Status(init.Out) != "succeeded") { Check(false, "the CLI init verb seeds the store at revision 1", R(init)); return null; }
        // The fake's journal before any external edit: peek after sequence 0, no entries.
        var journal0 = Journal(0);
        var read0 = MirrorDrift.ParseJournal(journal0);
        Check(read0.Entries.Count == 0 && read0.Complete && read0.Peek && read0.Attached && read0.AfterSequence == 0 && read0.CurrentSequence == 0,
            "the fake's journal.read before the edits has no entries (the CLI's own writes are add-in), current_sequence 0", Head(journal0));
        var baseline = h.Cli("mirror-drift", store, h.Write("snapshot-0", snapshot0.Out),
            h.Write("mirror-baseline", MirrorJson(document, 1, map, levelNames, journal0, 0)), h.NewPath("drift-baseline"));
        Check(baseline.Exit == 0 && Number(baseline.Out, "drift") == 0 && Number(baseline.Out, "proposals") == 0,
            "baseline with an empty journal: the store built from the first snapshot has no drift", R(baseline));

        // ---- Three external edits in the (fake) Revit document: move B, create C, delete A ----
        var move = h.Command("p2-16-move-b", "element.move", w => MoveArgs(w, uidB));
        var wallC = h.Command("p2-16-wall-c", "wall.create", w => WallArgs(w, level, type, 0, 4000, 5500, 4000));
        var delete = h.Command("p2-16-delete-a", "element.delete", w => { w.WriteStartArray("element_uids"); w.WriteStringValue(uidA); w.WriteEndArray(); });
        if (!Succeeded(move) || !Succeeded(wallC) || !Succeeded(delete))
        { Check(false, "element.move of B, wall.create of C and element.delete of A succeed through the CLI", R(move) + " | " + R(wallC) + " | " + R(delete)); return null; }
        var uidC = Created(wallC.Out);
        var snapshot1 = h.Command("p2-16-snapshot-1", "query.snapshot", _ => { });
        if (!Succeeded(snapshot1)) { Check(false, "the query.snapshot after the edits succeeds", R(snapshot1)); return null; }
        var snapshot1Path = h.Write("snapshot-1", snapshot1.Out);
        var observedB = SnapshotGeometry(snapshot1.Out, uidB);
        var observedC = SnapshotGeometry(snapshot1.Out, uidC);
        var snapC = SnapshotId(snapshot1.Out, uidC);
        Check(observedB.SequenceEqual(new[] { 5.5, 0, 5.5, 4, 3, 0.2 }) && observedC.SequenceEqual(new[] { 0, 4, 5.5, 4, 3, 0.2 }) && SnapshotId(snapshot1.Out, uidA) is null,
            "the edited snapshot reports B 500 mm east, the new wall C and no wall A", string.Join(",", observedB) + " | " + string.Join(",", observedC));

        // ---- The journal the fake add-in recorded for those edits, read through its pipe (peek, after sequence 0) ----
        // Revit's UniqueId convention: the text after the last '-' is the element id in hex.
        if (!long.TryParse(uidA[(uidA.LastIndexOf('-') + 1)..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var deletedA) || deletedA <= 0)
        { Check(false, "wall A's UniqueId ends with a hex element id", uidA); return null; }
        var journal = Journal(0);
        // Core's journal reader reads the fake's reply as the recorder's format: a change there shows up here.
        var read = MirrorDrift.ParseJournal(journal);
        var entries = read.Entries;
        Check(entries.Count == 3 && entries.All(entry => entry.Origin == MirrorJournalOrigins.External && entry.DocumentUid == DocumentUid)
            && entries.Select(entry => entry.Sequence).SequenceEqual(new long[] { 1, 2, 3 })
            && entries[0].ModifiedUids.SequenceEqual(new[] { uidB }) && entries[0].AddedUids.Count == 0 && entries[0].DeletedIds.Count == 0
            && entries[1].AddedUids.SequenceEqual(new[] { uidC }) && entries[1].ModifiedUids.Count == 0 && entries[1].DeletedIds.Count == 0
            && entries[2].DeletedIds.SequenceEqual(new[] { deletedA }) && entries[2].AddedUids.Count == 0 && entries[2].ModifiedUids.Count == 0
            && read.Complete && read.Peek && read.Attached && !read.HasMore && read.AfterSequence == 0 && read.CurrentSequence == 3,
            "MirrorDrift.ParseJournal reads the fake's journal.read reply as three external entries (B modified, C added, A's id deleted), complete, peek, attached", Head(journal));
        Check(entries.Count == 3 && entries.Select(entry => string.Join("|", entry.TransactionNames)).SequenceEqual(new[] { "Move", "Wall", "Delete" })
            && entries.All(entry => entry.Operation == "TransactionCommitted" && string.Equals(entry.DocumentPath, document, StringComparison.OrdinalIgnoreCase) && !entry.Truncated),
            "the fake's entries are committed transactions Move, Wall, Delete of this document path", Head(journal));
        // The production serializer over the same changes (two add-in walls skipped, three external edits) gives the same
        // reply, member for member, the snapshot diff included (P2-20: the fake's diff is MirrorSnapshotDiffer's).
        var production = ProductionJournal(document, snapshot1.Out, uidB, uidC, deletedA);
        Check(Uniform(journal) == Uniform(production), "the fake's journal.read reply has the production format (RevitJournalQuery.RawRead), report.diff included",
            Uniform(journal) + " vs " + Uniform(production));
        var mirror1 = h.Write("mirror-r1", MirrorJson(document, 1, map, levelNames, journal, 0));

        // ---- mirror-drift: three findings, all external_edit, all recommending adopt ----
        var drift1Path = h.NewPath("drift-1");
        var drift1 = h.Cli("mirror-drift", store, snapshot1Path, mirror1, drift1Path);
        if (drift1.Exit != 0 || !File.Exists(drift1Path)) { Check(false, "mirror-drift with the journal succeeds", R(drift1)); return null; }
        var drift1Text = File.ReadAllText(drift1Path, Utf8);
        using (var parsed = JsonDocument.Parse(drift1Text))
        {
            var reportElement = parsed.RootElement.GetProperty("report");
            var summary = reportElement.GetProperty("summary");
            int S(string name) => summary.GetProperty(name).GetInt32();
            Check(S("drift") == 3 && S("changed") == 1 && S("extra") == 1 && S("missing") == 1 && S("external_edit") == 3 && S("addin_pending") == 0 && S("unknown") == 0 && S("out_of_scope") == 0,
                "mirror-drift reports three drifted elements, all external_edit", summary.GetRawText());
            Check(!reportElement.GetProperty("evidence").GetProperty("incomplete").GetBoolean(), "the journal evidence is complete", reportElement.GetProperty("evidence").GetRawText());
            var findings = reportElement.GetProperty("findings").EnumerateArray().ToDictionary(finding => finding.GetProperty("unique_id").GetString()!, finding => finding);
            bool Finding(string uid, string kind, Guid? coreId, Guid? snapshotId, string evidence) => findings.TryGetValue(uid, out var finding)
                && finding.GetProperty("kind").GetString() == kind && finding.GetProperty("element_kind").GetString() == "wall"
                && finding.GetProperty("classification").GetString() == MirrorDriftClasses.ExternalEdit
                && OptionalId(finding, "core_id") == coreId && OptionalId(finding, "snapshot_id") == snapshotId
                && finding.GetProperty("evidence").EnumerateArray().Select(item => item.GetString()).SequenceEqual(new[] { evidence });
            Check(findings.Count == 3, "exactly three findings", Head(drift1Text));
            Check(Finding(uidB, "changed", coreB, SnapshotId(snapshot1.Out, uidB), "journal:1:external"),
                "wall B (moved) is changed / external_edit with evidence journal:1:external", Head(drift1Text));
            Check(Finding(uidC, "extra", null, snapC, "journal:2:external"), "wall C (created) is extra / external_edit with evidence journal:2:external", Head(drift1Text));
            Check(Finding(uidA, "missing", coreA, null, "journal:3:external:deleted_id_match"),
                "wall A (deleted) is missing / external_edit with evidence journal:3:external:deleted_id_match", Head(drift1Text));
            var proposals = parsed.RootElement.GetProperty("resolution").GetProperty("proposals").EnumerateArray().ToDictionary(proposal => proposal.GetProperty("unique_id").GetString()!, proposal => proposal);
            bool Proposal(string uid, string action) => proposals.TryGetValue(uid, out var proposal)
                && proposal.GetProperty("classification").GetString() == MirrorDriftClasses.ExternalEdit
                && proposal.GetProperty("recommended").GetString() == MirrorDriftResolveActions.Adopt
                && proposal.GetProperty("adopt").GetProperty("status").GetString() == MirrorDriftResolveStatus.Proposed
                && proposal.GetProperty("adopt").GetProperty("action").GetString() == action
                && proposal.GetProperty("adopt").GetProperty("requires").GetArrayLength() == 0;
            Check(proposals.Count == 3 && Proposal(uidB, MirrorDriftAdoptActions.Update) && Proposal(uidC, MirrorDriftAdoptActions.Create) && Proposal(uidA, MirrorDriftAdoptActions.Delete),
                "the resolution recommends adopt for all three: update B, create C, delete A, none coupled", Head(parsed.RootElement.GetProperty("resolution").GetRawText()));
            Check(parsed.RootElement.GetProperty("applied").GetBoolean() == false && parsed.RootElement.GetProperty("core_store").GetProperty("revision").GetInt32() == 1,
                "mirror-drift applies nothing and names the store at revision 1");
        }
        Check(new ProjectStore(store).Read().Revision == 1, "mirror-drift leaves the store at revision 1");

        // ---- Negative: the same edits with a journal that has nothing after sequence 3 give no external_edit ----
        // Without evidence, map_only scope leaves the unowned wall C out of scope; B and A are unknown.
        var noNews = Journal(3);
        var readNoNews = MirrorDrift.ParseJournal(noNews);
        Check(readNoNews.Entries.Count == 0 && readNoNews.AfterSequence == 3 && readNoNews.CurrentSequence == 3 && readNoNews.Complete && readNoNews.Peek,
            "the fake's journal.read after sequence 3 has no entries, current_sequence 3", Head(noNews));
        var barePath = h.NewPath("drift-no-news");
        var bare = h.Cli("mirror-drift", store, snapshot1Path, h.Write("mirror-r1-no-news", MirrorJson(document, 1, map, levelNames, noNews, 3)), barePath);
        if (bare.Exit != 0 || !File.Exists(barePath)) { Check(false, "mirror-drift with an empty journal after sequence 3 succeeds", R(bare)); return null; }
        using (var parsed = JsonDocument.Parse(File.ReadAllText(barePath, Utf8)))
        {
            var reportElement = parsed.RootElement.GetProperty("report");
            var summary = reportElement.GetProperty("summary");
            int S(string name) => summary.GetProperty(name).GetInt32();
            var classes = reportElement.GetProperty("findings").EnumerateArray()
                .Select(finding => finding.GetProperty("unique_id").GetString() + ":" + finding.GetProperty("kind").GetString() + ":" + finding.GetProperty("classification").GetString()).Order(StringComparer.Ordinal).ToArray();
            var outOfScope = reportElement.GetProperty("out_of_scope").EnumerateArray().Select(entry => entry.GetProperty("unique_id").GetString()).ToArray();
            Check(classes.SequenceEqual(new[] { uidA + ":missing:unknown", uidB + ":changed:unknown" }.Order(StringComparer.Ordinal)) && outOfScope.SequenceEqual(new[] { uidC })
                && S("external_edit") == 0 && S("unknown") == 2 && S("out_of_scope") == 1 && !reportElement.GetProperty("evidence").GetProperty("incomplete").GetBoolean(),
                "negative: with no journal entries after the commit point B and A are unknown and C is out of scope (no external_edit)", string.Join(",", classes) + " | " + summary.GetRawText());
        }

        // ---- mirror-drift-select: adopt all three; the selection names the map changes ----
        var selectionPath = h.NewPath("selection");
        var select = h.Cli("mirror-drift-select", store, snapshot1Path, mirror1, h.Write("choices", Choices(uidB, uidC, uidA)), selectionPath);
        Check(select.Exit == 0 && Number(select.Out, "operations") == 3 && Number(select.Out, "restore_steps") == 0 && File.Exists(selectionPath),
            "mirror-drift-select writes a selection with three BIM-IR operations and no restore step", R(select));
        if (!File.Exists(selectionPath)) return null;
        var selectionText = File.ReadAllText(selectionPath, Utf8);
        var nextMap = new SortedDictionary<Guid, string>(map);
        using (var parsed = JsonDocument.Parse(selectionText))
        {
            var actions = parsed.RootElement.GetProperty("operations").EnumerateArray()
                .Select(operation => operation.GetProperty("action").GetString() + ":" + operation.GetProperty("element").GetProperty("id").GetString()).Order(StringComparer.Ordinal).ToArray();
            var expected = new[] { "create:" + snapC.GetValueOrDefault().ToString("D"), "delete:" + coreA.ToString("D"), "update:" + coreB.ToString("D") }.Order(StringComparer.Ordinal).ToArray();
            Check(actions.SequenceEqual(expected), "the selection's operations are update B, create C (snapshot id), delete A (Core id)", string.Join(",", actions));
            var adds = parsed.RootElement.GetProperty("map_adds").EnumerateArray().Select(entry => (Key: entry.GetProperty("key").GetString()!, Uid: entry.GetProperty("unique_id").GetString()!)).ToArray();
            var removals = parsed.RootElement.GetProperty("map_removals").EnumerateArray().Select(entry => (Key: entry.GetProperty("key").GetString()!, Uid: entry.GetProperty("unique_id").GetString()!)).ToArray();
            Check(adds.Length == 1 && Guid.Parse(adds[0].Key) == snapC && adds[0].Uid == uidC && removals.Length == 1 && Guid.Parse(removals[0].Key) == coreA && removals[0].Uid == uidA,
                "the selection adds C to the map and removes A from it", parsed.RootElement.GetProperty("map_adds").GetRawText() + " " + parsed.RootElement.GetProperty("map_removals").GetRawText());
            // The add-in applies the selection's map changes after the adopt; the next mirror request carries them.
            foreach (var (key, _) in removals) nextMap.Remove(Guid.Parse(key));
            foreach (var (key, uid) in adds) nextMap[Guid.Parse(key)] = uid;
        }
        Check(new ProjectStore(store).Read().Revision == 1, "mirror-drift-select leaves the store at revision 1");

        // ---- mirror-drift-adopt: one Core revision holding every adopt ----
        var adopt = h.Cli("mirror-drift-adopt", store, selectionPath);
        Check(adopt.Exit == 0 && Status(adopt.Out) == "succeeded" && Text(adopt.Out, "outcome") == "committed" && Number(adopt.Out, "revision") == 2,
            "mirror-drift-adopt commits the selection as revision 2", R(adopt));
        var head = new ProjectStore(store).Read();
        var adoptedB = head.Elements.SingleOrDefault(element => element.Id == coreB);
        var adoptedC = snapC is { } c ? head.Elements.SingleOrDefault(element => element.Id == c) : null;
        Check(head.Revision == 2 && head.Elements.Length == project.Elements.Length, "the store head is revision 2 and keeps the element count (one wall deleted, one created)", head.Elements.Length.ToString(CultureInfo.InvariantCulture));
        Check(adoptedB is not null && adoptedB.Kind == "wall" && adoptedB.GeometryMetres.SequenceEqual(observedB) && adoptedB.Dependencies.SequenceEqual(new[] { coreLevel }) && adoptedB.Provenance == MirrorDriftResolve.AdoptProvenance,
            "update adopt: the head holds wall B at the Revit geometry under its Core id with the adopt provenance", adoptedB is null ? "missing" : string.Join(",", adoptedB.GeometryMetres));
        Check(adoptedC is not null && adoptedC.Kind == "wall" && adoptedC.GeometryMetres.SequenceEqual(observedC) && adoptedC.Dependencies.SequenceEqual(new[] { coreLevel }) && adoptedC.Provenance == MirrorDriftResolve.AdoptProvenance,
            "create adopt: the head holds the new wall C under its snapshot id, on Level 1, with the adopt provenance", adoptedC is null ? "missing" : string.Join(",", adoptedC.GeometryMetres));
        Check(head.Elements.All(element => element.Id != coreA), "delete adopt: wall A is gone from the head");
        Check(head.Id == ProjectId && Unchanged(project, head, new[] { coreA, coreB }), "every other Core element (the levels) is unchanged by the adopt");
        var projectJson = File.ReadAllText(Path.Combine(store, "project.json"), Utf8);
        var replay = h.Cli("mirror-drift-adopt", store, selectionPath);
        Check(replay.Exit == 0 && Text(replay.Out, "outcome") == "replayed" && Number(replay.Out, "revision") == 2 && File.ReadAllText(Path.Combine(store, "project.json"), Utf8) == projectJson,
            "a replay of the same selection prints replayed and writes nothing", R(replay));
        var stale = h.Cli("mirror-drift", store, snapshot1Path, mirror1, h.NewPath("drift-stale"));
        Check(stale.Exit == 1 && Text(stale.Out, "code") == MirrorDriftResolveCodes.ReportStale, "the pre-adopt mirror (revision 1) is refused stale against the new head", R(stale));

        // ---- Second loop pass: revision-2 mirror with the updated map, journal consumed up to sequence 3 ----
        var snapshot2 = h.Command("p2-16-snapshot-2", "query.snapshot", _ => { });
        if (!Succeeded(snapshot2)) { Check(false, "the query.snapshot after the adopt succeeds", R(snapshot2)); return null; }
        Check(Readback(snapshot2.Out) == Readback(snapshot1.Out), "the Revit side is unchanged by the adopt (same snapshot readback)");
        // The next journal.read (peek, after sequence 3) has no entries: nothing happened in Revit since the adopt.
        var journal2 = Journal(3);
        Check(MirrorDrift.ParseJournal(journal2) is { Entries.Count: 0, AfterSequence: 3, CurrentSequence: 3, Complete: true } && WithoutDiff(journal2) == WithoutDiff(noNews),
            "the fake's journal.read after the adopt (peek, after sequence 3) has no entries: nothing happened in Revit since", Head(journal2));
        var mirror2 = h.Write("mirror-r2", MirrorJson(document, 2, nextMap, levelNames, journal2, 3));
        var drift2Path = h.NewPath("drift-2");
        var drift2 = h.Cli("mirror-drift", store, h.Write("snapshot-2", snapshot2.Out), mirror2, drift2Path);
        if (drift2.Exit != 0 || !File.Exists(drift2Path)) { Check(false, "the second mirror-drift succeeds", R(drift2)); return null; }
        var drift2Text = File.ReadAllText(drift2Path, Utf8);
        using (var parsed = JsonDocument.Parse(drift2Text))
        {
            var reportElement = parsed.RootElement.GetProperty("report");
            var summary = reportElement.GetProperty("summary");
            Check(summary.GetProperty("drift").GetInt32() == 0 && reportElement.GetProperty("findings").GetArrayLength() == 0 && summary.GetProperty("unchanged").GetInt32() == head.Elements.Length
                && summary.GetProperty("out_of_scope").GetInt32() == 0 && summary.GetProperty("not_comparable").GetInt32() == 0
                && parsed.RootElement.GetProperty("resolution").GetProperty("proposals").GetArrayLength() == 0 && parsed.RootElement.GetProperty("core_store").GetProperty("revision").GetInt32() == 2,
                "the second mirror-drift reports no drift: every head element (B, C, levels) unchanged, no proposals, store at revision 2", summary.GetRawText());
            var evidence = reportElement.GetProperty("evidence");
            Check(!evidence.GetProperty("incomplete").GetBoolean() && evidence.GetProperty("notes").GetArrayLength() == 0, "the second pass journal evidence is complete with no notes", evidence.GetRawText());
        }
        Check(Number(drift2.Out, "drift") == 0 && Number(drift2.Out, "proposals") == 0, "the second mirror-drift prints drift 0 and proposals 0", R(drift2));
        Check(uidA != uidB && uidC != uidA && uidC != uidB, "three distinct walls were created");

        // ---- The fake's journal.read options: paging, baseline moves only without peek, after_sequence bound ----
        var page1Reply = Journal(0, maxEntries: 2);
        var page1 = MirrorDrift.ParseJournal(page1Reply);
        var page2 = MirrorDrift.ParseJournal(Journal(2, maxEntries: 2));
        Check(page1.Entries.Select(entry => entry.Sequence).SequenceEqual(new long[] { 1, 2 }) && page1.HasMore && page1.Complete
            && page2.Entries.Select(entry => entry.Sequence).SequenceEqual(new long[] { 3 }) && !page2.HasMore && page2.AfterSequence == 2,
            "max_entries 2 pages the journal: sequences 1-2 with has_more, then 3 from after_sequence 2");
        Check(Member(page1Reply, "next_after_sequence") == 2, "a capped reply's next_after_sequence is its last entry's sequence");
        var consume = Journal(null, peek: false);
        Check(MirrorDrift.ParseJournal(consume) is { Entries.Count: 3, Peek: false, AfterSequence: 0 } && Member(consume, "baseline_sequence") == 0 && Flag(consume, "baseline_existed") == false,
            "a read without peek and without after_sequence starts at the (absent) baseline: all three entries, baseline_existed false", Head(consume));
        var after = Journal(null, peek: false);
        Check(MirrorDrift.ParseJournal(after) is { Entries.Count: 0, AfterSequence: 3, CurrentSequence: 3 } && Member(after, "baseline_sequence") == 3 && Flag(after, "baseline_existed") == true,
            "the next read without peek starts at the moved baseline (sequence 3): no entries, baseline_existed true", Head(after));
        // Duplicate option names are refused like MirrorJournalReadOptions.Parse, and the fake keeps serving (next read).
        var duplicate = h.Raw("{\"DocumentPath\":" + JsonSerializer.Serialize(document) + ",\"Operation\":\"journal.read\",\"UniqueId\":null,\"Metres\":[],\"Journal\":{\"peek\":true,\"peek\":true}}");
        replies.Append(duplicate).Append('\n');
        Check(Text(duplicate, "status") == "failed" && Text(duplicate, "code") == "journal_options_invalid duplicate peek", "a Journal with a duplicate member answers journal_options_invalid duplicate peek", duplicate);
        var past = Journal(4);
        Check(Text(past, "status") == "failed" && Text(past, "code") == "journal_after_sequence_invalid", "after_sequence past the journal's last sequence is refused journal_after_sequence_invalid like JournalRecorder", past);

        // ---- The fake add-in served exactly the expected requests and exited by itself ----
        var (finished, how) = h.Finish();
        Check(finished, "the fake add-in exits 0 after exactly " + JournalRequests.Length + " requests", how);
        var received = h.Received();
        Check(received.SequenceEqual(JournalRequests), "the fake add-in received the expected operation ids in order", string.Join(",", received));
        // A journal read with no fake listening answers the wire-failure marker within the 5 s connect bound, no throw.
        var clock = Stopwatch.StartNew();
        var gone = h.Journal(0);
        clock.Stop();
        Check(gone.StartsWith("<wire failed: ", StringComparison.Ordinal) && clock.Elapsed < TimeSpan.FromSeconds(6.5),
            "a journal read after the fake add-in exited answers <wire failed: ...> within about 6 s", gone + " after " + clock.Elapsed.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture) + " s");
        return new Loop(Readback(snapshot0.Out), Readback(snapshot1.Out), drift1Text, selectionText, adopt.Out, projectJson, Readback(snapshot2.Out), drift2Text, replies.ToString());
    }

    // P2-18 review: the fake executor in process (dot-sourced into one pwsh), for branches the pipe loop does not reach:
    // -ExternalEdits with no ids is off (an after_sequence is ignored, as without the option); option names are exact
    // case, a non-object Journal and duplicate names are refused with MirrorJournalReadOptions.Parse's codes (no throw);
    // a dry run of an external id records nothing, a replay records nothing more, and element.set_parameter under an
    // external id answers fake_external_unsupported.
    const string OptionScript = """
        param([string]$Executor, [string]$DocumentUid)
        $ErrorActionPreference = 'Stop'
        . $Executor
        $document = '/fake/Drift-Options.rvt'
        function Line([string]$Journal) { '{"DocumentPath":"' + $document + '","Operation":"journal.read","UniqueId":null,"Metres":[],"Journal":' + $Journal + '}' }
        function Env([string]$Id, [string]$Command, [string]$Arguments) { '{"protocol_version":1,"operation_id":"' + $Id + '","document":{"path":"' + $document + '","unique_id":"' + $DocumentUid + '"},"command":"' + $Command + '","args":' + $Arguments + '}' }
        function Wire($State, [string]$Line) { try { Invoke-FakeRevitWire $State $Line } catch { '<threw: ' + $_.Exception.Message + '>' } }
        function Member([string]$Reply, [string]$Name) { try { $value = ($Reply | ConvertFrom-Json).$Name; if ($null -eq $value) { '' } else { [string]$value } } catch { $Reply } }
        $r = [ordered]@{}
        foreach ($case in @(@{ Key = 'empty_array'; Ids = [string[]]@() }, @{ Key = 'empty_string'; Ids = [string[]]@('') }, @{ Key = 'blank'; Ids = [string[]]@(' ', '') })) {
            $s = New-FakeRevitState $DocumentUid @{} $case.Ids
            $reply = Wire $s (Line '{"peek":true,"after_sequence":5}')
            $r[$case.Key] = (Member $reply 'status') + '/' + $(try { [string]($reply | ConvertFrom-Json).report.after_sequence } catch { $reply }) + '/' + [string]($null -eq $s.ExternalEdits)
        }
        $s = New-FakeRevitState $DocumentUid @{} @('ext-move', 'ext-delete', 'ext-param')
        $r.case_name = Member (Wire $s (Line '{"Peek":true}')) 'code'
        $r.non_object = Member (Wire $s (Line '5')) 'code'
        $r.duplicate = Member (Wire $s (Line '{"peek":true,"peek":false}')) 'code'
        $r.after_refusals = Member (Wire $s (Line '{"peek":true}')) 'status'
        $wall = Invoke-FakeRevitCommand $s (Env 'seed-wall' 'wall.create' '{"level":"L1","type":"T1","height_mm":3000,"curve":{"kind":"line","start":[0,0],"end":[1000,0]}}')
        $uid = [string]@(($wall | ConvertFrom-Json).created)[0]
        $dry = Invoke-FakeRevitCommand $s (Env 'ext-delete' 'element.delete' ('{"element_uids":["' + $uid + '"],"dry_run":true}'))
        $r.dry = (Member $dry 'status') + '/' + $s.Journal.Count
        $move = Env 'ext-move' 'element.move' ('{"element_uids":["' + $uid + '"],"vector_mm":[500,0,0]}')
        $first = Invoke-FakeRevitCommand $s $move
        $again = Invoke-FakeRevitCommand $s $move
        $r.replay = (Member $first 'status') + '/' + [string]($again | ConvertFrom-Json).receipt.replayed + '/' + $s.Journal.Count
        $param = Invoke-FakeRevitCommand $s (Env 'ext-param' 'element.set_parameter' ('{"element_uid":"' + $uid + '","parameter":{"name":"Comments"},"value":{"kind":"text","text":"x"}}'))
        $r.set_parameter = (Member $param 'code') + '/' + $s.Journal.Count + '/' + $s.SkippedAddIn
        $r | ConvertTo-Json -Compress
        """;

    static void FakeOptionChecks(string root, string pwsh)
    {
        void Check(bool condition, string name, string detail = "") => MirrorDriftLoopChecks.Check(condition, "fake options: " + name, detail);
        var scratch = Path.Combine(Path.GetTempPath(), "bim-drift-options-" + Guid.NewGuid().ToString("N"));
        Temporary.Add(scratch);
        Directory.CreateDirectory(scratch);
        var script = Path.Combine(scratch, "options.ps1");
        File.WriteAllText(script, OptionScript, Utf8);
        var start = new ProcessStartInfo(pwsh) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = Utf8 };
        foreach (var argument in new[] { "-NoProfile", "-File", script, "-Executor", Path.Combine(root, "tests", "integration", "fake-revit-command-executor.ps1"), "-DocumentUid", DocumentUid }) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("pwsh did not start");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(CallTimeoutMs)) { Kill(process); Check(false, "the in-process option script finishes", "timed out"); return; }
        process.WaitForExit();
        var output = stdout.Result.Trim();
        if (process.ExitCode != 0 || !output.StartsWith('{')) { Check(false, "the in-process option script runs", "exit " + process.ExitCode + " " + output + " " + stderr.Result.ReplaceLineEndings(" ")); return; }
        using var parsed = JsonDocument.Parse(output);
        string R(string name) => parsed.RootElement.TryGetProperty(name, out var value) ? value.GetString() ?? "" : "<missing>";
        foreach (var key in new[] { "empty_array", "empty_string", "blank" })
            Check(R(key) == "succeeded/0/True", "-ExternalEdits with no ids (" + key + ") is off: after_sequence 5 ignored as without the option", R(key));
        Check(R("case_name") == "journal_options_invalid Peek", "option names are exact case: Peek is refused journal_options_invalid Peek", R("case_name"));
        Check(R("non_object") == "journal_options_invalid options must be an object", "a non-object Journal (5) is refused journal_options_invalid options must be an object", R("non_object"));
        Check(R("duplicate") == "journal_options_invalid duplicate peek", "a duplicate option name is a typed refusal, not a throw", R("duplicate"));
        Check(R("after_refusals") == "succeeded", "the fake answers a valid read after the refusals", R("after_refusals"));
        Check(R("dry") == "succeeded/0", "a dry run under an external id records no journal entry", R("dry"));
        Check(R("replay") == "succeeded/True/1", "an external move and its replay leave exactly one journal entry (the replay is flagged replayed)", R("replay"));
        Check(R("set_parameter") == "fake_external_unsupported/1/1", "element.set_parameter under an external id answers fake_external_unsupported and records nothing", R("set_parameter"));
    }

    // P2-20: the fake executor in process, for the journal.read report.diff. With -ExternalEdits the fake's diff must be
    // MirrorSnapshotDiffer.Compare over the same before/after snapshots (its query.snapshot readbacks): a baseline read
    // (non-peek, no baseline: every element added), six external edits (move wall B 333.3333 mm, which also moves its
    // hosted door; create wall C; delete straight wall A and the curved, unmapped wall D; a 0.0004 mm nudge of wall E,
    // within the differ's 1e-3 mm tolerance, and a 0.002 mm nudge of wall F, beyond it), then a peek read, a non-peek read
    // and a read after the moved baseline (empty diff), all under de-DE as the current culture. Each reply is compared
    // whole with RevitJournalQuery.RawRead over a Core MirrorJournal and tracker holding the same changes. A
    // SnapshotUnstable run compares the diff of its two stored baselines (the unmapped entry's detail changes), and
    // hand-built snapshot pairs (diffCases) drive Get-FakeSnapshotDiff directly for the field branches the fake snapshot
    // cannot reach (mapped to unmapped, kind, kind case, geometry length, unnamed geometry, dependencies, reason, category,
    // UniqueId case, duplicate and blank UniqueIds, the tolerance edge), each against MirrorSnapshotDiffer over the same
    // JSON. The fake's tolerance equals MirrorSnapshotDiffer.ToleranceMetres. Without -ExternalEdits the replies are the
    // pre-P2-20 ones, byte for byte (legacy diff: snapshot-order adds, changed always empty).
    const string DiffScript = """
        param([string]$Executor, [string]$DocumentUid, [string]$Cases)
        $ErrorActionPreference = 'Stop'
        . $Executor
        # Culture-independent output: everything below runs with a comma decimal separator as the current culture.
        [Globalization.CultureInfo]::CurrentCulture = [Globalization.CultureInfo]::GetCultureInfo('de-DE')
        $document = '/fake/Drift-Diff.rvt'
        function Line([string]$Journal) { '{"DocumentPath":"' + $document + '","Operation":"journal.read","UniqueId":null,"Metres":[],"Journal":' + $Journal + '}' }
        function Env([string]$Id, [string]$Command, [string]$Arguments) { '{"protocol_version":1,"operation_id":"' + $Id + '","document":{"path":"' + $document + '","unique_id":"' + $DocumentUid + '"},"command":"' + $Command + '","args":' + $Arguments + '}' }
        function Straight($Ax, $Ay, $Bx, $By) { '{"kind":"line","start":[' + $Ax + ',' + $Ay + '],"end":[' + $Bx + ',' + $By + ']}' }
        function Wall([string]$Level, [string]$Curve) { '{"level":"' + $Level + '","type":"T1","height_mm":3000,"curve":' + $Curve + '}' }
        function Ok($State, [string]$Id, [string]$Command, [string]$Arguments) {
            $reply = Invoke-FakeRevitCommand $State (Env $Id $Command $Arguments)
            if (($reply | ConvertFrom-Json).status -ne 'succeeded') { throw "$Id ($Command) did not succeed: $reply" }
            return $reply
        }
        function Created([string]$Reply) { [string]@(($Reply | ConvertFrom-Json).created)[0] }
        function Level($State) { [string]@((Ok $State 'levels' 'query.levels' '{}' | ConvertFrom-Json).readback.levels)[0].unique_id }
        $r = [ordered]@{}
        $s = New-FakeRevitState $DocumentUid @{} @('x-move-b', 'x-wall-c', 'x-delete-a', 'x-delete-d', 'x-nudge-e', 'x-nudge-f')
        $level = Level $s
        $r.a = Created (Ok $s 'wall-a' 'wall.create' (Wall $level (Straight 0 0 5000 0)))
        $r.b = Created (Ok $s 'wall-b' 'wall.create' (Wall $level (Straight 5000 0 5000 4000)))
        $r.d = Created (Ok $s 'wall-d' 'wall.create' (Wall $level '{"kind":"arc","start":[0,-1000],"end":[1000,-1000],"radius_mm":600,"center":[500,-1000]}'))
        $r.e = Created (Ok $s 'wall-e' 'wall.create' (Wall $level (Straight 0 8000 3000 8000)))
        $r.f = Created (Ok $s 'wall-f' 'wall.create' (Wall $level (Straight 0 12000 3000 12000)))
        $r.door = Created (Ok $s 'door-b' 'opening.place' ('{"host_wall_uid":"' + $r.b + '","category":"door","symbol":"S1","position_along_mm":1000}'))
        $r.s0 = Ok $s 'snapshot-0' 'query.snapshot' '{}'
        $r.r0 = Invoke-FakeRevitWire $s (Line 'null')
        $null = Ok $s 'x-move-b' 'element.move' ('{"element_uids":["' + $r.b + '"],"vector_mm":[333.3333,0,0]}')
        $r.c = Created (Ok $s 'x-wall-c' 'wall.create' (Wall $level (Straight 0 4000 5500 4000)))
        $null = Ok $s 'x-delete-a' 'element.delete' ('{"element_uids":["' + $r.a + '"]}')
        $null = Ok $s 'x-delete-d' 'element.delete' ('{"element_uids":["' + $r.d + '"]}')
        $null = Ok $s 'x-nudge-e' 'element.move' ('{"element_uids":["' + $r.e + '"],"vector_mm":[0.0004,0,0]}')
        $null = Ok $s 'x-nudge-f' 'element.move' ('{"element_uids":["' + $r.f + '"],"vector_mm":[0.002,0,0]}')
        $r.s1 = Ok $s 'snapshot-1' 'query.snapshot' '{}'
        $r.r1 = Invoke-FakeRevitWire $s (Line '{"peek":true}')
        $r.r2 = Invoke-FakeRevitWire $s (Line 'null')
        $r.r3 = Invoke-FakeRevitWire $s (Line 'null')
        $t = New-FakeRevitState $DocumentUid
        $tLevel = Level $t
        $r.default_wall = Created (Ok $t 'default-wall' 'wall.create' (Wall $tLevel (Straight 0 0 5000 0)))
        $r.d0 = Invoke-FakeRevitWire $t (Line 'null')
        $null = Ok $t 'default-move' 'element.move' ('{"element_uids":["' + $r.default_wall + '"],"vector_mm":[500,0,0]}')
        $r.d1 = Invoke-FakeRevitWire $t (Line 'null')
        $null = Ok $t 'default-delete' 'element.delete' ('{"element_uids":["' + $r.default_wall + '"]}')
        $r.d2 = Invoke-FakeRevitWire $t (Line '{"peek":true}')
        $r.d3 = Invoke-FakeRevitWire $t (Line 'null')
        # SnapshotUnstable: every snapshot's unmapped entry 'unstable' has a new detail; the two stored baselines are the
        # snapshots the second non-peek read compared.
        $u = New-FakeRevitState $DocumentUid @{ SnapshotUnstable = $true } @('u-move')
        $uLevel = Level $u
        $r.u_wall = Created (Ok $u 'u-wall' 'wall.create' (Wall $uLevel (Straight 0 0 1000 0)))
        $null = Invoke-FakeRevitWire $u (Line 'null')
        $r.u_before = (Get-FakeJournalBaseline $u $DocumentUid $document).Snapshot | ConvertTo-Json -Depth 20 -Compress
        $null = Ok $u 'u-move' 'element.move' ('{"element_uids":["' + $r.u_wall + '"],"vector_mm":[0,250,0]}')
        $r.u_reply = Invoke-FakeRevitWire $u (Line 'null')
        $r.u_after = (Get-FakeJournalBaseline $u $DocumentUid $document).Snapshot | ConvertTo-Json -Depth 20 -Compress
        # Hand-built snapshot pairs straight through Get-FakeSnapshotDiff.
        # (PowerShell names ignore case: $caseDiffs, not a name that would overwrite the $Cases parameter.)
        $caseDiffs = [ordered]@{}
        foreach ($case in @(Get-Content -Raw -LiteralPath $Cases | ConvertFrom-Json -AsHashtable)) { $caseDiffs[[string]$case['name']] = ConvertTo-FakeResponseJson (Get-FakeSnapshotDiff $DocumentUid $case['before'] $case['after']) }
        $r.cases = $caseDiffs | ConvertTo-Json -Compress
        $r.tolerance = ([double]$script:FakeDiffToleranceMetres).ToString('R', [Globalization.CultureInfo]::InvariantCulture)
        $r.culture = [Globalization.CultureInfo]::CurrentCulture.Name + ' ' + (1.5).ToString()
        $r | ConvertTo-Json -Compress
        """;

    static void FakeDiffChecks(string root, string pwsh)
    {
        void Check(bool condition, string name, string detail = "") => MirrorDriftLoopChecks.Check(condition, "fake diff: " + name, detail);
        var scratch = Path.Combine(Path.GetTempPath(), "bim-drift-diff-" + Guid.NewGuid().ToString("N"));
        Temporary.Add(scratch);
        Directory.CreateDirectory(scratch);
        var script = Path.Combine(scratch, "diff.ps1");
        File.WriteAllText(script, DiffScript, Utf8);
        var casesPath = Path.Combine(scratch, "cases.json");
        var cases = DiffCases();
        File.WriteAllText(casesPath, "[" + string.Join(",", cases.Select(item => "{\"name\":\"" + item.Name + "\",\"before\":" + item.Before + ",\"after\":" + item.After + "}")) + "]", Utf8);
        var start = new ProcessStartInfo(pwsh) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = Utf8 };
        foreach (var argument in new[] { "-NoProfile", "-File", script, "-Executor", Path.Combine(root, "tests", "integration", "fake-revit-command-executor.ps1"), "-DocumentUid", DocumentUid, "-Cases", casesPath }) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("pwsh did not start");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(CallTimeoutMs)) { Kill(process); Check(false, "the in-process diff script finishes", "timed out"); return; }
        process.WaitForExit();
        var output = stdout.Result.Trim();
        if (process.ExitCode != 0 || !output.StartsWith('{')) { Check(false, "the in-process diff script runs", "exit " + process.ExitCode + " " + Head(output) + " " + Head(stderr.Result.ReplaceLineEndings(" "))); return; }
        using var parsed = JsonDocument.Parse(output);
        string R(string name) => parsed.RootElement.TryGetProperty(name, out var value) ? value.GetString() ?? "" : "<missing>";
        const string path = "/fake/Drift-Diff.rvt";
        string uidA = R("a"), uidB = R("b"), uidC = R("c"), uidD = R("d"), uidE = R("e"), uidF = R("f"), door = R("door");
        Check(R("culture") == "de-DE 1,5", "the diff script ran with de-DE as the current culture", R("culture"));
        Check(R("tolerance") == MirrorSnapshotDiffer.ToleranceMetres.ToString("R", CultureInfo.InvariantCulture) && MirrorSnapshotDiffer.ToleranceMetres == MirrorSnapshotMapper.ToleranceMm / 1000,
            "the fake's diff tolerance equals MirrorSnapshotDiffer.ToleranceMetres (MirrorSnapshotMapper.ToleranceMm in metres)", R("tolerance") + " vs " + MirrorSnapshotDiffer.ToleranceMetres.ToString("R", CultureInfo.InvariantCulture));
        static MirrorSnapshot Snap(string response) { using var reply = JsonDocument.Parse(response); return MirrorDrift.ParseSnapshot(reply.RootElement.GetProperty("readback").GetRawText()); }
        static long Native(string uid) => long.Parse(uid[(uid.LastIndexOf('-') + 1)..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        var s0 = Snap(R("s0"));
        var s1 = Snap(R("s1"));
        // The production side of the same session: six add-in writes (skipped), the baseline read, six external commits.
        var tick = 0;
        var journal = new MirrorJournal(() => new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddSeconds(++tick));
        var tracker = new MirrorJournalTracker(journal);
        void Record(string name, string[] added, string[] modified, long[] deleted, bool addIn = false) =>
            journal.Record(new MirrorJournalChange(DocumentUid, "TransactionCommitted", new[] { name }, added, modified, deleted, addIn) { DocumentPath = path });
        foreach (var _ in Enumerable.Range(0, 6)) Record("BIM Agentic OS wall.create", new[] { "x" }, Array.Empty<string>(), Array.Empty<long>(), true);
        var p0 = RevitJournalQuery.RawRead(tracker, true, s0, path, new MirrorJournalReadOptions());
        Record("Move", Array.Empty<string>(), new[] { uidB }, Array.Empty<long>());
        Record("Wall", new[] { uidC }, Array.Empty<string>(), Array.Empty<long>());
        Record("Delete", Array.Empty<string>(), Array.Empty<string>(), new[] { Native(uidA) });
        Record("Delete", Array.Empty<string>(), Array.Empty<string>(), new[] { Native(uidD) });
        Record("Move", Array.Empty<string>(), new[] { uidE }, Array.Empty<long>());
        Record("Move", Array.Empty<string>(), new[] { uidF }, Array.Empty<long>());
        var p1 = RevitJournalQuery.RawRead(tracker, true, s1, path, new MirrorJournalReadOptions(null, true));
        var p2 = RevitJournalQuery.RawRead(tracker, true, s1, path, new MirrorJournalReadOptions());
        var p3 = RevitJournalQuery.RawRead(tracker, true, s1, path, new MirrorJournalReadOptions());

        // The production differ over the same snapshots holds what the scenario is about (so the comparisons are not vacuous).
        var expected = MirrorSnapshotDiffer.Compare(s0, s1);
        var changed = expected.Changed.Select(change => change.UniqueId + ":" + string.Join("|", change.Fields.Select(field => field.Field))).ToArray();
        Check(expected.Added.Select(item => item.UniqueId).SequenceEqual(new[] { uidC }) && expected.Removed.Select(item => item.UniqueId + ":" + item.Category).SequenceEqual(new[] { uidA + ":wall", uidD + ":wall" })
            && changed.SequenceEqual(new[] { uidB + ":ax|bx", door + ":ax|bx", uidF + ":ax|bx" }.Order(StringComparer.Ordinal))
            && expected.Changed.Single(change => change.UniqueId == uidB).Fields[0].After == (5333.3333 / 1000).ToString("R", CultureInfo.InvariantCulture),
            "MirrorSnapshotDiffer over the fake's snapshots: C added, A and the curved D removed, B (333.3333 mm) and its door moved (ax, bx), the 0.0004 mm nudge of E within tolerance, the 0.002 mm nudge of F beyond it (ax, bx)", expected.ToJson());
        string Diff(string reply)
        {
            try { using var document = JsonDocument.Parse(reply); return Uniform(document.RootElement.GetProperty("report").GetProperty("diff").GetRawText()); }
            catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException) { return "<no report.diff> " + Head(reply); }
        }
        Check(Diff(R("r0")) == Uniform(MirrorSnapshotDiffer.Compare(null, s0).ToJson()), "the first non-peek read (no baseline): report.diff is MirrorSnapshotDiffer.Compare(null, snapshot 0), every element added in ordinal UniqueId order",
            Diff(R("r0")) + " vs " + MirrorSnapshotDiffer.Compare(null, s0).ToJson());
        Check(Diff(R("r1")) == Uniform(expected.ToJson()), "after the edits (peek): report.diff is MirrorSnapshotDiffer.Compare(snapshot 0, snapshot 1), moved/created/deleted ids and fields in production member order",
            Diff(R("r1")) + " vs " + expected.ToJson());
        Check(Diff(R("r2")) == Uniform(expected.ToJson()), "the peek read kept the baseline: the next non-peek read has the same report.diff", Diff(R("r2")) + " vs " + expected.ToJson());
        Check(Diff(R("r3")) == Uniform(MirrorSnapshotDiffer.Compare(s1, s1).ToJson()), "after the non-peek read the baseline is snapshot 1: report.diff is empty", Diff(R("r3")));
        foreach (var (name, reply, production) in new[] { ("r0", R("r0"), p0), ("r1", R("r1"), p1), ("r2", R("r2"), p2), ("r3", R("r3"), p3) })
            Check(Uniform(reply) == Uniform(production), "reply " + name + " equals RevitJournalQuery.RawRead over the same journal and snapshots, member for member (diff included)", Uniform(reply) + " vs " + Uniform(production));

        // Without -ExternalEdits: the pre-P2-20 reply, byte for byte (legacy diff: adds in snapshot order, changed always empty).
        const string level1 = "0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0-00001001", level2 = "0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0-00001002", wall = "0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0-00001003";
        string Default(int skipped, bool existed, string added, bool peek = false, string removed = "") => "{\"status\":\"succeeded\",\"verification\":\"unverified\",\"attached\":true,\"dropped\":0,\"skipped_add_in\":" + skipped
            + ",\"failures\":0,\"unidentified\":0,\"report\":{\"journal_version\":1,\"document_unique_id\":\"" + DocumentUid + "\",\"document_path\":\"" + path + "\",\"baseline_sequence\":0,\"current_sequence\":0,\"after_sequence\":0,"
            + "\"baseline_existed\":" + (existed ? "true" : "false") + ",\"peek\":" + (peek ? "true" : "false") + ",\"journal_complete\":true,\"failures_since_baseline\":0,\"has_more\":false,\"next_after_sequence\":0,\"entries\":[],"
            + "\"diff\":{\"diff_version\":1,\"document_unique_id\":\"" + DocumentUid + "\",\"added\":[" + added + "],\"removed\":[" + removed + "],\"changed\":[]}}}";
        static string Item(string uid, string category) => "{\"unique_id\":\"" + uid + "\",\"category\":\"" + category + "\"}";
        Check(R("default_wall") == wall, "the default run's wall has the third fake UniqueId", R("default_wall"));
        Check(R("d0") == Default(1, false, Item(level1, "level") + "," + Item(level2, "level") + "," + Item(wall, "wall")), "without -ExternalEdits the first non-peek read is the pre-P2-20 reply byte for byte (every element added, changed empty)", R("d0"));
        Check(R("d1") == Default(2, true, ""), "without -ExternalEdits a read after an add-in move is the pre-P2-20 reply byte for byte (changed stays empty)", R("d1"));
        Check(R("d2") == Default(3, true, "", peek: true, removed: Item(wall, "wall")), "without -ExternalEdits a peek read after an add-in delete is the pre-P2-20 reply byte for byte (removed names the wall)", R("d2"));
        Check(R("d3") == Default(3, true, "", removed: Item(wall, "wall")), "without -ExternalEdits the peek kept the legacy baseline: the next non-peek read is the pre-P2-20 reply byte for byte", R("d3"));

        // SnapshotUnstable: the fake's diff between its two stored baselines is MirrorSnapshotDiffer's over them.
        try
        {
            var before = MirrorDrift.ParseSnapshot(R("u_before"));
            var after = MirrorDrift.ParseSnapshot(R("u_after"));
            var unstable = MirrorSnapshotDiffer.Compare(before, after);
            var fields = unstable.Changed.Select(change => change.UniqueId + ":" + string.Join("|", change.Fields.Select(field => field.Field))).ToArray();
            Check(fields.SequenceEqual(new[] { R("u_wall") + ":ay|by", "unstable:detail" }), "SnapshotUnstable: the differ sees the wall moved (ay, by) and the unmapped entry's detail changed", unstable.ToJson());
            Check(Diff(R("u_reply")) == Uniform(unstable.ToJson()), "SnapshotUnstable: report.diff is MirrorSnapshotDiffer.Compare over the two stored baselines (detail field)", Diff(R("u_reply")) + " vs " + unstable.ToJson());
        }
        catch (ArgumentException error) { Check(false, "SnapshotUnstable: the stored baselines parse as snapshots", error.Message + " | " + Head(R("u_before"))); }

        // Hand-built snapshot pairs: Get-FakeSnapshotDiff equals MirrorSnapshotDiffer over the same JSON.
        JsonDocument? caseReplies = null;
        try { caseReplies = JsonDocument.Parse(R("cases")); } catch (JsonException) { }
        using (caseReplies)
            foreach (var item in cases)
            {
                var fake = caseReplies is not null && caseReplies.RootElement.TryGetProperty(item.Name, out var value) && value.ValueKind == JsonValueKind.String ? Uniform(value.GetString()!) : "<missing> " + Head(R("cases"));
                string production;
                try { production = MirrorSnapshotDiffer.Compare(MirrorDrift.ParseSnapshot(item.Before), MirrorDrift.ParseSnapshot(item.After)).ToJson(); }
                catch (ArgumentException error) { production = "<differ refused: " + error.Message + ">"; }
                Check(production.Contains("\"changed\":[{", StringComparison.Ordinal) || production.Contains("\"added\":[{", StringComparison.Ordinal), "case " + item.Name + ": the differ reports a change (the case is not vacuous)", production);
                Check(fake == Uniform(production), "case " + item.Name + ": Get-FakeSnapshotDiff equals MirrorSnapshotDiffer.Compare over the same snapshots", fake + " vs " + production);
            }
    }

    // P2-22: the -ExternalEdits fake keeps one journal.read baseline per (document UniqueId, path), as
    // MirrorJournalTracker does (both compared ignoring case), so switching the fake's document never diffs against
    // another document's snapshot. One fake state, in process: document A is read (baseline), an external move under A,
    // a first read of document B (no baseline of its own: baseline_existed false, every element added, no entries), a
    // peek of A (still A's baseline and A's entry), an external move under B, non-peek reads of A and B (each its own
    // entry and baseline), a peek of A under an upper-case path (same key), then the fake's DocumentUid switched (a new
    // document at path A: no baseline), an external move under it, its second read, and back to the first UniqueId
    // (A's own baseline, not the other document's entry). Every reply equals RevitJournalQuery.RawRead over one Core
    // MirrorJournalTracker fed the same journal changes and snapshots, member for member (diff included).
    const string OtherDocumentUid = "5e1f0a2b-3c4d-4e5f-8a9b-0c1d2e3f4a5b-0000e2e2";

    const string BaselineScript = """
        param([string]$Executor, [string]$DocumentUid, [string]$OtherUid)
        $ErrorActionPreference = 'Stop'
        . $Executor
        $a = '/fake/Drift-Doc-A.rvt'; $b = '/fake/Drift-Doc-B.rvt'
        function Line([string]$Path, [string]$Journal) { '{"DocumentPath":"' + $Path + '","Operation":"journal.read","UniqueId":null,"Metres":[],"Journal":' + $Journal + '}' }
        function Env([string]$Path, [string]$Id, [string]$Command, [string]$Arguments) { '{"protocol_version":1,"operation_id":"' + $Id + '","document":{"path":"' + $Path + '","unique_id":"' + $DocumentUid + '"},"command":"' + $Command + '","args":' + $Arguments + '}' }
        function Ok($State, [string]$Path, [string]$Id, [string]$Command, [string]$Arguments) {
            $reply = Invoke-FakeRevitCommand $State (Env $Path $Id $Command $Arguments)
            if (($reply | ConvertFrom-Json).status -ne 'succeeded') { throw "$Id ($Command) did not succeed: $reply" }
            return $reply
        }
        function Wire($State, [string]$Line) { try { Invoke-FakeRevitWire $State $Line } catch { '<threw: ' + $_.Exception.Message + '>' } }
        function MoveWall($State, [string]$Path, [string]$Id, [string]$Uid, [string]$Vector) { $null = Ok $State $Path $Id 'element.move' ('{"element_uids":["' + $Uid + '"],"vector_mm":' + $Vector + '}') }
        $r = [ordered]@{}
        $s = New-FakeRevitState $DocumentUid @{} @('x-move-a', 'x-move-b', 'x-move-u', 'x-move-c')
        $level = [string]@((Ok $s $a 'levels' 'query.levels' '{}' | ConvertFrom-Json).readback.levels)[0].unique_id
        $r.wall = [string]@((Ok $s $a 'wall-1' 'wall.create' ('{"level":"' + $level + '","type":"T1","height_mm":3000,"curve":{"kind":"line","start":[0,0],"end":[5000,0]}}') | ConvertFrom-Json).created)[0]
        $r.s0 = Ok $s $a 'snapshot-0' 'query.snapshot' '{}'
        $r.a0 = Wire $s (Line $a 'null')
        MoveWall $s $a 'x-move-a' $r.wall '[250,0,0]'
        $r.s1 = Ok $s $b 'snapshot-1' 'query.snapshot' '{}'
        $r.b0 = Wire $s (Line $b 'null')
        $r.a1 = Wire $s (Line $a '{"peek":true}')
        MoveWall $s $b 'x-move-b' $r.wall '[0,400,0]'
        $r.s2 = Ok $s $a 'snapshot-2' 'query.snapshot' '{}'
        $r.a2 = Wire $s (Line $a 'null')
        $r.b1 = Wire $s (Line $b 'null')
        $r.a3 = Wire $s (Line $a.ToUpperInvariant() '{"peek":true}')
        # Test-only lever: the fake has no document.open, so the open document's UniqueId is switched on the state itself.
        $s.DocumentUid = $OtherUid
        $r.su0 = Ok $s $a 'snapshot-u0' 'query.snapshot' '{}'
        $r.u0 = Wire $s (Line $a 'null')
        MoveWall $s $a 'x-move-u' $r.wall '[100,0,0]'
        $r.su1 = Ok $s $a 'snapshot-u1' 'query.snapshot' '{}'
        $r.u1 = Wire $s (Line $a 'null')
        $s.DocumentUid = $DocumentUid
        $r.s3 = Ok $s $a 'snapshot-3' 'query.snapshot' '{}'
        $r.a4 = Wire $s (Line $a 'null')
        # The entry filter ignores the path's case: a peek from sequence 0 under the upper-case path lists A's entry 1.
        $r.a5 = Wire $s (Line $a.ToUpperInvariant() '{"peek":true,"after_sequence":0}')
        # The baseline key ignores the UniqueId's case: the upper-cased UniqueId is A's document (its baseline, its entries).
        $s.DocumentUid = $DocumentUid.ToUpperInvariant()
        MoveWall $s $a 'x-move-c' $r.wall '[0,-100,0]'
        $r.s4 = Ok $s $a 'snapshot-4' 'query.snapshot' '{}'
        $r.a6 = Wire $s (Line $a 'null')
        $r | ConvertTo-Json -Compress
        """;

    static void FakeBaselineChecks(string root, string pwsh)
    {
        void Check(bool condition, string name, string detail = "") => MirrorDriftLoopChecks.Check(condition, "fake baseline: " + name, detail);
        var scratch = Path.Combine(Path.GetTempPath(), "bim-drift-baseline-" + Guid.NewGuid().ToString("N"));
        Temporary.Add(scratch);
        Directory.CreateDirectory(scratch);
        var script = Path.Combine(scratch, "baseline.ps1");
        File.WriteAllText(script, BaselineScript, Utf8);
        var start = new ProcessStartInfo(pwsh) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = Utf8 };
        foreach (var argument in new[] { "-NoProfile", "-File", script, "-Executor", Path.Combine(root, "tests", "integration", "fake-revit-command-executor.ps1"), "-DocumentUid", DocumentUid, "-OtherUid", OtherDocumentUid }) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("pwsh did not start");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(CallTimeoutMs)) { Kill(process); Check(false, "the in-process baseline script finishes", "timed out"); return; }
        process.WaitForExit();
        var output = stdout.Result.Trim();
        if (process.ExitCode != 0 || !output.StartsWith('{')) { Check(false, "the in-process baseline script runs", "exit " + process.ExitCode + " " + Head(output) + " " + Head(stderr.Result.ReplaceLineEndings(" "))); return; }
        using var parsed = JsonDocument.Parse(output);
        string R(string name) => parsed.RootElement.TryGetProperty(name, out var value) ? value.GetString() ?? "" : "<missing>";
        const string a = "/fake/Drift-Doc-A.rvt", b = "/fake/Drift-Doc-B.rvt";
        var wall = R("wall");
        static MirrorSnapshot Snap(string response) { using var reply = JsonDocument.Parse(response); return MirrorDrift.ParseSnapshot(reply.RootElement.GetProperty("readback").GetRawText()); }
        MirrorSnapshot s0, s1, s2, su0, su1, s3, s4;
        try { (s0, s1, s2, su0, su1, s3, s4) = (Snap(R("s0")), Snap(R("s1")), Snap(R("s2")), Snap(R("su0")), Snap(R("su1")), Snap(R("s3")), Snap(R("s4"))); }
        catch (Exception error) when (error is JsonException or ArgumentException or KeyNotFoundException or InvalidOperationException) { Check(false, "the fake's query.snapshot readbacks parse as snapshots", error.Message + " | " + Head(output)); return; }
        Check(su0.DocumentUid == OtherDocumentUid && s3.DocumentUid == DocumentUid, "the snapshots after the UniqueId switch name the other document, and the first one again after switching back", su0.DocumentUid + " / " + s3.DocumentUid);

        // The production side: one Core journal and tracker, the same add-in write (skipped), external commits and reads.
        var tick = 0;
        var journal = new MirrorJournal(() => new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddSeconds(++tick));
        var tracker = new MirrorJournalTracker(journal);
        void Record(string uid, string path, string name, string[] modified, bool addIn = false) =>
            journal.Record(new MirrorJournalChange(uid, "TransactionCommitted", new[] { name }, addIn ? new[] { "x" } : Array.Empty<string>(), modified, Array.Empty<long>(), addIn) { DocumentPath = path });
        string Read(MirrorSnapshot snapshot, string path, bool peek = false, long? after = null) => RevitJournalQuery.RawRead(tracker, true, snapshot, path, new MirrorJournalReadOptions(after, peek));
        Record(DocumentUid, a, "BIM Agentic OS wall.create", Array.Empty<string>(), addIn: true);
        var production = new Dictionary<string, string>();
        production["a0"] = Read(s0, a);
        Record(DocumentUid, a, "Move", new[] { wall });
        production["b0"] = Read(s1, b);
        production["a1"] = Read(s1, a, peek: true);
        Record(DocumentUid, b, "Move", new[] { wall });
        production["a2"] = Read(s2, a);
        production["b1"] = Read(s2, b);
        production["a3"] = Read(s2, a.ToUpperInvariant(), peek: true);
        production["u0"] = Read(su0, a);
        Record(OtherDocumentUid, a, "Move", new[] { wall });
        production["u1"] = Read(su1, a);
        production["a4"] = Read(s3, a);
        production["a5"] = Read(s3, a.ToUpperInvariant(), peek: true, after: 0);
        Record(DocumentUid.ToUpperInvariant(), a, "Move", new[] { wall });
        production["a6"] = Read(s4, a);

        // What each read is about, from the fake's reply: document, baseline_existed, baseline_sequence, entry sequences.
        string Shape(string reply)
        {
            try
            {
                using var document = JsonDocument.Parse(reply);
                var report = document.RootElement.GetProperty("report");
                return report.GetProperty("document_unique_id").GetString()![^4..] + " existed=" + report.GetProperty("baseline_existed").GetBoolean().ToString().ToLowerInvariant()
                    + " since=" + report.GetProperty("baseline_sequence").GetInt64().ToString(CultureInfo.InvariantCulture)
                    + " entries=[" + string.Join(",", report.GetProperty("entries").EnumerateArray().Select(entry => entry.GetProperty("sequence").GetInt64().ToString(CultureInfo.InvariantCulture))) + "]";
            }
            catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or ArgumentException) { return "<no report> " + Head(reply); }
        }
        string Diff(string reply)
        {
            try { using var document = JsonDocument.Parse(reply); return Uniform(document.RootElement.GetProperty("report").GetProperty("diff").GetRawText()); }
            catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException) { return "<no report.diff> " + Head(reply); }
        }
        // The differ holds a change for the reads that compare two different states (the diff checks are not vacuous).
        Check(MirrorSnapshotDiffer.Compare(s0, s1).Changed.Count == 1 && MirrorSnapshotDiffer.Compare(s1, s2).Changed.Count == 1 && MirrorSnapshotDiffer.Compare(s0, s2).Changed.Count == 1
            && MirrorSnapshotDiffer.Compare(su0, su1).Changed.Count == 1 && MirrorSnapshotDiffer.Compare(s2, s3).Changed.Count == 1 && MirrorSnapshotDiffer.Compare(s3, s4).Changed.Count == 1, "MirrorSnapshotDiffer sees the wall moved between each pair of snapshots the reads compare",
            MirrorSnapshotDiffer.Compare(s0, s1).ToJson() + " | " + MirrorSnapshotDiffer.Compare(s2, s3).ToJson());
        var cases = new (string Name, string Shape, MirrorSnapshot? Before, MirrorSnapshot After, string What)[]
        {
            ("a0", "e2e1 existed=false since=0 entries=[]", null, s0, "the first read of document A: no baseline, every element added"),
            ("b0", "e2e1 existed=false since=0 entries=[]", null, s1, "the first read of document B after A's baseline and A's external move: B has no baseline of its own (not A's), every element added, A's entry not listed"),
            ("a1", "e2e1 existed=true since=0 entries=[1]", s0, s1, "a peek of A after B's first read: still A's own baseline (snapshot 0, sequence 0) and A's entry"),
            ("a2", "e2e1 existed=true since=0 entries=[1]", s0, s2, "a non-peek read of A after B's external move: A's baseline, only A's entry"),
            ("b1", "e2e1 existed=true since=1 entries=[2]", s1, s2, "the second read of B: B's own baseline (snapshot 1, sequence 1), only B's entry"),
            ("a3", "e2e1 existed=true since=2 entries=[]", s2, s2, "a peek of A under the upper-case path: the same baseline key (case ignored), empty diff"),
            ("u0", "e2e2 existed=false since=0 entries=[]", null, su0, "the first read after the fake's document UniqueId changed at path A: no baseline for that document, every element added"),
            ("u1", "e2e2 existed=true since=2 entries=[3]", su0, su1, "the second read of the other document: its own baseline and its own entry"),
            ("a4", "e2e1 existed=true since=2 entries=[]", s2, s3, "back to the first UniqueId at path A: A's own baseline (snapshot 2, sequence 2), the other document's entry not listed"),
            ("a5", "e2e1 existed=true since=3 entries=[1]", s3, s3, "a peek from sequence 0 under the upper-case path: the entry filter ignores the path's case and lists A's entry 1"),
            ("a6", "E2E1 existed=true since=3 entries=[4]", s3, s4, "a read with the fake's UniqueId upper-cased: the same document (case ignored), A's baseline (snapshot 3, sequence 3) and the entry recorded under that UniqueId"),
        };
        foreach (var (name, shape, before, after, what) in cases)
        {
            var reply = R(name);
            Check(Shape(reply) == shape, "reply " + name + ": " + what + " (" + shape + ")", Shape(reply));
            var expected = Uniform(MirrorSnapshotDiffer.Compare(before, after).ToJson());
            Check(Diff(reply) == expected, "reply " + name + ": report.diff is MirrorSnapshotDiffer.Compare over that document's own baseline", Diff(reply) + " vs " + expected);
            Check(Uniform(reply) == Uniform(production[name]), "reply " + name + " equals RevitJournalQuery.RawRead over one two-document Core tracker, member for member (diff included)", Uniform(reply) + " vs " + Uniform(production[name]));
        }
    }

    // P2-23: the -ExternalEdits fake counts recorder failures as MirrorJournal.RecordFailure does and reports them per
    // (document UniqueId, path) baseline as MirrorJournalTracker does: failures is the running total, failures_since_baseline
    // the total minus the count stored with that document's baseline (all of them when it has none), and journal_complete
    // false while that difference is above zero. The test-only lever Add-FakeRecorderFailure injects them (and refuses a
    // state without -ExternalEdits, whose replies stay the pre-P2-18 ones). One fake state, in process: A is read (no
    // failure), one failure, a peek of A and a first read of B (both count it), two reads of A (the first stores the count,
    // the second is complete), a peek of B, two more failures and an external move under A, a read of A under the
    // upper-case path (the same baseline), a peek of A from sequence 0, a read of B, then the fake's DocumentUid switched (no
    // baseline: every failure so far) and its peek after a read. Every reply equals RevitJournalQuery.RawRead over one Core
    // MirrorJournalTracker given the same journal changes, RecordFailure calls and snapshots, member for member.
    const string FailureScript = """
        param([string]$Executor, [string]$DocumentUid, [string]$OtherUid)
        $ErrorActionPreference = 'Stop'
        . $Executor
        $a = '/fake/Drift-Doc-A.rvt'; $b = '/fake/Drift-Doc-B.rvt'
        function Line([string]$Path, [string]$Journal) { '{"DocumentPath":"' + $Path + '","Operation":"journal.read","UniqueId":null,"Metres":[],"Journal":' + $Journal + '}' }
        function Env([string]$Path, [string]$Id, [string]$Command, [string]$Arguments) { '{"protocol_version":1,"operation_id":"' + $Id + '","document":{"path":"' + $Path + '","unique_id":"' + $DocumentUid + '"},"command":"' + $Command + '","args":' + $Arguments + '}' }
        function Ok($State, [string]$Path, [string]$Id, [string]$Command, [string]$Arguments) {
            $reply = Invoke-FakeRevitCommand $State (Env $Path $Id $Command $Arguments)
            if (($reply | ConvertFrom-Json).status -ne 'succeeded') { throw "$Id ($Command) did not succeed: $reply" }
            return $reply
        }
        function Wire($State, [string]$Line) { try { Invoke-FakeRevitWire $State $Line } catch { '<threw: ' + $_.Exception.Message + '>' } }
        $r = [ordered]@{}
        $s = New-FakeRevitState $DocumentUid @{} @('x-move-a')
        $level = [string]@((Ok $s $a 'levels' 'query.levels' '{}' | ConvertFrom-Json).readback.levels)[0].unique_id
        $r.wall = [string]@((Ok $s $a 'wall-1' 'wall.create' ('{"level":"' + $level + '","type":"T1","height_mm":3000,"curve":{"kind":"line","start":[0,0],"end":[5000,0]}}') | ConvertFrom-Json).created)[0]
        $r.s0 = Ok $s $a 'snapshot-0' 'query.snapshot' '{}'
        $r.a0 = Wire $s (Line $a 'null')
        Add-FakeRecorderFailure $s
        $r.a1 = Wire $s (Line $a '{"peek":true}')
        $r.b0 = Wire $s (Line $b 'null')
        $r.a2 = Wire $s (Line $a 'null')
        $r.a3 = Wire $s (Line $a 'null')
        $r.b1 = Wire $s (Line $b '{"peek":true}')
        Add-FakeRecorderFailure $s 2
        $null = Ok $s $a 'x-move-a' 'element.move' ('{"element_uids":["' + $r.wall + '"],"vector_mm":[250,0,0]}')
        $r.s1 = Ok $s $a 'snapshot-1' 'query.snapshot' '{}'
        $r.a4 = Wire $s (Line $a.ToUpperInvariant() 'null')
        $r.a5 = Wire $s (Line $a '{"peek":true,"after_sequence":0}')
        $r.b2 = Wire $s (Line $b 'null')
        # Test-only lever: the fake has no document.open, so the open document's UniqueId is switched on the state itself.
        $s.DocumentUid = $OtherUid
        $r.su0 = Ok $s $a 'snapshot-u0' 'query.snapshot' '{}'
        $r.u0 = Wire $s (Line $a 'null')
        $r.u1 = Wire $s (Line $a '{"peek":true}')
        # Without -ExternalEdits the lever is refused, so a legacy reply can never carry a failure.
        $legacy = New-FakeRevitState $DocumentUid
        $r.legacy = try { Add-FakeRecorderFailure $legacy; 'accepted' } catch { 'refused: ' + $_.Exception.Message }
        $r.legacy_read = Wire $legacy (Line $a 'null')
        $r | ConvertTo-Json -Compress
        """;

    static void FakeFailureChecks(string root, string pwsh)
    {
        void Check(bool condition, string name, string detail = "") => MirrorDriftLoopChecks.Check(condition, "fake failures: " + name, detail);
        var scratch = Path.Combine(Path.GetTempPath(), "bim-drift-failures-" + Guid.NewGuid().ToString("N"));
        Temporary.Add(scratch);
        Directory.CreateDirectory(scratch);
        var script = Path.Combine(scratch, "failures.ps1");
        File.WriteAllText(script, FailureScript, Utf8);
        var start = new ProcessStartInfo(pwsh) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = Utf8 };
        foreach (var argument in new[] { "-NoProfile", "-File", script, "-Executor", Path.Combine(root, "tests", "integration", "fake-revit-command-executor.ps1"), "-DocumentUid", DocumentUid, "-OtherUid", OtherDocumentUid }) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("pwsh did not start");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(CallTimeoutMs)) { Kill(process); Check(false, "the in-process failure script finishes", "timed out"); return; }
        process.WaitForExit();
        var output = stdout.Result.Trim();
        if (process.ExitCode != 0 || !output.StartsWith('{')) { Check(false, "the in-process failure script runs (Add-FakeRecorderFailure injects a recorder failure)", "exit " + process.ExitCode + " " + Head(output) + " " + Head(stderr.Result.ReplaceLineEndings(" "))); return; }
        using var parsed = JsonDocument.Parse(output);
        string R(string name) => parsed.RootElement.TryGetProperty(name, out var value) ? value.GetString() ?? "" : "<missing>";
        const string a = "/fake/Drift-Doc-A.rvt", b = "/fake/Drift-Doc-B.rvt";
        var wall = R("wall");
        static MirrorSnapshot Snap(string response) { using var reply = JsonDocument.Parse(response); return MirrorDrift.ParseSnapshot(reply.RootElement.GetProperty("readback").GetRawText()); }
        MirrorSnapshot s0, s1, su0;
        try { (s0, s1, su0) = (Snap(R("s0")), Snap(R("s1")), Snap(R("su0"))); }
        catch (Exception error) when (error is JsonException or ArgumentException or KeyNotFoundException or InvalidOperationException) { Check(false, "the fake's query.snapshot readbacks parse as snapshots", error.Message + " | " + Head(output)); return; }
        Check(su0.DocumentUid == OtherDocumentUid, "the snapshot after the UniqueId switch names the other document", su0.DocumentUid);
        Check(R("legacy").StartsWith("refused: ", StringComparison.Ordinal), "Add-FakeRecorderFailure refuses a state without -ExternalEdits", R("legacy"));
        Check(R("legacy_read").Contains("\"failures\":0,", StringComparison.Ordinal) && R("legacy_read").Contains("\"journal_complete\":true,\"failures_since_baseline\":0,", StringComparison.Ordinal),
            "a legacy state's reply after the refused lever still reports no failure", R("legacy_read"));

        // The production side: one Core journal and tracker, the same add-in write (skipped), failures, commit and reads.
        var tick = 0;
        var journal = new MirrorJournal(() => new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddSeconds(++tick));
        var tracker = new MirrorJournalTracker(journal);
        void Record(string uid, string path, string name, string[] modified, bool addIn = false) =>
            journal.Record(new MirrorJournalChange(uid, "TransactionCommitted", new[] { name }, addIn ? new[] { "x" } : Array.Empty<string>(), modified, Array.Empty<long>(), addIn) { DocumentPath = path });
        string Read(MirrorSnapshot snapshot, string path, bool peek = false, long? after = null) => RevitJournalQuery.RawRead(tracker, true, snapshot, path, new MirrorJournalReadOptions(after, peek));
        Record(DocumentUid, a, "BIM Agentic OS wall.create", Array.Empty<string>(), addIn: true);
        var production = new Dictionary<string, string>();
        production["a0"] = Read(s0, a);
        journal.RecordFailure();
        production["a1"] = Read(s0, a, peek: true);
        production["b0"] = Read(s0, b);
        production["a2"] = Read(s0, a);
        production["a3"] = Read(s0, a);
        production["b1"] = Read(s0, b, peek: true);
        journal.RecordFailure();
        journal.RecordFailure();
        Record(DocumentUid, a, "Move", new[] { wall });
        production["a4"] = Read(s1, a.ToUpperInvariant());
        production["a5"] = Read(s1, a, peek: true, after: 0);
        production["b2"] = Read(s1, b);
        production["u0"] = Read(su0, a);
        production["u1"] = Read(su0, a, peek: true);

        // What each read says about failures, from the fake's reply.
        string Shape(string reply)
        {
            try
            {
                using var document = JsonDocument.Parse(reply);
                var top = document.RootElement;
                var report = top.GetProperty("report");
                return report.GetProperty("document_unique_id").GetString()![^4..] + " failures=" + top.GetProperty("failures").GetInt64().ToString(CultureInfo.InvariantCulture)
                    + " since=" + report.GetProperty("failures_since_baseline").GetInt64().ToString(CultureInfo.InvariantCulture)
                    + " complete=" + report.GetProperty("journal_complete").GetBoolean().ToString().ToLowerInvariant()
                    + " existed=" + report.GetProperty("baseline_existed").GetBoolean().ToString().ToLowerInvariant()
                    + " entries=[" + string.Join(",", report.GetProperty("entries").EnumerateArray().Select(entry => entry.GetProperty("sequence").GetInt64().ToString(CultureInfo.InvariantCulture))) + "]";
            }
            catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or ArgumentException) { return "<no report> " + Head(reply); }
        }
        var cases = new (string Name, string Shape, string What)[]
        {
            ("a0", "e2e1 failures=0 since=0 complete=true existed=false entries=[]", "the first read of A before any failure: complete, nothing since"),
            ("a1", "e2e1 failures=1 since=1 complete=false existed=true entries=[]", "a peek of A after one recorder failure: one since A's baseline, incomplete"),
            ("b0", "e2e1 failures=1 since=1 complete=false existed=false entries=[]", "the first read of B: no baseline, so every failure so far is since it, incomplete"),
            ("a2", "e2e1 failures=1 since=1 complete=false existed=true entries=[]", "a non-peek read of A after the peek: the failure still counts (the peek stored nothing)"),
            ("a3", "e2e1 failures=1 since=0 complete=true existed=true entries=[]", "the next read of A: its baseline holds the count, so complete again"),
            ("b1", "e2e1 failures=1 since=0 complete=true existed=true entries=[]", "a peek of B: B's own baseline (from its first read) holds the count"),
            ("a4", "e2e1 failures=3 since=2 complete=false existed=true entries=[1]", "a read of A under the upper-case path after two more failures and an external move: A's baseline (case ignored), two since, A's entry"),
            ("a5", "e2e1 failures=3 since=0 complete=true existed=true entries=[1]", "a peek of A from sequence 0: the baseline the previous read stored, no failure since, the entry re-read"),
            ("b2", "e2e1 failures=3 since=2 complete=false existed=true entries=[]", "a read of B: two failures since B's own baseline"),
            ("u0", "e2e2 failures=3 since=3 complete=false existed=false entries=[]", "the first read after the fake's document UniqueId changed: no baseline, all three failures since"),
            ("u1", "e2e2 failures=3 since=0 complete=true existed=true entries=[]", "a peek of the other document after its read: its own baseline holds the count"),
        };
        foreach (var (name, shape, what) in cases)
        {
            var reply = R(name);
            Check(Shape(reply) == shape, "reply " + name + ": " + what + " (" + shape + ")", Shape(reply));
            Check(Uniform(reply) == Uniform(production[name]), "reply " + name + " equals RevitJournalQuery.RawRead over one Core tracker given the same failures, member for member (diff included)", Uniform(reply) + " vs " + Uniform(production[name]));
        }
    }

    // P2-24: recorder failures behind the named-pipe fake. The pipe fake's test-only -RecorderFailures option
    // ("<operation_id>:<count>,...", needs -ExternalEdits) calls Add-FakeRecorderFailure with that count once the named
    // revit.command has run (the first time), so a failure lands between two calls. Over the real pipe and the real CLI:
    // walls A (add-in write, one failure after it), snapshot 0, a first read without peek (no baseline: one failure since,
    // incomplete), a peek (its baseline holds the count: complete), an external move of A (two failures after it),
    // snapshot 1, a peek after sequence 0 (two since, incomplete, A's entry), mirror-drift with that reply (evidence
    // incomplete, note journal_incomplete), a read without peek (still two since) and a last peek (complete). Each reply
    // equals RevitJournalQuery.RawRead over one Core MirrorJournalTracker given the same changes, RecordFailure calls and
    // snapshots, member for member (diff included). The fake served exactly those requests (the injection adds none).
    // Without the option the P2-14 / P2-16 pipe runs above keep their pinned replies byte for byte; a malformed option,
    // a count below 1, a duplicate id or the option without -ExternalEdits is refused before the pipe is ready.
    static readonly string[] FailureEdits = { "p2-24-move-a" };
    const string FailureSchedule = "p2-24-wall-a:1,p2-24-move-a:2";
    static readonly string[] FailureRequests = { "p2-24-levels", "p2-24-wall-types", "p2-24-wall-a", "p2-24-snapshot-0", JournalWire, JournalWire, "p2-24-move-a", "p2-24-snapshot-1", JournalWire, JournalWire, JournalWire };

    // What a journal.read reply says about failures: document, failures, since, complete, baseline_existed, entry sequences.
    static string FailureShape(string reply)
    {
        try
        {
            using var document = JsonDocument.Parse(reply);
            var top = document.RootElement;
            var report = top.GetProperty("report");
            return "failures=" + top.GetProperty("failures").GetInt64().ToString(CultureInfo.InvariantCulture)
                + " since=" + report.GetProperty("failures_since_baseline").GetInt64().ToString(CultureInfo.InvariantCulture)
                + " complete=" + report.GetProperty("journal_complete").GetBoolean().ToString().ToLowerInvariant()
                + " existed=" + report.GetProperty("baseline_existed").GetBoolean().ToString().ToLowerInvariant()
                + " entries=[" + string.Join(",", report.GetProperty("entries").EnumerateArray().Select(entry => entry.GetProperty("sequence").GetInt64().ToString(CultureInfo.InvariantCulture))) + "]";
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or ArgumentException) { return "<no report> " + Head(reply); }
    }

    static void RunFailureLoop(string root, string dotnet, string pwsh, string cliDll, string runDirectory)
    {
        void Check(bool condition, string name, string detail = "") => MirrorDriftLoopChecks.Check(condition, "pipe failures: " + name, detail);
        using var h = new Harness(root, dotnet, pwsh, cliDll, runDirectory, "Drift-Failures.rvt", FailureRequests.Length, string.Join(",", FailureEdits), FailureSchedule);
        var document = h.Document;
        if (!h.WaitReady(out var notReady)) { Check(false, "fake add-in pipe ready with -RecorderFailures " + FailureSchedule, notReady); return; }
        var levels = h.Command("p2-24-levels", "query.levels", _ => { });
        var types = h.Command("p2-24-wall-types", "query.wall_types", _ => { });
        if (!Succeeded(levels) || !Succeeded(types)) { Check(false, "query.levels and query.wall_types succeed", R(levels) + " | " + R(types)); return; }
        var level = Pick(levels.Out, "levels", "name", "Level 1");
        var type = Pick(types.Out, "wall_types", "name", WallType);
        var wallA = h.Command("p2-24-wall-a", "wall.create", w => WallArgs(w, level, type, 0, 0, 5000, 0));
        if (!Succeeded(wallA)) { Check(false, "wall.create of A succeeds through the CLI", R(wallA)); return; }
        var uidA = Created(wallA.Out);
        var snapshot0 = h.Command("p2-24-snapshot-0", "query.snapshot", _ => { });
        if (!Succeeded(snapshot0)) { Check(false, "the first query.snapshot succeeds", R(snapshot0)); return; }
        var replies = new Dictionary<string, string>
        {
            ["j0"] = h.Journal(null, peek: false),
            ["j1"] = h.Journal(null),
        };
        var move = h.Command("p2-24-move-a", "element.move", w => MoveArgs(w, uidA));
        if (!Succeeded(move)) { Check(false, "the external element.move of A succeeds through the CLI", R(move)); return; }
        var snapshot1 = h.Command("p2-24-snapshot-1", "query.snapshot", _ => { });
        if (!Succeeded(snapshot1)) { Check(false, "the query.snapshot after the move succeeds", R(snapshot1)); return; }
        replies["j2"] = h.Journal(0);

        // The drift loop reads that reply as incomplete evidence.
        var (project, map, levelNames) = CoreFrom(snapshot0.Out, levels.Out);
        var store = Path.Combine(h.Scratch, "store");
        var init = h.Cli("init", store, h.Write("project-r1", JsonSerializer.Serialize(project)));
        if (init.Exit != 0 || Status(init.Out) != "succeeded") { Check(false, "the CLI init verb seeds the store at revision 1", R(init)); return; }
        var driftPath = h.NewPath("drift-failures");
        var drift = h.Cli("mirror-drift", store, h.Write("snapshot-1", snapshot1.Out), h.Write("mirror-r1", MirrorJson(document, 1, map, levelNames, replies["j2"], 0)), driftPath);
        if (drift.Exit != 0 || !File.Exists(driftPath)) Check(false, "mirror-drift with the incomplete journal succeeds", R(drift));
        else
        {
            using var parsed = JsonDocument.Parse(File.ReadAllText(driftPath, Utf8));
            var evidence = parsed.RootElement.GetProperty("report").GetProperty("evidence");
            Check(evidence.GetProperty("incomplete").GetBoolean() && evidence.GetProperty("notes").EnumerateArray().Any(note => note.GetString() == MirrorDriftEvidenceNotes.JournalIncomplete),
                "mirror-drift with the pipe's reply after two failures since the baseline reports the journal evidence incomplete (journal_incomplete)", evidence.GetRawText());
        }
        replies["j3"] = h.Journal(null, peek: false);
        replies["j4"] = h.Journal(null);

        var (finished, how) = h.Finish();
        Check(finished, "the fake add-in exits 0 after exactly " + FailureRequests.Length + " requests", how);
        var received = h.Received();
        Check(received.SequenceEqual(FailureRequests), "the fake add-in received the expected requests in order (injected failures add none)", string.Join(",", received));

        // The production side: one Core journal and tracker, the same add-in write (skipped), failures, commit and reads.
        MirrorSnapshot s0, s1;
        try
        {
            using (var reply = JsonDocument.Parse(snapshot0.Out)) s0 = MirrorDrift.ParseSnapshot(reply.RootElement.GetProperty("readback").GetRawText());
            using (var reply = JsonDocument.Parse(snapshot1.Out)) s1 = MirrorDrift.ParseSnapshot(reply.RootElement.GetProperty("readback").GetRawText());
        }
        catch (Exception error) when (error is JsonException or ArgumentException or KeyNotFoundException or InvalidOperationException) { Check(false, "the fake's query.snapshot readbacks parse as snapshots", error.Message); return; }
        var tick = 0;
        var journal = new MirrorJournal(() => new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddSeconds(++tick));
        var tracker = new MirrorJournalTracker(journal);
        string Read(MirrorSnapshot snapshot, bool peek, long? after = null) => RevitJournalQuery.RawRead(tracker, true, snapshot, document, new MirrorJournalReadOptions(after, peek));
        journal.Record(new MirrorJournalChange(DocumentUid, "TransactionCommitted", new[] { "BIM Agentic OS wall.create" }, new[] { "x" }, Array.Empty<string>(), Array.Empty<long>(), true) { DocumentPath = document });
        journal.RecordFailure();
        var production = new Dictionary<string, string> { ["j0"] = Read(s0, false), ["j1"] = Read(s0, true) };
        journal.Record(new MirrorJournalChange(DocumentUid, "TransactionCommitted", new[] { "Move" }, Array.Empty<string>(), new[] { uidA }, Array.Empty<long>()) { DocumentPath = document });
        journal.RecordFailure();
        journal.RecordFailure();
        production["j2"] = Read(s1, true, 0);
        production["j3"] = Read(s1, false);
        production["j4"] = Read(s1, true);

        var cases = new (string Name, string Shape, string What)[]
        {
            ("j0", "failures=1 since=1 complete=false existed=false entries=[]", "the first read without peek after the failure injected after wall A: no baseline, one since, incomplete"),
            ("j1", "failures=1 since=0 complete=true existed=true entries=[]", "a peek after it: the baseline holds the count, complete"),
            ("j2", "failures=3 since=2 complete=false existed=true entries=[1]", "a peek after sequence 0 once two failures were injected after the external move: two since, incomplete, the move's entry"),
            ("j3", "failures=3 since=2 complete=false existed=true entries=[1]", "a read without peek: still two since (the peek stored nothing)"),
            ("j4", "failures=3 since=0 complete=true existed=true entries=[]", "the last peek: the read stored the count with its baseline, complete again"),
        };
        foreach (var (name, shape, what) in cases)
        {
            Check(FailureShape(replies[name]) == shape, "pipe reply " + name + ": " + what + " (" + shape + ")", FailureShape(replies[name]) + " | " + Head(replies[name]));
            Check(Uniform(replies[name]) == Uniform(production[name]), "pipe reply " + name + " equals RevitJournalQuery.RawRead over one Core tracker given the same failures, member for member (diff included)",
                Uniform(replies[name]) + " vs " + Uniform(production[name]));
        }
    }

    // P2-24: -RecorderFailures is refused before the pipe is ready when it cannot be applied.
    static void FailureOptionChecks(string root, string pwsh)
    {
        void Check(bool condition, string name, string detail = "") => MirrorDriftLoopChecks.Check(condition, "pipe failure options: " + name, detail);
        var cases = new (string Name, string? ExternalEdits, string Schedule)[]
        {
            ("without -ExternalEdits", null, "p2-24-wall-a:1"),
            ("with an -ExternalEdits list of no ids", " , ", "p2-24-wall-a:1"),
            ("a pair without a count", "p2-24-move-a", "p2-24-wall-a"),
            ("a count of 0", "p2-24-move-a", "p2-24-wall-a:0"),
            ("a count that is not a number", "p2-24-move-a", "p2-24-wall-a:x"),
            ("the same operation id twice", "p2-24-move-a", "p2-24-wall-a:1,p2-24-wall-a:2"),
            ("no pair at all", "p2-24-move-a", " , "),
        };
        foreach (var (name, external, schedule) in cases)
        {
            var scratch = Path.Combine(Path.GetTempPath(), "bim-drift-failure-option-" + Guid.NewGuid().ToString("N"));
            Temporary.Add(scratch);
            Directory.CreateDirectory(scratch);
            var ready = Path.Combine(scratch, "ready.txt");
            var start = new ProcessStartInfo(pwsh) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var argument in new[] { "-NoProfile", "-File", Path.Combine(root, "tests", "integration", "fake-revit-command-pipe.ps1"), "-PipeName", "bim-agentic-os-2025-" + Random.Shared.Next(100000, 999999).ToString(CultureInfo.InvariantCulture),
                "-DocumentUid", DocumentUid, "-ReadyFile", ready, "-LogFile", Path.Combine(scratch, "received.txt"), "-MaxRequests", "1", "-TimeoutSeconds", "5", "-RecorderFailures", schedule }) start.ArgumentList.Add(argument);
            if (external is not null) { start.ArgumentList.Add("-ExternalEdits"); start.ArgumentList.Add(external); }
            Unix(start);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("pwsh did not start");
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(CallTimeoutMs)) { Kill(process); Check(false, "-RecorderFailures " + name + " is refused", "timed out"); continue; }
            process.WaitForExit();
            var error = stderr.Result.ReplaceLineEndings(" ");
            Check(process.ExitCode != 0 && !File.Exists(ready) && error.Contains("-RecorderFailures", StringComparison.Ordinal),
                "-RecorderFailures " + name + " is refused before the pipe is ready (non-zero exit, no ready file, the error names the option)", "exit " + process.ExitCode + " " + Head(error) + " " + Head(stdout.Result));
        }
    }

    // P2-26: -RecorderFailures injects only after the named operation's reply is succeeded and the request is not a dry
    // run. Over the real pipe and the real CLI, with "p2-26-move-a:2,p2-26-dry-delete:3": wall A (add-in write), snapshot 0,
    // a read without peek (baseline, no failure), element.move named p2-26-move-a of an element that does not exist
    // (refused reference_not_found), a dry-run element.delete of A named p2-26-dry-delete (succeeded, dry run), a peek
    // (nothing injected: no failure, complete), the external move of A retried under the same id (succeeded: the two
    // failures land), snapshot 1 and a peek after sequence 0 (two since, incomplete, the move's entry). Each reply equals
    // RevitJournalQuery.RawRead over one Core tracker given the same changes and failures, member for member. P2-27: then
    // the external element.delete of A named p2-27-delete-a with an explicit dry_run false (scheduled :1, so it injects:
    // only dry_run true is a dry run), snapshot 2 and a peek after sequence 0 (three failures, the move's and the delete's
    // entries). At exit the scheduled id never matched (p2-26-dry-delete) is written to stderr and the fake exits exactly
    // 1; the matched ones are not named.
    const string GateSchedule = "p2-26-move-a:2,p2-26-dry-delete:3,p2-27-delete-a:1";
    const string GateExternal = "p2-26-move-a,p2-27-delete-a";
    const string MissingUid = "0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0-0000ffff";
    static readonly string[] GateRequests = { "p2-26-levels", "p2-26-wall-types", "p2-26-wall-a", "p2-26-snapshot-0", JournalWire, "p2-26-move-a", "p2-26-dry-delete", JournalWire, "p2-26-move-a", "p2-26-snapshot-1", JournalWire, "p2-27-delete-a", "p2-27-snapshot-2", JournalWire };

    static void RunFailureGateLoop(string root, string dotnet, string pwsh, string cliDll, string runDirectory)
    {
        void Check(bool condition, string name, string detail = "") => MirrorDriftLoopChecks.Check(condition, "pipe failure gate: " + name, detail);
        using var h = new Harness(root, dotnet, pwsh, cliDll, runDirectory, "Drift-Failure-Gate.rvt", GateRequests.Length, GateExternal, GateSchedule);
        var document = h.Document;
        if (!h.WaitReady(out var notReady)) { Check(false, "fake add-in pipe ready with -RecorderFailures " + GateSchedule, notReady); return; }
        var levels = h.Command("p2-26-levels", "query.levels", _ => { });
        var types = h.Command("p2-26-wall-types", "query.wall_types", _ => { });
        if (!Succeeded(levels) || !Succeeded(types)) { Check(false, "query.levels and query.wall_types succeed", R(levels) + " | " + R(types)); return; }
        var level = Pick(levels.Out, "levels", "name", "Level 1");
        var type = Pick(types.Out, "wall_types", "name", WallType);
        var wallA = h.Command("p2-26-wall-a", "wall.create", w => WallArgs(w, level, type, 0, 0, 5000, 0));
        if (!Succeeded(wallA)) { Check(false, "wall.create of A succeeds through the CLI", R(wallA)); return; }
        var uidA = Created(wallA.Out);
        var snapshot0 = h.Command("p2-26-snapshot-0", "query.snapshot", _ => { });
        if (!Succeeded(snapshot0)) { Check(false, "the first query.snapshot succeeds", R(snapshot0)); return; }
        var replies = new Dictionary<string, string> { ["g0"] = h.Journal(null, peek: false) };
        var refused = h.Command("p2-26-move-a", "element.move", w => MoveArgs(w, MissingUid));
        Check(Status(refused.Out) != "succeeded" && refused.Out.Contains("reference_not_found", StringComparison.Ordinal),
            "the element.move named p2-26-move-a of a missing element is refused by the fake (reference_not_found)", R(refused));
        var dry = h.Command("p2-26-dry-delete", "element.delete", w => { w.WriteStartArray("element_uids"); w.WriteStringValue(uidA); w.WriteEndArray(); w.WriteBoolean("dry_run", true); });
        Check(Succeeded(dry), "the dry-run element.delete of A named p2-26-dry-delete succeeds", R(dry));
        replies["g1"] = h.Journal(null);
        var move = h.Command("p2-26-move-a", "element.move", w => MoveArgs(w, uidA));
        if (!Succeeded(move)) { Check(false, "the external element.move of A retried under p2-26-move-a succeeds through the CLI", R(move)); return; }
        var snapshot1 = h.Command("p2-26-snapshot-1", "query.snapshot", _ => { });
        if (!Succeeded(snapshot1)) { Check(false, "the query.snapshot after the move succeeds", R(snapshot1)); return; }
        replies["g2"] = h.Journal(0);
        // P2-27: an explicit dry_run false is a write, so the scheduled p2-27-delete-a injects its failure.
        var delete = h.Command("p2-27-delete-a", "element.delete", w => { w.WriteStartArray("element_uids"); w.WriteStringValue(uidA); w.WriteEndArray(); w.WriteBoolean("dry_run", false); });
        if (!Succeeded(delete)) { Check(false, "the external element.delete of A named p2-27-delete-a with dry_run false succeeds through the CLI", R(delete)); return; }
        var snapshot2 = h.Command("p2-27-snapshot-2", "query.snapshot", _ => { });
        if (!Succeeded(snapshot2)) { Check(false, "the query.snapshot after the delete succeeds", R(snapshot2)); return; }
        replies["g3"] = h.Journal(0);

        var (exited, exit, error) = h.End();
        Check(exited && exit == 1, "the fake add-in exits exactly 1 after exactly " + GateRequests.Length + " requests because p2-26-dry-delete was never matched", "exited " + exited + " exit " + exit + " " + error);
        // P2-28: the whole stderr is the gate line naming exactly the unmatched id, so an uncaught throw (also exit 1) fails.
        Check(error == GateLine("p2-26-dry-delete"),
            "the fake's whole stderr is the gate line naming exactly the unmatched p2-26-dry-delete (neither the matched p2-26-move-a nor the matched p2-27-delete-a, dry_run false)", error + " vs " + GateLine("p2-26-dry-delete"));
        var received = h.Received();
        Check(received.SequenceEqual(GateRequests), "the fake add-in received the expected requests in order", string.Join(",", received));

        MirrorSnapshot s0, s1, s2;
        try
        {
            using (var reply = JsonDocument.Parse(snapshot0.Out)) s0 = MirrorDrift.ParseSnapshot(reply.RootElement.GetProperty("readback").GetRawText());
            using (var reply = JsonDocument.Parse(snapshot1.Out)) s1 = MirrorDrift.ParseSnapshot(reply.RootElement.GetProperty("readback").GetRawText());
            using (var reply = JsonDocument.Parse(snapshot2.Out)) s2 = MirrorDrift.ParseSnapshot(reply.RootElement.GetProperty("readback").GetRawText());
        }
        catch (Exception parseError) when (parseError is JsonException or ArgumentException or KeyNotFoundException or InvalidOperationException) { Check(false, "the fake's query.snapshot readbacks parse as snapshots", parseError.Message); return; }
        var tick = 0;
        var journal = new MirrorJournal(() => new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddSeconds(++tick));
        var tracker = new MirrorJournalTracker(journal);
        string Read(MirrorSnapshot snapshot, bool peek, long? after = null) => RevitJournalQuery.RawRead(tracker, true, snapshot, document, new MirrorJournalReadOptions(after, peek));
        journal.Record(new MirrorJournalChange(DocumentUid, "TransactionCommitted", new[] { "BIM Agentic OS wall.create" }, new[] { "x" }, Array.Empty<string>(), Array.Empty<long>(), true) { DocumentPath = document });
        var production = new Dictionary<string, string> { ["g0"] = Read(s0, false), ["g1"] = Read(s0, true) };
        journal.Record(new MirrorJournalChange(DocumentUid, "TransactionCommitted", new[] { "Move" }, Array.Empty<string>(), new[] { uidA }, Array.Empty<long>()) { DocumentPath = document });
        journal.RecordFailure();
        journal.RecordFailure();
        production["g2"] = Read(s1, true, 0);
        if (!long.TryParse(uidA[(uidA.LastIndexOf('-') + 1)..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var deletedA) || deletedA <= 0) { Check(false, "wall A's UniqueId ends in a hex element id", uidA); return; }
        journal.Record(new MirrorJournalChange(DocumentUid, "TransactionCommitted", new[] { "Delete" }, Array.Empty<string>(), Array.Empty<string>(), new[] { deletedA }) { DocumentPath = document });
        journal.RecordFailure();
        production["g3"] = Read(s2, true, 0);

        var cases = new (string Name, string Shape, string What)[]
        {
            ("g0", "failures=0 since=0 complete=true existed=false entries=[]", "the first read without peek: no failure yet"),
            ("g1", "failures=0 since=0 complete=true existed=true entries=[]", "a peek after the refused move and the dry-run delete carrying scheduled ids: nothing injected"),
            ("g2", "failures=2 since=2 complete=false existed=true entries=[1]", "a peek after sequence 0 once the retried move succeeded: its two failures, incomplete, the move's entry"),
            ("g3", "failures=3 since=3 complete=false existed=true entries=[1,2]", "a peek after sequence 0 once the delete with dry_run false succeeded: its one failure added, the move's and the delete's entries"),
        };
        foreach (var (name, shape, what) in cases)
        {
            Check(FailureShape(replies[name]) == shape, "pipe reply " + name + ": " + what + " (" + shape + ")", FailureShape(replies[name]) + " | " + Head(replies[name]));
            Check(Uniform(replies[name]) == Uniform(production[name]), "pipe reply " + name + " equals RevitJournalQuery.RawRead over one Core tracker given the same failures, member for member (diff included)",
                Uniform(replies[name]) + " vs " + Uniform(production[name]));
        }
    }

    // P2-26: -RecorderFailures "nope:1" (an id no request carries) is accepted, injects nothing and leaves every journal.read
    // reply byte-equal to the same run without the option; at exit the fake writes the unmatched id to stderr and exits
    // exactly 1 (P2-27), where the option-less run exits 0.
    static readonly string[] UnmatchedRequests = { "p2-26-levels", "p2-26-wall-types", "p2-26-wall-a", "p2-26-snapshot-0", JournalWire, "p2-26-move-a", "p2-26-snapshot-1", JournalWire, JournalWire };

    static void RunUnmatchedFailureLoops(string root, string dotnet, string pwsh, string cliDll, string runDirectory)
    {
        void Check(bool condition, string name, string detail = "") => MirrorDriftLoopChecks.Check(condition, "pipe failure unmatched: " + name, detail);
        (string Replies, bool Exited, int Exit, string Error, string[] Received)? Run(string? schedule)
        {
            var label = schedule ?? "no option";
            using var h = new Harness(root, dotnet, pwsh, cliDll, runDirectory, "Drift-Failure-Unmatched.rvt", UnmatchedRequests.Length, "p2-26-move-a", schedule);
            if (!h.WaitReady(out var notReady)) { Check(false, "fake add-in pipe ready (" + label + ")", notReady); return null; }
            var levels = h.Command("p2-26-levels", "query.levels", _ => { });
            var types = h.Command("p2-26-wall-types", "query.wall_types", _ => { });
            if (!Succeeded(levels) || !Succeeded(types)) { Check(false, "query.levels and query.wall_types succeed (" + label + ")", R(levels) + " | " + R(types)); return null; }
            var wallA = h.Command("p2-26-wall-a", "wall.create", w => WallArgs(w, Pick(levels.Out, "levels", "name", "Level 1"), Pick(types.Out, "wall_types", "name", WallType), 0, 0, 5000, 0));
            if (!Succeeded(wallA)) { Check(false, "wall.create of A succeeds (" + label + ")", R(wallA)); return null; }
            var snapshot0 = h.Command("p2-26-snapshot-0", "query.snapshot", _ => { });
            var j0 = h.Journal(null, peek: false);
            var move = h.Command("p2-26-move-a", "element.move", w => MoveArgs(w, Created(wallA.Out)));
            var snapshot1 = h.Command("p2-26-snapshot-1", "query.snapshot", _ => { });
            if (!Succeeded(snapshot0) || !Succeeded(move) || !Succeeded(snapshot1)) { Check(false, "the snapshots and the external move succeed (" + label + ")", R(snapshot0) + " | " + R(move) + " | " + R(snapshot1)); return null; }
            var j1 = h.Journal(0);
            var j2 = h.Journal(null, peek: false);
            var (exited, exit, error) = h.End();
            return (string.Join("\n", j0, j1, j2), exited, exit, error, h.Received());
        }
        var plain = Run(null);
        var nope = Run("nope:1");
        if (plain is not { } p || nope is not { } n) { Check(false, "both runs completed", plain is null ? "option-less run stopped" : "nope:1 run stopped"); return; }
        Check(p.Exited && p.Exit == 0, "the option-less fake exits 0", "exit " + p.Exit + " " + p.Error);
        Check(p.Received.SequenceEqual(UnmatchedRequests) && n.Received.SequenceEqual(UnmatchedRequests), "both fakes received the expected requests in order", string.Join(",", p.Received) + " | " + string.Join(",", n.Received));
        Check(FailureShape(p.Replies.Split('\n')[1]) == "failures=0 since=0 complete=true existed=true entries=[1]", "the option-less journal.read after the move reports no failure and the move's entry", FailureShape(p.Replies.Split('\n')[1]));
        Check(n.Replies == p.Replies, "with -RecorderFailures nope:1 every journal.read reply is byte-equal to the option-less run", Head(n.Replies) + " vs " + Head(p.Replies));
        Check(n.Exited && n.Exit == 1, "with -RecorderFailures nope:1 the fake exits exactly 1 (nope never matched)", "exited " + n.Exited + " exit " + n.Exit + " " + n.Error);
        Check(n.Error == GateLine("nope"), "with -RecorderFailures nope:1 the fake's whole stderr is the gate line naming exactly the unmatched id nope", n.Error + " vs " + GateLine("nope"));

        // P2-28: why the whole line: an uncaught throw naming the option and the id (here the refused "nope:0") also exits
        // exactly 1 and passes the P2-26 rule (stderr contains "-RecorderFailures" and "nope"), but is not the gate line.
        using var thrown = new Harness(root, dotnet, pwsh, cliDll, runDirectory, "Drift-Failure-Thrown.rvt", 1, "p2-26-move-a", "nope:0", noColor: true);
        var thrownReady = thrown.WaitReady(out _);
        var t = thrown.End();
        Check(!thrownReady && t.Exited && t.Exit == 1 && t.Error.Contains("nope", StringComparison.Ordinal) && t.Error.Contains("-RecorderFailures", StringComparison.Ordinal),
            "an uncaught throw naming -RecorderFailures and nope (the refused nope:0) also exits exactly 1 and passes the P2-26 contains rule", "ready " + thrownReady + " exited " + t.Exited + " exit " + t.Exit + " " + Head(t.Error));
        Check(t.Error.Contains("-RecorderFailures pair 'nope:0' needs a count of 1 or more", StringComparison.Ordinal) && t.Error != GateLine("nope"),
            "the uncaught throw's stderr is the fake's nope:0 count refusal (NO_COLOR), not the gate line, so the exact-line checks above reject it", Head(t.Error));

        // P2-28: several unmatched ids: one line, the ids sorted ordinally and comma-joined (zz-id before aa-id in the option).
        using var multi = new Harness(root, dotnet, pwsh, cliDll, runDirectory, "Drift-Failure-Multi.rvt", 1, "zz-id", "zz-id:1,aa-id:1");
        if (!multi.WaitReady(out var multiNotReady)) { Check(false, "fake add-in pipe ready with -RecorderFailures zz-id:1,aa-id:1", multiNotReady); return; }
        var multiReply = multi.Journal(null);
        var m = multi.End();
        Check(FailureShape(multiReply) == "failures=0 since=0 complete=true existed=false entries=[]", "with -RecorderFailures zz-id:1,aa-id:1 the one journal.read injects nothing", FailureShape(multiReply) + " | " + Head(multiReply));
        Check(multi.Received().SequenceEqual(new[] { JournalWire }), "with -RecorderFailures zz-id:1,aa-id:1 the fake received only the journal.read", string.Join(",", multi.Received()));
        Check(m.Exited && m.Exit == 1 && m.Error == GatePrefix + "aa-id,zz-id",
            "with -RecorderFailures zz-id:1,aa-id:1 and neither id sent the fake exits exactly 1 and its whole stderr is the gate line naming aa-id,zz-id (ordinal order)", "exited " + m.Exited + " exit " + m.Exit + " " + m.Error);

        // P2-29: three scheduled ids, the middle one (mm-id) matched by a succeeded, non-dry-run query.levels: the gate line
        // names only the two never matched, sorted ordinally (aa-id,zz-id), and never the matched mm-id.
        using var three = new Harness(root, dotnet, pwsh, cliDll, runDirectory, "Drift-Failure-Three.rvt", 2, "zz-id", "zz-id:1,mm-id:1,aa-id:1");
        if (!three.WaitReady(out var threeNotReady)) { Check(false, "fake add-in pipe ready with -RecorderFailures zz-id:1,mm-id:1,aa-id:1", threeNotReady); return; }
        var matched = three.Command("mm-id", "query.levels", _ => { });
        var threeReply = three.Journal(null);
        var t3 = three.End();
        Check(Succeeded(matched), "with -RecorderFailures zz-id:1,mm-id:1,aa-id:1 the query.levels named mm-id succeeds (not a dry run)", R(matched));
        Check(FailureShape(threeReply) == "failures=1 since=1 complete=false existed=false entries=[]", "with -RecorderFailures zz-id:1,mm-id:1,aa-id:1 the journal.read after mm-id reports exactly its one injected failure", FailureShape(threeReply) + " | " + Head(threeReply));
        Check(three.Received().SequenceEqual(new[] { "mm-id", JournalWire }), "with -RecorderFailures zz-id:1,mm-id:1,aa-id:1 the fake received mm-id then the journal.read", string.Join(",", three.Received()));
        Check(t3.Exited && t3.Exit == 1 && t3.Error == GateLine("zz-id", "aa-id") && !t3.Error.Contains("mm-id", StringComparison.Ordinal),
            "with -RecorderFailures zz-id:1,mm-id:1,aa-id:1 and mm-id matched the fake exits exactly 1 and its whole stderr is the gate line naming aa-id,zz-id only (the matched mm-id excluded)", "exited " + t3.Exited + " exit " + t3.Exit + " " + t3.Error);
    }

    // P2-28: the one stderr line the fake writes at exit for the scheduled ids never matched (ordinally sorted, comma-joined).
    const string GatePrefix = "fake pipe: -RecorderFailures operation ids never matched by a succeeded, non-dry-run revit.command: ";
    static string GateLine(params string[] unmatched) => GatePrefix + string.Join(",", unmatched.Order(StringComparer.Ordinal));

    // P2-28: a write dropped by -DropReplyCommand (it ran, its connection closed without a reply) whose operation id is
    // scheduled still injects its failures and counts as matched (the P2-27 fake header). With -ExternalEdits
    // p2-28-move-a, -RecorderFailures p2-28-move-a:2 and -DropReplyCommand element.move: wall A, snapshot 0, a read without
    // peek, the external move of A named p2-28-move-a (the CLI gets no reply), snapshot 1 and a peek after sequence 0 (two
    // failures, incomplete, the move's entry), equal to RevitJournalQuery.RawRead over one Core tracker given the same
    // changes and failures, member for member. The fake exits 0 with an empty stderr: no gate line, the id never named.
    static readonly string[] DroppedRequests = { "p2-28-levels", "p2-28-wall-types", "p2-28-wall-a", "p2-28-snapshot-0", JournalWire, "p2-28-move-a", "p2-28-snapshot-1", JournalWire };

    static void RunDroppedFailureLoop(string root, string dotnet, string pwsh, string cliDll, string runDirectory)
    {
        void Check(bool condition, string name, string detail = "") => MirrorDriftLoopChecks.Check(condition, "pipe failure dropped: " + name, detail);
        using var h = new Harness(root, dotnet, pwsh, cliDll, runDirectory, "Drift-Failure-Dropped.rvt", DroppedRequests.Length, "p2-28-move-a", "p2-28-move-a:2", "element.move");
        var document = h.Document;
        if (!h.WaitReady(out var notReady)) { Check(false, "fake add-in pipe ready with -RecorderFailures p2-28-move-a:2 -DropReplyCommand element.move", notReady); return; }
        var levels = h.Command("p2-28-levels", "query.levels", _ => { });
        var types = h.Command("p2-28-wall-types", "query.wall_types", _ => { });
        if (!Succeeded(levels) || !Succeeded(types)) { Check(false, "query.levels and query.wall_types succeed", R(levels) + " | " + R(types)); return; }
        var wallA = h.Command("p2-28-wall-a", "wall.create", w => WallArgs(w, Pick(levels.Out, "levels", "name", "Level 1"), Pick(types.Out, "wall_types", "name", WallType), 0, 0, 5000, 0));
        if (!Succeeded(wallA)) { Check(false, "wall.create of A succeeds through the CLI", R(wallA)); return; }
        var uidA = Created(wallA.Out);
        var snapshot0 = h.Command("p2-28-snapshot-0", "query.snapshot", _ => { });
        if (!Succeeded(snapshot0)) { Check(false, "the first query.snapshot succeeds", R(snapshot0)); return; }
        var j0 = h.Journal(null, peek: false);
        var move = h.Command("p2-28-move-a", "element.move", w => MoveArgs(w, uidA));
        // P2-29: the exact code per OS, observed by a deliberate probe red (run 44240630631): the CLI answers no_response
        // (exit 1, field pipe_name, "pipe closed without a response line") on Windows (named pipe) and Linux (Unix socket).
        // Both OSes return the same code, so one constant pins each; pipe_io_error (the P2-28 alternative) is now refused.
        const string droppedCode = "no_response";
        Check(move.Exit == 1 && Status(move.Out) == "failed" && Text(move.Out, "code") == droppedCode && Text(move.Out, "field") == "pipe_name"
            && Text(move.Out, "detail") == "pipe closed without a response line",
            "the external element.move of A named p2-28-move-a gets no reply (its connection is dropped after the write): exit 1, failed with exactly " + droppedCode + " on " + (OperatingSystem.IsWindows() ? "Windows" : "Unix") + ", field pipe_name",
            "observed code " + (Text(move.Out, "code") ?? "<null>") + " | " + R(move));
        var snapshot1 = h.Command("p2-28-snapshot-1", "query.snapshot", _ => { });
        if (!Succeeded(snapshot1)) { Check(false, "the query.snapshot after the dropped move succeeds", R(snapshot1)); return; }
        var j1 = h.Journal(0);

        var (exited, exit, error) = h.End();
        Check(exited && exit == 0 && error.Length == 0, "the fake add-in exits 0 with an empty stderr (p2-28-move-a matched by the dropped write, never named)", "exited " + exited + " exit " + exit + " " + error);
        var received = h.Received();
        Check(received.SequenceEqual(DroppedRequests), "the fake add-in received the expected requests in order (the dropped move once)", string.Join(",", received));

        MirrorSnapshot s0, s1;
        try
        {
            using (var reply = JsonDocument.Parse(snapshot0.Out)) s0 = MirrorDrift.ParseSnapshot(reply.RootElement.GetProperty("readback").GetRawText());
            using (var reply = JsonDocument.Parse(snapshot1.Out)) s1 = MirrorDrift.ParseSnapshot(reply.RootElement.GetProperty("readback").GetRawText());
        }
        catch (Exception parseError) when (parseError is JsonException or ArgumentException or KeyNotFoundException or InvalidOperationException) { Check(false, "the fake's query.snapshot readbacks parse as snapshots", parseError.Message); return; }
        var tick = 0;
        var journal = new MirrorJournal(() => new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddSeconds(++tick));
        var tracker = new MirrorJournalTracker(journal);
        journal.Record(new MirrorJournalChange(DocumentUid, "TransactionCommitted", new[] { "BIM Agentic OS wall.create" }, new[] { "x" }, Array.Empty<string>(), Array.Empty<long>(), true) { DocumentPath = document });
        var p0 = RevitJournalQuery.RawRead(tracker, true, s0, document, new MirrorJournalReadOptions(null, false));
        journal.Record(new MirrorJournalChange(DocumentUid, "TransactionCommitted", new[] { "Move" }, Array.Empty<string>(), new[] { uidA }, Array.Empty<long>()) { DocumentPath = document });
        journal.RecordFailure();
        journal.RecordFailure();
        var p1 = RevitJournalQuery.RawRead(tracker, true, s1, document, new MirrorJournalReadOptions(0, true));
        Check(FailureShape(j0) == "failures=0 since=0 complete=true existed=false entries=[]", "pipe reply d0: the first read without peek, no failure yet", FailureShape(j0) + " | " + Head(j0));
        Check(FailureShape(j1) == "failures=2 since=2 complete=false existed=true entries=[1]", "pipe reply d1: a peek after sequence 0 once the dropped move ran: its two failures, incomplete, the move's entry", FailureShape(j1) + " | " + Head(j1));
        Check(Uniform(j0) == Uniform(p0), "pipe reply d0 equals RevitJournalQuery.RawRead over one Core tracker, member for member (diff included)", Uniform(j0) + " vs " + Uniform(p0));
        Check(Uniform(j1) == Uniform(p1), "pipe reply d1 equals RevitJournalQuery.RawRead over one Core tracker given the same failures, member for member (diff included)", Uniform(j1) + " vs " + Uniform(p1));
    }

    // P2-30: a pipe broken before the reply is read. With -BreakPipeCommand element.move the fake closes each element.move
    // connection as soon as it has read that envelope's own "command":"element.move","document": member, before the rest of
    // the line (document, operation_id, protocol_version, newline) and without a reply; the request never reaches the
    // executor. Each move is a large request (100 element uids, a 128-character operation id after the command member), so
    // a long tail stays unread. First a command.batch whose one step is an element.move (its step's "command" is followed
    // by "operation_id", not "document") is served normally: logged by its operation id, answered by the fake
    // (command_unknown, the fake has no batch). Then ten moves, the first one's id scheduled with -RecorderFailures <id>:2:
    // each CLI call fails (exit 1) with one code, field and detail; nothing ran, so the id is never matched (the fake's
    // gate line names it, exit 1), the log holds broken:element.move for each, the journal has no entry and no failure,
    // equal to RevitJournalQuery.RawRead over one Core tracker that saw only wall A, and the snapshot after the moves
    // equals the one before.
    const int BrokenMoveCount = 10;
    static readonly string[] BrokenMoves = Enumerable.Range(1, BrokenMoveCount).Select(i => ("p2-30-move-" + i.ToString("D2", CultureInfo.InvariantCulture) + "-").PadRight(128, 'x')).ToArray();
    static readonly string BrokenMoveA = BrokenMoves[0];
    const string BrokenLog = "broken:element.move";
    const string BrokenBatch = "p2-30-batch";
    const string BrokenMarker = "\"command\":\"element.move\",\"document\":";
    static readonly string[] BrokenRequests = new[] { "p2-30-levels", "p2-30-wall-types", "p2-30-wall-a", "p2-30-snapshot-0", JournalWire, BrokenBatch }
        .Concat(Enumerable.Repeat(BrokenLog, BrokenMoveCount)).Concat(new[] { "p2-30-snapshot-1", JournalWire }).ToArray();

    static void BigMoveArgs(Utf8JsonWriter w, string uid)
    {
        w.WriteStartArray("element_uids");
        w.WriteStringValue(uid);
        for (var i = 1; i < RevitTransformRules.MaxTargets; i++) w.WriteStringValue(string.Create(CultureInfo.InvariantCulture, $"e2e2{i:x4}-0000-4000-8000-00000000{i:x4}-{i:x8}"));
        w.WriteEndArray();
        w.WriteStartArray("vector_mm"); w.WriteNumberValue(500); w.WriteNumberValue(0); w.WriteNumberValue(0); w.WriteEndArray();
    }

    static void RunBrokenPipeLoop(string root, string dotnet, string pwsh, string cliDll, string runDirectory)
    {
        void Check(bool condition, string name, string detail = "") => MirrorDriftLoopChecks.Check(condition, "pipe broken before reply: " + name, detail);
        using var h = new Harness(root, dotnet, pwsh, cliDll, runDirectory, "Drift-Pipe-Broken.rvt", BrokenRequests.Length, string.Join(",", BrokenMoves), BrokenMoveA + ":2", breakPipeCommand: "element.move");
        var document = h.Document;
        if (!h.WaitReady(out var notReady)) { Check(false, "fake add-in pipe ready with -BreakPipeCommand element.move", notReady); return; }
        var levels = h.Command("p2-30-levels", "query.levels", _ => { });
        var types = h.Command("p2-30-wall-types", "query.wall_types", _ => { });
        if (!Succeeded(levels) || !Succeeded(types)) { Check(false, "query.levels and query.wall_types succeed", R(levels) + " | " + R(types)); return; }
        var wallA = h.Command("p2-30-wall-a", "wall.create", w => WallArgs(w, Pick(levels.Out, "levels", "name", "Level 1"), Pick(types.Out, "wall_types", "name", WallType), 0, 0, 5000, 0));
        if (!Succeeded(wallA)) { Check(false, "wall.create of A succeeds through the CLI", R(wallA)); return; }
        var uidA = Created(wallA.Out);
        var snapshot0 = h.Command("p2-30-snapshot-0", "query.snapshot", _ => { });
        if (!Succeeded(snapshot0)) { Check(false, "the first query.snapshot succeeds", R(snapshot0)); return; }
        var j0 = h.Journal(null, peek: false);

        // A command.batch with one element.move step: its wire line holds "command":"element.move" (the step's) but not the
        // anchored marker, so the fake reads it whole and answers it (the fake has no batch: command_unknown).
        var batch = h.Command(BrokenBatch, "command.batch", w =>
        {
            w.WriteStartArray("steps");
            w.WriteStartObject();
            w.WriteString("operation_id", BrokenBatch + "-step-1");
            w.WriteString("command", "element.move");
            w.WriteStartObject("args"); MoveArgs(w, uidA); w.WriteEndObject();
            w.WriteEndObject();
            w.WriteEndArray();
        });
        var batchFile = Directory.GetFiles(h.Scratch, "*-envelope-command.batch.json").Single();
        var batchWire = RevitCommandProtocol.WireLine(RevitCommandProtocol.Parse(File.ReadAllText(batchFile, Utf8)));
        Check(batchWire.Contains("\"command\":\"element.move\"", StringComparison.Ordinal) && !batchWire.Contains(BrokenMarker, StringComparison.Ordinal),
            "the command.batch wire line holds its step's \"command\":\"element.move\" but not the envelope's own command member marker", Head(batchWire));
        Check(batch.Exit == 1 && Status(batch.Out) == "failed" && Text(batch.Out, "code") == "command_unknown" && Text(batch.Out, "field") == "command" && Text(batch.Out, "detail") == "command.batch",
            "with -BreakPipeCommand element.move the command.batch whose step is an element.move is served normally, not broken (the fake's own answer: failed command_unknown, field command, detail command.batch)", R(batch));

        var moves = BrokenMoves.Select(id => h.Command(id, "element.move", w => BigMoveArgs(w, uidA))).ToArray();
        // The wire line the CLI sent for each move: RevitCommandProtocol.WireLine of the very envelope file it was given.
        var moveFiles = Directory.GetFiles(h.Scratch, "*-envelope-element.move.json").Order(StringComparer.Ordinal).ToArray();
        Check(moveFiles.Length == BrokenMoveCount, "one envelope file per broken move", moveFiles.Length.ToString(CultureInfo.InvariantCulture));
        for (var i = 0; i < moveFiles.Length; i++)
        {
            var wire = RevitCommandProtocol.WireLine(RevitCommandProtocol.Parse(File.ReadAllText(moveFiles[i], Utf8)));
            var at = wire.IndexOf(BrokenMarker, StringComparison.Ordinal);
            var tail = at < 0 ? -1 : wire.Length - at - BrokenMarker.Length;
            Check(wire.Length > 4500 && wire.Length <= RevitCommandProtocol.MaxRequestChars && at >= 0 && at == wire.LastIndexOf(BrokenMarker, StringComparison.Ordinal) && tail >= 250
                && wire.Contains("\"operation_id\":\"" + BrokenMoves[i] + "\"", StringComparison.Ordinal),
                "broken move " + (i + 1) + "'s wire line is large (over 4500 characters, within the 65536 cap), names its 128-character operation id, holds the anchored marker once and leaves at least 250 characters after it",
                "length " + wire.Length + " tail " + tail);
        }
        var os = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macos" : "linux";
        string Seen((int Exit, string Out, string Err) r) => "exit=" + r.Exit + " status=" + (Status(r.Out) ?? "<null>") + " code=" + (Text(r.Out, "code") ?? "<null>") + " field=" + (Text(r.Out, "field") ?? "<null>") + " detail=" + (Text(r.Out, "detail") ?? "<null>");
        // P2-30: the exact failure per OS, observed by a deliberate probe red (run 44299538961, three moves): the CLI
        // answers pipe_io_error, field pipe_name, detail IOException (the exception type name only), exit 1, on Windows
        // (named pipe) and Linux (Unix socket). Both OSes return the same failure, so one set of constants pins each move.
        const string brokenCode = "pipe_io_error", brokenField = "pipe_name", brokenDetail = "IOException";
        for (var i = 0; i < moves.Length; i++)
            Check(moves[i].Exit == 1 && Status(moves[i].Out) == "failed" && Text(moves[i].Out, "code") == brokenCode && Text(moves[i].Out, "field") == brokenField && Text(moves[i].Out, "detail") == brokenDetail,
                "broken element.move " + (i + 1) + " of " + BrokenMoveCount + " (its connection closed before its line was read): exit 1, failed with exactly " + brokenCode + ", field " + brokenField + ", detail " + brokenDetail + " on " + os,
                Seen(moves[i]) + " | " + R(moves[i]));
        var snapshot1 = h.Command("p2-30-snapshot-1", "query.snapshot", _ => { });
        if (!Succeeded(snapshot1)) { Check(false, "the query.snapshot after the broken moves succeeds", R(snapshot1)); return; }
        Check(Readback(snapshot1.Out) == Readback(snapshot0.Out), "the query.snapshot after the broken moves equals the one before (no move ran)", Head(Readback(snapshot1.Out)));
        var j1 = h.Journal(0);

        var (exited, exit, error) = h.End();
        Check(exited && exit == 1 && error == GateLine(BrokenMoveA),
            "the fake add-in exits exactly 1 and its whole stderr is the gate line naming the broken move's id (never run, so never matched)", "exited " + exited + " exit " + exit + " " + error);
        var received = h.Received();
        Check(received.SequenceEqual(BrokenRequests), "the fake add-in logged the expected requests in order (broken:element.move for each move, no move operation id)", string.Join(",", received));

        MirrorSnapshot s0, s1;
        try
        {
            using (var reply = JsonDocument.Parse(snapshot0.Out)) s0 = MirrorDrift.ParseSnapshot(reply.RootElement.GetProperty("readback").GetRawText());
            using (var reply = JsonDocument.Parse(snapshot1.Out)) s1 = MirrorDrift.ParseSnapshot(reply.RootElement.GetProperty("readback").GetRawText());
        }
        catch (Exception parseError) when (parseError is JsonException or ArgumentException or KeyNotFoundException or InvalidOperationException) { Check(false, "the fake's query.snapshot readbacks parse as snapshots", parseError.Message); return; }
        var tick = 0;
        var journal = new MirrorJournal(() => new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddSeconds(++tick));
        var tracker = new MirrorJournalTracker(journal);
        journal.Record(new MirrorJournalChange(DocumentUid, "TransactionCommitted", new[] { "BIM Agentic OS wall.create" }, new[] { "x" }, Array.Empty<string>(), Array.Empty<long>(), true) { DocumentPath = document });
        var p0 = RevitJournalQuery.RawRead(tracker, true, s0, document, new MirrorJournalReadOptions(null, false));
        var p1 = RevitJournalQuery.RawRead(tracker, true, s1, document, new MirrorJournalReadOptions(0, true));
        Check(FailureShape(j0) == "failures=0 since=0 complete=true existed=false entries=[]", "pipe reply b0: the first read without peek, no failure", FailureShape(j0) + " | " + Head(j0));
        Check(FailureShape(j1) == "failures=0 since=0 complete=true existed=true entries=[]", "pipe reply b1: a peek after sequence 0 once the moves were broken: no failure injected, no entry, complete", FailureShape(j1) + " | " + Head(j1));
        Check(Uniform(j0) == Uniform(p0), "pipe reply b0 equals RevitJournalQuery.RawRead over one Core tracker, member for member (diff included)", Uniform(j0) + " vs " + Uniform(p0));
        Check(Uniform(j1) == Uniform(p1), "pipe reply b1 equals RevitJournalQuery.RawRead over one Core tracker that saw no move and no failure, member for member (diff included)", Uniform(j1) + " vs " + Uniform(p1));
    }

    // P2-31: a pipe broken mid-args. With -BreakAfterBytes 4096 the fake reads at most 4096 bytes of each request and
    // closes a connection whose line is not ended within them, without a reply; the request never reaches the executor.
    // The broken request is a floor.create with a 1000-point boundary (a regular polygon of radius 10 km, shortest
    // round-trip coordinates), a wire line of over 30000 ASCII characters in which byte 4096 lies inside the args member,
    // so the fake stops mid-args with the rest of the line unread or still being written. Measured counts: the fake logs
    // the bytes it read, the InBufferSize its server end reports (on Windows the requested quota, 0, not a measured
    // buffer: diagnostic only) and, 200 ms after it stopped reading, the bytes queued in its server end (PeekNamedPipe /
    // FIONREAD); the test measures the wire bytes the CLI writes (line plus Environment.NewLine). The byte counts differ
    // per OS (CRLF on Windows, and Math.Cos/Math.Sin give coordinates whose shortest round-trip text differs in length);
    // the default send buffer of a Unix socket is reported as a diagnostic only.
    // A control run without the option serves the same floor (succeeded, one created), so the request would run. The
    // broken run: walls A, snapshot 0, a read without peek, the broken floor (its id an external edit with a scheduled
    // recorder failure), snapshot 1 and a peek after sequence 0: the CLI fails with one code, field and detail, exit 1;
    // snapshot 1 equals snapshot 0; the journal has no entry and no failure (RawRead over a tracker that saw only wall A);
    // the floor's id is never matched (the gate line names it, the fake exits 1).
    const int MidArgsBreakBytes = 4096;
    const string MidArgsFloor = "p2-31-floor";
    const string MidArgsLogPrefix = "broken-after:";
    static readonly string[] MidArgsRequestsBefore = { "p2-31-levels", "p2-31-wall-types", "p2-31-floor-types", "p2-31-wall-a", "p2-31-snapshot-0", JournalWire };
    static readonly string[] MidArgsRequestsAfter = { "p2-31-snapshot-1", JournalWire };

    static void BigFloorArgs(Utf8JsonWriter w, string level, string type)
    {
        w.WriteString("level", level);
        w.WriteString("type", type);
        w.WriteStartArray("boundary");
        for (var i = 0; i < RevitCommandCatalogue.MaxBoundaryPoints; i++)
        {
            var angle = 2 * Math.PI * i / RevitCommandCatalogue.MaxBoundaryPoints;
            w.WriteStartArray(); w.WriteNumberValue(1e7 * Math.Cos(angle)); w.WriteNumberValue(1e7 * Math.Sin(angle)); w.WriteEndArray();
        }
        w.WriteEndArray();
    }

    // The default send buffer of a new Unix socket (what the CLI's NamedPipeClientStream gets off Windows); -1 on Windows.
    static int UnixSendBuffer()
    {
        if (OperatingSystem.IsWindows()) return -1;
        using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        return socket.SendBufferSize;
    }

    static void RunMidArgsBreakLoop(string root, string dotnet, string pwsh, string cliDll, string runDirectory)
    {
        void Check(bool condition, string name, string detail = "") => MirrorDriftLoopChecks.Check(condition, "pipe broken mid-args: " + name, detail);
        var os = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macos" : "linux";

        // Control: the same large floor.create served by a fake without the option runs (succeeded, one element created).
        using (var c = new Harness(root, dotnet, pwsh, cliDll, runDirectory, "Drift-Pipe-MidArgs-Control.rvt", 3))
        {
            if (!c.WaitReady(out var controlNotReady)) { Check(false, "control fake add-in pipe ready (no option)", controlNotReady); return; }
            var controlLevels = c.Command("p2-31-control-levels", "query.levels", _ => { });
            var controlTypes = c.Command("p2-31-control-floor-types", "query.floor_types", _ => { });
            if (!Succeeded(controlLevels) || !Succeeded(controlTypes)) { Check(false, "control: query.levels and query.floor_types succeed", R(controlLevels) + " | " + R(controlTypes)); return; }
            var controlFloor = c.Command("p2-31-control-floor", "floor.create", w => BigFloorArgs(w, Pick(controlLevels.Out, "levels", "name", "Level 1"), Pick(controlTypes.Out, "floor_types", "name", "Generic 150mm")));
            Check(Succeeded(controlFloor) && Created(controlFloor.Out).Length > 0, "control: without -BreakAfterBytes the large floor.create runs (succeeded, one element created)", R(controlFloor));
            var (controlExited, controlExit, controlError) = c.End();
            Check(controlExited && controlExit == 0 && controlError.Length == 0, "control: the fake add-in exits 0 with an empty stderr", "exited " + controlExited + " exit " + controlExit + " " + controlError);
        }

        using var h = new Harness(root, dotnet, pwsh, cliDll, runDirectory, "Drift-Pipe-MidArgs.rvt", MidArgsRequestsBefore.Length + 1 + MidArgsRequestsAfter.Length, MidArgsFloor, MidArgsFloor + ":1", breakAfterBytes: MidArgsBreakBytes);
        var document = h.Document;
        if (!h.WaitReady(out var notReady)) { Check(false, "fake add-in pipe ready with -BreakAfterBytes " + MidArgsBreakBytes, notReady); return; }
        var levels = h.Command("p2-31-levels", "query.levels", _ => { });
        var types = h.Command("p2-31-wall-types", "query.wall_types", _ => { });
        var floorTypes = h.Command("p2-31-floor-types", "query.floor_types", _ => { });
        if (!Succeeded(levels) || !Succeeded(types) || !Succeeded(floorTypes)) { Check(false, "query.levels, query.wall_types and query.floor_types succeed (lines under 4096 bytes are served)", R(levels) + " | " + R(types) + " | " + R(floorTypes)); return; }
        var level = Pick(levels.Out, "levels", "name", "Level 1");
        var wallA = h.Command("p2-31-wall-a", "wall.create", w => WallArgs(w, level, Pick(types.Out, "wall_types", "name", WallType), 0, 0, 5000, 0));
        if (!Succeeded(wallA)) { Check(false, "wall.create of A succeeds through the CLI", R(wallA)); return; }
        var snapshot0 = h.Command("p2-31-snapshot-0", "query.snapshot", _ => { });
        if (!Succeeded(snapshot0)) { Check(false, "the first query.snapshot succeeds", R(snapshot0)); return; }
        var j0 = h.Journal(null, peek: false);
        var floor = h.Command(MidArgsFloor, "floor.create", w => BigFloorArgs(w, level, Pick(floorTypes.Out, "floor_types", "name", "Generic 150mm")));
        var snapshot1 = h.Command("p2-31-snapshot-1", "query.snapshot", _ => { });
        if (!Succeeded(snapshot1)) { Check(false, "the query.snapshot after the broken floor succeeds", R(snapshot1)); return; }
        var j1 = h.Journal(0);
        var (exited, exit, error) = h.End();
        var received = h.Received();

        // Measured counts: the wire line the CLI wrote (WireLine of the very envelope file plus Environment.NewLine), where
        // its args member lies, the bytes the fake read and the buffers.
        var wire = RevitCommandProtocol.WireLine(RevitCommandProtocol.Parse(File.ReadAllText(Directory.GetFiles(h.Scratch, "*-envelope-floor.create.json").Single(), Utf8)));
        var wireBytes = Utf8.GetByteCount(wire + Environment.NewLine);
        const string argsOpen = "\"Command\":{\"args\":";
        var argsStart = wire.IndexOf(argsOpen, StringComparison.Ordinal) + argsOpen.Length;
        var argsEnd = wire.IndexOf(",\"command\":\"floor.create\",\"document\":", StringComparison.Ordinal);
        var brokenLine = received.Length == MidArgsRequestsBefore.Length + 1 + MidArgsRequestsAfter.Length ? received[MidArgsRequestsBefore.Length] : "";
        var parts = brokenLine.Split(':');
        var read = parts.Length == 4 && parts[0] + ":" == MidArgsLogPrefix && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var r) ? r : -1;
        var queued = parts.Length == 4 && long.TryParse(parts[3], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var q) ? q : long.MinValue;
        var unread = read < 0 ? -1 : wireBytes - read;
        var measured = "os=" + os + " wire_chars=" + wire.Length + " wire_bytes=" + wireBytes + " args=[" + argsStart + "," + argsEnd + ") read=" + read + " unread=" + unread
            + " queued=" + (parts.Length == 4 ? parts[3] : "<none>") + " unqueued=" + (queued == long.MinValue ? "<none>" : (unread - queued).ToString(CultureInfo.InvariantCulture))
            + " in_buffer_size=" + (parts.Length == 4 ? parts[2] : "<none>") + " unix_send_buffer=" + UnixSendBuffer() + " cap_bytes=" + (RevitCommandProtocol.MaxRequestChars + Environment.NewLine.Length);
        Check(wire.Length > 30000 && wire.Length <= RevitCommandProtocol.MaxRequestChars && wireBytes == wire.Length + Environment.NewLine.Length && argsStart > argsOpen.Length && argsEnd > argsStart
            && argsStart < MidArgsBreakBytes && MidArgsBreakBytes < argsEnd,
            "the broken floor.create's wire line is large (over 30000 ASCII characters, within the 65536 cap) and byte " + MidArgsBreakBytes + " lies inside its args member", measured);
        Check(read == MidArgsBreakBytes, "the fake read exactly " + MidArgsBreakBytes + " bytes of the floor.create line before closing it (measured from its log)", measured + " log " + brokenLine);
        string Seen((int Exit, string Out, string Err) x) => "exit=" + x.Exit + " status=" + (Status(x.Out) ?? "<null>") + " code=" + (Text(x.Out, "code") ?? "<null>") + " field=" + (Text(x.Out, "field") ?? "<null>") + " detail=" + (Text(x.Out, "detail") ?? "<null>");
        // P2-31: measured by a deliberate probe red (run 44424268750): 200 ms after the fake stopped reading, the bytes
        // queued in its server end equal the whole unread remainder on both OSes (Linux 35628 of 35628, FIONREAD on the
        // socket; Windows 35619 of 35619, PeekNamedPipe TotalBytesAvail). On Linux that is the remainder sitting in the
        // socket: the CLI's write completed (its send buffer is larger than any request under the 65536-character cap).
        // On Windows the inbound quota is 0, so those bytes cannot be buffered: they are the CLI's still-pending write,
        // which PeekNamedPipe counts as available. Neither measurement shows bytes the client had not yet handed to the
        // OS, so "unread minus queued" is 0 on both and is pinned as observed. Other OSes have not been probed (macOS does
        // not run mirror-journal) and fail here until one is.
        if (OperatingSystem.IsWindows() || OperatingSystem.IsLinux())
            Check(read == MidArgsBreakBytes && unread > 0 && queued == unread,
                os + ": 200 ms after the break the bytes queued in the fake's server end (measured) equal the whole unread remainder of the floor.create line", measured);
        else Check(false, os + ": the bytes queued at a mid-args break have not been observed by a probe on this OS", measured);
        // P2-31: the exact failure, observed by the same probe: the CLI answers pipe_io_error, field pipe_name, detail
        // IOException (the exception type name only), exit 1, on Windows and Linux alike, so one set of constants pins it.
        const string midArgsCode = "pipe_io_error", midArgsField = "pipe_name", midArgsDetail = "IOException";
        Check(floor.Exit == 1 && Status(floor.Out) == "failed" && Text(floor.Out, "code") == midArgsCode && Text(floor.Out, "field") == midArgsField && Text(floor.Out, "detail") == midArgsDetail,
            "the floor.create broken after " + MidArgsBreakBytes + " bytes (mid-args): exit 1, failed with exactly " + midArgsCode + ", field " + midArgsField + ", detail " + midArgsDetail + " on " + os,
            Seen(floor) + " | " + R(floor));

        Check(Readback(snapshot1.Out) == Readback(snapshot0.Out), "the query.snapshot after the broken floor equals the one before (nothing ran)", Head(Readback(snapshot1.Out)));
        Check(exited && exit == 1 && error == GateLine(MidArgsFloor),
            "the fake add-in exits exactly 1 and its whole stderr is the gate line naming the broken floor's id (never run, so never matched)", "exited " + exited + " exit " + exit + " " + error);
        var expected = MidArgsRequestsBefore.Append(brokenLine).Concat(MidArgsRequestsAfter).ToArray();
        Check(brokenLine.StartsWith(MidArgsLogPrefix, StringComparison.Ordinal) && received.SequenceEqual(expected),
            "the fake add-in logged the expected requests in order (one broken-after line for the floor, no floor operation id)", string.Join(",", received));

        MirrorSnapshot s0, s1;
        try
        {
            using (var reply = JsonDocument.Parse(snapshot0.Out)) s0 = MirrorDrift.ParseSnapshot(reply.RootElement.GetProperty("readback").GetRawText());
            using (var reply = JsonDocument.Parse(snapshot1.Out)) s1 = MirrorDrift.ParseSnapshot(reply.RootElement.GetProperty("readback").GetRawText());
        }
        catch (Exception parseError) when (parseError is JsonException or ArgumentException or KeyNotFoundException or InvalidOperationException) { Check(false, "the fake's query.snapshot readbacks parse as snapshots", parseError.Message); return; }
        var tick = 0;
        var journal = new MirrorJournal(() => new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddSeconds(++tick));
        var tracker = new MirrorJournalTracker(journal);
        journal.Record(new MirrorJournalChange(DocumentUid, "TransactionCommitted", new[] { "BIM Agentic OS wall.create" }, new[] { "x" }, Array.Empty<string>(), Array.Empty<long>(), true) { DocumentPath = document });
        var p0 = RevitJournalQuery.RawRead(tracker, true, s0, document, new MirrorJournalReadOptions(null, false));
        var p1 = RevitJournalQuery.RawRead(tracker, true, s1, document, new MirrorJournalReadOptions(0, true));
        Check(FailureShape(j0) == "failures=0 since=0 complete=true existed=false entries=[]", "pipe reply m0: the first read without peek, no failure", FailureShape(j0) + " | " + Head(j0));
        Check(FailureShape(j1) == "failures=0 since=0 complete=true existed=true entries=[]", "pipe reply m1: a peek after sequence 0 once the floor was broken: no failure injected, no entry, complete", FailureShape(j1) + " | " + Head(j1));
        Check(Uniform(j0) == Uniform(p0), "pipe reply m0 equals RevitJournalQuery.RawRead over one Core tracker, member for member (diff included)", Uniform(j0) + " vs " + Uniform(p0));
        Check(Uniform(j1) == Uniform(p1), "pipe reply m1 equals RevitJournalQuery.RawRead over one Core tracker that saw no floor and no failure, member for member (diff included)", Uniform(j1) + " vs " + Uniform(p1));
    }

    // P2-32: client-side write progress at the P2-31 mid-args break. The fake's queued count (P2-31) cannot tell on
    // Windows a pending client write from buffered bytes, so this measures the client: Core's test seam
    // RevitCommandService.WriteProgress ([ThreadStatic], null in production) makes the real pipe transport hand the request
    // to the pipe in WriteProgressChunk-byte pieces and report (bytes handed so far, wire bytes) before the first piece and
    // after each piece whose Write returned. Against a fresh -BreakAfterBytes 4096 fake: the CLI sends the same large
    // floor.create as P2-31 (no seam: one Write), then RevitCommandService.Run sends that very envelope in process with the
    // seam set. Both are broken after 4096 bytes; the seam run's line equals the CLI's (same code, field and detail, exit 1
    // for the CLI), the seam's wire bytes equal WireLine plus Environment.NewLine, and the bytes handed when the fake
    // closed are pinned per OS (see the measured values below). Static pin: no production source assigns the seam, and it is null on the test thread
    // before and after the run.
    const string WriteProgressFloor = "p2-32-floor";
    static readonly string[] WriteProgressRequestsBefore = { "p2-32-levels", "p2-32-floor-types" };
    const string WriteProgressService = "core/Bim.Core/RevitCommandsService.cs";

    static void RunWriteProgressLoop(string root, string dotnet, string pwsh, string cliDll, string runDirectory)
    {
        void Check(bool condition, string name, string detail = "") => MirrorDriftLoopChecks.Check(condition, "client write progress at a mid-args break: " + name, detail);
        var os = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macos" : "linux";

        // Static pin: the seam is named only in RevitCommandsService.cs among the production sources, declared without an
        // initializer and never assigned there.
        var naming = new List<string>();
        foreach (var top in new[] { "core", "interfaces", "runtimes", "adapters", "evaluation" })
        {
            var directory = Path.Combine(root, top);
            if (!Directory.Exists(directory)) continue;
            foreach (var file in Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (relative.Contains("/bin/", StringComparison.Ordinal) || relative.Contains("/obj/", StringComparison.Ordinal)) continue;
                if (File.ReadAllText(file).Contains("WriteProgress", StringComparison.Ordinal)) naming.Add(relative);
            }
        }
        naming.Sort(StringComparer.Ordinal);
        Check(naming.SequenceEqual(new[] { WriteProgressService }), "static pin: among the production sources only " + WriteProgressService + " names the write-progress seam", string.Join(",", naming));
        var service = File.ReadAllText(Path.Combine(root, WriteProgressService));
        // Comments stripped, the code of RevitCommandsService.cs names the seam exactly twice: its declaration and the one
        // read in WriteRequest. Any assignment (=, +=, -=, ??=) or other use is a third occurrence; a planted self-test
        // shows those forms are caught while a mention in a comment is not.
        const string seamDeclaration = "[ThreadStatic] internal static Action<int, int>? WriteProgress;";
        const string seamRead = "var progress = WriteProgress;";
        static int Uses(string source) => System.Text.RegularExpressions.Regex.Matches(MacCode(source), @"\bWriteProgress\b").Count;
        static bool Pinned(string source) => Uses(source) == 2 && MacCode(source).Contains(seamDeclaration, StringComparison.Ordinal) && MacCode(source).Contains(seamRead, StringComparison.Ordinal);
        // P2-54: the service is read through MacCodeChecked: a malformed raw string there is one named red, these skipped.
        if (MacCodeChecked(WriteProgressService, service, (condition, name, detail) => Check(condition, name, detail)) is not null)
        {
            Check(Pinned(service),
                "static pin: with comments stripped the seam occurs exactly twice in " + WriteProgressService + " (its [ThreadStatic] declaration without an initializer and the one read): never assigned in production source (null unless a test sets it)",
                "code occurrences " + Uses(service));
            var planted = new[] { "\nstatic void P() { WriteProgress += (_, _) => { }; }\n", "\nstatic void P(Action<int, int> x) { WriteProgress ??= x; }\n", "\nstatic void P() { WriteProgress -= null; }\n", "\nstatic void P() { WriteProgress = null; }\n" };
            Check(planted.All(plant => !Pinned(service + plant)) && Pinned(service + "\n// WriteProgress = x;\n/* WriteProgress += y; */\n"),
                "static pin self-test: a planted WriteProgress +=, ??=, -= or = is caught, a mention in a comment is not", string.Join(",", planted.Select(plant => Uses(service + plant))));
        }
        Check(RevitCommandService.WriteProgress is null, "the seam is null on the test thread before the run");

        using var h = new Harness(root, dotnet, pwsh, cliDll, runDirectory, "Drift-Pipe-WriteProgress.rvt", WriteProgressRequestsBefore.Length + 2, breakAfterBytes: MidArgsBreakBytes);
        if (!h.WaitReady(out var notReady)) { Check(false, "fake add-in pipe ready with -BreakAfterBytes " + MidArgsBreakBytes, notReady); return; }
        var levels = h.Command("p2-32-levels", "query.levels", _ => { });
        var floorTypes = h.Command("p2-32-floor-types", "query.floor_types", _ => { });
        if (!Succeeded(levels) || !Succeeded(floorTypes)) { Check(false, "query.levels and query.floor_types succeed", R(levels) + " | " + R(floorTypes)); return; }
        var cli = h.Command(WriteProgressFloor, "floor.create", w => BigFloorArgs(w, Pick(levels.Out, "levels", "name", "Level 1"), Pick(floorTypes.Out, "floor_types", "name", "Generic 150mm")));
        var envelope = File.ReadAllText(Directory.GetFiles(h.Scratch, "*-envelope-floor.create.json").Single(), Utf8);
        var wire = RevitCommandProtocol.WireLine(RevitCommandProtocol.Parse(envelope));
        var wireBytes = Utf8.GetByteCount(wire + Environment.NewLine);

        // The fake's pipe name (Harness keeps it private) and, off Windows, the socket directory Core's client resolves.
        var pipe = typeof(Harness).GetField("pipe", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(h) as string;
        if (pipe is null) { Check(false, "the harness pipe name is readable"); return; }
        // scripts/verify.ps1 gives this process a long TMPDIR, while the fake listens under UnixTemp (sockets: 108-byte
        // limit). .NET caches the pipe socket prefix (PipeStream.s_pipePrefix, from Path.GetTempPath) for the process on
        // first use, so TMPDIR is UnixTemp when that cache is made (forced here by reading it by reflection) and while
        // Core's client runs. Only TMPDIR is restored afterwards: the cached prefix stays UnixTemp for the rest of this
        // process. Order dependency: no earlier check of this process may open a pipe client off Windows (none does), or
        // the prefix is already cached elsewhere and the check below fails by name.
        Check(MidArgsBreakBytes % RevitCommandService.WriteProgressChunk == 0,
            "precondition: the break point (" + MidArgsBreakBytes + " bytes) is a whole number of " + RevitCommandService.WriteProgressChunk + "-byte pieces, so a piece ends exactly where the fake stops reading");
        var savedTemp = Environment.GetEnvironmentVariable("TMPDIR");
        var reports = new List<(int Written, int Total, long Ms)>();
        var clock = Stopwatch.StartNew();
        RevitCommandResult? seam = null;
        var thrown = "";
        string? wrongPrefix = null;
        try
        {
            if (!OperatingSystem.IsWindows())
            {
                Environment.SetEnvironmentVariable("TMPDIR", UnixTemp);
                var prefixField = typeof(System.IO.Pipes.PipeStream).GetField("s_pipePrefix", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
                var prefix = prefixField?.GetValue(null) as string;
                if (prefix is null)
                    Console.WriteLine("::warning::drift-loop: client write progress at a mid-args break: PipeStream.s_pipePrefix is not readable on this runtime ("
                        + (prefixField is null ? "no such field" : "not a string") + "); the socket directory Core's client resolves is not confirmed (a wrong one ends in pipe_connect_timeout below)");
                else if (prefix != UnixPipePrefix) wrongPrefix = prefix;
            }
            if (wrongPrefix is null)
            {
                RevitCommandService.WriteProgress = (written, total) => reports.Add((written, total, clock.ElapsedMilliseconds));
                seam = RevitCommandService.Run(pipe, envelope, RevitCommandPolicy.ForRepository(root), RevitCommandService.PipeTransportWithReadTimeout(TimeSpan.FromMilliseconds(Math.Max(1, h.Budget()))));
            }
        }
        catch (Exception failure) { thrown = failure.GetType().Name + ": " + failure.Message; }
        finally
        {
            RevitCommandService.WriteProgress = null;
            if (!OperatingSystem.IsWindows()) Environment.SetEnvironmentVariable("TMPDIR", savedTemp);
        }
        if (wrongPrefix is not null) { Check(false, "Core's pipe client resolves sockets under " + UnixTemp + " (PipeStream socket prefix)", wrongPrefix); return; }
        var elapsed = clock.ElapsedMilliseconds;
        Check(RevitCommandService.WriteProgress is null, "the seam is null on the test thread after the run");
        var (exited, exit, error) = h.End();
        var received = h.Received();

        var handed = reports.Count > 0 ? reports[^1].Written : -1;
        var brokenLines = received.Skip(WriteProgressRequestsBefore.Length).ToArray();
        int Read(string line) { var p = line.Split(':'); return p.Length == 4 && p[0] + ":" == MidArgsLogPrefix && int.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : -1; }
        var measured = "os=" + os + " wire_bytes=" + wireBytes + " chunk=" + RevitCommandService.WriteProgressChunk + " reports=" + reports.Count + " handed=" + handed
            + " unhanded=" + (handed < 0 ? "<none>" : (wireBytes - handed).ToString(CultureInfo.InvariantCulture))
            + " last_report_ms=" + (reports.Count > 0 ? reports[^1].Ms.ToString(CultureInfo.InvariantCulture) : "<none>") + " elapsed_ms=" + elapsed
            + " fake=" + string.Join(",", brokenLines) + " seam_line=" + (seam?.Line ?? "<none> " + thrown);

        Check(reports.Count > 0 && reports[0].Written == 0 && reports.All(x => x.Total == wireBytes),
            "the seam reported 0 of the wire bytes before the first piece, and its wire bytes are WireLine of the CLI's envelope plus Environment.NewLine", measured);
        Check(reports.Zip(reports.Skip(1)).All(x => x.Second.Written > x.First.Written && x.Second.Written - x.First.Written <= RevitCommandService.WriteProgressChunk),
            "each report after a returned Write grows by one piece of at most " + RevitCommandService.WriteProgressChunk + " bytes", measured);
        Check(brokenLines.Length == 2 && brokenLines.All(x => Read(x) == MidArgsBreakBytes)
            && received.Take(WriteProgressRequestsBefore.Length).SequenceEqual(WriteProgressRequestsBefore),
            "the fake logged the two queries and two broken-after lines, each after reading exactly " + MidArgsBreakBytes + " bytes (CLI, then the seam run)", string.Join(",", received));
        Check(exited && exit == 0 && error.Length == 0, "the fake add-in exits 0 with an empty stderr", "exited " + exited + " exit " + exit + " " + error);
        // The seam changes neither the bytes nor the answer: the CLI (no seam) and the seam run end with the same line,
        // the P2-31 failure (pipe_io_error, field pipe_name, detail IOException), exit 1 for the CLI.
        Check(cli.Exit == 1 && Status(cli.Out) == "failed" && Text(cli.Out, "code") == "pipe_io_error" && Text(cli.Out, "field") == "pipe_name" && Text(cli.Out, "detail") == "IOException",
            "the CLI's floor.create broken after " + MidArgsBreakBytes + " bytes: exit 1, pipe_io_error, field pipe_name, detail IOException on " + os, R(cli));
        Check(seam is { IsError: true, Forwarded: true } && seam.Line == cli.Out, "the seam run's line equals the CLI's line (same failure, nothing changed by the seam)", measured + " | " + R(cli));
        // P2-32: measured by deliberate probe reds (Windows run 44484659892, Linux run 44487717843). Windows (named pipe,
        // inbound quota 0): the seam saw 4096 of 39727 bytes handed, exactly what the fake read; the fifth piece's Write
        // was still pending when the fake closed (it failed about 200 ms after the last report), and the fake's queued
        // count was 1024 for the seam run (that one pending piece) but 35631 for the CLI's single Write (its whole pending
        // remainder): PeekNamedPipe counts a pending client write, so the P2-31 "queued == unread" on Windows was the
        // client still writing. Linux (Unix socket): every byte was handed (39736 of 39736) about 200 ms before the close
        // and both runs left 35640 bytes queued in the fake's socket: the client's write had completed, nothing was still
        // being written. Other OSes have not been probed (macOS does not run mirror-journal) and fail here until one is.
        long Queued(string line) { var p = line.Split(':'); return p.Length == 4 && long.TryParse(p[3], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var q) ? q : long.MinValue; }
        var cliQueued = brokenLines.Length == 2 ? Queued(brokenLines[0]) : long.MinValue;
        var seamQueued = brokenLines.Length == 2 ? Queued(brokenLines[1]) : long.MinValue;
        if (OperatingSystem.IsWindows())
            Check(handed == MidArgsBreakBytes && handed < wireBytes && seamQueued == RevitCommandService.WriteProgressChunk && cliQueued == wireBytes - MidArgsBreakBytes,
                "windows: when the fake closed the client had handed only the " + MidArgsBreakBytes + " bytes the fake read (written < wire bytes: still writing); the fake's queued count is the pending write (one "
                + RevitCommandService.WriteProgressChunk + "-byte piece with the seam, the whole remainder for the CLI's single Write)", measured);
        else if (OperatingSystem.IsLinux())
            Check(handed == wireBytes && cliQueued == wireBytes - MidArgsBreakBytes && seamQueued == cliQueued,
                "linux: the client had handed every wire byte before the fake closed (its write completed) and the unread remainder sat queued in the fake's socket in both runs", measured);
        else Check(false, os + ": the bytes handed at a mid-args break have not been observed by a probe on this OS", measured);
    }

    // P2-33: the P2-32 write-progress measurement as its own section, run on every OS (macOS through the CI step
    // "Write progress at a mid-args break (macOS)", which runs only this section: Program.cs --write-progress-only).
    // Against a fresh -BreakAfterBytes 4096 fake: the real CLI process sends the large floor.create (no seam, one Write),
    // then RevitCommandService.Run sends that very envelope in process with the seam set, to Harness.Pipe (no reflection).
    // The CLI process's line is the seam run's line byte for byte; the bytes handed and the fake's queued counts are pinned
    // per OS as relations to the wire bytes of that envelope (WireLine plus Environment.NewLine), no literal byte counts.
    const string PerOsFloor = "p2-33-floor";
    static readonly string[] PerOsRequestsBefore = { "p2-33-levels", "p2-33-floor-types" };

    // P2-36/P2-37: what one macOS seam run's lever did: how often PipeConnected ran (once per WriteRequest, so once per
    // request line), the client socket's send buffer read before the set, the value asked for (P2-41), the value read back
    // after it, and any error.
    sealed class LeverRecord
    {
        public int Calls;
        public int Default = -1;
        public int Requested = -1;
        public int Set = -1;
        public string Error = "";
        // P2-48: numbers through MacNumber (InvariantCulture), pinned under a '~' culture by MacSelfTestPins.
        public override string ToString() => "calls=" + MacNumber(Calls) + " default=" + MacNumber(Default) + " requested=" + MacNumber(Requested) + " set=" + MacNumber(Set) + " error=" + (Error.Length == 0 ? "<none>" : Error);
    }

    // P2-40: the lowered lever's ratio (3/4 of the client's default send buffer), declared once: the second macOS seam
    // run's SendBufferLever and the requested value its setup check compares the read-back against both use this pair.
    const int LoweredNumerator = 3;
    const int LoweredDenominator = 4;

    // P2-41: the macOS send-buffer gate as data, so its planted self-tests run the very checks the seam runs feed:
    // what each lever did, the kept/requested lowered value, the fake's read and receive buffer, and the counts.
    sealed record MacSendBufferCounts(bool LeversOk, int SendBuffer, int RaisedDefault, int LoweredDefault, int Raised, int Lowered, int RequestedLowered,
        int InBuffer, int Read, int Chunk, long WireBytes, long SeamQueued, long Handed, long CliQueued, bool LoweredRun, long LoweredQueued, long LoweredHanded);

    // P2-42: the recorded macOS values (P2-37 probe red 44853016956 and P2-38 green: default send buffer 8192, raised
    // 16384, lowered requested and kept 6144, InBufferSize 32768, read 4096, 1024-byte piece, wire 39757, raised queued
    // 16384 / handed 20480, CLI queued 8192; lowered queued 6144 / handed 10240 by the pinned relation): the input of the
    // pure-data self-tests on Linux and Windows (the self-tests rebuild their baseline from the default, read, receive
    // buffer, piece and wire bytes).
    static readonly MacSendBufferCounts MacRecordedCounts = new(true, 8192, 8192, 8192, 16384, 6144, 6144, 32768, 4096, 1024, 39757, 16384, 20480, 8192, true, 6144, 10240);

    const string MacLeversName = "macos setup (P2-41): each lever (raised, then lowered) ran exactly once without error";
    const string MacKeptPrefix = "macos setup (P2-39)";
    const string MacSelfTestPrefix = "macos self-test (P2-39)";
    const string MacLoweredPrefix = "macos (P2-37)";
    const string MacPreconditionPrefix = "macos precondition (P2-42: the P2-41 lever setup check gates it, so no lever clause here): ";

    // P2-42: the gate's check names after the lever setup check, in gate order, from the counts they report; the
    // self-tests compare red and not-run names against these in full.
    sealed record MacCheckNames(string Kept, string Precondition, string SelfTest, string Raised, string Lowered)
    {
        public string[] All => new[] { Kept, Precondition, SelfTest, Raised, Lowered };
    }

    // P2-43: the kept name says the requested value is the declared ratio of the default only when it is; otherwise it
    // shows the requested value alone.
    // P2-44: every number of both branches is formatted with InvariantCulture, so the text a red carries does not depend
    // on the current culture (negative values, which a lever that never ran leaves behind, would show its negative sign);
    // the planted MacRequestedTextCulture pin runs both branches under a culture whose negative sign is '~'.
    static string MacRequestedText(MacSendBufferCounts c) => c.RequestedLowered == (long)c.LoweredDefault * LoweredNumerator / LoweredDenominator
        ? MacNumber(c.RequestedLowered) + " = " + MacNumber(LoweredNumerator) + "/" + MacNumber(LoweredDenominator) + " of default " + MacNumber(c.LoweredDefault)
        : MacNumber(c.RequestedLowered);

    static string MacNumber(long value) => value.ToString(CultureInfo.InvariantCulture);

    static MacCheckNames MacNames(MacSendBufferCounts c) => new(
        MacKeptPrefix + ": the kernel kept the lowered send buffer the lever requested (measured lowered=" + MacNumber(c.Lowered) + ", requested=" + MacRequestedText(c) + ")",
        MacPreconditionPrefix + "each lever's client default send buffer == the default unix send buffer; raised > default is a whole multiple of the " + MacNumber(c.Chunk) + "-byte piece, as are the " + MacNumber(c.Read) + " bytes the fake reads; a kept lowered value (0 < lowered < default; rounding is the P2-39 setup check) differs from them (P2-38: handed == read + lowered is not 2 x read); and the fake's receive buffer (InBufferSize, all broken-after lines equal) is above the raised send buffer",
        MacSelfTestPrefix + ": the lowered relation rejects a planted handed == 2 x read (" + MacNumber(2L * c.Read) + ") with queued == lowered (" + MacNumber(c.Lowered) + ")",
        "macos: with the seam client's send buffer raised (and the fake's receive buffer above it), the seam run's queued (FIONREAD) == the raised send buffer and handed == the bytes the fake read plus it < wire bytes (still writing), while the CLI process (default send buffer) queues exactly the default unix send buffer: the writer's send buffer bounds the queue",
        MacLoweredPrefix + ": with the seam client's send buffer lowered below its default, the second seam run prints the CLI's line, queues exactly the lowered send buffer and hands the bytes the fake read plus it, below the default and raised runs: queued and handed follow the send buffer both ways");

    // P2-42: the line printed for a check a red setup check skips.
    static string MacNotRunNotice(string name) => "::notice::drift-loop: write progress per OS (P2-33): " + name + " not run (setup red)";

    // P2-42: what the two levers did, as the gate reads it (LeversOk, defaults, read-back values). The kept check's
    // requested value is the one the lowered lever asked for (LeverRecord.Requested), not one recomputed from its default.
    static MacSendBufferCounts WithLevers(MacSendBufferCounts c, LeverRecord raised, LeverRecord lowered) => c with
    {
        LeversOk = raised.Calls == 1 && raised.Error.Length == 0 && lowered.Calls == 1 && lowered.Error.Length == 0,
        RaisedDefault = raised.Default, LoweredDefault = lowered.Default, Raised = raised.Set, Lowered = lowered.Set,
        RequestedLowered = lowered.Requested,
    };

    // P2-50: the lowered seam run's gate fields (LoweredRun, LoweredQueued, LoweredHanded) as the live gate builds them
    // from the second seam run's result, its write-progress reports and the fake's extra broken-after line. A lowered
    // lever that never ran means that run never reached its lever (no result, no report, no line): the failed-lever pin in
    // MacSelfTestPins replays that through this helper, so its hidden_drift line also lists these three fields.
    static (bool Run, long Queued, long Handed) MacLoweredSeamFields(RevitCommandResult? seam, string cliLine, IReadOnlyList<(int Written, int Total, long Ms)> reports,
        IReadOnlyList<string> extraLines, long wireBytes, Func<string, long> queued) =>
        (seam is { IsError: true, Forwarded: true } && seam.Line == cliLine && reports.Count > 0 && reports[0].Written == 0 && reports.All(x => x.Total == wireBytes),
         extraLines.Count == 1 ? queued(extraLines[0]) : long.MinValue,
         reports.Count > 0 ? reports[reports.Count - 1].Written : -1);

    // P2-52: the per-OS fake log after its two queries, as the live gate splits it: the first two lines (the CLI
    // process's broken-after line, then the seam run's) and the rest (on macOS the lowered seam run's). A run that never
    // reached the fake leaves no line, so the next run's line takes its place (the replaced-line pin in MacSelfTestPins).
    // P2-53: lines attributed by run: when the first seam run did not reach the pipe (seamReached false: the live gate
    // passes whether it gave a write-progress report), only the CLI's line is broken-after and the rest are the later
    // runs'. P2-54: and the CLI process's line by the CLI's result (cliReached, CliReached), not by position: Broken
    // holds the CLI's line when it reached the break, then the seam run's when that did (SeamReached: its last report
    // handed at least the bytes the fake reads before breaking); the rest are the later runs' (the extra lines). The
    // CLI's line, when both logged, is the first: the CLI process runs, and ends, before the seam run starts.
    static (string[] Broken, string[] Extra) PerOsBrokenLines(IReadOnlyList<string> received, bool cliReached, bool seamReached)
    {
        var lines = received.Skip(PerOsRequestsBefore.Length).ToArray();
        var broken = (cliReached ? 1 : 0) + (seamReached ? 1 : 0);
        return (lines.Take(broken).ToArray(), lines.Skip(broken).ToArray());
    }

    // P2-54: whether the first seam run reached the fake's break, read from its write-progress reports: its last report
    // handed at least MidArgsBreakBytes (the bytes the fake reads before breaking; a run that handed fewer, or gave no
    // report, cannot have logged a broken-after line).
    static bool SeamReached(IReadOnlyList<(int Written, int Total, long Ms)> reports) => reports.Count > 0 && reports[reports.Count - 1].Written >= MidArgsBreakBytes;

    // P2-54: whether the CLI process reached the fake's break, read from its result: it failed with pipe_io_error, the
    // code of a request broken mid-write on every OS (P2-31). Limit: a pipe_io_error before the break is read as reached.
    // P2-55: pinned by a planted early pipe_io_error (Core's result carries no byte count to tell it apart).
    static bool CliReached(string cliOut) => Status(cliOut) == "failed" && Text(cliOut, "code") == "pipe_io_error";

    // P2-56: the CLI's reach told apart on the fake's side: the CLI counts as reached only when its result reads reached
    // (CliReached) and the fake logged exactly one broken-after line more than the later runs that reached the break
    // (laterReached: the seam runs whose last report handed at least MidArgsBreakBytes, SeamReached). A CLI whose pipe
    // failed with pipe_io_error before the break logs no line, so the lines equal the later runs and it is not reached.
    // Stated limit: the count says a line is missing, not whose: a later run that reported the break bytes handed but
    // logged no line is read as the CLI's missing line (the CLI then not reached, its line read as the seam run's); the
    // fake logs no per-connection id that would name the run (the fake's script is outside this pin).
    // P2-57: it decides cliReached on every OS, Linux and Windows too (the live gate's one call is not macOS-only), and
    // fails closed there: a CLI read as not reached gives PerOsBrokenLines one broken-after line fewer, so the gate's
    // "two broken-after lines" check goes red, never green. An over-count (more broken-after lines than 1 +
    // laterReached: a stray or duplicated line) reads as not reached too, so it is that red, never a line silently read
    // as the CLI's (self-tested in MacSelfTestPins).
    static bool CliReachedBreak(string cliOut, int brokenLines, int laterReached) => CliReached(cliOut) && brokenLines == 1 + laterReached;

    // P2-51: the first seam run's gate fields (SeamQueued, Handed, CliQueued) as the live gate builds them on every OS
    // (the Linux and Windows checks read the same three values): SeamQueued from the fake's second broken-after line, only
    // when it logged exactly those two (long.MinValue otherwise); CliQueued from its first, the CLI's own line, whenever it
    // logged one (P2-52; long.MinValue with none); Handed the last write-progress report (-1 with none). The raised-lever
    // pin in MacSelfTestPins replays a seam run that never reached its lever through it. P2-53: a missing report is read
    // as no seam line (SeamQueued long.MinValue), so a later run's line is never read as the seam run's. P2-54: lines
    // attributed as PerOsBrokenLines splits them: SeamQueued from the last broken-after line when the seam run reached
    // the break (SeamReached) and the lines are one per reached run; CliQueued from the first only when the CLI reached it.
    static (long SeamQueued, long Handed, long CliQueued) RaisedSeamFields(IReadOnlyList<(int Written, int Total, long Ms)> reports, IReadOnlyList<string> brokenLines,
        bool cliReached, Func<string, long> queued) =>
        (SeamReached(reports) && brokenLines.Count == (cliReached ? 2 : 1) ? queued(brokenLines[brokenLines.Count - 1]) : long.MinValue,
         reports.Count > 0 ? reports[reports.Count - 1].Written : -1,
         cliReached && brokenLines.Count is 1 or 2 ? queued(brokenLines[0]) : long.MinValue);

    // P2-44/P2-45: what a pair of lever records breaks, read from the records themselves: for each lever (raised, then
    // lowered) 'calls=N' when it did not run exactly once and 'error' when it recorded one. The self-tests check it
    // against WithLevers' LeversOk and the labels of the planted lever records.
    static string[] LeverFailures(LeverRecord raised, LeverRecord lowered)
    {
        var failures = new List<string>();
        foreach (var (which, record) in new[] { ("raised", raised), ("lowered", lowered) })
        {
            if (record.Calls != 1) failures.Add(which + " calls=" + MacNumber(record.Calls));
            if (record.Error.Length != 0) failures.Add(which + " error");
        }
        return failures.ToArray();
    }

    // P2-47: the kept setup check's condition (the kernel kept the lowered value the lever requested), shared by the gate
    // and the drift check's gating in MacLiveChecks.
    static bool MacLoweredKept(MacSendBufferCounts c) => c.Lowered == c.RequestedLowered;

    // P2-41: the macOS checks in order as (passed, name); checks skipped because a setup check is red are added to notRun
    // (their names), so the caller prints one 'not run (setup red)' line for each.
    static List<(bool Ok, string Name)> MacSendBufferChecks(MacSendBufferCounts c, List<string> notRun)
    {
        var checks = new List<(bool Ok, string Name)>();
        var names = MacNames(c);
        var (kept, preconditionName, selfTest, raisedName, loweredName) = (names.Kept, names.Precondition, names.SelfTest, names.Raised, names.Lowered);
        // P2-41: a failed lever (not exactly one call, or an error) is one named setup red; nothing else runs, each
        // skipped check is a not-run line (before P2-41 it was the rounding setup red plus precondition and relation reds).
        checks.Add((c.LeversOk, MacLeversName));
        if (!c.LeversOk) { notRun.AddRange(names.All); return checks; }
        // P2-39: a kernel that rounds the lowered send buffer (kept != requested) is a named setup red carrying the
        // measured value, not a relation red.
        // P2-39 probe red (run 44927109449) planted lowered - 1: named red "measured lowered=6143, requested=6144".
        // P2-40: this is the only check that names kept != requested: the precondition does not repeat it, and the
        // lowered-run checks below (its self-test and relation, which read the kept value) run only when it holds, so a
        // rounded lowered value is exactly one red, this one.
        // P2-40 probe red (run 45243506492) planted lowered - 1: this setup check was the only macOS red.
        // P2-42: no LeversOk clause here or in the precondition: a failed lever returns above (the P2-41 setup check), so
        // every check below runs only with LeversOk true.
        var loweredKept = MacLoweredKept(c);
        checks.Add((loweredKept, kept));
        // P2-40: no lowered % chunk clause: LoweredCounts requires handed == read + lowered and handed % chunk == 0, so with
        // read % chunk == 0 (checked here) a lowered value that is not a whole number of pieces already fails the lowered
        // relation. The lowered clauses apply to a kept value only (a rounded one is the setup red above).
        var precondition = c.SendBuffer > 0 && c.RaisedDefault == c.SendBuffer && c.LoweredDefault == c.SendBuffer
            && c.Raised > c.SendBuffer && c.Raised % c.Chunk == 0 && c.InBuffer > c.Raised && c.Read % c.Chunk == 0
            && (!loweredKept || (c.Lowered > 0 && c.Lowered < c.SendBuffer && c.Lowered != c.Read));
        checks.Add((precondition, preconditionName));
        // P2-38: the precondition guards every macOS relation once; a relation cannot pass without it.
        void Relation(bool relation, string name) => checks.Add((precondition && relation, name));
        // P2-39: the lowered queued/handed relation, once; its planted self-test proves it rejects handed == 2 x read
        // (the precondition's lowered != read makes read + lowered != 2 x read), so no separate != 2 x read clause.
        bool LoweredCounts(long queued, long handedBytes) => queued == c.Lowered && handedBytes == c.Read + c.Lowered && handedBytes % c.Chunk == 0;
        // P2-39 probe red (run 44927109449) asserted acceptance and failed: the relation rejects handed 8192 == 2 x read.
        if (loweredKept) Relation(!LoweredCounts(c.Lowered, 2L * c.Read), selfTest); else notRun.Add(selfTest);
        Relation(c.SeamQueued == c.Raised && c.Handed == c.Read + c.Raised && c.Handed == c.Read + c.SeamQueued && c.Handed % c.Chunk == 0 && c.Handed < c.WireBytes
            && c.SeamQueued < c.InBuffer && c.CliQueued == c.SendBuffer && c.CliQueued < c.SeamQueued && c.CliQueued < c.WireBytes - c.Read, raisedName);
        if (loweredKept) Relation(c.LoweredRun && LoweredCounts(c.LoweredQueued, c.LoweredHanded) && c.LoweredQueued < c.CliQueued && c.LoweredHanded < c.Handed, loweredName); else notRun.Add(loweredName);
        return checks;
    }

    // P2-41: the planted self-tests of the macOS gate. The baseline is built from the measured default send buffer, the
    // fake's read and receive buffer and the wire bytes by the pinned relations (raised = 2 x default, lowered = the
    // requested ratio of it, queued = the send buffer, handed = read + it), so it is green by construction; each plant
    // changes one input and names the only red(s) and not-run lines it must give.
    static void MacSendBufferSelfTests(MacSendBufferCounts measured, Action<bool, string, string> check)
    {
        var s = measured.SendBuffer;
        var lowered = (int)((long)s * LoweredNumerator / LoweredDenominator);
        var baseline = measured with
        {
            LeversOk = true, RaisedDefault = s, LoweredDefault = s, Raised = 2 * s, Lowered = lowered, RequestedLowered = lowered,
            SeamQueued = 2L * s, Handed = measured.Read + 2L * s, CliQueued = s, LoweredRun = true, LoweredQueued = lowered, LoweredHanded = measured.Read + (long)lowered,
        };
        static LeverRecord Lever(int calls, int @default, int requested, int set, string error = "") => new() { Calls = calls, Default = @default, Requested = requested, Set = set, Error = error };
        (string[] Red, string[] NotRun, string Seen) Outcome(MacSendBufferCounts c)
        {
            var notRun = new List<string>();
            var red = MacSendBufferChecks(c, notRun).Where(x => !x.Ok).Select(x => x.Name).ToArray();
            return (red, notRun.ToArray(), MacOutcomeText(red, notRun.ToArray(), c));
        }
        // P2-42: red and not-run names are compared in full and in order (not by prefix or count).
        static bool Same(string[] names, params string[] expected) => names.SequenceEqual(expected, StringComparer.Ordinal);
        var green = Outcome(baseline);
        var fromLevers = WithLevers(baseline with { LeversOk = false, RaisedDefault = -1, LoweredDefault = -1, Raised = -1, Lowered = -1, RequestedLowered = -1 },
            Lever(1, s, 2 * s, 2 * s), Lever(1, s, lowered, lowered));
        check(green.Red.Length == 0 && green.NotRun.Length == 0 && fromLevers == baseline,
            "macos self-test (P2-41): the baseline built from the pinned relations gives no red and no not-run line (P2-42: and is what the gate reads from levers that did exactly that)", green.Seen + " from_levers=" + MacCountsDetail(fromLevers));
        var roundedInput = baseline with { Lowered = baseline.Read };
        var rounded = Outcome(roundedInput);
        var roundedNames = MacNames(roundedInput);
        // P2-46: the expected texts below are written once in MacSelfTestExpected (independent of MacNames).
        var expected = MacSelfTestExpected(s, lowered, baseline.Read, baseline.Chunk);
        // P2-42: the rounding red pinned as text: it carries the measured (rounded) and requested values.
        // P2-43 took the ratio in this text from the declared pair; P2-45 writes it as the text "3/4" (independent of the
        // declared pair), as keptLiteral does.
        var roundedKept = expected.RoundedKept;
        check(Same(rounded.Red, roundedKept) && Same(rounded.Red, roundedNames.Kept) && Same(rounded.NotRun, roundedNames.SelfTest, roundedNames.Lowered),
            "macos self-test (P2-41): a planted kernel rounding of the lowered send buffer to exactly the read size (" + MacNumber(baseline.Read) + ") gives only the setup red, and the lowered self-test and relation each print a not-run line (P2-42: names compared in full)", rounded.Seen);
        var failedInput = baseline with { LeversOk = false };
        var failedLever = Outcome(failedInput);
        var failedNames = MacNames(failedInput);
        check(Same(failedLever.Red, MacLeversName) && Same(failedLever.NotRun, failedNames.Kept, failedNames.Precondition, failedNames.SelfTest, failedNames.Raised, failedNames.Lowered),
            "macos self-test (P2-41): a planted failed lever (leversOk false) gives one named red, the lever setup check, and every other macOS check prints a not-run line (P2-42: names compared in full)", failedLever.Seen);
        // P2-42: the not-run notice text, not only the names.
        const string notice = "::notice::drift-loop: write progress per OS (P2-33): ";
        var notices = failedLever.NotRun.Select(MacNotRunNotice).ToArray();
        check(Same(notices, failedNames.All.Select(name => notice + name + " not run (setup red)").ToArray()) && Same(rounded.NotRun.Select(MacNotRunNotice).ToArray(), notice + roundedNames.SelfTest + " not run (setup red)", notice + roundedNames.Lowered + " not run (setup red)"),
            "macos self-test (P2-42): each check a red setup check skips prints '::notice::drift-loop: write progress per OS (P2-33): <name> not run (setup red)'", string.Join(" ; ", notices));
        // P2-42: a planted lowered lever whose read-back equals the configured ratio of its default but not the value it
        // asked for: the kept check compares against LeverRecord.Requested, so it is the only red (a requested value
        // recomputed from the default would pass it).
        // P2-42 red (run 45379428651, requested recomputed as 3/4 of the default): red=[] on Linux, Windows and macOS.
        var chunk = baseline.Chunk;
        var mismatchInput = WithLevers(baseline, Lever(1, s, 2 * s, 2 * s), Lever(1, s, lowered + chunk, lowered));
        var mismatch = Outcome(mismatchInput);
        var mismatchNames = MacNames(mismatchInput);
        check(mismatchInput.RequestedLowered == lowered + chunk && Same(mismatch.Red, mismatchNames.Kept) && Same(mismatch.NotRun, mismatchNames.SelfTest, mismatchNames.Lowered),
            "macos self-test (P2-42): a planted lowered lever that requested " + MacNumber(lowered + chunk) + " but kept " + MacNumber(lowered) + " (the ratio of its default " + MacNumber(s) + ") gives only the kept setup red: the gate compares against LeverRecord.Requested", mismatch.Seen);
        // P2-43: the mismatch red as text: a requested value that is not the declared ratio of the default shows the
        // requested value only (no ' = 3/4 of default' claim it does not meet).
        var mismatchKept = expected.MismatchKept;
        check(Same(mismatch.Red, mismatchKept),
            "macos self-test (P2-43): the planted requested/kept mismatch red names the requested value only (" + MacNumber(lowered + chunk) + "), not as 3/4 of the default", mismatch.Seen);

        // P2-43: the gate's check names pinned as independently written text (not only through MacNames): the kept name
        // of a requested value that is the declared ratio, the precondition, the lowered self-test and the lowered relation.
        // P2-44: the ratio in this pin is the written text "3/4", not the declared pair: the pin is independent of the
        // constants the name is built from (a changed pair must be stated here and in the row, not followed silently).
        var baselineNames = MacNames(baseline);
        var keptLiteral = expected.Kept;
        var preconditionLiteral = expected.Precondition;
        var selfTestLiteral = expected.SelfTest;
        const string loweredLiteral = "macos (P2-37): with the seam client's send buffer lowered below its default, the second seam run prints the CLI's line, queues exactly the lowered send buffer and hands the bytes the fake read plus it, below the default and raised runs: queued and handed follow the send buffer both ways";
        check(baselineNames.Kept == keptLiteral && baselineNames.Precondition == preconditionLiteral && baselineNames.SelfTest == selfTestLiteral && baselineNames.Lowered == loweredLiteral,
            "macos self-test (P2-43): the kept, precondition, lowered self-test and lowered relation names equal their independently written text",
            "kept=" + baselineNames.Kept + " | precondition=" + baselineNames.Precondition + " | self_test=" + baselineNames.SelfTest + " | lowered=" + baselineNames.Lowered);

        // P2-44: the two names P2-43 left unpinned, as independently written text as well, so every name the macOS gate
        // prints is pinned: the raised relation's name, and the lever setup check's name through the red a failed lever
        // gives (not by reading MacLeversName into the expectation).
        const string raisedLiteral = "macos: with the seam client's send buffer raised (and the fake's receive buffer above it), the seam run's queued (FIONREAD) == the raised send buffer and handed == the bytes the fake read plus it < wire bytes (still writing), while the CLI process (default send buffer) queues exactly the default unix send buffer: the writer's send buffer bounds the queue";
        const string leversLiteral = "macos setup (P2-41): each lever (raised, then lowered) ran exactly once without error";
        check(baselineNames.Raised == raisedLiteral && Same(failedLever.Red, leversLiteral),
            "macos self-test (P2-44): the raised relation name and the lever setup red equal their independently written text",
            "raised=" + baselineNames.Raised + " | levers_red=" + string.Join(" ; ", failedLever.Red));

        // P2-43: lever records that did not run exactly once, or recorded an error, planted through WithLevers (values
        // otherwise as the baseline levers): each gives only the P2-41 lever setup red and every other check a not-run line.
        var raisedOk = Lever(1, s, 2 * s, 2 * s);
        var loweredOk = Lever(1, s, lowered, lowered);
        // P2-44: a lever that never ran keeps its record's -1 default, requested and read-back values.
        var neverRan = Lever(0, -1, -1, -1);
        var leverPlants = new (string What, LeverRecord Raised, LeverRecord Lowered)[]
        {
            ("raised calls=0", neverRan, loweredOk),
            ("raised calls=2", Lever(2, s, 2 * s, 2 * s), loweredOk),
            ("lowered calls=0", raisedOk, neverRan),
            ("lowered calls=2", raisedOk, Lever(2, s, lowered, lowered)),
            ("raised error", Lever(1, s, 2 * s, 2 * s, "planted raised error"), loweredOk),
            ("lowered error", raisedOk, Lever(1, s, lowered, lowered, "planted lowered error")),
        };
        // P2-44: what a pair of lever records breaks, read from the records themselves (which lever, and whether it did
        // not run exactly once or recorded an error). This replaces the always-true leverPlants.Length == 6 clause: each
        // plant must break exactly one thing, that one must be what its label says, the levers must be ok exactly when
        // nothing is broken, and the plants together must cover both levers x (calls 0, calls 2, an error).
        // P2-45: LeverFailures is a named class-level helper (beside WithLevers), no longer local to this self-test.
        var leverSeen = new List<string>();
        var covered = new SortedSet<string>(StringComparer.Ordinal);
        var leverPlantsOk = LeverFailures(raisedOk, loweredOk).Length == 0 && WithLevers(baseline, raisedOk, loweredOk).LeversOk;
        foreach (var (what, raisedLever, loweredLever) in leverPlants)
        {
            var input = WithLevers(baseline, raisedLever, loweredLever);
            var outcome = Outcome(input);
            var failures = LeverFailures(raisedLever, loweredLever);
            if (failures.Length == 1) covered.Add(failures[0]);
            leverPlantsOk &= failures.Length == 1 && failures[0] == what && !input.LeversOk
                && Same(outcome.Red, MacLeversName) && Same(outcome.NotRun, MacNames(input).All);
            // P2-48: with the planted lever records (their invariant text, LeverRecord.ToString).
            leverSeen.Add(what + ": raised_lever " + raisedLever + " lowered_lever " + loweredLever + " " + outcome.Seen);
        }
        check(leverPlantsOk && covered.SequenceEqual(new[] { "lowered calls=0", "lowered calls=2", "lowered error", "raised calls=0", "raised calls=2", "raised error" }, StringComparer.Ordinal),
            "macos self-test (P2-43): planted lever records (raised or lowered with calls 0 or 2, or with an error) through WithLevers give only the lever setup red '" + MacLeversName + "' and five not-run lines (P2-44: each plant breaks exactly the one thing its label names, and the six cover both levers x calls 0, calls 2 and an error)",
            string.Join(" || ", leverSeen) + " || covered=[" + string.Join(" ; ", covered) + "]");

        // P2-44: the not-run names of the calls=0 plants as written text. A lowered lever that never ran leaves -1 in
        // the kept check's measured and requested values and in the lowered self-test's queued value (3/4 of a -1
        // default truncates to 0, so the requested value is not the ratio of it and the kept name shows it alone);
        // a raised lever that never ran leaves no -1 anywhere, because no name reads the raised values.
        var zeroLowered = Outcome(WithLevers(baseline, raisedOk, neverRan));
        var zeroRaised = Outcome(WithLevers(baseline, neverRan, loweredOk));
        const string zeroKeptLiteral = "macos setup (P2-39): the kernel kept the lowered send buffer the lever requested (measured lowered=-1, requested=-1)";
        var zeroSelfTestLiteral = expected.ZeroSelfTest;
        check(Same(zeroLowered.Red, leversLiteral) && Same(zeroLowered.NotRun, zeroKeptLiteral, preconditionLiteral, zeroSelfTestLiteral, raisedLiteral, loweredLiteral)
            && Same(zeroRaised.Red, leversLiteral) && Same(zeroRaised.NotRun, keptLiteral, preconditionLiteral, selfTestLiteral, raisedLiteral, loweredLiteral),
            "macos self-test (P2-44): a lowered lever that never ran prints its -1 measured, requested and queued values in the not-run names as written text, and a raised lever that never ran prints the baseline names",
            "lowered_zero=[" + string.Join(" ; ", zeroLowered.NotRun) + "] raised_zero=[" + string.Join(" ; ", zeroRaised.NotRun) + "]");
    }

    // P2-46: the texts MacSendBufferSelfTests expects (rounded and mismatch kept reds, the kept, precondition and lowered
    // self-test names, and the lowered self-test name of a lowered lever that never ran), written independently of
    // MacNames from the baseline's default, lowered, read and piece values.
    sealed record MacSelfTestTexts(string RoundedKept, string MismatchKept, string Kept, string Precondition, string SelfTest, string ZeroSelfTest);

    // P2-48: the expected texts as check detail, field by field (not the record's ToString).
    static string MacSelfTestTextsDetail(MacSelfTestTexts t) => "rounded_kept=[" + t.RoundedKept + "] mismatch_kept=[" + t.MismatchKept + "] kept=[" + t.Kept
        + "] precondition=[" + t.Precondition + "] self_test=[" + t.SelfTest + "] zero_self_test=[" + t.ZeroSelfTest + "]";

    static MacSelfTestTexts MacSelfTestExpected(int s, int lowered, int read, int chunk) => new(
        "macos setup (P2-39): the kernel kept the lowered send buffer the lever requested (measured lowered=" + MacNumber(read) + ", requested=" + MacNumber(lowered) + " = 3/4 of default " + MacNumber(s) + ")",
        "macos setup (P2-39): the kernel kept the lowered send buffer the lever requested (measured lowered=" + MacNumber(lowered) + ", requested=" + MacNumber(lowered + chunk) + ")",
        "macos setup (P2-39): the kernel kept the lowered send buffer the lever requested (measured lowered=" + MacNumber(lowered) + ", requested=" + MacNumber(lowered) + " = 3/4 of default " + MacNumber(s) + ")",
        "macos precondition (P2-42: the P2-41 lever setup check gates it, so no lever clause here): each lever's client default send buffer == the default unix send buffer; raised > default is a whole multiple of the "
            + MacNumber(chunk) + "-byte piece, as are the " + MacNumber(read) + " bytes the fake reads; a kept lowered value (0 < lowered < default; rounding is the P2-39 setup check) differs from them (P2-38: handed == read + lowered is not 2 x read); and the fake's receive buffer (InBufferSize, all broken-after lines equal) is above the raised send buffer",
        "macos self-test (P2-39): the lowered relation rejects a planted handed == 2 x read (" + MacNumber(2L * read) + ") with queued == lowered (" + MacNumber(lowered) + ")",
        "macos self-test (P2-39): the lowered relation rejects a planted handed == 2 x read (" + MacNumber(2L * read) + ") with queued == lowered (-1)");

    // P2-46: the macOS counts notice text (every value the gate reads, once), with InvariantCulture numbers.
    static string MacCountsText(MacSendBufferCounts c) => "macos send buffer counts (P2-37): wire=" + MacNumber(c.WireBytes) + " read=" + MacNumber(c.Read) + " in_buffer=" + MacNumber(c.InBuffer) + " default=" + MacNumber(c.SendBuffer)
        + " raised=" + MacNumber(c.Raised) + " raised_queued=" + MacNumber(c.SeamQueued) + " raised_handed=" + MacNumber(c.Handed) + " lowered=" + MacNumber(c.Lowered) + " lowered_requested=" + MacNumber(c.RequestedLowered) + " lowered_queued=" + MacNumber(c.LoweredQueued)
        + " lowered_handed=" + MacNumber(c.LoweredHanded) + " cli_queued=" + MacNumber(c.CliQueued);

    // P2-47: the counts as check detail text (self-test outcomes, the recorded-count pin, the drift check): the counts
    // notice text plus the fields it does not print, instead of the record's ToString.
    static string MacCountsDetail(MacSendBufferCounts c) => MacCountsText(c) + " levers_ok=" + MacBool(c.LeversOk) + " raised_default=" + MacNumber(c.RaisedDefault)
        + " lowered_default=" + MacNumber(c.LoweredDefault) + " chunk=" + MacNumber(c.Chunk) + " lowered_run=" + MacBool(c.LoweredRun);

    // P2-47: a self-test outcome as detail text: the red and not-run names, then the counts (MacCountsDetail).
    static string MacOutcomeText(string[] red, string[] notRun, MacSendBufferCounts c) =>
        "red=[" + string.Join(" ; ", red) + "] not_run=[" + string.Join(" ; ", notRun) + "] counts=" + MacCountsDetail(c);

    const string MacDriftName = "macos pin (P2-45): the live gate's counts equal the recorded macOS counts (MacRecordedCounts) field by field";

    // P2-46: the live macOS checks: the gate (MacSendBufferChecks), then the recorded-count drift check. A failed lever
    // is the gate's one setup red; its record (LeversOk false, -1 values) would also differ from the recorded counts, so
    // the drift check does not run then and prints a not-run line like the gate's skipped checks.
    // P2-47: likewise a kernel rounding of the lowered value is the gate's one kept setup red; the rounded value would
    // also differ from the recorded lowered value, so the drift check runs only when the lowered value was kept too.
    static List<(bool Ok, string Name)> MacLiveChecks(MacSendBufferCounts live, MacSendBufferCounts recorded, List<string> notRun)
    {
        var checks = MacSendBufferChecks(live, notRun);
        if (live.LeversOk && MacLoweredKept(live)) checks.Add((MacCountsDrift(live, recorded).Length == 0, MacDriftName));
        else notRun.Add(MacDriftName);
        return checks;
    }

    // P2-48: the drift check's not-run line: the gate's not-run notice plus the drift fields the red setup check hides
    // (MacCountsDrift of the live counts against the recorded ones), so a rounded lowered value or a failed lever still
    // shows which recorded counts the run differs from.
    // P2-49: the suffix only when a field differs (the plain not-run notice otherwise, no empty hidden_drift=[]); a failed
    // lever's line lists LeversOk and the -1 values of the lever that never ran (pinned in MacSelfTestPins).
    static string MacDriftNotRunNotice(MacSendBufferCounts live, MacSendBufferCounts recorded)
    {
        var drift = MacCountsDrift(live, recorded);
        return MacNotRunNotice(MacDriftName) + (drift.Length == 0 ? "" : " hidden_drift=[" + string.Join(" ; ", drift) + "]");
    }

    // P2-46: the record's fields in the order MacCountsDrift lists them: the parameters of its positional (primary)
    // constructor, the only public one with more than one parameter (not the metadata order of its properties).
    static string[] MacCountsFields() => typeof(MacSendBufferCounts).GetConstructors()
        .Single(x => x.GetParameters().Length > 1).GetParameters().Select(p => p.Name ?? "").ToArray();

    // P2-49: builds a value with the given current culture and restores the caller's culture afterwards, also when the
    // build throws: the one culture swap of the macOS culture pins (MacSelfTestPins, MacRequestedTextCulture).
    static T UnderCulture<T>(CultureInfo culture, Func<T> build)
    {
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = culture;
            return build();
        }
        finally { CultureInfo.CurrentCulture = saved; }
    }

    // P2-50: the '~' negative-sign culture of the macOS culture pins, built here only (MacSelfTestPins and
    // MacRequestedTextCulture call it): a fresh writable clone of the invariant culture whose negative sign is '~'.
    static CultureInfo MacTildeCulture()
    {
        var tilde = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        tilde.NumberFormat.NegativeSign = "~";
        return tilde;
    }

    // P2-50: a boolean as macOS check detail text ('True' or 'False'), the one spelling of it in the macOS helpers.
    static string MacBool(bool value) => value ? "True" : "False";

    // P2-46: the self-tests' expected texts, the counts notice and the live checks around the drift check, as pure data
    // on every OS: planted negative values under a culture whose negative sign is '~' give the same texts as written
    // with '-' (and as under the invariant culture); a failed lever is one red (the drift check is a not-run line); a
    // drifted recorded count is one red; the drift fields follow the record's positional constructor parameters.
    static void MacSelfTestPins(Action<bool, string, string> check)
    {
        // P2-50: the '~' culture from its one builder.
        var exotic = MacTildeCulture();
        var planted = MacRecordedCounts with { Read = -4096, InBuffer = -1, Lowered = -6144, RequestedLowered = -6144, LoweredQueued = -6144, LoweredHanded = -1 };
        var (exoticTexts, exoticCounts) = UnderCulture(exotic, () => (MacSelfTestExpected(-8192, -6144, -4096, -1024), MacCountsText(planted)));
        var (invariantTexts, invariantCounts) = UnderCulture(CultureInfo.InvariantCulture, () => (MacSelfTestExpected(-8192, -6144, -4096, -1024), MacCountsText(planted)));
        var written = new MacSelfTestTexts(
            "macos setup (P2-39): the kernel kept the lowered send buffer the lever requested (measured lowered=-4096, requested=-6144 = 3/4 of default -8192)",
            "macos setup (P2-39): the kernel kept the lowered send buffer the lever requested (measured lowered=-6144, requested=-7168)",
            "macos setup (P2-39): the kernel kept the lowered send buffer the lever requested (measured lowered=-6144, requested=-6144 = 3/4 of default -8192)",
            "macos precondition (P2-42: the P2-41 lever setup check gates it, so no lever clause here): each lever's client default send buffer == the default unix send buffer; raised > default is a whole multiple of the -1024-byte piece, as are the -4096 bytes the fake reads; a kept lowered value (0 < lowered < default; rounding is the P2-39 setup check) differs from them (P2-38: handed == read + lowered is not 2 x read); and the fake's receive buffer (InBufferSize, all broken-after lines equal) is above the raised send buffer",
            "macos self-test (P2-39): the lowered relation rejects a planted handed == 2 x read (-8192) with queued == lowered (-6144)",
            "macos self-test (P2-39): the lowered relation rejects a planted handed == 2 x read (-8192) with queued == lowered (-1)");
        check(exoticTexts == written && invariantTexts == written,
            "macos pin self-test (P2-46): the self-tests' expected texts (rounded and mismatch kept reds, kept, precondition, lowered self-test and never-ran lowered self-test) write InvariantCulture numbers: planted negative under a '~' negative-sign culture they equal the text written with '-'",
            "exotic=" + MacSelfTestTextsDetail(exoticTexts) + " | invariant=" + MacSelfTestTextsDetail(invariantTexts));
        const string countsWritten = "macos send buffer counts (P2-37): wire=39757 read=-4096 in_buffer=-1 default=8192 raised=16384 raised_queued=16384 raised_handed=20480 lowered=-6144 lowered_requested=-6144 lowered_queued=-6144 lowered_handed=-1 cli_queued=8192";
        const string recordedWritten = "macos send buffer counts (P2-37): wire=39757 read=4096 in_buffer=32768 default=8192 raised=16384 raised_queued=16384 raised_handed=20480 lowered=6144 lowered_requested=6144 lowered_queued=6144 lowered_handed=10240 cli_queued=8192";
        var recordedText = MacCountsText(MacRecordedCounts);
        check(exoticCounts == countsWritten && invariantCounts == countsWritten && recordedText == recordedWritten,
            "macos pin self-test (P2-46): the macOS counts notice writes InvariantCulture numbers (planted negative under a '~' negative-sign culture it equals the text written with '-') and the recorded macOS counts give the measured notice text",
            "exotic=" + exoticCounts + " | invariant=" + invariantCounts + " | recorded=" + recordedText);

        // P2-46: a failed lever is one red, the lever setup check: the drift check (whose recorded LeversOk is true)
        // prints a not-run line after the gate's five, instead of a second red.
        (string[] Red, string[] NotRun) Live(MacSendBufferCounts c)
        {
            var notRun = new List<string>();
            var red = MacLiveChecks(c, MacRecordedCounts, notRun).Where(x => !x.Ok).Select(x => x.Name).ToArray();
            return (red, notRun.ToArray());
        }
        const string leversWritten = "macos setup (P2-41): each lever (raised, then lowered) ran exactly once without error";
        const string driftWritten = "macos pin (P2-45): the live gate's counts equal the recorded macOS counts (MacRecordedCounts) field by field";
        var failedInput = MacRecordedCounts with { LeversOk = false };
        var green = Live(MacRecordedCounts);
        var failed = Live(failedInput);
        var drifted = Live(MacRecordedCounts with { WireBytes = 39758 });
        check(green.Red.Length == 0 && green.NotRun.Length == 0
            && failed.Red.SequenceEqual(new[] { leversWritten }, StringComparer.Ordinal) && failed.NotRun.SequenceEqual(MacNames(failedInput).All.Append(driftWritten), StringComparer.Ordinal)
            && drifted.Red.SequenceEqual(new[] { driftWritten }, StringComparer.Ordinal) && drifted.NotRun.Length == 0,
            "macos pin self-test (P2-46): the live checks give no red for the recorded counts, one red (the lever setup check) for a failed lever with the drift check as a not-run line, and one red (the drift check) for a drifted wire count",
            "green=[" + string.Join(" ; ", green.Red) + "] failed=[" + string.Join(" ; ", failed.Red) + "] failed_not_run=[" + string.Join(" ; ", failed.NotRun) + "] drifted=[" + string.Join(" ; ", drifted.Red) + "]");

        // P2-47: a kernel rounding of the lowered send buffer is one red, the kept setup check: the drift check (whose
        // recorded lowered value is the kept 6144) prints a not-run line after the lowered self-test and relation.
        var roundedInput = MacRecordedCounts with { Lowered = 6143 };
        var rounded = Live(roundedInput);
        const string roundedWritten = "macos setup (P2-39): the kernel kept the lowered send buffer the lever requested (measured lowered=6143, requested=6144 = 3/4 of default 8192)";
        var roundedNames = MacNames(roundedInput);
        check(rounded.Red.SequenceEqual(new[] { roundedWritten }, StringComparer.Ordinal)
            && rounded.NotRun.SequenceEqual(new[] { roundedNames.SelfTest, roundedNames.Lowered, driftWritten }, StringComparer.Ordinal),
            "macos pin self-test (P2-47): a planted kernel rounding of the lowered send buffer (6143 kept for 6144 requested) gives one red, the kept setup check, with the lowered self-test, lowered relation and drift check as not-run lines",
            MacOutcomeText(rounded.Red, rounded.NotRun, roundedInput));

        // P2-47: the self-tests' detail text writes the counts with InvariantCulture numbers (MacCountsText and
        // MacNumber, not the record's ToString): planted negative under the '~' culture it equals the text written with '-'.
        var detailPlanted = planted with { RaisedDefault = -8192, LoweredDefault = -8192, Chunk = -1024, LeversOk = false, LoweredRun = false };
        var exoticDetail = UnderCulture(exotic, () => MacOutcomeText(new[] { "red" }, new[] { "not run" }, detailPlanted));
        var invariantDetail = UnderCulture(CultureInfo.InvariantCulture, () => MacOutcomeText(new[] { "red" }, new[] { "not run" }, detailPlanted));
        const string detailWritten = "red=[red] not_run=[not run] counts=macos send buffer counts (P2-37): wire=39757 read=-4096 in_buffer=-1 default=8192 raised=16384 raised_queued=16384 raised_handed=20480 lowered=-6144 lowered_requested=-6144 lowered_queued=-6144 lowered_handed=-1 cli_queued=8192"
            + " levers_ok=False raised_default=-8192 lowered_default=-8192 chunk=-1024 lowered_run=False";
        check(exoticDetail == detailWritten && invariantDetail == detailWritten,
            "macos pin self-test (P2-47): the self-tests' detail text writes the counts through MacCountsText and MacNumber (planted negative under a '~' negative-sign culture it equals the text written with '-'), not through the record's ToString",
            "exotic=" + exoticDetail + " | invariant=" + invariantDetail);

        // P2-46: the drift fields in the record's positional constructor parameter order, as written text.
        // P2-47: no separate one-constructor clause: MacCountsFields already takes the single public constructor with
        // more than one parameter (Single throws otherwise), so a second count of them here repeated that check.
        var fields = MacCountsFields();
        var firstLast = MacCountsDrift(MacRecordedCounts with { LoweredHanded = 1, LeversOk = false }, MacRecordedCounts);
        check(fields.SequenceEqual(new[] { "LeversOk", "SendBuffer", "RaisedDefault", "LoweredDefault", "Raised", "Lowered", "RequestedLowered", "InBuffer", "Read", "Chunk", "WireBytes", "SeamQueued", "Handed", "CliQueued", "LoweredRun", "LoweredQueued", "LoweredHanded" }, StringComparer.Ordinal)
            && firstLast.SequenceEqual(new[] { "LeversOk: live=False recorded=True", "LoweredHanded: live=1 recorded=10240" }, StringComparer.Ordinal),
            "macos pin self-test (P2-46): the recorded-count drift lists fields in the record's positional constructor parameter order (written as text), first field before last",
            "fields=[" + string.Join(" ; ", fields) + "] first_last=[" + string.Join(" ; ", firstLast) + "]");

        // P2-48: a lever record's text (the live macOS detail's raised_lever/lowered_lever and the lever-plant self-test's
        // detail) writes InvariantCulture numbers: planted negative under the '~' culture it equals the text written with '-'.
        var plantedLever = new LeverRecord { Calls = -2, Default = -8192, Requested = -6144, Set = -6143 };
        var erroredLever = new LeverRecord { Calls = 1, Default = 8192, Requested = 6144, Set = 6144, Error = "planted" };
        var (exoticLever, erroredText) = UnderCulture(exotic, () => (plantedLever.ToString(), erroredLever.ToString()));
        var invariantLever = UnderCulture(CultureInfo.InvariantCulture, () => plantedLever.ToString());
        const string leverWritten = "calls=-2 default=-8192 requested=-6144 set=-6143 error=<none>";
        check(exoticLever == leverWritten && invariantLever == leverWritten && erroredText == "calls=1 default=8192 requested=6144 set=6144 error=planted",
            "macos pin self-test (P2-48): a lever record's text writes its numbers through MacNumber (planted negative under a '~' negative-sign culture it equals the text written with '-')",
            "exotic=" + exoticLever + " | invariant=" + invariantLever + " | errored=" + erroredText);

        // P2-48: the self-test texts as detail text field by field (MacSelfTestTextsDetail), not the record's ToString.
        // P2-49: called directly (not by reflection), so a renamed helper fails to compile.
        var textsSeen = MacSelfTestTextsDetail(new MacSelfTestTexts("a", "b", "c", "d", "e", "f"));
        check(textsSeen == "rounded_kept=[a] mismatch_kept=[b] kept=[c] precondition=[d] self_test=[e] zero_self_test=[f]",
            "macos pin self-test (P2-48): the self-test expected texts print as detail field by field (MacSelfTestTextsDetail), not through the record's ToString",
            "seen=" + textsSeen);

        // P2-48: the drift check's not-run line names the drift the red setup check hides: a kernel rounding (6143 kept
        // for 6144 requested) lists the Lowered field. P2-49: called directly; with nothing drifted (the recorded counts
        // themselves, which the live gate never hands it: a not-run drift check means a failed lever or a rounded lowered
        // value, both of which differ from the recorded counts) the line is the plain not-run notice, no empty suffix.
        var roundedLine = MacDriftNotRunNotice(roundedInput, MacRecordedCounts);
        var recordedLine = MacDriftNotRunNotice(MacRecordedCounts, MacRecordedCounts);
        const string noticeWritten = "::notice::drift-loop: write progress per OS (P2-33): macos pin (P2-45): the live gate's counts equal the recorded macOS counts (MacRecordedCounts) field by field not run (setup red)";
        check(roundedLine == noticeWritten + " hidden_drift=[Lowered: live=6143 recorded=6144]" && recordedLine == noticeWritten,
            "macos pin self-test (P2-48): the drift check's not-run line names the drift fields the red setup check hides (a kernel rounding lists 'Lowered: live=6143 recorded=6144'; P2-49: with nothing drifted it is the plain not-run notice, no hidden_drift suffix)",
            "rounded=" + roundedLine + " recorded=" + recordedLine);

        // P2-49: a failed lever's drift not-run line, pinned as written text: a lever that never ran leaves its record's -1
        // default and read-back values (and, for the lowered lever, its -1 requested value) in the gate's counts, so the
        // line lists LeversOk and those fields, numbers with InvariantCulture (built under the '~' culture, written with '-').
        var raisedOkLever = new LeverRecord { Calls = 1, Default = 8192, Requested = 16384, Set = 16384 };
        var loweredOkLever = new LeverRecord { Calls = 1, Default = 8192, Requested = 6144, Set = 6144 };
        var neverRanLever = new LeverRecord { Calls = 0 };
        var loweredNeverRan = WithLevers(MacRecordedCounts, raisedOkLever, neverRanLever);
        var raisedNeverRan = WithLevers(MacRecordedCounts, neverRanLever, loweredOkLever);
        var (loweredFailedLine, raisedFailedLine) = UnderCulture(exotic, () => (MacDriftNotRunNotice(loweredNeverRan, MacRecordedCounts), MacDriftNotRunNotice(raisedNeverRan, MacRecordedCounts)));
        var (loweredFailedNotRun, raisedFailedNotRun) = (Live(loweredNeverRan).NotRun, Live(raisedNeverRan).NotRun);
        check(loweredFailedLine == noticeWritten + " hidden_drift=[LeversOk: live=False recorded=True ; LoweredDefault: live=-1 recorded=8192 ; Lowered: live=-1 recorded=6144 ; RequestedLowered: live=-1 recorded=6144]"
            && raisedFailedLine == noticeWritten + " hidden_drift=[LeversOk: live=False recorded=True ; RaisedDefault: live=-1 recorded=8192 ; Raised: live=-1 recorded=16384]"
            && loweredFailedNotRun.LastOrDefault() == driftWritten && raisedFailedNotRun.LastOrDefault() == driftWritten,
            "macos pin self-test (P2-49): a failed lever's drift not-run line lists LeversOk and the -1 fields the lever that never ran leaves (lowered: default, read-back and requested; raised: default and read-back) with InvariantCulture numbers (built under a '~' negative-sign culture it equals the text written with '-')",
            "lowered_never_ran=" + loweredFailedLine + " | raised_never_ran=" + raisedFailedLine + " | lowered_not_run=[" + string.Join(" ; ", loweredFailedNotRun) + "] raised_not_run=[" + string.Join(" ; ", raisedFailedNotRun) + "]");

        // P2-49: UnderCulture builds under the culture it is given and restores the caller's culture after a return and
        // after a planted throw. The culture is set back here as well after the throw: a broken helper cannot restore it.
        var before = CultureInfo.CurrentCulture;
        var (threw, thrownSeen) = (false, "<none>");
        try { UnderCulture<int>(exotic, () => { thrownSeen = (-1).ToString(CultureInfo.CurrentCulture); throw new InvalidOperationException("planted UnderCulture throw"); }); }
        catch (InvalidOperationException) { threw = true; }
        var restoredOnThrow = ReferenceEquals(CultureInfo.CurrentCulture, before);
        var signAfterThrow = CultureInfo.CurrentCulture.NumberFormat.NegativeSign;
        CultureInfo.CurrentCulture = before;
        var built = UnderCulture(exotic, () => (-1).ToString(CultureInfo.CurrentCulture));
        var restoredOnReturn = ReferenceEquals(CultureInfo.CurrentCulture, before);
        check(threw && thrownSeen == "~1" && restoredOnThrow && built == "~1" && restoredOnReturn,
            "macos pin self-test (P2-49): UnderCulture builds under the given culture (-1 written '~1' under the '~' culture) and restores the caller's culture after a return and after a planted throw",
            "threw=" + MacBool(threw) + " thrown_seen=" + thrownSeen + " restored_on_throw=" + MacBool(restoredOnThrow) + " sign_after_throw=" + signAfterThrow
            + " built=" + built + " restored_on_return=" + MacBool(restoredOnReturn));

        // P2-50: the one '~' culture builder: each call gives a fresh writable invariant clone whose negative sign is '~'
        // (-1 written '~1', -1.5 written '~1.5'); a boolean's detail text (MacBool) is the same under it.
        var (tildeA, tildeB) = (MacTildeCulture(), MacTildeCulture());
        var tildeSeen = (-1).ToString(tildeA) + " " + (-1.5).ToString(tildeA) + " " + UnderCulture(tildeA, () => MacBool(true) + "/" + MacBool(false));
        check(tildeA.NumberFormat.NegativeSign == "~" && tildeA.Name == CultureInfo.InvariantCulture.Name && !tildeA.IsReadOnly && !ReferenceEquals(tildeA, tildeB)
            && !ReferenceEquals(tildeA.NumberFormat, tildeB.NumberFormat) && tildeSeen == "~1 ~1.5 True/False",
            "macos pin self-test (P2-50): MacTildeCulture builds a fresh writable invariant clone whose negative sign is '~' (-1 written '~1', -1.5 '~1.5'), and MacBool writes True/False under it",
            "seen=" + tildeSeen + " name=[" + tildeA.Name + "] read_only=" + MacBool(tildeA.IsReadOnly) + " same_instance=" + MacBool(ReferenceEquals(tildeA, tildeB)));

        // P2-50: a live lowered lever that never ran also changes the lowered seam run's fields: that run never reached its
        // lever (no result, no write-progress report, no extra broken-after line), so MacLoweredSeamFields (the live gate's
        // builder) gives LoweredRun False, LoweredQueued long.MinValue and LoweredHanded -1. Replayed through it, the
        // failed-lever drift not-run line lists those three fields after the lever fields (InvariantCulture numbers, built
        // under the '~' culture) and the drift check is still the last not-run line after one red, the lever setup check.
        // (A lowered lever that ran with an error, and a raised lever that never ran, change other seam fields: P2-51 below.)
        var neverReached = MacLoweredSeamFields(null, "cli line", Array.Empty<(int Written, int Total, long Ms)>(), Array.Empty<string>(), MacRecordedCounts.WireBytes, _ => 0);
        var seamNeverRan = WithLevers(MacRecordedCounts with { LoweredRun = neverReached.Run, LoweredQueued = neverReached.Queued, LoweredHanded = neverReached.Handed }, raisedOkLever, neverRanLever);
        var seamNeverRanLine = UnderCulture(MacTildeCulture(), () => MacDriftNotRunNotice(seamNeverRan, MacRecordedCounts));
        var seamNeverRanLive = Live(seamNeverRan);
        check(neverReached == (false, long.MinValue, -1L)
            && seamNeverRanLine == noticeWritten + " hidden_drift=[LeversOk: live=False recorded=True ; LoweredDefault: live=-1 recorded=8192 ; Lowered: live=-1 recorded=6144 ; RequestedLowered: live=-1 recorded=6144"
                + " ; LoweredRun: live=False recorded=True ; LoweredQueued: live=-9223372036854775808 recorded=6144 ; LoweredHanded: live=-1 recorded=10240]"
            && seamNeverRanLive.Red.SequenceEqual(new[] { leversWritten }, StringComparer.Ordinal) && seamNeverRanLive.NotRun.LastOrDefault() == driftWritten,
            "macos pin self-test (P2-50): a lowered lever that never ran, with its seam run replayed through MacLoweredSeamFields (no result, report or line), gives one red (the lever setup check) and a drift not-run line listing LoweredRun, LoweredQueued and LoweredHanded after the lever fields",
            "fields=(" + MacBool(neverReached.Run) + ", " + MacNumber(neverReached.Queued) + ", " + MacNumber(neverReached.Handed) + ") line=" + seamNeverRanLine
            + " red=[" + string.Join(" ; ", seamNeverRanLive.Red) + "] not_run=[" + string.Join(" ; ", seamNeverRanLive.NotRun) + "]");

        // P2-51: MacLoweredSeamFields on a forwarded green result: the CLI's line, reports from 0 to read + lowered (10240)
        // over the wire bytes and one extra broken-after line give LoweredRun True, the line's queued value and the last
        // report, so the gate is the recorded counts again (no red, not-run line or drift). Each run clause (an error
        // result, forwarded, the CLI's line, a first report of 0, every report over the wire bytes) planted off once turns
        // LoweredRun False alone.
        var wire = MacRecordedCounts.WireBytes;
        static (int Written, int Total, long Ms)[] SeamReports(long last, long total) =>
            Enumerable.Range(0, (int)(last / 1024) + 1).Select(k => (k * 1024, (int)total, (long)k)).ToArray();
        static long LineQueued(string line) => line == "lowered line" ? 6144 : long.MinValue;
        var greenReports = SeamReports(10240, wire);
        var forwarded = new RevitCommandResult("cli line", true, true);
        var extra = new[] { "lowered line" };
        var greenSeam = MacLoweredSeamFields(forwarded, "cli line", greenReports, extra, wire, LineQueued);
        var greenGate = WithLevers(MacRecordedCounts with { LoweredRun = greenSeam.Run, LoweredQueued = greenSeam.Queued, LoweredHanded = greenSeam.Handed }, raisedOkLever, loweredOkLever);
        var greenLive = Live(greenGate);
        var offRuns = new[]
        {
            MacLoweredSeamFields(new RevitCommandResult("cli line", false, true), "cli line", greenReports, extra, wire, LineQueued),
            MacLoweredSeamFields(new RevitCommandResult("cli line", true, false), "cli line", greenReports, extra, wire, LineQueued),
            MacLoweredSeamFields(forwarded, "other line", greenReports, extra, wire, LineQueued),
            MacLoweredSeamFields(forwarded, "cli line", greenReports.Skip(1).ToArray(), extra, wire, LineQueued),
            MacLoweredSeamFields(forwarded, "cli line", SeamReports(10240, wire - 1), extra, wire, LineQueued),
        };
        check(greenSeam == (true, 6144L, 10240L) && greenGate == MacRecordedCounts && MacCountsDrift(greenGate, MacRecordedCounts).Length == 0
            && greenLive.Red.Length == 0 && greenLive.NotRun.Length == 0 && offRuns.All(x => x == (false, 6144L, 10240L)),
            "macos pin self-test (P2-51): MacLoweredSeamFields on a forwarded green result (the CLI's line, reports from 0 to 10240 over the wire bytes, one extra line queued 6144) gives (True, 6144, 10240), the recorded counts with no red, not-run line or drift; a result that is not an error, not forwarded or another line, a first report above 0 or a report over other wire bytes each turns LoweredRun False alone",
            "fields=(" + MacBool(greenSeam.Run) + ", " + MacNumber(greenSeam.Queued) + ", " + MacNumber(greenSeam.Handed) + ") off=[" + string.Join(" ; ", offRuns.Select(x => MacBool(x.Run) + "/" + MacNumber(x.Queued) + "/" + MacNumber(x.Handed)))
            + "] drift=[" + string.Join(" ; ", MacCountsDrift(greenGate, MacRecordedCounts)) + "] red=[" + string.Join(" ; ", greenLive.Red) + "] not_run=[" + string.Join(" ; ", greenLive.NotRun) + "]");

        // P2-51: a lowered lever that ran with an error (here before it read the socket: no default, request or read-back)
        // leaves the second seam run at the default send buffer, and the run goes on: MacLoweredSeamFields gives LoweredRun
        // True, queued 8192 (the default) and handed 4096 + 8192 = 12288. Replayed, the drift not-run line lists the
        // lever's -1 fields, then LoweredQueued and LoweredHanded at the default (LoweredRun as recorded), after one red.
        // P2-52: the default the run stays at comes from the lever records through WithLevers (the erred lever read none,
        // so the raised lever's RaisedDefault), and handed from the gate's read plus it, not from constants of this pin;
        // the expected 8192 and 12288 below stay literals.
        var erredLever = new LeverRecord { Calls = 1, Error = "no SafePipeHandle.PipeSocket" };
        var erredLevers = WithLevers(MacRecordedCounts, raisedOkLever, erredLever);
        var erredDefault = erredLevers.RaisedDefault;
        var erredSeam = MacLoweredSeamFields(forwarded, "cli line", SeamReports(erredLevers.Read + erredDefault, wire), extra, wire, _ => erredDefault);
        var erred = erredLevers with { LoweredRun = erredSeam.Run, LoweredQueued = erredSeam.Queued, LoweredHanded = erredSeam.Handed };
        var erredLine = UnderCulture(MacTildeCulture(), () => MacDriftNotRunNotice(erred, MacRecordedCounts));
        var erredLive = Live(erred);
        var erredFailures = LeverFailures(raisedOkLever, erredLever);
        check(erredSeam == (true, 8192L, 12288L) && erredFailures.SequenceEqual(new[] { "lowered error" }, StringComparer.Ordinal)
            && erredLine == noticeWritten + " hidden_drift=[LeversOk: live=False recorded=True ; LoweredDefault: live=-1 recorded=8192 ; Lowered: live=-1 recorded=6144 ; RequestedLowered: live=-1 recorded=6144"
                + " ; LoweredQueued: live=8192 recorded=6144 ; LoweredHanded: live=12288 recorded=10240]"
            && erredLive.Red.SequenceEqual(new[] { leversWritten }, StringComparer.Ordinal) && erredLive.NotRun.LastOrDefault() == driftWritten,
            "macos pin self-test (P2-51): a lowered lever that ran with an error leaves its seam run at the default send buffer (MacLoweredSeamFields: True, 8192, 12288) and gives one red (the lever setup check) and a drift not-run line listing the lever's -1 fields, then LoweredQueued and LoweredHanded",
            "fields=(" + MacBool(erredSeam.Run) + ", " + MacNumber(erredSeam.Queued) + ", " + MacNumber(erredSeam.Handed) + ") failures=[" + string.Join(" ; ", erredFailures) + "] line=" + erredLine
            + " red=[" + string.Join(" ; ", erredLive.Red) + "] not_run=[" + string.Join(" ; ", erredLive.NotRun) + "]");

        // P2-51: a raised lever that never ran means the first seam run never reached it (no write-progress report) and
        // the fake logged no broken-after line for that run: RaisedSeamFields (the live gate's builder) gives SeamQueued
        // long.MinValue and Handed -1. P2-52: CliQueued is read from the CLI's own line, the fake's first, whenever it
        // logged one (long.MinValue only with no line at all), so here it is the recorded 8192.
        // Replayed with the lowered lever and its run as recorded, the drift not-run line lists the raised lever's -1
        // fields, then SeamQueued and Handed, after one red. On the recorded lines and reports it gives the recorded values.
        var raisedGreen = RaisedSeamFields(SeamReports(20480, wire), new[] { "cli line", "seam line" }, true, line => line == "seam line" ? 16384 : 8192);
        var raisedNeverReached = RaisedSeamFields(Array.Empty<(int Written, int Total, long Ms)>(), new[] { "cli line" }, true, _ => 8192);
        var noLine = RaisedSeamFields(Array.Empty<(int Written, int Total, long Ms)>(), Array.Empty<string>(), true, _ => 8192);
        var raisedSeamNeverRan = WithLevers(MacRecordedCounts with { SeamQueued = raisedNeverReached.SeamQueued, Handed = raisedNeverReached.Handed, CliQueued = raisedNeverReached.CliQueued },
            neverRanLever, loweredOkLever);
        var raisedSeamLine = UnderCulture(MacTildeCulture(), () => MacDriftNotRunNotice(raisedSeamNeverRan, MacRecordedCounts));
        var raisedSeamLive = Live(raisedSeamNeverRan);
        check(raisedGreen == (16384L, 20480L, 8192L) && raisedNeverReached == (long.MinValue, -1L, 8192L) && noLine == (long.MinValue, -1L, long.MinValue)
            && raisedSeamLine == noticeWritten + " hidden_drift=[LeversOk: live=False recorded=True ; RaisedDefault: live=-1 recorded=8192 ; Raised: live=-1 recorded=16384"
                + " ; SeamQueued: live=-9223372036854775808 recorded=16384 ; Handed: live=-1 recorded=20480]"
            && raisedSeamLive.Red.SequenceEqual(new[] { leversWritten }, StringComparer.Ordinal) && raisedSeamLive.NotRun.LastOrDefault() == driftWritten,
            "macos pin self-test (P2-51): a raised lever that never ran, with its seam run replayed through RaisedSeamFields (no report, only the CLI's broken-after line), gives SeamQueued long.MinValue and Handed -1 (P2-52: and CliQueued from the CLI's own line, 8192; long.MinValue only with no line), one red (the lever setup check) and a drift not-run line listing them after the lever fields; the recorded lines give the recorded values",
            "green=(" + MacNumber(raisedGreen.SeamQueued) + ", " + MacNumber(raisedGreen.Handed) + ", " + MacNumber(raisedGreen.CliQueued) + ") never_reached=(" + MacNumber(raisedNeverReached.SeamQueued) + ", "
            + MacNumber(raisedNeverReached.Handed) + ", " + MacNumber(raisedNeverReached.CliQueued) + ") no_line=(" + MacNumber(noLine.SeamQueued) + ", " + MacNumber(noLine.Handed) + ", " + MacNumber(noLine.CliQueued)
            + ") line=" + raisedSeamLine + " red=[" + string.Join(" ; ", raisedSeamLive.Red) + "] not_run=[" + string.Join(" ; ", raisedSeamLive.NotRun) + "]");

        // P2-52: a raised lever that never ran while the lowered seam run went on: the fake logs the CLI's line, then the
        // lowered run's. P2-53: lines are attributed by run: PerOsBrokenLines is told whether the first seam run reached the
        // pipe (the live gate: a write-progress report, which WriteRequest gives right after the lever ran), and one that
        // did not leaves no line, so only the CLI's line is broken-after and the lowered run's is the extra line; and
        // RaisedSeamFields reads a missing report as no seam line (SeamQueued long.MinValue even with two lines handed in).
        // Replayed, pure data: SeamQueued long.MinValue, Handed -1, CliQueued 8192 and the lowered run as recorded (6144,
        // 10240), so the drift not-run line lists the raised lever's -1 fields, then SeamQueued and Handed only, after one
        // red, the lever setup check. A run that reached the pipe keeps the first two lines (the green split).
        var replaced = PerOsBrokenLines(PerOsRequestsBefore.Concat(new[] { "cli line", "lowered line" }).ToArray(), true, false);
        var reachedSplit = PerOsBrokenLines(PerOsRequestsBefore.Concat(new[] { "cli line", "seam line", "lowered line" }).ToArray(), true, true);
        static long ReplacedQueued(string line) => line == "cli line" ? 8192 : line == "lowered line" ? 6144 : long.MinValue;
        var replacedRaised = RaisedSeamFields(Array.Empty<(int Written, int Total, long Ms)>(), replaced.Broken, true, ReplacedQueued);
        var unreported = RaisedSeamFields(Array.Empty<(int Written, int Total, long Ms)>(), new[] { "cli line", "lowered line" }, true, ReplacedQueued);
        var replacedLowered = MacLoweredSeamFields(forwarded, "cli line", greenReports, replaced.Extra, wire, ReplacedQueued);
        var replacedGate = WithLevers(MacRecordedCounts with { SeamQueued = replacedRaised.SeamQueued, Handed = replacedRaised.Handed, CliQueued = replacedRaised.CliQueued,
            LoweredRun = replacedLowered.Run, LoweredQueued = replacedLowered.Queued, LoweredHanded = replacedLowered.Handed }, neverRanLever, loweredOkLever);
        var replacedLine = UnderCulture(MacTildeCulture(), () => MacDriftNotRunNotice(replacedGate, MacRecordedCounts));
        var replacedLive = Live(replacedGate);
        check(replaced.Broken.SequenceEqual(new[] { "cli line" }, StringComparer.Ordinal) && replaced.Extra.SequenceEqual(new[] { "lowered line" }, StringComparer.Ordinal)
            && reachedSplit.Broken.SequenceEqual(new[] { "cli line", "seam line" }, StringComparer.Ordinal) && reachedSplit.Extra.SequenceEqual(new[] { "lowered line" }, StringComparer.Ordinal)
            && replacedRaised == (long.MinValue, -1L, 8192L) && unreported == (long.MinValue, -1L, 8192L) && replacedLowered == (true, 6144L, 10240L)
            && replacedLine == noticeWritten + " hidden_drift=[LeversOk: live=False recorded=True ; RaisedDefault: live=-1 recorded=8192 ; Raised: live=-1 recorded=16384"
                + " ; SeamQueued: live=-9223372036854775808 recorded=16384 ; Handed: live=-1 recorded=20480]"
            && replacedLive.Red.SequenceEqual(new[] { leversWritten }, StringComparer.Ordinal) && replacedLive.NotRun.LastOrDefault() == driftWritten,
            "macos pin self-test (P2-53): a raised lever that never ran while the lowered seam run went on, replayed through PerOsBrokenLines (lines attributed by run: no report, no seam line), RaisedSeamFields (a missing report reads no SeamQueued) and MacLoweredSeamFields, reads SeamQueued long.MinValue, Handed -1, CliQueued 8192 and the lowered run as recorded (6144, 10240), one red (the lever setup check) and a drift not-run line listing the lever fields, SeamQueued and Handed; a run that reached the pipe keeps the first two lines",
            "broken=[" + string.Join(",", replaced.Broken) + "] extra=[" + string.Join(",", replaced.Extra) + "] reached=[" + string.Join(",", reachedSplit.Broken) + "|" + string.Join(",", reachedSplit.Extra)
            + "] raised=(" + MacNumber(replacedRaised.SeamQueued) + ", " + MacNumber(replacedRaised.Handed) + ", " + MacNumber(replacedRaised.CliQueued) + ") unreported=(" + MacNumber(unreported.SeamQueued) + ", "
            + MacNumber(unreported.Handed) + ", " + MacNumber(unreported.CliQueued) + ") lowered=(" + MacBool(replacedLowered.Run) + ", " + MacNumber(replacedLowered.Queued) + ", " + MacNumber(replacedLowered.Handed) + ") line=" + replacedLine
            + " red=[" + string.Join(" ; ", replacedLive.Red) + "] not_run=[" + string.Join(" ; ", replacedLive.NotRun) + "]");

        // P2-54: the CLI process's line is attributed from the CLI's result (CliReached: it failed with pipe_io_error, the
        // break's code, P2-31), not by position. When only the seam run logged (the CLI never reached the fake: here a
        // pipe_connect_timeout result), the lone line is the seam run's: SeamQueued 16384, Handed 20480, CliQueued
        // long.MinValue. A CLI that reached the break keeps the first line (it runs, and ends, before the seam run).
        const string cliBroken = "{\"status\":\"failed\",\"code\":\"pipe_io_error\"}";
        const string cliNeverReached = "{\"status\":\"failed\",\"code\":\"pipe_connect_timeout\"}";
        static long LoneQueued(string line) => line == "seam line" ? 16384 : 8192;
        var loneSplit = PerOsBrokenLines(PerOsRequestsBefore.Concat(new[] { "seam line" }).ToArray(), CliReached(cliNeverReached), true);
        var loneFields = RaisedSeamFields(SeamReports(20480, wire), loneSplit.Broken, CliReached(cliNeverReached), LoneQueued);
        var bothSplit = PerOsBrokenLines(PerOsRequestsBefore.Concat(new[] { "cli line", "seam line" }).ToArray(), CliReached(cliBroken), true);
        var bothFields = RaisedSeamFields(SeamReports(20480, wire), bothSplit.Broken, CliReached(cliBroken), LoneQueued);
        var reachedReads = new[] { CliReached(cliBroken), CliReached(cliNeverReached), CliReached(""), CliReached("{\"status\":\"succeeded\"}") };
        check(reachedReads.SequenceEqual(new[] { true, false, false, false })
            && loneSplit.Broken.SequenceEqual(new[] { "seam line" }, StringComparer.Ordinal) && loneSplit.Extra.Length == 0 && loneFields == (16384L, 20480L, long.MinValue)
            && bothSplit.Broken.SequenceEqual(new[] { "cli line", "seam line" }, StringComparer.Ordinal) && bothSplit.Extra.Length == 0 && bothFields == (16384L, 20480L, 8192L),
            "macos pin self-test (P2-54): the CLI process's broken-after line is attributed from the CLI's result (CliReached: failed with pipe_io_error), not by position: when only the seam run logged (a pipe_connect_timeout CLI), its lone line is the seam run's (SeamQueued 16384, Handed 20480, CliQueued long.MinValue); a CLI that reached the break keeps the first line",
            "reached=[" + string.Join(",", reachedReads.Select(MacBool)) + "] lone=[" + string.Join(",", loneSplit.Broken) + "|" + string.Join(",", loneSplit.Extra) + "] lone_fields=(" + MacNumber(loneFields.SeamQueued) + ", "
            + MacNumber(loneFields.Handed) + ", " + MacNumber(loneFields.CliQueued) + ") both=[" + string.Join(",", bothSplit.Broken) + "|" + string.Join(",", bothSplit.Extra) + "] both_fields=("
            + MacNumber(bothFields.SeamQueued) + ", " + MacNumber(bothFields.Handed) + ", " + MacNumber(bothFields.CliQueued) + ")");

        // P2-54: a seam run that reported but handed fewer bytes than the fake reads before breaking (MidArgsBreakBytes)
        // cannot have reached the break: SeamReached reads its last report against MidArgsBreakBytes, so the fake's
        // second line is the later run's (the extra line) and SeamQueued long.MinValue; Handed is that last report. A
        // last report of exactly MidArgsBreakBytes (the Windows measurement) or more reaches it; no report does not.
        var shortReports = SeamReports(MidArgsBreakBytes - 1024, wire);
        var shortReached = SeamReached(shortReports);
        var shortSplit = PerOsBrokenLines(PerOsRequestsBefore.Concat(new[] { "cli line", "lowered line" }).ToArray(), true, shortReached);
        var shortFields = RaisedSeamFields(shortReports, new[] { "cli line", "lowered line" }, true, ReplacedQueued);
        var thresholdReads = new[] { shortReached, SeamReached(SeamReports(MidArgsBreakBytes, wire)), SeamReached(SeamReports(20480, wire)), SeamReached(Array.Empty<(int Written, int Total, long Ms)>()) };
        check(thresholdReads.SequenceEqual(new[] { false, true, true, false })
            && shortSplit.Broken.SequenceEqual(new[] { "cli line" }, StringComparer.Ordinal) && shortSplit.Extra.SequenceEqual(new[] { "lowered line" }, StringComparer.Ordinal)
            && shortFields == (long.MinValue, 3072L, 8192L),
            "macos pin self-test (P2-54): a seam run whose last report handed fewer bytes than the fake reads before breaking (3072 < " + MidArgsBreakBytes + ") is not counted as reached (SeamReached): the fake's second line is the extra line and SeamQueued long.MinValue (Handed 3072); a last report of " + MidArgsBreakBytes + " or more reaches it, no report does not",
            "reached=[" + string.Join(",", thresholdReads.Select(MacBool)) + "] split=[" + string.Join(",", shortSplit.Broken) + "|" + string.Join(",", shortSplit.Extra) + "] fields=(" + MacNumber(shortFields.SeamQueued) + ", "
            + MacNumber(shortFields.Handed) + ", " + MacNumber(shortFields.CliQueued) + ")");

        // P2-55: CliReached reads only the result's status and code, and a CLI whose pipe failed before the break gives
        // the very result of one broken at it (pipe_io_error, field pipe_name, the exception's type name as detail: Core
        // reports no byte count), so the result alone reads a planted early pipe_io_error as reached. P2-56: told apart on
        // the fake's side (CliReachedBreak, the live gate's read): the fake logged no line for that CLI, so its broken-after
        // lines equal the later runs that reached the break and the CLI is not reached; the lone seam line is the seam
        // run's (SeamQueued 16384, Handed 20480, CliQueued long.MinValue) and, on macOS, the lowered run's line stays the
        // extra line. Stated limit, pinned: a CLI that reached the break while a seam run that reported reaching it logged
        // no line is read as not reached too (the count names a missing line, not whose).
        const string cliEarly = "{\"status\":\"failed\",\"code\":\"pipe_io_error\",\"field\":\"pipe_name\",\"detail\":\"IOException\"}";
        var earlyResult = CliReached(cliEarly);
        var earlyReached = CliReachedBreak(cliEarly, 1, 1);
        var earlySplit = PerOsBrokenLines(PerOsRequestsBefore.Concat(new[] { "seam line" }).ToArray(), earlyReached, true);
        var earlyFields = RaisedSeamFields(SeamReports(20480, wire), earlySplit.Broken, earlyReached, LoneQueued);
        var macEarlyReached = CliReachedBreak(cliEarly, 2, 2);
        var macEarlySplit = PerOsBrokenLines(PerOsRequestsBefore.Concat(new[] { "seam line", "lowered line" }).ToArray(), macEarlyReached, true);
        var countReads = new[] { CliReachedBreak(cliBroken, 2, 1), CliReachedBreak(cliBroken, 3, 2), CliReachedBreak(cliBroken, 1, 0), CliReachedBreak(cliNeverReached, 2, 1),
            CliReachedBreak(cliEarly, 3, 1), CliReachedBreak(cliBroken, 1, 1) };
        check(earlyResult && !earlyReached && earlySplit.Broken.SequenceEqual(new[] { "seam line" }, StringComparer.Ordinal) && earlySplit.Extra.Length == 0 && earlyFields == (16384L, 20480L, long.MinValue)
            && !macEarlyReached && macEarlySplit.Broken.SequenceEqual(new[] { "seam line" }, StringComparer.Ordinal) && macEarlySplit.Extra.SequenceEqual(new[] { "lowered line" }, StringComparer.Ordinal)
            && countReads.SequenceEqual(new[] { true, true, true, false, false, false }),
            "macos pin self-test (P2-56): a CLI whose pipe failed with pipe_io_error before the break (read as reached by its result alone, CliReached) is told apart on the fake's side by CliReachedBreak (broken-after lines one more than the later runs that reached the break): with only the seam run's line logged that lone line is the seam run's (SeamQueued 16384, Handed 20480, CliQueued long.MinValue) and on macOS the lowered run's line stays extra; stated limit: a seam run that reported the break but logged no line makes a reached CLI read as not reached",
            "result=" + MacBool(earlyResult) + " reached=" + MacBool(earlyReached) + " split=[" + string.Join(",", earlySplit.Broken) + "|" + string.Join(",", earlySplit.Extra) + "] fields=(" + MacNumber(earlyFields.SeamQueued) + ", "
            + MacNumber(earlyFields.Handed) + ", " + MacNumber(earlyFields.CliQueued) + ") mac_reached=" + MacBool(macEarlyReached) + " mac_split=[" + string.Join(",", macEarlySplit.Broken) + "|"
            + string.Join(",", macEarlySplit.Extra) + "] counts=[" + string.Join(",", countReads.Select(MacBool)) + "]");

        // P2-57: an over-count of broken-after lines (Linux and Windows: the CLI's, the seam run's and a stray third line)
        // reads as not reached (CliReachedBreak), so PerOsBrokenLines hands the gate one broken-after line, not two: the
        // gate's two-lines check is red (fails closed), on every OS, and no line is read as the CLI's. P2-58: the line count
        // handed to CliReachedBreak is derived from the planted log as the live gate derives it (lines after the queries).
        var overReceived = PerOsRequestsBefore.Concat(new[] { "cli line", "seam line", "stray line" }).ToArray();
        var overReached = CliReachedBreak(cliBroken, overReceived.Length - PerOsRequestsBefore.Length, 1);
        var overSplit = PerOsBrokenLines(overReceived, overReached, true);
        var overFields = RaisedSeamFields(SeamReports(20480, wire), overSplit.Broken, overReached, LoneQueued);
        check(!overReached && overSplit.Broken.Length == 1 &&overSplit.Extra.SequenceEqual(new[] { "seam line", "stray line" }, StringComparer.Ordinal) && overFields.CliQueued == long.MinValue,
            "macos pin self-test (P2-57): on every OS an over-count of broken-after lines (three after the queries where one CLI and one seam run reached the break) reads the CLI as not reached (CliReachedBreak), so the gate gets one broken-after line instead of two (its two-lines check red: fails closed) and no CliQueued",
            "reached=" + MacBool(overReached) + " split=[" + string.Join(",", overSplit.Broken) + "|" + string.Join(",", overSplit.Extra) + "] fields=(" + MacNumber(overFields.SeamQueued) + ", "
            + MacNumber(overFields.Handed) + ", " + MacNumber(overFields.CliQueued) + ")");
    }

    // P2-44: the macOS gate's names against the recorded macOS numbers (MacRecordedCounts) written as literals: the
    // default send buffer 8192, the 4096 bytes the fake reads, the 1024-byte piece and the kept lowered value 6144. The
    // P2-43 pins rebuild their text from the counts they are handed, so a name that read a neighbouring field (the
    // raised value where the lowered belongs, the read size where the piece belongs) still matches them; these do not.
    // Pure data, so they run on every OS.
    static void MacRecordedNamePins(Action<bool, string, string> check)
    {
        var c = MacRecordedCounts;
        check(c.SendBuffer == 8192 && c.RaisedDefault == 8192 && c.LoweredDefault == 8192 && c.Raised == 16384 && c.Lowered == 6144
            && c.RequestedLowered == 6144 && c.InBuffer == 32768 && c.Read == 4096 && c.Chunk == 1024 && c.WireBytes == 39757,
            "macos pin (P2-44): the recorded macOS counts are the measured values (default send buffer 8192, raised 16384, lowered requested and kept 6144, receive buffer 32768, read 4096, piece 1024, wire 39757)",
            MacCountsDetail(c));
        var names = MacNames(c);
        const string kept = "macos setup (P2-39): the kernel kept the lowered send buffer the lever requested (measured lowered=6144, requested=6144 = 3/4 of default 8192)";
        const string precondition = "macos precondition (P2-42: the P2-41 lever setup check gates it, so no lever clause here): each lever's client default send buffer == the default unix send buffer; raised > default is a whole multiple of the 1024-byte piece, as are the 4096 bytes the fake reads; a kept lowered value (0 < lowered < default; rounding is the P2-39 setup check) differs from them (P2-38: handed == read + lowered is not 2 x read); and the fake's receive buffer (InBufferSize, all broken-after lines equal) is above the raised send buffer";
        const string selfTest = "macos self-test (P2-39): the lowered relation rejects a planted handed == 2 x read (8192) with queued == lowered (6144)";
        check(names.Kept == kept && names.Precondition == precondition && names.SelfTest == selfTest,
            "macos pin (P2-44): the kept, precondition and lowered self-test names carry the recorded macOS numbers as literals (6144, 8192, 1024, 4096 and 2 x read 8192)",
            "kept=" + names.Kept + " | precondition=" + names.Precondition + " | self_test=" + names.SelfTest);
        // P2-45: the drift list the live macOS gate's recorded-count check reports: none for the recorded counts
        // themselves, exactly the one planted field (name, live and recorded values) otherwise.
        var same = MacCountsDrift(c, c);
        var oneOff = MacCountsDrift(c with { Lowered = 6143 }, c);
        var twoOff = MacCountsDrift(c with { WireBytes = 39758, LoweredRun = false }, c);
        check(same.Length == 0 && oneOff.SequenceEqual(new[] { "Lowered: live=6143 recorded=6144" }, StringComparer.Ordinal)
            && twoOff.SequenceEqual(new[] { "WireBytes: live=39758 recorded=39757", "LoweredRun: live=False recorded=True" }, StringComparer.Ordinal),
            "macos pin self-test (P2-45): the recorded-count drift lists nothing for equal counts and exactly each planted field with its live and recorded values",
            "same=[" + string.Join(" ; ", same) + "] one=[" + string.Join(" ; ", oneOff) + "] two=[" + string.Join(" ; ", twoOff) + "]");
        // P2-45: LeverFailures is a named class-level helper, and it names each lever's failures as text: a lever that
        // never ran and one that ran twice with an error. P2-50: called directly, no reflection lookup: this method and
        // MacSendBufferSelfTests both call it (a local function is reachable from one method only), so it is class-level,
        // and a renamed helper fails to compile.
        var named = LeverFailures(new LeverRecord { Calls = 0 }, new LeverRecord { Calls = 2, Default = 8192, Requested = 6144, Set = 6144, Error = "planted" });
        check(named.SequenceEqual(new[] { "raised calls=0", "lowered calls=2", "lowered error" }, StringComparer.Ordinal),
            "macos pin (P2-45): LeverFailures is a named class-level helper (P2-50: called directly, no reflection lookup) and lists 'raised calls=0', 'lowered calls=2', 'lowered error' for a raised lever that never ran and a lowered one that ran twice with an error",
            "failures=[" + string.Join(" ; ", named) + "]");
    }

    // P2-45: the fields where the live macOS counts differ from the recorded ones, as 'Field: live=X recorded=Y' with
    // InvariantCulture numbers. P2-46: in the order of the record's positional constructor parameters (MacCountsFields).
    static string[] MacCountsDrift(MacSendBufferCounts live, MacSendBufferCounts recorded)
    {
        static string Text(object? value) => value switch
        {
            int i => MacNumber(i),
            long l => MacNumber(l),
            bool b => MacBool(b),
            _ => value?.ToString() ?? "<null>",
        };
        var drift = new List<string>();
        foreach (var property in MacCountsFields().Select(name => typeof(MacSendBufferCounts).GetProperty(name)!))
        {
            var (a, b) = (Text(property.GetValue(live)), Text(property.GetValue(recorded)));
            if (a != b) drift.Add(property.Name + ": live=" + a + " recorded=" + b);
        }
        return drift.ToArray();
    }

    // P2-44: MacRequestedText formats the numbers of both its branches with InvariantCulture. Under a culture whose
    // negative sign is not '-' a negative requested value shows it: the ratio branch (a negative default whose ratio is
    // the requested value) and the bare branch must print the same text as under the invariant culture. Planted values
    // only - the measured macOS counts are positive, where no culture changes an integer's text.
    static void MacRequestedTextCulture(Action<bool, string, string> check)
    {
        // P2-50: the '~' culture from its one builder.
        var exotic = MacTildeCulture();
        var ratio = MacRecordedCounts with { LoweredDefault = -8192, RequestedLowered = -6144, Lowered = -6144 };
        var bare = MacRecordedCounts with { LoweredDefault = -8192, RequestedLowered = -7168, Lowered = -7168 };
        // P2-49: the culture swaps through UnderCulture (restored also on a throw).
        var (ratioText, bareText, positiveText) = UnderCulture(exotic, () => (MacRequestedText(ratio), MacRequestedText(bare), MacRequestedText(MacRecordedCounts)));
        check(ratioText == "-6144 = 3/4 of default -8192" && bareText == "-7168" && positiveText == "6144 = 3/4 of default 8192",
            "macos pin (P2-44): MacRequestedText writes InvariantCulture numbers in both branches (a current culture whose negative sign is '~' does not reach the ratio branch or the bare one)",
            "ratio=" + ratioText + " bare=" + bareText + " positive=" + positiveText);

        // P2-45: the whole name record, not only MacRequestedText: every number MacNames writes (the measured lowered
        // value, the piece and read sizes, 2 x read and the queued == lowered value) is planted negative and the five
        // names built under the '~' culture must equal independently written text with '-' signs (and the names built
        // under the invariant culture).
        var planted = MacRecordedCounts with { LoweredDefault = -8192, RequestedLowered = -6144, Lowered = -6144, Read = -4096, Chunk = -1024 };
        var exoticNames = UnderCulture(exotic, () => MacNames(planted));
        var invariantNames = UnderCulture(CultureInfo.InvariantCulture, () => MacNames(planted));
        const string keptText = "macos setup (P2-39): the kernel kept the lowered send buffer the lever requested (measured lowered=-6144, requested=-6144 = 3/4 of default -8192)";
        const string preconditionText = "macos precondition (P2-42: the P2-41 lever setup check gates it, so no lever clause here): each lever's client default send buffer == the default unix send buffer; raised > default is a whole multiple of the -1024-byte piece, as are the -4096 bytes the fake reads; a kept lowered value (0 < lowered < default; rounding is the P2-39 setup check) differs from them (P2-38: handed == read + lowered is not 2 x read); and the fake's receive buffer (InBufferSize, all broken-after lines equal) is above the raised send buffer";
        const string selfTestText = "macos self-test (P2-39): the lowered relation rejects a planted handed == 2 x read (-8192) with queued == lowered (-6144)";
        const string raisedText = "macos: with the seam client's send buffer raised (and the fake's receive buffer above it), the seam run's queued (FIONREAD) == the raised send buffer and handed == the bytes the fake read plus it < wire bytes (still writing), while the CLI process (default send buffer) queues exactly the default unix send buffer: the writer's send buffer bounds the queue";
        const string loweredText = "macos (P2-37): with the seam client's send buffer lowered below its default, the second seam run prints the CLI's line, queues exactly the lowered send buffer and hands the bytes the fake read plus it, below the default and raised runs: queued and handed follow the send buffer both ways";
        check(exoticNames.All.SequenceEqual(new[] { keptText, preconditionText, selfTestText, raisedText, loweredText }, StringComparer.Ordinal)
            && exoticNames.All.SequenceEqual(invariantNames.All, StringComparer.Ordinal),
            "macos pin (P2-45): every number in the whole name record (measured lowered, piece and read sizes, 2 x read, queued == lowered) is written with InvariantCulture: planted negative, the names under a '~' negative-sign culture equal the written text and the invariant-culture names",
            "exotic=[" + string.Join(" ; ", exoticNames.All) + "] invariant=[" + string.Join(" ; ", invariantNames.All) + "]");
    }

    // P2-36/P2-37: the test-only lever (macOS): sets the connected client socket's SO_SNDBUF to numerator/denominator of
    // its own default, reading it back; errors are recorded, not thrown.
    static Action<System.IO.Pipes.PipeStream> SendBufferLever(int numerator, int denominator, LeverRecord record) => pipe =>
    {
        record.Calls++;
        try
        {
            var property = typeof(Microsoft.Win32.SafeHandles.SafePipeHandle).GetProperty("PipeSocket", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            if (property?.GetValue(pipe.SafePipeHandle) is not Socket socket) { record.Error = property is null ? "no SafePipeHandle.PipeSocket" : "PipeSocket is not a Socket"; return; }
            record.Default = socket.SendBufferSize;
            record.Requested = (int)((long)record.Default * numerator / denominator);
            socket.SendBufferSize = record.Requested;
            record.Set = socket.SendBufferSize;
        }
        catch (Exception failure) { record.Error = failure.GetType().Name + ": " + failure.Message; }
    };

    // P2-36: static pin of the connected-pipe seam RevitCommandService.PipeConnected ([ThreadStatic], null in production):
    // named only in RevitCommandsService.cs among the production sources and, comments stripped, exactly twice there (its
    // declaration without an initializer and the one read in WriteRequest); a planted =, +=, -= or ??= is caught.
    static void PipeConnectedPinned(string root, Action<bool, string, string> check)
    {
        var naming = new List<string>();
        foreach (var top in new[] { "core", "interfaces", "runtimes", "adapters", "evaluation" })
        {
            var directory = Path.Combine(root, top);
            if (!Directory.Exists(directory)) continue;
            foreach (var file in Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (relative.Contains("/bin/", StringComparison.Ordinal) || relative.Contains("/obj/", StringComparison.Ordinal)) continue;
                if (File.ReadAllText(file).Contains("PipeConnected", StringComparison.Ordinal)) naming.Add(relative);
            }
        }
        naming.Sort(StringComparer.Ordinal);
        check(naming.SequenceEqual(new[] { WriteProgressService }), "static pin (P2-36): among the production sources only " + WriteProgressService + " names the connected-pipe seam", string.Join(",", naming));
        var service = File.ReadAllText(Path.Combine(root, WriteProgressService));
        const string seamDeclaration = "[ThreadStatic] internal static Action<PipeStream>? PipeConnected;";
        const string seamRead = "PipeConnected?.Invoke(pipe);";
        static int Uses(string source) => System.Text.RegularExpressions.Regex.Matches(MacCode(source), @"\bPipeConnected\b").Count;
        static bool Pinned(string source) => Uses(source) == 2 && MacCode(source).Contains(seamDeclaration, StringComparison.Ordinal) && MacCode(source).Contains(seamRead, StringComparison.Ordinal);
        // P2-54: read through MacCodeChecked (a malformed raw string is one named red and these pins are skipped).
        if (MacCodeChecked(WriteProgressService, service, check) is null) return;
        check(Pinned(service),
            "static pin (P2-36): with comments stripped the connected-pipe seam occurs exactly twice in " + WriteProgressService + " (its [ThreadStatic] declaration without an initializer and the one read): never assigned in production source",
            "code occurrences " + Uses(service));
        var planted = new[] { "\nstatic void P() { PipeConnected += _ => { }; }\n", "\nstatic void P(Action<PipeStream> x) { PipeConnected ??= x; }\n", "\nstatic void P() { PipeConnected -= null; }\n", "\nstatic void P() { PipeConnected = null; }\n" };
        check(planted.All(plant => !Pinned(service + plant)) && Pinned(service + "\n// PipeConnected = x;\n/* PipeConnected += y; */\n"),
            "static pin self-test (P2-36): a planted PipeConnected +=, ??=, -= or = is caught, a mention in a comment is not", string.Join(",", planted.Select(plant => Uses(service + plant))));
    }

    static void RunWriteProgressPerOsLoop(string root, string dotnet, string pwsh, string cliDll, string runDirectory)
    {
        void Check(bool condition, string name, string detail = "") => MirrorDriftLoopChecks.Check(condition, "write progress per OS (P2-33): " + name, detail);
        var os = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macos" : "linux";
        Check(typeof(Harness).GetProperty("Pipe") is { CanRead: true, CanWrite: false, SetMethod: null }, "the harness's Pipe property is read-only (a getter, no setter or init accessor)");
        Check(RevitCommandService.WriteProgress is null, "the seam is null on the test thread before the run");
        PipeConnectedPinned(root, (condition, name, detail) => Check(condition, name, detail));
        Check(RevitCommandService.PipeConnected is null, "the connected-pipe seam (P2-36) is null on the test thread before the run");
        // P2-44: the name pins against the recorded macOS numbers as literals and MacRequestedText's culture-independence
        // read MacRecordedCounts, not this run, so they run on every OS (on macOS beside the live gate's own pins).
        MacRecordedNamePins((condition, name, detail) => Check(condition, name, detail));
        MacRequestedTextCulture((condition, name, detail) => Check(condition, name, detail));
        // P2-46: the self-tests' expected texts, the counts notice and the live drift check's gating, pure data too.
        MacSelfTestPins((condition, name, detail) => Check(condition, name, detail));
        // P2-50: the macOS culture helpers pinned in this file's code (one '~' builder, direct LeverFailures, MacBool,
        // MacLoweredSeamFields in the live gate) and the other files' de-DE swaps listed out of scope.
        MacCultureHelpersPinned(root, (condition, name, detail) => Check(condition, name, detail));
        // P2-42: the macOS gate's planted self-tests are pure data; off macOS they run on the recorded macOS values.
        if (!OperatingSystem.IsMacOS()) MacSendBufferSelfTests(MacRecordedCounts, (condition, name, detail) => Check(condition, name, detail));

        using var h = new Harness(root, dotnet, pwsh, cliDll, runDirectory, "Drift-Pipe-WriteProgress-PerOs.rvt", PerOsRequestsBefore.Length + (OperatingSystem.IsMacOS() ? 3 : 2), breakAfterBytes: MidArgsBreakBytes);
        Check(h.Pipe.StartsWith("bim-agentic-os-2025-", StringComparison.Ordinal) && h.Pipe.Length == "bim-agentic-os-2025-".Length + 6 && h.Pipe[^6..].All(char.IsAsciiDigit),
            "the harness exposes its pipe name: bim-agentic-os-2025- and six digits", h.Pipe);
        if (!h.WaitReady(out var notReady)) { Check(false, "fake add-in pipe ready with -BreakAfterBytes " + MidArgsBreakBytes + " on " + os, notReady); return; }
        var levels = h.Command("p2-33-levels", "query.levels", _ => { });
        var floorTypes = h.Command("p2-33-floor-types", "query.floor_types", _ => { });
        if (!Succeeded(levels) || !Succeeded(floorTypes)) { Check(false, "query.levels and query.floor_types succeed on " + os, R(levels) + " | " + R(floorTypes)); return; }
        var cli = h.Command(PerOsFloor, "floor.create", w => BigFloorArgs(w, Pick(levels.Out, "levels", "name", "Level 1"), Pick(floorTypes.Out, "floor_types", "name", "Generic 150mm")));
        var envelope = File.ReadAllText(Directory.GetFiles(h.Scratch, "*-envelope-floor.create.json").Single(), Utf8);
        var wire = RevitCommandProtocol.WireLine(RevitCommandProtocol.Parse(envelope));
        var wireBytes = Utf8.GetByteCount(wire + Environment.NewLine);

        // Off Windows the fake listens under UnixTemp; Core's client resolves the socket directory from TMPDIR when .NET
        // first caches its pipe prefix (in the full suite P2-32 already cached UnixTemp; in a --write-progress-only run
        // nothing opened a pipe client before this). TMPDIR is restored afterwards.
        var savedTemp = Environment.GetEnvironmentVariable("TMPDIR");
        var reports = new List<(int Written, int Total, long Ms)>();
        var clock = Stopwatch.StartNew();
        RevitCommandResult? seam = null;
        var thrown = "";
        string? wrongPrefix = null;
        // P2-36: on macOS only, the test-only lever RevitCommandService.PipeConnected (null in production; called once per
        // WriteRequest, at its top, before that request line's first byte) doubles the seam run's client socket send
        // buffer (SO_SNDBUF); the value read back after the set is what the pin expects queued. P2-37: a second macOS seam
        // run, after the first, lowers it instead (P2-38: to 3/4 of its default, so the lowered value differs from the
        // 4096 bytes the fake reads). The CLI process has no lever (default send buffer).
        var raisedLever = new LeverRecord();
        var loweredLever = new LeverRecord();
        var loweredReports = new List<(int Written, int Total, long Ms)>();
        RevitCommandResult? loweredSeam = null;
        try
        {
            if (OperatingSystem.IsMacOS()) RevitCommandService.PipeConnected = SendBufferLever(2, 1, raisedLever);
            if (!OperatingSystem.IsWindows())
            {
                Environment.SetEnvironmentVariable("TMPDIR", UnixTemp);
                var prefixField = typeof(System.IO.Pipes.PipeStream).GetField("s_pipePrefix", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
                var prefix = prefixField?.GetValue(null) as string;
                if (prefix is null)
                    Console.WriteLine("::warning::drift-loop: write progress per OS (P2-33): PipeStream.s_pipePrefix is not readable on this runtime ("
                        + (prefixField is null ? "no such field" : "not a string") + "); the socket directory Core's client resolves is not confirmed (a wrong one ends in pipe_connect_timeout below)");
                else if (prefix != UnixPipePrefix) wrongPrefix = prefix;
            }
            if (wrongPrefix is null)
            {
                RevitCommandService.WriteProgress = (written, total) => reports.Add((written, total, clock.ElapsedMilliseconds));
                seam = RevitCommandService.Run(h.Pipe, envelope, RevitCommandPolicy.ForRepository(root), RevitCommandService.PipeTransportWithReadTimeout(TimeSpan.FromMilliseconds(Math.Max(1, h.Budget()))));
                if (OperatingSystem.IsMacOS())
                {
                    RevitCommandService.WriteProgress = (written, total) => loweredReports.Add((written, total, clock.ElapsedMilliseconds));
                    RevitCommandService.PipeConnected = SendBufferLever(LoweredNumerator, LoweredDenominator, loweredLever);
                    loweredSeam = RevitCommandService.Run(h.Pipe, envelope, RevitCommandPolicy.ForRepository(root), RevitCommandService.PipeTransportWithReadTimeout(TimeSpan.FromMilliseconds(Math.Max(1, h.Budget()))));
                }
            }
        }
        catch (Exception failure) { thrown = failure.GetType().Name + ": " + failure.Message; }
        finally
        {
            RevitCommandService.WriteProgress = null;
            RevitCommandService.PipeConnected = null;
            if (!OperatingSystem.IsWindows()) Environment.SetEnvironmentVariable("TMPDIR", savedTemp);
        }
        if (wrongPrefix is not null) { Check(false, "Core's pipe client resolves sockets under " + UnixTemp + " on " + os, wrongPrefix); return; }
        var elapsed = clock.ElapsedMilliseconds;
        Check(RevitCommandService.WriteProgress is null, "the seam is null on the test thread after the run");
        Check(RevitCommandService.PipeConnected is null, "the connected-pipe seam (P2-36) is null on the test thread after the run");
        var (exited, exit, error) = h.End();
        var received = h.Received();

        // The CLI process's and the first seam run's broken-after lines; on macOS a third (the lowered seam run) follows.
        // P2-52: split through PerOsBrokenLines (replayed by the replaced-line pin).
        // P2-53: lines attributed by run: a first seam run with no write-progress report never reached the pipe.
        // P2-54: the CLI process's line attributed from its result, the seam run's from its last report (CliReached,
        // SeamReached). P2-56: told apart on the fake's side (CliReachedBreak): the lines after the queries must be one
        // more than the later runs that reached the break (the seam run, and on macOS the lowered seam run).
        var laterReached = (SeamReached(reports) ? 1 : 0) + (OperatingSystem.IsMacOS() && SeamReached(loweredReports) ? 1 : 0);
        var cliReached = CliReachedBreak(cli.Out, received.Length - PerOsRequestsBefore.Length, laterReached);
        var (brokenLines, extraLines) = PerOsBrokenLines(received, cliReached, SeamReached(reports));
        static string[] Fields(string line) { var p = line.Split(':'); return p.Length == 4 && p[0] + ":" == MidArgsLogPrefix ? p : Array.Empty<string>(); }
        static int Read(string line) => Fields(line) is { Length: 4 } p && int.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : -1;
        static long Queued(string line) => Fields(line) is { Length: 4 } p && long.TryParse(p[3], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var q) ? q : long.MinValue;
        // P2-51: SeamQueued, Handed and CliQueued through RaisedSeamFields (replayed by the raised-lever pin).
        var (seamQueued, handed, cliQueued) = RaisedSeamFields(reports, brokenLines, cliReached, Queued);
        string Seen((int Exit, string Out, string Err) x) => "exit=" + x.Exit + " status=" + (Status(x.Out) ?? "<null>") + " code=" + (Text(x.Out, "code") ?? "<null>") + " field=" + (Text(x.Out, "field") ?? "<null>") + " detail=" + (Text(x.Out, "detail") ?? "<null>");
        var measured = "os=" + os + " wire_bytes=" + wireBytes + " chunk=" + RevitCommandService.WriteProgressChunk + " reports=" + reports.Count + " handed=" + handed
            + " unhanded=" + (handed < 0 ? "<none>" : (wireBytes - handed).ToString(CultureInfo.InvariantCulture))
            + " last_report_ms=" + (reports.Count > 0 ? reports[^1].Ms.ToString(CultureInfo.InvariantCulture) : "<none>") + " elapsed_ms=" + elapsed
            + " unix_send_buffer=" + UnixSendBuffer() + " fake=" + string.Join(",", brokenLines) + " cli=" + Seen(cli)
            + " seam_line=" + (seam?.Line is { } seamLine ? (seamLine.Length > 300 ? seamLine[..300] + "..." : seamLine) : "<none> " + thrown);

        Check(reports.Count > 0 && reports[0].Written == 0 && reports.All(x => x.Total == wireBytes),
            "the seam reported 0 of the wire bytes before the first piece, and its wire bytes are WireLine of the CLI's envelope plus Environment.NewLine", measured);
        Check(reports.Zip(reports.Skip(1)).All(x => x.Second.Written > x.First.Written && x.Second.Written - x.First.Written <= RevitCommandService.WriteProgressChunk),
            "each report after a returned Write grows by one piece of at most " + RevitCommandService.WriteProgressChunk + " bytes", measured);
        Check(brokenLines.Length == 2 && brokenLines.All(x => Read(x) == MidArgsBreakBytes) && received.Take(PerOsRequestsBefore.Length).SequenceEqual(PerOsRequestsBefore),
            "the fake logged the two queries and two broken-after lines, each after reading exactly " + MidArgsBreakBytes + " bytes (CLI process, then the seam run)", string.Join(",", received) + " | " + measured);
        Check(exited && exit == 0 && error.Length == 0, "the fake add-in exits 0 with an empty stderr", "exited " + exited + " exit " + exit + " " + error);
        // CLI process bytes unchanged by the seam: the real CLI (no seam) and the seam run print the very same line.
        Check(seam is { IsError: true, Forwarded: true } && seam.Line == cli.Out, "the seam run's line equals the CLI process's stdout line byte for byte on " + os, measured);
        // P2-31/P2-32 facts, and on macOS the P2-33 probe red (run 44582611952): pipe_io_error, field pipe_name, detail
        // IOException, exit 1 for the CLI process on all three OSes.
        Check(cli.Exit == 1 && Status(cli.Out) == "failed" && Text(cli.Out, "code") == "pipe_io_error" && Text(cli.Out, "field") == "pipe_name" && Text(cli.Out, "detail") == "IOException",
            "the CLI process's floor.create broken after " + MidArgsBreakBytes + " bytes: exit 1, pipe_io_error, field pipe_name, detail IOException on " + os, measured);
        Check(extraLines.Length == (OperatingSystem.IsMacOS() ? 1 : 0) && extraLines.All(x => Read(x) == MidArgsBreakBytes), "the fake logged " + (OperatingSystem.IsMacOS() ? "one more broken-after line after reading exactly " + MidArgsBreakBytes + " bytes (the lowered seam run, P2-37)" : "nothing after the two broken-after lines") + " on " + os, string.Join(",", received));
        // The fake's InBufferSize field (on Unix the receive buffer of its socket end).
        var inBuffers = brokenLines.Concat(extraLines).Select(x => Fields(x) is { Length: 4 } p && int.TryParse(p[2], NumberStyles.None, CultureInfo.InvariantCulture, out var b) ? b : -1).Distinct().ToArray();
        var inBuffer = inBuffers.Length == 1 ? inBuffers[0] : -1;
        if (OperatingSystem.IsWindows())
            Check(handed == MidArgsBreakBytes && handed < wireBytes && seamQueued == RevitCommandService.WriteProgressChunk && cliQueued == wireBytes - MidArgsBreakBytes,
                "windows: handed == the bytes the fake read < wire bytes (still writing); queued: one piece with the seam, the whole unread remainder for the CLI", measured);
        else if (OperatingSystem.IsLinux())
            Check(handed == wireBytes && cliQueued == wireBytes - MidArgsBreakBytes && seamQueued == cliQueued,
                "linux: every wire byte handed (write completed); queued: the whole unread remainder in both runs", measured);
        else if (OperatingSystem.IsMacOS())
        {
            // P2-33 probe red (run 44582611952): wire 39757 bytes, 13 reports, handed 12288 = the 4096 bytes the fake read
            // plus 8192; the next piece's Write was pending when the fake closed (27469 bytes never handed).
            // P2-34 probe red (run 44671009756): FIONREAD (Socket.Available) found 8192 queued in both runs, equal to both
            // InBufferSize and the default unix send buffer (cause not isolated).
            // P2-35 probe red (run 44748588269): with the fake's receive buffer set to 32768 (InBufferSize 32768 in both
            // broken-after lines), queued stayed 8192 = the client's default unix send buffer and handed stayed 12288 = the
            // bytes read + that send buffer: on XNU AF_UNIX the writer is limited by its own send buffer, not the reader's
            // receive buffer.
            // P2-36: the cause is proven by moving it. The seam run's client send buffer is raised (lever above: 2x its
            // default, read back) while the CLI process keeps the default; the seam run's queued and handed follow the
            // raised value, the CLI's queued stays at the default. Pinned as relations to UnixSendBuffer(), the read-back
            // raised send buffer and InBufferSize (no literal byte counts). UnixSendBuffer() measures a fresh Unix socket's
            // default send buffer (as P2-33 does) and must equal the seam client's own default read before the raise;
            // handed % WriteProgressChunk == 0 assumes the raised send buffer is a multiple of the 1024-byte piece.
            // The fake raises its receive buffer relative to its own defaults (header), so the precondition is checked on
            // its own: a red there is a setup failure (a lever or SetReceiveBuffer sentinel), not a relation failure.
            // P2-37: the raised value must also be a whole number of 1024-byte pieces (an odd kernel rounding is a setup
            // red, not a relation red). A second seam run lowers the send buffer (P2-38: 3/4 of its default; also a multiple of the
            // piece); its queued and handed move down the same way. Every value is logged once in a ::notice:: line.
            // P2-37 probe red (run 44853016956): wire 39757, read 4096, InBufferSize 32768, default send buffer 8192;
            // raised 16384 -> queued 16384, handed 20480; lowered 4096 -> queued 4096, handed 8192; CLI queued 8192.
            // P2-38: lowered 4096 equals the bytes the fake read, so handed 8192 == read + lowered could not be told apart
            // from 2 x read (probe red 44882412787 with the precondition lowered != read). The lowered value is now 3/4 of
            // the default (a multiple of the piece) and the precondition requires it to differ from the read size.
            var sendBuffer = UnixSendBuffer();
            // P2-39: the value the lever asked for (LoweredNumerator/LoweredDenominator of the client's default, the pair
            // SendBufferLever was given; P2-40); measured green P2-38: default 8192 -> requested and kept 6144.
            // P2-42: read from the gate, which takes it from the lowered lever's record (WithLevers).
            // P2-50: LoweredRun, LoweredQueued and LoweredHanded through MacLoweredSeamFields (replayed by the failed-lever pin).
            var lowered = MacLoweredSeamFields(loweredSeam, cli.Out, loweredReports, extraLines, wireBytes, Queued);
            var chunk = RevitCommandService.WriteProgressChunk;
            var gate = WithLevers(new MacSendBufferCounts(false, sendBuffer, -1, -1, -1, -1, -1, inBuffer, MidArgsBreakBytes, chunk,
                wireBytes, seamQueued, handed, cliQueued, lowered.Run, lowered.Queued, lowered.Handed), raisedLever, loweredLever);
            // P2-46: the notice text is MacCountsText over the gate (raised and lowered are the levers' read-back values,
            // requested the lowered lever's request), pinned on every OS by MacSelfTestPins.
            var counts = MacCountsText(gate);
            Console.WriteLine("::notice::drift-loop: " + counts);
            var macDetail = measured + " | " + counts + " | raised_lever " + raisedLever + " | lowered_lever " + loweredLever + " lowered_reports=" + loweredReports.Count
                + " lowered_line=" + (extraLines.Length == 1 ? extraLines[0] : "<none>")
                + " lowered_seam_line=" + (loweredSeam?.Line is { } low ? (low.Length > 200 ? low[..200] + "..." : low) : "<none>");
            // P2-41: the gate (setup checks, precondition, self-test, relations) is MacSendBufferChecks; checks a red setup
            // check skips print a named 'not run (setup red)' notice; the gate's planted self-tests run on every macOS run
            // (P2-42: and on Linux and Windows against the recorded macOS values, MacRecordedCounts).
            // P2-45: the live counts are checked equal to the recorded macOS values (not only printed in the notice above):
            // a new runner value is a named red listing each differing field, and the row records the new value.
            // P2-46: the drift check is the last of MacLiveChecks (gated on the levers, pinned by MacSelfTestPins).
            // P2-47: and gated on the kept lowered value too, so a kernel rounding is one red (the kept setup check).
            var drift = MacCountsDrift(gate, MacRecordedCounts);
            var driftDetail = "drift=[" + string.Join(" ; ", drift) + "] live=" + MacCountsDetail(gate) + " recorded=" + MacCountsDetail(MacRecordedCounts);
            var notRun = new List<string>();
            foreach (var (ok, name) in MacLiveChecks(gate, MacRecordedCounts, notRun)) Check(ok, name, name == MacDriftName ? driftDetail : macDetail);
            // P2-48: the drift check's not-run line names the drift fields it hides (MacDriftNotRunNotice).
            foreach (var name in notRun) Console.WriteLine(name == MacDriftName ? MacDriftNotRunNotice(gate, MacRecordedCounts) : MacNotRunNotice(name));
            MacSendBufferSelfTests(gate, (condition, name, detail) => Check(condition, name, detail));
        }
        else Check(false, os + ": the bytes handed and queued at a mid-args break have not been observed by a probe on this OS", measured);
    }

    // P2-51: the one comment strip of this file's static pins (RunWriteProgressLoop, PipeConnectedPinned and
    // MacCultureHelpersPinned each kept a regex copy of it before, which cut a '//' or '/*' inside a string literal):
    // CRLF read as LF, a line comment removed up to its newline and a block comment removed but for its newlines, every
    // literal kept as written: regular, verbatim (@, $@, @$) and raw strings (any quote run) and char literals. An
    // interpolated string's hole is code, read the same way (a literal or comment inside it, a brace pair kept).
    // P2-52: a raw interpolated string's holes are code too (with N '$' a run of at least N '{' opens one after its
    // first run-N braces, and N '}' close it). Limit: a char literal runs to its closing quote or to the end of its line,
    // so a lone apostrophe (not valid C#) keeps the rest of its line.
    // P2-53: fail-closed on a malformed raw interpolated string (a hole never closed or closed by fewer '}' than its '$',
    // a brace run of twice its '$' or more, the string never closed): it throws a FormatException (MacMalformed).
    // P2-54: a scanned file is read through MacCodeChecked, so that throw is one named red, not the oracle's.
    static string MacCode(string source)
    {
        var s = source.Replace("\r\n", "\n");
        var code = new StringBuilder(s.Length);
        var i = 0;
        MacCodeInto(s, ref i, code, hole: false);
        return code.ToString();
    }

    // P2-51: copies s[i..] into code without its comments; in a hole, stops at the '}' that closes it (not copied).
    // P2-58: blank (MacBareReturns' read) writes every literal's and char literal's own text as spaces and keeps the
    // holes' code, so return text inside a hole is counted and none inside a literal is.
    static void MacCodeInto(string s, ref int i, StringBuilder code, bool hole, bool blank = false)
    {
        var depth = 0;
        while (i < s.Length)
        {
            var c = s[i];
            var next = i + 1 < s.Length ? s[i + 1] : '\0';
            if (c == '/' && next == '/') { while (i < s.Length && s[i] != '\n') i++; continue; }
            if (c == '/' && next == '*')
            {
                var end = s.IndexOf("*/", i + 2, StringComparison.Ordinal);
                var stop = end < 0 ? s.Length : end + 2;
                for (; i < stop; i++) if (s[i] == '\n') code.Append('\n');
                continue;
            }
            if (c == '\'')
            {
                var from = i;
                i = MacCharLiteralEnd(s, i);
                if (blank) code.Append(' ', i - from);
                else code.Append(s, from, i - from);
                continue;
            }
            var prefix = i;
            while (prefix < s.Length && (s[prefix] == '$' || s[prefix] == '@')) prefix++;
            if (prefix < s.Length && s[prefix] == '"') { MacLiteralInto(s, ref i, code, blank); continue; }
            if (hole && c == '{') depth++;
            if (hole && c == '}' && depth-- == 0) return;
            code.Append(c);
            i++;
        }
    }

    // P2-58: the one char-literal skip (MacCodeInto, MacBodyCalls; MacBareReturns through MacCodeInto): the index just
    // past the char literal opening at s[i], a '\' escaping the next character; it runs to its closing quote or to the
    // end of its line (that newline included), so a lone apostrophe (not valid C#) keeps the rest of its line.
    static int MacCharLiteralEnd(string s, int i)
    {
        for (i++; i < s.Length && s[i] != '\'' && s[i] != '\n'; i += s[i] == '\\' ? 2 : 1) { }
        return Math.Min(s.Length, i + 1);
    }

    // P2-53: MacCode fails closed on a malformed raw interpolated string (the static pins over its output go red).
    static FormatException MacMalformed(string what, int at) =>
        new("MacCode: a raw interpolated string with " + what + " (offset " + at.ToString(CultureInfo.InvariantCulture) + ")");

    // P2-54: MacCode over a scanned file's source, as one named check (MacScanName) per file read: green with the code,
    // or, on a malformed raw interpolated string (MacCode's FormatException), red with its message and null, so the
    // caller skips the pins over that file instead of the exception leaving the oracle.
    static string? MacCodeChecked(string file, string source, Action<bool, string, string> check)
    {
        try
        {
            var code = MacCode(source);
            check(true, MacScanName(file), "");
            return code;
        }
        catch (FormatException failure)
        {
            check(false, MacScanName(file), failure.Message);
            return null;
        }
    }

    // P2-54: the name of the check MacCodeChecked gives a scanned file. P2-72: wrapped at 125 columns, its width
    // read by MacWideHeldNames (pinned).
    static string MacScanName(string file) => "static pin (P2-54): MacCode reads " + file
        + " (no malformed raw interpolated string)";

    // P2-55: the other mirror-journal files' de-DE counts ("file=N"), each file read through MacCodeChecked (its own
    // named scan check, all of them read); null when any is malformed, so the caller skips only the de-DE pin over them.
    static string[]? MacOtherGermanCounts(IReadOnlyList<(string File, string Source)> files, Func<string, int> count, Action<bool, string, string> check)
    {
        var codes = files.Select(x => (x.File, Code: MacCodeChecked("tests/mirror-journal/" + x.File, x.Source, check))).ToArray();
        return codes.Any(x => x.Code is null) ? null : codes.Select(x => x.File + "=" + count(x.Code!)).ToArray();
    }

    // P2-56: the files MacOtherGermanCounts reads (each keeps one de-DE swap of its own) and the .cs files of
    // tests/mirror-journal it does not read: this file (pinned on its own) and Program.cs (the entry point, no culture
    // code; P2-57: its de-DE count pinned at zero by MacGermanChecks). Checked against the files present by MacOtherFilesDrift (top directory only: bin/obj hold build output).
    static readonly string[] MacOtherGermanFiles = { "MirrorDriftAdoptChecks.cs", "MirrorDriftChecks.cs", "MirrorDriftResolveChecks.cs", "MirrorDriftSelectChecks.cs" };
    static readonly string[] MacOtherGermanOut = { "MirrorDriftLoopChecks.cs", "Program.cs" };

    // P2-56: the present .cs file names against MacOtherGermanFiles and MacOtherGermanOut: 'unlisted=F' for a present
    // file in neither (sorted), then 'missing=F' for a listed file not present; empty when they match.
    static string[] MacOtherFilesDrift(IEnumerable<string> present)
    {
        var names = present.ToArray();
        var known = MacOtherGermanFiles.Concat(MacOtherGermanOut).ToArray();
        return names.Where(x => !known.Contains(x, StringComparer.Ordinal)).OrderBy(x => x, StringComparer.Ordinal).Select(x => "unlisted=" + x)
            .Concat(known.Where(x => !names.Contains(x, StringComparer.Ordinal)).Select(x => "missing=" + x)).ToArray();
    }

    // P2-56: the de-DE pin split in two: this file's own part (no de-DE culture built here, the current culture set only
    // in UnderCulture, twice, and the P2-49 self-test's reset) always runs; the other files' part only when every one was
    // read (others not null: a malformed one reds its own scan check and skips this part alone). P2-57: and Program.cs'
    // part (entryGerman, its de-DE count: pinned at zero) when Program.cs was read (null: missing, named by
    // MacOtherFilesDrift, or malformed, named by its own scan check). P2-58: entry is Program.cs' de-DE count and its
    // current-culture sets (CurrentCulture =, any receiver: CultureInfo or a thread), both pinned at zero. P2-59: those
    // sets read through MacEntryCultureSets (CurrentUICulture and the default-thread cultures too; -1 when its regex
    // misreads its plant), this file's own (sets) through the narrower MacOwnCultureSetPattern.
    static List<(bool Ok, string Name, string Detail)> MacGermanChecks(string[]? others, (int German, int Sets)? entry, int loopGerman, int sets, int inUnderCulture)
    {
        var checks = new List<(bool Ok, string Name, string Detail)>
        {
            (loopGerman == 0 && sets == 3 && inUnderCulture == 2, MacOwnGermanName,
                "loop_de_de=" + MacNumber(loopGerman) + " culture_sets=" + MacNumber(sets) + " in_under_culture=" + MacNumber(inUnderCulture)),
        };
        if (others is not null) checks.Add((others.All(x => x.EndsWith("=1", StringComparison.Ordinal)), MacOtherGermanName, string.Join(" ", others)));
        if (entry is { } program) checks.Add((program.German == 0 && program.Sets == 0, MacEntryGermanName, "program_de_de=" + MacNumber(program.German) + " program_culture_sets=" + MacNumber(program.Sets)));
        return checks;
    }

    // P2-59: the current-culture set regexes, one field each, each read by its live count and its self-tests (no inline
    // copy: MacCultureHelpersPinned pins their two declarations as the only culture-set regex text in this file's
    // code). MacOwnCultureSetPattern (this file's own part, pinned at three) is narrower: C# CultureInfo.CurrentCulture
    // sets only (UnderCulture's two and the P2-49 reset); it does not read the fake's PowerShell
    // [Globalization.CultureInfo]::CurrentCulture set (a raw string's text) or any UI, default-thread or thread
    // culture. MacEntryCultureSetPattern (Program.cs, pinned at zero) is wider: any receiver (CultureInfo, a thread
    // such as Thread.CurrentThread, an object initializer) and any of CurrentCulture, CurrentUICulture,
    // DefaultThreadCurrentCulture and DefaultThreadCurrentUICulture, then '=' that is not '==' or '=>'. Stated: a set
    // through a method (Thread.CurrentThread.SetCulture-like APIs, reflection) or an alias is not read.
    // P2-60: compound sets too: the entry pattern reads '??=' and every other compound assignment ('+=', '<<=' and the
    // rest, which no CultureInfo property compiles with); the own pattern reads one compound set only, a
    // CultureInfo.CurrentCulture '??='.
    // P2-61: stated: a deconstruction set ('(CultureInfo.CurrentCulture, x) = ...' or
    // '(x, Thread.CurrentThread.CurrentUICulture) = ...', any receiver, any slot) is read by neither pattern (no '='
    // right after the property); a self-test plants the two (MacEntryCultureDeconstructions, P2-62) and reads zero.
    // P2-65: warning: the own and wide counts (MacCultureHelpersPinned: three own sets, one more read by the wide
    // pattern) read this file's code with every string literal kept, so an unsplit culture-set literal in a check
    // name, a detail or a plant text is counted by both pins (P2-66: in relay353 the P2-64 kind lookup texts were
    // counted so and reddened core-windows on the first attempt; split, green in run 47309113459): split it before
    // 'Culture', as the plants are. Stated: comment text is stripped first (MacCode) and is not counted by them;
    // planted, a check name holding one reads one set for each pattern, a comment none.
    const string MacOwnCultureSetPattern = @"CultureInfo\.CurrentCulture\s*(?:\?\?)?=(?!=)";
    const string MacEntryCultureSetPattern = @"\b(?:DefaultThread)?Current(?:UI)?Culture\s*(?:\?\?|<<|>>>?|[-+*/%&|^])?=(?![=>])";

    // P2-59: the planted culture sets MacEntryCultureSetPattern must read (one each) and the texts it must not read.
    static readonly string[] MacEntryCultureSetKinds =
    {
        "CultureInfo.Current" + "Culture = c;", "CultureInfo.Current" + "UICulture = c;", "CultureInfo.DefaultThreadCurrent" + "Culture = c;",
        "CultureInfo.DefaultThreadCurrent" + "UICulture = c;", "Thread.CurrentThread.Current" + "Culture = c;", "Thread.CurrentThread.Current" + "UICulture= c;",
        "CultureInfo.Current" + "Culture ??= c;",
    };
    static readonly string[] MacEntryCultureNotSets =
    {
        "if (CultureInfo.Current" + "Culture == c) { }", "var f = CultureInfo.Current" + "UICulture;", "CultureInfo Current" + "Culture => c;", "var n = CultureInfo.Current" + "Culture ?? c;",
    };

    // P2-60: MacEntryCultureSets' own gate plants, independent of the self-test plants above (MacEntryCultureSetKinds
    // and MacEntryCultureNotSets): the same kinds written another way (another receiver or spacing), so an edit of the
    // self-test plants leaves the gate as it was. Pinned one per kind and disjoint from the self-test plants.
    // P2-61: one per kind read as receiver/property/operator (MacCultureSetKindsOf), the self-test plants' seven kinds.
    static readonly string[] MacEntryCultureGateSets =
    {
        "System.Globalization.CultureInfo.Current" + "Culture=x;", "System.Globalization.CultureInfo.Current" + "UICulture =x;",
        "System.Globalization.CultureInfo.DefaultThreadCurrent" + "Culture = x;", "CultureInfo.DefaultThreadCurrent" + "UICulture=x;", "worker.Current" + "Culture = x;",
        "Thread.CurrentThread.Current" + "UICulture =\tx;", "CultureInfo.Current" + "Culture??=x;",
    };
    static readonly string[] MacEntryCultureGateNotSets =
    {
        "while (CultureInfo.Current" + "UICulture==x) { }", "var g = info.Current" + "Culture;", "public CultureInfo Current" + "UICulture => x;", "x = info.Current" + "UICulture??y;",
    };

    // P2-62: the planted deconstruction culture sets (a CultureInfo receiver first, a thread receiver second) that
    // neither culture-set pattern reads; the pattern header quotes each one's form ('(...) = ...').
    static readonly string[] MacEntryCultureDeconstructions =
    {
        "(CultureInfo.Current" + "Culture, x) = (c, y);", "(x, Thread.CurrentThread.Current" + "UICulture) = (y, c);",
    };

    // P2-60: inline copies of a culture-set regex in code, found by the text every such regex has after its property
    // name ('Culture' then the white-space class): Verbatim as a verbatim or raw string spells it, Regular as a regular
    // (non-verbatim) string does, its backslash doubled. Stated limit: a copy split by concatenation at that point, or
    // built some other way, is not found.
    static (int Verbatim, int Regular) MacSetPatternCopies(string code)
    {
        int Copies(string text) => System.Text.RegularExpressions.Regex.Matches(code, System.Text.RegularExpressions.Regex.Escape(text)).Count;
        return (Copies("Culture" + @"\s*"), Copies("Culture" + @"\\s*"));
    }

    // P2-59: Program.cs' current-culture sets through MacEntryCultureSetPattern (the live count and its self-tests call
    // this, pattern left at the field; a self-test hands it an edited copy). Fails closed: when the pattern does not
    // read the planted kinds once each and the planted non-sets not at all, it reads -1, which the zero
    // pin never equals.
    // P2-60: the gate reads its own plants (MacEntryCultureGateSets, MacEntryCultureGateNotSets), not the self-tests'.
    static int MacEntryCultureSets(string code, string pattern = MacEntryCultureSetPattern)
    {
        int Sets(string text) => System.Text.RegularExpressions.Regex.Matches(text, pattern).Count;
        var readsPlant = MacEntryCultureGateSets.All(x => Sets(x) == 1) && MacEntryCultureGateNotSets.All(x => Sets(x) == 0);
        return readsPlant ? Sets(code) : -1;
    }

    // P2-61: the kind of each planted culture set, receiver/property/operator: the receiver 'CultureInfo' (the class,
    // any namespace before it), 'instance' (a thread, a variable) or 'none' (no receiver written), the property, and
    // '=' or its compound operator ('??=', '+=', ...); 'unread' when the text holds no culture set.
    static string[] MacCultureSetKindsOf(IEnumerable<string> sets)
    {
        return sets.Select(x =>
        {
            var set = System.Text.RegularExpressions.Regex.Match(x, @"(?:(\w+)\s*\.\s*)?\b((?:DefaultThread)?Current(?:UI)?Culture)\s*(\?\?|<<|>>>?|[-+*/%&|^])?=(?![=>])");
            var receiver = !set.Groups[1].Success ? "none" : set.Groups[1].Value == "CultureInfo" ? "CultureInfo" : "instance";
            return set.Success ? receiver + "/" + set.Groups[2].Value + "/" + set.Groups[3].Value + "=" : "unread";
        }).ToArray();
    }

    // P2-61: the kind of each planted culture non-set: the token after the property ('==', '=>', '??' or ';', a read).
    static string[] MacCultureNotSetKindsOf(IEnumerable<string> notSets)
    {
        return notSets.Select(x =>
        {
            var read = System.Text.RegularExpressions.Regex.Match(x, @"(?:Current(?:UI)?Culture)\s*(==|=>|\?\?(?!=)|;)");
            return read.Success ? read.Groups[1].Value : "unread";
        }).ToArray();
    }

    // P2-61: one plant per kind: the gate's kinds are distinct, all read, and are exactly the self-test plants' kinds,
    // so a dropped kind whose slot holds a repeat of another is red although the two lists have the same length.
    static bool MacOnePerKind(string[] gate, string[] tests)
    {
        return gate.Distinct(StringComparer.Ordinal).Count() == gate.Length && !gate.Contains("unread", StringComparer.Ordinal)
            && gate.Order(StringComparer.Ordinal).SequenceEqual(tests.Order(StringComparer.Ordinal), StringComparer.Ordinal);
    }

    // P2-61: the 1-based numbers of the comment lines past 120 characters in every comment block (consecutive lines
    // whose text starts with '//') that names P2-60 and later (MacCommentTags) anywhere in it. P2-62: read through
    // MacTaggedCommentLines; tagged blocks only, an untagged block is not read. P2-68: wrapped at 125 columns (pinned).
    static int[] MacWideTaggedComments(string raw) =>
        MacTaggedCommentLines(raw).Where(x => x.Line.Length > 120).Select(x => x.Number).ToArray();

    // P2-62: the tags that put a comment block under the width and one-word-line pins. P2-63: every tag from P2-60 on
    // that opens a comment line in the macOS helpers region is listed (MacUnlistedTags reads none missing).
    // P2-69: wrapped at 125 columns (pinned).
    static readonly string[] MacCommentTags = { "P2-60", "P2-61", "P2-62", "P2-63", "P2-64", "P2-65", "P2-66", "P2-67",
        "P2-68", "P2-69", "P2-70", "P2-71", "P2-72", "P2-73", "P2-74", "P2-75",
        "P2-76", "P2-77", "P2-78", "P2-79", "P2-80", "P2-81", "P2-82", "P2-83", "P2-84" };

    // P2-62: every line (1-based number, text) of each comment block (consecutive lines whose text starts with '//')
    // that names one of MacCommentTags anywhere in it. P2-67: the lines of a multi-line raw string (MacStringLines)
    // are skipped, so a script line that looks like a comment opens no block (MacOneWordTails reads through here).
    // P2-68: and the lines of a multi-line verbatim string, as in every comment reader and MacUnlistedTags; wrapped at
    // 125 columns (pinned). P2-69: both read through MacStringLines.
    static (int Number, string Line)[] MacTaggedCommentLines(string raw)
    {
        var lines = raw.Replace("\r\n", "\n").Split('\n');
        var inRaw = MacStringLines(raw);
        var tagged = new List<(int Number, string Line)>();
        var i = 0;
        while (i < lines.Length)
        {
            var end = i;
            while (end < lines.Length && !inRaw[end] && lines[end].TrimStart().StartsWith("//", StringComparison.Ordinal))
                end++;
            var named = lines[i..end].Any(x => MacCommentTags.Any(tag => x.Contains(tag, StringComparison.Ordinal)));
            if (named) tagged.AddRange(Enumerable.Range(i, end - i).Select(x => (x + 1, lines[x])));
            i = Math.Max(end, i + 1);
        }
        return tagged.ToArray();
    }

    // P2-62: the 1-based numbers of the one-word comment lines (a wrap tail such as 'only.': the text after '//' is a
    // single word, no white space in it) in the tagged comment blocks (MacTaggedCommentLines). P2-63: exempt by
    // exclusion only: a token with no letter or digit in it ('}', '---'), a label (ending in ':') or a URL (holding
    // '://'); every other token is a tail, whatever it opens or closes with: 'columns).', 'x].', '120.' and a word
    // in backticks are all tails. P2-64: stated: a lone identifier line ('MacBody.', 'MacCommentTags') stays a tail
    // too: a wrapped name is rewrapped with the words before it, never exempted (self-tested). P2-68: wrapped at 125
    // columns (pinned).
    static int[] MacOneWordTails(string raw)
    {
        static bool OneWord(string text) => text.Length > 0 && !text.Any(char.IsWhiteSpace) && text.Any(char.IsLetterOrDigit)
            && !text.EndsWith(':') && !text.Contains("://", StringComparison.Ordinal);
        return MacTaggedCommentLines(raw).Where(x => OneWord(x.Line.TrimStart()[2..].Trim()))
            .Select(x => x.Number).ToArray();
    }

    // P2-62: a comment block (as MacCommentAbove returns it) as one line of text: each line's leading '//' dropped and
    // the lines joined by one space, so a quoted form wrapped across two lines is still found.
    static string MacCommentText(string block) => string.Join(" ", block.Split('\n').Select(x => x.TrimStart('/').Trim()));

    // P2-62: the planted culture-set kinds (MacEntryCultureSetKinds' form) a check name does not mention: a set on
    // CultureInfo or with no receiver is named by its bare property (no '.' or letter right before it), a set on an
    // instance by receiver and property (Thread.CurrentThread.CurrentCulture), a compound set by receiver, property and
    // quoted operator (CultureInfo.CurrentCulture '??='); a plant read as no set is returned too. P2-63: stated: exact
    // wording, so a name meaning the kind in other words (an unquoted '??=', the thread's culture in prose) is unnamed.
    static string[] MacKindsUnnamed(string name, IEnumerable<string> plants)
    {
        return plants.Where(plant =>
        {
            var set = System.Text.RegularExpressions.Regex.Match(plant, @"^\s*((?:\w+\.)*)((?:DefaultThread)?Current(?:UI)?Culture)\s*(\?\?|<<|>>>?|[-+*/%&|^])?=(?![=>])");
            var receiver = set.Groups[1].Value.TrimEnd('.');
            var property = set.Groups[2].Value;
            var mention = set.Groups[3].Success ? receiver + (receiver.Length > 0 ? "." : "") + property + " '" + set.Groups[3].Value + "='"
                : receiver.Length == 0 || receiver == "CultureInfo" ? property : receiver + "." + property;
            var named = System.Text.RegularExpressions.Regex.IsMatch(name, @"(?<![\w.])" + System.Text.RegularExpressions.Regex.Escape(mention) + @"(?!\w)");
            return !set.Success || !named;
        }).ToArray();
    }

    // P2-63: the comment lines past 120 characters outside the tagged blocks (every wide '//' line of raw less the
    // tagged ones, MacWideTaggedComments); the width pin's scope statement stands while this count is above zero.
    // P2-67: a line of a multi-line raw string (MacStringLines) is no comment line and is not counted. P2-68: nor
    // is a line of a multi-line verbatim string; wrapped at 125 columns (pinned). P2-69: read through MacStringLines.
    static int MacUntaggedWide(string raw)
    {
        var inRaw = MacStringLines(raw);
        return raw.Replace("\r\n", "\n").Split('\n')
            .Where((x, i) => !inRaw[i] && x.TrimStart().StartsWith("//", StringComparison.Ordinal) && x.Length > 120).Count()
            - MacWideTaggedComments(raw).Length;
    }

    // P2-63: the macOS helpers region of this file's raw text: from the LeverRecord class (its P2-36 comment is the
    // first macOS helper) up to the RetentionScript field (the P2-25 part after the helpers); "" when one is missing.
    static string MacHelpersRegion(string raw)
    {
        var lf = raw.Replace("\r\n", "\n");
        var start = lf.IndexOf("\n    sealed class " + "LeverRecord", StringComparison.Ordinal);
        var end = start < 0 ? -1 : lf.IndexOf("\n    const string Retention" + "Script = ", start, StringComparison.Ordinal);
        return end < 0 ? "" : lf[start..end];
    }

    // P2-63: the tags numbered P2-60 or above (the tags since the width pin) that open a comment line ('// P2-NN', or a
    // run such as '// P2-NN/P2-MM:') in text and are not in tags; a block's heading and a paragraph inside it are both
    // read. Stated: older tags (P2-59 and below) predate the width and one-word pins and are not read, and only a tag
    // that opens a comment line is read (one later in a line, after other words, is not). P2-64: self-tested beside
    // this reason: a planted P2-59 block is not read, a P2-60 block after it is. P2-68: the lines of a multi-line raw
    // or verbatim string (MacStringLines, P2-69) are skipped (planted); wrapped at 125 columns (pinned).
    static string[] MacUnlistedTags(string text, IEnumerable<string> tags)
    {
        var listed = tags.ToArray();
        var inString = MacStringLines(text);
        return text.Replace("\r\n", "\n").Split('\n').Where((x, i) => !inString[i])
            .Select(x => System.Text.RegularExpressions.Regex.Match(x, @"^\s*//\s*(P2-\d+(?:\s*[/,]\s*P2-\d+)*)"))
            .Where(x => x.Success)
            .SelectMany(x => System.Text.RegularExpressions.Regex.Matches(x.Groups[1].Value, @"P2-\d+")
                .Select(tag => tag.Value))
            .Where(tag => int.Parse(tag[3..], CultureInfo.InvariantCulture) >= 60
                && !listed.Contains(tag, StringComparer.Ordinal))
            .Distinct(StringComparer.Ordinal).ToArray();
    }

    // P2-64: the stale tag lists of the check names ('"static pin' opening its line) are their MacStaleTagRun lists
    // (tags joined after a naming verb, opening at P2-60 or any later tag, as P2-65 and P2-66 widened the run) that
    // are not MacCommentTags in order, since a list written before a later tag is stale once that tag is listed. A
    // name reading 'P2-60 and later' holds no list and is never stale. P2-67: the lines of a multi-line raw string
    // (MacStringLines) are skipped, so a script line that looks like a check name is not read. P2-68: verbatim
    // string lines are skipped too; wrapped at 125 columns (pinned). P2-69: both read through MacStringLines. A
    // check-name line lies in a verbatim string's span only inside an interpolation hole (a lone quote opening a line
    // closes the string, a doubled one opens the line with two quotes). P2-70: such a hole line is read as code
    // (MacStringLines), so a check name there is read (planted). P2-71: a check name is read
    // joined across its '+ "' continuation lines (the lines right after its opener whose text opens with '+ "'),
    // each line's string literals read as written, the code between them dropped (P2-72, planted), concatenated as
    // C# joins the parts, so a stale list wrapped onto a continuation line is found (planted); a detail argument
    // after the name is not read. P2-73: a '"' char literal and a verbatim '""' escape on a name line were read by
    // quote pairs, not as C# reads them (P2-75 reads them apart, below).
    // P2-74: a continuation line may open with '+ @"', '+ $"' or '+ """' too (MacContinues, planted). Stated limit,
    // planted: a hole of an interpolated literal is read as its source text ('{x}'), so a list split by a hole is not
    // found. join, when given, reads each line in place of the literal read (MacNameLiterals), so a self-test runs a
    // mutant join through this reader.
    // P2-75: each line is read by MacNameLiterals: a char literal is skipped (MacCharLiteralEnd), so two quote chars
    // no longer pair across the code between them (planted, the P2-74 limit flipped), and a verbatim literal is read
    // by verbatim rules ('""' a quote, '\' plain text; planted). An opener's first literal may be '$"' or '@"' too
    // (planted). Two limits were stated then, both flipped by P2-76: a '"' char breaking a list in C# was dropped as
    // code, and a multi-line raw continuation's text lines (in a raw string, MacStringLines) were not read.
    // P2-76: a char literal next to a '+' is read as its text (MacNameLiterals), so a list a '"' char breaks in C# is
    // no longer read (planted, the P2-75 limit flipped). And a multi-line raw or verbatim continuation's text lines are
    // read into the name (MacOpenLiteralText, planted, the P2-75 limit flipped), read as C# reads them; an
    // interpolated one and one a later literal opened were left unread then (both read since P2-77).
    // P2-77: an interpolated multi-line continuation ('+ $"""' or '+ $@"') is read too, its holes read as code, their
    // source text kept as on one line (planted), and one opened after other literals on its continuation line is read
    // too (planted): MacOpenLiteral finds the literal left open on the line and its end by MacLiteralInto, so the
    // lines up to its closer's line are read, a raw interpolated hole line (code to MacStringLines) no longer cutting
    // that run short (planted). A char literal is read only beside a string literal (MacNameLiterals).
    // P2-78: a multi-line literal opened on the opener line itself is read too (after the name's first literal;
    // planted), the opener line read as a continuation line is; a regular literal left open on its line ends there
    // (MacOpenLiteral), so it no longer swallows the lines after it (planted).
    // P2-79: a line holding an open literal is read by the line read only up to that literal (MacOpenLiteral's From),
    // so the text MacOpenLiteralText reads is not read twice: a quote in a hole of that literal closed it early in the
    // line read, which read its text up to the quote again (planted).
    static string[] MacStaleTagNames(string text, IEnumerable<string> tags, Func<string, string>? join = null)
    {
        var read = join ?? new Func<string, string>(MacNameLiterals);
        var listed = tags.ToArray();
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var inRaw = MacStringLines(text);
        var names = new List<string>();
        for (var i = 0; i < lines.Length; i++)
        {
            if (inRaw[i] || !System.Text.RegularExpressions.Regex.IsMatch(lines[i], @"^\s*[@$]*""static pin")) continue;
            var name = "";
            for (var end = i; end < lines.Length && (end == i || !inRaw[end] && MacContinues(lines[end])); end++)
            {
                var open = MacOpenLiteral(lines[end] + "\n").From;
                name += read(open < 0 ? lines[end] : lines[end][..open]);
                if (open < 0) continue;
                var rest = string.Join("\n", lines[end..]);
                var close = end + rest[..MacOpenLiteral(rest).To].Count(x => x == '\n');
                name += MacOpenLiteralText(lines[end..(close + 1)]);
                end = close;
            }
            names.Add(name);
        }
        return names
            .SelectMany(x => System.Text.RegularExpressions.Regex.Matches(x, MacStaleTagRun).Select(run => run.Value))
            .Where(run => !System.Text.RegularExpressions.Regex.Matches(run, @"P2-\d+").Select(tag => tag.Value)
                .SequenceEqual(listed, StringComparer.Ordinal))
            .ToArray();
    }

    // P2-65: the stale tag list run MacStaleTagNames and MacStaleTagComments read: tags joined by ', ', ' or ' or
    // ' and ' after a naming verb ('naming', 'names', 'named', 'tagged' or 'tags'). Stated: a list after another
    // verb, or after none, is not read (a tag run heading a block is MacUnlistedTags' to read).
    // P2-66: a list opening at any tag from P2-60 on is read, so one opening at P2-61 is stale too; an older list
    // (P2-59 and below) is not. Stated limit, pinned: a verb-free list or one after another verb ('reads') is not
    // read, since this file's prose names tag pairs that are no tag list (the P2-61 and P2-62 blocks, the P2-62 and
    // P2-63 self-tests); reading them would flag that prose. P2-67: wrapped at 125 columns (pinned).
    const string MacStaleTagRun = @"\b(?:naming|names|named|tagged|tags) "
        + @"P2-(?:[6-9]\d|[1-9]\d{2,})(?:(?:, | or | and )P2-\d+)+";

    // P2-65: the stale tag lists (MacStaleTagRun runs that are not MacCommentTags in order) in the comment blocks of
    // text: consecutive lines whose trimmed text opens with '//', joined by MacCommentText, so a list wrapped across
    // two comment lines is read whole, as MacStaleTagNames reads check names. P2-66: the lines of a multi-line raw
    // string (MacStringLines) are skipped, so a script line that looks like a comment opens no block. P2-68: and
    // the lines of a multi-line verbatim string; wrapped at 125 columns (pinned). P2-69: read through MacStringLines.
    static string[] MacStaleTagComments(string text, IEnumerable<string> tags)
    {
        var listed = tags.ToArray();
        var lines = text.Replace("\r\n", "\n").Split('\n').Select(x => x.Trim()).ToArray();
        var raw = MacStringLines(text);
        var blocks = new List<string>();
        var i = 0;
        while (i < lines.Length)
        {
            var end = i;
            while (end < lines.Length && !raw[end] && lines[end].StartsWith("//", StringComparison.Ordinal)) end++;
            if (end > i) blocks.Add(MacCommentText(string.Join("\n", lines[i..end])));
            i = Math.Max(end, i + 1);
        }
        return blocks.SelectMany(x => System.Text.RegularExpressions.Regex.Matches(x, MacStaleTagRun)
                .Select(run => run.Value))
            .Where(run => !System.Text.RegularExpressions.Regex.Matches(run, @"P2-\d+").Select(tag => tag.Value)
                .SequenceEqual(listed, StringComparer.Ordinal))
            .ToArray();
    }

    // P2-69: the span of lines of each of signatures (null when not found): from the first line holding it to its
    // closing brace at class indentation (when the next line is a lone '{') or to its first line ending in ';'.
    // P2-70: the first line holding it is its declaration, a line opening with it at class indentation, so an earlier
    // quote of it (in a statement or a comment) is not taken (planted).
    static string[]?[] MacSpans(string[] lines, IEnumerable<string> signatures)
    {
        return signatures.Select(name =>
        {
            var at = Array.FindIndex(lines, x => x.StartsWith("    " + name, StringComparison.Ordinal));
            var braced = at >= 0 && at + 1 < lines.Length && lines[at + 1].Trim() == "{";
            var end = at < 0 ? -1
                : Array.FindIndex(lines, at, x => braced ? x.TrimEnd() == "    }" : x.TrimEnd().EndsWith(';'));
            return end < 0 ? null : lines[at..(end + 1)];
        }).ToArray();
    }

    // P2-69: the width read of the P2-68 readers pin: Wide counts the lines past 125 columns in the spans of signatures
    // (MacSpans) and is -1 when one is not found; Lengths is each span's line count (-1 when not found). Self-tested
    // with a planted 126-column reader line.
    static (int Wide, int[] Lengths) MacSpanWidths(string[] lines, IEnumerable<string> signatures)
    {
        var spans = MacSpans(lines, signatures);
        var wide = spans.Any(x => x == null) ? -1 : spans.Sum(x => x!.Count(line => line.Length > 125));
        return (wide, spans.Select(x => x?.Length ?? -1).ToArray());
    }

    // P2-70: the lines past 125 columns in the check names tagged P2-60 and later: a name's opener line (its text
    // opening with '"static pin' or '"static pin self-test', then the tag in parentheses) and the '+ "' lines right
    // after it, where a wrapped name goes on; the detail argument after a name and older names are not read.
    // P2-71: tags picks the range (MacOlderNameTags reads P2-50 to P2-59, a count pin):
    // the P2-50 to P2-59 names past 125 columns are a stated limit, not wrapped (pinned, the count only falls).
    // Stated, planted: an opener is a line whose text opens with the name's quote, so
    // a name held in a const is not read, nor one returned by a member (MacScanName) or after other code on its line.
    // P2-73: held names are read by MacWideHeldNames (a const, or a member returning the name).
    // P2-74: a continuation line may open with '+ @"', '+ $"' or '+ """' too (MacContinues, planted).
    // P2-75: an opener's first literal may be '$"' or '@"' too (planted). Stated limit, planted: a multi-line raw
    // continuation's text lines are not read, since they open with no '+ '.
    // P2-76: an opener right after a wrapped holder's '=' or '=>' is skipped (planted): it is that holder's name
    // line, MacWideHeldNames' to read, so it is read once; P2-77 reads the line before it as a holder's.
    // P2-77: only when that line ends a holder's declaration (MacHolder over that line or the signature line above
    // it, as MacWideHeldNames reads holders; planted): a name after a local's '=' is an opener, read here.
    // P2-78: the signature line above is the nearest line opening a parameter list (MacHolderParameters), not the
    // nearest line holding a '(' (one inside the closing parameter line hid it; planted); a farther signature is
    // never taken, since MacHolder must close it on the line right above the opener (Head == i - 1).
    static int MacWideNames(string[] lines, string tags = MacLaterNameTags)
    {
        var opener = @"^\s*[@$]*""static pin(?: self-test)? \(" + tags + @"\b";
        var wide = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(lines[i], opener)) continue;
            var held = i > 0 && new[] { i - 1, Array.FindLastIndex(lines, i - 1,
                    x => System.Text.RegularExpressions.Regex.IsMatch(x, MacHolderParameters)) }
                .Where(x => x >= 0).Select(x => MacHolder(lines, x))
                .Any(x => x.Head == i - 1
                    && System.Text.RegularExpressions.Regex.IsMatch(x.Text, MacHolderDeclaration + @"\s*$"));
            if (held) continue;
            for (var end = i; end < lines.Length && (end == i || MacContinues(lines[end])); end++)
                wide += lines[end].Length > 125 ? 1 : 0;
        }
        return wide;
    }

    // P2-71: the tag ranges MacWideNames reads: the names it pins (P2-60 and later) and the older P2-50 to P2-59 ones.
    const string MacLaterNameTags = @"P2-(?:[6-9]\d|[1-9]\d{2,})";
    const string MacOlderNameTags = @"P2-5\d";

    // P2-72: the check names the opener rule does not read, each held in a const (a class or local one) or returned by
    // an expression-bodied member: Read counts the holder lines whose first literal opens with '"static pin' or
    // '"static pin self-test', then a tag of tags in parentheses; Wide counts their lines past 125 columns, the holder
    // line and the '+ "' lines right after it (planted). A name built elsewhere (a call's argument) is not read.
    // P2-73: stated breadth, planted: a holder line opened with 'const string' or 'static string' and a member's
    // parameter list closed on it, so an access-modified const or a multi-line parameter list was left unread then
    // (both read since P2-76).
    // P2-74: a static readonly string field and an expression-bodied property are read too (planted), and a
    // continuation line may open with '+ @"', '+ $"' or '+ """' (MacContinues).
    // P2-75: a holder's first literal may be '$"' or '@"', a static readonly field may be public, private or internal,
    // and a holder's '=' or '=>' may end its line, the name opening the next line (all planted); MacWideNames read
    // such a wrapped name line as an opener then (P2-76 skips it).
    // P2-76: MacWideNames skips such a wrapped name line, so it is read once (planted). Every holder may open with
    // 'public', 'private' or 'internal', so an access-modified const and a multi-line parameter list are read too
    // (planted, the P2-73 limit flipped): a member whose parameter list opens on its line and closes on a later one is
    // read as those lines joined, its '=>' on the closing line; the lines from its signature on are counted.
    // P2-77: the signature is read by MacHolder (its forms MacHolderDeclaration and MacHolderParameters, shared with
    // MacWideNames), which joins a multi-line parameter list only up to the member's end: a line opening a
    // declaration or a lone brace before the list's ')' leaves the signature unclosed, not read (planted).
    // P2-79: a parameter list with nested parentheses (default(int)) is read too, on one line or across lines
    // (planted): both holder forms take one nested level, and MacHolder closes a multi-line list on the line where
    // its parentheses balance (those in string and char literals not counted). Stated: two nested levels are not read.
    // P2-80: the two nested levels are pinned by a plant ((int)(default(int)) read as an opener's name, not held).
    static (int Wide, int Read) MacWideHeldNames(string[] lines, string tags)
    {
        var name = @"[@$]*""static pin(?: self-test)? \(" + tags + @"\b";
        var (wide, read) = (0, 0);
        for (var i = 0; i < lines.Length; i++)
        {
            var (head, holder) = MacHolder(lines, i);
            if (head < 0) continue;
            var wrapped = head + 1 < lines.Length
                && System.Text.RegularExpressions.Regex.IsMatch(holder, MacHolderDeclaration + @"\s*$")
                && System.Text.RegularExpressions.Regex.IsMatch(lines[head + 1], @"^\s*" + name);
            if (!wrapped && !System.Text.RegularExpressions.Regex.IsMatch(holder, MacHolderDeclaration + " " + name))
                continue;
            read++;
            var first = wrapped ? head + 1 : head;
            for (var end = i; end < lines.Length && (end <= first || MacContinues(lines[end])); end++)
                wide += lines[end].Length > 125 ? 1 : 0;
        }
        return (wide, read);
    }

    // P2-77: MacWideHeldNames' holder forms (P2-73 to P2-76), shared with MacWideNames through MacHolder: a declaration
    // up to its '=' or '=>', and a member signature whose parameter list is left open on its line.
    const string MacHolderDeclaration = @"^\s*(?:(?:public|private|internal) )?(?:const string \w+ =|static readonly"
        + @" string \w+ =|static string \w+(?:\(" + MacHolderList + @"\))? =>)";
    const string MacHolderParameters = @"^\s*(?:(?:public|private|internal) )?static string \w+\(" + MacHolderList + "$";

    // P2-79: a parameter list's text in both holder forms: a string literal (its parentheses text), any char but a
    // parenthesis or a quote, or one nested parenthesized group (default(int)); a second nested level is not read.
    // P2-80: a char literal is read as text too, so a '(' or ')' in a default value (char c = '(') neither opens nor
    // closes the list (planted); an apostrophe outside a char literal is not read.
    // P2-81: the apostrophe limit was pinned by a plant then: a lone one (in a comment inside the list) left the
    // holder unread, its name read as an opener's; two of them paired as a char literal, so that list was read.
    // P2-82: an apostrophe inside a string literal in such a comment (/* "it's" */) was read in that literal, so the
    // list was read (planted); the two-apostrophe reading (0/1/1) was kept as measured then, the reader not skipping
    // comments, so /* it's, it's */ paired as a char literal and was held (planted on one line and across lines).
    // P2-83: comments inside the list are skipped (a '/* */' one, and a '//' one up to its line's end), so a lone
    // apostrophe or a parenthesis in one leaves the list read as a plain one (planted, the P2-81 limit flipped), and
    // the P2-82 plants read as plain lists; a '//' inside a string literal is no comment (planted). MacHolder skips
    // them too, in Depth and in a multi-line list's join. The P2-82 runs: red 48247691175, green 48250123610.
    // P2-84: each item of the list is read atomically, so a comment read as one is never read again as plain text
    // (its ')' closing the list; planted under a plain-group mutant). Stated: a '/*' not closed on its line is no
    // comment item, so it is read as plain text. The P2-83 runs: red 48367945881, green 48372653608.
    const string MacHolderList = @"(?:(?>""(?:[^""\\]|\\.)*""|'(?:[^'\\]|\\.)+'|/\*(?:[^*]|\*(?!/))*\*/|/{2}.*$"
        + @"|[^()""']|\([^()]*\)))*";

    // P2-77: the holder signature opening at lines[i] (read by MacWideHeldNames and MacWideNames): Head is the line it
    // closes on (i, or, for a parameter list left open on its line, a later line: P2-77 took the next line holding a
    // ')' then, P2-79 the line where its parentheses balance) and Text its lines joined; the join stops at the
    // member's end, a line opening a declaration or a lone brace, which leaves the signature unclosed: (-1, "").
    // P2-79: a multi-line list closes on the line where its parentheses balance (Depth: those in string and char
    // literals not counted), not on the next line holding a ')', so a nested default(int) keeps it open (planted).
    // P2-83: Depth skips comments too, and a multi-line list's lines are joined without them (planted).
    // P2-84: a one-line holder is read without its comments too, as a multi-line list's join is, so a trailing
    // '// comment' after its '=>' or '=' leaves the name on the next line held (planted).
    static (int Head, string Text) MacHolder(string[] lines, int i)
    {
        const string bound = @"^\s*(?:(?:public|private|internal|static|const)\b|[{}]\s*$)";
        const string skip = @"""(?:[^""\\]|\\.)*""|'(?:[^'\\]|\\.)*'|/\*(?:[^*]|\*(?!/))*\*/|/{2}.*$";
        static string Uncommented(string x) =>
            System.Text.RegularExpressions.Regex.Replace(x, skip, m => m.Value.StartsWith('/') ? "" : m.Value);
        static int Depth(string x)
        {
            var code = System.Text.RegularExpressions.Regex.Replace(x, skip, "");
            return code.Count(c => c == '(') - code.Count(c => c == ')');
        }
        var head = i;
        if (System.Text.RegularExpressions.Regex.IsMatch(lines[i], MacHolderParameters))
        {
            var depth = Depth(lines[i]);
            head = -1;
            for (var next = i + 1; next < lines.Length && head < 0; next++)
            {
                if (System.Text.RegularExpressions.Regex.IsMatch(lines[next], bound)) head = next;
                else if ((depth += Depth(lines[next])) <= 0) head = next;
            }
        }
        if (head < 0 || head > i && System.Text.RegularExpressions.Regex.IsMatch(lines[head], bound)) return (-1, "");
        var joined = lines[i..(head + 1)].Select(Uncommented);
        return (head, string.Join(" ", joined.Select((x, k) => k == 0 ? x : x.Trim())));
    }

    // P2-74: a name's continuation line, read by MacStaleTagNames, MacWideNames and MacWideHeldNames: its text opens
    // with '+ ' and a string literal's quote, an '@', '$' or raw '"""' opening read too.
    static bool MacContinues(string line) => System.Text.RegularExpressions.Regex.IsMatch(line, @"^\s*\+ [@$]*""");

    // P2-75: a name line's string literals as MacStaleTagNames reads them, joined, the code between them dropped: a
    // char literal's end is found by MacCharLiteralEnd (its text read only when joined, P2-76); a regular literal's
    // text is read as written (an escape kept); a verbatim one by verbatim rules ('""' a quote, '\' plain text); a
    // one-line raw one between its quote runs; a literal not closed on its line (a multi-line raw opener) adds
    // nothing. A hole is read as its source text.
    // P2-76: a char literal next to a '+' is read as its text (as written, an escape kept), one elsewhere is code,
    // dropped (planted). A trailing '//' comment was not skipped then (its quoted parts read as literals).
    // P2-77: a trailing '//' comment outside literals is skipped (a '//' inside a literal is text; planted), and a
    // char literal is read as its text only when the operand across its '+' is a string literal (planted): char
    // arithmetic ('"' + 1) is code, dropped.
    // P2-78: a run of char literals joined by '+' up to a string literal is summed as C# sums it, an int joined as its
    // decimal text ('a' + 'b' + "c" reads 195c; planted), each char's value read by Regex.Unescape; a run with no
    // string literal beside it is code, dropped. Stated: a run is read only when its chars are joined to each other
    // directly, so a run with another operand in it ('a' + 1 + 'b') is not summed; one in parentheses was not then.
    // P2-79: a char run in parentheses joined to a string literal is summed as C# sums it ("x" + ('a' + 'b') reads
    // x195; one char alone in them is kept as its text; planted), the '(' not a call's; and a string-led run keeps
    // each char as its text ("x" + 'a' + 'b' reads xab; planted), since a string plus a char is a string. Stated: a
    // run in two parentheses (('a' + 'b')) is not read.
    // P2-80: the run in two parentheses is pinned by a plant ("x" + (('a' + 'b')) reads x). P2-80: a parenthesized run
    // led by a string is a string, so a char joined after it is read as its text ("x" + ('a' + 'b') + 'c' reads
    // x195c; planted).
    static string MacNameLiterals(string line)
    {
        var text = new StringBuilder();
        var (charSum, charCount) = (0, 0);
        var (led, paren, parenLed) = (false, false, false);
        var parenClose = -1;
        var i = 0;
        while (i < line.Length)
        {
            if (line[i] == '/' && i + 1 < line.Length && line[i + 1] == '/') break;
            if (line[i] == '\'')
            {
                var end = MacCharLiteralEnd(line, i);
                var before = line[..i].TrimEnd();
                var after = line[end..].TrimStart();
                var left = before.EndsWith('+') && (before[..^1].TrimEnd().EndsWith('"')
                    || before[..^1].TrimEnd().Length - 1 == parenClose);
                var right = after.StartsWith('+')
                    && System.Text.RegularExpressions.Regex.IsMatch(after[1..], @"^\s*[@$]*""");
                var whole = end - i > 2 && line[end - 1] == '\'';
                int? charValue = null;
                try
                {
                    var unescaped = whole ? System.Text.RegularExpressions.Regex.Unescape(line[(i + 1)..(end - 1)]) : "";
                    if (unescaped.Length == 1) charValue = unescaped[0];
                }
                catch (ArgumentException) { }
                var chained = charCount > 0 && before.EndsWith('+') && before[..^1].TrimEnd().EndsWith('\'');
                if (!chained)
                {
                    paren = before.EndsWith('(')
                        && !System.Text.RegularExpressions.Regex.IsMatch(before[..^1], @"[\w)\]>]\s*$");
                    (charSum, charCount, led) = (0, 0, left);
                    parenLed = paren && System.Text.RegularExpressions.Regex.IsMatch(before[..^1], @"""\s*\+\s*$");
                }
                (charSum, charCount) = charValue is null ? (0, 0) : (charSum + charValue.Value, charCount + 1);
                var more = after.StartsWith('+') && after[1..].TrimStart().StartsWith('\'');
                var joined = paren ? after.StartsWith(')')
                        && (parenLed || System.Text.RegularExpressions.Regex.IsMatch(after[1..], @"^\s*\+\s*[@$]*"""))
                    : right;
                if (led && whole) text.Append(line, i + 1, end - i - 2);
                else if (!more && joined && charCount > 1) text.Append(charSum.ToString(CultureInfo.InvariantCulture));
                else if (!more && joined && whole) text.Append(line, i + 1, end - i - 2);
                if (!more) parenClose = paren && parenLed && joined ? line.Length - after.Length : -1;
                if (!more) (charSum, charCount, led, paren, parenLed) = (0, 0, false, false, false);
                i = end;
                continue;
            }
            var quote = i;
            while (quote < line.Length && (line[quote] == '$' || line[quote] == '@')) quote++;
            if (quote == line.Length || line[quote] != '"') { i = Math.Max(quote, i + 1); continue; }
            var verbatim = line[i..quote].Contains('@');
            var run = 0;
            while (quote + run < line.Length && line[quote + run] == '"') run++;
            var value = new StringBuilder();
            var closed = false;
            if (!verbatim && run >= 3)
            {
                var close = line.IndexOf(new string('"', run), quote + run, StringComparison.Ordinal);
                closed = close >= 0;
                if (closed) value.Append(line, quote + run, close - quote - run);
                i = closed ? close + run : line.Length;
            }
            else
                for (i = quote + 1; i < line.Length && !closed; i++)
                {
                    if (verbatim && line[i] == '"' && i + 1 < line.Length && line[i + 1] == '"') { value.Append('"'); i++; }
                    else if (line[i] == '"') closed = true;
                    else if (!verbatim && line[i] == '\\' && i + 1 < line.Length) { value.Append(line, i, 2); i++; }
                    else value.Append(line[i]);
                }
            if (closed) text.Append(value);
        }
        return text.ToString();
    }

    // P2-76: the text of a multi-line continuation literal as C# reads it: lines opens with the continuation line and
    // ends with its closer's line. A raw one's text lines lose the closer's indentation (a white space line read
    // empty), a verbatim one's are read whole ('""' a quote), and the closer line's text after the closing quote is
    // read by MacNameLiterals.
    // P2-77: the literal is the one MacOpenLiteral finds left open on the first line (after any literals closed there,
    // which the caller reads), its end found by MacLiteralInto; a '$' prefix is read too, its holes read as code,
    // their source text kept (as MacNameLiterals keeps a one-line hole's). "" when none is open or it never closes in
    // lines. Wrapped at 125 columns (pinned).
    // P2-78: a verbatim '""' inside a hole's code is kept (planted): an interpolated verbatim one's holes are found by
    // MacVerbatimHoles and a doubled quote is read as one quote only outside them.
    static string MacOpenLiteralText(string[] lines)
    {
        var s = string.Join("\n", lines);
        var (from, to) = MacOpenLiteral(s);
        if (from < 0) return "";
        var quote = from;
        while (s[quote] != '"') quote++;
        var run = 0;
        while (quote + run < s.Length && s[quote + run] == '"') run++;
        if (!s[from..quote].Contains('@') && run >= 3)
        {
            var closed = to - run > quote + run && s[..to].EndsWith(new string('"', run), StringComparison.Ordinal);
            var text = closed ? s[(quote + run)..(to - run)].Split('\n') : Array.Empty<string>();
            if (text.Length < 2) return "";
            var indent = text[^1].Length;
            return string.Join("\n", text[1..^1].Select(x => x.Trim().Length == 0 ? "" : x[Math.Min(indent, x.Length)..]))
                + MacNameLiterals(s[to..]);
        }
        if (to - 1 <= quote || s[to - 1] != '"') return "";
        var holes = s[from..quote].Contains('$') ? MacVerbatimHoles(s, quote, to - 1) : new List<(int From, int To)>();
        var kept = new StringBuilder();
        for (var k = quote + 1; k < to - 1; k++)
        {
            if (s[k] == '"' && k + 1 < to - 1 && s[k + 1] == '"' && !holes.Any(x => x.From <= k && k < x.To)) k++;
            kept.Append(s[k]);
        }
        return kept.ToString() + MacNameLiterals(s[to..]);
    }

    // P2-77: the literal left open on text's first line: From at its prefix, To just past its end as MacLiteralInto
    // reads it (holes as code; a malformed raw interpolated one runs to the end of text), or (-1, -1) when every
    // literal on that line closes on it. The line is scanned as MacNameLiterals scans it: a trailing '//' comment
    // ends it and a char literal is passed over (MacCharLiteralEnd).
    // P2-78: a regular literal left open on its line ends at the line's end (no '@', not raw: an unclosed hole or a
    // '\' before the newline no longer runs it on; planted), so it is not returned as open. Stated: a C# 11 hole of a
    // regular interpolated literal running onto a later line is not followed either.
    // P2-79: that limit is pinned by a plant: the literal is cut at its line's end, read as no open literal, so a list
    // after the hole on the next line is not read into the name, though C# reads it there.
    static (int From, int To) MacOpenLiteral(string text)
    {
        var lineEnd = text.Contains('\n') ? text.IndexOf('\n') : text.Length;
        var i = 0;
        while (i < lineEnd)
        {
            if (text[i] == '/' && i + 1 < lineEnd && text[i + 1] == '/') break;
            if (text[i] == '\'') { i = MacCharLiteralEnd(text, i); continue; }
            var quote = i;
            while (quote < lineEnd && (text[quote] == '$' || text[quote] == '@')) quote++;
            if (quote == lineEnd || text[quote] != '"') { i = Math.Max(quote, i + 1); continue; }
            var from = i;
            try { MacLiteralInto(text, ref i, new StringBuilder(), blank: true); }
            catch (FormatException) { i = text.Length; }
            var regular = !text[from..quote].Contains('@')
                && !text.AsSpan(quote).StartsWith("\"\"\"", StringComparison.Ordinal);
            if (i > lineEnd && regular) i = lineEnd;
            if (i > lineEnd) return (from, i);
        }
        return (-1, -1);
    }

    // P2-66: which lines of text (CRLF read as LF) lie inside a multi-line raw string: the lines after its opener's
    // line up to its closer's line, read as inside too; a one-line raw string opens nothing. P2-67: found by a literal
    // scan (comments skipped as MacCodeInto skips them, each literal read by MacCharLiteralEnd or MacLiteralInto), so
    // an opener after another literal on its line is read and a verbatim string ending in three quotes opens nothing
    // (both planted). Stated: a raw string inside an interpolation hole is not read (its lines are read as code), and
    // a malformed raw interpolated one (MacMalformed) is read as running to the end of text. P2-68: with verbatim,
    // the lines of a multi-line verbatim string (@"..." or an interpolated one) are read as inside too, as the comment
    // readers and MacUnlistedTags read them; without it (the P2-66 and P2-67 pins) raw strings alone are. P2-70: the
    // scan is MacLiteralLines, its option required and read through two named reads (MacRawStringLines without it,
    // MacStringLines with it); a line opening in an interpolation hole of a multi-line verbatim string
    // (MacVerbatimHoles) is read as code, its text lines as inside. P2-71: a hole of a multi-line raw interpolated
    // string is read so too (MacRawHoles, by MacLiteralInto's dollar-count rules; planted), no longer a stated limit.
    // Stated: a string inside a verbatim string's hole is not read apart (its lines are code, as the P2-67 statement
    // reads a raw string in a hole). P2-71, stated limit, planted:
    // a nested string's text line in a hole is read as code (a tag opening it is read). Stated, planted:
    // a line opening at a hole's closing '}' is read as inside (the hole ends at that brace, exclusive),
    // one whose white space before that brace opens it as code; neither opens a comment, its text opening with '}'.
    static bool[] MacLiteralLines(string text, bool verbatim)
    {
        var s = text.Replace("\r\n", "\n");
        var lineAt = new int[s.Length + 1];
        for (var k = 0; k < s.Length; k++) lineAt[k + 1] = lineAt[k] + (s[k] == '\n' ? 1 : 0);
        var inside = new bool[lineAt[s.Length] + 1];
        var lineStart = new int[inside.Length];
        for (var k = 0; k < s.Length; k++) if (s[k] == '\n') lineStart[lineAt[k + 1]] = k + 1;
        var i = 0;
        while (i < s.Length)
        {
            var next = i + 1 < s.Length ? s[i + 1] : '\0';
            if (s[i] == '/' && next == '/') { while (i < s.Length && s[i] != '\n') i++; continue; }
            if (s[i] == '/' && next == '*')
            {
                var close = s.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = close < 0 ? s.Length : close + 2;
                continue;
            }
            if (s[i] == '\'') { i = MacCharLiteralEnd(s, i); continue; }
            var quote = i;
            while (quote < s.Length && (s[quote] == '$' || s[quote] == '@')) quote++;
            if (quote == s.Length || s[quote] != '"') { i++; continue; }
            var from = i;
            var raw = !s[i..quote].Contains('@') && s.AsSpan(quote).StartsWith("\"\"\"", StringComparison.Ordinal)
                || verbatim && s[i..quote].Contains('@');
            var holes = new List<(int From, int To)>();
            try
            {
                MacLiteralInto(s, ref i, new StringBuilder(), blank: true);
                if (verbatim && s[from..quote].Contains('@') && s[from..quote].Contains('$'))
                    holes = MacVerbatimHoles(s, quote, i);
                else if (raw && !s[from..quote].Contains('@') && s[from..quote].Contains('$'))
                    holes = MacRawHoles(s, from, quote, i);
            }
            catch (FormatException) { i = s.Length; }
            for (var line = lineAt[from] + 1; raw && line <= lineAt[Math.Max(from, i - 1)]; line++)
                inside[line] = !holes.Any(x => x.From <= lineStart[line] && lineStart[line] < x.To);
        }
        return inside;
    }

    // P2-70: the holes of the interpolated verbatim string whose opening quote is s[quote] and which ends before end:
    // each From just past its '{' and To at its closing '}' (or end of text), read by MacCodeInto as MacLiteralInto
    // reads them; a doubled quote or brace is text.
    static List<(int From, int To)> MacVerbatimHoles(string s, int quote, int end)
    {
        var holes = new List<(int From, int To)>();
        var j = quote + 1;
        while (j < end)
        {
            var next = j + 1 < s.Length ? s[j + 1] : '\0';
            if ((s[j] == '"' && next == '"') || (s[j] == '{' && next == '{')) { j += 2; continue; }
            if (s[j] != '{') { j++; continue; }
            var from = ++j;
            MacCodeInto(s, ref j, new StringBuilder(), hole: true);
            holes.Add((from, j));
            j++;
        }
        return holes;
    }

    // P2-71: the holes of the raw interpolated string whose prefix is s[from..quote] and which ends before end, read
    // by MacLiteralInto's dollar-count rules: a brace run shorter than its '$' count is text. P2-72: a run equal to or
    // longer than its '$' count opens a hole after its last brace (the extra braces text); each From just past that
    // run, To at the hole's closing '}'. Stated, planted: a run of twice its '$' count or more is refused, since
    // MacLiteralInto throws on it before this read, so MacLiteralLines reads the string as running to the end of text.
    static List<(int From, int To)> MacRawHoles(string s, int from, int quote, int end)
    {
        var dollars = s[from..quote].Count(x => x == '$');
        var j = quote;
        while (j < s.Length && s[j] == '"') j++;
        var holes = new List<(int From, int To)>();
        while (j < end)
        {
            if (s[j] != '{') { j++; continue; }
            var run = 0;
            while (j + run < s.Length && s[j + run] == '{') run++;
            j += run;
            if (run < dollars) continue;
            var hole = j;
            MacCodeInto(s, ref j, new StringBuilder(), hole: true);
            holes.Add((hole, j));
            j += dollars;
        }
        return holes;
    }

    // P2-70: the raw-only read of MacLiteralLines, which the P2-66 and P2-67 pins take: the lines of text inside a
    // multi-line raw string, a verbatim string's lines not read.
    static bool[] MacRawStringLines(string text) => MacLiteralLines(text, verbatim: false);

    // P2-69: the lines of text inside a multi-line raw or verbatim string (MacLiteralLines with verbatim, P2-70), named
    // for both kinds: the one string-line read of the comment readers and MacUnlistedTags. Stated, pinned: a string's
    // closing line is read whole as inside, since each reader reads a line by its opening text and on that line it
    // lies in the string (or is the closer), so code after the closer there opens no comment or check name and is not
    // read (planted). P2-70: a line opening in an interpolation hole of a multi-line verbatim string is read as code
    // (stated above MacStaleTagNames, planted).
    static bool[] MacStringLines(string text) => MacLiteralLines(text, verbatim: true);

    // P2-64: the planted culture-set kinds whose set, its spaces dropped, opens with text: a kind found by name,
    // so a reordered kinds list finds the same plant. P2-65: refused (no plant read) when text opens two plants or
    // more, as the CultureInfo.CurrentCulture property alone opens its plain and its '??=' plant: a text too short to
    // tell them apart never picks one by the list's order (self-tested with that overlap).
    static string[] MacKindsNamed(IEnumerable<string> plants, string text)
    {
        var named = plants.Where(x => x.Replace(" ", "", StringComparison.Ordinal).StartsWith(text, StringComparison.Ordinal)).ToArray();
        return named.Length == 1 ? named : Array.Empty<string>();
    }

    // P2-64: the five altered kinds names of the P2-62 and P2-63 self-tests (DefaultThreadCurrentUICulture dropped,
    // the thread CurrentCulture dropped, '??=' made '+=', '??=' unquoted, the thread CurrentCulture in words), each
    // with the plants MacKindsUnnamed reads as unnamed (Got) and the one plant it must read (Want).
    static (string[] Got, string[] Want)[] MacKindsAlterations(string kindsName, string[] plants)
    {
        var altered = new[]
        {
            kindsName.Replace("DefaultThreadCurrentUICulture, ", ""), kindsName.Replace("Thread.CurrentThread.CurrentCulture and ", ""), kindsName.Replace("'??='", "'+='"),
            kindsName.Replace("'??='", "??="), kindsName.Replace("Thread.CurrentThread.CurrentCulture", "the current thread's CurrentCulture"),
        };
        // P2-64: split as the plants are, so neither culture-set pattern reads these texts as sets in this file.
        var wanted = new[]
        {
            "CultureInfo.DefaultThreadCurrent" + "UICulture=", "Thread.CurrentThread.Current" + "Culture=", "CultureInfo.Current" + "Culture??=", "CultureInfo.Current" + "Culture??=",
            "Thread.CurrentThread.Current" + "Culture=",
        };
        return altered.Select((x, i) => (MacKindsUnnamed(x, plants), MacKindsNamed(plants, wanted[i]))).ToArray();
    }

    // P2-61: the comment block (consecutive '//' lines, trimmed, joined by '\n') right above the first line of raw that
    // holds text; "" when that line is not found or no comment sits right above it.
    static string MacCommentAbove(string raw, string text)
    {
        var lines = raw.Replace("\r\n", "\n").Split('\n');
        var at = Array.FindIndex(lines, x => x.Contains(text, StringComparison.Ordinal));
        var from = at;
        while (from > 0 && lines[from - 1].TrimStart().StartsWith("//", StringComparison.Ordinal)) from--;
        return at < 0 ? "" : string.Join("\n", lines[from..at].Select(x => x.Trim()));
    }

    // P2-59: copies of the char-literal skip's loop condition in code: a "!= '\''" test (white space allowed) followed
    // by '&&', '||' or ')', so the quote test written first or last in the condition. P2-60: and a reversed test, the
    // quote on the left of '!=' ('\'' != c). Stated limit: a pattern ('is not') or a switch is not found.
    static int MacCharCopies(string code) => System.Text.RegularExpressions.Regex.Matches(code, @"!=\s*'\\''\s*(?:&&|\|\||\))|'\\''\s*!=").Count;

    const string MacOwnGermanName = "static pin (P2-50, P2-56: this file's own part, run even when another scanned file is"
        + " malformed): this file builds no de-DE culture (its de-DE is the fake's PowerShell) and sets the current culture"
        + " only in UnderCulture (twice) and the P2-49 self-test's reset (P2-59: CultureInfo.CurrentCulture sets, read by"
        + " the narrower MacOwnCultureSetPattern)";
    const string MacEntryGermanName = "static pin (P2-57, P2-58, P2-59): Program.cs, left out of the de-DE file list, builds"
        + " no de-DE culture and sets no current culture (its de-DE count and its CurrentCulture, CurrentUICulture and"
        + " default-thread culture sets, any receiver, pinned at zero)";
    const string MacOtherGermanName = "static pin (P2-50): out of the macOS UnderCulture scope, as listed:"
        + " MirrorDriftAdoptChecks, MirrorDriftChecks, MirrorDriftResolveChecks and MirrorDriftSelectChecks each keep one"
        + " de-DE swap of their own";

    // P2-56: the bare return statements in a body ('return', white space allowed, then ';'); P2-59: a return
    // inside a comment (line, doc or block, one in an interpolation hole too) is not counted (comments stripped).
    // Stated: one inside a lambda or local function of that body is counted too (an over-count, so a one-return pin
    // goes red, never green), and a return with a value is not counted. P2-57: return text inside a string or char
    // literal is not counted: each literal is skipped as MacCode reads it (MacLiteralInto: regular, verbatim, raw,
    // interpolated, the holes with it) and a char literal as MacCodeInto does. P2-58: read through MacCodeInto itself
    // (blank: every literal's own text and every char literal as spaces, the holes' code kept, comments stripped), so a
    // bare return inside an interpolation hole (a lambda's there, regular or raw) is counted and one inside a literal
    // within that hole is not; the char-literal rule is MacCodeInto's (MacCharLiteralEnd), not a copy. A malformed raw
    // interpolated string (MacLiteralInto's FormatException) reads -1, which no pinned count equals (fails closed).
    static int MacBareReturns(string body)
    {
        var code = new StringBuilder(body.Length);
        var i = 0;
        try { MacCodeInto(body, ref i, code, hole: false, blank: true); }
        catch (FormatException) { return -1; }
        return System.Text.RegularExpressions.Regex.Matches(code.ToString(), @"\breturn\s*;").Count;
    }

    // P2-51: copies the string literal at s[i] (its $/@ prefix, quotes and text) into code as written, the holes of an
    // interpolated one read as code by MacCodeInto. P2-53: a malformed raw interpolated one throws (MacMalformed).
    // P2-58: blank writes the literal's own text (prefix, quotes, text, the braces around a hole) as spaces, one per
    // character, and the holes' code as MacCodeInto reads it with blank (MacBareReturns' read).
    static void MacLiteralInto(string s, ref int i, StringBuilder code, bool blank = false)
    {
        void Put(string text) { if (blank) code.Append(' ', text.Length); else code.Append(text); }
        var (interpolated, verbatim, dollars) = (false, false, 0);
        for (; s[i] != '"'; i++) { interpolated |= s[i] == '$'; verbatim |= s[i] == '@'; dollars += s[i] == '$' ? 1 : 0; Put(s[i].ToString()); }
        var quotes = 0;
        while (i + quotes < s.Length && s[i + quotes] == '"') quotes++;
        if (!verbatim && quotes >= 3)
        {
            var close = new string('"', quotes);
            Put(close);
            i += quotes;
            while (i < s.Length && !s.AsSpan(i).StartsWith(close, StringComparison.Ordinal))
            {
                if (dollars > 0 && s[i] == '{')
                {
                    var run = 0;
                    while (i + run < s.Length && s[i + run] == '{') run++;
                    if (run >= 2 * dollars) throw MacMalformed("a brace run of twice its '$' or more", i);
                    Put(s.Substring(i, run));
                    i += run;
                    if (run < dollars) continue;
                    var holeAt = i;
                    MacCodeInto(s, ref i, code, hole: true, blank);
                    if (i >= s.Length) throw MacMalformed("a hole never closed", holeAt);
                    var closers = 0;
                    for (; closers < dollars && i < s.Length && s[i] == '}'; closers++) { Put("}"); i++; }
                    if (closers < dollars) throw MacMalformed("a hole closed by fewer '}' than its '$'", holeAt);
                    continue;
                }
                Put(s[i].ToString());
                i++;
            }
            if (i < s.Length) { Put(close); i += quotes; }
            else if (dollars > 0) throw MacMalformed("never closed", i);
            return;
        }
        Put("\"");
        i++;
        while (i < s.Length)
        {
            var c = s[i];
            var next = i + 1 < s.Length ? s[i + 1] : '\0';
            if (c == '"' && verbatim && next == '"') { Put("\"\""); i += 2; continue; }
            if (c == '"') { Put("\""); i++; return; }
            if (c == '\\' && !verbatim && i + 1 < s.Length) { Put(s.Substring(i, 2)); i += 2; continue; }
            if (c == '\n' && !verbatim) return;
            if (c == '{' && interpolated && next == '{') { Put("{{"); i += 2; continue; }
            if (c == '{' && interpolated)
            {
                Put("{");
                i++;
                MacCodeInto(s, ref i, code, hole: true, blank);
                if (i < s.Length) { Put("}"); i++; }
                continue;
            }
            Put(c.ToString());
            i++;
        }
    }

    // P2-51: a method body of MacCode output, found by its signature at class indentation, up to its closing brace at
    // class indentation (exclusive), that brace followed by spaces or tabs only to its newline (a trailing comment,
    // stripped, leaves them). P2-52: or, first, the next line after the signature's at class indentation that starts
    // with no brace or white space (the next member), so an expression-bodied member ends at its own last line.
    // P2-53: stated limit: a body line at exactly class indentation (a raw string's text, say) ends the body early; every
    // body MacCultureHelpersPinned pins is checked free of one by MacBodyEnd.
    static string MacBody(string code, string signature)
    {
        var start = code.IndexOf("\n    " + signature, StringComparison.Ordinal);
        if (start < 0) return "";
        var lineEnd = code.IndexOf('\n', start + 1);
        if (lineEnd < 0) return code[start..];
        var end = System.Text.RegularExpressions.Regex.Match(code[lineEnd..], @"\n    (\}[ \t]*\n|[^ \t\n{}])");
        return end.Success ? code[start..(lineEnd + end.Index)] : code[start..];
    }

    // P2-53: MacBody's class-indentation end rule checked against a body found without it. A block-bodied member (a
    // "\n    {" before its first ';') is read up to its closing brace at class indentation (the P2-51 rule): MacBody must
    // end there too (Ends) and no line after the signature's but its opening brace may sit at exactly class indentation
    // (ClassLines; such a line, a raw string's text say, would end MacBody early). An expression-bodied member must end
    // at a ';' (Ends; ClassLines 0). A signature not found is not Ends. P2-54: stated limit, pinned: for an
    // expression-bodied member no class-indented line is ever counted (ClassLines is always 0) and Ends asks only for a
    // ';' at the end of MacBody's body, so one cut early after a line ending in ';' (a raw string's text) is accepted.
    static (bool Ends, int ClassLines) MacBodyEnd(string code, string signature)
    {
        var start = code.IndexOf("\n    " + signature, StringComparison.Ordinal);
        if (start < 0) return (false, 0);
        var body = MacBody(code, signature);
        var brace = code.IndexOf("\n    {", start + 1, StringComparison.Ordinal);
        var semicolon = code.IndexOf(';', start);
        if (brace < 0 || (semicolon >= 0 && semicolon < brace)) return (body.TrimEnd().EndsWith(';'), 0);
        var close = System.Text.RegularExpressions.Regex.Match(code[start..], @"\n    \}[ \t]*\n");
        var braced = close.Success ? code[start..(start + close.Index)] : code[start..];
        var classLines = braced.Split('\n').Skip(2)
            .Count(line => line.Length > 4 && line.StartsWith("    ", StringComparison.Ordinal) && line[4] != ' ' && line[4] != '\t' && line.TrimEnd() != "    {");
        return (body == braced, classLines);
    }

    // P2-54: the MacBody calls over this file's code ("loop") in a method body: the literal signatures handed to it, and
    // the argument text of each call handed anything else (a variable or another expression up to the call's first ')'),
    // which a pin over the literal signatures cannot check. P2-55: parsed, not matched: each argument runs to the call's
    // own closing ')' (parentheses balanced; a string or char literal skipped, a '\' escape in a regular one too), so a
    // ')' inside a literal neither cuts it nor makes a literal signature a variable one. An argument that is one regular
    // string literal without '\' or '"' inside is a literal signature; anything else (an escaped literal, a raw,
    // interpolated or verbatim one, an expression) is named whole as a variable. A call never closed is named from its
    // argument to the end of the body. P2-56: a string literal in an argument is skipped as MacCode reads it
    // (MacLiteralInto: regular, verbatim, raw, interpolated with its holes), and the argument's signature is its value
    // (MacLiteralValue): escaped, verbatim (@, $@, @$), one-line raw and hole-free interpolated literals (P2-58: hole-free,
    // since P2-57 a '{{' or '}}' escape is read as text, and a raw one's brace run shorter than its '$'), and a lone
    // literal in parentheses, are literal signatures; the rest (MacLiteralValue's stated nulls) is named as a variable.
    static (string[] Literal, string[] Variable) MacBodyCalls(string body)
    {
        const string call = "MacBody(loop,";
        var (literal, variable) = (new List<string>(), new List<string>());
        for (var at = body.IndexOf(call, StringComparison.Ordinal); at >= 0; at = body.IndexOf(call, at + call.Length, StringComparison.Ordinal))
        {
            var (i, depth) = (at + call.Length, 0);
            try
            {
                while (i < body.Length && (depth > 0 || body[i] != ')'))
                {
                    var c = body[i];
                    var prefix = i;
                    while (prefix < body.Length && (body[prefix] == '$' || body[prefix] == '@')) prefix++;
                    if (prefix < body.Length && body[prefix] == '"') { MacLiteralInto(body, ref i, new StringBuilder()); continue; }
                    // P2-58: the char literal skipped by the one helper MacCodeInto uses (MacCharLiteralEnd).
                    if (c == '\'') { i = MacCharLiteralEnd(body, i); continue; }
                    if (c == '(') depth++;
                    else if (c == ')') depth--;
                    i++;
                }
            }
            catch (FormatException) { i = body.Length; }
            var argument = body[(at + call.Length)..Math.Min(i, body.Length)].Trim();
            if (MacLiteralValue(argument) is { } value) literal.Add(value);
            else variable.Add(argument);
        }
        return (literal.Distinct(StringComparer.Ordinal).ToArray(), variable.Distinct(StringComparer.Ordinal).ToArray());
    }

    // P2-56: the value of an argument that is exactly one string literal (enclosing parentheses stripped): a regular
    // one, its simple escapes (\\ \" \' \0 \a \b \f \n \r \t \v) decoded; a verbatim one (@, a "" read as one "); a raw
    // one on one line (any quote run of three or more); an interpolated one ($, $@, @$, $ raw) without a hole. P2-57:
    // an interpolated literal's brace escapes are evaluated: '{{' and '}}' read as one brace in a regular or verbatim
    // one, and in a raw one with N '$' a brace run shorter than N is its own text. Stated, null (named as a variable): an
    // interpolated literal with a hole (a lone '{', or a raw brace run of N or more) or a lone '}', a \u, \U or \x
    // escape, a raw literal over several lines, a u8 literal, and anything that is not one literal.
    static string? MacLiteralValue(string argument)
    {
        var t = argument.Trim();
        if (t.Length >= 2 && t[0] == '(' && t[^1] == ')') return MacLiteralValue(t[1..^1]);
        var (p, dollars, verbatim) = (0, 0, false);
        for (; p < t.Length && (t[p] == '$' || t[p] == '@'); p++) { dollars += t[p] == '$' ? 1 : 0; verbatim |= t[p] == '@'; }
        if (p >= t.Length || t[p] != '"' || p - dollars > 1 || (verbatim && dollars > 1)) return null;
        var quotes = 0;
        while (p + quotes < t.Length && t[p + quotes] == '"') quotes++;
        if (!verbatim && quotes >= 3)
        {
            if (t.Length < p + 2 * quotes + 1) return null;
            var fence = new string('"', quotes);
            var text = t[(p + quotes)..^quotes];
            if (!t.EndsWith(fence, StringComparison.Ordinal) || text.Contains(fence, StringComparison.Ordinal) || text[0] == '"' || text[^1] == '"' || text.Contains('\n')) return null;
            // P2-57: with N '$' a brace run shorter than N is text (lone-brace raw text); a run of N or more opens (or
            // closes) a hole: null.
            for (var b = 0; dollars > 0 && b < text.Length; b++)
            {
                if (text[b] != '{' && text[b] != '}') continue;
                var run = 1;
                while (b + run < text.Length && text[b + run] == text[b]) run++;
                if (run >= dollars) return null;
                b += run - 1;
            }
            return text;
        }
        if (dollars > 1) return null;
        var value = new StringBuilder();
        var i = p + 1;
        for (; i < t.Length; i++)
        {
            var c = t[i];
            if (c == '"')
            {
                if (verbatim && i + 1 < t.Length && t[i + 1] == '"') { value.Append('"'); i++; continue; }
                break;
            }
            // P2-57: '{{' and '}}' are one brace; a lone '{' (a hole) or '}' is null.
            if (dollars > 0 && (c == '{' || c == '}'))
            {
                if (i + 1 < t.Length && t[i + 1] == c) { value.Append(c); i++; continue; }
                return null;
            }
            if (c == '\n' && !verbatim) return null;
            if (c == '\\' && !verbatim)
            {
                var escape = i + 1 < t.Length ? "\\\"'0abfnrtv".IndexOf(t[i + 1]) : -1;
                if (escape < 0) return null;
                value.Append("\\\"'\0\a\b\f\n\r\t\v"[escape]);
                i++;
                continue;
            }
            value.Append(c);
        }
        return i == t.Length - 1 ? value.ToString() : null;
    }

    // P2-50: static pin of the macOS culture helpers in this file's code (comments stripped; the searched text is split
    // in this method so it does not match itself; a method body is found by its signature at class indentation): the '~'
    // culture is built once (MacTildeCulture) and called by both culture pins; LeverFailures is called directly from two
    // methods, never looked up by reflection; True/False is spelled once (MacBool); the live gate builds the lowered seam
    // fields through MacLoweredSeamFields. Out of scope, and listed here: the four other mirror-journal files each keep
    // their own de-DE swap (their own try/finally, in classes that cannot reach the private UnderCulture), and this
    // file's de-DE is the fake's PowerShell; in this file only UnderCulture and the P2-49 self-test's reset set the culture.
    static void MacCultureHelpersPinned(string root, Action<bool, string, string> check)
    {
        static int Count(string code, string text)
        {
            var n = 0;
            for (var i = code.IndexOf(text, StringComparison.Ordinal); i >= 0; i = code.IndexOf(text, i + text.Length, StringComparison.Ordinal)) n++;
            return n;
        }
        var directory = Path.Combine(root, "tests", "mirror-journal");
        // P2-54: each scanned file is read through MacCodeChecked (a malformed raw string is one named red, not a throw).
        // P2-58: the raw source kept too, for the header and wording pins (comments included).
        var raw = File.ReadAllText(Path.Combine(directory, "MirrorDriftLoopChecks.cs"));
        var loop = MacCodeChecked("tests/mirror-journal/MirrorDriftLoopChecks.cs", raw, check);
        if (loop is null) return;
        var tildeSign = "NegativeSign = " + "\"~\"";
        var tildeCall = "MacTildeCulture" + "()";
        var (tildeTotal, tildeInBuilder, tildeInPins, tildeInRequested) = (Count(loop, tildeSign), Count(MacBody(loop, "static CultureInfo MacTildeCulture()"), tildeSign),
            Count(MacBody(loop, "static void MacSelfTestPins("), tildeCall), Count(MacBody(loop, "static void MacRequestedTextCulture("), tildeCall));
        check(tildeTotal == 1 && tildeInBuilder == 1 && tildeInPins >= 1 && tildeInRequested >= 1,
            "static pin (P2-50): the '~' culture is built once, in MacTildeCulture, and MacSelfTestPins and MacRequestedTextCulture call it",
            "negative_sign_sets=" + tildeTotal + " in_builder=" + tildeInBuilder + " calls_in_self_test_pins=" + tildeInPins + " calls_in_requested_text_culture=" + tildeInRequested);
        var lookup = "GetMethod(\"" + "LeverFailures\"";
        var leverCall = "LeverFailures" + "(";
        var (lookups, inSelfTests, inNamePins) = (Count(loop, lookup), Count(MacBody(loop, "static void MacSendBufferSelfTests("), leverCall), Count(MacBody(loop, "static void MacRecordedNamePins("), leverCall));
        check(lookups == 0 && inSelfTests >= 1 && inNamePins >= 1,
            "static pin (P2-50): LeverFailures is called directly from MacSendBufferSelfTests and MacRecordedNamePins (so it is class-level), with no reflection lookup of it",
            "reflection_lookups=" + lookups + " calls_in_self_tests=" + inSelfTests + " calls_in_name_pins=" + inNamePins);
        var spelled = "? \"True\" : " + "\"False\"";
        var (spellings, inMacBool) = (Count(loop, spelled), Count(MacBody(loop, "static string MacBool("), spelled));
        check(spellings == 1 && inMacBool == 1,
            "static pin (P2-50): the macOS detail texts write booleans through MacBool only (True/False spelled once in this file, in MacBool), the UnderCulture self-test included",
            "spellings=" + spellings + " in_mac_bool=" + inMacBool);
        var live = MacBody(loop, "static void RunWriteProgressPerOsLoop(");
        var (seamCalls, inlineHanded) = (Count(live, "MacLoweredSeamFields" + "("), Count(live, "loweredReports" + "[^1]"));
        check(seamCalls == 1 && inlineHanded == 0,
            "static pin (P2-50): the live macOS gate builds LoweredRun, LoweredQueued and LoweredHanded through MacLoweredSeamFields (the helper the failed-lever pin replays), not inline",
            "calls=" + seamCalls + " inline_handed=" + inlineHanded);
        var german = "CultureInfo(\"de-" + "DE\")";
        // P2-55: a malformed other file reds its own scan check and skips only this de-DE pin (MacOtherGermanCounts null),
        // not the pins after it. P2-56: only the other files' part of it (MacGermanChecks: this file's own part always
        // runs), and the file list is checked against the .cs files present (MacOtherFilesDrift; a listed file that is
        // missing is named there and not read).
        var present = Directory.GetFiles(directory, "*.cs", SearchOption.TopDirectoryOnly).Select(x => Path.GetFileName(x)!).ToArray();
        var filesDrift = MacOtherFilesDrift(present);
        check(filesDrift.Length == 0,
            "static pin (P2-56): the de-DE pin's file list (MirrorDriftAdoptChecks, MirrorDriftChecks, MirrorDriftResolveChecks, MirrorDriftSelectChecks) and the files it leaves out (this file, Program.cs) are every .cs file in tests/mirror-journal (top directory)",
            "drift=[" + string.Join(" ; ", filesDrift) + "] present=[" + string.Join(",", present.OrderBy(x => x, StringComparer.Ordinal)) + "]");
        var others = MacOtherGermanCounts(MacOtherGermanFiles.Where(file => File.Exists(Path.Combine(directory, file)))
            .Select(file => (file, File.ReadAllText(Path.Combine(directory, file)))).ToArray(), code => Count(code, german), check);
        // P2-59: this file's own sets through the narrower MacOwnCultureSetPattern (one field).
        var sets = System.Text.RegularExpressions.Regex.Matches(loop, MacOwnCultureSetPattern).Count;
        var inUnderCulture = System.Text.RegularExpressions.Regex.Matches(MacBody(loop, "static T UnderCulture<T>("), MacOwnCultureSetPattern).Count;
        // P2-57: Program.cs read through MacCodeChecked (its own scan check) and its de-DE count pinned at zero.
        var programPath = Path.Combine(directory, "Program.cs");
        var program = File.Exists(programPath) ? MacCodeChecked("tests/mirror-journal/Program.cs", File.ReadAllText(programPath), check) : null;
        // P2-58: and its current-culture sets (CurrentCulture =, any receiver) pinned at zero too. P2-59: through the one
        // field MacEntryCultureSetPattern (MacEntryCultureSets), UI and default-thread cultures included.
        var entryCounts = program is null ? ((int German, int Sets)?)null
            : (Count(program, german), MacEntryCultureSets(program));
        foreach (var (germanOk, germanName, germanDetail) in MacGermanChecks(others, entryCounts, Count(loop, german), sets, inUnderCulture)) check(germanOk, germanName, germanDetail);
        // P2-51: the three static pins strip comments through MacCode (no local Code copy left) and the live gate builds
        // SeamQueued, Handed and CliQueued through RaisedSeamFields (the helper the raised-lever pin replays), not inline.
        var localStrips = Count(loop, "static string " + "Code(");
        var stripCall = "MacCode" + "(";
        var (stripsInWriteProgress, stripsInPipe, stripsHere) = (Count(MacBody(loop, "static void RunWriteProgressLoop("), stripCall), Count(MacBody(loop, "static void PipeConnectedPinned("), stripCall),
            Count(MacBody(loop, "static void MacCultureHelpersPinned("), stripCall));
        var (raisedCalls, inlineRaised) = (Count(live, "RaisedSeamFields" + "("), Count(live, "reports" + "[^1].Written"));
        check(localStrips == 0 && stripsInWriteProgress >= 1 && stripsInPipe >= 1 && stripsHere >= 1 && raisedCalls == 1 && inlineRaised == 0,
            "static pin (P2-51): RunWriteProgressLoop, PipeConnectedPinned and MacCultureHelpersPinned strip comments through the one helper MacCode (no local Code copy), and the live gate builds SeamQueued, Handed and CliQueued through RaisedSeamFields, not inline",
            "local_strips=" + localStrips + " in_write_progress=" + stripsInWriteProgress + " in_pipe=" + stripsInPipe + " here=" + stripsHere + " raised_calls=" + raisedCalls + " inline_handed=" + inlineRaised);

        // P2-51: MacCode keeps every literal as written, so a '//' or '/*' inside a regular, verbatim, interpolated (its
        // hole too) or raw string, or a '/' char literal, starts no comment; a line comment goes up to its newline, a block
        // comment but its newlines, CRLF read as LF. MacBody ends a body at a class-indented closing brace that a comment
        // follows (stripped, it keeps the spaces before it), not at the next method's.
        const string stripPlant = "a(\"//x\", @\"/*y\\\", '/', $\"{b(\"//z\")}//w\", \"\"\"q//\"r\"\"\") // cut\r\n/* gone\n */c();";
        const string stripWritten = "a(\"//x\", @\"/*y\\\", '/', $\"{b(\"//z\")}//w\", \"\"\"q//\"r\"\"\") \n\nc();";
        var stripped = MacCode(stripPlant);
        const string bodyPlant = "\n    static void A()\n    {\n        a();\n    } // end of A\n    static void B()\n    {\n        b();\n    }\n";
        var bodyA = MacBody(MacCode(bodyPlant), "static void A(");
        check(stripped == stripWritten && bodyA == "\n    static void A()\n    {\n        a();",
            "static pin self-test (P2-51): MacCode cuts no '//' or '/*' inside a string or char literal (regular, verbatim, interpolated with its hole, raw) and strips line and block comments; MacBody ends a body at a closing brace with a trailing comment",
            "stripped=[" + stripped.Replace("\n", "\\n") + "] body_a=[" + bodyA.Replace("\n", "\\n") + "]");

        // P2-52: a raw interpolated string's holes are code: with one '$' a '{' opens a hole, with '$$' a lone '{' is text
        // and '{{' opens one (closed by as many '}'); a comment inside a hole (block, or line up to the hole's newline) is
        // stripped, a '//' in the raw text is kept. Stated limit, pinned: a char literal runs to its closing quote or to the
        // end of its line, so a lone apostrophe (not valid C#) keeps the rest of its line, a '//' there included.
        const string rawPlant = "x($\"\"\"a{b(1 /* gone */)}c//d\"\"\", $$\"\"\"{e}{{f // gone\n}}g//h\"\"\") // cut\ny('\\'', '\"'); z = ' //kept\nq(); // cut";
        const string rawWritten = "x($\"\"\"a{b(1 )}c//d\"\"\", $$\"\"\"{e}{{f \n}}g//h\"\"\") \ny('\\'', '\"'); z = ' //kept\nq(); ";
        var rawStripped = MacCode(rawPlant);
        check(rawStripped == rawWritten,
            "static pin self-test (P2-52): MacCode reads the holes of a raw interpolated string ($ and $$) as code (a comment in a hole stripped, a '//' in the raw text kept); stated limit: a char literal runs to its closing quote or the end of its line (a lone apostrophe keeps a '//' after it)",
            "stripped=[" + rawStripped.Replace("\n", "\\n") + "]");

        // P2-52: MacBody ends an expression-bodied member at the next line at class indentation (not its brace or a
        // blank or stripped-comment line), so MacBool's body is its own line (and the blank lines after it, trimmed here),
        // not the next method's too.
        const string expressionPlant = "\n    static string A() => a\n        + b;\n    static void B()\n    {\n        b();\n    }\n";
        var expressionA = MacBody(MacCode(expressionPlant), "static string A(");
        var macBoolLines = MacBody(loop, "static string MacBool(").TrimEnd().Split('\n').Length - 1;
        var splitCalls = Count(live, "PerOsBrokenLines" + "(");
        check(expressionA == "\n    static string A() => a\n        + b;" && macBoolLines == 1 && splitCalls == 1,
            "static pin self-test (P2-52): MacBody ends an expression-bodied member at its last line (MacBool's body is one line), and the live gate splits the fake's log through PerOsBrokenLines (the helper the replaced-line pin replays)",
            "body_a=[" + expressionA.Replace("\n", "\\n") + "] mac_bool_lines=" + macBoolLines + " split_calls=" + splitCalls);

        // P2-53: MacBody's class-indentation end rule over every body this method pins (each signature handed to MacBody
        // with this file's code, read from this method's own code): each is found and ends where MacBodyEnd's brace or ';'
        // end puts it, with no body line at exactly class indentation. Self-test on a raw-string sample: a raw string
        // whose text lines sit at class indentation ends MacBody early (stated limit of MacBody), and MacBodyEnd rejects
        // it; the same sample indented deeper is accepted.
        // P2-54: the reader (MacBodyCalls) also names a MacBody call over this file's code passed a variable (or any
        // non-literal signature), which this pin cannot check: one is a red naming it.
        var (pinnedSignatures, variableSignatures) = MacBodyCalls(MacBody(loop, "static void MacCultureHelpersPinned("));
        var pinnedEnds = pinnedSignatures.Select(signature => (Signature: signature, End: MacBodyEnd(loop, signature))).ToArray();
        check(pinnedSignatures.Length == 11 && variableSignatures.Length == 0 && pinnedEnds.All(x => x.End == (true, 0)),
            "static pin (P2-53): every body pinned through MacBody (11 signatures) ends at its closing brace at class indentation (or, expression-bodied, at its ';') with no body line at exactly class indentation (P2-54: and none is handed a variable)",
            string.Join(" ; ", pinnedEnds.Select(x => x.Signature + "=" + MacBool(x.End.Ends) + "/" + x.End.ClassLines)) + " variable=[" + string.Join(" ; ", variableSignatures) + "]");
        const string rawBodyPlant = "\n    static void A()\n    {\n        var s = \"\"\"\n    text\n    \"\"\";\n        a();\n    }\n    static void B()\n    {\n        b();\n    }\n";
        const string deepBodyPlant = "\n    static void A()\n    {\n        var s = \"\"\"\n            text\n            \"\"\";\n        a();\n    }\n    static void B()\n    {\n        b();\n    }\n";
        var rawBody = MacBody(MacCode(rawBodyPlant), "static void A(");
        var (rawEnd, deepEnd, boolEnd) = (MacBodyEnd(MacCode(rawBodyPlant), "static void A("), MacBodyEnd(MacCode(deepBodyPlant), "static void A("), MacBodyEnd(loop, "static string MacBool("));
        check(rawBody == "\n    static void A()\n    {\n        var s = \"\"\"" && rawEnd == (false, 2) && deepEnd == (true, 0) && boolEnd == (true, 0),
            "static pin self-test (P2-53): stated limit: a raw string whose text lines sit at class indentation ends MacBody early, and MacBodyEnd rejects it (two class-indented lines); indented deeper it is accepted, and MacBool ends at its ';'",
            "raw_body=[" + rawBody.Replace("\n", "\\n") + "] raw=" + MacBool(rawEnd.Ends) + "/" + rawEnd.ClassLines + " deep=" + MacBool(deepEnd.Ends) + "/" + deepEnd.ClassLines + " mac_bool=" + MacBool(boolEnd.Ends) + "/" + boolEnd.ClassLines);

        // P2-53: a malformed raw interpolated string fails closed: MacCode throws a FormatException (so a static pin over
        // it is a red, never a silent miscount) for a hole never closed, a hole closed by fewer '}' than the string's '$',
        // a brace run of twice the '$' or more, and a raw interpolated string never closed; a well-formed one does not.
        static bool Throws(string source) { try { MacCode(source); return false; } catch (FormatException) { return true; } }
        var malformed = new[] { "x($$\"\"\"{{y\"\"\"); // z\n", "x($$\"\"\"{{y}\"\"\"); // z\n", "x($$\"\"\"{{{{y}}}}\"\"\"); // z\n", "x($$\"\"\"{{y}} // z\n", "x($\"\"\"{y\n" };
        var wellFormed = "x($$\"\"\"{{y}}{z}\"\"\"); // z\n";
        var wellStripped = Throws(wellFormed) ? "<threw>" : MacCode(wellFormed);
        check(malformed.All(Throws) && wellStripped == "x($$\"\"\"{{y}}{z}\"\"\"); \n",
            "static pin self-test (P2-53): MacCode fails closed (FormatException) on a malformed raw interpolated string: a hole never closed, closed by fewer '}' than its '$', a brace run of twice the '$' or more, or the string never closed; a well-formed one strips as before",
            "threw=[" + string.Join(",", malformed.Select(x => MacBool(Throws(x)))) + "] well=[" + wellStripped.Replace("\n", "\\n") + "]");

        // P2-54: a malformed raw string in a scanned file reds one named check (MacScanName, the FormatException's message
        // as its detail) and MacCodeChecked returns null, so the pins over that file are skipped instead of the oracle
        // throwing; a well-formed file gives that check green and its code.
        var scans = new List<(bool Ok, string Name, string Detail)>();
        var (malformedScan, scanThrew) = ((string?)"<not read>", "");
        try { malformedScan = MacCodeChecked("planted.cs", malformed[0], (scanOk, scanName, scanDetail) => scans.Add((scanOk, scanName, scanDetail))); }
        catch (FormatException failure) { scanThrew = failure.Message; }
        var wellScan = MacCodeChecked("planted.cs", wellFormed, (scanOk, scanName, scanDetail) => scans.Add((scanOk, scanName, scanDetail)));
        check(scanThrew.Length == 0 && malformedScan is null && wellScan == wellStripped && scans.Count == 2
            && !scans[0].Ok && scans[0].Name == MacScanName("planted.cs") && scans[0].Detail.StartsWith("MacCode: a raw interpolated string with", StringComparison.Ordinal)
            && scans[1] == (true, MacScanName("planted.cs"), "") && Count(loop, "MacCode" + "(File.") == 0,
            "static pin self-test (P2-54): a malformed raw interpolated string in a scanned file reds one named check (MacCodeChecked: the scan check, its FormatException as detail) and is skipped, not thrown out of the oracle; a well-formed file gives the check green and its code (no file read past MacCodeChecked)",
            "threw=[" + scanThrew + "] malformed=" + (malformedScan is null ? "<null>" : "[" + malformedScan.Replace("\n", "\\n") + "]") + " well=" + (wellScan is null ? "<null>" : "[" + wellScan.Replace("\n", "\\n") + "]")
            + " checks=[" + string.Join(" ; ", scans.Select(x => MacBool(x.Ok) + " " + x.Name + " " + x.Detail)) + "] file_reads=" + Count(loop, "MacCode" + "(File."));

        // P2-54: the signature reader names a MacBody call over this file's code passed a variable or any non-literal
        // signature (the plant is split so this method's own reading does not see it); a literal one is read as before.
        var callsPlant = "\n    static void P()\n    {\n        a(MacBody" + "(loop, \"static void X(\"));\n        b(MacBody" + "(loop, signature));\n        c(MacBody"
            + "(loop, \"static \" + kind));\n    }\n";
        var plantedCalls = MacBodyCalls(callsPlant);
        check(plantedCalls.Literal.SequenceEqual(new[] { "static void X(" }, StringComparer.Ordinal) && plantedCalls.Variable.SequenceEqual(new[] { "signature", "\"static \" + kind" }, StringComparer.Ordinal),
            "static pin self-test (P2-54): MacBodyCalls reads a literal signature handed to MacBody over this file's code and names one passed a variable or a non-literal expression",
            "literal=[" + string.Join(" ; ", plantedCalls.Literal) + "] variable=[" + string.Join(" ; ", plantedCalls.Variable) + "]");

        // P2-54: stated limit, pinned: MacBodyEnd never counts class-indented lines for an expression-bodied member
        // (ClassLines is 0) and asks only for a ';' at the end of MacBody's body, so a class-indented line inside it (a
        // raw string's text) after a line ending in ';' is accepted although MacBody ended early.
        const string expressionRawPlant = "\n    static string A() => \"\"\"\n        a;\n    b\n    \"\"\";\n    static void B()\n    {\n        b();\n    }\n";
        var expressionRawBody = MacBody(MacCode(expressionRawPlant), "static string A(");
        var expressionRawEnd = MacBodyEnd(MacCode(expressionRawPlant), "static string A(");
        check(expressionRawBody == "\n    static string A() => \"\"\"\n        a;" && expressionRawEnd == (true, 0),
            "static pin self-test (P2-54): stated limit: MacBodyEnd counts no class-indented line for an expression-bodied member, so one cut early by a class-indented raw-string line after a ';' is accepted (True/0)",
            "body=[" + expressionRawBody.Replace("\n", "\\n") + "] end=" + MacBool(expressionRawEnd.Ends) + "/" + expressionRawEnd.ClassLines);

        // P2-55: a malformed raw string in one of the other scanned files reds that file's scan check (every file still
        // read) and skips only the de-DE pin over them (MacOtherGermanCounts returns null), not the pins after it: this
        // method returns early only when this file's own code cannot be read.
        var otherScans = new List<(bool Ok, string Name, string Detail)>();
        var germanPlant = "var c = new " + german + ";\n";
        var plantedOthers = MacOtherGermanCounts(new[] { ("A.cs", germanPlant), ("B.cs", malformed[0]), ("C.cs", germanPlant) }, code => Count(code, german),
            (scanOk, scanName, scanDetail) => otherScans.Add((scanOk, scanName, scanDetail)));
        var wellOthers = MacOtherGermanCounts(new[] { ("A.cs", germanPlant), ("C.cs", germanPlant + germanPlant) }, code => Count(code, german),
            (scanOk, scanName, scanDetail) => otherScans.Add((scanOk, scanName, scanDetail)));
        // P2-56: counted through MacBareReturns ('return ;' too; a lambda's or local function's bare return counted too).
        var earlyReturns = MacBareReturns(MacBody(loop, "static void MacCultureHelpersPinned("));
        check(plantedOthers is null && wellOthers is not null && wellOthers.SequenceEqual(new[] { "A.cs=1", "C.cs=2" }, StringComparer.Ordinal)
            && otherScans.Select(x => x.Ok).SequenceEqual(new[] { true, false, true, true, true }) && otherScans[1].Name == MacScanName("tests/mirror-journal/B.cs") && earlyReturns == 1,
            "static pin self-test (P2-55): a malformed raw string in one of the other scanned files reds its own scan check (the others still read) and skips only the de-DE pin over them (MacOtherGermanCounts null), not the MacBody signature pin or the MacCode self-tests after it (one early return, for this file's own code)",
            "planted=" + (plantedOthers is null ? "<null>" : "[" + string.Join(",", plantedOthers) + "]") + " well=" + (wellOthers is null ? "<null>" : "[" + string.Join(",", wellOthers) + "]")
            + " scans=[" + string.Join(" ; ", otherScans.Select(x => MacBool(x.Ok) + " " + x.Name)) + "] early_returns=" + earlyReturns);

        // P2-55: MacBodyCalls reads each call's argument up to its own closing ')' (parentheses balanced, string and char
        // literals skipped), so a ')' inside a literal neither cuts it nor turns a literal signature into a variable one:
        // a lone literal (spaces before the ')' too) is a literal signature, a literal with a ')' in an expression or a
        // call is named whole as a variable (the plant is split so this method's own reading does not see it).
        var parenPlant = "\n    static void P()\n    {\n        d(MacBody" + "(loop, \"static void Y()\" ));\n        e(MacBody" + "(loop, \"a)\" + b));\n        f(MacBody"
            + "(loop, Sig(\"x)\")));\n        g(MacBody" + "(loop, \"static T Z<T>(\"));\n    }\n";
        var parenCalls = MacBodyCalls(parenPlant);
        check(parenCalls.Literal.SequenceEqual(new[] { "static void Y()", "static T Z<T>(" }, StringComparer.Ordinal) && parenCalls.Variable.SequenceEqual(new[] { "\"a)\" + b", "Sig(\"x)\")" }, StringComparer.Ordinal),
            "static pin self-test (P2-55): MacBodyCalls reads a literal signature containing ')' (a space before the call's ')' too) as a literal, and names a literal with a ')' inside an expression or a call whole as a variable",
            "literal=[" + string.Join(" ; ", parenCalls.Literal) + "] variable=[" + string.Join(" ; ", parenCalls.Variable) + "]");

        // P2-56: MacBodyCalls reads a signature by its value (MacLiteralValue): an escaped, a verbatim ($@ and @$ too), a
        // one-line raw, a hole-free interpolated literal and a lone literal in parentheses are literal signatures; an
        // interpolated literal with a hole (raw too), a \u escape and two parenthesised literals joined are named as
        // variables (the plant is split so this method's own reading does not see it).
        var kindArgs = new[]
        {
            "\"static void E(\\\"q\\\")\"", "@\"static void V(\"\"q\"\")\"", "$@\"static void W(\"", "@$\"static void X(\"", "\"\"\"static void R(\")\"\"\"", "$\"static void I(\"",
            "(\"static void Q(\")", "$\"static {kind}(\"", "\"\\u0041(\"", "(\"a\") + (\"b\")", "$$\"\"\"static {{kind}}(\"\"\" ",
        };
        var kindsPlant = "\n    static void P()\n    {\n" + string.Concat(kindArgs.Select(x => "        k(MacBody" + "(loop, " + x + "));\n")) + "    }\n";
        var kindCalls = MacBodyCalls(kindsPlant);
        check(kindCalls.Literal.SequenceEqual(new[] { "static void E(\"q\")", "static void V(\"q\")", "static void W(", "static void X(", "static void R(\")", "static void I(", "static void Q(" }, StringComparer.Ordinal)
            && kindCalls.Variable.SequenceEqual(new[] { "$\"static {kind}(\"", "\"\\u0041(\"", "(\"a\") + (\"b\")", "$$\"\"\"static {{kind}}(\"\"\"" }, StringComparer.Ordinal),
            "static pin self-test (P2-56): MacBodyCalls reads escaped, verbatim ($@, @$), one-line raw and hole-free interpolated literals and a parenthesised lone literal as literal signatures (by value); stated: an interpolated literal with a hole (raw too), a \\u escape and joined literals are named as variables",
            "literal=[" + string.Join(" ; ", kindCalls.Literal) + "] variable=[" + string.Join(" ; ", kindCalls.Variable) + "]");

        // P2-56: the de-DE pin split (MacGermanChecks): with the other files' counts skipped (a malformed one, null) this
        // file's own part still runs, green or red on its own counts; with them read both parts run.
        var splitSkipped = MacGermanChecks(plantedOthers, null, 0, 3, 2);
        var splitOwnRed = MacGermanChecks(null, null, 1, 3, 2);
        var splitBoth = MacGermanChecks(wellOthers, null, 0, 3, 2);
        check(plantedOthers is null && splitSkipped.Count == 1 && splitSkipped[0] == (true, MacOwnGermanName, "loop_de_de=0 culture_sets=3 in_under_culture=2")
            && splitOwnRed.Count == 1 && !splitOwnRed[0].Ok && splitOwnRed[0].Name == MacOwnGermanName
            && splitBoth.Select(x => MacBool(x.Ok) + " " + x.Name).SequenceEqual(new[] { "True " + MacOwnGermanName, "False " + MacOtherGermanName }, StringComparer.Ordinal) && splitBoth[1].Detail == "A.cs=1 C.cs=2",
            "static pin self-test (P2-56): with a malformed other file (MacOtherGermanCounts null) the de-DE pin's own-file part (loop_de_de, culture_sets, in_under_culture) still runs, red on its own counts; with every other file read both parts run (C.cs=2 red)",
            "skipped=[" + string.Join(" ; ", splitSkipped.Select(x => MacBool(x.Ok) + " " + x.Detail)) + "] own_red=[" + string.Join(" ; ", splitOwnRed.Select(x => MacBool(x.Ok) + " " + x.Detail))
            + "] both=[" + string.Join(" ; ", splitBoth.Select(x => MacBool(x.Ok) + " " + x.Detail)) + "]");

        // P2-56: MacOtherFilesDrift names a present .cs file in neither list and a listed file not present; the bare
        // return count (MacBareReturns) counts 'return ;' and, stated, a lambda's and a local function's bare return, not
        // a return with a value (the plant is split so this method's own count does not see it); and the live gate reads
        // the CLI's reach through CliReachedBreak, not CliReached alone.
        var filesMatch = MacOtherFilesDrift(MacOtherGermanFiles.Concat(MacOtherGermanOut).Reverse());
        var filesOff = MacOtherFilesDrift(new[] { "Program.cs", "MirrorDriftNewChecks.cs", "MirrorDriftLoopChecks.cs", "MirrorDriftAdoptChecks.cs", "MirrorDriftChecks.cs", "MirrorDriftResolveChecks.cs" });
        var returnsPlant = "\n    static void A()\n    {\n        if (a) ret" + "urn;\n        if (b) ret" + "urn ;\n        f(() => { ret" + "urn; });\n        int G() { ret" + "urn 1; }\n    }\n";
        var plantReturns = MacBareReturns(returnsPlant);
        var (breakCalls, resultCalls) = (Count(live, "CliReachedBreak" + "("), Count(live, "CliReached" + "("));
        check(filesMatch.Length == 0 && filesOff.SequenceEqual(new[] { "unlisted=MirrorDriftNewChecks.cs", "missing=MirrorDriftSelectChecks.cs" }, StringComparer.Ordinal)
            && plantReturns == 3 && breakCalls == 1 && resultCalls == 0,
            "static pin self-test (P2-56): MacOtherFilesDrift names an unlisted present file and a missing listed one; MacBareReturns counts a bare return with white space before its ';' and (stated) a lambda's bare return, not a return with a value; the live gate calls CliReachedBreak once and CliReached not directly",
            "match=[" + string.Join(" ; ", filesMatch) + "] off=[" + string.Join(" ; ", filesOff) + "] plant_returns=" + plantReturns + " break_calls=" + breakCalls + " result_calls=" + resultCalls);

        // P2-57: MacLiteralValue evaluates an interpolated literal's brace escapes: '{{' and '}}' are one brace in a
        // regular or verbatim interpolated literal, and in a raw one with N '$' a brace run shorter than N is text; a hole
        // (a lone '{', or a run of N or more in a raw one) and a lone '}' are still null (named as a variable).
        var braceArgs = new[]
        {
            "$\"static void A{{B}}(\"", "$@\"static void C{{(\"", "@$\"static void D}}(\"", "$$\"\"\"static void E{F}(\"\"\"", "$$\"\"\"static void G}(\"\"\"", "$$$\"\"\"H{{I}}(\"\"\"",
            "$\"static {kind}(\"", "$\"a}(\"", "$$\"\"\"static {{kind}}(\"\"\"", "$$\"\"\"a}}(\"\"\"", "$\"a{{{b}}}(\"",
        };
        var braceValues = braceArgs.Select(x => MacLiteralValue(x) ?? "<null>").ToArray();
        check(braceValues.SequenceEqual(new[] { "static void A{B}(", "static void C{(", "static void D}(", "static void E{F}(", "static void G}(", "H{{I}}(", "<null>", "<null>", "<null>", "<null>", "<null>" }, StringComparer.Ordinal),
            "static pin self-test (P2-57): MacLiteralValue reads '{{' and '}}' as one brace in a regular or verbatim interpolated literal and a raw one's brace run shorter than its '$' as text (lone-brace raw text); a hole, a lone '}' and a raw brace run of its '$' or more stay null (named as a variable)",
            "values=[" + string.Join(" ; ", braceValues) + "]");

        // P2-57: MacBareReturns counts no return text inside a string or char literal (regular, verbatim, raw,
        // interpolated, a '"' char literal before a real return), and a malformed raw interpolated string reads -1 (never
        // a pinned count); the plant is split so this method's own count does not see it.
        var literalReturns = "\n    static void A()\n    {\n        var s = \"ret" + "urn;\";\n        var v = @\"ret" + "urn ;\";\n        var r = \"\"\"ret" + "urn;\"\"\";\n"
            + "        var i = $\"{b} ret" + "urn;\";\n        var q = '\"'; if (a) ret" + "urn;\n        var e = \"\\\" ret" + "urn;\";\n    }\n";
        var (literalCount, malformedCount) = (MacBareReturns(literalReturns), MacBareReturns(malformed[0]));
        check(literalCount == 1 && malformedCount == -1,
            "static pin self-test (P2-57): MacBareReturns skips return text inside string and char literals (regular, escaped, verbatim, raw, interpolated) and counts the real bare return after a '\"' char literal; a malformed raw interpolated string reads -1",
            "literal_returns=" + MacNumber(literalCount) + " malformed=" + MacNumber(malformedCount));

        // P2-57: Program.cs (left out of the de-DE file list) is pinned at zero de-DE cultures: MacGermanChecks adds its
        // part when Program.cs was read (green at 0, red otherwise) and skips it when it was not (missing or malformed:
        // MacOtherFilesDrift or its scan check names that).
        var entryZero = MacGermanChecks(null, (0, 0), 0, 3, 2);
        var entryRed = MacGermanChecks(wellOthers, (1, 0), 0, 3, 2);
        var entrySkipped = MacGermanChecks(wellOthers, null, 0, 3, 2);
        check(entryZero.Select(x => MacBool(x.Ok) + " " + x.Name).SequenceEqual(new[] { "True " + MacOwnGermanName, "True " + MacEntryGermanName }, StringComparer.Ordinal) && entryZero[1].Detail == "program_de_de=0 program_culture_sets=0"
            && entryRed.Select(x => MacBool(x.Ok) + " " + x.Name).SequenceEqual(new[] { "True " + MacOwnGermanName, "False " + MacOtherGermanName, "False " + MacEntryGermanName }, StringComparer.Ordinal)
            && entrySkipped.Select(x => x.Name).SequenceEqual(new[] { MacOwnGermanName, MacOtherGermanName }, StringComparer.Ordinal),
            "static pin self-test (P2-57): MacGermanChecks pins Program.cs at zero de-DE cultures (green at 0, red at 1) when it was read, beside the other files' part, and skips that part when it was not",
            "zero=[" + string.Join(" ; ", entryZero.Select(x => MacBool(x.Ok) + " " + x.Detail)) + "] red=[" + string.Join(" ; ", entryRed.Select(x => MacBool(x.Ok) + " " + x.Detail))
            + "] skipped=[" + string.Join(" ; ", entrySkipped.Select(x => MacBool(x.Ok) + " " + x.Name)) + "]");

        // P2-58: MacBareReturns counts a bare return inside an interpolation hole (a lambda's there, regular and raw
        // interpolated literals) and none in a literal inside a hole (the plant is split so this method's own count does
        // not see it).
        var holeReturns = "\n    static void A()\n    {\n        var h = $\"{F(() => { ret" + "urn; })}\";\n        var w = $$\"\"\"{{G(() => { ret" + "urn ; })}}\"\"\";\n"
            + "        var n = $\"{F(\"ret" + "urn;\")} {'}'}\";\n    }\n";
        var holeCount = MacBareReturns(holeReturns);
        check(holeCount == 2,
            "static pin self-test (P2-58): MacBareReturns counts a bare return inside an interpolation hole (regular and raw interpolated, a lambda's there) and none inside a literal or char literal within a hole",
            "hole_returns=" + MacNumber(holeCount));

        // P2-58: the char-literal skip is one helper (MacCharLiteralEnd: defined once, called by MacCodeInto and
        // MacBodyCalls; MacBareReturns reads through MacCodeInto itself), no copy of its loop left in this file's code.
        // P2-59: copies counted by MacCharCopies (the quote test first or last in the condition).
        // P2-67: MacRawStringLines calls it too (its literal scan), so four mentions.
        // P2-68: bump rule: helper_mentions counts each 'MacCharLiteralEnd(' text in this file's code (its definition
        // and each call); a new caller bumps the pinned count by one and is named in the check name, a caller's
        // new option (as MacRawStringLines' verbatim) does not. P2-70: the scan is MacLiteralLines since the split.
        // P2-75: MacNameLiterals (MacStaleTagNames' line read) calls it too, so five mentions.
        // P2-77: MacOpenLiteral (MacStaleTagNames' open-literal scan) calls it too, so six mentions.
        // P2-78: these checks also run on core and core-windows (scripts/verify.ps1 runs this project there), not on
        // the macOS leg alone, so a bump is read on all three.
        var (charHelper, charCopies) = (Count(loop, "MacCharLiteralEnd" + "("), MacCharCopies(loop));
        check(charHelper == 6 && charCopies == 1,
            "static pin (P2-58): the char-literal skip is one helper, MacCharLiteralEnd (defined once, called by"
            + " MacCodeInto, MacBodyCalls, MacLiteralLines, MacNameLiterals and MacOpenLiteral; MacBareReturns reads"
            + " through MacCodeInto), with no copy of its loop",
            "helper_mentions=" + MacNumber(charHelper) + " loop_copies=" + MacNumber(charCopies));

        // P2-58: Program.cs' culture sets (CurrentCulture =) pinned at zero beside its de-DE count (MacGermanChecks).
        var (entrySets, entrySetRed) = (MacGermanChecks(null, (0, 0), 0, 3, 2), MacGermanChecks(null, (0, 1), 0, 3, 2));
        var setPlant = "class P { static void Main() { CultureInfo.Current" + "Culture = c; Thread.CurrentThread.Current" + "Culture = c; if (CultureInfo.Current" + "Culture == c) { } } }";
        var plantSets = MacEntryCultureSets(setPlant);
        check(entrySets.Count == 2 && entrySets[1] == (true, MacEntryGermanName, "program_de_de=0 program_culture_sets=0")
            && entrySetRed.Count == 2 && entrySetRed[1] == (false, MacEntryGermanName, "program_de_de=0 program_culture_sets=1") && plantSets == 2,
            "static pin self-test (P2-58): MacGermanChecks pins Program.cs' current-culture sets at zero beside its de-DE count (green at 0, red at 1), and the count reads a CultureInfo and a thread receiver, not a '==' comparison",
            "entry=[" + string.Join(" ; ", entrySets.Concat(entrySetRed).Select(x => MacBool(x.Ok) + " " + x.Detail)) + "] plant_sets=" + MacNumber(plantSets));

        // P2-58: the file's top header (the comment before the class) names the all-OS CliReachedBreak note, and the
        // literal signatures MacBodyCalls reads are described as hole-free interpolated literals in every comment and name.
        var header = raw[..Math.Max(0, raw.IndexOf("static class " + "MirrorDriftLoopChecks", StringComparison.Ordinal))];
        var braceFree = Count(raw, "brace" + "-free");
        check(header.Contains("CliReachedBreak", StringComparison.Ordinal) && header.Contains("every OS", StringComparison.Ordinal),
            "static pin (P2-58): the file's top header names the all-OS CliReachedBreak note (it decides the CLI's reach on every OS and fails closed)",
            "header_cli_reached_break=" + MacBool(header.Contains("CliReachedBreak", StringComparison.Ordinal)) + " header_every_os=" + MacBool(header.Contains("every OS", StringComparison.Ordinal)));
        check(braceFree == 0,
            "static pin (P2-58): MacBodyCalls' literal signatures are described as hole-free interpolated literals ('{{' escapes read as text) in every comment and check name",
            "old_wording_mentions=" + MacNumber(braceFree));

        // P2-59: the culture-set regexes are one field each (MacEntryCultureSetPattern for Program.cs, read through
        // MacEntryCultureSets by the live count and the self-tests here; MacOwnCultureSetPattern for this file): their
        // two declarations are the only culture-set regex text in this file's code (no inline copy).
        // P2-60: copies counted by MacSetPatternCopies (written verbatim or raw, and as a regular string).
        var setCopies = MacSetPatternCopies(loop);
        var helpersBody = MacBody(loop, "static void MacCultureHelpersPinned(");
        // P2-61: bump rule: entry_set_calls counts each 'MacEntryCultureSets(' text in this method's code (a call, or
        // an unsplit plant); a new one bumps the pinned count by one, a plant split before its '(' does not.
        var entrySetCalls = Count(helpersBody, "MacEntryCultureSets" + "(");
        check(setCopies == (2, 0) && entrySetCalls == 14,
            "static pin (P2-59): the Program.cs culture-set regex is one field (MacEntryCultureSetPattern) read through MacEntryCultureSets by the live count and its self-tests, and this file's own sets one narrower field (MacOwnCultureSetPattern): no inline copy of either",
            "pattern_texts=" + MacNumber(setCopies.Verbatim) + " regular_texts=" + MacNumber(setCopies.Regular) + " entry_set_calls=" + MacNumber(entrySetCalls));

        // P2-59: a planted copy edit (the P2-58 pattern, which reads no UI or default-thread set) reds both: with it
        // MacEntryCultureSets misreads its own plant and reads -1, so the live Program.cs part is red on a Program.cs
        // with no set, and the self-test over the planted kinds is red; with the field both are green.
        // P2-61: an intentional split copy of the P2-58 pattern (split so MacSetPatternCopies does not count it).
        const string editedSetPattern = @"\bCurrent" + "Culture" + "\\s*=(?!=)";
        const string programNoSet = "static class P { static void Main() { } }";
        var (fieldLive, editedLive) = (MacGermanChecks(null, (0, MacEntryCultureSets(programNoSet)), 0, 3, 2), MacGermanChecks(null, (0, MacEntryCultureSets(programNoSet, editedSetPattern)), 0, 3, 2));
        var kindPlant = string.Join(" ", MacEntryCultureSetKinds.Concat(MacEntryCultureNotSets));
        var (fieldPlant, editedPlant) = (MacEntryCultureSets(kindPlant), MacEntryCultureSets(kindPlant, editedSetPattern));
        check(fieldLive.Count == 2 && fieldLive[1].Ok && fieldPlant == MacEntryCultureSetKinds.Length && editedLive.Count == 2 && !editedLive[1].Ok && editedPlant != MacEntryCultureSetKinds.Length,
            "static pin self-test (P2-59): a planted copy edit of the Program.cs culture-set regex (the P2-58 pattern) reds both the live Program.cs part (MacEntryCultureSets reads -1 when its regex misreads its plant) and the self-test over the planted sets; the field reads the plant and a Program.cs with no set green",
            "field_live=" + MacBool(fieldLive[1].Ok) + " field_plant=" + MacNumber(fieldPlant) + " edited_live=" + MacBool(editedLive.Count == 2 && editedLive[1].Ok) + " edited_detail=[" + (editedLive.Count == 2 ? editedLive[1].Detail : "") + "] edited_plant=" + MacNumber(editedPlant));

        // P2-59: CurrentUICulture, DefaultThreadCurrentCulture, DefaultThreadCurrentUICulture and a thread's culture
        // (Thread.CurrentThread.CurrentCulture and CurrentUICulture) sets are each counted once in Program.cs (one planted
        // alone reds its part), and a '==' comparison, a read and a '=>' property are not.
        var kindCounts = MacEntryCultureSetKinds.Select(x => MacEntryCultureSets(x)).ToArray();
        var notCounts = MacEntryCultureNotSets.Select(x => MacEntryCultureSets(x)).ToArray();
        var kindReds = MacEntryCultureSetKinds.Select(x => MacGermanChecks(null, (0, MacEntryCultureSets(x)), 0, 3, 2)).ToArray();
        const string kindsName = "static pin self-test (P2-59): Program.cs' culture-set count reads one CurrentCulture,"
            + " CurrentUICulture, DefaultThreadCurrentCulture, DefaultThreadCurrentUICulture,"
            + " Thread.CurrentThread.CurrentCulture and Thread.CurrentThread.CurrentUICulture set each and a"
            + " CultureInfo.CurrentCulture '??=' set (P2-60) (each planted alone reds the Program.cs part), and no '=='"
            + " comparison, read or '=>' property";
        check(kindCounts.All(x => x == 1) && notCounts.All(x => x == 0) && kindReds.All(x => x.Count == 2 && !x[1].Ok && x[1].Detail == "program_de_de=0 program_culture_sets=1"),
            kindsName,
            "kinds=[" + string.Join(",", kindCounts.Select(x => MacNumber(x))) + "] not_sets=[" + string.Join(",", notCounts.Select(x => MacNumber(x))) + "] reds=[" + string.Join(",", kindReds.Select(x => MacBool(x.Count == 2 && !x[1].Ok))) + "]");

        // P2-59: stated difference: this file's own sets are read by the narrower MacOwnCultureSetPattern (C#
        // CultureInfo.CurrentCulture sets only: UnderCulture's two and the P2-49 reset), Program.cs' by the wider
        // MacEntryCultureSetPattern. Over this file's code the wider one reads exactly one more, the fake's PowerShell set
        // of [Globalization.CultureInfo]::CurrentCulture (a raw string's text); over the planted kinds the narrower reads
        // only the CultureInfo.CurrentCulture set.
        var (ownSets, wideSets) = (System.Text.RegularExpressions.Regex.Matches(loop, MacOwnCultureSetPattern).Count, MacEntryCultureSets(loop));
        var ownKinds = MacEntryCultureSetKinds.Select(x => System.Text.RegularExpressions.Regex.Matches(x, MacOwnCultureSetPattern).Count).ToArray();
        check(ownSets == 3 && wideSets == ownSets + 1 && ownKinds.SequenceEqual(new[] { 1, 0, 0, 0, 0, 0, 1 }),
            "static pin (P2-59): this file's own culture sets are pinned through the narrower MacOwnCultureSetPattern (CultureInfo.CurrentCulture only, three), Program.cs' through the wider MacEntryCultureSetPattern, which reads one more here (the fake's PowerShell culture set) and every planted kind",
            "own_sets=" + MacNumber(ownSets) + " wide_sets=" + MacNumber(wideSets) + " own_kinds=[" + string.Join(",", ownKinds.Select(x => MacNumber(x))) + "]");

        // P2-59: MacBareReturns counts no return inside a comment (line, doc and block comments, a block comment inside
        // an interpolation hole too), and its P2-56 comment states it (the plant is split so this method's own count does
        // not see it).
        var commentReturns = "\n    static void A()\n    {\n        // ret" + "urn;\n        /// ret" + "urn ;\n        /* ret" + "urn; */ if (a) ret" + "urn;\n"
            + "        var h = $\"{F(/* ret" + "urn; */ 1)}\";\n    }\n";
        var commentCount = MacBareReturns(commentReturns);
        var rawLf = raw.Replace("\r\n", "\n");
        var returnsAt = rawLf.IndexOf("\n    static int MacBareReturns" + "(", StringComparison.Ordinal);
        var returnsDocAt = returnsAt < 0 ? -1 : rawLf.LastIndexOf("\n\n", returnsAt, StringComparison.Ordinal);
        var returnsDoc = returnsDocAt < 0 ? "" : rawLf[returnsDocAt..returnsAt];
        var docStated = returnsDoc.Contains("P2-56", StringComparison.Ordinal) && returnsDoc.Contains("inside a comment", StringComparison.Ordinal);
        check(commentCount == 1 && docStated,
            "static pin self-test (P2-59): MacBareReturns skips a return inside a comment (line, doc, block, and a block comment in an interpolation hole) and counts the real one after a block comment; its P2-56 comment states it",
            "comment_returns=" + MacNumber(commentCount) + " doc_stated=" + MacBool(docStated));

        // P2-59: the char-copy pin (MacCharCopies) finds a copy of the char-literal skip's loop condition with the quote
        // test first ('&&' after it) and with it last (')' after it), planted (split so this file's own count does not see
        // them); this file's code keeps one, MacCharLiteralEnd's own.
        var quoteFirst = "for (; s[i] != '\\" + "'' && s[i] != '\\n'; i++) { }";
        var quoteLast = "while (i < s.Length && s[i] != '\\n' && s[i] != '\\" + "'') i++;";
        var (firstCopies, lastCopies, liveCopies) = (MacCharCopies(quoteFirst), MacCharCopies(quoteLast), MacCharCopies(loop));
        check(firstCopies == 1 && lastCopies == 1 && liveCopies == 1,
            "static pin self-test (P2-59): the char-copy pin finds a copy of the char-literal loop condition written with the quote test first and one written with it last before ')' (planted), and this file's code keeps one (MacCharLiteralEnd's)",
            "quote_first=" + MacNumber(firstCopies) + " quote_last=" + MacNumber(lastCopies) + " live=" + MacNumber(liveCopies));

        // P2-60: the no-inline-copy pin (MacSetPatternCopies) finds a culture-set regex copy written as a regular
        // (non-verbatim) string, its backslash doubled, as well as one written verbatim or raw (planted, split at
        // 'Culture' so this file's own count does not see them); stated limit: a copy split there by concatenation is
        // not found.
        var regularCopy = MacSetPatternCopies("var p = \"\\\\bCurrent" + "Culture" + "\\\\s*=(?![=>])\";");
        var verbatimCopy = MacSetPatternCopies("var p = @\"\\bCurrent" + "Culture" + "\\s*=(?![=>])\";");
        var rawCopy = MacSetPatternCopies("var p = \"\"\"\\bCurrent" + "Culture" + "\\s*=(?![=>])\"\"\";");
        var splitCopy = MacSetPatternCopies("var p = @\"\\bCurrent" + "Culture\" + @\"" + "\\s*=(?![=>])\";");
        check(regularCopy == (0, 1) && verbatimCopy == (1, 0) && rawCopy == (1, 0) && splitCopy == (0, 0),
            "static pin self-test (P2-60): the no-inline-copy pin finds a culture-set regex copy written as a regular"
            + " string (backslash doubled), a verbatim one and a raw one (planted); stated limit: a copy split by"
            + " concatenation after 'Culture' is not found",
            "regular=" + MacNumber(regularCopy.Verbatim) + "/" + MacNumber(regularCopy.Regular) + " verbatim=" + MacNumber(verbatimCopy.Verbatim) + "/" + MacNumber(verbatimCopy.Regular)
            + " raw=" + MacNumber(rawCopy.Verbatim) + "/" + MacNumber(rawCopy.Regular) + " split=" + MacNumber(splitCopy.Verbatim) + "/" + MacNumber(splitCopy.Regular));

        // P2-60: compound culture sets ('??=', and any other compound assignment, which no CultureInfo property
        // compiles with) are counted in Program.cs by MacEntryCultureSetPattern; this file's own narrower pattern
        // counts a CultureInfo.CurrentCulture '??=' and no other compound set; a '??' read is a set for neither.
        var compoundSets = new[] { "CultureInfo.Current" + "Culture ??= c;", "Thread.CurrentThread.Current" + "UICulture??=c;", "CultureInfo.DefaultThreadCurrent" + "Culture += c;" };
        var compoundNot = "var r = CultureInfo.Current" + "Culture ?? c;";
        var compoundEntry = compoundSets.Select(x => MacEntryCultureSets(x)).ToArray();
        var compoundOwn = compoundSets.Select(x => System.Text.RegularExpressions.Regex.Matches(x, MacOwnCultureSetPattern).Count).ToArray();
        var (notEntry, notOwn) = (MacEntryCultureSets(compoundNot), System.Text.RegularExpressions.Regex.Matches(compoundNot, MacOwnCultureSetPattern).Count);
        check(compoundEntry.SequenceEqual(new[] { 1, 1, 1 }) && compoundOwn.SequenceEqual(new[] { 1, 0, 0 }) && notEntry == 0 && notOwn == 0,
            "static pin self-test (P2-60): Program.cs' culture-set count reads a '??=' set (CultureInfo and thread"
            + " receivers) and another compound set once each, this file's own count a CultureInfo.CurrentCulture '??='"
            + " only, and neither a '??' read",
            "entry=[" + string.Join(",", compoundEntry.Select(x => MacNumber(x))) + "] own=[" + string.Join(",", compoundOwn.Select(x => MacNumber(x))) + "] not_entry=" + MacNumber(notEntry) + " not_own=" + MacNumber(notOwn));

        // P2-60: MacEntryCultureSets' gate reads its own plants (MacEntryCultureGateSets, MacEntryCultureGateNotSets),
        // one per kind and disjoint from the self-test plants (MacEntryCultureSetKinds, MacEntryCultureNotSets), and
        // not the self-test plants themselves.
        var gateUsesOwn = Count(loop, "MacEntryCultureGateSets" + ".All(") == 1 && Count(loop, "MacEntryCultureGateNotSets" + ".All(") == 1;
        var gateUsesTests = Count(loop, "MacEntryCultureSetKinds" + ".All(") + Count(loop, "MacEntryCultureNotSets" + ".All(");
        var gateDisjoint = !MacEntryCultureGateSets.Intersect(MacEntryCultureSetKinds, StringComparer.Ordinal).Any() && !MacEntryCultureGateNotSets.Intersect(MacEntryCultureNotSets, StringComparer.Ordinal).Any();
        // P2-61: one gate plant per kind (MacOnePerKind over the kinds, receiver/property/operator), not equal lengths.
        var gateKinds = MacOnePerKind(MacCultureSetKindsOf(MacEntryCultureGateSets), MacCultureSetKindsOf(MacEntryCultureSetKinds))
            && MacOnePerKind(MacCultureNotSetKindsOf(MacEntryCultureGateNotSets), MacCultureNotSetKindsOf(MacEntryCultureNotSets));
        check(gateUsesOwn && gateUsesTests == 0 && gateDisjoint && gateKinds,
            "static pin (P2-60): MacEntryCultureSets' gate reads its own plants (one set per kind and as many non-sets),"
            + " disjoint from the self-test plants, not the self-test plants",
            "gate_own=" + MacBool(gateUsesOwn) + " gate_tests=" + MacNumber(gateUsesTests) + " disjoint=" + MacBool(gateDisjoint) + " kinds=" + MacBool(gateKinds)
            + " gate_kinds=[" + string.Join(",", MacCultureSetKindsOf(MacEntryCultureGateSets)) + "] test_kinds=[" + string.Join(",", MacCultureSetKindsOf(MacEntryCultureSetKinds))
            + "] gate_not=[" + string.Join(",", MacCultureNotSetKindsOf(MacEntryCultureGateNotSets)) + "] test_not=[" + string.Join(",", MacCultureNotSetKindsOf(MacEntryCultureNotSets)) + "]");

        // P2-60: the live Program.cs count calls MacEntryCultureSets with the field: the call site reads it over
        // program with no pattern handed (once, in the entry counts beside the de-DE count) and the parameter's default
        // is the field; a planted call site handing a pattern, or a planted default other than the field, is red.
        // P2-61: read with white space removed (Squeezed), so a reformatted entry-counts expression is still found.
        static string Squeezed(string text) => System.Text.RegularExpressions.Regex.Replace(text, @"\s+", "");
        static bool LiveSetCall(string body, string code) => Count(Squeezed(body), "(Count(program,german),MacEntryCultureSets" + "(program))") == 1
            && Count(Squeezed(body), "MacEntryCultureSets" + "(program,") == 0
            && Count(Squeezed(code), "staticintMacEntryCultureSets" + "(stringcode,stringpattern=MacEntryCultureSetPattern)") == 1;
        const string plantCall = "var e = program is null ? null : (Count(program, german), MacEntryCultureSets" + "(program));";
        const string plantPatternCall = "var e = program is null ? null : (Count(program, german), MacEntryCultureSets" + "(program, edited));";
        const string plantDeclaration = "static int MacEntryCultureSets" + "(string code, string pattern = MacEntryCultureSetPattern)";
        const string plantOtherDefault = "static int MacEntryCultureSets" + "(string code, string pattern = MacOwnCultureSetPattern)";
        var (liveCall, plantedCall, plantedPattern, plantedDefault) = (LiveSetCall(helpersBody, loop), LiveSetCall(plantCall, plantDeclaration),
            LiveSetCall(plantPatternCall, plantDeclaration), LiveSetCall(plantCall, plantOtherDefault));
        check(liveCall && plantedCall && !plantedPattern && !plantedDefault,
            "static pin (P2-60): the live Program.cs culture-set count calls MacEntryCultureSets over program with the"
            + " field (call site read: no pattern handed, the default the field), and a planted call site handing a pattern"
            + " or another default is red",
            "live=" + MacBool(liveCall) + " planted=" + MacBool(plantedCall) + " planted_pattern=" + MacBool(plantedPattern) + " planted_default=" + MacBool(plantedDefault));

        // P2-60: the char-copy pin also finds a reversed quote test (the quote on the left of '!='), planted; this
        // file's code still keeps one copy (MacCharLiteralEnd's).
        var reversed = MacCharCopies("for (; '\\" + "'' != s[i] && s[i] != '\\n'; i++) { }");
        check(reversed == 1 && MacCharCopies(loop) == 1,
            "static pin self-test (P2-60): the char-copy pin finds a copy of the char-literal loop condition written with"
            + " the quote on the left of '!=' (planted), and this file's code keeps one (MacCharLiteralEnd's)",
            "reversed=" + MacNumber(reversed) + " live=" + MacNumber(MacCharCopies(loop)));

        // P2-60: the MacBareReturns doc comment is at most 120 columns wide (no line past 120 characters), and the
        // MacOwnGermanName declaration is spaced like the other names (' = ' before its literal).
        var docWidest = returnsDoc.Split('\n').Max(x => x.Length);
        var (ownNameSpaced, ownNameTight) = (Count(raw, "MacOwnGermanName = " + "\"static"), Count(raw, "MacOwnGermanName =" + "\"static"));
        check(returnsDoc.Length > 0 && docWidest <= 120 && ownNameSpaced == 1 && ownNameTight == 0,
            "static pin (P2-60): the MacBareReturns doc comment is reflowed to 120 columns and MacOwnGermanName is declared"
            + " with ' = '",
            "doc_widest=" + MacNumber(docWidest) + " own_name_spaced=" + MacNumber(ownNameSpaced) + " own_name_tight=" + MacNumber(ownNameTight));

        // P2-61: every comment block naming P2-60 and later (MacCommentTags; the culture-set pattern header among them)
        // is at most 120 columns wide: no line past 120 characters (MacWideTaggedComments); a planted tagged block with
        // a 121-character line is found, the same line in an untagged block is not. P2-62: scope stated: tagged blocks
        // only (P2-62 tags too); untagged blocks are not read, and some run past 120 columns (the P2-56 block is
        // one of them).
        var wideLine = "    // " + new string('w', 114);
        var widePlant = "a();\n    // P2-6" + "1: tagged\n" + wideLine + "\nb();\n" + wideLine + "\n";
        var (wideLive, widePlanted) = (MacWideTaggedComments(raw), MacWideTaggedComments(widePlant));
        check(wideLine.Length == 121 && wideLive.Length == 0 && widePlanted.SequenceEqual(new[] { 3 }),
            "static pin (P2-61): every comment block naming P2-60 and later (MacCommentTags; the culture-set pattern header"
            + " included) is reflowed to 120 columns (P2-62: tagged blocks only); a planted tagged block with a"
            + " 121-character line is found, an untagged one is not",
            "wide_lines=[" + string.Join(",", wideLive.Select(x => MacNumber(x))) + "] planted=[" + string.Join(",", widePlanted.Select(x => MacNumber(x))) + "]");

        // P2-61: the gate-kinds pin's self-test: a planted gate that drops the compound kind and repeats the thread
        // CurrentUICulture kind in its slot has the self-test plants' length but is red (MacOnePerKind); the same kinds
        // reordered and written another way are green; a planted non-set list that repeats '==' for '??' is red.
        var droppedKind = new[] { "CultureInfo.Current" + "Culture = a;", "CultureInfo.Current" + "UICulture = a;", "CultureInfo.DefaultThreadCurrent" + "Culture = a;",
            "CultureInfo.DefaultThreadCurrent" + "UICulture = a;", "t.Current" + "Culture = a;", "t.Current" + "UICulture = a;", "u.Current" + "UICulture = a;" };
        var everyKind = new[] { "CultureInfo.Current" + "Culture ??= a;", "t.Current" + "UICulture = a;", "t.Current" + "Culture = a;", "CultureInfo.DefaultThreadCurrent" + "UICulture = a;",
            "CultureInfo.DefaultThreadCurrent" + "Culture = a;", "CultureInfo.Current" + "UICulture = a;", "CultureInfo.Current" + "Culture = a;" };
        var droppedNot = new[] { "if (t.Current" + "Culture == a) { }", "var r = t.Current" + "Culture;", "CultureInfo Current" + "Culture => a;", "if (t.Current" + "UICulture == a) { }" };
        var testKinds = MacCultureSetKindsOf(MacEntryCultureSetKinds);
        var (droppedOk, everyOk, droppedNotOk) = (MacOnePerKind(MacCultureSetKindsOf(droppedKind), testKinds), MacOnePerKind(MacCultureSetKindsOf(everyKind), testKinds),
            MacOnePerKind(MacCultureNotSetKindsOf(droppedNot), MacCultureNotSetKindsOf(MacEntryCultureNotSets)));
        check(droppedKind.Length == MacEntryCultureSetKinds.Length && !droppedOk && everyOk && droppedNot.Length == MacEntryCultureNotSets.Length && !droppedNotOk,
            "static pin self-test (P2-61): the gate-kinds pin proves one gate set per kind (receiver/property/operator): a"
            + " planted gate of the same length that drops the '??=' kind for a repeat is red, every kind reordered is"
            + " green, and a non-set list repeating '==' for '??' is red",
            "dropped=" + MacBool(droppedOk) + " every=" + MacBool(everyOk) + " dropped_not=" + MacBool(droppedNotOk) + " dropped_kinds=[" + string.Join(",", MacCultureSetKindsOf(droppedKind))
            + "] test_kinds=[" + string.Join(",", testKinds) + "]");

        // P2-61: editedSetPattern carries a one-line comment right above it saying it is an intentional split copy, and
        // the P2-59 kinds check's name mentions the '??=' kind it reads (MacEntryCultureSetKinds' compound plant).
        var editedAbove = MacCommentAbove(raw, "const string edited" + "SetPattern = ");
        var editedNote = editedAbove.Split('\n')[^1];
        check(editedNote.Contains("intentional split copy", StringComparison.Ordinal) && kindsName.Contains("'??='", StringComparison.Ordinal),
            "static pin (P2-61): editedSetPattern carries a one-line comment stating it is an intentional split copy, and"
            + " the P2-59 kinds check's name mentions '??='",
            "edited_note=[" + editedNote + "] kinds_name_compound=" + MacBool(kindsName.Contains("'??='", StringComparison.Ordinal)));

        // P2-61: LiveSetCall reads the entry-counts call site with white space ignored, so a reformatted call (line
        // break and spaces inside the call) is found, and a reformatted call handing a pattern is still red.
        const string plantReformatted = "var e = program is null ? null\n            : ( Count(program,german),\n                MacEntryCultureSets" + "( program ) );";
        const string plantReformattedPattern = "var e = program is null ? null\n            : (Count(program, german), MacEntryCultureSets" + "(\n                program, edited));";
        var (reformatted, reformattedPattern) = (LiveSetCall(plantReformatted, plantDeclaration), LiveSetCall(plantReformattedPattern, plantDeclaration));
        check(reformatted && !reformattedPattern,
            "static pin self-test (P2-61): the live call-site pin (LiveSetCall) tolerates white-space reformatting of the"
            + " entry-counts expression: a planted reformatted call is found, a reformatted one handing a pattern is red",
            "reformatted=" + MacBool(reformatted) + " reformatted_pattern=" + MacBool(reformattedPattern));

        // P2-61: the entry-call count (entry_set_calls, pinned in the P2-59 no-inline-copy check) carries its bump
        // rule in the comment right above it.
        var bumpAbove = MacCommentAbove(raw, "var entrySet" + "Calls = ");
        check(bumpAbove.Contains("bump rule", StringComparison.Ordinal),
            "static pin (P2-61): the pinned entry-call count (MacEntryCultureSets calls in this method) states its bump"
            + " rule in the comment right above it",
            "comment_above=[" + bumpAbove.Replace("\n", "\\n") + "]");

        // P2-61: stated limit, with a self-test: a deconstruction set ('(CultureInfo.CurrentCulture, x) = ...', any
        // receiver) is not read by MacEntryCultureSetPattern (no '=' right after the property), and the pattern header
        // states it.
        // P2-62: the planted pair is the field MacEntryCultureDeconstructions.
        var deconstructions = MacEntryCultureDeconstructions.Select(x => MacEntryCultureSets(x)).ToArray();
        var patternHeader = MacCommentAbove(raw, "const string MacOwn" + "CultureSetPattern = ");
        check(deconstructions.All(x => x == 0) && patternHeader.Contains("deconstruction", StringComparison.Ordinal),
            "static pin self-test (P2-61): stated limit: a deconstruction culture set ((CultureInfo.CurrentCulture, x) ="
            + " ...) is not counted by Program.cs' culture-set pattern (planted: zero), and the pattern header states it",
            "deconstructions=[" + string.Join(",", deconstructions.Select(x => MacNumber(x))) + "] header_states=" + MacBool(patternHeader.Contains("deconstruction", StringComparison.Ordinal)));

        // P2-62: the deconstruction statement is pinned against the planted pair (MacEntryCultureDeconstructions): the
        // pattern header quotes each plant's form ('(...) = ...', read through MacCommentText so a wrapped form is
        // found), and neither pattern reads either plant (this file's own narrower one too, as the header states).
        var deconstructionForms = MacEntryCultureDeconstructions.Select(x => x[..(x.IndexOf(") = ", StringComparison.Ordinal) + 4)] + "...").ToArray();
        var unstatedForms = deconstructionForms.Where(x => !MacCommentText(patternHeader).Contains(x, StringComparison.Ordinal)).ToArray();
        var ownDeconstructions = MacEntryCultureDeconstructions.Select(x => System.Text.RegularExpressions.Regex.Matches(x, MacOwnCultureSetPattern).Count).ToArray();
        check(MacEntryCultureDeconstructions.Length == 2 && unstatedForms.Length == 0 && deconstructions.All(x => x == 0) && ownDeconstructions.All(x => x == 0),
            "static pin (P2-62): the deconstruction statement is pinned against the planted pair: the culture-set pattern"
            + " header quotes both planted forms ((CultureInfo.CurrentCulture, x) = ... and (x,"
            + " Thread.CurrentThread.CurrentUICulture) = ...), and neither Program.cs' nor this file's own pattern reads"
            + " either",
            "unstated=[" + string.Join(" ; ", unstatedForms) + "] entry=[" + string.Join(",", deconstructions.Select(x => MacNumber(x))) + "] own=[" + string.Join(",", ownDeconstructions.Select(x => MacNumber(x))) + "]");

        // P2-62: the P2-59 kinds check's name is compared with every planted kind (MacKindsUnnamed), not only '??=': it
        // names each kind of MacEntryCultureSetKinds; a planted name dropping DefaultThreadCurrentUICulture, the thread
        // CurrentCulture or the '??=' operator names that plant alone.
        // P2-63: stated: exact wording is required (MacKindsUnnamed): a kind counts as named only when the name spells
        // its mention as written (the bare property, Thread.CurrentThread.CurrentCulture, CultureInfo.CurrentCulture
        // '??=' quoted), so a rewording that still means the kind reds this pin until the mention is spelled again.
        // P2-64: the drops are read through MacKindsAlterations (each with the plant it must read, found by name).
        var unnamedKinds = MacKindsUnnamed(kindsName, MacEntryCultureSetKinds);
        var kindsAltered = MacKindsAlterations(kindsName, MacEntryCultureSetKinds);
        var (dropDefault, dropThread, dropCompound) = (kindsAltered[0].Got, kindsAltered[1].Got, kindsAltered[2].Got);
        check(unnamedKinds.Length == 0 && kindsAltered[..3].All(x => x.Want.Length == 1 && x.Got.SequenceEqual(x.Want, StringComparer.Ordinal)),
            "static pin self-test (P2-62): the P2-59 kinds check's name names every planted culture-set kind (receiver,"
            + " property and operator), and a planted name dropping one kind (DefaultThreadCurrentUICulture, the thread"
            + " CurrentCulture, the '??=' operator) names that plant alone",
            "unnamed=[" + string.Join(" ; ", unnamedKinds) + "] drop_default=[" + string.Join(" ; ", dropDefault) + "] drop_thread=[" + string.Join(" ; ", dropThread)
            + "] drop_compound=[" + string.Join(" ; ", dropCompound) + "]");

        // P2-62: the width pin's scope is stated: it reads tagged blocks only (untagged blocks, the P2-56 one among
        // them, still run past 120 columns), so no comment or check name here calls 120 the width of the whole file.
        var widthScope = MacCommentText(MacCommentAbove(raw, "var wide" + "Line = "));
        var widthClaims = Count(raw, "file's " + "comment width") + Count(raw, "file's " + "width");
        var untaggedWide = MacUntaggedWide(raw);
        check(widthClaims == 0 && widthScope.Contains("tagged blocks only", StringComparison.Ordinal),
            "static pin (P2-62): the comment-width pin states its scope (tagged blocks only) and nothing in this file calls"
            + " 120 the comment width of the whole file",
            "width_claims=" + MacNumber(widthClaims) + " scope_stated=" + MacBool(widthScope.Contains("tagged blocks only", StringComparison.Ordinal)) + " untagged_wide=" + MacNumber(untaggedWide));

        // P2-62: no line of a comment block naming P2-60 and later (MacCommentTags) is a one-word wrap tail
        // (MacOneWordTails); a planted tagged block whose last line is one word is found, the same line in an untagged
        // block is not.
        // P2-64: the name reads 'P2-60 and later' (MacCommentTags), so a new tag leaves it current.
        var tailPlant = "a();\n    // P2-6" + "2: a tagged block whose last line is\n    // alone.\nb();\n    // an untagged block, its last line\n    // alone.\n";
        var (tailsLive, tailsPlanted) = (MacOneWordTails(raw), MacOneWordTails(tailPlant));
        check(tailsLive.Length == 0 && tailsPlanted.SequenceEqual(new[] { 3 }),
            "static pin (P2-62): no comment line in a block naming P2-60 and later (MacCommentTags) is a one-word wrap tail"
            + " ('only.', 'equals.', 'those.'); a planted tagged block ending in a one-word line is found, an untagged one"
            + " is not",
            "one_word_lines=[" + string.Join(",", tailsLive.Select(x => MacNumber(x))) + "] planted=[" + string.Join(",", tailsPlanted.Select(x => MacNumber(x))) + "]");

        // P2-63: the untagged wide count (MacUntaggedWide) is asserted against the width pin's statement: it stands
        // while untagged blocks still run past 120 columns and is removed once none does; a planted pair of wide lines
        // (one tagged, one untagged) reads one, the tagged line alone reads zero.
        var untaggedStated = MacCommentText(MacCommentAbove(raw, "var width" + "Scope = ")).Contains("still run past 120 columns", StringComparison.Ordinal);
        var (untaggedPlanted, taggedOnlyPlanted) = (MacUntaggedWide(widePlant), MacUntaggedWide("a();\n    // P2-6" + "1: tagged\n" + wideLine + "\n"));
        check(untaggedStated == (untaggedWide > 0) && untaggedPlanted == 1 && taggedOnlyPlanted == 0,
            "static pin (P2-63): the untagged wide comment count is asserted: above zero while the width pin states that"
            + " untagged blocks still run past 120 columns, zero once that statement is removed; a planted untagged wide"
            + " line reads one, a tagged one zero",
            "untagged_wide=" + MacNumber(untaggedWide) + " stated=" + MacBool(untaggedStated) + " planted=" + MacNumber(untaggedPlanted) + " tagged_only=" + MacNumber(taggedOnlyPlanted));

        // P2-63: every tag from P2-60 on that opens a comment line in the macOS helpers region (MacHelpersRegion) is in
        // MacCommentTags (MacUnlistedTags), so a new tag's blocks come under the width and one-word pins; a planted
        // block tagged P2-99 and a P2-98 in a tag run are named until the list holds them, a P2-59 line is not read.
        var helpersRegion = MacHelpersRegion(raw);
        var unlistedLive = MacUnlistedTags(helpersRegion, MacCommentTags);
        var tagPlant = "a();\n    // P2-9" + "9: a planted block\n    // its second line\nb();\n    // P2-6" + "2/P2-9" + "8: a run\n    // P2-5" + "9: an older tag\n";
        var (unlistedPlanted, listedPlanted) = (MacUnlistedTags(tagPlant, MacCommentTags), MacUnlistedTags(tagPlant, MacCommentTags.Append("P2-99").Append("P2-98")));
        check(helpersRegion.Contains("static readonly string[] MacComment" + "Tags = ", StringComparison.Ordinal) && unlistedLive.Length == 0
            && unlistedPlanted.SequenceEqual(new[] { "P2-99", "P2-98" }, StringComparer.Ordinal) && listedPlanted.Length == 0,
            "static pin (P2-63): every P2-NN tag (P2-60 on) opening a comment line in the macOS helpers region is in"
            + " MacCommentTags; a planted P2-99 block (and a P2-98 in a tag run) without a tag-list entry is named, with"
            + " the entry it is not",
            "region_found=" + MacBool(helpersRegion.Length > 0) + " unlisted=[" + string.Join(",", unlistedLive) + "] planted=[" + string.Join(",", unlistedPlanted) + "] listed=["
            + string.Join(",", listedPlanted) + "] tags=[" + string.Join(",", MacCommentTags) + "]");

        // P2-63: MacOneWordTails exempts a one-token line that is no word: one with no letter or digit ('// }',
        // '// ---'), a label (ending in ':') and a URL; planted in a tagged block, none is found and the one-word tails
        // after them ('alone.', 'columns).', 'x].', '120.', a backticked word) still are.
        var exemptPlant = "a();\n    // P2-6" + "2: a tagged block with non-word lines\n    // }\n    // ---\n    // Oracles:\n    // https://example.com/a\n    // alone.\n    // columns).\n    // x].\n    // 120.\n    // `x`.\n";
        var exemptFound = MacOneWordTails(exemptPlant);
        check(exemptFound.SequenceEqual(new[] { 7, 8, 9, 10, 11 }),
            "static pin self-test (P2-63): MacOneWordTails exempts non-word one-token lines in a tagged block ('// }', '//"
            + " ---', a lone label 'Oracles:', a URL) and still finds the one-word wrap tails after them ('alone.',"
            + " 'columns).', 'x].', '120.', a backticked word)",
            "found=[" + string.Join(",", exemptFound.Select(x => MacNumber(x))) + "] expected=[7,8,9,10,11]");

        // P2-63: MacKindsUnnamed's exact-wording requirement is stated in the comment right above the kinds-name check
        // and planted: the name reworded (the '??=' operator unquoted, the thread's CurrentCulture in words) reads that
        // plant as unnamed although the kind is still meant.
        var kindsAbove = MacCommentText(MacCommentAbove(raw, "var unnamed" + "Kinds = "));
        // P2-64: read through MacKindsAlterations too (the plant each rewording must read found by name, not index).
        var (unquotedKinds, wordedKinds) = (kindsAltered[3].Got, kindsAltered[4].Got);
        check(kindsAbove.Contains("exact wording", StringComparison.Ordinal) && kindsAltered[3..].All(x => x.Want.Length == 1 && x.Got.SequenceEqual(x.Want, StringComparer.Ordinal)),
            "static pin self-test (P2-63): the kinds-name check states MacKindsUnnamed's exact-wording requirement right"
            + " above it, and a reworded name (the '??=' operator unquoted, the thread's CurrentCulture in words) reads"
            + " that plant as unnamed",
            "stated=" + MacBool(kindsAbove.Contains("exact wording", StringComparison.Ordinal)) + " unquoted=[" + string.Join(" ; ", unquotedKinds) + "] worded=["
            + string.Join(" ; ", wordedKinds) + "]");

        // P2-64: no check name spells a stale list of comment tags from P2-60 (MacStaleTagNames): a list names every
        // MacCommentTags tag in order, or the name reads 'P2-60 and later'; planted, a list ending at P2-62 is named,
        // the full list and 'and later' are not.
        var staleLive = MacStaleTagNames(raw, MacCommentTags);
        var stalePlant = "a(\n            \"static pin (x): a block naming P2-6" + "0, P2-61 or P2-62 is read\",\n            \"static pin (y): a block naming P2-6" + "0 and later is read\",\n"
            + "            \"static pin (z): a block naming " + string.Join(", ", MacCommentTags[..^1]) + " or " + MacCommentTags[^1] + " is read\",\n    // a comment naming P2-6" + "0 or P2-61\n";
        var stalePlanted = MacStaleTagNames(stalePlant, MacCommentTags);
        check(staleLive.Length == 0 && stalePlanted.SequenceEqual(new[] { "naming P2-6" + "0, P2-61 or P2-62" }, StringComparer.Ordinal),
            "static pin (P2-64): no check name spells a stale list of comment tags from P2-60 (each list names every"
            + " MacCommentTags tag, or the name reads 'P2-60 and later'); a planted name listing up to P2-62 is found, a"
            + " full list, 'and later' and a comment are not",
            "stale=[" + string.Join(" ; ", staleLive) + "] planted=[" + string.Join(" ; ", stalePlanted) + "]");

        // P2-64: MacUnlistedTags' older-tag scope (P2-60 and up) is self-tested beside its stated reason: the helper's
        // comment states the reason and this plant; a planted P2-59 block is not read, a P2-60 one after it is.
        var unlistedAbove = MacCommentText(MacCommentAbove(raw, "static string[] MacUnlisted" + "Tags("));
        var olderPlant = "a();\n    // P2-5" + "9: an older block\n    // its second line\nb();\n    // P2-6" + "0: a newer block\n";
        var (olderAlone, olderAndNewer) = (MacUnlistedTags(olderPlant[..olderPlant.IndexOf("b();", StringComparison.Ordinal)], Array.Empty<string>()), MacUnlistedTags(olderPlant, Array.Empty<string>()));
        var olderStated = unlistedAbove.Contains("predate the width and one-word pins", StringComparison.Ordinal) && unlistedAbove.Contains("a planted P2-59 block", StringComparison.Ordinal);
        check(olderStated && olderAlone.Length == 0 && olderAndNewer.SequenceEqual(new[] { "P2-60" }, StringComparer.Ordinal),
            "static pin self-test (P2-64): MacUnlistedTags reads tags from P2-60 on: its comment states why (older tags"
            + " predate the width and one-word pins) beside this plant; a planted P2-59 block is not read with no tag"
            + " listed, a P2-60 block after it is",
            "stated=" + MacBool(olderStated) + " older=[" + string.Join(",", olderAlone) + "] older_and_newer=[" + string.Join(",", olderAndNewer) + "]");

        // P2-64: the kinds self-tests find each kind by name (MacKindsNamed through MacKindsAlterations), not by an
        // index into MacEntryCultureSetKinds: the same plants reversed read the same plant for every altered name.
        var kindsReversed = MacKindsAlterations(kindsName, Enumerable.Reverse(MacEntryCultureSetKinds).ToArray());
        check(kindsReversed.All(x => x.Want.Length == 1 && x.Got.SequenceEqual(x.Want, StringComparer.Ordinal)),
            "static pin self-test (P2-64): the kinds-name self-tests find each planted kind by name, so the plants reversed"
            + " still read DefaultThreadCurrentUICulture, the thread CurrentCulture and CultureInfo.CurrentCulture '??=' as"
            + " the one unnamed kind of each altered name",
            string.Join(" ; ", kindsReversed.Select(x => "got=[" + string.Join(",", x.Got) + "] want=[" + string.Join(",", x.Want) + "]")));

        // P2-64: a lone identifier line ('MacBody.', 'MacCommentTags') stays a one-word wrap tail, as stated next to
        // OneWord (MacOneWordTails): planted in a tagged block, both lines are found.
        var tailsAbove = MacCommentText(MacCommentAbove(raw, "static int[] MacOne" + "WordTails("));
        var identifierPlant = "a();\n    // P2-6" + "4: a tagged block whose last lines are\n    // MacBody.\n    // MacCommentTags\n";
        var identifierFound = MacOneWordTails(identifierPlant);
        var identifierStated = tailsAbove.Contains("lone identifier", StringComparison.Ordinal) && tailsAbove.Contains("'MacBody.'", StringComparison.Ordinal);
        check(identifierStated && identifierFound.SequenceEqual(new[] { 3, 4 }),
            "static pin self-test (P2-64): a lone identifier line ('MacBody.', 'MacCommentTags') in a tagged block stays a"
            + " one-word wrap tail, as stated next to OneWord, and planted both are found",
            "stated=" + MacBool(identifierStated) + " found=[" + string.Join(",", identifierFound.Select(x => MacNumber(x))) + "] expected=[3,4]");

        // P2-65: comment blocks are read for stale tag lists too (MacStaleTagComments, wrapped lines joined), so the
        // P2-61 and P2-62 blocks read 'P2-60 and later'; planted, a list after 'naming', one wrapped across two lines
        // and one after 'names' are found, 'and later' and the full MacCommentTags list in a comment are not.
        var staleCommentsLive = MacStaleTagComments(raw, MacCommentTags);
        var staleCommentPlant = "a();\n    // a block naming P2-6" + "0 or P2-61 is read\nb();\n    // a block naming P2-6" + "0,\n    // P2-61 or P2-62 is read\nc();\n"
            + "    // a block that names P2-6" + "0 or P2-61\nd();\n    // a block naming P2-6" + "0 and later\n    // a block naming " + string.Join(", ", MacCommentTags[..^1]) + " or "
            + MacCommentTags[^1] + "\n";
        var staleCommentsPlanted = MacStaleTagComments(staleCommentPlant, MacCommentTags);
        var staleCommentsWanted = new[] { "naming P2-6" + "0 or P2-61", "naming P2-6" + "0, P2-61 or P2-62", "names P2-6" + "0 or P2-61" };
        check(staleCommentsLive.Length == 0 && staleCommentsPlanted.SequenceEqual(staleCommentsWanted, StringComparer.Ordinal),
            "static pin (P2-65): no comment block spells a stale list of comment tags from P2-60 (the P2-61 and P2-62"
            + " blocks read 'P2-60 and later'); planted, a stale list after 'naming', one wrapped across two comment lines"
            + " and one after 'names' are found, 'and later' and the full list are not",
            "stale=[" + string.Join(" ; ", staleCommentsLive) + "] planted=[" + string.Join(" ; ", staleCommentsPlanted) + "]");

        // P2-65: a check name's stale tag list is read after 'tagged' (and 'names', 'named', 'tags') as after 'naming'
        // (MacStaleTagNames through MacStaleTagRun); planted, a name tagging P2-60 then P2-61 is found, one reading
        // 'and later' is not.
        var taggedPlant = "a(\n            \"static pin (w): a block tagged P2-6" + "0 or P2-61 is read\",\n            \"static pin (v): a block tagged P2-6" + "0 and later is read\",\n";
        var taggedPlanted = MacStaleTagNames(taggedPlant, MacCommentTags);
        check(taggedPlanted.SequenceEqual(new[] { "tagged P2-6" + "0 or P2-61" }, StringComparer.Ordinal),
            "static pin self-test (P2-65): a check name's stale tag list is read after 'tagged' as after 'naming'"
            + " (MacStaleTagRun); a planted name tagging P2-60 then P2-61 is found, one reading 'and later' is not",
            "planted=[" + string.Join(" ; ", taggedPlanted) + "]");

        // P2-65: MacKindsNamed refuses a text that opens two plants or more: the CultureInfo.CurrentCulture property
        // alone opens both its plain and its '??=' plant (planted overlap) and reads none; each full set text reads its
        // one plant (the texts split before 'Culture', as the plants are).
        var overlapText = "CultureInfo.Current" + "Culture";
        var overlapOpened = MacEntryCultureSetKinds.Count(x => x.Replace(" ", "", StringComparison.Ordinal).StartsWith(overlapText, StringComparison.Ordinal));
        var (overlapNamed, overlapSet, overlapCompound) = (MacKindsNamed(MacEntryCultureSetKinds, overlapText), MacKindsNamed(MacEntryCultureSetKinds, overlapText + "="),
            MacKindsNamed(MacEntryCultureSetKinds, overlapText + "??="));
        check(overlapOpened == 2 && overlapNamed.Length == 0 && overlapSet.Length == 1 && overlapCompound.Length == 1,
            "static pin self-test (P2-65): MacKindsNamed refuses a text that opens two planted kinds (the"
            + " CultureInfo.CurrentCulture property alone opens its plain and its '??=' plant: none read), and each full"
            + " set text reads its one plant",
            "opened=" + MacNumber(overlapOpened) + " named=[" + string.Join(" ; ", overlapNamed) + "] set=[" + string.Join(" ; ", overlapSet) + "] compound=[" + string.Join(" ; ", overlapCompound) + "]");

        // P2-65: the culture-set pattern header warns that an unsplit culture-set literal in a string (a check name, a
        // detail, a plant) is counted by the own and wide culture-set pins; planted, a check name holding one reads one
        // set for each pattern, the same text in a comment none (MacCode strips comments before both counts).
        var literalHeader = MacCommentText(MacCommentAbove(raw, "const string MacOwn" + "CultureSetPattern = "));
        var literalWarned = literalHeader.Contains("unsplit culture-set literal", StringComparison.Ordinal);
        var literalPlants = new[] { MacCode("check(true, \"a name: CultureInfo.Current" + "Culture = c\", \"\");\n"), MacCode("// a comment: CultureInfo.Current" + "Culture = c\n") };
        var literalOwn = literalPlants.Select(x => System.Text.RegularExpressions.Regex.Matches(x, MacOwnCultureSetPattern).Count).ToArray();
        var literalWide = literalPlants.Select(x => MacEntryCultureSets(x)).ToArray();
        check(literalWarned && literalOwn.SequenceEqual(new[] { 1, 0 }) && literalWide.SequenceEqual(new[] { 1, 0 }),
            "static pin (P2-65): the culture-set pattern header warns that an unsplit culture-set literal in a string"
            + " (check name, detail, plant) is counted by the own and wide culture-set pins; planted, a check name holding"
            + " one reads one set for each, a comment none (stripped)",
            "warned=" + MacBool(literalWarned) + " own=[" + string.Join(",", literalOwn.Select(x => MacNumber(x))) + "] wide=[" + string.Join(",", literalWide.Select(x => MacNumber(x))) + "]");

        // P2-66: a stale list opening at a later tag (P2-61 then P2-62 after 'naming', or every tag but P2-60) is read
        // by MacStaleTagRun as a list from P2-60 is, in a comment block and in a check name; planted, both are found,
        // the full MacCommentTags list and an older list (P2-14 then P2-16 after 'naming') are not.
        var laterPlant = "a();\n    // a block naming P2-6" + "1 or P2-62 is read\nb();\n    // a block naming " + string.Join(", ", MacCommentTags[1..^1]) + " or " + MacCommentTags[^1]
            + "\nc();\n    // a block naming P2-1" + "4 or P2-16\nd();\n    // a block naming " + string.Join(", ", MacCommentTags[..^1]) + " or " + MacCommentTags[^1] + "\n";
        var laterWanted = new[] { "naming P2-6" + "1 or P2-62", "naming " + string.Join(", ", MacCommentTags[1..^1]) + " or " + MacCommentTags[^1] };
        var (laterComments, laterNames) = (MacStaleTagComments(laterPlant, MacCommentTags), MacStaleTagNames("a(\n            \"static pin (w): a block naming P2-6" + "1 or P2-62 is read\",\n", MacCommentTags));
        check(laterComments.SequenceEqual(laterWanted, StringComparer.Ordinal) && laterNames.SequenceEqual(laterWanted[..1], StringComparer.Ordinal),
            "static pin self-test (P2-66): a stale tag list opening at a later tag (P2-61 then P2-62 after 'naming', every"
            + " tag but P2-60) is read by MacStaleTagRun in a comment and in a check name; the full list and an older list"
            + " (P2-14 then P2-16) are not",
            "comments=[" + string.Join(" ; ", laterComments) + "] names=[" + string.Join(" ; ", laterNames) + "]");

        // P2-66: stated limit, pinned: a verb-free list, or one after another verb, is not read (MacStaleTagRun's
        // comment says why); planted, a verb-free list of three tags and a list after 'reads' are not found.
        var runAbove = MacCommentText(MacCommentAbove(raw, "const string MacStaleTag" + "Run = "));
        var freePlant = "a();\n    // the P2-6" + "0, P2-61 or P2-62 blocks are read\nb();\n    // a block that reads P2-6" + "0 or P2-61\n";
        var freeFound = MacStaleTagComments(freePlant, MacCommentTags);
        var freeStated = runAbove.Contains("a verb-free list", StringComparison.Ordinal) && runAbove.Contains("another verb", StringComparison.Ordinal);
        check(freeStated && freeFound.Length == 0,
            "static pin self-test (P2-66): a verb-free tag list and one after another verb ('reads') are not read as stale"
            + " lists, a limit MacStaleTagRun's comment states; planted, neither is found",
            "stated=" + MacBool(freeStated) + " found=[" + string.Join(" ; ", freeFound) + "]");

        // P2-66: the culture-literal warning cites what happened instead of its old parenthesis: the relay353 kind
        // lookup texts (P2-64) counted as culture sets until split, with the green run 47309113459.
        var lookupOld = literalHeader.Contains("a kind-lookup text once was on Windows", StringComparison.Ordinal);
        var lookupCited = literalHeader.Contains("relay353", StringComparison.Ordinal) && literalHeader.Contains("47309113459", StringComparison.Ordinal);
        check(!lookupOld && lookupCited,
            "static pin (P2-66): the culture-literal warning no longer reads '(a kind-lookup text once was on Windows)' and"
            + " cites relay353 and run 47309113459 instead",
            "old=" + MacBool(lookupOld) + " cited=" + MacBool(lookupCited));

        // P2-66: MacStaleTagComments skips the lines of a multi-line raw string (MacStringLines), so a script line
        // that looks like a comment opens no comment block; planted, a stale list on such a line is not found and the
        // same list in a real comment after the closer is; no line of the macOS helpers region is read as raw.
        var rawCommentPlant = "const string S = \"\"\"\n    // a script naming P2-6" + "0 or P2-61\n    \"\"\";\n    // a comment naming P2-6" + "0 or P2-61\n";
        var rawFound = MacStaleTagComments(rawCommentPlant, MacCommentTags);
        var (regionRaw, fileRaw) = (MacRawStringLines(helpersRegion).Count(x => x), MacRawStringLines(raw).Count(x => x));
        check(rawFound.SequenceEqual(new[] { "naming P2-6" + "0 or P2-61" }, StringComparer.Ordinal) && helpersRegion.Length > 0 && regionRaw == 0 && fileRaw > 0,
            "static pin self-test (P2-66): MacStaleTagComments skips raw-string lines that look like comments; planted, a"
            + " stale list inside a raw string is not found, the same list in a comment after it is, and no macOS helpers"
            + " line is read as raw",
            "found=[" + string.Join(" ; ", rawFound) + "] region_raw=" + MacNumber(regionRaw) + " file_raw=" + MacNumber(fileRaw));

        // P2-67: MacRawStringLines reads a raw-string opener after another literal on its line, and a verbatim string
        // ending in three quotes (its escaped quote, then its closer, on a line of their own) opens nothing; planted,
        // the raw string's script line and closer are read as raw and no line after the verbatim string is.
        var openerPlant = "var s = \"a\" + \"\"\"\n    // a script naming P2-6" + "0 or P2-61\n    \"\"\";\nb();\nvar v = @\"a\n    \"\"\"\n    + b;\n"
            + "    // a comment naming P2-6" + "0 or P2-61\n";
        var openerRaw = MacRawStringLines(openerPlant).Select((x, i) => (Raw: x, Line: i)).Where(x => x.Raw).Select(x => x.Line).ToArray();
        var openerFound = MacStaleTagComments(openerPlant, MacCommentTags);
        check(openerRaw.SequenceEqual(new[] { 1, 2 }) && openerFound.Length == 1,
            "static pin self-test (P2-67): MacRawStringLines reads a raw-string opener after another literal on its line,"
            + " and a verbatim string ending in three quotes opens nothing; planted, the script line and closer are raw"
            + " (lines 1 and 2, 0-based), no line after the verbatim string is",
            "raw_lines=[" + string.Join(",", openerRaw.Select(x => MacNumber(x))) + "] found=[" + string.Join(" ; ", openerFound) + "]");

        // P2-67: MacTaggedCommentLines (so MacOneWordTails), MacUntaggedWide and MacStaleTagNames skip the lines of a
        // multi-line raw string (MacStringLines) as MacStaleTagComments does; planted in a raw string, a tagged
        // block ending in a one-word line, an untagged wide line and a check-name line holding a stale list are not
        // read, and the same lines with the raw string's quote runs cut to two are.
        var readersLines = "    // P2-6" + "1: a tagged script line\n    // alone.\n    x\n    // " + new string('w', 120) + "\n"
            + "    \"static pin (w): a block naming P2-6" + "0 or P2-61 is read\",\n";
        var (readersRaw, readersCode) = ("const string S = \"\"\"\n" + readersLines + "    \"\"\";\n", "const string S = \"\"\n" + readersLines + "    \"\";\n");
        var readersRead = new[] { readersRaw, readersCode }
            .Select(x => new[] { MacTaggedCommentLines(x).Length, MacOneWordTails(x).Length, MacUntaggedWide(x), MacStaleTagNames(x, MacCommentTags).Length }).ToArray();
        check(readersRead[0].All(x => x == 0) && readersRead[1].SequenceEqual(new[] { 2, 1, 1, 1 }),
            "static pin self-test (P2-67): MacTaggedCommentLines, MacOneWordTails, MacUntaggedWide and MacStaleTagNames"
            + " skip raw-string lines (MacStringLines); planted in a raw string, a tagged block, its one-word tail, an"
            + " untagged wide line and a stale check-name list read nothing, outside one they read 2, 1, 1 and 1",
            "raw=[" + string.Join(",", readersRead[0].Select(x => MacNumber(x))) + "] code=[" + string.Join(",", readersRead[1].Select(x => MacNumber(x))) + "]");

        // P2-67: the comment above MacStaleTagNames states the lists it reads in one sentence (a MacStaleTagRun list
        // opening at P2-60 or any later tag), not with a P2-66 fragment after the P2-64 and P2-65 sentences.
        var namesAbove = MacCommentText(MacCommentAbove(raw, "static string[] MacStale" + "TagNames("));
        var namesOne = namesAbove.Contains("opening at P2-60 or any later tag", StringComparison.Ordinal) && !namesAbove.Contains("P2-66: and one", StringComparison.Ordinal);
        check(namesOne,
            "static pin (P2-67): the comment above MacStaleTagNames states the lists it reads (opening at P2-60 or any"
            + " later tag) in one sentence, with no 'P2-66: and one' fragment",
            "one_sentence=" + MacBool(namesOne));

        // P2-67: the MacStaleTagRun const and MacRawStringLines (signature to closing brace) are wrapped at 125
        // columns; the count reads -1 when either is not found. P2-70: the scan is MacLiteralLines since the split.
        var fileLines = raw.Replace("\r\n", "\n").Split('\n');
        var (runAt, scanAt) = (Array.FindIndex(fileLines, x => x.Contains("const string MacStaleTag" + "Run = ", StringComparison.Ordinal)),
            Array.FindIndex(fileLines, x => x.Contains("static bool[] MacLiteral" + "Lines(", StringComparison.Ordinal)));
        var runEnd = runAt < 0 ? -1 : Array.FindIndex(fileLines, runAt, x => x.TrimEnd().EndsWith(';'));
        var scanEnd = scanAt < 0 ? -1 : Array.FindIndex(fileLines, scanAt, x => x.TrimEnd() == "    }");
        var codeWide = runEnd < 0 || scanEnd < 0 ? -1 : fileLines[runAt..(runEnd + 1)].Concat(fileLines[scanAt..(scanEnd + 1)]).Count(x => x.Length > 125);
        check(codeWide == 0,
            "static pin (P2-67): the MacStaleTagRun const and the string-line scan MacLiteralLines (signature to closing"
            + " brace) are wrapped at 125 columns",
            "wide=" + MacNumber(codeWide) + " run_lines=" + MacNumber(runEnd - runAt + 1) + " scan_lines=" + MacNumber(scanEnd - scanAt + 1));

        // P2-68: the comment readers skip the lines of a multi-line verbatim string (@"...) as they skip a raw one's;
        // planted in a verbatim string, a tagged block, its one-word tail, an untagged wide line and a stale comment
        // list read nothing, and with the string closed on its opener line they read 2, 1, 1 and 1. P2-69: the
        // doubled-quote check-name plant (read 0 both ways) is replaced by the interpolation-hole plant below, the one
        // way a check-name line lies in a verbatim string's span.
        var verbatimLines = "    // P2-6" + "1: a tagged script line naming P2-6" + "0 or P2-61\n    // alone.\n    x\n    // "
            + new string('w', 120) + "\n";
        var (verbatimString, verbatimCode) = ("const string S = @\"\n" + verbatimLines + "    \";\n",
            "const string S = \"\";\n" + verbatimLines + "    \"\";\n");
        var verbatimRead = new[] { verbatimString, verbatimCode }
            .Select(x => new[]
            {
                MacTaggedCommentLines(x).Length, MacOneWordTails(x).Length, MacUntaggedWide(x),
                MacStaleTagComments(x, MacCommentTags).Length,
            }).ToArray();
        check(verbatimRead[0].All(x => x == 0) && verbatimRead[1].SequenceEqual(new[] { 2, 1, 1, 1 }),
            "static pin self-test (P2-68): MacTaggedCommentLines, MacOneWordTails, MacUntaggedWide and MacStaleTagComments"
            + " skip the lines of a multi-line verbatim string; planted in one, a tagged block, its one-word tail, an"
            + " untagged wide line and a stale comment list read nothing, outside one 2, 1, 1 and 1 (P2-69:"
            + " MacStaleTagNames is planted in an interpolation hole)",
            "verbatim=[" + string.Join(",", verbatimRead[0].Select(x => MacNumber(x))) + "] code=["
            + string.Join(",", verbatimRead[1].Select(x => MacNumber(x))) + "]");

        // P2-68: MacUnlistedTags skips the lines of a multi-line raw or verbatim string as the comment readers do;
        // planted, a P2-99 tag opening a script line inside either reads nothing, the same line after a closed string
        // is named.
        var unlistedLine = "    // P2-9" + "9: a tagged script line\n";
        var unlistedRead = new[]
        {
            "const string S = \"\"\"\n" + unlistedLine + "    \"\"\";\n", "const string S = @\"\n" + unlistedLine + "    \";\n",
            "const string S = \"\";\n" + unlistedLine,
        }.Select(x => string.Join(",", MacUnlistedTags(x, MacCommentTags))).ToArray();
        check(unlistedRead.SequenceEqual(new[] { "", "", "P2-9" + "9" }, StringComparer.Ordinal),
            "static pin self-test (P2-68): MacUnlistedTags skips multi-line raw and verbatim string lines; planted, a P2-99"
            + " script line inside either is not named, the same line after a closed string is",
            "raw=[" + unlistedRead[0] + "] verbatim=[" + unlistedRead[1] + "] code=[" + unlistedRead[2] + "]");

        // P2-68: the comment readers (MacWideTaggedComments, MacTaggedCommentLines, MacOneWordTails, MacUntaggedWide,
        // MacUnlistedTags, MacStaleTagNames and MacStaleTagComments, signature to closing brace or ';') are wrapped at
        // 125 columns; the count reads -1 when one is not found.
        var readerSignatures = new[]
        {
            "static int[] MacWideTagged" + "Comments(", "static (int Number, string Line)[] MacTaggedComment" + "Lines(", "static int[] MacOneWord" + "Tails(",
            "static int MacUntagged" + "Wide(", "static string[] MacUnlisted" + "Tags(", "static string[] MacStaleTag" + "Names(",
            "static string[] MacStaleTag" + "Comments(", "static string MacName" + "Literals(",
            "static string MacOpenLiteral" + "Text(", "static (int From, int To) MacOpen" + "Literal(",
            "static (int Head, string Text) MacHol" + "der(",
        };
        // P2-69: read through MacSpanWidths (self-tested below with a planted 126-column reader line).
        // P2-76: MacNameLiterals (MacStaleTagNames' line read) joins the span.
        // P2-77: MacOpenLiteralText (MacStaleTagNames' multi-line continuation read) joins it too.
        // P2-78: MacOpenLiteral (its open-literal scan) and MacHolder (the holder read MacWideNames and
        // MacWideHeldNames share) join it as well: eleven spans.
        var (readersWide, readerSpans) = MacSpanWidths(fileLines, readerSignatures);
        check(readersWide == 0 && readerSpans.Length == 11 && readerSpans.All(x => x > 0),
            "static pin (P2-68, P2-76, P2-77, P2-78): the comment readers MacWideTaggedComments, MacTaggedCommentLines,"
            + " MacOneWordTails, MacUntaggedWide, MacUnlistedTags, MacStaleTagNames and MacStaleTagComments and the"
            + " name reads MacNameLiterals, MacOpenLiteralText, MacOpenLiteral and MacHolder (signature to closing"
            + " brace or ';') are wrapped at 125 columns (eleven spans)",
            "wide=" + MacNumber(readersWide) + " spans=[" + string.Join(",", readerSpans.Select(x => MacNumber(x))) + "]");

        // P2-68: the pinned char-helper count (helper_mentions, in the P2-58 one-helper check) carries its bump rule in
        // the comment right above it, as the entry-call count does (P2-61).
        var charAbove = MacCommentAbove(raw, "var (char" + "Helper, charCopies) = ");
        check(charAbove.Contains("bump rule", StringComparison.Ordinal),
            "static pin (P2-68): the pinned char-helper count (MacCharLiteralEnd mentions) states its bump rule in the"
            + " comment right above it",
            "comment_above=[" + charAbove.Replace("\n", "\\n") + "]");

        // P2-69: the string-line read every comment reader and MacUnlistedTags take is named for both kinds it reads:
        // MacStringLines (defined once) is called once in each of the five readers holding the read, and the only
        // verbatim option left in this file's code is the one MacStringLines hands to MacLiteralLines (P2-70).
        var stringReaders = new[]
        {
            "static (int Number, string Line)[] MacTaggedComment" + "Lines(", "static int MacUntagged" + "Wide(",
            "static string[] MacUnlisted" + "Tags(", "static string[] MacStaleTag" + "Names(",
            "static string[] MacStaleTag" + "Comments(",
        };
        var stringCalls = MacSpans(fileLines, stringReaders)
            .Select(x => x?.Sum(line => Count(line, "MacString" + "Lines(")) ?? -1).ToArray();
        var stringDefined = Count(loop, "static bool[] MacString" + "Lines(");
        var verbatimLeft = Count(loop, "verbatim: " + "true");
        check(stringCalls.All(x => x == 1) && stringDefined == 1 && verbatimLeft == 1,
            "static pin (P2-69): the comment readers and MacUnlistedTags read string lines through MacStringLines (raw and"
            + " verbatim), called once in each of the five readers holding the read; the one verbatim option left is"
            + " its own",
            "calls=[" + string.Join(",", stringCalls.Select(x => MacNumber(x))) + "] defined=" + MacNumber(stringDefined)
            + " verbatim_options=" + MacNumber(verbatimLeft));

        // P2-69: a string's closing line is read whole as inside, stated above MacStringLines: each reader reads a line
        // by its opening text, which lies in the string there, so code after the closer on that line opens no comment;
        // planted, a verbatim string's closing line (a tagged comment after its closer) is inside and its tag is not
        // read, the tagged line after it is.
        var closingPlant = "var v = @\"a\n    b\"; // P2-9" + "9: a tail\n    // P2-9" + "8: after\n";
        var closingInside = MacStringLines(closingPlant).Select((x, i) => (Inside: x, Line: i))
            .Where(x => x.Inside).Select(x => x.Line).ToArray();
        var closingTags = MacUnlistedTags(closingPlant, MacCommentTags);
        var closingAbove = MacCommentText(MacCommentAbove(raw, "static bool[] MacString" + "Lines("));
        var closingStated = closingAbove.Contains("closing line is read whole", StringComparison.Ordinal);
        check(closingStated && closingInside.SequenceEqual(new[] { 1 }) && closingTags.SequenceEqual(new[] { "P2-9" + "8" }),
            "static pin self-test (P2-69): a string's closing line is read whole as inside (stated above MacStringLines);"
            + " planted, a verbatim string's closing line is inside, a tag after its closer is not read, the next line's is",
            "stated=" + MacBool(closingStated) + " inside=[" + string.Join(",", closingInside.Select(x => MacNumber(x)))
            + "] tags=[" + string.Join(",", closingTags) + "]");

        // P2-69: a check-name line ('"static pin' opening it) lies in a multi-line verbatim string's span only inside
        // an interpolation hole. P2-70: such a hole line is read as code (MacStringLines reads a hole of a multi-line
        // interpolated verbatim string apart from its text, stated above MacStaleTagNames), so a check name there is
        // read: planted, a stale list on a hole line reads 1, as in a call's arguments. The same string's text line
        // after a hole stays inside (its P2-99 tag is not named, the P2-98 line after the string is), and a hole line
        // of a multi-line raw interpolated string is read as code too (P2-71, MacRawHoles; planted: lines 1 and 3
        // inside), no longer a stated limit.
        var holeLine = "            \"static pin (w): a block naming P2-6" + "0 or P2-61 is read\")";
        var holeRead = new[] { "var s = $@\"{(\n" + holeLine + "}\";\n", "var s = F((\n" + holeLine + ");\n" }
            .Select(x => MacStaleTagNames(x, MacCommentTags).Length).ToArray();
        var holeText = "var s = $@\"{(\n    a)}\n    // P2-9" + "9: text\n    \";\n    // P2-9" + "8: after\n";
        var holeRaw = "var r = $\"\"\"\n    {(\n    a)}\n    \"\"\";\n";
        var (holeInside, holeRawInside) = (MacStringLines(holeText), MacStringLines(holeRaw));
        var holeLines = new[] { holeInside, holeRawInside }
            .Select(x => string.Join(",", x.Select((inside, i) => (Inside: inside, Line: i)).Where(y => y.Inside)
                .Select(y => MacNumber(y.Line)))).ToArray();
        var holeTags = MacUnlistedTags(holeText, MacCommentTags);
        var holeAbove = MacCommentText(MacCommentAbove(raw, "static string[] MacStale" + "TagNames("));
        var holeStated = holeAbove.Contains("hole line is read as code", StringComparison.Ordinal)
            && !holeAbove.Contains("read as inside, so a check name", StringComparison.Ordinal);
        check(holeStated && holeRead.SequenceEqual(new[] { 1, 1 }) && holeLines.SequenceEqual(new[] { "2,3", "1,3" })
            && holeTags.SequenceEqual(new[] { "P2-9" + "8" }),
            "static pin self-test (P2-70): a line opening in an interpolation hole of a multi-line verbatim string is"
            + " read as code (stated above MacStaleTagNames); planted, a stale list there reads 1 as in a call, the"
            + " string's text line after the hole stays inside, and a raw interpolated string's hole is code (P2-71)",
            "stated=" + MacBool(holeStated) + " read=[" + string.Join(",", holeRead.Select(x => MacNumber(x)))
            + "] inside=[" + holeLines[0] + "] raw_inside=[" + holeLines[1] + "] tags=[" + string.Join(",", holeTags) + "]");

        // P2-69: the MacCommentTags declaration (signature to ';') is wrapped at 125 columns.
        var (tagsWide, tagsSpan) = MacSpanWidths(fileLines, new[] { "static readonly string[] MacComment" + "Tags = " });
        check(tagsWide == 0,
            "static pin (P2-69): the MacCommentTags declaration (signature to ';') is wrapped at 125 columns",
            "wide=" + MacNumber(tagsWide) + " lines=" + MacNumber(tagsSpan[0]));

        // P2-69: the readers width pin's read (MacSpanWidths) self-tested: planted, an expression-bodied reader with a
        // 126-column line and a block-bodied one with a 125-column line read one wide line over spans of 2 and 4 lines;
        // a signature not found reads -1.
        var spanPlant = new[]
        {
            "    static int A(string raw) =>", "        " + new string('w', 117) + ";", "    static int B(string raw)",
            "    {", "        " + new string('w', 117), "    }",
        };
        var (spanFound, spanMissing) = (MacSpanWidths(spanPlant, new[] { "static int A(", "static int B(" }),
            MacSpanWidths(spanPlant, new[] { "static int A(", "static int C(" }));
        check(spanPlant[1].Length == 126 && spanPlant[4].Length == 125 && spanFound.Wide == 1
            && spanFound.Lengths.SequenceEqual(new[] { 2, 4 }) && spanMissing.Wide == -1,
            "static pin self-test (P2-69): the readers width read (MacSpanWidths) finds a planted 126-column reader line,"
            + " not a 125-column one, over an expression-bodied and a block-bodied span; a signature not found reads -1",
            "found=" + MacNumber(spanFound.Wide) + " spans=[" + string.Join(",", spanFound.Lengths.Select(x => MacNumber(x)))
            + "] missing=" + MacNumber(spanMissing.Wide));

        // P2-70: MacSpans finds a signature at its declaration (a line opening with it at class indentation), not at an
        // earlier line quoting it; planted, a quote of 'static int A(' in a statement and in a comment before A's
        // declaration is not taken, so A and B read spans of 2 and 4 lines as without them.
        var quotedPlant = new[] { "        var s = \"static int A(\";", "    // static int A(string raw) =>" }
            .Concat(spanPlant).ToArray();
        var quotedSpans = MacSpans(quotedPlant, new[] { "static int A(", "static int B(" })
            .Select(x => x?.Length ?? -1).ToArray();
        check(quotedSpans.SequenceEqual(new[] { 2, 4 }),
            "static pin self-test (P2-70): MacSpans finds a signature at its declaration; planted, an earlier quote of it"
            + " in a statement and in a comment is not taken (spans of 2 and 4 lines)",
            "spans=[" + string.Join(",", quotedSpans.Select(x => MacNumber(x))) + "]");

        // P2-70: the readers width pin planted in this file's own lines beside the synthetic plant: a body line of
        // MacTaggedCommentLines padded to 126 columns reads one wide line, the comment line above its signature padded
        // too adds none (out of the span), and the spans keep their lengths.
        var realPlant = fileLines.ToArray();
        var taggedAt = Array.FindIndex(realPlant, x => x.StartsWith("    " + readerSignatures[1], StringComparison.Ordinal));
        if (taggedAt > 0 && taggedAt + 2 < realPlant.Length)
        {
            realPlant[taggedAt + 2] = realPlant[taggedAt + 2].PadRight(126);
            realPlant[taggedAt - 1] = realPlant[taggedAt - 1].PadRight(126);
        }
        var (realWide, realSpans) = MacSpanWidths(realPlant, readerSignatures);
        check(taggedAt > 0 && realWide == 1 && realSpans.SequenceEqual(readerSpans),
            "static pin self-test (P2-70): the readers width read finds one 126-column line planted in this file's"
            + " MacTaggedCommentLines body, not one planted above its signature; the spans keep their lengths",
            "at=" + MacNumber(taggedAt) + " wide=" + MacNumber(realWide) + " spans=["
            + string.Join(",", realSpans.Select(x => MacNumber(x))) + "]");

        // P2-70: the string-line scan is split into two named reads over one scan, MacLiteralLines (its verbatim option
        // required, no default): MacRawStringLines (raw strings alone, the P2-66 and P2-67 pins) and MacStringLines
        // (raw and verbatim, the comment readers and MacUnlistedTags), each expression-bodied and handing one option.
        var rawRead = "static bool[] MacRawString" + "Lines(string text) => MacLiteral" + "Lines(text, verbatim: "
            + "false);";
        var bothRead = "static bool[] MacString" + "Lines(string text) => MacLiteral" + "Lines(text, verbatim: " + "true);";
        var splitCounts = new[]
        {
            Count(loop, rawRead), Count(loop, bothRead),
            Count(loop, "static bool[] MacLiteral" + "Lines(string text, bool verbatim)"),
            Count(loop, "MacLiteral" + "Lines("), Count(loop, "bool verbatim " + "="),
        };
        check(splitCounts.SequenceEqual(new[] { 1, 1, 1, 3, 0 }),
            "static pin (P2-70): the string-line scan MacLiteralLines (verbatim option required) is read through two named"
            + " reads, MacRawStringLines (raw alone) and MacStringLines (raw and verbatim), its only callers",
            "raw_read=" + MacNumber(splitCounts[0]) + " both_read=" + MacNumber(splitCounts[1]) + " scan="
            + MacNumber(splitCounts[2]) + " mentions=" + MacNumber(splitCounts[3]) + " defaults="
            + MacNumber(splitCounts[4]));

        // P2-70: the history comments and the P2-67 check name that describe the comment readers' string-line read
        // name MacStringLines, the read they take now: the raw-only name in parentheses is left nowhere in this file.
        var staleRead = Count(raw, "(MacRawString" + "Lines)");
        check(staleRead == 0,
            "static pin (P2-70): no comment or check name gives the comment readers' string-line read the raw-only"
            + " name in parentheses; they name MacStringLines",
            "stale=" + MacNumber(staleRead));

        // P2-70: the check names tagged P2-60 and later are wrapped at 125 columns, each '+ "' line of a wrapped name
        // too (MacWideNames); self-tested: planted, a 126-column P2-61 opener and a 126-column '+ "' line of a P2-62
        // name are read, a 126-column detail line, a 126-column P2-59 name and a 125-column P2-63 self-test name are
        // not, so the width pin reads only what it names.
        var namesWide = MacWideNames(fileLines);
        var namePlant = new[]
        {
            "            \"static pin (P2-6" + "1): " + new string('w', 91) + "\",", "            \"a\",",
            "            \"static pin (P2-6" + "2): a\"", "            + \" " + new string('w', 108) + "\",",
            "            \"" + new string('w', 111) + "\",",
            "            \"static pin (P2-5" + "9): " + new string('w', 91) + "\",",
            "            \"static pin self-test (P2-6" + "3): " + new string('w', 80) + "\",",
        };
        var namePlantWide = MacWideNames(namePlant);
        var nameLengths = namePlant.Select(x => x.Length).ToArray();
        check(namesWide == 0 && namePlantWide == 2 && nameLengths.SequenceEqual(new[] { 126, 16, 35, 126, 126, 126, 125 }),
            "static pin (P2-70): the check names tagged P2-60 and later are wrapped at 125 columns (MacWideNames);"
            + " planted, a wide opener and a wide wrapped line are read, a detail, an older name and 125 columns are not",
            "wide=" + MacNumber(namesWide) + " planted=" + MacNumber(namePlantWide) + " lengths=["
            + string.Join(",", nameLengths.Select(x => MacNumber(x))) + "]");

        // P2-71: MacStaleTagNames reads a check name joined across its '+ "' continuation lines (each line's string
        // literals, P2-72), so a stale list wrapped onto a continuation line is found; planted, a list
        // opening on a name's first line and ending on the next is read, a detail after the name is not.
        var joinPlant = "a(\n            \"static pin (w): a block naming P2-6" + "0\"\n"
            + "            + \" or P2-61 is read\",\n            \"d\" + \" naming P2-6" + "0 or P2-62\");\n";
        var joinFound = MacStaleTagNames(joinPlant, MacCommentTags);
        var joinAbove = MacCommentText(MacCommentAbove(raw, "static string[] MacStale" + "TagNames("));
        var joinStated = joinAbove.Contains("joined across its '+ \"' continuation lines", StringComparison.Ordinal);
        check(joinStated && joinFound.SequenceEqual(new[] { "naming P2-6" + "0 or P2-61" }, StringComparer.Ordinal),
            "static pin self-test (P2-71): MacStaleTagNames reads a check name joined across its '+ \"' continuation"
            + " lines; planted, a stale list wrapped onto a continuation line is found, a detail after the name is not",
            "stated=" + MacBool(joinStated) + " found=[" + string.Join(" ; ", joinFound) + "]");

        // P2-71: a string nested inside a verbatim string's hole and a line opening at a hole's closing brace, read as
        // stated above MacLiteralLines; planted, the nested string's text line is read as code (its P2-99 tag is named,
        // a stated limit), a line opening at the closing brace is inside, one indented before that brace is code.
        var nestedPlant = "var s = $@\"{F(@\"\n    // P2-9" + "9: nested\n    \")}\n    \";\n";
        var closerPlants = new[]
        {
            "var s = $@\"{F(\n    a)\n}\n    // P2-9" + "9: text\n    \";\n",
            "var s = $@\"{F(\n    a)\n    }\n    // P2-9" + "9: text\n    \";\n",
        };
        var nestedLines = new[] { nestedPlant }.Concat(closerPlants)
            .Select(x => string.Join(",", MacStringLines(x).Select((inside, i) => (Inside: inside, Line: i))
                .Where(y => y.Inside).Select(y => MacNumber(y.Line)))).ToArray();
        var nestedTags = new[] { nestedPlant }.Concat(closerPlants)
            .Select(x => string.Join(",", MacUnlistedTags(x, MacCommentTags))).ToArray();
        var literalAbove = MacCommentText(MacCommentAbove(raw, "static bool[] MacLiteral" + "Lines("));
        var nestedStated = literalAbove.Contains("a nested string's text line in a hole is read as code",
                StringComparison.Ordinal)
            && literalAbove.Contains("a line opening at a hole's closing '}' is read as inside", StringComparison.Ordinal);
        check(nestedStated && nestedLines.SequenceEqual(new[] { "3", "2,3,4", "3,4" }, StringComparer.Ordinal)
            && nestedTags.SequenceEqual(new[] { "P2-9" + "9", "", "" }, StringComparer.Ordinal),
            "static pin self-test (P2-71): a string nested in a verbatim hole is read as code (stated limit, its tag"
            + " named); a line opening at a hole's closing brace is inside, one indented before it is code",
            "stated=" + MacBool(nestedStated) + " inside=[" + string.Join("] [", nestedLines) + "] tags=["
            + string.Join("] [", nestedTags) + "]");

        // P2-71: a multi-line raw interpolated string's hole lines are read as code (MacRawHoles) by MacLiteralInto's
        // dollar-count rules; planted, a '$' string's hole line is code, a '$$' string's lone '{' is text (its three
        // lines inside), its '{{' and '{{{' runs open holes (the extra brace is text), so their hole lines are code;
        // the raw-only read takes the holes too.
        var rawHolePlants = new[] { "{(\n    a)}", "{(\n    a)}", "{{(\n    a)}}", "{{{(\n    a)}}}" }
            .Select((x, i) => "var r = " + (i == 0 ? "$" : "$$") + "\"\"\"\n    " + x + "\n    \"\"\";\n").ToArray();
        var rawHoleLines = rawHolePlants.Select(x => MacStringLines(x)).Append(MacRawStringLines(rawHolePlants[0]))
            .Select(x => string.Join(",", x.Select((inside, i) => (Inside: inside, Line: i)).Where(y => y.Inside)
                .Select(y => MacNumber(y.Line)))).ToArray();
        check(rawHoleLines.SequenceEqual(new[] { "1,3", "1,2,3", "1,3", "1,3", "1,3" }, StringComparer.Ordinal),
            "static pin self-test (P2-71): a multi-line raw interpolated string's hole lines are read as code by"
            + " MacLiteralInto's dollar-count rules; planted, '$' and '$$' holes are code, a '$$' lone brace is text",
            "inside=[" + string.Join("] [", rawHoleLines) + "]");

        // P2-71: the P2-50 to P2-59 check names past 125 columns are a stated limit (stated beside MacWideNames), not
        // wrapped: their wide lines (MacWideNames over MacOlderNameTags) are pinned at 33. Bump rule: the count only
        // falls (a P2-5x name wrapped lowers it; lower the pin with it). Self-tested: the P2-59 plant above reads 1.
        // P2-76: 32, the P2-58 char-helper name wrapped.
        var olderWide = MacWideNames(fileLines, MacOlderNameTags);
        var olderPlanted = MacWideNames(namePlant, MacOlderNameTags);
        var wideAbove = MacCommentText(MacCommentAbove(raw, "static int MacWide" + "Names("));
        var fiftiesStated = wideAbove.Contains("the P2-50 to P2-59 names past 125 columns are a stated limit",
            StringComparison.Ordinal);
        check(fiftiesStated && olderWide == 32 && olderPlanted == 1,
            "static pin (P2-71): the P2-50 to P2-59 check names past 125 columns are a stated limit, not wrapped (32"
            + " wide lines read by MacWideNames, the count only falls); a planted P2-59 wide name is read",
            "stated=" + MacBool(fiftiesStated) + " older=" + MacNumber(olderWide) + " planted=" + MacNumber(olderPlanted));

        // P2-71: MacWideNames' opener scope, stated beside it: an opener is a line whose text opens with the name's
        // quote, so a name held in a const is not read; planted, a 126-column P2-61 name opening its line reads 1 and
        // the same name held in a const reads 0.
        var constName = "\"static pin (P2-6" + "1): " + new string('w', 91) + "\",";
        var constPlants = new[] { "            " + constName, "    const string N = " + constName };
        var constRead = constPlants.Select(x => MacWideNames(new[] { x })).ToArray();
        var constStated = wideAbove.Contains("a name held in a const is not read", StringComparison.Ordinal);
        check(constStated && constPlants[0].Length == 126 && constRead.SequenceEqual(new[] { 1, 0 }),
            "static pin self-test (P2-71): MacWideNames reads a name at an opener line only (stated beside it);"
            + " planted, a 126-column name opening its line is read, the same name held in a const is not",
            "stated=" + MacBool(constStated) + " read=[" + string.Join(",", constRead.Select(x => MacNumber(x))) + "]");

        // P2-72: the P2-50 to P2-59 check names the opener rule does not read (the MacOwnGermanName, MacEntryGermanName
        // and MacOtherGermanName consts, the local kindsName const and the expression-bodied MacScanName) are wrapped
        // at 125 columns, read by MacWideHeldNames (stated beside it): five held names read, none wide; the held names
        // tagged P2-60 and later are none wide too.
        var heldOlder = MacWideHeldNames(fileLines, MacOlderNameTags);
        var heldLater = MacWideHeldNames(fileLines, MacLaterNameTags);
        var heldAbove = MacCommentText(MacCommentAbove(raw, "static (int Wide, int Read) MacWideHeld" + "Names("));
        var heldStated = heldAbove.Contains("held in a const (a class or local one) or returned by an expression-bodied"
            + " member", StringComparison.Ordinal);
        check(heldStated && heldOlder == (0, 5) && heldLater.Wide == 0,
            "static pin (P2-72): the P2-50 to P2-59 check names held in a const or returned by an expression-bodied"
            + " member are wrapped at 125 columns (MacWideHeldNames reads five, none wide; later held names none wide)",
            "stated=" + MacBool(heldStated) + " older=" + MacNumber(heldOlder.Wide) + "/" + MacNumber(heldOlder.Read)
            + " later=" + MacNumber(heldLater.Wide) + "/" + MacNumber(heldLater.Read));

        // P2-72: MacWideHeldNames self-tested: planted, a 126-column held P2-51 const, a 126-column local P2-59 const
        // and an expression-bodied P2-54 name with a 126-column '+ "' line are read wide; a 125-column held const is
        // read, not wide; a 126-column bare opener and a 126-column held P2-61 name are not read as older names.
        var heldPlants = new[]
        {
            ("    const string N = \"static pin (P2-5" + "1): ").PadRight(124, 'w') + "\";",
            ("        const string n = \"static pin self-test (P2-5" + "9): ").PadRight(124, 'w') + "\";",
            "    static string N(string f) => \"static pin (P2-5" + "4): a \" + f\n"
                + "        + \" ".PadRight(124, 'w') + "\";",
            ("    const string N = \"static pin (P2-5" + "2): ").PadRight(123, 'w') + "\";",
            ("            \"static pin (P2-5" + "3): ").PadRight(124, 'w') + "\",",
            ("    const string N = \"static pin (P2-6" + "1): ").PadRight(124, 'w') + "\";",
        };
        var heldRead = heldPlants.Select(x => MacWideHeldNames(x.Split('\n'), MacOlderNameTags))
            .Select(x => MacNumber(x.Wide) + "/" + MacNumber(x.Read)).ToArray();
        var heldWidths = heldPlants.SelectMany(x => x.Split('\n')).Select(x => x.Length).ToArray();
        check(heldRead.SequenceEqual(new[] { "1/1", "1/1", "1/1", "0/1", "0/0", "0/0" }, StringComparer.Ordinal)
            && heldWidths.SequenceEqual(new[] { 126, 126, 61, 126, 125, 126, 126 }),
            "static pin self-test (P2-72): MacWideHeldNames reads a held name (a const or an expression-bodied member)"
            + " and its '+ \"' lines past 125 columns; planted, a bare opener and a later tag are not read",
            "read=[" + string.Join(",", heldRead) + "] widths=[" + string.Join(",", heldWidths.Select(x => MacNumber(x)))
            + "]");

        // P2-72: MacRawHoles' run rules, stated beside it: a run equal to or longer than its '$' count opens a hole
        // (planted above with '$$' runs of two and three braces), and a run of twice its '$' count or more is refused:
        // planted, a '$' string's run of two and a '$$' string's run of four read the string as running to the end of
        // text (lines 1 to 4 inside, the code line after the string too).
        var refusedPlants = new[] { ("$", 2), ("$$", 4) }
            .Select(x => "var r = " + x.Item1 + "\"\"\"\n    " + new string('{', x.Item2) + "(\n    a)"
                + new string('}', x.Item2) + "\n    \"\"\";\nvar t = 1;\n").ToArray();
        var refusedLines = refusedPlants.Select(x => string.Join(",", MacStringLines(x)
            .Select((inside, i) => (Inside: inside, Line: i)).Where(y => y.Inside).Select(y => MacNumber(y.Line))))
            .ToArray();
        var holesAbove = MacCommentText(MacCommentAbove(raw, "static List<(int From, int To)> MacRaw" + "Holes("));
        var runsStated = holesAbove.Contains("a run equal to or longer than its '$' count opens a hole",
                StringComparison.Ordinal)
            && holesAbove.Contains("a run of twice its '$' count or more is refused", StringComparison.Ordinal);
        check(runsStated && refusedLines.SequenceEqual(new[] { "1,2,3,4", "1,2,3,4" }, StringComparer.Ordinal),
            "static pin self-test (P2-72): MacRawHoles states a brace run equal to or longer than its '$' count opens a"
            + " hole and one of twice its '$' count or more is refused; planted, such a run reads the string to the end",
            "stated=" + MacBool(runsStated) + " inside=[" + string.Join("] [", refusedLines) + "]");

        // P2-72: MacStaleTagNames reads each line's string literals and drops the code between them (stated above
        // it): planted, a continuation line holding two literals around a variable joins them, so the list running
        // across both literals is read whole.
        var literalPlant = "a(\n            \"static pin (w): a block naming P2-6" + "0\"\n"
            + "            + \" or P2-6" + "1\" + x + \" or P2-62 is read\",\n            \"d\");\n";
        var literalFound = MacStaleTagNames(literalPlant, MacCommentTags);
        var literalStated = joinAbove.Contains("the code between them dropped", StringComparison.Ordinal);
        check(literalStated
            && literalFound.SequenceEqual(new[] { "naming P2-6" + "0 or P2-61 or P2-62" }, StringComparer.Ordinal),
            "static pin self-test (P2-72): MacStaleTagNames joins a line's string literals with the code between them"
            + " dropped; planted, a list running across two literals around a variable is read whole",
            "stated=" + MacBool(literalStated) + " found=[" + string.Join(" ; ", literalFound) + "]");

        // P2-72: the history comment above the P2-70 hole self-test is one block with no separate P2-71 sentence: the
        // raw interpolated hole reading is stated once, as code, and no stated-limit wording for it is left.
        var holeBlock = MacCommentAbove(raw, "var hole" + "Line = ");
        var holeMerged = !holeBlock.Contains("P2-71:", StringComparison.Ordinal)
            && !holeBlock.Contains("stays inside, a stated limit", StringComparison.Ordinal)
            && MacCommentText(holeBlock).Contains("raw interpolated string is read as code too (P2-71",
                StringComparison.Ordinal);
        check(holeMerged,
            "static pin (P2-72): the history comment above the P2-70 hole self-test states the raw interpolated hole"
            + " reading once, merged, with no separate P2-71 sentence and no stated-limit wording left",
            "comment=[" + holeBlock.Replace("\n", "\\n") + "]");

        // P2-73: MacStaleTagNames pairs a name line's quotes by its literal regex, so a char literal holding a quote or
        // a verbatim string's doubled-quote escape is read by quote pairs, not as C# reads it (a stated limit above
        // it). Planted: a quote char after the first line's literal, and a verbatim string after it on that line
        // quoting the second tag, each read a stale list, though the C# value of each name holds none (the quote
        // breaks the list). P2-75: a char literal is skipped as code (dropped), so the first plant still reads a stale
        // list (a stated limit); a verbatim literal is read by verbatim rules, so the second reads none, as C# does.
        // P2-76: a char literal next to a '+' is read as its text (MacNameLiterals), so the first plant reads none too,
        // as C# does (the P2-75 limit flipped, re-pinned).
        var quotePlants = new[]
        {
            "a(\n            \"static pin (w): a block naming P2-6" + "0\" + '\"'\n            + \" or P2-61 is read\",\n"
                + "            \"d\");\n",
            "a(\n            \"static pin (w): a block naming P2-6" + "0\" + @\" or \"\"P2-61\"\" is read\",\n"
                + "            \"d\");\n",
        };
        var quoteFound = quotePlants.Select(x => string.Join(" ; ", MacStaleTagNames(x, MacCommentTags))).ToArray();
        var quoteValues = new[] { "naming P2-6" + "0\" or P2-61 is read", "naming P2-6" + "0 or \"P2-61\" is read" }
            .Select(x => System.Text.RegularExpressions.Regex.Matches(x, MacStaleTagRun).Count).ToArray();
        var quoteStated = joinAbove.Contains("a char literal next to a '+' is read as its text", StringComparison.Ordinal)
            && joinAbove.Contains("a verbatim literal is read by verbatim rules", StringComparison.Ordinal);
        check(quoteStated && quoteValues.SequenceEqual(new[] { 0, 0 })
            && quoteFound.SequenceEqual(new[] { "", "" }, StringComparer.Ordinal),
            "static pin self-test (P2-73, P2-75, P2-76): a concatenated quote char literal on a name line is read as its"
            + " text, a verbatim quote escape as C# reads it; planted, neither reads a stale list, as C# does",
            "stated=" + MacBool(quoteStated) + " found=[" + string.Join("] [", quoteFound) + "] values=["
            + string.Join(",", quoteValues.Select(x => MacNumber(x))) + "]");

        // P2-73: the P2-72 literal-join plant read by a test-local mutant of the old join (first quote to last quote
        // of each line, the code between literals kept): it reads a shorter list than MacStaleTagNames, so the
        // literal join is what reads the list whole.
        static string OldJoin(string line) => line.LastIndexOf('"') > line.IndexOf('"')
            ? line[(line.IndexOf('"') + 1)..line.LastIndexOf('"')] : "";
        var mutantLines = literalPlant.Split('\n');
        var mutantFound = System.Text.RegularExpressions.Regex
            .Matches(OldJoin(mutantLines[1]) + OldJoin(mutantLines[2]), MacStaleTagRun).Select(x => x.Value).ToArray();
        check(mutantFound.SequenceEqual(new[] { "naming P2-6" + "0 or P2-61" }, StringComparer.Ordinal)
            && !mutantFound.SequenceEqual(literalFound, StringComparer.Ordinal),
            "static pin self-test (P2-73): the P2-72 literal-join plant read by the old first-to-last-quote join (a"
            + " test-local mutant) reads a shorter list than MacStaleTagNames reads",
            "mutant=[" + string.Join(" ; ", mutantFound) + "] live=[" + string.Join(" ; ", literalFound) + "]");

        // P2-73: MacWideHeldNames' holder breadth, stated beside it: a holder line opens with 'const string' or
        // 'static string' and a member's parameter list closes on it. Planted: a 126-column const and a one-line
        // member are read wide, the same const access-modified and the same member with its parameter list over
        // two lines are not read. P2-76: both are read now (stated beside it), so each plant reads wide (re-pinned).
        var modifierPlants = new[]
        {
            ("    const string N = \"static pin (P2-5" + "1): ").PadRight(124, 'w') + "\";",
            ("    private const string N = \"static pin (P2-5" + "1): ").PadRight(124, 'w') + "\";",
            "    static string N(string f) => \"static pin (P2-5" + "4): a \" + f\n"
                + "        + \" ".PadRight(124, 'w') + "\";",
            "    static string N(\n        string f) => \"static pin (P2-5" + "4): a \" + f\n"
                + "        + \" ".PadRight(124, 'w') + "\";",
        };
        var modifierRead = modifierPlants.Select(x => MacWideHeldNames(x.Split('\n'), MacOlderNameTags))
            .Select(x => MacNumber(x.Wide) + "/" + MacNumber(x.Read)).ToArray();
        var modifierWide = modifierPlants.All(x => x.Split('\n').Last().Length == 126);
        var breadthStated = heldAbove.Contains("an access-modified const and a multi-line parameter list are read too",
            StringComparison.Ordinal);
        check(breadthStated && modifierWide
            && modifierRead.SequenceEqual(new[] { "1/1", "1/1", "1/1", "1/1" }, StringComparer.Ordinal),
            "static pin self-test (P2-73, P2-76): MacWideHeldNames' holder breadth is stated beside it; planted, an"
            + " access-modified const and a multi-line parameter list are read wide, as their plain forms are",
            "stated=" + MacBool(breadthStated) + " read=[" + string.Join(",", modifierRead) + "]");

        // P2-73: the MacWideNames comment names MacWideHeldNames as the reader of held names, and the MacRawHoles
        // comment still states the refused run's fail-open reading (the string read to the end of text, lines 1-4
        // in the P2-72 plants).
        var crossStated = wideAbove.Contains("held names are read by MacWideHeldNames", StringComparison.Ordinal);
        var failOpenStated = holesAbove.Contains("MacLiteralLines reads the string as running to the end of text",
            StringComparison.Ordinal);
        check(crossStated && failOpenStated,
            "static pin (P2-73): the MacWideNames comment names MacWideHeldNames for held names, and the MacRawHoles"
            + " comment states a refused run reads the string to the end of text",
            "cross=" + MacBool(crossStated) + " fail_open=" + MacBool(failOpenStated));

        // P2-74: a name's continuation line may open with '+ @"', '+ $"' or '+ """' (MacContinues, stated above
        // MacStaleTagNames and MacWideNames). Planted: a stale list wrapped onto each such line is found, and a
        // 126-column line of each after a P2-61 opener or a held P2-51 const is read wide. P2-75: the '+ """' line was
        // already read before P2-74 (its text opens with '+ "', the old continuation test); P2-74 added '@' and '$'.
        var prefixes = new[] { ("@\"", "\""), ("$\"", "\""), ("\"\"\"", "\"\"\"") };
        var prefixFound = prefixes.Select(x => string.Join(" ; ", MacStaleTagNames("a(\n            \"static pin (w): a"
            + " block naming P2-6" + "0\"\n            + " + x.Item1 + " or P2-61 is read" + x.Item2 + ",\n"
            + "            \"d\");\n", MacCommentTags))).ToArray();
        var prefixLines = prefixes.Select(x => ("            + " + x.Item1 + " ").PadRight(125 - x.Item2.Length, 'w')
            + x.Item2 + ",").ToArray();
        var prefixOpener = "            \"static pin (P2-6" + "1): a\"";
        var prefixHolder = "    const string N = \"static pin (P2-5" + "1): a\"";
        var prefixWide = prefixLines.Select(x => MacNumber(MacWideNames(new[] { prefixOpener, x })) + "/"
            + MacNumber(MacWideHeldNames(new[] { prefixHolder, x }, MacOlderNameTags).Wide)).ToArray();
        var prefixStated = new[] { joinAbove, wideAbove }.All(x => x.Contains("a continuation line may open"
            + " with '+ @\"', '+ $\"' or '+ \"\"\"'", StringComparison.Ordinal));
        check(prefixStated && prefixLines.All(x => x.Length == 126)
            && prefixFound.All(x => x == "naming P2-6" + "0 or P2-61") && prefixWide.All(x => x == "1/1"),
            "static pin self-test (P2-74): a continuation line opening with '+ @\"', '+ $\"' or '+ \"\"\"' is read by"
            + " MacStaleTagNames, MacWideNames and MacWideHeldNames (planted: a stale list found, a wide line read)",
            "stated=" + MacBool(prefixStated) + " found=[" + string.Join("] [", prefixFound) + "] wide=["
            + string.Join(",", prefixWide) + "]");

        // P2-74: two quote chars in char literals on one name line paired across the code between them (a stated limit
        // then). P2-75: MacStaleTagNames skips a char literal (MacCharLiteralEnd, stated above it), so the limit flips:
        // planted, the literal between two '"' chars is read and the stale list its C# value holds is found.
        var crossPlant = "a(\n            \"static pin (w): a block \" + '\"' + \"naming P2-6" + "0 or P2-61\" + '\"'"
            + " + \" is read\",\n            \"d\");\n";
        var crossFound = MacStaleTagNames(crossPlant, MacCommentTags);
        var crossValue = System.Text.RegularExpressions.Regex.Matches("a block \"naming P2-6" + "0 or P2-61\" is read",
            MacStaleTagRun).Count;
        var pairStated = joinAbove.Contains("a char literal is skipped (MacCharLiteralEnd), so two quote chars no longer"
            + " pair across the code between them", StringComparison.Ordinal);
        check(pairStated && crossValue == 1
            && crossFound.SequenceEqual(new[] { "naming P2-6" + "0 or P2-61" }, StringComparer.Ordinal),
            "static pin self-test (P2-74, P2-75): a name line's char literals are skipped, so two quote chars no longer"
            + " pair across the code between them; planted, the literal between them is read and its stale list found",
            "stated=" + MacBool(pairStated) + " found=[" + string.Join(" ; ", crossFound) + "] value="
            + MacNumber(crossValue));

        // P2-74: an interpolation hole on a name's '+ $"' line is read as its source text ('{x}', stated above
        // MacStaleTagNames): planted, a list split by a hole is not found, the list after it on the next line is.
        var splitPlant = "a(\n            \"static pin (w): a block naming P2-6" + "0\"\n"
            + "            + $\" or {Next}\"\n            + \" or P2-62, a list naming P2-6" + "0 or P2-63\",\n"
            + "            \"d\");\n";
        var splitFound = MacStaleTagNames(splitPlant, MacCommentTags);
        var splitValue = System.Text.RegularExpressions.Regex.Matches("a block naming P2-6" + "0 or P2-61 or P2-62, a"
            + " list naming P2-6" + "0 or P2-63", MacStaleTagRun).Count;
        var splitStated = joinAbove.Contains("a hole of an interpolated literal is read as its source text",
            StringComparison.Ordinal);
        check(splitStated && splitValue == 2
            && splitFound.SequenceEqual(new[] { "naming P2-6" + "0 or P2-63" }, StringComparer.Ordinal),
            "static pin self-test (P2-74): a hole on a name's '+ $\"' line is read as its source text (stated limit);"
            + " planted, a list split by the hole is not found, a list after it on the next line is",
            "stated=" + MacBool(splitStated) + " found=[" + string.Join(" ; ", splitFound) + "] value="
            + MacNumber(splitValue));

        // P2-74: MacWideHeldNames reads a static readonly string field and an expression-bodied property (stated
        // beside it): planted, a 126-column one of each is read wide.
        var formPlants = new[]
        {
            ("    static readonly string N = \"static pin (P2-5" + "1): ").PadRight(124, 'w') + "\";",
            ("    static string N => \"static pin (P2-5" + "4): ").PadRight(124, 'w') + "\";",
        };
        var formRead = formPlants.Select(x => MacWideHeldNames(new[] { x }, MacOlderNameTags))
            .Select(x => MacNumber(x.Wide) + "/" + MacNumber(x.Read)).ToArray();
        var formStated = heldAbove.Contains("a static readonly string field and an expression-bodied property are read",
            StringComparison.Ordinal);
        check(formStated && formPlants.All(x => x.Length == 126)
            && formRead.SequenceEqual(new[] { "1/1", "1/1" }, StringComparer.Ordinal),
            "static pin self-test (P2-74): MacWideHeldNames reads a static readonly string field and an"
            + " expression-bodied property; planted, a 126-column one of each is read wide",
            "stated=" + MacBool(formStated) + " read=[" + string.Join(",", formRead) + "]");

        // P2-74: the P2-73 old-join mutant runs through MacStaleTagNames itself (its optional join): it reads the
        // test-local read's shorter list, not the live one.
        var mutantThrough = MacStaleTagNames(literalPlant, MacCommentTags, OldJoin);
        check(mutantThrough.SequenceEqual(mutantFound, StringComparer.Ordinal)
            && !mutantThrough.SequenceEqual(literalFound, StringComparer.Ordinal),
            "static pin self-test (P2-74): the old first-to-last-quote join run through MacStaleTagNames (its join"
            + " argument) reads the shorter list the test-local mutant reads, not the live list",
            "through=[" + string.Join(" ; ", mutantThrough) + "] mutant=[" + string.Join(" ; ", mutantFound) + "]");

        // P2-75: a '+ @"' continuation's literal is read by verbatim rules (stated above MacStaleTagNames): its '\' is
        // plain text, so its closing quote ends it and the next literal on the line is read; planted, a list in the
        // literal after a verbatim ' \' one is found (its C# value holds it), and the old regex read, run through the
        // join as a test-local mutant, takes the '\"' for an escape and misses it.
        static string RegexJoin(string line) => string.Concat(System.Text.RegularExpressions.Regex
            .Matches(line, @"""((?:[^""\\]|\\.)*)""").Select(x => x.Groups[1].Value));
        var slashPlant = "a(\n            \"static pin (w): a block\"\n            + @\" \\\" + \" naming P2-6" + "0"
            + " or P2-61 is read\",\n            \"d\");\n";
        var (slashLive, slashOld) = (MacStaleTagNames(slashPlant, MacCommentTags),
            MacStaleTagNames(slashPlant, MacCommentTags, RegexJoin));
        var slashValue = System.Text.RegularExpressions.Regex.Matches("a block \\ naming P2-6" + "0 or P2-61 is read",
            MacStaleTagRun).Count;
        var verbatimStated = joinAbove.Contains("a verbatim literal is read by verbatim rules ('\"\"' a quote, '\\' plain"
            + " text", StringComparison.Ordinal);
        check(verbatimStated && slashValue == 1 && slashOld.Length == 0
            && slashLive.SequenceEqual(new[] { "naming P2-6" + "0 or P2-61" }, StringComparer.Ordinal),
            "static pin self-test (P2-75): a '+ @\"' literal is read by verbatim rules, its '\\' plain text; planted, the"
            + " list after a verbatim literal ending in '\\' is found, the old regex read (as a join) misses it",
            "stated=" + MacBool(verbatimStated) + " live=[" + string.Join(" ; ", slashLive) + "] old=["
            + string.Join(" ; ", slashOld) + "] value=" + MacNumber(slashValue));

        // P2-75: an opener's or holder's first literal may be '$"' or '@"' (stated above MacStaleTagNames, MacWideNames
        // and MacWideHeldNames): planted, a stale list after each is found, and a 126-column P2-61 name opening with
        // each and a 126-column held P2-51 const of each are read wide.
        var firsts = new[] { "$\"", "@\"" };
        var firstFound = firsts.Select(x => string.Join(" ; ", MacStaleTagNames("a(\n            " + x + "static pin"
            + " (w): a block naming P2-6" + "0 or P2-61 is read\",\n            \"d\");\n", MacCommentTags))).ToArray();
        var firstLines = firsts.Select(x => (("            " + x + "static pin (P2-6" + "1): ").PadRight(124, 'w') + "\",",
            ("    const string N = " + x + "static pin (P2-5" + "1): ").PadRight(124, 'w') + "\";")).ToArray();
        var firstWide = firstLines.Select(x => MacNumber(MacWideNames(new[] { x.Item1 })) + "/"
            + MacNumber(MacWideHeldNames(new[] { x.Item2 }, MacOlderNameTags).Wide)).ToArray();
        var firstStated = joinAbove.Contains("An opener's first literal may be '$\"' or '@\"' too", StringComparison.Ordinal)
            && wideAbove.Contains("an opener's first literal may be '$\"' or '@\"' too", StringComparison.Ordinal)
            && heldAbove.Contains("a holder's first literal may be '$\"' or '@\"'", StringComparison.Ordinal);
        check(firstStated && firstLines.All(x => x.Item1.Length == 126 && x.Item2.Length == 126)
            && firstFound.All(x => x == "naming P2-6" + "0 or P2-61") && firstWide.All(x => x == "1/1"),
            "static pin self-test (P2-75): a first literal opening with '$\"' or '@\"' is read by MacStaleTagNames,"
            + " MacWideNames and MacWideHeldNames (planted: a stale list found, a wide name and a wide held const read)",
            "stated=" + MacBool(firstStated) + " found=[" + string.Join("] [", firstFound) + "] wide=["
            + string.Join(",", firstWide) + "]");

        // P2-75: a multi-line raw continuation ('+ """' closing on a later line) is read as stated above
        // MacStaleTagNames and MacWideNames: its text lines lie in a raw string and open with no '+ ', so planted, the
        // stale list on its text line is not found (the name's C# value holds it) and that 126-column line is not read
        // wide after a P2-61 opener. P2-76: MacStaleTagNames reads its text lines into the name (MacOpenLiteralText),
        // so the stale list is found (the P2-75 limit flipped, re-pinned); MacWideNames still reads no text line.
        var rawContLines = new[]
        {
            "a(", "            \"static pin (P2-6" + "1): a block naming P2-6" + "0\"", "            + \"\"\"",
            "             or P2-61 is read ".PadRight(126, 'w'), "            \"\"\",", "            \"d\");",
        };
        var rawContFound = MacStaleTagNames(string.Join("\n", rawContLines) + "\n", MacCommentTags);
        var rawContWide = MacWideNames(rawContLines);
        var rawContValue = System.Text.RegularExpressions.Regex.Matches("a block naming P2-6" + "0 or P2-61 is read",
            MacStaleTagRun).Count;
        var rawContStated = joinAbove.Contains("a multi-line raw or verbatim continuation's text lines are read into the"
                + " name", StringComparison.Ordinal)
            && wideAbove.Contains("a multi-line raw continuation's text lines are not read", StringComparison.Ordinal);
        check(rawContStated && rawContWide == 0 && rawContValue == 1 && rawContLines[3].Length == 126
            && rawContFound.SequenceEqual(new[] { "naming P2-6" + "0 or P2-61" }, StringComparer.Ordinal),
            "static pin self-test (P2-75, P2-76): a multi-line '+ \"\"\"' continuation's text is read into the name;"
            + " planted, the stale list on its text line is found, its 126-column text line is not read wide (stated)",
            "stated=" + MacBool(rawContStated) + " found=[" + string.Join(" ; ", rawContFound) + "] wide="
            + MacNumber(rawContWide) + " value=" + MacNumber(rawContValue));

        // P2-75: MacWideHeldNames' wider holders (stated beside it): planted, a 126-column public and private static
        // readonly field, a field whose '=' ends its line (its 126-column name on the next line) and a member whose
        // '=>' ends its line (a 126-column '+ "' line after its name) are each read wide; MacWideNames reads the
        // wrapped field's name line too (stated: that line opens with the name's quote). P2-76: MacWideNames skips that
        // line now (read once, pinned below), so this check no longer reads MacWideNames.
        var widerPlants = new[]
        {
            ("    public static readonly string N = \"static pin (P2-5" + "1): ").PadRight(124, 'w') + "\";",
            ("    private static readonly string N = \"static pin (P2-5" + "1): ").PadRight(124, 'w') + "\";",
            "    static readonly string N =\n" + ("        \"static pin (P2-5" + "1): ").PadRight(124, 'w') + "\";",
            "    static string N(string f) =>\n        \"static pin (P2-5" + "4): a \" + f\n"
                + "        + \" ".PadRight(124, 'w') + "\";",
        };
        var widerRead = widerPlants.Select(x => MacWideHeldNames(x.Split('\n'), MacOlderNameTags))
            .Select(x => MacNumber(x.Wide) + "/" + MacNumber(x.Read)).ToArray();
        var widerLong = widerPlants.All(x => x.Split('\n').Last().Length == 126);
        var widerStated = heldAbove.Contains("a static readonly field may be public, private or internal",
                StringComparison.Ordinal)
            && heldAbove.Contains("a holder's '=' or '=>' may end its line", StringComparison.Ordinal);
        check(widerStated && widerLong
            && widerRead.SequenceEqual(new[] { "1/1", "1/1", "1/1", "1/1" }, StringComparer.Ordinal),
            "static pin self-test (P2-75, P2-76): MacWideHeldNames reads public and private static readonly fields and"
            + " holders whose '=' or '=>' ends their line; planted, each is read wide (P2-76: the wrapped name once)",
            "stated=" + MacBool(widerStated) + " read=[" + string.Join(",", widerRead) + "]");

        // P2-75: the comment above the P2-74 prefix plant says the '+ """' line was already read before P2-74 (its text
        // opens with '+ "', the old continuation test), so only the '@' and '$' prefixes were new there.
        var prefixAbove = MacCommentText(MacCommentAbove(raw, "var pre" + "fixes = "));
        var alreadyStated = prefixAbove.Contains("was already read before P2-74", StringComparison.Ordinal);
        check(alreadyStated,
            "static pin (P2-75): the comment above the P2-74 prefix plant says a '+ \"\"\"' line was already read before"
            + " P2-74 (its text opens with '+ \"')",
            "comment=[" + prefixAbove + "]");

        // P2-76: a multi-line '+ """' or '+ @"' continuation's text lines are read into the name (MacOpenLiteralText,
        // stated above MacStaleTagNames): a raw one's lines lose the closer's indentation as C# strips it (a white
        // space line read empty), a verbatim one's are read whole ('""' a quote), and the closer line's text after
        // its closing quote is read on. Planted, each reads its C# value, and a stale list on a verbatim text line is
        // found (the C# value holds it).
        var openRaw = new[]
        {
            "            + \"\"\"", "                 or P2-61", "    ", "             is read",
            "            \"\"\" + \" x\",",
        };
        var openVerbatim = new[] { "            + @\" a", "the \"\"x\"\" naming P2-6" + "0 or P2-61", "  is\" + \" x\"," };
        var openText = new[] { MacOpenLiteralText(openRaw), MacOpenLiteralText(openVerbatim) };
        var openFound = MacStaleTagNames("a(\n            \"static pin (w): a block\"\n" + string.Join("\n", openVerbatim)
            + "\n            \"d\");\n", MacCommentTags);
        var openStated = joinAbove.Contains("a multi-line raw or verbatim continuation's text lines are read into the"
            + " name", StringComparison.Ordinal);
        check(openStated
            && openText.SequenceEqual(new[]
                {
                    "     or P2-61\n\n is read x", " a\nthe \"x\" naming P2-6" + "0 or P2-61\n  is x",
                }, StringComparer.Ordinal)
            && openFound.SequenceEqual(new[] { "naming P2-6" + "0 or P2-61" }, StringComparer.Ordinal),
            "static pin self-test (P2-76): a multi-line raw or verbatim continuation's text lines are read into the name"
            + " (raw indentation stripped as C# strips it); planted, each reads its C# value, a stale list found",
            "stated=" + MacBool(openStated) + " text=[" + string.Join("] [", openText.Select(x => x.Replace("\n", "\\n")))
            + "] found=[" + string.Join(" ; ", openFound) + "]");

        // P2-76: MacNameLiterals reads a char literal next to a '+' as its text (as written, an escape kept) and drops
        // one elsewhere (code). A trailing '//' comment on a name line was not skipped then: its quoted parts were read
        // as literals unless an apostrophe before them dropped the comment's rest. P2-77: a trailing comment outside
        // literals is skipped (stated beside it), so neither plant reads the comment's quoted part (re-pinned).
        var charReads = new[]
        {
            "            \"a\" + '\"' + \"b\"", "            \"a\" + F('\"') + \"b\"", "            \"a\" + '\\'' + \"b\"",
            "            \"static pin (w): a block\" // it's \"x\" here",
            "            \"static pin (w): a block\" // its \"x\" here",
        }.Select(MacNameLiterals).ToArray();
        var literalsAbove = MacCommentText(MacCommentAbove(raw, "static string MacName" + "Literals("));
        var charStated = literalsAbove.Contains("a char literal next to a '+' is read as its text", StringComparison.Ordinal)
            && literalsAbove.Contains("a trailing '//' comment outside literals is skipped", StringComparison.Ordinal);
        check(charStated && charReads.SequenceEqual(new[]
            {
                "a\"b", "ab", "a\\'b", "static pin (w): a block", "static pin (w): a block",
            }, StringComparer.Ordinal),
            "static pin self-test (P2-76, P2-77): MacNameLiterals reads a char literal next to a '+' as its text, drops"
            + " one in code, and skips a trailing comment whether or not an apostrophe opens it (re-pinned)",
            "stated=" + MacBool(charStated) + " read=[" + string.Join("] [", charReads) + "]");

        // P2-76: MacWideNames skips an opener right after a line ending in '=' or '=>' (a wrapped holder's name line,
        // MacWideHeldNames' to read; stated beside both). Planted, a 126-column P2-61 name wrapped after a field's '='
        // and after a member's '=>' is read once (MacWideHeldNames alone), and the same line after a ',' is an opener.
        var onceName = ("        \"static pin (P2-6" + "1): ").PadRight(124, 'w') + "\";";
        var oncePlants = new[] { "    static readonly string N =", "    static string N() =>", "        a," }
            .Select(x => new[] { x, onceName }).ToArray();
        var onceRead = oncePlants.Select(x => MacNumber(MacWideNames(x)) + "/" + MacNumber(MacWideHeldNames(x,
            MacLaterNameTags).Wide) + "/" + MacNumber(MacWideHeldNames(x, MacLaterNameTags).Read)).ToArray();
        var onceStated = wideAbove.Contains("an opener right after a wrapped holder's '=' or '=>' is skipped",
                StringComparison.Ordinal)
            && heldAbove.Contains("MacWideNames skips such a wrapped name line, so it is read once",
                StringComparison.Ordinal);
        check(onceStated && onceName.Length == 126
            && onceRead.SequenceEqual(new[] { "0/1/1", "0/1/1", "1/0/0" }, StringComparer.Ordinal),
            "static pin self-test (P2-76): a wrapped holder's name line is read once, by MacWideHeldNames; planted, after"
            + " '=' and '=>' MacWideNames skips it, after ',' it reads it",
            "stated=" + MacBool(onceStated) + " read=[" + string.Join(",", onceRead) + "]");

        // P2-76: MacWideHeldNames reads an internal static readonly field too (stated beside it since P2-75; planted
        // here, the P2-75 plants held a public and a private one) and a public const: each 126-column one reads wide.
        var internalPlants = new[]
        {
            ("    internal static readonly string N = \"static pin (P2-5" + "1): ").PadRight(124, 'w') + "\";",
            ("    public const string N = \"static pin (P2-5" + "1): ").PadRight(124, 'w') + "\";",
        };
        var internalRead = internalPlants.Select(x => MacWideHeldNames(new[] { x }, MacOlderNameTags))
            .Select(x => MacNumber(x.Wide) + "/" + MacNumber(x.Read)).ToArray();
        check(internalPlants.All(x => x.Length == 126) && internalRead.SequenceEqual(new[] { "1/1", "1/1" },
                StringComparer.Ordinal),
            "static pin self-test (P2-76): MacWideHeldNames reads an internal static readonly field and a public const;"
            + " planted, a 126-column one of each is read wide",
            "read=[" + string.Join(",", internalRead) + "]");

        // P2-77: an interpolated multi-line continuation ('+ $"""' or '+ $@"') is read into the name as the others are
        // (MacOpenLiteralText, stated above MacStaleTagNames), its holes read as code, their source text kept as on
        // one line; the literal's end is found by MacLiteralInto (MacOpenLiteral), so a raw interpolated hole line (a
        // line opening in a hole, code to MacStringLines) no longer cuts its run short. Planted, each reads its text,
        // and a stale list after a hole line is found.
        var interpRaw = new[]
        {
            "            + $\"\"\"", "                 {(", "              a)} naming P2-6" + "0 or P2-61 is read",
            "            \"\"\" + \" x\",",
        };
        var interpVerbatim = new[] { "            + $@\" a {x}", "the naming P2-6" + "0 or P2-61", "  is\" + \" x\"," };
        var interpText = new[] { MacOpenLiteralText(interpRaw), MacOpenLiteralText(interpVerbatim) };
        var interpFound = new[] { interpRaw, interpVerbatim }.Select(x => string.Join(" ; ", MacStaleTagNames(
            "a(\n            \"static pin (w): a block\"\n" + string.Join("\n", x) + "\n            \"d\");\n",
            MacCommentTags))).ToArray();
        var interpStated = joinAbove.Contains("an interpolated multi-line continuation ('+ $\"\"\"' or '+ $@\"') is read"
            + " too", StringComparison.Ordinal);
        check(interpStated
            && interpText.SequenceEqual(new[]
                {
                    "     {(\n  a)} naming P2-6" + "0 or P2-61 is read x", " a {x}\nthe naming P2-6" + "0 or P2-61\n  is x",
                }, StringComparer.Ordinal)
            && interpFound.All(x => x == "naming P2-6" + "0 or P2-61"),
            "static pin self-test (P2-77): an interpolated multi-line '+ $\"\"\"' or '+ $@\"' continuation is read into"
            + " the name, holes as code; planted, each reads its text, a list after a raw hole line is found",
            "stated=" + MacBool(interpStated) + " text=[" + string.Join("] [", interpText.Select(x => x.Replace("\n",
            "\\n"))) + "] found=[" + string.Join("] [", interpFound) + "]");

        // P2-77: a multi-line literal opened after other literals on a continuation line ('+ " a" + @"' or
        // '+ " a" + """') is read too (MacOpenLiteral finds it past the line's closed literals, stated above
        // MacStaleTagNames). Planted, the stale list on its text line is found.
        var laterPlants = new[]
        {
            "            + \" a\" + @\" b\n naming P2-6" + "0 or P2-61 is read\",",
            "            + \" a\" + \"\"\"\n             naming P2-6" + "0 or P2-61 is read\n            \"\"\",",
        };
        var laterFound = laterPlants.Select(x => string.Join(" ; ", MacStaleTagNames("a(\n            \"static pin (w):"
            + " a block\"\n" + x + "\n            \"d\");\n", MacCommentTags))).ToArray();
        var laterStated = joinAbove.Contains("one opened after other literals on its continuation line is read too",
            StringComparison.Ordinal);
        check(laterStated && laterFound.All(x => x == "naming P2-6" + "0 or P2-61"),
            "static pin self-test (P2-77): a multi-line literal opened after other literals on a continuation line is"
            + " read into the name; planted (verbatim and raw), the stale list on its text line is found",
            "stated=" + MacBool(laterStated) + " found=[" + string.Join("] [", laterFound) + "]");

        // P2-77: MacNameLiterals stops at a trailing '//' comment outside literals (a '//' inside a literal is text),
        // and reads a char literal as its text only when the operand across its '+' is a string literal (char
        // arithmetic, '"' + 1, is code, dropped); stated beside it. Planted, each reading is pinned, and a stale list
        // quoted in a name line's trailing comment is not found.
        var tailReads = new[]
        {
            "            \"a\" // \"b\"", "            \"a // b\"", "            \"a\" + ('\"' + 1) + \"b\"",
            "            '\"' + 1 + \"b\"", "            \"a\" + 'b' + \"c\"",
        }.Select(MacNameLiterals).ToArray();
        var tailFound = MacStaleTagNames("a(\n            \"static pin (w): a block\" // \" naming P2-6" + "0 or P2-61\"\n"
            + "            + \" is read\",\n            \"d\");\n", MacCommentTags);
        var tailStated = literalsAbove.Contains("a trailing '//' comment outside literals is skipped",
                StringComparison.Ordinal)
            && literalsAbove.Contains("only when the operand across its '+' is a string literal", StringComparison.Ordinal);
        check(tailStated && tailFound.Length == 0
            && tailReads.SequenceEqual(new[] { "a", "a // b", "ab", "b", "abc" }, StringComparer.Ordinal),
            "static pin self-test (P2-77): MacNameLiterals skips a trailing comment and joins a char literal to a string"
            + " literal only; planted, a commented list is not found, char arithmetic is dropped",
            "stated=" + MacBool(tailStated) + " found=[" + string.Join(" ; ", tailFound) + "] read=["
            + string.Join("] [", tailReads) + "]");

        // P2-77: MacWideNames skips an opener after a line ending in '=' or '=>' only when that line ends a holder's
        // declaration (MacHolder, MacWideHeldNames' forms; stated beside both), and MacWideHeldNames joins a
        // multi-line parameter list only up to the member's end: a line opening a declaration or a lone brace before
        // its ')' leaves the signature unclosed, not read. Planted: a 126-column P2-61 name after a local's '=' is an
        // opener, after a multi-line parameter list's '=>' it is held, and after an unclosed signature only the next
        // member holds it.
        var boundName = ("        \"static pin (P2-6" + "1): ").PadRight(124, 'w') + "\";";
        var boundPlants = new[]
        {
            new[] { "        var n =", boundName }, new[] { "    static string N(int a,", "        int b) =>", boundName },
            new[] { "    static string N(int a,", "    static string M() =>", boundName },
        };
        var boundRead = boundPlants.Select(x => MacNumber(MacWideNames(x)) + "/" + MacNumber(MacWideHeldNames(x,
            MacLaterNameTags).Wide) + "/" + MacNumber(MacWideHeldNames(x, MacLaterNameTags).Read)).ToArray();
        var boundStated = wideAbove.Contains("only when that line ends a holder's declaration", StringComparison.Ordinal)
            && heldAbove.Contains("joins a multi-line parameter list only up to the member's end",
                StringComparison.Ordinal);
        check(boundStated && boundName.Length == 126
            && boundRead.SequenceEqual(new[] { "1/0/0", "0/1/1", "0/1/1" }, StringComparer.Ordinal),
            "static pin self-test (P2-77): MacWideNames skips a name only after a holder's declaration, and"
            + " MacWideHeldNames bounds a parameter join to its member; planted, a local's name and an unclosed one",
            "stated=" + MacBool(boundStated) + " read=[" + string.Join(",", boundRead) + "]");

        // P2-77: the P2-75 and P2-76 sentences later rows flipped are reworded (above MacWideHeldNames,
        // MacStaleTagNames and MacNameLiterals): no block holds one of them. Planted, each old sentence is put back
        // into a copy of this file's own block above its signature (two of them wrapped across two comment lines) and
        // read as the live pin reads it (MacCommentAbove, MacCommentText): each is found.
        var flippedSentences = new[]
        {
            ("held", "so MacWideNames reads it too"), ("join", "Stated limits, planted: a char literal is code, dropped"),
            ("join", "a multi-line raw continuation ('+ \"\"\"' closing on a later line) adds no text"),
            ("join", "Stated: an interpolated one ('$\"\"\"' or '$@\"') adds no text"),
            ("literals", "a char literal is skipped (MacCharLiteralEnd)"),
        };
        string[] Flipped(Func<string, string> block) => flippedSentences
            .Where(x => block(x.Item1).Contains(x.Item2, StringComparison.Ordinal)).Select(x => x.Item2).ToArray();
        var flippedLeft = Flipped(x => x == "held" ? heldAbove : x == "join" ? joinAbove : literalsAbove);
        var flippedLf = raw.Replace("\r\n", "\n");
        string PlantAbove(string signature, string comment) => flippedLf.Insert(
            flippedLf.LastIndexOf('\n', Math.Max(0, flippedLf.IndexOf(signature, StringComparison.Ordinal))) + 1, comment);
        var flippedHeld = "static (int Wide, int Read) MacWideHeld" + "Names(";
        var flippedJoin = "static string[] MacStale" + "TagNames(";
        var flippedLiterals = "static string MacName" + "Literals(";
        var flippedPlants = new[]
        {
            ("held", flippedHeld, "    // P2-75: a wrapped name line opens with its quote, so MacWideNames reads it too.\n"),
            ("join", flippedJoin, "    // (planted). Stated limits, planted: a char literal is code, dropped, so...\n"),
            ("join", flippedJoin, "    // as stale; a multi-line raw continuation ('+ \"\"\"' closing on a\n"
                + "    // later line) adds no text, its text lines lying in a raw string.\n"),
            ("join", flippedJoin, "    // read as C# reads them. Stated: an\n"
                + "    // interpolated one ('$\"\"\"' or '$@\"') adds no text.\n"),
            ("literals", flippedLiterals, "    // P2-75: a char literal is skipped (MacCharLiteralEnd); a regular one...\n"),
        };
        var flippedFound = flippedPlants
            .Select(x => (Key: x.Item1, Block: MacCommentText(MacCommentAbove(PlantAbove(x.Item2, x.Item3), x.Item2))))
            .Select(x => string.Join(" ; ", Flipped(y => y == x.Key ? x.Block : ""))).ToArray();
        check(flippedLeft.Length == 0
            && flippedFound.SequenceEqual(flippedSentences.Select(x => x.Item2), StringComparer.Ordinal),
            "static pin (P2-77): the flipped P2-75 and P2-76 sentences above MacWideHeldNames, MacStaleTagNames and"
            + " MacNameLiterals are reworded; planted back into this file's blocks, each old sentence is found",
            "left=[" + string.Join("] [", flippedLeft) + "] planted=[" + string.Join("] [", flippedFound) + "]");

        // P2-78: MacNameLiterals reads a run of char literals joined by '+' up to a string literal as C# does: the
        // chars summed as an int, joined as its decimal text (stated beside it). Planted, 'a' + 'b' + "c" reads 195c,
        // two escaped chars read their values, one char before a string reads its text, a run with no string is code.
        var sumReads = new[]
        {
            "            'a' + 'b' + \"c\"", "            '\\t' + '\\n' + \"c\"", "            'a' + \"c\"",
            "            'a' + 'b'",
        }.Select(MacNameLiterals).ToArray();
        var sumStated = literalsAbove.Contains("a run of char literals joined by '+' up to a string literal is summed",
            StringComparison.Ordinal);
        check(sumStated && sumReads.SequenceEqual(new[] { "195c", "19c", "ac", "" }, StringComparer.Ordinal),
            "static pin self-test (P2-78): MacNameLiterals sums a char-only '+' run before a string literal as C#"
            + " does; planted, 'a' + 'b' + \"c\" reads 195c, a run with no string after it is dropped",
            "stated=" + MacBool(sumStated) + " read=[" + string.Join("] [", sumReads) + "]");

        // P2-78: MacOpenLiteralText reads a verbatim '""' as a quote only outside the holes of an interpolated
        // continuation (MacVerbatimHoles), so an empty string in a hole's code keeps its source text (stated above
        // MacOpenLiteralText). Planted, the text's '""' reads one quote and the hole's '""' is kept.
        var holeQuote = new[]
        {
            "            + $@\" a \"\"q\"\" {F(\"\")}", "the naming P2-6" + "0 or P2-61", "  is\" + \" x\",",
        };
        var holeQuoteText = MacOpenLiteralText(holeQuote);
        var openTextAbove = MacCommentText(MacCommentAbove(raw, "static string MacOpenLiteral" + "Text("));
        var holeQuoteStated = openTextAbove.Contains("a verbatim '\"\"' inside a hole's code is kept",
            StringComparison.Ordinal);
        check(holeQuoteStated && holeQuoteText == " a \"q\" {F(\"\")}\nthe naming P2-6" + "0 or P2-61\n  is x",
            "static pin self-test (P2-78): a verbatim '\"\"' inside an interpolation hole's code is kept by"
            + " MacOpenLiteralText; planted, the text's doubled quote reads one quote, the hole's is kept",
            "stated=" + MacBool(holeQuoteStated) + " text=[" + holeQuoteText.Replace("\n", "\\n") + "]");

        // P2-78: a multi-line literal opened on the opener line itself (after the name's first literal) is read into
        // the name as a continuation line's is (stated above MacStaleTagNames). Planted (verbatim and raw), the
        // stale list on its text line is found.
        var openerPlants = new[]
        {
            "            \"static pin (w): a\" + @\" b\n naming P2-6" + "0 or P2-61 is read\",",
            "            \"static pin (w): a\" + \"\"\"\n             naming P2-6" + "0 or P2-61 is read\n"
                + "            \"\"\",",
        };
        var lineOpenerFound = openerPlants.Select(x => string.Join(" ; ", MacStaleTagNames("a(\n" + x
            + "\n            \"d\");\n", MacCommentTags))).ToArray();
        var openerStated = joinAbove.Contains("a multi-line literal opened on the opener line itself is read",
            StringComparison.Ordinal);
        check(openerStated && lineOpenerFound.All(x => x == "naming P2-6" + "0 or P2-61"),
            "static pin self-test (P2-78): a multi-line literal opened on a check name's opener line is read into the"
            + " name; planted (verbatim and raw), the stale list on its text line is found",
            "stated=" + MacBool(openerStated) + " found=[" + string.Join("] [", lineOpenerFound) + "]");

        // P2-78: a regular literal (no '@', not raw) left open on its line ends at the line's end in MacOpenLiteral
        // (stated beside it), so neither an unclosed hole nor a '\' before the newline swallows the lines after it.
        // Planted, both read no open literal and the continuation line after them is read into the name.
        var runEndPlants = new[] { "            + $\" a {x", "            + \" a\\" };
        var runEndFound = runEndPlants.Select(x => string.Join(" ; ", MacStaleTagNames("a(\n            \"static pin"
            + " (w): a block\"\n" + x + "\n            + \" naming P2-6" + "0 or P2-61\",\n            \"d\");\n",
            MacCommentTags))).ToArray();
        var runEndOpen = runEndPlants.Select(x => MacNumber(MacOpenLiteral(x + "\n            + \" b\",\n").From))
            .ToArray();
        var openAbove = MacCommentText(MacCommentAbove(raw, "static (int From, int To) MacOpen" + "Literal("));
        var runEndStated = openAbove.Contains("a regular literal left open on its line ends at the line's end",
            StringComparison.Ordinal);
        check(runEndStated && runEndOpen.All(x => x == "-1") && runEndFound.All(x => x == "naming P2-6" + "0 or P2-61"),
            "static pin self-test (P2-78): an unclosed regular literal ends MacOpenLiteral at its line's end; planted,"
            + " an unclosed hole and a trailing '\\' read no open literal, the next line is read",
            "stated=" + MacBool(runEndStated) + " open=[" + string.Join(",", runEndOpen) + "] found=["
            + string.Join("] [", runEndFound) + "]");

        // P2-78: MacWideNames looks for the signature above an opener by MacHolderParameters (the nearest line opening
        // a parameter list), not by the nearest '(' (stated beside it). Planted, a '(' inside the parameter line
        // that closes the list no longer hides the signature: the name is read once, by MacWideHeldNames.
        var signaturePlant = new[] { "    static string N(int a,", "        string b = \"(\") =>", boundName };
        var signatureRead = MacNumber(MacWideNames(signaturePlant)) + "/"
            + MacNumber(MacWideHeldNames(signaturePlant, MacLaterNameTags).Wide) + "/"
            + MacNumber(MacWideHeldNames(signaturePlant, MacLaterNameTags).Read);
        var signatureStated = wideAbove.Contains("the nearest line opening a parameter list (MacHolderParameters)",
                StringComparison.Ordinal)
            && wideAbove.Contains("Head == i - 1", StringComparison.Ordinal);
        check(signatureStated && signatureRead == "0/1/1",
            "static pin self-test (P2-78): MacWideNames finds a held name's signature by MacHolderParameters; planted,"
            + " a '(' in the closing parameter line no longer hides it, the name read once",
            "stated=" + MacBool(signatureStated) + " read=" + signatureRead);

        // P2-78: the comment above the P2-58 char-helper count says these checks run on core and core-windows too.
        var legStated = charAbove.Contains("also run on core and core-windows", StringComparison.Ordinal);
        check(legStated,
            "static pin (P2-78): the comment above the char-helper count says its checks also run on core and"
            + " core-windows, not on the macOS leg alone",
            "stated=" + MacBool(legStated));

        // P2-78: the P2-73 sentence above MacWideHeldNames and the P2-76 one above MacWideNames that P2-76 and P2-77
        // flipped are reworded: no block holds them. Planted, each is put back into a copy of this file's own block
        // above its signature (wrapped across comment lines) and read as the live pin reads it: each is found.
        var staleSentences = new[]
        {
            ("held", "so an access-modified const or a multi-line parameter list is not read"),
            ("wide", "an opener right after a line ending in '=' or '=>' is skipped"),
        };
        string[] Stale(Func<string, string> block) => staleSentences
            .Where(x => block(x.Item1).Contains(x.Item2, StringComparison.Ordinal)).Select(x => x.Item2).ToArray();
        var staleLeft = Stale(x => x == "held" ? heldAbove : wideAbove);
        var stalePlants = new[]
        {
            ("held", flippedHeld, "    // P2-73: and a member's parameter list closes on it, so an access-modified\n"
                + "    // const or a multi-line parameter list is not read.\n"),
            ("wide", "static int MacWide" + "Names(", "    // P2-76: an opener right after a line ending in '=' or\n"
                + "    // '=>' is skipped (planted).\n"),
        };
        var staleFound = stalePlants
            .Select(x => (Key: x.Item1, Block: MacCommentText(MacCommentAbove(PlantAbove(x.Item2, x.Item3), x.Item2))))
            .Select(x => string.Join(" ; ", Stale(y => y == x.Key ? x.Block : ""))).ToArray();
        check(staleLeft.Length == 0
            && staleFound.SequenceEqual(staleSentences.Select(x => x.Item2), StringComparer.Ordinal),
            "static pin (P2-78): the flipped P2-73 and P2-76 sentences above MacWideHeldNames and MacWideNames are"
            + " reworded; planted back into this file's blocks, each old sentence is found",
            "left=[" + string.Join("] [", staleLeft) + "] planted=[" + string.Join("] [", staleFound) + "]");

        // P2-79: a char run in parentheses joined to a string literal is summed as C# sums it (one char alone in them
        // kept as its text), and a string-led run keeps each char as its text, since a string plus a char is a string
        // (stated above MacNameLiterals). Planted, "x" + ('a' + 'b') reads x195 and "x" + 'a' + 'b' reads xab.
        var parenReads = new[]
        {
            "            \"x\" + ('a' + 'b')", "            ('a' + 'b') + \"c\"", "            \"x\" + ('a')",
            "            \"x\" + 'a' + 'b'", "            \"x\" + 'a' + 'b' + \"c\"", "            F('a') + \"c\"",
            "            'a' + 'b' + \"c\" + 'd' + 'e'",
        }.Select(MacNameLiterals).ToArray();
        var parenStated = literalsAbove.Contains("a char run in parentheses joined to a string literal is summed",
                StringComparison.Ordinal)
            && literalsAbove.Contains("a string-led run keeps each char as its text", StringComparison.Ordinal);
        check(parenStated && parenReads.SequenceEqual(new[] { "x195", "195c", "xa", "xab", "xabc", "c", "195cde" },
                StringComparer.Ordinal),
            "static pin self-test (P2-79): MacNameLiterals reads a parenthesized char run and a string-led one as C#"
            + " does; planted, \"x\" + ('a' + 'b') reads x195 and \"x\" + 'a' + 'b' reads xab",
            "stated=" + MacBool(parenStated) + " read=[" + string.Join("] [", parenReads) + "]");

        // P2-79: the stated C# 11 limit of MacOpenLiteral (a hole of a regular interpolated literal running onto a
        // later line is not followed) is pinned by a plant: the literal is cut at its line's end, read as no open
        // literal, so a stale list after the hole on the next line is not found, though C# reads it into the name.
        var holeCutPlant = "a(\n            \"static pin (w): a\"\n            + $\" b {F(\n                1)} naming P2-6"
            + "0 or P2-61\",\n            \"d\");\n";
        var holeCutOpen = MacNumber(MacOpenLiteral(holeCutPlant.Split('\n')[2] + "\n" + holeCutPlant.Split('\n')[3]
            + "\n").From);
        var holeCutFound = string.Join(" ; ", MacStaleTagNames(holeCutPlant, MacCommentTags));
        var holeCutStated = openAbove.Contains("a C# 11 hole of a regular interpolated literal running onto a later"
                + " line is not followed either", StringComparison.Ordinal)
            && openAbove.Contains("pinned by a plant: the literal is cut at its line's end", StringComparison.Ordinal);
        check(holeCutStated && holeCutOpen == "-1" && holeCutFound == "",
            "static pin self-test (P2-79): MacOpenLiteral cuts a regular literal whose C# 11 hole runs onto a later"
            + " line at its line's end; planted, the list after the hole is not found (stated limit)",
            "stated=" + MacBool(holeCutStated) + " open=" + holeCutOpen + " found=[" + holeCutFound + "]");

        // P2-79: the P2-78 run-leg pin reads its sentence through MacCommentAbove; planted, a copy of this file's text
        // with that sentence's comment lines removed reads no such sentence above the char-helper count (the
        // block itself still found, its bump rule read), so the pin fails on it.
        var legCopy = raw.Replace("\r\n", "\n").Split('\n').ToList();
        var legAt = LegCut(legCopy);
        var legPlantAbove = MacCommentAbove(string.Join("\n", legCopy), "var (char" + "Helper, charCopies) = ");
        var legPlantStated = legPlantAbove.Contains("also run on core and core-windows", StringComparison.Ordinal);
        check(legStated && legAt > 0 && !legPlantStated && legPlantAbove.Contains("bump rule", StringComparison.Ordinal),
            "static pin self-test (P2-79): the P2-78 run-leg pin fails on a copy of this file without its sentence;"
            + " planted through the same reader, the sentence is not found",
            "live=" + MacBool(legStated) + " cut=" + MacNumber(legAt) + " planted=" + MacBool(legPlantStated));

        // P2-79: MacHolderDeclaration and MacHolderParameters read a parameter list with nested parentheses
        // (default(int)) and MacHolder closes a multi-line one where its parentheses balance (stated above
        // MacWideHeldNames). Planted, one-line and multi-line lists holding default(int) are held, each name read once.
        var nestedPlants = new[]
        {
            new[] { "    static string N(int a = default(int)) =>", boundName },
            new[] { "    static string N(int a = default(int),", "        int b = default(int)) =>", boundName },
            new[] { "    static string N(int a,", "        int b = default(int),", "        int c = 0) =>", boundName },
        };
        var nestedRead = nestedPlants.Select(x => MacNumber(MacWideNames(x)) + "/" + MacNumber(MacWideHeldNames(x,
            MacLaterNameTags).Wide) + "/" + MacNumber(MacWideHeldNames(x, MacLaterNameTags).Read)).ToArray();
        var nestedHeldStated = heldAbove.Contains("a parameter list with nested parentheses", StringComparison.Ordinal);
        check(nestedHeldStated && nestedRead.SequenceEqual(new[] { "0/1/1", "0/1/1", "0/1/1" }, StringComparer.Ordinal),
            "static pin self-test (P2-79): MacWideHeldNames and MacWideNames read a parameter list with nested"
            + " parentheses; planted, default(int) on one line and across lines is held, the name read once",
            "stated=" + MacBool(nestedHeldStated) + " read=[" + string.Join(",", nestedRead) + "]");

        // P2-79: a line holding an open literal is read by the line read only up to that literal (MacOpenLiteral's
        // From), so the text MacOpenLiteralText reads is not read twice (stated above MacStaleTagNames). Planted, a
        // quote in a hole of a '$@"' literal opened on the opener line closed it early in the line read; the stale
        // list before the hole is found once.
        var twicePlant = "a(\n            \"static pin (w): a\" + $@\" naming P2-6" + "0 or P2-61 {F(\"x\")}\n"
            + "             b\",\n            \"d\");\n";
        var twiceFound = MacStaleTagNames(twicePlant, MacCommentTags);
        var twiceStated = joinAbove.Contains("read by the line read only up to that literal", StringComparison.Ordinal);
        check(twiceStated && twiceFound.SequenceEqual(new[] { "naming P2-6" + "0 or P2-61" }, StringComparer.Ordinal),
            "static pin self-test (P2-79): an opener line's open literal is read once, by MacOpenLiteralText, not by"
            + " MacNameLiterals too; planted, a list before a hole's quote is found once",
            "stated=" + MacBool(twiceStated) + " found=[" + string.Join("] [", twiceFound) + "]");

        // P2-80: the two P2-79 limits are pinned by plants: a char run in two parentheses (('a' + 'b')) is not read
        // (stated above MacNameLiterals), so "x" + (('a' + 'b')) reads x and (('a' + 'b')) + "c" reads c, though C#
        // reads x195 and 195c; a parameter list with two nested levels of parentheses is not read (stated above
        // MacWideHeldNames), so its name is read by MacWideNames as an opener, not as held (1/0/0).
        var twoParenReads = new[] { "            \"x\" + (('a' + 'b'))", "            (('a' + 'b')) + \"c\"" }
            .Select(MacNameLiterals).ToArray();
        var twoLevelPlants = new[]
        {
            new[] { "    static string N(int a = (int)(default(int))) =>", boundName },
            new[] { "    static string N(int a = (int)(default(int)),", "        int b = 0) =>", boundName },
            new[] { "    static string N(int a,", "        int b = (int)(default(int))) =>", boundName },
        };
        var twoLevelRead = twoLevelPlants.Select(x => MacNumber(MacWideNames(x)) + "/" + MacNumber(MacWideHeldNames(x,
            MacLaterNameTags).Wide) + "/" + MacNumber(MacWideHeldNames(x, MacLaterNameTags).Read)).ToArray();
        var twoParenStated = literalsAbove.Contains("P2-80: the run in two parentheses is pinned by a plant",
            StringComparison.Ordinal);
        var twoLevelStated = heldAbove.Contains("P2-80: the two nested levels are pinned by a plant",
            StringComparison.Ordinal);
        check(twoParenStated && twoLevelStated
            && twoParenReads.SequenceEqual(new[] { "x", "c" }, StringComparer.Ordinal)
            && twoLevelRead.SequenceEqual(new[] { "1/0/0", "1/0/0", "1/0/0" }, StringComparer.Ordinal),
            "static pin self-test (P2-80): the stated P2-79 limits are planted: a run in two parentheses is not read"
            + " and a list with two nested levels of parentheses is not held (stated limits)",
            "stated=" + MacBool(twoParenStated) + "/" + MacBool(twoLevelStated) + " read=[" + string.Join("] [",
                twoParenReads) + "] held=[" + string.Join(",", twoLevelRead) + "]");

        // P2-80: a parenthesized run led by a string is a string, so a char after it is joined as its text, as C#
        // does (stated above MacNameLiterals). Planted, "x" + ('a' + 'b') + 'c' reads x195c and "x" + ('a') + 'b' + 'c'
        // reads xabc; a run not led by a string keeps its P2-78 reading.
        var parenContReads = new[]
        {
            "            \"x\" + ('a' + 'b') + 'c'", "            \"x\" + ('a') + 'b' + 'c'",
            "            ('a' + 'b') + \"c\" + 'd'",
        }.Select(MacNameLiterals).ToArray();
        var parenContStated = literalsAbove.Contains("P2-80: a parenthesized run led by a string is a string",
            StringComparison.Ordinal);
        check(parenContStated && parenContReads.SequenceEqual(new[] { "x195c", "xabc", "195cd" }, StringComparer.Ordinal),
            "static pin self-test (P2-80): MacNameLiterals joins a char after a string-led parenthesized run as C#"
            + " does; planted, \"x\" + ('a' + 'b') + 'c' reads x195c",
            "stated=" + MacBool(parenContStated) + " read=[" + string.Join("] [", parenContReads) + "]");

        // P2-80: MacHolderList reads a char literal as text, so a default value holding a parenthesis in one
        // (char c = '(') neither opens nor closes the list (stated above MacHolderList). Planted on one line and across
        // lines, '(' and ')' are held, each name read once.
        var charParenPlants = new[]
        {
            new[] { "    static string N(char c = '(') =>", boundName },
            new[] { "    static string N(char c = ')') =>", boundName },
            new[] { "    static string N(char c = '(',", "        int b = 0) =>", boundName },
            new[] { "    static string N(int a,", "        char c = ')') =>", boundName },
        };
        var charParenRead = charParenPlants.Select(x => MacNumber(MacWideNames(x)) + "/" + MacNumber(MacWideHeldNames(x,
            MacLaterNameTags).Wide) + "/" + MacNumber(MacWideHeldNames(x, MacLaterNameTags).Read)).ToArray();
        var listAbove = MacCommentText(MacCommentAbove(raw, "const string MacHolder" + "List = "));
        var charParenStated = listAbove.Contains("P2-80: a char literal is read as text", StringComparison.Ordinal);
        check(charParenStated
            && charParenRead.SequenceEqual(new[] { "0/1/1", "0/1/1", "0/1/1", "0/1/1" }, StringComparer.Ordinal),
            "static pin self-test (P2-80): MacHolderList reads a char literal holding a parenthesis in a default value;"
            + " planted, char c = '(' and ')' on one line and across lines are held, the name read once",
            "stated=" + MacBool(charParenStated) + " read=[" + string.Join(",", charParenRead) + "]");

        // P2-80: the P2-77 sentence above MacHolder that P2-79 flipped (a list closing on the next line holding a ')')
        // is reworded as history. Planted, the old sentence put back into a copy of this file's block above MacHolder
        // (wrapped across two comment lines) is found by the same reader.
        var holderSignature = "static (int Head, string Text) MacHol" + "der(";
        const string holderStale = "for a parameter list left open on its line, the next line holding a ')'";
        var holderAbove = MacCommentText(MacCommentAbove(raw, holderSignature));
        var holderPlant = MacCommentText(MacCommentAbove(PlantAbove(holderSignature,
            "    // closes on (i, or, for a parameter list left open on its line, the next line\n"
            + "    // holding a ')') and Text its lines joined.\n"), holderSignature));
        var holderLeft = holderAbove.Contains(holderStale, StringComparison.Ordinal);
        var holderHistory = holderAbove.Contains("P2-77 took the next line holding a ')' then", StringComparison.Ordinal);
        var holderFound = holderPlant.Contains(holderStale, StringComparison.Ordinal);
        check(!holderLeft && holderHistory && holderFound,
            "static pin (P2-80): the flipped P2-77 sentence above MacHolder is reworded as history; planted back into"
            + " this file's block, the old sentence is found",
            "left=" + MacBool(holderLeft) + " history=" + MacBool(holderHistory) + " planted=" + MacBool(holderFound));

        // P2-80: the run-leg plant (LegCut) removes the P2-78 sentence's comment lines by their text, from its tag on,
        // not a fixed count of two. P2-82: the cut ends at the next tagged line or the code, and at the '.' stop P2-81
        // added. Planted, the sentence wrapped across three lines with a later tagged line after it: three lines
        // removed, the later line kept, the sentence not found.
        // P2-83: the cut stops after the first line ending in '.' that is not a dotted abbreviation (e.g., i.e.).
        var legLive = "also run on core and core-windows (scripts/verify.ps1 runs this project there), not on\n"
            + "        // the macOS leg alone, so a bump is read on all three.\n";
        var legThreeText = raw.Replace("\r\n", "\n");
        var legThree = legThreeText.Replace(legLive, "also run on core and core-windows\n"
            + "        // (scripts/verify.ps1 runs this project there), not on the macOS leg alone,\n"
            + "        // so a bump is read on all three.\n        // P2-80: a later tagged line, kept.\n")
            .Split('\n').ToList();
        var legLiveCopy = legThreeText.Split('\n').ToList();
        var (legLiveCut, legThreeCut) = (LegCut(legLiveCopy), LegCut(legThree));
        var legThreeAbove = MacCommentText(MacCommentAbove(string.Join("\n", legThree),
            "var (char" + "Helper, charCopies) = "));
        var legThreeOk = !legThreeAbove.Contains("also run on core", StringComparison.Ordinal)
            && !legThreeAbove.Contains("so a bump is read on all three", StringComparison.Ordinal)
            && legThreeAbove.Contains("bump rule", StringComparison.Ordinal)
            && legThreeAbove.Contains("P2-80: a later tagged line, kept.", StringComparison.Ordinal);
        check(legThreeText.Contains(legLive, StringComparison.Ordinal) && legLiveCut == 2 && legThreeCut == 3 && legThreeOk,
            "static pin self-test (P2-80): the run-leg plant removes the P2-78 sentence's lines by their text; planted"
            + " across three lines, three are removed and the next tagged line kept",
            "live=" + MacNumber(legLiveCut) + " planted=" + MacNumber(legThreeCut) + " read=" + MacBool(legThreeOk));

        // P2-81: the stated MacHolderList limit (an apostrophe outside a char literal is not read) was pinned by a
        // plant: a lone apostrophe in a comment inside a parameter list ended the list's read (1/0/0 then), on one line
        // and across lines; two such apostrophes paired as a char literal (0/1/1). P2-83: comments inside the list are
        // skipped, so all three plants are held, each name read once (0/1/1; the P2-81 limit flipped).
        var aposPlants = new[]
        {
            new[] { "    static string N(int a /* it's */) =>", boundName },
            new[] { "    static string N(int a, // it's", "        int b = 0) =>", boundName },
            new[] { "    static string N(int a /* it's, it's */) =>", boundName },
        };
        var aposRead = aposPlants.Select(x => MacNumber(MacWideNames(x)) + "/" + MacNumber(MacWideHeldNames(x,
            MacLaterNameTags).Wide) + "/" + MacNumber(MacWideHeldNames(x, MacLaterNameTags).Read)).ToArray();
        var aposStated = listAbove.Contains("P2-81: the apostrophe limit was pinned by a plant then",
            StringComparison.Ordinal);
        check(aposStated && aposRead.SequenceEqual(new[] { "0/1/1", "0/1/1", "0/1/1" }, StringComparer.Ordinal),
            "static pin self-test (P2-81): the MacHolderList apostrophe plants are held since P2-83 skips comments: a"
            + " lone apostrophe in a comment inside a parameter list leaves the holder read",
            "stated=" + MacBool(aposStated) + " read=[" + string.Join(",", aposRead) + "]");

        // P2-81: LegCut ends the cut at the P2-78 sentence's last line (one ending in '.'), so an untagged comment line
        // after it is kept. Planted, an untagged line after the live sentence: two lines removed, the untagged one
        // kept and read above the char-helper count, the sentence not found.
        var legUntagged = legThreeText.Replace(legLive, legLive + "        // an untagged line after it, kept.\n")
            .Split('\n').ToList();
        var legUntaggedCut = LegCut(legUntagged);
        var legUntaggedAbove = MacCommentText(MacCommentAbove(string.Join("\n", legUntagged),
            "var (char" + "Helper, charCopies) = "));
        var legUntaggedOk = !legUntaggedAbove.Contains("also run on core", StringComparison.Ordinal)
            && legUntaggedAbove.Contains("an untagged line after it, kept.", StringComparison.Ordinal);
        check(legUntaggedCut == 2 && legUntaggedOk,
            "static pin self-test (P2-81): the run-leg plant stops at the P2-78 sentence's end; planted, an untagged"
            + " comment line after it is kept",
            "cut=" + MacNumber(legUntaggedCut) + " read=" + MacBool(legUntaggedOk));

        // P2-82: an apostrophe inside a string literal in a comment within a parameter list (/* "it's" */) is read in
        // that literal, so the list is read and its name held (0/1/1), on one line and across lines (stated above
        // MacHolderList); the two-apostrophe reading (/* it's, it's */ and // it's, it's across lines: 0/1/1) was kept
        // as measured, the reader not skipping comments then (P2-83 skips them; the readings stay 0/1/1).
        var strAposPlants = new[]
        {
            new[] { "    static string N(int a /* \"it's\" */) =>", boundName },
            new[] { "    static string N(int a, // \"it's\"", "        int b = 0) =>", boundName },
            new[] { "    static string N(int a /* it's, it's */) =>", boundName },
            new[] { "    static string N(int a, // it's, it's", "        int b = 0) =>", boundName },
        };
        var strAposRead = strAposPlants.Select(x => MacNumber(MacWideNames(x)) + "/" + MacNumber(MacWideHeldNames(x,
            MacLaterNameTags).Wide) + "/" + MacNumber(MacWideHeldNames(x, MacLaterNameTags).Read)).ToArray();
        var strAposStated = listAbove.Contains("P2-82: an apostrophe inside a string literal",
            StringComparison.Ordinal);
        var twoAposStated = listAbove.Contains("the two-apostrophe reading (0/1/1) was kept as measured then",
            StringComparison.Ordinal);
        check(strAposStated && twoAposStated
            && strAposRead.SequenceEqual(new[] { "0/1/1", "0/1/1", "0/1/1", "0/1/1" }, StringComparer.Ordinal),
            "static pin self-test (P2-82): an apostrophe in a string literal in a comment inside a parameter list is"
            + " read in that literal, the list held; the two-apostrophe reading is kept as measured",
            "stated=" + MacBool(strAposStated) + "/" + MacBool(twoAposStated) + " read=["
            + string.Join(",", strAposRead) + "]");

        // P2-82: stated limit of LegCut's '.' end rule then: a wrapped line inside the P2-78 sentence ending in '.' (a
        // wrap after 'e.g.') ended the cut there, one line removed. P2-83 flipped it: planted, the sentence wrapped
        // after 'e.g.' is removed whole (two lines), none of it read above the char-helper count.
        var legDotted = legThreeText.Replace(legLive, "also run on core and core-windows, e.g.\n"
            + "        // under scripts/verify.ps1, not on the macOS leg alone, so a bump is read on all three.\n")
            .Split('\n').ToList();
        var legDottedCut = LegCut(legDotted);
        var legDottedAbove = MacCommentText(MacCommentAbove(string.Join("\n", legDotted),
            "var (char" + "Helper, charCopies) = "));
        var legDottedOk = !legDottedAbove.Contains("also run on core", StringComparison.Ordinal)
            && !legDottedAbove.Contains("so a bump is read on all three.", StringComparison.Ordinal);
        var legDottedStated = MacCommentText(MacCommentAbove(raw, "static int Leg" + "Cut(")).Contains(
            "P2-82: a line inside the sentence ending in '.' (a wrap after 'e.g.') ended the cut there then",
            StringComparison.Ordinal);
        check(legDottedStated && legDottedCut == 2 && legDottedOk,
            "static pin self-test (P2-82): the stated run-leg limit (a wrap after 'e.g.' ended the cut) is history;"
            + " planted after 'e.g.', the whole sentence is removed since P2-83",
            "stated=" + MacBool(legDottedStated) + " cut=" + MacNumber(legDottedCut) + " read=" + MacBool(legDottedOk));

        // P2-82: the P2-80 comment above legLive names the '.' stop P2-81 added; planted back into this file's block,
        // the old wording (up to the next tagged line or the code) is found by the same reader.
        var legLiveSignature = "var leg" + "Live = ";
        const string legStale = "from its tag up to the next tagged line or the code, not a fixed count of two";
        var legLiveAbove = MacCommentText(MacCommentAbove(raw, legLiveSignature));
        var legLivePlant = MacCommentText(MacCommentAbove(PlantAbove(legLiveSignature,
            "        // P2-80: the run-leg plant (LegCut) removes the P2-78 sentence's comment lines by their"
            + " text, from its tag up\n        // to the next tagged line or the code, not a fixed count of two.\n"),
            legLiveSignature));
        var legStaleLeft = legLiveAbove.Contains(legStale, StringComparison.Ordinal);
        var legDotNamed = legLiveAbove.Contains("P2-83: the cut stops after the first line ending in '.'",
            StringComparison.Ordinal);
        var legStaleFound = legLivePlant.Contains(legStale, StringComparison.Ordinal);
        check(!legStaleLeft && legDotNamed && legStaleFound,
            "static pin (P2-82): the P2-80 comment above legLive names LegCut's '.' stop; planted back into this"
            + " file's block, the old wording is found",
            "left=" + MacBool(legStaleLeft) + " dot=" + MacBool(legDotNamed) + " planted=" + MacBool(legStaleFound));

        // P2-83: the comment above MacHolderList cites the P2-82 runs (red 48247691175, green 48250123610).
        var runsCited = listAbove.Contains("red 48247691175", StringComparison.Ordinal)
            && listAbove.Contains("green 48250123610", StringComparison.Ordinal);
        check(runsCited,
            "static pin (P2-83): the comment above MacHolderList cites the P2-82 runs, red 48247691175 and green"
            + " 48250123610",
            "cited=" + MacBool(runsCited));

        // P2-83: MacHolderList and MacHolder skip comments inside a parameter list (a '/* */' one and a '//' one to the
        // line's end; stated above MacHolderList), so a lone apostrophe or a parenthesis in a comment leaves the list
        // read as a plain one: planted, each list is held and its name read once (0/1/1), as are the P2-82
        // apostrophe-in-string and two-apostrophe plants; a '//' inside a string literal is no comment (planted).
        var skipPlants = new[]
        {
            new[] { "    static string N(int a /* it's */) =>", boundName },
            new[] { "    static string N(int a, // it's", "        int b = 0) =>", boundName },
            new[] { "    static string N(int a /* ) */) =>", boundName },
            new[] { "    static string N(int a, // (", "        int b = 0) =>", boundName },
            new[] { "    static string N(int a, // )", "        int b = 0) =>", boundName },
            new[] { "    static string N(string s = \"//\",", "        int b = 0) =>", boundName },
        }.Concat(strAposPlants).ToArray();
        var skipRead = skipPlants.Select(x => MacNumber(MacWideNames(x)) + "/" + MacNumber(MacWideHeldNames(x,
            MacLaterNameTags).Wide) + "/" + MacNumber(MacWideHeldNames(x, MacLaterNameTags).Read)).ToArray();
        var skipStated = listAbove.Contains("P2-83: comments inside the list are skipped", StringComparison.Ordinal);
        check(skipStated && skipRead.All(x => x == "0/1/1"),
            "static pin self-test (P2-83): MacHolderList and MacHolder skip a comment inside a parameter list; planted,"
            + " a lone apostrophe or a parenthesis in one leaves the list held, its name read once",
            "stated=" + MacBool(skipStated) + " read=[" + string.Join(",", skipRead) + "]");

        // P2-83: LegCut ends at the P2-78 sentence's real last line: a wrapped line ending in a dotted abbreviation
        // (e.g., i.e.) is no sentence end, so the whole sentence is removed. Planted after 'e.g.' and 'i.e.': two lines
        // removed, the sentence not found, the bump rule still read above the char-helper count.
        var legRealCuts = new[] { "e.g.", "i.e." }.Select(realWrap =>
        {
            var realCopy = legThreeText.Replace(legLive, "also run on core and core-windows, " + realWrap + "\n"
                + "        // under scripts/verify.ps1, not on the macOS leg alone, so a bump is read on all three.\n")
                .Split('\n').ToList();
            var realCut = LegCut(realCopy);
            var realAbove = MacCommentText(MacCommentAbove(string.Join("\n", realCopy),
                "var (char" + "Helper, charCopies) = "));
            var realGone = !realAbove.Contains("also run on core", StringComparison.Ordinal)
                && !realAbove.Contains("so a bump is read on all three", StringComparison.Ordinal)
                && realAbove.Contains("bump rule", StringComparison.Ordinal);
            return MacNumber(realCut) + "/" + MacBool(realGone);
        }).ToArray();
        check(legRealCuts.SequenceEqual(new[] { "2/True", "2/True" }, StringComparer.Ordinal),
            "static pin self-test (P2-83): the run-leg plant ends at the P2-78 sentence's real last line; planted, a"
            + " wrap after 'e.g.' or 'i.e.' keeps no part of the sentence",
            "read=[" + string.Join(",", legRealCuts) + "]");

        // P2-83: the comment above legLive and the LegCut header name the '.' stop in one wording (legDotWording, on
        // one line in each), the older wordings gone from both. Planted, another wording above legLive is read as
        // apart (the two blocks no longer share it).
        const string legDotWording = "stops after the first line ending in '.' that is not a dotted abbreviation"
            + " (e.g., i.e.)";
        static bool LegDotUnified(string dotText)
        {
            var dotLive = MacCommentText(MacCommentAbove(dotText, "var leg" + "Live = "));
            var dotCut = MacCommentText(MacCommentAbove(dotText, "static int Leg" + "Cut("));
            var dotOld = new[] { "or after a line ending in '.'", "(one ending in '.')" };
            return dotLive.Contains("P2-83: the cut " + legDotWording, StringComparison.Ordinal)
                && dotCut.Contains("P2-83: LegCut " + legDotWording, StringComparison.Ordinal)
                && !dotOld.Any(x => dotLive.Contains(x, StringComparison.Ordinal)
                    || dotCut.Contains(x, StringComparison.Ordinal));
        }
        var dotUnified = LegDotUnified(legThreeText);
        var dotApart = LegDotUnified(legThreeText.Replace("// P2-83: the cut " + legDotWording,
            "// P2-83: the cut stops after a line ending in '.'"));
        check(dotUnified && !dotApart,
            "static pin (P2-83): the comment above legLive and the LegCut header name the '.' stop in one wording;"
            + " planted, another wording above legLive is read as apart",
            "unified=" + MacBool(dotUnified) + " planted=" + MacBool(dotApart));

        // P2-84: the comment above MacHolderList cites the P2-83 runs (red 48367945881, green 48372653608).
        var runs83Cited = listAbove.Contains("red 48367945881", StringComparison.Ordinal)
            && listAbove.Contains("green 48372653608", StringComparison.Ordinal);
        check(runs83Cited,
            "static pin (P2-84): the comment above MacHolderList cites the P2-83 runs, red 48367945881 and green"
            + " 48372653608",
            "cited=" + MacBool(runs83Cited));

        // P2-84: LegCut reads a wrapped line ending in 'etc.' or a dotted abbreviation as a sentence end only when the
        // next comment line opens with a capital letter (stated above LegCut). Planted, each copy's cut and whether
        // the live sentence is gone above the char-helper count, and whether the line after it is kept there:
        // a wrap after 'etc.' (two lines removed, the whole sentence); a sentence really ending on 'U.S.' with a
        // capital-led line after it (two removed, that line kept); stated limits: a lowercase-led line after 'U.S.'
        // is removed with it (three), and a wrap after 'e.g.' before a capital-led line ends the cut there (one).
        var legAbbreviated = new[]
        {
            ("also run on core and core-windows, scripts etc.\n        // under scripts/verify.ps1, not on the macOS"
                + " leg alone, so a bump is read on all three.\n", "so a bump is read on all three."),
            (legLive.Replace("on all three.", "on all three in the U.S.", StringComparison.Ordinal)
                + "        // An untagged line after it, kept.\n", "An untagged line after it, kept."),
            (legLive.Replace("on all three.", "on all three in the U.S.", StringComparison.Ordinal)
                + "        // an untagged line after it, removed.\n", "an untagged line after it, removed."),
            ("also run on core and core-windows, e.g.\n        // Scripts/verify.ps1 runs it, not on the macOS leg"
                + " alone, so a bump is read on all three.\n", "Scripts/verify.ps1 runs it"),
        }.Select(plant =>
        {
            var abbrCopy = legThreeText.Replace(legLive, plant.Item1, StringComparison.Ordinal).Split('\n').ToList();
            var abbrCut = LegCut(abbrCopy);
            var abbrAbove = MacCommentText(MacCommentAbove(string.Join("\n", abbrCopy),
                "var (char" + "Helper, charCopies) = "));
            return MacNumber(abbrCut) + "/" + MacBool(!abbrAbove.Contains("also run on core", StringComparison.Ordinal))
                + "/" + MacBool(abbrAbove.Contains(plant.Item2, StringComparison.Ordinal));
        }).ToArray();
        var legCutAbove = MacCommentText(MacCommentAbove(raw, "static int Leg" + "Cut("));
        var abbrStated = legCutAbove.Contains("P2-84: a line ending in 'etc.' or a dotted abbreviation ends the sentence"
                + " only when the next comment line opens with a capital letter", StringComparison.Ordinal)
            && legCutAbove.Contains("Stated, planted: a lowercase-led line after a sentence really ending on an"
                + " abbreviation is removed with it", StringComparison.Ordinal);
        check(abbrStated && legAbbreviated.SequenceEqual(new[] { "2/True/False", "2/True/True", "3/True/False",
                "1/True/True" }, StringComparer.Ordinal),
            "static pin self-test (P2-84): the run-leg plant reads an abbreviation at a line's end by the next line;"
            + " planted, a wrap after 'etc.' keeps no part of the sentence and a real end on 'U.S.' keeps the next line",
            "stated=" + MacBool(abbrStated) + " read=[" + string.Join(",", legAbbreviated) + "]");

        // P2-84: MacHolder reads a one-line holder without its comments, as it reads a multi-line list's join (stated
        // above MacHolder). Planted, a member and a const whose '=>' or '=' is followed by a trailing '// comment',
        // the name on the next line, are held as the multi-line list with that comment is (each 0/1/1).
        var trailingPlants = new[]
        {
            new[] { "    static string N(int a) => // a note", boundName },
            new[] { "    const string N = // a note", boundName },
            new[] { "    static string N(int a,", "        int b = 0) => // a note", boundName },
        };
        var trailingRead = trailingPlants.Select(x => MacNumber(MacWideNames(x)) + "/" + MacNumber(MacWideHeldNames(x,
            MacLaterNameTags).Wide) + "/" + MacNumber(MacWideHeldNames(x, MacLaterNameTags).Read)).ToArray();
        var trailingStated = holderAbove.Contains("P2-84: a one-line holder is read without its comments too",
            StringComparison.Ordinal);
        check(trailingStated && trailingRead.SequenceEqual(new[] { "0/1/1", "0/1/1", "0/1/1" }, StringComparer.Ordinal),
            "static pin self-test (P2-84): a one-line holder with a trailing comment after its '=>' or '=' is read as"
            + " the multi-line join is; planted, the name on the next line is held, read once",
            "stated=" + MacBool(trailingStated) + " read=[" + string.Join(",", trailingRead) + "]");

        // P2-84: each item of MacHolderList is read atomically, so a comment read as one is never read again as plain
        // text (stated above MacHolderList). Planted, signature lines whose comment holds '(x))' and '=>' are no
        // closed declaration; under a mutant with the atomic group made plain, the comment's ')' closes the list.
        var atomicPlants = new[]
        {
            "    static string N(int a /* (x)) => */", "    static string N(int a, // (x)) =>",
            "    static string N(int a /* ) => */",
        };
        var atomicMutant = MacHolderDeclaration.Replace("(?>", "(?:", StringComparison.Ordinal);
        var atomicRead = atomicPlants.Select(x => MacBool(System.Text.RegularExpressions.Regex.IsMatch(x,
            MacHolderDeclaration)) + "/" + MacBool(System.Text.RegularExpressions.Regex.IsMatch(x, atomicMutant)))
            .ToArray();
        var atomicStated = listAbove.Contains("P2-84: each item of the list is read atomically", StringComparison.Ordinal);
        check(atomicStated && atomicRead.All(x => x == "False/True"),
            "static pin self-test (P2-84): MacHolderList's comment items cannot be read again as plain text; planted, a"
            + " comment holding '(' and ')' closes no list, as it does under a plain-group mutant",
            "stated=" + MacBool(atomicStated) + " read=[" + string.Join(",", atomicRead) + "]");

        // P2-80: the P2-78 run-leg sentence's comment lines in lines, removed; the count removed (-1 when not found).
        // P2-81: the cut ends at the sentence's last line, a tagged line or the code (planted).
        // P2-82: a line inside the sentence ending in '.' (a wrap after 'e.g.') ended the cut there then, the rest of
        // the sentence kept (a stated limit, planted: one line removed; P2-83 flipped it, planted: two removed).
        // P2-83: LegCut stops after the first line ending in '.' that is not a dotted abbreviation (e.g., i.e.).
        // P2-84: a line ending in 'etc.' or a dotted abbreviation ends the sentence only when the next comment line
        // opens with a capital letter, so a wrap after 'etc.' keeps no part of the sentence and a sentence really
        // ending on 'U.S.' keeps a capital-led line after it (planted). Stated, planted: a lowercase-led line after a
        // sentence really ending on an abbreviation is removed with it, and a wrap after 'e.g.' before a capital-led
        // line ends the cut there.
        static int LegCut(List<string> lines)
        {
            static bool SentenceEnd(string x, string next) => x.TrimEnd().EndsWith('.')
                && (!System.Text.RegularExpressions.Regex.IsMatch(x.TrimEnd(), @"(?<![\w.])(?:(?:\w\.){2,}|etc\.)$")
                    || System.Text.RegularExpressions.Regex.IsMatch(next, @"^\s*//\s*[A-Z]"));
            var at = lines.FindIndex(x => x.TrimStart().StartsWith("// P2-78: these checks also run on core",
                StringComparison.Ordinal));
            var end = at + 1;
            while (at >= 0 && end < lines.Count && lines[end].TrimStart().StartsWith("//", StringComparison.Ordinal)
                && !lines[end].TrimStart().StartsWith("// P2-", StringComparison.Ordinal)
                && !SentenceEnd(lines[end - 1], lines[end])) end++;
            if (at >= 0) lines.RemoveRange(at, end - at);
            return at < 0 ? -1 : end - at;
        }
    }

    // P2-25: the -ExternalEdits fake keeps at most the MirrorJournal retained-entry capacity (DefaultCapacity unless the
    // test-only lever Set-FakeJournalCapacity, before the first entry, sets a smaller one), drops the oldest entries over
    // all documents past it and counts them in dropped, and reports journal_complete false when FirstRetainedSequence >
    // after_sequence + 1, as MirrorJournalTracker does. One scenario, run on a fake with capacity 2 and on a default fake,
    // in process: A read; two external moves under A; a peek of A; a move under B (the capped fake drops sequence 1); a
    // peek of A, a peek of A after sequence 1, a first read of B, a read of A; two moves under A (two more drops); reads of
    // A and B; a peek of A from sequence 0; a recorder failure and a peek of A. Every reply equals RevitJournalQuery.RawRead
    // over a Core MirrorJournalTracker whose MirrorJournal has the same capacity and records the same commits, member for
    // member; the capped fake's replies before its first drop are byte-equal to the default fake's. Two edge scenarios in
    // the same child: a default fake fed 1026 entries (DefaultCapacity enforced: 1024 held from sequence 3, 2 dropped) and
    // a capacity-1 fake after two moves (sequence 2 held, 1 dropped), each against a Core journal of that capacity.
    const string RetentionScript = """
        param([string]$Executor, [string]$DocumentUid)
        $ErrorActionPreference = 'Stop'
        . $Executor
        $a = '/fake/Drift-Doc-A.rvt'; $b = '/fake/Drift-Doc-B.rvt'
        function Line([string]$Path, [string]$Journal) { '{"DocumentPath":"' + $Path + '","Operation":"journal.read","UniqueId":null,"Metres":[],"Journal":' + $Journal + '}' }
        function Env([string]$Path, [string]$Id, [string]$Command, [string]$Arguments) { '{"protocol_version":1,"operation_id":"' + $Id + '","document":{"path":"' + $Path + '","unique_id":"' + $DocumentUid + '"},"command":"' + $Command + '","args":' + $Arguments + '}' }
        function Ok($State, [string]$Path, [string]$Id, [string]$Command, [string]$Arguments) {
            $reply = Invoke-FakeRevitCommand $State (Env $Path $Id $Command $Arguments)
            if (($reply | ConvertFrom-Json).status -ne 'succeeded') { throw "$Id ($Command) did not succeed: $reply" }
            return $reply
        }
        function Wire($State, [string]$Line) { try { Invoke-FakeRevitWire $State $Line } catch { '<threw: ' + $_.Exception.Message + '>' } }
        function Refused([scriptblock]$Action) { try { $null = & $Action; 'accepted' } catch { 'refused: ' + $_.Exception.Message } }
        function Scenario([int]$Capacity) {
            $r = [ordered]@{}
            $s = New-FakeRevitState $DocumentUid @{} @('x-1', 'x-2', 'x-3', 'x-4', 'x-5')
            if ($Capacity -gt 0) { Set-FakeJournalCapacity $s $Capacity }
            $r.capacity = [string]$s.JournalCapacity
            $level = [string]@((Ok $s $a 'levels' 'query.levels' '{}' | ConvertFrom-Json).readback.levels)[0].unique_id
            $r.wall = [string]@((Ok $s $a 'wall-1' 'wall.create' ('{"level":"' + $level + '","type":"T1","height_mm":3000,"curve":{"kind":"line","start":[0,0],"end":[5000,0]}}') | ConvertFrom-Json).created)[0]
            $move = '{"element_uids":["' + $r.wall + '"],"vector_mm":[250,0,0]}'
            $r.s0 = Ok $s $a 'snapshot-0' 'query.snapshot' '{}'
            $r.a0 = Wire $s (Line $a 'null')
            $null = Ok $s $a 'x-1' 'element.move' $move
            $null = Ok $s $a 'x-2' 'element.move' $move
            $r.s1 = Ok $s $a 'snapshot-1' 'query.snapshot' '{}'
            $r.a1 = Wire $s (Line $a '{"peek":true}')
            $null = Ok $s $b 'x-3' 'element.move' $move
            $r.s2 = Ok $s $a 'snapshot-2' 'query.snapshot' '{}'
            $r.a2 = Wire $s (Line $a '{"peek":true}')
            $r.a3 = Wire $s (Line $a '{"peek":true,"after_sequence":1}')
            $r.b0 = Wire $s (Line $b 'null')
            $r.a4 = Wire $s (Line $a 'null')
            $null = Ok $s $a 'x-4' 'element.move' $move
            $null = Ok $s $a 'x-5' 'element.move' $move
            $r.s3 = Ok $s $a 'snapshot-3' 'query.snapshot' '{}'
            $r.a5 = Wire $s (Line $a 'null')
            $r.b1 = Wire $s (Line $b 'null')
            $r.a6 = Wire $s (Line $a '{"peek":true,"after_sequence":0}')
            Add-FakeRecorderFailure $s
            $r.a7 = Wire $s (Line $a '{"peek":true}')
            # The Core journal's capacity is fixed when it is made: once an entry is held the lever is refused.
            $r.late = Refused { Set-FakeJournalCapacity $s 1 }
            return $r
        }
        $out = [ordered]@{ capped = Scenario 2; default = Scenario 0 }
        $out.zero = Refused { Set-FakeJournalCapacity (New-FakeRevitState $DocumentUid @{} @('x-1')) 0 }
        $legacy = New-FakeRevitState $DocumentUid
        $out.legacy = Refused { Set-FakeJournalCapacity $legacy 2 }
        $out.legacy_read = Wire $legacy (Line $a 'null')
        # The default capacity enforced: 1026 entries fed straight into a default -ExternalEdits state.
        $bulk = New-FakeRevitState $DocumentUid @{} @('x-1')
        $out.bulk_snapshot = Ok $bulk $a 'snapshot-bulk' 'query.snapshot' '{}'
        foreach ($n in 1..1026) { Add-FakeJournalEntry $bulk $a 'Move' @() @('u-bulk') @() }
        $out.bulk_capacity = [string]$bulk.JournalCapacity
        $out.bulk_retained = [string]$bulk.Journal.Count
        $out.bulk_first = [string]$bulk.Journal[0].sequence
        $out.bulk_dropped = [string]$bulk.JournalDropped
        $out.bulk_r0 = Wire $bulk (Line $a '{"peek":true,"after_sequence":0,"max_entries":1}')
        $out.bulk_r2 = Wire $bulk (Line $a '{"peek":true,"after_sequence":2,"max_entries":1}')
        $out.bulk_read = Wire $bulk (Line $a '{"max_entries":1}')
        # The smallest capacity: 1, then two external moves under A.
        $one = New-FakeRevitState $DocumentUid @{} @('x-1', 'x-2')
        Set-FakeJournalCapacity $one 1
        $level = [string]@((Ok $one $a 'levels' 'query.levels' '{}' | ConvertFrom-Json).readback.levels)[0].unique_id
        $out.one_wall = [string]@((Ok $one $a 'wall-1' 'wall.create' ('{"level":"' + $level + '","type":"T1","height_mm":3000,"curve":{"kind":"line","start":[0,0],"end":[5000,0]}}') | ConvertFrom-Json).created)[0]
        $move = '{"element_uids":["' + $out.one_wall + '"],"vector_mm":[250,0,0]}'
        $null = Ok $one $a 'x-1' 'element.move' $move
        $null = Ok $one $a 'x-2' 'element.move' $move
        $out.one_snapshot = Ok $one $a 'snapshot-one' 'query.snapshot' '{}'
        $out.one_capacity = [string]$one.JournalCapacity
        $out.one_retained = [string]$one.Journal.Count
        $out.one_dropped = [string]$one.JournalDropped
        $out.one_r1 = Wire $one (Line $a '{"peek":true,"after_sequence":1}')
        $out.one_r0 = Wire $one (Line $a '{"peek":true,"after_sequence":0}')
        $out.one_read = Wire $one (Line $a 'null')
        $out | ConvertTo-Json -Compress -Depth 5
        """;

    static void FakeRetentionChecks(string root, string pwsh)
    {
        void Check(bool condition, string name, string detail = "") => MirrorDriftLoopChecks.Check(condition, "fake retention: " + name, detail);
        var scratch = Path.Combine(Path.GetTempPath(), "bim-drift-retention-" + Guid.NewGuid().ToString("N"));
        Temporary.Add(scratch);
        Directory.CreateDirectory(scratch);
        var script = Path.Combine(scratch, "retention.ps1");
        File.WriteAllText(script, RetentionScript, Utf8);
        var start = new ProcessStartInfo(pwsh) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = Utf8 };
        foreach (var argument in new[] { "-NoProfile", "-File", script, "-Executor", Path.Combine(root, "tests", "integration", "fake-revit-command-executor.ps1"), "-DocumentUid", DocumentUid }) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("pwsh did not start");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(CallTimeoutMs)) { Kill(process); Check(false, "the in-process retention script finishes", "timed out"); return; }
        process.WaitForExit();
        var output = stdout.Result.Trim();
        if (process.ExitCode != 0 || !output.StartsWith('{')) { Check(false, "the in-process retention script runs (Set-FakeJournalCapacity sets a small journal capacity)", "exit " + process.ExitCode + " " + Head(output) + " " + Head(stderr.Result.ReplaceLineEndings(" "))); return; }
        using var parsed = JsonDocument.Parse(output);
        var top = parsed.RootElement;
        string T(string name) => top.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "<missing>";
        Check(T("zero").StartsWith("refused: ", StringComparison.Ordinal), "Set-FakeJournalCapacity refuses a capacity below 1 (journal_capacity_invalid)", T("zero"));
        Check(T("legacy").StartsWith("refused: ", StringComparison.Ordinal), "Set-FakeJournalCapacity refuses a state without -ExternalEdits", T("legacy"));
        Check(T("legacy_read").Contains("\"dropped\":0,", StringComparison.Ordinal) && T("legacy_read").Contains("\"journal_complete\":true,", StringComparison.Ordinal),
            "a legacy state's reply after the refused lever still reports nothing dropped", T("legacy_read"));
        const string a = "/fake/Drift-Doc-A.rvt", b = "/fake/Drift-Doc-B.rvt";
        static MirrorSnapshot Snap(string response) { using var reply = JsonDocument.Parse(response); return MirrorDrift.ParseSnapshot(reply.RootElement.GetProperty("readback").GetRawText()); }

        // What each read says about retention, from a reply.
        static string Shape(string reply)
        {
            try
            {
                using var document = JsonDocument.Parse(reply);
                var body = document.RootElement;
                var report = body.GetProperty("report");
                return "dropped=" + body.GetProperty("dropped").GetInt64().ToString(CultureInfo.InvariantCulture)
                    + " after=" + report.GetProperty("after_sequence").GetInt64().ToString(CultureInfo.InvariantCulture)
                    + " complete=" + report.GetProperty("journal_complete").GetBoolean().ToString().ToLowerInvariant()
                    + " since=" + report.GetProperty("failures_since_baseline").GetInt64().ToString(CultureInfo.InvariantCulture)
                    + " entries=[" + string.Join(",", report.GetProperty("entries").EnumerateArray().Select(entry => entry.GetProperty("sequence").GetInt64().ToString(CultureInfo.InvariantCulture))) + "]";
            }
            catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or ArgumentException) { return "<no report> " + Head(reply); }
        }

        var replies = new Dictionary<string, Dictionary<string, string>>();
        foreach (var (run, capacity, cases) in new (string Run, int Capacity, (string Name, string Shape, string What)[] Cases)[]
        {
            ("capped", 2, new[]
            {
                ("a0", "dropped=0 after=0 complete=true since=0 entries=[]", "the first read of A: nothing recorded yet"),
                ("a1", "dropped=0 after=0 complete=true since=0 entries=[1,2]", "a peek of A at capacity: both entries held, nothing dropped"),
                ("a2", "dropped=1 after=0 complete=false since=0 entries=[2]", "a peek of A after B's move: sequence 1 dropped, FirstRetainedSequence 2 > after 0 + 1, incomplete"),
                ("a3", "dropped=1 after=1 complete=true since=0 entries=[2]", "a peek of A after sequence 1: FirstRetainedSequence 2 = after + 1, complete"),
                ("b0", "dropped=1 after=0 complete=false since=0 entries=[3]", "the first read of B: no baseline, after 0, a dropped entry (of another document) makes it incomplete"),
                ("a4", "dropped=1 after=0 complete=false since=0 entries=[2]", "a read of A from its baseline 0: still incomplete"),
                ("a5", "dropped=3 after=3 complete=true since=0 entries=[4,5]", "a read of A after two more moves: sequences 2 and 3 dropped, but none after A's baseline 3"),
                ("b1", "dropped=3 after=3 complete=true since=0 entries=[]", "a read of B: B's entry 3 was dropped, but at its baseline, so complete"),
                ("a6", "dropped=3 after=0 complete=false since=0 entries=[4,5]", "a peek of A from sequence 0: three dropped, incomplete"),
                ("a7", "dropped=3 after=5 complete=false since=1 entries=[]", "a peek of A after a recorder failure: no drop since, but a failure, incomplete"),
            }),
            ("default", MirrorJournal.DefaultCapacity, new[]
            {
                ("a0", "dropped=0 after=0 complete=true since=0 entries=[]", "the first read of A"),
                ("a1", "dropped=0 after=0 complete=true since=0 entries=[1,2]", "a peek of A"),
                ("a2", "dropped=0 after=0 complete=true since=0 entries=[1,2]", "a peek of A after B's move: nothing dropped"),
                ("a3", "dropped=0 after=1 complete=true since=0 entries=[2]", "a peek of A after sequence 1"),
                ("b0", "dropped=0 after=0 complete=true since=0 entries=[3]", "the first read of B"),
                ("a4", "dropped=0 after=0 complete=true since=0 entries=[1,2]", "a read of A from its baseline 0"),
                ("a5", "dropped=0 after=3 complete=true since=0 entries=[4,5]", "a read of A after two more moves"),
                ("b1", "dropped=0 after=3 complete=true since=0 entries=[]", "a read of B"),
                ("a6", "dropped=0 after=0 complete=true since=0 entries=[1,2,4,5]", "a peek of A from sequence 0: every entry held"),
                ("a7", "dropped=0 after=5 complete=false since=1 entries=[]", "a peek of A after a recorder failure"),
            }),
        })
        {
            if (!top.TryGetProperty(run, out var result) || result.ValueKind != JsonValueKind.Object) { Check(false, run + " scenario ran", Head(output)); continue; }
            string R(string name) => result.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "<missing>";
            replies[run] = cases.ToDictionary(c => c.Name, c => R(c.Name));
            Check(R("capacity") == capacity.ToString(CultureInfo.InvariantCulture), run + ": the fake's journal capacity is " + capacity + (run == "default" ? " (MirrorJournal.DefaultCapacity)" : " (the lever)"), R("capacity"));
            Check(R("late").StartsWith("refused: ", StringComparison.Ordinal), run + ": Set-FakeJournalCapacity is refused once the journal holds an entry", R("late"));
            MirrorSnapshot s0, s1, s2, s3;
            try { (s0, s1, s2, s3) = (Snap(R("s0")), Snap(R("s1")), Snap(R("s2")), Snap(R("s3"))); }
            catch (Exception error) when (error is JsonException or ArgumentException or KeyNotFoundException or InvalidOperationException) { Check(false, run + ": the fake's query.snapshot readbacks parse as snapshots", error.Message); continue; }
            var wall = R("wall");

            // The production side: one Core journal with the same capacity and tracker, the same commits and reads.
            var tick = 0;
            var journal = new MirrorJournal(() => new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddSeconds(++tick), capacity);
            var tracker = new MirrorJournalTracker(journal);
            void Record(string path, string name, string[] modified, bool addIn = false) =>
                journal.Record(new MirrorJournalChange(DocumentUid, "TransactionCommitted", new[] { name }, addIn ? new[] { "x" } : Array.Empty<string>(), modified, Array.Empty<long>(), addIn) { DocumentPath = path });
            string Read(MirrorSnapshot snapshot, string path, bool peek = false, long? after = null) => RevitJournalQuery.RawRead(tracker, true, snapshot, path, new MirrorJournalReadOptions(after, peek));
            var production = new Dictionary<string, string>();
            Record(a, "BIM Agentic OS wall.create", Array.Empty<string>(), addIn: true);
            production["a0"] = Read(s0, a);
            Record(a, "Move", new[] { wall });
            Record(a, "Move", new[] { wall });
            production["a1"] = Read(s1, a, peek: true);
            Record(b, "Move", new[] { wall });
            production["a2"] = Read(s2, a, peek: true);
            production["a3"] = Read(s2, a, peek: true, after: 1);
            production["b0"] = Read(s2, b);
            production["a4"] = Read(s2, a);
            Record(a, "Move", new[] { wall });
            Record(a, "Move", new[] { wall });
            production["a5"] = Read(s3, a);
            production["b1"] = Read(s3, b);
            production["a6"] = Read(s3, a, peek: true, after: 0);
            journal.RecordFailure();
            production["a7"] = Read(s3, a, peek: true);
            Check(journal.Capacity == capacity && journal.Dropped == (run == "capped" ? 3 : 0), run + ": the Core journal holds the same capacity and dropped count", journal.Capacity + " " + journal.Dropped);

            foreach (var (name, shape, what) in cases)
            {
                var reply = R(name);
                Check(Shape(reply) == shape, run + " reply " + name + ": " + what + " (" + shape + ")", Shape(reply));
                Check(Uniform(reply) == Uniform(production[name]), run + " reply " + name + " equals RevitJournalQuery.RawRead over a Core tracker with capacity " + capacity + " and the same commits, member for member (diff included)", Uniform(reply) + " vs " + Uniform(production[name]));
            }
        }
        if (replies.TryGetValue("capped", out var capped) && replies.TryGetValue("default", out var unbounded))
        {
            // Before its first drop the capped fake answers byte for byte as the default one.
            foreach (var name in new[] { "a0", "a1" }) Check(capped[name] == unbounded[name], "capped reply " + name + " (nothing dropped yet) is byte-equal to the default fake's", capped[name] + " vs " + unbounded[name]);
            // The drift loop's reader sees the dropped entries as an incomplete journal.
            bool? Complete(string reply) { try { return MirrorDrift.ParseJournal(reply).Complete; } catch (ArgumentException) { return null; } }
            Check(Complete(capped["a2"]) == false && Complete(capped["a5"]) == true && Complete(unbounded["a2"]) == true, "MirrorDrift.ParseJournal reads the capped fake's dropped entries as an incomplete journal (a2) and a later baseline as complete (a5)",
                Complete(capped["a2"]) + " " + Complete(capped["a5"]) + " " + Complete(unbounded["a2"]));
        }

        // Each top-level reply's retention shape, and equality with the Core RawRead reply of the same name.
        void Compare(string label, int coreCapacity, Dictionary<string, string> production, (string Name, string Shape, string What)[] cases)
        {
            foreach (var (name, shape, what) in cases)
            {
                var reply = T(name);
                Check(Shape(reply) == shape, label + " reply " + name + ": " + what + " (" + shape + ")", Shape(reply));
                Check(Uniform(reply) == Uniform(production[name]), label + " reply " + name + " equals RevitJournalQuery.RawRead over a Core tracker with capacity " + coreCapacity + " and the same records, member for member (diff included)",
                    Uniform(reply) + " vs " + Uniform(production[name]));
            }
        }

        // The default capacity enforced: a default fake fed 1026 entries keeps the last 1024 (sequences 3..1026) and
        // counts 2 dropped, as a Core MirrorJournal at DefaultCapacity fed 1026 records.
        void BulkDefaultCapacity()
        {
            MirrorSnapshot snapshot;
            try { snapshot = Snap(T("bulk_snapshot")); }
            catch (Exception error) when (error is JsonException or ArgumentException or KeyNotFoundException or InvalidOperationException) { Check(false, "bulk: the default fake's query.snapshot readback parses as a snapshot", error.Message); return; }
            Check(T("bulk_capacity") == "1024" && T("bulk_retained") == "1024" && T("bulk_first") == "3" && T("bulk_dropped") == "2",
                "bulk: a default fake fed 1026 entries holds 1024 (MirrorJournal.DefaultCapacity), the first retained is sequence 3, and 2 are dropped",
                T("bulk_capacity") + " " + T("bulk_retained") + " " + T("bulk_first") + " " + T("bulk_dropped"));
            var tick = 0;
            var journal = new MirrorJournal(() => new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddSeconds(++tick));
            var tracker = new MirrorJournalTracker(journal);
            for (var n = 0; n < 1026; n++)
                journal.Record(new MirrorJournalChange(DocumentUid, "TransactionCommitted", new[] { "Move" }, Array.Empty<string>(), new[] { "u-bulk" }, Array.Empty<long>()) { DocumentPath = a });
            string Read(long? after, bool peek) => RevitJournalQuery.RawRead(tracker, true, snapshot, a, new MirrorJournalReadOptions(after, peek, 1));
            var production = new Dictionary<string, string>();
            production["bulk_r0"] = Read(0, true);
            production["bulk_r2"] = Read(2, true);
            production["bulk_read"] = Read(null, false);
            Check(journal.Capacity == MirrorJournal.DefaultCapacity && journal.Dropped == 2 && journal.FirstRetainedSequence == 3 && journal.Entries().Count == 1024,
                "bulk: the Core journal at DefaultCapacity fed the same 1026 records holds 1024 from sequence 3 and dropped 2",
                journal.Capacity + " " + journal.Dropped + " " + journal.FirstRetainedSequence + " " + journal.Entries().Count);
            Compare("bulk", MirrorJournal.DefaultCapacity, production, new[]
            {
                ("bulk_r0", "dropped=2 after=0 complete=false since=0 entries=[3]", "a peek after sequence 0: sequences 1 and 2 dropped, FirstRetainedSequence 3 > after + 1, incomplete"),
                ("bulk_r2", "dropped=2 after=2 complete=true since=0 entries=[3]", "a peek after sequence 2: FirstRetainedSequence 3 = after + 1, complete"),
                ("bulk_read", "dropped=2 after=0 complete=false since=0 entries=[3]", "the first read (no baseline, after 0): incomplete"),
            });
        }

        // The smallest capacity: capacity 1 and two external moves keep only sequence 2 and count 1 dropped.
        void CapacityOne()
        {
            MirrorSnapshot snapshot;
            try { snapshot = Snap(T("one_snapshot")); }
            catch (Exception error) when (error is JsonException or ArgumentException or KeyNotFoundException or InvalidOperationException) { Check(false, "capacity 1: the fake's query.snapshot readback parses as a snapshot", error.Message); return; }
            Check(T("one_capacity") == "1" && T("one_retained") == "1" && T("one_dropped") == "1", "capacity 1: two external moves leave one entry held and one dropped",
                T("one_capacity") + " " + T("one_retained") + " " + T("one_dropped"));
            var tick = 0;
            var journal = new MirrorJournal(() => new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddSeconds(++tick), 1);
            var tracker = new MirrorJournalTracker(journal);
            void Record(string name, string[] modified, bool addIn = false) =>
                journal.Record(new MirrorJournalChange(DocumentUid, "TransactionCommitted", new[] { name }, addIn ? new[] { "x" } : Array.Empty<string>(), modified, Array.Empty<long>(), addIn) { DocumentPath = a });
            Record("BIM Agentic OS wall.create", Array.Empty<string>(), addIn: true);
            Record("Move", new[] { T("one_wall") });
            Record("Move", new[] { T("one_wall") });
            string Read(long? after, bool peek) => RevitJournalQuery.RawRead(tracker, true, snapshot, a, new MirrorJournalReadOptions(after, peek));
            var production = new Dictionary<string, string>();
            production["one_r1"] = Read(1, true);
            production["one_r0"] = Read(0, true);
            production["one_read"] = Read(null, false);
            Check(journal.Capacity == 1 && journal.Dropped == 1 && journal.FirstRetainedSequence == 2 && journal.Entries().Count == 1,
                "capacity 1: the Core journal with capacity 1 fed the same moves holds sequence 2 and dropped 1",
                journal.Capacity + " " + journal.Dropped + " " + journal.FirstRetainedSequence + " " + journal.Entries().Count);
            Compare("capacity 1", 1, production, new[]
            {
                ("one_r1", "dropped=1 after=1 complete=true since=0 entries=[2]", "a peek after sequence 1: FirstRetainedSequence 2 = after + 1, complete"),
                ("one_r0", "dropped=1 after=0 complete=false since=0 entries=[2]", "a peek after sequence 0: sequence 1 dropped, incomplete"),
                ("one_read", "dropped=1 after=0 complete=false since=0 entries=[2]", "the first read (no baseline, after 0): incomplete"),
            });
        }

        BulkDefaultCapacity();
        CapacityOne();
    }

    // Snapshot pairs (MirrorSnapshot.ToJson shape) for the differ's field branches the fake's own snapshots never reach.
    static (string Name, string Before, string After)[] DiffCases()
    {
        const string l1 = "11111111-1111-4111-8111-111111111111", l2 = "22222222-2222-4222-8222-222222222222";
        const string e1 = "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa", e2 = "bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb", e3 = "cccccccc-cccc-4ccc-8ccc-cccccccccccc";
        static string N(double value) => value.ToString("R", CultureInfo.InvariantCulture);
        static string E(string id, string kind, double[] geometry, params string[] dependencies) => "{\"Id\":\"" + id + "\",\"Kind\":\"" + kind + "\",\"GeometryMetres\":[" + string.Join(",", geometry.Select(N))
            + "],\"Dependencies\":[" + string.Join(",", dependencies.Select(dependency => "\"" + dependency + "\"")) + "],\"Provenance\":{\"Source\":\"revit-snapshot\",\"Approval\":\"observed\"}}";
        static string S(string id, string uid, string category) => "{\"id\":\"" + id + "\",\"unique_id\":\"" + uid + "\",\"category\":\"" + category + "\"}";
        static string U(string category, string uid, string reason, string detail) => "{\"category\":\"" + category + "\",\"unique_id\":\"" + uid + "\",\"reason\":\"" + reason + "\",\"detail\":\"" + detail + "\"}";
        static string Snap(string[] elements, string[] sources, params string[] unmapped) => "{\"snapshot_version\":1,\"document_unique_id\":\"" + DocumentUid + "\",\"units\":\"m\",\"elements\":[" + string.Join(",", elements)
            + "],\"sources\":[" + string.Join(",", sources) + "],\"unmapped\":[" + string.Join(",", unmapped) + "]}";
        double[] wall = { 0, 0, 5, 0, 3, 0.2 };
        var level = E(l1, "level", new double[] { 0 });
        var levelSource = S(l1, "u-level", "level");
        return new[]
        {
            ("mapped_to_unmapped", Snap(new[] { level, E(e1, "wall", wall, l1) }, new[] { levelSource, S(e1, "u-wall", "wall") }),
                Snap(new[] { level }, new[] { levelSource }, U("wall", "u-wall", "curved_wall_unsupported", "curved wall"))),
            ("kind_change", Snap(new[] { E(e1, "wall", wall, l1) }, new[] { S(e1, "u-1", "wall") }), Snap(new[] { E(e1, "door", new double[] { 1, 0, 2, 0, 0, 2.1 }, l1, e2) }, new[] { S(e1, "u-1", "door") })),
            ("kind_case", Snap(new[] { E(e1, "Wall", wall, l1) }, new[] { S(e1, "u-1", "wall") }), Snap(new[] { E(e1, "Wall", new double[] { 0.5, 0, 5, 0, 3, 0.2 }, l1) }, new[] { S(e1, "u-1", "wall") })),
            ("geometry_length", Snap(new[] { E(e1, "wall", wall, l1) }, new[] { S(e1, "u-1", "wall") }), Snap(new[] { E(e1, "wall", new double[] { 0, 0, 5, 0, 3 }, l1) }, new[] { S(e1, "u-1", "wall") })),
            ("unnamed_geometry", Snap(new[] { E(e1, "beam", new double[] { 1, 2 }), E(e2, "wall", new double[] { 0, 0, 5, 0, 3 }) }, new[] { S(e1, "u-1", "beam"), S(e2, "u-2", "wall") }),
                Snap(new[] { E(e1, "beam", new double[] { 1, 3 }), E(e2, "wall", new double[] { 0, 1, 5, 0, 3 }) }, new[] { S(e1, "u-1", "beam"), S(e2, "u-2", "wall") })),
            ("dependencies", Snap(new[] { E(e1, "wall", wall, l1), E(e2, "wall", wall, l1) }, new[] { S(e1, "u-1", "wall"), S(e2, "u-2", "wall") }),
                Snap(new[] { E(e1, "wall", wall, l2, l1), E(e2, "wall", wall, l1.ToUpperInvariant()) }, new[] { S(e1, "u-1", "wall"), S(e2, "u-2", "wall") })),
            ("reason_detail", Snap(Array.Empty<string>(), Array.Empty<string>(), U("wall", "u-5", "curved_wall_unsupported", "curved wall"), U("floor", "u-6", "no_bim_ir_kind", "first")),
                Snap(Array.Empty<string>(), Array.Empty<string>(), U("wall", "u-5", "curtain_wall_unsupported", "curved wall"), U("floor", "u-6", "no_bim_ir_kind", "second"))),
            ("category", Snap(new[] { E(e1, "wall", wall, l1) }, new[] { S(e1, "u-1", "wall") }), Snap(new[] { E(e1, "wall", wall, l1) }, new[] { S(e1, "u-1", "generic") })),
            ("uid_case_duplicates_blank", Snap(new[] { E(e1, "wall", wall, l1), E(e2, "wall", wall, l1) }, new[] { S(e1, "U-B", "wall"), S(e2, "a-1", "wall") }, U("wall", "", "missing_data", "no id")),
                Snap(new[] { E(e1, "wall", new double[] { 0, 0, 6, 0, 3, 0.2 }, l1), E(e3, "wall", wall, l1) }, new[] { S(e1, "u-b", "wall"), S(e3, "A-0", "wall") },
                    U("wall", "u-b", "curved_wall_unsupported", "duplicate of a mapped UniqueId"), U("wall", " ", "missing_data", "blank id"))),
            ("tolerance_edge", Snap(new[] { E(e1, "wall", new double[] { 1, 2, 0, 0, 3, 0.2 }, l1) }, new[] { S(e1, "u-1", "wall") }),
                Snap(new[] { E(e1, "wall", new double[] { 1.000001, 2.000002, 0.000001, 0.0000011, 3.0000009, 0.2000011 }, l1) }, new[] { S(e1, "u-1", "wall") })),
        };
    }

    static readonly JsonSerializerOptions Relaxed = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // The journal.read reply the production code path (JournalRecorder.Read -> RevitJournalQuery.RawRead) gives for the
    // same session: the CLI's two wall.create writes inside the add-in dispatch (skipped), then the three external
    // commits move B, create C, delete A, recorded at the fake's deterministic clock; peek read after sequence 0.
    static string ProductionJournal(string documentPath, string snapshotResponse, string uidB, string uidC, long deletedA)
    {
        var tick = 0;
        var journal = new MirrorJournal(() => new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddSeconds(++tick));
        foreach (var _ in new[] { 1, 2 }) journal.Record(new MirrorJournalChange(DocumentUid, "TransactionCommitted", new[] { "BIM Agentic OS wall.create" }, new[] { "x" }, Array.Empty<string>(), Array.Empty<long>(), true) { DocumentPath = documentPath });
        journal.Record(new MirrorJournalChange(DocumentUid, "TransactionCommitted", new[] { "Move" }, Array.Empty<string>(), new[] { uidB }, Array.Empty<long>()) { DocumentPath = documentPath });
        journal.Record(new MirrorJournalChange(DocumentUid, "TransactionCommitted", new[] { "Wall" }, new[] { uidC }, Array.Empty<string>(), Array.Empty<long>()) { DocumentPath = documentPath });
        journal.Record(new MirrorJournalChange(DocumentUid, "TransactionCommitted", new[] { "Delete" }, Array.Empty<string>(), Array.Empty<string>(), new[] { deletedA }) { DocumentPath = documentPath });
        using var parsed = JsonDocument.Parse(snapshotResponse);
        var snapshot = MirrorDrift.ParseSnapshot(parsed.RootElement.GetProperty("readback").GetRawText());
        return RevitJournalQuery.RawRead(new MirrorJournalTracker(journal), true, snapshot, documentPath, new MirrorJournalReadOptions(0, true));
    }

    // A reply re-serialized uniformly (member order kept) with report.diff removed.
    static string WithoutDiff(string reply) => Uniform(reply, dropDiff: true);

    // A reply re-serialized uniformly (member order kept, one escaping), optionally without report.diff.
    static string Uniform(string reply, bool dropDiff = false)
    {
        try
        {
            using var parsed = JsonDocument.Parse(reply);
            using var buffer = new MemoryStream();
            using (var writer = new Utf8JsonWriter(buffer))
            {
                void Copy(JsonElement element, bool inReport)
                {
                    if (element.ValueKind != JsonValueKind.Object) { element.WriteTo(writer); return; }
                    writer.WriteStartObject();
                    foreach (var member in element.EnumerateObject())
                    {
                        if (dropDiff && inReport && member.Name == "diff") continue;
                        writer.WritePropertyName(member.Name);
                        Copy(member.Value, member.Name == "report");
                    }
                    writer.WriteEndObject();
                }
                Copy(parsed.RootElement, false);
            }
            return Utf8.GetString(buffer.ToArray());
        }
        catch (JsonException) { return "<not JSON> " + reply; }
    }

    static long? Member(string reply, string member)
    {
        try { using var parsed = JsonDocument.Parse(reply); return parsed.RootElement.TryGetProperty("report", out var report) && report.TryGetProperty(member, out var value) && value.TryGetInt64(out var number) ? number : null; }
        catch (JsonException) { return null; }
    }

    static bool? Flag(string reply, string member)
    {
        try { using var parsed = JsonDocument.Parse(reply); return parsed.RootElement.TryGetProperty("report", out var report) && report.TryGetProperty(member, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : null; }
        catch (JsonException) { return null; }
    }

    // Every element of before other than the changed ids is in after, identical.
    static bool Unchanged(Project before, Project after, Guid[] changed)
    {
        var original = before.Elements.Where(element => !changed.Contains(element.Id)).ToDictionary(element => element.Id);
        return original.All(pair => after.Elements.SingleOrDefault(element => element.Id == pair.Key) is { } kept
            && kept.Kind == pair.Value.Kind && kept.GeometryMetres.SequenceEqual(pair.Value.GeometryMetres) && kept.Dependencies.SequenceEqual(pair.Value.Dependencies) && kept.Provenance == pair.Value.Provenance);
    }

    static string Choices(params string[] uids) =>
        "{\"choices\":[" + string.Join(",", uids.Select(uid => "{\"proposal_id\":" + JsonSerializer.Serialize(uid) + ",\"action\":\"adopt\"}")) + "]}";

    // ---- Small JSON helpers over CLI output ----
    static string? Status(string json) => Text(json, "status");
    static string? Text(string json, string member)
    {
        try { using var parsed = JsonDocument.Parse(json); return parsed.RootElement.TryGetProperty(member, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null; }
        catch (JsonException) { return null; }
    }
    static int? Number(string json, string member)
    {
        try { using var parsed = JsonDocument.Parse(json); return parsed.RootElement.TryGetProperty(member, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : null; }
        catch (JsonException) { return null; }
    }
    static Guid? OptionalId(JsonElement element, string member) =>
        element.TryGetProperty(member, out var value) && value.ValueKind == JsonValueKind.String ? Guid.Parse(value.GetString()!) : null;
    static string Readback(string response)
    {
        using var parsed = JsonDocument.Parse(response);
        return parsed.RootElement.GetProperty("readback").GetRawText();
    }
    static string Pick(string response, string list, string member, string value)
    {
        using var parsed = JsonDocument.Parse(response);
        foreach (var row in parsed.RootElement.GetProperty("readback").GetProperty(list).EnumerateArray())
            if (row.GetProperty(member).GetString() == value) return row.GetProperty("unique_id").GetString()!;
        throw new InvalidOperationException(list + " has no " + member + " " + value);
    }
    static string Created(string response)
    {
        using var parsed = JsonDocument.Parse(response);
        var created = parsed.RootElement.GetProperty("created");
        if (created.GetArrayLength() != 1) throw new InvalidOperationException("expected one created element: " + response);
        return created[0].GetString()!;
    }
    // The snapshot id of the source with this UniqueId, or null when the snapshot does not list it.
    static Guid? SnapshotId(string response, string uid)
    {
        using var parsed = JsonDocument.Parse(response);
        foreach (var source in parsed.RootElement.GetProperty("readback").GetProperty("sources").EnumerateArray())
            if (source.GetProperty("unique_id").GetString() == uid) return Guid.Parse(source.GetProperty("id").GetString()!);
        return null;
    }
    static double[] SnapshotGeometry(string response, string uid)
    {
        using var parsed = JsonDocument.Parse(response);
        var readback = parsed.RootElement.GetProperty("readback");
        var id = readback.GetProperty("sources").EnumerateArray().Single(source => source.GetProperty("unique_id").GetString() == uid).GetProperty("id").GetString();
        return readback.GetProperty("elements").EnumerateArray().Single(element => element.GetProperty("Id").GetString() == id)
            .GetProperty("GeometryMetres").EnumerateArray().Select(value => value.GetDouble()).ToArray();
    }

    // The Core project the add-in last pushed, rebuilt from the first snapshot: Core ids of its own (c0000000-0000-4000-8e2e-<index>), the
    // same kinds, geometry and dependencies (renamed), intent provenance; the map Core id -> UniqueId and the level names
    // query.levels reports.
    static (Project Project, SortedDictionary<Guid, string> Map, SortedDictionary<Guid, string> Levels) CoreFrom(string response, string levelsResponse)
    {
        using var levelRows = JsonDocument.Parse(levelsResponse);
        var levelName = levelRows.RootElement.GetProperty("readback").GetProperty("levels").EnumerateArray()
            .ToDictionary(row => row.GetProperty("unique_id").GetString()!, row => row.GetProperty("name").GetString()!);
        using var parsed = JsonDocument.Parse(response);
        var readback = parsed.RootElement.GetProperty("readback");
        var uidOf = readback.GetProperty("sources").EnumerateArray().ToDictionary(source => source.GetProperty("id").GetString()!, source => source.GetProperty("unique_id").GetString()!);
        var snapshotElements = readback.GetProperty("elements").EnumerateArray().ToArray();
        var coreOf = new Dictionary<string, Guid>();
        for (var i = 0; i < snapshotElements.Length; i++)
            coreOf[snapshotElements[i].GetProperty("Id").GetString()!] = Guid.Parse("c0000000-0000-4000-8e2e-" + (i + 1).ToString("D12", CultureInfo.InvariantCulture));
        var map = new SortedDictionary<Guid, string>();
        var levels = new SortedDictionary<Guid, string>();
        var elements = new List<Element>();
        foreach (var element in snapshotElements)
        {
            var snapshotId = element.GetProperty("Id").GetString()!;
            var id = coreOf[snapshotId];
            var kind = element.GetProperty("Kind").GetString()!;
            elements.Add(new Element(id, kind, element.GetProperty("GeometryMetres").EnumerateArray().Select(value => value.GetDouble()).ToArray(),
                element.GetProperty("Dependencies").EnumerateArray().Select(dependency => coreOf[dependency.GetString()!]).ToArray(), new Provenance("intent", "approved")));
            map[id] = uidOf[snapshotId];
            if (kind == "level") levels[id] = levelName[uidOf[snapshotId]];
        }
        return (new Project(ProjectId, 1, elements.ToArray()), map, levels);
    }

    // The mirror request; with a journal, it carries the journal.read reply and options.journal_after_sequence.
    static string MirrorJson(string documentPath, int revision, SortedDictionary<Guid, string> map, SortedDictionary<Guid, string> levels, string? journal = null, long journalAfter = 0)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartObject("document");
            writer.WriteString("path", documentPath);
            writer.WriteString("unique_id", DocumentUid);
            writer.WriteEndObject();
            writer.WriteString("core_project_id", ProjectId.ToString("D"));
            writer.WriteNumber("core_revision", revision);
            writer.WriteStartObject("map");
            foreach (var (id, uid) in map) writer.WriteString(id.ToString("D"), uid);
            writer.WriteEndObject();
            writer.WriteStartObject("levels");
            foreach (var (id, name) in levels) writer.WriteString(id.ToString("D"), name);
            writer.WriteEndObject();
            writer.WriteStartArray("wall_types");
            writer.WriteStartObject();
            writer.WriteNumber("thickness_metres", 0.2);
            writer.WriteString("type", WallType);
            writer.WriteEndObject();
            writer.WriteEndArray();
            if (journal is not null)
            {
                writer.WritePropertyName("journal");
                writer.WriteRawValue(journal);
                writer.WriteStartObject("options");
                writer.WriteNumber("journal_after_sequence", journalAfter);
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }
}
