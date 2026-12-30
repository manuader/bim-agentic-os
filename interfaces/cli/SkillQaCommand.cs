#nullable enable
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Bim.Core;
using Bim.Gltf;

namespace Bim.Cli;

// P5-81 `skill-qa project.json [--skills skills-directory] [--pack id]...`: the QA skill packs (kind qa) of a skills
// directory run over a BIM-IR project on the CLI. P5-83: the read-only evaluation (parse without --bcf, project and skills
// read, packs, resolution, checks, the report line and every P5-81 refusal) lives in interfaces/cli/SkillQaReport.cs,
// shared with the MCP tool skill_qa; its header documents that behaviour. This file is the CLI verb: it strips the
// P5-82 --bcf/--bcf-timestamp pairs from the arguments (tokenized exactly as before: a --skills or --pack value is never
// read as an option), parses the rest with SkillQaReport.Parse, checks the --bcf output path, runs SkillQaReport.Evaluate
// and, with --bcf, writes the archive (the only writer, and the only Bim.Gltf use, of the verb). Bytes and exit codes are
// those of P5-81/P5-82 unchanged; Bim.Mcp.csproj does not compile this file.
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
    public const string Verb = SkillQaReport.Verb;
    public const string Usage = SkillQaReport.Usage;
    public const string BcfExists = "skill_qa_bcf_exists";
    public const string BcfInvalid = "skill_qa_bcf_invalid";
    public const string BcfRefused = "skill_qa_bcf_refused";
    public const string BcfIoError = "skill_qa_bcf_io_error";
    public const string BcfIssueKind = "skill-qa-finding";
    public const string BcfAuthor = "bim-agentic-os-skill-qa";

    static readonly string[] BcfExtensions = [".bcfzip", ".bcf"];
    static readonly System.Text.RegularExpressions.Regex StampShape = new("^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}Z\\z",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    sealed record Options(SkillQaReport.Options Report, string? Bcf, DateTimeOffset Stamp);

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
        if (Parse(args) is not { } options) return SkillQaReport.UsageRefusal();
        if (options.Bcf is { } bcfPath && GltfExportCommand.OutputProblem(bcfPath, BcfExtensions, out _) is string badOutput)
            return badOutput == "output_exists" ? IntentPlan.Failed(BcfExists)
                : new IntentEnvelope(JsonSerializer.Serialize(new { status = "failed", code = BcfInvalid, detail = badOutput }), 1);
        if (SkillQaReport.Evaluate(options.Report, out var report) is { } refusal) return refusal;
        return options.Bcf is { } output ? WithBcf(report!, output, options.Stamp) : SkillQaReport.Line(report!);
    }

    // P5-82: the report's not-passing checks as a NEW BCF archive; the line gains bcf, bcf_topics and bcf_sha256.
    static IntentEnvelope WithBcf(SkillQaReport.Report report, string output, DateTimeOffset stamp)
    {
        var issues = report.NotPassed.Select(check => check.Outcome == SkillQaReport.Outcome.Open
                ? Issue(check, "not evaluable", "reason " + check.Reason + "\n" + check.Detail)
                : Issue(check, "failed", check.Message + "\n" + check.Detail + "\nproperty " + check.Property + ": value " + Number(check.Value) + ", bound " + Number(check.Bound)))
            .ToList();
        var project = report.Project;
        byte[] bytes;
        try { bytes = BcfZip.Write(BcfExport.Entries(issues, new BcfExportOptions(project.Id.ToString("D"), "skill-qa " + project.Id.ToString("D"), BcfAuthor, stamp)), stamp); }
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
        var envelope = report.Envelope;
        envelope["bcf"] = output;
        envelope["bcf_topics"] = issues.Count;
        envelope["bcf_sha256"] = Convert.ToHexString(SHA256.HashData(bytes));
        return SkillQaReport.Line(report);
    }

    // One BCF issue per failing or not-evaluable check (P5-82); the id is name-based on (rule, element).
    static BcfIssue Issue(SkillQaReport.Check check, string verdict, string description)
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

    // args[0] is the verb. Null on any usage problem. The --bcf and --bcf-timestamp pairs are taken out in the same
    // left-to-right tokenization as SkillQaReport.Parse (a --skills or --pack token always takes the next token as its value,
    // so "--skills --bcf x" stays a usage error), the rest goes to SkillQaReport.Parse.
    static Options? Parse(string[] args)
    {
        string? bcf = null, stampText = null;
        var rest = new List<string> { args[0] };
        for (var index = 1; index < args.Length; index++)
        {
            var argument = args[index];
            if (argument is "--skills" or "--pack")
            {
                rest.Add(argument);
                if (index + 1 < args.Length) rest.Add(args[++index]);
                continue;
            }
            if (argument is "--bcf" or "--bcf-timestamp")
            {
                if (index + 1 >= args.Length || SkillQaReport.Bad(args[index + 1])) return null;
                var value = args[++index];
                if (argument == "--bcf")
                {
                    if (bcf is not null) return null;
                    bcf = value;
                }
                else
                {
                    if (stampText is not null) return null;
                    stampText = value;
                }
                continue;
            }
            rest.Add(argument);
        }
        if (SkillQaReport.Parse(rest) is not { } report || (bcf is null) != (stampText is null)) return null;
        var stamp = default(DateTimeOffset);
        if (stampText is not null && (!StampShape.IsMatch(stampText)
                || !DateTimeOffset.TryParseExact(stampText, "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out stamp)
                || stamp.Year < 1980 || stamp.Year > 2107))
            return null;
        return new Options(report, bcf, stamp);
    }
}
