using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Bim.Cli;
using Bim.Core;

// P4-80 `doc-update ... --sections`: the dry plan with the P4-79 default building sections. Oracles:
//   1. The real Release CLI writes exactly UTF-8(JsonSerializer.Serialize(DocUpdate.Plan(before, after, bindings,
//      realized, dependents, new DocDefaultsOptions { Sections = true }))), with or without --dependents, the flag in any
//      position; the summary counts are that plan's; the same input twice gives the same bytes. Without --sections the
//      bytes are the existing overload's (no section item), so a plain run is unchanged.
//   2. --sections given twice, with a value, as --sections=..., or with --probe-dependents is doc_update_usage (exit 1, no
//      file).
//   3. A before or after file holding a lone surrogate escape (\ud800, \udc00) is the typed
//      {"status":"failed","code":"doc_update_project_invalid","detail":"before"|"after"} (never Program's outer catch,
//      nothing on stderr, no file); a well-formed pair (\ud83d\ude00) still reads.
//   4. In process (DocUpdateCommand.Execute): --sections never reads the policy or touches the pipe.
// Unit-tested only; no Revit.
internal static class DocUpdateSectionsTests
{
    static readonly Provenance provenance = new("cli-doc-update-sections-tests", "unit");
    static readonly RevitDocumentRef document = new(@"C:\Repo\.bim\native-runs\p4-80\copy.rvt", "60f91daf-3dd7-4283-a86d-24137b73f3da-0001fd51");
    static readonly DocDefaultsOptions On = new() { Sections = true };
    static Guid Id(string name) => new(SHA256.HashData(Encoding.UTF8.GetBytes("cli-doc-update-sections:" + name)).Take(16).ToArray());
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
    static readonly Guid lone = Id("lone");
    static readonly Element[] wallsA = Loop(ground, "a", (0, 0), (8, 0), (8, 5), (0, 5));
    static readonly Element[] wallsB = Loop(ground, "b", (20, 0), (24, 0), (24, 10), (20, 10));
    // Building A (8 x 5 m), building B (4 x 10 m) and a lone free-standing wall, one level.
    static Project Campus() => new(projectId, 0, new[] { Level(ground, 0) }.Concat(wallsA).Concat(wallsB).Append(Wall(lone, ground, 0, 30, 6, 30)).ToArray());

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

    public static void Run(string root, string work, string dotnet, string cliDll, Action<bool, string, string> check)
    {
        var scratch = Path.Combine(work, "doc-update-sections");
        Directory.CreateDirectory(scratch);
        void Check(bool condition, string name, string detail = "") => check(condition, "doc-update sections: " + name, detail);
        var counter = 0;
        string Input(string name, string content) { var path = Path.Combine(scratch, N(++counter) + "-" + name); File.WriteAllText(path, content); return path; }
        string NewOutput() => Path.Combine(scratch, "plan-" + N(++counter) + ".json");
        static byte[] Utf8(string text) => new UTF8Encoding(false).GetBytes(text);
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
        static string Show((int Exit, string Out, string Err) r) => "exit " + N(r.Exit) + " stdout " + (r.Out.Length > 400 ? r.Out[..400] + "..." : r.Out) + (r.Err.Length > 0 ? " stderr " + (r.Err.Length > 400 ? r.Err[..400] : r.Err) : "");
        static string Failed(string code, string? detail = null) =>
            detail is null ? JsonSerializer.Serialize(new { status = "failed", code }) : JsonSerializer.Serialize(new { status = "failed", code, detail });
        static string Summary(string output, byte[] bytes, DocUpdatePlan plan) => JsonSerializer.Serialize(new
        {
            status = "succeeded",
            output,
            bytes = bytes.LongLength,
            sha256 = Convert.ToHexString(SHA256.HashData(bytes)),
            regenerated = plan.Regeneration.Regenerated.Count,
            steps = plan.Replacement.Commands.Steps.Count,
            forced = plan.Forced.Count,
            retired = plan.Retired.Count,
            applied = false,
        });

        var campus = Campus();
        var keyA = wallsA.Select(wall => wall.Id).OrderBy(D, StringComparer.Ordinal).First();
        var keyB = wallsB.Select(wall => wall.Id).OrderBy(D, StringComparer.Ordinal).First();
        var sectionA = "section-" + K(keyA);
        // Building A grows to 10 m along x: its box changes.
        var stretched = Move(Move(Move(campus, Id("a0"), 0, 0, 10, 0, 3, 0.2), Id("a1"), 10, 0, 10, 5, 3, 0.2), Id("a2"), 10, 5, 0, 5, 3, 0.2);
        var realized = RealizedOf(campus, On);
        var bindings = Bindings(stretched);
        var beforeText = JsonSerializer.Serialize(campus);
        var afterText = JsonSerializer.Serialize(stretched);
        var before = Input("before.json", beforeText);
        var after = Input("after.json", afterText);
        var realizedPath = Input("realized.json", MapJson(realized));
        var bindingsPath = Input("bindings.json", BindingsJson(bindings));
        // The CLI reads the files back: plan from what it reads (default System.Text.Json), exactly as the verb does.
        var readBefore = JsonSerializer.Deserialize<Project>(beforeText)!;
        var readAfter = JsonSerializer.Deserialize<Project>(afterText)!;
        string[] Args(string output, params string[] extra) =>
            new[] { "doc-update", "--before", before, "--after", after, "--realized", realizedPath, "--bindings", bindingsPath, "--output", output }.Concat(extra).ToArray();

        // ---- --sections writes exactly the library options call ----
        var sectioned = DocUpdate.Plan(readBefore, readAfter, bindings, realized, null, On);
        var expected = Utf8(JsonSerializer.Serialize(sectioned));
        Check(sectioned.Regeneration.Regenerated.Contains(sectionA) && !sectioned.Regeneration.Regenerated.Contains("section-" + K(keyB)),
            "fixture: the stretch regenerates building A's section only", string.Join(",", sectioned.Regeneration.Regenerated));
        var output = NewOutput();
        var run = Cli(Args(output, "--sections"));
        var written = File.Exists(output) ? File.ReadAllBytes(output) : Array.Empty<byte>();
        Check(run.Exit == 0 && run.Err.Length == 0 && written.AsSpan().SequenceEqual(expected),
            "--sections writes the plan byte-identical to JsonSerializer.Serialize(DocUpdate.Plan(..., new DocDefaultsOptions { Sections = true }))", Show(run) + " bytes " + N(written.Length) + "/" + N(expected.Length));
        Check(run.Out == Summary(output, expected, sectioned), "--sections prints the success summary of that plan", Show(run));
        var firstPosition = NewOutput();
        var moved = new[] { "doc-update", "--sections", "--output", firstPosition, "--bindings", bindingsPath, "--realized", realizedPath, "--after", after, "--before", before };
        var early = Cli(moved);
        Check(early.Exit == 0 && File.Exists(firstPosition) && File.ReadAllBytes(firstPosition).AsSpan().SequenceEqual(expected), "--sections is accepted in any position with the flags reordered", Show(early));
        var middle = NewOutput();
        var mid = Cli("doc-update", "--before", before, "--after", after, "--sections", "--realized", realizedPath, "--bindings", bindingsPath, "--output", middle);
        Check(mid.Exit == 0 && File.Exists(middle) && File.ReadAllBytes(middle).AsSpan().SequenceEqual(expected), "--sections between other flags gives the same bytes", Show(mid));
        var again = NewOutput();
        var twice = Cli(Args(again, "--sections"));
        Check(twice.Exit == 0 && File.Exists(again) && File.ReadAllBytes(again).AsSpan().SequenceEqual(written), "the same input twice gives byte-identical files", Show(twice));

        var dependents = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { [sectionA] = Array.Empty<string>() };
        var dependentsPath = Input("dependents.json", "{" + JsonSerializer.Serialize(sectionA) + ":[]}");
        var withDependents = Utf8(JsonSerializer.Serialize(DocUpdate.Plan(readBefore, readAfter, bindings, realized, dependents, On)));
        var dependentOutput = NewOutput();
        var dep = Cli(Args(dependentOutput, "--dependents", dependentsPath, "--sections"));
        Check(dep.Exit == 0 && File.Exists(dependentOutput) && File.ReadAllBytes(dependentOutput).AsSpan().SequenceEqual(withDependents),
            "--sections with --dependents writes the library options call with those dependents", Show(dep));

        // ---- Without --sections: the existing overload, no section item ----
        var plain = Utf8(JsonSerializer.Serialize(DocUpdate.Plan(readBefore, readAfter, bindings, realized)));
        var plainOutput = NewOutput();
        var plainRun = Cli(Args(plainOutput));
        var plainWritten = File.Exists(plainOutput) ? File.ReadAllBytes(plainOutput) : Array.Empty<byte>();
        Check(plainRun.Exit == 0 && plainWritten.AsSpan().SequenceEqual(plain) && !plainWritten.AsSpan().SequenceEqual(expected)
            && !Encoding.UTF8.GetString(plainWritten).Contains("\"section-", StringComparison.Ordinal),
            "without --sections the bytes are DocUpdate.Plan's existing overload, with no section item", Show(plainRun));

        // ---- Usage ----
        var usageOutput = Path.Combine(scratch, "usage.json");
        foreach (var (name, arguments) in new (string, string[])[]
        {
            ("--sections twice", Args(usageOutput, "--sections", "--sections")),
            ("--sections twice apart", new[] { "doc-update", "--sections" }.Concat(Args(usageOutput, "--sections").Skip(1)).ToArray()),
            ("--sections with a value", Args(usageOutput, "--sections", "true")),
            ("--sections with a path value", Args(usageOutput, "--sections", before)),
            ("--sections=true", Args(usageOutput, "--sections=true")),
            ("--sections with an empty value", Args(usageOutput, "--sections", "")),
            ("--sections as a flag's value", new[] { "doc-update", "--before", "--sections", "--after", after, "--realized", realizedPath, "--bindings", bindingsPath, "--output", usageOutput }),
            ("--sections with --probe-dependents", Args(usageOutput, "--sections", "--probe-dependents", "bim-agentic-os-2025-4242")),
            ("--sections with --probe-dependents --execute", Args(usageOutput, "--probe-dependents", "bim-agentic-os-2025-4242", "--execute", "--expected-document", new string('a', 64), "--sections")),
            ("--sections without the required flags", new[] { "doc-update", "--sections", "--before", before, "--after", after, "--realized", realizedPath, "--bindings", bindingsPath }),
        })
        {
            var refused = Cli(arguments);
            Check(refused.Exit == 1 && refused.Out == Failed(DocUpdateCommand.UsageCode) && refused.Err.Length == 0 && !File.Exists(usageOutput),
                "refuses " + name + " as doc_update_usage", Show(refused));
        }

        // ---- Lone surrogates: typed doc_update_project_invalid ----
        var source = "cli-doc-update-sections-tests";
        Check(beforeText.Contains("\"" + source + "\"", StringComparison.Ordinal) && afterText.Contains("\"" + source + "\"", StringComparison.Ordinal), "fixture: the provenance source appears in both files");
        foreach (var (name, escape) in new[] { ("lone high", "\\ud800"), ("lone low", "\\udc00"), ("reversed pair", "\\ude00\\ud83d") })
        {
            var badBefore = Input("bad-before.json", beforeText.Replace("\"" + source + "\"", "\"x" + escape + "\"", StringComparison.Ordinal));
            var badAfter = Input("bad-after.json", afterText.Replace("\"" + source + "\"", "\"x" + escape + "\"", StringComparison.Ordinal));
            foreach (var sections in new[] { false, true })
            {
                var extra = sections ? new[] { "--sections" } : Array.Empty<string>();
                var label = name + (sections ? " with --sections" : " without --sections");
                var o1 = NewOutput();
                var r1 = Cli(new[] { "doc-update", "--before", badBefore, "--after", after, "--realized", realizedPath, "--bindings", bindingsPath, "--output", o1 }.Concat(extra).ToArray());
                Check(r1.Exit == 1 && r1.Out == Failed(DocUpdateCommand.ProjectInvalid, "before") && r1.Err.Length == 0 && !File.Exists(o1),
                    "a " + label + " surrogate in before is doc_update_project_invalid (before), typed", Show(r1));
                var o2 = NewOutput();
                var r2 = Cli(new[] { "doc-update", "--before", before, "--after", badAfter, "--realized", realizedPath, "--bindings", bindingsPath, "--output", o2 }.Concat(extra).ToArray());
                Check(r2.Exit == 1 && r2.Out == Failed(DocUpdateCommand.ProjectInvalid, "after") && r2.Err.Length == 0 && !File.Exists(o2),
                    "a " + label + " surrogate in after is doc_update_project_invalid (after), typed", Show(r2));
            }
        }
        var pairText = beforeText.Replace("\"" + source + "\"", "\"x\\ud83d\\ude00\"", StringComparison.Ordinal);
        var pairBefore = Input("pair-before.json", pairText);
        var pairExpected = Utf8(JsonSerializer.Serialize(DocUpdate.Plan(JsonSerializer.Deserialize<Project>(pairText)!, readAfter, bindings, realized, null, On)));
        var pairOutput = NewOutput();
        var pair = Cli("doc-update", "--before", pairBefore, "--after", after, "--realized", realizedPath, "--bindings", bindingsPath, "--output", pairOutput, "--sections");
        Check(pair.Exit == 0 && File.Exists(pairOutput) && File.ReadAllBytes(pairOutput).AsSpan().SequenceEqual(pairExpected), "a well-formed surrogate pair still reads and plans", Show(pair));

        // ---- In process: --sections touches no policy and no pipe ----
        var touched = 0;
        var tripwire = new DocUpdateRevit(() => { touched++; throw new InvalidOperationException("policy read"); }, (_, _) => { touched++; return null; });
        var inProcessOutput = NewOutput();
        var stdout = new StringWriter { NewLine = "\n" };
        var exit = DocUpdateCommand.Execute(Args(inProcessOutput, "--sections"), stdout, tripwire);
        Check(exit == 0 && touched == 0 && File.Exists(inProcessOutput) && File.ReadAllBytes(inProcessOutput).AsSpan().SequenceEqual(expected),
            "in process, --sections writes the same bytes and never reads the policy or touches the pipe", "exit " + N(exit) + " touched " + N(touched) + " " + stdout);
    }
}
