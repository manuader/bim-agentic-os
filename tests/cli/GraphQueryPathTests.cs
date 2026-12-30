using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bim.Core;

// P2-87 `graph-query project.json --id A --path B [--direction prerequisites|dependents|both] [--kind k]...`: the shortest
// path from A to B in the P2-02 semantic graph over the chosen direction and kinds (breadth-first; neighbours visited in
// ascending lower-case id order, then edge kind name, then dependent id). Oracles, all against real Release CLI processes
// run from an empty working directory, on a generated fixture:
//   S (beam) needs P1 (beam), R (window) and Q (door); P1 -> P2 -> P3 (beams) -> T (wall); R and Q are hosted by T
//   (hosted_by), every other edge is depends_on. A wall W and a door D need each other (a tolerated cycle) so the two
//   edges between them have different kinds. A chain of 300 beams checks a long path.
//   1. Shortest of the routes and tie-break: S -> T (default both) is [S, R, T] — R before Q by id, never the four-edge
//      chain through P1 (the lowest id); one line pinned literally, the rest compared with envelopes built here.
//   2. Kind filter: --kind depends_on cuts both hosted_by edges, so the path is the chain [S, P1, P2, P3, T];
//      --kind hosted_by cuts S's first edges: found false, empty nodes and edges, exit 0.
//   3. Direction: R -> Q both is [R, S, Q] (S before T by id); prerequisites only is unreachable; T -> S dependents is
//      [T, R, S] with the edges as stored (dependent, prerequisite); T -> S prerequisites is unreachable.
//   4. Kind tie-break: W -> D both takes the depends_on edge W -> D (depends_on before hosted_by); dependents only takes
//      the hosted_by edge D -> W.
//   5. Self path: S -> S is the one-node path, no edges, found true, in every direction.
//   6. The 300-beam chain end to end: 300 nodes in order, 299 edges.
//   7. Refusals, exit 1, one line: --path with --closure (either order), a malformed or non-hyphenated --path guid, a
//      repeated --path, a missing or blank --path value (graph_query_usage with the pinned detail); an unknown B is
//      graph_query_id_unknown with detail B; an unknown A with an unknown B names A.
//   8. Determinism: two runs print identical bytes, nothing on stderr; nothing is written. Static: the Usage const
//      advertises [--closure | --path guid].
internal static class GraphQueryPathTests
{
    const string P1 = "01000000-0000-4000-8000-000000000001";
    const string P2 = "02000000-0000-4000-8000-000000000002";
    const string P3 = "03000000-0000-4000-8000-000000000003";
    const string R = "a1000000-0000-4000-8000-00000000000a";
    const string Q = "b2000000-0000-4000-8000-00000000000b";
    const string S = "c3000000-0000-4000-8000-00000000000c";
    const string T = "d4000000-0000-4000-8000-00000000000d";
    const string W = "e5000000-0000-4000-8000-00000000000e";
    const string D = "f6000000-0000-4000-8000-00000000000f";
    const string Absent = "99000000-0000-4000-8000-000000000099";
    const string Other = "98000000-0000-4000-8000-000000000098";
    static readonly string[] AllKinds = ["bounds", "depends_on", "hosted_by", "on_level"];

    public static void Run(string root, string work, string dotnet, string cliDll, Action<bool, string, string> check)
    {
        var scratch = Path.Combine(work, "graph-query-path");
        Directory.CreateDirectory(scratch);
        void Check(bool condition, string name, string detail = "") => check(condition, "graph-query --path: " + name, detail);
        try { Checks(root, scratch, dotnet, cliDll, Check); }
        catch (Exception error) { Check(false, "oracle threw", error.GetType().Name + ": " + error.Message); }
    }

    static Element E(string id, string kind, params string[] dependencies) =>
        new(Guid.Parse(id), kind, [0.0], dependencies.Select(Guid.Parse).ToArray(), new Provenance("graph-query-path-tests", "unit"));

    static string Chain(int i) => "7" + i.ToString("D7", System.Globalization.CultureInfo.InvariantCulture) + "-0000-4000-8000-000000000077";

    static void Checks(string root, string scratch, string dotnet, string cliDll, Action<bool, string, string> report)
    {
        void Check(bool condition, string name, string detail = "") => report(condition, name, detail);
        var fixtures = Path.Combine(scratch, "fixtures");
        var cwd = Path.Combine(scratch, "cwd");
        Directory.CreateDirectory(fixtures);
        Directory.CreateDirectory(cwd);
        (int Exit, string Raw, string Err) Cli(params string[] arguments)
        {
            var start = new ProcessStartInfo(dotnet)
            {
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
                StandardOutputEncoding = new UTF8Encoding(false), WorkingDirectory = cwd,
            };
            start.ArgumentList.Add(cliDll);
            start.ArgumentList.Add("graph-query");
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("CLI process did not start: " + dotnet);
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(120000)) { process.Kill(true); return (-1, "<timed out>", ""); }
            process.WaitForExit();
            return (process.ExitCode, stdout.Result, stderr.Result.ReplaceLineEndings(" ").Trim());
        }
        static string Line(string raw) => raw.TrimEnd('\n').TrimEnd('\r');
        static string R_((int Exit, string Raw, string Err) r) => "exit " + r.Exit + " " + Line(r.Raw) + (r.Err.Length > 0 ? " stderr " + r.Err : "");

        var project = new Project(Guid.Parse("6b000000-0000-4000-8000-000000000099"), 1,
        [
            // Declared out of id order, and S's dependencies listed Q, R, P1: the output must not follow the file.
            E(T, "wall"),
            E(Q, "door", T),
            E(S, "beam", Q, R, P1),
            E(P3, "beam", T),
            E(R, "window", T),
            E(P2, "beam", P3),
            E(P1, "beam", P2),
            E(D, "door", W),
            E(W, "wall", D),
        ]);
        var projectPath = Path.Combine(fixtures, "project.json");
        File.WriteAllText(projectPath, JsonSerializer.Serialize(project));
        var graph = SemanticGraph.Build(project);
        object Node(string id) => new { id, kind = graph.KindOf(Guid.Parse(id)) };
        object Edge(string dependent, string prerequisite, string kind) => new { dependent, prerequisite, kind };
        string Envelope(string from, string to, string direction, string[] kinds, bool found, string[] nodes, object[] edges) =>
            JsonSerializer.Serialize(new
            {
                status = "succeeded", id = from, kind = graph.KindOf(Guid.Parse(from)), direction, edge_kinds = kinds, closure = false,
                path = to, found, nodes = nodes.Select(Node).ToArray(), edges,
            });
        void Path_(string name, string expected, params string[] arguments)
        {
            var result = Cli(arguments);
            Check(result.Exit == 0 && result.Err.Length == 0 && result.Raw == expected + Environment.NewLine, name, R_(result) + " | expected " + expected);
        }

        // The fixture is what the oracle says it is.
        Check(graph.EdgesOf(Guid.Parse(R), GraphDirection.Prerequisites).Single().Kind == GraphEdgeKind.HostedBy
            && graph.EdgesOf(Guid.Parse(Q), GraphDirection.Prerequisites).Single().Kind == GraphEdgeKind.HostedBy
            && graph.EdgesOf(Guid.Parse(P3), GraphDirection.Prerequisites).Single().Kind == GraphEdgeKind.DependsOn
            && graph.EdgesOf(Guid.Parse(S), GraphDirection.Prerequisites).All(edge => edge.Kind == GraphEdgeKind.DependsOn)
            && graph.EdgesOf(Guid.Parse(W), GraphDirection.Prerequisites).Single().Kind == GraphEdgeKind.DependsOn
            && graph.EdgesOf(Guid.Parse(D), GraphDirection.Prerequisites).Single().Kind == GraphEdgeKind.HostedBy,
            "fixture: R and Q are hosted by T, the chain and S's edges are depends_on, W and D need each other with two kinds");

        // 1. Shortest route and id tie-break.
        const string PinnedLine = "{\"status\":\"succeeded\",\"id\":\"" + S + "\",\"kind\":\"beam\",\"direction\":\"both\","
            + "\"edge_kinds\":[\"bounds\",\"depends_on\",\"hosted_by\",\"on_level\"],\"closure\":false,\"path\":\"" + T + "\",\"found\":true,"
            + "\"nodes\":[{\"id\":\"" + S + "\",\"kind\":\"beam\"},{\"id\":\"" + R + "\",\"kind\":\"window\"},{\"id\":\"" + T + "\",\"kind\":\"wall\"}],"
            + "\"edges\":[{\"dependent\":\"" + S + "\",\"prerequisite\":\"" + R + "\",\"kind\":\"depends_on\"},"
            + "{\"dependent\":\"" + R + "\",\"prerequisite\":\"" + T + "\",\"kind\":\"hosted_by\"}]}";
        Path_("S -> T is the two-edge route through R (R before Q by id, not the chain through P1) (pinned line)", PinnedLine,
            projectPath, "--id", S, "--path", T);
        Path_("an upper-case --path guid prints lower-case; --direction prerequisites gives the same route",
            Envelope(S, T, "prerequisites", AllKinds, true, [S, R, T], [Edge(S, R, "depends_on"), Edge(R, T, "hosted_by")]),
            projectPath, "--path", T.ToUpperInvariant(), "--direction", "prerequisites", "--id", S);

        // 2. Kind filter.
        Path_("--kind depends_on cuts the hosted_by edges: the path is the chain S, P1, P2, P3, T",
            Envelope(S, T, "both", ["depends_on"], true, [S, P1, P2, P3, T],
                [Edge(S, P1, "depends_on"), Edge(P1, P2, "depends_on"), Edge(P2, P3, "depends_on"), Edge(P3, T, "depends_on")]),
            projectPath, "--id", S, "--path", T, "--kind", "depends_on");
        var cut = Envelope(S, T, "both", ["hosted_by"], false, [], []);
        Path_("--kind hosted_by cuts S's own edges: found false, empty nodes and edges, exit 0", cut,
            projectPath, "--id", S, "--path", T, "--kind", "hosted_by");
        Check(cut.Contains("\"found\":false,\"nodes\":[],\"edges\":[]", StringComparison.Ordinal), "the unreachable envelope ends found:false, nodes [], edges []", cut);

        // 3. Direction.
        Path_("R -> Q in both directions climbs to S and back down (S before T by id)",
            Envelope(R, Q, "both", AllKinds, true, [R, S, Q], [Edge(S, R, "depends_on"), Edge(S, Q, "depends_on")]),
            projectPath, "--id", R, "--path", Q);
        Path_("R -> Q over prerequisites only is unreachable",
            Envelope(R, Q, "prerequisites", AllKinds, false, [], []),
            projectPath, "--id", R, "--path", Q, "--direction", "prerequisites");
        Path_("T -> S over dependents is T, R, S with the edges as stored",
            Envelope(T, S, "dependents", AllKinds, true, [T, R, S], [Edge(R, T, "hosted_by"), Edge(S, R, "depends_on")]),
            projectPath, "--id", T, "--path", S, "--direction", "dependents");
        Path_("T -> S over prerequisites is unreachable",
            Envelope(T, S, "prerequisites", AllKinds, false, [], []),
            projectPath, "--id", T, "--path", S, "--direction", "prerequisites");

        // 4. Kind tie-break between two edges joining the same pair.
        Path_("W -> D in both directions takes the depends_on edge (depends_on before hosted_by)",
            Envelope(W, D, "both", AllKinds, true, [W, D], [Edge(W, D, "depends_on")]),
            projectPath, "--id", W, "--path", D);
        Path_("W -> D over dependents takes the hosted_by edge D -> W",
            Envelope(W, D, "dependents", AllKinds, true, [W, D], [Edge(D, W, "hosted_by")]),
            projectPath, "--id", W, "--path", D, "--direction", "dependents");

        // 5. Self path.
        foreach (var direction in new[] { "both", "prerequisites", "dependents" })
            Path_("S -> S over " + direction + " is the one-node path",
                Envelope(S, S, direction, AllKinds, true, [S], []), projectPath, "--id", S, "--path", S, "--direction", direction);

        // 6. A long chain.
        const int Length = 300;
        var chain = Enumerable.Range(0, Length).Select(i => i + 1 < Length ? E(Chain(i), "beam", Chain(i + 1)) : E(Chain(i), "beam")).Reverse().ToArray();
        var chainPath = Path.Combine(fixtures, "chain.json");
        File.WriteAllText(chainPath, JsonSerializer.Serialize(new Project(project.Id, 1, chain)));
        var chainResult = Cli(chainPath, "--id", Chain(0), "--path", Chain(Length - 1));
        JsonObject? chainJson = null;
        try { chainJson = JsonNode.Parse(Line(chainResult.Raw)) as JsonObject; } catch (JsonException) { }
        var chainNodes = chainJson?["nodes"] as JsonArray;
        var chainEdges = chainJson?["edges"] as JsonArray;
        Check(chainResult.Exit == 0 && chainJson?["found"]?.GetValue<bool>() == true && chainNodes is not null && chainEdges is not null
            && chainNodes.Select(node => node?["id"]?.GetValue<string>()).SequenceEqual(Enumerable.Range(0, Length).Select(Chain))
            && chainEdges.Count == Length - 1
            && chainEdges.Select((edge, i) => edge?["dependent"]?.GetValue<string>() == Chain(i) && edge?["prerequisite"]?.GetValue<string>() == Chain(i + 1)).All(ok => ok),
            "a 300-beam chain end to end: 300 nodes in order, 299 edges", chainResult.Exit + " " + Line(chainResult.Raw).Length + " chars " + chainResult.Err);

        // 7. Refusals.
        void Refused(string name, string code, string? detail, params string[] arguments)
        {
            var result = Cli(arguments);
            var expected = detail is null
                ? "{\"status\":\"failed\",\"code\":\"" + code + "\"}"
                : JsonSerializer.Serialize(new { status = "failed", code, detail });
            Check(result.Exit == 1 && result.Raw == expected + Environment.NewLine, name + " is refused with " + code + (detail is null ? "" : ": " + detail), R_(result));
        }
        Refused("--path with --closure", "graph_query_usage", "conflicting options: --closure and --path", projectPath, "--id", S, "--path", T, "--closure");
        Refused("--closure before --path", "graph_query_usage", "conflicting options: --closure and --path", projectPath, "--closure", "--id", S, "--path", T);
        Refused("a malformed --path guid", "graph_query_usage", "malformed guid: not-a-guid", projectPath, "--id", S, "--path", "not-a-guid");
        var bare = T.Replace("-", "", StringComparison.Ordinal);
        Refused("a non-hyphenated --path guid", "graph_query_usage", "malformed guid: " + bare, projectPath, "--id", S, "--path", bare);
        Refused("a repeated --path", "graph_query_usage", "duplicate option: --path", projectPath, "--id", S, "--path", T, "--path", R);
        Refused("a missing --path value", "graph_query_usage", "missing value: --path", projectPath, "--id", S, "--path");
        Refused("a flag-shaped --path value", "graph_query_usage", "missing value: --path", projectPath, "--id", S, "--path", "--closure");
        Refused("a blank --path value", "graph_query_usage", "blank value: --path", projectPath, "--id", S, "--path", " ");
        Refused("--path without --id", "graph_query_usage", "missing option: --id", projectPath, "--path", T);
        Refused("an unknown --path target", "graph_query_id_unknown", Absent, projectPath, "--id", S, "--path", Absent);
        Refused("an unknown --id with an unknown --path target", "graph_query_id_unknown", Other, projectPath, "--id", Other, "--path", Absent);
        Refused("a known --path target from an unknown --id", "graph_query_id_unknown", Other, projectPath, "--id", Other, "--path", T);

        // 8. Determinism, read-only, usage text.
        var first = Cli(projectPath, "--id", R, "--path", Q);
        var second = Cli(projectPath, "--id", R, "--path", Q);
        Check(first.Exit == 0 && first.Raw == second.Raw && first.Err.Length == 0 && second.Err.Length == 0,
            "two runs print identical stdout bytes and nothing on stderr", R_(first) + " | " + R_(second));
        Check(Directory.GetFileSystemEntries(cwd).Length == 0, "the working directory gets no new file",
            string.Join(",", Directory.GetFileSystemEntries(cwd).Select(entry => Path.GetFileName(entry))));
        Check(Directory.GetFileSystemEntries(fixtures).Select(entry => Path.GetFileName(entry)).Order(StringComparer.Ordinal)
                .SequenceEqual(["chain.json", "project.json"], StringComparer.Ordinal)
            && File.ReadAllText(projectPath) == JsonSerializer.Serialize(project),
            "the fixture directory keeps exactly its files and the project its bytes");
        var command = File.ReadAllText(Path.Combine(root, "interfaces", "cli", "GraphQueryCommand.cs")).ReplaceLineEndings("\n");
        Check(command.Contains("[--kind depends_on|on_level|hosted_by|bounds]... [--closure | --path guid]\";", StringComparison.Ordinal),
            "GraphQueryCommand.Usage advertises [--closure | --path guid]");
    }
}
