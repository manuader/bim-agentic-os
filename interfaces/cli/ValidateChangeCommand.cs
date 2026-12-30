#nullable enable
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Bim.Core;
using Bim.Gltf;

namespace Bim.Cli;

// P3-95 `validate-change before.json after.json output.json`: the P3-04 localized validation (core/Bim.Core/LocalValidation.cs)
// reachable from the CLI. It reads two BIM-IR Projects, builds the deterministic plan Compiler.Diff(before, after'), runs
// LocalValidation.Validate(before, after', plan) on the affected closure only and merges it with
// LocalValidation.ValidateAll(before) (LocalValidation.Merge), which equals LocalValidation.ValidateAll(after). It never
// contacts a pipe, a store or the native host.
//   before, after  Project JSON files (default System.Text.Json options, like diff/validate), read through
//                  BoundedInput.ReadText; not JSON, not text (a lone surrogate escape), not a Project, null elements, or an
//                  element with a null kind, geometry or dependencies is validate_change_project_invalid (detail which).
//   Revision rule: after.Revision >= before.Revision (the same revision, or a committed or later head); an earlier after is
//                  validate_change_revision_regressed. The revision is no element: the plan compares elements, so after'
//                  is after re-stamped to before.Revision (Compiler.Diff demands equal revisions); after_sha256 hashes after.
//   output.json    a new .json file: the shared OutputProblem rule (never overwritten, never a link, the parent must exist).
// Output bytes: UTF-8 (no BOM) of {"version":1,"before_sha256","after_sha256","total_elements","affected","revalidated",
// "findings":[{"element","code","message"}],"local_findings"}; hashes are Compiler.Hash (upper-case hex SHA-256 of the
// serialized Project); affected/revalidated are element ids ("D") in LocalValidation order (Guid order); findings are the
// merged result sorted like ValidateAll; local_findings counts the findings of the revalidated elements. Byte-identical for
// the same inputs.
// Result, one stdout line {"status":"ok"|"findings","output","sha256","findings","revalidated","total"} (sha256 of the written
// bytes); exit 0 when there are no findings, 1 when there are (like validate); the file is written either way.
// Refusals, exit 1, one line {"status":"failed","code"[,"detail"]}, nothing written, first failure only, in this order:
//   validate_change_usage (not exactly three arguments; detail the usage); the output codes (output_path_invalid,
//   output_extension_unsupported, output_link_rejected, output_directory_not_found, output_exists); the input codes of the
//   before then the after read (input_*, detail "before"/"after"); validate_change_project_invalid (before, then after);
//   invalid_ir (Compiler.Validate, before then after; detail "<which>: <code>[ <element id>]" of the first issue);
//   validate_change_project_mismatch (different project ids); validate_change_revision_regressed; a write failure
//   output_exists / output_io_error; anything else validate_change_internal_error (the type and message on stderr).
internal static class ValidateChangeCommand
{
    public const string Verb = "validate-change";
    public const string Usage = "usage: validate-change before.json after.json output.json (output.json: a new file, never overwritten)";
    public const string UsageCode = "validate_change_usage";
    public const string ProjectInvalid = "validate_change_project_invalid";
    public const string ProjectMismatch = "validate_change_project_mismatch";
    public const string RevisionRegressed = "validate_change_revision_regressed";
    public const string InternalError = "validate_change_internal_error";

    sealed class Refusal(string code, string? detail = null) : Exception(code)
    {
        public string Code { get; } = code;
        public string? Detail { get; } = detail;
    }

    public static void Run(string[] args)
    {
        string line;
        try
        {
            var (text, findings) = Execute(args);
            line = text;
            if (findings > 0) Environment.ExitCode = 1;
        }
        catch (Refusal refusal) { line = Line(refusal.Code, refusal.Detail); Environment.ExitCode = 1; }
        catch (Exception error)
        {
            Console.Error.WriteLine(IntentPlan.InternalDiagnostic(Verb, error));
            line = Line(InternalError, null);
            Environment.ExitCode = 1;
        }
        Console.WriteLine(line);
    }

    static (string Line, int Findings) Execute(string[] args)
    {
        if (args.Length != 4) throw new Refusal(UsageCode, Usage);
        var output = args[3];
        if (GltfExportCommand.OutputProblem(output, [".json"], out _) is string badOutput) throw new Refusal(badOutput);
        var beforeText = Read(args[1], "before");
        var afterText = Read(args[2], "after");
        var before = ParseProject(beforeText, "before");
        var after = ParseProject(afterText, "after");
        Valid(before, "before");
        Valid(after, "after");
        if (before.Id != after.Id) throw new Refusal(ProjectMismatch);
        if (after.Revision < before.Revision) throw new Refusal(RevisionRegressed);

        var stamped = after with { Revision = before.Revision };
        var plan = Compiler.Diff(before, stamped);
        var local = LocalValidation.Validate(before, stamped, plan);
        var merged = LocalValidation.Merge(LocalValidation.ValidateAll(before), local);
        var document = JsonSerializer.Serialize(new
        {
            version = 1,
            before_sha256 = Compiler.Hash(before),
            after_sha256 = Compiler.Hash(after),
            total_elements = local.TotalElements,
            affected = local.Affected.Select(Id).ToArray(),
            revalidated = local.Revalidated.Select(Id).ToArray(),
            findings = merged.Select(issue => new { element = issue.Id is Guid id ? Id(id) : null, code = issue.Code, message = issue.Message }).ToArray(),
            local_findings = local.Findings.Length,
        });
        var bytes = new UTF8Encoding(false).GetBytes(document);
        var line = JsonSerializer.Serialize(new
        {
            status = merged.Length == 0 ? "ok" : "findings",
            output,
            sha256 = Convert.ToHexString(SHA256.HashData(bytes)),
            findings = merged.Length,
            revalidated = local.RevalidatedCount,
            total = local.TotalElements,
        });
        try { GltfExporter.WriteNew(bytes, output); }
        catch (GltfExportException error) { throw new Refusal(error.Code); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw new Refusal("output_io_error", error.GetType().Name); }
        return (line, merged.Length);
    }

    static string Id(Guid id) => id.ToString("D");

    static void Valid(Project project, string name)
    {
        var issues = Compiler.Validate(project);
        if (issues.Length == 0) return;
        var first = issues[0];
        throw new Refusal("invalid_ir", name + ": " + first.Code + (first.Id is Guid id ? " " + Id(id) : ""));
    }

    static string Read(string path, string name)
    {
        if (path.IndexOf('\0') >= 0) throw new Refusal("input_path_invalid", name);
        try { return BoundedInput.ReadText(path); }
        catch (InputRejectedException e) { throw new Refusal(e.Message, name); }
    }

    static Project ParseProject(string text, string name)
    {
        Project? project;
        try { project = JsonSerializer.Deserialize<Project>(text); }
        catch (JsonException) { throw new Refusal(ProjectInvalid, name); }
        // A lone surrogate escape is valid JSON but not text: a malformed Project, never a crash.
        catch (InvalidOperationException) { throw new Refusal(ProjectInvalid, name); }
        if (project?.Elements is null || project.Elements.Any(e => e is null || e.Kind is null || e.GeometryMetres is null || e.Dependencies is null))
            throw new Refusal(ProjectInvalid, name);
        return project;
    }

    static string Line(string code, string? detail) => detail is null
        ? JsonSerializer.Serialize(new { status = "failed", code })
        : JsonSerializer.Serialize(new { status = "failed", code, detail });
}
