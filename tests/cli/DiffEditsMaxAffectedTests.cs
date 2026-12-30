using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Bim.Core;

// P3-96 `diff-edits --project project.json --edits edits.json [--max-affected n]`: the CLI face of the library's existing
// maxAffected bound (core/Bim.Core/IncrementalDiff.cs: a dirty closure larger than n is edit_bound_exceeded). Oracles, all
// against real Release CLI processes run from an empty working directory:
//   1. Fixture: wall A with three plans depending on it, an unrelated wall D with one plan. Updating A has a dirty closure
//      of exactly 4 (A and its three plans, counted here by hand), and the in-process library agrees
//      (IncrementalDiff.Diff(project, edits).Plan.DirtyIds.Length, and maxAffected 3 throws edit_bound_exceeded).
//   2. Without the flag stdout is UTF-8(JsonSerializer.Serialize(IncrementalDiff.Diff(project, edits).Plan)) plus the
//      newline, exit 0, no stderr. With n >= the closure (4, 5, 0004, int.MaxValue; and 0 for the empty edit set) stdout,
//      stderr and exit are those same bytes, in every flag position.
//   3. With n < the closure (3, 0; 0 and 1 for a closure of 2) stdout is {"status":"failed","code":"edit_bound_exceeded"}
//      plus the newline, exit 1, no stderr, in every flag position, matching the library's code in process.
//   4. Usage: a missing, flag-shaped, empty, signed, spaced, fractional, exponent, hex, non-ASCII-digit, non-numeric or
//      int32-overflowing value, a repeated flag and a mis-cased flag are diff_edits_usage, and usage wins over missing input
//      files; a valid n with a missing project is still input_not_found.
//   5. Static: DiffEditsCommand.Usage is the new shape; the value is parsed with NumberStyles.None and the invariant culture
//      and passed to IncrementalDiff.Diff.
internal static class DiffEditsMaxAffectedTests
{
    public static void Run(string root, string work, string dotnet, string cliDll, Action<bool, string, string> check)
    {
        var scratch = Path.Combine(work, "diff-edits-max-affected");
        Directory.CreateDirectory(scratch);
        void Check(bool condition, string name, string detail = "") => check(condition, "diff-edits --max-affected: " + name, detail);
        try { Checks(root, scratch, dotnet, cliDll, Check); }
        catch (Exception error) { Check(false, "oracle threw", error.GetType().Name + ": " + error.Message); }
    }

    static void Checks(string root, string scratch, string dotnet, string cliDll, Action<bool, string, string> report)
    {
        void Check(bool condition, string name, string detail = "") => report(condition, name, detail);
        var fixtures = Path.Combine(scratch, "fixtures");
        var cwd = Path.Combine(scratch, "cwd");
        Directory.CreateDirectory(fixtures);
        Directory.CreateDirectory(cwd);
        (int Exit, string Raw, string Err) Cli(params string[] arguments)
        {
            var start = new ProcessStartInfo(dotnet)
            {
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
                StandardOutputEncoding = new UTF8Encoding(false), WorkingDirectory = cwd,
            };
            start.ArgumentList.Add(cliDll);
            start.ArgumentList.Add("diff-edits");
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
        var nl = Environment.NewLine;
        var counter = 0;
        string Fixture(string name, string text) { var path = Path.Combine(fixtures, (++counter) + "-" + name); File.WriteAllText(path, text); return path; }

        // 1. Fixture.
        Guid G(int n) => Guid.Parse("00000000-0000-0000-0000-" + n.ToString("x12", System.Globalization.CultureInfo.InvariantCulture));
        var provenance = new Provenance("diff-edits max-affected fixture", "specified");
        Element Wall(Guid id, double x) => new(id, "wall", new[] { x, 0, x + 5, 0, 3, 0.2 }, Array.Empty<Guid>(), provenance);
        Element PlanDoc(Guid id, Guid wall) => new(id, "plan", Array.Empty<double>(), new[] { wall }, provenance);
        var a = Wall(G(0x10), 0);
        var d = Wall(G(0x20), 20);
        var project = new Project(G(1), 3, new[] { a, PlanDoc(G(0x11), a.Id), PlanDoc(G(0x12), a.Id), PlanDoc(G(0x13), a.Id), d, PlanDoc(G(0x21), d.Id) });
        var projectPath = Fixture("project.json", JsonSerializer.Serialize(project));
        var missing = Path.Combine(fixtures, "does-not-exist.json");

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
            var plan = IncrementalDiff.Diff(project, edits).Plan;
            var library = JsonSerializer.Serialize(plan);
            Check(plan.DirtyIds.Length == closure, "fixture: the library's dirty closure is the hand-counted " + closure + " (" + name + ")", plan.DirtyIds.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (closure > 0)
            {
                string libraryCode;
                try { IncrementalDiff.Diff(project, edits, closure - 1); libraryCode = "succeeded"; }
                catch (ArgumentException error) { libraryCode = error.Message; }
                Check(libraryCode == "edit_bound_exceeded", "fixture: the library refuses maxAffected " + (closure - 1) + " as edit_bound_exceeded (" + name + ")", libraryCode);
                Check(JsonSerializer.Serialize(IncrementalDiff.Diff(project, edits, closure).Plan) == library, "fixture: maxAffected = closure gives the unbounded plan (" + name + ")");
            }

            // 2. Without the flag: the library plan.
            var baseline = Cli("--project", projectPath, "--edits", editsPath);
            Check(baseline.Exit == 0 && baseline.Raw == library + nl && baseline.Err.Length == 0, "without the flag stdout is the library plan (" + name + ")", R(baseline));

            string[][] Placements(string value) => new[]
            {
                new[] { "--project", projectPath, "--edits", editsPath, "--max-affected", value },
                new[] { "--max-affected", value, "--project", projectPath, "--edits", editsPath },
                new[] { "--edits", editsPath, "--max-affected", value, "--project", projectPath },
            };
            var accepted = new List<string> { closure.ToString(System.Globalization.CultureInfo.InvariantCulture), (closure + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), "000" + closure.ToString(System.Globalization.CultureInfo.InvariantCulture), int.MaxValue.ToString(System.Globalization.CultureInfo.InvariantCulture) };
            foreach (var value in accepted)
                foreach (var args in Placements(value))
                {
                    var r = Cli(args);
                    Check(r.Exit == baseline.Exit && r.Raw == baseline.Raw && r.Err == baseline.Err, "--max-affected " + value + " >= closure " + closure + " prints the bytes without the flag (" + name + ", " + string.Join(" ", args.Select(x => x == projectPath ? "<p>" : x == editsPath ? "<e>" : x)) + ")", R(r));
                }

            // 3. Below the closure: edit_bound_exceeded.
            var refused = new List<string>();
            if (closure > 0) { refused.Add((closure - 1).ToString(System.Globalization.CultureInfo.InvariantCulture)); refused.Add("0"); }
            foreach (var value in refused.Distinct())
                foreach (var args in Placements(value))
                {
                    var r = Cli(args);
                    Check(r.Exit == 1 && r.Raw == Failed("edit_bound_exceeded") + nl && r.Err.Length == 0, "--max-affected " + value + " < closure " + closure + " is edit_bound_exceeded (" + name + ", " + string.Join(" ", args.Select(x => x == projectPath ? "<p>" : x == editsPath ? "<e>" : x)) + ")", R(r));
                }
        }

        // 4. Usage.
        var anyEdits = Fixture("usage.edits.json", JsonSerializer.Serialize(cases[0].Edits));
        var badValues = new[] { "", "-1", "+1", " 1", "1 ", "1.0", "1,0", "1e3", "0x10", "abc", "\u0663", "\uFF11", "2147483648", "99999999999999999999", "-0", "--project", "--max-affected" };
        foreach (var value in badValues)
        {
            var r = Cli("--project", projectPath, "--edits", anyEdits, "--max-affected", value);
            Check(r.Exit == 1 && r.Raw == Failed("diff_edits_usage") + nl && r.Err.Length == 0, "value [" + value + "] is diff_edits_usage", R(r));
        }
        var badShapes = new (string Name, string[] Args)[]
        {
            ("missing value at the end", new[] { "--project", projectPath, "--edits", anyEdits, "--max-affected" }),
            ("missing value in the middle", new[] { "--project", projectPath, "--max-affected", "--edits", anyEdits }),
            ("repeated", new[] { "--project", projectPath, "--edits", anyEdits, "--max-affected", "5", "--max-affected", "5" }),
            ("repeated, differing", new[] { "--max-affected", "5", "--project", projectPath, "--max-affected", "6", "--edits", anyEdits }),
            ("mis-cased flag", new[] { "--project", projectPath, "--edits", anyEdits, "--Max-Affected", "5" }),
            ("single-dash flag", new[] { "--project", projectPath, "--edits", anyEdits, "-max-affected", "5" }),
            ("flag without project", new[] { "--edits", anyEdits, "--max-affected", "5" }),
            ("flag alone", new[] { "--max-affected", "5" }),
            ("extra token", new[] { "--project", projectPath, "--edits", anyEdits, "--max-affected", "5", "extra" }),
            ("bad value wins over missing files", new[] { "--project", missing, "--edits", missing, "--max-affected", "-1" }),
            ("repeat wins over missing files", new[] { "--project", missing, "--edits", missing, "--max-affected", "1", "--max-affected", "1" }),
        };
        foreach (var (name, args) in badShapes)
        {
            var r = Cli(args);
            Check(r.Exit == 1 && r.Raw == Failed("diff_edits_usage") + nl && r.Err.Length == 0, name + " is diff_edits_usage", R(r));
        }
        var notFound = Cli("--project", missing, "--edits", anyEdits, "--max-affected", "5");
        Check(notFound.Exit == 1 && notFound.Raw == Failed("input_not_found") + nl, "a valid --max-affected with a missing project is still input_not_found", R(notFound));
        Check(Directory.GetFileSystemEntries(cwd).Length == 0, "nothing is written to the working directory", string.Join(", ", Directory.GetFileSystemEntries(cwd)));

        // 5. Static.
        Check(Bim.Cli.DiffEditsCommand.Usage == "usage: diff-edits --project project.json --edits edits.json [--max-affected n]", "DiffEditsCommand.Usage names [--max-affected n]", Bim.Cli.DiffEditsCommand.Usage);
        var source = File.ReadAllText(Path.Combine(root, "interfaces", "cli", "DiffEditsCommand.cs"));
        Check(source.Contains("int.TryParse(", StringComparison.Ordinal) && source.Contains("NumberStyles.None, CultureInfo.InvariantCulture", StringComparison.Ordinal),
            "the value is parsed as NumberStyles.None in the invariant culture");
        Check(source.Contains("IncrementalDiff.Diff(project, edits, maxAffected)", StringComparison.Ordinal), "the parsed bound is passed to IncrementalDiff.Diff");
    }
}
