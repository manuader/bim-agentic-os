using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bim.Core;

// P2-89: whole-text literal pins of successful MCP graph_query tools/call results. GraphQueryToolTests and
// GraphQueryPathToolTests compare the tool text with the CLI stdout (the same GraphQueryCommand.Query, so a change to
// the verb's output moves both sides); here every expected text is written out as a literal, so any change to the
// envelope's members, their order, the node/edge order or the path order fails.
// Fixture (written by this test, the E() builder of the other graph_query tests): L (level); W (wall) needs L (on_level);
// D (door) needs W (hosted_by); B (beam) needs D (depends_on); X (column) has no edges.
// P2-90 adds the kind filter with closure (prerequisites, dependents) and with path (unreachable through a filtered
// edge, and found along allowed kinds); kind values are given unsorted and printed sorted in edge_kinds.
// P2-91 adds path and closure with unsorted kinds, a B -> W path made unreachable by its kinds, and a duplicate kind
// (refused, JSON-RPC -32602, pinned whole after the success cases).
// Each case: a JSON-RPC result (no error), exactly the members content and isError, isError false, one content entry of
// type text whose text equals the literal. One case also goes through the real Release Bim.Mcp.dll over stdio.
internal static class GraphQueryLiteralToolTests
{
    const string L = "10000000-0000-4000-8000-000000000001";
    const string W = "20000000-0000-4000-8000-000000000002";
    const string D = "30000000-0000-4000-8000-000000000003";
    const string B = "40000000-0000-4000-8000-000000000004";
    const string X = "50000000-0000-4000-8000-000000000005";

    public static void Run(string work, Func<string, JsonObject> call, Func<string, string> mcpProcess, Action<bool, string> check)
    {
        void Check(bool condition, string name) => check(condition, "graph_query literal: " + name);
        try { Checks(work, call, mcpProcess, Check); }
        catch (Exception error) { Check(false, "oracle threw " + error.GetType().Name + ": " + error.Message); }
    }

    static Element E(string id, string kind, params string[] dependencies) =>
        new(Guid.Parse(id), kind, [0.0], dependencies.Select(Guid.Parse).ToArray(), new Provenance("graph-query-literal-tool-tests", "unit"));

    static void Checks(string work, Func<string, JsonObject> call, Func<string, string> mcpProcess, Action<bool, string> Check)
    {
        var fixtures = Path.Combine(work, "graph-query-literal-mcp", "fixtures");
        Directory.CreateDirectory(fixtures);
        var project = new Project(Guid.Parse("6c000000-0000-4000-8000-000000000089"), 1,
            [E(B, "beam", D), E(X, "column"), E(D, "door", W), E(W, "wall", L), E(L, "level")]);
        var projectPath = Path.Combine(fixtures, "project.json");
        File.WriteAllText(projectPath, JsonSerializer.Serialize(project), new UTF8Encoding(false));

        var id = 8900;
        string Line(JsonObject arguments) => new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = ++id, ["method"] = "tools/call",
            ["params"] = new JsonObject { ["name"] = "graph_query", ["arguments"] = arguments },
        }.ToJsonString();
        JsonObject A(params (string Key, JsonNode? Value)[] pairs)
        {
            var o = new JsonObject { ["project_path"] = projectPath };
            foreach (var (k, v) in pairs) o[k] = v;
            return o;
        }
        static JsonArray Kinds(params string[] kinds) => new(kinds.Select(k => (JsonNode?)JsonValue.Create(k)).ToArray());
        static string Short(string text) => text.Length > 900 ? text[..900] + "..." : text;

        void Pin(string label, JsonObject response, string expected)
        {
            var result = response["result"] as JsonObject;
            var content = result?["content"] as JsonArray;
            var entry = content is { Count: 1 } ? content[0] as JsonObject : null;
            var text = entry?["text"]?.GetValue<string>();
            Check(!response.ContainsKey("error") && result is not null && result.Count == 2 && content is not null && entry is not null
                && entry.Count == 2 && entry["type"]?.GetValue<string>() == "text"
                && result["isError"]?.GetValue<bool>() == false,
                label + ": a result of one text content entry, isError false | " + Short(response.ToJsonString()));
            Check(text == expected, label + ": the whole text is the literal | got " + Short(text ?? "<none>") + " | want " + Short(expected));
        }

        var cases = new (string Label, JsonObject Arguments, string Expected)[]
        {
            // (f) P2-91: path and closure with kinds given unsorted (edge_kinds printed sorted, the same literal as sorted
            // input), and a kinds set under which B -> W is unreachable (discriminates the found B -> W pin). First: the runner
            // stops at the first failure.
            ("B -> W, prerequisites path, kind on_level depends_on: unreachable (B -> W needs hosted_by)", A(("id", B), ("direction", "prerequisites"), ("path", W), ("kind", Kinds("on_level", "depends_on"))),
                """{"status":"succeeded","id":"40000000-0000-4000-8000-000000000004","kind":"beam","direction":"prerequisites","edge_kinds":["depends_on","on_level"],"closure":false,"path":"20000000-0000-4000-8000-000000000002","found":false,"nodes":[],"edges":[]}"""),
            ("B -> W, prerequisites path, kind hosted_by depends_on (unsorted)", A(("id", B), ("direction", "prerequisites"), ("path", W), ("kind", Kinds("hosted_by", "depends_on"))),
                """{"status":"succeeded","id":"40000000-0000-4000-8000-000000000004","kind":"beam","direction":"prerequisites","edge_kinds":["depends_on","hosted_by"],"closure":false,"path":"20000000-0000-4000-8000-000000000002","found":true,"nodes":[{"id":"40000000-0000-4000-8000-000000000004","kind":"beam"},{"id":"30000000-0000-4000-8000-000000000003","kind":"door"},{"id":"20000000-0000-4000-8000-000000000002","kind":"wall"}],"edges":[{"dependent":"40000000-0000-4000-8000-000000000004","prerequisite":"30000000-0000-4000-8000-000000000003","kind":"depends_on"},{"dependent":"30000000-0000-4000-8000-000000000003","prerequisite":"20000000-0000-4000-8000-000000000002","kind":"hosted_by"}]}"""),
            ("W -> B, dependents path, kind hosted_by depends_on (unsorted)", A(("id", W), ("direction", "dependents"), ("path", B), ("kind", Kinds("hosted_by", "depends_on"))),
                """{"status":"succeeded","id":"20000000-0000-4000-8000-000000000002","kind":"wall","direction":"dependents","edge_kinds":["depends_on","hosted_by"],"closure":false,"path":"40000000-0000-4000-8000-000000000004","found":true,"nodes":[{"id":"20000000-0000-4000-8000-000000000002","kind":"wall"},{"id":"30000000-0000-4000-8000-000000000003","kind":"door"},{"id":"40000000-0000-4000-8000-000000000004","kind":"beam"}],"edges":[{"dependent":"30000000-0000-4000-8000-000000000003","prerequisite":"20000000-0000-4000-8000-000000000002","kind":"hosted_by"},{"dependent":"40000000-0000-4000-8000-000000000004","prerequisite":"30000000-0000-4000-8000-000000000003","kind":"depends_on"}]}"""),
            ("D -> L, both path, kind on_level hosted_by depends_on (unsorted)", A(("id", D), ("path", L), ("kind", Kinds("on_level", "hosted_by", "depends_on"))),
                """{"status":"succeeded","id":"30000000-0000-4000-8000-000000000003","kind":"door","direction":"both","edge_kinds":["depends_on","hosted_by","on_level"],"closure":false,"path":"10000000-0000-4000-8000-000000000001","found":true,"nodes":[{"id":"30000000-0000-4000-8000-000000000003","kind":"door"},{"id":"20000000-0000-4000-8000-000000000002","kind":"wall"},{"id":"10000000-0000-4000-8000-000000000001","kind":"level"}],"edges":[{"dependent":"30000000-0000-4000-8000-000000000003","prerequisite":"20000000-0000-4000-8000-000000000002","kind":"hosted_by"},{"dependent":"20000000-0000-4000-8000-000000000002","prerequisite":"10000000-0000-4000-8000-000000000001","kind":"on_level"}]}"""),
            ("L, dependents closure, kind on_level depends_on hosted_by (unsorted)", A(("id", L), ("direction", "dependents"), ("closure", true), ("kind", Kinds("on_level", "depends_on", "hosted_by"))),
                """{"status":"succeeded","id":"10000000-0000-4000-8000-000000000001","kind":"level","direction":"dependents","edge_kinds":["depends_on","hosted_by","on_level"],"closure":true,"nodes":[{"id":"20000000-0000-4000-8000-000000000002","kind":"wall"},{"id":"30000000-0000-4000-8000-000000000003","kind":"door"},{"id":"40000000-0000-4000-8000-000000000004","kind":"beam"}]}"""),
            ("L, dependents closure, kind on_level depends_on (unsorted): D needs hosted_by", A(("id", L), ("direction", "dependents"), ("closure", true), ("kind", Kinds("on_level", "depends_on"))),
                """{"status":"succeeded","id":"10000000-0000-4000-8000-000000000001","kind":"level","direction":"dependents","edge_kinds":["depends_on","on_level"],"closure":true,"nodes":[{"id":"20000000-0000-4000-8000-000000000002","kind":"wall"}]}"""),
            // (e) P2-90: the kind filter combined with closure and with path (put first: the runner stops at the first failure)
            ("B, prerequisites closure, kind hosted_by depends_on", A(("id", B), ("direction", "prerequisites"), ("closure", true), ("kind", Kinds("hosted_by", "depends_on"))),
                """{"status":"succeeded","id":"40000000-0000-4000-8000-000000000004","kind":"beam","direction":"prerequisites","edge_kinds":["depends_on","hosted_by"],"closure":true,"nodes":[{"id":"20000000-0000-4000-8000-000000000002","kind":"wall"},{"id":"30000000-0000-4000-8000-000000000003","kind":"door"}]}"""),
            ("L, dependents closure, kind on_level hosted_by", A(("id", L), ("direction", "dependents"), ("closure", true), ("kind", Kinds("on_level", "hosted_by"))),
                """{"status":"succeeded","id":"10000000-0000-4000-8000-000000000001","kind":"level","direction":"dependents","edge_kinds":["hosted_by","on_level"],"closure":true,"nodes":[{"id":"20000000-0000-4000-8000-000000000002","kind":"wall"},{"id":"30000000-0000-4000-8000-000000000003","kind":"door"}]}"""),
            ("B -> L, prerequisites path, kind depends_on hosted_by: unreachable", A(("id", B), ("direction", "prerequisites"), ("path", L), ("kind", Kinds("depends_on", "hosted_by"))),
                """{"status":"succeeded","id":"40000000-0000-4000-8000-000000000004","kind":"beam","direction":"prerequisites","edge_kinds":["depends_on","hosted_by"],"closure":false,"path":"10000000-0000-4000-8000-000000000001","found":false,"nodes":[],"edges":[]}"""),
            ("B -> W, prerequisites path, kind depends_on hosted_by", A(("id", B), ("direction", "prerequisites"), ("path", W), ("kind", Kinds("depends_on", "hosted_by"))),
                """{"status":"succeeded","id":"40000000-0000-4000-8000-000000000004","kind":"beam","direction":"prerequisites","edge_kinds":["depends_on","hosted_by"],"closure":false,"path":"20000000-0000-4000-8000-000000000002","found":true,"nodes":[{"id":"40000000-0000-4000-8000-000000000004","kind":"beam"},{"id":"30000000-0000-4000-8000-000000000003","kind":"door"},{"id":"20000000-0000-4000-8000-000000000002","kind":"wall"}],"edges":[{"dependent":"40000000-0000-4000-8000-000000000004","prerequisite":"30000000-0000-4000-8000-000000000003","kind":"depends_on"},{"dependent":"30000000-0000-4000-8000-000000000003","prerequisite":"20000000-0000-4000-8000-000000000002","kind":"hosted_by"}]}"""),
            // (a) plain queries
            ("W, default direction both", A(("id", W)),
                """{"status":"succeeded","id":"20000000-0000-4000-8000-000000000002","kind":"wall","direction":"both","edge_kinds":["bounds","depends_on","hosted_by","on_level"],"closure":false,"nodes":[{"id":"10000000-0000-4000-8000-000000000001","kind":"level"},{"id":"30000000-0000-4000-8000-000000000003","kind":"door"}],"edges":[{"dependent":"20000000-0000-4000-8000-000000000002","prerequisite":"10000000-0000-4000-8000-000000000001","kind":"on_level"},{"dependent":"30000000-0000-4000-8000-000000000003","prerequisite":"20000000-0000-4000-8000-000000000002","kind":"hosted_by"}]}"""),
            ("W, kind hosted_by", A(("id", W), ("kind", Kinds("hosted_by"))),
                """{"status":"succeeded","id":"20000000-0000-4000-8000-000000000002","kind":"wall","direction":"both","edge_kinds":["hosted_by"],"closure":false,"nodes":[{"id":"30000000-0000-4000-8000-000000000003","kind":"door"}],"edges":[{"dependent":"30000000-0000-4000-8000-000000000003","prerequisite":"20000000-0000-4000-8000-000000000002","kind":"hosted_by"}]}"""),
            ("D, prerequisites", A(("id", D), ("direction", "prerequisites")),
                """{"status":"succeeded","id":"30000000-0000-4000-8000-000000000003","kind":"door","direction":"prerequisites","edge_kinds":["bounds","depends_on","hosted_by","on_level"],"closure":false,"nodes":[{"id":"20000000-0000-4000-8000-000000000002","kind":"wall"}],"edges":[{"dependent":"30000000-0000-4000-8000-000000000003","prerequisite":"20000000-0000-4000-8000-000000000002","kind":"hosted_by"}]}"""),
            // (b) closure true
            ("B, prerequisites closure", A(("id", B), ("direction", "prerequisites"), ("closure", true)),
                """{"status":"succeeded","id":"40000000-0000-4000-8000-000000000004","kind":"beam","direction":"prerequisites","edge_kinds":["bounds","depends_on","hosted_by","on_level"],"closure":true,"nodes":[{"id":"10000000-0000-4000-8000-000000000001","kind":"level"},{"id":"20000000-0000-4000-8000-000000000002","kind":"wall"},{"id":"30000000-0000-4000-8000-000000000003","kind":"door"}]}"""),
            ("L, dependents closure", A(("id", L), ("direction", "dependents"), ("closure", true)),
                """{"status":"succeeded","id":"10000000-0000-4000-8000-000000000001","kind":"level","direction":"dependents","edge_kinds":["bounds","depends_on","hosted_by","on_level"],"closure":true,"nodes":[{"id":"20000000-0000-4000-8000-000000000002","kind":"wall"},{"id":"30000000-0000-4000-8000-000000000003","kind":"door"},{"id":"40000000-0000-4000-8000-000000000004","kind":"beam"}]}"""),
            // (c) path queries
            ("B -> L, prerequisites path", A(("id", B), ("direction", "prerequisites"), ("path", L)),
                """{"status":"succeeded","id":"40000000-0000-4000-8000-000000000004","kind":"beam","direction":"prerequisites","edge_kinds":["bounds","depends_on","hosted_by","on_level"],"closure":false,"path":"10000000-0000-4000-8000-000000000001","found":true,"nodes":[{"id":"40000000-0000-4000-8000-000000000004","kind":"beam"},{"id":"30000000-0000-4000-8000-000000000003","kind":"door"},{"id":"20000000-0000-4000-8000-000000000002","kind":"wall"},{"id":"10000000-0000-4000-8000-000000000001","kind":"level"}],"edges":[{"dependent":"40000000-0000-4000-8000-000000000004","prerequisite":"30000000-0000-4000-8000-000000000003","kind":"depends_on"},{"dependent":"30000000-0000-4000-8000-000000000003","prerequisite":"20000000-0000-4000-8000-000000000002","kind":"hosted_by"},{"dependent":"20000000-0000-4000-8000-000000000002","prerequisite":"10000000-0000-4000-8000-000000000001","kind":"on_level"}]}"""),
            ("L -> B, dependents path", A(("id", L), ("direction", "dependents"), ("path", B)),
                """{"status":"succeeded","id":"10000000-0000-4000-8000-000000000001","kind":"level","direction":"dependents","edge_kinds":["bounds","depends_on","hosted_by","on_level"],"closure":false,"path":"40000000-0000-4000-8000-000000000004","found":true,"nodes":[{"id":"10000000-0000-4000-8000-000000000001","kind":"level"},{"id":"20000000-0000-4000-8000-000000000002","kind":"wall"},{"id":"30000000-0000-4000-8000-000000000003","kind":"door"},{"id":"40000000-0000-4000-8000-000000000004","kind":"beam"}],"edges":[{"dependent":"20000000-0000-4000-8000-000000000002","prerequisite":"10000000-0000-4000-8000-000000000001","kind":"on_level"},{"dependent":"30000000-0000-4000-8000-000000000003","prerequisite":"20000000-0000-4000-8000-000000000002","kind":"hosted_by"},{"dependent":"40000000-0000-4000-8000-000000000004","prerequisite":"30000000-0000-4000-8000-000000000003","kind":"depends_on"}]}"""),
            ("L -> D, both path (direction omitted)", A(("id", L), ("path", D)),
                """{"status":"succeeded","id":"10000000-0000-4000-8000-000000000001","kind":"level","direction":"both","edge_kinds":["bounds","depends_on","hosted_by","on_level"],"closure":false,"path":"30000000-0000-4000-8000-000000000003","found":true,"nodes":[{"id":"10000000-0000-4000-8000-000000000001","kind":"level"},{"id":"20000000-0000-4000-8000-000000000002","kind":"wall"},{"id":"30000000-0000-4000-8000-000000000003","kind":"door"}],"edges":[{"dependent":"20000000-0000-4000-8000-000000000002","prerequisite":"10000000-0000-4000-8000-000000000001","kind":"on_level"},{"dependent":"30000000-0000-4000-8000-000000000003","prerequisite":"20000000-0000-4000-8000-000000000002","kind":"hosted_by"}]}"""),
            ("L -> B, prerequisites path: unreachable", A(("id", L), ("direction", "prerequisites"), ("path", B)),
                """{"status":"succeeded","id":"10000000-0000-4000-8000-000000000001","kind":"level","direction":"prerequisites","edge_kinds":["bounds","depends_on","hosted_by","on_level"],"closure":false,"path":"40000000-0000-4000-8000-000000000004","found":false,"nodes":[],"edges":[]}"""),
            // (d) an id with no edges
            ("X, no edges", A(("id", X)),
                """{"status":"succeeded","id":"50000000-0000-4000-8000-000000000005","kind":"column","direction":"both","edge_kinds":["bounds","depends_on","hosted_by","on_level"],"closure":false,"nodes":[],"edges":[]}"""),
            ("X, no edges, closure", A(("id", X), ("closure", true)),
                """{"status":"succeeded","id":"50000000-0000-4000-8000-000000000005","kind":"column","direction":"both","edge_kinds":["bounds","depends_on","hosted_by","on_level"],"closure":true,"nodes":[]}"""),
            ("X -> X, the one-node path", A(("id", X), ("path", X)),
                """{"status":"succeeded","id":"50000000-0000-4000-8000-000000000005","kind":"column","direction":"both","edge_kinds":["bounds","depends_on","hosted_by","on_level"],"closure":false,"path":"50000000-0000-4000-8000-000000000005","found":true,"nodes":[{"id":"50000000-0000-4000-8000-000000000005","kind":"column"}],"edges":[]}"""),
        };
        foreach (var (label, arguments, expected) in cases) Pin(label, call(Line(arguments)), expected);
        // P2-91: a kind given twice (unsorted, with path and with closure) is not normalized away: the verb's parser refuses it,
        // so the tool answers JSON-RPC -32602, never a tool result. Pinned whole: exactly jsonrpc, id and error.
        void ErrorPin(string label, JsonObject response, string expected)
        {
            Check(response.Count == 3 && response["jsonrpc"]?.GetValue<string>() == "2.0" && response.ContainsKey("id") && !response.ContainsKey("result")
                && response["error"] is JsonObject error && error.ToJsonString() == expected,
                label + ": exactly a JSON-RPC error, the literal | got " + Short(response.ToJsonString()) + " | want " + Short(expected));
        }
        const string DuplicateHostedBy = """{"code":-32602,"message":"invalid_params: graph_query_usage: duplicate kind: hosted_by"}""";
        ErrorPin("B -> W, prerequisites path, kind hosted_by depends_on hosted_by: duplicate refused",
            call(Line(A(("id", B), ("direction", "prerequisites"), ("path", W), ("kind", Kinds("hosted_by", "depends_on", "hosted_by"))))), DuplicateHostedBy);
        ErrorPin("B, prerequisites closure, kind hosted_by depends_on hosted_by: duplicate refused",
            call(Line(A(("id", B), ("direction", "prerequisites"), ("closure", true), ("kind", Kinds("hosted_by", "depends_on", "hosted_by"))))), DuplicateHostedBy);

        // The real Release Bim.Mcp.dll over stdio: the prerequisites path, the same literal.
        var stdin = Line(A(("id", B), ("direction", "prerequisites"), ("path", L))) + "\n";
        var lines = mcpProcess(stdin).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();
        Check(lines.Length == 1, "the real Bim.Mcp.dll answers one line | " + Short(string.Join(" / ", lines)) + " | " + lines.Length.ToString(CultureInfo.InvariantCulture));
        if (lines.Length == 1)
            Pin("real server: B -> L, prerequisites path", JsonNode.Parse(lines[0])!.AsObject(), cases.First(c => c.Label == "B -> L, prerequisites path").Expected);
    }
}
