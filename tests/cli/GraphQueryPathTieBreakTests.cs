using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Bim.Core;

// P2-88: the P2-87 `graph-query --path` gaps (dependent-id tie-break, self-loops, multi-edges with --kind), each case a
// literal pin of the whole stdout line (exit 0, empty stderr) from a real Release CLI process run from an empty working
// directory, on one generated fixture of three disjoint parts:
//   a. Tie-break on the dependent id: beams X <-> Y need each other (two depends_on edges, so from either end both edges
//      reach the same neighbour with the same kind); A0 -> M and beams M <-> N. In --direction both the edge whose
//      dependent has the lower id wins (X->Y, M->N) whichever way it is walked; prerequisites and dependents each see
//      only one of the two edges.
//   b. Self-loops: beams Sa, Sm, Sb each depend on themselves; Sa -> Sm -> Sb is the short route, Sa -> Sx -> Sy -> Sb
//      the long one through ids visited first; Lone depends only on itself. No self-loop edge is ever printed, the path
//      stays the shortest, and A == B with a self-loop is the one-node path (P2-87 contract: no edges).
//   c. Multi-edges with different kinds between one pair: wall Wl / door Dr (depends_on Wl->Dr, hosted_by Dr->Wl),
//      beam Bm / level Lv (on_level Bm->Lv, depends_on Lv->Bm), room Rm / wall Wl (bounds Rm->Wl, depends_on Wl->Rm);
//      kind-name order picks the edge, --kind selects the other one or makes the target unreachable.
internal static class GraphQueryPathTieBreakTests
{
    const string X = "10000000-0000-4000-8000-000000000010";
    const string Y = "20000000-0000-4000-8000-000000000020";
    const string A0 = "30000000-0000-4000-8000-000000000030";
    const string M = "40000000-0000-4000-8000-000000000040";
    const string N = "50000000-0000-4000-8000-000000000050";
    const string Sa = "60000000-0000-4000-8000-000000000060";
    const string Sx = "60500000-0000-4000-8000-000000000065";
    const string Sy = "60600000-0000-4000-8000-000000000066";
    const string Sm = "61000000-0000-4000-8000-000000000061";
    const string Sb = "62000000-0000-4000-8000-000000000062";
    const string Lone = "6f000000-0000-4000-8000-00000000006f";
    const string Wl = "70000000-0000-4000-8000-000000000070";
    const string Dr = "71000000-0000-4000-8000-000000000071";
    const string Bm = "72000000-0000-4000-8000-000000000072";
    const string Lv = "73000000-0000-4000-8000-000000000073";
    const string Rm = "74000000-0000-4000-8000-000000000074";

    public static void Run(string root, string work, string dotnet, string cliDll, Action<bool, string, string> check)
    {
        var scratch = Path.Combine(work, "graph-query-path-tie-break");
        Directory.CreateDirectory(scratch);
        void Check(bool condition, string name, string detail = "") => check(condition, "graph-query --path: " + name, detail);
        try { Checks(scratch, dotnet, cliDll, Check); }
        catch (Exception error) { Check(false, "P2-88 oracle threw", error.GetType().Name + ": " + error.Message); }
    }

    static Element E(string id, string kind, params string[] dependencies) =>
        new(Guid.Parse(id), kind, [0.0], dependencies.Select(Guid.Parse).ToArray(), new Provenance("graph-query-path-tie-break-tests", "unit"));

    static void Checks(string scratch, string dotnet, string cliDll, Action<bool, string, string> report)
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

        var project = new Project(Guid.Parse("6c000000-0000-4000-8000-000000000088"), 1,
        [
            // Declared out of id order; Sa lists its dependencies Sm, Sx, Sa: the output must not follow the file.
            E(Y, "beam", X),
            E(X, "beam", Y),
            E(N, "beam", M),
            E(M, "beam", N),
            E(A0, "beam", M),
            E(Sb, "beam", Sb),
            E(Sm, "beam", Sb, Sm),
            E(Sy, "beam", Sb),
            E(Sx, "beam", Sy),
            E(Sa, "beam", Sm, Sx, Sa),
            E(Lone, "beam", Lone),
            E(Rm, "room", Wl),
            E(Lv, "level", Bm),
            E(Bm, "beam", Lv),
            E(Dr, "door", Wl),
            E(Wl, "wall", Rm, Dr),
        ]);
        var projectPath = Path.Combine(fixtures, "project.json");
        File.WriteAllText(projectPath, JsonSerializer.Serialize(project));

        // The fixture is what the oracle says it is.
        var graph = SemanticGraph.Build(project);
        string Edges(params string[] ids) => string.Join(" ", ids.SelectMany(id => graph.EdgesOf(Guid.Parse(id), GraphDirection.Prerequisites))
            .Select(edge => edge.Dependent.ToString("D")[..4] + ">" + edge.Prerequisite.ToString("D")[..4] + ":" + edge.Kind));
        var fixture = Edges(X, Y, A0, M, N, Sa, Sx, Sy, Sm, Sb, Lone, Wl, Dr, Bm, Lv, Rm);
        Check(fixture == "1000>2000:DependsOn 2000>1000:DependsOn 3000>4000:DependsOn 4000>5000:DependsOn 5000>4000:DependsOn"
            + " 6000>6000:DependsOn 6000>6050:DependsOn 6000>6100:DependsOn 6050>6060:DependsOn 6060>6200:DependsOn"
            + " 6100>6100:DependsOn 6100>6200:DependsOn 6200>6200:DependsOn 6f00>6f00:DependsOn"
            + " 7000>7100:DependsOn 7000>7400:DependsOn 7100>7000:HostedBy 7200>7300:OnLevel 7300>7200:DependsOn 7400>7000:Bounds",
            "P2-88 fixture: mutual depends_on pairs, self-loops on Sa/Sm/Sb/Lone, multi-edges of two kinds per pair", fixture);

        void Pin(string name, string expected, params string[] arguments)
        {
            var result = Cli([projectPath, .. arguments]);
            Check(result.Exit == 0 && result.Err.Length == 0 && result.Raw == expected + Environment.NewLine, name,
                "exit " + result.Exit + " " + result.Raw.TrimEnd('\n').TrimEnd('\r') + (result.Err.Length > 0 ? " stderr " + result.Err : "") + " | expected " + expected);
        }

        Pin("dependent-id tie-break: X -> Y both: the two depends_on edges X->Y and Y->X tie on neighbour and kind; dependent X (lower) wins",
            """{"status":"succeeded","id":"10000000-0000-4000-8000-000000000010","kind":"beam","direction":"both","edge_kinds":["bounds","depends_on","hosted_by","on_level"],"closure":false,"path":"20000000-0000-4000-8000-000000000020","found":true,"nodes":[{"id":"10000000-0000-4000-8000-000000000010","kind":"beam"},{"id":"20000000-0000-4000-8000-000000000020","kind":"beam"}],"edges":[{"dependent":"10000000-0000-4000-8000-000000000010","prerequisite":"20000000-0000-4000-8000-000000000020","kind":"depends_on"}]}""",
            "--id", X, "--path", Y);
        Pin("dependent-id tie-break: Y -> X both: the tie picks X->Y (dependent X, lower id), walked against its orientation",
            """{"status":"succeeded","id":"20000000-0000-4000-8000-000000000020","kind":"beam","direction":"both","edge_kinds":["bounds","depends_on","hosted_by","on_level"],"closure":false,"path":"10000000-0000-4000-8000-000000000010","found":true,"nodes":[{"id":"20000000-0000-4000-8000-000000000020","kind":"beam"},{"id":"10000000-0000-4000-8000-000000000010","kind":"beam"}],"edges":[{"dependent":"10000000-0000-4000-8000-000000000010","prerequisite":"20000000-0000-4000-8000-000000000020","kind":"depends_on"}]}""",
            "--id", Y, "--path", X);
        Pin("dependent-id tie-break: Y -> X both --kind depends_on: same tie, same edge X->Y",
            """{"status":"succeeded","id":"20000000-0000-4000-8000-000000000020","kind":"beam","direction":"both","edge_kinds":["depends_on"],"closure":false,"path":"10000000-0000-4000-8000-000000000010","found":true,"nodes":[{"id":"20000000-0000-4000-8000-000000000020","kind":"beam"},{"id":"10000000-0000-4000-8000-000000000010","kind":"beam"}],"edges":[{"dependent":"10000000-0000-4000-8000-000000000010","prerequisite":"20000000-0000-4000-8000-000000000020","kind":"depends_on"}]}""",
            "--id", Y, "--path", X, "--kind", "depends_on");
        Pin("dependent-id tie-break: A0 -> N both: tie at the second step picks M->N (dependent M, lower than N)",
            """{"status":"succeeded","id":"30000000-0000-4000-8000-000000000030","kind":"beam","direction":"both","edge_kinds":["bounds","depends_on","hosted_by","on_level"],"closure":false,"path":"50000000-0000-4000-8000-000000000050","found":true,"nodes":[{"id":"30000000-0000-4000-8000-000000000030","kind":"beam"},{"id":"40000000-0000-4000-8000-000000000040","kind":"beam"},{"id":"50000000-0000-4000-8000-000000000050","kind":"beam"}],"edges":[{"dependent":"30000000-0000-4000-8000-000000000030","prerequisite":"40000000-0000-4000-8000-000000000040","kind":"depends_on"},{"dependent":"40000000-0000-4000-8000-000000000040","prerequisite":"50000000-0000-4000-8000-000000000050","kind":"depends_on"}]}""",
            "--id", A0, "--path", N);
        Pin("dependent-id tie-break: N -> A0 both: tie at the first step picks M->N (dependent M) then A0->M",
            """{"status":"succeeded","id":"50000000-0000-4000-8000-000000000050","kind":"beam","direction":"both","edge_kinds":["bounds","depends_on","hosted_by","on_level"],"closure":false,"path":"30000000-0000-4000-8000-000000000030","found":true,"nodes":[{"id":"50000000-0000-4000-8000-000000000050","kind":"beam"},{"id":"40000000-0000-4000-8000-000000000040","kind":"beam"},{"id":"30000000-0000-4000-8000-000000000030","kind":"beam"}],"edges":[{"dependent":"40000000-0000-4000-8000-000000000040","prerequisite":"50000000-0000-4000-8000-000000000050","kind":"depends_on"},{"dependent":"30000000-0000-4000-8000-000000000030","prerequisite":"40000000-0000-4000-8000-000000000040","kind":"depends_on"}]}""",
            "--id", N, "--path", A0);
        Pin("dependent-id tie-break: X -> Y prerequisites: only X->Y is walkable",
            """{"status":"succeeded","id":"10000000-0000-4000-8000-000000000010","kind":"beam","direction":"prerequisites","edge_kinds":["bounds","depends_on","hosted_by","on_level"],"closure":false,"path":"20000000-0000-4000-8000-000000000020","found":true,"nodes":[{"id":"10000000-0000-4000-8000-000000000010","kind":"beam"},{"id":"20000000-0000-4000-8000-000000000020","kind":"beam"}],"edges":[{"dependent":"10000000-0000-4000-8000-000000000010","prerequisite":"20000000-0000-4000-8000-000000000020","kind":"depends_on"}]}""",
            "--id", X, "--path", Y, "--direction", "prerequisites");
        Pin("dependent-id tie-break: X -> Y dependents: only Y->X is walkable",
            """{"status":"succeeded","id":"10000000-0000-4000-8000-000000000010","kind":"beam","direction":"dependents","edge_kinds":["bounds","depends_on","hosted_by","on_level"],"closure":false,"path":"20000000-0000-4000-8000-000000000020","found":true,"nodes":[{"id":"10000000-0000-4000-8000-000000000010","kind":"beam"},{"id":"20000000-0000-4000-8000-000000000020","kind":"beam"}],"edges":[{"dependent":"20000000-0000-4000-8000-000000000020","prerequisite":"10000000-0000-4000-8000-000000000010","kind":"depends_on"}]}""",
            "--id", X, "--path", Y, "--direction", "dependents");
        Pin("dependent-id tie-break: Y -> X prerequisites: only Y->X is walkable",
            """{"status":"succeeded","id":"20000000-0000-4000-8000-000000000020","kind":"beam","direction":"prerequisites","edge_kinds":["bounds","depends_on","hosted_by","on_level"],"closure":false,"path":"10000000-0000-4000-8000-000000000010","found":true,"nodes":[{"id":"20000000-0000-4000-8000-000000000020","kind":"beam"},{"id":"10000000-0000-4000-8000-000000000010","kind":"beam"}],"edges":[{"dependent":"20000000-0000-4000-8000-000000000020","prerequisite":"10000000-0000-4000-8000-000000000010","kind":"depends_on"}]}""",
            "--id", Y, "--path", X, "--direction", "prerequisites");
        Pin("dependent-id tie-break: Y -> X dependents: only X->Y is walkable",
            """{"status":"succeeded","id":"20000000-0000-4000-8000-000000000020","kind":"beam","direction":"dependents","edge_kinds":["bounds","depends_on","hosted_by","on_level"],"closure":false,"path":"10000000-0000-4000-8000-000000000010","found":true,"nodes":[{"id":"20000000-0000-4000-8000-000000000020","kind":"beam"},{"id":"10000000-0000-4000-8000-000000000010","kind":"beam"}],"edges":[{"dependent":"10000000-0000-4000-8000-000000000010","prerequisite":"20000000-0000-4000-8000-000000000020","kind":"depends_on"}]}""",
            "--id", Y, "--path", X, "--direction", "dependents");
        Pin("dependent-id tie-break: A0 -> N prerequisites: A0->M then M->N",
            """{"status":"succeeded","id":"30000000-0000-4000-8000-000000000030","kind":"beam","direction":"prerequisites","edge_kinds":["bounds","depends_on","hosted_by","on_level"],"closure":false,"path":"50000000-0000-4000-8000-000000000050","found":true,"nodes":[{"id":"30000000-0000-4000-8000-000000000030","kind":"beam"},{"id":"40000000-0000-4000-8000-000000000040","kind":"beam"},{"id":"50000000-0000-4000-8000-000000000050","kind":"beam"}],"edges":[{"dependent":"30000000-0000-4000-8000-000000000030","prerequisite":"40000000-0000-4000-8000-000000000040","kind":"depends_on"},{"dependent":"40000000-0000-4000-8000-000000000040","prerequisite":"50000000-0000-4000-8000-000000000050","kind":"depends_on"}]}""",
            "--id", A0, "--path", N, "--direction", "prerequisites");
        Pin("dependent-id tie-break: N -> A0 dependents: M->N then A0->M",
            """{"status":"succeeded","id":"50000000-0000-4000-8000-000000000050","kind":"beam","direction":"dependents","edge_kinds":["bounds","depends_on","hosted_by","on_level"],"closure":false,"path":"30000000-0000-4000-8000-000000000030","found":true,"nodes":[{"id":"50000000-0000-4000-8000-000000000050","kind":"beam"},{"id":"40000000-0000-4000-8000-000000000040","kind":"beam"},{"id":"30000000-0000-4000-8000-000000000030","kind":"beam"}],"edges":[{"dependent":"40000000-0000-4000-8000-000000000040","prerequisite":"50000000-0000-4000-8000-000000000050","kind":"depends_on"},{"dependent":"30000000-0000-4000-8000-000000000030","prerequisite":"40000000-0000-4000-8000-000000000040","kind":"depends_on"}]}""",
            "--id", N, "--path", A0, "--direction", "dependents");
        Pin("dependent-id tie-break: A0 -> N dependents: nothing needs A0, unreachable",
            """{"status":"succeeded","id":"30000000-0000-4000-8000-000000000030","kind":"beam","direction":"dependents","edge_kinds":["bounds","depends_on","hosted_by","on_level"],"closure":false,"path":"50000000-0000-4000-8000-000000000050","found":false,"nodes":[],"edges":[]}""",
            "--id", A0, "--path", N, "--direction", "dependents");

        Pin("self-loop: Sa -> Sb both: self-loops on Sa, Sm and Sb never appear; the two-edge route via Sm beats the three-edge one via Sx (visited first)",
            """{"status":"succeeded","id":"60000000-0000-4000-8000-000000000060","kind":"beam","direction":"both","edge_kinds":["bounds","depends_on","hosted_by","on_level"],"closure":false,"path":"62000000-0000-4000-8000-000000000062","found":true,"nodes":[{"id":"60000000-0000-4000-8000-000000000060","kind":"beam"},{"id":"61000000-0000-4000-8000-000000000061","kind":"beam"},{"id":"62000000-0000-4000-8000-000000000062","kind":"beam"}],"edges":[{"dependent":"60000000-0000-4000-8000-000000000060","prerequisite":"61000000-0000-4000-8000-000000000061","kind":"depends_on"},{"dependent":"61000000-0000-4000-8000-000000000061","prerequisite":"62000000-0000-4000-8000-000000000062","kind":"depends_on"}]}""",
            "--id", Sa, "--path", Sb);
        Pin("self-loop: Sa -> Sb prerequisites: same route, no self-loop",
            """{"status":"succeeded","id":"60000000-0000-4000-8000-000000000060","kind":"beam","direction":"prerequisites","edge_kinds":["bounds","depends_on","hosted_by","on_level"],"closure":false,"path":"62000000-0000-4000-8000-000000000062","found":true,"nodes":[{"id":"60000000-0000-4000-8000-000000000060","kind":"beam"},{"id":"61000000-0000-4000-8000-000000000061","kind":"beam"},{"id":"62000000-0000-4000-8000-000000000062","kind":"beam"}],"edges":[{"dependent":"60000000-0000-4000-8000-000000000060","prerequisite":"61000000-0000-4000-8000-000000000061","kind":"depends_on"},{"dependent":"61000000-0000-4000-8000-000000000061","prerequisite":"62000000-0000-4000-8000-000000000062","kind":"depends_on"}]}""",
            "--id", Sa, "--path", Sb, "--direction", "prerequisites");
        Pin("self-loop: Sa -> Sb --kind depends_on (the self-loops' kind too): same route",
            """{"status":"succeeded","id":"60000000-0000-4000-8000-000000000060","kind":"beam","direction":"both","edge_kinds":["depends_on"],"closure":false,"path":"62000000-0000-4000-8000-000000000062","found":true,"nodes":[{"id":"60000000-0000-4000-8000-000000000060","kind":"beam"},{"id":"61000000-0000-4000-8000-000000000061","kind":"beam"},{"id":"62000000-0000-4000-8000-000000000062","kind":"beam"}],"edges":[{"dependent":"60000000-0000-4000-8000-000000000060","prerequisite":"61000000-0000-4000-8000-000000000061","kind":"depends_on"},{"dependent":"61000000-0000-4000-8000-000000000061","prerequisite":"62000000-0000-4000-8000-000000000062","kind":"depends_on"}]}""",
            "--id", Sa, "--path", Sb, "--kind", "depends_on");
        Pin("self-loop: Sb -> Sa dependents: Sm->Sb then Sa->Sm (Sy visited first, still the shortest)",
            """{"status":"succeeded","id":"62000000-0000-4000-8000-000000000062","kind":"beam","direction":"dependents","edge_kinds":["bounds","depends_on","hosted_by","on_level"],"closure":false,"path":"60000000-0000-4000-8000-000000000060","found":true,"nodes":[{"id":"62000000-0000-4000-8000-000000000062","kind":"beam"},{"id":"61000000-0000-4000-8000-000000000061","kind":"beam"},{"id":"60000000-0000-4000-8000-000000000060","kind":"beam"}],"edges":[{"dependent":"61000000-0000-4000-8000-000000000061","prerequisite":"62000000-0000-4000-8000-000000000062","kind":"depends_on"},{"dependent":"60000000-0000-4000-8000-000000000060","prerequisite":"61000000-0000-4000-8000-000000000061","kind":"depends_on"}]}""",
            "--id", Sb, "--path", Sa, "--direction", "dependents");
        Pin("self-loop: Sb -> Sa both: Sm->Sb then Sa->Sm",
            """{"status":"succeeded","id":"62000000-0000-4000-8000-000000000062","kind":"beam","direction":"both","edge_kinds":["bounds","depends_on","hosted_by","on_level"],"closure":false,"path":"60000000-0000-4000-8000-000000000060","found":true,"nodes":[{"id":"62000000-0000-4000-8000-000000000062","kind":"beam"},{"id":"61000000-0000-4000-8000-000000000061","kind":"beam"},{"id":"60000000-0000-4000-8000-000000000060","kind":"beam"}],"edges":[{"dependent":"61000000-0000-4000-8000-000000000061","prerequisite":"62000000-0000-4000-8000-000000000062","kind":"depends_on"},{"dependent":"60000000-0000-4000-8000-000000000060","prerequisite":"61000000-0000-4000-8000-000000000061","kind":"depends_on"}]}""",
            "--id", Sb, "--path", Sa);
        Pin("self-loop: Sa -> Sa both with a self-loop on Sa: one node, no edges",
            """{"status":"succeeded","id":"60000000-0000-4000-8000-000000000060","kind":"beam","direction":"both","edge_kinds":["bounds","depends_on","hosted_by","on_level"],"closure":false,"path":"60000000-0000-4000-8000-000000000060","found":true,"nodes":[{"id":"60000000-0000-4000-8000-000000000060","kind":"beam"}],"edges":[]}""",
            "--id", Sa, "--path", Sa);
        Pin("self-loop: Sa -> Sa prerequisites with a self-loop: one node, no edges",
            """{"status":"succeeded","id":"60000000-0000-4000-8000-000000000060","kind":"beam","direction":"prerequisites","edge_kinds":["bounds","depends_on","hosted_by","on_level"],"closure":false,"path":"60000000-0000-4000-8000-000000000060","found":true,"nodes":[{"id":"60000000-0000-4000-8000-000000000060","kind":"beam"}],"edges":[]}""",
            "--id", Sa, "--path", Sa, "--direction", "prerequisites");
        Pin("self-loop: Sa -> Sa dependents with a self-loop: one node, no edges",
            """{"status":"succeeded","id":"60000000-0000-4000-8000-000000000060","kind":"beam","direction":"dependents","edge_kinds":["bounds","depends_on","hosted_by","on_level"],"closure":false,"path":"60000000-0000-4000-8000-000000000060","found":true,"nodes":[{"id":"60000000-0000-4000-8000-000000000060","kind":"beam"}],"edges":[]}""",
            "--id", Sa, "--path", Sa, "--direction", "dependents");
        Pin("self-loop: Sm -> Sm --kind depends_on with a self-loop: one node, no edges",
            """{"status":"succeeded","id":"61000000-0000-4000-8000-000000000061","kind":"beam","direction":"both","edge_kinds":["depends_on"],"closure":false,"path":"61000000-0000-4000-8000-000000000061","found":true,"nodes":[{"id":"61000000-0000-4000-8000-000000000061","kind":"beam"}],"edges":[]}""",
            "--id", Sm, "--path", Sm, "--kind", "depends_on");
        Pin("self-loop: Lone -> Lone (only a self-loop): one node, no edges",
            """{"status":"succeeded","id":"6f000000-0000-4000-8000-00000000006f","kind":"beam","direction":"both","edge_kinds":["bounds","depends_on","hosted_by","on_level"],"closure":false,"path":"6f000000-0000-4000-8000-00000000006f","found":true,"nodes":[{"id":"6f000000-0000-4000-8000-00000000006f","kind":"beam"}],"edges":[]}""",
            "--id", Lone, "--path", Lone);
        Pin("self-loop: Lone -> Sa: a self-loop leads nowhere, found false",
            """{"status":"succeeded","id":"6f000000-0000-4000-8000-00000000006f","kind":"beam","direction":"both","edge_kinds":["bounds","depends_on","hosted_by","on_level"],"closure":false,"path":"60000000-0000-4000-8000-000000000060","found":false,"nodes":[],"edges":[]}""",
            "--id", Lone, "--path", Sa);

        Pin("multi-edge: Dr -> Wl both: depends_on Wl->Dr before hosted_by Dr->Wl",
            """{"status":"succeeded","id":"71000000-0000-4000-8000-000000000071","kind":"door","direction":"both","edge_kinds":["bounds","depends_on","hosted_by","on_level"],"closure":false,"path":"70000000-0000-4000-8000-000000000070","found":true,"nodes":[{"id":"71000000-0000-4000-8000-000000000071","kind":"door"},{"id":"70000000-0000-4000-8000-000000000070","kind":"wall"}],"edges":[{"dependent":"70000000-0000-4000-8000-000000000070","prerequisite":"71000000-0000-4000-8000-000000000071","kind":"depends_on"}]}""",
            "--id", Dr, "--path", Wl);
        Pin("multi-edge: Dr -> Wl both --kind hosted_by: Dr->Wl",
            """{"status":"succeeded","id":"71000000-0000-4000-8000-000000000071","kind":"door","direction":"both","edge_kinds":["hosted_by"],"closure":false,"path":"70000000-0000-4000-8000-000000000070","found":true,"nodes":[{"id":"71000000-0000-4000-8000-000000000071","kind":"door"},{"id":"70000000-0000-4000-8000-000000000070","kind":"wall"}],"edges":[{"dependent":"71000000-0000-4000-8000-000000000071","prerequisite":"70000000-0000-4000-8000-000000000070","kind":"hosted_by"}]}""",
            "--id", Dr, "--path", Wl, "--kind", "hosted_by");
        Pin("multi-edge: Wl -> Dr both --kind hosted_by: Dr->Wl walked backwards",
            """{"status":"succeeded","id":"70000000-0000-4000-8000-000000000070","kind":"wall","direction":"both","edge_kinds":["hosted_by"],"closure":false,"path":"71000000-0000-4000-8000-000000000071","found":true,"nodes":[{"id":"70000000-0000-4000-8000-000000000070","kind":"wall"},{"id":"71000000-0000-4000-8000-000000000071","kind":"door"}],"edges":[{"dependent":"71000000-0000-4000-8000-000000000071","prerequisite":"70000000-0000-4000-8000-000000000070","kind":"hosted_by"}]}""",
            "--id", Wl, "--path", Dr, "--kind", "hosted_by");
        Pin("multi-edge: Wl -> Dr prerequisites --kind hosted_by: unreachable",
            """{"status":"succeeded","id":"70000000-0000-4000-8000-000000000070","kind":"wall","direction":"prerequisites","edge_kinds":["hosted_by"],"closure":false,"path":"71000000-0000-4000-8000-000000000071","found":false,"nodes":[],"edges":[]}""",
            "--id", Wl, "--path", Dr, "--direction", "prerequisites", "--kind", "hosted_by");
        Pin("multi-edge: Wl -> Dr dependents --kind depends_on: unreachable",
            """{"status":"succeeded","id":"70000000-0000-4000-8000-000000000070","kind":"wall","direction":"dependents","edge_kinds":["depends_on"],"closure":false,"path":"71000000-0000-4000-8000-000000000071","found":false,"nodes":[],"edges":[]}""",
            "--id", Wl, "--path", Dr, "--direction", "dependents", "--kind", "depends_on");
        Pin("multi-edge: Bm -> Lv both: depends_on Lv->Bm before on_level Bm->Lv",
            """{"status":"succeeded","id":"72000000-0000-4000-8000-000000000072","kind":"beam","direction":"both","edge_kinds":["bounds","depends_on","hosted_by","on_level"],"closure":false,"path":"73000000-0000-4000-8000-000000000073","found":true,"nodes":[{"id":"72000000-0000-4000-8000-000000000072","kind":"beam"},{"id":"73000000-0000-4000-8000-000000000073","kind":"level"}],"edges":[{"dependent":"73000000-0000-4000-8000-000000000073","prerequisite":"72000000-0000-4000-8000-000000000072","kind":"depends_on"}]}""",
            "--id", Bm, "--path", Lv);
        Pin("multi-edge: Bm -> Lv both --kind on_level: Bm->Lv",
            """{"status":"succeeded","id":"72000000-0000-4000-8000-000000000072","kind":"beam","direction":"both","edge_kinds":["on_level"],"closure":false,"path":"73000000-0000-4000-8000-000000000073","found":true,"nodes":[{"id":"72000000-0000-4000-8000-000000000072","kind":"beam"},{"id":"73000000-0000-4000-8000-000000000073","kind":"level"}],"edges":[{"dependent":"72000000-0000-4000-8000-000000000072","prerequisite":"73000000-0000-4000-8000-000000000073","kind":"on_level"}]}""",
            "--id", Bm, "--path", Lv, "--kind", "on_level");
        Pin("multi-edge: Bm -> Lv --kind on_level --kind depends_on: kinds printed ordinal, depends_on wins",
            """{"status":"succeeded","id":"72000000-0000-4000-8000-000000000072","kind":"beam","direction":"both","edge_kinds":["depends_on","on_level"],"closure":false,"path":"73000000-0000-4000-8000-000000000073","found":true,"nodes":[{"id":"72000000-0000-4000-8000-000000000072","kind":"beam"},{"id":"73000000-0000-4000-8000-000000000073","kind":"level"}],"edges":[{"dependent":"73000000-0000-4000-8000-000000000073","prerequisite":"72000000-0000-4000-8000-000000000072","kind":"depends_on"}]}""",
            "--id", Bm, "--path", Lv, "--kind", "on_level", "--kind", "depends_on");
        Pin("multi-edge: Bm -> Lv prerequisites: on_level Bm->Lv",
            """{"status":"succeeded","id":"72000000-0000-4000-8000-000000000072","kind":"beam","direction":"prerequisites","edge_kinds":["bounds","depends_on","hosted_by","on_level"],"closure":false,"path":"73000000-0000-4000-8000-000000000073","found":true,"nodes":[{"id":"72000000-0000-4000-8000-000000000072","kind":"beam"},{"id":"73000000-0000-4000-8000-000000000073","kind":"level"}],"edges":[{"dependent":"72000000-0000-4000-8000-000000000072","prerequisite":"73000000-0000-4000-8000-000000000073","kind":"on_level"}]}""",
            "--id", Bm, "--path", Lv, "--direction", "prerequisites");
        Pin("multi-edge: Rm -> Wl both: bounds Rm->Wl before depends_on Wl->Rm",
            """{"status":"succeeded","id":"74000000-0000-4000-8000-000000000074","kind":"room","direction":"both","edge_kinds":["bounds","depends_on","hosted_by","on_level"],"closure":false,"path":"70000000-0000-4000-8000-000000000070","found":true,"nodes":[{"id":"74000000-0000-4000-8000-000000000074","kind":"room"},{"id":"70000000-0000-4000-8000-000000000070","kind":"wall"}],"edges":[{"dependent":"74000000-0000-4000-8000-000000000074","prerequisite":"70000000-0000-4000-8000-000000000070","kind":"bounds"}]}""",
            "--id", Rm, "--path", Wl);
        Pin("multi-edge: Rm -> Wl both --kind depends_on: Wl->Rm",
            """{"status":"succeeded","id":"74000000-0000-4000-8000-000000000074","kind":"room","direction":"both","edge_kinds":["depends_on"],"closure":false,"path":"70000000-0000-4000-8000-000000000070","found":true,"nodes":[{"id":"74000000-0000-4000-8000-000000000074","kind":"room"},{"id":"70000000-0000-4000-8000-000000000070","kind":"wall"}],"edges":[{"dependent":"70000000-0000-4000-8000-000000000070","prerequisite":"74000000-0000-4000-8000-000000000074","kind":"depends_on"}]}""",
            "--id", Rm, "--path", Wl, "--kind", "depends_on");
        Pin("multi-edge: Dr -> Rm both: Wl->Dr depends_on then Rm->Wl bounds",
            """{"status":"succeeded","id":"71000000-0000-4000-8000-000000000071","kind":"door","direction":"both","edge_kinds":["bounds","depends_on","hosted_by","on_level"],"closure":false,"path":"74000000-0000-4000-8000-000000000074","found":true,"nodes":[{"id":"71000000-0000-4000-8000-000000000071","kind":"door"},{"id":"70000000-0000-4000-8000-000000000070","kind":"wall"},{"id":"74000000-0000-4000-8000-000000000074","kind":"room"}],"edges":[{"dependent":"70000000-0000-4000-8000-000000000070","prerequisite":"71000000-0000-4000-8000-000000000071","kind":"depends_on"},{"dependent":"74000000-0000-4000-8000-000000000074","prerequisite":"70000000-0000-4000-8000-000000000070","kind":"bounds"}]}""",
            "--id", Dr, "--path", Rm);
        Pin("multi-edge: Dr -> Rm --kind hosted_by --kind bounds: Dr->Wl hosted_by then Rm->Wl bounds",
            """{"status":"succeeded","id":"71000000-0000-4000-8000-000000000071","kind":"door","direction":"both","edge_kinds":["bounds","hosted_by"],"closure":false,"path":"74000000-0000-4000-8000-000000000074","found":true,"nodes":[{"id":"71000000-0000-4000-8000-000000000071","kind":"door"},{"id":"70000000-0000-4000-8000-000000000070","kind":"wall"},{"id":"74000000-0000-4000-8000-000000000074","kind":"room"}],"edges":[{"dependent":"71000000-0000-4000-8000-000000000071","prerequisite":"70000000-0000-4000-8000-000000000070","kind":"hosted_by"},{"dependent":"74000000-0000-4000-8000-000000000074","prerequisite":"70000000-0000-4000-8000-000000000070","kind":"bounds"}]}""",
            "--id", Dr, "--path", Rm, "--kind", "hosted_by", "--kind", "bounds");
        Pin("multi-edge: Dr -> Rm prerequisites: Dr->Wl hosted_by then Wl->Rm depends_on",
            """{"status":"succeeded","id":"71000000-0000-4000-8000-000000000071","kind":"door","direction":"prerequisites","edge_kinds":["bounds","depends_on","hosted_by","on_level"],"closure":false,"path":"74000000-0000-4000-8000-000000000074","found":true,"nodes":[{"id":"71000000-0000-4000-8000-000000000071","kind":"door"},{"id":"70000000-0000-4000-8000-000000000070","kind":"wall"},{"id":"74000000-0000-4000-8000-000000000074","kind":"room"}],"edges":[{"dependent":"71000000-0000-4000-8000-000000000071","prerequisite":"70000000-0000-4000-8000-000000000070","kind":"hosted_by"},{"dependent":"70000000-0000-4000-8000-000000000070","prerequisite":"74000000-0000-4000-8000-000000000074","kind":"depends_on"}]}""",
            "--id", Dr, "--path", Rm, "--direction", "prerequisites");
        Pin("multi-edge: Dr -> Rm --kind bounds: Dr has no bounds edge, unreachable",
            """{"status":"succeeded","id":"71000000-0000-4000-8000-000000000071","kind":"door","direction":"both","edge_kinds":["bounds"],"closure":false,"path":"74000000-0000-4000-8000-000000000074","found":false,"nodes":[],"edges":[]}""",
            "--id", Dr, "--path", Rm, "--kind", "bounds");

        Check(Directory.GetFileSystemEntries(cwd).Length == 0, "P2-88: the working directory gets no new file",
            string.Join(",", Directory.GetFileSystemEntries(cwd).Select(entry => Path.GetFileName(entry))));
        Check(File.ReadAllText(projectPath) == JsonSerializer.Serialize(project), "P2-88: the fixture project keeps its bytes");
    }
}
