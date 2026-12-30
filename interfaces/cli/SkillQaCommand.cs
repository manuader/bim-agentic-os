#nullable enable
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bim.Core;
using Bim.Gltf;

namespace Bim.Cli;

// P5-81 `skill-qa project.json [--skills skills-directory] [--pack id]...`: the QA skill packs (kind qa) of a skills
// directory run over a BIM-IR project on the CLI. Read-only: nothing is written, no store, no pipe, no Revit.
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
// Precedence: usage, project read, project shape, skills directory, loader, packs (argument order), resolution.
// P5-82 `--bcf out.bcfzip|out.bcf --bcf-timestamp yyyy-MM-ddTHH:mm:ssZ` (both or neither, each at most once; the timestamp
// exactly that UTC shape, a real date, year 1980..2107; anything else is skill_qa_usage) also writes the report's checks as
// a NEW BCF 3.0 archive: BcfZip.Write(BcfExport.Entries(issues, options), timestamp), as bcf-export does. One issue per
// finding and per not_evaluable entry: id BcfExport.DeriveGuid("skill-qa-finding", rule + "|" + element) (so the topic
// GUID is BcfExport.TopicGuid of it), title "<rule> failed on <kind> <element>" or "<rule> not evaluable on <kind>
// <element>" (no "<kind> " when the kind is empty; cut to BcfLimits.MaxTitleLength), severity BcfExport.FromSkill of the
// rule severity, rule_id the qualified rule id, element_ids [element], description the message, detail and
// property/value/bound (finding) or reason and detail (not evaluable). Options: project id the Project id ("D"), name
// "skill-qa <id>", author "bim-agentic-os-skill-qa", no originating system. No check gives a valid zero-topic archive.
// The path follows bcf-export (GltfExportCommand.OutputProblem with .bcfzip/.bcf), is checked right after usage and before
// the project is read: skill_qa_bcf_exists (existing file or directory, never overwritten), skill_qa_bcf_invalid (detail
// the output_* code). After the report: skill_qa_bcf_refused {"code","bcf_code","detail"} when the library refuses (e.g.
// more than BcfLimits.MaxIssues checks), skill_qa_bcf_io_error (detail) when the exclusive write fails; no file then.
// On success the report line gains ,"bcf":<path as given>,"bcf_topics":<issues>,"bcf_sha256":<upper hex> at its end and the
// exit code keeps its P5-81 meaning (the archive is written when findings fail). Without --bcf nothing changes.
internal static class SkillQaCommand
{
    public const string Verb = "skill-qa";
    public const string Usage = "usage: skill-qa project.json [--skills skills-directory] [--pack id]... [--bcf out.bcfzip|out.bcf --bcf-timestamp yyyy-MM-ddTHH:mm:ssZ]";
    public const string UsageCode = "skill_qa_usage";
    public const string ProjectInvalid = "skill_qa_project_invalid";
    public const string RepositoryNotFound = "skill_qa_repository_not_found";
    public const string PackUnknown = "skill_qa_pack_unknown";
    public const string PackNotQa = "skill_qa_pack_not_qa";
    public const string NoPacks = "skill_qa_no_packs";
    public const string Unresolved = "skill_qa_unresolved";
    public const string RoomNotEvaluable = "room_not_evaluable";
    public const string BcfExists = "skill_qa_bcf_exists";
    public const string BcfInvalid = "skill_qa_bcf_invalid";
    public const string BcfRefused = "skill_qa_bcf_refused";
    public const string BcfIoError = "skill_qa_bcf_io_error";
    public const string BcfIssueKind = "skill-qa-finding";
    public const string BcfAuthor = "bim-agentic-os-skill-qa";

    static readonly string[] BcfExtensions = [".bcfzip", ".bcf"];
    static readonly System.Text.RegularExpressions.Regex StampShape = new("^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}Z\\z",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    sealed record Options(string Project, string? Skills, IReadOnlyList<string> Packs, string? Bcf, DateTimeOffset Stamp);

    public static void Run(string[] args)
    {
        IntentEnvelope envelope;
        try { envelope = Execute(args); }
        catch (Exception error) { envelope = IntentPlan.Internal(Verb, error); }
        // The internal-error detail once on stderr (a Console.Error that throws is ignored), then the line: a Console.Out
        // that throws drops only the line, exit 1 (the skill-list P5-31/P5-33 pattern, kept local to this verb).
        if (envelope.Diagnostic is { } detail)
        {
            try { Console.Error.WriteLine(detail); }
            catch (Exception) { }
        }
        try { (envelope with { Diagnostic = null }).Print(); }
        catch (Exception) { Environment.ExitCode = 1; }
    }

    static IntentEnvelope Execute(string[] args)
    {
        if (Parse(args) is not { } options)
            return new IntentEnvelope(JsonSerializer.Serialize(new { status = "failed", code = UsageCode, detail = Usage }), 1);
        if (options.Bcf is { } bcfPath && GltfExportCommand.OutputProblem(bcfPath, BcfExtensions, out _) is string badOutput)
            return badOutput == "output_exists" ? IntentPlan.Failed(BcfExists)
                : new IntentEnvelope(JsonSerializer.Serialize(new { status = "failed", code = BcfInvalid, detail = badOutput }), 1);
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
        return Report(skills, resolution, project, options);
    }

    static IntentEnvelope Report(string skills, SkillResolution resolution, Project project, Options options)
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

        var issues = new List<BcfIssue>();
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
                issues.Add(Issue(check, "not evaluable", "reason " + check.Reason + "\n" + check.Detail));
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
            issues.Add(Issue(check, "failed", check.Message + "\n" + check.Detail + "\nproperty " + check.Property + ": value " + Number(check.Value) + ", bound " + Number(check.Bound)));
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
        if (options.Bcf is { } output)
        {
            byte[] bytes;
            try { bytes = BcfZip.Write(BcfExport.Entries(issues, new BcfExportOptions(project.Id.ToString("D"), "skill-qa " + project.Id.ToString("D"), BcfAuthor, options.Stamp)), options.Stamp); }
            catch (BcfExportException error)
            {
                return new IntentEnvelope(JsonSerializer.Serialize(new { status = "failed", code = BcfRefused, bcf_code = error.Code, detail = error.Detail }), 1);
            }
            try { GltfExporter.WriteNew(bytes, output); }
            catch (GltfExportException error) when (error.Code == "output_exists") { return IntentPlan.Failed(BcfExists); }
            catch (GltfExportException error) { return new IntentEnvelope(JsonSerializer.Serialize(new { status = "failed", code = BcfIoError, detail = error.Code }), 1); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return new IntentEnvelope(JsonSerializer.Serialize(new { status = "failed", code = BcfIoError, detail = error.GetType().Name }), 1);
            }
            envelope["bcf"] = output;
            envelope["bcf_topics"] = issues.Count;
            envelope["bcf_sha256"] = Convert.ToHexString(SHA256.HashData(bytes));
        }
        return new IntentEnvelope(envelope.ToJsonString(), passed ? 0 : 1);
    }

    // One BCF issue per failing or not-evaluable check (P5-82); the id is name-based on (rule, element).
    static BcfIssue Issue(Check check, string verdict, string description)
    {
        var title = check.Rule + " " + verdict + " on " + (check.Kind.Length > 0 ? check.Kind + " " : "") + check.Element;
        if (title.Length > BcfLimits.MaxTitleLength)
        {
            var cut = BcfLimits.MaxTitleLength;
            if (char.IsHighSurrogate(title[cut - 1])) cut--;
            title = title[..cut];
        }
        if (description.Length > BcfLimits.MaxDescriptionLength)
        {
            var cut = BcfLimits.MaxDescriptionLength;
            if (char.IsHighSurrogate(description[cut - 1])) cut--;
            description = description[..cut];
        }
        return new BcfIssue(BcfExport.DeriveGuid(BcfIssueKind, check.Rule + "|" + check.Element), title, description, BcfExport.FromSkill(check.Severity), check.Rule, [check.Element]);
    }

    static string Number(double? value) => value is { } number ? number.ToString("R", CultureInfo.InvariantCulture) : "none";

    enum Outcome { Pass, Fail, Open }

    sealed record Check(string Element, string Kind, string Rule, SkillSeverity Severity, Outcome Outcome, string Property, double? Value, double? Bound,
        string Reason, string Message, string Detail);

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

    // args[0] is the verb. Null on any usage problem.
    static Options? Parse(string[] args)
    {
        string? project = null, skills = null, bcf = null, stampText = null;
        var packs = new List<string>();
        static bool Bad(string value) => string.IsNullOrWhiteSpace(value) || value.StartsWith("--", StringComparison.Ordinal) || value.Contains('\0');
        for (var index = 1; index < args.Length; index++)
        {
            var argument = args[index];
            if (argument is "--skills" or "--pack" or "--bcf" or "--bcf-timestamp")
            {
                if (index + 1 >= args.Length || Bad(args[index + 1])) return null;
                var value = args[++index];
                if (argument == "--bcf")
                {
                    if (bcf is not null) return null;
                    bcf = value;
                }
                else if (argument == "--bcf-timestamp")
                {
                    if (stampText is not null) return null;
                    stampText = value;
                }
                else if (argument == "--skills")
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
        if (project is null || (bcf is null) != (stampText is null)) return null;
        var stamp = default(DateTimeOffset);
        if (stampText is not null && (!StampShape.IsMatch(stampText)
                || !DateTimeOffset.TryParseExact(stampText, "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out stamp)
                || stamp.Year < 1980 || stamp.Year > 2107))
            return null;
        return new Options(project, skills, packs, bcf, stamp);
    }
}
