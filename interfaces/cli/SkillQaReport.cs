#nullable enable
using System.Text.Json;
using System.Text.Json.Nodes;
using Bim.Core;

namespace Bim.Cli;

// P5-81 `skill-qa project.json [--skills skills-directory] [--pack id]...`: the QA skill packs (kind qa) of a skills
// directory run over a BIM-IR project. P5-83 split: this file is the read-only QA evaluation (argument parse without the
// P5-82 --bcf options, project read, skills read, pack selection, resolution, checks and the report line) shared by the
// CLI verb (interfaces/cli/SkillQaCommand.cs, which adds --bcf and its writer) and the MCP tool skill_qa
// (interfaces/mcp/SkillQaTool.cs, through Query). It writes nothing and references no writer and no Bim.Gltf type, so
// Bim.Mcp.csproj links it (and not SkillQaCommand.cs). No store, no pipe, no Revit.
// Skills directory: as skill-list (P5-21): --skills (made absolute, a trailing separator trimmed), else <package>/skills
// when SkillPackLookup.PackageRoot of the binary directory is a release package, else <repository>/skills of
// RevitCommandPolicy.RepositoryRoot. The directory is read once by SkillLoader.LoadDirectory.
// Packs: every pack of kind qa in ordinal id order, or exactly the --pack ids (each a qa pack of the directory). One
// SkillResolver.Resolve over the selected packs (requirements resolved from the same catalogue); packs lists the
// resolution's skills {id, version} in ordinal id order.
// Evaluation: SkillElementValidator.Validate(resolution, project) and SkillRoomValidator.Validate(resolution,
// RoomFacts.FromProject(project, no names)), so a space matches only room rules whose pattern matches an empty name
// (e.g. "*"), and a room that no rule targets is not reported. Both reports are merged in (element id, qualified rule id)
// ordinal order, the validators' own order. A failing check is a finding {"element","kind","rule","severity","property",
// "value","bound","message","detail"}; a check that cannot be evaluated is a not_evaluable entry {"element","kind","rule",
// "severity","property","reason","detail"} (reason the ElementReasons code, room_not_evaluable for a room check), never a
// pass. checked counts the evaluated (passing or failing) checks; errors and warnings count findings by severity.
// Success prints one line {"status":"succeeded","skills_path","packs":[{"id","version"}],"checked","findings",
// "not_evaluable","errors","warnings","passed"}; passed is no error-severity finding and no error-severity not_evaluable
// entry (a not-evaluable warning or info rule alone keeps passed true; rooms no rule targets do not count); exit 0 when
// passed, exit 1 otherwise (as the validate verb exits 1 on issues). Numbers are JSON numbers (culture-invariant), the bytes are identical across runs.
// Refusals print one line, exit 1:
//   {"status":"failed","code":"skill_qa_usage","detail":<usage>}  no or two project paths, a blank, NUL-holding or
//       "--"-prefixed value, an unknown option, --skills twice, the same --pack twice, a missing value;
//   {"status":"failed","code":"input_*"}  the project read through BoundedInput, its code unchanged;
//   {"status":"failed","code":"skill_qa_project_invalid"}  not a Project, null elements, kinds, geometry or dependencies,
//       or duplicate element ids;
//   {"status":"failed","code":"skill_qa_repository_not_found"}  no --skills and neither a package nor a repository root;
//   {"status":"failed","code","field","detail","file"}  the loader's SkillException unchanged (root_missing, ...);
//   {"status":"failed","code":"skill_qa_pack_unknown","pack"}  a --pack id the directory does not hold;
//   {"status":"failed","code":"skill_qa_pack_not_qa","pack","kind"}  a --pack id of another kind;
//   {"status":"failed","code":"skill_qa_no_packs"}  no --pack and the directory holds no qa pack;
//   {"status":"failed","code":"skill_qa_unresolved","issues":[{"code","subject","detail"}]}  the resolver's issues;
//   {"status":"failed","code":"skill_qa_internal_error"}  a defect (IntentPlan.Internal, detail on stderr).
// Precedence: usage, (CLI only: the --bcf output path), project read, project shape, skills directory, loader, packs
// (argument order), resolution.
internal static class SkillQaReport
{
    public const string Verb = "skill-qa";
    // The one usage text of the verb (the CLI's, --bcf included): the skill_qa_usage detail of the CLI and of the MCP tool.
    public const string Usage = "usage: skill-qa project.json [--skills skills-directory] [--pack id]... [--bcf out.bcfzip|out.bcf --bcf-timestamp yyyy-MM-ddTHH:mm:ssZ]";
    public const string UsageCode = "skill_qa_usage";
    public const string ProjectInvalid = "skill_qa_project_invalid";
    public const string RepositoryNotFound = "skill_qa_repository_not_found";
    public const string PackUnknown = "skill_qa_pack_unknown";
    public const string PackNotQa = "skill_qa_pack_not_qa";
    public const string NoPacks = "skill_qa_no_packs";
    public const string Unresolved = "skill_qa_unresolved";
    public const string RoomNotEvaluable = "room_not_evaluable";

    internal sealed record Options(string Project, string? Skills, IReadOnlyList<string> Packs);

    internal enum Outcome { Pass, Fail, Open }

    internal sealed record Check(string Element, string Kind, string Rule, SkillSeverity Severity, Outcome Outcome, string Property, double? Value, double? Bound,
        string Reason, string Message, string Detail);

    // A finished report: the success line's members (the CLI appends its --bcf members to it), passed, the checks that did
    // not pass (Fail and Open) in report order, and the project read.
    internal sealed record Report(JsonObject Envelope, bool Passed, IReadOnlyList<Check> NotPassed, Project Project);

    // P5-83: the shared handler of the MCP tool skill_qa. args[0] is the verb. The envelope of the verb's whole path without
    // --bcf (success exit 0 when passed and 1 when not, a typed refusal exit 1, a defect IntentPlan.Internal's with its
    // stderr detail in Diagnostic); it never prints. usage is the skill_qa_usage detail when the parser refused, else null.
    public static IntentEnvelope Query(string[] args, out string? usage)
    {
        usage = null;
        try
        {
            if (Parse(args) is not { } options) { usage = Usage; return UsageRefusal(); }
            return Evaluate(options, out var report) ?? Line(report!);
        }
        catch (Exception error) { usage = null; return IntentPlan.Internal(Verb, error); }
    }

    public static IntentEnvelope UsageRefusal() => new(JsonSerializer.Serialize(new { status = "failed", code = UsageCode, detail = Usage }), 1);

    // The report line: exit 0 when passed, 1 otherwise.
    public static IntentEnvelope Line(Report report) => new(report.Envelope.ToJsonString(), report.Passed ? 0 : 1);

    // Everything after usage: null and the report, or the typed refusal (report null).
    public static IntentEnvelope? Evaluate(Options options, out Report? report)
    {
        report = null;
        string text;
        try { text = BoundedInput.ReadText(options.Project); }
        catch (InputRejectedException error) { return IntentPlan.Failed(error.Message); }
        if (ReadProject(text) is not { } project) return IntentPlan.Failed(ProjectInvalid);

        var skillsDirectory = options.Skills;
        if (skillsDirectory is null)
        {
            var root = SkillPackLookup.PackageRoot(AppContext.BaseDirectory) ?? RevitCommandPolicy.RepositoryRoot(AppContext.BaseDirectory);
            if (root is null) return IntentPlan.Failed(RepositoryNotFound);
            skillsDirectory = Path.Combine(root, "skills");
        }
        var skills = Path.TrimEndingDirectorySeparator(Path.GetFullPath(skillsDirectory));
        SkillCatalog catalog;
        try { catalog = SkillLoader.LoadDirectory(skills); }
        catch (SkillException error)
        {
            return new IntentEnvelope(JsonSerializer.Serialize(new { status = "failed", code = error.Code, field = error.Field, detail = error.Detail, file = error.File }), 1);
        }

        var selected = new List<string>();
        if (options.Packs.Count == 0)
        {
            selected.AddRange(catalog.Skills.Where(pack => pack.Kind == SkillKind.Qa).Select(pack => pack.Id).OrderBy(id => id, StringComparer.Ordinal));
            if (selected.Count == 0) return IntentPlan.Failed(NoPacks);
        }
        foreach (var id in options.Packs)
        {
            var pack = catalog.Find(id);
            if (pack is null) return new IntentEnvelope(JsonSerializer.Serialize(new { status = "failed", code = PackUnknown, pack = id }), 1);
            if (pack.Kind != SkillKind.Qa)
                return new IntentEnvelope(JsonSerializer.Serialize(new { status = "failed", code = PackNotQa, pack = id, kind = SkillParser.KindName(pack.Kind) }), 1);
            selected.Add(id);
        }
        var resolution = SkillResolver.Resolve(catalog, selected.Select(id => new SkillRequest(id)).ToArray());
        if (!resolution.Succeeded)
        {
            var issues = resolution.Issues.Select(issue => new { code = issue.Code, subject = issue.Subject, detail = issue.Detail }).ToArray();
            return new IntentEnvelope(JsonSerializer.Serialize(new { status = "failed", code = Unresolved, issues }), 1);
        }
        report = Build(skills, resolution, project);
        return null;
    }

    static Report Build(string skills, SkillResolution resolution, Project project)
    {
        var kinds = project.Elements.GroupBy(element => element.Id.ToString("D"), StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First().Kind ?? "", StringComparer.Ordinal);
        var elements = SkillElementValidator.Validate(resolution, project);
        var rooms = SkillRoomValidator.Validate(resolution, RoomFacts.FromProject(project, new Dictionary<Guid, string>()));
        var checks = elements.Findings.Select(finding => new Check(finding.ElementId, finding.ElementKind, finding.RuleId, finding.Severity,
                finding.Outcome == ElementCheckOutcome.Pass ? Outcome.Pass : finding.Outcome == ElementCheckOutcome.Fail ? Outcome.Fail : Outcome.Open,
                finding.Property, finding.Measured, finding.Bound, finding.Reason ?? "", finding.Message, finding.Detail))
            .Concat(rooms.Findings.Select(finding => new Check(finding.RoomId, kinds.TryGetValue(finding.RoomId, out var kind) ? kind : "", finding.RuleId, finding.Severity,
                finding.Outcome == RoomCheckOutcome.Pass ? Outcome.Pass : finding.Outcome == RoomCheckOutcome.Fail ? Outcome.Fail : Outcome.Open,
                finding.Property, finding.Measured, finding.Required, RoomNotEvaluable, finding.Message, finding.Detail)))
            .OrderBy(check => check.Element, StringComparer.Ordinal).ThenBy(check => check.Rule, StringComparer.Ordinal).ToArray();

        var notPassed = new List<Check>();
        var findings = new JsonArray();
        var open = new JsonArray();
        int errors = 0, warnings = 0, evaluated = 0, openErrors = 0;
        foreach (var check in checks)
        {
            if (check.Outcome == Outcome.Open)
            {
                if (check.Severity == SkillSeverity.Error) openErrors++;
                open.Add(new JsonObject
                {
                    ["element"] = check.Element, ["kind"] = check.Kind, ["rule"] = check.Rule, ["severity"] = SkillParser.SeverityName(check.Severity),
                    ["property"] = check.Property, ["reason"] = check.Reason, ["detail"] = check.Detail,
                });
                notPassed.Add(check);
                continue;
            }
            evaluated++;
            if (check.Outcome == Outcome.Pass) continue;
            if (check.Severity == SkillSeverity.Error) errors++;
            if (check.Severity == SkillSeverity.Warning) warnings++;
            findings.Add(new JsonObject
            {
                ["element"] = check.Element, ["kind"] = check.Kind, ["rule"] = check.Rule, ["severity"] = SkillParser.SeverityName(check.Severity),
                ["property"] = check.Property, ["value"] = check.Value, ["bound"] = check.Bound, ["message"] = check.Message, ["detail"] = check.Detail,
            });
            notPassed.Add(check);
        }
        var packs = new JsonArray();
        foreach (var pack in resolution.Skills.OrderBy(pack => pack.Id, StringComparer.Ordinal))
            packs.Add(new JsonObject { ["id"] = pack.Id, ["version"] = pack.Version.ToString() });
        // An error-severity check that cannot be evaluated is never a pass: it fails the run like an error finding.
        var passed = errors == 0 && openErrors == 0;
        var envelope = new JsonObject
        {
            ["status"] = "succeeded", ["skills_path"] = skills, ["packs"] = packs, ["checked"] = evaluated, ["findings"] = findings,
            ["not_evaluable"] = open, ["errors"] = errors, ["warnings"] = warnings, ["passed"] = passed,
        };
        return new Report(envelope, passed, notPassed, project);
    }

    // A Project with non-null elements, kinds, geometry and dependencies and unique element ids, else null.
    static Project? ReadProject(string text)
    {
        Project? project;
        try { project = JsonSerializer.Deserialize<Project>(text); }
        catch (JsonException) { return null; }
        // A lone surrogate escape ("\ud800") is valid JSON but not text; if reading it throws InvalidOperationException, the same refusal.
        catch (InvalidOperationException) { return null; }
        if (project?.Elements is null || project.Elements.Any(e => e is null || e.Kind is null || e.GeometryMetres is null || e.Dependencies is null)) return null;
        var ids = new HashSet<Guid>();
        return project.Elements.All(element => ids.Add(element.Id)) ? project : null;
    }

    // A usage-refused option value: blank, "--"-prefixed or NUL-holding.
    public static bool Bad(string value) => string.IsNullOrWhiteSpace(value) || value.StartsWith("--", StringComparison.Ordinal) || value.Contains('\0');

    // args[0] is the verb; the options are the project, --skills and --pack (the CLI strips --bcf/--bcf-timestamp first).
    // Null on any usage problem.
    public static Options? Parse(IReadOnlyList<string> args)
    {
        string? project = null, skills = null;
        var packs = new List<string>();
        for (var index = 1; index < args.Count; index++)
        {
            var argument = args[index];
            if (argument is "--skills" or "--pack")
            {
                if (index + 1 >= args.Count || Bad(args[index + 1])) return null;
                var value = args[++index];
                if (argument == "--skills")
                {
                    if (skills is not null) return null;
                    skills = value;
                }
                else
                {
                    if (packs.Contains(value, StringComparer.Ordinal)) return null;
                    packs.Add(value);
                }
                continue;
            }
            if (project is not null || Bad(argument)) return null;
            project = argument;
        }
        return project is null ? null : new Options(project, skills, packs);
    }
}
