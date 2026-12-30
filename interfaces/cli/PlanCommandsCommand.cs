#nullable enable
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Bim.Core;
using Bim.Gltf;

namespace Bim.Cli;

// P3-94 `plan-commands --project compiled.json --bindings bindings.json --output plan.json`: the P3-02 compiler -> command
// bridge (core/Bim.Core/PlanToCommands.cs) reachable from the CLI. It reads a compiled BIM-IR Project and the target
// document bindings, runs PlanToCommands.Translate(Project, RevitBindings) (every element a create) and writes the command
// plan to one new file. It never contacts a pipe or the native host and never runs a step.
//   --project   a Project JSON file (default System.Text.Json options, like diff/validate), read through
//               BoundedInput.ReadText; not JSON, not a Project, null elements, or an element with a null kind, geometry
//               or dependencies is plan_commands_project_invalid.
//   --bindings  the doc-update bindings file format: {"document":{"path","unique_id"},"levels":{<level id D>:<name or
//               UniqueId>},"wall_types":[{"thickness_metres","type"}]|null,"door_symbol":s|null,"window_symbol":s|null};
//               members strict, duplicate keys refused, a repeated exact thickness refused; otherwise
//               plan_commands_bindings_invalid; over 100000 levels or wall types plan_commands_input_bound_exceeded.
//   --output    a new .json file: the shared OutputProblem rule (never overwritten, never a link, the parent must exist).
// Each flag exactly once, any order, each value non-empty and not "--"-prefixed.
// Output bytes: UTF-8 (no BOM) of RevitCommandPlan.ToJson(), byte-identical for the same inputs. Unsupported elements
// (PlanToCommandsCodes: level_unbound, symbol_unbound, ...) are entries of the plan, not refusals.
// Success, exit 0, one line {"status":"succeeded","output","steps","preconditions","unsupported","bytes","sha256"}
// (sha256 upper-case hex of the written bytes).
// Refusals, exit 1, one line {"status":"failed","code"[,"detail"]}, nothing written, first failure only, in this order:
//   plan_commands_usage (detail: what is wrong); the output codes (output_path_invalid, output_extension_unsupported,
//   output_link_rejected, output_directory_not_found, output_exists); the input codes of the project then the bindings
//   read (input_*, detail "project"/"bindings"); plan_commands_project_invalid; plan_commands_bindings_invalid /
//   plan_commands_input_bound_exceeded; the translation refusals: a RevitCommandException code (document_path_invalid,
//   document_identity_invalid; detail its field), invalid_ir / revision_conflict (Compiler.Diff),
//   wall_type_binding_duplicate, plan_duplicate_element; a write failure output_exists / output_io_error; anything else
//   plan_commands_internal_error (the type and message on stderr).
internal static class PlanCommandsCommand
{
    public const string Verb = "plan-commands";
    public const string Usage = "usage: plan-commands --project compiled.json --bindings bindings.json --output plan.json (--output: a new file, never overwritten)";
    public const string UsageCode = "plan_commands_usage";
    public const string ProjectInvalid = "plan_commands_project_invalid";
    public const string BindingsInvalid = "plan_commands_bindings_invalid";
    public const string BoundExceeded = "plan_commands_input_bound_exceeded";
    public const string InternalError = "plan_commands_internal_error";
    public const int MaxEntries = 100_000;

    static readonly string[] Flags = { "--project", "--bindings", "--output" };
    static readonly string[] LibraryCodes = { "invalid_ir", "revision_conflict", "wall_type_binding_duplicate", "plan_duplicate_element" };

    sealed class Refusal(string code, string? detail = null) : Exception(code)
    {
        public string Code { get; } = code;
        public string? Detail { get; } = detail;
    }

    public static void Run(string[] args)
    {
        string line;
        try { line = Execute(args); }
        catch (Refusal refusal) { line = Line(refusal.Code, refusal.Detail); Environment.ExitCode = 1; }
        catch (Exception error)
        {
            Console.Error.WriteLine(IntentPlan.InternalDiagnostic(Verb, error));
            line = Line(InternalError, null);
            Environment.ExitCode = 1;
        }
        Console.WriteLine(line);
    }

    static string Execute(string[] args)
    {
        var values = Parse(args);
        var output = values["--output"];
        if (GltfExportCommand.OutputProblem(output, [".json"], out _) is string badOutput) throw new Refusal(badOutput);
        var projectText = Read(values["--project"], "project");
        var bindingsText = Read(values["--bindings"], "bindings");
        var project = ParseProject(projectText);
        var bindings = Textual(() => ParseBindings(bindingsText));
        var plan = Translate(project, bindings);

        var bytes = new UTF8Encoding(false).GetBytes(plan.ToJson());
        var line = JsonSerializer.Serialize(new
        {
            status = "succeeded",
            output,
            steps = plan.Steps.Count,
            preconditions = plan.Preconditions.Count,
            unsupported = plan.Unsupported.Count,
            bytes = bytes.LongLength,
            sha256 = Convert.ToHexString(SHA256.HashData(bytes)),
        });
        try { GltfExporter.WriteNew(bytes, output); }
        catch (GltfExportException error) { throw new Refusal(error.Code); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw new Refusal("output_io_error", error.GetType().Name); }
        return line;
    }

    static RevitCommandPlan Translate(Project project, RevitBindings bindings)
    {
        try { return PlanToCommands.Translate(project, bindings); }
        catch (RevitCommandException error) { throw new Refusal(error.Code, error.Field); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException && error is not ArgumentNullException
            && LibraryCodes.Contains(error.Message, StringComparer.Ordinal))
        {
            throw new Refusal(error.Message);
        }
    }

    static Dictionary<string, string> Parse(string[] args)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 1; i < args.Length; i++)
        {
            var option = args[i];
            if (!Flags.Contains(option, StringComparer.Ordinal))
                throw new Refusal(UsageCode, option.StartsWith("--", StringComparison.Ordinal) ? "unknown option: " + option : "unexpected argument: " + option);
            if (values.ContainsKey(option)) throw new Refusal(UsageCode, "duplicate option: " + option);
            if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal)) throw new Refusal(UsageCode, "missing value: " + option);
            var value = args[++i];
            if (value.Trim().Length == 0) throw new Refusal(UsageCode, "blank value: " + option);
            values[option] = value;
        }
        foreach (var flag in Flags) if (!values.ContainsKey(flag)) throw new Refusal(UsageCode, "missing option: " + flag);
        return values;
    }

    static string Read(string path, string name)
    {
        if (path.IndexOf('\0') >= 0) throw new Refusal("input_path_invalid", name);
        try { return BoundedInput.ReadText(path); }
        catch (InputRejectedException e) { throw new Refusal(e.Message, name); }
    }

    static Project ParseProject(string text)
    {
        Project? project;
        try { project = JsonSerializer.Deserialize<Project>(text); }
        catch (JsonException) { throw new Refusal(ProjectInvalid); }
        // A lone surrogate escape is valid JSON but not text: a malformed Project, never a crash.
        catch (InvalidOperationException) { throw new Refusal(ProjectInvalid); }
        if (project?.Elements is null || project.Elements.Any(e => e is null || e.Kind is null || e.GeometryMetres is null || e.Dependencies is null))
            throw new Refusal(ProjectInvalid);
        return project;
    }

    // The doc-update bindings format (interfaces/cli/DocUpdateDryPlan.cs ParseBindingsJson), with this verb's codes.
    static RevitBindings ParseBindings(string text)
    {
        JsonDocument document;
        try { document = JsonDocument.Parse(text); }
        catch (JsonException) { throw new Refusal(BindingsInvalid); }
        using (document)
        {
            var root = document.RootElement;
            if (HasDuplicateKey(root)) throw new Refusal(BindingsInvalid);
            Members(root, "document", "levels", "wall_types", "door_symbol", "window_symbol");
            if (!root.TryGetProperty("document", out var documentElement) || documentElement.ValueKind != JsonValueKind.Object) throw new Refusal(BindingsInvalid);
            Members(documentElement, "path", "unique_id");
            var revitDocument = new RevitDocumentRef(Text(documentElement, "path"), Text(documentElement, "unique_id"));

            var levels = new Dictionary<Guid, string>();
            if (!root.TryGetProperty("levels", out var levelsElement) || levelsElement.ValueKind != JsonValueKind.Object) throw new Refusal(BindingsInvalid);
            foreach (var level in levelsElement.EnumerateObject())
            {
                if (!Guid.TryParseExact(level.Name, "D", out var id) || level.Value.ValueKind != JsonValueKind.String || !levels.TryAdd(id, level.Value.GetString()!))
                    throw new Refusal(BindingsInvalid);
                if (levels.Count > MaxEntries) throw new Refusal(BoundExceeded, "bindings");
            }

            var wallTypes = new List<RevitWallTypeBinding>();
            var thicknesses = new HashSet<double>();
            if (root.TryGetProperty("wall_types", out var typesElement) && typesElement.ValueKind != JsonValueKind.Null)
            {
                if (typesElement.ValueKind != JsonValueKind.Array) throw new Refusal(BindingsInvalid);
                foreach (var type in typesElement.EnumerateArray())
                {
                    Members(type, "thickness_metres", "type");
                    if (!type.TryGetProperty("thickness_metres", out var thickness) || thickness.ValueKind != JsonValueKind.Number || !thickness.TryGetDouble(out var metres) || !double.IsFinite(metres))
                        throw new Refusal(BindingsInvalid);
                    if (!thicknesses.Add(metres)) throw new Refusal(BindingsInvalid);
                    wallTypes.Add(new RevitWallTypeBinding(metres, Text(type, "type")));
                    if (wallTypes.Count > MaxEntries) throw new Refusal(BoundExceeded, "bindings");
                }
            }
            return new RevitBindings(revitDocument, levels, wallTypes, OptionalText(root, "door_symbol"), OptionalText(root, "window_symbol"));
        }
    }

    // A lone surrogate escape in a name or string value makes GetString/Name throw InvalidOperationException: malformed.
    static T Textual<T>(Func<T> parse)
    {
        try { return parse(); }
        catch (InvalidOperationException) { throw new Refusal(BindingsInvalid); }
    }

    static void Members(JsonElement element, params string[] allowed)
    {
        if (element.ValueKind != JsonValueKind.Object) throw new Refusal(BindingsInvalid);
        foreach (var property in element.EnumerateObject())
            if (!allowed.Contains(property.Name, StringComparer.Ordinal)) throw new Refusal(BindingsInvalid);
    }

    static string Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : throw new Refusal(BindingsInvalid);

    static string? OptionalText(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        return value.ValueKind == JsonValueKind.String ? value.GetString() : throw new Refusal(BindingsInvalid);
    }

    static bool HasDuplicateKey(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var property in element.EnumerateObject())
                    if (!names.Add(property.Name) || HasDuplicateKey(property.Value)) return true;
                return false;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray()) if (HasDuplicateKey(item)) return true;
                return false;
            default:
                return false;
        }
    }

    static string Line(string code, string? detail) => detail is null
        ? JsonSerializer.Serialize(new { status = "failed", code })
        : JsonSerializer.Serialize(new { status = "failed", code, detail });
}
