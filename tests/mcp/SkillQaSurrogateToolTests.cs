using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

// P5-85: lone-surrogate strings in skill_qa arguments.
// Oracles:
//   1. The tools/list description names lone-surrogate strings among the -32602 skill_qa_usage problems (the full
//      description is pinned literally in tests/mcp/SkillQaRefusalToolTests.cs).
//   2. A tools/call whose project_path, skills_path or pack entry is a JSON string holding an unpaired UTF-16 surrogate
//      escape (high or low, alone or beside text) is answered with exactly the JSON-RPC response line
//      {"jsonrpc":"2.0","id":<id>,"error":{"code":-32602,"message":"invalid_params: skill_qa_usage: <argument> is not valid text"}}
//      (whole line pinned literally), in process and over the real Release Bim.Mcp.dll stdio; project_path is checked
//      before skills_path, skills_path before pack.
//   3. A valid surrogate pair is text: a pack id holding one reaches the verb (a skill_qa_pack_unknown tool result with
//      isError true), so the refusal is about unpaired surrogates only.
// Tool name, codes and texts are literals here (not the tool's constants).
internal static class SkillQaSurrogateToolTests
{
    const string Description = "a lone-surrogate string, whose detail is \"<argument> is not valid text\"";

    public static void Run(string root, Func<string, JsonObject> call, Func<string, string> mcpProcess, Action<bool, string> check)
    {
        void Check(bool condition, string name) => check(condition, "P5-85 skill_qa: " + name);
        try { Checks(root, call, mcpProcess, Check); }
        catch (Exception error) { Check(false, "oracle threw " + error.GetType().Name + ": " + error.Message); }
    }

    static void Checks(string root, Func<string, JsonObject> call, Func<string, string> mcpProcess, Action<bool, string> Check)
    {
        static string Short(string text) => text.Length > 700 ? text[..700] + "..." : text;
        static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);
        static string RawLine(int id, string arguments) => "{\"jsonrpc\":\"2.0\",\"id\":" + Id(id)
            + ",\"method\":\"tools/call\",\"params\":{\"name\":\"skill_qa\",\"arguments\":" + arguments + "}}";
        static string Refusal(int id, string argument) => "{\"jsonrpc\":\"2.0\",\"id\":" + Id(id)
            + ",\"error\":{\"code\":-32602,\"message\":\"invalid_params: skill_qa_usage: " + argument + " is not valid text\"}}";

        // ---- 1. description ----
        var listed = call("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\"}")["result"]!["tools"]!.AsArray();
        var tool = listed.SingleOrDefault(t => t?["name"]?.GetValue<string>() == "skill_qa");
        var description = tool?["description"]?.GetValue<string>() ?? "";
        Check(description.Contains("Usage problems are JSON-RPC -32602 invalid_params: skill_qa_usage (", StringComparison.Ordinal)
            && description.Contains(", " + Description + ");", StringComparison.Ordinal),
            "the description names lone-surrogate strings among the -32602 usage problems | " + description);

        // ---- 2. the exact refusals ----
        var example = Path.Combine(root, "examples", "after.json");
        var exampleBytes = File.ReadAllBytes(example);
        var project = JsonSerializer.Serialize(example);
        var skills = JsonSerializer.Serialize(Path.Combine(root, "skills"));
        var cases = new (string Label, string Arguments, string Argument)[]
        {
            ("a lone high surrogate project path", "{\"project_path\":\"\\ud800\"}", "project_path"),
            ("a lone low surrogate project path", "{\"project_path\":\"\\udc00\"}", "project_path"),
            ("a project path with a trailing lone high surrogate", "{\"project_path\":\"a.json\\ud83d\"}", "project_path"),
            ("a project path with reversed surrogates", "{\"project_path\":\"\\ude00\\ud83d.json\"}", "project_path"),
            ("a lone-surrogate project path before a lone-surrogate skills path and pack", "{\"project_path\":\"\\ud800\",\"skills_path\":\"\\ud800\",\"pack\":[\"\\ud800\"]}", "project_path"),
            ("a lone high surrogate skills path", "{\"project_path\":" + project + ",\"skills_path\":\"\\ud800\"}", "skills_path"),
            ("a lone-surrogate skills path before a lone-surrogate pack", "{\"project_path\":" + project + ",\"skills_path\":\"x\\udc00\",\"pack\":[\"\\ud800\"]}", "skills_path"),
            ("a lone high surrogate pack entry", "{\"project_path\":" + project + ",\"pack\":[\"\\ud800\"]}", "pack"),
            ("a lone low surrogate pack entry", "{\"project_path\":" + project + ",\"skills_path\":" + skills + ",\"pack\":[\"bim.qa\\udfff\"]}", "pack"),
            ("a lone surrogate in the second pack entry", "{\"project_path\":" + project + ",\"pack\":[\"bim.qa.element-basics\",\"\\udbff\"]}", "pack"),
        };
        var id = 8500;
        var stdin = new List<string>();
        var expected = new List<string>();
        foreach (var (label, arguments, argument) in cases)
        {
            var line = RawLine(++id, arguments);
            var response = call(line);
            Check(response.ToJsonString() == Refusal(id, argument),
                label + " is exactly " + Refusal(id, argument) + " | " + Short(response.ToJsonString()));
            stdin.Add(line);
            expected.Add(Refusal(id, argument));
        }

        // ---- 3. a valid surrogate pair is text ----
        {
            var response = call(RawLine(++id, "{\"project_path\":" + project + ",\"pack\":[\"xx.qa.\\ud83d\\ude00\"]}"));
            var text = response["result"]?["content"]?[0]?["text"]?.GetValue<string>() ?? "";
            Check(response["error"] is null && response["result"]?["isError"]?.GetValue<bool>() == true
                && text.StartsWith("{\"status\":\"failed\",\"code\":\"skill_qa_pack_unknown\"", StringComparison.Ordinal),
                "a pack id holding a valid surrogate pair reaches the verb (skill_qa_pack_unknown) | " + Short(response.ToJsonString()));
        }

        // ---- 2 over the real Release Bim.Mcp.dll stdio ----
        {
            var lines = mcpProcess(string.Concat(stdin.Select(l => l + "\n"))).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();
            Check(lines.Length == expected.Count, "the real Bim.Mcp.dll answers one line per lone-surrogate call | " + Short(string.Join(" / ", lines)));
            for (var i = 0; i < Math.Min(lines.Length, expected.Count); i++)
                Check(lines[i] == expected[i], "real server: " + cases[i].Label + " is exactly " + expected[i] + " | " + Short(lines[i]));
        }

        Check(File.ReadAllBytes(example).AsSpan().SequenceEqual(exampleBytes), "examples/after.json is unchanged");
    }
}
