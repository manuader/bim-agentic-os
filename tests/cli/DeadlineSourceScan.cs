using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

// P1-44: the one copy of the deadline static pins' source helpers, compiled by tests/cli (Bim.Cli.Tests, default items)
// and linked by tests/mcp (Bim.Mcp.Tests.csproj): StripCode and MemberBody (P1-39, P1-41, P1-43; moved unchanged from
// tests/cli/RevitCommandDeadlineTests.cs), CommentsBlanked (P1-44), and the parsed argument list of a
// `new RevitDeadlineTransport(` construction (P1-40, P1-42): split at depth 0 and mapped onto the constructor's
// parameters as C# does. RevitCommandDeadlineTests (sections 2g, 2i, 3a) and the tests/mcp RevitCallAll pin call it.
// P1-45: CodeMask (comments and literals blanked at their positions) and MemberBody(raw: true), for a pin that reads
// the source as written instead of StripCode output. P1-47: the raw path skips a signature with any character (not only
// the first) in a comment or literal. P1-49: read from the mask marks (CodeMarks), so a masked space or newline counts.
// P1-51: CodeMask's blanked text and those marks come from one StripCodeInto pass (MaskPass), counted by MaskPasses.
internal static class DeadlineSourceScan
{
    // P1-39: the one comment and literal strip of the static pins (2g, 2h, 2i; it replaces P1-36's StripComments and
    // P1-37's StripCommentsAndLiterals). Comments are blanked and every literal is reduced to its quotes, newlines kept:
    // regular, verbatim (@"..", @$, $@), raw ("""..""", any quote run and $ count) and char literals. The holes of an
    // interpolated literal are code and are kept, with any nested literal, comment or brace read the same way, so a
    // // or a quote inside a hole neither starts a comment nor ends the literal; a format text (':' at hole depth 0) is
    // literal text. P1-41: '::' (the global:: alias qualifier) is code, never a format colon (P1-55 stated limit: C# reads
    // its first ':' as the format colon; see FormatClauseSelfTests). P1-55: a raw hole's format clause that holds a quote
    // leaves the hole unclosed (C# CS8076), so the rest of the source is literal text.
    internal static string StripCode(string source)
    {
        var text = new StringBuilder(source.Length);
        var i = 0;
        StripCodeInto(source, ref i, text, 0, null, null);
        return text.ToString();
    }

    // P1-44: source with only its comments blanked (each comment character a space, newlines kept), literals and code
    // unchanged at their positions: for pins that read literal text or need to tell a comment line from literal text.
    internal static string CommentsBlanked(string source) => Blanked(source, comments: true, literals: false);

    // P1-45: the source with its comments AND every literal — its delimiters, its text, an interpolation hole's braces
    // and the format text after a hole's ':' — blanked the same way, every other character left at its own position,
    // the code inside a hole included, so the result has the source's length. MemberBody(raw: true) counts brackets on
    // it, where a bracket inside a string or char literal (or a comment) is not one of the code's.
    internal static string CodeMask(string source) => Blanked(source, comments: true, literals: true);

    // P1-51: every comment/literal marking pass over a source (MaskPass), counted per thread, so a self-test can pin how
    // many passes one MemberBody(raw: true) costs (one).
    // P1-53: it counts every MaskPass on the thread, the CommentsBlanked and CodeMask callers' too (one each), not only
    // MemberBody's; so the difference around one call is that call's passes only when no other mask call runs between
    // the two reads on this thread (pinned: CodeMask 1, CommentsBlanked 1, raw MemberBody then CodeMask 2, StripCode 0).
    [ThreadStatic] static int maskPasses;
    internal static int MaskPasses => maskPasses;

    static string Blanked(string source, bool comments, bool literals) => MaskPass(source, comments, literals).Text;

    // P1-51: the one StripCodeInto pass behind Blanked and the mask marks: the marked positions (P1-49 CodeMarks when both
    // comments and literals are marked) and the source with each marked character but a newline blanked to a space.
    static (string Text, bool[] Marks) MaskPass(string source, bool comments, bool literals)
    {
        maskPasses++;
        var marks = new bool[source.Length];
        var i = 0;
        StripCodeInto(source, ref i, new StringBuilder(source.Length), 0, comments ? marks : null, literals ? marks : null);
        var text = source.ToCharArray();
        for (var k = 0; k < text.Length; k++) if (marks[k] && text[k] != '\n') text[k] = ' ';
        return (new string(text), marks);
    }

    // Copies code from s[i..] into text. holeBraces > 0: inside an interpolation hole, returns past the run of holeBraces
    // '}' that closes it at depth 0 (the caller writes the hole's braces). P1-44: comments, when given, marks the source
    // positions of every comment (CommentsBlanked). P1-45: literals, when given, marks the positions of every literal —
    // delimiters, text, a hole's braces and a hole's format text — and never those of the code inside a hole (CodeMask).
    // P1-55: rawHole when the hole is a raw literal's: a quote in its format clause leaves it unclosed (to the end of s).
    static void StripCodeInto(string s, ref int i, StringBuilder text, int holeBraces, bool[]? comments, bool[]? literals, bool rawHole = false)
    {
        var depth = 0;
        void Blank(int from, int to) { for (var k = from; k < to && k < s.Length; k++) if (s[k] == '\n') text.Append('\n'); }
        void Mark(bool[]? marks, int from, int to) { if (marks is not null) for (var k = from; k < to && k < s.Length; k++) marks[k] = true; }
        void Hole(ref int pos, int braces, bool raw)
        {
            text.Append('{');
            StripCodeInto(s, ref pos, text, braces, comments, literals, raw);
            text.Append('}');
        }
        while (i < s.Length)
        {
            var c = s[i];
            var next = i + 1 < s.Length ? s[i + 1] : '\0';
            if (c == '/' && next == '/') { var from = i; while (i < s.Length && s[i] != '\n') i++; Mark(comments, from, i); continue; }
            if (c == '/' && next == '*')
            {
                var end = s.IndexOf("*/", i + 2, StringComparison.Ordinal);
                var stop = end < 0 ? s.Length : end + 2;
                Blank(i, stop);
                Mark(comments, i, stop);
                text.Append(' ');
                i = stop;
                continue;
            }
            if (c == '\'')
            {
                var p = i + 1;
                while (p < s.Length && s[p] != '\'' && s[p] != '\n') p += s[p] == '\\' ? 2 : 1;
                text.Append("''");
                var stop = Math.Min(s.Length, p + 1);
                Mark(literals, i, stop);
                i = stop;
                continue;
            }
            var at = i;
            var dollars = 0;
            var verbatim = false;
            while (at < s.Length && (s[at] == '$' || s[at] == '@')) { if (s[at] == '$') dollars++; else verbatim = true; at++; }
            if (at < s.Length && s[at] == '"')
            {
                var quotes = 0;
                while (!verbatim && at + quotes < s.Length && s[at + quotes] == '"') quotes++;
                text.Append('"');
                var p = quotes >= 3 ? at + quotes : quotes == 2 ? at + 2 : at + 1;
                Mark(literals, i, p);
                if (quotes >= 3)
                {
                    while (p < s.Length)
                    {
                        if (s[p] == '"')
                        {
                            var run = 0;
                            while (p + run < s.Length && s[p + run] == '"') run++;
                            Mark(literals, p, p + run);
                            p += run;
                            if (run >= quotes) break;
                            continue;
                        }
                        if (dollars > 0 && s[p] == '{')
                        {
                            var run = 0;
                            while (p + run < s.Length && s[p + run] == '{') run++;
                            Mark(literals, p, p + run);
                            p += run;
                            if (run >= dollars) Hole(ref p, dollars, true);
                            continue;
                        }
                        if (s[p] == '\n') text.Append('\n');
                        Mark(literals, p, p + 1);
                        p++;
                    }
                }
                else if (quotes <= 1)
                {
                    while (p < s.Length)
                    {
                        var d = s[p];
                        var after = p + 1 < s.Length ? s[p + 1] : '\0';
                        if (d == '"')
                        {
                            if (verbatim && after == '"') { Mark(literals, p, p + 2); p += 2; continue; }
                            Mark(literals, p, p + 1);
                            p++;
                            break;
                        }
                        if (!verbatim && d == '\\') { Mark(literals, p, p + 2); p += 2; continue; }
                        if (!verbatim && d == '\n') break;
                        if (dollars > 0 && (d == '{' || d == '}') && after == d) { Mark(literals, p, p + 2); p += 2; continue; }
                        if (dollars > 0 && d == '{') { Mark(literals, p, p + 1); p++; Hole(ref p, 1, false); continue; }
                        if (d == '\n') text.Append('\n');
                        Mark(literals, p, p + 1);
                        p++;
                    }
                }
                text.Append('"');
                i = Math.Min(s.Length, p);
                continue;
            }
            if (holeBraces > 0)
            {
                if (c is '(' or '[' or '{') depth++;
                else if (c is ')' or ']') depth--;
                else if (c == '}')
                {
                    if (depth == 0) { Mark(literals, i, i + holeBraces); i = Math.Min(s.Length, i + holeBraces); return; }
                    depth--;
                }
                else if (c == ':' && depth == 0 && next != ':' && (i == 0 || s[i - 1] != ':'))
                {
                    var from = i;
                    while (i < s.Length && s[i] != '}' && s[i] != '\n' && !(rawHole && s[i] == '"')) i++;
                    if (rawHole && i < s.Length && s[i] == '"')
                    {
                        // P1-55: C# CS8076, the hole is unclosed: the rest of the source is literal text, newlines kept.
                        // P1-61: Hole then appends a '}' and the literal its '"', neither in the source;
                        // see the synthetic tail statement (P1-58) above FormatClauseSelfTests.
                        Blank(from, s.Length);
                        Mark(literals, from, s.Length);
                        i = s.Length;
                        return;
                    }
                    Mark(literals, from, i);
                    continue;
                }
            }
            text.Append(c);
            i++;
        }
    }

    // P1-39: the body of the first member whose code (StripCode output) starts with signature, from the signature through
    // its matching closing brace (brace depth, not indentation); null if absent or unclosed. P1-41: null too when a ';' or
    // '=>' comes before the first '{' (an abstract or expression-bodied member has no block of its own).
    // P1-43: the head is read at bracket depth 0 only: a ';', '=>' or '{' inside the parameter list or an attribute
    // (inside '(' .. ')' or '[' .. ']') is not the member's own end, arrow or block.
    // P1-45: `code` is StripCode output by default — there every literal is "" or an interpolated literal's
    // "{hole code}", whose brackets are that code's and are counted. `raw: true` reads the source as written: the
    // brackets are counted on CodeMask(code), so one inside a string or char literal (a parameter attribute like
    // [Note(")")], a default value) or inside a comment is not the code's, and a signature named in a comment or a
    // literal is not the member. The two cannot be one path: StripCode drops the '$' of an interpolated literal, so
    // its hole would read as literal text. A stray ')' or ']' never takes the bracket depth below 0.
    internal static string? MemberBody(string code, string signature, bool raw = false)
    {
        // P1-51: the mask and its marks (the P1-49 CodeMarks: the positions CodeMask blanks, newlines included) come from
        // one MaskPass, not one StripCodeInto pass each.
        (string Text, bool[]? Marks) mask = raw ? MaskPass(code, comments: true, literals: true) : (code, null);
        var (scan, marks) = mask;
        var start = code.IndexOf(signature, StringComparison.Ordinal);
        // P1-47: every character of the signature must be code (unmasked), not only the first. P1-49: read from the mask
        // marks, not the blanked text, where a masked space or newline is the same character as the code's.
        bool Masked(int from) { for (var k = from; k < from + signature.Length; k++) if (marks![k]) return true; return false; }
        while (raw && start >= 0 && Masked(start)) start = code.IndexOf(signature, start + 1, StringComparison.Ordinal);
        if (start < 0) return null;
        var nested = 0;
        for (var k = start; k < scan.Length; k++)
        {
            var c = scan[k];
            if (c is '(' or '[') nested++;
            else if (c is ')' or ']') { if (nested > 0) nested--; }
            else if (nested > 0) continue;
            else if (c == ';' || (c == '=' && k + 1 < scan.Length && scan[k + 1] == '>')) return null;
            else if (c == '{')
            {
                var depth = 0;
                for (var end = k; end < scan.Length; end++)
                {
                    if (scan[end] == '{') depth++;
                    else if (scan[end] == '}' && --depth == 0) return code[start..(end + 1)];
                }
                return null;
            }
        }
        return null;
    }

    // P1-48: the source lines of the member MemberBody(StripCode(source), signature) finds, read from
    // CommentsBlanked(source): comments blanked, literal text and code kept, line endings made "\n". StripCode keeps the
    // source's newlines, so the stripped member's lines are the source's lines (from its signature's line through its
    // closing brace's line, whole lines). "" when there is no block body. The one line mapping of the tests/mcp p122 and
    // p123 pins.
    internal static string MemberLines(string source, string signature)
    {
        var raw = source.ReplaceLineEndings("\n");
        var stripped = StripCode(raw);
        var member = MemberBody(stripped, signature);
        if (member is null) return "";
        var first = stripped[..stripped.IndexOf(signature, StringComparison.Ordinal)].Count(c => c == '\n');
        return string.Join("\n", CommentsBlanked(raw).Split('\n').Skip(first).Take(member.Count(c => c == '\n') + 1));
    }

    // P1-40/P1-42: a `new [global::][Bim.Cli.]RevitDeadlineTransport(` construction in stripped code.
    internal const string ConstructionPattern = @"\bnew\s+(?:global\s*::\s*)?(?:Bim\s*\.\s*Cli\s*\.\s*)?RevitDeadlineTransport\s*\(";

    // The top-level arguments of the call whose '(' ends just before code[from]; null if it is not closed.
    internal static string[]? ArgumentsAt(string code, int from)
    {
        var arguments = new List<string>();
        var depth = 0;
        for (var i = from; i < code.Length; i++)
        {
            var c = code[i];
            if (c is '(' or '[' or '{') depth++;
            else if (c is ')' or ']' or '}')
            {
                if (depth-- > 0) continue;
                arguments.Add(code[from..i].Trim());
                return arguments.ToArray();
            }
            else if (c == ',' && depth == 0) { arguments.Add(code[from..i].Trim()); from = i + 1; }
        }
        return null;
    }

    // P1-40: every construction in stripped code (StripCode output: a '//' inside a literal is no comment), its arguments
    // by parameter name (positional by position, named by name), whitespace removed; Map null with the Reason for a call
    // that cannot be mapped.
    internal static List<(Dictionary<string, string>? Map, string Reason)> Calls(string code, string[] parameters)
    {
        var calls = new List<(Dictionary<string, string>? Map, string Reason)>();
        foreach (Match match in Regex.Matches(code, ConstructionPattern))
            calls.Add(MapArguments(ArgumentsAt(code, match.Index + match.Length), parameters));
        return calls;
    }

    // P1-42: maps one argument list onto parameters as C# does. `()` maps to no argument (checked before the loop); an
    // empty argument is refused; a named argument maps by name; a positional one by its position, which C# allows after
    // named arguments only while each of them is in its own position (else CS8323, refused by name).
    internal static (Dictionary<string, string>? Map, string Reason) MapArguments(string[]? arguments, string[] parameters)
    {
        if (arguments is null) return (null, "the argument list is not closed");
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (arguments.Length == 1 && arguments[0].Length == 0) return (map, "");
        string? outOfPosition = null;
        for (var k = 0; k < arguments.Length; k++)
        {
            if (arguments[k].Length == 0) return (null, "argument " + N(k + 1) + " is empty");
            var name = Regex.Match(arguments[k], @"^([A-Za-z_][A-Za-z0-9_]*)\s*:(?!:)");
            string key;
            if (name.Success)
            {
                key = name.Groups[1].Value;
                if (Array.IndexOf(parameters, key) != k) outOfPosition ??= key;
            }
            else if (outOfPosition is not null)
                return (null, "positional argument " + N(k + 1) + " follows the out-of-position named argument '" + outOfPosition + "' (C# CS8323)");
            else if (k >= parameters.Length)
                return (null, "positional argument " + N(k + 1) + " is past the " + N(parameters.Length) + " parameters");
            else key = parameters[k];
            if (!parameters.Contains(key)) return (null, "no parameter named '" + key + "'");
            if (map.ContainsKey(key)) return (null, "parameter '" + key + "' given twice");
            map[key] = Regex.Replace(name.Success ? arguments[k][name.Length..] : arguments[k], @"\s+", "");
        }
        return (map, "");
    }

    // P1-52: the call-chain reader of the P1-50 tests/mirror-journal warning bound (SourceBlocks, ContextAt, CallRuns and
    // their helpers), moved unchanged from tests/cli/RevitCommandDeadlineTests.cs and made internal so other pins can
    // share it. It reads CodeMask output (comments and literals blanked in place). A brace block's header is the code
    // since the previous '{', '}' or ';' outside parentheses ("if (x)", "static void M(int a)", "static class C").
    // It is a heuristic reader, not a C# parser. Limits (what it does not see; a count can be wrong there, unnamed):
    //   - delegates: a call through a delegate, an event, a Func/Action field or an interface is not followed; only a
    //     method group written next to the member's own name is named a problem;
    //   - goto: a goto and its label are not read, so a jump back over a call is not seen as a loop;
    //   - partial types: a type is the name in its own block header; the members of a partial type declared in another
    //     block or file are not joined, and a qualified call is matched on its last qualifier name only (no alias,
    //     namespace or nested-type resolution); overloads of one name are one member;
    //   - object initialisers: a '{' after `new T(..)`, `new[]`, `= ` or `switch` opens a block like any other, so a
    //     call in an object or collection initialiser, an anonymous type or a switch expression arm reads as one in a
    //     nested block (counted once, not a loop) whose header is the expression before it;
    //   - also unread: yield iterators and async methods (a call there is counted as in a plain method).
    internal readonly record struct SourceBlock(int Open, int Close, string Header);
    internal readonly record struct SourceContext(string? Type, string? Member, SourceBlock? MemberBlock, List<SourceBlock> Inner, string Problem);
    static readonly System.Text.RegularExpressions.Regex TypeHeader = new(@"^(?:\[[^\]]*\]\s*)*(?:(?:public|internal|private|protected|static|sealed|abstract|partial|readonly|file|unsafe|new|ref)\s+)*(?:class|struct|interface|record(?:\s+class|\s+struct)?)\s+(\w+)");
    static readonly System.Text.RegularExpressions.Regex ControlHeader = new(@"^(?:else\s+)?(?:if|for|foreach|while|switch|catch|using|lock|fixed|do|try|finally|else|checked|unchecked|unsafe|get|set|init)\b");
    static readonly System.Text.RegularExpressions.Regex LoopOrLambda = new(@"\b(?:for|foreach|while|do)\b|=>");
    static readonly System.Text.RegularExpressions.Regex IfHeader = new(@"^(?:else\s+)?if\b|^else\b");

    internal static string Collapsed(string text) => System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ").Trim();

    internal static List<SourceBlock> SourceBlocks(string mask)
    {
        var blocks = new List<SourceBlock>();
        var open = new Stack<(int At, string Header, int Parens)>();
        var last = -1;
        var parens = 0;
        for (var k = 0; k < mask.Length; k++)
        {
            var c = mask[k];
            if (c == '(') parens++;
            else if (c == ')') { if (parens > 0) parens--; }
            else if (c == ';') { if (parens == 0) last = k; }
            else if (c == '{') { open.Push((k, Collapsed(mask[(last + 1)..k]), parens)); parens = 0; last = k; }
            else if (c == '}')
            {
                if (open.Count > 0) { var (at, header, outer) = open.Pop(); blocks.Add(new SourceBlock(at, k, header)); parens = outer; }
                if (parens == 0) last = k;
            }
        }
        blocks.Sort((a, b) => a.Open.CompareTo(b.Open));
        return blocks;
    }

    // The name of a method or local function whose header this is (ends with its parameter list, no control keyword,
    // no '=' before the list, no '=>'); null otherwise.
    static string? FunctionName(string header)
    {
        if (header.Length == 0 || header[^1] != ')' || ControlHeader.IsMatch(header) || header.Contains("=>", StringComparison.Ordinal)) return null;
        var depth = 0;
        var k = header.Length - 1;
        for (; k >= 0; k--)
        {
            if (header[k] == ')') depth++;
            else if (header[k] == '(' && --depth == 0) break;
        }
        if (k <= 0) return null;
        var head = header[..k].TrimEnd();
        if (head.Contains('=')) return null;
        var name = System.Text.RegularExpressions.Regex.Match(head, @"(\w+)\s*(?:<[^<>]*>)?$");
        return name.Success ? name.Groups[1].Value : null;
    }

    // The statement text from the last '{', '}' or ';' (outside parentheses) after position from up to position at.
    static string StatementBefore(string mask, int from, int at)
    {
        var last = from;
        var depth = 0;
        var parens = 0;
        for (var k = from + 1; k < at; k++)
        {
            var c = mask[k];
            if (c == '{') depth++;
            else if (c == '}') { depth--; if (depth == 0 && parens == 0) last = k; }
            else if (depth > 0) continue;
            else if (c == '(') parens++;
            else if (c == ')') { if (parens > 0) parens--; }
            else if (c == ';' && parens == 0) last = k;
        }
        return Collapsed(mask[(last + 1)..at]);
    }

    // The last statement of the block open..close ("{block}" when a nested block ends it). P1-54: internal, so
    // WindowsSkipProblem reads whether a Windows guard ends with an unconditional return ("return", not "if (..) return").
    internal static string LastStatement(string mask, int open, int close)
    {
        var last = open;
        var depth = 0;
        var parens = 0;
        var statement = "";
        for (var k = open + 1; k < close; k++)
        {
            var c = mask[k];
            if (c == '{') depth++;
            else if (c == '}') { depth--; if (depth == 0 && parens == 0) { statement = "{block}"; last = k; } }
            else if (depth > 0) continue;
            else if (c == '(') parens++;
            else if (c == ')') { if (parens > 0) parens--; }
            else if (c == ';' && parens == 0) { statement = Collapsed(mask[(last + 1)..k]); last = k; }
        }
        var rest = Collapsed(mask[(last + 1)..close]);
        return rest.Length > 0 ? rest : statement;
    }

    // The type and method a position sits in (no type: top-level statements) and the blocks inside that method.
    internal static SourceContext ContextAt(List<SourceBlock> blocks, int at)
    {
        var enclosing = blocks.Where(b => b.Open < at && at < b.Close).ToList();
        var typeIndex = enclosing.FindLastIndex(b => TypeHeader.IsMatch(b.Header));
        if (typeIndex < 0) return new SourceContext(null, null, null, enclosing, "");
        var type = TypeHeader.Match(enclosing[typeIndex].Header).Groups[1].Value;
        if (typeIndex + 1 >= enclosing.Count) return new SourceContext(type, null, null, new List<SourceBlock>(), "outside a method body");
        var member = enclosing[typeIndex + 1];
        var name = FunctionName(member.Header);
        if (name is null) return new SourceContext(type, null, null, new List<SourceBlock>(), "in a member that is not a method (" + member.Header + ")");
        return new SourceContext(type, name, member, enclosing.Skip(typeIndex + 2).ToList(), "");
    }

    // P1-54: the block of the member a position sits in, whatever its kind (a method, a property or its accessor list, a
    // field initialiser's braces): the block right inside the innermost type block around it. null at top level,
    // directly in a type body, or in an expression-bodied member (it has no block).
    internal static SourceBlock? MemberBlockAt(List<SourceBlock> blocks, int at)
    {
        var enclosing = blocks.Where(b => b.Open < at && at < b.Close).ToList();
        var typeIndex = enclosing.FindLastIndex(b => TypeHeader.IsMatch(b.Header));
        if (typeIndex < 0 || typeIndex + 1 >= enclosing.Count) return null;
        return enclosing[typeIndex + 1];
    }

    // "" when the position runs at most once per run of its method: no loop, lambda or local function around it there.
    internal static string ChainProblem(string path, string mask, SourceContext context, int at, string what)
    {
        var where = what + " at " + path + ":" + N(mask[..at].Count(c => c == '\n') + 1);
        if (context.Problem.Length > 0) return where + " is " + context.Problem;
        foreach (var block in context.Inner)
        {
            if (FunctionName(block.Header) is not null) return where + " is inside a local function";
            if (LoopOrLambda.IsMatch(block.Header)) return where + " is in a loop or lambda (" + block.Header + ")";
        }
        var from = context.Inner.Count > 0 ? context.Inner[^1].Open : context.MemberBlock?.Open ?? -1;
        var statement = StatementBefore(mask, from, at);
        return LoopOrLambda.IsMatch(statement) ? where + " is in a loop or lambda (" + statement + ")" : "";
    }

    // How many times type.member can run in one run: the sum over its callers (qualified type.member( anywhere, or an
    // unqualified member( inside type that is no local function's) of the calls per run of the caller times the caller's
    // own runs (top-level statements run once). Per caller run the calls are the most of: those outside a branch that
    // ends with return, or for such a branch, those before its end that are not in an earlier such branch. A call in a
    // loop, lambda or local function, a method group use and a recursive chain are problems.
    internal static long CallRuns(Dictionary<string, (string Mask, List<SourceBlock> Blocks)> files, string type, string member, HashSet<string> visiting, List<string> problems)
    {
        var key = type + "." + member;
        if (!visiting.Add(key)) { problems.Add("a recursive call chain through " + key); return 0; }
        var callers = new Dictionary<(string Path, int Open), (string? Type, string? Member, List<(int At, List<SourceBlock> Returning)> Sites)>();
        foreach (var file in files.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            var path = file.Key;
            var (mask, blocks) = file.Value;
            foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(mask, @"\b" + member + @"\b"))
            {
                var at = match.Index;
                var k = at - 1;
                while (k >= 0 && char.IsWhiteSpace(mask[k])) k--;
                var qualified = k >= 0 && mask[k] == '.';
                if (qualified)
                {
                    var q = k - 1;
                    while (q >= 0 && char.IsWhiteSpace(mask[q])) q--;
                    var qualifier = System.Text.RegularExpressions.Regex.Match(mask[..(q + 1)], @"(\w+)$");
                    if (!qualifier.Success || qualifier.Groups[1].Value != type) continue;
                }
                var context = ContextAt(blocks, at);
                if (!qualified && context.Type != type) continue;
                var line = N(mask[..at].Count(c => c == '\n') + 1);
                var p = at + match.Length;
                while (p < mask.Length && char.IsWhiteSpace(mask[p])) p++;
                if (p >= mask.Length || mask[p] != '(')
                {
                    var before = k >= 0 ? mask[k] : '\0';
                    if (p < mask.Length && (mask[p] is ';' or ',' or ')') && (qualified || before is '=' or '(' or ',' or '+' or '?' or ':' || System.Text.RegularExpressions.Regex.IsMatch(mask[..(k + 1)], @"\breturn$")))
                        problems.Add(key + " is used without a call at " + path + ":" + line + " (a method group is not counted)");
                    continue;
                }
                var depth = 0;
                var close = p;
                for (; close < mask.Length; close++)
                {
                    if (mask[close] == '(') depth++;
                    else if (mask[close] == ')' && --depth == 0) break;
                }
                var r = close + 1;
                while (r < mask.Length && char.IsWhiteSpace(mask[r])) r++;
                if (r >= mask.Length || mask[r] == '{' || mask.AsSpan(r).StartsWith("=>", StringComparison.Ordinal) || mask.AsSpan(r).StartsWith("where", StringComparison.Ordinal)) continue; // a declaration
                if (!qualified && context.MemberBlock is { } own && blocks.Any(b => own.Open < b.Open && b.Open < own.Close && FunctionName(b.Header) == member)) continue;
                var problem = ChainProblem(path, mask, context, at, "a call of " + key);
                if (problem.Length > 0) { problems.Add(problem); continue; }
                var returning = context.Inner.Where(b => IfHeader.IsMatch(b.Header) && System.Text.RegularExpressions.Regex.IsMatch(LastStatement(mask, b.Open, b.Close), @"^return\b")).ToList();
                var slot = (path, context.MemberBlock?.Open ?? -1);
                if (!callers.TryGetValue(slot, out var caller)) callers[slot] = caller = (context.Type, context.Member, new List<(int At, List<SourceBlock> Returning)>());
                caller.Sites.Add((at, returning));
            }
        }
        long total = 0;
        foreach (var caller in callers.Values)
        {
            var sites = caller.Sites;
            var count = sites.Count(site => site.Returning.Count == 0);
            foreach (var branch in sites.SelectMany(site => site.Returning).Distinct())
                count = Math.Max(count, sites.Count(site => site.At < branch.Close && !site.Returning.Any(earlier => earlier.Close < branch.Open)));
            var runs = caller.Type is null || caller.Member is null ? 1 : CallRuns(files, caller.Type, caller.Member, visiting, problems);
            total += count * runs;
        }
        visiting.Remove(key);
        return total;
    }

    // P1-54: the call-chain reader's own self-tests, on small sources read as the pins read theirs (CodeMask, one file):
    // a block-bodied chain is multiplied out, a branch that returns counts its larger path, a call in a loop is named; and
    // the stated limits are pinned as measured: a call from an expression-bodied member has no method block (named
    // "outside a method body", fail closed), a goto jump back over a call is not seen (counted once), a delegate is not
    // followed (a method group or a lambda around the call is named instead). Each entry: its label and "" when it holds.
    // RevitCommandDeadlineTests (LinkWarningFollowUps) checks every entry.
    internal static List<(string Label, string Problem)> CallChainSelfTests()
    {
        static (long Runs, List<string> Problems, string Mask, List<SourceBlock> Blocks) Read(string type, string member, string source)
        {
            var mask = CodeMask(source.ReplaceLineEndings("\n"));
            var blocks = SourceBlocks(mask);
            var files = new Dictionary<string, (string Mask, List<SourceBlock> Blocks)>(StringComparer.Ordinal) { ["S.cs"] = (mask, blocks) };
            var problems = new List<string>();
            var runs = CallRuns(files, type, member, new HashSet<string>(StringComparer.Ordinal), problems);
            return (runs, problems, mask, blocks);
        }
        static string Expect((long Runs, List<string> Problems, string Mask, List<SourceBlock> Blocks) read, long runs, string? problem)
        {
            var wanted = problem ?? "";
            var named = problem is null ? read.Problems.Count == 0 : read.Problems.Any(found => found.Contains(wanted, StringComparison.Ordinal));
            return read.Runs == runs && named ? "" : "runs " + read.Runs.ToString(CultureInfo.InvariantCulture) + ", wanted " + runs.ToString(CultureInfo.InvariantCulture)
                + "; problems [" + string.Join(" | ", read.Problems) + "]" + (problem is null ? "" : ", wanted one naming '" + wanted + "'");
        }
        const string Top = "C.Top();\nstatic class C\n{\n    static void Top()\n    {\n        A(true);\n    }\n";
        var results = new List<(string Label, string Problem)>();

        var chain = Read("C", "B", "C.Top();\nstatic class C\n{\n    static void Top() { A(); A(); }\n    static void A()\n    {\n        B();\n        // B(); a call in a comment\n        var s = \"B();\";\n        B();\n    }\n    static void B() { }\n}\n");
        results.Add(("a block-bodied chain: B twice per A, A twice per top-level run (calls in a comment or literal not counted)", Expect(chain, 4, null)));
        var headers = string.Join(" | ", chain.Blocks.Select(block => block.Header));
        results.Add(("SourceBlocks reads the block headers of a block-bodied chain",
            headers == "static class C | static void Top() | static void A() | static void B()" ? "" : "headers " + headers));
        var inBody = ContextAt(chain.Blocks, chain.Mask.IndexOf("B();", StringComparison.Ordinal));
        results.Add(("ContextAt places a call in a block body in its type and method",
            inBody.Type == "C" && inBody.Member == "A" && inBody.MemberBlock is not null && inBody.Inner.Count == 0 && inBody.Problem.Length == 0
                ? "" : "type " + (inBody.Type ?? "null") + ", member " + (inBody.Member ?? "null") + ", problem '" + inBody.Problem + "'"));
        results.Add(("a branch that ends with return counts its larger path",
            Expect(Read("C", "B", Top + "    static void A(bool x)\n    {\n        if (x)\n        {\n            B();\n            return;\n        }\n        B();\n        B();\n    }\n    static void B() { }\n}\n"), 2, null)));
        results.Add(("a call in a braceless loop is named",
            Expect(Read("C", "B", Top + "    static void A(bool x)\n    {\n        for (var i = 0; i < 2; i++)\n            B();\n    }\n    static void B() { }\n}\n"), 0, "is in a loop or lambda")));

        var expression = Read("C", "B", Top + "    static int A(bool x) => B() + B();\n    static int B() => 1;\n}\n");
        results.Add(("limit, expression-bodied: a call from an expression-bodied member is named outside a method body (fail closed)", Expect(expression, 0, "is outside a method body")));
        var arrow = ContextAt(expression.Blocks, expression.Mask.IndexOf("B() +", StringComparison.Ordinal));
        results.Add(("limit, expression-bodied: ContextAt gives no member for it",
            arrow.Type == "C" && arrow.Member is null && arrow.MemberBlock is null && arrow.Problem == "outside a method body" ? "" : "member " + (arrow.Member ?? "null") + ", problem '" + arrow.Problem + "'"));
        results.Add(("limit, goto: a jump back over a call is not read, the call counts once",
            Expect(Read("C", "B", Top + "    static void A(bool x)\n    {\n        var n = 0;\n    again:\n        B();\n        if (++n < 2) goto again;\n    }\n    static void B() { }\n}\n"), 1, null)));
        results.Add(("limit, delegate: a method group is named, not followed",
            Expect(Read("C", "B", Top + "    static void A(bool x)\n    {\n        Action f = B;\n        f();\n        f();\n    }\n    static void B() { }\n}\n"), 0, "is used without a call")));
        results.Add(("limit, delegate: a call in a lambda handed to another method is named, not followed",
            Expect(Read("C", "B", Top + "    static void A(bool x)\n    {\n        Twice(() => B());\n    }\n    static void Twice(Action f) { f(); f(); }\n    static void B() { }\n}\n"), 0, "is in a loop or lambda")));
        // P1-57: the partial-type and object-initialiser limits, as measured. A type is the name in its block header, so
        // two blocks of one partial type in one file are one type by name: calls from either block are counted.
        results.Add(("limit, partial type: two blocks of one partial class are read as one type by name (A twice in one block, B once per A in the other)",
            Expect(Read("C", "B", "C.Top();\npartial class C\n{\n    static void Top()\n    {\n        A();\n        A();\n    }\n}\npartial class C\n{\n    static void A()\n    {\n        B();\n    }\n    static void B() { }\n}\n"), 2, null)));
        // An object initialiser's '{' opens a nested block whose header is the expression before it (here ending in the
        // constructor's ')', still no method: the '=' before it), so each call in it counts once, not as a loop.
        // P1-60: the entry asserts what the reading means, the call count and no loop or lambda problem, not the nested
        // block's exact header text (a header reading change that keeps the count still holds; the entry count is 12).
        // P1-63: Expect with no problem wanted already requires no problem at all (a loop or lambda one included), so the
        // separate loop-or-lambda filter is folded into it; Expect's detail lists every problem found.
        var initialiser = Read("C", "B", "C.Top();\nstatic class C\n{\n    static void Top()\n    {\n        var o = new P(0) { X = B(), Y = B() };\n    }\n    static int B() => 1;\n}\n");
        results.Add(("limit, object initialiser: calls in an object initialiser read as in a nested block, each counted once (no loop or lambda named)",
            Expect(initialiser, 2, null)));
        return results;
    }

    // P1-55: the format clause reader's self-tests (StripCode, CodeMask, MemberBody(raw: true)). Each entry: its label and
    // "" when it holds. P1-58: RevitCommandDeadlineTests (FormatClauseCaller) calls them and pins their count; they are no
    // longer folded into the first CallChainSelfTests entry.
    // A raw hole's format clause may not hold a quote: C# reports the hole unclosed there (CS8076, measured by the P10-61
    // build in CI run 46467918559: a lone quote, two quotes, and three quotes in a four-quote literal each failed the
    // build), so the reader takes the hole as unclosed: the rest of the source is literal text, a member around it has no
    // closing brace and MemberBody returns null (fail closed, as an unclosed raw literal already reads).
    // Stated limit (P1-55): C# reads the first ':' of a global:: in a hole as the format colon (the P10-61 compiled probe,
    // repeated here with EchoFormat55: {global::X} is the value named global with the format ":X"; a parenthesised
    // global:: is the alias qualifier), while the reader keeps P1-41's rule that '::' is code (the P1-41 and P1-43 strip
    // pins are unchanged), so the text after it is read as code. That is fail closed for the ban and count pins (a call
    // there is seen and flagged or counted); a presence pin could be met by that format text, which compiles only with a
    // value named global in scope.
    // P1-58: a one-dollar raw literal ($""" with a single-brace hole) takes the same reader path as $$: its hole is read by
    // the same rawHole branch, so a quote in its format clause leaves the hole unclosed too. That quote case is not
    // compiled (reasoned, not measured: it cannot build by the same CS8076 rule; P10-61 measured CS8076 for $$ only), so
    // the shared path is stated and self-tested (the one-dollar strip and mask equal the $$ ones; P1-61 pins this label
    // in FormatClauseCaller); a compiled probe measures the one-dollar raw format clause without a
    // quote ($"""{echo:ab}""" formats with "ab", and the reader ends the hole at its '}').
    // P1-58: the unclosed raw hole leaves a synthetic tail in StripCode's output: Hole appends the '}' and the literal its
    // closing '"', neither in the source (the source ends inside the format clause). The '}' only balances the hole's own
    // '{', so it never closes a member: MemberBody on that StripCode output still finds no body (fail closed, self-test).
    // CodeMask and MemberBody(raw: true) read marks at source positions and see no tail.
    const string Alias55 = "alias";

    sealed class EchoFormat55 : IFormattable
    {
        public string ToString(string? format, IFormatProvider? formatProvider) => "[" + (format ?? "no format") + "]";
        public override string ToString() => "[no format]";
    }

    internal static List<(string Label, string Problem)> FormatClauseSelfTests()
    {
        static string Shown(string text) => text.Replace("\n", "<LF>", StringComparison.Ordinal);
        const string Q3 = "\"\"\"";
        const string Q4 = "\"\"\"\"";
        var results = new List<(string Label, string Problem)>();

        foreach (var (name, literal) in new[]
        {
            ("a lone quote", "$$" + Q3 + "{{y:a\"b}}" + Q3),
            ("two quotes", "$$" + Q3 + "{{y:a\"\"b}}" + Q3),
            ("three quotes in a four-quote literal", "$$" + Q4 + "{{y:a" + Q3 + "b}}" + Q4),
            ("the closing quote run", "$$" + Q3 + "{{y:a" + Q3 + "}}" + Q3),
        })
        {
            var source = "var t = " + literal + ";\nB();\n";
            var mask = CodeMask(source);
            var stripped = StripCode(source);
            var rest = mask[source.IndexOf(':', StringComparison.Ordinal)..];
            results.Add(("a raw format clause holding " + name
                    + " leaves the hole unclosed (C# CS8076): the rest of the source is literal text",
                mask.Length == source.Length && rest.All(c => c is ' ' or '\n') && rest.Count(c => c == '\n') == 2
                    && !stripped.Contains("B()", StringComparison.Ordinal) && stripped.Count(c => c == '\n') == 2
                    ? "" : "mask '" + Shown(mask) + "', strip '" + Shown(stripped) + "'"));
        }

        var closed = "var t = $$" + Q3 + "{{y:ab}}" + Q3 + ";\nB();\n";
        results.Add(("control: a raw format clause without a quote ends at its closing brace run and the code after"
                + " the literal is read",
            StripCode(closed) == "var t = \"{y}\";\nB();\n"
                && CodeMask(closed).EndsWith(";\nB();\n", StringComparison.Ordinal)
                ? "" : "strip '" + Shown(StripCode(closed)) + "', mask '" + Shown(CodeMask(closed)) + "'"));

        var quoted = "static void M()\n{\n    var t = $$" + Q3 + "{{y:a\"b}}" + Q3 + ";\n}\nstatic void N() { }\n";
        results.Add(("MemberBody(raw: true) has no body for a member holding a raw format clause with a quote"
                + " (unclosed, fail closed)",
            DeadlineSourceScan.MemberBody(quoted, "static void M(", raw: true) is not { } quotedBody
                ? "" : "body '" + Shown(quotedBody) + "'"));
        var unquoted = quoted.Replace("a\"b", "ab", StringComparison.Ordinal);
        results.Add((
            "control: MemberBody(raw: true) reads the same member without the quote through its own closing brace",
            DeadlineSourceScan.MemberBody(unquoted, "static void M(", raw: true) is { } body
                && body.EndsWith(";\n}", StringComparison.Ordinal) && !body.Contains("N()", StringComparison.Ordinal)
                ? "" : "body '"
                    + Shown(DeadlineSourceScan.MemberBody(unquoted, "static void M(", raw: true) ?? "null") + "'"));

        // P1-58: a local named global is intentional: it is the value C# reads before the format colon in {global::...}
        // (the probe needs it in scope to compile); do not rename it.
        var global = new EchoFormat55();
        var colon = $"{global::DeadlineSourceScan.Alias55}";
        var parenthesised = $"{(global::DeadlineSourceScan.Alias55)}";
        results.Add(("limit, global:: in a hole: C# reads its first ':' as the format colon and a parenthesised"
                + " global:: as the alias qualifier (compiled probe, expected [:DeadlineSourceScan.Alias55] and "
                + Alias55 + ")",
            colon == "[:DeadlineSourceScan.Alias55]" && parenthesised == Alias55 ? "" : colon + " | " + parenthesised));
        var scanned = "var s = $\"{global::X.Y()}\";";
        results.Add(("limit, global:: in a hole: the reader keeps it as code (P1-41), so a call after it is seen by a"
                + " ban pin (fail closed) where C# reads format text",
            StripCode(scanned) == "var s = \"{global::X.Y()}\";"
                && CodeMask(scanned).Contains("global::X.Y()", StringComparison.Ordinal)
                ? "" : "strip '" + StripCode(scanned) + "', mask '" + CodeMask(scanned) + "'"));

        // P1-58: the one-dollar raw literal shares the $$ path (stated above): with a quote in its format clause the
        // strip and mask equal the $$ literal's; without one, the compiled probe and the reader agree the clause ends
        // at '}'.
        var twoDollar = "var t = $$" + Q3 + "{{y:a\"b}}" + Q3 + ";\nB();\n";
        var oneDollar = "var t = $" + Q3 + "{y:a\"b}" + Q3 + ";\nB();\n";
        var oneMask = CodeMask(oneDollar);
        var oneRest = oneMask[oneDollar.IndexOf(':', StringComparison.Ordinal)..];
        var echo = new EchoFormat55();
        var oneProbe = $"""{echo:ab}""";
        var oneClosed = "var t = $" + Q3 + "{echo:ab}" + Q3 + ";\nB();\n";
        results.Add(("a one-dollar raw literal shares the $$ reader path: a quote in its format clause leaves the hole"
                + " unclosed (strip and mask as the $$ literal's); without a quote the clause ends at '}'"
                + " (compiled probe, expected [ab])",
            StripCode(oneDollar) == StripCode(twoDollar) && oneMask.Length == oneDollar.Length
                && oneRest.All(c => c is ' ' or '\n') && oneRest.Count(c => c == '\n') == 2
                && oneProbe == "[ab]" && StripCode(oneClosed) == "var t = \"{echo}\";\nB();\n"
                ? "" : "strip '" + Shown(StripCode(oneDollar)) + "' vs '" + Shown(StripCode(twoDollar)) + "', mask '"
                    + Shown(oneMask) + "', probe " + oneProbe + ", closed strip '" + Shown(StripCode(oneClosed))
                    + "'"));

        // P1-58: the synthetic tail: StripCode ends an unclosed raw hole with a '}' and '"' the source does not hold,
        // and that '}' does not close the member around it (MemberBody on the StripCode output is null, as
        // raw: true is).
        // P1-61: the tail is read from the reader, not from the fixed source text (the dropped !twoDollar.EndsWith
        // clause held for any reader): the strip ends with '}"' while CodeMask is blank from the hole's format colon to
        // the end, so no source character after the colon reaches the strip and the '}"' is the tail. The planted copy
        // without the quote (a closed hole, its code after the literal kept in the mask) fails that assertion.
        // P1-64: the colon is the hole's format colon (FormatColon), not the first ':' of the source: a label or a
        // ternary before the literal, or a parenthesised ternary inside the hole, comes first in the planted
        // copies below.
        static bool TailSynthetic(string source)
        {
            var colon = FormatColon(source);
            return colon >= 0 && StripCode(source).EndsWith("}\"", StringComparison.Ordinal)
                && CodeMask(source)[colon..].All(c => c is ' ' or '\n');
        }
        // P1-64: the format colon of the first hole after the first '$' of source, as C# reads it: past the hole's '{'
        // run, the first ':' at bracket depth 0 of the hole's code that is not half of a '::'; -1 when the hole closes
        // (a '}' at depth 0) or ends first. Limit: it reads one hole.
        // P1-68: a regular string literal ("..", a backslash escaping the next character) or a char literal ('..')
        // inside the hole's code is skipped whole, so a ':' or a bracket in it is literal text (planted copies below).
        // Stated limit: a verbatim, raw or interpolated literal inside the hole is not skipped (planted below
        // since P1-71).
        // P1-71: that limit, planted and pinned as measured (reader inputs, not compiled; sub-checks of the tail
        // entry): a verbatim literal ending in a backslash (@"x:\") is read as a regular one, its '\' escaping its
        // closing quote, so the walk runs on into the format clause and FormatColon gives -1 (no colon: TailSynthetic
        // reads no tail); a nested raw literal ("""a:b""") is read as three regular ones ("", "a:b", ""), so its ':' is
        // skipped by that coincidence and the format colon is found.
        // P1-74: a four-quote nested raw literal (""""a:b"""") is read as two empty regular literals ("" and "") and
        // then code, so its ':' is taken as the format colon (an even quote run pairs up empty; pinned as measured).
        // The verbatim plant holds a ':' inside its literal: it is read inside the misread literal, not as the colon,
        // and the copy without the format quote reads no colon either (the misread literal runs on past the hole's
        // closing '}}'). Skipping verbatim, raw and interpolated literals in the hole stays a stated limit.
        // P1-77: an interpolated literal in the hole is not skipped either (the limit stays stated, planted): a plain
        // one ($"x:{y}") is read as a regular literal, its ':' skipped by that coincidence and the format colon found;
        // one whose own hole holds a literal ($"{"a:"}") is read as the regular literal "{" and then code, so the ':'
        // of its nested "a:" is taken as the format colon (both pinned as measured in literalLimit).
        static int FormatColon(string source)
        {
            var dollar = source.IndexOf('$', StringComparison.Ordinal);
            var hole = dollar < 0 ? -1 : source.IndexOf('{', dollar);
            if (hole < 0) return -1;
            while (hole < source.Length && source[hole] == '{') hole++;
            var depth = 0;
            for (var k = hole; k < source.Length; k++)
            {
                var c = source[k];
                if (c is '"' or '\'')
                {
                    k++;
                    while (k < source.Length && source[k] != c && source[k] != '\n') k += source[k] == '\\' ? 2 : 1;
                    continue;
                }
                if (c is '(' or '[' or '{') depth++;
                else if (c is ')' or ']' or '}')
                {
                    if (depth == 0) return -1;
                    depth--;
                }
                else if (c == ':' && depth == 0 && source[k - 1] != ':'
                    && (k + 1 == source.Length || source[k + 1] != ':')) return k;
            }
            return -1;
        }
        var tailed = StripCode(twoDollar);
        var memberStrip = StripCode(quoted);
        var plantedClosed = twoDollar.Replace("a\"b", "ab", StringComparison.Ordinal);
        // P1-64: planted sources holding a ':' before the hole's format colon (a label, a ternary before the literal, a
        // parenthesised ternary inside the hole): each reads as a synthetic tail, and its closed copy (no quote)
        // does not.
        var earlierColons = new[]
        {
            "retry:\n" + twoDollar,
            "var c = q ? 1 : 2;\n" + twoDollar,
            "var t = $$" + Q3 + "{{(q ? y : z):a\"b}}" + Q3 + ";\nB();\n",
            // P1-68: a ':' or a bracket inside a string or char literal of the hole's code is literal text, not the
            // format colon or a bracket of the hole (a parenthesised literal, a bare one, an escaped quote, a char).
            // P1-71: the parenthesised ("a:b") copy is a control (already passing before P1-68): its ':' sits at depth
            // 1, which the P1-64 bracket depth skipped; the copies after it fail without the P1-68 literal skip.
            "var t = $$" + Q3 + "{{(\"a:b\"):a\"b}}" + Q3 + ";\nB();\n",
            "var t = $$" + Q3 + "{{\"a:b\".Length:a\"b}}" + Q3 + ";\nB();\n",
            "var t = $$" + Q3 + "{{\"a\\\":b\".Length:a\"b}}" + Q3 + ";\nB();\n",
            "var t = $$" + Q3 + "{{(\")\" + y):a\"b}}" + Q3 + ";\nB();\n",
            "var t = $$" + Q3 + "{{':' + y:a\"b}}" + Q3 + ";\nB();\n",
        };
        var earlierRead = earlierColons.All(TailSynthetic)
            && earlierColons.All(planted => !TailSynthetic(planted.Replace("a\"b", "ab", StringComparison.Ordinal)))
            && earlierColons.All(planted => FormatColon(planted) == planted.IndexOf(":a\"b", StringComparison.Ordinal));
        // P1-71: FormatColon's stated limit (verbatim and nested raw literals in the hole), pinned as measured;
        // P1-74: the verbatim plant holds a ':' and a four-quote nested raw plant joins them.
        // P1-77: two interpolated plants join them (a plain one and one holding a nested literal).
        var verbatim = "var t = $$" + Q3 + "{{@\"x:\\\".Length:a\"b}}" + Q3 + ";\nB();\n";
        var nestedRaw = "var t = $$" + Q3 + "{{" + Q3 + "a:b" + Q3 + ".Length:a\"b}}" + Q3 + ";\nB();\n";
        var fourQuote = "var t = $$" + Q3 + "{{" + Q4 + "a:b" + Q4 + ".Length:a\"b}}" + Q3 + ";\nB();\n";
        var interpolatedPlain = "var t = $$" + Q3 + "{{$\"x:{y}\".Length:a\"b}}" + Q3 + ";\nB();\n";
        var interpolated = "var t = $$" + Q3 + "{{$\"{\"a:\"}\".Length:a\"b}}" + Q3 + ";\nB();\n";
        var literalLimit = FormatColon(verbatim) == -1
            && FormatColon(verbatim.Replace("a\"b", "ab", StringComparison.Ordinal)) == -1
            && FormatColon(nestedRaw) == nestedRaw.IndexOf(":a\"b", StringComparison.Ordinal)
            && FormatColon(fourQuote) == fourQuote.IndexOf("a:b", StringComparison.Ordinal) + 1
            && FormatColon(interpolatedPlain) == interpolatedPlain.IndexOf(":a\"b", StringComparison.Ordinal)
            && FormatColon(interpolated) == interpolated.IndexOf("a:\"}", StringComparison.Ordinal) + 1;
        results.Add(("limit, synthetic tail: StripCode closes an unclosed raw hole with a '}' and '\"' that are not"
                + " in the source; the '}' balances the hole's own '{' only, so MemberBody on that output has no"
                + " body (fail closed)",
            tailed == "var t = \"{y\n\n}\"" && TailSynthetic(twoDollar) && plantedClosed != twoDollar
                && !TailSynthetic(plantedClosed) && memberStrip.EndsWith("}\"", StringComparison.Ordinal)
                && DeadlineSourceScan.MemberBody(memberStrip, "static void M(") is null && earlierRead && literalLimit
                ? "" : "strip '" + Shown(tailed) + "', tail synthetic " + TailSynthetic(twoDollar)
                + ", planted closed copy " + TailSynthetic(plantedClosed) + ", member strip '" + Shown(memberStrip)
                + "', body '"
                + Shown(DeadlineSourceScan.MemberBody(memberStrip, "static void M(") ?? "null")
                + "', earlier ':' copies read from the format colon " + earlierRead
                + ", verbatim, nested raw, four-quote raw and interpolated limit as measured " + literalLimit));
        return results;
    }

    static string N(int value) => value.ToString(CultureInfo.InvariantCulture);
}
