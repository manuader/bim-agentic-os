using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;

// P10-30: the CLI side of P10-28/P10-29. Under a deleted working directory Path.GetFullPath of a relative path throws
// FileNotFoundException on Linux/macOS. Each verb below (audit-verify, diff-intent, doc-realized, doc-update,
// generate-prototypes, generate-typology, plan-layouts) is run in process through the real CLI entry point (Bim.Cli.dll's
// Program, loaded into this process), once per path argument, with that one argument relative and every other path
// absolute, while the working directory is deleted. Every other caller of the shared output rule (export-gltf, cad-draft,
// cad-brief, cad-plan-brief, mirror-drift, mirror-drift-select, bcf-export) is run with a relative output path. Each case must print the verb's typed path refusal (exit 1, empty
// stderr), never Program's generic catch {"status":"failed","code":<exception message>} nor a *_internal_error line,
// and writes no output. Measured facts are printed as ::warning:: lines only for a verb with a failing case.
// The working directory, Console and Environment.ExitCode are restored in a finally. Windows cannot delete a process's
// current directory: every case is a counted SKIP there.
internal static class DeletedCwdPathTests
{
    const string RelativeInput = "relative-input.json";
    const string RelativeOutput = "relative-output.json";
    const string Prefix = "deleted cwd path: ";

    public static void Run(string root, string work, string dotnet, string cliDll, Action<bool, string, string> check, Action<string, string> skip)
    {
        // P10-37: the prefix is added here once; a label that already carries it is itself a failure (no doubled prefix).
        void Check(bool condition, string name, string detail = "")
        {
            if (name.StartsWith(Prefix, StringComparison.Ordinal)) check(false, Prefix + "P10-37 a check label carries the prefix once", name);
            check(condition, Prefix + name, detail);
        }
        // P10-39: every skip label carries the prefix exactly once (the P10-37 rule for checks, applied to skips).
        void Skip(string name, string why)
        {
            if (!name.StartsWith(Prefix, StringComparison.Ordinal) || name.IndexOf(Prefix, Prefix.Length, StringComparison.Ordinal) >= 0)
                check(false, Prefix + "P10-39 a skip label carries the prefix once", name);
            skip(name, why);
        }
        var scratch = Path.Combine(work, "deleted-cwd-path-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        try
        {
            Cases(scratch, cliDll, Check, Skip); Remainder(scratch, cliDll, Check, Skip); LinuxUnsearchable(scratch, cliDll, Check, Skip); UnsearchableRemainder(root, scratch, cliDll, Check, Skip);
            LateWrites(scratch, cliDll, Check, Skip); SkillsLockUnsearchable(scratch, cliDll, Check, Skip); P10_41(root, scratch, cliDll, Check, Skip);
        }
        finally
        {
            try { if (Directory.Exists(scratch)) Directory.Delete(scratch, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    static void Cases(string scratch, string cliDll, Action<bool, string, string> Check, Action<string, string> skip)
    {
        var dummy = Path.Combine(scratch, "dummy.json");
        File.WriteAllText(dummy, "{}\n", new UTF8Encoding(false));
        var counter = 0;
        string Output() => Path.Combine(scratch, "out-" + (++counter).ToString(CultureInfo.InvariantCulture) + ".json");

        // (verb, path argument, arguments, expected line). The expected line is the verb's typed refusal for that argument.
        var cases = new List<(string Verb, string Argument, Func<string[]> Arguments, string Expected)>();
        string Failed(string code, string? detail = null) => detail is null
            ? JsonSerializer.Serialize(new { status = "failed", code })
            : JsonSerializer.Serialize(new { status = "failed", code, detail });

        cases.Add(("audit-verify", "log", () => new[] { "audit-verify", RelativeInput }, Failed("input_io_error")));
        cases.Add(("audit-verify", "--anchor", () => new[] { "audit-verify", dummy, "--anchor", RelativeInput }, Failed("input_io_error")));
        cases.Add(("audit-verify", "--write-anchor", () => new[] { "audit-verify", dummy, "--write-anchor", RelativeOutput }, Failed("output_path_invalid")));
        cases.Add(("diff-intent", "--project", () => new[] { "diff-intent", "--project", RelativeInput, "--intent", dummy }, Failed("input_io_error")));
        cases.Add(("diff-intent", "--intent", () => new[] { "diff-intent", "--project", dummy, "--intent", RelativeInput }, Failed("input_io_error")));
        foreach (var flag in new[] { "--record", "--fixture", "--assignments", "--output" })
        {
            var name = flag;
            cases.Add(("doc-realized", name, () =>
            {
                var values = new Dictionary<string, string> { ["--record"] = dummy, ["--fixture"] = dummy, ["--assignments"] = dummy, ["--output"] = Output() };
                values[name] = name == "--output" ? RelativeOutput : RelativeInput;
                return new[] { "doc-realized", "--record", values["--record"], "--fixture", values["--fixture"], "--assignments", values["--assignments"], "--document", "uid-1", "--output", values["--output"] };
            }, name == "--output" ? Failed("output_path_invalid") : Failed("input_io_error", name[2..])));
        }
        foreach (var flag in new[] { "--before", "--after", "--realized", "--bindings", "--dependents", "--output" })
        {
            var name = flag;
            cases.Add(("doc-update", name, () =>
            {
                var values = new Dictionary<string, string> { ["--before"] = dummy, ["--after"] = dummy, ["--realized"] = dummy, ["--bindings"] = dummy, ["--dependents"] = dummy, ["--output"] = Output() };
                values[name] = name == "--output" ? RelativeOutput : RelativeInput;
                return new[] { "doc-update", "--before", values["--before"], "--after", values["--after"], "--realized", values["--realized"], "--bindings", values["--bindings"], "--dependents", values["--dependents"], "--output", values["--output"] };
            }, name == "--output" ? Failed("output_path_invalid") : Failed("input_io_error", name[2..])));
        }
        foreach (var verb in new[] { "generate-prototypes", "generate-typology", "plan-layouts" })
        {
            var name = verb;
            cases.Add((name, "request", () => new[] { name, RelativeInput, Output() }, Failed("input_io_error")));
            cases.Add((name, "output", () => new[] { name, dummy, RelativeOutput }, Failed("output_path_invalid")));
        }
        // P10-30 review: every other caller of the shared output rule (GltfExportCommand.OutputProblem), relative output only.
        var dxf = Path.Combine(scratch, "dummy.dxf");
        File.WriteAllText(dxf, "0\nEOF\n", new UTF8Encoding(false));
        var store = Path.Combine(scratch, "store");
        Directory.CreateDirectory(store);
        cases.Add(("export-gltf", "output", () => new[] { "export-gltf", dummy, "relative-output.glb" }, Failed("output_path_invalid")));
        cases.Add(("cad-draft", "output", () => new[] { "cad-draft", dxf, RelativeOutput }, Failed("output_path_invalid")));
        cases.Add(("cad-brief", "output", () => new[] { "cad-brief", dxf, RelativeOutput }, Failed("output_path_invalid")));
        cases.Add(("cad-plan-brief", "output", () => new[] { "cad-plan-brief", dummy, RelativeOutput }, Failed("output_path_invalid")));
        cases.Add(("mirror-drift", "output", () => new[] { "mirror-drift", store, dummy, dummy, RelativeOutput }, Failed("output_path_invalid")));
        cases.Add(("mirror-drift-select", "output", () => new[] { "mirror-drift-select", store, dummy, dummy, dummy, RelativeOutput }, Failed("output_path_invalid")));
        cases.Add(("bcf-export", "output", () => new[] { "bcf-export", dummy, "relative-output.bcfzip" }, Failed("bcf_export_output_invalid", "output_path_invalid")));

        RunCases(scratch, cliDll, cases, Check, skip);
    }

    static void RunCases(string scratch, string cliDll, List<(string Verb, string Argument, Func<string[]> Arguments, string Expected)> cases, Action<bool, string, string> Check, Action<string, string> skip)
    {
        if (OperatingSystem.IsWindows())
        {
            foreach (var (verb, argument, _, _) in cases)
                skip("deleted cwd path: " + verb + " " + argument, "Windows cannot delete a directory that is a process's current directory");
            return;
        }

        Assembly? cli = null;
        try { cli = Assembly.LoadFrom(cliDll); }
        catch (Exception error) when (error is IOException or BadImageFormatException) { Check(false, "the Release CLI assembly loads", error.Message); }
        if (cli is null) return;
        var entry = cli.EntryPoint;
        Check(entry is not null, "the Release CLI assembly has an entry point", cliDll);
        if (entry is null) return;
        var original = Environment.CurrentDirectory;
        var exitBefore = Environment.ExitCode;
        var facts = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var failing = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (verb, argument, arguments, expected) in cases)
        {
            var label = verb + " " + argument;
            var args = arguments();
            var gone = Path.Combine(scratch, "gone-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(gone);
            var previousOut = Console.Out;
            var previousError = Console.Error;
            var previousExit = Environment.ExitCode;
            var capturedOut = new StringWriter();
            var capturedError = new StringWriter();
            var exit = -1;
            var thrown = "";
            var probe = "";
            var deleted = false;
            try
            {
                Directory.SetCurrentDirectory(gone);
                Directory.Delete(gone);
                deleted = !Directory.Exists(gone);
                try { probe = "GetFullPath accepted: " + Path.GetFullPath(RelativeInput); }
                catch (Exception failure) { probe = "GetFullPath threw " + failure.GetType().FullName; }
                Environment.ExitCode = 0;
                Console.SetOut(capturedOut);
                Console.SetError(capturedError);
                entry.Invoke(null, new object[] { args });
            }
            catch (Exception failure)
            {
                var inner = failure is TargetInvocationException { InnerException: { } cause } ? cause : failure;
                thrown = " threw " + inner.GetType().FullName + ": " + inner.Message;
            }
            finally
            {
                exit = Environment.ExitCode;
                Environment.ExitCode = previousExit;
                Console.SetOut(previousOut);
                Console.SetError(previousError);
                Directory.SetCurrentDirectory(original);
            }
            var line = capturedOut.ToString().TrimEnd('\r', '\n');
            var error = (capturedError.ToString().ReplaceLineEndings(" ").Trim() + thrown).Trim();
            var measured = "exit " + exit.ToString(CultureInfo.InvariantCulture) + " " + line + (error.Length > 0 ? " stderr " + error : "");
            if (!facts.TryGetValue(verb, out var list)) facts[verb] = list = new List<string>();
            list.Add(argument + " -> " + measured);
            Check(deleted, label + ": the working directory was deleted", gone);
            Check(probe.StartsWith("GetFullPath threw System.IO.FileNotFoundException", StringComparison.Ordinal),
                label + ": precondition: Path.GetFullPath of a relative path under the deleted working directory throws FileNotFoundException", probe);
            var typed = exit == 1 && line == expected && error.Length == 0 && !line.Contains("internal_error", StringComparison.Ordinal);
            if (!typed) failing.Add(verb);
            Check(exit == 1 && line == expected && error.Length == 0 && !line.Contains("internal_error", StringComparison.Ordinal),
                label + ": a relative path under a deleted working directory is the typed refusal " + expected + " with nothing on stderr", measured);
            Check(Environment.CurrentDirectory == original, label + ": the working directory is restored (finally)", Environment.CurrentDirectory + " != " + original);
            var outputs = Directory.GetFiles(scratch, "out-*.json");
            Check(outputs.Length == 0, label + ": no output file is written", string.Join(",", outputs));
        }
        Check(Environment.ExitCode == exitBefore, "Environment.ExitCode is restored (finally)",
            Environment.ExitCode.ToString(CultureInfo.InvariantCulture) + ", before " + exitBefore.ToString(CultureInfo.InvariantCulture));
        // Probe facts: one annotation per verb with a failing case, listing every measured case of that verb.
        foreach (var (verb, list) in facts)
            if (failing.Contains(verb)) Console.WriteLine("::warning::P10-30 probe " + Environment.OSVersion.Platform + " " + verb + ": " + string.Join(" || ", list).ReplaceLineEndings(" "));
    }

    // ---- P10-32: the deleted-cwd remainder ----
    // (1) doc-update --probe-dependents (probe mode prints field/detail as separate members) with one relative path argument
    // under a deleted working directory, through the same in-process runner as P10-30, pinned as measured.
    // (2) A relative input/output path while the working directory exists but is not searchable: "cwd" mode chmods the
    // working directory itself to 000, "parent" mode chmods its parent to 000 (the working directory keeps 0700). Each case
    // must print a typed refusal (exit 1, a snake_case code, never Program's generic catch nor *_internal_error, empty
    // stderr) and write nothing. Linux/macOS only; a counted SKIP on Windows, and when a mode-000 directory stays
    // listable (root or CAP_DAC_OVERRIDE). Modes, the working directory, Console and ExitCode are restored in a finally.
    const string Pipe = "bim-agentic-os-2025-1";

    static void Remainder(string scratch, string cliDll, Action<bool, string, string> Check, Action<string, string> skip)
    {
        var dummy = Path.Combine(scratch, "remainder-dummy.json");
        File.WriteAllText(dummy, "{}\n", new UTF8Encoding(false));
        var counter = 0;
        string Output() => Path.Combine(scratch, "out-remainder-" + (++counter).ToString(CultureInfo.InvariantCulture) + ".json");
        string[] DocUpdate(string name, bool probe)
        {
            var values = new Dictionary<string, string> { ["--before"] = dummy, ["--after"] = dummy, ["--realized"] = dummy, ["--bindings"] = dummy, ["--output"] = Output() };
            values[name] = name == "--output" ? RelativeOutput : RelativeInput;
            var args = new List<string> { "doc-update", "--before", values["--before"], "--after", values["--after"], "--realized", values["--realized"], "--bindings", values["--bindings"], "--output", values["--output"] };
            if (probe) args.AddRange(new[] { "--probe-dependents", Pipe });
            return args.ToArray();
        }
        string Probe(string code, string? field) => field is null
            ? JsonSerializer.Serialize(new { status = "failed", code })
            : JsonSerializer.Serialize(new { status = "failed", code, field });

        // (1) deleted cwd, probe mode. The output path is checked before the pipe is taken, so it keeps the plain envelope.
        var probeCases = new List<(string Verb, string Argument, Func<string[]> Arguments, string Expected)>();
        foreach (var flag in new[] { "--before", "--after", "--realized", "--bindings", "--output" })
        {
            var name = flag;
            probeCases.Add(("doc-update --probe-dependents", name, () => DocUpdate(name, true),
                name == "--output" ? Probe("output_path_invalid", null) : Probe("input_io_error", name[2..])));
        }
        RunCases(scratch, cliDll, probeCases, Check, skip);

        // (2) unsearchable cwd: one relative input and one relative output per verb (both doc-update modes). An output
        // case's arguments take the output path, so the same run can be repeated with an absolute output (the reference).
        var log = Path.Combine(scratch, "remainder-empty.jsonl");
        File.WriteAllBytes(log, Array.Empty<byte>());
        string Plain(string code) => JsonSerializer.Serialize(new { status = "failed", code });
        string Detail(string code, string detail) => JsonSerializer.Serialize(new { status = "failed", code, detail });
        var cases = new List<Unsearchable>
        {
            new("audit-verify", "log", _ => new[] { "audit-verify", RelativeInput }, Plain("input_access_denied")),
            new("audit-verify", "--write-anchor", output => new[] { "audit-verify", dummy, "--write-anchor", output }, null),
            new("audit-verify", "--write-anchor (clean empty log)", output => new[] { "audit-verify", log, "--write-anchor", output }, null),
            new("diff-intent", "--project", _ => new[] { "diff-intent", "--project", RelativeInput, "--intent", dummy }, Plain("input_access_denied")),
            new("doc-realized", "--record", _ => new[] { "doc-realized", "--record", RelativeInput, "--fixture", dummy, "--assignments", dummy, "--document", "uid-1", "--output", Output() }, Detail("input_access_denied", "record")),
            new("doc-realized", "--output", output => new[] { "doc-realized", "--record", dummy, "--fixture", dummy, "--assignments", dummy, "--document", "uid-1", "--output", output }, null),
            new("doc-update", "--before", _ => DocUpdate("--before", false), Detail("input_access_denied", "before")),
            new("doc-update", "--output", output => DocUpdate("--output", false).Select(a => a == RelativeOutput ? output : a).ToArray(), null),
            new("doc-update --probe-dependents", "--before", _ => DocUpdate("--before", true), Probe("input_access_denied", "before")),
            new("doc-update --probe-dependents", "--output", output => DocUpdate("--output", true).Select(a => a == RelativeOutput ? output : a).ToArray(), null),
        };
        foreach (var verb in new[] { "generate-prototypes", "generate-typology", "plan-layouts" })
        {
            var name = verb;
            cases.Add(new(name, "request", _ => new[] { name, RelativeInput, Output() }, Plain("input_access_denied")));
            cases.Add(new(name, "output", output => new[] { name, dummy, output }, null));
        }
        cases.Add(new("export-gltf", "output", output => new[] { "export-gltf", dummy, output }, null, "relative-output.glb"));
        cases.Add(new("bcf-export", "output", output => new[] { "bcf-export", dummy, output }, null, "relative-output.bcfzip"));
        foreach (var mode in new[] { "cwd", "parent" })
            RunUnsearchable(scratch, cliDll, mode, cases, Check, skip);
    }

    // Input is the expected refusal of an input case (null: an output case, whose argument is RelativeName).
    sealed record Unsearchable(string Verb, string Argument, Func<string, string[]> Arguments, string? Input, string RelativeName = RelativeOutput);

    // The refusal of a relative output path that Path.GetFullPath (or the parent check) refuses: the verb's envelope of code.
    static string OutputRefusal(string verb, string code) => verb == "bcf-export"
        ? JsonSerializer.Serialize(new { status = "failed", code = "bcf_export_output_invalid", detail = code })
        : JsonSerializer.Serialize(new { status = "failed", code });

    // chmod with the platform guard inside (the callers also return early on Windows).
    static void Chmod(string path, UnixFileMode mode) { if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, mode); }

    static (int Exit, string Line, string Error) Invoke(MethodInfo entry, string[] args, Action? before = null)
    {
        var previousOut = Console.Out;
        var previousError = Console.Error;
        var previousExit = Environment.ExitCode;
        var capturedOut = new StringWriter();
        var capturedError = new StringWriter();
        var thrown = "";
        int exit;
        try
        {
            before?.Invoke();
            Environment.ExitCode = 0;
            Console.SetOut(capturedOut);
            Console.SetError(capturedError);
            entry.Invoke(null, new object[] { args });
        }
        catch (Exception failure)
        {
            var inner = failure is TargetInvocationException { InnerException: { } cause } ? cause : failure;
            thrown = " threw " + inner.GetType().FullName + ": " + inner.Message;
        }
        finally
        {
            exit = Environment.ExitCode;
            Environment.ExitCode = previousExit;
            Console.SetOut(previousOut);
            Console.SetError(previousError);
        }
        return (exit, capturedOut.ToString().TrimEnd('\r', '\n'), (capturedError.ToString().ReplaceLineEndings(" ").Trim() + thrown).Trim());
    }

    static void RunUnsearchable(string scratch, string cliDll, string mode, List<Unsearchable> cases, Action<bool, string, string> Check, Action<string, string> skip)
    {
        string Label(Unsearchable c) => "unsearchable " + mode + ": " + c.Verb + " " + c.Argument;
        if (OperatingSystem.IsWindows())
        {
            foreach (var c in cases) skip("deleted cwd path: " + Label(c), "Unix permission bits (chmod 000) only");
            return;
        }
        var parent = Path.Combine(scratch, "locked-parent-" + mode);
        var cwd = Path.Combine(parent, "cwd");
        Directory.CreateDirectory(cwd);
        var locked = mode == "cwd" ? cwd : parent;
        const UnixFileMode Owner = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        // Behavioural privilege check (the tests/cli chmod rule): a mode-000 directory still listable means root/CAP_DAC_OVERRIDE.
        bool denied;
        Chmod(locked, UnixFileMode.None);
        try { Directory.GetFileSystemEntries(locked); denied = false; }
        catch (UnauthorizedAccessException) { denied = true; }
        finally { Chmod(locked, Owner); }
        if (!denied)
        {
            foreach (var c in cases) skip("deleted cwd path: " + Label(c), "a mode-000 directory is still listable (privileged runner)");
            return;
        }

        Assembly? cli = null;
        try { cli = Assembly.LoadFrom(cliDll); }
        catch (Exception error) when (error is IOException or BadImageFormatException) { Check(false, "the Release CLI assembly loads", error.Message); }
        var entry = cli?.EntryPoint;
        if (entry is null) { Check(false, "the Release CLI assembly has an entry point", cliDll); return; }
        var original = Environment.CurrentDirectory;
        var exitBefore = Environment.ExitCode;
        var measuredAll = new List<string>();
        var anyFailing = false;
        foreach (var c in cases)
        {
            var label = Label(c);
            var probe = "";
            var fullPathThrew = false;
            (int Exit, string Line, string Error) run;
            try
            {
                run = Invoke(entry, c.Arguments(c.RelativeName), () =>
                {
                    Directory.SetCurrentDirectory(cwd);
                    Chmod(locked, UnixFileMode.None);
                    try { Path.GetFullPath(RelativeInput); probe = "GetFullPath accepted"; }
                    catch (Exception failure) { probe = "GetFullPath threw " + failure.GetType().FullName; fullPathThrew = true; }
                });
            }
            finally
            {
                Chmod(locked, Owner);
                Directory.SetCurrentDirectory(original);
            }
            var (exit, line, error) = run;
            var measured = probe + "; exit " + exit.ToString(CultureInfo.InvariantCulture) + " " + line + (error.Length > 0 ? " stderr " + error : "");
            measuredAll.Add(c.Verb + " " + c.Argument + " -> " + measured);
            string? code = null;
            try
            {
                using var document = JsonDocument.Parse(line);
                if (document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("code", out var codeElement) && codeElement.ValueKind == JsonValueKind.String)
                    code = codeElement.GetString();
            }
            catch (JsonException) { }
            var typed = exit == 1 && error.Length == 0 && code is not null && code.Length > 0 && code.All(ch => ch is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_')
                && !code.Contains("internal_error", StringComparison.Ordinal);
            Check(typed, label + ": a typed refusal (exit 1, snake_case code, not Program's generic catch nor an internal error, empty stderr)", measured);

            // The exact line, as measured (run 44824612295): every input is input_access_denied. A relative output is
            // output_path_invalid where GetFullPath throws (macOS: UnauthorizedAccessException in both modes),
            // output_directory_not_found under a mode-000 parent where it does not (Linux: the absolute parent is not
            // searchable). Under a mode-000 working directory on Linux the output path is accepted, so the run equals the
            // same run with an absolute output (the reference) when that refuses, and is the verb's typed output_io_error
            // with detail UnauthorizedAccessException when the reference writes.
            string? expected;
            var reference = "";
            if (c.Input is not null) expected = c.Input;
            else if (fullPathThrew) expected = OutputRefusal(c.Verb, "output_path_invalid");
            else if (mode == "parent") expected = OutputRefusal(c.Verb, "output_directory_not_found");
            else
            {
                var refDirectory = Path.Combine(scratch, "reference-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(refDirectory);
                var refRun = Invoke(entry, c.Arguments(Path.Combine(refDirectory, c.RelativeName)));
                var refWrote = Directory.GetFiles(refDirectory).Length > 0;
                Directory.Delete(refDirectory, true);
                reference = "; reference exit " + refRun.Exit.ToString(CultureInfo.InvariantCulture) + (refWrote ? " wrote" : " ") + refRun.Line;
                expected = refRun.Exit == 1 && !refWrote && refRun.Error.Length == 0 ? refRun.Line
                    : refRun.Exit == 0 && refWrote ? (c.Verb == "bcf-export"
                        ? JsonSerializer.Serialize(new { status = "failed", code = "bcf_export_output_io_error", detail = "UnauthorizedAccessException" })
                        : JsonSerializer.Serialize(new { status = "failed", code = "output_io_error", detail = "UnauthorizedAccessException" }))
                    : null;
            }
            if (c.Verb == "audit-verify" && c.Argument == "--write-anchor (clean empty log)" && !fullPathThrew && mode == "cwd")
                Check(expected == JsonSerializer.Serialize(new { status = "failed", code = "output_io_error", detail = "UnauthorizedAccessException" }),
                    label + ": the reference run writes the anchor, so the relative run reaches the exclusive write", measured + reference);
            var exact = expected is not null && exit == 1 && line == expected && error.Length == 0;
            if (!exact) anyFailing = true;
            Check(exact, label + ": the exact refusal " + (expected ?? "(no expectation: the reference run neither refused nor wrote)"), measured + reference);
            Check(Environment.CurrentDirectory == original, label + ": the working directory is restored (finally)", Environment.CurrentDirectory + " != " + original);
            var written = Directory.GetFiles(scratch, "out-remainder-*.json").Concat(Directory.GetFiles(cwd)).Concat(Directory.GetFiles(parent)).ToArray();
            Check(written.Length == 0, label + ": no output file is written", string.Join(",", written));
        }
        Check(Environment.ExitCode == exitBefore, "unsearchable " + mode + ": Environment.ExitCode is restored (finally)",
            Environment.ExitCode.ToString(CultureInfo.InvariantCulture) + ", before " + exitBefore.ToString(CultureInfo.InvariantCulture));
        // Probe facts: one annotation per mode with a failing case, listing every measured case of that mode.
        if (anyFailing) Console.WriteLine("::warning::P10-32 probe " + Environment.OSVersion.Platform + " unsearchable " + mode + ": " + string.Join(" || ", measuredAll).ReplaceLineEndings(" "));
    }

    // ---- P10-35: a mode-000 working directory on Linux, literal pins and the late write ----
    // On Linux Path.GetFullPath of a relative path is accepted while the working directory itself is mode 000 (getcwd
    // needs no search permission; macOS throws UnauthorizedAccessException, pinned by P10-32 as output_path_invalid). The
    // output rule (GltfExportCommand.OutputProblem) then accepts the relative output: the parent (the working directory)
    // exists to stat through its searchable parent, and File.Exists/Directory.Exists of the output report false on EACCES.
    // So the refusal is never up front: a verb that refuses its input first prints that input refusal (pinned literally
    // below for generate-prototypes, generate-typology, plan-layouts, export-gltf and bcf-export with a "{}" input), and a
    // verb that reaches its exclusive CreateNew write gets EACCES there, the verb's typed output_io_error with detail
    // UnauthorizedAccessException (audit-verify --write-anchor of a clean empty log). The reason is pinned as facts measured
    // in the same locked state. Linux only (counted SKIP elsewhere), skipped when a mode-000 directory stays listable (root).
    static void LinuxUnsearchable(string scratch, string cliDll, Action<bool, string, string> Check, Action<string, string> skip)
    {
        var dummy = Path.Combine(scratch, "p10-35-dummy.json");
        File.WriteAllText(dummy, "{}\n", new UTF8Encoding(false));
        var log = Path.Combine(scratch, "p10-35-empty.jsonl");
        File.WriteAllBytes(log, Array.Empty<byte>());
        // (verb, arguments with the relative output, the literal line as measured in run 44892086261; <scratch> stands for the
        // scratch directory). Each equals the same run with an absolute output (P10-32's reference): the input is refused first.
        var cases = new List<(string Verb, string[] Arguments, string Expected)>
        {
            ("generate-prototypes", new[] { "generate-prototypes", dummy, RelativeOutput }, """{"status":"failed","code":"generate_prototypes_request_invalid","detail":"typology"}"""),
            ("generate-typology", new[] { "generate-typology", dummy, RelativeOutput }, """{"status":"failed","code":"generate_typology_request_invalid","detail":"pack"}"""),
            ("plan-layouts", new[] { "plan-layouts", dummy, RelativeOutput }, """{"status":"failed","code":"plan_layouts_brief_invalid","detail":"version_unsupported at brief_version"}"""),
            ("export-gltf", new[] { "export-gltf", dummy, "relative-output.glb" }, """{"status":"failed","code":"bim_ir_invalid","detail":"Elements is null"}"""),
            ("bcf-export", new[] { "bcf-export", dummy, "relative-output.bcfzip" }, """{"status":"failed","code":"bcf_export_input_invalid","detail":"$.kind"}"""),
            ("audit-verify --write-anchor (clean empty log)", new[] { "audit-verify", log, "--write-anchor", RelativeOutput },
                JsonSerializer.Serialize(new { status = "failed", code = "output_io_error", detail = "UnauthorizedAccessException" })),
        };
        const string Reason = "the late-write reason";
        // Check adds the "deleted cwd path: " prefix; skip does not (P10-37: the prefix was doubled on every Check).
        string Label(string what) => "P10-35 unsearchable cwd (Linux): " + what;
        if (!OperatingSystem.IsLinux())
        {
            foreach (var c in cases) skip(Prefix + Label(c.Verb + " output"), "Linux only: macOS GetFullPath refuses the relative output (P10-32), Windows has no Unix permission bits");
            skip(Prefix + Label(Reason), "Linux only");
            return;
        }
        var parent = Path.Combine(scratch, "p10-35-parent");
        var cwd = Path.Combine(parent, "cwd");
        Directory.CreateDirectory(cwd);
        const UnixFileMode Owner = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        bool denied;
        Chmod(cwd, UnixFileMode.None);
        try { Directory.GetFileSystemEntries(cwd); denied = false; }
        catch (UnauthorizedAccessException) { denied = true; }
        finally { Chmod(cwd, Owner); }
        if (!denied)
        {
            foreach (var c in cases) skip(Prefix + Label(c.Verb + " output"), "a mode-000 directory is still listable (privileged runner)");
            skip(Prefix + Label(Reason), "a mode-000 directory is still listable (privileged runner)");
            return;
        }

        Assembly? cli = null;
        try { cli = Assembly.LoadFrom(cliDll); }
        catch (Exception error) when (error is IOException or BadImageFormatException) { Check(false, "the Release CLI assembly loads", error.Message); }
        var entry = cli?.EntryPoint;
        if (cli is null || entry is null) { Check(false, "the Release CLI assembly has an entry point", cliDll); return; }
        var original = Environment.CurrentDirectory;
        var exitBefore = Environment.ExitCode;
        foreach (var (verb, arguments, expected) in cases)
        {
            (int Exit, string Line, string Error) run;
            try
            {
                run = Invoke(entry, arguments, () =>
                {
                    Directory.SetCurrentDirectory(cwd);
                    Chmod(cwd, UnixFileMode.None);
                });
            }
            finally
            {
                Chmod(cwd, Owner);
                Directory.SetCurrentDirectory(original);
            }
            var line = run.Line.Replace(scratch, "<scratch>", StringComparison.Ordinal);
            var measured = "exit " + run.Exit.ToString(CultureInfo.InvariantCulture) + " " + line + (run.Error.Length > 0 ? " stderr " + run.Error : "");
            Check(run.Exit == 1 && line == expected && run.Error.Length == 0 && !line.Contains("internal_error", StringComparison.Ordinal),
                Label(verb + " output") + ": a relative output under a mode-000 working directory is exactly " + expected + " (exit 1, empty stderr)", measured);
            Check(Environment.CurrentDirectory == original, Label(verb + " output") + ": the working directory is restored (finally)", Environment.CurrentDirectory + " != " + original);
            var written = Directory.GetFiles(cwd).Concat(Directory.GetFiles(parent)).ToArray();
            Check(written.Length == 0, Label(verb + " output") + ": no output file is written", string.Join(",", written));
        }

        // The reason, measured in the same state (working directory = cwd, cwd mode 000, its parent searchable).
        var outputProblem = cli.GetType("Bim.Cli.GltfExportCommand", false)?.GetMethod("OutputProblem", BindingFlags.Static | BindingFlags.NonPublic, null,
            new[] { typeof(string), typeof(IReadOnlyCollection<string>), typeof(string).MakeByRefType() }, null);
        Check(outputProblem is not null, Label(Reason) + ": GltfExportCommand.OutputProblem(path, extensions, out format) is found", cliDll);
        string full = "", fullPath = "", linkTarget = "", rule = "", create = "";
        bool parentExists = false, fileExists = true, directoryExists = true;
        try
        {
            Directory.SetCurrentDirectory(cwd);
            full = Path.Combine(Environment.CurrentDirectory, RelativeOutput);
            Chmod(cwd, UnixFileMode.None);
            try { fullPath = "accepted " + Path.GetFullPath(RelativeOutput); }
            catch (Exception failure) { fullPath = "threw " + failure.GetType().FullName; }
            parentExists = Directory.Exists(cwd);
            fileExists = File.Exists(full);
            directoryExists = Directory.Exists(full);
            try { linkTarget = "accepted " + (new FileInfo(full).LinkTarget ?? "null"); }
            catch (Exception failure) { linkTarget = "threw " + failure.GetType().FullName; }
            try { rule = "returned " + ((string?)outputProblem?.Invoke(null, new object?[] { RelativeOutput, new[] { ".json" }, null }) ?? "null"); }
            catch (Exception failure) { rule = "threw " + (failure is TargetInvocationException { InnerException: { } cause } ? cause : failure).GetType().FullName; }
            try { using (new FileStream(full, FileMode.CreateNew, FileAccess.Write)) { } create = "created"; }
            catch (Exception failure) { create = "threw " + failure.GetType().FullName; }
        }
        finally
        {
            Chmod(cwd, Owner);
            Directory.SetCurrentDirectory(original);
        }
        var facts = "GetFullPath " + fullPath + "; Directory.Exists(cwd) " + parentExists + "; File.Exists " + fileExists + "; Directory.Exists " + directoryExists
            + "; LinkTarget " + linkTarget + "; OutputProblem " + rule + "; CreateNew " + create;
        facts = facts.Replace(scratch, "<scratch>", StringComparison.Ordinal);
        Check(fullPath == "accepted " + full, Label(Reason) + ": Path.GetFullPath of the relative output is accepted (the working directory under it)", facts);
        Check(parentExists && !fileExists && !directoryExists, Label(Reason) + ": the parent exists and File.Exists/Directory.Exists of the output report false", facts);
        Check(linkTarget == "accepted null", Label(Reason) + ": FileInfo.LinkTarget of the output is null (not a link), no exception", facts);
        Check(rule == "returned null", Label(Reason) + ": OutputProblem accepts the relative output (no up-front refusal)", facts);
        Check(create == "threw System.UnauthorizedAccessException", Label(Reason) + ": the exclusive CreateNew write throws UnauthorizedAccessException (the late output_io_error)", facts);
        if (File.Exists(full)) File.Delete(full);
        Check(Environment.CurrentDirectory == original, Label(Reason) + ": the working directory is restored (finally)", Environment.CurrentDirectory + " != " + original);
        Check(Environment.ExitCode == exitBefore, Label("Environment.ExitCode is restored (finally)"),
            Environment.ExitCode.ToString(CultureInfo.InvariantCulture) + ", before " + exitBefore.ToString(CultureInfo.InvariantCulture));
    }

    // ---- P10-37: the unsearchable-cwd remainder (Linux) ----
    // (1) Parent mode: the working directory keeps 0700 and its parent is mode 000. The five verbs of P10-35 with the same
    // "{}" input and a relative output print a literal line: on Linux GetFullPath accepts, the absolute parent of the output
    // (the working directory) cannot be reached through its mode-000 parent, so the output rule refuses up front.
    // (2) A late write on a named verb: export-gltf with a valid BIM-IR (examples/after.json, absolute) and a relative
    // output under a mode-000 working directory passes the output rule and every input check and fails at the exclusive
    // CreateNew write; the same run with an absolute output writes (precondition). Exit 1, empty stderr, nothing written,
    // modes and the working directory restored in a finally. Linux only (counted SKIP elsewhere), and when a mode-000
    // directory stays listable (root).
    static void UnsearchableRemainder(string root, string scratch, string cliDll, Action<bool, string, string> Check, Action<string, string> skip)
    {
        var dummy = Path.Combine(scratch, "p10-37-dummy.json");
        File.WriteAllText(dummy, "{}\n", new UTF8Encoding(false));
        var project = Path.Combine(root, "examples", "after.json");
        string Failed(string code, string? detail = null) => detail is null
            ? JsonSerializer.Serialize(new { status = "failed", code })
            : JsonSerializer.Serialize(new { status = "failed", code, detail });
        // (mode, label, arguments with the relative output, the literal line)
        var cases = new List<(string Mode, string Label, string[] Arguments, string Expected)>
        {
            ("parent", "generate-prototypes output", new[] { "generate-prototypes", dummy, RelativeOutput }, Failed("output_directory_not_found")),
            ("parent", "generate-typology output", new[] { "generate-typology", dummy, RelativeOutput }, Failed("output_directory_not_found")),
            ("parent", "plan-layouts output", new[] { "plan-layouts", dummy, RelativeOutput }, Failed("output_directory_not_found")),
            ("parent", "export-gltf output", new[] { "export-gltf", dummy, "relative-output.glb" }, Failed("output_directory_not_found")),
            ("parent", "bcf-export output", new[] { "bcf-export", dummy, "relative-output.bcfzip" }, Failed("bcf_export_output_invalid", "output_directory_not_found")),
            ("cwd", "export-gltf output (valid BIM-IR, late write)", new[] { "export-gltf", project, "relative-output.glb" }, Failed("output_io_error", "UnauthorizedAccessException")),
        };
        string Label(string mode, string what) => "P10-37 unsearchable " + mode + " (Linux): " + what;
        const string Reference = "export-gltf valid BIM-IR with an absolute output writes (precondition)";
        if (!OperatingSystem.IsLinux())
        {
            foreach (var c in cases) skip(Prefix + Label(c.Mode, c.Label), "Linux only: macOS GetFullPath refuses the relative output (P10-32), Windows has no Unix permission bits");
            skip(Prefix + Label("cwd", Reference), "Linux only");
            return;
        }
        const UnixFileMode Owner = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        var probeDirectory = Path.Combine(scratch, "p10-37-probe");
        Directory.CreateDirectory(probeDirectory);
        bool denied;
        Chmod(probeDirectory, UnixFileMode.None);
        try { Directory.GetFileSystemEntries(probeDirectory); denied = false; }
        catch (UnauthorizedAccessException) { denied = true; }
        finally { Chmod(probeDirectory, Owner); }
        if (!denied)
        {
            foreach (var c in cases) skip(Prefix + Label(c.Mode, c.Label), "a mode-000 directory is still listable (privileged runner)");
            skip(Prefix + Label("cwd", Reference), "a mode-000 directory is still listable (privileged runner)");
            return;
        }

        Assembly? cli = null;
        try { cli = Assembly.LoadFrom(cliDll); }
        catch (Exception error) when (error is IOException or BadImageFormatException) { Check(false, "the Release CLI assembly loads", error.Message); }
        var entry = cli?.EntryPoint;
        if (entry is null) { Check(false, "the Release CLI assembly has an entry point", cliDll); return; }
        var original = Environment.CurrentDirectory;
        var exitBefore = Environment.ExitCode;

        // Precondition of (2): the input is valid, so the relative run's refusal can only come from the write.
        var refDirectory = Path.Combine(scratch, "p10-37-reference");
        Directory.CreateDirectory(refDirectory);
        var refOutput = Path.Combine(refDirectory, "model.glb");
        var refRun = Invoke(entry, new[] { "export-gltf", project, refOutput });
        var refWrote = File.Exists(refOutput) && new FileInfo(refOutput).Length > 0;
        Directory.Delete(refDirectory, true);
        Check(refRun.Exit == 0 && refWrote && refRun.Error.Length == 0 && refRun.Line.StartsWith("{\"status\":\"succeeded\",\"format\":\"glb\"", StringComparison.Ordinal),
            Label("cwd", Reference), "exit " + refRun.Exit.ToString(CultureInfo.InvariantCulture) + (refWrote ? " wrote " : " ") + refRun.Line + (refRun.Error.Length > 0 ? " stderr " + refRun.Error : ""));

        foreach (var (mode, what, arguments, expected) in cases)
        {
            var label = Label(mode, what);
            var parent = Path.Combine(scratch, "p10-37-" + mode + "-" + Guid.NewGuid().ToString("N"));
            var cwd = Path.Combine(parent, "cwd");
            Directory.CreateDirectory(cwd);
            var locked = mode == "cwd" ? cwd : parent;
            var probe = "";
            (int Exit, string Line, string Error) run;
            try
            {
                run = Invoke(entry, arguments, () =>
                {
                    Directory.SetCurrentDirectory(cwd);
                    Chmod(locked, UnixFileMode.None);
                    try { Path.GetFullPath(RelativeOutput); probe = "GetFullPath accepted"; }
                    catch (Exception failure) { probe = "GetFullPath threw " + failure.GetType().FullName; }
                });
            }
            finally
            {
                Chmod(locked, Owner);
                Directory.SetCurrentDirectory(original);
            }
            var line = run.Line.Replace(scratch, "<scratch>", StringComparison.Ordinal);
            var measured = probe + "; exit " + run.Exit.ToString(CultureInfo.InvariantCulture) + " " + line + (run.Error.Length > 0 ? " stderr " + run.Error : "");
            Check(probe == "GetFullPath accepted", label + ": precondition: Path.GetFullPath of the relative output is accepted (Linux)", measured);
            Check(run.Exit == 1 && line == expected && run.Error.Length == 0 && !line.Contains("internal_error", StringComparison.Ordinal),
                label + ": a relative output is exactly " + expected + " (exit 1, empty stderr)", measured);
            Check(Environment.CurrentDirectory == original, label + ": the working directory is restored (finally)", Environment.CurrentDirectory + " != " + original);
            var written = Directory.GetFiles(cwd).Concat(Directory.GetFiles(parent)).ToArray();
            Check(written.Length == 0, label + ": no output file is written", string.Join(",", written));
            Directory.Delete(parent, true);
        }
        Check(Environment.ExitCode == exitBefore, Label("both", "Environment.ExitCode is restored (finally)"),
            Environment.ExitCode.ToString(CultureInfo.InvariantCulture) + ", before " + exitBefore.ToString(CultureInfo.InvariantCulture));
    }

    // ---- P10-39: the remaining late writes (Linux) and skills-lock through SkillLockTool.PathProblem (Linux, macOS) ----
    // (1) generate-prototypes, generate-typology, plan-layouts and bcf-export with a valid input (absolute) and a relative
    // output under a mode-000 working directory: GetFullPath accepts (Linux), the output rule accepts, the input is read and
    // the result built, and the exclusive CreateNew write meets EACCES: the verb's typed output_io_error with detail
    // UnauthorizedAccessException (bcf-export: bcf_export_output_io_error). Precondition per verb: the same input with an
    // absolute output writes (exit 0, succeeded). Linux only (macOS refuses the relative output up front, P10-32).
    // (2) skills-lock verify with one relative path (the skills directory, or the lock) under a mode-000 working directory
    // or parent. Both paths pass SkillLockTool.PathProblem (shared with the MCP tool skills_lock_verify). Precondition: with
    // the working directory searchable the relative call verifies. Linux: GetFullPath accepts and the engine reports the
    // unreadable path (the P10-37 MCP report for skills; lock_missing for the lock). macOS: GetFullPath throws
    // UnauthorizedAccessException, which PathProblem must refuse as skills_lock_path_invalid (detail "skills"|"lock"), never
    // Program's generic catch. Unix only; counted SKIP on Windows and when a mode-000 directory stays listable (root).
    // Exit 1, empty stderr, nothing written, the lock and pack bytes unchanged; modes, cwd and ExitCode restored.
    static string? PrivilegeSkip(string scratch, string name)
    {
        if (OperatingSystem.IsWindows()) return "Unix permission bits (chmod 000) only";
        var probe = Path.Combine(scratch, name);
        Directory.CreateDirectory(probe);
        bool denied;
        Chmod(probe, UnixFileMode.None);
        try { Directory.GetFileSystemEntries(probe); denied = false; }
        catch (UnauthorizedAccessException) { denied = true; }
        finally { Chmod(probe, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
        return denied ? null : "a mode-000 directory is still listable (privileged runner)";
    }

    static void LateWrites(string scratch, string cliDll, Action<bool, string, string> Check, Action<string, string> skip)
    {
        string Write(string name, string text) { var path = Path.Combine(scratch, name); File.WriteAllText(path, text, new UTF8Encoding(false)); return path; }
        var prototypes = Write("p10-39-prototypes.json", "{\"typology\":1,\"lot\":{\"width_m\":7,\"depth_m\":12},\"alternatives\":2}");
        var typology = Write("p10-39-typology.json", "{\"pack\":\"bim.typology.vivienda-unifamiliar\",\"family_size\":3,\"lot\":{\"width_m\":16,\"depth_m\":16},\"alternatives\":2,\"seed\":0,\"project_id\":\"00000000-0000-4000-8000-0000000007a7\"}");
        var brief = Write("p10-39-brief.json", "{\"brief_version\":1,\"name\":\"Small studio\",\"constraints\":{\"site\":{\"width_m\":6,\"depth_m\":8},\"levels\":1},"
            + "\"rooms\":[{\"id\":\"living\",\"name\":\"Living\",\"target_area_m2\":20,\"min_area_m2\":15},{\"id\":\"bath\",\"name\":\"Bath\",\"target_area_m2\":4,\"min_area_m2\":3}],"
            + "\"adjacencies\":[{\"a\":\"living\",\"b\":\"bath\",\"kind\":\"required\"}]}");
        var issues = Write("p10-39-issues.json", "{\"kind\":\"bcf-issues\",\"version\":1,\"project\":{\"id\":\"00000000-0000-4000-8000-000000000039\",\"name\":\"P10-39\",\"author\":\"tests\",\"timestamp\":\"2026-11-02T10:00:00Z\"},"
            + "\"issues\":[{\"id\":\"00000000-0000-4000-8000-000000000391\",\"title\":\"late write\",\"severity\":\"info\"}]}");
        const string IoError = """{"status":"failed","code":"output_io_error","detail":"UnauthorizedAccessException"}""";
        // (verb, arguments for an output path, relative output name, the literal line)
        var cases = new List<(string Verb, Func<string, string[]> Arguments, string Relative, string Expected)>
        {
            ("generate-prototypes", output => new[] { "generate-prototypes", prototypes, output }, RelativeOutput, IoError),
            ("generate-typology", output => new[] { "generate-typology", typology, output }, RelativeOutput, IoError),
            ("plan-layouts", output => new[] { "plan-layouts", brief, output, "--alternatives", "1" }, RelativeOutput, IoError),
            ("bcf-export", output => new[] { "bcf-export", issues, output }, "relative-output.bcfzip", """{"status":"failed","code":"bcf_export_output_io_error","detail":"UnauthorizedAccessException"}"""),
        };
        string Label(string what) => "P10-39 late write, unsearchable cwd (Linux): " + what;
        var why = !OperatingSystem.IsLinux() ? "Linux only: macOS GetFullPath refuses the relative output up front (P10-32), Windows has no Unix permission bits" : PrivilegeSkip(scratch, "p10-39-late-probe");
        if (why is not null)
        {
            foreach (var c in cases) skip(Prefix + Label(c.Verb + " valid input, relative output"), why);
            return;
        }
        Assembly? cli = null;
        try { cli = Assembly.LoadFrom(cliDll); }
        catch (Exception error) when (error is IOException or BadImageFormatException) { Check(false, "the Release CLI assembly loads", error.Message); }
        var entry = cli?.EntryPoint;
        if (entry is null) { Check(false, "the Release CLI assembly has an entry point", cliDll); return; }
        var original = Environment.CurrentDirectory;
        var exitBefore = Environment.ExitCode;
        const UnixFileMode Owner = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        foreach (var (verb, arguments, relative, expected) in cases)
        {
            var label = Label(verb + " valid input, relative output");
            var refDirectory = Path.Combine(scratch, "p10-39-reference-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(refDirectory);
            var refOutput = Path.Combine(refDirectory, relative);
            var refRun = Invoke(entry, arguments(refOutput));
            var refWrote = File.Exists(refOutput) && new FileInfo(refOutput).Length > 0;
            Directory.Delete(refDirectory, true);
            Check(refRun.Exit == 0 && refWrote && refRun.Error.Length == 0 && refRun.Line.StartsWith("{\"status\":\"succeeded\"", StringComparison.Ordinal),
                label + ": precondition: the same input with an absolute output writes", "exit " + refRun.Exit.ToString(CultureInfo.InvariantCulture) + (refWrote ? " wrote " : " ")
                + refRun.Line.Replace(scratch, "<scratch>", StringComparison.Ordinal) + (refRun.Error.Length > 0 ? " stderr " + refRun.Error : ""));

            var parent = Path.Combine(scratch, "p10-39-late-" + Guid.NewGuid().ToString("N"));
            var cwd = Path.Combine(parent, "cwd");
            Directory.CreateDirectory(cwd);
            var probe = "";
            (int Exit, string Line, string Error) run;
            try
            {
                run = Invoke(entry, arguments(relative), () =>
                {
                    Directory.SetCurrentDirectory(cwd);
                    Chmod(cwd, UnixFileMode.None);
                    try { Path.GetFullPath(relative); probe = "GetFullPath accepted"; }
                    catch (Exception failure) { probe = "GetFullPath threw " + failure.GetType().FullName; }
                });
            }
            finally
            {
                Chmod(cwd, Owner);
                Directory.SetCurrentDirectory(original);
            }
            var line = run.Line.Replace(scratch, "<scratch>", StringComparison.Ordinal);
            var measured = probe + "; exit " + run.Exit.ToString(CultureInfo.InvariantCulture) + " " + line + (run.Error.Length > 0 ? " stderr " + run.Error : "");
            Check(probe == "GetFullPath accepted", label + ": precondition: Path.GetFullPath of the relative output is accepted (Linux)", measured);
            Check(run.Exit == 1 && line == expected && run.Error.Length == 0, label + ": the late write is exactly " + expected + " (exit 1, empty stderr)", measured);
            Check(Environment.CurrentDirectory == original, label + ": the working directory is restored (finally)", Environment.CurrentDirectory + " != " + original);
            var written = Directory.GetFiles(cwd).Concat(Directory.GetFiles(parent)).ToArray();
            Check(written.Length == 0, label + ": no output file is written", string.Join(",", written));
            Directory.Delete(parent, true);
        }
        Check(Environment.ExitCode == exitBefore, Label("Environment.ExitCode is restored (finally)"),
            Environment.ExitCode.ToString(CultureInfo.InvariantCulture) + ", before " + exitBefore.ToString(CultureInfo.InvariantCulture));
    }

    // The P10-37 MCP report (tests/mcp/DeletedCwdPathToolTests.cs LockedSkills37): the CLI verify line equals the MCP text.
    const string LockedSkills39 = """{"status":"failed","code":"skills_invalid","mode":"verify","verified":false,"lock_version":1,"content_hash":"bim-skill-pack-sha256-v1","packs":[{"id":"bim.test.gamma","version":"1.0.0","content_sha256":"9adb9e8f6b09883bb1579edc8fd96f171301b897581b906020a7a5d4aa6b0000","state":"skill_lock_missing","detail":"pack directory not found under the skills root"}],"issues":[{"code":"skills_invalid","subject":".","detail":"root_missing: skills root directory not found"},{"code":"skill_lock_missing","subject":"bim.test.gamma","detail":"pack directory not found under the skills root"}]}""";
    const string LockName39 = "skills.lock.json";
    const string LockMissing39 = """{"status":"failed","code":"lock_missing","subject":"skills.lock.json","detail":"lock file not found","mode":"verify","verified":false,"packs":[],"issues":[{"code":"lock_missing","subject":"skills.lock.json","detail":"lock file not found"}]}""";

    static void SkillsLockUnsearchable(string scratch, string cliDll, Action<bool, string, string> Check, Action<string, string> skip)
    {
        const string Pack = "bim.test.gamma";
        var cases = new List<(string Mode, string Parameter)> { ("cwd", "skills"), ("cwd", "lock"), ("parent", "skills"), ("parent", "lock") };
        string Label(string mode, string what) => "P10-39 skills-lock verify, unsearchable " + mode + ": " + what;
        var why = PrivilegeSkip(scratch, "p10-39-lock-probe");
        if (why is not null)
        {
            foreach (var (mode, parameter) in cases) skip(Prefix + Label(mode, "relative " + parameter), why);
            return;
        }
        Assembly? cli = null;
        try { cli = Assembly.LoadFrom(cliDll); }
        catch (Exception error) when (error is IOException or BadImageFormatException) { Check(false, "the Release CLI assembly loads", error.Message); }
        var entry = cli?.EntryPoint;
        if (entry is null) { Check(false, "the Release CLI assembly has an entry point", cliDll); return; }
        var original = Environment.CurrentDirectory;
        var exitBefore = Environment.ExitCode;
        const UnixFileMode Owner = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        var manifest = new UTF8Encoding(false).GetBytes("{\"manifest_version\":1,\"id\":\"" + Pack + "\",\"version\":\"1.0.0\",\"kind\":\"qa\",\"description\":\"P10-37 lock pack\",\"priority\":10}\n");
        foreach (var (mode, parameter) in cases)
        {
            var label = Label(mode, "relative " + parameter);
            var parent = Path.Combine(scratch, "p10-39-lock-" + mode + "-" + Guid.NewGuid().ToString("N"));
            var cwd = Path.Combine(parent, "cwd");
            Directory.CreateDirectory(cwd);
            // The relative entry lives in the working directory; the other one is absolute outside the locked tree.
            var outside = Path.Combine(scratch, "p10-39-lock-outside-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(outside);
            var skills = Path.Combine(parameter == "skills" ? cwd : outside, "skills");
            Directory.CreateDirectory(Path.Combine(skills, Pack));
            var packFile = Path.Combine(skills, Pack, "skill.json");
            File.WriteAllBytes(packFile, manifest);
            var lockFile = Path.Combine(parameter == "lock" ? cwd : outside, LockName39);
            File.WriteAllBytes(lockFile, Bim.Core.SkillLockFile.Serialize(Bim.Core.SkillLocking.Pin(skills, new[] { Pack })));
            var lockBytes = File.ReadAllBytes(lockFile);
            string[] args = parameter == "skills" ? new[] { "skills-lock", "verify", "skills", lockFile } : new[] { "skills-lock", "verify", skills, LockName39 };
            var relative = args[parameter == "skills" ? 2 : 3];
            var locked = mode == "cwd" ? cwd : parent;
            var entriesBefore = Directory.GetFileSystemEntries(cwd).Length;

            (int Exit, string Line, string Error, string Probe) Call(bool lockIt)
            {
                var probe = "";
                (int Exit, string Line, string Error) run;
                try
                {
                    run = Invoke(entry, args, () =>
                    {
                        Directory.SetCurrentDirectory(cwd);
                        if (lockIt) Chmod(locked, UnixFileMode.None);
                        try { Path.GetFullPath(relative); probe = "GetFullPath accepted"; }
                        catch (Exception failure) { probe = "GetFullPath threw " + failure.GetType().FullName; }
                    });
                }
                finally
                {
                    Chmod(locked, Owner);
                    Directory.SetCurrentDirectory(original);
                }
                return (run.Exit, run.Line.Replace(scratch, "<scratch>", StringComparison.Ordinal), run.Error, probe);
            }
            var reference = Call(false);
            Check(reference.Exit == 0 && reference.Error.Length == 0 && reference.Line.StartsWith("{\"status\":\"succeeded\"", StringComparison.Ordinal) && reference.Line.Contains("\"verified\":true", StringComparison.Ordinal),
                label + ": precondition: with the working directory searchable the relative " + parameter + " path verifies", "exit " + reference.Exit.ToString(CultureInfo.InvariantCulture) + " " + reference.Line + " " + reference.Error);
            var locked1 = Call(true);
            var measured = locked1.Probe + "; exit " + locked1.Exit.ToString(CultureInfo.InvariantCulture) + " " + locked1.Line + (locked1.Error.Length > 0 ? " stderr " + locked1.Error : "");
            // macOS: GetFullPath throws, PathProblem refuses the path. Linux: GetFullPath accepts, the engine reports the path.
            var macOS = OperatingSystem.IsMacOS();
            var expectedProbe = macOS ? "GetFullPath threw System.UnauthorizedAccessException" : "GetFullPath accepted";
            var expected = macOS ? JsonSerializer.Serialize(new { status = "failed", code = "skills_lock_path_invalid", detail = parameter })
                : parameter == "skills" ? LockedSkills39 : LockMissing39;
            Check(locked1.Probe == expectedProbe, label + ": precondition: " + expectedProbe + " (" + (macOS ? "macOS" : "Linux") + ")", measured);
            Check(locked1.Exit == 1 && locked1.Line == expected && locked1.Error.Length == 0, label + ": exactly " + expected + " (exit 1, empty stderr)", measured);
            Check(Environment.CurrentDirectory == original, label + ": the working directory is restored (finally)", Environment.CurrentDirectory + " != " + original);
            Check(File.ReadAllBytes(lockFile).AsSpan().SequenceEqual(lockBytes) && File.ReadAllBytes(packFile).AsSpan().SequenceEqual(manifest)
                && Directory.GetFileSystemEntries(cwd).Length == entriesBefore, label + ": the lock and the pack are unchanged and nothing is written", lockFile.Replace(scratch, "<scratch>", StringComparison.Ordinal));
            Directory.Delete(parent, true);
            Directory.Delete(outside, true);
        }
        Check(Environment.ExitCode == exitBefore, Label("both", "Environment.ExitCode is restored (finally)"),
            Environment.ExitCode.ToString(CultureInfo.InvariantCulture) + ", before " + exitBefore.ToString(CultureInfo.InvariantCulture));
    }

    // ---- P10-41: the remaining MCP PathProblem copies and the lock-path verbs under an unsearchable working directory ----
    // 1. Static pin over all eight MCP PathProblem copies (every host): the one Path.GetFullPath try in each copy is
    //    followed by a catch filter that takes ArgumentException, NotSupportedException, PathTooLongException,
    //    FileNotFoundException and UnauthorizedAccessException (the P10-39 SkillLockTool filter); a planted mutant without
    //    UnauthorizedAccessException must be refused by the same reader.
    // 2. macOS, measured through a real McpServer tools/call in process (tests/mcp does not run on macOS; this exe compiles
    //    the same interfaces/mcp sources): the 17 P10-35 cases (one relative path parameter, every other path absolute)
    //    under a mode-000 working directory and under a mode-000 parent; GetFullPath throws UnauthorizedAccessException
    //    there, and the response is isError with exactly
    //    {"status":"failed","code":"<tool>_path_invalid","detail":"<parameter>"}. Linux is covered by tests/mcp (P10-35
    //    Unsearchable), Windows has no Unix permission bits: counted SKIP.
    // 3. macOS and Linux: jurisdiction-resolve --lock and skills-lock pin/update/unpin with a relative lock under a mode-000
    //    working directory or parent, through the real CLI entry point; the searchable reference succeeds, the locked line
    //    is pinned (macOS skills_lock_path_invalid "lock"; Linux as measured), exit 1, empty stderr, the lock bytes
    //    unchanged and nothing written. Every case runs or is a counted
    //    SKIP; on a non-root Linux or macOS runner every case runs.
    static void P10_41(string root, string scratch, string cliDll, Action<bool, string, string> Check, Action<string, string> skip)
    {
        PathProblemFilters41(root, Check);
        McpUnsearchable41(scratch, Check, skip);
        LockVerbsUnsearchable41(root, scratch, cliDll, Check, skip);
        RestoreSelfTest43(scratch, Check, skip);
        WriteFailed43SelfTest(Check);
        RestoreProblemsSelfTest45(Check);
        RestoreWiring47(root, Check);
        LockVerbsSelfTest51(root, Check);
        WiringComments55(root, Check);
        WiringComments57(root, Check);
        SelfBodySelfTest59(Check);
        PlaceholderSelfTest69(Check);
        PlaceholderSelfTest71(Check);
        PlaceholderSelfTest73(Check);
        PlaceholderSelfTest75(Check);
        PlaceholderSelfTest77(Check);
        PlaceholderSelfTest79(Check);
        PlaceholderSelfTest81(Check);
        PlaceholderWiring71(root, Check);
        PlaceholderWiring77(root, Check);
        PlaceholderWiring79(root, Check);
        PlaceholderWiring81(root, Check);
        PlaceholderWiring83(root, Check);
        PlaceholderWiring85(root, Check);
        PlaceholderWiring87(root, Check);
        PlaceholderWiring89(root, Check);
        PlaceholderWiring91(root, Check);
        PlaceholderWiring93(root, Check);
        PlaceholderWiring95(root, Check);
        PlaceholderWiring97(root, Check);
        PlaceholderWiring99(root, Check);
        PlaceholderWiring101(root, Check);
        PlaceholderWiring103(root, Check);
        PlaceholderWiring105(root, Check);
        PlaceholderWiring107(root, Check);
        PlaceholderWiring109(root, Check);
        PlaceholderWiring111(root, Check);
        PlaceholderWiring113(root, Check);
        PlaceholderWiring115(root, Check);
        PlaceholderWiring117(root, Check);
        PlaceholderWiring119(root, Check);
        PlaceholderWiring121(root, Check);
        PlaceholderWiring123(root, Check);
        PlaceholderWiring125(root, Check);
        Contract47(root, Check);
        GenericCatch43(scratch, cliDll, Check);
    }

    static readonly string[] Tools41 = { "AuditVerifyTool", "DiffIntentTool", "DocRealizedTool", "DocUpdateTool", "GeneratePrototypesTool", "GenerateTypologyTool", "PlanLayoutsTool", "SkillLockTool" };
    static readonly string[] Filter41 = { "ArgumentException", "NotSupportedException", "PathTooLongException", "FileNotFoundException", "UnauthorizedAccessException" };

    // Null when the source's PathProblem GetFullPath catch takes every Filter41 type, else what is wrong. P10-43: the reader
    // does not depend on the layout: the try and the catch filter may be split over lines and indented any way (only
    // whitespace and // comment lines may stand between the try and its catch); the filter must have the shape
    // catch (Exception <v>) when (<v> is A or B or ...), checked by a reformat self-test in PathProblemFilters41.
    static readonly System.Text.RegularExpressions.Regex Try41 = new(@"try\s*\{\s*Path\.GetFullPath\(\s*path\s*\)\s*;\s*\}", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    static readonly System.Text.RegularExpressions.Regex Catch41 = new(
        @"\G(?:\s|//[^\n]*\n)*catch\s*\(\s*Exception\s+(?<v>\w+)\s*\)\s*when\s*\(\s*\k<v>\s+is\s+(?<types>[A-Za-z_][\w.]*(?:\s+or\s+[A-Za-z_][\w.]*)*)\s*\)",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    // P10-47: the parameter list may hold balanced parentheses (a default containing calls). P10-49: parentheses inside
    // string (raw, verbatim, regular) and char defaults are skipped; stated limit: an interpolated string default
    // ($"...") is read as a regular string, so a quote inside one of its holes ends it early.
    // P10-51: the parameter list pattern (after the opening parenthesis, through the closing one), shared with LockVerbs47
    // (P10-53: renamed from the P10-49 name to its P10-51 name; the
    // interpolated string default limit above applies to both).
    // P10-79: a verbatim literal opens at @" or @$" (and $@" through the $ read as a plain character), so the @$ order is
    // read as verbatim (a backslash is text), as Condition73 reads it (PlaceholderSelfTest79). Its closing quote may not be
    // followed by another quote (else a doubled quote could close it by backtracking), so a verbatim literal left unclosed
    // falls back to reading its @ as a plain character and its quote as a regular literal (planted in PlaceholderWiring77).
    const string Parameters51 = @"(?>(?<q>""{3,})[\s\S]*?\k<q>|@\$?""(?:[^""]|"""")*""(?!"")|""(?:[^""\\\n]|\\.)*""|'(?:[^'\\\n]|\\.)*'|[^()""']|\((?<d>)|\)(?<-d>))*(?(d)(?!))\)";
    static readonly System.Text.RegularExpressions.Regex Declaration45 = new(@"\bPathProblem\s*\(" + Parameters51 + @"\s*\{", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    static string? FilterProblem41(string source)
    {
        var tries = Try41.Matches(source);
        if (tries.Count != 1) return "not exactly one 'try { Path.GetFullPath(path); }' (any layout): " + tries.Count.ToString(CultureInfo.InvariantCulture);
        var at = tries[0].Index;
        // P10-45: brace scoping, not indentation: the try lies inside the body of the last 'PathProblem(<parameters>) {'
        // declaration before it (BlockEnd45 skips braces in strings, chars and comments).
        var declaration = Declaration45.Matches(source).Where(match => match.Index < at).LastOrDefault();
        var close = declaration is null ? -1 : BlockEnd45(source, declaration.Index + declaration.Length - 1);
        if (close < at) return "the GetFullPath try is not inside PathProblem (brace scoping: " + (declaration is null ? "no 'PathProblem(...) {' declaration before it" : close < 0 ? "its body is not closed" : "its body closes before the try") + ")";
        var filter = Catch41.Match(source, at + tries[0].Length);
        if (!filter.Success) return "no 'catch (Exception e) when (e is A or B ...)' filter directly follows the GetFullPath try (only whitespace and // comment lines may stand between)";
        var types = System.Text.RegularExpressions.Regex.Split(filter.Groups["types"].Value, @"\s+or\s+");
        var missing = Filter41.Where(type => !types.Contains(type, StringComparer.Ordinal)).ToArray();
        return missing.Length == 0 ? null : "the filter (" + string.Join(" or ", types) + ") lacks " + string.Join(", ", missing);
    }

    static void PathProblemFilters41(string root, Action<bool, string, string> Check)
    {
        string? skillLock = null;
        foreach (var tool in Tools41)
        {
            var path = Path.Combine(root, "interfaces", "mcp", tool + ".cs");
            string? source = null;
            try { source = File.ReadAllText(path); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Check(false, "P10-41 static pin: " + tool + ".cs is readable", error.Message); continue; }
            if (tool == "SkillLockTool") skillLock = source;
            var problem = FilterProblem41(source ?? "");
            Check(problem is null, "P10-41 static pin: " + tool + ".PathProblem's GetFullPath catch takes UnauthorizedAccessException (with ArgumentException, NotSupportedException, PathTooLongException, FileNotFoundException)", problem ?? "");
        }
        Check(Tools41.Length == 8 && Tools41.Distinct().Count() == 8, "P10-41 static pin: fixture: eight PathProblem copies", string.Join(",", Tools41));
        // The reader refuses a planted mutant (the SkillLockTool filter
        // without UnauthorizedAccessException) and a missing try.
        if (skillLock is not null)
        {
            var mutant = skillLock.Replace(" or UnauthorizedAccessException)", ")", StringComparison.Ordinal);
            Check(mutant != skillLock && FilterProblem41(mutant) is { } why && why.Contains("UnauthorizedAccessException", StringComparison.Ordinal),
                "P10-41 static pin: the reader refuses a filter without UnauthorizedAccessException (planted mutant)", FilterProblem41(mutant) ?? "accepted");
            Check(FilterProblem41(skillLock.Replace("try { Path.GetFullPath(path); }", "Path.GetFullPath(path);", StringComparison.Ordinal)) is not null,
                "P10-41 static pin: the reader refuses a PathProblem without the GetFullPath try (planted mutant)", "");
            // P10-43 reformat self-test: the same SkillLockTool source with the try and the filter split over lines (a
            // comment line between them, one type per line, other indentation) is still accepted, and the reformatted filter
            // without UnauthorizedAccessException, or testing another variable, is still refused.
            const string OneLine = "catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException or FileNotFoundException or UnauthorizedAccessException)";
            var nl = Environment.NewLine;
            var split = "catch (Exception error)" + nl + "            when (error is ArgumentException" + nl + "                or NotSupportedException" + nl + "                or PathTooLongException"
                + nl + "                or FileNotFoundException" + nl + "                or UnauthorizedAccessException" + nl + "            )";
            var reformatted = skillLock.Replace(OneLine, "// P10-43 reformat self-test" + nl + "        " + split, StringComparison.Ordinal)
                .Replace("try { Path.GetFullPath(path); }", "try" + nl + "        {" + nl + "            Path.GetFullPath(path);" + nl + "        }", StringComparison.Ordinal);
            Check(reformatted.Contains(split, StringComparison.Ordinal) && !reformatted.Contains("try { Path.GetFullPath(path); }", StringComparison.Ordinal) && FilterProblem41(reformatted) is null,
                "P10-43 static pin reformat self-test: the reader accepts the SkillLockTool try and filter split over lines",
                FilterProblem41(reformatted) ?? (reformatted.Contains(split, StringComparison.Ordinal) ? "try not reformatted" : "filter not reformatted"));
            var splitMutant = reformatted.Replace(nl + "                or UnauthorizedAccessException", "", StringComparison.Ordinal);
            Check(splitMutant != reformatted && FilterProblem41(splitMutant) is { } splitWhy && splitWhy.Contains("lacks UnauthorizedAccessException", StringComparison.Ordinal),
                "P10-43 static pin reformat self-test: the reader refuses the split filter without UnauthorizedAccessException", FilterProblem41(splitMutant) ?? "accepted");
            Check(FilterProblem41(skillLock.Replace(OneLine, "catch (Exception error) when (other is ArgumentException)", StringComparison.Ordinal)) is not null,
                "P10-43 static pin reformat self-test: the reader refuses a filter that tests another variable", "");
            ScopingSelfTest45(skillLock, Check);
            ScopingSelfTest47(skillLock, Check);
            ScopingSelfTest49(skillLock, Check);
            ScopingSelfTest51(Check);
            ScopingSelfTest53(Check);
            ScopingSelfTest55(Check);
            ScopingSelfTest57(Check);
            ScopingSelfTest59(Check);
            ScopingSelfTest61(Check);
        }
    }

    // P10-55 self-tests: a non-raw interpolated literal ($"..." or $@"...") may hold a closing brace in its content only
    // doubled (}} is an escaped brace); a lone closing brace there is refused by C# (CS8086), so the literal is reported
    // unclosed. A hole's closing brace and a format clause's closing brace stay hole syntax.
    static void ScopingSelfTest55(Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-55 static pin scanner self-test: " + what;
        var accepted = new (string Name, string Text)[]
        {
            ("$ escaped closing braces around a hole", "{ a = $\"x }} {y} }}\"; }"),
            ("$@ escaped closing braces after a hole", "{ a = $@\"{y}}} \"\" }}\"; }"),
            ("$ format clause hole and an escaped closing brace", "{ a = $\"{y:N2} }}\"; }"),
        };
        var wrong = accepted.Where(block => BlockEnd45(block.Text, 0) != block.Text.Length - 1)
            .Select(block => block.Name + " (" + BlockEnd45(block.Text, 0).ToString(CultureInfo.InvariantCulture) + " of " + (block.Text.Length - 1).ToString(CultureInfo.InvariantCulture) + ")").ToArray();
        Check(wrong.Length == 0, Label("BlockEnd45 accepts doubled closing braces in non-raw interpolated content"), string.Join(" | ", wrong));
        var refused = new (string Name, string Text)[]
        {
            ("$ lone closing brace", "{ a = $\"x } y\"; }"),
            ("$@ lone closing brace after a hole", "{ a = $@\"{y} }\"; }"),
            ("$ three closing braces", "{ a = $\"}}}\"; }"),
            ("$ lone closing brace after a format clause hole", "{ a = $\"{y:N2} }\"; }"),
        };
        var taken = refused.Where(block => BlockEnd45(block.Text, 0) != -1).Select(block => block.Name).ToArray();
        Check(taken.Length == 0, Label("BlockEnd45 reports a lone closing brace in non-raw interpolated content (C# CS8086) as unclosed"), string.Join(" | ", taken));
    }

    // P10-57 self-tests: in a non-raw hole ($"..." or $@"...") C# ends the format clause at its first closing brace, which
    // closes the hole; the closing braces right after it are content and follow the P10-55 rule (}} is an escaped brace, a
    // lone one is refused). Measured by a compiled probe (EchoFormat57
    // returns the format it receives) and pinned on BlockEnd45.
    static void ScopingSelfTest57(Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-57 static pin scanner self-test: " + what;
        var echo = new EchoFormat57();
        var regular = $"{echo:N2}}}";
        var verbatim = $@"{echo:N2}}}";
        Check(regular == "[N2]}" && verbatim == "[N2]}",
            Label("C# ends a non-raw hole's format clause at its first closing brace and reads the rest of the run as content (compiled probe)"), regular + " | " + verbatim);
        var accepted = new (string Name, string Text)[]
        {
            ("$ format clause hole closed by three braces", "{ a = $\"{y:N2}}}\"; }"),
            ("$@ format clause hole closed by three braces", "{ a = $@\"{y:N2}}}\"; }"),
            ("$ format clause hole closed by five braces", "{ a = $\"{y:N2}}}}}\"; }"),
            ("$ alignment and format clause hole closed by three braces", "{ a = $\"{y,4:N2}}}\"; }"),
        };
        var wrong = accepted.Where(block => BlockEnd45(block.Text, 0) != block.Text.Length - 1)
            .Select(block => block.Name + " (" + BlockEnd45(block.Text, 0).ToString(CultureInfo.InvariantCulture) + " of " + (block.Text.Length - 1).ToString(CultureInfo.InvariantCulture) + ")").ToArray();
        Check(wrong.Length == 0, Label("BlockEnd45 accepts a non-raw format clause hole followed by escaped closing brace pairs"), string.Join(" | ", wrong));
        var refused = new (string Name, string Text)[]
        {
            ("$ format clause hole closed by two braces", "{ a = $\"{y:N2}}\"; }"),
            ("$@ format clause hole closed by two braces", "{ a = $@\"{y:N2}}\"; }"),
            ("$ format clause hole closed by four braces", "{ a = $\"{y:N2}}}}\"; }"),
        };
        var taken = refused.Where(block => BlockEnd45(block.Text, 0) != -1).Select(block => block.Name).ToArray();
        Check(taken.Length == 0, Label("BlockEnd45 reports a non-raw format clause hole followed by a lone closing brace (an even run) as unclosed"), string.Join(" | ", taken));
    }

    // P10-59 self-tests: format clauses beside brace runs and quotes, each measured by a compiled probe (EchoFormat57) and
    // pinned on BlockEnd45. A raw hole's format clause ends at its first closing brace: of the closing run the first n (the
    // dollars) close the hole and the rest, fewer than n, are content (as P10-51 reads it). In a non-raw format clause a
    // regular string reads a backslash as an escape (\" is a quote in the format), a verbatim one reads "" as a quote, and
    // a lone quote ends the literal there, so the hole is unclosed (refused).
    static void ScopingSelfTest59(Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-59 static pin scanner self-test: " + what;
        var echo = new EchoFormat57();
        var raw2 = $$"""{{echo:N2}}}""";
        var raw3 = $$$"""{{{echo:N2}}}}}""";
        Check(raw2 == "[N2]}" && raw3 == "[N2]}}",
            Label("C# ends a raw hole's format clause at its first closing brace and reads the rest of the closing run (fewer than the dollars) as content (compiled probe, expected [N2]} and [N2]}})"), raw2 + " | " + raw3);
        var escaped = $"{echo:\"}";
        var backslash = $"{echo:\\}";
        var doubled = $@"{echo:""}";
        Check(escaped == "[\"]" && backslash == "[\\]" && doubled == "[\"]",
            Label("C# reads \\\" and \\\\ as escapes in a regular format clause and \"\" as a quote in a verbatim one (compiled probe, expected [\"], [\\] and [\"])"), escaped + " | " + backslash + " | " + doubled);
        var accepted = new (string Name, string Text)[]
        {
            ("$$ raw format clause hole closed by three braces", "{ a = $$" + Q3 + "{{y:N2}}}" + Q3 + "; }"),
            ("$$$ raw format clause hole closed by five braces", "{ a = $$$" + Q3 + "{{{y:N2}}}}}" + Q3 + "; }"),
            ("$ escaped quote in a format clause", "{ a = $\"{y:\\\"}\"; }"),
            ("$ escaped backslash in a format clause", "{ a = $\"{y:\\\\}\"; }"),
            ("$@ doubled quote in a format clause", "{ a = $@\"{y:\"\"}\"; }"),
        };
        var wrong = accepted.Where(block => BlockEnd45(block.Text, 0) != block.Text.Length - 1)
            .Select(block => block.Name + " (" + BlockEnd45(block.Text, 0).ToString(CultureInfo.InvariantCulture) + " of " + (block.Text.Length - 1).ToString(CultureInfo.InvariantCulture) + ")").ToArray();
        Check(wrong.Length == 0, Label("BlockEnd45 accepts raw format clause holes closed by n + k braces (k < n) and escaped quotes and backslashes in non-raw format clauses"), string.Join(" | ", wrong));
        var refused = new (string Name, string Text)[]
        {
            ("$$$ raw format clause hole closed by six braces", "{ a = $$$" + Q3 + "{{{y:N2}}}}}}" + Q3 + "; }"),
            ("$ lone quote in a format clause", "{ a = $\"{y:a\"}\"; }"),
            ("$@ lone quote in a format clause", "{ a = $@\"{y:a\"}\"; }"),
            ("$@ backslash then a lone quote in a format clause (no escape in verbatim)", "{ a = $@\"{y:\\\"}\"; }"),
        };
        var taken = refused.Where(block => BlockEnd45(block.Text, 0) != -1).Select(block => block.Name).ToArray();
        Check(taken.Length == 0, Label("BlockEnd45 reports a raw format clause closing run of twice the dollars and a lone quote in a non-raw format clause (C# ends the literal there) as unclosed"), string.Join(" | ", taken));
    }

    // P10-61 self-tests, pinned on BlockEnd45. A raw hole's format clause may not hold a quote: C# ends the hole there
    // (CS8076, measured by compiling such probes in CI run 46467918559: a lone quote, two quotes, and three quotes in a
    // four-quote literal each failed the build), so the block is refused. In any hole the first ':' outside parentheses,
    // brackets and braces opens the format clause even when it is the first of a '::': C# reads {global::X} as the
    // expression global with the format ":X" (a parenthesised global:: is the alias qualifier; compiled probe with a local
    // named global), so a quote after it is in the format clause and follows FormatEnd59.
    const string Alias61 = "alias";
    static void ScopingSelfTest61(Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-61 static pin scanner self-test: " + what;
        var global = new EchoFormat57();
        var colon = $"{global::DeletedCwdPathTests.Alias61}";
        var parenthesised = $"{(global::DeletedCwdPathTests.Alias61)}";
        Check(colon == "[:DeletedCwdPathTests.Alias61]" && parenthesised == Alias61,
            Label("C# reads the first ':' of global:: in a hole as the format colon and a parenthesised global:: as the alias qualifier (compiled probe, expected [:DeletedCwdPathTests.Alias61] and " + Alias61 + ")"), colon + " | " + parenthesised);
        var accepted = new (string Name, string Text)[]
        {
            ("$ global:: read as a format colon", "{ a = $\"{global::X.Y}\"; }"),
            ("$$ raw global:: read as a format colon", "{ a = $$" + Q3 + "{{global::X.Y}}" + Q3 + "; }"),
            ("$ parenthesised global:: then a format clause", "{ a = $\"{(global::X.Y):N2}\"; }"),
        };
        var wrong = accepted.Where(block => BlockEnd45(block.Text, 0) != block.Text.Length - 1)
            .Select(block => block.Name + " (" + BlockEnd45(block.Text, 0).ToString(CultureInfo.InvariantCulture) + " of " + (block.Text.Length - 1).ToString(CultureInfo.InvariantCulture) + ")").ToArray();
        Check(wrong.Length == 0, Label("BlockEnd45 reads global:: in a hole as a format colon"), string.Join(" | ", wrong));
        var refused = new (string Name, string Text)[]
        {
            ("$$ raw format clause holding a lone quote", "{ a = $$" + Q3 + "{{y:a\"b}}" + Q3 + "; }"),
            ("$$ raw format clause holding two quotes", "{ a = $$" + Q3 + "{{y:a\"\"b}}" + Q3 + "; }"),
            ("$$ four-quote raw format clause holding three quotes", "{ a = $$" + Q4 + "{{y:a" + Q3 + "b}}" + Q4 + "; }"),
            ("$$ raw format clause holding the closing quote run", "{ a = $$" + Q3 + "{{y:a" + Q3 + "}}" + Q3 + "; }"),
            ("$ global:: then a call with a string (its quote ends the literal in the format clause)", "{ a = $\"{global::X.Y(\"z\")}\"; }"),
        };
        var taken = refused.Where(block => BlockEnd45(block.Text, 0) != -1).Select(block => block.Name).ToArray();
        Check(taken.Length == 0, Label("BlockEnd45 reports a quote in a raw format clause (C# CS8076) and a lone quote after global:: in a hole (C# ends the literal there) as unclosed"), string.Join(" | ", taken));
    }

    // P10-59 self-test of SelfBody57 on small sources: the declaration may be indented with tabs or any spaces, carry
    // modifiers before static, and open its body on the same line; a non-static or non-void method, a commented one and a
    // longer name are not taken.
    static void SelfBodySelfTest59(Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-59 SelfBody57 self-test: " + what;
        var found = new (string Name, string Source, string Body)[]
        {
            ("tab indentation, brace on the declaration line", "class C\n{\n\tstatic void Probe59(int x) {\n\t\tB();\n\t}\n}", "{\n\t\tB();\n\t}"),
            ("two-space indentation, private modifier, default holding a parenthesis", "class C\n{\n  private static void Probe59(string s = \")\")\n  {\n  }\n}", "{\n  }"),
            ("four-space indentation, brace on the next line", "class C\n{\n    static void Probe59()\n    {\n        B();\n    }\n}", "{\n        B();\n    }"),
        };
        var wrong = found.Where(item => SelfBody57(item.Source, "Probe59") != item.Body).Select(item => item.Name + " (got '" + SelfBody57(item.Source, "Probe59") + "')").ToArray();
        Check(wrong.Length == 0, Label("SelfBody57 finds a static void body whatever the indentation, modifiers and brace placement"), string.Join(" | ", wrong));
        var missing = new (string Name, string Source)[]
        {
            ("non-static", "class C\n{\n    void Probe59()\n    {\n    }\n}"),
            ("non-void", "class C\n{\n    static int Probe59()\n    {\n        return 0;\n    }\n}"),
            ("commented", "class C\n{\n    // static void Probe59() { }\n}"),
            ("longer name", "class C\n{\n    static void Probe59X()\n    {\n    }\n}"),
        };
        var taken = missing.Where(item => SelfBody57(item.Source, "Probe59").Length != 0).Select(item => item.Name).ToArray();
        Check(taken.Length == 0, Label("SelfBody57 takes only a static void declaration of that exact name"), string.Join(" | ", taken));
    }

    sealed class EchoFormat57 : IFormattable
    {
        public string ToString(string? format, IFormatProvider? formatProvider) => "[" + (format ?? "no format") + "]";
        public override string ToString() => "[no format]";
    }

    // P10-57: the one reader of this file for its self-reading pins (RestoreWiring47, LockVerbsSelfTest51, WiringComments55
    // and WiringComments57; P10-71 adds PlaceholderWiring71), line endings normalised to \n; null after a failed readability
    // check. P10-59: this CRLF normalisation is new to RestoreWiring47 and LockVerbsSelfTest51 (they read the raw text
    // before P10-57); their mutant and planted strings hold no line break and RestoreWiringProblem47 collapses whitespace,
    // so their results do not depend on the checkout's line endings.
    static string? SelfSource57(string root, Action<bool, string, string> Check, string label)
    {
        try { return File.ReadAllText(Path.Combine(root, "tests", "cli", "DeletedCwdPathTests.cs")).Replace("\r\n", "\n", StringComparison.Ordinal); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Check(false, label + ": tests/cli/DeletedCwdPathTests.cs is readable", error.Message); return null; }
    }

    // P10-57: the body (from its opening brace through its closing one) of the 'static void <declaration>(' method in
    // source, or "" when not found or not closed. P10-59: relaxed: any indentation (spaces or tabs), lowercase modifiers
    // before static, the parameter list read as Parameters51 and the opening brace on the same or a later line
    // (SelfBodySelfTest59). Stated assumptions kept: the method is static void, block-bodied (not =>), declared at the start
    // of its line (no attribute on that line), and the first such declaration is taken. P10-101: a void-only wrapper of
    // SelfBody99, the one body reader (pinned by Readers101 in PlaceholderWiring101).
    static string SelfBody57(string source, string declaration) => SelfBody99(source, declaration, "void");

    // P10-57: the self-reading pins share SelfSource57: each of their bodies calls it and none reads a file itself, and this
    // file's path is built once (in SelfSource57). RevitCommandDeadlineTests.cs reads this file on its own (other owner).
    // P10-85: the reader list holds every PlaceholderWiring method (it stopped at PlaceholderWiring79 before), pinned by
    // ReaderListProblem85 in PlaceholderWiring85. P10-87: every SelfSource57 caller, not only the PlaceholderWiring
    // methods, must be in the list (ReaderListProblem87 in PlaceholderWiring87).
    static void WiringComments57(string root, Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-57 shared self reader: " + what;
        if (SelfSource57(root, Check, Label("WiringComments57")) is not { } source) return;
        var readers = new[] { "RestoreWiring47", "LockVerbsSelfTest51", "WiringComments55", "WiringComments57",
            "PlaceholderWiring71", "PlaceholderWiring77", "PlaceholderWiring79",
            "PlaceholderWiring81", "PlaceholderWiring83", "PlaceholderWiring85", "PlaceholderWiring87",
            "PlaceholderWiring89", "PlaceholderWiring91", "PlaceholderWiring93",
            "PlaceholderWiring95", "PlaceholderWiring97", "PlaceholderWiring99", "PlaceholderWiring101",
            "PlaceholderWiring103", "PlaceholderWiring105", "PlaceholderWiring107", "PlaceholderWiring109",
            "PlaceholderWiring111", "PlaceholderWiring113", "PlaceholderWiring115", "PlaceholderWiring117",
            "PlaceholderWiring119", "PlaceholderWiring121", "PlaceholderWiring123", "PlaceholderWiring125" };
        var own = readers.Where(reader => SelfBody57(source, reader) is var body && (body.Length == 0 || !body.Contains("SelfSource57(root, Check", StringComparison.Ordinal)
            || body.Contains("File.Read" + "AllText(", StringComparison.Ordinal))).ToArray();
        Check(own.Length == 0, Label("RestoreWiring47, LockVerbsSelfTest51, WiringComments55, WiringComments57, "
            + "PlaceholderWiring71, PlaceholderWiring77, PlaceholderWiring79, PlaceholderWiring81, PlaceholderWiring83, "
            + "PlaceholderWiring85, PlaceholderWiring87, PlaceholderWiring89, PlaceholderWiring91, PlaceholderWiring93 and "
            + "PlaceholderWiring95, PlaceholderWiring97, PlaceholderWiring99 and PlaceholderWiring101 and "
            + "PlaceholderWiring103 and PlaceholderWiring105 and PlaceholderWiring107 and PlaceholderWiring109 and "
            + "PlaceholderWiring111 and PlaceholderWiring113 and PlaceholderWiring115 and PlaceholderWiring117 and "
            + "PlaceholderWiring119 and PlaceholderWiring121 and PlaceholderWiring123 and PlaceholderWiring125 read "
            + "this file through "
            + "SelfSource57 only"),
            string.Join(", ", own));
        var path = "\"tests\", \"cli\", \"Deleted" + "CwdPathTests.cs\"";
        var built = System.Text.RegularExpressions.Regex.Matches(source, System.Text.RegularExpressions.Regex.Escape(path)).Count;
        Check(built == 1, Label("this file's path is built once (in SelfSource57)"), built.ToString(CultureInfo.InvariantCulture));
    }

    // P10-55: this file's wiring and comments: P10_41 calls LockVerbsSelfTest51 beside the other P10_41 self-tests (not from
    // inside RestoreWiring47), and the BlockEnd45 and CodeEnd47 header comments state the P10-51, P10-53 and P10-55 brace
    // rules. Each header comment is the run of // lines right above the
    // declaration. P10-57: read through SelfSource57 and SelfBody57.
    static void WiringComments55(string root, Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-55 wiring and comments: " + what;
        if (SelfSource57(root, Check, Label("WiringComments55")) is not { } source) return;
        var p41 = SelfBody57(source, "P10_41");
        var restore = SelfBody57(source, "RestoreWiring47");
        Check(p41.Contains("RestoreWiring47(root, Check);", StringComparison.Ordinal) && p41.Contains("LockVerbsSelfTest51(root, Check);", StringComparison.Ordinal)
            && restore.Length > 0 && !restore.Contains("LockVerbsSelfTest51(", StringComparison.Ordinal),
            Label("P10_41 calls LockVerbsSelfTest51 beside RestoreWiring47 and the other P10_41 self-tests"), p41.Length == 0 ? "P10_41 body not found" : restore.Length == 0 ? "RestoreWiring47 body not found" : p41);
        foreach (var declaration in new[] { "BlockEnd45", "CodeEnd47" })
        {
            var header = Header55(source, "static int " + declaration + "(");
            Check(header.Contains("P10-51", StringComparison.Ordinal) && header.Contains("twice the dollars", StringComparison.Ordinal)
                && header.Contains("P10-53", StringComparison.Ordinal) && header.Contains("content closing brace run", StringComparison.Ordinal)
                && header.Contains("P10-55", StringComparison.Ordinal) && header.Contains("lone closing brace", StringComparison.Ordinal),
                Label("the " + declaration + " header comment states the P10-51 hole brace run, the P10-53 raw content closing brace run and the P10-55 lone closing brace rules"),
                header.Length == 0 ? "header comment not found" : header);
        }
    }

    // P10-55: the header comment of a class-level declaration (the run of // lines right above the line
    // "    <declaration>"), their text joined by spaces, or "" when the declaration is not found. P10-79: shared by
    // WiringComments55 and PlaceholderWiring77 (the one header comment reader in this file).
    static string Header55(string source, string declaration) => Header55(source, declaration, out _);

    // P10-97: Header55 that also gives where the header starts: the index of the line break before its first line (that
    // before the declaration line when there is no header comment), or -1 when the declaration is not found. Window95
    // reads the LockVerbsUnsearchable41 header through it, so the one header comment loop is this one.
    // P10-113: the declaration's own occurrence is read: when the text occurs again later, an occurrence counts only
    // when it reads as code outside any method body (until P10-121, CodeEnd47 read the text before it with two closing
    // braces appended, which closed the class), so a copy inside an earlier multi-line literal is skipped (planted in
    // PlaceholderWiring113). Stated: the last occurrence is taken without that scan, so a lone copy inside a literal is
    // still read as a declaration.
    // P10-115: the lone-copy limit is pinned: a declaration copy inside a multi-line literal, found nowhere else, is read
    // as the declaration with the header comment above it (planted in PlaceholderWiring115).
    // P10-121: the occurrence scan reads through MemberLevel117 (depth-aware past the class end, from the line start).
    // Until P10-121 a copy inside a method body after the class end read as class level, and an occurrence right under
    // a // line read as not class level (the comment, cut at the line break, read as unclosed), so a later copy was
    // taken; both are planted in PlaceholderWiring121, with the same pair planted inside the class.
    static string Header55(string source, string declaration, out int headerAt)
    {
        var at = source.IndexOf("\n    " + declaration, StringComparison.Ordinal);
        while (at >= 0 && source.IndexOf("\n    " + declaration, at + 1, StringComparison.Ordinal) >= 0
            && !MemberLevel117(source, at + 1))
            at = source.IndexOf("\n    " + declaration, at + 1, StringComparison.Ordinal);
        headerAt = at;
        if (at < 0) return "";
        var lines = new List<string>();
        for (var end = at; end > 0;)
        {
            var start = source.LastIndexOf('\n', end - 1) + 1;
            var line = source[start..end].Trim();
            if (!line.StartsWith("//", StringComparison.Ordinal)) break;
            lines.Insert(0, line[2..].Trim());
            end = start - 1;
            headerAt = Math.Max(end, 0);
        }
        return string.Join(" ", lines);
    }

    // P10-49 self-tests: an interpolation hole's format clause ({x:...}, after a ':' outside parentheses, brackets and
    // braces) is text to the hole's closing brace, so '//', '/*' and a lone quote there are not code; a ':' inside
    // parentheses (a conditional) stays code. A $$ raw hole closed by fewer braces than dollars is reported unclosed.
    // The declaration reader skips parentheses inside string (regular, verbatim, raw) and char parameter defaults.
    static void ScopingSelfTest49(string skillLock, Action<bool, string, string> Check)
    {
        const string Declaration = "public static string? PathProblem(string? path, string name)";
        string Label(string what) => "P10-49 static pin scanner self-test: " + what;
        var blocks = new (string Name, string Text)[]
        {
            ("format clause holding //", "{ a = $\"{x://}\"; }"),
            ("format clause holding a quote char", "{ a = $\"{x:'}\"; }"),
            ("verbatim format clause holding /*", "{ a = $@\"{x:/*}\"; }"),
            ("alignment and format clause", "{ a = $\"{x,-5:'}\"; }"),
            ("$$ raw format clause holding a quote char", "{ a = $$" + Q3 + "{{x:'}}" + Q3 + "; }"),
            ("parenthesised conditional in a hole", "{ a = $\"{(b ? '}' : c)}\"; }"),
            ("conditional inside a call in a hole", "{ a = $\"{F(b ? \"}\" : c)}\"; }"),
        };
        var wrong = blocks.Where(block => BlockEnd45(block.Text, 0) != block.Text.Length - 1)
            .Select(block => block.Name + " (" + BlockEnd45(block.Text, 0).ToString(CultureInfo.InvariantCulture) + " of " + (block.Text.Length - 1).ToString(CultureInfo.InvariantCulture) + ")").ToArray();
        Check(wrong.Length == 0, Label("BlockEnd45 skips an interpolation hole's format clause as text"), string.Join(" | ", wrong));
        Check(BlockEnd45("{ a = $$" + Q3 + "{{x} }" + Q3 + "; }", 0) == -1 && BlockEnd45("{ a = $$" + Q3 + "{{x:F} }" + Q3 + "; }", 0) == -1,
            Label("BlockEnd45 reports a $$ raw hole closed by one brace as unclosed"), "");
        var declaration = "PathProblem(string a = \")\", char b = '(', string c = @\"(\"\"\", string d = \"\\\")\", string e = " + Q3 + " ) \" " + Q3 + ") {";
        Check(Declaration45.IsMatch(declaration) && !Declaration45.IsMatch("PathProblem(string a = \"(\" {"),
            Label("Declaration45 skips parentheses inside string and char parameter defaults"), declaration);
        var defaults = skillLock.Replace(Declaration, "public static string? PathProblem(string? path, string name = \")\")", StringComparison.Ordinal);
        Check(defaults != skillLock && FilterProblem41(defaults) is null,
            Label("the reader accepts a PathProblem declaration whose string default holds a parenthesis"), FilterProblem41(defaults) ?? (defaults == skillLock ? "not planted" : ""));
    }

    // P10-51 self-tests: brace runs at a raw interpolated literal's holes follow C#: of an opening run of k >= n braces
    // (n dollars) the last n open the hole and the first k - n are text, so k must be below 2n; of the closing run the
    // first n close the hole and the rest are text, so it must also be below 2n. A longer run is reported unclosed.
    static void ScopingSelfTest51(Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-51 static pin scanner self-test: " + what;
        var accepted = new (string Name, string Text)[]
        {
            ("$$ hole with one text brace on each side", "{ a = $$" + Q3 + "{{{x}}}" + Q3 + "; }"),
            ("$$ point with text braces around two holes", "{ a = $$" + Q3 + "The point {{{X}}, {{Y}}} is" + Q3 + "; }"),
            ("$$$ hole with two text braces after it", "{ a = $$$" + Q3 + "{{{x}}}}}" + Q3 + "; }"),
        };
        var wrong = accepted.Where(block => BlockEnd45(block.Text, 0) != block.Text.Length - 1)
            .Select(block => block.Name + " (" + BlockEnd45(block.Text, 0).ToString(CultureInfo.InvariantCulture) + " of " + (block.Text.Length - 1).ToString(CultureInfo.InvariantCulture) + ")").ToArray();
        Check(wrong.Length == 0, Label("BlockEnd45 accepts text braces beside a raw hole up to one fewer than the dollars"), string.Join(" | ", wrong));
        var refused = new (string Name, string Text)[]
        {
            ("$$ hole closed by four braces", "{ a = $$" + Q3 + "{{x}}}}" + Q3 + "; }"),
            ("$$ hole opened by four braces", "{ a = $$" + Q3 + "{{{{x}}" + Q3 + "; }"),
            ("$ raw hole closed by two braces", "{ a = $" + Q3 + "{x}}" + Q3 + "; }"),
            ("$$ format clause hole closed by four braces", "{ a = $$" + Q3 + "{{x:F}}}}" + Q3 + "; }"),
        };
        var taken = refused.Where(block => BlockEnd45(block.Text, 0) != -1).Select(block => block.Name).ToArray();
        Check(taken.Length == 0, Label("BlockEnd45 reports a raw hole whose opening or closing brace run reaches twice the dollars as unclosed"), string.Join(" | ", taken));
    }

    // P10-53 self-tests: a raw interpolated literal's content (outside holes) may hold a closing brace run only shorter
    // than the dollars (C# CS9007: too many closing braces as content); a closing run right after a hole is the hole's
    // run (ScopingSelfTest51). A content run of as many braces as dollars or more is reported unclosed.
    static void ScopingSelfTest53(Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-53 static pin scanner self-test: " + what;
        var accepted = new (string Name, string Text)[]
        {
            ("$$ content with single closing braces around a hole", "{ a = $$" + Q3 + " } {{x}} } " + Q3 + "; }"),
            ("$$$ content with a two-brace closing run", "{ a = $$$" + Q3 + " }} " + Q3 + "; }"),
        };
        var wrong = accepted.Where(block => BlockEnd45(block.Text, 0) != block.Text.Length - 1)
            .Select(block => block.Name + " (" + BlockEnd45(block.Text, 0).ToString(CultureInfo.InvariantCulture) + " of " + (block.Text.Length - 1).ToString(CultureInfo.InvariantCulture) + ")").ToArray();
        Check(wrong.Length == 0, Label("BlockEnd45 accepts a raw content closing brace run shorter than the dollars"), string.Join(" | ", wrong));
        var refused = new (string Name, string Text)[]
        {
            ("$$ content closing run of two", "{ a = $$" + Q3 + " }} " + Q3 + "; }"),
            ("$ raw content closing brace", "{ a = $" + Q3 + " } " + Q3 + "; }"),
            ("$$ content closing run of two after a hole and a space", "{ a = $$" + Q3 + "{{x}} }} " + Q3 + "; }"),
            ("$$$ content closing run of three", "{ a = $$$" + Q3 + " }}} " + Q3 + "; }"),
        };
        var taken = refused.Where(block => BlockEnd45(block.Text, 0) != -1).Select(block => block.Name).ToArray();
        Check(taken.Length == 0, Label("BlockEnd45 reports a raw content closing brace run of as many braces as dollars or more (not right after a hole) as unclosed"), string.Join(" | ", taken));
    }

    // P10-45: the "inside PathProblem" check is brace scoping, not indentation. Mutants of the SkillLockTool source:
    // a nested block inside PathProblem whose closing brace sits at four spaces (accepted), braces inside string, char and
    // comment text before the try (accepted), and a PathProblem whose body closes before the try, the try sitting in the
    // next method (refused, whatever the indentation). Plus the scanner itself on a small text.
    static void ScopingSelfTest45(string skillLock, Action<bool, string, string> Check)
    {
        const string Try = "try { Path.GetFullPath(path); }";
        const string Declaration = "public static string? PathProblem(string? path, string name)";
        string Label(string what) => "P10-45 static pin brace scoping self-test: " + what;
        var nested = skillLock.Replace(Try, "if (path.Length > 0)\n    {\n    }\n        " + Try, StringComparison.Ordinal);
        Check(nested != skillLock && FilterProblem41(nested) is null,
            Label("the reader accepts a nested block inside PathProblem closing at four spaces before the try"), FilterProblem41(nested) ?? (nested == skillLock ? "not planted" : ""));
        var texts = skillLock.Replace(Try, "_ = \"}\" + '}' + @\"}\"\"}\" + $\"{{}}\"; /* } */\n        // }\n        " + Try, StringComparison.Ordinal);
        Check(texts != skillLock && FilterProblem41(texts) is null,
            Label("the reader accepts braces in string, char and comment text inside PathProblem before the try"), FilterProblem41(texts) ?? (texts == skillLock ? "not planted" : ""));
        var outside = skillLock.Replace(Declaration, Declaration + " { return null; }\n\tstatic string? Other45(string? path, string name)", StringComparison.Ordinal);
        Check(outside != skillLock && FilterProblem41(outside) is { } why && why.Contains("not inside PathProblem", StringComparison.Ordinal),
            Label("the reader refuses a try in the method after PathProblem's closed body (tab indentation)"), FilterProblem41(outside) ?? (outside == skillLock ? "not planted" : "accepted"));
        const string Block = "{ a = \"}\"; b = '{'; c = @\"x\"\"}\"; /* } */ // }\n { } }";
        Check(BlockEnd45(Block, 0) == Block.Length - 1 && BlockEnd45("{ { }", 0) == -1 && BlockEnd45("x { }", 2) == 4,
            Label("BlockEnd45 skips braces in strings, chars and comments and reports an unclosed block"),
            BlockEnd45(Block, 0).ToString(CultureInfo.InvariantCulture) + " of " + (Block.Length - 1).ToString(CultureInfo.InvariantCulture));
    }

    // P10-45: index of the brace closing the block opened at source[open] == '{', or -1 when it is not closed. Braces in
    // // and /* */ comments, string literals (regular, $, @ and $@/@$ verbatim, "" escapes) and char literals are skipped.
    // P10-47: also C# 11 raw literals (three or more quotes, closed by the same count; $-prefixed raw literals whose holes
    // open with as many braces as dollars) and everything inside interpolation holes, which are scanned as code to their
    // closing brace (so strings, chars, comments and nested interpolated strings there are skipped too). P10-49: a hole's
    // format clause ({x:...}) is text to the hole's closing brace, and a $$ raw hole must close with as many braces as
    // dollars. Brace runs in literals (LiteralEnd47): P10-51: of a raw hole's opening or closing run, as many braces as
    // dollars open or close the hole and the rest are text, fewer than
    // the dollars, so a run reaching twice the dollars is unclosed.
    // P10-53: a raw content closing brace run (not the text rest of a hole's closing run) must be shorter than the dollars
    // (C# CS9007), else unclosed. P10-55: in non-raw interpolated
    // content a lone closing brace (not }}) is unclosed (CS8086).
    static int BlockEnd45(string source, int open) => open >= 0 && open < source.Length && source[open] == '{' ? CodeEnd47(source, open + 1) : -1;

    // P10-47: index of the first '}' at depth 0 from start (comments and literals skipped), or -1. P10-49: in an
    // interpolation hole a ':' outside parentheses, brackets and braces opens the format clause, which is text to the first
    // '}' (C# reads a top-level ':' in a hole as the format clause; a conditional there must be parenthesised).
    // Literals met here are read by LiteralEnd47, which calls back for each hole (hole: true): P10-51: a raw hole closes
    // with as many braces as dollars, the rest of the run text, so a run reaching twice the dollars is unclosed (-1);
    // P10-53: a raw content closing brace run must be shorter than the dollars (CS9007); P10-55: a lone closing brace (not
    // }}) in non-raw interpolated content is unclosed (CS8086). P10-57: a non-raw hole's format clause ends at its first
    // closing brace (as C# reads it, measured), so the braces right after it are content under the P10-55 rule. P10-59: the
    // format clause is read by FormatEnd59 with the literal's kind (verbatim, raw), so a quote or backslash there follows
    // C#. P10-61: the first ':' of a '::' (global::) opens the
    // format clause too, as C# reads it (measured, ScopingSelfTest61).
    static int CodeEnd47(string source, int start, bool hole = false, bool verbatim = false, bool raw = false)
    {
        var depth = 0;
        var parens = 0;
        for (var i = start; i < source.Length; i++)
        {
            var c = source[i];
            var next = i + 1 < source.Length ? source[i + 1] : '\0';
            if (c == '/' && next == '/')
            {
                var end = source.IndexOf('\n', i);
                if (end < 0) return -1;
                i = end;
            }
            else if (c == '/' && next == '*')
            {
                var end = source.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (end < 0) return -1;
                i = end + 1;
            }
            else if (c == '\'')
            {
                for (i++; i < source.Length && source[i] != '\''; i++) if (source[i] == '\\') i++;
                if (i >= source.Length) return -1;
            }
            else if (c == '"' || c == '$' || c == '@')
            {
                var quote = i;
                while (quote < source.Length && (source[quote] == '$' || source[quote] == '@')) quote++;
                if (quote >= source.Length || source[quote] != '"') { i = quote - 1; continue; }
                var prefix = source[i..quote];
                var end = LiteralEnd47(source, quote, prefix.Count(ch => ch == '$'), prefix.Contains('@', StringComparison.Ordinal));
                if (end < 0) return -1;
                i = end;
            }
            // P10-51: parentheses and brackets are counted only inside holes, where they guard the format clause ':'.
            else if (hole && (c == '(' || c == '[')) parens++;
            else if (hole && (c == ')' || c == ']') && parens > 0) parens--;
            else if (hole && c == ':' && depth == 0 && parens == 0) return FormatEnd59(source, i + 1, verbatim, raw);
            else if (c == '{') depth++;
            else if (c == '}' && depth-- == 0) return i;
        }
        return -1;
    }

    // P10-59: index of the closing brace ending the format clause that starts at source[start], or -1 (C#, measured by the
    // ScopingSelfTest59 probes): the clause ends at its first closing brace. In a regular (non-verbatim, non-raw) literal a
    // backslash escapes the next character (\" is a quote in the format); in a verbatim one "" is a quote; in either a lone
    // quote ends the literal inside the hole, so the hole is unclosed (-1). P10-59 stated limit, lifted by P10-61: a raw
    // clause was read to its first closing brace without a quote check. P10-61: a quote in a raw clause ends the hole
    // there (C# CS8076, measured by the build in CI run 46467918559), so the hole is unclosed (-1).
    static int FormatEnd59(string source, int start, bool verbatim, bool raw)
    {
        if (raw)
        {
            for (var i = start; i < source.Length; i++)
            {
                if (source[i] == '}') return i;
                if (source[i] == '"') return -1;
            }
            return -1;
        }
        for (var i = start; i < source.Length; i++)
        {
            var c = source[i];
            if (c == '\\' && !verbatim) i++;
            else if (c == '"')
            {
                if (!verbatim || i + 1 >= source.Length || source[i + 1] != '"') return -1;
                i++;
            }
            else if (c == '}') return i;
        }
        return -1;
    }

    // P10-47: index of the last character of the string literal whose first quote is source[quote], or -1 when unclosed.
    static int LiteralEnd47(string source, int quote, int dollars, bool verbatim)
    {
        int Run(int at, char ch) { var n = 0; while (at + n < source.Length && source[at + n] == ch) n++; return n; }
        var quotes = Run(quote, '"');
        if (quotes >= 3 && !verbatim)
        {
            for (var i = quote + quotes; i < source.Length; i++)
            {
                if (source[i] == '"')
                {
                    var run = Run(i, '"');
                    if (run >= quotes) return i + quotes - 1;
                    i += run - 1;
                }
                else if (dollars > 0 && source[i] == '{')
                {
                    var run = Run(i, '{');
                    if (run < dollars) { i += run - 1; continue; }
                    // P10-51: of a brace run at a hole, n (the dollars) open
                    // or close it and the rest, fewer than n, are text.
                    if (run >= 2 * dollars) return -1;
                    var close = CodeEnd47(source, i + run, hole: true, raw: true);
                    if (close < 0 || Run(close, '}') < dollars || Run(close, '}') >= 2 * dollars) return -1;
                    i = close + dollars - 1;
                }
                // P10-53: a content closing brace run (the text rest of a hole's closing run, read above, is shorter) must
                // be shorter than the dollars (C# CS9007), else the literal is reported unclosed.
                else if (dollars > 0 && source[i] == '}')
                {
                    var run = Run(i, '}');
                    if (run >= dollars) return -1;
                    i += run - 1;
                }
            }
            return -1;
        }
        for (var i = quote + 1; i < source.Length; i++)
        {
            var c = source[i];
            if (c == '\\' && !verbatim) { i++; continue; }
            if (c == '"')
            {
                if (verbatim && i + 1 < source.Length && source[i + 1] == '"') { i++; continue; }
                return i;
            }
            if (dollars > 0 && c == '{')
            {
                if (i + 1 < source.Length && source[i + 1] == '{') { i++; continue; }
                var close = CodeEnd47(source, i + 1, hole: true, verbatim: verbatim);
                if (close < 0) return -1;
                i = close;
            }
            // P10-55: in non-raw interpolated content a closing brace must be doubled (}} is an escaped brace); a lone
            // closing brace is refused by C# (CS8086), so the literal is reported unclosed.
            else if (dollars > 0 && c == '}')
            {
                if (i + 1 < source.Length && source[i + 1] == '}') { i++; continue; }
                return -1;
            }
        }
        return -1;
    }

    // P10-47 self-tests of the scanner and the declaration reader. BlockEnd45 on small texts (each a block whose last
    // character is its closing brace): C# 11 raw literals (three and four quotes, multi-line, a lone brace inside) and
    // $/$$ raw interpolated literals, and strings, chars and comments inside the holes of $, $@ and raw interpolated
    // strings. Then the SkillLockTool source with a raw literal and an interpolation hole holding "}" inside PathProblem
    // before the try (accepted), and with a parameter default containing calls in the PathProblem declaration (accepted).
    static void ScopingSelfTest47(string skillLock, Action<bool, string, string> Check)
    {
        const string Try = "try { Path.GetFullPath(path); }";
        const string Declaration = "public static string? PathProblem(string? path, string name)";
        string Label(string what) => "P10-47 static pin scanner self-test: " + what;
        var blocks = new (string Name, string Text)[]
        {
            ("raw literal with a closing brace", "{ a = " + Q3 + " } \" \"\" " + Q3 + "; }"),
            ("raw literal with an opening brace", "{ a = " + Q3 + " { " + Q3 + "; }"),
            ("four-quote raw literal holding three quotes", "{ a = \"" + Q3 + " } " + Q3 + " }\"" + Q3 + "; }"),
            ("multi-line raw literal", "{\n    a = " + Q3 + "\n        } {\n        " + Q3 + ";\n}"),
            ("$ raw literal with a hole", "{ a = $" + Q3 + "x {F(\"}\")} y" + Q3 + "; }"),
            ("$$ raw literal with single braces as text and a hole", "{ a = $$" + Q3 + "{ {{F(\"}\")}} }" + Q3 + "; }"),
            ("string inside a $ hole", "{ a = $\"x{F(\"}\")}y\"; }"),
            ("char and comment inside a $ hole", "{ a = $\"{'}'}{F(/* } */ 1)}\"; }"),
            ("verbatim string inside a $@ hole", "{ a = $@\"x{F(@\"}\"\"\")}\"\"\"; }"),
            ("nested interpolated string inside a hole", "{ a = $\"{$\"{\"}\"}\"}\"; }"),
            ("escaped braces beside a hole", "{ a = $\"{{ {x} }}\"; }"),
        };
        var wrong = blocks.Where(block => BlockEnd45(block.Text, 0) != block.Text.Length - 1)
            .Select(block => block.Name + " (" + BlockEnd45(block.Text, 0).ToString(CultureInfo.InvariantCulture) + " of " + (block.Text.Length - 1).ToString(CultureInfo.InvariantCulture) + ")").ToArray();
        Check(wrong.Length == 0, Label("BlockEnd45 skips braces in raw literals and in strings, chars and comments inside interpolation holes"), string.Join(" | ", wrong));
        Check(BlockEnd45("{ a = " + Q3 + " } ", 0) == -1 && BlockEnd45("{ a = $\"{F(\"}\"", 0) == -1,
            Label("BlockEnd45 reports an unclosed raw literal and an unclosed hole as unclosed"), "");
        var raw = skillLock.Replace(Try, "_ = " + Q3 + " } " + Q3 + " + $\"{\"}\"}\";\n        " + Try, StringComparison.Ordinal);
        Check(raw != skillLock && FilterProblem41(raw) is null,
            Label("the reader accepts a raw literal and an interpolation hole holding \"}\" inside PathProblem before the try"), FilterProblem41(raw) ?? (raw == skillLock ? "not planted" : ""));
        var defaults = skillLock.Replace(Declaration, "public static string? PathProblem(string? path, string name = nameof(System.String))", StringComparison.Ordinal);
        Check(defaults != skillLock && FilterProblem41(defaults) is null,
            Label("the reader accepts a PathProblem declaration whose parameter default contains a call"), FilterProblem41(defaults) ?? (defaults == skillLock ? "not planted" : ""));
        Check(Declaration45.IsMatch("PathProblem(string a = F(G(1), H()), int b = 2) {") && !Declaration45.IsMatch("PathProblem(string a = F(1 {"),
            Label("Declaration45 takes nested balanced parentheses in the parameter list and refuses an unbalanced one"), "");
    }

    // P10-47: the lock-verb restore aggregation wiring, read from this file. Inside LockVerbsUnsearchable41's body (found by
    // Declaration-style balanced parentheses and BlockEnd45) the one RestoreProblems45 call must pass both calls' restore
    // problems, ("reference", reference.Restore) and ("locked", result.Restore), into restoreProblem, which the restore
    // check requires empty, with reference = Call(false) and result =
    // Call(true). Whitespace free. Null when wired, else why.
    // P10-51: the parameter list skips parentheses inside string and char defaults (Parameters51, as Declaration45).
    static readonly System.Text.RegularExpressions.Regex LockVerbs47 = new(@"\bstatic\s+void\s+LockVerbsUnsearchable41\s*\(" + Parameters51 + @"\s*\{", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    static string? RestoreWiringProblem47(string source)
    {
        // P10-111: the declarations are counted apart (LockVerbs47) and the body is cut through SelfBody57, so no cut of
        // its own is left here for Readers101 to exclude. P10-113: the declarations line is wrapped (pinned). P10-115:
        // every body line is at most 125 columns (pinned).
        var declarations = LockVerbs47.Matches(source).Count;
        if (declarations != 1)
            return "not exactly one LockVerbsUnsearchable41 declaration: "
                + declarations.ToString(CultureInfo.InvariantCulture);
        var cut = SelfBody57(source, "LockVerbsUnsearchable41");
        if (cut.Length == 0) return "LockVerbsUnsearchable41's body is not found or not closed";
        var body = System.Text.RegularExpressions.Regex.Replace(
            System.Text.RegularExpressions.Regex.Replace(cut, @"\s+", " "), @" ?([(),;=]) ?", "$1");
        var calls = System.Text.RegularExpressions.Regex.Matches(body, @"\bRestoreProblems45\(").Count;
        if (calls != 1)
            return "not exactly one RestoreProblems45 call in LockVerbsUnsearchable41: "
                + calls.ToString(CultureInfo.InvariantCulture);
        foreach (var wired in new[] { "var restoreProblem=RestoreProblems45((\"reference\",reference.Restore),"
            + "(\"locked\",result.Restore));", "restoreProblem.Length==0", "var reference=Call(false);",
            "var result=Call(true);" })
            if (!body.Contains(wired, StringComparison.Ordinal))
                return "LockVerbsUnsearchable41 lacks " + wired + " (whitespace free)";
        return null;
    }

    static void RestoreWiring47(string root, Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-47 lock verbs restore wiring: " + what;
        if (SelfSource57(root, Check, Label("RestoreWiring47")) is not { } source) return;
        Check(RestoreWiringProblem47(source) is null,
            Label("LockVerbsUnsearchable41 aggregates the reference and the locked call's restore problems into the restore check (pinned by the variable names reference, result and restoreProblem: a rename fails this pin)"),
            RestoreWiringProblem47(source) ?? "");
        const string Wired = "RestoreProblems45((\"reference\", reference.Restore), (\"locked\", result.Restore))";
        var mutants = new (string Name, string Text)[]
        {
            ("only the locked call's problems", "RestoreProblems45((\"locked\", result.Restore))"),
            ("the locked call's problems under both names", "RestoreProblems45((\"reference\", result.Restore), (\"locked\", result.Restore))"),
            ("only the reference call's problems", "RestoreProblems45((\"reference\", reference.Restore))"),
        };
        foreach (var (name, text) in mutants)
        {
            var mutant = source.Replace(Wired, text, StringComparison.Ordinal);
            Check(mutant != source && RestoreWiringProblem47(mutant) is not null, Label("a mutant passing " + name + " to RestoreProblems45 is refused"), mutant == source ? "not planted" : RestoreWiringProblem47(mutant) ?? "accepted");
        }
        var unused = source.Replace("restoreProblem.Length == 0", "true", StringComparison.Ordinal);
        Check(unused != source && RestoreWiringProblem47(unused) is not null, Label("a mutant whose restore check ignores the aggregate is refused"), unused == source ? "not planted" : RestoreWiringProblem47(unused) ?? "accepted");
    }

    // P10-51 self-tests (moved out of RestoreWiring47 by P10-53; since P10-55 called from P10_41 beside RestoreWiring47
    // and the other P10_41 self-tests, reading this file itself): the LockVerbs47 declaration reader skips parentheses
    // inside string and char parameter defaults (the name is split so this file's text holds no second declaration).
    static void LockVerbsSelfTest51(string root, Action<bool, string, string> Check)
    {
        if (SelfSource57(root, Check, "P10-51 lock verbs restore wiring (LockVerbsSelfTest51)") is not { } source) return;
        var declared = "LockVerbs" + "Unsearchable41(";
        var literals = "static void " + declared + "string a = \")\", char b = '(', string c = @\"(\"\"\", string d = \"\"\" ) \"\"\") {";
        Check(LockVerbs47.IsMatch(literals) && !LockVerbs47.IsMatch("static void " + declared + "string a = \"(\" {"),
            "P10-51 lock verbs restore wiring (LockVerbsSelfTest51): LockVerbs47 skips parentheses inside string and char parameter defaults", literals);
        var defaults = source.Replace("static void " + declared + "string root,", "static void " + declared + "string note = \")\", char open = '(', string root,", StringComparison.Ordinal);
        Check(defaults != source && RestoreWiringProblem47(defaults) is null,
            "P10-51 lock verbs restore wiring (LockVerbsSelfTest51): the pin accepts a LockVerbsUnsearchable41 declaration whose string and char defaults hold parentheses",
            defaults == source ? "not planted" : RestoreWiringProblem47(defaults) ?? "");
    }

    // P10-69 (this description is superseded by the P10-71 and P10-73 notes below): a board placeholder for a run id in a
    // contract paragraph, in any case and reworded, not only the exact
    // lower-case phrase P10-59..P10-67 refused: 'run id' (or 'run-id', 'run ids', any case) followed in the same sentence by
    // 'board', or 'on the board' / 'see the board' (one optional word before 'board', as 'the Baton board'). The contract
    // paragraphs are one line each. 'the board placeholder' (naming it, not standing in for a run id) is not refused.
    // P10-71: widened (PlaceholderSelfTest71): the run id may be followed by 'board' or 'tasks.md' within 80 characters on
    // the same line, across a period (a sentence break, or the dot of tasks.md), and 'on'/'see'/'in' with an optional 'the'
    // and one optional word before 'board' or 'tasks.md' is refused; 'board placeholder' stays accepted. Code spans
    // (`...`) are mentions and are removed before matching. Stated limits: a placeholder in a code span, one naming no run
    // id, board or tasks.md, and a run id more than 80 characters or a line break before 'board' are not refused.
    // P10-73: the code span exemption is limited (PlaceholderSelfTest73): code spans are removed only when the paragraph's
    // own green, its last 'green' word in any case, is followed by a numbered run id (OwnGreen73); in a still-pending
    // paragraph a placeholder in a code span is refused. Stated limit: a code span after that numbered green, or a 'green'
    // word inside a code span, still counts.
    // P10-75: stated limits pinned by PlaceholderSelfTest75: RunNumber73 accepts any number of 8 or more digits after the
    // last green (it is not tied to a run id cited elsewhere, so a made-up 'green 12345678' opens the exemption), and the
    // last 'green' word may be one inside a code span (a quoted
    // 'green 46860907222' in backticks after a pending green counts).
    static readonly System.Text.RegularExpressions.Regex Placeholder69 = new(@"\brun[\s_-]*ids?\b[^\n]{0,80}?\b(?:board|tasks\.md)\b(?!\s+placeholder)|\b(?:on|see|in)\s+(?:the\s+)?(?:\w+\s+)?(?:board|tasks\.md)\b(?!\s+placeholder)",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant | System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    static readonly System.Text.RegularExpressions.Regex CodeSpan71 = new("`[^`\n]*`", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    static readonly System.Text.RegularExpressions.Regex GreenWord73 = new(@"\bgreen\b", System.Text.RegularExpressions.RegexOptions.CultureInvariant | System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    static readonly System.Text.RegularExpressions.Regex RunNumber73 = new(@"\G\s+\d{8,}(?!\d)", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    // P10-73: true when the paragraph's last 'green' word (any case) is followed by a numbered run id.
    static bool OwnGreen73(string paragraph)
    {
        var words = GreenWord73.Matches(paragraph);
        if (words.Count == 0) return false;
        var last = words[words.Count - 1];
        return RunNumber73.IsMatch(paragraph, last.Index + last.Length);
    }

    static bool BoardPlaceholder69(string paragraph) => Placeholder69.IsMatch(OwnGreen73(paragraph) ? CodeSpan71.Replace(paragraph, " ") : paragraph);

    // P10-69 self-tests: BoardPlaceholder69 refuses the exact placeholder and reworded or re-cased forms (one of which the
    // P10-59..P10-67 exact-phrase check let through) and accepts a cited run id and the words 'the board placeholder'.
    static void PlaceholderSelfTest69(Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-69 board placeholder self-test: " + what;
        var refused = new[]
        {
            "green: run id on the board.",
            "green: Run ID on the board.",
            "green: RUN-ID ON THE BOARD",
            "green: run ids are on the Baton board.",
            "green: the run id is recorded on the board.",
            "green: see the board.",
            "green: on the board.",
        };
        var missed = refused.Where(text => !BoardPlaceholder69(text)).ToArray();
        Check(missed.Length == 0, Label("the exact, re-cased and reworded placeholders are refused"), string.Join(" | ", missed));
        const string Recased = "green: Run ID on the board.";
        Check(!Recased.Contains("run id on the board", StringComparison.Ordinal) && BoardPlaceholder69(Recased),
            Label("a re-cased placeholder the exact-phrase check let through is refused"), Recased);
        var accepted = new[]
        {
            "green 46746780189.",
            "The P10-65 paragraph cites its green 46644308920 instead of the board placeholder, and the section heading lists P10-67.",
            "red 46743104803 (the P10-67 contract checks and the heading check against the unedited section), green 46746780189 (pinned by the wording check since P10-69).",
        };
        var wrong = accepted.Where(BoardPlaceholder69).ToArray();
        Check(wrong.Length == 0, Label("a cited run id and 'the board placeholder' are accepted"), string.Join(" | ", wrong));
    }

    // P10-71 self-tests: BoardPlaceholder69 also refuses a placeholder split by a period ('run id' then 'board' in the next
    // sentence) or naming tasks.md ('run id in tasks.md board', 'see tasks.md'), and still accepts a cited run id and the
    // words 'the board placeholder'. Stated limits, pinned as accepted: a placeholder inside a code span (the contract
    // paragraphs quote the refused wordings in code spans), one naming neither a run id nor the board or tasks.md, and a
    // run id more than 80 characters or a line break before 'board'.
    static void PlaceholderSelfTest71(Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-71 board placeholder self-test: " + what;
        var refused = new[]
        {
            "green: run id in tasks.md board.",
            "green: run id in tasks.md.",
            "green: run id. On the board.",
            "green: run id pending. Board row P10-71.",
            "green: RUN ID. See tasks.md.",
            "green: see tasks.md.",
            "green: run id in the board placeholder row. Board.",
        };
        var missed = refused.Where(text => !BoardPlaceholder69(text)).ToArray();
        Check(missed.Length == 0, Label("a placeholder split by a period or naming tasks.md is refused"), string.Join(" | ", missed));
        var accepted = new[]
        {
            "green 46801059113 (pinned by the wording check since P10-71).",
            "The P10-69 paragraph cites its green 46801059113 instead of the board placeholder, and the section heading lists P10-71.",
            "The refusal reads `run id in tasks.md board` and `see tasks.md` as mentions in code spans; green 46860907222.",
            "red 46798733449 (the run id of the red run, which replaced the board placeholder), green 46801059113.",
        };
        var wrong = accepted.Where(BoardPlaceholder69).ToArray();
        Check(wrong.Length == 0, Label("a cited run id, 'the board placeholder' and code span mentions are accepted"), string.Join(" | ", wrong));
        var limits = new[]
        {
            "green: pending.",
            "green: run id " + new string('x', 90) + " board.",
            "green: run id\nboard.",
        };
        var refusedLimits = limits.Where(BoardPlaceholder69).ToArray();
        Check(refusedLimits.Length == 0, Label("stated limits: no run id/board/tasks.md word, a run id 80+ characters or a line before 'board' are not refused (P10-73 moved the pending code span case to PlaceholderSelfTest73)"), string.Join(" | ", refusedLimits));
    }

    // P10-73 self-tests: the code span exemption applies only to a paragraph whose own green (the last 'green' word, any
    // case) is followed by a numbered run id: a placeholder written in a code span in a still-pending paragraph (its last
    // green not numbered, or no green at all) is refused, even when the paragraph cites another paragraph's numbered green
    // earlier; code span mentions in a paragraph that cites its own numbered green stay accepted. Stated limit, pinned as
    // accepted: a code span after the paragraph's own numbered green is still a mention.
    static void PlaceholderSelfTest73(Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-73 board placeholder self-test: " + what;
        var refused = new[]
        {
            "green: `run id on the board`.",
            "Quotes `see tasks.md` as a mention; green: pending.",
            "The P10-71 paragraph cites green 46860907222; this one has green: `run id on the board`.",
            "Evidence: `run id on the board`.",
        };
        var missed = refused.Where(text => !BoardPlaceholder69(text)).ToArray();
        Check(missed.Length == 0, Label("a placeholder in a code span of a paragraph without its own numbered green is refused"), string.Join(" | ", missed));
        var accepted = new[]
        {
            "The refusal reads `run id on the board` and `see tasks.md` as mentions; green 46860907222.",
            "Quotes `run id. On the board.` (green 46801059113 cited), green 46860907222 (pinned by the wording check since P10-73).",
            "Mentions `see the board`; GREEN 46860907222.",
        };
        var wrong = accepted.Where(BoardPlaceholder69).ToArray();
        Check(wrong.Length == 0, Label("code span mentions in a paragraph citing its own numbered green are accepted"), string.Join(" | ", wrong));
        const string Limit = "green 46860907222, then `run id on the board`.";
        Check(!BoardPlaceholder69(Limit), Label("stated limit: a code span after the paragraph's own numbered green is a mention"), Limit);
    }

    // P10-75 self-tests: two stated limits of the code span exemption, pinned as accepted (a made-up numbered green opens
    // it, and a 'green' word inside a code span counts as the paragraph's last green), and Condition73 reading verbatim
    // (@ and $@ strings with doubled quotes, where a backslash is text) and raw (a run of three or more quotes) literals as
    // text, beside regular string and char literals.
    static void PlaceholderSelfTest75(Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-75 board placeholder self-test: " + what;
        const string Fake = "Mentions `run id on the board`; green 12345678.";
        Check(OwnGreen73(Fake) && !BoardPlaceholder69(Fake), Label("stated limit: RunNumber73 accepts any 8+ digit number, so a made-up green opens the code span exemption"), Fake);
        const string Seven = "Mentions `run id on the board`; green 1234567.";
        Check(!OwnGreen73(Seven) && BoardPlaceholder69(Seven), Label("a 7 digit number after the last green does not open the exemption"), Seven);
        const string Spanned = "green: `run id on the board`, quoting `green 46860907222`.";
        Check(OwnGreen73(Spanned) && !BoardPlaceholder69(Spanned), Label("stated limit: a green word inside a code span counts as the paragraph's last green"), Spanned);
        var conditions = new (string Name, string Arguments, string Condition)[]
        {
            ("verbatim with a trailing backslash", "p.Contains(@" + Q + "a\\" + Q + ", b) && x, label)", "p.Contains(@" + Q + "a\\" + Q + ", b) && x"),
            ("verbatim with doubled quotes", "p.Contains(@" + Q + "a" + Q + Q + ")" + Q + ", b) && x, label)", "p.Contains(@" + Q + "a" + Q + Q + ")" + Q + ", b) && x"),
            ("interpolated verbatim", "p.Contains($@" + Q + "a\\" + Q + ", b) && x, label)", "p.Contains($@" + Q + "a\\" + Q + ", b) && x"),
            ("raw holding a quote, comma and parenthesis", "p.Contains(" + Q3 + "a" + Q + ", b)" + Q3 + ", c) && x, label)", "p.Contains(" + Q3 + "a" + Q + ", b)" + Q3 + ", c) && x"),
            ("raw opened by four quotes", "p.Contains(" + Q3 + Q + "a" + Q3 + ", b)" + Q3 + Q + ", c) && x, label)", "p.Contains(" + Q3 + Q + "a" + Q3 + ", b)" + Q3 + Q + ", c) && x"),
            ("regular with an escaped quote", "p.Contains(" + Q + "a\\" + Q + ", b)" + Q + ", c) && x, label)", "p.Contains(" + Q + "a\\" + Q + ", b)" + Q + ", c) && x"),
            ("char literals", "p.IndexOf(',') > 0 && c == ')', label)", "p.IndexOf(',') > 0 && c == ')'"),
        };
        var wrong = conditions.Where(c => Condition73(c.Arguments) != c.Condition).Select(c => c.Name + ": " + Condition73(c.Arguments)).ToArray();
        Check(wrong.Length == 0, Label("Condition73 reads verbatim, raw, regular and char literals as text"), string.Join(" | ", wrong));
    }

    // P10-77: the quote character shared by the self-tests that build literals (one constant, not a local per self-test).
    const string Q = "\"";

    // P10-79: the raw quote run shared by the self-tests that build raw literals (one constant, not a local per self-test).
    const string Q3 = Q + Q + Q;

    // P10-77: what Condition73 returns for an argument list holding a string or char literal left unclosed at its end
    // (PlaceholderWiringProblem71 refuses a Check call whose condition is this marker).
    const string Unclosed77 = "\u0000unclosed literal";

    // P10-77 self-tests: Condition73 meeting a raw, verbatim, regular or char literal left unclosed returns Unclosed77
    // instead of the rest of the arguments, and the @$ order of an interpolated verbatim literal has its own case beside $@.
    static void PlaceholderSelfTest77(Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-77 board placeholder self-test: " + what;
        var unclosed = new (string Name, string Arguments)[]
        {
            ("raw", "p.Contains(" + Q3 + "a, b) && x, label)"),
            ("raw opened by four quotes, closed by three", "p.Contains(" + Q3 + Q + "a" + Q3 + ", b) && x, label)"),
            ("verbatim ending in doubled quotes", "p.Contains(@" + Q + "a\\" + Q + Q + ", b) && x, label)"),
            ("interpolated verbatim, @$ order", "p.Contains(@$" + Q + "a, b) && x, label)"),
            ("interpolated verbatim, $@ order", "p.Contains($@" + Q + "a, b) && x, label)"),
            ("regular ending in an escaped quote", "p.Contains(" + Q + "a\\" + Q + ", b) && x, label)"),
            ("char", "c == 'a, label)"),
        };
        var taken = unclosed.Where(c => Condition73(c.Arguments) != Unclosed77).Select(c => c.Name + ": " + Condition73(c.Arguments)).ToArray();
        Check(taken.Length == 0, Label("Condition73 returns Unclosed77 for a literal left unclosed instead of the rest of the arguments"), string.Join(" | ", taken));
        var orders = new (string Name, string Arguments, string Condition)[]
        {
            ("$@ order", "p.Contains($@" + Q + "a\\" + Q + ", b) && x, label)", "p.Contains($@" + Q + "a\\" + Q + ", b) && x"),
            ("@$ order", "p.Contains(@$" + Q + "a\\" + Q + ", b) && x, label)", "p.Contains(@$" + Q + "a\\" + Q + ", b) && x"),
        };
        var wrong = orders.Where(c => Condition73(c.Arguments) != c.Condition).Select(c => c.Name + ": " + Condition73(c.Arguments)).ToArray();
        Check(wrong.Length == 0, Label("Condition73 reads an interpolated verbatim literal in the $@ and in the @$ order (a backslash is text)"), string.Join(" | ", wrong));
    }

    // P10-79: an argument list read as Parameters51 from its opening parenthesis to its end (PlaceholderSelfTest79).
    static readonly System.Text.RegularExpressions.Regex Arguments79 = new(@"\A\(" + Parameters51 + @"\z", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    // P10-79 self-tests: Parameters51 reads an interpolated verbatim literal in the $@ and in the @$ order as verbatim (a
    // backslash is text, a quote ends it unless doubled), as Condition73 does: each argument list below is read whole by
    // Parameters51 (Arguments79), and Condition73 returns its first argument.
    static void PlaceholderSelfTest79(Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-79 Parameters51 self-test: " + what;
        var lists = new (string Name, string Arguments, string Condition)[]
        {
            ("$@ order, a backslash before the closing quote", "x == $@" + Q + "a\\" + Q + " && y == " + Q + ")" + Q + ", label)", "x == $@" + Q + "a\\" + Q + " && y == " + Q + ")" + Q),
            ("@$ order, a backslash before the closing quote", "x == @$" + Q + "a\\" + Q + " && y == " + Q + ")" + Q + ", label)", "x == @$" + Q + "a\\" + Q + " && y == " + Q + ")" + Q),
            ("$@ order holding a parenthesis and a backslash", "x == $@" + Q + "(\\" + Q + " && y, label)", "x == $@" + Q + "(\\" + Q + " && y"),
            ("@$ order holding a parenthesis and a backslash", "x == @$" + Q + "(\\" + Q + " && y, label)", "x == @$" + Q + "(\\" + Q + " && y"),
            ("@$ order with doubled quotes", "x == @$" + Q + "a" + Q + Q + ")" + Q + " && y, label)", "x == @$" + Q + "a" + Q + Q + ")" + Q + " && y"),
        };
        var wrong = lists.Where(c => !Arguments79.IsMatch("(" + c.Arguments) || Condition73(c.Arguments) != c.Condition)
            .Select(c => c.Name + ": Parameters51 " + (Arguments79.IsMatch("(" + c.Arguments) ? "reads it whole" : "does not read it whole") + ", Condition73 returns " + Condition73(c.Arguments)).ToArray();
        Check(wrong.Length == 0, Label("Parameters51 reads $@ and @$ literals as verbatim, agreeing with Condition73"), string.Join(" | ", wrong));
    }

    // P10-81 self-tests: Parameters51 reads a plain interpolated literal ($" with no @) as a regular one, as Condition73
    // does: the $ is a plain character, a backslash escapes, a quote not escaped ends it. Each argument list below is read
    // whole by Parameters51 (Arguments79) and Condition73 returns its first argument. Stated limit, pinned: a quote inside
    // an interpolation hole ends the literal for both readers ($"{F(")")}": Parameters51 does not read the list whole and
    // Condition73 stops at the hole's closing parenthesis); Contract47 uses no such literal.
    static void PlaceholderSelfTest81(Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-81 Parameters51 self-test: " + what;
        var lists = new (string Name, string Arguments, string Condition)[]
        {
            ("an escaped quote after a parenthesis", "x == $" + Q + "(\\" + Q + Q + " && y, label)", "x == $" + Q + "(\\" + Q + Q + " && y"),
            ("a hole, a comma and a parenthesis", "x == $" + Q + "{y}, )" + Q + " && z, label)", "x == $" + Q + "{y}, )" + Q + " && z"),
            ("an escaped backslash before the closing quote", "x == $" + Q + "a\\\\" + Q + " && y == " + Q + ")" + Q + ", label)", "x == $" + Q + "a\\\\" + Q + " && y == " + Q + ")" + Q),
        };
        var wrong = lists.Where(c => !Arguments79.IsMatch("(" + c.Arguments) || Condition73(c.Arguments) != c.Condition)
            .Select(c => c.Name + ": Parameters51 " + (Arguments79.IsMatch("(" + c.Arguments) ? "reads it whole" : "does not read it whole") + ", Condition73 returns " + Condition73(c.Arguments)).ToArray();
        Check(wrong.Length == 0, Label("Parameters51 reads a plain $\" literal as a regular one, agreeing with Condition73"), string.Join(" | ", wrong));
        var hole = "x == $" + Q + "{F(" + Q + ")" + Q + ")}" + Q + " && y, label)";
        Check(!Arguments79.IsMatch("(" + hole) && Condition73(hole) == "x == $" + Q + "{F(" + Q,
            Label("stated limit: a quote inside an interpolation hole ends the literal for Parameters51 and Condition73"),
            (Arguments79.IsMatch("(" + hole) ? "Parameters51 reads it whole" : "Parameters51 does not read it whole") + ", Condition73 returns " + Condition73(hole));
    }

    // P10-71: the placeholder refusals in Contract47 for the P10-57, P10-59, P10-61, P10-63, P10-65, P10-67 and P10-69
    // paragraphs call BoardPlaceholder69 (no exact-phrase Contains left). Null when they do, else what is wrong.
    // P10-73: extended to the P10-71 paragraph, and each refusal must sit in the condition (first argument) of its
    // matching Check call: the call whose label says 'the P10-NN paragraph cites' and whose condition also pins the
    // paragraph's green ('pNN.Contains("green '); every BoardPlaceholder69(pNN) in Contract47 must sit in such a condition.
    // Stated limit (lifted for verbatim and raw literals by P10-75): the condition reader skipped regular string
    // and char literals only.
    // P10-75: extended to the P10-73 paragraph. The refusal count is taken over the whole Contract47 body, so an extra copy
    // with the original kept is refused (planted in PlaceholderWiring71); a copy outside Contract47 is not counted.
    // Condition73 now reads verbatim and raw literals as text (PlaceholderSelfTest75). Stated limit: an interpolated
    // literal is read as a plain one, so a quote inside an interpolation hole is not handled (Contract47 uses none).
    // P10-77: extended to the P10-75 paragraph. The refusal count is over the Contract47 body, not the whole file (the
    // caller passes SelfBody57(source, "Contract47")), so a copy in P10_41 is not counted (planted in PlaceholderWiring77).
    // A Check call whose condition Condition73 reads as an unclosed literal (Unclosed77) is refused (planted in
    // PlaceholderWiring77; both plants sat in PlaceholderWiring71 until P10-79 moved them).
    // P10-79: extended to the P10-77 paragraph (planted in PlaceholderWiring79); the P10-77 plants moved to
    // PlaceholderWiring77, and the caller passing the Contract47 body is
    // pinned at its call site in PlaceholderWiring71 (CallerProblem79).
    // P10-81: extended to the P10-79 paragraph (planted in PlaceholderWiring81); each line from P10-75 on says where its
    // plants live, pinned by HeaderProblem81.
    // P10-83: extended to the P10-81 paragraph (planted in PlaceholderWiring83); each method these lines name must hold
    // that step's own plant label (HeaderProblem81), not a mere mention of the label text.
    // P10-85: extended to the P10-83 paragraph (planted in PlaceholderWiring85); HeaderProblem81 read the plant labels
    // only, not the plants themselves, until P10-87.
    // P10-87: extended to the P10-85 paragraph (planted in PlaceholderWiring87); HeaderProblem81 also wants the mutant
    // each line describes built in the method the line names (Built87).
    // P10-89: extended to the P10-87 paragraph (planted in PlaceholderWiring89); HeaderProblem81 also wants that mutant
    // to be the argument the method passes to PlaceholderWiringProblem71 (Passed89).
    // P10-91: extended to the P10-89 paragraph (planted in PlaceholderWiring91); Passed89 also reads the order of the
    // build and the call and follows plain reassignments.
    // P10-93: extended to the P10-91 paragraph (planted in PlaceholderWiring93).
    // P10-95: extended to the P10-93 paragraph (planted in PlaceholderWiring95).
    // P10-97: extended to the P10-95 paragraph (planted in PlaceholderWiring97).
    // P10-99: extended to the P10-97 paragraph (planted in PlaceholderWiring99).
    // P10-101: extended to the P10-99 paragraph (planted in PlaceholderWiring101).
    // P10-103: extended to the P10-101 paragraph (planted in PlaceholderWiring103).
    // P10-105: extended to the P10-103 paragraph (planted in PlaceholderWiring105).
    // P10-107: extended to the P10-105 paragraph (planted in PlaceholderWiring107).
    // P10-109: extended to the P10-107 paragraph (planted in PlaceholderWiring109).
    // P10-111: extended to the P10-109 paragraph (planted in PlaceholderWiring111).
    // P10-113: extended to the P10-111 paragraph (planted in PlaceholderWiring113).
    // P10-115: extended to the P10-113 paragraph (planted in PlaceholderWiring115).
    // P10-117: extended to the P10-115 paragraph (planted in PlaceholderWiring117).
    // P10-119: extended to the P10-117 paragraph (planted in PlaceholderWiring119).
    // P10-121: extended to the P10-119 paragraph (planted in PlaceholderWiring121).
    // P10-123: extended to the P10-121 paragraph (planted in PlaceholderWiring123).
    // P10-125: extended to the P10-123 paragraph (planted in PlaceholderWiring125).
    static string? PlaceholderWiringProblem71(string contract)
    {
        if (contract.Length == 0) return "Contract47 body not found";
        var paragraphs = new[] { "p57", "p59", "p61", "p63", "p65", "p67", "p69", "p71", "p73", "p75", "p77", "p79", "p81",
            "p83", "p85", "p87", "p89", "p91", "p93", "p95", "p97", "p99", "p101", "p103", "p105", "p107", "p109",
            "p111", "p113", "p115", "p117", "p119", "p121", "p123" };
        var missing = paragraphs.Where(p => !contract.Contains("!BoardPlaceholder69(" + p + ")", StringComparison.Ordinal)).ToArray();
        if (missing.Length > 0) return "no !BoardPlaceholder69 call for " + string.Join(", ", missing);
        var calls = CheckCall73.Matches(contract).Select(call => (Text: call.Value, Condition: Condition73(call.Value[(call.Value.IndexOf('(') + 1)..]))).ToArray();
        if (calls.Any(call => call.Condition == Unclosed77)) return "a Check call with an unclosed literal";
        int Count(string text, string what) => System.Text.RegularExpressions.Regex.Matches(text, System.Text.RegularExpressions.Regex.Escape(what)).Count;
        var misplaced = paragraphs.Where(p =>
        {
            var refusal = "BoardPlaceholder69(" + p + ")";
            var matching = calls.Where(call => call.Text.Contains("the P10-" + p[1..] + " paragraph cites", StringComparison.Ordinal)
                && call.Condition.Contains(p + ".Contains(\"green ", StringComparison.Ordinal)).ToArray();
            return !matching.Any(call => call.Condition.Contains("!" + refusal, StringComparison.Ordinal))
                || matching.Sum(call => Count(call.Condition, refusal)) != Count(contract, refusal);
        }).ToArray();
        if (misplaced.Length > 0) return "a refusal outside its matching Check call for " + string.Join(", ", misplaced);
        var exact = "Contains(\"run id on the " + "board\"";
        return contract.Contains(exact, StringComparison.Ordinal) ? "an exact-phrase placeholder Contains is left" : null;
    }

    // P10-73: a Check call in Contract47 (from 'Check(' through its closing parenthesis, read as Parameters51).
    static readonly System.Text.RegularExpressions.Regex CheckCall73 = new(@"(?<![\w.])Check\(" + Parameters51, System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    // P10-73: the first argument of a call's argument list (text after its '('): up to the first comma or closing
    // parenthesis outside parentheses and regular string or char literals. P10-75: also outside verbatim literals (a quote
    // after '@', '$@' or '@$': text to a quote not doubled, a backslash is text) and raw literals (three or more quotes:
    // text to the next run of as many quotes, as Parameters51). P10-77: a literal of any kind left unclosed at the end of
    // the arguments returns Unclosed77 instead of the rest of the arguments (PlaceholderSelfTest77).
    static string Condition73(string arguments)
    {
        var depth = 0;
        for (var i = 0; i < arguments.Length; i++)
        {
            var c = arguments[i];
            if (c == '"' && i > 0 && (arguments[i - 1] == '@' || (arguments[i - 1] == '$' && i > 1 && arguments[i - 2] == '@')))
            {
                for (i++; i < arguments.Length; i++)
                {
                    if (arguments[i] != '"') continue;
                    if (i + 1 < arguments.Length && arguments[i + 1] == '"') { i++; continue; }
                    break;
                }
                if (i >= arguments.Length) return Unclosed77;
                continue;
            }
            var run = 0;
            while (c == '"' && i + run < arguments.Length && arguments[i + run] == '"') run++;
            if (run >= 3)
            {
                var close = arguments.IndexOf(new string('"', run), i + run, StringComparison.Ordinal);
                if (close < 0) return Unclosed77;
                i = close + run - 1;
                continue;
            }
            if (c == '"' || c == '\'')
            {
                for (i++; i < arguments.Length && arguments[i] != c; i++) if (arguments[i] == '\\') i++;
                if (i >= arguments.Length) return Unclosed77;
                continue;
            }
            if (c == '(') depth++;
            else if (c == ')') { if (depth == 0) return arguments[..i]; depth--; }
            else if (c == ',' && depth == 0) return arguments[..i];
        }
        return arguments;
    }

    // P10-71: source pin over Contract47 (read through SelfSource57 and SelfBody57), with a planted exact-phrase mutant.
    // P10-73: also two planted misplaced copies (moved to a statement, moved into another paragraph's Check call).
    static void PlaceholderWiring71(string root, Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-71 placeholder wiring: " + what;
        if (SelfSource57(root, Check, Label("PlaceholderWiring71")) is not { } source) return;
        var contract = SelfBody57(source, "Contract47");
        Check(PlaceholderWiringProblem71(contract) is null, Label("the P10-57..P10-89 placeholder refusals in Contract47 call BoardPlaceholder69"), PlaceholderWiringProblem71(contract) ?? "");
        var mutant = contract.Replace("!BoardPlaceholder69(p63)", "!p63.Contains(\"run id on the " + "board\", StringComparison.Ordinal)", StringComparison.Ordinal);
        Check(mutant != contract && PlaceholderWiringProblem71(mutant) is not null, Label("a planted exact-phrase refusal for the P10-63 paragraph is refused"), mutant == contract ? "not planted" : "");
        var exactLeft = contract + " p57.Contains(\"run id on the " + "board\", StringComparison.Ordinal)";
        Check(PlaceholderWiringProblem71(exactLeft) is not null, Label("a leftover exact-phrase Contains beside the calls is refused"), "");
        // P10-73: each refusal sits in the condition of its matching Check call (the one whose label says the paragraph
        // cites its runs); a copy moved out to a statement, or into another paragraph's Check, is refused.
        var unhooked = contract.Replace(" && !BoardPlaceholder69(p63),", ",", StringComparison.Ordinal);
        var statement = unhooked.Replace("var p65 = Paragraph(", "_ = !BoardPlaceholder69(p63);\n        var p65 = Paragraph(", StringComparison.Ordinal);
        Check(unhooked != contract && statement != unhooked && PlaceholderWiringProblem71(statement) is not null,
            Label("P10-73: a P10-63 refusal moved out of its Check call into a statement is refused"), unhooked == contract || statement == unhooked ? "not planted" : "");
        var elsewhere = unhooked.Replace(" && !BoardPlaceholder69(p65),", " && !BoardPlaceholder69(p65) && !BoardPlaceholder69(p63),", StringComparison.Ordinal);
        Check(unhooked != contract && elsewhere != unhooked && PlaceholderWiringProblem71(elsewhere) is not null,
            Label("P10-73: a P10-63 refusal moved into the P10-65 paragraph's Check call is refused"), unhooked == contract || elsewhere == unhooked ? "not planted" : "");
        // P10-75: an extra copy of a refusal (the original kept in its matching Check call) is refused by the count of the
        // refusal over the whole Contract47 body, whether planted as a statement or in another paragraph's Check call.
        const string Misplaced = "a refusal outside its matching Check call for p63";
        var extraStatement = contract.Replace("var p65 = Paragraph(", "_ = !BoardPlaceholder69(p63);\n        var p65 = Paragraph(", StringComparison.Ordinal);
        Check(extraStatement != contract && PlaceholderWiringProblem71(extraStatement) == Misplaced,
            Label("P10-75: an extra P10-63 refusal in a statement, the original kept, is refused by the whole-body count"), extraStatement == contract ? "not planted" : PlaceholderWiringProblem71(extraStatement) ?? "accepted");
        var extraCall = contract.Replace(" && !BoardPlaceholder69(p65),", " && !BoardPlaceholder69(p65) && !BoardPlaceholder69(p63),", StringComparison.Ordinal);
        Check(extraCall != contract && PlaceholderWiringProblem71(extraCall) == Misplaced,
            Label("P10-75: an extra P10-63 refusal in the P10-65 paragraph's Check call, the original kept, is refused by the whole-body count"), extraCall == contract ? "not planted" : PlaceholderWiringProblem71(extraCall) ?? "accepted");
        // P10-75: a verbatim or raw literal holding a comma before the refusal in its matching condition is read as text,
        // so the refusal stays in the condition (planted; a regular-only reader would end the condition at that comma).
        var literals = new (string Name, string Text)[]
        {
            ("verbatim", "@" + Q + "\\" + Q + " != " + Q + "a, b" + Q),
            ("raw", Q3 + "a" + Q + ", b" + Q3 + " != " + Q + Q),
        };
        foreach (var (name, text) in literals)
        {
            var planted = contract.Replace(" && !BoardPlaceholder69(p63),", " && " + text + " && !BoardPlaceholder69(p63),", StringComparison.Ordinal);
            Check(planted != contract && PlaceholderWiringProblem71(planted) is null,
                Label("P10-75: a " + name + " literal holding a comma before the P10-63 refusal keeps it in its Check condition"), planted == contract ? "not planted" : PlaceholderWiringProblem71(planted) ?? "");
        }
    }

    // P10-77 pins (moved out of PlaceholderWiring71 by P10-79, under their own label prefix): a Check call holding an
    // unclosed literal is refused, the refusal count is over the Contract47 body, not the whole file, the
    // PlaceholderWiringProblem71 header comment states it (read through Header55), and the quote character is one constant.
    static void PlaceholderWiring77(string root, Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-77 placeholder wiring: " + what;
        if (SelfSource57(root, Check, Label("PlaceholderWiring77")) is not { } source) return;
        var contract = SelfBody57(source, "Contract47");
        // A Check call whose condition Condition73 reads as holding an unclosed literal is refused (Parameters51, which
        // bounds the call, reads both closed: a raw literal opened by four quotes and closed by three, and an @$ literal
        // that, unclosed as verbatim, it falls back to reading as a regular one ending in an escaped quote).
        var unclosedCalls = new (string Name, string Text)[]
        {
            ("raw", "\n        Check(" + Q3 + Q + "a" + Q3 + ");"),
            ("@$ verbatim", "\n        Check(@$" + Q + "a\\" + Q + Q + ");"),
        };
        foreach (var (name, text) in unclosedCalls)
        {
            var planted = contract + text;
            Check(PlaceholderWiringProblem71(planted) == "a Check call with an unclosed literal",
                Label("a Check call holding an unclosed " + name + " literal (as Condition73 reads it) is refused"), PlaceholderWiringProblem71(planted) ?? "accepted");
        }
        // The refusal count is over the Contract47 body, not the whole file: a copy planted in P10_41 leaves the Contract47
        // body and the result unchanged, though a whole-file count would see it.
        var p41 = SelfBody57(source, "P10_41");
        var copied = p41.Length == 0 ? source : source.Replace(p41, p41.Replace("Contract47(root, Check);", "Contract47(root, Check);\n        _ = !BoardPlaceholder69(p63);", StringComparison.Ordinal), StringComparison.Ordinal);
        int Count(string text) => System.Text.RegularExpressions.Regex.Matches(text, System.Text.RegularExpressions.Regex.Escape("BoardPlaceholder69(p63)")).Count;
        var copiedContract = SelfBody57(copied, "Contract47");
        Check(copied != source && Count(copied) == Count(source) + 1 && copiedContract == contract && PlaceholderWiringProblem71(copiedContract) is null,
            Label("a P10-63 refusal copied into P10_41 is not counted (the count is over the Contract47 body only)"), copied == source ? "not planted" : PlaceholderWiringProblem71(copiedContract) ?? "");
        // The comment right above PlaceholderWiringProblem71 states that the count is over the Contract47 body.
        var header = Header55(source, "static string? PlaceholderWiringProblem71(");
        Check(header.Contains("over the Contract47 body, not the whole file", StringComparison.Ordinal),
            Label("the PlaceholderWiringProblem71 header comment states the Contract47-body count"), header);
        // One shared quote constant at class level (the P10-75 self-tests each declared their own).
        var quotes = System.Text.RegularExpressions.Regex.Matches(source, System.Text.RegularExpressions.Regex.Escape("const string " + "Q = ")).Count;
        Check(quotes == 1 && source.Contains("\n    const string " + "Q = ", StringComparison.Ordinal),
            Label("the quote character is one shared constant at class level"), quotes.ToString(CultureInfo.InvariantCulture));
    }

    // P10-79: null when the PlaceholderWiring71 body passes the Contract47 body to PlaceholderWiringProblem71 at its call
    // site, else what is wrong.
    static string? CallerProblem79(string body)
    {
        if (body.Length == 0) return "PlaceholderWiring71 body not found";
        const string Assignment = "var contract = SelfBody57(source, \"Contract47\");";
        var assignments = System.Text.RegularExpressions.Regex.Matches(body, @"(?<![\w.])contract\s*=(?!=)").Count;
        if (assignments != 1 || !body.Contains(Assignment, StringComparison.Ordinal))
            return "contract is not assigned once, from the Contract47 body: " + assignments.ToString(CultureInfo.InvariantCulture) + " assignments";
        var calls = CheckCall73.Matches(body).Where(call => call.Value.Contains("placeholder refusals in Contract47 call BoardPlaceholder69", StringComparison.Ordinal)).ToArray();
        if (calls.Length != 1) return "not exactly one Check call labelled 'placeholder refusals in Contract47 call BoardPlaceholder69': " + calls.Length.ToString(CultureInfo.InvariantCulture);
        var condition = Condition73(calls[0].Value[(calls[0].Value.IndexOf('(') + 1)..]);
        if (condition != "PlaceholderWiringProblem71(contract) is null") return "the call's condition is " + condition;
        return body.IndexOf(Assignment, StringComparison.Ordinal) < calls[0].Index ? null : "contract is assigned after the call";
    }

    // P10-79: source pins over this file's placeholder wiring (read through SelfSource57 and SelfBody57): the real caller of
    // PlaceholderWiringProblem71 passes the Contract47 body (read at its call site in PlaceholderWiring71, three planted
    // mutants refused), the refusal list covers the P10-77 paragraph, the P10-77 pins sit in PlaceholderWiring77 under their
    // own label prefix, the raw quote run Q3 is one class-level
    // constant and the header comment reader is the shared Header55.
    static void PlaceholderWiring79(string root, Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-79 placeholder wiring: " + what;
        if (SelfSource57(root, Check, Label("PlaceholderWiring79")) is not { } source) return;
        var w71 = SelfBody57(source, "PlaceholderWiring71");
        Check(CallerProblem79(w71) is null, Label("the PlaceholderWiringProblem71 call in PlaceholderWiring71 passes the Contract47 body"), CallerProblem79(w71) ?? "");
        const string Assignment = "var contract = SelfBody57(source, \"Contract47\");";
        var mutants = new (string Name, string Text)[]
        {
            ("assigning the whole source to contract", w71.Replace(Assignment, "var contract = source;", StringComparison.Ordinal)),
            ("reassigning contract to the whole source before the call", w71.Replace(Assignment, Assignment + "\n        contract = source;", StringComparison.Ordinal)),
            ("passing the whole source to PlaceholderWiringProblem71", w71.Replace("Check(PlaceholderWiringProblem71(contract) is null", "Check(PlaceholderWiringProblem71(source) is null", StringComparison.Ordinal)),
        };
        foreach (var (name, text) in mutants)
            Check(text != w71 && CallerProblem79(text) is not null, Label("a caller " + name + " is refused"), text == w71 ? "not planted" : "accepted");
        var contract = SelfBody57(source, "Contract47");
        var unlisted = contract.Replace(" && !BoardPlaceholder69(p77),", ",", StringComparison.Ordinal);
        Check(unlisted != contract && PlaceholderWiringProblem71(unlisted) is not null,
            Label("PlaceholderWiringProblem71 covers the P10-77 paragraph: a Contract47 body without its refusal is refused"), unlisted == contract ? "not planted" : "accepted");
        var w77 = SelfBody57(source, "PlaceholderWiring77");
        var p41 = SelfBody57(source, "P10_41");
        var moved = new[] { "a Check call holding an unclosed ", "a P10-63 refusal copied into P10_41 is not counted", "the PlaceholderWiringProblem71 header comment states the Contract47-body count", "the quote character is one shared constant at class level" };
        var left = moved.Where(text => !w77.Contains(text, StringComparison.Ordinal) || w71.Contains(text, StringComparison.Ordinal)).ToArray();
        Check(w77.Contains("string Label(string what) => \"P10-77 placeholder wiring: \" + what;", StringComparison.Ordinal) && left.Length == 0
            && !w71.Contains("\"P10-77: ", StringComparison.Ordinal) && !w71.Contains("// P10-77", StringComparison.Ordinal) && p41.Contains("PlaceholderWiring77(root, Check);", StringComparison.Ordinal),
            Label("the P10-77 pins sit in PlaceholderWiring77 (label prefix 'P10-77 placeholder wiring: ', called from P10_41), none left in PlaceholderWiring71"),
            w77.Length == 0 ? "PlaceholderWiring77 body not found" : string.Join(" | ", left));
        var q3 = System.Text.RegularExpressions.Regex.Matches(source, System.Text.RegularExpressions.Regex.Escape("const string " + "Q3 = ")).Count;
        Check(q3 == 1 && source.Contains("\n    const string " + "Q3 = Q + Q + Q;", StringComparison.Ordinal),
            Label("the raw quote run Q3 is one shared constant at class level"), q3.ToString(CultureInfo.InvariantCulture));
        var loops = System.Text.RegularExpressions.Regex.Matches(source, System.Text.RegularExpressions.Regex.Escape("source.LastIndex" + "Of('\\n', end - 1)")).Count;
        var w55 = SelfBody57(source, "WiringComments55");
        Check(loops == 1 && w55.Contains("Header55(source, ", StringComparison.Ordinal) && w77.Contains("Header55(source, ", StringComparison.Ordinal),
            Label("the header comment reader is one shared Header55, called by WiringComments55 and PlaceholderWiring77"), loops.ToString(CultureInfo.InvariantCulture));
    }

    // P10-81: null when each P10-75..P10-81 line of the PlaceholderWiringProblem71 header comment says where its plants
    // live ('planted in <method>') and each method named holds them (a 'P10-NN: ' label or the 'P10-NN placeholder
    // wiring: ' label prefix), else what is wrong.
    // P10-83: extended to the P10-83 line, and the method named must hold that step's own plant label: its Label function
    // defining the 'P10-NN placeholder wiring: ' prefix, or a Label call whose text starts with 'P10-NN: '. A mere mention
    // of the label text (PlaceholderWiring79 checks that no P10-77 label is left in PlaceholderWiring71, so its body holds
    // that text) no longer counts.
    // P10-85: extended to the P10-85 line. Stated reach: the check is on the label only. A method named on a line passes
    // when it holds that step's Label function or a 'P10-NN: ' Label call; whether the plant the line describes (the
    // mutant it names) is built in that method is not read.
    // P10-87: extended to the P10-87 line, and that reach is lifted: the text before each '(planted in <method>' names
    // the mutant the line describes (Built87), and that method's code (its body without whole-line // comments) must
    // build it and call PlaceholderWiringProblem71; a label-only method (planted LabelOnly87) is refused, and a
    // description Built87 cannot read fails closed. Stated limit: the code is read as text (block comments and literals
    // are not stripped), and a plant is found by the construction it was written with.
    // P10-89: extended to the P10-89 line, and the mutant built must be the argument the method passes to
    // PlaceholderWiringProblem71 (Passed89): a method that builds it but passes the Contract47 body, or builds it into an
    // unrelated copy and passes an unchanged one, is refused (planted in PlaceholderWiring89).
    // P10-91: extended to the P10-91 line; Passed89 reads the order
    // and plain reassignments (planted in PlaceholderWiring91).
    // P10-93: extended to the P10-93 line.
    // P10-95: extended to the P10-95 line. One shared 'HeaderProblem81(source) is null' check is left (in
    // PlaceholderWiring81, pinned by SharedHeader95), so a step added here without its header line fails that one check;
    // the accepted plants compare with the source's own result instead of null, so they do not fail with it.
    // P10-97: extended to the P10-97 line; the refused misnamed, stale and borrowed header plants compare with the
    // source's own result too (they differ from it), not with null.
    // P10-99: extended to the P10-99 line; the steps read are HeaderSteps99, shared with the PlaceholderWiring97 count of
    // misnamed header plants.
    static string? HeaderProblem81(string source)
    {
        var header = Header55(source, "static string? PlaceholderWiringProblem71(");
        if (header.Length == 0) return "PlaceholderWiringProblem71 header comment not found";
        var marks = System.Text.RegularExpressions.Regex.Matches(header, @"\bP10-(\d+):").ToArray();
        var wrong = new List<string>();
        foreach (var step in HeaderSteps99)
        {
            var mark = marks.FirstOrDefault(m => m.Groups[1].Value == step);
            if (mark is null) { wrong.Add("no P10-" + step + " line"); continue; }
            var after = marks.FirstOrDefault(m => m.Index > mark.Index);
            var line = header[mark.Index..(after?.Index ?? header.Length)];
            var named = System.Text.RegularExpressions.Regex.Matches(line, @"\bplanted in (\w+)").ToArray();
            if (named.Length == 0) wrong.Add("the P10-" + step + " line does not say where its plants live");
            foreach (var planted in named)
            {
                var name = planted.Groups[1].Value;
                var body = SelfBody57(source, name);
                if (!body.Contains("Label(\"P10-" + step + ": ", StringComparison.Ordinal) && !body.Contains("string Label(string what) => \"P10-" + step + " placeholder wiring: \" + what;", StringComparison.Ordinal))
                    wrong.Add("the P10-" + step + " line names " + name + ", which holds no P10-" + step + " plant");
                var built = Built87(line[..planted.Index]);
                var code = string.Join("\n", body.Split('\n').Where(text => !text.TrimStart().StartsWith("//", StringComparison.Ordinal)));
                if (built is null) wrong.Add("the P10-" + step + " line describes a plant before 'planted in " + name + "' that Built87 cannot read");
                else if (!code.Contains("PlaceholderWiringProblem71(", StringComparison.Ordinal) || built.Any(construction => !code.Contains(construction, StringComparison.Ordinal)))
                    wrong.Add("the P10-" + step + " line names " + name + ", which does not build the mutant the line describes");
                else if (!Passed89(code, built))
                    wrong.Add("the P10-" + step + " line names " + name + ", which does not pass the mutant the line describes to PlaceholderWiringProblem71");
            }
        }
        return wrong.Count == 0 ? null : string.Join(" | ", wrong);
    }

    // P10-99: the PlaceholderWiringProblem71 header steps HeaderProblem81 reads (a line per step); each step from P10-83 on
    // has one refused misnamed header plant, so PlaceholderWiring97 counts those plants from this list.
    // P10-101: extended to the P10-101 line.
    // P10-103: extended to the P10-103 line.
    // P10-105: extended to the P10-105 line.
    // P10-107: extended to the P10-107 line.
    // P10-109: extended to the P10-109 line.
    // P10-111: extended to the P10-111 line.
    // P10-113: extended to the P10-113 line.
    // P10-115: extended to the P10-115 line.
    // P10-117: extended to the P10-117 line.
    // P10-119: extended to the P10-119 line.
    // P10-121: extended to the P10-121 line.
    // P10-123: extended to the P10-123 line.
    // P10-125: extended to the P10-125 line.
    static readonly string[] HeaderSteps99 =
        { "75", "77", "79", "81", "83", "85", "87", "89", "91", "93", "95", "97", "99", "101", "103", "105", "107",
          "109", "111", "113", "115", "117", "119", "121", "123", "125" };

    // P10-87: the code that builds the mutant a PlaceholderWiringProblem71 header line describes right before a
    // '(planted in <method>': a Contract47 body without the P10-NN refusal for 'extended to the P10-NN paragraph', the
    // P10-75 extra statement copy, the P10-77 copy in P10_41 and the P10-77 unclosed raw literal call; null for any other
    // description (HeaderProblem81 then fails closed).
    static string[]? Built87(string described)
    {
        var extended = System.Text.RegularExpressions.Regex.Match(described, @"extended to the P10-(\d+) paragraph \($");
        if (extended.Success) return new[] { "contract.Replace(" + Q + " && !BoardPlaceholder69(p" + extended.Groups[1].Value + ")," + Q + ", " + Q + "," + Q };
        if (described.EndsWith("so an extra copy with the original kept is refused (", StringComparison.Ordinal))
            return new[] { "contract.Replace(" + Q + "var p65 = Paragraph(" + Q + ", " + Q + "_ = !BoardPlaceholder69(p63);" };
        if (described.EndsWith("so a copy in P10_41 is not counted (", StringComparison.Ordinal))
            return new[] { "p41.Replace(" + Q + "Contract47(root, Check);" + Q + ", " + Q + "Contract47(root, Check);\\n        _ = !BoardPlaceholder69(p63);" + Q };
        if (described.EndsWith("reads as an unclosed literal (Unclosed77) is refused (", StringComparison.Ordinal))
            return new[] { "Check(" + Q + " + Q3 + Q + " + Q + "a" + Q + " + Q3 + " + Q + ");" + Q, "var planted = contract + text;" };
        return null;
    }

    // P10-89: true when code (a method body without whole-line // comments) passes the mutant Built87 names to
    // PlaceholderWiringProblem71: a 'var <name> =' statement (read to its first ';' at a line end) holding one of the
    // constructions marks <name> as the mutant, a later such statement naming a marked variable marks its own, and the
    // first argument (as Condition73 reads it) of a 'PlaceholderWiringProblem71(' call must be a marked name. History:
    // until P10-91 plain reassignments were not followed and the order of the statements and the call was not read; the
    // text-reading limit stays (stated below).
    // P10-91: read in order: an assignment ('var <name> =' or a plain '<name> =', read to its first ';' at a line end)
    // marks <name> when it holds a construction or its right side names a marked variable, and unmarks it otherwise; a
    // call sees only the assignments that end before it. A call placed before the build, or after a plain reassignment
    // that puts back an unchanged copy, is refused, and a build by plain reassignment is followed (planted in
    // PlaceholderWiring91). Stated limit: still read as text (an assignment or call inside a literal counts), and an
    // assignment ends at its first ';' at a line end, so a mutant built in a multi-line lambda after such a ';' is cut
    // there and not followed (fails closed, planted).
    // P10-93: the text-reading limit planted with a string literal holding 'unlisted = contract;' in PlaceholderWiring85
    // (PlaceholderWiring93): before the real build it is read and then built over (accepted); after the build it unmarks
    // the mutant (refused, fails closed).
    static bool Passed89(string code, string[] built)
    {
        var assignments = System.Text.RegularExpressions.Regex.Matches(code, @"(?<![\w.])(?:var\s+)?(\w+)\s*=(?![=>])(.*?);(?=\n)", System.Text.RegularExpressions.RegexOptions.Singleline)
            .Select(m => (Name: m.Groups[1].Value, Text: m.Value, Right: m.Groups[2].Value, End: m.Index + m.Length)).ToArray();
        return System.Text.RegularExpressions.Regex.Matches(code, @"(?<![\w.])PlaceholderWiringProblem71\(").Any(call =>
        {
            var marked = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (name, text, right, _) in assignments.Where(assignment => assignment.End <= call.Index))
            {
                if (built.Any(construction => text.Contains(construction, StringComparison.Ordinal))
                    || marked.Any(mark => System.Text.RegularExpressions.Regex.IsMatch(right, @"(?<![\w.])" + mark + @"(?!\w)")))
                    marked.Add(name);
                else
                    marked.Remove(name);
            }
            return marked.Contains(Condition73(code[(call.Index + call.Length)..]).Trim());
        });
    }

    // P10-81: null when no local copy of the raw quote run is left (the ScopingSelfTest47..61 'var q3' locals use the
    // class-level Q3), else what is wrong.
    static string? Q3Problem81(string source)
    {
        var copies = System.Text.RegularExpressions.Regex.Matches(source, @"\bq3\s*=\s*""").Count;
        if (copies > 0) return "local q3 copies: " + copies.ToString(CultureInfo.InvariantCulture);
        var local = new[] { "ScopingSelfTest49", "ScopingSelfTest51" }
            .Where(name => SelfBody57(source, name) is var body && (body.Length == 0 || System.Text.RegularExpressions.Regex.IsMatch(body, @"\bq3\b") || !body.Contains("Q3", StringComparison.Ordinal))).ToArray();
        return local.Length == 0 ? null : "not on the class-level Q3: " + string.Join(", ", local);
    }

    // P10-81: source pins over this file's placeholder wiring (read through SelfSource57 and SelfBody57): the refusal list
    // covers the P10-79 paragraph, the ScopingSelfTest q3 locals are gone (the class-level Q3 is used), and the
    // PlaceholderWiringProblem71 header comment says where each step's plants live; each with a planted mutant refused.
    static void PlaceholderWiring81(string root, Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-81 placeholder wiring: " + what;
        if (SelfSource57(root, Check, Label("PlaceholderWiring81")) is not { } source) return;
        var contract = SelfBody57(source, "Contract47");
        var unlisted = contract.Replace(" && !BoardPlaceholder69(p79),", ",", StringComparison.Ordinal);
        Check(unlisted != contract && PlaceholderWiringProblem71(unlisted) is not null,
            Label("PlaceholderWiringProblem71 covers the P10-79 paragraph: a Contract47 body without its refusal is refused"), unlisted == contract ? "not planted" : "accepted");
        Check(Q3Problem81(source) is null, Label("ScopingSelfTest49 and ScopingSelfTest51 use the class-level Q3 (no local q3 copy in the file)"), Q3Problem81(source) ?? "");
        var s49 = SelfBody57(source, "ScopingSelfTest49");
        var copy = "var q" + "3 = " + Q + "\\" + Q + "\\" + Q + "\\" + Q + Q + ";";
        var planted = s49.Length == 0 ? source : source.Replace(s49, s49.Replace("{\n", "{\n        " + copy + "\n", StringComparison.Ordinal), StringComparison.Ordinal);
        Check(planted != source && Q3Problem81(planted) is not null, Label("a planted local q3 copy in ScopingSelfTest49 is refused"), planted == source ? "not planted" : "accepted");
        // The one shared HeaderProblem81 check (P10-95: the copies in PlaceholderWiring87..PlaceholderWiring93 are gone).
        Check(HeaderProblem81(source) is null,
            Label("each PlaceholderWiringProblem71 header line names a method that builds its mutant and passes it on"),
            HeaderProblem81(source) ?? "");
        var stale = source.Replace("is not counted (planted in PlaceholderWiring" + "77)", "is not counted (planted in PlaceholderWiring" + "71)", StringComparison.Ordinal);
        Check(stale != source && HeaderProblem81(stale) != HeaderProblem81(source),
            Label("a header P10-77 line naming PlaceholderWiring71 for the P10_41 copy plant is refused"),
            stale == source ? "not planted" : "accepted");
        var p41 = SelfBody57(source, "P10_41");
        Check(p41.Contains("PlaceholderSelfTest81(Check);", StringComparison.Ordinal) && p41.Contains("PlaceholderWiring81(root, Check);", StringComparison.Ordinal),
            Label("PlaceholderSelfTest81 and PlaceholderWiring81 are called from P10_41"), p41.Length == 0 ? "P10_41 body not found" : "");
    }

    // P10-83: the four-quote run shared by the self-tests that build four-quote raw literals (ScopingSelfTest61 built a
    // local q4 copy before P10-83).
    const string Q4 = Q3 + Q;

    // P10-83: null when the four-quote run is the one class-level Q4 (Q3 + Q) and ScopingSelfTest61 uses it with no local
    // q4 copy, else what is wrong.
    static string? Q4Problem83(string source)
    {
        var declarations = System.Text.RegularExpressions.Regex.Matches(source, System.Text.RegularExpressions.Regex.Escape("const string " + "Q4 = ")).Count;
        if (declarations != 1 || !source.Contains("\n    const string " + "Q4 = Q3 + Q;", StringComparison.Ordinal))
            return "not one class-level Q4 = Q3 + Q: " + declarations.ToString(CultureInfo.InvariantCulture) + " declarations";
        var s61 = SelfBody57(source, "ScopingSelfTest61");
        if (s61.Length == 0) return "ScopingSelfTest61 body not found";
        return System.Text.RegularExpressions.Regex.IsMatch(s61, @"\bq4\b") || !s61.Contains("Q4", StringComparison.Ordinal) ? "ScopingSelfTest61 does not use the class-level Q4 (a local q4 is left)" : null;
    }

    // P10-83: a literal holding only a quote run (three or more quotes: a regular literal of escaped quotes, or a verbatim
    // one of doubled quotes) is a copy of Q3 or Q4 whatever the name of its variable (Q3Problem81 reads the name q3 only).
    // Stated limit: a run built another way (from Q, or new string with a count) is not such a literal and is not flagged.
    // P10-85: that limit is pinned in PlaceholderWiring85, and a $@-prefixed verbatim copy is flagged (its @ follows $, not
    // a word character, so the verbatim branch matches from the @).
    // P10-87: a multi-line raw literal holding only a quote run (an opening run of four or more quotes, a line of three or
    // more quotes, a closing run as long as the opening one, read on \n-normalised text) is flagged too, with or without
    // a $ prefix (planted in PlaceholderWiring87). Stated limit: a single-line raw literal cannot hold only quotes (its
    // content cannot start with a quote), and a raw run spread over several content lines is not flagged.
    static readonly System.Text.RegularExpressions.Regex QuoteRun83 = new(@"(?<![\\\w@])" + Q + @"(?:\\" + Q + "){3,}" + Q + "(?!" + Q + @")|(?<!\w)@\$?" + Q + "(?:" + Q + Q + "){3,}" + Q + "(?!" + Q + ")"
        + "|(?<!" + Q + ")(" + Q + @"{4,})[ \t]*\n[ \t]*" + Q + @"{3,}[ \t]*\n[ \t]*\1(?!" + Q + ")",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    // P10-83: null when the file holds no quote-run literal (QuoteRun83), else the copies found.
    static string? QuoteRunProblem83(string source)
    {
        var copies = QuoteRun83.Matches(source).Select(match => match.Value).ToArray();
        return copies.Length == 0 ? null : "quote-run literal copies: " + string.Join(", ", copies);
    }

    // P10-83: source pins over this file's placeholder wiring (read through SelfSource57 and SelfBody57): the refusal list
    // covers the P10-81 paragraph, the ScopingSelfTest61 q4 local is the class-level Q4, a quote-run literal copy is
    // flagged whatever its name (QuoteRunProblem83), and HeaderProblem81 wants each method a header line names to hold that
    // step's own plant label; each with a planted mutant refused.
    static void PlaceholderWiring83(string root, Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-83 placeholder wiring: " + what;
        if (SelfSource57(root, Check, Label("PlaceholderWiring83")) is not { } source) return;
        var contract = SelfBody57(source, "Contract47");
        var unlisted = contract.Replace(" && !BoardPlaceholder69(p81),", ",", StringComparison.Ordinal);
        Check(unlisted != contract && PlaceholderWiringProblem71(unlisted) is not null,
            Label("PlaceholderWiringProblem71 covers the P10-81 paragraph: a Contract47 body without its refusal is refused"), unlisted == contract ? "not planted" : "accepted");
        Check(Q4Problem83(source) is null, Label("ScopingSelfTest61 uses the class-level Q4 (one declaration, Q4 = Q3 + Q, no local q4)"), Q4Problem83(source) ?? "");
        var s61 = SelfBody57(source, "ScopingSelfTest61");
        var local = "var q" + "4 = " + Q + "\\" + Q + "\\" + Q + "\\" + Q + "\\" + Q + Q + ";";
        var planted = s61.Length == 0 ? source : source.Replace(s61, s61.Replace("{\n", "{\n        " + local + "\n", StringComparison.Ordinal), StringComparison.Ordinal);
        Check(planted != source && Q4Problem83(planted) is not null, Label("a planted local q4 copy in ScopingSelfTest61 is refused"), planted == source ? "not planted" : "accepted");
        Check(QuoteRunProblem83(source) is null, Label("no quote-run literal copy is left in the file (Q3 and Q4 are built from Q)"), QuoteRunProblem83(source) ?? "");
        var s49 = SelfBody57(source, "ScopingSelfTest49");
        var copies = new (string Name, string Text)[]
        {
            ("regular", "var raw = " + Q + "\\" + Q + "\\" + Q + "\\" + Q + Q + ";"),
            ("verbatim", "var raw = @" + Q + Q + Q + Q + Q + Q + Q + Q + ";"),
        };
        foreach (var (name, text) in copies)
        {
            var renamed = s49.Length == 0 ? source : source.Replace(s49, s49.Replace("{\n", "{\n        " + text + "\n", StringComparison.Ordinal), StringComparison.Ordinal);
            Check(renamed != source && Q3Problem81(renamed) is null && QuoteRunProblem83(renamed) is not null,
                Label("a planted renamed " + name + " quote-run copy in ScopingSelfTest49 (var raw, which the name-only Q3Problem81 misses) is flagged"),
                renamed == source ? "not planted" : "Q3Problem81 " + (Q3Problem81(renamed) ?? "accepts") + ", QuoteRunProblem83 " + (QuoteRunProblem83(renamed) ?? "accepts"));
        }
        var borrowed = source.Replace("is not counted (planted in PlaceholderWiring" + "77)", "is not counted (planted in PlaceholderWiring" + "79)", StringComparison.Ordinal);
        Check(borrowed != source && HeaderProblem81(borrowed) != HeaderProblem81(source),
            Label("a header P10-77 line naming PlaceholderWiring79 (it only mentions the P10-77 label text; its plants are P10-79's) is refused"), borrowed == source ? "not planted" : "accepted");
        var misnamed = source.Replace("extended to the P10-81 paragraph (planted in PlaceholderWiring" + "83)", "extended to the P10-81 paragraph (planted in PlaceholderWiring" + "81)", StringComparison.Ordinal);
        Check(misnamed != source && HeaderProblem81(misnamed) != HeaderProblem81(source),
            Label("the header P10-83 line is covered: naming PlaceholderWiring81 for the P10-81 coverage plant is refused"), misnamed == source ? "not planted" : "accepted");
        var p41 = SelfBody57(source, "P10_41");
        Check(p41.Contains("PlaceholderWiring83(root, Check);", StringComparison.Ordinal), Label("PlaceholderWiring83 is called from P10_41"), p41.Length == 0 ? "P10_41 body not found" : "");
    }

    // P10-85: null when every PlaceholderWiring method declared in this file is in the WiringComments57 reader list (the
    // list stopped at PlaceholderWiring79 until P10-85, though PlaceholderWiring81 and PlaceholderWiring83 read this file
    // through SelfSource57 too), else the methods left out.
    static string? ReaderListProblem85(string source)
    {
        var w57 = SelfBody57(source, "WiringComments57");
        var start = w57.IndexOf("var readers = new[] ", StringComparison.Ordinal);
        if (start < 0) return "WiringComments57 reader list not found";
        var list = w57[start..w57.IndexOf(';', start)];
        var declared = System.Text.RegularExpressions.Regex.Matches(source, @"(?m)^[ \t]*static\s+void\s+(PlaceholderWiring\d+)\(").Select(m => m.Groups[1].Value).ToArray();
        var missing = declared.Where(name => !list.Contains(Q + name + Q, StringComparison.Ordinal)).ToArray();
        return declared.Length == 0 ? "no PlaceholderWiring method found" : missing.Length == 0 ? null : "not in the WiringComments57 reader list: " + string.Join(", ", missing);
    }

    // P10-85: source pins over this file's placeholder wiring (read through SelfSource57 and SelfBody57): the refusal list
    // covers the P10-83 paragraph, the WiringComments57 reader list holds every PlaceholderWiring method, a $@-prefixed
    // verbatim quote-run copy is flagged by QuoteRunProblem83 (its @ follows $, not a word character), and a quote run
    // built from Q or new string(...) is not flagged (the P10-83 stated limit, pinned here); planted mutants refused.
    static void PlaceholderWiring85(string root, Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-85 placeholder wiring: " + what;
        if (SelfSource57(root, Check, Label("PlaceholderWiring85")) is not { } source) return;
        var contract = SelfBody57(source, "Contract47");
        var unlisted = contract.Replace(" && !BoardPlaceholder69(p83),", ",", StringComparison.Ordinal);
        Check(unlisted != contract && PlaceholderWiringProblem71(unlisted) is not null,
            Label("PlaceholderWiringProblem71 covers the P10-83 paragraph: a Contract47 body without its refusal is refused"), unlisted == contract ? "not planted" : "accepted");
        Check(ReaderListProblem85(source) is null, Label("the WiringComments57 reader list holds every PlaceholderWiring method (PlaceholderWiring81 and PlaceholderWiring83 included)"), ReaderListProblem85(source) ?? "");
        var dropped = source.Replace(", " + Q + "PlaceholderWiring83" + Q, "", StringComparison.Ordinal);
        Check(dropped != source && ReaderListProblem85(dropped) is not null, Label("a WiringComments57 reader list without PlaceholderWiring83 is refused"), dropped == source ? "not planted" : "accepted");
        var s49 = SelfBody57(source, "ScopingSelfTest49");
        string Plant(string text) => s49.Length == 0 ? source : source.Replace(s49, s49.Replace("{\n", "{\n        " + text + "\n", StringComparison.Ordinal), StringComparison.Ordinal);
        var prefixed = Plant("var raw = $@" + Q + Q + Q + Q + Q + Q + Q + Q + ";");
        Check(prefixed != source && Q3Problem81(prefixed) is null && QuoteRunProblem83(prefixed) is not null,
            Label("a planted $@-prefixed verbatim quote-run copy in ScopingSelfTest49 is flagged"), prefixed == source ? "not planted" : QuoteRunProblem83(prefixed) ?? "accepted");
        foreach (var text in new[] { "var raw = Q + Q + Q;", "var raw = Q3 + Q;", "var raw = new string('" + Q + "', 3);", "var raw = new string(Q[0], 4);" })
        {
            var built = Plant(text);
            Check(built != source && QuoteRunProblem83(built) is null,
                Label("stated limit: a quote run built from Q or new string(...) is not a quote-run literal and is not flagged (" + text + ")"), built == source ? "not planted" : QuoteRunProblem83(built) ?? "");
        }
        var misnamed = source.Replace("extended to the P10-83 paragraph (planted in PlaceholderWiring" + "85)", "extended to the P10-83 paragraph (planted in PlaceholderWiring" + "83)", StringComparison.Ordinal);
        Check(misnamed != source && HeaderProblem81(misnamed) != HeaderProblem81(source),
            Label("the header P10-85 line is covered: naming PlaceholderWiring83 for the P10-83 coverage plant is refused"), misnamed == source ? "not planted" : "accepted");
        var p41 = SelfBody57(source, "P10_41");
        Check(p41.Contains("PlaceholderWiring85(root, Check);", StringComparison.Ordinal), Label("PlaceholderWiring85 is called from P10_41"), p41.Length == 0 ? "P10_41 body not found" : "");
    }

    // P10-87: null when every method that calls SelfSource57 is in the WiringComments57 reader list, else the methods left
    // out (ReaderListProblem85 reads the PlaceholderWiring methods only). A caller is a 'static void' method declared at
    // the start of its line (as SelfBody57 reads it) whose body holds 'SelfSource57(' not after a word character or '.'.
    // Stated limit: the body is read as text, so a mention in a comment or literal there counts as a call. P10-89: stated
    // limit: only static void callers are read (a caller with another return type is not, pinned in PlaceholderWiring89).
    static string? ReaderListProblem87(string source)
    {
        var w57 = SelfBody57(source, "WiringComments57");
        var start = w57.IndexOf("var readers = new[] ", StringComparison.Ordinal);
        if (start < 0) return "WiringComments57 reader list not found";
        var list = w57[start..w57.IndexOf(';', start)];
        var callers = System.Text.RegularExpressions.Regex.Matches(source, @"(?m)^[ \t]*(?:[a-z]+[ \t]+)*?static\s+void\s+(\w+)\s*\(").Select(m => m.Groups[1].Value).Distinct()
            .Where(name => System.Text.RegularExpressions.Regex.IsMatch(SelfBody57(source, name), @"(?<![\w.])SelfSource57\(")).ToArray();
        var missing = callers.Where(name => !list.Contains(Q + name + Q, StringComparison.Ordinal)).ToArray();
        return callers.Length == 0 ? "no SelfSource57 caller found" : missing.Length == 0 ? null : "not in the WiringComments57 reader list: " + string.Join(", ", missing);
    }

    // P10-87: source pins over this file's placeholder wiring (read through SelfSource57 and SelfBody57): the refusal list
    // covers the P10-85 paragraph, HeaderProblem81 wants the mutant each header line describes built in the method it
    // names, QuoteRun83 flags a multi-line raw quote-run literal, every SelfSource57 caller is in the WiringComments57
    // reader list (ReaderListProblem87), and the P10-85 and P10-87 comment lines were pinned at 125 columns (that pin
    // was removed by P10-97, superseded by Wide95); mutants planted.
    static void PlaceholderWiring87(string root, Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-87 placeholder wiring: " + what;
        if (SelfSource57(root, Check, Label("PlaceholderWiring87")) is not { } source) return;
        var contract = SelfBody57(source, "Contract47");
        var unlisted = contract.Replace(" && !BoardPlaceholder69(p85),", ",", StringComparison.Ordinal);
        Check(unlisted != contract && PlaceholderWiringProblem71(unlisted) is not null,
            Label("PlaceholderWiringProblem71 covers the P10-85 paragraph: a Contract47 body without its refusal is refused"), unlisted == contract ? "not planted" : "accepted");
        // HeaderProblem81 reads the plant each header line describes, not only the plant label of the method it names (the
        // source itself is checked once, in PlaceholderWiring81).
        var w85 = SelfBody57(source, "PlaceholderWiring85");
        var plant83 = "contract.Replace(" + Q + " && !BoardPlaceholder69(p83),";
        string InW85(string from, string to) => w85.Length == 0 ? source : source.Replace(w85, w85.Replace(from, to, StringComparison.Ordinal), StringComparison.Ordinal);
        var labelOnly = source.Replace("extended to the P10-83 paragraph (planted in PlaceholderWiring" + "85)", "extended to the P10-83 paragraph (planted in LabelOnly" + "87)", StringComparison.Ordinal);
        labelOnly = labelOnly == source ? source : labelOnly + "\n    static void LabelOnly87(string root, Action<bool, string, string> Check)\n    {\n        string Label(string what) => "
            + Q + "P10-85 placeholder wiring: " + Q + " + what;\n        _ = Label(" + Q + "PlaceholderWiringProblem71(" + Q + ");\n    }\n";
        var mutants = new (string Name, string Text)[]
        {
            ("a header P10-85 line naming a planted label-only LabelOnly87 (the P10-85 Label function, no P10-83 mutant built)", labelOnly),
            ("PlaceholderWiring85 building the P10-81 mutant instead of the P10-83 one (the header P10-85 line names it)", InW85(plant83, "contract.Replace(" + Q + " && !BoardPlaceholder69(p81),")),
            ("PlaceholderWiring85 with its P10-83 mutant only in a comment (the header P10-85 line names it)", InW85("var unlisted = " + plant83, "// var unlisted = " + plant83)),
        };
        foreach (var (name, text) in mutants)
            Check(text != source && (HeaderProblem81(text) ?? "").Contains("which does not build the mutant the line describes", StringComparison.Ordinal),
                Label(name + " is refused"), text == source ? "not planted" : HeaderProblem81(text) ?? "accepted");
        var reworded = source.Replace("with the original kept is refused (planted in PlaceholderWiring" + "71)", "with the original kept is caught (planted in PlaceholderWiring" + "71)", StringComparison.Ordinal);
        Check(reworded != source && (HeaderProblem81(reworded) ?? "").Contains("that Built87 cannot read", StringComparison.Ordinal),
            Label("a header line describing a plant HeaderProblem81 cannot read fails closed (a reworded P10-75 line)"), reworded == source ? "not planted" : HeaderProblem81(reworded) ?? "accepted");
        var misnamed = source.Replace("extended to the P10-85 paragraph (planted in PlaceholderWiring" + "87)", "extended to the P10-85 paragraph (planted in PlaceholderWiring" + "85)", StringComparison.Ordinal);
        Check(misnamed != source && HeaderProblem81(misnamed) != HeaderProblem81(source),
            Label("the header P10-87 line is covered: naming PlaceholderWiring85 for the P10-85 coverage plant is refused"), misnamed == source ? "not planted" : "accepted");
        // A multi-line raw literal holding only a quote run (its opening and closing delimiters longer than the run) is a
        // copy of Q3; one holding text beside the run is not.
        var s49 = SelfBody57(source, "ScopingSelfTest49");
        string Plant(string text) => s49.Length == 0 ? source : source.Replace(s49, s49.Replace("{\n", "{\n        " + text + "\n", StringComparison.Ordinal), StringComparison.Ordinal);
        foreach (var prefix in new[] { "", "$" })
        {
            var raw = Plant("var raw = " + prefix + Q4 + "\n            " + Q3 + "\n            " + Q4 + ";");
            Check(raw != source && Q3Problem81(raw) is null && QuoteRunProblem83(raw) is not null,
                Label("a planted multi-line " + (prefix.Length == 0 ? "" : "$-prefixed ") + "raw quote-run literal in ScopingSelfTest49 is flagged"), raw == source ? "not planted" : QuoteRunProblem83(raw) ?? "accepted");
        }
        var mixed = Plant("var raw = " + Q4 + "\n            a" + Q3 + "\n            " + Q4 + ";");
        Check(mixed != source && QuoteRunProblem83(mixed) is null,
            Label("a raw literal holding text beside its quote run is not flagged"), mixed == source ? "not planted" : QuoteRunProblem83(mixed) ?? "");
        // Every SelfSource57 caller, not only the PlaceholderWiring methods, is in the WiringComments57 reader list.
        Check(ReaderListProblem87(source) is null, Label("every SelfSource57 caller is in the WiringComments57 reader list"), ReaderListProblem87(source) ?? "");
        var w57 = SelfBody57(source, "WiringComments57");
        var dropped = w57.Length == 0 ? source : source.Replace(w57, w57.Replace(", " + Q + "LockVerbsSelfTest51" + Q, "", StringComparison.Ordinal), StringComparison.Ordinal);
        Check(dropped != source && ReaderListProblem85(dropped) is null && ReaderListProblem87(dropped) == "not in the WiringComments57 reader list: LockVerbsSelfTest51",
            Label("a reader list without LockVerbsSelfTest51 (not a PlaceholderWiring method, so ReaderListProblem85 accepts it) is refused"),
            dropped == source ? "not planted" : ReaderListProblem87(dropped) ?? "accepted");
        var added = source + "\n    static void NewReader87(string root, Action<bool, string, string> Check)\n    {\n        if (SelfSource57" + "(root, Check, "
            + Q + "x" + Q + ") is not { } source) return;\n    }\n";
        Check(ReaderListProblem87(added) == "not in the WiringComments57 reader list: NewReader87",
            Label("a planted SelfSource57 caller NewReader87 left out of the reader list is refused"), ReaderListProblem87(added) ?? "accepted");
        // The P10-85 and P10-87 comment width pin was removed by P10-97: the PlaceholderWiring93 width pin (Wide95) reads
        // every P10_41 comment line up to the P10-43 header, those blocks among them.
        var p41 = SelfBody57(source, "P10_41");
        Check(p41.Contains("PlaceholderWiring87(root, Check);", StringComparison.Ordinal), Label("PlaceholderWiring87 is called from P10_41"), p41.Length == 0 ? "P10_41 body not found" : "");
    }

    // P10-89: source pins over this file's placeholder wiring (read through SelfSource57 and SelfBody57): the refusal list
    // covers the P10-87 paragraph, HeaderProblem81 wants the mutant each header line describes passed to
    // PlaceholderWiringProblem71 (Passed89), the PlaceholderWiring87 mutant labels name PlaceholderWiring85, the
    // ReaderListProblem87 static void limit is pinned, and the Contract47 comment lines were pinned at 125 columns (that pin
    // was removed by P10-95, superseded by PlaceholderWiring93's).
    static void PlaceholderWiring89(string root, Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-89 placeholder wiring: " + what;
        if (SelfSource57(root, Check, Label("PlaceholderWiring89")) is not { } source) return;
        var contract = SelfBody57(source, "Contract47");
        var unlisted = contract.Replace(" && !BoardPlaceholder69(p87),", ",", StringComparison.Ordinal);
        Check(unlisted != contract && PlaceholderWiringProblem71(unlisted) is not null,
            Label("PlaceholderWiringProblem71 covers the P10-87 paragraph: a Contract47 body without its refusal is refused"), unlisted == contract ? "not planted" : "accepted");
        var misnamed = source.Replace("extended to the P10-87 paragraph (planted in PlaceholderWiring" + "89)", "extended to the P10-87 paragraph (planted in PlaceholderWiring" + "87)", StringComparison.Ordinal);
        Check(misnamed != source && HeaderProblem81(misnamed) != HeaderProblem81(source),
            Label("the header P10-89 line is covered: naming PlaceholderWiring87 for the P10-87 coverage plant is refused"), misnamed == source ? "not planted" : "accepted");
        // The mutant a header line describes must be the argument passed to PlaceholderWiringProblem71: a method that builds
        // it but passes something else is refused.
        var w85 = SelfBody57(source, "PlaceholderWiring85");
        var plant83 = "var unlisted = contract.Replace(" + Q + " && !BoardPlaceholder69(p83),";
        string InW85(string from, string to) => w85.Length == 0 ? source : source.Replace(w85, w85.Replace(from, to, StringComparison.Ordinal), StringComparison.Ordinal);
        var unpassed = new (string Name, string Text)[]
        {
            ("passing the Contract47 body instead of its P10-83 mutant", InW85("PlaceholderWiringProblem71(unlisted)", "PlaceholderWiringProblem71(contract)")),
            ("building its P10-83 mutant into an unrelated copy (var spare) and passing an unchanged one",
                InW85(plant83, "var unlisted = contract;\n        var spare = contract.Replace(" + Q + " && !BoardPlaceholder69(p83),")),
        };
        foreach (var (name, text) in unpassed)
            Check(text != source && (HeaderProblem81(text) ?? "").Contains("which does not pass the mutant the line describes to PlaceholderWiringProblem71", StringComparison.Ordinal),
                Label("PlaceholderWiring85 " + name + " is refused (the header P10-85 line names it)"), text == source ? "not planted" : HeaderProblem81(text) ?? "accepted");
        // The PlaceholderWiring87 mutants 2 and 3 change PlaceholderWiring85, not a header line, and their labels say so.
        var w87 = SelfBody57(source, "PlaceholderWiring87");
        Check(w87.Contains("(" + Q + "PlaceholderWiring85 building the P10-81 mutant instead of the P10-83 one", StringComparison.Ordinal)
            && w87.Contains("(" + Q + "PlaceholderWiring85 with its P10-83 mutant only in a comment", StringComparison.Ordinal)
            && !w87.Contains("line naming " + Q + " + name", StringComparison.Ordinal),
            Label("the PlaceholderWiring87 mutant 2 and 3 labels name PlaceholderWiring85, not a header line naming it"), w87.Length == 0 ? "PlaceholderWiring87 body not found" : "");
        // Stated limit: ReaderListProblem87 reads static void callers only; a caller with another return type is not read.
        var nonVoid = source + "\n    static string? NewReader89(string root, Action<bool, string, string> Check)\n    {\n        return SelfSource57" + "(root, Check, "
            + Q + "x" + Q + ");\n    }\n";
        Check(ReaderListProblem87(nonVoid) is null,
            Label("stated limit: ReaderListProblem87 reads static void callers only (a planted non-void caller NewReader89 is not read)"), ReaderListProblem87(nonVoid) ?? "");
        // Contract47 has no argument after a comma without a space. Its comment width pin was removed by P10-95: the
        // PlaceholderWiring93 width pin (Wide95) reads every P10_41 comment line up to the P10-43 header,
        // Contract47's among them.
        Check(contract.Length > 0 && !contract.Contains(Q + ",section.", StringComparison.Ordinal),
            Label("no Contract47 Check argument follows its comma without a space (the P10-87 heading label)"), contract.Length == 0 ? "Contract47 body not found" : "");
        var p41 = SelfBody57(source, "P10_41");
        Check(p41.Contains("PlaceholderWiring89(root, Check);", StringComparison.Ordinal), Label("PlaceholderWiring89 is called from P10_41"), p41.Length == 0 ? "P10_41 body not found" : "");
    }

    // P10-91: source pins over this file's placeholder wiring (read through SelfSource57 and SelfBody57): the refusal list
    // covers the P10-89 paragraph, Passed89 reads the order of the build and the call and follows plain reassignments, the
    // PlaceholderWiring87 width window was pinned to end at the real Contract47 header comment (that check was removed by
    // P10-97 with the window), and the comment lines from the PlaceholderWiringProblem71 header to Contract47 were pinned
    // at 125 columns (that pin was removed by P10-95, superseded by PlaceholderWiring93's).
    static void PlaceholderWiring91(string root, Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-91 placeholder wiring: " + what;
        if (SelfSource57(root, Check, Label("PlaceholderWiring91")) is not { } source) return;
        var contract = SelfBody57(source, "Contract47");
        var unlisted = contract.Replace(" && !BoardPlaceholder69(p89),", ",", StringComparison.Ordinal);
        Check(unlisted != contract && PlaceholderWiringProblem71(unlisted) is not null,
            Label("PlaceholderWiringProblem71 covers the P10-89 paragraph: a Contract47 body without its refusal is refused"), unlisted == contract ? "not planted" : "accepted");
        var misnamed = source.Replace("extended to the P10-89 paragraph (planted in PlaceholderWiring" + "91)", "extended to the P10-89 paragraph (planted in PlaceholderWiring" + "89)", StringComparison.Ordinal);
        Check(misnamed != source && HeaderProblem81(misnamed) != HeaderProblem81(source),
            Label("the header P10-91 line is covered: naming PlaceholderWiring89 for the P10-89 coverage plant is refused"), misnamed == source ? "not planted" : "accepted");
        // Passed89 reads the order and plain reassignments: the PlaceholderWiringProblem71 call must come after the build, a
        // build by plain reassignment is followed, and so is a plain reassignment that puts back an unchanged copy.
        var w85 = SelfBody57(source, "PlaceholderWiring85");
        var build83 = "var unlisted = contract.Replace(" + Q + " && !BoardPlaceholder69(p83)," + Q + ", " + Q + "," + Q + ", StringComparison.Ordinal);";
        var call83 = "Check(unlisted != contract && PlaceholderWiringProblem71(unlisted) is not null,\n            Label(" + Q
            + "PlaceholderWiringProblem71 covers the P10-83 paragraph: a Contract47 body without its refusal is refused" + Q + "), unlisted == contract ? "
            + Q + "not planted" + Q + " : " + Q + "accepted" + Q + ");";
        string InW85(string from, string to) => w85.Length == 0 ? source : source.Replace(w85, w85.Replace(from, to, StringComparison.Ordinal), StringComparison.Ordinal);
        var plants = new (string Name, string Text, bool Refused)[]
        {
            ("calling PlaceholderWiringProblem71 before it builds its P10-83 mutant (the Check call moved above the build)",
                InW85(build83 + "\n        " + call83, call83 + "\n        " + build83), true),
            ("putting an unchanged copy back by a plain reassignment (unlisted = contract;) after the build",
                InW85(build83, build83 + "\n        unlisted = contract;"), true),
            ("building its P10-83 mutant by a plain reassignment after 'var unlisted = contract;'",
                InW85(build83, "var unlisted = contract;\n        " + build83["var ".Length..]), false),
            ("building its P10-83 mutant in a multi-line lambda after a ';' at a line end (stated limit: cut there, fails closed)",
                InW85(build83, "var unlisted = new Func<string>(() =>\n        {\n            var cut = 0;\n            return " + build83["var unlisted = ".Length..]
                    + "\n        })();"), true),
        };
        foreach (var (name, text, refused) in plants)
            Check(text != source && (refused
                    ? (HeaderProblem81(text) ?? "").Contains("which does not pass the mutant the line describes to PlaceholderWiringProblem71", StringComparison.Ordinal)
                    : HeaderProblem81(text) == HeaderProblem81(source)),
                Label("PlaceholderWiring85 " + name + (refused ? " is refused" : " is accepted") + " (the header P10-85 line names it)"),
                text == source ? "not planted" : HeaderProblem81(text) ?? "accepted");
        // The PlaceholderWiring87 window anchor check (P10-97, with that width window) and the comment width pin from the
        // PlaceholderWiringProblem71 header to Contract47 (P10-95) were removed: the PlaceholderWiring93 width pin (Wide95)
        // reads every P10_41 comment line up to the P10-43 header.
        var p41 = SelfBody57(source, "P10_41");
        Check(p41.Contains("PlaceholderWiring91(root, Check);", StringComparison.Ordinal), Label("PlaceholderWiring91 is called from P10_41"), p41.Length == 0 ? "P10_41 body not found" : "");
    }

    // P10-93: source pins over this file's placeholder wiring (read through SelfSource57 and SelfBody57): the refusal list
    // covers the P10-91 paragraph, the Passed89 header comment states its lifted limits as history only, an assignment
    // inside a string literal is read as text (planted before and after the PlaceholderWiring85 build), the
    // PlaceholderWiring91 window offset was named from its literal (P10-99: that check is gone, replaced by WindowCode99 in
    // PlaceholderWiring99), and the P10_41 section comment lines are at most 125 columns (P10-95: read by Wide95, to the
    // P10-43 header, plus LockVerbsUnsearchable41).
    static void PlaceholderWiring93(string root, Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-93 placeholder wiring: " + what;
        if (SelfSource57(root, Check, Label("PlaceholderWiring93")) is not { } source) return;
        var contract = SelfBody57(source, "Contract47");
        var unlisted = contract.Replace(" && !BoardPlaceholder69(p91),", ",", StringComparison.Ordinal);
        Check(unlisted != contract && PlaceholderWiringProblem71(unlisted) is not null,
            Label("PlaceholderWiringProblem71 covers the P10-91 paragraph: a Contract47 body without its refusal is refused"), unlisted == contract ? "not planted" : "accepted");
        var misnamed = source.Replace("extended to the P10-91 paragraph (planted in PlaceholderWiring" + "93)", "extended to the P10-91 paragraph (planted in PlaceholderWiring" + "91)", StringComparison.Ordinal);
        Check(misnamed != source && HeaderProblem81(misnamed) != HeaderProblem81(source),
            Label("the header P10-93 line is covered: naming PlaceholderWiring91 for the P10-91 coverage plant is refused"), misnamed == source ? "not planted" : "accepted");
        // The Passed89 header comment states the order and plain-reassignment limits P10-91 lifted as history,
        // not as current limits.
        var passed = Header55(source, "static bool Passed89(");
        Check(passed.Length > 0 && !passed.Contains("plain reassignments are not followed", StringComparison.Ordinal)
            && !passed.Contains("the call is not read", StringComparison.Ordinal) && passed.Contains("until P10-91", StringComparison.Ordinal),
            Label("the Passed89 header comment states the order and plain-reassignment limits as history (until P10-91), not as current limits"),
            passed.Length == 0 ? "Passed89 header comment not found" : passed);
        // Stated limit, planted: Passed89 reads code as text, so an assignment inside a string literal counts. Before the
        // real build it is read and then built over (accepted); after
        // the build it unmarks the mutant (refused, fails closed).
        var w85 = SelfBody57(source, "PlaceholderWiring85");
        var build83 = "var unlisted = contract.Replace(" + Q + " && !BoardPlaceholder69(p83)," + Q + ", " + Q + "," + Q + ", StringComparison.Ordinal);";
        var literal = "Check(true, Label(" + Q + "unlisted = contract;" + Q + "), " + Q + Q + ");";
        string InW85(string from, string to) => w85.Length == 0 ? source : source.Replace(w85, w85.Replace(from, to, StringComparison.Ordinal), StringComparison.Ordinal);
        var plants = new (string Name, string Text, bool Refused)[]
        {
            ("with a string literal holding 'unlisted = contract;' before its build (read as an assignment, then built over)",
                InW85(build83, literal + "\n        " + build83), false),
            ("with that literal after its build (stated limit: read as text, the literal's assignment unmarks the mutant)",
                InW85(build83, build83 + "\n        " + literal), true),
        };
        foreach (var (name, text, refused) in plants)
            Check(text != source && (refused
                    ? (HeaderProblem81(text) ?? "").Contains("which does not pass the mutant the line describes to PlaceholderWiringProblem71", StringComparison.Ordinal)
                    : HeaderProblem81(text) == HeaderProblem81(source)),
                Label("PlaceholderWiring85 " + name + (refused ? " is refused" : " is accepted") + " (the header P10-85 line names it)"),
                text == source ? "not planted" : HeaderProblem81(text) ?? "accepted");
        // Every comment line of the P10_41 section is at most 125 columns. P10-95: read by Wide95, from the '---- P10-41'
        // header to the '---- P10-43' header, plus LockVerbsUnsearchable41 (the file's end was read until P10-95).
        var wide = Wide95(source);
        Check(wide.Length == 0,
            Label("the P10_41 comment lines (to the P10-43 header, and LockVerbsUnsearchable41) are at most 125 columns"),
            string.Join(", ", wide));
        var p41 = SelfBody57(source, "P10_41");
        Check(p41.Contains("PlaceholderWiring93(root, Check);", StringComparison.Ordinal), Label("PlaceholderWiring93 is called from P10_41"), p41.Length == 0 ? "P10_41 body not found" : "");
    }

    // P10-95: the lines the P10-93 width pin reads: the P10_41 section from its '---- P10-41' header to the '---- P10-43'
    // header, then LockVerbsUnsearchable41 (its header comment, none today, and its body), which sits after that header;
    // empty when one is not found. Stated reach: the rest of the P10-43 section (LockMissing41 among it) is not read.
    // P10-97: renamed from its plural P10-95 name; the LockVerbsUnsearchable41 header start comes from Header55 (the one
    // header comment loop, counted by PlaceholderWiring79), not from a loop of its own.
    static string[] Window95(string source)
    {
        var first = source.IndexOf("\n    // ---- P10-41: ", StringComparison.Ordinal);
        var last = first < 0 ? -1 : source.IndexOf("\n    // ---- P10-43: ", first, StringComparison.Ordinal);
        _ = Header55(source, "static void LockVerbsUnsearchable41(", out var start);
        var body = SelfBody57(source, "LockVerbsUnsearchable41");
        var bodyAt = last < 0 || start < last || body.Length == 0 ? -1
            : source.IndexOf(body, start, StringComparison.Ordinal);
        if (bodyAt < 0) return Array.Empty<string>();
        return (source[first..last] + source[start..(bodyAt + body.Length)]).Split('\n');
    }

    // P10-95: the lengths of the Window95 comment lines over 125 columns (the P10-93 width pin), or the not-found reason.
    static string[] Wide95(string source)
    {
        var lines = Window95(source);
        return lines.Length == 0 ? new[] { "P10_41 section, P10-43 header or LockVerbsUnsearchable41 not found" }
            : lines.Where(line => line.TrimStart().StartsWith("//", StringComparison.Ordinal) && line.Length > 125)
                .Select(line => line.Length.ToString(CultureInfo.InvariantCulture)).ToArray();
    }

    // P10-95: the single-word wrap tails in the Window95 lines (a whole-line // comment whose text is one word, right
    // under a whole-line // comment at the same column), or the not-found reason. History: until P10-97 a tail of two or
    // more words was not read as one. P10-97: a tail of one or two words is read (planted in PlaceholderWiring97); stated
    // scope: a line of three or more words is not a tail.
    static string[] Orphans95(string source)
    {
        var lines = Window95(source);
        if (lines.Length == 0) return new[] { "P10_41 section, P10-43 header or LockVerbsUnsearchable41 not found" };
        var found = new List<string>();
        for (var i = 1; i < lines.Length; i++)
        {
            var at = lines[i].IndexOf("//", StringComparison.Ordinal);
            var above = lines[i - 1].IndexOf("//", StringComparison.Ordinal);
            if (at < 0 || at != above || lines[i][..at].Trim().Length > 0 || lines[i - 1][..above].Trim().Length > 0)
                continue;
            var text = lines[i][(at + 2)..].Trim();
            if (text.Length > 0 && text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length <= 2) found.Add(text);
        }
        return found.ToArray();
    }

    // P10-95: null when this file holds one 'HeaderProblem81(source) is null' Check call, in PlaceholderWiring81, else
    // what is wrong (until P10-95 PlaceholderWiring87..PlaceholderWiring93 each held a copy, so a step added to
    // HeaderProblem81 before its header line failed every copy).
    static string? SharedHeader95(string source)
    {
        const string Shared = @"(?<![\w.])Check\(\s*HeaderProblem81\(source\)\s*is\s+null\b";
        var all = System.Text.RegularExpressions.Regex.Matches(source, Shared).Count;
        var in81 = System.Text.RegularExpressions.Regex.Matches(SelfBody57(source, "PlaceholderWiring81"), Shared).Count;
        return all == 1 && in81 == 1 ? null
            : "HeaderProblem81(source) is null checks: " + all.ToString(CultureInfo.InvariantCulture) + " in the file, "
                + in81.ToString(CultureInfo.InvariantCulture) + " in PlaceholderWiring81";
    }

    // P10-95: source pins over this file's placeholder wiring (read through SelfSource57 and SelfBody57): the refusal list
    // covers the P10-93 paragraph, one shared HeaderProblem81 source check is left (SharedHeader95), the
    // PlaceholderWiring89 and PlaceholderWiring91 width pins are gone (superseded by PlaceholderWiring93's), that pin reads
    // Wide95 (to the P10-43 header, plus LockVerbsUnsearchable41) and is self-tested with planted 126-column comments, and
    // no single-word wrap tail is left (Orphans95); planted mutants refused.
    static void PlaceholderWiring95(string root, Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-95 placeholder wiring: " + what;
        if (SelfSource57(root, Check, Label("PlaceholderWiring95")) is not { } source) return;
        var contract = SelfBody57(source, "Contract47");
        var unlisted = contract.Replace(" && !BoardPlaceholder69(p93),", ",", StringComparison.Ordinal);
        Check(unlisted != contract && PlaceholderWiringProblem71(unlisted) is not null,
            Label("PlaceholderWiringProblem71 covers the P10-93 paragraph: a Contract47 body without it is refused"),
            unlisted == contract ? "not planted" : "accepted");
        var misnamed = source.Replace("extended to the P10-93 paragraph (planted in PlaceholderWiring" + "95)",
            "extended to the P10-93 paragraph (planted in PlaceholderWiring" + "93)", StringComparison.Ordinal);
        Check(misnamed != source && HeaderProblem81(misnamed) != HeaderProblem81(source),
            Label("the header P10-95 line is covered: naming PlaceholderWiring93 for the P10-93 coverage plant is refused"),
            misnamed == source ? "not planted" : "accepted");
        string InBody(string name, string text) => SelfBody57(source, name) is { Length: > 0 } body
            ? source.Replace(body, "{\n" + text + body[1..], StringComparison.Ordinal) : source;
        // One shared HeaderProblem81 source check, in PlaceholderWiring81; a copy planted in PlaceholderWiring93 is refused.
        Check(SharedHeader95(source) is null,
            Label("one shared HeaderProblem81(source) is null check is left, in PlaceholderWiring81"),
            SharedHeader95(source) ?? "");
        var copied = InBody("PlaceholderWiring93",
            "        Check(HeaderProblem81" + "(source) is null, Label(" + Q + "copy" + Q + "), " + Q + Q + ");");
        Check(copied != source && SharedHeader95(copied) is not null,
            Label("a HeaderProblem81(source) is null check copied into PlaceholderWiring93 is refused"),
            copied == source ? "not planted" : "accepted");
        // The PlaceholderWiring89 and PlaceholderWiring91 width pins are gone: PlaceholderWiring93's window holds theirs.
        var overlapping = new[] { "PlaceholderWiring89", "PlaceholderWiring91" }
            .Where(name => SelfBody57(source, name) is var body
                && (body.Length == 0 || body.Contains("line.Length > 125", StringComparison.Ordinal))).ToArray();
        Check(overlapping.Length == 0,
            Label("the PlaceholderWiring89 and PlaceholderWiring91 width pins are gone (PlaceholderWiring93's holds them)"),
            string.Join(", ", overlapping));
        // The PlaceholderWiring93 width pin reads Wide95: the P10_41 section to the P10-43 header, plus
        // LockVerbsUnsearchable41; a planted 126-column comment is found in either, not in the rest of the P10-43 section.
        var w93 = SelfBody57(source, "PlaceholderWiring93");
        Check(w93.Contains("Wide95(source)", StringComparison.Ordinal)
            && !w93.Contains("source[first..]", StringComparison.Ordinal),
            Label("the PlaceholderWiring93 width pin reads Wide95 (to the P10-43 header, plus LockVerbsUnsearchable41)"),
            w93.Length == 0 ? "PlaceholderWiring93 body not found" : "");
        var wide = "        // " + new string('x', 115);
        var fits = "        // " + new string('x', 114);
        foreach (var name in new[] { "PlaceholderWiring93", "LockVerbsUnsearchable41" })
        {
            var planted = InBody(name, wide);
            Check(planted != source && Wide95(planted).Contains("126", StringComparer.Ordinal)
                && Wide95(InBody(name, fits)).SequenceEqual(Wide95(source)),
                Label("a planted 126-column comment in " + name + " is found by Wide95 (a 125-column one is not)"),
                planted == source ? "not planted" : string.Join(", ", Wide95(planted)));
        }
        var outside = InBody("RestoreSelfTest43", wide);
        Check(outside != source && Wide95(outside).SequenceEqual(Wide95(source)),
            Label("stated reach: a planted 126-column comment in RestoreSelfTest43 (P10-43 section) is not read by Wide95"),
            outside == source ? "not planted" : string.Join(", ", Wide95(outside)));
        // No single-word wrap tail is left in those lines (the P10-93 wrap left several).
        Check(Orphans95(source).Length == 0,
            Label("no wrap tail (one word; P10-97: or two) is left in the P10_41 comment lines"),
            string.Join(" | ", Orphans95(source)));
        var tail = InBody("PlaceholderWiring93", "        // a wrapped comment line\n        // tail.");
        Check(tail != source && Orphans95(tail).Contains("tail.", StringComparer.Ordinal),
            Label("a planted single-word wrap tail in PlaceholderWiring93 is found"),
            tail == source ? "not planted" : string.Join(" | ", Orphans95(tail)));
        var p41 = SelfBody57(source, "P10_41");
        Check(p41.Contains("PlaceholderWiring95(root, Check);", StringComparison.Ordinal),
            Label("PlaceholderWiring95 is called from P10_41"), p41.Length == 0 ? "P10_41 body not found" : "");
    }

    // P10-97: source pins over this file's placeholder wiring (read through SelfSource57 and SelfBody57): the refusal list
    // covers the P10-95 paragraph, the Wide95 fitting plant compares with Wide95(source), the PlaceholderWiring87 width
    // pin and the PlaceholderWiring91 anchor check are gone (superseded by Wide95), Orphans95 reads two-word tails, the
    // refused header plants compare with HeaderProblem81(source), and Window95 reads its header through Header55 (each
    // with a planted mutant).
    static void PlaceholderWiring97(string root, Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-97 placeholder wiring: " + what;
        if (SelfSource57(root, Check, Label("PlaceholderWiring97")) is not { } source) return;
        var contract = SelfBody57(source, "Contract47");
        var unlisted = contract.Replace(" && !BoardPlaceholder69(p95),", ",", StringComparison.Ordinal);
        Check(unlisted != contract && PlaceholderWiringProblem71(unlisted) is not null,
            Label("PlaceholderWiringProblem71 covers the P10-95 paragraph: a Contract47 body without it is refused"),
            unlisted == contract ? "not planted" : "accepted");
        var misnamed = source.Replace("extended to the P10-95 paragraph (planted in PlaceholderWiring" + "97)",
            "extended to the P10-95 paragraph (planted in PlaceholderWiring" + "95)", StringComparison.Ordinal);
        Check(misnamed != source && HeaderProblem81(misnamed) != HeaderProblem81(source),
            Label("the header P10-97 line is covered: naming PlaceholderWiring95 for the P10-95 coverage plant is refused"),
            misnamed == source ? "not planted" : "accepted");
        string InBody(string name, string text) => SelfBody57(source, name) is { Length: > 0 } body
            ? source.Replace(body, "{\n" + text + body[1..], StringComparison.Ordinal) : source;
        // The Wide95 fitting plant compares with Wide95(source): Wide95 lists only lengths over 125, so a check that its
        // result holds no "125" could never fail.
        var w95 = SelfBody57(source, "PlaceholderWiring95");
        Check(w95.Contains("Wide95(InBody(name, fits)).SequenceEqual(Wide95(source))", StringComparison.Ordinal)
            && !w95.Contains(".Contains(" + Q + "125" + Q + ", StringComparer.Ordinal)", StringComparison.Ordinal),
            Label("the PlaceholderWiring95 fitting plant compares Wide95 with Wide95(source), not with a never-listed 125"),
            w95.Length == 0 ? "PlaceholderWiring95 body not found" : "");
        // The PlaceholderWiring87 width pin (and so the PlaceholderWiring91 check of its window anchor) is gone: Wide95
        // reads every P10_41 comment line up to the P10-43 header, the P10-85 and P10-87 blocks among them.
        var w87 = SelfBody57(source, "PlaceholderWiring87");
        var w91 = SelfBody57(source, "PlaceholderWiring91");
        Check(w87.Length > 0 && w91.Length > 0 && !w87.Contains("line.Length > 125", StringComparison.Ordinal)
            && !w87.Contains("var end = source.Index" + "Of(", StringComparison.Ordinal)
            && !w91.Contains("endPre" + "fix", StringComparison.Ordinal),
            Label("the PlaceholderWiring87 width pin and the PlaceholderWiring91 anchor check are gone (Wide95 holds them)"),
            w87.Length == 0 || w91.Length == 0 ? "PlaceholderWiring87 or PlaceholderWiring91 body not found" : "");
        // Orphans95 reads a tail of one or two words; stated scope: a three-word line is not a tail.
        var two = InBody("PlaceholderWiring95", "        // a wrapped comment line\n        // two words.");
        Check(two != source && Orphans95(two).Contains("two words.", StringComparer.Ordinal),
            Label("a planted two-word wrap tail in PlaceholderWiring95 is found by Orphans95"),
            two == source ? "not planted" : string.Join(" | ", Orphans95(two)));
        var three = InBody("PlaceholderWiring95", "        // a wrapped comment line\n        // of three words.");
        Check(three != source && Orphans95(three).SequenceEqual(Orphans95(source)),
            Label("stated scope: a planted three-word last line in PlaceholderWiring95 is not read as a tail"),
            three == source ? "not planted" : string.Join(" | ", Orphans95(three)));
        // The refused header plants compare with HeaderProblem81(source), not with null: with a step added before its
        // header line, the source itself has a header problem, so a null comparison passes even when nothing is planted.
        const string NotNull = @"HeaderProblem81\(\w+\)\s*is\s+not\s+null";
        var nulls = System.Text.RegularExpressions.Regex.Matches(source, NotNull).Select(m => m.Value).ToArray();
        var compared = System.Text.RegularExpressions.Regex.Matches(source,
            System.Text.RegularExpressions.Regex.Escape("HeaderProblem81(misnamed) != HeaderProblem81" + "(source)")).Count;
        // P10-99: one misnamed plant per HeaderSteps99 step from P10-83 on (it was a literal raised by hand).
        var steps = HeaderSteps99.Count(step => int.Parse(step, CultureInfo.InvariantCulture) >= 83);
        Check(nulls.Length == 0 && compared == steps,
            Label("the misnamed header plants (one per HeaderSteps99 step from P10-83) compare with the source's result"),
            "null comparisons: " + string.Join(", ", nulls) + "; misnamed comparisons: "
                + compared.ToString(CultureInfo.InvariantCulture));
        var putBack = InBody("PlaceholderWiring95", "        _ = HeaderProblem81(misnamed) is not " + "null;");
        var found = System.Text.RegularExpressions.Regex.Matches(putBack, NotNull).Count;
        Check(putBack != source && found == nulls.Length + 1,
            Label("a planted null comparison in PlaceholderWiring95 is found"),
            putBack == source ? "not planted" : "accepted");
        // Window95 (renamed in P10-97, its old name was plural) reads the LockVerbsUnsearchable41 header through Header55,
        // so the PlaceholderWiring79 count of header reader loops (one) holds for it too. P10-99: its body is read through
        // SelfBody99, not as plain text to the next closing brace.
        var window = SelfBody99(source, "Window95");
        var loop = window.Contains("LastIndexOf(", StringComparison.Ordinal);
        Check(!source.Contains("Windows" + "95", StringComparison.Ordinal)
            && window.Contains("Header55(source, ", StringComparison.Ordinal) && !loop,
            Label("Window95 (renamed in P10-97) reads its header through Header55, with no header loop of its own"),
            window.Length == 0 ? "Window95 not found" : loop ? "own loop" : "");
        var p41 = SelfBody57(source, "P10_41");
        Check(p41.Contains("PlaceholderWiring97(root, Check);", StringComparison.Ordinal),
            Label("PlaceholderWiring97 is called from P10_41"), p41.Length == 0 ? "P10_41 body not found" : "");
    }

    // P10-101: the return type SelfBody99 reads, as a regex: name characters (letters, digits, '_', '.', '?', '[' and
    // ']'), generic argument lists (balanced angle brackets) and tuples (balanced parentheses), spaces allowed inside
    // those two, on one line; so string[], string?, bool, void, (string Name, int Count) and Dictionary<string, int> are
    // read (the P10-99 pattern took no space or parenthesis, so it read neither of the last two). Stated limit: a
    // pointer or function pointer return type is not read.
    const string ReturnType101 = @"(?:[\w.?\[\]]|<(?>[^<>\n]|<(?<g>)|>(?<-g>))*(?(g)(?!))>"
        + @"|\((?>[^()\n]|\((?<t>)|\)(?<-t>))*(?(t)(?!))\))+";

    // P10-99: SelfBody57 for a static method of any return type (string[], string?, bool, void and so on): the body from
    // its opening brace through its closing one (read by BlockEnd45), or "" when not found or not closed. Stated
    // assumptions as SelfBody57's otherwise: block-bodied, declared at the start of its line, the first such declaration
    // is taken (an expression-bodied overload before it is skipped). P10-101: any return type is read as ReturnType101
    // (a tuple and a generic with a space are planted in PlaceholderWiring101), and this is the one body reader:
    // SelfBody57 is its void-only wrapper (Readers101). P10-103: lowercase modifiers after static (static async
    // Task<int>) and a generic method name (Name<T>, balanced angle brackets) are read, for SelfBody57 too (planted in
    // PlaceholderWiring103); stated limit: a where clause after the parameter list is not read (planted, not found).
    // P10-105: a lowercase return type after static (static int, static unsafe string) is read as the return type: the
    // modifier group is lazy and backtracks, so it does not keep the type (planted in PlaceholderWiring105, pinned;
    // SelfBody57 reads neither), and a where clause on the next line is not read either (planted, read as empty).
    static string SelfBody99(string source, string declaration) => SelfBody99(source, declaration, ReturnType101);

    // P10-101: the one body reader, shared by SelfBody57 (returnType "void") and SelfBody99 (ReturnType101): returnType
    // is a regex for the return type, read between 'static' and the method name.
    static string SelfBody99(string source, string declaration, string returnType)
    {
        var match = System.Text.RegularExpressions.Regex.Match(source, @"(?m)^[ \t]*(?:[a-z]+[ \t]+)*?static\s+"
            + @"(?:[a-z]+[ \t]+)*?(?:" + returnType + @")\s+" + System.Text.RegularExpressions.Regex.Escape(declaration)
            + @"(?:<(?>[^<>\n]|<(?<n>)|>(?<-n>))*(?(n)(?!))>)?\s*\(" + Parameters51
            + @"\s*\{", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        var close = match.Success ? BlockEnd45(source, match.Index + match.Length - 1) : -1;
        return close < 0 ? "" : source[(match.Index + match.Length - 1)..(close + 1)];
    }

    // P10-99: the window code names left in a method body's code (its lines without whole-line // comments): the names
    // the PlaceholderWiring87 width window and its PlaceholderWiring91 anchor check used (endPrefix, endAt, anchorAt,
    // end87) and a 125-column width test; empty when none is left.
    // P10-101: also the window shapes under any names (a window rebuilt as stop and text is planted in
    // PlaceholderWiring101): a source anchor (source.IndexOf or source.LastIndexOf), a source range slice (source[a..b])
    // and a '.Length > 125' width test on any name (it replaces the fixed 'line.Length > 125'). Stated scope: a window
    // cut from another variable than source is found by its width test only (P10-103: planted in PlaceholderWiring103).
    // P10-103: stated: the code is read as text, so a source[.. inside a string literal is read as a source slice (fails
    // closed; planted in PlaceholderWiring103).
    static string[] WindowCode99(string body)
    {
        var code = string.Join("\n", body.Split('\n')
            .Where(text => !text.TrimStart().StartsWith("//", StringComparison.Ordinal)));
        var names = new[] { "endPrefix", "endAt", "anchorAt", "end87" }
            .Where(name => System.Text.RegularExpressions.Regex.IsMatch(code,
                @"(?<![\w.])" + System.Text.RegularExpressions.Regex.Escape(name) + @"(?!\w)"));
        var shapes = new (string Name, string Pattern)[]
        {
            ("a source anchor", @"(?<![\w.])source\.(?:Last)?IndexOf\("),
            ("a source slice", @"(?<![\w.])source\[[^\]\n]*\.\."),
            ("a 125-column width test", @"\.Length\s*>\s*125(?!\d)"),
        };
        return names.Concat(shapes.Where(shape => System.Text.RegularExpressions.Regex.IsMatch(code, shape.Pattern))
            .Select(shape => shape.Name)).ToArray();
    }

    // P10-99: null when the PlaceholderWiring91 body states its removed checks in one comment block (one 'removed' and
    // one 'reads every P10_41 comment line'), else the counts (P10-97 left two adjacent blocks, each saying both).
    // P10-101: read in comment runs (consecutive whole-line // comment lines, their text joined by spaces), not over the
    // whole body, so an identifier or literal holding 'removed' is not counted (planted in PlaceholderWiring101): one
    // run says either phrase, and it says each of them once. P10-103: whitespace runs in a comment run are collapsed to
    // one space, so a doubled space inside a phrase still reads (planted in PlaceholderWiring103).
    static string? Removed99(string w91)
    {
        if (w91.Length == 0) return "PlaceholderWiring91 body not found";
        var runs = new List<string>();
        var run = new List<string>();
        foreach (var line in w91.Split('\n').Append(""))
        {
            var text = line.TrimStart();
            if (text.StartsWith("//", StringComparison.Ordinal)) { run.Add(text[2..].Trim()); continue; }
            if (run.Count > 0) runs.Add(System.Text.RegularExpressions.Regex.Replace(string.Join(" ", run), @"\s+", " "));
            run.Clear();
        }
        int Count(string text, string what) => System.Text.RegularExpressions.Regex.Matches(text,
            System.Text.RegularExpressions.Regex.Escape(what)).Count;
        const string Reads = "reads every P10_41 comment line";
        var saying = runs.Where(text => Count(text, "removed") + Count(text, Reads) > 0).ToArray();
        return saying.Length == 1 && Count(saying[0], "removed") == 1 && Count(saying[0], Reads) == 1 ? null
            : "comment runs saying either: " + saying.Length.ToString(CultureInfo.InvariantCulture) + "; removed: "
                + saying.Sum(text => Count(text, "removed")).ToString(CultureInfo.InvariantCulture) + ", " + Reads + ": "
                + saying.Sum(text => Count(text, Reads)).ToString(CultureInfo.InvariantCulture);
    }

    // P10-99: source pins over this file's placeholder wiring (read through SelfSource57, SelfBody57 and SelfBody99): the
    // refusal list covers the P10-97 paragraph, the PlaceholderWiring93 offset check is gone and no window code is left
    // in PlaceholderWiring91 (WindowCode99), PlaceholderWiring97 reads the Window95 body through SelfBody99, its
    // misnamed-plant count comes from HeaderSteps99, and the PlaceholderWiring91 removal comments are one block
    // (Removed99); each with a planted mutant.
    static void PlaceholderWiring99(string root, Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-99 placeholder wiring: " + what;
        if (SelfSource57(root, Check, Label("PlaceholderWiring99")) is not { } source) return;
        var contract = SelfBody57(source, "Contract47");
        var unlisted = contract.Replace(" && !BoardPlaceholder69(p97),", ",", StringComparison.Ordinal);
        Check(unlisted != contract && PlaceholderWiringProblem71(unlisted) is not null,
            Label("PlaceholderWiringProblem71 covers the P10-97 paragraph: a Contract47 body without it is refused"),
            unlisted == contract ? "not planted" : "accepted");
        var misnamed = source.Replace("extended to the P10-97 paragraph (planted in PlaceholderWiring" + "99)",
            "extended to the P10-97 paragraph (planted in PlaceholderWiring" + "97)", StringComparison.Ordinal);
        Check(misnamed != source && HeaderProblem81(misnamed) != HeaderProblem81(source),
            Label("the header P10-99 line is covered: naming PlaceholderWiring97 for the P10-97 coverage plant is refused"),
            misnamed == source ? "not planted" : "accepted");
        string InBody(string name, string text) => SelfBody57(source, name) is { Length: > 0 } body
            ? source.Replace(body, "{\n" + text + body[1..], StringComparison.Ordinal) : source;
        // The PlaceholderWiring93 offset check (no bare 26 in PlaceholderWiring91) could not fail once P10-97 removed
        // the window: it is replaced by WindowCode99, no window code left in PlaceholderWiring91 (planted).
        var w91 = SelfBody57(source, "PlaceholderWiring91");
        var w93 = SelfBody57(source, "PlaceholderWiring93");
        Check(w93.Length > 0 && !w93.Contains("endAt + " + "26", StringComparison.Ordinal),
            Label("the vacuous PlaceholderWiring93 offset check (a bare 26 in PlaceholderWiring91) is gone"),
            w93.Length == 0 ? "PlaceholderWiring93 body not found" : "");
        Check(w91.Length > 0 && WindowCode99(w91).Length == 0,
            Label("no window code is left in PlaceholderWiring91 (WindowCode99)"),
            w91.Length == 0 ? "PlaceholderWiring91 body not found" : string.Join(", ", WindowCode99(w91)));
        var window = InBody("PlaceholderWiring91",
            "        var endAt = w85.IndexOf(" + Q + "x" + Q + ", StringComparison.Ordinal);");
        var commented = InBody("PlaceholderWiring91", "        // endAt, anchorAt and end87 were the window names.");
        var codeNames = WindowCode99(SelfBody57(window, "PlaceholderWiring91"));
        Check(window != source && codeNames.Contains("endAt", StringComparer.Ordinal)
            && commented != source && WindowCode99(SelfBody57(commented, "PlaceholderWiring91")).Length == 0,
            Label("a planted endAt in PlaceholderWiring91 is found by WindowCode99 (one in a comment is not)"),
            window == source || commented == source ? "not planted" : string.Join(", ", codeNames));
        // PlaceholderWiring97 reads the Window95 body through SelfBody99, not as plain text to the next closing brace.
        var w97 = SelfBody57(source, "PlaceholderWiring97");
        Check(w97.Contains("SelfBody99(source, " + Q + "Window95" + Q + ")", StringComparison.Ordinal)
            && !w97.Contains("static string[] Window95(string source)", StringComparison.Ordinal),
            Label("PlaceholderWiring97 reads the Window95 body through SelfBody99"),
            w97.Length == 0 ? "PlaceholderWiring97 body not found" : "");
        var w95 = SelfBody99(source, "Window95");
        var looped = w95.Length == 0 ? source
            : source.Replace(w95, "{\n        _ = source.LastIndexOf('x', 0);" + w95[1..], StringComparison.Ordinal);
        // P10-101: the end of a non-void body is read through a planted Nested101 method with nested braces (and braces
        // in a string and a char literal), read whole, and Orphans95 is read up to the blank line after it (P10-99
        // compared it with its literal last line).
        var nested = "{\n        if (source.Length > 0) { return new[] { " + Q + "}" + Q + " }; }\n"
            + "        return new[] { '{'.ToString() };\n    }";
        var withNested = source + "\n    static string[] Nested101(string source)\n    " + nested + "\n";
        var o95 = SelfBody99(source, "Orphans95");
        var o95At = o95.Length == 0 ? -1 : source.IndexOf(o95, StringComparison.Ordinal);
        Check(w95.StartsWith("{", StringComparison.Ordinal) && w95.Contains("Header55(source, ", StringComparison.Ordinal)
            && SelfBody99(source, "PlaceholderWiring97") == w97 && SelfBody99(withNested, "Nested101") == nested
            && o95At >= 0 && source[(o95At + o95.Length)..].StartsWith("\n\n    ", StringComparison.Ordinal)
            && looped != source && SelfBody99(looped, "Window95").Contains("LastIndexOf(", StringComparison.Ordinal),
            Label("SelfBody99 reads non-void bodies (Window95, Orphans95) and void ones as SelfBody57; a planted loop "
                + "is read"),
            w95.Length == 0 ? "Window95 body not found" : looped == source ? "not planted" : "");
        // The PlaceholderWiring97 misnamed-plant count comes from HeaderSteps99 (the steps from P10-83 on), not a literal.
        Check(!w97.Contains("compared == " + "8", StringComparison.Ordinal)
            && w97.Contains("HeaderSteps99", StringComparison.Ordinal),
            Label("the PlaceholderWiring97 misnamed-plant count is derived from HeaderSteps99, not a hand-raised literal"),
            w97.Length == 0 ? "PlaceholderWiring97 body not found" : "");
        // The two adjacent PlaceholderWiring91 removal comment blocks are merged into one (Removed99, planted).
        Check(Removed99(w91) is null, Label("the PlaceholderWiring91 removal comments are one block"), Removed99(w91) ?? "");
        var split = InBody("PlaceholderWiring91",
            "        // The width pin was removed by P10-95: Wide95 reads every P10_41 comment line.");
        Check(split != source && Removed99(SelfBody57(split, "PlaceholderWiring91")) is not null,
            Label("a planted second removal comment block in PlaceholderWiring91 is refused"),
            split == source ? "not planted" : "accepted");
        var p41 = SelfBody57(source, "P10_41");
        Check(p41.Contains("PlaceholderWiring99(root, Check);", StringComparison.Ordinal),
            Label("PlaceholderWiring99 is called from P10_41"), p41.Length == 0 ? "P10_41 body not found" : "");
    }

    // P10-101: null when this file holds one body reader (one BlockEnd45 read of a declaration match, in the SelfBody99
    // overload that takes the return type) and SelfBody57 is its void-only wrapper, else what is wrong (P10-99 left two
    // copies of that reader, SelfBody57 and SelfBody99).
    // P10-103: a body read is BlockEnd45(<text>, <m>.Index + <m>.Length - 1) under any names and spacing, line breaks
    // included (a renamed and a reformatted copy are planted in PlaceholderWiring103); the FilterProblem41 read is not
    // counted (it reads PathProblem in the MCP tool files for brace scoping and cuts no body).
    // P10-105: the FilterProblem41 read is excluded by its exact text, once, so a body read copied into FilterProblem41
    // and a copy of that exact text elsewhere are counted (planted in PlaceholderWiring105). Until P10-107 a cut whose
    // open brace index is kept in a variable first (an IndexOf('{') cut, or the RestoreWiringProblem47 open) was not read.
    // P10-107: such cuts are read through Cuts107 and counted (an IndexOf('{') cut and a declaration match open are
    // planted in PlaceholderWiring107); the RestoreWiringProblem47 cut, which counts its LockVerbs47 declarations before
    // it cuts, is excluded by its exact text, once (a copy elsewhere is counted, planted).
    // P10-109: the RestoreWiringProblem47 exclusion stays stated: cutting that body through SelfBody57 would drop its
    // LockVerbs47 declaration count (SelfBody57 takes the first declaration), so the exact text is kept and a copy whose
    // open is reformatted is counted (planted in PlaceholderWiring109). Cuts107 now reads an inline IndexOf('{') cut.
    // P10-111: the exclusion is gone: RestoreWiringProblem47 counts its LockVerbs47 declarations apart and cuts the body
    // through SelfBody57, so this file holds no such cut and every cut Cuts107 finds is counted
    // (pinned in PlaceholderWiring111).
    static string? Readers101(string source)
    {
        const string read = @"BlockEnd45\(\s*\w+\s*,\s*(\w+)\.Index\s*\+\s*\1\.Length\s*-\s*1\s*\)";
        const string Filter = "BlockEnd45(source, declaration.Index" + " + declaration.Length - 1)";
        var excluded = System.Text.RegularExpressions.Regex.Matches(SelfBody99(source, "FilterProblem41"), read)
            .Any(m => m.Value == Filter) ? 1 : 0;
        var copies = System.Text.RegularExpressions.Regex.Matches(source, read).Count - excluded + Cuts107(source).Length;
        var in99 = System.Text.RegularExpressions.Regex.Matches(SelfBody99(source, "SelfBody99"), read).Count;
        var wrapper = source.Contains("\n    static string SelfBody57(string source, string declaration) => "
            + "SelfBody99(source, declaration, " + Q + "void" + Q + ");\n", StringComparison.Ordinal);
        return copies == 1 && in99 == 1 && wrapper ? null
            : "body reads: " + copies.ToString(CultureInfo.InvariantCulture) + " in the file, "
                + in99.ToString(CultureInfo.InvariantCulture) + " in SelfBody99"
                + (wrapper ? "" : "; SelfBody57 is not the void-only wrapper of SelfBody99");
    }

    // P10-107: the BlockEnd45(<text>, <name>) cuts whose <name> was last assigned, earlier in the text, a declaration
    // match open (<m>.Index + <m>.Length - 1, <m> a name or an indexed name such as declarations[0]) or an IndexOf of
    // '{' (any start argument after it), each as that assignment (from its name through its ';') and the read. Until
    // P10-109 the nearest earlier assignment of that name anywhere in the text was taken, in any member; a name assigned
    // anything else (planted: 0) is not a cut.
    // P10-109: the lookup is scoped to the enclosing member, from the last line before the read at 4-space indent that
    // starts with a letter (a class-level declaration), so an open assigned in another member is not borrowed (planted
    // in PlaceholderWiring109); a read whose argument is itself an IndexOf of '{' is a cut with an empty assignment
    // (planted). Stated: read as text, such a line inside a multi-line literal starts a member too.
    // P10-111: the member start is found with a literal-aware scan: a candidate line counts only when CodeEnd47 reads
    // the text before it as code outside any method body (until P10-117, two closing braces appended closed the
    // class), so such a line inside a multi-line literal no longer starts a member; an inline IndexOf start argument
    // holding nested parentheses is read (both planted in PlaceholderWiring111).
    // P10-113: that start argument skips char and string literals, so a parenthesis inside one is not counted (a ')'
    // char and a '(' string are planted in PlaceholderWiring113).
    // P10-115: that start argument is read by ArgumentEnd115, so verbatim, raw and interpolated literals in it are
    // skipped too (planted in PlaceholderWiring115). Until P10-117, a line inside a method body after the class end
    // read as class level (the two closing braces appended closed that body and then ended the text), so such a line
    // started a member there (planted in PlaceholderWiring115).
    // P10-117: lifted: the member start is read by MemberLevel117, depth-aware past the class end, so a line inside a
    // method body after the class end no longer starts a member there (the P10-115 plant flips, in PlaceholderWiring117).
    static (string Assignment, string Read)[] Cuts107(string source)
    {
        var cuts = new List<(string Assignment, string Read)>();
        foreach (var read in System.Text.RegularExpressions.Regex.Matches(source, @"BlockEnd45\(\s*\w+\s*,\s*"
            + @"(?:([A-Za-z_]\w*)\s*\)|\w+\.IndexOf(?=\(\s*(?:'\{'|""\{"")))").ToArray())
        {
            if (!read.Groups[1].Success)
            {
                var close = ArgumentEnd115(source, read.Index + read.Length);
                var tail = close < 0 ? null
                    : System.Text.RegularExpressions.Regex.Match(source[(close + 1)..], @"^\s*\)");
                if (tail is { Success: true }) cuts.Add(("", source[read.Index..(close + 1 + tail.Length)]));
                continue;
            }
            var starts = System.Text.RegularExpressions.Regex.Matches(source[..read.Index], @"(?m)^    [A-Za-z]")
                .Select(line => line.Index).ToArray();
            var member = Array.FindLast(starts, at => MemberLevel117(source, at));
            var assigned = System.Text.RegularExpressions.Regex.Matches(source[member..read.Index],
                @"(?<![\w.])(?:var\s+|int\s+)?" + read.Groups[1].Value + @"\s*=(?![=>])([^;]*);").LastOrDefault();
            if (assigned is not null && System.Text.RegularExpressions.Regex.IsMatch(assigned.Groups[1].Value,
                @"^\s*([\w\[\]]+)\.Index\s*\+\s*\1\.Length\s*-\s*1\s*$|^\s*\w+\.IndexOf\(\s*(?:'\{'|""\{"")"))
                cuts.Add((assigned.Value, read.Value));
        }
        return cuts.ToArray();
    }

    // P10-101: the lengths of the lines (code and comments) over 125 columns in what P10-99 and P10-101 added, each read
    // from the first line of its header comment through its end, plus the Contract47 lines from its P10-99 comment to
    // the end of its body; or what is not found. Stated reach: other code lines of the file are not read (Wide95 reads
    // the P10_41 comment lines only). P10-103 stated the member list as hand-kept, so a later member went unread.
    // P10-105: the members are derived through Tagged105 (each member whose header starts with a P10-NN line, NN of 99
    // or more), so PlaceholderWiring103 and every later tagged member are read (planted in PlaceholderWiring105); stated
    // reach: a member whose header starts with an earlier tag is not read (planted, not found).
    static string[] Wide101(string source)
    {
        var tagged = Tagged105(source);
        var lines = tagged.SelectMany(member => member.Lines).ToList();
        var missing = new List<string>();
        if (tagged.Length == 0) missing.Add("a member tagged P10-99 or later");
        var contract = SelfBody57(source, "Contract47").Split('\n');
        var from = Array.FindIndex(contract,
            line => line.TrimStart().StartsWith("// P10-99: the P10-97 paragraph cites", StringComparison.Ordinal));
        if (from < 0) missing.Add("the Contract47 P10-99 comment");
        else lines.AddRange(contract[from..]);
        return missing.Count > 0 ? new[] { "not found: " + string.Join(", ", missing) }
            : lines.Where(line => line.Length > 125)
                .Select(line => line.Length.ToString(CultureInfo.InvariantCulture)).ToArray();
    }

    // P10-101: source pins over this file's placeholder wiring (read through SelfSource57, SelfBody57 and SelfBody99): the
    // refusal list covers the P10-99 paragraph, one body reader is left (Readers101: SelfBody57 is the void-only wrapper
    // of SelfBody99), SelfBody99 reads a tuple and a generic return type with a space, Removed99 reads comment runs,
    // WindowCode99 finds a window rebuilt under new names, the PlaceholderWiring99 end check reads a nested-brace plant,
    // and the P10-99 and P10-101 lines are at most 125 columns (Wide101); each with a planted mutant.
    static void PlaceholderWiring101(string root, Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-101 placeholder wiring: " + what;
        if (SelfSource57(root, Check, Label("PlaceholderWiring101")) is not { } source) return;
        var contract = SelfBody57(source, "Contract47");
        var unlisted = contract.Replace(" && !BoardPlaceholder69(p99),", ",", StringComparison.Ordinal);
        Check(unlisted != contract && PlaceholderWiringProblem71(unlisted) is not null,
            Label("PlaceholderWiringProblem71 covers the P10-99 paragraph: a Contract47 body without it is refused"),
            unlisted == contract ? "not planted" : "accepted");
        var misnamed = source.Replace("extended to the P10-99 paragraph (planted in PlaceholderWiring" + "101)",
            "extended to the P10-99 paragraph (planted in PlaceholderWiring" + "99)", StringComparison.Ordinal);
        Check(misnamed != source && HeaderProblem81(misnamed) != HeaderProblem81(source),
            Label("the header P10-101 line is covered: naming PlaceholderWiring99 for the P10-99 coverage plant is refused"),
            misnamed == source ? "not planted" : "accepted");
        string InBody(string name, string text) => SelfBody57(source, name) is { Length: > 0 } body
            ? source.Replace(body, "{\n" + text + body[1..], StringComparison.Ordinal) : source;
        // One body reader: SelfBody57 is the void-only wrapper of SelfBody99 (P10-99 left two copies); a copy is refused.
        Check(Readers101(source) is null,
            Label("one body reader is left: SelfBody57 is the void-only wrapper of SelfBody99"), Readers101(source) ?? "");
        var copy = source + "\n    static int Copy101(string source, System.Text.RegularExpressions.Match match) => "
            + "BlockEnd45(source, match.Index" + " + match.Length - 1);\n";
        Check(Readers101(copy) is not null, Label("a planted second body reader is refused"), "accepted");
        // SelfBody99 reads any return type: a tuple and a generic with a space (planted); SelfBody57 reads void only.
        var tuple = "{\n        return (" + Q + "a" + Q + ", 1);\n    }";
        var generic = "{\n        return new Dictionary<string, int>();\n    }";
        var typed = source + "\n    static (string Name, int Count) Tuple101(string source)\n    " + tuple
            + "\n    static Dictionary<string, int> Generic101(string source)\n    " + generic + "\n";
        Check(SelfBody99(typed, "Tuple101") == tuple && SelfBody99(typed, "Generic101") == generic
            && SelfBody57(typed, "Tuple101").Length == 0 && SelfBody57(typed, "Generic101").Length == 0,
            Label("SelfBody99 reads a planted tuple and generic-with-space return type; SelfBody57 reads void only"),
            "tuple: '" + SelfBody99(typed, "Tuple101") + "', generic: '" + SelfBody99(typed, "Generic101") + "'");
        // Removed99 reads comment runs: an identifier holding 'removed' is not counted, a second comment run is.
        var named = InBody("PlaceholderWiring91", "        var removedChecks = 0;");
        var again = InBody("PlaceholderWiring91", "        // The window was removed again.");
        Check(named != source && Removed99(SelfBody57(named, "PlaceholderWiring91")) is null
            && again != source && Removed99(SelfBody57(again, "PlaceholderWiring91")) is not null,
            Label("Removed99 reads comment runs: a planted removedChecks identifier is not counted, a second run is"),
            named == source || again == source ? "not planted" : Removed99(SelfBody57(named, "PlaceholderWiring91")) ?? "");
        // WindowCode99 finds a window rebuilt under new names: a source anchor, a source slice and a width test.
        var renamed = InBody("PlaceholderWiring91",
            "        var stop = source.IndexOf(" + Q + "x" + Q + ", StringComparison.Ordinal);\n"
            + "        foreach (var text in source[..stop].Split('\\n')) _ = text.Length > 125;");
        var shapes = WindowCode99(SelfBody57(renamed, "PlaceholderWiring91"));
        var expected = new[] { "a source anchor", "a source slice", "a 125-column width test" };
        Check(renamed != source && shapes.SequenceEqual(expected, StringComparer.Ordinal),
            Label("a window rebuilt under new names in PlaceholderWiring91 is found by WindowCode99"),
            renamed == source ? "not planted" : string.Join(", ", shapes));
        // The PlaceholderWiring99 end check of a non-void body reads a nested-brace plant, not the Orphans95 last line.
        var w99 = SelfBody57(source, "PlaceholderWiring99");
        Check(w99.Contains("Nested101", StringComparison.Ordinal)
            && !w99.Contains(".EndsWith(" + Q + "return found", StringComparison.Ordinal),
            Label("the PlaceholderWiring99 end check reads a nested-brace plant, not the Orphans95 last line"),
            w99.Length == 0 ? "PlaceholderWiring99 body not found" : "");
        // What P10-99 and P10-101 added is at most 125 columns (Wide101); a planted 126-column code line is found.
        Check(Wide101(source).Length == 0, Label("the P10-99 and P10-101 lines are at most 125 columns (Wide101)"),
            string.Join(", ", Wide101(source)));
        var wide = InBody("PlaceholderWiring99", "        _ = " + Q + new string('x', 111) + Q + ";");
        var fits = InBody("PlaceholderWiring99", "        _ = " + Q + new string('x', 110) + Q + ";");
        Check(wide != source && Wide101(wide).Contains("126", StringComparer.Ordinal)
            && Wide101(fits).SequenceEqual(Wide101(source), StringComparer.Ordinal),
            Label("a planted 126-column code line in PlaceholderWiring99 is found by Wide101 (a 125-column one is not)"),
            wide == source ? "not planted" : string.Join(", ", Wide101(wide)));
        var p41 = SelfBody57(source, "P10_41");
        Check(p41.Contains("PlaceholderWiring101(root, Check);", StringComparison.Ordinal),
            Label("PlaceholderWiring101 is called from P10_41"), p41.Length == 0 ? "P10_41 body not found" : "");
    }

    // P10-103: source pins over this file's placeholder wiring (read through SelfSource57, SelfBody57 and SelfBody99): the
    // refusal list covers the P10-101 paragraph, SelfBody99 and SelfBody57 read a modifier after static and a generic
    // method name (a where clause stated), Readers101 finds a renamed or reformatted body read, WindowCode99 reads a slice
    // of another variable by its width test only and a source slice in a string literal as code (stated), Removed99
    // collapses doubled spaces in a comment run, and the Wide101 member list is stated as hand-kept; each with a plant.
    static void PlaceholderWiring103(string root, Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-103 placeholder wiring: " + what;
        if (SelfSource57(root, Check, Label("PlaceholderWiring103")) is not { } source) return;
        var contract = SelfBody57(source, "Contract47");
        var unlisted = contract.Replace(" && !BoardPlaceholder69(p101),", ",", StringComparison.Ordinal);
        Check(unlisted != contract && PlaceholderWiringProblem71(unlisted) is not null,
            Label("PlaceholderWiringProblem71 covers the P10-101 paragraph: a Contract47 body without it is refused"),
            unlisted == contract ? "not planted" : "accepted");
        var misnamed = source.Replace("extended to the P10-101 paragraph (planted in PlaceholderWiring" + "103)",
            "extended to the P10-101 paragraph (planted in PlaceholderWiring" + "101)", StringComparison.Ordinal);
        Check(misnamed != source && HeaderProblem81(misnamed) != HeaderProblem81(source),
            Label("the header P10-103 line is covered: naming PlaceholderWiring101 for the P10-101 plant is refused"),
            misnamed == source ? "not planted" : "accepted");
        string InBody(string name, string text) => SelfBody57(source, name) is { Length: > 0 } body
            ? source.Replace(body, "{\n" + text + body[1..], StringComparison.Ordinal) : source;
        // SelfBody99 reads a modifier after static and a generic method name, SelfBody57 a void one (planted); a generic
        // method with a where clause is not read (stated in the SelfBody99 header, planted).
        var returned = "{\n        return 0;\n    }";
        var emptied = "{\n    }";
        var modified = source + "\n    static async Task<int> Async103(string source)\n    " + returned
            + "\n    static string Generic103<T>(string source)\n    " + returned
            + "\n    static async void Both103<T>(string source)\n    " + emptied
            + "\n    static string Where103<T>(string source) where T : class\n    " + returned + "\n";
        Check(SelfBody99(modified, "Async103") == returned && SelfBody99(modified, "Generic103") == returned
            && SelfBody57(modified, "Both103") == emptied && SelfBody57(modified, "Async103").Length == 0,
            Label("SelfBody99 reads a planted static async Task<int> and Name<T>() method; SelfBody57 a void one"),
            "async: '" + SelfBody99(modified, "Async103") + "', generic: '" + SelfBody99(modified, "Generic103")
                + "', both: '" + SelfBody57(modified, "Both103") + "'");
        var limit = Header55(source, "static string SelfBody99(string source, string declaration) =>");
        Check(SelfBody99(modified, "Where103").Length == 0
            && limit.Contains("stated limit: a where clause after the parameter list is not read", StringComparison.Ordinal),
            Label("stated limit: a planted generic method with a where clause is not read (SelfBody99 header)"),
            limit.Length == 0 ? "SelfBody99 header not found" : SelfBody99(modified, "Where103"));
        // Readers101 finds a copy of the body read under other names or another layout (planted).
        var renamedRead = source + "\n    static int Copy103(string text, System.Text.RegularExpressions.Match found) => "
            + "BlockEnd45(text, found.Index" + " + found.Length - 1);\n";
        var reformatted = source + "\n    static int Wrap103(string source, System.Text.RegularExpressions.Match match) =>\n"
            + "        BlockEnd45( source,\n            match.Index+match" + ".Length - 1 );\n";
        Check(Readers101(renamedRead) is not null && Readers101(reformatted) is not null,
            Label("Readers101 refuses a planted renamed-variable copy and a reformatted copy of the body read"),
            "renamed: " + (Readers101(renamedRead) ?? "accepted") + "; reformatted: "
                + (Readers101(reformatted) ?? "accepted"));
        // WindowCode99 reads a slice of another variable than source by its width test only, and a source slice inside a
        // string literal as code (read as text, fails closed; stated in the WindowCode99 header); both planted.
        var other = InBody("PlaceholderWiring91",
            "        var stop = 3;\n        foreach (var line in lines[..stop]) _ = line.Length > 125;");
        var otherShapes = WindowCode99(SelfBody57(other, "PlaceholderWiring91"));
        Check(other != source && otherShapes.SequenceEqual(new[] { "a 125-column width test" }, StringComparer.Ordinal),
            Label("a planted window cut from lines in PlaceholderWiring91 is read by its width test only"),
            other == source ? "not planted" : string.Join(", ", otherShapes));
        var quoted = InBody("PlaceholderWiring91", "        _ = " + Q + "source[..2]" + Q + ";");
        var quotedShapes = WindowCode99(SelfBody57(quoted, "PlaceholderWiring91"));
        var scope = Header55(source, "static string[] WindowCode99(");
        Check(quoted != source && quotedShapes.SequenceEqual(new[] { "a source slice" }, StringComparer.Ordinal)
            && scope.Contains("a source[.. inside a string literal is read as a source slice", StringComparison.Ordinal),
            Label("stated: a planted source[.. in a string literal is read as a source slice (WindowCode99 header)"),
            quoted == source ? "not planted" : string.Join(", ", quotedShapes));
        // Removed99 collapses doubled spaces in a comment run: the phrase still reads, a doubled-space second run counts.
        var w91 = SelfBody57(source, "PlaceholderWiring91");
        var spaced = w91.Replace("reads every P10_41", "reads  every P10_41", StringComparison.Ordinal);
        var spacedRun = InBody("PlaceholderWiring91", "        // It  reads  every  P10_41 comment line.");
        Check(spaced != w91 && Removed99(spaced) is null
            && spacedRun != source && Removed99(SelfBody57(spacedRun, "PlaceholderWiring91")) is not null,
            Label("Removed99 collapses doubled spaces: a planted doubled-space phrase reads, a second such run is refused"),
            spaced == w91 || spacedRun == source ? "not planted" : Removed99(spaced) ?? "second run accepted");
        // P10-105: the hand-kept Wide101 member list check is gone: Wide101 derives its members through Tagged105, so
        // a 126-column line planted here is read (pinned in PlaceholderWiring105).
        var p41 = SelfBody57(source, "P10_41");
        Check(p41.Contains("PlaceholderWiring103(root, Check);", StringComparison.Ordinal),
            Label("PlaceholderWiring103 is called from P10_41"), p41.Length == 0 ? "P10_41 body not found" : "");
    }

    // P10-105: the class-level members whose header comment starts with a '// P10-NN:' line, NN of 99 or more (what
    // P10-99 and later steps added), each as its name (the first 'Name(' or 'Name =' on its declaration line) and its
    // lines, from that first header line through the line before the blank line that precedes the next class-level
    // line (or the class end). Wide101 reads them, so a member added later is read once its header is tagged.
    // P10-107: stated limit: the lines are read as text, so a blank line followed by a line at 4-space indent inside a
    // multi-line verbatim or raw literal ends the member there (planted in PlaceholderWiring107, pinned: the lines after
    // it are not read); a field initializer calling a method is named by its field, not the call (planted, pinned).
    // P10-109: a raw literal ends the member the same way (planted in PlaceholderWiring109, pinned); the limit stays
    // stated, since skipping literals here would change the pinned P10-107 verbatim member end.
    // P10-111: the members are read with CodeEnd47: a blank line before a 4-space line ends the member only when
    // CodeEnd47 reads the member's lines up to it as closed code (a closing brace appended is found), so a blank line
    // inside a multi-line verbatim or raw literal no longer ends it (planted in PlaceholderWiring111); the P10-107 and
    // P10-109 limit pins are retired.
    // P10-113: a line starting with a closing brace ends the member (as the class end) only when CodeEnd47 reads the
    // member's lines before it as closed code too, so such a line inside a multi-line literal no longer ends it
    // (planted in PlaceholderWiring113).
    static (string Name, string[] Lines)[] Tagged105(string source)
    {
        var all = source.Split('\n');
        var members = new List<(string Name, string[] Lines)>();
        for (var i = 1; i < all.Length; i++)
        {
            var tag = System.Text.RegularExpressions.Regex.Match(all[i], @"^    // P10-(\d+):");
            if (all[i - 1].Length > 0 || !tag.Success || int.Parse(tag.Groups[1].Value, CultureInfo.InvariantCulture) < 99)
                continue;
            var end = i + 1;
            bool Closed(int at) => CodeEnd47(string.Join("\n", all[i..at]) + "\n}", 0) >= 0;
            while (end < all.Length && !(all[end].StartsWith('}') && Closed(end)) && !(all[end].Length == 0
                && end + 1 < all.Length && System.Text.RegularExpressions.Regex.IsMatch(all[end + 1], @"^    \S")
                && Closed(end)))
                end++;
            var lines = all[i..end];
            var declaration = lines.FirstOrDefault(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal));
            var name = System.Text.RegularExpressions.Regex.Match(declaration ?? "", @"(\w+)(?:<[^>\n]*>)?\(|(\w+)\s*=");
            members.Add((name.Groups[1].Success ? name.Groups[1].Value : name.Groups[2].Value, lines));
        }
        return members.ToArray();
    }

    // P10-105: source pins over this file's placeholder wiring (read through SelfSource57, SelfBody57 and SelfBody99): the
    // refusal list covers the P10-103 paragraph, Wide101 reads the members tagged P10-99 or later (Tagged105) and the
    // P10-103 Contract47 lines, Readers101 excludes the FilterProblem41 read by its exact text and states an IndexOf
    // cut, SelfBody99's reading of a lowercase return type is pinned, and a where clause on the next line is stated;
    // each with a plant.
    static void PlaceholderWiring105(string root, Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-105 placeholder wiring: " + what;
        if (SelfSource57(root, Check, Label("PlaceholderWiring105")) is not { } source) return;
        var contract = SelfBody57(source, "Contract47");
        var unlisted = contract.Replace(" && !BoardPlaceholder69(p103),", ",", StringComparison.Ordinal);
        Check(unlisted != contract && PlaceholderWiringProblem71(unlisted) is not null,
            Label("PlaceholderWiringProblem71 covers the P10-103 paragraph: a Contract47 body without it is refused"),
            unlisted == contract ? "not planted" : "accepted");
        var misnamed = source.Replace("extended to the P10-103 paragraph (planted in PlaceholderWiring" + "105)",
            "extended to the P10-103 paragraph (planted in PlaceholderWiring" + "103)", StringComparison.Ordinal);
        Check(misnamed != source && HeaderProblem81(misnamed) != HeaderProblem81(source),
            Label("the header P10-105 line is covered: naming PlaceholderWiring103 for the P10-103 plant is refused"),
            misnamed == source ? "not planted" : "accepted");
        string InBody(string name, string text) => SelfBody57(source, name) is { Length: > 0 } body
            ? source.Replace(body, "{\n" + text + body[1..], StringComparison.Ordinal) : source;
        var wideLine = "        _ = " + Q + new string('x', 111) + Q + ";";
        // Wide101 reads the members tagged P10-99 or later, PlaceholderWiring103 and this one among them, and the
        // Contract47 lines from its P10-99 comment on, the P10-103 ones among them (a 126-column line planted in each).
        // P10-107: the tagged members are exactly TaggedMembers107 (TaggedProblem107), so an unexpected tagged member is
        // refused (planted in PlaceholderWiring107); P10-105 required these names as a minimum.
        var tagged = Tagged105(source).Select(member => member.Name).ToArray();
        var in103 = InBody("PlaceholderWiring103", wideLine);
        var last = contract.LastIndexOf('\n');
        var inContract = last < 0 ? source
            : source.Replace(contract, contract[..last] + "\n" + wideLine + contract[last..], StringComparison.Ordinal);
        Check(TaggedProblem107(source) is null && in103 != source && inContract != source
            && Wide101(in103).Contains("126", StringComparer.Ordinal)
            && Wide101(inContract).Contains("126", StringComparer.Ordinal),
            Label("Wide101 reads the tagged members and the P10-103 Contract47 lines: a planted 126-column line is found"),
            (TaggedProblem107(source) ?? "tagged: " + string.Join(", ", tagged)) + "; in PlaceholderWiring103: "
                + string.Join(", ", Wide101(in103))
                + "; in Contract47: " + string.Join(", ", Wide101(inContract)));
        // Stated reach: a member whose header starts with an earlier tag is not read (planted in PlaceholderWiring97).
        var reach = Header55(source, "static string[] Wide101(");
        var older = InBody("PlaceholderWiring97", wideLine);
        Check(older != source && Wide101(older).SequenceEqual(Wide101(source), StringComparer.Ordinal)
            && reach.Contains("a member whose header starts with an earlier tag is not read", StringComparison.Ordinal),
            Label("stated reach: a planted 126-column line in PlaceholderWiring97 (tagged P10-97) is not read by Wide101"),
            older == source ? "not planted" : string.Join(", ", Wide101(older)));
        // Readers101 excludes the FilterProblem41 read by its exact text, once: a body read copied into FilterProblem41
        // and a copy of the exact text elsewhere are counted (planted).
        var f41 = SelfBody99(source, "FilterProblem41");
        var inFilter = f41.Length == 0 ? source : source.Replace(f41,
            "{\n        _ = BlockEnd45(source, match.Index" + " + match.Length - 1);" + f41[1..], StringComparison.Ordinal);
        var exact = source + "\n    static int Exact105(string source, System.Text.RegularExpressions.Match declaration) => "
            + "BlockEnd45(source, declaration.Index" + " + declaration.Length - 1);\n";
        Check(inFilter != source && Readers101(inFilter) is not null && Readers101(exact) is not null,
            Label("Readers101 counts a planted body read inside FilterProblem41 and an exact-text copy outside it"),
            inFilter == source ? "not planted" : "inside: " + (Readers101(inFilter) ?? "accepted") + "; outside: "
                + (Readers101(exact) ?? "accepted"));
        // P10-107: the IndexOf('{') cut limit check is gone: Readers101 reads such a cut through Cuts107, which is
        // pinned with its plants in PlaceholderWiring107.
        // SelfBody99 reads a lowercase return type after static, with or without a modifier, and SelfBody57 reads
        // neither; a where clause on the next line is not read either (stated in the SelfBody99 header); all planted.
        var returned = "{\n        return 0;\n    }";
        var lower = source + "\n    static int Lower105(string source)\n    " + returned
            + "\n    static unsafe string Unsafe105(string source)\n    " + returned
            + "\n    static string WhereNext105<T>(string source)\n        where T : class\n    " + returned + "\n";
        Check(SelfBody99(lower, "Lower105") == returned && SelfBody99(lower, "Unsafe105") == returned
            && SelfBody57(lower, "Lower105").Length == 0 && SelfBody57(lower, "Unsafe105").Length == 0,
            Label("SelfBody99 reads a planted static int and static unsafe string method; SelfBody57 reads neither"),
            "int: '" + SelfBody99(lower, "Lower105") + "', unsafe string: '" + SelfBody99(lower, "Unsafe105") + "'");
        var limit = Header55(source, "static string SelfBody99(string source, string declaration) =>");
        Check(SelfBody99(lower, "WhereNext105").Length == 0
            && limit.Contains("a where clause on the next line is not read either", StringComparison.Ordinal),
            Label("stated limit: a planted where clause on the next line is not read (SelfBody99 header)"),
            limit.Length == 0 ? "SelfBody99 header not found" : SelfBody99(lower, "WhereNext105"));
        var p41 = SelfBody57(source, "P10_41");
        Check(p41.Contains("PlaceholderWiring105(root, Check);", StringComparison.Ordinal),
            Label("PlaceholderWiring105 is called from P10_41"), p41.Length == 0 ? "P10_41 body not found" : "");
    }

    // P10-107: the names Tagged105 finds in this file, in file order (an overload is listed once per declaration).
    // P10-109: update rule: a step that tags a member appends its name here, in file order, in the same change, since
    // TaggedProblem107 refuses the file until it does (P10-109 appends PlaceholderWiring109).
    // P10-111: appends TaggedCross111 and PlaceholderWiring111; the list is also cross-checked against the tag lines
    // Header55 reads (TaggedCross111, a stale list planted in PlaceholderWiring111).
    // P10-113: appends PlaceholderWiring113.
    // P10-115: appends ArgumentEnd115 and PlaceholderWiring115.
    // P10-117: appends MemberLevel117 and PlaceholderWiring117.
    // P10-119: appends classSpan119, ClassSpan119 and PlaceholderWiring119.
    // P10-121: appends PlaceholderWiring121.
    // P10-123: appends Unwrapped123, Sequential123, History123 and PlaceholderWiring123.
    // P10-125: appends Wrapped125 and PlaceholderWiring125.
    static readonly string[] TaggedMembers107 =
        { "HeaderSteps99", "ReturnType101", "SelfBody99", "SelfBody99", "WindowCode99", "Removed99", "PlaceholderWiring99",
          "Readers101", "Cuts107", "Wide101", "PlaceholderWiring101", "PlaceholderWiring103", "Tagged105",
          "PlaceholderWiring105", "TaggedMembers107", "TaggedProblem107", "PlaceholderWiring107",
          "PlaceholderWiring109", "TaggedCross111", "PlaceholderWiring111", "PlaceholderWiring113",
          "ArgumentEnd115", "PlaceholderWiring115", "MemberLevel117", "PlaceholderWiring117", "classSpan119",
          "ClassSpan119", "PlaceholderWiring119", "PlaceholderWiring121", "Unwrapped123", "Sequential123",
          "History123", "PlaceholderWiring123", "Wrapped125", "PlaceholderWiring125" };

    // P10-107: null when the members Tagged105 finds are exactly TaggedMembers107 (the same names in the same order),
    // else what is found. PlaceholderWiring105 requires it, so a member tagged P10-99 or later and not listed, or a
    // listed member no longer tagged, is refused (both planted in PlaceholderWiring107).
    static string? TaggedProblem107(string source)
    {
        var names = Tagged105(source).Select(member => member.Name).ToArray();
        return names.SequenceEqual(TaggedMembers107, StringComparer.Ordinal) ? null
            : "tagged members: " + string.Join(", ", names) + "; expected: " + string.Join(", ", TaggedMembers107);
    }

    // P10-107: source pins over this file's placeholder wiring (read through SelfSource57, SelfBody57 and SelfBody99): the
    // refusal list covers the P10-105 paragraph, Tagged105's text reading of a blank line inside a verbatim literal is
    // stated and its naming of a field initializer calling a method is pinned, Readers101 counts the cuts whose open
    // is kept in a variable (Cuts107), and the tagged members are exactly TaggedMembers107; each with a plant.
    static void PlaceholderWiring107(string root, Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-107 placeholder wiring: " + what;
        if (SelfSource57(root, Check, Label("PlaceholderWiring107")) is not { } source) return;
        var contract = SelfBody57(source, "Contract47");
        var unlisted = contract.Replace(" && !BoardPlaceholder69(p105),", ",", StringComparison.Ordinal);
        Check(unlisted != contract && PlaceholderWiringProblem71(unlisted) is not null,
            Label("PlaceholderWiringProblem71 covers the P10-105 paragraph: a Contract47 body without it is refused"),
            unlisted == contract ? "not planted" : "accepted");
        var misnamed = source.Replace("extended to the P10-105 paragraph (planted in PlaceholderWiring" + "107)",
            "extended to the P10-105 paragraph (planted in PlaceholderWiring" + "105)", StringComparison.Ordinal);
        Check(misnamed != source && HeaderProblem81(misnamed) != HeaderProblem81(source),
            Label("the header P10-107 line is covered: naming PlaceholderWiring105 for the P10-105 plant is refused"),
            misnamed == source ? "not planted" : "accepted");
        // Tagged105 reads lines as text: a blank line then a 4-space line inside a verbatim literal ends the member there
        // (stated in the Tagged105 header), and a field initializer calling a method is named by its field; both planted.
        var verbatim = "    static readonly string Verbatim107 = @" + Q + "first";
        var planted = source + "\n    // P10-107: a planted verbatim member.\n" + verbatim + "\n\n    second" + Q + ";\n"
            + "\n    // P10-107: a planted field.\n    static readonly string[] Field107 = Make107(" + Q + "x" + Q + ");\n";
        var members = Tagged105(planted);
        // P10-111: the verbatim member end limit check is retired: Tagged105 reads members with CodeEnd47, so the
        // planted verbatim member is read whole (pinned with its plants in PlaceholderWiring111).
        Check(members.Any(member => member.Name == "Field107") && !members.Any(member => member.Name == "Make107"),
            Label("Tagged105 names a planted field initializer calling a method by its field (Field107, not Make107)"),
            string.Join(", ", members.Select(member => member.Name)));
        // Readers101 counts a cut whose open is kept in a variable (Cuts107): an IndexOf('{') cut, a declaration match
        // open and a copy of the RestoreWiringProblem47 cut are refused (planted); a name assigned 0 is not a cut.
        var read = "BlockEnd45" + "(source, open)";
        string Cut(string name, string open) => source + "\n    static string " + name + "(string source)\n    {\n"
            + "        var open = " + open + ";\n        return source[open..(" + read + " + 1)];\n    }\n";
        var indexOf = Cut("IndexOf107", "source.IndexOf('{')");
        var match = Cut("Match107", "found.Index + found.Length - 1");
        var restore = Cut("Restore107", "declarations[0].Index + declarations[0].Length - 1");
        var zero = Cut("Zero107", "0");
        Check(Readers101(source) is null && Cuts107(source).Length == 0 && Readers101(indexOf) is not null
            && Readers101(match) is not null && Readers101(restore) is not null && Readers101(zero) is null,
            Label("Readers101 refuses a planted IndexOf('{') cut, a match-open cut and a RestoreWiringProblem47 copy"),
            "source: " + (Readers101(source) ?? "accepted") + "; IndexOf: " + (Readers101(indexOf) ?? "accepted")
                + "; match: " + (Readers101(match) ?? "accepted") + "; copy: " + (Readers101(restore) ?? "accepted")
                + "; zero: " + (Readers101(zero) ?? "not counted"));
        // The tagged members are exactly TaggedMembers107: an unexpected tagged member and a listed member whose
        // header tag is lowered below P10-99 are refused (planted).
        var extra = source + "\n    // P10-107: a planted tagged member.\n    static int Extra107(string source) => 0;\n";
        var lowered = source.Replace("\n    // P10-105: source pins over this file's",
            "\n    // P10-97: source pins over this file's", StringComparison.Ordinal);
        Check(TaggedProblem107(source) is null && TaggedProblem107(extra) is not null && lowered != source
            && TaggedProblem107(lowered) is not null,
            Label("the tagged members are exactly TaggedMembers107: a planted extra one and an untagged one are refused"),
            TaggedProblem107(source) ?? (lowered == source ? "not planted" : "accepted"));
        var p41 = SelfBody57(source, "P10_41");
        Check(p41.Contains("PlaceholderWiring107(root, Check);", StringComparison.Ordinal),
            Label("PlaceholderWiring107 is called from P10_41"), p41.Length == 0 ? "P10_41 body not found" : "");
    }

    // P10-109: source pins over this file's placeholder wiring (read through SelfSource57, SelfBody57 and SelfBody99): the
    // refusal list covers the P10-107 paragraph, Tagged105's text reading of a raw literal is stated as the verbatim one,
    // Cuts107 scopes its lookup to the enclosing member and reads an inline IndexOf('{') argument, and the exact-text
    // RestoreWiringProblem47 exclusion and the TaggedMembers107 update rule are stated; each with a plant.
    static void PlaceholderWiring109(string root, Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-109 placeholder wiring: " + what;
        if (SelfSource57(root, Check, Label("PlaceholderWiring109")) is not { } source) return;
        var contract = SelfBody57(source, "Contract47");
        var unlisted = contract.Replace(" && !BoardPlaceholder69(p107),", ",", StringComparison.Ordinal);
        Check(unlisted != contract && PlaceholderWiringProblem71(unlisted) is not null,
            Label("PlaceholderWiringProblem71 covers the P10-107 paragraph: a Contract47 body without it is refused"),
            unlisted == contract ? "not planted" : "accepted");
        var misnamed = source.Replace("extended to the P10-107 paragraph (planted in PlaceholderWiring" + "109)",
            "extended to the P10-107 paragraph (planted in PlaceholderWiring" + "107)", StringComparison.Ordinal);
        Check(misnamed != source && HeaderProblem81(misnamed) != HeaderProblem81(source),
            Label("the header P10-109 line is covered: naming PlaceholderWiring107 for the P10-107 plant is refused"),
            misnamed == source ? "not planted" : "accepted");
        // P10-111: the raw literal member end limit check is retired: Tagged105 reads members with CodeEnd47, so a
        // planted raw member is read whole (pinned with its plants in PlaceholderWiring111).
        // Cuts107 scopes its assignment lookup to the enclosing member: an open assigned in another member is not
        // borrowed (planted: Borrow109 reads Open109's name), and an inline IndexOf('{') argument is a cut (planted).
        var read = "BlockEnd45" + "(source, ";
        var borrowed = source + "\n    static int Open109(string source)\n    {\n        var open = source.IndexOf('{');\n"
            + "        return open;\n    }\n\n    static int Borrow109(string source, int open) => " + read + "open);\n";
        var inline = source + "\n    static int Inline109(string source) => " + read + "source.IndexOf('{'));\n";
        Check(Cuts107(borrowed).Length == Cuts107(source).Length && Readers101(borrowed) is null
            && Readers101(inline) is not null,
            Label("Cuts107 borrows no open from another member and reads an inline IndexOf('{') cut (both planted)"),
            "borrowed: " + (Readers101(borrowed) ?? "not counted") + "; inline: " + (Readers101(inline) ?? "accepted"));
        // P10-111: the RestoreWiringProblem47 exclusion check is retired: RestoreWiringProblem47 cuts its body through
        // SelfBody57 and Readers101 excludes nothing by exact text (pinned in PlaceholderWiring111).
        // TaggedMembers107 follows its update rule (stated beside it): this step appends PlaceholderWiring109.
        // P10-111: the last-name pin is derived: the last listed name is the last one TaggedCross111 reads.
        var rule = Header55(source, "static readonly string[] TaggedMembers107 =");
        Check(rule.Contains("update rule: a step that tags a member appends its name", StringComparison.Ordinal)
            && TaggedMembers107.Contains("PlaceholderWiring109", StringComparer.Ordinal)
            && TaggedCross111(source, TaggedMembers107) is null && TaggedProblem107(source) is null,
            Label("the TaggedMembers107 update rule is stated beside it and followed (PlaceholderWiring109 appended)"),
            rule.Length == 0 ? "TaggedMembers107 header not found" : TaggedProblem107(source) ?? rule);
        var p41 = SelfBody57(source, "P10_41");
        Check(p41.Contains("PlaceholderWiring109(root, Check);", StringComparison.Ordinal),
            Label("PlaceholderWiring109 is called from P10_41"), p41.Length == 0 ? "P10_41 body not found" : "");
    }

    // P10-111: null when listed is the names of the class-level declarations whose header comment, as Header55 reads it,
    // starts with a 'P10-NN:' line, NN of 99 or more (named as Tagged105 names them, in file order), else what is found:
    // a reading apart from Tagged105's blank-line scan, so a stale TaggedMembers107 is refused (planted in
    // PlaceholderWiring111), and the P10-109 last-name pin is derived from it.
    // P10-113: a tagged line counts only when CodeEnd47 reads the text before it as code outside any method body
    // (until P10-117, two closing braces appended closed the class, as in Cuts107), so a tagged header and
    // declaration inside a multi-line literal are skipped (planted in PlaceholderWiring113); Header55 reads the
    // declaration's own occurrence.
    // P10-115: until P10-117, a line inside a method body after the class end read as class level (the two closing
    // braces appended closed that body and then ended the text), so a tag there was counted (in PlaceholderWiring115).
    // P10-117: lifted: a tagged line counts only when MemberLevel117 reads it at member level (depth-aware past the
    // class end), so a tag inside a method body after the class end is skipped (the P10-115 plant flips; planted in
    // PlaceholderWiring117 with the Cuts107 member start).
    static string? TaggedCross111(string source, string[] listed)
    {
        var names = new List<string>();
        var lineAt = 0;
        foreach (var line in source.Split('\n'))
        {
            var from = lineAt;
            lineAt += line.Length + 1;
            if (!System.Text.RegularExpressions.Regex.IsMatch(line, @"^    [A-Za-z]")) continue;
            var tag = System.Text.RegularExpressions.Regex.Match(Header55(source, line[4..]), @"^P10-(\d+):");
            if (!tag.Success || int.Parse(tag.Groups[1].Value, CultureInfo.InvariantCulture) < 99
                || !MemberLevel117(source, from))
                continue;
            var name = System.Text.RegularExpressions.Regex.Match(line, @"(\w+)(?:<[^>\n]*>)?\(|(\w+)\s*=");
            names.Add(name.Groups[1].Success ? name.Groups[1].Value : name.Groups[2].Value);
        }
        return names.SequenceEqual(listed, StringComparer.Ordinal) ? null
            : "Header55 tagged members: " + string.Join(", ", names) + "; listed: " + string.Join(", ", listed);
    }

    // P10-111: source pins over this file's placeholder wiring (read through SelfSource57, SelfBody57 and SelfBody99): the
    // refusal list covers the P10-109 paragraph, Tagged105 reads members with CodeEnd47 (a blank line inside a verbatim or
    // raw literal no longer ends one), Cuts107 finds the member start with a literal-aware scan and reads an IndexOf start
    // argument holding nested parentheses, RestoreWiringProblem47 cuts through SelfBody57 and counts LockVerbs47 apart,
    // and TaggedMembers107 is cross-checked by TaggedCross111; each with a plant.
    static void PlaceholderWiring111(string root, Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-111 placeholder wiring: " + what;
        if (SelfSource57(root, Check, Label("PlaceholderWiring111")) is not { } source) return;
        var contract = SelfBody57(source, "Contract47");
        var unlisted = contract.Replace(" && !BoardPlaceholder69(p109),", ",", StringComparison.Ordinal);
        Check(unlisted != contract && PlaceholderWiringProblem71(unlisted) is not null,
            Label("PlaceholderWiringProblem71 covers the P10-109 paragraph: a Contract47 body without it is refused"),
            unlisted == contract ? "not planted" : "accepted");
        var misnamed = source.Replace("extended to the P10-109 paragraph (planted in PlaceholderWiring" + "111)",
            "extended to the P10-109 paragraph (planted in PlaceholderWiring" + "109)", StringComparison.Ordinal);
        Check(misnamed != source && HeaderProblem81(misnamed) != HeaderProblem81(source),
            Label("the header P10-111 line is covered: naming PlaceholderWiring109 for the P10-109 plant is refused"),
            misnamed == source ? "not planted" : "accepted");
        // Tagged105 reads members with CodeEnd47: a blank line then a 4-space line inside a multi-line verbatim or raw
        // literal no longer ends the member, so the lines after it are read (both planted; the P10-107 and P10-109
        // limit pins retire together).
        var verbatim = source + "\n    // P10-111: a planted verbatim member.\n    static readonly string Verbatim111 = "
            + "@" + Q + "first\n\n    second" + Q + ";\n";
        var raw = source + "\n    // P10-111: a planted raw member.\n    static readonly string Raw111 = " + Q3
            + "\n        first\n\n    second\n        " + Q3 + ";\n";
        string[] Lines(string text, string name) => Tagged105(text).Where(member => member.Name == name)
            .Select(member => member.Lines).FirstOrDefault() ?? Array.Empty<string>();
        var reading = Header55(source, "static (string Name, string[] Lines)[] Tagged105(");
        Check(Lines(verbatim, "Verbatim111").Contains("    second" + Q + ";", StringComparer.Ordinal)
            && Lines(raw, "Raw111").Contains("    second", StringComparer.Ordinal)
            && Lines(raw, "Raw111").Contains("        " + Q3 + ";", StringComparer.Ordinal)
            && reading.Contains("P10-111: the members are read with CodeEnd47", StringComparison.Ordinal),
            Label("Tagged105 reads a planted verbatim and raw member past a blank line inside the literal (CodeEnd47)"),
            "verbatim: " + string.Join(" | ", Lines(verbatim, "Verbatim111")) + "; raw: "
                + string.Join(" | ", Lines(raw, "Raw111")));
        // Cuts107 finds the member start with a literal-aware scan: a 4-space line starting with a letter inside a
        // multi-line literal does not start a member (planted: Hidden111's open is read), and an inline IndexOf('{')
        // start argument holding nested parentheses is read (planted).
        var cut = "BlockEnd45" + "(source, ";
        var hidden = source + "\n    static int Hidden111(string source)\n    {\n        var open = source.IndexOf('{');\n"
            + "        _ = @" + Q + "\n    Fake111 line" + Q + ";\n        return " + cut + "open);\n    }\n";
        var nested = source + "\n    static int Nested111(string source) => " + cut
            + "source.IndexOf('{', Math.Max(0, source.Length - 1)));\n";
        Check(Cuts107(hidden).Length == Cuts107(source).Length + 1 && Readers101(hidden) is not null
            && Readers101(nested) is not null,
            Label("Cuts107 reads a planted cut past a 4-space letter line in a literal and a nested-parenthesis IndexOf"),
            "hidden: " + (Readers101(hidden) ?? "accepted") + "; nested: " + (Readers101(nested) ?? "accepted"));
        // RestoreWiringProblem47 counts its LockVerbs47 declarations apart and cuts the body through SelfBody57, so
        // Readers101 excludes no cut by its exact text and Cuts107 finds none in this file; a second declaration is
        // still refused (planted).
        var r47 = SelfBody99(source, "RestoreWiringProblem47");
        var twice = source + "\n    static void " + "LockVerbs" + "Unsearchable41(string root)\n    {\n    }\n";
        Check(r47.Contains("SelfBody57(source, " + Q + "LockVerbsUnsearchable41" + Q + ")", StringComparison.Ordinal)
            && r47.Contains("LockVerbs47.Matches(source).Count", StringComparison.Ordinal)
            && Cuts107(source).Length == 0 && Readers101(source) is null
            && (RestoreWiringProblem47(twice) ?? "").StartsWith("not exactly one", StringComparison.Ordinal),
            Label("RestoreWiringProblem47 cuts through SelfBody57 and counts LockVerbs47 apart (a second one planted)"),
            "cuts: " + Cuts107(source).Length.ToString(CultureInfo.InvariantCulture) + "; twice: "
                + (RestoreWiringProblem47(twice) ?? "accepted"));
        // TaggedMembers107 is cross-checked against the tag lines Header55 reads (TaggedCross111): the list as it stands
        // is accepted and a stale one, its last name dropped, is refused (planted).
        Check(TaggedCross111(source, TaggedMembers107) is null && TaggedCross111(source, TaggedMembers107[..^1]) is not null,
            Label("TaggedCross111 accepts TaggedMembers107 and refuses a planted stale list (the last name dropped)"),
            TaggedCross111(source, TaggedMembers107) ?? "stale list accepted");
        var p41 = SelfBody57(source, "P10_41");
        Check(p41.Contains("PlaceholderWiring111(root, Check);", StringComparison.Ordinal),
            Label("PlaceholderWiring111 is called from P10_41"), p41.Length == 0 ? "P10_41 body not found" : "");
    }

    // P10-113: source pins over this file's placeholder wiring (read through SelfSource57, SelfBody57 and SelfBody99): the
    // refusal list covers the P10-111 paragraph, Tagged105 does not end a member at a closing brace line inside a literal,
    // TaggedCross111 skips lines inside literals and Header55 reads the declaration's own occurrence, the nested IndexOf
    // read skips parentheses inside literals, TaggedCross111 refuses a reordered list and an unlisted middle member, and
    // the RestoreWiringProblem47 declarations line is wrapped; each with a plant.
    static void PlaceholderWiring113(string root, Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-113 placeholder wiring: " + what;
        if (SelfSource57(root, Check, Label("PlaceholderWiring113")) is not { } source) return;
        var contract = SelfBody57(source, "Contract47");
        var unlisted = contract.Replace(" && !BoardPlaceholder69(p111),", ",", StringComparison.Ordinal);
        Check(unlisted != contract && PlaceholderWiringProblem71(unlisted) is not null,
            Label("PlaceholderWiringProblem71 covers the P10-111 paragraph: a Contract47 body without it is refused"),
            unlisted == contract ? "not planted" : "accepted");
        var misnamed = source.Replace("extended to the P10-111 paragraph (planted in PlaceholderWiring" + "113)",
            "extended to the P10-111 paragraph (planted in PlaceholderWiring" + "111)", StringComparison.Ordinal);
        Check(misnamed != source && HeaderProblem81(misnamed) != HeaderProblem81(source),
            Label("the header P10-113 line is covered: naming PlaceholderWiring111 for the P10-111 plant is refused"),
            misnamed == source ? "not planted" : "accepted");
        // Tagged105 does not take a line starting with a closing brace inside a multi-line literal as the class end, so
        // the lines after it are read (planted in a verbatim literal).
        var brace = source + "\n    // P10-113: a planted brace member.\n    static readonly string Brace113 = @" + Q
            + "first\n}\n    second" + Q + ";\n";
        var braceLines = Tagged105(brace).Where(member => member.Name == "Brace113").Select(member => member.Lines)
            .FirstOrDefault() ?? Array.Empty<string>();
        var reading = Header55(source, "static (string Name, string[] Lines)[] Tagged105(");
        Check(braceLines.Contains("    second" + Q + ";", StringComparer.Ordinal)
            && reading.Contains("P10-113: a line starting with a closing brace", StringComparison.Ordinal),
            Label("Tagged105 reads a planted member past a line starting with '}' inside a verbatim literal"),
            string.Join(" | ", braceLines));
        // TaggedCross111 skips a 4-space letter line inside a multi-line literal (planted: a tagged header and a
        // declaration inside a verbatim literal), and Header55 reads the declaration's own occurrence, not a repeated
        // declaration text inside an earlier literal (planted at the top of the class).
        var inner = source + "\n    static readonly string Inner113 = @" + Q + "\n    // P10-113: a tag inside a literal.\n"
            + "    static int Fake113() => 0;" + Q + ";\n";
        const string Own = "static void PlaceholderWiring111(string root, Action<bool, string, string> Check)";
        var opened = source.IndexOf("\n{\n", StringComparison.Ordinal);
        var echo = opened < 0 ? source : source[..(opened + 3)] + "    static readonly string Echo113 = @" + Q + "\n    "
            + Own + Q + ";\n\n" + source[(opened + 3)..];
        Check(TaggedCross111(inner, TaggedMembers107) is null && echo != source
            && Header55(echo, Own) == Header55(source, Own)
            && Header55(source, Own).StartsWith("P10-111:", StringComparison.Ordinal)
            && TaggedCross111(echo, TaggedMembers107) is null,
            Label("TaggedCross111 skips a planted tagged line in a literal; Header55 skips a planted earlier literal copy"),
            "inner: " + (TaggedCross111(inner, TaggedMembers107) ?? "accepted") + "; echo: "
                + (TaggedCross111(echo, TaggedMembers107) ?? "accepted") + "; header: " + Header55(echo, Own));
        // The nested IndexOf read skips parentheses inside char and string literals in the start argument (planted:
        // a ')' char and a '(' string inside the inner IndexOf).
        var cut = "BlockEnd45" + "(source, ";
        var inChar = source + "\n    static int Paren113(string source) => " + cut
            + "source.IndexOf('{', source.IndexOf(')') + 1));\n";
        var inString = source + "\n    static int Quote113(string source) => " + cut
            + "source.IndexOf(" + Q + "{" + Q + ", source.IndexOf(" + Q + "(" + Q + ") + 1));\n";
        Check(Readers101(inChar) is not null && Readers101(inString) is not null,
            Label("Cuts107 reads a planted nested IndexOf holding a ')' char and a '(' string in its start argument"),
            "char: " + (Readers101(inChar) ?? "accepted") + "; string: " + (Readers101(inString) ?? "accepted"));
        // TaggedCross111 refuses a reordered list (the first two names swapped) and an unlisted member tagged P10-113
        // planted mid-file, right above the Tagged105 header.
        var reordered = TaggedMembers107.ToArray();
        (reordered[0], reordered[1]) = (reordered[1], reordered[0]);
        _ = Header55(source, "static (string Name, string[] Lines)[] Tagged105(", out var middleAt);
        var middle = middleAt < 0 ? source : source[..middleAt] + "\n    // P10-113: a planted middle member.\n"
            + "    static int Middle113() => 0;\n" + source[middleAt..];
        Check(TaggedCross111(source, reordered) is not null && middle != source
            && TaggedCross111(middle, TaggedMembers107) is not null,
            Label("TaggedCross111 refuses a planted reordered list and an unlisted tagged member planted mid-file"),
            "reordered: " + (TaggedCross111(source, reordered) ?? "accepted") + "; middle: "
                + (TaggedCross111(middle, TaggedMembers107) ?? "accepted"));
        // P10-117: the declarations-only width check is retired in favour of the P10-115 whole-body pin, which reads
        // every RestoreWiringProblem47 body line and catches this step's unwrapped plant (pinned in PlaceholderWiring117).
        var p41 = SelfBody57(source, "P10_41");
        Check(p41.Contains("PlaceholderWiring113(root, Check);", StringComparison.Ordinal),
            Label("PlaceholderWiring113 is called from P10_41"), p41.Length == 0 ? "P10_41 body not found" : "");
    }

    // P10-115: index of the ')' closing the parenthesis at source[open], or -1 when unclosed: parentheses inside char
    // literals and inside string literals of any kind (regular, verbatim, raw, interpolated: read by LiteralEnd47, as
    // CodeEnd47 reads them) are skipped. Cuts107 reads the nested IndexOf start argument through it (verbatim, raw and
    // interpolated literals planted in PlaceholderWiring115).
    // P10-117: // and /* */ comments are skipped too, as CodeEnd47 skips them (an unclosed one gives -1), so a ')' or
    // an apostrophe inside a comment in the start argument is not read (planted in PlaceholderWiring117).
    static int ArgumentEnd115(string source, int open)
    {
        var depth = 0;
        for (var i = open; i < source.Length; i++)
        {
            var c = source[i];
            var next = i + 1 < source.Length ? source[i + 1] : '\0';
            if (c == '/' && next == '/')
            {
                var end = source.IndexOf('\n', i);
                if (end < 0) return -1;
                i = end;
            }
            else if (c == '/' && next == '*')
            {
                var end = source.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (end < 0) return -1;
                i = end + 1;
            }
            else if (c == '\'')
            {
                for (i++; i < source.Length && source[i] != '\''; i++) if (source[i] == '\\') i++;
                if (i >= source.Length) return -1;
            }
            else if (c == '"' || c == '$' || c == '@')
            {
                var quote = i;
                while (quote < source.Length && (source[quote] == '$' || source[quote] == '@')) quote++;
                if (quote >= source.Length || source[quote] != '"') { i = quote - 1; continue; }
                var prefix = source[i..quote];
                var end = LiteralEnd47(source, quote, prefix.Count(ch => ch == '$'),
                    prefix.Contains('@', StringComparison.Ordinal));
                if (end < 0) return -1;
                i = end;
            }
            else if (c == '(') depth++;
            else if (c == ')' && --depth == 0) return i;
        }
        return -1;
    }

    // P10-115: source pins over this file's placeholder wiring (read through SelfSource57, SelfBody57 and SelfBody99): the
    // refusal list covers the P10-113 paragraph, the Header55 lone-copy limit is pinned, the class-level reading of a
    // line inside a method body after the class end is stated in Cuts107 and TaggedCross111, every RestoreWiringProblem47
    // body line is at most 125 columns, and the nested IndexOf read skips verbatim, raw and interpolated literals in the
    // start argument; each with a plant.
    static void PlaceholderWiring115(string root, Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-115 placeholder wiring: " + what;
        if (SelfSource57(root, Check, Label("PlaceholderWiring115")) is not { } source) return;
        var contract = SelfBody57(source, "Contract47");
        var unlisted = contract.Replace(" && !BoardPlaceholder69(p113),", ",", StringComparison.Ordinal);
        Check(unlisted != contract && PlaceholderWiringProblem71(unlisted) is not null,
            Label("PlaceholderWiringProblem71 covers the P10-113 paragraph: a Contract47 body without it is refused"),
            unlisted == contract ? "not planted" : "accepted");
        var misnamed = source.Replace("extended to the P10-113 paragraph (planted in PlaceholderWiring" + "115)",
            "extended to the P10-113 paragraph (planted in PlaceholderWiring" + "113)", StringComparison.Ordinal);
        Check(misnamed != source && HeaderProblem81(misnamed) != HeaderProblem81(source),
            Label("the header P10-115 line is covered: naming PlaceholderWiring113 for the P10-113 plant is refused"),
            misnamed == source ? "not planted" : "accepted");
        // Stated Header55 limit, pinned: a lone declaration copy inside a multi-line literal (found nowhere else) is read
        // as the declaration (planted: a tagged header and a declaration inside a verbatim literal).
        const string Copy = "static int Copy115() => 0;";
        var lone = source + "\n    static readonly string Lone115 = @" + Q + "\n    // P10-115: a lone tag.\n    " + Copy
            + Q + ";\n";
        var limit = Header55(source, "static string Header55(string source, string declaration, out int headerAt)");
        Check(Header55(lone, Copy) == "P10-115: a lone tag." && Header55(source, Copy).Length == 0
            && limit.Contains("P10-115: the lone-copy limit is pinned", StringComparison.Ordinal),
            Label("stated limit: Header55 reads a planted lone declaration copy inside a literal (its header says so)"),
            "lone: '" + Header55(lone, Copy) + "'; header: " + limit);
        // P10-117: the class-level limit check is retired: Cuts107 and TaggedCross111 read through MemberLevel117,
        // depth-aware past the class end, so the plant flips (pinned with its flipped reading in PlaceholderWiring117).
        var cut = "BlockEnd45" + "(source, ";
        // Every RestoreWiringProblem47 body line is at most 125 columns (the whole body is read, not only the lines
        // naming a declaration), and a planted 126-column body line is caught.
        string[] Over(string text) => SelfBody99(text, "RestoreWiringProblem47").Split('\n')
            .Where(line => line.Length > 125).Select(line => line.Length.ToString(CultureInfo.InvariantCulture)).ToArray();
        const string Closed = "        if (cut.Length == 0) return " + Q
            + "LockVerbsUnsearchable41's body is not found or not closed" + Q + ";";
        var padded = source.Replace(Closed, Closed + " //" + new string('x', 126 - Closed.Length - 3),
            StringComparison.Ordinal);
        Check(SelfBody99(source, "RestoreWiringProblem47").Length > 0 && Over(source).Length == 0 && padded != source
            && Over(padded).SequenceEqual(new[] { "126" }, StringComparer.Ordinal),
            Label("every RestoreWiringProblem47 body line is at most 125 columns (a planted 126-column line is caught)"),
            "lines over 125: " + string.Join(", ", Over(source)) + "; planted: "
                + (padded == source ? "not planted" : string.Join(", ", Over(padded))));
        // The nested IndexOf read skips verbatim, raw and interpolated literals in the start argument (planted: a
        // verbatim backslash, a raw backslash and an interpolation hole holding a quote char, each in the inner IndexOf).
        string Nested(string name, string literal) => source + "\n    static int " + name + "(string source) => " + cut
            + "source.IndexOf('{', source.IndexOf(" + literal + ") + 1));\n";
        var verbatim = Nested("Verbatim115", "@" + Q + "\\" + Q);
        var raw = Nested("Raw115", Q3 + "\\" + Q3);
        var interpolated = Nested("Interpolated115", "$" + Q + "{'" + Q + "'}" + Q);
        Check(Readers101(verbatim) is not null && Readers101(raw) is not null && Readers101(interpolated) is not null,
            Label("Cuts107 reads a planted nested IndexOf holding a verbatim, a raw and an interpolated literal"),
            "verbatim: " + (Readers101(verbatim) ?? "accepted") + "; raw: " + (Readers101(raw) ?? "accepted")
                + "; interpolated: " + (Readers101(interpolated) ?? "accepted"));
        var p41 = SelfBody57(source, "P10_41");
        Check(p41.Contains("PlaceholderWiring115(root, Check);", StringComparison.Ordinal),
            Label("PlaceholderWiring115 is called from P10_41"), p41.Length == 0 ? "P10_41 body not found" : "");
    }

    // P10-117: whether the line starting at source[at] is at member level, read depth-aware past the class end: the class
    // opens at the first line holding only '{' and ends where CodeEnd47 reads its body closed. A line inside the class is
    // at member level when CodeEnd47 reads the class body before it as code outside any method body; a line after the
    // class end (where plants are appended) when it reads the text between the class end and the line that way. So a
    // line inside a method body after the class end no longer reads as class level, as one inside the class does not
    // (Cuts107 and TaggedCross111 read through it; planted in PlaceholderWiring117).
    // P10-119: the class span is read through ClassSpan119, computed once per source (cached by reference in
    // classSpan119), not once per member start; the per-start cost left is the CodeEnd47 read from the class open (or
    // the class end) to the line. Stated: a second top-level type after the class is not read as a class: its opening
    // brace line reads as an open block, so its member lines are not at member level (a tag there is skipped, and
    // Cuts107 looks back to the class's last member, so an open assigned in another member of that type is borrowed;
    // planted in PlaceholderWiring119).
    static bool MemberLevel117(string source, int at)
    {
        var (classOpen, classEnd) = ClassSpan119(source);
        if (classOpen <= 0 || at <= classOpen) return false;
        var from = classEnd >= 0 && classEnd < at ? classEnd + 1 : classOpen + 1;
        return CodeEnd47(source[from..at] + "}", 0) == at - from;
    }

    // P10-117: source pins over this file's placeholder wiring (read through SelfSource57, SelfBody57 and SelfBody99): the
    // refusal list covers the P10-115 paragraph, the nested IndexOf start argument read skips comments, the class-level
    // test of Cuts107 and TaggedCross111 is depth-aware past the class end (the P10-115 plant flips), and the P10-113
    // declarations-only width pin is retired in favour of the P10-115 whole-body pin; each with a plant.
    static void PlaceholderWiring117(string root, Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-117 placeholder wiring: " + what;
        if (SelfSource57(root, Check, Label("PlaceholderWiring117")) is not { } source) return;
        var contract = SelfBody57(source, "Contract47");
        var unlisted = contract.Replace(" && !BoardPlaceholder69(p115),", ",", StringComparison.Ordinal);
        Check(unlisted != contract && PlaceholderWiringProblem71(unlisted) is not null,
            Label("PlaceholderWiringProblem71 covers the P10-115 paragraph: a Contract47 body without it is refused"),
            unlisted == contract ? "not planted" : "accepted");
        var misnamed = source.Replace("extended to the P10-115 paragraph (planted in PlaceholderWiring" + "117)",
            "extended to the P10-115 paragraph (planted in PlaceholderWiring" + "115)", StringComparison.Ordinal);
        Check(misnamed != source && HeaderProblem81(misnamed) != HeaderProblem81(source),
            Label("the header P10-117 line is covered: naming PlaceholderWiring115 for the P10-115 plant is refused"),
            misnamed == source ? "not planted" : "accepted");
        // ArgumentEnd115 skips // and /* */ comments in the nested IndexOf start argument (planted: a ')' and an
        // apostrophe, each inside a block comment and inside a line comment), and its header says so.
        var cut = "BlockEnd45" + "(source, ";
        string Commented(string name, string comment) => source + "\n    static int " + name + "(string source) => "
            + cut + "source.IndexOf('{', " + comment + " source.IndexOf(" + Q + "x" + Q + ") + 1));\n";
        var commented = new[]
        {
            Commented("BlockParen117", "/* ) */"), Commented("BlockQuote117", "/* it's */"),
            Commented("LineParen117", "// )\n           "), Commented("LineQuote117", "// it's\n           "),
        };
        var skips = Header55(source, "static int ArgumentEnd115(string source, int open)");
        Check(commented.All(plant => Readers101(plant) is not null)
            && skips.Contains("P10-117: // and /* */ comments", StringComparison.Ordinal),
            Label("Cuts107 reads a planted nested IndexOf with a ')' and an apostrophe in a block and a line comment"),
            string.Join("; ", commented.Select(plant => Readers101(plant) ?? "accepted")) + "; header: " + skips);
        // The class-level test is depth-aware past the class end: a line inside a method body after the class end no
        // longer reads as class level, so the P10-115 plant flips (the open assigned before it is found and its tag is
        // skipped), the same reading as the method planted inside the class; Cuts107 and TaggedCross111 state it.
        var outer = "\n    static int Outer117(string source)\n    {\n        var open = source.IndexOf('{');\n"
            + "    // P10-117: a tag inside a method body.\n    static int Inner117() => 0;\n        return " + cut
            + "open);\n    }\n";
        _ = Header55(source, "static (string Name, string[] Lines)[] Tagged105(", out var middleAt);
        var after = source + outer;
        var inside = middleAt < 0 ? source : source[..middleAt] + outer + source[middleAt..];
        var unstated = new[] { "static (string Assignment, string Read)[] Cuts107(", "static string? TaggedCross111(" }
            .Where(declaration => Header55(source, declaration) is var header
                && !(header.Contains("P10-117: lifted", StringComparison.Ordinal)
                    && header.Contains("MemberLevel117", StringComparison.Ordinal))).ToArray();
        Check(inside != source && Cuts107(after).Length == Cuts107(source).Length + 1
            && Cuts107(inside).Length == Cuts107(source).Length + 1
            && TaggedCross111(after, TaggedMembers107) is null && TaggedCross111(inside, TaggedMembers107) is null
            && unstated.Length == 0,
            Label("a planted line in a method body after the class end reads as inside a body, as inside the class"),
            "cuts after/inside: " + Cuts107(after).Length.ToString(CultureInfo.InvariantCulture) + "/"
                + Cuts107(inside).Length.ToString(CultureInfo.InvariantCulture) + "; tags after: "
                + (TaggedCross111(after, TaggedMembers107) ?? "accepted") + "; inside: "
                + (TaggedCross111(inside, TaggedMembers107) ?? "accepted") + "; unstated in: "
                + string.Join(", ", unstated));
        // The P10-113 declarations-only width pin is retired: the P10-115 whole-body pin reads every
        // RestoreWiringProblem47 body line, so the P10-113 unwrapped declarations plant is caught there.
        string[] Over(string text) => SelfBody99(text, "RestoreWiringProblem47").Split('\n')
            .Where(line => line.Length > 125).Select(line => line.Length.ToString(CultureInfo.InvariantCulture)).ToArray();
        const string Message = "not exactly one LockVerbsUnsearchable41 declaration: ";
        var unwrapped = source.Replace(
            "if (declarations != 1)\n            return " + Q + Message + Q + "\n                + ",
            "if (declarations != 1) return " + Q + Message + Q + " + ", StringComparison.Ordinal);
        var w113 = SelfBody57(source, "PlaceholderWiring113");
        Check(w113.Length > 0 && !w113.Contains("string[] Long(", StringComparison.Ordinal) && unwrapped != source
            && Over(source).Length == 0 && Over(unwrapped).Length == 1,
            Label("the P10-113 declarations-only width pin is retired; the whole-body pin finds its unwrapped plant"),
            "PlaceholderWiring113 keeps it: " + w113.Contains("string[] Long(", StringComparison.Ordinal)
                .ToString(CultureInfo.InvariantCulture) + "; planted: "
                + (unwrapped == source ? "not planted" : string.Join(", ", Over(unwrapped))));
        var p41 = SelfBody57(source, "P10_41");
        Check(p41.Contains("PlaceholderWiring117(root, Check);", StringComparison.Ordinal),
            Label("PlaceholderWiring117 is called from P10_41"), p41.Length == 0 ? "P10_41 body not found" : "");
    }

    // P10-119: the class span MemberLevel117 reads, cached for the last source read (by reference): the index of the
    // first line holding only '{', where CodeEnd47 reads that body closed (-1 when unclosed), and how many spans were
    // computed (read by PlaceholderWiring119).
    // P10-121: stated: the cache is not thread-safe and is used single-threaded (P10_41 runs its checks in sequence, one
    // call after another); it retains the last source read (this file's text or a planted copy of it) until another
    // source is read, for the rest of the run. Header55's occurrence scan reads through it too (PlaceholderWiring121).
    // P10-123: stated: it holds one source, so alternating sources recompute the span on each switch (TaggedCross111
    // over copies a, b and a again computes three spans, not two; pinned as a count in PlaceholderWiring123).
    static (string Source, int Open, int End, int Computed) classSpan119 = ("", 0, -1, 0);

    // P10-119: the class span of source, computed when source is not the one classSpan119 holds, else read from it, so
    // Cuts107 and TaggedCross111 compute it once per source, not once per member start (pinned in PlaceholderWiring119).
    static (int Open, int End) ClassSpan119(string source)
    {
        if (!ReferenceEquals(classSpan119.Source, source))
        {
            var open = source.IndexOf("\n{\n", StringComparison.Ordinal) + 1;
            classSpan119 = (source, open, open <= 0 ? -1 : CodeEnd47(source, open + 1), classSpan119.Computed + 1);
        }
        return (classSpan119.Open, classSpan119.End);
    }

    // P10-119: source pins over this file's placeholder wiring (read through SelfSource57, SelfBody57 and SelfBody99): the
    // refusal list covers the P10-117 paragraph, the P10-111, P10-113 and P10-115 class-level sentences of Cuts107 and
    // TaggedCross111 read as history, a second top-level type after the class is read as MemberLevel117 states, and the
    // class span is computed once per source; each with a plant.
    static void PlaceholderWiring119(string root, Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-119 placeholder wiring: " + what;
        if (SelfSource57(root, Check, Label("PlaceholderWiring119")) is not { } source) return;
        var contract = SelfBody57(source, "Contract47");
        var unlisted = contract.Replace(" && !BoardPlaceholder69(p117),", ",", StringComparison.Ordinal);
        Check(unlisted != contract && PlaceholderWiringProblem71(unlisted) is not null,
            Label("PlaceholderWiringProblem71 covers the P10-117 paragraph: a Contract47 body without it is refused"),
            unlisted == contract ? "not planted" : "accepted");
        var misnamed = source.Replace("extended to the P10-117 paragraph (planted in PlaceholderWiring" + "119)",
            "extended to the P10-117 paragraph (planted in PlaceholderWiring" + "117)", StringComparison.Ordinal);
        Check(misnamed != source && HeaderProblem81(misnamed) != HeaderProblem81(source),
            Label("the header P10-119 line is covered: naming PlaceholderWiring117 for the P10-117 plant is refused"),
            misnamed == source ? "not planted" : "accepted");
        // The class-level sentences of Cuts107 and TaggedCross111 read as history: neither header states the P10-115
        // class-level reading or the two closing braces closing the class in the present tense, and each stale copy
        // planted back is found (P10-123: read through History123).
        // P10-121: until P10-123 each Now text held the comment wrap (the line break and the next line's "    // " where
        // the sentence breaks), so a rewrap of one of these sentences left its pair unplanted, reported as not found
        // when planted back: it failed closed. P10-123: History123 reads them unwrapped (planted in PlaceholderWiring123).
        var history = History123(source);
        Check(history.Length == 0,
            Label("the class-level sentences of Cuts107 and TaggedCross111 read as history (stale copies planted back)"),
            string.Join("; ", history));
        // Stated limit (MemberLevel117): a second top-level type after the class is not read as a class: its opening
        // brace line reads as an open block, so its member lines are not at member level. Planted after the class end
        // (its tag is skipped, and Cuts107 looks back to the class's last member, so the open assigned in another member
        // of that type is borrowed: a cut is counted) and, as the contrast, inside the class (the tag is counted, so
        // TaggedCross111 refuses it, and no cut is counted).
        var cut = "BlockEnd45" + "(source, ";
        var members = "\n    // P10-119: a tagged member.\n    static int Tagged119() => 0;\n\n"
            + "    static int Assigns119(string source)\n    {\n        var open = source.IndexOf('{');\n"
            + "        return open;\n    }\n\n    static int Reads119(string source)\n    {\n        return " + cut
            + "open);\n    }\n";
        _ = Header55(source, "static (string Name, string[] Lines)[] Tagged105(", out var middleAt);
        var second = source + "\ninternal static class Second119\n{" + members + "}\n";
        var inside = middleAt < 0 ? source : source[..middleAt] + members + source[middleAt..];
        var level = Header55(source, "static bool MemberLevel117(string source, int at)");
        var cuts = Cuts107(source).Length;
        Check(inside != source && Cuts107(second).Length == cuts + 1 && Cuts107(inside).Length == cuts
            && TaggedCross111(second, TaggedMembers107) is null
            && (TaggedCross111(inside, TaggedMembers107) ?? "").Contains("Tagged119", StringComparison.Ordinal)
            && level.Contains("second top-level type", StringComparison.Ordinal),
            Label("stated limit: a planted second top-level type's members are not at member level (a cut is borrowed)"),
            "cuts second/inside: " + Cuts107(second).Length.ToString(CultureInfo.InvariantCulture) + "/"
                + Cuts107(inside).Length.ToString(CultureInfo.InvariantCulture) + "; tags second: "
                + (TaggedCross111(second, TaggedMembers107) ?? "accepted") + "; inside: "
                + (TaggedCross111(inside, TaggedMembers107) ?? "accepted") + "; header: " + level);
        // The class span is computed once per source: Cuts107 and TaggedCross111 over one fresh copy compute it once,
        // not once per member start, with the same readings; MemberLevel117 states the per-start cost left.
        // P10-125: the copy holds a planted BlockEnd45 read of a name assigned an IndexOf('{') open (Span125), so
        // Cuts107 really computes the span (it reads none on this file: no such read is left) and TaggedCross111 then
        // reads it from the cache.
        var fresh = source + "\n    static int Span125(string source)\n    {\n        var open = source.IndexOf('{');\n"
            + "        return " + cut + "open);\n    }\n";
        var before = classSpan119.Computed;
        var read = Cuts107(fresh).Length;
        var byCuts = classSpan119.Computed - before;
        var same = read == cuts + 1 && TaggedCross111(fresh, TaggedMembers107) is null;
        var computed = classSpan119.Computed - before;
        Check(same && byCuts == 1 && computed == 1 && level.Contains("P10-119: the class span", StringComparison.Ordinal)
            && level.Contains("per-start cost", StringComparison.Ordinal),
            Label("the class span is computed once per source (Cuts107, reading a planted cut, then TaggedCross111)"),
            "computed: " + computed.ToString(CultureInfo.InvariantCulture) + " (by Cuts107: "
                + byCuts.ToString(CultureInfo.InvariantCulture) + "); readings kept: "
                + same.ToString(CultureInfo.InvariantCulture) + "; header: " + level);
        var p41 = SelfBody57(source, "P10_41");
        Check(p41.Contains("PlaceholderWiring119(root, Check);", StringComparison.Ordinal),
            Label("PlaceholderWiring119 is called from P10_41"), p41.Length == 0 ? "P10_41 body not found" : "");
    }

    // P10-121: source pins over this file's placeholder wiring (read through SelfSource57, SelfBody57 and SelfBody99): the
    // refusal list covers the P10-119 paragraph, Header55's occurrence scan reads through MemberLevel117 and its P10-113
    // class-level sentence reads as history, classSpan119 states its single-threaded use and the source it retains, and
    // the P10-119 history pins stated their comment-wrap sensitivity until P10-123, which reads them unwrapped; each with
    // a plant (P10-125: that last sentence reworded as history, pinned in PlaceholderWiring125).
    static void PlaceholderWiring121(string root, Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-121 placeholder wiring: " + what;
        if (SelfSource57(root, Check, Label("PlaceholderWiring121")) is not { } source) return;
        var contract = SelfBody57(source, "Contract47");
        var unlisted = contract.Replace(" && !BoardPlaceholder69(p119),", ",", StringComparison.Ordinal);
        Check(unlisted != contract && PlaceholderWiringProblem71(unlisted) is not null,
            Label("PlaceholderWiringProblem71 covers the P10-119 paragraph: a Contract47 body without it is refused"),
            unlisted == contract ? "not planted" : "accepted");
        var misnamed = source.Replace("extended to the P10-119 paragraph (planted in PlaceholderWiring" + "121)",
            "extended to the P10-119 paragraph (planted in PlaceholderWiring" + "119)", StringComparison.Ordinal);
        Check(misnamed != source && HeaderProblem81(misnamed) != HeaderProblem81(source),
            Label("the header P10-121 line is covered: naming PlaceholderWiring119 for the P10-119 plant is refused"),
            misnamed == source ? "not planted" : "accepted");
        // Header55's occurrence scan reads through MemberLevel117. Planted: a copy in a method body after the class end
        // (a static local function under a code line) is skipped and the later member is read, as with the same pair
        // planted inside the class; a member right under its // header, copied later inside a literal, is read itself.
        const string Twin = "static int Twin121() => 0;";
        const string Member = "P10-121: the member.";
        var pair = "\n    static void Host121()\n    {\n        var unused = 0;\n    " + Twin + "\n    }\n\n    // "
            + Member + "\n    " + Twin + "\n";
        var copied = source + "\n    // " + Member + "\n    " + Twin + "\n\n    static readonly string Copy121 = @" + Q
            + "\n    // P10-121: a literal copy.\n    " + Twin + Q + ";\n";
        _ = Header55(source, "static (string Name, string[] Lines)[] Tagged105(", out var middleAt);
        var after = source + pair;
        var inside = middleAt < 0 ? source : source[..middleAt] + pair + source[middleAt..];
        var scan = Header55(source, "static string Header55(string source, string declaration, out int headerAt)");
        Check(inside != source && Header55(after, Twin) == Member && Header55(inside, Twin) == Member
            && Header55(copied, Twin) == Member
            && scan.Contains("P10-121: the occurrence scan reads through MemberLevel117", StringComparison.Ordinal),
            Label("Header55 skips a planted copy in a method body after the class end and reads a commented member"),
            "after: '" + Header55(after, Twin) + "'; inside: '" + Header55(inside, Twin) + "'; copied: '"
                + Header55(copied, Twin) + "'; header: " + scan);
        // Its P10-113 sentence reads as history, read unwrapped (Header55 joins the lines), so a rewrap keeps the pin:
        // the present-tense wording is not left, and planted back it is found (P10-123: planted on a source copy through
        // Unwrapped123 and read back through Header55, not on the read string).
        const string Present = "two closing braces appended close the class";
        const string History = "until P10-121, CodeEnd47 read the text before it with two closing braces appended, "
            + "which closed the class";
        const string Scanner = "static string Header55(string source, string declaration, out int headerAt)";
        var stale = Header55(Unwrapped123(source, new[] { Scanner }, History, Present), Scanner);
        Check(!scan.Contains(Present, StringComparison.OrdinalIgnoreCase) && stale != scan
            && stale.Contains(Present, StringComparison.OrdinalIgnoreCase),
            Label("the Header55 P10-113 class-level sentence reads as history (the present tense planted back is found)"),
            "header: " + scan);
        // classSpan119 states that it is used single-threaded (P10_41 runs its checks in sequence: no Parallel, Task or
        // Thread use in its body, and a planted Parallel.Invoke is found; P10-123: read through Sequential123, which
        // also finds async, await and a Task alias) and the source it retains.
        var span = Header55(source, "static (string Source, int Open, int End, int Computed) classSpan119");
        var p41 = SelfBody57(source, "P10_41");
        var parallel = p41.Replace("Contract47(root, Check);", "Parallel.Invoke(() => Contract47(root, Check));",
            StringComparison.Ordinal);
        Check(span.Contains("single-threaded", StringComparison.Ordinal)
            && span.Contains("retains the last source", StringComparison.Ordinal)
            && Sequential123(source, p41) && parallel != p41 && !Sequential123(source, parallel),
            Label("classSpan119 states its single-threaded use (P10_41 runs in sequence) and the source it retains"),
            "header: " + span + "; sequential: " + Sequential123(source, p41).ToString(CultureInfo.InvariantCulture));
        // The P10-119 history pins held the comment wrap in their Now texts until P10-123; PlaceholderWiring119 states
        // it as history (a rewrap left the pair unplanted, reported as not found: it failed closed). Planted: a
        // rewrapped Cuts107 sentence reads the same through Header55, while the wrapped text is no longer in the source.
        var rewrapped = source.Replace(Wrapped125,
            "(until P10-117, two closing braces appended closed\n    // the class), so such a line inside",
            StringComparison.Ordinal);
        const string Reader107 = "static (string Assignment, string Read)[] Cuts107(";
        var w119 = SelfBody57(source, "PlaceholderWiring119");
        Check(w119.Contains("P10-121: until P10-123 each Now text held the comment wrap", StringComparison.Ordinal)
            && w119.Contains("failed closed", StringComparison.Ordinal) && rewrapped != source
            && !rewrapped.Contains(Wrapped125, StringComparison.Ordinal)
            && Header55(rewrapped, Reader107) == Header55(source, Reader107),
            Label("the P10-119 history pins state their comment-wrap sensitivity as history (a rewrap is planted)"),
            "stated: " + w119.Contains("comment wrap", StringComparison.Ordinal).ToString(CultureInfo.InvariantCulture)
                + "; rewrapped: " + (rewrapped == source ? "not planted" : Header55(rewrapped, Reader107)));
        Check(p41.Contains("PlaceholderWiring121(root, Check);", StringComparison.Ordinal),
            Label("PlaceholderWiring121 is called from P10_41"), p41.Length == 0 ? "P10_41 body not found" : "");
    }

    // P10-123: source with now replaced by then in the header comment of the first of declarations whose header holds
    // it (Header55 gives where that header starts), or source itself when no such header holds now. now is read
    // unwrapped, as Header55 joins the lines: each space in it matches spaces or a comment wrap (a line break and the
    // next line's // with its indent), so a rewrap keeps the match; then is planted on one line. History123 and
    // PlaceholderWiring121 plant with it on a source copy, read back through Header55 (planted in PlaceholderWiring123).
    static string Unwrapped123(string source, string[] declarations, string now, string then)
    {
        var pattern = string.Join(@"(?:[ \t]+|[ \t]*\n[ \t]*//[ \t]*)",
            now.Split(' ').Select(System.Text.RegularExpressions.Regex.Escape));
        foreach (var declaration in declarations)
        {
            _ = Header55(source, declaration, out var at);
            var end = at < 0 ? -1 : source.IndexOf("\n    " + declaration, at, StringComparison.Ordinal);
            if (end < 0) continue;
            var found = System.Text.RegularExpressions.Regex.Match(source[at..end], pattern);
            if (found.Success) return source[..(at + found.Index)] + then + source[(at + found.Index + found.Length)..];
        }
        return source;
    }

    // P10-123: true when body holds no Parallel, Task, ValueTask, Thread or ThreadPool use (a member access, a generic
    // argument or a new), no async or await, and no such use of a name that source aliases to System.Threading or a
    // type in it (a using alias, planted in PlaceholderWiring123); the P10-121 Sequential pin of P10_41 reads through
    // it. Stated reach: body is read as text (a literal or comment holding one of these words counts), and only body:
    // a method it calls that starts a thread or awaits is not read, nor a global using alias in another file.
    // P10-125: a using static import of System.Threading or a type in it (planted: using static
    // System.Threading.Tasks.Task;, whose Run is then called unqualified) reads every body as not sequential: it fails
    // closed. An alias to one of these names unqualified counts too (planted: using T = Task; behind using
    // System.Threading.Tasks;). A comment holding await still counts (planted, read as pinned in PlaceholderWiring125).
    static bool Sequential123(string source, string body)
    {
        const string Names = "Parallel|Task|ValueTask|Thread|ThreadPool";
        if (System.Text.RegularExpressions.Regex.IsMatch(source,
                @"(?m)^[ \t]*(?:global[ \t]+)?using[ \t]+static[ \t]+(?:global::)?System\.Threading\b"))
            return false;
        var aliases = System.Text.RegularExpressions.Regex.Matches(source,
                @"(?m)^[ \t]*(?:global[ \t]+)?using[ \t]+(\w+)[ \t]*=[ \t]*(?:global::)?(?:System\.Threading\b|(?:"
                    + Names + @")\b)")
            .Select(alias => alias.Groups[1].Value);
        var names = string.Join("|", new[] { Names }.Concat(aliases));
        return !System.Text.RegularExpressions.Regex.IsMatch(body,
            @"\b(?:" + names + @")\s*[.<]|\bnew\s+(?:" + names + @")\b|\b(?:async|await)\b");
    }

    // P10-123: the class-level history pins PlaceholderWiring119 reads, over source: each present-tense sentence left in
    // the Cuts107 and TaggedCross111 headers (read through Header55), then each history sentence that, planted back to
    // the present tense, is not found; empty when all hold. The Now texts are unwrapped and planted through
    // Unwrapped123 on a source copy, so a rewrap keeps the pins; a reworded sentence leaves its pair unplanted,
    // reported as not found: it fails closed (both planted in PlaceholderWiring123).
    static string[] History123(string source)
    {
        var readers = new[] { "static (string Assignment, string Read)[] Cuts107(", "static string? TaggedCross111(" };
        var phrases = new[] { "stated: a line inside a method body after the class end reads as class level",
            "two closing braces appended close the class" };
        string[] Stale(string text) => readers.SelectMany(declaration => phrases
            .Where(phrase => Header55(text, declaration).Contains(phrase, StringComparison.OrdinalIgnoreCase))
            .Select(phrase => "stale: " + phrase + " (" + declaration + ")")).ToArray();
        var history = new[]
        {
            (Now: "(until P10-117, two closing braces appended closed the class), so such a line inside",
                Then: "(two closing braces appended close the class), so such a line inside"),
            (Now: "Until P10-117, a line inside a method body after the class end read as class level",
                Then: "Stated: a line inside a method body after the class end reads as class level"),
            (Now: "(until P10-117, two closing braces appended closed the class, as in Cuts107)",
                Then: "(two closing braces appended close the class, as in Cuts107)"),
            (Now: "P10-115: until P10-117, a line inside a method body after the class end read as class level",
                Then: "P10-115: stated: a line inside a method body after the class end reads as class level"),
        };
        var missed = history.Where(pair => Unwrapped123(source, readers, pair.Now, pair.Then) is var planted
            && (planted == source || Stale(planted).Length == 0))
            .Select(pair => "not found when planted back: " + pair.Then);
        return Stale(source).Concat(missed).ToArray();
    }

    // P10-123: source pins over this file's placeholder wiring (read through SelfSource57, SelfBody57 and SelfBody99): the
    // refusal list covers the P10-121 paragraph, the P10-119 history pins read unwrapped text (History123 passes on a
    // rewrapped copy and still fails closed on a reworded one), the Header55 present-tense plant is made on a source copy
    // (Unwrapped123), Sequential123 finds async, await and a Task alias, and the classSpan119 recompute on alternating
    // sources is pinned as a count; each with a plant.
    static void PlaceholderWiring123(string root, Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-123 placeholder wiring: " + what;
        if (SelfSource57(root, Check, Label("PlaceholderWiring123")) is not { } source) return;
        var contract = SelfBody57(source, "Contract47");
        var unlisted = contract.Replace(" && !BoardPlaceholder69(p121),", ",", StringComparison.Ordinal);
        Check(unlisted != contract && PlaceholderWiringProblem71(unlisted) is not null,
            Label("PlaceholderWiringProblem71 covers the P10-121 paragraph: a Contract47 body without it is refused"),
            unlisted == contract ? "not planted" : "accepted");
        var misnamed = source.Replace("extended to the P10-121 paragraph (planted in PlaceholderWiring" + "123)",
            "extended to the P10-121 paragraph (planted in PlaceholderWiring" + "121)", StringComparison.Ordinal);
        Check(misnamed != source && HeaderProblem81(misnamed) != HeaderProblem81(source),
            Label("the header P10-123 line is covered: naming PlaceholderWiring121 for the P10-121 plant is refused"),
            misnamed == source ? "not planted" : "accepted");
        // The P10-119 history pins read unwrapped text: PlaceholderWiring119 reads them through History123, which passes
        // on this file and on a copy with a Cuts107 sentence rewrapped (the wrapped text gone), while a copy with that
        // sentence reworded is still reported as not found (it fails closed).
        var rewrapped = source.Replace(Wrapped125,
            "(until P10-117, two closing braces appended closed\n    // the class), so such a line inside",
            StringComparison.Ordinal);
        var reworded = source.Replace(Wrapped125, Wrapped125.Replace("closed the", "shut the", StringComparison.Ordinal),
            StringComparison.Ordinal);
        var w119 = SelfBody57(source, "PlaceholderWiring119");
        Check(History123(source).Length == 0 && rewrapped != source
            && !rewrapped.Contains(Wrapped125, StringComparison.Ordinal)
            && History123(rewrapped).Length == 0 && reworded != source && History123(reworded).Length == 1
            && w119.Contains("History123(source)", StringComparison.Ordinal),
            Label("the P10-119 history pins read unwrapped text (a rewrapped copy passes, a reworded one fails closed)"),
            "source: " + string.Join("; ", History123(source)) + "; rewrapped: " + string.Join("; ", History123(rewrapped))
                + "; reworded: " + string.Join("; ", History123(reworded)));
        // The Header55 present-tense plant of PlaceholderWiring121 is made on a source copy through Unwrapped123 and read
        // back through Header55, not on the read string: the history sentence is wrapped in the source, so a plain
        // Replace leaves the copy unplanted.
        const string Scan55 = "static string Header55(string source, string declaration, out int headerAt)";
        const string History55 = "until P10-121, CodeEnd47 read the text before it with two closing braces appended, "
            + "which closed the class";
        const string Present55 = "two closing braces appended close the class";
        var planted55 = Unwrapped123(source, new[] { Scan55 }, History55, Present55);
        var w121 = SelfBody57(source, "PlaceholderWiring121");
        Check(planted55 != source && Header55(planted55, Scan55).Contains(Present55, StringComparison.Ordinal)
            && source.Replace(History55, Present55, StringComparison.Ordinal) == source
            && w121.Contains("Unwrapped123(source, ", StringComparison.Ordinal)
            && !w121.Contains("scan.Replace(", StringComparison.Ordinal),
            Label("the Header55 present-tense plant is made on a source copy (Unwrapped123), read back through Header55"),
            "planted: " + (planted55 == source ? "not planted" : Header55(planted55, Scan55)) + "; PlaceholderWiring121 "
                + "plants on the read string: " + w121.Contains("scan.Replace(", StringComparison.Ordinal)
                .ToString(CultureInfo.InvariantCulture));
        // Sequential123 (the P10-121 Sequential pin, shared) finds await, an async lambda and a planted Task alias (a
        // using alias in the source, its use in the body); P10_41's body reads as sequential, and its reach is stated.
        var p41 = SelfBody57(source, "P10_41");
        const string Call = "Contract47(root, Check);";
        var awaited = p41.Replace(Call, "await Contract47Async(root, Check);", StringComparison.Ordinal);
        var lambda = p41.Replace(Call, "Invoke123(async () => Contract47(root, Check));", StringComparison.Ordinal);
        var aliased = "using Work123 = System.Threading.Tasks.Task;\n" + source;
        var aliasRun = p41.Replace(Call, "Work123.Run(() => Contract47(root, Check)).Wait();", StringComparison.Ordinal);
        var reach = Header55(source, "static bool Sequential123(string source, string body)");
        Check(Sequential123(source, p41) && Sequential123(aliased, p41) && awaited != p41 && !Sequential123(source, awaited)
            && !Sequential123(source, lambda) && !Sequential123(aliased, aliasRun) && Sequential123(source, aliasRun)
            && reach.Contains("Stated reach", StringComparison.Ordinal)
            && w121.Contains("Sequential123(source, p41)", StringComparison.Ordinal)
            && !w121.Contains("bool Sequential(", StringComparison.Ordinal),
            Label("Sequential123 finds a planted await, async lambda and Task alias, and states its reach"),
            "await: " + Sequential123(source, awaited).ToString(CultureInfo.InvariantCulture) + "; async: "
                + Sequential123(source, lambda).ToString(CultureInfo.InvariantCulture) + "; alias: "
                + Sequential123(aliased, aliasRun).ToString(CultureInfo.InvariantCulture) + "; header: " + reach);
        // classSpan119 holds one source, so alternating sources recompute the span on each switch: TaggedCross111 over
        // copies a, b and a again computes three spans (not two), with the same readings; its header states it. (Cuts107
        // reads no span on this file: it reads MemberLevel117 only at a BlockEnd45 read of a name, and none is left.)
        var first = source + "\n";
        var second = source + "\n\n";
        var before = classSpan119.Computed;
        var readings = new[] { first, second, first }.Select(copy => TaggedCross111(copy, TaggedMembers107)).ToArray();
        var alternated = classSpan119.Computed - before;
        var span = Header55(source, "static (string Source, int Open, int End, int Computed) classSpan119");
        Check(alternated == 3 && readings.All(reading => reading is null)
            && span.Contains("alternating sources", StringComparison.Ordinal),
            Label("classSpan119 recomputes on alternating sources (a, b, a: three spans), and its header states it"),
            "computed: " + alternated.ToString(CultureInfo.InvariantCulture) + "; header: " + span);
        Check(p41.Contains("PlaceholderWiring123(root, Check);", StringComparison.Ordinal),
            Label("PlaceholderWiring123 is called from P10_41"), p41.Length == 0 ? "P10_41 body not found" : "");
    }

    // P10-125: the wrapped Cuts107 history sentence that PlaceholderWiring121 and PlaceholderWiring123 rewrap, shared so
    // the two plants cannot drift apart (a local copy that no longer matches is planted in PlaceholderWiring125).
    const string Wrapped125 = "(until P10-117, two closing braces appended closed the\n    // class), so such a line "
        + "inside";

    // P10-125: source pins over this file's placeholder wiring (read through SelfSource57, SelfBody57 and SelfBody99): the
    // refusal list covers the P10-123 paragraph, the PlaceholderWiring121 header states the P10-119 wrap sensitivity as
    // history, PlaceholderWiring121 and PlaceholderWiring123 rewrap one shared sentence (Wrapped125), and Sequential123
    // reads a commented await, a using static import and a short Task alias; each with a plant.
    static void PlaceholderWiring125(string root, Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-125 placeholder wiring: " + what;
        if (SelfSource57(root, Check, Label("PlaceholderWiring125")) is not { } source) return;
        var contract = SelfBody57(source, "Contract47");
        var unlisted = contract.Replace(" && !BoardPlaceholder69(p123),", ",", StringComparison.Ordinal);
        Check(unlisted != contract && PlaceholderWiringProblem71(unlisted) is not null,
            Label("PlaceholderWiringProblem71 covers the P10-123 paragraph: a Contract47 body without it is refused"),
            unlisted == contract ? "not planted" : "accepted");
        var misnamed = source.Replace("extended to the P10-123 paragraph (planted in PlaceholderWiring" + "125)",
            "extended to the P10-123 paragraph (planted in PlaceholderWiring" + "123)", StringComparison.Ordinal);
        Check(misnamed != source && HeaderProblem81(misnamed) != HeaderProblem81(source),
            Label("the header P10-125 line is covered: naming PlaceholderWiring123 for the P10-123 plant is refused"),
            misnamed == source ? "not planted" : "accepted");
        // The PlaceholderWiring121 header states the P10-119 wrap sensitivity as history: the present-tense sentence is
        // gone from its unwrapped reading (Header55), and planted back on a source copy (Unwrapped123) it is found.
        const string Own121 = "static void PlaceholderWiring121(string root, Action<bool, string, string> Check)";
        const string Present121 = "the P10-119 history pins state their comment-wrap sensitivity";
        const string Then121 = "the P10-119 history pins stated their comment-wrap sensitivity until P10-123";
        var header121 = Header55(source, Own121);
        var back121 = Header55(Unwrapped123(source, new[] { Own121 }, Then121, Present121), Own121);
        Check(header121.Contains(Then121, StringComparison.Ordinal)
            && !header121.Contains(Present121, StringComparison.Ordinal)
            && back121 != header121 && back121.Contains(Present121, StringComparison.Ordinal),
            Label("the PlaceholderWiring121 header states the wrap sensitivity as history (the stale wording planted back "
                + "is found)"),
            "header: " + header121 + "; planted back: " + back121);
        // PlaceholderWiring121 and PlaceholderWiring123 rewrap one shared sentence: Wrapped125 is in this file (the
        // Cuts107 header holds it), neither method holds its own Wrapped constant and both read Wrapped125; a local copy
        // that no longer matches it, planted in PlaceholderWiring121, is found.
        string[] Local(string text) => new[] { "PlaceholderWiring121", "PlaceholderWiring123" }
            .Where(name => SelfBody57(text, name) is var body && (body.Length == 0
                || body.Contains("const string Wrapped =", StringComparison.Ordinal)
                || !body.Contains("Wrapped125", StringComparison.Ordinal))).ToArray();
        var w121 = SelfBody57(source, "PlaceholderWiring121");
        var drifted = w121.Length == 0 ? source : source.Replace(w121, w121
            .Replace("Wrapped125", "Wrapped", StringComparison.Ordinal)
            .Replace("        var rewrapped = ", "        const string Wrapped = " + Q
                + "(until P10-117, two closing braces shut the class)" + Q + ";\n        var rewrapped = ",
                StringComparison.Ordinal), StringComparison.Ordinal);
        Check(source.Contains(Wrapped125, StringComparison.Ordinal) && Local(source).Length == 0 && drifted != source
            && Local(drifted).SequenceEqual(new[] { "PlaceholderWiring121" }, StringComparer.Ordinal),
            Label("PlaceholderWiring121 and PlaceholderWiring123 rewrap the shared Wrapped125 (a drifted local copy is "
                + "found)"),
            "not shared in: " + string.Join(", ", Local(source)) + "; drifted: " + string.Join(", ", Local(drifted)));
        // Sequential123 reads a comment holding await as a use (the body is read as text, as its header states), fails
        // closed on a using static import of System.Threading or a type in it (its members are then called
        // unqualified), and reads a short alias to Task behind a using of System.Threading.Tasks as an alias.
        var p41 = SelfBody57(source, "P10_41");
        const string Call = "Contract47(root, Check);";
        var commented = p41.Replace(Call, "// await nothing: the checks run in sequence.\n        " + Call,
            StringComparison.Ordinal);
        var imported = "using static System.Threading.Tasks.Task;\n" + source;
        var bare = p41.Replace(Call, "Run(() => Contract47(root, Check)).Wait();", StringComparison.Ordinal);
        var aliased = "using System.Threading.Tasks;\nusing T = Task;\n" + source;
        var shortRun = p41.Replace(Call, "T.Run(() => Contract47(root, Check)).Wait();", StringComparison.Ordinal);
        var reach = Header55(source, "static bool Sequential123(string source, string body)");
        Check(commented != p41 && !Sequential123(source, commented)
            && reach.Contains("a literal or comment holding one of these words counts", StringComparison.Ordinal),
            Label("Sequential123 reads a planted comment holding await as a use (read as text, as stated)"),
            "commented: " + Sequential123(source, commented).ToString(CultureInfo.InvariantCulture) + "; header: "
                + reach);
        Check(bare != p41 && Sequential123(source, bare) && !Sequential123(imported, bare) && !Sequential123(imported, p41)
            && reach.Contains("using static", StringComparison.Ordinal),
            Label("Sequential123 fails closed on a planted using static System.Threading.Tasks.Task (unqualified Run)"),
            "imported, Run: " + Sequential123(imported, bare).ToString(CultureInfo.InvariantCulture)
                + "; imported, P10_41: " + Sequential123(imported, p41).ToString(CultureInfo.InvariantCulture)
                + "; header: " + reach);
        Check(shortRun != p41 && Sequential123(source, shortRun) && Sequential123(aliased, p41)
            && !Sequential123(aliased, shortRun) && reach.Contains("using T = Task", StringComparison.Ordinal),
            Label("Sequential123 finds a planted short alias (using T = Task behind using System.Threading.Tasks)"),
            "aliased, T.Run: " + Sequential123(aliased, shortRun).ToString(CultureInfo.InvariantCulture) + "; header: "
                + reach);
        Check(p41.Contains("PlaceholderWiring125(root, Check);", StringComparison.Ordinal),
            Label("PlaceholderWiring125 is called from P10_41"), p41.Length == 0 ? "P10_41 body not found" : "");
    }

    // P10-47: the contract wording (docs/contracts/module-contracts.md, the P10-35.. section): the P10-45 paragraph cites
    // its green run and the P10-47 paragraph states the scanner,
    // declaration and wiring results (as the P3-34 paragraph check).
    static void Contract47(string root, Action<bool, string, string> Check)
    {
        string contracts;
        try { contracts = File.ReadAllText(Path.Combine(root, "docs", "contracts", "module-contracts.md")).Replace("\r\n", "\n", StringComparison.Ordinal); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Check(false, "P10-47 contract: docs/contracts/module-contracts.md is readable", error.Message); return; }
        var heading = contracts.IndexOf("## MCP and CLI paths under an unsearchable working directory: remainder and the macOS gap (P10-35", StringComparison.Ordinal);
        var next = heading < 0 ? -1 : contracts.IndexOf("\n## ", heading + 1, StringComparison.Ordinal);
        var section = heading < 0 ? "" : next < 0 ? contracts[heading..] : contracts[heading..next];
        string Paragraph(string start)
        {
            var at = section.IndexOf("\n" + start, StringComparison.Ordinal);
            if (at < 0) return "";
            var end = section.IndexOf('\n', at + 1);
            return end < 0 ? section[(at + 1)..] : section[(at + 1)..end];
        }
        var p45 = Paragraph("P10-45 (test tidy");
        Check(p45.Contains("red 45521954740", StringComparison.Ordinal) && p45.Contains("green 45524195217", StringComparison.Ordinal) && p45.Contains("STAYS RECORDED AS CODE READING ONLY", StringComparison.Ordinal),
            "P10-47 contract: the P10-45 paragraph cites red 45521954740 and green 45524195217 and keeps the file-tool reach record", section.Length == 0 ? "section not found" : p45.Length == 0 ? "P10-45 paragraph not found" : p45);
        var p47 = Paragraph("P10-47 (test tidy");
        Check(p47.Contains("C# 11 raw", StringComparison.Ordinal) && p47.Contains("interpolation holes", StringComparison.Ordinal) && p47.Contains("parameter default", StringComparison.Ordinal)
            && p47.Contains("only the locked call", StringComparison.Ordinal) && p47.Contains("green 45524195217", StringComparison.Ordinal),
            "P10-47 contract: the P10-47 paragraph states raw literals, interpolation holes, parameter defaults with calls and the restore wiring pin", section.Length == 0 ? "section not found" : p47.Length == 0 ? "P10-47 paragraph not found" : p47);
        // P10-49: the P10-45 paragraph points to the P10-47 raw-literal support, the P10-47 paragraph cites its green run,
        // and the P10-49 paragraph states the format clause, string defaults and the $$ closing run.
        Check(p45.Contains("P10-47 adds raw-literal support", StringComparison.Ordinal),
            "P10-49 contract: the P10-45 paragraph cross-references the P10-47 raw-literal support", section.Length == 0 ? "section not found" : p45.Length == 0 ? "P10-45 paragraph not found" : p45);
        Check(p47.Contains("green 45585771329", StringComparison.Ordinal),
            "P10-49 contract: the P10-47 paragraph cites green 45585771329", section.Length == 0 ? "section not found" : p47.Length == 0 ? "P10-47 paragraph not found" : p47);
        var p49 = Paragraph("P10-49 (test tidy");
        Check(p49.Contains("format clause", StringComparison.Ordinal) && p49.Contains("string or char default", StringComparison.Ordinal) && p49.Contains("closing brace run", StringComparison.Ordinal)
            && p49.Contains("variable names", StringComparison.Ordinal) && p49.Contains("green 45585771329", StringComparison.Ordinal),
            "P10-49 contract: the P10-49 paragraph states format clauses, string or char defaults, the $$ closing brace run and the wiring pin's variable names",
            section.Length == 0 ? "section not found" : p49.Length == 0 ? "P10-49 paragraph not found" : p49);
        // P10-57: the heading pin follows the heading (P10-51 listed P10-47, P10-49 and P10-51; P10-57 adds P10-53, P10-55,
        // P10-57; P10-59 adds P10-59; P10-61 adds P10-61; P10-63 adds P10-63; P10-65 adds P10-65; P10-67 adds P10-67; P10-69
        // adds P10-69; P10-71 adds P10-71; P10-73 adds P10-73; P10-75 adds P10-75; P10-77 adds P10-77; P10-79 adds P10-79;
        // P10-81 adds P10-81; P10-83 adds P10-83; P10-85 adds P10-85; P10-87 adds P10-87; P10-89 adds P10-89; P10-91 adds
        // P10-91; P10-93 adds P10-93; P10-95 adds P10-95; P10-97 adds P10-97; P10-99 adds P10-99;
        // P10-101 adds P10-101; P10-103 adds P10-103; P10-105 adds P10-105; P10-107 adds P10-107;
        // P10-109 adds P10-109; P10-111 adds P10-111; P10-113 adds P10-113;
        // P10-115 adds P10-115; P10-117 adds P10-117; P10-119 adds P10-119; P10-121 adds P10-121;
        // P10-123 adds P10-123; P10-125 adds P10-125).
        Check(section.Contains("(P10-35, P10-37, P10-39, P10-41, P10-43, P10-45, P10-47, P10-49, P10-51, P10-53, P10-55, "
            + "P10-57, P10-59, P10-61, P10-63, P10-65, P10-67, P10-69, P10-71, P10-73, P10-75, P10-77, P10-79, "
            + "P10-81, P10-83, P10-85, P10-87, P10-89, P10-91, P10-93, P10-95, P10-97, P10-99, P10-101, P10-103, "
            + "P10-105, P10-107, P10-109, P10-111, P10-113, P10-115, P10-117, P10-119, P10-121, P10-123, P10-125)",
            StringComparison.Ordinal),
            "P10-125 contract: the section heading lists P10-47 through P10-125",
            section.Length == 0 ? "section not found" : section[..section.IndexOf('\n')]);
        // P10-51: the P10-49 paragraph cites its green run and the P10-51 paragraph states the LockVerbs47 literals, the raw
        // hole brace runs and the hole-only parenthesis count.
        Check(p49.Contains("green 45665616001", StringComparison.Ordinal),
            "P10-51 contract: the P10-49 paragraph cites green 45665616001", section.Length == 0 ? "section not found" : p49.Length == 0 ? "P10-49 paragraph not found" : p49);
        var p51 = Paragraph("P10-51 (test tidy");
        Check(p51.Contains("string and char literals", StringComparison.Ordinal) && p51.Contains("brace run", StringComparison.Ordinal) && p51.Contains("twice the dollars", StringComparison.Ordinal)
            && p51.Contains("only inside holes", StringComparison.Ordinal) && p51.Contains("green 45665616001", StringComparison.Ordinal),
            "P10-51 contract: the P10-51 paragraph states the lock-verb declaration literals, the raw hole brace runs and the hole-only parenthesis count",
            section.Length == 0 ? "section not found" : p51.Length == 0 ? "P10-51 paragraph not found" : p51);
        // P10-53: the P10-51 paragraph cites its green run (not the branch-head placeholder), states that the interpolated
        // string default limit applies to LockVerbs47, and cross-references the P10-53 content closing brace run check.
        Check(p51.Contains("green 45742797443", StringComparison.Ordinal) && !p51.Contains("branch head", StringComparison.Ordinal),
            "P10-53 contract: the P10-51 paragraph cites green 45742797443 instead of the branch-head placeholder", section.Length == 0 ? "section not found" : p51.Length == 0 ? "P10-51 paragraph not found" : p51);
        Check(p51.Contains("interpolated string default", StringComparison.Ordinal) && p51.Contains("applies to `LockVerbs47`", StringComparison.Ordinal)
            && p51.Contains("P10-53 adds", StringComparison.Ordinal) && p51.Contains("content closing brace run", StringComparison.Ordinal),
            "P10-53 contract: the P10-51 paragraph states the interpolated string default limit for LockVerbs47 and the P10-53 content closing brace run check",
            section.Length == 0 ? "section not found" : p51.Length == 0 ? "P10-51 paragraph not found" : p51);
        // P10-55: an own paragraph cites the P10-53 runs and states the non-raw lone closing brace check (CS8086), the
        // LockVerbsSelfTest51 call from P10_41 and the brace-run rules in the BlockEnd45 and CodeEnd47 header comments.
        var p55 = Paragraph("P10-55 (test tidy");
        Check(p55.Contains("P10-53", StringComparison.Ordinal) && p55.Contains("red 45796442159", StringComparison.Ordinal) && p55.Contains("green 45799117237", StringComparison.Ordinal),
            "P10-55 contract: the P10-55 paragraph cites the P10-53 red 45796442159 and green 45799117237", section.Length == 0 ? "section not found" : p55.Length == 0 ? "P10-55 paragraph not found" : p55);
        Check(p55.Contains("lone closing brace", StringComparison.Ordinal) && p55.Contains("CS8086", StringComparison.Ordinal) && p55.Contains("`LockVerbsSelfTest51`", StringComparison.Ordinal)
            && p55.Contains("header comments", StringComparison.Ordinal),
            "P10-55 contract: the P10-55 paragraph states the non-raw lone closing brace check, the LockVerbsSelfTest51 call and the header comments",
            section.Length == 0 ? "section not found" : p55.Length == 0 ? "P10-55 paragraph not found" : p55);
        // P10-57: the P10-55 paragraph cites its red and green runs (not the branch-head placeholder), and an own paragraph
        // states the format clause brace run rule (measured by a compiled probe) and the shared self reader.
        Check(p55.Contains("red 45871847213", StringComparison.Ordinal) && p55.Contains("green 45873810186", StringComparison.Ordinal) && !p55.Contains("branch head", StringComparison.Ordinal),
            "P10-57 contract: the P10-55 paragraph cites red 45871847213 and green 45873810186 instead of the branch-head placeholder", section.Length == 0 ? "section not found" : p55.Length == 0 ? "P10-55 paragraph not found" : p55);
        var p57 = Paragraph("P10-57 (test tidy");
        Check(p57.Contains("format clause", StringComparison.Ordinal) && p57.Contains("first closing brace", StringComparison.Ordinal) && p57.Contains("compiled probe", StringComparison.Ordinal)
            && p57.Contains("`SelfSource57`", StringComparison.Ordinal) && p57.Contains("RevitCommandDeadlineTests.cs", StringComparison.Ordinal),
            "P10-57 contract: the P10-57 paragraph states the format clause brace run rule, its compiled probe and the shared self reader",
            section.Length == 0 ? "section not found" : p57.Length == 0 ? "P10-57 paragraph not found" : p57);
        // P10-59: the P10-57 paragraph cites its red and green runs (not the board placeholder), and an own paragraph states
        // the raw format clause probe, the non-raw format clause quote
        // and backslash rule, SelfBody57 and the CRLF normalisation.
        Check(p57.Contains("red 45925500111", StringComparison.Ordinal) && p57.Contains("green 45927562052", StringComparison.Ordinal) && !BoardPlaceholder69(p57),
            "P10-59 contract: the P10-57 paragraph cites red 45925500111 and green 45927562052 instead of the board placeholder (P10-71: in any case or wording)", section.Length == 0 ? "section not found" : p57.Length == 0 ? "P10-57 paragraph not found" : p57);
        var p59 = Paragraph("P10-59 (test tidy");
        Check(p59.Contains("raw", StringComparison.Ordinal) && p59.Contains("format clause", StringComparison.Ordinal) && p59.Contains("compiled probe", StringComparison.Ordinal)
            && p59.Contains("backslash", StringComparison.Ordinal) && p59.Contains("lone quote", StringComparison.Ordinal) && p59.Contains("`SelfBody57`", StringComparison.Ordinal)
            && p59.Contains("`static void`", StringComparison.Ordinal) && p59.Contains("CRLF", StringComparison.Ordinal) && p59.Contains("`RestoreWiring47`", StringComparison.Ordinal)
            && p59.Contains("`LockVerbsSelfTest51`", StringComparison.Ordinal) && p59.Contains("red 45978008183", StringComparison.Ordinal),
            "P10-59 contract: the P10-59 paragraph states the raw format clause probe, the non-raw format clause quote and backslash rule, the SelfBody57 assumptions and the CRLF normalisation, and cites red 45978008183",
            section.Length == 0 ? "section not found" : p59.Length == 0 ? "P10-59 paragraph not found" : p59);
        // P10-61: the P10-59 paragraph cites its green run (not the board placeholder) and keeps its raw format clause limit
        // sentence, now cross-referenced to the P10-61 quote check, and an own paragraph states the raw format clause quote
        // refusal (measured by a failed build) and the global:: format colon (measured by a compiled probe).
        Check(p59.Contains("green 45981439537", StringComparison.Ordinal) && !BoardPlaceholder69(p59),
            "P10-61 contract: the P10-59 paragraph cites green 45981439537 instead of the board placeholder (P10-71: in any case or wording)", section.Length == 0 ? "section not found" : p59.Length == 0 ? "P10-59 paragraph not found" : p59);
        // P10-63: the P10-61 pin of the P10-59 raw format clause limit sentence follows its rewording as a lifted limit
        // (past tense, lifted by P10-61); deleting the sentence still fails, and the old present-tense wording is refused.
        Check(p59.Contains("Stated limit, lifted by P10-61: a raw format clause was read to its first closing brace without a quote check", StringComparison.Ordinal)
            && !p59.Contains("is still read to its first closing brace without a quote check", StringComparison.Ordinal),
            "P10-63 contract: the P10-59 paragraph states its raw format clause limit as lifted by P10-61, not in the present tense", section.Length == 0 ? "section not found" : p59.Length == 0 ? "P10-59 paragraph not found" : p59);
        var p61 = Paragraph("P10-61 (test tidy");
        Check(p61.Contains("raw format clause", StringComparison.Ordinal) && p61.Contains("CS8076", StringComparison.Ordinal) && p61.Contains("46467918559", StringComparison.Ordinal) && p61.Contains("`FormatEnd59`", StringComparison.Ordinal)
            && p61.Contains("`global::`", StringComparison.Ordinal) && p61.Contains("format colon", StringComparison.Ordinal) && p61.Contains("compiled probe", StringComparison.Ordinal)
            && p61.Contains("`ScopingSelfTest61`", StringComparison.Ordinal) && p61.Contains("P1-41", StringComparison.Ordinal) && p61.Contains("red 46469546362", StringComparison.Ordinal),
            "P10-61 contract: the P10-61 paragraph states the raw format clause quote refusal (measured by the build) and the global:: format colon (compiled probe), and cites red 46469546362",
            section.Length == 0 ? "section not found" : p61.Length == 0 ? "P10-61 paragraph not found" : p61);
        // P10-63: the P10-61 paragraph cites its green run (not the board placeholder), and an own paragraph states the
        // lifted limit wording.
        Check(p61.Contains("green 46472482673", StringComparison.Ordinal) && !BoardPlaceholder69(p61),
            "P10-63 contract: the P10-61 paragraph cites green 46472482673 instead of the board placeholder (P10-71: in any case or wording)", section.Length == 0 ? "section not found" : p61.Length == 0 ? "P10-61 paragraph not found" : p61);
        var p63 = Paragraph("P10-63 (test tidy");
        Check(p63.Contains("green 46472482673", StringComparison.Ordinal) && p63.Contains("lifted limit", StringComparison.Ordinal) && p63.Contains("present tense", StringComparison.Ordinal)
            && p63.Contains("red 46572008131", StringComparison.Ordinal),
            "P10-63 contract: the P10-63 paragraph states the P10-61 green pin and the lifted limit wording, and cites red 46572008131",
            section.Length == 0 ? "section not found" : p63.Length == 0 ? "P10-63 paragraph not found" : p63);
        // P10-65: the P10-63 paragraph cites its green run (not the board placeholder), the P10-59 cross-reference to the
        // P10-61 quote check is in the past tense (the present-tense one is refused), and an own paragraph states both.
        // P10-69: the placeholder refusal for the P10-63..P10-67 paragraphs is BoardPlaceholder69 (any case, reworded).
        Check(p63.Contains("green 46575217357", StringComparison.Ordinal) && !BoardPlaceholder69(p63),
            "P10-65 contract: the P10-63 paragraph cites green 46575217357 instead of the board placeholder (P10-69: in any case or wording)", section.Length == 0 ? "section not found" : p63.Length == 0 ? "P10-63 paragraph not found" : p63);
        Check(p59.Contains("without a quote check (P10-61 added the quote check).", StringComparison.Ordinal) && !p59.Contains("(P10-61 adds the quote check)", StringComparison.Ordinal),
            "P10-65 contract: the P10-59 paragraph cross-references the P10-61 quote check in the past tense, not as 'adds'", section.Length == 0 ? "section not found" : p59.Length == 0 ? "P10-59 paragraph not found" : p59);
        var p65 = Paragraph("P10-65 (test tidy");
        Check(p65.Contains("green 46575217357", StringComparison.Ordinal) && p65.Contains("(P10-61 added the quote check)", StringComparison.Ordinal) && p65.Contains("past tense", StringComparison.Ordinal)
            && p65.Contains("red 46641088006", StringComparison.Ordinal),
            "P10-65 contract: the P10-65 paragraph states the P10-63 green pin and the past tense quote check cross-reference, and cites red 46641088006",
            section.Length == 0 ? "section not found" : p65.Length == 0 ? "P10-65 paragraph not found" : p65);
        // P10-67: the P10-65 paragraph cites its green run (not the board placeholder), and an own paragraph states it.
        Check(p65.Contains("green 46644308920", StringComparison.Ordinal) && !BoardPlaceholder69(p65),
            "P10-67 contract: the P10-65 paragraph cites green 46644308920 instead of the board placeholder (P10-69: in any case or wording)", section.Length == 0 ? "section not found" : p65.Length == 0 ? "P10-65 paragraph not found" : p65);
        var p67 = Paragraph("P10-67 (test tidy");
        Check(p67.Contains("green 46644308920", StringComparison.Ordinal) && p67.Contains("board placeholder", StringComparison.Ordinal)
            && p67.Contains("red 46743104803", StringComparison.Ordinal),
            "P10-67 contract: the P10-67 paragraph states the P10-65 green pin and cites red 46743104803", section.Length == 0 ? "section not found" : p67.Length == 0 ? "P10-67 paragraph not found" : p67);
        // P10-69: the P10-67 paragraph cites its green run (no board placeholder in any case or wording), and an own
        // paragraph states the green pin and the widened placeholder refusal.
        Check(p67.Contains("green 46746780189", StringComparison.Ordinal) && !BoardPlaceholder69(p67),
            "P10-69 contract: the P10-67 paragraph cites green 46746780189 instead of the board placeholder (in any case or wording)", section.Length == 0 ? "section not found" : p67.Length == 0 ? "P10-67 paragraph not found" : p67);
        var p69 = Paragraph("P10-69 (test tidy");
        Check(p69.Contains("green 46746780189", StringComparison.Ordinal) && p69.Contains("any case", StringComparison.Ordinal) && p69.Contains("reworded", StringComparison.Ordinal)
            && p69.Contains("`BoardPlaceholder69`", StringComparison.Ordinal) && p69.Contains("`PlaceholderSelfTest69`", StringComparison.Ordinal)
            && p69.Contains("red 46798733449", StringComparison.Ordinal),
            "P10-69 contract: the P10-69 paragraph states the P10-67 green pin and the any-case, reworded placeholder refusal with its self-test, and cites red 46798733449",
            section.Length == 0 ? "section not found" : p69.Length == 0 ? "P10-69 paragraph not found" : p69);
        // P10-71: the P10-69 paragraph cites its green run (no board placeholder in any case or wording), and an own
        // paragraph states the green pin, the period-split and tasks.md refusals, the code span limit and the wiring pin.
        Check(p69.Contains("green 46801059113", StringComparison.Ordinal) && !BoardPlaceholder69(p69),
            "P10-71 contract: the P10-69 paragraph cites green 46801059113 instead of the board placeholder (in any case or wording)", section.Length == 0 ? "section not found" : p69.Length == 0 ? "P10-69 paragraph not found" : p69);
        var p71 = Paragraph("P10-71 (test tidy");
        Check(p71.Contains("green 46801059113", StringComparison.Ordinal) && p71.Contains("period", StringComparison.Ordinal) && p71.Contains("`tasks.md`", StringComparison.Ordinal)
            && p71.Contains("code span", StringComparison.Ordinal) && p71.Contains("`PlaceholderSelfTest71`", StringComparison.Ordinal) && p71.Contains("`PlaceholderWiring71`", StringComparison.Ordinal)
            && p71.Contains("P10-57", StringComparison.Ordinal) && p71.Contains("red 46856048061", StringComparison.Ordinal),
            "P10-71 contract: the P10-71 paragraph states the P10-69 green pin, the period-split and tasks.md refusals with their self-test, the code span limit and the wiring pin, and cites red 46856048061",
            section.Length == 0 ? "section not found" : p71.Length == 0 ? "P10-71 paragraph not found" : p71);
        // P10-73: the P10-71 paragraph cites its green run (no board placeholder in any case or wording), the P10-69 regex
        // description is marked superseded, and an own paragraph states the code span scope, the green pin and the wiring.
        Check(p71.Contains("green 46860907222", StringComparison.Ordinal) && !BoardPlaceholder69(p71),
            "P10-73 contract: the P10-71 paragraph cites green 46860907222 instead of the board placeholder (in any case or wording)", section.Length == 0 ? "section not found" : p71.Length == 0 ? "P10-71 paragraph not found" : p71);
        Check(p69.Contains("superseded by the P10-71 paragraph", StringComparison.Ordinal),
            "P10-73 contract: the P10-69 paragraph marks its regex description as superseded by the P10-71 paragraph", section.Length == 0 ? "section not found" : p69.Length == 0 ? "P10-69 paragraph not found" : p69);
        var p73 = Paragraph("P10-73 (test tidy");
        Check(p73.Contains("green 46860907222", StringComparison.Ordinal) && p73.Contains("code span", StringComparison.Ordinal) && p73.Contains("numbered", StringComparison.Ordinal)
            && p73.Contains("`PlaceholderSelfTest73`", StringComparison.Ordinal) && p73.Contains("`PlaceholderWiring71`", StringComparison.Ordinal) && p73.Contains("matching `Check` call", StringComparison.Ordinal)
            && p73.Contains("superseded", StringComparison.Ordinal) && p73.Contains("red 46935142516", StringComparison.Ordinal),
            "P10-73 contract: the P10-73 paragraph states the code span scope with its self-test, the P10-71 green pin, the superseded P10-69 description and the in-Check wiring pin, and cites red 46935142516",
            section.Length == 0 ? "section not found" : p73.Length == 0 ? "P10-73 paragraph not found" : p73);
        // P10-75: the P10-73 paragraph cites its green run (no board placeholder in any case or wording), and an own
        // paragraph states the green pin, the extra-copy count, the
        // RunNumber73 and code span green limits and the literal kinds.
        Check(p73.Contains("green 46937963749", StringComparison.Ordinal) && !BoardPlaceholder69(p73),
            "P10-75 contract: the P10-73 paragraph cites green 46937963749 instead of the board placeholder (in any case or wording)", section.Length == 0 ? "section not found" : p73.Length == 0 ? "P10-73 paragraph not found" : p73);
        var p75 = Paragraph("P10-75 (test tidy");
        Check(p75.Contains("green 46937963749", StringComparison.Ordinal) && p75.Contains("extra copy", StringComparison.Ordinal) && p75.Contains("`RunNumber73`", StringComparison.Ordinal)
            && p75.Contains("8 or more digits", StringComparison.Ordinal) && p75.Contains("inside a code span", StringComparison.Ordinal) && p75.Contains("verbatim", StringComparison.Ordinal)
            && p75.Contains("raw", StringComparison.Ordinal) && p75.Contains("`Condition73`", StringComparison.Ordinal) && p75.Contains("`PlaceholderSelfTest75`", StringComparison.Ordinal)
            && p75.Contains("red 47007415207", StringComparison.Ordinal),
            "P10-75 contract: the P10-75 paragraph states the P10-73 green pin, the extra-copy count, the RunNumber73 and code span green limits and the verbatim and raw literal reading, and cites red 47007415207",
            section.Length == 0 ? "section not found" : p75.Length == 0 ? "P10-75 paragraph not found" : p75);
        // P10-77: the P10-75 paragraph cites its green run (no board placeholder in any case or wording), and an own
        // paragraph states the green pin, the unclosed literal refusal, the @$ order self-test, the Contract47-body count
        // and the shared quote constant.
        Check(p75.Contains("green 47010481024", StringComparison.Ordinal) && !BoardPlaceholder69(p75),
            "P10-77 contract: the P10-75 paragraph cites green 47010481024 instead of the board placeholder (in any case or wording)", section.Length == 0 ? "section not found" : p75.Length == 0 ? "P10-75 paragraph not found" : p75);
        var p77 = Paragraph("P10-77 (test tidy");
        Check(p77.Contains("green 47010481024", StringComparison.Ordinal) && p77.Contains("unclosed", StringComparison.Ordinal) && p77.Contains("`Unclosed77`", StringComparison.Ordinal)
            && p77.Contains("`@$`", StringComparison.Ordinal) && p77.Contains("`PlaceholderSelfTest77`", StringComparison.Ordinal) && p77.Contains("not the whole file", StringComparison.Ordinal)
            && p77.Contains("shared", StringComparison.Ordinal) && p77.Contains("red 47054112190", StringComparison.Ordinal),
            "P10-77 contract: the P10-77 paragraph states the P10-75 green pin, the unclosed literal refusal, the @$ order self-test, the Contract47-body count and the shared quote constant, and cites red 47054112190",
            section.Length == 0 ? "section not found" : p77.Length == 0 ? "P10-77 paragraph not found" : p77);
        // P10-79: the P10-77 paragraph cites its green run (no board placeholder in any case or wording;
        // PlaceholderWiringProblem71 covers it), and an own paragraph states the green pin, the Parameters51 verbatim
        // reading, the call site pin, the PlaceholderWiring77 move, the shared Q3 and the shared Header55.
        Check(p77.Contains("green 47056414855", StringComparison.Ordinal) && !BoardPlaceholder69(p77),
            "P10-79 contract: the P10-77 paragraph cites green 47056414855 instead of the board placeholder (in any case or wording)", section.Length == 0 ? "section not found" : p77.Length == 0 ? "P10-77 paragraph not found" : p77);
        var p79 = Paragraph("P10-79 (test tidy");
        Check(p79.Contains("green 47056414855", StringComparison.Ordinal) && p79.Contains("`Parameters51`", StringComparison.Ordinal) && p79.Contains("`@$`", StringComparison.Ordinal)
            && p79.Contains("`PlaceholderSelfTest79`", StringComparison.Ordinal) && p79.Contains("call site", StringComparison.Ordinal) && p79.Contains("`PlaceholderWiring77`", StringComparison.Ordinal)
            && p79.Contains("`Q3`", StringComparison.Ordinal) && p79.Contains("`Header55`", StringComparison.Ordinal) && p79.Contains("red 47110930102", StringComparison.Ordinal),
            "P10-79 contract: the P10-79 paragraph states the P10-77 green pin, the Parameters51 verbatim reading, the call site pin, the PlaceholderWiring77 move, the shared Q3 and Header55, and cites red 47110930102",
            section.Length == 0 ? "section not found" : p79.Length == 0 ? "P10-79 paragraph not found" : p79);
        // P10-81: the P10-79 paragraph cites its green run (no board placeholder in any case or wording;
        // PlaceholderWiringProblem71 covers it), and an own paragraph states the green pin, the class-level Q3 in the
        // ScopingSelfTests, the header comment lines, the plain $" reading and its stated limit.
        Check(p79.Contains("green 47117518441", StringComparison.Ordinal) && !BoardPlaceholder69(p79),
            "P10-81 contract: the P10-79 paragraph cites green 47117518441 instead of the board placeholder (in any case or wording)", section.Length == 0 ? "section not found" : p79.Length == 0 ? "P10-79 paragraph not found" : p79);
        var p81 = Paragraph("P10-81 (test tidy");
        Check(p81.Contains("green 47117518441", StringComparison.Ordinal) && p81.Contains("`ScopingSelfTest49`", StringComparison.Ordinal) && p81.Contains("`ScopingSelfTest51`", StringComparison.Ordinal)
            && p81.Contains("`Q3`", StringComparison.Ordinal) && p81.Contains("header comment", StringComparison.Ordinal) && p81.Contains("`PlaceholderWiring77`", StringComparison.Ordinal)
            && p81.Contains("`Parameters51`", StringComparison.Ordinal) && p81.Contains("`PlaceholderSelfTest81`", StringComparison.Ordinal) && p81.Contains("`PlaceholderWiring81`", StringComparison.Ordinal)
            && p81.Contains("Stated limit", StringComparison.Ordinal) && p81.Contains("red 47190645910", StringComparison.Ordinal),
            "P10-81 contract: the P10-81 paragraph states the P10-79 green pin, the class-level Q3 in the ScopingSelfTests, the header comment lines, the plain $\" reading and its stated limit, and cites red 47190645910",
            section.Length == 0 ? "section not found" : p81.Length == 0 ? "P10-81 paragraph not found" : p81);
        // P10-83: the P10-81 paragraph cites its green run (no board placeholder in any case or wording;
        // PlaceholderWiringProblem71 covers it), and an own paragraph states the green pin, the class-level Q4, the
        // step-specific header check and the quote-run copy check with its stated limit.
        Check(p81.Contains("green 47193579756", StringComparison.Ordinal) && !BoardPlaceholder69(p81),
            "P10-83 contract: the P10-81 paragraph cites green 47193579756 instead of the board placeholder (in any case or wording)", section.Length == 0 ? "section not found" : p81.Length == 0 ? "P10-81 paragraph not found" : p81);
        var p83 = Paragraph("P10-83 (test tidy");
        Check(p83.Contains("green 47193579756", StringComparison.Ordinal) && p83.Contains("`ScopingSelfTest61`", StringComparison.Ordinal) && p83.Contains("`Q4`", StringComparison.Ordinal)
            && p83.Contains("`HeaderProblem81`", StringComparison.Ordinal) && p83.Contains("`PlaceholderWiring79`", StringComparison.Ordinal) && p83.Contains("`QuoteRunProblem83`", StringComparison.Ordinal)
            && p83.Contains("`Q3Problem81`", StringComparison.Ordinal) && p83.Contains("`PlaceholderWiring83`", StringComparison.Ordinal) && p83.Contains("Stated limit", StringComparison.Ordinal)
            && p83.Contains("red 47247925749", StringComparison.Ordinal),
            "P10-83 contract: the P10-83 paragraph states the P10-81 green pin, the class-level Q4, the step-specific header check and the quote-run copy check with its stated limit, and cites red 47247925749",
            section.Length == 0 ? "section not found" : p83.Length == 0 ? "P10-83 paragraph not found" : p83);
        // P10-85: the P10-83 paragraph cites its green run (no board placeholder in any case or wording;
        // PlaceholderWiringProblem71 covers it), and an own paragraph states the green pin, the complete self-reader list,
        // the $@ quote-run plant, the non-literal quote-run limit and HeaderProblem81's label-only reach.
        Check(p83.Contains("green 47251063257", StringComparison.Ordinal) && !BoardPlaceholder69(p83),
            "P10-85 contract: the P10-83 paragraph cites green 47251063257 instead of the board placeholder (in any case or wording)", section.Length == 0 ? "section not found" : p83.Length == 0 ? "P10-83 paragraph not found" : p83);
        var p85 = Paragraph("P10-85 (test tidy");
        Check(p85.Contains("green 47251063257", StringComparison.Ordinal) && p85.Contains("`WiringComments57`", StringComparison.Ordinal) && p85.Contains("`PlaceholderWiring81`", StringComparison.Ordinal)
            && p85.Contains("`PlaceholderWiring83`", StringComparison.Ordinal) && p85.Contains("`$@`", StringComparison.Ordinal) && p85.Contains("`new string`", StringComparison.Ordinal)
            && p85.Contains("`HeaderProblem81`", StringComparison.Ordinal) && p85.Contains("label only", StringComparison.Ordinal) && p85.Contains("`PlaceholderWiring85`", StringComparison.Ordinal)
            && p85.Contains("Stated limit", StringComparison.Ordinal) && p85.Contains("red 47301881893", StringComparison.Ordinal),
            "P10-85 contract: the P10-85 paragraph states the P10-83 green pin, the complete self-reader list, the $@ quote-run plant, the non-literal quote-run limit and HeaderProblem81's label-only reach, and cites red 47301881893",
            section.Length == 0 ? "section not found" : p85.Length == 0 ? "P10-85 paragraph not found" : p85);
        // P10-87: the P10-85 paragraph cites its green run (no board placeholder in any case or wording;
        // PlaceholderWiringProblem71 covers it), and an own paragraph states the green pin, the built-mutant header check,
        // the raw-literal quote runs and the complete SelfSource57 reader list.
        Check(p85.Contains("green 47304443634", StringComparison.Ordinal) && !BoardPlaceholder69(p85),
            "P10-87 contract: the P10-85 paragraph cites green 47304443634 instead of the board placeholder (in any case or wording)", section.Length == 0 ? "section not found" : p85.Length == 0 ? "P10-85 paragraph not found" : p85);
        var p87 = Paragraph("P10-87 (test tidy");
        Check(p87.Contains("green 47304443634", StringComparison.Ordinal) && p87.Contains("`HeaderProblem81`", StringComparison.Ordinal) && p87.Contains("`LabelOnly87`", StringComparison.Ordinal)
            && p87.Contains("`QuoteRun83`", StringComparison.Ordinal) && p87.Contains("raw", StringComparison.Ordinal) && p87.Contains("`ReaderListProblem87`", StringComparison.Ordinal)
            && p87.Contains("`LockVerbsSelfTest51`", StringComparison.Ordinal) && p87.Contains("`PlaceholderWiring87`", StringComparison.Ordinal) && p87.Contains("125 columns", StringComparison.Ordinal)
            && p87.Contains("Stated limit", StringComparison.Ordinal) && p87.Contains("red 47370874201", StringComparison.Ordinal),
            "P10-87 contract: the P10-87 paragraph states the P10-85 green pin, the built-mutant header check, the raw-literal quote runs, the complete SelfSource57 reader list and the wrapped comment, and cites red 47370874201",
            section.Length == 0 ? "section not found" : p87.Length == 0 ? "P10-87 paragraph not found" : p87);
        // P10-89: the P10-87 paragraph cites its green run (no board placeholder in any case or wording;
        // PlaceholderWiringProblem71 covers it) and states that ReaderListProblem87 reads static void callers only.
        Check(p87.Contains("green 47374516255", StringComparison.Ordinal) && !BoardPlaceholder69(p87),
            "P10-89 contract: the P10-87 paragraph cites green 47374516255 instead of the board placeholder (in any case or wording)", section.Length == 0 ? "section not found" : p87.Length == 0 ? "P10-87 paragraph not found" : p87);
        Check(p87.Contains("`ReaderListProblem87` reads `static void` callers only", StringComparison.Ordinal) && p87.Contains("`PlaceholderWiring89`", StringComparison.Ordinal),
            "P10-89 contract: the P10-87 paragraph states that ReaderListProblem87 reads static void callers only (the limit pinned in PlaceholderWiring89)",
            section.Length == 0 ? "section not found" : p87.Length == 0 ? "P10-87 paragraph not found" : p87);
        var p89 = Paragraph("P10-89 (test tidy");
        Check(p89.Contains("green 47374516255", StringComparison.Ordinal) && p89.Contains("`NewReader89`", StringComparison.Ordinal) && p89.Contains("`Passed89`", StringComparison.Ordinal)
            && p89.Contains("`var spare`", StringComparison.Ordinal) && p89.Contains("`PlaceholderWiring85`", StringComparison.Ordinal) && p89.Contains("125 columns", StringComparison.Ordinal)
            && p89.Contains("Stated limit", StringComparison.Ordinal) && p89.Contains("red 47433759721", StringComparison.Ordinal),
            "P10-89 contract: the P10-89 paragraph states the P10-87 green pin, the static void reader limit, the mutant-to-call check, the PlaceholderWiring85 labels and the Contract47 widths, and cites red 47433759721",
            section.Length == 0 ? "section not found" : p89.Length == 0 ? "P10-89 paragraph not found" : p89);
        // P10-91: the P10-89 paragraph cites its green run (no board placeholder in any case or wording;
        // PlaceholderWiringProblem71 covers it), and its wrapped-comment parenthesis names every wrapped Contract47 block.
        Check(p89.Contains("green 47437608183", StringComparison.Ordinal) && !BoardPlaceholder69(p89),
            "P10-91 contract: the P10-89 paragraph cites green 47437608183 instead of the board placeholder (in any case or wording)", section.Length == 0 ? "section not found" : p89.Length == 0 ? "P10-89 paragraph not found" : p89);
        Check(p89.Contains("(the `Contract47` header comment, the P10-49 block, the P10-57 heading pin comment and the P10-59, P10-63, P10-69, P10-71, P10-75, P10-77, P10-79, P10-81 and P10-83 blocks were 126 to 132 columns)", StringComparison.Ordinal)
            && !p89.Contains("and the P10-79, P10-81 and P10-83 blocks were 132 columns", StringComparison.Ordinal),
            "P10-91 contract: the P10-89 paragraph names every wrapped Contract47 comment block (the header comment, P10-49 and P10-57 through P10-83), not only P10-57 and P10-79..P10-83",
            section.Length == 0 ? "section not found" : p89.Length == 0 ? "P10-89 paragraph not found" : p89);
        var p91 = Paragraph("P10-91 (test tidy");
        Check(p91.Contains("green 47437608183", StringComparison.Ordinal) && p91.Contains("`Passed89` now reads in order", StringComparison.Ordinal) && p91.Contains("`unlisted = contract;`", StringComparison.Ordinal)
            && p91.Contains("`PlaceholderWiring87` width window", StringComparison.Ordinal) && p91.Contains("125 columns", StringComparison.Ordinal) && p91.Contains("multi-line lambda", StringComparison.Ordinal)
            && p91.Contains("Stated limit", StringComparison.Ordinal) && p91.Contains("red 47476253445", StringComparison.Ordinal),
            "P10-91 contract: the P10-91 paragraph states the P10-89 green pin, the ordered Passed89 with plain reassignments, the PlaceholderWiring87 window anchor, the comment widths and the lambda limit, and cites red 47476253445",
            section.Length == 0 ? "section not found" : p91.Length == 0 ? "P10-91 paragraph not found" : p91);
        // P10-93: the P10-91 paragraph cites its green run (no board placeholder in any case or wording;
        // PlaceholderWiringProblem71 covers it) and names the wrapped subset of blocks; the P10-89 paragraph states its
        // lifted order and plain-reassignment limits as history only.
        Check(p91.Contains("green 47477929557", StringComparison.Ordinal) && !BoardPlaceholder69(p91),
            "P10-93 contract: the P10-91 paragraph cites green 47477929557 instead of the board placeholder (in any case or wording)", section.Length == 0 ? "section not found" : p91.Length == 0 ? "P10-91 paragraph not found" : p91);
        Check(p91.Contains("the P10-59, P10-63, P10-69, P10-71 and P10-75 to P10-83 blocks", StringComparison.Ordinal) && !p91.Contains("P10-59 through P10-83", StringComparison.Ordinal),
            "P10-93 contract: the P10-91 paragraph names the wrapped subset (P10-59, P10-63, P10-69, P10-71, P10-75..P10-83), not 'P10-59 through P10-83'",
            section.Length == 0 ? "section not found" : p91.Length == 0 ? "P10-91 paragraph not found" : p91);
        Check(!p89.Contains("plain reassignments are not followed", StringComparison.Ordinal) && !p89.Contains("does not read the order", StringComparison.Ordinal)
            && p89.Contains("until P10-91", StringComparison.Ordinal),
            "P10-93 contract: the P10-89 paragraph states its order and plain-reassignment limits as history (until P10-91), not as current limits",
            section.Length == 0 ? "section not found" : p89.Length == 0 ? "P10-89 paragraph not found" : p89);
        var p93 = Paragraph("P10-93 (test tidy");
        Check(p93.Contains("green 47477929557", StringComparison.Ordinal) && p93.Contains("`PlaceholderWiring93`", StringComparison.Ordinal) && p93.Contains("`endPrefix.Length`", StringComparison.Ordinal)
            && p93.Contains("`unlisted = contract;`", StringComparison.Ordinal) && p93.Contains("125 columns", StringComparison.Ordinal) && p93.Contains("history", StringComparison.Ordinal)
            && p93.Contains("`McpUnsearchable41`", StringComparison.Ordinal) && p93.Contains("Stated limit", StringComparison.Ordinal) && p93.Contains("red 47506847791", StringComparison.Ordinal),
            "P10-93 contract: the P10-93 paragraph states the P10-91 green pin, the wrapped subset, the lifted limits as history, the named window offset, the P10_41 comment widths and the literal assignment limit, and cites red 47506847791",
            section.Length == 0 ? "section not found" : p93.Length == 0 ? "P10-93 paragraph not found" : p93);
        // P10-95: the P10-93 paragraph cites its green run (no board placeholder in any case or wording;
        // PlaceholderWiringProblem71 covers it).
        Check(p93.Contains("green 47508036515", StringComparison.Ordinal) && !BoardPlaceholder69(p93),
            "P10-95 contract: the P10-93 paragraph cites green 47508036515, not the board placeholder (any case or wording)",
            section.Length == 0 ? "section not found" : p93.Length == 0 ? "P10-93 paragraph not found" : p93);
        var p95 = Paragraph("P10-95 (test tidy");
        Check(p95.Contains("green 47508036515", StringComparison.Ordinal)
            && p95.Contains("`SharedHeader95`", StringComparison.Ordinal)
            && p95.Contains("superseded by the `PlaceholderWiring93` width pin", StringComparison.Ordinal)
            && p95.Contains("`Wide95`", StringComparison.Ordinal)
            && p95.Contains("`LockVerbsUnsearchable41`", StringComparison.Ordinal)
            && p95.Contains("126-column", StringComparison.Ordinal) && p95.Contains("`Orphans95`", StringComparison.Ordinal)
            && p95.Contains("Stated reach", StringComparison.Ordinal)
            && p95.Contains("red 47539564270", StringComparison.Ordinal),
            "P10-95 contract: the P10-95 paragraph states the P10-93 green pin, the shared header check, the superseded "
                + "width pins, the Wide95 window and self-test and the wrap tails, and cites red 47539564270",
            section.Length == 0 ? "section not found" : p95.Length == 0 ? "P10-95 paragraph not found" : p95);
        // P10-97: the P10-95 paragraph cites its green run (no board placeholder in any case or wording;
        // PlaceholderWiringProblem71 covers it).
        Check(p95.Contains("green 47541122186", StringComparison.Ordinal) && !BoardPlaceholder69(p95),
            "P10-97 contract: the P10-95 paragraph cites green 47541122186, not the board placeholder (any case or wording)",
            section.Length == 0 ? "section not found" : p95.Length == 0 ? "P10-95 paragraph not found" : p95);
        var p97 = Paragraph("P10-97 (test tidy");
        Check(p97.Contains("green 47541122186", StringComparison.Ordinal)
            && p97.Contains("`Wide95(source)`", StringComparison.Ordinal)
            && p97.Contains("superseded by `Wide95`", StringComparison.Ordinal)
            && p97.Contains("`Orphans95`", StringComparison.Ordinal) && p97.Contains("Stated scope", StringComparison.Ordinal)
            && p97.Contains("`HeaderProblem81(source)` instead of null", StringComparison.Ordinal)
            && p97.Contains("`Window95`", StringComparison.Ordinal) && p97.Contains("`Header55`", StringComparison.Ordinal)
            && p97.Contains("red 47579812682", StringComparison.Ordinal),
            "P10-97 contract: the P10-97 paragraph states the P10-95 green pin, the Wide95 self-compare, the removed "
                + "PlaceholderWiring87 width pin, the two-word tails, the header plant comparisons and Window95, and cites "
                + "red 47579812682",
            section.Length == 0 ? "section not found" : p97.Length == 0 ? "P10-97 paragraph not found" : p97);
        // P10-99: the P10-97 paragraph cites its green run (no board placeholder in any case or wording;
        // PlaceholderWiringProblem71 covers it).
        Check(p97.Contains("green 47581516980", StringComparison.Ordinal) && !BoardPlaceholder69(p97),
            "P10-99 contract: the P10-97 paragraph cites green 47581516980, not the board placeholder (any case or wording)",
            section.Length == 0 ? "section not found" : p97.Length == 0 ? "P10-97 paragraph not found" : p97);
        var p99 = Paragraph("P10-99 (test tidy");
        Check(p99.Contains("green 47581516980", StringComparison.Ordinal)
            && p99.Contains("`WindowCode99`", StringComparison.Ordinal)
            && p99.Contains("`SelfBody99`", StringComparison.Ordinal) && p99.Contains("`Window95`", StringComparison.Ordinal)
            && p99.Contains("`HeaderSteps99`", StringComparison.Ordinal)
            && p99.Contains("`Removed99`", StringComparison.Ordinal)
            && p99.Contains("red 47610674089", StringComparison.Ordinal),
            "P10-99 contract: the P10-99 paragraph states the P10-97 green pin, the dropped offset check (WindowCode99), "
                + "the SelfBody99 Window95 read, the HeaderSteps99 count and the merged comments, and cites red 47610674089",
            section.Length == 0 ? "section not found" : p99.Length == 0 ? "P10-99 paragraph not found" : p99);
        // P10-101: the P10-99 paragraph cites its green run (no board placeholder in any case or wording;
        // PlaceholderWiringProblem71 covers it).
        Check(p99.Contains("green 47612353196", StringComparison.Ordinal) && !BoardPlaceholder69(p99),
            "P10-101 contract: the P10-99 paragraph cites green 47612353196, not the board placeholder (any case or "
                + "wording)",
            section.Length == 0 ? "section not found" : p99.Length == 0 ? "P10-99 paragraph not found" : p99);
        var p101 = Paragraph("P10-101 (test tidy");
        Check(p101.Contains("green 47612353196", StringComparison.Ordinal)
            && p101.Contains("`Readers101`", StringComparison.Ordinal)
            && p101.Contains("`ReturnType101`", StringComparison.Ordinal)
            && p101.Contains("`Removed99`", StringComparison.Ordinal)
            && p101.Contains("`WindowCode99`", StringComparison.Ordinal)
            && p101.Contains("`Orphans95`", StringComparison.Ordinal)
            && p101.Contains("`Wide101`", StringComparison.Ordinal)
            && p101.Contains("red 47652345304", StringComparison.Ordinal),
            "P10-101 contract: the P10-101 paragraph states the P10-99 green pin, the one body reader, the return types, "
                + "the comment-run Removed99, the renamed window, the nested-brace end check and Wide101, and cites its red",
            section.Length == 0 ? "section not found" : p101.Length == 0 ? "P10-101 paragraph not found" : p101);
        // P10-103: the P10-101 paragraph cites its green run (no board placeholder in any case or wording;
        // PlaceholderWiringProblem71 covers it).
        Check(p101.Contains("green 47653574856", StringComparison.Ordinal) && !BoardPlaceholder69(p101),
            "P10-103 contract: the P10-101 paragraph cites green 47653574856, not the board placeholder (any case or "
                + "wording)",
            section.Length == 0 ? "section not found" : p101.Length == 0 ? "P10-101 paragraph not found" : p101);
        var p103 = Paragraph("P10-103 (test tidy");
        Check(p103.Contains("green 47653574856", StringComparison.Ordinal)
            && p103.Contains("`static async Task<int>`", StringComparison.Ordinal)
            && p103.Contains("where clause", StringComparison.Ordinal)
            && p103.Contains("`Readers101`", StringComparison.Ordinal)
            && p103.Contains("`FilterProblem41`", StringComparison.Ordinal)
            && p103.Contains("`WindowCode99`", StringComparison.Ordinal)
            && p103.Contains("string literal", StringComparison.Ordinal)
            && p103.Contains("`Removed99`", StringComparison.Ordinal)
            && p103.Contains("doubled spaces", StringComparison.Ordinal)
            && p103.Contains("`Wide101`", StringComparison.Ordinal) && p103.Contains("hand-kept", StringComparison.Ordinal)
            && p103.Contains("red 47688446658", StringComparison.Ordinal),
            "P10-103 contract: the P10-103 paragraph states the P10-101 green pin, the async and generic method reads, the "
                + "renamed body reads, the string-literal slice, the doubled spaces and the hand-kept Wide101 list, and "
                + "cites its red",
            section.Length == 0 ? "section not found" : p103.Length == 0 ? "P10-103 paragraph not found" : p103);
        // P10-105: the P10-103 paragraph cites its green run (no board placeholder in any case or wording;
        // PlaceholderWiringProblem71 covers it).
        Check(p103.Contains("green 47690430582", StringComparison.Ordinal) && !BoardPlaceholder69(p103),
            "P10-105 contract: the P10-103 paragraph cites green 47690430582, not the board placeholder (any case or "
                + "wording)",
            section.Length == 0 ? "section not found" : p103.Length == 0 ? "P10-103 paragraph not found" : p103);
        var p105 = Paragraph("P10-105 (test tidy");
        Check(p105.Contains("green 47690430582", StringComparison.Ordinal)
            && p105.Contains("`Tagged105`", StringComparison.Ordinal) && p105.Contains("`Wide101`", StringComparison.Ordinal)
            && p105.Contains("`PlaceholderWiring103`", StringComparison.Ordinal)
            && p105.Contains("`FilterProblem41`", StringComparison.Ordinal)
            && p105.Contains("exact text", StringComparison.Ordinal) && p105.Contains("`IndexOf`", StringComparison.Ordinal)
            && p105.Contains("lowercase return type", StringComparison.Ordinal)
            && p105.Contains("where clause on the next line", StringComparison.Ordinal)
            && p105.Contains("red 47726081988", StringComparison.Ordinal),
            "P10-105 contract: the P10-105 paragraph states the P10-103 green pin, the derived Wide101 members, the "
                + "exact-text FilterProblem41 exclusion, the IndexOf cut, the lowercase return type and the next-line "
                + "where clause, and cites its red",
            section.Length == 0 ? "section not found" : p105.Length == 0 ? "P10-105 paragraph not found" : p105);
        // P10-107: the P10-105 paragraph cites its green run (no board placeholder in any case or wording;
        // PlaceholderWiringProblem71 covers it).
        Check(p105.Contains("green 47729151533", StringComparison.Ordinal) && !BoardPlaceholder69(p105),
            "P10-107 contract: the P10-105 paragraph cites green 47729151533, not the board placeholder (any case or "
                + "wording)",
            section.Length == 0 ? "section not found" : p105.Length == 0 ? "P10-105 paragraph not found" : p105);
        var p107 = Paragraph("P10-107 (test tidy");
        Check(p107.Contains("green 47729151533", StringComparison.Ordinal)
            && p107.Contains("`Tagged105`", StringComparison.Ordinal) && p107.Contains("verbatim", StringComparison.Ordinal)
            && p107.Contains("field initializer", StringComparison.Ordinal)
            && p107.Contains("`Readers101`", StringComparison.Ordinal)
            && p107.Contains("`Cuts107`", StringComparison.Ordinal)
            && p107.Contains("`IndexOf`", StringComparison.Ordinal)
            && p107.Contains("`RestoreWiringProblem47`", StringComparison.Ordinal)
            && p107.Contains("`TaggedMembers107`", StringComparison.Ordinal)
            && p107.Contains("red 47768296260", StringComparison.Ordinal),
            "P10-107 contract: the P10-107 paragraph states the P10-105 green pin, the Tagged105 verbatim and field "
                + "initializer readings, the variable-open cuts Readers101 counts and the exact tagged member list, and "
                + "cites its red",
            section.Length == 0 ? "section not found" : p107.Length == 0 ? "P10-107 paragraph not found" : p107);
        // P10-109: the P10-107 paragraph cites its green run (no board placeholder in any case or wording;
        // PlaceholderWiringProblem71 covers it).
        Check(p107.Contains("green 47771060943", StringComparison.Ordinal) && !BoardPlaceholder69(p107),
            "P10-109 contract: the P10-107 paragraph cites green 47771060943, not the board placeholder (any case or "
                + "wording)",
            section.Length == 0 ? "section not found" : p107.Length == 0 ? "P10-107 paragraph not found" : p107);
        var p109 = Paragraph("P10-109 (test tidy");
        Check(p109.Contains("green 47771060943", StringComparison.Ordinal)
            && p109.Contains("`Tagged105`", StringComparison.Ordinal) && p109.Contains("raw", StringComparison.Ordinal)
            && p109.Contains("`Cuts107`", StringComparison.Ordinal)
            && p109.Contains("enclosing member", StringComparison.Ordinal)
            && p109.Contains("`IndexOf`", StringComparison.Ordinal)
            && p109.Contains("`RestoreWiringProblem47`", StringComparison.Ordinal)
            && p109.Contains("`TaggedMembers107`", StringComparison.Ordinal)
            && p109.Contains("update rule", StringComparison.Ordinal)
            && p109.Contains("red 47825876410", StringComparison.Ordinal),
            "P10-109 contract: the P10-109 paragraph states the P10-107 green pin, the raw literal Tagged105 limit, the "
                + "member-scoped and inline Cuts107 reads, the RestoreWiringProblem47 exclusion and the TaggedMembers107 "
                + "update rule, and cites its red",
            section.Length == 0 ? "section not found" : p109.Length == 0 ? "P10-109 paragraph not found" : p109);
        // P10-111: the P10-109 paragraph cites its green run (no board placeholder in any case or wording;
        // PlaceholderWiringProblem71 covers it).
        Check(p109.Contains("green 47829679510", StringComparison.Ordinal) && !BoardPlaceholder69(p109),
            "P10-111 contract: the P10-109 paragraph cites green 47829679510, not the board placeholder (any case or "
                + "wording)",
            section.Length == 0 ? "section not found" : p109.Length == 0 ? "P10-109 paragraph not found" : p109);
        var p111 = Paragraph("P10-111 (test tidy");
        Check(p111.Contains("green 47829679510", StringComparison.Ordinal)
            && p111.Contains("`Tagged105`", StringComparison.Ordinal)
            && p111.Contains("`CodeEnd47`", StringComparison.Ordinal)
            && p111.Contains("`Cuts107`", StringComparison.Ordinal)
            && p111.Contains("multi-line literal", StringComparison.Ordinal)
            && p111.Contains("nested parentheses", StringComparison.Ordinal)
            && p111.Contains("`RestoreWiringProblem47`", StringComparison.Ordinal)
            && p111.Contains("`SelfBody57`", StringComparison.Ordinal)
            && p111.Contains("`LockVerbs47`", StringComparison.Ordinal)
            && p111.Contains("`TaggedCross111`", StringComparison.Ordinal)
            && p111.Contains("`Header55`", StringComparison.Ordinal)
            && p111.Contains("red 47918172373", StringComparison.Ordinal),
            "P10-111 contract: the P10-111 paragraph states the P10-109 green pin, the CodeEnd47 Tagged105 reading, the "
                + "literal-aware and nested-parenthesis Cuts107 reads, the SelfBody57 RestoreWiringProblem47 cut and the "
                + "TaggedCross111 cross-check, and cites its red",
            section.Length == 0 ? "section not found" : p111.Length == 0 ? "P10-111 paragraph not found" : p111);
        // P10-113: the P10-111 paragraph cites its green run (no board placeholder in any case or wording;
        // PlaceholderWiringProblem71 covers it).
        Check(p111.Contains("green 47925541228", StringComparison.Ordinal) && !BoardPlaceholder69(p111),
            "P10-113 contract: the P10-111 paragraph cites green 47925541228, not the board placeholder (any case or "
                + "wording)",
            section.Length == 0 ? "section not found" : p111.Length == 0 ? "P10-111 paragraph not found" : p111);
        var p113 = Paragraph("P10-113 (test tidy");
        Check(p113.Contains("green 47925541228", StringComparison.Ordinal)
            && p113.Contains("`Tagged105`", StringComparison.Ordinal)
            && p113.Contains("closing brace", StringComparison.Ordinal)
            && p113.Contains("`TaggedCross111`", StringComparison.Ordinal)
            && p113.Contains("`Header55`", StringComparison.Ordinal)
            && p113.Contains("own occurrence", StringComparison.Ordinal)
            && p113.Contains("`Cuts107`", StringComparison.Ordinal)
            && p113.Contains("char and string literals", StringComparison.Ordinal)
            && p113.Contains("reordered", StringComparison.Ordinal)
            && p113.Contains("`RestoreWiringProblem47`", StringComparison.Ordinal)
            && p113.Contains("wrapped", StringComparison.Ordinal)
            && p113.Contains("red 47983001637", StringComparison.Ordinal),
            "P10-113 contract: the P10-113 paragraph states the P10-111 green pin, the literal-aware Tagged105 class end, "
                + "TaggedCross111 and Header55 reads, the literal-aware nested IndexOf read, the TaggedCross111 plants "
                + "and the wrapped RestoreWiringProblem47 line, and cites its red",
            section.Length == 0 ? "section not found" : p113.Length == 0 ? "P10-113 paragraph not found" : p113);
        // P10-115: the P10-113 paragraph cites its green run (no board placeholder in any case or wording;
        // PlaceholderWiringProblem71 covers it).
        Check(p113.Contains("green 47984636272", StringComparison.Ordinal) && !BoardPlaceholder69(p113),
            "P10-115 contract: the P10-113 paragraph cites green 47984636272, not the board placeholder (any case or "
                + "wording)",
            section.Length == 0 ? "section not found" : p113.Length == 0 ? "P10-113 paragraph not found" : p113);
        var p115 = Paragraph("P10-115 (test tidy");
        Check(p115.Contains("green 47984636272", StringComparison.Ordinal)
            && p115.Contains("`Header55`", StringComparison.Ordinal)
            && p115.Contains("lone", StringComparison.Ordinal)
            && p115.Contains("after the class end", StringComparison.Ordinal)
            && p115.Contains("`Cuts107`", StringComparison.Ordinal)
            && p115.Contains("`TaggedCross111`", StringComparison.Ordinal)
            && p115.Contains("`RestoreWiringProblem47`", StringComparison.Ordinal)
            && p115.Contains("126", StringComparison.Ordinal)
            && p115.Contains("verbatim, raw and interpolated", StringComparison.Ordinal)
            && p115.Contains("`ArgumentEnd115`", StringComparison.Ordinal)
            && p115.Contains("red 48034909933", StringComparison.Ordinal),
            "P10-115 contract: the P10-115 paragraph states the P10-113 green pin, the Header55 lone-copy plant, the "
                + "class-level limit after the class end, the RestoreWiringProblem47 body widths and the literal-aware "
                + "ArgumentEnd115 start argument read, and cites its red",
            section.Length == 0 ? "section not found" : p115.Length == 0 ? "P10-115 paragraph not found" : p115);
        // P10-117: the P10-115 paragraph cites its green run (no board placeholder in any case or wording;
        // PlaceholderWiringProblem71 covers it).
        Check(p115.Contains("green 48038796220", StringComparison.Ordinal) && !BoardPlaceholder69(p115),
            "P10-117 contract: the P10-115 paragraph cites green 48038796220, not the board placeholder (any case or "
                + "wording)",
            section.Length == 0 ? "section not found" : p115.Length == 0 ? "P10-115 paragraph not found" : p115);
        var p117 = Paragraph("P10-117 (test tidy");
        Check(p117.Contains("green 48038796220", StringComparison.Ordinal)
            && p117.Contains("`ArgumentEnd115`", StringComparison.Ordinal)
            && p117.Contains("comments", StringComparison.Ordinal)
            && p117.Contains("`MemberLevel117`", StringComparison.Ordinal)
            && p117.Contains("after the class end", StringComparison.Ordinal)
            && p117.Contains("flips", StringComparison.Ordinal)
            && p117.Contains("`PlaceholderWiring113`", StringComparison.Ordinal)
            && p117.Contains("retired", StringComparison.Ordinal)
            && p117.Contains("red 48112492795", StringComparison.Ordinal),
            "P10-117 contract: the P10-117 paragraph states the P10-115 green pin, the comment-aware ArgumentEnd115 "
                + "start argument read, the depth-aware MemberLevel117 class end and the retired P10-113 width pin, and "
                + "cites its red",
            section.Length == 0 ? "section not found" : p117.Length == 0 ? "P10-117 paragraph not found" : p117);
        // P10-119: the P10-117 paragraph cites its green run (no board placeholder in any case or wording;
        // PlaceholderWiringProblem71 covers it).
        Check(p117.Contains("green 48116888065", StringComparison.Ordinal) && !BoardPlaceholder69(p117),
            "P10-119 contract: the P10-117 paragraph cites green 48116888065, not the board placeholder (any case or "
                + "wording)",
            section.Length == 0 ? "section not found" : p117.Length == 0 ? "P10-117 paragraph not found" : p117);
        var p119 = Paragraph("P10-119 (test tidy");
        Check(p119.Contains("green 48116888065", StringComparison.Ordinal)
            && p119.Contains("history", StringComparison.Ordinal)
            && p119.Contains("second top-level type", StringComparison.Ordinal)
            && p119.Contains("`ClassSpan119`", StringComparison.Ordinal)
            && p119.Contains("once per source", StringComparison.Ordinal)
            && p119.Contains("red 48200918656", StringComparison.Ordinal),
            "P10-119 contract: the P10-119 paragraph states the P10-117 green pin, the class-level sentences as history, "
                + "the second top-level type limit and the class span computed once per source, and cites its red",
            section.Length == 0 ? "section not found" : p119.Length == 0 ? "P10-119 paragraph not found" : p119);
        // P10-121: the P10-119 paragraph cites its green run (no board placeholder in any case or wording;
        // PlaceholderWiringProblem71 covers it).
        Check(p119.Contains("green 48206831919", StringComparison.Ordinal) && !BoardPlaceholder69(p119),
            "P10-121 contract: the P10-119 paragraph cites green 48206831919, not the board placeholder (any case or "
                + "wording)",
            section.Length == 0 ? "section not found" : p119.Length == 0 ? "P10-119 paragraph not found" : p119);
        var p121 = Paragraph("P10-121 (test tidy");
        Check(p121.Contains("green 48206831919", StringComparison.Ordinal)
            && p121.Contains("`Header55`", StringComparison.Ordinal)
            && p121.Contains("`MemberLevel117`", StringComparison.Ordinal)
            && p121.Contains("history", StringComparison.Ordinal)
            && p121.Contains("second top-level type", StringComparison.Ordinal)
            && p121.Contains("single-threaded", StringComparison.Ordinal)
            && p121.Contains("wrap", StringComparison.Ordinal)
            && p121.Contains("red 48248205709", StringComparison.Ordinal),
            "P10-121 contract: the P10-121 paragraph states the P10-119 green pin, the Header55 occurrence scan through "
                + "MemberLevel117, the kept second top-level type limit, the single-threaded class span cache and the "
                + "wrap-sensitive history pins, and cites its red",
            section.Length == 0 ? "section not found" : p121.Length == 0 ? "P10-121 paragraph not found" : p121);
        // P10-123: the P10-121 paragraph cites its green run (no board placeholder in any case or wording;
        // PlaceholderWiringProblem71 covers it).
        Check(p121.Contains("green 48251411402", StringComparison.Ordinal) && !BoardPlaceholder69(p121),
            "P10-123 contract: the P10-121 paragraph cites green 48251411402, not the board placeholder (any case or "
                + "wording)",
            section.Length == 0 ? "section not found" : p121.Length == 0 ? "P10-121 paragraph not found" : p121);
        var p123 = Paragraph("P10-123 (test tidy");
        Check(p123.Contains("green 48251411402", StringComparison.Ordinal)
            && p123.Contains("`History123`", StringComparison.Ordinal)
            && p123.Contains("`Unwrapped123`", StringComparison.Ordinal)
            && p123.Contains("source copy", StringComparison.Ordinal)
            && p123.Contains("`Sequential123`", StringComparison.Ordinal)
            && p123.Contains("alias", StringComparison.Ordinal)
            && p123.Contains("alternating sources", StringComparison.Ordinal)
            && p123.Contains("second top-level type", StringComparison.Ordinal)
            && p123.Contains("red 48392447519", StringComparison.Ordinal),
            "P10-123 contract: the P10-123 paragraph states the P10-121 green pin, the unwrapped history pins, the Header55 "
                + "plant on a source copy, the Sequential123 reach, the alternating-source recompute count and the kept "
                + "second top-level type limit, and cites its red",
            section.Length == 0 ? "section not found" : p123.Length == 0 ? "P10-123 paragraph not found" : p123);
        // P10-125: the P10-123 paragraph cites its green run (no board placeholder in any case or wording;
        // PlaceholderWiringProblem71 covers it).
        Check(p123.Contains("green 48395911942", StringComparison.Ordinal) && !BoardPlaceholder69(p123),
            "P10-125 contract: the P10-123 paragraph cites green 48395911942, not the board placeholder (any case or "
                + "wording)",
            section.Length == 0 ? "section not found" : p123.Length == 0 ? "P10-123 paragraph not found" : p123);
        var p125 = Paragraph("P10-125 (test tidy");
        Check(p125.Contains("green 48395911942", StringComparison.Ordinal)
            && p125.Contains("`Span125`", StringComparison.Ordinal)
            && p125.Contains("`PlaceholderWiring121`", StringComparison.Ordinal)
            && p125.Contains("history", StringComparison.Ordinal)
            && p125.Contains("`Wrapped125`", StringComparison.Ordinal)
            && p125.Contains("`using static System.Threading.Tasks.Task;`", StringComparison.Ordinal)
            && p125.Contains("`using T = Task;`", StringComparison.Ordinal)
            && p125.Contains("comment", StringComparison.Ordinal)
            && p125.Contains("red 52602481706", StringComparison.Ordinal),
            "P10-125 contract: the P10-125 paragraph states the P10-123 green pin, the planted Cuts107 span read, the "
                + "PlaceholderWiring121 header history, the shared Wrapped125 and the Sequential123 comment, using static "
                + "and short alias readings, and cites its red",
            section.Length == 0 ? "section not found" : p125.Length == 0 ? "P10-125 paragraph not found" : p125);
    }

    static void McpUnsearchable41(string scratch, Action<bool, string, string> Check, Action<string, string> skip)
    {
        const string RelativeName = "p10-41.json";
        var absent = Path.Combine(scratch, "p10-41-absent.json");
        var cases = new List<(string Tool, string Parameter, string Expected, System.Text.Json.Nodes.JsonObject Arguments)>();
        void Add(string tool, string code, (string Parameter, string Detail)[] paths, System.Text.Json.Nodes.JsonObject? extra = null)
        {
            foreach (var (parameter, detail) in paths)
            {
                var arguments = new System.Text.Json.Nodes.JsonObject();
                foreach (var (name, _) in paths) arguments[name] = name == parameter ? RelativeName : absent;
                if (extra is not null) foreach (var (key, value) in extra) arguments[key] = value?.DeepClone();
                cases.Add((tool, parameter, JsonSerializer.Serialize(new { status = "failed", code, detail }), arguments));
            }
        }
        Add("audit_verify", "audit_verify_path_invalid", new[] { ("log_path", "log"), ("anchor_path", "anchor") });
        Add("diff_intent", "diff_intent_path_invalid", new[] { ("project_path", "project"), ("intent_path", "intent") });
        Add("doc_realized", "doc_realized_path_invalid", new[] { ("record", "record"), ("fixture", "fixture"), ("assignments", "assignments") },
            new System.Text.Json.Nodes.JsonObject { ["document"] = "00000000-0000-0000-0000-000000000000-00000001" });
        Add("doc_update", "doc_update_path_invalid", new[] { ("before", "before"), ("after", "after"), ("realized", "realized"), ("bindings", "bindings"), ("dependents", "dependents") });
        Add("generate_prototypes", "generate_prototypes_path_invalid", new[] { ("request", "request") });
        Add("generate_typology", "generate_typology_path_invalid", new[] { ("request_path", "request") });
        Add("plan_layouts", "plan_layouts_path_invalid", new[] { ("brief", "brief") });
        Add("skills_lock_verify", "skills_lock_path_invalid", new[] { ("skills_path", "skills"), ("lock_path", "lock") });
        Check(cases.Count == 17 && cases.Select(c => c.Tool).Distinct().Count() == 8, "P10-41 MCP unsearchable (macOS): fixture: 17 cases over eight tools", cases.Count.ToString(CultureInfo.InvariantCulture));
        string Label(string mode, string what) => "P10-41 MCP unsearchable " + mode + " (macOS): " + what;
        var modes = new[] { "cwd", "parent" };
        var why = !OperatingSystem.IsMacOS() ? (OperatingSystem.IsLinux() ? "macOS only here: Linux runs these cases in tests/mcp (P10-35 Unsearchable)" : "macOS only: Windows has no Unix permission bits")
            : PrivilegeSkip(scratch, "p10-41-mcp-probe");
        var ran = 0;
        if (why is not null)
        {
            foreach (var mode in modes) foreach (var c in cases) skip(Prefix + Label(mode, c.Tool + " " + c.Parameter), why);
        }
        else
        {
            var server = new Bim.Mcp.McpServer();
            var original = Environment.CurrentDirectory;
            foreach (var mode in modes)
            {
                var parent = Path.Combine(scratch, "p10-41-mcp-" + mode);
                var cwd = Path.Combine(parent, "cwd");
                var locked = mode == "cwd" ? cwd : parent;
                // P10-43: the mode's directories are created inside the try, and the finally restores the owner mode of
                // both, the working directory and removes them even when a CreateDirectory, chmod or case throws.
                var cleanup = "";
                try
                {
                    Directory.CreateDirectory(cwd);
                    var measured = new List<(string Label, bool Ok, string Detail)>();
                    foreach (var (tool, parameter, expected, arguments) in cases)
                    {
                        var request = new System.Text.Json.Nodes.JsonObject { ["jsonrpc"] = "2.0", ["id"] = 41, ["method"] = "tools/call", ["params"] = new System.Text.Json.Nodes.JsonObject { ["name"] = tool, ["arguments"] = arguments.DeepClone() } }.ToJsonString();
                        var capturedError = new StringWriter();
                        var probe = "";
                        string? response = null;
                        var (thrown, restore) = Locked43(cwd, locked, original, Chmod, () =>
                        {
                            try { Path.GetFullPath(RelativeName); probe = "GetFullPath accepted"; }
                            catch (Exception failure) { probe = "GetFullPath threw " + failure.GetType().FullName; }
                            Console.SetError(capturedError);
                            response = server.Handle(request);
                        });
                        if (thrown.Length > 0) thrown = "threw " + thrown;
                        if (restore.Length > 0) thrown += " restore " + restore;
                        string text = "", isError = "";
                        try
                        {
                            var node = response is null ? null : System.Text.Json.Nodes.JsonNode.Parse(response);
                            text = node?["result"]?["content"]?[0]?["text"]?.GetValue<string>() ?? "";
                            isError = node?["result"]?["isError"]?.ToJsonString() ?? "";
                            if (text.Length == 0) text = response ?? "";
                        }
                        catch (Exception failure) { thrown += " response " + failure.Message; }
                        text = text.Replace(scratch, "<scratch>", StringComparison.Ordinal);
                        var stderr = capturedError.ToString().Trim();
                        var ok = probe == "GetFullPath threw System.UnauthorizedAccessException" && isError == "true" && text == expected && stderr.Length == 0 && thrown.Length == 0;
                        ran++;
                        measured.Add((tool + " " + parameter, ok, probe + "; isError " + isError + " " + text + (stderr.Length > 0 ? " stderr " + stderr : "") + (thrown.Length > 0 ? " " + thrown : "")));
                    }
                    // Every case runs before the first check, so one failing check names every observed outcome.
                    var failing = string.Join(" || ", measured.Where(m => !m.Ok).Select(m => m.Label + " => " + m.Detail));
                    foreach (var (label, ok, detail) in measured)
                        Check(ok, Label(mode, label + ": GetFullPath throws UnauthorizedAccessException, isError, exactly the tool's <tool>_path_invalid line, nothing on stderr"),
                            ok ? "" : detail + " | failing cases: " + failing);
                    Check(Environment.CurrentDirectory == original, Label(mode, "the working directory is restored (finally)"), Environment.CurrentDirectory + " != " + original);
                }
                catch (Exception failure) { Check(false, Label(mode, "the cases run without an exception"), failure.GetType().FullName + ": " + failure.Message); }
                finally { cleanup = Cleanup43(parent, original); }
                Check(cleanup.Length == 0 && !Directory.Exists(parent), Label(mode, "the owner mode, the working directory and the case directory are restored (finally)"), cleanup);
            }
        }
        if (why is null) Check(ran == 34, "P10-41 MCP unsearchable (macOS): every case of both modes ran on a non-root macOS runner", "ran " + ran.ToString(CultureInfo.InvariantCulture) + " of 34");
        if (OperatingSystem.IsMacOS() && Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true")
            Check(why is null, "P10-41 MCP unsearchable (macOS): the GitHub Actions macOS runner is non-root, so the cases run", why ?? "");
    }

    // ---- P10-43: restore helpers, their fault-injection self-test and the McpServer generic-catch sweep ----
    const UnixFileMode Owner43 = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    // Runs body with the working directory set to cwd and locked made mode 000 through lockWith (Chmod in the cases; the
    // self-test plants one that throws). Whatever throws (SetCurrentDirectory, the lock or the body), every restore step
    // runs on its own in the finally: Console.Error, the owner mode of locked (the real Chmod) and the original working
    // directory. Returns what threw ("" when nothing did) and which restore step threw ("" when every step restored).
    static (string Thrown, string Restore) Locked43(string cwd, string locked, string original, Action<string, UnixFileMode> lockWith, Action body)
    {
        var previousError = Console.Error;
        var thrown = "";
        var restore = "";
        try
        {
            Directory.SetCurrentDirectory(cwd);
            lockWith(locked, UnixFileMode.None);
            body();
        }
        catch (Exception failure) { thrown = failure.GetType().FullName + ": " + failure.Message; }
        finally
        {
            Console.SetError(previousError);
            restore = Restore43(locked, original);
        }
        return (thrown, restore);
    }

    // Each step in its own try: the owner mode of every directory given (in order, so a parent before its child) and the
    // working directory. Returns the steps that threw, "" when all restored.
    static string Restore43(string locked, string original, params string[] more)
    {
        var problems = new List<string>();
        foreach (var directory in more.Prepend(locked))
        {
            // A later directory is skipped when absent (its parent is restored first, so the test is meaningful).
            if (directory != locked && !Directory.Exists(directory)) continue;
            try { Chmod(directory, Owner43); }
            catch (Exception failure) { problems.Add("chmod " + failure.GetType().Name + ": " + failure.Message); }
        }
        try { Directory.SetCurrentDirectory(original); }
        catch (Exception failure) { problems.Add("cwd " + failure.GetType().Name + ": " + failure.Message); }
        return string.Join("; ", problems);
    }

    // A mode's finally: restores the owner mode of parent then parent/cwd (each when present), the working directory, and
    // removes parent. Returns what failed, "" when everything was restored and removed.
    static string Cleanup43(string parent, string original)
    {
        if (!Directory.Exists(parent))
        {
            try { Directory.SetCurrentDirectory(original); return ""; }
            catch (Exception failure) { return "cwd " + failure.GetType().Name + ": " + failure.Message; }
        }
        var problems = Restore43(parent, original, Path.Combine(parent, "cwd"));
        try { Directory.Delete(parent, true); }
        catch (Exception failure) { problems += (problems.Length > 0 ? "; " : "") + "delete " + failure.GetType().Name + ": " + failure.Message; }
        return problems;
    }

    // Fault injection on Linux and macOS non-root runners (Windows: no Unix permission bits; root: mode 000 does not deny):
    // 1. a planted lock that makes the directory mode 000 and then throws: the body does not run, the throw is reported,
    //    the owner mode and the working directory are restored; 2. a CreateDirectory that throws inside the locked body
    //    (a child of the mode-000 parent): the same restore; 3. Cleanup43 after both directories were left mode 000 restores
    //    them and removes the case directory.
    static void RestoreSelfTest43(string scratch, Action<bool, string, string> Check, Action<string, string> skip)
    {
        string Label(string what) => "P10-43 restore self-test: " + what;
        var why = OperatingSystem.IsWindows() ? "Unix permission bits (chmod 000) only" : PrivilegeSkip(scratch, "p10-43-restore-probe");
        if (why is not null)
        {
            foreach (var what in new[] { "planted chmod throw", "CreateDirectory throw", "cleanup of mode-000 directories" }) skip(Prefix + Label(what), why);
            return;
        }
        var original = Environment.CurrentDirectory;
        var errorBefore = Console.Error;
        var parent = Path.Combine(scratch, "p10-43-restore");
        var cwd = Path.Combine(parent, "cwd");
        Directory.CreateDirectory(cwd);
        string Mode(string path)
        {
            if (OperatingSystem.IsWindows()) return "windows";
            try { return File.GetUnixFileMode(path).ToString(); }
            catch (Exception failure) { return failure.GetType().Name; }
        }
        var owner = Owner43.ToString();
        try
        {
            var bodyRan = false;
            var planted = Locked43(cwd, cwd, original, (path, mode) => { Chmod(path, mode); throw new IOException("planted P10-43 chmod"); }, () => bodyRan = true);
            Check(planted.Thrown == "System.IO.IOException: planted P10-43 chmod" && !bodyRan && planted.Restore.Length == 0 && Mode(cwd) == owner
                && Environment.CurrentDirectory == original && ReferenceEquals(Console.Error, errorBefore),
                Label("a chmod that throws after making the directory mode 000: the owner mode, the working directory and Console.Error are restored"),
                planted.Thrown + "; body ran " + bodyRan + "; restore '" + planted.Restore + "'; mode " + Mode(cwd) + "; cwd " + Environment.CurrentDirectory);
            var child = Path.Combine(parent, "child");
            var created = Locked43(cwd, parent, original, Chmod, () => Directory.CreateDirectory(child));
            Check(created.Thrown.StartsWith("System.UnauthorizedAccessException: ", StringComparison.Ordinal) && created.Restore.Length == 0 && Mode(parent) == owner
                && Environment.CurrentDirectory == original && !Directory.Exists(child),
                Label("a CreateDirectory that throws under the mode-000 parent: the owner mode and the working directory are restored, nothing created"),
                created.Thrown + "; restore '" + created.Restore + "'; mode " + Mode(parent) + "; cwd " + Environment.CurrentDirectory);
            Chmod(cwd, UnixFileMode.None);
            Chmod(parent, UnixFileMode.None);
            var cleanup = Cleanup43(parent, original);
            Check(cleanup.Length == 0 && !Directory.Exists(parent) && Environment.CurrentDirectory == original,
                Label("Cleanup43 restores a mode-000 parent and cwd and removes them"), cleanup);
        }
        finally { Cleanup43(parent, original); }
    }

    // The McpServer.CallTool generic catch (catch (Exception e) { text = Failed(e.Message); isError = true; }) is the CLI
    // Program generic catch's twin (interfaces/cli/Program.cs: {"status":"failed","code":<message>}), which the MCP tools'
    // CLI byte equality relies on (diff, validate, room and plan carry Core's failure codes through it). Sweep: every listed
    // tool's Execute is replaced, in a fresh server, by a planted throw (IOException, UnauthorizedAccessException and
    // InvalidOperationException whose message is a path-bearing runtime-style text; McpInvalidParamsException), called
    // through tools/call with its required arguments. Recorded (not changed, CLI parity): each answers isError with exactly
    // {"status":"failed","code":<message>} and nothing on stderr; McpInvalidParamsException answers -32602 with its message.
    // A real reachable case, plan with a missing store, is pinned against the runtime message and the CLI line.
    static void GenericCatch43(string scratch, string cliDll, Action<bool, string, string> Check)
    {
        string Label(string what) => "P10-43 MCP generic catch: " + what;
        var server = new Bim.Mcp.McpServer();
        SweepFixtureSelfTest45(Check);
        var fixture = SweepFixture45(server);
        Check(fixture.Problem is null, Label("P10-45 fixture: McpServer's private instance ToolSpec[] 'tools' field, ToolSpec's string Name, array Parameters, settable Func<JsonElement,(string,bool)> Execute and record <Clone>$ are readable by reflection"),
            fixture.Problem ?? "");
        if (fixture.Problem is not null) return;
        var tools = fixture.Tools!;
        var nameProperty = fixture.Name!;
        var parametersProperty = fixture.Parameters!;
        var executeProperty = fixture.Execute!;
        var clone = fixture.Clone!;
        var listing = System.Text.Json.Nodes.JsonNode.Parse(server.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\"}") ?? "null");
        var listed = listing?["result"]?["tools"]?.AsArray().Select(tool => tool?["name"]?.GetValue<string>() ?? "").ToArray() ?? Array.Empty<string>();
        var names = Enumerable.Range(0, tools.Length).Select(i => (string)nameProperty.GetValue(tools.GetValue(i))!).ToArray();
        Check(names.Length > 16 && listed.SequenceEqual(names, StringComparer.Ordinal), Label("fixture: the swept array is the tools/list listing (core and revit_* tools)"),
            names.Length.ToString(CultureInfo.InvariantCulture) + " swept, " + listed.Length.ToString(CultureInfo.InvariantCulture) + " listed");
        System.Text.Json.Nodes.JsonNode? Value(string type) => type switch
        {
            "string" => "p10-43",
            "object" => new System.Text.Json.Nodes.JsonObject(),
            "integer" => 0,
            "boolean" => false,
            "array" => new System.Text.Json.Nodes.JsonArray("p10-43"),
            _ => null,
        };
        var planted = new (string Kind, Func<string, Exception> Make)[]
        {
            ("IOException", message => new IOException(message)),
            ("UnauthorizedAccessException", message => new UnauthorizedAccessException(message)),
            ("InvalidOperationException", message => new InvalidOperationException(message)),
            ("McpInvalidParamsException", message => new Bim.Mcp.McpInvalidParamsException(message)),
        };
        var swept = 0;
        for (var i = 0; i < tools.Length; i++)
        {
            var original = tools.GetValue(i)!;
            var name = names[i];
            var arguments = new System.Text.Json.Nodes.JsonObject();
            foreach (var parameter in (Array)parametersProperty.GetValue(original)!)
            {
                var parameterType = parameter!.GetType();
                if (!(bool)parameterType.GetProperty("Required")!.GetValue(parameter)!) continue;
                arguments[(string)parameterType.GetProperty("Name")!.GetValue(parameter)!] = Value((string)parameterType.GetProperty("Type")!.GetValue(parameter)!);
            }
            var problems = new List<string>();
            // P10-45: the planted Execute counts its calls, so a server that stops reading the swapped array fails loudly.
            var calls = 0;
            foreach (var (kind, make) in planted)
            {
                var message = "Access to the path '" + Path.Combine(scratch, "p10-43-planted", name + ".json") + "' is denied (planted " + kind + ").";
                Func<JsonElement, (string, bool)> throwing = _ => { calls++; throw make(message); };
                var copy = clone.Invoke(original, null)!;
                executeProperty.SetValue(copy, throwing);
                var request = new System.Text.Json.Nodes.JsonObject { ["jsonrpc"] = "2.0", ["id"] = 43, ["method"] = "tools/call", ["params"] = new System.Text.Json.Nodes.JsonObject { ["name"] = name, ["arguments"] = arguments.DeepClone() } }.ToJsonString();
                var previousError = Console.Error;
                var capturedError = new StringWriter();
                string? response = null;
                var thrown = "";
                try
                {
                    tools.SetValue(copy, i);
                    Console.SetError(capturedError);
                    response = server.Handle(request);
                }
                catch (Exception failure) { thrown = " threw " + failure.GetType().FullName + ": " + failure.Message; }
                finally
                {
                    Console.SetError(previousError);
                    tools.SetValue(original, i);
                }
                var node = response is null ? null : System.Text.Json.Nodes.JsonNode.Parse(response);
                bool ok;
                if (kind == "McpInvalidParamsException")
                    ok = node?["error"]?["code"]?.GetValue<int>() == -32602 && node?["error"]?["message"]?.GetValue<string>() == message && node?["result"] is null && node?["id"]?.GetValue<int>() == 43;
                else
                    ok = node?["result"]?["isError"]?.GetValue<bool>() == true && node?["result"]?["content"]?[0]?["text"]?.GetValue<string>() == JsonSerializer.Serialize(new { status = "failed", code = message })
                        && node?["result"]?["content"]?.AsArray().Count == 1 && node?["error"] is null;
                if (!ok || capturedError.ToString().Length > 0 || thrown.Length > 0)
                    problems.Add(kind + " => " + (response ?? "no response") + (capturedError.ToString().Length > 0 ? " stderr " + capturedError.ToString().Trim() : "") + thrown);
            }
            if (calls != planted.Length)
                problems.Add("P10-45 fixture: the planted Execute ran " + calls.ToString(CultureInfo.InvariantCulture) + " of " + planted.Length.ToString(CultureInfo.InvariantCulture) + " times (the server does not call the swapped tools array element)");
            swept++;
            Check(problems.Count == 0, Label(name + ": a planted throw escaping Execute answers isError {\"status\":\"failed\",\"code\":<its message>} (McpInvalidParamsException: -32602), nothing on stderr"),
                string.Join(" || ", problems).Replace(scratch, "<scratch>", StringComparison.Ordinal));
        }
        Check(swept == names.Length && names.SequenceEqual(Enumerable.Range(0, tools.Length).Select(i => (string)nameProperty.GetValue(tools.GetValue(i))!), StringComparer.Ordinal),
            Label("every listed tool was swept and the server's tools are restored"), swept.ToString(CultureInfo.InvariantCulture) + " of " + names.Length.ToString(CultureInfo.InvariantCulture));

        // Real reachable case (every host): plan with a store directory that does not exist. ProjectStore.Read's
        // DirectoryNotFoundException reaches the generic catch, so the code is the runtime message carrying the absolute
        // path, byte-equal to the CLI plan verb's Program generic-catch line (exit 1, empty stderr). Recorded, not changed.
        var missing = Path.Combine(scratch, "p10-43-missing-store");
        string runtime;
        try { File.ReadAllText(Path.Combine(missing, "project.json")); runtime = "read succeeded"; }
        catch (Exception failure) { runtime = failure.Message; }
        var expected = JsonSerializer.Serialize(new { status = "failed", code = runtime });
        var planRequest = new System.Text.Json.Nodes.JsonObject { ["jsonrpc"] = "2.0", ["id"] = 44, ["method"] = "tools/call", ["params"] = new System.Text.Json.Nodes.JsonObject { ["name"] = "plan", ["arguments"] = new System.Text.Json.Nodes.JsonObject { ["store_path"] = missing, ["desired"] = new System.Text.Json.Nodes.JsonObject() } } }.ToJsonString();
        var planNode = System.Text.Json.Nodes.JsonNode.Parse(new Bim.Mcp.McpServer().Handle(planRequest) ?? "null");
        var planText = planNode?["result"]?["content"]?[0]?["text"]?.GetValue<string>() ?? "";
        Check(runtime.Contains(missing, StringComparison.Ordinal) && planNode?["result"]?["isError"]?.GetValue<bool>() == true && planText == expected,
            Label("plan with a missing store: isError with the runtime message (absolute path) as the code"), (planText + " | runtime " + runtime).Replace(scratch, "<scratch>", StringComparison.Ordinal));
        var desired = Path.Combine(scratch, "p10-43-desired.json");
        File.WriteAllText(desired, "{}\n", new UTF8Encoding(false));
        MethodInfo? entry = null;
        try { entry = Assembly.LoadFrom(cliDll).EntryPoint; }
        catch (Exception error) when (error is IOException or BadImageFormatException) { Check(false, Label("the Release CLI assembly loads"), error.Message); }
        if (entry is null) { Check(false, Label("the Release CLI assembly has an entry point"), cliDll); return; }
        var cli = Invoke(entry, new[] { "plan", missing, desired });
        Check(cli.Exit == 1 && cli.Error.Length == 0 && cli.Line == planText, Label("plan with a missing store: the MCP text equals the CLI plan line (exit 1, empty stderr)"),
            ("exit " + cli.Exit.ToString(CultureInfo.InvariantCulture) + " " + cli.Line + " " + cli.Error + " | mcp " + planText).Replace(scratch, "<scratch>", StringComparison.Ordinal));
    }

    // P10-45: the sweep's reflection dependence on McpServer internals, named one by one so a rename or reshape fails loudly
    // with the missing piece: a private instance field "tools" holding an array; its element type's string Name, array
    // Parameters, writable Func<JsonElement, (string Text, bool IsError)> Execute and the record clone method "<Clone>$"
    // returning that type. Problem is null when every piece is present.
    static (Array? Tools, PropertyInfo? Name, PropertyInfo? Parameters, PropertyInfo? Execute, MethodInfo? Clone, string? Problem) SweepFixture45(object server)
    {
        var type = server.GetType();
        var field = type.GetField("tools", BindingFlags.NonPublic | BindingFlags.Instance);
        if (field is null) return (null, null, null, null, null, "no private instance field 'tools' on " + type.FullName);
        if (field.GetValue(server) is not Array tools) return (null, null, null, null, null, "field 'tools' is not an array: " + field.FieldType.FullName);
        var spec = tools.GetType().GetElementType()!;
        var name = spec.GetProperty("Name");
        if (name is null || name.PropertyType != typeof(string)) return (tools, null, null, null, null, spec.Name + " has no string property 'Name'");
        var parameters = spec.GetProperty("Parameters");
        if (parameters is null || !parameters.PropertyType.IsArray) return (tools, name, null, null, null, spec.Name + " has no array property 'Parameters'");
        var execute = spec.GetProperty("Execute");
        if (execute is null || execute.PropertyType != typeof(Func<JsonElement, (string, bool)>) || !execute.CanWrite)
            return (tools, name, parameters, null, null, spec.Name + " has no writable Func<JsonElement, (string, bool)> property 'Execute'" + (execute is null ? "" : ": " + execute.PropertyType.Name + (execute.CanWrite ? "" : " read-only")));
        var clone = spec.GetMethod("<Clone>$");
        if (clone is null || clone.GetParameters().Length != 0 || !spec.IsAssignableFrom(clone.ReturnType)) return (tools, name, parameters, execute, null, spec.Name + " has no record clone method '<Clone>$' (not a record)");
        return (tools, name, parameters, execute, clone, null);
    }

    sealed record NoExecute45(string Name, string[] Parameters);
    sealed record WrongExecute45(string Name, string[] Parameters, Func<int, int> Execute);
    sealed class Holder45<T>
    {
        readonly T[] tools;
        public Holder45(T[] tools) => this.tools = tools;
        public int Count => tools.Length;
    }

    // P10-45 self-test of SweepFixture45 (every host): an object without the field, a tools element without Execute and one
    // with an Execute of another type are each refused with that piece named; the real McpServer is accepted.
    static void SweepFixtureSelfTest45(Action<bool, string, string> Check)
    {
        var none = SweepFixture45(new object()).Problem ?? "accepted";
        var noExecute = new Holder45<NoExecute45>(new[] { new NoExecute45("n", Array.Empty<string>()) });
        var missing = SweepFixture45(noExecute).Problem ?? "accepted";
        var wrongExecute = new Holder45<WrongExecute45>(new[] { new WrongExecute45("n", Array.Empty<string>(), x => x) });
        var wrong = SweepFixture45(wrongExecute).Problem ?? "accepted";
        Check(noExecute.Count == 1 && wrongExecute.Count == 1 && none.Contains("'tools'", StringComparison.Ordinal) && missing.Contains("'Execute'", StringComparison.Ordinal)
            && wrong.Contains("'Execute': Func`2", StringComparison.Ordinal),
            "P10-45 MCP generic catch: fixture self-test: a missing tools field and a missing or mistyped Execute are refused by name", none + " | " + missing + " | " + wrong);
    }

    // Linux, as measured (see the contract section P10-41): GetFullPath accepts the relative lock; the read of a lock under
    // the mode-000 directory reports it missing, and pin's exclusive write is refused write_failed.
    const string LockMissing41 = """{"status":"failed","code":"lock_missing","subject":"skills.lock.json","detail":"lock file not found"}""";

    // P10-43: null when line is exactly the members status failed, code write_failed, subject skills.lock.json and a string
    // detail that names denied and ends "' is denied." (the .NET UnauthorizedAccessException path message's suffix), else
    // what differs. The rest of the detail (the message's wording before the path) is not pinned.
    static string? WriteFailed43(string line, string denied)
    {
        System.Text.Json.Nodes.JsonObject? node;
        try { node = System.Text.Json.Nodes.JsonNode.Parse(line) as System.Text.Json.Nodes.JsonObject; }
        catch (JsonException error) { return "not JSON: " + error.Message; }
        if (node is null) return "not a JSON object";
        System.Text.Json.Nodes.JsonObject members = node;
        var names = string.Join(",", members.Select(member => member.Key));
        if (names != "status,code,subject,detail") return "members " + names + " (want status,code,subject,detail)";
        string? Text(string name) => members[name] is System.Text.Json.Nodes.JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
        if (Text("status") != "failed" || Text("code") != "write_failed") return "status/code " + Text("status") + "/" + Text("code");
        if (Text("subject") != LockName39) return "subject " + Text("subject");
        var detail = Text("detail");
        if (detail is null) return "detail is not a string";
        if (!detail.EndsWith("' is denied.", StringComparison.Ordinal)) return "detail does not end \"' is denied.\": " + detail;
        if (!detail.Contains("'" + denied + "'", StringComparison.Ordinal)) return "detail does not name '" + denied + "': " + detail;
        return null;
    }

    // Self-test of WriteFailed43 (every host): the P10-41 measured shape and a reworded prefix are accepted; another code,
    // subject, suffix, path, member order or a missing detail are refused.
    static void WriteFailed43SelfTest(Action<bool, string, string> Check)
    {
        const string Denied = "<scratch>/p/cwd/skills.lock.json.<guid>.tmp";
        string Line(string code, string subject, string detail) => JsonSerializer.Serialize(new { status = "failed", code, subject, detail });
        var measured = Line("write_failed", LockName39, "Access to the path '" + Denied + "' is denied.");
        var accepted = new[] { measured, Line("write_failed", LockName39, "Permission refused for the path '" + Denied + "' is denied.") };
        var refused = new[]
        {
            Line("write_error", LockName39, "Access to the path '" + Denied + "' is denied."),
            Line("write_failed", "other.json", "Access to the path '" + Denied + "' is denied."),
            Line("write_failed", LockName39, "Access to the path '" + Denied + "' is refused."),
            Line("write_failed", LockName39, "Access to the path '<scratch>/q/cwd' is denied."),
            JsonSerializer.Serialize(new { status = "failed", subject = LockName39, code = "write_failed", detail = "Access to the path '" + Denied + "' is denied." }),
            JsonSerializer.Serialize(new { status = "failed", code = "write_failed", subject = LockName39 }),
            "not json",
        };
        var wrong = accepted.Where(line => WriteFailed43(line, Denied) is not null).Concat(refused.Where(line => WriteFailed43(line, Denied) is null)).ToArray();
        Check(wrong.Length == 0, "P10-43 write_failed matcher self-test: accepts the measured shape and a reworded prefix, refuses another code, subject, suffix, path, member order or a missing detail",
            string.Join(" || ", wrong));
    }

    // P10-45: the restore problems of every call, each named by its call ("" when every call restored).
    static string RestoreProblems45(params (string Call, string Problem)[] calls) =>
        string.Join("; ", calls.Where(call => call.Problem.Length > 0).Select(call => call.Call + " call: " + call.Problem));

    // P10-45 self-test (every host): a problem of the first call is kept when the second call restores, both are kept
    // when both fail, none when both restore.
    static void RestoreProblemsSelfTest45(Action<bool, string, string> Check)
    {
        var first = RestoreProblems45(("reference", "chmod IOException: planted"), ("locked", ""));
        var both = RestoreProblems45(("reference", "chmod IOException: a"), ("locked", "cwd IOException: b"));
        var none = RestoreProblems45(("reference", ""), ("locked", ""));
        Check(first == "reference call: chmod IOException: planted" && both == "reference call: chmod IOException: a; locked call: cwd IOException: b" && none.Length == 0,
            "P10-45 lock verbs restore aggregation self-test: the reference call's problem survives a clean locked call, both are kept, none when both restore",
            first + " | " + both + " | " + none);
    }

    static void LockVerbsUnsearchable41(string root, string scratch, string cliDll, Action<bool, string, string> Check, Action<string, string> skip)
    {
        const string Gamma = "bim.test.gamma";
        const string Delta = "bim.test.delta";
        const string Caba = "ar.caba.codigo-edificacion";
        const string Stub = "xx.example.codigo-ejemplo";
        var verbs = new[] { "jurisdiction-resolve", "skills-lock pin", "skills-lock update", "skills-lock unpin" };
        var modes = new[] { "cwd", "parent" };
        string Label(string mode, string what) => "P10-41 lock verbs, unsearchable " + mode + ": " + what;
        var why = OperatingSystem.IsWindows() ? "Unix permission bits (chmod 000) only" : PrivilegeSkip(scratch, "p10-41-lock-probe");
        var ran = 0;
        if (why is not null)
        {
            foreach (var mode in modes) foreach (var verb in verbs) skip(Prefix + Label(mode, verb + " relative lock"), why);
        }
        else
        {
            Assembly? cli = null;
            try { cli = Assembly.LoadFrom(cliDll); }
            catch (Exception error) when (error is IOException or BadImageFormatException) { Check(false, "the Release CLI assembly loads", error.Message); }
            var entry = cli?.EntryPoint;
            if (entry is null) { Check(false, "the Release CLI assembly has an entry point", cliDll); return; }
            var original = Environment.CurrentDirectory;
            var exitBefore = Environment.ExitCode;
            var repositorySkills = Path.Combine(root, "skills");
            var outside = Path.Combine(scratch, "p10-41-lock-outside");
            var skills = Path.Combine(outside, "skills");
            foreach (var pack in new[] { Gamma, Delta })
            {
                Directory.CreateDirectory(Path.Combine(skills, pack));
                File.WriteAllBytes(Path.Combine(skills, pack, "skill.json"), new UTF8Encoding(false).GetBytes(
                    "{\"manifest_version\":1,\"id\":\"" + pack + "\",\"version\":\"1.0.0\",\"kind\":\"qa\",\"description\":\"P10-41 lock pack\",\"priority\":10}\n"));
            }
            var skillsDigest = string.Join("|", Directory.GetFiles(skills, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal).Select(f => f + ":" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f)))));
            var macOS = OperatingSystem.IsMacOS();
            // The scratch directory and any 32-hex-digit name (a temporary lock's Guid) are replaced after serialization, in
            // the measured line and the expected line alike.
            string Normalize(string line) => System.Text.RegularExpressions.Regex.Replace(line.Replace(scratch, "<scratch>", StringComparison.Ordinal), "[0-9a-f]{32}", "<guid>");
            var pathInvalid = JsonSerializer.Serialize(new { status = "failed", code = "skills_lock_path_invalid", detail = "lock" });
            foreach (var mode in modes)
            {
                foreach (var verb in verbs)
                {
                    var label = Label(mode, verb + " relative lock");
                    var parent = Path.Combine(scratch, "p10-41-lock-" + mode + "-" + verb.Replace(' ', '-'));
                    var cwd = Path.Combine(parent, "cwd");
                    Directory.CreateDirectory(cwd);
                    var lockFile = Path.Combine(cwd, LockName39);
                    byte[]? lockBytes = verb switch
                    {
                        "jurisdiction-resolve" => Bim.Core.SkillLockFile.Serialize(Bim.Core.SkillLocking.Pin(repositorySkills, new[] { Caba, Stub })),
                        "skills-lock pin" => null,
                        _ => Bim.Core.SkillLockFile.Serialize(Bim.Core.SkillLocking.Pin(skills, new[] { Gamma, Delta })),
                    };
                    void Reset()
                    {
                        if (File.Exists(lockFile)) File.Delete(lockFile);
                        if (lockBytes is not null) File.WriteAllBytes(lockFile, lockBytes);
                    }
                    string[] args = verb switch
                    {
                        "jurisdiction-resolve" => new[] { "jurisdiction-resolve", "--code", "ar.caba", "--lock", LockName39 },
                        "skills-lock pin" => new[] { "skills-lock", "pin", skills, LockName39, Gamma },
                        "skills-lock update" => new[] { "skills-lock", "update", skills, LockName39 },
                        _ => new[] { "skills-lock", "unpin", skills, LockName39, Gamma },
                    };
                    var locked = mode == "cwd" ? cwd : parent;
                    // P10-45: each call returns its own restore problems, and the check below aggregates both calls'.
                    (int Exit, string Line, string Error, string Probe, string Restore) Call(bool lockIt)
                    {
                        var probe = "";
                        var restore = "";
                        (int Exit, string Line, string Error) run;
                        try
                        {
                            run = Invoke(entry, args, () =>
                            {
                                Directory.SetCurrentDirectory(cwd);
                                if (lockIt) Chmod(locked, UnixFileMode.None);
                                try { Path.GetFullPath(LockName39); probe = "GetFullPath accepted"; }
                                catch (Exception failure) { probe = "GetFullPath threw " + failure.GetType().FullName; }
                            });
                        }
                        finally
                        {
                            // P10-43: each restore step on its own (Restore43), so a throwing chmod still
                            // restores the working directory.
                            restore = Restore43(locked, original);
                        }
                        return (run.Exit, Normalize(run.Line), run.Error, probe, restore);
                    }
                    Reset();
                    var reference = Call(false);
                    var referenceWrote = File.Exists(lockFile);
                    Check(reference.Exit == 0 && reference.Error.Length == 0 && reference.Line.StartsWith("{\"status\":\"succeeded\"", StringComparison.Ordinal) && referenceWrote,
                        label + ": precondition: with the working directory searchable the relative lock succeeds", "exit " + reference.Exit.ToString(CultureInfo.InvariantCulture) + " " + reference.Line + " " + reference.Error);
                    Reset();
                    var entriesBefore = Directory.GetFileSystemEntries(cwd).Length;
                    var result = Call(true);
                    ran++;
                    var measured = result.Probe + "; exit " + result.Exit.ToString(CultureInfo.InvariantCulture) + " " + result.Line + (result.Error.Length > 0 ? " stderr " + result.Error : "");
                    var expectedProbe = macOS ? "GetFullPath threw System.UnauthorizedAccessException" : "GetFullPath accepted";
                    Check(result.Probe == expectedProbe, label + ": precondition: " + expectedProbe + " (" + (macOS ? "macOS" : "Linux") + ")", measured);
                    if (macOS || verb != "skills-lock pin")
                    {
                        var expected = macOS ? pathInvalid : LockMissing41;
                        Check(result.Exit == 1 && result.Line == expected && result.Error.Length == 0, label + ": exactly " + expected + " (exit 1, empty stderr)", measured);
                    }
                    else
                    {
                        // Linux pin: the exclusive write of the temporary lock (cwd mode) or the directory creation (parent
                        // mode) is denied. P10-43: the detail is the runtime's UnauthorizedAccessException message, so only
                        // the code, the subject, the denied path and the "' is denied." suffix are pinned (WriteFailed43),
                        // not the full text.
                        var denied = Normalize(mode == "cwd" ? Path.Combine(cwd, LockName39 + "." + new string('0', 32) + ".tmp") : cwd);
                        var problem = WriteFailed43(result.Line, denied);
                        Check(result.Exit == 1 && problem is null && result.Error.Length == 0,
                            label + ": write_failed, subject " + LockName39 + ", a detail naming " + denied + " and ending ' is denied.' (exit 1, empty stderr)", measured + (problem is null ? "" : " | " + problem));
                    }
                    var restoreProblem = RestoreProblems45(("reference", reference.Restore), ("locked", result.Restore));
                    Check(Environment.CurrentDirectory == original && restoreProblem.Length == 0, label + ": the working directory and the owner mode are restored after both calls (finally)",
                        Environment.CurrentDirectory + (Environment.CurrentDirectory == original ? "" : " != " + original) + " " + restoreProblem);
                    var after = File.Exists(lockFile) ? File.ReadAllBytes(lockFile) : null;
                    var unchanged = lockBytes is null ? after is null : after is not null && after.AsSpan().SequenceEqual(lockBytes);
                    Check(unchanged && Directory.GetFileSystemEntries(cwd).Length == entriesBefore && Directory.GetFileSystemEntries(parent).Length == 1,
                        label + ": the lock is unchanged and nothing is written", string.Join(",", Directory.GetFileSystemEntries(cwd).Concat(Directory.GetFileSystemEntries(parent))).Replace(scratch, "<scratch>", StringComparison.Ordinal));
                    Directory.Delete(parent, true);
                }
            }
            var skillsAfter = string.Join("|", Directory.GetFiles(skills, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal).Select(f => f + ":" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f)))));
            Check(skillsAfter == skillsDigest, Label("both", "the skills directory is unchanged"), "");
            Directory.Delete(outside, true);
            Check(Environment.ExitCode == exitBefore, Label("both", "Environment.ExitCode is restored (finally)"),
                Environment.ExitCode.ToString(CultureInfo.InvariantCulture) + ", before " + exitBefore.ToString(CultureInfo.InvariantCulture));
            Check(ran == 8, Label("both", "every case of both modes ran on a non-root runner"), "ran " + ran.ToString(CultureInfo.InvariantCulture) + " of 8");
        }
        if (!OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true")
            Check(why is null, "P10-41 lock verbs: the GitHub Actions Linux/macOS runner is non-root, so the cases run", why ?? "");
    }
}
