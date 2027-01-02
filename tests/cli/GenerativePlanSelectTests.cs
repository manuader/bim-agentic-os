using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bim.Cli;
using Bim.Core;
using Bim.Generative;

// P7-100 the one --plan-index selection (GenerativePlanReader.Select in interfaces/cli/GenerativePlanReader.cs, compiled
// into this test project) for plan-facade (P7-97) and analyze-circulation (P7-99). A behaviour-preserving extraction: the
// PlanFacade*, AnalyzeCirculation* and GenerativePlanReader* oracles stay unchanged. Oracles:
//   1. Direct, in process, for both verbs' code sets (plan-facade: plan_facade_plan_none / plan_facade_plan_index_out_of_range,
//      a null rank-1 plan without --plan-index refused as plan_none; analyze-circulation: the analyze_circulation_ codes, a
//      null rank-1 plan without --plan-index handed back so the verb's GenerativePlanReader.Plan refuses it as
//      analyze_circulation_plan_invalid at its path): a bare plan is a set of one (no index and 0 select it, any other index
//      is "<i> of 1"); in a set without --plan-index the first rank-1 "ranked" alternative, else plan_none "no rank-1 ranked
//      alternative"; with --plan-index i alternatives[i], i >= the count "<i> of <count>" (0 on an empty set "0 of 0"), a
//      null plan "alternatives[i] is <status> and carries no plan". Each outcome is compared as one literal string.
//   2. Whole-stdout literal success lines of real Release CLI processes: plan-facade and analyze-circulation with
//      --plan-index i on the set (a ranked alternative, preferably not rank 1) and --plan-index 0 on the bare plan, and
//      both verbs without --plan-index (plan-facade keeps "plan_index", analyze-circulation has none): every member name,
//      order and literal value is written out here; only the output path (JSON-escaped), the counts and the bytes / SHA-256
//      of the in-process layout or model are filled in, and the written file is those bytes.
//   3. Static: GenerativePlanReader.cs declares Select once and holds the selection's refusal texts; neither command keeps
//      the selection (" of 1", " of ", "carries no plan", "no rank-1 ranked alternative", a "ranked" / Rank == 1 test or a
//      null-plan test) and each calls GenerativePlanReader.Select with its own codes record.
//   4. Static (P7-101): both commands' using directives are pinned exactly (System.Globalization, System.Security.Cryptography,
//      System.Text, System.Text.Json, System.Text.RegularExpressions, Bim.Core, Bim.Generative, Bim.Gltf, in that order):
//      none became unused with P7-100, each has witnesses in the command's code (NumberStyles / CultureInfo, SHA256, UTF8Encoding,
//      JsonSerializer, the Digits Regex, the Bim.Core brief / skill types, the planner / analyzer and serializer, GltfExporter).
//      P7-102: the Bim.Core witnesses include BriefSeverity.Error and the catch (BriefException error) of both commands; a
//      self-test shows the witness check sees that catch fully qualified (the BriefException usage no longer a witness).
//   5. Compiled (P7-103): the text witness catch (BriefException error) is also checked as a compiler binding. The built
//      Release CLI (Bim.Cli.dll) is loaded by reflection; each command's ReadBrief (or, were it async / an iterator, its
//      state machine's MoveNext) has exactly one exception handler, a typed catch Clause (not a filter) whose CatchType is
//      typeof(Bim.Core.BriefException), the very type this test binds. A self-test shows the reader sees a filter
//      (catch (Exception) when (error is BriefException)) and a type parameter named BriefException as not that binding.
//      P7-104: self-tests for the state-machine branch. An async method's MoveNext compiles the method's own handlers plus the
//      async builder's catch (System.Exception, last, around the whole MoveNext, calling SetException); the reader pins that
//      raw list exactly, then identifies and drops only that builder catch, so an async subject with one catch (BriefException)
//      reads as exactly "Clause Bim.Core.BriefException" (an async method without that builder catch reads as a visible
//      problem). An iterator (try/catch around non-yield code, a yield after it) has no builder catch and reads the same.
//      P7-106: the missing-compiler-catch problem text is pinned exactly, prefix included, for the async ("async "), async
//      iterator ("async iterator ") and iterator / plain (no problem) kinds, on each subject's real clauses without that catch.
internal static class GenerativePlanSelectTests
{
    const string Pack = "ar.caba.codigo-edificacion";

    public static void Run(string root, string work, string dotnet, string cliDll, Action<bool, string, string> check)
    {
        var scratch = Path.Combine(work, "generative-plan-select");
        Directory.CreateDirectory(scratch);
        void Check(bool condition, string name, string detail = "") => check(condition, "generative-plan-select: " + name, detail);
        try { Checks(root, scratch, dotnet, cliDll, Check); }
        catch (Exception error) { Check(false, "oracle threw", error.GetType().Name + ": " + error.Message); }
    }

    static byte[] Utf8(string text) => new UTF8Encoding(false).GetBytes(text);
    static string Hex(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    static string I(int value) => value.ToString(CultureInfo.InvariantCulture);
    static string L(long value) => value.ToString(CultureInfo.InvariantCulture);
    static string Cut(string text) => text.Length > 600 ? text[..600] + "..." : text;

    // One selection as a string: "bare <source> <position>", "alternative <source> <position> <alternative position>"
    // or "refused <code> <detail>".
    static string Outcome(Func<GenerativePlanSelection> select)
    {
        try
        {
            var selected = select();
            return selected.Bare is not null && selected.Alternative is null ? "bare " + selected.Source + " " + I(selected.Position)
                : selected.Bare is null && selected.Alternative is { } alternative ? "alternative " + selected.Source + " " + I(selected.Position) + " " + I(alternative.Position)
                : "both or neither " + selected.Source;
        }
        catch (GenerativePlanException error) { return "refused " + error.Code + " " + error.Detail; }
    }

    static void Checks(string root, string scratch, string dotnet, string cliDll, Action<bool, string, string> report)
    {
        void Check(bool condition, string name, string detail = "") => report(condition, name, detail);
        (int Exit, string Out, string Err) Cli(params string[] arguments)
        {
            var start = new ProcessStartInfo(dotnet) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = new UTF8Encoding(false) };
            start.ArgumentList.Add(cliDll);
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("CLI process did not start: " + dotnet);
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(180000)) { process.Kill(true); return (-1, "<timed out>", ""); }
            process.WaitForExit();
            return (process.ExitCode, stdout.Result, stderr.Result);
        }
        var counter = 0;
        string Input(string name, string content)
        {
            var path = Path.Combine(scratch, I(++counter) + "-" + name);
            File.WriteAllText(path, content, new UTF8Encoding(false));
            return path;
        }
        string Output() => Path.Combine(scratch, I(++counter) + "-out.json");
        string Mutate(string text, Action<JsonObject> change)
        {
            var node = JsonNode.Parse(text)!.AsObject();
            change(node);
            return node.ToJsonString();
        }

        // Fixture: the example brief, its in-process alternatives set (as plan-layouts writes it), the bare rank-1 plan.
        var briefText = File.ReadAllText(Path.Combine(root, "examples", "brief", "apartment-2br.json"));
        var brief = BriefParser.Parse(briefText);
        var briefPath = Input("apartment-2br.json", briefText);
        var pack = SkillParser.Parse(File.ReadAllText(Path.Combine(root, "skills", Pack, "skill.json")));
        var set = AlternativeGenerator.Generate(brief, new AlternativeOptions(4, 0));
        var setText = AlternativeSetSerializer.Serialize(set);
        var count = set.Alternatives.Count;
        var rank1 = Enumerable.Range(0, count).FirstOrDefault(i => set.Alternatives[i].Status == AlternativeStatus.Ranked && set.Alternatives[i].Rank == 1, -1);
        Check(rank1 >= 0 && count >= 2, "fixture: the example set has a rank-1 alternative and at least two alternatives", I(rank1) + " of " + I(count));
        if (rank1 < 0 || count < 2) return;
        var plan = set.Alternatives[rank1].Plan;
        var bareText = SpacePlanSerializer.Serialize(plan);
        var setPath = Input("alternatives.json", setText);
        var barePath = Input("plan.json", bareText);
        string StatusOf(int position) => JsonNode.Parse(setText)!["alternatives"]![position]!["status"]!.GetValue<string>();
        var emptyText = Mutate(setText, node => node["alternatives"] = new JsonArray());
        var unrankedText = Mutate(setText, node => { foreach (var alternative in node["alternatives"]!.AsArray()) alternative!["rank"] = 0; });
        var nullPlanText = Mutate(setText, node => node["alternatives"]![rank1]!["plan"] = null);

        // ---- 1. GenerativePlanReader.Select, directly, for both verbs' code sets ----
        foreach (var (verb, prefix, refuseNull) in new[] { ("plan-facade", "plan_facade_", true), ("analyze-circulation", "analyze_circulation_", false) })
        {
            var invalid = prefix + "plan_invalid";
            var none = prefix + "plan_none";
            var range = prefix + "plan_index_out_of_range";
            var codes = new GenerativePlanCodes(none, range, RefuseNullRankedPlan: refuseNull);
            void Pin(string label, string text, int? index, string expected)
            {
                var actual = Outcome(() => GenerativePlanReader.Select(GenerativePlanReader.Read(text, invalid), index, codes));
                Check(actual == expected, verb + " codes, " + label + (index is { } at ? " --plan-index " + I(at) : " without --plan-index") + ": " + expected, "got " + actual);
            }
            Check(codes.None == none && codes.IndexOutOfRange == range && codes.RefuseNullRankedPlan == refuseNull, verb + " codes record carries its codes and null-plan rule");
            Pin("a bare plan", bareText, null, "bare plan 0");
            Pin("a bare plan", bareText, 0, "bare plan 0");
            Pin("a bare plan", bareText, 1, "refused " + range + " 1 of 1");
            Pin("a bare plan", bareText, int.MaxValue, "refused " + range + " 2147483647 of 1");
            Pin("the set", setText, null, "alternative alternatives " + I(rank1) + " " + I(rank1));
            for (var position = 0; position < count; position++)
                Pin("the set (" + StatusOf(position) + ")", setText, position, set.Alternatives[position].Status == AlternativeStatus.Ranked
                    ? "alternative alternatives " + I(position) + " " + I(position)
                    : "refused " + none + " alternatives[" + I(position) + "] is " + StatusOf(position) + " and carries no plan");
            Pin("the set, the count", setText, count, "refused " + range + " " + I(count) + " of " + I(count));
            Pin("the set, int32 max", setText, int.MaxValue, "refused " + range + " 2147483647 of " + I(count));
            Pin("an empty set", emptyText, null, "refused " + none + " no rank-1 ranked alternative");
            Pin("an empty set", emptyText, 0, "refused " + range + " 0 of 0");
            Pin("a set without rank 1", unrankedText, null, "refused " + none + " no rank-1 ranked alternative");
            Pin("a set without rank 1", unrankedText, rank1, "alternative alternatives " + I(rank1) + " " + I(rank1));
            Pin("a null rank-1 plan", nullPlanText, rank1, "refused " + none + " alternatives[" + I(rank1) + "] is ranked and carries no plan");
            Pin("a null rank-1 plan", nullPlanText, null, refuseNull
                ? "refused " + none + " alternatives[" + I(rank1) + "] is ranked and carries no plan"
                : "alternative alternatives " + I(rank1) + " " + I(rank1));
            if (!refuseNull)
            {
                string Parsed()
                {
                    try
                    {
                        var selected = GenerativePlanReader.Select(GenerativePlanReader.Read(nullPlanText, invalid), null, codes);
                        GenerativePlanReader.Plan(selected.Alternative!, invalid);
                        return "parsed";
                    }
                    catch (GenerativePlanException error) { return "refused " + error.Code + " " + error.Detail; }
                }
                var parsed = Parsed();
                Check(parsed == "refused " + invalid + " $.alternatives[" + I(rank1) + "].plan",
                    verb + " codes, a null rank-1 plan handed back without --plan-index is plan_invalid at its path when parsed", parsed);
            }
            var selectedPlan = GenerativePlanReader.Select(GenerativePlanReader.Read(bareText, invalid), 0, codes).Bare;
            Check(selectedPlan is not null && SpacePlanSerializer.Serialize(selectedPlan) == bareText, verb + " codes: the selected bare plan is the parsed plan (round-trips to its text)");
        }

        // ---- 2. whole-stdout literal success lines ----
        static string Json(string text) => JsonSerializer.Serialize(text);
        (string Line, byte[] Bytes)? Facade(SpacePlan chosen, string source, int index, string output)
        {
            var layout = FacadePlanner.Place(chosen, pack);
            if (layout.Status == FacadeStatus.Refused) return null;
            var bytes = Utf8(FacadeSerializer.Serialize(layout));
            return ("{\"status\":\"succeeded\",\"kind\":\"plan-facade\",\"scope\":\"diagnostic\",\"persisted\":false,\"output\":" + Json(output)
                + ",\"source\":\"" + source + "\",\"plan_index\":" + I(index) + ",\"pack\":\"ar.caba.codigo-edificacion\",\"facade_status\":\"" + (layout.IsComplete ? "complete" : "incomplete")
                + "\",\"rooms\":" + I(layout.Rooms.Count) + ",\"windows\":" + I(layout.Windows.Count) + ",\"failed_rooms\":" + I(layout.Rooms.Count(room => room.Status == FacadeRoomStatus.Failed))
                + ",\"bytes\":" + L(bytes.LongLength) + ",\"sha256\":\"" + Hex(bytes) + "\"}", bytes);
        }
        (string Line, byte[] Bytes)? Circulation(SpacePlan chosen, string source, int? index, string output)
        {
            var model = CirculationAnalyzer.Analyze(brief, chosen);
            if (model.Status == CirculationStatus.Refused) return null;
            var bytes = Utf8(CirculationSerializer.Serialize(model));
            return ("{\"status\":\"succeeded\",\"kind\":\"analyze-circulation\",\"scope\":\"diagnostic\",\"persisted\":false,\"output\":" + Json(output)
                + ",\"source\":\"" + source + "\"" + (index is { } at ? ",\"plan_index\":" + I(at) : "") + ",\"circulation_status\":\"" + (model.IsValid ? "valid" : "invalid")
                + "\",\"doors\":" + I(model.Doors.Count) + ",\"routes\":" + I(model.Routes.Count) + ",\"reachable\":" + I(model.Routes.Count(route => route.Reachable))
                + ",\"violations\":" + I(model.Violations.Count) + ",\"bytes\":" + L(bytes.LongLength) + ",\"sha256\":\"" + Hex(bytes) + "\"}", bytes);
        }
        void Literal(string label, Func<string, (string Line, byte[] Bytes)?> expectedFor, string verb, string planPath, params string[] options)
        {
            var output = Output();
            var expected = expectedFor(output);
            if (expected is not { } pinned) { Check(false, label + ": fixture: the in-process result is not refused"); return; }
            var result = Cli(new[] { verb, briefPath, planPath, output }.Concat(options).ToArray());
            var written = File.Exists(output) ? File.ReadAllBytes(output) : null;
            Check(result.Out == pinned.Line + Environment.NewLine && result.Exit == 0 && result.Err.Length == 0 && written is not null && written.SequenceEqual(pinned.Bytes),
                label + ": the whole stdout is the literal success line, exit 0, stderr empty, the expected bytes written",
                "exit " + I(result.Exit) + " out " + Cut(result.Out) + " expected " + Cut(pinned.Line) + (result.Err.Length > 0 ? " stderr " + Cut(result.Err) : "") + " file " + (written is null ? "absent" : I(written.Length)));
        }
        int Pick(Func<SpacePlan, bool> succeeds)
        {
            var ranked = Enumerable.Range(0, count).Where(i => set.Alternatives[i].Status == AlternativeStatus.Ranked && succeeds(set.Alternatives[i].Plan)).ToArray();
            return ranked.Where(i => i != rank1).DefaultIfEmpty(ranked.Length > 0 ? ranked[0] : -1).First();
        }
        var facadeIndex = Pick(chosen => FacadePlanner.Place(chosen, pack).Status != FacadeStatus.Refused);
        var circulationIndex = Pick(chosen => CirculationAnalyzer.Analyze(brief, chosen).Status != CirculationStatus.Refused);
        Check(facadeIndex >= 0 && circulationIndex >= 0, "fixture: a ranked alternative with a facade layout and one with a circulation model", I(facadeIndex) + " " + I(circulationIndex));
        if (facadeIndex >= 0)
            Literal("plan-facade --plan-index " + I(facadeIndex) + " on the set", output => Facade(set.Alternatives[facadeIndex].Plan, "alternatives", facadeIndex, output),
                "plan-facade", setPath, "--pack", Pack, "--plan-index", I(facadeIndex));
        if (circulationIndex >= 0)
            Literal("analyze-circulation --plan-index " + I(circulationIndex) + " on the set", output => Circulation(set.Alternatives[circulationIndex].Plan, "alternatives", circulationIndex, output),
                "analyze-circulation", setPath, "--plan-index", I(circulationIndex));
        Literal("plan-facade --plan-index 0 on the bare plan", output => Facade(plan, "plan", 0, output), "plan-facade", barePath, "--plan-index", "0", "--pack", Pack);
        Literal("analyze-circulation --plan-index 0 on the bare plan", output => Circulation(plan, "plan", 0, output), "analyze-circulation", barePath, "--plan-index", "0");
        Literal("plan-facade without --plan-index on the set (plan_index of the rank-1 alternative)", output => Facade(plan, "alternatives", rank1, output), "plan-facade", setPath, "--pack", Pack);
        Literal("analyze-circulation without --plan-index on the set (no plan_index)", output => Circulation(plan, "alternatives", null, output), "analyze-circulation", setPath);

        // ---- 3. static: the selection lives only in GenerativePlanReader ----
        var cli = Path.Combine(root, "interfaces", "cli");
        string CodeOf(string name)
        {
            var path = Path.Combine(cli, name);
            return File.Exists(path) ? ApplyIntentTests.CodeOf(File.ReadAllText(path), blankStrings: false) : "";
        }
        var reader = CodeOf("GenerativePlanReader.cs");
        Check(reader.Split("static GenerativePlanSelection Select(").Length - 1 == 1
            && reader.Contains("public static GenerativePlanSelection Select(GenerativePlanInput input, int? planIndex, GenerativePlanCodes codes)", StringComparison.Ordinal)
            && new[] { "\" of 1\"", "\" of \"", "\" and carries no plan\"", "\"no rank-1 ranked alternative\"" }.All(text => reader.Contains(text, StringComparison.Ordinal)),
            "GenerativePlanReader.cs declares Select(GenerativePlanInput input, int? planIndex, GenerativePlanCodes codes) once and holds the selection's refusal texts");
        foreach (var (name, refuseNull) in new[] { ("PlanFacadeCommand.cs", "true"), ("AnalyzeCirculationCommand.cs", "false") })
        {
            var code = CodeOf(name);
            var kept = new[] { "\" of 1\"", "\" of \"", "carries no plan", "no rank-1 ranked alternative", "\"ranked\"", "Rank == 1", "JsonValueKind", "Alternatives.Count", "alternatives.Count" }
                .Where(text => code.Contains(text, StringComparison.Ordinal)).ToArray();
            Check(code.Length > 0 && kept.Length == 0, name + " keeps no --plan-index selection of its own", "kept [" + string.Join(", ", kept) + "]");
            Check(code.Split("GenerativePlanReader.Select(GenerativePlanReader.Read(text, PlanInvalid), planIndex, Codes)").Length - 1 == 1
                && code.Contains("new GenerativePlanCodes(PlanNone, PlanIndexOutOfRange, RefuseNullRankedPlan: " + refuseNull + ")", StringComparison.Ordinal),
                name + " selects once through GenerativePlanReader.Select with its own codes (RefuseNullRankedPlan: " + refuseNull + ")");
        }

        // ---- 4. static (P7-101): each command's using directives, pinned; every one is still needed ----
        // After P7-100 no directive of either command became unused: each pinned namespace has a witness in the command's
        // code (comments removed, string literals kept). The exact using lines are pinned, so a removed, added or reordered
        // directive is red here (a needed one removed would also be a compile error), and a witness that disappears makes
        // its directive a candidate for removal, red here until the pin is updated.
        string[] pinned =
        [
            "using System.Globalization;", "using System.Security.Cryptography;", "using System.Text;", "using System.Text.Json;",
            "using System.Text.RegularExpressions;", "using Bim.Core;", "using Bim.Generative;", "using Bim.Gltf;",
        ];
        static string[] Usings(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n')
            .TakeWhile(line => !line.StartsWith("namespace ", StringComparison.Ordinal))
            .Where(line => line.StartsWith("using ", StringComparison.Ordinal) || line.StartsWith("global using ", StringComparison.Ordinal)).ToArray();
        // The extraction itself: an added, a removed and a reordered directive in a header are each seen.
        const string header = "#nullable enable\nusing System.Text;\nusing Bim.Core;\n\nnamespace Bim.Cli;\nusing Late;\n";
        Check(Usings(header).SequenceEqual(new[] { "using System.Text;", "using Bim.Core;" })
            && !Usings(header.Replace("using Bim.Core;\n", "using Bim.Core;\nusing Bim.Gltf;\n", StringComparison.Ordinal)).SequenceEqual(Usings(header))
            && !Usings(header.Replace("using System.Text;\n", "", StringComparison.Ordinal)).SequenceEqual(Usings(header))
            && !Usings(header.Replace("using System.Text;\nusing Bim.Core;\n", "using Bim.Core;\nusing System.Text;\n", StringComparison.Ordinal)).SequenceEqual(Usings(header))
            && Usings("global using X;\nnamespace N;\n").SequenceEqual(new[] { "global using X;" }),
            "the using-directive extraction sees an added, a removed, a reordered and a global directive");
        var witnesses = new (string Using, string[] PlanFacade, string[] AnalyzeCirculation)[]
        {
            ("using System.Globalization;", new[] { "NumberStyles.None", "CultureInfo.InvariantCulture" }, new[] { "NumberStyles.None", "CultureInfo.InvariantCulture" }),
            ("using System.Security.Cryptography;", new[] { "SHA256.HashData(bytes)" }, new[] { "SHA256.HashData(bytes)" }),
            ("using System.Text;", new[] { "new UTF8Encoding(false)" }, new[] { "new UTF8Encoding(false)" }),
            ("using System.Text.Json;", new[] { "JsonSerializer.Serialize(" }, new[] { "JsonSerializer.Serialize(" }),
            ("using System.Text.RegularExpressions;", new[] { "static readonly Regex Digits = new(", "RegexOptions.CultureInvariant" }, new[] { "static readonly Regex Digits = new(", "RegexOptions.CultureInvariant" }),
            ("using Bim.Core;", new[] { "SkillParser.IsId(", "static SkillManifest LoadPack(", "BriefParser.Parse(", "BriefValidator.Validate(", "ProjectBrief", "BriefSeverity.Error", "catch (BriefException error)" },
                new[] { "BriefParser.Parse(", "BriefValidator.Validate(", "ProjectBrief", "BriefSeverity.Error", "catch (BriefException error)" }),
            ("using Bim.Generative;", new[] { "FacadePlanner.Place(", "FacadeSerializer.Serialize(", "SpacePlan" }, new[] { "CirculationAnalyzer.Analyze(", "CirculationSerializer.Serialize(", "SpacePlan" }),
            ("using Bim.Gltf;", new[] { "GltfExporter.WriteNew(", "catch (GltfExportException" }, new[] { "GltfExporter.WriteNew(", "catch (GltfExportException" }),
        };
        Check(witnesses.Select(witness => witness.Using).SequenceEqual(pinned), "every pinned using directive has its witnesses");
        string[] Missing(string code, bool facade) => witnesses.SelectMany(witness => (facade ? witness.PlanFacade : witness.AnalyzeCirculation)
            .Where(text => !code.Contains(text, StringComparison.Ordinal)).Select(text => witness.Using + " " + text)).ToArray();
        // P7-102: the witness check sees a removed BriefException usage (the catch fully qualified as Bim.Core.BriefException,
        // which still compiles without the directive's witness) in each command's real code.
        foreach (var (name, facade) in new[] { ("PlanFacadeCommand.cs", true), ("AnalyzeCirculationCommand.cs", false) })
        {
            var code = CodeOf(name);
            var mutated = code.Replace("catch (BriefException error)", "catch (Bim.Core.BriefException error)", StringComparison.Ordinal);
            Check(code.Length > 0 && mutated != code && Missing(mutated, facade).SequenceEqual(new[] { "using Bim.Core; catch (BriefException error)" }),
                "the witness check of " + name + " sees a removed BriefException usage (P7-102)", "[" + string.Join(", ", Missing(mutated, facade)) + "]");
        }
        // ---- 5. compiled (P7-103): the catch (BriefException error) of each command binds Bim.Core.BriefException ----
        // The reader itself: a filter and a type parameter named BriefException are each seen as not that binding.
        Check(Handlers(typeof(GenerativePlanSelectTests), nameof(FilteredBriefCatch)).SequenceEqual(new[] { "Filter" })
            && Handlers(typeof(GenerativePlanSelectTests), nameof(TypeParameterBriefCatch)).SequenceEqual(new[] { "Clause type parameter BriefException" })
            && Handlers(typeof(GenerativePlanSelectTests), nameof(BoundBriefCatch)).SequenceEqual(new[] { "Clause Bim.Core.BriefException" }),
            "the compiled-handler reader sees a filter and a type parameter named BriefException as not the Bim.Core.BriefException catch (P7-103)",
            "[" + string.Join(", ", Handlers(typeof(GenerativePlanSelectTests), nameof(FilteredBriefCatch))) + "] ["
                + string.Join(", ", Handlers(typeof(GenerativePlanSelectTests), nameof(TypeParameterBriefCatch))) + "] ["
                + string.Join(", ", Handlers(typeof(GenerativePlanSelectTests), nameof(BoundBriefCatch))) + "]");
        // P7-104: the state-machine branch. Raw, the async MoveNext has the own catch then the builder's catch (System.Exception);
        // read, only the builder's catch is dropped; the iterator's MoveNext has just its own catch.
        var asyncRaw = Handlers(typeof(GenerativePlanSelectTests), nameof(AsyncBoundBriefCatch), raw: true);
        var asyncRead = Handlers(typeof(GenerativePlanSelectTests), nameof(AsyncBoundBriefCatch));
        var iteratorRead = Handlers(typeof(GenerativePlanSelectTests), nameof(IteratorBoundBriefCatch));
        Check(asyncRaw.SequenceEqual(new[] { "Clause Bim.Core.BriefException", "Clause System.Exception" })
            && asyncRead.SequenceEqual(new[] { "Clause Bim.Core.BriefException" })
            && BriefCatchType(typeof(GenerativePlanSelectTests), nameof(AsyncBoundBriefCatch)) == typeof(BriefException)
            && iteratorRead.SequenceEqual(new[] { "Clause Bim.Core.BriefException" })
            && BriefCatchType(typeof(GenerativePlanSelectTests), nameof(IteratorBoundBriefCatch)) == typeof(BriefException),
            "the compiled-handler reader reads an async method's and an iterator's catch from the state machine's MoveNext, dropping only the async builder's catch (P7-104)",
            "async raw [" + string.Join(", ", asyncRaw) + "] async [" + string.Join(", ", asyncRead) + "] iterator [" + string.Join(", ", iteratorRead) + "]");
        // P7-105: an async iterator's MoveNext (AsyncIteratorStateMachine) holds, raw, the own catch then the compiler's catch
        // (System.Exception, which completes the promise with SetException); read, only that compiler clause is dropped.
        var asyncIteratorRaw = Handlers(typeof(GenerativePlanSelectTests), nameof(AsyncIteratorBoundBriefCatch), raw: true);
        var asyncIteratorRead = Handlers(typeof(GenerativePlanSelectTests), nameof(AsyncIteratorBoundBriefCatch));
        Check(asyncIteratorRaw.SequenceEqual(new[] { "Clause Bim.Core.BriefException", "Clause System.Exception" })
            && asyncIteratorRead.SequenceEqual(new[] { "Clause Bim.Core.BriefException" })
            && BriefCatchType(typeof(GenerativePlanSelectTests), nameof(AsyncIteratorBoundBriefCatch)) == typeof(BriefException),
            "the compiled-handler reader reads an async iterator's catch from its MoveNext, dropping only the compiler's own catch (P7-105)",
            "async iterator raw [" + string.Join(", ", asyncIteratorRaw) + "] read [" + string.Join(", ", asyncIteratorRead) + "]");
        // P7-106: the problem text, prefix included, for each state-machine kind. Each subject's real raw clauses are read
        // without the compiler catch (typed System.Exception) and, second, with no catch at all (so no BriefException catch
        // either); the async and async-iterator kinds each report the missing compiler catch with their own prefix, the
        // iterator and plain kinds report nothing.
        string[] Without(string method, bool keepOwn)
        {
            var (raw, _) = Clauses(typeof(GenerativePlanSelectTests), method, raw: true);
            var kept = keepOwn ? raw.Where(clause => !(clause.Flags == ExceptionHandlingClauseOptions.Clause && clause.CatchType == typeof(Exception))).ToList()
                : new List<ExceptionHandlingClause>();
            var machine = typeof(GenerativePlanSelectTests).GetMethod(method, Declared)?.GetCustomAttribute<System.Runtime.CompilerServices.StateMachineAttribute>();
            var (clauses, problem) = DropCompilerCatch(machine, kept, "GenerativePlanSelectTests." + method);
            return Describe(clauses, problem);
        }
        const string NoBuilder = " has no builder catch (System.Exception around the whole MoveNext) last";
        var problemCases = new (string Kind, string Method, bool KeepOwn, string[] Expected)[]
        {
            ("async", nameof(AsyncBoundBriefCatch), true, new[] { "Clause Bim.Core.BriefException", "async GenerativePlanSelectTests.AsyncBoundBriefCatch" + NoBuilder }),
            ("async", nameof(AsyncBoundBriefCatch), false, new[] { "async GenerativePlanSelectTests.AsyncBoundBriefCatch" + NoBuilder }),
            ("async iterator", nameof(AsyncIteratorBoundBriefCatch), true, new[] { "Clause Bim.Core.BriefException", "async iterator GenerativePlanSelectTests.AsyncIteratorBoundBriefCatch" + NoBuilder }),
            ("async iterator", nameof(AsyncIteratorBoundBriefCatch), false, new[] { "async iterator GenerativePlanSelectTests.AsyncIteratorBoundBriefCatch" + NoBuilder }),
            ("iterator", nameof(IteratorBoundBriefCatch), true, new[] { "Clause Bim.Core.BriefException" }),
            ("iterator", nameof(IteratorBoundBriefCatch), false, Array.Empty<string>()),
            ("plain", nameof(BoundBriefCatch), true, new[] { "Clause Bim.Core.BriefException" }),
            ("plain", nameof(BoundBriefCatch), false, Array.Empty<string>()),
        };
        foreach (var (kind, method, keepOwn, expected) in problemCases)
        {
            var actual = Without(method, keepOwn);
            Check(actual.SequenceEqual(expected),
                "the compiled-handler reader reports a " + kind + " subject " + (keepOwn ? "without the compiler catch" : "with no catch at all") + " with its exact problem text (P7-106)",
                "[" + string.Join(", ", actual) + "]");
        }
        var asyncProblem = "async GenerativePlanSelectTests.AsyncBoundBriefCatch" + NoBuilder;
        var asyncIteratorProblem = "async iterator GenerativePlanSelectTests.AsyncIteratorBoundBriefCatch" + NoBuilder;
        Check(Without(nameof(AsyncBoundBriefCatch), false).SequenceEqual(new[] { asyncProblem })
            && Without(nameof(AsyncIteratorBoundBriefCatch), false).SequenceEqual(new[] { asyncIteratorProblem })
            && asyncProblem.StartsWith("async GenerativePlanSelectTests.", StringComparison.Ordinal)
            && asyncIteratorProblem.StartsWith("async iterator GenerativePlanSelectTests.", StringComparison.Ordinal)
            && !asyncIteratorProblem.StartsWith("async GenerativePlanSelectTests.", StringComparison.Ordinal),
            "the compiled-handler reader's problem prefixes distinguish async, async iterator and iterator (P7-106)",
            "[" + string.Join(", ", Without(nameof(AsyncBoundBriefCatch), false)) + "] [" + string.Join(", ", Without(nameof(AsyncIteratorBoundBriefCatch), false)) + "]");
        Assembly? built = null;
        var loadProblem = "";
        try { built = Assembly.LoadFrom(cliDll); }
        catch (Exception error) when (error is IOException or BadImageFormatException) { loadProblem = error.GetType().Name + ": " + error.Message; }
        foreach (var type in new[] { "Bim.Cli.PlanFacadeCommand", "Bim.Cli.AnalyzeCirculationCommand" })
        {
            var command = built?.GetType(type, throwOnError: false);
            var handlers = command is null ? new[] { "type " + type + " missing " + loadProblem } : Handlers(command, "ReadBrief");
            Check(handlers.SequenceEqual(new[] { "Clause Bim.Core.BriefException" }) && BriefCatchType(command!, "ReadBrief") == typeof(BriefException),
                type + ".ReadBrief compiles exactly one catch, of type Bim.Core.BriefException (P7-103)", "[" + string.Join(", ", handlers) + "]");
        }
        foreach (var (name, facade) in new[] { ("PlanFacadeCommand.cs", true), ("AnalyzeCirculationCommand.cs", false) })
        {
            var path = Path.Combine(cli, name);
            var actual = File.Exists(path) ? Usings(File.ReadAllText(path)) : Array.Empty<string>();
            Check(actual.SequenceEqual(pinned), name + " has exactly the pinned using directives, in order", "[" + string.Join(" ", actual) + "]");
            var code = CodeOf(name);
            var missing = Missing(code, facade);
            Check(code.Length > 0 && missing.Length == 0, name + " still needs every pinned using directive (each has its witnesses in the code)", "missing [" + string.Join(", ", missing) + "]");
        }
    }

    // P7-103: the compiled exception handlers of one static method (DeclaredOnly, public or not). An async or iterator
    // method keeps its body in the compiler-generated state machine, so its handlers are read from that MoveNext. Each
    // handler is "Clause <catch type full name>" (or "Clause type parameter <name>"), "Filter", "Finally" or "Fault".
    // P7-104: an async MoveNext also holds the builder's catch (System.Exception, the last clause, whose try encloses every
    // other clause); unless raw, exactly that clause is dropped, and an async method without it reads as a visible problem.
    const BindingFlags Declared = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
    static MethodInfo? BodyOf(Type type, string method)
    {
        var declared = type.GetMethod(method, Declared);
        if (declared?.GetCustomAttribute<System.Runtime.CompilerServices.StateMachineAttribute>() is { } machine)
            return machine.StateMachineType.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
        return declared;
    }
    static (List<ExceptionHandlingClause> Clauses, string? Problem) Clauses(Type type, string method, bool raw)
    {
        var body = BodyOf(type, method);
        if (body is null) return (new List<ExceptionHandlingClause>(), "method " + type.FullName + "." + method + " missing");
        var clauses = (body.GetMethodBody()?.ExceptionHandlingClauses ?? Array.Empty<ExceptionHandlingClause>()).ToList();
        // P7-105: an async iterator's MoveNext (AsyncIteratorStateMachineAttribute, not an AsyncStateMachineAttribute) ends
        // with the same compiler catch (System.Exception, completing the promise), dropped the same way.
        var machine = type.GetMethod(method, Declared)?.GetCustomAttribute<System.Runtime.CompilerServices.StateMachineAttribute>();
        return raw ? (clauses, null) : DropCompilerCatch(machine, clauses, type.FullName + "." + method);
    }
    // P7-106: the drop itself, on a given clause list, so its problem text can be pinned for every state-machine kind.
    static (List<ExceptionHandlingClause> Clauses, string? Problem) DropCompilerCatch(System.Runtime.CompilerServices.StateMachineAttribute? machine,
        List<ExceptionHandlingClause> clauses, string name)
    {
        if (machine is not (System.Runtime.CompilerServices.AsyncStateMachineAttribute or System.Runtime.CompilerServices.AsyncIteratorStateMachineAttribute))
            return (clauses, null);
        var builder = clauses.LastOrDefault();
        if (builder is not null && builder.Flags == ExceptionHandlingClauseOptions.Clause && builder.CatchType == typeof(Exception)
            && clauses.All(clause => ReferenceEquals(clause, builder) || (clause.TryOffset >= builder.TryOffset
                && clause.HandlerOffset + clause.HandlerLength <= builder.TryOffset + builder.TryLength)))
            return (clauses.Take(clauses.Count - 1).ToList(), null);
        return (clauses, (machine is System.Runtime.CompilerServices.AsyncIteratorStateMachineAttribute ? "async iterator " : "async ") + name + " has no builder catch (System.Exception around the whole MoveNext) last");
    }
    static string[] Handlers(Type type, string method, bool raw = false)
    {
        var (clauses, problem) = Clauses(type, method, raw);
        return Describe(clauses, problem);
    }
    static string[] Describe(List<ExceptionHandlingClause> clauses, string? problem)
    {
        return clauses.Select(clause => clause.Flags switch
        {
            ExceptionHandlingClauseOptions.Clause => "Clause " + (clause.CatchType is not { } caught ? "?" : caught.IsGenericParameter ? "type parameter " + caught.Name : caught.FullName),
            var other => other.ToString(),
        }).Concat(problem is null ? Array.Empty<string>() : new[] { problem }).ToArray();
    }
    static Type? BriefCatchType(Type type, string method) => Clauses(type, method, raw: false) is var (clauses, problem) && problem is null
        ? clauses.Where(clause => clause.Flags == ExceptionHandlingClauseOptions.Clause).Select(clause => clause.CatchType).SingleOrDefault()
        : null;
    // Reader self-test subjects (only inspected by reflection): a filter, a type parameter named BriefException, the bound
    // catch, (P7-104) the bound catch in an async method and in an iterator and (P7-105) in an async iterator.
    static string FilteredBriefCatch(string text)
    {
        try { _ = BriefParser.Parse(text); return "parsed"; }
        catch (Exception error) when (error is BriefException) { return error.Message; }
    }
    static string TypeParameterBriefCatch<BriefException>(string text) where BriefException : FormatException
    {
        try { _ = BriefParser.Parse(text); return "parsed"; }
        catch (BriefException error) { return error.Message; }
    }
    static string BoundBriefCatch(string text)
    {
        try { _ = BriefParser.Parse(text); return "parsed"; }
        catch (BriefException error) { return error.Code; }
    }
    static async Task<string> AsyncBoundBriefCatch(string text)
    {
        await Task.Yield();
        try { _ = BriefParser.Parse(text); return "parsed"; }
        catch (BriefException error) { return error.Code; }
    }
    // A yield cannot sit in a try that has a catch, so the catch guards the non-yield code and the yield follows it.
    static IEnumerable<string> IteratorBoundBriefCatch(string text)
    {
        string result;
        try { _ = BriefParser.Parse(text); result = "parsed"; }
        catch (BriefException error) { result = error.Code; }
        yield return result;
    }
    // P7-105: an async iterator; the await sits in the try (a yield cannot), the yield follows the catch.
    static async IAsyncEnumerable<string> AsyncIteratorBoundBriefCatch(string text)
    {
        string result;
        try { await Task.Yield(); _ = BriefParser.Parse(text); result = "parsed"; }
        catch (BriefException error) { result = error.Code; }
        yield return result;
    }
}
