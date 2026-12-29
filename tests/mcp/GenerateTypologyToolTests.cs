using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Bim.Core;
using Bim.Generative;
using Bim.Mcp;

// P5-17 generate_typology: the read-only MCP face of the P7-14/P5-16 CLI verb `generate-typology request.json output.json`,
// built on the verb's own request parser and pipeline path (interfaces/cli/GenerateTypologyCommand.cs, linked into the
// server, no copied parser). Oracles:
//   1. On success the tool text is the canonical document: its UTF-8 bytes equal the file the real CLI process writes for the
//      same request file, and the in-process TypologyPipeline.Run / RunComposed serialization; the P5-12 pin eb8720c1... and
//      the P5-14/P5-15 composed pin a8c62da5... hold through the tool; skills / precedence / weights reach RunComposed.
//   2. Every refusal is isError and byte-equal to the CLI stdout line for the same request (input_*, request_invalid,
//      pack / skill unavailable, generate_typology_refused with the library's typed refusals).
//   3. It writes nothing (the request directory is unchanged; it takes no output path), and leaves the process exit code
//      and Console.Out untouched; tools/list labels it permission level read with readOnlyHint true only.
//   4. MCP-only path guard: generate_typology_path_invalid {detail request}; missing / mistyped / extra arguments are -32602.
//   5. The real Release Bim.Mcp.dll answers the same bytes over stdio.
//   6. Static: the tool calls GenerateTypologyCommand.Document and contains no parser, pipeline, pack lookup or file access
//      of its own; the MCP projects link the CLI source.
//   7. P7-19: "include":[] with a non-empty skills list is the tool text, CLI file and CLI stdout of the run without include;
//      a duplicate include member stays request_invalid (request.include) in three member orders.
//   8. P3-32: with a throwing or disposed stderr on Document's catch-all (and InternalRefusal) the in-process tool is
//      isError with the typed generate_typology_internal_error line, the diagnostic attempted once, nothing escapes.
//   9. P3-34: the real Release Bim.Mcp.dll process over stdio, the catch-all forced through a startup hook, with a stderr
//      pipe the reader closed or a throwing / disposed stderr: the typed isError text, the diagnostic attempted once; the
//      in-process disposed-StringWriter case counts its one attempt. P3-36: every process case runs through one launch helper
//      with a per-case and a total limit (case count asserted), a reader-side partial stdout, the closed-pipe fact per OS.
internal static class GenerateTypologyToolTests
{
    const string TypologyPack = "bim.typology.vivienda-unifamiliar";
    const string CodePack = "ar.caba.codigo-edificacion";
    const string CompactStyle = "bim.style.compact-modern";
    const string MasonryStyle = "bim.style.warm-masonry";
    const string Id = "00000000-0000-4000-8000-0000000007a7";
    // tests/cli/GenerateTypologyTests.cs: TypologyPipelineTests.PinnedAcceptedSha256 / PinnedSha256 (P5-12) and
    // TypologyPipelineManifestsTests.PinnedComposedSha256 (P5-14/P5-15).
    const string PinnedAcceptedSha256 = "eb8720c1a98a749048df6ac69f1794b965e833efc963eb9ddfe58db0ae886f4e";
    const string PinnedInfeasibleSha256 = "3a55177415f42f4d324cf3e4bd298223595c429006595a635aa12e9fb1a3d20b";
    const string PinnedComposedSha256 = "a8c62da59e0eee2d25af4d27bc37fcf2f67ae366e7e48446f1edfe3c87f7c0dd";

    public static void Run(string root, string work, string dotnet, string cliDll, Func<string, JsonObject> call, Func<string, string> mcpProcess, Action<bool, string> check)
    {
        void Check(bool condition, string name) => check(condition, "generate_typology: " + name);
        var scratch = Path.Combine(work, "generate-typology-mcp");
        var inputs = Path.Combine(scratch, "in");
        var outputs = Path.Combine(scratch, "cli-out");
        Directory.CreateDirectory(inputs);
        Directory.CreateDirectory(outputs);
        var counter = 0;
        string Next() => (++counter).ToString(CultureInfo.InvariantCulture);
        string Input(string name, string content)
        {
            var path = Path.Combine(inputs, Next() + "-" + name);
            File.WriteAllText(path, content, new UTF8Encoding(false));
            return path;
        }
        string Listing() => string.Join("\n", Directory.GetFileSystemEntries(inputs, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
            .Select(e => Path.GetRelativePath(inputs, e) + (File.Exists(e) ? ":" + Hex(File.ReadAllBytes(e)) + ":" + File.GetLastWriteTimeUtc(e).Ticks.ToString(CultureInfo.InvariantCulture) : "/")));
        static byte[] Utf8(string text) => new UTF8Encoding(false).GetBytes(text);
        static string Hex(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        static string Short(string text) => text.Length > 400 ? text[..400] + "..." : text;

        string Request(string packId, int family, double width, double depth, int alternatives, int seed, string extra = "") =>
            "{\"pack\":\"" + packId + "\",\"family_size\":" + family.ToString(CultureInfo.InvariantCulture) + ",\"lot\":{\"width_m\":" + width.ToString("R", CultureInfo.InvariantCulture)
            + ",\"depth_m\":" + depth.ToString("R", CultureInfo.InvariantCulture) + "},\"alternatives\":" + alternatives.ToString(CultureInfo.InvariantCulture)
            + ",\"seed\":" + seed.ToString(CultureInfo.InvariantCulture) + ",\"project_id\":\"" + Id + "\"" + extra + "}";
        static string Ids(params string[] ids) => "[" + string.Join(",", ids.Select(id => "\"" + id + "\"")) + "]";

        // The real CLI process with a fresh output path: (exit, stdout line, written bytes or null).
        (int Exit, string Out, byte[]? File) Cli(string requestPath)
        {
            var output = Path.Combine(outputs, Next() + "-out.json");
            var start = new ProcessStartInfo(dotnet) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = new UTF8Encoding(false) };
            start.ArgumentList.Add(cliDll);
            start.ArgumentList.Add("generate-typology");
            start.ArgumentList.Add(requestPath);
            start.ArgumentList.Add(output);
            using var process = Process.Start(start) ?? throw new Exception("CLI process did not start: " + dotnet);
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(180000))
            {
                // P3-40: contained as Server's (section 9): the process may exit, or the kill be denied, after the timeout.
                try { process.Kill(true); }
                catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                throw new Exception("CLI timed out: generate-typology " + requestPath);
            }
            process.WaitForExit();
            _ = stderr.Result;
            var text = stdout.Result;
            if (text.EndsWith('\n')) text = text[..^1];
            if (text.EndsWith('\r')) text = text[..^1];
            return (process.ExitCode, text, File.Exists(output) ? File.ReadAllBytes(output) : null);
        }
        string ToolLine(JsonObject arguments) => new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 17, ["method"] = "tools/call", ["params"] = new JsonObject { ["name"] = GenerateTypologyTool.Name, ["arguments"] = arguments } }.ToJsonString();
        JsonObject Tool(string requestPath) => call(ToolLine(new JsonObject { [GenerateTypologyTool.RequestParameter] = requestPath }));
        static string Text(JsonObject response) => response["result"]!["content"]![0]!["text"]!.GetValue<string>();
        static bool IsError(JsonObject response) => response["result"]!["isError"]!.GetValue<bool>();
        static int? ErrorCode(JsonObject response) => response["error"]?["code"]?.GetValue<int>();

        var exitBefore = Environment.ExitCode;
        // One MCP call: the response, with "nothing written, exit code and Console.Out untouched" checked around it.
        JsonObject Call(string label, string requestPath)
        {
            var before = Listing();
            var stdout = Console.Out;
            var response = Tool(requestPath);
            Check(Listing() == before && Environment.ExitCode == exitBefore && ReferenceEquals(Console.Out, stdout), label + ": writes nothing, exit code and Console.Out untouched");
            return response;
        }

        // ---- tools/list ----
        var listed = call(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 2, ["method"] = "tools/list" }.ToJsonString())["result"]!["tools"]!.AsArray();
        var tool = listed.SingleOrDefault(t => t!["name"]!.GetValue<string>() == "generate_typology");
        Check(tool is not null && tool["description"]!.GetValue<string>().Contains("generate-typology", StringComparison.Ordinal)
            && tool["description"]!.GetValue<string>().Contains("read-only", StringComparison.OrdinalIgnoreCase), "listed once, read-only, naming the CLI verb generate-typology");
        Check(tool!["_meta"]?["bim-agentic-os/permission_level"]?.GetValue<string>() == "read" && tool["annotations"]?["readOnlyHint"]?.GetValue<bool>() == true
            && tool["annotations"]!.AsObject().Count == 1, "lists _meta permission_level read and annotations readOnlyHint true only");
        Check(string.Join(",", tool["inputSchema"]!["required"]!.AsArray().Select(x => x!.GetValue<string>())) == "request_path" && tool["inputSchema"]!["properties"]!.AsObject().Count == 1
            && tool["inputSchema"]!["additionalProperties"]!.GetValue<bool>() == false, "schema: exactly request_path, required");

        // ---- 1. documents: CLI output file == tool text == in-process Run / RunComposed; pins ----
        SkillManifest Skill(string id) => SkillParser.Parse(File.ReadAllText(Path.Combine(root, "skills", id, "skill.json")));
        var pack = Skill(TypologyPack);
        var caba = Skill(CodePack);
        var compact = Skill(CompactStyle);
        var masonry = Skill(MasonryStyle);
        var options = new PrototypePipelineOptions(caba, Guid.Parse(Id));
        var request3 = new TypologyBriefRequest(3, new PrototypeLot(16, 16), 4, 0);
        var request4 = new TypologyBriefRequest(4, new PrototypeLot(12, 12), 6, 0);
        var tunedRequest = new TypologyBriefRequest(3, new PrototypeLot(16, 16), 4, 2, Weights: new ScoringWeights(0.5, 0.25, 0.15, 0.1, 0.1, 0.2));
        byte[] Document(TypologyPipelineResult result) => Utf8(TypologyPipelineSerializer.Serialize(result));
        byte[] Expect(string label, string requestText, byte[] library, string? pin = null)
        {
            var requestPath = Input("request.json", requestText);
            var response = Call(label, requestPath);
            var cli = Cli(requestPath);
            var text = Utf8(Text(response));
            Check(!IsError(response) && text.SequenceEqual(library), label + ": the text is the in-process pipeline document byte for byte | " + Short(Text(response)));
            Check(cli.Exit == 0 && cli.File is not null && text.SequenceEqual(cli.File), label + ": the text is byte-equal to the CLI output file | exit " + cli.Exit.ToString(CultureInfo.InvariantCulture) + " " + Short(cli.Out));
            if (pin is not null) Check(Hex(text) == pin, label + ": the pinned SHA-256 " + pin[..8] + "... | " + Hex(text));
            return text;
        }
        var accepted = Expect("family 3 on 16 x 16 (TypologyPipeline.Run)", Request(TypologyPack, 3, 16, 16, 4, 0), Document(TypologyPipeline.Run(pack, request3, options)), PinnedAcceptedSha256);
        Expect("family 4 on 12 x 12, infeasible (a result, not an error)", Request(TypologyPack, 4, 12, 12, 6, 0), Document(TypologyPipeline.Run(pack, request4, options)), PinnedInfeasibleSha256);
        var reordered = Expect("member order, whitespace, -0 and weights {}", "{\n \"project_id\": \"" + Id + "\", \"seed\": -0, \"alternatives\": 4,\n \"lot\": {\"depth_m\": 16, \"width_m\": 16.0},"
            + " \"weights\": {}, \"family_size\": 3, \"pack\": \"" + TypologyPack + "\"\n}\n", Document(TypologyPipeline.Run(pack, request3, options)));
        Check(reordered.SequenceEqual(accepted), "the reordered request gives the family-3 bytes");
        Expect("partial weights and another seed", Request(TypologyPack, 3, 16, 16, 4, 2, ",\"weights\":{\"compliance\":0.2,\"area_fit\":0.5}"), Document(TypologyPipeline.Run(pack, tunedRequest, options)));
        var composed = Expect("\"skills\":[] (TypologyPipeline.RunComposed, CABA + typology)", Request(TypologyPack, 3, 16, 16, 4, 0, ",\"skills\":[]"),
            Document(TypologyPipeline.RunComposed(pack, request3, options, Array.Empty<SkillManifest>(), null)), PinnedComposedSha256);
        Check(!composed.SequenceEqual(accepted), "the composed document differs from the P7-14 one (composed mode really reached)");
        Expect("precedence alone selects composed mode", Request(TypologyPack, 3, 16, 16, 4, 0, ",\"precedence\":" + Ids(TypologyPack, CodePack)),
            Document(TypologyPipeline.RunComposed(pack, request3, options, null, new[] { TypologyPack, CodePack })), PinnedComposedSha256);
        Expect("skills and precedence with tuned weights", Request(TypologyPack, 3, 16, 16, 4, 2, ",\"weights\":{\"compliance\":0.2,\"area_fit\":0.5},\"precedence\":"
            + Ids(CompactStyle, TypologyPack) + ",\"skills\":" + Ids(CompactStyle)), Document(TypologyPipeline.RunComposed(pack, tunedRequest, options, new[] { compact }, new[] { CompactStyle, TypologyPack })));
        Expect("an extra style pack on the family-4 lot", Request(TypologyPack, 4, 12, 12, 6, 0, ",\"skills\":" + Ids(CompactStyle)),
            Document(TypologyPipeline.RunComposed(pack, request4, options, new[] { compact }, null)));
        // P7-16: include and code_pack reach TypologyPipeline.Run through the shared parser.
        var exampleCode = Skill("xx.example.codigo-ejemplo");
        var includeCode = Expect("include [study] with code_pack xx.example.codigo-ejemplo (P7-16)",
            Request(TypologyPack, 3, 16, 16, 4, 0, ",\"include\":" + Ids("study") + ",\"code_pack\":\"xx.example.codigo-ejemplo\""),
            Document(TypologyPipeline.Run(pack, new TypologyBriefRequest(3, new PrototypeLot(16, 16), 4, 0, new[] { "study" }), new PrototypePipelineOptions(exampleCode, Guid.Parse(Id)))));
        Check(!includeCode.SequenceEqual(accepted), "the include + code_pack document differs from the P7-14 one (both members really reached)");
        // P7-18: "include":[] is the absent member through the shared parser (plain and composed pins).
        var includeEmpty = Expect("\"include\":[] is the absent member (P7-18)", Request(TypologyPack, 3, 16, 16, 4, 0, ",\"include\":[]"),
            Document(TypologyPipeline.Run(pack, request3, options)), PinnedAcceptedSha256);
        Check(includeEmpty.SequenceEqual(accepted), "\"include\":[] gives the P7-14 family-3 document");
        Expect("\"include\":[] on the infeasible family-4 lot (P7-18)", Request(TypologyPack, 4, 12, 12, 6, 0, ",\"include\":[]"),
            Document(TypologyPipeline.Run(pack, request4, options)), PinnedInfeasibleSha256);
        Expect("\"include\":[] with \"skills\":[] (P7-18)", Request(TypologyPack, 3, 16, 16, 4, 0, ",\"include\":[],\"skills\":[]"),
            Document(TypologyPipeline.RunComposed(pack, request3, options, Array.Empty<SkillManifest>(), null)), PinnedComposedSha256);
        // P7-19: "include":[] with a NON-EMPTY skills list: the tool text equals the text without include, the in-process
        // RunComposed with Include absent and the CLI output file; the CLI stdout of both requests is the same line. In process
        // Include: [] is recorded and differs, so only the shared parser's normalisation makes them equal.
        foreach (var (label, absentExtra, emptyExtra, request, extras, precedence, skillIds) in new (string, string, string, TypologyBriefRequest, SkillManifest[], string[]?, string[])[]
        {
            ("skills [compact-modern] on family 3", ",\"skills\":" + Ids(CompactStyle), ",\"skills\":" + Ids(CompactStyle) + ",\"include\":[]",
                request3, new[] { compact }, null, new[] { CompactStyle }),
            ("include [] before skills [compact-modern] on the family-4 lot", ",\"skills\":" + Ids(CompactStyle), ",\"include\":[],\"skills\":" + Ids(CompactStyle),
                request4, new[] { compact }, null, new[] { CompactStyle }),
            ("skills naming the code and typology packs", ",\"skills\":" + Ids(CodePack, TypologyPack), ",\"skills\":" + Ids(CodePack, TypologyPack) + ",\"include\":[]",
                request3, new[] { caba, pack }, null, new[] { CodePack, TypologyPack }),
            ("skills [compact-modern], precedence and tuned weights", ",\"weights\":{\"compliance\":0.2,\"area_fit\":0.5},\"precedence\":" + Ids(CompactStyle, TypologyPack) + ",\"skills\":" + Ids(CompactStyle),
                ",\"weights\":{\"compliance\":0.2,\"area_fit\":0.5},\"precedence\":" + Ids(CompactStyle, TypologyPack) + ",\"include\":[],\"skills\":" + Ids(CompactStyle),
                tunedRequest, new[] { compact }, new[] { CompactStyle, TypologyPack }, new[] { CompactStyle }),
        })
        {
            var lot = request.Lot;
            string RequestText(string extra) => Request(TypologyPack, request.FamilySize, lot.WidthMetres, lot.DepthMetres, request.Alternatives, request.Seed, extra);
            var library = TypologyPipeline.RunComposed(pack, request, options, extras, precedence);
            var emptyLibrary = TypologyPipeline.RunComposed(pack, request with { Include = Array.Empty<string>() }, options, extras, precedence);
            Check(library.Status != PrototypePipelineStatus.Refused && !Document(emptyLibrary).SequenceEqual(Document(library)),
                label + ": fixture: a result, and in process Include: [] differs from the absent member (P7-19)");
            var absentText = RequestText(absentExtra);
            var emptyText = RequestText(emptyExtra);
            var absentDocument = Expect(label + " without include (P7-19)", absentText, Document(library));
            var emptyDocument = Expect(label + " with \"include\":[] (P7-19)", emptyText, Document(library));
            Check(emptyDocument.SequenceEqual(absentDocument), label + ": the \"include\":[] tool text is the text without include byte for byte (P7-19)");
            var absentCli = Cli(Input("p7-19-absent.json", absentText));
            var emptyCli = Cli(Input("p7-19-empty.json", emptyText));
            Check(absentCli.Exit == 0 && emptyCli.Exit == 0 && emptyCli.Out == absentCli.Out && absentCli.File is not null && emptyCli.File is not null
                && emptyCli.File.SequenceEqual(absentCli.File) && absentCli.Out.Contains("\"skills\":" + Ids(skillIds), StringComparison.Ordinal),
                label + ": the CLI file and stdout are the same with and without \"include\":[] (P7-19) | " + Short(absentCli.Out) + " / " + Short(emptyCli.Out));
        }

        // ---- 2. refusals: isError, byte-equal to the CLI stdout line, no CLI file ----
        string Refused(string label, string requestPath, string? expected = null)
        {
            var response = Call(label, requestPath);
            var cli = Cli(requestPath);
            Check(IsError(response) && cli.Exit == 1 && cli.File is null && Text(response) == cli.Out && (expected is null || cli.Out == expected),
                "refuses " + label + " byte-equal to the CLI envelope | " + Short(Text(response)) + " / " + Short(cli.Out));
            return Text(response);
        }
        static string Code(string code, string? detail = null) => detail is null ? JsonSerializer.Serialize(new { status = "failed", code }) : JsonSerializer.Serialize(new { status = "failed", code, detail });
        static string RefusedEnvelope(TypologyPipelineResult result) =>
            JsonSerializer.Serialize(new { status = "failed", code = "generate_typology_refused", refusals = result.Refusals.Select(r => new { code = r.Code, subject = r.Subject, detail = r.Detail }) });
        Refused("malformed JSON", Input("bad.json", "{"), Code("generate_typology_request_invalid", "json"));
        Refused("an unknown member", Input("unknown.json", Request(TypologyPack, 3, 16, 16, 4, 0, ",\"revision\":0")), Code("generate_typology_request_invalid", "request.revision"));
        Refused("a missing pack", Input("no-pack.json", "{\"family_size\":3}"), Code("generate_typology_request_invalid", "pack"));
        Refused("skills that is not an array", Input("skills-object.json", Request(TypologyPack, 3, 16, 16, 4, 0, ",\"skills\":{}")), Code("generate_typology_request_invalid", "skills"));
        Refused("a malformed precedence entry", Input("precedence-bad.json", Request(TypologyPack, 3, 16, 16, 4, 0, ",\"precedence\":[\"" + TypologyPack + "\",\"Not An Id\"]")),
            Code("generate_typology_request_invalid", "precedence[1]"));
        Refused("65 skills (over the limit)", Input("skills-65.json", Request(TypologyPack, 3, 16, 16, 4, 0, ",\"skills\":" + Ids(Enumerable.Repeat(CompactStyle, 65).ToArray()))),
            Code("generate_typology_request_invalid", "skills"));
        // P7-19: a duplicate include member stays request_invalid with a non-empty skills list.
        Refused("a duplicate empty include member with skills (P7-19)", Input("include-duplicate.json", Request(TypologyPack, 3, 16, 16, 4, 0, ",\"skills\":" + Ids(CompactStyle) + ",\"include\":[],\"include\":[]")),
            Code("generate_typology_request_invalid", "request.include"));
        Refused("a duplicate include member ([study] then []) with skills (P7-19)", Input("include-duplicate-2.json",
            Request(TypologyPack, 3, 16, 16, 4, 0, ",\"skills\":" + Ids(CompactStyle) + ",\"include\":[\"study\"],\"include\":[]")), Code("generate_typology_request_invalid", "request.include"));
        Refused("a duplicate include member ([] then [study]) before skills (P7-19)", Input("include-duplicate-3.json",
            Request(TypologyPack, 3, 16, 16, 4, 0, ",\"include\":[],\"include\":[\"study\"],\"skills\":" + Ids(CompactStyle))), Code("generate_typology_request_invalid", "request.include"));
        Refused("a code_pack that is not a code skill (P7-16)", Input("code-pack-kind.json", Request(TypologyPack, 3, 16, 16, 4, 0, ",\"code_pack\":\"" + CompactStyle + "\"")),
            Code("generate_typology_code_pack_invalid", "kind"));
        Refused("an unknown typology pack", Input("unknown-pack.json", Request("xx.no-such.pack", 3, 16, 16, 4, 0)), Code("generate_typology_pack_unavailable", "input_not_found"));
        Refused("an unknown extra skill", Input("unknown-skill.json", Request(TypologyPack, 3, 16, 16, 4, 0, ",\"skills\":" + Ids(CompactStyle, "xx.no-such.skill"))),
            JsonSerializer.Serialize(new { status = "failed", code = "generate_typology_skill_unavailable", detail = "input_not_found", skill = "xx.no-such.skill" }));
        var conflict = TypologyPipeline.RunComposed(pack, request3, options, new[] { compact, masonry }, null);
        Check(conflict.Status == PrototypePipelineStatus.Refused && conflict.Refusals.Any(r => r.Code == SkillCodes.SkillConflict), "fixture: two style packs conflict in process (skill_conflict)");
        Refused("two conflicting style packs (resolution refusal)", Input("conflict.json", Request(TypologyPack, 3, 16, 16, 4, 0, ",\"skills\":" + Ids(CompactStyle, MasonryStyle))), RefusedEnvelope(conflict));
        var unknownPrecedence = TypologyPipeline.RunComposed(pack, request3, options, null, new[] { "xx.no-such.skill" });
        Refused("a precedence entry that is not a composed skill", Input("precedence-unknown.json", Request(TypologyPack, 3, 16, 16, 4, 0, ",\"precedence\":" + Ids("xx.no-such.skill"))),
            RefusedEnvelope(unknownPrecedence));
        Check(unknownPrecedence.Refusals.Any(r => r.Code == SkillCodes.PrecedenceUnknown), "fixture: the unknown precedence entry is precedence_unknown in process");
        var family0 = TypologyPipeline.Run(pack, new TypologyBriefRequest(0, new PrototypeLot(16, 16), 4, 0), options);
        Check(family0.Status == PrototypePipelineStatus.Refused, "fixture: family size 0 is refused in process");
        Refused("family size 0 (pipeline refusal)", Input("family-0.json", Request(TypologyPack, 0, 16, 16, 4, 0)), RefusedEnvelope(family0));
        Refused("a missing request file", Path.Combine(inputs, "absent.json"), Code("input_not_found"));
        Check(!File.Exists(Path.Combine(inputs, "absent.json")), "creates no missing request");
        var directory = Path.Combine(inputs, Next() + "-a-directory.json");
        Directory.CreateDirectory(directory);
        Refused("a directory as request", directory, Code("input_not_regular_file"));
        Refused("a request over the 8 MiB input cap", Input("huge.json", new string(' ', 8 * 1024 * 1024 + 1)), Code("input_too_large"));

        // ---- 4. MCP-only path guard and argument errors ----
        var pathInvalid = Code(GenerateTypologyTool.PathInvalid, "request");
        Check(GenerateTypologyTool.PathInvalid == "generate_typology_path_invalid", "the MCP-only path refusal code is generate_typology_path_invalid");
        foreach (var (label, bad) in new[] { ("empty", ""), ("blank", "   "), ("with NUL", "a\0b"), ("of 5000 characters", new string('x', 5000)) })
        {
            var response = Call("request_path " + label, bad);
            Check(IsError(response) && Text(response) == pathInvalid, "refuses a request_path " + label + " as generate_typology_path_invalid | " + Short(Text(response)));
        }
        var surrogate = call("{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"tools/call\",\"params\":{\"name\":\"generate_typology\",\"arguments\":{\"request_path\":\"\\ud800\"}}}");
        Check(IsError(surrogate) && Text(surrogate) == pathInvalid && Environment.ExitCode == exitBefore, "a lone-surrogate request_path is generate_typology_path_invalid, never a crash | " + Short(Text(surrogate)));
        var okRequest = Input("ok.json", Request(TypologyPack, 3, 16, 16, 4, 0));
        Check(ErrorCode(call(ToolLine(new JsonObject()))) == -32602, "without request_path returns -32602");
        Check(ErrorCode(call(ToolLine(new JsonObject { ["request_path"] = 1 }))) == -32602, "a non-string request_path returns -32602");
        Check(ErrorCode(call(ToolLine(new JsonObject { ["request_path"] = okRequest, ["output_path"] = Path.Combine(inputs, "never.json") }))) == -32602 && !File.Exists(Path.Combine(inputs, "never.json")),
            "takes no output_path (-32602): it never writes a file");
        Check(ErrorCode(call(ToolLine(new JsonObject { ["request"] = JsonNode.Parse(Request(TypologyPack, 3, 16, 16, 4, 0)) }))) == -32602, "takes no inline request object (-32602)");

        // ---- 5. the real Release Bim.Mcp.dll over stdio ----
        var composedRequest = Input("process.json", Request(TypologyPack, 3, 16, 16, 4, 0, ",\"skills\":[]"));
        var processOut = mcpProcess(ToolLine(new JsonObject { ["request_path"] = composedRequest }) + "\n");
        var processResponse = JsonNode.Parse(processOut.Split('\n')[0])!.AsObject();
        Check(!IsError(processResponse) && Utf8(Text(processResponse)).SequenceEqual(composed) && Hex(Utf8(Text(processResponse))) == PinnedComposedSha256,
            "the real Bim.Mcp.dll process returns the composed pin a8c62da5... (packs found from the server binary) | " + Short(processOut));

        // ---- 6. static: the shared parser, linked, not copied ----
        // Comments stripped: /* */ blocks first, then // to end of line.
        static string CodeOf(string text) => string.Join("\n", Regex.Replace(text, @"/\*.*?\*/", "", RegexOptions.Singleline).Split('\n')
            .Select(line => { var at = line.IndexOf("//", StringComparison.Ordinal); return at < 0 ? line : line[..at]; }));
        var toolPath = Path.Combine(root, "interfaces", "mcp", "GenerateTypologyTool.cs");
        Check(File.Exists(toolPath), "interfaces/mcp/GenerateTypologyTool.cs exists");
        var toolCode = CodeOf(File.ReadAllText(toolPath));
        Check(toolCode.Contains("GenerateTypologyCommand.Document(", StringComparison.Ordinal), "the tool runs the CLI verb's shared GenerateTypologyCommand.Document");
        var inlined = new[] { "JsonDocument", "Utf8JsonReader", "\"family_size\"", "\"skills\"", "\"precedence\"", "\"weights\"", "TypologyPipeline", "TypologyBriefRequest", "ScoringWeights",
            "SkillPackLookup", "SkillParser", "SkillResolver", "BoundedInput", "File.", "FileStream", "Directory.", "GltfExporter", "Console.SetOut" }
            .Where(api => toolCode.Contains(api, StringComparison.Ordinal)).ToArray();
        Check(inlined.Length == 0, "the tool inlines no request parser, pipeline, pack lookup, file access or Console capture [" + string.Join(", ", inlined) + "]");
        var owners = Directory.GetFiles(Path.Combine(root, "interfaces", "mcp"), "*.cs")
            .Where(f => new[] { "\"family_size\"", "TypologyPipeline.", "TypologyBriefRequest(" }.Any(api => CodeOf(File.ReadAllText(f)).Contains(api, StringComparison.Ordinal)))
            .Select(f => Path.GetFileName(f)).ToArray();
        Check(owners.Length == 0, "no interfaces/mcp source parses a typology request or runs the pipeline itself [" + string.Join(", ", owners) + "]");
        // P4-26: Execute (the verb's Generate(ReadRequest(...)) call) lives in the CLI-only write part GenerateTypologyWrite.cs.
        var commandCode = CodeOf(File.ReadAllText(Path.Combine(root, "interfaces", "cli", "GenerateTypologyCommand.cs")) + "\n"
            + File.ReadAllText(Path.Combine(root, "interfaces", "cli", "GenerateTypologyWrite.cs")));
        Check(Regex.Matches(commandCode, @"Generate\(ReadRequest\(").Count == 2 && Regex.Matches(commandCode, @"\bParse\(text\)").Count == 1,
            "the CLI verb and Document share one path: both call Generate(ReadRequest(...)), and the request is parsed in one place");
        foreach (var project in new[] { Path.Combine(root, "interfaces", "mcp", "Bim.Mcp.csproj"), Path.Combine(root, "tests", "mcp", "Bim.Mcp.Tests.csproj") })
        {
            var projectDir = Path.GetDirectoryName(project)!;
            var shared = Path.GetFullPath(Path.Combine(root, "interfaces", "cli", "GenerateTypologyCommand.cs"));
            var linked = System.Xml.Linq.XDocument.Load(project).Descendants().Where(e => e.Name.LocalName == "Compile")
                .Select(e => (string?)e.Attribute("Include")).Where(include => include is not null)
                .Any(include => string.Equals(Path.GetFullPath(Path.Combine(projectDir, include!.Replace('\\', '/').Replace('/', Path.DirectorySeparatorChar))), shared,
                    OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));
            Check(linked, Path.GetFileName(project) + " compiles interfaces/cli/GenerateTypologyCommand.cs (shared source, not a copy)");
        }

        // ---- 8. P3-32: a throwing stderr on Document's catch-all, through the in-process server ----
        ThrowingStderrRun(work, call, check);

        // ---- 9. P3-34: the same over stdio from the real Release Bim.Mcp.dll process, and the disposed stderr's attempt ----
        StdioStderrRun(root, work, dotnet, call, check);
    }

    // P3-32: the in-process McpServer (Program.cs's server.Handle) runs generate_typology while Console.Error throws on the
    // diagnostic. Document's own catch-all (UnguardedWorkProbe, the parse / pack-load stretch) and the guarded block's
    // InternalRefusal (GuardedWorkProbe) are forced with stderr a RejectingWriter (IOException, non-IO
    // InvalidOperationException, ObjectDisposedException; attempts counted) or a disposed StringWriter: the response is a
    // tools/call result (no JSON-RPC error, nothing escapes Handle), isError true, the text exactly the typed
    // generate_typology_internal_error line (IntentPlan.Internal("generate-typology", e).Line, never McpServer's generic
    // Failed carrying the stderr or original exception message), the diagnostic attempted exactly once, stdout never
    // written, the exit code untouched; Console and both seams restored in finally. Controls: an accepting stderr gets the
    // diagnostic once with the same text; with the seams reset the next call answers the P5-12 pinned success bytes.
    static void ThrowingStderrRun(string work, Func<string, JsonObject> call, Action<bool, string> check)
    {
        void Check(bool condition, string name) => check(condition, "generate_typology P3-32 throwing stderr: " + name);
        static string Short(string text) => text.Length > 400 ? text[..400] + "..." : text;
        static string Hex(string text) => Convert.ToHexString(SHA256.HashData(new UTF8Encoding(false).GetBytes(text))).ToLowerInvariant();
        static string? TextOf(JsonObject? response) => response?["result"]?["content"]?[0]?["text"]?.GetValue<string>();
        static bool? IsErrorOf(JsonObject? response) => response?["result"]?["isError"]?.GetValue<bool>();
        var nl = Environment.NewLine;
        var scratch = Path.Combine(work, "p3-32-generate-typology-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        try
        {
            var requestPath = Path.Combine(scratch, "request.json");
            File.WriteAllText(requestPath, "{\"pack\":\"" + TypologyPack + "\",\"family_size\":3,\"lot\":{\"width_m\":16,\"depth_m\":16},\"alternatives\":4,\"seed\":0,\"project_id\":\"" + Id + "\"}", new UTF8Encoding(false));
            var line = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 32, ["method"] = "tools/call",
                ["params"] = new JsonObject { ["name"] = GenerateTypologyTool.Name, ["arguments"] = new JsonObject { [GenerateTypologyTool.RequestParameter] = requestPath } } }.ToJsonString();
            bool SeamsNull() => Bim.Cli.GenerateTypologyCommand.UnguardedWorkProbe is null && Bim.Cli.GenerateTypologyCommand.GuardedWorkProbe is null;
            Check(SeamsNull(), "fixture: the generate_typology unguarded and guarded test seams are null unless a test sets them");
            var baseline = call(line);
            Check(IsErrorOf(baseline) == false && TextOf(baseline) is { } baseText && Hex(baseText) == PinnedAcceptedSha256,
                "fixture: with the seams unset the tool answers the P5-12 pinned document | " + Short(TextOf(baseline) ?? baseline.ToJsonString()));

            var failure = new InvalidOperationException("boom generate_typology P3-32 original");
            var envelope = Bim.Cli.IntentPlan.Internal("generate-typology", failure);
            Check(envelope.Line == "{\"status\":\"failed\",\"code\":\"generate_typology_internal_error\"}"
                && envelope.Diagnostic == "generate-typology internal error: System.InvalidOperationException: boom generate_typology P3-32 original",
                "fixture: IntentPlan.Internal(\"generate-typology\", e) is the literal typed line and diagnostic | " + envelope.Line + " / " + envelope.Diagnostic);
            const string StderrMessage = "p3-32 stderr rejects the diagnostic";

            // One tools/call with Console.Out / Console.Error replaced and the seams set; all restored in finally.
            (JsonObject? Response, Exception? Escaped, string Stdout, int Exit, bool Restored) Forced(TextWriter stderr, Action? before, Action? guardedWork)
            {
                var stdout = new StringWriter(CultureInfo.InvariantCulture);
                var savedOut = Console.Out;
                var savedErr = Console.Error;
                var savedExit = Environment.ExitCode;
                JsonObject? response = null;
                Exception? escaped = null;
                int exit;
                try
                {
                    Console.SetOut(stdout);
                    Console.SetError(stderr);
                    Bim.Cli.GenerateTypologyCommand.UnguardedWorkProbe = before;
                    Bim.Cli.GenerateTypologyCommand.GuardedWorkProbe = guardedWork;
                    try { response = call(line); }
                    catch (Exception error) { escaped = error; }
                    finally
                    {
                        Bim.Cli.GenerateTypologyCommand.UnguardedWorkProbe = null;
                        Bim.Cli.GenerateTypologyCommand.GuardedWorkProbe = null;
                    }
                    exit = Environment.ExitCode;
                }
                finally
                {
                    Console.SetOut(savedOut);
                    Console.SetError(savedErr);
                    Environment.ExitCode = savedExit;
                }
                var restored = ReferenceEquals(Console.Out, savedOut) && ReferenceEquals(Console.Error, savedErr) && Environment.ExitCode == savedExit && SeamsNull();
                return (response, escaped, stdout.ToString(), exit - savedExit, restored);
            }
            string D((JsonObject? Response, Exception? Escaped, string Stdout, int Exit, bool Restored) r) =>
                "response " + Short(r.Response?.ToJsonString() ?? "<none>") + " escaped " + (r.Escaped is { } e ? e.GetType().FullName + ": " + e.Message : "nothing")
                + " stdout [" + Short(r.Stdout) + "] exit delta " + r.Exit.ToString(CultureInfo.InvariantCulture) + " restored " + r.Restored;
            // A tools/call result (not a JSON-RPC error), isError, exactly the typed line, no exception message in it.
            bool Typed((JsonObject? Response, Exception? Escaped, string Stdout, int Exit, bool Restored) r) =>
                r.Escaped is null && r.Restored && r.Exit == 0 && r.Stdout.Length == 0 && r.Response is { } response && response["error"] is null
                && IsErrorOf(response) == true && TextOf(response) is { } text && text == envelope.Line
                && !text.Contains(StderrMessage, StringComparison.Ordinal) && !text.Contains(failure.Message, StringComparison.Ordinal);

            var paths = new (string Label, Action? Before, Action? GuardedWork)[]
            {
                ("Document's own catch-all (UnguardedWorkProbe)", () => throw failure, null),
                ("the guarded block's InternalRefusal (GuardedWorkProbe)", null, () => throw failure),
            };
            foreach (var (path, before, guardedWork) in paths)
            {
                {
                    var accepting = new StringWriter(CultureInfo.InvariantCulture);
                    var r = Forced(accepting, before, guardedWork);
                    Check(Typed(r) && accepting.ToString() == envelope.Diagnostic + nl,
                        "control: " + path + " with an accepting stderr is isError with the typed internal-error line, the diagnostic written once | " + D(r) + " stderr [" + Short(accepting.ToString()) + "]");
                }
                foreach (var (kind, make) in new (string, Func<Exception>)[]
                {
                    ("IOException", () => new IOException(StderrMessage)),
                    ("InvalidOperationException", () => new InvalidOperationException(StderrMessage)),
                    ("ObjectDisposedException", () => new ObjectDisposedException(StderrMessage)),
                })
                {
                    var rejecting = new RejectingWriter(make());
                    var r = Forced(rejecting, before, guardedWork);
                    Check(Typed(r) && rejecting.Attempts == 1,
                        path + " + a stderr throwing " + kind + " on the diagnostic: nothing escapes McpServer, isError with the typed internal-error line (no exception message), the diagnostic attempted once, stdout never written, exit untouched | "
                        + D(r) + " stderr attempts " + rejecting.Attempts.ToString(CultureInfo.InvariantCulture));
                }
                {
                    var closed = new StringWriter(CultureInfo.InvariantCulture);
                    closed.Dispose();
                    var r = Forced(closed, before, guardedWork);
                    Check(Typed(r), path + " + a disposed StringWriter as stderr: nothing escapes McpServer, isError with the typed internal-error line, stdout never written, exit untouched | " + D(r));
                }
            }

            var after = call(line);
            Check(SeamsNull() && IsErrorOf(after) == false && TextOf(after) is { } afterText && afterText == TextOf(baseline) && Hex(afterText) == PinnedAcceptedSha256,
                "the seams are reset: the next call answers the unchanged pinned success bytes | " + Short(TextOf(after) ?? after.ToJsonString()));
        }
        finally
        {
            try { Directory.Delete(scratch, recursive: true); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    // P3-34. a. In process (as section 8): the disposed-StringWriter stderr now sits behind an AttemptWriter, so the one
    // diagnostic attempt is counted, on Document's catch-all (UnguardedWorkProbe) and on InternalRefusal (GuardedWorkProbe):
    // isError, exactly the typed line, attempts exactly [the diagnostic], nothing escapes, stdout unwritten, exit untouched.
    // b. The real Release interfaces/mcp/bin/Release/net8.0/Bim.Mcp.dll (dotnet, stdin one tools/call line then EOF). The
    // production seams are null and have no switch, so the catch-all is forced by DOTNET_STARTUP_HOOKS naming this test
    // assembly: the runtime calls StartupHook.Initialize() (below) inside the server process before Main, and it sets
    // UnguardedWorkProbe or GuardedWorkProbe (by reflection on the loaded Bim.Mcp assembly) to throw, and optionally replaces
    // Console.Error with an AttemptWriter that logs every write attempt to a file: forwarding to the real stderr ("pipe"),
    // throwing IOException / InvalidOperationException, or forwarding to a disposed StringWriter. stderr is either read
    // (accepting) or its pipe is closed by the reader right after start. Oracle for each forced run: exit 0, stdout exactly
    // one JSON-RPC line, a tools/call result (no "error"), isError true, the text exactly
    // {"status":"failed","code":"generate_typology_internal_error"} (no exception message); the log is the hook line then
    // exactly one attempt, the diagnostic IntentPlan.InternalDiagnostic("generate-typology", e). Measured: a write to the
    // closed stderr pipe does not throw (the runtime's console stream drops EPIPE / ERROR_NO_DATA), so the closed pipe
    // alone gives the same result as an accepting one; the throwing and disposed writers stand in for a stderr that does
    // throw. Controls: without the hook, and with the hook but no seam, a closed stderr pipe still answers the P5-12 pinned
    // success bytes with an empty log of attempts; an accepting stderr receives exactly the diagnostic line.
    // P3-36. Every process case is one row of a case table run by one loop through one launch helper (Server): CaseCount
    // rows with distinct keys, each waiting at most PerCaseMs and none past the shared TotalMs deadline (a late case is
    // killed and reported, never thrown); the contract states the same three numbers. Partial stdout in the real process:
    // the reader takes the first half of the success line or of the typed line (or no byte) and closes its stdout pipe;
    // exit 0, the bytes read are that line's prefix, stderr only the forced diagnostic. The server's stdout is an AutoFlush
    // StreamWriter over the console stream (interfaces/mcp/Program.cs), whose write to a closed pipe is dropped like
    // stderr's, so the server never sees the cut: the P3-31 "accept part of a line, then throw" path is unreachable in the
    // real MCP process and stays covered in process (tests/cli section 14). The closed-pipe "does not throw" fact is per
    // OS: measured on Linux and Windows (the CI jobs that run tests/mcp); macOS unmeasured (the macOS CI job runs only
    // tests/cli and tests/mirror-journal), so the case label names the OS it ran on.
    // P3-38. macOS measured: the macOS CI job runs this section alone (SectionNineOnly below, entered through the same
    // startup hook with SectionVariable=9, so no other tests/mcp section runs there), so the closed-pipe fact is measured
    // on Linux, Windows and macOS. The partial-stdout claim is split by size: the success case now takes CutBytes and
    // leaves more than PipeBufferBound (64 KiB: the default Linux pipe capacity, the macOS maximum; Windows' anonymous
    // pipe is smaller) unread, so the server's write cannot have completed into the buffer before the reader closed and
    // the server did meet the cut (and dropped it); the typed line is shorter than the bound (asserted), so it may sit
    // whole in the pipe buffer before the close and that case pins only the reader-side prefix, exit 0 and the one
    // diagnostic, not that the server met the cut. Server's Kill also contains Win32Exception (the process may exit or
    // be denied between the timeout and the kill).
    // P3-40. The 64 KiB bound is measured (Capacity: an unread stdout pipe of a hooked Bim.Mcp.dll filled in 1 KiB and
    // 1 MiB writes, counted after the blocked writer is killed) and cited (Linux pipe(7), xnu sys/pipe.h); the
    // before-any-byte case closes stdout before the request is written (the server cannot have written first); every kill
    // in this file, the CLI helper's included, contains InvalidOperationException and Win32Exception (pinned); the macOS
    // step uploads its output and posts a notice and builds interfaces/mcp and tests/mcp once each (checked here).
    // P3-42. The 1 MiB count must be above 0 on Linux and macOS (a blocking write there moves what fits into the pipe
    // first); only Windows accepts 0 (a write larger than the anonymous pipe's free buffer stays pending whole). Every OS
    // posts its measured capacity as an Actions notice (Linux and Windows through tests/mcp, macOS through section 9). The
    // two capacity runs share an explicit CapacityMs budget besides the cases' TotalMs. The contract records the Windows
    // figures and the P3-40 runs; the macOS step's notice grep is guarded so pipefail cannot fail it when nothing matches.
    // P3-44. The macOS notice grep matches the capacity check's PASS line and the closed-pipe lines only (not the P3-40
    // contract check, whose name also says "measured pipe capacity"); macOS shows its capacity twice, stated: the test's
    // mcp-pipe-capacity-macOS notice and the step's notice of the capacity PASS line. BareGrepPipes scans the P3-38 step
    // alone and flags an unguarded grep anywhere in a pipeline or inside $(...). Each capacity run must finish within
    // CapacityRunMs (the 1.5 s settle plus a stated slack); the budget check keeps only non-redundant comparisons.
    // P3-46. BareGrepPipes masks quoted text (a `)` or `}` inside a double-quoted argument no longer ends the command) and
    // accepts `|| true` after the whole pipeline for a grep inside it; a grep piped inside $(...) has its own self-tests.
    // The notice-grep check runs over the names this section's checks printed in the run, not literal samples; each
    // capacity run's margin under CapacityRunMs is printed in the capacity notice and the budget check.
    // P3-48. BareGrepPipes joins continued lines (trailing backslash, pipe, or-list, and-list) before scanning, walks past
    // `&>`, `&>>` and `|&`, and accepts `|| :` as a guard; the contract states that a check name that differs by OS is
    // covered by the notice-grep check only in that OS's job.
    // P3-50. BareGrepPipes masks the whole step (quoting followed across lines), joins a { ... }, ( ... ) or $( ... ) group
    // left open at a line end up to its closing line, treats a YAML `run:` block header line as a block header (every
    // header form since P3-54), and the contract pins the number of checks this section runs (the macOS step's notice
    // counts them).
    // P3-66. The stale-header pattern reads one level of parentheses inside its clause (a rewording split by a
    // parenthesis is refused); CommentText's interpolation-hole and raw-literal readings are self-tested and stated in
    // the contract, which cites the P3-64 runs.
    // Duplication recorded (not removed): AttemptWriter overlaps tests/cli's RejectingWriter (linked here) and the
    // CountingWriter nested in tests/cli/GenerateTypologyTests.cs. It stays separate because it must run inside the server
    // process (this assembly is the startup hook) and report its attempts across the process boundary through a log file,
    // which neither in-memory counter does, and it records an inner writer's own failure; CountingWriter is private to the
    // Bim.Cli.Tests assembly. The overlap is checked instead: per overload AttemptWriter rejects exactly as RejectingWriter
    // (one attempt, the same exception) and forwards byte-exact as a plain writer.
    static void StdioStderrRun(string root, string work, string dotnet, Func<string, JsonObject> call, Action<bool, string> check)
    {
        // P3-46: every name this section's checks print (after the prefix), in order, for the notice-grep check below.
        var names = new List<string>();
        void Check(bool condition, string name) { names.Add(name); check(condition, "generate_typology P3-34 stdio stderr: " + name); }
        static string Short(string text) => text.Length > 400 ? text[..400] + "..." : text;
        static string Hex(string text) => Convert.ToHexString(SHA256.HashData(new UTF8Encoding(false).GetBytes(text))).ToLowerInvariant();
        static string? TextOf(JsonObject? response) => response?["result"]?["content"]?[0]?["text"]?.GetValue<string>();
        static bool? IsErrorOf(JsonObject? response) => response?["result"]?["isError"]?.GetValue<bool>();
        var nl = Environment.NewLine;
        // P3-46: the names of the checks the macOS step's notice grep must post (the closed-pipe cases and the capacity check).
        var noticed = new HashSet<string>(StringComparer.Ordinal);
        var scratch = Path.Combine(work, "p3-34-generate-typology-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        try
        {
            var requestPath = Path.Combine(scratch, "request.json");
            File.WriteAllText(requestPath, "{\"pack\":\"" + TypologyPack + "\",\"family_size\":3,\"lot\":{\"width_m\":16,\"depth_m\":16},\"alternatives\":4,\"seed\":0,\"project_id\":\"" + Id + "\"}", new UTF8Encoding(false));
            var line = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 34, ["method"] = "tools/call",
                ["params"] = new JsonObject { ["name"] = GenerateTypologyTool.Name, ["arguments"] = new JsonObject { [GenerateTypologyTool.RequestParameter] = requestPath } } }.ToJsonString();
            var envelope = Bim.Cli.IntentPlan.Internal("generate-typology", new InvalidOperationException(StartupHook.FailureMessage));
            var diagnostic = Bim.Cli.IntentPlan.InternalDiagnostic("generate-typology", new InvalidOperationException(StartupHook.FailureMessage));
            Check(envelope.Line == "{\"status\":\"failed\",\"code\":\"generate_typology_internal_error\"}"
                && diagnostic == "generate-typology internal error: System.InvalidOperationException: " + StartupHook.FailureMessage && envelope.Diagnostic == diagnostic,
                "fixture: the typed line and the diagnostic of the hook's failure | " + envelope.Line + " / " + diagnostic);
            bool Typed(string? text, bool? isError) => isError == true && text is { } t && t == envelope.Line
                && !t.Contains(StartupHook.FailureMessage, StringComparison.Ordinal) && !t.Contains(StartupHook.StderrMessage, StringComparison.Ordinal);

            // ---- a. In process: the disposed StringWriter's one attempt ----
            foreach (var (path, before, guardedWork) in new (string, Action?, Action?)[]
            {
                ("Document's own catch-all (UnguardedWorkProbe)", () => throw new InvalidOperationException(StartupHook.FailureMessage), null),
                ("the guarded block's InternalRefusal (GuardedWorkProbe)", null, () => throw new InvalidOperationException(StartupHook.FailureMessage)),
            })
            {
                var closed = new StringWriter(CultureInfo.InvariantCulture);
                closed.Dispose();
                var attempts = new List<string>();
                var stderr = new AttemptWriter(closed, null, attempts.Add);
                var stdout = new StringWriter(CultureInfo.InvariantCulture);
                var savedOut = Console.Out;
                var savedErr = Console.Error;
                var savedExit = Environment.ExitCode;
                JsonObject? response = null;
                Exception? escaped = null;
                int exit;
                try
                {
                    Console.SetOut(stdout);
                    Console.SetError(stderr);
                    Bim.Cli.GenerateTypologyCommand.UnguardedWorkProbe = before;
                    Bim.Cli.GenerateTypologyCommand.GuardedWorkProbe = guardedWork;
                    try { response = call(line); }
                    catch (Exception error) { escaped = error; }
                    finally
                    {
                        Bim.Cli.GenerateTypologyCommand.UnguardedWorkProbe = null;
                        Bim.Cli.GenerateTypologyCommand.GuardedWorkProbe = null;
                    }
                    exit = Environment.ExitCode;
                }
                finally
                {
                    Console.SetOut(savedOut);
                    Console.SetError(savedErr);
                    Environment.ExitCode = savedExit;
                }
                var restored = ReferenceEquals(Console.Out, savedOut) && ReferenceEquals(Console.Error, savedErr) && Environment.ExitCode == savedExit
                    && Bim.Cli.GenerateTypologyCommand.UnguardedWorkProbe is null && Bim.Cli.GenerateTypologyCommand.GuardedWorkProbe is null;
                Check(escaped is null && restored && exit == savedExit && stdout.ToString().Length == 0 && response is { } r && r["error"] is null && Typed(TextOf(r), IsErrorOf(r))
                    && attempts.SequenceEqual(new[] { "attempt:" + AttemptWriter.Escape(diagnostic), "forward-threw:System.ObjectDisposedException" }),
                    "in process, " + path + " + a disposed StringWriter as stderr behind an AttemptWriter: isError with the typed internal-error line, the diagnostic attempted exactly once (then ObjectDisposedException), nothing escapes, stdout unwritten, exit untouched | response "
                    + Short(response?.ToJsonString() ?? "<none>") + " escaped " + (escaped?.GetType().FullName ?? "nothing") + " attempts [" + string.Join(" | ", attempts) + "] restored " + restored);
            }

            // ---- P3-36: AttemptWriter against the shared RejectingWriter and a plain forward (the recorded duplication) ----
            // Each overload is one attempt: with a failure it rejects exactly as RejectingWriter (one attempt, the same
            // exception instance thrown); with an inner writer it forwards byte-exact and records the value once.
            foreach (var (overload, write, value) in new (string, Action<TextWriter>, string)[]
            {
                ("WriteLine(string)", w => w.WriteLine("ab"), "ab"),
                ("Write(string)", w => w.Write("ab"), "ab"),
                ("Write(char)", w => w.Write('a'), "a"),
                ("Write(char[], int, int)", w => w.Write("xaby".ToCharArray(), 1, 2), "ab"),
                ("Write(char[])", w => w.Write(new[] { 'a', 'b' }), "ab"),
                ("WriteLine()", w => w.WriteLine(), ""),
            })
            {
                var failure = new IOException(StartupHook.StderrMessage);
                var shared = new RejectingWriter(failure);
                var sharedThrew = Throws(() => write(shared));
                var log = new List<string>();
                var rejecting = new AttemptWriter(null, () => failure, log.Add);
                var attemptThrew = Throws(() => write(rejecting));
                var inner = new StringWriter(CultureInfo.InvariantCulture);
                var reference = new StringWriter(CultureInfo.InvariantCulture);
                var forwardLog = new List<string>();
                write(new AttemptWriter(inner, null, forwardLog.Add));
                write(reference);
                Check(ReferenceEquals(sharedThrew, failure) && ReferenceEquals(attemptThrew, failure) && shared.Attempts == 1 && log.Count == 1
                    && inner.ToString() == reference.ToString() && forwardLog.Count == 1 && forwardLog[0] == "attempt:" + AttemptWriter.Escape(value),
                    "P3-36 AttemptWriter " + overload + ": one attempt, rejected as the shared RejectingWriter, forwarded byte-exact | shared attempts " + shared.Attempts.ToString(CultureInfo.InvariantCulture)
                    + " log [" + string.Join(" | ", log) + "] forward [" + string.Join(" | ", forwardLog) + "] inner [" + AttemptWriter.Escape(inner.ToString()) + "]");
            }
            static Exception? Throws(Action action) { try { action(); return null; } catch (Exception error) { return error; } }

            // ---- b. The real Release Bim.Mcp.dll process over stdio ----
            var mcpDll = Path.Combine(root, "interfaces", "mcp", "bin", "Release", "net8.0", "Bim.Mcp.dll");
            var hookAssembly = typeof(StartupHook).Assembly.Location;
            Check(File.Exists(mcpDll) && File.Exists(hookAssembly), "fixture: the Release Bim.Mcp.dll and this test assembly (the startup hook) exist | " + mcpDll + " / " + hookAssembly);
            if (!File.Exists(mcpDll) || !File.Exists(hookAssembly)) return;
            const int CaseCount = 17;
            const int PerCaseMs = 60000;
            const int TotalMs = 360000;
            var os = OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "macOS" : OperatingSystem.IsLinux() ? "Linux" : "other";
            var clock = Stopwatch.StartNew();
            var runs = 0;
            // P3-36: the one launch helper every process case goes through. Stdin is the tools/call line then EOF. hook null =
            // no DOTNET_STARTUP_HOOKS; closeStderr closes the reader's end of the stderr pipe right after start; take null
            // reads stdout to EOF, take k reads exactly the first k bytes (fewer at EOF) and then closes the reader's end of
            // the stdout pipe (k = 0: closed before any byte). Each case waits at most PerCaseMs and never past the shared
            // TotalMs deadline; a case over either is killed and reported (InTime false), never thrown. Returns exit, stdout
            // (UTF-8; for a take the bytes read as Latin-1, one char per byte), stderr (null when closed) and the hook's log lines.
            (int Exit, string Out, string? Err, List<string> Log, bool InTime) Server((string Seam, string Stderr)? hook, bool closeStderr, int? take)
            {
                var log = Path.Combine(scratch, "hook-" + (++runs).ToString(CultureInfo.InvariantCulture) + ".log");
                var limit = (int)Math.Min(PerCaseMs, TotalMs - clock.ElapsedMilliseconds);
                if (limit <= 0) return (-1, "", null, new List<string>(), false);
                var start = new ProcessStartInfo(dotnet) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
                    StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false) };
                start.ArgumentList.Add(mcpDll);
                start.Environment.Remove("DOTNET_STARTUP_HOOKS");
                foreach (var name in StartupHook.Variables) start.Environment.Remove(name);
                if (hook is { } h)
                {
                    start.Environment["DOTNET_STARTUP_HOOKS"] = hookAssembly;
                    start.Environment[StartupHook.SeamVariable] = h.Seam;
                    start.Environment[StartupHook.StderrVariable] = h.Stderr;
                    start.Environment[StartupHook.LogVariable] = log;
                }
                using var process = Process.Start(start) ?? throw new Exception("MCP process did not start: " + dotnet);
                Task<string>? stderr = null;
                if (closeStderr) process.StandardError.Close();
                else stderr = process.StandardError.ReadToEndAsync();
                Task<string> stdout;
                if (take is not { } k) stdout = process.StandardOutput.ReadToEndAsync();
                else if (k == 0)
                {
                    // P3-40: closed before any byte, enforced: the reader's end closes here, before the request is written,
                    // and the server writes nothing before it has read a request, so the close cannot follow a write.
                    process.StandardOutput.Close();
                    stdout = Task.FromResult("");
                }
                else
                {
                    var raw = process.StandardOutput.BaseStream;
                    stdout = Task.Run(() =>
                    {
                        var buffer = new byte[k];
                        var got = 0;
                        while (got < k && raw.Read(buffer, got, k - got) is var n && n > 0) got += n;
                        process.StandardOutput.Close();
                        return Encoding.Latin1.GetString(buffer, 0, got); // byte-preserving: the cut may split a UTF-8 sequence
                    });
                }
                try { process.StandardInput.Write(line + "\n"); process.StandardInput.Close(); } catch (IOException) { }
                if (!process.WaitForExit(limit))
                {
                    try { process.Kill(true); }
                    catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                    return (-1, "", null, new List<string>(), false);
                }
                process.WaitForExit();
                var rest = (int)Math.Max(1, Math.Min(PerCaseMs, TotalMs - clock.ElapsedMilliseconds));
                if (!stdout.Wait(rest) || (stderr is not null && !stderr.Wait(rest))) return (process.ExitCode, "", null, new List<string>(), false);
                var lines = File.Exists(log) ? File.ReadAllLines(log).ToList() : new List<string>();
                return (process.ExitCode, stdout.Result, stderr?.Result, lines, true);
            }
            static string D((int Exit, string Out, string? Err, List<string> Log, bool InTime) r) =>
                "exit " + r.Exit.ToString(CultureInfo.InvariantCulture) + " in time " + r.InTime + " stdout [" + Short(r.Out) + "] stderr " + (r.Err is null ? "<closed>" : "[" + Short(r.Err) + "]") + " log [" + string.Join(" | ", r.Log) + "]";
            static JsonObject? Response(string stdout)
            {
                var lines = stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length != 1) return null;
                try { return JsonNode.Parse(lines[0]) as JsonObject; }
                catch (JsonException) { return null; }
            }
            bool Success((int Exit, string Out, string? Err, List<string> Log, bool InTime) r) =>
                r.InTime && r.Exit == 0 && Response(r.Out) is { } ok && ok["error"] is null && IsErrorOf(ok) == false && TextOf(ok) is { } text && Hex(text) == PinnedAcceptedSha256;
            bool TypedRun((int Exit, string Out, string? Err, List<string> Log, bool InTime) r) =>
                r.InTime && r.Exit == 0 && Response(r.Out) is { } typed && typed["error"] is null && Typed(TextOf(typed), IsErrorOf(typed));
            static string[] Log(params string[] entries) => entries;
            var attempt = "attempt:" + AttemptWriter.Escape(diagnostic);
            // Whole stdout lines of earlier cases, the expected prefixes of the partial-stdout cases (keyed by case key).
            var whole = new Dictionary<string, string>(StringComparer.Ordinal);
            byte[] Utf8(string text) => new UTF8Encoding(false).GetBytes(text);
            int Half(string key) => whole.TryGetValue(key, out var full) ? Utf8(full).Length / 2 : 1;
            // P3-38: the success cut leaves more than the pipe buffer unread; the typed line fits in it.
            const int CutBytes = 4096;
            const int PipeBufferBound = 65536;
            int Length(string key) => whole.TryGetValue(key, out var full) ? Utf8(full).Length : -1;
            bool Prefix(string key, string read, int k) => whole.TryGetValue(key, out var full) && k > 0 && k < Utf8(full).Length
                && Encoding.Latin1.GetBytes(read).AsSpan().SequenceEqual(Utf8(full).AsSpan(0, k));

            // The case table (P3-36): every process case, run in this order by one loop through Server.
            var cases = new List<(string Key, string Label, (string Seam, string Stderr)? Hook, bool CloseStderr, Func<int>? Take,
                Func<(int Exit, string Out, string? Err, List<string> Log, bool InTime), bool> Oracle)>
            {
                // Controls: a closed stderr pipe without a forced failure answers the pinned success bytes.
                ("success", "control: the real process without the hook and a stderr pipe closed by the reader answers the P5-12 pinned success bytes, no stderr attempt",
                    null, true, null, r => Success(r) && r.Log.Count == 0),
                ("success-hook", "control: the real process with the hook but no seam (stderr forwarded to the closed pipe) and a stderr pipe closed by the reader answers the P5-12 pinned success bytes, no stderr attempt",
                    ("none", "pipe"), true, null, r => Success(r) && r.Log.SequenceEqual(Log("hook:none:pipe"))),
            };
            foreach (var (path, seam) in new[] { ("Document's own catch-all (UnguardedWorkProbe)", "unguarded"), ("the guarded block's InternalRefusal (GuardedWorkProbe)", "guarded") })
            {
                cases.Add(("typed-" + seam, "control: the real process, " + path + " forced, an accepting stderr pipe: isError with the typed internal-error line, stderr exactly the diagnostic line",
                    (seam, "none"), false, null, r => TypedRun(r) && r.Err == diagnostic + nl && r.Log.SequenceEqual(Log("hook:" + seam + ":none"))));
                foreach (var (label, stderrMode, closeStderr, tail) in new (string, string, bool, string[])[]
                {
                    ("the real stderr pipe closed by the reader (the write forwarded to it)", "pipe", true, Array.Empty<string>()),
                    ("the real stderr pipe closed by the reader and nothing replaced", "none", true, Array.Empty<string>()),
                    ("a stderr throwing IOException", "io", false, Array.Empty<string>()),
                    ("a stderr throwing InvalidOperationException", "invalid", false, Array.Empty<string>()),
                    ("a disposed StringWriter as stderr", "disposed", false, new[] { "forward-threw:System.ObjectDisposedException" }),
                })
                {
                    var expectedLog = new[] { "hook:" + seam + ":" + stderrMode }.Concat(stderrMode == "none" ? Array.Empty<string>() : new[] { attempt }).Concat(tail).ToArray();
                    cases.Add((seam + "-" + stderrMode, "the real process over stdio, " + path + " forced + " + label + ": nothing escapes, exit 0, one JSON-RPC line, isError with the typed internal-error line (no exception message)"
                        + (stderrMode == "none" ? "" : ", the diagnostic attempted exactly once") + (stderrMode == "pipe" ? " and the closed pipe's write did not throw (measured on " + os + ")" : ""),
                        (seam, stderrMode), closeStderr, null, r => TypedRun(r) && (r.Err is null || r.Err.Length == 0) && r.Log.SequenceEqual(expectedLog)));
                }
            }
            // P3-36: partial stdout in the real process. The reader takes a prefix of the response line's bytes (or none) and
            // closes its end of the stdout pipe; the server's stdout is an AutoFlush StreamWriter over the console stream,
            // whose write to a closed pipe is dropped (EPIPE / ERROR_NO_DATA): exit 0, nothing on stderr but the forced
            // diagnostic once. The P3-31 path (stdout accepts part of a line and then throws) is unreachable here; it stays
            // covered in process (tests/cli section 14). P3-38: only the success case proves the server met the cut (more
            // than PipeBufferBound left unread); the typed line fits the pipe buffer, so its case claims the prefix only.
            cases.Add(("partial-success", "P3-38 partial stdout: the real process without the hook, the reader takes the first " + CutBytes.ToString(CultureInfo.InvariantCulture)
                + " bytes of the success line and closes stdout with more than " + PipeBufferBound.ToString(CultureInfo.InvariantCulture) + " bytes unwritten (the server's write met the closed pipe): exit 0, the bytes read are the success line's prefix, stderr empty",
                null, false, () => CutBytes, r => r.InTime && r.Exit == 0 && Length("success") - CutBytes > PipeBufferBound && Prefix("success", r.Out, CutBytes) && r.Err is { Length: 0 } && r.Log.Count == 0));
            cases.Add(("partial-typed", "P3-38 partial stdout: the real process, Document's catch-all forced (stderr forwarded), the reader takes half of the typed line (shorter than " + PipeBufferBound.ToString(CultureInfo.InvariantCulture)
                + " bytes, so it may sit whole in the pipe buffer: the prefix only, no claim that the server met the cut) and closes stdout: exit 0, the prefix of the typed tools/call line, the diagnostic attempted once and written once",
                ("unguarded", "pipe"), false, () => Half("typed-unguarded"), r => r.InTime && r.Exit == 0 && Length("typed-unguarded") is > 0 and < PipeBufferBound
                    && Prefix("typed-unguarded", r.Out, Half("typed-unguarded")) && r.Err == diagnostic + nl
                    && r.Log.SequenceEqual(Log("hook:unguarded:pipe", attempt))));
            cases.Add(("closed-stdout", "P3-36 partial stdout: the real process, Document's catch-all forced (stderr forwarded), stdout closed by the reader before any byte (P3-40: closed before the request is written): exit 0, the diagnostic attempted once and written once",
                ("unguarded", "pipe"), false, () => 0, r => r.InTime && r.Exit == 0 && r.Out.Length == 0 && r.Err == diagnostic + nl && r.Log.SequenceEqual(Log("hook:unguarded:pipe", attempt))));

            Check(cases.Count == CaseCount && cases.Select(c => c.Key).Distinct(StringComparer.Ordinal).Count() == CaseCount,
                "P3-36 the process cases share one launch helper: " + CaseCount.ToString(CultureInfo.InvariantCulture) + " cases (distinct keys), " + PerCaseMs.ToString(CultureInfo.InvariantCulture) + " ms each, "
                + TotalMs.ToString(CultureInfo.InvariantCulture) + " ms in total | " + cases.Count.ToString(CultureInfo.InvariantCulture) + " cases");
            var late = new List<string>();
            foreach (var (key, label, hook, closeStderr, take, oracle) in cases)
            {
                var r = Server(hook, closeStderr, take?.Invoke());
                if (!r.InTime) late.Add(key);
                if (take is null && r.InTime) whole[key] = r.Out;
                var caseName = label + " | " + os + " " + D(r);
                // P3-46: the two closed-pipe cases (stderr forwarded to the pipe the reader closed) are the notice's measured fact.
                if (key is "unguarded-pipe" or "guarded-pipe") noticed.Add(caseName);
                Check(oracle(r), caseName);
            }
            Check(runs == CaseCount && late.Count == 0 && clock.ElapsedMilliseconds <= TotalMs,
                "P3-36 every process case ran through the launch helper within its limit and the total deadline | runs " + runs.ToString(CultureInfo.InvariantCulture)
                + " late [" + string.Join(", ", late) + "] elapsed " + clock.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture) + " ms on " + os);

            // ---- P3-40: the pipe capacity behind PipeBufferBound, measured ----
            // A hooked Bim.Mcp.dll (FillVariable: the hook writes FillLimit bytes to stdout in chunk-sized writes before Main,
            // logging before each write) runs with nobody reading its stdout; once the log has stood still for SettleMs the
            // writer is blocked on a full pipe, it is killed, and only then the reader counts every byte that reached the
            // pipe (the buffered bytes, then EOF). Two chunk sizes: 1 KiB (the server's AutoFlush writes are small) and
            // 1 MiB (a large write is what grows the macOS pipe to its 64 KiB maximum). Documented capacities: Linux pipe(7),
            // 16 pages = 65536 bytes by default; macOS (xnu sys/pipe.h) PIPE_SIZE 16384 growing to BIG_PIPE_SIZE 65536;
            // Windows .NET Process pipes use the default (smaller) buffer: measured 4096 bytes in 1 KiB writes, and 0 in 1 MiB
            // writes (a write larger than the free buffer stays pending whole, so the reader sees none of it); the 1 KiB
            // count above 0 shows the after-kill read sees buffered bytes on every OS. The bound holds if every measurement is at most
            // PipeBufferBound and the success cut leaves more than that unread.
            const int SettleMs = 1500;
            const int FillMs = 30000;
            // P3-42: both capacity runs (fill, kill, count) share CapacityMs, outside the 17 cases' TotalMs: each run fills
            // for at most FillMs and every wait stops at the shared deadline, so section 9's process time stays within
            // TotalMs + CapacityMs.
            const int CapacityMs = 90000;
            // P3-44: each run is the SettleMs stand-still plus process start, fill, kill and count (measured 1.6 to 1.9 s
            // per run on Linux, Windows and macOS in P3-42); the stated slack over the settle is 3 s.
            const int CapacityRunMs = SettleMs + 3000;
            var capacityClock = Stopwatch.StartNew();
            int CapacityLeft(int cap) => (int)Math.Max(0, Math.Min(cap, CapacityMs - capacityClock.ElapsedMilliseconds));
            (long Bytes, bool Settled, string Log, long Ms) Capacity(int chunk)
            {
                var began = capacityClock.ElapsedMilliseconds;
                if (CapacityLeft(FillMs) <= 0) return (-1, false, "not run: the capacity budget is spent", 0);
                var fillLog = Path.Combine(scratch, "fill-" + chunk.ToString(CultureInfo.InvariantCulture) + ".log");
                var start = new ProcessStartInfo(dotnet) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
                start.ArgumentList.Add(mcpDll);
                start.Environment.Remove("DOTNET_STARTUP_HOOKS");
                foreach (var name in StartupHook.Variables) start.Environment.Remove(name);
                start.Environment["DOTNET_STARTUP_HOOKS"] = hookAssembly;
                start.Environment[StartupHook.FillVariable] = fillLog;
                start.Environment[StartupHook.FillChunkVariable] = chunk.ToString(CultureInfo.InvariantCulture);
                using var process = Process.Start(start) ?? throw new Exception("fill process did not start: " + dotnet);
                try { process.StandardInput.Close(); } catch (IOException) { }
                var stderr = process.StandardError.ReadToEndAsync();
                var watch = Stopwatch.StartNew();
                var still = Stopwatch.StartNew();
                long seen = -1;
                var settled = false;
                while (watch.ElapsedMilliseconds < FillMs && CapacityLeft(FillMs) > 0 && !process.HasExited)
                {
                    var length = File.Exists(fillLog) ? new FileInfo(fillLog).Length : -1;
                    if (length != seen) { seen = length; still.Restart(); }
                    else if (length > 0 && still.ElapsedMilliseconds >= SettleMs) { settled = true; break; }
                    Thread.Sleep(50);
                }
                var blocked = settled && !process.HasExited;
                try { process.Kill(true); }
                catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                process.WaitForExit(Math.Max(1, CapacityLeft(PerCaseMs)));
                var raw = process.StandardOutput.BaseStream;
                var count = Task.Run(() =>
                {
                    var buffer = new byte[65536];
                    long total = 0;
                    int n;
                    while ((n = raw.Read(buffer, 0, buffer.Length)) > 0) total += n;
                    return total;
                });
                var counted = count.Wait(Math.Max(1, CapacityLeft(PerCaseMs)));
                var lines = File.Exists(fillLog) ? File.ReadAllLines(fillLog) : Array.Empty<string>();
                return (counted ? count.Result : -1, blocked && counted, lines.Length.ToString(CultureInfo.InvariantCulture) + " log lines, last " + (lines.LastOrDefault() ?? "<none>"),
                    capacityClock.ElapsedMilliseconds - began);
            }
            var small = Capacity(1024);
            var large = Capacity(1 << 20);
            var capacityElapsed = capacityClock.ElapsedMilliseconds;
            var measured = Math.Max(small.Bytes, large.Bytes);
            static string N(long value) => value.ToString(CultureInfo.InvariantCulture);
            // P3-42: the measured figures as an Actions notice on every OS (tests/mcp's output reaches the Linux and
            // Windows logs; the macOS step tees it), so the Linux capacity is visible without the log.
            // P3-46: the margin of each run under the CapacityRunMs bound is printed (notice and budget check).
            var margin = N(CapacityRunMs - small.Ms) + " + " + N(CapacityRunMs - large.Ms) + " ms margin under the " + N(CapacityRunMs) + " ms per-run bound";
            var capacityNotice = "::notice title=mcp-pipe-capacity-" + os + "::P3-42 measured pipe capacity on " + os + ": " + N(small.Bytes) + " bytes in 1 KiB writes, "
                + N(large.Bytes) + " bytes in 1 MiB writes; capacity runs " + N(small.Ms) + " + " + N(large.Ms) + " ms of the " + N(CapacityMs) + " ms budget; P3-46 " + margin;
            Console.WriteLine(capacityNotice);
            // P3-42: a 1 MiB write moves what fits into the pipe before it blocks on Linux and macOS, so 0 there is a
            // failure; Windows keeps a write larger than the anonymous pipe's free buffer pending whole (P3-40 measured 0).
            var largeFloor = OperatingSystem.IsWindows() ? large.Bytes >= 0 : large.Bytes > 0;
            var capacityName = "P3-40 measured pipe capacity on " + os + ": an unread stdout pipe took " + N(small.Bytes) + " bytes in 1 KiB writes and "
                + N(large.Bytes) + " bytes in 1 MiB writes before the writer blocked, at most PipeBufferBound " + N(PipeBufferBound)
                + ", and the success cut leaves " + N(Length("success") - CutBytes) + " bytes unread; P3-42 the 1 MiB count is "
                + (OperatingSystem.IsWindows() ? ">= 0 on Windows (a write larger than the anonymous pipe's free buffer stays pending whole, so 0 is valid)" : "> 0 on " + os + " (a blocking write moves what fits into the pipe first)")
                + " | settled " + small.Settled + "/" + large.Settled + " logs [" + small.Log + "] [" + large.Log + "]";
            noticed.Add(capacityName);
            Check(small.Settled && large.Settled && small.Bytes > 0 && largeFloor && measured <= PipeBufferBound && Length("success") - CutBytes > measured, capacityName);
            Check(capacityElapsed <= CapacityMs && small.Ms <= CapacityRunMs && large.Ms <= CapacityRunMs,
                "P3-42 the two capacity runs count toward an explicit " + N(CapacityMs / 1000) + " s budget besides the cases' " + N(TotalMs / 1000) + " s (each fill at most "
                + N(FillMs / 1000) + " s, every wait stopped at the budget); P3-44 each run within " + N(CapacityRunMs) + " ms (the " + N(SettleMs) + " ms settle plus "
                + N(CapacityRunMs - SettleMs) + " ms slack) | " + N(small.Ms) + " + " + N(large.Ms) + " = " + N(capacityElapsed) + " ms on " + os + "; P3-46 " + margin);

            // ---- P3-40: every process kill in this file is contained (the CLI helper's as Server's) ----
            // The process may exit, or the kill be denied, between the timeout and the kill: InvalidOperationException or
            // Win32Exception must not replace the case's own report. Pinned over this source: each kill call sits alone in a
            // try whose catch filters exactly those two; mutation self-tests below.
            var kill = "." + "Kill" + "(";
            const string Contained = "try { process" + "." + "Kill(true); }";
            const string Filter = "catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception) { }";
            static int Count(string text, string part) { var n = 0; for (var i = text.IndexOf(part, StringComparison.Ordinal); i >= 0; i = text.IndexOf(part, i + part.Length, StringComparison.Ordinal)) n++; return n; }
            int Uncontained(string text) => Count(text, kill) - Regex.Matches(text, Regex.Escape(Contained) + @"\s*" + Regex.Escape(Filter)).Count;
            var source = File.ReadAllText(Path.Combine(root, "tests", "mcp", "GenerateTypologyToolTests.cs"));
            var sample = "if (late) { " + Contained + "\n    " + Filter + " }";
            Check(Count(source, kill) >= 3 && Uncontained(source) == 0
                && Uncontained(sample) == 0
                && Uncontained("if (late) { process" + kill + "true); throw new Exception(\"late\"); }") == 1
                && Uncontained(sample.Replace(" or System.ComponentModel.Win32Exception", "", StringComparison.Ordinal)) == 1
                && Uncontained(sample.Replace("InvalidOperationException or ", "", StringComparison.Ordinal)) == 1
                && Uncontained(sample + " process" + kill + "true);") == 1,
                "P3-40 every process kill in tests/mcp/GenerateTypologyToolTests.cs (the CLI helper's, Server's and the capacity writer's) contains InvalidOperationException and Win32Exception; an uncontained kill, or one missing either type, is rejected | "
                + Count(source, kill).ToString(CultureInfo.InvariantCulture) + " kills, " + Uncontained(source).ToString(CultureInfo.InvariantCulture) + " uncontained");

            // P3-36 / P3-38: the contract records the P3-34 and P3-36 (relay270) runs, the closed-pipe fact measured on all
            // three OSes in one unsplit sentence, the partial stdout result split by size and the launch helper's bounds
            // (docs/contracts/module-contracts.md, the P3-34 paragraph).
            var contracts = File.ReadAllText(Path.Combine(root, "docs", "contracts", "module-contracts.md"));
            var paragraph = contracts.Split('\n').FirstOrDefault(l => l.StartsWith("P3-34: ", StringComparison.Ordinal)) ?? "";
            Check(paragraph.Contains("CI red 44938717123, green 44940471877", StringComparison.Ordinal)
                && paragraph.Contains("relay270 CI red 45284714663, green 45286868396", StringComparison.Ordinal)
                && paragraph.Contains("a write to the closed stderr pipe does not throw, because the runtime's console stream drops the broken-pipe error (measured on Linux, Windows and macOS)", StringComparison.Ordinal)
                && !paragraph.Contains("macOS unmeasured", StringComparison.Ordinal)
                && paragraph.Contains("more than 64 KiB of the success line unread", StringComparison.Ordinal)
                && paragraph.Contains("the typed line fits the pipe buffer, so its case pins only the prefix read", StringComparison.Ordinal)
                && paragraph.Contains("the P3-31 partial-write-then-throw path is unreachable in the real MCP process", StringComparison.Ordinal)
                && paragraph.Contains("one launch helper: " + CaseCount.ToString(CultureInfo.InvariantCulture) + " cases, " + (PerCaseMs / 1000).ToString(CultureInfo.InvariantCulture) + " s each, "
                    + (TotalMs / 1000).ToString(CultureInfo.InvariantCulture) + " s in total", StringComparison.Ordinal),
                "P3-38 docs/contracts P3-34 paragraph: P3-34 and relay270 runs, closed pipe measured on Linux, Windows and macOS (one sentence), partial stdout split by size, launch helper bounds | " + Short(paragraph));
            // P3-40: the paragraph states the measured capacity with its documented sources, the enforced close order, the
            // contained kills and the macOS evidence; the macOS step keeps its PASS lines (artifact + notice).
            Check(paragraph.Contains("an unread stdout pipe takes at most 64 KiB in 1 KiB and in 1 MiB writes before its writer blocks", StringComparison.Ordinal)
                && paragraph.Contains("Linux pipe(7) 65536 bytes by default, macOS 16 KiB growing to 64 KiB", StringComparison.Ordinal)
                && paragraph.Contains("the before-any-byte reader closes stdout before the request is written", StringComparison.Ordinal)
                && paragraph.Contains("as in the CLI helper and the capacity writer (every kill in the file is pinned)", StringComparison.Ordinal)
                && paragraph.Contains("the `mcp-section-9-macos` artifact", StringComparison.Ordinal)
                && paragraph.Contains("builds `interfaces/mcp` and `tests/mcp` once each", StringComparison.Ordinal),
                "P3-40 docs/contracts P3-34 paragraph: measured pipe capacity with sources, close-before-request order, contained kills, macOS artifact and single builds | " + Short(paragraph));
            // P3-42: the Windows figures and the P3-40 runs, the large-write floor per OS and the capacity budget.
            Check(paragraph.Contains("Windows' anonymous pipe takes 4096 bytes in 1 KiB writes and 0 in 1 MiB writes (a write larger than the free buffer stays pending whole)", StringComparison.Ordinal)
                && paragraph.Contains("P3-40 relay278 CI red 45420094697, green 45425212215 and 45434537615", StringComparison.Ordinal)
                && paragraph.Contains("the 1 MiB count must be above 0 on Linux and macOS", StringComparison.Ordinal)
                && paragraph.Contains("each OS posts its measured capacity as a notice", StringComparison.Ordinal)
                && paragraph.Contains("the two capacity runs share a " + N(CapacityMs / 1000) + " s budget besides the cases' " + N(TotalMs / 1000) + " s", StringComparison.Ordinal),
                "P3-42 docs/contracts P3-34 paragraph: Windows figures (4096 / 0), P3-40 runs, 1 MiB floor on Linux and macOS, capacity notices and budget | " + Short(paragraph));
            // P3-44: the Windows figures are labelled measured (not under "documented"), the macOS duplicate notice and the
            // per-run bound are stated, and the P3-42 runs are cited.
            var documented = paragraph.IndexOf("documented: Linux pipe(7)", StringComparison.Ordinal);
            var measuredWindows = paragraph.IndexOf("measured, not documented: Windows' anonymous pipe takes 4096 bytes", StringComparison.Ordinal);
            static string S(int ms) => (ms / 1000.0).ToString("0.#", CultureInfo.InvariantCulture);
            Check(documented >= 0 && measuredWindows > documented && !paragraph[documented..measuredWindows].Contains("Windows", StringComparison.Ordinal)
                && paragraph.Contains("macOS posts it twice: the test's `mcp-pipe-capacity-macOS` notice and the step's notice of the capacity check's PASS line", StringComparison.Ordinal)
                && paragraph.Contains("each run within " + S(CapacityRunMs) + " s (the " + S(SettleMs) + " s settle plus " + S(CapacityRunMs - SettleMs) + " s slack", StringComparison.Ordinal)
                && paragraph.Contains("P3-42 relay282 CI red 45521841849, green 45523306595", StringComparison.Ordinal),
                "P3-44 docs/contracts P3-34 paragraph: Windows figures labelled measured, the macOS duplicate capacity notice stated, the per-run bound and the P3-42 runs | " + Short(paragraph));
            // P3-46: the grep scan's or-true and quoting rules and its remaining limit, the printed margin, the notice grep
            // tested against the printed names, and the P3-44 runs.
            Check(paragraph.Contains("an or-true guard after a whole pipeline guards every grep in it, and a `)` or `}` inside a double-quoted argument does not end the command", StringComparison.Ordinal)
                // P3-48: the P3-46 limit sentence (or-true only, continued lines unguarded) is superseded by the P3-48 check below.
                && paragraph.Contains("the margin of each run under it is printed in the capacity notice and check", StringComparison.Ordinal)
                && paragraph.Contains("the notice grep is tested against the PASS names the section's checks print in that run", StringComparison.Ordinal)
                && paragraph.Contains("P3-44 relay286 CI red 45580685232, green 45583083273", StringComparison.Ordinal),
                "P3-46 docs/contracts P3-34 paragraph: the grep scan's guard and quoting rules and limit, the printed per-run margin, the notice grep against the printed names and the P3-44 runs | " + Short(paragraph));
            // P3-48: continued pipelines are joined, redirect forms do not end the command, the accepted guards are stated,
            // names that differ by OS are covered only by that OS's job, and the P3-46 runs are cited.
            Check(paragraph.Contains("backslash-continued lines and a line ending in `|`, `||` or `&&` are joined before the scan, so a grep on the next line of a pipeline is checked (a continuation left open at the end of the step counts as unguarded)", StringComparison.Ordinal)
                && paragraph.Contains("a `&>`, `&>>`, `>&` or `<&` redirection and a `|&` pipe do not end the command", StringComparison.Ordinal)
                && paragraph.Contains("only a literal `|| true` or `|| :` counts as a guard; any other or-list (`|| echo`, `|| exit 0`) counts as unguarded (safe side)", StringComparison.Ordinal)
                && paragraph.Contains("a check name that differs by OS (the capacity check's Windows or Linux and macOS wording, and every name carrying the OS) is covered by the notice-grep check only in that OS's job", StringComparison.Ordinal)
                && paragraph.Contains("P3-46 relay290 CI red 45659554265, green 45662889300", StringComparison.Ordinal)
                && !paragraph.Contains("a grep on a backslash-continued line counts as unguarded", StringComparison.Ordinal),
                "P3-48 docs/contracts P3-34 paragraph: continued lines joined, redirect forms, accepted guards, per-OS names covered by their own job, the P3-46 runs | " + Short(paragraph));
            var workflow = File.ReadAllText(Path.Combine(root, ".github", "workflows", "ci.yml")).Replace("\r\n", "\n", StringComparison.Ordinal);
            var macStep = workflow.IndexOf("- name: MCP generate_typology stdio section 9 alone (macOS, P3-38)", StringComparison.Ordinal);
            var macTail = macStep < 0 ? "" : workflow[macStep..];
            var nextJob = macTail.IndexOf("\n  native-build:", StringComparison.Ordinal);
            if (nextJob > 0) macTail = macTail[..nextJob];
            Check(macStep >= 0 && Count(macTail, "dotnet build interfaces/mcp ") == 1 && Count(macTail, "dotnet build tests/mcp ") == 1
                && macTail.Contains("::notice title=mcp-section-9-macos::", StringComparison.Ordinal)
                && macTail.Contains("uses: actions/upload-artifact@v4", StringComparison.Ordinal) && macTail.Contains("name: mcp-section-9-macos", StringComparison.Ordinal)
                && macTail.Contains("if: always() && runner.os == 'macOS' && steps.mcp-section-9.outcome != 'skipped'", StringComparison.Ordinal),
                "P3-40 .github/workflows/ci.yml macOS section 9: interfaces/mcp and tests/mcp built once each, the summary posted as a notice, the output uploaded as mcp-section-9-macos even on failure | step found " + (macStep >= 0));
            // P3-42: under `set -o pipefail` a grep that heads a pipeline fails the step when nothing matches; the notice
            // and summary greps are guarded (`|| true`).
            // P3-44: BareGrepPipes scans the P3-38 step alone (up to the next step) and counts every grep that sits in a
            // pipeline (first, middle or last) or inside $(...) without its own `|| true`; such a grep fails the pipeline
            // or the assignment when nothing matches.
            // P3-46: each line is first masked (Mask): single-quoted text, double-quoted text outside a nested $(...),
            // escaped characters and comments become inert, so a `|`, `)` or `}` inside a quoted argument is no operator and
            // a grep inside quoted text is no command. From each grep the scan walks forward: nested groups are skipped, a
            // `)` or `}` closing the grep's own group continues into the enclosing command (a group's or substitution's
            // status is its last pipeline's), `;` before such a `}` continues too, a `|` makes it piped, `|| true` guards
            // it (after the whole pipeline as well), and any other `||`, `;`, `&&`, `&` or the line end stops it (2>&1 is a
            // redirection). P3-46 limits, both on the safe side: only a literal `|| true` counts as a guard, and a grep on a
            // backslash-continued line counts as unguarded.
            // P3-48: continued lines are joined before the scan (a trailing backslash, `|`, `|&`, `||` or `&&`; P3-62:
            // ShellOnly blanks every block header line before the join, so no header's `|` is joined), so a grep on the next line of a pipeline is checked and a guard on the next line counts; a
            // continuation left open at the end counts as unguarded. `&>`, `&>>`, `>&`, `<&` and `|&` do not stop the walk
            // (`|&` is a pipe, before or after the grep). `|| :` guards as `|| true` does; any other or-list does not.
            // P3-50: see Mask and the join below (quoting across lines, multi-line groups, the run block header only).
            var stepEnd = macTail.IndexOf("\n      - name: ", 1, StringComparison.Ordinal);
            var macStepText = stepEnd > 0 ? macTail[..stepEnd] : macTail;
            // P3-50: Mask runs over the whole step, so quoting is followed across lines: a newline inside a quoted string is
            // masked (the string stays one word on one logical line), and a backslash-newline is masked inside double
            // quotes but kept outside them (the line join below drops it).
            // P3-52: a ${ ... } expansion (quoted or not) is masked whole, its braces included, so a `#` (no comment there),
            // `)`, `(` or `}` inside it does not change the group count, also when a backslash-newline splits it; a `$(`
            // or a double-quoted string inside it is followed as elsewhere. A heredoc (`<<` or `<<-` and a bare or quoted
            // word; not `<<<`) has its body masked from the end of its line up to the line holding only that word (or
            // the end of the text). Open is set when a single or double quote or a `${` is still open at the end.
            static string Mask(string line, out bool open)
            {
                var masked = line.ToCharArray();
                var frames = new Stack<char>();
                var heredocs = new List<(string Word, bool Tabs)>();
                open = false;
                var wordJoin = false;
                for (var i = 0; i < line.Length; i++)
                {
                    var c = line[i];
                    var next = i + 1 < line.Length ? line[i + 1] : '\0';
                    var quoted = frames.Count > 0 && frames.Peek() == '"';
                    // P3-54: a backslash-newline right after a word joins the next line to that word, so a `#` first on
                    // that line (after its indentation) is no comment.
                    // P3-56: only a `#` first on the continued line: ShellOnly has removed the block indentation, so a
                    // `#` after blanks there follows a blank in bash too and is a comment.
                    var joined = wordJoin;
                    wordJoin = false;
                    if (c == '\\' && next == '\n' && !quoted) { wordJoin = i > 0 && !char.IsWhiteSpace(line[i - 1]); i++; continue; }
                    if (c == '\\' && i + 1 < line.Length) { masked[i] = masked[i + 1] = '_'; i++; continue; }
                    if (c == '\n' && !quoted && heredocs.Count > 0)
                    {
                        var start = i + 1;
                        foreach (var delimiter in heredocs)
                        {
                            while (start < line.Length)
                            {
                                var end = line.IndexOf('\n', start);
                                if (end < 0) end = line.Length;
                                // P3-58: matched exactly: `<<` takes the line verbatim, `<<-` strips its leading tabs
                                // only (ShellOnly has removed the block indentation, so the line is what bash reads).
                                var body = line[start..end];
                                var terminator = (delimiter.Tabs ? body.TrimStart('\t') : body) == delimiter.Word;
                                for (var j = start; j < end; j++) masked[j] = '_';
                                start = end + 1;
                                if (terminator) break;
                            }
                        }
                        heredocs.Clear();
                        i = start - 1;
                        continue;
                    }
                    if (quoted)
                    {
                        if (c == '"') frames.Pop();
                        else if (c == '$' && next == '(' && i + 2 < line.Length && line[i + 2] == '(') { frames.Push('a'); i += 2; }
                        else if (c == '$' && next == '(') { frames.Push('('); i++; }
                        else if (c == '$' && next == '{') { frames.Push('{'); masked[i + 1] = '_'; i++; }
                        else masked[i] = '_';
                        continue;
                    }
                    if (c == '\'')
                    {
                        var close = line.IndexOf('\'', i + 1);
                        if (close < 0) { close = line.Length; open = true; }
                        for (var j = i + 1; j < close; j++) masked[j] = '_';
                        i = close;
                        continue;
                    }
                    if (c == '$' && next == '{') { frames.Push('{'); masked[i + 1] = '_'; i++; continue; }
                    if (frames.Count > 0 && frames.Peek() == '{')
                    {
                        if (c == '}') { frames.Pop(); masked[i] = '_'; }
                        else if (c == '"') frames.Push('"');
                        else if (c == '$' && next == '(' && i + 2 < line.Length && line[i + 2] == '(') { frames.Push('a'); i += 2; }
                        else if (c == '$' && next == '(') { frames.Push('('); i++; }
                        else masked[i] = '_';
                        continue;
                    }
                    if (c == '<' && next == '<' && (i + 2 >= line.Length || line[i + 2] != '<') && (i == 0 || line[i - 1] != '<')
                        && !frames.Contains('a'))
                    {
                        var heredoc = Regex.Match(line[i..], @"^<<(-?)[ \t]*([^\s;|&<>()]+)");
                        var word = heredoc.Groups[2].Value.Replace("'", "", StringComparison.Ordinal)
                            .Replace("\"", "", StringComparison.Ordinal).Replace("\\", "", StringComparison.Ordinal);
                        if (Regex.IsMatch(word, @"^[A-Za-z_]\w*$")) heredocs.Add((word, heredoc.Groups[1].Value.Length > 0));
                        i++;
                        continue;
                    }
                    if (c == '#' && !joined && (i == 0 || char.IsWhiteSpace(line[i - 1])))
                    {
                        var end = line.IndexOf('\n', i);
                        if (end < 0) end = line.Length;
                        for (var j = i; j < end; j++) masked[j] = ' ';
                        i = end - 1;
                        continue;
                    }
                    if (c == '"') frames.Push('"');
                    // P3-54: `((` (also `$((`) opens an arithmetic frame up to its `))`; a `<<` inside it is a shift.
                    else if (c == '(' && next == '(') { frames.Push('a'); i++; }
                    else if (c == ')' && next == ')' && frames.Count > 0 && frames.Peek() == 'a') { frames.Pop(); i++; }
                    else if (c == '(') frames.Push('(');
                    else if (c == ')' && frames.Count > 0) frames.Pop();
                }
                if (frames.Contains('"') || frames.Contains('{')) open = true;
                return new string(masked);
            }
            // P3-52: only the lines of a YAML `run:` block (P3-58: any header form below) are shell: when the text holds such a header, every other line
            // (the `name`, `if`, `id` and later YAML keys) is blanked before masking, so an apostrophe there cannot mask
            // the run lines. The block runs from its header to the first non-blank line indented no deeper than the `run`
            // key. A text without a header (the self-tests) is shell throughout.
            // P3-54: a `run: |`, `|-`, `|+` or `>` line opens a block (a folded `>` block is read line by line, not
            // folded), and a single-line `run:` value is kept as shell with its key blanked (a quoted or multi-line plain
            // value is not unquoted or folded).
            // P3-56: the `>-` and `>+` headers open a block too, and a header may carry a YAML comment (`run: | # note`).
            // The block indentation (set by the block's first non-blank line, as YAML reads it) is removed, so the lines
            // are what bash reads; a text without a header loses its least indentation.
            // P3-58: a header may carry a YAML indentation indicator (a digit 1 to 9 before or after the chomping
            // indicator: `|2`, `|-2`, `>2+`); the block indentation is then the `run` key's column plus the digit, and a
            // deeper line keeps its extra blanks.
            // P3-60: the header line itself is blanked for every form, so the line join never sees its `|` (a `run: |` line
            // inside a block is shell and joined). An indicator larger than a content line's indentation is not refused:
            // YAML ends the block at such a line (the workflow would not load); the line is still scanned, all its
            // indentation removed (Math.Min below).
            static string ShellOnly(string text)
            {
                var lines = text.Split('\n');
                const string Header = @"^\s*(?:-\s+)?run:\s*[|>](?:(?<n>[1-9])[-+]?|[-+](?<n>[1-9])?)?(?:\s+#.*)?$";
                const string SingleLine = @"^\s*(?:-\s+)?run:[ \t]+(?=[^\s|>])";
                static int Indent(string l) => l.Length - l.TrimStart().Length;
                if (!lines.Any(l => Regex.IsMatch(l.TrimEnd(), Header) || Regex.IsMatch(l, SingleLine)))
                {
                    var least = lines.Where(l => l.Trim().Length > 0).Select(Indent).DefaultIfEmpty(0).Min();
                    return string.Join('\n', lines.Select(l => l.Trim().Length > 0 ? l[least..] : ""));
                }
                var inBlock = false;
                var keyIndent = 0;
                var blockIndent = -1;
                for (var k = 0; k < lines.Length; k++)
                {
                    var indent = Indent(lines[k]);
                    if (inBlock && lines[k].Trim().Length > 0 && indent <= keyIndent) inBlock = false;
                    if (inBlock)
                    {
                        if (lines[k].Trim().Length == 0) { lines[k] = ""; continue; }
                        if (blockIndent < 0) blockIndent = indent;
                        lines[k] = lines[k][Math.Min(indent, blockIndent)..];
                        continue;
                    }
                    var header = Regex.Match(lines[k].TrimEnd(), Header);
                    if (header.Success)
                    {
                        inBlock = true;
                        keyIndent = lines[k].IndexOf("run:", StringComparison.Ordinal);
                        blockIndent = header.Groups["n"].Success ? keyIndent + (header.Groups["n"].Value[0] - '0') : -1;
                        lines[k] = "";
                        continue;
                    }
                    var single = Regex.Match(lines[k], SingleLine);
                    if (single.Success) { lines[k] = new string(' ', single.Length) + lines[k][single.Length..]; continue; }
                    lines[k] = "";
                }
                return string.Join('\n', lines);
            }
            static int BareGrepPipes(string text)
            {
                var bare = 0;
                // P3-48: masked lines are joined into logical lines first: a trailing backslash (dropped) or a trailing
                // `|`, `|&` or `&&` (bare pipe, or-list, and-list; `||` included) continues onto the next line. A
                // continuation left open at the end of the text is marked open.
                // P3-50: the text is masked whole (quoting across lines), and a line that leaves a `{`, `(` or `$(` group
                // open is joined up to the group's closing line, each newline inside it read as `;` (none after a line
                // already ending in `;`, `{` or `(`), so a pipe or guard on the closing line counts. A `case` pattern's `)`
                // is not parsed (the step has none).
                // P3-60 / P3-62: ShellOnly blanks every block header line before the join (every header form, with or
                // without a trailing `|`), so the join reads no header and treats every remaining line alike (a `run: |`
                // line inside a block is shell and ends in a pipe, so it is joined to the next line).
                var logical = new List<(string Line, bool Open)>();
                var pending = "";
                var groupDepth = 0;
                // P3-52: the YAML-level lines are blanked first (ShellOnly), and a quote or `${` Mask leaves open at the end
                // marks the last logical line open.
                var maskedText = Mask(ShellOnly(text.Replace("\r\n", "\n", StringComparison.Ordinal)), out var quoteOpen);
                foreach (var masked in maskedText.Split('\n'))
                {
                    var trimmed = masked.TrimEnd();
                    foreach (var c in trimmed)
                    {
                        if (c is '(' or '{') groupDepth++;
                        else if (c is ')' or '}' && groupDepth > 0) groupDepth--;
                    }
                    if (trimmed.EndsWith('\\')) { pending += trimmed[..^1] + " "; continue; }
                    if (trimmed.EndsWith('|') || trimmed.EndsWith("&&", StringComparison.Ordinal) || trimmed.EndsWith("|&", StringComparison.Ordinal))
                    {
                        pending += trimmed + " ";
                        continue;
                    }
                    if (groupDepth > 0)
                    {
                        pending += trimmed + (Regex.IsMatch(trimmed, @"(?:^|[;{(])\s*$") ? " " : "; ");
                        continue;
                    }
                    logical.Add((pending + masked, false));
                    pending = "";
                }
                if (pending.Length > 0) logical.Add((pending, true));
                if (quoteOpen && logical.Count > 0) logical[^1] = (logical[^1].Line, true);
                foreach (var (line, open) in logical)
                {
                    foreach (Match grep in Regex.Matches(line, @"(?<=^|[\s;|&({])grep\s"))
                    {
                        var before = line[..grep.Index];
                        var groups = new Stack<bool>();
                        // P3-54: enclosing counts the groups still open around the grep.
                        var enclosing = 0;
                        for (var i = 0; i < before.Length; i++)
                        {
                            if (before[i] == '(') groups.Push(i > 0 && before[i - 1] == '$');
                            else if (before[i] == ')' && groups.Count > 0) groups.Pop();
                            if (before[i] is '(' or '{') enclosing++;
                            else if (before[i] is ')' or '}' && enclosing > 0) enclosing--;
                        }
                        var substituted = groups.Contains(true);
                        var piped = Regex.IsMatch(before, @"(?<!\|)\|&?\s*(?:(?<!\$)\(\s*|\{\s*)*$");
                        var guarded = false;
                        var depth = 0;
                        var skipping = false;
                        // P3-56: andList is set at a `&&` after the grep inside an enclosing group: bash -e ignores the
                        // grep's failure there, so it reaches the pipe or guard after the group only when the and-list
                        // ends the group; a `;` followed by another command in the group drops it.
                        // P3-62: despite its name, andList is also set at an or-list other than or-true after the grep
                        // (P3-58 after an and-list, P3-60 inside an enclosing group): in every case it means the walk goes
                        // on to the group's end, where the pipe or guard after the group decides, and a `;` followed by
                        // another command in the group drops the grep.
                        var andList = false;
                        for (var i = grep.Index + 4; i < line.Length; i++)
                        {
                            var c = line[i];
                            var next = i + 1 < line.Length ? line[i + 1] : '\0';
                            if (c is '(' or '{') { depth++; continue; }
                            if (c is ')' or '}')
                            {
                                if (depth > 0) depth--;
                                else { if (enclosing > 0) enclosing--; skipping = false; andList = false; }
                                continue;
                            }
                            if (depth > 0 || skipping) continue;
                            // P3-48: `|| :` guards as `|| true` does; any other or-list does not.
                            // P3-58: inside an and-list any other or-list keeps the walk going (safe side: its own status is
                            // not read), so the pipe or guard after the group still decides.
                            // P3-60: so does any other or-list after the grep inside an enclosing group (`{ grep x || echo; } |
                            // cut`): the walk goes on as in an and-list (a `;` and another command drop it), so the pipe or
                            // guard after the group, or after a substitution's assignment, decides.
                            if (c == '|' && next == '|')
                            {
                                guarded = Regex.IsMatch(line[(i + 2)..], @"^\s*(?:true(?![\w-])|:(?![^\s;)}&|]))");
                                if (guarded || (!andList && enclosing == 0)) break;
                                andList = true;
                                i++;
                                continue;
                            }
                            if (andList)
                            {
                                if (c == ';' && !Regex.IsMatch(line[(i + 1)..], @"^[\s;]*[)}]")) break;
                                continue;
                            }
                            if (c == '|') { piped = true; if (next == '&') i++; continue; }
                            if (c == '&' && i > 0 && line[i - 1] is '>' or '<') continue;
                            // P3-48: `&>` and `&>>` redirect stdout and stderr; they are no background `&`.
                            if (c == '&' && next == '>') continue;
                            if (c == '&' && next == '&' && enclosing > 0) { andList = true; i++; continue; }
                            if (c == '&') break;
                            // P3-50: `;` before a group's closing `)` continues as before a `}` (a joined multi-line group).
                            // P3-54: a `;` inside an enclosing group skips the group's later commands up to its closing
                            // `)` or `}` and walks on from there: under bash -e and pipefail the group stops at the failing
                            // grep, so its pipe or guard is the grep's; outside any group a `;` ends the command.
                            if (c == ';') { if (enclosing > 0) { skipping = true; continue; } break; }
                        }
                        if (open) guarded = false;
                        if (!guarded && (piped || substituted || open)) bare++;
                    }
                }
                return bare;
            }
            const string NoticeGrep = "{ grep -E '^PASS generate_typology P3-34 stdio stderr: (P3-40 measured pipe capacity on |the real process over stdio, .*closed pipe.s write did not throw)' \"$out\" || true; } | cut -c1-900";
            const string Pad = "          ";
            var selfTests = new (string Line, int Bare)[]
            {
                (Pad + "grep -E 'x' \"$out\" | cut -c1-9", 1),
                (Pad + "tail -n 5 \"$out\" | grep PASS | cut -c1-9", 1),
                (Pad + "cat \"$out\" | grep PASS", 1),
                (Pad + "n=$(grep -c '^PASS ' \"$out\")", 1),
                (Pad + "echo \"$(grep -c '^PASS ' \"$out\") PASS lines\"", 1),
                (Pad + "echo \"$(grep -c '^PASS ' \"$out\" || true) PASS lines\"", 0),
                (Pad + "{ tail -n 5 \"$out\" | grep PASS || true; } | cut -c1-9", 0),
                (Pad + NoticeGrep + " | sed 's/^//'", 0),
                (Pad + "grep -q 'a|b' \"$out\"", 0),
                (Pad + "# grep x | cut", 0),
                // P3-46: an or-true after the whole pipeline guards a grep inside it (also after a brace group).
                (Pad + "tail -n 5 \"$out\" | grep PASS | cut -c1-9 || true", 0),
                (Pad + "{ grep PASS \"$out\"; } | cut -c1-9 || true", 0),
                // P3-46: a brace group's last grep is part of the outer pipeline.
                (Pad + "{ grep PASS \"$out\"; } | cut -c1-9", 1),
                // P3-46: a ) or } inside a double-quoted argument does not end the grep's command.
                (Pad + "grep -E \"a)b\" \"$out\" | cut -c1-9", 1),
                (Pad + "grep -E \"a}b\" \"$out\" | cut -c1-9", 1),
                (Pad + "grep -E \"a)b\" \"$out\" | cut -c1-9 || true", 0),
                (Pad + "n=$(grep -c \"a)b\" \"$out\")", 1),
                // P3-46: a grep piped inside $(...), unguarded, guarded inside, guarded after the assignment.
                (Pad + "n=$(tail -n 5 \"$out\" | grep -c PASS)", 1),
                (Pad + "n=$(grep PASS \"$out\" | wc -l)", 1),
                (Pad + "n=$(tail -n 5 \"$out\" | grep -c PASS || true)", 0),
                (Pad + "n=$(grep PASS \"$out\" | wc -l) || true", 0),
                // P3-46: grep inside quoted text is no command; 2>&1 does not end it; a comment is no guard; a continued line is unguarded.
                (Pad + "echo \"a grep x | cut\"", 0),
                (Pad + "grep PASS \"$out\" 2>&1 | cut -c1-9", 1),
                (Pad + "grep PASS \"$out\" | cut -c1-9 # || true", 1),
                (Pad + "grep PASS \"$out\" \\", 1),
                // P3-48: backslash-continued lines and a line ending in a bare pipe (or || / &&) are joined before the scan,
                // so a grep on the next line of a pipeline is checked and a guard on the next line counts.
                (Pad + "tail -n 5 \"$out\" |\n" + Pad + "  grep PASS", 1),
                (Pad + "tail -n 5 \"$out\" |\n" + Pad + "  grep PASS || true", 0),
                (Pad + "grep PASS \"$out\" |\n" + Pad + "  cut -c1-9 || true", 0),
                (Pad + "grep PASS \"$out\" \\\n" + Pad + "  | cut -c1-9", 1),
                (Pad + "grep PASS \"$out\" \\\n" + Pad + "  | cut -c1-9 || true", 0),
                (Pad + "tail -n 5 \"$out\" \\\n" + Pad + "  | grep PASS \\\n" + Pad + "  || true", 0),
                (Pad + "grep PASS \"$out\" | cut -c1-9 ||\n" + Pad + "  true", 0),
                (Pad + "run: |\n" + Pad + "  grep -q PASS \"$out\"", 0),
                // P3-48: &>, >&, <& and |& are redirections or a pipe, not a background &: the walk goes on past them.
                (Pad + "grep PASS \"$out\" &>/dev/null | cut -c1-9", 1),
                (Pad + "grep PASS \"$out\" &>>/dev/null | cut -c1-9", 1),
                (Pad + "grep PASS \"$out\" >&2 | cut -c1-9", 1),
                (Pad + "grep PASS \"$out\" &>/dev/null | cut -c1-9 || true", 0),
                (Pad + "grep PASS \"$out\" |& cut -c1-9", 1),
                (Pad + "grep PASS \"$out\" |& cut -c1-9 || true", 0),
                (Pad + "cat \"$out\" |& grep PASS", 1),
                // P3-48: or-colon guards as or-true does; any other or-list (|| echo, || exit 0) does not.
                (Pad + "tail -n 5 \"$out\" | grep PASS || :", 0),
                (Pad + "n=$(grep -c PASS \"$out\" || :)", 0),
                (Pad + "{ grep PASS \"$out\" || :; } | cut -c1-9", 0),
                (Pad + "tail -n 5 \"$out\" | grep PASS || echo none", 1),
                (Pad + "tail -n 5 \"$out\" | grep PASS || exit 0", 1),
                (Pad + "tail -n 5 \"$out\" | grep PASS || :x", 1),
                // P3-50: a { ... }, ( ... ) or $( ... ) group left open at a line end is joined up to its closing line, so
                // the pipe or the guard on the closing line counts.
                (Pad + "{\n" + Pad + "  grep PASS \"$out\"\n" + Pad + "} | cut -c1-9", 1),
                (Pad + "{\n" + Pad + "  grep PASS \"$out\"\n" + Pad + "} | cut -c1-9 || true", 0),
                (Pad + "n=$(\n" + Pad + "  grep -c PASS \"$out\"\n" + Pad + ")", 1),
                (Pad + "n=$(\n" + Pad + "  grep -c PASS \"$out\"\n" + Pad + ") || true", 0),
                (Pad + "(\n" + Pad + "  grep PASS \"$out\"\n" + Pad + ") | cut -c1-9", 1),
                (Pad + "{\n" + Pad + "  # a comment\n" + Pad + "  echo start\n" + Pad + "  grep PASS \"$out\"\n" + Pad + "} | cut -c1-9", 1),
                // P3-50: a line ending in ; is joined inside a group and ends the command outside one.
                (Pad + "{ tail -n 5 \"$out\" | grep PASS;\n" + Pad + "} || true", 0),
                (Pad + "tail -n 5 \"$out\" | grep PASS;\n" + Pad + "true", 1),
                // P3-50: quoting is followed across lines: a quoted string or a backslash-newline inside double quotes that
                // spans lines stays one masked word.
                (Pad + "echo \"a\n" + Pad + "grep x | cut\"", 0),
                (Pad + "echo 'a\n" + Pad + "grep x | cut'", 0),
                (Pad + "echo \"a \\\n" + Pad + "grep x | cut\"", 0),
                (Pad + "grep \"a\n" + Pad + "b\" \"$out\" | cut -c1-9", 1),
                (Pad + "grep \"a\\\n" + Pad + "b\" \"$out\" | cut -c1-9", 1),
                // P3-50: only a YAML run: block header is a block header (every form: run: |, |-, |+, >, >-, >+, also with a
                // # comment or an indentation indicator); any other line ending in a colon and a pipe is joined.
                (Pad + "echo a: |\n" + Pad + "  grep PASS", 1),
                // P3-54: the run lines sit deeper than the `run` key, so the block holds them and the header join is what is tested.
                (Pad + "- run: |\n" + Pad + "    grep -q PASS \"$out\"", 0),
                // P3-52: a ${ ... } expansion is masked whole: a # or ) inside it, also after a backslash-newline that splits
                // it, does not leave a group open.
                (Pad + "v=${x:-a\\\n" + Pad + "#b}\n" + Pad + "tail -n 5 \"$out\" | grep PASS || true", 0),
                (Pad + "v=${x:-a\\\n" + Pad + "#b}\n" + Pad + "tail -n 5 \"$out\" | grep PASS", 1),
                (Pad + "v=${x:- #}\n" + Pad + "tail -n 5 \"$out\" | grep PASS || true", 0),
                (Pad + "{ v=${x%)}; tail -n 5 \"$out\" | grep PASS; } || true", 0),
                (Pad + "v=\"${x:-\"a)\"}\" && tail -n 5 \"$out\" | grep PASS || true", 0),
                // P3-52: a quote or ${ left open at the end of the step counts as an open continuation.
                (Pad + "tail -n 5 \"$out\" | grep PASS || true; echo 'a\n" + Pad + "b", 1),
                (Pad + "tail -n 5 \"$out\" | grep PASS || true; echo \"a\n" + Pad + "b", 1),
                (Pad + "tail -n 5 \"$out\" | grep PASS || true; v=${x\n" + Pad + "b", 1),
                (Pad + "tail -n 5 \"$out\" | grep PASS || true\n" + Pad + "echo \"a", 0),
                // P3-52: a heredoc body is masked (not scanned as commands) up to its delimiter line or the end; <<< is no heredoc.
                (Pad + "cat <<EOF\n" + Pad + "grep x | cut\n" + Pad + "EOF", 0),
                (Pad + "cat <<EOF\n" + Pad + "grep x | cut", 0),
                (Pad + "cat <<-\"EOF\" | tee \"$f\" || true\n" + Pad + "n=$(grep x | wc -l)\n" + Pad + "EOF", 0),
                (Pad + "cat <<'EOF' > \"$f\"\n" + Pad + "grep x | cut\n" + Pad + "don't\n" + Pad + "EOF\n" + Pad + "grep PASS \"$out\" | cut -c1-9", 1),
                (Pad + "cat <<EOF | grep PASS\n" + Pad + "a\n" + Pad + "EOF", 1),
                (Pad + "cat <<<\"grep x | cut\"", 0),
                (Pad + "cat <<<x\n" + Pad + "grep PASS \"$out\" | cut -c1-9", 1),
                // P3-52: only the lines of a YAML run: | block are scanned; an apostrophe on a name or if line cannot mask them.
                (Pad + "- name: Bob's step\n" + Pad + "  run: |\n" + Pad + "    grep PASS \"$out\" | cut -c1-9", 1),
                (Pad + "- name: x\n" + Pad + "  if: runner.os == 'macOS' || it's\n" + Pad + "  run: |\n" + Pad + "    grep PASS \"$out\" | cut -c1-9", 1),
                (Pad + "- run: |\n" + Pad + "    grep -q PASS \"$out\"\n" + Pad + "  env: { P: grep x | cut }", 0),
                // P3-54: a grep anywhere in a group piped onward counts (under bash -e and pipefail the group stops at the
                // failing grep and its status fails the pipeline): a `;` inside the group walks on to the group's end, so
                // only a guard after the whole pipeline or on the grep itself counts; an or-true after a group guards a
                // piped grep inside it (bash ignores -e in a guarded list, so the group's status is its last command's).
                (Pad + "{ grep PASS \"$out\"; echo; } | cut -c1-9", 1),
                (Pad + "( grep PASS \"$out\"; echo ) | cut -c1-9", 1),
                (Pad + "{ { grep PASS \"$out\"; echo; }; echo; } | cut -c1-9", 1),
                (Pad + "{\n" + Pad + "  grep PASS \"$out\"\n" + Pad + "  echo\n" + Pad + "} | cut -c1-9", 1),
                (Pad + "{ grep PASS \"$out\"; echo || true; } | cut -c1-9", 1),
                (Pad + "{ grep PASS \"$out\"; echo; } | cut -c1-9 || true", 0),
                (Pad + "{ grep PASS \"$out\" || true; echo; } | cut -c1-9", 0),
                (Pad + "{ grep -q PASS \"$out\"; echo; }", 0),
                (Pad + "{ grep PASS \"$out\" | cut -c1-9; echo; } || true", 0),
                (Pad + "{ grep PASS \"$out\" | cut -c1-9; echo; }", 1),
                // P3-54: a `#` that starts a backslash-continued line after a word (no blank before the backslash) is no
                // comment (bash joins it to that word); after a blank it is one.
                (Pad + "echo a\\\n" + Pad + "#b | grep PASS", 1),
                (Pad + "echo a \\\n" + Pad + "#b | grep PASS", 0),
                (Pad + "echo a\\\n" + Pad + "#b; tail -n 5 \"$out\" | grep PASS || true", 0),
                // P3-54: a `<<` inside $(( )) or (( )) is an arithmetic shift, not a heredoc, quoted or not.
                (Pad + "n=$(( 1 << x ))\n" + Pad + "tail -n 5 \"$out\" | grep PASS", 1),
                (Pad + "(( n = x << y ))\n" + Pad + "tail -n 5 \"$out\" | grep PASS", 1),
                (Pad + "echo \"$(( 1 << x ))\"\n" + Pad + "tail -n 5 \"$out\" | grep PASS", 1),
                (Pad + "v=${n:-$(( 1 << x ))}\n" + Pad + "tail -n 5 \"$out\" | grep PASS", 1),
                (Pad + "n=$(( (1 + 2) << x )); cat <<EOF\n" + Pad + "grep x | cut\n" + Pad + "EOF", 0),
                // P3-54: ShellOnly recognises a single-line run: value and the |-, |+ and > block headers.
                (Pad + "- name: Bob's step\n" + Pad + "  run: grep PASS \"$out\" | cut -c1-9", 1),
                (Pad + "- name: Bob's step\n" + Pad + "  run: grep PASS \"$out\" | cut -c1-9 || true", 0),
                (Pad + "- name: Bob's step\n" + Pad + "  run: echo ok\n" + Pad + "  env: { P: grep x | cut }", 0),
                (Pad + "- name: Bob's step\n" + Pad + "  run: |-\n" + Pad + "    grep PASS \"$out\" | cut -c1-9", 1),
                (Pad + "- name: Bob's step\n" + Pad + "  run: |+\n" + Pad + "    grep PASS \"$out\" | cut -c1-9", 1),
                (Pad + "- name: Bob's step\n" + Pad + "  run: >\n" + Pad + "    grep PASS \"$out\" | cut -c1-9", 1),
                (Pad + "- name: Bob's step\n" + Pad + "  run: |-\n" + Pad + "    grep -q PASS \"$out\"\n" + Pad + "  env: { P: grep x | cut }", 0),
                // P3-56: a block header followed by a YAML # comment is a block header; the folded >- and >+ headers open a block.
                (Pad + "- name: Bob's step\n" + Pad + "  run: | # note\n" + Pad + "    grep PASS \"$out\" | cut -c1-9", 1),
                (Pad + "- name: Bob's step\n" + Pad + "  run: |- # don't\n" + Pad + "    grep PASS \"$out\" | cut -c1-9", 1),
                (Pad + "- name: Bob's step\n" + Pad + "  run: > # note\n" + Pad + "    grep PASS \"$out\" | cut -c1-9 || true", 0),
                (Pad + "- name: Bob's step\n" + Pad + "  run: | # note\n" + Pad + "    grep -q PASS \"$out\"\n" + Pad + "  env: { P: grep x | cut }", 0),
                (Pad + "- name: Bob's step\n" + Pad + "  run: >-\n" + Pad + "    grep PASS \"$out\" | cut -c1-9", 1),
                (Pad + "- name: Bob's step\n" + Pad + "  run: >+\n" + Pad + "    grep PASS \"$out\" | cut -c1-9", 1),
                // P3-56: a grep followed by && inside a group piped onward counts when its and-list ends the group (bash -e
                // ignores the failure inside the and-list; the group's status carries it); a ; and another command after
                // the and-list drop it (checked against bash -eo pipefail).
                (Pad + "{ grep PASS \"$out\" && echo; } | cut -c1-9", 1),
                (Pad + "( grep PASS \"$out\" && echo ) | cut -c1-9", 1),
                (Pad + "{ echo; grep PASS \"$out\" && echo; } | cut -c1-9", 1),
                (Pad + "{\n" + Pad + "  grep PASS \"$out\" &&\n" + Pad + "    echo\n" + Pad + "} | cut -c1-9", 1),
                (Pad + "{ grep PASS \"$out\" && echo; } | cut -c1-9 || true", 0),
                (Pad + "{ grep PASS \"$out\" && echo || true; } | cut -c1-9", 0),
                (Pad + "{ grep PASS \"$out\" && echo; echo; } | cut -c1-9", 0),
                (Pad + "{ grep PASS \"$out\" && echo | cat; echo; } | cut -c1-9", 0),
                (Pad + "{ grep -q PASS \"$out\" && echo; }", 0),
                // P3-56: the YAML block indentation is removed first, so a # after blanks on a continued line is a comment
                // (as in bash: a quote or guard there is inert) and a # first on it is text (a quote there opens).
                (Pad + "echo a\\\n" + Pad + "  # don't\n" + Pad + "tail -n 5 \"$out\" | grep PASS", 1),
                (Pad + "tail -n 5 \"$out\" | grep PASS\\\n" + Pad + "  # || true", 1),
                (Pad + "tail -n 5 \"$out\" | grep PASS\\\n" + Pad + "# || true", 0),
                (Pad + "echo a\\\n" + Pad + "#b'x | y' | grep PASS", 1),
                (Pad + "echo a\\\n" + Pad + "#b'\n" + Pad + "grep x | cut'", 0),
                (Pad + "- name: Bob's step\n" + Pad + "  run: |\n" + Pad + "    echo a\\\n" + Pad + "      # don't\n" + Pad + "    tail -n 5 \"$out\" | grep PASS", 1),
                (Pad + "- name: Bob's step\n" + Pad + "  run: |\n" + Pad + "    echo a\\\n" + Pad + "    #b'x | y' | grep PASS", 1),
                // P3-58: a block header with a YAML indentation indicator (a digit 1 to 9 before or after the chomping
                // indicator, also with a comment) is a block header; the digit sets the block indentation (the run key's
                // column plus the digit), so a deeper line keeps its extra blanks as bash reads them.
                (Pad + "- name: Bob's step\n" + Pad + "  run: |2\n" + Pad + "    grep PASS \"$out\" | cut -c1-9", 1),
                (Pad + "- name: Bob's step\n" + Pad + "  run: |-2\n" + Pad + "    grep PASS \"$out\" | cut -c1-9", 1),
                (Pad + "- name: Bob's step\n" + Pad + "  run: |2+ # note\n" + Pad + "    grep PASS \"$out\" | cut -c1-9", 1),
                (Pad + "- name: Bob's step\n" + Pad + "  run: >1-\n" + Pad + "    grep PASS \"$out\" | cut -c1-9", 1),
                (Pad + "- name: Bob's step\n" + Pad + "  run: >+3\n" + Pad + "     grep PASS \"$out\" | cut -c1-9 || true", 0),
                (Pad + "- name: Bob's step\n" + Pad + "  run: |2\n" + Pad + "    grep -q PASS \"$out\"\n" + Pad + "  env: { P: grep x | cut }", 0),
                (Pad + "- name: Bob's step\n" + Pad + "  run: |2\n" + Pad + "    echo a\\\n" + Pad + "    #b'x | y' | grep PASS", 1),
                (Pad + "- name: Bob's step\n" + Pad + "  run: |2\n" + Pad + "      echo a\\\n" + Pad + "      #b'x | y' | grep PASS", 0),
                // P3-58: an or-list other than or-true after an and-list in a group piped onward keeps the grep counted
                // (safe side: the or-list's own status is not read); or-true there, or after the pipeline, guards it.
                (Pad + "{ grep PASS \"$out\" && echo || echo none; } | cut -c1-9", 1),
                (Pad + "( grep PASS \"$out\" && echo || exit 0 ) | cut -c1-9", 1),
                (Pad + "{\n" + Pad + "  grep PASS \"$out\" &&\n" + Pad + "    echo ||\n" + Pad + "    echo none\n" + Pad + "} | cut -c1-9", 1),
                (Pad + "{ grep PASS \"$out\" && echo || echo none || true; } | cut -c1-9", 0),
                (Pad + "{ grep PASS \"$out\" && echo || :; } | cut -c1-9", 0),
                (Pad + "{ grep PASS \"$out\" && echo || echo none; } | cut -c1-9 || true", 0),
                (Pad + "{ grep PASS \"$out\" && echo || echo none; echo; } | cut -c1-9", 0),
                // P3-58: a heredoc delimiter is matched exactly: `<<` takes the line verbatim, `<<-` strips its leading tabs
                // only (the block indentation is removed first), so an indented or blank-trailed delimiter ends nothing.
                (Pad + "cat <<EOF\n" + Pad + "EOF\n" + Pad + "grep PASS \"$out\" | cut -c1-9", 1),
                (Pad + "cat <<EOF\n" + Pad + "  EOF\n" + Pad + "grep PASS \"$out\" | cut -c1-9", 0),
                (Pad + "cat <<EOF\n" + Pad + "EOF \n" + Pad + "grep PASS \"$out\" | cut -c1-9", 0),
                (Pad + "cat <<EOF\n" + Pad + "\tEOF\n" + Pad + "grep PASS \"$out\" | cut -c1-9", 0),
                (Pad + "cat <<-EOF\n" + Pad + "\t\tEOF\n" + Pad + "grep PASS \"$out\" | cut -c1-9", 1),
                (Pad + "cat <<-EOF\n" + Pad + "  EOF\n" + Pad + "grep PASS \"$out\" | cut -c1-9", 0),
                (Pad + "- name: x\n" + Pad + "  run: |\n" + Pad + "    cat <<EOF\n" + Pad + "    grep x | cut\n" + Pad + "    EOF\n" + Pad + "    grep PASS \"$out\" | cut -c1-9", 1),
                (Pad + "- name: x\n" + Pad + "  run: |\n" + Pad + "    cat <<EOF\n" + Pad + "      EOF\n" + Pad + "    grep PASS \"$out\" | cut -c1-9", 0),
                // P3-60: an or-list other than or-true after a grep that is not piped, inside a group piped onward, keeps
                // the grep counted as the and-list does (safe side: the or-list's own status is not read); a ; and another
                // command in the group drop it; or-true after the group, or after a substitution's assignment, guards it.
                (Pad + "{ grep PASS \"$out\" || echo none; } | cut -c1-9", 1),
                (Pad + "( grep PASS \"$out\" || exit 0 ) | cut -c1-9", 1),
                (Pad + "{\n" + Pad + "  grep PASS \"$out\" ||\n" + Pad + "    echo none\n" + Pad + "} | cut -c1-9", 1),
                (Pad + "{ grep PASS \"$out\" || echo none && echo; } | cut -c1-9", 1),
                (Pad + "{ grep PASS \"$out\" || echo none; } | cut -c1-9 || true", 0),
                (Pad + "{ grep PASS \"$out\" || echo none; echo; } | cut -c1-9", 0),
                (Pad + "{ grep -q PASS \"$out\" || echo none; }", 0),
                (Pad + "grep -q PASS \"$out\" || echo none", 0),
                (Pad + "n=$(grep -c PASS \"$out\" || echo 0)", 1),
                (Pad + "n=$(grep -c PASS \"$out\" || echo 0) || true", 0),
                // P3-60: an indentation indicator larger than a content line's indentation is not refused (YAML ends the
                // block at such a line, so the workflow would not load): the line is still scanned, all its indentation removed.
                (Pad + "- name: Bob's step\n" + Pad + "  run: |4\n" + Pad + "    grep PASS \"$out\" | cut -c1-9", 1),
                (Pad + "- name: Bob's step\n" + Pad + "  run: |4\n" + Pad + "    grep PASS \"$out\" | cut -c1-9 || true", 0),
                (Pad + "- name: Bob's step\n" + Pad + "  run: >9-\n" + Pad + "    echo a\\\n" + Pad + "      #b'x | y' | grep PASS", 1),
                // P3-60: the header line is blanked for every header form (headerForms below), so a `run: |` line inside a
                // block is shell and joined to the next line as bash reads it.
                (Pad + "- name: x\n" + Pad + "  run: |\n" + Pad + "    run: |\n" + Pad + "    grep PASS \"$out\"", 1),
                (Pad + "- name: x\n" + Pad + "  run: |\n" + Pad + "    run: |\n" + Pad + "    grep PASS \"$out\" || true", 0),
                // P3-62: a block line indented less than the block's first non-blank line but deeper than the `run` key
                // is scanned with all its indentation removed (YAML ends the block there, so the workflow would not load).
                (Pad + "- name: x\n" + Pad + "  run: |\n" + Pad + "      echo a\n" + Pad + "    grep PASS \"$out\" | cut -c1-9", 1),
                (Pad + "- name: x\n" + Pad + "  run: |\n" + Pad + "      echo a\n" + Pad + "   grep PASS \"$out\" | cut -c1-9 || true", 0),
                (Pad + "- name: x\n" + Pad + "  run: |\n" + Pad + "      echo a\\\n" + Pad + "    #b'x | y' | grep PASS", 1),
                (Pad + "- name: x\n" + Pad + "  run: |\n" + Pad + "      echo a\n" + Pad + "    grep -q PASS \"$out\"\n" + Pad + "  env: { P: grep x | cut }", 0),
                // P3-64: a grep on such a shallow line that ends in a pipe is joined with the next line like any other
                // line: the guard on the next line counts (0 only through the join), without it the grep is counted, and a
                // grep on the next line is piped by the shallow line's trailing pipe (1 only through the join).
                (Pad + "- name: x\n" + Pad + "  run: |\n" + Pad + "      echo a\n" + Pad + "    grep PASS \"$out\" |\n" + Pad + "      cut -c1-9 || true", 0),
                (Pad + "- name: x\n" + Pad + "  run: |\n" + Pad + "      echo a\n" + Pad + "    grep PASS \"$out\" |\n" + Pad + "      cut -c1-9", 1),
                (Pad + "- name: x\n" + Pad + "  run: |\n" + Pad + "      echo a\n" + Pad + "    tail -n 5 \"$out\" |\n" + Pad + "    grep PASS", 1),
            };
            // P3-60: ShellOnly blanks the block header line itself for every header form (the scan never relies on the
            // header's trailing `|` to keep it out of the line join).
            var headerForms = new[]
            {
                "  run: |", "  run: |-", "  run: |+", "  run: >", "  run: >-", "  run: >+", "  run:  |", "  run: | # note",
                "  run: >- # don't", "  run: |2", "  run: |-2", "  run: |2+ # note", "  run: >1-", "  run: >+3", "  run: |9",
                "- run: |", "- run: >2",
            };
            var failedHeaders = headerForms.Where(h => ShellOnly(Pad + "- name: x\n" + Pad + h + "\n" + Pad + "    echo ok").Split('\n')[1].Length != 0)
                .Select(h => h.Trim()).ToList();
            var failedSelfTests = selfTests.Where(t => BareGrepPipes(t.Line) != t.Bare).Select(t => t.Line.Trim().Replace("\n", " <NL> ", StringComparison.Ordinal)).ToList();
            Check(macTail.Contains("set -o pipefail", StringComparison.Ordinal) && macStepText.Contains(NoticeGrep, StringComparison.Ordinal)
                && macStepText.Contains("grep '^PASS ' \"$out\" || true;", StringComparison.Ordinal) && BareGrepPipes(macStepText) == 0
                && !macStepText.Contains("upload-artifact", StringComparison.Ordinal) && macStepText.Contains("id: mcp-section-9", StringComparison.Ordinal)
                && failedSelfTests.Count == 0 && failedHeaders.Count == 0,
                "P3-42 .github/workflows/ci.yml macOS section 9: the notice and summary greps cannot fail the step under pipefail when nothing matches; P3-44 only the P3-38 step is scanned and a grep anywhere in a pipeline or inside $(...) must be guarded ("
                + N(selfTests.Length) + " self-tests, P3-60 " + N(headerForms.Length) + " header forms blanked) | bare greps " + N(BareGrepPipes(macStepText)) + ", failed self-tests [" + string.Join(" ; ", failedSelfTests)
                + "], header lines kept [" + string.Join(" ; ", failedHeaders) + "]");
            // P3-44: the notice grep matches the capacity check's PASS line and the closed-pipe lines, not the P3-40 contract
            // check (its name also says "measured pipe capacity"); the macOS duplicate capacity notice is stated in the step.
            // P3-46: tested against the real PASS lines: every name this section's checks printed in this run (the PASS
            // prefix as SectionNineOnly and tests/mcp print it) matches exactly when it is one of the three noticed checks
            // (the two closed-pipe cases and the capacity check), and the printed capacity notice does not match.
            var noticePattern = new Regex(Regex.Match(NoticeGrep, "grep -E '([^']*)'").Groups[1].Value);
            const string PassPrefix = "PASS generate_typology P3-34 stdio stderr: ";
            var misnoticed = names.Where(n => noticePattern.IsMatch(PassPrefix + n) != noticed.Contains(n)).Select(n => Short(n)).ToList();
            Check(noticed.Count == 3 && noticed.All(names.Contains) && names.Count > noticed.Count + 10 && misnoticed.Count == 0
                && names.Count(n => n.Contains("docs/contracts", StringComparison.Ordinal)) >= 5
                && !noticePattern.IsMatch(capacityNotice)
                && macStepText.Contains("# P3-44: macOS posts its capacity twice", StringComparison.Ordinal),
                "P3-44 .github/workflows/ci.yml macOS section 9: the notice grep matches the capacity PASS line and the closed-pipe lines only (not the contract checks); the duplicate macOS capacity notice is stated; P3-46 tested against the "
                + N(names.Count) + " PASS names printed in this run (" + N(noticed.Count) + " noticed) | pattern " + noticePattern + " misnoticed [" + string.Join(" ; ", misnoticed) + "]");
            // P3-52: the contract states the ${ ... } masking, the open quote at the end, the heredoc body, the run-block-only
            // scan and the piped-group limits, and cites the P3-50 runs.
            Check(paragraph.Contains("a `${ ... }` expansion is masked whole (a `#`, `)` or `}` inside it, or a backslash-newline splitting it, does not change the group count)", StringComparison.Ordinal)
                && paragraph.Contains("a quote or `${` left open at the end of the step counts as an open continuation (every grep on its line unguarded)", StringComparison.Ordinal)
                && paragraph.Contains("a heredoc body (after `<<` or `<<-` and a bare or quoted word, up to the line holding only that word or the end of the step) is masked, not scanned as commands", StringComparison.Ordinal)
                // P3-58: the run-block-only sentence is reconciled with the header forms and pinned by the P3-58 check.
                && paragraph.Contains("P3-50 relay298 CI red 45796706106, green 45798472088", StringComparison.Ordinal),
                "P3-52 docs/contracts P3-34 paragraph: ${ ... } masking, open quote at the end, heredoc body, run block only, the P3-50 runs | " + Short(paragraph));
            // P3-54: the contract states the piped-group rule (superseding the P3-52 limits, negatively pinned), the `#` after
            // a word-joining backslash, the arithmetic shift, the run header forms, and cites the P3-52 runs.
            Check(paragraph.Contains("a grep anywhere in a group piped onward (`{ grep x; echo; } | cut`) counts as unguarded unless it or the whole pipeline is guarded: under `bash -e` and pipefail the group stops at the failing grep and its status fails the pipeline", StringComparison.Ordinal)
                && paragraph.Contains("a piped grep in a group guarded after it (`{ grep x | cut; echo; } || true`) counts as guarded (bash ignores `-e` inside a guarded list, so the group's status is its last command's)", StringComparison.Ordinal)
                // P3-56: the block-indentation half of the `#` sentence and the header-form sentence are superseded by the P3-56 check.
                && paragraph.Contains("a `#` that starts a backslash-continued line after a word (no blank before the backslash) is scanned, not read as a comment, because bash joins it to that word;", StringComparison.Ordinal)
                && paragraph.Contains("a `<<` inside `$(( ... ))` or `(( ... ))` is an arithmetic shift, not a heredoc", StringComparison.Ordinal)
                && paragraph.Contains("and a single-line `run:` value is scanned as shell (a quoted or multi-line plain value is not unquoted or folded; the step uses `run: |`)", StringComparison.Ordinal)
                && paragraph.Contains("P3-52 relay302 CI red 45872291694, green 45875372305", StringComparison.Ordinal)
                && !paragraph.Contains("is not counted: under `bash -e` it ends the step", StringComparison.Ordinal)
                && !paragraph.Contains("counts as unguarded (safe side); a `#`", StringComparison.Ordinal)
                && !paragraph.Contains("an arithmetic `<<` shift is read as one", StringComparison.Ordinal)
                && !paragraph.Contains("a single-line `run:` is not recognized", StringComparison.Ordinal)
                && !paragraph.Contains("is read as a comment (bash joins it to the previous word)", StringComparison.Ordinal),
                "P3-54 docs/contracts P3-34 paragraph: piped groups, # after a continued word, arithmetic shift, run header forms, the P3-52 runs (P3-52 limits superseded) | " + Short(paragraph));
            // P3-56: the contract states the block header forms (with a YAML comment, the folded >- and >+), the reconciled
            // block-header sentence, the && rule in a piped group, the removed block indentation (a quote after a # read
            // as text), and cites the P3-54 runs; the superseded P3-48/P3-50 and P3-54 wordings are negatively pinned.
            Check(paragraph.Contains("only a YAML `run:` block header is a block header, never joined (any other line ending in `|` is joined)", StringComparison.Ordinal)
                && paragraph.Contains("a `run: |`, `run: |-`, `run: |+`, `run: >`, `run: >-` or `run: >+` line, also with a YAML `#` comment after the indicator, opens a block (a folded `>`, `>-` or `>+` block is scanned line by line, not folded)", StringComparison.Ordinal)
                && paragraph.Contains("a grep followed by `&&` inside a group piped onward counts when its and-list ends the group (`{ grep x && echo; } | cut`): bash -e ignores the failure inside the and-list, so only the group's status carries it; an and-list followed by `;` and another command in its group is not counted (`{ grep x && echo; echo; } | cut`: the failure is dropped), unless the grep was already piped or substituted or the and-list ends an inner group (both counted, safe side)", StringComparison.Ordinal)
                && paragraph.Contains("the YAML block indentation is removed first (the block's first non-blank line sets it; a text without a run header loses its least indentation), so a `#` after blanks on a continued line is a comment as in bash, and a quote opened after a `#` read as text opens as in bash (a quote in a comment opens nothing)", StringComparison.Ordinal)
                && paragraph.Contains("P3-54 relay306 CI red 45925602540, green 45925705461", StringComparison.Ordinal)
                && !paragraph.Contains("only a YAML `run: |` line is a block header", StringComparison.Ordinal)
                && !paragraph.Contains("a `run: |`, `run: |-`, `run: |+` or `run: >` line opens a block", StringComparison.Ordinal)
                && !paragraph.Contains("the YAML block indentation is kept", StringComparison.Ordinal),
                "P3-56 docs/contracts P3-34 paragraph: block header forms with a comment and >-/>+, reconciled header sentence, && in a piped group, block indentation removed, the P3-54 runs (P3-54 wordings superseded) | " + Short(paragraph));
            // P3-58: the contract states the indentation indicator, the or-list after an and-list in a group piped onward,
            // the exact heredoc delimiter match, the reconciled run-block scan sentence, and cites the P3-56 runs; the
            // superseded P3-52 wordings are negatively pinned.
            Check(paragraph.Contains("a block header may also carry a YAML indentation indicator (a digit 1 to 9 before or after the chomping indicator: `run: |2`, `run: |-2`, `run: >2+`), which sets the block indentation to the `run` key's column plus the digit (a deeper line keeps its extra blanks, as bash reads it)", StringComparison.Ordinal)
                && paragraph.Contains("an or-list other than `|| true` or `|| :` after such an and-list (`{ grep x && echo || echo n; } | cut`) keeps the grep counted (safe side: the or-list's own status is not read)", StringComparison.Ordinal)
                && paragraph.Contains("the delimiter line is matched exactly (`<<` takes the line verbatim, `<<-` strips its leading tabs only; the YAML block indentation is removed first, so a delimiter indented deeper than the block or followed by a blank ends nothing)", StringComparison.Ordinal)
                && paragraph.Contains("only the lines of a YAML `run:` block (any block header form named below) or a single-line `run:` value are scanned (the `name`, `if` and other YAML-level lines are blanked, so an apostrophe there cannot mask the run lines)", StringComparison.Ordinal)
                && paragraph.Contains("P3-56 relay310 CI red 45978123054, green 45979823600", StringComparison.Ordinal)
                && !paragraph.Contains("only the lines of a YAML `run: |` block are scanned", StringComparison.Ordinal)
                && !paragraph.Contains("the delimiter line is matched ignoring its indentation", StringComparison.Ordinal),
                "P3-58 docs/contracts P3-34 paragraph: indentation indicator, or-list after an and-list in a piped group, exact heredoc delimiter, reconciled run-block scan sentence, the P3-56 runs (P3-52 wordings superseded) | " + Short(paragraph));
            // P3-60: the contract states the or-list after an unpiped grep in a group piped onward (the P3-48 'any other
            // or-list' wording kept, now true there too), the oversized indentation indicator, the blanked header line, and
            // cites the P3-58 runs.
            Check(paragraph.Contains("any other or-list (`|| echo`, `|| exit 0`) counts as unguarded (safe side)", StringComparison.Ordinal)
                && paragraph.Contains("a grep followed by such an or-list inside a group piped onward counts too, also when the grep is not piped (`{ grep x || echo; } | cut`: the walk goes on to the group's end as after `&&`, and a `;` and another command in the group drop it; the or-list's own status is not read), and an or-true after the group or after a `$( ... )` assignment guards it (`n=$(grep x || echo 0) || true`)", StringComparison.Ordinal)
                && paragraph.Contains("an indicator larger than a content line's indentation is not refused: YAML ends the block at such a line, so the workflow would not load, and the line is still scanned with all its indentation removed (`run: |4` over a line indented 2)", StringComparison.Ordinal)
                && paragraph.Contains("the header line itself is blanked for every header form (its `|` is never read as a pipe), so a `run: |` line inside a block is shell and joined to the next line", StringComparison.Ordinal)
                && paragraph.Contains("P3-58 relay315 CI red 46467769272, green 46468194699", StringComparison.Ordinal),
                "P3-60 docs/contracts P3-34 paragraph: or-list after an unpiped grep in a piped group, oversized indentation indicator, blanked header line, the P3-58 runs | " + Short(paragraph));
            // P3-62: the comments of this file describe the line join as it is (ShellOnly blanks every block header line
            // first, so the join reads no header): the superseded P3-48/P3-50 join wording is gone from every comment, and
            // andList's or-list role is commented. CommentText keeps only the comments, their text joined by single blanks
            // (so a phrase wrapped over two comment lines is found, and the phrases below, in code, are not).
            // P3-64: every comment is read, a whole-line `//` comment, a `//` comment after code and a `/* ... */` block,
            // in source order. String and char literals are skipped, so a `//` or `/*` inside them is no comment: a regular
            // string to its closing quote (backslash escapes), a verbatim string (`@"`, `$@"`, `@$"`; doubled quotes) to
            // its closing quote across lines, a char literal to its closing apostrophe. An interpolation hole is read as
            // string text, so a quoted string inside a hole is paired off as two strings around the code between them;
            // stated limit: a comment marker in that code would be read (this file has none). Raw string literals are
            // read by their quote runs (P3-73 and P3-75 below; this file has none).
            // P3-69: the same walk also lists every interpolated (`$"`, `$@"`, `@$"`) and raw (three quotes) literal it opens
            // outside comments and other literals (ReadCode), so "this file has none" is pinned by a source check below.
            // P3-71: a raw opener followed only by blanks to its line end opens a multi-line raw literal; the quote run
            // that closes it belongs to it and is not listed, so a multi-line raw literal is listed once.
            // P3-73: the opener's whole quote run is read (three or more quotes, not after `@`): a one-line raw literal is
            // skipped to the first run of as many quotes on its line (a comment marker inside it is not read), and a
            // multi-line one is closed by the first later run at least as long, a shorter run inside it being text, not
            // an opener.
            // P3-75: the inner lines of a multi-line raw literal are skipped with it, from the opener's line end to that
            // closing run, so a comment marker on them is not read. A closing run not alone on its line still closes it
            // (the C# compiler refuses that literal); a double-dollar raw literal is skipped as any raw literal is, its
            // holes read as raw text, and listed as interpolated raw (P3-77); an unterminated one-line raw literal ends at
            // its line end, and an unterminated multi-line one runs to the end of the text.
            // P3-77: a raw opener after `$` (single or double dollar) is listed as interpolated raw, a label of its own.
            static string CommentText(string code) => ReadCode(code).Comments;
            static (string Comments, List<string> Openers) ReadCode(string code)
            {
                var text = code.Replace("\r\n", "\n", StringComparison.Ordinal);
                var parts = new List<string>();
                var openers = new List<string>();
                for (var i = 0; i < text.Length; i++)
                {
                    var c = text[i];
                    var next = i + 1 < text.Length ? text[i + 1] : '\0';
                    if (c == '/' && next == '/')
                    {
                        var end = text.IndexOf('\n', i);
                        if (end < 0) end = text.Length;
                        parts.Add(text[(i + 2)..end].Trim());
                        i = end;
                    }
                    else if (c == '/' && next == '*')
                    {
                        var end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                        if (end < 0) end = text.Length;
                        parts.Add(text[(i + 2)..end].Trim());
                        i = end + 1;
                    }
                    else if (c == '\'')
                    {
                        var end = next == '\\' ? text.IndexOf('\'', i + 3) : i + 2;
                        i = end < 0 || end >= text.Length ? text.Length : end;
                    }
                    else if (c == '"')
                    {
                        var verbatim = (i > 0 && text[i - 1] == '@') || (i > 1 && text[i - 1] == '$' && text[i - 2] == '@');
                        var run = 0;
                        while (i + run < text.Length && text[i + run] == '"') run++;
                        if (run >= 3 && !verbatim)
                        {
                            // P3-73: the whole quote run is read and opens a raw literal (P3-77: interpolated after `$`).
                            var rawLabel = i > 0 && text[i - 1] == '$' ? "interpolated raw at line " : "raw at line ";
                            openers.Add(rawLabel + N(text.AsSpan(0, i).Count('\n') + 1));
                            var rawEnd = text.IndexOf('\n', i);
                            if (rawEnd < 0) rawEnd = text.Length;
                            if (text[(i + run)..rawEnd].Trim().Length == 0)
                            {
                                // P3-75: a multi-line raw literal is skipped whole, its inner lines included, to the end
                                // of the first later run at least as long as its opener's (or to the end of the text).
                                var closeRun = text.IndexOf(new string('"', run), rawEnd, StringComparison.Ordinal);
                                if (closeRun < 0) { i = text.Length; continue; }
                                while (closeRun < text.Length && text[closeRun] == '"') closeRun++;
                                i = closeRun - 1;
                                continue;
                            }
                            var close = text.IndexOf(new string('"', run), i + run, rawEnd - (i + run), StringComparison.Ordinal);
                            if (close < 0) { i = rawEnd - 1; continue; }
                            while (close < text.Length && text[close] == '"') close++;
                            i = close - 1;
                            continue;
                        }
                        if ((i > 0 && text[i - 1] == '$') || (i > 1 && text[i - 1] == '@' && text[i - 2] == '$'))
                            openers.Add("interpolated at line " + N(text.AsSpan(0, i).Count('\n') + 1));
                        var j = i + 1;
                        while (j < text.Length)
                        {
                            if (verbatim && text[j] == '"' && j + 1 < text.Length && text[j + 1] == '"') { j += 2; continue; }
                            if (text[j] == '"' || (!verbatim && text[j] == '\n')) break;
                            j += !verbatim && text[j] == '\\' ? 2 : 1;
                        }
                        i = j;
                    }
                }
                return (Regex.Replace(string.Join(" ", parts), @"\s+", " ").Trim(), openers);
            }
            var staleJoinWording = new[] { "except a YAML block scalar header", "is excluded from the join", "not a YAML `run:` block header" };
            var comments = CommentText(source);
            var staleFound = staleJoinWording.Where(p => comments.Contains(p, StringComparison.Ordinal)).ToList();
            const string StaleSample = "    // P3-48: joined, except a\n    // YAML block scalar header (`run: |`).\n    var s = \"is excluded from the join\";";
            Check(staleFound.Count == 0
                && comments.Contains("ShellOnly blanks every block header line before the join", StringComparison.Ordinal)
                && comments.Contains("andList is also set at an or-list", StringComparison.Ordinal)
                && CommentText(StaleSample).Contains(staleJoinWording[0], StringComparison.Ordinal)
                && !CommentText(StaleSample).Contains(staleJoinWording[1], StringComparison.Ordinal),
                "P3-62 tests/mcp/GenerateTypologyToolTests.cs comments: the line join is described without the removed run-header exclusion, andList's or-list role is commented (stale wording self-tested) | stale ["
                + string.Join(" ; ", staleFound) + "]");
            // P3-62: the contract calls the counted or-list in a piped group a safe-side over-count, labels the YAML
            // would-not-load claims as reasoned, states the shallow block line, and cites the P3-60 runs.
            Check(paragraph.Contains("(`n=$(grep x || echo 0) || true`), a safe-side over-count (bash runs the or-list when the grep fails, so `{ grep x || echo; } | cut` cannot fail the step through the grep, yet it is counted)", StringComparison.Ordinal)
                && paragraph.Contains("(`run: |4` over a line indented 2); a block line indented less than the block's first non-blank line but deeper than the `run` key is scanned the same way, with all its indentation removed (YAML ends the block there too); both would-not-load claims are reasoned from the YAML block scalar rules (a content line indented less than the block's indentation ends the block), not measured by a YAML load", StringComparison.Ordinal)
                && paragraph.Contains("P3-60 relay319 CI red 46572362923, green 46574647896", StringComparison.Ordinal),
                "P3-62 docs/contracts P3-34 paragraph: the or-list in a piped group a safe-side over-count, YAML would-not-load claims reasoned, the shallow block line, the P3-60 runs | " + Short(paragraph));
            // P3-64: the stale-wording check also refuses the removed P3-54 sentence (that the other block header forms
            // lack a trailing pipe) by a broader pattern: a header named before a negated "end in" in one clause, refused
            // in every comment of this file and in the contract paragraph (self-tested on the removed sentence as it was
            // wrapped over two comment lines, and on the current join comment). CommentText reads every comment, also a
            // `//` comment after code and a block comment (self-tests: a trailing comment is read; a `//` inside a string,
            // a verbatim string or next to a char literal is not). The P3-50 self-test comment names every block header
            // form. andList keeps its name: its walk-to-group-end role is commented right above its declaration, which
            // this check pins (self-tested: a comment cut off by a blank line, or a moved one, is not read as above it).
            // P3-66: one level of parentheses inside the clause is read (`\([^()]*\)`), so a parenthesis no longer splits it.
            var staleHeaderPipe = new Regex(@"\bheaders?\b(?:[^.;()]|\([^()]*\))*\bdo(?:es)? not end in\b", RegexOptions.IgnoreCase);
            const string RemovedP354 = "                // P3-50: the text is masked whole (quoting across lines); only a YAML `run: |` line is excluded from the\n"
                + "                // join (P3-54: the `|-`, `|+` and `>` headers ShellOnly recognises do not end in `|`); and a line that";
            const string TrailingSample = "    var n = 1; // trailing: except a YAML block scalar header\n    var m = 2;";
            const string StringSample = "var s = \"// x is excluded from the join\"; var c = '\"'; var v = @\"q \"\" // w\"; var d = '/'; /* block */ // kept";
            static string CommentAbove(string code, string declaration)
            {
                var lines = code.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
                var at = Array.FindIndex(lines, l => l.Trim() == declaration);
                var block = new List<string>();
                for (var k = at - 1; at > 0 && k >= 0 && lines[k].Trim().StartsWith("//", StringComparison.Ordinal); k--) block.Insert(0, lines[k].Trim()[2..].Trim());
                return Regex.Replace(string.Join(" ", block), @"\s+", " ");
            }
            const string AndListDeclaration = "var andList = false;";
            var andListComment = CommentAbove(source, AndListDeclaration);
            var commentSelfTests = new (string Name, bool Passed)[]
            {
                ("removed P3-54 sentence refused", staleHeaderPipe.IsMatch(CommentText(RemovedP354))),
                ("current join comment accepted", !staleHeaderPipe.IsMatch("ShellOnly blanks every block header line before the join (every header form, with or without a trailing `|`), so the join reads no header")),
                ("trailing comment read", CommentText(TrailingSample).Contains(staleJoinWording[0], StringComparison.Ordinal)),
                ("strings and chars skipped", CommentText(StringSample) == "block kept"),
                ("comment above read", CommentAbove("x();\n    // walk on\n    " + AndListDeclaration, AndListDeclaration) == "walk on"),
                ("blank line cuts", CommentAbove("// walk on\n\n" + AndListDeclaration, AndListDeclaration).Length == 0),
                ("no declaration", CommentAbove("// walk on\nvar other = false;", AndListDeclaration).Length == 0),
            };
            var failedCommentSelfTests = commentSelfTests.Where(t => !t.Passed).Select(t => t.Name).ToList();
            var staleHeaderFound = staleHeaderPipe.Matches(comments).Select(m => m.Value).Concat(staleHeaderPipe.Matches(paragraph).Select(m => "contract: " + m.Value)).ToList();
            Check(staleHeaderFound.Count == 0 && failedCommentSelfTests.Count == 0
                && comments.Contains("P3-50: only a YAML run: block header is a block header (every form: run: |, |-, |+, >, >-, >+, also with a # comment or an indentation indicator); any other line ending in a colon and a pipe is joined.", StringComparison.Ordinal)
                && !comments.Contains("P3-50: only a YAML run: | line is a block header", StringComparison.Ordinal)
                && andListComment.Contains("despite its name, andList is also set at an or-list other than or-true after the grep", StringComparison.Ordinal)
                && andListComment.Contains("the walk goes on to the group's end", StringComparison.Ordinal),
                "P3-64 tests/mcp/GenerateTypologyToolTests.cs comments: the removed P3-54 header sentence refused (comments and contract), trailing and block comments read, the P3-50 self-test comment names every header form, andList's role commented above its declaration ("
                + N(commentSelfTests.Length) + " self-tests) | stale [" + string.Join(" ; ", staleHeaderFound) + "], failed self-tests [" + string.Join(" ; ", failedCommentSelfTests) + "], above andList: " + Short(andListComment));
            // P3-64: the contract keeps the would-not-load claims reasoned and states why no YAML load probe runs (pinned
            // against tests/mcp's project file: no package reference, no YAML parser), states the shallow-line join, and
            // cites the P3-62 runs.
            var testProject = File.ReadAllText(Path.Combine(root, "tests", "mcp", "Bim.Mcp.Tests.csproj"));
            Check(paragraph.Contains("not measured by a YAML load, and no YAML load probe is run: neither the .NET 8 base library nor `tests/mcp`'s references hold a YAML parser (its project file has no package reference), and adding one would change that project file and its dependencies, outside this test-only change", StringComparison.Ordinal)
                && paragraph.Contains("a shallow line ending in `|` is joined to the next line like any other line (a guard on the next line counts, and a grep on the next line is piped)", StringComparison.Ordinal)
                && paragraph.Contains("P3-62 relay325 CI red 46709057401, green 46711457566", StringComparison.Ordinal)
                && !testProject.Contains("PackageReference", StringComparison.Ordinal)
                && !testProject.Contains("yaml", StringComparison.OrdinalIgnoreCase),
                "P3-64 docs/contracts P3-34 paragraph: YAML claims stay reasoned with the reason no load probe runs (tests/mcp has no package reference or YAML parser), the shallow-line join, the P3-62 runs | package reference "
                + testProject.Contains("PackageReference", StringComparison.Ordinal) + " | " + Short(paragraph));
            // P3-66: the stale-header pattern reads one level of parentheses inside its clause, so a rewording split by a
            // parenthesis is refused, while a full stop still ends the clause and a nested parenthesis is not read (all
            // self-tested). The CommentText limits stated above are self-tested as read: a comment marker inside a string
            // in an interpolation hole is read, and a hole whose strings hold no marker adds nothing; a raw string literal
            // is skipped by its quote runs (P3-73, P3-75), so a marker on an inner line of a multi-line raw literal is
            // not read, nor one inside a one-line raw literal; a raw opener after `$` is listed as interpolated raw
            // (P3-77), the label ReadCode gives it (checked against that label since P3-79). The header
            // comment above StdioStderrRun names the P3-50 block header by its current reading and records P3-66; the
            // historical P3-50 wording that named one header form only is refused in every comment (self-tested).
            // P3-69: the nested-parenthesis limit's example, shared with the contract check below.
            const string NestedParenthesisSample = "the headers (forms (dash)) do not end in `|`";
            const string ParenthesisedHeader = "    // P3-54: the other headers (dash and plus forms) do not end in `|`.";
            const string StdioStderrRunDeclaration = "static void StdioStderrRun(string root, string work, string dotnet, Func<string, JsonObject> call, Action<bool, string> check)";
            var staleP350Header = new Regex(@"only a YAML `?run: \|`? line");
            var readerSelfTests = new (string Name, bool Passed)[]
            {
                ("parenthesised header rewording refused", staleHeaderPipe.IsMatch(CommentText(ParenthesisedHeader))),
                ("full stop still ends the clause", !staleHeaderPipe.IsMatch("the headers (all forms) are blanked. Lines do not end in `|`")),
                ("nested parenthesis not read", !staleHeaderPipe.IsMatch(NestedParenthesisSample)),
                ("hole string marker read", CommentText("var s = $\"x {Q(\"/* hole */\")} y\";") == "hole"),
                ("hole strings paired off", CommentText("var s = $\"x {Q(\"a\")} y\"; // kept") == "kept"),
                // P3-75: inverted, the inner lines of a multi-line raw literal are skipped with it.
                ("raw inner line skipped", CommentText("var r = \"\"\"\n    // raw\n    \"\"\"; // kept") == "kept"),
                ("one-line raw skipped", CommentText("var r = \"\"\" // raw \"\"\"; // kept") == "kept"),
                ("historical P3-50 header wording refused", staleP350Header.IsMatch(CommentText("    // treats only a YAML `run: |` line as a block header"))),
            };
            var failedReaderSelfTests = readerSelfTests.Where(t => !t.Passed).Select(t => t.Name).ToList();
            // P3-89: the reader self-tests' pin sits right after its array (moved here from the P3-69 block below) and
            // is read through CountPinProblems in the P3-69 check; both messages print its count through CountShown.
            const int ReaderSelfTestCount = 8;
            var readerCountPin = (Name: "readerSelfTests", Entries: readerSelfTests.Length, Pinned: ReaderSelfTestCount);
            var historicalFound = staleP350Header.Matches(comments).Select(m => m.Value).ToList();
            var runHeader = CommentAbove(source, StdioStderrRunDeclaration);
            Check(failedReaderSelfTests.Count == 0 && historicalFound.Count == 0
                && runHeader.Contains("treats a YAML `run:` block header line as a block header (every header form since P3-54)", StringComparison.Ordinal)
                && runHeader.Contains("P3-66. The stale-header pattern reads one level of parentheses", StringComparison.Ordinal),
                "P3-66 tests/mcp/GenerateTypologyToolTests.cs comments: a parenthesised stale-header rewording refused, CommentText's interpolation-hole and raw-literal readings self-tested, the StdioStderrRun header without the historical P3-50 wording ("
                + CountShown(readerCountPin) + ") | historical [" + string.Join(" ; ", historicalFound) + "], failed self-tests ["
                + string.Join(" ; ", failedReaderSelfTests) + "], header: " + Short(runHeader));
            // P3-66: the contract states the comment reader's readings (the parenthesis in a stale-header clause, the
            // interpolation hole, the raw literal) and cites the P3-64 runs.
            Check(paragraph.Contains("the comments of this section's test file are read by a small lexer (whole-line and trailing `//` comments and `/* */` blocks; string, verbatim and char literals skipped): an interpolation hole is read as string text, so a comment marker inside a string in a hole is read, and a raw string literal is skipped whole by its quote runs (P3-73, P3-75), so a comment marker on an inner line of a multi-line raw literal is not read (both self-tested; the file has neither); a stale header wording is refused when a header is named before a negated `end in` in one clause, one level of parentheses inside the clause included (self-tested)", StringComparison.Ordinal)
                && paragraph.Contains("P3-64 relay331 CI red 46837029763, green 46839991741", StringComparison.Ordinal),
                "P3-66 docs/contracts P3-34 paragraph: the comment reader's readings (parenthesis in a stale-header clause, interpolation hole, raw literal), the P3-64 runs | " + Short(paragraph));
            // P3-69: the contract's "the file has neither" (no interpolated or raw string literal in this file) is pinned:
            // ReadCode lists no literal opener in this file's source, while a planted copy of the source holding one
            // interpolated (`$"`, `$@"`, `@$"`) or raw literal is refused, and a verbatim string ending in `$` (as the
            // regex patterns above) is no opener (all self-tested). The P3-66 reader self-test array is pinned at
            // ReaderSelfTestCount entries (P3-91: the constant and its pin sit right after readerSelfTests, in the P3-66
            // block above); upkeep rule: a reader self-test added to or removed from readerSelfTests updates
            // ReaderSelfTestCount and the contract's count of them in the same change.
            var openersFound = ReadCode(source).Openers;
            var literalSelfTests = new (string Name, bool Passed)[]
            {
                ("planted interpolated refused", ReadCode(source + "\n    var planted = $\"x\";\n").Openers.Count == 1),
                ("planted verbatim interpolated refused", ReadCode(source + "\n    var planted = $@\"x\";\n").Openers.Count == 1
                    && ReadCode(source + "\n    var planted = @$\"x\";\n").Openers.Count == 1),
                // P3-71: exactly one opener (the closing quotes of the multi-line raw literal are not counted).
                ("planted raw refused", ReadCode(source + "\n    var planted = \"\"\"\n        x\n        \"\"\";\n").Openers.Count == 1),
                ("verbatim ending in $ no opener", ReadCode("var v = @\"^a$\"; var s = \"$\";").Openers.Count == 0),
            };
            var failedLiteralSelfTests = literalSelfTests.Where(t => !t.Passed).Select(t => t.Name).ToList();
            var readerCountProblems = CountPinProblems(readerCountPin);
            Check(openersFound.Count == 0 && failedLiteralSelfTests.Count == 0 && readerCountProblems.Count == 0,
                "P3-69 tests/mcp/GenerateTypologyToolTests.cs source: no interpolated or raw string literal (planted copies refused, "
                + N(literalSelfTests.Length) + " self-tests), P3-66 reader self-tests pinned at " + N(ReaderSelfTestCount) + " | openers ["
                + string.Join(" ; ", openersFound) + "], failed self-tests [" + string.Join(" ; ", failedLiteralSelfTests) + "], reader self-tests "
                + CountShown(readerCountPin));
            // P3-69: the contract names the nested-parenthesis limit with its example, states the source pin and the reader
            // self-test count with its upkeep rule, and cites the P3-66 runs.
            Check(paragraph.Contains("a nested parenthesis is not read, so a rewording that nests one (`` " + NestedParenthesisSample + " ``) is not refused (a stated limit, self-tested)", StringComparison.Ordinal)
                && paragraph.Contains("that the file has neither is pinned by a source check that lists every interpolated and raw string literal the lexer opens outside comments and other literals (a planted copy holding one fails)", StringComparison.Ordinal)
                && paragraph.Contains("the comment reader's P3-66 self-tests number " + N(ReaderSelfTestCount) + " (pinned; a reader self-test added or removed updates the pin and this count in the same change)", StringComparison.Ordinal)
                && paragraph.Contains("P3-66 relay340 CI red 47038924898, green 47040617370", StringComparison.Ordinal),
                "P3-69 docs/contracts P3-34 paragraph: the nested-parenthesis limit with its example, the literal-free source pin, the "
                + N(ReaderSelfTestCount) + " reader self-tests and upkeep rule, the P3-66 runs | " + Short(paragraph));
            // P3-71: the contract states that a planted multi-line raw literal opens exactly one literal (its closing
            // quotes are not counted as a second opener) and cites the P3-69 runs.
            Check(paragraph.Contains("P3-71: a planted multi-line raw literal opens exactly one (its closing quotes, alone on their line, end it and are not counted as a second opener; self-tested)", StringComparison.Ordinal)
                && paragraph.Contains("P3-69 relay346 CI red 47156634506, green 47159416634", StringComparison.Ordinal),
                "P3-71 docs/contracts P3-34 paragraph: a planted multi-line raw literal opens exactly one, the P3-69 runs | " + Short(paragraph));
            // P3-73: ReadCode reads a raw opener's whole quote run, so a four-quote raw literal, and three quotes inside one,
            // are read as one literal; planted one-line copies (the blank-content edge included), own-line opener copies
            // and four-quote copies are pinned at their exact opener counts; since P3-75 the inner lines of a multi-line
            // raw literal are skipped with it (self-tested here), so a comment on them is not read.
            var rawRunSelfTests = new (string Name, bool Passed)[]
            {
                ("one-line raw one opener", ReadCode(source + "\n    var planted = \"\"\"x\"\"\";\n").Openers.Count == 1),
                ("blank one-line raw edge one opener", ReadCode(source + "\n    var planted = \"\"\" \"\"\";\n").Openers.Count == 1),
                ("two one-line raw two openers", ReadCode(source + "\n    var a = \"\"\"x\"\"\"; var b = \"\"\"y\"\"\";\n").Openers.Count == 2),
                ("own-line opener one opener", ReadCode(source + "\n    var planted =\n        \"\"\"\n        x\n        \"\"\";\n").Openers.Count == 1),
                ("four-quote one-line with three inside one opener", ReadCode(source + "\n    var planted = \"\"\"\" a \"\"\" b \"\"\"\";\n").Openers.Count == 1),
                ("four-quote multi-line with three inside one opener", ReadCode(source + "\n    var planted = \"\"\"\"\n        a \"\"\" b\n        \"\"\"\";\n").Openers.Count == 1),
                ("own-line four-quote opener one opener", ReadCode(source + "\n    var planted =\n        \"\"\"\"\n        \"\"\"\n        \"\"\"\";\n").Openers.Count == 1),
                ("four-quote then three-quote two openers", ReadCode("var r = \"\"\"\"\n    \"\"\"\n    \"\"\"\";\nvar s = \"\"\"\n    x\n    \"\"\";").Openers.Count == 2),
                ("code after a four-quote literal read", ReadCode("var r = \"\"\"\" a \"\"\" b \"\"\"\"; var s = $\"x\";").Openers.Count == 2),
                ("four-quote one-line marker skipped", CommentText("var r = \"\"\"\" /* x \"\"\" y */ \"\"\"\"; // kept") == "kept"),
                // P3-75: inverted, the inner lines of a four-quote raw literal are skipped with it.
                ("four-quote inner line skipped", CommentText("var r = \"\"\"\"\n    // raw\n    \"\"\"\"; // kept") == "kept"),
            };
            var failedRawRunSelfTests = rawRunSelfTests.Where(t => !t.Passed).Select(t => t.Name).ToList();
            Check(ReadCode(source).Openers.Count == 0 && failedRawRunSelfTests.Count == 0,
                "P3-73 tests/mcp/GenerateTypologyToolTests.cs source: a raw opener's quote run read whole, planted one-line, own-line and four-quote raw copies at their exact opener counts, inner lines skipped since P3-75 ("
                + N(rawRunSelfTests.Length) + " self-tests) | failed self-tests [" + string.Join(" ; ", failedRawRunSelfTests) + "]");
            // P3-73: the contract states the quote-run reading and the pinned plants, and cites the P3-71 runs; since P3-77
            // the inner-line reading is stated once, in the P3-75 sentence (the P3-73 sentence points to it).
            const string RawRunSentence = "P3-73: a raw opener's whole quote run is read (three or more quotes, not after `@`): a one-line raw literal ends at the first run of as many quotes on its line, so a four-quote literal holding three quotes is one literal and a comment marker inside it is not read; an opener followed only by blanks to its line end opens a multi-line raw literal, closed by the first later run at least as long (a shorter run inside it, such as three quotes in a four-quote literal, is text, not an opener), its inner lines read as the P3-75 sentence states; planted one-line (`\"\"\" \"\"\"` included), own-line opener and four-quote copies open exactly the raw literals they hold (all self-tested)";
            Check(paragraph.Contains(RawRunSentence, StringComparison.Ordinal)
                && paragraph.Contains("P3-71 relay352 CI red 47285046559, green 47286671094", StringComparison.Ordinal),
                "P3-73 docs/contracts P3-34 paragraph: the raw quote-run reading, the pinned plants, the inner-line reading pointed to the P3-75 sentence, the P3-71 runs | " + Short(paragraph));
            // P3-75: the stale raw-literal wordings of the P3-64, P3-66 and P3-71 comments (raw literals not followed, the
            // closing three quotes read as an opener, the inner lines read as code) are gone from every comment of this
            // file and from the contract (a planted copy of the source restoring the P3-64, the P3-66 (P3-77, below) or
            // the P3-71 comment is refused), and the raw validity plants are pinned at their reading: a closing run not
            // alone on its line still closes the literal (the C# compiler refuses it; the code after it is read), a
            // double-dollar interpolated raw literal is listed once, with the interpolated raw label since P3-77, its
            // holes read as raw text, an unterminated one-line raw literal ends at its line end and an unterminated
            // multi-line one runs to the end of the text.
            var staleRawWording = new[] { "raw string literals are not followed", "quotes read as a raw opener then close it", "inner lines are still read as code", "marker on an inner line of a multi-line raw literal is read" };
            const string StaleP364 = "\n    // stated limit: a comment marker in that code would be read (this file has none), and raw string literals\n    // are not followed (this file has none).\n";
            const string StaleP371 = "\n    // P3-71: a raw opener followed only by blanks to its line end opens a multi-line raw literal; the next three\n    // quotes read as a raw opener then close it and are not listed (rawOpen), so a multi-line raw literal is\n";
            // P3-77: one finder, StaleRaw, reads the stale raw wordings for the check below and for every planted copy.
            List<string> StaleRaw(string commentText, string contract) => staleRawWording.Where(p => commentText.Contains(p, StringComparison.Ordinal)).Concat(staleRawWording.Where(p => contract.Contains(p, StringComparison.Ordinal)).Select(p => "contract: " + p)).ToList();
            var staleRawFound = StaleRaw(comments, paragraph);
            var rawValiditySelfTests = new (string Name, bool Passed)[]
            {
                ("planted P3-64 comment refused", StaleRaw(CommentText(source + StaleP364), paragraph).SequenceEqual(new[] { staleRawWording[0] })),
                ("planted P3-71 comment refused", StaleRaw(CommentText(source + StaleP371), paragraph).SequenceEqual(new[] { staleRawWording[1] })),
                ("closing run not alone on its line closes", CommentText("var r = \"\"\"\n    // raw\n    x \"\"\"; // kept") == "kept"
                    && ReadCode("var r = \"\"\"\n    x \"\"\"; var s = $\"y\";").Openers.Count == 2),
                // P3-77: the opener is listed with the interpolated raw label.
                ("double-dollar raw one interpolated raw opener, hole read as raw text", CommentText("var r = $$\"\"\"x {{Q(\"/* hole */\")}} y\"\"\"; // kept") == "kept"
                    && string.Join(" ; ", ReadCode("var r = $$\"\"\"x {{Q(\"/* hole */\")}} y\"\"\";").Openers) == "interpolated raw at line 1"),
                ("planted double-dollar multi-line raw one opener", ReadCode(source + "\n    var planted = $$\"\"\"\n        {{x}} // y\n        \"\"\";\n").Openers.Count == 1),
                ("unterminated one-line raw ends at its line end", CommentText("var r = \"\"\"x // raw\n// kept") == "kept"
                    && ReadCode("var r = \"\"\"x\nvar s = $\"y\";").Openers.Count == 2),
                ("unterminated multi-line raw runs to the end", CommentText("var r = \"\"\"\n    // raw\n    x;") == ""
                    && ReadCode("var r = \"\"\"\n    x;\nvar s = $\"y\";").Openers.Count == 1),
            };
            var failedRawValiditySelfTests = rawValiditySelfTests.Where(t => !t.Passed).Select(t => t.Name).ToList();
            Check(staleRawFound.Count == 0 && failedRawValiditySelfTests.Count == 0 && ReadCode(source).Openers.Count == 0,
                "P3-75 tests/mcp/GenerateTypologyToolTests.cs comments and source: stale raw-literal wordings refused (comments and contract), raw inner lines skipped, raw validity plants pinned ("
                + N(rawValiditySelfTests.Length) + " self-tests) | stale [" + string.Join(" ; ", staleRawFound) + "], failed self-tests ["
                + string.Join(" ; ", failedRawValiditySelfTests) + "]");
            // P3-75: the contract states the skipped inner lines, the raw validity plants and the reworded comments, and
            // cites the P3-73 runs.
            const string RawValiditySentence = "P3-75: the inner lines of a multi-line raw literal are skipped with it (from the opener's line end to the first later run at least as long), so a comment marker on them is not read; a closing run not alone on its line (`x \"\"\";`, refused by the C# compiler) still closes the literal there and the code after it is read; a `$$\"\"\"` interpolated raw literal is listed once, with the interpolated raw label (P3-77), its holes read as raw text (a comment marker in a hole is not read); an unterminated one-line raw literal ends at its line end (the next line is read as code) and an unterminated multi-line one runs to the end of the text (all self-tested); the P3-64, P3-66 and P3-71 comments state this reading (a planted copy restoring the P3-64, the P3-66 or the P3-71 wording fails a stale-wording check)";
            Check(paragraph.Contains(RawValiditySentence, StringComparison.Ordinal)
                && paragraph.Contains("P3-73 relay358 CI red 47413424101, green 47415608585", StringComparison.Ordinal),
                "P3-75 docs/contracts P3-34 paragraph: raw inner lines skipped, the raw validity plants, the reworded comments, the P3-73 runs | " + Short(paragraph));
            // P3-77: a raw opener after `$` is listed with a label of its own, interpolated raw (a plain raw opener keeps
            // the raw label); a `//` comment inside a hole of a multi-line double-dollar raw literal is not read (the hole
            // is raw text); the P3-66 stale phrase has its own planted copy, refused by StaleRaw as the P3-64 and P3-71
            // copies are. Stated, not reworked: section 9 stops at its first failing check, since its check delegate
            // throws on a failure (SectionNineOnly's here, Check in tests/mcp's Program.cs), so a red run names one
            // failing check, not every one (both throws pinned).
            const string StaleP366 = "\n    // is read as regular strings (its quotes paired off, each string ending at its line end), so a marker on an\n    // inner line of a multi-line raw literal is read and one inside a one-line raw literal is not.\n";
            const string HoleCommentSample = "var r = $$\"\"\"\n    {{Q( // hole\n        x)}}\n    \"\"\"; // kept";
            var rawLabelSelfTests = new (string Name, bool Passed)[]
            {
                ("planted P3-66 comment refused", StaleRaw(CommentText(source + StaleP366), paragraph).SequenceEqual(new[] { staleRawWording[3] })),
                ("double-dollar raw interpolated raw label", string.Join(" ; ", ReadCode("var r = $$\"\"\"x {{y}} z\"\"\";").Openers) == "interpolated raw at line 1"),
                ("single-dollar raw interpolated raw label", string.Join(" ; ", ReadCode("var r = $\"\"\"x {y} z\"\"\";").Openers) == "interpolated raw at line 1"),
                ("plain raw keeps the raw label", string.Join(" ; ", ReadCode("var r = \"\"\"x\"\"\";").Openers) == "raw at line 1"),
                ("multi-line double-dollar hole comment not read", CommentText(HoleCommentSample) == "kept"
                    && string.Join(" ; ", ReadCode(HoleCommentSample).Openers) == "interpolated raw at line 1"),
            };
            var failedRawLabelSelfTests = rawLabelSelfTests.Where(t => !t.Passed).Select(t => t.Name).ToList();
            // P3-87: each count pin is declared right after its array, so a check message before the check that reads
            // the pin prints it through CountShown (the P3-79 pin read in the P3-79 check, as P3-85 states).
            const int RawLabelSelfTestCount = 5;
            var rawLabelCountPin = (Name: "rawLabelSelfTests", Entries: rawLabelSelfTests.Length, Pinned: RawLabelSelfTestCount);
            var testProgram = File.ReadAllText(Path.Combine(root, "tests", "mcp", "Program.cs"));
            // P3-79: the throw pin reads SectionNineOnly only up to its closing brace (the first line holding only `    }`
            // after its declaration line), so a copy of the throw planted after the method does not satisfy it.
            // P3-81: MethodBody assumes a class member indented 4 spaces with its declaration alone on its line (a
            // declaration indented otherwise, or followed by code on its line, is not found and the body is empty) and
            // that no inner line of the method holds only a closing brace indented 4 spaces: such a line (an inner line
            // of a raw literal, say) ends the slice there (both pinned by plants below); braces are not counted.
            static string MethodBody(string code, string declaration)
            {
                var text = code.Replace("\r\n", "\n", StringComparison.Ordinal);
                var start = text.IndexOf("\n    " + declaration + "\n", StringComparison.Ordinal);
                if (start < 0) return "";
                var end = text.IndexOf("\n    }\n", start, StringComparison.Ordinal);
                return end < 0 ? "" : text[(start + 5)..(end + 6)];
            }
            static bool ThrowsAtFirstFailure(string program, string code) =>
                program.Contains("void Check(bool condition,string name) { if(!condition) throw new Exception(name);", StringComparison.Ordinal)
                && MethodBody(code, "public static int SectionNineOnly()").Contains("if (!condition) throw new Exception(name);", StringComparison.Ordinal);
            var firstFailureStop = ThrowsAtFirstFailure(testProgram, source);
            Check(failedRawLabelSelfTests.Count == 0 && ReadCode(source).Openers.Count == 0 && firstFailureStop,
                "P3-77 tests/mcp/GenerateTypologyToolTests.cs source: interpolated raw label, a multi-line double-dollar hole comment not read, the P3-66 stale phrase planted and refused by StaleRaw, the first-failure stop pinned ("
                + CountShown(rawLabelCountPin) + ") | failed self-tests [" + string.Join(" ; ", failedRawLabelSelfTests) + "], first-failure stop " + firstFailureStop);
            // P3-77: the contract states the interpolated raw label, the hole comment, the P3-66 plant, the shared finder
            // and the first-failure stop, states the inner-line reading once (the P3-73 sentence no longer repeats it),
            // and cites the P3-75 runs.
            const string RawLabelSentence = "P3-77: a raw opener after `$` (`$\"\"\"` or `$$\"\"\"`) is listed with a label of its own, as an interpolated raw literal (a plain raw opener keeps the raw label), and a `//` comment inside a hole of a multi-line `$$\"\"\"` literal is not read (all self-tested); the P3-66 stale phrase has its own planted copy, refused, and every stale-wording plant is read by the same finder as the stale-wording check; the inner-line reading of a multi-line raw literal is stated once, in the P3-75 sentence (pinned); section 9 stops at its first failing check (its check throws on a failure, as `tests/mcp/Program.cs`'s does; pinned), so a red run names one failing check, not every one";
            var innerLineSentences = Regex.Matches(paragraph, "inner lines (?:of a multi-line raw literal )?are skipped with it").Count;
            Check(paragraph.Contains(RawLabelSentence, StringComparison.Ordinal) && innerLineSentences == 1
                && !paragraph.Contains("(P3-75; the earlier inner-line reading superseded)", StringComparison.Ordinal)
                && paragraph.Contains("P3-75 relay364 CI red 47496497007, green 47498220171", StringComparison.Ordinal),
                "P3-77 docs/contracts P3-34 paragraph: the interpolated raw label, the hole comment, the P3-66 plant, one inner-line sentence, the first-failure stop, the P3-75 runs | inner-line sentences "
                + N(innerLineSentences) + " | " + Short(paragraph));
            // P3-79: the P3-77 raw-label self-tests are pinned at RawLabelSelfTestCount entries (upkeep rule: one added to or
            // removed from rawLabelSelfTests updates this constant and the contract's count in the same change); a planted
            // `@$"""` or `$@"""` opener is read as a verbatim interpolated string (listed once as interpolated, its doubled
            // quotes read as escapes, the code after it read), not as a raw literal; the P3-66 comment block names the
            // interpolated raw label as ReadCode gives it; the first-failure throw pin reads SectionNineOnly only up to its
            // closing brace; no check name says the inner lines are left to P3-75 (the P3-73 contract check's name).
            // Stated, not reworked: section 9 still stops at its first failing check (the P3-77 pins kept).
            const string NineThrow = "if (!condition) throw new Exception(name);";
            var plantedLine = "interpolated at line " + N(source.Replace("\r\n", "\n", StringComparison.Ordinal).Count(c => c == '\n') + 2);
            var sectionNineBody = MethodBody(source, "public static int SectionNineOnly()");
            var followUpSelfTests = new (string Name, bool Passed)[]
            {
                ("planted at-dollar triple quote read as verbatim interpolated", ReadCode(source + "\n    var planted = @$\"\"\"x\"\"\";\n").Openers.SequenceEqual(new[] { plantedLine })
                    && CommentText("var r = @$\"\"\"x\"\"\"; // kept") == "kept"),
                ("planted dollar-at triple quote read as verbatim interpolated", ReadCode(source + "\n    var planted = $@\"\"\"x\"\"\";\n").Openers.SequenceEqual(new[] { plantedLine })
                    && CommentText("var r = $@\"\"\"x\"\"\"; // kept") == "kept"),
                ("at triple quote no opener", ReadCode("var r = @\"\"\"x\"\"\"; // kept").Openers.Count == 0),
                ("SectionNineOnly body ends at its closing brace", sectionNineBody.StartsWith("public static int SectionNineOnly()", StringComparison.Ordinal)
                    && sectionNineBody.EndsWith("\n    }", StringComparison.Ordinal) && sectionNineBody.Contains(NineThrow, StringComparison.Ordinal)
                    && !sectionNineBody.Contains("class StartupHook", StringComparison.Ordinal)),
                ("throw planted after the method refused", !ThrowsAtFirstFailure(testProgram, source.Replace(NineThrow, "if (!condition) return;", StringComparison.Ordinal) + "\n    // " + NineThrow + "\n")),
            };
            var failedFollowUpSelfTests = followUpSelfTests.Where(t => !t.Passed).Select(t => t.Name).ToList();
            const int FollowUpSelfTestCount = 5;
            var followUpCountPin = (Name: "followUpSelfTests", Entries: followUpSelfTests.Length, Pinned: FollowUpSelfTestCount);
            var p366Block = CommentAbove(source, "const string NestedParenthesisSample = \"" + NestedParenthesisSample + "\";");
            var interpolatedRawLabel = ReadCode("var r = $\"\"\"x\"\"\";").Openers.Single().Replace(" at line 1", "", StringComparison.Ordinal);
            var labelWording = p366Block.Contains("listed as " + interpolatedRawLabel + " (P3-77)", StringComparison.Ordinal);
            var staleCheckNames = names.Where(n => n.Contains("left to P3-75", StringComparison.Ordinal)).ToList();
            // P3-85: every self-test count pin is read once, through CountPinProblems (the check path), in the check of
            // the task that added it (P3-91: except the P3-66 reader pin, read in the P3-69 check): the P3-79 check reads
            // rawLabelSelfTests' pin, the P3-81 check followUpSelfTests', the P3-83 check methodBodySelfTests' and the P3-85 check p383SelfTests' (the direct Length comparisons
            // folded in); a planted mismatch goes through the same function, its pinned value bumped by hand.
            // P3-87: CountPin (moved here from the P3-83 block) sits right before CountPinProblems, which folds it; the
            // pin tuple's first element is Name.
            static string CountPin(string name, int entries, int pinned) =>
                entries == pinned ? "" : name + " has " + N(entries) + " entries, pinned at " + N(pinned);
            static List<string> CountPinProblems(params (string Name, int Entries, int Pinned)[] pins) =>
                pins.Select(p => CountPin(p.Name, p.Entries, p.Pinned)).Where(p => p.Length > 0).ToList();
            var rawLabelCountProblems = CountPinProblems(rawLabelCountPin);
            Check(failedFollowUpSelfTests.Count == 0 && rawLabelCountProblems.Count == 0 && labelWording && staleCheckNames.Count == 0
                && firstFailureStop && ReadCode(source).Openers.Count == 0,
                "P3-79 tests/mcp/GenerateTypologyToolTests.cs source: raw-label self-tests pinned at " + N(RawLabelSelfTestCount) + ", planted @$ and $@ triple quotes read as verbatim, the P3-66 comment names the "
                + interpolatedRawLabel + " label, the throw pin read to the method's end, the P3-73 check renamed (" + CountShown(followUpCountPin) + ") | failed self-tests ["
                + string.Join(" ; ", failedFollowUpSelfTests) + "], raw-label count pin [" + string.Join(" ; ", rawLabelCountProblems) + "], label wording " + labelWording + ", stale names ["
                + string.Join(" ; ", staleCheckNames) + "]");
            // P3-79: the contract states the follow-ups and the kept first-failure stop, and cites the P3-77 runs.
            var followUpSentence = "P3-79: the P3-77 raw-label self-tests number " + N(RawLabelSelfTestCount) + " (pinned; one added or removed updates the pin and this count in the same change); a planted `@$\"\"\"` or `$@\"\"\"` opener is read as a verbatim interpolated string, not a raw literal: listed once as interpolated (not interpolated raw), its doubled quotes read as escapes and the code after it read (self-tested); the P3-66 comment names the interpolated raw label as the reader gives it (checked against that label); the first-failure throw pin reads `SectionNineOnly` only up to its closing brace, so a copy of the throw planted after the method does not satisfy it (self-tested); collecting every failing check and throwing once is not done: section 9 still stops at its first failing check, as the P3-77 sentence states (pinned); P3-77 relay370 CI red 47568360707, green 47570194297";
            Check(paragraph.Contains(followUpSentence, StringComparison.Ordinal)
                && paragraph.Contains("P3-77 relay370 CI red 47568360707, green 47570194297", StringComparison.Ordinal),
                "P3-79 docs/contracts P3-34 paragraph: the raw-label self-test count, the verbatim triple-quote plants, the P3-66 label wording, the throw pin read to the method's end, the kept first-failure stop, the P3-77 runs | " + Short(paragraph));
            // P3-81: the P3-79 follow-up self-tests are pinned at FollowUpSelfTestCount entries (upkeep rule: one added to
            // or removed from followUpSelfTests updates this constant and the contract's count in the same change);
            // MethodBody's comment states its slice assumptions, each pinned by a plant (an inner line of only four blanks
            // and a closing brace ends the slice early; a declaration indented otherwise, or with code after it on its
            // line, gives an empty body); the P3-75 comment above ReadCode names the label a double-dollar raw opener is
            // listed with (wording pinned).
            const string InnerBraceSample = "class C\n{\n    public static int M()\n    {\n        var r = \"\"\"\n    }\n    \"\"\";\n        return 1;\n    }\n}\n";
            const string WellFormedSample = "class C\n{\n    public static int M()\n    {\n        return 1;\n    }\n}\n";
            var methodBodySelfTests = new (string Name, bool Passed)[]
            {
                ("well-formed member body read to its closing brace", MethodBody(WellFormedSample, "public static int M()") == "public static int M()\n    {\n        return 1;\n    }"),
                ("inner line of only four blanks and a brace ends the slice", MethodBody(InnerBraceSample, "public static int M()") == "public static int M()\n    {\n        var r = \"\"\"\n    }"),
                ("declaration with code on its line not found", MethodBody("class C\n{\n    public static int M() {\n        return 1;\n    }\n}\n", "public static int M()") == ""),
                ("declaration indented eight blanks not found", MethodBody("class C\n{\n    class D\n    {\n        public static int M()\n        {\n        }\n    }\n}\n", "public static int M()") == ""),
            };
            var failedMethodBodySelfTests = methodBodySelfTests.Where(t => !t.Passed).Select(t => t.Name).ToList();
            const int MethodBodySelfTestCount = 4;
            var methodBodyCountPin = (Name: "methodBodySelfTests", Entries: methodBodySelfTests.Length, Pinned: MethodBodySelfTestCount);
            var methodBodyComment = CommentAbove(source, "static string MethodBody(string code, string declaration)");
            // P3-83: each wording pin is one function, so the planted comment copies below are read by the same pin.
            static bool MethodBodyWordingPin(string comment) =>
                comment.Contains("P3-81: MethodBody assumes a class member indented 4 spaces with its declaration alone on its line (a declaration indented otherwise, or followed by code on its line, is not found and the body is empty) and that no inner line of the method holds only a closing brace indented 4 spaces: such a line (an inner line of a raw literal, say) ends the slice there (both pinned by plants below); braces are not counted.", StringComparison.Ordinal);
            static bool DoubleDollarWordingPin(string comment, string label) =>
                comment.Contains("a double-dollar raw literal is skipped as any raw literal is, its holes read as raw text, and listed as " + label + " (P3-77);", StringComparison.Ordinal)
                && !comment.Contains("a double-dollar raw literal is read as any raw literal,", StringComparison.Ordinal);
            var methodBodyWording = MethodBodyWordingPin(methodBodyComment);
            var readCodeComment = CommentAbove(source, "static string CommentText(string code) => ReadCode(code).Comments;");
            var doubleDollarWording = DoubleDollarWordingPin(readCodeComment, interpolatedRawLabel);
            var followUpCountProblems = CountPinProblems(followUpCountPin);
            Check(failedMethodBodySelfTests.Count == 0 && followUpCountProblems.Count == 0 && methodBodyWording && doubleDollarWording
                && ReadCode(source).Openers.Count == 0,
                "P3-81 tests/mcp/GenerateTypologyToolTests.cs source: P3-79 follow-up self-tests pinned at " + N(FollowUpSelfTestCount) + ", MethodBody's assumptions stated and planted ("
                + CountShown(methodBodyCountPin) + "), the P3-75 double-dollar wording names the " + interpolatedRawLabel + " label | failed self-tests ["
                + string.Join(" ; ", failedMethodBodySelfTests) + "], follow-up count pin [" + string.Join(" ; ", followUpCountProblems) + "], MethodBody wording " + methodBodyWording
                + ", double-dollar wording " + doubleDollarWording);
            // P3-81: the contract states the follow-up count, MethodBody's assumptions and the reworded P3-75 comment, and
            // cites the P3-79 runs.
            var p381Sentence = "P3-81: the P3-79 follow-up self-tests number " + N(FollowUpSelfTestCount) + " (pinned; one added or removed updates the pin and this count in the same change); `MethodBody` assumes a class member indented 4 spaces with its declaration alone on its line (a declaration indented otherwise, or followed by code on its line, gives an empty body) and that no inner line of the method holds only a closing brace indented 4 spaces (such a line ends the slice there; braces are not counted), as its comment states (each assumption pinned by a plant, self-tested); the P3-75 comment above `ReadCode` says a `$$\"\"\"` literal is skipped as any raw literal is and listed with the interpolated raw label (wording pinned); P3-79 relay376 CI red 47635778084, green 47636884995";
            Check(paragraph.Contains(p381Sentence, StringComparison.Ordinal)
                && paragraph.Contains("P3-79 relay376 CI red 47635778084, green 47636884995", StringComparison.Ordinal),
                "P3-81 docs/contracts P3-34 paragraph: the P3-79 follow-up count, MethodBody's assumptions, the P3-75 double-dollar wording, the P3-79 runs | " + Short(paragraph));
            // P3-83: the P3-81 MethodBody self-tests are pinned at MethodBodySelfTestCount entries (upkeep rule: one added
            // to or removed from methodBodySelfTests updates this constant and the contract's count in the same change).
            // CountPin reports a count pin's mismatch with both numbers (a planted FollowUpSelfTestCount mismatch is
            // self-tested; P3-85: each pin read once, through CountPinProblems, in one check; P3-91: the reader pin in the
            // P3-69 check). A copy of MethodBody's comment without its 4-space wording
            // fails MethodBodyWordingPin, and a copy of the P3-75 comment that adds the old double-dollar phrase back
            // fails DoubleDollarWordingPin (each copy planted above its declaration and read by CommentAbove, an
            // unplanted copy passing); the P3-81 contract sentence names the inner closing-brace line in words, as
            // MethodBody's comment does.
            const string MethodBodyDeclaration = "static string MethodBody(string code, string declaration)";
            const string ReadCodeDeclaration = "static string CommentText(string code) => ReadCode(code).Comments;";
            const string OldDoubleDollarPhrase = "a double-dollar raw literal is read as any raw literal, its holes read as raw text;";
            static string CommentCopy(string comment, string declaration) => CommentAbove("class C\n{\n    // " + comment + "\n    " + declaration + "\n}\n", declaration);
            var countPinProblems = CountPinProblems(methodBodyCountPin);
            var fourSpaceFree = methodBodyComment.Replace("indented 4 spaces", "indented", StringComparison.Ordinal);
            var p383SelfTests = new (string Name, bool Passed)[]
            {
                ("unplanted MethodBody comment copy passes its pin", MethodBodyWordingPin(CommentCopy(methodBodyComment, MethodBodyDeclaration))),
                ("MethodBody comment copy without its 4-space wording fails its pin", fourSpaceFree != methodBodyComment && !fourSpaceFree.Contains("4 spaces", StringComparison.Ordinal)
                    && !MethodBodyWordingPin(CommentCopy(fourSpaceFree, MethodBodyDeclaration))),
                ("unplanted P3-75 comment copy passes its pin", DoubleDollarWordingPin(CommentCopy(readCodeComment, ReadCodeDeclaration), interpolatedRawLabel)),
                ("P3-75 comment copy keeping the old double-dollar phrase fails its pin", !DoubleDollarWordingPin(CommentCopy(readCodeComment + " " + OldDoubleDollarPhrase, ReadCodeDeclaration), interpolatedRawLabel)),
                ("planted FollowUpSelfTestCount mismatch reported", CountPinProblems((Name: followUpCountPin.Name, Entries: followUpCountPin.Entries, Pinned: followUpCountPin.Pinned + 1))
                    .SequenceEqual(new[] { "followUpSelfTests has " + N(followUpCountPin.Entries) + " entries, pinned at " + N(FollowUpSelfTestCount + 1) })),
            };
            var failedP383SelfTests = p383SelfTests.Where(t => !t.Passed).Select(t => t.Name).ToList();
            const int P383SelfTestCount = 5;
            var p383CountPin = (Name: "p383SelfTests", Entries: p383SelfTests.Length, Pinned: P383SelfTestCount);
            Check(failedP383SelfTests.Count == 0 && countPinProblems.Count == 0 && ReadCode(source).Openers.Count == 0,
                "P3-83 tests/mcp/GenerateTypologyToolTests.cs source: MethodBody self-tests pinned at " + N(MethodBodySelfTestCount) + ", the MethodBody and P3-75 wording pins fail their planted copies, a count-pin mismatch reported ("
                + CountShown(p383CountPin) + ") | failed self-tests [" + string.Join(" ; ", failedP383SelfTests) + "], count pins [" + string.Join(" ; ", countPinProblems) + "]");
            // P3-83: the contract states the MethodBody count, the negative plants, the count-pin report and the brace line
            // in words, and cites the P3-81 runs.
            var p383Sentence = "P3-83: the P3-81 MethodBody self-tests number " + N(MethodBodySelfTestCount) + " (pinned; one added or removed updates the pin and this count in the same change); a count pin that does not match its self-test array is reported with both numbers (a planted `FollowUpSelfTestCount` mismatch, self-tested); a planted copy of the `MethodBody` comment without its 4-space wording fails the MethodBody wording pin, and a planted copy of the P3-75 comment keeping the old `read as any raw literal,` phrase fails the double-dollar wording pin (each self-tested, an unplanted copy passing); the P3-81 sentence names the inner closing-brace line in words, as the `MethodBody` comment does; P3-81 relay382 CI red 47713022736, green 47714512899";
            Check(paragraph.Contains(p383Sentence, StringComparison.Ordinal)
                && paragraph.Contains("P3-81 relay382 CI red 47713022736, green 47714512899", StringComparison.Ordinal)
                && !paragraph.Contains("holds only `    }`", StringComparison.Ordinal),
                "P3-83 docs/contracts P3-34 paragraph: the MethodBody count, the negative wording plants, the count-pin report, the brace line in words, the P3-81 runs | " + Short(paragraph));
            // P3-85: the P3-83 self-tests are pinned at P383SelfTestCount entries (upkeep rule: one added to or removed
            // from p383SelfTests updates this constant and the contract's count in the same change), read through
            // CountPinProblems. A copy of the P3-75 comment restoring the old double-dollar phrase outright (the P3-81
            // wording taken out, the old phrase put in its place) fails DoubleDollarWordingPin. The P3-83 and P3-85
            // mismatch self-tests run through CountPinProblems, the path the checks use; the bumped pinned value is the
            // one hand-built argument (stated).
            var p383CountProblems = CountPinProblems(p383CountPin);
            var newDoubleDollarPhrase = "a double-dollar raw literal is skipped as any raw literal is, its holes read as raw text, and listed as " + interpolatedRawLabel + " (P3-77);";
            var restoredOldComment = readCodeComment.Replace(newDoubleDollarPhrase, OldDoubleDollarPhrase, StringComparison.Ordinal);
            var p385SelfTests = new (string Name, bool Passed)[]
            {
                ("P3-75 comment copy restoring the old double-dollar phrase outright fails its pin", readCodeComment.Contains(newDoubleDollarPhrase, StringComparison.Ordinal)
                    && restoredOldComment.Contains(OldDoubleDollarPhrase, StringComparison.Ordinal) && !restoredOldComment.Contains(newDoubleDollarPhrase, StringComparison.Ordinal)
                    && !DoubleDollarWordingPin(CommentCopy(restoredOldComment, ReadCodeDeclaration), interpolatedRawLabel)),
                ("planted P383SelfTestCount mismatch reported", CountPinProblems((Name: p383CountPin.Name, Entries: p383CountPin.Entries, Pinned: p383CountPin.Pinned + 1))
                    .SequenceEqual(new[] { "p383SelfTests has " + N(p383CountPin.Entries) + " entries, pinned at " + N(P383SelfTestCount + 1) })),
            };
            var failedP385SelfTests = p385SelfTests.Where(t => !t.Passed).Select(t => t.Name).ToList();
            const int P385SelfTestCount = 2;
            var p385CountPin = (Name: "p385SelfTests", Entries: p385SelfTests.Length, Pinned: P385SelfTestCount);
            Check(failedP385SelfTests.Count == 0 && p383CountProblems.Count == 0 && ReadCode(source).Openers.Count == 0,
                "P3-85 tests/mcp/GenerateTypologyToolTests.cs source: P3-83 self-tests pinned at " + N(P383SelfTestCount) + ", each count pin read once through CountPinProblems, the P3-75 comment restored outright fails its pin ("
                + CountShown(p385CountPin) + ") | failed self-tests [" + string.Join(" ; ", failedP385SelfTests) + "], count pins [" + string.Join(" ; ", p383CountProblems) + "]");
            // P3-85: the contract states the P3-83 count, the folded count pins, the outright restore plant and the
            // hand-built mismatch argument, and cites the P3-83 runs.
            var p385Sentence = "P3-85: the P3-83 self-tests number " + N(P383SelfTestCount) + " (pinned; one added or removed updates the pin and this count in the same change); every self-test count pin is read once, through one count-pin function, in the check of the task that added it (the P3-79 and P3-81 direct length comparisons folded into it), and the planted count mismatches run through that same function, the bumped pinned value being their one hand-built argument (self-tested); a planted copy of the P3-75 comment restoring the old `read as any raw literal,` phrase outright (the current wording taken out) fails the double-dollar wording pin (self-tested); P3-83 relay388 CI red 47805161051, green 47807822194";
            Check(paragraph.Contains(p385Sentence, StringComparison.Ordinal)
                && paragraph.Contains("P3-83 relay388 CI red 47805161051, green 47807822194", StringComparison.Ordinal),
                "P3-85 docs/contracts P3-34 paragraph: the P3-83 count, the folded count pins, the outright restore plant, the hand-built mismatch argument, the P3-83 runs | " + Short(paragraph));
            // P3-87: the P3-85 self-tests are pinned at P385SelfTestCount entries and the P3-87 self-tests at
            // P387SelfTestCount (upkeep rule: one added to or removed from either array updates its constant and the
            // contract's count in the same change), both read through CountPinProblems in this check (the newest array's
            // pin is read in the check of the task that adds it, so no later check owes it one). The check messages print a
            // pinned array's count through CountShown (the count-pin result: the pinned count, or the mismatch with both
            // numbers) instead of reading the array's Length (no direct display read of a pinned array is left; the P3-79
            // and P3-81 message wording pinned). A copy of the source restoring the pre-P3-81 MethodBody comment outright
            // (the P3-81 sentence taken out, the P3-79 lines left) fails MethodBodyWordingPin, read through CommentAbove.
            // CountPinProblems sits right after CountPin (placement read from the source lines, a planted gap reported);
            // the pin tuple's first element is Name (an element named Array is reported).
            static string CountShown((string Name, int Entries, int Pinned) pin) =>
                CountPin(pin.Name, pin.Entries, pin.Pinned) is { Length: > 0 } mismatch ? mismatch : N(pin.Pinned) + " self-tests, pinned";
            static List<string> DisplayReads(string code, IEnumerable<string> arrays) =>
                arrays.SelectMany(a => Regex.Matches(code, @"(?<!Entries: )\b" + Regex.Escape(a) + @"\.Length\b").Select(m => a + ".Length at line " + N(code[..m.Index].Count(c => c == '\n') + 1))).ToList();
            static (int Pin, int Problems) CountPinLines(string code)
            {
                var lines = code.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
                return (Array.FindIndex(lines, l => l.TrimStart().StartsWith("static string CountPin(", StringComparison.Ordinal)),
                    Array.FindIndex(lines, l => l.TrimStart().StartsWith("static List<string> CountPinProblems(", StringComparison.Ordinal)));
            }
            static List<string> TupleArrayNames(string code)
            {
                // P3-91: the pin tuple type read with any spacing; foreach variables and lambda parameters of any call on a
                // pin-typed receiver are receivers too.
                var pinTyped = Regex.Matches(code, @"\(\s*string\s+Name\s*,\s*int\s+Entries\s*,\s*int\s+Pinned\s*\)(?:\s*\[\s*\])?\s+(\w+)").Select(m => m.Groups[1].Value).ToList();
                // P3-93: a foreach loop variable typed with an explicit tuple, and the first (element) parameter of a
                // multi-parameter lambda, are receivers too.
                var looped = Regex.Matches(code, @"\bforeach\s*\(\s*(?:var|\([^()]*\))\s+(\w+)\s+in\s+(\w+)\s*\)").Where(m => pinTyped.Contains(m.Groups[2].Value)).Select(m => m.Groups[1].Value);
                var lambdas = Regex.Matches(code, @"\b(\w+)\.\w+\(\s*(?:\(\s*(\w+)\s*(?:,\s*\w+\s*)*\)|(\w+))\s*=>").Where(m => pinTyped.Contains(m.Groups[1].Value))
                    .Select(m => m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value);
                var receivers = PinDeclarations(code).Select(p => p.Pin).Concat(pinTyped).Concat(looped).Concat(lambdas).Distinct().ToList();
                var literals = Regex.Matches(code, @"\([^()\n]*\bEntries\s*:[^()\n]*\bPinned\s*:[^()\n]*\)").Where(m => Regex.IsMatch(m.Value, @"\bArray\s*:"));
                var types = Regex.Matches(code, @"\(\s*string\s+Array\s*,\s*int\s+Entries\b");
                var members = receivers.Count == 0 ? Enumerable.Empty<Match>() : Regex.Matches(code, @"\b(?:" + string.Join("|", receivers.Select(r => Regex.Escape(r))) + @")\.Array\b");
                return literals.Concat(types).Concat(members).OrderBy(m => m.Index).Select(m => m.Value.Trim() + " at line " + N(code[..m.Index].Count(c => c == '\n') + 1)).ToList();
            }
            var pinnedArrays = PinnedArrays(source);
            var sourceLines = source.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
            var preP381 = PreP381(sourceLines, MethodBodyDeclaration);
            var countPinLines = CountPinLines(source);
            var gapLines = sourceLines.ToList();
            if (countPinLines.Pin >= 0) gapLines.Insert(countPinLines.Pin + 2, "            var gap = 0;");
            var gapPlaced = CountPinLines(string.Join("\n", gapLines));
            var p387SelfTests = new (string Name, bool Passed)[]
            {
                ("planted P385SelfTestCount mismatch reported", CountPinProblems((Name: p385CountPin.Name, Entries: p385CountPin.Entries, Pinned: p385CountPin.Pinned + 1))
                    .SequenceEqual(new[] { "p385SelfTests has " + N(p385CountPin.Entries) + " entries, pinned at " + N(P385SelfTestCount + 1) })),
                ("CountShown prints the pinned count or the mismatch", CountShown(followUpCountPin) == N(FollowUpSelfTestCount) + " self-tests, pinned"
                    && CountShown((Name: followUpCountPin.Name, Entries: followUpCountPin.Entries, Pinned: followUpCountPin.Pinned + 1))
                        == "followUpSelfTests has " + N(followUpCountPin.Entries) + " entries, pinned at " + N(FollowUpSelfTestCount + 1)),
                ("planted direct Length display read reported", DisplayReads(source + "\n    var shown = N(" + followUpCountPin.Name + ".Length);\n", pinnedArrays).Count == DisplayReads(source, pinnedArrays).Count + 1),
                ("pin tuple Entries read not a display read", DisplayReads("var pin = (Name: \"x\", Entries: followUpSelfTests.Length, Pinned: 5);", pinnedArrays).Count == 0),
                ("pre-P3-81 MethodBody comment restored outright fails its pin", preP381.Cut
                    && preP381.Comment.StartsWith("P3-79: the throw pin reads SectionNineOnly", StringComparison.Ordinal) && !preP381.Comment.Contains("P3-81", StringComparison.Ordinal)
                    && !MethodBodyWordingPin(preP381.Comment)),
                ("planted line between CountPin and CountPinProblems reported", countPinLines.Pin >= 0 && gapPlaced.Pin == countPinLines.Pin && gapPlaced.Problems == countPinLines.Problems + 1
                    && gapPlaced.Problems != gapPlaced.Pin + 2),
                ("planted pin tuple element named Array reported", TupleArrayNames(source + "\n    var planted = (" + "Array" + ": \"x\", Entries: 1, Pinned: 1);\n").Count == TupleArrayNames(source).Count + 1),
            };
            var failedP387SelfTests = p387SelfTests.Where(t => !t.Passed).Select(t => t.Name).ToList();
            const int P387SelfTestCount = 7;
            var p387CountPin = (Name: "p387SelfTests", Entries: p387SelfTests.Length, Pinned: P387SelfTestCount);
            var p387CountProblems = CountPinProblems(p385CountPin, p387CountPin);
            var displayReads = DisplayReads(source, pinnedArrays);
            var p379Name = names.SingleOrDefault(n => n.StartsWith("P3-79 tests/mcp/", StringComparison.Ordinal)) ?? "";
            var p381Name = names.SingleOrDefault(n => n.StartsWith("P3-81 tests/mcp/", StringComparison.Ordinal)) ?? "";
            var displayWording = p379Name.Contains("the P3-73 check renamed (" + CountShown(followUpCountPin) + ")", StringComparison.Ordinal)
                && p381Name.Contains("MethodBody's assumptions stated and planted (" + CountShown(methodBodyCountPin) + ")", StringComparison.Ordinal);
            var countPinPlaced = countPinLines.Pin >= 0 && countPinLines.Problems == countPinLines.Pin + 2;
            var tupleArrayNames = TupleArrayNames(source);
            Check(failedP387SelfTests.Count == 0 && p387CountProblems.Count == 0 && displayReads.Count == 0 && displayWording && countPinPlaced && tupleArrayNames.Count == 0
                && ReadCode(source).Openers.Count == 0,
                "P3-87 tests/mcp/GenerateTypologyToolTests.cs source: P3-85 and P3-87 self-tests pinned at " + N(P385SelfTestCount) + " and " + N(P387SelfTestCount)
                + ", pinned counts printed through CountShown, the pre-P3-81 MethodBody comment restored outright fails its pin, CountPinProblems right after CountPin, the pin tuple element Name ("
                + CountShown(p387CountPin) + ") | failed self-tests [" + string.Join(" ; ", failedP387SelfTests) + "], count pins [" + string.Join(" ; ", p387CountProblems) + "], display reads ["
                + string.Join(" ; ", displayReads) + "], display wording " + displayWording + ", CountPin line " + N(countPinLines.Pin + 1) + ", CountPinProblems line " + N(countPinLines.Problems + 1)
                + ", tuple Array names [" + string.Join(" ; ", tupleArrayNames) + "]");
            // P3-87: the contract states the P3-85 and P3-87 counts, the printed count-pin result, the outright
            // pre-P3-81 MethodBody restore, the CountPinProblems placement and the renamed tuple element, and cites the
            // P3-85 runs.
            var p387Sentence = "P3-87: the P3-85 self-tests number " + N(P385SelfTestCount) + " and the P3-87 self-tests " + N(P387SelfTestCount) + " (each pinned and read through the count-pin function in this task's check; one added or removed updates its pin and this count in the same change); the check messages print a pinned array's count through the count-pin result (the pinned count, or the mismatch with both numbers) instead of reading its length (no direct length read of a pinned array is left, a planted one reported; the P3-79 and P3-81 message wording pinned); a planted copy of the source restoring the pre-P3-81 `MethodBody` comment outright (the P3-81 sentence taken out) fails the MethodBody wording pin, read through the comment reader (self-tested); the count-pin function sits right after the single-pin report it folds (a planted line between them reported), and the pin tuple's first element is named `Name` (messages unchanged); P3-85 relay394 CI red 47966646552, green 47968147477";
            Check(paragraph.Contains(p387Sentence, StringComparison.Ordinal)
                && paragraph.Contains("P3-85 relay394 CI red 47966646552, green 47968147477", StringComparison.Ordinal),
                "P3-87 docs/contracts P3-34 paragraph: the P3-85 and P3-87 counts, the printed count-pin result, the outright pre-P3-81 MethodBody restore, the CountPinProblems placement, the renamed tuple element, the P3-85 runs | " + Short(paragraph));
            // P3-89: every count pin is a one-line declaration, var <pin> = (Name: "<array>", Entries: <array> length,
            // Pinned: <constant>), read from the source by PinDeclarations: DisplayReads' pinnedArrays is derived from
            // those declarations (PinnedArrays), so no hand-kept list can leave a pin out; each pin's constant sits on the
            // line before it, right after its array (only comment lines and the array's failed-names line between the
            // array's closing line and the constant; a moved constant reported), each pin names its own array, every
            // self-test count constant has a pin, and each pin is read once, as a bare argument of one CountPinProblems
            // call (the P3-66 reader self-tests' pin read in the P3-69 check and printed through CountShown, as the
            // others). TupleArrayNames reads pin tuples only: a tuple literal holding Entries and Pinned elements, the pin
            // tuple type, and a member of a pin variable or of a pin-typed parameter (an unrelated Array member or named
            // argument is not reported). PreP381 cuts the P3-81 comment by its extent (its comment lines from its first
            // line, which must reach the MethodBody declaration), not by a fixed count of lines.
            static List<(string Pin, string Name, string Entries, string Pinned, int Line)> PinDeclarations(string code)
            {
                var lines = code.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
                var found = new List<(string Pin, string Name, string Entries, string Pinned, int Line)>();
                for (var k = 0; k < lines.Length; k++)
                {
                    var match = Regex.Match(lines[k].Trim(), @"^var (\w+) = \(Name: ""(\w+)"", Entries: (\w+)\.Length, Pinned: (\w+)\);");
                    if (match.Success && match.Length == lines[k].Trim().Length)
                        found.Add((match.Groups[1].Value, match.Groups[2].Value, match.Groups[3].Value, match.Groups[4].Value, k));
                }
                return found;
            }
            static List<string> PinnedArrays(string code) => PinDeclarations(code).Select(p => p.Entries).ToList();
            static List<string> PinPlacements(string code)
            {
                var lines = code.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
                var problems = new List<string>();
                foreach (var pin in PinDeclarations(code))
                {
                    var pinLine = " (pin at line " + N(pin.Line + 1) + ")";
                    if (pin.Name != pin.Entries) problems.Add(pin.Pin + " names " + pin.Name + " for " + pin.Entries + pinLine);
                    var constAt = pin.Line - 1;
                    if (constAt < 0 || !Regex.IsMatch(lines[constAt].Trim(), @"^const int " + Regex.Escape(pin.Pinned) + @" = \d+;\z"))
                    {
                        problems.Add(pin.Pinned + " not on the line before " + pin.Pin + pinLine);
                        continue;
                    }
                    var k = constAt - 1;
                    while (k >= 0 && (lines[k].Trim().StartsWith("//", StringComparison.Ordinal)
                        || lines[k].Trim().StartsWith("var failed", StringComparison.Ordinal) && lines[k].Contains(" = " + pin.Entries + ".Where(", StringComparison.Ordinal))) k--;
                    var declared = k < 0 ? -1 : Array.FindLastIndex(lines, k, l => l.TrimStart().StartsWith("var " + pin.Entries + " = new ", StringComparison.Ordinal));
                    if (k < 0 || lines[k].Trim() != "};" || declared < 0 || Enumerable.Range(declared + 1, k - declared - 1).Any(i => lines[i].Trim() == "};"))
                        problems.Add(pin.Pinned + " not right after " + pin.Entries + pinLine);
                }
                return problems;
            }
            static List<string> UnpinnedCounts(string code) =>
                Regex.Matches(code, @"(?m)^[ \t]*const int (\w+SelfTestCount) = \d+;").Select(m => m.Groups[1].Value)
                    .Where(c => PinDeclarations(code).All(p => p.Pinned != c)).ToList();
            static List<string> PinReads(string code)
            {
                var reads = Regex.Matches(code, @"\bCountPinProblems\((\s*\w+\s*(?:,\s*\w+\s*)*)\)").SelectMany(m => m.Groups[1].Value.Split(',').Select(a => a.Trim())).ToList();
                return PinDeclarations(code).Select(p => (p.Pin, Reads: reads.Count(r => r == p.Pin))).Where(x => x.Reads != 1)
                    .Select(x => x.Pin + " read " + N(x.Reads) + " times through CountPinProblems").ToList();
            }
            static (bool Cut, string Comment) PreP381(string[] lines, string declaration)
            {
                var at = Array.FindIndex(lines, l => l.Trim() == declaration);
                var start = at < 0 ? -1 : Array.FindLastIndex(lines, at, l => l.Trim().StartsWith("// P3-81: MethodBody assumes", StringComparison.Ordinal));
                if (start <= 0) return (false, "");
                var extent = lines.Skip(start).TakeWhile(l => l.Trim().StartsWith("//", StringComparison.Ordinal)).Count();
                return (start + extent == at, CommentAbove(string.Join("\n", lines[..start].Concat(lines[at..])), declaration));
            }
            var plantedName = "planted" + "SelfTests";
            var plantedPin = source + "\n            var " + plantedName + " = new (string Name, bool Passed)[] { };\n            const int Planted" + "SelfTestCount = 0;\n            var plantedCountPin = (Name: \""
                + plantedName + "\", Entries: " + plantedName + ".Length, Pinned: Planted" + "SelfTestCount);\n            var shown = N(" + plantedName + ".Length);\n";
            var movedLines = sourceLines.ToList();
            var followUpConstAt = movedLines.FindIndex(l => l.Trim() == "const int FollowUpSelfTestCount = " + N(FollowUpSelfTestCount) + ";");
            var followUpArrayAt = movedLines.FindIndex(l => l.TrimStart().StartsWith("var followUpSelfTests = new ", StringComparison.Ordinal));
            if (followUpArrayAt >= 0 && followUpConstAt > followUpArrayAt)
            {
                var movedConst = movedLines[followUpConstAt];
                movedLines.RemoveAt(followUpConstAt);
                movedLines.Insert(followUpArrayAt, movedConst);
            }
            var p381Line = Array.FindIndex(sourceLines, l => l.Trim().StartsWith("// P3-81: MethodBody assumes", StringComparison.Ordinal));
            var methodBodyLine = Array.FindIndex(sourceLines, l => l.Trim() == MethodBodyDeclaration);
            var grownLines = sourceLines.ToList();
            if (p381Line > 0) grownLines.Insert(p381Line + 2, "            // planted extra line of the P3-81 comment.");
            var codeBeforeLines = sourceLines.ToList();
            if (methodBodyLine > 0) codeBeforeLines.Insert(methodBodyLine, "            var planted = 0;");
            var grownCut = PreP381(grownLines.ToArray(), MethodBodyDeclaration);
            var readerBumped = (Name: readerCountPin.Name, Entries: readerCountPin.Entries, Pinned: readerCountPin.Pinned + 1);
            var readerMismatch = "readerSelfTests has " + N(readerCountPin.Entries) + " entries, pinned at " + N(ReaderSelfTestCount + 1);
            var p389SelfTests = new (string Name, bool Passed)[]
            {
                ("planted ReaderSelfTestCount mismatch reported", CountPinProblems(readerBumped).SequenceEqual(new[] { readerMismatch }) && CountShown(readerBumped) == readerMismatch),
                ("planted pin's direct length read reported through the derived list", PinDeclarations(plantedPin).Count == PinDeclarations(source).Count + 1
                    && DisplayReads(plantedPin, PinnedArrays(plantedPin)).Count == DisplayReads(source, PinnedArrays(source)).Count + 1),
                ("moved count constant reported", followUpConstAt > followUpArrayAt && PinPlacements(string.Join("\n", movedLines)).Count == PinPlacements(source).Count + 1),
                ("planted unpinned count constant reported", UnpinnedCounts(source + "\n            const int Planted" + "SelfTestCount = 1;\n").Count == UnpinnedCounts(source).Count + 1),
                ("extra CountPinProblems read reported", PinReads(source + "\n            var again = CountPinProblems(" + "followUpCountPin);\n").Count == PinReads(source).Count + 1),
                ("pin naming another array reported", PinPlacements(source + "\n            var mismatchCountPin = (Name: \"other" + "SelfTests\", Entries: rawLabelSelfTests.Length, Pinned: RawLabelSelfTestCount);\n")
                    .Any(p => p.StartsWith("mismatchCountPin names other", StringComparison.Ordinal))),
                ("unrelated Array member and named argument not reported", TupleArrayNames(source + "\n            var segment = new ArraySegment<int>(new int[1]);\n            var items = segment." + "Array;\n            M(Arr" + "ay: 1);\n").Count
                    == TupleArrayNames(source).Count),
                ("pin member and pin tuple type element named Array reported", TupleArrayNames(source + "\n            var bad = rawLabelCountPin." + "Array;\n            static int F((string " + "Array, int Entries, int Pinned) pin) => 0;\n").Count
                    == TupleArrayNames(source).Count + 2),
                ("P3-81 comment grown by a line still cut whole", p381Line > 0 && grownCut.Cut && grownCut.Comment == preP381.Comment),
                ("code line before the MethodBody declaration refused", methodBodyLine > 0 && !PreP381(codeBeforeLines.ToArray(), MethodBodyDeclaration).Cut),
            };
            var failedP389SelfTests = p389SelfTests.Where(t => !t.Passed).Select(t => t.Name).ToList();
            const int P389SelfTestCount = 10;
            var p389CountPin = (Name: "p389SelfTests", Entries: p389SelfTests.Length, Pinned: P389SelfTestCount);
            var p389CountProblems = CountPinProblems(p389CountPin);
            var pinPlacements = PinPlacements(source);
            var unpinnedCounts = UnpinnedCounts(source);
            var pinReads = PinReads(source);
            var derivedDisplayReads = DisplayReads(source, PinnedArrays(source));
            Check(failedP389SelfTests.Count == 0 && p389CountProblems.Count == 0 && pinPlacements.Count == 0 && unpinnedCounts.Count == 0 && pinReads.Count == 0
                && derivedDisplayReads.Count == 0 && ReadCode(source).Openers.Count == 0,
                "P3-89 tests/mcp/GenerateTypologyToolTests.cs source: count pins read from their declarations, each constant right after its array, each pin read once through CountPinProblems (the reader pin in the P3-69 check), Array names read in pin tuples only, the P3-81 comment cut by its extent ("
                + CountShown(p389CountPin) + ") | failed self-tests [" + string.Join(" ; ", failedP389SelfTests) + "], count pins [" + string.Join(" ; ", p389CountProblems) + "], placements ["
                + string.Join(" ; ", pinPlacements) + "], unpinned [" + string.Join(" ; ", unpinnedCounts) + "], pin reads [" + string.Join(" ; ", pinReads) + "], display reads ["
                + string.Join(" ; ", derivedDisplayReads) + "]");
            // P3-89: the contract states the P3-89 count, the derived count pins, the constant placement, one read per
            // pin, the reader pin folded in, the pin-tuple Array names and the P3-81 comment extent, and cites the P3-87
            // runs.
            var p389Sentence = "P3-89: the P3-89 self-tests number " + N(P389SelfTestCount) + " (pinned and read through the count-pin function in this task's check; one added or removed updates its pin and this count in the same change); every self-test count pin is a one-line declaration read from the source: the arrays whose direct length reads are reported are derived from those declarations, so no hand-kept list can leave one out (a planted pin with a direct length read reported); each pin's constant is declared on the line before it, right after its array (only comment lines and the array's failed-names line between them; a moved constant reported), each pin names its own array, every self-test count constant has a pin and each pin is read once, as a bare argument of one count-pin function call (a mismatched name, an unpinned constant and an extra read each reported); the P3-66 reader self-tests' pin is read through that function in the P3-69 check and printed through the count-pin result (a planted mismatch reported with both numbers), so every self-test count pin is read through it; the tuple-name check reads only pin tuples (a tuple literal holding `Entries` and `Pinned` elements, the pin tuple type, and a member of a pin variable or of a pin-typed parameter): an unrelated `Array` member or named argument is not reported, a pin member or pin tuple type element named `Array` is (self-tested); the pre-P3-81 `MethodBody` plant cuts the P3-81 comment by its extent (its comment lines, which must reach the declaration), not by a fixed count of lines (a comment grown by a line still cut whole, a code line before the declaration refused); P3-87 relay399 CI red 48054704649, green 48057045920";
            Check(paragraph.Contains(p389Sentence, StringComparison.Ordinal)
                && paragraph.Contains("P3-87 relay399 CI red 48054704649, green 48057045920", StringComparison.Ordinal),
                "P3-89 docs/contracts P3-34 paragraph: the P3-89 count, the derived count pins, the constant placement, one read per pin, the reader pin folded in, pin-tuple Array names, the P3-81 comment extent, the P3-87 runs | " + Short(paragraph));
            // P3-91: four more readings of the count pins, each planted. A constant moved away from its array together
            // with its pin keeps the constant on the line before the pin, so PinPlacements reports it through its
            // 'not right after its array' branch (planted). TupleArrayNames reads pin-typed receivers through a foreach
            // over a pin-typed parameter, through any lambda on one (`.Select`, `.Where`, `.Any`, ...) and through a pin
            // tuple type spaced differently (planted, one Array member each). UnparsedPins reports a code line naming a
            // self-test count constant after `Pinned:` that PinDeclarations does not parse (a pin split over two lines or
            // with an Entries that is not an array length; a mention inside a string opened on its line, as the plants
            // here, is not read: stated limit, a verbatim or multi-line string is not followed). ArrayDeclarations refuses
            // a pinned array declared more than once (a second or shadowing `var <array> = new` line, planted). The
            // stale wordings of the P3-69 comment (the reader constant called 'this constant' there, while it sits in
            // the P3-66 block above) and of the P3-83 and P3-87 comments (each pin said to be read in the check its own task added,
            // while the reader pin is read in the P3-69 check) are reworded, and one finder reads them for the check and
            // for each planted copy (the P3-69 phrase planted split over two comment lines, read on the joined text).
            static List<string> UnparsedPins(string code)
            {
                // P3-93: the name after Pinned: may sit on the next line, and any declared const int counts, not only a
                // SelfTestCount one; the line reported is the one holding Pinned:.
                var text = code.Replace("\r\n", "\n", StringComparison.Ordinal);
                var lines = text.Split('\n');
                var parsed = PinDeclarations(text).Select(p => p.Line).ToHashSet();
                var constants = Regex.Matches(text, @"(?m)^[ \t]*const int (\w+) = \d+;").Select(m => m.Groups[1].Value).ToHashSet();
                var found = new List<string>();
                foreach (Match mention in Regex.Matches(text, @"\bPinned:\s*(\w+)\b"))
                {
                    var name = mention.Groups[1].Value;
                    if (!name.EndsWith("SelfTestCount", StringComparison.Ordinal) && !constants.Contains(name)) continue;
                    var k = text[..mention.Index].Count(c => c == '\n');
                    var lineStart = mention.Index == 0 ? 0 : text.LastIndexOf('\n', mention.Index - 1) + 1;
                    if (parsed.Contains(k) || lines[k].TrimStart().StartsWith("//", StringComparison.Ordinal)) continue;
                    if (Regex.Matches(text[lineStart..mention.Index], @"(?<!\\)""").Count % 2 == 0)
                        found.Add(name + " named after Pinned: at line " + N(k + 1) + ", not a pin declaration");
                }
                return found;
            }
            static List<string> ArrayDeclarations(string code)
            {
                var lines = code.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
                // P3-93: a typed declaration and a reassignment count as declarations.
                return PinDeclarations(code).Select(p => (p.Entries, Count: lines.Count(l => Regex.IsMatch(l,
                        @"^\s*(?:(?:var|\([^()\n]*\)(?:\s*\[\s*\])?|[\w.]+(?:<[^\n=]*>)?(?:\s*\[\s*\])?)\s+)?" + Regex.Escape(p.Entries) + @"\s*=\s*new\b"))))
                    .Where(x => x.Count != 1).Select(x => x.Entries + " declared " + N(x.Count) + " times").ToList();
            }
            // P3-93: the declaration self-tests compare as sets (an order change in the report is no failure).
            static bool SameSet(IEnumerable<string> found, IEnumerable<string> expected) =>
                found.Count() == expected.Count() && found.ToHashSet().SetEquals(expected);
            var staleP391Wording = new[] { "readerSelfTests updates this constant", "in its own task's check" };
            List<string> StaleP391(string commentText) => staleP391Wording.Where(p => commentText.Contains(p, StringComparison.Ordinal)).ToList();
            var pairLines = sourceLines.ToList();
            var pairConstAt = pairLines.FindIndex(l => l.Trim() == "const int FollowUpSelfTestCount = " + N(FollowUpSelfTestCount) + ";");
            var pairArrayAt = pairLines.FindIndex(l => l.TrimStart().StartsWith("var followUpSelfTests = new ", StringComparison.Ordinal));
            var pairMoved = pairConstAt > pairArrayAt && pairArrayAt >= 0 && pairLines[pairConstAt + 1].TrimStart().StartsWith("var followUpCountPin = ", StringComparison.Ordinal);
            if (pairMoved)
            {
                var pair = pairLines.GetRange(pairConstAt, 2);
                pairLines.RemoveRange(pairConstAt, 2);
                pairLines.InsertRange(pairArrayAt, pair);
            }
            var pairPlacements = PinPlacements(string.Join("\n", pairLines));
            var receiverPlant = source + "\n            static int G((string  Name,int Entries,  int Pinned) [] ps) { foreach (var q in ps) _ = q." + "Array; return ps.Where(w => w."
                + "Array > 0).Count() + (ps.Any(y => y." + "Array == 0) ? 1 : 0); }\n";
            var splitPin = source + "\n            var splitCountPin = (Name: \"followUpSelfTests\", Entries: followUpSelfTests.Length,\n                Pinned: FollowUp" + "SelfTestCount);\n";
            var variablePin = source + "\n            var variableCountPin = (Name: \"followUpSelfTests\", Entries: count, Pinned: FollowUp" + "SelfTestCount);\n";
            var p391SelfTests = new (string Name, bool Passed)[]
            {
                ("constant moved with its pin reported as not right after its array", pairMoved && pairPlacements.Count == PinPlacements(source).Count + 1
                    && pairPlacements.Any(p => p.StartsWith("FollowUpSelfTestCount not right after followUpSelfTests (pin at line ", StringComparison.Ordinal))),
                ("foreach, Where and Any receivers of a spaced pin tuple type reported", TupleArrayNames(receiverPlant).Count == TupleArrayNames(source).Count + 3),
                ("pin split over two lines reported", UnparsedPins(splitPin).Count == UnparsedPins(source).Count + 1
                    && PinDeclarations(splitPin).Count == PinDeclarations(source).Count),
                ("pin with a variable Entries reported", UnparsedPins(variablePin).Count == UnparsedPins(source).Count + 1),
                ("Pinned: inside a string not read", UnparsedPins("var s = \"x, Pinned: FollowUp" + "SelfTestCount);\";").Count == 0),
                ("stale P3-69 wording split over two comment lines refused", StaleP391(CommentText(source + "\n            // upkeep rule: a reader self-test removed from readerSelfTests updates\n            // this constant.\n"))
                    .SequenceEqual(new[] { staleP391Wording[0] })),
                ("stale P3-87 wording refused", StaleP391(CommentText(source + "\n            // P3-85: each pin read once, in its own task" + "'s check.\n")).SequenceEqual(new[] { staleP391Wording[1] })),
                ("second array declaration refused", SameSet(ArrayDeclarations(source + "\n            var followUpSelfTests = new " + "int[0];\n"),
                    ArrayDeclarations(source).Append("followUpSelfTests declared 2 times"))),
            };
            var failedP391SelfTests = p391SelfTests.Where(t => !t.Passed).Select(t => t.Name).ToList();
            const int P391SelfTestCount = 8;
            var p391CountPin = (Name: "p391SelfTests", Entries: p391SelfTests.Length, Pinned: P391SelfTestCount);
            var p391CountProblems = CountPinProblems(p391CountPin);
            var unparsedPins = UnparsedPins(source);
            var arrayDeclarations = ArrayDeclarations(source);
            var staleP391Found = StaleP391(comments);
            Check(failedP391SelfTests.Count == 0 && p391CountProblems.Count == 0 && unparsedPins.Count == 0 && arrayDeclarations.Count == 0 && staleP391Found.Count == 0
                && PinPlacements(source).Count == 0 && TupleArrayNames(source).Count == 0 && ReadCode(source).Openers.Count == 0,
                "P3-91 tests/mcp/GenerateTypologyToolTests.cs source: a constant moved with its pin reported, pin-typed receivers read through foreach and lambdas, unparsed pin lines reported, each pinned array declared once, the P3-69 and P3-87 wordings reworded ("
                + CountShown(p391CountPin) + ") | failed self-tests [" + string.Join(" ; ", failedP391SelfTests) + "], count pins [" + string.Join(" ; ", p391CountProblems) + "], unparsed pins ["
                + string.Join(" ; ", unparsedPins) + "], array declarations [" + string.Join(" ; ", arrayDeclarations) + "], stale [" + string.Join(" ; ", staleP391Found) + "]");
            // P3-91: the contract states the P3-91 count, the moved pair, the wider receivers, the unparsed pin lines, the
            // single declaration and the reworded wordings, and cites the P3-89 runs.
            var p391Sentence = "P3-91: the P3-91 self-tests number " + N(P391SelfTestCount) + " (pinned and read through the count-pin function in this task's check; one added or removed updates its pin and this count in the same change); a constant moved away from its array together with its pin is reported as not right after its array (planted); the tuple-name check also reads a pin-typed receiver through a `foreach` over a pin-typed parameter, through any lambda on one (`.Where`, `.Any`, not only `.Select`) and through a pin tuple type spaced differently (planted); a code line naming a self-test count constant after `Pinned:` that is no one-line pin declaration is reported (a pin split over two lines and a pin whose `Entries` is no array length planted; a mention inside a string opened on its line is not read, a stated limit); each pinned array is declared once (a second `var <array> = new` line planted and refused); the comments no longer call the reader constant 'this constant' in the P3-69 block nor say each pin is read in its own task's check (the reader pin is read in the P3-69 check), both stale wordings planted and refused by one finder; P3-89 relay405 CI red 48217533718, green 48219211187";
            Check(paragraph.Contains(p391Sentence, StringComparison.Ordinal)
                && paragraph.Contains("P3-89 relay405 CI red 48217533718, green 48219211187", StringComparison.Ordinal),
                "P3-91 docs/contracts P3-34 paragraph: the P3-91 count, the moved pair, the wider receivers, the unparsed pin lines, the single declaration, the reworded wordings, the P3-89 runs | " + Short(paragraph));
            // P3-93: more readings of the count pins, each planted. UnparsedPins reads every name after `Pinned:` that is
            // a self-test count constant or any other declared `const int` (another suffix), across a line break after
            // `Pinned:`, so a split pin is reported whichever line holds `Pinned:` (the first line with Entries on the
            // second, or the constant on the line after it); a name that is no constant (a variable) is not read.
            // ArrayDeclarations counts a typed declaration and a reassignment of a pinned array as declarations.
            // TupleArrayNames reads the element parameter of a multi-parameter lambda and a foreach loop variable typed
            // with an explicit tuple. A constant-and-pin pair moved below its array is reported by PinPlacements. The P3-85
            // contract sentence's rule that each pin is read in the check of the task that added it has one exception,
            // the P3-66 reader pin read in the P3-69 check, now stated in the contract. The stale-wording finder reads
            // this file's comments only: the contract's P3-91 sentence quotes one of its phrases and is outside its reach.
            var firstLinePin = source + "\n            var firstLineCountPin = (Name: \"followUpSelfTests\", Pinned: FollowUp" + "SelfTestCount,\n                Entries: followUpSelfTests.Length);\n";
            var otherSuffixPin = source + "\n            const int Planted" + "Count = 1;\n            var otherCountPin = (Name: \"followUpSelfTests\", Entries: followUpSelfTests.Length,\n                Pinned: Planted" + "Count);\n";
            var brokenPin = source + "\n            var brokenCountPin = (Name: \"followUpSelfTests\", Entries: followUpSelfTests.Length, Pinned:\n                FollowUp" + "SelfTestCount);\n";
            var variableNamePin = source + "\n            var variableNameCountPin = (Name: \"followUpSelfTests\", Entries: followUpSelfTests.Length,\n                Pinned: count);\n";
            var typedDeclaration = source + "\n            (string Name, bool Passed)[] followUpSelfTests = new (string Name, bool Passed)[0];\n";
            var reassignment = source + "\n            followUpSelfTests = new (string Name, bool Passed)[0];\n";
            var lambdaPlant = source + "\n            static int H((string Name, int Entries, int Pinned)[] ps) => ps.Select((lp, li) => lp." + "Array + li).Sum();\n";
            var foreachPlant = source + "\n            static void E((string Name, int Entries, int Pinned)[] ps) { foreach ((string N, int E, int P) e in ps) _ = e." + "Array; }\n";
            var belowLines = sourceLines.ToList();
            var belowConstAt = belowLines.FindIndex(l => l.Trim() == "const int FollowUpSelfTestCount = " + N(FollowUpSelfTestCount) + ";");
            var belowMoved = belowConstAt >= 0 && belowConstAt + 2 < belowLines.Count && belowLines[belowConstAt + 1].TrimStart().StartsWith("var followUpCountPin = ", StringComparison.Ordinal)
                && !belowLines[belowConstAt + 2].Trim().StartsWith("//", StringComparison.Ordinal);
            if (belowMoved)
            {
                var belowPair = belowLines.GetRange(belowConstAt, 2);
                belowLines.RemoveRange(belowConstAt, 2);
                belowLines.InsertRange(belowConstAt + 1, belowPair);
            }
            var belowPlacements = PinPlacements(string.Join("\n", belowLines));
            var p393SelfTests = new (string Name, bool Passed)[]
            {
                ("split pin with Pinned: on its first line and Entries on the second reported", UnparsedPins(firstLinePin).Count == UnparsedPins(source).Count + 1),
                ("split pin naming a count constant of another suffix reported", UnparsedPins(otherSuffixPin).Count == UnparsedPins(source).Count + 1),
                ("pin with its constant on the line after Pinned: reported", UnparsedPins(brokenPin).Count == UnparsedPins(source).Count + 1),
                ("variable after Pinned: not read", UnparsedPins(variableNamePin).Count == UnparsedPins(source).Count),
                ("typed array declaration refused", SameSet(ArrayDeclarations(typedDeclaration), ArrayDeclarations(source).Append("followUpSelfTests declared 2 times"))),
                ("array reassignment refused", SameSet(ArrayDeclarations(reassignment), ArrayDeclarations(source).Append("followUpSelfTests declared 2 times"))),
                ("multi-parameter lambda receiver reported", TupleArrayNames(lambdaPlant).Count == TupleArrayNames(source).Count + 1),
                ("explicit-tuple foreach receiver reported", TupleArrayNames(foreachPlant).Count == TupleArrayNames(source).Count + 1),
                ("constant and pin moved below their array reported", belowMoved && belowPlacements.Count == PinPlacements(source).Count + 1
                    && belowPlacements.Any(p => p.StartsWith("FollowUpSelfTestCount not right after followUpSelfTests (pin at line ", StringComparison.Ordinal))),
                ("stale phrase quoted in the contract, outside the comment finder's reach", StaleP391(paragraph).SequenceEqual(new[] { staleP391Wording[1] }) && StaleP391(comments).Count == 0),
            };
            var failedP393SelfTests = p393SelfTests.Where(t => !t.Passed).Select(t => t.Name).ToList();
            const int P393SelfTestCount = 10;
            var p393CountPin = (Name: "p393SelfTests", Entries: p393SelfTests.Length, Pinned: P393SelfTestCount);
            var p393CountProblems = CountPinProblems(p393CountPin);
            Check(failedP393SelfTests.Count == 0 && p393CountProblems.Count == 0 && UnparsedPins(source).Count == 0 && ArrayDeclarations(source).Count == 0
                && PinPlacements(source).Count == 0 && TupleArrayNames(source).Count == 0 && ReadCode(source).Openers.Count == 0,
                "P3-93 tests/mcp/GenerateTypologyToolTests.cs source: other-suffix and split unparsed pins, typed and reassigned array declarations, multi-parameter lambda and explicit-tuple foreach receivers, a pair moved below its array, the stale finder's reach ("
                + CountShown(p393CountPin) + ") | failed self-tests [" + string.Join(" ; ", failedP393SelfTests) + "], count pins [" + string.Join(" ; ", p393CountProblems) + "]");
            // P3-93: the contract states the P3-93 count, the P3-85 reader-pin exception, the wider unparsed pins, array
            // declarations and receivers, the pair moved below and the finder's reach, and cites the P3-91 runs.
            var p393Sentence = "P3-93: the P3-93 self-tests number " + N(P393SelfTestCount) + " (pinned and read through the count-pin function in this task's check; one added or removed updates its pin and this count in the same change); the P3-85 sentence's rule that each pin is read in the check of the task that added it holds for every count pin but the P3-66 reader pin, read in the P3-69 check since P3-89; a code line naming after `Pinned:` a self-test count constant or any other declared `const int` (another suffix) that is no one-line pin declaration is reported, also when `Pinned:` sits on the first line of a split pin and `Entries` on the second, or the constant on the line after `Pinned:` (each planted; a name after `Pinned:` that is no constant, such as a variable, is not read, a stated limit); a typed declaration (`(string Name, bool Passed)[] x = new`) and a reassignment (`x = new`) of a pinned array count as declarations, so either beside its `var` line is refused (planted; the declaration self-tests compare as sets); the tuple-name check reads the element parameter of a multi-parameter lambda (`.Select((p, i) =>`) and a `foreach` loop variable typed with an explicit tuple (planted); a constant-and-pin pair moved below its array is reported as not right after its array (planted); the stale-wording finder reads the test file's comments only, so the contract, whose P3-91 sentence quotes one of its stale phrases, is outside its reach (the phrase found in the contract and in no comment, self-tested); P3-91 relay411 CI red 48392144007, green 48395829763";
            Check(paragraph.Contains(p393Sentence, StringComparison.Ordinal)
                && paragraph.Contains("P3-91 relay411 CI red 48392144007, green 48395829763", StringComparison.Ordinal),
                "P3-93 docs/contracts P3-34 paragraph: the P3-93 count, the P3-85 reader-pin exception, the wider unparsed pins, declarations and receivers, the pair moved below, the finder's reach, the P3-91 runs | " + Short(paragraph));
            // P3-50: the contract states the multi-line groups, the quoting across lines, the trailing-; rule and the run
            // block header, cites the P3-48 runs, and pins the number of checks this section runs (the last check is this
            // one; the macOS step's notice counts them as PASS lines).
            // P3-52: must equal the number in the contract's "section 9 runs N checks" sentence (docs/contracts/module-contracts.md,
            // P3-34 paragraph); a new section-9 check bumps both together.
            // P3-54: 43 → 44 (the P3-54 contract check).
            // P3-56: 44 → 45 (the P3-56 contract check).
            // P3-58: 45 → 46 (the P3-58 contract check).
            // P3-60: 46 → 47 (the P3-60 contract check).
            // P3-62: 47 → 49 (the P3-62 comment and contract checks).
            // P3-64: 49 → 51 (the P3-64 comment and contract checks).
            // P3-66: 51 → 53 (the P3-66 comment and contract checks).
            // P3-69: 53 → 55 (the P3-69 source and contract checks).
            // P3-71: 55 → 56 (the P3-71 contract check).
            // P3-73: 56 → 58 (the P3-73 source and contract checks).
            // P3-75: 58 → 60 (the P3-75 source and contract checks).
            // P3-77: 60 → 62 (the P3-77 source and contract checks).
            // P3-79: 62 → 64 (the P3-79 source and contract checks).
            // P3-81: 64 → 66 (the P3-81 source and contract checks).
            // P3-83: 66 → 68 (the P3-83 source and contract checks).
            // P3-85: 68 → 70 (the P3-85 source and contract checks).
            // P3-87: 70 → 72 (the P3-87 source and contract checks).
            // P3-89: 72 → 74 (the P3-89 source and contract checks).
            // P3-91: 74 → 76 (the P3-91 source and contract checks).
            // P3-93: 76 → 78 (the P3-93 source and contract checks).
            const int SectionNineChecks = 78;
            Check(paragraph.Contains("quoting is followed across lines (a single- or double-quoted string, or a backslash-newline inside double quotes, spanning lines stays one masked word)", StringComparison.Ordinal)
                && paragraph.Contains("a `{ ... }`, `( ... )` or `$( ... )` group left open at a line end is joined up to its closing line (each newline inside it read as `;`), so a pipe or guard on the closing line counts", StringComparison.Ordinal)
                && paragraph.Contains("a line ending in `;` is joined inside a group and ends the command outside one", StringComparison.Ordinal)
                // P3-56: the run-block-header sentence is reconciled with the P3-54 header forms and pinned by the P3-56 check.
                && paragraph.Contains("section 9 runs " + N(SectionNineChecks) + " checks on every OS (pinned; the macOS step's notice counts them as PASS lines)", StringComparison.Ordinal)
                && paragraph.Contains("P3-48 relay294 CI red 45739002694, green 45741045276", StringComparison.Ordinal)
                && names.Count + 1 == SectionNineChecks,
                "P3-50 docs/contracts P3-34 paragraph: multi-line groups, quoting across lines, trailing ;, run block header, the P3-48 runs; section 9 runs "
                + N(SectionNineChecks) + " checks | ran " + N(names.Count + 1) + " | " + Short(paragraph));
        }
        finally
        {
            try { Directory.Delete(scratch, recursive: true); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    // P3-38: section 9 alone, for the macOS CI job (which runs no other tests/mcp section). StartupHook.Initialize enters it
    // when SectionVariable is "9" (the job runs `dotnet Bim.Mcp.Tests.dll` with DOTNET_STARTUP_HOOKS naming the same
    // assembly) and exits with its code before Main. The in-process server is a default McpServer, as Program.cs's; Check
    // throws on the first failure and prints an Actions annotation, as Program.cs does. Server removes SectionVariable from
    // every child, so the hooked Bim.Mcp.dll never re-enters this.
    public static int SectionNineOnly()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "global.json"))) dir = dir.Parent;
        var work = Path.Combine(Path.GetTempPath(), "mcp-section-9-" + Guid.NewGuid().ToString("N"));
        var passed = 0;
        try
        {
            if (dir is null) throw new Exception("repository root with global.json not found from " + AppContext.BaseDirectory);
            Directory.CreateDirectory(work);
            var dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } host ? host : "dotnet";
            var server = new McpServer();
            JsonObject Call(string request) => (JsonNode.Parse(server.Handle(request) ?? throw new Exception("expected response for: " + request)) ?? throw new Exception("null json")).AsObject();
            StdioStderrRun(dir.FullName, work, dotnet, Call, (condition, name) =>
            {
                if (!condition) throw new Exception(name);
                Console.WriteLine("PASS " + name);
                passed++;
            });
            if (passed == 0) throw new Exception("section 9 ran no check");
            Console.WriteLine(JsonSerializer.Serialize(new { passed, section = 9, os = OperatingSystem.IsMacOS() ? "macOS" : OperatingSystem.IsWindows() ? "Windows" : "Linux" }));
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            Console.WriteLine("::error title=mcp-generate-typology-section-9::" + exception.Message.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal));
            return 1;
        }
        finally
        {
            try { if (Directory.Exists(work)) Directory.Delete(work, recursive: true); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }
}

// P3-34: the DOTNET_STARTUP_HOOKS entry GenerateTypologyToolTests section 9 lends to the real Release Bim.Mcp.dll process
// (the runtime calls Initialize() before the server's Main; type in the global namespace, as the runtime requires). It
// does nothing unless BIM_TEST_P3_34_LOG is set (or, P3-38, BIM_TEST_P3_38_SECTION is "9": it then runs section 9 alone and
// exits; Server never passes that variable on). It appends "hook:<seam>:<stderr>" to that log, sets the server's
// GenerateTypologyCommand.UnguardedWorkProbe ("unguarded") or GuardedWorkProbe ("guarded") to throw
// InvalidOperationException(FailureMessage) by reflection on the loaded Bim.Mcp assembly (the production seams have no
// other switch), and replaces Console.Error with an AttemptWriter logging to the file: "pipe" forwards to the real stderr,
// "io" / "invalid" throw IOException / InvalidOperationException(StderrMessage), "disposed" forwards to a disposed
// StringWriter; "none" keeps the real stderr. Test-only: Bim.Mcp.dll and its sources are unchanged.
internal static class StartupHook
{
    public const string SeamVariable = "BIM_TEST_P3_34_SEAM";
    public const string StderrVariable = "BIM_TEST_P3_34_STDERR";
    public const string LogVariable = "BIM_TEST_P3_34_LOG";
    public const string FailureMessage = "boom generate_typology P3-34 stdio original";
    public const string StderrMessage = "p3-34 stderr rejects the diagnostic";
    public const string SectionVariable = "BIM_TEST_P3_38_SECTION";
    public const string FillVariable = "BIM_TEST_P3_40_FILL";
    public const string FillChunkVariable = "BIM_TEST_P3_40_CHUNK";
    public const long FillLimit = 16L << 20;
    // Every variable a child must not inherit from the test process (Server and the capacity writer remove them first).
    public static readonly string[] Variables = { SeamVariable, StderrVariable, LogVariable, SectionVariable, FillVariable, FillChunkVariable };

    public static void Initialize()
    {
        // P3-38: the macOS CI job's section-9-only entry (GenerateTypologyToolTests.SectionNineOnly); never set in a child.
        if (Environment.GetEnvironmentVariable(SectionVariable) == "9") Environment.Exit(GenerateTypologyToolTests.SectionNineOnly());
        // P3-40: the pipe-capacity writer (section 9's Capacity): FillLimit bytes to stdout in chunk-sized writes, a log
        // line before each write, then exit before Main. Its reader reads nothing until the writer is blocked and killed.
        var fill = Environment.GetEnvironmentVariable(FillVariable);
        if (!string.IsNullOrEmpty(fill)) Environment.Exit(Fill(fill, int.Parse(Environment.GetEnvironmentVariable(FillChunkVariable) ?? "1024", System.Globalization.CultureInfo.InvariantCulture)));
        var log = Environment.GetEnvironmentVariable(LogVariable);
        if (string.IsNullOrEmpty(log)) return;
        var seam = Environment.GetEnvironmentVariable(SeamVariable) ?? "none";
        var stderr = Environment.GetEnvironmentVariable(StderrVariable) ?? "none";
        File.AppendAllText(log, "hook:" + seam + ":" + stderr + "\n");
        const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        var command = System.Reflection.Assembly.Load(new System.Reflection.AssemblyName("Bim.Mcp")).GetType("Bim.Cli.GenerateTypologyCommand", throwOnError: true)!;
        Action fail = () => throw new InvalidOperationException(FailureMessage);
        if (seam == "unguarded") command.GetProperty("UnguardedWorkProbe", Any)!.SetValue(null, fail);
        else if (seam == "guarded") command.GetProperty("GuardedWorkProbe", Any)!.SetValue(null, fail);
        void Record(string entry) => File.AppendAllText(log, entry + "\n");
        TextWriter? replacement = stderr switch
        {
            "pipe" => new AttemptWriter(Console.Error, null, Record),
            "io" => new AttemptWriter(null, () => new IOException(StderrMessage), Record),
            "invalid" => new AttemptWriter(null, () => new InvalidOperationException(StderrMessage), Record),
            "disposed" => new AttemptWriter(Disposed(), null, Record),
            _ => null,
        };
        if (replacement is not null) Console.SetError(replacement);
    }

    static int Fill(string log, int chunk)
    {
        var bytes = new byte[chunk];
        Array.Fill(bytes, (byte)'x');
        using var stdout = Console.OpenStandardOutput();
        for (long total = 0; total < FillLimit; total += chunk)
        {
            File.AppendAllText(log, "write:" + total.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\n");
            stdout.Write(bytes, 0, chunk);
        }
        File.AppendAllText(log, "done\n");
        return 0;
    }

    static StringWriter Disposed()
    {
        var closed = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        closed.Dispose();
        return closed;
    }
}

// P3-34: a stderr that records each write attempt ("attempt:<escaped value>") through log, then throws failure() or
// forwards the same overload to inner (an exception from inner is recorded as "forward-threw:<type>" and rethrown).
internal sealed class AttemptWriter(TextWriter? inner, Func<Exception>? failure, Action<string> log) : TextWriter
{
    public override Encoding Encoding => new UTF8Encoding(false);
    void Attempt(string value, Action<TextWriter> forward)
    {
        log("attempt:" + Escape(value));
        if (failure is not null) throw failure();
        if (inner is null) return;
        try { forward(inner); }
        catch (Exception error) { log("forward-threw:" + error.GetType().FullName); throw; }
    }
    public override void Write(char value) => Attempt(value.ToString(), w => w.Write(value));
    public override void Write(string? value) => Attempt(value ?? "", w => w.Write(value));
    public override void Write(char[] buffer, int index, int count) => Attempt(new string(buffer, index, count), w => w.Write(buffer, index, count));
    public override void WriteLine() => Attempt("", w => w.WriteLine());
    public override void WriteLine(string? value) => Attempt(value ?? "", w => w.WriteLine(value));
    public override void Flush() { }
    public static string Escape(string text) => text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\r", "\\r", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal);
}
