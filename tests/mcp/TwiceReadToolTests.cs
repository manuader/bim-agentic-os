using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bim.Core;

// P5-30: twice-read bytes through the MCP tools skill_list and jurisdiction_resolve over one generated package fixture.
// Fixture: <pkg>/cli (a copy of the Release CLI) and <pkg>/mcp (a copy of the Release MCP server) beside VERSION,
// manifest.json and skills/, whose skills/ hold one code pack xx.p530m.pack with a jurisdiction.json sidecar (code
// xx.p530m, not a stub), and a skills.lock.json pinning it outside the package. Three phases:
//   success                 the valid sidecar; every line succeeds;
//   sidecar drift           the sidecar's note edited after pinning: skill-list and unlocked resolve still succeed, the
//                           locked resolve is skill_lock_drift on the pack;
//   sidecar json_invalid    the sidecar rewritten malformed and the pack pinned again in a second lock: every line is
//                           json_invalid at xx.p530m.pack/jurisdiction.json.
// Oracles, per phase: the CLI lines are the stdout (without the newline) of real processes of the packaged CLI for
// `skill-list --skills <pkg>/skills`, `jurisdiction-resolve --code xx.p530m` and the same with `--lock <lock>`; every
// line (success, skill_lock_drift and json_invalid) is pinned literally. Then
//   1. in process: the harness's one McpServer answers skill_list {skills}, jurisdiction_resolve {code} and
//      jurisdiction_resolve {code, lock_path} twice each, with AppContext.BaseDirectory pointed at <pkg>/cli through
//      APP_CONTEXT_BASE_DIRECTORY for the calls (restored in a finally; a negative control without it answers
//      jurisdiction_unknown): both texts byte-equal to the CLI line, isError = (CLI exit 1);
//   2. one real process of the packaged server <pkg>/mcp/Bim.Mcp.dll (package-first through SkillPackLookup.PackageRoot of
//      its mcp/ directory) answers the same six calls on one stdin, each response carrying its request id, with the same
//      texts and isError;
//   3. the skills tree and the lock bytes are unchanged by every phase.
// Two in-process LoadLocked reads of the success inputs are unequal registries (P5-27 reference identity).
internal static class TwiceReadToolTests
{
    const string Pack = "xx.p530m.pack";
    const string Code = "xx.p530m";

    public static void Run(string root, string work, string dotnet, string cliDll, string mcpDll, Func<string, JsonObject> call, Action<bool, string> check)
    {
        void Check(bool condition, string name) => check(condition, "P5-30 twice-read: " + name);
        static string Short(string text) => text.Length > 600 ? text[..600] + "..." : text;
        var package = Path.Combine(work, "twice-read-mcp", "pkg");
        var packageCli = Path.Combine(package, "cli");
        var packageMcp = Path.Combine(package, "mcp");
        CopyDirectory(Path.GetDirectoryName(cliDll)!, packageCli);
        CopyDirectory(Path.GetDirectoryName(mcpDll)!, packageMcp);
        File.WriteAllText(Path.Combine(package, "VERSION"), "0.0.0-test\n");
        File.WriteAllText(Path.Combine(package, "manifest.json"), "{}\n");
        var skills = Path.Combine(package, "skills");
        Directory.CreateDirectory(Path.Combine(skills, Pack));
        File.WriteAllText(Path.Combine(skills, Pack, "skill.json"),
            "{\"manifest_version\":1,\"id\":\"" + Pack + "\",\"version\":\"1.2.3\",\"kind\":\"code\",\"description\":\"fictitious test fixture\",\"priority\":10,\"rules\":[]}\n", new UTF8Encoding(false));
        var sidecar = Path.Combine(skills, Pack, "jurisdiction.json");
        static string Sidecar(string note) =>
            "{\"jurisdiction_version\":1,\"code\":\"" + Code + "\",\"pack\":\"" + Pack + "\",\"country_names\":[\"Fixture Country\"],\"municipality_names\":[\"Fixture Town\"],\"stub\":false,\"note\":\"" + note + "\"}\n";
        File.WriteAllText(sidecar, Sidecar("fictitious test fixture"), new UTF8Encoding(false));
        var lockPath = Path.Combine(work, "twice-read-mcp", "p530m.skills.lock.json");
        File.WriteAllBytes(lockPath, SkillLockFile.Serialize(SkillLocking.Pin(skills, new[] { Pack })));
        var packageCliDll = Path.Combine(packageCli, "Bim.Cli.dll");
        var packageMcpDll = Path.Combine(packageMcp, "Bim.Mcp.dll");
        var packageBase = packageCli + Path.DirectorySeparatorChar;

        (int Exit, string Out) Cli(params string[] arguments)
        {
            var start = new ProcessStartInfo(dotnet) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = new UTF8Encoding(false) };
            start.ArgumentList.Add(packageCliDll);
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("CLI process did not start: " + dotnet);
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(120000)) { process.Kill(true); return (-1, "<timed out>"); }
            process.WaitForExit();
            // P5-34: the packaged CLI writes nothing on stderr for any line these sections compare.
            Check(stderr.Result.Length == 0, "the packaged CLI " + string.Join(" ", arguments) + " writes nothing on stderr | " + Short(stderr.Result));
            var text = stdout.Result;
            if (text.EndsWith('\n')) text = text[..^1];
            if (text.EndsWith('\r')) text = text[..^1];
            return (process.ExitCode, text);
        }
        string McpProcess(string stdin)
        {
            var start = new ProcessStartInfo(dotnet)
            {
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
                StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false),
            };
            start.ArgumentList.Add(packageMcpDll);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("MCP process did not start: " + dotnet);
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            try { process.StandardInput.Write(stdin); process.StandardInput.Close(); } catch (IOException) { }
            if (!process.WaitForExit(120000)) { process.Kill(true); throw new InvalidOperationException("packaged MCP server timed out"); }
            process.WaitForExit();
            // P5-36: the packaged server writes nothing on stderr for any exchange these sections compare.
            Check(stderr.Result.Length == 0, "the packaged MCP server writes nothing on stderr | " + Short(stderr.Result));
            return stdout.Result;
        }
        var id = 3000;
        string Line(string tool, JsonObject arguments) => new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = ++id, ["method"] = "tools/call",
            ["params"] = new JsonObject { ["name"] = tool, ["arguments"] = arguments },
        }.ToJsonString();
        static bool IsResult(JsonObject response) => response["result"] is JsonObject result && result["content"] is JsonArray && !response.ContainsKey("error");
        static string Text(JsonObject response) => response["result"]!["content"]![0]!["text"]!.GetValue<string>();
        static bool IsError(JsonObject response) => response["result"]!["isError"]!.GetValue<bool>();
        // One in-process call with the base-directory override held for the call only.
        JsonObject InProcess(string line, bool overridden)
        {
            var previous = AppContext.GetData("APP_CONTEXT_BASE_DIRECTORY");
            try
            {
                if (overridden) AppContext.SetData("APP_CONTEXT_BASE_DIRECTORY", packageBase);
                return call(line);
            }
            finally { if (overridden) AppContext.SetData("APP_CONTEXT_BASE_DIRECTORY", previous); }
        }
        var originalBase = AppContext.BaseDirectory;
        Check(Bim.Cli.SkillPackLookup.PackageRoot(packageCli) == Path.GetFullPath(package) && Bim.Cli.SkillPackLookup.PackageRoot(packageMcp) == Path.GetFullPath(package),
            "the generated package is a package root from both cli/ and mcp/");

        // P5-27 reference identity behind the bytes: two LoadLocked reads of the same inputs are unequal registries.
        var first = JurisdictionRegistry.LoadLocked(skills, lockPath);
        var second = JurisdictionRegistry.LoadLocked(skills, lockPath);
        Check(first.Registry is { } a && second.Registry is { } b && !ReferenceEquals(a, b) && !a.Equals(b) && !a.Equals((object)b)
            && !EqualityComparer<JurisdictionRegistry>.Default.Equals(a, b) && a.Codes.SequenceEqual(b.Codes) && a.Codes.SequenceEqual(new[] { Code }) && first != second,
            "two in-process LoadLocked reads of the same skills directory and lock succeed with the same codes and are unequal registries and loads | "
            + (first.Refusal?.ToString() ?? "") + " / " + (second.Refusal?.ToString() ?? ""));

        // Negative control: without the override the in-process server reads the repository skills (no xx.p530m claim).
        {
            var plain = InProcess(Line("jurisdiction_resolve", new JsonObject { ["code"] = Code }), overridden: false);
            Check(IsResult(plain) && IsError(plain) && Text(plain).StartsWith("{\"status\":\"failed\",\"code\":\"" + JurisdictionCodes.JurisdictionUnknown + "\"", StringComparison.Ordinal),
                "negative control: without the base-directory override in-process jurisdiction_resolve is jurisdiction_unknown (the override is load-bearing) | " + Short(plain.ToJsonString()));
        }

        var listLine = "{\"status\":\"succeeded\",\"skills_path\":" + JsonSerializer.Serialize(Path.TrimEndingDirectorySeparator(Path.GetFullPath(skills)))
            + ",\"packs\":[{\"id\":\"" + Pack + "\",\"version\":\"1.2.3\",\"kind\":\"code\",\"stub\":false,"
            + "\"source_confidence\":{\"rules\":0,\"cited\":0,\"owner-confirmed\":0,\"to-verify\":0,\"lowest\":\"none\"}}]}";
        const string ResolveLine = "{\"status\":\"succeeded\",\"code\":\"" + Code + "\",\"pack\":\"" + Pack + "\",\"version\":\"1.2.3\",\"stub\":false}";
        // Refusal lines pinned literally (red phase run 44731149194 probed placeholders and observed these on Windows; the
        // drift hashes are bim-skill-pack-sha256-v1 of the fixture bytes as pinned and as edited; the json_invalid detail is
        // the System.Text.Json message for the truncated sidecar, the same unlocked and under the lock).
        const string JsonInvalidLine = "{\"status\":\"failed\",\"code\":\"" + JurisdictionCodes.JsonInvalid + "\",\"subject\":\"" + Pack + "/jurisdiction.json\",\"detail\":\"$: Expected start of a property name or value, but instead reached end of data. LineNumber: 0 | BytePositionInLine: 29.\"}";
        const string DriftLine = "{\"status\":\"failed\",\"code\":\"" + JurisdictionCodes.SkillLockDrift + "\",\"subject\":\"" + Pack + "\",\"detail\":\"pinned 1.2.3 sha256 99a728983c2aed823b3864d14264a0d907c00da37623f299d69d2e4d834514ef, found 1.2.3 sha256 3ac41cdd3374f25fa76390ba53321908158bedcbdda75acb6bf40fe680b5b77c; an explicit lock update is required to accept it\"}";

        void Phase(string phase, string lockFile, Func<string, bool>[] expected)
        {
            var digest = TreeDigest(skills);
            var lockBytes = File.ReadAllBytes(lockFile);
            var cases = new (string Label, string Tool, JsonObject Arguments, string[] CliArguments)[]
            {
                ("skill_list", "skill_list", new JsonObject { ["skills"] = skills }, ["skill-list", "--skills", skills]),
                ("jurisdiction_resolve", "jurisdiction_resolve", new JsonObject { ["code"] = Code }, ["jurisdiction-resolve", "--code", Code]),
                ("jurisdiction_resolve with lock_path", "jurisdiction_resolve", new JsonObject { ["code"] = Code, ["lock_path"] = lockFile }, ["jurisdiction-resolve", "--code", Code, "--lock", lockFile]),
            };
            var cli = cases.Select(c => Cli(c.CliArguments)).ToArray();
            for (var index = 0; index < cases.Length; index++)
            {
                var expectedLine = cli[index].Exit is 0 or 1 && expected[index](cli[index].Out) && (cli[index].Exit == 0) == cli[index].Out.StartsWith("{\"status\":\"succeeded\"", StringComparison.Ordinal);
                Check(expectedLine,
                    phase + ": " + cases[index].Label + ": the packaged CLI line is the expected one | exit " + cli[index].Exit.ToString(CultureInfo.InvariantCulture) + " " + Short(cli[index].Out));
            }
            // 1. in process, two calls each on the one harness server.
            for (var index = 0; index < cases.Length; index++)
            {
                var responses = new[] { InProcess(Line(cases[index].Tool, cases[index].Arguments.DeepClone().AsObject()), true), InProcess(Line(cases[index].Tool, cases[index].Arguments.DeepClone().AsObject()), true) };
                for (var turn = 0; turn < responses.Length; turn++)
                    Check(IsResult(responses[turn]) && Text(responses[turn]) == cli[index].Out && IsError(responses[turn]) == (cli[index].Exit != 0),
                        phase + ": " + cases[index].Label + " in-process call #" + (turn + 1).ToString(CultureInfo.InvariantCulture) + " text byte-equal to the CLI line, isError = (exit 1) | "
                        + Short(responses[turn].ToJsonString()) + " | cli " + Short(cli[index].Out));
            }
            Check(AppContext.BaseDirectory == originalBase, phase + ": AppContext.BaseDirectory is restored after the in-process calls");
            // 2. one real packaged server, two calls each.
            var stdin = new StringBuilder();
            var requestIds = new List<int>();
            foreach (var c in cases) for (var turn = 0; turn < 2; turn++) { stdin.Append(Line(c.Tool, c.Arguments.DeepClone().AsObject())).Append('\n'); requestIds.Add(id); }
            var lines = McpProcess(stdin.ToString()).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();
            Check(lines.Length == cases.Length * 2, phase + ": the packaged Bim.Mcp.dll answers six lines | " + Short(string.Join(" / ", lines)));
            for (var at = 0; at < lines.Length && at < cases.Length * 2; at++)
            {
                var index = at / 2;
                var response = JsonNode.Parse(lines[at])!.AsObject();
                Check(response["id"] is JsonValue responseId && responseId.TryGetValue<int>(out var answered) && answered == requestIds[at]
                    && IsResult(response) && Text(response) == cli[index].Out && IsError(response) == (cli[index].Exit != 0),
                    phase + ": " + cases[index].Label + " packaged-server call #" + (at % 2 + 1).ToString(CultureInfo.InvariantCulture) + " answers its request id " + requestIds[at].ToString(CultureInfo.InvariantCulture) + " with text byte-equal to the CLI line, isError = (exit 1) | "
                    + Short(lines[at]) + " | cli " + Short(cli[index].Out));
            }
            Check(TreeDigest(skills) == digest && File.ReadAllBytes(lockFile).AsSpan().SequenceEqual(lockBytes), phase + ": the skills tree and the lock are unchanged");
        }

        Phase("success", lockPath, [line => line == listLine, line => line == ResolveLine, line => line == ResolveLine]);

        File.WriteAllText(sidecar, Sidecar("edited after pinning"), new UTF8Encoding(false));
        Phase("sidecar drift", lockPath, [line => line == listLine, line => line == ResolveLine, line => line == DriftLine]);

        File.WriteAllText(sidecar, "{ \"jurisdiction_version\": 1, ", new UTF8Encoding(false));
        var repinned = Path.Combine(work, "twice-read-mcp", "p530m.repinned.skills.lock.json");
        File.WriteAllBytes(repinned, SkillLockFile.Serialize(SkillLocking.Pin(skills, new[] { Pack })));
        Phase("sidecar json_invalid", repinned, [line => line == JsonInvalidLine, line => line == JsonInvalidLine, line => line == JsonInvalidLine]);

        // P5-32: the selection arguments and allow_stub under lock_path over a second generated package.
        Selection(work, dotnet, cliDll, mcpDll, call, check);

        // P5-34: jurisdiction_ambiguous, jurisdiction_conflict (as -32602) and a drifted lock under lock_path.
        Ambiguity(root, work, dotnet, cliDll, mcpDll, call, check);
    }

    // P5-32: jurisdiction_resolve with the selection arguments (country, municipality) and allow_stub under lock_path, over
    // a generated package (copied CLI and MCP) whose skills hold a real code pack xx.p532m.pack
    // (Fixture Country / Fixture Town) and a stub code pack xx.p532t.pack (Fixture Country / Stub Village), both pinned in
    // an outside lock. Every case runs the packaged CLI once for its line, then the tool twice on the harness's in-process
    // server (base-directory override, restored) and twice on one real packaged mcp/Bim.Mcp.dll process; each text is
    // byte-equal to the CLI line and to the literal pin, isError = (CLI exit 1). Then the stub sidecar is truncated and
    // both packs pinned again: the selection and allow_stub calls are json_invalid whose detail is "$: " followed by the
    // documented System.Text.Json message.
    // P5-50: this header names that concatenation in words, with no literal plus (checked like the P5-48 headers).
    static void Selection(string work, string dotnet, string cliDll, string mcpDll, Func<string, JsonObject> call, Action<bool, string> check)
    {
        void Check(bool condition, string name) => check(condition, "P5-32 selection twice-read: " + name);
        static string Short(string text) => text.Length > 700 ? text[..700] + "..." : text;
        const string RealPack = "xx.p532m.pack";
        const string RealCode = "xx.p532m";
        const string StubPack = "xx.p532t.pack";
        const string StubCode = "xx.p532t";
        const string Truncated = "{ \"jurisdiction_version\": 1, ";
        var package = Path.Combine(work, "twice-read-mcp-p532", "pkg");
        var packageCli = Path.Combine(package, "cli");
        var packageMcp = Path.Combine(package, "mcp");
        CopyDirectory(Path.GetDirectoryName(cliDll)!, packageCli);
        CopyDirectory(Path.GetDirectoryName(mcpDll)!, packageMcp);
        File.WriteAllText(Path.Combine(package, "VERSION"), "0.0.0-test\n");
        File.WriteAllText(Path.Combine(package, "manifest.json"), "{}\n");
        var skills = Path.Combine(package, "skills");
        foreach (var (packId, code, municipality, stub) in new[] { (RealPack, RealCode, "Fixture Town", false), (StubPack, StubCode, "Stub Village", true) })
        {
            Directory.CreateDirectory(Path.Combine(skills, packId));
            File.WriteAllText(Path.Combine(skills, packId, "skill.json"),
                "{\"manifest_version\":1,\"id\":\"" + packId + "\",\"version\":\"1.2.3\",\"kind\":\"code\",\"description\":\"fictitious test fixture\",\"priority\":10,\"rules\":[]}\n", new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(skills, packId, "jurisdiction.json"),
                "{\"jurisdiction_version\":1,\"code\":\"" + code + "\",\"pack\":\"" + packId + "\",\"country_names\":[\"Fixture Country\"],\"municipality_names\":[\"" + municipality + "\"],\"stub\":" + (stub ? "true" : "false") + ",\"note\":\"fictitious test fixture\"}\n", new UTF8Encoding(false));
        }
        var lockPath = Path.Combine(work, "twice-read-mcp-p532", "p532m.skills.lock.json");
        File.WriteAllBytes(lockPath, SkillLockFile.Serialize(SkillLocking.Pin(skills, new[] { RealPack, StubPack })));
        var packageCliDll = Path.Combine(packageCli, "Bim.Cli.dll");
        var packageMcpDll = Path.Combine(packageMcp, "Bim.Mcp.dll");
        var packageBase = packageCli + Path.DirectorySeparatorChar;

        (int Exit, string Out) Cli(string[] arguments)
        {
            var start = new ProcessStartInfo(dotnet) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = new UTF8Encoding(false) };
            start.ArgumentList.Add(packageCliDll);
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("CLI process did not start: " + dotnet);
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(120000)) { process.Kill(true); return (-1, "<timed out>"); }
            process.WaitForExit();
            // P5-34: the packaged CLI writes nothing on stderr for any line these sections compare.
            Check(stderr.Result.Length == 0, "the packaged CLI " + string.Join(" ", arguments) + " writes nothing on stderr | " + Short(stderr.Result));
            var text = stdout.Result;
            if (text.EndsWith('\n')) text = text[..^1];
            if (text.EndsWith('\r')) text = text[..^1];
            return (process.ExitCode, text);
        }
        string McpProcess(string stdin)
        {
            var start = new ProcessStartInfo(dotnet)
            {
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
                StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false),
            };
            start.ArgumentList.Add(packageMcpDll);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("MCP process did not start: " + dotnet);
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            try { process.StandardInput.Write(stdin); process.StandardInput.Close(); } catch (IOException) { }
            if (!process.WaitForExit(120000)) { process.Kill(true); throw new InvalidOperationException("packaged MCP server timed out"); }
            process.WaitForExit();
            // P5-36: the packaged server writes nothing on stderr for any exchange these sections compare.
            Check(stderr.Result.Length == 0, "the packaged MCP server writes nothing on stderr | " + Short(stderr.Result));
            return stdout.Result;
        }
        var id = 3500;
        string Line(JsonObject arguments) => new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = ++id, ["method"] = "tools/call",
            ["params"] = new JsonObject { ["name"] = "jurisdiction_resolve", ["arguments"] = arguments },
        }.ToJsonString();
        static bool IsResult(JsonObject response) => response["result"] is JsonObject result && result["content"] is JsonArray && !response.ContainsKey("error");
        static string Text(JsonObject response) => response["result"]!["content"]![0]!["text"]!.GetValue<string>();
        static bool IsError(JsonObject response) => response["result"]!["isError"]!.GetValue<bool>();
        JsonObject InProcess(string line, bool overridden)
        {
            var previous = AppContext.GetData("APP_CONTEXT_BASE_DIRECTORY");
            try
            {
                if (overridden) AppContext.SetData("APP_CONTEXT_BASE_DIRECTORY", packageBase);
                return call(line);
            }
            finally { if (overridden) AppContext.SetData("APP_CONTEXT_BASE_DIRECTORY", previous); }
        }
        var originalBase = AppContext.BaseDirectory;
        Check(Bim.Cli.SkillPackLookup.PackageRoot(packageMcp) == Path.GetFullPath(package), "the generated package is a package root from mcp/");
        {
            var plain = InProcess(Line(new JsonObject { ["country"] = "Fixture Country", ["municipality"] = "Fixture Town", ["lock_path"] = lockPath }), overridden: false);
            Check(IsResult(plain) && IsError(plain) && Text(plain).StartsWith("{\"status\":\"failed\",\"code\":\"" + JurisdictionCodes.SkillLockMissing + "\",\"subject\":\"xx.p532", StringComparison.Ordinal),
                "negative control: without the base-directory override the in-process selection under lock_path is skill_lock_missing (the override is load-bearing) | " + Short(plain.ToJsonString()));
        }

        static string Succeeded(string code, string pack, bool stub) =>
            "{\"status\":\"succeeded\",\"code\":\"" + code + "\",\"pack\":\"" + pack + "\",\"version\":\"1.2.3\",\"stub\":" + (stub ? "true" : "false") + "}";
        // Pinned from red run 44841766427 (the MCP jurisdiction_unknown placeholder reported this line; registered codes in
        // ordinal order). The json_invalid message is the .NET 8 System.Text.Json text first observed in P5-30 run
        // 44731149194.
        const string UnknownLine = "{\"status\":\"failed\",\"code\":\"jurisdiction_unknown\",\"subject\":\"fixture country/nowhere else\",\"detail\":\"no registered jurisdiction matches; registered: xx.p532m, xx.p532t\"}";
        const string StubRefusedLine = "{\"status\":\"failed\",\"code\":\"jurisdiction_stub_refused\",\"subject\":\"xx.p532t\",\"detail\":\"jurisdiction xx.p532t is a stub example pack (xx.p532t.pack), not real law; pass allowStub to use it\"}";
        // P5-34: aliased on purpose, not a missing pin. JurisdictionRegistry.Select refuses a stub after either route has
        // matched it, with the claim's code as subject and no mention of the route, so the by-metadata refusal is the same
        // bytes as the by-code one.
        const string StubRefusedByMetadataLine = StubRefusedLine;
        const string JsonMessage = "Expected start of a property name or value, but instead reached end of data. LineNumber: 0 | BytePositionInLine: 29.";

        void Phase(string phase, (string Label, JsonObject Arguments, string[] CliArguments, string Pinned)[] cases)
        {
            var digest = TreeDigest(skills);
            var cli = cases.Select(c => Cli(["jurisdiction-resolve", .. c.CliArguments])).ToArray();
            for (var index = 0; index < cases.Length; index++)
                Check(cli[index].Out == cases[index].Pinned && cli[index].Exit == (cases[index].Pinned.StartsWith("{\"status\":\"succeeded\"", StringComparison.Ordinal) ? 0 : 1),
                    phase + ": " + cases[index].Label + ": the packaged CLI line is the pinned one | exit " + cli[index].Exit.ToString(CultureInfo.InvariantCulture) + " " + Short(cli[index].Out));
            for (var index = 0; index < cases.Length; index++)
                for (var turn = 1; turn <= 2; turn++)
                {
                    var response = InProcess(Line(cases[index].Arguments.DeepClone().AsObject()), true);
                    Check(IsResult(response) && Text(response) == cli[index].Out && Text(response) == cases[index].Pinned && IsError(response) == (cli[index].Exit != 0),
                        phase + ": " + cases[index].Label + " in-process call #" + turn.ToString(CultureInfo.InvariantCulture) + " text byte-equal to the CLI line and the pin, isError = (exit 1) | " + Short(response.ToJsonString()));
                }
            Check(AppContext.BaseDirectory == originalBase, phase + ": AppContext.BaseDirectory is restored after the in-process calls");
            var stdin = new StringBuilder();
            var requestIds = new List<int>();
            foreach (var c in cases) for (var turn = 0; turn < 2; turn++) { stdin.Append(Line(c.Arguments.DeepClone().AsObject())).Append('\n'); requestIds.Add(id); }
            var lines = McpProcess(stdin.ToString()).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();
            Check(lines.Length == cases.Length * 2, phase + ": the packaged Bim.Mcp.dll answers " + (cases.Length * 2).ToString(CultureInfo.InvariantCulture) + " lines | " + Short(string.Join(" / ", lines)));
            for (var at = 0; at < lines.Length && at < cases.Length * 2; at++)
            {
                var index = at / 2;
                var response = JsonNode.Parse(lines[at])!.AsObject();
                Check(response["id"] is JsonValue responseId && responseId.TryGetValue<int>(out var answered) && answered == requestIds[at]
                    && IsResult(response) && Text(response) == cli[index].Out && Text(response) == cases[index].Pinned && IsError(response) == (cli[index].Exit != 0),
                    phase + ": " + cases[index].Label + " packaged-server call #" + (at % 2 + 1).ToString(CultureInfo.InvariantCulture) + " answers its request id with text byte-equal to the CLI line and the pin | " + Short(lines[at]));
            }
            Check(TreeDigest(skills) == digest, phase + ": the skills tree is unchanged");
        }
        JsonObject Args(string lockFile, params (string Name, JsonNode Value)[] values)
        {
            var arguments = new JsonObject();
            foreach (var (name, value) in values) arguments[name] = value;
            arguments["lock_path"] = lockFile;
            return arguments;
        }

        Phase("valid", new (string, JsonObject, string[], string)[]
        {
            ("selection success", Args(lockPath, ("country", "Fixture Country"), ("municipality", "Fixture Town")), ["--country", "Fixture Country", "--municipality", "Fixture Town", "--lock", lockPath], Succeeded(RealCode, RealPack, false)),
            ("selection refusal", Args(lockPath, ("country", "Fixture Country"), ("municipality", "Nowhere Else")), ["--country", "Fixture Country", "--municipality", "Nowhere Else", "--lock", lockPath], UnknownLine),
            ("allow_stub success", Args(lockPath, ("code", StubCode), ("allow_stub", true)), ["--code", StubCode, "--allow-stub", "--lock", lockPath], Succeeded(StubCode, StubPack, true)),
            ("allow_stub success by selection", Args(lockPath, ("country", "Fixture Country"), ("municipality", "Stub Village"), ("allow_stub", true)), ["--country", "Fixture Country", "--municipality", "Stub Village", "--allow-stub", "--lock", lockPath], Succeeded(StubCode, StubPack, true)),
            ("allow_stub refusal (absent)", Args(lockPath, ("code", StubCode)), ["--code", StubCode, "--lock", lockPath], StubRefusedLine),
            ("allow_stub refusal (false)", Args(lockPath, ("code", StubCode), ("allow_stub", false)), ["--code", StubCode, "--lock", lockPath], StubRefusedLine),
            ("allow_stub refusal by selection", Args(lockPath, ("country", "Fixture Country"), ("municipality", "Stub Village")), ["--country", "Fixture Country", "--municipality", "Stub Village", "--lock", lockPath], StubRefusedByMetadataLine),
        });

        File.WriteAllText(Path.Combine(skills, StubPack, "jurisdiction.json"), Truncated, new UTF8Encoding(false));
        var repinned = Path.Combine(work, "twice-read-mcp-p532", "p532m.repinned.skills.lock.json");
        File.WriteAllBytes(repinned, SkillLockFile.Serialize(SkillLocking.Pin(skills, new[] { RealPack, StubPack })));
        var runtime = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription;
        string observed;
        try { using var parsed = JsonDocument.Parse(Truncated); observed = "<parsed>"; }
        catch (JsonException error) { observed = error.Message; }
        Check(runtime.StartsWith(".NET 8.", StringComparison.Ordinal) && observed == JsonMessage,
            "json_invalid: System.Text.Json reports the documented message for the truncated sidecar on " + runtime + " | " + JsonSerializer.Serialize(observed));
        var jsonInvalidLine = "{\"status\":\"failed\",\"code\":\"" + JurisdictionCodes.JsonInvalid + "\",\"subject\":\"" + StubPack + "/jurisdiction.json\",\"detail\":" + JsonSerializer.Serialize("$: " + JsonMessage) + "}";
        Phase("json_invalid", new (string, JsonObject, string[], string)[]
        {
            ("selection", Args(repinned, ("country", "Fixture Country"), ("municipality", "Fixture Town")), ["--country", "Fixture Country", "--municipality", "Fixture Town", "--lock", repinned], jsonInvalidLine),
            ("allow_stub", Args(repinned, ("code", StubCode), ("allow_stub", true)), ["--code", StubCode, "--allow-stub", "--lock", repinned], jsonInvalidLine),
        });
    }

    // P5-34: jurisdiction_resolve under lock_path over a generated package (copied CLI and MCP) whose skills hold
    // xx.p534ma.pack and xx.p534mb.pack (distinct codes, both Fixture Country / Fixture Town: alias_overlap) and
    // xx.p534md.one and xx.p534md.two (both claiming code xx.p534md, Twin Town: claim_duplicate), all pinned in an outside
    // lock. Every case runs the packaged CLI once for its line (exit and empty stderr checked), then the tool twice on the
    // harness's in-process server (base-directory override, restored) and twice on one real packaged mcp/Bim.Mcp.dll
    // process. Result cases: the text is byte-equal to the CLI line and the literal pin, isError = (exit 1):
    // jurisdiction_ambiguous by metadata (overlap), by code and by metadata (duplicate), the code route success on an
    // overlapping pack. jurisdiction_conflict is not reachable: code with a mismatched country (or a matching country and a
    // mismatched municipality) is the verb's usage refusal, so the tool answers JSON-RPC -32602 with
    // JurisdictionResolveTool.UsageMessage (no result) and the CLI prints the jurisdiction_resolve_usage line, exit 1.
    // Then xx.p534ma.pack's sidecar note is edited after pinning: a metadata and a code selection are the literal
    // skill_lock_drift line on xx.p534ma.pack. P5-36: the packaged server's stderr is empty; drift refuses before
    // selection (controls: --code xx.p534mb succeeds and an unclaimed code is jurisdiction_unknown on the valid lock, both
    // are the drift line over the drifted lock); with xx.p534mb.pack drifted too the text is xx.p534ma.pack's line with the
    // literal further-issues suffix (a plus sign, then "1 more lock issue(s)") (packaged CLI, in-process and packaged
    // MCP, twice each); the fixture
    // builders duplicate tests/cli/SkillListTests.cs section 16 on purpose and are pinned as the same text. P5-38: the
    // pin compares whole builder bodies within the two sections (mutant self-test: a builder grown by a line fails it);
    // an invalid code (xx.p538.bad: jurisdiction_invalid on the valid lock) is the drift line over the drifted lock (drift
    // before validation); the escaped plus sign is pinned as the current encoder behaviour (text \u002B, raw server line
    // \\u002B); the provenance paragraph's words are pinned literally across its reflow. P5-40: Section() brace-matches
    // the method on comment- and literal-blanked code (reformat self-test, the P5-38 line scan as mutant); the grown-builder
    // mutant also runs on this file's builders; the depth check carries its own stand-in (independent of section 14); the
    // escaped plus sign is also checked on the code-route request; a provenance addendum names the P5-38 runs. P5-42: Span
    // masks with the shared DeadlineSourceScan.CodeMask (no lexer of its own; raw-string edge self-test: a comment in a
    // raw-string hole, a longer quote run); the RawChild comment and the contract's P5-40 sentence are checked here.
    // P5-44: section 16's RawChild timeout buffer is read through Drain (early-return mutant there) and its P5-38 encoder
    // comment names the plus sign without the character (checked here); the no-own-lexer rule also flags code walking
    // quote runs (QuoteRunWalks: renamed plants caught, comment and string copies not counted). P5-46: this file's P5-38
    // encoder comment names the sign the same way; the QuoteRunWalks comment lists its four spellings and a '\x22' plant
    // is caught; QuoteRunWalks also reads tests/cli/SkillListTests.cs, whose quote-run walks all lie in its StripComments;
    // section 16's PipeProbe gates its second chunk on the drain's state (no sleep) and the zero-timeout outcome is the
    // name of a passing check (pinned on the source here). P5-48: this header and the P5-36 two-drift comment name the
    // plus sign without the character; the PipeProbe watch waits in bounded Join steps with a settle window (residual
    // risk stated there); the zero-timeout verdict has a stable name and its killed branch checks the child is gone and
    // its stderr bounded; the CliWalks Walks.Length > 0 coupling to StripComments is stated (pinned on the sources here).
    static void Ambiguity(string root, string work, string dotnet, string cliDll, string mcpDll, Func<string, JsonObject> call, Action<bool, string> check)
    {
        void Check(bool condition, string name) => check(condition, "P5-34 ambiguity twice-read: " + name);
        static string Short(string text) => text.Length > 700 ? text[..700] + "..." : text;
        const string PackA = "xx.p534ma.pack";
        const string CodeA = "xx.p534ma";
        const string PackB = "xx.p534mb.pack";
        const string CodeB = "xx.p534mb";
        const string DuplicateOne = "xx.p534md.one";
        const string DuplicateTwo = "xx.p534md.two";
        const string DuplicateCode = "xx.p534md";
        var package = Path.Combine(work, "twice-read-mcp-p534", "pkg");
        var packageCli = Path.Combine(package, "cli");
        var packageMcp = Path.Combine(package, "mcp");
        CopyDirectory(Path.GetDirectoryName(cliDll)!, packageCli);
        CopyDirectory(Path.GetDirectoryName(mcpDll)!, packageMcp);
        File.WriteAllText(Path.Combine(package, "VERSION"), "0.0.0-test\n");
        File.WriteAllText(Path.Combine(package, "manifest.json"), "{}\n");
        var skills = Path.Combine(package, "skills");
        // P5-36: these builders duplicate tests/cli/SkillListTests.cs section 16 on purpose (separate test executables with
        // no common fixture source; this copy uses its own pack ids); the check below pins both texts as present there.
        static string Manifest(string id) =>
            "{\"manifest_version\":1,\"id\":\"" + id + "\",\"version\":\"1.2.3\",\"kind\":\"code\",\"description\":\"fictitious test fixture\",\"priority\":10,\"rules\":[]}\n";
        static string Sidecar(string code, string pack, string municipality, string note) =>
            "{\"jurisdiction_version\":1,\"code\":\"" + code + "\",\"pack\":\"" + pack + "\",\"country_names\":[\"Fixture Country\"],\"municipality_names\":[\"" + municipality + "\"],\"stub\":false,\"note\":\"" + note + "\"}\n";
        {
            // P5-38: the pin compares whole builder bodies: each builder's header line through the line that ends its
            // expression with ';' (lines trimmed, joined by "\n"), read only inside the four-pack section (here Ambiguity,
            // there section 16 AmbiguityTwiceRead, up to the method's closing brace), so a builder grown by a line differs
            // and section 14's identical Manifest cannot stand in for section 16's. ShallowPinned is the P5-36 pin (header +
            // next line anywhere in the file), kept only to prove the grown Manifest mutant below passed it.
            // P5-40: Span finds the method by brace matching: on the source with comments and string and char literals
            // blanked (line breaks kept), the one `static void <method>(` and the '}' closing the first '{' after it;
            // Section is the source lines from the declaration through that closing brace's line (reformat self-test below,
            // with the P5-38 line scan, OldSection, as its mutant). P5-42: the blanking is the shared
            // DeadlineSourceScan.CodeMask (one literal lexer; this file's own P5-40 Blank/Token copy is removed): comments
            // and every literal are spaced out at their positions, the code inside an interpolation hole is kept, and a
            // comment or a longer-quote raw string inside a raw-string hole is read as such (raw-string edge self-test).
            static (int Start, int End) Span(string source, string method)
            {
                var text = source.ReplaceLineEndings("\n");
                var code = DeadlineSourceScan.CodeMask(text);
                var declarations = System.Text.RegularExpressions.Regex.Matches(code, @"\bstatic\s+void\s+" + System.Text.RegularExpressions.Regex.Escape(method) + @"\s*\(",
                    System.Text.RegularExpressions.RegexOptions.CultureInvariant);
                if (declarations.Count != 1) return (-1, -1);
                var open = code.IndexOf('{', declarations[0].Index);
                var depth = 0;
                for (var at = open; open >= 0 && at < code.Length; at++)
                {
                    if (code[at] == '{') depth++;
                    else if (code[at] == '}' && --depth == 0)
                        return (text.Take(declarations[0].Index).Count(c => c == '\n'), text.Take(at).Count(c => c == '\n'));
                }
                return (-1, -1);
            }
            static string[] Section(string source, string method)
            {
                var lines = source.ReplaceLineEndings("\n").Split('\n');
                var (start, end) = Span(source, method);
                return start < 0 ? Array.Empty<string>() : lines[start..(end + 1)];
            }
            // The P5-38 Section: from the declaration line to the first later line that is exactly "    }" (excluded).
            static string[] OldSection(string source, string method)
            {
                var lines = source.ReplaceLineEndings("\n").Split('\n');
                var start = Array.FindIndex(lines, line => line.Trim().StartsWith("static void " + method + "(", StringComparison.Ordinal));
                var end = start < 0 ? -1 : Array.FindIndex(lines, start + 1, line => line.TrimEnd() == "    }");
                return start < 0 || end < 0 ? Array.Empty<string>() : lines[start..end];
            }
            static bool IsHeader(string line) =>
                line.Trim() is "static string Manifest(string id) =>" or "static string Sidecar(string code, string pack, string municipality, string note) =>";
            static string[] Builders(string source, string method)
            {
                var lines = Section(source, method);
                var found = new List<string>();
                for (var at = 0; at < lines.Length; at++)
                {
                    if (!IsHeader(lines[at])) continue;
                    var body = new List<string> { lines[at].Trim() };
                    var next = at + 1;
                    while (next < lines.Length && !body[^1].EndsWith(';')) body.Add(lines[next++].Trim());
                    found.Add(string.Join("\n", body) + (body[^1].EndsWith(';') ? "" : "\n<unterminated>"));
                }
                return found.ToArray();
            }
            // The P5-36 pin: header + next line anywhere in each file, here's two contained in there's.
            static bool ShallowPinned(string mcpSource, string cliSource)
            {
                static string[] Shallow(string source)
                {
                    var lines = source.ReplaceLineEndings("\n").Split('\n');
                    return Enumerable.Range(0, Math.Max(0, lines.Length - 1)).Where(at => IsHeader(lines[at])).Select(at => lines[at].Trim() + " " + lines[at + 1].Trim()).ToArray();
                }
                var here = Shallow(mcpSource);
                var there = Shallow(cliSource);
                return here.Length == 2 && here.All(there.Contains);
            }
            var hereSource = File.ReadAllText(Path.Combine(root, "tests", "mcp", "TwiceReadToolTests.cs"));
            var thereSource = File.ReadAllText(Path.Combine(root, "tests", "cli", "SkillListTests.cs"));
            static bool Pinned(string mcpSource, string cliSource)
            {
                var here = Builders(mcpSource, "Ambiguity");
                return here.Length == 2 && here.SequenceEqual(Builders(cliSource, "AmbiguityTwiceRead"));
            }
            Check(Pinned(hereSource, thereSource),
                "P5-36/P5-38: the four-pack fixture's Manifest and Sidecar builders are the same whole bodies as in tests/cli/SkillListTests.cs section 16 (duplicated on purpose) | "
                + Short(string.Join(" / ", Builders(hereSource, "Ambiguity"))) + " | there " + Short(string.Join(" / ", Builders(thereSource, "AmbiguityTwiceRead"))));
            // P5-40 reformat self-test, both files: Section spans the method from its declaration through its closing brace
            // and gives the same lines as the P5-38 scan (plus the closing brace) on the sources as they are; on three
            // reformatted copies of the method (dedented by four spaces, so an inner block closes at "    }"; the opening
            // brace moved onto the declaration line and the method indented four more; a comment, char literals, an
            // interpolated string and a verbatim string whose own line is "    }" inserted after the opening brace) it gives
            // exactly the reformatted method and the same builders, while the P5-38 scan (OldSection) does not.
            static string[] Dedented(string[] body) => body.Select(line => line.StartsWith("    ", StringComparison.Ordinal) ? line[4..] : line).ToArray();
            static string[] BraceOnDeclaration(string[] body) =>
                new[] { "    " + body[0].TrimEnd() + " {" }.Concat(body.Skip(2).Select(line => line.Length == 0 ? line : "    " + line)).ToArray();
            static string[] Inserted(string[] body) => body.Take(2).Concat(new[]
            {
                "        // P5-40 reformat probe: } } {",
                "        /* } */ _ = '}' + \"}\" + $\"{{\" + $\"{('}')}\" + '\\'' + @\"",
                "    }",
                "\";",
            }).Concat(body.Skip(2)).ToArray();
            foreach (var (file, source, method) in new[] { ("tests/mcp/TwiceReadToolTests.cs", hereSource, "Ambiguity"), ("tests/cli/SkillListTests.cs", thereSource, "AmbiguityTwiceRead") })
            {
                var lines = source.ReplaceLineEndings("\n").Split('\n');
                var (start, end) = Span(source, method);
                var section = Section(source, method);
                Check(start >= 0 && end > start && lines[start].Trim().StartsWith("static void " + method + "(", StringComparison.Ordinal) && lines[end].Trim() == "}"
                    && lines[start + 1].Trim() == "{" && section.Length == end - start + 1 && section[..^1].SequenceEqual(OldSection(source, method)) && Builders(source, method).Length == 2,
                    "P5-40: Section(" + method + ") in " + file + " spans the declaration through its closing brace, the P5-38 scan's lines plus that brace | lines "
                    + start.ToString(CultureInfo.InvariantCulture) + ".." + end.ToString(CultureInfo.InvariantCulture) + " old " + OldSection(source, method).Length.ToString(CultureInfo.InvariantCulture));
                if (start < 0 || end <= start) continue;
                var body = lines[start..(end + 1)];
                foreach (var (name, reformatted) in new[] { ("dedented by four spaces", Dedented(body)), ("brace on the declaration line, indented four more", BraceOnDeclaration(body)), ("comment, literals and a verbatim \"    }\" line inserted", Inserted(body)) })
                {
                    var variant = string.Join("\n", lines[..start].Concat(reformatted).Concat(lines[(end + 1)..]));
                    var found = Section(variant, method);
                    Check(found.SequenceEqual(reformatted) && Builders(variant, method).SequenceEqual(Builders(source, method)) && !OldSection(variant, method).SequenceEqual(reformatted[..^1]),
                        "P5-40 reformat self-test: " + file + " with " + method + " " + name + ": Section finds exactly the reformatted method by brace matching and the same builders, the P5-38 line scan does not | found "
                        + found.Length.ToString(CultureInfo.InvariantCulture) + " of " + reformatted.Length.ToString(CultureInfo.InvariantCulture) + " lines, last " + (found.Length > 0 ? found[^1].Trim() : "<none>")
                        + ", old " + OldSection(variant, method).Length.ToString(CultureInfo.InvariantCulture));
                }
            }
            // P5-42 raw-string edge self-test, both files: two more copies of the method with one line inserted after its
            // opening brace: a comment inside a raw-string interpolation hole (the comment holds a three-quote run and a
            // '}'), and raw strings with a longer quote run (four quotes holding a three-quote run and braces, alone and as
            // the hole of a three-quote interpolated raw string). Section finds exactly that method and the same builders.
            foreach (var (file, source, method) in new[] { ("tests/mcp/TwiceReadToolTests.cs", hereSource, "Ambiguity"), ("tests/cli/SkillListTests.cs", thereSource, "AmbiguityTwiceRead") })
            {
                var lines = source.ReplaceLineEndings("\n").Split('\n');
                var (start, end) = Span(source, method);
                if (start < 0 || end <= start) { Check(false, "P5-42 raw-string edge self-test: Section(" + method + ") in " + file + " is found"); continue; }
                var body = lines[start..(end + 1)];
                foreach (var (name, inserted) in new[]
                {
                    ("a comment inside a raw-string hole", "        _ = $\"\"\"{0 /* \"\"\" } */}\"\"\";"),
                    ("raw strings with a longer quote run", "        _ = \"\"\"\" } \"\"\" { \"\"\"\" + $\"\"\"{\"\"\"\" } \"\"\"\"}\"\"\";"),
                })
                {
                    var reformatted = body.Take(2).Append(inserted).Concat(body.Skip(2)).ToArray();
                    var variant = string.Join("\n", lines[..start].Concat(reformatted).Concat(lines[(end + 1)..]));
                    var found = Section(variant, method);
                    Check(found.SequenceEqual(reformatted) && Builders(variant, method).SequenceEqual(Builders(source, method)),
                        "P5-42 raw-string edge self-test: " + file + " with " + method + " and " + name + ": Section finds exactly that method and the same builders | found "
                        + found.Length.ToString(CultureInfo.InvariantCulture) + " of " + reformatted.Length.ToString(CultureInfo.InvariantCulture) + " lines, last " + (found.Length > 0 ? found[^1].Trim() : "<none>"));
                }
            }
            // P5-42: one literal lexer: Span masks the source with the shared DeadlineSourceScan.CodeMask (tests/cli/
            // DeadlineSourceScan.cs, linked here) and this file declares no lexer of its own (read on its own CodeMask, so
            // the names in this check's literals do not count).
            {
                var mask = DeadlineSourceScan.CodeMask(hereSource.ReplaceLineEndings("\n"));
                var span = DeadlineSourceScan.MemberBody(hereSource.ReplaceLineEndings("\n"), "static (int Start, int End) Span(string source, string method)", raw: true) ?? "";
                Check(span.Contains("DeadlineSourceScan.CodeMask(", StringComparison.Ordinal) && !span.Contains("Blank(", StringComparison.Ordinal)
                    && !System.Text.RegularExpressions.Regex.IsMatch(mask, @"\bstatic\s+(string\s+Blank|int\s+Token)\s*\("),
                    "P5-42: Span masks with DeadlineSourceScan.CodeMask and this file declares no Blank or Token lexer | Span " + Short(span));
            }
            // P5-42: the comment above tests/cli/SkillListTests.cs section 16's RawChild names the six escaped bytes without
            // a literal plus character.
            {
                var lines = thereSource.ReplaceLineEndings("\n").Split('\n');
                var at = Array.FindIndex(lines, line => line.TrimStart().StartsWith("(int Exit", StringComparison.Ordinal) && line.Contains(" RawChild(", StringComparison.Ordinal));
                var first = at;
                while (first > 0 && lines[first - 1].TrimStart().StartsWith("//", StringComparison.Ordinal)) first--;
                var comment = at < 0 ? "" : string.Join("\n", lines[first..at]);
                Check(comment.Length > 0 && comment.Contains("u002B", StringComparison.Ordinal) && !comment.Contains('+'),
                    "P5-42: the RawChild comment in tests/cli/SkillListTests.cs names the escaped bytes with no literal plus | " + Short(comment));
            }
            // P5-42: the contract's P5-38 paragraph carries a P5-40 sentence naming the P5-40 red and green runs.
            {
                var contract = File.ReadAllText(Path.Combine(root, "docs", "contracts", "module-contracts.md")).ReplaceLineEndings("\n").Split('\n');
                var heading = Array.FindIndex(contract, line => line == "## jurisdiction-resolve drift before validation and the escaped '+' in refusal details (P5-38)");
                var next = heading < 0 ? -1 : Array.FindIndex(contract, heading + 1, line => line.StartsWith("## ", StringComparison.Ordinal));
                var section = heading < 0 ? "" : string.Join("\n", contract[heading..(next < 0 ? contract.Length : next)]);
                Check(section.Contains("P5-40: ", StringComparison.Ordinal) && section.Contains("45619198150", StringComparison.Ordinal) && section.Contains("45621488770", StringComparison.Ordinal),
                    "P5-42: docs/contracts/module-contracts.md P5-38 section has a P5-40 sentence with runs 45619198150 and 45621488770 | " + Short(section));
            }
            // P5-44: the no-own-lexer check catches a renamed copy. OwnLexer is the rule: a declaration named like the
            // removed P5-40 lexer (static string Blank / static int Token, read on CodeMask) or (P5-44) any code that
            // walks quote runs, i.e. a char literal of the double quote in code, in one of four spellings: '"', '\"',
            // '\x22' or '\u0022'. Literals and comments are read through CommentsBlanked and CodeMask, so a quote char
            // inside a string or a comment (as in the planted lines below) does not count. LIMIT (stated): a lexer that
            // compares against the quote by another spelling ((char)34, a string such as "\"" or its [0]) is not caught.
            // Self-test: this file as it is has no own lexer; four planted copies of a quote-run walk under a new name
            // (Scan), one per spelling (P5-46 adds '\x22'), are caught, where the P5-42 name rule alone misses them; the
            // same walk inside a comment or a string literal is not. REACH (P5-46): this file, and tests/cli/
            // SkillListTests.cs, whose quote-run walks must all lie inside its own StripComments (checked below).
            static string[] QuoteRunWalks(string source)
            {
                var text = source.ReplaceLineEndings("\n");
                var mask = DeadlineSourceScan.CodeMask(text);
                var kept = DeadlineSourceScan.CommentsBlanked(text);
                var found = new List<string>();
                foreach (var quote in new[] { "'\"'", "'\\\"'", "'\\x22'", "'\\u0022'" })
                {
                    for (var at = kept.IndexOf(quote, StringComparison.Ordinal); at >= 0; at = kept.IndexOf(quote, at + 1, StringComparison.Ordinal))
                    {
                        if (!mask.Substring(at, quote.Length).All(c => c == ' ')) continue;
                        var before = at - 1;
                        while (before >= 0 && char.IsWhiteSpace(kept[before])) before--;
                        if (before >= 0 && mask[before] != kept[before]) continue;
                        found.Add("line " + (text[..at].Count(c => c == '\n') + 1).ToString(CultureInfo.InvariantCulture) + " " + quote);
                    }
                }
                return found.ToArray();
            }
            static bool NamedLexer(string source) =>
                System.Text.RegularExpressions.Regex.IsMatch(DeadlineSourceScan.CodeMask(source.ReplaceLineEndings("\n")), @"\bstatic\s+(string\s+Blank|int\s+Token)\s*\(");
            static bool OwnLexer(string source) => NamedLexer(source) || QuoteRunWalks(source).Length > 0;
            {
                var lines = hereSource.ReplaceLineEndings("\n").Split('\n');
                var classAt = Array.FindIndex(lines, line => line == "internal static class TwiceReadToolTests");
                string Planted(params string[] inserted) =>
                    classAt < 0 ? "" : string.Join("\n", lines[..(classAt + 2)].Concat(inserted).Concat(lines[(classAt + 2)..]));
                string[] Walk(string quote) => new[]
                {
                    "    static int Scan(string text, int index)",
                    "    {",
                    "        var quotes = 0;",
                    "        while (index + quotes < text.Length && text[index + quotes] == " + quote + ") quotes++;",
                    "        return index + quotes;",
                    "    }",
                };
                Check(classAt >= 0 && !OwnLexer(hereSource) && QuoteRunWalks(hereSource).Length == 0,
                    "P5-44: tests/mcp/TwiceReadToolTests.cs as it is has no own lexer (no Blank or Token declaration, no code walking quote runs) | " + string.Join(", ", QuoteRunWalks(hereSource)));
                foreach (var quote in new[] { "'\"'", "'\\\"'", "'\\x22'", "'\\u0022'" })
                {
                    var planted = Planted(Walk(quote));
                    Check(planted.Length > 0 && OwnLexer(planted) && !NamedLexer(planted),
                        "P5-44: a planted renamed lexer copy (static int Scan walking a quote run with " + quote + ") is caught by the no-own-lexer rule, which the P5-42 name rule alone misses");
                }
                foreach (var (name, inserted) in new[]
                {
                    ("a comment", "    // while (text[index + quotes] == '\"') quotes++;"),
                    ("a string literal", "    static readonly string Note = \"while (text[index + quotes] == '\\\"') quotes++;\";"),
                })
                {
                    var planted = Planted(inserted);
                    Check(planted.Length > 0 && !OwnLexer(planted),
                        "P5-44: the same quote-run walk inside " + name + " is not counted as an own lexer");
                }
                // P5-46: QuoteRunWalks' reach extended to tests/cli/SkillListTests.cs. There every quote-run walk lies
                // inside its own StripComments (the comment stripper of its read-violation scans, a second lexer that
                // predates CodeMask; stated, not moved by this task), so no other code in that file walks quote runs; a
                // walk planted anywhere else in that file is caught. First and Last are StripComments' 1-based lines
                // (brace matched on CodeMask), the numbers QuoteRunWalks reports.
                // P5-48: COUPLING (stated, kept): the check below asks Walks.Length > 0, which ties it to StripComments
                // still walking quote runs with a quote char literal. It is kept, not relaxed to >= 0, because it is what
                // proves QuoteRunWalks reads tests/cli/SkillListTests.cs at all (a broken reader or an empty source would
                // otherwise pass vacuously, with no walk outside StripComments); a StripComments rewritten without such a
                // literal reds this check, which must then be updated with it (the Outside rule is the one that matters).
                static (string[] Walks, string[] Outside, int First, int Last) CliWalks(string source)
                {
                    var text = source.ReplaceLineEndings("\n");
                    var mask = DeadlineSourceScan.CodeMask(text);
                    var header = mask.IndexOf("static string StripComments(string text)", StringComparison.Ordinal);
                    var open = header < 0 ? -1 : mask.IndexOf('{', header);
                    var close = -1;
                    for (int at = open, depth = 0; open >= 0 && at < mask.Length; at++)
                    {
                        if (mask[at] == '{') depth++;
                        else if (mask[at] == '}' && --depth == 0) { close = at; break; }
                    }
                    var first = header < 0 ? -1 : text[..header].Count(c => c == '\n') + 1;
                    var last = close < 0 ? -1 : text[..close].Count(c => c == '\n') + 1;
                    var walks = QuoteRunWalks(source);
                    var outside = walks.Where(walk => int.Parse(walk.Split(' ')[1], CultureInfo.InvariantCulture) is var line && (line < first || line > last)).ToArray();
                    return (walks, outside, first, last);
                }
                var cliWalks = CliWalks(thereSource);
                Check(cliWalks.First > 0 && cliWalks.Last > cliWalks.First && cliWalks.Walks.Length > 0 && cliWalks.Outside.Length == 0,
                    "P5-46: QuoteRunWalks reads tests/cli/SkillListTests.cs too: its " + cliWalks.Walks.Length.ToString(CultureInfo.InvariantCulture)
                    + " quote-run walks all lie inside its own StripComments (lines " + cliWalks.First.ToString(CultureInfo.InvariantCulture) + ".."
                    + cliWalks.Last.ToString(CultureInfo.InvariantCulture) + ") | outside: " + string.Join(", ", cliWalks.Outside));
                var cliLines = thereSource.ReplaceLineEndings("\n").Split('\n');
                var cliClassAt = Array.FindIndex(cliLines, line => line == "internal static class SkillListTests");
                var cliPlanted = cliClassAt < 0 ? "" : string.Join("\n", cliLines[..(cliClassAt + 2)].Concat(Walk("'\\x22'")).Concat(cliLines[(cliClassAt + 2)..]));
                var cliPlantedWalks = CliWalks(cliPlanted);
                Check(cliPlanted.Length > 0 && cliPlantedWalks.Outside.Length == 1 && cliPlantedWalks.Walks.Length == cliWalks.Walks.Length + 1,
                    "P5-46: a quote-run walk with '\\x22' planted in tests/cli/SkillListTests.cs outside StripComments is caught | outside: " + string.Join(", ", cliPlantedWalks.Outside));
            }
            // P5-44: tests/cli/SkillListTests.cs section 16's RawChild timeout path reads its buffer through Drain after the
            // copy's wait (not only an Awaited flag): the helper whose early-return mutant the section's pipe self-test
            // reds.
            {
                var cli = thereSource.ReplaceLineEndings("\n");
                var rawChild = DeadlineSourceScan.MemberBody(cli, "RawChild(string[] arguments, int timeoutMilliseconds)", raw: true) ?? "";
                Check(rawChild.Contains("= Drain(stdout, buffer, ", StringComparison.Ordinal)
                    && cli.Contains("P5-44: an early-return Drain mutant", StringComparison.Ordinal)
                    && cli.Contains("P5-44: after RawChild returns from the zero-timeout case", StringComparison.Ordinal),
                    "P5-44: SkillListTests.cs RawChild's timeout path reads its buffer through Drain, section 16 holds the early-return mutant self-test and the zero-timeout buffer check | RawChild " + Short(rawChild));
            }
            // P5-44: the P5-38 comment in tests/cli/SkillListTests.cs section 16 (the encoder note above the two-drift
            // Suffix check) names the plus sign without the character itself.
            {
                var lines = thereSource.ReplaceLineEndings("\n").Split('\n');
                var at = Array.FindIndex(lines, line => line.TrimStart().StartsWith("// P5-38: the escaped", StringComparison.Ordinal));
                var last = at;
                while (at >= 0 && last + 1 < lines.Length && lines[last + 1].TrimStart().StartsWith("//", StringComparison.Ordinal)) last++;
                var comment = at < 0 ? "" : string.Join("\n", lines[at..(last + 1)]);
                Check(comment.Contains("u002B", StringComparison.Ordinal) && comment.Contains("JavaScriptEncoder.Default", StringComparison.Ordinal) && !comment.Contains('+'),
                    "P5-44: the P5-38 encoder comment in tests/cli/SkillListTests.cs section 16 names the plus sign with no literal plus | " + Short(comment));
            }
            // P5-46: this file's P5-38 encoder comment (above the two-drift Suffix check) and the other comments of its
            // block through the end of Ambiguity name the plus sign without the character itself, like section 16's.
            {
                var lines = hereSource.ReplaceLineEndings("\n").Split('\n');
                var at = Array.FindIndex(lines, line => line.TrimStart().StartsWith("// P5-38: the escaped", StringComparison.Ordinal));
                var end = at < 0 ? -1 : Array.FindIndex(lines, at, line => line.StartsWith("    static void CopyDirectory(", StringComparison.Ordinal));
                var comment = at < 0 || end < 0 ? "" : string.Join("\n", lines[at..end].Where(line => line.TrimStart().StartsWith("//", StringComparison.Ordinal)));
                Check(comment.Contains("u002B", StringComparison.Ordinal) && comment.Contains("JavaScriptEncoder.Default", StringComparison.Ordinal)
                    && comment.Contains("P5-46: ", StringComparison.Ordinal) && !comment.Contains('+'),
                    "P5-46: the P5-38 encoder comment in tests/mcp/TwiceReadToolTests.cs (and the later comments of its block) names the plus sign with no literal plus | " + Short(comment));
            }
            // P5-46: the Ambiguity header (the comment above its declaration) carries a P5-44 and a P5-46 sentence.
            {
                var lines = hereSource.ReplaceLineEndings("\n").Split('\n');
                var at = Array.FindIndex(lines, line => line.StartsWith("    static void Ambiguity(", StringComparison.Ordinal));
                var first = at;
                while (first > 0 && lines[first - 1].TrimStart().StartsWith("//", StringComparison.Ordinal)) first--;
                var header = at < 0 ? "" : string.Join("\n", lines[first..at]);
                Check(header.StartsWith("    // P5-34: jurisdiction_resolve under lock_path", StringComparison.Ordinal)
                    && header.Contains("P5-44: ", StringComparison.Ordinal) && header.Contains("P5-46: ", StringComparison.Ordinal),
                    "P5-46: the Ambiguity header in tests/mcp/TwiceReadToolTests.cs carries a P5-44 and a P5-46 sentence | " + Short(header));
            }
            // P5-68: the P5-48 and P5-50 checks report under their own prefixes, declared here for the whole block (the
            // later P5-48 PipeProbe and CliWalks checks included); their messages carry no P5 tag of their own.
            void CheckP548(bool condition, string name) => check(condition, "P5-48 probe follow-ups: " + name);
            void CheckP550(bool condition, string name) => check(condition, "P5-50 probe follow-ups: " + name);
            // P5-48: the Ambiguity header and the P5-36 comment above the two-drift TwoDriftLine pin name the plus sign
            // without the character itself (checked like P5-38: no literal plus); a copy of this file with a plus sign
            // planted in either comment fails the same rule (self-test).
            {
                // P5-52: the one line walk of the four comment-range finders here (HeaderOf, TwoDriftCommentOf, Oracle16Of,
                // SelectionHeaderOf). From the first line `at` matches it returns: above, the comment lines right over that
                // line (the line itself left out); with `until`, that line through the one before the first line `until`
                // matches from it on; otherwise that line and the comment lines right after it. Empty when the line (or
                // the until line) is missing, or when the range has no line. Lines are joined with a newline.
                static string CommentRange(string source, Predicate<string> at, Predicate<string>? until = null, bool above = false)
                {
                    var lines = source.ReplaceLineEndings("\n").Split('\n');
                    var anchor = Array.FindIndex(lines, at);
                    if (anchor < 0) return "";
                    static bool IsComment(string line) => line.TrimStart().StartsWith("//", StringComparison.Ordinal);
                    if (above)
                    {
                        var first = anchor;
                        while (first > 0 && IsComment(lines[first - 1])) first--;
                        return string.Join("\n", lines[first..anchor]);
                    }
                    if (until is not null)
                    {
                        var end = Array.FindIndex(lines, anchor, until);
                        return end < 0 ? "" : string.Join("\n", lines[anchor..end]);
                    }
                    var last = anchor;
                    while (last + 1 < lines.Length && IsComment(lines[last + 1])) last++;
                    return string.Join("\n", lines[anchor..(last + 1)]);
                }
                static string HeaderOf(string source)
                {
                    return CommentRange(source, line => line.StartsWith("    static void Ambiguity(", StringComparison.Ordinal), above: true);
                }
                static string TwoDriftCommentOf(string source)
                {
                    return CommentRange(source, line => line.TrimStart().StartsWith("// P5-36: two drifted packs.", StringComparison.Ordinal));
                }
                static bool NoPlus(string comment) => comment.Length > 0 && !comment.Contains('+');
                var header = HeaderOf(hereSource);
                var twoDrift = TwoDriftCommentOf(hereSource);
                CheckP548(header.Contains("plus sign", StringComparison.Ordinal) && NoPlus(header) && header.Contains("P5-48: ", StringComparison.Ordinal),
                    "the Ambiguity header in tests/mcp/TwiceReadToolTests.cs names the plus sign with no literal plus and carries a P5-48 sentence | " + Short(header));
                CheckP548(NoPlus(twoDrift) && twoDrift.Contains("u002B", StringComparison.Ordinal) && twoDrift.Contains("further-issues suffix", StringComparison.Ordinal),
                    "the P5-36 two-drift comment above TwoDriftLine in tests/mcp/TwiceReadToolTests.cs names the plus sign with no literal plus | " + Short(twoDrift));
                var plantedHeader = hereSource.ReplaceLineEndings("\n").Replace("    // P5-34: jurisdiction_resolve under lock_path", "    // P5-34: jurisdiction_resolve (" + "+" + ") under lock_path", StringComparison.Ordinal);
                var plantedTwoDrift = hereSource.ReplaceLineEndings("\n").Replace("// P5-36: two drifted packs.", "// P5-36: two drifted packs. (" + "+" + ")", StringComparison.Ordinal);
                CheckP548(plantedHeader != hereSource.ReplaceLineEndings("\n") && !NoPlus(HeaderOf(plantedHeader))
                    && plantedTwoDrift != hereSource.ReplaceLineEndings("\n") && !NoPlus(TwoDriftCommentOf(plantedTwoDrift)),
                    "self-test: a plus sign planted in the Ambiguity header or in the P5-36 two-drift comment fails the no-literal-plus rule");
                // P5-50: the same no-literal-plus rule on tests/cli/SkillListTests.cs oracle 16 (its file-header paragraph,
                // from the "//  16. P5-34" line up to the "//  17. P5-35" line), which also gains a P5-48 and a P5-50
                // sentence, and on this file's P5-32 header (the comment lines above Selection); a plus sign planted in
                // either fails the rule (self-test).
                static string Oracle16Of(string source)
                {
                    return CommentRange(source, line => line.StartsWith("//  16. P5-34 ", StringComparison.Ordinal),
                        until: line => line.StartsWith("//  17. P5-35 ", StringComparison.Ordinal));
                }
                static string SelectionHeaderOf(string source)
                {
                    return CommentRange(source, line => line.StartsWith("    static void Selection(", StringComparison.Ordinal), above: true);
                }
                var oracle16 = Oracle16Of(thereSource);
                var selectionHeader = SelectionHeaderOf(hereSource);
                CheckP550(oracle16.Contains("plus sign", StringComparison.Ordinal) && NoPlus(oracle16) && oracle16.Contains("P5-48: ", StringComparison.Ordinal)
                    && oracle16.Contains("P5-50: ", StringComparison.Ordinal) && oracle16.Contains("u002B", StringComparison.Ordinal),
                    "tests/cli/SkillListTests.cs oracle 16 names the plus sign with no literal plus and carries a P5-48 and a P5-50 sentence | " + Short(oracle16));
                CheckP550(NoPlus(selectionHeader) && selectionHeader.StartsWith("    // P5-32: jurisdiction_resolve with the selection arguments", StringComparison.Ordinal)
                    && selectionHeader.Contains("System.Text.Json message", StringComparison.Ordinal),
                    "the P5-32 Selection header in tests/mcp/TwiceReadToolTests.cs has no literal plus | " + Short(selectionHeader));
                var plantedOracle16 = thereSource.ReplaceLineEndings("\n").Replace("//  16. P5-34 ambiguous,", "//  16. P5-34 (" + "+" + ") ambiguous,", StringComparison.Ordinal);
                var plantedSelection = hereSource.ReplaceLineEndings("\n").Replace("    // P5-32: jurisdiction_resolve with the selection arguments", "    // P5-32: jurisdiction_resolve (" + "+" + ") with the selection arguments", StringComparison.Ordinal);
                CheckP550(plantedOracle16 != thereSource.ReplaceLineEndings("\n") && Oracle16Of(plantedOracle16).Length > 0 && !NoPlus(Oracle16Of(plantedOracle16))
                    && plantedSelection != hereSource.ReplaceLineEndings("\n") && SelectionHeaderOf(plantedSelection).Length > 0 && !NoPlus(SelectionHeaderOf(plantedSelection)),
                    "self-test: a plus sign planted in tests/cli/SkillListTests.cs oracle 16 or in the P5-32 Selection header fails the no-literal-plus rule");
            }
            // P5-50: section 16's zero-timeout stderr bound is a named constant with its reason; ChildGone takes its exit
            // reader as an argument so its exception mapping (a Win32Exception read as not gone) is self-tested with planted
            // readers there; the PipeProbe sightings (and the zero-timeout outcome and stderr size) are printed as one
            // notice line on each OS; the PipeProbe comment notes the flake history since P5-48 with run ids.
            {
                var cli = thereSource.ReplaceLineEndings("\n");
                var lines = cli.Split('\n');
                var boundAt = Array.FindIndex(lines, line => line.Trim() == "const int StderrBoundChars = 4096;");
                var reasonFirst = boundAt;
                while (reasonFirst > 0 && lines[reasonFirst - 1].TrimStart().StartsWith("//", StringComparison.Ordinal)) reasonFirst--;
                var reason = boundAt < 0 ? "" : string.Join("\n", lines[reasonFirst..boundAt]);
                CheckP550(boundAt >= 0 && reason.Contains("StderrBoundChars", StringComparison.Ordinal) && reason.Contains("REASON (stated, P5-50)", StringComparison.Ordinal)
                    && cli.Contains("killed.ErrChars <= StderrBoundChars", StringComparison.Ordinal) && !cli.Contains("ErrChars <= 4096", StringComparison.Ordinal),
                    "SkillListTests.cs section 16's zero-timeout stderr bound is the named constant StderrBoundChars (4096) with its stated reason, used by the check | " + Short(reason));
                var childGone = DeadlineSourceScan.MemberBody(cli, "ChildGone(int pid, Func<int, bool> hasExited, out string seen)", raw: true) ?? "";
                CheckP550(childGone.Contains("Win32Exception", StringComparison.Ordinal) && !childGone.Contains("Process.GetProcessById", StringComparison.Ordinal)
                    && cli.Contains("\"P5-50: ChildGone reads a Win32Exception from the exit reader as not gone", StringComparison.Ordinal)
                    && cli.Contains("\"P5-50: ChildGone on this test's own live process id is not gone", StringComparison.Ordinal),
                    "SkillListTests.cs ChildGone takes its exit reader as an argument and its Win32Exception-as-not-gone mapping is self-tested (planted readers and the own live process) | ChildGone " + Short(childGone));
                CheckP550(cli.Contains("Console.WriteLine(\"::" + "notice::skill-list P5-50 section 16 probe records on \"", StringComparison.Ordinal)
                    && cli.Contains("drainedReal.Sightings", StringComparison.Ordinal) && cli.Contains("drainedEarly.Sightings", StringComparison.Ordinal),
                    "SkillListTests.cs section 16 prints the PipeProbe sightings (Drain and mutant) as one notice line on each OS");
                var probe = DeadlineSourceScan.MemberBody(cli, "PipeProbe(Func<Task, MemoryStream, int, (byte[] Out, bool Copied)> drain)", raw: true) ?? "";
                CheckP550(probe.Contains("FLAKE HISTORY (P5-50)", StringComparison.Ordinal) && probe.Contains("46587357811", StringComparison.Ordinal),
                    "the PipeProbe comment notes the flake history since P5-48 (no rerun needed) with run ids | PipeProbe " + Short(probe));
            }
            // P5-52: section 16's probe follow-ups. Every run id of the PipeProbe FLAKE HISTORY comment is pinned here, in
            // order, and the comment says so; the planted-reader ChildGone self-tests pass the named constant PlantedPid
            // (not the killed child's id); the real-process Win32Exception path is checked on Windows (a listed process
            // whose exit cannot be read is read as not gone) and stated unobservable on Linux and macOS with its reason;
            // oracle 16 carries a P5-52 sentence; the four comment-range finders above share one helper, CommentRange.
            // P5-58: each of these five pins is a function of the source it reads, so it can be run on planted copies.
            // GATE ORDER (stated, P5-58): this gate's Check throws at the first failing check (tests/mcp/Program.cs), so a
            // red run names only the first failing pin of the five; the planted self-tests below break one pin per copy
            // and require that pin to fail and the other four to pass, so each pin is shown red on its own.
            {
                static string FlakeOf(string cli)
                {
                    var probe = DeadlineSourceScan.MemberBody(cli, "PipeProbe(Func<Task, MemoryStream, int, (byte[] Out, bool Copied)> drain)", raw: true) ?? "";
                    var flakeAt = probe.IndexOf("// FLAKE HISTORY (P5-50)", StringComparison.Ordinal);
                    var flakeEnd = flakeAt < 0 ? -1 : probe.IndexOf("const int SettleMilliseconds", flakeAt, StringComparison.Ordinal);
                    return flakeAt < 0 || flakeEnd < 0 ? "" : probe[flakeAt..flakeEnd];
                }
                static string[] FlakeIdsOf(string cli) =>
                    System.Text.RegularExpressions.Regex.Matches(FlakeOf(cli), @"\d{8,}").Select(match => match.Value).ToArray();
                static bool FlakePinned(string cli)
                {
                    var flake = FlakeOf(cli);
                    var pinnedFlakeIds = new[] { "46587357811", "46735312174", "46712175907", "46679748192", "46646275910", "46604519946" };
                    return FlakeIdsOf(cli).SequenceEqual(pinnedFlakeIds) && flake.Contains("P5-52: ", StringComparison.Ordinal) && flake.Contains("pinned", StringComparison.Ordinal);
                }
                static string[] PlantedArgsOf(string cli) =>
                    System.Text.RegularExpressions.Regex.Matches(cli, @"ChildGone\(([^,()]+), _ =>").Select(match => match.Groups[1].Value).ToArray();
                static bool PlantedPidPinned(string cli) =>
                    cli.Contains("const int PlantedPid = ", StringComparison.Ordinal) && PlantedArgsOf(cli) is { Length: 5 } plantedArgs && plantedArgs.All(arg => arg == "PlantedPid");
                static bool RealPathPinned(string cli) =>
                    cli.Contains("\"P5-52: on Windows a real process id whose exit cannot be read gives a Win32Exception that ChildGone reads as not gone\"", StringComparison.Ordinal)
                    && cli.Contains("UNOBSERVABLE (stated, P5-52)", StringComparison.Ordinal) && cli.Contains("const int IdlePid = 0;", StringComparison.Ordinal)
                    && cli.Contains("ChildGone(candidate, LiveExited, out var candidateSeen)", StringComparison.Ordinal);
                static string OracleOf(string cli)
                {
                    var oracleAt = cli.IndexOf("\n//  16. P5-34 ", StringComparison.Ordinal);
                    var oracleEnd = oracleAt < 0 ? -1 : cli.IndexOf("\n//  17. P5-35 ", oracleAt, StringComparison.Ordinal);
                    return oracleAt < 0 || oracleEnd < 0 ? "" : Words(cli[oracleAt..oracleEnd]); // P5-68: whitespace collapsed
                }
                static bool OraclePinned(string cli) =>
                    OracleOf(cli) is var oracle && oracle.Contains("P5-52: ", StringComparison.Ordinal) && oracle.Contains("PlantedPid", StringComparison.Ordinal);
                static string[] FinderProblemsOf(string here) =>
                    new[] { "HeaderOf", "TwoDriftCommentOf", "Oracle16Of", "SelectionHeaderOf" }.Where(name =>
                    {
                        var body = DeadlineSourceScan.MemberBody(here, "static string " + name + "(string source)", raw: true) ?? "";
                        return body.Length == 0 || !body.Contains("CommentRange(source, ", StringComparison.Ordinal) || body.Contains("Split(", StringComparison.Ordinal);
                    }).ToArray();
                static bool FindersPinned(string here) =>
                    DeadlineSourceScan.MemberBody(here, "static string CommentRange(string source, ", raw: true) is { Length: > 0 } && FinderProblemsOf(here).Length == 0;
                var cliSource = thereSource.ReplaceLineEndings("\n");
                var hereText = hereSource.ReplaceLineEndings("\n");
                // P5-66: the P5-52, P5-58 and P5-60 checks report under their own prefixes, like CheckP562 and CheckP564.
                void CheckP552(bool condition, string name) => check(condition, "P5-52 probe follow-ups: " + name);
                void CheckP558(bool condition, string name) => check(condition, "P5-58 probe follow-ups: " + name);
                void CheckP560(bool condition, string name) => check(condition, "P5-60 probe follow-ups: " + name);
                CheckP552(FlakePinned(cliSource),
                    "every run id in the PipeProbe FLAKE HISTORY comment is pinned from tests/mcp (in order, none unpinned) and the comment says so | ids "
                    + string.Join(" ", FlakeIdsOf(cliSource)) + " | " + Short(FlakeOf(cliSource)));
                CheckP552(PlantedPidPinned(cliSource),
                    "SkillListTests.cs passes the named constant PlantedPid to every planted-reader ChildGone self-test (five calls, not the killed child's id) | "
                    + string.Join(", ", PlantedArgsOf(cliSource)));
                CheckP552(RealPathPinned(cliSource),
                    "SkillListTests.cs checks the real-process Win32Exception path on Windows (a listed process whose exit cannot be read, read as not gone) and states it unobservable on Linux and macOS with the reason");
                CheckP552(OraclePinned(cliSource),
                    "tests/cli/SkillListTests.cs oracle 16 carries a P5-52 sentence | " + Short(OracleOf(cliSource)));
                CheckP552(FindersPinned(hereText),
                    "the four comment-range finders (HeaderOf, TwoDriftCommentOf, Oracle16Of, SelectionHeaderOf) share the one helper CommentRange, no line walk of their own | not sharing: "
                    + string.Join(", ", FinderProblemsOf(hereText)));
                // P5-58: section 16's real-process probe comment (from its P5-52 first line to const int IdlePid = 0;). For
                // id 0 the Win32Exception is .NET's own access-denied (not an OS refusal), the Unix reason is labelled
                // reasoned and cites the runtime source, and the Windows candidate scan is bounded by the named
                // RealScanBound.
                // P5-68: read with whitespace collapsed (Words over RealProbeRawOf, both in the P5-68 part below).
                static string RealProbeCommentOf(string cliText) => Words(RealProbeRawOf(cliText));
                // P5-64: the REASONED sentence's own span, from its label to the first full stop after it (the file
                // name's own dots are not followed by a space or a line end).
                static string ReasonedSentenceOf(string comment)
                {
                    var sentenceAt = comment.IndexOf("REASONED (P5-58", StringComparison.Ordinal);
                    if (sentenceAt < 0) return "";
                    var ends = new[] { ". ", ".\n" }
                        .Select(stop => comment.IndexOf(stop, sentenceAt, StringComparison.Ordinal))
                        .Where(end => end >= 0).ToArray();
                    return comment[sentenceAt..(ends.Length == 0 ? comment.Length : ends.Min())];
                }
                static string RealProbeProblems(string cliText)
                {
                    var comment = RealProbeCommentOf(cliText);
                    var problems = new List<string>();
                    if (comment.Length == 0) problems.Add("the real-process probe comment is not found");
                    if (!comment.Contains("P5-58: ", StringComparison.Ordinal)) problems.Add("no P5-58 sentence");
                    if (!comment.Contains(".NET itself", StringComparison.Ordinal) || !comment.Contains("ERROR_ACCESS_DENIED", StringComparison.Ordinal)
                        || !comment.Contains("ProcessManager.Windows.cs", StringComparison.Ordinal))
                        problems.Add("the id 0 Win32Exception is not stated as .NET's own ERROR_ACCESS_DENIED (ProcessManager.Windows.cs)");
                    if (comment.Contains("refused even for an administrator", StringComparison.Ordinal))
                        problems.Add("the id 0 refusal is still called an OS refusal ('refused even for an administrator')");
                    if (!comment.Contains("REASONED (P5-58", StringComparison.Ordinal) || !comment.Contains("ProcessWaitState.Unix.cs", StringComparison.Ordinal))
                        problems.Add("the Unix UNOBSERVABLE reason is not labelled REASONED (P5-58) with its runtime source ProcessWaitState.Unix.cs");
                    if (!ReasonedSentenceOf(comment).Contains("ProcessWaitState.Unix.cs", StringComparison.Ordinal))
                        problems.Add("the REASONED (P5-58) sentence itself does not name its runtime source "
                            + "ProcessWaitState.Unix.cs");
                    if (!cliText.Contains("const int RealScanBound = ", StringComparison.Ordinal) || !cliText.Contains(".Take(RealScanBound)", StringComparison.Ordinal)
                        || !comment.Contains("RealScanBound", StringComparison.Ordinal))
                        problems.Add("the Windows candidate scan is not bounded by the named RealScanBound (const, .Take(RealScanBound), named in the comment)");
                    return string.Join("; ", problems);
                }
                CheckP558(RealProbeProblems(cliSource).Length == 0,
                    "SkillListTests.cs section 16's real-process probe comment states id 0's Win32Exception as .NET's own access-denied (not an OS refusal), labels the Unix reason REASONED with its runtime source, and the Windows scan is bounded by RealScanBound | "
                    + RealProbeProblems(cliSource) + " | " + Short(RealProbeCommentOf(cliSource)));
                // P5-58: each P5-52 pin red on its own: one planted copy per pin breaks that pin only; the pin must fail on
                // it and the other four must still pass (so a red of one is not hidden behind, or caused by, another).
                var pins = new (string Name, Func<string, string, bool> Pinned)[]
                {
                    ("flake history", (c, h) => FlakePinned(c)),
                    ("PlantedPid", (c, h) => PlantedPidPinned(c)),
                    ("real path", (c, h) => RealPathPinned(c)),
                    ("oracle 16", (c, h) => OraclePinned(c)),
                    ("finders", (c, h) => FindersPinned(h)),
                };
                var selectionAnchor = "static string Selection" + "HeaderOf(string source)\n                {\n";
                // P5-60: ANCHORS (one place): every exact text a pinPlants copy replaces is listed in pinAnchors (the pin it
                // breaks, whether it is planted in this file instead of SkillListTests.cs, the anchor and its replacement);
                // pinPlants is built from this list only, and a P5-60 check below requires each anchor exactly once.
                // P5-62: the P5-58 real-probe plants are rows here too (Gate P5-58, Pin their label), so realPlants is built
                // from this list and the exactly-once check covers their anchors. Their Unix plant removes the REASONED
                // label: the bare file name ProcessWaitState.Unix.cs occurs twice since P5-60 (the REASONED sentence and the
                // dotnet/runtime path), so no single exact anchor removes it, and the old replace-every-occurrence plant
                // cannot be counted once.
                var pinAnchors = new (string Gate, string Pin, bool InHere, string From, string To)[]
                {
                    ("P5-52", "flake history", false, "test-puente-modelado 409 (46604519946)", "test-puente-modelado 409 (46604519947)"),
                    ("P5-52", "PlantedPid", false, "ChildGone(Planted" + "Pid, _ => throw new ArgumentException", "ChildGone(killed.Pid, _ => throw new ArgumentException"),
                    ("P5-52", "real path", false, "UNOBSERVABLE (stated, " + "P5-52)", "UNOBSERVABLE (P5-52)"),
                    ("P5-52", "oracle 16", false, "//      named constant Planted" + "Pid; the real-process", "//      named constant; the real-process"),
                    ("P5-52", "finders", true, selectionAnchor, selectionAnchor + "                    _ = source.Split('\\n');\n"),
                    ("P5-58", "id 0 called an OS refusal again", false, ".NET itself", "the OS"),
                    ("P5-58", "the Unix reason unlabelled REASONED", false, "REASONED (P5-58)", "(P5-58)"),
                    ("P5-58", "the Windows scan unbounded", false, ".Take(RealScanBound)", ""),
                    ("P5-58", "the bare file name removed from the REASONED sentence alone", false,
                        "not observed: ProcessWaitState.Unix.cs (CheckForNonChildExit)",
                        "not observed: the runtime's Unix wait state (CheckForNonChildExit)"),
                };
                var realPlants = pinAnchors.Where(anchor => anchor.Gate == "P5-58").Select(anchor => (Label: anchor.Pin, anchor.From, anchor.To)).ToArray();
                foreach (var (label, plantFrom, plantTo) in realPlants)
                {
                    var planted = cliSource.Replace(plantFrom, plantTo, StringComparison.Ordinal);
                    CheckP558(planted != cliSource && RealProbeProblems(planted).Length > 0,
                        "self-test: a planted copy of SkillListTests.cs with " + label + " is flagged | " + RealProbeProblems(planted));
                }
                var pinPlants = pinAnchors.Where(anchor => anchor.Gate == "P5-52").Select(anchor => (anchor.Pin,
                    Cli: anchor.InHere ? cliSource : cliSource.Replace(anchor.From, anchor.To, StringComparison.Ordinal),
                    Here: anchor.InHere ? hereText.Replace(anchor.From, anchor.To, StringComparison.Ordinal) : hereText)).ToArray();
                foreach (var (pin, plantedCli, plantedHere) in pinPlants)
                {
                    var changed = plantedCli != cliSource || plantedHere != hereText;
                    var red = pins.Where(other => !other.Pinned(plantedCli, plantedHere)).Select(other => other.Name).ToArray();
                    CheckP558(changed && red.SequenceEqual(new[] { pin }),
                        "self-test: the P5-52 " + pin + " pin alone fails on its planted copy (changed " + changed.ToString(CultureInfo.InvariantCulture)
                        + ", failing pins: " + string.Join(", ", red) + ")");
                }
                // P5-60: section 16's real-probe follow-ups. The ProcessManager.Windows.cs and ProcessWaitState.Unix.cs
                // citations name their dotnet/runtime paths and either a release tag they were read from or the label
                // CITATIONS, UNVERIFIED (P5-60); id 4's refusal, unobserved because id 0 stops the scan first, is stated
                // and id 4 is probed on its own (recorded in the notice line); RealScanBound's value 64 is pinned (const and
                // comment); oracle 16 carries a P5-60 sentence. Planted copies: one keeping 'refused even for an
                // administrator' is flagged by RealProbeProblems (that problem alone), each other plant by these P5-60
                // problems alone (RealProbeProblems still passing); every pinAnchors and P5-60 plant anchor occurs once.
                static string RealProbeP560Problems(string cliText)
                {
                    var comment = RealProbeCommentOf(cliText);
                    var problems = new List<string>();
                    foreach (var file in new[] { "ProcessManager.Windows.cs", "ProcessWaitState.Unix.cs" })
                        if (!comment.Contains("dotnet/runtime/src/libraries/System.Diagnostics.Process/src/System/Diagnostics/" + file, StringComparison.Ordinal))
                            problems.Add(file + " is not cited with its dotnet/runtime path");
                    if (!System.Text.RegularExpressions.Regex.IsMatch(comment, @"read at release tag v\d+\.\d+\.\d+")
                        && !comment.Contains("CITATIONS, UNVERIFIED (P5-60)", StringComparison.Ordinal))
                        problems.Add("the runtime citations name no release tag they were read from and are not labelled CITATIONS, UNVERIFIED (P5-60)");
                    if (!comment.Contains("ID 4 (stated, P5-60)", StringComparison.Ordinal)
                        || !cliText.Contains("ChildGone(SystemPid, LiveExited, out var systemSeen)", StringComparison.Ordinal)
                        || !cliText.Contains("\"; P5-60 id 4 on its own \" + systemRecord", StringComparison.Ordinal))
                        problems.Add("id 4's unobserved refusal is not stated (ID 4 (stated, P5-60)) with id 4 probed on its own and recorded in the notice line");
                    if (!cliText.Contains("const int RealScanBound = 64;", StringComparison.Ordinal) || !comment.Contains("RealScanBound (64)", StringComparison.Ordinal))
                        problems.Add("RealScanBound is not the pinned 64 (const int RealScanBound = 64; and RealScanBound (64) in the comment)");
                    if (!OracleOf(cliText).Contains("P5-60: ", StringComparison.Ordinal)) problems.Add("oracle 16 has no P5-60 sentence");
                    return string.Join("; ", problems);
                }
                static int AnchorCount(string text, string anchor)
                {
                    var count = 0;
                    for (var at = text.IndexOf(anchor, StringComparison.Ordinal); anchor.Length > 0 && at >= 0; at = text.IndexOf(anchor, at + anchor.Length, StringComparison.Ordinal))
                        count++;
                    return count;
                }
                CheckP560(RealProbeP560Problems(cliSource).Length == 0,
                    "SkillListTests.cs section 16's runtime citations name their dotnet/runtime paths and a release tag or the UNVERIFIED label, id 4 is stated and probed on its own, RealScanBound is 64 and oracle 16 has a P5-60 sentence | "
                    + RealProbeP560Problems(cliSource) + " | " + Short(RealProbeCommentOf(cliSource)));
                const string RuntimeDir = "dotnet/runtime/src/libraries/System.Diagnostics.Process/src/System/Diagnostics/";
                var p560Plants = new (string Label, bool ByP558, string From, string To)[]
                {
                    ("the id 0 sentence keeping 'refused even for an administrator'", true, "it is .NET itself that throws it.", "it is .NET itself that throws it, refused even for an administrator."),
                    ("RealScanBound 65", false, "const int RealScanBound = 64;", "const int RealScanBound = 65;"),
                    ("the citations unlabelled", false, "CITATIONS, UNVERIFIED (P5-60)", "CITATIONS (P5-60)"),
                    ("ProcessManager.Windows.cs without its dotnet/runtime path", false, RuntimeDir + "ProcessManager.Windows.cs", "ProcessManager.Windows.cs"),
                    ("ProcessWaitState.Unix.cs without its dotnet/runtime path", false, RuntimeDir + "ProcessWaitState.Unix.cs", "ProcessWaitState.Unix.cs"),
                    ("id 4 not probed on its own", false, "ChildGone(SystemPid, LiveExited, out var systemSeen)", "ChildGone(IdlePid, LiveExited, out var systemSeen)"),
                };
                var anchorCounts = pinAnchors.Select(anchor => (Name: anchor.Pin, Count: AnchorCount(anchor.InHere ? hereText : cliSource, anchor.From)))
                    .Concat(p560Plants.Select(plant => (Name: plant.Label, Count: AnchorCount(cliSource, plant.From)))).ToArray();
                CheckP560(anchorCounts.All(anchor => anchor.Count == 1),
                    "every pinAnchors anchor and every P5-60 plant anchor occurs exactly once in the source it plants | not once: "
                    + string.Join(", ", anchorCounts.Where(anchor => anchor.Count != 1).Select(anchor => anchor.Name + " " + anchor.Count.ToString(CultureInfo.InvariantCulture))));
                var adminProblem = "the id 0 refusal is still called an OS refusal ('refused even for an administrator')";
                foreach (var (label, byP558, plantFrom, plantTo) in p560Plants)
                {
                    var planted = cliSource.Replace(plantFrom, plantTo, StringComparison.Ordinal);
                    var flagged = byP558
                        ? RealProbeProblems(planted) == adminProblem
                        : RealProbeP560Problems(planted).Length > 0 && RealProbeProblems(planted).Length == 0;
                    CheckP560(planted != cliSource && flagged,
                        "self-test: a planted copy of SkillListTests.cs with " + label + " is flagged by " + (byP558 ? "RealProbeProblems" : "the P5-60 problems")
                        + " alone | P5-58: " + RealProbeProblems(planted) + " | P5-60: " + RealProbeP560Problems(planted));
                }
                // P5-62: section 16's probe follow-ups. The dotnet/runtime release tag matching SDK 8.0.415 was not read
                // (the P5-62 relay could not reach the dotnet/runtime repository), so the citations keep CITATIONS,
                // UNVERIFIED (P5-60) and the comment states the unreachable repository as UNREACHABLE (P5-62), or a later
                // relay replaces the label with 'read at release tag v8.0.N'; the OBSERVED id 4 sentence and its run
                // 47370545470 are pinned and its inference is what was observed (HasExited was readable for id 4 under the
                // CI runner's account), not an OS rule ('does not refuse id 4' fails); id 4's probe and the P5-52 Windows
                // check share one OperatingSystem.IsWindows() block; oracle 16 carries a P5-62 sentence. Here, the P5-58
                // real-probe plants are pinAnchors rows (Gate P5-58), so the exactly-once check above covers their anchors.
                // Planted copies: each is flagged by these P5-62 problems alone (P5-58 and P5-60 problems still passing).
                void CheckP562(bool condition, string name) => check(condition, "P5-62 probe follow-ups: " + name);
                static string WindowsSpanOf(string cliText)
                {
                    var spanAt = cliText.IndexOf("var systemRecord = ", StringComparison.Ordinal);
                    var spanEnd = spanAt < 0 ? -1 : cliText.IndexOf("// P5-44: Drain's early-return mutant self-test", spanAt, StringComparison.Ordinal);
                    return spanAt < 0 || spanEnd < 0 ? "" : cliText[spanAt..spanEnd];
                }
                static string RealProbeP562Problems(string cliText)
                {
                    var comment = RealProbeCommentOf(cliText);
                    var problems = new List<string>();
                    if (!System.Text.RegularExpressions.Regex.IsMatch(comment, @"read at release tag v8\.0\.\d+")
                        && !(comment.Contains("CITATIONS, UNVERIFIED (P5-60)", StringComparison.Ordinal)
                            && comment.Contains("UNREACHABLE (P5-62): the dotnet/runtime repository was unreachable", StringComparison.Ordinal)))
                        problems.Add("the runtime citations are neither read at release tag v8.0.N nor UNVERIFIED with the unreachable repository stated (UNREACHABLE (P5-62))");
                    if (!comment.Contains("OBSERVED (P5-60, run 47370545470, core-windows): id 4 read on its own gave \"id found, exited False\"", StringComparison.Ordinal))
                        problems.Add("the OBSERVED id 4 sentence with its run 47370545470 is missing");
                    if (!comment.Contains("HasExited was readable for id 4 under the CI runner's account", StringComparison.Ordinal)
                        || comment.Contains("does not refuse id 4", StringComparison.Ordinal))
                        problems.Add("the id 4 observation is not stated as observed (HasExited was readable for id 4 under the CI runner's account) or still infers 'does not refuse id 4'");
                    var windows = WindowsSpanOf(cliText);
                    if (AnchorCount(windows, "if (OperatingSystem.IsWindows())") != 1 || !windows.Contains("ChildGone(SystemPid, LiveExited, out var systemSeen)", StringComparison.Ordinal)
                        || !windows.Contains("Check(realRefused && !realRefusedGone,", StringComparison.Ordinal))
                        problems.Add("id 4's probe and the P5-52 Windows check are not one OperatingSystem.IsWindows() block");
                    if (!OracleOf(cliText).Contains("P5-62: ", StringComparison.Ordinal)) problems.Add("oracle 16 has no P5-62 sentence");
                    return string.Join("; ", problems);
                }
                static string HereP562Problems(string here)
                {
                    var problems = new List<string>();
                    if (!here.Contains("var realPlants = " + "pinAnchors.Where(anchor => anchor.Gate == \"P5-58\")", StringComparison.Ordinal))
                        problems.Add("the P5-58 realPlants are not built from pinAnchors (Gate P5-58)");
                    if (here.Contains("var realPlants = " + "new (", StringComparison.Ordinal))
                        problems.Add("the P5-58 realPlants are still a list of their own");
                    return string.Join("; ", problems);
                }
                CheckP562(RealProbeP562Problems(cliSource).Length == 0,
                    "SkillListTests.cs section 16's runtime citations are read at a v8.0.N tag or UNVERIFIED with the unreachable repository stated, the OBSERVED id 4 sentence and run 47370545470 are pinned and stated as observed, id 4's probe and the Windows check are one block and oracle 16 has a P5-62 sentence | "
                    + RealProbeP562Problems(cliSource) + " | " + Short(RealProbeCommentOf(cliSource)));
                CheckP562(HereP562Problems(hereText).Length == 0,
                    "the P5-58 realPlants anchors are pinAnchors rows (one place, under the exactly-once check) | " + HereP562Problems(hereText));
                var p562Plants = new (string Label, bool InHere, string From, string To)[]
                {
                    ("the OBSERVED id 4 run removed", false, "OBSERVED (P5-60, run 47370545470, core-windows)", "OBSERVED (P5-60, core-windows)"),
                    ("the OBSERVED id 4 sentence removed", false, "OBSERVED (P5-60, run 47370545470, core-windows): id 4 read on its own gave \"id found, exited False\", no refusal:", ""),
                    ("the 'does not refuse id 4' inference restored", false, "HasExited was readable for id 4 under the CI runner's account", "the OS does not refuse id 4 under the CI runner's account"),
                    ("the unreachable repository unstated", false, "UNREACHABLE (P5-62): the dotnet/runtime repository was unreachable", "P5-62: the dotnet/runtime repository was read"),
                    ("a second OperatingSystem.IsWindows() block", false, "var systemRecord = \"not probed (Windows only)\";\n",
                        "var systemRecord = \"not probed (Windows only)\";\n        if (OperatingSystem.IsWindows())\n            _ = systemRecord;\n"),
                    ("oracle 16 without a P5-62 sentence", false, "//      P5-62: ", "//      P5-6x: "),
                    ("the realPlants as a list of their own", true, "var realPlants = " + "pinAnchors.Where(", "var realPlants = " + "new ("),
                };
                var p562Counts = p562Plants.Where(plant => AnchorCount(plant.InHere ? hereText : cliSource, plant.From) != 1).Select(plant => plant.Label).ToArray();
                CheckP562(p562Counts.Length == 0,
                    "every P5-62 plant anchor occurs exactly once in the source it plants | not once: " + string.Join(", ", p562Counts));
                foreach (var (label, inHere, plantFrom, plantTo) in p562Plants)
                {
                    var plantedCli = inHere ? cliSource : cliSource.Replace(plantFrom, plantTo, StringComparison.Ordinal);
                    var plantedHere = inHere ? hereText.Replace(plantFrom, plantTo, StringComparison.Ordinal) : hereText;
                    var changed = plantedCli != cliSource || plantedHere != hereText;
                    var flagged = (RealProbeP562Problems(plantedCli).Length > 0 || HereP562Problems(plantedHere).Length > 0)
                        && RealProbeProblems(plantedCli).Length == 0 && RealProbeP560Problems(plantedCli).Length == 0;
                    CheckP562(changed && flagged,
                        "self-test: a planted copy with " + label + " is flagged by the P5-62 problems alone | P5-58: " + RealProbeProblems(plantedCli)
                        + " | P5-60: " + RealProbeP560Problems(plantedCli) + " | P5-62: " + RealProbeP562Problems(plantedCli) + " " + HereP562Problems(plantedHere));
                }
                // P5-64: section 16's probe follow-ups after P5-62. The dotnet/runtime repository was still unreachable from
                // relay368 (github.com and its API answered 403 there), so SkillListTests.cs names the relay that tried,
                // UNREACHABLE AGAIN (P5-64) with relay368, and the citations keep their UNVERIFIED label; a relay that reads
                // the tag replaces both with 'read at release tag v8.0.N'. Oracle 16 carries a P5-64 sentence.
                // RealProbeProblems reads the bare file name ProcessWaitState.Unix.cs inside the REASONED sentence's own
                // span (from its label to the first full stop after it), so the pinAnchors row (Gate P5-58) that removes the
                // name from that sentence alone is flagged, by that problem alone. The P5-62 checks report under their own
                // P5-62 prefix (CheckP562) and these under P5-64 (CheckP564): no line from the P5-58 comment to the P5-46
                // block starts a Check call (P5-66: read on that region, as the messages no longer carry a P5 tag).
                // HereP564Problems (P5-66: moved there from HereP562Problems) reads every 'var <name> = new (' declaration
                // from the P5-58 comment to the P5-46 block: a name other than pins, pinAnchors, p560Plants, p562Plants,
                // p564Plants, p566Plants, p568Plants, p570Plants, p572Plants and p574Plants (P5-76: and p576Plants;
                // P5-78: and p578Plants; P5-80: and p580Plants) is a second plant list (P5-74: this list names every
                // plantLists entry, pinned).
                // LIMIT (stated): both are declaration-text reads; a list built with new[] { }, kept in a field or returned
                // by a helper is not read. P5-68: a Check call is read at the line that starts it, whatever lines its
                // condition spans; one that does not start its line (after other code there) is not read. Every comment
                // line from the P5-58 comment to the P5-46 block is at most 125 columns. Planted copies: each is flagged
                // by its own problems (which pass on the real sources), the P5-58 and P5-60 problems still passing.
                void CheckP564(bool condition, string name) => check(condition, "P5-64 probe follow-ups: " + name);
                static string PlantRegionOf(string here)
                {
                    var markAt = here.IndexOf("// P5-58: section 16's real-" + "process probe comment",
                        StringComparison.Ordinal);
                    var regionAt = markAt <= 0 ? markAt : here.LastIndexOf('\n', markAt - 1) + 1;
                    var regionEnd = regionAt < 0 ? -1
                        : here.IndexOf("// P5-46: the QuoteRunWalks " + "comment lists", regionAt, StringComparison.Ordinal);
                    return regionAt < 0 || regionEnd < 0 ? "" : here[regionAt..regionEnd];
                }
                static string RealProbeP564Problems(string cliText)
                {
                    var comment = RealProbeCommentOf(cliText);
                    var problems = new List<string>();
                    if (!System.Text.RegularExpressions.Regex.IsMatch(comment, @"read at release tag v8\.0\.\d+")
                        && !comment.Contains("UNREACHABLE AGAIN (P5-64): relay368 ", StringComparison.Ordinal))
                        problems.Add("the runtime citations are neither read at release tag v8.0.N nor stated unreachable "
                            + "again by the relay that tried (UNREACHABLE AGAIN (P5-64): relay368)");
                    if (!OracleOf(cliText).Contains("P5-64: ", StringComparison.Ordinal))
                        problems.Add("oracle 16 has no P5-64 sentence");
                    return string.Join("; ", problems);
                }
                static string HereP564Problems(string here)
                {
                    var problems = new List<string>();
                    var ownPrefix = "void CheckP562(bool condition, string name) => "
                        + "check(condition, \"P5-62 probe follow-ups: \" + name);";
                    if (!here.Contains(ownPrefix, StringComparison.Ordinal))
                        problems.Add("the P5-62 checks have no prefix of their own (CheckP562, P5-62 probe follow-ups)");
                    var region = PlantRegionOf(here);
                    var inherited = System.Text.RegularExpressions.Regex.Matches(region, @"(?m)^[ ]*Check\([^\n]*")
                        .Select(match => match.Value.Trim()).ToArray();
                    if (inherited.Length > 0)
                        problems.Add("Check calls from the P5-58 comment to the P5-46 block report under the inherited "
                            + "P5-34 prefix: " + string.Join(" / ", inherited));
                    var plantLists = new[] { "pins", "pinAnchors", "p560Plants", "p562Plants", "p564Plants", "p566Plants", "p568Plants",
                        "p570Plants", "p572Plants", "p574Plants", "p576Plants", "p578Plants", "p580Plants" };
                    var otherLists = System.Text.RegularExpressions.Regex
                        .Matches(region, @"var (\w+) =\s*new \(")
                        .Select(match => match.Groups[1].Value).Where(name => !plantLists.Contains(name)).ToArray();
                    if (otherLists.Length > 0)
                        problems.Add("a second plant list is declared under another name (P5-64): "
                            + string.Join(", ", otherLists));
                    if (region.Length == 0)
                        problems.Add("the region from the P5-58 comment to the P5-46 block is not found");
                    var wide = region.Split('\n')
                        .Where(line => line.TrimStart().StartsWith("//", StringComparison.Ordinal) && line.Length > 125)
                        .Select(line => line.Length.ToString(CultureInfo.InvariantCulture)).ToArray();
                    if (wide.Length > 0)
                        problems.Add("comment lines wider than 125 columns there: " + string.Join(", ", wide));
                    return string.Join("; ", problems);
                }
                CheckP564(RealProbeP564Problems(cliSource).Length == 0,
                    "SkillListTests.cs section 16's runtime citations are read at a v8.0.N tag or stated unreachable "
                    + "again by relay368, and oracle 16 has a P5-64 sentence | " + RealProbeP564Problems(cliSource)
                    + " | " + Short(RealProbeCommentOf(cliSource)));
                CheckP564(HereP564Problems(hereText).Length == 0,
                    "the P5-62 checks report under their own P5-62 prefix, no line from the P5-58 comment to the P5-46 block starts a Check call, "
                    + "no second plant list is declared there and every comment line there is at most 125 columns | "
                    + HereP564Problems(hereText));
                var reasonedProblem = "the REASONED (P5-58) sentence itself does not name its runtime source "
                    + "ProcessWaitState.Unix.cs";
                var reasonedRow = pinAnchors.Single(anchor =>
                    anchor.Pin == "the bare file name removed from the REASONED sentence alone");
                var reasonedPlanted = cliSource.Replace(reasonedRow.From, reasonedRow.To, StringComparison.Ordinal);
                CheckP564(reasonedPlanted != cliSource && RealProbeProblems(reasonedPlanted) == reasonedProblem
                    && RealProbeP560Problems(reasonedPlanted).Length == 0,
                    "RealProbeProblems reads ProcessWaitState.Unix.cs inside the REASONED sentence's own span: a planted "
                    + "copy removing it from that sentence alone is flagged by that problem alone | "
                    + RealProbeProblems(reasonedPlanted));
                var p564Plants =
                    new (string Label, bool InHere, string From, string To, Func<string, string, string> Problems)[]
                {
                    ("the relay368 UNREACHABLE AGAIN sentence removed", false,
                        "UNREACHABLE AGAIN (P5-64): relay368 ", "P5-64: a relay ", (c, h) => RealProbeP564Problems(c)),
                    ("oracle 16 without a P5-64 sentence", false,
                        "//      P5-64: ", "//      P5-6y: ", (c, h) => RealProbeP564Problems(c)),
                    ("a P5-62 check reporting under the inherited P5-34 prefix", true,
                        "CheckP562(" + "RealProbeP562Problems(cliSource).Length == 0,",
                        "Check(" + "RealProbeP562Problems(cliSource).Length == 0,", (c, h) => HereP564Problems(h)),
                    ("a wide P5-62 comment line", true,
                        "// P5-62: section 16's probe " + "follow-ups.",
                        "// P5-62: section 16's probe " + "follow-ups. " + new string('w', 125),
                        (c, h) => HereP564Problems(h)),
                    ("a second plant list declared under another name", true,
                        "var realPlants = " + "pinAnchors.Where(",
                        "var probe" + "Plants = new (string Label, string From, string To)[] { };\n"
                            + "                var realPlants = " + "pinAnchors.Where(",
                        (c, h) => HereP564Problems(h)),
                };
                var p564Counts = p564Plants
                    .Where(plant => AnchorCount(plant.InHere ? hereText : cliSource, plant.From) != 1)
                    .Select(plant => plant.Label).ToArray();
                CheckP564(p564Counts.Length == 0,
                    "every P5-64 plant anchor occurs exactly once in the source it plants | not once: "
                    + string.Join(", ", p564Counts));
                foreach (var (label, inHere, plantFrom, plantTo, problemsOf) in p564Plants)
                {
                    var plantedCli = inHere ? cliSource : cliSource.Replace(plantFrom, plantTo, StringComparison.Ordinal);
                    var plantedHere = inHere ? hereText.Replace(plantFrom, plantTo, StringComparison.Ordinal) : hereText;
                    var changed = plantedCli != cliSource || plantedHere != hereText;
                    var flagged = problemsOf(plantedCli, plantedHere).Length > 0
                        && problemsOf(cliSource, hereText).Length == 0
                        && RealProbeProblems(plantedCli).Length == 0 && RealProbeP560Problems(plantedCli).Length == 0;
                    CheckP564(changed && flagged,
                        "self-test: a planted copy with " + label + " is flagged by its own problems alone (passing on "
                        + "the real sources) | " + problemsOf(plantedCli, plantedHere)
                        + " | P5-58: " + RealProbeProblems(plantedCli) + " | P5-60: " + RealProbeP560Problems(plantedCli));
                }
                // P5-66: section 16's probe follow-ups after P5-64. The dotnet/runtime repository was still unreachable from
                // relay374 (the GitHub API for it and github.com both answered 403 there), so SkillListTests.cs names that
                // relay, UNREACHABLE AGAIN (P5-66) with relay374, and both labels stay; oracle 16 carries a P5-66 sentence.
                // HereP564Problems reads the plant-list names from plantLists (the P5-64 name was misspelt) and holds the
                // P5-64 second-plant-list problem itself; HereP562Problems keeps the P5-62 problems only. The P5-52, P5-58
                // and P5-60 checks report under their own prefixes (CheckP552, CheckP558, CheckP560): no line from the
                // P5-52 comment to the P5-46 block starts a Check call, and no CheckP5NN message starts with a P5 tag
                // again (the doubled 'P5-62 probe follow-ups: P5-62:' text is one tag; P5-70: the message argument is read
                // alone, through CheckMessagesOf). Every comment line of this file is
                // at most 125 columns (the P5-64 rule held only from the P5-58 comment to the P5-46 block). P5-68: the
                // P5-48 and P5-50 checks report under CheckP548 and CheckP550 now, so no prefix limit is left. Planted
                // copies: each is flagged by its P5-66 problems (which pass on the real sources), the P5-58 and P5-60
                // problems still passing.
                void CheckP566(bool condition, string name) => check(condition, "P5-66 probe follow-ups: " + name);
                // P5-68: by brace depth (DeadlineSourceScan.MemberBody), not up to the first 16-space closing brace.
                static string LocalBodyOf(string here, string declaration)
                {
                    return DeadlineSourceScan.MemberBody(here, declaration, raw: true) ?? "";
                }
                static string RealProbeP566Problems(string cliText)
                {
                    var comment = RealProbeCommentOf(cliText);
                    var problems = new List<string>();
                    if (!System.Text.RegularExpressions.Regex.IsMatch(comment, @"read at release tag v8\.0\.\d+")
                        && !comment.Contains("UNREACHABLE AGAIN (P5-66): relay374 ", StringComparison.Ordinal))
                        problems.Add("the runtime citations are neither read at release tag v8.0.N nor stated unreachable "
                            + "again by the relay that tried (UNREACHABLE AGAIN (P5-66): relay374)");
                    if (!OracleOf(cliText).Contains("P5-66: ", StringComparison.Ordinal))
                        problems.Add("oracle 16 has no P5-66 sentence");
                    return string.Join("; ", problems);
                }
                static string HereP566Problems(string here)
                {
                    var problems = new List<string>();
                    // P5-68: both bodies are read with their comments blanked, so only code can hold the problem text.
                    var p564Body = DeadlineSourceScan.CommentsBlanked(LocalBodyOf(here, "static string HereP564" + "Problems(string here)"));
                    var p562Body = DeadlineSourceScan.CommentsBlanked(LocalBodyOf(here, "static string HereP562" + "Problems(string here)"));
                    if (!p564Body.Contains("var plantLists = " + "new[] {", StringComparison.Ordinal))
                        problems.Add("HereP564Problems does not read the plant-list names from plantLists");
                    var secondList = "a second plant " + "list";
                    if (p562Body.Contains(secondList, StringComparison.Ordinal) || !p564Body.Contains(secondList, StringComparison.Ordinal))
                        problems.Add("the P5-64 second-plant-list problem is not in HereP564Problems alone");
                    foreach (var gate in new[] { "52", "58", "60" })
                        if (!here.Contains("void CheckP5" + gate + "(bool condition, string name) => check(condition, \"P5-" + gate
                            + " probe follow-ups: \" + name);", StringComparison.Ordinal))
                            problems.Add("the P5-" + gate + " checks have no prefix of their own (CheckP5" + gate + ")");
                    var followUpAt = here.IndexOf("// P5-52: section 16's probe " + "follow-ups.", StringComparison.Ordinal);
                    var followUpEnd = followUpAt < 0 ? -1
                        : here.IndexOf("// P5-46: the QuoteRunWalks " + "comment lists", followUpAt, StringComparison.Ordinal);
                    var followUps = followUpAt < 0 || followUpEnd < 0 ? "" : here[followUpAt..followUpEnd];
                    if (followUps.Length == 0)
                        problems.Add("the region from the P5-52 comment to the P5-46 block is not found");
                    var inherited = System.Text.RegularExpressions.Regex.Matches(followUps, @"(?m)^[ ]*Check\([^\n]*")
                        .Select(match => match.Value.Trim()).ToArray();
                    if (inherited.Length > 0)
                        problems.Add("Check calls from the P5-52 comment to the P5-46 block report under the inherited P5-34 "
                            + "prefix: " + string.Join(" / ", inherited));
                    // P5-70: the message argument only (CheckMessagesOf), so a condition's own P5 tag string is not read.
                    var doubled = CheckMessagesOf(here, @"CheckP5\d\d")
                        .Select(call => (call.Name, Tag: System.Text.RegularExpressions.Regex.Match(call.Message, @"^[@$]*""(P5-\d\d)")))
                        .Where(call => call.Tag.Success).Select(call => call.Name + " " + call.Tag.Groups[1].Value).ToArray();
                    if (doubled.Length > 0)
                        problems.Add("CheckP5NN messages that start with a P5 tag again: " + string.Join(", ", doubled));
                    var wide = here.Split('\n')
                        .Where(line => line.TrimStart().StartsWith("//", StringComparison.Ordinal) && line.Length > 125)
                        .Select(line => line.Length.ToString(CultureInfo.InvariantCulture)).ToArray();
                    if (wide.Length > 0)
                        problems.Add("comment lines of this file wider than 125 columns: " + string.Join(", ", wide));
                    return string.Join("; ", problems);
                }
                CheckP566(RealProbeP566Problems(cliSource).Length == 0,
                    "SkillListTests.cs section 16's runtime citations are read at a v8.0.N tag or stated unreachable "
                    + "again by relay374, and oracle 16 has a P5-66 sentence | " + RealProbeP566Problems(cliSource)
                    + " | " + Short(RealProbeCommentOf(cliSource)));
                CheckP566(HereP566Problems(hereText).Length == 0,
                    "HereP564Problems reads plantLists and alone holds the second-plant-list problem, the P5-52, P5-58 "
                    + "and P5-60 checks report under their own prefixes, no CheckP5NN message repeats a P5 tag and every "
                    + "comment line of this file is at most 125 columns | " + HereP566Problems(hereText));
                var p566Plants =
                    new (string Label, bool InHere, string From, string To, Func<string, string, string> Problems)[]
                {
                    ("the relay374 UNREACHABLE AGAIN sentence removed", false,
                        "UNREACHABLE AGAIN (P5-66): relay374 ", "P5-66: a relay ", (c, h) => RealProbeP566Problems(c)),
                    ("oracle 16 without a P5-66 sentence", false,
                        "//      P5-66: ", "//      P5-6z: ", (c, h) => RealProbeP566Problems(c)),
                    ("the misspelt plant-list name restored", true,
                        "var plantLists = " + "new[] {", "var plan" + "Lists = new[] {", (c, h) => HereP566Problems(h)),
                    ("the second-plant-list problem back in HereP562Problems", true,
                        "problems.Add(\"the P5-58 realPlants are still a list of their own\");",
                        "problems.Add(\"the P5-58 realPlants are still a list of their own\");\n                    "
                            + "problems.Add(\"a second plant " + "list is declared under another name (P5-64)\");",
                        (c, h) => HereP566Problems(h)),
                    ("a P5-52 check reporting under the inherited P5-34 prefix", true,
                        "CheckP552(" + "FlakePinned(cliSource),", "Check(" + "FlakePinned(cliSource),",
                        (c, h) => HereP566Problems(h)),
                    ("the doubled P5-62 tag restored", true,
                        "CheckP562(" + "RealProbeP562Problems(cliSource).Length == 0,\n                    \"",
                        "CheckP562(" + "RealProbeP562Problems(cliSource).Length == 0,\n                    \"P5-62: ",
                        (c, h) => HereP566Problems(h)),
                    ("a wide comment line outside the P5-58..P5-64 region", true,
                        "// P5-42: the comment above tests/cli/" + "SkillListTests.cs",
                        "// P5-42: the comment above tests/cli/" + "SkillListTests.cs " + new string('w', 125),
                        (c, h) => HereP566Problems(h)),
                };
                var p566Counts = p566Plants
                    .Where(plant => AnchorCount(plant.InHere ? hereText : cliSource, plant.From) != 1)
                    .Select(plant => plant.Label).ToArray();
                CheckP566(p566Counts.Length == 0,
                    "every P5-66 plant anchor occurs exactly once in the source it plants | not once: "
                    + string.Join(", ", p566Counts));
                foreach (var (label, inHere, plantFrom, plantTo, problemsOf) in p566Plants)
                {
                    var plantedCli = inHere ? cliSource : cliSource.Replace(plantFrom, plantTo, StringComparison.Ordinal);
                    var plantedHere = inHere ? hereText.Replace(plantFrom, plantTo, StringComparison.Ordinal) : hereText;
                    var changed = plantedCli != cliSource || plantedHere != hereText;
                    var flagged = problemsOf(plantedCli, plantedHere).Length > 0
                        && problemsOf(cliSource, hereText).Length == 0
                        && RealProbeProblems(plantedCli).Length == 0 && RealProbeP560Problems(plantedCli).Length == 0;
                    CheckP566(changed && flagged,
                        "self-test: a planted copy with " + label + " is flagged by its own problems alone (passing on "
                        + "the real sources) | " + problemsOf(plantedCli, plantedHere)
                        + " | P5-58: " + RealProbeProblems(plantedCli) + " | P5-60: " + RealProbeP560Problems(plantedCli));
                }
                // P5-68: section 16's probe follow-ups after P5-66. The P5-48 and P5-50 checks report under their own
                // prefixes (CheckP548, CheckP550, declared above the P5-48 block): no line of this file starts a message
                // literal with a P5-48 or P5-50 tag, CheckP548 and CheckP550 calls match a name list (P5-70), and the P5-66
                // limit about them is gone. The HereP564Problems check name states the region rule, and the P5-64 LIMIT
                // now reads Check calls by their first line. RealProbeCommentOf and OracleOf read their text with
                // whitespace collapsed (Words, through StdoutFailureToolTests.CommentWords), so a reflowed copy still
                // matches (self-test below). LIMIT (stated): the other comment readers of this gate (CommentRange and its
                // finders, FlakeOf, PlantRegionOf, the P5-64 LIMIT read) match raw lines, not collapsed words.
                // LocalBodyOf reads a body by brace depth (DeadlineSourceScan.MemberBody), so a nested block closing at
                // 16 spaces no longer ends it (planted), and HereP566Problems reads the two bodies with comments blanked,
                // so the P5-66 second-plant-list plant is a code line and a comment naming it is not read (planted).
                // The UNREACHABLE AGAIN attempts (P5-64, P5-66) are one dated line each in SkillListTests.cs (relay,
                // date, what answered), each followed by the next label; oracle 16 carries a P5-68 sentence. Planted
                // copies: each is flagged by its P5-68 problems (which pass on the real sources), the P5-58 and P5-60
                // problems still passing.
                void CheckP568(bool condition, string name) => check(condition, "P5-68 probe follow-ups: " + name);
                // P5-70: comment markers off each line, then the shared collapse (no sentinel lines).
                static string Words(string text) =>
                    DeadlineSourceScan.Collapsed(string.Join(" ", text.Split('\n').Select(line => line.Trim().TrimStart('/'))));
                static string RealProbeRawOf(string cliText)
                {
                    var commentAt = cliText.IndexOf("// P5-52: the real-process Win32Exception path.", StringComparison.Ordinal);
                    var commentEnd = commentAt < 0 ? -1 : cliText.IndexOf("const int IdlePid = 0;", commentAt, StringComparison.Ordinal);
                    return commentAt < 0 || commentEnd < 0 ? "" : cliText[commentAt..commentEnd];
                }
                static string RealProbeP568Problems(string cliText)
                {
                    var problems = new List<string>();
                    var lines = RealProbeRawOf(cliText).Split('\n');
                    var dated = new System.Text.RegularExpressions.Regex(
                        @"^[ ]*// UNREACHABLE AGAIN \(P5-\d\d\): relay\d+ on \d{4}-\d{2}-\d{2}: [^\n]*\.$");
                    var labelled = new System.Text.RegularExpressions.Regex(@"^[ ]*// [A-Z][A-Z0-9 ]* \(");
                    var attempts = Enumerable.Range(0, lines.Length)
                        .Where(index => lines[index].Contains("UNREACHABLE AGAIN (", StringComparison.Ordinal)).ToArray();
                    var split = attempts // P5-80: the 1 on the Length side, as in DatedLinesOf
                        .Where(index => !dated.IsMatch(lines[index]) || index == lines.Length - 1 || !labelled.IsMatch(lines[index + 1]))
                        .Select(index => lines[index].Trim()).ToArray();
                    if (split.Length > 0)
                        problems.Add("UNREACHABLE AGAIN attempts that are not one dated line followed by the next label: "
                            + string.Join(" / ", split));
                    foreach (var attempt in new[] { "(P5-64): relay368 on ", "(P5-66): relay374 on " })
                        if (!attempts.Any(index => lines[index].Contains("UNREACHABLE AGAIN " + attempt, StringComparison.Ordinal)))
                            problems.Add("no dated UNREACHABLE AGAIN " + attempt.TrimEnd() + " line");
                    if (!OracleOf(cliText).Contains("P5-68: ", StringComparison.Ordinal))
                        problems.Add("oracle 16 has no P5-68 sentence");
                    return string.Join("; ", problems);
                }
                static string HereP568Problems(string here)
                {
                    var problems = new List<string>();
                    var code = DeadlineSourceScan.CommentsBlanked(here);
                    foreach (var gate in new[] { "48", "50" })
                        if (!here.Contains("void CheckP5" + gate + "(bool condition, string name) => check(condition, \"P5-" + gate
                            + " probe follow-ups: \" + name);", StringComparison.Ordinal))
                            problems.Add("the P5-" + gate + " checks have no prefix of their own (CheckP5" + gate + ")");
                    var tagged = System.Text.RegularExpressions.Regex.Matches(code, @"(?m)^[ ]*""P5-(?:48|50)(?::| self-test)[^\n]{0,60}")
                        .Select(match => match.Value.Trim()).ToArray();
                    if (tagged.Length > 0)
                        problems.Add("message lines that start with a P5-48 or P5-50 tag: " + string.Join(" / ", tagged));
                    // P5-70: the calls by a name list (each message's start, in source order), read through CheckMessagesOf.
                    var nameList = new[]
                    {
                        (Gate: "48", Names: new[] { "the Ambiguity header", "the P5-36 two-drift comment",
                            "self-test: a plus sign planted in the Ambiguity", "SkillListTests.cs PipeProbe waits",
                            "SkillListTests.cs names the zero-timeout verdict", "the CliWalks comment states" }),
                        (Gate: "50", Names: new[] { "tests/cli/SkillListTests.cs oracle 16 names", "the P5-32 Selection header",
                            "self-test: a plus sign planted in tests/cli/SkillListTests.cs",
                            "SkillListTests.cs section 16's zero-timeout stderr bound",
                            "SkillListTests.cs ChildGone takes its exit reader",
                            "SkillListTests.cs section 16 prints the PipeProbe sightings",
                            "the PipeProbe comment notes" }),
                    };
                    foreach (var (gate, names) in nameList)
                    {
                        // P5-72: the [@$] openers off, as the P5-66 rule reads them (an interpolated own tag is read).
                        var messages = CheckMessagesOf(here, "CheckP5" + gate).Select(call => call.Message.TrimStart('@', '$')).ToArray();
                        if (messages.Length != names.Length
                            || !messages.Zip(names).All(pair => pair.First.StartsWith("\"" + pair.Second, StringComparison.Ordinal)))
                            problems.Add("the CheckP5" + gate + " calls do not read, in source order, as the name list ("
                                + names.Length.ToString(CultureInfo.InvariantCulture) + " names): "
                                + string.Join(" / ", messages.Select(message => message[..Math.Min(48, message.Length)])));
                        var ownTag = messages.Where(message => message.StartsWith("\"P5-" + gate, StringComparison.Ordinal)).ToArray();
                        if (ownTag.Length > 0)
                            problems.Add("CheckP5" + gate + " messages that start with their own P5 tag (the message argument, on any "
                                + "line): " + string.Join(" / ", ownTag.Select(message => message[..Math.Min(48, message.Length)])));
                    }
                    if (Words(here).Contains("the P5-48 and P5-50 checks above keep the inherited P5-34 " + "prefix",
                        StringComparison.Ordinal))
                        problems.Add("the P5-66 limit (the P5-48 and P5-50 checks keep the inherited P5-34 prefix) is still stated");
                    var callAt = here.IndexOf("CheckP564(" + "HereP564Problems(hereText).Length == 0,", StringComparison.Ordinal);
                    var callEnd = callAt < 0 ? -1 : here.IndexOf("+ HereP564" + "Problems(hereText));", callAt, StringComparison.Ordinal);
                    var call = callAt < 0 || callEnd < 0 ? "" : here[callAt..callEnd];
                    if (!call.Contains("block starts a " + "Check call", StringComparison.Ordinal)
                        || !call.Contains("second plant " + "list", StringComparison.Ordinal)
                        || call.Contains("no Check call " + "names", StringComparison.Ordinal))
                        problems.Add("the HereP564Problems check name does not state its region rule (no line there starts a Check call, "
                            + "no second plant list) or still says no Check call names P5-62 or P5-64");
                    var limit = StdoutFailureToolTests.CommentWords(here, "// P5-64: section 16's probe follow-ups after P5-62.",
                        "void CheckP564(bool");
                    if (!limit.Contains("a Check call is read at the line " + "that starts it", StringComparison.Ordinal)
                        || limit.Contains("spans more than one " + "line", StringComparison.Ordinal))
                        problems.Add("the P5-64 LIMIT does not say that a Check call is read at its first line, or still says a "
                            + "multi-line one is not read");
                    var localBody = DeadlineSourceScan.MemberBody(here, "static string LocalBodyOf(string here, string declaration)",
                        raw: true) ?? "";
                    if (!localBody.Contains("DeadlineSourceScan.MemberBody(here, declaration, raw: true)", StringComparison.Ordinal)
                        || localBody.Contains("IndexOf(", StringComparison.Ordinal))
                        problems.Add("LocalBodyOf does not read the body by brace depth (DeadlineSourceScan.MemberBody)");
                    return string.Join("; ", problems);
                }
                CheckP568(HereP568Problems(hereText).Length == 0,
                    "the P5-48 and P5-50 checks report under CheckP548 and CheckP550 (no message line starts with their tag) and the "
                    + "P5-66 limit is gone, the HereP564Problems check name states its region rule, the P5-64 LIMIT reads Check "
                    + "calls by their first line and LocalBodyOf reads by brace depth | " + HereP568Problems(hereText));
                CheckP568(RealProbeP568Problems(cliSource).Length == 0,
                    "SkillListTests.cs section 16's UNREACHABLE AGAIN attempts (P5-64 relay368, P5-66 relay374) are one dated line "
                    + "each, followed by the next label, and oracle 16 has a P5-68 sentence | " + RealProbeP568Problems(cliSource));
                var p568Reflows = new[]
                {
                    (From: "UNREACHABLE (P5-62): the dotnet/runtime " + "repository",
                        To: "UNREACHABLE (P5-62): the dotnet/runtime\n        // repository"),
                    (From: "HasExited was readable " + "for id 4 under", To: "HasExited was readable\n        // for id 4 under"),
                    (From: "\n//      P5-66: relay374 " + "tried", To: " P5-66:\n//      relay374 tried"),
                };
                var p568Reflowed = p568Reflows.Aggregate(cliSource,
                    (text, reflow) => text.Replace(reflow.From, reflow.To, StringComparison.Ordinal));
                var p568ReflowProblems = string.Join(" | ", new[]
                {
                    RealProbeProblems(p568Reflowed), RealProbeP560Problems(p568Reflowed), RealProbeP562Problems(p568Reflowed),
                    RealProbeP564Problems(p568Reflowed), RealProbeP566Problems(p568Reflowed), RealProbeP568Problems(p568Reflowed),
                    OraclePinned(p568Reflowed) ? "" : "oracle 16 not pinned",
                }.Where(problem => problem.Length > 0));
                CheckP568(p568Reflows.All(reflow => AnchorCount(cliSource, reflow.From) == 1) && p568ReflowProblems.Length == 0,
                    "self-test: a copy of SkillListTests.cs with the P5-62 UNREACHABLE phrase, the OBSERVED id 4 phrase and the "
                    + "oracle 16 P5-66 tag reflowed over two lines still passes the comment pins (whitespace collapsed) | "
                    + p568ReflowProblems);
                var p568NestedAnchor = "                    var ownPrefix = \"void CheckP562(";
                var p568Nested = hereText.Replace(p568NestedAnchor, "                    {\n                }\n" + p568NestedAnchor,
                    StringComparison.Ordinal);
                CheckP568(AnchorCount(hereText, p568NestedAnchor) == 1 && p568Nested != hereText
                    && HereP566Problems(p568Nested).Length == 0,
                    "self-test: a nested block closing at 16 spaces planted in HereP564Problems does not end the body LocalBodyOf "
                    + "reads (brace depth) | " + HereP566Problems(p568Nested));
                var p568SecondAnchor = "problems.Add(\"the P5-58 realPlants are still a list of their own\");";
                var p568Commented = hereText.Replace(p568SecondAnchor, p568SecondAnchor + " // a second plant " + "list",
                    StringComparison.Ordinal);
                CheckP568(AnchorCount(hereText, p568SecondAnchor) == 1 && p568Commented != hereText
                    && HereP566Problems(p568Commented).Length == 0,
                    "self-test: a comment naming a second plant list in HereP562Problems is not read as that problem (comments "
                    + "blanked; the P5-66 plant is a code line) | " + HereP566Problems(p568Commented));
                var p568Plants =
                    new (string Label, bool InHere, string From, string To, Func<string, string, string> Problems)[]
                {
                    ("a P5-48 check back under the inherited P5-34 prefix", true,
                        "CheckP548(" + "comment.Contains(\"Walks.Length > 0\"", "Check(" + "comment.Contains(\"Walks.Length > 0\"",
                        (c, h) => HereP568Problems(h)),
                    ("a P5-50 message tagged again", true,
                        "\n                    \"the PipeProbe comment notes " + "the flake history",
                        "\n                    \"P5-" + "50: the PipeProbe comment notes the flake history",
                        (c, h) => HereP568Problems(h)),
                    ("the P5-66 limit on the P5-48 and P5-50 prefixes stated again", true,
                        "                void CheckP566(" + "bool condition",
                        "                // LIMIT (stated): the P5-48 and P5-50 checks above keep the inherited P5-34 " + "prefix.\n"
                            + "                void CheckP566(" + "bool condition",
                        (c, h) => HereP568Problems(h)),
                    ("the HereP564Problems check name saying no Check call names P5-62 or P5-64 again", true,
                        "own P5-62 prefix, no line from the P5-58 " + "comment",
                        "own P5-62 prefix, no Check call " + "names P5-62 or P5-64, no line from the P5-58 comment",
                        (c, h) => HereP568Problems(h)),
                    ("the P5-64 LIMIT saying a multi-line Check call is not read again", true,
                        "a Check call is read at the line " + "that starts it",
                        "a Check call whose condition spans more than one " + "line is not read",
                        (c, h) => HereP568Problems(h)),
                    ("LocalBodyOf back to a text search", true,
                        "return DeadlineSourceScan.MemberBody(here, " + "declaration, raw: true) ?? \"\";",
                        "return here[here.IndexOf(declaration, StringComparison.Ordinal)..];",
                        (c, h) => HereP568Problems(h)),
                    ("the relay374 attempt over two lines", false,
                        "UNREACHABLE AGAIN (P5-66): relay374 on 2026-12-06: ",
                        "UNREACHABLE AGAIN (P5-66): relay374 on 2026-12-06:\n        // ",
                        (c, h) => RealProbeP568Problems(c)),
                    ("the relay368 attempt undated", false,
                        "relay368 on 2026-12-05: ", "relay368 tried: ", (c, h) => RealProbeP568Problems(c)),
                    ("oracle 16 without a P5-68 sentence", false,
                        "//      P5-68: ", "//      P5-6v: ", (c, h) => RealProbeP568Problems(c)),
                };
                var p568Counts = p568Plants
                    .Where(plant => AnchorCount(plant.InHere ? hereText : cliSource, plant.From) != 1)
                    .Select(plant => plant.Label).ToArray();
                CheckP568(p568Counts.Length == 0,
                    "every P5-68 plant anchor occurs exactly once in the source it plants | not once: "
                    + string.Join(", ", p568Counts));
                foreach (var (label, inHere, plantFrom, plantTo, problemsOf) in p568Plants)
                {
                    var plantedCli = inHere ? cliSource : cliSource.Replace(plantFrom, plantTo, StringComparison.Ordinal);
                    var plantedHere = inHere ? hereText.Replace(plantFrom, plantTo, StringComparison.Ordinal) : hereText;
                    var changed = plantedCli != cliSource || plantedHere != hereText;
                    var flagged = problemsOf(plantedCli, plantedHere).Length > 0
                        && problemsOf(cliSource, hereText).Length == 0
                        && RealProbeProblems(plantedCli).Length == 0 && RealProbeP560Problems(plantedCli).Length == 0;
                    CheckP568(changed && flagged,
                        "self-test: a planted copy with " + label + " is flagged by its own problems alone (passing on "
                        + "the real sources) | " + problemsOf(plantedCli, plantedHere)
                        + " | P5-58: " + RealProbeProblems(plantedCli) + " | P5-60: " + RealProbeP560Problems(plantedCli));
                }
                // P5-70: section 16's probe follow-ups after P5-68. CheckMessagesOf is the one call reader of the P5-66
                // and P5-68 tag rules: the message (the second top-level argument) of every call of a CheckP5NN local
                // whose name matches, read on DeadlineSourceScan.CodeMask (comments and literals blanked in place, so a
                // call named in a literal or a comment is not read and a comma inside a literal does not split), the
                // 'void CheckP5NN(' declarations left out. The P5-66 doubled-tag rule reads that message only, so a
                // condition that starts with a P5 tag string is not flagged (self-test). HereP568Problems reads the
                // CheckP548 and CheckP550 calls by a name list (each message's start, in source order) instead of fixed
                // 6/7 line counts, and flags a message that starts with its own P5 tag on any line, its call's line
                // included (planted). RAW LINES (stated, P5-70): the P5-68 LIMIT stays and is pinned by text (planted):
                // CommentRange and its finders, FlakeOf and PlantRegionOf find a line by how it starts, so they keep the
                // source's lines. Words collapses through the shared DeadlineSourceScan.Collapsed (no sentinel lines and
                // no second CommentWords range read). In SkillListTests.cs the P5-62 UNREACHABLE paragraph is one dated
                // line (relay362 on 2026-12-05), the dated UNREACHABLE lines ascend by date (the same day allowed;
                // planted) and oracle 16 carries a P5-70 sentence. Planted copies: each is flagged by the P5-70 problem
                // it names (which pass on the real sources), the P5-58 and P5-60 problems still passing.
                void CheckP570(bool condition, string name) => check(condition, "P5-70 probe follow-ups: " + name);
                static (string Name, string Message)[] CheckMessagesOf(string here, string name)
                {
                    var mask = DeadlineSourceScan.CodeMask(here);
                    var calls = new List<(string Name, string Message)>();
                    // P5-72: a declaration is skipped after 'void' and any whitespace (two spaces, a line break).
                    var callPattern = @"(?<![\w.])(?<!\bvoid\s+)(" + name + @")\(";
                    foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(mask, callPattern))
                    {
                        var spans = new List<(int From, int To)>();
                        int depth = 0, from = match.Index + match.Length, close = -1;
                        for (var at = from; at < mask.Length && close < 0; at++)
                        {
                            var c = mask[at];
                            if (c == '<' && GenericEndOf(mask, at) is var shut && shut > at) at = shut; // P5-74: no split there
                            else if (c is '(' or '[' or '{') depth++;
                            else if (c is ')' or ']' or '}') { if (depth-- == 0) { close = at; spans.Add((from, at)); } }
                            else if (c == ',' && depth == 0) { spans.Add((from, at)); from = at + 1; }
                        }
                        // P5-72: mapped onto (condition, name) as C# does; a named message is read without its 'name:'.
                        var arguments = spans.Select(span => here[span.From..span.To].Trim()).ToArray();
                        var mapped = DeadlineSourceScan.MapArguments(close < 0 ? null : arguments, new[] { "condition", "name" }).Map;
                        var named = Array.FindIndex(arguments,
                            argument => System.Text.RegularExpressions.Regex.IsMatch(argument, @"^name\s*:(?!:)"));
                        var message = mapped is null || !mapped.ContainsKey("name") ? ""
                            : named >= 0 ? System.Text.RegularExpressions.Regex.Replace(arguments[named], @"^name\s*:", "").Trim()
                            : arguments[1];
                        calls.Add((match.Groups[1].Value, message));
                    }
                    return calls.ToArray();
                }
                // P5-74: the '>' closing a type argument list opened by the '<' at 'at' (right after a name; names, dots,
                // commas, '?', '[]' and nested '<>' inside; one of ( ) , . ; : ? [ ] { } after it), or -1 (a comparison).
                static int GenericEndOf(string mask, int at)
                {
                    if (at == 0 || !(char.IsLetterOrDigit(mask[at - 1]) || mask[at - 1] == '_')) return -1;
                    var angles = 0;
                    for (var end = at; end < mask.Length; end++)
                    {
                        var c = mask[end];
                        if (c == '<') angles++;
                        else if (c == '>' && --angles == 0)
                        {
                            var next = end + 1;
                            while (next < mask.Length && char.IsWhiteSpace(mask[next])) next++;
                            return next < mask.Length && "(),.;:?[]{}".Contains(mask[next], StringComparison.Ordinal) ? end : -1;
                        }
                        else if (!(char.IsLetterOrDigit(c) || char.IsWhiteSpace(c) || c is '_' or '.' or ',' or '?' or '[' or ']'))
                            return -1;
                    }
                    return -1;
                }
                static string HereP570Problems(string here)
                {
                    var problems = new List<string>();
                    var words = Words(here);
                    if (!words.Contains("LIMIT (stated): the other comment readers of this gate (CommentRange and its finders, FlakeOf, "
                        + "PlantRegionOf, the P5-64 LIMIT read) match raw lines, not collapsed words.", StringComparison.Ordinal)
                        || !words.Contains("RAW LINES (stated, " + "P5-70): the P5-68 LIMIT stays", StringComparison.Ordinal))
                        problems.Add("the P5-68 LIMIT on the raw-line readers (CommentRange and its finders, FlakeOf, PlantRegionOf) is "
                            + "not stated with its P5-70 reason (RAW LINES (stated, P5-70))");
                    var p566Body = DeadlineSourceScan.CommentsBlanked(
                        LocalBodyOf(here, "static string HereP566" + "Problems(string here)"));
                    if (!p566Body.Contains("CheckMessagesOf(here, ", StringComparison.Ordinal)
                        || p566Body.Contains("(?:\\n[ ]*)?", StringComparison.Ordinal))
                        problems.Add("the P5-66 doubled-tag rule does not read the message argument only (CheckMessagesOf)");
                    var p568Body = DeadlineSourceScan.CommentsBlanked(
                        LocalBodyOf(here, "static string HereP568" + "Problems(string here)"));
                    if (!p568Body.Contains("var nameList = ", StringComparison.Ordinal)
                        || !p568Body.Contains("CheckMessagesOf(here, ", StringComparison.Ordinal)
                        || p568Body.Contains("@\"\\(\").Count", StringComparison.Ordinal))
                        problems.Add("HereP568Problems does not read the CheckP548 and CheckP550 calls by a name list (CheckMessagesOf)");
                    var wordsAt = here.IndexOf("static string Words(string " + "text) =>", StringComparison.Ordinal);
                    var wordsEnd = wordsAt < 0 ? -1 : here.IndexOf(";\n", wordsAt, StringComparison.Ordinal);
                    var wordsBody = wordsAt < 0 || wordsEnd < 0 ? "" : here[wordsAt..wordsEnd];
                    if (!wordsBody.Contains("DeadlineSourceScan.Collapsed(", StringComparison.Ordinal)
                        || wordsBody.Contains("CommentWords(", StringComparison.Ordinal))
                        problems.Add("Words does not collapse through the shared DeadlineSourceScan.Collapsed (or still reads sentinel "
                            + "lines through CommentWords) | " + wordsBody.Trim());
                    return string.Join("; ", problems);
                }
                // P5-76: the UNREACHABLE label lines of the real-probe comment: how many there are, the ones that are not
                // one dated line followed by the next label, and the dated ones as a (gate, relay, date) list in order.
                static (int Labels, string[] Split, (string Gate, int Relay, string Date)[] Attempts) DatedLinesOf(string cliText)
                {
                    var lines = RealProbeRawOf(cliText).Split('\n');
                    // P5-72: the attempts as a (gate, relay, date) list: no hand-kept count and no relay named here.
                    var dated = new System.Text.RegularExpressions.Regex(@"^[ ]*// UNREACHABLE (?:AGAIN )?\(P5-(\d\d)\): "
                        + @"(?:the dotnet/runtime repository was unreachable from )?relay(\d+) on (\d{4}-\d{2}-\d{2}): [^\n]*\.$");
                    var labelled = new System.Text.RegularExpressions.Regex(@"^[ ]*// [A-Z][A-Z0-9 ]* \(");
                    var labels = Enumerable.Range(0, lines.Length)
                        .Where(index => System.Text.RegularExpressions.Regex.IsMatch(lines[index], @"^[ ]*// UNREACHABLE (?:AGAIN )?\("))
                        .ToArray();
                    var split = labels
                        .Where(index => !dated.IsMatch(lines[index]) || index >= lines.Length - 1 || !labelled.IsMatch(lines[index + 1]))
                        .Select(index => lines[index].Trim()).ToArray();
                    var attempts = labels.Select(index => dated.Match(lines[index])).Where(match => match.Success)
                        .Select(match => (Gate: match.Groups[1].Value,
                            Relay: int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture), Date: match.Groups[3].Value))
                        .ToArray();
                    return (labels.Length, split, attempts);
                }
                static string RealProbeP570Problems(string cliText)
                {
                    var problems = new List<string>();
                    // P5-76: the lines are read by DatedLinesOf, which a P5-76 self-test also calls to count an attempt.
                    var (labels, split, attempts) = DatedLinesOf(cliText);
                    if (labels == 0 || split.Length > 0)
                        problems.Add("an UNREACHABLE line is not one dated line followed by the next label (or none is found): "
                            + string.Join(" / ", split));
                    if (attempts.Length == 0 || !attempts.Zip(attempts.Skip(1)).All(pair => string.CompareOrdinal(pair.First.Date,
                        pair.Second.Date) <= 0 && string.CompareOrdinal(pair.First.Gate, pair.Second.Gate) <= 0
                        && pair.First.Relay < pair.Second.Relay))
                        problems.Add("the dated UNREACHABLE attempts (gate, relay, date) do not ascend by date (the same day allowed), "
                            + "gate (the same gate allowed, P5-74) and relay: "
                            + string.Join(", ", attempts.Select(attempt => "P5-" + attempt.Gate + " relay"
                            + attempt.Relay.ToString(CultureInfo.InvariantCulture) + " " + attempt.Date)));
                    if (!OracleOf(cliText).Contains("P5-70: ", StringComparison.Ordinal))
                        problems.Add("oracle 16 has no P5-70 sentence");
                    return string.Join("; ", problems);
                }
                CheckP570(HereP570Problems(hereText).Length == 0,
                    "the P5-68 LIMIT on the raw-line readers is stated with its reason, the P5-66 doubled-tag rule and "
                    + "HereP568Problems read call messages through CheckMessagesOf (a name list for CheckP548 and CheckP550) and "
                    + "Words collapses through DeadlineSourceScan.Collapsed | " + HereP570Problems(hereText));
                CheckP570(RealProbeP570Problems(cliSource).Length == 0,
                    "SkillListTests.cs section 16's P5-62 UNREACHABLE paragraph is one dated line, the dated UNREACHABLE lines "
                    + "ascend by date and oracle 16 has a P5-70 sentence | " + RealProbeP570Problems(cliSource));
                var p570Unread = CheckMessagesOf(hereText, @"CheckP5\d\d").Where(call => call.Message.Length == 0)
                    .Select(call => call.Name).ToArray();
                CheckP570(p570Unread.Length == 0 && CheckMessagesOf(hereText, @"CheckP5\d\d").Length > 0,
                    "CheckMessagesOf reads a message argument for every CheckP5NN call of this file | unread: "
                    + string.Join(", ", p570Unread));
                var p570ConditionAnchor = "CheckP552(" + "FlakePinned(cliSource),";
                var p570Condition = hereText.Replace(p570ConditionAnchor,
                    "CheckP552(\"P5-" + "52: a tag\".Length > 0 && FlakePinned(cliSource),", StringComparison.Ordinal);
                static int OldDoubled(string here) => System.Text.RegularExpressions.Regex
                    .Matches(here, @"(?m)^[ ]*(CheckP5\d\d)\([^\n""]*(?:\n[ ]*)?""(P5-\d\d)").Count;
                CheckP570(AnchorCount(hereText, p570ConditionAnchor) == 1 && OldDoubled(p570Condition) > OldDoubled(hereText)
                    && HereP566Problems(p570Condition).Length == 0,
                    "self-test: a CheckP552 condition planted to start with a P5 tag string (flagged by the P5-66 line regex) "
                    + "is not flagged by the message-only doubled-tag rule | " + HereP566Problems(p570Condition));
                var p570Plants =
                    new (string Label, bool InHere, string From, string To, Func<string, string, string> Problems, string Expect)[]
                {
                    ("a P5-48 message tag on its call's line", true,
                        "\n                    \"the CliWalks comment " + "states its", " \"P5-" + "48: the CliWalks comment states its",
                        (c, h) => HereP568Problems(h), "start with their own P5 tag"),
                    ("the P5-68 LIMIT without FlakeOf", true,
                        "finders, FlakeOf, " + "PlantRegionOf, the P5-64", "finders, PlantRegionOf, the P5-64",
                        (c, h) => HereP570Problems(h), "the P5-68 LIMIT"),
                    ("Words back to the CommentWords sentinel read", true,
                        "DeadlineSourceScan." + "Collapsed(string.Join(", "StdoutFailureToolTests.CommentWords(string.Join(",
                        (c, h) => HereP570Problems(h), "Words does not collapse"),
                    ("the P5-62 line split over two lines", false,
                        "relay362 on 2026-12-05: 403; " + "tag unread.", "relay362 on 2026-12-05: 403;\n        // tag unread.",
                        (c, h) => RealProbeP570Problems(c), "is not one dated line"),
                    ("relay374 dated before relay368", false,
                        "relay374 on 2026-12-" + "06: ", "relay374 on 2026-12-04: ",
                        (c, h) => RealProbeP570Problems(c), "do not ascend by date"),
                    ("oracle 16 without a P5-70 sentence", false,
                        "//      P5-70: ", "//      P5-7u: ", (c, h) => RealProbeP570Problems(c), "no P5-70 sentence"),
                };
                var p570Counts = p570Plants
                    .Where(plant => AnchorCount(plant.InHere ? hereText : cliSource, plant.From) != 1)
                    .Select(plant => plant.Label).ToArray();
                CheckP570(p570Counts.Length == 0,
                    "every P5-70 plant anchor occurs exactly once in the source it plants | not once: "
                    + string.Join(", ", p570Counts));
                foreach (var (label, inHere, plantFrom, plantTo, problemsOf, expect) in p570Plants)
                {
                    var plantedCli = inHere ? cliSource : cliSource.Replace(plantFrom, plantTo, StringComparison.Ordinal);
                    var plantedHere = inHere ? hereText.Replace(plantFrom, plantTo, StringComparison.Ordinal) : hereText;
                    var changed = plantedCli != cliSource || plantedHere != hereText;
                    var flagged = problemsOf(plantedCli, plantedHere).Contains(expect, StringComparison.Ordinal)
                        && problemsOf(cliSource, hereText).Length == 0
                        && RealProbeProblems(plantedCli).Length == 0 && RealProbeP560Problems(plantedCli).Length == 0;
                    CheckP570(changed && flagged,
                        "self-test: a planted copy with " + label + " is flagged by its own problem (" + expect + "), passing on "
                        + "the real sources | " + problemsOf(plantedCli, plantedHere)
                        + " | P5-58: " + RealProbeProblems(plantedCli) + " | P5-60: " + RealProbeP560Problems(plantedCli));
                }
                // P5-72: section 16's probe follow-ups after P5-70. CheckMessagesOf maps each call's top-level arguments
                // onto (condition, name) through DeadlineSourceScan.MapArguments, so a named message is read wherever it
                // stands and a call that does not map (a third argument) leaves its message unread, which is flagged
                // (planted). It skips a declaration after 'void' and any whitespace (two spaces, a line break; planted),
                // and a CheckP5NN delegate field is no call (no parenthesis after its name; planted). HereP568Problems
                // reads each message with its [@$] openers off, as the P5-66 rule does, so an interpolated own tag is
                // flagged (planted). NAME LIST (stated, P5-72): the CheckP548 and CheckP550 name list is hand-kept in
                // HereP568Problems, not read from each gate's own section (the CheckP548 calls lie in more than one
                // block); a message moved between the two gates breaks the list (planted). RealProbeP570Problems reads
                // the dated UNREACHABLE lines as a (gate, relay, date) list ascending by date, gate and relay, every
                // UNREACHABLE label line dated, with no hand-kept count and no relay of its own (planted: another relay,
                // two attempts fewer and a fourth attempt pass; a gate out of order and an undated attempt are flagged).
                // RAW LINES (stated, P5-72): RealProbeP570Problems keeps raw lines, as its one-dated-line rule is a line
                // rule, so it stays out of the P5-68 reflow self-test; that reflowed copy is flagged by it (self-test).
                // Code lines from the P5-70 comment to the P5-46 block are at most 140 columns. The P5-62 rule that a
                // relay reading the runtime tag replaces the label now lives in SkillListTests.cs's CITATIONS paragraph
                // (pinned), and oracle 16 carries a P5-72 sentence. Planted copies: each is flagged by the P5-72 problem
                // it names (which pass on the real sources), the P5-58 and P5-60 problems still passing.
                void CheckP572(bool condition, string name) => check(condition, "P5-72 probe follow-ups: " + name);
                static string HereP572Problems(string here)
                {
                    var problems = new List<string>();
                    var readerBody = DeadlineSourceScan.CommentsBlanked(LocalBodyOf(here,
                        "static (string Name, string Message)[] CheckMessages" + "Of(string here, string name)"));
                    if (!readerBody.Contains("DeadlineSourceScan.Map" + "Arguments(", StringComparison.Ordinal))
                        problems.Add("CheckMessagesOf does not map the arguments through DeadlineSourceScan.MapArguments");
                    if (!readerBody.Contains("(?<!\\bvoid\\s+)", StringComparison.Ordinal))
                        problems.Add("CheckMessagesOf skips a declaration only after 'void' and one space");
                    var unread = CheckMessagesOf(here, @"CheckP5\d\d").Where(call => call.Message.Length == 0)
                        .Select(call => call.Name).ToArray();
                    if (unread.Length > 0)
                        problems.Add("CheckP5NN calls whose message is not read (no two arguments mapping onto condition and "
                            + "name): " + string.Join(", ", unread));
                    var p568Body = DeadlineSourceScan.CommentsBlanked(
                        LocalBodyOf(here, "static string HereP568" + "Problems(string here)"));
                    if (!p568Body.Contains("call.Message.TrimStart('@', " + "'$')", StringComparison.Ordinal))
                        problems.Add("HereP568Problems does not take the [@$] openers off a message before its name-list and "
                            + "own-tag reads");
                    var p570Body = DeadlineSourceScan.CommentsBlanked(
                        LocalBodyOf(here, "static string RealProbeP570" + "Problems(string cliText)"));
                    // P5-76: DatedLinesOf, which reads the lines for RealProbeP570Problems, is read with it.
                    var datedBody = DeadlineSourceScan.CommentsBlanked(LocalBodyOf(here, "static (int Labels, string[] Split, "
                        + "(string Gate, int Relay, string Date)[] Attempts) DatedLines" + "Of(string cliText)"));
                    var p570Mask = DeadlineSourceScan.CodeMask(p570Body + "\n" + datedBody);
                    // P5-74: any comparison of a Length with a literal other than 0 (< 4, <= 2 too), on the code mask.
                    // P5-76: a Count or Count() too, and the literal on the left (3 > x.Length).
                    // P5-78: a Count(predicate) too, and a left literal after an operand or an arithmetic operator
                    // (x + 3 > y.Length); a digit inside a name (p570Body) is no literal.
                    // P5-80: read by HandKeptMinimum, which HereP580Problems also runs on RealProbeP568Problems.
                    if (p570Body.Length == 0 || datedBody.Length == 0
                        || (p570Body + datedBody).Contains("relay3" + "62", StringComparison.Ordinal)
                        || HandKeptMinimum(p570Mask))
                        problems.Add("RealProbeP570Problems still keeps a hand-kept minimum or reads relay362 by name");
                    var words = Words(here);
                    if (!words.Contains("NAME LIST (stated, " + "P5-72): the CheckP548 and CheckP550 name list is hand-kept",
                        StringComparison.Ordinal))
                        problems.Add("the hand-kept CheckP548 and CheckP550 name list is not stated (the P5-72 NAME LIST)");
                    if (!words.Contains("RAW LINES (stated, " + "P5-72): RealProbeP570Problems keeps raw lines", StringComparison.Ordinal))
                        problems.Add("the raw-line reading of RealProbeP570Problems is not stated (the P5-72 RAW LINES)");
                    var regionAt = here.IndexOf("// P5-70: section 16's probe " + "follow-ups after P5-68.", StringComparison.Ordinal);
                    var regionEnd = regionAt < 0 ? -1
                        : here.IndexOf("// P5-46: the QuoteRunWalks " + "comment lists", regionAt, StringComparison.Ordinal);
                    var wide = (regionAt < 0 || regionEnd < 0 ? "" : here[regionAt..regionEnd]).Split('\n')
                        .Where(line => line.Length > 140).Select(line => line.Length.ToString(CultureInfo.InvariantCulture)).ToArray();
                    if (regionAt < 0 || regionEnd < 0 || wide.Length > 0)
                        problems.Add("code lines from the P5-70 comment to the P5-46 block wider than 140 columns (or the region "
                            + "not found): " + string.Join(", ", wide));
                    return string.Join("; ", problems);
                }
                static string RealProbeP572Problems(string cliText)
                {
                    var problems = new List<string>();
                    if (!RealProbeCommentOf(cliText).Contains("A relay that reads that tag replaces this label with 'read at "
                        + "release tag v8.0.N' (P5-72", StringComparison.Ordinal))
                        problems.Add("the P5-62 label rule (a relay that reads the tag replaces the label) is not said in the "
                            + "CITATIONS paragraph");
                    if (!OracleOf(cliText).Contains("P5-72: ", StringComparison.Ordinal))
                        problems.Add("oracle 16 has no P5-72 sentence");
                    return string.Join("; ", problems);
                }
                CheckP572(HereP572Problems(hereText).Length == 0,
                    "CheckMessagesOf maps arguments through MapArguments and skips a declaration after 'void' and any "
                    + "whitespace, every CheckP5NN message is read, HereP568Problems takes the [@$] openers off, "
                    + "RealProbeP570Problems keeps no count or relay of its own, the name list and the raw-line reading are "
                    + "stated and the P5-70 code lines are at most 140 columns | " + HereP572Problems(hereText));
                CheckP572(RealProbeP572Problems(cliSource).Length == 0,
                    "SkillListTests.cs section 16's CITATIONS paragraph says the P5-62 label rule and oracle 16 has a P5-72 "
                    + "sentence | " + RealProbeP572Problems(cliSource));
                var p572DeclarationAnchor = "                void CheckP572(" + "bool condition, string name)";
                var p572Shaped = hereText.Replace(p572DeclarationAnchor,
                    "                CheckP572(name: \"a named message\", condition: true);\n"
                    + "                CheckP572(true, \"a message\", \"a third argument\");\n" + p572DeclarationAnchor,
                    StringComparison.Ordinal);
                var p572ShapedMessages = CheckMessagesOf(p572Shaped, "CheckP572").Select(call => call.Message).ToArray();
                CheckP572(AnchorCount(hereText, p572DeclarationAnchor) == 1 && p572ShapedMessages.Contains("\"a named message\"")
                    && HereP572Problems(p572Shaped).Contains("not read", StringComparison.Ordinal),
                    "self-test: a named-argument CheckP572 call planted is read by its name argument and a third-argument "
                    + "one is flagged unread | " + string.Join(" / ", p572ShapedMessages) + " | " + HereP572Problems(p572Shaped));
                var p572Declared = new[]
                {
                    hereText.Replace(p572DeclarationAnchor, "                void  CheckP572(" + "bool condition, string name)",
                        StringComparison.Ordinal),
                    hereText.Replace(p572DeclarationAnchor,
                        "                Action<bool, string> CheckP572 = (condition, name) => check(condition, name);\n"
                        + "                void\n                    CheckP572(" + "bool condition, string name)",
                        StringComparison.Ordinal),
                };
                var p572Calls = CheckMessagesOf(hereText, @"CheckP5\d\d");
                CheckP572(p572Declared.All(copy => copy != hereText && CheckMessagesOf(copy, @"CheckP5\d\d").SequenceEqual(p572Calls)),
                    "self-test: a two-space CheckP572 declaration and a CheckP572 delegate field above a declaration split "
                    + "after 'void' leave the CheckP5NN calls read unchanged | " + string.Join(" / ", p572Declared
                        .Select(copy => CheckMessagesOf(copy, "CheckP572").Length.ToString(CultureInfo.InvariantCulture))));
                var p572Passing = new[]
                {
                    cliSource.Replace("relay362 on " + "2026-12-05", "relay361 on 2026-12-05", StringComparison.Ordinal),
                    string.Join("\n", cliSource.Split('\n')
                        .Where(line => !line.Contains("// UNREACHABLE " + "AGAIN (", StringComparison.Ordinal))),
                    WithAttempt(cliSource, // P5-78: through the one shared-anchor helper
                        "        // UNREACHABLE AGAIN (P5-72): relay392 on 2026-12-07: a planted fourth attempt; tag unread.\n").Planted,
                };
                var p572PassingProblems = string.Join(" | ", p572Passing.Select(copy => RealProbeP570Problems(copy))
                    .Where(problem => problem.Length > 0));
                CheckP572(p572Passing.All(copy => copy != cliSource) && p572PassingProblems.Length == 0
                    && cliSource.Split('\n').Count(line => line.Contains("// UNREACHABLE " + "AGAIN (", StringComparison.Ordinal)) == 2,
                    "self-test: copies with another relay on the P5-62 line, without the two AGAIN attempts or with a fourth "
                    + "dated attempt pass the (gate, relay, date) list read | " + p572PassingProblems);
                CheckP572(RealProbeP570Problems(p568Reflowed).Contains("is not one dated line", StringComparison.Ordinal),
                    "self-test: the P5-68 reflowed copy (the P5-62 line over two lines) is flagged by RealProbeP570Problems, "
                    + "which keeps raw lines (stated) | " + RealProbeP570Problems(p568Reflowed));
                var p572Plants =
                    new (string Label, bool InHere, string From, string To, Func<string, string, string> Problems, string Expect)[]
                {
                    ("an interpolated P5-48 own tag", true,
                        "\n                    \"the CliWalks comment " + "states its",
                        "\n                    $\"P5-" + "48: the CliWalks comment states its",
                        (c, h) => HereP568Problems(h), "start with their own P5 tag"),
                    ("a CheckP550 message moved to CheckP548", true,
                        "CheckP550(" + "probe.Contains(\"FLAKE HISTORY (P5-50)\"",
                        "CheckP548(" + "probe.Contains(\"FLAKE HISTORY (P5-50)\"",
                        (c, h) => HereP568Problems(h), "as the name list"),
                    ("the one-space 'void ' skip back", true, "(?<!\\bvoid\\s+)", "(?<!\\bvoid )",
                        (c, h) => HereP572Problems(h), "after 'void' and one space"),
                    ("CheckMessagesOf without MapArguments", true, "DeadlineSourceScan.Map" + "Arguments(", "DeadlineSourceScan.Mapped(",
                        (c, h) => HereP572Problems(h), "through DeadlineSourceScan.MapArguments"),
                    ("the [@$] openers kept", true, "call.Message.TrimStart('@', " + "'$')", "call.Message",
                        (c, h) => HereP572Problems(h), "openers"),
                    ("a hand-kept minimum back", true, "if (attempts.Length == 0 " + "||", "if (attempts.Length < 3 ||",
                        (c, h) => HereP572Problems(h), "hand-kept minimum"),
                    ("the name list unstated", true, "NAME LIST (stated, " + "P5-72)", "NAME LIST (P5-7x)",
                        (c, h) => HereP572Problems(h), "NAME LIST"),
                    ("the raw-line reading unstated", true, "RAW LINES (stated, " + "P5-72)", "RAW LINES (P5-7x)",
                        (c, h) => HereP572Problems(h), "RAW LINES"),
                    ("a wide P5-70 code line", true, "CheckP570(" + "p570Counts.Length == 0,",
                        "CheckP570(p570Counts.Length == 0" + new string(' ', 130) + ",", (c, h) => HereP572Problems(h), "wider than 140"),
                    ("a gate out of order", false, "UNREACHABLE AGAIN (P5-66): " + "relay374", "UNREACHABLE AGAIN (P5-63): relay374",
                        (c, h) => RealProbeP570Problems(c), "do not ascend"),
                    ("an undated attempt", false, "relay368 on 2026-12-05: " + "github.com", "relay368 tried: github.com",
                        (c, h) => RealProbeP570Problems(c), "is not one dated line"),
                    ("the label rule unsaid", false, "A relay that reads that tag " + "replaces this label", "A relay replaces this label",
                        (c, h) => RealProbeP572Problems(c), "label rule"),
                    ("oracle 16 without a P5-72 sentence", false, "//      P5-72: ", "//      P5-7t: ",
                        (c, h) => RealProbeP572Problems(c), "no P5-72 sentence"),
                };
                var p572Counts = p572Plants
                    .Where(plant => AnchorCount(plant.InHere ? hereText : cliSource, plant.From) != 1)
                    .Select(plant => plant.Label).ToArray();
                CheckP572(p572Counts.Length == 0,
                    "every P5-72 plant anchor occurs exactly once in the source it plants | not once: "
                    + string.Join(", ", p572Counts));
                foreach (var (label, inHere, plantFrom, plantTo, problemsOf, expect) in p572Plants)
                {
                    var plantedCli = inHere ? cliSource : cliSource.Replace(plantFrom, plantTo, StringComparison.Ordinal);
                    var plantedHere = inHere ? hereText.Replace(plantFrom, plantTo, StringComparison.Ordinal) : hereText;
                    var changed = plantedCli != cliSource || plantedHere != hereText;
                    var flagged = problemsOf(plantedCli, plantedHere).Contains(expect, StringComparison.Ordinal)
                        && problemsOf(cliSource, hereText).Length == 0
                        && RealProbeProblems(plantedCli).Length == 0 && RealProbeP560Problems(plantedCli).Length == 0;
                    CheckP572(changed && flagged,
                        "self-test: a planted copy with " + label + " is flagged by its own problem (" + expect + "), passing on "
                        + "the real sources | " + problemsOf(plantedCli, plantedHere)
                        + " | P5-58: " + RealProbeProblems(plantedCli) + " | P5-60: " + RealProbeP560Problems(plantedCli));
                }
                // P5-74: section 16's probe follow-ups after P5-72. The P5-72 runs are cited: red 47918129969 (core and
                // core-windows failed on the new P5-72 pins) and green 47920628779 (9/9 jobs). CheckMessagesOf skips the
                // commas of type arguments (GenericEndOf): a '<' right after a name whose '>' closes over names, dots,
                // commas, '?', '[]' and nested '<>' alone, with one of ( ) , . ; : ? [ ] { } after it, so a CheckP5NN call
                // with a <a, b> argument is read and a comparison is still split (planted). LIMIT (stated, P5-74): a type
                // argument list followed by a name (a declaration inside an argument) is read as comparisons, and so is
                // one holding a literal or an operator. Code lines from the P5-68 comment to the P5-70 comment are at most
                // 140 columns (the P5-72 rule held from the P5-70 comment on). The P5-64 comment names every plantLists
                // entry (a stale list is flagged). Two dated attempts under one gate pass the (gate, relay, date) read,
                // the relay still ascending (planted). The hand-kept-minimum pin reads any comparison of a Length with a
                // literal other than 0 in RealProbeP570Problems (a planted < 4 or <= 2 is flagged), and the one-space
                // 'void ' plant restores that lookbehind instead of deleting it. Oracle 16 carries a P5-74 sentence with
                // the two runs. Planted copies: each is flagged by the P5-74 problem it names (which pass on the real
                // sources), the P5-58 and P5-60 problems still passing.
                void CheckP574(bool condition, string name) => check(condition, "P5-74 probe follow-ups: " + name);
                static string HereP574Problems(string here)
                {
                    var problems = new List<string>();
                    var words = Words(here);
                    if (!words.Contains("The P5-72 runs are cited: red " + "47918129969 (", StringComparison.Ordinal)
                        || !words.Contains("green " + "47920628779 (9/9 jobs)", StringComparison.Ordinal))
                        problems.Add("the P5-72 runs (red 47918129969, green 47920628779) are not cited in the P5-74 comment");
                    var p568At = here.IndexOf("// P5-68: section 16's probe " + "follow-ups after P5-66.", StringComparison.Ordinal);
                    var p568End = p568At < 0 ? -1
                        : here.IndexOf("// P5-70: section 16's probe " + "follow-ups after P5-68.", p568At, StringComparison.Ordinal);
                    var wide = (p568At < 0 || p568End < 0 ? "" : here[p568At..p568End]).Split('\n')
                        .Where(line => line.Length > 140).Select(line => line.Length.ToString(CultureInfo.InvariantCulture)).ToArray();
                    if (p568At < 0 || p568End < 0 || wide.Length > 0)
                        problems.Add("code lines from the P5-68 comment to the P5-70 comment wider than 140 columns (or the region "
                            + "not found): " + string.Join(", ", wide));
                    var listed = StdoutFailureToolTests.CommentWords(here, "// P5-64: section 16's probe follow-ups after P5-62.",
                        "void CheckP564(bool");
                    var p564Body = DeadlineSourceScan.CommentsBlanked(
                        LocalBodyOf(here, "static string HereP564" + "Problems(string here)"));
                    var listAt = p564Body.IndexOf("var plantLists = " + "new[] {", StringComparison.Ordinal);
                    var listEnd = listAt < 0 ? -1 : p564Body.IndexOf("};", listAt, StringComparison.Ordinal);
                    var listNames = listAt < 0 || listEnd < 0 ? Array.Empty<string>()
                        : System.Text.RegularExpressions.Regex.Matches(p564Body[listAt..listEnd], "\"(\\w+)\"")
                            .Select(match => match.Groups[1].Value).ToArray();
                    var unlisted = listNames
                        .Where(name => !System.Text.RegularExpressions.Regex.IsMatch(listed, @"\b" + name + @"\b")).ToArray();
                    if (listNames.Length == 0 || unlisted.Length > 0)
                        problems.Add("the P5-64 comment does not name every plantLists entry (or the list is not found): "
                            + string.Join(", ", unlisted));
                    return string.Join("; ", problems);
                }
                static string RealProbeP574Problems(string cliText)
                {
                    var problems = new List<string>();
                    var oracle = OracleOf(cliText);
                    if (!oracle.Contains("P5-74: ", StringComparison.Ordinal))
                        problems.Add("oracle 16 has no P5-74 sentence");
                    else if (!oracle.Contains("(red 47918129969, green 47920628779)", StringComparison.Ordinal))
                        problems.Add("oracle 16's P5-74 sentence does not cite the P5-72 runs (red 47918129969, green 47920628779)");
                    return string.Join("; ", problems);
                }
                CheckP574(HereP574Problems(hereText).Length == 0,
                    "the P5-74 comment cites the P5-72 runs, the code lines from the P5-68 comment to the P5-70 comment are at "
                    + "most 140 columns and the P5-64 comment names every plantLists entry | " + HereP574Problems(hereText));
                CheckP574(RealProbeP574Problems(cliSource).Length == 0,
                    "SkillListTests.cs oracle 16 has a P5-74 sentence citing the P5-72 runs | " + RealProbeP574Problems(cliSource));
                var p574DeclarationAnchor = "                void CheckP574(" + "bool condition, string name)";
                var p574Generic = hereText.Replace(p574DeclarationAnchor,
                    "                CheckP574(new Dictionary<string, int>().Count == 0, \"a generic message\");\n"
                    + "                CheckP574(a < b, c > d);\n                CheckP574(a<b, c>d);\n" + p574DeclarationAnchor,
                    StringComparison.Ordinal);
                var p574GenericMessages = CheckMessagesOf(p574Generic, "CheckP574").Select(call => call.Message).ToArray();
                CheckP574(AnchorCount(hereText, p574DeclarationAnchor) == 1 && p574GenericMessages.Contains("\"a generic message\"")
                    && p574GenericMessages.Contains("c > d") && p574GenericMessages.Contains("c>d"),
                    "self-test: a CheckP574 call planted with a <string, int> type argument is read by its message, and two "
                    + "comparisons (a < b, c > d spaced and unspaced) are still split | " + string.Join(" / ", p574GenericMessages));
                var p574SameGate = WithAttempt(cliSource, // P5-78: through the one shared-anchor helper
                    "        // UNREACHABLE AGAIN (P5-66): relay375 on 2026-12-06: a planted second attempt; tag unread.\n").Planted;
                CheckP574(p574SameGate != cliSource && RealProbeP570Problems(p574SameGate).Length == 0,
                    "self-test: a copy with two dated attempts under the P5-66 gate (relay374, relay375) passes the (gate, relay, "
                    + "date) list read | " + RealProbeP570Problems(p574SameGate));
                var p574OneSpace = p572Plants.Where(plant => plant.Label == "the one-space 'void ' skip back")
                    .Select(plant => plant.To).ToArray();
                CheckP574(p574OneSpace.SequenceEqual(new[] { "(?<!\\bvoid )" }),
                    "the P5-72 plant labelled one-space 'void ' skip restores the one-space lookbehind (?<!\\bvoid ) instead of "
                    + "deleting it | " + string.Join(" / ", p574OneSpace.Select(to => "'" + to + "'")));
                var p574Plants =
                    new (string Label, bool InHere, string From, string To, Func<string, string, string> Problems, string Expect)[]
                {
                    ("the P5-72 red run uncited", true, "red " + "47918129969 (", "red 4791812996x (",
                        (c, h) => HereP574Problems(h), "P5-72 runs"),
                    ("the P5-72 green run uncited", true, "green " + "47920628779 (9/9", "green 4792062877x (9/9",
                        (c, h) => HereP574Problems(h), "P5-72 runs"),
                    ("a wide P5-68 code line", true, "CheckP568(" + "p568Counts.Length == 0,",
                        "CheckP568(p568Counts.Length == 0" + new string(' ', 130) + ",", (c, h) => HereP574Problems(h), "wider than 140"),
                    ("a stale P5-64 plant-list comment", true, "p570Plants, " + "p572Plants and", "p570Plants and",
                        (c, h) => HereP574Problems(h), "every plantLists entry"),
                    ("a hand-kept minimum < 4", true, "if (attempts.Length == 0 " + "||", "if (attempts.Length < 4 ||",
                        (c, h) => HereP572Problems(h), "hand-kept minimum"),
                    ("a hand-kept minimum <= 2", true, "if (attempts.Length == 0 " + "||", "if (attempts.Length <= 2 ||",
                        (c, h) => HereP572Problems(h), "hand-kept minimum"),
                    ("oracle 16 without a P5-74 sentence", false, "//      P5-74: ", "//      P5-7w: ",
                        (c, h) => RealProbeP574Problems(c), "no P5-74 sentence"),
                    ("oracle 16 with another green run", false, "green " + "47920628779)", "green 47920628770)",
                        (c, h) => RealProbeP574Problems(c), "P5-72 runs"),
                };
                var p574Counts = p574Plants
                    .Where(plant => AnchorCount(plant.InHere ? hereText : cliSource, plant.From) != 1)
                    .Select(plant => plant.Label).ToArray();
                CheckP574(p574Counts.Length == 0,
                    "every P5-74 plant anchor occurs exactly once in the source it plants | not once: "
                    + string.Join(", ", p574Counts));
                foreach (var (label, inHere, plantFrom, plantTo, problemsOf, expect) in p574Plants)
                {
                    var plantedCli = inHere ? cliSource : cliSource.Replace(plantFrom, plantTo, StringComparison.Ordinal);
                    var plantedHere = inHere ? hereText.Replace(plantFrom, plantTo, StringComparison.Ordinal) : hereText;
                    var changed = plantedCli != cliSource || plantedHere != hereText;
                    var flagged = problemsOf(plantedCli, plantedHere).Contains(expect, StringComparison.Ordinal)
                        && problemsOf(cliSource, hereText).Length == 0
                        && RealProbeProblems(plantedCli).Length == 0 && RealProbeP560Problems(plantedCli).Length == 0;
                    CheckP574(changed && flagged,
                        "self-test: a planted copy with " + label + " is flagged by its own problem (" + expect + "), passing on "
                        + "the real sources | " + problemsOf(plantedCli, plantedHere)
                        + " | P5-58: " + RealProbeProblems(plantedCli) + " | P5-60: " + RealProbeP560Problems(plantedCli));
                }
                // P5-76: section 16's probe follow-ups after P5-74. The P5-74 runs are cited: red 48034797763 (core and
                // core-windows failed on the new P5-74 pins) and green 48038077739 (9/9 jobs). RealProbeP570Problems reads
                // its UNREACHABLE lines through DatedLinesOf, so the P5-74 same-gate plant (a second dated attempt under
                // P5-66) is also counted: the copy reads one attempt more than the real source, the planted one among
                // them, and a reader dropping a same-gate attempt is flagged (planted). The plant anchor that copy shares
                // with the P5-72 fourth-attempt copy, the line end 'github.com 403; tag unread.', occurs once in
                // SkillListTests.cs (a doubled anchor is flagged, planted). The hand-kept-minimum pin reads DatedLinesOf
                // with RealProbeP570Problems, a Count or Count() as a Length, and a literal on the left (3 > x.Length;
                // planted with Count() and Count). LIMIT (stated, P5-76): a Count(predicate) call, and a literal after an
                // operand or an arithmetic operator (index + 1 >= x.Length), are not read as a minimum (P5-78: both are
                // read now, below). MEASURED (P5-76, the P5-74 GenericEndOf limit): a CheckP5NN call whose condition
                // holds a type argument list followed by a name (x is Dictionary<string, int> map) is split at the comma
                // inside it, its three arguments do not map, so its message is read empty and the every-message-read pin
                // flags it (planted). Oracle 16 carries a P5-76 sentence with the two runs. Planted copies: each is
                // flagged by the P5-76 problem it names (which pass on the real sources), the P5-58 and P5-60 problems
                // still passing.
                void CheckP576(bool condition, string name) => check(condition, "P5-76 probe follow-ups: " + name);
                static string HereP576Problems(string here)
                {
                    var problems = new List<string>();
                    var words = Words(here);
                    if (!words.Contains("The P5-74 runs are cited: red " + "48034797763 (", StringComparison.Ordinal)
                        || !words.Contains("green " + "48038077739 (9/9 jobs)", StringComparison.Ordinal))
                        problems.Add("the P5-74 runs (red 48034797763, green 48038077739) are not cited in the P5-76 comment");
                    if (!words.Contains("LIMIT (stated, " + "P5-76): a Count(predicate) call", StringComparison.Ordinal))
                        problems.Add("the P5-76 LIMIT of the minimum read (a Count(predicate) call, a literal after an operand) "
                            + "is not stated");
                    if (!words.Contains("MEASURED (" + "P5-76, the P5-74 GenericEndOf limit)", StringComparison.Ordinal))
                        problems.Add("the measured GenericEndOf reading (a type argument list followed by a name) is not stated");
                    return string.Join("; ", problems);
                }
                static string RealProbeP576Problems(string cliText)
                {
                    var problems = new List<string>();
                    var oracle = OracleOf(cliText);
                    if (!oracle.Contains("P5-76: ", StringComparison.Ordinal))
                        problems.Add("oracle 16 has no P5-76 sentence");
                    else if (!oracle.Contains("(red 48034797763, green 48038077739)", StringComparison.Ordinal))
                        problems.Add("oracle 16's P5-76 sentence does not cite the P5-74 runs (red 48034797763, green 48038077739)");
                    return string.Join("; ", problems);
                }
                // P5-76: the P5-74 same-gate copy read through a given attempt reader: its shared anchor occurs once and
                // the copy reads one attempt more, the planted one among them (P5-78: the last real attempt's gate and
                // date, the highest relay + 1, planted through WithAttempt).
                static string SameGateProblems(string cliText, Func<string, (string Gate, int Relay, string Date)[]> attemptsOf)
                {
                    var problems = new List<string>();
                    var before = attemptsOf(cliText);
                    var lastReal = before.Length == 0 ? (Gate: "", Relay: 0, Date: "") : before[^1];
                    var nextRelay = before.Length == 0 ? 0 : before.Max(attempt => attempt.Relay) + 1;
                    var (planted, anchors) = WithAttempt(cliText, "        // UNREACHABLE AGAIN (P5-" + lastReal.Gate + "): relay"
                        + nextRelay.ToString(CultureInfo.InvariantCulture) + " on " + lastReal.Date
                        + ": a planted second attempt; tag unread.\n");
                    if (anchors != 1)
                        problems.Add("the shared plant anchor 'github.com 403; tag unread.' occurs "
                            + anchors.ToString(CultureInfo.InvariantCulture) + " times, not once");
                    var after = attemptsOf(planted);
                    if (before.Length == 0 || after.Length != before.Length + 1
                        || !after.Contains((lastReal.Gate, nextRelay, lastReal.Date)))
                        problems.Add("the planted same-gate attempt (P5-" + lastReal.Gate + " relay"
                            + nextRelay.ToString(CultureInfo.InvariantCulture) + ") is not read: "
                            + before.Length.ToString(CultureInfo.InvariantCulture) + " attempts before the plant, "
                            + after.Length.ToString(CultureInfo.InvariantCulture) + " after");
                    if (RealProbeP570Problems(planted).Length > 0)
                        problems.Add("the same-gate copy does not pass RealProbeP570Problems: " + RealProbeP570Problems(planted));
                    return string.Join("; ", problems);
                }
                CheckP576(HereP576Problems(hereText).Length == 0,
                    "the P5-76 comment cites the P5-74 runs and states the minimum-read LIMIT and the measured GenericEndOf "
                    + "reading | " + HereP576Problems(hereText));
                CheckP576(RealProbeP576Problems(cliSource).Length == 0,
                    "SkillListTests.cs oracle 16 has a P5-76 sentence citing the P5-74 runs | " + RealProbeP576Problems(cliSource));
                CheckP576(SameGateProblems(cliSource, text => DatedLinesOf(text).Attempts).Length == 0,
                    "the P5-74 same-gate copy's anchor occurs once and DatedLinesOf reads its planted P5-66 attempt | "
                    + SameGateProblems(cliSource, text => DatedLinesOf(text).Attempts));
                var p576Dropping = SameGateProblems(cliSource,
                    text => DatedLinesOf(text).Attempts.DistinctBy(attempt => attempt.Gate).ToArray());
                CheckP576(p576Dropping.Contains("is not read", StringComparison.Ordinal),
                    "self-test: a reader dropping a second attempt under one gate is flagged by the same-gate count | "
                    + p576Dropping);
                var p576DeclarationAnchor = "                void CheckP576(" + "bool condition, string name)";
                var p576Named = hereText.Replace(p576DeclarationAnchor,
                    "                CheckP576(x is Dictionary<string, int> map && map.Count == 0, \"a typed message\");\n"
                    + p576DeclarationAnchor, StringComparison.Ordinal);
                var p576NamedMessages = CheckMessagesOf(p576Named, "CheckP576").Select(call => call.Message).ToArray();
                var p576RealMessages = CheckMessagesOf(hereText, "CheckP576").Select(call => call.Message).ToArray();
                CheckP576(AnchorCount(hereText, p576DeclarationAnchor) == 1 && p576NamedMessages.Length == p576RealMessages.Length + 1
                    && p576NamedMessages.Count(message => message.Length == 0) == 1 && !p576NamedMessages.Contains("\"a typed message\"")
                    && HereP572Problems(p576Named).Contains("not read", StringComparison.Ordinal),
                    "self-test (measured): a CheckP576 call planted with a type argument list followed by a name is read with "
                    + "an empty message and flagged unread | "
                    + string.Join(" / ", p576NamedMessages.Select(message => "'" + message + "'")) + " | " + HereP572Problems(p576Named));
                var p576Plants =
                    new (string Label, bool InHere, string From, string To, Func<string, string, string> Problems, string Expect)[]
                {
                    ("the P5-74 red run uncited", true, "red " + "48034797763 (", "red 4803479776x (",
                        (c, h) => HereP576Problems(h), "P5-74 runs"),
                    ("the P5-74 green run uncited", true, "green " + "48038077739 (9/9", "green 4803807773x (9/9",
                        (c, h) => HereP576Problems(h), "P5-74 runs"),
                    ("the minimum-read limit unstated", true, "LIMIT (stated, " + "P5-76)", "LIMIT (P5-7x)",
                        (c, h) => HereP576Problems(h), "LIMIT of the minimum read"),
                    ("the GenericEndOf reading unstated", true, "MEASURED (" + "P5-76,", "MEASURED (P5-7x,",
                        (c, h) => HereP576Problems(h), "measured GenericEndOf"),
                    ("a hand-kept minimum 3 > Length", true, "if (attempts.Length == 0 " + "||", "if (3 > attempts.Length ||",
                        (c, h) => HereP572Problems(h), "hand-kept minimum"),
                    ("a hand-kept minimum Count() < 3", true, "if (attempts.Length == 0 " + "||", "if (attempts.Count() < 3 ||",
                        (c, h) => HereP572Problems(h), "hand-kept minimum"),
                    ("a hand-kept minimum 2 >= Count", true, "if (attempts.Length == 0 " + "||", "if (2 >= attempts.Count ||",
                        (c, h) => HereP572Problems(h), "hand-kept minimum"),
                    ("a hand-kept minimum in DatedLinesOf", true, "return (labels.Length, " + "split, attempts);",
                        "return (labels.Length < 3 ? 0 : labels.Length, split, attempts);",
                        (c, h) => HereP572Problems(h), "hand-kept minimum"),
                    ("a doubled same-gate anchor", false, "gave 403; " + "tag unread.\n", "gave 403, github.com 403; tag unread.\n",
                        (c, h) => SameGateProblems(c, text => DatedLinesOf(text).Attempts), "not once"),
                    ("oracle 16 without a P5-76 sentence", false, "//      P5-76: ", "//      P5-7v: ",
                        (c, h) => RealProbeP576Problems(c), "no P5-76 sentence"),
                    ("oracle 16 with another green run", false, "green " + "48038077739)", "green 48038077730)",
                        (c, h) => RealProbeP576Problems(c), "P5-74 runs"),
                };
                var p576Counts = p576Plants
                    .Where(plant => AnchorCount(plant.InHere ? hereText : cliSource, plant.From) != 1)
                    .Select(plant => plant.Label).ToArray();
                CheckP576(p576Counts.Length == 0,
                    "every P5-76 plant anchor occurs exactly once in the source it plants | not once: "
                    + string.Join(", ", p576Counts));
                foreach (var (label, inHere, plantFrom, plantTo, problemsOf, expect) in p576Plants)
                {
                    var plantedCli = inHere ? cliSource : cliSource.Replace(plantFrom, plantTo, StringComparison.Ordinal);
                    var plantedHere = inHere ? hereText.Replace(plantFrom, plantTo, StringComparison.Ordinal) : hereText;
                    var changed = plantedCli != cliSource || plantedHere != hereText;
                    var flagged = problemsOf(plantedCli, plantedHere).Contains(expect, StringComparison.Ordinal)
                        && problemsOf(cliSource, hereText).Length == 0
                        && RealProbeProblems(plantedCli).Length == 0 && RealProbeP560Problems(plantedCli).Length == 0;
                    CheckP576(changed && flagged,
                        "self-test: a planted copy with " + label + " is flagged by its own problem (" + expect + "), passing on "
                        + "the real sources | " + problemsOf(plantedCli, plantedHere)
                        + " | P5-58: " + RealProbeProblems(plantedCli) + " | P5-60: " + RealProbeP560Problems(plantedCli));
                }
                // P5-78: section 16's probe follow-ups after P5-76. The P5-76 runs are cited: red 48200991760 (core and
                // core-windows failed on the new P5-76 pins), diagnostic 48203933435 and green 48206416608 (9/9 jobs).
                // The hand-kept-minimum pin reads a Count(predicate) call as a Length, and a literal after an operand or
                // an arithmetic operator on the left (x + 3 > y.Length), so the P5-76 LIMIT is lifted (planted); the
                // DatedLinesOf line-end check keeps its 1 on the Length side for that (its old form is flagged, planted).
                // SameGateProblems derives its planted attempt from the last real one (its gate and date, the highest
                // relay + 1), so a real attempt that already holds the old hard-coded relay375 passes (planted
                // collision). The P5-72 fourth-attempt, P5-74 same-gate and P5-76 copies plant their attempt line
                // through one helper, WithAttempt, the one holder of the shared anchor (a second Replace on it is
                // flagged, planted). MEASURED (P5-78): a CheckP5NN call whose condition holds a type argument list
                // followed by a name with no comma inside (x is List<int> list) is read with its message (planted).
                // The P5-76 'a typed message' clause is checked against the form CheckMessagesOf returns for a read
                // call, the quoted literal as written (premise corrected: the form already matched; the clause was
                // vacuous only because the typed call is never read; an unquoted clause is flagged, planted). Oracle 16
                // carries a P5-78 sentence with the three runs. Planted copies: each is flagged by the P5-78 problem it
                // names (which pass on the real sources), the P5-58 and P5-60 problems still passing.
                void CheckP578(bool condition, string name) => check(condition, "P5-78 probe follow-ups: " + name);
                static string HereP578Problems(string here)
                {
                    var problems = new List<string>();
                    var words = Words(here);
                    if (!words.Contains("The P5-76 runs are cited: red " + "48200991760 (", StringComparison.Ordinal)
                        || !words.Contains("diagnostic " + "48203933435 and green " + "48206416608 (9/9 jobs)", StringComparison.Ordinal))
                        problems.Add("the P5-76 runs (red 48200991760, diagnostic 48203933435, green 48206416608) are not cited in "
                            + "the P5-78 comment");
                    if (!words.Contains("MEASURED (" + "P5-78): a CheckP5NN call", StringComparison.Ordinal))
                        problems.Add("the measured comma-free GenericEndOf reading (x is List<int> list) is not stated");
                    var sameGateBody = DeadlineSourceScan.CommentsBlanked(LocalBodyOf(here, "static string SameGate"
                        + "Problems(string cliText, Func<string, (string Gate, int Relay, string Date)[]> attemptsOf)"));
                    if (!sameGateBody.Contains(".Max(attempt => attempt." + "Relay) + 1", StringComparison.Ordinal)
                        || sameGateBody.Contains("relay3" + "75", StringComparison.Ordinal))
                        problems.Add("SameGateProblems does not derive its planted relay from the last real attempt (the highest "
                            + "relay + 1)");
                    var helperBody = LocalBodyOf(here, "static (string Planted, int Anchors) With"
                        + "Attempt(string cliText, string attemptLine)");
                    var anchorCode = "\"github.com 403; \" + \"tag unread.\\n\"";
                    if (AnchorCount(here, anchorCode) != 1 || !helperBody.Contains(anchorCode, StringComparison.Ordinal))
                        problems.Add("the shared plant anchor is not held by WithAttempt alone: "
                            + AnchorCount(here, anchorCode).ToString(CultureInfo.InvariantCulture) + " occurrences");
                    var clause = System.Text.RegularExpressions.Regex.Match(here,
                        @"!p576NamedMessages\.Contains\(""((?:[^""\\]|\\.)*)""\)");
                    var clauseForm = clause.Groups[1].Value.Replace("\\\"", "\"", StringComparison.Ordinal);
                    var typedAnchor = "                void CheckP576(" + "bool condition, string name)";
                    var typedRead = CheckMessagesOf(here.Replace(typedAnchor, "                CheckP576(true, \"a typed message\");\n"
                        + typedAnchor, StringComparison.Ordinal), "CheckP576").Select(call => call.Message).ToArray();
                    if (!clause.Success || !typedRead.Contains(clauseForm))
                        problems.Add("the P5-76 'a typed message' clause does not check the form CheckMessagesOf returns (the "
                            + "quoted literal): " + clauseForm);
                    return string.Join("; ", problems);
                }
                static string RealProbeP578Problems(string cliText)
                {
                    var problems = new List<string>();
                    var oracle = OracleOf(cliText);
                    if (!oracle.Contains("P5-78: ", StringComparison.Ordinal))
                        problems.Add("oracle 16 has no P5-78 sentence");
                    else if (!oracle.Contains("(red 48200991760, diagnostic 48203933435, green 48206416608)", StringComparison.Ordinal))
                        problems.Add("oracle 16's P5-78 sentence does not cite the P5-76 runs (red 48200991760, diagnostic "
                            + "48203933435, green 48206416608)");
                    return string.Join("; ", problems);
                }
                // P5-78: the one holder of the shared plant anchor, the line end 'github.com 403; tag unread.': the copy
                // with the given attempt line after it, and how often the anchor occurs.
                static (string Planted, int Anchors) WithAttempt(string cliText, string attemptLine)
                {
                    var anchor = "github.com 403; " + "tag unread.\n";
                    return (cliText.Replace(anchor, anchor + attemptLine, StringComparison.Ordinal), AnchorCount(cliText, anchor));
                }
                CheckP578(HereP578Problems(hereText).Length == 0,
                    "the P5-78 comment cites the P5-76 runs and states the measured comma-free reading, SameGateProblems derives "
                    + "its relay, WithAttempt alone holds the shared anchor and the typed-message clause reads the returned form | "
                    + HereP578Problems(hereText));
                CheckP578(RealProbeP578Problems(cliSource).Length == 0,
                    "SkillListTests.cs oracle 16 has a P5-78 sentence citing the P5-76 runs | " + RealProbeP578Problems(cliSource));
                var p578Collided = cliSource.Replace("relay374 on " + "2026-12-06", "relay375 on 2026-12-06", StringComparison.Ordinal);
                CheckP578(p578Collided != cliSource && RealProbeP570Problems(p578Collided).Length == 0
                    && SameGateProblems(p578Collided, text => DatedLinesOf(text).Attempts).Length == 0,
                    "self-test: a copy whose last real attempt holds relay375 (the old hard-coded plant) passes the same-gate "
                    + "count, its plant derived as relay376 | " + SameGateProblems(p578Collided, text => DatedLinesOf(text).Attempts));
                var p578DeclarationAnchor = "                void CheckP578(" + "bool condition, string name)";
                var p578Listed = hereText.Replace(p578DeclarationAnchor,
                    "                CheckP578(x is List<int> list && list.Count == 0, \"a list message\");\n"
                    + p578DeclarationAnchor, StringComparison.Ordinal);
                var p578ListedMessages = CheckMessagesOf(p578Listed, "CheckP578").Select(call => call.Message).ToArray();
                var p578RealMessages = CheckMessagesOf(hereText, "CheckP578").Select(call => call.Message).ToArray();
                CheckP578(AnchorCount(hereText, p578DeclarationAnchor) == 1 && p578ListedMessages.Length == p578RealMessages.Length + 1
                    && p578ListedMessages.Contains("\"a list message\"")
                    && !HereP572Problems(p578Listed).Contains("not read", StringComparison.Ordinal),
                    "self-test (measured): a CheckP578 call planted with a type argument list followed by a name and no comma "
                    + "inside (x is List<int> list) is read with its message | "
                    + string.Join(" / ", p578ListedMessages.Select(message => "'" + message + "'")));
                var p578Plants =
                    new (string Label, bool InHere, string From, string To, Func<string, string, string> Problems, string Expect)[]
                {
                    ("the P5-76 red run uncited", true, "red " + "48200991760 (", "red 4820099176x (",
                        (c, h) => HereP578Problems(h), "P5-76 runs"),
                    ("the P5-76 diagnostic run uncited", true, "diagnostic " + "48203933435 and", "diagnostic 4820393343x and",
                        (c, h) => HereP578Problems(h), "P5-76 runs"),
                    ("the P5-76 green run uncited", true, "green " + "48206416608 (9/9", "green 4820641660x (9/9",
                        (c, h) => HereP578Problems(h), "P5-76 runs"),
                    ("the comma-free reading unstated", true, "MEASURED (" + "P5-78)", "MEASURED (P5-7x)",
                        (c, h) => HereP578Problems(h), "comma-free"),
                    ("a hand-kept minimum Count(predicate) < 3", true, "if (attempts.Length == 0 " + "||",
                        "if (attempts.Count(attempt => attempt.Relay > 0) < 3 ||", (c, h) => HereP572Problems(h), "hand-kept minimum"),
                    ("a hand-kept minimum labels + 3 > Length", true, "if (attempts.Length == 0 " + "||",
                        "if (labels + 3 > attempts.Length ||", (c, h) => HereP572Problems(h), "hand-kept minimum"),
                    ("the DatedLinesOf line-end check as index + 1", true, "index >= lines.Length " + "- 1",
                        "index + 1 >= lines.Length", (c, h) => HereP572Problems(h), "hand-kept minimum"),
                    ("a hard-coded same-gate relay", true, ".Max(attempt => attempt.Relay) " + "+ 1",
                        ".Max(attempt => attempt.Relay) * 0 + 375", (c, h) => HereP578Problems(h), "derive its planted relay"),
                    ("a second Replace on the shared anchor", true, p578DeclarationAnchor,
                        "                var p578Inline = cliSource.Replace(\"github.com 403; \" + \"tag unread.\\n\", \"\", "
                        + "StringComparison.Ordinal);\n" + p578DeclarationAnchor, (c, h) => HereP578Problems(h), "WithAttempt alone"),
                    ("the typed-message clause unquoted", true, "!p576NamedMessages.Contains(\"\\\"a typed " + "message\\\"\")",
                        "!p576NamedMessages.Contains(\"a typed message\")", (c, h) => HereP578Problems(h), "typed message"),
                    ("oracle 16 without a P5-78 sentence", false, "//      P5-78: ", "//      P5-7z: ",
                        (c, h) => RealProbeP578Problems(c), "no P5-78 sentence"),
                    ("oracle 16 with another green run", false, "green " + "48206416608)", "green 48206416600)",
                        (c, h) => RealProbeP578Problems(c), "P5-76 runs"),
                };
                var p578Counts = p578Plants
                    .Where(plant => AnchorCount(plant.InHere ? hereText : cliSource, plant.From) != 1)
                    .Select(plant => plant.Label).ToArray();
                CheckP578(p578Counts.Length == 0,
                    "every P5-78 plant anchor occurs exactly once in the source it plants | not once: "
                    + string.Join(", ", p578Counts));
                foreach (var (label, inHere, plantFrom, plantTo, problemsOf, expect) in p578Plants)
                {
                    var plantedCli = inHere ? cliSource : cliSource.Replace(plantFrom, plantTo, StringComparison.Ordinal);
                    var plantedHere = inHere ? hereText.Replace(plantFrom, plantTo, StringComparison.Ordinal) : hereText;
                    var changed = plantedCli != cliSource || plantedHere != hereText;
                    var flagged = problemsOf(plantedCli, plantedHere).Contains(expect, StringComparison.Ordinal)
                        && problemsOf(cliSource, hereText).Length == 0
                        && RealProbeProblems(plantedCli).Length == 0 && RealProbeP560Problems(plantedCli).Length == 0;
                    CheckP578(changed && flagged,
                        "self-test: a planted copy with " + label + " is flagged by its own problem (" + expect + "), passing on "
                        + "the real sources | " + problemsOf(plantedCli, plantedHere)
                        + " | P5-58: " + RealProbeProblems(plantedCli) + " | P5-60: " + RealProbeP560Problems(plantedCli));
                }
                // P5-80: section 16's probe follow-ups after P5-78. The P5-78 runs are cited: red 48368200185 (core and
                // core-windows failed on the new P5-78 pins) and green 48370441162 (9/9 jobs). The hand-kept-minimum pin is
                // read by one helper, HandKeptMinimum, which also reads the mirror forms, a literal on the right after an
                // operand (y.Length < x + 3; planted) and a literal on the left before one (3 + x > y.Length; self-test),
                // and a Count(predicate) at any depth of nested parentheses (a balancing group; two levels planted).
                // HereP580Problems runs it on RealProbeP568Problems too, whose line-end check now keeps its 1 on the Length
                // side, as DatedLinesOf does, with == (its old index + 1 form is flagged, planted). The p578Collided copy is
                // run against HardCodedSameGateProblems, the old hard-coded relay375 plant kept as a mutant: the real source
                // passes that mutant, the collided copy fails it (the planted relay375 does not ascend past the real one)
                // and passes the derived SameGateProblems, so the collision plant reaches behaviour, not text only (shown).
                // Oracle 16 carries a P5-80 sentence with the two runs. Planted copies: each is flagged by the P5-80 problem
                // it names (which pass on the real sources), the P5-58 and P5-60 problems still passing.
                void CheckP580(bool condition, string name) => check(condition, "P5-80 probe follow-ups: " + name);
                // P5-80: a comparison of a Length, a Count, a Count() or a Count(predicate) with a literal other than 0,
                // on a code mask: the literal right after the operator, on the left, or on either side across an operand.
                static bool HandKeptMinimum(string mask)
                {
                    var counted = @"(?:\.Length|\.Count\b(?:\s*\((?>[^()]+|\((?<depth>)|\)(?<-depth>))*(?(depth)(?!))\))?)";
                    var compared = @"\s*(?:<=?|>=?|==|!=)\s*";
                    var operands = @"(?:[\w.\[\]]+\s*[+\-*/%]\s*)";
                    return new[]
                    {
                        counted + compared + @"(?!0\b)\d",
                        @"(?<![\w.])(?!0\b)\d+" + compared + @"[\w.\[\]]*" + counted,
                        counted + compared + operands + @"+(?!0\b)\d+\b",
                        @"(?<![\w.])(?!0\b)\d+\s*[+\-*/%]\s*" + operands + @"*[\w.\[\]]+" + compared + @"[\w.\[\]]*" + counted,
                    }.Any(pattern => System.Text.RegularExpressions.Regex.IsMatch(mask, pattern));
                }
                static string HereP580Problems(string here)
                {
                    var problems = new List<string>();
                    var words = Words(here);
                    if (!words.Contains("The P5-78 runs are cited: red " + "48368200185 (", StringComparison.Ordinal)
                        || !words.Contains("green " + "48370441162 (9/9 jobs)", StringComparison.Ordinal))
                        problems.Add("the P5-78 runs (red 48368200185, green 48370441162) are not cited in the P5-80 comment");
                    var p568Body = DeadlineSourceScan.CommentsBlanked(
                        LocalBodyOf(here, "static string RealProbeP568" + "Problems(string cliText)"));
                    if (p568Body.Length == 0 || HandKeptMinimum(DeadlineSourceScan.CodeMask(p568Body)))
                        problems.Add("RealProbeP568Problems keeps a hand-kept minimum in its line-end check (or is not found)");
                    return string.Join("; ", problems);
                }
                static string RealProbeP580Problems(string cliText)
                {
                    var problems = new List<string>();
                    var oracle = OracleOf(cliText);
                    if (!oracle.Contains("P5-80: ", StringComparison.Ordinal))
                        problems.Add("oracle 16 has no P5-80 sentence");
                    else if (!oracle.Contains("(red 48368200185, green 48370441162)", StringComparison.Ordinal))
                        problems.Add("oracle 16's P5-80 sentence does not cite the P5-78 runs (red 48368200185, green 48370441162)");
                    return string.Join("; ", problems);
                }
                // P5-80: the old hard-coded same-gate plant (P5-66 relay375 on 2026-12-06), kept as a mutant only: the
                // planted attempt is read, and the planted copy passes RealProbeP570Problems.
                static string HardCodedSameGateProblems(string cliText)
                {
                    var problems = new List<string>();
                    var (planted, anchors) = WithAttempt(cliText,
                        "        // UNREACHABLE AGAIN (P5-66): relay" + "375 on 2026-12-06: a planted second attempt; tag unread.\n");
                    var before = DatedLinesOf(cliText).Attempts;
                    var after = DatedLinesOf(planted).Attempts;
                    if (anchors != 1 || after.Length != before.Length + 1 || !after.Contains(("66", 375, "2026-12-06")))
                        problems.Add("the hard-coded P5-66 relay375 attempt is not read");
                    if (RealProbeP570Problems(planted).Length > 0)
                        problems.Add("the hard-coded plant fails RealProbeP570Problems: " + RealProbeP570Problems(planted));
                    return string.Join("; ", problems);
                }
                CheckP580(HereP580Problems(hereText).Length == 0,
                    "the P5-80 comment cites the P5-78 runs and RealProbeP568Problems keeps no hand-kept minimum | "
                    + HereP580Problems(hereText));
                CheckP580(RealProbeP580Problems(cliSource).Length == 0,
                    "SkillListTests.cs oracle 16 has a P5-80 sentence citing the P5-78 runs | " + RealProbeP580Problems(cliSource));
                var p580Forms = new[]
                {
                    (Text: "y.Length < x + 3", Minimum: true), (Text: "3 + x > y.Length", Minimum: true),
                    (Text: "x.Count(a => f(g(a))) < 3", Minimum: true), (Text: "x.Count(a => f(g(h(a)))) >= 2", Minimum: true),
                    (Text: "index + 1 >= lines.Length", Minimum: true), (Text: "index == lines.Length" + " - 1", Minimum: false),
                    (Text: "index >= lines.Length" + " - 1", Minimum: false), (Text: "x.Count(a => f(g(a))) == 0", Minimum: false),
                    (Text: "y.Length < x + 0", Minimum: false), (Text: "y.Length < x || z.Skip(1)", Minimum: false),
                };
                var p580Misread = p580Forms.Where(form => HandKeptMinimum(form.Text) != form.Minimum)
                    .Select(form => form.Text + (form.Minimum ? " (a minimum)" : " (no minimum)")).ToArray();
                CheckP580(p580Misread.Length == 0,
                    "self-test: HandKeptMinimum reads the mirror form and a Count(predicate) nested two and three levels deep "
                    + "as minimums, and the line-end forms with the 1 on the Length side as none | misread: "
                    + string.Join(", ", p580Misread));
                CheckP580(HardCodedSameGateProblems(cliSource).Length == 0
                    && HardCodedSameGateProblems(p578Collided).Contains("fails RealProbeP570Problems", StringComparison.Ordinal)
                    && SameGateProblems(p578Collided, text => DatedLinesOf(text).Attempts).Length == 0,
                    "self-test: the p578Collided copy fails the old hard-coded relay375 plant (a mutant that passes on the real "
                    + "source) and passes the derived SameGateProblems | real: " + HardCodedSameGateProblems(cliSource)
                    + " | collided: " + HardCodedSameGateProblems(p578Collided));
                var p580Plants =
                    new (string Label, bool InHere, string From, string To, Func<string, string, string> Problems, string Expect)[]
                {
                    ("the P5-78 red run uncited", true, "red " + "48368200185 (", "red 4836820018x (",
                        (c, h) => HereP580Problems(h), "P5-78 runs"),
                    ("the P5-78 green run uncited", true, "green " + "48370441162 (9/9", "green 4837044116x (9/9",
                        (c, h) => HereP580Problems(h), "P5-78 runs"),
                    ("a hand-kept minimum in the mirror form", true, "if (attempts.Length == 0 " + "||",
                        "if (attempts.Length < labels + 3 ||", (c, h) => HereP572Problems(h), "hand-kept minimum"),
                    ("a hand-kept minimum Count(predicate) two levels deep", true, "if (attempts.Length == 0 " + "||",
                        "if (attempts.Count(attempt => attempt.Gate.Equals(attempt.Date.Substring(0, 2))) < 3 ||",
                        (c, h) => HereP572Problems(h), "hand-kept minimum"),
                    ("the RealProbeP568Problems line-end check as index + 1", true, "index == lines.Length " + "- 1",
                        "index + 1 >= lines.Length", (c, h) => HereP580Problems(h), "RealProbeP568Problems keeps"),
                    ("oracle 16 without a P5-80 sentence", false, "//      P5-80: ", "//      P5-8z: ",
                        (c, h) => RealProbeP580Problems(c), "no P5-80 sentence"),
                    ("oracle 16 with another green run", false, "green " + "48370441162)", "green 48370441160)",
                        (c, h) => RealProbeP580Problems(c), "P5-78 runs"),
                };
                var p580Counts = p580Plants
                    .Where(plant => AnchorCount(plant.InHere ? hereText : cliSource, plant.From) != 1)
                    .Select(plant => plant.Label).ToArray();
                CheckP580(p580Counts.Length == 0,
                    "every P5-80 plant anchor occurs exactly once in the source it plants | not once: "
                    + string.Join(", ", p580Counts));
                foreach (var (label, inHere, plantFrom, plantTo, problemsOf, expect) in p580Plants)
                {
                    var plantedCli = inHere ? cliSource : cliSource.Replace(plantFrom, plantTo, StringComparison.Ordinal);
                    var plantedHere = inHere ? hereText.Replace(plantFrom, plantTo, StringComparison.Ordinal) : hereText;
                    var changed = plantedCli != cliSource || plantedHere != hereText;
                    var flagged = problemsOf(plantedCli, plantedHere).Contains(expect, StringComparison.Ordinal)
                        && problemsOf(cliSource, hereText).Length == 0
                        && RealProbeProblems(plantedCli).Length == 0 && RealProbeP560Problems(plantedCli).Length == 0;
                    CheckP580(changed && flagged,
                        "self-test: a planted copy with " + label + " is flagged by its own problem (" + expect + "), passing on "
                        + "the real sources | " + problemsOf(plantedCli, plantedHere)
                        + " | P5-58: " + RealProbeProblems(plantedCli) + " | P5-60: " + RealProbeP560Problems(plantedCli));
                }
            }
            // P5-46: the QuoteRunWalks comment lists the four spellings it searches, each as a char literal.
            {
                var lines = hereSource.ReplaceLineEndings("\n").Split('\n');
                var at = Array.FindIndex(lines, line => line.TrimStart().StartsWith("static string[] QuoteRunWalks(string source)", StringComparison.Ordinal));
                var first = at;
                while (first > 0 && lines[first - 1].TrimStart().StartsWith("//", StringComparison.Ordinal)) first--;
                var comment = at < 0 ? "" : string.Join("\n", lines[first..at]);
                var spellings = new[] { "'\"'", "'\\\"'", "'\\x22'", "'\\u0022'" };
                Check(comment.Contains("P5-44: the no-own-lexer check", StringComparison.Ordinal) && spellings.All(spelling => comment.Contains(spelling, StringComparison.Ordinal)),
                    "P5-46: the QuoteRunWalks comment lists the four spellings " + string.Join(" ", spellings) + " | missing: "
                    + string.Join(" ", spellings.Where(spelling => !comment.Contains(spelling, StringComparison.Ordinal))) + " | " + Short(comment));
            }
            // P5-46: section 16's PipeProbe sends its second chunk behind a gate (a SemaphoreSlim, no sleep) and pins which
            // drain state opened it; the zero-timeout case's measured outcome is a passing check's name.
            {
                var cli = thereSource.ReplaceLineEndings("\n");
                var probe = DeadlineSourceScan.MemberBody(cli, "PipeProbe(Func<Task, MemoryStream, int, (byte[] Out, bool Copied)> drain)", raw: true) ?? "";
                Check(probe.Contains("new SemaphoreSlim(", StringComparison.Ordinal) && !probe.Contains("Sleep(", StringComparison.Ordinal)
                    && cli.Contains("\"P5-46: the PipeProbe gate opened on the drain's state", StringComparison.Ordinal)
                    && cli.Contains("\"P5-46: the zero-timeout case's \" + outcome", StringComparison.Ordinal),
                    "P5-46: SkillListTests.cs PipeProbe gates its second chunk with a SemaphoreSlim (no sleep) and pins the drain state that opened it; the zero-timeout outcome is a passing check's name | PipeProbe "
                    + Short(probe));
            }
            // P5-48: section 16's PipeProbe watch waits in bounded steps (drainer.Join of 1 ms, no busy Thread.Yield loop)
            // and counts a WaitSleepJoin sighting as blocked only after a settle window in which the drain neither returned
            // nor left its wait, with the residual risk stated in its body. The zero-timeout verdict has one stable name
            // (no measured value in it), the outcome and the exit code are separate passing lines, and the killed branch
            // checks what RawChild's own return does not imply: the child process is gone and its stderr was read to the
            // end and is bounded.
            {
                var cli = thereSource.ReplaceLineEndings("\n");
                var probe = DeadlineSourceScan.MemberBody(cli, "PipeProbe(Func<Task, MemoryStream, int, (byte[] Out, bool Copied)> drain)", raw: true) ?? "";
                CheckP548(probe.Length > 0 && !probe.Contains("Thread.Yield(", StringComparison.Ordinal) && probe.Contains("drainer.Join(1)", StringComparison.Ordinal)
                    && probe.Contains("drainer.Join(SettleMilliseconds)", StringComparison.Ordinal) && probe.Contains("RISK (stated, P5-48)", StringComparison.Ordinal),
                    "SkillListTests.cs PipeProbe waits in bounded Join steps (no busy Thread.Yield loop), settles a WaitSleepJoin sighting before calling it blocked and states its residual risk | PipeProbe "
                    + Short(probe));
                var stableName = "\"P5-48: the zero-timeout case ends in one of its two outcomes with that outcome's exit code\",";
                var exitLine = "\"P5-48: the zero-timeout case's exit code, recorded: \" + ";
                var goneLine = "\"P5-48: after the zero-timeout case the child process is gone and its stderr was read to the end and is bounded";
                CheckP548(cli.Contains(stableName, StringComparison.Ordinal) && cli.Contains(exitLine, StringComparison.Ordinal) && cli.Contains(goneLine, StringComparison.Ordinal)
                    && cli.Contains("\"P5-46: the zero-timeout case's \" + outcome,", StringComparison.Ordinal),
                    "SkillListTests.cs names the zero-timeout verdict with one literal (stable across runs), records the outcome and the exit code in separate passing lines and checks the killed child is gone with its stderr bounded");
            }
            // P5-48: the comment above CliWalks states the Walks.Length > 0 coupling to StripComments and why it is kept.
            {
                var lines = hereSource.ReplaceLineEndings("\n").Split('\n');
                var at = Array.FindIndex(lines, line => line.TrimStart().StartsWith("static (string[] Walks, string[] Outside, int First, int Last) CliWalks(string source)", StringComparison.Ordinal));
                var first = at;
                while (first > 0 && lines[first - 1].TrimStart().StartsWith("//", StringComparison.Ordinal)) first--;
                var comment = at < 0 ? "" : string.Join("\n", lines[first..at]);
                CheckP548(comment.Contains("Walks.Length > 0", StringComparison.Ordinal) && comment.Contains("P5-48: COUPLING (stated, kept)", StringComparison.Ordinal)
                    && comment.Contains("StripComments", StringComparison.Ordinal),
                    "the CliWalks comment states its Walks.Length > 0 coupling to StripComments and why it is kept (not relaxed to >= 0) | " + Short(comment));
            }
            // P5-38 mutant self-test: a copy of tests/cli/SkillListTests.cs whose section-16 builder grew by one line (the
            // terminating ';' moved to an added `+ "..."` line) must fail the pin, for the Sidecar and for the Manifest.
            // P5-40: Grown takes the file and the method; the builder is looked up inside that method's Span only.
            static string Grown(string source, string method, string header)
            {
                var lines = source.ReplaceLineEndings("\n").Split('\n').ToList();
                var (start, end) = Span(source, method);
                var at = start < 0 ? -1 : lines.FindIndex(start, end - start + 1, line => line.Trim() == header);
                if (at < 0 || !lines[at + 1].TrimEnd().EndsWith(';')) return "";
                lines[at + 1] = lines[at + 1].TrimEnd()[..^1];
                lines.Insert(at + 2, "            + \"\";");
                return string.Join("\n", lines);
            }
            foreach (var header in new[] { "static string Sidecar(string code, string pack, string municipality, string note) =>", "static string Manifest(string id) =>" })
            {
                var mutant = Grown(thereSource, "AmbiguityTwiceRead", header);
                Check(mutant.Length > 0 && mutant != thereSource.ReplaceLineEndings("\n") && !Pinned(hereSource, mutant),
                    "P5-38 mutant self-test: the builder pin fails when section 16's " + header + " body grows by a line");
                // P5-40: the same mutant on the tests/mcp side: this file's Ambiguity builder grown by a line fails the pin.
                var hereMutant = Grown(hereSource, "Ambiguity", header);
                Check(hereMutant.Length > 0 && hereMutant != hereSource.ReplaceLineEndings("\n") && !Pinned(hereMutant, thereSource),
                    "P5-40 mutant self-test (tests/mcp side): the builder pin fails when Ambiguity's " + header + " body grows by a line");
            }
            // Depth (P5-40, independent of section 14): the grown mutant plus an explicit stand-in, the original header and
            // next line of section 16's builder appended outside section 16 (the role section 14's identical Manifest played
            // when red run 45485947608 failed the P5-38 self-test), passes the P5-36 header + next line pin and fails the
            // whole-body pin, for both builders; the real sources pass both pins.
            static string StandIn(string source, string method, string header)
            {
                var lines = source.ReplaceLineEndings("\n").Split('\n');
                var (start, end) = Span(source, method);
                var at = start < 0 ? -1 : Array.FindIndex(lines, start, end - start + 1, line => line.Trim() == header);
                return at < 0 ? "" : "\ninternal static class P540StandIn\n{\n" + lines[at] + "\n" + lines[at + 1] + "\n}\n";
            }
            foreach (var header in new[] { "static string Sidecar(string code, string pack, string municipality, string note) =>", "static string Manifest(string id) =>" })
            {
                var standIn = StandIn(thereSource, "AmbiguityTwiceRead", header);
                var grown = Grown(thereSource, "AmbiguityTwiceRead", header);
                var depth = grown + standIn;
                Check(standIn.Length > 0 && grown.Length > 0 && ShallowPinned(hereSource, thereSource) && Pinned(hereSource, thereSource)
                    && ShallowPinned(hereSource, depth) && !Pinned(hereSource, depth),
                    "P5-40 depth (independent of section 14): with an explicit stand-in outside section 16, the P5-36 header + next line pin passes the grown " + header + " mutant the whole-body pin refuses");
            }
            // The drift-hash provenance paragraph (above the DriftLine pins) is the same text in both files.
            static string Provenance(string source)
            {
                var lines = source.ReplaceLineEndings("\n").Split('\n').Select(line => line.Trim()).ToArray();
                var start = Array.FindIndex(lines, line => line.StartsWith("// Provenance (P5-36;", StringComparison.Ordinal));
                var end = start < 0 ? -1 : Array.FindIndex(lines, start, line => line.EndsWith("are the same on every OS.", StringComparison.Ordinal));
                return start < 0 || end < 0 ? "" : string.Join("\n", lines[start..(end + 1)]);
            }
            var provenance = Provenance(File.ReadAllText(Path.Combine(root, "tests", "mcp", "TwiceReadToolTests.cs")));
            Check(provenance.Length > 0 && provenance.Contains("45318167428", StringComparison.Ordinal)
                && provenance == Provenance(File.ReadAllText(Path.Combine(root, "tests", "cli", "SkillListTests.cs"))),
                "P5-36: the drift-hash provenance paragraph is the same text (same runs and OSes) in both files | " + Short(provenance));
            // P5-38: the paragraph was reflowed (line breaks only): its words, with the comment markers removed and runs of
            // whitespace collapsed, are still the P5-36 text, literally. P5-47: the words come from the shared
            // StdoutFailureToolTests.CommentWords (the paragraph up to the addendum line). It strips every leading '/',
            // where the P5-38 inline rule stripped one '//': the same words here, as no paragraph line starts with '///'
            // (checked), and a planted '///' line is the difference self-test.
            const string ProvenanceText = "Provenance (P5-36; this paragraph is the same in tests/cli/SkillListTests.cs and tests/mcp/TwiceReadToolTests.cs): "
                + "first pinned after the P5-34 red probe run 44911652955; both files' drift lines were re-observed byte for byte, as the prefix of their "
                + "two-drift lines, in P5-36 probe failure annotations: tests/cli on macOS in run 45316035463, tests/mcp on Linux and Windows in run "
                + "45318167428; they hash fixture bytes only, so they are the same on every OS.";
            var words = StdoutFailureToolTests.CommentWords(hereSource, "// Provenance (P5-36;", "// Provenance addendum (P5-40;");
            Check(words == ProvenanceText, "P5-38: the reflowed provenance paragraph keeps the P5-36 words exactly | " + Short(words));
            var tripleSlash = provenance.Split('\n').Count(line => line.StartsWith("///", StringComparison.Ordinal));
            var plantedSlashes = StdoutFailureToolTests.CommentWords("x\n// planted P5-47 a\n/// b\n//// c\nend\n", "// planted P5-47", "end");
            Check(tripleSlash == 0 && plantedSlashes == "planted P5-47 a b c",
                "P5-47: CommentWords strips every leading '/' (a planted '///' line gives 'b', where the P5-38 one-'//' rule kept '/b'), a difference that cannot apply to the provenance paragraph: no line starts with '///' | lines "
                + tripleSlash.ToString(CultureInfo.InvariantCulture) + " planted " + Short(plantedSlashes));
            // P5-40: the addendum below the paragraph names the P5-38 runs and states why they re-printed no drift line; it
            // is the same text in both files (the P5-36 paragraph above is unchanged).
            static string Addendum(string source)
            {
                var lines = source.ReplaceLineEndings("\n").Split('\n').Select(line => line.Trim()).ToArray();
                var start = Array.FindIndex(lines, line => line.StartsWith("// Provenance addendum (P5-40;", StringComparison.Ordinal));
                var end = start < 0 ? -1 : Array.FindIndex(lines, start, line => line.EndsWith("as passing checks print no annotation.", StringComparison.Ordinal));
                return start < 0 || end < 0 ? "" : string.Join("\n", lines[start..(end + 1)]);
            }
            var addendum = Addendum(hereSource);
            Check(addendum.Length > 0 && addendum.Contains("45485947608", StringComparison.Ordinal) && addendum.Contains("45489441146", StringComparison.Ordinal)
                && addendum == Addendum(thereSource) && Provenance(hereSource) == provenance,
                "P5-40: the provenance addendum names the P5-38 red and green runs and is the same text in both files | " + Short(addendum));
        }
        foreach (var (packId, code, municipality) in new[] { (PackA, CodeA, "Fixture Town"), (PackB, CodeB, "Fixture Town"), (DuplicateOne, DuplicateCode, "Twin Town"), (DuplicateTwo, DuplicateCode, "Twin Town") })
        {
            Directory.CreateDirectory(Path.Combine(skills, packId));
            File.WriteAllText(Path.Combine(skills, packId, "skill.json"), Manifest(packId), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(skills, packId, "jurisdiction.json"), Sidecar(code, packId, municipality, "fictitious test fixture"), new UTF8Encoding(false));
        }
        var lockPath = Path.Combine(work, "twice-read-mcp-p534", "p534m.skills.lock.json");
        File.WriteAllBytes(lockPath, SkillLockFile.Serialize(SkillLocking.Pin(skills, new[] { PackA, PackB, DuplicateOne, DuplicateTwo })));
        var packageCliDll = Path.Combine(packageCli, "Bim.Cli.dll");
        var packageMcpDll = Path.Combine(packageMcp, "Bim.Mcp.dll");
        var packageBase = packageCli + Path.DirectorySeparatorChar;

        (int Exit, string Out) Cli(string[] arguments)
        {
            var start = new ProcessStartInfo(dotnet) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = new UTF8Encoding(false) };
            start.ArgumentList.Add(packageCliDll);
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("CLI process did not start: " + dotnet);
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(120000)) { process.Kill(true); return (-1, "<timed out>"); }
            process.WaitForExit();
            Check(stderr.Result.Length == 0, "the packaged CLI " + string.Join(" ", arguments) + " writes nothing on stderr | " + Short(stderr.Result));
            var text = stdout.Result;
            if (text.EndsWith('\n')) text = text[..^1];
            if (text.EndsWith('\r')) text = text[..^1];
            return (process.ExitCode, text);
        }
        string McpProcess(string stdin)
        {
            var start = new ProcessStartInfo(dotnet)
            {
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
                StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false),
            };
            start.ArgumentList.Add(packageMcpDll);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("MCP process did not start: " + dotnet);
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            try { process.StandardInput.Write(stdin); process.StandardInput.Close(); } catch (IOException) { }
            if (!process.WaitForExit(120000)) { process.Kill(true); throw new InvalidOperationException("packaged MCP server timed out"); }
            process.WaitForExit();
            // P5-36: the packaged server writes nothing on stderr for any exchange these sections compare.
            Check(stderr.Result.Length == 0, "the packaged MCP server writes nothing on stderr | " + Short(stderr.Result));
            return stdout.Result;
        }
        var id = 4000;
        string Line(JsonObject arguments) => new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = ++id, ["method"] = "tools/call",
            ["params"] = new JsonObject { ["name"] = "jurisdiction_resolve", ["arguments"] = arguments },
        }.ToJsonString();
        static bool IsResult(JsonObject response) => response["result"] is JsonObject result && result["content"] is JsonArray && !response.ContainsKey("error");
        static string Text(JsonObject response) => response["result"]!["content"]![0]!["text"]!.GetValue<string>();
        static bool IsError(JsonObject response) => response["result"]!["isError"]!.GetValue<bool>();
        // A usage-equivalent call: JSON-RPC -32602 with the tool's usage message and no result.
        static bool IsUsage(JsonObject response) =>
            response["result"] is null && response["error"] is JsonObject error && error["code"] is JsonValue errorCode && errorCode.TryGetValue<int>(out var number) && number == -32602
            && error["message"] is JsonValue message && message.TryGetValue<string>(out var messageText) && messageText == Bim.Mcp.JurisdictionResolveTool.UsageMessage;
        JsonObject InProcess(string line, bool overridden)
        {
            var previous = AppContext.GetData("APP_CONTEXT_BASE_DIRECTORY");
            try
            {
                if (overridden) AppContext.SetData("APP_CONTEXT_BASE_DIRECTORY", packageBase);
                return call(line);
            }
            finally { if (overridden) AppContext.SetData("APP_CONTEXT_BASE_DIRECTORY", previous); }
        }
        var originalBase = AppContext.BaseDirectory;
        Check(Bim.Cli.SkillPackLookup.PackageRoot(packageMcp) == Path.GetFullPath(package), "the generated package is a package root from mcp/");
        {
            var plain = InProcess(Line(new JsonObject { ["country"] = "Fixture Country", ["municipality"] = "Fixture Town", ["lock_path"] = lockPath }), overridden: false);
            Check(IsResult(plain) && IsError(plain) && Text(plain).StartsWith("{\"status\":\"failed\",\"code\":\"" + JurisdictionCodes.SkillLockMissing + "\",\"subject\":\"xx.p534m", StringComparison.Ordinal),
                "negative control: without the base-directory override the in-process selection under lock_path is skill_lock_missing (the override is load-bearing) | " + Short(plain.ToJsonString()));
        }

        const string UsageLine = "{\"status\":\"failed\",\"code\":\"jurisdiction_resolve_usage\",\"detail\":\"usage: jurisdiction-resolve --code c | --country cc --municipality m [--lock skills.lock.json] [--allow-stub]\"}";
        // Pinned is the CLI line; Usage marks a case the tool answers with -32602 (its CLI line is then UsageLine).
        void Phase(string phase, (string Label, JsonObject Arguments, string[] CliArguments, string Pinned, bool Usage)[] cases)
        {
            var digest = TreeDigest(skills);
            var lockBytes = File.ReadAllBytes(lockPath);
            var cli = cases.Select(c => Cli(["jurisdiction-resolve", .. c.CliArguments])).ToArray();
            for (var index = 0; index < cases.Length; index++)
                Check(cli[index].Out == cases[index].Pinned && cli[index].Exit == (cases[index].Pinned.StartsWith("{\"status\":\"succeeded\"", StringComparison.Ordinal) ? 0 : 1)
                    && (!cases[index].Usage || cases[index].Pinned == UsageLine),
                    phase + ": " + cases[index].Label + ": the packaged CLI line is the pinned one | exit " + cli[index].Exit.ToString(CultureInfo.InvariantCulture) + " " + Short(cli[index].Out));
            bool Answers(JsonObject response, int index) => cases[index].Usage
                ? IsUsage(response)
                : IsResult(response) && Text(response) == cli[index].Out && Text(response) == cases[index].Pinned && IsError(response) == (cli[index].Exit != 0);
            for (var index = 0; index < cases.Length; index++)
                for (var turn = 1; turn <= 2; turn++)
                {
                    var response = InProcess(Line(cases[index].Arguments.DeepClone().AsObject()), true);
                    Check(Answers(response, index),
                        phase + ": " + cases[index].Label + " in-process call #" + turn.ToString(CultureInfo.InvariantCulture) + (cases[index].Usage ? " is -32602 with the usage message" : " text byte-equal to the CLI line and the pin, isError = (exit 1)") + " | " + Short(response.ToJsonString()));
                }
            Check(AppContext.BaseDirectory == originalBase, phase + ": AppContext.BaseDirectory is restored after the in-process calls");
            var stdin = new StringBuilder();
            var requestIds = new List<int>();
            foreach (var c in cases) for (var turn = 0; turn < 2; turn++) { stdin.Append(Line(c.Arguments.DeepClone().AsObject())).Append('\n'); requestIds.Add(id); }
            var lines = McpProcess(stdin.ToString()).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();
            Check(lines.Length == cases.Length * 2, phase + ": the packaged Bim.Mcp.dll answers " + (cases.Length * 2).ToString(CultureInfo.InvariantCulture) + " lines | " + Short(string.Join(" / ", lines)));
            for (var at = 0; at < lines.Length && at < cases.Length * 2; at++)
            {
                var index = at / 2;
                var response = JsonNode.Parse(lines[at])!.AsObject();
                Check(response["id"] is JsonValue responseId && responseId.TryGetValue<int>(out var answered) && answered == requestIds[at] && Answers(response, index),
                    phase + ": " + cases[index].Label + " packaged-server call #" + (at % 2 + 1).ToString(CultureInfo.InvariantCulture) + " answers its request id " + (cases[index].Usage ? "with -32602 and the usage message" : "with text byte-equal to the CLI line and the pin") + " | " + Short(lines[at]));
            }
            Check(TreeDigest(skills) == digest && File.ReadAllBytes(lockPath).AsSpan().SequenceEqual(lockBytes), phase + ": the skills tree and the lock are unchanged");
        }
        JsonObject Args(params (string Name, JsonNode Value)[] values)
        {
            var arguments = new JsonObject();
            foreach (var (name, value) in values) arguments[name] = value;
            arguments["lock_path"] = lockPath;
            return arguments;
        }

        // Derived from JurisdictionRegistry.SelectAny (claims ordered by code, then pack, ordinal; normalised metadata
        // subject).
        const string AmbiguousByMetadataLine = "{\"status\":\"failed\",\"code\":\"jurisdiction_ambiguous\",\"subject\":\"fixture country/fixture town\",\"detail\":\"matches xx.p534ma (xx.p534ma.pack), xx.p534mb (xx.p534mb.pack)\"}";
        const string AmbiguousByCodeLine = "{\"status\":\"failed\",\"code\":\"jurisdiction_ambiguous\",\"subject\":\"xx.p534md\",\"detail\":\"claimed by xx.p534md.one, xx.p534md.two\"}";
        const string AmbiguousDuplicateByMetadataLine = "{\"status\":\"failed\",\"code\":\"jurisdiction_ambiguous\",\"subject\":\"fixture country/twin town\",\"detail\":\"matches xx.p534md (xx.p534md.one), xx.p534md (xx.p534md.two)\"}";
        const string OverlapCodeSuccessLine = "{\"status\":\"succeeded\",\"code\":\"xx.p534ma\",\"pack\":\"xx.p534ma.pack\",\"version\":\"1.2.3\",\"stub\":false}";
        // P5-36 controls for the drifted-lock phases: --code xx.p534mb succeeds and an unclaimed code
        // is jurisdiction_unknown.
        const string OtherOverlapCodeSuccessLine = "{\"status\":\"succeeded\",\"code\":\"xx.p534mb\",\"pack\":\"xx.p534mb.pack\",\"version\":\"1.2.3\",\"stub\":false}";
        const string UnclaimedCode = "xx.p536m-unclaimed";
        // P5-38: a code that is not a jurisdiction code (two labels after the country) is jurisdiction_invalid on the valid
        // lock (JurisdictionRegistry.SelectAny), so the drift line it prints over the drifted lock comes from the load.
        const string InvalidCode = "xx.p538.bad";
        const string InvalidCodeLine = "{\"status\":\"failed\",\"code\":\"jurisdiction_invalid\",\"subject\":\"xx.p538.bad\",\"detail\":\"jurisdiction code such as ar.caba expected\"}";
        {
            var unclaimed = JurisdictionRegistry.LoadLocked(skills, lockPath).Registry?.Select(new ProjectJurisdiction(UnclaimedCode));
            Check(unclaimed?.Refusal is { } refusal && refusal.Code == JurisdictionCodes.JurisdictionUnknown && unclaimed.Claim is null,
                "P5-36 control: on the valid lock the in-process Select of the unclaimed code " + UnclaimedCode + " is jurisdiction_unknown | " + (unclaimed?.Refusal?.ToString() ?? "<no refusal>"));
        }
        Phase("valid lock", new (string, JsonObject, string[], string, bool)[]
        {
            ("ambiguous by metadata (alias overlap)", Args(("country", "Fixture Country"), ("municipality", "Fixture Town")), ["--country", "Fixture Country", "--municipality", "Fixture Town", "--lock", lockPath], AmbiguousByMetadataLine, false),
            ("ambiguous by code (claim duplicate)", Args(("code", DuplicateCode)), ["--code", DuplicateCode, "--lock", lockPath], AmbiguousByCodeLine, false),
            ("ambiguous by metadata (claim duplicate)", Args(("country", "Fixture Country"), ("municipality", "Twin Town")), ["--country", "Fixture Country", "--municipality", "Twin Town", "--lock", lockPath], AmbiguousDuplicateByMetadataLine, false),
            ("code route success on an overlapping pack", Args(("code", CodeA)), ["--code", CodeA, "--lock", lockPath], OverlapCodeSuccessLine, false),
            ("P5-36 control: code route success on the other overlapping pack", Args(("code", CodeB)), ["--code", CodeB, "--lock", lockPath], OtherOverlapCodeSuccessLine, false),
            ("P5-38 control: an invalid code", Args(("code", InvalidCode)), ["--code", InvalidCode, "--lock", lockPath], InvalidCodeLine, false),
            ("conflict: code with a mismatched country", Args(("code", CodeA), ("country", "Other Country")), ["--code", CodeA, "--country", "Other Country", "--lock", lockPath], UsageLine, true),
            ("conflict: code with a mismatched municipality", Args(("code", CodeA), ("country", "Fixture Country"), ("municipality", "Other Town")), ["--code", CodeA, "--country", "Fixture Country", "--municipality", "Other Town", "--lock", lockPath], UsageLine, true),
        });

        File.WriteAllText(Path.Combine(skills, PackA, "jurisdiction.json"), Sidecar(CodeA, PackA, "Fixture Town", "edited after pinning"), new UTF8Encoding(false));
        // The hashes are bim-skill-pack-sha256-v1 of the xx.p534ma.pack fixture bytes as pinned and as edited.
        // Provenance (P5-36; this paragraph is the same in tests/cli/SkillListTests.cs and tests/mcp/TwiceReadToolTests.cs):
        // first pinned after the P5-34 red probe run 44911652955; both files' drift lines were re-observed byte for byte, as
        // the prefix of their two-drift lines, in P5-36 probe failure annotations: tests/cli on macOS in run 45316035463,
        // tests/mcp on Linux and Windows in run 45318167428; they hash fixture bytes only, so they are the same on every OS.
        // Provenance addendum (P5-40; the same in both files): the P5-38 runs re-printed no drift line. Red run
        // 45485947608 failed only the P5-38 builder mutant self-test (tests/mcp annotations, Linux and Windows) and green
        // run 45489441146 passed every drift pin (tests/cli on Linux, Windows and macOS, tests/mcp on Linux and Windows):
        // the lines were matched byte for byte there, not re-printed, as passing checks print no annotation.
        const string DriftLine = "{\"status\":\"failed\",\"code\":\"skill_lock_drift\",\"subject\":\"xx.p534ma.pack\",\"detail\":\"pinned 1.2.3 sha256 9e32485998aa48cebc4968ac580b1d14c6c2d387badcf3984f77056ff6eda544, found 1.2.3 sha256 5175a2e01235ae2dc54392a9bd79904df5e9ea97c45d5f264e1e43cddf879f6f; an explicit lock update is required to accept it\"}";
        Phase("drifted lock", new (string, JsonObject, string[], string, bool)[]
        {
            ("selection", Args(("country", "Fixture Country"), ("municipality", "Fixture Town")), ["--country", "Fixture Country", "--municipality", "Fixture Town", "--lock", lockPath], DriftLine, false),
            // P5-36: drift refuses before selection. LoadLocked returns no registry for a drifted lock and the tool selects
            // only from a registry, so this code (jurisdiction_ambiguous on the valid lock) is the drift line; the controls
            // prove it: a code that succeeded on the valid lock (on a pack that did not drift) and a code no pack claims
            // (jurisdiction_unknown on the valid lock) are the same drift line.
            ("code selection", Args(("code", DuplicateCode)), ["--code", DuplicateCode, "--lock", lockPath], DriftLine, false),
            ("P5-36 control: a code that succeeded on the valid lock", Args(("code", CodeB)), ["--code", CodeB, "--lock", lockPath], DriftLine, false),
            ("P5-36 control: an unclaimed code", Args(("code", UnclaimedCode)), ["--code", UnclaimedCode, "--lock", lockPath], DriftLine, false),
            // P5-38: drift before validation: an invalid code (jurisdiction_invalid on the valid lock) is the drift line.
            ("P5-38: an invalid code", Args(("code", InvalidCode)), ["--code", InvalidCode, "--lock", lockPath], DriftLine, false),
        });

        // P5-36: two drifted packs. xx.p534mb.pack's sidecar note is edited after pinning too; the refusal is the first lock
        // issue in (pack id, code, detail) order (xx.p534ma.pack, the line above) with the further-issues suffix
        // (a plus sign, then "1 more lock issue(s)", in parentheses) appended to its detail
        // (JurisdictionRegistry.LockRefused).
        // The text carries the plus sign as the JSON escape \u002B (System.Text.Json's default encoder; observed by the
        // P5-36 probe runs 45316035463 and 45318167428). P5-48: this comment names the sign without the character.
        File.WriteAllText(Path.Combine(skills, PackB, "jurisdiction.json"), Sidecar(CodeB, PackB, "Fixture Town", "edited after pinning"), new UTF8Encoding(false));
        const string TwoDriftLine = "{\"status\":\"failed\",\"code\":\"skill_lock_drift\",\"subject\":\"xx.p534ma.pack\",\"detail\":\"pinned 1.2.3 sha256 9e32485998aa48cebc4968ac580b1d14c6c2d387badcf3984f77056ff6eda544, found 1.2.3 sha256 5175a2e01235ae2dc54392a9bd79904df5e9ea97c45d5f264e1e43cddf879f6f; an explicit lock update is required to accept it (\\u002B1 more lock issue(s))\"}";
        Phase("two drifted packs", new (string, JsonObject, string[], string, bool)[]
        {
            ("selection", Args(("country", "Fixture Country"), ("municipality", "Fixture Town")), ["--country", "Fixture Country", "--municipality", "Fixture Town", "--lock", lockPath], TwoDriftLine, false),
            ("code selection", Args(("code", DuplicateCode)), ["--code", DuplicateCode, "--lock", lockPath], TwoDriftLine, false),
        });

        // P5-38: the escaped plus sign is the current encoder behaviour, pinned (no encoder change without a product task).
        // The refusal detail holds a raw plus sign (byte 0x2B); the verb serializes the envelope with JsonSerializer
        // defaults (JavaScriptEncoder.Default escapes the sign as \u002B), so the tool text carries the six characters
        // \u002B and no plus sign; McpServer's envelope (UnsafeRelaxedJsonEscaping) writes that text's backslash as \\, so
        // the raw packaged server line carries \\u002B and no plus sign. Twice in process and twice on one packaged
        // server. P5-46: this comment and the later ones of this block name the sign without the character (checked above).
        {
            const string Suffix = " (+1 more lock issue(s))";
            var refusal = JurisdictionRegistry.LoadLocked(skills, lockPath).Refusal;
            Check(refusal is { } twoDrift && twoDrift.Code == JurisdictionCodes.SkillLockDrift && twoDrift.Detail.EndsWith(Suffix, StringComparison.Ordinal)
                && JsonSerializer.Serialize(Suffix) == "\" (\\u002B1 more lock issue(s))\"" && JsonSerializer.Serialize("+") == "\"\\u002B\""
                && TwoDriftLine.Contains("(\\u002B1 more", StringComparison.Ordinal) && !TwoDriftLine.Contains('+'),
                "P5-38: the two-drift detail holds a raw '+' and JsonSerializer's default encoder writes it as \\u002B (the pinned line has no '+') | " + (refusal?.ToString() ?? "<no refusal>"));
            var request = Args(("country", "Fixture Country"), ("municipality", "Fixture Town"));
            for (var turn = 1; turn <= 2; turn++)
            {
                var response = InProcess(Line(request.DeepClone().AsObject()), true);
                Check(IsResult(response) && Text(response) == TwoDriftLine && Text(response).Contains("(\\u002B1 more", StringComparison.Ordinal) && !Text(response).Contains('+'),
                    "P5-38: two drifted packs in-process call #" + turn.ToString(CultureInfo.InvariantCulture) + " text carries \\u002B, no '+' | " + Short(response.ToJsonString()));
            }
            var raw = McpProcess(Line(request.DeepClone().AsObject()) + "\n" + Line(request.DeepClone().AsObject()) + "\n")
                .Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();
            Check(raw.Length == 2 && raw.All(l => l.Contains("(\\\\u002B1 more", StringComparison.Ordinal) && !l.Contains('+')
                    && JsonNode.Parse(l) is JsonObject parsed && Text(parsed) == TwoDriftLine),
                "P5-38: two drifted packs on one packaged server, twice: each raw line carries \\\\u002B and no '+', its text is the pinned line | " + Short(string.Join(" / ", raw)));
            // P5-40: the same on the code route (code xx.p534md over the two drifted packs): twice in process (text \u002B,
            // no plus sign) and twice on one packaged server (raw line \\u002B, no plus sign, text the pinned line).
            var codeRequest = Args(("code", DuplicateCode));
            for (var turn = 1; turn <= 2; turn++)
            {
                var response = InProcess(Line(codeRequest.DeepClone().AsObject()), true);
                Check(IsResult(response) && IsError(response) && Text(response) == TwoDriftLine && Text(response).Contains("(\\u002B1 more", StringComparison.Ordinal) && !Text(response).Contains('+'),
                    "P5-40: two drifted packs, code route, in-process call #" + turn.ToString(CultureInfo.InvariantCulture) + " text carries \\u002B, no '+' | " + Short(response.ToJsonString()));
            }
            var codeRaw = McpProcess(Line(codeRequest.DeepClone().AsObject()) + "\n" + Line(codeRequest.DeepClone().AsObject()) + "\n")
                .Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();
            Check(codeRaw.Length == 2 && codeRaw.All(l => l.Contains("(\\\\u002B1 more", StringComparison.Ordinal) && !l.Contains('+')
                    && JsonNode.Parse(l) is JsonObject parsed && Text(parsed) == TwoDriftLine && IsError(parsed)),
                "P5-40: two drifted packs, code route, on one packaged server, twice: each raw line carries \\\\u002B and no '+', its text is the pinned line | " + Short(string.Join(" / ", codeRaw)));
        }
    }

    static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var destination = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination);
        }
    }

    static string TreeDigest(string directory)
    {
        using var hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        foreach (var file in Directory.GetFiles(directory, "*", SearchOption.AllDirectories)
                     .Select(f => Path.GetRelativePath(directory, f).Replace('\\', '/')).Order(StringComparer.Ordinal))
        {
            var bytes = File.ReadAllBytes(Path.Combine(directory, file));
            hash.AppendData(Encoding.UTF8.GetBytes(file + "\n" + bytes.Length.ToString(CultureInfo.InvariantCulture) + "\n"));
            hash.AppendData(bytes);
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }
}
