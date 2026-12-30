using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bim.Core;
using Bim.Generative;

// P7-98 one shared plan.json reader (interfaces/cli/GenerativePlanReader.cs) for analyze-circulation (P7-96) and
// plan-facade (P7-97). A behaviour-preserving extraction, so the oracles pin the exact bytes both verbs printed before it:
//   1. Byte pins, against real Release CLI processes: on a matrix of plan inputs (the canonical alternatives set and bare
//      space plan of the example brief, text that is not JSON, nesting at and past MaxDepth 64, wrong roots, wrong
//      versions, an unknown member, a malformed later alternative, a malformed room in the chosen or bare plan, an empty
//      alternatives array, a rank-1 alternative whose plan is null) each verb's whole stdout is byte-identical to the line
//      its pre-P7-98 code path printed (computed here from that code: the same anonymous-object JsonSerializer shapes, the
//      literal refusal lines), exit code as before, stderr empty, no output file on a refusal. The two verbs' readers
//      differ only where they did before: a null rank-1 plan is analyze_circulation_plan_invalid at its path but
//      plan_facade_plan_none ("alternatives[i] is ranked and carries no plan"). plan-facade's --plan-index on top: every
//      position of the set (its layout when ranked, plan_none naming the status otherwise), the count itself and past it
//      (plan_index_out_of_range "<i> of <count>"), 0 on an empty set ("0 of 0"), 0 and 1 on a bare plan ("1 of 1"), and the
//      precedence (a malformed bare plan or later alternative is plan_invalid before any index or none refusal).
//   2. Static: GenerativePlanReader.cs holds the one JsonDocument.Parse with MaxDepth = 64; neither command's code keeps
//      its own JsonDocument parse, MaxDepth, member tables or plan parser, and both call GenerativePlanReader.Read with
//      their own PlanInvalid code.
internal static class GenerativePlanReaderTests
{
    const string Pack = "ar.caba.codigo-edificacion";

    public static void Run(string root, string work, string dotnet, string cliDll, Action<bool, string, string> check)
    {
        var scratch = Path.Combine(work, "generative-plan-reader");
        Directory.CreateDirectory(scratch);
        void Check(bool condition, string name, string detail = "") => check(condition, "generative-plan-reader: " + name, detail);
        try { Checks(root, scratch, dotnet, cliDll, Check); }
        catch (Exception error) { Check(false, "oracle threw", error.GetType().Name + ": " + error.Message); }
    }

    static byte[] Utf8(string text) => new UTF8Encoding(false).GetBytes(text);
    static string Hex(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    static string I(int value) => value.ToString(CultureInfo.InvariantCulture);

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
        static string Cut(string text) => text.Length > 600 ? text[..600] + "..." : text;

        // Fixture: the example brief, its in-process alternatives set (as plan-layouts writes it) and the facade pack.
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
        string StatusOf(int position) => JsonNode.Parse(setText)!["alternatives"]![position]!["status"]!.GetValue<string>();
        string Mutate(string text, Action<JsonObject> change)
        {
            var node = JsonNode.Parse(text)!.AsObject();
            change(node);
            return node.ToJsonString();
        }

        // The pre-P7-98 stdout lines, from the commands' own shapes.
        static string Failed(string code, string detail) => "{\"status\":\"failed\",\"code\":\"" + code + "\",\"detail\":\"" + detail + "\"}";
        string Refusals(string code, IEnumerable<(string Code, string Subject, string Detail)> checks) =>
            JsonSerializer.Serialize(new { status = "failed", code, refusals = checks.Select(c => new { code = c.Code, subject = c.Subject, detail = c.Detail }) });
        (string Line, bool Written, byte[] Bytes) Circulation(SpacePlan chosen, string source, string output)
        {
            var model = CirculationAnalyzer.Analyze(brief, chosen);
            if (model.Status == CirculationStatus.Refused) return (Refusals("analyze_circulation_refused", model.Checks.Select(c => (c.Code, c.Subject, c.Detail))), false, Array.Empty<byte>());
            var bytes = Utf8(CirculationSerializer.Serialize(model));
            return (JsonSerializer.Serialize(new
            {
                status = "succeeded", kind = "analyze-circulation", scope = "diagnostic", persisted = false, output, source,
                circulation_status = model.IsValid ? "valid" : "invalid", doors = model.Doors.Count, routes = model.Routes.Count,
                reachable = model.Routes.Count(route => route.Reachable), violations = model.Violations.Count,
                bytes = bytes.LongLength, sha256 = Hex(bytes),
            }), true, bytes);
        }
        (string Line, bool Written, byte[] Bytes) Facade(SpacePlan chosen, string source, int index, string output)
        {
            var layout = FacadePlanner.Place(chosen, pack);
            if (layout.Status == FacadeStatus.Refused) return (Refusals("plan_facade_refused", layout.Checks.Select(c => (c.Code, c.Subject, c.Detail))), false, Array.Empty<byte>());
            var bytes = Utf8(FacadeSerializer.Serialize(layout));
            return (JsonSerializer.Serialize(new
            {
                status = "succeeded", kind = "plan-facade", scope = "diagnostic", persisted = false, output, source, plan_index = index, pack = pack.Id,
                facade_status = layout.IsComplete ? "complete" : "incomplete", rooms = layout.Rooms.Count, windows = layout.Windows.Count,
                failed_rooms = layout.Rooms.Count(room => room.Status == FacadeRoomStatus.Failed),
                bytes = bytes.LongLength, sha256 = Hex(bytes),
            }), true, bytes);
        }

        // One run: the whole stdout is the expected line + newline, exit 0 iff written, stderr empty, the file as expected.
        void Pin(string label, string verb, string planPath, Func<string, (string Line, bool Written, byte[] Bytes)> expectedFor, params string[] options)
        {
            var output = Output();
            var expected = expectedFor(output);
            var result = Cli(new[] { verb, briefPath, planPath, output }.Concat(options).ToArray());
            var written = File.Exists(output) ? File.ReadAllBytes(output) : null;
            var fileOk = expected.Written ? written is not null && written.SequenceEqual(expected.Bytes) : written is null && !Directory.Exists(output);
            Check(result.Out == expected.Line + Environment.NewLine && result.Exit == (expected.Written ? 0 : 1) && result.Err.Length == 0 && fileOk,
                verb + " " + label + ": stdout byte-identical to the pre-P7-98 line" + (expected.Written ? ", exit 0, the expected bytes written" : ", exit 1, nothing written"),
                "exit " + I(result.Exit) + " out " + Cut(result.Out) + " expected " + Cut(expected.Line) + (result.Err.Length > 0 ? " stderr " + Cut(result.Err) : "") + " file " + (written is null ? "absent" : I(written.Length)));
        }
        void Both(string label, string planPath, string detail)
        {
            Pin(label, "analyze-circulation", planPath, _ => (Failed("analyze_circulation_plan_invalid", detail), false, Array.Empty<byte>()));
            Pin(label, "plan-facade", planPath, _ => (Failed("plan_facade_plan_invalid", detail), false, Array.Empty<byte>()), "--pack", Pack);
        }

        // ---- 1a. canonical shapes ----
        var setPath = Input("alternatives.json", setText);
        var barePath = Input("plan.json", bareText);
        Pin("the canonical alternatives set", "analyze-circulation", setPath, output => Circulation(plan, "alternatives", output));
        Pin("the canonical alternatives set", "plan-facade", setPath, output => Facade(plan, "alternatives", rank1, output), "--pack", Pack);
        Pin("the canonical bare plan", "analyze-circulation", barePath, output => Circulation(plan, "plan", output));
        Pin("the canonical bare plan", "plan-facade", barePath, output => Facade(plan, "plan", 0, output), "--pack", Pack);

        // ---- 1b. malformed text, depth, roots, versions, members ----
        Both("text that is not JSON", Input("not-json.json", "{"), "json");
        Both("an empty file", Input("empty.json", ""), "json");
        Both("trailing garbage", Input("trailing.json", bareText + "x"), "json");
        Both("arrays nested 64 deep (MaxDepth admits them; wrong root)", Input("depth64.json", new string('[', 64) + new string(']', 64)), "$");
        Both("arrays nested 65 deep (past MaxDepth)", Input("depth65.json", new string('[', 65) + new string(']', 65)), "json");
        Both("a plan_version object nested 65 deep", Input("depth65-object.json", "{\"plan_version\":" + new string('[', 64) + new string(']', 64) + "}"), "json");
        Both("an array root", Input("array.json", "[]"), "$");
        Both("a string root", Input("string.json", "\"plan\""), "$");
        Both("an empty object", Input("empty-object.json", "{}"), "$");
        Both("an object of another shape", Input("other.json", "{\"brief_version\":1}"), "$");
        Both("plan_version 2", Input("plan-v2.json", bareText.Replace("\"plan_version\":1", "\"plan_version\":2", StringComparison.Ordinal)), "$.plan_version");
        Both("a bare plan with an unknown member", Input("plan-extra.json", bareText.Replace("\"plan_version\":1,", "\"plan_version\":1,\"extra\":0,", StringComparison.Ordinal)), "$");
        Both("a bare plan with a text x_m", Input("plan-room.json", Mutate(bareText, node => node["rooms"]![0]!["x_m"] = "a")), "$.rooms[0].x_m");
        Both("alternatives_version 2", Input("set-v2.json", setText.Replace("\"alternatives_version\":1", "\"alternatives_version\":2", StringComparison.Ordinal)), "$.alternatives_version");
        Both("a set with an unknown member", Input("set-extra.json", setText.Replace("\"alternatives_version\":1,", "\"alternatives_version\":1,\"extra\":0,", StringComparison.Ordinal)), "$");
        Both("a set whose alternatives is an object", Input("set-object.json", Mutate(setText, node => node["alternatives"] = new JsonObject())), "$.alternatives");
        var lastPath = "$.alternatives[" + I(count - 1) + "].status";
        var laterBad = Input("set-later.json", Mutate(setText, node => node["alternatives"]![count - 1]!["status"] = 5));
        Both("a set whose last alternative has a numeric status", laterBad, lastPath);
        Both("a set whose first alternative has a text rank", Input("set-rank.json", Mutate(setText, node => node["alternatives"]![0]!["rank"] = "1")), "$.alternatives[0].rank");
        var chosenRoom = "$.alternatives[" + I(rank1) + "].plan.rooms[0].x_m";
        Both("a set whose rank-1 plan has a text x_m", Input("set-room.json", Mutate(setText, node => node["alternatives"]![rank1]!["plan"]!["rooms"]![0]!["x_m"] = "a")), chosenRoom);

        // ---- 1c. empty set, null rank-1 plan: the two verbs' own refusals ----
        var emptySet = Input("set-empty.json", Mutate(setText, node => node["alternatives"] = new JsonArray()));
        Pin("an empty alternatives array", "analyze-circulation", emptySet, _ => (Failed("analyze_circulation_plan_none", "no rank-1 ranked alternative"), false, Array.Empty<byte>()));
        Pin("an empty alternatives array", "plan-facade", emptySet, _ => (Failed("plan_facade_plan_none", "no rank-1 ranked alternative"), false, Array.Empty<byte>()), "--pack", Pack);
        Pin("an empty alternatives array with --plan-index 0", "plan-facade", emptySet, _ => (Failed("plan_facade_plan_index_out_of_range", "0 of 0"), false, Array.Empty<byte>()), "--pack", Pack, "--plan-index", "0");
        var nullPlan = Input("set-null-plan.json", Mutate(setText, node => node["alternatives"]![rank1]!["plan"] = null));
        Pin("a rank-1 alternative with a null plan", "analyze-circulation", nullPlan, _ => (Failed("analyze_circulation_plan_invalid", "$.alternatives[" + I(rank1) + "].plan"), false, Array.Empty<byte>()));
        Pin("a rank-1 alternative with a null plan", "plan-facade", nullPlan, _ => (Failed("plan_facade_plan_none", "alternatives[" + I(rank1) + "] is ranked and carries no plan"), false, Array.Empty<byte>()), "--pack", Pack);
        Pin("a rank-1 alternative with a null plan by --plan-index", "plan-facade", nullPlan, _ => (Failed("plan_facade_plan_none", "alternatives[" + I(rank1) + "] is ranked and carries no plan"), false, Array.Empty<byte>()),
            "--pack", Pack, "--plan-index", I(rank1));
        var unranked = Input("set-unranked.json", Mutate(setText, node => { foreach (var alternative in node["alternatives"]!.AsArray()) alternative!["rank"] = 0; }));
        Pin("a set without a rank-1 alternative", "analyze-circulation", unranked, _ => (Failed("analyze_circulation_plan_none", "no rank-1 ranked alternative"), false, Array.Empty<byte>()));
        Pin("a set without a rank-1 alternative", "plan-facade", unranked, _ => (Failed("plan_facade_plan_none", "no rank-1 ranked alternative"), false, Array.Empty<byte>()), "--pack", Pack);

        // ---- 1d. plan-facade --plan-index on top of the shared reader ----
        for (var position = 0; position < count; position++)
        {
            var at = position;
            var alternative = set.Alternatives[at];
            Pin("--plan-index " + I(at), "plan-facade", setPath, output => alternative.Status == AlternativeStatus.Ranked
                ? Facade(alternative.Plan, "alternatives", at, output)
                : (Failed("plan_facade_plan_none", "alternatives[" + I(at) + "] is " + StatusOf(at) + " and carries no plan"), false, Array.Empty<byte>()), "--pack", Pack, "--plan-index", I(at));
        }
        Pin("--plan-index = the count", "plan-facade", setPath, _ => (Failed("plan_facade_plan_index_out_of_range", I(count) + " of " + I(count)), false, Array.Empty<byte>()), "--pack", Pack, "--plan-index", I(count));
        Pin("--plan-index 2147483647", "plan-facade", setPath, _ => (Failed("plan_facade_plan_index_out_of_range", "2147483647 of " + I(count)), false, Array.Empty<byte>()), "--pack", Pack, "--plan-index", "2147483647");
        Pin("--plan-index 0 on a bare plan", "plan-facade", barePath, output => Facade(plan, "plan", 0, output), "--pack", Pack, "--plan-index", "0");
        Pin("--plan-index 1 on a bare plan", "plan-facade", barePath, _ => (Failed("plan_facade_plan_index_out_of_range", "1 of 1"), false, Array.Empty<byte>()), "--pack", Pack, "--plan-index", "1");
        Pin("--plan-index 1 on a malformed bare plan (plan first)", "plan-facade", Input("plan-extra-index.json", bareText.Replace("\"plan_version\":1,", "\"plan_version\":1,\"extra\":0,", StringComparison.Ordinal)),
            _ => (Failed("plan_facade_plan_invalid", "$"), false, Array.Empty<byte>()), "--pack", Pack, "--plan-index", "1");
        Pin("--plan-index 0 with a malformed last alternative (every alternative first)", "plan-facade", laterBad, _ => (Failed("plan_facade_plan_invalid", lastPath), false, Array.Empty<byte>()), "--pack", Pack, "--plan-index", "0");
        Pin("--plan-index past the count with a malformed last alternative", "plan-facade", laterBad, _ => (Failed("plan_facade_plan_invalid", lastPath), false, Array.Empty<byte>()), "--pack", Pack, "--plan-index", I(count + 5));

        // ---- 2. static: one parse, in the shared reader ----
        var cli = Path.Combine(root, "interfaces", "cli");
        var readerPath = Path.Combine(cli, "GenerativePlanReader.cs");
        var reader = File.Exists(readerPath) ? ApplyIntentTests.CodeOf(File.ReadAllText(readerPath), blankStrings: false) : "";
        Check(reader.Split("JsonDocument.Parse(").Length - 1 == 1 && reader.Contains("MaxDepth = 64", StringComparison.Ordinal)
            && reader.Contains("internal static class GenerativePlanReader", StringComparison.Ordinal),
            "interfaces/cli/GenerativePlanReader.cs is an internal static class with the one JsonDocument.Parse and MaxDepth = 64", File.Exists(readerPath) ? "" : "missing");
        foreach (var name in new[] { "AnalyzeCirculationCommand.cs", "PlanFacadeCommand.cs" })
        {
            var path = Path.Combine(cli, name);
            var code = File.Exists(path) ? ApplyIntentTests.CodeOf(File.ReadAllText(path), blankStrings: false) : "";
            var kept = new[] { "JsonDocument", "MaxDepth", "SetMembers", "PlanMembers", "RoomMembers", "class Malformed", "static SpacePlan Plan(" }.Where(api => code.Contains(api, StringComparison.Ordinal)).ToArray();
            Check(code.Length > 0 && kept.Length == 0 && code.Contains("GenerativePlanReader.Read(text, PlanInvalid)", StringComparison.Ordinal)
                && code.Contains("GenerativePlanReader.Plan(", StringComparison.Ordinal),
                name + " keeps no JsonDocument parse or plan parser of its own and reads through GenerativePlanReader.Read(text, PlanInvalid) / GenerativePlanReader.Plan",
                "kept [" + string.Join(", ", kept) + "]");
        }
    }
}
