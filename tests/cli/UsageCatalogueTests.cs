using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

// P1-90 the top-level usage catalogue: the `default:` usage of interfaces/cli/Program.cs (printed for an unknown verb as
// {"status":"failed","code":"usage: ..."}) lists every dispatched verb once, each with the argument shape of its own
// usage text. Oracles:
//   1. The real Release CLI, run with an unknown verb, exits 1 and prints a failed envelope whose decoded code equals the
//      default usage literal of Program.cs byte for byte.
//   2. Every case label of the dispatch switch in Program.cs starts exactly one segment of that usage (a segment starts at
//      the beginning or after " | " with a case label followed by a space or the end), and nothing precedes the first.
//   3. For every verb that has a usage text of its own (a `const string ...Usage` of its command source, or its
//      `ArgumentException("usage: ...")` in Program.cs) its segment equals that text without "usage: " and without a
//      trailing " (...)" note; revit-command's segment is its Usage plus the --deadline-seconds n its DeadlineUsage adds.
//      room, init, plan, commit-intent, diff, validate, native, evaluate and diff-intent (whose refusal is the bare code
//      diff_intent_usage) have no usage text of their own: present once.
//   4. Planted copies: a usage with one segment removed, one with a segment repeated, a Program.cs copy with an extra
//      planted case label, a segment with its option dropped, and a concatenated const are each detected or parsed.
internal static class UsageCatalogueTests
{
    // verb -> (command source under interfaces/cli, const name); the usage text each segment must match.
    static readonly (string Verb, string File, string Const)[] OwnUsage =
    {
        ("validate-change", "ValidateChangeCommand.cs", "Usage"),
        ("export-gltf", "GltfExportCommand.cs", "Usage"),
        ("export-obj", "ObjExportCommand.cs", "Usage"),
        ("export-stl", "StlExportCommand.cs", "Usage"),
        ("cad-draft", "CadCommand.cs", "DraftUsage"),
        ("cad-brief", "CadCommand.cs", "BriefUsage"),
        ("cad-plan-brief", "CadPlanBriefCommand.cs", "Usage"),
        ("mirror-drift", "MirrorDriftCommand.cs", "Usage"),
        ("mirror-drift-select", "MirrorDriftSelectCommand.cs", "Usage"),
        ("mirror-drift-adopt", "MirrorDriftAdoptCommand.cs", "Usage"),
        ("graph-query", "GraphQueryCommand.cs", "Usage"),
        ("skills-lock", "SkillLockCommand.cs", "Usage"),
        ("diff-edits", "DiffEditsCommand.cs", "Usage"),
        ("apply-edits", "ApplyEditsCommand.cs", "Usage"),
        ("apply-intent", "ApplyIntentCommand.cs", "Usage"),
        ("plan-commands", "PlanCommandsCommand.cs", "Usage"),
        ("doc-update", "DocUpdateCommand.cs", "Usage"),
        ("doc-realized", "DocRealizedWrite.cs", "Usage"),
        ("catalogue-report", "CatalogueReportCommand.cs", "Usage"),
        ("generate-prototypes", "GenerateCommand.cs", "Usage"),
        ("generate-typology", "GenerateTypologyCommand.cs", "Usage"),
        ("plan-layouts", "PlanLayoutsCommand.cs", "Usage"),
        ("analyze-circulation", "AnalyzeCirculationCommand.cs", "Usage"),
        ("plan-facade", "PlanFacadeCommand.cs", "Usage"),
        ("audit-verify", "AuditVerifyCommand.cs", "Usage"),
        ("bcf-export", "BcfExportCommand.cs", "Usage"),
        ("jurisdiction-resolve", "JurisdictionResolveCommand.cs", "Usage"),
        ("skill-list", "SkillListCommand.cs", "Usage"),
        ("skill-qa", "SkillQaReport.cs", "Usage"), // P5-83: the usage text lives in the shared read-only half
    };
    static readonly string[] InlineUsage = { "ifc-export", "reconcile", "open-project-check" };
    static readonly string[] NoOwnUsage = { "room", "init", "plan", "commit-intent", "diff", "validate", "native", "evaluate", "diff-intent" };

    public static void Run(string root, string work, string dotnet, string cliDll, Action<bool, string, string> check)
    {
        void Check(bool condition, string name, string detail = "") => check(condition, "usage-catalogue: " + name, detail);
        try { Checks(root, work, dotnet, cliDll, Check); }
        catch (Exception error) { Check(false, "oracle threw", error.GetType().Name + ": " + error.Message); }
    }

    static void Checks(string root, string work, string dotnet, string cliDll, Action<bool, string, string> report)
    {
        void Check(bool condition, string name, string detail = "") => report(condition, name, detail);
        var cli = Path.Combine(root, "interfaces", "cli");
        var program = File.ReadAllText(Path.Combine(cli, "Program.cs")).ReplaceLineEndings("\n");
        var usage = DefaultUsage(program);
        Check(usage is not null && usage.StartsWith("usage: ", StringComparison.Ordinal), "Program.cs has one default usage literal", usage ?? "<none>");
        if (usage is null) return;
        var verbs = CaseLabels(program);
        Check(verbs.Length >= 40 && verbs.Distinct(StringComparer.Ordinal).Count() == verbs.Length, "the dispatch switch has distinct case labels", string.Join(",", verbs));

        // 1. The real CLI prints the literal.
        var cwd = Path.Combine(work, "usage-catalogue");
        Directory.CreateDirectory(cwd);
        var start = new ProcessStartInfo(dotnet) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = new UTF8Encoding(false), WorkingDirectory = cwd };
        start.ArgumentList.Add(cliDll);
        start.ArgumentList.Add("no-such-verb");
        using (var process = Process.Start(start) ?? throw new InvalidOperationException("CLI process did not start: " + dotnet))
        {
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(120000)) { process.Kill(true); Check(false, "the CLI answers an unknown verb", "timed out"); return; }
            process.WaitForExit();
            string? status = null, code = null;
            try
            {
                using var document = JsonDocument.Parse(stdout.Result);
                status = document.RootElement.GetProperty("status").GetString();
                code = document.RootElement.GetProperty("code").GetString();
            }
            catch (Exception) { }
            Check(process.ExitCode == 1 && status == "failed" && code == usage && stderr.Result.Length == 0,
                "an unknown verb prints {status failed, code = the default usage literal} and exits 1", "exit " + process.ExitCode + " " + stdout.Result);
        }

        // 2. Every case label once.
        var problems = CatalogueProblems(usage, verbs);
        Check(problems.Length == 0, "every dispatched verb starts exactly one usage segment", string.Join("; ", problems));

        // 3. Segments equal each verb's own usage text.
        var expected = ExpectedSegments(cli, program);
        var covered = expected.Keys.Concat(NoOwnUsage).OrderBy(v => v, StringComparer.Ordinal).ToArray();
        Check(covered.SequenceEqual(verbs.OrderBy(v => v, StringComparer.Ordinal)), "every verb is either shape-checked or listed as having no usage text of its own",
            "unclassified: " + string.Join(",", verbs.Except(covered)) + " stale: " + string.Join(",", covered.Except(verbs)));
        var shapes = ShapeProblems(usage, verbs, expected);
        Check(shapes.Length == 0, "each segment equals its verb's own usage text (no usage: prefix, no trailing note)", string.Join("; ", shapes));
        Check(Segments(usage, verbs).TryGetValue("revit-command", out var revit) && revit.Count == 1
            && ConstUsage(File.ReadAllText(Path.Combine(cli, "RevitCommandOptions.cs")), "DeadlineUsage") is { } deadline && deadline.Contains("--deadline-seconds n", StringComparison.Ordinal),
            "revit-command's segment adds only the --deadline-seconds n of its DeadlineUsage");

        // 4. Planted copies.
        var segments = Segments(usage, verbs);
        if (segments.TryGetValue("export-stl", out var stl) && stl.Count == 1 && segments.TryGetValue("skill-qa", out var qa) && qa.Count == 1)
        {
            var removed = usage.Replace(" | " + stl[0], "", StringComparison.Ordinal);
            Check(CatalogueProblems(removed, verbs).Contains("missing: export-stl"), "planted: a usage without export-stl is detected", string.Join("; ", CatalogueProblems(removed, verbs)));
            var twice = usage + " | " + qa[0];
            Check(CatalogueProblems(twice, verbs).Contains("repeated 2 times: skill-qa"), "planted: a usage listing skill-qa twice is detected", string.Join("; ", CatalogueProblems(twice, verbs)));
            var dropped = usage.Replace(stl[0], stl[0].Replace(" [--z-up]", "", StringComparison.Ordinal), StringComparison.Ordinal);
            Check(ShapeProblems(dropped, verbs, expected).Any(p => p.StartsWith("export-stl:", StringComparison.Ordinal)), "planted: an export-stl segment without [--z-up] is detected");
        }
        else Check(false, "planted copies need one export-stl and one skill-qa segment");
        var plantedProgram = program.Replace("        default:", "        case \"planted-verb\": PlantedCommand.Run(args); break;\n        default:", StringComparison.Ordinal);
        var plantedVerbs = CaseLabels(plantedProgram);
        Check(plantedVerbs.Contains("planted-verb") && CatalogueProblems(DefaultUsage(plantedProgram)!, plantedVerbs).Contains("missing: planted-verb"),
            "planted: a Program.cs copy with an extra case label not in the usage is detected");
        Check(ConstUsage("    public const string Usage = \"usage: a b \"\n        + \"[--c \\\"x\\\"] (note)\";", "Usage") == "usage: a b [--c \"x\"] (note)"
            && Shape("usage: a b [--c] (note (nested))") == "a b [--c]", "planted: a concatenated const is read and its trailing note cut");
        Check(CatalogueProblems("usage: junk | room a", new[] { "room" }).Contains("text before the first verb: junk"), "planted: text before the first verb is detected");
    }

    // The literal of `default:throw new ArgumentException("usage: ...")`, unescaped.
    internal static string? DefaultUsage(string program)
    {
        var match = Regex.Match(program, "default:\\s*throw new ArgumentException\\(\"((?:[^\"\\\\]|\\\\.)*)\"\\)");
        return match.Success ? Unescape(match.Groups[1].Value) : null;
    }

    internal static string[] CaseLabels(string program) =>
        Regex.Matches(program, "case\\s+\"([^\"]+)\"\\s*:").Select(m => m.Groups[1].Value).ToArray();

    // verb -> the segments it starts (text up to the next segment start, without the " | " separator).
    internal static Dictionary<string, List<string>> Segments(string usage, IReadOnlyCollection<string> verbs)
    {
        var text = usage.StartsWith("usage: ", StringComparison.Ordinal) ? usage["usage: ".Length..] : usage;
        var starts = new List<(int At, string Verb)>();
        foreach (var verb in verbs)
            foreach (Match m in Regex.Matches(text, "(?:^|(?<= \\| ))" + Regex.Escape(verb) + "(?= |$)"))
                starts.Add((m.Index, verb));
        starts.Sort((a, b) => a.At.CompareTo(b.At));
        var result = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        for (var k = 0; k < starts.Count; k++)
        {
            var end = k + 1 < starts.Count ? starts[k + 1].At - " | ".Length : text.Length;
            if (!result.TryGetValue(starts[k].Verb, out var list)) result[starts[k].Verb] = list = new List<string>();
            list.Add(text[starts[k].At..end]);
        }
        if (starts.Count == 0 || starts[0].At > 0) result[""] = new List<string> { starts.Count == 0 ? text : text[..Math.Max(0, starts[0].At - " | ".Length)] };
        return result;
    }

    internal static string[] CatalogueProblems(string usage, IReadOnlyCollection<string> verbs)
    {
        var segments = Segments(usage, verbs);
        var problems = new List<string>();
        if (segments.TryGetValue("", out var lead)) problems.Add("text before the first verb: " + lead[0]);
        foreach (var verb in verbs)
        {
            var count = segments.TryGetValue(verb, out var list) ? list.Count : 0;
            if (count == 0) problems.Add("missing: " + verb);
            else if (count > 1) problems.Add("repeated " + count + " times: " + verb);
        }
        return problems.ToArray();
    }

    internal static string[] ShapeProblems(string usage, IReadOnlyCollection<string> verbs, IReadOnlyDictionary<string, string> expected)
    {
        var segments = Segments(usage, verbs);
        var problems = new List<string>();
        foreach (var (verb, shape) in expected.OrderBy(e => e.Key, StringComparer.Ordinal))
            if (!segments.TryGetValue(verb, out var list) || list.Count != 1 || list[0] != shape)
                problems.Add(verb + ": expected '" + shape + "' got '" + (list is null ? "<none>" : string.Join("' '", list)) + "'");
        return problems.ToArray();
    }

    static Dictionary<string, string> ExpectedSegments(string cli, string program)
    {
        var expected = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (verb, file, name) in OwnUsage)
        {
            var text = ConstUsage(File.ReadAllText(Path.Combine(cli, file)), name);
            expected[verb] = text is null ? "<no const " + name + " in " + file + ">" : Shape(text);
        }
        foreach (var verb in InlineUsage)
        {
            var match = Regex.Match(program, "ArgumentException\\(\"(usage: " + Regex.Escape(verb) + " [^\"]*)\"\\)");
            expected[verb] = match.Success ? Shape(match.Groups[1].Value) : "<no inline usage for " + verb + ">";
        }
        var revit = ConstUsage(File.ReadAllText(Path.Combine(cli, "RevitCommandOptions.cs")), "Usage");
        expected["revit-command"] = revit is null ? "<no RevitCommandOptions.Usage>" : Shape(revit) + " [--deadline-seconds n]";
        return expected;
    }

    // The leading string literals of `const string <name> = "..." + "..."`, joined and unescaped; stops at the first
    // operand that is not a literal (the shape is cut before any such operand in today's sources).
    internal static string? ConstUsage(string source, string name)
    {
        var match = Regex.Match(source, "const string " + Regex.Escape(name) + "\\s*=\\s*((?:\"(?:[^\"\\\\]|\\\\.)*\"\\s*\\+?\\s*)+)");
        if (!match.Success) return null;
        return string.Concat(Regex.Matches(match.Groups[1].Value, "\"((?:[^\"\\\\]|\\\\.)*)\"").Select(m => Unescape(m.Groups[1].Value)));
    }

    // "usage: x y (note)" -> "x y": the shape ends before the first " (" (no argument shape contains one).
    internal static string Shape(string usage)
    {
        var text = usage.StartsWith("usage: ", StringComparison.Ordinal) ? usage["usage: ".Length..] : usage;
        var note = text.IndexOf(" (", StringComparison.Ordinal);
        return note >= 0 ? text[..note] : text;
    }

    static string Unescape(string literal) => Regex.Replace(literal, "\\\\(.)", m => m.Groups[1].Value switch
    {
        "\"" => "\"", "\\" => "\\", "n" => "\n",
        var other => throw new InvalidOperationException("unexpected escape \\" + other + " in a usage literal"),
    });
}
