using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

// P5-89: the P5-88 pin (skill_qa with a relative project_path while the server's working directory has been deleted) over the
// real Release Bim.Mcp.dll process (stdio), not in process only. Pack ["p5-89.absent"], project_path the relative
// "examples/after.json", cases A (skills_path the absolute <root>/skills) and B (skills_path the relative "skills").
//   1. Control process (every OS): working directory the repository root. initialize (id 8901), notifications/initialized,
//      A (8902), B (8903): each the whole line {"jsonrpc":"2.0","id":<id>,"result":{"content":[{"type":"text","text":
//      "{\"status\":\"failed\",\"code\":\"skill_qa_pack_unknown\",\"pack\":\"p5-89.absent\"}"}],"isError":true}}.
//   2. Deleted-cwd process (Linux and macOS): working directory a fresh temporary directory; after initialize (id 8911) has
//      answered (so the runtime is up) that directory is deleted (checked gone). Then for A (8912) and B (8914): the reply is
//      exactly the whole line {"jsonrpc":"2.0","id":<id>,"result":{"content":[{"type":"text","text":"{\"status\":\"failed\",
//      \"code\":\"input_io_error\"}"}],"isError":true}} (the P5-88 expected text); liveness by the next answer: right after
//      each a skill_qa with the absolute project_path <root>/examples/after.json and the absolute skills_path (8913, 8915)
//      answers the skill_qa_pack_unknown line, byte-equal to the in-process McpServer.Handle line. tools/list (8916)
//      lists skill_qa once. On stdin close: exit code 0, nothing more on stdout, stderr exactly empty.
//   3. Then (after the stdio pins, so a red run names the stdio pin first) the in-process McpServer.Handle line for the same
//      A and B requests, made under a deleted working directory of this test process (restored in a finally), equals each
//      stdio line. Windows cannot delete a process's current directory: the deleted case prints a SKIP line and the skip is a
//      counted check (the control process still runs).
// Registered in tests/mcp/Program.cs right before the P5-88 in-process block: the runner stops at the first failed check,
// and the P5-88 pins would otherwise name a mutation first. macOS CI runs only section 9 of tests/mcp, so there the test is
// compiled, not run (core runs it; core-windows runs the control and the counted skip).
internal static class SkillQaDeletedCwdStdioTests
{
    const string Pack = "p5-89.absent";
    const string RelativeProject = "examples/after.json";
    const string RelativeSkills = "skills";
    const string IoError = "{\"status\":\"failed\",\"code\":\"input_io_error\"}";
    const int LineMs = 60000;

    sealed class Served
    {
        public readonly List<string> Lines = new();
        public string Problem = "";
        public int? Exit;
        public string Rest = "";
        public string Err = "";
        public bool Deleted;
        public long Ms;
    }

    public static void Run(string root, string dotnet, string mcpDll, Func<string, string?> handle, Action<bool, string> check)
    {
        void Check(bool condition, string name) => check(condition, "P5-89 skill_qa deleted working directory over stdio: " + name);
        static string Short(string? text) => text is null ? "<null>" : text.Length > 600 ? text[..600] + "..." : text;
        static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);
        var absoluteSkills = Path.Combine(root, "skills");
        var absoluteProject = Path.Combine(root, "examples", "after.json");
        string Request(int id, string project, string skills) => "{\"jsonrpc\":\"2.0\",\"id\":" + Id(id)
            + ",\"method\":\"tools/call\",\"params\":{\"name\":\"skill_qa\",\"arguments\":{\"project_path\":" + JsonSerializer.Serialize(project)
            + ",\"skills_path\":" + JsonSerializer.Serialize(skills) + ",\"pack\":[\"" + Pack + "\"]}}}";
        static string ToolLine(int id, string text) => "{\"jsonrpc\":\"2.0\",\"id\":" + Id(id)
            + ",\"result\":{\"content\":[{\"type\":\"text\",\"text\":\"" + text.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"}],\"isError\":true}}";
        static string Initialize(int id) => "{\"jsonrpc\":\"2.0\",\"id\":" + Id(id) + ",\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2024-11-05\",\"capabilities\":{},\"clientInfo\":{\"name\":\"p5-89\",\"version\":\"0\"}}}";
        const string Initialized = "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}";
        const string ToolsList = "{\"jsonrpc\":\"2.0\",\"id\":8916,\"method\":\"tools/list\"}";
        var refusal = "{\"status\":\"failed\",\"code\":\"skill_qa_pack_unknown\",\"pack\":\"" + Pack + "\"}";
        var skipped = OperatingSystem.IsWindows();

        Check(File.Exists(mcpDll), "fixture: the Release Bim.Mcp.dll exists (" + mcpDll + ")");
        Check(File.Exists(absoluteProject) && Directory.Exists(absoluteSkills), "fixture: " + absoluteProject + " and " + absoluteSkills + " exist");

        // One real server process in workingDirectory; script entries are (request, answers); afterLine(k) runs after the
        // k-th answered line (0-based) has been read.
        Served Serve(string workingDirectory, IReadOnlyList<(string Request, bool Answers)> script, Action<int, Served>? afterLine)
        {
            var r = new Served();
            var start = new ProcessStartInfo(dotnet)
            {
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
                StandardInputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false),
                WorkingDirectory = workingDirectory,
            };
            start.ArgumentList.Add(mcpDll);
            start.Environment.Remove("DOTNET_STARTUP_HOOKS");
            foreach (var name in StartupHook.Variables) start.Environment.Remove(name);
            var clock = Stopwatch.StartNew();
            using var process = Process.Start(start) ?? throw new InvalidOperationException("MCP process did not start: " + dotnet);
            var stderr = process.StandardError.ReadToEndAsync();
            var stdout = process.StandardOutput.BaseStream;
            try
            {
                void Send(string line)
                {
                    var bytes = new UTF8Encoding(false).GetBytes(line + "\n");
                    process.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
                    process.StandardInput.BaseStream.Flush();
                }
                string? Receive()
                {
                    var read = Task.Run<string?>(() =>
                    {
                        var buffer = new List<byte>();
                        var one = new byte[1];
                        while (stdout.Read(one, 0, 1) == 1)
                        {
                            if (one[0] == (byte)'\n') return new UTF8Encoding(false, true).GetString(buffer.ToArray());
                            buffer.Add(one[0]);
                        }
                        return null;
                    });
                    return read.Wait(LineMs) ? read.Result : null;
                }
                foreach (var (request, answers) in script)
                {
                    Send(request);
                    if (!answers) continue;
                    var line = Receive();
                    if (line is null) { r.Problem = "no response line within " + Id(LineMs) + " ms to " + Short(request); break; }
                    r.Lines.Add(line);
                    afterLine?.Invoke(r.Lines.Count - 1, r);
                }
                process.StandardInput.Close();
                var inTime = r.Problem.Length == 0 && process.WaitForExit(LineMs);
                if (inTime)
                {
                    process.WaitForExit();
                    r.Exit = process.ExitCode;
                    using var tail = new MemoryStream();
                    stdout.CopyTo(tail);
                    r.Rest = Encoding.UTF8.GetString(tail.ToArray());
                    if (stderr.Wait(LineMs)) r.Err = stderr.Result;
                    else r.Problem += " stderr not closed";
                }
                else if (r.Problem.Length == 0) r.Problem = "no exit within " + Id(LineMs) + " ms after stdin closed";
            }
            catch (Exception error) when (error is IOException or InvalidOperationException or AggregateException or DecoderFallbackException)
            {
                r.Problem += " " + error.GetType().Name + ": " + error.Message;
            }
            finally
            {
                if (!process.HasExited)
                {
                    try { process.Kill(true); }
                    catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                }
            }
            r.Ms = clock.ElapsedMilliseconds;
            return r;
        }
        string Seen(Served r) => string.Join(" / ", r.Lines.Select(l => Short(l))) + " | problem [" + r.Problem.Trim() + "] exit "
            + (r.Exit?.ToString(CultureInfo.InvariantCulture) ?? "<none>") + " rest [" + Short(r.Rest) + "] stderr [" + Short(r.Err) + "] in " + r.Ms.ToString(CultureInfo.InvariantCulture) + " ms";

        // In-process lines made before the processes run (checked after the stdio pins).
        var inLiveA = handle(Request(8913, absoluteProject, absoluteSkills));
        var inLiveB = handle(Request(8915, absoluteProject, absoluteSkills));

        // ---- 1. control process: the repository root as working directory ----
        var control = Serve(root, new List<(string, bool)>
        {
            (Initialize(8901), true), (Initialized, false),
            (Request(8902, RelativeProject, absoluteSkills), true), (Request(8903, RelativeProject, RelativeSkills), true),
        }, null);
        Check(control.Problem.Length == 0 && control.Lines.Count == 3 && control.Lines[1] == ToolLine(8902, refusal) && control.Lines[2] == ToolLine(8903, refusal)
            && control.Exit == 0 && control.Rest.Length == 0 && control.Err.Length == 0,
            "control: with the repository root as the server's working directory the relative project_path answers the whole skill_qa_pack_unknown line for A (8902) and B (8903), exit 0, stderr empty | " + Seen(control));

        if (skipped)
        {
            Console.WriteLine("SKIP P5-89 skill_qa deleted working directory over stdio: relative project_path " + IoError + ": Windows cannot delete a directory that is a process's current directory");
            Check(OperatingSystem.IsWindows(), "Windows: the deleted working directory stdio case is skipped (counted SKIP)");
            return;
        }

        // ---- 2. deleted-cwd process ----
        var gone = Path.Combine(Path.GetTempPath(), "p5-89-cwd-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(gone);
        Served forced;
        try
        {
            forced = Serve(gone, new List<(string, bool)>
            {
                (Initialize(8911), true), (Initialized, false),
                (Request(8912, RelativeProject, absoluteSkills), true), (Request(8913, absoluteProject, absoluteSkills), true),
                (Request(8914, RelativeProject, RelativeSkills), true), (Request(8915, absoluteProject, absoluteSkills), true),
                (ToolsList, true),
            }, (k, r) =>
            {
                if (k != 0) return;
                Directory.Delete(gone);
                r.Deleted = !Directory.Exists(gone);
            });
        }
        finally
        {
            if (Directory.Exists(gone)) Directory.Delete(gone, true);
        }
        var seen = Seen(forced);
        Check(forced.Deleted, "the server's temporary working directory was deleted after initialize answered | " + seen);
        Check(forced.Problem.Length == 0 && forced.Lines.Count == 6, "the real process answered 6 lines, one per request (the notification none) | " + seen);
        if (forced.Lines.Count != 6) return;
        var init = JsonNode.Parse(forced.Lines[0]) as JsonObject;
        Check(init is not null && init["id"]?.GetValue<int>() == 8911 && init["result"]?["protocolVersion"]?.GetValue<string>() == "2024-11-05" && !init.ContainsKey("error"),
            "initialize: one result line echoing id 8911 | " + Short(forced.Lines[0]));
        Check(forced.Lines[1] == ToolLine(8912, IoError),
            "A (absolute skills_path): a relative project_path under the deleted working directory is over stdio exactly the whole line " + ToolLine(8912, IoError) + " | " + Short(forced.Lines[1]));
        Check(forced.Lines[2] == ToolLine(8913, refusal) && forced.Lines[2] == inLiveA,
            "the server stays alive after A: the next skill_qa with absolute paths (8913) answers the in-process skill_qa_pack_unknown line byte for byte | " + Short(forced.Lines[2]));
        Check(forced.Lines[3] == ToolLine(8914, IoError),
            "B (both relative): a relative project_path and skills_path under the deleted working directory is over stdio exactly the whole line " + ToolLine(8914, IoError) + " | " + Short(forced.Lines[3]));
        Check(forced.Lines[4] == ToolLine(8915, refusal) && forced.Lines[4] == inLiveB,
            "the server stays alive after B: the next skill_qa with absolute paths (8915) answers the in-process skill_qa_pack_unknown line byte for byte | " + Short(forced.Lines[4]));
        var last = JsonNode.Parse(forced.Lines[5]) as JsonObject;
        var listed = last?["result"]?["tools"] as JsonArray;
        Check(listed is not null && last?["id"]?.GetValue<int>() == 8916 && listed.Count(t => t?["name"]?.GetValue<string>() == "skill_qa") == 1,
            "the server stays alive: tools/list (8916) answers and lists skill_qa once | " + Short(forced.Lines[5]));
        Check(forced.Exit == 0 && forced.Rest.Length == 0 && forced.Err.Length == 0,
            "stdin closed: the process exits by itself with code 0, nothing more on stdout, stderr exactly empty | " + seen);

        // ---- 3. the in-process line under a deleted working directory of this process equals each stdio line ----
        string? inA = null, inB = null;
        var thrown = "";
        var original = Environment.CurrentDirectory;
        var savedErr = Console.Error;
        var errors = new StringWriter();
        var inGone = Path.Combine(Path.GetTempPath(), "p5-89-in-cwd-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(inGone);
        try
        {
            Directory.SetCurrentDirectory(inGone);
            Directory.Delete(inGone);
            Console.SetError(errors);
            inA = handle(Request(8912, RelativeProject, absoluteSkills));
            inB = handle(Request(8914, RelativeProject, RelativeSkills));
        }
        catch (Exception failure) { thrown = failure.GetType().FullName + ": " + failure.Message; }
        finally
        {
            Console.SetError(savedErr);
            Directory.SetCurrentDirectory(original);
            if (Directory.Exists(inGone)) Directory.Delete(inGone, true);
        }
        Check(thrown.Length == 0 && inA == forced.Lines[1] && inB == forced.Lines[3] && errors.ToString().Length == 0,
            "the in-process McpServer.Handle lines for A and B under a deleted working directory equal the stdio lines | in-process A " + Short(inA) + " B " + Short(inB) + " threw [" + thrown + "] stderr [" + Short(errors.ToString()) + "]");
        Check(Environment.CurrentDirectory == original, "the test process working directory is restored (finally)");
    }
}
