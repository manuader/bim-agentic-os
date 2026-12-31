using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bim.Core;

// P5-84: the P5-83 gaps of the MCP tool skill_qa.
// Oracles:
//   1. The tools/list description and the pack parameter description are pinned literally: the description lists every
//      typed refusal code the CLI emits (input_*, skill_qa_project_invalid, skill_qa_repository_not_found, the loader's
//      code, skill_qa_pack_unknown, skill_qa_pack_not_qa, skill_qa_no_packs, skill_qa_unresolved, skill_qa_internal_error)
//      and says that usage problems, an empty pack array and (P5-85) a lone-surrogate string included, are JSON-RPC -32602
//      skill_qa_usage; it names no --bcf.
//   2. skill_qa_unresolved: a skills directory whose one qa pack requires an absent pack, with and without an explicit
//      pack, in process and over the real Release Bim.Mcp.dll stdio: the text is the CLI skill-qa stdout line byte for
//      byte (pinned literally), isError = (CLI exit 1), exit 1.
//   3. skill_qa_repository_not_found: copies of the Release Bim.Mcp.dll and CLI outside any repository and package, no
//      skills_path: the copied server answers the copied CLI's line byte for byte (pinned literally), isError true, exit 1.
//      On CI the case never skips.
//   4. -32602 usage refusals carry the MCP usage detail (pinned literally, no --bcf, no --bcf-timestamp), for every shape
//      the verb's parser refuses, in process and over the real server; the CLI still prints its own usage line (pinned
//      literally, --bcf included: CLI bytes unchanged).
//   5. An empty pack array is -32602 with a pinned literal detail.
// Tool name, codes and texts are literals here (not the tool's constants).
internal static class SkillQaRefusalToolTests
{
    const string ToolName = "skill_qa";
    const string UsagePrefix = "invalid_params: skill_qa_usage: ";
    const string McpUsage = "usage: skill_qa {project_path, skills_path?, pack?}: project_path and skills_path are paths, pack a non-empty array of distinct pack ids; every value is non-blank text without NUL that does not start with --";
    const string EmptyPack = "invalid_params: skill_qa_usage: pack, when given, lists at least one pack id";
    const string CliUsageLine = "{\"status\":\"failed\",\"code\":\"skill_qa_usage\",\"detail\":\"usage: skill-qa project.json [--skills skills-directory] [--pack id]... [--bcf out.bcfzip|out.bcf --bcf-timestamp yyyy-MM-ddTHH:mm:ssZ]\"}";
    const string Description = "Read-only QA (P5-81) of a BIM-IR Project file against the QA skill packs (kind qa) of a skills directory (default: the release package's skills first, else the repository's): every qa pack, or exactly the given pack ids; returns {status succeeded, skills_path, packs, checked, findings, not_evaluable, errors, warnings, passed} (isError when passed is false, as the CLI exits 1) or a typed refusal with isError true: input_*, skill_qa_project_invalid, skill_qa_repository_not_found (no skills_path and neither a release package nor a repository above the server), the skills loader's code (e.g. root_missing), skill_qa_pack_unknown, skill_qa_pack_not_qa, skill_qa_no_packs, skill_qa_unresolved (the resolver's issues), skill_qa_internal_error; the text is byte-equal to the CLI stdout. Usage problems are JSON-RPC -32602 invalid_params: skill_qa_usage (a blank, NUL-holding or dash-dash-prefixed value, the same pack twice, an empty pack array, a pack entry that is not a string, a lone-surrogate string, whose detail is \"<argument> is not valid text\"); writes nothing, no BCF (CLI: skill-qa project.json [--skills skills-directory] [--pack id]...).";
    const string PackDescription = "QA pack ids to run, each once; when given, at least one; default every qa pack of the directory";
    const string NeedsMissing = "xx.qa.needs-missing";
    const string UnresolvedLine = "{\"status\":\"failed\",\"code\":\"skill_qa_unresolved\",\"issues\":[{\"code\":\"dependency_missing\",\"subject\":\"xx.qa.absent\",\"detail\":\"xx.qa.absent is not in the catalog; required by xx.qa.needs-missing\"}]}";
    const string RepositoryNotFoundLine = "{\"status\":\"failed\",\"code\":\"skill_qa_repository_not_found\"}";

    public static void Run(string root, string work, string dotnet, string cliDll, Func<string, JsonObject> call, Func<string, string> mcpProcess, Action<bool, string> check)
    {
        void Check(bool condition, string name) => check(condition, "P5-84 skill_qa: " + name);
        try { Checks(root, work, dotnet, cliDll, call, mcpProcess, Check); }
        catch (Exception error) { Check(false, "oracle threw " + error.GetType().Name + ": " + error.Message); }
    }

    static void Checks(string root, string work, string dotnet, string cliDll, Func<string, JsonObject> call, Func<string, string> mcpProcess, Action<bool, string> Check)
    {
        static string Short(string text) => text.Length > 700 ? text[..700] + "..." : text;
        static string Text(JsonObject response) => response["result"]?["content"]?[0]?["text"]?.GetValue<string>() ?? "<no text>";
        static bool IsError(JsonObject response) => response["result"]?["isError"]?.GetValue<bool>() == true;
        static bool IsResult(JsonObject response) => response["result"] is JsonObject result && result["content"] is JsonArray && !response.ContainsKey("error");
        static int? ErrorCode(JsonObject response) => response["error"]?["code"]?.GetValue<int>();
        static string? ErrorMessage(JsonObject response) => response["error"]?["message"]?.GetValue<string>();
        var id = 8400;
        string Line(JsonObject arguments) => new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = ++id, ["method"] = "tools/call",
            ["params"] = new JsonObject { ["name"] = ToolName, ["arguments"] = arguments },
        }.ToJsonString();
        static JsonArray Packs(params string[] packs) => new(packs.Select(p => (JsonNode?)JsonValue.Create(p)).ToArray());

        (int Exit, string Out) CliAt(string dll, params string[] arguments)
        {
            var start = new ProcessStartInfo(dotnet) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = new UTF8Encoding(false) };
            start.ArgumentList.Add(dll);
            start.ArgumentList.Add("skill-qa");
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("CLI process did not start: " + dotnet);
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(180000)) { process.Kill(true); return (-1, "<timed out>"); }
            process.WaitForExit();
            _ = stderr.Result;
            var text = stdout.Result;
            if (text.EndsWith('\n')) text = text[..^1];
            if (text.EndsWith('\r')) text = text[..^1];
            return (process.ExitCode, text);
        }
        JsonObject[] McpAt(string dll, params string[] lines)
        {
            var start = new ProcessStartInfo(dotnet) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
                StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = new UTF8Encoding(false) };
            start.ArgumentList.Add(dll);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("MCP copy did not start: " + dotnet);
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            try { process.StandardInput.Write(string.Concat(lines.Select(line => line + "\n"))); process.StandardInput.Close(); } catch (IOException) { }
            if (!process.WaitForExit(180000)) { process.Kill(true); throw new InvalidOperationException("MCP copy timed out: " + dll); }
            process.WaitForExit();
            _ = stderr.Result;
            return stdout.Result.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => JsonNode.Parse(line.TrimEnd('\r'))!.AsObject()).ToArray();
        }

        // ---- 1. description pins ----
        var listed = call(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 2, ["method"] = "tools/list" }.ToJsonString())["result"]!["tools"]!.AsArray();
        var tool = listed.FirstOrDefault(t => t!["name"]!.GetValue<string>() == ToolName);
        Check(tool is not null, "listed");
        var description = tool?["description"]?.GetValue<string>() ?? "";
        Check(description == Description, "the description is pinned literally | " + description);
        foreach (var code in new[] { "input_*", "skill_qa_project_invalid", "skill_qa_repository_not_found", "root_missing", "skill_qa_pack_unknown", "skill_qa_pack_not_qa",
            "skill_qa_no_packs", "skill_qa_unresolved", "skill_qa_internal_error", "skill_qa_usage", "-32602", "an empty pack array" })
            Check(description.Contains(code, StringComparison.Ordinal), "the description names " + code);
        Check(!description.Contains("--bcf", StringComparison.Ordinal), "the description names no --bcf option");
        var packDescription = tool?["inputSchema"]?["properties"]?["pack"]?["description"]?.GetValue<string>() ?? "";
        Check(packDescription == PackDescription, "the pack parameter description is pinned literally | " + packDescription);

        // ---- fixtures ----
        var scratch = Path.Combine(work, "skill-qa-mcp-refusals");
        var fixtures = Path.Combine(scratch, "fixtures");
        Directory.CreateDirectory(fixtures);
        var levelId = Guid.Parse("00000000-0000-4000-8000-000000000c01");
        var project = Path.Combine(fixtures, "level.json");
        File.WriteAllText(project, JsonSerializer.Serialize(new Project(Guid.Parse("00000000-0000-4000-8000-000000000cff"), 0,
            new[] { new Element(levelId, "level", new[] { 0.0 }, Array.Empty<Guid>(), new Provenance("skill-qa-refusal-tool-tests", "unit")) })), new UTF8Encoding(false));
        var unresolvedSkills = Path.Combine(fixtures, "unresolved-skills");
        Directory.CreateDirectory(Path.Combine(unresolvedSkills, NeedsMissing));
        File.WriteAllText(Path.Combine(unresolvedSkills, NeedsMissing, "skill.json"),
            "{\"manifest_version\":1,\"id\":\"" + NeedsMissing + "\",\"version\":\"1.0.0\",\"kind\":\"qa\",\"description\":\"P5-84 fixture: requires an absent pack\",\"priority\":1,"
            + "\"requires\":[{\"id\":\"xx.qa.absent\",\"range\":\"^1.0.0\"}]}", new UTF8Encoding(false));

        // ---- 2. skill_qa_unresolved ----
        var unresolvedCases = new (string Label, JsonObject Arguments, string[] CliArguments)[]
        {
            ("unresolved, every qa pack", new JsonObject { ["project_path"] = project, ["skills_path"] = unresolvedSkills }, [project, "--skills", unresolvedSkills]),
            ("unresolved, an explicit pack", new JsonObject { ["project_path"] = project, ["skills_path"] = unresolvedSkills, ["pack"] = Packs(NeedsMissing) },
                [project, "--skills", unresolvedSkills, "--pack", NeedsMissing]),
        };
        foreach (var (label, arguments, cliArguments) in unresolvedCases)
        {
            var cli = CliAt(cliDll, cliArguments);
            Check(cli.Exit == 1 && cli.Out == UnresolvedLine, label + ": the CLI prints the pinned skill_qa_unresolved line, exit 1 | exit " + cli.Exit.ToString(CultureInfo.InvariantCulture) + " " + Short(cli.Out));
            var response = call(Line(arguments));
            Check(IsResult(response) && Text(response) == cli.Out && IsError(response) == (cli.Exit == 1),
                label + ": tool text byte-equal to the CLI stdout, isError = (exit 1) | " + Short(response.ToJsonString()));
        }

        // ---- 4/5. usage details (in process) ----
        var cliUsage = CliAt(cliDll, "--bcf");
        Check(cliUsage.Exit == 1 && cliUsage.Out == CliUsageLine, "the CLI usage line is unchanged (its --bcf usage text) | exit " + cliUsage.Exit.ToString(CultureInfo.InvariantCulture) + " " + Short(cliUsage.Out));
        Check(!McpUsage.Contains("--bcf", StringComparison.Ordinal) && !McpUsage.Contains("bcf", StringComparison.OrdinalIgnoreCase), "fixture: the MCP usage detail names no --bcf or --bcf-timestamp");
        var usage = new (string Label, JsonObject Arguments)[]
        {
            ("a blank project path", new JsonObject { ["project_path"] = " " }),
            ("a flag-shaped project path", new JsonObject { ["project_path"] = "--x" }),
            ("--bcf as the project path", new JsonObject { ["project_path"] = "--bcf" }),
            ("a NUL project path", new JsonObject { ["project_path"] = "a\0b.json" }),
            ("a blank skills path", new JsonObject { ["project_path"] = project, ["skills_path"] = " " }),
            ("a flag-shaped skills path", new JsonObject { ["project_path"] = project, ["skills_path"] = "--bcf-timestamp" }),
            ("a repeated pack", new JsonObject { ["project_path"] = project, ["pack"] = Packs("bim.qa.element-basics", "bim.qa.element-basics") }),
            ("a blank pack", new JsonObject { ["project_path"] = project, ["pack"] = Packs("") }),
            ("a flag-shaped pack", new JsonObject { ["project_path"] = project, ["pack"] = Packs("--bcf") }),
            ("a NUL pack", new JsonObject { ["project_path"] = project, ["pack"] = Packs("a\0b") }),
        };
        foreach (var (label, arguments) in usage)
        {
            var response = call(Line(arguments));
            Check(ErrorCode(response) == -32602 && response["result"] is null && ErrorMessage(response) == UsagePrefix + McpUsage,
                label + " is -32602 with the MCP usage detail | " + Short(response.ToJsonString()));
        }
        {
            var response = call(Line(new JsonObject { ["project_path"] = project, ["pack"] = new JsonArray() }));
            Check(ErrorCode(response) == -32602 && response["result"] is null && ErrorMessage(response) == EmptyPack, "an empty pack array is -32602 \"" + EmptyPack + "\" | " + Short(response.ToJsonString()));
        }

        // ---- 2/4/5 over the real Release Bim.Mcp.dll stdio ----
        {
            var stdin = Line(new JsonObject { ["project_path"] = project, ["skills_path"] = unresolvedSkills }) + "\n"
                + Line(new JsonObject { ["project_path"] = project, ["pack"] = Packs("bim.qa.element-basics", "bim.qa.element-basics") }) + "\n"
                + Line(new JsonObject { ["project_path"] = project, ["pack"] = new JsonArray() }) + "\n";
            var lines = mcpProcess(stdin).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();
            Check(lines.Length == 3, "the real Bim.Mcp.dll answers three lines | " + Short(string.Join(" / ", lines)));
            if (lines.Length == 3)
            {
                var parsed = lines.Select(l => JsonNode.Parse(l)!.AsObject()).ToArray();
                Check(IsResult(parsed[0]) && IsError(parsed[0]) && Text(parsed[0]) == UnresolvedLine, "real server: skill_qa_unresolved equals the CLI line | " + Short(lines[0]));
                Check(ErrorCode(parsed[1]) == -32602 && ErrorMessage(parsed[1]) == UsagePrefix + McpUsage, "real server: a repeated pack is -32602 with the MCP usage detail | " + Short(lines[1]));
                Check(ErrorCode(parsed[2]) == -32602 && ErrorMessage(parsed[2]) == EmptyPack, "real server: an empty pack array is -32602 with the pinned detail | " + Short(lines[2]));
            }
        }

        // ---- 3. skill_qa_repository_not_found from copies outside any repository ----
        {
            static bool UnderRepository(string directory)
            {
                for (var dir = new DirectoryInfo(directory); dir is not null; dir = dir.Parent)
                    if (File.Exists(Path.Combine(dir.FullName, "global.json"))) return true;
                return false;
            }
            static string CopyBinary(string dll, string target)
            {
                var source = Path.GetDirectoryName(dll)!;
                foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
                {
                    var destination = Path.Combine(target, Path.GetRelativePath(source, file));
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    File.Copy(file, destination);
                }
                return Path.Combine(target, Path.GetFileName(dll));
            }
            var mcpDll = Path.Combine(root, "interfaces", "mcp", "bin", "Release", "net8.0", "Bim.Mcp.dll");
            Check(File.Exists(mcpDll), "fixture: the Release Bim.Mcp.dll exists (" + mcpDll + ")");
            var outsideBase = new[] { Environment.GetEnvironmentVariable("RUNNER_TEMP"), Path.GetTempPath(), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), OperatingSystem.IsWindows() ? null : "/tmp" }
                .FirstOrDefault(candidate => !string.IsNullOrEmpty(candidate) && Directory.Exists(candidate) && !UnderRepository(candidate));
            var onCi = new[] { "CI", "GITHUB_ACTIONS", "RUNNER_TEMP" }.Any(variable => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(variable)));
            if (onCi) Check(outsideBase is not null, "on CI a writable directory outside any repository exists, so repository_not_found runs (no skip)");
            if (outsideBase is null) Console.WriteLine("SKIP P5-84 skill_qa repository_not_found: no writable directory outside a repository (local run)");
            else if (File.Exists(mcpDll))
            {
                var outsideRoot = Path.Combine(outsideBase, "bim-p5-84-outside-" + Guid.NewGuid().ToString("N"));
                try
                {
                    var outsideMcp = CopyBinary(mcpDll, Path.Combine(outsideRoot, "mcp"));
                    var outsideCli = CopyBinary(cliDll, Path.Combine(outsideRoot, "cli"));
                    Check(!UnderRepository(outsideRoot), "fixture: the outside copies have no global.json above them");
                    foreach (var (label, arguments, cliArguments) in new (string, JsonObject, string[])[]
                    {
                        ("repository_not_found, every qa pack", new JsonObject { ["project_path"] = project }, [project]),
                        ("repository_not_found, an explicit pack", new JsonObject { ["project_path"] = project, ["pack"] = Packs("bim.qa.element-basics") }, [project, "--pack", "bim.qa.element-basics"]),
                    })
                    {
                        var cli = CliAt(outsideCli, cliArguments);
                        Check(cli.Exit == 1 && cli.Out == RepositoryNotFoundLine, label + ": the copied CLI prints the pinned line, exit 1 | exit " + cli.Exit.ToString(CultureInfo.InvariantCulture) + " " + Short(cli.Out));
                        var responses = McpAt(outsideMcp, Line(arguments));
                        var response = responses.Length == 1 ? responses[0] : new JsonObject();
                        Check(responses.Length == 1 && IsResult(response) && Text(response) == cli.Out && IsError(response) == (cli.Exit == 1),
                            label + ": the copied server's text is byte-equal to the copied CLI stdout, isError = (exit 1) | " + Short(response.ToJsonString()));
                    }
                    // With skills_path the outside copies need no repository: the unresolved line again.
                    var withSkills = McpAt(outsideMcp, Line(new JsonObject { ["project_path"] = project, ["skills_path"] = unresolvedSkills }));
                    Check(withSkills.Length == 1 && IsError(withSkills[0]) && Text(withSkills[0]) == UnresolvedLine, "outside copies with skills_path: skill_qa_unresolved | " + Short(withSkills.Length == 1 ? withSkills[0].ToJsonString() : ""));
                    var usageOutside = McpAt(outsideMcp, Line(new JsonObject { ["project_path"] = "--bcf" }));
                    Check(usageOutside.Length == 1 && ErrorCode(usageOutside[0]) == -32602 && ErrorMessage(usageOutside[0]) == UsagePrefix + McpUsage,
                        "outside copies: usage is -32602 with the MCP usage detail (usage before the skills directory)");
                }
                finally { try { Directory.Delete(outsideRoot, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
            }
        }
    }
}
