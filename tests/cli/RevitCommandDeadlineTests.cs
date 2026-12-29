using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bim.Core;

// P1-21 `revit-command envelope.json process-pipe-name --all [--read-timeout-seconds n] --deadline-seconds n` through
// the real Release CLI, the overall deadline of the MCP all:true listing (P1-16) on the CLI --all paging run.
// Oracles:
//   1. A value that is not whole seconds from 1 to 86400, a missing value, the flag without --all and a repeated flag
//      are refused typed in the RevitCommandResponse shape (field args[i], exit 1) before any file or pipe I/O: the
//      envelope file does not exist, the pipe name may be bad and the stalled add-in pipe receives nothing. In range
//      (1, 86400, 0030) with --all, in any order, the run goes on to the envelope read (listing-shape refusal).
//   2. In process (RevitDeadlineTransport, injected clock and its one page seam connectThenRead; the P1-21..P1-31 fakes
//      reach it through the Legacy adapter): a page due after the deadline is answered query_all_deadline_exceeded
//      without being sent; a page whose time left is below the read timeout is read with the time left, and its
//      pipe_read_timeout is reported as the deadline; above it, the configured read timeout is used.
//   2g. P1-36: one page seam (static pin, no legacy seams). 2h. P1-37: ReadReplyLine's OnlyOnFaulted continuation
//      (static pin). 2i. P1-38: PipeTransportWithReadTimeout kept for its production callers (static scan), the CLI
//      passes no never-called transport, the Legacy adapter fails a named Check on an unmodelled cut connect, and
//      StripComments reads @$ verbatim and raw string literals (mutation self-test). P1-40: the caller scan reads the
//      tracked .cs files only (an untracked copy is ignored, control), the CLI pin parses the argument list (formatting
//      and named arguments, self-test), and MCP all:true passes no configured transport when cutReads is true.
//   3e. P1-37: ReadReplyLine's abandoned read on a real stalled pipe raises no unobserved fault. P1-39: a pipe-dispose
//      control (D2) proves the detector's StreamReader filter; a completed read records its result; E claims no collection.
//   P1-39: one strip helper (StripCode: comments, literals, interpolation holes as code) and brace-matched member bodies.
//   P1-43: Run ends with one summary line listing every FAIL name (::warning::, beyond the 10 error annotations a step
//      shows); the Windows D2/B measured runtime is declared once and a different one is a named annotation; MemberBody
//      reads its head at bracket depth 0 (a parameter list or attribute may hold ';', '=>', '{'); {x::} pinned as measured.
//   P1-44: StripCode, MemberBody and the RevitDeadlineTransport argument parser live once in DeadlineSourceScan.cs
//      (linked by tests/mcp); 2g's McpServer comment and 3a's construction are read inside RevitCallAll's own body; the
//      2i control location names a missing git apart from 'not gitignored' and resolves symbolic links.
//   P1-45: the whole cli-inputs step gets one FAIL summary line too (tests/cli/Program.cs, CliInputsSummary, pinned
//      statically here); the Windows runtime annotation is a ::warning:: written from VisibilitySelfTest, the first
//      thing RunSteps does, so the notice budget of the other gates cannot hide it; MemberBody(raw: true) counts
//      brackets on CodeMask (comments and literals blanked in place) and no stray ')' takes that depth below 0.
//   P1-47: the step summary print sits inside the last finally block; the cap's '; +N more' count is pinned; FailSummary
//      is CliInputsSummary.Line under its own title (shared escape and cap); MemberBody(raw: true) skips a signature with
//      any character in a comment or literal, and agrees with the stripped path on interpolated literals.
//   P1-48: the tests/mcp p122/p123 pins share DeadlineSourceScan.MemberLines; the Windows link-skip ::warning:: escapes
//      % CR LF with CliInputsSummary's Escape; the link pass is asserted once (P1-44 name, P1-46 record in its detail);
//      the step's warning budget: only tests/cli and tests/mirror-journal print ::warning:: (.cs/.ps1/.psm1 files
//      scanned), mirror-journal runs after cli-inputs, three console writes here, within GitHub's 10 per step.
//   P1-49: MemberBody(raw: true) reads a signature's masked characters from the mask marks (a comment's or literal's
//      spaces and newlines are not code); Retitled throws a named problem for a line without the 'cli-inputs step'
//      prefix, VisibilitySelfTest reds a changed CliInputsSummary prefix by name first, and FailSummary never throws.
//   P1-50: CliInputsSummary.Escape is internal and called directly (no reflection); a failing run's step summary is at
//      most warning 21 of the step (3 here, the P10-30 verbs and P10-32 modes counted from DeletedCwdPathTests.cs, then
//      the summary); each tests/mirror-journal ::warning:: site prints at most once per run (call chains read).
//   P1-51: RetitledPrefix and CliInputsSummary.Title are tied by the live P1-49 check (a changed-title mutant planted
//      once through it) and a stated check; FailSummary's fallback line is self-tested through a summary-line seam;
//      RetitleProblem quotes at most 80 characters; one raw MemberBody costs one MaskPass (MaskPasses).
//   P1-52: the failing-run step summary position is pinned per OS (4 Windows, 19 Linux/macOS); the call-chain reader
//      (SourceBlocks, ContextAt, CallRuns) lives in DeadlineSourceScan.cs with its limits stated; the reflection ban
//      reads only the units around SummaryEscape and CliInputsSummary; DeadlineWarningLines is the known write list.
//   P1-53: FailSummary's fallback escapes once (a '%' FAIL name stays %25); MaskPasses counts every mask pass (the
//      difference around one call is pinned); the cut is the named RetitleQuoteChars; LiveRetitleName is authoritative.
//   P1-54: the call-chain reader's own self-tests (DeadlineSourceScan.CallChainSelfTests) run here; the reflection ban's
//      member block is MemberBlockAt (property and accessor bodies) and follows a Type field or property naming
//      CliInputsSummary; WindowsSkipProblem rejects a conditional return in the guard; the Windows-only writes are read
//      whitespace-tolerant; the WindowsSummaryWarning comment says it is DeadlineWarningLines + 1.
//   P1-55: DeadlineSourceScan's hole reader keeps global:: as code (the stated fail-closed divergence from C#'s format
//      colon) and a raw format clause holding a quote leaves the hole unclosed (CS8076); its FormatClauseSelfTests run here.
//   P1-56: the RetitleQuoteChars cut backs off before a split %XX escape (QuoteCut); the fallback's line-ending guard is
//      one named helper beside SummaryEscape, pinned (FallbackEscapeProblems); StatedCommentProblems reads
//      RetitleProblem's whole member (MemberText); MaskPasses is per thread, pinned by a worker-thread self-test.
//   P1-59: QuoteCut is pinned to the named RetitleQuoteChars (QuoteCutProblems, a planted 80 reds) and its every-'%'
//      assumption is stated with a raw-line self-test; MemberText over a hole's stray bracket, FallbackLineEndings' NEL,
//      LS, PS and FF and FallbackEscapeProblems' whitespace-only tolerance are self-tested; details quoting an escaped
//      line show '%' as <pct> (AnnotationSafe).
//   P1-62: the P1-59 details pin reads the P1-53/P1-56 check calls (each detail one AnnotationSafe call); check names
//      write escapes as <pct> (NameProblems); QuoteCut's 80 is a whole number (HardCoded80); StatedCommentProblems
//      reads its comments through the shared CommentOver (CommentReaderProblems).
//   P1-63: the reflection alias walk is bounded (AliasWalk, a planted non-shrinking pass is named); a using alias of
//      System.Type (= Type, = global::System.Type, global using) types a followed field or property; brace and new-array
//      Type[] initialisers are a stated limit; reworded forms of the lifted alias limit are refused (StaleAliasReworded);
//      a broken chain and a using alias of another type are controls, not flagged.
//   P1-64: FormatClauseCaller's follow-ups (clause bounds by the innermost '(' and a line-end sentence end, '///' and
//      block comments read by the cannot-build and pointer checks, the statement position, the FormatColon locator) are
//      checks there and sub-checks of the tail entry, not entries (FormatClauseSelfTests 11, CallChainSelfTests 12).
//   P1-65: CheckCalls splits a ',' between generic type arguments or an interpolation alignment ({x,5}) correctly, and
//      any check( call it cannot split into three arguments is reported (CheckCallProblems), planted; WindowsPositionProblem
//      and the P1-58 'intentional' pin read through CommentOver, the one comment walk of this file (planted walks red);
//      the P1-59 and P1-62 checks with AnnotationSafe details are EscapedDetailChecks too.
//   P1-66: CheckCalls counts its call lines in one pass (one cursor, LinePassProblems, planted per-call recounts red);
//      FormatClauseCaller reads the 'intentional' comment through exactly one CommentOver call (a planted second call
//      reds); a hole ending a nested literal before its alignment ({"x".Length,5}) splits into three arguments, and a
//      nested literal holding a quote of its own was still reported (a stated limit then; lifted by P1-69, it splits).
//   P1-67: a using alias of a using alias of Type (using RT2 = RT;, either order, several links) is followed
//      (TypeUsingAliases); the alias walk's bound is the fixed AliasWalkPasses (8; a chain of 7 Type names settles, 8 are
//      named unsettled, fail closed); StaleAliasReworded's breadth and TypeUsingAlias's file-wide reading (namespace
//      scope ignored) are stated beside them, planted; the file header lists P1-63.
//   P1-68: FormatClauseCaller's follow-ups (the stray ')' clause walk bounded to its comment block, the quoted ':' in
//      the hole, the P1-58 statement in the comment block directly above FormatClauseSelfTests) are checks there and
//      sub-checks of the tail entry, not entries (FormatClauseSelfTests 11, CallChainSelfTests 12); no CommentOver call.
//   P1-69: AlignmentComma reads the argument before a ',' forward with the scanner's literal bounds (a CodeMask probe:
//      a nested literal holding an escaped or doubled quote, a raw nested literal, a char literal of a quote and
//      {"x",5} split into three arguments; the P1-66 nearest-quote limit is lifted); LinePassProblems' fixed cursor
//      shape (lineAt) is stated, a renamed cursor and tuple or prefix resets planted red; the 'intentional' CommentOver
//      count subtracts every static local function of FormatClauseCaller (OutsideLocalFunctions, planted).
//   P1-70: the numbers of the comment over AliasWalkPasses are the declared constant's (AliasBoundCommentProblems; a
//      planted AliasWalkPasses = 9 under the old comment reds); a using alias with a generic or tuple target is no
//      directive (stated limit kept, planted, not followed); the P1-67 bound check reads AliasWalkPasses once, from the
//      source (DeclaredAliasWalkPasses); the file header lists P1-64 and P1-70.
//   P1-71: the cannot-build clause's parentheses are matched per sentence (a sentence end closes every open group; an
//      unclosed '(' and a stray ')' pair up only inside one sentence, planted); the bare '//' or '*' block split,
//      directlyAbove's trailing-comment reading, FormatColon's verbatim and nested raw limit and the control wording
//      are FormatClauseCaller checks, sub-checks of the tail entry (FormatClauseSelfTests 11, CallChainSelfTests 12).
//   P1-72: the P1-66 header entry marks its nested-quote limit lifted by P1-69 (pinned, a restored old sentence reds);
//      AlignmentComma's comment names the call-site start (the position after the call's '(') and its cost is pinned
//      (CheckCalls on this file: 2 mask passes plus one CodeMask per ',' at a call's bracket depth 0); a non-static or
//      tuple-returning local function of FormatClauseCaller stays counted as its own code (fail closed, planted); a
//      lineAt write in a lambda or through a ref local alias is a reset (planted red); the file header lists P1-68.
//   P1-73: the P1-70 generic and tuple alias plants have followed controls (their target made System.Type, flagged);
//      the single bound read is SingleBoundReadProblems (the old passesDeclared.Success read planted red); the comment
//      over AliasWalkPasses reads each number in its phrase (ThreeHopAliases counted, a stray '1' planted red); this
//      header's P1-67 bound is pinned to the constant (HeaderBoundProblems); a consistent rewrite passes (control).
//   P1-74: FormatClauseCaller's follow-ups (directlyAbove's trailing-comment reading stated as intended, SentenceEnd's
//      'e.g. ' and 'P1-58. ' reading and FormatColon's literal limit stated with plants, the bare '//' and '*'
//      block-split controls) are checks there, sub-checks of the tail entry (FormatClauseSelfTests 11).
//   P1-75: the P1-72 AlignmentComma comment pin reads the call-site start and each 'Superseded by P1-69' note apart
//      (P175CallSiteStart, P175Superseded; planted copies without either fail); the CheckCalls cost pin's message names
//      its no-alignment-',' assumption (pinned then; historical: named as counted since P1-81); a write through a ref
//      local alias's own name is not read (planted, not flagged) and a 'ref lineAt' declared elsewhere is the one
//      reset; the header lists P1-71 in order (pinned).
//   P1-76: the P1-73 single-read, stray '1' and ThreeHopAliases miscount plants each check their expected problem text
//      (controls flagged for an unrelated reason fail); HeaderBoundProblems' continuation reading ('//' plus six
//      spaces) is stated, five spaces planted; ThreeHopNames reads ThreeHopAliases from the source text (planted).
//   P1-77: FormatColon's interpolated literals in the hole stay a stated limit ($"x:{y}" and $"{"a:"}" planted,
//      pinned as measured); SentenceEnd reads no abbreviation list ('i.e. ' and 'P1-74. ' end a sentence, planted,
//      fail closed); the P1-74 wordings of FormatClauseCaller are read from this file (OwnText) and its lines are
//      pinned at 120 columns; the directlyAbove comment names the P1-71 Alias55 trailing-comment plant.
//   P1-78: the P1-75 alias write plants insert into the LF text (p175Lf, pinned); P175Superseded reads the P1-65,
//      P1-66 and P1-69 parts in one ordered match (the P1-66 part moved first fails, planted); the CheckCalls cost pin
//      counts alignment ',' (P178Alignments: none here, a planted one adds one pass); the header lists P1-74 in order.
//   P1-79: the P1-73 and P1-76 lines (header entries, alias helpers, parts) are pinned at 120 columns (a planted
//      121-column line is flagged with its line, controls not); ThreeHopNames' one-line declaration reading is kept
//      (a declaration wrapped over two lines reads 0 names, fail closed, planted; historical:
//      the one-line declaration reading is superseded by P1-82); the P1-76 header order check reads P1-74 (moved
//      after P1-75, planted); the header lists P1-79 in order.
//   P1-80: each stated wording of FormatClauseCaller is read at its line in the comment block over its anchor
//      (WordingAbove; a wording moved to another line of that block is flagged, planted); FormatClauseSelfTests'
//      lines are wrapped at 120 columns, layout only (pinned, a planted 121-column line flagged); OwnText reads the
//      text the caller passes (self), with no root walk of its own (pinned, planted); the header lists P1-77 and P1-80
//      in order (pinned, the P1-77 entry moved after P1-78 planted).
//   P1-81: the P1-72 cost pin's message names the counted alignment ',' (the P1-75 message pin moved with it); the
//      P1-78 CR detail names p175AliasWrite and p175AliasBoth apart (P181CrDetail, a CR planted in either); a
//      duplicated 'P1-66: ' label passes the old two-regex Superseded reading and fails the ordered one (planted; the
//      P1-78 swap plant is refactor-only); P178Alignments' passes stay outside the measured window (stated, measured);
//      the header lists P1-81 after P1-78 (pinned, the P1-81 entry moved after P1-77 planted).
//   P1-82: the P1-70 helper lines are wrapped at 120 columns and the P1-79 width pin reads the alias helpers from the
//      P1-70 note and the ThreeHopAliases declaration, now wrapped as "..." + "..." (ThreeHopNames joins the literals;
//      the P1-79 wrap plant is a control, a name between literals reads 0, planted); a width region read to its next
//      blank line ends there (stated, control); P175MoveEntry returns the LF text when an anchor is missing (a CRLF
//      copy planted); the P1-75, P1-76, P1-78, P1-79 and P1-81 header order checks read P179HeaderOrder (one reader,
//      header only; P1-80's P180HeaderOrder kept); the header lists P1-82 after P1-81 (pinned, moved after P1-80).
//   P1-83: the P1-80 runs are red 48015669309 and green 48018380753; the 11 FormatClauseSelfTests labels are pinned
//      by the SHA-256 of their text before the P1-80 wrap (the wrap is layout only; a changed label planted); a
//      wording's Line counts from the top of its anchored block and is re-pinned when a line is added above (a top
//      insert planted, re-pinned control); the P1-80 reflow's one-word comment lines are rejoined (pinned, planted);
//      the P1-77, P1-80 and P1-83 header entries are pinned at 120 columns (a 121-column line planted); the header
//      lists P1-83 after P1-82 (pinned, moved after P1-80 planted).
//   P1-84: the P1-81 runs are red 48075742124 and green 48079746354; the P1-72 cost message's alignment count is
//      derived from selfAlignments (P184Today; the P1-78 {x,3} plant reads "1 today"; the hard-coded "none today"
//      restored is flagged, planted); P178Alignments' separate trimming is stated over it (CheckCalls' Text and Mask
//      spans are trimmed apart; measured, pinned, planted); the P1-75 entry's no-alignment wording is marked
//      historical (pinned, planted) and the P1-72 entry is left as is: its cost wording holds no such claim (pinned,
//      planted); the P1-72 line of the AlignmentComma comment names the alignment ',' as counted (pinned, planted);
//      the header lists P1-84 after P1-81 and P1-83 (pinned, the P1-84 entry moved after P1-80 planted).
//   P1-85: the P1-82 runs are red 48181885594 and green 48184850008; P180HeaderOrder, P180MoveEntry and
//      P179MoveEntry are folded: the P1-79, P1-80 and P1-83 parts read P179HeaderOrder and the class-level
//      P175MoveEntry, the one LF-returning move helper (the P1-83 part's call renamed; a CRLF copy with a missing
//      anchor planted for the P1-80 path); P179WidthProblems reads every '// ---- <id>: ' marker, the P1-82 and
//      P1-85 entries and parts and the AliasCycle and UnrelatedCycle declarations, now wrapped (a 121-column line
//      planted in the second P1-82 part and in each declaration); the P1-79 entry and the P1-76 comment over
//      ThreeHopNames mark the one-line reading superseded by P1-82, and the P1-79 width comment names the P1-70
//      note (pinned, planted); P1-82 also edited the P1-81 part's two order calls (its old reader was deleted; the
//      labels unchanged); the header lists P1-85 after P1-84 (pinned, moved after P1-80 planted).
//   P1-86: the P1-83 runs are red 48232318088 and green 48234870116; P180HeaderOrder stays folded into
//      P179HeaderOrder (P1-85; the P1-80 order plant still fails, unchanged); P183HeaderWidth and the header-entry
//      part of P179WidthProblems read one class-level header-entry width reader, HeaderEntryWidth (each calls it
//      once; a 121-column line planted in the P1-80 entry, and in the P1-79 entry, is flagged through it); the
//      P1-21..P1-69 entries (P1-39 the first) keep their 13 lines over 120 columns, layout unchanged, as a pinned
//      exception list (P186WideEntries; a 121-column line planted in the P1-64 entry fails it, 120 columns not);
//      the comment over P183LabelHash states its manual re-hash step and its 6ee21d54^ source (pinned, planted);
//      the header lists P1-86 after P1-85 (pinned, moved after P1-83 planted).
//   P1-87: the P1-84 runs are red 48318096280 and green 48327127863; the prose stating no alignment ',' in this
//      file's check( calls (the AlignmentComma comment's P184Counted, the P1-72 note and cost comment, the P1-75 and
//      P1-78 comments, the P1-78 pin label) is checked against selfAlignments == 0 (P187NoneToday; the P1-78 {x,3}
//      plant fails naming each, a dropped phrase is named); the P1-84 entry is held to 120 columns (a 121-column
//      line planted); P172HeaderEntry, P184EntryProblems and the P1-83 entry read one class-level reader,
//      HeaderEntryText, on the P1-86 HeaderEntryRows (old loops planted; the P1-86 part's own join over
//      HeaderEntryRows is left, overlap stated); the P1-84 trimming phrase sits on one line (P187TrimLines, a split
//      planted); the P1-84 comment over P178Alignments is reflowed (pinned, planted); the header lists P1-87 after
//      P1-86 (pinned, moved after P1-84 planted).
//   3. A stalled add-in pipe under --all --deadline-seconds 2 ends with query_all_deadline_exceeded in the listing shape
//      (pages 0, no elements) after about 2 s, also under --read-timeout-seconds 120, sent once; a read timeout below
//      the deadline stays pipe_read_timeout. A paging add-in that answers each page after 250 ms ends a 2 s deadline
//      run with query_all_deadline_exceeded before the listing is complete, without partial elements.
//   3a. P1-30: the pipe connect is bounded too: it waits min(RevitCommandService.ConnectTimeoutMs = 5 s, time left).
//      With no add-in listening a 1 s or 2 s deadline run ends query_all_deadline_exceeded (pinned bytes) within the
//      deadline + 1 s (the CLI bound adds the measured start-up of a refused run, as the clock starts before paging);
//      a 7 s deadline (time left at least 5 s) still ends pipe_connect_timeout after the full 5 s connect, byte-equal to
//      the run without a deadline, which keeps today's 5 s connect. In process (no process start-up) the real-pipe
//      RevitDeadlineTransport and MCP all:true (real pipe transport, 1 s QueryAllDeadline) end within 1 s + 1 s with
//      query_all_deadline_exceeded, having waited the deadline in the connect.
//   2b. A cut page's no_response / pipe_io_error pass through unchanged; time left equal to the read timeout is not cut.
//   2c. P1-31, the reply-at-deadline race of RevitDeadlineTransport (injected clock, fake page transports). The fakes
//      MODEL the pipe read's keep-at-timeout rule, mirroring RevitCommandService.Send (core/Bim.Core/RevitCommandsService.cs,
//      a line complete when the read timeout fires is still the reply); they do not test it; Send's own cancel-race
//      branch is pinned in 2d (P1-33). Given that model: a reply line that completes exactly when its read timeout fires
//      (the time left of a cut read, the configured timeout, or a cut connect's read) is kept: a final page there ends the listing succeeded, byte-equal to RevitServiceTransport
//      paging; a line due one tick after it is the read timeout, query_all_deadline_exceeded on a cut page (pinned
//      bytes) and pipe_read_timeout on an uncut one. A non-final page completing exactly at the deadline leaves no time
//      for the next page, which is refused query_all_deadline_exceeded without being sent.
//   2d. P1-33: RevitCommandService.Send's read seam (ReadReplyLine, gated reads, no timing race): a reply line that
//      completes after the timed wait gives up but before the read is cancelled is KEPT (the reply, verified by Run; an
//      --all cut page ends succeeded); none by the cancel is pipe_read_timeout / query_all_deadline_exceeded (pinned).
//   2f. P1-35: ReadReplyLine's late outcomes: a read faulting on or after the cancel raises no
//      TaskScheduler.UnobservedTaskException (the late fault is observed; a deliberately unobserved control fault is
//      seen by the same detector), and a line completed from inside a cancel registration callback is KEPT when it
//      completes before the read's own cancel callback (LIFO order pinned), otherwise pipe_read_timeout.
//   2e. P1-33: cutReads false never cuts: a last page replying after the deadline is kept (succeeded, byte-equal).
//   3d. P1-34: a page with at least 5 s left (connect not cut) on the default (real pipe) transports is read with
//      min(configured read timeout, time left after the connect): an add-in accepting 4 s into a 6 s deadline and never
//      replying ends query_all_deadline_exceeded within the deadline + 300 ms (seam clock and a real late listener).
//   4. Without the flag no deadline applies (the paging add-in lists all rows) and the stdout is byte-equal to a run
//      with a deadline long enough; the CLI still waits 3 s on a stalled pipe without the flag.
// Unit-tested only; no Revit.
internal static class RevitCommandDeadlineTests
{
    const string Uid = "60f91daf-3dd7-4283-a86d-24137b73f3da-0001fd0b";
    const string DeadlineUsage = "usage: revit-command envelope.json process-pipe-name --all [--read-timeout-seconds n] --deadline-seconds n";
    const string Usage = "usage: revit-command envelope.json process-pipe-name [--all] [--read-timeout-seconds n]";
    const string Flag = "--deadline-seconds";
    const string ReadFlag = "--read-timeout-seconds";
    const string Exceeded = "query_all_deadline_exceeded";

    static string Envelope(string command, JsonObject args) => new JsonObject
    {
        ["protocol_version"] = 1,
        ["operation_id"] = "op-p1-21",
        ["document"] = new JsonObject { ["path"] = @"C:\Projects\P1-21\Model.rvt", ["unique_id"] = Uid },
        ["command"] = command,
        ["args"] = args,
    }.ToJsonString();

    static JsonObject? Node(string text)
    {
        try { return JsonNode.Parse(text) as JsonObject; }
        catch (Exception) { return null; }
    }

    static string? Code(JsonObject? node) => node?["code"]?.GetValue<string>();
    static int? Pages(JsonObject? node) => node?["pages"]?.GetValue<int>();
    static int? ElementCount(JsonObject? node) => (node?["elements"] as JsonArray)?.Count;

    static string N(long value) => value.ToString(CultureInfo.InvariantCulture);

    static ProcessStartInfo Start(string dotnet, string cliDll, string[] arguments)
    {
        var start = new ProcessStartInfo(dotnet) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = new UTF8Encoding(false) };
        start.ArgumentList.Add(cliDll);
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        return start;
    }

    static (int Exit, string Out, long Ms) Cli(string dotnet, string cliDll, params string[] arguments)
    {
        var watch = Stopwatch.StartNew();
        using var process = Process.Start(Start(dotnet, cliDll, arguments)) ?? throw new InvalidOperationException("CLI process did not start: " + dotnet);
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(120000)) { process.Kill(true); return (-1, "<timed out>", watch.ElapsedMilliseconds); }
        process.WaitForExit();
        watch.Stop();
        var text = stdout.Result.TrimEnd('\r', '\n');
        var error = stderr.Result.ReplaceLineEndings(" ").Trim();
        return (process.ExitCode, error.Length > 0 ? text + " stderr " + error : text, watch.ElapsedMilliseconds);
    }

    // True when the request reached the stalled add-in (its requests-th line) and the CLI is still running `wait` later.
    static bool StillWaiting(string dotnet, string cliDll, StalledAddIn addIn, int requests, TimeSpan wait, params string[] arguments)
    {
        using var process = Process.Start(Start(dotnet, cliDll, arguments)) ?? throw new InvalidOperationException("CLI process did not start: " + dotnet);
        _ = process.StandardOutput.ReadToEndAsync();
        _ = process.StandardError.ReadToEndAsync();
        var reached = false;
        var watch = Stopwatch.StartNew();
        while (!process.HasExited && watch.Elapsed < TimeSpan.FromSeconds(60))
        {
            if (addIn.Received.Count >= requests) { reached = true; break; }
            Thread.Sleep(10);
        }
        var exited = !reached || process.WaitForExit((int)wait.TotalMilliseconds);
        if (!process.HasExited) process.Kill(true);
        process.WaitForExit();
        return reached && !exited;
    }

    static string WallUid(long id) => "60f91daf-3dd7-4283-a86d-24137b73f3da-" + id.ToString("x8", CultureInfo.InvariantCulture);

    // A fake add-in page reply: the model's walls paged with the real paging rule and cursors (as tests/mcp AllReply).
    static string PageReply(string wire, long[] model)
    {
        string command;
        using (var wireDocument = JsonDocument.Parse(wire)) command = wireDocument.RootElement.GetProperty("Command").GetRawText();
        var envelope = RevitCommandProtocol.Parse(command);
        var queryArgs = (ElementQueryArgs)envelope.Args;
        var (selected, truncated) = RevitElementQueryRules.Page(model, queryArgs.Limit, queryArgs.Cursor?.After);
        var rows = selected.Select(id => new ObservedQueryElement(id, WallUid(id), "Walls", "OST_Walls") { TypeName = "T" + N(id) }).ToArray();
        var readback = RevitElementQueryJson.Elements(envelope.Document.UniqueId, queryArgs, null, model.Length, truncated, rows, selected);
        return RevitCommandResponse.Success(new RevitCommandReceipt(envelope.OperationId, envelope.Command, envelope.Document.UniqueId, envelope.RequestSha256, false),
            Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), readback, Array.Empty<string>()).ToJson();
    }

    // P1-36: the former three page seams (the configured transport for an uncut page, cut(read) for a page whose read is
    // cut, connect(read, connectWait) for a page whose connect is cut) as one connectThenRead fake. Like those seams it
    // asks the read wait when the page's transport is made (these fakes move no clock in a connect): a connect wait under
    // the 5 s ConnectWait is the cut connect, a read under the configured timeout the cut read, else the configured one.
    // P1-38: a cut connect the fake does not model (no connect given) fails the named Check LegacyUnmodelled and the page
    // answers null (no_response) instead of throwing out of Run.
    static Func<TimeSpan, Func<TimeSpan>, Func<string, string, string?>> Legacy(Action<bool, string, string> check, TimeSpan readTimeout, Func<string, string, string?> transport,
        Func<TimeSpan, Func<string, string, string?>> cut, Func<TimeSpan, TimeSpan, Func<string, string, string?>>? connect = null) => (wait, readAfter) =>
    {
        var read = readAfter();
        if (wait < Bim.Cli.RevitDeadlineTransport.ConnectWait)
        {
            if (connect is not null) return connect(read, wait);
            check(false, LegacyUnmodelled, "connect wait " + N((long)wait.TotalMilliseconds) + " ms, read " + N((long)read.TotalMilliseconds) + " ms");
            return (_, _) => null;
        }
        return read < readTimeout ? cut(read) : transport;
    };

    // P1-43: the step's FAIL names are collected and listed on one summary line at the end, even when a step throws.
    public static void Run(string root, string work, string dotnet, string cliDll, Action<bool, string, string> check)
    {
        var failed = new List<string>();
        try { RunSteps(root, work, dotnet, cliDll, Collecting(check, failed)); }
        finally
        {
            string[] names;
            lock (failed) names = failed.ToArray();
            Console.WriteLine(FailSummary(names));
        }
    }

    static void RunSteps(string root, string work, string dotnet, string cliDll, Action<bool, string, string> check)
    {
        void Check(bool condition, string name, string detail = "") => check(condition, name, detail);
        _ = root;
        VisibilitySelfTest(root, check);
        var dir = Path.Combine(work, "p1-21");
        Directory.CreateDirectory(dir);
        var walls = Path.Combine(dir, "walls.json");
        var wallsText = Envelope("query.elements", new JsonObject { ["category"] = "wall", ["limit"] = 1 });
        File.WriteAllText(walls, wallsText);
        var missing = Path.Combine(dir, "missing-envelope.json");
        string Refusal(string code, int index, string detail, string usage) => RevitCommandResponse.Failure(code, "args[" + N(index) + "]", detail + "; " + usage).ToJson();
        (int Exit, string Out, long Ms) Rc(params string[] arguments) => Cli(dotnet, cliDll, ["revit-command", .. arguments]);
        var model = Enumerable.Range(0, 23).Select(i => 3000L + i * 7).ToArray();

        // ---- 0. In process: the option and the code ----
        Check(Bim.Cli.RevitDeadlineTransport.Code == Exceeded && Bim.Cli.RevitDeadlineTransport.Code == Bim.Mcp.McpServer.QueryAllDeadlineExceeded,
            "the CLI deadline code is query_all_deadline_exceeded, the MCP all:true code");
        Check(Bim.Cli.RevitCommandOptions.DeadlineInvalid == "deadline_invalid" && !RevitCommandCodes.ExecutorReserved.Contains(Bim.Cli.RevitCommandOptions.DeadlineInvalid),
            "a bad " + Flag + " is the client-side code deadline_invalid");
        var plainOptions = Bim.Cli.RevitCommandOptions.Parse(["revit-command", missing, "bim-agentic-os-2025-1", "--all"], out _);
        Check(plainOptions is { All: true, Deadline: null }, "RevitCommandOptions without " + Flag + " has no deadline");
        var deadlineOptions = Bim.Cli.RevitCommandOptions.Parse(["revit-command", missing, "bim-agentic-os-2025-1", Flag, "7", "--all", ReadFlag, "9"], out var deadlineRefusal);
        Check(deadlineOptions is { All: true } && deadlineRefusal is null && deadlineOptions.Deadline == TimeSpan.FromSeconds(7) && deadlineOptions.ReadTimeout == TimeSpan.FromSeconds(9),
            "RevitCommandOptions with " + Flag + " 7 --all " + ReadFlag + " 9 has a 7 s deadline and a 9 s read timeout, any order");

        // ---- 2. In process: RevitDeadlineTransport on an injected clock ----
        const string InProcessPipe = "bim-agentic-os-2025-2121";
        var clock = TimeSpan.Zero;
        var sent = 0;
        var cuts = new List<TimeSpan>();
        string? Paging(string pipe, string line) { sent++; clock += TimeSpan.FromMinutes(1); return PageReply(line, model); }
        Func<string, string, string?> Cut(TimeSpan left) { cuts.Add(left); return Paging; }
        var slow = new Bim.Cli.RevitDeadlineTransport(InProcessPipe, RevitCommandPolicy.None, Paging, TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(3), () => clock,
            connectThenRead: Legacy(check, TimeSpan.FromSeconds(30), Paging, Cut));
        var late = RevitElementQueryPaging.All(wallsText, slow);
        var lateJson = Node(late.ToJson());
        Check(!late.IsSuccess && Code(lateJson) == Exceeded && lateJson?["field"] is null && Pages(lateJson) == 3 && ElementCount(lateJson) == 0 && sent == 3 && cuts.Count == 0
            && lateJson?["detail"]?.GetValue<string>() == "the --all listing took longer than its 180000 ms deadline; read-only, the document is unchanged and the request may be resent, or page it with args.cursor",
            "past its deadline the next page is refused query_all_deadline_exceeded without being sent (no partial elements, read timeout below the time left: not cut)", late.ToJson() + " sent " + N(sent));
        clock = TimeSpan.Zero; sent = 0; cuts.Clear();
        Func<string, string, string?> uncutUsed = (_, _) => throw new InvalidOperationException("uncut transport used");
        var cutting = new Bim.Cli.RevitDeadlineTransport(InProcessPipe, RevitCommandPolicy.None, uncutUsed, TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(30), () => clock,
            connectThenRead: Legacy(check, TimeSpan.FromMinutes(30), uncutUsed, Cut));
        var cutListing = RevitElementQueryPaging.All(wallsText, cutting);
        Check(!cutListing.IsSuccess && Code(Node(cutListing.ToJson())) == Exceeded && sent == 6
            && cuts.SequenceEqual(new[] { 330, 270, 210, 150, 90, 30 }.Select(s => TimeSpan.FromSeconds(s))),
            "each page under a read timeout above the time left is read with the time left (330 s, 270 s, ... 30 s)", string.Join(",", cuts.Select(c => N((long)c.TotalSeconds))));
        clock = TimeSpan.Zero; sent = 0;
        var stalledCut = new Bim.Cli.RevitDeadlineTransport(InProcessPipe, RevitCommandPolicy.None, Paging, TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(2), () => clock,
            connectThenRead: Legacy(check, TimeSpan.FromMinutes(30), Paging, left => (_, _) => throw new RevitPipeReadTimeoutException(left)));
        var stalledCutJson = Node(RevitElementQueryPaging.All(wallsText, stalledCut).ToJson());
        Check(Code(stalledCutJson) == Exceeded && Pages(stalledCutJson) == 0 && ElementCount(stalledCutJson) == 0,
            "a cut page's pipe_read_timeout is reported as query_all_deadline_exceeded", stalledCutJson?.ToJsonString() ?? "");
        // A cut page's failure other than its read timeout passes through unchanged (not reported as the deadline).
        clock = TimeSpan.Zero; sent = 0; cuts.Clear();
        var closedCut = new Bim.Cli.RevitDeadlineTransport(InProcessPipe, RevitCommandPolicy.None, Paging, TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(2), () => clock,
            connectThenRead: Legacy(check, TimeSpan.FromMinutes(30), Paging, left => { cuts.Add(left); return (_, _) => null; }));
        var closedCutJson = Node(RevitElementQueryPaging.All(wallsText, closedCut).ToJson());
        Check(Code(closedCutJson) == RevitCommandCodes.NoResponse && Pages(closedCutJson) == 0 && ElementCount(closedCutJson) == 0 && cuts.Count == 1,
            "a cut page whose pipe closes without a reply stays no_response", closedCutJson?.ToJsonString() ?? "");
        var brokenCut = new Bim.Cli.RevitDeadlineTransport(InProcessPipe, RevitCommandPolicy.None, Paging, TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(2), () => clock,
            connectThenRead: Legacy(check, TimeSpan.FromMinutes(30), Paging, left => (_, _) => throw new IOException("broken pipe")));
        var brokenCutJson = Node(RevitElementQueryPaging.All(wallsText, brokenCut).ToJson());
        Check(Code(brokenCutJson) == RevitCommandCodes.PipeIoError && Pages(brokenCutJson) == 0 && ElementCount(brokenCutJson) == 0,
            "a cut page whose pipe fails with an IOException stays pipe_io_error", brokenCutJson?.ToJsonString() ?? "");
        // Time left equal to the read timeout (60 s / 60 s): no cut, the configured transport's pipe_read_timeout stays.
        clock = TimeSpan.Zero; sent = 0; cuts.Clear();
        Func<string, string, string?> sixtyTimeout = (_, _) => throw new RevitPipeReadTimeoutException(TimeSpan.FromSeconds(60));
        var equalLeft = new Bim.Cli.RevitDeadlineTransport(InProcessPipe, RevitCommandPolicy.None, sixtyTimeout,
            TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(60), () => clock, connectThenRead: Legacy(check, TimeSpan.FromSeconds(60), sixtyTimeout, Cut));
        var equalLeftJson = Node(RevitElementQueryPaging.All(wallsText, equalLeft).ToJson());
        Check(Code(equalLeftJson) == RevitCommandCodes.PipeReadTimeout && equalLeftJson?["detail"]?.GetValue<string>() is { } equalDetail && equalDetail.Contains("60000 ms", StringComparison.Ordinal)
            && Pages(equalLeftJson) == 0 && cuts.Count == 0,
            "time left equal to the read timeout is not cut: pipe_read_timeout, not query_all_deadline_exceeded", equalLeftJson?.ToJsonString() ?? "");
        clock = TimeSpan.Zero; sent = 0;
        var roomy = new Bim.Cli.RevitDeadlineTransport(InProcessPipe, RevitCommandPolicy.None, Paging, TimeSpan.FromSeconds(30), TimeSpan.FromHours(1), () => clock,
            connectThenRead: Legacy(check, TimeSpan.FromSeconds(30), Paging, Cut));
        var roomyListing = RevitElementQueryPaging.All(wallsText, roomy);
        var undeadlined = RevitElementQueryPaging.All(wallsText, new RevitServiceTransport(InProcessPipe, RevitCommandPolicy.None, Paging));
        Check(roomyListing.IsSuccess && roomyListing.Elements.Count == 23 && roomyListing.ToJson() == undeadlined.ToJson(),
            "within its deadline the listing is byte-equal to RevitServiceTransport paging");

        // ---- 2c. P1-31: the reply-at-deadline race ----
        ReplyAtDeadline(wallsText, model, check);

        // ---- 2d/2e. P1-33: the pipe read's cancel-race branch and cutReads false late replies ----
        CancelRace(root, wallsText, check);
        LateCancelOutcomes(wallsText, check);
        UncutLateReply(wallsText, model, check);

        // ---- 2g. P1-36: one page seam (connectThenRead), the legacy seams retired ----
        LegacySeamsRetired(root, check);

        // ---- 2h. P1-37: ReadReplyLine's OnlyOnFaulted continuation pinned statically ----
        ContinuationPinned(root, check);

        // ---- 2i. P1-38: no never-called CLI transport, PipeTransportWithReadTimeout callers, Legacy and StripComments ----
        ConfiguredTransportTidy(root, wallsText, model, check);

        // A .NET pipe on Unix is a Unix domain socket under Path.GetTempPath(), whose path must fit 108 characters;
        // verify.ps1 points TMPDIR at a long evidence directory, so this section (and the CLI it starts) uses /tmp/.
        var tmpDir = Environment.GetEnvironmentVariable("TMPDIR");
        if (!OperatingSystem.IsWindows()) Environment.SetEnvironmentVariable("TMPDIR", "/tmp/");
        try
        {
            var pipe = "bim-agentic-os-2025-" + N(Random.Shared.Next(100000000, 999999999));
            using var addIn = new StalledAddIn(pipe);

            // ---- 1. Typed refusals before any I/O ----
            foreach (var (label, value) in new[] { ("zero", "0"), ("negative", "-1"), ("over 24 h", "86401"), ("fractional", "1.5"), ("signed", "+5"), ("padded", " 5"),
                ("empty", ""), ("not a number", "abc"), ("overflowing", "99999999999999999999") })
            {
                var bad = Rc(missing, pipe, "--all", Flag, value);
                Check(bad.Exit == 1 && bad.Out == Refusal(Bim.Cli.RevitCommandOptions.DeadlineInvalid, 5, Flag + " takes whole seconds from 1 to 86400, got " + value, DeadlineUsage),
                    "revit-command --all " + Flag + " " + label + " is deadline_invalid at args[5] before any I/O", "exit " + bad.Exit + " " + bad.Out);
            }
            var noValue = Rc(missing, pipe, "--all", Flag);
            Check(noValue.Exit == 1 && noValue.Out == Refusal(Bim.Cli.RevitCommandOptions.DeadlineInvalid, 4, Flag + " needs a value", DeadlineUsage), "revit-command --all " + Flag + " without a value is deadline_invalid at the flag", noValue.Out);
            var noAll = Rc(missing, pipe, Flag, "5");
            Check(noAll.Exit == 1 && noAll.Out == Refusal(Bim.Cli.RevitCommandOptions.DeadlineInvalid, 3, Flag + " needs --all", DeadlineUsage), "revit-command " + Flag + " without --all is deadline_invalid at the flag", noAll.Out);
            var noAllTimed = Rc(missing, pipe, ReadFlag, "5", Flag, "5");
            Check(noAllTimed.Exit == 1 && noAllTimed.Out == Refusal(Bim.Cli.RevitCommandOptions.DeadlineInvalid, 5, Flag + " needs --all", DeadlineUsage), "revit-command " + ReadFlag + " 5 " + Flag + " 5 without --all is deadline_invalid at the flag", noAllTimed.Out);
            var badPipe = Rc(missing, "not-a-process-pipe", "--all", Flag, "0");
            Check(badPipe.Exit == 1 && badPipe.Out == Refusal(Bim.Cli.RevitCommandOptions.DeadlineInvalid, 5, Flag + " takes whole seconds from 1 to 86400, got 0", DeadlineUsage), "the deadline is checked before the pipe name", badPipe.Out);
            var repeated = Rc(missing, pipe, "--all", Flag, "5", Flag, "6");
            Check(repeated.Exit == 1 && repeated.Out == Refusal(RevitCommandCodes.ExplicitProcessPipeRequired, 6, "repeated option " + Flag, Usage), "a repeated " + Flag + " is refused at the repeat", repeated.Out);
            var badRead = Rc(missing, pipe, "--all", Flag, "5", ReadFlag, "0");
            Check(badRead.Exit == 1 && badRead.Out == Refusal(RevitCommandCodes.ReadTimeoutInvalid, 7, ReadFlag + " takes whole seconds from 1 to 86400, got 0", Usage), "a bad " + ReadFlag + " next to " + Flag + " keeps its P1-20 refusal bytes", badRead.Out);
            foreach (var order in new[] { new[] { "--all", Flag, "1" }, new[] { Flag, "86400", "--all" }, new[] { ReadFlag, "3", Flag, "0030", "--all" } })
            {
                var accepted = Rc([missing, pipe, .. order]);
                var listing = Node(accepted.Out);
                Check(accepted.Exit == 1 && Code(listing) == RevitCommandCodes.EnvelopeInvalid && Pages(listing) == 0,
                    "revit-command " + string.Join(" ", order) + " is accepted (listing-shape envelope refusal)", accepted.Out);
            }
            Check(addIn.Received.Count == 0, "no refusal or envelope failure reached the add-in pipe", N(addIn.Received.Count));

            // ---- 3. A stalled add-in pipe ends at the overall deadline ----
            var wire = RevitCommandProtocol.WireLine(RevitCommandProtocol.Parse(wallsText));
            var stalled = Rc(walls, pipe, "--all", Flag, "2");
            var stalledJson = Node(stalled.Out);
            Check(stalled.Exit == 1 && stalledJson?["status"]?.GetValue<string>() == "failed" && Code(stalledJson) == Exceeded && Pages(stalledJson) == 0 && ElementCount(stalledJson) == 0
                && stalledJson?["detail"]?.GetValue<string>() is { } stalledDetail && stalledDetail.StartsWith("the --all listing took longer than its 2000 ms deadline", StringComparison.Ordinal),
                "revit-command --all " + Flag + " 2 on a stalled pipe is query_all_deadline_exceeded in the listing shape", "exit " + stalled.Exit + " " + stalled.Out);
            Check(stalled.Ms >= 2000 && stalled.Ms < 30000 && addIn.WaitForRequests(1) && addIn.Received.Count == 1 && addIn.Received[0] == wire,
                "the stalled page is sent once with the exact wire line and the run ends within the bound (about 2 s, not 1800 s)", N(stalled.Ms) + " ms");
            var stalledLong = Rc(walls, pipe, ReadFlag, "120", "--all", Flag, "2");
            Check(stalledLong.Exit == 1 && Code(Node(stalledLong.Out)) == Exceeded && stalledLong.Ms >= 2000 && stalledLong.Ms < 30000 && addIn.WaitForRequests(2) && addIn.Received.Count == 2,
                "a 2 s deadline under a 120 s read timeout cuts the stalled page to the time left", stalledLong.Out + " in " + N(stalledLong.Ms) + " ms");
            var readFirst = Rc(walls, pipe, "--all", ReadFlag, "1", Flag, "20");
            var readFirstJson = Node(readFirst.Out);
            Check(readFirst.Exit == 1 && Code(readFirstJson) == RevitCommandCodes.PipeReadTimeout && readFirstJson?["detail"]?.GetValue<string>() is { } readDetail && readDetail.Contains("1000 ms", StringComparison.Ordinal)
                && readFirst.Ms >= 1000 && readFirst.Ms < 20000 && addIn.WaitForRequests(3) && addIn.Received.Count == 3,
                "a 1 s read timeout below a 20 s deadline stays pipe_read_timeout", readFirst.Out + " in " + N(readFirst.Ms) + " ms");

            // ---- 3a. P1-30: the deadline also bounds the pipe connect (connect wait min(5 s, time left)) ----
            AbsentPipeConnect(root, walls, wallsText, Rc, Check);

            // ---- 3b. A slow paging add-in: the whole run is bounded, not each page ----
            addIn.Reply = line => PageReply(line, model);
            addIn.Delay = TimeSpan.FromMilliseconds(250);
            var before = addIn.Received.Count;
            var slowRun = Rc(walls, pipe, "--all", Flag, "2");
            var slowJson = Node(slowRun.Out);
            var slowSent = addIn.Received.Count - before;
            Check(slowRun.Exit == 1 && Code(slowJson) == Exceeded && ElementCount(slowJson) == 0 && Pages(slowJson) is { } slowPages && slowPages < 23
                && slowSent >= 1 && slowSent < 23 && slowRun.Ms < 30000,
                "a 250 ms-per-page add-in (23 pages, about 6 s) under a 2 s deadline ends query_all_deadline_exceeded before the 23-page listing completes, no partial elements", slowRun.Out + " sent " + N(slowSent) + " in " + N(slowRun.Ms) + " ms");

            // ---- 3c. P1-32: the read of a page whose connect was cut is measured after the connect ----
            ReadAfterConnect(wallsText, Check);

            // ---- 3d. P1-34: the read of a page whose connect was not cut is measured after the connect too ----
            UncutConnectRead(wallsText, model, Check);

            // ---- 3e. P1-37: ReadReplyLine's abandoned read on a real pipe raises no unobserved fault ----
            LateCancelRealPipe(wallsText, check);

            // ---- 4. Absent flag: no deadline, today's bytes ----
            addIn.Delay = TimeSpan.FromMilliseconds(100);
            var plainAll = Rc(walls, pipe, "--all");
            var plainJson = Node(plainAll.Out);
            var roomyAll = Rc(walls, pipe, "--all", Flag, "600");
            Check(plainAll.Exit == 0 && plainJson?["status"]?.GetValue<string>() == "succeeded" && ElementCount(plainJson) == 23 && Pages(plainJson) == 23 && plainAll.Ms >= 2300,
                "without " + Flag + " a 23-page listing taking over 2 s completes (no deadline)", plainAll.Out.Length > 300 ? plainAll.Out[..300] : plainAll.Out);
            Check(roomyAll.Exit == 0 && roomyAll.Out == plainAll.Out, "within a 600 s deadline the --all stdout is byte-equal to the run without " + Flag);
            addIn.Reply = null;
            addIn.Delay = TimeSpan.Zero;
            var waitBefore = addIn.Received.Count;
            Check(StillWaiting(dotnet, cliDll, addIn, waitBefore + 1, TimeSpan.FromSeconds(3), "revit-command", walls, pipe, "--all"), "without " + Flag + " the --all CLI still waits 3 s on a stalled pipe (1800 s read timeout, no deadline)");
        }
        finally
        {
            if (!OperatingSystem.IsWindows()) Environment.SetEnvironmentVariable("TMPDIR", tmpDir);
        }
    }

    const string RaceExceeded = """{"status":"failed","code":"query_all_deadline_exceeded","field":null,"detail":"the --all listing took longer than its 120000 ms deadline; read-only, the document is unchanged and the request may be resent, or page it with args.cursor","pages":0,"matched":null,"returned":0,"elements":[]}""";

    // P1-31 (section 2c): each page goes through a transport given the wait of its pipe read (the time left of a cut
    // read, the configured read timeout, or the read of a cut connect), whose reply line completes `duration` after the
    // send on the injected clock. The fake MODELS RevitCommandService.Send's keep-at-timeout rule (a line complete when
    // the read timeout fires is still the reply) rather than exercising it, so Send's cancel-race branch is not covered
    // here: a line due at or before the wait is returned with the clock at its completion; a line due after it is not:
    // the clock stops at the wait and the read times out (RevitPipeReadTimeoutException naming that wait).
    static string RaceExceededAt(long deadlineMs, int pages) => RaceExceeded.Replace("its 120000 ms deadline", "its " + N(deadlineMs) + " ms deadline", StringComparison.Ordinal)
        .Replace("\"pages\":0,", "\"pages\":" + N(pages) + ",", StringComparison.Ordinal);
    const string RaceReadDetail = "no reply within 30000 ms; read-only command, the document is unchanged and the request may be resent (the add-in serves one request at a time, so a resend while it is still busy may get pipe_connect_timeout: retry later)";

    static void ReplyAtDeadline(string wallsText, long[] model, Action<bool, string, string> check)
    {
        const string RacePipe = "bim-agentic-os-2025-3131";
        var single = new[] { 3100L };
        var tick = TimeSpan.FromTicks(1);
        var clock = TimeSpan.Zero;
        var sent = 0;
        var waits = new List<string>();
        string Label(TimeSpan t) => t.Ticks % TimeSpan.TicksPerMillisecond == 0 ? N((long)t.TotalMilliseconds) + " ms" : N(t.Ticks) + " ticks";
        Func<string, string, string?> Read(string kind, TimeSpan wait, TimeSpan duration, long[] rows)
        {
            waits.Add(kind + " " + Label(wait));
            return (_, line) =>
            {
                sent++;
                if (duration > wait) { clock += wait; throw new RevitPipeReadTimeoutException(wait); }
                clock += duration;
                return PageReply(line, rows);
            };
        }
        (string Json, JsonObject? Node) Listing(TimeSpan readTimeout, TimeSpan deadline, TimeSpan duration, long[] rows)
        {
            clock = TimeSpan.Zero; sent = 0; waits.Clear();
            Func<string, string, string?> configured = (pipe, line) => Read("transport", readTimeout, duration, rows)(pipe, line);
            var transport = new Bim.Cli.RevitDeadlineTransport(RacePipe, RevitCommandPolicy.None, configured, readTimeout, deadline, () => clock,
                connectThenRead: Legacy(check, readTimeout, configured, left => Read("cut", left, duration, rows),
                    (read, connect) => Read("connect " + Label(connect) + " read", read, duration, rows)));
            var json = RevitElementQueryPaging.All(wallsText, transport).ToJson();
            return (json, Node(json));
        }
        string Calls() => " sent " + N(sent) + " clock " + Label(clock) + " waits " + string.Join(",", waits);
        var singleExpected = RevitElementQueryPaging.All(wallsText, new RevitServiceTransport(RacePipe, RevitCommandPolicy.None, (_, line) => PageReply(line, single))).ToJson();
        var allExpected = RevitElementQueryPaging.All(wallsText, new RevitServiceTransport(RacePipe, RevitCommandPolicy.None, (_, line) => PageReply(line, model))).ToJson();
        var twoMinutes = TimeSpan.FromMinutes(2);
        var halfHour = TimeSpan.FromMinutes(30);

        // A cut read (30 min read timeout, 2 min deadline): the line completes exactly at the deadline, or one tick after.
        var atDeadline = Listing(halfHour, twoMinutes, twoMinutes, single);
        check(atDeadline.Json == singleExpected && atDeadline.Node?["status"]?.GetValue<string>() == "succeeded" && ElementCount(atDeadline.Node) == 1
            && sent == 1 && clock == twoMinutes && waits.SequenceEqual(new[] { "cut 120000 ms" }),
            "P1-31 race: a cut page whose reply line completes exactly when the deadline fires keeps the line (succeeded, byte-equal to RevitServiceTransport paging)",
            atDeadline.Json + Calls());
        var afterDeadline = Listing(halfHour, twoMinutes, twoMinutes + tick, single);
        check(afterDeadline.Json == RaceExceeded && sent == 1 && clock == twoMinutes && waits.SequenceEqual(new[] { "cut 120000 ms" }),
            "P1-31 race: a cut page whose reply line completes one tick after the deadline is query_all_deadline_exceeded (pinned bytes, no partial elements)",
            afterDeadline.Json + Calls());

        // An uncut read (30 s read timeout, 1 h deadline): the line completes exactly when the read timeout fires, or one tick after.
        var thirty = TimeSpan.FromSeconds(30);
        var atRead = Listing(thirty, TimeSpan.FromHours(1), thirty, single);
        check(atRead.Json == singleExpected && sent == 1 && clock == thirty && waits.SequenceEqual(new[] { "transport 30000 ms" }),
            "P1-31 race: an uncut page whose reply line completes exactly when the read timeout fires keeps the line (succeeded)", atRead.Json + Calls());
        var afterRead = Listing(thirty, TimeSpan.FromHours(1), thirty + tick, single);
        check(Code(afterRead.Node) == RevitCommandCodes.PipeReadTimeout && afterRead.Node?["detail"]?.GetValue<string>() == RaceReadDetail
            && Pages(afterRead.Node) == 0 && ElementCount(afterRead.Node) == 0 && sent == 1 && clock == thirty,
            "P1-31 race: an uncut page whose reply line completes one tick after the read timeout is pipe_read_timeout (not the deadline)", afterRead.Json + Calls());

        // A cut connect (3 s left, under the 5 s connect wait): its read of the time left, at and one tick after the deadline.
        var three = TimeSpan.FromSeconds(3);
        var atConnect = Listing(halfHour, three, three, single);
        check(atConnect.Json == singleExpected && sent == 1 && clock == three && waits.SequenceEqual(new[] { "connect 3000 ms read 3000 ms" }),
            "P1-31 race: a cut-connect page whose reply line completes exactly at the deadline keeps the line (succeeded)", atConnect.Json + Calls());
        var afterConnect = Listing(halfHour, three, three + tick, single);
        check(afterConnect.Json == RaceExceededAt(3000, 0) && sent == 1 && clock == three,
            "P1-31 race: a cut-connect page whose reply line completes one tick after the deadline is query_all_deadline_exceeded", afterConnect.Json + Calls());

        // 23 pages of 1 min each under a 30 min read timeout, every page cut to the time left.
        var minute = TimeSpan.FromMinutes(1);
        var cutsDown = Enumerable.Range(1, 23).Reverse().Select(m => "cut " + N(m * 60000L) + " ms");
        var lastAt = Listing(halfHour, TimeSpan.FromMinutes(23), minute, model);
        check(lastAt.Json == allExpected && ElementCount(lastAt.Node) == 23 && sent == 23 && clock == TimeSpan.FromMinutes(23) && waits.SequenceEqual(cutsDown),
            "P1-31 race: a 23-page listing whose last reply line completes exactly at the 23 min deadline is succeeded with all 23 elements (byte-equal)",
            (lastAt.Json.Length > 300 ? lastAt.Json[..300] : lastAt.Json) + Calls());
        var lastAfter = Listing(halfHour, TimeSpan.FromMinutes(23) - tick, minute, model);
        check(lastAfter.Json == RaceExceededAt(23 * 60000L - 1, 22) /* 23 min - 1 tick truncates to 1379999 ms */ && sent == 23 && clock == TimeSpan.FromMinutes(23) - tick
            && waits.Count == 23 && waits[22] == "cut " + Label(minute - tick),
            "P1-31 race: a last reply line completing one tick after the deadline is query_all_deadline_exceeded after 22 pages, no partial elements", lastAfter.Json + Calls());
        var earlyAt = Listing(halfHour, TimeSpan.FromMinutes(22), minute, model);
        check(Code(earlyAt.Node) == Exceeded && Pages(earlyAt.Node) == 22 && ElementCount(earlyAt.Node) == 0 && sent == 22 && clock == TimeSpan.FromMinutes(22)
            && waits.SequenceEqual(cutsDown.Skip(1)),
            "P1-31 race: a non-final reply line completing exactly at the deadline is kept, and the next page (no time left) is refused without being sent",
            earlyAt.Json + Calls());
    }

    // ---- 2d. P1-33: the pipe read's cancel-race branch (RevitCommandService.ReadReplyLine, the read seam of Send) ----
    // A gated read: its line completes only when the test says so; like a real pipe read it ends cancelled when its token
    // is cancelled first (or faults, or ignores the cancel). No timing race: the timed wait is 50 ms on a task that cannot
    // complete during it, and the "after the wait gave up, before the cancel" point is the seam's afterWaitGivesUp hook.
    sealed class GatedRead
    {
        public readonly TaskCompletionSource<string?> Line = new(TaskCreationOptions.RunContinuationsAsynchronously);
        readonly List<string> events = new();
        public bool HonoursCancel = true;
        public Exception? FaultOnCancel;
        public Task<string?> Start(CancellationToken token)
        {
            Event("read");
            token.Register(() =>
            {
                Event("cancel");
                if (FaultOnCancel is { } fault) Line.TrySetException(fault);
                else if (HonoursCancel) Line.TrySetCanceled(token);
            });
            return Line.Task;
        }
        public void Event(string name) { lock (events) events.Add(name); }
        public string Events { get { lock (events) return string.Join(",", events); } }
    }

    static void CancelRace(string root, string wallsText, Action<bool, string, string> check)
    {
        const string RacePipe = "bim-agentic-os-2025-3333";
        var wait = TimeSpan.FromMilliseconds(50);
        static Exception? Thrown(Action call) { try { call(); return null; } catch (Exception error) { return error; } }
        var single = new[] { 3100L };

        // Kept: a line that completes after the timed wait gave up but before the read is cancelled is this request's reply.
        var kept = new GatedRead();
        string? keptLine = null;
        var keptError = Thrown(() => keptLine = RevitCommandService.ReadReplyLine(kept.Start, wait, () => { kept.Event("gave up"); kept.Line.TrySetResult("late-line"); }));
        check(keptError is null && keptLine == "late-line" && kept.Events == "read,gave up,cancel",
            "P1-33 cancel race: a reply line completing after the timed wait gives up but before the read is cancelled is kept (returned as the reply)",
            (keptError?.GetType().Name ?? "no error") + " line " + (keptLine ?? "null") + " events " + kept.Events);

        // Not completed by the cancel: the read ends cancelled and the wait is the read timeout naming that wait.
        var cancelled = new GatedRead();
        var cancelledError = Thrown(() => RevitCommandService.ReadReplyLine(cancelled.Start, wait, () => cancelled.Event("gave up")));
        check(cancelledError is RevitPipeReadTimeoutException { Timeout: var t } && t == wait && cancelled.Line.Task.IsCanceled && cancelled.Events == "read,gave up,cancel",
            "P1-33 cancel race: with no line by the cancel the read is cancelled and RevitPipeReadTimeoutException names the 50 ms wait",
            (cancelledError?.GetType().Name ?? "no error") + " events " + cancelled.Events);

        // A line that completes only after the cancel (a read that ignores it) is dropped: still the read timeout.
        var ignoring = new GatedRead { HonoursCancel = false };
        var ignoringError = Thrown(() => RevitCommandService.ReadReplyLine(ignoring.Start, wait, () => ignoring.Event("gave up")));
        ignoring.Line.TrySetResult("too-late-line");
        check(ignoringError is RevitPipeReadTimeoutException && ignoring.Events == "read,gave up,cancel",
            "P1-33 cancel race: a line completing only after the cancel is dropped (RevitPipeReadTimeoutException)", (ignoringError?.GetType().Name ?? "no error") + " events " + ignoring.Events);

        // A read that ends cancelled within the wait (not by the seam's token) is taken as not done: hook, cancel, read timeout.
        var precancelled = new GatedRead();
        precancelled.Line.TrySetCanceled();
        var precancelledError = Thrown(() => RevitCommandService.ReadReplyLine(precancelled.Start, wait, () => precancelled.Event("gave up")));
        check(precancelledError is RevitPipeReadTimeoutException { Timeout: var pt } && pt == wait && precancelled.Events == "read,gave up,cancel",
            "P1-33 cancel race: a read already cancelled (not by the seam) is not done: RevitPipeReadTimeoutException names the 50 ms wait",
            (precancelledError?.GetType().Name ?? "no error") + " events " + precancelled.Events);

        // A read that faults on the cancel (a closed pipe) is still the read timeout; the late fault is dropped.
        var faulting = new GatedRead { FaultOnCancel = new IOException("late fault") };
        var faultingError = Thrown(() => RevitCommandService.ReadReplyLine(faulting.Start, wait, () => faulting.Event("gave up")));
        check(faultingError is RevitPipeReadTimeoutException && faulting.Line.Task.IsFaulted,
            "P1-33 cancel race: a read faulting on the cancel is still RevitPipeReadTimeoutException, not the late IOException", faultingError?.GetType().Name ?? "no error");

        // Within the wait: the line is returned and the hook never runs; a read fault within it passes through as is.
        var prompt = new GatedRead();
        prompt.Line.TrySetResult("prompt-line");
        var promptLine = RevitCommandService.ReadReplyLine(prompt.Start, wait, () => prompt.Event("gave up"));
        var closed = new GatedRead();
        closed.Line.TrySetResult(null);
        var closedLine = RevitCommandService.ReadReplyLine(closed.Start, wait, () => closed.Event("gave up"));
        var broken = new GatedRead();
        broken.Line.TrySetException(new IOException("broken"));
        var brokenError = Thrown(() => RevitCommandService.ReadReplyLine(broken.Start, wait, () => broken.Event("gave up")));
        check(promptLine == "prompt-line" && prompt.Events == "read" && closedLine is null && closed.Events == "read"
            && brokenError is IOException { Message: "broken" } and not RevitPipeReadTimeoutException && broken.Events == "read",
            "P1-33 seam: a line (or end of pipe, null) within the wait is returned without the hook; a read fault within it passes through",
            "prompt " + prompt.Events + " closed " + closed.Events + " broken " + (brokenError?.GetType().Name ?? "none") + " " + broken.Events);
        check(Thrown(() => RevitCommandService.ReadReplyLine(new GatedRead().Start, TimeSpan.Zero)) is ArgumentOutOfRangeException
            && Thrown(() => RevitCommandService.ReadReplyLine(new GatedRead().Start, RevitCommandService.MaxReadTimeout + TimeSpan.FromTicks(1))) is ArgumentOutOfRangeException
            && Thrown(() => RevitCommandService.ReadReplyLine(null!, wait)) is ArgumentNullException,
            "P1-33 seam: ReadReplyLine refuses a zero or over-24 h read timeout and a null read", "");

        // Through RevitCommandService.Run: the kept line is verified and returned byte-equal to a prompt reply; the
        // cancelled one is pipe_read_timeout with the read-only detail naming 50 ms.
        var expected = RevitCommandService.Run(RacePipe, wallsText, RevitCommandPolicy.None, (_, line) => PageReply(line, single)).Line;
        var runKept = RevitCommandService.Run(RacePipe, wallsText, RevitCommandPolicy.None, (_, line) =>
        {
            var gate = new GatedRead();
            return RevitCommandService.ReadReplyLine(gate.Start, wait, () => gate.Line.TrySetResult(PageReply(line, single)));
        });
        check(!runKept.IsError && runKept.Forwarded && runKept.Line == expected,
            "P1-33 cancel race through RevitCommandService.Run: the kept late line is the verified reply, byte-equal to a prompt one", runKept.Line);
        var runTimeout = RevitCommandService.Run(RacePipe, wallsText, RevitCommandPolicy.None, (_, _) => RevitCommandService.ReadReplyLine(new GatedRead().Start, wait));
        const string RunTimeout = """{"status":"failed","code":"pipe_read_timeout","field":"pipe_name","detail":"no reply within 50 ms; read-only command, the document is unchanged and the request may be resent (the add-in serves one request at a time, so a resend while it is still busy may get pipe_connect_timeout: retry later)","created":[],"modified":[],"deleted":[],"readback":null,"receipt":null,"warnings":[]}""";
        check(runTimeout.IsError && runTimeout.Forwarded && runTimeout.Line == RunTimeout,
            "P1-33 cancel race through RevitCommandService.Run: no line by the cancel is pipe_read_timeout (pinned bytes)", runTimeout.Line);

        // Through the --all deadline (50 ms deadline, 30 min read timeout, frozen clock: the page's connect and read are
        // cut to 50 ms): the kept late line ends the listing succeeded; without it the page is query_all_deadline_exceeded.
        var clock = TimeSpan.Zero;
        var singleExpected = RevitElementQueryPaging.All(wallsText, new RevitServiceTransport(RacePipe, RevitCommandPolicy.None, (_, line) => PageReply(line, single))).ToJson();
        string Deadlined(bool lineBeforeCancel)
        {
            var reads = new List<string>();
            var transport = new Bim.Cli.RevitDeadlineTransport(RacePipe, RevitCommandPolicy.None, (_, _) => throw new InvalidOperationException("uncut transport used"),
                TimeSpan.FromMinutes(30), wait, () => clock,
                connectThenRead: (left, readAfter) => (_, line) =>
                {
                    var read = readAfter();
                    reads.Add(((long)left.TotalMilliseconds).ToString(CultureInfo.InvariantCulture) + "/" + ((long)read.TotalMilliseconds).ToString(CultureInfo.InvariantCulture));
                    var gate = new GatedRead();
                    return RevitCommandService.ReadReplyLine(gate.Start, read, () => { if (lineBeforeCancel) gate.Line.TrySetResult(PageReply(line, single)); });
                });
            return RevitElementQueryPaging.All(wallsText, transport).ToJson() + "|" + string.Join(",", reads);
        }
        var deadlineKept = Deadlined(true);
        check(deadlineKept == singleExpected + "|50/50", "P1-33 cancel race under the --all deadline: the late line kept at the cut read ends the listing succeeded (byte-equal)", deadlineKept);
        var deadlineLost = Deadlined(false);
        check(deadlineLost == RaceExceededAt(50, 0) + "|50/50", "P1-33 cancel race under the --all deadline: no line by the cancel is query_all_deadline_exceeded (pinned bytes)", deadlineLost);

        // Static: the real pipe read (SendMeasured) goes through ReadReplyLine with no hook, its only timed wait.
        var source = File.ReadAllText(Path.Combine(root, "core", "Bim.Core", "RevitCommandsService.cs")).ReplaceLineEndings("\n");
        var sendStart = source.IndexOf("static string? SendMeasured(", StringComparison.Ordinal);
        var span = SendMeasuredSpan(source);
        var sendBody = span?.Body ?? "";
        var sendProblems = SendMeasuredProblems(source);
        check(sendProblems.Length == 0,
            "P1-33 static: RevitCommandService.SendMeasured reads the reply line only through ReadReplyLine, without the test hook",
            string.Join("; ", sendProblems) + " | " + (sendBody.Length > 400 ? sendBody[^400..] : sendBody));
        var coreUses = Directory.GetFiles(Path.Combine(root, "core"), "*.cs", SearchOption.AllDirectories)
            .SelectMany(file => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(file).ReplaceLineEndings("\n"), @"ReadReplyLine\(")
                .Select(hit => Path.GetRelativePath(root, file).Replace('\\', '/') + "@" + N(hit.Index))).ToArray();
        var definition = source.IndexOf("internal static string? ReadReplyLine(", StringComparison.Ordinal);
        var inSend = sendStart < 0 ? -1 : source.IndexOf("ReadReplyLine(", sendStart, StringComparison.Ordinal);
        check(coreUses.Length == 2 && definition >= 0 && inSend > sendStart && span is { } sendSpan && LineOf(source, inSend) <= sendSpan.LastLine
            && coreUses.All(use => use.StartsWith("core/Bim.Core/RevitCommandsService.cs@", StringComparison.Ordinal))
            && coreUses.Contains("core/Bim.Core/RevitCommandsService.cs@" + N(definition + "internal static string? ".Length))
            && coreUses.Contains("core/Bim.Core/RevitCommandsService.cs@" + N(inSend)),
            "P1-33 static: under core/ ReadReplyLine( appears only at its internal definition and in SendMeasured", string.Join(", ", coreUses));
        SendMeasuredSelfTest(check);
    }

    static int LineOf(string text, int index)
    {
        var lines = 0;
        for (var k = 0; k < index && k < text.Length; k++) if (text[k] == '\n') lines++;
        return lines;
    }

    // P1-41: SendMeasured's member body and its line span (0-based, first and last line), found by MemberBody on the
    // StripCode output (newlines kept, so its lines are the source's lines); null if absent, unclosed or expression-bodied.
    static (string Body, int FirstLine, int LastLine)? SendMeasuredSpan(string source)
    {
        const string Signature = "static string? SendMeasured(";
        var code = StripCode(source.ReplaceLineEndings("\n"));
        var body = MemberBody(code, Signature);
        if (body is null) return null;
        var first = LineOf(code, code.IndexOf(Signature, StringComparison.Ordinal));
        return (body, first, first + LineOf(body, body.Length));
    }

    // P1-33/P1-41: SendMeasured returns ReadReplyLine(token => reader.ReadLineAsync(token).AsTask(), readTimeout) (no
    // hook), has no own .Wait( or Cancel(), and the one ReadReplyLine( outside its definition lies in SendMeasured's lines.
    static string[] SendMeasuredProblems(string source)
    {
        var span = SendMeasuredSpan(source);
        if (span is not { } send) return new[] { "no SendMeasured block body (absent, unclosed or expression-bodied)" };
        var problems = new List<string>();
        if (!send.Body.Contains("return ReadReplyLine(token => reader.ReadLineAsync(token).AsTask(), readTimeout);", StringComparison.Ordinal))
            problems.Add("SendMeasured does not return ReadReplyLine(token => reader.ReadLineAsync(token).AsTask(), readTimeout)");
        if (send.Body.Contains(".Wait(", StringComparison.Ordinal)) problems.Add("SendMeasured has its own .Wait(");
        if (send.Body.Contains("Cancel()", StringComparison.Ordinal)) problems.Add("SendMeasured has its own Cancel()");
        var definition = source.IndexOf("internal static string? ReadReplyLine(", StringComparison.Ordinal);
        if (definition < 0) problems.Add("no internal static string? ReadReplyLine( definition");
        var defined = definition < 0 ? -1 : definition + "internal static string? ".Length;
        var uses = System.Text.RegularExpressions.Regex.Matches(source, @"ReadReplyLine\(").Select(hit => hit.Index).Where(at => at != defined).ToArray();
        if (uses.Length != 1) problems.Add("ReadReplyLine( appears " + N(uses.Length) + " times outside its definition, not once");
        else if (LineOf(source, uses[0]) < send.FirstLine || LineOf(source, uses[0]) > send.LastLine)
            problems.Add("the ReadReplyLine( call (line " + N(LineOf(source, uses[0]) + 1) + ") is outside SendMeasured (lines " + N(send.FirstLine + 1) + "-" + N(send.LastLine + 1) + ")");
        return problems.ToArray();
    }

    // P1-41: section 2d's method end does not depend on indentation (tab and two-space controls) and an expression-bodied
    // SendMeasured has no body. Mutation self-test on SendMeasuredProblems.
    static void SendMeasuredSelfTest(Action<bool, string, string> check)
    {
        const string Read = "return ReadReplyLine(token => reader.ReadLineAsync(token).AsTask(), readTimeout);";
        const string Clean = "static class S\n{\n    internal static string? ReadReplyLine(Func<CancellationToken, Task<string?>> readLine, TimeSpan readTimeout, Action? afterWaitGivesUp = null)\n    {\n"
            + "        if (readTimeout > TimeSpan.Zero)\n        {\n            return null;\n        }\n        return null;\n    }\n\n"
            + "    static string? SendMeasured(string pipeName, string line, Func<TimeSpan> readTimeoutAfterConnect, int connectMs)\n    {\n"
            + "        using var pipe = new NamedPipeClientStream(\".\", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);\n        if (connectMs > 0)\n        {\n            pipe.Connect(connectMs);\n        }\n"
            + "        var readTimeout = readTimeoutAfterConnect();\n        using var reader = new StreamReader(pipe);\n        " + Read + "\n    }\n}\n";
        string Tabs(string source) => source.Replace("    ", "\t", StringComparison.Ordinal);
        string TwoSpaces(string source) => source.Replace("    ", "  ", StringComparison.Ordinal);
        var cleans = new (string Label, string Source)[]
        {
            ("four-space indentation", Clean),
            ("tab indentation", Tabs(Clean)),
            ("two-space indentation (a nested block closing at four spaces)", TwoSpaces(Clean)),
        };
        foreach (var (label, source) in cleans)
            check(SendMeasuredProblems(source).Length == 0, "P1-41 2d self-test: the SendMeasured check passes with " + label, string.Join("; ", SendMeasuredProblems(source)));
        var moved = Clean.Replace("        " + Read + "\n    }\n}\n", "        return null;\n    }\n\n    static string? After(StreamReader reader, TimeSpan readTimeout)\n    {\n        " + Read + "\n    }\n}\n", StringComparison.Ordinal);
        var arrow = Clean.Replace("int connectMs)\n    {\n", "int connectMs) => After(pipeName);\n\n    static string? After(string pipeName)\n    {\n", StringComparison.Ordinal);
        var mutants = new (string Label, string Source)[]
        {
            ("read moved to a following method, tab indentation", Tabs(moved)),
            ("read moved to a following method, two-space indentation", TwoSpaces(moved)),
            ("expression-bodied SendMeasured whose read is in the next method", arrow),
            ("read only in a comment, two-space indentation", TwoSpaces(Clean.Replace(Read, "// " + Read + "\n        return null;", StringComparison.Ordinal))),
            ("own .Wait( after a nested block, tab indentation", Tabs(Clean.Replace("        using var reader", "        pipe.FlushAsync().Wait(1);\n        using var reader", StringComparison.Ordinal))),
        };
        foreach (var (label, source) in mutants)
            check(source != Clean && SendMeasuredProblems(source).Length > 0, "P1-41 2d self-test: the SendMeasured check flags a " + label, "no problem flagged");
    }

    // ---- 2f. P1-35: ReadReplyLine's late outcomes at and after the cancel ----
    // A read that faults on the cancel or after ReadReplyLine has already thrown its read timeout must not leave an
    // unobserved faulted task: once the task is collected (bounded GC loop, no sleep over 2 s) the process-global
    // TaskScheduler.UnobservedTaskException, filtered to this section's "P1-35 " messages, sees no such fault; a control
    // task faulted and never observed proves the detector sees one. A line completed from inside a cancel registration
    // callback on the read's token (it runs synchronously within the seam's Cancel()) is KEPT when it completes before
    // the read's own cancel callback (or the read ignores the cancel), consistent with ReadReplyLine's after-the-wait
    // rule (a read completed successfully by the end of Cancel() is the reply); otherwise it is pipe_read_timeout.
    const string LateFaultPrefix = "P1-35 ";

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static WeakReference AbandonUnobservedFault(string message)
    {
        var line = new TaskCompletionSource<string?>();
        line.SetException(new IOException(message));
        return new WeakReference(line.Task);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static WeakReference AbandonFaultingRead(string message, bool faultOnCancel, TimeSpan wait, List<string> outcome)
    {
        var gate = new GatedRead { HonoursCancel = false, FaultOnCancel = faultOnCancel ? new IOException(message) : null };
        try { RevitCommandService.ReadReplyLine(gate.Start, wait, () => gate.Event("gave up")); outcome.Add("no error"); }
        catch (Exception error) { outcome.Add(error.GetType().Name); }
        // After the cancel and after ReadReplyLine returned: the read faults late (a pipe closed under it).
        if (!faultOnCancel) gate.Line.TrySetException(new IOException(message));
        outcome.Add(gate.Events + (gate.Line.Task.IsFaulted ? ",faulted" : ""));
        return new WeakReference(gate.Line.Task);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static bool Collected(WeakReference task)
    {
        var watch = Stopwatch.StartNew();
        while (task.IsAlive && watch.Elapsed < TimeSpan.FromSeconds(2))
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            if (task.IsAlive) Thread.Sleep(10);
        }
        GC.WaitForPendingFinalizers();
        return !task.IsAlive;
    }

    static void LateCancelOutcomes(string wallsText, Action<bool, string, string> check)
    {
        const string RacePipe = "bim-agentic-os-2025-3333";
        var wait = TimeSpan.FromMilliseconds(50);
        var single = new[] { 3100L };
        static Exception? Thrown(Action call) { try { call(); return null; } catch (Exception error) { return error; } }

        var seen = new List<string>();
        EventHandler<UnobservedTaskExceptionEventArgs> detector = (_, e) =>
        {
            var mine = e.Exception.InnerExceptions.Select(inner => inner.Message).Where(message => message.StartsWith(LateFaultPrefix, StringComparison.Ordinal)).ToArray();
            if (mine.Length == 0) return;
            lock (seen) seen.AddRange(mine);
            e.SetObserved();
        };
        TaskScheduler.UnobservedTaskException += detector;
        try
        {
            const string Control = LateFaultPrefix + "control fault never observed";
            const string OnCancel = LateFaultPrefix + "read faulting on the cancel";
            const string AfterCancel = LateFaultPrefix + "read faulting after the cancel";
            var controlCollected = Collected(AbandonUnobservedFault(Control));
            var onCancelOutcome = new List<string>();
            var onCancelCollected = Collected(AbandonFaultingRead(OnCancel, true, wait, onCancelOutcome));
            var afterCancelOutcome = new List<string>();
            var afterCancelCollected = Collected(AbandonFaultingRead(AfterCancel, false, wait, afterCancelOutcome));
            string[] faults;
            lock (seen) faults = seen.ToArray();
            var report = "seen [" + string.Join(" | ", faults) + "] collected " + controlCollected + "/" + onCancelCollected + "/" + afterCancelCollected
                + " on " + string.Join(" ", onCancelOutcome) + " after " + string.Join(" ", afterCancelOutcome);
            check(controlCollected && faults.Contains(Control),
                "P1-35 detector: a faulted task never observed is reported by TaskScheduler.UnobservedTaskException once collected", report);
            check(onCancelCollected && !faults.Contains(OnCancel)
                && onCancelOutcome.SequenceEqual(new[] { nameof(RevitPipeReadTimeoutException), "read,gave up,cancel,faulted" }),
                "P1-35 late fault: a read faulting on the cancel is RevitPipeReadTimeoutException and its fault is observed (no UnobservedTaskException)", report);
            check(afterCancelCollected && !faults.Contains(AfterCancel)
                && afterCancelOutcome.SequenceEqual(new[] { nameof(RevitPipeReadTimeoutException), "read,gave up,cancel,faulted" }),
                "P1-35 late fault: a read faulting after the cancel (ReadReplyLine already returned) is observed (no UnobservedTaskException)", report);
        }
        finally { TaskScheduler.UnobservedTaskException -= detector; }

        // A line completed from inside a cancel registration callback on the read's token is kept when it completes
        // before the read's own cancel: the token runs its callbacks in reverse registration order (LIFO, the .NET 8
        // CancellationTokenSource), so a line callback registered after the read's runs first (kept), one registered
        // before it runs after a read that honours the cancel has already ended cancelled (pipe_read_timeout). A read
        // that ignores the cancel keeps the line whatever the order. The callback never throws (the line is computed
        // before the read; a failure inside it is recorded as an event, so it fails the check instead of escaping Cancel()).
        Func<CancellationToken, Task<string?>> CallbackLine(GatedRead gate, string line, bool registerAfterRead) => token =>
        {
            void Complete()
            {
                try { gate.Event("callback line"); gate.Line.TrySetResult(line); }
                catch (Exception error) { gate.Event("callback error " + error.GetType().Name); }
            }
            if (!registerAfterRead) token.Register(Complete);
            var read = gate.Start(token);
            if (registerAfterRead) token.Register(Complete);
            return read;
        };
        (Exception? Error, string? Line, string Events, bool Cancelled) InCancel(bool honoursCancel, bool registerAfterRead)
        {
            var gate = new GatedRead { HonoursCancel = honoursCancel };
            string? line = null;
            var error = Thrown(() => line = RevitCommandService.ReadReplyLine(CallbackLine(gate, "cancel-callback-line", registerAfterRead), wait, () => gate.Event("gave up")));
            return (error, line, gate.Events, gate.Line.Task.IsCanceled);
        }
        static string Describe((Exception? Error, string? Line, string Events, bool Cancelled) outcome)
            => (outcome.Error?.GetType().Name ?? "no error") + " line " + (outcome.Line ?? "null") + " events " + outcome.Events + (outcome.Cancelled ? " cancelled" : "");

        var ignoring = InCancel(false, true);
        var ignoringEvents = ignoring.Events.Split(',');
        check(ignoring.Error is null && ignoring.Line == "cancel-callback-line" && ignoringEvents.Length == 4 && ignoringEvents[0] == "read" && ignoringEvents[1] == "gave up"
            && ignoringEvents.Skip(2).OrderBy(name => name, StringComparer.Ordinal).SequenceEqual(new[] { "callback line", "cancel" }),
            "P1-35 cancel callback: a reply line completed from inside a cancel registration callback on a read ignoring the cancel is kept (returned as the reply)",
            Describe(ignoring));
        var lineFirst = InCancel(true, true);
        check(lineFirst.Error is null && lineFirst.Line == "cancel-callback-line" && lineFirst.Events == "read,gave up,callback line,cancel" && !lineFirst.Cancelled,
            "P1-35 cancel callback: a line callback registered after the read's runs before its cancel (LIFO) and the line is kept", Describe(lineFirst));
        var cancelFirst = InCancel(true, false);
        check(cancelFirst.Error is RevitPipeReadTimeoutException { Timeout: var cancelFirstWait } && cancelFirstWait == wait && cancelFirst.Line is null
            && cancelFirst.Events == "read,gave up,cancel,callback line" && cancelFirst.Cancelled,
            "P1-35 cancel callback: a line callback registered before the read's runs after the read ended cancelled: RevitPipeReadTimeoutException (the line is dropped)",
            Describe(cancelFirst));

        var expected = RevitCommandService.Run(RacePipe, wallsText, RevitCommandPolicy.None, (_, line) => PageReply(line, single)).Line;
        var runInCancel = RevitCommandService.Run(RacePipe, wallsText, RevitCommandPolicy.None, (_, line) =>
        {
            var gate = new GatedRead { HonoursCancel = false };
            var reply = PageReply(line, single);
            return RevitCommandService.ReadReplyLine(CallbackLine(gate, reply, true), wait);
        });
        check(!runInCancel.IsError && runInCancel.Forwarded && runInCancel.Line == expected,
            "P1-35 cancel callback through RevitCommandService.Run: the line completed in the cancel callback is the verified reply, byte-equal to a prompt one", runInCancel.Line);
    }

    // ---- 2e. P1-33: cutReads false (the MCP server on an injected transport) never cuts the in-flight page ----
    // The deadline is checked only before a page is sent: a last page whose reply comes back after the deadline is kept
    // (the listing succeeds, byte-equal to RevitServiceTransport paging); a non-final late page's reply is kept and the
    // next page is refused query_all_deadline_exceeded unsent. Neither the read nor the connect is cut.
    static void UncutLateReply(string wallsText, long[] model, Action<bool, string, string> check)
    {
        const string RacePipe = "bim-agentic-os-2025-3334";
        var single = new[] { 3100L };
        var clock = TimeSpan.Zero;
        var sent = 0;
        var cuts = 0;
        string Listing(long[] rows)
        {
            clock = TimeSpan.Zero; sent = 0; cuts = 0;
            var transport = new Bim.Cli.RevitDeadlineTransport(RacePipe, RevitCommandPolicy.None,
                (_, line) => { sent++; clock += TimeSpan.FromSeconds(4); return PageReply(line, rows); },
                TimeSpan.FromMinutes(30), TimeSpan.FromSeconds(3), () => clock,
                listing: Bim.Cli.RevitDeadlineTransport.McpListing, cutReads: false,
                connectThenRead: (_, _) => { cuts++; return (_, _) => throw new InvalidOperationException("cut connect"); });
            return RevitElementQueryPaging.All(wallsText, transport).ToJson();
        }
        var singleExpected = RevitElementQueryPaging.All(wallsText, new RevitServiceTransport(RacePipe, RevitCommandPolicy.None, (_, line) => PageReply(line, single))).ToJson();
        var last = Listing(single);
        check(last == singleExpected && sent == 1 && cuts == 0 && clock == TimeSpan.FromSeconds(4),
            "P1-33 cutReads false: a last page whose reply returns 1 s after the 3 s deadline is kept (succeeded, byte-equal, nothing cut)",
            last + " sent " + N(sent) + " cuts " + N(cuts));
        var early = Listing(model);
        var earlyExpected = RaceExceededAt(3000, 1).Replace("the --all listing", "the all:true listing", StringComparison.Ordinal);
        check(early == earlyExpected && sent == 1 && cuts == 0,
            "P1-33 cutReads false: a non-final page replying after the deadline is kept, the next page is query_all_deadline_exceeded unsent (pinned bytes)",
            early + " sent " + N(sent) + " cuts " + N(cuts));
    }

    // ---- P1-43: one FAIL summary line per test step; the Windows measured runtime declared once ----
    // GitHub Actions shows at most 10 error annotations per step, so ::error:: FAIL lines after the tenth are hidden. Run
    // ends with one summary line listing every FAIL name of this test step, as a ::warning:: annotation (a budget of its
    // own, which cli-inputs only uses for failing P10-30/P10-32 probes); with no failure a plain line says 0 FAIL.
    const string SummaryTitle = "cli-inputs P1-21..P1-43 deadline tests";

    // P1-47: CliInputsSummary.Line (tests/cli/Program.cs) under this title: one escape (% CR LF) and one cap, '; +N more'.
    // P1-49: a line Retitled cannot read (no 'cli-inputs step' prefix) gives a ::warning:: naming the problem with the FAIL
    // count instead of throwing, so Run's finally block still prints a summary; the problem itself reds by name in
    // VisibilitySelfTest.
    static string FailSummary(IReadOnlyList<string> failed) => FailSummary(failed, CliInputsSummary.Line);

    // P1-51: the same with the summary line source as a seam, so the fallback line is self-tested on a replica of
    // CliInputsSummary.Line under a changed title (ChangedTitleLine) without touching tests/cli/Program.cs.
    // P1-53: the fallback escapes once. The problem is a fixed head (no % CR LF) and a quote of the line, which
    // CliInputsSummary.Line has already escaped, so its '%' is not escaped again (a '%' FAIL name stays %25, not %2525);
    // only a raw line ending (a seam line that was never escaped) is made %0A, so the annotation stays one line.
    static string FailSummary(IReadOnlyList<string> failed, Func<IReadOnlyList<string>, string> summaryLine)
    {
        var line = summaryLine(failed);
        return RetitleProblem(line) is { } problem ? "::warning::" + SummaryTitle + ": " + N(failed.Count) + " FAIL, not listed: " + FallbackLineEndings(problem) : Retitled(line, SummaryTitle);
    }

    // P1-56: the fallback's line-ending guard, a second and partial escape beside SummaryEscape (CliInputsSummary.Escape,
    // % CR LF), stated and kept apart on purpose: the quoted line is already escaped, so '%' is left as it is, and any
    // line ending (CRLF, a lone CR, LF) becomes one %0A. On a text without '%' and CR it agrees with SummaryEscape
    // (self-test); FallbackEscapeProblems pins that FailSummary escapes through this guard alone.
    // P1-59: ReplaceLineEndings also reads NEL (U+0085), LS (U+2028), PS (U+2029) and FF (U+000C) as line endings, each
    // one %0A here, which SummaryEscape (% CR LF only) leaves as they are: a further stated difference (self-test).
    static string FallbackLineEndings(string text) => text.ReplaceLineEndings("%0A");

    // The check the steps call: records each FAIL name (in order) and passes every call on unchanged.
    static Action<bool, string, string> Collecting(Action<bool, string, string> check, List<string> failed) => (condition, name, detail) =>
    {
        if (!condition) lock (failed) failed.Add(name);
        check(condition, name, detail);
    };

    // The Windows D2/B pins of section 3e were measured on this runtime, OS and CI run (P1-39), declared here only.
    const string WindowsMeasuredRuntime = ".NET 8.0.34";
    const string WindowsMeasuredOs = "Windows 10.0.26100";
    const string WindowsMeasuredRun = "44873211457";
    static string WindowsMeasured => "Windows pins measured on " + WindowsMeasuredRuntime + ", " + WindowsMeasuredOs + " (CI run " + WindowsMeasuredRun + ")";

    // null when the running runtime and OS are the measured ones; otherwise a named annotation line (the pins still
    // apply). P1-45: a ::warning::, not a ::notice::, and written from VisibilitySelfTest: the step that runs cli-inputs
    // also runs the gates that spend the ten-notice budget (see VisibilitySelfTest (b)).
    static string? RuntimeNotice(string framework, string os) =>
        framework == WindowsMeasuredRuntime && os.Contains(WindowsMeasuredOs, StringComparison.Ordinal) ? null
            : "::warning::cli-inputs P1-43 Windows runtime differs from the measured one: " + WindowsMeasured + "; this run " + framework + ", " + os
                + " (the D2/B pins still apply; if they fail, re-measure and update the declaration)";

    // P1-47: a CliInputsSummary.Line under another title (its prefix only; the names after it are left as they are).
    // P1-49: the prefix is the literal 'cli-inputs step' (not CliInputsSummary.Title, so a changed title is caught), and
    // a line without it throws a named problem instead of being passed on unchanged.
    // P1-51: RetitledPrefix and CliInputsSummary.Title are tied by two named checks in VisibilitySelfTest: first the live
    // check LiveRetitleName (CliInputsSummary.Line read through Retitled; a changed title reds it by name, planted once
    // as a self-test with ChangedTitleLine), then the stated check 'P1-51 Retitled: RetitledPrefix is
    // CliInputsSummary.Title'.
    // P1-53: the live check LiveRetitleName is authoritative: it reads the line Retitled is given, so it holds or reds
    // whatever the title constant says; the stated tie only names a Title that drifted from RetitledPrefix, and a Line
    // that stopped using Title passes it while the live check reds.
    const string RetitledPrefix = "cli-inputs step";
    // P1-53: RetitleProblem quotes at most this many characters of the line, then '...' (the P1-51 cut self-test reads it).
    const int RetitleQuoteChars = 80;
    static string? RetitleProblem(string line) =>
        line.StartsWith("::warning::" + RetitledPrefix + ": ", StringComparison.Ordinal) || line.StartsWith(RetitledPrefix + ": ", StringComparison.Ordinal) ? null
            : "Retitled: the line does not start with the 'cli-inputs step' prefix ('::warning::cli-inputs step: ' or 'cli-inputs step: '): "
                + (line.Length > RetitleQuoteChars ? line[..QuoteCut(line)] + "..." : line);

    // P1-56: where RetitleProblem cuts a line longer than RetitleQuoteChars: at RetitleQuoteChars, backed off before a
    // '%' among the last two quoted characters, since CliInputsSummary.Line has escaped every '%' of the line and that
    // '%' starts a %XX escape the cut would split ('...%2' or '...%'). A line not longer is quoted whole.
    // P1-59: QuoteCut assumes every '%' of the line starts a %XX escape. A raw line (a seam line never escaped) with a
    // '%' that starts none there is still backed off, so its quote is at most two characters shorter (self-test).
    static int QuoteCut(string line)
    {
        if (line.Length <= RetitleQuoteChars) return line.Length;
        var cut = RetitleQuoteChars;
        for (var back = 1; back <= 2; back++)
            if (line[RetitleQuoteChars - back] == '%') cut = RetitleQuoteChars - back;
        return cut;
    }

    static string Retitled(string line, string title)
    {
        if (RetitleProblem(line) is { } problem) throw new InvalidOperationException(problem);
        var warning = "::warning::" + RetitledPrefix + ": ";
        return line.StartsWith(warning, StringComparison.Ordinal) ? "::warning::" + title + ": " + line[warning.Length..] : title + ": " + line[(RetitledPrefix.Length + 2)..];
    }

    // P1-51: the P1-49 live check (name and expectation unchanged), its line source a parameter so the changed-title
    // mutant can be planted through it once; VisibilitySelfTest runs it on CliInputsSummary.Line first.
    const string LiveRetitleName = "P1-49 Retitled: CliInputsSummary.Line starts with the 'cli-inputs step' prefix Retitled replaces (a FAIL list and 0 FAIL)";
    static void LiveRetitleCheck(Func<IReadOnlyList<string>, string> summaryLine, Action<bool, string, string> check)
    {
        var liveList = RetitleOutcome(summaryLine(new[] { "a" }));
        var liveNone = RetitleOutcome(summaryLine(Array.Empty<string>()));
        check(liveList == "returned ::warning::" + SummaryTitle + ": 1 FAIL: #1 a" && liveNone == "returned " + SummaryTitle + ": 0 FAIL",
            LiveRetitleName, liveList + " | " + liveNone);
    }

    // P1-51: a replica of CliInputsSummary.Line with its title changed to 'cli-inputs stage' (the P1-49 mutant).
    static string ChangedTitleLine(IReadOnlyList<string> failed) =>
        CliInputsSummary.Line(failed).Replace(CliInputsSummary.Title + ": ", "cli-inputs stage: ", StringComparison.Ordinal);

    // P1-49: what Retitled does with a line under SummaryTitle: "returned <line>" or "threw <message>", for the self-tests.
    static string RetitleOutcome(string line)
    {
        try { return "returned " + Retitled(line, SummaryTitle); }
        catch (InvalidOperationException error) { return "threw " + error.Message; }
    }

    // P1-53: "" when the stated pins hold, read from comment lines only (trimmed text starting with "//"): the file header
    // (the lines before the first line that is not empty, a using or a comment) has a '//   P1-51: ' line; the comment
    // over RetitledPrefix says the live check is authoritative; the comment over DeadlineSourceScan's maskPasses names
    // the CommentsBlanked and CodeMask callers and the difference reading; RetitleProblem cuts at RetitleQuoteChars.
    // P1-62: the comments over RetitledPrefix and maskPasses are read with the shared CommentOver (whole-line match).
    static string StatedCommentProblems(string self, string scan)
    {
        var lines = self.ReplaceLineEndings("\n").Split('\n');
        var header = lines.TakeWhile(line => line.Length == 0 || line.StartsWith("using ", StringComparison.Ordinal) || line.StartsWith("//", StringComparison.Ordinal));
        var retitled = CommentOver(self, "const string RetitledPrefix = \"cli-inputs step\";", whole: true);
        var passes = CommentOver(scan, "[ThreadStatic] static int maskPasses;", whole: true);
        var code = StripCode(self.ReplaceLineEndings("\n"));
        // P1-56: the whole member (MemberText), not the text up to its first ';'.
        var problem = MemberText(code, "static string? RetitleProblem(");
        var flat = string.Concat(code.Where(c => !char.IsWhiteSpace(c)));
        return (header.Any(line => line.StartsWith("//   P1-51: ", StringComparison.Ordinal)) ? "" : "no '//   P1-51: ' header line; ")
            + (retitled.Contains("LiveRetitleName is authoritative", StringComparison.Ordinal) ? "" : "the RetitledPrefix comment does not say 'LiveRetitleName is authoritative'; ")
            + (passes.Contains("CommentsBlanked", StringComparison.Ordinal) && passes.Contains("CodeMask", StringComparison.Ordinal) && passes.Contains("difference", StringComparison.Ordinal)
                ? "" : "the MaskPasses comment does not name the CommentsBlanked and CodeMask callers and the difference reading; ")
            + (flat.Contains("constintRetitleQuoteChars=80;", StringComparison.Ordinal) && problem.Contains("RetitleQuoteChars", StringComparison.Ordinal) && !problem.Contains("80", StringComparison.Ordinal)
                ? "" : "RetitleProblem does not cut at the named const int RetitleQuoteChars = 80");
    }

    // P1-56: the text of the member at signature in stripped code: its block (MemberBody) when it has one, else from the
    // signature through the first ';' at bracket depth 0 (an expression body; a ';' inside a lambda block, an argument
    // list or an indexer is not its end); "" when absent or unclosed.
    static string MemberText(string code, string signature)
    {
        if (MemberBody(code, signature) is { } block) return block;
        var at = code.IndexOf(signature, StringComparison.Ordinal);
        if (at < 0) return "";
        var depth = 0;
        for (var k = at; k < code.Length; k++)
        {
            var c = code[k];
            if (c is '(' or '[' or '{') depth++;
            else if (c is ')' or ']' or '}') { if (depth > 0) depth--; }
            else if (c == ';' && depth == 0) return code[at..k];
        }
        return "";
    }

    // P1-56: "" when the file header (the lines StatedCommentProblems reads as it) has a '//   <id>: ' line for each id.
    static string HeaderLineProblems(string self, params string[] ids)
    {
        var header = self.ReplaceLineEndings("\n").Split('\n')
            .TakeWhile(line => line.Length == 0 || line.StartsWith("using ", StringComparison.Ordinal) || line.StartsWith("//", StringComparison.Ordinal)).ToArray();
        return string.Join("; ", ids.Where(id => !header.Any(line => line.StartsWith("//   " + id + ": ", StringComparison.Ordinal))).Select(id => "no '//   " + id + ": ' header line"));
    }

    // P1-59: the comment lines right over the first line whose trimmed text starts with declaration, joined with single
    // spaces (each line's '//' and outer spaces dropped); "" when there is none.
    // P1-62: the one comment reader of the P1-53 and P1-59 pins (StatedCommentProblems' CommentAbove folded in, pinned
    // by CommentReaderProblems); whole: the trimmed line is the declaration itself (StatedCommentProblems' match).
    static string CommentOver(string self, string declaration, bool whole = false)
    {
        var lines = self.ReplaceLineEndings("\n").Split('\n');
        var at = Array.FindIndex(lines, line => whole ? line.Trim() == declaration : line.Trim().StartsWith(declaration, StringComparison.Ordinal));
        var start = at;
        while (start > 0 && lines[start - 1].TrimStart().StartsWith("//", StringComparison.Ordinal)) start--;
        return at < 0 ? "" : string.Join(" ", lines[start..at].Select(line => line.Trim().TrimStart('/').Trim()));
    }

    // P1-59: QuoteCut's '%' assumption, as the comment over it states it, and its signature.
    const string QuoteCutAssumption = "assumes every '%' of the line starts a %XX escape";
    const string QuoteCutSignature = "static int QuoteCut(string line)";

    // P1-59: "" when QuoteCut, read whole with MemberText on the stripped source (its block, or an expression body),
    // cuts at the named RetitleQuoteChars with no hard-coded 80, as StatedCommentProblems reads RetitleProblem, and the
    // comment over it states QuoteCutAssumption.
    // P1-62: the 80 is read as a whole number (HardCoded80), so a 180 or an 800 in QuoteCut is not flagged (self-test).
    static string QuoteCutProblems(string self)
    {
        var member = MemberText(StripCode(self.ReplaceLineEndings("\n")), QuoteCutSignature);
        return (member.Contains("RetitleQuoteChars", StringComparison.Ordinal) && !HardCoded80(member)
                ? "" : "QuoteCut does not cut at the named RetitleQuoteChars (absent, or a hard-coded 80); ")
            + (CommentOver(self, QuoteCutSignature).Contains(QuoteCutAssumption, StringComparison.Ordinal) ? "" : "the comment over QuoteCut does not state its assumption on every percent sign");
    }

    // P1-59: the line endings FallbackLineEndings makes %0A beyond SummaryEscape's CR and LF, as the comment over it names them.
    const string FallbackEndingsNote = "NEL (U+0085), LS (U+2028), PS (U+2029) and FF (U+000C)";

    // P1-59: a check detail that quotes an escaped line: GitHub decodes the percent escapes of an annotation's message
    // (a %0A becomes a line break, a %25 a bare '%'), so each '%' is shown as <pct> and the escapes read as text.
    static string AnnotationSafe(string detail) => detail.Replace("%", "<pct>", StringComparison.Ordinal);

    // P1-62: the check calls whose detail quotes an escaped line, by name prefix; each detail is one AnnotationSafe
    // call.
    // P1-65: the P1-59 and P1-62 checks whose detail is already one AnnotationSafe call are pinned too (the P1-59
    // summary detail wraps its whole text now; its output is unchanged, the ' | stated' tail holds no '%').
    static readonly string[] EscapedDetailChecks =
    {
        "P1-53 summary self-test: ", "P1-56 Retitled self-test: ", "P1-56 summary self-test: ",
        "P1-59 Retitled self-test: ", "P1-59 summary self-test: ", "P1-59 fallback escape self-test: ",
        "P1-62 details pin planted self-test: ", "P1-62 check names: ",
    };

    // P1-62: every check( call of source, its top-level arguments as text (read from the comment-blanked source, so
    // a name literal is whole) and as mask (CodeMask at the same spans: a call, bracket or ',' inside a comment or
    // literal is none).
    // P1-65: a ',' between generic type arguments (GenericClose) or an interpolation alignment ({x,5}, AlignmentComma)
    // does not split. An unclosed call is kept with no arguments, and CheckCallProblems reports every call that does not
    // split into check's three arguments (a split CheckCalls gets wrong is reported, never silently skipped). Line is
    // the 1-based line of the call's 'check'.
    // P1-66: the lines are counted in one pass: one cursor (lineAt) moves forward to each call in source order, never
    // back to the start (LinePassProblems).
    static List<(string[] Text, string[] Mask, int Line)> CheckCalls(string source)
    {
        var text = DeadlineSourceScan.CommentsBlanked(source.ReplaceLineEndings("\n"));
        var mask = DeadlineSourceScan.CodeMask(source.ReplaceLineEndings("\n"));
        var calls = new List<(string[] Text, string[] Mask, int Line)>();
        var (lineAt, line) = (0, 1);
        foreach (System.Text.RegularExpressions.Match call in System.Text.RegularExpressions.Regex.Matches(mask, @"(?<![\w.])check\s*\("))
        {
            for (; lineAt < call.Index; lineAt++) if (mask[lineAt] == '\n') line++;
            var spans = new List<(int From, int To)>();
            var (from, depth, closed) = (call.Index + call.Length, 0, false);
            for (var k = from; k < mask.Length && !closed; k++)
            {
                var c = mask[k];
                if (c == '<' && GenericClose(text, mask, k) is var close and > 0) k = close;
                else if (c is '(' or '[' or '{') depth++;
                else if (c is ')' or ']' or '}') { if (depth-- == 0) { spans.Add((from, k)); closed = true; } }
                else if (c == ',' && depth == 0 && !AlignmentComma(text, k, from)) { spans.Add((from, k)); from = k + 1; }
            }
            calls.Add(closed
                ? (spans.Select(s => text[s.From..s.To].Trim()).ToArray(), spans.Select(s => mask[s.From..s.To].Trim()).ToArray(), line)
                : (Array.Empty<string>(), Array.Empty<string>(), line));
        }
        return calls;
    }

    // P1-65: the index of the '>' closing a generic type argument list opened by the '<' at open, or -1: the '<' follows
    // an identifier character, the list holds only code (no comment or literal character) of identifiers, digits, '_',
    // '.', ',', '?', ':', nested '<' '>', balanced '(' ')' and '[' ']' and whitespace, and the '>' is followed (after whitespace)
    // by one of ( ) ] } : ; , . ? | ^ & [, '==', '!=' or the end (C#'s disambiguation tokens). 'a < b, c > d' is no
    // list (d follows); 'a < b, c > (d)' is read as one, as C# reads it.
    static int GenericClose(string text, string mask, int open)
    {
        if (open == 0 || !(char.IsLetterOrDigit(mask[open - 1]) || mask[open - 1] == '_')) return -1;
        var (nest, round) = (0, 0);
        for (var k = open; k < mask.Length; k++)
        {
            var c = mask[k];
            if (c != text[k]) return -1;
            if (c == '<') nest++;
            else if (c is '(' or '[') round++;
            else if (c is ')' or ']') { if (--round < 0) return -1; }
            else if (c == '>')
            {
                if (--nest > 0) continue;
                if (round != 0) return -1;
                var next = k + 1;
                while (next < mask.Length && char.IsWhiteSpace(mask[next])) next++;
                if (next == mask.Length || "()]}:;,.?|^&[".Contains(mask[next])) return k;
                var two = next + 1 < mask.Length ? mask.Substring(next, 2) : "";
                return two is "==" or "!=" ? k : -1;
            }
            else if (!(char.IsLetterOrDigit(c) || char.IsWhiteSpace(c) || "_.,?[]():".Contains(c))) return -1;
        }
        return -1;
    }

    // P1-65: true when the ',' at comma (bracket depth 0 of the call) is an interpolation alignment: read back over the
    // code at bracket depth 0, the first comment or literal character (blanked in mask, not a space in text) is the
    // hole's opening '{'. A literal ending before the ',' (its '"') makes it a separator. Superseded by P1-69 (the
    // argument is read forward now).
    // P1-66: a literal whose closing '"' is followed by code other than whitespace ("x".Length) is read back over to its
    // opening '"' and the walk goes on before it, so {"x".Length,5} reads as an alignment. Superseded by P1-69 too.
    // P1-69: the argument before the ',' is read forward with the scanner's own literal bounds instead of back: the
    // probe text[from..comma] + " :" is masked by DeadlineSourceScan.CodeMask, and the ',' is an alignment when the
    // probe's ':' is masked (a format colon at hole depth 0: the ',' sits in an interpolation hole), a separator when
    // it is code. So a nested literal holding an escaped or doubled quote, a raw nested literal, a char literal of a
    // quote and a hole whose nested literal ends right at the ',' ({"x",5}) read as the compiler reads them
    // (self-tested; the P1-66 nearest-quote limit is lifted). One CodeMask pass per ',' at the call's bracket depth 0.
    // from is a code position outside any literal (the call-site start: the position after the call's '(', or the
    // position after a separator ','), and text has its comments blanked, so the probe starts as the full scan does; a
    // ',' at hole depth 0 is at the call's depth 0 too (a hole's braces are literal, its brackets code), so no other ','
    // reaches here from a hole.
    // P1-72: the cost is pinned: CheckCalls on this file is 2 mask passes plus one per separator ',' and one per
    // alignment ',' in its check( calls (counted since P1-78, none today), each probe over the argument's own text
    // only (from the last separator), not the file.
    static bool AlignmentComma(string text, int comma, int from)
    {
        var probe = DeadlineSourceScan.CodeMask(text[from..comma] + " :");
        return probe[^1] != ':';
    }

    // P1-66: "" when CheckCalls counts its call lines in one pass over the source: one cursor loop (lineAt runs up to
    // each call's index, the calls in source order), its cursor never assigned again, and no per-call count over the
    // source from its start (a Take, Substring, AsSpan or range up to call.Index). Read from the stripped member.
    // P1-69: the cursor shape is fixed and stated: the cursor is named lineAt, so a renamed cursor finds no lineAt loop
    // and fails closed (planted); a reset is any other write of lineAt: an assignment or compound assignment, a postfix
    // or prefix decrement, a ref or out argument, and a tuple deconstruction holding lineAt ((lineAt, line) = (0, 1),
    // either position), all but the one declaration var (lineAt, line) = ... (planted tuple resets red).
    // P1-72: the reading is textual over the member: a write of lineAt inside a lambda is a reset where it is written,
    // and a ref local alias (ref var a = ref lineAt;) is a reset at its 'ref lineAt' (the alias's own writes are not
    // read); a lambda only reading lineAt is no reset (all planted).
    // P1-75: the two halves planted apart: a write through the alias's own name (alias = 0) with no 'ref lineAt' in the
    // member is not flagged (stated limit), and a ref declared elsewhere in it is one reset, its own write adding none.
    const string CheckCallsSignature = "static List<(string[] Text, string[] Mask, int Line)> CheckCalls(";
    static string LinePassProblems(string source)
    {
        var member = MemberText(StripCode(source.ReplaceLineEndings("\n")), CheckCallsSignature);
        int Count(string pattern) => System.Text.RegularExpressions.Regex.Matches(member, pattern).Count;
        var cursors = Count(@"\bfor\s*\(\s*;\s*lineAt\s*<\s*call\.Index\s*;\s*lineAt\s*\+\+\s*\)");
        var resets = Count(@"\blineAt\s*(?:[-+*/%&|^]?=(?!=)|<<=|>>=|--)|--\s*lineAt\b|\b(?:ref|out)\s+lineAt\b")
            + Count(@"(?<!\bvar\s*)\(\s*(?:[^()=;{}]*,\s*)?lineAt\s*(?:,[^()=;{}]*)?\)\s*=(?![=>])");
        var recounts = Count(@"\b(?:Take|Substring|AsSpan)\s*\(\s*(?:0\s*,\s*)?call\.Index\b|\.\.\s*call\.Index\s*\]");
        return member.Length == 0 ? "no CheckCalls member"
            : (cursors == 1 ? "" : N(cursors) + " line cursor loops in CheckCalls, not one; ")
                + (resets == 0 ? "" : "the line cursor is assigned again " + N(resets) + " times; ")
                + (recounts == 0 ? "" : N(recounts) + " per-call counts from the start of the source");
    }

    // P1-65: "" when every check( call of source closes and splits into check's three arguments (condition, name,
    // detail); else each other call by its line and argument count.
    static string CheckCallProblems(string source) =>
        string.Join("; ", CheckCalls(source).Where(call => call.Text.Length != 3)
            .Select(call => "the check( call at line " + N(call.Line) + (call.Text.Length == 0 ? " is unclosed or empty" : " splits into " + N(call.Text.Length) + " arguments, not 3")));

    // P1-62: true when masked code is one call of name whose matching ')' is its last character (not name(x) + y).
    static bool WholeCall(string masked, string name)
    {
        var head = System.Text.RegularExpressions.Regex.Match(masked, "^" + name + @"\s*\(");
        if (!head.Success) return false;
        var depth = 0;
        for (var k = head.Length; k < masked.Length; k++)
        {
            var c = masked[k];
            if (c is '(' or '[' or '{') depth++;
            else if (c is ')' or ']' or '}') { if (depth-- == 0) return k == masked.Length - 1; }
        }
        return false;
    }

    // P1-62: "" when each EscapedDetailChecks call is found once and its detail (third argument) is one AnnotationSafe
    // call, so no '%' of the quoted line reaches the annotation: a detail held in a variable, or AnnotationSafe(x) + y,
    // is flagged (the pin reads the call, not the detail's value).
    static string DetailProblems(string source)
    {
        var calls = CheckCalls(source);
        var problems = new List<string>();
        foreach (var prefix in EscapedDetailChecks)
        {
            var label = prefix.TrimEnd(' ', ':');
            var named = calls.Where(call => call.Text.Length == 3 && call.Text[1].StartsWith("\"" + prefix, StringComparison.Ordinal)).ToList();
            if (named.Count != 1) problems.Add(N(named.Count) + " check calls named '" + label + "', not one");
            else if (!WholeCall(named[0].Mask[2], "AnnotationSafe")) problems.Add("the detail of '" + label + "' is not one AnnotationSafe call");
        }
        return string.Join("; ", problems);
    }

    // P1-62: "" when no check name of source holds a percent escape an annotation decodes (%25, %0D or %0A, any case):
    // Program.cs's Check writes the name into its ::error:: line unescaped, so such a name would read as a bare '%'
    // or a line break there. The names write '%' as <pct> (AnnotationSafe's notation) instead.
    static string NameProblems(string source) =>
        string.Join("; ", CheckCalls(source).Where(call => call.Text.Length == 3
                && System.Text.RegularExpressions.Regex.IsMatch(call.Text[1], "%(?:25|0[ad])", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            .Select(call => "a check name holds a decoded escape: " + AnnotationSafe(call.Text[1].Length > 90 ? call.Text[1][..90] + "..." : call.Text[1])));

    // P1-62: "" when StatedCommentProblems reads the comments over its declarations through the shared CommentOver (two
    // calls, exact-line match) with no comment walk of its own (no lines[start - 1] loop).
    // P1-65: the P1-54 and P1-58 parts read through CommentOver too (WindowsPositionProblem and FormatClauseCaller each
    // call it), and the stripped file holds one comment walk (lines[start - 1]), CommentOver's own.
    // P1-66: FormatClauseCaller calls CommentOver exactly once for the 'intentional' comment: its calls outside its
    // TailPointerProblems local function (the P1-61 pointer read, itself exactly one call) are one.
    // P1-69: the count subtracts every static local function of FormatClauseCaller, not only TailPointerProblems: its
    // calls outside them all (OutsideLocalFunctions) are one, so a call in another local function is not the
    // 'intentional' read and that read moved into a local function is flagged (planted); TailPointerProblems itself
    // still reads through exactly one call. P1-68 added no CommentOver call, so the count stays one.
    const string CommentWalk = @"\blines\s*\[\s*start\s*-\s*1\s*\]";
    static string CommentReaderProblems(string source)
    {
        var code = StripCode(source.ReplaceLineEndings("\n"));
        var stated = MemberText(code, "static string StatedCommentProblems(");
        var walks = System.Text.RegularExpressions.Regex.IsMatch(stated, CommentWalk);
        int Readers(string signature) => System.Text.RegularExpressions.Regex.Matches(MemberText(code, signature), @"\bCommentOver\s*\(").Count;
        var fileWalks = System.Text.RegularExpressions.Regex.Matches(code, CommentWalk).Count;
        var ownWalk = System.Text.RegularExpressions.Regex.IsMatch(MemberText(code, "static string CommentOver("), CommentWalk);
        return stated.Length == 0 ? "no StatedCommentProblems member"
            : (System.Text.RegularExpressions.Regex.Matches(stated, @"\bCommentOver\s*\(").Count == 2 ? "" : "StatedCommentProblems does not call CommentOver twice; ")
                + (walks ? "StatedCommentProblems walks the comment lines itself (lines[start - 1]); " : "")
                + (Readers("static string WindowsPositionProblem(") == 1 ? "" : "WindowsPositionProblem does not read its comment through one CommentOver call; ")
                + (System.Text.RegularExpressions.Regex.Matches(OutsideLocalFunctions(MemberText(code, "static void FormatClauseCaller(")), @"\bCommentOver\s*\(").Count == 1
                        && Readers("static string TailPointerProblems(") == 1
                    ? "" : "FormatClauseCaller does not read the 'intentional' comment through exactly one CommentOver call outside its local functions (its TailPointerProblems local function through one more); ")
                + (fileWalks == 1 && ownWalk ? "" : N(fileWalks) + " comment walks (lines[start - 1]) in the file, not CommentOver's one");
    }

    // P1-69: member (stripped code) with every static local function declared in its block removed, each by its
    // MemberText (a nested one goes with its parent): the code the member runs itself. A local function here is a
    // 'static' declaration after a statement boundary ('{', '}' or ';') whose return type holds no '(', '=', ';' or
    // brace; a non-static local function or one returning a tuple is not removed, so its calls count as the member's
    // own (fail closed).
    // P1-72: kept as a stated limit, planted: a second CommentOver call in a non-static or tuple-returning local
    // function is flagged (fail closed), but the 'intentional' read moved alone into a non-static one is still read as
    // the member's own (not flagged).
    static string OutsideLocalFunctions(string member)
    {
        var open = member.IndexOf('{');
        if (open < 0) return member;
        var rest = member;
        foreach (System.Text.RegularExpressions.Match local in System.Text.RegularExpressions.Regex.Matches(member[open..], @"(?<=[;{}]\s*)static\s+[^;{}=()]*?\b\w+\s*\("))
        {
            var text = MemberText(rest[open..], local.Value);
            var at = text.Length == 0 ? -1 : rest.IndexOf(text, open, StringComparison.Ordinal);
            if (at >= 0) rest = rest.Remove(at, text.Length);
        }
        return rest;
    }

    // P1-62: a hard-coded 80 in a stripped member: the whole number 80 (no letter, digit, '_' or '.' before it, no
    // digit or '_' after it), so a 180, an 800 or a 0x80 is not one; an 80u or 80L is. QuoteCutProblems reads it so;
    // StatedCommentProblems keeps its substring rule for RetitleProblem (stricter: any 80 there, a 180 too, reds).
    static bool HardCoded80(string member) => System.Text.RegularExpressions.Regex.IsMatch(member, @"(?<![\w.])80(?![\d_])");

    // P1-56: FailSummary's fallback line keeps raw line endings off the line through one named guard,
    // FallbackLineEndings, and through nothing else: no SummaryEscape or CliInputsSummary.Escape (the line is already
    // escaped, P1-53), no .Replace or .ReplaceLineEndings of its own; the guard is the one text below. "" when it holds.
    // P1-59: the guard is read whitespace-tolerant only (a reflowed declaration passes); an equivalent rewrite (a block
    // body, a renamed parameter, a named argument) is flagged on purpose: the guard's text is pinned (self-test).
    const string FailSummarySeamSignature = "static string FailSummary(IReadOnlyList<string> failed, Func<IReadOnlyList<string>, string> summaryLine)";
    const string FallbackGuardText = "static string FallbackLineEndings(string text) => text.ReplaceLineEndings(\"%0A\");";
    static string FallbackEscapeProblems(string source)
    {
        var text = source.ReplaceLineEndings("\n");
        var body = MemberBody(StripCode(text), FailSummarySeamSignature);
        if (body is null) return "no FailSummary seam block";
        var guards = System.Text.RegularExpressions.Regex.Matches(body, @"\bFallbackLineEndings\s*\(").Count;
        var own = System.Text.RegularExpressions.Regex.IsMatch(body, @"\.\s*Replace(?:LineEndings)?\s*\(|\bSummaryEscape\s*\(|\bEscape\s*\(");
        var flat = string.Concat(DeadlineSourceScan.CommentsBlanked(text).Where(c => !char.IsWhiteSpace(c)));
        var declared = CountOf(flat, string.Concat(FallbackGuardText.Where(c => !char.IsWhiteSpace(c))));
        return (guards == 1 ? "" : N(guards) + " FallbackLineEndings( calls in FailSummary, not one; ")
            + (own ? "an escape of its own in FailSummary (Replace, ReplaceLineEndings, SummaryEscape or Escape); " : "")
            + (declared == 1 ? "" : N(declared) + " declarations of the guard as FallbackGuardText states it, not one");
    }

    // ---- P1-45: the step-wide FAIL summary line and the runtime warning's level and place ----
    // (a) Static, on the comment- and literal-stripped tests/cli/Program.cs: its Check records every FAIL name of the
    // step in failedNames, and the step-wide summary line is printed exactly once, from the finally block, so a
    // harness error (or a test that throws) still prints it. A print named only in a comment is no print.
    static string[] StepSummaryProblems(string source)
    {
        var code = StripCode(source.ReplaceLineEndings("\n"));
        var problems = new List<string>();
        var checkBody = MemberBody(code, "void Check(");
        if (checkBody is null) problems.Add("the Check function was not found");
        else if (!System.Text.RegularExpressions.Regex.IsMatch(checkBody, @"\bfailedNames\s*\.\s*Add\s*\(\s*name\s*\)")) problems.Add("Check does not record the FAIL name in failedNames");
        var prints = System.Text.RegularExpressions.Regex.Matches(code, @"Console\s*\.\s*WriteLine\s*\(\s*CliInputsSummary\s*\.\s*Line\s*\(\s*failedNames\s*\)\s*\)");
        if (prints.Count != 1) problems.Add("the step-wide summary line is printed " + N(prints.Count) + " times, not once");
        else
        {
            // P1-47: the LAST '} finally {' is the step's own (an earlier one is a nested cleanup), and the print must sit
            // inside that final block, between its '{' and the matching '}'.
            var finallies = System.Text.RegularExpressions.Regex.Matches(code, @"\}\s*finally\s*\{");
            if (finallies.Count == 0) problems.Add("no finally block was found");
            else
            {
                var last = finallies[^1];
                var open = last.Index + last.Length - 1;
                var close = -1;
                for (int k = open, depth = 0; k < code.Length; k++)
                {
                    if (code[k] == '{') depth++;
                    else if (code[k] == '}' && --depth == 0) { close = k; break; }
                }
                if (prints[0].Index < open) problems.Add("the step-wide summary line is printed before the final finally block");
                else if (close < 0 || prints[0].Index > close) problems.Add("the step-wide summary line is printed after the final finally block closes");
            }
        }
        return problems.ToArray();
    }

    // (b) Static, on this file: the Windows runtime annotation is written exactly once, from VisibilitySelfTest, which
    // RunSteps calls before it checks or prints anything else; and no ::notice:: line is left anywhere (that budget is
    // spent by the other gates of the same step).
    static string[] RuntimeWarningProblems(string source)
    {
        var code = StripCode(source.ReplaceLineEndings("\n"));
        var problems = new List<string>();
        const string Written = @"Console\s*\.\s*WriteLine\s*\(\s*notice\s*\)";
        var writes = System.Text.RegularExpressions.Regex.Matches(code, Written).Count;
        if (writes != 1) problems.Add("the runtime warning is written " + N(writes) + " times, not once");
        var visibility = MemberBody(code, "static void VisibilitySelfTest(");
        if (visibility is null) problems.Add("VisibilitySelfTest was not found");
        else if (!System.Text.RegularExpressions.Regex.IsMatch(visibility, Written)) problems.Add("VisibilitySelfTest does not write the runtime warning");
        var steps = MemberBody(code, "static void RunSteps(");
        if (steps is null) problems.Add("RunSteps was not found");
        else
        {
            var call = steps.IndexOf("VisibilitySelfTest(", StringComparison.Ordinal);
            if (call < 0) problems.Add("RunSteps does not call VisibilitySelfTest");
            else if (System.Text.RegularExpressions.Regex.IsMatch(steps[..call], @"Console\s*\.\s*Write|SelfTest\(|Problems\(")) problems.Add("RunSteps checks or prints something before VisibilitySelfTest");
        }
        if (DeadlineSourceScan.CommentsBlanked(source).Contains("::" + "notice::", StringComparison.Ordinal)) problems.Add("a " + "::" + "notice:: line is left in the file");
        return problems.ToArray();
    }

    // P1-43: echoes the format an interpolation hole passes (the compiler's reading of a hole like {x::}).
    sealed class EchoFormat : IFormattable
    {
        public string ToString(string? format, IFormatProvider? formatProvider) => "[" + (format ?? "no format") + "]";
        public override string ToString() => "[no format]";
    }

    static void VisibilitySelfTest(string root, Action<bool, string, string> check)
    {
        // P1-49: first, so a changed CliInputsSummary prefix reds by this name before any summary self-test reads it.
        LiveRetitleCheck(CliInputsSummary.Line, check);
        // P1-51: the stated tie, after the live check (which names a changed title first).
        check(string.Equals(RetitledPrefix, CliInputsSummary.Title, StringComparison.Ordinal),
            "P1-51 Retitled: RetitledPrefix is CliInputsSummary.Title", RetitledPrefix + " | " + CliInputsSummary.Title);
        var names = Enumerable.Range(1, 12).Select(k => "P1-43 synthetic failure " + N(k)).ToList();
        names[3] = "P1-43 synthetic failure 4 with a ';' and a '|'";
        names[7] = "P1-43 synthetic failure 8\nsecond line 100%";
        var summary = FailSummary(names);
        var escaped = names.Select(name => name.Replace("%", "%25", StringComparison.Ordinal).Replace("\r", "%0D", StringComparison.Ordinal).Replace("\n", "%0A", StringComparison.Ordinal)).ToArray();
        var positions = escaped.Select((name, k) => summary.IndexOf("#" + N(k + 1) + " " + name, StringComparison.Ordinal)).ToArray();
        check(summary.StartsWith("::warning::" + SummaryTitle + ": 12 FAIL: ", StringComparison.Ordinal) && !summary.Contains('\n') && !summary.Contains('\r')
            && positions.All(at => at > 0) && positions.Zip(positions.Skip(1)).All(pair => pair.First < pair.Second),
            "P1-43 summary self-test: 12 FAIL names (more than the 10 error annotations a step shows) are listed in order on one ::warning:: line, % CR LF escaped",
            summary.Replace("\n", "<LF>", StringComparison.Ordinal).Replace("\r", "<CR>", StringComparison.Ordinal));
        check(FailSummary(Array.Empty<string>()) == SummaryTitle + ": 0 FAIL", "P1-43 summary self-test: no failure is one plain line (no annotation)", FailSummary(Array.Empty<string>()));
        var calls = new List<string>();
        var failed = new List<string>();
        var collecting = Collecting((condition, name, detail) => calls.Add((condition ? "PASS " : "FAIL ") + name + " | " + detail), failed);
        collecting(true, "a", "1");
        collecting(false, "b", "2");
        collecting(false, "c", "");
        check(calls.SequenceEqual(new[] { "PASS a | 1", "FAIL b | 2", "FAIL c | " }) && failed.SequenceEqual(new[] { "b", "c" }),
            "P1-43 summary self-test: the collecting check passes every call on unchanged and records the FAIL names in order",
            string.Join(", ", calls) + " ; failed " + string.Join(", ", failed));

        var framework = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription;
        var os = System.Runtime.InteropServices.RuntimeInformation.OSDescription;
        // P1-45: written here, the first thing RunSteps does, and as a ::warning:: (reason under (b) below).
        if (OperatingSystem.IsWindows() && RuntimeNotice(framework, os) is { } notice) Console.WriteLine(notice);
        var same = RuntimeNotice(WindowsMeasuredRuntime, "Microsoft " + WindowsMeasuredOs);
        var newer = RuntimeNotice(".NET 8.0.99", "Microsoft " + WindowsMeasuredOs);
        var otherOs = RuntimeNotice(WindowsMeasuredRuntime, "Microsoft Windows 10.0.20348");
        check(same is null && newer is { } n && n.StartsWith("::warning::", StringComparison.Ordinal) && n.Contains(WindowsMeasured, StringComparison.Ordinal) && n.Contains(".NET 8.0.99", StringComparison.Ordinal)
            && otherOs is { } o && o.StartsWith("::warning::", StringComparison.Ordinal) && o.Contains("10.0.20348", StringComparison.Ordinal),
            "P1-43 runtime self-test: the measured runtime and OS give no annotation; a different runtime or OS is a named ::warning:: naming both (P1-45 level)",
            (same ?? "null") + " ; " + (newer ?? "null") + " ; " + (otherOs ?? "null"));
        var selfPath = Path.Combine(root, "tests", "cli", "RevitCommandDeadlineTests.cs");
        var self = File.Exists(selfPath) ? File.ReadAllText(selfPath) : "";
        int Occurrences(string text) { var count = 0; for (var at = self.IndexOf(text, StringComparison.Ordinal); at >= 0; at = self.IndexOf(text, at + 1, StringComparison.Ordinal)) count++; return count; }
        check(self.Length > 0 && Occurrences(WindowsMeasuredRuntime) == 1 && Occurrences(WindowsMeasuredOs) == 1 && Occurrences(WindowsMeasuredRun) == 1,
            "P1-43 runtime self-test: the Windows measured runtime, OS and run each appear once in this file (their declaration)",
            selfPath + ": " + N(Occurrences(WindowsMeasuredRuntime)) + "/" + N(Occurrences(WindowsMeasuredOs)) + "/" + N(Occurrences(WindowsMeasuredRun)) + "; this run " + framework + ", " + os);

        // ---- P1-45 (a): one step-wide FAIL summary line ----
        // The summary above lists the FAIL names of these deadline tests only; the cli-inputs step runs many more test
        // files, whose ::error:: FAIL lines are hidden after the tenth just the same. tests/cli/Program.cs collects
        // every FAIL name its Check reports and prints one step-wide summary line through CliInputsSummary.Line from
        // its finally block, so a harness error still prints it.
        var programPath = Path.Combine(root, "tests", "cli", "Program.cs");
        var program = File.Exists(programPath) ? File.ReadAllText(programPath) : "";
        var stepProblems = program.Length == 0 ? new[] { "not read" } : StepSummaryProblems(program);
        check(stepProblems.Length == 0,
            "P1-45 static: tests/cli/Program.cs records every FAIL name of the step and prints one step-wide summary line from its finally block",
            programPath + ": " + string.Join("; ", stepProblems));
        const string CleanProgram = "int passed=0, failed=0;\nvar failedNames=new List<string>();\n"
            + "void Check(bool condition,string name,string detail=\"\") {\n    if(condition) { Console.WriteLine(\"PASS \"+name); passed++; return; }\n"
            + "    Console.WriteLine(\"::error::cli-inputs FAIL \"+name+(detail.Length>0?\" | \"+detail:\"\"));\n    failedNames.Add(name);\n    failed++;\n}\n"
            + "try {\n    Check(true,\"a\");\n    // Console.WriteLine(CliInputsSummary.Line(failedNames));\n"
            + "} catch(Exception exception) {\n    Console.WriteLine(\"::error::cli-inputs harness error: \"+exception.Message);\n"
            + "} finally {\n    Console.WriteLine(CliInputsSummary.Line(failedNames));\n}\n";
        const string StepPrint = "Console.WriteLine(CliInputsSummary.Line(failedNames));";
        check(StepSummaryProblems(CleanProgram).Length == 0,
            "P1-45 step summary mutation self-test: a Check recording every FAIL name and one summary line printed from the finally block pass (a print named only in a comment is no print)",
            string.Join("; ", StepSummaryProblems(CleanProgram)));
        var stepMutants = new (string Label, string Source)[]
        {
            ("a Check that does not record the FAIL name", CleanProgram.Replace("    failedNames.Add(name);\n", "", StringComparison.Ordinal)),
            ("the summary line printed twice", CleanProgram.Replace("} finally {\n    " + StepPrint, "} finally {\n    " + StepPrint + "\n    " + StepPrint, StringComparison.Ordinal)),
            ("the summary line printed before the finally block", CleanProgram.Replace("} finally {\n    " + StepPrint + "\n}", "    " + StepPrint + "\n} finally {\n}", StringComparison.Ordinal)),
            ("the summary line named only in a comment", CleanProgram.Replace("} finally {\n    " + StepPrint + "\n}", "} finally {\n}", StringComparison.Ordinal)),
            ("no finally block at all", CleanProgram.Replace("} finally {\n    " + StepPrint + "\n}", "}\n" + StepPrint, StringComparison.Ordinal)),
            // P1-47: the pin reads the LAST '} finally {' and wants the print inside that final block.
            ("two finally blocks, the summary line printed from the first only", CleanProgram + "try {\n    Check(true,\"b\");\n} finally {\n    Cleanup();\n}\n"),
            ("the summary line printed after the final block closes", CleanProgram.Replace("} finally {\n    " + StepPrint + "\n}", "} finally {\n}\n" + StepPrint, StringComparison.Ordinal)),
        };
        foreach (var (label, source) in stepMutants)
            check(source != CleanProgram && StepSummaryProblems(source).Length > 0, "P1-45 step summary mutation self-test: " + label + " is flagged", "no problem flagged");
        // P1-47: an earlier try/finally (a nested helper's cleanup) before the step's own one is fine when the print sits
        // in the last, final block.
        var earlierFinally = "try {\n    Prepare();\n} finally {\n    Release();\n}\n" + CleanProgram;
        check(StepSummaryProblems(earlierFinally).Length == 0,
            "P1-47 step summary mutation self-test: an earlier finally block before the final one that prints the summary line passes",
            string.Join("; ", StepSummaryProblems(earlierFinally)));

        var stepNames = Enumerable.Range(1, 12).Select(k => "P1-45 synthetic step failure " + N(k)).ToList();
        stepNames[5] = "P1-45 synthetic step failure 6 with a '%' and a\nsecond line";
        var stepLine = CliInputsSummary.Line(stepNames);
        check(stepLine.StartsWith("::warning::" + CliInputsSummary.Title + ": 12 FAIL: #1 ", StringComparison.Ordinal) && !stepLine.Contains('\n') && !stepLine.Contains('\r')
            && stepLine.Contains("#6 P1-45 synthetic step failure 6 with a '%25' and a%0Asecond line", StringComparison.Ordinal)
            && stepLine.IndexOf("#1 ", StringComparison.Ordinal) < stepLine.IndexOf("#12 ", StringComparison.Ordinal),
            "P1-45 step summary: every FAIL name of the step is listed in order on one ::warning:: line, % CR LF escaped",
            stepLine.Replace("\n", "<LF>", StringComparison.Ordinal).Replace("\r", "<CR>", StringComparison.Ordinal));
        check(CliInputsSummary.Line(Array.Empty<string>()) == CliInputsSummary.Title + ": 0 FAIL",
            "P1-45 step summary: no failure is one plain line (no annotation)", CliInputsSummary.Line(Array.Empty<string>()));
        var longNames = Enumerable.Range(1, 400).Select(k => "P1-45 synthetic long step failure " + N(k) + new string('x', 40)).ToList();
        var longLine = CliInputsSummary.Line(longNames);
        check(longLine.Length <= CliInputsSummary.Cap + 200 && !longLine.Contains('\n')
            && longLine.StartsWith("::warning::" + CliInputsSummary.Title + ": 400 FAIL: #1 ", StringComparison.Ordinal) && longLine.EndsWith(" more", StringComparison.Ordinal),
            "P1-45 step summary: a list past one annotation's length keeps the count and the first names and ends with the number left out",
            N(longLine.Length) + " chars; tail " + longLine[Math.Max(0, longLine.Length - 60)..]);
        // P1-47: the exact count left out. Each of these items is "; #k P1-45 synthetic long step failure k" + 40 'x'
        // (#1 without "; "); #1..#36 fill 2932 of the 3000-char cap and #37 would pass it, so 364 are left out.
        var shownTail = "#36 P1-45 synthetic long step failure 36" + new string('x', 40);
        check(longLine.EndsWith(shownTail + "; +364 more", StringComparison.Ordinal) && !longLine.Contains("#37 ", StringComparison.Ordinal)
            && longLine.Length == ("::warning::" + CliInputsSummary.Title + ": 400 FAIL: ").Length + 2932 + "; +364 more".Length,
            "P1-47 step summary: the cap self-test pins the exact '; +364 more' count (#1..#36 listed, 2932 of the 3000-char cap)",
            N(longLine.Length) + " chars; tail " + longLine[Math.Max(0, longLine.Length - 80)..]);

        // P1-47: P1-43's FailSummary shares CliInputsSummary.Line's escape and cap (its own title in place of the step's),
        // so a long deadline FAIL list is cut the same way.
        // P1-49: read through RetitleOutcome, so a changed prefix fails this check instead of throwing out of the self-test.
        var deadlineLong = FailSummary(longNames);
        check("returned " + deadlineLong == RetitleOutcome(longLine) && deadlineLong.StartsWith("::warning::" + SummaryTitle + ": 400 FAIL: #1 ", StringComparison.Ordinal)
            && deadlineLong.EndsWith("; +364 more", StringComparison.Ordinal) && "returned " + FailSummary(stepNames) == RetitleOutcome(stepLine)
            && FailSummary(Array.Empty<string>()) == SummaryTitle + ": 0 FAIL",
            "P1-47 summary self-test: P1-43 FailSummary is CliInputsSummary.Line under its own title (same % CR LF escape, same cap and '; +N more')",
            N(deadlineLong.Length) + " chars; tail " + deadlineLong[Math.Max(0, deadlineLong.Length - 60)..]);

        // P1-49: Retitled throws a named problem for a line without the 'cli-inputs step' prefix (a changed title, another
        // annotation level, another case) instead of passing it on unchanged under the wrong title.
        var retitleMutants = new[] { "::warning::cli-inputs steps: 1 FAIL: #1 a", "cli-inputs stage: 0 FAIL", "::error::cli-inputs step: 1 FAIL: #1 a", "::warning::CLI-inputs step: 1 FAIL: #1 a", "" };
        var retitleOutcomes = retitleMutants.Select(RetitleOutcome).ToArray();
        check(retitleOutcomes.All(outcome => outcome.StartsWith("threw ", StringComparison.Ordinal) && outcome.Contains("'cli-inputs step' prefix", StringComparison.Ordinal)),
            "P1-49 Retitled self-test: a line without the 'cli-inputs step' prefix (changed title, other level, other case, empty) throws a named problem, not passed on unchanged",
            string.Join(" | ", retitleOutcomes));

        // P1-51: the changed-title mutant planted once through the P1-49 live check: it reds by that check's name (and
        // nothing else), recorded by a collecting check that prints nothing.
        var planted = new List<string>();
        LiveRetitleCheck(ChangedTitleLine, Collecting((_, _, _) => { }, planted));
        check(planted.SequenceEqual(new[] { LiveRetitleName }),
            "P1-51 planted self-test: the changed-title mutant (CliInputsSummary.Line under 'cli-inputs stage') reds the P1-49 live check by its name",
            N(planted.Count) + " FAIL: " + string.Join(" ; ", planted));
        // P1-51: FailSummary's fallback line on the same mutant, through the seam: one ::warning:: line with the FAIL
        // count and the named problem quoting the line, for a FAIL list and for 0 FAIL; it never throws.
        const string ProblemHead = "Retitled: the line does not start with the 'cli-inputs step' prefix ('::warning::cli-inputs step: ' or 'cli-inputs step: '): ";
        var fallbackList = FailSummary(new[] { "a", "b" }, ChangedTitleLine);
        var fallbackNone = FailSummary(Array.Empty<string>(), ChangedTitleLine);
        check(fallbackList == "::warning::" + SummaryTitle + ": 2 FAIL, not listed: " + ProblemHead + "::warning::cli-inputs stage: 2 FAIL: #1 a; #2 b"
            && fallbackNone == "::warning::" + SummaryTitle + ": 0 FAIL, not listed: " + ProblemHead + "cli-inputs stage: 0 FAIL",
            "P1-51 summary self-test: FailSummary on a changed-title line is the fallback '::warning::<title>: N FAIL, not listed: <problem>' (a FAIL list and 0 FAIL)",
            fallbackList + " | " + fallbackNone);
        // P1-51: RetitleProblem quotes at most the line's first 80 characters, then '...': an 80-character line whole, an
        // 81- or 100-character one cut at 80; the fallback line carries the cut quote.
        string Quoted(int length) => "cli-inputs stage: " + new string('y', length - "cli-inputs stage: ".Length);
        var (line80, line81, line100) = (Quoted(RetitleQuoteChars), Quoted(RetitleQuoteChars + 1), Quoted(100));
        var cutFallback = FailSummary(new[] { "a" }, _ => line100);
        check(RetitleProblem(line80) == ProblemHead + line80 && RetitleProblem(line81) == ProblemHead + line81[..RetitleQuoteChars] + "..."
            && RetitleProblem(line100) == ProblemHead + line100[..RetitleQuoteChars] + "..." && RetitleProblem("") == ProblemHead
            && cutFallback == "::warning::" + SummaryTitle + ": 1 FAIL, not listed: " + ProblemHead + line100[..RetitleQuoteChars] + "...",
            "P1-51 Retitled self-test: RetitleProblem quotes a line of 80 characters whole and cuts a longer one at 80 with '...' (also in the fallback line)",
            (RetitleProblem(line81) ?? "null") + " | " + cutFallback);
        // P1-53: the fallback line escapes once: CliInputsSummary.Line has already escaped a FAIL name's '%' to %25, so
        // the quoted line keeps it as %25 (not %2525); a raw line ending a seam line carries is still kept off the line.
        var percentFallback = FailSummary(new[] { "100%" }, ChangedTitleLine);
        var endingFallback = FailSummary(new[] { "a" }, _ => "cli-inputs stage: a\r\nb\nc");
        check(percentFallback == "::warning::" + SummaryTitle + ": 1 FAIL, not listed: " + ProblemHead + "::warning::cli-inputs stage: 1 FAIL: #1 100%25"
            && !percentFallback.Contains("%2525", StringComparison.Ordinal)
            && endingFallback == "::warning::" + SummaryTitle + ": 1 FAIL, not listed: " + ProblemHead + "cli-inputs stage: a%0Ab%0Ac",
            "P1-53 summary self-test: FailSummary's fallback line does not escape the already-escaped line again (a '%' FAIL name shows as <pct>25, not <pct>2525) and keeps raw line endings off the line",
            // P1-59: the detail shows the escapes as text (AnnotationSafe), not as the line breaks an annotation
            // decodes.
            // P1-62: the name writes its escapes in the same <pct> notation (NameProblems).
            AnnotationSafe(percentFallback + " | " + endingFallback.Replace("\n", "<LF>", StringComparison.Ordinal).Replace("\r", "<CR>", StringComparison.Ordinal)));
        // P1-53: stated pins on this file's and DeadlineSourceScan.cs's comment lines (so a check's own literal is never
        // read as the statement): the header has a P1-51 line, the comment over RetitledPrefix names the authoritative
        // tie, the MaskPasses comment states its scope, and the cut is the named RetitleQuoteChars.
        var scanPath = Path.Combine(root, "tests", "cli", "DeadlineSourceScan.cs");
        var scanSource = File.Exists(scanPath) ? File.ReadAllText(scanPath) : "";
        var statedProblems = self.Length == 0 || scanSource.Length == 0 ? "not read" : StatedCommentProblems(self, scanSource);
        check(statedProblems.Length == 0,
            "P1-53 stated pins: the header P1-51 line, the RetitledPrefix authority, the MaskPasses scope and the named RetitleQuoteChars cut",
            statedProblems);

        // P1-56: the RetitleQuoteChars cut never ends inside a %XX escape: CliInputsSummary.Line has escaped every '%' of
        // the line, so a '%' among the last two quoted characters starts an escape the cut would split ('...%2' or
        // '...%'); the cut backs off before that '%'. A whole escape just before the cut, or one starting at the cut, is
        // not touched.
        string EscapeAt(int at) => "cli-inputs stage: " + new string('y', at - "cli-inputs stage: ".Length) + "%25" + new string('z', 30);
        var (splitTwo, splitOne, wholeBefore, atCut) = (EscapeAt(RetitleQuoteChars - 2), EscapeAt(RetitleQuoteChars - 1), EscapeAt(RetitleQuoteChars - 3), EscapeAt(RetitleQuoteChars));
        var splitFallback = FailSummary(new[] { "a" }, _ => splitTwo);
        check(RetitleProblem(splitTwo) == ProblemHead + splitTwo[..(RetitleQuoteChars - 2)] + "..."
            && RetitleProblem(splitOne) == ProblemHead + splitOne[..(RetitleQuoteChars - 1)] + "..."
            && RetitleProblem(wholeBefore) == ProblemHead + wholeBefore[..RetitleQuoteChars] + "..." && wholeBefore[..RetitleQuoteChars].EndsWith("%25", StringComparison.Ordinal)
            && RetitleProblem(atCut) == ProblemHead + atCut[..RetitleQuoteChars] + "..." && !atCut[..RetitleQuoteChars].Contains('%')
            && splitFallback == "::warning::" + SummaryTitle + ": 1 FAIL, not listed: " + ProblemHead + splitTwo[..(RetitleQuoteChars - 2)] + "...",
            "P1-56 Retitled self-test: the RetitleQuoteChars cut does not end inside a %XX escape (a cut after %2 or after % backs off before the %; a whole escape before the cut or one at it is kept)",
            AnnotationSafe((RetitleProblem(splitTwo) ?? "null") + " | " + (RetitleProblem(splitOne) ?? "null") + " | " + splitFallback));

        // P1-56: the fallback's line-ending guard beside SummaryEscape: on a text without '%' and CR the two agree
        // (an LF is %0A either way); a '%' is left as CliInputsSummary.Line escaped it (SummaryEscape would make %2525)
        // and a CRLF is one %0A (SummaryEscape: %0D%0A), the stated difference. Pinned statically by
        // FallbackEscapeProblems: the guard is one named helper, and FailSummary escapes through nothing else.
        var plainLf = FailSummary(new[] { "a" }, _ => "cli-inputs stage: a\nb");
        var crLf = FailSummary(new[] { "a" }, _ => "cli-inputs stage: a\r\nb");
        check(plainLf == "::warning::" + SummaryTitle + ": 1 FAIL, not listed: " + SummaryEscape(ProblemHead + "cli-inputs stage: a\nb")
            && crLf == "::warning::" + SummaryTitle + ": 1 FAIL, not listed: " + ProblemHead + "cli-inputs stage: a%0Ab"
            && SummaryEscape("a\r\nb") == "a%0D%0Ab" && percentFallback.EndsWith("100%25", StringComparison.Ordinal),
            "P1-56 summary self-test: FailSummary's fallback guard agrees with SummaryEscape on a text without '%' and CR, and differs as stated on '%' (kept) and CRLF (one <pct>0A)",
            AnnotationSafe(plainLf + " | " + crLf));
        var fallbackProblems = self.Length == 0 ? "not read" : FallbackEscapeProblems(self);
        check(fallbackProblems.Length == 0,
            "P1-56 static: FailSummary's fallback keeps line endings off the line through the one FallbackLineEndings guard and escapes through nothing else",
            fallbackProblems);
        var fallbackMutants = new (string Label, string Source)[]
        {
            ("the fallback escaped again with SummaryEscape", self.Replace("FallbackLineEndings(problem)", "SummaryEscape(problem)", StringComparison.Ordinal)),
            ("the guard dropped", self.Replace("FallbackLineEndings(problem)", "problem", StringComparison.Ordinal)),
            ("an own .Replace( in place of the guard", self.Replace("FallbackLineEndings(problem)", "problem.Replace(\"\\n\", \"%0A\")", StringComparison.Ordinal)),
            ("the guard made CliInputsSummary.Escape", self.Replace("=> text.ReplaceLineEndings(\"%0A\");", "=> CliInputsSummary.Escape(text);", StringComparison.Ordinal)),
        };
        foreach (var (label, source) in fallbackMutants)
            check(source != self && FallbackEscapeProblems(source).Length > 0, "P1-56 fallback escape mutation self-test: " + label + " is flagged", "no problem flagged");

        // P1-56: StatedCommentProblems reads RetitleProblem's whole member (its block, or an expression body through the
        // first ';' at bracket depth 0), not the text up to its first ';': a block-bodied copy whose first statement
        // does not name the cut, and an expression body with a ';' inside a lambda block before the cut, still read.
        const string StatedScan = "    // the CommentsBlanked and CodeMask callers; the difference reading\n    [ThreadStatic] static int maskPasses;\n";
        static string StatedSelf(string member) => "//   P1-51: x\nclass T\n{\n    // LiveRetitleName is authoritative\n    const string RetitledPrefix = \"cli-inputs step\";\n    const int RetitleQuoteChars = 80;\n" + member + "}\n";
        var statedCopies = new (string Label, string Member, bool Holds)[]
        {
            ("an expression-bodied copy", "    static string? RetitleProblem(string line) =>\n        line.Length > RetitleQuoteChars ? line[..RetitleQuoteChars] + \"...\" : line;\n", true),
            ("a block-bodied copy", "    static string? RetitleProblem(string line)\n    {\n        var head = \"x\";\n        return line.Length > RetitleQuoteChars ? head + line[..RetitleQuoteChars] : line;\n    }\n", true),
            ("an expression body with a ';' in a lambda block first", "    static string? RetitleProblem(string line) =>\n        Cut(line, x => { var y = x; return y; }, RetitleQuoteChars);\n", true),
            ("a block-bodied copy cutting at 80", "    static string? RetitleProblem(string line)\n    {\n        var head = \"x\";\n        return line.Length > 80 ? head + line[..80] : line;\n    }\n", false),
            ("an expression-bodied copy cutting at 80", "    static string? RetitleProblem(string line) =>\n        line.Length > 80 ? line[..80] + \"...\" : line;\n", false),
        };
        foreach (var (label, member, holds) in statedCopies)
        {
            var found = StatedCommentProblems(StatedSelf(member), StatedScan);
            check(holds ? found.Length == 0 : found.Contains("RetitleQuoteChars", StringComparison.Ordinal),
                "P1-56 stated self-test: StatedCommentProblems reads RetitleProblem's whole member on " + label + (holds ? " (holds)" : " (flagged)"), found);
        }

        // P1-56: the file header has the P1-52, P1-53 and P1-56 lines (a line after the header is not one).
        var headerProblems = self.Length == 0 ? "not read" : HeaderLineProblems(self, "P1-52", "P1-53", "P1-56");
        check(headerProblems.Length == 0 && HeaderLineProblems("//   P1-52: x\nclass T { }\n", "P1-52").Length == 0
            && HeaderLineProblems("class T { }\n//   P1-52: x\n", "P1-52").Length > 0,
            "P1-56 stated pins: the file header has '//   P1-52: ', '//   P1-53: ' and '//   P1-56: ' lines (a line after the header is not one)",
            headerProblems);

        // ---- P1-59: retitle escape follow-ups ----
        // QuoteCut cuts at the named RetitleQuoteChars (read whole with MemberText, no hard-coded 80, as RetitleProblem is
        // read) and the comment over it states its assumption on every '%'; an 80 planted in this file's QuoteCut, and in
        // copies (block or expression body), is flagged.
        var cutProblems = self.Length == 0 ? "not read" : QuoteCutProblems(self);
        check(cutProblems.Length == 0,
            "P1-59 stated pins: QuoteCut cuts at the named RetitleQuoteChars (no hard-coded 80) and the comment over it states its every-percent-starts-an-escape assumption",
            cutProblems);
        var plantedCuts = new (string Label, string Source)[]
        {
            ("80 as the cut", self.Replace("var cut = RetitleQuoteChars;", "var cut = 80;", StringComparison.Ordinal)),
            ("80 in the back-off index", self.Replace("if (line[RetitleQuoteChars - back] == '%') cut = RetitleQuoteChars - back;", "if (line[80 - back] == '%') cut = 80 - back;", StringComparison.Ordinal)),
        };
        foreach (var (cutLabel, cutSource) in plantedCuts)
            check(cutSource != self && QuoteCutProblems(cutSource).Contains("RetitleQuoteChars", StringComparison.Ordinal),
                "P1-59 planted self-test: a hard-coded 80 in this file's QuoteCut (" + cutLabel + ") is flagged", "no problem flagged");
        static string CutSelf(string member, bool stated) => "class T\n{\n" + (stated ? "    // QuoteCut " + QuoteCutAssumption + ".\n" : "") + member + "}\n";
        var cutCopies = new (string Label, string Member, bool Holds)[]
        {
            ("a block-bodied copy (an 80 only in a literal)", "    static int QuoteCut(string line)\n    {\n        var why = \"80\";\n        return line.Length <= RetitleQuoteChars ? line.Length : RetitleQuoteChars;\n    }\n", true),
            ("an expression-bodied copy", "    static int QuoteCut(string line) =>\n        Math.Min(line.Length, RetitleQuoteChars);\n", true),
            ("a block-bodied copy cutting at 80", "    static int QuoteCut(string line)\n    {\n        if (line.Length <= RetitleQuoteChars) return line.Length;\n        var cut = 80;\n        return line[cut - 1] == 'x' ? cut - 1 : cut;\n    }\n", false),
            ("an expression-bodied copy cutting at 80", "    static int QuoteCut(string line) =>\n        Math.Min(line.Length, 80);\n", false),
        };
        foreach (var (cutLabel, cutMember, cutHolds) in cutCopies)
        {
            var cutFound = QuoteCutProblems(CutSelf(cutMember, true));
            check(cutHolds ? cutFound.Length == 0 : cutFound.Contains("RetitleQuoteChars", StringComparison.Ordinal),
                "P1-59 stated self-test: QuoteCutProblems reads QuoteCut's whole member on " + cutLabel + (cutHolds ? " (holds)" : " (flagged)"), cutFound);
        }
        var unstatedCut = QuoteCutProblems(CutSelf(cutCopies[0].Member, false));
        check(unstatedCut.Contains("does not state", StringComparison.Ordinal) && !unstatedCut.Contains("RetitleQuoteChars", StringComparison.Ordinal),
            "P1-59 stated self-test: a QuoteCut copy without the stated assumption over it is flagged for that alone", unstatedCut);

        // The assumption on a raw line (a seam line that was never escaped): a '%' that starts no escape among the last two
        // quoted characters still backs the cut off, so the quote is at most two characters shorter; nothing else changes.
        string RawPercentAt(int at, string after) => "cli-inputs stage: " + new string('y', at - "cli-inputs stage: ".Length) + "%" + after + new string('z', 30);
        var (rawOne, rawTwo) = (RawPercentAt(RetitleQuoteChars - 1, "q"), RawPercentAt(RetitleQuoteChars - 2, "qq"));
        check(QuoteCut(rawOne) == RetitleQuoteChars - 1 && QuoteCut(rawTwo) == RetitleQuoteChars - 2
            && RetitleProblem(rawOne) == ProblemHead + rawOne[..(RetitleQuoteChars - 1)] + "..." && RetitleProblem(rawTwo) == ProblemHead + rawTwo[..(RetitleQuoteChars - 2)] + "...",
            "P1-59 Retitled self-test: on a raw line a percent sign that starts no escape among the last two quoted characters still backs the cut off (the stated assumption; at most two characters fewer)",
            AnnotationSafe(N(QuoteCut(rawOne)) + "/" + N(QuoteCut(rawTwo)) + " | " + (RetitleProblem(rawOne) ?? "null")));

        // MemberText counts brackets on the stripped code, where a stray bracket inside an interpolated hole (in a char or
        // string literal there, or in the hole's format clause) is gone: StripCode keeps a hole's code, reduces its literals
        // to their quotes and drops its format text, so the depth stays balanced and an expression body ends at its own
        // ';'. On the unstripped text the same member never closes ("").
        const string HoleMember = "    static string? RetitleProblem(string line) =>\n        $\"{(line[0] == '(' ? \"[\" : \"]\")}{line:[}\" + line[..RetitleQuoteChars];\n";
        var holeText = MemberText(StripCode(HoleMember), "static string? RetitleProblem(");
        var holeStated = StatedCommentProblems(StatedSelf(HoleMember), StatedScan);
        var holeEighty = StatedCommentProblems(StatedSelf(HoleMember.Replace("RetitleQuoteChars", "80", StringComparison.Ordinal)), StatedScan);
        check(holeText.StartsWith("static string? RetitleProblem(", StringComparison.Ordinal) && holeText.EndsWith("line[..RetitleQuoteChars]", StringComparison.Ordinal)
            && MemberText(HoleMember, "static string? RetitleProblem(").Length == 0 && holeStated.Length == 0 && holeEighty.Contains("RetitleQuoteChars", StringComparison.Ordinal),
            "P1-59 MemberText self-test: a stray bracket inside an interpolated hole (char and string literals, a format clause) leaves the bracket depth balanced on the stripped code; the copy holds and its 80 twin is flagged",
            holeText + " | " + holeStated + " | " + holeEighty);

        // The guard's other difference from SummaryEscape: ReplaceLineEndings also reads NEL, LS, PS and FF as line
        // endings, each one %0A, which SummaryEscape (% CR LF) leaves as they are; stated over FallbackLineEndings.
        const string OtherEndings = "a\u0085b\u2028c\u2029d\fe";
        var otherFallback = FailSummary(new[] { "a" }, _ => "cli-inputs stage: " + OtherEndings);
        var endingsStated = CommentOver(self, "static string FallbackLineEndings(").Contains(FallbackEndingsNote, StringComparison.Ordinal);
        check(FallbackLineEndings(OtherEndings) == "a%0Ab%0Ac%0Ad%0Ae" && SummaryEscape(OtherEndings) == OtherEndings
            && otherFallback == "::warning::" + SummaryTitle + ": 1 FAIL, not listed: " + ProblemHead + "cli-inputs stage: a%0Ab%0Ac%0Ad%0Ae" && endingsStated,
            "P1-59 summary self-test: FailSummary's fallback guard makes NEL, LS, PS and FF one line ending each, which SummaryEscape leaves as they are (stated over FallbackLineEndings)",
            AnnotationSafe(FallbackLineEndings(OtherEndings) + " | stated " + (endingsStated ? "yes" : "no")));

        // FallbackEscapeProblems reads the guard whitespace-tolerant (a reflowed declaration passes) and flags an
        // equivalent rewrite (a block body, a renamed parameter), as stated over it: the guard's text is pinned on purpose.
        var reflowedGuard = self.Replace(FallbackGuardText, "static string FallbackLineEndings(string text)\n        => text\n            .ReplaceLineEndings(\"%0A\");", StringComparison.Ordinal);
        var rewrittenGuard = self.Replace(FallbackGuardText, "static string FallbackLineEndings(string line)\n    {\n        return line.ReplaceLineEndings(\"%0A\");\n    }", StringComparison.Ordinal);
        check(reflowedGuard != self && FallbackEscapeProblems(reflowedGuard).Length == 0
            && rewrittenGuard != self && FallbackEscapeProblems(rewrittenGuard).Contains("declarations of the guard", StringComparison.Ordinal),
            "P1-59 fallback escape self-test: FallbackEscapeProblems tolerates a reflowed guard and flags an equivalent rewrite (block body, renamed parameter), as stated",
            AnnotationSafe(FallbackEscapeProblems(reflowedGuard) + " | " + FallbackEscapeProblems(rewrittenGuard)));

        // The P1-53 and P1-56 fallback details show their escapes as text (AnnotationSafe): no percent sign is left for an
        // annotation to decode into a line break or a lost '%'.
        // P1-62: read from the check calls themselves (DetailProblems): each EscapedDetailChecks detail is one
        // AnnotationSafe call, so a detail not passed through it reds (planted copies below), not a check on
        // AnnotationSafe's own output, which never holds a '%'.
        var detailProblems = self.Length == 0 ? "not read" : DetailProblems(self);
        check(detailProblems.Length == 0 && AnnotationSafe("a%0Ab%25c%0Dd") == "a<pct>0Ab<pct>25c<pct>0Dd",
            "P1-59 check details: the P1-53 and P1-56 fallback details hold no percent sign an annotation decodes",
            detailProblems);

        // The file header has the P1-54, P1-55 and P1-59 lines.
        var followUpHeader = self.Length == 0 ? "not read" : HeaderLineProblems(self, "P1-54", "P1-55", "P1-59");
        check(followUpHeader.Length == 0, "P1-59 stated pins: the file header has '//   P1-54: ', '//   P1-55: ' and '//   P1-59: ' lines", followUpHeader);

        // ---- P1-62: retitle escape follow-ups ----
        // The details pin reds a detail that is not one AnnotationSafe call: unwrapped, held whole in a variable, or
        // wrapped in part (AnnotationSafe(x) + y), each planted once on this file.
        var detailCopies = new (string Label, string Prefix, string Source)[]
        {
            ("the P1-53 summary detail unwrapped", "P1-53 summary self-test", self.Replace("AnnotationSafe(percentFallback + \" | \"", "(percentFallback + \" | \"", StringComparison.Ordinal)),
            ("the P1-56 Retitled detail unwrapped", "P1-56 Retitled self-test", self.Replace("AnnotationSafe((RetitleProblem(splitTwo) ?? \"null\")", "((RetitleProblem(splitTwo) ?? \"null\")", StringComparison.Ordinal)),
            ("the P1-56 summary detail wrapped in part", "P1-56 summary self-test", self.Replace("AnnotationSafe(plainLf + \" | \" + crLf)", "AnnotationSafe(plainLf) + \" | \" + crLf", StringComparison.Ordinal)),
            ("the P1-56 summary detail held in a variable", "P1-56 summary self-test", self.Replace("AnnotationSafe(plainLf + \" | \" + crLf)", "plainDetail", StringComparison.Ordinal)),
        };
        foreach (var (detailLabel, detailPrefix, detailSource) in detailCopies)
            check(detailSource != self && DetailProblems(detailSource).Contains("'" + detailPrefix + "'", StringComparison.Ordinal),
                "P1-62 details pin planted self-test: " + detailLabel + " is flagged",
                AnnotationSafe(detailSource == self ? "copy not planted" : DetailProblems(detailSource)));

        // The check names quote escapes in <pct> notation: Program.cs's Check writes a name into its ::error:: line
        // unescaped, so a <pct>25 there would read as a bare '%' and a <pct>0A as a line break. A name holding one reds
        // (planted on the P1-53 name).
        var nameProblems = self.Length == 0 ? "not read" : NameProblems(self);
        var plantedName = self.Replace("shows as <pct>25, not <pct>2525)", "shows as %25, not %2525)", StringComparison.Ordinal);
        check(nameProblems.Length == 0 && plantedName != self && NameProblems(plantedName).Contains("P1-53 summary self-test", StringComparison.Ordinal),
            "P1-62 check names: no check name holds a percent escape an annotation decodes (the P1-53 and P1-56 names write <pct>; a planted escape reds)",
            AnnotationSafe(nameProblems + " | planted " + (plantedName == self ? "not planted" : NameProblems(plantedName))));

        // QuoteCutProblems reads a hard-coded 80 as the whole number (HardCoded80): a copy capped at 180, 800 or 0x80
        // holds; 80u is still 80.
        var wholeCopies = new (string Label, string Member, bool Holds)[]
        {
            ("a copy also capped at 180", "    static int QuoteCut(string line) =>\n        Math.Min(line.Length, Math.Min(RetitleQuoteChars, 180));\n", true),
            ("a copy also capped at 800", "    static int QuoteCut(string line) =>\n        Math.Min(line.Length, Math.Min(RetitleQuoteChars, 800));\n", true),
            ("a copy also capped at 0x80", "    static int QuoteCut(string line) =>\n        Math.Min(line.Length, Math.Min(RetitleQuoteChars, 0x80));\n", true),
            ("a copy also capped at 80u", "    static int QuoteCut(string line) =>\n        (int)Math.Min((uint)line.Length, Math.Min((uint)RetitleQuoteChars, 80u));\n", false),
        };
        foreach (var (wholeLabel, wholeMember, wholeHolds) in wholeCopies)
        {
            var wholeFound = QuoteCutProblems(CutSelf(wholeMember, true));
            check(wholeHolds ? wholeFound.Length == 0 : wholeFound.Contains("RetitleQuoteChars", StringComparison.Ordinal),
                "P1-62 whole-number 80 self-test: QuoteCutProblems on " + wholeLabel + (wholeHolds ? " (holds)" : " (flagged)"), wholeFound);
        }
        check(HardCoded80("x = 80;") && HardCoded80("x = 80L;") && !HardCoded80("x = 180;") && !HardCoded80("x = 800;") && !HardCoded80("x = 0x80;") && !HardCoded80("x = 1.80;"),
            "P1-62 whole-number 80 self-test: HardCoded80 reads 80 and 80L, not 180, 800, 0x80 or 1.80", "");

        // StatedCommentProblems and QuoteCutProblems share one comment reader (CommentOver; whole-line or prefix
        // match).
        var readerProblems = self.Length == 0 ? "not read" : CommentReaderProblems(self);
        var localReader = self.Replace("var retitled = CommentOver(self, ", "var retitled = CommentAbove(lines, ", StringComparison.Ordinal);
        check(readerProblems.Length == 0 && localReader != self && CommentReaderProblems(localReader).Length > 0,
            "P1-62 shared comment reader: StatedCommentProblems reads its comments through CommentOver, no walk of its own (a local reader planted back reds)",
            readerProblems + " | planted " + (localReader == self ? "not planted" : CommentReaderProblems(localReader)));
        const string ReaderSample = "// a\n//  b\nint x = 1;\n";
        check(CommentOver(ReaderSample, "int x") == "a b" && CommentOver(ReaderSample, "int x", whole: true) == "" && CommentOver(ReaderSample, "int x = 1;", whole: true) == "a b",
            "P1-62 shared comment reader self-test: CommentOver matches a declaration's line by prefix, or whole (StatedCommentProblems)",
            CommentOver(ReaderSample, "int x") + " | " + CommentOver(ReaderSample, "int x = 1;", whole: true));

        var p162Header = self.Length == 0 ? "not read" : HeaderLineProblems(self, "P1-62");
        check(p162Header.Length == 0, "P1-62 stated pins: the file header has a '//   P1-62: ' line", p162Header);

        // ---- P1-65: details pin follow-ups ----
        // CheckCalls splits a ',' between generic type arguments or an interpolation alignment ({x,5}) correctly; a
        // comparison pair (a < b, c > d) still splits; a call it cannot split into three arguments (a hole ending a nested
        // literal before its alignment, an unclosed call) is reported by CheckCallProblems, not skipped. Planted copies.
        var splitCopies = new (string Label, string Source, string Name)[]
        {
            ("a generic comma", "check(Pick<int, string>(1) == 1, \"P1-53 summary self-test: g\", AnnotationSafe(Map<string, List<int>>(d)));\n", "\"P1-53 summary self-test: g\""),
            ("an interpolation alignment", "check($\"{x,5}\" == s, \"P1-53 summary self-test: a\", AnnotationSafe($\"{y,-3}|{f(a, b),4:N2}\"));\n", "\"P1-53 summary self-test: a\""),
            ("a comparison pair (a<b, n, c>d)", "check(a<b, n, c>d);\n", "n"),
            // P1-66: the hole ending a nested literal before its alignment splits now; a literal argument read by member
            // access still separates.
            // P1-69: a nested literal holding a quote of its own (the P1-66 stated limit) splits too (AlignmentComma
            // reads the argument with the scanner's literal bounds).
            ("a hole ending a nested literal before its alignment", "check(ok, $\"n {\"x\".Length,5}\", d);\n", "$\"n {\"x\".Length,5}\""),
            ("a hole whose nested literal holds a quote of its own", "check(ok, $\"n {\"a\\\"b\".Length,5}\", d);\n", "$\"n {\"a\\\"b\".Length,5}\""),
            ("a literal argument read by member access", "check(ok, \"s\".Length, d);\n", "\"s\".Length"),
            ("an unclosed call", "check(ok, \"n\", d;\n", ""),
        };
        foreach (var (splitLabel, splitSource, splitName) in splitCopies)
        {
            var split = CheckCalls(splitSource);
            var splitProblems = CheckCallProblems(splitSource);
            check(split.Count == 1 && (splitName.Length > 0
                    ? split[0].Text.Length == 3 && split[0].Text[1] == splitName && splitProblems.Length == 0
                    : splitProblems.Contains("line 1", StringComparison.Ordinal)),
                "P1-65 check call split self-test: " + splitLabel + (splitName.Length > 0 ? " splits into three arguments" : " is reported"),
                AnnotationSafe(string.Join(" | ", split.Select(call => string.Join(" ,, ", call.Text))) + " | " + splitProblems));
        }
        // The details pin reads the generic and alignment copies' P1-53 detail as one AnnotationSafe call.
        var splitDetails = DetailProblems(splitCopies[0].Source) + " | " + DetailProblems(splitCopies[1].Source);
        check(!splitDetails.Contains("'P1-53 summary self-test'", StringComparison.Ordinal),
            "P1-65 check call split self-test: the details pin finds the P1-53 call of the generic and alignment copies, its detail one AnnotationSafe call",
            AnnotationSafe(splitDetails));
        var callProblems = self.Length == 0 ? "not read" : CheckCallProblems(self);
        check(callProblems.Length == 0, "P1-65 check calls: every check( call of this file closes and splits into its three arguments", callProblems);

        // WindowsPositionProblem and the P1-58 'intentional' pin read through CommentOver, the one comment walk of the
        // file: a walk planted back in StatedCommentProblems (its two CommentOver calls kept) or in WindowsPositionProblem
        // reds.
        var plantedWalks = new (string Label, string Source)[]
        {
            ("a walk in StatedCommentProblems", self.Replace("var passes = CommentOver(scan, \"[ThreadStatic] static int maskPasses;\", whole: true);",
                "var passes = CommentOver(scan, \"[ThreadStatic] static int maskPasses;\", whole: true);\n        var start = lines.Length - 1;\n        while (start > 0 && lines[start - 1].TrimStart().StartsWith(\"//\", StringComparison.Ordinal)) start--;", StringComparison.Ordinal)),
            ("a walk in WindowsPositionProblem", self.Replace("var comment = CommentOver(self, \"const int WindowsSummaryWarning = 4;\", whole: true);",
                "var lines = self.ReplaceLineEndings(\"\\n\").Split('\\n');\n        var at = Array.FindIndex(lines, line => line.Trim() == \"const int WindowsSummaryWarning = 4;\");\n        var start = at;\n        while (start > 0 && lines[start - 1].TrimStart().StartsWith(\"//\", StringComparison.Ordinal)) start--;\n        var comment = at < 0 ? \"\" : string.Join(\" \", lines[start..at]);", StringComparison.Ordinal)),
        };
        foreach (var (walkLabel, walkSource) in plantedWalks)
            check(walkSource != self && CommentReaderProblems(walkSource).Contains("lines[start - 1]", StringComparison.Ordinal),
                "P1-65 comment walk planted self-test: " + walkLabel + " is flagged",
                walkSource == self ? "copy not planted" : CommentReaderProblems(walkSource));

        var p165Header = self.Length == 0 ? "not read" : HeaderLineProblems(self, "P1-65");
        check(p165Header.Length == 0, "P1-65 stated pins: the file header has a '//   P1-65: ' line", p165Header);

        // ---- P1-66: details pin follow-ups ----
        // CheckCalls counts its call lines in one pass (LinePassProblems); the lines stay 1-based and right for several
        // calls on one line and after a blank line. Planted copies: the P1-65 per-call count from the start of the
        // source, and a cursor reset before each call, both red.
        var lineSample = CheckCalls("check(a, \"n\", d);\n\ncheck(b, \"m\", e); check(c, \"o\", f);\n").Select(call => call.Line).ToArray();
        check(lineSample.SequenceEqual(new[] { 1, 3, 3 }), "P1-66 check call lines self-test: three calls read at lines 1, 3 and 3",
            string.Join(", ", lineSample.Select(at => N(at))));
        var linePass = self.Length == 0 ? "not read" : LinePassProblems(self);
        check(linePass.Length == 0, "P1-66 check call lines: CheckCalls counts its call lines in one pass over the source", linePass);
        const string LineCursor = "for (; lineAt < call.Index; " + "lineAt++) if (mask[lineAt] == '\\n') line++;";
        var plantedRecounts = new (string Label, string Source)[]
        {
            ("a per-call count from the start of the source", self.Replace(LineCursor, "var line = 1 + mask.Take(" + "call.Index).Count(ch => ch == '\\n');", StringComparison.Ordinal)),
            ("a cursor reset before each call", self.Replace(LineCursor, "lineAt = 0; line = 1;\n            " + LineCursor, StringComparison.Ordinal)),
        };
        foreach (var (recountLabel, recountSource) in plantedRecounts)
            check(recountSource != self && LinePassProblems(recountSource).Length > 0,
                "P1-66 check call lines planted self-test: " + recountLabel + " is flagged",
                recountSource == self ? "copy not planted" : LinePassProblems(recountSource));

        // The P1-58 'intentional' pin reads its comment through exactly one CommentOver call: a second call planted
        // beside it reds (P1-65 only asked for at least one).
        var secondReader = self.Replace("var above = CommentOver(scan, " + "GlobalProbe, whole: true);",
            "var above = CommentOver(scan, " + "GlobalProbe, whole: true);\n        var again = CommentOver(scan, " + "GlobalProbe);", StringComparison.Ordinal);
        check(secondReader != self && CommentReaderProblems(secondReader).Contains("FormatClauseCaller", StringComparison.Ordinal),
            "P1-66 comment reader planted self-test: a second CommentOver call in FormatClauseCaller is flagged",
            secondReader == self ? "copy not planted" : CommentReaderProblems(secondReader));
        var p166Header = self.Length == 0 ? "not read" : HeaderLineProblems(self, "P1-66");
        check(p166Header.Length == 0, "P1-66 stated pins: the file header has a '//   P1-66: ' line", p166Header);

        // ---- P1-69: details pin follow-ups ----
        // AlignmentComma reads the argument before a ',' with the scanner's own literal bounds: a nested literal holding
        // a doubled quote, a raw nested literal holding a quote and a char literal of a quote in a hole split into three
        // arguments, and so does a hole whose nested literal ends right at its alignment ({"x",5}). A literal argument
        // holding an escaped or doubled quote before a separator still separates (controls). Planted copies.
        var p169Splits = new (string Label, string Source, string Name)[]
        {
            ("a nested verbatim literal holding a doubled quote", "check(ok, $\"n {@\"a\"\"b\".Length,5}\", d);\n", "$\"n {@\"a\"\"b\".Length,5}\""),
            ("a raw nested literal holding a quote", "check(ok, $\"n {\"\"\"a\"b\"\"\".Length,5}\", d);\n", "$\"n {\"\"\"a\"b\"\"\".Length,5}\""),
            ("a char literal of a quote in the hole", "check(ok, $\"n {'\"'.ToString(),5}\", d);\n", "$\"n {'\"'.ToString(),5}\""),
            ("a nested literal right before the alignment comma", "check(ok, $\"n {\"x\",5}\", d);\n", "$\"n {\"x\",5}\""),
            ("a literal argument holding an escaped quote (control)", "check(ok, \"a\\\"b\", d);\n", "\"a\\\"b\""),
            ("a verbatim argument holding a doubled quote (control)", "check(ok, @\"a\"\"b\", d);\n", "@\"a\"\"b\""),
        };
        foreach (var (p169Label, p169Source, p169Name) in p169Splits)
        {
            var p169Split = CheckCalls(p169Source);
            var p169Problems = CheckCallProblems(p169Source);
            check(p169Split.Count == 1 && p169Split[0].Text.Length == 3 && p169Split[0].Text[1] == p169Name && p169Problems.Length == 0,
                "P1-69 check call split self-test: " + p169Label + " splits into three arguments",
                AnnotationSafe(string.Join(" | ", p169Split.Select(call => string.Join(" ,, ", call.Text))) + " | " + p169Problems));
        }

        // LinePassProblems reads a fixed cursor shape: the cursor is named lineAt and declared once with line
        // (var (lineAt, line) = (0, 1);); a renamed cursor fails closed (no lineAt loop is found), and every other
        // assignment of lineAt is a reset, a tuple deconstruction ((lineAt, line) = (0, 1)) and a prefix decrement
        // included. Planted copies, all red.
        var plantedCursors = new (string Label, string Source)[]
        {
            ("a renamed cursor", self.Replace("var (lineAt, line) = " + "(0, 1);", "var (at, line) = " + "(0, 1);", StringComparison.Ordinal)
                .Replace(LineCursor, "for (; at < call.Index; " + "at++) if (mask[at] == '\\n') line++;", StringComparison.Ordinal)),
            ("a tuple reset before each call", self.Replace(LineCursor, "(lineAt, line) = " + "(0, 1);\n            " + LineCursor, StringComparison.Ordinal)),
            ("a tuple reset with the cursor second", self.Replace(LineCursor, "(line, lineAt) = " + "(1, 0);\n            " + LineCursor, StringComparison.Ordinal)),
            ("a prefix decrement before each call", self.Replace(LineCursor, "--lineAt; " + LineCursor, StringComparison.Ordinal)),
        };
        foreach (var (cursorLabel, cursorSource) in plantedCursors)
            check(cursorSource != self && LinePassProblems(cursorSource).Length > 0,
                "P1-69 check call lines planted self-test: " + cursorLabel + " is flagged",
                cursorSource == self ? "copy not planted" : LinePassProblems(cursorSource));

        // The 'intentional' read is counted outside every static local function of FormatClauseCaller, not only outside
        // TailPointerProblems: a CommentOver call planted in another local function (CannotBuildProblems) is not the
        // 'intentional' read (not flagged), and the 'intentional' read moved into a new local function is flagged (no
        // read is left outside them).
        var strayReader = self.Replace("var blocks = new " + "List<string>();",
            "var blocks = new " + "List<string>();\n            var stray = CommentOver(" + "source, \"x\");", StringComparison.Ordinal);
        var movedReader = self.Replace("var above = CommentOver(scan, " + "GlobalProbe, whole: true);",
            "static string Above(string text) => CommentOver(" + "text, GlobalProbe, whole: true);\n        var above = Above(scan);", StringComparison.Ordinal);
        check(strayReader != self && !CommentReaderProblems(strayReader).Contains("FormatClauseCaller", StringComparison.Ordinal),
            "P1-69 comment reader planted self-test: a CommentOver call in another local function of FormatClauseCaller is not the 'intentional' read",
            strayReader == self ? "copy not planted" : CommentReaderProblems(strayReader));
        check(movedReader != self && CommentReaderProblems(movedReader).Contains("FormatClauseCaller", StringComparison.Ordinal),
            "P1-69 comment reader planted self-test: the 'intentional' read moved into a local function of FormatClauseCaller is flagged",
            movedReader == self ? "copy not planted" : CommentReaderProblems(movedReader));
        var p169Header = self.Length == 0 ? "not read" : HeaderLineProblems(self, "P1-69");
        check(p169Header.Length == 0, "P1-69 stated pins: the file header has a '//   P1-69: ' line", p169Header);

        // ---- P1-72: details pin follow-ups ----
        // The header's P1-66 entry (its '//   P1-66: ' line and the '//      ' lines under it) marks its nested-quote
        // limit as lifted by P1-69; a planted copy restoring the old limit sentence without the note reds.
        // P1-87: read through the class-level HeaderEntryText, the one header-entry text reader (its loop folded in).
        string P172HeaderEntry(string text, string id) => HeaderEntryText(text, id);
        string P166LimitProblem(string text) => P172HeaderEntry(text, "P1-66").Contains("lifted by " + "P1-69", StringComparison.Ordinal)
            ? "" : "the header's P1-66 entry does not mark its nested-quote limit as lifted by P1-69";
        const string P166LiftedLine = "//      nested literal holding a quote of its own was still reported (a stated limit then; " + "lifted by P1-69, it splits).";
        const string P166OldLine = "//      nested literal holding a quote of its own is still reported (stated limit, " + "self-tested).";
        var p166Old = self.Replace(P166LiftedLine, P166OldLine, StringComparison.Ordinal);
        var p166Problem = self.Length == 0 ? "not read" : P166LimitProblem(self);
        check(p166Problem.Length == 0, "P1-72 stated: the header's P1-66 entry marks its nested-quote limit as lifted by P1-69",
            p166Problem + " | " + P172HeaderEntry(self, "P1-66"));
        check(p166Old != self && P166LimitProblem(p166Old).Length > 0,
            "P1-72 header planted self-test: the P1-66 entry restoring the old limit sentence without the note is flagged",
            p166Old == self ? "copy not planted" : "no problem flagged");

        // The comment over AlignmentComma names the call-site start (the position after the call's '('), and its P1-65
        // and P1-66 parts note they are superseded by P1-69 (the read is forward now).
        var alignmentNote = CommentOver(self, "static bool AlignmentComma(");
        // P1-75: read through P175CallSiteStart and P175Superseded (below), each shown non-vacuous by planted copies.
        check(P175CallSiteStart(alignmentNote) && P175Superseded(alignmentNote),
            "P1-72 stated: the comment over AlignmentComma names the call-site start and marks its P1-65 and P1-66 parts superseded by P1-69",
            alignmentNote.Length == 0 ? "no comment" : alignmentNote);

        // AlignmentComma's cost: one CodeMask pass per ',' at a call's bracket depth 0, besides CheckCalls' own two
        // passes (CommentsBlanked, CodeMask). No check( call of this file holds an alignment ',', so CheckCalls on it
        // costs 2 plus its separators (two per three-argument call); a sample with one alignment costs one more.
        int P172Passes(Action call) { var before = DeadlineSourceScan.MaskPasses; call(); return DeadlineSourceScan.MaskPasses - before; }
        var selfCalls = new List<(string[] Text, string[] Mask, int Line)>();
        var selfPasses = P172Passes(() => selfCalls = CheckCalls(self));
        var selfSeparators = selfCalls.Sum(call => Math.Max(call.Text.Length - 1, 0));
        // P1-78: the alignment ',' are counted too (P178Alignments, below; none today, pinned there).
        var selfAlignments = P178Alignments(selfCalls);
        check(self.Length > 0 && selfPasses == 2 + selfSeparators + selfAlignments,
            "P1-72 AlignmentComma cost: CheckCalls on this file costs 2 mask passes plus one CodeMask per separator ','",
            N(selfPasses) + " passes, " + N(selfSeparators) + " separators, " + N(selfAlignments) + " alignments, "
                + N(selfCalls.Count) + " calls"
                + " (alignment ',' counted: each adds one pass, " + P184Today(selfAlignments) + ")");
        var samplePasses = P172Passes(() => CheckCalls("check(a, $\"{x,5}\", d);\n"));
        check(samplePasses == 5, "P1-72 AlignmentComma cost self-test: a call with one alignment ',' costs 2 + 2 separators + 1 alignment = 5 passes",
            N(samplePasses) + " passes");

        // OutsideLocalFunctions removes only static local functions whose return type holds no '(': a CommentOver call
        // in a non-static or a tuple-returning static local function stays FormatClauseCaller's own (fail closed, a
        // second read is flagged); the 'intentional' read moved alone into a non-static local function is still read as
        // FormatClauseCaller's own (stated limit, not flagged). A static local function holding one is a control.
        const string IntentionalRead = "var above = CommentOver(scan, " + "GlobalProbe, whole: true);";
        string StrayBefore(string local) => self.Replace(IntentionalRead, local + "\n        " + IntentionalRead, StringComparison.Ordinal);
        var localPlants = new (string Label, string Source, bool Flagged)[]
        {
            ("a CommentOver call in a non-static local function is flagged (fail closed)",
                StrayBefore("string Stray(string text) => CommentOver(" + "text, \"x\");"), true),
            ("a CommentOver call in a tuple-returning static local function is flagged (fail closed)",
                StrayBefore("static (string, int) Stray(string text) => (CommentOver(" + "text, \"x\"), 0);"), true),
            ("a CommentOver call in a static local function is not flagged (control)",
                StrayBefore("static string Stray(string text) => CommentOver(" + "text, \"x\");"), false),
            ("the 'intentional' read moved into a non-static local function is not flagged (stated limit)",
                self.Replace(IntentionalRead, "string Above(string text) => CommentOver(" + "text, GlobalProbe, whole: true);\n        var above = Above(scan);", StringComparison.Ordinal), false),
        };
        foreach (var (localLabel, localSource, localFlagged) in localPlants)
            check(localSource != self && CommentReaderProblems(localSource).Contains("FormatClauseCaller", StringComparison.Ordinal) == localFlagged,
                "P1-72 comment reader planted self-test: " + localLabel,
                localSource == self ? "copy not planted" : CommentReaderProblems(localSource));

        // A lineAt write in a lambda is a reset where it is written, and a ref local alias of lineAt is a reset at its
        // 'ref lineAt' (the alias's own writes are not read); a lambda only reading lineAt is no reset (control).
        var cursorWrites = new (string Label, string Source, bool Flagged)[]
        {
            ("a lambda assigning lineAt before each call is flagged",
                self.Replace(LineCursor, "Action reset = () => lineAt = 0;\n            reset();\n            " + LineCursor, StringComparison.Ordinal), true),
            ("a lambda decrementing lineAt before each call is flagged",
                self.Replace(LineCursor, "Action back = () => lineAt--;\n            back();\n            " + LineCursor, StringComparison.Ordinal), true),
            ("a ref local alias of lineAt written before each call is flagged",
                self.Replace(LineCursor, "ref var alias = ref lineAt;\n            alias = 0;\n            " + LineCursor, StringComparison.Ordinal), true),
            ("a lambda only reading lineAt is not flagged (control)",
                self.Replace(LineCursor, "Func<int> peek = () => lineAt;\n            " + LineCursor, StringComparison.Ordinal), false),
        };
        foreach (var (writeLabel, writeSource, writeFlagged) in cursorWrites)
            check(writeSource != self && (LinePassProblems(writeSource).Length > 0) == writeFlagged,
                "P1-72 check call lines planted self-test: " + writeLabel,
                writeSource == self ? "copy not planted" : LinePassProblems(writeSource));

        // The file header lists P1-68 and P1-72.
        var p172Header = self.Length == 0 ? "not read" : HeaderLineProblems(self, "P1-68", "P1-72");
        check(p172Header.Length == 0, "P1-72 stated pins: the file header has the P1-68 and P1-72 lines", p172Header);

        // ---- P1-75: details pin follow-ups ----
        // The P1-72 AlignmentComma comment pin reads two things apart: the call-site start's wording (its label and its
        // position, the one after the call's '(') and the 'Superseded by P1-69' notes of its P1-65 and P1-66 parts.
        // Planted copies each drop one of them: the reading it belongs to fails, the other still holds.
        static bool P175CallSiteStart(string note) =>
            note.Contains("the call-site " + "start: the position after the call's '('", StringComparison.Ordinal);
        // P1-78: the notes are read in one ordered match: the P1-65 part, its note, the P1-66 part, its note, then the
        // P1-69 part (a copy with the P1-66 part before the P1-65 part fails, planted below).
        static bool P175Superseded(string note) => System.Text.RegularExpressions.Regex.IsMatch(note,
            @"P1-65: .*?\bSuperseded by P1-69\b.*?P1-66: .*?\bSuperseded by P1-69\b.*?P1-69: ");
        const string P175CallSiteWording = "(the call-site " + "start: the position after the call's '(', or the";
        var p175NotePlants = new (string Label, string Source, bool CallSite, bool Superseded)[]
        {
            ("without the 'call-site start' label",
                self.Replace(P175CallSiteWording, "(the position after the call's '(', or the", StringComparison.Ordinal), false, true),
            ("without the call-site start's position",
                self.Replace(P175CallSiteWording, "(the call-site start, or the", StringComparison.Ordinal), false, true),
            ("without the P1-65 part's 'Superseded by P1-69' note",
                self.Replace("separator. Superseded by " + "P1-69 (the", "separator. (the", StringComparison.Ordinal), true, false),
            ("without the P1-66 part's 'Superseded by P1-69' note",
                self.Replace("alignment. Superseded by " + "P1-69 too.", "alignment.", StringComparison.Ordinal), true, false),
        };
        foreach (var (noteLabel, noteSource, noteCallSite, noteSuperseded) in p175NotePlants)
        {
            var plantedNote = CommentOver(noteSource, "static bool AlignmentComma(");
            check(noteSource != self && P175CallSiteStart(plantedNote) == noteCallSite && P175Superseded(plantedNote) == noteSuperseded
                    && !(P175CallSiteStart(plantedNote) && P175Superseded(plantedNote)),
                "P1-75 AlignmentComma comment planted self-test: a copy " + noteLabel + " fails the P1-72 comment pin",
                noteSource == self ? "copy not planted" : plantedNote);
        }

        // The P1-72 cost pin counts the alignment ',' of this file's check( calls (each adds one pass; none today); its
        // failure message names them as counted (P1-81: no longer an assumption of none), read from the call's own
        // detail argument (P1-81: P181CountedWording).
        const string P181CountedWording = "alignment ',' " + "counted";
        var p175CostCalls = CheckCalls(self).Where(call => call.Text.Length == 3
            && call.Text[1].StartsWith("\"P1-72 AlignmentComma cost: CheckCalls", StringComparison.Ordinal)).ToList();
        check(p175CostCalls.Count == 1
                && p175CostCalls[0].Text[2].Contains(P181CountedWording, StringComparison.Ordinal),
            "P1-75 stated: the P1-72 CheckCalls cost pin's failure message names its counted alignment ','",
            p175CostCalls.Count == 1 ? p175CostCalls[0].Text[2] : N(p175CostCalls.Count) + " cost pin calls, not one");

        // A ref local alias of lineAt, its two halves planted apart: a write through the alias's own name (alias = 0
        // before each call) is not read, so with no 'ref lineAt' in CheckCalls it is not flagged (stated limit); with
        // the ref declared elsewhere (beside the cursor's declaration) its 'ref lineAt' is the one reset, with or
        // without the alias's own write (the write adds none). Planted on the LF text (the anchor spans a line end).
        // P1-78: the alias's own write is planted on the LF text too, in both copies (pinned below).
        const string P175CursorDeclaration = "var (lineAt, line) = " + "(0, 1);\n        foreach";
        var p175Lf = self.ReplaceLineEndings("\n");
        var p175AliasRef = p175Lf.Replace(P175CursorDeclaration,
            "var (lineAt, line) = " + "(0, 1);\n        ref var alias = ref lineAt;\n        foreach", StringComparison.Ordinal);
        var p175AliasWrite = p175Lf.Replace(LineCursor, "alias = 0;\n            " + LineCursor, StringComparison.Ordinal);
        var p175AliasBoth = p175AliasRef.Replace(LineCursor, "alias = 0;\n            " + LineCursor, StringComparison.Ordinal);
        var p175WriteProblems = LinePassProblems(p175AliasWrite);
        check(p175AliasWrite != p175Lf && p175WriteProblems.Length == 0,
            "P1-75 check call lines planted self-test: a write through a ref alias's own name alone is not flagged (stated limit)",
            p175AliasWrite == p175Lf ? "copy not planted" : p175WriteProblems);
        var p175RefProblems = LinePassProblems(p175AliasRef);
        var p175BothProblems = LinePassProblems(p175AliasBoth);
        check(p175AliasRef != p175Lf && p175AliasBoth != p175AliasRef
                && p175RefProblems == "the line cursor is assigned again 1 times; " && p175BothProblems == p175RefProblems,
            "P1-75 check call lines planted self-test: a ref alias declared elsewhere is one reset at its 'ref lineAt', its own write adds none",
            p175AliasRef == p175Lf ? "copy not planted" : p175RefProblems + " | " + p175BothProblems);

        // The file header lists P1-71 and P1-75, in order (P1-70, P1-71, P1-72, P1-73, P1-75); a copy moving the P1-71
        // entry (its line and the '//      ' lines under it) after the P1-72 entry is flagged.
        // P1-82: read by the shared P179HeaderOrder (the P1-75 reader folded in, its header-only reading kept).
        // P1-82: the LF text is returned when an anchor is missing (a CRLF copy then reads as not planted).
        // P1-85: P175MoveEntry is declared at class level (with P179HeaderOrder), the one move entry helper.
        var p175Order = new[] { "P1-70", "P1-71", "P1-72", "P1-73", "P1-75" };
        var p175Header = self.Length == 0 ? "not read"
            : string.Join("; ", new[] { HeaderLineProblems(self, "P1-71", "P1-75"), P179HeaderOrder(self, p175Order) }
                .Where(problem => problem.Length > 0));
        check(p175Header.Length == 0, "P1-75 stated pins: the file header has the P1-71 and P1-75 lines, in order", p175Header);
        var p175Moved = P175MoveEntry(self, "P1-71", "P1-72");
        check(p175Moved != self.ReplaceLineEndings("\n") && P179HeaderOrder(p175Moved, p175Order).Length > 0,
            "P1-75 header planted self-test: the P1-71 entry moved after the P1-72 entry is flagged",
            p175Moved == self.ReplaceLineEndings("\n") ? "copy not planted" : "no problem flagged");

        // ---- P1-78: details pin follow-ups ----
        // The P1-75 alias write plants insert into the LF text: p175AliasWrite is planted on p175Lf and p175AliasBoth
        // on p175AliasRef (itself planted on p175Lf), so no plant mixes a line feed into a CRLF checkout (each read
        // from its declaration line here, and neither copy holds a carriage return).
        string P178Declared(string name)
        {
            var p178Lines = self.ReplaceLineEndings("\n").Split('\n')
                .Where(line => line.TrimStart().StartsWith("var " + name + " = ", StringComparison.Ordinal)).ToArray();
            return p178Lines.Length == 1 ? p178Lines[0].Trim() : N(p178Lines.Length) + " declarations of " + name;
        }
        var p178Sources = new[]
        {
            ("p175AliasWrite", "p175Lf"), ("p175AliasBoth", "p175AliasRef"), ("p175AliasRef", "p175Lf"),
        }.Where(pair => !P178Declared(pair.Item1).StartsWith("var " + pair.Item1 + " = " + pair.Item2 + ".Replace(",
            StringComparison.Ordinal))
            .Select(pair => pair.Item1 + " is not planted on " + pair.Item2 + " ('" + P178Declared(pair.Item1) + "')")
            .ToArray();
        // P1-81: each copy holding a CR is named in the detail (P181CrDetail, planted below).
        check(p178Sources.Length == 0
                && P181CrDetail(("p175AliasWrite", p175AliasWrite), ("p175AliasBoth", p175AliasBoth)).Length == 0,
            "P1-78 stated pins: the P1-75 alias write plants insert into the LF-normalised text (p175Lf)",
            string.Join("; ", p178Sources)
                + P181CrDetail(("p175AliasWrite", p175AliasWrite), ("p175AliasBoth", p175AliasBoth)));

        // P175Superseded reads the P1-65, P1-66 and P1-69 parts in order: a copy with the P1-66 part moved before the
        // P1-65 part (planted on the LF text) fails it, its call-site start still read.
        var p178Lf = self.ReplaceLineEndings("\n");
        var (p178At65, p178At66, p178At69) = (
            p178Lf.IndexOf("    // P1-65: true when " + "the ','", StringComparison.Ordinal),
            p178Lf.IndexOf("    // P1-66: a literal " + "whose closing", StringComparison.Ordinal),
            p178Lf.IndexOf("    // P1-69: the argument " + "before the ','", StringComparison.Ordinal));
        var p178Swapped = p178At65 >= 0 && p178At65 < p178At66 && p178At66 < p178At69
            ? p178Lf[..p178At65] + p178Lf[p178At66..p178At69] + p178Lf[p178At65..p178At66] + p178Lf[p178At69..]
            : p178Lf;
        var p178SwappedNote = CommentOver(p178Swapped, "static bool AlignmentComma(");
        check(p178Swapped != p178Lf && !P175Superseded(p178SwappedNote) && P175CallSiteStart(p178SwappedNote),
            "P1-78 AlignmentComma comment planted self-test: the P1-66 part moved before the P1-65 part fails"
                + " P175Superseded",
            p178Swapped == p178Lf ? "copy not planted" : p178SwappedNote);

        // The P1-72 cost pin counts the alignment ',' of this file's check( calls (P178Alignments: each argument's
        // ',' at its bracket depth 0 that AlignmentComma reads as an alignment), none today (the stated assumption,
        // now counted); a copy with one alignment ',' planted in a check( call's detail costs one pass more, counted.
        // P1-81: its own mask passes (one CodeMask per argument, one probe per ',' it reads at depth 0) stay outside the
        // measured window: selfAlignments is read after P172Passes returns, so the cost pin counts CheckCalls only.
        // P1-84: it masks each trimmed argument again (one CodeMask each) and does not reuse CheckCalls' Mask spans:
        // CheckCalls trims its Text and Mask spans apart (a literal's blanked text trims away), so the two need not
        // align (measured in the P1-84 part).
        static int P178Alignments(List<(string[] Text, string[] Mask, int Line)> calls) => calls.Sum(p178Call =>
            p178Call.Text.Sum(p178Arg =>
            {
                var (p178Mask, p178Depth, p178Count) = (DeadlineSourceScan.CodeMask(p178Arg), 0, 0);
                for (var p178K = 0; p178K < p178Mask.Length; p178K++)
                {
                    var p178C = p178Mask[p178K];
                    if (p178C is '(' or '[' or '{') p178Depth++;
                    else if (p178C is ')' or ']' or '}') p178Depth--;
                    else if (p178C == ',' && p178Depth == 0 && AlignmentComma(p178Arg, p178K, 0)) p178Count++;
                }
                return p178Count;
            }));
        var p178CostCalls = CheckCalls(self).Where(call => call.Text.Length == 3
            && call.Text[1].StartsWith("\"P1-72 AlignmentComma cost: CheckCalls", StringComparison.Ordinal)).ToList();
        check(selfAlignments == 0 && p178CostCalls.Count == 1
                && p178CostCalls[0].Text[0].Contains("+ selfAlignments", StringComparison.Ordinal),
            "P1-78 stated pins: the P1-72 CheckCalls cost pin counts this file's alignment ',' (none today)",
            N(selfAlignments) + " alignments; condition '"
                + (p178CostCalls.Count == 1 ? p178CostCalls[0].Text[0] : N(p178CostCalls.Count) + " calls") + "'");
        var p178Planted = self.Replace("N(sample" + "Passes) + \" passes\");", "$\"{sample" + "Passes,3} passes\");",
            StringComparison.Ordinal);
        var p178PlantedCalls = new List<(string[] Text, string[] Mask, int Line)>();
        var p178PlantedPasses = P172Passes(() => p178PlantedCalls = CheckCalls(p178Planted));
        var p178PlantedSeparators = p178PlantedCalls.Sum(call => Math.Max(call.Text.Length - 1, 0));
        var p178PlantedAlignments = P178Alignments(p178PlantedCalls);
        check(p178Planted != self && p178PlantedPasses == selfPasses + 1 && p178PlantedSeparators == selfSeparators
                && p178PlantedAlignments == 1 && p178PlantedPasses == 2 + p178PlantedSeparators + p178PlantedAlignments,
            "P1-78 AlignmentComma cost planted self-test: one alignment ',' planted in a check( call adds one pass",
            p178Planted == self ? "copy not planted" : N(p178PlantedPasses) + " passes (self " + N(selfPasses) + "), "
                + N(p178PlantedSeparators) + " separators, " + N(p178PlantedAlignments) + " alignments");

        // The file header lists P1-74 (between P1-73 and P1-75) and P1-78 (after P1-75 and P1-76), in order; a copy
        // moving the P1-74 entry after the P1-75 entry is flagged.
        var p178Order = new[] { "P1-73", "P1-74", "P1-75", "P1-76", "P1-78" };
        var p178Header = self.Length == 0 ? "not read"
            : string.Join("; ", new[]
                {
                    HeaderLineProblems(self, "P1-74", "P1-78"), P179HeaderOrder(self, p178Order),
                }.Where(problem => problem.Length > 0));
        check(p178Header.Length == 0, "P1-78 stated pins: the file header has the P1-74 and P1-78 lines, in order",
            p178Header);
        var p178Moved = P175MoveEntry(self, "P1-74", "P1-75");
        check(p178Moved != p178Lf && P179HeaderOrder(p178Moved, p178Order).Length > 0,
            "P1-78 header planted self-test: the P1-74 entry moved after the P1-75 entry is flagged",
            p178Moved == p178Lf ? "copy not planted" : "no problem flagged");

        // ---- P1-81: details pin follow-ups ----
        // The P1-72 cost pin's message names the counted alignment ',' (no assumption of none left), and the P1-75
        // message pin reads that wording (P181CountedWording, declared in the P1-75 part), moved with it.
        var p181Calls = CheckCalls(self);
        var p181Cost = p181Calls.Where(call => call.Text.Length == 3
            && call.Text[1].StartsWith("\"P1-72 AlignmentComma cost: CheckCalls", StringComparison.Ordinal)).ToList();
        var p181Pin = p181Calls.Where(call => call.Text.Length == 3
            && call.Text[1].StartsWith("\"P1-75 stated: the P1-72 CheckCalls cost pin", StringComparison.Ordinal))
            .ToList();
        check(p181Cost.Count == 1 && p181Pin.Count == 1
                && p181Cost[0].Text[2].Contains(P181CountedWording, StringComparison.Ordinal)
                && !p181Cost[0].Text[2].Contains("assumes no " + "alignment", StringComparison.Ordinal)
                && p181Pin[0].Text[0].Contains("P181CountedWording", StringComparison.Ordinal)
                && !p181Pin[0].Text[0].Contains("assumes no " + "alignment", StringComparison.Ordinal),
            "P1-81 stated pins: the P1-72 cost pin's message names the counted alignments and the P1-75 pin reads it",
            p181Cost.Count == 1 && p181Pin.Count == 1 ? p181Cost[0].Text[2] + " | " + p181Pin[0].Text[0]
                : N(p181Cost.Count) + " cost pin calls, " + N(p181Pin.Count) + " P1-75 pin calls");

        // The P1-78 carriage-return detail names each alias write copy holding a CR (P181CrDetail): a CR planted (in
        // memory) in either copy is reported by that copy's name alone; the P1-78 pin reads both copies through it.
        static string P181CrDetail(params (string Name, string Text)[] copies) => string.Concat(copies
            .Where(copy => copy.Text.Contains('\r')).Select(copy => " | " + copy.Name + " holds a CR"));
        var p181CrPlants = new[]
        {
            ("p175AliasWrite", P181CrDetail(
                ("p175AliasWrite", p175AliasWrite.Replace("\n", "\r\n", StringComparison.Ordinal)),
                ("p175AliasBoth", p175AliasBoth))),
            ("p175AliasBoth", P181CrDetail(("p175AliasWrite", p175AliasWrite),
                ("p175AliasBoth", p175AliasBoth.Replace("\n", "\r\n", StringComparison.Ordinal)))),
        };
        foreach (var (p181Name, p181Detail) in p181CrPlants)
            check(p181Detail == " | " + p181Name + " holds a CR",
                "P1-81 CR detail planted self-test: a CR planted in " + p181Name + " is reported by its name alone",
                p181Detail.Length == 0 ? "nothing reported" : p181Detail);
        var p181CrPin = p181Calls.Where(call => call.Text.Length == 3
            && call.Text[1].StartsWith("\"P1-78 stated pins: the P1-75 alias write plants", StringComparison.Ordinal))
            .ToList();
        const string P181CrArguments = "(\"p175AliasWrite\", p175AliasWrite), (\"p175AliasBoth\", p175AliasBoth))";
        check(p181CrPin.Count == 1
                && p181CrPin[0].Text[0].Contains("P181CrDetail(" + P181CrArguments, StringComparison.Ordinal)
                && p181CrPin[0].Text[2].Contains("P181CrDetail(" + P181CrArguments, StringComparison.Ordinal),
            "P1-81 stated pins: the P1-78 CR pin reads p175AliasWrite and p175AliasBoth by name (P181CrDetail)",
            p181CrPin.Count == 1 ? p181CrPin[0].Text[0] + " | " + p181CrPin[0].Text[2]
                : N(p181CrPin.Count) + " P1-78 pins");

        // The old two-regex Superseded reading (P1-75, each part matched apart: the P1-65 part, its note, a later
        // 'P1-66: '; the P1-66 part, its note, a later 'P1-69: ') rejects the P1-78 swap plant too (refactor-only
        // there); a swapped copy with a duplicated 'P1-66: ' label before the P1-69 part passes the old reading and
        // fails the ordered P175Superseded (planted on the LF text), its call-site start still read.
        static bool P181OldSuperseded(string note) =>
            System.Text.RegularExpressions.Regex.IsMatch(note, @"P1-65: .*\bSuperseded by P1-69\b.*P1-66: ")
            && System.Text.RegularExpressions.Regex.IsMatch(note, @"P1-66: .*\bSuperseded by P1-69\b.*P1-69: ");
        var p181At69 = p178Swapped.IndexOf("    // P1-69: the argument " + "before the ','", StringComparison.Ordinal);
        var p181Duplicated = p178Swapped != p178Lf && p181At69 >= 0
            ? p178Swapped[..p181At69] + "    // P1-66: " + "a duplicated label.\n" + p178Swapped[p181At69..] : p178Lf;
        var p181DuplicatedNote = CommentOver(p181Duplicated, "static bool AlignmentComma(");
        check(P181OldSuperseded(alignmentNote) && !P181OldSuperseded(p178SwappedNote),
            "P1-81 AlignmentComma comment self-test: the old two-regex reading passes this file and rejects"
                + " the P1-78 swap plant (refactor-only)",
            alignmentNote + " | " + p178SwappedNote);
        check(p181Duplicated != p178Lf && P181OldSuperseded(p181DuplicatedNote) && !P175Superseded(p181DuplicatedNote)
                && P175CallSiteStart(p181DuplicatedNote),
            "P1-81 AlignmentComma comment planted self-test: a duplicated 'P1-66: ' label after the swapped parts"
                + " passes the old reading and fails P175Superseded",
            p181Duplicated == p178Lf ? "copy not planted" : p181DuplicatedNote);

        // P178Alignments' own mask passes (one CodeMask per argument, one probe per ',' it reads) stay outside the
        // measured window: selfAlignments is read after P172Passes returns (stated over P178Alignments, pinned), and
        // reading it costs passes of its own (measured here, so the statement is not vacuous).
        const string P181Outside = "stay outside the " + "measured window";
        const string P181Window = "var selfPasses = P172Passes(() => selfCalls = " + "CheckCalls(self));";
        var p181AlignmentPasses = P172Passes(() => P178Alignments(selfCalls));
        var p181Arguments = selfCalls.Sum(call => call.Text.Length);
        check(CommentOver(self, "static int P178Alignments(").Contains(P181Outside, StringComparison.Ordinal)
                && self.ReplaceLineEndings("\n").Split('\n').Count(line => line.Trim() == P181Window) == 1
                && p181AlignmentPasses >= p181Arguments && p181Arguments > 0,
            "P1-81 stated pins: P178Alignments' mask passes stay outside the P1-72 measured window (stated, measured)",
            N(p181AlignmentPasses) + " passes for " + N(p181Arguments) + " arguments | "
                + CommentOver(self, "static int P178Alignments("));

        // The file header lists P1-81 after P1-78 and P1-80, in order; a copy moving the P1-81 entry after the P1-77
        // entry is flagged.
        var p181Order = new[] { "P1-78", "P1-80", "P1-81" };
        var p181Header = self.Length == 0 ? "not read"
            : string.Join("; ", new[] { HeaderLineProblems(self, "P1-81"), P179HeaderOrder(self, p181Order) }
                .Where(problem => problem.Length > 0));
        check(p181Header.Length == 0, "P1-81 stated pins: the file header has the P1-81 line after P1-78, in order",
            p181Header);
        var p181Moved = P175MoveEntry(self, "P1-81", "P1-77");
        check(p181Moved != p178Lf && P179HeaderOrder(p181Moved, p181Order).Length > 0,
            "P1-81 header planted self-test: the P1-81 entry moved after the P1-77 entry is flagged",
            p181Moved == p178Lf ? "copy not planted" : "no problem flagged");

        // ---- P1-84: alignment follow-ups ----
        // The P1-72 cost message's count of alignment ',' is derived from selfAlignments (P184Today: "none today" at
        // 0, "<n> today" else), no hard-coded "none today" left; the P1-78 {x,3} plant (one alignment) reads "1 today"
        // through it, so the text changes with the count; a copy restoring the hard-coded claim is flagged (planted).
        static string P184Today(int p184Count) => p184Count == 0 ? "none today" : N(p184Count) + " today";
        static string P184DerivedProblem(string source)
        {
            var p184Cost = CheckCalls(source).Where(call => call.Text.Length == 3 && call.Text[1].StartsWith(
                "\"P1-72 AlignmentComma cost: CheckCalls", StringComparison.Ordinal)).ToList();
            if (p184Cost.Count != 1) return N(p184Cost.Count) + " cost pin calls, not one";
            return p184Cost[0].Text[2].Contains("P184Today(self" + "Alignments)", StringComparison.Ordinal)
                && !p184Cost[0].Text[2].Contains("none" + " today", StringComparison.Ordinal)
                ? "" : "the P1-72 cost message does not derive its count from selfAlignments: " + p184Cost[0].Text[2];
        }
        var p184Derived = P184DerivedProblem(self);
        check(p184Derived.Length == 0 && P184Today(selfAlignments) != P184Today(p178PlantedAlignments)
                && P184Today(p178PlantedAlignments) == "1 today",
            "P1-84 stated pins: the P1-72 cost message's alignment count is derived from selfAlignments",
            p184Derived + " | self " + P184Today(selfAlignments) + ", planted " + P184Today(p178PlantedAlignments));
        var p184Hard = self.Replace(", \" + P184Today(self" + "Alignments) + \")\");", ", none" + " today)\");",
            StringComparison.Ordinal);
        check(p184Hard != self && P184DerivedProblem(p184Hard).Length > 0,
            "P1-84 cost message planted self-test: a copy restoring the hard-coded 'none today' is flagged",
            p184Hard == self ? "copy not planted" : "no problem flagged");

        // P178Alignments masks each trimmed argument again: its separate trimming is stated over it (P184Trimming)
        // and measured: CheckCalls trims its Text and Mask spans apart (a literal's blanked text trims away), so the
        // spans need not align (arguments whose two lengths differ, counted); a copy without the statement fails.
        const string P184Trimming = "does not reuse " + "CheckCalls' Mask spans";
        var p184Misaligned = selfCalls.Sum(call => call.Text.Zip(call.Mask)
            .Count(pair => pair.First.Length != pair.Second.Length));
        var p184TrimNote = CommentOver(self, "static int P178Alignments(");
        check(p184TrimNote.Contains(P184Trimming, StringComparison.Ordinal) && p184Misaligned > 0,
            "P1-84 stated pins: P178Alignments' separate trimming is stated over it (CheckCalls' spans, measured)",
            N(p184Misaligned) + " misaligned arguments | " + p184TrimNote);
        var p184NoTrim = self.Replace(P184Trimming, "reads its own " + "masks", StringComparison.Ordinal);
        check(p184NoTrim != self && !CommentOver(p184NoTrim, "static int P178Alignments(")
                .Contains(P184Trimming, StringComparison.Ordinal),
            "P1-84 trimming planted self-test: a copy without the stated separate trimming fails the pin",
            p184NoTrim == self ? "copy not planted" : "statement still read");

        // The P1-72 line of the comment over AlignmentComma names the alignment ',' of this file's check( calls as
        // counted (since P1-78), no longer "(no alignment ','"; copies restoring the old wording beside the new one,
        // or dropping the new one, are flagged (planted).
        const string P184Counted = "(counted since " + "P1-78, none today)";
        static string P184CommaProblem(string source)
        {
            var p184Note = CommentOver(source, "static bool AlignmentComma(");
            return p184Note.Contains(P184Counted, StringComparison.Ordinal)
                && !p184Note.Contains("(no alignment " + "','", StringComparison.Ordinal)
                ? "" : "the comment over AlignmentComma does not name its alignment ',' as counted: " + p184Note;
        }
        var p184Comma = P184CommaProblem(self);
        check(p184Comma.Length == 0, "P1-84 stated pins: the comment over AlignmentComma names its alignment ','"
            + " as counted", p184Comma);
        foreach (var (p184CommaLabel, p184CommaNew) in new[]
        {
            ("the old wording restored beside the new one",
                P184Counted + " (no alignment " + "',' in its check( calls)"),
            ("the new wording dropped", "(" + "none today)"),
        })
        {
            var p184CommaCopy = self.Replace(P184Counted, p184CommaNew, StringComparison.Ordinal);
            check(p184CommaCopy != self && P184CommaProblem(p184CommaCopy).Length > 0,
                "P1-84 AlignmentComma comment planted self-test: " + p184CommaLabel + " is flagged",
                p184CommaCopy == self ? "copy not planted" : "no problem flagged");
        }

        // The P1-75 header entry marks its no-alignment wording as historical (P184Historical); the P1-72 entry is
        // left as is: its cost wording (one CodeMask per ',' at a call's bracket depth 0) holds no no-alignment
        // claim (read: no 'no-alignment' or 'no alignment' in it). Planted: the P1-75 mark dropped, and a
        // no-alignment claim put in the P1-72 entry, are each flagged.
        const string P184Historical = "historical: named as " + "counted since P1-81";
        string P184EntryProblems(string text) => string.Join("; ", new[]
        {
            HeaderEntryText(text, "P1-75").Contains(P184Historical, StringComparison.Ordinal)
                ? "" : "the P1-75 header entry does not mark its no-alignment wording historical",
            System.Text.RegularExpressions.Regex.IsMatch(HeaderEntryText(text, "P1-72"), @"\bno[- ]alignment\b")
                ? "the P1-72 header entry holds a no-alignment claim" : "",
        }.Where(problem => problem.Length > 0));
        var p184Entries = self.Length == 0 ? "not read" : P184EntryProblems(self);
        check(p184Entries.Length == 0, "P1-84 stated pins: the P1-75 header entry's no-alignment wording is marked"
            + " historical and the P1-72 entry holds none", p184Entries);
        foreach (var (p184EntryLabel, p184EntryCopy) in new[]
        {
            ("the P1-75 historical mark dropped", self.Replace("; " + P184Historical, "", StringComparison.Ordinal)),
            ("a no-alignment claim in the P1-72 entry", self.Replace("and its cost is " + "pinned",
                "and its no-alignment cost is " + "pinned", StringComparison.Ordinal)),
        })
            check(p184EntryCopy != self && P184EntryProblems(p184EntryCopy).Length > 0,
                "P1-84 header planted self-test: " + p184EntryLabel + " is flagged",
                p184EntryCopy == self ? "copy not planted" : "no problem flagged");

        // The file header lists P1-84 after P1-81 and P1-83 and before oracle 3, citing the P1-81 runs (red
        // 48075742124, green 48079746354) and stating why the P1-72 entry is left as is; a copy moving the P1-84
        // entry after the P1-80 entry is flagged.
        const string P184LeftAsIs = "the P1-72 entry is " + "left as is";
        var p184Entry = P172HeaderEntry(self, "P1-84");
        var p184Order = new[] { "P1-81", "P1-82", "P1-83", "P1-84", "3. A stalled" };
        var p184Header = self.Length == 0 ? "not read"
            : string.Join("; ", new[]
            {
                HeaderLineProblems(self, "P1-84"), P179HeaderOrder(self, p184Order),
                p184Entry.Contains("red 48075742124", StringComparison.Ordinal)
                    && p184Entry.Contains("green 48079746354", StringComparison.Ordinal)
                    ? "" : "the P1-84 entry does not cite the P1-81 runs (red 48075742124, green 48079746354)",
                p184Entry.Contains(P184LeftAsIs, StringComparison.Ordinal)
                    ? "" : "the P1-84 entry does not state why the P1-72 entry is left as is",
            }.Where(problem => problem.Length > 0));
        check(p184Header.Length == 0, "P1-84 stated pins: the file header has the P1-84 line after P1-81, in order,"
            + " citing the P1-81 runs", p184Header);
        var p184Moved = P175MoveEntry(self, "P1-84", "P1-80");
        check(p184Moved != p178Lf && P179HeaderOrder(p184Moved, p184Order).Length > 0,
            "P1-84 header planted self-test: the P1-84 entry moved after the P1-80 entry is flagged",
            p184Moved == p178Lf ? "copy not planted" : "no problem flagged");

        // ---- P1-87: alignment follow-ups 2 ----
        // The prose stating that this file's check( calls hold no alignment ',' (the AlignmentComma comment's
        // P184Counted, the P1-72 'pinned there' note and cost comment, the P1-75 and P1-78 comments, the P1-78 pin
        // label) is checked against the count (P187NoneToday): each phrase is read (a dropped one is named) and holds
        // only while the count is 0; the P1-78 {x,3} plant (one alignment) fails naming each of them.
        static string P187NoneToday(string source, int alignments)
        {
            var p187Lf = source.ReplaceLineEndings("\n");
            var p187Phrases = new[]
            {
                ("the AlignmentComma comment (P184Counted)", P184Counted),
                ("the P1-72 'pinned there' note", "(P178Alignments, below; none" + " today, pinned there)"),
                ("the P1-72 cost comment", "No check( call of this file " + "holds an alignment ','"),
                ("the P1-75 comment", "(each adds one pass; none" + " today)"),
                ("the P1-78 comment", "reads as an alignment), none" + " today (the stated"),
                ("the P1-78 pin label", "counts this file's alignment ',' (none" + " today)\","),
            };
            return string.Join("; ", p187Phrases.Select(phrase =>
                    !p187Lf.Contains(phrase.Item2, StringComparison.Ordinal) ? phrase.Item1 + " not found"
                    : alignments == 0 ? "" : phrase.Item1 + " states none, " + N(alignments) + " counted")
                .Where(problem => problem.Length > 0));
        }
        var p187None = self.Length == 0 ? "not read" : P187NoneToday(self, selfAlignments);
        check(p187None.Length == 0 && selfAlignments == 0, "P1-87 stated pins: the 'none today' prose of the"
            + " P1-72..P1-84 parts holds while selfAlignments is 0", N(selfAlignments) + " alignments | " + p187None);
        var p187NonePlanted = P187NoneToday(p178Planted, p178PlantedAlignments);
        check(p178PlantedAlignments == 1 && p187NonePlanted == "the AlignmentComma comment (P184Counted) states"
                + " none, 1 counted; the P1-72 'pinned there' note states none, 1 counted; the P1-72 cost comment"
                + " states none, 1 counted; the P1-75 comment states none, 1 counted; the P1-78 comment states none,"
                + " 1 counted; the P1-78 pin label states none, 1 counted",
            "P1-87 none today planted self-test: one alignment planted (the P1-78 plant) fails naming each phrase",
            N(p178PlantedAlignments) + " alignments | " + p187NonePlanted);
        var p187Dropped = self.Replace("(each adds one pass; none" + " today)", "(each adds one pass)",
            StringComparison.Ordinal);
        check(p187Dropped != self && P187NoneToday(p187Dropped, 0) == "the P1-75 comment not found",
            "P1-87 none today planted self-test: a dropped phrase is named", p187Dropped == self ? "copy not planted"
                : P187NoneToday(p187Dropped, 0));

        // The P1-84 header entry is at most 120 columns (HeaderEntryWidth); a 121-column line planted in it is flagged,
        // a 120-column one is not (control).
        var p187Width = self.Length == 0 ? "not read" : HeaderEntryWidth(self, "P1-84");
        check(p187Width.Length == 0, "P1-87 width: the P1-84 header entry is at most 120 columns", p187Width);
        var p187Rows = p178Lf.Split('\n');
        var p187At = Array.FindIndex(p187Rows, row => row.StartsWith("//   P1-84: ", StringComparison.Ordinal));
        foreach (var (p187WideLabel, p187WideLine, p187WideFlagged) in new[]
        {
            ("a 121-column line in the P1-84 entry is flagged", "//      " + new string('x', 113), true),
            ("a 120-column line there is not flagged (control)", "//      " + new string('x', 112), false),
        })
        {
            var p187WideRows = p187Rows.ToList();
            if (p187At >= 0) p187WideRows.Insert(p187At + 1, p187WideLine);
            var p187WideProblems = HeaderEntryWidth(string.Join("\n", p187WideRows), "P1-84");
            check(p187At >= 0 && p187WideProblems == (p187WideFlagged
                    ? "the P1-84 header entry line " + N(p187At + 2) + " (121 columns)" : ""),
                "P1-87 width planted self-test: " + p187WideLabel, "problems '" + p187WideProblems + "'");
        }

        // P184EntryProblems, P172HeaderEntry and the P1-83 entry read the one class-level header-entry text reader,
        // HeaderEntryText (on HeaderEntryRows, the P1-86 rows reader): P172HeaderEntry is one call to it,
        // P184EntryProblems calls it twice, the P1-83 entry once (its own SkipWhile reader folded in). Planted: the old
        // P172HeaderEntry loop, and a P1-83 reader of its own, are each flagged. The P1-86 part joins its entry rows
        // itself over HeaderEntryRows (outside the P1-72..P1-84 parts; the overlap is stated, not folded).
        static string P187ReaderProblems(string source)
        {
            var p187Code = StripCode(source.ReplaceLineEndings("\n"));
            var p187Entries = MemberText(p187Code, "string P184EntryProblems(");
            return string.Join("; ", new[]
            {
                System.Text.RegularExpressions.Regex.IsMatch(p187Code,
                    @"\bstring P172HeaderEntry\(string text, string id\)\s*=>\s*HeaderEntryText\(text, id\);")
                    ? "" : "P172HeaderEntry is not one HeaderEntryText call",
                System.Text.RegularExpressions.Regex.Matches(p187Entries, @"\bHeaderEntryText\s*\(").Count == 2
                    && !p187Entries.Contains("P172HeaderEntry(", StringComparison.Ordinal)
                    ? "" : "P184EntryProblems does not read HeaderEntryText twice",
                System.Text.RegularExpressions.Regex.IsMatch(p187Code, @"\bvar p183Entry\s*=\s*HeaderEntryText\(own,")
                    && !p187Code.Contains("p183EntryRows", StringComparison.Ordinal)
                    ? "" : "the P1-83 entry is not read by HeaderEntryText",
                MemberText(p187Code, "static string HeaderEntryText(").Contains("HeaderEntryRows(",
                    StringComparison.Ordinal) ? "" : "HeaderEntryText does not read HeaderEntryRows",
            }.Where(problem => problem.Length > 0));
        }
        var p187Readers = self.Length == 0 ? "not read" : P187ReaderProblems(self);
        check(p187Readers.Length == 0, "P1-87 stated pins: P184EntryProblems, P172HeaderEntry and the P1-83 entry read"
            + " the one header-entry text reader, HeaderEntryText", p187Readers);
        foreach (var (p187ReaderLabel, p187From, p187To, p187Expected) in new[]
        {
            ("the old P172HeaderEntry loop restored",
                "string P172HeaderEntry(string text, string id) => " + "HeaderEntryText(text, id);",
                "string P172HeaderEntry(string text, string id)\n        {\n"
                    + "            var lines = text.Split('\\n');\n"
                    + "            return string.Join(\" \", lines);\n        }",
                "P172HeaderEntry is not one HeaderEntryText call"),
            ("a P1-83 entry reader of its own", "var p183Entry = " + "HeaderEntryText(own, \"P1-83\");",
                "var p183EntryRows = own.Split('\\n');\n        var p183Entry = string.Join(\" \", p183EntryRows);",
                "the P1-83 entry is not read by HeaderEntryText"),
        })
        {
            var p187ReaderCopy = p178Lf.Replace(p187From, p187To, StringComparison.Ordinal);
            check(p187ReaderCopy != p178Lf && P187ReaderProblems(p187ReaderCopy) == p187Expected,
                "P1-87 reader planted self-test: " + p187ReaderLabel + " is flagged",
                p187ReaderCopy == p178Lf ? "copy not planted"
                    : "problems '" + P187ReaderProblems(p187ReaderCopy) + "'");
        }

        // The P1-84 trimming plant (p184NoTrim) replaces P184Trimming in the text, so its phrase sits on one line
        // (P187TrimLines: the LF lines holding it, 1): CommentOver joins the comment's lines, so a phrase split over
        // two lines still passes the P1-84 pin while its plant replaces nothing. Planted: the split is flagged.
        static int P187TrimLines(string source) => source.ReplaceLineEndings("\n").Split('\n')
            .Count(line => line.Contains(P184Trimming, StringComparison.Ordinal));
        check(P187TrimLines(self) == 1, "P1-87 stated pins: the P1-84 trimming phrase sits on one line",
            N(P187TrimLines(self)) + " lines");
        var p187Split = p178Lf.Replace(P184Trimming, "does not reuse\n        // CheckCalls' Mask spans",
            StringComparison.Ordinal);
        check(p187Split != p178Lf && P187TrimLines(p187Split) == 0
                && CommentOver(p187Split, "static int P178Alignments(").Contains(P184Trimming, StringComparison.Ordinal)
                && p187Split.Replace(P184Trimming, "reads its own " + "masks", StringComparison.Ordinal) == p187Split,
            "P1-87 trimming planted self-test: the phrase split over two lines is flagged (the P1-84 pin still reads"
                + " it, its plant replaces nothing)", p187Split == p178Lf ? "copy not planted"
                : N(P187TrimLines(p187Split)) + " lines");

        // The first line of the P1-84 comment over P178Alignments is reflowed (P187ShortLine: a line is short when
        // the next line's first word would fit within 120 columns); the old short line restored is flagged.
        static string P187ShortLine(string source)
        {
            var p187Lines = source.ReplaceLineEndings("\n").Split('\n');
            var p187First = Array.FindIndex(p187Lines, line => line.TrimStart()
                .StartsWith("// P1-84: it masks each trimmed " + "argument", StringComparison.Ordinal));
            if (p187First < 0 || p187First + 1 >= p187Lines.Length) return "the P1-84 comment not found";
            var p187Next = p187Lines[p187First + 1].TrimStart().TrimStart('/').TrimStart().Split(' ')[0];
            return p187Lines[p187First].Length + 1 + p187Next.Length > 120 ? ""
                : "line " + N(p187First + 1) + " is short (" + N(p187Lines[p187First].Length) + " columns, next word '"
                    + p187Next + "')";
        }
        var p187Short = P187ShortLine(self);
        check(p187Short.Length == 0, "P1-87 layout: the first line of the P1-84 comment over P178Alignments is"
            + " reflowed", p187Short);
        var p187Unflowed = p178Lf.Replace(" and " + P184Trimming, " and\n        // " + P184Trimming,
            StringComparison.Ordinal);
        check(p187Unflowed != p178Lf && P187ShortLine(p187Unflowed).Length > 0,
            "P1-87 layout planted self-test: the short first line restored is flagged",
            p187Unflowed == p178Lf ? "copy not planted" : "no problem flagged");

        // The file header lists P1-87 after P1-86 and before oracle 3, citing the P1-84 runs (red 48318096280, green
        // 48327127863), its entry at most 120 columns; a copy moving the P1-87 entry after the P1-84 entry is flagged.
        var p187Entry = HeaderEntryText(self, "P1-87");
        var p187Order = new[] { "P1-84", "P1-85", "P1-86", "P1-87", "3. A stalled" };
        var p187Header = self.Length == 0 ? "not read"
            : string.Join("; ", new[]
            {
                HeaderLineProblems(self, "P1-87"), P179HeaderOrder(self, p187Order), HeaderEntryWidth(self, "P1-87"),
                p187Entry.Contains("red 48318096280", StringComparison.Ordinal)
                    && p187Entry.Contains("green 48327127863", StringComparison.Ordinal)
                    ? "" : "the P1-87 entry does not cite the P1-84 runs (red 48318096280, green 48327127863)",
            }.Where(problem => problem.Length > 0));
        check(p187Header.Length == 0, "P1-87 stated pins: the file header has the P1-87 line after P1-86, in order,"
            + " citing the P1-84 runs, at most 120 columns", p187Header);
        var p187Moved = P175MoveEntry(self, "P1-87", "P1-84");
        check(p187Moved != p178Lf && P179HeaderOrder(p187Moved, p187Order).Length > 0,
            "P1-87 header planted self-test: the P1-87 entry moved after the P1-84 entry is flagged",
            p187Moved == p178Lf ? "copy not planted" : "no problem flagged");

        // ---- P1-82: header order and move entry follow-ups ----
        // P175MoveEntry returns the LF text when an anchor is missing, so its 'copy not planted' check (a copy equal to
        // the LF text) holds on a CRLF checkout too. Planted: a CRLF copy with a missing entry id, and with a missing
        // target id, returns the LF text; with both present it returns the LF copy moved as the LF text is (control).
        var p182Crlf = p178Lf.Replace("\n", "\r\n", StringComparison.Ordinal);
        foreach (var (p182Label, p182Id, p182After) in new[]
        {
            ("a missing entry id", "P1-" + "99", "P1-72"),
            ("a missing target id", "P1-71", "P1-" + "99"),
        })
        {
            var p182Missing = P175MoveEntry(p182Crlf, p182Id, p182After);
            check(p182Missing == p178Lf, "P1-82 move entry planted self-test: a CRLF copy with " + p182Label
                + " returns the LF text", p182Missing == p182Crlf ? "the CRLF copy returned" : "another text returned");
        }
        var p182MovedCrlf = P175MoveEntry(p182Crlf, "P1-71", "P1-72");
        check(p182MovedCrlf != p178Lf && p182MovedCrlf == P175MoveEntry(p178Lf, "P1-71", "P1-72"),
            "P1-82 move entry self-test: a CRLF copy with both ids returns the LF copy moved (control)",
            p182MovedCrlf == p178Lf ? "copy not planted" : "the moved copies differ");
        // The P1-75, P1-76, P1-78, P1-79 and P1-81 header order checks read through one reader, P179HeaderOrder,
        // declared once at class level (StripCode of this file: one declaration, no P175HeaderOrderProblems, and each
        // check's call reads its own order). The P1-80 check keeps its own P180HeaderOrder (stated, not merged here).
        // P1-85: P180HeaderOrder is folded into P179HeaderOrder too (P185HelperProblems, pinned in the P1-85 part).
        var p182Code = StripCode(p178Lf);
        var p182Readers = System.Text.RegularExpressions.Regex.Matches(p182Code,
            @"\bstatic\s+string\s+(P17\d\w*Header\w*Order\w*)\s*\(").Select(match => match.Groups[1].Value).ToArray();
        var p182Calls = new[] { "p175Order", "p176Ids", "p178Order", "p181Order" }
            .Where(order => CountOf(p182Code, "P179HeaderOrder(self, " + order + ")") != 1).ToArray();
        check(p182Readers.SequenceEqual(new[] { "P179HeaderOrder" }) && p182Calls.Length == 0,
            "P1-82 stated pins: the P1-75, P1-76, P1-78, P1-79 and P1-81 header order checks read P179HeaderOrder",
            "readers " + string.Join(", ", p182Readers) + "; calls missing " + string.Join(", ", p182Calls));
        // The file header lists P1-82 after P1-81 and before oracle 3, in order; a copy moving the P1-82 entry after
        // the P1-80 entry is flagged.
        var p182Order = new[] { "P1-79", "P1-80", "P1-81", "P1-82", "3. A stalled" };
        var p182Header = self.Length == 0 ? "not read"
            : string.Join("; ", new[] { HeaderLineProblems(self, "P1-82"), P179HeaderOrder(self, p182Order) }
                .Where(problem => problem.Length > 0));
        check(p182Header.Length == 0, "P1-82 stated pins: the file header has the P1-82 line after P1-81, in order",
            p182Header);
        var p182Moved = P175MoveEntry(self, "P1-82", "P1-80");
        check(p182Moved != p178Lf && P179HeaderOrder(p182Moved, p182Order).Length > 0,
            "P1-82 header planted self-test: the P1-82 entry moved after the P1-80 entry is flagged",
            p182Moved == p178Lf ? "copy not planted" : "no problem flagged");

        // ---- P1-85: order and wording follow-ups ----
        // The header order and move entry reads (the P1-75..P1-84 parts, P1-79's, P1-80's and P1-83's included) go
        // through one reader and one LF-returning move helper, P179HeaderOrder and P175MoveEntry, each declared once
        // at class level (StripCode of this file: no other 'static string' named *HeaderOrder* or *MoveEntry*).
        // Planted: a copy declaring P180HeaderOrder, or P179MoveEntry, again is flagged with its name.
        static string P185HelperProblems(string text)
        {
            var code = StripCode(text.ReplaceLineEndings("\n"));
            string Named(string part) => string.Join(", ", System.Text.RegularExpressions.Regex.Matches(code,
                @"\bstatic\s+string\s+(\w*" + part + @"\w*)\s*\(").Select(match => match.Groups[1].Value));
            var readers = Named("HeaderOrder");
            var movers = Named("MoveEntry");
            return string.Join("; ", new[]
            {
                readers == "P179HeaderOrder" ? "" : "header order readers: " + readers,
                movers == "P175MoveEntry" ? "" : "move entry helpers: " + movers,
            }.Where(problem => problem.Length > 0));
        }
        var p185Helpers = self.Length == 0 ? "not read" : P185HelperProblems(self);
        check(p185Helpers.Length == 0, "P1-85 stated pins: one header order reader (P179HeaderOrder) and one move"
            + " entry helper (P175MoveEntry), each declared once", p185Helpers);
        foreach (var (p185Label, p185Extra, p185Expected) in new[]
        {
            ("P180HeaderOrder declared again", "static string P180" + "HeaderOrder(string source) => source;",
                "header order readers: P179HeaderOrder, P180" + "HeaderOrder"),
            ("P179MoveEntry declared again", "static string P179" + "MoveEntry(string text) => text;",
                "move entry helpers: P175MoveEntry, P179" + "MoveEntry"),
        })
        {
            var p185Problems = P185HelperProblems(p178Lf + "\nstatic class P185 { " + p185Extra + " }\n");
            check(p185Problems == p185Expected, "P1-85 helper planted self-test: " + p185Label + " is flagged",
                "problems '" + p185Problems + "'");
        }
        // The P1-79 header entry and the P1-76 comment over ThreeHopNames mark the one-line declaration reading as
        // superseded by P1-82 (P185Superseded), and the P1-79 width comment over P179WidthProblems says the alias
        // helpers run from the P1-70 note, no longer from the P1-73 note. Planted: each restored is flagged alone.
        const string P185Superseded = "one-line declaration reading is " + "superseded by P1-82";
        const string P185NewNote = "helpers (since P1-82 from the " + "P1-70 note";
        const string P185OldNote = "from the " + "P1-73 note";
        string P185WordingProblems(string text)
        {
            var p185Width = CommentOver(text, "static string P179WidthProblems(");
            return string.Join("; ", new[]
            {
                P172HeaderEntry(text, "P1-79").Contains(P185Superseded, StringComparison.Ordinal)
                    ? "" : "the P1-79 header entry does not mark the one-line reading superseded",
                CommentOver(text, "static int ThreeHopNames(").Contains(P185Superseded, StringComparison.Ordinal)
                    ? "" : "the comment over ThreeHopNames does not mark the one-line reading superseded",
                p185Width.Contains(P185NewNote, StringComparison.Ordinal)
                    && !p185Width.Contains(P185OldNote, StringComparison.Ordinal)
                    ? "" : "the P1-79 width comment does not say the alias helpers run from the P1-70 note",
            }.Where(problem => problem.Length > 0));
        }
        var p185Wording = self.Length == 0 ? "not read" : P185WordingProblems(self);
        check(p185Wording.Length == 0, "P1-85 stated pins: the one-line declaration reading is marked superseded by"
            + " P1-82 and the P1-79 width comment names the P1-70 note", p185Wording);
        foreach (var (p185Label, p185From, p185To, p185Expected) in new[]
        {
            ("the P1-79 entry's mark dropped", "the " + P185Superseded + ")", "the reading kept)",
                "the P1-79 header entry does not mark the one-line reading superseded"),
            ("the ThreeHopNames comment's mark dropped", "The " + P185Superseded + " (below).", "Kept.",
                "the comment over ThreeHopNames does not mark the one-line reading superseded"),
            ("the P1-73 note restored", P185NewNote, "helpers (" + P185OldNote,
                "the P1-79 width comment does not say the alias helpers run from the P1-70 note"),
        })
        {
            var p185Copy = p178Lf.Replace(p185From, p185To, StringComparison.Ordinal);
            var p185Problems = P185WordingProblems(p185Copy);
            check(CountOf(p178Lf, p185From) == 1 && p185Problems == p185Expected,
                "P1-85 wording planted self-test: " + p185Label + " is flagged alone",
                N(CountOf(p178Lf, p185From)) + " anchors; problems '" + p185Problems + "'");
        }
        // The file header lists P1-85 after P1-84 and before oracle 3, citing the P1-82 runs (red 48181885594, green
        // 48184850008) and stating the P1-82 edit to the P1-81 part's order calls (P185Scope); a copy moving the
        // P1-85 entry after the P1-80 entry is flagged.
        const string P185Scope = "P1-82 also edited the " + "P1-81 part's";
        var p185Entry = P172HeaderEntry(self, "P1-85");
        var p185Order = new[] { "P1-82", "P1-83", "P1-84", "P1-85", "3. A stalled" };
        var p185Header = self.Length == 0 ? "not read"
            : string.Join("; ", new[]
            {
                HeaderLineProblems(self, "P1-85"), P179HeaderOrder(self, p185Order),
                p185Entry.Contains("red 48181885594", StringComparison.Ordinal)
                    && p185Entry.Contains("green 48184850008", StringComparison.Ordinal)
                    ? "" : "the P1-85 entry does not cite the P1-82 runs (red 48181885594, green 48184850008)",
                p185Entry.Contains(P185Scope, StringComparison.Ordinal)
                    ? "" : "the P1-85 entry does not state the P1-82 edit to the P1-81 part's order calls",
            }.Where(problem => problem.Length > 0));
        check(p185Header.Length == 0, "P1-85 stated pins: the file header has the P1-85 line after P1-84, in order,"
            + " citing the P1-82 runs", p185Header);
        var p185Moved = P175MoveEntry(self, "P1-85", "P1-80");
        check(p185Moved != p178Lf && P179HeaderOrder(p185Moved, p185Order).Length > 0,
            "P1-85 header planted self-test: the P1-85 entry moved after the P1-80 entry is flagged",
            p185Moved == p178Lf ? "copy not planted" : "no problem flagged");

        // ---- P1-45 (b): the runtime annotation's level and place ----
        // The step that runs cli-inputs (scripts/verify.ps1) also runs the gates that print ::notice:: lines (tests/mcp,
        // tests/generative, tests/mirror-journal, tests/packaging, and tests/cli itself: section 16 of SkillListTests.cs
        // prints its P5-50 probe records notice, P5-52) and GitHub Actions shows at most ten annotations of each level
        // per step, so a notice printed from here can be dropped. P1-43's Windows runtime annotation is a
        // ::warning:: instead (this step's warnings are otherwise only the two FAIL summary lines and the failing
        // P10-30/P10-32 probes) and it is printed from this self-test, the first thing RunSteps does.
        var warningProblems = self.Length == 0 ? new[] { "not read" } : RuntimeWarningProblems(self);
        check(warningProblems.Length == 0,
            "P1-45 static: the Windows runtime annotation is written once, from VisibilitySelfTest before anything else these tests print, and no notice line is left",
            selfPath + ": " + string.Join("; ", warningProblems));
        const string CleanFile = "class F\n{\n    static void RunSteps(string root, Action<bool, string, string> check)\n    {\n"
            + "        void Check(bool condition, string name) => check(condition, name, \"\");\n        VisibilitySelfTest(root, check);\n        Check(true, \"a\");\n    }\n\n"
            + "    static void VisibilitySelfTest(string root, Action<bool, string, string> check)\n    {\n"
            + "        if (OperatingSystem.IsWindows() && RuntimeNotice(\"x\", \"y\") is { } notice) Console.WriteLine(notice);\n        check(true, \"b\", root);\n    }\n}\n";
        const string Write = "Console.WriteLine(notice);";
        check(RuntimeWarningProblems(CleanFile).Length == 0,
            "P1-45 runtime warning mutation self-test: one write, from a VisibilitySelfTest that RunSteps calls first, passes", string.Join("; ", RuntimeWarningProblems(CleanFile)));
        var warningMutants = new (string Label, string Source)[]
        {
            ("the write moved out of VisibilitySelfTest", CleanFile.Replace("if (OperatingSystem.IsWindows() && RuntimeNotice(\"x\", \"y\") is { } notice) " + Write, "check(true, \"c\", root);", StringComparison.Ordinal)
                .Replace("        Check(true, \"a\");", "        var notice = \"x\";\n        " + Write, StringComparison.Ordinal)),
            ("the warning written twice", CleanFile.Replace(Write, Write + " " + Write, StringComparison.Ordinal)),
            ("something printed before the VisibilitySelfTest call", CleanFile.Replace("        VisibilitySelfTest(root, check);", "        Console.WriteLine(\"first\");\n        VisibilitySelfTest(root, check);", StringComparison.Ordinal)),
            ("a " + "::" + "notice:: line left in the file", CleanFile.Replace("check(true, \"b\", root);", "Console.WriteLine(\"::" + "notice::b \" + root);", StringComparison.Ordinal)),
        };
        foreach (var (label, source) in warningMutants)
            check(source != CleanFile && RuntimeWarningProblems(source).Length > 0, "P1-45 runtime warning mutation self-test: " + label + " is flagged", "no problem flagged");
        // P5-52: the P1-45 (b) comment above names this step's notice printers; tests/cli prints one too (section 16 of
        // SkillListTests.cs, its P5-50 probe records line), so the comment must name it. A copy of that comment with the
        // tests/cli entry taken out is flagged (self-test).
        static string NoticePrinterProblems(string comment) =>
            string.Join("; ", new[] { "print " + "::" + "notice:: lines (tests/mcp,", "tests/generative", "tests/mirror-journal", "tests/packaging", "tests/cli", "section 16", "SkillListTests.cs" }
                .Where(part => !comment.Contains(part, StringComparison.Ordinal)).Select(part => "does not name '" + part + "'"));
        var printers = CommentOver(self, "var warningProblems = self.Length == 0");
        check(self.Length > 0 && NoticePrinterProblems(printers).Length == 0,
            "P5-52 static: the P1-45 (b) notice-printer comment names tests/cli (section 16's notice in SkillListTests.cs) among the cli-inputs step's notice printers",
            NoticePrinterProblems(printers) + " | " + printers);
        var unnamed = printers.Replace("tests/cli", "tests/x", StringComparison.Ordinal);
        check(unnamed != printers && NoticePrinterProblems(unnamed).Length > 0,
            "P5-52 self-test: the notice-printer comment with its tests/cli entry taken out is flagged", unnamed);
        // P5-58: a second plant, the comment with its 'section 16' taken out (tests/cli still named), is flagged too.
        var unsectioned = printers.Replace("section 16", "section x", StringComparison.Ordinal);
        check(unsectioned != printers && unsectioned.Contains("tests/cli", StringComparison.Ordinal) && NoticePrinterProblems(unsectioned).Contains("'section 16'", StringComparison.Ordinal),
            "P5-58 self-test: the notice-printer comment with its 'section 16' taken out (tests/cli kept) is flagged", unsectioned);
    }

    // ---- 2g. P1-36: RevitDeadlineTransport has one page seam ----
    // Static, on the comment-stripped source of interfaces/cli/RevitDeadlineTransport.cs: no cutTransport or
    // connectTransport seam and no measured flag remain, and Send makes every real-pipe page through one
    // connectThenRead( call. McpServer's deadline comment says the read is measured after the connect on every
    // real-pipe page. Mutation self-test: the same checker flags a source with any legacy seam put back, and ignores a
    // seam named only in a comment.
    // P1-44: StripCode and MemberBody live once in tests/cli/DeadlineSourceScan.cs (shared with tests/mcp).
    static string StripCode(string source) => DeadlineSourceScan.StripCode(source);
    static string? MemberBody(string code, string signature) => DeadlineSourceScan.MemberBody(code, signature);
    // P1-45: the same helpers reading the source as written (comments and literals masked out), not StripCode output.
    static string CodeMask(string source) => DeadlineSourceScan.CodeMask(source);
    static string? MemberBody(string code, string signature, bool raw) => DeadlineSourceScan.MemberBody(code, signature, raw);

    static string[] SeamProblems(string source)
    {
        var code = StripCode(source.ReplaceLineEndings("\n"));
        var problems = new List<string>();
        foreach (var seam in new[] { "cutTransport", "connectTransport", "measured", "PipeTransportWithReadTimeout" })
            if (System.Text.RegularExpressions.Regex.IsMatch(code, @"\b" + seam + @"\b")) problems.Add("legacy seam " + seam);
        var send = MemberBody(code, "public string? Send(") ?? "";
        var calls = System.Text.RegularExpressions.Regex.Matches(send, @"\bconnectThenRead\(").Count;
        if (calls != 1) problems.Add("Send makes its page through connectThenRead( " + N(calls) + " times, not once");
        return problems.ToArray();
    }

    static void LegacySeamsRetired(string root, Action<bool, string, string> check)
    {
        var source = File.ReadAllText(Path.Combine(root, "interfaces", "cli", "RevitDeadlineTransport.cs")).ReplaceLineEndings("\n");
        var problems = SeamProblems(source);
        check(problems.Length == 0, "P1-36 static: RevitDeadlineTransport has no cutTransport/connectTransport seam or measured flag, and Send makes every page through one connectThenRead(",
            string.Join("; ", problems));

        // Mutation self-test on a minimal transport: clean, comment-only mentions, and each legacy seam put back.
        const string Clean = "class T\n{\n    // cutTransport, connectTransport and measured are gone /* measured */\n    readonly string note = \"// not a comment\";\n"
            + "    public string? Send(string line)\n    {\n        /* connectTransport( */ var pipe = connectThenRead(wait, ReadAfter);\n        return pipe(line);\n    }\n}\n";
        check(SeamProblems(Clean).Length == 0, "P1-36 mutation self-test: one connectThenRead( call and seams named only in comments pass", string.Join("; ", SeamProblems(Clean)));
        var mutants = new (string Label, string Source)[]
        {
            ("cutTransport field", Clean.Replace("class T\n{\n", "class T\n{\n    readonly Func<TimeSpan, Func<string, string, string?>> cutTransport;\n", StringComparison.Ordinal)),
            ("connectTransport parameter", Clean.Replace("Send(string line)", "Send(string line, object? connectTransport = null)", StringComparison.Ordinal)),
            ("measured flag", Clean.Replace("var pipe = ", "var pipe = measured ? transport : ", StringComparison.Ordinal)),
            ("legacy cut pipe", Clean.Replace("return pipe(line);", "return RevitCommandService.PipeTransportWithReadTimeout(wait)(line);", StringComparison.Ordinal)),
            ("second page path", Clean.Replace("return pipe(line);", "return cut ? connectThenRead(left, ReadAfter)(line) : pipe(line);", StringComparison.Ordinal)),
            ("no page seam", Clean.Replace("connectThenRead(wait, ReadAfter)", "transport", StringComparison.Ordinal)),
        };
        foreach (var (label, mutant) in mutants)
            check(mutant != Clean && SeamProblems(mutant).Length > 0, "P1-36 mutation self-test: the seam check flags a " + label, string.Join("; ", SeamProblems(mutant)));

        // McpServer's deadline comment (before RevitCallAll's new RevitDeadlineTransport(), folded over comment lines.
        var comment = McpDeadlineComment(File.ReadAllText(Path.Combine(root, "interfaces", "mcp", "McpServer.cs")));
        check(comment.Contains(MeasuredPhrase, StringComparison.Ordinal),
            "P1-36 static: McpServer.RevitCallAll's deadline comment states the read is measured after the connect on every real-pipe page", comment);

        // P1-44 self-test: the comment is read inside RevitCallAll's own body (signature and construction found on the
        // stripped code), and a '//' line counts only when it is a comment, not text inside a literal.
        static string CallAll(string inside) => "    (string Text, bool IsError) RevitCallAll(JsonElement arguments)\n    {\n" + inside + "        return (\"\", false);\n    }\n";
        const string Built = "        var transport = new RevitDeadlineTransport(pipeName, RevitCommandPolicy.None, null, readTimeout, QueryAllDeadline, cutReads: realPipe);\n";
        const string Said = "        // P1-36: the read is measured after the connect on every\n        // real-pipe page.\n";
        const string Head = "sealed class S\n{\n", Tail = "}\n";
        var commentCleans = new (string Label, string Source)[]
        {
            ("today's layout", Head + CallAll(Said + Built) + Tail),
            ("CRLF line endings", (Head + CallAll(Said + Built) + Tail).Replace("\n", "\r\n", StringComparison.Ordinal)),
            ("a construction named in a comment before the phrase", Head + CallAll("        // replaces P1-23's new RevitDeadlineTransport( call\n" + Said + Built) + Tail),
            ("a '}' in a string before the phrase", Head + CallAll("        var close = \"}\";\n" + Said + Built) + Tail),
        };
        foreach (var (label, text) in commentCleans)
            check(McpDeadlineComment(text).Contains(MeasuredPhrase, StringComparison.Ordinal), "P1-44 deadline comment self-test: " + label + " states the phrase", McpDeadlineComment(text));
        var commentMutants = new (string Label, string Source)[]
        {
            ("phrase only above another member that names the signature in a comment",
                Head + "    // see (string Text, bool IsError) RevitCallAll(\n    // " + MeasuredPhrase + "\n    void Other() { }\n" + CallAll(Built) + Tail),
            ("phrase only in a raw string literal line", Head + CallAll("        var note = \"\"\"\n        // " + MeasuredPhrase + "\n        \"\"\";\n" + Built) + Tail),
            ("phrase only in a verbatim string literal line", Head + CallAll("        var note = @\"\n        // " + MeasuredPhrase + "\n        \";\n" + Built) + Tail),
            ("phrase only after the construction", Head + CallAll(Built + Said) + Tail),
            ("no construction inside RevitCallAll (one in the next member)",
                Head + CallAll(Said + "        var transport = new RevitServiceTransport(pipeName, RevitCommandPolicy.None, revitTransport);\n") + "    void Other()\n    {\n" + Built + "    }\n" + Tail),
        };
        foreach (var (label, text) in commentMutants)
            check(!McpDeadlineComment(text).Contains(MeasuredPhrase, StringComparison.Ordinal), "P1-44 deadline comment self-test: " + label + " is flagged", McpDeadlineComment(text));
    }

    const string MeasuredPhrase = "the read is measured after the connect on every real-pipe page";

    // P1-44: McpServer.RevitCallAll's deadline comment: the whole-line // comments from its signature to its one
    // RevitDeadlineTransport construction, folded into one line ("" without that body or construction). The body and
    // the construction are found on the StripCode output (MemberBody and the parsed construction pattern, so a signature
    // or construction named in a comment or literal is not them); a line counts when it starts with '//' and
    // CommentsBlanked blanks it whole (a comment, not '//' text inside a raw or verbatim literal).
    static string McpDeadlineComment(string source)
    {
        const string Signature = "(string Text, bool IsError) RevitCallAll(";
        var raw = source.ReplaceLineEndings("\n");
        var code = StripCode(raw);
        var body = MemberBody(code, Signature);
        if (body is null) return "";
        var built = System.Text.RegularExpressions.Regex.Matches(body, DeadlineSourceScan.ConstructionPattern);
        if (built.Count != 1) return "";
        var first = LineOf(code, code.IndexOf(Signature, StringComparison.Ordinal));
        var last = first + LineOf(body, built[0].Index);
        var lines = raw.Split('\n');
        var blanked = DeadlineSourceScan.CommentsBlanked(raw).Split('\n');
        var said = new List<string>();
        for (var line = first; line < last && line < lines.Length; line++)
        {
            var text = lines[line].Trim();
            if (text.StartsWith("//", StringComparison.Ordinal) && blanked[line].Trim().Length == 0) said.Add(text.TrimStart('/').Trim());
        }
        return string.Join(" ", said);
    }

    // ---- 2h. P1-37: ReadReplyLine observes its abandoned read (static pin) ----
    // On the comment- and literal-stripped source of core/Bim.Core/RevitCommandsService.cs, ReadReplyLine starts its read
    // as `var read = readLine(cancel.Token)` and, after cancel.Cancel() and before it throws RevitPipeReadTimeoutException,
    // attaches exactly one continuation read.ContinueWith(task => task.Exception, CancellationToken.None,
    // TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default): reading Exception marks a late fault observed.
    // Mutation self-test: the checker flags the continuation removed, hidden in a comment or a (regular, verbatim or raw)
    // string, on another task, not reading Exception, for cancels instead of faults, duplicated, or out of place.
    static string[] ContinuationProblems(string source)
    {
        var body = MemberBody(StripCode(source.ReplaceLineEndings("\n")), "internal static string? ReadReplyLine(");
        if (body is null) return new[] { "no ReadReplyLine definition" };
        var problems = new List<string>();
        if (!System.Text.RegularExpressions.Regex.IsMatch(body, @"\bvar\s+read\s*=\s*readLine\s*\(\s*cancel\s*\.\s*Token\s*\)\s*;"))
            problems.Add("the read is not started as var read = readLine(cancel.Token)");
        var continuations = System.Text.RegularExpressions.Regex.Matches(body, @"\.\s*ContinueWith\s*\(").Count;
        if (continuations != 1) problems.Add("ContinueWith( appears " + N(continuations) + " times, not once");
        var pinned = System.Text.RegularExpressions.Regex.Matches(body,
            @"\bread\s*\.\s*ContinueWith\s*\(\s*(?:static\s+)?(?<t>\w+)\s*=>\s*\k<t>\s*\.\s*Exception\s*,\s*CancellationToken\s*\.\s*None\s*,\s*TaskContinuationOptions\s*\.\s*OnlyOnFaulted\s*,\s*TaskScheduler\s*\.\s*Default\s*\)\s*;");
        if (pinned.Count != 1) { problems.Add("no read.ContinueWith(task => task.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default)"); return problems.ToArray(); }
        var at = pinned[0].Index;
        var cancelled = body.IndexOf("cancel.Cancel();", StringComparison.Ordinal);
        var thrown = body.IndexOf("throw new RevitPipeReadTimeoutException(", StringComparison.Ordinal);
        if (cancelled < 0 || at < cancelled) problems.Add("the continuation is not attached after cancel.Cancel()");
        if (thrown < 0 || at > thrown) problems.Add("the continuation is not attached before the read timeout is thrown");
        return problems.ToArray();
    }

    static void ContinuationPinned(string root, Action<bool, string, string> check)
    {
        var source = File.ReadAllText(Path.Combine(root, "core", "Bim.Core", "RevitCommandsService.cs")).ReplaceLineEndings("\n");
        var problems = ContinuationProblems(source);
        check(problems.Length == 0, "P1-37 static: ReadReplyLine attaches one OnlyOnFaulted continuation reading the abandoned read's Exception, after the cancel and before the read timeout throw",
            string.Join("; ", problems));

        const string Attach = "_ = read.ContinueWith(static task => task.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);";
        const string Clean = "static class S\n{\n    internal static string? ReadReplyLine(Func<CancellationToken, Task<string?>> readLine, TimeSpan readTimeout)\n    {\n"
            + "        using var cancel = new CancellationTokenSource();\n        var read = readLine(cancel.Token);\n        // read.ContinueWith( named in a comment\n"
            + "        if (read.Wait(readTimeout)) return read.Result;\n        cancel.Cancel();\n        var note = \"read.ContinueWith(\" + @\"read.ContinueWith(\"\"\";\n"
            + "        if (read.IsCompletedSuccessfully) return read.Result;\n        " + Attach + "\n        throw new RevitPipeReadTimeoutException(readTimeout);\n    }\n}\n";
        check(ContinuationProblems(Clean).Length == 0, "P1-37 mutation self-test: one pinned continuation (others named only in comments and strings) passes",
            string.Join("; ", ContinuationProblems(Clean)));
        var mutants = new (string Label, string Source)[]
        {
            ("removed continuation", Clean.Replace(Attach, "", StringComparison.Ordinal)),
            ("line-commented continuation", Clean.Replace(Attach, "// " + Attach, StringComparison.Ordinal)),
            ("block-commented continuation", Clean.Replace(Attach, "/* " + Attach + " */", StringComparison.Ordinal)),
            ("continuation in a string", Clean.Replace(Attach, "var hidden = \"" + Attach + "\";", StringComparison.Ordinal)),
            ("continuation in a verbatim string", Clean.Replace(Attach, "var hidden = @\"" + Attach + "\";", StringComparison.Ordinal)),
            ("continuation in a raw string", Clean.Replace(Attach, "var hidden = \"\"\"\n" + Attach + "\n\"\"\";", StringComparison.Ordinal)),
            ("OnlyOnCanceled continuation", Clean.Replace("OnlyOnFaulted", "OnlyOnCanceled", StringComparison.Ordinal)),
            ("continuation not reading Exception", Clean.Replace("task => task.Exception", "task => task.Status", StringComparison.Ordinal)),
            ("continuation on another task", Clean.Replace("_ = read.ContinueWith(", "_ = Task.CompletedTask.ContinueWith(", StringComparison.Ordinal)),
            ("second continuation", Clean.Replace(Attach, Attach + "\n        " + Attach, StringComparison.Ordinal)),
            ("continuation after the throw", Clean.Replace("        " + Attach + "\n        throw new RevitPipeReadTimeoutException(readTimeout);", "        throw new RevitPipeReadTimeoutException(readTimeout);\n        " + Attach, StringComparison.Ordinal)),
            ("continuation before the cancel", Clean.Replace("        " + Attach + "\n", "", StringComparison.Ordinal).Replace("        cancel.Cancel();\n", "        " + Attach + "\n        cancel.Cancel();\n", StringComparison.Ordinal)),
            ("read not started with the cancel token", Clean.Replace("var read = readLine(cancel.Token);", "var read = readLine(CancellationToken.None);", StringComparison.Ordinal)),
        };
        foreach (var (label, mutant) in mutants)
            check(mutant != Clean && ContinuationProblems(mutant).Length > 0, "P1-37 mutation self-test: the continuation check flags a " + label, string.Join("; ", ContinuationProblems(mutant)));
        StripHelperSelfTest(Clean, Attach, check);
    }

    // P1-39: the one strip helper (StripCode) reads interpolation holes as code, nested quotes included, and the method
    // end is found by brace matching, not by indentation. Mutation self-test on ContinuationProblems and SeamProblems.
    static void StripHelperSelfTest(string clean, string attach, Action<bool, string, string> check)
    {
        const string Hide = "_ = read.ContinueWith(t => t, TaskScheduler.Default);";
        var cleans = new (string Label, string Source)[]
        {
            ("continuation code after a hole holding a \"//\" string on the same line", clean.Replace(attach, "var shown = $\"{(read.IsFaulted ? \"//\" : \"\")}\"; " + attach, StringComparison.Ordinal)),
            ("continuation text after a hole holding an escaped quote", clean.Replace(attach, "var note = $\"{\"\\\"\"}" + Hide + "\";\n        " + attach, StringComparison.Ordinal)),
            ("continuation text after a verbatim hole holding a char quote", clean.Replace(attach, "var note = $@\"{F('\"')}" + Hide + "\";\n        " + attach, StringComparison.Ordinal)),
            ("continuation code after a raw hole holding a \"//\" string", clean.Replace(attach, "var shown = $$\"\"\"{{F(\"//\")}}\"\"\"; " + attach, StringComparison.Ordinal)),
            ("tab indentation", clean.Replace("    ", "\t", StringComparison.Ordinal)),
            ("two-space indentation", clean.Replace("    ", "  ", StringComparison.Ordinal)),
            ("a namespace block (eight-space members)", "namespace N\n{\n" + string.Join("\n", clean.TrimEnd('\n').Split('\n').Select(line => line.Length == 0 ? line : "    " + line)) + "\n}\n"),
        };
        foreach (var (label, source) in cleans)
            check(ContinuationProblems(source).Length == 0, "P1-39 strip self-test: the continuation check passes with " + label, string.Join("; ", ContinuationProblems(source)));
        var mutants = new (string Label, string Source)[]
        {
            ("second continuation after a hole holding a \"//\" string", clean.Replace(attach, attach + "\n        var shown = $\"{(read.IsFaulted ? \"//\" : \"\")}\"; " + Hide, StringComparison.Ordinal)),
            ("second continuation inside a hole", clean.Replace(attach, attach + "\n        var shown = $\"{(read.IsFaulted ? \"x\" : \"\")} {read.ContinueWith(t => t, TaskScheduler.Default)}\";", StringComparison.Ordinal)),
            ("removed continuation, tab indentation", clean.Replace(attach, "", StringComparison.Ordinal).Replace("    ", "\t", StringComparison.Ordinal)),
            ("continuation in a following method, tab indentation", clean.Replace("        " + attach + "\n", "", StringComparison.Ordinal).Replace("    }\n}\n", "    }\n    static void After(Task<string?> read)\n    {\n        " + attach + "\n    }\n}\n", StringComparison.Ordinal).Replace("    ", "\t", StringComparison.Ordinal)),
        };
        foreach (var (label, source) in mutants)
            check(source != clean && ContinuationProblems(source).Length > 0, "P1-39 strip self-test: the continuation check flags a " + label, "no problem flagged");

        const string Send = "class T\n{\n    public string? Send(string line)\n    {\n        var pipe = connectThenRead(wait, ReadAfter);\n        return pipe(line);\n    }\n}\n";
        check(SeamProblems(Send.Replace("    ", "\t", StringComparison.Ordinal)).Length == 0, "P1-39 strip self-test: the seam check passes a tab-indented Send",
            string.Join("; ", SeamProblems(Send.Replace("    ", "\t", StringComparison.Ordinal))));
        var hidden = Send.Replace("        return pipe(line);", "        var s = $\"{(line is null ? \"//\" : \"\")}\"; var c = cutTransport;\n        return pipe(line);", StringComparison.Ordinal);
        check(SeamProblems(hidden).Length > 0, "P1-39 strip self-test: the seam check flags a seam in code after a hole holding a \"//\" string", "no problem flagged");

        // P1-41: inside a hole `global::` is the alias qualifier, not a format; a format ':' is the first single ':' at
        // hole depth 0 (literal text, blanked).
        var holes = new (string Source, string Expected)[]
        {
            ("var s = $\"{global::X.Y()}\";", "var s = \"{global::X.Y()}\";"),
            ("var s = $\"{global::X.Y():N2}\";", "var s = \"{global::X.Y()}\";"),
            ("var s = $\"{x:N2} {global::X.Y(a, b)}\";", "var s = \"{x}{global::X.Y(a, b)}\";"),
            ("var s = $@\"{global::X.Y()}\";", "var s = \"{global::X.Y()}\";"),
            ("var s = $$\"\"\"{{global::X.Y()}}\"\"\";", "var s = \"{global::X.Y()}\";"),
            ("var s = $\"{(a ? global::X.Y() : b):D}\";", "var s = \"{(a ? global::X.Y() : b)}\";"),
        };
        foreach (var (source, expected) in holes)
            check(StripCode(source) == expected, "P1-41 strip self-test: " + source + " strips to " + expected, StripCode(source));
        check(ContinuationProblems(clean.Replace(attach, "var shown = $\"{global::System.String.Concat(\"}\", \"//\")}\"; " + attach, StringComparison.Ordinal)).Length == 0,
            "P1-41 strip self-test: the continuation check passes with continuation code after a global:: hole holding \"}\" and \"//\" strings",
            string.Join("; ", ContinuationProblems(clean.Replace(attach, "var shown = $\"{global::System.String.Concat(\"}\", \"//\")}\"; " + attach, StringComparison.Ordinal))));
        var globalHole = clean.Replace(attach, attach + "\n        var shown = $\"{global::System.Threading.Tasks.Task.FromResult(read.ContinueWith(t => t, TaskScheduler.Default))}\";", StringComparison.Ordinal);
        check(globalHole != clean && ContinuationProblems(globalHole).Length > 0, "P1-41 strip self-test: the continuation check flags a second continuation inside a global:: hole", "no problem flagged");

        // P1-41: MemberBody has no body for a member whose ';' or '=>' comes before its first '{' (abstract,
        // expression-bodied), so a later member's block is never taken for it.
        const string Members = "abstract class T\n{\n    public abstract string? Send(string line);\n    public string? Peek(string line) => connectThenRead(wait, ReadAfter)(line);\n"
            + "    public string? Body(string line)\n    {\n        return line;\n    }\n}\n";
        check(MemberBody(Members, "public abstract string? Send(") is null, "P1-41 MemberBody self-test: an abstract member (';' before the first '{') has no body",
            MemberBody(Members, "public abstract string? Send(") ?? "null");
        check(MemberBody(Members, "public string? Peek(") is null, "P1-41 MemberBody self-test: an expression-bodied member ('=>' before the first '{') has no body",
            MemberBody(Members, "public string? Peek(") ?? "null");
        check(MemberBody(Members, "public string? Body(") == "public string? Body(string line)\n    {\n        return line;\n    }",
            "P1-41 MemberBody self-test: a block member's body is its signature through its closing brace", MemberBody(Members, "public string? Body(") ?? "null");
        const string ArrowSend = "class T\n{\n    public string? Send(string line) => pipe(line);\n    string? Other(string line)\n    {\n        var pipe = connectThenRead(wait, ReadAfter);\n        return pipe(line);\n    }\n}\n";
        check(SeamProblems(ArrowSend).Length > 0, "P1-41 MemberBody self-test: the seam check flags an expression-bodied Send whose page seam is in the next method", "no problem flagged");
        var arrowContinuation = clean.Replace("TimeSpan readTimeout)\n    {\n", "TimeSpan readTimeout) => Body(readLine, readTimeout);\n    static string? Body(Func<CancellationToken, Task<string?>> readLine, TimeSpan readTimeout)\n    {\n", StringComparison.Ordinal);
        check(arrowContinuation != clean && ContinuationProblems(arrowContinuation).Length > 0,
            "P1-41 MemberBody self-test: the continuation check flags an expression-bodied ReadReplyLine whose body is the next method", "no problem flagged");

        // P1-43: a ';', '=>' or '{' inside the parameter list or an attribute (bracket depth > 0) is not the member's own:
        // a block member keeps its body there, on raw and on stripped text; abstract and expression-bodied members with
        // such parameters still have none (mutants: the P1-41 head check returned null or the attribute's braces).
        const string Tail = "\n    {\n        return line;\n    }";
        const string Next = "\n    string? After(string line)\n    {\n        return line;\n    }\n}\n";
        var blockMembers = new (string Label, string Signature, string Member)[]
        {
            ("a parameter attribute holding '=>' and ';' text", "public string? Send(", "public string? Send([Note(\"a => b; c\")] string line)" + Tail),
            ("a parameter attribute holding an array initializer's braces", "public string? Send(", "public string? Send([Values(new[] { 1, 2 })] string line, Func<int, int>? map = null)" + Tail),
            ("a member attribute holding '=>' and ';' text", "[Note(\"x => y;\")] public string? Send(", "[Note(\"x => y;\")] public string? Send(string line)" + Tail),
            ("a generic constraint after a parameter attribute", "public string? Send<T>(", "public string? Send<T>([Note(\"(;)\")] T line) where T : class, new()" + Tail),
        };
        foreach (var (label, signature, member) in blockMembers)
        {
            var source = "class T\n{\n    " + member + Next;
            var stripped = StripCode(source);
            var strippedMember = StripCode(member);
            check(MemberBody(source, signature) == member && MemberBody(stripped, StripCode(signature)) == strippedMember,
                "P1-43 MemberBody self-test: a block member with " + label + " keeps its body (raw and stripped)",
                (MemberBody(source, signature) ?? "null") + " ; " + (MemberBody(stripped, StripCode(signature)) ?? "null"));
        }
        var bodiless = new (string Label, string Signature, string Member)[]
        {
            ("an abstract member with an array initializer in a parameter attribute", "public abstract string? Send(", "public abstract string? Send([Values(new[] { 1 })] string line);"),
            ("an expression-bodied member with a '{' in a parameter attribute", "public string? Peek(", "public string? Peek([Note(\"{\")] string line) => line;"),
            ("an expression-bodied member with braces in its parameters and its expression", "public string? Make(", "public string? Make([Values(new[] { 1 })] string line) => new Holder { Line = line }.Line;"),
        };
        foreach (var (label, signature, member) in bodiless)
        {
            var source = "abstract class T\n{\n    " + member + Next;
            check(MemberBody(source, signature) is null && MemberBody(StripCode(source), StripCode(signature)) is null,
                "P1-43 MemberBody self-test: " + label + " has no body (raw and stripped)",
                (MemberBody(source, signature) ?? "null") + " ; " + (MemberBody(StripCode(source), StripCode(signature)) ?? "null"));
        }
        var attributedArrow = "class T\n{\n    public string? Send([Values(new[] { 1 })] string line) => pipe(line);\n    string? Other(string line)\n    {\n        var pipe = connectThenRead(wait, ReadAfter);\n        return pipe(line);\n    }\n}\n";
        check(SeamProblems(attributedArrow).Length > 0, "P1-43 MemberBody self-test: the seam check flags an expression-bodied Send with braces in a parameter attribute whose page seam is in the next method", "no problem flagged");

        // P1-43: a hole ending in '::' like {x::}, as measured. The C# compiler reads the first ':' at hole depth 0 as the
        // format start (an IFormattable receives the format ":"); StripCode, following P1-41's rule that a ':' next to a
        // ':' is code, keeps x:: as code. They differ only on such a hole, which no pinned source holds.
        var echo = new EchoFormat();
        var compiled = $"{echo::}";
        check(compiled == "[:]", "P1-43 strip self-test: the compiler reads {x::} as x with the format \":\" (measured)", compiled);
        check(StripCode("var s = $\"{x::}\";") == "var s = \"{x::}\";" && StripCode("var s = $@\"{x::}\";") == "var s = \"{x::}\";",
            "P1-43 strip self-test: StripCode reads {x::} as the code x:: (P1-41 '::' rule, pinned as measured)", StripCode("var s = $\"{x::}\";") + " ; " + StripCode("var s = $@\"{x::}\";"));

        // P1-45: CodeMask is the source as written with every comment and every literal blanked at its own position
        // (same length, newlines kept), the code of an interpolation hole kept and its braces and surrounding literal
        // text blanked. MemberBody(raw: true) counts brackets on it, so a bracket inside a string or char literal is
        // not the code's (the stripped path is unchanged: there a literal is "" or an interpolated literal's
        // "{hole code}", whose brackets are that code's).
        const string MaskSource = "var s = \"a(b\"; // c)\nvar c = '(';\nvar t = $\"{F(x)}:N2\";\nvar r = \"\"\"a)b\"\"\";\n";
        var mask = CodeMask(MaskSource);
        check(mask.Length == MaskSource.Length && mask.Count(ch => ch == '\n') == MaskSource.Count(ch => ch == '\n')
            && mask.StartsWith("var s = ", StringComparison.Ordinal) && mask.Contains("var t = ", StringComparison.Ordinal) && mask.Contains("F(x)", StringComparison.Ordinal)
            && !mask.Contains("a(b", StringComparison.Ordinal) && !mask.Contains("c)", StringComparison.Ordinal) && !mask.Contains(":N2", StringComparison.Ordinal)
            && !mask.Contains("a)b", StringComparison.Ordinal) && !mask.Contains("{F", StringComparison.Ordinal)
            && mask.Count(ch => ch == '(') == 1 && mask.Count(ch => ch == ')') == 1,
            "P1-45 CodeMask self-test: comments and literals are blanked in place (length, lines and code kept; an interpolation hole's code stays, its braces and text go)",
            mask.Replace("\n", "<LF>", StringComparison.Ordinal));

        var rawMembers = new (string Label, string Signature, string Member)[]
        {
            ("a parameter attribute holding ')'", "public string? Send(", "public string? Send([Note(\")\")] string line)" + Tail),
            ("a parameter attribute holding an unbalanced '('", "public string? Send(", "public string? Send([Note(\"(\")] string line)" + Tail),
            ("a parameter attribute holding an unbalanced '[' as a char literal", "public string? Send(", "public string? Send([Note('[')] string line)" + Tail),
            ("a default value holding brackets", "public string? Send(", "public string? Send(string line, string tag = \"([{\")" + Tail),
            ("a verbatim default value holding brackets", "public string? Send(", "public string? Send(string line, string tag = @\"a)b(\")" + Tail),
        };
        foreach (var (label, signature, member) in rawMembers)
        {
            var source = "class T\n{\n    " + member + Next;
            check(MemberBody(source, signature, true) == member, "P1-45 MemberBody self-test: raw text with " + label + " keeps the member's body",
                MemberBody(source, signature, true) ?? "null");
        }
        var rawBodiless = new (string Label, string Signature, string Member)[]
        {
            ("an expression-bodied member whose parameter attribute holds '('", "public string? Peek(", "public string? Peek([Note(\"(\")] string line) => line;"),
            ("an abstract member whose parameter attribute holds '('", "public abstract string? Send(", "public abstract string? Send([Note(\"(\")] string line);"),
        };
        foreach (var (label, signature, member) in rawBodiless)
        {
            var source = "abstract class T\n{\n    " + member + Next;
            check(MemberBody(source, signature, true) is null, "P1-45 MemberBody self-test: raw text with " + label + " has no body", MemberBody(source, signature, true) ?? "null");
        }
        var commented = "class T\n{\n    // public string? Send(string line) { return line; }\n    public string? Send(string line)" + Tail + Next;
        check(MemberBody(commented, "public string? Send(", true) == "public string? Send(string line)" + Tail,
            "P1-45 MemberBody self-test: raw text whose signature is named first in a comment reads the member, not the comment",
            MemberBody(commented, "public string? Send(", true) ?? "null");

        // P1-45: a stray ')' (an unbalanced source, or a signature found mid-expression) never takes the bracket depth
        // below 0, where a later parameter list's '=>' or ';' would read as the member's own.
        const string Stray = "public string? Send(string line)) Guard(Func<int> make = () => 0)";
        var strayMember = Stray + Tail;
        var straySource = "class T\n{\n    " + strayMember + Next;
        check(MemberBody(straySource, "public string? Send(", true) == strayMember && MemberBody(StripCode(straySource), "public string? Send(") == StripCode(strayMember),
            "P1-45 MemberBody self-test: a stray ')' never takes the bracket depth below 0, so a '=>' in a later parameter list is not the member's (raw and stripped)",
            (MemberBody(straySource, "public string? Send(", true) ?? "null") + " ; " + (MemberBody(StripCode(straySource), "public string? Send(") ?? "null"));

        // P1-47: raw text skips a signature occurrence any character of which lies in a comment or a literal, not only its
        // first: in `Pick(@"x")` the '@' opens a verbatim literal, while `Pick(@string s)` is a verbatim identifier (code).
        // The body runs from the signature on, so the modifiers before it are not part of it.
        const string PickMember = "static string Pick(@string s) { return s + \"}\"; }";
        var pickSource = "class T\n{\n    static string A() { return Pick(@\"x\"); }\n    " + PickMember + "\n    static string B() { return \"\"; }\n}\n";
        check(MemberBody(pickSource, "Pick(@", true) == PickMember["static string ".Length..],
            "P1-47 MemberBody self-test: raw text skips a signature whose later character lies in a literal ('@' of @\"x\") and reads the member",
            MemberBody(pickSource, "Pick(@", true) ?? "null");
        var tailInComment = "class T\n{\n    static void G() /* note */ { }\n}\n";
        check(MemberBody(tailInComment, "G() /*", true) is null && MemberBody(tailInComment, "G() ", true) == "G() /* note */ { }",
            "P1-47 MemberBody self-test: raw text never reads a signature whose tail lies in a comment (the code part alone still reads)",
            (MemberBody(tailInComment, "G() /*", true) ?? "null") + " ; " + (MemberBody(tailInComment, "G() ", true) ?? "null"));

        // P1-49: CodeMask blanks a comment's or literal's spaces to spaces and keeps its newlines, so a signature whose
        // masked characters are only spaces or newlines read the same in the mask and in the code. The raw path compares
        // the signature against the mask marks instead: the trailing spaces of a line comment, or the spaces inside a string
        // literal, are not code (CodeMask blanks any other masked character to a space, so only spaces and newlines
        // matched). Control: the newline that ends a line comment is code, so a signature starting there reads.
        const string HMember = "static void H() { }";
        var afterLineComment = "class T\n{\n    int x; // note  \n    " + HMember + "\n}\n";
        var afterLineCommentPlain = "class T\n{\n    int x; // note\n    " + HMember + "\n}\n";
        var spacesInLiteral = "class T\n{\n[Note(\"  \")] static void P() { }\n}\n";
        check(MemberBody(afterLineComment, "  \n    static void H(", true) is null && MemberBody(afterLineComment, " \n    static void H(", true) is null
            && MemberBody(afterLineCommentPlain, "\n    static void H(", true) == "\n    " + HMember && MemberBody(afterLineComment, "static void H(", true) == HMember,
            "P1-49 MemberBody self-test: raw text skips a signature whose characters in a line comment are only spaces (compared against the mask marks), and a signature from the comment's ending newline on still reads",
            (MemberBody(afterLineComment, "  \n    static void H(", true) ?? "null") + " ; " + (MemberBody(afterLineCommentPlain, "\n    static void H(", true) ?? "null"));
        var newlineInBlock = "class T\n{\n/* a \n b */ static void Q() { }\n}\n";
        check(MemberBody(spacesInLiteral, "  ", true) is null && MemberBody(newlineInBlock, " \n ", true) is null,
            "P1-49 MemberBody self-test: raw text skips a signature of spaces inside a string literal, or of spaces and a newline inside a block comment (masked, though blanked to themselves)",
            (MemberBody(spacesInLiteral, "  ", true) ?? "null") + " ; " + (MemberBody(newlineInBlock, " \n ", true) ?? "null"));
        // P1-51: one raw MemberBody call costs one comment and literal marking pass (CodeMask's blanked text and the mask
        // marks come from the same StripCodeInto pass); the stripped path costs none.
        var passesBefore = DeadlineSourceScan.MaskPasses;
        var onePass = MemberBody(afterLineComment, "static void H(", true);
        var rawPasses = DeadlineSourceScan.MaskPasses - passesBefore;
        var strippedSource = StripCode(afterLineComment);
        passesBefore = DeadlineSourceScan.MaskPasses;
        var noPass = MemberBody(strippedSource, "static void H(");
        var strippedPasses = DeadlineSourceScan.MaskPasses - passesBefore;
        check(onePass == HMember && rawPasses == 1 && noPass == HMember && strippedPasses == 0,
            "P1-51 MemberBody self-test: raw text costs one comment and literal marking pass (blanked mask and marks shared), the stripped path none",
            N(rawPasses) + " raw passes, " + N(strippedPasses) + " stripped; " + (onePass ?? "null") + " ; " + (noPass ?? "null"));
        // P1-53: MaskPasses counts every mask pass on this thread, CommentsBlanked's and CodeMask's too, so the counter
        // difference around one call reads that call's passes only when nothing else masks in between: one CodeMask or
        // CommentsBlanked call is one pass, a raw MemberBody with a CodeMask call between is two, StripCode none.
        int PassesOf(Action call) { var before = DeadlineSourceScan.MaskPasses; call(); return DeadlineSourceScan.MaskPasses - before; }
        var maskCall = PassesOf(() => CodeMask(afterLineComment));
        var blankedCall = PassesOf(() => DeadlineSourceScan.CommentsBlanked(afterLineComment));
        var twoCalls = PassesOf(() => { MemberBody(afterLineComment, "static void H(", true); CodeMask(afterLineComment); });
        var stripCall = PassesOf(() => StripCode(afterLineComment));
        check(maskCall == 1 && blankedCall == 1 && twoCalls == 2 && stripCall == 0,
            "P1-53 MaskPasses self-test: every mask pass is counted (CodeMask 1, CommentsBlanked 1, raw MemberBody plus CodeMask 2, StripCode 0), so a difference reads one call alone",
            N(maskCall) + ", " + N(blankedCall) + ", " + N(twoCalls) + ", " + N(stripCall));
        // P1-56: MaskPasses is [ThreadStatic], so the difference reads the passes of synchronous calls on this thread
        // only: a mask pass run on another thread (a Thread, a Task.Run, an awaited continuation resumed elsewhere) is
        // counted on that thread and is invisible here. Pinned: CodeMask on a joined worker thread is 0 passes here and
        // 1 on the worker.
        var workerPasses = -1;
        var hereWhileWorker = PassesOf(() =>
        {
            var worker = new System.Threading.Thread(() => workerPasses = PassesOf(() => CodeMask(afterLineComment)));
            worker.Start();
            worker.Join();
        });
        check(hereWhileWorker == 0 && workerPasses == 1,
            "P1-56 MaskPasses self-test: the counter is per thread (ThreadStatic): a CodeMask on another thread is 1 pass there and 0 in this thread's difference, so the reading holds for synchronous calls only",
            N(hereWhileWorker) + " here, " + N(workerPasses) + " on the worker");

        // P1-47: on members with interpolated literals the raw path and the stripped path read the same member:
        // StripCode(MemberBody(raw)) == MemberBody(StripCode(source)). (The paths stay two: CodeMask cannot run on
        // StripCode output, whose interpolated literals have lost their '$'.)
        var interpolated = new (string Label, string Member)[]
        {
            ("a hole holding a call and a format", "static string I1(int x) { return $\"{F(x):N2} ({x})\"; }"),
            ("escaped braces and a hole holding a brace literal", "static string I2(bool b) { return $\"{{a}} {(b ? \"}\" : \"{\")} }}\"; }"),
            ("a verbatim interpolated literal over lines", "static string I3(int x) { return $@\"a {x}\n)}}{{ {Wrap(x)}\"; }"),
            ("a raw interpolated literal with two-dollar holes", "static string I4(int y) { return $$\"\"\"{ {{y}} }( {{G(() => { return y; })}}\"\"\"; }"),
            ("a hole holding a lambda block", "static string I5(int z) { var s = $\"{H(() => { if (z > 0) { return \"}\"; } return \"{\"; })}\"; return s; }"),
        };
        foreach (var (label, member) in interpolated)
        {
            var source = "class T\n{\n    " + member + "\n    static string After() { return \"\"; }\n}\n";
            var signature = member[..(member.IndexOf('(') + 1)];
            var raw = MemberBody(source, signature, true);
            var stripped = MemberBody(StripCode(source), signature);
            check(raw == member && stripped is not null && StripCode(raw) == stripped,
                "P1-47 MemberBody self-test: raw and stripped paths read the same member with " + label,
                (raw ?? "null") + " ; " + (stripped ?? "null"));
        }
    }

    // ---- 2i. P1-38: the deadline transport's configured transport, the core read-timeout helper, the test helpers ----
    // (a) A static caller scan (comment- and literal-stripped, every .cs file outside bin, obj and dot directories) lists
    // every file naming RevitCommandService.PipeTransportWithReadTimeout. It is KEPT: production code calls it (the CLI
    // --read-timeout-seconds transport, interfaces/cli/RevitCommandOptions.cs, and the MCP server read timeout,
    // interfaces/mcp/McpServer.cs), and that exact production caller set is the pinned reason; RevitDeadlineTransport.cs
    // is not among them. (b) The CLI builds its RevitDeadlineTransport (always cutReads true, every page through
    // connectThenRead) with a null configured transport instead of one it never calls; the constructor refuses a null
    // transport only with cutReads false (ArgumentNullException naming transport), and a null-transport listing within
    // its deadline is byte-equal to RevitServiceTransport paging. (c) The Legacy adapter given a cut connect it does not
    // model fails a named Check and answers no_response (null) instead of throwing out of Run. (d) StripComments reads
    // @$"..." as verbatim and a raw string literal ("""...""", any $ prefix, any quote run) as one literal, so a // inside
    // it is no comment and code after it is not hidden (mutation self-test).
    // P1-40: (a) scans the tracked .cs files (git ls-files), so an untracked copy in an untracked non-dot folder adds no
    // caller (control: the directory walk finds the copy, the scan does not), and pins no test reference (the helper is
    // kept for its production callers alone). (b) is read from the parsed argument list (positional by position, named by
    // name, whitespace ignored; self-test on formatting and named-argument variants and mutants). (e) RevitDeadlineTransport
    // uses its configured transport only on the cutReads false return (static, and a counting cutReads true spy is never
    // called), so McpServer.RevitCallAll passes realPipe ? null : revitTransport with cutReads: realPipe.
    // P1-42: the untracked-copy control runs in a scratch git repository under the temp folder (outside the root or
    // under a gitignored folder, pinned); git on PATH is required and named in the failure text; the argument map is
    // C#'s (positional after in-position named arguments, CS8323 and empty arguments refused by name) over the
    // constructor's own parameters (reflection); section 3a reads McpServer's construction through it too.
    static readonly string[] ReadTimeoutHelperProductionCallers = { "interfaces/cli/RevitCommandOptions.cs", "interfaces/mcp/McpServer.cs" };
    const string ReadTimeoutHelperDefinition = "core/Bim.Core/RevitCommandsService.cs";
    const string LegacyUnmodelled = "P1-38 Legacy adapter: every cut connect a fake meets is modelled by that fake";

    // P1-40: the .cs files the 2i caller scan reads: the tracked ones (`git -C root ls-files -z -- *.cs`, present on
    // disk), relative with '/' separators, sorted; null with the reason when git cannot list them (the pin then fails).
    // P1-42: the scan needs git on PATH (docs/agent/ENVIRONMENT.md); the reason says so.
    const string GitRequired = "the 2i caller scan needs git on PATH (docs/agent/ENVIRONMENT.md): ";
    static List<string>? ScannedSourceFiles(string root, out string reason)
    {
        reason = "";
        var git = GitRun(root, "ls-files", "-z", "--", "*.cs");
        if (git.Exit != 0) { reason = GitRequired + "git ls-files exit " + N(git.Exit) + ": " + git.Error; return null; }
        var files = git.Out.Split('\0', StringSplitOptions.RemoveEmptyEntries).Select(file => file.Replace('\\', '/'))
            .Where(file => File.Exists(Path.Combine(root, file))).ToList();
        files.Sort(StringComparer.Ordinal);
        if (files.Count == 0) reason = GitRequired + "git ls-files listed no .cs file";
        return files.Count == 0 ? null : files;
    }

    // Every .cs file under root on disk (tracked or not), relative with '/' separators: the P1-38 walk, kept as the
    // control that proves an untracked copy exists on disk.
    static IEnumerable<string> WalkedSourceFiles(string root) =>
        Directory.EnumerateFiles(root, "*.cs", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
            .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'));

    // P1-42: runs git in dir (the 2i scan and its control need git on PATH, docs/agent/ENVIRONMENT.md); exit -1 with
    // the reason when git cannot start.
    static (int Exit, string Out, string Error) GitRun(string dir, params string[] arguments) => GitRunWith("git", dir, arguments);

    // P1-44: GitRun with the git executable named (the 'git missing' self-test names one that does not exist).
    static (int Exit, string Out, string Error) GitRunWith(string gitExecutable, string dir, string[] arguments)
    {
        try
        {
            var start = new ProcessStartInfo(gitExecutable) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            start.ArgumentList.Add("-C");
            start.ArgumentList.Add(dir);
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            using var git = Process.Start(start);
            if (git is null) return (-1, "", "git did not start");
            var stderr = git.StandardError.ReadToEndAsync();
            var output = git.StandardOutput.ReadToEnd();
            git.WaitForExit();
            return (git.ExitCode, output, stderr.Result.Trim());
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return (-1, "", "git not started: " + error.Message);
        }
    }

    // P1-42: why path is no safe place for the 2i scan control (empty: outside the repository root, or inside it only
    // under a gitignored folder, so a crash cannot leave a visible untracked file in the root).
    // P1-44: root and path are compared with their symbolic links resolved (RealPath: a temp folder reached through a
    // link to the root, or a root reached through a link, is still inside it); a git that cannot start is named
    // 'git missing', apart from a path git reports as not gitignored (exit 1) and any other check-ignore failure.
    // P1-46: every message names git's exit code (the not-gitignored one too).
    static string ControlLocationProblem(string root, string path, string gitExecutable = "git")
    {
        var realRoot = RealPath(root);
        var relative = Path.GetRelativePath(realRoot, RealPath(path)).Replace('\\', '/');
        if (relative == ".." || relative.StartsWith("../", StringComparison.Ordinal) || Path.IsPathRooted(relative)) return "";
        var ignored = GitRunWith(gitExecutable, realRoot, new[] { "check-ignore", "-q", "--", relative });
        var error = ignored.Error.Length > 0 ? ", " + ignored.Error : "";
        return ignored.Exit switch
        {
            0 => "",
            1 => "inside the repository root and not gitignored (git check-ignore exit 1): " + relative,
            -1 => "git missing (" + ignored.Error + "): cannot tell whether " + relative + " inside the repository root is gitignored; " + GitRequired.TrimEnd(' ', ':'),
            _ => "git check-ignore failed (exit " + N(ignored.Exit) + error + "): cannot tell whether " + relative + " inside the repository root is gitignored",
        };
    }

    // P1-44: path made absolute with every symbolic link among its existing ancestors (and itself) resolved, the part
    // that does not exist yet appended unchanged (at most 40 link hops).
    static string RealPath(string path, int hops = 0)
    {
        var full = Path.GetFullPath(path);
        var current = Path.GetPathRoot(full) ?? "";
        var parts = full[current.Length..].Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
        for (var k = 0; k < parts.Length; k++)
        {
            var next = Path.Combine(current, parts[k]);
            FileSystemInfo info = Directory.Exists(next) ? new DirectoryInfo(next) : new FileInfo(next);
            string? link = null;
            try { link = info.LinkTarget; }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            if (!info.Exists && link is null) return Path.Combine(new[] { next }.Concat(parts[(k + 1)..]).ToArray());
            FileSystemInfo? target = null;
            try { target = link is null || hops >= 40 ? null : info.ResolveLinkTarget(returnFinalTarget: true); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            current = target is null ? next : RealPath(target.FullName, hops + 1);
        }
        return current;
    }

    // P1-46: the outcome of the symbolic-link self-test, recorded either way. A created link passes only when the
    // resolution checks hold. A link that could not be created fails off Windows; on Windows (which may refuse a link
    // without the privilege) it passes with a ::warning:: line naming the skip reason, so the skip is never silent. A
    // warning, not a notice: this step's notice budget is spent by other gates (P1-45, VisibilitySelfTest (b)).
    static (bool Pass, string? Warning, string Record) LinkOutcome(bool created, bool resolved, bool windows, string reason)
    {
        if (created) return (resolved, null, "symbolic link created; resolution " + (resolved ? "exercised" : "FAILED"));
        var record = "symbolic link not created (" + reason.ReplaceLineEndings(" ") + ")";
        // P1-48: the warning line escapes the reason as written (% CR LF, CliInputsSummary.Line's helper); the record
        // (check names and details) keeps it on one line.
        return windows ? (true, "::warning::cli-inputs P1-46 " + SummaryEscape("symbolic link not created (" + reason + ")") + "; the symlink resolution of ControlLocationProblem is not exercised on this Windows runner", record) : (false, null, record);
    }

    // P1-48: the % CR LF escape of CliInputsSummary.Line (tests/cli/Program.cs), so this file keeps no copy. P1-50: that
    // Escape is internal and called directly (the P1-48 reflection is dropped): a renamed or removed Escape is a compile
    // error naming it, not a run-time exception.
    static string SummaryEscape(string text) => CliInputsSummary.Escape(text);

    // P1-48: GitHub Actions shows at most this many ::warning:: annotations per step (later ones stay in the log only).
    const int WarningsPerStep = 10;
    const string LinkPassCheck = "check(link.Pass, \"P1-44 control location self-test: a symbolic link between the temp folder and the root is resolved (a path inside the root through a link is refused, one beside it accepted)\", link.Record + \"; \" + detail);";

    // P1-48: the link pass is asserted once: the P1-44 check keeps its name and carries the P1-46 record in its detail
    // (StripCode output: a check(link.Pass, call in a literal is not counted). "" when it holds.
    static string LinkPassProblems(string source)
    {
        var text = source.ReplaceLineEndings("\n");
        var calls = System.Text.RegularExpressions.Regex.Matches(StripCode(text), @"\bcheck\s*\(\s*link\s*\.\s*Pass\s*,").Count;
        var named = CountOf(DeadlineSourceScan.CommentsBlanked(text), LinkPassCheck);
        return (calls == 1 ? "" : N(calls) + " check(link.Pass, calls; ") + (named == 1 ? "" : N(named) + " P1-44 link checks with the record in the detail");
    }

    static int CountOf(string text, string token)
    {
        var count = 0;
        for (var at = text.IndexOf(token, StringComparison.Ordinal); at >= 0; at = text.IndexOf(token, at + token.Length, StringComparison.Ordinal)) count++;
        return count;
    }

    // P1-48: LinkOutcome escapes its warning text with SummaryEscape (CliInputsSummary's helper), no replace of its own.
    const string LinkOutcomeSignature = "static (bool Pass, string? Warning, string Record) LinkOutcome(";
    static string LinkEscapeProblems(string source)
    {
        var body = MemberBody(StripCode(source.ReplaceLineEndings("\n")), LinkOutcomeSignature);
        if (body is null) return "no LinkOutcome block";
        return (body.Contains("SummaryEscape(", StringComparison.Ordinal) ? "" : "no SummaryEscape( call; ")
            + (body.Contains(".Replace(", StringComparison.Ordinal) ? "an own .Replace( escape" : "");
    }

    // P1-48: the warning budget of the step that runs cli-inputs (scripts/verify.ps1; the macOS job runs tests/cli alone).
    // GitHub Actions keeps the first WarningsPerStep warning annotations of a step. Only tests/cli and tests/mirror-journal
    // print ::warning:: lines, and verify.ps1 runs mirror-journal after cli-inputs, so no other gate's warning comes first.
    // In cli-inputs this file writes three lines (VisibilitySelfTest's Windows runtime warning, the first thing RunSteps
    // does; ControlLocationSelfTest's P1-46 link-skip warning, Windows only; Run's FailSummary at its end) and runs
    // before DeletedCwdPathTests (P10-30/P10-32 probes, one per failing verb or mode) and before Program.cs's step-wide
    // CliInputsSummary line (its last line, P1-45/P1-47). So: a green run prints at most 2 warnings from here plus
    // mirror-journal's (its sites), within the budget; in a failing run the deadline summary is at most the 3rd warning
    // of the step, and the step summary comes after the failing probes (one per failing verb or mode; P1-50: counted by
    // SummaryPositionProblems, and the mirror-journal sites bounded at once per run by MirrorWarningBound), every FAIL
    // line staying in the log. warningCounts maps a repository path ('/') to its count of ::warning:: in code and
    // literals (comments blanked); "" when the budget holds.
    static string WarningBudgetProblems(IReadOnlyDictionary<string, int> warningCounts, string verify, string cliProgram, string self)
    {
        var problems = new List<string>();
        foreach (var (path, _) in warningCounts.OrderBy(entry => entry.Key, StringComparer.Ordinal))
            if (path is not ("tests/cli/Program.cs" or "tests/cli/DeletedCwdPathTests.cs" or "tests/cli/RevitCommandDeadlineTests.cs") && !path.StartsWith("tests/mirror-journal/", StringComparison.Ordinal))
                problems.Add("a ::warning:: source outside cli-inputs and mirror-journal: " + path);
        var cliInputs = verify.IndexOf("Invoke-EvidenceCommand cli-inputs ", StringComparison.Ordinal);
        var mirror = verify.IndexOf("Invoke-EvidenceCommand mirror-journal-tests ", StringComparison.Ordinal);
        if (cliInputs < 0 || mirror < 0 || mirror < cliInputs) problems.Add("verify.ps1 does not run mirror-journal-tests after cli-inputs");
        var program = StripCode(cliProgram.ReplaceLineEndings("\n"));
        var deadline = program.IndexOf("RevitCommandDeadlineTests.Run(", StringComparison.Ordinal);
        var deleted = program.IndexOf("DeletedCwdPathTests.Run(", StringComparison.Ordinal);
        if (deadline < 0 || deleted < 0 || deleted < deadline) problems.Add("tests/cli/Program.cs does not run RevitCommandDeadlineTests before DeletedCwdPathTests");
        var code = StripCode(self.ReplaceLineEndings("\n"));
        var writes = System.Text.RegularExpressions.Regex.Matches(code, @"\bConsole\s*\.\s*(?:(?:Out|Error)\s*\.\s*)?Write(?:Line)?\s*\(").Count;
        var flat = string.Concat(code.Where(c => !char.IsWhiteSpace(c)));
        // P1-52: the known list is DeadlineWrites, whose length is DeadlineWarningLines (WriteListProblem).
        var known = DeadlineWrites;
        if (WriteListProblem(known, DeadlineWarningLines) is { Length: > 0 } listProblem) problems.Add(listProblem);
        if (writes != known.Length || known.Any(write => CountOf(flat, write) != 1))
            problems.Add(N(writes) + " console writes in RevitCommandDeadlineTests.cs, not the runtime warning, the link-skip warning and FailSummary once each");
        var mirrorSites = warningCounts.Where(entry => entry.Key.StartsWith("tests/mirror-journal/", StringComparison.Ordinal)).Sum(entry => entry.Value);
        var ownBeforeSummary = known.Length - 1; // the runtime and link-skip warnings, both before FailSummary
        if (ownBeforeSummary + mirrorSites > WarningsPerStep) problems.Add("a green run can print " + N(ownBeforeSummary + mirrorSites) + " warnings, over " + N(WarningsPerStep));
        if (ownBeforeSummary + 1 > WarningsPerStep) problems.Add("the deadline summary is past warning " + N(WarningsPerStep));
        return string.Join("; ", problems);
    }

    // P1-48: the counts WarningBudgetProblems reads: every .cs/.ps1/.psm1 file of the repository (no dot, bin or obj
    // folder) with ::warning:: outside its comments (C# comments blanked; a PowerShell line starting with '#' skipped).
    // P1-50: only those three extensions are scanned; a ::warning:: written by any other file (a workflow .yml, a .sh,
    // a .py) is not counted.
    static Dictionary<string, int> WarningCounts(string root)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var full = Path.GetFullPath(root);
        foreach (var file in Directory.EnumerateFiles(full, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
        {
            var relative = Path.GetRelativePath(full, file).Replace('\\', '/');
            if (relative.Split('/').SkipLast(1).Any(part => part.StartsWith('.') || part is "bin" or "obj")) continue;
            var extension = Path.GetExtension(file);
            string text;
            if (extension == ".cs") text = DeadlineSourceScan.CommentsBlanked(File.ReadAllText(file).ReplaceLineEndings("\n"));
            else if (extension is ".ps1" or ".psm1") text = string.Join("\n", File.ReadAllText(file).ReplaceLineEndings("\n").Split('\n').Where(line => !line.TrimStart().StartsWith('#')));
            else continue;
            var count = CountOf(text, "::warning::");
            if (count > 0) counts[relative] = count;
        }
        return counts;
    }

    // P1-50: CliInputsSummary.Escape is internal and SummaryEscape calls it directly (the P1-48 reflection is dropped),
    // so a renamed or removed Escape is a compile error naming it (CS0117), never a run-time exception. "" when it holds.
    static string EscapeDirectProblems(string cliProgram, string self)
    {
        static string Flat(string source) => string.Concat(StripCode(source.ReplaceLineEndings("\n")).Where(c => !char.IsWhiteSpace(c)));
        var program = Flat(cliProgram);
        var code = Flat(self);
        return (program.Contains("internalstaticstringEscape(stringtext)=>", StringComparison.Ordinal) ? "" : "CliInputsSummary.Escape is not internal static string Escape(string text); ")
            + (code.Contains("staticstringSummaryEscape(stringtext)=>CliInputsSummary.Escape(text);", StringComparison.Ordinal) ? "" : "SummaryEscape does not call CliInputsSummary.Escape directly; ")
            + ReflectionNearSummary(self);
    }

    // P1-52: the reflection ban is scoped to SummaryEscape and CliInputsSummary: a reflection token (GetMethod(s),
    // GetMember(s), GetField(s), InvokeMember, GetRuntimeMethod(s), BindingFlags, MethodInfo, System.Reflection) in code
    // (CodeMask) is flagged when the unit around it names CliInputsSummary or SummaryEscape in code: the member block it
    // sits in (its header and body), or else its statement (from the previous ';', '{' or '}' to the next). A GetMethod
    // elsewhere (another type, a JSON GetProperty) is not flagged. Limit: a type named only in a string literal
    // (Type.GetType("CliInputsSummary")) is not seen; SummaryEscape's own text is pinned above.
    // P1-54: the member block is DeadlineSourceScan.MemberBlockAt, so a property and its get/set/init accessor bodies are
    // read whole like a method's. A field or property declared outside a method body whose declaration names
    // CliInputsSummary or SummaryEscape in code (static readonly Type T = typeof(CliInputsSummary); Type T => ..;
    // Type T { get { .. } }) adds its name to the names a unit is read for, so reflection through it in another member is
    // flagged. Limits (P1-54): a method returning the type and a local in another method are not followed; a name is
    // matched as a word, so an unrelated identifier spelled the same next to a reflection token is flagged too (fail
    // closed). Aliases of aliases are followed since P1-57 (below).
    // P1-57: a name is added only from a declaration typed as Type or System.Type (nullable or not; TypeDeclared): the
    // member block's header, or else the statement of a field or expression-bodied property, starts after attributes and
    // modifiers with that type and then the name (static readonly Type T = ..; Type T => ..; Type T { get { .. } }).
    // Names are followed transitively: a Type field or property whose declaration names an added name
    // (static readonly Type U = T;) is added too, until no name is added. A declaration of any other type adds nothing,
    // so a lambda parameter in a field initialiser (Func<Type, object?> F = t => { .. typeof(CliInputsSummary) .. }) and
    // a Func<Type>, object or Type[] field are not taken as aliases (self-tests). Limits: a method returning the type, a
    // local, a Type field assigned in a method body, a Type property with an initialiser after its accessor list
    // ({ get; } = typeof(..)) and an alias held in another declared type (object, Type[], a generic) are not followed;
    // names are still matched as words (fail closed).
    // P1-60 (self-tests in LinkWarningReach): a three-hop chain (U = T, V = U, W = V), a Type? field and an alias cycle
    // through CliInputsSummary (T => U ?? typeof(..); U => T) are followed and flagged. The loop ends: names only grows
    // and a name already held adds nothing, so a cycle stops and one that never names CliInputsSummary adds nothing. A
    // short alias name such as T is matched as a bare word, so once such an alias exists a type parameter T next to
    // reflection on any type is flagged too (fail closed). Stated limit, self-tested as not flagged: a Type[] field is not
    // followed (TypeDeclared reads a Type spelling, not an array of it). P1-63 lifted the P1-60 using-alias limit (below).
    // P1-63: a using alias of Type (using RT = System.Type; also = Type, = global::System.Type and a global using;
    // TypeUsingAlias) adds its name to the Type spellings TypeDeclared reads, so a field or property typed RT or RT? is
    // followed (self-tests); a using alias of another type adds nothing. The walk runs through AliasWalk, bounded so
    // that a walk that never settles is named, not left running (planted non-shrinking pass); P1-67 fixed the bound. A
    // Type[] field in any initialiser form ([..], { .. }, new Type[] { .. }, new[] { .. }) is not
    // followed (stated, self-tested), and a broken chain (W = X, X unrelated) is not flagged. The stale-wording pin also
    // reads reworded forms of the lifted limit (StaleAliasReworded).
    // P1-67: a using alias of a using alias of Type (using RT2 = RT; with RT = System.Type, declared in either order,
    // over several links) is followed too (TypeUsingAliases); a using alias naming no Type alias adds nothing. The walk
    // is bounded by the fixed AliasWalkPasses (its reason is stated over it), not by the source's distinct words.
    static readonly System.Text.RegularExpressions.Regex ReflectionToken = new(@"\b(?:GetMethods?|GetMembers?|GetFields?|InvokeMember|GetRuntimeMethods?|BindingFlags|MethodInfo)\b|\bSystem\s*\.\s*Reflection\b");
    static readonly char[] StatementEnds = { ';', '{', '}' };
    // P1-67: TypeUsingAlias reads every using alias directive (name, then its target with any global:: dropped) and
    // TypeUsingAliases keeps the names whose target is Type, System.Type or a name it keeps, until none is added (a
    // target is a dotted name; a generic target such as List<int> is no directive here). It is read file-wide: namespace
    // scope is ignored, so a using alias declared inside a namespace block types a field outside it too (fail closed,
    // planted self-test), and an alias of an alias is followed in whichever order the two directives come.
    // P1-70: stated limit kept: a generic or tuple target (using L = System.Collections.Generic.List<System.Type>;,
    // using P = (System.Type, int);) is no directive, so a field typed L or P is not followed (planted self-tests).
    static readonly System.Text.RegularExpressions.Regex TypeUsingAlias = new(@"\busing\s+(\w+)\s*=\s*(?:global\s*::\s*)?(\w+(?:\s*\.\s*\w+)*)\s*;");
    static string[] TypeUsingAliases(string mask)
    {
        var directives = TypeUsingAlias.Matches(mask).Select(directive => (Name: directive.Groups[1].Value, Target: System.Text.RegularExpressions.Regex.Replace(directive.Groups[2].Value, @"\s+", ""))).ToArray();
        var aliases = new SortedSet<string>(StringComparer.Ordinal);
        // Each round adds at least one directive's name or stops, so it ends within the number of directives.
        int held;
        do
        {
            held = aliases.Count;
            foreach (var (name, target) in directives)
                if (target is "Type" or "System.Type" || aliases.Contains(target)) aliases.Add(name);
        }
        while (aliases.Count > held);
        return aliases.ToArray();
    }
    static System.Text.RegularExpressions.Regex TypeDeclared(IEnumerable<string> aliases) => new(
        @"^(?:\[[^\]]*\]\s*)*(?:(?:public|internal|private|protected|static|readonly|new|volatile|required)\s+)*(?:(?:global\s*::\s*)?(?:System\s*\.\s*)?Type"
        + string.Concat(aliases.Select(alias => "|" + System.Text.RegularExpressions.Regex.Escape(alias)))
        + @")\s*\??\s+(\w+)\s*(?:=>|=(?!=)|$)");
    static string ReflectionNearSummary(string source)
    {
        var mask = CodeMask(source.ReplaceLineEndings("\n"));
        var blocks = DeadlineSourceScan.SourceBlocks(mask);
        string Statement(int at)
        {
            var from = at == 0 ? 0 : mask.LastIndexOfAny(StatementEnds, at - 1) + 1;
            var to = mask.IndexOfAny(StatementEnds, at);
            return mask[from..(to < 0 ? mask.Length : to)];
        }
        string Unit(int at) => DeadlineSourceScan.MemberBlockAt(blocks, at) is { } member ? member.Header + " " + mask[member.Open..(member.Close + 1)] : Statement(at);
        static System.Text.RegularExpressions.Regex Words(IEnumerable<string> words) =>
            new(@"\b(?:" + string.Join("|", words.Select(System.Text.RegularExpressions.Regex.Escape)) + @")\b");
        var names = new SortedSet<string>(StringComparer.Ordinal) { "CliInputsSummary", "SummaryEscape" };
        var typeDeclared = TypeDeclared(TypeUsingAliases(mask));
        var unsettled = AliasWalk(() =>
        {
            var added = false;
            foreach (System.Text.RegularExpressions.Match named in Words(names).Matches(mask))
            {
                var context = DeadlineSourceScan.ContextAt(blocks, named.Index);
                if (context.Type is null || context.Member is not null) continue;
                var declaration = DeadlineSourceScan.MemberBlockAt(blocks, named.Index) is { } member ? member.Header : DeadlineSourceScan.Collapsed(Statement(named.Index));
                var declared = typeDeclared.Match(declaration);
                if (declared.Success && names.Add(declared.Groups[1].Value)) added = true;
            }
            return added;
        }, AliasWalkPasses);
        if (unsettled.Length > 0) return "reflection next to CliInputsSummary or SummaryEscape in RevitCommandDeadlineTests.cs not read: " + unsettled;
        var near = Words(names);
        var found = new List<string>();
        foreach (System.Text.RegularExpressions.Match token in ReflectionToken.Matches(mask))
            if (near.IsMatch(Unit(token.Index)))
                found.Add(token.Value + " at line " + N(mask[..token.Index].Count(c => c == '\n') + 1));
        return found.Count == 0 ? "" : "reflection next to CliInputsSummary or SummaryEscape in RevitCommandDeadlineTests.cs (" + string.Join(", ", found) + ")";
    }

    // P1-60: the comment over ReflectionNearSummary is the comment block right over its first field (ReflectionToken);
    // StaleAliasWording is the P1-54 one-step limit wording P1-57 lifted. "" when that comment holds none of it.
    const string ReflectionCommentAnchor = "static readonly System.Text.RegularExpressions.Regex ReflectionToken";
    static readonly string[] StaleAliasWording = { "one step only", "a field set from such a field" };
    // P1-63: a reworded form of the same limit ('only one alias step', 'a single step', 'one-hop'), read case-insensitive.
    // P1-67: stated breadth: the regex fails closed: any 'one', 'only one', 'a single' or 'single' then 'step' or 'hop'
    // (an 'alias' or 'Type' between them allowed) in the comment over ReflectionToken is flagged, in whatever sense, so a
    // walk pass described there with such a phrase reds too (planted self-test); say 'a further link' there instead.
    static readonly System.Text.RegularExpressions.Regex StaleAliasReworded = new(@"\b(?:only\s+one|one|a\s+single|single)[\s-]+(?:alias\s+|Type\s+)?(?:step|hop)s?\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    // P1-63: the P1-60 alias self-test sources shared by the P1-60 flag checks and the P1-63 bounded-walk checks.
    const string ThreeHopAliases = "\nstatic class G { static readonly Type T = typeof(CliInputsSummary);"
        + " static readonly Type U = T; static readonly Type V = U; static readonly Type W = V;"
        + " static object? M() => W.GetMethod(\"Escape\"); }\n";
    // P1-85: AliasCycle and UnrelatedCycle are wrapped as "..." + "..." at 120 columns (layout only).
    const string AliasCycle = "\nstatic class G { static Type T => U ?? typeof(CliInputsSummary); static Type U => T;"
        + " static object? M() => U.GetMethod(\"Escape\"); }\n";
    const string UnrelatedCycle = "\nstatic class G { static Type A => B; static Type B => A;"
        + " static object? M() => A.GetMethod(\"Trim\"); }\n";
    static string StaleAliasWordingProblems(string self)
    {
        var comment = CommentOver(self, ReflectionCommentAnchor);
        if (comment.Length == 0) return "no comment over ReflectionToken";
        var stale = StaleAliasWording.Where(wording => comment.Contains(wording, StringComparison.Ordinal))
            .Concat(StaleAliasReworded.Matches(comment).Select(reworded => reworded.Value)).ToArray();
        return stale.Length == 0 ? "" : "the comment over ReflectionNearSummary still states the lifted one-step limit ('" + string.Join("', '", stale) + "')";
    }

    // P1-63: the alias walk's pass bound. pass runs one pass over the source and says whether it added a name; the walk
    // stops at the first pass that adds none, and "" then. A walk still adding after bound passes is named
    // (AliasWalkUnsettled), never left running: P1-63 had ReflectionNearSummary give the number of distinct words of the
    // masked source plus one, more than a settling walk can take (each adding pass adds a new word as a name), so only a pass
    // that reports an addition without one (a non-shrinking copy, self-tested) reaches it.
    // P1-67: the bound is the fixed AliasWalkPasses, not the distinct words (one regex pass over the whole masked source
    // per run, for a bound no settling walk of this file comes near). Why 8: Words(names) is built once at the start of
    // a pass, so each pass follows the chain one link further and a chain of n Type names settles in n + 1 passes; the
    // deepest planted chain (ThreeHopAliases) has 4 names (5 passes), and 8 leaves room for a chain of 7. A chain of 8 or
    // more Type names is named unsettled: a problem, fail closed (self-tested); a planted non-settling pass is named after
    // exactly 8 passes.
    // P1-70: these numbers are pinned to the declared constant (AliasBoundCommentProblems, planted).
    const int AliasWalkPasses = 8;
    const string AliasWalkUnsettled = "the reflection alias walk did not settle";
    static string AliasWalk(Func<bool> pass, int bound)
    {
        for (var passes = 0; passes < bound; passes++)
            if (!pass()) return "";
        return AliasWalkUnsettled + " within " + N(bound) + " passes";
    }

    // P1-70: the AliasWalkPasses literal as source declares it (const int, whole number), 0 when not so declared: the
    // one read of the bound by the P1-67 bound check and AliasBoundCommentProblems.
    static int DeclaredAliasWalkPasses(string source)
    {
        var declared = System.Text.RegularExpressions.Regex.Match(StripCode(source),
            @"\bconst\s+int\s+AliasWalkPasses\s*=\s*(\d+)\s*;");
        return declared.Success && int.TryParse(declared.Groups[1].Value, NumberStyles.None,
            CultureInfo.InvariantCulture, out var passes) ? passes : 0;
    }
    // P1-70: "" when the comment over AliasWalkPasses (CommentOver) states the declared bound k: 'Why k:', 'k
    // leaves room for a chain of k - 1', 'A chain of k or more' and 'exactly k passes', and no number other than
    // those; a P1-NN tag is not read as a number.
    // P1-73: each number is read in its phrase only: the phrases above, 'n + 1 passes' and ThreeHopAliases' names and
    // passes counted from that constant (ThreeHopNames, '(ThreeHopAliases) has h names (h + 1 passes)') are required
    // and taken out, and any number left is stray, so no number is allowed on its own (a stray '1' reds, planted).
    static string AliasBoundCommentProblems(string source)
    {
        var passes = DeclaredAliasWalkPasses(source);
        var comment = CommentOver(source, "const int AliasWalkPasses");
        if (passes == 0 || comment.Length == 0)
            return passes == 0 ? "no const int AliasWalkPasses" : "no comment over AliasWalkPasses";
        var hop = ThreeHopNames(source);
        var required = new[] { "Why " + N(passes) + ":", N(passes) + " leaves room for a chain of " + N(passes - 1),
            "A chain of " + N(passes) + " or more", "exactly " + N(passes) + " passes", "n + 1 passes",
            "(ThreeHopAliases) has " + N(hop) + " names (" + N(hop + 1) + " passes)" };
        var missing = required.Where(phrase => !comment.Contains(phrase, StringComparison.Ordinal))
            .Select(phrase => "no '" + phrase + "'");
        var rest = required.Aggregate(comment, (text, phrase) => text.Replace(phrase, " ", StringComparison.Ordinal));
        var stray = System.Text.RegularExpressions.Regex.Matches(rest, @"(?<![\w-])\d{1,9}\b")
            .Select(number => "stray number " + N(long.Parse(number.Value, CultureInfo.InvariantCulture)));
        return string.Join("; ", missing.Concat(stray));
    }
    // P1-73: ThreeHopAliases' Type names, counted from the constant.
    // P1-76: counted from the source text: the literal of its one-line 'const string ThreeHopAliases = "...";'
    // declaration in source (0 when there is none), so a planted change to that declaration is seen; P1-76 pins that
    // the live source reads as the running constant does.
    // The one-line declaration reading is superseded by P1-82 (below).
    // P1-82: the declaration may be wrapped as "..." + "..." (regular literals joined by '+', whitespace and line
    // breaks between them): the literals' text is joined (an escape such as \" read as text) before the names are
    // counted; any other part (a name, a verbatim, raw or interpolated literal) reads 0 names, fail closed (planted).
    static int ThreeHopNames(string source)
    {
        var declared = System.Text.RegularExpressions.Regex.Match(source.ReplaceLineEndings("\n"),
            @"^[ \t]*const\s+string\s+ThreeHopAliases\s*=\s*(" + ThreeHopLiteral + @"(?:\s*\+\s*" + ThreeHopLiteral
                + @")*)\s*;[ \t]*$", System.Text.RegularExpressions.RegexOptions.Multiline);
        var text = string.Concat(System.Text.RegularExpressions.Regex.Matches(declared.Groups[1].Value, ThreeHopLiteral)
            .Select(literal => literal.Value[1..^1]));
        return declared.Success ? ThreeHopTypeName.Matches(text).Count : 0;
    }
    const string ThreeHopLiteral = @"(?<![@$""])""(?:[^""\\\n]|\\.)*""";
    static readonly System.Text.RegularExpressions.Regex ThreeHopTypeName = new(@"\bstatic\s+readonly\s+Type\s+\w+");
    // P1-73: "" when the P1-67 bound check reads AliasWalkPasses once: its 'var walkPasses =' (StripCode) calls
    // DeclaredAliasWalkPasses and names no AliasWalkPasses constant (the P1-70 static check, planted with the old
    // read).
    static string SingleBoundReadProblems(string source)
    {
        var read = System.Text.RegularExpressions.Regex.Match(StripCode(source.ReplaceLineEndings("\n")),
            @"\bvar\s+walkPasses\s*=([^;]*);");
        return read.Success && read.Groups[1].Value.Contains("DeclaredAliasWalkPasses(", StringComparison.Ordinal)
            && !System.Text.RegularExpressions.Regex.IsMatch(read.Groups[1].Value, @"\bAliasWalkPasses\b")
            ? "" : read.Success ? read.Value.Trim() : "no var walkPasses";
    }
    // P1-73: "" when the file header's P1-67 entry (its '//   P1-67: ' line and the deeper-indented lines under it)
    // states the declared AliasWalkPasses k as 'AliasWalkPasses (k; a chain of k - 1 Type names settles, k are named
    // unsettled'.
    // P1-76: stated continuation reading: a line under the '//   P1-67: ' line continues the entry while it starts with
    // '//' plus six spaces (more spaces still continue it); the first line that does not, such as one with '//' plus
    // five spaces, ends the entry and is not read (planted: the phrase's tail line so indented is flagged).
    static string HeaderBoundProblems(string source)
    {
        var passes = DeclaredAliasWalkPasses(source);
        var lines = source.ReplaceLineEndings("\n").Split('\n');
        var at = Array.FindIndex(lines, line => line.StartsWith("//   P1-67: ", StringComparison.Ordinal));
        if (passes == 0 || at < 0)
            return passes == 0 ? "no const int AliasWalkPasses" : "no '//   P1-67: ' header line";
        var entry = string.Join(" ", lines.Skip(at).Take(1)
            .Concat(lines.Skip(at + 1).TakeWhile(line => line.StartsWith("//      ", StringComparison.Ordinal)))
            .Select(line => line.TrimStart('/').Trim()));
        var phrase = "AliasWalkPasses (" + N(passes) + "; a chain of " + N(passes - 1) + " Type names settles, "
            + N(passes) + " are named unsettled";
        return entry.Contains(phrase, StringComparison.Ordinal) ? ""
            : "the header's P1-67 entry does not state '" + phrase + "'";
    }
    // P1-79: "" when the file header has a '//   <id>: ' line for each id (an id beginning with a digit, such as
    // '3. A stalled', is read without ': '), each after the one before it; else each line out of order is named.
    // P1-82: the one header order reader of the P1-75, P1-76, P1-78, P1-79 and P1-81 checks (declared here, once); it
    // reads the file header only (the lines HeaderLineProblems reads), as the folded-in P1-75 reader did.
    static string P179HeaderOrder(string text, params string[] ids)
    {
        var rows = text.ReplaceLineEndings("\n").Split('\n').TakeWhile(row => row.Length == 0
            || row.StartsWith("using ", StringComparison.Ordinal) || row.StartsWith("//", StringComparison.Ordinal))
            .ToArray();
        var at = ids.Select(id => "//   " + id + (char.IsDigit(id[0]) ? "" : ": "))
            .Select(start => Array.FindIndex(rows, row => row.StartsWith(start, StringComparison.Ordinal)))
            .ToArray();
        return string.Join("; ", Enumerable.Range(1, ids.Length - 1)
            .Where(k => at[k - 1] < 0 || at[k] <= at[k - 1])
            .Select(k => "header line " + N(k + 1) + " of " + string.Join(", ", ids) + " is not after line "
                + N(k)));
    }
    // P1-86: the rows of the file header's '//   <id>: ' entry (its line and the '//      ' lines under it): First
    // is its line, End the row after its last line; First is -1 when there is no such line.
    static (int First, int End) HeaderEntryRows(string[] rows, string id)
    {
        var first = Array.FindIndex(rows, row => row.StartsWith("//   " + id + ": ", StringComparison.Ordinal));
        var end = first + 1;
        while (first >= 0 && end < rows.Length && rows[end].StartsWith("//      ", StringComparison.Ordinal)) end++;
        return (first, end);
    }
    // P1-87: the one header-entry text reader (P172HeaderEntry, P184EntryProblems and the P1-83 entry read it): the
    // rows of the '//   <id>: ' entry (HeaderEntryRows, on text's LF lines), each with its '//' and outer spaces
    // dropped, joined with single spaces; "" when there is no such line.
    static string HeaderEntryText(string text, string id)
    {
        var rows = text.ReplaceLineEndings("\n").Split('\n');
        var (first, end) = HeaderEntryRows(rows, id);
        return first < 0 ? "" : string.Join(" ", rows[first..end].Select(row => row.TrimStart('/').Trim()));
    }
    // P1-86: the one header-entry width reader (P183HeaderWidth and the header-entry part of P179WidthProblems read
    // it): each line of each id's entry (HeaderEntryRows, on text's LF lines) over 120 columns, as 'the <id> header
    // entry line n (w columns)', and 'no '//   <id>: ' header line' for an entry not found.
    static string HeaderEntryWidth(string text, params string[] ids)
    {
        var rows = text.ReplaceLineEndings("\n").Split('\n');
        return string.Join("; ", ids.SelectMany(id =>
        {
            var (first, end) = HeaderEntryRows(rows, id);
            return first < 0 ? new[] { "no '//   " + id + ": ' header line" }
                : Enumerable.Range(first, end - first).Where(k => rows[k].Length > 120)
                    .Select(k => "the " + id + " header entry line " + N(k + 1) + " (" + N(rows[k].Length)
                        + " columns)").ToArray();
        }));
    }
    // P1-85: the one move entry helper (the P1-75 one, declared here, once; P179MoveEntry and P180MoveEntry folded
    // in): text's LF copy with the '//   <id>: ' entry (its line and the '//      ' lines under it) moved after the
    // '//   <after>: ' entry, or the LF text unchanged when an anchor is missing (so a CRLF copy then reads as
    // not planted).
    static string P175MoveEntry(string text, string id, string after)
    {
        var lfText = text.ReplaceLineEndings("\n");
        var lines = lfText.Split('\n').ToList();
        int End(int at)
        {
            var end = at + 1;
            while (end < lines.Count && lines[end].StartsWith("//      ", StringComparison.Ordinal)) end++;
            return end;
        }
        var from = lines.FindIndex(line => line.StartsWith("//   " + id + ": ", StringComparison.Ordinal));
        if (from < 0) return lfText;
        var entry = lines.GetRange(from, End(from) - from);
        lines.RemoveRange(from, entry.Count);
        var target = lines.FindIndex(line => line.StartsWith("//   " + after + ": ", StringComparison.Ordinal));
        if (target < 0) return lfText;
        lines.InsertRange(End(target), entry);
        return string.Join("\n", lines);
    }

    // P1-50: the cli-inputs step's worst-case warning position in a failing run. This file writes its three lines first
    // (DeadlineWarningLines; WarningBudgetProblems pins them); tests/cli/DeletedCwdPathTests.cs then prints one P10-30
    // probe warning per verb with a failing case in each RunCases call (the distinct verbs of Cases and of Remainder's
    // probe cases) and one P10-32 warning per unsearchable mode with a failing case (Remainder's mode loop), and
    // Program.cs's step summary comes last. Counted from the source, the sum is a bound for every runner: Windows skips
    // both probes (3 + 1 = 4 today) and Linux/macOS write neither Windows-only line (1 + 15 + 2 + 1 = 19 today). Past
    // GitHub's WarningsPerStep the step summary is in the log only; the deadline summary stays at most the 3rd.
    // P1-52: the two per-OS positions are pinned too (WindowsSummaryWarning, UnixSummaryWarning, PerOsSummary, with the
    // Windows returns of RunCases and RunUnsearchable and the Windows-only writes here checked); this summed 21 is kept
    // as the cross-OS bound, so the P1-50 check and its mutants read as before.
    const int DeadlineWarningLines = 3;
    const int StepSummaryWorstWarning = 21;

    static (int Verbs, int Modes, string Problems) ProbeWarnings(string deleted)
    {
        var text = DeadlineSourceScan.CommentsBlanked(deleted.ReplaceLineEndings("\n"));
        var problems = new List<string>();
        static int Count(string scanned, string pattern) => System.Text.RegularExpressions.Regex.Matches(scanned, pattern).Count;
        static IEnumerable<string> Captured(string scanned, string pattern) => System.Text.RegularExpressions.Regex.Matches(scanned, pattern).Select(match => match.Groups[1].Value);
        static IEnumerable<string> Literals(string scanned) => Captured(scanned, "\"([^\"]*)\"");
        var verbs = 0;
        var modes = 0;
        if (DeadlineSourceScan.MemberBody(text, "static void Cases(", raw: true) is not { } cases) problems.Add("no Cases block");
        else
        {
            var named = new HashSet<string>(Captured(cases, @"\bcases\s*\.\s*Add\s*\(\s*\(\s*""([^""]*)"""), StringComparer.Ordinal);
            var loopVerbs = Captured(cases, @"\bforeach\s*\(\s*var\s+verb\s+in\s+new\s*\[\s*\]\s*\{([^}]*)\}\s*\)").SelectMany(list => Literals(list)).ToArray();
            var byName = Count(cases, @"\bcases\s*\.\s*Add\s*\(\s*\(\s*name\s*,");
            if (Count(cases, @"\bcases\s*\.\s*Add\s*\(\s*\(") != Count(cases, @"\bcases\s*\.\s*Add\s*\(\s*\(\s*""") + byName || (byName > 0 && loopVerbs.Length == 0))
                problems.Add("a Cases verb that is neither a literal nor a foreach verb");
            if (byName > 0) named.UnionWith(loopVerbs);
            if (Count(cases, @"(?<![\w.])RunCases\s*\(") != 1) problems.Add("Cases does not call RunCases once");
            verbs += named.Count;
        }
        if (DeadlineSourceScan.MemberBody(text, "static void Remainder(", raw: true) is not { } remainder) problems.Add("no Remainder block");
        else
        {
            var probeVerbs = new HashSet<string>(Captured(remainder, @"\bprobeCases\s*\.\s*Add\s*\(\s*\(\s*""([^""]*)"""), StringComparer.Ordinal);
            if (Count(remainder, @"\bprobeCases\s*\.\s*Add\s*\(\s*\(") != Count(remainder, @"\bprobeCases\s*\.\s*Add\s*\(\s*\(\s*""")) problems.Add("a Remainder probe verb that is not a literal");
            if (Count(remainder, @"(?<![\w.])RunCases\s*\(") != 1) problems.Add("Remainder does not call RunCases once");
            verbs += probeVerbs.Count;
            var modeLoops = Captured(remainder, @"\bforeach\s*\(\s*var\s+mode\s+in\s+new\s*\[\s*\]\s*\{([^}]*)\}\s*\)\s*RunUnsearchable\s*\(").ToArray();
            if (modeLoops.Length != 1) problems.Add("Remainder does not run RunUnsearchable in one foreach over its modes");
            else modes = Literals(modeLoops[0]).Count();
        }
        var code = StripCode(text);
        if (Count(code, @"(?<![\w.])RunCases\s*\(") != 3) problems.Add("RunCases is not called from Cases and Remainder alone");
        if (Count(code, @"(?<![\w.])RunUnsearchable\s*\(") != 2) problems.Add("RunUnsearchable is not called from Remainder's mode loop alone");
        if (CountOf(text, "::warning::") != 2) problems.Add(N(CountOf(text, "::warning::")) + " ::warning:: sites, not the P10-30 and P10-32 probes");
        return (verbs, modes, string.Join("; ", problems));
    }

    // P1-50: "" when the counted worst-case position of the step summary is the pinned StepSummaryWorstWarning.
    static string SummaryPositionProblems(string deleted)
    {
        var (verbs, modes, problems) = ProbeWarnings(deleted);
        if (problems.Length > 0) return problems;
        var position = DeadlineWarningLines + verbs + modes + 1;
        return position == StepSummaryWorstWarning ? "" : "the step summary can be warning " + N(position) + " (" + N(DeadlineWarningLines) + " from the deadline tests, "
            + N(verbs) + " P10-30 verbs, " + N(modes) + " P10-32 modes), not the pinned " + N(StepSummaryWorstWarning);
    }

    // P1-50: the ::warning:: sites (in code or literals, comments blanked) of sources (repository path to text) and the
    // most times they can print in one run, the sum of their methods' CallRuns; problems as CallRuns names them.
    static (int Sites, long Bound, string Problems) MirrorWarningBound(IReadOnlyDictionary<string, string> sources)
    {
        var files = new Dictionary<string, (string Mask, List<DeadlineSourceScan.SourceBlock> Blocks)>(StringComparer.Ordinal);
        var blanked = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (path, source) in sources)
        {
            var text = source.ReplaceLineEndings("\n");
            var mask = DeadlineSourceScan.CodeMask(text);
            files[path] = (mask, DeadlineSourceScan.SourceBlocks(mask));
            blanked[path] = DeadlineSourceScan.CommentsBlanked(text);
        }
        var problems = new List<string>();
        var sites = 0;
        long bound = 0;
        foreach (var path in files.Keys.OrderBy(name => name, StringComparer.Ordinal))
        {
            var (mask, blocks) = files[path];
            var text = blanked[path];
            for (var at = text.IndexOf("::warning::", StringComparison.Ordinal); at >= 0; at = text.IndexOf("::warning::", at + 1, StringComparison.Ordinal))
            {
                sites++;
                var context = DeadlineSourceScan.ContextAt(blocks, at);
                var problem = DeadlineSourceScan.ChainProblem(path, mask, context, at, "the ::warning:: site");
                if (problem.Length > 0) { problems.Add(problem); continue; }
                bound += context.Type is null || context.Member is null ? 1 : DeadlineSourceScan.CallRuns(files, context.Type, context.Member, new HashSet<string>(StringComparer.Ordinal), problems);
            }
        }
        return (sites, bound, string.Join("; ", problems));
    }

    // P1-48: the link warning escape, the single link-pass assertion and the step's warning budget (static, self-tests).
    static void LinkWarningPinned(string root, Action<bool, string, string> check)
    {
        const string Reason = "IOException: 50% done\r\nsecond\rthird\nfourth";
        var skip = LinkOutcome(false, false, true, Reason).Warning ?? "";
        check(skip == "::warning::cli-inputs P1-46 symbolic link not created (IOException: 50%25 done%0D%0Asecond%0Dthird%0Afourth); the symlink resolution of ControlLocationProblem is not exercised on this Windows runner",
            "P1-48 link outcome self-test: the ::warning:: line escapes % CR LF (the link-skip reason kept, not flattened)", skip);
        var summary = CliInputsSummary.Line(new[] { Reason });
        check(summary == "::warning::" + CliInputsSummary.Title + ": 1 FAIL: #1 " + SummaryEscape(Reason) && skip.Contains(SummaryEscape("(" + Reason + ")"), StringComparison.Ordinal),
            "P1-48 link outcome self-test: the escape is CliInputsSummary.Line's own helper (its internal Escape, P1-50)", summary + " | " + skip);

        var selfPath = Path.Combine(root, "tests", "cli", "RevitCommandDeadlineTests.cs");
        var self = File.Exists(selfPath) ? File.ReadAllText(selfPath) : "";
        var escapeProblems = self.Length == 0 ? "not read" : LinkEscapeProblems(self);
        check(escapeProblems.Length == 0, "P1-48 static: LinkOutcome escapes its warning with SummaryEscape and no replace of its own", escapeProblems);
        const string CleanOutcome = "static class F\n{\n    static (bool Pass, string? Warning, string Record) LinkOutcome(bool created, string reason)\n    {\n"
            + "        var record = \"not created (\" + reason.ReplaceLineEndings(\" \") + \")\";\n        return (true, \"::warning::x \" + SummaryEscape(\"(\" + reason + \")\"), record);\n    }\n}\n";
        check(LinkEscapeProblems(CleanOutcome).Length == 0, "P1-48 link escape mutation self-test: SummaryEscape in LinkOutcome passes", LinkEscapeProblems(CleanOutcome));
        foreach (var (label, source) in new[]
        {
            ("an own .Replace( escape", CleanOutcome.Replace("SummaryEscape(\"(\" + reason + \")\")", "(\"(\" + reason + \")\").Replace(\"%\", \"%25\")", StringComparison.Ordinal)),
            ("SummaryEscape only in a comment", CleanOutcome.Replace("SummaryEscape(\"(\" + reason + \")\")", "record /* SummaryEscape( */", StringComparison.Ordinal)),
        })
            check(source != CleanOutcome && LinkEscapeProblems(source).Length > 0, "P1-48 link escape mutation self-test: " + label + " is flagged", "no problem flagged");

        var passProblems = self.Length == 0 ? "not read" : LinkPassProblems(self);
        check(passProblems.Length == 0, "P1-48 static: the link pass is asserted once (the P1-44 name kept, the P1-46 record in its detail)", passProblems);
        const string CleanPass = "static class F\n{\n    static void T(Action<bool, string, string> check)\n    {\n        " + LinkPassCheck + "\n    }\n}\n";
        check(LinkPassProblems(CleanPass).Length == 0, "P1-48 link pass mutation self-test: one P1-44 check passes", LinkPassProblems(CleanPass));
        foreach (var (label, source) in new[]
        {
            ("a second check(link.Pass, assertion", CleanPass.Replace(LinkPassCheck, LinkPassCheck + "\n        check(link.Pass, \"P1-46 control location self-test: \" + link.Record, detail);", StringComparison.Ordinal)),
            ("the P1-44 name changed", CleanPass.Replace("P1-44 control location", "P1-48 control location", StringComparison.Ordinal)),
            ("the record dropped from the detail", CleanPass.Replace("link.Record + \"; \" + detail", "detail", StringComparison.Ordinal)),
        })
            check(source != CleanPass && LinkPassProblems(source).Length > 0, "P1-48 link pass mutation self-test: " + label + " is flagged", "no problem flagged");

        var verifyPath = Path.Combine(root, "scripts", "verify.ps1");
        var programPath = Path.Combine(root, "tests", "cli", "Program.cs");
        var verify = File.Exists(verifyPath) ? File.ReadAllText(verifyPath).ReplaceLineEndings("\n") : "";
        var cliProgram = File.Exists(programPath) ? File.ReadAllText(programPath) : "";
        var counts = WarningCounts(root);
        var budget = WarningBudgetProblems(counts, verify, cliProgram, self);
        check(budget.Length == 0, "P1-48 static: the step's ::warning:: lines fit GitHub's " + N(WarningsPerStep) + " per step (the link-skip warning and the deadline summary come before any other gate's)",
            budget + " | " + string.Join(", ", counts.Select(entry => entry.Key + " " + N(entry.Value))));
        foreach (var (label, mutantCounts, mutantVerify, mutantProgram, mutantSelf) in new (string, IReadOnlyDictionary<string, int>, string, string, string)[]
        {
            ("a ::warning:: in tests/mcp (a gate run before cli-inputs)", new Dictionary<string, int>(counts) { ["tests/mcp/Program.cs"] = 1 }, verify, cliProgram, self),
            ("mirror-journal run before cli-inputs", counts, verify.Replace("Invoke-EvidenceCommand cli-inputs ", "Invoke-EvidenceCommand cli-inputs-moved ", StringComparison.Ordinal) + "\nInvoke-EvidenceCommand cli-inputs x\n", cliProgram, self),
            ("DeletedCwdPathTests run before the deadline tests", counts, verify, cliProgram.Replace("RevitCommandDeadlineTests.Run(", "RevitCommandDeadlineTests.Later(", StringComparison.Ordinal) + "\nRevitCommandDeadlineTests.Run(root);\n", self),
            ("a fourth console write here", counts, verify, cliProgram, self + "\nstatic class G { static void W() => Console.WriteLine(\"::warning::extra\"); }\n"),
            ("nine mirror-journal warning sites", new Dictionary<string, int>(counts) { ["tests/mirror-journal/Extra.cs"] = 9 }, verify, cliProgram, self),
        })
            check(WarningBudgetProblems(mutantCounts, mutantVerify, mutantProgram, mutantSelf).Length > 0, "P1-48 warning budget mutation self-test: " + label + " is flagged", "no problem flagged");

        // P1-50: Escape is internal and called directly (no reflection).
        var direct = EscapeDirectProblems(cliProgram, self);
        check(direct.Length == 0, "P1-50 static: CliInputsSummary.Escape is internal and SummaryEscape calls it directly (no reflection; a missing Escape is a compile error)", direct);
        foreach (var (label, mutantProgram, mutantSelf) in new[]
        {
            ("a private Escape", cliProgram.Replace("internal static string Escape(", "static string Escape(", StringComparison.Ordinal), self),
            ("Escape read by reflection", cliProgram, self + "\nstatic class G { static object? M() => typeof(CliInputsSummary).GetMethod(\"Escape\"); }\n"),
            ("an own escape in SummaryEscape", cliProgram, self.Replace("=> CliInputsSummary.Escape(text);", "=> text.Replace(\"%\", \"%25\");", StringComparison.Ordinal)),
        })
            check(EscapeDirectProblems(mutantProgram, mutantSelf).Length > 0, "P1-50 escape mutation self-test: " + label + " is flagged", "no problem flagged");

        // P1-50: the failing-run position of the step summary, counted from the P10-30 verbs and P10-32 modes.
        var deletedPath = Path.Combine(root, "tests", "cli", "DeletedCwdPathTests.cs");
        var deleted = File.Exists(deletedPath) ? File.ReadAllText(deletedPath) : "";
        var probes = ProbeWarnings(deleted);
        var position = SummaryPositionProblems(deleted);
        check(position.Length == 0, "P1-50 static: in a failing run the step summary is at most warning " + N(StepSummaryWorstWarning) + " of the cli-inputs step ("
            + N(DeadlineWarningLines) + " lines from here, one per P10-30 verb and P10-32 mode, counted; past GitHub's " + N(WarningsPerStep) + " it is in the log only) and the deadline summary at most the 3rd",
            position + " | " + N(probes.Verbs) + " P10-30 verbs, " + N(probes.Modes) + " P10-32 modes");
        foreach (var (label, source) in new[]
        {
            ("a P10-30 verb added as a literal case", deleted.Replace("        cases.Add((\"cad-draft\", \"output\"", "        cases.Add((\"cad-extra\", \"output\", () => new[] { \"cad-extra\" }, Failed(\"output_path_invalid\")));\n        cases.Add((\"cad-draft\", \"output\"", StringComparison.Ordinal)),
            ("a P10-30 verb added to the foreach verb list", deleted.Replace("new[] { \"generate-prototypes\", \"generate-typology\", \"plan-layouts\" }", "new[] { \"generate-prototypes\", \"generate-typology\", \"plan-layouts\", \"plan-extra\" }", StringComparison.Ordinal)),
            ("a third P10-32 mode", deleted.Replace("foreach (var mode in new[] { \"cwd\", \"parent\" })", "foreach (var mode in new[] { \"cwd\", \"parent\", \"both\" })", StringComparison.Ordinal)),
            ("a case verb that is neither a literal nor a foreach verb", deleted.Replace("        cases.Add((\"cad-draft\", \"output\"", "        cases.Add((other, \"output\", () => new[] { \"x\" }, Failed(\"x\")));\n        cases.Add((\"cad-draft\", \"output\"", StringComparison.Ordinal)),
            ("a second RunUnsearchable call", deleted.Replace("    // Input is the expected refusal", "    static void More(string s, string c, List<Unsearchable> u, Action<bool, string, string> k, Action<string, string> p) => RunUnsearchable(s, c, \"cwd\", u, k, p);\n\n    // Input is the expected refusal", StringComparison.Ordinal)),
            ("a third probe warning site", deleted + "\nstatic class Extra { static void W() => Console.WriteLine(\"::warning::P10-99 probe\"); }\n"),
        })
            check(source != deleted && SummaryPositionProblems(source).Length > 0, "P1-50 step summary position mutation self-test: " + label + " is flagged", "no problem flagged");

        // P1-50: each tests/mirror-journal ::warning:: site prints at most once per run (its call chains read).
        var mirrorSources = new Dictionary<string, string>(StringComparer.Ordinal);
        var fullRoot = Path.GetFullPath(root);
        var mirrorRoot = Path.Combine(fullRoot, "tests", "mirror-journal");
        if (Directory.Exists(mirrorRoot))
            foreach (var file in Directory.EnumerateFiles(mirrorRoot, "*.cs", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(fullRoot, file).Replace('\\', '/');
                if (relative.Split('/').SkipLast(1).Any(part => part.StartsWith('.') || part is "bin" or "obj")) continue;
                mirrorSources[relative] = File.ReadAllText(file);
            }
        var mirror = MirrorWarningBound(mirrorSources);
        var mirrorCounted = counts.Where(entry => entry.Key.StartsWith("tests/mirror-journal/", StringComparison.Ordinal)).Sum(entry => entry.Value);
        check(mirror.Problems.Length == 0 && mirror.Sites == 2 && mirror.Sites == mirrorCounted && mirror.Bound == mirror.Sites && DeadlineWarningLines - 1 + mirror.Bound <= WarningsPerStep,
            "P1-50 static: the two tests/mirror-journal ::warning:: sites print at most once per run each (no loop, lambda or local function on their call chains; a branch that returns counted once), so a green run stays within " + N(WarningsPerStep) + " warnings",
            mirror.Problems + " | " + N(mirror.Sites) + " sites (" + N(mirrorCounted) + " counted by WarningCounts), at most " + N(mirror.Bound) + " lines per run");
        const string BoundProgram = "if (args is [\"x\"])\n{\n    L.Run(1);\n    return 0;\n}\nL.Run(2);\nreturn 0;\n";
        const string BoundClass = "static class L\n{\n    public static void Run(int a)\n    {\n        try { Checks(a); }\n        finally { }\n    }\n\n    static void Checks(int a)\n    {\n"
            + "        if (a == 1) { Site(a); return; }\n        Site(a);\n    }\n\n    static void Site(int a)\n    {\n        if (a > 0)\n            Console.WriteLine(\"::warning::once\");\n    }\n}\n";
        static (int Sites, long Bound, string Problems) Bound(string program, string type) =>
            MirrorWarningBound(new Dictionary<string, string>(StringComparer.Ordinal) { ["tests/mirror-journal/Program.cs"] = program, ["tests/mirror-journal/L.cs"] = type });
        var clean = Bound(BoundProgram, BoundClass);
        check(clean.Problems.Length == 0 && clean.Sites == 1 && clean.Bound == 1, "P1-50 mirror warning bound self-test: a site reached through a returning branch and a later call, and a try block, prints at most once",
            clean.Problems + " | " + N(clean.Sites) + " site, at most " + N(clean.Bound));
        foreach (var (label, program, type) in new[]
        {
            ("the site in a foreach loop", BoundProgram, BoundClass.Replace("        if (a > 0)\n", "        foreach (var x in xs)\n", StringComparison.Ordinal)),
            ("a second unconditional call", BoundProgram, BoundClass.Replace("        Site(a);\n    }", "        Site(a);\n        Site(a);\n    }", StringComparison.Ordinal)),
            ("a call in a lambda", BoundProgram, BoundClass.Replace("        Site(a);\n    }", "        Action<int> act = b => Site(b);\n    }", StringComparison.Ordinal)),
            ("a method group", BoundProgram, BoundClass.Replace("        Site(a);\n    }", "        Action<int> act = Site;\n    }", StringComparison.Ordinal)),
            ("a recursive call", BoundProgram, BoundClass.Replace("            Console.WriteLine", "            Checks(a);\n            Console.WriteLine", StringComparison.Ordinal)),
            ("a top-level call in a for loop", BoundProgram.Replace("L.Run(2);", "for (var i = 0; i < 2; i++) L.Run(2);", StringComparison.Ordinal), BoundClass),
            ("the returning branch without its return", BoundProgram, BoundClass.Replace("Site(a); return; }", "Site(a); }", StringComparison.Ordinal)),
        })
        {
            var mutant = Bound(program, type);
            check((program != BoundProgram || type != BoundClass) && (mutant.Problems.Length > 0 || mutant.Bound > mutant.Sites), "P1-50 mirror warning bound mutation self-test: " + label + " is flagged",
                mutant.Problems + " | at most " + N(mutant.Bound));
        }

        LinkWarningFollowUps(root, self, cliProgram, deleted, check);
    }

    // P1-52: the step summary position per OS, the call-chain reader's one home, the reflection ban scoped to
    // SummaryEscape and CliInputsSummary, and DeadlineWarningLines tied to the console write list (static, self-tests).
    static void LinkWarningFollowUps(string root, string self, string cliProgram, string deleted, Action<bool, string, string> check)
    {
        var perOs = PerOsSummary(deleted, self);
        var perOsProblems = PerOsSummaryProblems(deleted, self);
        check(perOsProblems.Length == 0, "P1-52 static: in a failing run the step summary is warning " + N(WindowsSummaryWarning) + " of the cli-inputs step on Windows (RunCases and RunUnsearchable return before their probe warnings) and "
            + N(UnixSummaryWarning) + " on Linux/macOS (the runtime and link-skip warnings are Windows-only); P1-50's summed " + N(StepSummaryWorstWarning) + " stays the cross-OS bound",
            perOsProblems + " | Windows " + N(perOs.Windows) + ", Linux/macOS " + N(perOs.Unix));
        var d = deleted.ReplaceLineEndings("\n");
        const string CasesSkip = "Windows cannot delete a directory that is a process's current directory\");";
        const string CasesGuard = "        if (OperatingSystem.IsWindows())\n        {\n            foreach (var (verb, argument, _, _) in cases)";
        const string ModesGuard = "        if (OperatingSystem.IsWindows())\n        {\n            foreach (var c in cases) skip(";
        const string NoticeGuard = "if (OperatingSystem.IsWindows() && RuntimeNotice(framework, os) is { } notice)";
        const string LinkCall = "LinkOutcome(linkCreated, resolvedThroughLink, OperatingSystem.IsWindows(), skipReason)";
        foreach (var (label, mutantDeleted, mutantSelf) in new[]
        {
            ("RunCases without its Windows return", d.Replace(CasesSkip + "\n            return;", CasesSkip, StringComparison.Ordinal), self),
            ("RunUnsearchable's skip on macOS instead of Windows", d.Replace(ModesGuard, ModesGuard.Replace("IsWindows", "IsMacOS", StringComparison.Ordinal), StringComparison.Ordinal), self),
            ("a console write before RunCases' Windows return", d.Replace(CasesGuard, "        Console.WriteLine(scratch);\n" + CasesGuard, StringComparison.Ordinal), self),
            ("the runtime warning written on every OS", d, self.Replace(NoticeGuard, "if (RuntimeNotice(framework, os) is { } notice)", StringComparison.Ordinal)),
            ("the link-skip warning written on every OS", d, self.Replace(LinkCall, "LinkOutcome(linkCreated, resolvedThroughLink, true, skipReason)", StringComparison.Ordinal)),
            ("a P10-30 verb added (Linux/macOS 20)", d.Replace("\"plan-layouts\" }", "\"plan-layouts\", \"plan-extra\" }", StringComparison.Ordinal), self),
        })
            check((mutantDeleted != d || mutantSelf != self) && PerOsSummaryProblems(mutantDeleted, mutantSelf).Length > 0, "P1-52 per-OS summary position mutation self-test: " + label + " is flagged", "no problem flagged");

        var scanPath = Path.Combine(root, "tests", "cli", "DeadlineSourceScan.cs");
        var scan = File.Exists(scanPath) ? File.ReadAllText(scanPath) : "";
        var home = CallChainHomeProblems(self, scan);
        check(home.Length == 0, "P1-52 static: the call-chain reader (SourceBlocks, ContextAt, CallRuns) lives once in DeadlineSourceScan.cs with its limits stated (delegates, goto, partial types, object initialisers)", home);
        FormatClauseCaller(scan, self, check);
        foreach (var (label, mutantSelf, mutantScan) in new[]
        {
            ("a SourceBlocks copy left here", self + "\nstatic class G { static List<SourceBlock> SourceBlocks(string mask) => new(); }\n", scan),
            ("the goto limit not stated", self, scan.Replace("goto", "jump", StringComparison.Ordinal)),
        })
            check((mutantSelf != self || mutantScan != scan) && CallChainHomeProblems(mutantSelf, mutantScan).Length > 0, "P1-52 call-chain home mutation self-test: " + label + " is flagged", "no problem flagged");

        foreach (var (label, extra) in new[]
        {
            ("an unrelated GetMethod in an expression-bodied member", "\nstatic class G { static object? M() => typeof(string).GetMethod(\"Trim\"); }\n"),
            ("an unrelated GetMethod and BindingFlags in a block member", "\nstatic class G { static object? M() { var t = typeof(string); return t.GetMethod(\"Trim\", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance); } }\n"),
        })
        {
            var unrelated = EscapeDirectProblems(cliProgram, self + extra);
            check(unrelated.Length == 0, "P1-52 reflection ban self-test: " + label + " is not flagged", unrelated);
        }
        var spread = EscapeDirectProblems(cliProgram, self + "\nstatic class G { static object? M() { var t = typeof(CliInputsSummary); return t.GetMethod(\"Escape\"); } }\n");
        check(spread.Length > 0, "P1-52 reflection ban mutation self-test: CliInputsSummary read by reflection over two statements of one member is flagged", "no problem flagged");

        var writes = WriteListProblem(DeadlineWrites, DeadlineWarningLines);
        var budgetBody = MemberBody(StripCode(self.ReplaceLineEndings("\n")), "static string WarningBudgetProblems(");
        var budgetFlat = budgetBody is null ? "" : string.Concat(budgetBody.Where(c => !char.IsWhiteSpace(c)));
        check(writes.Length == 0 && WindowsOnlyWrites.All(write => Array.IndexOf(DeadlineWrites, write) >= 0)
            && budgetFlat.Contains("varknown=DeadlineWrites;", StringComparison.Ordinal) && budgetFlat.Contains("WriteListProblem(known,DeadlineWarningLines)", StringComparison.Ordinal),
            "P1-52 static: DeadlineWarningLines (" + N(DeadlineWarningLines) + ") is the length of DeadlineWrites, the console write list WarningBudgetProblems reads (the Windows-only writes among them)", writes);
        check(WriteListProblem(DeadlineWrites.Append("Console.WriteLine(extra);").ToArray(), DeadlineWarningLines).Length > 0,
            "P1-52 write list mutation self-test: a fourth known write while DeadlineWarningLines stays " + N(DeadlineWarningLines) + " is flagged", "no problem flagged");
        LinkWarningReach(self, cliProgram, d, check);
    }

    // P1-58: the format clause reader's self-tests (DeadlineSourceScan.FormatClauseSelfTests) have their own caller and
    // count pin here, no longer folded into CallChainSelfTests entry 1 (P1-55 folded them there to keep that entry
    // count): the 9 P1-55 entries, a one-dollar raw literal's shared hole path and the unclosed raw hole's synthetic
    // tail (11). CallChainSelfTests entry 1 drops its P1-55 suffix (its count pin, 12 since P1-57, is unchanged), and
    // the compiled probe's local named global carries a comment saying it is intentional.
    // P1-61: why the pin is 11: FormatClauseSelfTests is the one home of the format clause reader's self-tests, so the
    // two P1-58 entries (the one-dollar raw literal's shared path, the synthetic tail) joined the 9 P1-55 entries there
    // (9 + 2; the P1-58 row's 9 predates them). P1-61 replaces an assertion inside the tail entry and adds its checks
    // in this caller (the one-dollar 'cannot build' sentence labelled reasoned, the raw-hole branch's tail pointer),
    // not entries, so the pin stays 11.
    // P1-64: the clause bounds, comment kinds, statement position and format colon follow-ups are checks in this caller
    // and sub-checks inside the tail entry, not entries: the pin stays 11 (CallChainSelfTests stays 12).
    // P1-68: the stray ')' clause walk, the quoted ':' in the hole, the statement's comment block and the planted
    // copies are checks here and sub-checks of the tail entry again, not entries: the pin stays 11 (CallChainSelfTests
    // 12), and no CommentOver call is added (the P1-66 count is unchanged). CommentOver's '//'-only scope stays stated
    // (the P1-64 block-comment pointer plant is unchanged): it is the shared reader of the P1-53..P1-62 pins, outside
    // this caller.
    // P1-71: per-sentence parentheses, the bare '//' or '*' block split, the trailing-comment reading of directlyAbove,
    // FormatColon's verbatim and nested raw limit and the control wording are checks here and sub-checks of the tail
    // entry, not entries: the pin stays 11 (CallChainSelfTests 12), and no CommentOver call is added.
    // P1-74: SentenceEnd's abbreviation reading, the block-split controls, directlyAbove's line reading, the
    // EchoFormat55 message and FormatColon's four-quote raw and verbatim ':' plants are checks here and sub-checks
    // of the tail entry, not entries: the pin stays 11 (CallChainSelfTests 12), and no CommentOver call is added.
    // P1-77: the interpolated FormatColon plants are sub-checks of the tail entry; SentenceEnd's 'i.e. ' and 'P1-74. '
    // plants, the stated wordings read from this file (OwnText) and its 120-column width pin are checks here, not
    // entries: the pin stays 11 (CallChainSelfTests 12), and no CommentOver call is added. The lines of this block,
    // from its first comment line through its closing brace, are wrapped at 120 columns (WidthProblems).
    // P1-80: the wording positions, the FormatClauseSelfTests width pin, OwnText's self and the header order pin are
    // checks here, not entries: the pin stays 11 (CallChainSelfTests 12), and no CommentOver call is added.
    // P1-83: the label hash, the wording offset plants, the one-word line pin and the header width, order and run pins
    // are checks here, not entries: the pin stays 11 (CallChainSelfTests 12), and no CommentOver call is added.
    // P1-86: the header-entry width reader, the older entries' exception list, the re-hash note and the header run
    // and order pins are checks here, not entries: the pin stays 11 (CallChainSelfTests 12), no CommentOver call.
    static void FormatClauseCaller(string scan, string self, Action<bool, string, string> check)
    {
        const string FormatDeclaration = "internal static List<(string Label, string Problem)> FormatClauseSelfTests()";
        const string ChainDeclaration = "internal static List<(string Label, string Problem)> CallChainSelfTests()";
        const string TailStatement = "P1-58: the unclosed raw hole leaves a synthetic tail";
        // P1-64: the comment characters of text ('\n'-ended): every character the reader marks as a comment ('//',
        // '///' and block comments, a comment after code too) at its own position, every other character a space,
        // newlines kept.
        static string CommentChars(string text)
        {
            var blanked = DeadlineSourceScan.CommentsBlanked(text);
            var chars = new char[text.Length];
            for (var k = 0; k < text.Length; k++)
                chars[k] = text[k] == '\n' || (k < blanked.Length && blanked[k] != text[k]) ? text[k] : ' ';
            return new string(chars);
        }
        // P1-64: a '.' followed by whitespace or the end ends a sentence; comment lines are joined by a space, so a '.'
        // at a line end is one too.
        // P1-74 stated limit: an abbreviation's '.' ('e.g. ') or a task id's ('P1-58. ') followed by whitespace is a
        // sentence end too, so a label before it is not read (fail closed: flagged, planted with controls).
        // P1-77: no abbreviation list is read (stated, fail closed): 'i.e. ' and a task id's ('P1-74. ') '.' end a
        // sentence too (planted with controls below; the P1-74 plants are unchanged).
        static bool SentenceEnd(string comments, int k) =>
            comments[k] == '.' && (k + 1 == comments.Length || char.IsWhiteSpace(comments[k + 1]));
        // P1-68: the comment text of each line of text (CommentChars, its markers '//', '/*', '*/' and a block line's
        // leading '*' dropped, trimmed); "" on a line without comment text (code, blank, or a bare marker). A comment
        // block is a run of lines with comment text: such a line ends it.
        static string[] CommentLines(string text) => CommentChars(text.ReplaceLineEndings("\n")).Split('\n')
            .Select(line => line.Replace("/*", " ", StringComparison.Ordinal)
                .Replace("*/", " ", StringComparison.Ordinal).Trim().TrimStart('/', '*').Trim())
            .ToArray();
        // P1-61: every 'cannot build' clause in a comment of the scan (the clause: from its '(' or sentence start to
        // its ')' or sentence end) says it is reasoned and that P10-61 measured $$ only; "" when it holds.
        // P1-64: the comments are every comment the reader marks (CommentChars: '//', '///', block comments, a comment
        // after code), their markers ('//', '/*', '*/', a block line's leading '*') dropped and their lines joined by a
        // space. The clause is bounded by its innermost enclosing parentheses (read outward at depth 0: a group closed
        // before or opened after 'cannot build' is inside the clause, not its bound) or, at depth 0, by a sentence end,
        // a '.' at a line end included (planted nested-parenthesis, line-end and comment-kind copies).
        // P1-68: the clause stays in its own comment block (CommentLines: the lines of a block joined by a space,
        // blocks by a '\n' that bounds both walks), and its start is read forward from the block start: an unmatched
        // ')' opens no group and is skipped, so a stray ')' never carries the clause back over a sentence end or into
        // an earlier block (planted copies).
        // P1-71: parentheses are matched per sentence: a sentence end at any depth closes every open group on the walk
        // back and ends the clause on the walk forward, so an unclosed '(' and a later stray ')' pair up as a group
        // only inside one sentence (stated limit, planted), never across a sentence end of the block (planted copies).
        static string CannotBuildProblems(string source)
        {
            var blocks = new List<string>();
            var block = new List<string>();
            foreach (var line in CommentLines(source).Append(""))
            {
                if (line.Length > 0) { block.Add(line); continue; }
                if (block.Count > 0) blocks.Add(string.Join(" ", block));
                block.Clear();
            }
            var comments = string.Join("\n", blocks);
            var found = 0;
            var problems = new List<string>();
            for (var at = comments.IndexOf("cannot build", StringComparison.Ordinal); at >= 0;
                at = comments.IndexOf("cannot build", at + 1, StringComparison.Ordinal))
            {
                found++;
                var blockStart = comments.LastIndexOf('\n', Math.Max(0, at - 1)) + 1;
                var blockEnd = comments.IndexOf('\n', at);
                if (blockEnd < 0) blockEnd = comments.Length;
                var (sentence, close, depth) = (blockStart, blockEnd, 0);
                var groups = new Stack<int>();
                for (var k = blockStart; k < at; k++)
                {
                    var c = comments[k];
                    if (c == '(') groups.Push(k);
                    else if (c == ')') { if (groups.Count > 0) groups.Pop(); }
                    else if (SentenceEnd(comments, k)) { sentence = k + 1; groups.Clear(); }
                }
                var open = groups.Count > 0 ? groups.Peek() : sentence;
                for (var k = at; k < blockEnd; k++)
                {
                    var c = comments[k];
                    if (c == '(') depth++;
                    else if (c == ')')
                    {
                        if (depth == 0) { close = k + 1; break; }
                        depth--;
                    }
                    else if (SentenceEnd(comments, k)) { close = k; break; }
                }
                var clause = comments[open..close].Trim();
                if (!clause.Contains("reasoned", StringComparison.Ordinal)
                    || !clause.Contains("P10-61 measured", StringComparison.Ordinal)
                    || !clause.Contains("$$ only", StringComparison.Ordinal))
                    problems.Add("not labelled reasoned: '" + clause + "'");
            }
            return found == 0 ? "no 'cannot build' clause in a comment" : string.Join(" | ", problems);
        }
        // P1-61: the unclosed raw-hole branch (its Blank(from, s.Length) line) has a comment over it pointing to the
        // P1-58 synthetic tail statement above FormatClauseSelfTests, and that statement is there; "" when it holds.
        // P1-64: the statement is read in any comment kind (CommentChars) and must sit where the pointer says: above
        // the FormatClauseSelfTests declaration and below the CallChainSelfTests one (the member before it; planted
        // moved copies fail). The pointer itself is read by CommentOver, which walks '//' lines only: a '///' pointer
        // is read, a block-comment pointer is not and is flagged (stated scope, fail closed, planted).
        // P1-68: "above" is the comment block directly above the declaration: the first statement copy's comment block
        // (CommentLines) is the last one before the FormatClauseSelfTests declaration, only code lines (the Alias55
        // const and the EchoFormat55 class today) between them; a copy moved into, or planted first in, the
        // CallChainSelfTests body fails (planted). The pointer stays read by CommentOver, '//' lines only (stated,
        // P1-64 plant unchanged).
        // P1-74: intended: lines are read, not comment kinds: comment text on the line right after the block (a
        // comment-only line or a trailing comment there) continues the block; on a later line, past a code or blank
        // line, it is a block of its own and flagged (fail closed; planted in both positions).
        // P1-77: the trailing comment there is the P1-71 Alias55 trailing-comment plant (aliasTrailing, below): that
        // plant is the one pin of the trailing-comment half of this reading.
        static string TailPointerProblems(string source)
        {
            var text = source.ReplaceLineEndings("\n");
            var over = CommentOver(text, "Blank(from, s.Length);");
            var code = DeadlineSourceScan.CodeMask(text);
            var statement = CommentChars(text).IndexOf(TailStatement, StringComparison.Ordinal);
            var format = code.IndexOf(FormatDeclaration, StringComparison.Ordinal);
            var chain = code.IndexOf(ChainDeclaration, StringComparison.Ordinal);
            var commentLines = CommentLines(text);
            var statementLine = statement < 0 ? -1 : text[..statement].Count(c => c == '\n');
            var formatLine = format < 0 ? -1 : text[..format].Count(c => c == '\n');
            var blockEnd = statementLine;
            while (blockEnd >= 0 && blockEnd + 1 < commentLines.Length && commentLines[blockEnd + 1].Length > 0)
                blockEnd++;
            var directlyAbove = statementLine >= 0 && formatLine > blockEnd
                && commentLines[(blockEnd + 1)..formatLine].All(line => line.Length == 0);
            return !code.Contains("Blank(from, s.Length);", StringComparison.Ordinal)
                    ? "unclosed raw-hole branch not found"
                : !over.Contains("synthetic tail", StringComparison.Ordinal)
                    || !over.Contains("FormatClauseSelfTests", StringComparison.Ordinal)
                    ? "comment over the branch: '" + over + "'"
                : statement < 0 ? "the synthetic tail statement it points to is gone (no comment holds it)"
                : format < 0 || chain < 0 || statement > format || statement < chain
                    ? "the synthetic tail statement is not above the FormatClauseSelfTests declaration"
                        + " (below CallChainSelfTests)"
                : !directlyAbove ? "the synthetic tail statement is not in the comment block directly above the"
                    + " FormatClauseSelfTests declaration (line " + N(statementLine + 1) + ", block to line "
                    + N(blockEnd + 1) + ", declaration line " + N(formatLine + 1) + ")"
                : "";
        }
        var cannotBuild = CannotBuildProblems(scan);
        check(cannotBuild.Length == 0,
            "P1-61 stated: the one-dollar raw literal's 'cannot build' clause is labelled reasoned"
            + " (P10-61 measured $$ only)",
            cannotBuild);
        var unlabelled = scan.Replace("reasoned, not measured: it cannot build", "it cannot build",
            StringComparison.Ordinal);
        check(unlabelled != scan && CannotBuildProblems(unlabelled).Length > 0,
            "P1-61 mutation self-test: the unlabelled 'cannot build' wording (planted copy) is flagged",
            "no problem flagged");
        // P1-64: planted copies of the clause bounds and of the comment kinds CannotBuildProblems reads.
        var text = scan.ReplaceLineEndings("\n");
        var nestedLabelled = text.Replace("(reasoned, not measured: it cannot build by the same CS8076 rule;",
            "(reasoned, not measured (no compiled probe): it cannot build by the same CS8076 rule (as for $$);",
            StringComparison.Ordinal);
        var nestedProblems = CannotBuildProblems(nestedLabelled);
        check(nestedLabelled != text && nestedProblems.Length == 0,
            "P1-64 clause bounds self-test: a labelled clause with closed nested parentheses before and after"
            + " 'cannot build' (planted copy) is read to its enclosing parentheses and not flagged", nestedProblems);
        var spanningLine = CannotBuildProblems(
            text + "\n// reasoned, P10-61 measured $$ only: a raw quote here\n// cannot build.\n");
        check(spanningLine.Length == 0, "P1-64 clause bounds self-test: a labelled sentence whose 'cannot build'"
            + " spans a line end (planted copy) is not flagged", spanningLine);
        foreach (var (label, planted) in new[]
        {
            ("a closed labelled group before the clause's own enclosing parentheses",
                text + "\n// Elsewhere (reasoned, P10-61 measured $$ only) and"
                + " (a raw quote here cannot build (CS8076)).\n"),
            ("a sentence ended at a line end, the label in the next sentence",
                text + "\n// A raw quote here cannot build.\n// reasoned, P10-61 measured $$ only.\n"),
            ("a sentence ended at the end of the comments", text + "\n// A raw quote here cannot build."),
            ("a '///' doc comment", text + "\n/// A raw quote here cannot build.\n"),
            ("a one-line block comment", text + "\n/* A raw quote here cannot build. */\n"),
            ("a block comment over lines", text + "\n/*\n * A raw quote here\n * cannot build.\n */\n"),
            ("a comment after code", text + "\nstatic class Planted64 { } // A raw quote here cannot build.\n"),
        })
            check(CannotBuildProblems(planted).Length > 0,
                "P1-64 cannot-build mutation self-test: " + label + " (planted copy) is flagged", "no problem flagged");
        // P1-68: a stray ')' before an unlabelled clause does not widen it back over a labelled text: not across
        // comment blocks (the walk stays in the clause's own block) and not across a sentence end in the same block (an
        // unmatched ')' opens no group).
        foreach (var (label, planted) in new[]
        {
            ("a stray ')' with the label in an earlier comment block", text
                + "\n// Elsewhere (reasoned, P10-61 measured $$ only\nstatic class Planted68 { }"
                + "\n// 1) a raw quote here cannot build.\n"),
            ("a stray ')' with the label in an earlier sentence of the same block",
                text + "\n// Elsewhere reasoned, P10-61 measured $$ only. Item 1) a raw quote here cannot build.\n"),
        })
            check(CannotBuildProblems(planted).Length > 0,
                "P1-68 cannot-build stray parenthesis self-test: " + label + " (planted copy) is flagged",
                "no problem flagged");
        // P1-71: parentheses are matched per sentence: a sentence end closes every open group, so an unclosed '(' and a
        // later stray ')' across a sentence end of one block do not pair up and widen the clause (planted copies).
        foreach (var (label, planted) in new[]
        {
            ("an unclosed '(' holding the label, a stray ')' in a later sentence of the same block",
                text + "\n// Elsewhere (reasoned, P10-61 measured $$ only. Item 1) a raw quote here cannot build.\n"),
            ("an unclosed '(' after 'cannot build', the label in a later sentence inside it",
                text + "\n// A raw quote here cannot build (see P1-58. reasoned, P10-61 measured $$ only).\n"),
        })
            check(CannotBuildProblems(planted).Length > 0, "P1-71 cannot-build per-sentence self-test: " + label
                + " (planted copy) is flagged", "no problem flagged");
        // P1-71 stated limit: in one sentence an unclosed '(' and a later stray ')' still pair up as a group, read
        // whole.
        var sameSentence = CannotBuildProblems(
            text + "\n// Elsewhere (reasoned, P10-61 measured $$ only; item 1) a raw quote here cannot build.\n");
        check(sameSentence.Length == 0,
            "P1-71 cannot-build stated limit: an unclosed '(' and a stray ')' in one sentence"
            + " pair up as a group (planted copy, the labelled sentence read whole) and are not flagged", sameSentence);
        // P1-71: a bare '//' or '*' line has no comment text (CommentLines), so it ends the comment block: a labelled
        // phrase whose 'cannot build' sits past such a line is read in a block of its own and flagged (block split).
        foreach (var (label, planted) in new[]
        {
            ("a bare '//' line",
                text + "\n// reasoned, P10-61 measured $$ only: a raw quote here\n//\n// cannot build.\n"),
            ("a bare '*' line",
                text + "\n/*\n * reasoned, P10-61 measured $$ only: a raw quote here\n *\n * cannot build.\n */\n"),
        })
            check(CannotBuildProblems(planted).Length > 0,
                "P1-71 cannot-build block split self-test: a labelled phrase spanning " + label
                + " (planted copy) is read as two blocks and flagged", "no problem flagged");
        var pointer = TailPointerProblems(scan);
        check(pointer.Length == 0, "P1-61 stated: the unclosed raw-hole branch carries a pointer comment to the P1-58"
            + " synthetic tail statement above FormatClauseSelfTests", pointer);
        foreach (var (label, mutant) in new[]
        {
            ("the pointer comment not naming the synthetic tail",
                scan.Replace("see the synthetic tail statement", "see the statement", StringComparison.Ordinal)),
            ("the synthetic tail statement it points to reworded away",
                scan.Replace("P1-58: the unclosed raw hole leaves a synthetic tail",
                    "P1-58: the unclosed raw hole leaves a tail", StringComparison.Ordinal)),
        })
            check(mutant != scan && TailPointerProblems(mutant).Length > 0,
                "P1-61 tail pointer mutation self-test: " + label + " is flagged", "no problem flagged");
        // P1-64: the statement's position (above FormatClauseSelfTests, below CallChainSelfTests) and the comment kinds
        // read: a '///' pointer and a block-comment statement are read; a block-comment pointer is not (CommentOver
        // walks '//' lines only: stated, fail closed).
        var statementLine = text.Split('\n')
            .FirstOrDefault(line => line.Contains(TailStatement, StringComparison.Ordinal)) ?? "";
        var withoutStatement = statementLine.Length == 0 ? text
            : text.Replace(statementLine + "\n", "", StringComparison.Ordinal);
        foreach (var (label, mutant) in new[]
        {
            ("the synthetic tail statement moved below the FormatClauseSelfTests declaration",
                withoutStatement.Replace(FormatDeclaration, FormatDeclaration + "\n" + statementLine,
                    StringComparison.Ordinal)),
            ("the synthetic tail statement moved to the top of the file", statementLine + "\n" + withoutStatement),
            ("a block-comment pointer (CommentOver reads '//' lines only)",
                text.Replace("// P1-61: Hole then appends", "/* P1-61: Hole then appends", StringComparison.Ordinal)
                    .Replace("// see the synthetic tail statement (P1-58) above FormatClauseSelfTests.",
                        "see the synthetic tail statement (P1-58) above FormatClauseSelfTests. */",
                        StringComparison.Ordinal)),
            // P1-68: the statement must sit in the comment block directly above FormatClauseSelfTests, not anywhere
            // between the two declarations: moved into the CallChainSelfTests body, or a copy planted there first.
            ("the synthetic tail statement moved into the CallChainSelfTests body",
                withoutStatement.Replace(ChainDeclaration + "\n    {\n",
                    ChainDeclaration + "\n    {\n" + statementLine + "\n", StringComparison.Ordinal)),
            ("a copy of the synthetic tail statement planted in the CallChainSelfTests body",
                text.Replace(ChainDeclaration + "\n    {\n",
                    ChainDeclaration + "\n    {\n" + statementLine + "\n", StringComparison.Ordinal)),
        })
            check(statementLine.Length > 0 && mutant != text && TailPointerProblems(mutant).Length > 0,
                "P1-64 tail pointer mutation self-test: " + label + " is flagged", "no problem flagged");
        // P1-71: directlyAbove reads a trailing comment on a code line between the statement's block and the
        // declaration as comment text (CommentLines), so that line is a block of its own and the statement's block is
        // no longer the last one: flagged (fail closed, planted inside EchoFormat55). On the line right after the block
        // (the Alias55 const) a trailing comment joins the statement's block instead: read, not flagged (planted).
        const string EchoLine = "        public override string ToString() => \"[no format]\";";
        const string AliasLine = "    const string Alias55 = \"alias\";";
        var echoTrailing = text.Replace(EchoLine, EchoLine + " // planted trailing comment", StringComparison.Ordinal);
        check(echoTrailing != text && TailPointerProblems(echoTrailing).Length > 0,
            "P1-71 tail pointer mutation self-test: a trailing comment on an EchoFormat55 code line below the"
            + " statement's block is flagged (fail closed)", "no problem flagged");
        var aliasTrailing = text.Replace(AliasLine, AliasLine + " // planted trailing comment",
            StringComparison.Ordinal);
        var aliasProblems = TailPointerProblems(aliasTrailing);
        check(aliasTrailing != text && aliasProblems.Length == 0,
            "P1-71 tail pointer self-test: a trailing comment on the Alias55 line right after the statement's block"
            + " joins that block (planted copy) and is not flagged", aliasProblems);
        // P1-71: the parenthesised ("a:b") plant of FormatColon is called a control (it passed before P1-68), one line.
        check(CommentChars(text).Contains("copy is a control (already passing before P1-68)", StringComparison.Ordinal),
            "P1-71 stated: the parenthesised (\"a:b\") FormatColon plant's comment calls it a control"
            + " (already passing before P1-68)",
            "wording not found in a comment");
        foreach (var (label, kept) in new[]
        {
            ("a '///' pointer",
                text.Replace("// P1-61: Hole then appends", "/// P1-61: Hole then appends", StringComparison.Ordinal)
                    .Replace("// see the synthetic tail statement (P1-58)",
                        "/// see the synthetic tail statement (P1-58)", StringComparison.Ordinal)),
            ("the synthetic tail statement's line as a block comment", statementLine.Length == 0 ? text
                : text.Replace(statementLine,
                    statementLine.Replace("// P1-58:", "/* P1-58:", StringComparison.Ordinal) + " */",
                    StringComparison.Ordinal)),
        })
        {
            var keptProblems = TailPointerProblems(kept);
            check(kept != text && keptProblems.Length == 0,
                "P1-64 tail pointer self-test: " + label + " (planted copy) is read and not flagged", keptProblems);
        }

        // P1-74: SentenceEnd reads every '.' followed by whitespace as a sentence end, an abbreviation's ('e.g. ') and
        // a task id's ('P1-58. ') too: the clause starts after it, so a label before it is not read (stated, fail
        // closed: flagged, planted); the same sentence without that '.' is read whole and not flagged (controls).
        foreach (var (label, planted, controlCopy) in new[]
        {
            ("'e.g. '", text + "\n// A raw quote, reasoned e.g. here cannot build (P10-61 measured $$ only).\n",
                text + "\n// A raw quote, reasoned for example here cannot build (P10-61 measured $$ only).\n"),
            ("'P1-58. '",
                text + "\n// A raw quote, reasoned as for P1-58. here cannot build (P10-61 measured $$ only).\n",
                text + "\n// A raw quote, reasoned as for P1-58, here cannot build (P10-61 measured $$ only).\n"),
        })
        {
            var controlProblems = CannotBuildProblems(controlCopy);
            check(CannotBuildProblems(planted).Length > 0 && controlProblems.Length == 0,
                "P1-74 cannot-build stated limit: SentenceEnd reads " + label + " as a sentence end, so a label"
                + " before it is not read (planted copy flagged; its copy without that '.' not flagged)",
                "control problems '" + controlProblems + "'");
        }
        // P1-74: the P1-71 bare '//' and '*' block-split plants, each with a control copy without the bare line: one
        // block, the labelled phrase read whole, not flagged (the bare line alone splits it).
        foreach (var (label, suffix, bare) in new[]
        {
            ("a bare '//' line", "\n// reasoned, P10-61 measured $$ only: a raw quote here\n//\n// cannot build.\n",
                "\n//\n"),
            ("a bare '*' line",
                "\n/*\n * reasoned, P10-61 measured $$ only: a raw quote here\n *\n * cannot build.\n */\n", "\n *\n"),
        })
        {
            var joined = suffix.Replace(bare, "\n", StringComparison.Ordinal);
            var joinedProblems = CannotBuildProblems(text + joined);
            check(joined != suffix && CannotBuildProblems(text + suffix).Length > 0 && joinedProblems.Length == 0,
                "P1-74 cannot-build block split control: the labelled phrase without " + label
                + " (planted copy) is one block and not flagged", joinedProblems);
        }
        // P1-74: directlyAbove reads lines, not comment kinds (stated as intended): comment text on the line right
        // after the statement's block continues the block (a comment-only line there, as the P1-71 Alias55 trailing
        // comment); comment text on a later line, past a code or blank line, is a block of its own and flagged (fail
        // closed).
        const string EchoClassLine = "    sealed class EchoFormat55 : IFormattable";
        const string AboveMessage = "not in the comment block directly above the FormatClauseSelfTests declaration";
        var echoMessage = TailPointerProblems(echoTrailing);
        check(echoMessage.Contains(AboveMessage, StringComparison.Ordinal),
            "P1-74 tail pointer: the P1-71 EchoFormat55 trailing-comment plant is flagged as " + AboveMessage,
            echoMessage);
        foreach (var (label, mutant, flagged) in new[]
        {
            ("a comment-only line right after the statement's block (before the Alias55 line)",
                text.Replace("\n" + AliasLine, "\n    // planted comment line\n" + AliasLine, StringComparison.Ordinal),
                false),
            ("a comment-only line after the Alias55 line (past a code line)",
                text.Replace(AliasLine + "\n", AliasLine + "\n    // planted comment line\n", StringComparison.Ordinal),
                true),
            ("a trailing comment on the EchoFormat55 class line (past a blank line)",
                text.Replace(EchoClassLine + "\n", EchoClassLine + " // planted trailing comment\n",
                    StringComparison.Ordinal), true),
        })
        {
            var mutantProblems = TailPointerProblems(mutant);
            check(mutant != text
                    && (flagged ? mutantProblems.Contains(AboveMessage, StringComparison.Ordinal)
                        : mutantProblems.Length == 0),
                "P1-74 tail pointer stated reading: " + label + " (planted copy) is "
                + (flagged ? "flagged" : "read and not flagged"),
                "problems '" + mutantProblems + "'");
        }
        // P1-74: FormatColon's literal limit (DeadlineSourceScan): the P1-68 comment no longer says the planted sources
        // hold none, the verbatim plant holds a ':' inside its literal, the always-true verbatim.Contains is gone from
        // literalLimit, and a four-quote nested raw literal (""""a:b"""") is planted and pinned in literalLimit.
        var scanComments = CommentChars(text);
        var scanLines = text.Split('\n');
        var verbatimLine = scanLines.FirstOrDefault(line => line.TrimStart()
            .StartsWith("var verbatim = \"var t = $$\"", StringComparison.Ordinal)) ?? "";
        var verbatimAt = verbatimLine.IndexOf('@', StringComparison.Ordinal);
        var verbatimEnd = verbatimLine.IndexOf(".Length", StringComparison.Ordinal);
        var fourQuoteLine = scanLines.FirstOrDefault(line => line.TrimStart()
            .StartsWith("var fourQuote = \"var t = $$\"", StringComparison.Ordinal)) ?? "";
        var limitStart = text.IndexOf("var literalLimit = ", StringComparison.Ordinal);
        var limitEnd = limitStart < 0 ? -1 : DeadlineSourceScan.CodeMask(text).IndexOf(';', limitStart);
        var limitStatement = limitEnd < 0 ? "" : text[limitStart..limitEnd];
        check(!scanComments.Contains("the planted sources hold none", StringComparison.Ordinal),
            "P1-74 stated: the P1-68 FormatColon limit comment no longer says the planted sources hold none",
            "stale wording found");
        check(verbatimAt >= 0 && verbatimEnd > verbatimAt
                && verbatimLine[verbatimAt..verbatimEnd].Contains(':', StringComparison.Ordinal),
            "P1-74 static: the P1-71 verbatim FormatColon plant holds a ':' inside its literal",
            "line '" + verbatimLine.Trim() + "'");
        check(limitStatement.Length > 0 && !limitStatement.Contains("verbatim.Contains(", StringComparison.Ordinal)
            && limitStatement.Contains("FormatColon(fourQuote)", StringComparison.Ordinal)
            && fourQuoteLine.Contains("Q4 + \"a:b\" + Q4", StringComparison.Ordinal),
            "P1-74 static: literalLimit drops the always-true verbatim.Contains and pins the four-quote nested raw"
            + " plant (\"\"\"\"a:b\"\"\"\")",
            "statement '" + limitStatement + "', plant '" + fourQuoteLine.Trim() + "'");
        check(scanComments.Contains("P1-74: a four-quote nested raw literal", StringComparison.Ordinal),
            "P1-74 stated: FormatColon's four-quote nested raw literal limit is stated in a comment",
            "wording not found in a comment");

        // P1-77: SentenceEnd reads no abbreviation list (the fail-closed limit stays stated): 'i.e. ' and a task id
        // ('P1-74. ') end a sentence too, so a label before either is not read (flagged); the same sentence without
        // that '.' is read whole and not flagged (controls). The P1-74 'e.g. ' and 'P1-58. ' plants are unchanged.
        foreach (var (p177Label, p177Planted, p177Control) in new[]
        {
            ("'i.e. '", text + "\n// A raw quote, reasoned i.e. here cannot build (P10-61 measured $$ only).\n",
                text + "\n// A raw quote, reasoned that is here cannot build (P10-61 measured $$ only).\n"),
            ("'P1-74. '",
                text + "\n// A raw quote, reasoned as for P1-74. here cannot build (P10-61 measured $$ only).\n",
                text + "\n// A raw quote, reasoned as for P1-74, here cannot build (P10-61 measured $$ only).\n"),
        })
        {
            var p177ControlProblems = CannotBuildProblems(p177Control);
            check(CannotBuildProblems(p177Planted).Length > 0 && p177ControlProblems.Length == 0,
                "P1-77 cannot-build stated limit: SentenceEnd reads " + p177Label + " as a sentence end (no"
                + " abbreviation list), so a label before it is not read (planted copy flagged; its copy without"
                + " that '.' not flagged)",
                "control problems '" + p177ControlProblems + "'");
        }
        // P1-77: FormatColon's literal limit stays stated (DeadlineSourceScan): two interpolated literals in the hole
        // ($"x:{y}" and $"{"a:"}") are planted beside the verbatim and raw ones and pinned in literalLimit as measured.
        var interpolatedLine = scanLines.FirstOrDefault(line => line.TrimStart()
            .StartsWith("var interpolated = \"var t = $$\"", StringComparison.Ordinal)) ?? "";
        check(limitStatement.Contains("FormatColon(interpolated)", StringComparison.Ordinal)
            && limitStatement.Contains("FormatColon(interpolatedPlain)", StringComparison.Ordinal)
            && interpolatedLine.Contains("{{$\\\"{\\\"a:\\\"}\\\".Length", StringComparison.Ordinal)
            && scanComments.Contains("P1-77: an interpolated literal in the hole", StringComparison.Ordinal),
            "P1-77 static: FormatColon's literal limit stays stated, its interpolated plants ($\"x:{y}\" and"
            + " $\"{\"a:\"}\") pinned in literalLimit",
            "statement '" + limitStatement + "', plant '" + interpolatedLine.Trim() + "'");

        // P1-77: FormatClauseCaller reads its own file (OwnText), so the stated wordings of this block are pinned by
        // text (WordingProblems) and its lines by width (WidthProblems).
        // P1-80: OwnText takes the text the caller already has (self: this file as VisibilitySelfTest reads it under
        // the root Program.cs passes), LF-normalised; no root walk of its own. "" when self is "" (not read).
        static string OwnText(string self) => self.ReplaceLineEndings("\n");
        // P1-77: the comment lines right over the first line of own whose trimmed text starts with anchor, joined by
        // single spaces (each line's '//' and outer spaces dropped); "" when there is none. A reader of its own, so the
        // P1-66 count of this block's CommentOver calls is unchanged.
        // P1-80: read from the block's line 'line' (0 is its first line) through its last, so WordingProblems reads
        // each wording at its stated position (the wording starts that line's text); "" when line is outside the block.
        static string WordingAbove(string own, string anchor, int line = 0)
        {
            var rows = own.Split('\n');
            var at = Array.FindIndex(rows, row => row.TrimStart().StartsWith(anchor, StringComparison.Ordinal));
            var first = at;
            while (first > 0 && rows[first - 1].TrimStart().StartsWith("//", StringComparison.Ordinal))
                first--;
            return at < 0 || line < 0 || first + line >= at ? ""
                : string.Join(" ", rows[(first + line)..at].Select(row => row.Trim().TrimStart('/').Trim()));
        }
        // P1-77: each stated wording not found in the comment block over its anchor; "" when all are there.
        // P1-80: each wording is read at its stated line of that block (WordingAbove from Line, the wording starting
        // its text), so a wording moved to another line of the same block is flagged too.
        // P1-83: a wording's Line counts from the top of the comment block over its anchor (0 is its first line), so a
        // line added above a wording, at the block's top too, moves it and its Line must be re-pinned (planted below).
        static string WordingProblems(string own, (string Anchor, int Line, string Wording)[] wordings) =>
            string.Join("; ", wordings
                .Where(entry => !WordingAbove(own, entry.Anchor, entry.Line)
                    .StartsWith(entry.Wording, StringComparison.Ordinal))
                .Select(entry => "'" + entry.Wording + "' not at line " + N(entry.Line) + " of the block over "
                    + entry.Anchor));
        // P1-77: the lines of this block over 120 columns, from its comment block's first line (the '//' lines right
        // over the declaration) through its closing brace (the first '    }' line after it), as 'line n (w columns)'.
        static string WidthProblems(string own)
        {
            var rows = own.Split('\n');
            var declaration = Array.FindIndex(rows,
                row => row.TrimStart().StartsWith("static void FormatClauseCaller(", StringComparison.Ordinal));
            if (declaration < 0) return "FormatClauseCaller not found";
            var first = declaration;
            while (first > 0 && rows[first - 1].TrimStart().StartsWith("//", StringComparison.Ordinal))
                first--;
            var last = Array.FindIndex(rows, declaration, row => row == "    }");
            return last < 0 ? "FormatClauseCaller's closing brace not found"
                : string.Join("; ", Enumerable.Range(first, last - first + 1).Where(k => rows[k].Length > 120)
                    .Select(k => "line " + N(k + 1) + " (" + N(rows[k].Length) + " columns)"));
        }
        var wordings = new (string Anchor, int Line, string Wording)[]
        {
            ("static void FormatClauseCaller(", 20, "P1-74: SentenceEnd's abbreviation reading, the block-split"
                + " controls, directlyAbove's line reading, the EchoFormat55 message and FormatColon's four-quote raw"
                + " and verbatim ':' plants are checks here and sub-checks of the tail entry, not entries: the pin"
                + " stays 11"),
            ("static void FormatClauseCaller(", 23, "P1-77: the interpolated FormatColon plants are sub-checks of the"
                + " tail entry; SentenceEnd's 'i.e. ' and 'P1-74. ' plants, the stated wordings read from this file"
                + " (OwnText) and its 120-column width pin are checks here, not entries: the pin stays 11"),
            ("static bool SentenceEnd(", 2, "P1-74 stated limit: an abbreviation's '.' ('e.g. ') or a task id's"
                + " ('P1-58. ') followed by whitespace is a sentence end too, so a label before it is not read"),
            ("static bool SentenceEnd(", 4, "P1-77: no abbreviation list is read (stated, fail closed): 'i.e. ' and a"
                + " task id's ('P1-74. ') '.' end a sentence too"),
            ("static string TailPointerProblems(", 11, "P1-74: intended: lines are read, not comment kinds: comment"
                + " text on the line right after the block (a comment-only line or a trailing comment there)"
                + " continues the block"),
            ("static string TailPointerProblems(", 14, "P1-77: the trailing comment there is the P1-71 Alias55"
                + " trailing-comment plant (aliasTrailing"),
            ("foreach (var (label, planted, controlCopy) in new[]", 0, "P1-74: SentenceEnd reads every '.' followed by"
                + " whitespace as a sentence end, an abbreviation's ('e.g. ') and a task id's ('P1-58. ') too"),
            ("foreach (var (label, suffix, bare) in new[]", 0, "P1-74: the P1-71 bare '//' and '*' block-split plants,"
                + " each with a control copy without the bare line"),
            ("const string EchoClassLine", 0, "P1-74: directlyAbove reads lines, not comment kinds (stated as"
                + " intended)"),
            ("var scanComments = CommentChars(text);", 0, "P1-74: FormatColon's literal limit (DeadlineSourceScan): the"
                + " P1-68 comment no longer says the planted sources hold none"),
            ("static void FormatClauseCaller(", 27, "P1-80: the wording positions, the FormatClauseSelfTests width pin,"
                + " OwnText's self and the header order pin are checks here, not entries: the pin stays 11"),
            ("static void FormatClauseCaller(", 29, "P1-83: the label hash, the wording offset plants, the one-word"
                + " line pin and the header width, order and run pins are checks here, not entries: the pin stays 11"),
            ("static string WordingProblems(", 3, "P1-83: a wording's Line counts from the top of the comment block"
                + " over its anchor (0 is its first line), so a line added above a wording, at the block's top too,"
                + " moves it and its Line must be re-pinned"),
        };
        var own = OwnText(self);
        var ownWording = own.Length == 0 ? "own file not read" : WordingProblems(own, wordings);
        check(ownWording.Length == 0, "P1-77 stated: the P1-74 and P1-77 wordings of FormatClauseCaller are read by"
            + " text from this file, each in the comment block over its anchor", ownWording);
        foreach (var (staleLabel, stale) in new[]
        {
            ("the P1-74 SentenceEnd limit reworded",
                own.Replace("sentence end too, so a label before it " + "is not read (fail closed",
                    "sentence end only, so a label before it " + "is not read (fail closed", StringComparison.Ordinal)),
            ("the directlyAbove comment without its Alias55 plant",
                own.Replace("P1-71 Alias55 " + "trailing-comment plant", "P1-71 plant", StringComparison.Ordinal)),
        })
            check(own.Length > 0 && stale != own && WordingProblems(stale, wordings).Length > 0,
                "P1-77 stated wording planted self-test: " + staleLabel + " (planted copy) is flagged",
                "no problem flagged");
        var ownWidth = own.Length == 0 ? "own file not read" : WidthProblems(own);
        check(ownWidth.Length == 0, "P1-77 width: FormatClauseCaller's lines, from its comment block's first line"
            + " through its closing brace, are at most 120 columns", ownWidth);
        // P1-77: a 121-column comment line planted as the block's first line is caught (named by its line); a
        // 120-column one there, and a 121-column one above the block past a blank line, are not (controls).
        const string WideAnchor = "\n    // P1-58: the format clause " + "reader's self-tests";
        var wideAt = own.IndexOf(WideAnchor, StringComparison.Ordinal);
        var wideLine = wideAt < 0 ? 0 : own[..wideAt].Count(c => c == '\n') + 2;
        foreach (var (wideLabel, wideText, wideFlagged) in new[]
        {
            ("a 121-column comment line planted as the block's first line is flagged",
                "    // " + new string('w', 114) + "\n", true),
            ("a 120-column comment line there is not flagged (control)",
                "    // " + new string('w', 113) + "\n", false),
            ("a 121-column comment line above the block, past a blank line, is not flagged (control)",
                "    // " + new string('w', 114) + "\n\n", false),
        })
        {
            var wide = own.Replace(WideAnchor, "\n" + wideText + WideAnchor[1..], StringComparison.Ordinal);
            var wideProblems = WidthProblems(wide);
            check(wideAt >= 0 && wide != own && (wideFlagged
                    ? wideProblems.Contains("line " + N(wideLine) + " (121 columns)", StringComparison.Ordinal)
                    : wideProblems.Length == 0),
                "P1-77 width planted self-test: " + wideLabel, "problems '" + wideProblems + "'");
        }

        // ---- P1-80: format clause follow-ups ----
        // Each stated wording is read at its line in the comment block over its anchor (WordingProblems): a copy with
        // a comment line inserted over the P1-74 wording of this block, and one with the P1-77 TailPointerProblems
        // wording moved over its P1-74 wording, are flagged; the block-wide reading (WordingAbove from line 0,
        // contained anywhere) still finds every wording in both, so only the position fails.
        const string P174Line = "\n    // P1-74: SentenceEnd's abbreviation reading, the block-split controls,";
        const string P177Trailing = "\n        // P1-77: the trailing comment there is the P1-71 Alias55"
            + " trailing-comment plant (aliasTrailing, below): that\n        // plant is the one pin of the"
            + " trailing-comment half of this reading.";
        const string P174Intended = "\n        // P1-74: intended: lines are read, not comment kinds:";
        foreach (var (movedLabel, moved) in new[]
        {
            ("a comment line inserted over the P1-74 wording of FormatClauseCaller's block",
                own.Replace(P174Line, "\n    // P1-80 planted line." + P174Line, StringComparison.Ordinal)),
            ("the P1-77 TailPointerProblems wording moved over its P1-74 wording",
                own.Replace(P177Trailing, "", StringComparison.Ordinal)
                    .Replace(P174Intended, P177Trailing + P174Intended, StringComparison.Ordinal)),
        })
        {
            var blockWide = wordings.All(entry => WordingAbove(moved, entry.Anchor)
                .Contains(entry.Wording, StringComparison.Ordinal));
            check(own.Length > 0 && moved != own && blockWide && WordingProblems(moved, wordings).Length > 0,
                "P1-80 wording position planted self-test: " + movedLabel + " (planted copy) is flagged, each"
                + " wording still in its block", moved == own ? "copy not planted"
                    : blockWide ? "no problem flagged" : "a wording left its block");
        }

        // P1-80: FormatClauseSelfTests' lines (DeadlineSourceScan), from its declaration through its closing brace
        // (the first '    }' line after it), are at most 120 columns (SelfTestsWidthProblems, 'line n (w columns)').
        // The P1-80 wrap there is layout only: line breaks and indentation, a comment line split with its '//' and a
        // label literal split with '" + "' (each label's text unchanged); its 11 entries and their checks are kept.
        static string SelfTestsWidthProblems(string source)
        {
            var rows = source.Split('\n');
            var declaration = Array.FindIndex(rows,
                row => row.TrimStart().StartsWith(FormatDeclaration, StringComparison.Ordinal));
            if (declaration < 0) return "FormatClauseSelfTests not found";
            var last = Array.FindIndex(rows, declaration, row => row == "    }");
            return last < 0 ? "FormatClauseSelfTests' closing brace not found"
                : string.Join("; ", Enumerable.Range(declaration, last - declaration + 1)
                    .Where(k => rows[k].Length > 120)
                    .Select(k => "line " + N(k + 1) + " (" + N(rows[k].Length) + " columns)"));
        }
        var selfTestsWidth = SelfTestsWidthProblems(text);
        check(selfTestsWidth.Length == 0, "P1-80 width: FormatClauseSelfTests' lines, from its declaration through"
            + " its closing brace, are at most 120 columns", selfTestsWidth);
        // P1-80: a 121-column line planted right under the declaration's '{' is caught (named by its line); a
        // 120-column one there, and a 121-column one right over the declaration, are not (controls).
        var selfTestsRows = text.Split('\n');
        var selfTestsAt = Array.FindIndex(selfTestsRows,
            row => row.TrimStart().StartsWith(FormatDeclaration, StringComparison.Ordinal));
        foreach (var (selfWideLabel, selfWideAt, selfWideText, selfWideFlagged) in new[]
        {
            ("a 121-column line planted right under the declaration's '{' is flagged", selfTestsAt + 2,
                "        // " + new string('w', 110), true),
            ("a 120-column line there is not flagged (control)", selfTestsAt + 2,
                "        // " + new string('w', 109), false),
            ("a 121-column line right over the declaration is not flagged (control)", selfTestsAt,
                "    // " + new string('w', 114), false),
        })
        {
            var selfWideRows = selfTestsRows.ToList();
            if (selfTestsAt >= 0) selfWideRows.Insert(selfWideAt, selfWideText);
            var selfWideProblems = SelfTestsWidthProblems(string.Join("\n", selfWideRows));
            check(selfTestsAt >= 0 && (selfWideFlagged
                    ? selfWideProblems.Contains("line " + N(selfWideAt + 1) + " (121 columns)",
                        StringComparison.Ordinal)
                    : selfWideProblems.Length == 0),
                "P1-80 width planted self-test: " + selfWideLabel, "problems '" + selfWideProblems + "'");
        }

        // P1-80: OwnText takes the text the caller already has (self), so FormatClauseCaller's code (CodeMask:
        // comments and literals blanked), from its declaration to its closing brace, names no AppContext.BaseDirectory,
        // DirectoryInfo or File.ReadAllText, and its call passes self (OwnTextProblems; planted: the root walk
        // restored, and the call without self, are flagged).
        static string OwnTextProblems(string source)
        {
            var code = DeadlineSourceScan.CodeMask(source);
            var at = code.IndexOf("static void FormatClauseCaller(", StringComparison.Ordinal);
            var end = at < 0 ? -1 : code.IndexOf("\n    }\n", at, StringComparison.Ordinal);
            var problems = new[] { "AppContext.BaseDirectory", "DirectoryInfo", "File.ReadAllText" }
                .Where(name => end >= 0 && code[at..end].Contains(name, StringComparison.Ordinal))
                .Select(name => "FormatClauseCaller's code names " + name).ToList();
            if (end < 0) problems.Add("FormatClauseCaller not found");
            if (!code.Contains("FormatClauseCaller(scan, self, check);", StringComparison.Ordinal))
                problems.Add("the FormatClauseCaller call does not pass self");
            return string.Join("; ", problems);
        }
        var ownTextProblems = own.Length == 0 ? "own file not read" : OwnTextProblems(own);
        check(ownTextProblems.Length == 0, "P1-80 stated: OwnText reads the text the caller passes (self), with no"
            + " root walk of its own", ownTextProblems);
        foreach (var (rootLabel, rootCopy) in new[]
        {
            ("the root walk restored in FormatClauseCaller", own.Replace("\n        const string FormatDeclaration = ",
                "\n        var folder = new DirectoryInfo(AppContext.BaseDirectory);"
                + "\n        const string FormatDeclaration = ", StringComparison.Ordinal)),
            ("the call without self", own.Replace("FormatClauseCaller(scan, self, check);",
                "FormatClauseCaller(scan, check);", StringComparison.Ordinal)),
        })
            check(own.Length > 0 && rootCopy != own && OwnTextProblems(rootCopy).Length > 0,
                "P1-80 OwnText planted self-test: " + rootLabel + " (planted copy) is flagged", "no problem flagged");

        // P1-80: the file header lists P1-77 (after P1-76, before P1-78) and P1-80 (after P1-79, before oracle 3), in
        // order (each '//   <id>: ' header line present and after the one before it); a copy moving the P1-77 entry
        // (its line and the '//      ' lines under it) after the P1-78 entry is flagged.
        // P1-85: read by the class-level P179HeaderOrder and moved by P175MoveEntry (P180HeaderOrder and P180MoveEntry
        // folded in); the plant is flagged for the P1-78 line alone (line 3 of the order, pinned text).
        var p180Ids = new[] { "P1-76", "P1-77", "P1-78", "P1-79", "P1-80", "3. A stalled" };
        var p180Header = own.Length == 0 ? "own file not read" : string.Join("; ", new[]
            {
                HeaderLineProblems(own, "P1-76", "P1-77", "P1-78", "P1-79", "P1-80"), P179HeaderOrder(own, p180Ids),
            }.Where(problem => problem.Length > 0));
        check(p180Header.Length == 0, "P1-80 stated pins: the file header has the P1-77 and P1-80 lines, in order"
            + " (P1-76, P1-77, P1-78, P1-79, P1-80, oracle 3)", p180Header);
        var p180Moved = P175MoveEntry(own, "P1-77", "P1-78");
        var p180MovedProblems = P179HeaderOrder(p180Moved, p180Ids);
        check(p180Moved != own && p180MovedProblems == "header line 3 of " + string.Join(", ", p180Ids)
                + " is not after line 2",
            "P1-80 header planted self-test: the P1-77 entry moved after the P1-78 entry is flagged",
            p180Moved == own ? "copy not planted" : "problems '" + p180MovedProblems + "'");
        // P1-85: the P1-80 path's move helper returns the LF text when an anchor is missing: a CRLF copy of own with
        // a missing entry id, and with a missing target id, returns own (planted).
        var p185Crlf = own.Replace("\n", "\r\n", StringComparison.Ordinal);
        foreach (var (p185Label, p185Id, p185After) in new[]
        {
            ("a missing entry id", "P1-" + "99", "P1-78"),
            ("a missing target id", "P1-77", "P1-" + "99"),
        })
        {
            var p185Missing = P175MoveEntry(p185Crlf, p185Id, p185After);
            check(own.Length > 0 && p185Missing == own, "P1-85 move entry planted self-test (P1-80 path): a CRLF copy"
                + " with " + p185Label + " returns the LF text", p185Missing == p185Crlf ? "the CRLF copy returned"
                    : "another text returned");
        }

        var formatTests = DeadlineSourceScan.FormatClauseSelfTests();
        check(formatTests.Count == 11, "P1-58 static: DeadlineSourceScan.FormatClauseSelfTests has its 11 entries"
            + " (9 P1-55 quote, control, MemberBody and global:: cases; the one-dollar raw literal's shared path;"
            + " the synthetic tail)",
            N(formatTests.Count) + " entries");
        foreach (var (label, problem) in formatTests)
            check(problem.Length == 0, "P1-55 format clause self-test: " + label, problem);
        var first = DeadlineSourceScan.CallChainSelfTests().Select(test => test.Label).FirstOrDefault() ?? "";
        check(first.StartsWith("a block-bodied chain", StringComparison.Ordinal)
                && !first.Contains("P1-55", StringComparison.Ordinal)
                && !first.Contains("FormatClauseSelfTests", StringComparison.Ordinal),
            "P1-58 static: CallChainSelfTests entry 1 is the block-bodied chain alone (no P1-55 format clause suffix;"
            + " FormatClauseSelfTests has its own caller)", first);
        // P1-65: read through the shared CommentOver (whole-line match), no walk of its own.
        const string GlobalProbe = "var global = new EchoFormat55();";
        var probeFound = scan.ReplaceLineEndings("\n").Split('\n').Any(line => line.Trim() == GlobalProbe);
        var above = CommentOver(scan, GlobalProbe, whole: true);
        check(above.Contains("intentional", StringComparison.Ordinal),
            "P1-58 stated: the compiled probe's local named global in FormatClauseSelfTests has a comment above it"
            + " saying it is intentional", probeFound ? "comment above: '" + above + "'" : "declaration not found");

        // ---- P1-83: format clause follow-ups ----
        // The 11 FormatClauseSelfTests runtime labels are pinned by the SHA-256 of their text joined by '\n'
        // (P183LabelProblems, lowercase hex). The hash was taken from the labels as they stood before the P1-80 wrap
        // (6ee21d54^), so its holding checks the P1-80 claim that the wrap is layout only; a copy of the labels with
        // one label changed is flagged (planted).
        // P1-86: re-hash by hand, after checking that a label change is intended: the failing P1-83 check prints the
        // new hash (SHA-256 of the 11 labels' UTF-8 text joined by '\n', lowercase hex) and the labels; write it
        // here. Source of this hash: the labels at 6ee21d54^ (tests/cli/DeadlineSourceScan.cs), re-hashed from that
        // source by P1-86 to this same value.
        const string P183LabelHash = "f59ee6fab8fb08e39b99fada762fb11d2c46eaafc786ba61431c27c31c8eedb9";
        static string P183LabelProblems(IEnumerable<string> labels)
        {
            var joined = string.Join("\n", labels);
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                Encoding.UTF8.GetBytes(joined))).ToLowerInvariant();
            return hash == P183LabelHash ? "" : "labels hash " + hash + ", not the pinned one: " + joined;
        }
        var p183Labels = formatTests.Select(entry => entry.Label).ToList();
        var p183LabelProblems = P183LabelProblems(p183Labels);
        check(p183Labels.Count == 11 && p183LabelProblems.Length == 0, "P1-83 static: the 11 FormatClauseSelfTests"
            + " labels hash to their text before the P1-80 wrap (the wrap is layout only)", p183LabelProblems);
        var p183Changed = p183Labels.Select((entry, k) => k != 4 ? entry
            : entry.Replace("closing brace run", "closing brace", StringComparison.Ordinal)).ToList();
        check(p183Labels.Count == 11 && p183Changed[4] != p183Labels[4] && P183LabelProblems(p183Changed).Length > 0,
            "P1-83 label pin planted self-test: a copy with the fifth label changed is flagged",
            p183Labels.Count != 11 ? "labels not read" : p183Changed[4] == p183Labels[4] ? "copy not planted"
                : "no problem flagged");

        // P1-83: a wording's Line counts from the top of the comment block over its anchor (stated over
        // WordingProblems): a comment line inserted as the first line of this block moves every wording of it, so
        // the copy is flagged at the P1-74, P1-77 and P1-80 lines, while the block-wide reading still finds each
        // wording; the same copy with those Lines re-pinned one lower passes (control).
        var p183Top = own.Replace(WideAnchor, "\n    // P1-83 planted top line." + WideAnchor,
            StringComparison.Ordinal);
        var p183TopProblems = WordingProblems(p183Top, wordings);
        var p183TopWide = wordings.All(entry => WordingAbove(p183Top, entry.Anchor)
            .Contains(entry.Wording, StringComparison.Ordinal));
        check(own.Length > 0 && p183Top != own && p183TopWide
                && new[] { 20, 23, 27 }.All(line => p183TopProblems.Contains("' not at line " + N(line)
                    + " of the block over static void FormatClauseCaller(", StringComparison.Ordinal)),
            "P1-83 wording offset planted self-test: a line inserted at the top of FormatClauseCaller's block flags"
            + " its wordings at their old lines", p183Top == own ? "copy not planted"
                : !p183TopWide ? "a wording left its block" : "problems '" + p183TopProblems + "'");
        var p183Repinned = wordings.Select(entry => entry.Anchor != "static void FormatClauseCaller(" ? entry
            : (Anchor: entry.Anchor, Line: entry.Line + 1, Wording: entry.Wording)).ToArray();
        var p183RepinnedProblems = WordingProblems(p183Top, p183Repinned);
        check(p183Top != own && p183RepinnedProblems.Length == 0, "P1-83 wording offset self-test: the top-insert"
            + " copy with its Lines re-pinned one lower passes (control)", "problems '" + p183RepinnedProblems + "'");

        // P1-83: FormatClauseSelfTests' comment lines (DeadlineSourceScan), from its declaration through its closing
        // brace, each hold more than one word (P183OneWordProblems: a '//' line whose text has no space is named as
        // 'line n'); the P1-80 reflow's one-word lines are rejoined, layout only. Planted: a one-word comment line
        // under the declaration's '{' is flagged; a two-word one there is not (control).
        static string P183OneWordProblems(string source)
        {
            var rows = source.Split('\n');
            var declaration = Array.FindIndex(rows,
                row => row.TrimStart().StartsWith(FormatDeclaration, StringComparison.Ordinal));
            if (declaration < 0) return "FormatClauseSelfTests not found";
            var last = Array.FindIndex(rows, declaration, row => row == "    }");
            return last < 0 ? "FormatClauseSelfTests' closing brace not found"
                : string.Join("; ", Enumerable.Range(declaration, last - declaration + 1)
                    .Where(k => rows[k].TrimStart().StartsWith("//", StringComparison.Ordinal))
                    .Select(k => (Line: k, Words: rows[k].Trim().TrimStart('/').Trim()))
                    .Where(row => row.Words.Length > 0 && !row.Words.Contains(' ', StringComparison.Ordinal))
                    .Select(row => "line " + N(row.Line + 1) + " ('" + row.Words + "')"));
        }
        var p183OneWord = P183OneWordProblems(text);
        check(p183OneWord.Length == 0, "P1-83 layout: FormatClauseSelfTests' comment lines each hold more than one"
            + " word", p183OneWord);
        foreach (var (p183WordLabel, p183WordLine, p183WordFlagged) in new[]
        {
            ("a one-word comment line under the declaration's '{' is flagged", "        // below.", true),
            ("a two-word comment line there is not flagged (control)", "        // see below.", false),
        })
        {
            var p183WordRows = selfTestsRows.ToList();
            if (selfTestsAt >= 0) p183WordRows.Insert(selfTestsAt + 2, p183WordLine);
            var p183WordProblems = P183OneWordProblems(string.Join("\n", p183WordRows));
            check(selfTestsAt >= 0 && (p183WordFlagged
                    ? p183WordProblems.Contains("line " + N(selfTestsAt + 3) + " ('below.')", StringComparison.Ordinal)
                    : !p183WordProblems.Contains("see below.", StringComparison.Ordinal)),
                "P1-83 layout planted self-test: " + p183WordLabel, "problems '" + p183WordProblems + "'");
        }

        // P1-83: the file header's P1-77, P1-80 and P1-83 entries (the '//   <id>: ' line and the '//      ' lines
        // under it) are at most 120 columns (P183HeaderWidth, 'the <id> header entry line n (w columns)'); a
        // 121-column line planted in the P1-80 entry is flagged, a 120-column one is not (control). The P1-83 entry
        // cites the P1-80 runs (red 48015669309, green 48018380753), and the header lists P1-83 after P1-82 and
        // before oracle 3 (P179HeaderOrder; the P1-83 entry moved after the P1-80 entry is flagged).
        // P1-86: read by the class-level HeaderEntryWidth, the one header-entry width reader (its loop folded in).
        static string P183HeaderWidth(string source) => HeaderEntryWidth(source, "P1-77", "P1-80", "P1-83");
        var p183Width = own.Length == 0 ? "own file not read" : P183HeaderWidth(own);
        check(p183Width.Length == 0, "P1-83 width: the P1-77, P1-80 and P1-83 header entries are at most 120"
            + " columns", p183Width);
        var p183OwnRows = own.Split('\n');
        var p183EntryAt = Array.FindIndex(p183OwnRows, row => row.StartsWith("//   P1-80: ", StringComparison.Ordinal));
        foreach (var (p183WideLabel, p183WideLine, p183WideFlagged) in new[]
        {
            ("a 121-column line in the P1-80 entry is flagged", "//      " + new string('x', 113), true),
            ("a 120-column line there is not flagged (control)", "//      " + new string('x', 112), false),
        })
        {
            var p183WideRows = p183OwnRows.ToList();
            if (p183EntryAt >= 0) p183WideRows.Insert(p183EntryAt + 1, p183WideLine);
            var p183WideProblems = P183HeaderWidth(string.Join("\n", p183WideRows));
            check(p183EntryAt >= 0 && (p183WideFlagged
                    ? p183WideProblems.Contains("the P1-80 header entry line " + N(p183EntryAt + 2) + " (121 columns)",
                        StringComparison.Ordinal)
                    : p183WideProblems == p183Width),
                "P1-83 width planted self-test: " + p183WideLabel, "problems '" + p183WideProblems + "'");
        }
        var p183Order = new[] { "P1-80", "P1-81", "P1-82", "P1-83", "3. A stalled" };
        // P1-87: read by the class-level HeaderEntryText, the one header-entry text reader (its own reader folded in).
        var p183Entry = HeaderEntryText(own, "P1-83");
        var p183Header = own.Length == 0 ? "own file not read"
            : string.Join("; ", new[]
            {
                HeaderLineProblems(own, "P1-83"), P179HeaderOrder(own, p183Order),
                p183Entry.Contains("red 48015669309", StringComparison.Ordinal)
                    && p183Entry.Contains("green 48018380753", StringComparison.Ordinal)
                    ? "" : "the P1-83 entry does not cite the P1-80 runs (red 48015669309, green 48018380753)",
            }.Where(problem => problem.Length > 0));
        check(p183Header.Length == 0, "P1-83 stated pins: the file header has the P1-83 line after P1-82, in order,"
            + " citing the P1-80 runs", p183Header);
        var p183Moved = P175MoveEntry(own, "P1-83", "P1-80");
        check(p183Moved != own && P179HeaderOrder(p183Moved, p183Order).Length > 0,
            "P1-83 header planted self-test: the P1-83 entry moved after the P1-80 entry is flagged",
            p183Moved == own ? "copy not planted" : "no problem flagged");

        // ---- P1-86: format clause follow-ups ----
        // P183HeaderWidth and the header-entry part of P179WidthProblems read the one class-level header-entry width
        // reader, HeaderEntryWidth: each calls it once (StripCode of this file) and its entry phrase is spelled once
        // in this file. A 121-column line planted in the P1-80 entry is flagged by HeaderEntryWidth and by
        // P183HeaderWidth with the same text; the P1-79 entry plant for P179WidthProblems sits in the P1-79 part.
        var p186Code = StripCode(own);
        var p186Readers = new[] { "static string P183HeaderWidth(", "static string P179WidthProblems(" }
            .Where(name => System.Text.RegularExpressions.Regex.Matches(MemberText(p186Code, name),
                @"\bHeaderEntryWidth\s*\(").Count != 1)
            .Select(name => name + ".. does not call HeaderEntryWidth once").ToList();
        if (CountOf(own, "\" header entry" + " line \"") != 1)
            p186Readers.Add("the header entry phrase is not spelled once");
        var p186ReaderProblems = own.Length == 0 ? "own file not read" : string.Join("; ", p186Readers);
        check(p186ReaderProblems.Length == 0, "P1-86 stated pins: P183HeaderWidth and P179WidthProblems read the one"
            + " header-entry width reader, HeaderEntryWidth", p186ReaderProblems);
        var p186Rows = own.Split('\n').ToList();
        var p186At = p186Rows.FindIndex(row => row.StartsWith("//   P1-80: ", StringComparison.Ordinal));
        if (p186At >= 0) p186Rows.Insert(p186At + 1, "//      " + new string('x', 113));
        var p186Planted = string.Join("\n", p186Rows);
        var p186Expected = "the P1-80 header entry line " + N(p186At + 2) + " (121 columns)";
        var p186Shared = HeaderEntryWidth(p186Planted, "P1-80");
        var p186Local = P183HeaderWidth(p186Planted);
        check(p186At >= 0 && p186Shared == p186Expected && p186Local == p186Expected, "P1-86 width planted"
            + " self-test: a 121-column line in the P1-80 entry is flagged by HeaderEntryWidth and P183HeaderWidth",
            "HeaderEntryWidth '" + p186Shared + "'; P183HeaderWidth '" + p186Local + "'");

        // P1-86: the P1-21..P1-69 header entries (the '//   P1-<n>: ' lines; the first is P1-39, oracle entries are
        // not read) keep their lines over 120 columns, layout unchanged, as a pinned exception list (P186WideEntries:
        // the entry of each such line, in file order, 13 lines). A 121-column line planted in the P1-64 entry is
        // one more and is flagged; a 120-column one there is not (control).
        const string P186WideEntries = "P1-39, P1-43, P1-47, P1-47, P1-54, P1-55, P1-56, P1-59, P1-63, P1-63, P1-65,"
            + " P1-67, P1-68";
        static string P186WideProblems(string source)
        {
            var ids = System.Text.RegularExpressions.Regex.Matches(source, @"(?m)^//   (P1-(\d+)): ")
                .Where(match => int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) is >= 21 and <= 69)
                .Select(match => match.Groups[1].Value).Distinct().ToArray();
            var wide = HeaderEntryWidth(source, ids);
            var entries = string.Join(", ", wide.Split("; ", StringSplitOptions.RemoveEmptyEntries)
                .Select(problem => problem.Split(' ')[1]));
            return entries == P186WideEntries ? "" : "wide entry lines in " + entries + " (" + wide + ")";
        }
        var p186Wide = own.Length == 0 ? "own file not read" : P186WideProblems(own);
        check(p186Wide.Length == 0 && P186WideEntries.Split(", ").Length == 13, "P1-86 width: the P1-21..P1-69"
            + " header entries have their 13 pinned lines over 120 columns (P186WideEntries)", p186Wide);
        var p186EntryAt = Array.FindIndex(p183OwnRows,
            row => row.StartsWith("//   P1-64: ", StringComparison.Ordinal));
        foreach (var (p186Label, p186Line, p186Flagged) in new[]
        {
            ("a 121-column line in the P1-64 entry is flagged", "//      " + new string('x', 113), true),
            ("a 120-column line there is not flagged (control)", "//      " + new string('x', 112), false),
        })
        {
            var p186WideRows = p183OwnRows.ToList();
            if (p186EntryAt >= 0) p186WideRows.Insert(p186EntryAt + 1, p186Line);
            var p186WideProblems = P186WideProblems(string.Join("\n", p186WideRows));
            check(p186EntryAt >= 0 && (p186Flagged
                    ? p186WideProblems.StartsWith("wide entry lines in P1-39, P1-43, P1-47, P1-47, P1-54, P1-55,"
                        + " P1-56, P1-59, P1-63, P1-63, P1-64, P1-65, P1-67, P1-68 (", StringComparison.Ordinal)
                    : p186WideProblems.Length == 0),
                "P1-86 width planted self-test: " + p186Label, "problems '" + p186WideProblems + "'");
        }

        // P1-86: the comment over P183LabelHash states the manual re-hash step and the hash's source (6ee21d54^),
        // read at its line of that block (WordingProblems); a copy without the source, or without the step, fails.
        var p186Note = new[]
        {
            ("const string P183LabelHash = ", 5, "P1-86: re-hash by hand, after" + " checking that a label change is"
                + " intended: the failing P1-83 check prints the new hash (SHA-256 of the 11 labels' UTF-8 text joined"
                + " by '\\n', lowercase hex) and the labels; write it here. Source of this hash: the labels at"
                + " 6ee21d54^"),
        };
        var p186NoteProblems = own.Length == 0 ? "own file not read" : WordingProblems(own, p186Note);
        check(p186NoteProblems.Length == 0, "P1-86 stated: the comment over P183LabelHash states its manual re-hash"
            + " step and its 6ee21d54^ source", p186NoteProblems);
        foreach (var (p186NoteLabel, p186From, p186To) in new[]
        {
            ("the source dropped", "Source of this hash: the labels at " + "6ee21d54^", "Source: the labels"),
            ("the re-hash step dropped", "re-hash by hand, after " + "checking", "after checking"),
        })
        {
            var p186NoteCopy = own.Replace(p186From, p186To, StringComparison.Ordinal);
            check(CountOf(own, p186From) == 1 && WordingProblems(p186NoteCopy, p186Note).Length > 0,
                "P1-86 re-hash note planted self-test: " + p186NoteLabel + " is flagged",
                N(CountOf(own, p186From)) + " anchors");
        }

        // P1-86: the file header lists P1-86 after P1-85 and before oracle 3, citing the P1-83 runs (red
        // 48232318088, green 48234870116), its entry at most 120 columns (HeaderEntryWidth); a copy moving the P1-86
        // entry after the P1-83 entry is flagged. The P1-80 order plant (P1-80 part) still fails, unchanged.
        var (p186First, p186End) = HeaderEntryRows(p183OwnRows, "P1-86");
        var p186Entry = p186First < 0 ? ""
            : string.Join(" ", p183OwnRows[p186First..p186End].Select(row => row.TrimStart('/').Trim()));
        var p186Order = new[] { "P1-83", "P1-84", "P1-85", "P1-86", "3. A stalled" };
        var p186Header = own.Length == 0 ? "own file not read"
            : string.Join("; ", new[]
            {
                HeaderLineProblems(own, "P1-86"), P179HeaderOrder(own, p186Order), HeaderEntryWidth(own, "P1-86"),
                p186Entry.Contains("red 48232318088", StringComparison.Ordinal)
                    && p186Entry.Contains("green 48234870116", StringComparison.Ordinal)
                    ? "" : "the P1-86 entry does not cite the P1-83 runs (red 48232318088, green 48234870116)",
            }.Where(problem => problem.Length > 0));
        check(p186Header.Length == 0, "P1-86 stated pins: the file header has the P1-86 line after P1-85, in order,"
            + " citing the P1-83 runs, at most 120 columns", p186Header);
        var p186Moved = P175MoveEntry(own, "P1-86", "P1-83");
        check(p186Moved != own && P179HeaderOrder(p186Moved, p186Order).Length > 0,
            "P1-86 header planted self-test: the P1-86 entry moved after the P1-83 entry is flagged",
            p186Moved == own ? "copy not planted" : "no problem flagged");
    }

    // P1-54: the P1-52 follow-ups: the call-chain reader's own self-tests (DeadlineSourceScan.CallChainSelfTests), the
    // reflection ban's reach (a Type field or property naming CliInputsSummary, property and accessor bodies), the
    // Windows guard's return unconditional, WindowsOnlyWriteProblems read whitespace-tolerant, and the Windows position
    // comment (static, self-tests). P1-57: the call-chain entries gain a partial-type and an object-initialiser case (count
    // 12); the reflection aliases are Type-typed and transitive (self-tests below); an earlier conditional return inside
    // the Windows guard is pinned as fine.
    static void LinkWarningReach(string self, string cliProgram, string d, Action<bool, string, string> check)
    {
        var chainTests = DeadlineSourceScan.CallChainSelfTests();
        check(chainTests.Count == 12, "P1-57 static: DeadlineSourceScan.CallChainSelfTests has its 12 entries (block, branch, loop, expression-bodied, goto, delegate, partial-type and object-initialiser cases)", N(chainTests.Count) + " entries");
        foreach (var (label, problem) in chainTests)
            check(problem.Length == 0, "P1-54 call-chain reader self-test: " + label, problem);

        foreach (var (label, extra) in new[]
        {
            ("a Type field naming CliInputsSummary read by reflection in another member", "\nstatic class G { static readonly Type T = typeof(CliInputsSummary); static object? M() => T.GetMethod(\"Escape\"); }\n"),
            ("an expression-bodied Type property naming CliInputsSummary read by reflection in a block member", "\nstatic class G { static Type T => typeof(CliInputsSummary); static object? M() { var t = T; return t.GetMethod(\"Escape\"); } }\n"),
            ("a Type property with a get accessor body naming CliInputsSummary read by reflection in another member", "\nstatic class G { static Type T { get { return typeof(CliInputsSummary); } } static object? M() => T.GetMethod(\"Escape\"); }\n"),
            ("reflection over two statements of a property's get accessor", "\nstatic class G { static object? P { get { var t = typeof(CliInputsSummary); return t.GetMethod(\"Escape\"); } } }\n"),
            ("reflection over two statements of a property's set accessor", "\nstatic class G { static object? P { set { var t = typeof(CliInputsSummary); _ = t.GetMethod(\"Escape\"); } } }\n"),
        })
            check(EscapeDirectProblems(cliProgram, self + extra).Length > 0, "P1-54 reflection reach mutation self-test: " + label + " is flagged", "no problem flagged");
        foreach (var (label, extra) in new[]
        {
            ("a Type field naming another type read by reflection in another member", "\nstatic class G { static readonly Type T = typeof(string); static object? M() => T.GetMethod(\"Trim\"); }\n"),
            ("reflection on another type in a property's get accessor", "\nstatic class G { static object? P { get { var t = typeof(string); return t.GetMethod(\"Trim\"); } } }\n"),
        })
        {
            var unrelated = EscapeDirectProblems(cliProgram, self + extra);
            check(unrelated.Length == 0, "P1-54 reflection reach self-test: " + label + " is not flagged", unrelated);
        }
        foreach (var (label, extra) in new[]
        {
            ("a Type field set from a Type field naming CliInputsSummary, read by reflection in another member", "\nstatic class G { static readonly Type T = typeof(CliInputsSummary); static readonly Type U = T; static object? M() => U.GetMethod(\"Escape\"); }\n"),
            ("a Type property returning a System.Type property naming CliInputsSummary, read by reflection in a block member", "\nstatic class G { static System.Type T { get { return typeof(CliInputsSummary); } } static Type U => T; static object? M() { var u = U; return u.GetMethod(\"Escape\"); } }\n"),
        })
            check(EscapeDirectProblems(cliProgram, self + extra).Length > 0, "P1-57 reflection alias mutation self-test: " + label + " is flagged", "no problem flagged");
        foreach (var (label, extra) in new[]
        {
            ("a lambda parameter in a field initialiser naming CliInputsSummary, spelled like a local read by reflection in another member", "\nstatic class G { static readonly Func<Type, object?> F = t => { return typeof(CliInputsSummary); }; static object? P { get { var t = typeof(string); return t.GetMethod(\"Trim\"); } } }\n"),
            ("a field not typed as Type naming CliInputsSummary, named next to reflection on another type", "\nstatic class G { static readonly Func<Type> F = () => typeof(CliInputsSummary); static object? M() => typeof(string).GetMethod(nameof(F)); }\n"),
        })
        {
            var unrelated = EscapeDirectProblems(cliProgram, self + extra);
            check(unrelated.Length == 0, "P1-57 reflection alias self-test: " + label + " is not taken as an alias", unrelated);
        }

        // P1-60: the alias follow-ups. The P1-54 one-step wording is gone from the comment over ReflectionNearSummary
        // (P1-57 lifted it; planted copy below); a multi-hop chain, a nullable Type and an alias cycle terminate and flag;
        // a short alias name is a bare word (fail closed); a Type[] is a stated limit. P1-63: the using alias of
        // System.Type is followed (its self-test moved to the P1-63 block below, flagged).
        var stale = StaleAliasWordingProblems(self);
        check(stale.Length == 0, "P1-60 stated: the comment over ReflectionNearSummary no longer states the P1-54 one-step-only alias limit", stale);
        var lf = self.ReplaceLineEndings("\n");
        var planted = lf.Replace("\n    " + ReflectionCommentAnchor, "\n    // " + StaleAliasWording[0] + "\n    " + ReflectionCommentAnchor, StringComparison.Ordinal);
        check(planted != lf && StaleAliasWordingProblems(planted).Length > 0, "P1-60 stale wording mutation self-test: the one-step-only wording planted back over ReflectionNearSummary is flagged", "no problem flagged");
        foreach (var (label, extra) in new[]
        {
            ("a three-hop Type alias chain (T from CliInputsSummary, U = T, V = U, W = V) read by reflection in another member", ThreeHopAliases),
            ("an alias cycle through CliInputsSummary (T => U ?? typeof(CliInputsSummary), U => T) read by reflection in another member", AliasCycle),
            ("a nullable Type field (Type?) naming CliInputsSummary read by reflection in another member", "\nstatic class G { static readonly Type? T = typeof(CliInputsSummary); static object? M() => T!.GetMethod(\"Escape\"); }\n"),
            ("limit, bare word: a short alias name T also matches an unrelated type parameter T next to reflection in another type (fail closed)", "\nstatic class G { static readonly Type T = typeof(CliInputsSummary); }\nstatic class H { static object? N<T>() => typeof(T).GetMethod(\"Trim\"); }\n"),
        })
            check(EscapeDirectProblems(cliProgram, self + extra).Length > 0, "P1-60 reflection alias mutation self-test: " + label + " is flagged", "no problem flagged");
        foreach (var (label, extra) in new[]
        {
            ("an alias cycle that never names CliInputsSummary (A => B, B => A) read by reflection", UnrelatedCycle),
            ("control for the bare-word limit: the unrelated type parameter T alone, with no alias named T", "\nstatic class H { static object? N<T>() => typeof(T).GetMethod(\"Trim\"); }\n"),
            ("limit, array: a Type[] field holding typeof(CliInputsSummary) is not followed", "\nstatic class G { static readonly Type[] Ts = [typeof(CliInputsSummary)]; static object? M() => Ts[0].GetMethod(\"Escape\"); }\n"),
        })
        {
            var unrelated = EscapeDirectProblems(cliProgram, self + extra);
            check(unrelated.Length == 0, "P1-60 reflection alias self-test: " + label + " is not flagged", unrelated);
        }

        // P1-63: the alias follow-ups. The walk is bounded (AliasWalk): the three-hop chain and both cycles settle inside
        // the bound (their problem, if any, is the reflection, not AliasWalkUnsettled), and a planted non-shrinking pass
        // (one that always reports an addition) is named instead of hanging. ReflectionNearSummary runs its walk through
        // AliasWalk (static pin).
        foreach (var (label, extra) in new[] { ("the three-hop Type alias chain", ThreeHopAliases), ("the alias cycle through CliInputsSummary", AliasCycle), ("the alias cycle that never names CliInputsSummary", UnrelatedCycle) })
        {
            var walked = EscapeDirectProblems(cliProgram, self + extra);
            check(!walked.Contains(AliasWalkUnsettled, StringComparison.Ordinal), "P1-63 bounded alias walk self-test: " + label + " settles within the pass bound", walked);
        }
        var nonShrinking = AliasWalk(() => true, 64);
        check(nonShrinking.Contains(AliasWalkUnsettled, StringComparison.Ordinal) && AliasWalk(() => false, 1).Length == 0,
            "P1-63 bounded alias walk mutation self-test: a planted non-shrinking pass (always reports an addition) is named after the bound, a settling one is not", nonShrinking);
        var reflectionCode = MemberText(StripCode(lf), "static string ReflectionNearSummary(string source)");
        check(System.Text.RegularExpressions.Regex.IsMatch(reflectionCode, @"\bAliasWalk\s*\(") && !System.Text.RegularExpressions.Regex.IsMatch(reflectionCode, @"\bfor\s*\(\s*var\s+added\b"),
            "P1-63 static: ReflectionNearSummary walks its aliases through the bounded AliasWalk (no unbounded for (var added ..) loop)", reflectionCode.Length == 0 ? "member not found" : "no AliasWalk call, or the unbounded loop is back");
        // A using alias of Type (using RT = System.Type; and its Type, global::System.Type and global using spellings)
        // feeds the Type spellings TypeDeclared reads, so a field typed by it is followed; a using alias of another type
        // is not.
        foreach (var (label, extra) in new[]
        {
            ("a field typed by a using alias of System.Type (using RT = System.Type; RT T) read by reflection in another member", "\nusing RT = System.Type;\nstatic class G { static readonly RT T = typeof(CliInputsSummary); static object? M() => T.GetMethod(\"Escape\"); }\n"),
            ("a field typed by a using alias of Type (using RT = Type; RT? T) read by reflection in another member", "\nusing RT = Type;\nstatic class G { static readonly RT? T = typeof(CliInputsSummary); static object? M() => T!.GetMethod(\"Escape\"); }\n"),
            ("a property typed by a global using alias of global::System.Type read by reflection in another member", "\nglobal using RT = global::System.Type;\nstatic class G { static RT T => typeof(CliInputsSummary); static object? M() => T.GetMethod(\"Escape\"); }\n"),
        })
            check(EscapeDirectProblems(cliProgram, self + extra).Length > 0, "P1-63 reflection alias mutation self-test: " + label + " is flagged", "no problem flagged");
        // A Type[] beside the [..] collection expression: brace-initialised and new-array forms are not followed either
        // (stated limit, as for [..]); a broken chain (W = X, X unrelated to CliInputsSummary) is not flagged.
        foreach (var (label, extra) in new[]
        {
            ("limit, array: a brace-initialised Type[] field ({ typeof(CliInputsSummary) }) is not followed", "\nstatic class G { static readonly Type[] Ts = { typeof(CliInputsSummary) }; static object? M() => Ts[0].GetMethod(\"Escape\"); }\n"),
            ("limit, array: a new Type[] { .. } field holding typeof(CliInputsSummary) is not followed", "\nstatic class G { static readonly Type[] Ts = new Type[] { typeof(CliInputsSummary) }; static object? M() => Ts[0].GetMethod(\"Escape\"); }\n"),
            ("limit, array: a new[] { .. } Type[] field holding typeof(CliInputsSummary) is not followed", "\nstatic class G { static readonly Type[] Ts = new[] { typeof(CliInputsSummary) }; static object? M() => Ts[0].GetMethod(\"Escape\"); }\n"),
            ("control, broken chain: W = X with X unrelated (T from CliInputsSummary unused) read by reflection", "\nstatic class G { static readonly Type T = typeof(CliInputsSummary); static readonly Type X = typeof(string); static readonly Type W = X; static object? M() => W.GetMethod(\"Trim\"); }\n"),
            ("control, using alias of another type: a field typed by using RS = System.String naming CliInputsSummary", "\nusing RS = System.String;\nstatic class G { static readonly RS T = nameof(CliInputsSummary); static object? M() => T.GetType().GetMethod(\"Trim\"); }\n"),
        })
        {
            var unrelated = EscapeDirectProblems(cliProgram, self + extra);
            check(unrelated.Length == 0, "P1-63 reflection alias self-test: " + label + " is not flagged", unrelated);
        }
        // The stale-wording pin also refuses a reworded one-step limit (StaleAliasReworded), planted over ReflectionToken.
        foreach (var reworded in new[] { "only one alias step is followed", "aliases are followed a single step", "one-hop aliases only" })
        {
            var plantedReworded = lf.Replace("\n    " + ReflectionCommentAnchor, "\n    // " + reworded + "\n    " + ReflectionCommentAnchor, StringComparison.Ordinal);
            check(plantedReworded != lf && StaleAliasWordingProblems(plantedReworded).Length > 0, "P1-63 stale wording mutation self-test: a reworded one-step limit ('" + reworded + "') planted over ReflectionNearSummary is flagged", "no problem flagged");
        }

        // ---- P1-67: reflection alias follow-ups ----
        // The file header lists P1-63 and P1-67.
        var p167Header = self.Length == 0 ? "not read" : HeaderLineProblems(self, "P1-63", "P1-67");
        check(p167Header.Length == 0, "P1-67 stated pins: the file header has the P1-63 and P1-67 lines", p167Header);
        // A using alias of a using alias of Type (using RT2 = RT; with RT = System.Type) is followed, in either order and
        // over several links; a using alias declared inside a namespace block is read file-wide (stated, fail closed).
        foreach (var (label, extra) in new[]
        {
            ("a field typed by a using alias of a using alias of System.Type (using RT2 = RT; RT = System.Type) read by reflection in another member", "\nusing RT = System.Type;\nusing RT2 = RT;\nstatic class G { static readonly RT2 T = typeof(CliInputsSummary); static object? M() => T.GetMethod(\"Escape\"); }\n"),
            ("the alias of an alias declared before the alias it names (using RT2 = RT; then RT = Type) typing a Type? field", "\nusing RT2 = RT;\nusing RT = Type;\nstatic class G { static readonly RT2? T = typeof(CliInputsSummary); static object? M() => T!.GetMethod(\"Escape\"); }\n"),
            ("a three-link using alias chain (RT3 = RT2, RT2 = RT, RT = global::System.Type) typing a property", "\nusing RT = global::System.Type;\nusing RT2 = RT;\nglobal using RT3 = RT2;\nstatic class G { static RT3 T => typeof(CliInputsSummary); static object? M() => T.GetMethod(\"Escape\"); }\n"),
            ("limit, namespace scope: a using alias of System.Type inside a namespace block types a field outside it (read file-wide, fail closed)", "\nnamespace P167 { using RT = System.Type; }\nstatic class G { static readonly RT T = typeof(CliInputsSummary); static object? M() => T.GetMethod(\"Escape\"); }\n"),
        })
            check(EscapeDirectProblems(cliProgram, self + extra).Length > 0, "P1-67 reflection alias mutation self-test: " + label + " is flagged", "no problem flagged");
        foreach (var (label, extra) in new[]
        {
            ("control, alias of an alias of another type (using RS2 = RS; RS = System.String) naming CliInputsSummary", "\nusing RS = System.String;\nusing RS2 = RS;\nstatic class G { static readonly RS2 T = nameof(CliInputsSummary); static object? M() => T.GetType().GetMethod(\"Trim\"); }\n"),
            ("control, alias of an undeclared alias (using RT2 = RX;) naming CliInputsSummary", "\nusing RT2 = RX;\nstatic class G { static readonly RT2 T = typeof(CliInputsSummary); static object? M() => T.GetMethod(\"Trim\"); }\n"),
        })
        {
            var unrelated = EscapeDirectProblems(cliProgram, self + extra);
            check(unrelated.Length == 0, "P1-67 reflection alias self-test: " + label + " is not flagged", unrelated);
        }
        // AliasWalk's bound is the small fixed AliasWalkPasses: a planted non-settling pass is named after exactly that
        // many passes; a chain of AliasWalkPasses - 1 Type names settles inside it (flagged for its reflection), one of
        // AliasWalkPasses names is named unsettled (fail closed, stated); ReflectionNearSummary passes it (static).
        // P1-73: the bound check compares the source-read value with itself (the walk runs walkPasses passes and is
        // counted against walkPasses); that ReflectionNearSummary uses the AliasWalkPasses constant is pinned by the
        // separate static check below, and the source literal is that constant's declaration.
        var walkPasses = DeclaredAliasWalkPasses(lf);
        var nonSettlingCalls = 0;
        var nonSettling = AliasWalk(() => { nonSettlingCalls++; return true; }, walkPasses);
        check(walkPasses is >= 5 and <= 16 && nonSettlingCalls == walkPasses && nonSettling.Contains(AliasWalkUnsettled, StringComparison.Ordinal),
            "P1-67 fixed alias walk bound: AliasWalkPasses is a fixed number from 5 to 16 and a planted non-settling pass is named after exactly that many passes",
            "AliasWalkPasses " + (walkPasses > 0 ? N(walkPasses) : "not declared") + ", " + N(nonSettlingCalls)
                + " passes run: " + nonSettling);
        static string AliasChain(int names) => "\nstatic class G { static readonly Type H1 = typeof(CliInputsSummary); "
            + string.Concat(Enumerable.Range(2, Math.Max(names - 1, 0)).Select(k => "static readonly Type H" + N(k) + " = H" + N(k - 1) + "; "))
            + "static object? M() => H" + N(Math.Max(names, 1)) + ".GetMethod(\"Escape\"); }\n";
        var deepest = EscapeDirectProblems(cliProgram, self + AliasChain(walkPasses - 1));
        check(walkPasses > 1 && deepest.Length > 0 && !deepest.Contains(AliasWalkUnsettled, StringComparison.Ordinal),
            "P1-67 fixed alias walk bound self-test: a chain of AliasWalkPasses - 1 Type names settles within the bound and is flagged for its reflection", deepest.Length == 0 ? "no problem flagged" : deepest);
        var overDeep = EscapeDirectProblems(cliProgram, self + AliasChain(walkPasses));
        check(walkPasses > 0 && overDeep.Contains(AliasWalkUnsettled, StringComparison.Ordinal),
            "P1-67 fixed alias walk bound limit self-test: a chain of AliasWalkPasses Type names is named unsettled (fail closed, stated)", overDeep.Length == 0 ? "no problem flagged" : overDeep);
        check(System.Text.RegularExpressions.Regex.IsMatch(reflectionCode, @"\bAliasWalk\s*\([\s\S]*,\s*AliasWalkPasses\s*\)\s*;") && !System.Text.RegularExpressions.Regex.IsMatch(reflectionCode, @"\bvar\s+bound\b"),
            "P1-67 static: ReflectionNearSummary bounds its alias walk with AliasWalkPasses (no distinct-word bound)", reflectionCode.Length == 0 ? "member not found" : "no AliasWalkPasses bound, or the distinct-word bound is back");
        // The breadth of StaleAliasReworded and the file-wide reading of TypeUsingAlias are stated beside their regexes;
        // the breadth is planted: a pass described with that wording over ReflectionToken reds even in another sense.
        var rewordedNote = CommentOver(self, "static readonly System.Text.RegularExpressions.Regex StaleAliasReworded");
        check(rewordedNote.Contains("stated breadth", StringComparison.Ordinal) && rewordedNote.Contains("fails closed", StringComparison.Ordinal),
            "P1-67 stated: the comment over StaleAliasReworded states its breadth (any such phrase fails closed)", rewordedNote.Length == 0 ? "no comment" : rewordedNote);
        var usingNote = CommentOver(self, "static readonly System.Text.RegularExpressions.Regex TypeUsingAlias");
        check(usingNote.Contains("namespace scope is ignored", StringComparison.Ordinal) && usingNote.Contains("file-wide", StringComparison.Ordinal),
            "P1-67 stated: the comment over TypeUsingAlias states the file-wide reading (namespace scope ignored)", usingNote.Length == 0 ? "no comment" : usingNote);
        foreach (var otherSense in new[] { "each pass follows one " + "hop of the chain", "the walk reads a single " + "step at a time" })
        {
            var plantedSense = lf.Replace("\n    " + ReflectionCommentAnchor, "\n    // " + otherSense + "\n    " + ReflectionCommentAnchor, StringComparison.Ordinal);
            check(plantedSense != lf && StaleAliasWordingProblems(plantedSense).Length > 0,
                "P1-67 stale wording breadth self-test: '" + otherSense + "' planted over ReflectionNearSummary is flagged (fail closed)", "no problem flagged");
        }

        // ---- P1-70: reflection alias follow-ups ----
        // The file header lists P1-64 and P1-70.
        var p170Header = self.Length == 0 ? "not read" : HeaderLineProblems(self, "P1-64", "P1-70");
        check(p170Header.Length == 0, "P1-70 stated pins: the file header has the P1-64 and P1-70 lines", p170Header);
        // The numbers of the comment over AliasWalkPasses are the declared constant's (AliasBoundCommentProblems): the live
        // comment passes, and a planted copy declaring one pass more under the old comment reds.
        var boundComment = AliasBoundCommentProblems(lf);
        check(boundComment.Length == 0, "P1-70 stated: the comment over AliasWalkPasses states the declared bound",
            boundComment);
        var boundDeclaration = "const int AliasWalkPasses = " + N(walkPasses) + ";";
        var plantedBound = lf.Replace(boundDeclaration, "const int AliasWalkPasses = " + N(walkPasses + 1) + ";",
            StringComparison.Ordinal);
        check(plantedBound != lf && AliasBoundCommentProblems(plantedBound).Length > 0,
            "P1-70 bound comment mutation self-test: AliasWalkPasses one more under the old comment is flagged",
            "no problem flagged");
        // The P1-67 bound check reads AliasWalkPasses once: from the source (DeclaredAliasWalkPasses), not the constant too.
        var walkRead = SingleBoundReadProblems(lf);
        check(walkRead.Length == 0,
            "P1-70 static: the P1-67 bound check reads AliasWalkPasses once, from the source (DeclaredAliasWalkPasses)",
            walkRead);
        // A using alias with a generic or tuple target is no directive (TypeUsingAlias reads a dotted name only): stated
        // limit kept, planted; a field typed by it is not followed.
        var usingLimit = CommentOver(self, "static readonly System.Text.RegularExpressions.Regex TypeUsingAlias");
        check(usingLimit.Contains("generic or tuple target", StringComparison.Ordinal),
            "P1-70 stated: the comment over TypeUsingAlias states the generic or tuple target limit",
            usingLimit.Length == 0 ? "no comment" : usingLimit);
        foreach (var directive in new[] { "using L = System.Collections.Generic.List<System.Type>;",
            "using P = (System.Type, int);",
            "global using L = global::System.Collections.Generic.List<global::System.Type>;" })
        {
            var read = TypeUsingAliases(CodeMask("\nusing RT = System.Type;\n" + directive + "\n"));
            check(!TypeUsingAlias.IsMatch(CodeMask(directive)) && read.SequenceEqual(new[] { "RT" }),
                "P1-70 using alias limit self-test: '" + directive + "' is no directive (only RT read beside it)",
                string.Join(", ", read));
        }
        foreach (var (label, extra) in new[]
        {
            ("limit, generic target: a field typed L (using L = System.Collections.Generic.List<System.Type>;) not followed",
                "\nusing L = System.Collections.Generic.List<System.Type>;\nstatic class G { static readonly L T = "
                + "[typeof(CliInputsSummary)]; static object? M() => T[0].GetMethod(\"Escape\"); }\n"),
            ("limit, tuple target: a field typed P (using P = (System.Type, int);) is not followed",
                "\nusing P = (System.Type, int);\nstatic class G { static readonly P T = (typeof(CliInputsSummary), 0); "
                + "static object? M() => T.Item1.GetMethod(\"Escape\"); }\n"),
        })
        {
            var unrelated = EscapeDirectProblems(cliProgram, self + extra);
            check(unrelated.Length == 0, "P1-70 reflection alias self-test: " + label, unrelated);
        }

        // ---- P1-73: reflection alias follow-ups ----
        // The file header lists P1-73.
        var p173Header = self.Length == 0 ? "not read" : HeaderLineProblems(self, "P1-73");
        check(p173Header.Length == 0, "P1-73 stated pins: the file header has the P1-73 line", p173Header);
        // The P1-70 generic and tuple field plants are not vacuous: the same plants with their directive's target made
        // System.Type, and the plain control (using RT = System.Type; with T.GetMethod), are followed and flagged.
        foreach (var (label, extra) in new[]
        {
            ("control, a field typed RT (using RT = System.Type;) read by T.GetMethod",
                "\nusing RT = System.Type;\nstatic class G { static readonly RT T = typeof(CliInputsSummary); "
                + "static object? M() => T.GetMethod(\"Escape\"); }\n"),
            ("control, the generic plant's field with its target made System.Type (using L = System.Type;)",
                "\nusing L = System.Type;\nstatic class G { static readonly L T = "
                + "[typeof(CliInputsSummary)]; static object? M() => T[0].GetMethod(\"Escape\"); }\n"),
            ("control, the tuple plant's field with its target made System.Type (using P = System.Type;)",
                "\nusing P = System.Type;\nstatic class G { static readonly P T = (typeof(CliInputsSummary), 0); "
                + "static object? M() => T.Item1.GetMethod(\"Escape\"); }\n"),
        })
            check(EscapeDirectProblems(cliProgram, self + extra).Length > 0,
                "P1-73 reflection alias followed self-test: " + label + " is flagged", "no problem flagged");
        // The P1-67 bound check reads AliasWalkPasses once (SingleBoundReadProblems): the live read passes, and a
        // planted copy restoring the old passesDeclared.Success ? AliasWalkPasses : 0 read is flagged.
        const string SingleBoundRead = "var walkPasses = DeclaredAliasWalkPasses(lf);";
        var singleRead = SingleBoundReadProblems(lf);
        check(singleRead.Length == 0, "P1-73 static: SingleBoundReadProblems passes the live P1-67 bound read",
            singleRead);
        var readAt = lf.IndexOf(SingleBoundRead, StringComparison.Ordinal);
        var plantedRead = readAt < 0 ? lf : lf[..readAt]
            + @"var passesDeclared = System.Text.RegularExpressions.Regex.Match("
            + @"StripCode(lf), @""\bconst\s+int\s+AliasWalkPasses\s*=\s*(\d+)\s*;"");"
            + "\n        var walkPasses = passesDeclared.Success ? AliasWalkPasses : 0;"
            + lf[(readAt + SingleBoundRead.Length)..];
        check(plantedRead != lf && SingleBoundReadProblems(plantedRead).Length > 0,
            "P1-73 single bound read mutation self-test: the old passesDeclared.Success read restored is flagged",
            "no problem flagged");
        // The P1-67 bound check compares the source-read value with itself; the comment over it says so, and that the
        // constant's use is pinned by the separate static check.
        var selfCompare = CommentOver(self, SingleBoundRead);
        check(selfCompare.Contains("compares the source-read value with itself", StringComparison.Ordinal)
                && selfCompare.Contains("pinned by the separate static check", StringComparison.Ordinal),
            "P1-73 stated: the comment over the P1-67 bound check states its self-compare and the static pin",
            selfCompare.Length == 0 ? "no comment" : selfCompare);
        // AliasBoundCommentProblems reads each number in its phrase only: ThreeHopAliases' names and passes are counted
        // from that constant and the n + 1 is a phrase too, so a stray '1' or a miscounted ThreeHopAliases phrase reds.
        var hopNames = ThreeHopNames(lf);
        var hopPhrase = "(ThreeHopAliases) has " + N(hopNames) + " names (" + N(hopNames + 1) + " passes)";
        check(hopNames == 4 && lf.Contains(hopPhrase, StringComparison.Ordinal),
            "P1-73 stated: the comment over AliasWalkPasses counts ThreeHopAliases' names and passes from the constant",
            N(hopNames) + " names counted");
        var strayOne = lf.Replace("\n    const int AliasWalkPasses",
            "\n    // a lone Type name is a chain of 1.\n    const int AliasWalkPasses", StringComparison.Ordinal);
        var miscounted = lf.Replace(hopPhrase, "(ThreeHopAliases) has " + N(hopNames + 1)
            + " names (" + N(hopNames + 2) + " passes)", StringComparison.Ordinal);
        foreach (var (commentLabel, plantedComment) in new[]
        {
            ("a stray '1' planted over AliasWalkPasses", strayOne),
            ("ThreeHopAliases miscounted by one", miscounted),
        })
            check(plantedComment != lf && AliasBoundCommentProblems(plantedComment).Length > 0,
                "P1-73 bound comment mutation self-test: " + commentLabel + " is flagged", "no problem flagged");
        // The header's P1-67 entry states the declared bound (HeaderBoundProblems): the live header passes, and the
        // P1-70 plant (one pass more under the old comments) is flagged there too.
        var headerBound = HeaderBoundProblems(lf);
        check(headerBound.Length == 0, "P1-73 stated: the header's P1-67 entry states the declared AliasWalkPasses",
            headerBound);
        check(plantedBound != lf && HeaderBoundProblems(plantedBound).Length > 0,
            "P1-73 header bound mutation self-test: AliasWalkPasses one more under the old header is flagged",
            "no problem flagged");
        // Control: the bound rewritten consistently (one more in the declaration, the comment over it and the header)
        // passes both pins.
        var nextPasses = walkPasses + 1;
        var rewritten = lf;
        var unreplaced = new List<string>();
        foreach (var (boundFrom, boundTo) in new[]
        {
            ("const int AliasWalkPasses = " + N(walkPasses) + ";",
                "const int AliasWalkPasses = " + N(nextPasses) + ";"),
            ("Why " + N(walkPasses) + ":", "Why " + N(nextPasses) + ":"),
            (N(walkPasses) + " leaves room for a chain of " + N(walkPasses - 1),
                N(nextPasses) + " leaves room for a chain of " + N(nextPasses - 1)),
            ("A chain of " + N(walkPasses) + " or", "A chain of " + N(nextPasses) + " or"),
            ("exactly " + N(walkPasses) + " passes", "exactly " + N(nextPasses) + " passes"),
            ("AliasWalkPasses (" + N(walkPasses) + "; a chain of " + N(walkPasses - 1) + " Type names settles, "
                + N(walkPasses) + " are", "AliasWalkPasses (" + N(nextPasses) + "; a chain of " + N(nextPasses - 1)
                + " Type names settles, " + N(nextPasses) + " are"),
        })
        {
            if (rewritten.IndexOf(boundFrom, StringComparison.Ordinal) < 0
                || rewritten.IndexOf(boundFrom, StringComparison.Ordinal)
                    != rewritten.LastIndexOf(boundFrom, StringComparison.Ordinal))
                unreplaced.Add("'" + boundFrom + "' not found once");
            rewritten = rewritten.Replace(boundFrom, boundTo, StringComparison.Ordinal);
        }
        var rewrittenProblems = string.Join("; ", unreplaced.Append(AliasBoundCommentProblems(rewritten))
            .Append(HeaderBoundProblems(rewritten)).Where(problem => problem.Length > 0));
        check(DeclaredAliasWalkPasses(rewritten) == nextPasses && rewrittenProblems.Length == 0,
            "P1-73 bound comment self-test: the bound rewritten consistently to one more everywhere is not flagged",
            rewrittenProblems);

        // ---- P1-76: reflection alias follow-ups ----
        // The file header lists P1-76, after its P1-73 and P1-75 lines and before oracle 3.
        // P1-79: the order is read by P179HeaderOrder and includes P1-74, between P1-73 and P1-75 (planted below).
        // P1-82: P179HeaderOrder is declared once, at class level (with the alias helpers).
        var p176Ids = new[] { "P1-73", "P1-74", "P1-75", "P1-76", "3. A stalled" };
        var p176Order = self.Length == 0 ? "not read" : string.Join("; ", new[]
            {
                HeaderLineProblems(self, "P1-76"), P179HeaderOrder(self, p176Ids),
            }.Where(problem => problem.Length > 0));
        check(p176Order.Length == 0,
            "P1-76 stated pins: the file header has the P1-76 line, after P1-73, P1-74 and P1-75", p176Order);
        // The P1-73 plants are each flagged with their expected problem text, so a plant flagged for an unrelated
        // reason fails: the single-read plant names the restored read, the stray '1' is the one stray number, and the
        // miscounted ThreeHopAliases phrase is missing with its two numbers stray.
        static string P176Expected(string actual, string expected) =>
            actual == expected ? "" : "flagged '" + actual + "', expected '" + expected + "'";
        var p176Plants = new[]
        {
            ("the single bound read plant", SingleBoundReadProblems(plantedRead),
                "var walkPasses = passesDeclared.Success ? AliasWalkPasses : 0;"),
            ("the stray '1' plant", AliasBoundCommentProblems(strayOne), "stray number 1"),
            ("the ThreeHopAliases miscount plant", AliasBoundCommentProblems(miscounted),
                "no '" + hopPhrase + "'; stray number " + N(hopNames + 1) + "; stray number " + N(hopNames + 2)),
        };
        foreach (var (plantLabel, plantProblems, plantExpected) in p176Plants)
        {
            var mismatch = P176Expected(plantProblems, plantExpected);
            check(mismatch.Length == 0, "P1-76 expected text self-test: " + plantLabel + " is flagged for its reason",
                mismatch);
        }
        // Controls flagged for an unrelated reason fail the expected-text checks: the bound read renamed away
        // ('no var walkPasses') and AliasWalkPasses one more under the old comment (its phrases missing).
        var renamedRead = readAt < 0 ? lf : lf[..readAt] + "var walkPassesRenamed = DeclaredAliasWalkPasses(lf);"
            + lf[(readAt + SingleBoundRead.Length)..];
        var unrelatedRead = SingleBoundReadProblems(renamedRead);
        var unrelatedComment = AliasBoundCommentProblems(plantedBound);
        check(renamedRead != lf && unrelatedRead.Length > 0 && unrelatedComment.Length > 0
                && P176Expected(unrelatedRead, p176Plants[0].Item3).Length > 0
                && P176Expected(unrelatedComment, p176Plants[1].Item3).Length > 0
                && P176Expected(unrelatedComment, p176Plants[2].Item3).Length > 0,
            "P1-76 expected text self-test: plants flagged for an unrelated reason fail the expected-text checks",
            unrelatedRead + " | " + unrelatedComment);
        // HeaderBoundProblems' continuation reading is stated: a line continues the P1-67 entry while it starts with
        // '//' plus six spaces. Planted: the entry's 'named unsettled' line with five spaces ends the entry (flagged
        // with the missing phrase); with seven it is still read (control).
        var continuationNote = CommentOver(self, "static string HeaderBoundProblems(string source)");
        check(continuationNote.Contains("'//' plus six spaces", StringComparison.Ordinal)
                && continuationNote.Contains("'//' plus five spaces, ends the entry", StringComparison.Ordinal),
            "P1-76 stated: the comment over HeaderBoundProblems states its '//' plus six spaces continuation reading",
            continuationNote.Length == 0 ? "no comment" : continuationNote);
        var tailLine = "\n//" + new string(' ', 6) + "named unsettled, fail closed);";
        var boundPhrase = "AliasWalkPasses (" + N(walkPasses) + "; a chain of " + N(walkPasses - 1)
            + " Type names settles, " + N(walkPasses) + " are named unsettled";
        var fiveSpaces = lf.Replace(tailLine, "\n//" + new string(' ', 5) + tailLine[9..], StringComparison.Ordinal);
        var sevenSpaces = lf.Replace(tailLine, "\n//" + new string(' ', 7) + tailLine[9..], StringComparison.Ordinal);
        var fiveProblems = P176Expected(HeaderBoundProblems(fiveSpaces),
            "the header's P1-67 entry does not state '" + boundPhrase + "'");
        check(CountOf(lf, tailLine) == 1 && fiveSpaces != lf && fiveProblems.Length == 0,
            "P1-76 header continuation planted self-test: the P1-67 tail line with '//' plus five spaces ends it",
            CountOf(lf, tailLine) != 1 ? N(CountOf(lf, tailLine)) + " tail lines" : fiveProblems);
        var sevenProblems = HeaderBoundProblems(sevenSpaces);
        check(sevenSpaces != lf && sevenProblems.Length == 0,
            "P1-76 header continuation self-test: the P1-67 tail line with '//' plus seven spaces is still read",
            sevenProblems);
        // ThreeHopNames reads ThreeHopAliases' names from the source text: the live source reads as the running
        // constant does, and a fifth name planted into the declaration is seen (the comment's count then reds).
        var runningNames = ThreeHopTypeName.Matches(ThreeHopAliases).Count;
        check(hopNames == runningNames,
            "P1-76 stated: ThreeHopNames reads the source declaration as the running ThreeHopAliases counts it",
            N(hopNames) + " read, " + N(runningNames) + " running");
        var lastHop = "static readonly Type W" + " = V;";
        var fifthName = lf.Replace(lastHop, lastHop + " static readonly Type X = W;", StringComparison.Ordinal);
        var fifthProblems = P176Expected(AliasBoundCommentProblems(fifthName), "no '(ThreeHopAliases) has "
            + N(hopNames + 1) + " names (" + N(hopNames + 2) + " passes)'; stray number " + N(hopNames)
            + "; stray number " + N(hopNames + 1));
        check(CountOf(lf, lastHop) == 1 && ThreeHopNames(fifthName) == hopNames + 1 && fifthProblems.Length == 0,
            "P1-76 ThreeHopAliases source planted self-test: a fifth name in the declaration is counted and reds",
            CountOf(lf, lastHop) != 1 ? N(CountOf(lf, lastHop)) + " anchors"
                : N(ThreeHopNames(fifthName)) + " names read; " + fifthProblems);

        // ---- P1-79: reflection alias follow-ups ----
        // The file header lists P1-79, after its P1-76 and P1-78 lines and before oracle 3.
        var p179Order = self.Length == 0 ? "not read" : string.Join("; ", new[]
            {
                HeaderLineProblems(self, "P1-79"), P179HeaderOrder(self, "P1-76", "P1-78", "P1-79", "3. A stalled"),
            }.Where(problem => problem.Length > 0));
        check(p179Order.Length == 0, "P1-79 stated pins: the file header has the P1-79 line, after P1-76 and P1-78",
            p179Order);
        // The P1-76 order check reads P1-74: a copy moving the P1-74 entry (its line and the '//      ' lines under
        // it) after the P1-75 entry is flagged there, for the P1-75 line only (pinned text).
        // P1-85: moved by the class-level P175MoveEntry (P179MoveEntry folded in).
        var p179Moved = P175MoveEntry(self, "P1-74", "P1-75");
        var p179MovedProblems = P176Expected(P179HeaderOrder(p179Moved, p176Ids),
            "header line 3 of P1-73, P1-74, P1-75, P1-76, 3. A stalled is not after line 2");
        check(p179Moved != lf && p179MovedProblems.Length == 0,
            "P1-79 header planted self-test: the P1-74 entry moved after the P1-75 entry fails the P1-76 order check",
            p179Moved == lf ? "copy not planted" : p179MovedProblems);
        // The P1-73 and P1-76 lines are at most 120 columns (P179WidthProblems): their header entries (the
        // '//   <id>: ' line and the '//      ' lines under it), the alias helpers (since P1-82 from the P1-70 note
        // over DeclaredAliasWalkPasses to the next blank line) and their parts here (from the '// ---- ' line to the
        // next blank line), P1-79's too. Planted: a 121-column line in each kind is flagged with its line; a
        // 120-column one, and a 121-column one right over the P1-73 part's '// ---- ' line, are not (controls).
        // P1-82: the alias helpers start at the P1-70 note over DeclaredAliasWalkPasses, and the ThreeHopAliases
        // declaration (its const line through the line ending in ';') is read too (planted in the P1-82 part).
        // P1-85: every '// ---- <id>: ' marker of an id is read (P1-82 has two parts), the P1-82 and P1-85 entries
        // and parts too, and the AliasCycle and UnrelatedCycle declarations as the ThreeHopAliases one (planted).
        // P1-86: the header entries are read by the class-level HeaderEntryWidth (the one header-entry width reader,
        // P183HeaderWidth's too), named first; an entry not found reads 'no '//   <id>: ' header line'.
        static string P179WidthProblems(string text)
        {
            var rows = text.ReplaceLineEndings("\n").Split('\n');
            int Blank(int at)
            {
                var end = at;
                while (at >= 0 && end < rows.Length && rows[end].Length > 0) end++;
                return end;
            }
            var ids = new[] { "P1-73", "P1-76", "P1-79", "P1-82", "P1-85" };
            var parts = new List<(string Part, int First, int End)>();
            foreach (var id in ids)
            {
                var markers = Enumerable.Range(0, rows.Length).Where(k => rows[k].TrimStart()
                    .StartsWith("// ---- " + id + ": ", StringComparison.Ordinal)).DefaultIfEmpty(-1);
                foreach (var marker in markers) parts.Add(("the " + id + " part", marker, Blank(marker)));
            }
            var helper = Array.FindIndex(rows, row => row.TrimStart()
                .StartsWith("// P1-70: the AliasWalkPasses literal as source", StringComparison.Ordinal));
            parts.Add(("the alias helpers", helper, Blank(helper)));
            foreach (var name in new[] { "ThreeHopAliases", "AliasCycle", "UnrelatedCycle" })
            {
                var hops = Array.FindIndex(rows, row => row.TrimStart()
                    .StartsWith("const string " + name + " = ", StringComparison.Ordinal));
                var hopsEnd = hops + 1;
                while (hops >= 0 && hopsEnd <= rows.Length && !rows[hopsEnd - 1].TrimEnd().EndsWith(';')) hopsEnd++;
                parts.Add(("the " + name + " declaration", hops, Math.Min(hopsEnd, rows.Length)));
            }
            return string.Join("; ", parts.Select(part => part.First < 0 ? part.Part + " not found"
                    : string.Join("; ", Enumerable.Range(part.First, part.End - part.First)
                        .Where(k => rows[k].Length > 120)
                        .Select(k => part.Part + " line " + N(k + 1) + " (" + N(rows[k].Length) + " columns)")))
                .Prepend(HeaderEntryWidth(text, ids)).Where(problem => problem.Length > 0));
        }
        var p179Width = self.Length == 0 ? "not read" : P179WidthProblems(self);
        check(p179Width.Length == 0, "P1-79 stated pins: the P1-73, P1-76 and P1-79 lines are at most 120 columns",
            p179Width);
        static string P179Insert(string text, string anchor, int offset, string line)
        {
            var rows = text.ReplaceLineEndings("\n").Split('\n').ToList();
            var at = rows.FindIndex(row => row.TrimStart().StartsWith(anchor, StringComparison.Ordinal));
            if (at >= 0) rows.Insert(at + offset, line);
            return string.Join("\n", rows);
        }
        var p179Rows = lf.Split('\n');
        foreach (var (p179Label, p179Anchor, p179Offset, p179Line, p179Part) in new[]
        {
            ("a 121-column line in the P1-73 header entry", "//   P1-73: ", 1, "//      " + new string('x', 113),
                "the P1-73 header entry"),
            ("a 121-column line in the alias helpers", "// P1-73: each number is read in its phrase", 1,
                "    //" + new string('x', 115), "the alias helpers"),
            ("a 121-column line in the P1-76 part", "// ---- P1-76: ", 1, "        //" + new string('x', 111),
                "the P1-76 part"),
            ("a 120-column line in the P1-76 part (control)", "// ---- P1-76: ", 1,
                "        //" + new string('x', 110), ""),
            ("a 121-column line right over the P1-73 part's '// ---- ' line (control)", "// ---- P1-73: ", 0,
                "        //" + new string('x', 111), ""),
        })
        {
            var p179At = Array.FindIndex(p179Rows,
                row => row.TrimStart().StartsWith(p179Anchor, StringComparison.Ordinal));
            var p179Planted = P179Insert(lf, p179Anchor, p179Offset, p179Line);
            var p179Expected = p179Part.Length == 0 ? "" : p179Part + " line " + N(p179At + 2) + " (121 columns)";
            var p179Mismatch = P176Expected(P179WidthProblems(p179Planted), p179Expected);
            check(p179At >= 0 && p179Mismatch.Length == 0, "P1-79 width planted self-test: " + p179Label
                + (p179Part.Length == 0 ? " is not flagged" : " is flagged"), p179At < 0 ? "no anchor" : p179Mismatch);
        }
        // P1-86: a 121-column line planted in the P1-79 entry is flagged by P179WidthProblems with HeaderEntryWidth's
        // own text for that entry (the shared reader; the P1-80 entry plant for P183HeaderWidth sits in P1-86's part).
        var p186Planted = P179Insert(lf, "//   P1-79: ", 1, "//      " + new string('x', 113));
        var p186Entry = HeaderEntryWidth(p186Planted, "P1-79");
        var p186Problems = P179WidthProblems(p186Planted);
        check(p186Entry.EndsWith(" (121 columns)", StringComparison.Ordinal) && p186Problems == p186Entry,
            "P1-86 width planted self-test: a 121-column line in the P1-79 entry is flagged by P179WidthProblems"
            + " through HeaderEntryWidth", "HeaderEntryWidth '" + p186Entry + "'; P179WidthProblems '" + p186Problems
            + "'");
        // P1-82: ThreeHopNames reads a declaration wrapped as "..." + "..." (this P1-79 plant is now a control): a copy
        // with the ThreeHopAliases literal split after its V name, joined by '+' on the next line, reads the same names
        // and the comment over AliasWalkPasses is not flagged.
        var p179Split = "static readonly Type V" + " = U;";
        var p179Wrapped = CountOf(lf, p179Split) != 1 ? lf
            : lf.Replace(p179Split, p179Split + "\"\n        + \"", StringComparison.Ordinal);
        var p179WrappedProblems = AliasBoundCommentProblems(p179Wrapped);
        check(p179Wrapped != lf && ThreeHopNames(p179Wrapped) == hopNames && p179WrappedProblems.Length == 0,
            "P1-79 ThreeHopAliases wrapped self-test (P1-82 control): a declaration over two lines reads its names",
            p179Wrapped == lf ? "copy not planted"
                : N(ThreeHopNames(p179Wrapped)) + " names read; " + p179WrappedProblems);

        // ---- P1-82: width and ThreeHopNames follow-ups ----
        // P179WidthProblems reads the alias helpers from the P1-70 note over DeclaredAliasWalkPasses (its P1-70 lines
        // wrapped) and the ThreeHopAliases declaration (its const line through the line ending in ';'): a 121-column
        // line planted under the P1-70 note, or in the declaration, is flagged with its line. A region read to the
        // next blank line ends there (stated): a 121-column helper planted after a blank line is not read (control).
        foreach (var (p182Label, p182Anchor, p182Line, p182Part) in new[]
        {
            ("a 121-column line under the P1-70 note", "// P1-70: the AliasWalkPasses literal as source",
                "    //" + new string('x', 115), "the alias helpers"),
            ("a 121-column line in the ThreeHopAliases declaration", "const string ThreeHopAliases = ",
                "        //" + new string('x', 111), "the ThreeHopAliases declaration"),
        })
        {
            var p182At = Array.FindIndex(p179Rows,
                row => row.TrimStart().StartsWith(p182Anchor, StringComparison.Ordinal));
            var p182Mismatch = P176Expected(P179WidthProblems(P179Insert(lf, p182Anchor, 1, p182Line)),
                p182Part + " line " + N(p182At + 2) + " (121 columns)");
            check(p182At >= 0 && p182Mismatch.Length == 0, "P1-82 width planted self-test: " + p182Label
                + " is flagged", p182At < 0 ? "no anchor" : p182Mismatch);
        }
        var p182Note = "// P1-73: each number is read in its phrase";
        var p182AfterBlank = P179Insert(P179Insert(lf, p182Note, 0, ""), p182Note, 0, "    //" + new string('x', 115));
        var p182AfterBlankProblems = P179WidthProblems(p182AfterBlank);
        check(p182AfterBlank != lf && p182AfterBlankProblems.Length == 0,
            "P1-82 width self-test: a 121-column helper after a blank line is not read (stated region end, control)",
            p182AfterBlankProblems);
        // ThreeHopNames reads regular literals joined by '+' only (fail closed): a copy joining the declaration's
        // literals through a name reads 0 names, so the comment over AliasWalkPasses is flagged (pinned text).
        var p182Joined = CountOf(lf, p179Split) != 1 ? lf
            : lf.Replace(p179Split, p179Split + "\" + Tail\n        + \"", StringComparison.Ordinal);
        var p182JoinedProblems = P176Expected(AliasBoundCommentProblems(p182Joined), "no '(ThreeHopAliases) has 0"
            + " names (1 passes)'; stray number " + N(hopNames) + "; stray number " + N(hopNames + 1));
        check(p182Joined != lf && ThreeHopNames(p182Joined) == 0 && p182JoinedProblems.Length == 0,
            "P1-82 ThreeHopAliases joined planted self-test: literals joined through a name read 0 names and red",
            p182Joined == lf ? "copy not planted"
                : N(ThreeHopNames(p182Joined)) + " names read; " + p182JoinedProblems);

        // ---- P1-85: width follow-ups ----
        // P179WidthProblems reads every '// ---- <id>: ' marker of each id (P1-82 has two parts), the P1-82 and P1-85
        // header entries and parts too, and the AliasCycle and UnrelatedCycle declarations (wrapped as "..." + "...",
        // layout only; each read from its const line through the line ending in ';'): a 121-column line planted in
        // the second P1-82 part, in this part, or in either declaration is flagged with its line.
        foreach (var (p185Label, p185Anchor, p185Line, p185Part) in new[]
        {
            ("a 121-column line in the second P1-82 part", "// ---- P1-82: width and ThreeHopNames",
                "        //" + new string('x', 111), "the P1-82 part"),
            ("a 121-column line in the P1-85 width part", "// ---- P1-85: width follow-ups",
                "        //" + new string('x', 111), "the P1-85 part"),
            ("a 121-column line in the AliasCycle declaration", "const string AliasCycle = ",
                "        //" + new string('x', 111), "the AliasCycle declaration"),
            ("a 121-column line in the UnrelatedCycle declaration", "const string UnrelatedCycle = ",
                "        //" + new string('x', 111), "the UnrelatedCycle declaration"),
        })
        {
            var p185At = Array.FindIndex(p179Rows,
                row => row.TrimStart().StartsWith(p185Anchor, StringComparison.Ordinal));
            var p185Mismatch = P176Expected(P179WidthProblems(P179Insert(lf, p185Anchor, 1, p185Line)),
                p185Part + " line " + N(p185At + 2) + " (121 columns)");
            check(p185At >= 0 && p185Mismatch.Length == 0, "P1-85 width planted self-test: " + p185Label
                + " is flagged", p185At < 0 ? "no anchor" : p185Mismatch);
        }

        const string CasesTail = "Windows cannot delete a directory that is a process's current directory\");\n            return;";
        const string ModesTail = "foreach (var c in cases) skip(\"deleted cwd path: \" + Label(c), \"Unix permission bits (chmod 000) only\");\n            return;";
        var casesSkip = CasesTail[..CasesTail.IndexOf('\n')];
        foreach (var (label, mutant) in new[]
        {
            ("RunCases' Windows block ending in a braceless foreach whose body is an if return", d.Replace(CasesTail, casesSkip + "\n            foreach (var (verb, _, _, _) in cases)\n                if (verb.Length > 0) return;", StringComparison.Ordinal)),
            ("RunCases' Windows block ending in an if return", d.Replace(CasesTail, casesSkip + "\n            if (cases.Count > 0) return;", StringComparison.Ordinal)),
            ("RunUnsearchable's Windows block ending in a braceless foreach return", d.Replace(ModesTail, "foreach (var c in cases)\n                return;", StringComparison.Ordinal)),
            ("RunUnsearchable's Windows block ending in an else return", d.Replace(ModesTail, ModesTail.Replace("return;", "if (cases.Count == 0) { } else return;", StringComparison.Ordinal), StringComparison.Ordinal)),
        })
            check(mutant != d && PerOsSummaryProblems(mutant, self).Length > 0, "P1-54 Windows skip mutation self-test: " + label + " is flagged", "no problem flagged");
        var plainReturn = d.Replace(CasesTail, casesSkip + "\n            if (cases.Count > 0) skip(\"p1-54\", \"control\");\n            return;", StringComparison.Ordinal);
        var plainProblems = PerOsSummaryProblems(plainReturn, self);
        check(plainReturn != d && plainProblems.Length == 0, "P1-54 Windows skip self-test: a return after a braceless if, unconditional, is not flagged", plainProblems);
        // P1-57: LastStatement reads the guard's last statement only, so an earlier conditional return inside the Windows
        // guard (it returns sooner, still before any console write or ::warning:: site) is fine and not flagged.
        foreach (var (label, early) in new[]
        {
            ("RunCases' Windows block with an if return before its final return", d.Replace(CasesTail, casesSkip + "\n            if (cases.Count == 0) return;\n            return;", StringComparison.Ordinal)),
            ("RunUnsearchable's Windows block with an if return before its skip loop and final return", d.Replace(ModesTail, "if (cases.Count == 0) return;\n            " + ModesTail, StringComparison.Ordinal)),
        })
        {
            var earlyProblems = PerOsSummaryProblems(early, self);
            check(early != d && earlyProblems.Length == 0, "P1-57 Windows skip self-test: " + label + " is not flagged", earlyProblems);
        }

        var reflowed = self
            .Replace("if (OperatingSystem.IsWindows() && RuntimeNotice" + "(framework, os) is { } notice) Console.WriteLine(notice);",
                "if (OperatingSystem.IsWindows()\n            && RuntimeNotice(framework, os) is { } notice)\n            Console.WriteLine(notice);", StringComparison.Ordinal)
            .Replace("var link = " + "LinkOutcome(linkCreated, resolvedThroughLink, OperatingSystem.IsWindows(), skipReason);",
                "var link = LinkOutcome(\n            linkCreated,\n            resolvedThroughLink,\n            OperatingSystem.IsWindows(),\n            skipReason);", StringComparison.Ordinal);
        var reflowedProblems = WindowsOnlyWriteProblems(reflowed);
        check(CountOf(reflowed, "\n            && RuntimeNotice(framework, os)") == 1 && CountOf(reflowed, "\n            resolvedThroughLink,\n") == 1 && reflowedProblems.Length == 0,
            "P1-54 Windows-only write self-test: the two writes reflowed over several lines are read whitespace-tolerant", reflowedProblems);

        var position = WindowsPositionProblem(self);
        check(position.Length == 0, "P1-54 static: the comment over WindowsSummaryWarning says it is DeadlineWarningLines + 1 and that its strength lies in WindowsSkipProblem", position);
        check(WindowsPositionProblem(self.Replace("is DeadlineWarningLines + 1 (", "is four (", StringComparison.Ordinal)).Length > 0,
            "P1-54 Windows position comment mutation self-test: the comment without DeadlineWarningLines + 1 is flagged", "no problem flagged");
    }

    // P1-54: "" when the comment lines right over WindowsSummaryWarning say it is DeadlineWarningLines + 1 and that its
    // strength lies in WindowsSkipProblem, and PerOsSummary computes the Windows position so.
    static string WindowsPositionProblem(string self)
    {
        // P1-65: read through the shared CommentOver (whole-line match), no walk of its own.
        var comment = CommentOver(self, "const int WindowsSummaryWarning = 4;", whole: true);
        var flat = string.Concat(StripCode(self.ReplaceLineEndings("\n")).Where(c => !char.IsWhiteSpace(c)));
        return (comment.Contains("is DeadlineWarningLines + 1 (", StringComparison.Ordinal) && comment.Contains("strength", StringComparison.Ordinal) && comment.Contains("WindowsSkipProblem", StringComparison.Ordinal)
                ? "" : "the comment over WindowsSummaryWarning does not say it is DeadlineWarningLines + 1 and that its strength lies in WindowsSkipProblem; ")
            + (CountOf(flat, "return(DeadlineWarningLines+1,") == 1 ? "" : "PerOsSummary does not compute the Windows position as DeadlineWarningLines + 1");
    }

    // P1-52: the console writes of this file (WarningBudgetProblems' known list) and the Windows-only ones among them.
    static readonly string[] DeadlineWrites = { "Console.WriteLine(notice);", "Console.WriteLine(skipWarning);", "Console.WriteLine(FailSummary(names));" };
    static readonly string[] WindowsOnlyWrites = { "Console.WriteLine(notice);", "Console.WriteLine(skipWarning);" };
    // P1-54: WindowsSummaryWarning is DeadlineWarningLines + 1 (this file's three writes, then the step summary; no probe
    // warning on Windows), so the 4 itself is only arithmetic: its strength lies in WindowsSkipProblem, which proves that
    // RunCases and RunUnsearchable return unconditionally before any console write or ::warning:: site, and in
    // WarningBudgetProblems/WriteListProblem, which tie DeadlineWarningLines to the writes of this file.
    const int WindowsSummaryWarning = 4;
    const int UnixSummaryWarning = 19;

    // P1-52: "" when the known write list has DeadlineWarningLines entries.
    static string WriteListProblem(string[] writes, int lines) =>
        writes.Length == lines ? "" : N(writes.Length) + " known console writes (DeadlineWrites), not DeadlineWarningLines (" + N(lines) + ")";

    // P1-52: the failing-run position of the step summary on each OS. Windows: RunCases and RunUnsearchable return before
    // their probe warning (WindowsSkipProblem), so the step summary follows this file's DeadlineWarningLines. Linux and
    // macOS: the WindowsOnlyWrites are not written here (WindowsOnlyWriteProblems), every P10-30 verb and P10-32 mode
    // may print its probe (ProbeWarnings), then the summary.
    static (int Windows, int Unix, string Problems) PerOsSummary(string deleted, string self)
    {
        var (verbs, modes, probes) = ProbeWarnings(deleted);
        var text = DeadlineSourceScan.CommentsBlanked(deleted.ReplaceLineEndings("\n"));
        var problems = new[]
        {
            probes, WindowsSkipProblem(text, "RunCases"), WindowsSkipProblem(text, "RunUnsearchable"), WindowsOnlyWriteProblems(self),
            WindowsOnlyWrites.All(write => Array.IndexOf(DeadlineWrites, write) >= 0) ? "" : "a Windows-only write is not in DeadlineWrites",
        }.Where(problem => problem.Length > 0);
        return (DeadlineWarningLines + 1, DeadlineWarningLines - WindowsOnlyWrites.Length + verbs + modes + 1, string.Join("; ", problems));
    }

    static string PerOsSummaryProblems(string deleted, string self)
    {
        var (windows, unix, problems) = PerOsSummary(deleted, self);
        if (problems.Length > 0) return problems;
        return (windows == WindowsSummaryWarning ? "" : "the Windows step summary can be warning " + N(windows) + ", not the pinned " + N(WindowsSummaryWarning) + "; ")
            + (unix == UnixSummaryWarning ? "" : "the Linux/macOS step summary can be warning " + N(unix) + ", not the pinned " + N(UnixSummaryWarning));
    }

    // P1-52: "" when name's body (text: DeletedCwdPathTests.cs, comments blanked) opens, as a statement of its own body
    // and before any console write, an if (OperatingSystem.IsWindows()) { .. return; } block, and its one ::warning::
    // site comes after that block. P1-54: the block's last statement (DeadlineSourceScan.LastStatement) is a plain
    // return, so a conditional one (a braceless foreach or if around it, an else return, a return in a nested block) is
    // flagged; an earlier statement may be anything but a console write.
    static string WindowsSkipProblem(string text, string name)
    {
        var body = DeadlineSourceScan.MemberBody(text, "static void " + name + "(", raw: true);
        if (body is null) return "no " + name + " block";
        var mask = CodeMask(body);
        var open = mask.IndexOf('{', StringComparison.Ordinal);
        var guard = System.Text.RegularExpressions.Regex.Match(mask, @"\bif\s*\(\s*OperatingSystem\s*\.\s*IsWindows\s*\(\s*\)\s*\)\s*\{");
        if (open < 0 || !guard.Success) return name + " has no if (OperatingSystem.IsWindows()) { block";
        var depth = 0;
        for (var k = open; k < guard.Index; k++) depth += mask[k] == '{' ? 1 : mask[k] == '}' ? -1 : 0;
        if (depth != 1) return name + "'s Windows block is not a statement of its own body";
        var blockOpen = guard.Index + guard.Length - 1;
        var close = -1;
        var level = 0;
        for (var k = blockOpen; k < mask.Length && close < 0; k++)
        {
            if (mask[k] == '{') level++;
            else if (mask[k] == '}' && --level == 0) close = k;
        }
        if (close < 0) return name + "'s Windows block is not closed";
        var last = DeadlineSourceScan.LastStatement(mask, blockOpen, close);
        if (last != "return") return name + "'s Windows block does not end with an unconditional return; (its last statement: " + last + ")";
        if (System.Text.RegularExpressions.Regex.IsMatch(mask[open..close], @"\bConsole\s*\.")) return name + " writes to the console before or in its Windows return";
        var sites = new List<int>();
        for (var at = body.IndexOf("::warning::", StringComparison.Ordinal); at >= 0; at = body.IndexOf("::warning::", at + 1, StringComparison.Ordinal)) sites.Add(at);
        return sites.Count == 1 && sites[0] > close ? "" : name + " has " + N(sites.Count) + " ::warning:: sites, not one after its Windows return";
    }

    // P1-52: "" when the WindowsOnlyWrites are written on Windows only: the runtime warning under OperatingSystem.IsWindows()
    // and the link-skip warning only from a LinkOutcome given OperatingSystem.IsWindows(), which warns only when windows.
    // P1-54: read whitespace-tolerant (StripCode output with all whitespace removed; self-test: both writes reflowed over
    // several lines pass) but otherwise exact text: a renamed variable (notice, skipWarning, link), reordered arguments or
    // another condition shape is flagged, so an edit of those two lines (P1-53 or later) updates these texts with it.
    static string WindowsOnlyWriteProblems(string self)
    {
        var code = StripCode(self.ReplaceLineEndings("\n"));
        var flat = string.Concat(code.Where(c => !char.IsWhiteSpace(c)));
        var problems = new List<string>();
        if (CountOf(flat, "if(OperatingSystem.IsWindows()&&RuntimeNotice(framework,os)is{}notice)Console.WriteLine(notice);") != 1)
            problems.Add("the runtime warning is not written under OperatingSystem.IsWindows() once");
        if (CountOf(flat, "varlink=LinkOutcome(linkCreated,resolvedThroughLink,OperatingSystem.IsWindows(),skipReason);if(link.Warningis{}skipWarning)Console.WriteLine(skipWarning);") != 1)
            problems.Add("the link-skip warning is not written once from a LinkOutcome given OperatingSystem.IsWindows()");
        var outcome = MemberBody(code, LinkOutcomeSignature);
        var outcomeFlat = outcome is null ? "" : string.Concat(outcome.Where(c => !char.IsWhiteSpace(c)));
        if (!outcomeFlat.Contains("returnwindows?(true,", StringComparison.Ordinal) || !outcomeFlat.EndsWith(":(false,null,record);}", StringComparison.Ordinal)
            || CountOf(outcomeFlat, "return") != 2)
            problems.Add("LinkOutcome can warn off Windows");
        return string.Join("; ", problems);
    }

    // P1-52: "" when the call-chain reader is declared in DeadlineSourceScan.cs alone and its limits are stated there.
    static string CallChainHomeProblems(string self, string scan)
    {
        static string Flat(string source) => string.Concat(StripCode(source.ReplaceLineEndings("\n")).Where(c => !char.IsWhiteSpace(c)));
        var own = Flat(self);
        var shared = Flat(scan);
        var problems = new List<string>();
        foreach (var declaration in new[] { "List<SourceBlock>SourceBlocks(stringmask)", "SourceContextContextAt(List<SourceBlock>blocks,intat)", "longCallRuns(Dictionary<string,(stringMask,List<SourceBlock>Blocks)>files," })
        {
            if (own.Contains(declaration, StringComparison.Ordinal)) problems.Add("RevitCommandDeadlineTests.cs declares " + declaration);
            if (CountOf(shared, "internalstatic" + declaration) != 1) problems.Add("DeadlineSourceScan.cs does not declare internal static " + declaration + " once");
        }
        var comments = string.Join(" ", scan.ReplaceLineEndings("\n").Split('\n').Select(line => line.Trim()).Where(line => line.StartsWith("//", StringComparison.Ordinal)));
        foreach (var limit in new[] { "delegate", "goto", "partial type", "object initialiser" })
            if (!comments.Contains(limit, StringComparison.Ordinal)) problems.Add("no stated limit for " + limit + "s");
        return string.Join("; ", problems);
    }

    // P1-44: ControlLocationProblem names a missing git apart from a path that is not gitignored, and resolves symlinks
    // between the temp folder and the root (a path reached through a link to the root is inside it). Self-test in a
    // scratch repository under the temp folder: real/repo (git init) and alias -> real.
    static void ControlLocationSelfTest(string root, Action<bool, string, string> check)
    {
        var missing = ControlLocationProblem(root, Path.Combine(root, "p1-44-visible", "Copy.cs"), "git-p1-44-missing-" + Guid.NewGuid().ToString("N"));
        check(missing.StartsWith("git missing", StringComparison.Ordinal) && !missing.Contains("not gitignored", StringComparison.Ordinal),
            "P1-44 control location self-test: a missing git is named 'git missing', not 'not gitignored'", missing);
        var visible = ControlLocationProblem(root, Path.Combine(root, "p1-44-visible", "Copy.cs"));
        check(visible.Contains("not gitignored", StringComparison.Ordinal) && !visible.StartsWith("git missing", StringComparison.Ordinal),
            "P1-44 control location self-test: a visible root folder is named 'not gitignored'", visible);

        // P1-46: the not-gitignored message keeps git's exit code (1), as the other failures do.
        check(visible.StartsWith("inside the repository root and not gitignored (git check-ignore exit 1): ", StringComparison.Ordinal),
            "P1-46 control location self-test: the not-gitignored message keeps the git check-ignore exit code", visible);

        // P1-46: a root that is not a repository makes git check-ignore fail (exit 128, a 'fatal:' line): named
        // 'check-ignore failed' with git's exit code, not 'not gitignored'. The scratch root sits under the temp folder,
        // which verify.ps1 points inside the repository (.bim/verification/tmp, gitignored), so git would find the outer
        // repository: a .git file naming a missing git directory stops git's discovery at the scratch root.
        var notRepository = Path.Combine(Path.GetTempPath(), "p1-46-not-a-repository-" + Guid.NewGuid().ToString("N"));
        string failed;
        string probe;
        try
        {
            Directory.CreateDirectory(notRepository);
            File.WriteAllText(Path.Combine(notRepository, ".git"), "gitdir: " + Path.Combine(notRepository, "missing").Replace('\\', '/') + "\n");
            var revParse = GitRun(notRepository, "rev-parse", "--git-dir");
            probe = "git rev-parse exit " + N(revParse.Exit) + (revParse.Error.Length > 0 ? " (" + revParse.Error + ")" : "");
            failed = ControlLocationProblem(notRepository, Path.Combine(notRepository, "visible", "Copy.cs"));
        }
        finally
        {
            try { if (Directory.Exists(notRepository)) Directory.Delete(notRepository, recursive: true); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        // git's wording differs by version ('not a git repository' on Linux git 2.43, 'gitfile does not point to a valid
        // repository' on the macOS runner's git, red run 45618724063): the exit code and git's own 'fatal:' line are pinned.
        check(failed.StartsWith("git check-ignore failed (exit 128, fatal: ", StringComparison.Ordinal) && failed.Contains("cannot tell whether visible/Copy.cs", StringComparison.Ordinal)
            && !failed.Contains("not gitignored", StringComparison.Ordinal) && !failed.StartsWith("git missing", StringComparison.Ordinal),
            "P1-46 control location self-test: a root that is not a repository is named 'check-ignore failed' with git's exit code (128), not 'not gitignored' or 'git missing'",
            failed + " | " + probe);
        check(!Directory.Exists(notRepository), "P1-46 control location self-test: the not-a-repository scratch folder is removed", notRepository);

        // P1-46: the symbolic-link outcome rule itself (LinkOutcome): no silent pass.
        var outcomes = new (string Label, bool Created, bool Resolved, bool Windows, bool Pass, bool Line)[]
        {
            ("created and resolved", true, true, false, true, false),
            ("created and resolved on Windows", true, true, true, true, false),
            ("created, not resolved", true, false, true, false, false),
            ("not created off Windows", false, false, false, false, false),
            ("not created on Windows", false, false, true, true, true),
        };
        foreach (var (label, created, resolved, windows, pass, line) in outcomes)
        {
            var outcome = LinkOutcome(created, resolved, windows, "IOException: P1-46 synthetic reason\r\nsecond line");
            check(outcome.Pass == pass && (outcome.Warning is not null) == line
                && (outcome.Warning is not { } warningLine || (warningLine.StartsWith("::warning::", StringComparison.Ordinal) && !warningLine.Contains('\n') && !warningLine.Contains('\r')
                    && warningLine.Contains("not created", StringComparison.Ordinal) && warningLine.Contains("IOException: P1-46 synthetic reason", StringComparison.Ordinal)))
                && outcome.Record.Contains(created ? "link created" : "link not created", StringComparison.Ordinal),
                "P1-46 link outcome self-test: " + label + (pass ? " passes" : " fails") + (line ? " with a ::warning:: line naming the skip reason" : ""),
                "pass " + outcome.Pass + "; warning " + (outcome.Warning ?? "none") + "; record " + outcome.Record);
        }

        var scratch = Path.Combine(Path.GetTempPath(), "p1-44-link-" + Guid.NewGuid().ToString("N"));
        var real = Path.Combine(scratch, "real");
        var repo = Path.Combine(real, "repo");
        var alias = Path.Combine(scratch, "alias");
        var linkCreated = false;
        var resolvedThroughLink = false;
        var skipReason = "";
        string detail;
        try
        {
            Directory.CreateDirectory(repo);
            var init = GitRun(repo, "init", "-q");
            Directory.CreateSymbolicLink(alias, real);
            linkCreated = true;
            var aliasRoot = ControlLocationProblem(Path.Combine(alias, "repo"), Path.Combine(repo, "visible", "Copy.cs"));
            var aliasPath = ControlLocationProblem(repo, Path.Combine(alias, "repo", "visible", "Copy.cs"));
            var beside = ControlLocationProblem(Path.Combine(alias, "repo"), Path.Combine(real, "beside", "Copy.cs"));
            resolvedThroughLink = init.Exit == 0 && aliasRoot.Contains("not gitignored", StringComparison.Ordinal) && aliasPath.Contains("not gitignored", StringComparison.Ordinal) && beside.Length == 0;
            detail = "git init exit " + N(init.Exit) + "; root via link: " + (aliasRoot.Length > 0 ? aliasRoot : "accepted") + "; path via link: " + (aliasPath.Length > 0 ? aliasPath : "accepted")
                + "; beside via link: " + (beside.Length > 0 ? beside : "accepted");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            // Windows may refuse a symbolic link without the privilege; the resolution is then not exercised there
            // (P1-46: recorded and written as a warning by LinkOutcome, never a silent pass).
            skipReason = error.GetType().Name + ": " + error.Message;
            detail = (linkCreated ? "link created, then " : "no symbolic link (") + skipReason + (linkCreated ? "" : ")");
        }
        finally
        {
            try
            {
                if (Directory.Exists(alias) || File.Exists(alias))
                {
                    if (OperatingSystem.IsWindows()) Directory.Delete(alias);
                    else File.Delete(alias);
                }
                if (Directory.Exists(scratch))
                {
                    foreach (var file in Directory.EnumerateFiles(scratch, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
                        File.SetAttributes(file, FileAttributes.Normal);
                    Directory.Delete(scratch, recursive: true);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        var link = LinkOutcome(linkCreated, resolvedThroughLink, OperatingSystem.IsWindows(), skipReason);
        if (link.Warning is { } skipWarning) Console.WriteLine(skipWarning);
        // P1-48: asserted once, under the P1-44 name; the P1-46 record (link created or not, and why) is in its detail.
        check(link.Pass, "P1-44 control location self-test: a symbolic link between the temp folder and the root is resolved (a path inside the root through a link is refused, one beside it accepted)", link.Record + "; " + detail);
        check(!Directory.Exists(scratch), "P1-44 control location self-test: the scratch link folder is removed", scratch);
        LinkWarningPinned(root, check);
    }

    // P1-44: the argument-mapping parser (with StripCode and MemberBody) exists once, in tests/cli/DeadlineSourceScan.cs:
    // Bim.Cli.Tests compiles it from its own folder (default items, nothing removed) and Bim.Mcp.Tests links it; neither
    // test keeps a copy (no StripCodeInto or ArgumentsAt here, no depth-0 argument split in tests/mcp/Program.cs).
    const string SharedScanFile = "tests/cli/DeadlineSourceScan.cs";
    static void SharedParserPinned(string root, Action<bool, string, string> check)
    {
        var shared = Path.GetFullPath(Path.Combine(root, "tests", "cli", "DeadlineSourceScan.cs"));
        bool Includes(string project, string attribute)
        {
            var dir = Path.GetDirectoryName(project)!;
            return File.Exists(project) && System.Xml.Linq.XDocument.Load(project).Descendants().Where(element => element.Name.LocalName == "Compile")
                .Select(element => (string?)element.Attribute(attribute)).Where(value => value is not null)
                .Any(value => string.Equals(Path.GetFullPath(Path.Combine(dir, value!.Replace('\\', '/').Replace('/', Path.DirectorySeparatorChar))), shared,
                    OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));
        }
        var cliProject = Path.Combine(root, "tests", "cli", "Bim.Cli.Tests.csproj");
        var mcpProject = Path.Combine(root, "tests", "mcp", "Bim.Mcp.Tests.csproj");
        var cliText = File.Exists(cliProject) ? File.ReadAllText(cliProject) : "";
        check(File.Exists(shared) && !cliText.Contains("EnableDefaultCompileItems", StringComparison.Ordinal) && !Includes(cliProject, "Remove") && Includes(mcpProject, "Include"),
            "P1-44 the deadline argument parser exists once: " + SharedScanFile + " is compiled by Bim.Cli.Tests (default items) and linked by Bim.Mcp.Tests",
            (File.Exists(shared) ? "present" : "missing") + "; mcp link " + Includes(mcpProject, "Include"));
        var selfPath = Path.Combine(root, "tests", "cli", "RevitCommandDeadlineTests.cs");
        var self = StripCode((File.Exists(selfPath) ? File.ReadAllText(selfPath) : "").ReplaceLineEndings("\n"));
        var mcpTestPath = Path.Combine(root, "tests", "mcp", "Program.cs");
        var mcpTest = StripCode((File.Exists(mcpTestPath) ? File.ReadAllText(mcpTestPath) : "").ReplaceLineEndings("\n"));
        var copies = new List<string>();
        if (System.Text.RegularExpressions.Regex.IsMatch(self, @"\bStripCodeInto\s*\(")) copies.Add("RevitCommandDeadlineTests.cs StripCodeInto");
        if (System.Text.RegularExpressions.Regex.IsMatch(self, @"\bArgumentsAt\s*\(")) copies.Add("RevitCommandDeadlineTests.cs ArgumentsAt");
        if (System.Text.RegularExpressions.Regex.IsMatch(mcpTest, @"\bdepth\s*==\s*0\b")) copies.Add("tests/mcp/Program.cs depth-0 argument split");
        if (!mcpTest.Contains("DeadlineSourceScan.", StringComparison.Ordinal)) copies.Add("tests/mcp/Program.cs does not call DeadlineSourceScan");
        check(copies.Count == 0, "P1-44 neither deadline test keeps its own copy of the strip or argument-map helpers", string.Join("; ", copies));
    }

    static List<string> ReadTimeoutHelperReferences(string root, IEnumerable<string> files)
    {
        var found = new List<string>();
        foreach (var relative in files)
        {
            if (relative.Split('/').Any(part => part is "bin" or "obj" || part.StartsWith('.'))) continue;
            var code = StripCode(File.ReadAllText(Path.Combine(root, relative)).ReplaceLineEndings("\n"));
            if (System.Text.RegularExpressions.Regex.IsMatch(code, @"\bPipeTransportWithReadTimeout\b")) found.Add(relative);
        }
        found.Sort(StringComparer.Ordinal);
        return found;
    }

    // P1-40: RevitDeadlineTransport's constructor parameters, in order (the parsed argument list maps calls onto them).
    static readonly string[] DeadlineTransportParameters = { "pipeName", "policy", "transport", "readTimeout", "deadline", "elapsed", "listing", "cutReads", "probe", "connectThenRead" };

    // P1-40/P1-42: every construction in stripped code mapped onto DeadlineTransportParameters as C# does (P1-44: the
    // parser lives once in tests/cli/DeadlineSourceScan.cs, shared with tests/mcp).
    static List<(Dictionary<string, string>? Map, string Reason)> DeadlineTransportCalls(string code) => DeadlineSourceScan.Calls(code, DeadlineTransportParameters);

    // P1-40: what is wrong with the CLI's deadline transport construction in stripped Program.cs code (empty: one
    // construction, exactly pipeName, policy, transport null, readTimeout revitOptions.ReadTimeout and deadline).
    static string[] CliTransportProblems(string code)
    {
        var calls = DeadlineTransportCalls(code);
        if (calls.Count != 1) return new[] { N(calls.Count) + " RevitDeadlineTransport constructions, not one" };
        if (calls[0].Map is not { } arguments) return new[] { "the construction's arguments do not map onto the constructor parameters: " + calls[0].Reason };
        var problems = new List<string>();
        var names = arguments.Keys.OrderBy(name => name, StringComparer.Ordinal).ToArray();
        if (!names.SequenceEqual(new[] { "deadline", "pipeName", "policy", "readTimeout", "transport" })) problems.Add("parameters " + string.Join(", ", names));
        var transport = arguments.TryGetValue("transport", out var t) ? t : null;
        if (transport != "null") problems.Add("transport " + (transport ?? "absent"));
        var readTimeout = arguments.TryGetValue("readTimeout", out var r) ? r : null;
        if (readTimeout != "revitOptions.ReadTimeout") problems.Add("readTimeout " + (readTimeout ?? "absent"));
        return problems.ToArray();
    }

    // P1-42 (section 3a): what is wrong with McpServer's deadline transport construction in its source (empty: one
    // construction in the comment- and literal-stripped code, cutReads realPipe, no connectThenRead override and no
    // argument naming a connect bound or transport of its own), read from the parsed argument list.
    // P1-44: only a construction inside RevitCallAll's body (MemberBody on the stripped code) is the call; any other is
    // named as outside RevitCallAll, never counted as it.
    static string[] McpTransportProblems(string source)
    {
        var code = StripCode(source.ReplaceLineEndings("\n"));
        var body = MemberBody(code, "(string Text, bool IsError) RevitCallAll(");
        if (body is null) return new[] { "no RevitCallAll block body" };
        var calls = DeadlineTransportCalls(body);
        var outside = DeadlineTransportCalls(code).Count - calls.Count;
        var problems = new List<string>();
        if (outside != 0) problems.Add(N(outside) + " RevitDeadlineTransport constructions outside RevitCallAll (not the call)");
        if (calls.Count != 1) { problems.Add(N(calls.Count) + " RevitDeadlineTransport constructions inside RevitCallAll, not one"); return problems.ToArray(); }
        if (calls[0].Map is not { } arguments) { problems.Add("the construction's arguments do not map onto the constructor parameters: " + calls[0].Reason); return problems.ToArray(); }
        var cut = arguments.TryGetValue("cutReads", out var c) ? c : null;
        if (cut != "realPipe") problems.Add("cutReads " + (cut ?? "absent"));
        if (arguments.ContainsKey("connectThenRead")) problems.Add("connectThenRead " + arguments["connectThenRead"]);
        foreach (var (name, value) in arguments)
            foreach (var token in new[] { "connectTransport", "ConnectTimeout", "cutTransport", "connectThenRead" })
                if (value.Contains(token, StringComparison.Ordinal)) problems.Add(name + " names " + token + ": " + value);
        return problems.ToArray();
    }

    static void ConfiguredTransportTidy(string root, string wallsText, long[] model, Action<bool, string, string> check)
    {
        // (a) PipeTransportWithReadTimeout callers, over the tracked .cs files (P1-40).
        var scanned = ScannedSourceFiles(root, out var scanReason);
        var references = scanned is null ? new List<string>() : ReadTimeoutHelperReferences(root, scanned);
        var production = references.Where(file => !file.StartsWith("tests/", StringComparison.Ordinal) && file != ReadTimeoutHelperDefinition).ToArray();
        var listed = (scanned is null ? "no tracked-file list (" + scanReason + "); " : N(scanned.Count) + " files scanned; ") + "references: " + string.Join(", ", references);
        check(references.Contains(ReadTimeoutHelperDefinition) && production.SequenceEqual(ReadTimeoutHelperProductionCallers),
            "P1-38 static: RevitCommandService.PipeTransportWithReadTimeout is kept because production calls it (exactly RevitCommandOptions.cs and McpServer.cs)", listed);
        check(!references.Contains("interfaces/cli/RevitDeadlineTransport.cs"),
            "P1-38 static: RevitDeadlineTransport.cs does not name PipeTransportWithReadTimeout (P1-40: test references are not pinned; the helper is kept for its production callers alone)", listed);

        // P1-40 control: an untracked copy naming the helper, in an untracked non-dot folder, is on disk (the walk finds
        // it) but is not scanned, so it cannot add a caller. P1-42: the control runs in a scratch git repository under the
        // temp folder (outside the root, or under the gitignored .bim when verify.ps1 points TEMP there; pinned), with one
        // tracked caller beside the untracked copy, so a crash cannot leave the copy in the root.
        var controlRoot = Path.Combine(Path.GetTempPath(), "p1-42-scan-control-" + Guid.NewGuid().ToString("N"));
        var controlLocation = ControlLocationProblem(root, controlRoot);
        check(controlLocation.Length == 0, "P1-42 control: the untracked copy is written outside the repository root or under a gitignored folder (a crash cannot leave it in the root)",
            controlLocation.Length > 0 ? controlLocation : controlRoot);
        const string TrackedCaller = "tracked/Caller.cs", UntrackedCopy = "p1-40-untracked/Copy.cs";
        var walkedReferences = new List<string>();
        List<string>? scannedReferences = null;
        var controlReason = "";
        try
        {
            foreach (var file in new[] { TrackedCaller, UntrackedCopy })
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(controlRoot, file))!);
                File.WriteAllText(Path.Combine(controlRoot, file),
                    "static class Copy\n{\n    static object M() => Bim.Core.RevitCommandService.PipeTransportWithReadTimeout(System.TimeSpan.FromSeconds(1));\n}\n");
            }
            var init = GitRun(controlRoot, "init", "-q");
            var add = init.Exit == 0 ? GitRun(controlRoot, "add", "--", TrackedCaller) : init;
            if (add.Exit != 0) controlReason = GitRequired + "git init/add exit " + N(add.Exit) + ": " + add.Error;
            walkedReferences = ReadTimeoutHelperReferences(controlRoot, WalkedSourceFiles(controlRoot));
            var controlScan = add.Exit == 0 ? ScannedSourceFiles(controlRoot, out controlReason) : null;
            scannedReferences = controlScan is null ? null : ReadTimeoutHelperReferences(controlRoot, controlScan);
        }
        finally
        {
            try
            {
                // git writes its objects read-only, which Directory.Delete refuses on Windows.
                if (Directory.Exists(controlRoot))
                    foreach (var file in Directory.EnumerateFiles(controlRoot, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
                        File.SetAttributes(file, FileAttributes.Normal);
                Directory.Delete(controlRoot, recursive: true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        check(walkedReferences.SequenceEqual(new[] { UntrackedCopy, TrackedCaller }) && scannedReferences is not null && scannedReferences.SequenceEqual(new[] { TrackedCaller }),
            "P1-40 control: an untracked copy naming PipeTransportWithReadTimeout (untracked non-dot folder) is on disk but not scanned, so the caller set is unchanged",
            "walk: " + string.Join(", ", walkedReferences) + "; scan: " + (scannedReferences is null ? "no tracked-file list (" + controlReason + ")" : string.Join(", ", scannedReferences)));
        check(!Directory.Exists(controlRoot), "P1-40 control: the untracked copy's folder is removed", controlRoot);
        check(ControlLocationProblem(root, Path.Combine(root, "p1-42-visible", "Copy.cs")).Length > 0 && ControlLocationProblem(root, Path.Combine(root, ".bim", "p1-42", "Copy.cs")).Length == 0
            && ControlLocationProblem(root, Path.Combine(Path.GetDirectoryName(Path.GetFullPath(root))!, "p1-42-outside", "Copy.cs")).Length == 0,
            "P1-42 control location self-test: a visible root folder is refused, a gitignored .bim folder and a folder beside the root are accepted", "");
        ControlLocationSelfTest(root, check);

        // P1-42: the parameter list the argument map uses is the constructor's own (one public constructor).
        var constructors = typeof(Bim.Cli.RevitDeadlineTransport).GetConstructors();
        var constructorParameters = constructors.Length == 1 ? constructors[0].GetParameters().Select(parameter => parameter.Name ?? "").ToArray() : Array.Empty<string>();
        check(constructorParameters.SequenceEqual(DeadlineTransportParameters),
            "P1-42 the parsed-argument pins map onto RevitDeadlineTransport's one public constructor's parameters, in order",
            N(constructors.Length) + " constructors; " + string.Join(", ", constructorParameters));
        SharedParserPinned(root, check);

        // (b) The CLI passes no never-called transport (P1-40: on the parsed argument list, any formatting or naming).
        var program = StripCode(File.ReadAllText(Path.Combine(root, "interfaces", "cli", "Program.cs")).ReplaceLineEndings("\n"));
        var cliProblems = CliTransportProblems(program);
        check(cliProblems.Length == 0,
            "P1-38 static: the CLI builds its one RevitDeadlineTransport with a null configured transport (cutReads true: never called) and its configured read timeout",
            string.Join("; ", cliProblems));
        const string CliCall = "new RevitDeadlineTransport(revitPipe!,revitPolicy,null,revitOptions.ReadTimeout,revitDeadline)";
        var cliCleans = new (string Label, string Code)[]
        {
            ("today's compact call", "var t = all ? " + CliCall + " : other;\n"),
            ("one argument per line", "var t = new RevitDeadlineTransport(\n    revitPipe!,\n    revitPolicy,\n    null,\n    revitOptions.ReadTimeout,\n    revitDeadline);\n"),
            ("named transport and read timeout", "var t = new RevitDeadlineTransport(revitPipe!, revitPolicy, transport: null, readTimeout: revitOptions.ReadTimeout, deadline: revitDeadline);\n"),
            ("reordered named arguments", "var t = new RevitDeadlineTransport(pipeName: revitPipe!, deadline: revitDeadline, transport: null, policy: revitPolicy, readTimeout: revitOptions . ReadTimeout);\n"),
            ("qualified type and a space before '('", "var t = new Bim.Cli.RevitDeadlineTransport (revitPipe!, revitPolicy, null, revitOptions.ReadTimeout, revitDeadline);\n"),
            ("a comment inside the list", "var t = new RevitDeadlineTransport(revitPipe!, revitPolicy, /* never called */ null, revitOptions.ReadTimeout, // read\n    revitDeadline);\n"),
            ("P1-42 positional arguments after an in-position named one", "var t = new RevitDeadlineTransport(pipeName: revitPipe!, revitPolicy, null, revitOptions.ReadTimeout, revitDeadline);\n"),
        };
        foreach (var (label, code) in cliCleans)
        {
            var problems = CliTransportProblems(StripCode(code));
            check(problems.Length == 0, "P1-40 CLI pin self-test: " + label + " passes", string.Join("; ", problems));
        }
        var cliMutants = new (string Label, string Code)[]
        {
            ("named configured transport", "var t = new RevitDeadlineTransport(revitPipe!, revitPolicy, transport: revitOptions.Transport, readTimeout: revitOptions.ReadTimeout, deadline: revitDeadline);\n"),
            ("positional configured transport", "var t = new RevitDeadlineTransport(revitPipe!,revitPolicy,revitOptions.Transport,revitOptions.ReadTimeout,revitDeadline);\n"),
            ("cutReads false", "var t = new RevitDeadlineTransport(revitPipe!, revitPolicy, null, revitOptions.ReadTimeout, revitDeadline, cutReads: false);\n"),
            ("another named read timeout", "var t = new RevitDeadlineTransport(revitPipe!, revitPolicy, null, deadline: revitDeadline, readTimeout: TimeSpan.FromSeconds(1));\n"),
            ("a \"null\" string", "var t = new RevitDeadlineTransport(revitPipe!, revitPolicy, \"null\", revitOptions.ReadTimeout, revitDeadline);\n"),
            ("the call only in a comment", "// " + CliCall + "\nvar t = new RevitServiceTransport(revitPipe!, revitPolicy, revitOptions.Transport);\n"),
            ("two constructions", "var t = " + CliCall + ";\nvar u = " + CliCall + ";\n"),
            ("P1-42 an empty argument", "var t = new RevitDeadlineTransport(revitPipe!, , null, revitOptions.ReadTimeout, revitDeadline);\n"),
        };
        foreach (var (label, code) in cliMutants)
            check(CliTransportProblems(StripCode(code)).Length > 0, "P1-40 CLI pin self-test: " + label + " is flagged", "no problem flagged");
        var outOfPosition = CliTransportProblems(StripCode("var t = new RevitDeadlineTransport(policy: revitPolicy, revitPipe!, null, revitOptions.ReadTimeout, revitDeadline);\n"));
        check(outOfPosition.Any(problem => problem.Contains("positional argument 2 follows the out-of-position named argument 'policy'", StringComparison.Ordinal)),
            "P1-42 CLI pin self-test: a positional argument after an out-of-position named one is refused with its reason (C# CS8323)", string.Join("; ", outOfPosition));
        var emptyArgument = CliTransportProblems(StripCode("var t = new RevitDeadlineTransport(revitPipe!, , null, revitOptions.ReadTimeout, revitDeadline);\n"));
        check(emptyArgument.Any(problem => problem.Contains("argument 2 is empty", StringComparison.Ordinal)),
            "P1-42 CLI pin self-test: an empty argument is refused with its reason", string.Join("; ", emptyArgument));
        const string TidyPipe = "bim-agentic-os-2025-3838";
        string? Paging(string pipe, string line) => PageReply(line, model);
        var waits = new List<(TimeSpan Connect, TimeSpan Read)>();
        var clock = TimeSpan.Zero;
        var nullConfigured = new Bim.Cli.RevitDeadlineTransport(TidyPipe, RevitCommandPolicy.None, null, TimeSpan.FromSeconds(30), TimeSpan.FromHours(1), () => clock,
            connectThenRead: (wait, readAfter) => { waits.Add((wait, readAfter())); return Paging; });
        var nullListing = RevitElementQueryPaging.All(wallsText, nullConfigured).ToJson();
        var direct = RevitElementQueryPaging.All(wallsText, new RevitServiceTransport(TidyPipe, RevitCommandPolicy.None, Paging)).ToJson();
        check(nullListing == direct && waits.Count == 23 && waits.All(w => w.Connect == Bim.Cli.RevitDeadlineTransport.ConnectWait && w.Read == TimeSpan.FromSeconds(30)),
            "P1-38 a null configured transport with cutReads true lists every page through connectThenRead, byte-equal to RevitServiceTransport paging",
            N(waits.Count) + " pages; " + (nullListing.Length > 200 ? nullListing[..200] : nullListing));
        Exception? refused = null;
        try { _ = new Bim.Cli.RevitDeadlineTransport(TidyPipe, RevitCommandPolicy.None, null, TimeSpan.FromSeconds(30), TimeSpan.FromHours(1), () => clock, cutReads: false); }
        catch (Exception error) { refused = error; }
        check(refused is ArgumentNullException { ParamName: "transport" }, "P1-38 cutReads false (pages through the configured transport) refuses a null transport when built (ArgumentNullException transport)",
            refused is null ? "no exception" : refused.GetType().Name + ": " + refused.Message);

        // P1-40: McpServer's never-called transport. With cutReads true Send never calls its configured transport: its one
        // use is the cutReads false return (static), and a cutReads true listing whose configured transport counts and
        // throws is byte-equal to RevitServiceTransport paging with no call. McpServer.RevitCallAll passes cutReads:
        // realPipe, so it passes a configured transport only when realPipe is false (realPipe ? null : revitTransport).
        var deadlineCode = StripCode(File.ReadAllText(Path.Combine(root, "interfaces", "cli", "RevitDeadlineTransport.cs")).ReplaceLineEndings("\n"));
        var transportUses = (MemberBody(deadlineCode, "public string? Send(") ?? "").Split('\n')
            .Where(line => System.Text.RegularExpressions.Regex.IsMatch(line, @"\btransport\b")).Select(line => line.Trim()).ToArray();
        check(transportUses.Length == 1 && transportUses[0].StartsWith("if (!cutReads) return ", StringComparison.Ordinal),
            "P1-40 static: RevitDeadlineTransport.Send uses its configured transport only on the cutReads false return", string.Join(" | ", transportUses));
        var configuredCalls = 0;
        string? Configured(string pipe, string line) { configuredCalls++; throw new InvalidOperationException("the configured transport was called"); }
        var spied = new Bim.Cli.RevitDeadlineTransport(TidyPipe, RevitCommandPolicy.None, Configured, TimeSpan.FromSeconds(30), TimeSpan.FromHours(1), () => clock,
            listing: Bim.Cli.RevitDeadlineTransport.McpListing, connectThenRead: (_, _) => Paging);
        var spiedListing = RevitElementQueryPaging.All(wallsText, spied).ToJson();
        check(configuredCalls == 0 && spiedListing == direct,
            "P1-40 a cutReads true deadline transport never calls its configured transport (MCP listing, byte-equal to RevitServiceTransport paging)",
            N(configuredCalls) + " configured calls; " + (spiedListing.Length > 200 ? spiedListing[..200] : spiedListing));
        var mcpCalls = DeadlineTransportCalls(StripCode(File.ReadAllText(Path.Combine(root, "interfaces", "mcp", "McpServer.cs")).ReplaceLineEndings("\n")));
        var mcpArguments = mcpCalls.Count == 1 ? mcpCalls[0].Map : null;
        var mcpTransport = mcpArguments is not null && mcpArguments.TryGetValue("transport", out var mcpT) ? mcpT : null;
        var mcpCut = mcpArguments is not null && mcpArguments.TryGetValue("cutReads", out var mcpC) ? mcpC : null;
        check(mcpCut == "realPipe" && mcpTransport == "realPipe?null:revitTransport",
            "P1-40 static: McpServer.RevitCallAll passes no configured transport when cutReads (realPipe) is true (realPipe ? null : revitTransport)",
            N(mcpCalls.Count) + " constructions; transport " + (mcpTransport ?? "absent") + "; cutReads " + (mcpCut ?? "absent"));

        // (c) The Legacy adapter's unmodelled cut connect.
        var recorded = new List<(bool Ok, string Name, string Detail)>();
        void Record(bool ok, string name, string detail) => recorded.Add((ok, name, detail));
        string? direct3 = "unset";
        Exception? thrown = null;
        try { direct3 = Legacy(Record, TimeSpan.FromSeconds(30), (_, _) => "configured", _ => (_, _) => "cut")(TimeSpan.FromSeconds(1), () => TimeSpan.FromSeconds(1))(TidyPipe, "line"); }
        catch (Exception error) { thrown = error; }
        check(thrown is null && direct3 is null && recorded.Count == 1 && !recorded[0].Ok && recorded[0].Name == LegacyUnmodelled,
            "P1-38 the Legacy adapter given an unmodelled cut connect fails the named Check '" + LegacyUnmodelled + "' and answers null instead of throwing",
            (thrown is null ? "no throw" : "threw " + thrown.GetType().Name + ": " + thrown.Message) + "; line " + (direct3 ?? "null") + "; checks "
            + string.Join(" / ", recorded.Select(r => (r.Ok ? "pass " : "fail ") + r.Name + " | " + r.Detail)));
        recorded.Clear();
        string? listing3 = null;
        thrown = null;
        try
        {
            var cutConnect = new Bim.Cli.RevitDeadlineTransport(TidyPipe, RevitCommandPolicy.None, Paging, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(3), () => clock,
                connectThenRead: Legacy(Record, TimeSpan.FromSeconds(30), Paging, _ => Paging));
            listing3 = RevitElementQueryPaging.All(wallsText, cutConnect).ToJson();
        }
        catch (Exception error) { thrown = error; }
        var listing3Json = listing3 is null ? null : Node(listing3);
        check(thrown is null && Code(listing3Json) == RevitCommandCodes.NoResponse && Pages(listing3Json) == 0 && recorded.Count == 1 && recorded[0].Name == LegacyUnmodelled && !recorded[0].Ok,
            "P1-38 a deadline page whose cut connect a Legacy fake does not model ends no_response with the named failed Check, not an exception out of Run",
            (thrown is null ? "no throw" : "threw " + thrown.GetType().Name) + "; " + (listing3 ?? "no listing") + "; checks " + N(recorded.Count));
        recorded.Clear();
        var modelled = Legacy(Record, TimeSpan.FromSeconds(30), (_, _) => "configured", _ => (_, _) => "cut")(Bim.Cli.RevitDeadlineTransport.ConnectWait, () => TimeSpan.FromSeconds(30))(TidyPipe, "line");
        check(modelled == "configured" && recorded.Count == 0, "P1-38 the Legacy adapter records no Check for a modelled page", (modelled ?? "null") + " " + N(recorded.Count));

        // (d) StripComments: @$ verbatim and raw string literals (mutation self-test on SeamProblems).
        const string Head = "class T\n{\n    public string? Send(string line)\n    {\n        var pipe = connectThenRead(wait, ReadAfter);\n";
        const string Tail = "        return pipe(line);\n    }\n}\n";
        var cleans = new (string Label, string Body)[]
        {
            ("@$ verbatim string ending in a backslash", "        var p = @$\"{root}\\\"; // connectTransport\n"),
            ("$@ verbatim string ending in a backslash", "        var p = $@\"{root}\\\"; // connectTransport\n"),
            ("@$ verbatim string with a doubled quote", "        var p = @$\"say \"\"hi\"\" {root}\\\"; // measured\n"),
            ("multi-line raw string with a lone quote", "        var r = \"\"\"\n            say \"hi\n            \"\"\"; // measured\n"),
            ("interpolated raw string", "        var r = $$\"\"\"\n            {{root}} \"\n            \"\"\"; // cutTransport\n"),
            ("single-line raw string with a lone quote", "        var r = \"\"\"a \" b\"\"\"; // measured\n"),
            ("four-quote raw string holding three quotes", "        var r = \"\"\"\"\n            has \"\"\" inside \"\n            \"\"\"\"; // measured\n"),
        };
        foreach (var (label, body) in cleans)
        {
            var problems = SeamProblems(Head + body + Tail);
            check(problems.Length == 0, "P1-38 StripComments mutation self-test: a // after a " + label + " is a comment (no seam flagged)", string.Join("; ", problems));
        }
        var mutants = new (string Label, string Body)[]
        {
            ("@$ verbatim string ending in a backslash", "        var p = @$\"{root}\\\" + \"//\"; var c = cutTransport;\n"),
            ("multi-line raw string with a lone quote", "        var r = \"\"\"\n            say \"hi\n            \"\"\" + \"//\"; var c = cutTransport;\n"),
            ("interpolated raw string", "        var r = $\"\"\"\n            {root} \"\n            \"\"\" + \"//\"; var c = connectTransport;\n"),
            ("four-quote raw string holding three quotes", "        var r = \"\"\"\"\n            has \"\"\" inside \"\n            \"\"\"\" + \"//\"; var c = measured;\n"),
        };
        foreach (var (label, body) in mutants)
        {
            var problems = SeamProblems(Head + body + Tail);
            check(problems.Length > 0, "P1-38 StripComments mutation self-test: a seam in code after a " + label + " (followed by a \"//\" string) is flagged", "no problem flagged");
        }
    }

    // ---- 3e. P1-37: ReadReplyLine's abandoned read on a real pipe ----
    // An in-process same-user pipe server (StallingAddIn) accepts the client, reads its request line and never replies,
    // so ReadReplyLine, given a real StreamReader.ReadLineAsync on the client pipe, times out after its 200 ms wait. The
    // abandoned read then ends one of three ways: (A) it honours the cancel and the pipe is disposed at once, as
    // SendMeasured's `using` does; (B) it ignores the cancel and the pipe is disposed under it; (C) it ignores the cancel and
    // the server sends a byte that a throwing UTF-8 decoder rejects, so it faults (DecoderFallbackException). Once each
    // read is collected (bounded GC loop, at most 2 s, no sleep over 10 ms) TaskScheduler.UnobservedTaskException,
    // filtered to faults raised inside StreamReader (or decoder faults) and attributed to the step that ran, reports none;
    // (D) a control read faulting the same way as C but never given to ReadReplyLine is reported, proving the detector.
    // (E) The production transport (RevitCommandService.Run over PipeTransportWithTimeouts(200 ms, 5 s)) on the stalled
    // server is pipe_read_timeout naming 200 ms after the exact wire line; no unobserved fault is seen after a GC loop,
    // but that read is not reachable from the test, so its collection is not proven (P1-39: A proves the same read form,
    // collected). (D2, P1-39) a control read like B but never given to ReadReplyLine proves the StreamReader-frame filter
    // branch matches the pipe-dispose fault where that read faults; where it completes, it records its result.
    sealed class StallingAddIn : IDisposable
    {
        readonly ManualResetEventSlim served = new();
        readonly ManualResetEventSlim send = new();
        readonly ManualResetEventSlim release = new();
        readonly Thread thread;
        byte[]? late;

        public StallingAddIn(string name)
        {
            thread = new Thread(() =>
            {
                try
                {
                    using var server = new System.IO.Pipes.NamedPipeServerStream(name, System.IO.Pipes.PipeDirection.InOut, 1,
                        System.IO.Pipes.PipeTransmissionMode.Byte, System.IO.Pipes.PipeOptions.None);
                    server.WaitForConnection();
                    using var reader = new StreamReader(server, new UTF8Encoding(false), false, 4096, leaveOpen: true);
                    Line = reader.ReadLine();
                    served.Set();
                    if (send.Wait(TimeSpan.FromSeconds(10)) && late is { } bytes) { server.Write(bytes); server.Flush(); Sent = true; }
                    release.Wait(TimeSpan.FromSeconds(10));
                }
                catch (Exception error) { Error = error.GetType().Name + ": " + error.Message; }
                finally { served.Set(); }
            }) { IsBackground = true };
            thread.Start();
        }

        public string? Line { get; private set; }
        public string? Error { get; private set; }
        public bool Sent { get; private set; }

        public bool WaitServed() => served.Wait(TimeSpan.FromSeconds(10)) && Error is null && Line is not null;

        public void Send(byte[] bytes) { late = bytes; send.Set(); }

        public string Describe() => "line " + (Line ?? "<none>") + (Sent ? ", sent" : "") + (Error is null ? "" : ", error " + Error);

        public void Dispose()
        {
            send.Set();
            release.Set();
            if (!thread.Join(TimeSpan.FromSeconds(10))) return;
            served.Dispose();
            send.Dispose();
            release.Dispose();
        }
    }

    // P1-39: a read that completed records its result (null: the pipe reached end of stream).
    static string TaskState(Task<string?>? task) => task is null ? "not started" : task.IsCanceled ? "canceled" : task.IsFaulted ? "faulted"
        : task.IsCompletedSuccessfully ? "completed " + (task.Result is null ? "null" : "line " + task.Result) : "pending";

    // Starts a real ReadLineAsync on a client pipe to a stalled server and abandons it: through ReadReplyLine (viaSeam) or
    // never observed (the control). badBytes: the read ignores the cancel and the server sends 0xFF '\n' to a throwing
    // decoder once the wait gave up; else the client pipe is disposed right after (honourCancel: the read gets the token).
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static WeakReference AbandonRealPipeRead(string label, bool viaSeam, bool honourCancel, bool badBytes, TimeSpan wait, List<string> outcome)
    {
        var pipe = AbsentPipe();
        using var addIn = new StallingAddIn(pipe);
        Task<string?>? started = null;
        var client = new System.IO.Pipes.NamedPipeClientStream(".", pipe, System.IO.Pipes.PipeDirection.InOut, System.IO.Pipes.PipeOptions.Asynchronous);
        try
        {
            client.Connect(5000);
            client.Write(new UTF8Encoding(false).GetBytes("p1-37 " + label + "\n"));
            var reader = new StreamReader(client, badBytes ? new UTF8Encoding(false, true) : new UTF8Encoding(false), false, 4096, leaveOpen: true);
            Func<CancellationToken, Task<string?>> readLine = token => started = reader.ReadLineAsync(honourCancel ? token : CancellationToken.None).AsTask();
            var watch = Stopwatch.StartNew();
            if (viaSeam)
            {
                try { outcome.Add("no error, line " + (RevitCommandService.ReadReplyLine(readLine, wait) ?? "null")); }
                catch (RevitPipeReadTimeoutException error) { outcome.Add("timeout " + N((long)error.Timeout.TotalMilliseconds)); }
                catch (Exception error) { outcome.Add(error.GetType().Name); }
            }
            else
            {
                readLine(CancellationToken.None);
                outcome.Add("unobserved");
            }
            outcome.Add(addIn.WaitServed() ? "served " + addIn.Line : "not served (" + addIn.Describe() + ")");
            if (badBytes) addIn.Send(new byte[] { 0xFF, (byte)'\n' });
            else client.Dispose();
            var completed = SpinWait.SpinUntil(() => started is { IsCompleted: true }, TimeSpan.FromSeconds(2));
            outcome.Add(TaskState(started) + (completed ? "" : " after 2 s") + " in " + N(watch.ElapsedMilliseconds) + " ms");
        }
        catch (Exception error) { outcome.Add("harness " + error.GetType().Name + ": " + error.Message); }
        finally { client.Dispose(); }
        return new WeakReference(started);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static string ProductionStall(string wallsText, TimeSpan wait, out string? served)
    {
        var pipe = AbsentPipe();
        using var addIn = new StallingAddIn(pipe);
        var result = RevitCommandService.Run(pipe, wallsText, RevitCommandPolicy.None, RevitCommandService.PipeTransportWithTimeouts(wait, TimeSpan.FromSeconds(5)));
        served = addIn.WaitServed() ? addIn.Line : null;
        return result.Line;
    }

    static void LateCancelRealPipe(string wallsText, Action<bool, string, string> check)
    {
        var wait = TimeSpan.FromMilliseconds(200);
        var seen = new List<string>();
        var step = "";
        EventHandler<UnobservedTaskExceptionEventArgs> detector = (_, e) =>
        {
            var mine = e.Exception.Flatten().InnerExceptions
                .Where(inner => inner is DecoderFallbackException || inner.ToString().Contains("System.IO.StreamReader", StringComparison.Ordinal))
                .Select(inner => inner.GetType().Name).ToArray();
            if (mine.Length == 0) return;
            lock (seen) seen.AddRange(mine.Select(name => Volatile.Read(ref step) + ":" + name));
            e.SetObserved();
        };
        string[] Seen(string name) { lock (seen) return seen.Where(entry => entry.StartsWith(name + ":", StringComparison.Ordinal)).ToArray(); }
        TaskScheduler.UnobservedTaskException += detector;
        try
        {
            (List<string> Outcome, bool Collected, string[] Faults) Step(string name, bool viaSeam, bool honourCancel, bool badBytes)
            {
                Volatile.Write(ref step, name);
                var outcome = new List<string>();
                var collected = Collected(AbandonRealPipeRead(name, viaSeam, honourCancel, badBytes, wait, outcome));
                return (outcome, collected, Seen(name));
            }
            static string Describe((List<string> Outcome, bool Collected, string[] Faults) result)
                => string.Join(" | ", result.Outcome) + "; collected " + result.Collected + "; unobserved [" + string.Join(", ", result.Faults) + "]";
            var timeout = "timeout " + N((long)wait.TotalMilliseconds);

            var control = Step("D", false, false, true);
            check(control.Collected && control.Outcome.Count == 3 && control.Outcome[1] == "served p1-37 D" && control.Outcome[2].StartsWith("faulted in ", StringComparison.Ordinal)
                && control.Faults.Contains("D:" + nameof(DecoderFallbackException)),
                "P1-37 real pipe detector: a real-pipe read faulting (decoder) and never observed is reported by TaskScheduler.UnobservedTaskException once collected", Describe(control));
            // P1-39 D2: B's harness (a read ignoring the cancel, pipe disposed under it) never given to ReadReplyLine. Where
            // it faults (Linux, macOS: IOException) the detector reports it through its StreamReader-frame branch (not a
            // decoder fault), so the same filter would see B's fault; where it completes (Windows) it reads end of stream.
            var disposeControl = Step("D2", false, false, false);
            // P1-41: the failure text names the runtime the Windows D2/B pins were measured on and the one of this run.
            // P1-43: that runtime is declared once (WindowsMeasured*); on Windows a different one is a named annotation,
            // P1-45: written at the start of the step (VisibilitySelfTest), not from here.
            var framework = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription;
            var os = System.Runtime.InteropServices.RuntimeInformation.OSDescription;
            var runtime = WindowsMeasured + "; this run " + framework + ", " + os;
            check(disposeControl.Collected && disposeControl.Outcome.Count == 3 && disposeControl.Outcome[0] == "unobserved" && disposeControl.Outcome[1] == "served p1-37 D2"
                && (OperatingSystem.IsWindows()
                    ? disposeControl.Outcome[2].StartsWith("completed null in ", StringComparison.Ordinal) && disposeControl.Faults.Length == 0
                    : disposeControl.Outcome[2].StartsWith("faulted in ", StringComparison.Ordinal) && disposeControl.Faults.SequenceEqual(new[] { "D2:" + nameof(IOException) })),
                "P1-39 real pipe dispose control: a never-observed read whose pipe is disposed under it " + (OperatingSystem.IsWindows()
                    ? "completes with null (end of stream) on Windows, no fault to report"
                    : "faults IOException and is reported through the detector's StreamReader-frame branch"),
                Describe(disposeControl) + "; " + runtime);
            var faulting = Step("C", true, false, true);
            check(faulting.Collected && faulting.Outcome.Count == 3 && faulting.Outcome[0] == timeout && faulting.Outcome[1] == "served p1-37 C"
                && faulting.Outcome[2].StartsWith("faulted in ", StringComparison.Ordinal) && faulting.Faults.Length == 0,
                "P1-37 real pipe: a stalled server makes ReadReplyLine time out (200 ms) and the abandoned read faulting late (decoder) raises no UnobservedTaskException", Describe(faulting));
            var disposed = Step("B", true, false, false);
            check(disposed.Collected && disposed.Outcome.Count == 3 && disposed.Outcome[0] == timeout && disposed.Outcome[1] == "served p1-37 B"
                && !disposed.Outcome[2].StartsWith("pending", StringComparison.Ordinal) && !disposed.Outcome[2].Contains("after 2 s", StringComparison.Ordinal) && disposed.Faults.Length == 0,
                "P1-37 real pipe: a read ignoring the cancel, whose pipe is disposed after ReadReplyLine timed out, ends within 2 s and raises no UnobservedTaskException", Describe(disposed));
            var honoured = Step("A", true, true, false);
            check(honoured.Collected && honoured.Outcome.Count == 3 && honoured.Outcome[0] == timeout && honoured.Outcome[1] == "served p1-37 A"
                && !honoured.Outcome[2].StartsWith("pending", StringComparison.Ordinal) && !honoured.Outcome[2].Contains("after 2 s", StringComparison.Ordinal) && honoured.Faults.Length == 0,
                "P1-37 real pipe: the production read form (honouring the cancel, pipe disposed at once) times out and raises no UnobservedTaskException", Describe(honoured));
            // Measured (CI probe run 44788387750; P1-39 re-measured on the WindowsMeasured runtime, OS and run,
            // Ubuntu 26.04.1, macOS 25.6): A ends canceled on Linux, macOS and Windows; B (pipe disposed under a read
            // ignoring the cancel) ends faulted on Linux and macOS (IOException, the late fault the continuation observes;
            // D2 shows its type) and on Windows completes successfully with null, end of stream (no fault); C and D fault
            // (decoder) everywhere. Runtime behaviour, not a documented guarantee: a newer runtime may move it.
            var disposedState = OperatingSystem.IsWindows() ? "completed null in " : "faulted in ";
            check(honoured.Outcome[^1].StartsWith("canceled in ", StringComparison.Ordinal) && disposed.Outcome[^1].StartsWith(disposedState, StringComparison.Ordinal)
                && faulting.Outcome[^1].StartsWith("faulted in ", StringComparison.Ordinal) && control.Outcome[^1].StartsWith("faulted in ", StringComparison.Ordinal),
                "P1-37 real pipe states pinned: the production read form ends canceled; a pipe disposed under a read ignoring the cancel ends " + disposedState[..^4] + " on this OS",
                "A " + honoured.Outcome[^1] + " ; B " + disposed.Outcome[^1] + " ; C " + faulting.Outcome[^1] + " ; D " + control.Outcome[^1] + " ; " + runtime);

            Volatile.Write(ref step, "E");
            var expected = RevitCommandResponse.Failure(RevitCommandCodes.PipeReadTimeout, "pipe_name",
                RevitCommandService.ReadTimeoutDetail(RevitCommandProtocol.Parse(wallsText), wait)).ToJson();
            var watch = Stopwatch.StartNew();
            var line = ProductionStall(wallsText, wait, out var served);
            var ended = watch.ElapsedMilliseconds;
            var rounds = Stopwatch.StartNew();
            for (var round = 0; round < 5 && rounds.Elapsed < TimeSpan.FromSeconds(2); round++) { GC.Collect(); GC.WaitForPendingFinalizers(); Thread.Sleep(10); }
            GC.Collect();
            GC.WaitForPendingFinalizers();
            var production = Seen("E");
            check(line == expected && served == RevitCommandProtocol.WireLine(RevitCommandProtocol.Parse(wallsText)) && ended >= 190 && production.Length == 0,
                "P1-37 real pipe through RevitCommandService.Run (PipeTransportWithTimeouts 200 ms): a stalled add-in is pipe_read_timeout naming 200 ms after the exact wire line; none seen after a GC loop (that read is not reachable here, so its collection is unproven: A proves the same read form)",
                line + " in " + N(ended) + " ms; served " + (served ?? "<none>") + "; unobserved [" + string.Join(", ", production) + "]");
        }
        finally { TaskScheduler.UnobservedTaskException -= detector; }
    }

    const string AbsentExceededCli ="""{"status":"failed","code":"query_all_deadline_exceeded","field":null,"detail":"the --all listing took longer than its 1000 ms deadline; read-only, the document is unchanged and the request may be resent, or page it with args.cursor","pages":0,"matched":null,"returned":0,"elements":[]}""";
    const string AbsentExceededMcp = """{"status":"failed","code":"query_all_deadline_exceeded","field":null,"detail":"the all:true listing took longer than its 1000 ms deadline; read-only, the document is unchanged and the request may be resent, or page it with args.cursor","pages":0,"matched":null,"returned":0,"elements":[]}""";

    static string AbsentPipe() => "bim-agentic-os-2025-" + N(Random.Shared.Next(100000000, 999999999));

    // P1-30 (section 3a): no add-in listening on the pipe (a name nothing serves), so every connect waits its full timeout.
    static void AbsentPipeConnect(string root, string walls, string wallsText, Func<string[], (int Exit, string Out, long Ms)> rc, Action<bool, string, string> check)
    {
        var connectMs = RevitCommandService.ConnectTimeoutMs;
        // In process, injected clock and connect transport: which pipe transport each page gets and what its codes become.
        const string SeamPipe = "bim-agentic-os-2025-3030";
        var calls = new List<string>();
        string Label(TimeSpan t) => N((long)t.TotalMilliseconds);
        Func<string, string, string?> Throws(Exception error) => (_, _) => throw error;
        string Listing(TimeSpan readTimeout, TimeSpan deadline, Exception error, bool cutReads = true)
        {
            calls.Clear();
            Func<string, string, string?> configured = (pipe, line) => { calls.Add("transport"); throw error; };
            var seam = new Bim.Cli.RevitDeadlineTransport(SeamPipe, RevitCommandPolicy.None, configured, readTimeout, deadline, () => TimeSpan.Zero, cutReads: cutReads,
                connectThenRead: Legacy(check, readTimeout, configured, left => { calls.Add("cut " + Label(left)); return Throws(error); },
                    (read, connect) => { calls.Add("connect " + Label(read) + "/" + Label(connect)); return Throws(error); }));
            return RevitElementQueryPaging.All(wallsText, seam).ToJson();
        }
        var connectCut = Listing(TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(3), new TimeoutException());
        check(Code(Node(connectCut)) == Exceeded && Pages(Node(connectCut)) == 0 && calls.SequenceEqual(new[] { "connect 3000/3000" }),
            "P1-30 seam: 3 s left under a 30 s read timeout is read and connected with the time left (3000/3000 ms); its pipe_connect_timeout is query_all_deadline_exceeded",
            connectCut + " calls " + string.Join(",", calls));
        var readKept = Listing(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), new RevitPipeReadTimeoutException(TimeSpan.FromSeconds(2)));
        check(Code(Node(readKept)) == RevitCommandCodes.PipeReadTimeout && calls.SequenceEqual(new[] { "connect 2000/4000" }),
            "P1-30 seam: 4 s left over a 2 s read timeout keeps the 2 s read, connects within 4 s, and its pipe_read_timeout passes through",
            readKept + " calls " + string.Join(",", calls));
        var readKeptConnect = Listing(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), new TimeoutException());
        check(Code(Node(readKeptConnect)) == Exceeded && calls.SequenceEqual(new[] { "connect 2000/4000" }),
            "P1-30 seam: a connect cut to 4 s left (read not cut) that times out is query_all_deadline_exceeded", readKeptConnect + " calls " + string.Join(",", calls));
        var fiveLeft = Listing(TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(5), new TimeoutException());
        check(Code(Node(fiveLeft)) == RevitCommandCodes.PipeConnectTimeout && calls.SequenceEqual(new[] { "cut 5000" }),
            "P1-30 seam: exactly 5 s left keeps the full 5 s connect (read cut only) and its pipe_connect_timeout passes through", fiveLeft + " calls " + string.Join(",", calls));
        var tenLeft = Listing(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(10), new TimeoutException());
        check(Code(Node(tenLeft)) == RevitCommandCodes.PipeConnectTimeout && calls.SequenceEqual(new[] { "transport" }),
            "P1-30 seam: 10 s left over a 3 s read timeout uses the configured transport; its pipe_connect_timeout passes through", tenLeft + " calls " + string.Join(",", calls));
        var uncut = Listing(TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(3), new TimeoutException(), cutReads: false);
        check(Code(Node(uncut)) == RevitCommandCodes.PipeConnectTimeout && calls.SequenceEqual(new[] { "transport" }),
            "P1-30 seam: cutReads false (MCP injected transport) never cuts the connect: pipe_connect_timeout passes through", uncut + " calls " + string.Join(",", calls));
        static bool Refused(Action make) { try { make(); return false; } catch (ArgumentOutOfRangeException) { return true; } }
        foreach (var (label, bad) in new[] { ("zero", TimeSpan.Zero), ("negative", TimeSpan.FromMilliseconds(-1)), ("over 5 s", TimeSpan.FromMilliseconds(5001)) })
            check(Refused(() => RevitCommandService.PipeTransportWithTimeouts(TimeSpan.FromSeconds(1), bad)), "P1-30 PipeTransportWithTimeouts refuses a " + label + " connect timeout when made", "");
        check(Refused(() => RevitCommandService.PipeTransportWithTimeouts(TimeSpan.Zero, TimeSpan.FromSeconds(1))) && !Refused(() => RevitCommandService.PipeTransportWithTimeouts(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5)))
            && Bim.Cli.RevitDeadlineTransport.ConnectWait == TimeSpan.FromMilliseconds(RevitCommandService.ConnectTimeoutMs) && RevitCommandService.ConnectTimeoutMs == 5000,
            "P1-30 PipeTransportWithTimeouts refuses a bad read timeout and accepts 5 s; the connect wait is the 5 s ConnectTimeoutMs", "");

        // Static: MCP all:true builds the shared RevitDeadlineTransport with the default connect transport (no override).
        // P1-42: read from the parsed argument list (formatting and named arguments, self-test).
        var mcpSource = File.ReadAllText(Path.Combine(root, "interfaces", "mcp", "McpServer.cs")).ReplaceLineEndings("\n");
        var mcpProblems = McpTransportProblems(mcpSource);
        check(mcpProblems.Length == 0,
            "P1-30/P1-32 static: McpServer.RevitCallAll builds RevitDeadlineTransport with cutReads: realPipe and the default (shared) connect bound and read after connect (no connectTransport, connectThenRead or cutTransport override)",
            string.Join("; ", mcpProblems));
        const string McpCall = "new RevitDeadlineTransport(pipeName, RevitCommandPolicy.None, realPipe ? null : revitTransport, readTimeout, QueryAllDeadline,\n            RevitDeadlineTransport.ElapsedOn(QueryAllClock), listing: RevitDeadlineTransport.McpListing, cutReads: realPipe, probe: revitProbe)";
        static string InCallAll(string construction) => "(string Text, bool IsError) RevitCallAll(JsonObject arguments)\n{\n    var transport = " + construction + ";\n    return (\"\", false);\n}\n";
        var mcpCleans = new (string Label, string Code)[]
        {
            ("today's call", InCallAll(McpCall)),
            ("one argument per line", InCallAll(McpCall.Replace(", ", ",\n    ", StringComparison.Ordinal))),
            ("cutReads:realPipe without spaces", InCallAll(McpCall.Replace("cutReads: realPipe", "cutReads:realPipe", StringComparison.Ordinal))),
            ("reordered named arguments", InCallAll("new RevitDeadlineTransport(pipeName, RevitCommandPolicy.None, realPipe ? null : revitTransport, readTimeout, QueryAllDeadline, cutReads: realPipe, probe: revitProbe, listing: RevitDeadlineTransport.McpListing, elapsed: RevitDeadlineTransport.ElapsedOn(QueryAllClock))")),
            ("a comment naming connectThenRead", InCallAll(McpCall.Replace("cutReads: realPipe", "/* no connectThenRead override */ cutReads : realPipe", StringComparison.Ordinal))),
        };
        foreach (var (label, code) in mcpCleans)
        {
            var problems = McpTransportProblems(code);
            check(problems.Length == 0, "P1-42 MCP transport pin self-test: " + label + " passes", string.Join("; ", problems));
        }
        var mcpMutants = new (string Label, string Code)[]
        {
            ("cutReads false", InCallAll(McpCall.Replace("cutReads: realPipe", "cutReads: false", StringComparison.Ordinal))),
            ("cutReads absent", InCallAll(McpCall.Replace(", cutReads: realPipe", "", StringComparison.Ordinal))),
            ("a connectThenRead override", InCallAll(McpCall.Replace("probe: revitProbe", "probe: revitProbe, connectThenRead: Cut", StringComparison.Ordinal))),
            ("a ConnectTimeout bound", InCallAll(McpCall.Replace("QueryAllDeadline,", "TimeSpan.FromMilliseconds(RevitCommandService.ConnectTimeoutMs),", StringComparison.Ordinal))),
            ("the call only in a comment", InCallAll("Other();\n    // " + McpCall.ReplaceLineEndings(" "))),
            ("two constructions", InCallAll(McpCall) + InCallAll(McpCall).Replace("RevitCallAll", "RevitCallOther", StringComparison.Ordinal)),
            // P1-44: only a construction inside RevitCallAll is the call; one in another member is not counted as it.
            ("P1-44 the construction only in another member", InCallAll("new RevitServiceTransport(pipeName, RevitCommandPolicy.None, revitTransport)")
                + InCallAll(McpCall).Replace("RevitCallAll", "RevitCallOther", StringComparison.Ordinal)),
            ("P1-44 no RevitCallAll block (the construction in a field)", "static readonly object Transport = " + McpCall + ";\n"),
        };
        foreach (var (label, code) in mcpMutants)
            check(McpTransportProblems(code).Length > 0, "P1-42 MCP transport pin self-test: " + label + " is flagged", "no problem flagged");

        // Static: no source under interfaces/cli or interfaces/mcp still says the connect is not cut. Comment markers and
        // line breaks are folded into single spaces first, so a phrase wrapped over two comment lines is still found.
        string[] stale = ["connect is not cut", "connect of a page is not cut", "deadline + up to 5 s", "does not cut a page's 5 s pipe connect"];
        var staleHits = new List<string>();
        foreach (var dir in new[] { Path.Combine(root, "interfaces", "cli"), Path.Combine(root, "interfaces", "mcp") })
            foreach (var file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(part => part is "bin" or "obj")))
            {
                var folded = System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(file), @"\s*(?:\r?\n)\s*(?://+)?\s*", " ");
                folded = System.Text.RegularExpressions.Regex.Replace(folded, @"[ \t]+", " ");
                foreach (var phrase in stale)
                    if (folded.Contains(phrase, StringComparison.Ordinal)) staleHits.Add(Path.GetRelativePath(root, file).Replace('\\', '/') + ": " + phrase);
            }
        check(staleHits.Count == 0, "P1-30 static: no interfaces/cli or interfaces/mcp source says the deadline does not cut the pipe connect", string.Join("; ", staleHits));

        // The process start-up and envelope read of a refused --all run: the CLI clock starts just before paging.
        // The larger of two samples, so one fast start does not tighten the bounds below.
        var startupRuns = new[] { 0, 1 }.Select(_ => rc([Path.Combine(Path.GetDirectoryName(walls)!, "missing-envelope.json"), AbsentPipe(), "--all", Flag, "1"])).ToArray();
        check(startupRuns.All(run => run.Exit == 1 && Code(Node(run.Out)) == RevitCommandCodes.EnvelopeInvalid), "P1-30 start-up baseline: a missing envelope under --all is refused in the listing shape (2 samples)",
            string.Join(" ; ", startupRuns.Select(run => run.Out + " in " + N(run.Ms) + " ms")));
        var startupMs = startupRuns.Max(run => run.Ms);

        // In process, the real pipe transport: a 1 s deadline ends at the deadline, not after the 5 s connect.
        var inProcessWatch = Stopwatch.StartNew();
        var inProcess = RevitElementQueryPaging.All(wallsText, new Bim.Cli.RevitDeadlineTransport(AbsentPipe(), RevitCommandPolicy.None, RevitCommandService.PipeTransport,
            RevitCommandService.DefaultReadTimeout, TimeSpan.FromSeconds(1)));
        inProcessWatch.Stop();
        check(inProcess.ToJson() == AbsentExceededCli && inProcessWatch.ElapsedMilliseconds >= 900 && inProcessWatch.ElapsedMilliseconds < 2000,
            "P1-30 in process: RevitDeadlineTransport 1 s on an absent pipe is query_all_deadline_exceeded within 1 s + 1 s (connect cut to the time left)",
            inProcess.ToJson() + " in " + N(inProcessWatch.ElapsedMilliseconds) + " ms");

        // MCP all:true on the real pipe transport shares the bound.
        var server = new Bim.Mcp.McpServer(RevitCommandCatalogue.All, RevitCommandPolicy.None, null, null) { QueryAllDeadline = TimeSpan.FromSeconds(1) };
        var arguments = new JsonObject
        {
            ["pipe_name"] = AbsentPipe(), ["operation_id"] = "op-p1-30", ["document"] = new JsonObject { ["path"] = @"C:\Projects\P1-21\Model.rvt", ["unique_id"] = Uid },
            ["args"] = new JsonObject { ["category"] = "wall", ["limit"] = 1 }, ["all"] = true,
        };
        var request = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 30, ["method"] = "tools/call", ["params"] = new JsonObject { ["name"] = "revit_query_elements", ["arguments"] = arguments } };
        var mcpWatch = Stopwatch.StartNew();
        var mcpResponse = Node(server.Handle(request.ToJsonString()) ?? "");
        mcpWatch.Stop();
        var mcpText = mcpResponse?["result"]?["content"]?[0]?["text"]?.GetValue<string>();
        check(mcpText == AbsentExceededMcp && mcpResponse?["result"]?["isError"]?.GetValue<bool>() == true && mcpWatch.ElapsedMilliseconds >= 900 && mcpWatch.ElapsedMilliseconds < 2000,
            "P1-30 MCP all:true (real pipe, 1 s QueryAllDeadline) on an absent pipe is query_all_deadline_exceeded within 1 s + 1 s",
            (mcpText ?? mcpResponse?.ToJsonString() ?? "<no response>") + " in " + N(mcpWatch.ElapsedMilliseconds) + " ms");

        // The real CLI: N = 1, 2 and 5 end query_all_deadline_exceeded within N + 1 s (plus the measured start-up). At N = 5
        // the first page has just under 5 s left, so its connect is cut too: pipe_connect_timeout needs time left >= 5 s
        // at the page (N >= 6 in practice).
        foreach (var seconds in new[] { 1, 2, 5 })
        {
            var absent = rc([walls, AbsentPipe(), "--all", Flag, N(seconds)]);
            var expected = AbsentExceededCli.Replace("its 1000 ms deadline", "its " + N(seconds * 1000L) + " ms deadline", StringComparison.Ordinal);
            check(absent.Exit == 1 && absent.Out == expected && absent.Ms >= seconds * 1000L && absent.Ms < seconds * 1000L + 1000 + startupMs,
                "P1-30 revit-command --all " + Flag + " " + N(seconds) + " with no add-in listening ends query_all_deadline_exceeded within the deadline + 1 s (start-up " + N(startupMs) + " ms), not after the 5 s connect",
                "exit " + absent.Exit + " " + absent.Out + " in " + N(absent.Ms) + " ms");
        }
        // N = 7 (time left at least 5 s): the full 5 s connect, pipe_connect_timeout, byte-equal to the run without a deadline.
        var roomy = rc([walls, AbsentPipe(), "--all", Flag, "7"]);
        var roomyJson = Node(roomy.Out);
        check(roomy.Exit == 1 && Code(roomyJson) == RevitCommandCodes.PipeConnectTimeout && Pages(roomyJson) == 0 && roomy.Ms >= connectMs && roomy.Ms < 7000 + 1000 + startupMs,
            "P1-30 revit-command --all " + Flag + " 7 with no add-in listening ends pipe_connect_timeout after the full 5 s connect, within 7 s + 1 s",
            "exit " + roomy.Exit + " " + roomy.Out + " in " + N(roomy.Ms) + " ms");
        var plain = rc([walls, AbsentPipe(), "--all"]);
        check(plain.Exit == 1 && plain.Out == roomy.Out && plain.Ms >= connectMs && plain.Ms < connectMs + 1000 + startupMs,
            "P1-30 revit-command --all without " + Flag + " on an absent pipe keeps the 5 s connect (5 s to 6 s + start-up) and pipe_connect_timeout bytes (equal to the 7 s deadline run)",
            "exit " + plain.Exit + " " + plain.Out + " in " + N(plain.Ms) + " ms");
    }

    // P1-32 (section 3c): a page whose connect was cut (time left below the 5 s connect wait) is read with the time left
    // after the connect completes, not the time left measured before it. Seam: an injected connectThenRead whose connect
    // advances the injected clock, then asks the read wait (as RevitCommandService.PipeTransportWithReadAfterConnect).
    // Real pipe: an add-in that starts listening at 800 ms of a 1 s deadline accepts the page and never replies; the run
    // ends query_all_deadline_exceeded (pinned bytes) within the deadline + 300 ms (before P1-32 the read waited the 1 s
    // measured before the connect: about 1.8 s). Without a deadline the read timeout still starts after the connect.
    static void ReadAfterConnect(string wallsText, Action<bool, string, string> check)
    {
        var wire = RevitCommandProtocol.WireLine(RevitCommandProtocol.Parse(wallsText));
        const string SeamPipe = "bim-agentic-os-2025-3232";
        var single = new[] { 3100L };
        var clock = TimeSpan.Zero;
        var sent = 0;
        var calls = new List<string>();
        string Label(TimeSpan t) => N((long)t.TotalMilliseconds);
        // The connect takes `connect` on the clock (over its wait it times out at the wait), then the read wait is asked;
        // a zero wait sends nothing; the reply line completes `reply` after the send (null: never), kept at the wait.
        Func<string, string, string?> Fake(TimeSpan wait, Func<TimeSpan> readAfter, TimeSpan connect, TimeSpan? reply) => (_, line) =>
        {
            if (connect > wait) { clock += wait; calls.Add("connect " + Label(wait) + " timed out"); throw new TimeoutException(); }
            clock += connect;
            var read = readAfter();
            calls.Add("connect " + Label(wait) + " took " + Label(connect) + " read " + Label(read));
            if (read <= TimeSpan.Zero) throw new RevitPipeReadTimeoutException(TimeSpan.Zero);
            sent++;
            if (reply is not { } due || due > read) { clock += read; throw new RevitPipeReadTimeoutException(read); }
            clock += due;
            return PageReply(line, single);
        };
        string Listing(TimeSpan readWait, TimeSpan limit, TimeSpan connect, TimeSpan? reply)
        {
            clock = TimeSpan.Zero; sent = 0; calls.Clear();
            var seam = new Bim.Cli.RevitDeadlineTransport(SeamPipe, RevitCommandPolicy.None, (_, _) => throw new InvalidOperationException("uncut transport used"), readWait, limit,
                () => clock, connectThenRead: (wait, readAfter) => Fake(wait, readAfter, connect, reply));
            return RevitElementQueryPaging.All(wallsText, seam).ToJson();
        }
        string Calls() => " sent " + N(sent) + " clock " + Label(clock) + " calls " + string.Join(",", calls);
        var singleExpected = RevitElementQueryPaging.All(wallsText, new RevitServiceTransport(SeamPipe, RevitCommandPolicy.None, (_, line) => PageReply(line, single))).ToJson();
        var second = TimeSpan.FromSeconds(1);
        var halfHour = TimeSpan.FromMinutes(30);
        static TimeSpan Ms(long value) => TimeSpan.FromMilliseconds(value);

        var lateAccept = Listing(halfHour, second, Ms(800), null);
        check(lateAccept == RaceExceededAt(1000, 0) && sent == 1 && clock == second && calls.SequenceEqual(new[] { "connect 1000 took 800 read 200" }),
            "P1-32 seam: a connect taking 800 ms of a 1 s deadline leaves a 200 ms read; a page never answered ends query_all_deadline_exceeded at the deadline", lateAccept + Calls());
        var atDeadline = Listing(halfHour, second, second, null);
        check(atDeadline == RaceExceededAt(1000, 0) && sent == 0 && clock == second && calls.SequenceEqual(new[] { "connect 1000 took 1000 read 0" }),
            "P1-32 seam: a connect completing exactly at the deadline leaves no read: the page is not sent and is query_all_deadline_exceeded", atDeadline + Calls());
        // Under 1 ms left once connected (here 1 tick) counts as no time left: not sent, query_all_deadline_exceeded.
        var tick = TimeSpan.FromTicks(1);
        var subMillisecond = Listing(halfHour, second, second - tick, null);
        check(subMillisecond == RaceExceededAt(1000, 0) && sent == 0 && clock == second - tick && calls.SequenceEqual(new[] { "connect 1000 took 999 read 0" }),
            "P1-32 seam: a connect leaving under 1 ms (1 tick) of the deadline counts as no time left: the page is not sent and is query_all_deadline_exceeded",
            subMillisecond + Calls());
        var timedOut = Listing(halfHour, second, Ms(1200), null);
        check(timedOut == RaceExceededAt(1000, 0) && sent == 0 && clock == second && calls.SequenceEqual(new[] { "connect 1000 timed out" }),
            "P1-32 seam: a connect over the time left still times out at the deadline (query_all_deadline_exceeded)", timedOut + Calls());
        var replied = Listing(halfHour, second, Ms(800), Ms(200));
        check(replied == singleExpected && sent == 1 && clock == second,
            "P1-32 seam: after an 800 ms connect a reply completing exactly at the 1 s deadline is kept (succeeded, byte-equal)", replied + Calls());
        var repliedLate = Listing(halfHour, second, Ms(800), Ms(200) + tick);
        check(repliedLate == RaceExceededAt(1000, 0) && sent == 1 && clock == second,
            "P1-32 seam: after an 800 ms connect a reply one tick after the deadline is query_all_deadline_exceeded", repliedLate + Calls());
        // A 2 s read timeout under a 4 s deadline: uncut before the connect; cut by a 3 s connect, not by a 1 s one.
        var cutByConnect = Listing(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(3), null);
        check(cutByConnect == RaceExceededAt(4000, 0) && sent == 1 && clock == TimeSpan.FromSeconds(4) && calls.SequenceEqual(new[] { "connect 4000 took 3000 read 1000" }),
            "P1-32 seam: a 3 s connect under a 4 s deadline cuts the 2 s read to the 1 s left; never answered, it is query_all_deadline_exceeded at the deadline (was pipe_read_timeout at 5 s)",
            cutByConnect + Calls());
        var keptRead = Listing(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), second, null);
        var keptReadNode = Node(keptRead);
        check(Code(keptReadNode) == RevitCommandCodes.PipeReadTimeout && keptReadNode?["detail"]?.GetValue<string>() == RaceReadDetail.Replace("30000 ms", "2000 ms", StringComparison.Ordinal)
            && Pages(keptReadNode) == 0 && sent == 1 && clock == TimeSpan.FromSeconds(3) && calls.SequenceEqual(new[] { "connect 4000 took 1000 read 2000" }),
            "P1-32 seam: a 1 s connect under a 4 s deadline keeps the 2 s read (3 s left), and its pipe_read_timeout passes through", keptRead + Calls());

        // Core: PipeTransportWithReadAfterConnect checks its arguments when made; a zero read wait after the connect
        // writes nothing (the listening add-in reads end of stream) and throws RevitPipeReadTimeoutException(0).
        static Exception? Thrown(Action call) { try { call(); return null; } catch (Exception error) { return error; } }
        check(Thrown(() => RevitCommandService.PipeTransportWithReadAfterConnect(TimeSpan.Zero, () => TimeSpan.FromSeconds(1))) is ArgumentOutOfRangeException
            && Thrown(() => RevitCommandService.PipeTransportWithReadAfterConnect(TimeSpan.FromMilliseconds(5001), () => TimeSpan.FromSeconds(1))) is ArgumentOutOfRangeException
            && Thrown(() => RevitCommandService.PipeTransportWithReadAfterConnect(TimeSpan.FromSeconds(5), null!)) is ArgumentNullException,
            "P1-32 PipeTransportWithReadAfterConnect refuses a zero or over-5 s connect timeout and a null read wait when made", "");
        var zeroPipe = AbsentPipe();
        using (var listening = new LateAddIn(zeroPipe, Stopwatch.StartNew(), TimeSpan.Zero))
        {
            var zero = Thrown(() => RevitCommandService.PipeTransportWithReadAfterConnect(TimeSpan.FromSeconds(5), () => TimeSpan.Zero)(zeroPipe, wire));
            _ = listening.WaitServed();
            check(zero is RevitPipeReadTimeoutException { Timeout.Ticks: 0 } && listening.ConnectedAt is not null && listening.Line is null,
                "P1-32 real pipe: a read wait of zero once connected sends nothing and throws RevitPipeReadTimeoutException(0)", (zero?.GetType().Name ?? "<none>") + "; " + listening.Describe());
        }
        // No deadline: the read timeout still starts once connected (a 300 ms connect, then the full 500 ms read).
        var plainPipe = AbsentPipe();
        var plainWatch = Stopwatch.StartNew();
        using (var slowListen = new LateAddIn(plainPipe, plainWatch, Ms(300)))
        {
            var plain = Thrown(() => RevitCommandService.PipeTransportWithReadTimeout(Ms(500))(plainPipe, wire));
            var took = plainWatch.Elapsed;
            var plainServed = slowListen.WaitServed();
            // The read timeout itself is the exception's (500 ms) and the accept is after the 300 ms listen; the wall-clock
            // floor is loose (750 ms) so a coarse Windows timer tick cannot fail it.
            check(plain is RevitPipeReadTimeoutException { Timeout.TotalMilliseconds: 500 } && slowListen.ConnectedAt is { } plainConnected && plainConnected >= Ms(300)
                && took >= Ms(750) && took < TimeSpan.FromSeconds(3) && plainServed && slowListen.Line == wire,
                "P1-32 no deadline: a connect accepted after 300 ms is followed by the full 500 ms read timeout (unchanged)", (plain?.GetType().Name ?? "<none>") + " in " + Label(took) + " ms; " + slowListen.Describe());
        }

        // Real pipe, 1 s deadline, add-in listening from 800 ms and never replying.
        var deadline = TimeSpan.FromSeconds(1);
        var listenAt = TimeSpan.FromMilliseconds(800);
        var pipe = AbsentPipe();
        var watch = Stopwatch.StartNew();
        using var addIn = new LateAddIn(pipe, watch, listenAt);
        var transport = new Bim.Cli.RevitDeadlineTransport(pipe, RevitCommandPolicy.None, RevitCommandService.PipeTransport, RevitCommandService.DefaultReadTimeout, deadline,
            () => watch.Elapsed);
        var listing = RevitElementQueryPaging.All(wallsText, transport).ToJson();
        var ended = watch.Elapsed;
        var served = addIn.WaitServed();
        var detail = listing + " in " + N((long)ended.TotalMilliseconds) + " ms; " + addIn.Describe();
        check(served && addIn.Line == wire && addIn.ConnectedAt is { } connectedAt && connectedAt >= listenAt && connectedAt < deadline,
            "P1-32 real pipe: an add-in listening from 800 ms of a 1 s deadline accepts the page before the deadline and receives its exact wire line", detail);
        check(listing == AbsentExceededCli && ended >= TimeSpan.FromMilliseconds(900) && ended < deadline + TimeSpan.FromMilliseconds(300),
            "P1-32 real pipe: that add-in never replies and the run ends query_all_deadline_exceeded within the deadline + 300 ms (read cut to the time left after the connect)", detail);
    }

    // P1-34 (section 3d): a page whose time left is at least the 5 s connect wait (connect not cut) on the default
    // transports goes through connectThenRead with the full 5 s connect wait, its read timeout asked once connected:
    // min(configured read timeout, time left then), cut (its pipe_read_timeout reported as the deadline) only when the
    // time left is the smaller. Seam: an injected connectThenRead whose connect advances the injected clock (P1-36: the
    // one page seam; the P1-21..P1-31 fakes above reach it through the Legacy adapter).
    // Real pipe: an add-in listening from 4 s of a 6 s deadline accepts the page and never replies; the run ends
    // query_all_deadline_exceeded (pinned bytes) within the deadline + 300 ms (before P1-34 the read waited the 6 s left
    // measured before the connect: about 10 s).
    static void UncutConnectRead(string wallsText, long[] model, Action<bool, string, string> check)
    {
        var wire = RevitCommandProtocol.WireLine(RevitCommandProtocol.Parse(wallsText));
        const string SeamPipe = "bim-agentic-os-2025-3434";
        var single = new[] { 3100L };
        var clock = TimeSpan.Zero;
        var sent = 0;
        var calls = new List<string>();
        string Label(TimeSpan t) => N((long)t.TotalMilliseconds);
        static TimeSpan Ms(long value) => TimeSpan.FromMilliseconds(value);
        // As ReadAfterConnect's fake: the connect takes `connect` (over its wait it times out at the wait), then the read
        // wait is asked; a zero wait sends nothing; the reply completes `reply` after the send (null: never), kept at the wait.
        Func<string, string, string?> Fake(TimeSpan wait, Func<TimeSpan> readAfter, TimeSpan connect, TimeSpan? reply, long[] rows) => (_, line) =>
        {
            if (connect > wait) { clock += wait; calls.Add("connect " + Label(wait) + " timed out"); throw new TimeoutException(); }
            clock += connect;
            var read = readAfter();
            calls.Add("connect " + Label(wait) + " took " + Label(connect) + " read " + Label(read));
            if (read <= TimeSpan.Zero) throw new RevitPipeReadTimeoutException(TimeSpan.Zero);
            sent++;
            if (reply is not { } due || due > read) { clock += read; throw new RevitPipeReadTimeoutException(read); }
            clock += due;
            return PageReply(line, rows);
        };
        string Listing(TimeSpan readWait, TimeSpan limit, TimeSpan connect, TimeSpan? reply, long[]? rows = null, bool cutReads = true)
        {
            clock = TimeSpan.Zero; sent = 0; calls.Clear();
            var seam = new Bim.Cli.RevitDeadlineTransport(SeamPipe, RevitCommandPolicy.None, (_, line) =>
                {
                    calls.Add("transport");
                    sent++;
                    clock += connect + (reply ?? TimeSpan.Zero);
                    return PageReply(line, rows ?? single);
                }, readWait, limit, () => clock, cutReads: cutReads,
                connectThenRead: (wait, readAfter) => Fake(wait, readAfter, connect, reply, rows ?? single));
            try { return RevitElementQueryPaging.All(wallsText, seam).ToJson(); }
            catch (Exception error) { return "<threw " + error.GetType().Name + ": " + error.Message + ">"; }
        }
        string Calls() => " sent " + N(sent) + " clock " + Label(clock) + " calls " + string.Join(",", calls);
        var singleExpected = RevitElementQueryPaging.All(wallsText, new RevitServiceTransport(SeamPipe, RevitCommandPolicy.None, (_, line) => PageReply(line, single))).ToJson();
        var allExpected = RevitElementQueryPaging.All(wallsText, new RevitServiceTransport(SeamPipe, RevitCommandPolicy.None, (_, line) => PageReply(line, model))).ToJson();
        var halfHour = TimeSpan.FromMinutes(30);
        var six = TimeSpan.FromSeconds(6);
        var tick = TimeSpan.FromTicks(1);

        var lateAccept = Listing(halfHour, six, Ms(4000), null);
        check(lateAccept == RaceExceededAt(6000, 0) && sent == 1 && clock == six && calls.SequenceEqual(new[] { "connect 5000 took 4000 read 2000" }),
            "P1-34 seam: a 4 s connect of a 6 s deadline (full 5 s connect wait) leaves a 2 s read; a page never answered ends query_all_deadline_exceeded at the deadline", lateAccept + Calls());
        var replied = Listing(halfHour, six, Ms(4000), Ms(2000));
        check(replied == singleExpected && sent == 1 && clock == six && calls.SequenceEqual(new[] { "connect 5000 took 4000 read 2000" }),
            "P1-34 seam: after a 4 s connect a reply completing exactly at the 6 s deadline is kept (succeeded, byte-equal)", replied + Calls());
        var repliedLate = Listing(halfHour, six, Ms(4000), Ms(2000) + tick);
        check(repliedLate == RaceExceededAt(6000, 0) && sent == 1 && clock == six,
            "P1-34 seam: after a 4 s connect a reply one tick after the 6 s deadline is query_all_deadline_exceeded", repliedLate + Calls());
        // A 3 s read timeout under a 6 s deadline: uncut before the connect, cut by a 4 s connect to the 2 s left.
        var cutByConnect = Listing(TimeSpan.FromSeconds(3), six, Ms(4000), null);
        check(cutByConnect == RaceExceededAt(6000, 0) && sent == 1 && clock == six && calls.SequenceEqual(new[] { "connect 5000 took 4000 read 2000" }),
            "P1-34 seam: a 4 s connect under a 6 s deadline cuts the 3 s read to the 2 s left; never answered, it is query_all_deadline_exceeded at the deadline", cutByConnect + Calls());
        // A 2 s read timeout under a 10 s deadline: a 4 s connect leaves 6 s, so the configured 2 s read is kept.
        var keptRead = Listing(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(10), Ms(4000), null);
        var keptReadNode = Node(keptRead);
        check(Code(keptReadNode) == RevitCommandCodes.PipeReadTimeout && keptReadNode?["detail"]?.GetValue<string>() == RaceReadDetail.Replace("30000 ms", "2000 ms", StringComparison.Ordinal)
            && Pages(keptReadNode) == 0 && sent == 1 && clock == TimeSpan.FromSeconds(6) && calls.SequenceEqual(new[] { "connect 5000 took 4000 read 2000" }),
            "P1-34 seam: a 4 s connect under a 10 s deadline keeps the configured 2 s read (min of 2 s and 6 s left), and its pipe_read_timeout passes through", keptRead + Calls());
        // Exactly 5 s left: the connect keeps its full 5 s wait; one taking all of it leaves no read (not sent).
        var five = TimeSpan.FromSeconds(5);
        var connectAll = Listing(halfHour, five, five, null);
        check(connectAll == RaceExceededAt(5000, 0) && sent == 0 && clock == five && calls.SequenceEqual(new[] { "connect 5000 took 5000 read 0" }),
            "P1-34 seam: with exactly 5 s left a connect taking the full 5 s leaves no read: not sent, query_all_deadline_exceeded", connectAll + Calls());
        // An uncut connect that times out (7 s deadline, add-in absent) is still pipe_connect_timeout (P1-30, unchanged).
        var connectTimeout = Listing(halfHour, TimeSpan.FromSeconds(7), Ms(6000), null);
        check(Code(Node(connectTimeout)) == RevitCommandCodes.PipeConnectTimeout && sent == 0 && clock == five && calls.SequenceEqual(new[] { "connect 5000 timed out" }),
            "P1-34 seam: an uncut 5 s connect that times out under a 7 s deadline stays pipe_connect_timeout (not the deadline)", connectTimeout + Calls());
        // A roomy deadline: every page connects with 5 s and reads the configured 30 s; byte-equal to RevitServiceTransport.
        var roomy = Listing(TimeSpan.FromSeconds(30), TimeSpan.FromHours(1), Ms(10), Ms(20), model);
        check(roomy == allExpected && sent == 23 && calls.Count == 23 && calls.All(call => call == "connect 5000 took 10 read 30000"),
            "P1-34 seam: within a 1 h deadline every page connects with the 5 s wait and reads the configured 30 s; the listing is byte-equal to RevitServiceTransport paging",
            (roomy.Length > 300 ? roomy[..300] : roomy) + Calls());
        // cutReads false (MCP on an injected transport) never measures: the configured transport serves every page.
        var uncut = Listing(halfHour, TimeSpan.FromHours(1), Ms(4000), Ms(10));
        var uncutFalse = Listing(halfHour, TimeSpan.FromHours(1), Ms(4000), Ms(10), cutReads: false);
        check(uncutFalse == singleExpected && sent == 1 && calls.SequenceEqual(new[] { "transport" }) && uncut == singleExpected,
            "P1-34 seam: cutReads false keeps the configured transport for a page with time left (nothing measured)", uncutFalse + Calls());
        // The cut decision of a measured page is made only once connected (readAfter): a connect that throws before asking
        // leaves the page uncut, so its failure passes through even though the 30 min read is above the 6 s left.
        string Throwing(Exception error)
        {
            calls.Clear();
            var seam = new Bim.Cli.RevitDeadlineTransport(SeamPipe, RevitCommandPolicy.None, (_, _) => { calls.Add("transport"); throw error; }, halfHour, six, () => TimeSpan.Zero,
                connectThenRead: (wait, _) => (_, _) => { calls.Add("connect " + Label(wait) + " threw"); throw error; });
            return RevitElementQueryPaging.All(wallsText, seam).ToJson();
        }
        var connectIo = Throwing(new IOException("broken pipe"));
        check(Code(Node(connectIo)) == RevitCommandCodes.PipeIoError && calls.SequenceEqual(new[] { "connect 5000 threw" }),
            "P1-34 seam: a measured page whose connect fails with an IOException stays pipe_io_error", connectIo + " calls " + string.Join(",", calls));
        var connectRead = Throwing(new RevitPipeReadTimeoutException(halfHour));
        var connectReadNode = Node(connectRead);
        check(Code(connectReadNode) == RevitCommandCodes.PipeReadTimeout && connectReadNode?["detail"]?.GetValue<string>() == RaceReadDetail.Replace("30000 ms", "1800000 ms", StringComparison.Ordinal)
            && calls.SequenceEqual(new[] { "connect 5000 threw" }),
            "P1-34 seam: a measured page that throws pipe_read_timeout before asking its read wait is not cut (the cut flag is reset until connected): it passes through, not the deadline",
            connectRead + " calls " + string.Join(",", calls));

        // Real pipe, 6 s deadline (time left at least 5 s: the connect is not cut), add-in listening from 4 s, never replying.
        var deadline = six;
        var listenAt = TimeSpan.FromSeconds(4);
        var pipe = AbsentPipe();
        var watch = Stopwatch.StartNew();
        using var addIn = new LateAddIn(pipe, watch, listenAt);
        var transport = new Bim.Cli.RevitDeadlineTransport(pipe, RevitCommandPolicy.None, RevitCommandService.PipeTransport, RevitCommandService.DefaultReadTimeout, deadline,
            () => watch.Elapsed);
        var listing = RevitElementQueryPaging.All(wallsText, transport).ToJson();
        var ended = watch.Elapsed;
        var served = addIn.WaitServed();
        var expected = AbsentExceededCli.Replace("its 1000 ms deadline", "its 6000 ms deadline", StringComparison.Ordinal);
        var detail = listing + " in " + N((long)ended.TotalMilliseconds) + " ms (ended - deadline " + N((long)(ended - deadline).TotalMilliseconds) + " ms, window [5900, 6300) ms); " + addIn.Describe();
        check(served && addIn.Line == wire && addIn.ConnectedAt is { } connectedAt && connectedAt >= listenAt && connectedAt < deadline,
            "P1-34 real pipe: an add-in listening from 4 s of a 6 s deadline accepts the page within the uncut 5 s connect and receives its exact wire line", detail);
        check(listing == expected && ended >= TimeSpan.FromMilliseconds(5900) && ended < deadline + TimeSpan.FromMilliseconds(300),
            "P1-34 real pipe: that add-in never replies and the run ends query_all_deadline_exceeded within the deadline + 300 ms (read cut to the time left after the connect)", detail);
    }

    // A same-user pipe server that starts listening only when `clock` reaches `listenAt`, on its own thread (no thread
    // pool latency), accepts one connection, reads one request line and never replies: the pipe stays open until disposed.
    sealed class LateAddIn : IDisposable
    {
        readonly ManualResetEventSlim served = new();
        readonly ManualResetEventSlim release = new();
        readonly Thread thread;

        public LateAddIn(string name, Stopwatch clock, TimeSpan listenAt)
        {
            thread = new Thread(() =>
            {
                try
                {
                    while (clock.Elapsed < listenAt) Thread.Sleep(1);
                    using var server = new System.IO.Pipes.NamedPipeServerStream(name, System.IO.Pipes.PipeDirection.InOut, 1,
                        System.IO.Pipes.PipeTransmissionMode.Byte, System.IO.Pipes.PipeOptions.None);
                    ListeningAt = clock.Elapsed;
                    server.WaitForConnection();
                    ConnectedAt = clock.Elapsed;
                    using var reader = new StreamReader(server, new UTF8Encoding(false), false, 4096, leaveOpen: true);
                    Line = reader.ReadLine();
                    served.Set();
                    release.Wait(TimeSpan.FromSeconds(30));
                }
                catch (Exception error) { Error = error.GetType().Name + ": " + error.Message; }
                finally { served.Set(); }
            }) { IsBackground = true };
            thread.Start();
        }

        public TimeSpan? ListeningAt { get; private set; }
        public TimeSpan? ConnectedAt { get; private set; }
        public string? Line { get; private set; }
        public string? Error { get; private set; }

        public bool WaitServed() => served.Wait(TimeSpan.FromSeconds(10)) && Error is null;

        public string Describe() => "listening " + (ListeningAt is { } l ? N((long)l.TotalMilliseconds) + " ms" : "never")
            + ", connected " + (ConnectedAt is { } c ? N((long)c.TotalMilliseconds) + " ms" : "never")
            + ", line " + (Line ?? "<none>") + (Error is null ? "" : ", error " + Error);

        public void Dispose()
        {
            release.Set();
            if (!thread.Join(TimeSpan.FromSeconds(10))) return;
            served.Dispose();
            release.Dispose();
        }
    }
}
