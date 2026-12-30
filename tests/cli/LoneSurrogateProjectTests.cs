using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Bim.Core;

// P1-88 typed refusal for project text that is valid JSON but not text: a string holding a lone UTF-16 surrogate escape
// ("\ud800", "\udc00"). Reading such a string throws InvalidOperationException (JsonElement.GetString does); on .NET 8
// Deserialize<Project> rethrows it as JsonException (the red run of this file passed every process check before any
// verb caught InvalidOperationException), but an InvalidOperationException reaching Program's outer catch would print
// its raw message as the code, so every project read catches both with one refusal (oracle 4) and the envelopes are
// pinned whichever is thrown. Oracles, all against real Release CLI processes, for every typed verb that reads a BIM-IR project (export-obj, export-stl,
// export-gltf, plan-commands, graph-query, skill-qa, diff-edits, diff-intent, validate-change, doc-realized, and the store head read by
// apply-edits and apply-intent):
//   1. The verb's malformed-JSON envelope (project text "{") is pinned exactly: one {"status":"failed","code":<the verb's
//      BIM-IR JSON code>[,"detail"]} line, exit 1.
//   2. A project whose Provenance.Source holds "\ud800" (lone high), "\udc00" (lone low), "\ud800x" (high then a
//      non-escape), or an invalid raw UTF-8 byte (0xFF) in a structural position prints exactly that envelope, exit 1,
//      nothing on stderr, and writes no output file (the store's project.json keeps its bytes).
//   3. A well-formed pair ("\ud83d\ude00") still reads: the run ends like the same project with plain ASCII text (same
//      exit code, status and code). Invalid raw UTF-8 bytes inside a string (0xFF, or the CESU-style lone surrogate bytes
//      ED A0 80) are decoded to U+FFFD exactly as File.ReadAllText does (BoundedInput.ReadText): the project reads too.
//   4. Static: every Deserialize<Project> / Deserialize<ProjectStore.State> call in interfaces/cli outside Program.cs and
//      DocUpdateDryPlan.cs is listed, and each one's catch for InvalidOperationException has the same body as its catch
//      for JsonException; a planted copy without that catch is flagged.
internal static class LoneSurrogateProjectTests
{
    const string PlainSource = "synthetic core fixture";
    const string ElementId = "00000000-0000-0000-0000-000000000002";
    const string Document = "0a1b2c3d-4e5f-6071-8293-a4b5c6d7e8f9-0000abcd";

    // A verb: its name, its arguments for a project path (a file, or a store directory for the store verbs) and an
    // output path (null when the verb writes no file), and its pinned malformed-JSON envelope.
    sealed record Verb(string Name, bool Store, string? OutputExtension, Func<string, string, string[]> Args, string Malformed);

    static string Envelope(string code, string? detail = null) =>
        detail is null ? JsonSerializer.Serialize(new { status = "failed", code }) : JsonSerializer.Serialize(new { status = "failed", code, detail });

    public static void Run(string root, string work, string dotnet, string cliDll, Action<bool, string, string> check)
    {
        var scratch = Path.Combine(work, "lone-surrogate-project");
        Directory.CreateDirectory(scratch);
        void Check(bool condition, string name, string detail = "") => check(condition, "lone-surrogate-project: " + name, detail);
        try { Checks(root, scratch, dotnet, cliDll, Check); }
        catch (Exception error) { Check(false, "oracle threw", error.GetType().Name + ": " + error.Message); }
    }

    static void Checks(string root, string scratch, string dotnet, string cliDll, Action<bool, string, string> check)
    {
        void Check(bool condition, string name, string detail = "") => check(condition, name, detail);
        (int Exit, string Out, string Err) Cli(string[] arguments)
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
        static string D((int Exit, string Out, string Err) r) => "exit " + r.Exit.ToString(CultureInfo.InvariantCulture) + " " + (r.Out.Length > 400 ? r.Out[..400] + "..." : r.Out) + (r.Err.Length > 0 ? " stderr " + (r.Err.Length > 400 ? r.Err[..400] + "..." : r.Err) : "");
        var counter = 0;
        string Next(string name) => Path.Combine(scratch, (++counter).ToString(CultureInfo.InvariantCulture) + "-" + name);
        string Write(string name, byte[] bytes) { var path = Next(name); File.WriteAllBytes(path, bytes); return path; }
        static byte[] Utf8(string text) => new UTF8Encoding(false).GetBytes(text);

        // Auxiliary inputs: each verb parses the project before them, so their content never decides these runs.
        var junk = Write("aux.json", Utf8("{}"));
        var projectText = File.ReadAllText(Path.Combine(root, "examples", "after.json"));
        if (!projectText.Contains(PlainSource, StringComparison.Ordinal)) throw new InvalidOperationException("examples/after.json no longer holds \"" + PlainSource + "\"");
        // The store verbs read <store>/project.json, the persisted {Project, Receipts} state of an initialized store.
        var storeTemplate = Next("store-template");
        new ProjectStore(storeTemplate).Initialize(JsonSerializer.Deserialize<Project>(projectText)!);
        var stateText = File.ReadAllText(Path.Combine(storeTemplate, "project.json"));
        if (!stateText.Contains(PlainSource, StringComparison.Ordinal)) throw new InvalidOperationException("the store's project.json does not hold \"" + PlainSource + "\"");

        var verbs = new Verb[]
        {
            new("export-obj", false, ".obj", (p, o) => ["export-obj", p, o], Envelope("bim_ir_json_invalid")),
            new("export-stl", false, ".stl", (p, o) => ["export-stl", p, o], Envelope("bim_ir_json_invalid")),
            new("export-gltf", false, ".gltf", (p, o) => ["export-gltf", p, o], Envelope("bim_ir_json_invalid")),
            new("plan-commands", false, ".json", (p, o) => ["plan-commands", "--project", p, "--bindings", junk, "--output", o], Envelope("plan_commands_project_invalid")),
            new("graph-query", false, null, (p, _) => ["graph-query", p, "--id", ElementId], Envelope("graph_query_project_invalid")),
            new("skill-qa", false, null, (p, _) => ["skill-qa", p], Envelope("skill_qa_project_invalid")),
            new("diff-edits", false, null, (p, _) => ["diff-edits", "--project", p, "--edits", junk], Envelope("diff_edits_project_invalid")),
            new("diff-intent", false, null, (p, _) => ["diff-intent", "--project", p, "--intent", junk], Envelope("diff_intent_project_invalid")),
            // P3-95: the same project as before and after; before is read first, so its refusal names it.
            new("validate-change", false, ".json", (p, o) => ["validate-change", p, p, o], Envelope("validate_change_project_invalid", "before")),
            new("doc-realized", false, ".json", (p, o) => ["doc-realized", "--record", junk, "--fixture", p, "--assignments", junk, "--document", Document, "--output", o],
                Envelope("realized_fixture_invalid", "json")),
            new("apply-edits", true, null, (s, _) => ["apply-edits", "--store", s, "--edits", junk], Envelope("apply_edits_store_invalid")),
            new("apply-intent", true, null, (s, _) => ["apply-intent", "--store", s, "--intent", junk], Envelope("apply_intent_store_invalid")),
        };

        // In process: the exception Deserialize<Project> throws for each refused text, for the record in the failure details.
        string Thrown(string text)
        {
            try { JsonSerializer.Deserialize<Project>(text); return "no exception"; }
            catch (Exception error) { return error.GetType().Name + ": " + error.Message; }
        }
        static byte[] Replace(string text, string marker, byte[] replacement)
        {
            var at = text.IndexOf(marker, StringComparison.Ordinal);
            return [.. Utf8(text[..at]), .. replacement, .. Utf8(text[(at + marker.Length)..])];
        }
        // Refused project bytes, built from a base text (the project, or the store state).
        (string Name, Func<string, byte[]> Bytes)[] refused =
        [
            ("lone high surrogate escape \\ud800", t => Utf8(t.Replace(PlainSource, "synthetic \\ud800 fixture", StringComparison.Ordinal))),
            ("lone low surrogate escape \\udc00", t => Utf8(t.Replace(PlainSource, "synthetic \\udc00 fixture", StringComparison.Ordinal))),
            ("high surrogate escape then a plain character \\ud800x", t => Utf8(t.Replace(PlainSource, "\\ud800x", StringComparison.Ordinal))),
            ("reversed pair \\udc00\\ud800", t => Utf8(t.Replace(PlainSource, "\\udc00\\ud800", StringComparison.Ordinal))),
            ("invalid raw UTF-8 byte 0xFF between members", t => Replace(t, ",\"Elements\"", [0xFF, .. Utf8(",\"Elements\"")])),
        ];
        // Read project bytes: each must end like the plain project.
        (string Name, Func<string, byte[]> Bytes)[] read =
        [
            ("well-formed pair \\ud83d\\ude00", t => Utf8(t.Replace(PlainSource, "synthetic \\ud83d\\ude00 fixture", StringComparison.Ordinal))),
            ("invalid raw UTF-8 byte 0xFF inside a string (decoded to U+FFFD like File.ReadAllText)", t => Replace(t, PlainSource, [.. Utf8("synthetic "), 0xFF, .. Utf8(" fixture")])),
            ("CESU-style lone surrogate bytes ED A0 80 inside a string (decoded to U+FFFD)", t => Replace(t, PlainSource, [.. Utf8("synthetic "), 0xED, 0xA0, 0x80, .. Utf8(" fixture")])),
        ];

        foreach (var (name, bytes) in refused)
        {
            var text = new UTF8Encoding(false).GetString(bytes(projectText));
            var thrown = Thrown(text);
            Check(thrown.StartsWith("JsonException:", StringComparison.Ordinal) || thrown.StartsWith("InvalidOperationException:", StringComparison.Ordinal),
                "in process: " + name + " is refused by Deserialize<Project> with JsonException or InvalidOperationException", thrown);
        }

        string Prepare(Verb verb, byte[] bytes)
        {
            if (!verb.Store) return Write(verb.Name + "-project.json", bytes);
            var store = Next(verb.Name + "-store");
            Directory.CreateDirectory(store);
            foreach (var file in Directory.GetFiles(storeTemplate)) File.Copy(file, Path.Combine(store, Path.GetFileName(file)));
            File.WriteAllBytes(Path.Combine(store, "project.json"), bytes);
            return store;
        }
        string OutputPath(Verb verb) => verb.OutputExtension is { } extension ? Next(verb.Name + "-out" + extension) : Next(verb.Name + "-unused");
        static (int Exit, string Status, string? Code) Shape((int Exit, string Out, string Err) r)
        {
            try
            {
                using var doc = JsonDocument.Parse(r.Out);
                var status = doc.RootElement.TryGetProperty("status", out var s) ? s.ToString() : "<none>";
                var code = doc.RootElement.TryGetProperty("code", out var c) ? c.ToString() : null;
                return (r.Exit, status, code);
            }
            catch (JsonException) { return (r.Exit, "<not one JSON object>", null); }
        }

        foreach (var verb in verbs)
        {
            var baseText = verb.Store ? stateText : projectText;
            // 1. The verb's malformed-JSON envelope.
            {
                var output = OutputPath(verb);
                var r = Cli(verb.Args(Prepare(verb, Utf8("{")), output));
                Check(r.Exit == 1 && r.Out == verb.Malformed && !File.Exists(output), verb.Name + ": malformed JSON prints " + verb.Malformed, D(r));
            }
            // 2. Refused texts print exactly that envelope and write nothing.
            foreach (var (name, bytes) in refused)
            {
                var content = bytes(baseText);
                var input = Prepare(verb, content);
                var output = OutputPath(verb);
                var r = Cli(verb.Args(input, output));
                var unchanged = !verb.Store || File.ReadAllBytes(Path.Combine(input, "project.json")).AsSpan().SequenceEqual(content);
                Check(r.Exit == 1 && r.Out == verb.Malformed && r.Err.Length == 0 && !File.Exists(output) && unchanged,
                    verb.Name + ": " + name + " prints " + verb.Malformed + ", exit 1, nothing written",
                    D(r) + (File.Exists(output) ? " output written" : "") + (unchanged ? "" : " store project.json changed"));
            }
            // 3. The plain project and the read texts end alike.
            var plainOutput = OutputPath(verb);
            var plain = Cli(verb.Args(Prepare(verb, Utf8(baseText)), plainOutput));
            Check(plain.Out != verb.Malformed && !plain.Out.Contains("\"code\":\"" + "System.", StringComparison.Ordinal), verb.Name + ": the plain project reads", D(plain));
            foreach (var (name, bytes) in read)
            {
                var r = Cli(verb.Args(Prepare(verb, bytes(baseText)), OutputPath(verb)));
                Check(Shape(r) == Shape(plain) && r.Out != verb.Malformed, verb.Name + ": " + name + " reads like the plain project", D(r) + " | plain " + D(plain));
            }
        }

        // 4. Static pin over interfaces/cli.
        var cliDir = Path.Combine(root, "interfaces", "cli");
        var excluded = new[] { "Program.cs", "DocUpdateDryPlan.cs" };
        var sites = new List<string>();
        var problems = new List<string>();
        foreach (var file in Directory.GetFiles(cliDir, "*.cs").Order(StringComparer.Ordinal))
        {
            var fileName = Path.GetFileName(file);
            if (excluded.Contains(fileName, StringComparer.Ordinal)) continue;
            foreach (var (line, problem) in Unguarded(File.ReadAllText(file)))
            {
                sites.Add(fileName + ":" + line.ToString(CultureInfo.InvariantCulture));
                if (problem is not null) problems.Add(fileName + ":" + line.ToString(CultureInfo.InvariantCulture) + " " + problem);
            }
        }
        var siteFiles = sites.Select(s => s[..s.IndexOf(':')]).Distinct().Order(StringComparer.Ordinal).ToArray();
        string[] expectedFiles = ["ApplyEditsCommand.cs", "DiffEditsCommand.cs", "DiffIntentCommand.cs", "DocRealizedCommand.cs", "GltfExportCommand.cs", "GraphQueryCommand.cs",
            "ObjExportCommand.cs", "PlanCommandsCommand.cs", "SkillQaCommand.cs", "StlExportCommand.cs", "ValidateChangeCommand.cs"];
        Check(siteFiles.SequenceEqual(expectedFiles) && sites.Count == expectedFiles.Length,
            "static: the project reads in interfaces/cli (outside Program.cs and DocUpdateDryPlan.cs) are exactly the covered verbs' (one each)", string.Join(", ", sites));
        Check(problems.Count == 0, "static: every project read catches InvalidOperationException with its JsonException refusal", string.Join("; ", problems));
        // The pin is live: a planted copy of export-obj without the InvalidOperationException catch is flagged.
        var objSource = File.ReadAllText(Path.Combine(cliDir, "ObjExportCommand.cs"));
        var planted = Regex.Replace(objSource, @"\n[ \t]*catch \(InvalidOperationException\)[^\n]*", "");
        var plantedProblems = Unguarded(planted).Where(site => site.Problem is not null).ToArray();
        Check(planted != objSource && plantedProblems.Length == 1, "static: a planted export-obj without the InvalidOperationException catch is flagged",
            planted == objSource ? "plant did not change the source" : string.Join("; ", plantedProblems.Select(p => p.Line + " " + p.Problem)));
        // ... and so is one whose InvalidOperationException catch refuses differently.
        var divergent = Regex.Replace(objSource, @"(catch \(InvalidOperationException\)[^\n]*)bim_ir_json_invalid", "$1bim_ir_invalid");
        Check(divergent != objSource && Unguarded(divergent).Count(site => site.Problem is not null) == 1, "static: a planted export-obj whose InvalidOperationException catch differs is flagged");
    }

    // Every project read (Deserialize<Project> or Deserialize<ProjectStore.State>) of a source, by 1-based line, with
    // null when the catch clauses right after it refuse InvalidOperationException exactly as JsonException, else why not.
    internal static List<(int Line, string? Problem)> Unguarded(string source)
    {
        var lines = source.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var result = new List<(int, string?)>();
        for (var i = 0; i < lines.Length; i++)
        {
            if (!Regex.IsMatch(lines[i], @"\.Deserialize<(Project|ProjectStore\.State)>\(")) continue;
            var catches = new List<string>();
            // The catch clauses right after the read; comment lines between them are skipped.
            for (var j = i + 1; j < lines.Length; j++)
            {
                var trimmed = lines[j].Trim();
                if (trimmed.StartsWith("//", StringComparison.Ordinal)) continue;
                if (!trimmed.StartsWith("catch", StringComparison.Ordinal)) break;
                catches.Add(trimmed);
            }
            string? Body(string type)
            {
                foreach (var clause in catches)
                {
                    // catch (T) { ... } or catch (Exception e) when (e is A or B ...) { ... }
                    var match = Regex.Match(clause, @"^catch \((?<header>[^)]*)\)(?<filter>\s*when \((?<when>[^{]*)\))?\s*(?<body>\{.*\})$");
                    if (!match.Success) continue;
                    var header = match.Groups["header"].Value.Trim();
                    var covers = header == type || header.StartsWith(type + " ", StringComparison.Ordinal)
                        || (match.Groups["filter"].Success && Regex.IsMatch(match.Groups["when"].Value, @"\b" + type + @"\b"));
                    if (covers) return match.Groups["body"].Value;
                }
                return null;
            }
            var json = Body("JsonException");
            var invalid = Body("InvalidOperationException");
            string? problem = json is null ? "no JsonException catch on the lines after the read"
                : invalid is null ? "no InvalidOperationException catch on the lines after the read"
                : invalid != json ? "InvalidOperationException catch " + invalid + " differs from JsonException catch " + json
                : null;
            result.Add((i + 1, problem));
        }
        return result;
    }
}
