using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bim.Mcp;

// P5-37: an MCP server stdout that fails while a jurisdiction_resolve or skill_list reply is written. Oracles:
//   a. In process: McpServer.Run over a stdin of three requests (the first a jurisdiction_resolve success, a
//      jurisdiction_unknown refusal or a skill_list listing, then the other tools and a ping) with an output whose every
//      write throws (the shared RejectingWriter: IOException, ObjectDisposedException, InvalidOperationException): nothing
//      escapes Run, which returns that very exception (null at the end of input), exactly one write attempt (the first
//      reply), and serving stops there: the rest of stdin is left
//      unread, byte for byte, so no later request is executed. Control: with a working writer the replies are the
//      McpServer.Handle bytes of each request in order (success and refusal bytes unchanged).
//   b. Real Release Bim.Mcp.dll (Linux; SKIP on Windows: no /bin/sh): stdout >/dev/full (every write fails ENOSPC) or
//      open read-only (1</dev/null, EBADF) while the first reply (jurisdiction_resolve or skill_list) is written: exit 1,
//      nothing on the reader's stdout, and stderr exactly one line "mcp stdout failed: <type>: <message>" (no
//      unhandled-exception crash), the type as the runtime maps the errno (measured on Linux): ENOSPC is
//      System.IO.IOException, EBADF System.UnauthorizedAccessException.
//   c. Real process, every OS this suite runs on (Linux, Windows): a stdout pipe the reader closes right after start,
//      before any request is sent: exit 0 and stderr empty after answering every request, because the runtime's console
//      stream drops EPIPE / ERROR_NO_DATA, so the server never sees the failure (as P3-34 measured for stderr).
//   d. In process: jurisdiction_resolve with JurisdictionResolveCommand.WorkProbe throwing an exception whose Message
//      getter throws (the one case Resolve throws, tests/cli/SkillListTests.cs section 18) is McpServer.CallTool's
//      generic failure {"status":"failed","code":<the getter's message>}, isError, and the server keeps answering.
// The macOS CI job runs no tests/mcp section but section 9 (P3-38), so the MCP stdout probes are measured on Linux and
// Windows only; the macOS stdout-failure equivalent is measured for the CLI verbs (tests/cli section 18, 1</dev/null).
internal static class StdoutFailureToolTests
{
    const string GetterMessage = "message getter P5-37 mcp";

    public static void Run(string root, string dotnet, string mcpDll, Action<bool, string> check)
    {
        // Every check is recorded; failures are reported together at the end, so one run shows every measurement.
        var failures = new List<string>();
        void Check(bool condition, string name)
        {
            if (condition) check(true, "P5-37 mcp stdout: " + name);
            else failures.Add(name);
        }
        static string Short(string text) => text.Length > 300 ? text[..300] + "..." : text;
        static string Call(int id, string tool, string arguments) =>
            "{\"jsonrpc\":\"2.0\",\"id\":" + id.ToString(CultureInfo.InvariantCulture) + ",\"method\":\"tools/call\",\"params\":{\"name\":\"" + tool + "\",\"arguments\":" + arguments + "}}";
        var resolved = Call(1, "jurisdiction_resolve", "{\"code\":\"ar.caba\"}");
        var unknown = Call(2, "jurisdiction_resolve", "{\"code\":\"zz.nowhere\"}");
        var listing = Call(3, "skill_list", "{}");
        const string Ping = "{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"ping\"}";
        Check(Directory.Exists(Path.Combine(root, "skills")), "fixture: the repository skills directory exists");

        // ---- a. in process ----
        var orders = new (string Label, string[] Requests)[]
        {
            ("jurisdiction_resolve success first", [resolved, listing, Ping]),
            ("jurisdiction_resolve refusal first", [unknown, resolved, Ping]),
            ("skill_list first", [listing, resolved, Ping]),
        };
        foreach (var (label, requests) in orders)
        {
            var stdin = string.Join("\n", requests) + "\n";
            var working = new StringWriter(CultureInfo.InvariantCulture);
            var escapedWorking = "";
            Exception? returnedWorking = null;
            try { returnedWorking = McpServer.Run(new StringReader(stdin), working, new McpServer()); }
            catch (Exception error) { escapedWorking = error.GetType().FullName + ": " + error.Message; }
            var expected = string.Concat(requests.Select(request => new McpServer().Handle(request) + "\n"));
            var first = JsonNode.Parse(new McpServer().Handle(requests[0]) ?? "null")?["result"]?["content"]?[0]?["text"]?.GetValue<string>() ?? "";
            Check(escapedWorking.Length == 0 && returnedWorking is null && working.ToString() == expected && first.StartsWith("{\"status\":", StringComparison.Ordinal),
                "control (" + label + "): a working stdout gets each request's McpServer.Handle bytes in order and Run returns null at the end of input | " + Short(working.ToString()) + " " + escapedWorking);
            foreach (var rejection in new Exception[] { new IOException("stdout full P5-37"), new ObjectDisposedException("stdout P5-37"), new InvalidOperationException("stdout rejected P5-37") })
            {
                var writer = new RejectingWriter(rejection);
                var reader = new StringReader(stdin);
                var escaped = "";
                Exception? returned = null;
                try { returned = McpServer.Run(reader, writer, new McpServer()); }
                catch (Exception error) { escaped = error.GetType().FullName + ": " + error.Message; }
                var rest = reader.ReadToEnd();
                var unread = string.Join("\n", requests.Skip(1)) + "\n";
                Check(escaped.Length == 0 && ReferenceEquals(returned, rejection) && writer.Attempts == 1 && rest == unread,
                    "stdout throws " + rejection.GetType().Name + " on the first reply (" + label + "): nothing escapes McpServer.Run, which returns that exception, one write attempt, serving stops (the rest of stdin unread) | escaped "
                    + (escaped.Length == 0 ? "nothing" : escaped) + " attempts " + writer.Attempts.ToString(CultureInfo.InvariantCulture) + " rest " + JsonSerializer.Serialize(Short(rest)));
            }
        }

        // ---- b. real process, stdout rejecting every write (Linux) ----
        (int Exit, string Out, string Err) Server(string? redirect, bool closeStdout, string stdin)
        {
            var start = new ProcessStartInfo(redirect is null ? dotnet : "/bin/sh") { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
                StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false) };
            if (redirect is not null) { start.ArgumentList.Add("-c"); start.ArgumentList.Add("exec \"$@\" " + redirect); start.ArgumentList.Add("sh"); start.ArgumentList.Add(dotnet); }
            start.ArgumentList.Add(mcpDll);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("MCP process did not start: " + start.FileName);
            Task<string> stdout;
            if (closeStdout) { process.StandardOutput.Close(); stdout = Task.FromResult(""); }
            else stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            try { process.StandardInput.Write(stdin); process.StandardInput.Close(); } catch (IOException) { }
            if (!process.WaitForExit(120000)) { process.Kill(true); return (-1, "<timed out>", ""); }
            process.WaitForExit();
            return (process.ExitCode, stdout.Result, stderr.Result);
        }
        static string P((int Exit, string Out, string Err) r) =>
            "exit " + r.Exit.ToString(CultureInfo.InvariantCulture) + " out " + JsonSerializer.Serialize(Short(r.Out)) + " err " + JsonSerializer.Serialize(Short(r.Err));
        var os = OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "macOS" : "Linux";
        if (OperatingSystem.IsWindows())
            Console.WriteLine("SKIP P5-37 mcp stdout: >/dev/full and 1</dev/null need /bin/sh (Linux); the closed pipe runs on Windows");
        else
        {
            foreach (var (redirect, type) in new[] { (">/dev/full", "System.IO.IOException"), ("1</dev/null", "System.UnauthorizedAccessException") })
            {
                var failurePrefix = "mcp stdout failed: " + type + ": ";
                if (redirect == ">/dev/full" && !File.Exists("/dev/full")) { Console.WriteLine("SKIP P5-37 mcp stdout: no /dev/full on " + os); continue; }
                foreach (var (label, requests) in new (string, string[])[] { ("jurisdiction_resolve", [resolved, listing, Ping]), ("skill_list", [listing, resolved, Ping]) })
                {
                    var run = Server(redirect, false, string.Join("\n", requests) + "\n");
                    var err = run.Err.TrimEnd('\r', '\n');
                    Check(run.Exit == 1 && run.Out.Length == 0 && err.StartsWith(failurePrefix, StringComparison.Ordinal) && !err.Contains('\n', StringComparison.Ordinal)
                        && !run.Err.Contains("Unhandled exception", StringComparison.Ordinal),
                        "real Bim.Mcp.dll with stdout " + redirect + " during the " + label + " reply (" + os + "): exit 1, one stderr line '" + failurePrefix + "...', no unhandled exception | " + P(run));
                }
            }
        }

        // ---- c. real process, stdout pipe closed by the reader before any request ----
        {
            var run = Server(null, true, resolved + "\n" + unknown + "\n" + listing + "\n" + Ping + "\n");
            Check(run.Exit == 0 && run.Err.Length == 0,
                "real Bim.Mcp.dll with its stdout pipe closed by the reader before the requests (" + os + "): exit 0, stderr empty (the runtime drops the broken pipe; the server never sees it) | " + P(run));
        }

        // ---- d. in process: the one case Resolve throws, through the MCP tool ----
        {
            var server = new McpServer();
            Bim.Cli.JurisdictionResolveCommand.WorkProbe = () => throw new MessageGetterThrowsException();
            string? response;
            try { response = server.Handle(resolved); }
            finally { Bim.Cli.JurisdictionResolveCommand.WorkProbe = null; }
            var result = response is null ? null : JsonNode.Parse(response)?["result"];
            var text = result?["content"]?[0]?["text"]?.GetValue<string>();
            Check(result?["isError"]?.GetValue<bool>() == true && text == JsonSerializer.Serialize(new { status = "failed", code = GetterMessage }),
                "jurisdiction_resolve with WorkProbe throwing an exception whose Message getter throws: McpServer's generic failure carrying the getter's message, isError | " + Short(response ?? "none"));
            var after = server.Handle(Ping);
            Check(after == "{\"jsonrpc\":\"2.0\",\"id\":4,\"result\":{}}" && Bim.Cli.JurisdictionResolveCommand.WorkProbe is null,
                "the server keeps answering after it (ping) and the seam is null again | " + (after ?? "none"));
        }

        check(failures.Count == 0, "P5-37 mcp stdout: every check passed; failing (" + failures.Count.ToString(CultureInfo.InvariantCulture) + "): " + string.Join(" || ", failures));

        // P5-41 runs before P5-39: the harness Check throws on the first failing collector, and P5-41's checks name the
        // stderr fallback directly, while P5-39 section c only reads the P5-41 delta reversed.
        RunP5_41(root, dotnet, mcpDll, check);
        RunP5_39(root, check);
    }

    // P5-39: the remaining MCP stdout edges of the P5-37 oracle. Oracles (a and b in process, no transport sends):
    //   a. request_too_large: a line longer than McpServer.MaxLineChars + 1 is answered by Run itself, not by Handle, so
    //      its reply goes through the same guarded Emit. With a rejecting writer (IOException, ObjectDisposedException,
    //      InvalidOperationException) nothing escapes Run, which returns that very exception, exactly one write attempt,
    //      and serving stops there: the rest of stdin is left unread, byte for byte — whether the oversized line ends
    //      with '\n' or at end of input. Control: a working writer gets the literal
    //      {"jsonrpc":"2.0","id":null,"error":{"code":-32600,"message":"request_too_large"}} line and then each later
    //      request's McpServer.Handle bytes in order.
    //   b. The two-argument Run(input, output) overload DISCARDS the failure: with a rejecting writer it returns normally,
    //      nothing escapes, one write attempt, serving stops, and no signal reaches the caller. PINNED AS MEASURED (its
    //      only callers are tests; interfaces/mcp/Program.cs calls the three-argument overload, which reports it). The
    //      overload stays `public static void Run(` — the text tests/mcp/RepeatedEnvelopeKeyTests.cs uses as the end
    //      marker of Handle's body in its P10-36 static pin — so making it internal must update that pin; this section
    //      pins the marker, its uniqueness and both overloads' shapes.
    //   c. interfaces/mcp/Program.cs stderr line: "mcp stdout failed: <type>: <message>" stays exactly one line even when
    //      the write exception's Message holds CR, LF, CRLF or another Unicode line break, because the message is folded
    //      with ReplaceLineEndings(" "); a Message that is null prints as empty instead of losing the line to a
    //      NullReferenceException. The source statement is pinned and the formula is self-tested on a replica, with the
    //      unfolded formula as the mutant (it makes more than one line for the same messages). A Message getter that
    //      throws makes this P5-39 formula throw (pinned as measured on the replica). Program.cs no longer runs it: since
    //      P5-41 this section reads Program.cs with ProgramDeltaP541 reversed, and RunP5_41 pins the fallback that prints
    //      the getter's exception type instead.
    static void RunP5_39(string root, Action<bool, string> check)
    {
        var failures = new List<string>();
        void Check(bool condition, string name)
        {
            if (condition) check(true, "P5-39 mcp stdout edges: " + name);
            else failures.Add(name);
        }
        static string Short(string text) => text.Length > 300 ? text[..300] + "..." : text;
        static int Count(string text, string part)
        {
            var n = 0;
            for (var at = text.IndexOf(part, StringComparison.Ordinal); at >= 0; at = text.IndexOf(part, at + 1, StringComparison.Ordinal)) n++;
            return n;
        }
        const string TooLarge = """{"jsonrpc":"2.0","id":null,"error":{"code":-32600,"message":"request_too_large"}}""";
        const string Resolved = """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"jurisdiction_resolve","arguments":{"code":"ar.caba"}}}""";
        const string Ping = """{"jsonrpc":"2.0","id":4,"method":"ping"}""";
        var oversized = "{\"jsonrpc\":\"2.0\",\"id\":8,\"method\":\"tools/list\",\"params\":{\"pad\":\"" + new string('a', McpServer.MaxLineChars) + "\"}}";
        Check(oversized.Length > McpServer.MaxLineChars + 1, "fixture: the oversized line is longer than MaxLineChars + 1 (" + oversized.Length.ToString(CultureInfo.InvariantCulture) + " chars)");
        Check(new McpServer().Handle(oversized) == TooLarge, "fixture: Handle answers an oversized line with the same literal request_too_large line | " + Short(new McpServer().Handle(oversized) ?? "none"));

        // ---- a. the request_too_large reply ----
        foreach (var (label, stdin, unread) in new (string, string, string)[]
        {
            ("the oversized line first", oversized + "\n" + Resolved + "\n" + Ping + "\n", Resolved + "\n" + Ping + "\n"),
            ("the oversized line at end of input", oversized, ""),
        })
        {
            var expected = TooLarge + "\n" + (unread.Length == 0 ? "" : new McpServer().Handle(Resolved) + "\n" + new McpServer().Handle(Ping) + "\n");
            var working = new StringWriter(CultureInfo.InvariantCulture);
            var escapedWorking = "";
            Exception? returnedWorking = null;
            try { returnedWorking = McpServer.Run(new StringReader(stdin), working, new McpServer()); }
            catch (Exception error) { escapedWorking = error.GetType().FullName + ": " + error.Message; }
            Check(escapedWorking.Length == 0 && returnedWorking is null && working.ToString() == expected,
                "control (" + label + "): a working stdout gets the literal request_too_large line and then each later request's McpServer.Handle bytes in order, Run returns null | "
                + Short(working.ToString()) + " " + escapedWorking);
            foreach (var rejection in new Exception[] { new IOException("stdout full P5-39"), new ObjectDisposedException("stdout P5-39"), new InvalidOperationException("stdout rejected P5-39") })
            {
                var writer = new RejectingWriter(rejection);
                var reader = new StringReader(stdin);
                var escaped = "";
                Exception? returned = null;
                try { returned = McpServer.Run(reader, writer, new McpServer()); }
                catch (Exception error) { escaped = error.GetType().FullName + ": " + error.Message; }
                var rest = reader.ReadToEnd();
                Check(escaped.Length == 0 && ReferenceEquals(returned, rejection) && writer.Attempts == 1 && rest == unread,
                    "stdout throws " + rejection.GetType().Name + " on the request_too_large reply (" + label + "): nothing escapes McpServer.Run, which returns that exception, one write attempt, serving stops (the rest of stdin unread) | escaped "
                    + (escaped.Length == 0 ? "nothing" : escaped) + " attempts " + writer.Attempts.ToString(CultureInfo.InvariantCulture) + " rest " + JsonSerializer.Serialize(Short(rest)));
            }
        }

        // ---- b. the two-argument overload discards the failure ----
        {
            var stdin = oversized + "\n" + Resolved + "\n" + Ping + "\n";
            var writer = new RejectingWriter(new IOException("stdout full P5-39 two-argument"));
            var reader = new StringReader(stdin);
            var escaped = "";
            try { McpServer.Run(reader, writer); }
            catch (Exception error) { escaped = error.GetType().FullName + ": " + error.Message; }
            var rest = reader.ReadToEnd();
            Check(escaped.Length == 0 && writer.Attempts == 1 && rest == Resolved + "\n" + Ping + "\n",
                "PINNED AS MEASURED: the two-argument Run(input, output) with a rejecting stdout returns normally and discards the exception (nothing escapes, one write attempt, serving stops); only the three-argument overload reports it, which interfaces/mcp/Program.cs calls | escaped "
                + (escaped.Length == 0 ? "nothing" : escaped) + " attempts " + writer.Attempts.ToString(CultureInfo.InvariantCulture) + " rest " + JsonSerializer.Serialize(Short(rest)));
            var working = new StringWriter(CultureInfo.InvariantCulture);
            McpServer.Run(new StringReader(Resolved + "\n" + Ping + "\n"), working);
            Check(working.ToString() == new McpServer().Handle(Resolved) + "\n" + new McpServer().Handle(Ping) + "\n",
                "control: over a working stdout the two-argument overload answers exactly like the three-argument one | " + Short(working.ToString()));
            var twoArgument = typeof(McpServer).GetMethod("Run", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static, null, new[] { typeof(TextReader), typeof(TextWriter) }, null);
            var threeArgument = typeof(McpServer).GetMethod("Run", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static, null, new[] { typeof(TextReader), typeof(TextWriter), typeof(McpServer) }, null);
            Check(twoArgument is { IsPublic: true, IsStatic: true } && twoArgument.ReturnType == typeof(void)
                && threeArgument is { IsPublic: true, IsStatic: true } && threeArgument.ReturnType == typeof(Exception),
                "Run: a public static void two-argument overload (the discarding one) and a public static Exception? three-argument overload | "
                + (twoArgument?.ReturnType.FullName ?? "<missing>") + " / " + (threeArgument?.ReturnType.FullName ?? "<missing>"));
            var serverPath = Path.Combine(root, "interfaces", "mcp", "McpServer.cs");
            var serverSource = File.Exists(serverPath) ? DocUpdateLinkTests.CodeOf(File.ReadAllText(serverPath).ReplaceLineEndings("\n")) : "";
            var markers = Count(serverSource, "public static void Run(");
            Check(markers == 1 && serverSource.Contains("public static void Run(TextReader input, TextWriter output) => Run(input, output, new McpServer());", StringComparison.Ordinal),
                "the end marker tests/mcp/RepeatedEnvelopeKeyTests.cs's P10-36 static pin searches for (\"public static void Run(\") occurs exactly once in McpServer.cs, on the discarding overload: making that overload internal must update that pin | markers "
                + markers.ToString(CultureInfo.InvariantCulture));
        }

        // ---- c. the "mcp stdout failed" stderr line stays one line ----
        {
            static int Lines(string text) => text.ReplaceLineEndings("\n").Split('\n').Length;
            // A replica of the interfaces/mcp/Program.cs statement pinned below.
            static string Line(Exception failure)
            {
                string? failureMessage = failure.Message;
                return "mcp stdout failed: " + failure.GetType().FullName + ": " + (failureMessage?.ReplaceLineEndings(" ") ?? "");
            }
            static string Unfolded(Exception failure) => "mcp stdout failed: " + failure.GetType().FullName + ": " + failure.Message;
            var programPath = Path.Combine(root, "interfaces", "mcp", "Program.cs");
            // P5-41 documented delta: Program.cs is read with ProgramDeltaP541 reversed (the P5-39 text; RunP5_41 pins the new statement).
            var program = File.Exists(programPath) ? DocUpdateLinkTests.CodeOf(ReverseDelta(File.ReadAllText(programPath).ReplaceLineEndings("\n"), ProgramDeltaP541) ?? "") : "";
            const string Statement = "try { string? failureMessage=stdoutFailure.Message; Console.Error.WriteLine(\"mcp stdout failed: \"+stdoutFailure.GetType().FullName+\": \"+(failureMessage?.ReplaceLineEndings(\" \")??\"\")); } catch(Exception) { }";
            Check(Count(program, Statement) == 1 && Count(program, "mcp stdout failed") == 1,
                "interfaces/mcp/Program.cs writes the diagnostic exactly once, through the pinned statement that folds the message with ReplaceLineEndings(\" \") and prints a null Message as empty | occurrences "
                + Count(program, Statement).ToString(CultureInfo.InvariantCulture) + "/" + Count(program, "mcp stdout failed").ToString(CultureInfo.InvariantCulture));
            foreach (var (label, message) in new (string, string)[]
            {
                ("CRLF", "first P5-39\r\nsecond"),
                ("LF", "first P5-39\nsecond"),
                ("CR", "first P5-39\rsecond"),
                ("a trailing newline", "first P5-39\n"),
                ("a leading newline", "\nfirst P5-39"),
                ("two newlines in a row", "a\n\nb P5-39"),
                ("U+0085 NEL", "a\u0085b P5-39"),
                ("U+2028 LINE SEPARATOR", "a\u2028b P5-39"),
                ("no line break at all", "plain P5-39"),
            })
            {
                var failure = new IOException(message);
                var folded = Line(failure);
                Check(folded.StartsWith("mcp stdout failed: System.IO.IOException: ", StringComparison.Ordinal) && Lines(folded) == 1,
                    "the stderr line formula folds " + label + " into one line | " + JsonSerializer.Serialize(folded));
                if (label != "no line break at all")
                    Check(Lines(Unfolded(failure)) > 1,
                        "mutant self-test: the unfolded formula makes more than one line for " + label + " | " + JsonSerializer.Serialize(Unfolded(failure)));
            }
            Check(Line(new NullMessageException()) == "mcp stdout failed: " + typeof(NullMessageException).FullName + ": ",
                "a Message that is null prints as empty, so the line is not lost to a NullReferenceException inside the guarded write | " + JsonSerializer.Serialize(Line(new NullMessageException())));
            var threw = "";
            try { Line(new MessageGetterThrowsException()); }
            catch (Exception error) { threw = error.GetType().FullName ?? ""; }
            Check(threw == "System.InvalidOperationException",
                "PINNED AS MEASURED: a write exception whose Message getter throws makes the P5-39 formula throw (Program.cs replaced it in P5-41; RunP5_41 pins the type fallback) | " + (threw.Length == 0 ? "did not throw" : threw));
        }

        check(failures.Count == 0, "P5-39 mcp stdout edges: every check passed; failing (" + failures.Count.ToString(CultureInfo.InvariantCulture) + "): " + string.Join(" || ", failures));
    }

    // P5-41: the 'mcp stdout failed' stderr line falls back to types when the write exception's Message getter throws.
    // Oracles:
    //   a. interfaces/mcp/Program.cs is the P5-39 file plus the documented delta ProgramDeltaP541 (the stderr statement and
    //      its comment sentence): reversed, it gives the P5-39 text RunP5_39 section c reads; the new statement occurs once
    //      and "mcp stdout failed" once.
    //   b. Replica self-test of the new statement: for every P5-39 message (line breaks, null) it prints the P5-39 line
    //      byte for byte; for an exception whose Message getter throws it prints exactly one line
    //      "mcp stdout failed: <type>: <Message threw <the getter's exception type>>" (also two levels deep: only types are
    //      read), where the P5-39 replica (the mutant) throws and the line was lost.
    //   c. Real Release Bim.Mcp.dll (Linux; SKIP elsewhere: /bin/sh and /dev/full): an oversized first line (longer than
    //      MaxLineChars + 1, answered by Run's request_too_large reply) with stdout >/dev/full or 1</dev/null: exit 1,
    //      stdout empty, stderr exactly one line "mcp stdout failed: <type>: ..." (IOException / UnauthorizedAccessException
    //      as P5-37 measured), no unhandled exception. Its reach, stated: a real IOException has a readable Message, so the
    //      real run never reaches the throwing-getter fallback: only the replica (b) covers it (no probe in Program.cs can
    //      plant such an exception in a real process). The run overlaps P5-37 b and P5-39 section a: P5-37 b runs the same
    //      redirects and one-line stderr through a regular first reply, and P5-39 section a the same request_too_large
    //      reply in process; this is that reply through the real process, kept separate, not folded into P5-39 section a,
    //      because that section runs in process on every OS.
    //   d. P5-43: the wording of these headers, P5-39 section c's measured check and tests/cli/SkillListTests.cs header
    //      (width, oracle 19 wrapper sentence) is pinned on the sources. P5-45: that is a cross-executable pin (tests/mcp
    //      reads the tests/cli header; both headers state it), so a tests/cli run alone never checks that wording. The
    //      P5-39 and P5-41 headers of this file are pinned at most 125 columns too (width self-test on a planted header),
    //      and the P5-37 header since P5-47. Comment words come from the one class-level helper CommentWords (self-tested
    //      on a planted comment). P5-47: tests/mcp/TwiceReadToolTests.cs P5-38 calls CommentWords for the provenance
    //      paragraph (no inline copy left; CommentWords strips every leading '/', the P5-38 rule one '//': a stated
    //      difference, self-tested there, with no '///' line in that paragraph), and Wide shares its range finder
    //      CommentRange.
    //      Reach: section d runs only where tests/mcp runs whole, the core (ubuntu-latest) and core-windows
    //      (windows-latest) jobs through scripts/verify.ps1; the macOS job (ifc-portable, macos-latest) runs tests/mcp
    //      with BIM_TEST_P3_38_SECTION=9 only (P3-38 section 9), so it measures no section d check (the stated reach is
    //      read against .github/workflows/ci.yml and scripts/verify.ps1). P5-47: the verify.ps1 runs are read on the core,
    //      core-windows and ifc-portable job blocks, so a verify.ps1 job outside them does not change the stated reach
    //      (planted-job self-test). P5-49: beside the blocks, the whole-file tests/mcp/bin/Release count of ci.yml must
    //      equal the sum over the three blocks, so a job outside them that runs tests/mcp reds the reach as outside.
    //      P5-51: that count skips ci.yml comment lines (first non-blank character '#', on both sides; self-test: a
    //      comment line naming it outside the blocks keeps the reach); a '#' after content on a line is still counted, so
    //      a hit there fails closed (self-test). A column-0 '#' line after a run: | block keeps the job block (self-test).
    //      Unread, stated: tab-indented and one-line (flow) job forms; JobBlock finds no block for them, so a named job
    //      written so reds the reach (fails closed, self-test). P5-53: NonCommentLines also drops shell '#' lines inside
    //      run: | scalars (the ifc-portable section 9 step has some); a shell comment runs nothing, so that is harmless to
    //      the count (self-test: one naming tests/mcp/bin/Release in a planted outside job keeps the reach), and the
    //      per-block ifc-portable count skips comment lines too (self-test: a planted one in that block keeps the reach; the
    //      raw count, the mutant, reds it). The column-0 '#' self-test has a mutant, JobBlock without the '#' skip, that
    //      ends the block there; a flow-form core job planted in ci.yml reds the reach as core (fails closed, self-test).
    //      P5-54: the core and core-windows run: ./scripts/verify.ps1 counts, the ifc-portable verify.ps1 count and the
    //      runs-on, os: matrix and section 9 Contains checks read the blocks' non-comment lines (self-tests: a comment line
    //      naming verify.ps1 planted in each block keeps the reach, the raw read, the mutant, reds it; a comment holding the
    //      os: matrix or section 9 text no longer stands in for a changed line); the runs-on check matches a whole line, so
    //      a comment line never stood in (self-test, both reads red). The column-0 '#' mutant self-test re-runs the P5-51 c
    //      condition on the mutant block instead of comparing a hard-coded block.
    //      P5-55: NonCommentLines is a named helper outside Reach (self-test on a planted workflow: a column-0 '#', an
    //      indented '#' and a shell '#' line read as comments, a '#' after content kept); stated: a shell '#' line inside a
    //      run: | scalar is read as a comment too, though YAML holds it as scalar content (the shell runs nothing). The
    //      os: matrix and section 9 stand-in plants must change ci.yml text: an anchor not found once (its indentation
    //      moved) or a plant that changes nothing fails as '<label> not planted' (self-test). skipCommentLines is the one
    //      comment flag of Reach: it drives the counts and the Contains checks together (false, the mutant, reads raw), and
    //      the section 9 check matches the whole setting BIM_TEST_P3_38_SECTION=9 at a token boundary, followed on its
    //      line by a DOTNET_STARTUP_HOOKS= token (self-test: a prefixed key reds it; the substring Contains, the mutant,
    //      takes it).
    //      P5-56: HasSetting matches the setting only as the first token of its line, where a shell command starts: a
    //      setting after a '#' following content (foo # BIM_TEST_P3_38_SECTION=9 ...) or inside a quoted echo argument
    //      no longer stands in (planted self-tests; firstToken false, the mutant, the P5-55 any-token match, takes both).
    //      Stated, fails closed: a setting after ';', '&&' or '|', or on a one-line '- run:' line, is refused too
    //      (self-test); every ci.yml plant of section d goes through Plant (extra, renamed and flow jobs, the comment
    //      plants, the P5-54 verify.ps1 plants; Append is gone) and names its PlantLabel. The NonCommentLines self-test
    //      has a mutant that drops only column-0 '#' lines, keeping an indented comment. The NonCommentLines-before-Reach
    //      pin is read line by line (12-space static declarations of section d), not parsed as C# (self-test: one inside
    //      a Reach body is not listed). Reach's local read is ReadByCommentFlag, and the indentation-moved plant guard
    //      self-test re-indents only the anchor line (the P5-55 re-indent, the mutant, moved the next line too). The
    //      first-token rule alone refuses a '# ' comment line for section 9, so the P5-54 section 9 stand-in mutant turns
    //      off both rules (raw read, any token; self-test: the raw read alone still reds it).
    //      P5-57: Plant fails an empty anchor as 'not planted' (self-test on an empty workflow text), not by throwing;
    //      a setting after '&&' or a pipe is refused like ';' (planted self-tests beside it). The section-d markers are
    //      read by one helper, SectionD, for the inline read and Declarations. Stated: the 125-column limit is pinned on
    //      the headers only; section d's code and Check-message lines are not width-pinned. The P5-51 comment plant sits
    //      before jobs:, outside every job block. The column-0-only mutant is the indentedComments flag of NonCommentLines
    //      (false keeps an indented comment), so NonCommentLines stays the one comment-line filter (pinned).
    //      P5-59: the P5-51 comment plant is read against every job block of ci.yml (no job's JobBlock on the planted
    //      text holds it; self-test: planted under core, core's block holds it). The SectionD pin counts every SectionD(
    //      call minus its declaration (self-test: a planted third caller reading .Length is flagged; the P5-57 count of
    //      assignments only, the mutant, misses it); SectionD is declared once (pinned). This supersedes the P5-57
    //      'headers only' width statement: section d's P5-57 and P5-59 lines are at most 125 columns (wrapped, pinned:
    //      the NonCommentLines, Plant, SectionD and SectionDCallers helpers and the P5-57/P5-59 checks); the rest of
    //      section d's code and messages is not width-pinned.
    //      P5-61: SectionDCallers reads section d as plain text, so a commented-out caller counts too: the == 2 pin
    //      fails closed on it (self-test: a planted commented-out caller is counted, pinned at 3). JobNames, the P5-59 job
    //      read, has the P5-51 d limit: it lists only '  <job>:' lines, so a one-line (flow) job is not read, and a
    //      tab-indented line ends its read, so no job after it is listed (self-tests: a flow job planted beside the P5-51
    //      comment plant is not listed and the plant check holds; a planted tab-indented job line stops the list). Section
    //      d's lines over 125 columns outside the four width-pinned ranges are counted and the count pinned (173 at
    //      P5-61), not wrapped (the check lists them).
    //      P5-63: the two widest section-d lines outside the ranges are wrapped (the P5-45 reach and P5-47 extra-job
    //      check messages, 327 and 283 columns), so that count is now 171 (pinned). The ranges are half-open (stated
    //      beside CommentRange): the end-marker line is not in its range, so Wide never width-checks it and P5-61 c counts
    //      it as outside (self-tests: a planted 126-column end-marker line is not flagged; the PlantLabel end line is
    //      counted). JobNames reads a job key as written: a quoted job key is listed with its quotes ('  "core":' is not
    //      core) and a key with a trailing comment ('  core: # x') is not listed; a stated limit that fails closed (both
    //      planted in ci.yml red the reach as core). The P5-61 b flow-job plant names a failed comment plant as its cause
    //      (PlantCause, self-tested on an empty base).
    //      P5-65: the three widest section-d lines outside the ranges are wrapped (the P5-53 shell-comment and
    //      per-block and the P5-51 comment-line check messages, 234, 228 and 223 columns), so that count is now 168
    //      (pinned). The P5-63 and P5-65 checks have their own named ranges, inside the fourth width-pinned range
    //      (pinned; naming them leaves the count unchanged). The P5-59 a under-core and P5-63 b quoted and
    //      commented-core plants name their base, ci.yml, through PlantCause. This supersedes the P5-63 job-key
    //      statement: JobNames strips a trailing comment (from the first ' #') and unquotes a quoted key, so
    //      '  "core":' and '  core: # x' are both listed as core; the as-written read is the self-test mutant.
    //      JobBlock still reads the key as written, so both planted in ci.yml still red the reach as core (fails
    //      closed). The P5-61 b message text is pinned (a planted copy without PlantCause is flagged), not a count of
    //      PlantCause calls; P5-63 a counts the wide end-marker line by a closed read of the ranges, independent of
    //      the P5-61 c list.
    //      P5-67: the next two widest section-d lines outside the ranges are wrapped (the P5-55 plant-guard condition
    //      and the P5-54 verify.ps1 message, 222 and 218 columns), so that count is now 166 (pinned). This supersedes
    //      the P5-65 comment rule for quoted keys: one key read, JobKey, serves JobNames, and a quoted key is read to
    //      its closing quote (the next same quote; YAML escapes are not read, stated), so a ' #' inside it is no
    //      comment and a key holding a space is listed (planted self-test; the P5-65 read, the mutant, misses both).
    //      BlocksHolding reads the key as JobNames does (JobBlock with keyRead), so a plant under a quoted or
    //      commented core key is held by core's block (self-test; the as-written JobBlock, the mutant, misses it);
    //      Reach's JobBlock still reads the key as written, so both still red the reach as core (fails closed). The
    //      P5-65 c pin reads the P5-61 b message with whitespace collapsed (through CommentWords, the one collapse
    //      of this file, over the whole text): a reflowed copy still matches, the PlantLabel copy is still flagged
    //      (the exact read, the mutant, misses the reflowed copy). The P5-67 checks sit inside the P5-65 named range
    //      (it ends at the P5-55 e check), so they are width-pinned.
    //      P5-69: the next three widest section-d lines outside the ranges are wrapped (the P5-43 throwing-getter message
    //      and the P5-45 cross-executable message and macOS reach condition, 214, 209 and 208 columns), so that count is now
    //      163 (pinned) and the P5-67 a bound is lowered to the measured widest, 207. The P5-65 c collapse (Collapsed) maps
    //      every whitespace character but the line break to a space before CommentWords, still the one split of this file
    //      (P5-45 a), so a tab-reflowed copy still matches; it masks '/' around that call, so CommentWords' leading-'/'
    //      strip no longer lets a //-commented copy satisfy the pin (planted self-tests; the space-only split and the
    //      unmasked read, the mutants, miss them). JobKey readings, planted and pinned (YAML escapes are still not read):
    //      the empty quoted key '  "":' reads as empty and is not listed; a key with an escaped quote ('it''s' or "a\"b")
    //      ends at that quote, which no ':' follows, so it is not listed (the P5-65 read keeps both). CI evidence of P5-67:
    //      P5-67 red 47652105975 and green 47654827212.
    //      P5-71: the next three widest section-d lines outside the ranges are wrapped (the P5-45 width and collapse
    //      self-test messages and the P5-43 oracle 19 message, 207, 206 and 202 columns), so that count is now 160 (pinned)
    //      and the P5-67 a bound is lowered to the measured widest, 201. Collapsed's '/' mask is the sentinel U+0004 (stated
    //      beside it): a U+0004 already in a text reads as '/' after the collapse (planted: a copy of the P5-61 b message
    //      with U+0004 for its '/' still satisfies the pin); this file holds none (pinned). A core job written with an
    //      escaped quoted key ("\u0063ore":, which YAML reads as core) is listed as written, not as core: Reach reds the
    //      reach as core and BlocksHolding names the as-written key for a plant under it (fails closed, planted). The P5-45
    //      a check also pins that Collapsed calls CommentWords (a planted bypass is flagged). CI evidence of P5-69: P5-69
    //      red 47725750958 and green 47727087035.
    //      P5-73: the next three widest section-d lines outside the ranges are wrapped (the P5-43 P5-39-header message, the
    //      P5-45 reach Contains and the HasSetting line in Reach, 201, 199 and 196 columns), and the P5-45 a message tail
    //      (149), so that count is now 156 (pinned) and the P5-67 a bound is lowered to the measured widest, 195. This
    //      supersedes the P5-71 sentinel statement: Collapsed uses an escaped mask ('/' as U+0004 's', a U+0004 as U+0004
    //      'e', both undone after the call), so every text reads back as itself: the P5-71 a U+0004 copy is now flagged
    //      (re-pinned; the P5-71 sentinel read is the mutant). JobKey still reads a double-quoted key's YAML escapes as
    //      written (stated, so the escaped core key reds the reach as core); yamlEscapes true, the mutant, reads them (it
    //      reads that key as core, planted). CollapsedCallsWords reads from Collapsed's declaration to the P561Pins one, so
    //      that end marker must follow Collapsed (a planted reorder is flagged). CI evidence of P5-71: P5-71 red 47825406653
    //      and green 47827324830.
    //      P5-75: the next five widest section-d lines outside the ranges are wrapped (the P5-43 Check condition, the
    //      core-windows runs-on line in Reach, the P5-45 b message and the P5-47 a and c messages, 195, 186, 185, 184 and
    //      184 columns), so that count is now 151 (pinned) and the P5-67 a bound is lowered to the measured widest, 183. The
    //      P5-69 paragraph drops its redundant lead-in (its CI evidence is kept as a sentence). JobKey's YAML escape read
    //      (yamlEscapes, the mutant) reads the run of backslashes before a double quote: an odd run escapes the quote, an
    //      even run is escaped backslashes, so "core\\": (which YAML reads as core\) ends at its closing quote (planted on a
    //      copy of ci.yml; Reach still reds it as core). Collapsed's markerMask masks the CommentWords sentinels too (U+0001
    //      as U+0004 'a', U+0002 as U+0004 'b', undone after the call), so a text holding them reads back as itself
    //      (planted; markerMask false, the mutant, ends the read at a U+0002 line; a U+0001 already read back, the start
    //      sentinel being the first line). CI evidence of P5-73: P5-73 red 47982836061 and green 47984439060.
    //      P5-77: the P5-75 c header check pins the whole markerMask sentence of the P5-75 paragraph, not a bare
    //      markerMask (planted: a copy of this header with that sentence replaced by a stray markerMask mention is
    //      flagged; the bare read, the mutant, passes it). CI evidence of P5-75: P5-75 red 48112262644 and green
    //      48117096664.
    //      P5-79: the P5-75 c and P5-77 a marker pin reads the whole header sentence, MarkerSentence, through its
    //      'reads back as itself' (planted: a copy of this header with that tail changed is flagged; the P5-77 first-clause
    //      read, the mutant, passes it), and the P5-77 a stray plant replaces the sentence's raw span across its lines. The
    //      P5-77 a check runs the bare markerMask read, the mutant, on the stray plant and pins that it passes. The
    //      P5-77 b and P5-79 header-citation messages show the header's tail (Tail, its last 300 characters), not Short's
    //      first 300. The marker literals of this header's read are written in three places (the p541 and wide541 reads,
    //      HeaderFirst and HeaderLast): the copies are pinned equal (planted: a wide541 read with another end marker is
    //      flagged), not shared, since sharing would shorten the 127-column p541 line, one of the 151 pinned. The P5-75
    //      Collapsed comment words the marker mask as this header does (pinned; the P5-75 'also masks' wording planted
    //      back is flagged). CI evidence of P5-77: P5-77 red 48247668463 and green 48250487618.
    static void RunP5_41(string root, string dotnet, string mcpDll, Action<bool, string> check)
    {
        var failures = new List<string>();
        void Check(bool condition, string name)
        {
            if (condition) check(true, "P5-41 mcp stderr fallback: " + name);
            else failures.Add(name);
        }
        static string Short(string text) => text.Length > 300 ? text[..300] + "..." : text;
        static int Count(string text, string part)
        {
            var n = 0;
            for (var at = text.IndexOf(part, StringComparison.Ordinal); at >= 0; at = text.IndexOf(part, at + 1, StringComparison.Ordinal)) n++;
            return n;
        }
        static int Lines(string text) => text.ReplaceLineEndings("\n").Split('\n').Length;

        // ---- a. static: the documented delta and the new statement ----
        var programPath = Path.Combine(root, "interfaces", "mcp", "Program.cs");
        var raw = File.Exists(programPath) ? File.ReadAllText(programPath).ReplaceLineEndings("\n") : "";
        var reversed = ReverseDelta(raw, ProgramDeltaP541);
        Check(reversed is not null && Count(reversed, ProgramDeltaP541[1].Old) == 1,
            "interfaces/mcp/Program.cs with ProgramDeltaP541 reversed holds the P5-39 statement once (each delta text occurs exactly once in the current file)");
        var program = DocUpdateLinkTests.CodeOf(raw);
        const string Statement = "try { string failureText; try { failureText=stdoutFailure.Message?.ReplaceLineEndings(\" \")??\"\"; } catch(Exception getterFailure) { failureText=\"<Message threw \"+getterFailure.GetType().FullName+\">\"; } Console.Error.WriteLine(\"mcp stdout failed: \"+stdoutFailure.GetType().FullName+\": \"+failureText); } catch(Exception) { }";
        Check(Count(program, Statement) == 1 && Count(program, "mcp stdout failed") == 1,
            "interfaces/mcp/Program.cs writes the diagnostic once, through the pinned P5-41 statement (fold, null as empty, a throwing Message getter replaced by its exception type) | occurrences "
            + Count(program, Statement).ToString(CultureInfo.InvariantCulture) + "/" + Count(program, "mcp stdout failed").ToString(CultureInfo.InvariantCulture));

        // ---- b. replica self-test ----
        // A replica of the P5-41 statement pinned above, and of the P5-39 one (the mutant for a throwing getter).
        static string Line(Exception stdoutFailure)
        {
            string failureText;
            try { failureText = stdoutFailure.Message?.ReplaceLineEndings(" ") ?? ""; }
            catch (Exception getterFailure) { failureText = "<Message threw " + getterFailure.GetType().FullName + ">"; }
            return "mcp stdout failed: " + stdoutFailure.GetType().FullName + ": " + failureText;
        }
        static string LineP539(Exception failure)
        {
            string? failureMessage = failure.Message;
            return "mcp stdout failed: " + failure.GetType().FullName + ": " + (failureMessage?.ReplaceLineEndings(" ") ?? "");
        }
        foreach (var failure in new Exception[] { new IOException("first P5-41\r\nsecond"), new IOException("a\nb\rc\u0085d\u2028e"), new IOException("plain P5-41"), new NullMessageException() })
            Check(Line(failure) == LineP539(failure) && Lines(Line(failure)) == 1,
                "the P5-41 formula prints the P5-39 line byte for byte when Message can be read (" + JsonSerializer.Serialize(LineP539(failure)) + ") | " + JsonSerializer.Serialize(Line(failure)));
        var getter = new MessageGetterThrowsException();
        var expected = "mcp stdout failed: " + typeof(MessageGetterThrowsException).FullName + ": <Message threw System.InvalidOperationException>";
        Check(Line(getter) == expected && Lines(Line(getter)) == 1,
            "a write exception whose Message getter throws prints exactly " + JsonSerializer.Serialize(expected) + " | " + JsonSerializer.Serialize(Line(getter)));
        var twoLevels = new DoubleMessageGetterThrowsException();
        var expectedTwo = "mcp stdout failed: " + typeof(DoubleMessageGetterThrowsException).FullName + ": <Message threw " + typeof(MessageGetterThrowsException).FullName + ">";
        Check(Line(twoLevels) == expectedTwo,
            "two levels: only types are read, so the getter's own throwing Message is never touched | " + JsonSerializer.Serialize(Line(twoLevels)));
        var mutant = "";
        try { LineP539(getter); }
        catch (Exception error) { mutant = error.GetType().FullName ?? ""; }
        Check(mutant == "System.InvalidOperationException",
            "mutant self-test: the P5-39 formula throws for that exception (the line Program.cs used to drop) | " + (mutant.Length == 0 ? "did not throw" : mutant));

        // ---- c. real process: oversized first line, failing stdout (Linux) ----
        if (!OperatingSystem.IsLinux())
            Console.WriteLine("SKIP P5-41 mcp stderr fallback: the real oversized-line run needs /bin/sh and /dev/full (Linux)");
        else
        {
            var oversized = "{\"jsonrpc\":\"2.0\",\"id\":8,\"method\":\"tools/list\",\"params\":{\"pad\":\"" + new string('a', McpServer.MaxLineChars) + "\"}}";
            const string Ping = """{"jsonrpc":"2.0","id":4,"method":"ping"}""";
            Check(oversized.Length > McpServer.MaxLineChars + 1, "fixture: the oversized line is longer than MaxLineChars + 1");
            foreach (var (redirect, type) in new[] { (">/dev/full", "System.IO.IOException"), ("1</dev/null", "System.UnauthorizedAccessException") })
            {
                var start = new ProcessStartInfo("/bin/sh") { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
                    StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false) };
                start.ArgumentList.Add("-c"); start.ArgumentList.Add("exec \"$@\" " + redirect); start.ArgumentList.Add("sh"); start.ArgumentList.Add(dotnet);
                start.ArgumentList.Add(mcpDll);
                (int Exit, string Out, string Err) run;
                using (var process = Process.Start(start) ?? throw new InvalidOperationException("MCP process did not start: /bin/sh"))
                {
                    var stdout = process.StandardOutput.ReadToEndAsync();
                    var stderr = process.StandardError.ReadToEndAsync();
                    try { process.StandardInput.Write(oversized + "\n" + Ping + "\n"); process.StandardInput.Close(); } catch (IOException) { }
                    if (!process.WaitForExit(120000)) { process.Kill(true); run = (-1, "<timed out>", ""); }
                    else { process.WaitForExit(); run = (process.ExitCode, stdout.Result, stderr.Result); }
                }
                var prefix = "mcp stdout failed: " + type + ": ";
                var err = run.Err.EndsWith('\n') ? run.Err[..^1] : run.Err;
                Check(run.Exit == 1 && run.Out.Length == 0 && err.StartsWith(prefix, StringComparison.Ordinal) && Lines(err) == 1 && run.Err.EndsWith('\n')
                    && !run.Err.Contains("Unhandled exception", StringComparison.Ordinal),
                    "real Bim.Mcp.dll, an oversized first line (request_too_large reply) with stdout " + redirect + " (Linux): exit 1, stdout empty, stderr exactly one line '" + prefix + "...', no unhandled exception | exit "
                    + run.Exit.ToString(CultureInfo.InvariantCulture) + " out " + JsonSerializer.Serialize(Short(run.Out)) + " err " + JsonSerializer.Serialize(Short(run.Err)));
            }
        }

        // ---- d. P5-43: the wording of these oracles (text-only clauses, pinned on the sources) ----
        {
            var herePath = Path.Combine(root, "tests", "mcp", "StdoutFailureToolTests.cs");
            var here = File.Exists(herePath) ? File.ReadAllText(herePath).ReplaceLineEndings("\n") : "";
            var p539 = CommentWords(here, "// P5-39: the remaining MCP stdout edges", "static void RunP5_39(");
            var p541 = CommentWords(here, "// P5-41: the 'mcp stdout failed' stderr line falls back", "static void RunP5_41(");
            Check(p541.Contains("a real IOException has a readable Message, so the real run never reaches the"
                    + " throwing-getter fallback: only the replica (b) covers it", StringComparison.Ordinal),
                "P5-43: the P5-41 header states that the real Bim.Mcp.dll run (c) cannot reach the throwing-getter"
                + " fallback (a real IOException's Message is readable; only the replica covers it) | " + Short(p541));
            Check(p541.Contains("overlaps P5-37 b and P5-39 section a", StringComparison.Ordinal),
                "P5-43: the P5-41 header states the overlap of the real oversized-line run with P5-37 b and P5-39 section a | " + Short(p541));
            var stale = "guarded write " + "drops the line";
            Check(p539.Length > 0 && !p539.Contains("drops the line", StringComparison.Ordinal) && p539.Contains("RunP5_41 pins the fallback", StringComparison.Ordinal)
                && !here.Contains(stale, StringComparison.Ordinal),
                "P5-43: neither the P5-39 header nor its PINNED AS MEASURED check text says Program.cs drops the line"
                + " (P5-41 replaced it; the P5-39 header points to RunP5_41) | header " + Short(p539));
            var cliPath = Path.Combine(root, "tests", "cli", "SkillListTests.cs");
            var cli = File.Exists(cliPath) ? File.ReadAllText(cliPath).ReplaceLineEndings("\n") : "";
            var headerLines = cli.Split('\n').TakeWhile(line => !line.StartsWith("internal static class SkillListTests", StringComparison.Ordinal)).ToArray();
            var wide = headerLines.Select((line, index) => (Line: index + 1, line.Length)).Where(entry => entry.Length > 125).ToArray();
            Check(cli.Length > 0 && headerLines.Length < cli.Split('\n').Length && wide.Length == 0,
                "P5-43: tests/cli/SkillListTests.cs header lines are at most 125 characters (the file's comment width) | wider: "
                + string.Join(", ", wide.Select(entry => entry.Line.ToString(CultureInfo.InvariantCulture) + " (" + entry.Length.ToString(CultureInfo.InvariantCulture) + ")")));
            var oracle19 = CommentWords(cli, "//  19. P5-39", "internal static class SkillListTests");
            Check(oracle19.Contains("the leading System.InvalidOperationException is the wrapper Run's fallback builds", StringComparison.Ordinal),
                "P5-43: tests/cli/SkillListTests.cs oracle 19 states that the two-level diagnostic's leading"
                + " System.InvalidOperationException is the wrapper Run's fallback builds | " + Short(oracle19));

            // P5-45 a: one comment-word collapse in this file, the shared CommentWords helper, self-tested on a planted comment.
            var collapseToken = "StringSplitOptions." + "RemoveEmptyEntries";
            var helperAt = here.IndexOf("    internal static string CommentWords(string source, string first, string last)\n", StringComparison.Ordinal);
            var helperEnd = helperAt < 0 ? -1 : here.IndexOf("\n    }\n", helperAt, StringComparison.Ordinal);
            var collapseAt = here.IndexOf(collapseToken, StringComparison.Ordinal);
            // P5-71: Collapsed's body (its declaration up to the P561Pins one) calls CommentWords once; a planted
            // bypass copy (the call renamed) is flagged. The markers are split so this read does not find itself.
            static bool CollapsedCallsWords(string source)
            {
                var at = source.IndexOf("static string Collap" + "sed(", StringComparison.Ordinal);
                var end = at < 0 ? -1 : source.IndexOf("int P561" + "Pins(", at, StringComparison.Ordinal);
                return end >= 0 && Count(source[at..end], "Comment" + "Words(") == 1;
            }
            var bypassed = Plant(here, "Comment" + "Words(\"\\u0001\\n\"", "Words(\"\\u0001\\n\"");
            Check(Count(here, collapseToken) == 1 && helperAt >= 0 && collapseAt > helperAt && collapseAt < helperEnd
                && CollapsedCallsWords(here) && bypassed.Length > 0 && !CollapsedCallsWords(bypassed),
                "P5-45: this file collapses comment words in one place only, inside the class-level CommentWords helper, shared by section d's Collapsed (no ad-hoc copy) | collapses "
                + Count(here, collapseToken).ToString(CultureInfo.InvariantCulture) + " helper at "
                + helperAt.ToString(CultureInfo.InvariantCulture)
                + " / P5-71: Collapsed calls CommentWords: " + (CollapsedCallsWords(here) ? "yes" : "no") + ", "
                + PlantLabel("bypass copy", bypassed) + ": " + (CollapsedCallsWords(bypassed) ? "calls" : "flagged"));
            const string Planted = "class Planted\n{\n    // Planted header (P5-45):   two  spaces\n\t//     indented   continuation\n///triple slash line\n"
                + "    // last comment line\n    static void Planted(\n}\n";
            var plantedWords = CommentWords(Planted, "// Planted header (P5-45)", "static void Planted(");
            Check(plantedWords == "Planted header (P5-45): two spaces indented continuation triple slash line last comment line",
                "P5-45: the comment-word collapse self-test on a planted comment (markers removed, whitespace runs"
                + " collapsed, stops before the end-marker line) | " + JsonSerializer.Serialize(plantedWords));
            Check(CommentWords(Planted, "// Not planted", "static void Planted(") == "" && CommentWords(Planted, "// Planted header (P5-45)", "static void Missing(") == ""
                && CommentWords(Planted, "// Planted header (P5-45)", "last comment line") == "Planted header (P5-45): two spaces indented continuation triple slash line",
                "P5-45: the collapse self-test: a missing first or last marker gives the empty text, and the last marker's own line is excluded");

            // P5-45 b: the P5-39 and P5-41 headers of this file are at most 125 columns (the comment width, as P5-43 pins for tests/cli).
            static string Wide(string source, string first, string last)
            {
                var lines = source.Split('\n');
                var (start, end) = CommentRange(lines, first, last);
                if (start < 0) return "<header not found>";
                return string.Join(", ", Enumerable.Range(start, end - start).Where(index => lines[index].Length > 125)
                    .Select(index => (index + 1).ToString(CultureInfo.InvariantCulture) + " (" + lines[index].Length.ToString(CultureInfo.InvariantCulture) + ")"));
            }
            var wide539 = Wide(here, "// P5-39: the remaining MCP stdout edges", "static void RunP5_39(");
            var wide541 = Wide(here, "// P5-41: the 'mcp stdout failed' stderr line falls back", "static void RunP5_41(");
            Check(wide539.Length == 0 && wide541.Length == 0,
                "P5-45: the P5-39 and P5-41 headers of tests/mcp/StdoutFailureToolTests.cs are at most 125 characters"
                + " per line | P5-39 wider: " + wide539 + "; P5-41 wider: " + wide541);
            var plantedWide = "x\n// Planted width\n// " + new string('w', 123) + "\n// " + new string('w', 122) + "\nstatic void End(\n";
            Check(Wide(plantedWide, "// Planted width", "static void End(") == "3 (126)" && Wide(plantedWide, "// Absent", "static void End(") == "<header not found>",
                "P5-45: the width self-test flags a planted 126-character header line, keeps a 125-character one and"
                + " refuses a missing header | " + Wide(plantedWide, "// Planted width", "static void End("));

            // P5-45 c: the cross-executable wording pin is stated in both headers.
            Check(p541.Contains("P5-45: that is a cross-executable pin (tests/mcp reads the tests/cli header; both headers state it)", StringComparison.Ordinal),
                "P5-45: the P5-41 header states that section d pins tests/cli/SkillListTests.cs wording from tests/mcp (cross-executable) | " + Short(p541));
            var cliHeader = CommentWords(cli, "// Wording pins, stated (P5-45)", "internal static class SkillListTests");
            Check(cliHeader.Contains("are pinned from the other test executable, tests/mcp/StdoutFailureToolTests.cs RunP5_41 section d (cross-executable)", StringComparison.Ordinal)
                && cliHeader.Contains("a tests/cli run alone (the macOS job) does not check them", StringComparison.Ordinal),
                "P5-45: the tests/cli/SkillListTests.cs header states that its width and oracle 19 wording are pinned"
                + " from tests/mcp (cross-executable) and not by a tests/cli run alone | " + Short(cliHeader));

            // P5-45 d: the reach of section d, stated in the P5-41 header and read against the workflow.
            Check(p541.Contains("section d runs only where tests/mcp runs whole, the core (ubuntu-latest) and core-windows"
                    + " (windows-latest) jobs through scripts/verify.ps1", StringComparison.Ordinal)
                && p541.Contains("the macOS job (ifc-portable, macos-latest) runs tests/mcp with"
                    + " BIM_TEST_P3_38_SECTION=9 only (P3-38 section 9), so it measures no section d check",
                    StringComparison.Ordinal),
                "P5-45: the P5-41 header names the jobs that measure section d (core, core-windows) and states that the macOS job runs no tests/mcp section but 9 | " + Short(p541));
            var ciPath = Path.Combine(root, ".github", "workflows", "ci.yml");
            var ci = File.Exists(ciPath) ? File.ReadAllText(ciPath).ReplaceLineEndings("\n") : "";
            var verifyPath = Path.Combine(root, "scripts", "verify.ps1");
            var verify = File.Exists(verifyPath) ? File.ReadAllText(verifyPath).ReplaceLineEndings("\n") : "";
            // P5-47 b: read on the job blocks (from the "  <job>:" line to the next line indented at most two spaces).
            // P5-49: whitespace-only lines are blank (YAML), so one inside a run: | block scalar never ends the job block.
            // P5-53: skipHashLines false is the self-test mutant: a non-blank line not starting with three spaces whose first
            // non-blank character is # ends the block (P5-54 wording).
            // P5-67: keyRead true finds the job's line by the JobNames key read (JobKey), for BlocksHolding; Reach
            // keeps the as-written read (false), so a quoted or commented core key still reds it (fails closed).
            static string JobBlock(string workflow, string job, bool skipHashLines = true, bool keyRead = false)
            {
                var lines = workflow.Split('\n');
                var starts = Enumerable.Range(0, lines.Length)
                    .Where(index => keyRead ? JobKey(lines[index]) == job : lines[index] == "  " + job + ":").ToArray();
                if (starts.Length != 1) return "";
                var start = starts[0];
                var end = Array.FindIndex(lines, start + 1, line => line.Trim().Length > 0 && !line.StartsWith("   ", StringComparison.Ordinal)
                    && !(skipHashLines && line.TrimStart().StartsWith('#')));
                return string.Join("\n", lines[start..(end < 0 ? lines.Length : end)]) + "\n";
            }
            // P5-55 a: the one comment-line filter of section d, lifted out of Reach and self-tested below: a line whose
            // first non-blank character is '#' is a comment (a column-0 '#', an indented YAML comment and a shell '#' line
            // inside a run: | scalar alike, stated); a '#' after content on a line is kept. P5-57: indentedComments false is
            // the self-test mutant (only column-0 '#' lines dropped, an indented comment kept), a flag, not a second filter.
            static string NonCommentLines(string text, bool indentedComments = true) =>
                string.Join("\n", text.Split('\n').Where(line =>
                    !(indentedComments ? line.TrimStart() : line).StartsWith('#')));
            // P5-55 b: a plant must change ci.yml text (the anchor found once, the result different); "" otherwise, reported
            // as '<label> not planted' (an anchor whose indentation moved is not found). P5-56: every ci.yml plant of
            // section d goes through Plant and names its PlantLabel. P5-57: an empty anchor is not planted (no Count
            // over "").
            static string Plant(string workflow, string from, string to)
            {
                if (from.Length == 0 || Count(workflow, from) != 1) return "";
                var planted = workflow.Replace(from, to, StringComparison.Ordinal);
                return planted == workflow ? "" : planted;
            }
            static string PlantLabel(string label, string planted) => label + (planted.Length > 0 ? " planted" : " not planted");
            // P5-56: the number of lines that differ between two texts of one line count (-1 when the counts differ).
            static int ChangedLines(string before, string after)
            {
                var a = before.Split('\n');
                var b = after.Split('\n');
                return a.Length != b.Length ? -1 : Enumerable.Range(0, a.Length).Count(index => a[index] != b[index]);
            }
            // P5-49: wholeFileCount keeps the whole-file tests/mcp/bin/Release count beside the block reach ("outside"
            // when a job outside the three named blocks runs it); false is the P5-47 block-only reach, the self-test mutant.
            // P5-51: skipCommentLines drops lines whose first non-blank character is '#' from both sides of that count;
            // false is the P5-49 count, the self-test mutant (a comment hit outside the blocks reds it as outside).
            // P5-54/P5-55: the same one flag drives the verify.ps1 counts and the runs-on, os: matrix and section 9 checks:
            // false, the self-test mutant, reads the raw blocks, comment lines included (P5-54's second flag merged).
            // P5-55 d: a setting matches whole: the token "key=value" bounded by whitespace or the line ends, followed by a
            // token starting with `next`; tokenBoundary false is the self-test mutant, the P5-45 substring Contains.
            // P5-56: the setting must be the first token of its line (where a shell command starts); firstToken false is the
            // self-test mutant, the P5-55 match at any token (a setting after 'foo #' or in a quoted echo stood in).
            static bool HasSetting(string text, string setting, string next, bool tokenBoundary = true, bool firstToken = true)
            {
                if (!tokenBoundary) return text.Contains(setting + " " + next, StringComparison.Ordinal);
                foreach (var line in text.Split('\n'))
                {
                    var tokens = line.Split(' ', '\t').Where(token => token.Length > 0).ToArray();
                    for (var i = 0; i + 1 < tokens.Length && (i == 0 || !firstToken); i++)
                        if (tokens[i] == setting && tokens[i + 1].StartsWith(next, StringComparison.Ordinal)) return true;
                }
                return false;
            }
            static string Reach(string workflow, bool wholeFileCount = true, bool skipCommentLines = true, bool tokenBoundary = true,
                bool firstToken = true)
            {
                var core = JobBlock(workflow, "core");
                var windows = JobBlock(workflow, "core-windows");
                var portable = JobBlock(workflow, "ifc-portable");
                var wrong = new List<string>();
                const string McpRelease = "tests/mcp/bin/Release";
                string ReadByCommentFlag(string text) => skipCommentLines ? NonCommentLines(text) : text;
                var coreRead = ReadByCommentFlag(core);
                var windowsRead = ReadByCommentFlag(windows);
                var portableRead = ReadByCommentFlag(portable);
                if (wholeFileCount && Count(ReadByCommentFlag(workflow), McpRelease) != Count(coreRead + windowsRead + portableRead, McpRelease)) wrong.Add("outside");
                if (!coreRead.Contains("\n    runs-on: ubuntu-latest\n", StringComparison.Ordinal) || Count(coreRead, "run: ./scripts/verify.ps1") != 1) wrong.Add("core");
                if (!windowsRead.Contains("\n    runs-on: windows-latest\n", StringComparison.Ordinal)
                    || Count(windowsRead, "run: ./scripts/verify.ps1") != 1) wrong.Add("core-windows");
                if (!portableRead.Contains("os: [windows-latest, macos-latest]", StringComparison.Ordinal) || Count(portableRead, "verify.ps1") != 0
                    || !HasSetting(portableRead, "BIM_TEST_P3_38_SECTION=9", "DOTNET_STARTUP_HOOKS=",
                        tokenBoundary, firstToken)
                    || Count(portableRead, McpRelease) != 1) wrong.Add("ifc-portable");
                return string.Join(", ", wrong);
            }
            Check(ci.Length > 0 && Reach(ci).Length == 0
                && verify.Contains("Invoke-EvidenceCommand mcp-contract $Dotnet @('run','--project',\"$root/tests/mcp\"", StringComparison.Ordinal),
                "P5-45: the stated reach matches the workflow: core (ubuntu-latest) and core-windows (windows-latest) run"
                + " scripts/verify.ps1, which runs tests/mcp whole; the one macOS tests/mcp run is the"
                + " BIM_TEST_P3_38_SECTION=9 step (P5-47: read on the core, core-windows and ifc-portable job blocks)"
                + " | wrong: " + Reach(ci));
            const string PortableLine = "\n  ifc-portable:\n";
            const string ExtraJob = "\n  extra-verify:\n    runs-on: macos-latest\n    steps:\n      - run: ./scripts/verify.ps1\n";
            var plantedExtra = Plant(ci, PortableLine, ExtraJob + "  ifc-portable:\n");
            var wholeFile = Count(plantedExtra, "run: ./scripts/verify.ps1") == 2;
            Check(plantedExtra.Length > 0 && Reach(plantedExtra).Length == 0 && !wholeFile,
                "P5-47: block-anchored reach self-test: " + PlantLabel("an extra verify.ps1 job", plantedExtra)
                + ": a planted extra verify.ps1 job between core-windows and ifc-portable does not red it (the P5-45"
                + " whole-file count, the mutant, does) | wrong: " + Reach(plantedExtra));
            var plantedRenamed = Plant(ci, "\n  core:\n", "\n  core-renamed:\n");
            var plantedInside = Plant(ci, "\n  native-build:\n", "\n      - run: ./scripts/verify.ps1\n  native-build:\n");
            Check(plantedRenamed.Length > 0 && Reach(plantedRenamed) == "core" && plantedInside.Length > 0 && Reach(plantedInside) == "ifc-portable",
                "P5-47: block-anchored reach self-test: a renamed core job reds core, a verify.ps1 step planted at the end of the ifc-portable block reds ifc-portable | "
                + PlantLabel("renamed core", plantedRenamed) + ": " + Reach(plantedRenamed) + " / " + PlantLabel("verify.ps1 step", plantedInside) + ": " + Reach(plantedInside));

            // P5-49 a: block scalars. A whitespace-only line (column 0 included) inside a run: | block is scalar content and
            // does not end the job block. Stated limit: a non-empty column-0 line ends a YAML block scalar (it cannot be its
            // content), so JobBlock ends the job there too, as YAML does; a column-0 '#' line stays inside (P5-47 rule).
            const string ScalarJobs = "jobs:\n  scalar-job:\n    runs-on: ubuntu-latest\n    steps:\n      - run: |\n          echo one\n\n  \n \n"
                + "          echo two\n      - name: after-scalar\n  next-job:\n    runs-on: macos-latest\n";
            var scalarBlock = JobBlock(ScalarJobs, "scalar-job");
            Check(scalarBlock.Contains("\n      - name: after-scalar\n", StringComparison.Ordinal) && !scalarBlock.Contains("next-job", StringComparison.Ordinal),
                "P5-49: JobBlock self-test: a planted run: | block holding empty and whitespace-only lines (two spaces, one space) keeps the job block"
                + " to its next job | block " + JsonSerializer.Serialize(Short(scalarBlock)));
            const string ColumnZero = "jobs:\n  column-zero:\n    steps:\n      - run: |\n          echo one\ntop-level: 1\n          echo two\n";
            Check(JobBlock(ColumnZero, "column-zero") == "  column-zero:\n    steps:\n      - run: |\n          echo one\n",
                "P5-49: JobBlock stated limit, self-tested: a non-empty column-0 line after a planted run: | block ends the job block (YAML ends the"
                + " scalar there) | block " + JsonSerializer.Serialize(JobBlock(ColumnZero, "column-zero")));
            const string ReleaseLine = "\n          tests_dll=\"$PWD/tests/mcp/bin/Release/";
            var plantedBlank = Plant(ci, ReleaseLine, "\n  " + ReleaseLine);
            Check(plantedBlank.Length > 0 && Reach(plantedBlank).Length == 0,
                "P5-49: a two-space whitespace-only line planted in the ifc-portable section 9 run: | block before its tests/mcp/bin/Release line"
                + " keeps the reach | " + PlantLabel("whitespace-only line", plantedBlank) + ", wrong: " + Reach(plantedBlank));

            // P5-49 b: the whole-file tests/mcp/bin/Release count is kept beside the block reach.
            const string ExtraMcp = "\n  extra-mcp:\n    runs-on: macos-latest\n    steps:\n      - run: dotnet tests/mcp/bin/Release/net8.0/Bim.Mcp.Tests.dll\n";
            var plantedMcp = Plant(ci, PortableLine, ExtraMcp + "  ifc-portable:\n");
            Check(plantedMcp.Length > 0 && Reach(plantedMcp) == "outside",
                "P5-49: whole-file reach self-test: a planted extra job outside the named blocks running tests/mcp/bin/Release (no verify.ps1)"
                + " reds the reach as outside | " + PlantLabel("extra tests/mcp job", plantedMcp) + ", wrong: " + Reach(plantedMcp));
            Check(plantedMcp.Length > 0 && Reach(plantedMcp, wholeFileCount: false).Length == 0 && Reach(plantedExtra).Length == 0,
                "P5-49: whole-file reach mutant: the P5-47 block-only reach does not red that planted job, and the P5-47 planted verify.ps1 job"
                + " still does not red the reach (no tests/mcp/bin/Release in it) | block-only: " + Reach(plantedMcp, wholeFileCount: false));

            // P5-51 a: the P5-41 header names the whole-file count beside the blocks (no "only by job blocks" sentence left).
            Check(!p541.Contains("not by whole-file counts", StringComparison.Ordinal)
                && p541.Contains("P5-49: beside the blocks, the whole-file tests/mcp/bin/Release count of ci.yml must equal the sum over the three blocks", StringComparison.Ordinal)
                && p541.Contains("P5-51: that count skips ci.yml comment lines", StringComparison.Ordinal)
                && p541.Contains("Unread, stated: tab-indented and one-line (flow) job forms", StringComparison.Ordinal),
                "P5-51: the P5-41 header no longer says ci.yml is read only on job blocks: it names the P5-49 whole-file tests/mcp/bin/Release"
                + " count, its comment-line rule and the unread job forms | " + Short(p541));

            // P5-51 b: comment lines are not counted (both sides); a '#' after content on a line is counted (fails closed).
            const string P551CommentLine = "# P5-51 planted: tests/mcp/bin/Release named in a comment line";
            var plantedComment = Plant(ci, "\njobs:\n", "\n" + P551CommentLine + "\njobs:\n");
            Check(plantedComment.Length > 0 && Reach(plantedComment).Length == 0 && Reach(plantedComment, skipCommentLines: false) == "outside",
                "P5-51: whole-file count self-test: a comment line naming tests/mcp/bin/Release outside the named blocks keeps the reach"
                + " (the P5-49 count, the mutant, reds it as outside) | " + PlantLabel("comment line", plantedComment)
                + ", wrong: " + Reach(plantedComment) + " / mutant: " + Reach(plantedComment, skipCommentLines: false));
            var plantedTrailing = Plant(ci, "\njobs:\n", "\njobs: # tests/mcp/bin/Release\n");
            Check(plantedTrailing.Length > 0 && Reach(plantedTrailing) == "outside",
                "P5-51: stated limit, self-tested: a '#' comment after content on a line is still counted, so a hit there reds the reach as"
                + " outside (fails closed) | " + PlantLabel("trailing comment", plantedTrailing) + ", wrong: " + Reach(plantedTrailing));

            // P5-51 c: a column-0 '#' line after a run: | block (YAML: a comment line, the scalar ends) keeps the job block.
            const string HashJobs = "jobs:\n  hash-job:\n    steps:\n      - run: |\n          echo one\n# column-0 comment\n"
                + "      - name: after-hash\n  next-job:\n    runs-on: macos-latest\n";
            static bool HashKept(string block) => block.Contains("\n# column-0 comment\n      - name: after-hash\n", StringComparison.Ordinal)
                && !block.Contains("next-job", StringComparison.Ordinal);
            var hashBlock = JobBlock(HashJobs, "hash-job");
            Check(HashKept(hashBlock),
                "P5-51: JobBlock self-test: a column-0 '#' line after a planted run: | block keeps the job block to its next job | block "
                + JsonSerializer.Serialize(Short(hashBlock)));

            // P5-51 d: tab-indented and one-line (flow) job forms are unread: no block, so a named job written so fails closed.
            var plantedTab = Plant(ci, "\n  core:\n", "\n\tcore:\n");
            Check(JobBlock("jobs:\n  flow-job: { runs-on: ubuntu-latest }\n", "flow-job").Length == 0
                && JobBlock("jobs:\n\ttab-job:\n\t\truns-on: ubuntu-latest\n", "tab-job").Length == 0
                && plantedTab.Length > 0 && Reach(plantedTab) == "core",
                "P5-51: stated limit, self-tested: JobBlock reads no one-line (flow) or tab-indented job, so a tab-indented core job reds"
                + " the reach as core | " + PlantLabel("tab-indented core", plantedTab) + ", wrong: " + Reach(plantedTab));

            // P5-53 a: the column-0 '#' self-test (P5-51 c) has a mutant: JobBlock without the '#' skip ends the block there.
            // P5-54: the P5-51 c condition (HashKept) is re-run on the mutant block, not compared with a hard-coded block.
            var hashMutant = JobBlock(HashJobs, "hash-job", skipHashLines: false);
            Check(hashMutant.StartsWith("  hash-job:\n", StringComparison.Ordinal) && !HashKept(hashMutant),
                "P5-53/P5-54: JobBlock mutant: without the '#' skip, the column-0 '#' line after the planted run: | block ends the job block,"
                + " so the P5-51 c condition re-run on the mutant block reds | mutant block " + JsonSerializer.Serialize(hashMutant));

            // P5-53 b: NonCommentLines also drops shell '#' lines inside run: | scalars; a shell comment runs nothing (harmless).
            const string ShellJob = "\n  extra-shell:\n    runs-on: macos-latest\n    steps:\n      - run: |\n          # dotnet tests/mcp/bin/Release/net8.0/x.dll\n"
                + "          echo none\n";
            var plantedShell = Plant(ci, PortableLine, ShellJob + "  ifc-portable:\n");
            Check(plantedShell.Length > 0 && Reach(plantedShell).Length == 0 && Reach(plantedShell, skipCommentLines: false) == "outside",
                "P5-53: whole-file count self-test: a shell '#' line naming tests/mcp/bin/Release inside a planted outside job's run: | scalar is"
                + " not counted (the P5-49 count, the mutant, reds it as outside) | "
                + PlantLabel("shell comment job", plantedShell) + ", wrong: " + Reach(plantedShell) + " / mutant: "
                + Reach(plantedShell, skipCommentLines: false));

            // P5-53 c: the per-block ifc-portable tests/mcp/bin/Release count skips comment lines too.
            var plantedPortable = Plant(ci, ReleaseLine, "\n          # P5-53 planted: tests/mcp/bin/Release in a shell comment" + ReleaseLine);
            Check(plantedPortable.Length > 0 && Reach(plantedPortable).Length == 0 && Reach(plantedPortable, skipCommentLines: false) == "ifc-portable",
                "P5-53: per-block count self-test: a comment line naming tests/mcp/bin/Release in the ifc-portable block keeps the reach (the raw"
                + " count, the mutant, reds it as ifc-portable) | " + PlantLabel("ifc-portable comment", plantedPortable)
                + ", wrong: " + Reach(plantedPortable) + " / mutant: " + Reach(plantedPortable, skipCommentLines: false));

            // P5-53 d: a flow-form (one-line) core job planted in the real ci.yml reds the reach as core.
            var coreBlock = JobBlock(ci, "core");
            var plantedFlow = Plant(ci, coreBlock, "  core: { runs-on: ubuntu-latest, steps: [ { shell: pwsh, run: ./scripts/verify.ps1 } ] }\n");
            Check(plantedFlow.Length > 0 && JobBlock(plantedFlow, "core").Length == 0 && Reach(plantedFlow) == "core",
                "P5-53: flow-form self-test: the core job planted in ci.yml as one flow line reds the reach as core (fails closed) | wrong: "
                + PlantLabel("flow-form core", plantedFlow) + ": " + Reach(plantedFlow));

            // P5-53 e: the P5-41 header states these rules.
            Check(p541.Contains("P5-53: NonCommentLines also drops shell '#' lines inside run: | scalars", StringComparison.Ordinal)
                && p541.Contains("the per-block ifc-portable count skips comment lines too", StringComparison.Ordinal)
                && p541.Contains("JobBlock without the '#' skip", StringComparison.Ordinal)
                && p541.Contains("a flow-form core job planted in ci.yml reds the reach as core", StringComparison.Ordinal),
                "P5-53: the P5-41 header states the shell '#' rule, the per-block comment skip, the JobBlock '#' mutant and the flow-form"
                + " core self-test | " + Short(p541));

            // P5-54 a: the verify.ps1 counts read non-comment lines: a planted comment naming verify.ps1 in a block keeps the reach.
            foreach (var (job, line) in new (string, string)[]
            {
                ("core", "      # P5-54 planted: run: ./scripts/verify.ps1\n"),
                ("core-windows", "      # P5-54 planted: run: ./scripts/verify.ps1\n"),
                ("ifc-portable", "          # P5-54 planted: verify.ps1 in a shell comment\n"),
            })
            {
                var jobBlock = JobBlock(ci, job);
                var plantedVerify = Plant(ci, jobBlock, jobBlock + line);
                Check(plantedVerify.Length > 0 && Reach(plantedVerify).Length == 0 && Reach(plantedVerify, skipCommentLines: false) == job,
                    "P5-54: verify.ps1 count self-test: a comment line naming verify.ps1 planted in the " + job + " block keeps the reach (the raw"
                    + " read, the mutant, reds it as " + job + ") | " + PlantLabel(job + " comment", plantedVerify)
                    + ", wrong: " + Reach(plantedVerify) + " / mutant: " + Reach(plantedVerify, skipCommentLines: false));
            }

            // P5-54 b: the os: matrix and section 9 Contains checks read non-comment lines: a comment no longer stands in.
            var standIns = new (string Label, string From, string To)[]
            {
                ("os: matrix", "\n        os: [windows-latest, macos-latest]\n", "\n        os: [windows-latest]\n        # os: [windows-latest, macos-latest]\n"),
                ("section 9", "\n          BIM_TEST_P3_38_SECTION=9 DOTNET_STARTUP_HOOKS=",
                    "\n          # BIM_TEST_P3_38_SECTION=9 DOTNET_STARTUP_HOOKS=\n          BIM_TEST_P3_38_SECTION=8 DOTNET_STARTUP_HOOKS="),
            };
            foreach (var (label, from, to) in standIns)
            {
                var plantedStandIn = Plant(ci, from, to);
                Check(plantedStandIn.Length > 0,
                    "P5-55: " + PlantLabel(label, plantedStandIn) + ": the stand-in anchor " + JsonSerializer.Serialize(from)
                    + " is found once in ci.yml and the plant changes its text");
                // P5-56: only the anchor line is re-indented (two spaces after its leading newline); the P5-55 re-indent of every
                // newline in the anchor, the mutant, moved the os: matrix anchor's next line too.
                var moved = Plant(ci, from, "\n  " + from[1..]);
                var movedAll = Plant(ci, from, from.Replace("\n", "\n  ", StringComparison.Ordinal));
                var plantedMoved = Plant(moved, from, to);
                Check(moved.Length > 0 && ChangedLines(ci, moved) == 1
                    && ChangedLines(ci, movedAll) == (from.EndsWith('\n') ? 2 : 1)
                    && plantedMoved.Length == 0 && PlantLabel(label, plantedMoved) == label + " not planted"
                    && Plant(ci, from, from).Length == 0,
                    "P5-55: plant guard self-test: with the " + label + " anchor's indentation moved two spaces the plant fails as '"
                    + label + " not planted', and a plant that leaves ci.yml unchanged fails too | moved: " + PlantLabel(label, plantedMoved)
                    + " / unchanged: " + Plant(ci, from, from).Length.ToString(CultureInfo.InvariantCulture) + " / lines moved: "
                    + ChangedLines(ci, moved).ToString(CultureInfo.InvariantCulture) + ", mutant " + ChangedLines(ci, movedAll).ToString(CultureInfo.InvariantCulture));
                // P5-56: the first-token rule alone refuses a '# ' comment line for section 9, so its mutant turns off both rules.
                var rawOnly = Reach(plantedStandIn, skipCommentLines: false);
                var rawAnyToken = Reach(plantedStandIn, skipCommentLines: false, firstToken: false);
                Check(plantedStandIn.Length > 0 && Reach(plantedStandIn) == "ifc-portable" && rawAnyToken.Length == 0
                    && rawOnly == (label == "section 9" ? "ifc-portable" : ""),
                    "P5-54/P5-56: stand-in self-test: the " + label + " line changed and a comment holding its expected text planted beside it reds the"
                    + " reach as ifc-portable (the raw any-token read, the mutant, takes the comment for it; for section 9 the raw read with the"
                    + " first-token rule still reds it) | wrong: " + Reach(plantedStandIn) + " / raw: " + rawOnly + " / mutant: " + rawAnyToken);
            }

            // P5-54 c: the runs-on check matches a whole line, so a comment line never stood in (both reads red a changed runs-on).
            var plantedRunsOn = Plant(ci, "\n  core:\n    runs-on: ubuntu-latest\n", "\n  core:\n    runs-on: macos-latest\n    # runs-on: ubuntu-latest\n");
            Check(plantedRunsOn.Length > 0 && Reach(plantedRunsOn) == "core" && Reach(plantedRunsOn, skipCommentLines: false) == "core",
                "P5-54: runs-on self-test: core's runs-on changed to macos-latest with a '# runs-on: ubuntu-latest' comment beside it reds the"
                + " reach as core on both reads (the whole-line match never took a comment) | " + PlantLabel("runs-on", plantedRunsOn) + ", wrong: " + Reach(plantedRunsOn)
                + " / raw: " + Reach(plantedRunsOn, skipCommentLines: false));

            // P5-54 d: the JobBlock mutant comment and the P5-41 header state these rules.
            var jobBlockComment = CommentWords(here, "// P5-53: skipHashLines false is the self-test mutant", "static string JobBlock(");
            Check(jobBlockComment.Contains("a non-blank line not starting with three spaces whose first non-blank character is #", StringComparison.Ordinal),
                "P5-54: the JobBlock mutant comment says 'a non-blank line not starting with three spaces whose first non-blank character is #'"
                + " | " + JsonSerializer.Serialize(jobBlockComment));
            Check(p541.Contains("P5-54: the core and core-windows run: ./scripts/verify.ps1 counts, the ifc-portable verify.ps1 count", StringComparison.Ordinal)
                && p541.Contains("read the blocks' non-comment lines", StringComparison.Ordinal)
                && p541.Contains("the runs-on check matches a whole line, so a comment line never stood in", StringComparison.Ordinal)
                && p541.Contains("re-runs the P5-51 c condition on the mutant block", StringComparison.Ordinal),
                "P5-54: the P5-41 header states the comment-free verify.ps1 counts and Contains checks, the runs-on whole-line match and the"
                + " re-run mutant self-test | " + Short(p541));

            // P5-55 a: NonCommentLines is one named helper of section d, declared before Reach (not inside its body).
            // P5-56: read on the declarations: the 12-space static local function lines of section d, in order (a line read,
            // not a C# parse, stated); Reach's own locals sit at 16 spaces, so a copy inside its body is not listed.
            // P5-57: the section-d boundary markers are written once, here; Declarations and the inline sectionD read them.
            static string SectionD(string source)
            {
                var at = source.IndexOf("        // ---- d. P5-43", StringComparison.Ordinal);
                const string EndMarker = "        check(failures.Count == 0, \"P5-41 mcp stderr fallback: every check";
                var end = at < 0 ? -1 : source.IndexOf(EndMarker, at, StringComparison.Ordinal);
                return end < 0 ? "" : source[at..end];
            }
            // P5-59: the SectionD callers of a section-d text: every SectionD call text minus its one declaration, so a
            // caller of any form (an assignment, a .Length read) counts; the P5-57 assignment-only count is the self-test
            // mutant. SectionD is declared once (pinned), so a second declaration cannot cancel a caller.
            static int SectionDCallers(string section) =>
                Count(section, "Section" + "D(") - Count(section, "static string Section" + "D(");
            static string[] Declarations(string source)
            {
                var section = SectionD(source);
                if (section.Length == 0) return Array.Empty<string>();
                return section.Split('\n').Where(line => line.StartsWith("            static ", StringComparison.Ordinal) && line.Contains('('))
                    .Select(line => line[..line.IndexOf('(')].Split(' ').Last()).ToArray();
            }
            var declared = Declarations(here);
            var nonCommentAt = Array.IndexOf(declared, "NonCommentLines");
            var reachAt = Array.IndexOf(declared, "Reach");
            Check(Count(here, "static string NonComment" + "Lines(") == 1 && Array.FindAll(declared, name => name == "NonCommentLines").Length == 1
                && nonCommentAt >= 0 && reachAt > nonCommentAt,
                "P5-55/P5-56: NonCommentLines is one named helper of section d declared before Reach, outside its body (read on the"
                + " section's static local declarations) | declarations " + string.Join(", ", declared));
            const string PlantedDeclarations = "        // ---- d. P5-43 planted\n            static string Reach(string w)\n            {\n"
                + "                static string NonComment" + "Lines(string t) => t;\n            }\n"
                + "        check(failures.Count == 0, \"P5-41 mcp stderr fallback: every check\n";
            Check(string.Join(",", Declarations(PlantedDeclarations)) == "Reach" && Declarations("no section").Length == 0,
                "P5-56: declaration read self-test: a NonCommentLines planted inside a Reach body (16 spaces) is not a section"
                + " declaration, and a text without section d lists none | " + string.Join(",", Declarations(PlantedDeclarations)));

            const string CommentPlant = "jobs:\n# column-0 comment\n  plant-job:\n    # indented comment\n\t# tab-indented comment\n    steps:\n"
                + "      - run: |\n          # shell comment inside the run: scalar\n          echo kept # after content\n";
            Check(NonCommentLines(CommentPlant) == "jobs:\n  plant-job:\n    steps:\n      - run: |\n          echo kept # after content\n",
                "P5-55: NonCommentLines self-test on a planted workflow: a column-0 '#', an indented '#' (spaces or a tab) and a shell '#' line"
                + " inside a run: | scalar are read as comments; a '#' after content is kept | " + JsonSerializer.Serialize(NonCommentLines(CommentPlant)));

            // P5-55 c: one comment flag: skipCommentLines drives the counts and the Contains checks together.
            Check(Count(here, "commentFree" + "Checks") == 0,
                "P5-55: Reach has one comment flag, skipCommentLines (no second commentFree" + "Checks flag left) | occurrences "
                + Count(here, "commentFree" + "Checks").ToString(CultureInfo.InvariantCulture));

            // P5-55 d: the section 9 check matches the whole setting at a token boundary; a prefixed key does not stand in.
            const string Section9 = "\n          BIM_TEST_P3_38_SECTION=9 DOTNET_STARTUP_HOOKS=";
            var plantedPrefix = Plant(ci, Section9, "\n          NOT_BIM_TEST_P3_38_SECTION=9 DOTNET_STARTUP_HOOKS=");
            Check(plantedPrefix.Length > 0 && Reach(plantedPrefix) == "ifc-portable" && Reach(plantedPrefix, tokenBoundary: false).Length == 0,
                "P5-55: section 9 self-test: " + PlantLabel("a prefixed key NOT_BIM_TEST_P3_38_SECTION=9", plantedPrefix) + " in ci.yml reds the"
                + " reach as ifc-portable (the substring Contains, the mutant, takes it) | wrong: " + Reach(plantedPrefix)
                + " / mutant: " + Reach(plantedPrefix, tokenBoundary: false));
            Check(HasSetting("  A=1 B=2\n", "A=1", "B=") && HasSetting("A=1\tB=2", "A=1", "B=") && !HasSetting("XA=1 B=2", "A=1", "B=")
                && !HasSetting("A=10 B=2", "A=1", "B=") && !HasSetting("A=1\nB=2", "A=1", "B=") && !HasSetting("A=1 C=3 B=2", "A=1", "B=")
                && HasSetting("XA=1 B=2", "A=1", "B=", tokenBoundary: false),
                "P5-55: HasSetting self-test: the key=value token matches at whitespace boundaries (space or tab) followed by the next token on"
                + " the same line; a prefixed key, a longer value, a line break or a token between do not match (the substring mutant takes"
                + " the prefixed key)");

            // P5-56 a: a setting must start a shell command (the first token of its line): one following a '#' after
            // content (a shell comment) or inside a quoted echo argument no longer stands in for the section 9 step.
            var plantedAfterHash = Plant(ci, Section9, "\n          foo # BIM_TEST_P3_38_SECTION=9 DOTNET_STARTUP_HOOKS=");
            Check(plantedAfterHash.Length > 0 && Reach(plantedAfterHash) == "ifc-portable" && Reach(plantedAfterHash, firstToken: false).Length == 0,
                "P5-56: section 9 self-test: " + PlantLabel("a setting after 'foo #'", plantedAfterHash) + " in ci.yml reds the reach as"
                + " ifc-portable (a '#' after content starts a shell comment; the any-token match, the mutant, takes it) | wrong: "
                + Reach(plantedAfterHash) + " / mutant: " + Reach(plantedAfterHash, firstToken: false));
            var plantedEcho = Plant(ci, Section9, "\n          echo \" BIM_TEST_P3_38_SECTION=9 DOTNET_STARTUP_HOOKS=");
            Check(plantedEcho.Length > 0 && Reach(plantedEcho) == "ifc-portable" && Reach(plantedEcho, firstToken: false).Length == 0,
                "P5-56: section 9 self-test: " + PlantLabel("a quoted echo of the setting", plantedEcho) + " in ci.yml reds the reach as"
                + " ifc-portable (the setting must start a shell command; the any-token match, the mutant, takes it) | wrong: "
                + Reach(plantedEcho) + " / mutant: " + Reach(plantedEcho, firstToken: false));
            Check(HasSetting("  A=1 B=2 cmd\n", "A=1", "B=") && !HasSetting("foo # A=1 B=2", "A=1", "B=") && !HasSetting("echo \" A=1 B=2\"", "A=1", "B=")
                && !HasSetting("echo \"BIM_TEST_P3_38_SECTION=9 DOTNET_STARTUP_HOOKS=x\"", "BIM_TEST_P3_38_SECTION=9", "DOTNET_STARTUP_HOOKS=")
                && !HasSetting("true; A=1 B=2 cmd", "A=1", "B=") && !HasSetting("      - run: A=1 B=2 cmd", "A=1", "B=")
                && HasSetting("foo # A=1 B=2", "A=1", "B=", firstToken: false) && HasSetting("echo \" A=1 B=2\"", "A=1", "B=", firstToken: false),
                "P5-56: HasSetting self-test: the setting matches only as the first token of its line; after 'foo #', inside a quoted echo"
                + " (with or without a space after the quote), after ';' or in a one-line '- run:' it is refused (stated, fails closed); the"
                + " any-token mutant takes the '#' and the spaced quote");

            // P5-56 b: the plants of section d go through Plant (no ad-hoc ci.Replace or Append plant left), and Reach's
            // comment-flag read has a specific name.
            var sectionD = SectionD(here);
            Check(sectionD.Length > 0 && Count(sectionD, "ci.Re" + "place(") == 0 && Count(sectionD, "Ap" + "pend(") == 0
                && Count(sectionD, "workflow.Re" + "place(from, to, StringComparison.Ordinal)") == 1,
                "P5-56: every ci.yml plant of section d goes through Plant (one workflow.Replace, no ci.Re" + "place or Ap" + "pend plant left) | ci.Re"
                + "place " + Count(sectionD, "ci.Re" + "place(").ToString(CultureInfo.InvariantCulture) + ", Ap" + "pend "
                + Count(sectionD, "Ap" + "pend(").ToString(CultureInfo.InvariantCulture));
            Check(Count(sectionD, "string Re" + "ad(string text)") == 0 && Count(sectionD, "string ReadByComment" + "Flag(string text)") == 1,
                "P5-56: Reach's local comment-flag read is named ReadByCommentFlag (no local named Re" + "ad left)");

            // P5-56 c: the NonCommentLines self-test has a mutant that keeps a comment line (only column-0 '#' dropped).
            const string CommentsDropped = "jobs:\n  plant-job:\n    steps:\n      - run: |\n          echo kept # after content\n";
            Check(NonCommentLines(CommentPlant) == CommentsDropped && NonCommentLines(CommentPlant, indentedComments: false) != CommentsDropped
                && NonCommentLines(CommentPlant, indentedComments: false).Contains("\n    # indented comment\n", StringComparison.Ordinal),
                "P5-56: NonCommentLines mutant: a filter that drops only column-0 '#' lines keeps the indented comment line, so the P5-55"
                + " self-test condition reds on it | mutant " + JsonSerializer.Serialize(NonCommentLines(CommentPlant, indentedComments: false)));

            // P5-56 d: the header states these rules.
            Check(p541.Contains("P5-56: HasSetting matches the setting only as the first token of its line", StringComparison.Ordinal)
                && p541.Contains("every ci.yml plant of section d goes through Plant", StringComparison.Ordinal)
                && p541.Contains("read line by line (12-space static declarations of section d), not parsed as C#", StringComparison.Ordinal)
                && p541.Contains("re-indents only the anchor line", StringComparison.Ordinal),
                "P5-56: the P5-41 header states the first-token setting rule, the Plant-only plants, the declaration read and the one-line"
                + " re-indent | " + Short(p541));

            // P5-57 a: Plant fails an empty anchor as 'not planted' instead of throwing.
            // P5-59: the P5-57 and P5-59 lines below are wrapped at 125 columns (pinned in P5-59 c).
            static string PlantOrThrow(string workflow, string from, string to)
            {
                try { return Plant(workflow, from, to); }
                catch (Exception error) { return "threw " + error.GetType().Name; }
            }
            var emptyText = PlantOrThrow("", "", "x");
            var emptyAnchor = PlantOrThrow(ci, "", "x");
            Check(emptyText.Length == 0 && emptyAnchor.Length == 0
                && PlantLabel("an empty anchor", emptyAnchor) == "an empty anchor not planted",
                "P5-57: Plant self-test: an empty anchor on an empty workflow text and on ci.yml fails as 'not planted'"
                + " (no throw) | empty text: " + JsonSerializer.Serialize(emptyText)
                + " / ci.yml: " + JsonSerializer.Serialize(Short(emptyAnchor)));

            // P5-57 b: a setting after '&&' or a pipe is refused, planted beside the ';' case.
            var chains = new (string, string)[] { ("';'", "true; "), ("'&&'", "true && "), ("a pipe", "echo x | ") };
            foreach (var (label, prefix) in chains)
            {
                var chained = prefix + "BIM_TEST_P3_38_SECTION=9 DOTNET_STARTUP_HOOKS=";
                var plantedChain = Plant(ci, Section9, "\n          " + chained);
                Check(plantedChain.Length > 0 && Reach(plantedChain) == "ifc-portable"
                    && Reach(plantedChain, firstToken: false).Length == 0
                    && !HasSetting(prefix + "A=1 B=2 cmd", "A=1", "B=")
                    && HasSetting(prefix + "A=1 B=2 cmd", "A=1", "B=", firstToken: false),
                    "P5-57: section 9 self-test: " + PlantLabel("a setting after " + label, plantedChain)
                    + " in ci.yml reds the reach as ifc-portable (stated, fails closed; the any-token match, the mutant,"
                    + " takes it) | wrong: " + Reach(plantedChain) + " / mutant: " + Reach(plantedChain, firstToken: false));
            }

            // P5-57 c: the section-d boundary markers are written once, in the shared SectionD helper.
            // P5-59: the call count is SectionDCallers (every caller form; P5-59 b self-tests it).
            var startMarkers = Count(sectionD, "\"        // ---- d. P5-" + "43\"");
            var endMarkers = Count(sectionD, "stderr fallback: every che" + "ck\"");
            Check(startMarkers == 1 && endMarkers == 1 && SectionDCallers(sectionD) == 2,
                "P5-57: the section-d start and end markers are written once each, read through one helper by the inline"
                + " sectionD and Declarations | start " + startMarkers.ToString(CultureInfo.InvariantCulture)
                + ", end " + endMarkers.ToString(CultureInfo.InvariantCulture)
                + ", calls " + SectionDCallers(sectionD).ToString(CultureInfo.InvariantCulture));

            // P5-57 d: the KeepIndentedComments mutant is a flag on NonCommentLines, the one comment-line filter.
            var lineFilters = Count(sectionD, "text.Split('\\n').Where(line" + " =>");
            Check(Count(here, "KeepIndented" + "Comments(") == 0 && lineFilters == 1,
                "P5-57: the indented-comment mutant is a flag on NonCommentLines (no separate KeepIndented" + "Comments"
                + " copy), the one comment-line filter of section d | filters "
                + lineFilters.ToString(CultureInfo.InvariantCulture));

            // P5-57 e: the header states the width scope, the comment-plant placement and these rules.
            Check(p541.Contains("Plant fails an empty anchor as 'not planted'", StringComparison.Ordinal)
                && p541.Contains("a setting after '&&' or a pipe is refused like ';'", StringComparison.Ordinal)
                && p541.Contains("read by one helper, SectionD", StringComparison.Ordinal)
                && p541.Contains("the 125-column limit is pinned on the headers only", StringComparison.Ordinal)
                && p541.Contains("The P5-51 comment plant sits before jobs:, outside every job block",
                    StringComparison.Ordinal)
                && p541.Contains("the indentedComments flag of NonCommentLines", StringComparison.Ordinal),
                "P5-57: the P5-41 header states the empty-anchor guard, the '&&' and pipe rule, the shared markers, the"
                + " header-only width limit, the comment-plant placement and the mutant flag | " + Short(p541));

            // P5-59 a: the P5-51 comment plant sits outside every job block of ci.yml, as the header states: the
            // JobBlock of each job (the "  <job>:" lines under jobs:) on the planted text does not hold the planted
            // line. Self-test: the same line planted under core's first line is held by core's block (P5-51 c rule).
            // Stated (the P5-51 d limit, P5-61 b): JobNames reads no one-line (flow) job and stops at a tab-indented line.
            // P5-65: a trailing comment (from the first " #") is stripped and a quoted key ('...' or "...") unquoted;
            // asWritten true is the self-test mutant, the P5-63 read of the key as written.
            // P5-67: JobKey is the key read of one line ("" when it holds no '  <job>:' key). A key quoted at its start
            // ('...' or "...") is read to its next same quote (YAML escapes are not read, stated), so a ' #' or a space
            // inside it is part of the key; the quote is followed by ':' and, optionally, whitespace and a comment.
            // quoteAware false is the self-test mutant, the P5-65 read (a comment stripped from the first ' #').
            // P5-73: a double-quoted key's YAML escapes are still read as written (stated); yamlEscapes true, the
            // self-test mutant, reads them (an escaped quote does not end the key; Regex.Unescape decodes the rest).
            // P5-75: the mutant reads the run of backslashes before a '"': an odd run escapes it, an even run is
            // escaped backslashes, so the quote ends the key (planted in P5-75 a).
            static string JobKey(string line, bool asWritten = false, bool quoteAware = true, bool yamlEscapes = false)
            {
                var quote = line.Length > 3 && line.StartsWith("  ", StringComparison.Ordinal) ? line[2] : ' ';
                if (!asWritten && quoteAware && (quote == '"' || quote == '\''))
                {
                    var close = line.IndexOf(quote, 3);
                    while (yamlEscapes && quote == '"' && close > 3
                        && (close - 3 - line[3..close].TrimEnd('\\').Length) % 2 == 1)
                        close = line.IndexOf(quote, close + 1);
                    var after = close < 0 || close + 1 >= line.Length || line[close + 1] != ':' ? null : line[(close + 2)..];
                    var rest = after?.TrimStart() ?? "";
                    return after is not null && (rest.Length == 0 || (rest.StartsWith('#') && rest.Length < after.Length))
                        ? (yamlEscapes && quote == '"' ? System.Text.RegularExpressions.Regex.Unescape(line[3..close])
                            : line[3..close]) : "";
                }
                var cut = asWritten || line.IndexOf(" #", StringComparison.Ordinal) < 0 ? line
                    : line[..line.IndexOf(" #", StringComparison.Ordinal)].TrimEnd();
                if (!(cut.Length > 3 && cut.StartsWith("  ", StringComparison.Ordinal) && cut[2] != ' '
                    && cut.EndsWith(':') && cut.IndexOf(' ', 2) < 0)) return "";
                var key = cut[2..^1];
                return !asWritten && key.Length >= 2 && (key[0] == '"' || key[0] == '\'') && key[^1] == key[0]
                    ? key[1..^1] : key;
            }
            static string[] JobNames(string workflow, bool asWritten = false, bool quoteAware = true) => workflow.Split('\n')
                .SkipWhile(line => line != "jobs:").Skip(1)
                .TakeWhile(line => line.Length == 0 || line.StartsWith(' ') || line.StartsWith('#'))
                .Select(line => JobKey(line, asWritten, quoteAware)).Where(key => key.Length > 0).ToArray();
            // P5-67: keyRead false is the self-test mutant, the P5-65 read (JobBlock reads the key as written).
            static string BlocksHolding(string workflow, string planted, bool keyRead = true) => string.Join(",",
                JobNames(workflow).Where(job => JobBlock(workflow, job, keyRead: keyRead).Split('\n').Contains(planted)));
            var plantedJobs = JobNames(plantedComment);
            var plantedUnderCore = Plant(ci, "\n  core:\n", "\n  core:\n" + P551CommentLine + "\n");
            var holding = BlocksHolding(plantedComment, P551CommentLine);
            var holdingUnderCore = BlocksHolding(plantedUnderCore, P551CommentLine);
            Check(plantedComment.Length > 0 && string.Join(",", plantedJobs) == string.Join(",", JobNames(ci))
                && plantedJobs.Contains("core") && plantedJobs.Contains("core-windows")
                && plantedJobs.Contains("ifc-portable") && holding.Length == 0 && holdingUnderCore == "core",
                "P5-59: the P5-51 comment plant sits outside every job block of ci.yml (no JobBlock of its jobs holds"
                + " the planted line; planted under core, core's block holds it) | jobs " + string.Join(",", plantedJobs)
                + " / holding: " + holding + " / " + PlantCause("under core", plantedUnderCore, "ci.yml", ci) + ": "
                + holdingUnderCore);

            // P5-59 b: the SectionD pin counts every caller form: a planted third caller reading .Length is flagged.
            var plantedCaller = sectionD + "\n            Check(Section" + "D(here).Length > 0, \"planted\");\n";
            Check(SectionDCallers(sectionD) == 2 && SectionDCallers(plantedCaller) == 3
                && Count(here, "static string Section" + "D(") == 1
                && Count(plantedCaller, "= Section" + "D(") == Count(sectionD, "= Section" + "D("),
                "P5-59: SectionD caller self-test: a planted third caller of another form (Section" + "D(here).Length)"
                + " is counted (3, flagged by the == 2 pin); the P5-57 '= Section" + "D(' count, the mutant, misses it;"
                + " SectionD is declared once (a second declaration cannot cancel a caller) | declarations "
                + Count(here, "static string Section" + "D(").ToString(CultureInfo.InvariantCulture) + ", callers "
                + SectionDCallers(sectionD).ToString(CultureInfo.InvariantCulture) + ", planted "
                + SectionDCallers(plantedCaller).ToString(CultureInfo.InvariantCulture));

            // P5-59 c: the P5-57 and P5-59 lines of section d are at most 125 columns (wrapped); the rest of section d
            // is not width-pinned (stated in the P5-41 header). The ranges: the NonCommentLines and Plant helpers, the
            // SectionD and SectionDCallers helpers, and the P5-57/P5-59 checks (each from a first line to an end line).
            var newRanges = new (string First, string Last)[]
            {
                ("// P5-55 a: the one comment-line filter", "// P5-55 b: a plant must change"),
                ("// P5-55 b: a plant must change", "static string PlantLabel("),
                ("// P5-57: the section-d boundary markers", "static string[] Declarations("),
                ("// P5-57 a: Plant", "// P5-55" + " e: the P5-41 header"),
            };
            var wideNew = string.Join("; ", newRanges.Select(range => Wide(here, range.First, range.Last))
                .Where(wider => wider.Length > 0));
            Check(wideNew.Length == 0,
                "P5-59: section d's P5-57 and P5-59 lines are at most 125 columns | wider: " + wideNew);

            // P5-59 d: the P5-41 header states these rules.
            Check(p541.Contains("P5-59: the P5-51 comment plant is read against every job block of ci.yml",
                    StringComparison.Ordinal)
                && p541.Contains("counts every Section" + "D( call minus its declaration", StringComparison.Ordinal)
                && p541.Contains("section d's P5-57 and P5-59 lines are at most 125 columns", StringComparison.Ordinal)
                && p541.Contains("This supersedes the P5-57 'headers only' width statement", StringComparison.Ordinal)
                && p541.Contains("SectionD is declared once (pinned)", StringComparison.Ordinal),
                "P5-59: the P5-41 header states the every-job-block comment-plant read, the SectionD caller count"
                + " and the P5-57/P5-59 width pin | " + Short(p541));

            // P5-61 a: SectionDCallers reads section d as plain text, so a commented-out caller counts too (fails closed:
            // the == 2 pin reds on it). Self-test: a planted commented-out caller is counted, pinned at 3.
            var commentedCaller = sectionD + "\n            // var again = Section" + "D(here);\n";
            Check(SectionDCallers(sectionD) == 2 && SectionDCallers(commentedCaller) == 3,
                "P5-61: SectionD caller self-test: a planted commented-out caller (// var again = Section" + "D(here);)"
                + " is counted (plain text, fails closed), pinned at 3 | planted "
                + SectionDCallers(commentedCaller).ToString(CultureInfo.InvariantCulture));

            // P5-61 b: the P5-59 a read restates the P5-51 d limit: JobNames lists only "  <job>:" lines, so a one-line
            // (flow) job is not read (not listed, no block), and a tab-indented line ends its read (no job after it is
            // listed). Self-tests: a flow job planted beside the P5-51 comment plant is not listed and the plant check
            // holds; a planted tab-indented job line stops the list.
            var plantedFlowJob = Plant(plantedComment, PortableLine,
                "\n  flow-job: { runs-on: ubuntu-latest }\n  ifc-portable:\n");
            var flowJobs = string.Join(",", JobNames(plantedFlowJob));
            var tabJobs = string.Join(",", JobNames("jobs:\n  first-job:\n\ttab-job:\n  after-tab:\n"));
            Check(plantedFlowJob.Length > 0 && flowJobs == string.Join(",", JobNames(ci))
                && !flowJobs.Contains("flow-job", StringComparison.Ordinal)
                && BlocksHolding(plantedFlowJob, P551CommentLine).Length == 0 && tabJobs == "first-job",
                "P5-61: JobNames limit self-test (P5-51 d): a flow job planted beside the P5-51 comment plant is not"
                + " listed and no job block holds the plant; a tab-indented job line ends the list | "
                + PlantCause("flow job", plantedFlowJob, "comment line", plantedComment) + ": " + flowJobs
                + " / tab: " + tabJobs);

            // P5-61 c: section d's lines over 125 columns outside the four P5-59 c ranges are counted and the count is
            // pinned: a new wide line outside the ranges, or a wrapped one, changes it. P5-61 pinned 173 (not wrapped);
            // P5-63 wrapped the two widest (the P5-45 reach check message, 327, and the P5-47 extra-job one, 283): 171.
            // P5-65 wrapped the next three (the P5-53 shell-comment and per-block messages, 234 and 228, and the P5-51
            // comment-line one, 223): 168. P5-67 wrapped the next two (the P5-55 plant-guard condition, 222, and the
            // P5-54 verify.ps1 message, 218): 166. P5-69 wrapped the next three (the P5-43 throwing-getter message,
            // 214, and the P5-45 cross-executable message and macOS reach condition, 209 and 208): 163. P5-71 wrapped
            // the next three (the P5-45 width and collapse self-test messages, 207 and 206, and the P5-43 oracle 19
            // message, 202): 160. P5-73 wrapped the next three (the P5-43 P5-39-header message, 201, the P5-45 reach
            // Contains, 199, and the HasSetting line in Reach, 196) and the P5-45 a message tail, 149: 156. P5-75
            // wrapped the next five (the P5-43 Check condition, 195, the core-windows runs-on line in Reach, 186, the
            // P5-45 b message, 185, and the P5-47 a and c messages, 184 each): 151.
            var hereLines = here.Split('\n');
            var sectionAt = sectionD.Length == 0 ? -1 : here.IndexOf(sectionD, StringComparison.Ordinal);
            var sectionFirst = sectionAt < 0 ? -1 : here[..sectionAt].Count(character => character == '\n');
            var pinnedRanges = newRanges.Select(range => CommentRange(hereLines, range.First, range.Last)).ToArray();
            var wideOutside = sectionD.Split('\n').Select((line, index) => (Line: sectionFirst + index, line.Length))
                .Where(entry => entry.Length > 125
                    && !pinnedRanges.Any(range => entry.Line >= range.Start && entry.Line < range.End))
                .ToArray();
            Check(sectionFirst > 0 && pinnedRanges.All(range => range.Start >= 0) && wideOutside.Length == 151,
                "P5-61/P5-63/P5-65/P5-67/P5-69/P5-71/P5-73/P5-75: section d's lines over 125 columns outside the four"
                + " P5-59 c ranges number 151 (pinned; 173 before the P5-63 wrapping, 171 before the P5-65 one, 168"
                + " before the P5-67 one, 166 before the P5-69 one, 163 before the P5-71 one, 160 before the P5-73 one,"
                + " 156 before the P5-75 one) | ranges "
                + string.Join(", ", pinnedRanges.Select(range => (range.Start + 1).ToString(CultureInfo.InvariantCulture)
                    + "-" + range.End.ToString(CultureInfo.InvariantCulture)))
                + " / wide " + wideOutside.Length.ToString(CultureInfo.InvariantCulture) + ": "
                + Short(string.Join(", ", wideOutside.Select(entry =>
                    (entry.Line + 1).ToString(CultureInfo.InvariantCulture)))));

            // P5-61 d: the P5-41 header states these rules.
            Check(p541.Contains("P5-61: SectionDCallers reads section d as plain text, so a commented-out",
                    StringComparison.Ordinal)
                && p541.Contains("JobNames, the P5-59 job read, has the P5-51 d limit", StringComparison.Ordinal)
                && p541.Contains("outside the four width-pinned ranges are counted and the count pinned (173 at",
                    StringComparison.Ordinal),
                "P5-61: the P5-41 header states the plain-text SectionD caller count, the JobNames flow and tab limit"
                + " and the pinned count of wide section-d lines | " + Short(p541));

            // P5-63 a: the ranges are half-open: CommentRange's End is the end-marker line itself, which Wide never reads
            // (nor CommentWords); P5-61 c counts an end-marker line as outside its range, so a wide one is in the count
            // unless another range starts there (the first range ends where the second starts). Self-tests: a planted
            // 126-column end-marker line is not flagged by Wide; the one wide end line of the four ranges (the
            // PlantLabel line, second range) is listed by P5-61 c.
            var plantedEnd = "x\n// Planted end\n// short\nstatic void End(" + new string('w', 110) + "\n";
            var plantedEndRange = CommentRange(plantedEnd.Split('\n'), "// Planted end", "static void End(");
            var wideEnds = pinnedRanges.Where(range => range.End >= 0 && hereLines[range.End].Length > 125
                    && !pinnedRanges.Any(other => range.End >= other.Start && range.End < other.End))
                .Select(range => range.End).ToArray();
            // P5-65: the wide end lines are counted by a closed read of the ranges (end line included), independent of
            // the P5-61 c list: the half-open count minus the closed one is the number of wide end lines (the P5-63
            // listedEnds filter of that list, true by construction, is dropped).
            var closedOutside = sectionD.Split('\n').Select((line, index) => (Line: sectionFirst + index, line.Length))
                .Count(entry => entry.Length > 125
                    && !pinnedRanges.Any(range => entry.Line >= range.Start && entry.Line <= range.End));
            Check(plantedEnd.Split('\n')[3].Length == 126 && plantedEndRange == (1, 3)
                && Wide(plantedEnd, "// Planted end", "static void End(").Length == 0
                && wideEnds.Length == 1 && wideOutside.Length - closedOutside == wideEnds.Length
                && hereLines[wideEnds[0]].Contains("static string PlantLabel(", StringComparison.Ordinal),
                "P5-63: half-open ranges: a planted 126-column end-marker line is not width-checked by Wide (range "
                + plantedEndRange.Start.ToString(CultureInfo.InvariantCulture) + "-"
                + plantedEndRange.End.ToString(CultureInfo.InvariantCulture)
                + "); the wide end-marker lines of the four P5-59 c ranges ("
                + string.Join(", ", wideEnds.Select(end => (end + 1).ToString(CultureInfo.InvariantCulture)))
                + ") are counted outside by P5-61 c (half-open minus closed count: "
                + (wideOutside.Length - closedOutside).ToString(CultureInfo.InvariantCulture) + ")");
            var rangeComment = CommentWords(here, "// P5-47: the one range finder of CommentWords", "CommentRange(string[]");
            Check(rangeComment.Contains("P5-63: the range is half-open: the end-marker line is not in it",
                    StringComparison.Ordinal)
                && rangeComment.Contains("Wide never width-checks it", StringComparison.Ordinal)
                && rangeComment.Contains("P5-61 c counts it as outside its range", StringComparison.Ordinal),
                "P5-63: the comment beside CommentRange states the half-open reading (end-marker line excluded; Wide never"
                + " checks it; P5-61 c counts it outside) | " + JsonSerializer.Serialize(rangeComment));

            // P5-63 b: JobNames reads a job key as written: a quoted key ('  "core":') is listed with its quotes, so it is
            // not the job core; a key with a trailing comment ('  core: # x') does not end with ':' and is not listed.
            // Stated limit, fails closed: Reach and the P5-59 a plant check then miss core and red (self-tests).
            // P5-65 supersedes this: JobNames unquotes a quoted key and strips a trailing comment, so both are listed
            // as core. JobBlock still reads the key as written, so Reach still reds both (fails closed, self-tested).
            var keyJobs = string.Join(",", JobNames("jobs:\n  \"quoted-job\":\n  commented-job: # x\n  plain-job:\n"));
            var quotedCore = Plant(ci, "\n  core:\n", "\n  \"core\":\n");
            var commentedCore = Plant(ci, "\n  core:\n", "\n  core: # x\n");
            var quotedJobs = JobNames(quotedCore);
            var commentedJobs = JobNames(commentedCore);
            var keyJobsAsWritten = string.Join(",",
                JobNames("jobs:\n  \"quoted-job\":\n  commented-job: # x\n  plain-job:\n", asWritten: true));
            Check(keyJobs == "quoted-job,commented-job,plain-job" && keyJobsAsWritten == "\"quoted-job\",plain-job"
                && quotedCore.Length > 0 && commentedCore.Length > 0
                && quotedJobs.Contains("core") && commentedJobs.Contains("core")
                && Reach(quotedCore) == "core" && Reach(commentedCore) == "core",
                "P5-63/P5-65: JobNames key self-test: a quoted key is listed unquoted and a trailing-comment key is listed"
                + " without its comment (planted: " + keyJobs + "); in ci.yml both are listed as core and still red the"
                + " reach as core (JobBlock reads the key as written; fails closed) | "
                + PlantCause("quoted core", quotedCore, "ci.yml", ci) + ": " + Reach(quotedCore) + " / "
                + PlantCause("commented core", commentedCore, "ci.yml", ci) + ": " + Reach(commentedCore));

            // P5-63 c: a plant built on another plant names a failed base plant as its cause (the P5-61 b flow job is
            // planted on the P5-51 comment plant). Self-test: an empty base gives "(cause: comment line not planted)".
            static string PlantCause(string label, string planted, string baseLabel, string basePlanted) =>
                PlantLabel(label, planted)
                + (basePlanted.Length > 0 ? "" : " (cause: " + PlantLabel(baseLabel, basePlanted) + ")");
            var causeEmpty = PlantCause("flow job", Plant("", PortableLine, "x"), "comment line", "");
            var causeLive = PlantCause("flow job", plantedFlowJob, "comment line", plantedComment);
            // P5-65: the P5-61 b message is pinned by its text in P5-65 c (no count of PlantCause calls here).
            Check(causeEmpty == "flow job not planted (cause: comment line not planted)"
                && causeLive == "flow job planted",
                "P5-63: plant-cause self-test: a flow job planted on a failed comment plant names it as the cause (the"
                + " P5-61 b message text is pinned in P5-65 c) | " + causeEmpty + " / " + causeLive);

            // P5-63 d: the P5-41 header states these rules.
            Check(p541.Contains("P5-63: the two widest section-d lines outside the ranges are wrapped",
                    StringComparison.Ordinal)
                && p541.Contains("The ranges are half-open (stated beside CommentRange)", StringComparison.Ordinal)
                && p541.Contains("a quoted job key is listed with its quotes", StringComparison.Ordinal)
                && p541.Contains("names a failed comment plant as its cause", StringComparison.Ordinal),
                "P5-63: the P5-41 header states the wrapping and new count, the half-open ranges, the quoted and"
                + " trailing-comment job keys and the plant cause | " + Short(p541));

            // P5-65 a: the P5-63 checks have their own named range (from P5-63 a to P5-65 a) and the P5-65 checks
            // theirs (from P5-65 a to the P5-55 e header check); both sit inside the fourth P5-59 c range (pinned), so
            // naming them leaves the P5-61 c count, read outside the four ranges, unchanged.
            var namedRanges = new (string Name, string First, string Last)[]
            {
                ("P5-63", "// P5-63 a: the ranges are half-open", "// P5-65 a: the P5-63 checks"),
                ("P5-65", "// P5-65 a: the P5-63 checks", "// P5-55" + " e: the P5-41 header"),
            };
            var fourth = pinnedRanges[3];
            var namedRead = namedRanges.Select(named => (named.Name,
                Range: CommentRange(hereLines, named.First, named.Last), Wider: Wide(here, named.First, named.Last)))
                .ToArray();
            Check(fourth.Start >= 0 && namedRead[0].Range.End == namedRead[1].Range.Start
                && namedRead.All(named => named.Range.Start > fourth.Start && named.Range.End <= fourth.End
                    && named.Range.Start < named.Range.End && named.Wider.Length == 0),
                "P5-65: the P5-63 and P5-65 checks have their own named ranges, inside the fourth P5-59 c range and at"
                + " most 125 columns | fourth " + (fourth.Start + 1).ToString(CultureInfo.InvariantCulture) + "-"
                + fourth.End.ToString(CultureInfo.InvariantCulture) + " / " + string.Join("; ", namedRead.Select(named =>
                    named.Name + " " + (named.Range.Start + 1).ToString(CultureInfo.InvariantCulture) + "-"
                    + named.Range.End.ToString(CultureInfo.InvariantCulture) + " wider: " + named.Wider)));

            // P5-65 b: the P5-59 a under-core and P5-63 b quoted and commented-core plants name their base, ci.yml,
            // through PlantCause (an unread ci.yml is named as the cause); no PlantLabel call of theirs is left.
            var causeCalls = new (string Label, string Planted)[]
            {
                ("under core", "plantedUnderCore"), ("quoted core", "quotedCore"), ("commented core", "commentedCore"),
            };
            var causeCounts = causeCalls.Select(call => (Name: call.Label,
                Cause: Count(here, "PlantCause(\"" + call.Label + "\", " + call.Planted + ", \"ci.yml\", ci)"),
                Labels: Count(here, "PlantLabel(\"" + call.Label + "\", " + call.Planted + ")"))).ToArray();
            var causeUnread = PlantCause("under core", Plant("", "\n  core:\n", "x"), "ci.yml", "");
            Check(causeCounts.All(call => call.Cause == 1 && call.Labels == 0)
                && causeUnread == "under core not planted (cause: ci.yml not planted)",
                "P5-65: the under-core, quoted-core and commented-core plants name their base ci.yml through PlantCause"
                + " (one call each, no PlantLabel call left) | " + string.Join(", ", causeCounts.Select(call =>
                    call.Name + " " + call.Cause.ToString(CultureInfo.InvariantCulture) + "/"
                    + call.Labels.ToString(CultureInfo.InvariantCulture))) + " / unread: " + causeUnread);

            // P5-65 c: the P5-61 b message text is pinned (its PlantCause call inside that Check's message), not a
            // count of PlantCause calls (the P5-63 c self-test call is no longer counted). Self-test: a planted copy
            // whose message names the flow job through PlantLabel is flagged.
            var p561Message = string.Join("\n", new[]
            {
                "                \"P5-61: JobNames limit self-test (P5-51 d): a flow job planted beside the P5-51"
                    + " comment plant is not\"",
                "                + \" listed and no job block holds the plant; a tab-indented job line ends the list | \"",
                "                + PlantCause(\"flow job\", plantedFlowJob, \"comment line\", plantedComment) + \": \""
                    + " + flowJobs",
                "                + \" / tab: \" + tabJobs);\n",
            });
            var plantedMessage = Plant(here, "+ PlantCause(\"flow job\", plantedFlowJob, \"comment line\", plantedComment)",
                "+ PlantLabel(\"flow job\", plantedFlowJob)");
            // P5-67: the pin reads both texts with whitespace collapsed (each line trimmed, runs of spaces and line
            // breaks as one space) through CommentWords, the one collapse of this file (P5-45 a), over the whole text
            // between two sentinel lines (a line's leading '/' is dropped too, alike on both texts); so a reflowed
            // copy still matches. exact true, the self-test mutant, is the P5-65 exact read.
            // P5-69: every whitespace character but the line break is first mapped to a space (anyWhitespace; false,
            // the mutant, is the P5-67 space-only split), and '/' is masked around the CommentWords call (maskSlash;
            // false, the mutant, is the P5-67 read), so a line's leading '/' is no longer dropped: a //-commented copy
            // does not match. CommentWords stays the one split of this file (P5-45 a).
            // P5-71: the '/' mask is the sentinel U+0004, put back as '/' after the call, so a U+0004 already in a
            // text reads as '/' (stated; planted in P5-71 a; this file holds none, pinned there).
            // P5-73: the mask is escaped (escapedMask): '/' becomes U+0004 's' and a U+0004 already in the text
            // U+0004 'e', both undone after the call, so every text reads back as itself (no sentinel collision;
            // planted in P5-71 a). escapedMask false, the mutant, is the P5-71 sentinel read.
            // P5-75: Collapsed's markerMask masks the CommentWords sentinels too (U+0001 as U+0004 'a', U+0002 as U+0004
            // 'b', undone after the call), so a text holding them reads back as itself (escaped mask only; planted in
            // P5-75 b). markerMask false, the mutant, is the P5-73 read (a U+0002 line ends the read).
            static string Collapsed(string text, bool anyWhitespace = true, bool maskSlash = true,
                bool escapedMask = true, bool markerMask = true)
            {
                var slashMask = escapedMask ? "\u0004s" : "\u0004";
                var markers = maskSlash && escapedMask && markerMask;
                var maskedText = string.Concat(text.Select(character =>
                    anyWhitespace && character != '\n' && char.IsWhiteSpace(character) ? " "
                    : maskSlash && character == '/' ? slashMask
                    : markers && character == '\u0001' ? "\u0004a"
                    : markers && character == '\u0002' ? "\u0004b"
                    : maskSlash && escapedMask && character == '\u0004' ? "\u0004e" : character.ToString()));
                var collapsedWords = CommentWords("\u0001\n" + maskedText + "\n\u0002", "\u0001", "\u0002")
                    .TrimStart('\u0001').TrimStart();
                var restored = collapsedWords.Replace(slashMask, "/", StringComparison.Ordinal);
                if (markers)
                    restored = restored.Replace("\u0004a", "\u0001", StringComparison.Ordinal)
                        .Replace("\u0004b", "\u0002", StringComparison.Ordinal);
                return restored.Replace("\u0004e", "\u0004", StringComparison.Ordinal);
            }
            int P561Pins(string text, bool exact = false, bool anyWhitespace = true, bool maskSlash = true) =>
                exact ? Count(text, p561Message) : Count(Collapsed(text, anyWhitespace, maskSlash),
                    Collapsed(p561Message, anyWhitespace, maskSlash));
            Check(P561Pins(here) == 1 && plantedMessage.Length > 0 && P561Pins(plantedMessage) == 0,
                "P5-65: the P5-61 b message text is pinned (its PlantCause call; a planted copy naming the flow job"
                + " through PlantLabel is flagged) | pinned "
                + P561Pins(here).ToString(CultureInfo.InvariantCulture) + " / "
                + PlantLabel("PlantLabel message", plantedMessage) + ": "
                + P561Pins(plantedMessage).ToString(CultureInfo.InvariantCulture));

            // P5-65 d: JobNames unquotes a key ('...' or "...") and strips a trailing comment (a '#' after a space);
            // a '#' with no space before it is no comment, so '  hash-job:#x' ends with no ':' and is not listed.
            // The as-written read (asWritten true, the P5-63 behaviour) is the self-test mutant.
            var keyForms = "jobs:\n  'single-job':\n  spaced-job:   # x\n  hash-job:#x\n  \"double-job\": # y\n";
            var keyRead = string.Join(",", JobNames(keyForms));
            var keyMutant = string.Join(",", JobNames(keyForms, asWritten: true));
            Check(keyRead == "single-job,spaced-job,double-job" && keyMutant == "'single-job'"
                && string.Join(",", JobNames(ci)) == string.Join(",", JobNames(ci, asWritten: true)),
                "P5-65: JobNames key self-test: single- and double-quoted keys are listed unquoted, a trailing comment is"
                + " stripped, a '#' without a space before it is no comment (the as-written read, the mutant, lists only"
                + " the quoted key with its quotes); ci.yml's jobs read alike on both | " + keyRead + " / mutant: "
                + keyMutant);

            // P5-65 e: the P5-41 header states these rules.
            Check(p541.Contains("P5-65: the three widest section-d lines outside the ranges are wrapped",
                    StringComparison.Ordinal)
                && p541.Contains("P5-63 and P5-65 checks have their own named ranges", StringComparison.Ordinal)
                && p541.Contains("This supersedes the P5-63 job-key statement", StringComparison.Ordinal)
                && p541.Contains("The P5-61 b message text is pinned", StringComparison.Ordinal),
                "P5-65: the P5-41 header states the wrapping and new count, the named P5-63/P5-65 ranges, the"
                + " PlantCause bases, the JobNames unquoting and the P5-61 b message pin | " + Short(p541));

            // P5-67 a: the widest section-d lines left outside the ranges are under 218 columns (the P5-55 plant-guard
            // condition, 222, and the P5-54 verify.ps1 message, 218, are wrapped; P5-61 c pins the count, 166).
            // P5-69: the bound is lowered to the measured widest, 207 (the 214-, 209- and 208-column lines are wrapped).
            var widestOutside = wideOutside.Length == 0 ? 0 : wideOutside.Max(entry => entry.Length);
            // P5-71: lowered again to the measured widest, 201 (the 207-, 206- and 202-column lines are wrapped).
            // P5-73: lowered again to the measured widest, 195 (the 201-, 199- and 196-column lines are wrapped).
            // P5-75: lowered again to the measured widest, 183 (the 195-, 186-, 185- and two 184-column lines are wrapped).
            Check(widestOutside > 125 && widestOutside <= 183,
                "P5-67/P5-69/P5-71/P5-73/P5-75: the widest section-d line outside the four P5-59 c ranges is at most 183"
                + " columns (the 222-, 218-, 214-, 209-, 208-, 207-, 206-, 202-, 201-, 199-, 196-, 195-, 186-, 185- and"
                + " 184-column lines are wrapped) | widest "
                + widestOutside.ToString(CultureInfo.InvariantCulture));

            // P5-67 b: JobNames reads a quoted key to its closing quote: a ' #' inside the quotes is no comment and a
            // space inside them is part of the key; a trailing comment after the key is stripped as before.
            const string QuotedKeys = "jobs:\n  \"hash #job\":\n  'spaced job':\n  \"spaced # both\": # c\n  'tight':#x\n"
                + "  plain-job: # x\n";
            var quotedRead = string.Join(",", JobNames(QuotedKeys));
            var quotedMutant = string.Join(",", JobNames(QuotedKeys, quoteAware: false));
            Check(quotedRead == "hash #job,spaced job,spaced # both,plain-job" && quotedMutant == "plain-job",
                "P5-67: JobNames quoted-key self-test: a ' #' inside a quoted key is no comment and a quoted key holding a"
                + " space is listed; a '#' right after the ':' is no comment (the P5-65 read, the mutant, lists only the"
                + " plain key) | " + quotedRead + " / mutant: " + quotedMutant);

            // P5-67 c: BlocksHolding (P5-59 a) finds a plant under a quoted or commented core key: its JobBlock reads
            // the key as JobNames does. Reach's JobBlock still reads the key as written (P5-63 b, fails closed).
            var underQuoted = Plant(ci, "\n  core:\n", "\n  \"core\":\n" + P551CommentLine + "\n");
            var underCommented = Plant(ci, "\n  core:\n", "\n  core: # x\n" + P551CommentLine + "\n");
            var heldQuoted = BlocksHolding(underQuoted, P551CommentLine);
            var heldCommented = BlocksHolding(underCommented, P551CommentLine);
            var heldMutant = BlocksHolding(underQuoted, P551CommentLine, keyRead: false)
                + BlocksHolding(underCommented, P551CommentLine, keyRead: false);
            Check(heldQuoted == "core" && heldCommented == "core" && heldMutant.Length == 0
                && JobNames(ci).All(job => JobBlock(ci, job, keyRead: true) == JobBlock(ci, job))
                && Reach(underQuoted) == "core" && Reach(underCommented) == "core",
                "P5-67: BlocksHolding self-test: the P5-51 comment line planted under a quoted or commented core key is"
                + " held by core's block (the as-written JobBlock, the mutant, misses both; ci.yml's blocks read alike);"
                + " Reach still reds both as core (fails closed) | mutant: " + heldMutant + " / "
                + PlantCause("under quoted core", underQuoted, "ci.yml", ci) + ": " + heldQuoted + " / "
                + PlantCause("under commented core", underCommented, "ci.yml", ci) + ": " + heldCommented);

            // P5-67 d: the P5-65 c pin reads the P5-61 b message with whitespace collapsed: a reflowed copy (a line
            // joined, a line re-indented) still matches; the PlantLabel copy is still flagged.
            var reflowed = Plant(here, p561Message, p561Message
                .Replace("\n                + \" / tab: \"", " + \" / tab: \"", StringComparison.Ordinal)
                .Replace("                + PlantCause(", "                    + PlantCause(", StringComparison.Ordinal));
            Check(reflowed.Length > 0 && P561Pins(reflowed) == 1 && P561Pins(plantedMessage) == 0
                && P561Pins(reflowed, exact: true) == 0,
                "P5-67: the P5-61 b message pin reads whitespace collapsed: a reflowed copy still matches (the exact read,"
                + " the mutant, misses it), the PlantLabel copy is flagged | " + PlantLabel("reflowed message", reflowed)
                + ": "
                + P561Pins(reflowed).ToString(CultureInfo.InvariantCulture) + " / PlantLabel copy: "
                + P561Pins(plantedMessage).ToString(CultureInfo.InvariantCulture));

            // P5-67 e: the P5-41 header states these rules; the P5-67 checks sit inside the P5-65 named range.
            var p567Range = CommentRange(hereLines, "// P5-67 a: the widest", "// P5-55" + " e: the P5-41 header");
            Check(p567Range.Start > namedRead[1].Range.Start && p567Range.End == namedRead[1].Range.End
                && p541.Contains("P5-67: the next two widest section-d lines outside the ranges are wrapped",
                    StringComparison.Ordinal)
                && p541.Contains("a quoted key is read to its closing quote", StringComparison.Ordinal)
                && p541.Contains("BlocksHolding reads the key as JobNames does", StringComparison.Ordinal)
                && p541.Contains("whitespace collapsed", StringComparison.Ordinal),
                "P5-67: the P5-41 header states the wrapping and new count, the quoted-key read, the key-read"
                + " BlocksHolding and the whitespace-collapsed message pin | " + Short(p541));

            // P5-69 a: the P5-65 c collapse splits on any whitespace: a tab-reflowed copy of the P5-61 b message (a tab
            // after a '+', a tab around another '+') still matches. Collapsed maps every whitespace character but the
            // line break to a space before CommentWords, which still holds the one split of this file (P5-45 a).
            var tabbed = Plant(here, p561Message, p561Message
                .Replace("+ PlantCause(", "+\tPlantCause(", StringComparison.Ordinal)
                .Replace(" + flowJobs", "\t+\tflowJobs", StringComparison.Ordinal));
            Check(tabbed.Length > 0 && P561Pins(tabbed) == 1 && P561Pins(tabbed, anyWhitespace: false) == 0
                && P561Pins(here, anyWhitespace: false) == 1,
                "P5-69: the P5-61 b message pin reads any whitespace collapsed: a tab-reflowed copy still matches (the"
                + " space-only split, the mutant, misses it) | "
                + PlantLabel("tabbed message", tabbed) + ": " + P561Pins(tabbed).ToString(CultureInfo.InvariantCulture));

            // P5-69 b: CommentWords drops a line's leading '/', so a //-commented copy of the message read as the
            // live one; Collapsed masks '/' around that call, so a commented copy no longer satisfies the pin.
            var commented = Plant(here, p561Message, string.Join("\n", p561Message.Split('\n')
                .Select(line => line.Length == 0 ? line : "                // " + line.TrimStart())));
            Check(commented.Length > 0 && P561Pins(commented) == 0 && P561Pins(commented, maskSlash: false) == 1
                && P561Pins(here, maskSlash: false) == 1,
                "P5-69: a //-commented copy of the P5-61 b message does not satisfy the pin (the unmasked read, the"
                + " mutant, takes it as the live message) | "
                + PlantLabel("commented message", commented) + ": "
                + P561Pins(commented).ToString(CultureInfo.InvariantCulture));

            // P5-69 c: JobKey readings, planted and pinned (YAML escapes are not read): the empty quoted key '  "":'
            // reads as the empty key, so it is not listed; a key with an escaped quote ('it''s' or "a\"b") ends at
            // that quote, which no ':' follows, so it is not listed either; the P5-65 read lists neither escape
            // as YAML does: it keeps the text between the outer quotes as written.
            var escapeLines = new[] { "  \"\":", "  'it''s':", "  \"a\\\"b\":" };
            var escapeRead = string.Join("|", escapeLines.Select(line => JobKey(line)));
            var escapeMutant = string.Join("|", escapeLines.Select(line => JobKey(line, quoteAware: false)));
            var escapeJobs = string.Join(",", JobNames("jobs:\n" + string.Join("\n", escapeLines) + "\n  plain-job:\n"));
            Check(escapeRead == "||" && escapeMutant == "|it''s|a\\\"b" && escapeJobs == "plain-job",
                "P5-69: JobKey escape self-test: the empty quoted key and the escaped-quote keys ('' and \\\") are not"
                + " listed (escapes not read); the P5-65 read keeps them as written | "
                + JsonSerializer.Serialize(escapeRead) + " / P5-65 read: " + JsonSerializer.Serialize(escapeMutant)
                + " / jobs: " + escapeJobs);

            // P5-69 d: the P5-41 header states these rules and cites the P5-67 CI runs.
            Check(p541.Contains("P5-67 red 47652105975 and green 47654827212", StringComparison.Ordinal)
                && p541.Contains("P5-69: the next three widest section-d lines outside the ranges are wrapped",
                    StringComparison.Ordinal)
                && p541.Contains("a tab-reflowed copy still matches", StringComparison.Ordinal)
                && p541.Contains("a //-commented copy", StringComparison.Ordinal)
                && p541.Contains("the empty quoted key", StringComparison.Ordinal),
                "P5-69: the P5-41 header cites the P5-67 runs and states the wrapping, the any-whitespace and"
                + " '/'-masked collapse and the JobKey escape readings | " + Short(p541));

            // P5-71 a: Collapsed masked '/' with the sentinel U+0004, so a U+0004 already in a text read as '/' after
            // the collapse: a copy of the P5-61 b message with U+0004 for its '/' satisfied the pin; this file holds no
            // U+0004 character (pinned). P5-73: re-pinned on the escaped mask (escapedMask, stated beside Collapsed):
            // a U+0004 reads back as itself, so that copy is flagged; the P5-71 sentinel read (escapedMask false),
            // the mutant, still lets it satisfy the pin.
            var sentinelCopy = Plant(here, p561Message,
                p561Message.Replace(" / tab", " \u0004 tab", StringComparison.Ordinal));
            var sentinelRead = Count(Collapsed(sentinelCopy, escapedMask: false),
                Collapsed(p561Message, escapedMask: false));
            Check(sentinelCopy.Length > 0 && P561Pins(sentinelCopy) == 0 && P561Pins(sentinelCopy, exact: true) == 0
                && sentinelRead == 1 && Collapsed("a\u0004b") == "a\u0004b" && Collapsed("a/b") == "a/b"
                && Collapsed("a\u0004s/b") == "a\u0004s/b" && Collapsed("//a\u0004e") == "//a\u0004e"
                && !here.Contains('\u0004'),
                "P5-71/P5-73: escaped-mask self-test: a U+0004 in a text reads back as itself (a copy of the P5-61 b"
                + " message with U+0004 for its '/' is flagged; the P5-71 sentinel read, the mutant, lets it satisfy"
                + " the pin); this file holds none | " + PlantLabel("U+0004 message", sentinelCopy) + ": "
                + P561Pins(sentinelCopy).ToString(CultureInfo.InvariantCulture) + " / sentinel read: "
                + sentinelRead.ToString(CultureInfo.InvariantCulture) + " / "
                + JsonSerializer.Serialize(Collapsed("a\u0004b")));

            // P5-71 b: a core job written with an escaped quoted key ("\u0063ore", which YAML reads as core) is not
            // read as core: JobKey keeps the escape as written (P5-69 c), so Reach reds the reach as core and
            // BlocksHolding names the as-written key for a plant under it (non-empty: the P5-59 a check reds).
            const string EscapedCore = "\n  \"\\u0063ore\":\n";
            var escapedCore = Plant(ci, "\n  core:\n", EscapedCore);
            var underEscaped = Plant(ci, "\n  core:\n", EscapedCore + P551CommentLine + "\n");
            var escapedJobs = JobNames(escapedCore);
            var heldEscaped = BlocksHolding(underEscaped, P551CommentLine);
            Check(escapedCore.Length > 0 && !escapedJobs.Contains("core") && escapedJobs.Contains("\\u0063ore")
                && Reach(escapedCore) == "core" && Reach(underEscaped) == "core" && heldEscaped == "\\u0063ore",
                "P5-71: escaped-key self-test: a core job keyed \"\\u0063ore\" (YAML reads core) is listed as written,"
                + " reds the reach as core and holds a plant under it by its as-written key (fails closed) | "
                + PlantCause("escaped core", escapedCore, "ci.yml", ci) + ": " + Reach(escapedCore) + " / "
                + PlantCause("under escaped core", underEscaped, "ci.yml", ci) + ": " + heldEscaped);

            // P5-71 c: the P5-41 header states these rules and cites the P5-69 CI runs.
            Check(p541.Contains("P5-69 red 47725750958 and green 47727087035", StringComparison.Ordinal)
                && p541.Contains("P5-71: the next three widest section-d lines outside the ranges are wrapped",
                    StringComparison.Ordinal)
                && p541.Contains("Collapsed's '/' mask is the sentinel U+0004", StringComparison.Ordinal)
                && p541.Contains("an escaped quoted key", StringComparison.Ordinal)
                && p541.Contains("pins that Collapsed calls CommentWords", StringComparison.Ordinal),
                "P5-71: the P5-41 header cites the P5-69 runs and states the wrapping, the U+0004 sentinel, the"
                + " escaped core key and the Collapsed-CommentWords pin | " + Short(p541));

            // P5-73 a: JobKey reads a double-quoted key as written (YAML escapes are not read, stated): the P5-71 b
            // escaped core key reads as \u0063ore, so that plant still reds the reach as core (fails closed).
            // yamlEscapes true, the mutant, reads the escapes as YAML does ("\u0063ore" as core, "a\"b" as a"b).
            var escapedLine = EscapedCore.Trim('\n');
            var escapedFlip = JobKey(escapedLine, yamlEscapes: true);
            Check(JobKey(escapedLine) == "\\u0063ore" && escapedFlip == "core"
                && JobKey("  \"a\\\"b\":", yamlEscapes: true) == "a\"b" && JobKey("  'core':", yamlEscapes: true) == "core",
                "P5-73: JobKey reads a double-quoted key as written (YAML escapes not read, stated): the P5-71 b"
                + " escaped core key reads as \\u0063ore; the YAML escape read, the mutant, reads it as core | as"
                + " written: " + JobKey(escapedLine) + " / mutant: " + escapedFlip);

            // P5-73 b: CollapsedCallsWords (P5-45 a) reads Collapsed's body up to the P561Pins declaration, so that
            // end marker must follow Collapsed: a planted reorder (P561Pins declared first) reads no body (flagged).
            var collapsedAt = here.IndexOf("            static string Collap" + "sed(", StringComparison.Ordinal);
            var p561At = here.IndexOf("            int P561" + "Pins(", StringComparison.Ordinal);
            var p561Next = p561At < 0 ? -1 : here.IndexOf("\n            Check(", p561At, StringComparison.Ordinal);
            var reordered = collapsedAt < 0 || p561At < collapsedAt || p561Next < 0 ? ""
                : Plant(here, here[collapsedAt..(p561Next + 1)], here[p561At..(p561Next + 1)] + here[collapsedAt..p561At]);
            Check(collapsedAt >= 0 && p561At > collapsedAt && CollapsedCallsWords(here) && reordered.Length > 0
                && !CollapsedCallsWords(reordered),
                "P5-73: the CollapsedCallsWords end marker (the P561Pins declaration) follows Collapsed; a planted"
                + " reorder (P561Pins first) is flagged | Collapsed at " + collapsedAt.ToString(CultureInfo.InvariantCulture)
                + ", P561Pins at " + p561At.ToString(CultureInfo.InvariantCulture) + " / " + PlantLabel("reorder", reordered)
                + ": " + (CollapsedCallsWords(reordered) ? "calls" : "flagged"));

            // P5-73 c: the P5-41 header states these rules, cites the P5-71 CI runs, shows the escaped key as written
            // and drops the redundant P5-71 lead-in.
            Check(p541.Contains("P5-71 red 47825406653 and green 47827324830", StringComparison.Ordinal)
                && p541.Contains("P5-73: the next three widest section-d lines outside the ranges are wrapped",
                    StringComparison.Ordinal)
                && p541.Contains("(\"\\u0063ore\":, which YAML reads as core)", StringComparison.Ordinal)
                && !p541.Contains("47727087035). P5-71:", StringComparison.Ordinal)
                && p541.Contains("an escaped mask", StringComparison.Ordinal)
                && p541.Contains("yamlEscapes true, the mutant", StringComparison.Ordinal)
                && p541.Contains("must follow Collapsed", StringComparison.Ordinal),
                "P5-73: the P5-41 header cites the P5-71 runs and states the wrapping, the escaped mask, the as-written"
                + " JobKey and its mutant and the CollapsedCallsWords order; it shows the escaped key as written | "
                + Short(p541));

            // P5-75 a: JobKey's YAML escape read (yamlEscapes, the P5-73 mutant) reads the run of backslashes before a
            // double quote: an odd run escapes the quote, an even run is escaped backslashes, so "core\\": (YAML reads
            // core\) ends at its closing quote. Planted on a copy of ci.yml (core renamed so): the escape read lists
            // core\ and Reach still reds the reach as core (fails closed); the P5-73 read ran past that quote (no key).
            var backslashCore = Plant(ci, "\n  core:\n", "\n  \"core\\\\\":\n");
            var backslashKeys = backslashCore.Split('\n').Select(line => JobKey(line, yamlEscapes: true))
                .Where(key => key.Length > 0).ToArray();
            Check(backslashCore.Length > 0 && backslashKeys.Contains("core\\") && !backslashKeys.Contains("core")
                && Reach(backslashCore) == "core" && JobKey("  \"core\\\\\":") == "core\\\\"
                && JobKey("  \"a\\\\\\\"b\":", yamlEscapes: true) == "a\\\"b"
                && JobKey("  \"a\\\"b\":", yamlEscapes: true) == "a\"b",
                "P5-75: JobKey escape read (the yamlEscapes mutant): an escaped backslash before the closing quote ends"
                + " the key (\"core\\\\\": reads core\\; an odd run still escapes the quote) | "
                + PlantCause("backslash core", backslashCore, "ci.yml", ci) + ": " + string.Join(",", backslashKeys)
                + " / reach: " + Reach(backslashCore));

            // P5-75 b: Collapsed masks the CommentWords sentinels too (markerMask): a U+0001 or U+0002 in a text becomes
            // U+0004 'a' or 'b' (undone after the call), so it reads back as itself. markerMask false, the mutant, is the
            // P5-73 read: a line holding U+0002 ends the read there (a U+0001 read back already: the start sentinel is
            // the first line). Planted on a copy of the P5-61 b message (U+0002 for its '/', U+0001 before it).
            var markerCopy = Plant(p561Message, " / tab", " \u0002 tab");
            var markerExpected = Collapsed(p561Message).Replace("/ tab", "\u0002 tab", StringComparison.Ordinal);
            var markerMutant = Collapsed(markerCopy, markerMask: false);
            Check(markerCopy.Length > 0 && Collapsed(markerCopy) == markerExpected && markerMutant != markerExpected
                && Collapsed("\u0001" + p561Message) == "\u0001 " + Collapsed(p561Message)
                && Collapsed("a\u0001b\n\u0002c") == "a\u0001b \u0002c"
                && Collapsed("\u0004a\u0001\u0004b") == "\u0004a\u0001\u0004b",
                "P5-75: marker-mask self-test: a U+0001 or U+0002 in a text reads back as itself through Collapsed (a"
                + " copy of the P5-61 b message with U+0002 for its '/'; the P5-73 read, the mutant, ends at that line) | "
                + PlantLabel("U+0002 message", markerCopy) + ": " + JsonSerializer.Serialize(Short(Collapsed(markerCopy)))
                + " / mutant: " + JsonSerializer.Serialize(Short(markerMutant)));

            // P5-75 c: the P5-41 header cites the P5-73 CI runs, states these rules and drops the redundant P5-69
            // lead-in (its CI evidence kept as a sentence, as P5-73 did for P5-71). P5-77: the marker mask is pinned by
            // its whole P5-75 header sentence (MarkerSentence), not a bare "markerMask" (planted in P5-77 a). P5-79:
            // MarkerSentence runs through "reads back as itself" (the P5-77 clause is the mutant, planted in P5-79 a),
            // and the Collapsed comment words it as the header does (pinned in P5-79 c).
            const string MarkerSentence = "Collapsed's markerMask masks the CommentWords sentinels too (U+0001 as U+0004"
                + " 'a', U+0002 as U+0004 'b', undone after the call), so a text holding them reads back as itself";
            Check(p541.Contains("P5-73 red 47982836061 and green 47984439060", StringComparison.Ordinal)
                && p541.Contains("P5-75: the next five widest section-d lines outside the ranges are wrapped",
                    StringComparison.Ordinal)
                && p541.Contains("CI evidence of P5-67: P5-67 red 47652105975 and green 47654827212.",
                    StringComparison.Ordinal)
                && !p541.Contains("47654827212). P5-69:", StringComparison.Ordinal)
                && !p541.Contains("P5-69 (CI evidence", StringComparison.Ordinal)
                && p541.Contains("an even run is escaped backslashes", StringComparison.Ordinal)
                && p541.Contains(MarkerSentence, StringComparison.Ordinal),
                "P5-75: the P5-41 header cites the P5-73 runs and states the wrapping, the backslash-run escape read and"
                + " the marker mask; the P5-69 paragraph has no redundant lead-in | " + Short(p541));

            // P5-77 a: the P5-75 c pin reads the whole markerMask sentence: a copy of the real P5-41 header with that
            // sentence replaced by a stray markerMask mention is flagged (the bare "markerMask" read, the mutant, passes).
            const string HeaderFirst = "// P5-41: the 'mcp stdout failed' stderr line falls back";
            const string HeaderLast = "static void RunP5_41(";
            var headerStart = here.IndexOf(HeaderFirst, StringComparison.Ordinal);
            var headerEnd = headerStart < 0 ? -1 : here.IndexOf(HeaderLast, headerStart, StringComparison.Ordinal);
            var headerRaw = headerEnd < 0 ? "" : here[headerStart..(headerEnd + HeaderLast.Length)];
            // P5-79 a: the sentence spans header lines, so the plant replaces its raw span (from its first words to
            // "reads back as itself", line breaks and comment markers included).
            var sentenceAt = headerRaw.IndexOf("Collapsed's markerMask masks", StringComparison.Ordinal);
            var sentenceEnd = sentenceAt < 0 ? -1
                : headerRaw.IndexOf("reads back as itself", sentenceAt, StringComparison.Ordinal);
            var sentenceRaw = sentenceEnd < 0 ? "" : headerRaw[sentenceAt..(sentenceEnd + "reads back as itself".Length)];
            var strayHeader = Plant(headerRaw, sentenceRaw, "markerMask (a stray mention)");
            var strayWords = CommentWords(strayHeader, HeaderFirst, HeaderLast);
            // P5-79 a: the marker read; bare (the P5-77 mutant) reads "markerMask" alone, clause (the P5-79 mutant) the
            // P5-77 MarkerSentence, the first clause only.
            const string MarkerClause = "Collapsed's markerMask masks the CommentWords sentinels too";
            static bool PinsMarker(string words, bool bare = false, bool clause = false) =>
                words.Contains(bare ? "markerMask" : clause ? MarkerClause : MarkerSentence, StringComparison.Ordinal);
            Check(headerRaw.Length > 0 && strayHeader.Length > 0 && PinsMarker(p541)
                && !PinsMarker(strayWords) && PinsMarker(strayWords, bare: true),
                "P5-77: the P5-75 c pin reads the whole markerMask sentence; a planted header with a stray markerMask"
                + " mention and that sentence removed is flagged (the bare read, the mutant, passes it) | "
                + PlantLabel("stray markerMask header", strayHeader) + ": whole "
                + (PinsMarker(strayWords) ? "passes" : "flags") + ", bare "
                + (PinsMarker(strayWords, bare: true) ? "passes" : "flags") + ": " + Short(strayWords));

            // P5-77 b: the P5-41 header cites the P5-75 CI runs and states the whole-sentence pin.
            Check(p541.Contains("CI evidence of P5-75: P5-75 red 48112262644 and green 48117096664.",
                    StringComparison.Ordinal)
                && p541.Contains("P5-77: the P5-75 c header check pins the whole markerMask sentence",
                    StringComparison.Ordinal),
                "P5-77: the P5-41 header cites the P5-75 runs and states the whole markerMask sentence pin | "
                + Tail(p541));

            // P5-79 a: MarkerSentence is the whole header sentence: a copy of the header with its tail changed ("reads
            // back changed") is flagged; the P5-77 clause read, the mutant, passes it.
            var tailHeader = Plant(headerRaw, "holding them reads back as itself", "holding them reads back changed");
            var tailWords = CommentWords(tailHeader, HeaderFirst, HeaderLast);
            Check(MarkerSentence.StartsWith(MarkerClause, StringComparison.Ordinal)
                && MarkerSentence.EndsWith("reads back as itself", StringComparison.Ordinal) && PinsMarker(p541)
                && tailHeader.Length > 0 && !PinsMarker(tailWords) && PinsMarker(tailWords, clause: true),
                "P5-79: MarkerSentence is the whole P5-75 header sentence (through 'reads back as itself'); a planted"
                + " header with that tail changed is flagged (the P5-77 clause read, the mutant, passes it) | "
                + PlantLabel("changed-tail header", tailHeader) + ": whole "
                + (PinsMarker(tailWords) ? "passes" : "flags") + ", clause "
                + (PinsMarker(tailWords, clause: true) ? "passes" : "flags"));

            // P5-79 b: a header-citation message shows the header's tail (Tail: its last 300 characters, where the
            // newest paragraph is), not Short's first 300; Short, the mutant, misses the tail.
            static string Tail(string text) => text.Length > 300 ? "..." + text[^300..] : text;
            var headerTail = p541.Length < 40 ? "" : p541[^40..];
            Check(headerTail.Length > 0 && Tail(p541).EndsWith(headerTail, StringComparison.Ordinal)
                && !Short(p541).Contains(headerTail, StringComparison.Ordinal),
                "P5-79: the header-citation messages show the P5-41 header's tail (Tail), not its first 300 characters"
                + " (Short, the mutant) | tail " + JsonSerializer.Serialize(headerTail));

            // P5-79 c: the P5-41 header's marker-literal copies (p541, wide541) are pinned equal to HeaderFirst and
            // HeaderLast (not shared: the p541 line is 127 columns, one of the 151 pinned in P5-61 c); a planted
            // wide541 line with another end marker is flagged.
            static bool CopiesEqual(string source) =>
                Count(source, "            var p541 = CommentWords(here, \"" + HeaderFirst + "\", \"" + HeaderLast
                    + "\");\n") == 1
                && Count(source, "            var wide541 = Wide(here, \"" + HeaderFirst + "\", \"" + HeaderLast
                    + "\");\n") == 1;
            var otherEnd = Plant(here, "\"" + HeaderLast + "\");\n            Check(wide539",
                "\"static void RunP5_39(\");\n            Check(wide539");
            Check(CopiesEqual(here) && otherEnd.Length > 0 && !CopiesEqual(otherEnd),
                "P5-79: the p541 and wide541 header reads use HeaderFirst and HeaderLast, copied equal (pinned) | "
                + PlantLabel("other end marker", otherEnd) + ": " + (CopiesEqual(otherEnd) ? "equal" : "flagged"));

            // P5-79 c: the Collapsed comment words the marker mask as the P5-41 header does (MarkerSentence); a
            // planted copy with the P5-75 comment wording ("also masks") is flagged.
            static string CollapsedComment(string source) =>
                CommentWords(source, "// P5-75: " + "Collapsed's markerMask", "static string Collap" + "sed(");
            var alsoMasks = Plant(here, "// P5-75: " + MarkerClause, "// P5-75: Collapsed's markerMask also masks the"
                + " CommentWords sentinels");
            Check(CollapsedComment(here).Contains(MarkerSentence, StringComparison.Ordinal) && alsoMasks.Length > 0
                && !CollapsedComment(alsoMasks).Contains(MarkerSentence, StringComparison.Ordinal),
                "P5-79: the Collapsed comment words the marker mask as the P5-41 header does (MarkerSentence) | "
                + PlantLabel("also-masks comment", alsoMasks) + ": " + Short(CollapsedComment(here)));

            // P5-79 d: the P5-41 header cites the P5-77 CI runs and states these rules.
            Check(p541.Contains("CI evidence of P5-77: P5-77 red 48247668463 and green 48250487618.",
                    StringComparison.Ordinal)
                && p541.Contains("P5-79: the P5-75 c and P5-77 a marker pin reads the whole header sentence",
                    StringComparison.Ordinal)
                && p541.Contains("the copies are pinned equal", StringComparison.Ordinal)
                && p541.Contains("not Short's first 300", StringComparison.Ordinal),
                "P5-79: the P5-41 header cites the P5-77 runs and states the whole-sentence, bare-read, Tail, copy and"
                + " Collapsed-comment pins | " + Tail(p541));

            // P5-55 e: the P5-41 header states these rules.
            Check(p541.Contains("P5-55: NonCommentLines is a named helper outside Reach", StringComparison.Ordinal)
                && p541.Contains("a shell '#' line inside a run: | scalar is read as a comment too", StringComparison.Ordinal)
                && p541.Contains("fails as '<label> not planted'", StringComparison.Ordinal)
                && p541.Contains("skipCommentLines is the one comment flag of Reach", StringComparison.Ordinal)
                && p541.Contains("the section 9 check matches the whole setting BIM_TEST_P3_38_SECTION=9 at a token boundary", StringComparison.Ordinal),
                "P5-55: the P5-41 header states the lifted NonCommentLines and its run: scalar rule, the 'not planted' plant guard, the one"
                + " comment flag and the whole-setting section 9 match | " + Short(p541));

            // P5-45 e, updated by P5-47: the P5-38 collapse in tests/mcp/TwiceReadToolTests.cs is now a CommentWords call.
            Check(p541.Contains("P5-47: tests/mcp/TwiceReadToolTests.cs P5-38 calls CommentWords for the provenance paragraph (no inline copy left", StringComparison.Ordinal),
                "P5-45/P5-47: the P5-41 header states that tests/mcp/TwiceReadToolTests.cs P5-38 calls CommentWords (the P5-45 duplication is gone) | " + Short(p541));

            // P5-47 a: tests/mcp/TwiceReadToolTests.cs P5-38 calls CommentWords (no inline collapse of the provenance paragraph left).
            var twicePath = Path.Combine(root, "tests", "mcp", "TwiceReadToolTests.cs");
            var twice = File.Exists(twicePath) ? File.ReadAllText(twicePath).ReplaceLineEndings("\n") : "";
            var inlineRule = "line.StartsWith(\"//\", StringComparison.Ordinal) ? line[2..] : " + "line";
            var twiceCall = "StdoutFailureToolTests.CommentWords(hereSource, \"// Provenance (P5-36;\", \"// Provenance addendum (P5-40;\")";
            Check(twice.Length > 0 && Count(twice, twiceCall) == 1 && Count(twice, inlineRule) == 0,
                "P5-47: tests/mcp/TwiceReadToolTests.cs P5-38 takes the provenance words from"
                + " StdoutFailureToolTests.CommentWords (one call, no inline one-'//' collapse left) | calls "
                + Count(twice, twiceCall).ToString(CultureInfo.InvariantCulture) + " inline " + Count(twice, inlineRule).ToString(CultureInfo.InvariantCulture));

            // P5-47 c: Wide and CommentWords share one range finder, CommentRange.
            var finder = "Array.FindIndex(lines, " + "start, ";
            Check(Count(here, finder) == 1 && Count(here, "CommentRange(lines, first, " + "last)") == 2
                && here.Contains("    internal static (int Start, int End) CommentRange(string[] lines, string first, string last)\n", StringComparison.Ordinal),
                "P5-47: Wide and CommentWords find their line range through the one class-level CommentRange (one end-marker search in this file) | finders "
                + Count(here, finder).ToString(CultureInfo.InvariantCulture) + " calls "
                + Count(here, "CommentRange(lines, first, " + "last)").ToString(CultureInfo.InvariantCulture));

            // P5-47 d: the P5-37 header is at most 125 columns too.
            var wide537 = Wide(here, "// P5-37: an MCP server stdout that fails", "internal static class StdoutFailureToolTests");
            Check(wide537.Length == 0,
                "P5-47: the P5-37 header of tests/mcp/StdoutFailureToolTests.cs is at most 125 characters per line | wider: " + wide537);
        }

        check(failures.Count == 0, "P5-41 mcp stderr fallback: every check passed; failing (" + failures.Count.ToString(CultureInfo.InvariantCulture) + "): " + string.Join(" || ", failures));
    }

    // P5-45: the one comment-word collapse of RunP5_41 section d (P5-43's local Words, hoisted). A comment block's words:
    // the lines from the one starting with `first` (trimmed) up to, not including, the one containing `last`, with the
    // comment markers removed and runs of whitespace collapsed; the empty text when either marker is missing.
    internal static string CommentWords(string source, string first, string last)
    {
        var lines = source.ReplaceLineEndings("\n").Split('\n');
        var (start, end) = CommentRange(lines, first, last);
        if (start < 0) return "";
        var text = string.Join(" ", lines[start..end].Select(line => line.Trim().TrimStart('/')));
        return string.Join(" ", text.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    // P5-47: the one range finder of CommentWords and section d's Wide: the index of the first line starting with `first`
    // (trimmed) and of the first line from it containing `last`, or (-1, -1) when either marker is missing.
    // P5-63: the range is half-open: the end-marker line is not in it, so CommentWords drops its words and Wide never
    // width-checks it; P5-61 c counts it as outside its range (a wide end-marker line is in that count unless another
    // range starts there). Self-tested in RunP5_41 section d (P5-63 a).
    internal static (int Start, int End) CommentRange(string[] lines, string first, string last)
    {
        var start = Array.FindIndex(lines, line => line.TrimStart().StartsWith(first, StringComparison.Ordinal));
        var end = start < 0 ? -1 : Array.FindIndex(lines, start, line => line.Contains(last, StringComparison.Ordinal));
        return start < 0 || end < 0 ? (-1, -1) : (start, end);
    }

    // P5-41 documented delta (new text, P5-39 text) of interfaces/mcp/Program.cs, "\n" line endings.
    static readonly (string New, string Old)[] ProgramDeltaP541 =
    {
        ("// NullReferenceException. P5-41: a Message getter that throws no longer drops the line: the message part becomes\n"
            + "// \"<Message threw <the getter's exception type>>\" (only types are read), exit 1.\n",
            "// NullReferenceException. A Message getter that throws still drops the line (the guarded write), exit 1 alone.\n"),
        ("    try { string failureText; try { failureText=stdoutFailure.Message?.ReplaceLineEndings(\" \")??\"\"; } catch(Exception getterFailure) { failureText=\"<Message threw \"+getterFailure.GetType().FullName+\">\"; } Console.Error.WriteLine(\"mcp stdout failed: \"+stdoutFailure.GetType().FullName+\": \"+failureText); } catch(Exception) { }\n",
            "    try { string? failureMessage=stdoutFailure.Message; Console.Error.WriteLine(\"mcp stdout failed: \"+stdoutFailure.GetType().FullName+\": \"+(failureMessage?.ReplaceLineEndings(\" \")??\"\")); } catch(Exception) { }\n"),
    };

    // The text with each (new, old) pair replaced back (new -> old), or null when a new text does not occur exactly once.
    static string? ReverseDelta(string text, IReadOnlyList<(string New, string Old)> delta)
    {
        foreach (var (newText, oldText) in delta)
        {
            var at = text.IndexOf(newText, StringComparison.Ordinal);
            if (at < 0 || text.IndexOf(newText, at + 1, StringComparison.Ordinal) >= 0) return null;
            text = text[..at] + oldText + text[(at + newText.Length)..];
        }
        return text;
    }

    // P5-41: an exception whose Message getter throws MessageGetterThrowsException (two levels).
    sealed class DoubleMessageGetterThrowsException : Exception
    {
        public DoubleMessageGetterThrowsException() { }
        public DoubleMessageGetterThrowsException(string message) : base(message) { }
        public DoubleMessageGetterThrowsException(string message, Exception inner) : base(message, inner) { }
        public override string Message => throw new MessageGetterThrowsException();
    }

    // P5-39: an exception whose Message is null (the formula must print "" for it).
    sealed class NullMessageException : Exception
    {
        public NullMessageException() { }
        public NullMessageException(string message) : base(message) { }
        public NullMessageException(string message, Exception inner) : base(message, inner) { }
        public override string Message => null!;
    }

    // An exception whose Message getter throws InvalidOperationException(GetterMessage).
    sealed class MessageGetterThrowsException : Exception
    {
        public MessageGetterThrowsException() { }
        public MessageGetterThrowsException(string message) : base(message) { }
        public MessageGetterThrowsException(string message, Exception inner) : base(message, inner) { }
        public override string Message => throw new InvalidOperationException(GetterMessage);
    }
}
