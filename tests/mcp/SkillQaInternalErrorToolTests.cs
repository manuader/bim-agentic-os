using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Bim.Mcp;

// P5-86: skill_qa_internal_error reached through the MCP tool skill_qa by a test-only fault seam.
// Oracles (in process, the raw JSON-RPC response line of McpServer.Handle):
//   1. Baseline, the seam unset: a tools/call with an absolute examples/after.json, the repository skills/ and the pack
//      "p5-86.absent" answers exactly the whole line {"jsonrpc":"2.0","id":8601,"result":{"content":[{"type":"text","text":
//      "{\"status\":\"failed\",\"code\":\"skill_qa_pack_unknown\",\"pack\":\"p5-86.absent\"}"}],"isError":true}}.
//   2. Fault: SkillQaTool.QueryArgumentsProbe set to a probe that records its argument and returns null, so the shared
//      handler SkillQaReport.Query fails inside its own catch-all. The probe is called once, with exactly the verb's
//      argument list [skill-qa, project, --skills, skills, --pack, p5-86.absent]; the response is exactly the whole line
//      {"jsonrpc":"2.0","id":8602,"result":{"content":[{"type":"text","text":"{\"status\":\"failed\",\"code\":\"skill_qa_internal_error\"}"}],"isError":true}}
//      (the text byte-equal to the CLI failure line {"status":"failed","code":"skill_qa_internal_error"}, the literal the
//      CLI verb prints for a defect, and to IntentPlan.Internal("skill-qa", ...).Line); the server's stderr is exactly one
//      line "skill-qa internal error: System.NullReferenceException: <the runtime's NullReferenceException message>" and
//      nothing goes to stdout.
//   3. Reset: the seam is null again and the baseline call answers the baseline line byte for byte.
//   4. Static (comments and literals stripped, checker self-tested): over interfaces/**/*.cs QueryArgumentsProbe is named
//      exactly twice, its declaration (internal static Func<string[], string[]>? with { get; set; } and no initializer) in
//      interfaces/mcp/SkillQaTool.cs and one read inside the SkillQaReport.Query( call's arguments; it is never assigned.
// Tool name, codes and texts are literals here (not the tool's constants).
internal static class SkillQaInternalErrorToolTests
{
    const string Pack = "p5-86.absent";
    const string Failure = "{\"status\":\"failed\",\"code\":\"skill_qa_internal_error\"}";
    const string SeamFile = "interfaces/mcp/SkillQaTool.cs";

    public static void Run(string root, Func<string, string?> handle, Action<bool, string> check)
    {
        void Check(bool condition, string name) => check(condition, "P5-86 skill_qa internal error: " + name);
        try { Checks(root, handle, Check); }
        catch (Exception error) { Check(false, "oracle threw " + error.GetType().Name + ": " + error.Message); }
        finally { SkillQaTool.QueryArgumentsProbe = null; }
    }

    static void Checks(string root, Func<string, string?> handle, Action<bool, string> Check)
    {
        static string Short(string? text) => text is null ? "<null>" : text.Length > 700 ? text[..700] + "..." : text;
        var nl = Environment.NewLine;
        var project = Path.Combine(root, "examples", "after.json");
        var skills = Path.Combine(root, "skills");
        string Request(int id) => "{\"jsonrpc\":\"2.0\",\"id\":" + id.ToString(CultureInfo.InvariantCulture)
            + ",\"method\":\"tools/call\",\"params\":{\"name\":\"skill_qa\",\"arguments\":{\"project_path\":" + JsonSerializer.Serialize(project)
            + ",\"skills_path\":" + JsonSerializer.Serialize(skills) + ",\"pack\":[\"" + Pack + "\"]}}}";
        static string ToolLine(int id, string text) => "{\"jsonrpc\":\"2.0\",\"id\":" + id.ToString(CultureInfo.InvariantCulture)
            + ",\"result\":{\"content\":[{\"type\":\"text\",\"text\":\"" + text.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"}],\"isError\":true}}";
        var refusal = "{\"status\":\"failed\",\"code\":\"skill_qa_pack_unknown\",\"pack\":\"" + Pack + "\"}";

        // ---- 1. baseline, the seam unset ----
        Check(SkillQaTool.QueryArgumentsProbe is null, "the seam is null before the test sets it");
        var baseline = handle(Request(8601));
        Check(baseline == ToolLine(8601, refusal), "baseline: the seam unset, the whole skill_qa_pack_unknown tool result line is pinned | " + Short(baseline));

        // ---- 2. the forced internal error ----
        var helper = Bim.Cli.IntentPlan.Internal("skill-qa", new NullReferenceException());
        var diagnostic = "skill-qa internal error: System.NullReferenceException: " + new NullReferenceException().Message;
        Check(helper.Line == Failure && helper.Exit == 1 && helper.Diagnostic == diagnostic,
            "fixture: IntentPlan.Internal(\"skill-qa\") is the CLI failure line and the pinned diagnostic | " + helper.Line + " / " + helper.Diagnostic);
        var seen = new List<string[]>();
        var errors = new StringWriter();
        var output = new StringWriter();
        var savedErr = Console.Error;
        var savedOut = Console.Out;
        string? forced;
        SkillQaTool.QueryArgumentsProbe = arguments => { seen.Add([.. arguments]); return null!; };
        try
        {
            Console.SetError(errors);
            Console.SetOut(output);
            try { forced = handle(Request(8602)); }
            finally { Console.SetError(savedErr); Console.SetOut(savedOut); }
        }
        finally { SkillQaTool.QueryArgumentsProbe = null; }
        Check(forced == ToolLine(8602, Failure),
            "a fault inside SkillQaReport.Query is the whole tool result line with isError true and the CLI skill_qa_internal_error text | " + Short(forced)
            + " | stderr=" + Short(errors.ToString()));
        Check(errors.ToString() == diagnostic + nl && output.ToString().Length == 0,
            "the forced skill_qa internal error writes the IntentPlan diagnostic (System.NullReferenceException) to the server's stderr once and nothing to stdout | stderr="
            + Short(errors.ToString()) + " stdout=" + Short(output.ToString()));
        string[] expected = ["skill-qa", project, "--skills", skills, "--pack", Pack];
        Check(seen.Count == 1 && seen[0].SequenceEqual(expected, StringComparer.Ordinal),
            "the probe was given the verb's argument list once | " + string.Join(" / ", seen.Select(a => "[" + string.Join(", ", a) + "]")));

        // ---- 3. reset ----
        var after = handle(Request(8601));
        Check(SkillQaTool.QueryArgumentsProbe is null && after == baseline && after == ToolLine(8601, refusal),
            "the seam is reset: the baseline call answers the baseline line byte for byte | " + Short(after));

        // ---- 4. static ----
        var interfaces = Path.Combine(root, "interfaces");
        var sources = Directory.GetFiles(interfaces, "*.cs", SearchOption.AllDirectories)
            .Where(file => !Path.GetRelativePath(interfaces, file).Split(Path.DirectorySeparatorChar).Any(s => s is "bin" or "obj"))
            .Order(StringComparer.Ordinal)
            .Select(file => (Path.GetRelativePath(root, file).Replace('\\', '/'), File.ReadAllText(file))).ToArray();
        var seam = SeamProblems(sources);
        Check(seam.Count == 0, "interfaces/**/*.cs names QueryArgumentsProbe only in its declaration and one read inside the SkillQaReport.Query( arguments, never assigned ["
            + string.Join("; ", seam) + "]");
        const string Decl = "internal static Func<string[], string[]>? QueryArgumentsProbe { get; set; }";
        const string Good = "string[] query = [.. args]; var envelope = SkillQaReport.Query(QueryArgumentsProbe is { } probe ? probe(query) : query, out var usage);";
        static string Tool(string body, string extra = "") => "internal static class SkillQaTool { " + Decl + " public static object Execute() { " + body + " } " + extra + " }";
        Check(SeamProblems([(SeamFile, Tool(Good))]).Count == 0
            && SeamProblems([(SeamFile, Tool("var envelope = SkillQaReport . Query (\n QueryArgumentsProbe?.Invoke(q) ?? q , out var usage); // QueryArgumentsProbe = null;\n var s = \"QueryArgumentsProbe = x\";"))]).Count == 0,
            "self-test: the seam checker accepts the real shape at any spacing, ignoring comments and string literals");
        var evasions = new (string Label, (string, string)[] Files)[]
        {
            ("an assignment in the tool", [(SeamFile, Tool(Good, "static void Set() { QueryArgumentsProbe = null; }"))]),
            ("an assignment in another interfaces file", [(SeamFile, Tool(Good)), ("interfaces/mcp/McpServer.cs", "class S { void X() { SkillQaTool.QueryArgumentsProbe = a => a; } }")]),
            ("a compound assignment", [(SeamFile, Tool(Good)), ("interfaces/mcp/McpServer.cs", "class S { void X() { SkillQaTool.QueryArgumentsProbe ??= a => a; } }")]),
            ("the read outside the Query( call", [(SeamFile, Tool("var probe = QueryArgumentsProbe; var envelope = SkillQaReport.Query(args, out var usage);"))]),
            ("the read missing", [(SeamFile, Tool("var envelope = SkillQaReport.Query(args, out var usage);"))]),
            ("a second read", [(SeamFile, Tool(Good + " var again = QueryArgumentsProbe;"))]),
            ("the declaration missing", [(SeamFile, "internal static class SkillQaTool { public static object Execute() { " + Good + " } }")]),
            ("a declaration with an initializer", [(SeamFile, Tool(Good).Replace("{ get; set; }", "{ get; set; } = a => a;", StringComparison.Ordinal))]),
        };
        foreach (var (label, files) in evasions)
            Check(SeamProblems(files).Count > 0, "self-test: the seam checker flags " + label);
    }

    // Problems with the seam over (repository-relative path, source) pairs; empty when it is declared once in
    // interfaces/mcp/SkillQaTool.cs without an initializer, read once inside the SkillQaReport.Query( call's arguments
    // (before its ", out"), named nowhere else and never assigned.
    static List<string> SeamProblems(IEnumerable<(string Name, string Source)> files)
    {
        var problems = new List<string>();
        var total = 0;
        var sawTool = false;
        foreach (var (name, source) in files)
        {
            var code = InternalErrorEnvelopeToolTests.CodeOf(source, keepLiterals: false);
            total += Regex.Matches(code, @"\bQueryArgumentsProbe\b").Count;
            if (Regex.IsMatch(code, @"\bQueryArgumentsProbe\s*(?:[-+*/%&|^]|\?\?|<<|>>)?=(?![=>])")) problems.Add(name + ": QueryArgumentsProbe assigned");
            if (name != SeamFile) continue;
            sawTool = true;
            var declarations = Regex.Matches(code, @"\binternal\s+static\s+Func\s*<\s*string\s*\[\s*\]\s*,\s*string\s*\[\s*\]\s*>\s*\?\s*QueryArgumentsProbe\s*\{\s*get\s*;\s*set\s*;\s*\}(?!\s*=)");
            if (declarations.Count != 1) problems.Add(name + ": the declaration without initializer found " + declarations.Count.ToString(CultureInfo.InvariantCulture) + " times");
            var query = Regex.Match(code, @"\bSkillQaReport\s*\.\s*Query\s*\(([^;]*?),\s*out\b");
            if (!query.Success || !Regex.IsMatch(query.Groups[1].Value, @"\bQueryArgumentsProbe\b"))
                problems.Add(name + ": QueryArgumentsProbe is not read inside the SkillQaReport.Query( arguments");
        }
        if (!sawTool) problems.Add(SeamFile + " not found");
        if (total != 2) problems.Add("QueryArgumentsProbe named " + total.ToString(CultureInfo.InvariantCulture) + " times (the declaration and one read)");
        return problems;
    }
}
