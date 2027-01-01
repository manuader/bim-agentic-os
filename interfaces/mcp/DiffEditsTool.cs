#nullable enable
using System.Text.Json;
using Bim.Cli;

namespace Bim.Mcp;

// P1-92: the read-only MCP tool diff_edits, the MCP face of the P3-07/P3-96 CLI verb `diff-edits --project project.json
// --edits edits.json [--max-affected n]` (interfaces/cli/DiffEditsCommand.cs). It has no reader, parser, diff or
// serializer call of its own: it turns its arguments into the verb's argument list (project_path → --project, edits_path
// → --edits, max_affected → --max-affected with the number's JSON text) and runs the verb's own code,
// DiffEditsCommand.Envelope (the envelope DiffEditsCommand.Run prints), compiled into this server from the CLI sources
// (Bim.Mcp.csproj links DiffEditsCommand.cs with its EditsInput.cs, IntentPlan.cs and BoundedInput.cs), so the plan is
// IncrementalDiff.Diff(project, edits, maxAffected).Plan exactly as the CLI builds it.
//   project_path  a Project JSON file, read like the CLI reads --project.
//   edits_path    a JSON array of ElementEdit, read like the CLI reads --edits.
//   max_affected  optional integer (P3-96): the dirty-closure bound; within it the text is the plan without the bound,
//                 beyond it the library's edit_bound_exceeded (isError). Absent, the CLI default (no bound) applies.
// The text is the CLI stdout line without its newline, byte for byte (the envelope's Line): the ExecutionPlan JSON on
// success, or the CLI's typed refusal {"status":"failed","code":c} (input_*, diff_edits_project_invalid,
// diff_edits_edits_invalid, the library's edit_invalid, edit_unknown_id, edit_duplicate_id, edit_create_exists,
// edit_bound_exceeded, invalid_ir, diff_edits_internal_error with its IntentPlan diagnostic on the server's stderr, as on
// the CLI, written guarded: a Console.Error that throws is ignored). isError is true exactly when the CLI would exit 1. A
// flag-shaped path ("--...") is the CLI's diff_edits_usage line, as on the CLI (the DiffIntentTool rule).
// Usage of max_affected is JSON-RPC -32602, never a tool result (the GraphQueryTool / SkillQaTool rule), with the message
// "invalid_params: diff_edits_usage: " + DiffEditsCommand.Usage (the CLI usage text): a value that is not a JSON number
// (string, boolean, null, array, object) is refused before anything else; a number is handed to the verb as its JSON text
// (GetRawText), so exactly what the CLI's --max-affected grammar refuses (a negative, fractional, exponent or
// int32-overflowing number) comes back as diff_edits_usage, which (no path being flag-shaped) can only be the bound and
// is answered -32602. The listed schema says integer, minimum 0, maximum 2147483647; McpServer lists this parameter with
// the internal type "any" so that CallTool's generic type check leaves the refusal to this tool.
// MCP-only refusal, checked after the max_affected type and before the verb runs (project_path first, then edits_path): a
// path that is blank, contains NUL, is longer than MaxPathChars, is rejected by Path.GetFullPath or is not valid text (a
// lone surrogate) is {"status":"failed","code":"diff_edits_path_invalid","detail":"project"|"edits"} (the
// diff_intent_path_invalid rule of DiffIntentTool.cs). Missing, unknown and repeated arguments and non-string paths are
// -32602 from McpServer.CallTool before this tool runs.
// Read-only: the verb reads both files through BoundedInput and never writes, commits or opens a store; there is no
// apply_edits tool. No Console.Out capture, lock or exit-code access (the P3-15 envelope seam): concurrent calls cannot
// see each other's output.
internal static class DiffEditsTool
{
    public const string Name = "diff_edits";
    public const string ProjectParameter = "project_path";
    public const string EditsParameter = "edits_path";
    public const string MaxAffectedParameter = "max_affected";
    public const string PathInvalid = "diff_edits_path_invalid";
    public const string UsagePrefix = "invalid_params: " + DiffEditsCommand.UsageCode + ": ";
    public const int MaxPathChars = 4096;

    // McpServer's handler: the two string paths (checked present and typed by CallTool) and the optional bound.
    public static (string Text, bool IsError) Execute(JsonElement arguments)
    {
        string? bound = null;
        if (arguments.TryGetProperty(MaxAffectedParameter, out var value))
        {
            if (value.ValueKind != JsonValueKind.Number) throw new McpInvalidParamsException(UsagePrefix + DiffEditsCommand.Usage);
            bound = value.GetRawText();
            if (bound.Contains('E', StringComparison.Ordinal) || bound.Contains('+', StringComparison.Ordinal))
                bound = ((long)double.Parse(bound, System.Globalization.CultureInfo.InvariantCulture)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        var projectPath = Text(arguments.GetProperty(ProjectParameter)) ?? "";
        var editsPath = Text(arguments.GetProperty(EditsParameter)) ?? "";
        if (PathProblem(projectPath)) return (Failure(PathInvalid, "project"), true);
        if (PathProblem(editsPath)) return (Failure(PathInvalid, "edits"), true);
        List<string> args = [DiffEditsCommand.Verb, "--project", projectPath, "--edits", editsPath];
        if (bound is not null) { args.Add("--max-affected"); args.Add(bound); }
        var envelope = DiffEditsCommand.Envelope([.. args]);
        if (bound is not null && envelope.Line == IntentPlan.Failed(DiffEditsCommand.UsageCode).Line && !FlagShaped(projectPath) && !FlagShaped(editsPath))
            throw new McpInvalidParamsException(UsagePrefix + DiffEditsCommand.Usage);
        if (envelope.Diagnostic is { } detail)
        {
            try { Console.Error.WriteLine(detail); }
            catch (Exception) { }
        }
        return (envelope.Line, !envelope.Succeeded);
    }

    static bool FlagShaped(string value) => value.StartsWith("--", StringComparison.Ordinal);

    static bool PathProblem(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.IndexOf('\0') >= 0 || path.Length > MaxPathChars || !IsText(path)) return true;
        try { Path.GetFullPath(path); }
        // The DiffIntentTool rule (P10-29, P10-41): a relative path under a deleted or unsearchable working directory makes
        // GetFullPath throw on Linux/macOS; refused like any other unusable path.
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException or FileNotFoundException or UnauthorizedAccessException) { return true; }
        return false;
    }

    static string Failure(string code, string detail)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("status", "failed");
            writer.WriteString("code", code);
            writer.WriteString("detail", detail);
            writer.WriteEndObject();
        }
        return System.Text.Encoding.UTF8.GetString(buffer.ToArray());
    }

    // A string argument, or null when it cannot be decoded (a lone surrogate escape), so PathProblem refuses it.
    static string? Text(JsonElement element)
    {
        try { return element.GetString(); }
        catch (InvalidOperationException) { return null; }
    }

    static bool IsText(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) i++;
            else if (char.IsSurrogate(text[i])) return false;
        }
        return true;
    }
}
