#nullable enable
using System.Text.Json;
using Bim.Cli;

namespace Bim.Mcp;

// P2-86: the read-only MCP tool graph_query, the MCP face of the P2-85 CLI verb `graph-query project.json --id guid
// [--direction prerequisites|dependents|both] [--kind depends_on|on_level|hosted_by|bounds]... [--closure]`
// (interfaces/cli/GraphQueryCommand.cs). It has no reader, parser, graph or serializer call of its own: it turns its
// arguments into the verb's argument list (project_path → the project argument, id → --id, direction → --direction, each
// kind array entry → one --kind, closure true → --closure; false or absent adds nothing) and runs the verb's shared
// handler GraphQueryCommand.Query, compiled into this server from the CLI source (Bim.Mcp.csproj links
// GraphQueryCommand.cs; the verb is read-only, so no writer code comes with it). A relative project_path resolves against
// the server's working directory, as on the CLI.
// P1-91: the optional string path → --path (P2-87, the shortest path from id to path), appended after --closure; the
// verb's parser then refuses closure true with a path ("conflicting options: --closure and --path"), a malformed,
// non-hyphenated, blank or "--"-prefixed path as graph_query_usage (so -32602 with that detail, below), and an unknown
// path id as graph_query_id_unknown (a tool result, isError). Without path the argument list, so every byte, is P2-86's.
// Success and every typed refusal: the text is the CLI stdout line without its newline, byte for byte (the envelope's
// Line), isError exactly when the CLI exits 1: input_* (a NUL path is input_path_invalid), graph_query_project_invalid,
// duplicate_id, missing_dependency, graph_query_id_unknown (detail the id), graph_query_internal_error (its IntentPlan
// diagnostic on the server's stderr, as on the CLI, written guarded: a Console.Error that throws is ignored).
// Usage-equivalent arguments are JSON-RPC -32602, never a tool result: whatever the verb's own parser refuses as
// graph_query_usage (a malformed or non-hyphenated guid, a bad direction or kind, a kind given twice, a blank or
// "--"-prefixed value) is "invalid_params: graph_query_usage: " + the CLI's detail for the same argument list; an empty
// kind array, a kind entry that is not a string and a string that is not valid text (a lone surrogate escape, which no
// CLI argument can carry) are -32602 with that prefix too. Null, wrongly typed, missing, unknown and (P10-31) repeated
// arguments are -32602 from McpServer.CallTool before this tool runs.
internal static class GraphQueryTool
{
    public const string Name = "graph_query";
    public const string ProjectParameter = "project_path";
    public const string IdParameter = "id";
    public const string DirectionParameter = "direction";
    public const string KindParameter = "kind";
    public const string ClosureParameter = "closure";
    public const string PathParameter = "path";
    public const string UsagePrefix = "invalid_params: graph_query_usage: ";

    // McpServer's handler: the arguments (checked present and typed by CallTool) to the verb's shared handler.
    public static (string Text, bool IsError) Execute(JsonElement arguments)
    {
        var args = new List<string> { GraphQueryCommand.Verb, Text(arguments.GetProperty(ProjectParameter), ProjectParameter), "--id", Text(arguments.GetProperty(IdParameter), IdParameter) };
        if (arguments.TryGetProperty(DirectionParameter, out var direction)) { args.Add("--direction"); args.Add(Text(direction, DirectionParameter)); }
        if (arguments.TryGetProperty(KindParameter, out var kinds))
        {
            if (kinds.GetArrayLength() == 0) throw new McpInvalidParamsException(UsagePrefix + "kind, when given, lists at least one kind");
            foreach (var kind in kinds.EnumerateArray())
            {
                if (kind.ValueKind != JsonValueKind.String) throw new McpInvalidParamsException(UsagePrefix + "every kind entry is a string");
                args.Add("--kind");
                args.Add(Text(kind, KindParameter));
            }
        }
        if (arguments.TryGetProperty(ClosureParameter, out var closure) && closure.GetBoolean()) args.Add("--closure");
        if (arguments.TryGetProperty(PathParameter, out var target)) { args.Add("--path"); args.Add(Text(target, PathParameter)); }
        var envelope = GraphQueryCommand.Query([.. args], out var usage);
        if (usage is not null) throw new McpInvalidParamsException(UsagePrefix + usage);
        if (envelope.Diagnostic is { } detail)
        {
            try { Console.Error.WriteLine(detail); }
            catch (Exception) { }
        }
        return (envelope.Line, !envelope.Succeeded);
    }

    // A string argument as valid UTF-16 text, else -32602.
    static string Text(JsonElement element, string parameter)
    {
        string? text;
        try { text = element.GetString(); }
        catch (InvalidOperationException) { text = null; }
        if (text is null || !IsText(text)) throw new McpInvalidParamsException(UsagePrefix + parameter + " is not valid text");
        return text;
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
