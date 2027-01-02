using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

// P5-90: the P5-87 pin (skill_qa with a relative skills_path and an absolute project_path while the server's working directory
// has been deleted) over the real Release Bim.Mcp.dll process (stdio), not in process only. Pack ["p5-90.absent"], project_path
// the absolute <root>/examples/after.json, skills_path the relative "skills".
//   1. Control process (every OS): working directory the repository root. initialize (id 9001), notifications/initialized,
//      the call (9002): the whole line {"jsonrpc":"2.0","id":9002,"result":{"content":[{"type":"text","text":
//      "{\"status\":\"failed\",\"code\":\"skill_qa_pack_unknown\",\"pack\":\"p5-90.absent\"}"}],"isError":true}}, byte-equal to
//      the in-process McpServer.Handle line for the same request; exit 0, stderr exactly empty.
//   2. Deleted-cwd process (Linux and macOS): working directory a fresh temporary directory; after initialize (id 9011) has
//      answered (so the runtime is up) that directory is deleted (checked gone). The call (9012) answers exactly the whole line
//      {"jsonrpc":"2.0","id":9012,"result":{"content":[{"type":"text","text":"{\"status\":\"failed\",\"code\":
//      \"skill_qa_internal_error\"}"}],"isError":true}} (the P5-87 expected text); liveness by the next answer: a skill_qa with
//      the absolute project_path and the absolute skills_path <root>/skills (9013) answers the skill_qa_pack_unknown line,
//      byte-equal to the in-process line; tools/list (9014) lists skill_qa once. On stdin close: exit code 0, nothing more on
//      stdout, and stderr exactly one line "skill-qa internal error: System.IO.FileNotFoundException: " + M + "\n", M the
//      message of Path.GetFullPath("skills") under a deleted working directory of this test process (the P5-87 precondition).
//   3. Then (after the stdio pins, so a red run names the stdio pin first) the in-process McpServer.Handle line for 9012 under a
//      deleted working directory of this test process (restored in a finally) equals the stdio line, and what it writes to
//      Console.Error equals the process's stderr. Windows cannot delete a process's current directory: the deleted case prints
//      a SKIP line and the skip is a counted check (the control process still runs).
// Registered in tests/mcp/Program.cs right before the P5-87 in-process block: the runner stops at the first failed check, and
// the P5-87 pins would otherwise name a mutation first. macOS CI runs only section 9 of tests/mcp, so there the test is
// compiled, not run (core runs it; core-windows runs the control and the counted skip).
internal static class SkillQaDeletedCwdSkillsPathStdioTests
{
    const string Pack = "p5-90.absent";
    const string RelativeSkills = "skills";
    const string Internal = "{\"status\":\"failed\",\"code\":\"skill_qa_internal_error\"}";
    const string DiagnosticPrefix = "skill-qa internal error: System.IO.FileNotFoundException: ";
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
        void Check(bool condition, string name) => check(condition, "P5-90 skill_qa relative skills_path, deleted working directory over stdio: " + name);
        static string Short(string? text) => text is null ? "<null>" : text.Length > 600 ? text[..600] + "..." : text;
        static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);
        var absoluteSkills = Path.Combine(root, "skills");
        var absoluteProject = Path.Combine(root, "examples", "after.json");
        string Request(int id, string skills) => "{\"jsonrpc\":\"2.0\",\"id\":" + Id(id)
            + ",\"method\":\"tools/call\",\"params\":{\"name\":\"skill_qa\",\"arguments\":{\"project_path\":" + JsonSerializer.Serialize(absoluteProject)
            + ",\"skills_path\":" + JsonSerializer.Serialize(skills) + ",\"pack\":[\"" + Pack + "\"]}}}";
        static string ToolLine(int id, string text) => "{\"jsonrpc\":\"2.0\",\"id\":" + Id(id)
            + ",\"result\":{\"content\":[{\"type\":\"text\",\"text\":\"" + text.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"}],\"isError\":true}}";
        static string Initialize(int id) => "{\"jsonrpc\":\"2.0\",\"id\":" + Id(id) + ",\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2024-11-05\",\"capabilities\":{},\"clientInfo\":{\"name\":\"p5-90\",\"version\":\"0\"}}}";
        const string Initialized = "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}";
        const string ToolsList = "{\"jsonrpc\":\"2.0\",\"id\":9014,\"method\":\"tools/list\"}";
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

        // In-process lines made before the processes run (checked after the stdio pins); the control line with the
        // repository root as this process's working directory, restored in a finally.
        var inLive = handle(Request(9013, absoluteSkills));
        string? inControl = null;
        var inControlThrown = "";
        var before = Environment.CurrentDirectory;
        try
        {
            Directory.SetCurrentDirectory(root);
            inControl = handle(Request(9002, RelativeSkills));
        }
        catch (Exception failure) { inControlThrown = failure.GetType().FullName + ": " + failure.Message; }
        finally { Directory.SetCurrentDirectory(before); }

        // ---- 1. control process: the repository root as working directory ----
        var control = Serve(root, new List<(string, bool)>
        {
            (Initialize(9001), true), (Initialized, false),
            (Request(9002, RelativeSkills), true),
        }, null);
        Check(control.Problem.Length == 0 && control.Lines.Count == 2 && control.Lines[1] == ToolLine(9002, refusal)
            && control.Exit == 0 && control.Rest.Length == 0 && control.Err.Length == 0,
            "control: with the repository root as the server's working directory the relative skills_path answers the whole skill_qa_pack_unknown line (9002), exit 0, stderr empty | " + Seen(control));
        Check(inControlThrown.Length == 0 && control.Lines.Count == 2 && control.Lines[1] == inControl,
            "control: the stdio line equals the in-process McpServer.Handle line byte for byte | in-process " + Short(inControl) + " threw [" + inControlThrown + "]");

        if (skipped)
        {
            Console.WriteLine("SKIP P5-90 skill_qa relative skills_path, deleted working directory over stdio: " + Internal + ": Windows cannot delete a directory that is a process's current directory");
            Check(OperatingSystem.IsWindows(), "Windows: the deleted working directory stdio case is skipped (counted SKIP)");
            return;
        }

        // ---- 2. deleted-cwd process ----
        var gone = Path.Combine(Path.GetTempPath(), "p5-90-cwd-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(gone);
        Served forced;
        try
        {
            forced = Serve(gone, new List<(string, bool)>
            {
                (Initialize(9011), true), (Initialized, false),
                (Request(9012, RelativeSkills), true), (Request(9013, absoluteSkills), true),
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

        // The in-process observations under a deleted working directory of this process (the P5-87 precondition message M,
        // the Handle line and its stderr), made now and checked after the stdio pins.
        string? inForced = null;
        var probeType = "";
        var probeMessage = "";
        var thrown = "";
        var original = Environment.CurrentDirectory;
        var savedErr = Console.Error;
        var savedOut = Console.Out;
        var errors = new StringWriter();
        var output = new StringWriter();
        var inGone = Path.Combine(Path.GetTempPath(), "p5-90-in-cwd-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(inGone);
        try
        {
            Directory.SetCurrentDirectory(inGone);
            Directory.Delete(inGone);
            try { probeType = "accepted"; probeMessage = Path.GetFullPath(RelativeSkills); }
            catch (Exception failure) { probeType = failure.GetType().FullName ?? ""; probeMessage = failure.Message; }
            Console.SetError(errors);
            Console.SetOut(output);
            inForced = handle(Request(9012, RelativeSkills));
        }
        catch (Exception failure) { thrown = failure.GetType().FullName + ": " + failure.Message; }
        finally
        {
            Console.SetError(savedErr);
            Console.SetOut(savedOut);
            Directory.SetCurrentDirectory(original);
            if (Directory.Exists(inGone)) Directory.Delete(inGone, true);
        }
        var restored = Environment.CurrentDirectory == original;

        var seen = Seen(forced);
        Check(forced.Deleted, "the server's temporary working directory was deleted after initialize answered | " + seen);
        Check(forced.Problem.Length == 0 && forced.Lines.Count == 4, "the real process answered 4 lines, one per request (the notification none) | " + seen);
        if (forced.Lines.Count != 4) return;
        var init = JsonNode.Parse(forced.Lines[0]) as JsonObject;
        Check(init is not null && init["id"]?.GetValue<int>() == 9011 && init["result"]?["protocolVersion"]?.GetValue<string>() == "2024-11-05" && !init.ContainsKey("error"),
            "initialize: one result line echoing id 9011 | " + Short(forced.Lines[0]));
        Check(forced.Lines[1] == ToolLine(9012, Internal),
            "a relative skills_path (absolute project_path) under the deleted working directory is over stdio exactly the whole line " + ToolLine(9012, Internal) + " | " + Short(forced.Lines[1]));
        Check(forced.Lines[2] == ToolLine(9013, refusal) && forced.Lines[2] == inLive,
            "the server stays alive: the next skill_qa with absolute paths (9013) answers the in-process skill_qa_pack_unknown line byte for byte | " + Short(forced.Lines[2]) + " in-process " + Short(inLive));
        var last = JsonNode.Parse(forced.Lines[3]) as JsonObject;
        var listed = last?["result"]?["tools"] as JsonArray;
        Check(listed is not null && last?["id"]?.GetValue<int>() == 9014 && listed.Count(t => t?["name"]?.GetValue<string>() == "skill_qa") == 1,
            "the server stays alive: tools/list (9014) answers and lists skill_qa once | " + Short(forced.Lines[3]));
        Check(forced.Exit == 0 && forced.Rest.Length == 0,
            "stdin closed: the process exits by itself with code 0, nothing more on stdout | " + seen);
        Check(probeType == "System.IO.FileNotFoundException" && probeMessage.Length > 0,
            "precondition: Path.GetFullPath of a relative path under a deleted working directory of this process throws System.IO.FileNotFoundException | probe " + probeType + ": " + probeMessage);
        Check(forced.Err == DiagnosticPrefix + probeMessage + "\n",
            "the server's stderr is exactly one line skill-qa internal error: System.IO.FileNotFoundException: <the precondition's message> | stderr [" + Short(forced.Err) + "] expected [" + Short(DiagnosticPrefix + probeMessage) + "]");

        // ---- 3. the in-process line under a deleted working directory of this process equals the stdio line ----
        Check(thrown.Length == 0 && inForced == forced.Lines[1] && errors.ToString() == forced.Err && output.ToString().Length == 0,
            "the in-process McpServer.Handle line under a deleted working directory equals the stdio line and its stderr the process's stderr | in-process " + Short(inForced) + " threw [" + thrown + "] stderr [" + Short(errors.ToString()) + "] stdout [" + Short(output.ToString()) + "]");
        Check(restored, "the test process working directory is restored (finally)");
    }
}
