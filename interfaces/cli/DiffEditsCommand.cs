#nullable enable
using System.Globalization;
using System.Text.Json;
using Bim.Core;

namespace Bim.Cli;

// P3-07 `diff-edits --project project.json --edits edits.json [--max-affected n]` over the P3-05 incremental diff
// (core/Bim.Core/IncrementalDiff.cs). Read-only: it prints the ExecutionPlan of the project with the edit set applied
// and never writes the project, the edits or anything else (callers commit through `commit-intent` themselves).
//   project.json  a Project, read with the same deserializer and options as the `diff` verb (default System.Text.Json),
//                 plus refusals of null elements, geometry or dependencies, so the printed plan is byte-identical to
//                 `diff project.json applied.json` and to JsonSerializer.Serialize(IncrementalDiff.Diff(project, edits).Plan).
//   edits.json    a JSON array of ElementEdit {"Action":"create"|"update"|"delete","Id":guid,"Element":Element|null}
//                 (the record's default serialization); unknown members and duplicate keys are refused in every object,
//                 including the nested Element and Provenance (interfaces/cli/EditsInput.cs, shared with apply-edits).
//   --max-affected n  optional (P3-96), at most once, in any position: n is decimal ASCII digits only (no sign, space,
//                 separator or exponent; invariant culture), within int32, passed to IncrementalDiff.Diff as maxAffected; a
//                 dirty closure larger than n is the library's edit_bound_exceeded (IntentPlan.Failed, exit 1), one within
//                 n prints the plan bytes printed without the flag. Absent, the library default int.MaxValue is passed, so
//                 the output is byte-identical to P3-07. A missing, malformed or overflowing value or a repeated flag is
//                 diff_edits_usage (so the library's n < 0 edit_invalid is unreachable from the CLI).
// Bounded input: both files go through BoundedInput.ReadText (8 MiB cap, regular files only, links refused; its input_*
// codes); at most IncrementalDiff.MaxEdits edits (edit_bound_exceeded, the library's check).
// Success: stdout is the plan JSON, exit 0. Every refusal prints {"status":"failed","code":<code>} and exits 1 (the CLI
// convention): diff_edits_usage, input_*, diff_edits_project_invalid (not a Project or null elements, geometry or
// dependencies), diff_edits_edits_invalid (not an array of edits), the library's edit_invalid, edit_unknown_id,
// edit_duplicate_id, edit_create_exists, edit_bound_exceeded and invalid_ir, and diff_edits_internal_error.
// Precedence: usage, then both files are read (project first), then the project is parsed, then the edits, then the
// library runs; the first failure is the only one reported.
// diff_edits_internal_error is a defect: its exception type and message go to stderr (IntentPlan.Internal, P3-18), stdout
// keeps the envelope. No
// input reaches it on purpose: every shape the library dereferences is refused above, and the library's remaining
// throws (hash_layout) are layout invariants of the default serializer, so no test triggers it.
// Output (P1-92, the P3-15 seam): Envelope returns the stdout line and exit status (IntentEnvelope) instead of printing;
// Run prints it (IntentEnvelope.Print), the bytes and exit codes Run printed before. The MCP diff_edits tool
// (interfaces/mcp/DiffEditsTool.cs) returns Envelope's line without touching Console or Environment.ExitCode.
internal static class DiffEditsCommand
{
    public const string Verb = "diff-edits";
    public const string Usage = "usage: diff-edits --project project.json --edits edits.json [--max-affected n]";
    public const string UsageCode = "diff_edits_usage";
    public const string ProjectInvalid = "diff_edits_project_invalid";
    public const string EditsInvalid = "diff_edits_edits_invalid";
    public const string InternalError = "diff_edits_internal_error";
    // The CLI verb: prints the envelope Envelope returns (IntentEnvelope.Print: the line, exit 1 on a refusal).
    public static void Run(string[] args) => Envelope(args).Print();

    // P1-92: the verb's whole path as one envelope (args[0] is the verb), returned instead of printed, so the MCP
    // diff_edits tool uses it directly; it writes nothing to Console and leaves Environment.ExitCode.
    public static IntentEnvelope Envelope(string[] args)
    {
        if (!TryParse(args, out var projectPath, out var editsPath, out var maxAffected)) return IntentPlan.Failed(UsageCode);
        string projectText, editsText;
        try
        {
            projectText = BoundedInput.ReadText(projectPath);
            editsText = BoundedInput.ReadText(editsPath);
        }
        catch (InputRejectedException error) { return IntentPlan.Failed(error.Message); }
        if (ParseProject(projectText) is not { } project) return IntentPlan.Failed(ProjectInvalid);
        if (EditsInput.Parse(editsText) is not { } edits) return IntentPlan.Failed(EditsInvalid);
        return Plan(() => IncrementalDiff.Diff(project, edits, maxAffected).Plan);
    }

    // P3-18: the library call's outcome as one envelope: the plan JSON (exit 0), a library code or invalid_ir as
    // IntentPlan.Failed, and anything else, a defect never passed off as a code, as IntentPlan.Internal("diff-edits", e):
    // {"status":"failed","code":"diff_edits_internal_error"} with the "diff-edits internal error: <type>: <message>"
    // stderr detail, the bytes the hand-written catch printed before. Writes nothing itself; the diff is a parameter so
    // a test can force each branch.
    internal static IntentEnvelope Plan(Func<ExecutionPlan> diff)
    {
        ExecutionPlan plan;
        try { plan = diff(); }
        catch (ArgumentException error) when (EditsInput.LibraryCodes.Contains(error.Message, StringComparer.Ordinal)) { return IntentPlan.Failed(error.Message); }
        catch (InvalidOperationException error) when (error.Message == "invalid_ir") { return IntentPlan.Failed("invalid_ir"); }
        catch (Exception error) { return IntentPlan.Internal("diff-edits", error); }
        return new IntentEnvelope(JsonSerializer.Serialize(plan), 0);
    }

    // Exactly --project <p> and --edits <e>, plus optionally --max-affected <n>, each once with a non-empty value that is
    // not flag-shaped ("--..."), in any order; nothing else. n is decimal digits only, within int; absent, int.MaxValue.
    static bool TryParse(string[] args, out string projectPath, out string editsPath, out int maxAffected)
    {
        projectPath = ""; editsPath = ""; maxAffected = int.MaxValue;
        if (args.Length != 5 && args.Length != 7) return false;
        string? project = null, edits = null, bound = null;
        for (var i = 1; i < args.Length; i += 2)
        {
            var value = args[i + 1];
            if (value.Length == 0 || value.StartsWith("--", StringComparison.Ordinal)) return false;
            if (args[i] == "--project" && project is null) project = value;
            else if (args[i] == "--edits" && edits is null) edits = value;
            else if (args[i] == "--max-affected" && bound is null) bound = value;
            else return false;
        }
        if (project is null || edits is null) return false;
        if (bound is not null && !int.TryParse(bound, NumberStyles.None, CultureInfo.InvariantCulture, out maxAffected)) return false;
        projectPath = project; editsPath = edits;
        return true;
    }

    static Project? ParseProject(string text)
    {
        Project? project;
        try { project = JsonSerializer.Deserialize<Project>(text); }
        catch (JsonException) { return null; }
        // A lone surrogate escape ("\ud800") is valid JSON but not text; if reading it throws InvalidOperationException, the same refusal.
        catch (InvalidOperationException) { return null; }
        // Compiler.Validate and the index dereference these; a null one is a malformed project, not a crash.
        if (project?.Elements is null || project.Elements.Any(e => e is null || e.GeometryMetres is null || e.Dependencies is null)) return null;
        return project;
    }

    // P3-17: the refusal envelope {"status":"failed","code":c}, exit 1, has one copy, IntentPlan.Failed; printed by
    // IntentEnvelope.Print, the bytes this verb printed before. P1-92: Envelope returns IntentPlan.Failed directly; Fail
    // stays the printing form of that one envelope (pinned by tests/cli/ApplyIntentEnvelopeTests.cs).
    static void Fail(string code) => IntentPlan.Failed(code).Print();
}
