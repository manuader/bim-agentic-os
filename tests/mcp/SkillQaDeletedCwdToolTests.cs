using System.Globalization;
using System.Text.Json;

// P5-87: the MCP tool skill_qa with a relative skills_path while the server's working directory has been deleted (the
// P10-29 environment case; skill_qa is not in tests/mcp/DeletedCwdPathToolTests.cs). Behaviour pinned as it is, not changed.
// Oracles (in process, the raw JSON-RPC response line of McpServer.Handle; project_path the absolute examples/after.json,
// skills_path the relative "skills", pack ["p5-87.absent"]):
//   1. Control (every OS): the working directory the repository root, the relative skills_path resolves to the repository
//      skills/ and the call answers exactly the whole line {"jsonrpc":"2.0","id":8701,"result":{"content":[{"type":"text",
//      "text":"{\"status\":\"failed\",\"code\":\"skill_qa_pack_unknown\",\"pack\":\"p5-87.absent\"}"}],"isError":true}}.
//   2. Deleted working directory (Linux and macOS): a fresh temporary directory made the working directory and deleted.
//      Precondition: Path.GetFullPath("skills") throws System.IO.FileNotFoundException (message M, measured in the test).
//      The call answers exactly the whole line {"jsonrpc":"2.0","id":8702,"result":{"content":[{"type":"text","text":
//      "{\"status\":\"failed\",\"code\":\"skill_qa_internal_error\"}"}],"isError":true}}: SkillQaReport.Evaluate's
//      Path.GetFullPath of the skills directory throws outside its SkillException catch, so the shared handler's catch-all
//      answers IntentPlan.Internal (not a typed *_path_invalid as the P10-29 tools). The server's stderr is exactly one line
//      "skill-qa internal error: System.IO.FileNotFoundException: " + M (the OS-independent part is everything before M;
//      M is the runtime's message, compared to the precondition's), nothing goes to stdout.
//      Windows cannot delete a process's current directory: the case prints a SKIP line and the skip is a counted check.
//   3. The working directory is restored (finally) after each case.
// Every observation is made before the first check, so a failing check names all of them (one CI annotation).
internal static class SkillQaDeletedCwdToolTests
{
    const string Pack = "p5-87.absent";
    const string Relative = "skills";
    const string Internal = "{\"status\":\"failed\",\"code\":\"skill_qa_internal_error\"}";
    const string DiagnosticPrefix = "skill-qa internal error: System.IO.FileNotFoundException: ";

    public static void Run(string root, Func<string, string?> handle, Action<bool, string> check)
    {
        void Check(bool condition, string name) => check(condition, "P5-87 skill_qa deleted working directory: " + name);
        static string Short(string? text) => text is null ? "<null>" : text.Length > 600 ? text[..600] + "..." : text;
        var nl = Environment.NewLine;
        var project = Path.Combine(root, "examples", "after.json");
        string Request(int id) => "{\"jsonrpc\":\"2.0\",\"id\":" + id.ToString(CultureInfo.InvariantCulture)
            + ",\"method\":\"tools/call\",\"params\":{\"name\":\"skill_qa\",\"arguments\":{\"project_path\":" + JsonSerializer.Serialize(project)
            + ",\"skills_path\":\"" + Relative + "\",\"pack\":[\"" + Pack + "\"]}}}";
        static string ToolLine(int id, string text) => "{\"jsonrpc\":\"2.0\",\"id\":" + id.ToString(CultureInfo.InvariantCulture)
            + ",\"result\":{\"content\":[{\"type\":\"text\",\"text\":\"" + text.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"}],\"isError\":true}}";
        var refusal = "{\"status\":\"failed\",\"code\":\"skill_qa_pack_unknown\",\"pack\":\"" + Pack + "\"}";
        var original = Environment.CurrentDirectory;

        // ---- 1. control: an existing working directory ----
        string? control = null;
        var controlThrown = "";
        var controlErr = new StringWriter();
        var savedErr = Console.Error;
        try
        {
            Directory.SetCurrentDirectory(root);
            Console.SetError(controlErr);
            control = handle(Request(8701));
        }
        catch (Exception failure) { controlThrown = failure.GetType().FullName + ": " + failure.Message; }
        finally
        {
            Console.SetError(savedErr);
            Directory.SetCurrentDirectory(original);
        }
        var controlRestored = Environment.CurrentDirectory == original;

        // ---- 2. a deleted working directory ----
        var skipped = OperatingSystem.IsWindows();
        string? forced = null;
        var probeType = "";
        var probeMessage = "";
        var thrown = "";
        var deleted = false;
        var errors = new StringWriter();
        var output = new StringWriter();
        var forcedRestored = true;
        if (skipped)
            Console.WriteLine("SKIP P5-87 skill_qa deleted working directory: relative skills_path " + Internal + ": Windows cannot delete a directory that is a process's current directory");
        else
        {
            var gone = Path.Combine(Path.GetTempPath(), "p5-87-cwd-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(gone);
            var savedOut = Console.Out;
            try
            {
                Directory.SetCurrentDirectory(gone);
                Directory.Delete(gone);
                deleted = !Directory.Exists(gone);
                try { probeType = "accepted"; probeMessage = Path.GetFullPath(Relative); }
                catch (Exception failure) { probeType = failure.GetType().FullName ?? ""; probeMessage = failure.Message; }
                Console.SetError(errors);
                Console.SetOut(output);
                forced = handle(Request(8702));
            }
            catch (Exception failure) { thrown = failure.GetType().FullName + ": " + failure.Message; }
            finally
            {
                Console.SetError(savedErr);
                Console.SetOut(savedOut);
                Directory.SetCurrentDirectory(original);
                if (Directory.Exists(gone)) Directory.Delete(gone, true);
            }
            forcedRestored = Environment.CurrentDirectory == original;
        }

        var observed = " | observed: control=" + Short(control) + (controlThrown.Length > 0 ? " control threw " + controlThrown : "")
            + (controlErr.ToString().Length > 0 ? " control stderr=" + Short(controlErr.ToString()) : "")
            + (skipped ? " deleted case skipped (Windows)" : " deleted=" + deleted + " probe=" + probeType + ": " + probeMessage + " response=" + Short(forced)
                + " stderr=" + Short(errors.ToString()) + " stdout=" + Short(output.ToString()) + (thrown.Length > 0 ? " threw " + thrown : ""));

        Check(controlThrown.Length == 0 && control == ToolLine(8701, refusal) && controlErr.ToString().Length == 0,
            "control: with the repository root as working directory the relative skills_path is the whole skill_qa_pack_unknown tool result line, nothing on stderr" + observed);
        Check(controlRestored, "control: the working directory is restored (finally)" + observed);
        if (skipped)
        {
            Check(OperatingSystem.IsWindows() && forced is null && !deleted, "Windows: the deleted working directory case is skipped (counted SKIP), nothing called" + observed);
            return;
        }
        Check(deleted, "the temporary working directory was deleted" + observed);
        Check(probeType == "System.IO.FileNotFoundException" && probeMessage.Length > 0,
            "precondition: Path.GetFullPath of a relative path under the deleted working directory throws System.IO.FileNotFoundException" + observed);
        Check(thrown.Length == 0 && forced == ToolLine(8702, Internal),
            "a relative skills_path under a deleted working directory is the whole tool result line, isError true, text {\"status\":\"failed\",\"code\":\"skill_qa_internal_error\"}" + observed);
        Check(errors.ToString() == DiagnosticPrefix + probeMessage + nl && output.ToString().Length == 0,
            "the server's stderr is exactly one line skill-qa internal error: System.IO.FileNotFoundException: <the precondition's message>, nothing on stdout" + observed);
        Check(forcedRestored, "the working directory is restored after the deleted case (finally)" + observed);
    }
}
