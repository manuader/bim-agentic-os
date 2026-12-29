using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bim.Core;

// P2-85 `graph-query project.json --id guid [--direction prerequisites|dependents|both] [--kind k]... [--closure]`: the
// read-only CLI face of the P2-02 semantic graph (core/Bim.Core/Graph.cs). Oracles, all against real Release CLI processes
// run from an empty working directory:
//   1. Fixture: a level, two walls on it, a door hosted by wall 1 (and on the level) and a space bounded by both walls
//      (and on the level). Dependents of wall 1 with --kind hosted_by are exactly [door] with the one hosted_by edge;
//      the prerequisites closure of the door is exactly [level, wall 1] (not wall 2); --kind bounds dependents of wall 2
//      are [space]; both-direction neighbours of the level are the two walls, the door and the space, with four
//      on_level edges. One success line is pinned literally; the others are compared with the envelope built here from
//      the in-process SemanticGraph for the same project.
//   2. Refusals, exit 1, one line: unknown id (graph_query_id_unknown, detail the id), bad kind, bad direction,
//      duplicate --id, missing value, malformed guid, unknown option, no --id, a repeated kind (graph_query_usage with a
//      detail); a missing project file (input_not_found), a non-Project file (graph_query_project_invalid) and a dangling
//      dependency (missing_dependency).
//   3. Determinism and read-only: two runs print identical stdout bytes; the working directory stays empty and the
//      fixture directory keeps exactly its files and bytes. Static: Program.cs dispatches the verb; the command reads only
//      through BoundedInput and names no write, store or pipe API.
internal static class GraphQueryTests
{
    const string Level = "0a000000-0000-4000-8000-000000000001";
    const string Wall1 = "1b000000-0000-4000-8000-000000000002";
    const string Wall2 = "2c000000-0000-4000-8000-000000000003";
    const string Door = "3d000000-0000-4000-8000-000000000004";
    const string Space = "4e000000-0000-4000-8000-000000000005";
    const string Absent = "5f000000-0000-4000-8000-000000000006";

    public static void Run(string root, string work, string dotnet, string cliDll, Action<bool, string, string> check)
    {
        var scratch = Path.Combine(work, "graph-query");
        Directory.CreateDirectory(scratch);
        void Check(bool condition, string name, string detail = "") => check(condition, "graph-query: " + name, detail);
        try { Checks(root, scratch, dotnet, cliDll, Check); }
        catch (Exception error) { Check(false, "oracle threw", error.GetType().Name + ": " + error.Message); }
    }

    static Element E(string id, string kind, params string[] dependencies) =>
        new(Guid.Parse(id), kind, [0.0], dependencies.Select(Guid.Parse).ToArray(), new Provenance("graph-query-tests", "unit"));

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
        static string R((int Exit, string Raw, string Err) r) => "exit " + r.Exit + " " + Line(r.Raw) + (r.Err.Length > 0 ? " stderr " + r.Err : "");

        var project = new Project(Guid.Parse("6a000000-0000-4000-8000-000000000099"), 1,
        [
            // Declared out of id order on purpose: the output order must not follow the file.
            E(Space, "space", Wall2, Wall1, Level),
            E(Door, "door", Wall1, Level),
            E(Wall2, "wall", Level),
            E(Wall1, "wall", Level),
            E(Level, "level"),
        ]);
        var projectPath = Path.Combine(fixtures, "project.json");
        File.WriteAllText(projectPath, JsonSerializer.Serialize(project));
        var graph = SemanticGraph.Build(project);
        string KindOf(string id) => graph.KindOf(Guid.Parse(id));
        object Node(string id) => new { id, kind = KindOf(id) };

        // 1. The four fixture queries.
        var hosted = Cli(projectPath, "--id", Wall1, "--direction", "dependents", "--kind", "hosted_by");
        const string HostedLine = "{\"status\":\"succeeded\",\"id\":\"" + Wall1 + "\",\"kind\":\"wall\",\"direction\":\"dependents\","
            + "\"edge_kinds\":[\"hosted_by\"],\"closure\":false,\"nodes\":[{\"id\":\"" + Door + "\",\"kind\":\"door\"}],"
            + "\"edges\":[{\"dependent\":\"" + Door + "\",\"prerequisite\":\"" + Wall1 + "\",\"kind\":\"hosted_by\"}]}";
        Check(hosted.Exit == 0 && hosted.Raw == HostedLine + Environment.NewLine,
            "dependents of wall 1 with --kind hosted_by are exactly [door] (pinned line)", R(hosted));

        var closure = Cli(projectPath, "--id", Door.ToUpperInvariant(), "--direction", "prerequisites", "--closure");
        var closureNodes = graph.Closure([Guid.Parse(Door)], GraphDirection.Prerequisites, includeSeeds: false)
            .Select(id => id.ToString("D")).Order(StringComparer.Ordinal).ToArray();
        var closureLine = JsonSerializer.Serialize(new
        {
            status = "succeeded", id = Door, kind = "door", direction = "prerequisites",
            edge_kinds = new[] { "bounds", "depends_on", "hosted_by", "on_level" }, closure = true,
            nodes = closureNodes.Select(Node).ToArray(),
        });
        Check(closureNodes.SequenceEqual([Level, Wall1]), "fixture: the in-process prerequisites closure of the door is [level, wall 1]",
            string.Join(",", closureNodes));
        Check(closure.Exit == 0 && Line(closure.Raw) == closureLine && !closure.Raw.Contains(Wall2, StringComparison.Ordinal)
            && !closure.Raw.Contains("\"edges\"", StringComparison.Ordinal),
            "prerequisites closure of the door holds wall 1 and the level, not wall 2, no edges; an upper-case id prints lower-case", R(closure));

        var bounds = Cli(projectPath, "--id", Wall2, "--kind", "bounds", "--direction", "dependents");
        var boundsLine = JsonSerializer.Serialize(new
        {
            status = "succeeded", id = Wall2, kind = "wall", direction = "dependents", edge_kinds = new[] { "bounds" }, closure = false,
            nodes = new[] { Node(Space) },
            edges = new[] { new { dependent = Space, prerequisite = Wall2, kind = "bounds" } },
        });
        Check(bounds.Exit == 0 && Line(bounds.Raw) == boundsLine, "--kind bounds dependents of wall 2 are [space]", R(bounds));

        var levelBoth = Cli(projectPath, "--id", Level);
        var levelNodes = new[] { Wall1, Wall2, Door, Space }.Order(StringComparer.Ordinal).ToArray();
        var levelLine = JsonSerializer.Serialize(new
        {
            status = "succeeded", id = Level, kind = "level", direction = "both",
            edge_kinds = new[] { "bounds", "depends_on", "hosted_by", "on_level" }, closure = false,
            nodes = levelNodes.Select(Node).ToArray(),
            edges = levelNodes.Select(id => new { dependent = id, prerequisite = Level, kind = "on_level" }).ToArray(),
        });
        Check(graph.Neighbours(Guid.Parse(Level), GraphDirection.Both).Select(id => id.ToString("D")).SequenceEqual(levelNodes),
            "fixture: the in-process both-direction neighbours of the level are the walls, the door and the space");
        Check(levelBoth.Exit == 0 && Line(levelBoth.Raw) == levelLine && levelBoth.Raw.Contains(Wall1, StringComparison.Ordinal)
            && levelBoth.Raw.Contains(Wall2, StringComparison.Ordinal),
            "both-direction neighbours of the level (default direction and kinds) list both walls, the door and the space", R(levelBoth));

        var wall1Both = Cli(projectPath, "--id", Wall1, "--kind", "on_level", "--kind", "bounds");
        var wall1Line = JsonSerializer.Serialize(new
        {
            status = "succeeded", id = Wall1, kind = "wall", direction = "both", edge_kinds = new[] { "bounds", "on_level" }, closure = false,
            nodes = new[] { Node(Level), Node(Space) },
            edges = new[]
            {
                new { dependent = Wall1, prerequisite = Level, kind = "on_level" },
                new { dependent = Space, prerequisite = Wall1, kind = "bounds" },
            },
        });
        Check(wall1Both.Exit == 0 && Line(wall1Both.Raw) == wall1Line,
            "repeated --kind filters to the union (edge_kinds sorted), both directions, the door's hosted_by edge left out", R(wall1Both));

        // 2. Refusals.
        void Refused(string name, string code, bool detail, params string[] arguments)
        {
            var result = Cli(arguments);
            JsonObject? parsed = null;
            try { parsed = JsonNode.Parse(Line(result.Raw)) as JsonObject; } catch (JsonException) { }
            var keys = parsed is null ? "" : string.Join(",", parsed.Select(pair => pair.Key));
            Check(result.Exit == 1 && !Line(result.Raw).Contains('\n') && parsed is not null
                && parsed["status"]?.GetValue<string>() == "failed" && parsed["code"]?.GetValue<string>() == code
                && keys == (detail ? "status,code,detail" : "status,code"),
                name + " is refused with " + code, R(result));
        }
        Refused("an unknown id", "graph_query_id_unknown", true, projectPath, "--id", Absent);
        Check(Line(Cli(projectPath, "--id", Absent).Raw) == "{\"status\":\"failed\",\"code\":\"graph_query_id_unknown\",\"detail\":\"" + Absent + "\"}",
            "the unknown-id refusal carries the id as its detail (pinned line)");
        Refused("a bad kind", "graph_query_usage", true, projectPath, "--id", Wall1, "--kind", "hosts");
        Refused("a bad direction", "graph_query_usage", true, projectPath, "--id", Wall1, "--direction", "up");
        Refused("a duplicate --id", "graph_query_usage", true, projectPath, "--id", Wall1, "--id", Wall2);
        Refused("a missing value", "graph_query_usage", true, projectPath, "--id");
        Refused("a flag-shaped value", "graph_query_usage", true, projectPath, "--id", "--closure");
        Refused("a malformed guid", "graph_query_usage", true, projectPath, "--id", "not-a-guid");
        Refused("a non-hyphenated guid", "graph_query_usage", true, projectPath, "--id", Wall1.Replace("-", "", StringComparison.Ordinal));
        Refused("an unknown option", "graph_query_usage", true, projectPath, "--id", Wall1, "--depth", "2");
        Refused("a missing --id", "graph_query_usage", true, projectPath, "--closure");
        Refused("a repeated kind value", "graph_query_usage", true, projectPath, "--id", Wall1, "--kind", "bounds", "--kind", "bounds");
        Refused("a repeated --closure", "graph_query_usage", true, projectPath, "--id", Wall1, "--closure", "--closure");
        Refused("a blank value", "graph_query_usage", true, projectPath, "--id", " ");
        Refused("no arguments", "graph_query_usage", true);
        Refused("a missing project file", "input_not_found", false, Path.Combine(fixtures, "absent.json"), "--id", Wall1);
        var notProject = Path.Combine(fixtures, "not-project.json");
        File.WriteAllText(notProject, "[1,2,3]");
        Refused("a file that is not a Project", "graph_query_project_invalid", false, notProject, "--id", Wall1);
        var dangling = Path.Combine(fixtures, "dangling.json");
        File.WriteAllText(dangling, JsonSerializer.Serialize(new Project(project.Id, 1, [E(Wall1, "wall", Level)])));
        Refused("a dangling dependency", "missing_dependency", false, dangling, "--id", Wall1);

        // 3. Determinism and read-only.
        var first = Cli(projectPath, "--id", Level, "--closure");
        var second = Cli(projectPath, "--id", Level, "--closure");
        Check(first.Exit == 0 && first.Raw == second.Raw && first.Err.Length == 0 && second.Err.Length == 0,
            "two runs print identical stdout bytes and nothing on stderr", R(first) + " | " + R(second));
        Check(Directory.GetFileSystemEntries(cwd).Length == 0, "the working directory gets no new file",
            string.Join(",", Directory.GetFileSystemEntries(cwd).Select(entry => Path.GetFileName(entry))));
        Check(Directory.GetFileSystemEntries(fixtures).Select(entry => Path.GetFileName(entry)).Order(StringComparer.Ordinal)
                .SequenceEqual(["dangling.json", "not-project.json", "project.json"], StringComparer.Ordinal)
            && File.ReadAllText(projectPath) == JsonSerializer.Serialize(project),
            "the fixture directory keeps exactly its files and the project its bytes");

        var program = File.ReadAllText(Path.Combine(root, "interfaces", "cli", "Program.cs"));
        Check(program.Contains("case \"graph-query\": GraphQueryCommand.Run(args); break;", StringComparison.Ordinal), "Program.cs registers graph-query");
        var commandPath = Path.Combine(root, "interfaces", "cli", "GraphQueryCommand.cs");
        var command = File.Exists(commandPath) ? File.ReadAllText(commandPath) : "";
        Check(command.Contains("BoundedInput.ReadText(", StringComparison.Ordinal) && command.Contains("SemanticGraph.Build(", StringComparison.Ordinal)
            && new[] { "File.", "Directory.", "FileStream", "ProjectStore", "NamedPipe", "RevitCommandService" }
                .All(api => !command.Contains(api, StringComparison.Ordinal)),
            "GraphQueryCommand reads only through BoundedInput, builds the Core graph and names no file, store or pipe API");
    }
}
