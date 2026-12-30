#nullable enable
using System.Text.Json;
using Bim.Core;

namespace Bim.Cli;

// P2-85 `graph-query project.json --id guid [--direction prerequisites|dependents|both] [--kind k]... [--closure]`: the
// P2-02 semantic graph (core/Bim.Core/Graph.cs, SemanticGraph.Build) of one Project file, queried around one element.
// Read-only: no store, no pipe, nothing written; the project file is only read.
//   project.json  the first argument, read through BoundedInput.ReadText (its input_* codes unchanged; an empty path or
//                 one holding NUL is input_path_invalid), deserialized with the default System.Text.Json options like
//                 the `diff`/`validate` verbs; not JSON, not a Project, null elements, an element with a null kind or
//                 null dependencies is graph_query_project_invalid; SemanticGraph.Build's duplicate_id and
//                 missing_dependency (the Compiler.Validate codes) are printed as {"status":"failed","code":c}.
//   --id          required, once: a GUID in the hyphenated "D" form (any hex case), printed lower-case.
//   --direction   optional, once: prerequisites (edges Dependent -> Prerequisite, what the element needs), dependents
//                 (what needs it) or both (default).
//   --kind        optional, repeatable, each value once: depends_on, on_level, hosted_by, bounds; default every kind.
//   --closure     optional flag, once: the transitive closure (SemanticGraph.Closure over the chosen kinds, the seed
//                 excluded) instead of the direct neighbours; no "edges" member then.
// Success, exit 0, one line:
//   {"status":"succeeded","id","kind":<element kind>,"direction","edge_kinds":[ordinal],"closure":bool,
//    "nodes":[{"id","kind"}...]} plus, without --closure, "edges":[{"dependent","prerequisite","kind"}...].
// nodes are ordinal by id (lower-case "D" text, which is also Guid order), without repeats; edges are the element's own
// edges of the chosen direction and kinds, ordinal by dependent then prerequisite. Culture-invariant, byte-identical.
// Refusals, exit 1, one line {"status":"failed","code"[,"detail"]}, first failure only, in this precedence:
//   graph_query_usage (detail: what is wrong) for a missing or flag-shaped project argument, an unknown option or
//   positional, a missing, blank or "--"-prefixed value, a repeated --id/--direction/--closure or kind value, a bad
//   direction or kind, a malformed guid, no --id; then the input codes; then graph_query_project_invalid,
//   duplicate_id, missing_dependency; then graph_query_id_unknown (detail: the id); anything else is
//   graph_query_internal_error (IntentPlan.Internal, the type and message on stderr).
internal static class GraphQueryCommand
{
    public const string Verb = "graph-query";
    public const string Usage = "usage: graph-query project.json --id guid [--direction prerequisites|dependents|both] "
        + "[--kind depends_on|on_level|hosted_by|bounds]... [--closure]";
    public const string UsageCode = "graph_query_usage";
    public const string ProjectInvalid = "graph_query_project_invalid";
    public const string IdUnknown = "graph_query_id_unknown";
    const string InputPathInvalid = "input_path_invalid";

    static readonly (string Name, GraphDirection Value)[] Directions =
        [("prerequisites", GraphDirection.Prerequisites), ("dependents", GraphDirection.Dependents), ("both", GraphDirection.Both)];
    static readonly (string Name, GraphEdgeKind Value)[] Kinds =
        [("bounds", GraphEdgeKind.Bounds), ("depends_on", GraphEdgeKind.DependsOn), ("hosted_by", GraphEdgeKind.HostedBy), ("on_level", GraphEdgeKind.OnLevel)];

    sealed record ParsedQuery(string Project, Guid Id, string Direction, GraphDirection DirectionValue, string[] KindNames, HashSet<GraphEdgeKind> KindValues, bool Closure);

    // Prints Query's envelope: a defect as IntentPlan.Internal's (stderr detail, line, exit 1), else exit 1 on a refusal,
    // then the line (P2-86: the bytes of the pre-P2-86 Run, now through the shared handler).
    public static void Run(string[] args)
    {
        var envelope = Query(args, out _);
        if (envelope.Diagnostic is not null) { envelope.Print(); return; }
        if (!envelope.Succeeded) Environment.ExitCode = 1;
        Console.WriteLine(envelope.Line);
    }

    // P2-86: the shared handler (the MCP graph_query tool, interfaces/mcp/GraphQueryTool.cs). args[0] is the verb. The
    // envelope of the verb's whole path (success exit 0, a typed refusal exit 1, a defect IntentPlan.Internal's with its
    // stderr detail in Diagnostic); it never prints. usage is the graph_query_usage detail when the parser refused, else
    // null.
    public static IntentEnvelope Query(string[] args, out string? usage)
    {
        usage = null;
        try { var line = Execute(args, out var failed, out usage); return new IntentEnvelope(line, failed ? 1 : 0); }
        catch (Exception error) { usage = null; return IntentPlan.Internal(Verb, error); }
    }

    static string Execute(string[] args, out bool failed, out string? usage)
    {
        failed = true;
        usage = null;
        if (Parse(args, out var problem) is not { } query) { usage = problem; return Refusal(UsageCode, problem); }
        if (query.Project.IndexOf('\0') >= 0) return Refusal(InputPathInvalid, null);
        string text;
        try { text = BoundedInput.ReadText(query.Project); }
        catch (InputRejectedException rejected) { return Refusal(rejected.Message, null); }
        if (ParseProject(text) is not { } project) return Refusal(ProjectInvalid, null);
        SemanticGraph graph;
        try { graph = SemanticGraph.Build(project); }
        catch (ArgumentException error) when (error.Message is "duplicate_id" or "missing_dependency") { return Refusal(error.Message, null); }
        if (!graph.Contains(query.Id)) return Refusal(IdUnknown, Text(query.Id));
        failed = false;
        return Describe(graph, query);
    }

    static string Describe(SemanticGraph graph, ParsedQuery query)
    {
        var id = query.Id;
        object Node(Guid node) => new { id = Text(node), kind = graph.KindOf(node) };
        var edges = graph.EdgesOf(id, query.DirectionValue).Where(edge => query.KindValues.Contains(edge.Kind))
            .OrderBy(edge => Text(edge.Dependent), StringComparer.Ordinal).ThenBy(edge => Text(edge.Prerequisite), StringComparer.Ordinal)
            .ThenBy(edge => KindName(edge.Kind), StringComparer.Ordinal).ToList();
        IEnumerable<Guid> nodes;
        if (query.Closure) nodes = graph.Closure([id], query.DirectionValue, query.KindValues, includeSeeds: false);
        else
        {
            var direct = new List<Guid>();
            foreach (var edge in edges)
            {
                if (query.DirectionValue != GraphDirection.Dependents && edge.Dependent == id) direct.Add(edge.Prerequisite);
                if (query.DirectionValue != GraphDirection.Prerequisites && edge.Prerequisite == id) direct.Add(edge.Dependent);
            }
            nodes = direct;
        }
        var nodeList = nodes.Distinct().OrderBy(Text, StringComparer.Ordinal).Select(Node).ToArray();
        if (query.Closure)
            return JsonSerializer.Serialize(new
            {
                status = "succeeded", id = Text(id), kind = graph.KindOf(id), direction = query.Direction,
                edge_kinds = query.KindNames, closure = true, nodes = nodeList,
            });
        var edgeList = edges.Select(edge => new
        {
            dependent = Text(edge.Dependent), prerequisite = Text(edge.Prerequisite), kind = KindName(edge.Kind),
        }).ToArray();
        return JsonSerializer.Serialize(new
        {
            status = "succeeded", id = Text(id), kind = graph.KindOf(id), direction = query.Direction,
            edge_kinds = query.KindNames, closure = false, nodes = nodeList, edges = edgeList,
        });
    }

    static string Text(Guid id) => id.ToString("D");

    static string KindName(GraphEdgeKind kind) => Kinds.First(entry => entry.Value == kind).Name;

    // The project path first, then options in any order; every value is the next argument.
    static ParsedQuery? Parse(string[] args, out string problem)
    {
        problem = "";
        if (args.Length < 2 || args[1].StartsWith("--", StringComparison.Ordinal)) { problem = "missing project.json"; return null; }
        if (args[1].Trim().Length == 0) { problem = "blank project.json"; return null; }
        Guid? id = null; string? direction = null; var closure = false;
        var kinds = new List<string>();
        for (var i = 2; i < args.Length; i++)
        {
            var option = args[i];
            if (option == "--closure")
            {
                if (closure) { problem = "duplicate option: --closure"; return null; }
                closure = true; continue;
            }
            if (option is not ("--id" or "--direction" or "--kind"))
            {
                problem = option.StartsWith("--", StringComparison.Ordinal) ? "unknown option: " + option : "unexpected argument: " + option;
                return null;
            }
            if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal)) { problem = "missing value: " + option; return null; }
            var value = args[++i];
            if (value.Trim().Length == 0) { problem = "blank value: " + option; return null; }
            switch (option)
            {
                case "--id":
                    if (id is not null) { problem = "duplicate option: --id"; return null; }
                    if (!Guid.TryParseExact(value, "D", out var parsed)) { problem = "malformed guid: " + value; return null; }
                    id = parsed; break;
                case "--direction":
                    if (direction is not null) { problem = "duplicate option: --direction"; return null; }
                    if (!Directions.Any(entry => entry.Name == value)) { problem = "invalid direction: " + value; return null; }
                    direction = value; break;
                default:
                    if (!Kinds.Any(entry => entry.Name == value)) { problem = "invalid kind: " + value; return null; }
                    if (kinds.Contains(value)) { problem = "duplicate kind: " + value; return null; }
                    kinds.Add(value); break;
            }
        }
        if (id is null) { problem = "missing option: --id"; return null; }
        direction ??= "both";
        var names = (kinds.Count == 0 ? Kinds.Select(entry => entry.Name) : kinds).Order(StringComparer.Ordinal).ToArray();
        var values = new HashSet<GraphEdgeKind>(names.Select(name => Kinds.First(entry => entry.Name == name).Value));
        return new ParsedQuery(args[1], id.Value, direction, Directions.First(entry => entry.Name == direction).Value, names, values, closure);
    }

    static Project? ParseProject(string text)
    {
        Project? project;
        try { project = JsonSerializer.Deserialize<Project>(text); }
        catch (JsonException) { return null; }
        // A lone surrogate escape ("\ud800") is valid JSON but not text; if reading it throws InvalidOperationException, the same refusal.
        catch (InvalidOperationException) { return null; }
        if (project?.Elements is null || project.Elements.Any(e => e is null || e.Kind is null || e.Dependencies is null)) return null;
        return project;
    }

    // P2-86: the detail-less refusal is IntentPlan.Failed's line (the one copy of that envelope, same bytes).
    static string Refusal(string code, string? detail) => detail is null
        ? IntentPlan.Failed(code).Line
        : JsonSerializer.Serialize(new { status = "failed", code, detail });
}
