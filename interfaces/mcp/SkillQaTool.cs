#nullable enable
using System.Text.Json;
using Bim.Cli;

namespace Bim.Mcp;

// P5-83: the read-only MCP tool skill_qa, the MCP face of the P5-81 CLI verb `skill-qa project.json [--skills
// skills-directory] [--pack id]...` without the P5-82 --bcf options (the tool never writes a file). It has no reader,
// loader, resolver, validator or serializer call of its own: it turns its arguments into the verb's argument list
// (project_path → the project argument, skills_path → --skills, each pack array entry → one --pack) and runs the verb's
// shared read-only handler SkillQaReport.Query, compiled into this server from the CLI source (Bim.Mcp.csproj links
// interfaces/cli/SkillQaReport.cs and not SkillQaCommand.cs, whose --bcf path holds the BCF writer and the Bim.Gltf output
// rule). A relative project_path or skills_path resolves against the server's working directory, and without skills_path
// the skills directory is the verb's package-first default from the server's binary directory, as on the CLI.
// Success and every typed refusal: the text is the CLI stdout line without its newline, byte for byte (the envelope's
// Line), isError exactly when the CLI exits 1: a report that did not pass (an error-severity finding or an error-severity
// check that cannot be evaluated) is isError with its succeeded line, as the CLI exits 1 on it; input_*,
// skill_qa_project_invalid, skill_qa_repository_not_found, the loader's SkillException envelope, skill_qa_pack_unknown,
// skill_qa_pack_not_qa, skill_qa_no_packs, skill_qa_unresolved, skill_qa_internal_error (its IntentPlan diagnostic on the
// server's stderr, as on the CLI, written guarded: a Console.Error that throws is ignored).
// Usage-equivalent arguments are JSON-RPC -32602, never a tool result: whatever the verb's own parser refuses as
// skill_qa_usage (a blank, NUL-holding or "--"-prefixed value, the same pack twice) is "invalid_params: skill_qa_usage: " +
// Usage, the tool's own usage text in its argument names (P5-84; before, the CLI usage text, which names --bcf and
// --bcf-timestamp that the tool does not take); an empty pack array ("pack, when given, lists at least one pack id"), a pack
// entry that is not a string and a string that is not valid text (a lone surrogate escape, which no CLI argument can carry)
// are -32602 with that prefix too. The CLI usage line and exit code are unchanged. Null, wrongly typed,
// missing, unknown (bcf included) and repeated arguments are -32602 from McpServer.CallTool before this tool runs.
internal static class SkillQaTool
{
    public const string Name = "skill_qa";
    public const string ProjectParameter = "project_path";
    public const string SkillsParameter = "skills_path";
    public const string PackParameter = "pack";
    public const string UsagePrefix = "invalid_params: skill_qa_usage: ";
    public const string Usage = "usage: skill_qa {project_path, skills_path?, pack?}: project_path and skills_path are paths, pack a non-empty array of distinct pack ids; every value is non-blank text without NUL that does not start with --";

    // P5-86: a test-only fault seam, null in production and assigned only under tests/. When set it is given the verb's
    // argument list and what it returns is what SkillQaReport.Query receives, so a test can hand the shared handler an
    // argument list it fails on (a null list) and reach the handler's own catch-all, skill_qa_internal_error, through this
    // tool. Unset, the handler receives the argument list itself and every result is unchanged.
    internal static Func<string[], string[]>? QueryArgumentsProbe { get; set; }

    // McpServer's handler: the arguments (checked present and typed by CallTool) to the verb's shared handler.
    public static (string Text, bool IsError) Execute(JsonElement arguments)
    {
        var args = new List<string> { SkillQaReport.Verb, Text(arguments.GetProperty(ProjectParameter), ProjectParameter) };
        if (arguments.TryGetProperty(SkillsParameter, out var skills)) { args.Add("--skills"); args.Add(Text(skills, SkillsParameter)); }
        if (skills.ValueKind == JsonValueKind.String) { try { _ = Path.GetFullPath(args[3]); } catch (FileNotFoundException) { return ("{\"status\":\"failed\",\"code\":\"skill_qa_path_invalid\",\"detail\":\"skills_path\"}", true); } catch (Exception) { } } // P5-87 MUTATION, reverted
        if (arguments.TryGetProperty(PackParameter, out var packs))
        {
            if (packs.GetArrayLength() == 0) throw new McpInvalidParamsException(UsagePrefix + "pack, when given, lists at least one pack id");
            foreach (var pack in packs.EnumerateArray())
            {
                if (pack.ValueKind != JsonValueKind.String) throw new McpInvalidParamsException(UsagePrefix + "every pack entry is a string");
                args.Add("--pack");
                args.Add(Text(pack, PackParameter));
            }
        }
        string[] query = [.. args];
        var envelope = SkillQaReport.Query(QueryArgumentsProbe is { } probe ? probe(query) : query, out var usage);
        if (usage is not null) throw new McpInvalidParamsException(UsagePrefix + Usage);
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
