using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bim.Core;

// P5-81 `skill-qa project.json [--skills dir] [--pack id]...`: the QA skill packs (kind qa) of a skills directory run over a
// BIM-IR project on the CLI, read-only. Oracles, all against real Release CLI processes:
//   1. Clean fixture (a level, two walls, an axis door and window inside their host, a space): exit 0, passed true,
//      errors 0, packs = every qa pack of the repository skills/ in ordinal id order with its version, skills_path the
//      repository skills directory; the failing (element, rule) pairs and the not-evaluable (element, rule, reason) triples
//      equal the in-process SkillElementValidator + SkillRoomValidator result over one SkillResolver resolution, in
//      (element id, qualified rule id) ordinal order.
//   2. Failing fixture (a 50 mm wall, a 400 mm door): exit 1, passed false, findings carry
//      bim.qa.element-basics/wall-thickness-min (value 50, bound 75) and bim.qa.element-basics/door-width-min (value 400,
//      bound 700), severity error, with element, rule, severity, property, value, bound, message and detail.
//   3. --pack bim.qa.element-basics limits packs to that one: no bim.qa.room-basics rule in findings or not_evaluable.
//   4. A door whose only dependency is its level is not evaluable on its host rules (host_missing in not_evaluable, never
//      in findings): those rules are error severity, so the run fails (passed false, exit 1) with errors 0; the clean
//      run's not-evaluable checks are warning/info only and it still passes.
//   5. Refusals (exit 1, one line): skill_qa_pack_unknown, skill_qa_pack_not_qa (bim.style.compact-modern),
//      skill_qa_usage (bad option, no project, two projects, a repeated --pack, a valueless --skills), the BoundedInput
//      input_not_found unchanged, skill_qa_project_invalid (not JSON; an element with a null Kind), the loader's root_missing unchanged.
//   6. Two runs print identical bytes; the scratch tree and the repository skills/ are unchanged (nothing written).
//   7. Program.cs registers the verb.
static class SkillQaTests
{
    const string ElementPack = "bim.qa.element-basics";
    const string RoomPack = "bim.qa.room-basics";
    static readonly Provenance Origin = new("skill-qa-tests", "unit");
    static readonly Guid LevelId = Guid.Parse("00000000-0000-4000-8000-000000000a01");
    static readonly Guid WallId = Guid.Parse("00000000-0000-4000-8000-000000000a10");
    static readonly Guid Wall2Id = Guid.Parse("00000000-0000-4000-8000-000000000a11");
    static readonly Guid DoorId = Guid.Parse("00000000-0000-4000-8000-000000000a20");
    static readonly Guid WindowId = Guid.Parse("00000000-0000-4000-8000-000000000a30");
    static readonly Guid SpaceId = Guid.Parse("00000000-0000-4000-8000-000000000a40");

    static Element Level() => new(LevelId, "level", new[] { 0.0 }, Array.Empty<Guid>(), Origin);
    static Element Wall(Guid id, double ax, double ay, double bx, double by, double thickness) =>
        new(id, "wall", new[] { ax, ay, bx, by, 2.7, thickness }, new[] { LevelId }, Origin);
    static Element Opening(string kind, Guid id, double ax, double bx, double sill, double height, params Guid[] dependencies) =>
        new(id, kind, new[] { ax, 0, bx, 0, sill, height }, dependencies.Length == 0 ? new[] { LevelId, WallId } : dependencies, Origin);
    static Element Space() => new(SpaceId, "space", new[] { 0.1, 0.1, 3.8, 3.8 }, new[] { LevelId, WallId, Wall2Id }, Origin);
    static Project Model(params Element[] elements) => new(Guid.Parse("00000000-0000-4000-8000-000000000aff"), 0, elements);

    static Project Clean() => Model(Level(), Wall(WallId, 0, 0, 4, 0, 0.2), Wall(Wall2Id, 0, 0, 0, 4, 0.2),
        Opening("door", DoorId, 0.5, 1.4, 0, 2.1), Opening("window", WindowId, 2, 3.2, 0.9, 1.2), Space());
    static Project Failing() => Model(Level(), Wall(WallId, 0, 0, 4, 0, 0.05), Wall(Wall2Id, 0, 0, 0, 4, 0.2),
        Opening("door", DoorId, 0.5, 0.9, 0, 2.1), Opening("window", WindowId, 2, 3.2, 0.9, 1.2));
    static Project Hostless() => Model(Level(), Wall(WallId, 0, 0, 4, 0, 0.2), Opening("door", DoorId, 0.5, 1.4, 0, 2.1, LevelId));

    public static void Run(string root, string work, string dotnet, string cliDll, Action<bool, string, string> check)
    {
        var scratch = Path.Combine(work, "skill-qa");
        Directory.CreateDirectory(scratch);
        void Check(bool condition, string name, string detail = "") => check(condition, "skill-qa: " + name, detail);

        (int Exit, string Out, string Err) Cli(params string[] arguments)
        {
            var start = new ProcessStartInfo(dotnet) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = new UTF8Encoding(false) };
            start.ArgumentList.Add(cliDll);
            start.ArgumentList.Add("skill-qa");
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
        static string D((int Exit, string Out, string Err) r) => "exit " + r.Exit.ToString(CultureInfo.InvariantCulture) + " " + (r.Out.Length > 1500 ? r.Out[..1500] + "..." : r.Out) + (r.Err.Length > 0 ? " stderr " + r.Err : "");
        static JsonObject? Parse(string line)
        {
            try { return JsonNode.Parse(line) as JsonObject; }
            catch (JsonException) { return null; }
        }
        string Write(string name, Project project) { var path = Path.Combine(scratch, name); File.WriteAllText(path, JsonSerializer.Serialize(project)); return path; }

        var skills = Path.GetFullPath(Path.Combine(root, "skills"));
        var skillsDigest = TreeDigest(skills);
        SkillCatalog catalog;
        try { catalog = SkillLoader.LoadDirectory(skills); }
        catch (SkillException error) { Check(false, "the repository skills load in process", error.Code + " " + error.File); return; }
        var qaPacks = catalog.Skills.Where(pack => pack.Kind == SkillKind.Qa).Select(pack => pack.Id).Order(StringComparer.Ordinal).ToArray();
        Check(qaPacks.Contains(ElementPack, StringComparer.Ordinal) && qaPacks.Contains(RoomPack, StringComparer.Ordinal), "the repository has the element and room QA packs", string.Join(",", qaPacks));

        // In-process expectation: failing (element|rule) and not-evaluable (element|rule|reason) in the merged order.
        (string[] Failing, string[] NotEvaluable) Expected(Project project, string[] packs)
        {
            var resolution = SkillResolver.Resolve(catalog, packs.Select(id => new SkillRequest(id)).ToArray());
            var elements = SkillElementValidator.Validate(resolution, project);
            var rooms = SkillRoomValidator.Validate(resolution, RoomFacts.FromProject(project, new Dictionary<Guid, string>()));
            var all = elements.Findings.Select(f => (Id: f.ElementId, Rule: f.RuleId, Fail: f.Outcome == ElementCheckOutcome.Fail, Open: f.Outcome == ElementCheckOutcome.NotEvaluable, Reason: f.Reason ?? ""))
                .Concat(rooms.Findings.Select(f => (Id: f.RoomId, Rule: f.RuleId, Fail: f.Outcome == RoomCheckOutcome.Fail, Open: f.Outcome == RoomCheckOutcome.NotEvaluable, Reason: "room_not_evaluable")))
                .OrderBy(f => f.Id, StringComparer.Ordinal).ThenBy(f => f.Rule, StringComparer.Ordinal).ToArray();
            return (all.Where(f => f.Fail).Select(f => f.Id + "|" + f.Rule).ToArray(), all.Where(f => f.Open).Select(f => f.Id + "|" + f.Rule + "|" + f.Reason).ToArray());
        }
        static string[] Seen(JsonObject top, string member, bool reason) => top[member]!.AsArray().Select(n => n!["element"]!.GetValue<string>() + "|" + n["rule"]!.GetValue<string>()
            + (reason ? "|" + n["reason"]!.GetValue<string>() : "")).ToArray();

        var clean = Write("clean.json", Clean());
        var failing = Write("failing.json", Failing());
        var hostless = Write("hostless.json", Hostless());
        var scratchDigest = TreeDigest(scratch);

        // ---- 1. clean fixture ----
        var cleanRun = Cli(clean);
        var cleanTop = Parse(cleanRun.Out);
        Check(cleanRun.Exit == 0 && cleanTop?["status"]?.GetValue<string>() == "succeeded" && cleanTop["passed"]?.GetValue<bool>() == true
            && cleanTop["errors"]?.GetValue<int>() == 0, "a clean project passes with 0 errors, exit 0", D(cleanRun));
        if (cleanTop?["packs"] is JsonArray cleanPacks)
        {
            Check(string.Join(",", cleanTop.Select(pair => pair.Key)) == "status,skills_path,packs,checked,findings,not_evaluable,errors,warnings,passed",
                "the envelope members are status, skills_path, packs, checked, findings, not_evaluable, errors, warnings, passed", cleanRun.Out);
            Check(cleanTop["skills_path"]!.GetValue<string>() == skills, "skills_path is the repository skills directory", D(cleanRun));
            Check(cleanPacks.Select(p => p!["id"]!.GetValue<string>()).SequenceEqual(qaPacks)
                && cleanPacks.All(p => p!["version"]!.GetValue<string>() == catalog.Find(p["id"]!.GetValue<string>())!.Version.ToString()),
                "by default packs are every qa pack in ordinal id order with its version", D(cleanRun));
            var expected = Expected(Clean(), qaPacks);
            Check(Seen(cleanTop, "findings", false).SequenceEqual(expected.Failing) && Seen(cleanTop, "not_evaluable", true).SequenceEqual(expected.NotEvaluable),
                "findings and not_evaluable equal the in-process validators, in (element id, rule id) order", D(cleanRun) + " | expected " + string.Join(";", expected.NotEvaluable));
            Check(cleanTop["checked"]!.GetValue<int>() > 0, "the clean run evaluated checks", D(cleanRun));
            var cleanOpen = cleanTop["not_evaluable"]!.AsArray();
            Check(cleanOpen.Count > 0 && cleanOpen.All(n => n!["severity"]!.GetValue<string>() != "error")
                && cleanOpen.Any(n => n!["rule"]!.GetValue<string>() == RoomPack + "/wall-bounded" && n["severity"]!.GetValue<string>() == "warning"),
                "the clean run's not-evaluable checks (room-basics wall-bounded warning, door-operation-known info) are not errors, so it still passes", D(cleanRun));
        }
        else Check(false, "the clean run prints a JSON envelope with packs", D(cleanRun));

        // ---- 2. failing fixture ----
        var failRun = Cli(failing);
        var failTop = Parse(failRun.Out);
        Check(failRun.Exit == 1 && failTop?["status"]?.GetValue<string>() == "succeeded" && failTop["passed"]?.GetValue<bool>() == false && failTop["errors"]?.GetValue<int>() >= 2,
            "a 50 mm wall and a 400 mm door fail: passed false, exit 1", D(failRun));
        if (failTop?["findings"] is JsonArray failFindings)
        {
            JsonNode? Finding(Guid element, string rule) => failFindings.FirstOrDefault(n => n!["element"]!.GetValue<string>() == element.ToString("D") && n["rule"]!.GetValue<string>() == rule);
            var wall = Finding(WallId, ElementPack + "/wall-thickness-min");
            var door = Finding(DoorId, ElementPack + "/door-width-min");
            Check(wall is not null && wall["severity"]!.GetValue<string>() == "error" && wall["value"]!.GetValue<double>() == 50 && wall["bound"]!.GetValue<double>() == 75
                && wall["property"]!.GetValue<string>() == "thickness_mm" && wall["message"]!.GetValue<string>().Length > 0 && wall["detail"]!.GetValue<string>().Length > 0,
                "wall-thickness-min is an error finding with value 50 and bound 75", D(failRun));
            Check(door is not null && door["severity"]!.GetValue<string>() == "error" && door["value"]!.GetValue<double>() == 400 && door["bound"]!.GetValue<double>() == 700,
                "door-width-min is an error finding with value 400 and bound 700", D(failRun));
            var expected = Expected(Failing(), qaPacks);
            Check(Seen(failTop, "findings", false).SequenceEqual(expected.Failing), "failing findings equal the in-process validators, in order", D(failRun));
            var errors = failFindings.Count(n => n!["severity"]!.GetValue<string>() == "error");
            var warnings = failFindings.Count(n => n!["severity"]!.GetValue<string>() == "warning");
            Check(failTop["errors"]!.GetValue<int>() == errors && failTop["warnings"]!.GetValue<int>() == warnings, "errors and warnings count the findings by severity", D(failRun));
        }
        else Check(false, "the failing run prints findings", D(failRun));

        // ---- 3. --pack ----
        var onlyRun = Cli(failing, "--pack", ElementPack);
        var onlyTop = Parse(onlyRun.Out);
        Check(onlyRun.Exit == 1 && onlyTop?["packs"] is JsonArray onlyPacks && onlyPacks.Count == 1 && onlyPacks[0]!["id"]!.GetValue<string>() == ElementPack
            && onlyTop["findings"]!.AsArray().Concat(onlyTop["not_evaluable"]!.AsArray()).All(n => n!["rule"]!.GetValue<string>().StartsWith(ElementPack + "/", StringComparison.Ordinal)),
            "--pack bim.qa.element-basics limits the run to that pack", D(onlyRun));
        var withSkills = Cli(failing, "--skills", skills, "--pack", ElementPack);
        Check(withSkills.Exit == onlyRun.Exit && withSkills.Out == onlyRun.Out, "--skills with the repository directory prints the same bytes", D(withSkills));

        // ---- 4. not evaluable ----
        var openRun = Cli(hostless, "--pack", ElementPack);
        var openTop = Parse(openRun.Out);
        var doorText = DoorId.ToString("D");
        Check(openTop?["not_evaluable"] is JsonArray open && open.Any(n => n!["element"]!.GetValue<string>() == doorText && n["rule"]!.GetValue<string>() == ElementPack + "/door-inside-host-start"
                && n["reason"]!.GetValue<string>() == ElementReasons.HostMissing && n["detail"]!.GetValue<string>().Length > 0)
            && openTop["findings"]!.AsArray().All(n => n!["rule"]!.GetValue<string>() != ElementPack + "/door-inside-host-start"),
            "a door without a host wall lands in not_evaluable (host_missing), never in findings", D(openRun));
        Check(openRun.Exit == 1 && openTop?["passed"]?.GetValue<bool>() == false && openTop["errors"]?.GetValue<int>() == 0,
            "an error-severity rule that is not evaluable fails the run (passed false, exit 1) although no finding is an error", D(openRun));

        // ---- 5. refusals ----
        void Refused(string name, string code, params string[] arguments)
        {
            var result = Cli(arguments);
            var top = Parse(result.Out);
            Check(result.Exit == 1 && top?["status"]?.GetValue<string>() == "failed" && top["code"]?.GetValue<string>() == code && !result.Out.Contains('\n'), name + ": " + code, D(result));
        }
        Refused("an unknown pack", "skill_qa_pack_unknown", clean, "--pack", "xx.no.such-pack");
        Refused("a non-qa pack", "skill_qa_pack_not_qa", clean, "--pack", "bim.style.compact-modern");
        Refused("an unknown option", "skill_qa_usage", clean, "--nope");
        Refused("no project", "skill_qa_usage");
        Refused("two projects", "skill_qa_usage", clean, failing);
        Refused("a repeated --pack", "skill_qa_usage", clean, "--pack", ElementPack, "--pack", ElementPack);
        Refused("a valueless --skills", "skill_qa_usage", clean, "--skills");
        var missingRun = Cli(Path.Combine(scratch, "missing.json"));
        Check(missingRun.Exit == 1 && missingRun.Out == "{\"status\":\"failed\",\"code\":\"input_not_found\"}", "a missing project is the BoundedInput input_not_found refusal unchanged", D(missingRun));
        var invalid = Path.Combine(scratch, "invalid.json");
        File.WriteAllText(invalid, "{oops");
        Refused("a project that is not JSON", "skill_qa_project_invalid", invalid);
        var nullKind = Write("null-kind.json", Model(Level(), new Element(WallId, null!, new[] { 0.0, 0, 4, 0, 2.7, 0.2 }, new[] { LevelId }, Origin)));
        Refused("an element with a null Kind", "skill_qa_project_invalid", nullKind);
        File.Delete(nullKind);
        var noRoot = Path.Combine(scratch, "no-skills");
        var rootRun = Cli(clean, "--skills", noRoot);
        Check(rootRun.Exit == 1 && Parse(rootRun.Out) is { } rootTop && rootTop["code"]?.GetValue<string>() == "root_missing" && rootTop["file"]?.GetValue<string>() == "."
            && string.Join(",", rootTop.Select(pair => pair.Key)) == "status,code,field,detail,file" && !Directory.Exists(noRoot),
            "a missing skills directory is the loader's root_missing unchanged, not created", D(rootRun));
        File.Delete(invalid);

        // ---- 6. determinism and read-only ----
        var cleanAgain = Cli(clean);
        var failAgain = Cli(failing);
        Check(cleanAgain.Exit == cleanRun.Exit && cleanAgain.Out == cleanRun.Out && failAgain.Exit == failRun.Exit && failAgain.Out == failRun.Out,
            "two runs print identical bytes", D(cleanAgain) + " | " + D(failAgain));
        Check(TreeDigest(scratch) == scratchDigest, "no file is written next to the inputs", scratch);
        Check(TreeDigest(skills) == skillsDigest, "the repository skills tree is unchanged", skills);

        // ---- 7. registration ----
        var program = File.ReadAllText(Path.Combine(root, "interfaces", "cli", "Program.cs"));
        Check(program.Contains("case \"skill-qa\": SkillQaCommand.Run(args); break;", StringComparison.Ordinal), "Program.cs registers skill-qa");
    }

    // Relative paths and SHA-256 of every file below a directory, ordinal order.
    static string TreeDigest(string directory)
    {
        if (!Directory.Exists(directory)) return "<missing>";
        var builder = new StringBuilder();
        foreach (var entry in Directory.GetFileSystemEntries(directory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            builder.Append(Path.GetRelativePath(directory, entry).Replace('\\', '/')).Append('\n');
            if (File.Exists(entry)) builder.Append(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(entry)))).Append('\n');
        }
        return builder.ToString();
    }
}
