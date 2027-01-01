using System.Globalization;
using System.Text.Json;

// P5-88: the MCP tool skill_qa with a relative project_path while the server's working directory has been deleted (the
// P5-87 gap: P5-87 pinned only a relative skills_path with an absolute project_path). Behaviour pinned as it is, not changed.
// Oracles (in process, the raw JSON-RPC response line of McpServer.Handle; pack ["p5-88.absent"]):
//   A. project_path the relative "examples/after.json", skills_path the absolute <root>/skills.
//   B. project_path the relative "examples/after.json", skills_path the relative "skills" (both relative).
//   1. Control (every OS, A and B): the working directory the repository root, both relative paths resolve inside the
//      repository and the call answers exactly the whole line {"jsonrpc":"2.0","id":<id>,"result":{"content":[{"type":
//      "text","text":"{\"status\":\"failed\",\"code\":\"skill_qa_pack_unknown\",\"pack\":\"p5-88.absent\"}"}],
//      "isError":true}}, nothing on stderr.
//   2. Deleted working directory (Linux and macOS, A and B): a fresh temporary directory made the working directory and
//      deleted. Preconditions: Path.GetFullPath("examples/after.json") and new FileInfo("examples/after.json") each throw
//      System.IO.FileNotFoundException. The call answers exactly the whole line {"jsonrpc":"2.0","id":<id>,"result":
//      {"content":[{"type":"text","text":"{\"status\":\"failed\",\"code\":\"input_io_error\"}"}],"isError":true}}:
//      the project is read first (SkillQaReport.Evaluate, BoundedInput.ReadText); File.GetAttributes of the relative path
//      throws FileNotFoundException, its catch builds new FileInfo(path) for the link test, which throws
//      FileNotFoundException again from inside that catch, and BoundedInput.ReadBytes' IOException catch turns it into the
//      typed input_io_error (not input_not_found, not skill_qa_internal_error as P5-87's skills_path). Nothing on stderr,
//      nothing on stdout. B equals A (the project read precedes the skills directory), so B differs from P5-87.
//      Windows cannot delete a process's current directory: the case prints a SKIP line and the skip is a counted check.
//   3. The working directory is restored (finally) after each case.
// Every observation is made before the first check, so a failing check names all of them (one CI annotation).
internal static class SkillQaDeletedCwdProjectPathToolTests
{
    const string Pack = "p5-88.absent";
    const string RelativeProject = "examples/after.json";
    const string RelativeSkills = "skills";
    const string IoError = "{\"status\":\"failed\",\"code\":\"input_io_error\"}";

    sealed class Observation
    {
        public string? Control;
        public string ControlThrown = "";
        public string ControlErr = "";
        public bool ControlRestored = true;
        public string? Forced;
        public string ProbePath = "";
        public string ProbeMessage = "";
        public string ProbeInfo = "";
        public string Thrown = "";
        public bool Deleted;
        public string Errors = "";
        public string Output = "";
        public bool ForcedRestored = true;
    }

    public static void Run(string root, Func<string, string?> handle, Action<bool, string> check)
    {
        void Check(bool condition, string name) => check(condition, "P5-88 skill_qa deleted working directory, relative project_path: " + name);
        static string Short(string? text) => text is null ? "<null>" : text.Length > 600 ? text[..600] + "..." : text;
        var absoluteSkills = Path.Combine(root, "skills");
        string Request(int id, string skills) => "{\"jsonrpc\":\"2.0\",\"id\":" + id.ToString(CultureInfo.InvariantCulture)
            + ",\"method\":\"tools/call\",\"params\":{\"name\":\"skill_qa\",\"arguments\":{\"project_path\":\"" + RelativeProject
            + "\",\"skills_path\":" + JsonSerializer.Serialize(skills) + ",\"pack\":[\"" + Pack + "\"]}}}";
        static string ToolLine(int id, string text) => "{\"jsonrpc\":\"2.0\",\"id\":" + id.ToString(CultureInfo.InvariantCulture)
            + ",\"result\":{\"content\":[{\"type\":\"text\",\"text\":\"" + text.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"}],\"isError\":true}}";
        var refusal = "{\"status\":\"failed\",\"code\":\"skill_qa_pack_unknown\",\"pack\":\"" + Pack + "\"}";
        var original = Environment.CurrentDirectory;
        var skipped = OperatingSystem.IsWindows();

        Observation Observe(int controlId, int forcedId, string skills, string label)
        {
            var o = new Observation();
            var savedErr = Console.Error;
            var savedOut = Console.Out;
            // ---- control: an existing working directory ----
            var controlErr = new StringWriter();
            try
            {
                Directory.SetCurrentDirectory(root);
                Console.SetError(controlErr);
                o.Control = handle(Request(controlId, skills));
            }
            catch (Exception failure) { o.ControlThrown = failure.GetType().FullName + ": " + failure.Message; }
            finally
            {
                Console.SetError(savedErr);
                Directory.SetCurrentDirectory(original);
            }
            o.ControlErr = controlErr.ToString();
            o.ControlRestored = Environment.CurrentDirectory == original;
            if (skipped)
            {
                Console.WriteLine("SKIP P5-88 skill_qa deleted working directory (" + label + "): relative project_path " + IoError + ": Windows cannot delete a directory that is a process's current directory");
                return o;
            }
            // ---- a deleted working directory ----
            var errors = new StringWriter();
            var output = new StringWriter();
            var gone = Path.Combine(Path.GetTempPath(), "p5-88-cwd-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(gone);
            try
            {
                Directory.SetCurrentDirectory(gone);
                Directory.Delete(gone);
                o.Deleted = !Directory.Exists(gone);
                try { o.ProbePath = "accepted"; o.ProbeMessage = Path.GetFullPath(RelativeProject); }
                catch (Exception failure) { o.ProbePath = failure.GetType().FullName ?? ""; o.ProbeMessage = failure.Message; }
                try { o.ProbeInfo = "accepted: " + new FileInfo(RelativeProject).FullName; }
                catch (Exception failure) { o.ProbeInfo = failure.GetType().FullName ?? ""; }
                Console.SetError(errors);
                Console.SetOut(output);
                o.Forced = handle(Request(forcedId, skills));
            }
            catch (Exception failure) { o.Thrown = failure.GetType().FullName + ": " + failure.Message; }
            finally
            {
                Console.SetError(savedErr);
                Console.SetOut(savedOut);
                Directory.SetCurrentDirectory(original);
                if (Directory.Exists(gone)) Directory.Delete(gone, true);
            }
            o.Errors = errors.ToString();
            o.Output = output.ToString();
            o.ForcedRestored = Environment.CurrentDirectory == original;
            return o;
        }

        var a = Observe(8801, 8802, absoluteSkills, "A, absolute skills_path");
        var b = Observe(8803, 8804, RelativeSkills, "B, relative skills_path");

        string Describe(string label, Observation o) => " " + label + ": control=" + Short(o.Control) + (o.ControlThrown.Length > 0 ? " control threw " + o.ControlThrown : "")
            + (o.ControlErr.Length > 0 ? " control stderr=" + Short(o.ControlErr) : "")
            + (skipped ? " deleted case skipped (Windows)" : " deleted=" + o.Deleted + " probe GetFullPath=" + o.ProbePath + ": " + o.ProbeMessage + " probe FileInfo=" + o.ProbeInfo
                + " response=" + Short(o.Forced) + " stderr=" + Short(o.Errors) + " stdout=" + Short(o.Output) + (o.Thrown.Length > 0 ? " threw " + o.Thrown : ""));
        var observed = " | observed:" + Describe("A", a) + " ;" + Describe("B", b);

        foreach (var (label, o, controlId, forcedId) in new[] { ("A (absolute skills_path)", a, 8801, 8802), ("B (relative skills_path)", b, 8803, 8804) })
        {
            Check(o.ControlThrown.Length == 0 && o.Control == ToolLine(controlId, refusal) && o.ControlErr.Length == 0,
                label + " control: with the repository root as working directory the relative project_path is the whole skill_qa_pack_unknown tool result line, nothing on stderr" + observed);
            Check(o.ControlRestored, label + " control: the working directory is restored (finally)" + observed);
            if (skipped)
            {
                Check(OperatingSystem.IsWindows() && o.Forced is null && !o.Deleted, label + " Windows: the deleted working directory case is skipped (counted SKIP), nothing called" + observed);
                continue;
            }
            Check(o.Deleted, label + " the temporary working directory was deleted" + observed);
            Check(o.ProbePath == "System.IO.FileNotFoundException" && o.ProbeMessage.Length > 0 && o.ProbeInfo == "System.IO.FileNotFoundException",
                label + " precondition: Path.GetFullPath and new FileInfo of the relative project_path under the deleted working directory throw System.IO.FileNotFoundException" + observed);
            Check(o.Thrown.Length == 0 && o.Forced == ToolLine(forcedId, IoError),
                label + " a relative project_path under a deleted working directory is the whole tool result line, isError true, text {\"status\":\"failed\",\"code\":\"input_io_error\"}" + observed);
            Check(o.Errors.Length == 0 && o.Output.Length == 0, label + " nothing on the server's stderr or stdout" + observed);
            Check(o.ForcedRestored, label + " the working directory is restored after the deleted case (finally)" + observed);
        }
    }
}
