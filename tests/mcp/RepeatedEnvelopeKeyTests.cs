using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bim.Core;
using Bim.Mcp;

// P10-33: repeated keys outside the tools/call arguments object, and an argument name that is not valid text. A request
// line is raw JSON text, so a member can appear twice; System.Text.Json keeps both and a property lookup sees one of them.
// Oracle, through McpServer.Handle on a server with an injected Revit transport (counting sends) and no write policy:
//   1. Measurement (the probe; every case's outcome "code:message@id", "result@id:text" or "none" is reported in the
//      failure message so CI annotations carry it).
//   2. After the fix: any member of the JSON-RPC request object given more than once (id, method, params, jsonrpc or any
//      other, also through a \u-escaped spelling) is -32600 "invalid_request: repeated member <name>", before any other
//      envelope check; its id is the request id when id itself is given once and is a valid id, else null (a repeated id
//      is never echoed). A notification with a repeated member gets that error with id null, as other invalid requests do.
//      Any member of tools/call params given more than once (name, arguments or any other) is -32602
//      "invalid_params: repeated params member <name>" with the request id. An arguments member name that is not valid
//      UTF-16 text (a lone surrogate escape, once or repeated) is -32602 "invalid_params: argument name is not valid text"
//      with the request id. None of these reaches a tool or the Revit transport.
//   3. Well-formed requests are unchanged byte for byte (ping, unknown method, missing method, unknown tool with _meta once,
//      a valid surrogate pair in an undeclared argument name, a revit_* call that reaches the transport, P10-31's refusal).
//   4. Static: Dispatch checks repeated members before the notification return; CallTool checks repeated params members
//      before the name check and the argument-name text check before the unexpected-argument check.
internal static class RepeatedEnvelopeKeyTests
{
    public const string EnvelopePrefix = "invalid_request: repeated member ";
    public const string ParamsPrefix = "invalid_params: repeated params member ";
    public const string NotText = "invalid_params: argument name is not valid text";

    public static void Run(string root, string work, Action<bool, string> check)
    {
        void Check(bool condition, string name) => check(condition, "P10-33 repeated envelope keys: " + name);
        var absent = Path.GetFullPath(Path.Combine(work, "p10-33-absent", "x.rvt"));
        var sends = 0;
        var server = new McpServer(RevitCommandCatalogue.All, RevitCommandPolicy.None, (pipe, line) => { sends++; return null; }, null);
        var revit = RevitCommandCatalogue.All.First(spec => !spec.Writes).ToolName;
        var document = "{\"path\":" + JsonSerializer.Serialize(absent) + ",\"unique_id\":\"00000000-0000-0000-0000-000000000000-00000001\"}";
        var revitArguments = "{\"pipe_name\":\"bim-agentic-os-2025-1\",\"operation_id\":\"p10-33\",\"document\":" + document + ",\"args\":{}}";
        var revitParams = "{\"name\":" + JsonSerializer.Serialize(revit) + ",\"arguments\":" + revitArguments + "}";
        static string Call(string id, string parameters) => "{\"jsonrpc\":\"2.0\",\"id\":" + id + ",\"method\":\"tools/call\",\"params\":" + parameters + "}";

        static string Outcome(string? response)
        {
            if (response is null) return "none";
            var node = JsonNode.Parse(response)!.AsObject();
            var id = node["id"]?.ToJsonString() ?? "null";
            if (node["error"] is JsonObject error)
                return error["code"]!.GetValue<int>().ToString(CultureInfo.InvariantCulture) + ":" + error["message"]!.GetValue<string>() + "@" + id;
            if (node["result"] is JsonObject result)
                return "result@" + id + ":" + (result["content"]?[0]?["text"]?.GetValue<string>() ?? result.ToJsonString());
            return "other:" + response;
        }

        // (label, request line, expected outcome); none of these may reach the transport
        var cases = new List<(string Label, string Line, string Expected)>
        {
            // ---- envelope: -32600 ----
            ("id twice", """{"jsonrpc":"2.0","id":1,"id":2,"method":"ping"}""", "-32600:" + EnvelopePrefix + "id@null"),
            ("id twice same value", """{"jsonrpc":"2.0","id":1,"id":1,"method":"ping"}""", "-32600:" + EnvelopePrefix + "id@null"),
            ("id twice string,number", """{"jsonrpc":"2.0","id":"a","method":"ping","id":3}""", "-32600:" + EnvelopePrefix + "id@null"),
            ("id twice escaped spelling", """{"jsonrpc":"2.0","id":4,"\u0069d":5,"method":"ping"}""", "-32600:" + EnvelopePrefix + "id@null"),
            ("method twice ping,tools/list", """{"jsonrpc":"2.0","id":6,"method":"ping","method":"tools/list"}""", "-32600:" + EnvelopePrefix + "method@6"),
            ("method twice tools/list,ping", """{"jsonrpc":"2.0","id":7,"method":"tools/list","method":"ping"}""", "-32600:" + EnvelopePrefix + "method@7"),
            ("method twice same value", """{"jsonrpc":"2.0","id":"m","method":"ping","method":"ping"}""", "-32600:" + EnvelopePrefix + "method@\"m\""),
            ("method twice escaped spelling", """{"jsonrpc":"2.0","id":8,"method":"ping","\u006dethod":"ping"}""", "-32600:" + EnvelopePrefix + "method@8"),
            ("params twice (core)", """{"jsonrpc":"2.0","id":9,"method":"tools/call","params":{"name":"p10_33_unknown"},"params":{"name":"validate","arguments":{"project":{}}}}""", "-32600:" + EnvelopePrefix + "params@9"),
            ("params twice (revit, both valid)", "{\"jsonrpc\":\"2.0\",\"id\":10,\"method\":\"tools/call\",\"params\":" + revitParams + ",\"params\":" + revitParams + "}", "-32600:" + EnvelopePrefix + "params@10"),
            ("jsonrpc twice", """{"jsonrpc":"2.0","jsonrpc":"2.0","id":11,"method":"ping"}""", "-32600:" + EnvelopePrefix + "jsonrpc@11"),
            ("undeclared member twice", """{"jsonrpc":"2.0","id":12,"method":"ping","x":1,"x":2}""", "-32600:" + EnvelopePrefix + "x@12"),
            ("notification method twice", """{"jsonrpc":"2.0","method":"notifications/initialized","method":"ping"}""", "-32600:" + EnvelopePrefix + "method@null"),
            ("notification params twice", """{"jsonrpc":"2.0","method":"notifications/initialized","params":{},"params":{}}""", "-32600:" + EnvelopePrefix + "params@null"),
            // ---- tools/call params: -32602 ----
            ("params.name twice", Call("20", """{"name":"p10_33_unknown","name":"validate","arguments":{"project":{}}}"""), "-32602:" + ParamsPrefix + "name@20"),
            ("params.name twice reversed", Call("21", """{"name":"validate","name":"p10_33_unknown","arguments":{"project":{}}}"""), "-32602:" + ParamsPrefix + "name@21"),
            ("params.name twice (revit, same)", Call("22", "{\"name\":" + JsonSerializer.Serialize(revit) + ",\"name\":" + JsonSerializer.Serialize(revit) + ",\"arguments\":" + revitArguments + "}"), "-32602:" + ParamsPrefix + "name@22"),
            ("params.name twice escaped spelling", Call("23", """{"name":"validate","\u006eame":"validate","arguments":{"project":{}}}"""), "-32602:" + ParamsPrefix + "name@23"),
            ("params.arguments twice", Call("24", """{"name":"validate","arguments":{"project":{}},"arguments":{}}"""), "-32602:" + ParamsPrefix + "arguments@24"),
            ("params.arguments twice reversed", Call("\"s\"", """{"name":"validate","arguments":{},"arguments":{"project":{}}}"""), "-32602:" + ParamsPrefix + "arguments@\"s\""),
            ("params.arguments twice (revit, both valid)", Call("25", "{\"name\":" + JsonSerializer.Serialize(revit) + ",\"arguments\":" + revitArguments + ",\"arguments\":" + revitArguments + "}"), "-32602:" + ParamsPrefix + "arguments@25"),
            ("params._meta twice", Call("26", """{"name":"validate","arguments":{"project":{}},"_meta":{},"_meta":{}}"""), "-32602:" + ParamsPrefix + "_meta@26"),
            // ---- an argument name that is not valid text: -32602 ----
            ("lone high surrogate argument name", Call("30", """{"name":"validate","arguments":{"\ud800":1}}"""), "-32602:" + NotText + "@30"),
            ("lone high surrogate argument name twice", Call("31", """{"name":"validate","arguments":{"\ud800":1,"\ud800":1}}"""), "-32602:" + NotText + "@31"),
            ("lone low surrogate argument name", Call("32", """{"name":"validate","arguments":{"\udc00":1}}"""), "-32602:" + NotText + "@32"),
            ("lone surrogate after a declared argument", Call("33", """{"name":"validate","arguments":{"project":{},"\ud800":1}}"""), "-32602:" + NotText + "@33"),
            ("lone surrogate in a revit call", Call("34", "{\"name\":" + JsonSerializer.Serialize(revit) + ",\"arguments\":" + revitArguments[..^1] + ",\"\\ud800\":1}}"), "-32602:" + NotText + "@34"),
            ("lone surrogate on an unknown tool", Call("35", """{"name":"p10_33_unknown","arguments":{"\ud800":1}}"""), "result@35:{\"status\":\"failed\",\"code\":\"unknown_tool\"}"),
        };

        var measured = new List<string>();
        var bad = new List<string>();
        var before = sends;
        foreach (var (label, line, expected) in cases)
        {
            string outcome;
            try { outcome = Outcome(server.Handle(line)); }
            catch (Exception error) { outcome = "threw " + error.GetType().Name + ": " + error.Message; }
            measured.Add(label + " => " + outcome);
            if (outcome != expected) bad.Add(label);
        }
        var refusedSends = sends - before;
        Check(bad.Count == 0 && refusedSends == 0,
            "every repeated envelope/params member and every non-text argument name is refused one documented way with the request id when unambiguous, no transport send (sends "
            + refusedSends.ToString(CultureInfo.InvariantCulture) + ") | failing " + bad.Count.ToString(CultureInfo.InvariantCulture) + ": " + string.Join(", ", bad)
            + " | measured: " + string.Join(" ; ", measured));

        // ---- 3. well-formed requests are unchanged byte for byte ----
        {
            var exact = new List<(string Label, string Line, string Expected)>
            {
                ("ping", """{"jsonrpc":"2.0","id":40,"method":"ping"}""", """{"jsonrpc":"2.0","id":40,"result":{}}"""),
                ("unknown method", """{"jsonrpc":"2.0","id":"u","method":"resources/list"}""", """{"jsonrpc":"2.0","id":"u","error":{"code":-32601,"message":"method_not_found"}}"""),
                ("missing method", """{"jsonrpc":"2.0","id":41}""", """{"jsonrpc":"2.0","id":41,"error":{"code":-32600,"message":"invalid_request"}}"""),
                ("unknown tool with _meta once", Call("42", """{"name":"p10_33_unknown","arguments":{},"_meta":{"progressToken":1}}"""),
                    """{"jsonrpc":"2.0","id":42,"result":{"content":[{"type":"text","text":"{\"status\":\"failed\",\"code\":\"unknown_tool\"}"}],"isError":true}}"""),
                ("missing name", Call("43", """{"arguments":{}}"""), """{"jsonrpc":"2.0","id":43,"error":{"code":-32602,"message":"invalid_params: name required"}}"""),
                ("P10-31 repeated argument", Call("44", """{"name":"validate","arguments":{"project":{},"project":{}}}"""),
                    """{"jsonrpc":"2.0","id":44,"error":{"code":-32602,"message":"invalid_params: repeated argument project"}}"""),
                ("notification", """{"jsonrpc":"2.0","method":"notifications/initialized"}""", "none"),
            };
            var differing = new List<string>();
            foreach (var (label, line, expected) in exact)
            {
                var response = server.Handle(line) ?? "none";
                if (response != expected) differing.Add(label + " => " + response);
            }
            Check(differing.Count == 0, "well-formed requests keep their exact bytes | " + string.Join(" ; ", differing));
            // A valid surrogate pair (U+1F600) in an undeclared argument name is valid text: still the unexpected-argument refusal.
            var pair = Outcome(server.Handle(Call("45", """{"name":"validate","arguments":{"\ud83d\ude00":1}}""")));
            Check(pair == "-32602:invalid_params: unexpected argument \U0001F600@45", "a valid surrogate pair in an argument name is still unexpected argument | " + pair);
            var sendsBefore = sends;
            var plain = Outcome(server.Handle(Call("46", revitParams)));
            Check(plain.StartsWith("result@46:", StringComparison.Ordinal) && sends == sendsBefore + 1, "a well-formed " + revit + " call still reaches the transport once | " + plain);
        }

        // ---- 4. static ----
        {
            var source = DocUpdateLinkTests.CodeOf(File.ReadAllText(Path.Combine(root, "interfaces", "mcp", "McpServer.cs")));
            string Body(string start, string next)
            {
                var from = source.IndexOf(start, StringComparison.Ordinal);
                var to = from < 0 ? -1 : source.IndexOf(next, from, StringComparison.Ordinal);
                return from < 0 || to < 0 ? "" : source[from..to];
            }
            var dispatch = Body("string? Dispatch(", "static JsonObject Initialize(");
            var envelope = dispatch.IndexOf("repeated member ", StringComparison.Ordinal);
            var notification = dispatch.IndexOf("if (!hasId) return null;", StringComparison.Ordinal);
            Check(envelope > 0 && notification > envelope, "Dispatch checks repeated request members before the notification return | " + envelope.ToString(CultureInfo.InvariantCulture) + " " + notification.ToString(CultureInfo.InvariantCulture));
            var call = Body("string CallTool(", "static bool Matches(");
            var paramsCheck = call.IndexOf("repeated params member ", StringComparison.Ordinal);
            var nameCheck = call.IndexOf("name required", StringComparison.Ordinal);
            var textCheck = call.IndexOf("argument name is not valid text", StringComparison.Ordinal);
            var unexpected = call.IndexOf("unexpected argument", StringComparison.Ordinal);
            Check(paramsCheck > 0 && nameCheck > paramsCheck && textCheck > nameCheck && unexpected > textCheck,
                "CallTool checks repeated params members before the name and argument names as text before unexpected arguments | "
                + string.Join(" ", new[] { paramsCheck, nameCheck, textCheck, unexpected }.Select(i => i.ToString(CultureInfo.InvariantCulture))));
        }

        RunP10_34(root, check);
        RunP10_36(root, check);
    }

    public const string EnvelopeNotText = "invalid_request: member name is not valid text";
    public const string MethodNotText = "invalid_request: method is not valid text";
    public const string ParamsNotText = "invalid_params: params member name is not valid text";
    public const string NameNotText = "invalid_params: name is not valid text";

    // P10-34: text that is not valid UTF-16 (a lone surrogate \u escape) outside the arguments object, and exact bytes of
    // the repeated-member refusals. Oracle, through McpServer.Handle with a counting Revit transport:
    //   1. Measurement (the probe): each case's outcome is reported in the failure message.
    //   2. After the fix: a request member name that is not valid text (once, repeated, first or last, also beside a
    //      repeated valid member) is -32600 "invalid_request: member name is not valid text", checked before the repeated
    //      member check; its id is the request id when id is given once with a valid id value (a string id must be valid
    //      text), else null (notifications too). A method value that is not valid text is -32600
    //      "invalid_request: method is not valid text" (id kept; a notification gets id null, like any invalid method). A
    //      jsonrpc value that is not valid text is the existing -32600 "invalid_request" with the id; an id string that is
    //      not valid text is the existing -32600 "invalid_request" with id null. A tools/call params member name that is not
    //      valid text is -32602 "invalid_params: params member name is not valid text" before the repeated params member
    //      check; a params.name value that is not valid text is -32602 "invalid_params: name is not valid text" after the
    //      name type check, before the tool lookup. None reaches a tool or the Revit transport; none is internal_error.
    //   3. Exact bytes: one -32600 and one -32602 repeated-member refusal, the new refusals, and well-formed neighbours.
    //   4. Static: Dispatch checks member names as text before repeated members and the method text before the
    //      notification return; CallTool checks params member names as text before repeated params members and the name
    //      value as text after "name required", before the tool lookup.
    static void RunP10_34(string root, Action<bool, string> check)
    {
        void Check(bool condition, string name) => check(condition, "P10-34 lone-surrogate envelope text: " + name);
        var sends = 0;
        var server = new McpServer(RevitCommandCatalogue.All, RevitCommandPolicy.None, (pipe, line) => { sends++; return null; }, null);
        var revit = RevitCommandCatalogue.All.First(spec => !spec.Writes).ToolName;
        var document = "{\"path\":\"p10-34-absent.rvt\",\"unique_id\":\"00000000-0000-0000-0000-000000000000-00000001\"}";
        var revitArguments = "{\"pipe_name\":\"bim-agentic-os-2025-1\",\"operation_id\":\"p10-34\",\"document\":" + document + ",\"args\":{}}";
        static string Call(string id, string parameters) => "{\"jsonrpc\":\"2.0\",\"id\":" + id + ",\"method\":\"tools/call\",\"params\":" + parameters + "}";

        static string Outcome(string? response)
        {
            if (response is null) return "none";
            var node = JsonNode.Parse(response)!.AsObject();
            var id = node["id"]?.ToJsonString() ?? "null";
            if (node["error"] is JsonObject error)
                return error["code"]!.GetValue<int>().ToString(CultureInfo.InvariantCulture) + ":" + error["message"]!.GetValue<string>() + "@" + id;
            if (node["result"] is JsonObject result)
                return "result@" + id + ":" + (result["content"]?[0]?["text"]?.GetValue<string>() ?? result.ToJsonString());
            return "other:" + response;
        }

        var cases = new List<(string Label, string Line, string Expected)>
        {
            // ---- envelope member names: -32600 ----
            ("E1 lone high name", """{"jsonrpc":"2.0","id":1,"method":"ping","\ud800":1}""", "-32600:" + EnvelopeNotText + "@1"),
            ("E2 lone name twice", """{"jsonrpc":"2.0","id":2,"method":"ping","\ud800":1,"\ud800":2}""", "-32600:" + EnvelopeNotText + "@2"),
            ("E3 lone name beside repeated method", """{"jsonrpc":"2.0","id":3,"method":"ping","method":"ping","\ud800":1}""", "-32600:" + EnvelopeNotText + "@3"),
            ("E4 lone low name first", """{"\udc00":1,"jsonrpc":"2.0","id":4,"method":"ping"}""", "-32600:" + EnvelopeNotText + "@4"),
            ("E5 lone name beside repeated id", """{"jsonrpc":"2.0","id":5,"id":6,"method":"ping","\ud800":1}""", "-32600:" + EnvelopeNotText + "@null"),
            ("E6 lone name in notification", """{"jsonrpc":"2.0","method":"notifications/initialized","\ud800":1}""", "-32600:" + EnvelopeNotText + "@null"),
            ("E7 lone name in tools/call", Call("7", """{"name":"validate","arguments":{"project":{}}}""")[..^1] + ",\"\\ud800\":1}", "-32600:" + EnvelopeNotText + "@7"),
            ("E8 lone name with lone id", """{"jsonrpc":"2.0","id":"\ud800","method":"ping","\ud800":1}""", "-32600:" + EnvelopeNotText + "@null"),
            // ---- envelope values ----
            ("V1 method lone high", """{"jsonrpc":"2.0","id":11,"method":"\ud800"}""", "-32600:" + MethodNotText + "@11"),
            ("V2 method ping+lone low", """{"jsonrpc":"2.0","id":"v","method":"ping\udc00"}""", "-32600:" + MethodNotText + "@\"v\""),
            ("V3 method lone in notification", """{"jsonrpc":"2.0","method":"\ud800"}""", "-32600:" + MethodNotText + "@null"),
            ("V4 jsonrpc lone", """{"jsonrpc":"\ud800","id":13,"method":"ping"}""", "-32600:invalid_request@13"),
            ("V5 id lone", """{"jsonrpc":"2.0","id":"\ud800","method":"ping"}""", "-32600:invalid_request@null"),
            ("V6 id lone with repeated method", """{"jsonrpc":"2.0","id":"\ud800","method":"ping","method":"ping"}""", "-32600:" + EnvelopePrefix + "method@null"),
            // ---- tools/call params: -32602 ----
            ("P1 params lone name", Call("20", """{"name":"validate","\ud800":1,"arguments":{"project":{}}}"""), "-32602:" + ParamsNotText + "@20"),
            ("P2 params lone name twice", Call("21", """{"name":"validate","\ud800":1,"\ud800":1,"arguments":{}}"""), "-32602:" + ParamsNotText + "@21"),
            ("P3 params lone name beside repeated name", Call("22", """{"name":"validate","name":"validate","\udc00":1}"""), "-32602:" + ParamsNotText + "@22"),
            ("P4 params lone name (revit)", Call("23", "{\"name\":" + JsonSerializer.Serialize(revit) + ",\"arguments\":" + revitArguments + ",\"\\ud800\":1}"), "-32602:" + ParamsNotText + "@23"),
            ("P5 params lone name (unknown tool)", Call("24", """{"\ud800":1,"name":"p10_34_unknown","arguments":{}}"""), "-32602:" + ParamsNotText + "@24"),
            ("P6 params.name lone high", Call("25", """{"name":"\ud800","arguments":{}}"""), "-32602:" + NameNotText + "@25"),
            ("P7 params.name validate+lone low", Call("\"n\"", """{"name":"validate\udc00","arguments":{"project":{}}}"""), "-32602:" + NameNotText + "@\"n\""),
            ("P8 params.name revit_+lone", Call("26", "{\"name\":\"revit_\\ud800\",\"arguments\":" + revitArguments + "}"), "-32602:" + NameNotText + "@26"),
            ("P9 params lone name and lone name value", Call("27", """{"name":"\ud800","\ud800":1}"""), "-32602:" + ParamsNotText + "@27"),
        };

        var measured = new List<string>();
        var bad = new List<string>();
        foreach (var (label, line, expected) in cases)
        {
            string outcome;
            try { outcome = Outcome(server.Handle(line)); }
            catch (Exception error) { outcome = "threw " + error.GetType().Name + ": " + error.Message; }
            measured.Add(label + " => " + outcome);
            if (outcome != expected) bad.Add(label);
        }
        Check(bad.Count == 0 && sends == 0,
            "non-text names and values outside arguments are refused one documented way with the id when unambiguous, no transport send (sends "
            + sends.ToString(CultureInfo.InvariantCulture) + ") | failing " + bad.Count.ToString(CultureInfo.InvariantCulture) + ": " + string.Join(", ", bad)
            + " | measured: " + string.Join(" ; ", measured));

        // ---- 3. exact response bytes ----
        {
            var exact = new List<(string Label, string Line, string Expected)>
            {
                ("-32600 repeated member", """{"jsonrpc":"2.0","id":6,"method":"ping","method":"tools/list"}""",
                    """{"jsonrpc":"2.0","id":6,"error":{"code":-32600,"message":"invalid_request: repeated member method"}}"""),
                ("-32600 repeated id", """{"jsonrpc":"2.0","id":1,"id":2,"method":"ping"}""",
                    """{"jsonrpc":"2.0","id":null,"error":{"code":-32600,"message":"invalid_request: repeated member id"}}"""),
                ("-32602 repeated params member", Call("20", """{"name":"p10_33_unknown","name":"validate","arguments":{"project":{}}}"""),
                    """{"jsonrpc":"2.0","id":20,"error":{"code":-32602,"message":"invalid_params: repeated params member name"}}"""),
                ("-32600 member name not text", """{"jsonrpc":"2.0","id":1,"method":"ping","\ud800":1}""",
                    """{"jsonrpc":"2.0","id":1,"error":{"code":-32600,"message":"invalid_request: member name is not valid text"}}"""),
                ("-32600 method not text", """{"jsonrpc":"2.0","id":"m","method":"\ud800"}""",
                    """{"jsonrpc":"2.0","id":"m","error":{"code":-32600,"message":"invalid_request: method is not valid text"}}"""),
                ("-32602 params member name not text", Call("21", """{"name":"validate","\ud800":1}"""),
                    """{"jsonrpc":"2.0","id":21,"error":{"code":-32602,"message":"invalid_params: params member name is not valid text"}}"""),
                ("-32602 name not text", Call("22", """{"name":"\ud800"}"""),
                    """{"jsonrpc":"2.0","id":22,"error":{"code":-32602,"message":"invalid_params: name is not valid text"}}"""),
                // well-formed neighbours: unchanged
                ("ping", """{"jsonrpc":"2.0","id":40,"method":"ping"}""", """{"jsonrpc":"2.0","id":40,"result":{}}"""),
                ("ping with a valid surrogate pair member", """{"jsonrpc":"2.0","id":41,"method":"ping","\ud83d\ude00":1}""", """{"jsonrpc":"2.0","id":41,"result":{}}"""),
                ("unknown method with valid escaped text", """{"jsonrpc":"2.0","id":42,"method":"\u0070ing\u00e9"}""", """{"jsonrpc":"2.0","id":42,"error":{"code":-32601,"message":"method_not_found"}}"""),
                ("unknown tool with a valid surrogate pair params member", Call("43", """{"name":"p10_34_unknown","\ud83d\ude00":1}"""),
                    """{"jsonrpc":"2.0","id":43,"result":{"content":[{"type":"text","text":"{\"status\":\"failed\",\"code\":\"unknown_tool\"}"}],"isError":true}}"""),
                ("unknown tool with a valid surrogate pair name", Call("44", """{"name":"\ud83d\ude00"}"""),
                    """{"jsonrpc":"2.0","id":44,"result":{"content":[{"type":"text","text":"{\"status\":\"failed\",\"code\":\"unknown_tool\"}"}],"isError":true}}"""),
                ("name wrong type", Call("45", """{"name":1}"""), """{"jsonrpc":"2.0","id":45,"error":{"code":-32602,"message":"invalid_params: name required"}}"""),
            };
            var differing = new List<string>();
            foreach (var (label, line, expected) in exact)
            {
                string response;
                try { response = server.Handle(line) ?? "none"; }
                catch (Exception error) { response = "threw " + error.GetType().Name + ": " + error.Message; }
                if (response != expected) differing.Add(label + " => " + response);
            }
            Check(differing.Count == 0, "refusal and well-formed response bytes are exact | " + string.Join(" ; ", differing));
            // A valid surrogate pair string id is still echoed (parsed, not byte-pinned: the escaping is the writer's).
            var pairId = server.Handle("""{"jsonrpc":"2.0","id":"\ud83d\ude00","method":"ping"}""") ?? "none";
            var pairNode = JsonNode.Parse(pairId)!.AsObject();
            Check(pairNode["id"]?.GetValue<string>() == "\U0001F600" && pairNode["result"] is JsonObject { Count: 0 }, "a valid surrogate pair string id is still echoed with the ping result | " + pairId);
        }

        // ---- 4. static ----
        {
            var source = DocUpdateLinkTests.CodeOf(File.ReadAllText(Path.Combine(root, "interfaces", "mcp", "McpServer.cs")));
            string Body(string start, string next)
            {
                var from = source.IndexOf(start, StringComparison.Ordinal);
                var to = from < 0 ? -1 : source.IndexOf(next, from, StringComparison.Ordinal);
                return from < 0 || to < 0 ? "" : source[from..to];
            }
            var dispatch = Body("string? Dispatch(", "static JsonObject Initialize(");
            var envelopeText = dispatch.IndexOf("member name is not valid text", StringComparison.Ordinal);
            var envelopeRepeat = dispatch.IndexOf("repeated member ", StringComparison.Ordinal);
            var methodText = dispatch.IndexOf("method is not valid text", StringComparison.Ordinal);
            var notification = dispatch.IndexOf("if (!hasId) return null;", StringComparison.Ordinal);
            Check(envelopeText > 0 && envelopeRepeat > envelopeText && methodText > envelopeRepeat && notification > methodText,
                "Dispatch checks member names as text, then repeated members, then the method text, before the notification return | "
                + string.Join(" ", new[] { envelopeText, envelopeRepeat, methodText, notification }.Select(i => i.ToString(CultureInfo.InvariantCulture))));
            var call = Body("string CallTool(", "static bool Matches(");
            var paramsText = call.IndexOf("params member name is not valid text", StringComparison.Ordinal);
            var paramsRepeat = call.IndexOf("repeated params member ", StringComparison.Ordinal);
            var nameRequired = call.IndexOf("name required", StringComparison.Ordinal);
            var nameText = call.IndexOf("params: name is not valid text", StringComparison.Ordinal);
            var lookup = call.IndexOf("unknown_tool", StringComparison.Ordinal);
            Check(paramsText > 0 && paramsRepeat > paramsText && nameRequired > paramsRepeat && nameText > nameRequired && lookup > nameText,
                "CallTool checks params member names as text before repeated params members and the name text after name required, before the tool lookup | "
                + string.Join(" ", new[] { paramsText, paramsRepeat, nameRequired, nameText, lookup }.Select(i => i.ToString(CultureInfo.InvariantCulture))));
        }
    }

    public const string LineNotText = "parse_error: line is not valid text";

    // P10-36: lone surrogates in the params of the other methods, inside _meta, as raw (unescaped) chars in the line
    // given to Handle, and through the real Release Bim.Mcp.dll over stdio. Oracle, through McpServer.Handle with a
    // counting Revit transport, then the real process:
    //   1. Measurement (the probe): each case's outcome is reported in the failure message.
    //   2. After the fix: a params object member name that is not valid text on initialize, ping or tools/list is -32602
    //      "invalid_params: params member name is not valid text" with the id (the tools/call refusal of P10-34). A line
    //      holding an unpaired surrogate char (raw, not a \u escape; anywhere, also outside strings or in a notification)
    //      is not JSON text: -32700 "parse_error: line is not valid text" with id null, checked after request_too_large,
    //      before parsing (it was internal_error). Pinned as measured, with the reason: a lone surrogate inside _meta
    //      (names or values; tools/call, ping, initialize) is accepted, since _meta is never read, compared or echoed; a
    //      notification's params are never read (no response); an unknown method's params are never read (-32601).
    //   3. Exact bytes: the new refusals, the echoed id of a valid surrogate pair (escaped and raw), well-formed neighbours.
    //   4. The real Release Bim.Mcp.dll over stdio answers the P10-34 refusals and the new -32602 byte for byte (P10-40: each
    //      response line matched to its request by id, then the whole stream in order); stdin is
    //      UTF-8 decoded with replacement, so WTF-8 lone-surrogate bytes (ED A0 80) become three U+FFFD and are valid text
    //      (pinned as measured); a raw UTF-8 surrogate pair id is echoed like the escaped one.
    //   5. Static: Handle checks the line as text after the size check and before JsonDocument.Parse; Dispatch checks
    //      the params names of the other methods after the notification return.
    static void RunP10_36(string root, Action<bool, string> check)
    {
        void Check(bool condition, string name) => check(condition, "P10-36 lone surrogates in other params and the raw line: " + name);
        static string Short(string text) => text.Length > 900 ? text[..900] + "..." : text;
        var sends = 0;
        var server = new McpServer(RevitCommandCatalogue.All, RevitCommandPolicy.None, (pipe, line) => { sends++; return null; }, null);
        var lone = new string((char)0xD800, 1);
        var loneLow = new string((char)0xDC00, 1);
        var pair = "\U0001F600";
        static string Request(string id, string method, string parameters) => "{\"jsonrpc\":\"2.0\",\"id\":" + id + ",\"method\":\"" + method + "\",\"params\":" + parameters + "}";
        const string Init = "\"protocolVersion\":\"2024-11-05\",\"capabilities\":{},\"clientInfo\":{\"name\":\"p10-36\",\"version\":\"0\"}";

        static string Outcome(string? response)
        {
            if (response is null) return "none";
            var node = JsonNode.Parse(response)!.AsObject();
            var id = node["id"]?.ToJsonString() ?? "null";
            if (node["error"] is JsonObject error)
                return error["code"]!.GetValue<int>().ToString(CultureInfo.InvariantCulture) + ":" + error["message"]!.GetValue<string>() + "@" + id;
            if (node["result"] is JsonObject result)
                return "result@" + id + ":" + (result["content"]?[0]?["text"]?.GetValue<string>() ?? result.ToJsonString());
            return "other:" + response;
        }
        string Safe(string line)
        {
            try { return Outcome(server.Handle(line)); }
            catch (Exception error) { return "threw " + error.GetType().Name + ": " + error.Message; }
        }

        var initialized = Safe(Request("90", "initialize", "{" + Init + "}"));
        var listed = Safe("""{"jsonrpc":"2.0","id":91,"method":"tools/list"}""");
        Check(initialized.StartsWith("result@90:{\"protocolVersion\":", StringComparison.Ordinal) && listed.StartsWith("result@91:{\"tools\":[", StringComparison.Ordinal),
            "fixture: initialize and tools/list answer | " + Short(initialized) + " / " + Short(listed));
        string As(string outcome, string id) => outcome[..outcome.IndexOf('@')] + "@" + id + outcome[outcome.IndexOf(':')..];
        static string UnknownTool(string id) => "result@" + id + ":{\"status\":\"failed\",\"code\":\"unknown_tool\"}";

        var cases = new List<(string Label, string Line, string Expected)>
        {
            // ---- params member names of the other methods: -32602 ----
            ("O1 ping params lone name", Request("1", "ping", """{"\ud800":1}"""), "-32602:" + ParamsNotText + "@1"),
            ("O2 initialize params lone name", Request("2", "initialize", "{" + Init + ",\"\\ud800\":1}"), "-32602:" + ParamsNotText + "@2"),
            ("O3 tools/list params lone low name", Request("3", "tools/list", """{"\udc00":1}"""), "-32602:" + ParamsNotText + "@3"),
            ("O4 tools/list params lone name twice", Request("\"l\"", "tools/list", """{"cursor":"x","\ud800":1,"\ud800":2}"""), "-32602:" + ParamsNotText + "@\"l\""),
            ("O5 initialize params lone name first", Request("4", "initialize", "{\"\\udc00\":1," + Init + "}"), "-32602:" + ParamsNotText + "@4"),
            // pinned as measured: never read
            ("O6 notification params lone name", """{"jsonrpc":"2.0","method":"notifications/initialized","params":{"\ud800":1}}""", "none"),
            ("O7 unknown method params lone name", Request("6", "resources/list", """{"\ud800":1}"""), "-32601:method_not_found@6"),
            // ---- inside _meta: pinned as measured (accepted, never read) ----
            ("M1 tools/call _meta lone name", Request("10", "tools/call", """{"name":"p10_36_unknown","arguments":{},"_meta":{"\ud800":1}}"""), UnknownTool("10")),
            ("M2 tools/call _meta progressToken lone", Request("11", "tools/call", """{"name":"p10_36_unknown","_meta":{"progressToken":"\ud800"}}"""), UnknownTool("11")),
            ("M3 ping _meta lone name", Request("12", "ping", """{"_meta":{"\ud800":1}}"""), "result@12:{}"),
            ("M4 initialize _meta lone value", Request("13", "initialize", "{" + Init + ",\"_meta\":{\"progressToken\":\"\\udc00\"}}"), As(initialized, "13")),
            ("M5 tools/list _meta lone name", Request("14", "tools/list", """{"_meta":{"\udc00":"\ud800"}}"""), As(listed, "14")),
            // ---- a raw (unescaped) unpaired surrogate char in the line: -32700 ----
            ("R1 raw lone in envelope name", "{\"jsonrpc\":\"2.0\",\"id\":20,\"method\":\"ping\",\"" + lone + "\":1}", "-32700:" + LineNotText + "@null"),
            ("R2 raw lone low in method", "{\"jsonrpc\":\"2.0\",\"id\":21,\"method\":\"ping" + loneLow + "\"}", "-32700:" + LineNotText + "@null"),
            ("R3 raw lone in id", "{\"jsonrpc\":\"2.0\",\"id\":\"" + lone + "\",\"method\":\"ping\"}", "-32700:" + LineNotText + "@null"),
            ("R4 raw lone in argument name", Request("23", "tools/call", "{\"name\":\"validate\",\"arguments\":{\"" + lone + "\":1}}"), "-32700:" + LineNotText + "@null"),
            ("R5 raw lone in ping params name", Request("24", "ping", "{\"" + lone + "\":1}"), "-32700:" + LineNotText + "@null"),
            ("R6 raw lone in _meta value", Request("25", "tools/call", "{\"name\":\"p10_36_unknown\",\"_meta\":{\"progressToken\":\"" + lone + "\"}}"), "-32700:" + LineNotText + "@null"),
            ("R7 raw lone after the object", """{"jsonrpc":"2.0","id":26,"method":"ping"}""" + lone, "-32700:" + LineNotText + "@null"),
            ("R8 raw lone in a notification", "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\",\"" + lone + "\":1}", "-32700:" + LineNotText + "@null"),
            ("R9 raw reversed pair in name", "{\"jsonrpc\":\"2.0\",\"id\":28,\"method\":\"ping\",\"" + loneLow + lone + "\":1}", "-32700:" + LineNotText + "@null"),
            ("R10 raw lone in a tools/call name", Request("29", "tools/call", "{\"name\":\"validate" + lone + "\",\"arguments\":{\"project\":{}}}"), "-32700:" + LineNotText + "@null"),
            // raw valid pairs stay valid text
            ("W1 raw pair envelope name", "{\"jsonrpc\":\"2.0\",\"id\":30,\"method\":\"ping\",\"" + pair + "\":1}", "result@30:{}"),
            ("W2 raw pair method", "{\"jsonrpc\":\"2.0\",\"id\":31,\"method\":\"ping" + pair + "\"}", "-32601:method_not_found@31"),
            ("W3 raw pair ping params name", Request("32", "ping", "{\"" + pair + "\":1}"), "result@32:{}"),
            ("W4 escaped pair ping params name", Request("33", "ping", """{"\ud83d\ude00":1}"""), "result@33:{}"),
        };

        var measured = new List<string>();
        var bad = new List<string>();
        foreach (var (label, line, expected) in cases)
        {
            var outcome = Safe(line);
            measured.Add(label + " => " + (outcome.Length > 160 ? outcome[..160] + "..." : outcome));
            if (outcome != expected) bad.Add(label + " (expected " + expected + ")");
        }
        Check(bad.Count == 0 && sends == 0,
            "lone surrogates in other params, _meta and the raw line give one documented outcome, no transport send (sends "
            + sends.ToString(CultureInfo.InvariantCulture) + ") | failing " + bad.Count.ToString(CultureInfo.InvariantCulture) + ": " + string.Join(", ", bad)
            + " | measured: " + string.Join(" ; ", measured));

        // ---- 3. exact bytes ----
        const string PairIdEcho = """{"jsonrpc":"2.0","id":"\uD83D\uDE00","result":{}}""";
        const string PingParamsRefusal = """{"jsonrpc":"2.0","id":1,"error":{"code":-32602,"message":"invalid_params: params member name is not valid text"}}""";
        const string RawLineRefusal = """{"jsonrpc":"2.0","id":null,"error":{"code":-32700,"message":"parse_error: line is not valid text"}}""";
        {
            var exact = new List<(string Label, string Line, string Expected)>
            {
                ("-32602 ping params name not text", Request("1", "ping", """{"\ud800":1}"""), PingParamsRefusal),
                ("-32602 tools/list params name not text", Request("\"t\"", "tools/list", """{"\udc00":1}"""),
                    """{"jsonrpc":"2.0","id":"t","error":{"code":-32602,"message":"invalid_params: params member name is not valid text"}}"""),
                ("-32700 raw lone surrogate", "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"ping\",\"" + lone + "\":1}", RawLineRefusal),
                ("escaped surrogate pair id", """{"jsonrpc":"2.0","id":"\ud83d\ude00","method":"ping"}""", PairIdEcho),
                ("escaped surrogate pair id, upper hex", """{"jsonrpc":"2.0","id":"\uD83D\uDE00","method":"ping"}""", PairIdEcho),
                ("raw surrogate pair id", "{\"jsonrpc\":\"2.0\",\"id\":\"" + pair + "\",\"method\":\"ping\"}", PairIdEcho),
                ("ping with empty params", Request("40", "ping", "{}"), """{"jsonrpc":"2.0","id":40,"result":{}}"""),
                ("ping with a params member", Request("41", "ping", """{"x":1,"_meta":{"progressToken":1}}"""), """{"jsonrpc":"2.0","id":41,"result":{}}"""),
                ("ping with array params", Request("42", "ping", "[1]"), """{"jsonrpc":"2.0","id":42,"result":{}}"""),
                ("malformed JSON", """{"jsonrpc":"2.0","id":43,""", """{"jsonrpc":"2.0","id":null,"error":{"code":-32700,"message":"parse_error"}}"""),
                ("raw U+FFFD in a member name", "{\"jsonrpc\":\"2.0\",\"id\":44,\"method\":\"ping\",\"\uFFFD\":1}", """{"jsonrpc":"2.0","id":44,"result":{}}"""),
            };
            var differing = new List<string>();
            foreach (var (label, line, expected) in exact)
            {
                string response;
                try { response = server.Handle(line) ?? "none"; }
                catch (Exception error) { response = "threw " + error.GetType().Name + ": " + error.Message; }
                if (response != expected) differing.Add(label + " => " + response);
            }
            Check(differing.Count == 0, "refusal, surrogate-pair id and well-formed response bytes are exact | " + string.Join(" ; ", differing));
            // P10-40: compared against literal bytes (initialize) and a separate server's plain tools/list, not this server's.
            var metaInit = server.Handle(Request("50", "initialize", "{" + Init + ",\"_meta\":{\"\\ud800\":1}}"));
            Check(metaInit == InitializeBytes("50"), "initialize with a lone surrogate inside _meta answers the literal initialize bytes | " + Short(metaInit ?? "none"));
            var cursorList = server.Handle(Request("51", "tools/list", """{"cursor":"x"}"""));
            Check(ToolsListMatches(cursorList, "51"), "tools/list with a valid params object answers the plain tools/list bytes of a separate server | " + Short(cursorList ?? "none"));
        }

        // ---- 4. the real Release Bim.Mcp.dll over stdio ----
        {
            var mcpDll = Path.Combine(root, "interfaces", "mcp", "bin", "Release", "net8.0", "Bim.Mcp.dll");
            // P10-38: the dll is a named precondition; without it the process is never launched (one failure, not two).
            var dllExists = File.Exists(mcpDll);
            Check(dllExists, "precondition: the Release Bim.Mcp.dll exists, else the stdio process is not launched (" + mcpDll + ")");
            static byte[] Utf8(string text) => System.Text.Encoding.UTF8.GetBytes(text);
            byte[] Concat(params byte[][] parts) => parts.SelectMany(part => part).ToArray();
            var wtf8Lone = new byte[] { 0xED, 0xA0, 0x80 };
            var utf8Pair = new byte[] { 0xF0, 0x9F, 0x98, 0x80 };
            var replaced = "\uFFFD\uFFFD\uFFFD";
            var lines = new List<(string Label, byte[] Line, string Expected)>
            {
                // P10-34 refusals (exact bytes pinned in RunP10_34)
                ("-32600 repeated member", Utf8("""{"jsonrpc":"2.0","id":6,"method":"ping","method":"tools/list"}"""),
                    """{"jsonrpc":"2.0","id":6,"error":{"code":-32600,"message":"invalid_request: repeated member method"}}"""),
                ("-32600 repeated id", Utf8("""{"jsonrpc":"2.0","id":1,"id":2,"method":"ping"}"""),
                    """{"jsonrpc":"2.0","id":null,"error":{"code":-32600,"message":"invalid_request: repeated member id"}}"""),
                ("-32602 repeated params member", Utf8(Request("20", "tools/call", """{"name":"p10_33_unknown","name":"validate","arguments":{"project":{}}}""")),
                    """{"jsonrpc":"2.0","id":20,"error":{"code":-32602,"message":"invalid_params: repeated params member name"}}"""),
                ("-32600 member name not text", Utf8("""{"jsonrpc":"2.0","id":1,"method":"ping","\ud800":1}"""),
                    """{"jsonrpc":"2.0","id":1,"error":{"code":-32600,"message":"invalid_request: member name is not valid text"}}"""),
                ("-32600 method not text", Utf8("""{"jsonrpc":"2.0","id":"m","method":"\ud800"}"""),
                    """{"jsonrpc":"2.0","id":"m","error":{"code":-32600,"message":"invalid_request: method is not valid text"}}"""),
                ("-32602 params member name not text", Utf8(Request("21", "tools/call", """{"name":"validate","\ud800":1}""")),
                    """{"jsonrpc":"2.0","id":21,"error":{"code":-32602,"message":"invalid_params: params member name is not valid text"}}"""),
                ("-32602 name not text", Utf8(Request("22", "tools/call", """{"name":"\ud800"}""")),
                    """{"jsonrpc":"2.0","id":22,"error":{"code":-32602,"message":"invalid_params: name is not valid text"}}"""),
                // P10-36
                // P10-40: every line has its own id (the per-line comparison is keyed by id)
                ("-32602 ping params name not text", Utf8(Request("64", "ping", """{"\ud800":1}""")),
                    """{"jsonrpc":"2.0","id":64,"error":{"code":-32602,"message":"invalid_params: params member name is not valid text"}}"""),
                ("escaped surrogate pair id", Utf8("""{"jsonrpc":"2.0","id":"e\ud83d\ude00","method":"ping"}"""), """{"jsonrpc":"2.0","id":"e\uD83D\uDE00","result":{}}"""),
                ("raw UTF-8 surrogate pair id", Concat(Utf8("{\"jsonrpc\":\"2.0\",\"id\":\""), utf8Pair, Utf8("\",\"method\":\"ping\"}")), PairIdEcho),
                ("WTF-8 lone surrogate member name", Concat(Utf8("{\"jsonrpc\":\"2.0\",\"id\":60,\"method\":\"ping\",\""), wtf8Lone, Utf8("\":1}")), """{"jsonrpc":"2.0","id":60,"result":{}}"""),
                ("WTF-8 lone surrogate in method", Concat(Utf8("{\"jsonrpc\":\"2.0\",\"id\":61,\"method\":\"ping"), wtf8Lone, Utf8("\"}")),
                    """{"jsonrpc":"2.0","id":61,"error":{"code":-32601,"message":"method_not_found"}}"""),
                ("WTF-8 lone surrogate id", Concat(Utf8("{\"jsonrpc\":\"2.0\",\"id\":\""), wtf8Lone, Utf8("\",\"method\":\"ping\"}")),
                    "{\"jsonrpc\":\"2.0\",\"id\":\"" + replaced + "\",\"result\":{}}"),
                // P10-38
                ("-32602 ping repeated params member", Utf8(Request("63", "ping", """{"x":1,"\u0078":2}""")), P10_38PingRefusal),
                ("ping", Utf8("""{"jsonrpc":"2.0","id":62,"method":"ping"}"""), """{"jsonrpc":"2.0","id":62,"result":{}}"""),
            };
            var wtf8Id = IdKey(lines.Single(line => line.Label == "WTF-8 lone surrogate id").Expected);
            var expectedKeys = lines.Select(line => IdKey(line.Expected)).ToList();
            Check(expectedKeys.Distinct(StringComparer.Ordinal).Count() == lines.Count, "fixture: every stdio line has its own response id | " + string.Join(" ", expectedKeys));
            var stdin = lines.SelectMany(line => line.Line.Concat(new byte[] { (byte)'\n' })).ToArray();
            byte[] stdout = [];
            var stderr = "";
            var exit = -1;
            // P10-50: launched through Launch, the one launcher this file shares with the P10-48 Cli (async read, kill and
            // wait on timeout); stdin is written then closed at once.
            if (dllExists)
            {
                try
                {
                    var launched = Launch(mcpDll, stdin, 120000, 0, Array.Empty<string>());
                    if (launched.TimedOut) stderr = "<timed out after 120000 ms, killed (exited " + launched.KilledExited + ")> stderr " + BoundedStderr(launched.Stderr, launched.StderrChars);
                    else { stdout = launched.Stdout; stderr = launched.Stderr; exit = launched.Exit; }
                }
                catch (Exception error) { stderr = "threw " + error.GetType().Name + ": " + error.Message; }
            }
            var expectedBytes = System.Text.Encoding.UTF8.GetBytes(string.Concat(lines.Select(line => line.Expected + "\n")));
            // P10-40: each response line is matched to its request line by id, so a missing or extra line names that line only.
            var answer = System.Text.Encoding.UTF8.GetString(stdout);
            var got = answer.Split('\n').ToList();
            if (answer.EndsWith('\n')) got.RemoveAt(got.Count - 1);
            else if (got.Count > 0 && got[^1].Length == 0) got.RemoveAt(got.Count - 1);
            var byKey = got.GroupBy(IdKey, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.ToList(), StringComparer.Ordinal);
            var differing = new List<string>();
            foreach (var (label, _, expected) in lines)
            {
                var key = IdKey(expected);
                if (!byKey.TryGetValue(key, out var answered)) differing.Add(label + " (id " + key + ") => <missing>");
                else if (answered.Count != 1 || answered[0] != expected) differing.Add(label + " (id " + key + ") => " + string.Join(" | ", answered));
            }
            foreach (var (key, answered) in byKey)
                if (!expectedKeys.Contains(key, StringComparer.Ordinal)) differing.Add("unexpected (id " + key + ") => " + string.Join(" | ", answered));
            if (dllExists)
            {
                Check(exit == 0 && differing.Count == 0,
                    "the real Bim.Mcp.dll over stdio answers each P10-34, P10-36 and P10-38 line byte for byte, matched by id (exit " + exit.ToString(CultureInfo.InvariantCulture) + ", "
                    + got.Count.ToString(CultureInfo.InvariantCulture) + " lines, expected " + lines.Count.ToString(CultureInfo.InvariantCulture) + ") | differing: "
                    + string.Join(" ; ", differing) + " | hex of the WTF-8 id line (id " + wtf8Id + "): " + (byKey.TryGetValue(wtf8Id, out var wtf8Lines) ? Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes(wtf8Lines[0])) : "-") + " | stderr: " + Short(stderr));
                // P10-42: run only when every per-id line matched (a missing or wrong line already failed once above); then a
                // difference here is order or framing.
                if (differing.Count == 0)
                    Check(stdout.AsSpan().SequenceEqual(expectedBytes), "the stdio responses come in request order, one LF-terminated line each (" + stdout.Length.ToString(CultureInfo.InvariantCulture)
                        + " bytes, expected " + expectedBytes.Length.ToString(CultureInfo.InvariantCulture) + ") | " + Short(string.Join(" ", got.Select(IdKey))));
            }
        }

        // ---- 5. static ----
        {
            var source = DocUpdateLinkTests.CodeOf(File.ReadAllText(Path.Combine(root, "interfaces", "mcp", "McpServer.cs")));
            string Body(string start, string next)
            {
                var from = source.IndexOf(start, StringComparison.Ordinal);
                var to = from < 0 ? -1 : source.IndexOf(next, from, StringComparison.Ordinal);
                return from < 0 || to < 0 ? "" : source[from..to];
            }
            var handle = Body("public string? Handle(", "public static void Run(");
            var size = handle.IndexOf("request_too_large", StringComparison.Ordinal);
            var text = handle.IndexOf("line is not valid text", StringComparison.Ordinal);
            var parse = handle.IndexOf("JsonDocument.Parse(", StringComparison.Ordinal);
            Check(size > 0 && text > size && parse > text, "Handle checks the line as text after the size check and before parsing | "
                + string.Join(" ", new[] { size, text, parse }.Select(i => i.ToString(CultureInfo.InvariantCulture))));
            var dispatch = Body("string? Dispatch(", "static JsonObject Initialize(");
            var notification = dispatch.IndexOf("if (!hasId) return null;", StringComparison.Ordinal);
            var paramsText = dispatch.IndexOf("params member name is not valid text", StringComparison.Ordinal);
            var switchAt = dispatch.IndexOf("switch (method)", StringComparison.Ordinal);
            Check(notification > 0 && paramsText > notification && switchAt > paramsText, "Dispatch checks other methods' params names as text after the notification return, before the method switch | "
                + string.Join(" ", new[] { notification, paramsText, switchAt }.Select(i => i.ToString(CultureInfo.InvariantCulture))));
        }

        RunP10_38(root, check);
    }

    public const string P10_38PingRefusal = """{"jsonrpc":"2.0","id":63,"error":{"code":-32602,"message":"invalid_params: repeated params member x"}}""";

    // P10-38: a params member given more than once on initialize, ping or tools/list. Oracle, through McpServer.Handle with
    // a counting Revit transport:
    //   1. Measurement (the probe): each case's outcome is reported in the failure message (before the fix: ignored).
    //   2. After the fix: a repeated params member (also a \u-escaped spelling of the same name, also _meta) on those methods
    //      is -32602 "invalid_params: repeated params member <name>" with the id, as tools/call does (P10-33); a params
    //      member name that is not valid text keeps the P10-36 refusal (checked first). Pinned as measured with the reason:
    //      a notification's and an unknown method's params are never read (none / -32601); members repeated inside _meta
    //      (one level down) are never read, compared or echoed (answered); array params are not an object (answered).
    //   3. Exact bytes: one refusal per method and well-formed neighbours.
    //   4. Static: Dispatch checks repeated params members of the other methods after their text check, before the switch.
    static void RunP10_38(string root, Action<bool, string> check)
    {
        void Check(bool condition, string name) => check(condition, "P10-38 repeated params members of other methods: " + name);
        var sends = 0;
        var server = new McpServer(RevitCommandCatalogue.All, RevitCommandPolicy.None, (pipe, line) => { sends++; return null; }, null);
        static string Request(string id, string method, string parameters) => "{\"jsonrpc\":\"2.0\",\"id\":" + id + ",\"method\":\"" + method + "\",\"params\":" + parameters + "}";
        const string Init = "\"protocolVersion\":\"2024-11-05\",\"capabilities\":{},\"clientInfo\":{\"name\":\"p10-38\",\"version\":\"0\"}";
        static string Outcome(string? response)
        {
            if (response is null) return "none";
            var node = JsonNode.Parse(response)!.AsObject();
            var id = node["id"]?.ToJsonString() ?? "null";
            if (node["error"] is JsonObject error)
                return error["code"]!.GetValue<int>().ToString(CultureInfo.InvariantCulture) + ":" + error["message"]!.GetValue<string>() + "@" + id;
            if (node["result"] is JsonObject) return "result@" + id;
            return "other:" + response;
        }
        string Safe(string line)
        {
            try { return Outcome(server.Handle(line)); }
            catch (Exception error) { return "threw " + error.GetType().Name + ": " + error.Message; }
        }
        static string Refused(string name, string id) => "-32602:" + ParamsPrefix + name + "@" + id;

        var cases = new List<(string Label, string Line, string Expected)>
        {
            ("P1 ping x twice", Request("1", "ping", """{"x":1,"x":2}"""), Refused("x", "1")),
            ("P2 ping x twice escaped", Request("2", "ping", """{"x":1,"\u0078":2}"""), Refused("x", "2")),
            ("P3 ping _meta twice", Request("\"p\"", "ping", """{"_meta":{},"_meta":{"progressToken":1}}"""), Refused("_meta", "\"p\"")),
            ("P4 initialize protocolVersion twice", Request("3", "initialize", "{" + Init + ",\"protocolVersion\":\"2025-06-18\"}"), Refused("protocolVersion", "3")),
            ("P5 initialize capabilities twice escaped", Request("4", "initialize", "{" + Init + ",\"\\u0063apabilities\":{}}"), Refused("capabilities", "4")),
            ("P6 initialize clientInfo twice first", Request("5", "initialize", "{\"clientInfo\":{}," + Init + "}"), Refused("clientInfo", "5")),
            ("P7 tools/list cursor twice", Request("6", "tools/list", """{"cursor":"a","cursor":"b"}"""), Refused("cursor", "6")),
            ("P8 tools/list cursor twice escaped", Request("\"l\"", "tools/list", """{"\u0063ursor":"a","cursor":"a"}"""), Refused("cursor", "\"l\"")),
            ("P9 tools/list two names repeated", Request("7", "tools/list", """{"a":1,"b":1,"b":2,"a":2}"""), Refused("b", "7")),
            ("P10 tools/list lone name repeated stays not-text", Request("8", "tools/list", """{"cursor":"x","cursor":"y","\ud800":1}"""), "-32602:" + ParamsNotText + "@8"),
            // pinned as measured: never read
            ("N1 notification params member twice", """{"jsonrpc":"2.0","method":"notifications/initialized","params":{"x":1,"x":2}}""", "none"),
            ("N2 unknown method params member twice", Request("9", "resources/list", """{"x":1,"x":2}"""), "-32601:method_not_found@9"),
            ("N3 ping repeated inside _meta", Request("10", "ping", """{"_meta":{"a":1,"a":2}}"""), "result@10"),
            ("N4 tools/list array params", Request("11", "tools/list", "[1,1]"), "result@11"),
            // unchanged: tools/call keeps its own check
            ("C1 tools/call name twice", Request("12", "tools/call", """{"name":"p10_38_unknown","name":"validate"}"""), Refused("name", "12")),
        };
        var measured = new List<string>();
        var bad = new List<string>();
        foreach (var (label, line, expected) in cases)
        {
            var outcome = Safe(line);
            measured.Add(label + " => " + outcome);
            if (outcome != expected) bad.Add(label + " (expected " + expected + ")");
        }
        Check(bad.Count == 0 && sends == 0,
            "a repeated params member on initialize/ping/tools/list is refused -32602 with the id like tools/call, no transport send (sends "
            + sends.ToString(CultureInfo.InvariantCulture) + ") | failing " + bad.Count.ToString(CultureInfo.InvariantCulture) + ": " + string.Join(", ", bad)
            + " | measured: " + string.Join(" ; ", measured));

        // ---- 3. exact bytes ----
        {
            var exact = new List<(string Label, string Line, string? Expected)>
            {
                ("ping repeated escaped", Request("63", "ping", """{"x":1,"\u0078":2}"""), P10_38PingRefusal),
                ("initialize repeated", Request("\"i\"", "initialize", "{" + Init + ",\"protocolVersion\":\"x\"}"),
                    """{"jsonrpc":"2.0","id":"i","error":{"code":-32602,"message":"invalid_params: repeated params member protocolVersion"}}"""),
                ("tools/list repeated", Request("21", "tools/list", """{"cursor":"a","cursor":"a"}"""),
                    """{"jsonrpc":"2.0","id":21,"error":{"code":-32602,"message":"invalid_params: repeated params member cursor"}}"""),
                ("ping distinct members", Request("22", "ping", """{"x":1,"y":1,"_meta":{"progressToken":1}}"""), """{"jsonrpc":"2.0","id":22,"result":{}}"""),
                ("initialize distinct members", Request("20", "initialize", "{" + Init + "}"), InitializeBytes("20")),
            };
            var differing = new List<string>();
            foreach (var (label, line, expected) in exact)
            {
                string response;
                try { response = server.Handle(line) ?? "none"; }
                catch (Exception error) { response = "threw " + error.GetType().Name + ": " + error.Message; }
                if (expected is null || response != expected) differing.Add(label + " => " + response);
            }
            // P10-40: a separate server's plain tools/list in the literal envelope, not this server's own answer.
            var cursorList = server.Handle(Request("23", "tools/list", """{"cursor":"x","_meta":{}}"""));
            if (!ToolsListMatches(cursorList, "23")) differing.Add("tools/list distinct members differ from the plain tools/list of a separate server => " + (cursorList is { Length: > 300 } ? cursorList[..300] + "..." : cursorList ?? "none"));
            Check(differing.Count == 0, "refusal and well-formed response bytes are exact | " + string.Join(" ; ", differing));
        }

        // ---- 4. static ----
        {
            var source = DocUpdateLinkTests.CodeOf(File.ReadAllText(Path.Combine(root, "interfaces", "mcp", "McpServer.cs")));
            var from = source.IndexOf("string? Dispatch(", StringComparison.Ordinal);
            var to = from < 0 ? -1 : source.IndexOf("static JsonObject Initialize(", from, StringComparison.Ordinal);
            var dispatch = from < 0 || to < 0 ? "" : source[from..to];
            var text = dispatch.IndexOf("params member name is not valid text", StringComparison.Ordinal);
            var repeated = dispatch.IndexOf("repeated params member ", StringComparison.Ordinal);
            var switchAt = dispatch.IndexOf("switch (method)", StringComparison.Ordinal);
            Check(text > 0 && repeated > text && switchAt > repeated, "Dispatch checks other methods' repeated params members after their text check, before the method switch | "
                + string.Join(" ", new[] { text, repeated, switchAt }.Select(i => i.ToString(CultureInfo.InvariantCulture))));
        }

        RunP10_40(root, check);
    }

    // P10-42: the server identity the initialize bytes carry. One source (McpServer.ServerName/ServerVersion), pinned to
    // these literals by one named check in RunP10_40, so a version bump fails that check alone, not every initialize case.
    public const string ExpectedServerName = "bim-agentic-os";
    public const string ExpectedServerVersion = "0.1.0";

    // P10-40 helpers. The literal initialize response for a request id (the JSON text of the id); name and version come
    // from McpServer (asserted against ExpectedServerName/ExpectedServerVersion, P10-42).
    public static string InitializeBytes(string id) =>
        "{\"jsonrpc\":\"2.0\",\"id\":" + id + ",\"result\":{\"protocolVersion\":\"2024-11-05\",\"capabilities\":{\"tools\":{}},\"serverInfo\":{\"name\":\""
        + McpServer.ServerName + "\",\"version\":\"" + McpServer.ServerVersion + "\"}}}";

    // The literal unknown_tool result for a request id (it carries no server name or version).
    public static string UnknownToolBytes(string id) =>
        "{\"jsonrpc\":\"2.0\",\"id\":" + id + ",\"result\":{\"content\":[{\"type\":\"text\",\"text\":\"{\\\"status\\\":\\\"failed\\\",\\\"code\\\":\\\"unknown_tool\\\"}\"}],\"isError\":true}}";

    // A tools/list response is the literal envelope around a non-empty tools array and equals the plain (no params)
    // tools/list of a separate, fresh server with the same catalogue and policy. The tool list itself is owned by the
    // listing tests; this proves the params were not read.
    static bool ToolsListMatches(string? response, string id)
    {
        var fresh = new McpServer(RevitCommandCatalogue.All, RevitCommandPolicy.None, (pipe, line) => null, null);
        var plain = fresh.Handle("{\"jsonrpc\":\"2.0\",\"id\":" + id + ",\"method\":\"tools/list\"}");
        var prefix = "{\"jsonrpc\":\"2.0\",\"id\":" + id + ",\"result\":{\"tools\":[{\"name\":\"";
        return response is not null && response == plain && response.StartsWith(prefix, StringComparison.Ordinal) && response.EndsWith("}]}}", StringComparison.Ordinal);
    }

    // The JSON text of a response line's id ("null" for a null id), or a marker when the line has none or is not JSON.
    static string IdKey(string line)
    {
        try { return JsonNode.Parse(line) is JsonObject node && node.ContainsKey("id") ? node["id"]?.ToJsonString() ?? "null" : "<no id: " + line + ">"; }
        catch (Exception) { return "<not JSON: " + line + ">"; }
    }

    // P10-50: the one child-process launcher of this file, shared by the P10-36 stdio run and the P10-48 Cli. stdout is
    // read asynchronously as bytes and stderr as text, so a child that keeps a stream open cannot block a synchronous
    // read; stdin gets the given bytes, then is closed at once (releaseStdinMs 0) or after releaseStdinMs by a release
    // task that is cancelled when the process ends, so it never outlives the launch (Release: its status afterwards). On
    // timeout the process tree is killed and waited for (KilledExited); stdout is not read then. P10-52: stderr is kept
    // on timeout too (what the killed child wrote, waited for at most 5 s), so a timeout message can report it.
    // P10-54: environment, when given, is added to the child's environment (the stderr self-tests set COREHOST_TRACE=1
    // so the child writes host trace text to stderr; the parity and stdio runs pass none).
    // P10-56: a null value removes that variable from the child's environment. stderr is read by ReadBounded: at most
    // StderrKeep chars are kept in memory (Stderr), every char is counted (StderrChars), so a long host trace is not held
    // whole; BoundedStderr(Stderr, StderrChars) states the full size. P10-58: on timeout, stderr not read in time is
    // KilledStderr's marker with no written char counted. P10-62: StderrPairCut records that ReadBounded's cut fell
    // between the halves of a surrogate pair (the high half dropped, Stderr is then StderrKeep - 1 chars).
    internal readonly record struct Launched(byte[] Stdout, string Stderr, int Exit, bool TimedOut, bool KilledExited, TaskStatus Release, long StderrChars, bool StderrPairCut);

    static Launched Launch(string dll, byte[] stdin, int timeoutMs, int releaseStdinMs, IEnumerable<string> arguments, IReadOnlyDictionary<string, string?>? environment = null)
    {
        var dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } host ? host : "dotnet";
        var start = new System.Diagnostics.ProcessStartInfo(dotnet) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        if (environment is not null)
            foreach (var (name, value) in environment)
            {
                if (value is null) start.Environment.Remove(name);
                else start.Environment[name] = value;
            }
        start.ArgumentList.Add(dll);
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = System.Diagnostics.Process.Start(start) ?? throw new InvalidOperationException("process did not start: " + dotnet);
        using var collected = new MemoryStream();
        var reading = process.StandardOutput.BaseStream.CopyToAsync(collected);
        var errors = ReadBounded(process.StandardError, StderrKeep);
        var input = process.StandardInput.BaseStream;
        using var release = new CancellationTokenSource();
        var releasing = Task.CompletedTask;
        TaskStatus Ended()
        {
            release.Cancel();
            try { releasing.Wait(5000); } catch (AggregateException) { }
            return releasing.Status;
        }
        try
        {
            try { input.Write(stdin); input.Flush(); } catch (IOException) { }
            if (releaseStdinMs <= 0) CloseInput(input);
            else releasing = ReleaseAfter(input, releaseStdinMs, release.Token);
            if (!process.WaitForExit(timeoutMs))
            {
                try { process.Kill(true); } catch (InvalidOperationException) { }
                var exited = process.WaitForExit(10000);
                var (written, writtenChars, writtenCut) = KilledStderr(errors, 5000);
                return new Launched([], written, -1, true, exited, Ended(), writtenChars, writtenCut);
            }
            process.WaitForExit();
            reading.Wait();
            var (kept, chars, pairCut) = errors.Result;
            return new Launched(collected.ToArray(), kept, process.ExitCode, false, true, Ended(), chars, pairCut);
        }
        finally { release.Cancel(); }
    }

    // P10-52: a child's stderr as reported in a measured entry or a timeout message, bounded (the head kept, the full
    // length stated). P10-56: chars, when given, is the full length the child wrote (the text may be only its kept head).
    internal const int StderrBound = 600;
    // P10-56: at most this many chars of a child's stderr are kept in memory (the rest is counted, not kept).
    internal const int StderrKeep = 4096;
    // P10-60: the head is cut by the same rule as ReadBounded: a cut that leaves a high surrogate last drops it too
    // (StderrBound - 1 chars), so a surrogate pair is never split; text without surrogates reads as before.
    internal static string BoundedStderr(string text, long chars = -1)
    {
        var total = Math.Max(chars, text.Length);
        if (text.Length <= StderrBound && total == text.Length) return text;
        var cut = Math.Min(StderrBound, text.Length);
        if (cut < total && cut > 0 && char.IsHighSurrogate(text[cut - 1])) cut--;
        return text[..cut] + "...(" + total.ToString(CultureInfo.InvariantCulture) + " chars)";
    }

    // P10-56: reads a stream to its end, keeping at most keep chars (the head) and counting every char.
    // P10-62: PairCut records that the cut dropped a high half (so a kept keep - 1 is told from a short ASCII head).
    internal static async Task<(string Kept, long Chars, bool PairCut)> ReadBounded(TextReader reader, int keep)
    {
        var kept = new System.Text.StringBuilder();
        var buffer = new char[4096];
        long chars = 0;
        int read;
        while ((read = await reader.ReadAsync(buffer.AsMemory()).ConfigureAwait(false)) > 0)
        {
            if (kept.Length < keep) kept.Append(buffer, 0, Math.Min(read, keep - kept.Length));
            chars += read;
        }
        // P10-58: a cut between the two halves of a surrogate pair (inside one read or between reads) drops the high half
        // too, so the kept head never ends on a lone high surrogate (it is then keep - 1 chars); every char is still counted.
        var pairCut = chars > kept.Length && kept.Length > 0 && char.IsHighSurrogate(kept[kept.Length - 1]);
        if (pairCut) kept.Length--;
        return (kept.ToString(), chars, pairCut);
    }

    // P10-60: the kept head's length as ReadBounded leaves it: all chars when they fit, else keep chars, or keep - 1
    // when the cut fell between the halves of a surrogate pair (the high half dropped); never a lone high surrogate last.
    // P10-62: keep - 1 only when pairCut (ReadBounded's recorded PairCut) says the cut fell on a pair: an ASCII head of
    // keep - 1 with no pair cut recorded is wrong, and so is keep chars with one recorded; no pair cut when all fit.
    internal static bool KeptHeadOk(string kept, long chars, int keep, bool pairCut) =>
        chars >= kept.Length && (chars > keep ? kept.Length == (pairCut ? keep - 1 : keep) : kept.Length == chars && !pairCut)
        && !(chars > kept.Length && kept.Length > 0 && char.IsHighSurrogate(kept[^1]));

    // P10-60: the declarations of a local named name in code (comments removed): every one is a using declaration
    // (using var name =, or using with the type), and there is at least one.
    // P10-62: a declaration is the name (a whole word; literals are kept, so a planted snippet starts each name at a
    // literal's opening quote, which is not a type) after a type
    // (TypeBefore, as for Start: an identifier other than a call keyword or out, a generic close >, an array ], a
    // nullable ?) and before =, ;, , or ) (an initializer, none, a further declarator, a pattern or catch variable), so
    // a nullable, generic or array type and a declaration with no initializer count. It is a using declaration when its
    // statement (from the previous ;, { or }) starts with using (or await using) not followed by (; a using statement
    // using (var name = ...) is not one. Stated limits: a second declarator (using var a = x, name = y) and a
    // deconstruction (var (a, name) = ...) are not seen (a comparison a > name; is not a declaration: GenericClose).
    // P10-64: a later declarator is seen (LaterDeclarator): the name after a comma at its statement's top level (parens,
    // brackets and braces closed, literals skipped by LiteralEnd) whose first declarator's name follows a type, so
    // using var a = x, name = y passes and var a = x, name = y reds; a comma inside a call, tuple or collection is a
    // use. Stated limits (fail closed, self-tested): an attribute or a label before using reads as a plain declaration
    // (the statement does not start with using); a deconstruction is still not seen.
    // P10-66: the statement start is the last ;, { or } outside a literal (StatementStart), so a ; or brace inside a
    // string before the name does not cut the statement; a generic type's comma before the first declarator
    // (Dictionary<int, string> a = x, name = y) is inside angle brackets, not a declarator comma.
    // P10-68: the statement starts are found once per source (StatementStarts, one scan) and each lookup is a binary
    // search, so the cost is one CodeOf, one scan and per match a log lookup plus LaterDeclarator's scan of that one
    // statement (the match and start counts on this file are printed by the self-test). Fail closed (false) when an
    // interpolated literal is cut in a hole (HoleCut: CodeOf's quoted-literal-in-a-hole limit can hide a ; and so a
    // later plain declarator).
    // P10-70: a HoleCut fail-closed is reported by name: HoleCut is the cut literal's text (null when none), and the
    // self-test lists it for each planted snippet it fails. Stated (not an annotation): this file's start and match
    // counts are printed in the self-test's PASS line (the job log and mcp-contract.log in the verification-evidence
    // artifact), not as an Actions annotation: Actions keeps at most ten notice annotations per step, the verify step's
    // other gates already spend that budget, and a warning would mark every green run.
    // P10-72: reworded without a run figure (the earlier count named one run's annotations, not a checked fact).
    static readonly System.Text.RegularExpressions.Regex UsingStatementStart = new(@"\A(?:await\s+)?using\s+(?!\(|static\b)");
    static bool UsingDeclared(string source, string name) => UsingDeclaration(source, name).Declared;
    internal static (bool Declared, int Matches, int Starts, string? HoleCut) UsingDeclaration(string source, string name)
    {
        var code = DocUpdateLinkTests.CodeOf(source);
        var starts = StatementStarts(code);
        var matches = NameMatches(code, name);
        if (HoleCut(code) is { } cut) return (false, matches.Count, starts.Length, cut);
        var declarations = 0;
        foreach (System.Text.RegularExpressions.Match found in matches)
        {
            if (!TypeBefore(code, found.Index, OutKeyword) && !LaterDeclarator(code, starts, found.Index)) continue;
            declarations++;
            var start = StatementStart(starts, found.Index);
            if (!UsingStatementStart.IsMatch(code[start..found.Index].Trim())) return (false, matches.Count, starts.Length, null);
        }
        return (declarations > 0, matches.Count, starts.Length, null);
    }
    static System.Text.RegularExpressions.MatchCollection NameMatches(string code, string name) => System.Text.RegularExpressions.Regex.Matches(code,
        @"(?<![A-Za-z0-9_@])" + System.Text.RegularExpressions.Regex.Escape(name) + @"(?![A-Za-z0-9_])\s*(?:=(?![=>])|[;,)])");

    // P10-68: an interpolated literal ($ before its opening quote, an @ allowed on either side) that holds more { than }
    // as CodeOf reads it (LiteralEnd) was cut inside a hole by a quoted literal there (CodeOf's stated limit); the rest of
    // the hole is then read as code, so a ; in it could cut the statement. P10-68 counted the braces (P10-70 reads them,
    // below).
    // P10-70: the result is the cut literal's text (from its first $ or @ to LiteralEnd's end), null when none. The
    // braces are read by the C# rules instead of counted (an escaped }} before a cut hole hid the cut, a fail-open, and
    // an escaped {{ or a $$ raw literal's single { read as one): with one $ a {{ or }} outside a hole is an escaped brace
    // (text) and a single { opens a hole ({{{ is an escape then a hole); with n $ (a raw literal) a run of fewer than n {
    // is text and a run of n or more opens a hole. Inside a hole braces nest (a lambda body, an initializer), a char
    // literal is skipped (a '}' does not close the hole) and the hole closes on its own } (with up to n - 1 more of the
    // run). The literal is cut when LiteralEnd's end comes inside a hole. Stated limit: a } outside a hole that is not
    // part of an escape (not valid C#) is skipped as text.
    // P10-72: that limit is planted (a lone } before a cut hole still reports the cut, a lone } alone cuts nothing).
    // With n $ an opening run of more than n { is its braces beyond n as text then a hole, and a closing run longer than n
    // closes the hole on its first n and leaves the rest as text (both planted, also before a later cut hole). A
    // single-$ raw literal is read with the one-$ escape rule (its {{ is text; not valid C#, where such a literal holds
    // no text brace) and a single { opens a hole (planted: a hole cut by the closing quote run and one holding a quote).
    // A verbatim "" inside a hole is read by LiteralEnd as an escaped quote (C# reads an empty string there); the
    // literal's end is the same, so HoleCut cuts nothing (planted).
    // P10-74: stated limit, planted: with n $ a run of 2n or more { (not valid C#: at most n - 1 text braces may precede
    // a hole) opens one hole like any run of n or more, and a closing run of 2n closes it on its first n and leaves n as
    // text; a single-$ raw {{ is read as text (an even run), planted alone and before a single { that opens a cut hole.
    // P10-78: the literals are walked by LiteralSpans.
    internal static string? HoleCut(string code)
    {
        foreach (var span in LiteralSpans(code))
            if (code[span.Start] == '"' && InterpolatedCut(code, span.Start, span.End) is { } cut) return cut;
        return null;
    }

    // P10-70: the text of the interpolated literal whose opening quote is at quote and which LiteralEnd ends at end, when
    // end comes inside one of its holes; null when it is not interpolated or no hole is open at its end.
    static string? InterpolatedCut(string code, int quote, int end)
    {
        var first = quote - 1;
        if (first >= 0 && code[first] == '@') first--;
        var dollars = 0;
        while (first >= 0 && code[first] == '$')
        {
            dollars++;
            first--;
        }
        if (dollars == 0) return null;
        if (first >= 0 && code[first] == '@') first--;
        var quotes = BraceRun(code, quote, end, '"', int.MaxValue);
        var depth = 0;
        for (var at = quote + (quotes >= 3 ? quotes : 1); at < end; at++)
        {
            var c = code[at];
            if (depth > 0)
            {
                if (c == '\'')
                {
                    var close = LiteralEnd(code, at);
                    if (close >= end) break;
                    at = close - 1;
                }
                else if (c == '{') depth++;
                else if (c == '}' && --depth == 0) at += BraceRun(code, at, end, '}', dollars) - 1;
                continue;
            }
            if (c != '{' && c != '}') continue;
            var braces = BraceRun(code, at, end, c, int.MaxValue);
            if (c == '{' && (dollars == 1 ? braces % 2 == 1 : braces >= dollars)) depth = 1;
            at += braces - 1;
        }
        return depth > 0 ? code[(first + 1)..end] : null;
    }

    // P10-70: the length of the run of c starting at at, before end and at most max long.
    static int BraceRun(string code, int at, int end, char c, int max)
    {
        var length = 0;
        while (at + length < end && length < max && code[at + length] == c) length++;
        return length;
    }

    // P10-74: the literal pieces of code that BareStart matches, each literal read by LiteralEnd (CodeOf's grammar). The
    // scan starts each piece at its bare opening quote and hands the $ or @ prefix to LiteralEnd, which reads it by
    // looking back from that quote (a verbatim or raw literal is read as such, planted), so a piece's text starts at the
    // quote and does not include its prefix.
    // P10-76: the literals are walked by LiteralSpans, shared with StartPatternLiterals.
    internal static List<string> BareStartPieces(string code)
    {
        return LiteralSpans(code).Select(span => code[span.Start..span.End]).Where(text => BareStart.IsMatch(text)).ToList();
    }

    // P10-76: the literal spans of code (each opening quote to LiteralEnd's end, CodeOf's grammar), in order: the one
    // literal walker StartPatternLiterals and BareStartPieces share.
    // P10-78: literalEnd, when given, replaces LiteralEnd only so a self-test can plant a walker bug (a naive next-quote
    // end) and show the walker-independent count catches it; every caller in this file passes none.
    // P10-80: pinned: no LiteralSpans call outside that self-test passes a second argument, and the end delegate is built
    // once per call (before the loop), not once per literal.
    internal static List<(int Start, int End)> LiteralSpans(string code, Func<string, int, int>? literalEnd = null)
    {
        Func<string, int, int> endOf = literalEnd ?? LiteralEnd;
        var spans = new List<(int Start, int End)>();
        for (var at = 0; at < code.Length; at++)
        {
            if (code[at] != '"' && code[at] != '\'') continue;
            var end = endOf(code, at);
            spans.Add((at, end));
            at = end - 1;
        }
        return spans;
    }

    // P10-78: the text of the method whose signature is signature in code, from the signature to its body's matching
    // close brace (or, expression-bodied, its ;), braces counted outside the literals LiteralSpans walks, so the end
    // does not depend on indentation (planted: tab, eight-space and expression bodies). "" when not found.
    // P10-80: stated, planted: a ; at depth 0 before any { ends the text there, so an abstract (or interface, extern,
    // partial) signature yields the signature and its ; with an empty body, not the next method's body.
    internal static string MethodBody(string code, string signature)
    {
        var from = code.IndexOf(signature, StringComparison.Ordinal);
        if (from < 0) return "";
        var spans = LiteralSpans(code);
        var next = 0;
        var depth = 0;
        for (var at = from + signature.Length; at < code.Length; at++)
        {
            while (next < spans.Count && spans[next].End <= at) next++;
            if (next < spans.Count && spans[next].Start <= at)
            {
                at = spans[next].End - 1;
                continue;
            }
            if (code[at] == '{') depth++;
            else if (code[at] == '}' && --depth == 0) return code[from..(at + 1)];
            else if (code[at] == ';' && depth == 0) return code[from..(at + 1)];
        }
        return "";
    }
    static readonly HashSet<string> OutKeyword = new(StringComparer.Ordinal) { "out" };

    // P10-64: the name at index follows a comma at the top level of its statement (from the previous ;, { or }) and that
    // statement's first declarator (its name before the first top-level = or comma) follows a type (TypeBefore).
    // P10-66: the statement starts at StatementStart (literals skipped), and until the first declarator's end is found
    // < and > count as angle-bracket depth, so a generic type's comma (Dictionary<int, string>) is not taken for it.
    // Stated limit: a < before the first = or top-level comma is always read as a generic open (in a declaration it is
    // one; an expression statement with a < and a top-level comma is not valid C#).
    // P10-68: starts is StatementStarts(code), found once per source by the caller. The angle-depth limit is planted:
    // F(a < b, name = c) is a call's comma (depth), a top-level a < b, name = c; swallows the comma (read as a generic
    // open; not valid C#), neither is a declarator.
    static bool LaterDeclarator(string code, int[] starts, int index)
    {
        static bool Word(char c) => char.IsLetterOrDigit(c) || c == '_';
        var comma = index - 1;
        while (comma >= 0 && char.IsWhiteSpace(code[comma])) comma--;
        if (comma < 0 || code[comma] != ',') return false;
        var start = StatementStart(starts, comma);
        var depth = 0;
        var angle = 0;
        var head = -1;
        for (var at = start; at < comma; at++)
        {
            var c = code[at];
            if (c == '"' || c == '\'')
            {
                at = LiteralEnd(code, at) - 1;
                continue;
            }
            if (c is '(' or '[' or '{') depth++;
            else if (c is ')' or ']' or '}') depth--;
            else if (depth == 0 && head < 0 && c == '<') angle++;
            else if (depth == 0 && head < 0 && c == '>' && angle > 0) angle--;
            else if (depth == 0 && angle == 0 && head < 0 && (c == ',' || (c == '=' && at + 1 < code.Length && code[at + 1] != '=' && code[at + 1] != '>'))) head = at;
        }
        if (depth != 0) return false;
        if (head < 0) head = comma;
        var end = head - 1;
        while (end >= start && char.IsWhiteSpace(code[end])) end--;
        var first = end;
        while (first >= start && Word(code[first])) first--;
        return first < end && TypeBefore(code, first + 1, OutKeyword);
    }
    static readonly char[] StatementEnds = ['{', '}', ';'];

    // P10-68: the statement starts of code, found once per source: just after each ;, { or } outside a literal
    // (literals skipped by LiteralEnd, CodeOf's grammar), in increasing order.
    // P10-78: the literals are walked by LiteralSpans (StatementStartScan keeps its own walk as the reference).
    internal static int[] StatementStarts(string code)
    {
        var starts = new List<int>();
        var spans = LiteralSpans(code);
        var next = 0;
        for (var at = 0; at < code.Length; at++)
        {
            if (next < spans.Count && spans[next].Start == at)
            {
                at = spans[next].End - 1;
                next++;
                continue;
            }
            if (Array.IndexOf(StatementEnds, code[at]) >= 0) starts.Add(at + 1);
        }
        return starts.ToArray();
    }

    // P10-68: the start of the statement holding index from the cached starts (a binary search): the last start at or
    // before index, else 0. Equal to StatementStartScan at every index (self-test).
    internal static int StatementStart(int[] starts, int index)
    {
        var found = Array.BinarySearch(starts, index);
        if (found >= 0) return index;
        found = ~found - 1;
        return found < 0 ? 0 : starts[found];
    }

    // P10-66: the start of the statement holding index: just after the last ;, { or } before index that is outside a
    // literal (literals skipped by LiteralEnd, CodeOf's grammar), else 0.
    // P10-68: kept only as the reference the cached StatementStart is compared with (self-test); it scans from 0 on
    // each call.
    internal static int StatementStartScan(string code, int index)
    {
        var start = 0;
        for (var at = 0; at < index; at++)
        {
            var c = code[at];
            if (c == '"' || c == '\'')
            {
                at = LiteralEnd(code, at) - 1;
                continue;
            }
            if (Array.IndexOf(StatementEnds, c) >= 0) start = at + 1;
        }
        return Math.Min(start, index);
    }

    // P10-58: the stderr of a killed child, waited for at most waitMs. When it was not read in time the text is the
    // StderrNotRead marker and no char is counted as written (the marker is not the child's output).
    internal const string StderrNotRead = "<stderr not read>";
    internal static (string Text, long Chars, bool PairCut) KilledStderr(Task<(string Kept, long Chars, bool PairCut)> errors, int waitMs)
    {
        try { if (errors.Wait(waitMs)) return errors.Result; } catch (AggregateException) { }
        return (StderrNotRead, 0, false);
    }

    // P10-58: the temporary repository roots the L4 parity case runs from (P10-52: a copy of the Release CLI folder under
    // a root with a global.json of its own). One copy per source dll, keyed by its full path, each in its own folder
    // under Work, so a second source dll never reuses or overwrites another's copy (the first is reused). Dispose removes
    // Work; the parity run holds the cache in a using declaration, so the copy is removed in a finally around its whole
    // lifetime, a throw included (planted-throw self-test).
    internal sealed record IsolatedCopy(string Dll, string Root, long CopyMs);

    internal sealed class IsolatedCliCache : IDisposable
    {
        readonly Dictionary<string, IsolatedCopy> copies = new(StringComparer.Ordinal);

        public IsolatedCliCache(string prefix) => Work = Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N"));

        public string Work { get; }

        public int Copies => copies.Count;

        public IReadOnlyCollection<IsolatedCopy> Made => copies.Values;

        public (IsolatedCopy Copy, bool Reused) Get(string dll)
        {
            var key = Path.GetFullPath(dll);
            if (copies.TryGetValue(key, out var known)) return (known, true);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var root = Path.Combine(Work, "copy-" + copies.Count.ToString(CultureInfo.InvariantCulture), "repo");
            var folder = Path.Combine(root, "cli");
            var source = Path.GetDirectoryName(key)!;
            foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(folder, Path.GetRelativePath(source, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target, true);
            }
            File.WriteAllText(Path.Combine(root, "global.json"), "{}");
            var copy = new IsolatedCopy(Path.Combine(folder, Path.GetFileName(key)), root, clock.ElapsedMilliseconds);
            copies[key] = copy;
            return (copy, false);
        }

        public void Dispose()
        {
            try { if (Directory.Exists(Work)) Directory.Delete(Work, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    // P10-58: a planted holder for the no-captured-environment self-test: a static field holding an environment. The
    // scan of this file's types skips this type (by reference) and must find its field when it scans it alone.
    internal static class PlantedEnvironmentHolder
    {
        internal static readonly IReadOnlyDictionary<string, string?> Held = new Dictionary<string, string?>(StringComparer.Ordinal) { ["P10_58_PLANTED"] = "1" };
    }

    // P10-58: the fields (static or instance, of a type and every type nested in it, compiler closures included, so a
    // captured local counts) whose type can hold a child environment: a string-to-string map, a non-generic dictionary
    // (Hashtable, IDictionary as Environment.GetEnvironmentVariables returns), a StringDictionary or a ProcessStartInfo.
    // P10-60: an allowlist, not a proof: only a field of one of these types is found; an environment held in any other
    // shape (a string[] of NAME=value, a tuple, a record or class of its own, an object field) is not detected.
    internal static List<string> EnvironmentFields(Type root, Type? skip)
    {
        static bool HoldsEnvironment(Type type) => typeof(IEnumerable<KeyValuePair<string, string>>).IsAssignableFrom(type)
            || type == typeof(System.Collections.IDictionary) || type == typeof(System.Collections.Hashtable)
            || type == typeof(System.Collections.Specialized.StringDictionary) || type == typeof(System.Diagnostics.ProcessStartInfo);
        var flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public
            | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly;
        var found = new List<string>();
        var pending = new Stack<Type>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var type = pending.Pop();
            if (type == skip) continue;
            foreach (var field in type.GetFields(flags))
                if (HoldsEnvironment(field.FieldType)) found.Add(type.Name + "." + field.Name + " (" + field.FieldType.Name + ")");
            foreach (var nested in type.GetNestedTypes(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)) pending.Push(nested);
        }
        return found;
    }

    // P10-52: the process starts written in a source's code (comments removed by DocUpdateLinkTests.CodeOf; string
    // literals kept, so a self-test builds its snippets by concatenation): Process.Start( with or without the
    // System.Diagnostics (or global::) prefix, and new Process( or new Process { with or without it. P10-54: also a
    // target-typed new() (or new {) in a declaration of a Process variable (Process p = new(), nullable, using, with or
    // without the prefix). P10-56: also through a using alias of Process (using P = System.Diagnostics.Process; then
    // P.Start(, new P( or {, and P p = new()) and, in a source with using static System.Diagnostics.Process;, a bare
    // Start( call not preceded by a dot. Not recognised (stated limit, also in the self-test label): a namespace alias
    // before Process in a constructor (new D.Process()), and a target-typed new() assigned to an untyped or
    // earlier-declared variable. Over-counted: with using static Process, a bare Start( of anything else.
    static readonly System.Text.RegularExpressions.Regex ProcessStartCall = new(@"\bProcess\s*\.\s*Start\s*\(");
    static readonly System.Text.RegularExpressions.Regex NewProcess = new(@"\bnew\s+(?:global::\s*)?(?:System\s*\.\s*Diagnostics\s*\.\s*)?Process\s*[({]");
    static readonly System.Text.RegularExpressions.Regex TargetTypedProcess = new(@"\bProcess\s*\??\s+[A-Za-z_@][A-Za-z0-9_]*\s*=\s*new\s*[({]");
    static readonly System.Text.RegularExpressions.Regex ProcessAlias = new(@"\busing\s+([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(?:global::\s*)?(?:System\s*\.\s*Diagnostics\s*\.\s*)?Process\s*;");
    static readonly System.Text.RegularExpressions.Regex UsingStaticProcess = new(@"\busing\s+static\s+(?:global::\s*)?(?:System\s*\.\s*Diagnostics\s*\.\s*)?Process\s*;");
    static readonly System.Text.RegularExpressions.Regex BareStart = new(@"(?<!\.\s*)(?<![A-Za-z0-9_@])Start\s*\(");
    // P10-68: stated limit: CodeOf keeps literals, so these counters read literal text: a message literal spelling a
    // start pattern counts as code (a using static of Process in a message moves this file's count: P10-70 self-test on a
    // planted copy, the figure printed). Guard: StartPatternLiterals names each single literal of a source's code (by
    // LiteralEnd) that holds one of the patterns below; this file must hold none (self-test, with a planted message
    // literal caught). A pattern split across concatenated literals (as the self-test snippets are) is in no single
    // literal: neither the guard nor the counters see it.
    // P10-70: also a literal holding a bare Start( (BareStart) when the source's code imports Process statically (the
    // only case the counter reads it; this file does not, so its literal pieces holding Start( are not caught); the
    // guard runs on every file the P10-64 real-file count reads (self-test: none holds such a literal).
    static readonly System.Text.RegularExpressions.Regex[] StartPatterns = [ProcessStartCall, NewProcess, TargetTypedProcess, ProcessAlias, UsingStaticProcess];
    internal static List<string> StartPatternLiterals(string source)
    {
        var code = DocUpdateLinkTests.CodeOf(source);
        var bare = UsingStaticProcess.IsMatch(code);
        // P10-76: the literals are walked by LiteralSpans, shared with BareStartPieces.
        return LiteralSpans(code).Select(span => code[span.Start..span.End])
            .Where(text => StartPatterns.Any(pattern => pattern.IsMatch(text)) || (bare && BareStart.IsMatch(text)))
            .Select(text => text.Length > 80 ? text[..80] + "..." : text).ToList();
    }
    // P10-64: matchGenericClose false restores the pre-P10-62 rule (any > not part of => or -> ends a type), only so the
    // real-file self-test can show the GenericClose change moves no real file's count.
    internal static int ProcessStarts(string source, bool matchGenericClose = true)
    {
        var code = DocUpdateLinkTests.CodeOf(source);
        var count = ProcessStartCall.Matches(code).Count + NewProcess.Matches(code).Count + TargetTypedProcess.Matches(code).Count;
        foreach (System.Text.RegularExpressions.Match alias in ProcessAlias.Matches(code))
        {
            var name = alias.Groups[1].Value;
            if (name == "Process") continue;
            var word = "(?<![A-Za-z0-9_@.])" + System.Text.RegularExpressions.Regex.Escape(name);
            count += System.Text.RegularExpressions.Regex.Matches(code, word + @"\s*\.\s*Start\s*\(").Count
                + System.Text.RegularExpressions.Regex.Matches(code, @"\bnew\s+" + System.Text.RegularExpressions.Regex.Escape(name) + @"\s*[({]").Count
                + System.Text.RegularExpressions.Regex.Matches(code, word + @"\s*\??\s+[A-Za-z_@][A-Za-z0-9_]*\s*=\s*new\s*[({]").Count;
        }
        if (UsingStaticProcess.IsMatch(code)) count += BareStart.Matches(code).Count(found => !StartDeclared(code, found.Index, matchGenericClose));
        return count;
    }

    // P10-58: a bare Start( that declares a method (or local function) named Start, not a call: the token before it is
    // a type (an identifier other than a keyword that can precede a call, a generic close > not part of => or ->, an
    // array ], or a nullable ? right after a type). Stated limits: a comparison a > Start( reads as a declaration (not
    // counted); new Start( is not counted (a type named Start, not Process).
    // P10-60: also a declaration only when its parameter list (to the matching close paren, string and char literals
    // skipped) is followed by a body {, => or ; so a ternary with no space before ? (ready? Start(i) : null) is a call;
    // ref and the LINQ query keywords (where, select, orderby, group, by, on, equals) and do also precede a call.
    // Stated limit: a comparison a > Start(i); ending a statement still reads as a declaration (not counted).
    // P10-62: that limit is fixed: a > is a generic close only when a matching < opens it earlier in the same type
    // (GenericClose), so a comparison a > Start(i); is a call (counted) and a generic or tuple return type stays one.
    static readonly HashSet<string> CallKeywords = new(StringComparer.Ordinal)
    {
        "return", "await", "throw", "in", "else", "case", "when", "and", "or", "not", "is", "yield",
        "ref", "do", "where", "select", "orderby", "group", "by", "on", "equals",
    };
    internal static bool StartDeclared(string code, int index, bool matchGenericClose = true) =>
        TypeBefore(code, index, null, matchGenericClose) && BodyFollows(code, code.IndexOf('(', index));

    // P10-62: the token before index (whitespace skipped) ends a type: an identifier other than a call keyword (or one of
    // extra), a generic close > that GenericClose matches, an array ], or a nullable ? right after a type.
    static bool TypeBefore(string code, int index, HashSet<string>? extra, bool matchGenericClose = true)
    {
        static bool Word(char c) => char.IsLetterOrDigit(c) || c == '_';
        var at = index - 1;
        while (at >= 0 && char.IsWhiteSpace(code[at])) at--;
        if (at < 0) return false;
        var before = code[at];
        if (before == '?') return at > 0 && (Word(code[at - 1]) || code[at - 1] == '>' || code[at - 1] == ']');
        if (before == ']') return true;
        if (before == '>') return at > 0 && code[at - 1] != '=' && code[at - 1] != '-' && (!matchGenericClose || GenericClose(code, at));
        if (!Word(before)) return false;
        var end = at + 1;
        while (at >= 0 && Word(code[at])) at--;
        var word = code[(at + 1)..end];
        return !CallKeywords.Contains(word) && !(extra?.Contains(word) ?? false);
    }

    // P10-62: the > at close is closed by a matching < before it, reading back only through what a type argument list
    // holds (identifiers, whitespace, , . ? [ ] ( ) : @ and nested < >); an operator, =, ;, { or } first means it is
    // not (a comparison).
    static bool GenericClose(string code, int close)
    {
        var depth = 0;
        for (var at = close; at >= 0; at--)
        {
            var c = code[at];
            if (c == '>') depth++;
            else if (c == '<') { if (--depth == 0) return true; }
            else if (!(char.IsLetterOrDigit(c) || char.IsWhiteSpace(c) || c is '_' or ',' or '.' or '?' or '[' or ']' or '(' or ')' or ':' or '@')) return false;
        }
        return false;
    }

    // P10-60: after the paren list opened at open (its matching close paren), the next token is a body {, => or ;.
    // P10-62: code is CodeOf output, which removes comments but keeps every literal, so a literal holding a paren does
    // reach this scan: each literal is skipped by CodeOf's own grammar (LiteralEnd: char, regular with \ escapes,
    // verbatim with "" escapes, raw with a run of three or more quotes; an interpolated literal by the same rules, its
    // holes included). Stated limit, as in CodeOf: a quoted literal inside an interpolation hole ends it early.
    static bool BodyFollows(string code, int open)
    {
        if (open < 0) return false;
        var depth = 0;
        var at = open;
        for (; at < code.Length; at++)
        {
            var c = code[at];
            if (c == '"' || c == '\'')
            {
                at = LiteralEnd(code, at) - 1;
                continue;
            }
            if (c == '(') depth++;
            else if (c == ')' && --depth == 0) break;
        }
        return BodyAfterClose(code, at);
    }

    // P10-78: the token after the close paren at close (whitespace skipped) is a body {, => or ;; false when close is past
    // the end. Shared by BodyFollows and BodyFollowsBySpans.
    static bool BodyAfterClose(string code, int close)
    {
        if (close >= code.Length) return false;
        var at = close + 1;
        while (at < code.Length && char.IsWhiteSpace(code[at])) at++;
        if (at >= code.Length) return false;
        return code[at] == '{' || code[at] == ';' || (code[at] == '=' && at + 1 < code.Length && code[at + 1] == '>');
    }

    // P10-78: BodyFollows read through LiteralSpans (spans is LiteralSpans of the whole code, found once by the caller).
    // P10-80: reworded. It is the parity reference only: at every bare Start paren outside a literal of the start-form
    // snippets, BodyFollows (its own walk, from open) and this (the shared spans) must agree. BodyFollows keeps its own
    // walk (stated): its callers hold no spans of the whole code, so reading spans would add a walk of the code from its
    // start per source, and this method still steps through the spans before open on each call.
    internal static bool BodyFollowsBySpans(string code, List<(int Start, int End)> spans, int open)
    {
        if (open < 0) return false;
        var depth = 0;
        var next = 0;
        var at = open;
        for (; at < code.Length; at++)
        {
            while (next < spans.Count && spans[next].End <= at) next++;
            if (next < spans.Count && spans[next].Start <= at)
            {
                at = spans[next].End - 1;
                continue;
            }
            if (code[at] == '(') depth++;
            else if (code[at] == ')' && --depth == 0) break;
        }
        return BodyAfterClose(code, at);
    }

    // P10-62: the index just after the literal whose opening quote is at start, by DocUpdateLinkTests.CodeOf's grammar.
    static int LiteralEnd(string code, int start)
    {
        var i = start + 1;
        if (code[start] == '\'')
        {
            while (i < code.Length && code[i] != '\'' && code[i] != '\n') i += code[i] == '\\' ? 2 : 1;
            return Math.Min(code.Length, i + 1);
        }
        var j = start - 1;
        while (j >= 0 && code[j] == '$') j--;
        if (j >= 0 && code[j] == '@')
        {
            while (i < code.Length && !(code[i] == '"' && (i + 1 >= code.Length || code[i + 1] != '"'))) i += code[i] == '"' ? 2 : 1;
            return Math.Min(code.Length, i + 1);
        }
        var run = 0;
        while (start + run < code.Length && code[start + run] == '"') run++;
        if (run >= 3)
        {
            var close = code.IndexOf(new string('"', run), start + run, StringComparison.Ordinal);
            return close < 0 ? code.Length : close + run;
        }
        while (i < code.Length && code[i] != '"' && code[i] != '\n') i += code[i] == '\\' ? 2 : 1;
        return Math.Min(code.Length, i + 1);
    }

    // P10-64: the end of the literal opening at start as DocUpdateLinkTests.CodeOf itself reads it (not a copy of its
    // grammar): the first position e after the opening quote where a comment marker inserted at e is removed by CodeOf
    // (outside the literal); inside the literal CodeOf keeps the marker as literal text. A position inside a quote run
    // (a quote before and after it: a raw delimiter or a verbatim "" escape) is skipped, since a marker there would split
    // the run. -1 when no position closes it. The text must hold no / or * next to a marker position and no second
    // literal before the first one's end (the self-test samples do not).
    // P10-66: both assumptions are checked on each sample by MarkerAssumptionsHold (self-test).
    internal const string SpanMarker = "/*!*/";

    // P10-66: CodeOfLiteralEnd's assumptions on a sample whose literal opens at start and ends at end: no / or *
    // anywhere in the span text[start] through text[end] (that span holds every char next to a marker position from
    // start + 1 to end, where a / or * could join the marker into another comment token; P10-68: the check is any / or
    // * in that span, the same chars as those neighbours taken together), and no quote before start (one literal
    // before the sample's end). Literals after end do not matter: CodeOfLiteralEnd stops at the first
    // removed marker.
    internal static bool MarkerAssumptionsHold(string text, int start, int end) =>
        start >= 0 && end > start && end <= text.Length
        && text[start..Math.Min(text.Length, end + 1)].IndexOfAny(MarkerNeighbours) < 0
        && text[..start].IndexOfAny(LiteralQuotes) < 0;
    static readonly char[] MarkerNeighbours = ['/', '*'];
    static readonly char[] LiteralQuotes = ['"', '\''];

    // P10-66: the 1-based LiteralSamples a naive next-quote end gets wrong (an escape, a newline cut, a doubled or raw
    // quote run, an escaped char quote).
    static readonly int[] NaiveDiffering = [1, 2, 3, 4, 5, 7, 8, 9];
    internal static int CodeOfLiteralEnd(string text, int start)
    {
        for (var e = start + 1; e <= text.Length; e++)
        {
            if (text[e - 1] == '"' && e < text.Length && text[e] == '"') continue;
            if (!DocUpdateLinkTests.CodeOf(text[..e] + SpanMarker + text[e..]).Contains(SpanMarker, StringComparison.Ordinal)) return e;
        }
        return -1;
    }

    // P10-64: one sample of each literal kind as (text, opening quote index, end index): regular with a \" escape,
    // regular cut by a newline, verbatim with a "" escape and a trailing backslash, raw holding a quote and a close paren,
    // raw with a four-quote run holding three quotes, interpolated regular, interpolated verbatim, interpolated raw,
    // three char literals, and the stated limit (a quoted literal in an interpolation hole ends the literal there, in
    // CodeOf and LiteralEnd alike).
    internal static readonly (string Text, int Start, int End)[] LiteralSamples =
    [
        ("\"a\\\"b(\" ;", 0, 7),
        ("\"ab\nc ;", 0, 4),
        ("@\"a\"\"b\\\" ;", 1, 8),
        ("\"\"\"a\"b\")\"\"\" ;", 0, 11),
        ("\"\"\"\"a\"\"\"b\"\"\"\" ;", 0, 13),
        ("$\"{(x)}(\" ;", 1, 9),
        ("$@\"{x}\"\"(\" ;", 2, 10),
        ("$$\"\"\"{{x}}\")\"\"\" ;", 2, 15),
        ("'\\'' ;", 0, 4),
        ("')' ;", 0, 3),
        ("'\"' ;", 0, 3),
        ("$\"{f(\"a\")}\" ;", 1, 6),
    ];

    static async Task ReleaseAfter(Stream input, int delayMs, CancellationToken token)
    {
        await Task.Delay(delayMs, token).ConfigureAwait(false);
        CloseInput(input);
    }

    static void CloseInput(Stream input)
    {
        try { input.Close(); } catch (Exception) { }
    }

    // P10-40: members repeated one level or more below the params of initialize (inside capabilities or clientInfo) and
    // inside _meta (initialize, ping, tools/list, tools/call). Oracle, through McpServer.Handle with a counting Revit
    // transport, every outcome compared to literal response bytes:
    //   1. Measurement (the probe): each case's response is reported in the failure message.
    //   2. Pinned as measured, by design: the server never reads, compares or echoes capabilities, clientInfo or _meta
    //      content (initialize answers a fixed result; ping, tools/list and an unknown tool ignore _meta), so a member
    //      repeated inside them is answered exactly as without the repeat; so is a lone-surrogate escape nested there. Only
    //      the params object's own members are checked (P10-36/P10-38): a repeat of capabilities itself stays -32602 even
    //      when a nested repeat is also present. A refusal here would reject requests whose meaning to this server is
    //      unambiguous. A notification's nested repeat gets no response.
    //   3. No case reaches the Revit transport.
    static void RunP10_40(string root, Action<bool, string> check)
    {
        void Check(bool condition, string name) => check(condition, "P10-40 nested repeated params members: " + name);
        // P10-42: the one source of the initialize bytes' server identity.
        Check(McpServer.ServerName == ExpectedServerName && McpServer.ServerVersion == ExpectedServerVersion,
            "server identity: McpServer.ServerName/ServerVersion are " + ExpectedServerName + " " + ExpectedServerVersion + " (InitializeBytes takes them from McpServer) | got "
            + McpServer.ServerName + " " + McpServer.ServerVersion);
        var sends = 0;
        var server = new McpServer(RevitCommandCatalogue.All, RevitCommandPolicy.None, (pipe, line) => { sends++; return null; }, null);
        static string Request(string id, string method, string parameters) => "{\"jsonrpc\":\"2.0\",\"id\":" + id + ",\"method\":\"" + method + "\",\"params\":" + parameters + "}";
        static string Initialize(string capabilities, string clientInfo) =>
            "{\"protocolVersion\":\"2024-11-05\",\"capabilities\":" + capabilities + ",\"clientInfo\":" + clientInfo + "}";
        const string Client = """{"name":"p10-40","version":"0"}""";
        static string Ping(string id) => "{\"jsonrpc\":\"2.0\",\"id\":" + id + ",\"result\":{}}";

        var cases = new List<(string Label, string Line, string Expected)>
        {
            // ---- initialize capabilities / clientInfo: answered (never read) ----
            ("I1 capabilities member twice", Request("1", "initialize", Initialize("""{"roots":{},"roots":{"listChanged":true}}""", Client)), InitializeBytes("1")),
            ("I2 capabilities member twice escaped", Request("2", "initialize", Initialize("""{"sampling":{},"\u0073ampling":{}}""", Client)), InitializeBytes("2")),
            ("I3 capabilities nested two levels", Request("3", "initialize", Initialize("""{"roots":{"listChanged":true,"listChanged":false}}""", Client)), InitializeBytes("3")),
            ("I4 clientInfo name twice", Request("\"c\"", "initialize", Initialize("{}", """{"name":"a","name":"b","version":"0"}""")), InitializeBytes("\"c\"")),
            ("I5 clientInfo version twice escaped", Request("4", "initialize", Initialize("{}", """{"name":"a","version":"0","\u0076ersion":"1"}""")), InitializeBytes("4")),
            ("I6 both nested repeats", Request("5", "initialize", Initialize("""{"x":1,"x":2}""", """{"name":"a","name":"a","version":"0"}""")), InitializeBytes("5")),
            ("I7 capabilities lone-surrogate name", Request("6", "initialize", Initialize("""{"\ud800":{}}""", Client)), InitializeBytes("6")),
            ("I8 initialize _meta member twice", Request("7", "initialize", Initialize("{}", Client)[..^1] + ""","_meta":{"progressToken":1,"progressToken":2}}"""), InitializeBytes("7")),
            // ---- _meta of the other methods: answered (never read) ----
            ("M1 ping _meta member twice escaped", Request("10", "ping", """{"_meta":{"progressToken":1,"\u0070rogressToken":2}}"""), Ping("10")),
            ("M2 ping _meta nested two levels", Request("11", "ping", """{"_meta":{"x":{"a":1,"a":2}}}"""), Ping("11")),
            ("M3 tools/call _meta member twice (unknown tool)", Request("12", "tools/call", """{"name":"p10_40_unknown","arguments":{},"_meta":{"progressToken":1,"progressToken":2}}"""), UnknownToolBytes("12")),
            ("M4 tools/call _meta nested two levels (unknown tool)", Request("\"t\"", "tools/call", """{"name":"p10_40_unknown","_meta":{"x":{"a":1,"\u0061":2}}}"""), UnknownToolBytes("\"t\"")),
            // ---- the params object's own members stay checked (P10-38) ----
            ("C1 capabilities twice beside a nested repeat", Request("20", "initialize", Initialize("""{"a":1,"a":2}""", Client)[..^1] + ""","capabilities":{}}"""),
                """{"jsonrpc":"2.0","id":20,"error":{"code":-32602,"message":"invalid_params: repeated params member capabilities"}}"""),
            ("C2 ping _meta twice, each with a nested repeat", Request("21", "ping", """{"_meta":{"a":1,"a":2},"_meta":{"b":1,"b":2}}"""),
                """{"jsonrpc":"2.0","id":21,"error":{"code":-32602,"message":"invalid_params: repeated params member _meta"}}"""),
            // ---- notification: never answered ----
            ("N1 notification with a nested repeat", """{"jsonrpc":"2.0","method":"notifications/initialized","params":{"_meta":{"a":1,"a":2}}}""", "none"),
        };
        // P10-46: each case counts its own transport sends (the counter before and after its Handle), so a stray send
        // fails the case that made it and nothing earlier counts; every case's response and send count is listed.
        List<string> RunNested(IEnumerable<(string Label, string Line, string Expected)> list, List<string> measured)
        {
            var failing = new List<string>();
            foreach (var (label, line, expected) in list)
            {
                var before = sends;
                string response;
                try { response = server.Handle(line) ?? "none"; }
                catch (Exception error) { response = "threw " + error.GetType().Name + ": " + error.Message; }
                var made = sends - before;
                var ok = response == expected && made == 0;
                measured.Add((ok ? "ok " : "FAIL ") + label + " (sends " + made.ToString(CultureInfo.InvariantCulture) + ") => " + (response.Length > 200 ? response[..200] + "..." : response));
                if (!ok) failing.Add(label);
            }
            return failing;
        }
        var measured = new List<string>();
        var bad = RunNested(cases, measured);
        Check(bad.Count == 0,
            "members repeated inside capabilities, clientInfo and _meta are answered exactly as without the repeat (never read), the params' own repeats stay -32602, no transport send by any case (own per-case count) | failing "
            + bad.Count.ToString(CultureInfo.InvariantCulture) + ": " + string.Join(", ", bad) + " | measured: " + string.Join(" ; ", measured));

        // tools/list with a member repeated inside _meta: the plain tools/list bytes of a separate server (own send count).
        var listBefore = sends;
        var listed = server.Handle(Request("30", "tools/list", """{"cursor":"x","_meta":{"progressToken":1,"progressToken":2}}"""));
        var listSends = sends - listBefore;
        Check(ToolsListMatches(listed, "30") && listSends == 0, "tools/list with a member repeated inside _meta answers the plain tools/list bytes, no send (sends "
            + listSends.ToString(CultureInfo.InvariantCulture) + ") | " + (listed is { Length: > 300 } ? listed[..300] + "..." : listed ?? "none"));

        // P10-42: members repeated inside a tools/call arguments value (one level or more below the arguments object), for
        // the validate tool. The arguments object's own names are checked (P10-31: -32602 repeated argument); a value is
        // handed to the tool as raw JSON text and deserialized like the CLI reads its file (System.Text.Json, .NET 8).
        // P10-44: also diff (two Project values, same deserializer) and one Revit-forwarding tool (revit_query_elements: the
        // raw args/document values are written into the command envelope, which RevitCommandProtocol.Parse reads with its
        // own duplicate-member check), and a lone-surrogate member name nested in a value. These cases run on their own
        // server and count transport sends per case, so a stray send fails the case that made it (and nothing earlier
        // counts). Measured: every case's response and send count is listed in the check message (P10-46: ok and FAIL alike);
        // expected literal bytes.
        {
            const string Guid1 = "00000000-0000-0000-0000-000000000001";
            const string Guid2 = "00000000-0000-0000-0000-000000000002";
            const string Dangling = "\"00000000-0000-0000-0000-000000000009\"";
            static string Element(string dependencies, string provenance = """{"Source":"s","Approval":"specified"}""") =>
                "{\"Id\":\"" + Guid2 + "\",\"Kind\":\"plan\",\"GeometryMetres\":[],\"Dependencies\":" + dependencies + ",\"Provenance\":" + provenance + "}";
            static string Validate(string id, string project) => Request(id, "tools/call", "{\"name\":\"validate\",\"arguments\":{\"project\":" + project + "}}");
            static string Diff(string id, string before, string after) => Request(id, "tools/call", "{\"name\":\"diff\",\"arguments\":{\"before\":" + before + ",\"after\":" + after + "}}");
            static string ToolText(string id, string text, bool isError) =>
                "{\"jsonrpc\":\"2.0\",\"id\":" + id + ",\"result\":{\"content\":[{\"type\":\"text\",\"text\":\"" + text.Replace("\"", "\\\"", StringComparison.Ordinal)
                + "\"}],\"isError\":" + (isError ? "true" : "false") + "}}";
            var issue = "[{\"Code\":\"missing_dependency\",\"Id\":\"" + Guid2 + "\",\"Message\":\"Dangling dependency\"}]";
            var head = "{\"Id\":\"" + Guid1 + "\",\"Revision\":0,";
            // P10-44 diff: the empty project and the project with one plain element, and their literal plans (SHA-256 of the
            // System.Text.Json serialization of each project, uppercase hex).
            var plain = Element("[]");
            var empty = head + "\"Elements\":[]}";
            var one = head + "\"Elements\":[" + plain + "]}";
            const string EmptyHash = "DD35600AC5E804616F05B812C16FDD8C8EF40B7E8531036AAA1A8375AC1284D2";
            const string OneHash = "C82909AA730F993429C007E3AC3D6816AE30C9E3FFAEBACD5584F8618F79C1D4";
            static string PlanText(string before, string after, string operations, string dirty) =>
                "{\"ProjectId\":\"" + Guid1 + "\",\"ExpectedRevision\":0,\"BeforeHash\":\"" + before + "\",\"AfterHash\":\"" + after + "\",\"Operations\":[" + operations + "],\"DirtyIds\":[" + dirty + "]}";
            // P10-44: the measured System.Text.Json 8 message for a member name it cannot read (a lone surrogate escape).
            static string NotConverted(string type, string path, int position) =>
                "{\"status\":\"failed\",\"code\":\"The JSON value could not be converted to Bim.Core." + type + ". Path: " + path + " | LineNumber: 0 | BytePositionInLine: "
                + position.ToString(CultureInfo.InvariantCulture) + ".\"}";
            var createPlan = PlanText(EmptyHash, OneHash, "{\"Action\":\"create\",\"Element\":" + plain + "}", "\"" + Guid2 + "\"");
            var samePlan = PlanText(OneHash, OneHash, "", "");
            var emptyPlan = PlanText(EmptyHash, EmptyHash, "", "");
            // P10-44 Revit-forwarding tool: a read-only query on an absent document path (never stat'ed), with a pipe name
            // the transport accepts; the transport answers nothing, so a forwarded call is no_response.
            var revit = RevitCommandCatalogue.Find("query.elements")!.ToolName;
            var absent = JsonSerializer.Serialize(Path.GetFullPath(Path.Combine(Path.GetTempPath(), "p10-44-absent", "x.rvt")));
            string Revit(string id, string args, string? document = null) => Request(id, "tools/call", "{\"name\":\"" + revit + "\",\"arguments\":{\"pipe_name\":\"bim-agentic-os-2025-1\",\"operation_id\":\"p10-44\",\"document\":"
                + (document ?? "{\"path\":" + absent + ",\"unique_id\":\"00000000-0000-0000-0000-000000000000-00000001\"}") + ",\"args\":" + args + "}}");
            static string RevitFailure(string code, string? field, string? detail) =>
                "{\"status\":\"failed\",\"code\":\"" + code + "\",\"field\":" + (field is null ? "null" : "\"" + field + "\"") + ",\"detail\":" + (detail is null ? "null" : "\"" + detail + "\"")
                + ",\"created\":[],\"modified\":[],\"deleted\":[],\"readback\":null,\"receipt\":null,\"warnings\":[]}";

            var argumentSends = 0;
            var forwarded = new List<string>();
            var argumentServer = new McpServer(RevitCommandCatalogue.All, RevitCommandPolicy.None, (pipe, line) => { argumentSends++; forwarded.Add(line); return null; }, null);
            // Each case: its response must equal the literal bytes and it must make exactly its own expected number of sends.
            List<string> RunCases(IEnumerable<(string Label, string Line, string Expected, int Sends)> list, List<string> measured)
            {
                var failing = new List<string>();
                foreach (var (label, line, expected, expectedSends) in list)
                {
                    var before = argumentSends;
                    string response;
                    try { response = argumentServer.Handle(line) ?? "none"; }
                    catch (Exception error) { response = "threw " + error.GetType().Name + ": " + error.Message; }
                    var made = argumentSends - before;
                    // P10-46: every case is listed (ok or FAIL), not only the failing ones.
                    var ok = response == expected && made == expectedSends;
                    measured.Add((ok ? "ok " : "FAIL ") + label + " (sends " + made.ToString(CultureInfo.InvariantCulture) + ") => " + (response.Length > 400 ? response[..400] + "..." : response));
                    if (!ok) failing.Add(label);
                }
                return failing;
            }

            // P10-44: the last-wins pins below hold for System.Text.Json 8 on .NET 8 (JsonDocument keeps every repeated
            // member, JsonElement lookups and JsonSerializer take the last). A target or package move that changes it fails
            // this one named check first.
            var stj = typeof(JsonSerializer).Assembly.GetName().Version;
            var lastWins = JsonSerializer.Deserialize<Provenance>("""{"Source":"a","Source":"b","Approval":"specified"}""")?.Source;
            Check(Environment.Version.Major == 8 && stj?.Major == 8 && lastWins == "b",
                "runtime dependence: the arguments last-wins pins need System.Text.Json 8 on .NET 8 (a repeated member deserializes last-wins) | runtime "
                + Environment.Version + ", System.Text.Json " + stj + ", repeated Source read as " + (lastWins ?? "null"));

            // P10-44: own-counter self-test. A send made before the cases fails none of them; a case that sends when it
            // expects none fails alone (the next case still passes).
            argumentSends++;
            var selfMeasured = new List<string>();
            var selfFailing = RunCases(new (string, string, string, int)[]
            {
                ("S1 planted send", Revit("90", """{"category":"OST_Walls"}"""), ToolText("90", RevitFailure("no_response", "pipe_name", "pipe closed without a response line"), true), 0),
                ("S2 after it", Validate("91", empty), ToolText("91", "[]", false), 0),
            }, selfMeasured);
            Check(selfFailing.Count == 1 && selfFailing[0] == "S1 planted send",
                "own send counter: a send before the arguments cases fails none, a planted send fails its own case alone | failing: " + string.Join(", ", selfFailing) + " | " + string.Join(" ; ", selfMeasured));

            var argumentCases = new List<(string Label, string Line, string Expected, int Sends)>
            {
                // ---- validate (P10-42): neighbours without a repeat, then repeats inside the project value ----
                ("A0 no repeat, dangling dependency", Validate("40", head + "\"Elements\":[" + Element("[" + Dangling + "]") + "]}"), ToolText("40", issue, true), 0),
                ("A0b no repeat, no element", Validate("41", empty), ToolText("41", "[]", false), 0),
                ("A1 Elements twice, last dangling", Validate("42", head + "\"Elements\":[],\"Elements\":[" + Element("[" + Dangling + "]") + "]}"), ToolText("42", issue, true), 0),
                ("A2 Elements twice, first dangling", Validate("43", head + "\"Elements\":[" + Element("[" + Dangling + "]") + "],\"Elements\":[]}"), ToolText("43", "[]", false), 0),
                ("A3 Dependencies twice in an element, last dangling", Validate("44", head + "\"Elements\":[" + Element("[],\"Dependencies\":[" + Dangling + "]") + "]}"), ToolText("44", issue, true), 0),
                ("A4 Dependencies twice escaped, first dangling", Validate("45", head + "\"Elements\":[" + Element("[" + Dangling + "],\"\\u0044ependencies\":[]") + "]}"), ToolText("45", "[]", false), 0),
                ("A5 Provenance Source twice (three levels down)", Validate("46", head + "\"Elements\":[" + Element("[]", """{"Source":"a","Source":"b","Approval":"specified"}""") + "]}"), ToolText("46", "[]", false), 0),
                // ---- diff (P10-44): neighbours, then repeats inside before/after ----
                ("D0 no repeat, create", Diff("50", empty, one), ToolText("50", createPlan, false), 0),
                ("D0b no repeat, same", Diff("51", one, one), ToolText("51", samePlan, false), 0),
                ("D0c no repeat, both empty", Diff("52", empty, empty), ToolText("52", emptyPlan, false), 0),
                ("D1 before Elements twice, last empty", Diff("53", head + "\"Elements\":[" + plain + "],\"Elements\":[]}", one), ToolText("53", createPlan, false), 0),
                ("D2 before Elements twice, first empty", Diff("54", head + "\"Elements\":[],\"Elements\":[" + plain + "]}", one), ToolText("54", samePlan, false), 0),
                ("D3 after Elements twice escaped, last empty", Diff("55", empty, head + "\"Elements\":[" + plain + "],\"\\u0045lements\":[]}"), ToolText("55", emptyPlan, false), 0),
                ("D4 before Revision twice, last 0", Diff("56", "{\"Id\":\"" + Guid1 + "\",\"Revision\":1,\"Revision\":0,\"Elements\":[]}", empty), ToolText("56", emptyPlan, false), 0),
                ("D5 before Revision twice, last 1", Diff("57", "{\"Id\":\"" + Guid1 + "\",\"Revision\":0,\"Revision\":1,\"Elements\":[]}", empty), ToolText("57", "{\"status\":\"failed\",\"code\":\"revision_conflict\"}", true), 0),
                ("D6 after Provenance Source twice (three levels down), last as before", Diff("58", one, head + "\"Elements\":[" + Element("[]", """{"Source":"a","Source":"s","Approval":"specified"}""") + "]}"), ToolText("58", samePlan, false), 0),
                // ---- revit_query_elements (P10-44): the raw value goes into the command envelope ----
                ("R0 no repeat, forwarded once", Revit("60", """{"category":"OST_Walls"}"""), ToolText("60", RevitFailure("no_response", "pipe_name", "pipe closed without a response line"), true), 1),
                ("R1 args member twice", Revit("61", """{"category":"OST_Walls","category":"OST_Doors"}"""), ToolText("61", RevitFailure("args_invalid", "args.category", "duplicate member"), true), 0),
                ("R2 args member twice escaped", Revit("62", """{"category":"OST_Walls","\u0063ategory":"OST_Walls"}"""), ToolText("62", RevitFailure("args_invalid", "args.category", "duplicate member"), true), 0),
                ("R3 document path twice", Revit("63", """{"category":"OST_Walls"}""", "{\"path\":" + absent + ",\"path\":" + absent + ",\"unique_id\":\"00000000-0000-0000-0000-000000000000-00000001\"}"),
                    ToolText("63", RevitFailure("envelope_invalid", "document.path", "unexpected or duplicate member"), true), 0),
                // ---- a lone-surrogate member name nested in an arguments value (P10-44), pinned as measured: the deserializer
                // cannot read the name, so its JsonException message becomes the failed code (McpServer generic catch);
                // the Revit command envelope cannot be built or read with it, so RevitCall answers envelope_invalid with the reader message.
                // P10-46: these expected bytes carry .NET 8 / System.Text.Json 8 runtime message text (wording and
                // byte position), so each label names that dependence; L1-L3 are also compared with the CLI's answer
                // below ----
                ("L1 validate project lone-surrogate name (System.Text.Json 8 runtime message as code)", Validate("70", head + "\"Elements\":[],\"\\ud800\":1}"), ToolText("70", NotConverted("Project", "$", 81), true), 0),
                ("L2 validate element lone-surrogate name (System.Text.Json 8 runtime message as code)", Validate("71", head + "\"Elements\":[" + plain[..^1] + ",\"\\udc00\":1}]}"), ToolText("71", NotConverted("Element", "$.Elements[0]", 227), true), 0),
                ("L3 diff after lone-surrogate name (System.Text.Json 8 runtime message as code)", Diff("72", empty, head + "\"Elements\":[],\"\\ud800\":1}"), ToolText("72", NotConverted("Project", "$", 81), true), 0),
                ("L4 revit args lone-surrogate name (System.Text.Json 8 runtime message as detail)", Revit("73", """{"category":"OST_Walls","\ud800":1}"""),
                    ToolText("73", RevitFailure("envelope_invalid", null, "Cannot read incomplete UTF-16 JSON text as string with missing low surrogate."), true), 0),
            };
            forwarded.Clear();
            var argumentMeasured = new List<string>();
            var argumentBad = RunCases(argumentCases, argumentMeasured);
            Check(argumentBad.Count == 0,
                "members repeated inside a validate/diff arguments value answer last-wins as System.Text.Json 8 on .NET 8 reads them, revit_query_elements refuses a repeated args/document member typed, a nested lone-surrogate name answers the measured System.Text.Json 8 runtime message (L1-L4) (literal bytes, own per-case send count) | failing "
                + argumentBad.Count.ToString(CultureInfo.InvariantCulture) + ": " + string.Join(", ", argumentBad) + " | measured: " + string.Join(" ; ", argumentMeasured));
            // P10-46: R0 forwarded exactly one line, compared in full: the add-in request shape (DocumentPath,
            // Operation, UniqueId, Metres) and the canonical command (sorted members, default escaping) with the raw
            // args value; the temp document path (machine-dependent) is substituted as its JSON string (default
            // escaping, as the writer).
            var forwardLine = """{"DocumentPath":<path>,"Operation":"revit.command","UniqueId":"00000000-0000-0000-0000-000000000000-00000001","Metres":[],"Command":{"args":{"category":"OST_Walls"},"command":"query.elements","document":{"path":<path>,"unique_id":"00000000-0000-0000-0000-000000000000-00000001"},"operation_id":"p10-44","protocol_version":1}}"""
                .Replace("<path>", absent, StringComparison.Ordinal);
            Check(forwarded.Count == 1 && forwarded[0] == forwardLine,
                "revit_query_elements R0 forwards exactly the full wire line (temp DocumentPath substituted) | forwarded " + forwarded.Count.ToString(CultureInfo.InvariantCulture)
                + ": " + string.Join(" ; ", forwarded) + " | expected: " + forwardLine);

            // P10-46: the nested lone-surrogate answers on validate/diff (a System.Text.Json message through the
            // McpServer generic catch) compared with the real Release CLI on the same project text in files: the MCP
            // tool text equals the CLI stdout line and isError equals a non-zero exit. Equal, so the code is shared CLI
            // parity (a P10-43-class runtime message as code on both surfaces), recorded in the contract, not changed
            // here.
            // P10-48: L4 (revit_query_elements) is compared too, with the CLI revit-command path on the same command envelope
            // in a file (MCP text == CLI stdout, isError == non-zero exit, envelope_invalid). The repository root is the one
            // tests/mcp/Program.cs FindRoot walk, passed in as root (no second walk in this file).
            var cliDll = Path.Combine(root, "interfaces", "cli", "bin", "Release", "net8.0", "Bim.Cli.dll");
            var launches = 0;
            // P10-48: Cli enforces its timeout. P10-50: through Launch (shared with the P10-36 stdio run): stdout is read
            // asynchronously, WaitForExit(timeout) bounds the wait, and on timeout the process tree is killed and waited for
            // before TimeoutException (its message says whether the killed process exited and the stdin release task's
            // status). stdin is closed after releaseStdinMs (0: at once; the timeout self-test holds it open so the child
            // never exits), and the release task is cancelled when the process ends.
            // P10-52: Cli also returns the child's stderr and the release task's status (a self-test checks it after a
            // normal exit), and the timeout message ends with the killed child's stderr, bounded (BoundedStderr).
            // P10-54: traced runs the child with COREHOST_TRACE=1 (host trace text on its stderr) for the stderr self-tests.
            // P10-56: preconditions of those self-tests, by name: the .NET host writes a first trace line with the wording
            // 'Tracing enabled' (asserted on the captured text), and COREHOST_TRACEFILE is unset in the child (when set, the
            // host writes the trace to that file instead of stderr), so traced removes it from the child's environment.
            // The environment is an argument of Cli (environment), not state captured around it. stderr is kept bounded
            // (ReadBounded, StderrKeep) and its full size stated.
            // P10-58: a new map at each use (Traced()), so no local, field or closure holds the environment (structural
            // check below: EnvironmentFields over this file's types, compiler closures included).
            static Dictionary<string, string?> Traced() => new(StringComparer.Ordinal) { ["COREHOST_TRACE"] = "1", ["COREHOST_TRACEFILE"] = null };
            (string Stdout, int Exit, string Stderr, TaskStatus Release, long StderrChars, bool StderrPairCut) Cli(string dll, IReadOnlyDictionary<string, string?>? environment, int timeoutMs, int releaseStdinMs, params string[] arguments)
            {
                launches++;
                var launched = Launch(dll, [], timeoutMs, releaseStdinMs, arguments, environment);
                if (launched.TimedOut)
                    throw new TimeoutException("CLI timed out after " + timeoutMs.ToString(CultureInfo.InvariantCulture) + " ms, killed (exited " + launched.KilledExited
                        + "), stdin release task " + launched.Release + ": " + string.Join(" ", arguments) + " | stderr " + BoundedStderr(launched.Stderr, launched.StderrChars));
                using var reader = new StreamReader(new MemoryStream(launched.Stdout), new System.Text.UTF8Encoding(false));
                return (reader.ReadToEnd().TrimEnd('\r', '\n'), launched.Exit, launched.Stderr, launched.Release, launched.StderrChars, launched.StderrPairCut);
            }
            var surrogateProject = head + "\"Elements\":[],\"\\ud800\":1}";
            var surrogateElement = head + "\"Elements\":[" + plain[..^1] + ",\"\\udc00\":1}]}";
            const string SurrogateArgs = """{"category":"OST_Walls","\ud800":1}""";
            var surrogateEnvelope = "{\"protocol_version\":1,\"operation_id\":\"p10-44\",\"document\":{\"path\":" + absent
                + ",\"unique_id\":\"00000000-0000-0000-0000-000000000000-00000001\"},\"command\":\"query.elements\",\"args\":" + SurrogateArgs + "}";
            const string ConvertedPrefix = "{\"status\":\"failed\",\"code\":\"The JSON value could not be converted to Bim.Core.";
            const string EnvelopeInvalidPrefix = "{\"status\":\"failed\",\"code\":\"envelope_invalid\",";
            // P10-50: the CLI side of L4 depends on the repository policy files: revit-command reads
            // RevitCommandPolicySource (.bim/revit-enabled-roots.txt, config/revit-content-libraries.txt of the CLI binary's
            // repository) before reading or parsing the envelope, so a malformed owner file answers allowlist_invalid there,
            // not envelope_invalid (the MCP side here runs with RevitCommandPolicy.None). The label names it.
            // P10-52: L4 is isolated from this repository's owner files: its CLI runs from a copy of the Release CLI folder
            // under a temporary repository root (a global.json of its own, so RepositoryRoot stops there; no .bim or config
            // files unless a self-test plants a malformed .bim/revit-enabled-roots.txt, which then answers
            // allowlist_invalid). The L4 entry lists which root it ran from.
            const string L4ParityLabel = "L4 (CLI revit-command reads .bim/revit-enabled-roots.txt through RevitCommandPolicySource before parsing the envelope; run from a temporary repository root)";
            static bool L4Named(string? label) => label is not null && label.StartsWith("L4 (", StringComparison.Ordinal)
                && label.Contains(".bim/revit-enabled-roots.txt", StringComparison.Ordinal) && label.Contains("RevitCommandPolicySource", StringComparison.Ordinal);
            // P10-52: the measured CLI part of a parity entry. A failed case, or any child that wrote to stderr, carries its
            // stderr, bounded; a passing case with empty stderr reads as before.
            static string CliPart(string stdout, int exit, string stderr, long stderrChars, bool failed) =>
                "cli " + stdout + " exit " + exit.ToString(CultureInfo.InvariantCulture) + (failed || stderr.Length > 0 || stderrChars > 0 ? " stderr " + BoundedStderr(stderr, stderrChars) : "");
            // P10-52: a copy of the CLI folder under a temporary repository root inside work. P10-56: made once and reused
            // by the full run and the malformed self-test; Parity plants policyText as that root's
            // .bim/revit-enabled-roots.txt for its run and removes it afterwards. P10-58: the copies live in one
            // IsolatedCliCache (keyed by source dll) held by a using declaration, so its folder is removed in a finally at
            // the end of this block, whatever throws before.
            using var isolatedRoots = new IsolatedCliCache("p10-56-isolated-");
            static string PolicyOf(IsolatedCopy copy) => Path.Combine(copy.Root, ".bim", "revit-enabled-roots.txt");
            // P10-48: one parity run against a given CLI dll. The dll is a named precondition: without it no CLI process is
            // launched and no parity check is made (one failure). Each case's Handle runs under its own send count (the
            // counter before and after), so a stray send fails that case alone; every case is listed with its send count.
            // P10-50: only, when given, runs just the named cases (the planted-send self-test needs only L2).
            // P10-52: Labels are the labels of the case table itself (returned also when the dll is missing; no launch), so
            // the L4 label self-test reads the label the L4 case actually uses; l4Label replaces it for the mutant
            // self-test only. policyText is planted in L4's temporary repository root (malformed-file self-test). A CLI
            // timeout is a failing entry carrying the timeout message (with the child's stderr), not a crash of the run.
            (List<string> Failing, List<string> Measured, int Launches, List<string> Labels, List<string> Stderrs, List<long> StderrChars, List<bool> StderrPairCuts) Parity(string dll, Func<string, string> handle, Action<bool, string> sink,
                string[]? only = null, string? l4Label = null, string? policyText = null, bool trace = false)
            {
                // P10-60: a plain local of Parity, read only by the Cli call in the loop below. No lambda or local function
                // here uses it, so the compiler keeps it on the stack instead of hoisting it into a closure field (a captured
                // environment would be a field of a nested display type, which the EnvironmentFields scan would find).
                var environment = trace ? Traced() : null;
                var failing = new List<string>();
                var measured = new List<string>();
                var stderrs = new List<string>();
                var stderrChars = new List<long>();
                var stderrPairCuts = new List<bool>();
                var launchesBefore = launches;
                var cliWork = Path.Combine(Path.GetTempPath(), "p10-46-cli-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(cliWork);
                string? plantedPolicy = null;
                try
                {
                    string Input(string name, string content) { var path = Path.Combine(cliWork, name); File.WriteAllText(path, content); return path; }
                    var parity = new (string Label, string Line, string[] Arguments, string Prefix, bool Isolated)[]
                    {
                        ("L1", Validate("80", surrogateProject), new[] { "validate", Input("l1.json", surrogateProject) }, ConvertedPrefix, false),
                        ("L2", Validate("81", surrogateElement), new[] { "validate", Input("l2.json", surrogateElement) }, ConvertedPrefix, false),
                        ("L3", Diff("82", empty, surrogateProject), new[] { "diff", Input("l3-before.json", empty), Input("l3-after.json", surrogateProject) }, ConvertedPrefix, false),
                        (l4Label ?? L4ParityLabel, Revit("83", SurrogateArgs), new[] { "revit-command", Input("l4-envelope.json", surrogateEnvelope), "bim-agentic-os-2025-1" }, EnvelopeInvalidPrefix, true),
                    };
                    var labels = parity.Select(entry => entry.Label).ToList();
                    var exists = File.Exists(dll);
                    sink(exists, "CLI parity precondition: the Release Bim.Cli.dll exists, else no CLI process is launched | " + dll);
                    if (!exists) return (failing, measured, 0, labels, stderrs, stderrChars, stderrPairCuts);
                    foreach (var (label, line, arguments, prefix, isolated) in parity)
                    {
                        if (only is not null && !only.Contains(label, StringComparer.Ordinal)) continue;
                        var before = argumentSends;
                        string response;
                        try { response = handle(line); }
                        catch (Exception error) { response = "threw " + error.GetType().Name + ": " + error.Message; }
                        var made = argumentSends - before;
                        IsolatedCopy? caseCopy = null;
                        var reused = false;
                        if (isolated) (caseCopy, reused) = isolatedRoots.Get(dll);
                        var caseDll = caseCopy?.Dll ?? dll;
                        var casePolicy = caseCopy is null ? null : PolicyOf(caseCopy);
                        if (casePolicy is not null && policyText is not null)
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(casePolicy)!);
                            File.WriteAllText(casePolicy, policyText);
                            plantedPolicy = casePolicy;
                        }
                        string stdout, stderr;
                        int exit;
                        long chars;
                        bool pairCut;
                        try { (stdout, exit, stderr, _, chars, pairCut) = Cli(caseDll, environment, 120000, 0, arguments); }
                        catch (TimeoutException error) { (stdout, exit, stderr, chars, pairCut) = ("<" + error.Message + ">", -1, "", 0, false); }
                        var policyState = casePolicy is not null && File.Exists(casePolicy) ? "planted" : "absent";
                        stderrs.Add(stderr);
                        stderrChars.Add(chars);
                        stderrPairCuts.Add(pairCut);
                        string? text = null;
                        bool? isError = null;
                        try
                        {
                            var result = JsonNode.Parse(response)?["result"];
                            text = result?["content"]?[0]?["text"]?.GetValue<string>();
                            isError = result?["isError"]?.GetValue<bool>();
                        }
                        catch (Exception error) when (error is JsonException or InvalidOperationException) { }
                        var ok = text == stdout && isError == (exit != 0) && stdout.StartsWith(prefix, StringComparison.Ordinal) && made == 0;
                        measured.Add((ok ? "ok " : "FAIL ") + label + " (sends " + made.ToString(CultureInfo.InvariantCulture) + ") mcp " + (text ?? response) + " isError " + (isError?.ToString() ?? "?")
                            + " | " + CliPart(stdout, exit, stderr, chars, !ok)
                            + (isolated ? " | temporary repository root (copied in " + (caseCopy?.CopyMs ?? 0).ToString(CultureInfo.InvariantCulture) + " ms" + (reused ? ", reused" : "") + "), .bim/revit-enabled-roots.txt " + policyState : ""));
                        if (!ok) failing.Add(label);
                    }
                    sink(failing.Count == 0,
                        "CLI parity: a nested lone-surrogate name on validate/diff answers the same System.Text.Json 8 message as the CLI, and on revit_query_elements (L4) the same envelope_invalid as CLI revit-command on the same envelope (MCP text == CLI stdout, isError == non-zero exit, no transport send per case; shared P10-43-class runtime-message text) | failing "
                        + string.Join(", ", failing) + " | " + string.Join(" ; ", measured));
                    return (failing, measured, launches - launchesBefore, labels, stderrs, stderrChars, stderrPairCuts);
                }
                finally
                {
                    if (plantedPolicy is not null) { try { File.Delete(plantedPolicy); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
                    try { Directory.Delete(cliWork, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
            }
            string Handled(string line) => argumentServer.Handle(line) ?? "none";
            var full = Parity(cliDll, Handled, Check);

            // P10-48 self-tests of the parity run and Cli (collected, then one named check listing each):
            //   a. a missing dll: one sink call (the failed precondition), no CLI launch, no case run;
            //   b. a send planted in L2's Handle: L2 fails, listed with (sends 1), the parity sink fails. P10-50: only L2 is
            //      run (one CLI launch instead of the full run's four; the saved count is listed);
            //   c. a child that never exits on its own (the Release Bim.Mcp.dll with stdin held open): Cli throws
            //      TimeoutException near its timeout, well before stdin is released, the killed process exited, and the
            //      stdin release task ended with it (cancelled, no stray 30 s task). P10-50: the dll is that self-test's own
            //      named precondition (a missing dll is one precondition failure, nothing launched), self-tested too;
            //   d. P10-50: one process launcher in this file (Launch, shared by the P10-36 stdio run and Cli), and the L4 parity
            //      label names its .bim policy-file dependence;
            //   e. P10-52: the start count's forms (snippets; P10-54: target-typed into a declared Process variable too), the
            //      L4 label read from the case table (a plain L4 mutant reds), bounded stderr, a failed launch's stderr in
            //      the measured part, the stdin release task cancelled after a normal exit, and L4 isolated from a malformed
            //      policy file planted in its temporary repository root (P10-54: the copy time is listed in the L4 entry);
            //   f. P10-54: b and c assert the captured stderr text (host trace under COREHOST_TRACE=1), not only the marker;
            //   g. P10-56: the captured stderr is kept bounded (StderrKeep, its full size stated in the entry; ReadBounded
            //      self-tested on a long text), the start count also through a using alias and a using static Start call,
            //      the malformed self-test reuses the full run's isolated copy (policy file planted, then removed; one copy),
            //      and the CLI environment is an argument of Cli (no captured state);
            //   h. P10-58: the isolated copy removed in a finally around its whole lifetime (a throw planted after a copy)
            //      and keyed by source dll (a second dll gets its own copy), the kept stderr head never ends on a lone high
            //      surrogate, a declaration of a method named Start not counted as a start, a killed child's unread stderr
            //      counts no written chars (the marker), and no field of this file's types (closures included) holds an
            //      environment (structural, self-tested on a planted holder).
            var selfTest = new List<string>();
            var missingSinks = new List<(bool Ok, string Name)>();
            var missingLaunchesBefore = launches;
            var missing = Parity(Path.Combine(root, "p10-48-absent", "Bim.Cli.dll"), Handled, (ok, name) => missingSinks.Add((ok, name)));
            var missingOk = missingSinks.Count == 1 && !missingSinks[0].Ok && missingSinks[0].Name.StartsWith("CLI parity precondition:", StringComparison.Ordinal)
                && missing.Launches == 0 && launches == missingLaunchesBefore && missing.Measured.Count == 0;
            selfTest.Add((missingOk ? "ok" : "FAIL") + " a missing dll (sinks " + string.Join(", ", missingSinks.Select(sink => (sink.Ok ? "pass " : "fail ") + sink.Name[..Math.Min(40, sink.Name.Length)]))
                + "; launches " + (launches - missingLaunchesBefore).ToString(CultureInfo.InvariantCulture) + "; cases " + missing.Measured.Count.ToString(CultureInfo.InvariantCulture) + ")");
            var plantedSinks = new List<(bool Ok, string Name)>();
            var onlyL2 = new[] { "L2" };
            var planted = Parity(cliDll, line =>
            {
                if (line.Contains("\"id\":81,", StringComparison.Ordinal)) argumentSends++;
                return Handled(line);
            }, (ok, name) => plantedSinks.Add((ok, name)), onlyL2, trace: true);
            // P10-52: the failing entry carries the CLI stderr part (CliPart, bounded). P10-54: the captured stderr text
            // itself, not only the marker: the planted run's child writes host trace to stderr (COREHOST_TRACE), so the
            // entry must carry that non-empty text bounded; an empty capture reds.
            var plantedErr = planted.Stderrs.Count == 1 ? planted.Stderrs[0] : "";
            // P10-56: the kept text is at most StderrKeep chars, its full size counted and stated.
            var plantedChars = planted.StderrChars.Count == 1 ? planted.StderrChars[0] : -1;
            // P10-62: the kept length is keep chars when the text was longer, or keep - 1 only when ReadBounded recorded a
            // cut on a surrogate pair (StderrPairCuts); an ASCII head of keep - 1 with no pair cut recorded reds.
            var plantedCut = planted.StderrPairCuts.Count == 1 && planted.StderrPairCuts[0];
            var plantedOk = plantedSinks.Count == 2 && plantedSinks[0].Ok && !plantedSinks[1].Ok && planted.Failing.Count == 1 && planted.Failing[0] == "L2"
                && planted.Measured.Count == 1 && planted.Measured[0].StartsWith("FAIL L2 (sends 1) ", StringComparison.Ordinal)
                && plantedErr.Contains("Tracing enabled", StringComparison.Ordinal) && plantedErr.Length <= StderrKeep
                && KeptHeadOk(plantedErr, plantedChars, StderrKeep, plantedCut)
                && planted.Measured[0].EndsWith(" stderr " + BoundedStderr(plantedErr, plantedChars), StringComparison.Ordinal)
                && planted.Launches == 1;
            selfTest.Add((plantedOk ? "ok" : "FAIL") + " a send planted in L2 (failing " + string.Join(", ", planted.Failing) + "; " + string.Join(" ; ", planted.Measured.Select(entry => entry[..Math.Min(30, entry.Length)]))
                + "; CLI launches " + planted.Launches.ToString(CultureInfo.InvariantCulture) + " of the full run's " + full.Launches.ToString(CultureInfo.InvariantCulture) + ", "
                + (full.Launches - planted.Launches).ToString(CultureInfo.InvariantCulture) + " saved; captured stderr " + plantedErr.Length.ToString(CultureInfo.InvariantCulture) + " chars kept of "
                + plantedChars.ToString(CultureInfo.InvariantCulture) + " written, at most " + StderrKeep.ToString(CultureInfo.InvariantCulture) + " kept)");

            // c. the timeout self-test, its dll a named precondition.
            (bool Ran, bool Ok, string Entry) TimeoutSelfTest(string dll, Action<bool, string> sink)
            {
                var exists = File.Exists(dll);
                sink(exists, "Cli timeout self-test precondition: the Release Bim.Mcp.dll exists (the child that never exits while stdin is open), else it is not launched | " + dll);
                if (!exists) return (false, true, "not run: no " + dll);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                string timeout;
                try { var (stdout, exit, _, _, _, _) = Cli(dll, Traced(), 3000, 30000); timeout = "returned exit " + exit.ToString(CultureInfo.InvariantCulture) + " stdout " + stdout; }
                catch (TimeoutException error) { timeout = error.Message; }
                var waited = clock.ElapsedMilliseconds;
                // P10-52: the timeout message ends with the killed child's stderr (bounded). P10-54: the text itself: the child
                // writes host trace to stderr (COREHOST_TRACE) before it blocks on stdin, so the part after the marker is that
                // captured text; an empty capture reds.
                var marker = timeout.IndexOf(" | stderr ", StringComparison.Ordinal);
                var killedErr = marker < 0 ? "" : timeout[(marker + " | stderr ".Length)..];
                var ok = timeout.StartsWith("CLI timed out after 3000 ms, killed (exited True), stdin release task Canceled:", StringComparison.Ordinal)
                    && killedErr.Contains("Tracing enabled", StringComparison.Ordinal) && waited < 20000;
                return (true, ok, timeout + "; " + waited.ToString(CultureInfo.InvariantCulture) + " ms");
            }
            var timeoutSinks = new List<(bool Ok, string Name)>();
            var timeoutLaunchesBefore = launches;
            var absentTimeout = TimeoutSelfTest(Path.Combine(root, "p10-50-absent", "Bim.Mcp.dll"), (ok, name) => timeoutSinks.Add((ok, name)));
            var absentTimeoutOk = timeoutSinks.Count == 1 && !timeoutSinks[0].Ok && timeoutSinks[0].Name.StartsWith("Cli timeout self-test precondition:", StringComparison.Ordinal)
                && !absentTimeout.Ran && launches == timeoutLaunchesBefore;
            selfTest.Add((absentTimeoutOk ? "ok" : "FAIL") + " a missing timeout-child dll (sinks " + string.Join(", ", timeoutSinks.Select(sink => (sink.Ok ? "pass " : "fail ") + sink.Name[..Math.Min(40, sink.Name.Length)]))
                + "; launches " + (launches - timeoutLaunchesBefore).ToString(CultureInfo.InvariantCulture) + "; " + absentTimeout.Entry + ")");
            var mcpDll = Path.Combine(root, "interfaces", "mcp", "bin", "Release", "net8.0", "Bim.Mcp.dll");
            var timeoutRun = TimeoutSelfTest(mcpDll, Check);
            selfTest.Add((timeoutRun.Ok ? "ok" : "FAIL") + " a child that never exits (" + timeoutRun.Entry + ")");

            // d. static: one launcher, the L4 label. P10-52: the file is read once (ownSource, also used by the root-walk
            // check below); the start count recognises Process.Start( and new Process( with or without the namespace
            // (ProcessStarts, self-tested on snippets built by concatenation so this file's own strings do not count; a
            // message string spelling either form would count, so the messages here name them in words).
            var ownSource = File.ReadAllText(Path.Combine(root, "tests", "mcp", "RepeatedEnvelopeKeyTests.cs"));
            var starts = ProcessStarts(ownSource);
            var oneLauncher = starts == 1;
            selfTest.Add((oneLauncher ? "ok" : "FAIL") + " one process launcher (Launch) in this file (process starts " + starts.ToString(CultureInfo.InvariantCulture) + ")");
            var startForms = new (string Snippet, int Expected)[]
            {
                ("using var p = System.Diagnostics.Process" + ".Start(info);", 1),
                ("using var p = Process" + ".Start(info);", 1),
                ("using var p = Process" + " . Start (info);", 1),
                ("var p = new " + "Process();", 1),
                ("var p = new " + "Process { StartInfo = info }; p.Start();", 1),
                ("var p = new " + "System.Diagnostics.Process();", 1),
                ("var p = new " + "global::System.Diagnostics.Process();", 1),
                ("Process p = new" + "();", 1),
                ("using Process p = new" + "() { StartInfo = info };", 1),
                ("System.Diagnostics.Process? p = new" + " ();", 1),
                ("global::System.Diagnostics.Process p = new" + "();", 1),
                ("ProcessStartInfo info = new" + "(\"dotnet\");", 0),
                ("var info = new " + "ProcessStartInfo(\"dotnet\"); var q = new " + "System.Diagnostics.ProcessStartInfo();", 0),
                ("// Process" + ".Start(info); new " + "Process();\nvar watch = System.Diagnostics.Stopwatch.StartNew();", 0),
                // P10-56: a using alias of Process and a using static Process Start call.
                ("using P = System.Diagnostics." + "Process;\nusing var p = P" + ".Start(info);", 1),
                ("using P = global::System.Diagnostics." + "Process;\nvar p = new " + "P();", 1),
                ("using Launcher = System.Diagnostics." + "Process;\nLauncher? p = new" + "(); var q = new " + "Launcher { StartInfo = info };", 2),
                ("using static System.Diagnostics." + "Process;\nusing var p = " + "Start(info);", 1),
                ("using static System.Diagnostics." + "Process;\nreturn " + "Start(info) ?? Process" + " . Start (info); var w = Stopwatch.StartNew(); p.Start();", 2),
                ("using P = System.Diagnostics." + "ProcessStartInfo;\nvar i = new " + "P(); P j = new" + "();", 0),
                ("using static System.Diagnostics." + "ProcessStartInfo;\nvar p = " + "Start(info);", 0),
                ("var p = " + "Start(info); // no using static of Process", 0),
                // P10-58: a declaration of a method (or local function) named Start is not a call.
                ("using static System.Diagnostics." + "Process;\nstatic void " + "Start(int x) { }", 0),
                ("using static System.Diagnostics." + "Process;\nProcess? " + "Start(ProcessStartInfo i) => " + "Start(i);", 1),
                ("using static System.Diagnostics." + "Process;\nIEnumerable<int> " + "Start(int n) { yield return n; } int[] " + "Start(long n) => []; var q = x ?? " + "Start(info);", 1),
                // P10-60: a ternary with no space before ? is a call (the parameter list of a declaration is followed by a
                // body, => or ;), and so is a Start call after ref or a LINQ query keyword; a nullable return type stays a
                // declaration, with or without a space before ?.
                ("using static System.Diagnostics." + "Process;\nvar p = ready? " + "Start(info) : null; var q = ready?" + "Start(info) : null;", 2),
                ("using static System.Diagnostics." + "Process;\nint? " + "Start(int n) { return n; } int?" + "Start(long n) => null; int? " + "Start(short n);", 0),
                ("using static System.Diagnostics." + "Process;\nref var p = ref " + "Start(info);", 1),
                ("using static System.Diagnostics." + "Process;\nvar ps = from i in infos where " + "Start(i) != null orderby " + "Start(i).Id select " + "Start(i);", 3),
                ("using static System.Diagnostics." + "Process;\nvar gs = from i in infos join j in infos on " + "Start(i).Id equals " + "Start(j).Id group " + "Start(i) by " + "Start(j).Id;", 4),
                // P10-62: BodyFollows reads literals by CodeOf's grammar (CodeOf keeps them): a verbatim literal ending in a
                // backslash, a raw literal holding a quote and a close paren, a char literal and an interpolated literal
                // in a parameter list; a comparison a > Start(i); ending a statement is a call (no matching generic open
                // before the >), a generic or tuple return type stays a declaration.
                ("using static System.Diagnostics." + "Process;\nstatic void " + "Start(string a = @\"C:\\\") { }", 0),
                ("using static System.Diagnostics." + "Process;\nstatic void " + "Start(string a = \"\"\"x\")y\"\"\") { }", 0),
                ("using static System.Diagnostics." + "Process;\nstatic void " + "Start(char a = ')') { } static void " + "Start(string a = $\"(\") => a;", 0),
                ("using static System.Diagnostics." + "Process;\nvar p = " + "Start($\"{(x)}\");", 1),
                ("using static System.Diagnostics." + "Process;\nvar b = a > " + "Start(i); return a >" + "Start(i);", 2),
                ("using static System.Diagnostics." + "Process;\nTask<(int A, int B)> " + "Start(int n); List<Dictionary<int, string>> " + "Start(long n) { }", 0),
            };
            var formsWrong = startForms.Where(form => ProcessStarts(form.Snippet) != form.Expected)
                .Select(form => form.Snippet + " => " + ProcessStarts(form.Snippet).ToString(CultureInfo.InvariantCulture) + " (expected " + form.Expected.ToString(CultureInfo.InvariantCulture) + ")").ToList();
            var formsOk = formsWrong.Count == 0;
            selfTest.Add((formsOk ? "ok" : "FAIL") + " the start count recognises both start forms (the Start call and the constructor, also target-typed into a declared Process variable) with and without the namespace, also through a using alias of Process and a using static Process Start call, not ProcessStartInfo, comments or (P10-58) a declaration of a method named Start (a type, generic, array or nullable type before the name); not recognised: a namespace alias before Process in a constructor, a target-typed constructor assigned to an untyped or earlier-declared variable; over-counted: a bare Start call of another type's static method in a file with using static Process, and (P10-62, fixed) a comparison a > Start call ending a statement is counted (no matching generic open), literals in a parameter list read by CodeOf's grammar; (P10-60) counted: a ternary Start call with no space before the question mark, a Start call after ref or a LINQ query keyword ("
                + startForms.Length.ToString(CultureInfo.InvariantCulture) + " snippets; wrong: " + string.Join(" ; ", formsWrong) + ")");
            // P10-64: LiteralEnd (BodyFollows' copy of CodeOf's literal grammar) ends each sample literal exactly where CodeOf
            // itself ends it (CodeOfLiteralEnd: a comment marker inserted there is removed, one inserted earlier is kept as
            // literal text), one sample per literal kind (regular, verbatim, raw, interpolated, char); a naive next-quote end
            // differs on 8 of them, so the samples tell the grammars apart.
            var spansWrong = LiteralSamples.Where(sample => LiteralEnd(sample.Text, sample.Start) != sample.End || CodeOfLiteralEnd(sample.Text, sample.Start) != sample.End)
                .Select(sample => sample.Text.Replace("\n", "\\n", StringComparison.Ordinal) + " => LiteralEnd " + LiteralEnd(sample.Text, sample.Start).ToString(CultureInfo.InvariantCulture)
                    + ", CodeOf " + CodeOfLiteralEnd(sample.Text, sample.Start).ToString(CultureInfo.InvariantCulture) + " (expected " + sample.End.ToString(CultureInfo.InvariantCulture) + ")").ToList();
            // P10-66: the samples that differ are named (1-based) and must be exactly NaiveDiffering; CodeOfLiteralEnd's
            // marker assumptions are checked on each sample (MarkerAssumptionsHold), and the check reds on planted breaks.
            var naiveDiffering = LiteralSamples.Select((sample, at) => (Sample: sample, Number: at + 1))
                .Where(item => item.Sample.Text.IndexOf(item.Sample.Text[item.Sample.Start], item.Sample.Start + 1) + 1 != CodeOfLiteralEnd(item.Sample.Text, item.Sample.Start))
                .Select(item => item.Number).ToList();
            var naiveDiffers = naiveDiffering.Count;
            var assumptionsBroken = LiteralSamples.Select((sample, at) => (Sample: sample, Number: at + 1))
                .Where(item => !MarkerAssumptionsHold(item.Sample.Text, item.Sample.Start, item.Sample.End)).Select(item => item.Number).ToList();
            var assumptionsLive = !MarkerAssumptionsHold("\"a/b\" ;", 0, 5) && !MarkerAssumptionsHold("\"ab\"* ;", 0, 4) && !MarkerAssumptionsHold("\"a*\" ;", 0, 4)
                && !MarkerAssumptionsHold("'a' \"b\" ;", 4, 7) && MarkerAssumptionsHold("\"ab\" ; \"/*\"", 0, 4);
            var spansOk = spansWrong.Count == 0 && naiveDiffers == NaiveDiffering.Length && naiveDiffering.SequenceEqual(NaiveDiffering) && assumptionsBroken.Count == 0 && assumptionsLive;
            selfTest.Add((spansOk ? "ok" : "FAIL") + " the literal span LiteralEnd skips equals the span CodeOf keeps as that literal (" + LiteralSamples.Length.ToString(CultureInfo.InvariantCulture)
                + " samples: regular, regular cut by a newline, verbatim, two raw, interpolated regular, verbatim and raw, three char, and the stated hole-quote limit; a naive next-quote end differs on "
                + naiveDiffers.ToString(CultureInfo.InvariantCulture) + " of them, samples " + string.Join(", ", naiveDiffering) + " (expected " + NaiveDiffering.Length.ToString(CultureInfo.InvariantCulture)
                + ", samples " + string.Join(", ", NaiveDiffering) + ": an escaped quote, a newline cut, a doubled verbatim quote, two raw runs, a doubled interpolated verbatim quote, an interpolated raw run and an escaped char quote"
                + " each end past the next quote; samples 6, 10, 11 and 12 end at it, so the 8 show the samples tell the grammars apart); marker assumptions (no / or * anywhere in the sample literal's span, no literal before the sample's) broken on samples: "
                + string.Join(", ", assumptionsBroken) + " (expected none), the check reds on planted / and * breaks and an earlier literal: " + assumptionsLive + "; wrong: " + string.Join(" ; ", spansWrong) + ")");
            // P10-64: the real files' start counts (every .cs file under tests, interfaces, evaluation, core and runtimes,
            // bin and obj skipped) are the same under the P10-62 GenericClose rule and the earlier any-> rule (only a bare
            // Start call in a file with using static Process can move, and the count of such files is printed), this file's
            // count stays 1, and the earlier rule is live (it reads the comparison snippet a > Start call as declarations).
            // P10-72: the floor on the real-file count, one constant shared by realStartsOk and guardScopeOk.
            const int realFilesFloor = 100;
            var realStarts = new[] { "tests", "interfaces", "evaluation", "core", "runtimes" }.Select(folder => Path.Combine(root, folder)).Where(Directory.Exists)
                .SelectMany(folder => Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
                .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
                .Where(path => !path.Contains("/bin/", StringComparison.Ordinal) && !path.Contains("/obj/", StringComparison.Ordinal))
                .OrderBy(path => path, StringComparer.Ordinal)
                .Select(path =>
                {
                    var text = File.ReadAllText(Path.Combine(root, path));
                    return (Path: path, Now: ProcessStarts(text), Before: ProcessStarts(text, matchGenericClose: false), UsingStatic: UsingStaticProcess.IsMatch(DocUpdateLinkTests.CodeOf(text)),
                        Literals: StartPatternLiterals(text));
                }).ToList();
            var startsMoved = realStarts.Where(file => file.Now != file.Before).Select(file => file.Path + " " + file.Before.ToString(CultureInfo.InvariantCulture) + " -> " + file.Now.ToString(CultureInfo.InvariantCulture)).ToList();
            var ownStarts = realStarts.Where(file => file.Path == "tests/mcp/RepeatedEnvelopeKeyTests.cs").Select(file => file.Now).ToList();
            var comparison = "using static System.Diagnostics." + "Process;\nvar b = a > " + "Start(i); return a >" + "Start(i);";
            var earlierRuleLive = ProcessStarts(comparison) == 2 && ProcessStarts(comparison, matchGenericClose: false) == 0;
            var realStartsOk = realStarts.Count > realFilesFloor && startsMoved.Count == 0 && ownStarts.Count == 1 && ownStarts[0] == 1 && earlierRuleLive;
            // P10-66: the figures are printed beside their expected values with the reason: the file count must exceed 100
            // (the five folders hold several hundred .cs files; fewer means the walk lost a folder or the filter grew), the
            // total under both rules must be equal (only that is pinned: the total itself grows as files add launches).
            selfTest.Add((realStartsOk ? "ok" : "FAIL") + " the P10-62 GenericClose change moves no real file's start count (" + realStarts.Count.ToString(CultureInfo.InvariantCulture)
                + " files (expected more than " + realFilesFloor.ToString(CultureInfo.InvariantCulture) + ": the five folders hold several hundred .cs files, fewer means the walk lost a folder), "
                + realStarts.Sum(file => file.Now).ToString(CultureInfo.InvariantCulture) + " starts now and " + realStarts.Sum(file => file.Before).ToString(CultureInfo.InvariantCulture)
                + " under the earlier rule (expected equal: GenericClose can only move a bare Start call in a file that imports Process statically; the total itself is not pinned, it grows as files add launches)"
                + "; files with using static Process: " + realStarts.Count(file => file.UsingStatic).ToString(CultureInfo.InvariantCulture)
                + "; this file: " + string.Join(", ", ownStarts) + "; earlier rule live on the comparison snippet: " + earlierRuleLive + "; moved: " + string.Join(" ; ", startsMoved)
                + "; per file: " + string.Join(", ", realStarts.Where(file => file.Now > 0).Select(file => file.Path + " " + file.Now.ToString(CultureInfo.InvariantCulture))) + ")");
            // P10-52: the L4 label the parity case actually uses (from the case table), and a mutant table with a plain L4
            // label (missing dll: no launch) that must red the same predicate.
            var l4Used = full.Labels.SingleOrDefault(label => label == "L4" || label.StartsWith("L4 ", StringComparison.Ordinal));
            var mutantLaunchesBefore = launches;
            var mutant = Parity(Path.Combine(root, "p10-52-absent", "Bim.Cli.dll"), Handled, (_, _) => { }, l4Label: "L4");
            var l4Mutant = mutant.Labels.SingleOrDefault(label => label == "L4" || label.StartsWith("L4 ", StringComparison.Ordinal));
            var l4Named = L4Named(l4Used) && l4Mutant == "L4" && !L4Named(l4Mutant) && launches == mutantLaunchesBefore;
            selfTest.Add((l4Named ? "ok" : "FAIL") + " the L4 parity case's own label names its .bim policy-file dependence (" + (l4Used ?? "<no L4 case>")
                + "); a plain L4 label reds it (mutant " + (l4Mutant ?? "<no L4 case>") + ": " + (L4Named(l4Mutant) ? "passes" : "fails") + ")");
            // P10-52: bounded stderr; a failed launch (dotnet on a missing dll) reports its stderr in the measured CLI part.
            var longStderr = BoundedStderr(new string('e', 5000));
            var boundOk = longStderr.Length < StderrBound + 40 && longStderr.EndsWith("...(5000 chars)", StringComparison.Ordinal) && BoundedStderr("short") == "short";
            selfTest.Add((boundOk ? "ok" : "FAIL") + " stderr is bounded (" + longStderr.Length.ToString(CultureInfo.InvariantCulture) + " chars of 5000)");
            string failedLaunch;
            bool failedOk;
            try
            {
                var (failedOut, failedExit, failedErr, _, failedChars, _) = Cli(Path.Combine(root, "p10-52-absent", "Bim.Cli.dll"), null, 60000, 0);
                var part = CliPart(failedOut, failedExit, failedErr, failedChars, failedExit != 0);
                failedOk = failedExit != 0 && failedErr.Trim().Length > 0 && part.Contains(" stderr " + BoundedStderr(failedErr, failedChars), StringComparison.Ordinal);
                failedLaunch = part;
            }
            catch (TimeoutException error) { failedOk = false; failedLaunch = error.Message; }
            selfTest.Add((failedOk ? "ok" : "FAIL") + " a failed CLI launch (dotnet on a missing dll) reports its stderr in the measured part (" + BoundedStderr(failedLaunch) + ")");
            // P10-52: the stdin release task after a normal exit: the CLI exits on its own long before the 30 s release,
            // and Launch cancels the release task (Canceled), so nothing outlives the launch.
            string normalEntry;
            bool normalOk;
            if (!File.Exists(cliDll)) { normalOk = false; normalEntry = "no " + cliDll; }
            else
            {
                var normalWork = Path.Combine(Path.GetTempPath(), "p10-52-normal-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(normalWork);
                try
                {
                    var input = Path.Combine(normalWork, "project.json");
                    File.WriteAllText(input, surrogateProject);
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    var (normalOut, normalExit, _, normalRelease, _, _) = Cli(cliDll, null, 120000, 30000, "validate", input);
                    var waited = clock.ElapsedMilliseconds;
                    normalOk = normalRelease == TaskStatus.Canceled && normalOut.StartsWith(ConvertedPrefix, StringComparison.Ordinal) && waited < 20000;
                    normalEntry = "release task " + normalRelease + ", exit " + normalExit.ToString(CultureInfo.InvariantCulture) + ", " + waited.ToString(CultureInfo.InvariantCulture) + " ms";
                }
                catch (TimeoutException error) { normalOk = false; normalEntry = error.Message; }
                finally { try { Directory.Delete(normalWork, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
            }
            selfTest.Add((normalOk ? "ok" : "FAIL") + " the stdin release task is cancelled after a normal exit (" + normalEntry + ")");
            // P10-52: L4 isolation: a malformed .bim/revit-enabled-roots.txt planted in L4's temporary repository root turns
            // the CLI side into allowlist_invalid (L4 fails alone), so the full run's L4 does not read this repository's file.
            var malformedSinks = new List<(bool Ok, string Name)>();
            var malformed = Parity(cliDll, Handled, (ok, name) => malformedSinks.Add((ok, name)), new[] { L4ParityLabel }, policyText: "relative/not-absolute\n");
            var malformedOk = malformedSinks.Count == 2 && malformedSinks[0].Ok && !malformedSinks[1].Ok && malformed.Failing.Count == 1 && malformed.Failing[0] == L4ParityLabel
                && malformed.Measured.Count == 1 && malformed.Measured[0].Contains("| cli {\"status\":\"failed\",\"code\":\"allowlist_invalid\"", StringComparison.Ordinal)
                && full.Measured.Count(entry => System.Text.RegularExpressions.Regex.IsMatch(entry, @" \| temporary repository root \(copied in [0-9]+ ms\), \.bim/revit-enabled-roots\.txt absent\z")) == 1
                && System.Text.RegularExpressions.Regex.IsMatch(malformed.Measured[0], @" \| temporary repository root \(copied in [0-9]+ ms, reused\), \.bim/revit-enabled-roots\.txt planted\z") && malformed.Launches == 1;
            // P10-56: one copy for both runs, and the planted policy file removed after the malformed run.
            var policyRemoved = isolatedRoots.Made.All(copy => !File.Exists(PolicyOf(copy)));
            var oneCopy = isolatedRoots.Copies == 1;
            malformedOk = malformedOk && policyRemoved && oneCopy;
            selfTest.Add((malformedOk ? "ok" : "FAIL") + " a malformed .bim/revit-enabled-roots.txt in L4's temporary root answers allowlist_invalid there, the copy time listed in the entry, the full run's copy reused (copies "
                + isolatedRoots.Copies.ToString(CultureInfo.InvariantCulture) + ", policy file removed after the run: " + policyRemoved + ") (" + string.Join(" ; ", malformed.Measured.Select(entry => BoundedStderr(entry) + " ..." + entry[Math.Max(0, entry.Length - 120)..])) + ")");
            // P10-56: ReadBounded keeps at most keep chars and counts all of them; BoundedStderr states the full size.
            string keptLong, keptShort;
            long charsLong, charsShort;
            using (var longReader = new StringReader(new string('t', StderrKeep * 3))) { (keptLong, charsLong, _) = ReadBounded(longReader, StderrKeep).GetAwaiter().GetResult(); }
            using (var shortReader = new StringReader("short")) { (keptShort, charsShort, _) = ReadBounded(shortReader, StderrKeep).GetAwaiter().GetResult(); }
            var keepOk = keptLong.Length == StderrKeep && charsLong == StderrKeep * 3L && keptShort == "short" && charsShort == 5
                && BoundedStderr(keptLong, charsLong).EndsWith("...(" + (StderrKeep * 3).ToString(CultureInfo.InvariantCulture) + " chars)", StringComparison.Ordinal)
                && BoundedStderr("short", 5) == "short";
            selfTest.Add((keepOk ? "ok" : "FAIL") + " a child's stderr is kept to at most " + StderrKeep.ToString(CultureInfo.InvariantCulture) + " chars in memory, every char counted and the full size stated (kept "
                + keptLong.Length.ToString(CultureInfo.InvariantCulture) + " of " + charsLong.ToString(CultureInfo.InvariantCulture) + ")");
            // P10-58: structural: no field (static or instance) of this file's types, compiler closures included (so a
            // captured local counts), holds a child environment; the traced map is made at each use (Traced()). The scan
            // skips the planted holder by reference and finds its static field when it scans that type alone.
            var environmentFields = EnvironmentFields(typeof(RepeatedEnvelopeKeyTests), typeof(PlantedEnvironmentHolder));
            var plantedFields = EnvironmentFields(typeof(PlantedEnvironmentHolder), null);
            var noCapturedEnvironment = environmentFields.Count == 0 && plantedFields.Count == 1 && plantedFields[0].StartsWith("PlantedEnvironmentHolder.Held ", StringComparison.Ordinal)
                && PlantedEnvironmentHolder.Held.Count == 1;
            selfTest.Add((noCapturedEnvironment ? "ok" : "FAIL") + " the CLI child environment is passed to Cli as an argument: no field of this file's types, closures included, holds an environment (an allowlist of environment types: string-to-string maps, IDictionary, Hashtable, StringDictionary, ProcessStartInfo; found "
                + (environmentFields.Count == 0 ? "none" : string.Join(", ", environmentFields)) + "; planted holder: " + string.Join(", ", plantedFields) + ")");
            // P10-58: the isolated copy's lifetime and key, on a cache of its own over two small source folders. A throw
            // planted after the copies are made still removes the cache's folder (a using declaration, as for the shared
            // copy above); a second source dll gets its own copy (neither reusing nor overwriting the first's), the first
            // is reused.
            string? probeWork = null;
            var probeInside = false;
            var probeThrown = false;
            var keyOk = false;
            var keyEntry = "";
            var probeSources = Path.Combine(Path.GetTempPath(), "p10-58-sources-" + Guid.NewGuid().ToString("N"));
            try
            {
                string ProbeSource(string name, string content)
                {
                    var folder = Path.Combine(probeSources, name);
                    Directory.CreateDirectory(folder);
                    var path = Path.Combine(folder, "Probe.dll");
                    File.WriteAllText(path, content);
                    return path;
                }
                var probeFirst = ProbeSource("a", "first");
                var probeSecond = ProbeSource("b", "second");
                try
                {
                    using var probe = new IsolatedCliCache("p10-58-probe-");
                    probeWork = probe.Work;
                    var (copyA, reusedA) = probe.Get(probeFirst);
                    var (copyAgain, reusedAgain) = probe.Get(probeFirst);
                    var (copyB, reusedB) = probe.Get(probeSecond);
                    var textA = File.ReadAllText(copyA.Dll);
                    var textB = File.ReadAllText(copyB.Dll);
                    keyOk = !reusedA && reusedAgain && copyAgain.Dll == copyA.Dll && !reusedB && copyB.Dll != copyA.Dll && probe.Copies == 2 && textA == "first" && textB == "second";
                    keyEntry = "first " + (reusedA ? "reused" : "copied") + ", again " + (reusedAgain ? "reused" : "copied") + ", second " + (reusedB ? "reused" : "copied")
                        + (copyB.Dll == copyA.Dll ? " into the first's folder" : " into its own folder") + ", copies " + probe.Copies.ToString(CultureInfo.InvariantCulture)
                        + ", first copy reads " + textA + ", second reads " + textB;
                    probeInside = Directory.Exists(probe.Work);
                    throw new InvalidOperationException("p10-58 planted throw");
                }
                catch (InvalidOperationException) { probeThrown = true; }
            }
            finally { try { Directory.Delete(probeSources, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
            var probeRemoved = probeWork is not null && !Directory.Exists(probeWork);
            var lifetimeOk = probeThrown && probeInside && probeRemoved && keyOk;
            selfTest.Add((lifetimeOk ? "ok" : "FAIL") + " the isolated copy is removed in a finally around its whole lifetime (a throw planted after the copies: thrown " + probeThrown
                + ", folder existed " + probeInside + ", removed " + probeRemoved + ") and keyed by source dll (" + keyEntry + ")");
            // P10-58: ReadBounded cut between the halves of a surrogate pair (between reads: keep - 1 chars then the pair;
            // inside one read: keep 3 on two chars then the pair) keeps the head without the high half; a pair kept whole
            // before the cut stays. Every char is counted.
            const string SurrogatePair = "\U0001F600";
            string keptCut, keptWhole, keptSmall;
            long charsCut, charsWhole, charsSmall;
            bool pairCutCut, pairCutWhole, pairCutSmall;
            using (var cutReader = new StringReader(new string('t', StderrKeep - 1) + SurrogatePair + "tail")) { (keptCut, charsCut, pairCutCut) = ReadBounded(cutReader, StderrKeep).GetAwaiter().GetResult(); }
            using (var wholeReader = new StringReader(new string('t', StderrKeep - 2) + SurrogatePair + "tail")) { (keptWhole, charsWhole, pairCutWhole) = ReadBounded(wholeReader, StderrKeep).GetAwaiter().GetResult(); }
            using (var smallReader = new StringReader("ab" + SurrogatePair + "c")) { (keptSmall, charsSmall, pairCutSmall) = ReadBounded(smallReader, 3).GetAwaiter().GetResult(); }
            static string LastOf(string text) => text.Length == 0 ? "<empty>" : "U+" + ((int)text[^1]).ToString("X4", CultureInfo.InvariantCulture);
            var cutOk = keptCut == new string('t', StderrKeep - 1) && charsCut == StderrKeep + 5L
                && keptWhole == new string('t', StderrKeep - 2) + SurrogatePair && charsWhole == StderrKeep + 4L
                && keptSmall == "ab" && charsSmall == 5 && pairCutCut && !pairCutWhole && pairCutSmall;
            selfTest.Add((cutOk ? "ok" : "FAIL") + " the kept stderr head never ends on a lone high surrogate (cut between reads: kept " + keptCut.Length.ToString(CultureInfo.InvariantCulture)
                + " chars ending " + LastOf(keptCut) + " of " + charsCut.ToString(CultureInfo.InvariantCulture) + "; pair kept whole: " + keptWhole.Length.ToString(CultureInfo.InvariantCulture)
                + " ending " + LastOf(keptWhole) + "; cut inside a read, keep 3: kept " + keptSmall.Length.ToString(CultureInfo.InvariantCulture) + " ending " + LastOf(keptSmall)
                + " of " + charsSmall.ToString(CultureInfo.InvariantCulture) + "; P10-62 pair cut recorded: " + pairCutCut + ", " + pairCutWhole + ", " + pairCutSmall + ")");
            // P10-60: BoundedStderr cuts at StderrBound by the same rule as ReadBounded: a cut between the halves of a
            // surrogate pair drops the high half too (StderrBound - 1 chars kept); a pair kept whole before the cut stays;
            // well-formed text (ASCII) reads as before. The planted-L2 check (KeptHeadOk) accepts keep - 1 kept chars when
            // ReadBounded's cut fell on a pair (the dropped high half), and nothing shorter.
            // P10-62: only when that pair cut is recorded (ReadBounded's PairCut): an ASCII head of keep - 1 with none
            // recorded reds, keep chars with one recorded reds, and a short text that fit records none.
            var boundCut = BoundedStderr(new string('e', StderrBound - 1) + SurrogatePair + "tail");
            var boundWhole = BoundedStderr(new string('e', StderrBound - 2) + SurrogatePair + "tail");
            var boundAscii = BoundedStderr(new string('e', 5000), 9000);
            var boundPairOk = boundCut == new string('e', StderrBound - 1) + "...(" + (StderrBound + 5).ToString(CultureInfo.InvariantCulture) + " chars)"
                && boundWhole == new string('e', StderrBound - 2) + SurrogatePair + "...(" + (StderrBound + 4).ToString(CultureInfo.InvariantCulture) + " chars)"
                && boundAscii == new string('e', StderrBound) + "...(9000 chars)" && BoundedStderr(SurrogatePair) == SurrogatePair;
            var keptHeadOk = KeptHeadOk(new string('t', StderrKeep), StderrKeep + 9L, StderrKeep, false) && !KeptHeadOk(new string('t', StderrKeep - 1), StderrKeep + 9L, StderrKeep, false)
                && !KeptHeadOk(new string('t', StderrKeep - 2), StderrKeep + 9L, StderrKeep, false) && !KeptHeadOk(new string('t', StderrKeep - 1) + "\ud83d", StderrKeep + 9L, StderrKeep, false)
                && KeptHeadOk("short", 5, StderrKeep, false) && !KeptHeadOk("shor", 5, StderrKeep, false)
                && KeptHeadOk(new string('t', StderrKeep - 1), StderrKeep + 9L, StderrKeep, true) && !KeptHeadOk(new string('t', StderrKeep), StderrKeep + 9L, StderrKeep, true)
                && !KeptHeadOk(new string('t', StderrKeep - 2), StderrKeep + 9L, StderrKeep, true) && !KeptHeadOk("short", 5, StderrKeep, true)
                && KeptHeadOk(keptCut, charsCut, StderrKeep, pairCutCut);
            static string Tail(string text) => text.Length <= 24 ? text : "..." + text[^24..];
            selfTest.Add((boundPairOk && keptHeadOk ? "ok" : "FAIL") + " the bounded stderr never splits a surrogate pair at " + StderrBound.ToString(CultureInfo.InvariantCulture)
                + " (cut on a pair: " + Tail(boundCut) + " ending at " + LastOf(boundCut[..boundCut.IndexOf("...(", StringComparison.Ordinal)]) + "; pair kept whole: " + Tail(boundWhole)
                + "; ASCII: " + Tail(boundAscii) + "), the planted-L2 kept-length check accepts keep - 1 only after a recorded pair cut (an ASCII keep - 1 with none recorded reds) and nothing shorter: " + keptHeadOk);
            // P10-60: the shared isolated cache stays a using declaration (structural pin on this file's source: every
            // declaration of that local is using var), self-tested on a planted plain declaration and a planted using one.
            var isolatedPinned = UsingDeclared(ownSource, "isolated" + "Roots");
            var plainPlanted = UsingDeclared("var " + "isolatedRoots = new IsolatedCliCache(\"x\");", "isolated" + "Roots");
            var usingPlanted = UsingDeclared("using var " + "isolatedRoots = new IsolatedCliCache(\"x\");", "isolated" + "Roots");
            var bothPlanted = UsingDeclared("using var " + "isolatedRoots = a; IsolatedCliCache " + "isolatedRoots = b;", "isolated" + "Roots");
            // P10-62: also a nullable, generic or array plain declaration, one with no initializer (each after a using one),
            // and a using declaration with a nullable type; a use of the name is not a declaration.
            var reachPlanted = new (string Snippet, bool Expected)[]
            {
                ("IsolatedCliCache? " + "isolatedRoots = new IsolatedCliCache(\"x\");", false),
                ("using var " + "isolatedRoots = a; IsolatedCliCache? " + "isolatedRoots = b;", false),
                ("using var " + "isolatedRoots = a; IsolatedCliCache?" + "isolatedRoots = b;", false),
                ("using var " + "isolatedRoots = a; Lazy<IsolatedCliCache> " + "isolatedRoots = b;", false),
                ("using var " + "isolatedRoots = a; IsolatedCliCache[] " + "isolatedRoots = [];", false),
                ("using var " + "isolatedRoots = a; IsolatedCliCache " + "isolatedRoots;", false),
                ("using var " + "isolatedRoots = a; IsolatedCliCache " + "isolatedRoots, other = b;", false),
                ("using IsolatedCliCache? " + "isolatedRoots = null; var made = " + "isolatedRoots.Made; return " + "isolatedRoots;", true),
                ("await using var " + "isolatedRoots = a; Use(" + "isolatedRoots); x = " + "isolatedRoots;", true),
                ("using (var " + "isolatedRoots = a) { }", false),
                ("return " + "isolatedRoots;", false),
            };
            var reachWrong = reachPlanted.Where(form => UsingDeclared(form.Snippet, "isolated" + "Roots") != form.Expected).Select(form => form.Snippet).ToList();
            // P10-64: a later declarator after a first one in the same statement (a comma at the statement's top level, the
            // first declarator's name after a type) is a declaration: of a using statement it passes, of a plain one it reds;
            // a comma inside a call, tuple or collection is a use. Stated fail-closed limit: an attribute or a label before
            // using reads as a plain declaration (red), as does a using statement split by them.
            var declaratorPlanted = new (string Snippet, bool Expected)[]
            {
                ("using var a = x, " + "isolatedRoots = y;", true),
                ("await using var a = Make(1, 2), " + "isolatedRoots = y; return " + "isolatedRoots;", true),
                ("using IsolatedCliCache a = x, " + "isolatedRoots = y;", true),
                ("using var " + "isolatedRoots = a; var b = c, " + "isolatedRoots = d;", false),
                ("using var " + "isolatedRoots = a; IsolatedCliCache b = new(\"(\"), " + "isolatedRoots;", false),
                ("var a = x, " + "isolatedRoots = y;", false),
                ("using var " + "isolatedRoots = a; Use(b, " + "isolatedRoots); (c, " + "isolatedRoots) = t; F(x, " + "isolatedRoots, y);", true),
                ("[Obsolete] using var " + "isolatedRoots = a;", false),
                ("done: using var " + "isolatedRoots = a;", false),
                // P10-66: a generic type with a comma before the first declarator (angle-bracket depth), and a ;, { or }
                // inside a literal before the name in its statement (the statement start skips literals).
                ("using var " + "isolatedRoots = a; Dictionary<int, string> b = c, " + "isolatedRoots = d;", false),
                ("using Dictionary<int, string> b = c, " + "isolatedRoots = d;", true),
                ("using var a = F(\";\"), " + "isolatedRoots = y;", true),
                ("using var a = \"}\", " + "isolatedRoots = y;", true),
                ("using var " + "isolatedRoots = a; IsolatedCliCache b = new(\"{\"), " + "isolatedRoots = c;", false),
                ("using var " + "isolatedRoots = a; var b = \";\", " + "isolatedRoots = c;", false),
                // P10-68: the angle-depth limit (a < before the first = or top-level comma reads as a generic open): inside
                // parens the comma is a call's (a use), at top level the < swallows the comma (not a declarator; not valid
                // C# anyway), both pass; a nested generic type's commas before the first declarator, plain reds, using
                // passes; a ; inside an interpolation hole: a lambda body (no quote in the hole) is inside the literal, so the
                // later declarator is seen (plain reds, using passes); a quoted literal in the hole cuts the interpolated
                // literal (CodeOf's limit) and fails closed (red, using or plain).
                ("using var " + "isolatedRoots = a; F(b < c, " + "isolatedRoots = d);", true),
                ("using var " + "isolatedRoots = a; b < c, " + "isolatedRoots = d;", true),
                ("using var " + "isolatedRoots = a; Dictionary<int, List<string>> b = c, " + "isolatedRoots = d;", false),
                ("using Dictionary<int, List<string>> b = c, " + "isolatedRoots = d;", true),
                ("using var a = $\"{F(() => { return 1; })}\", " + "isolatedRoots = y;", true),
                ("using var " + "isolatedRoots = a; var b = $\"{F(() => { return 1; })}\", " + "isolatedRoots = c;", false),
                ("using var a = $\"{F(\";\")}\", " + "isolatedRoots = y;", false),
                ("using var " + "isolatedRoots = a; var b = $\"{F(\";\")}\", " + "isolatedRoots = c;", false),
                // P10-70: an escaped }} before a cut hole fails closed (HoleCut), using or plain; an escaped {{ alone and a
                // $$ raw literal's brace runs ({{x}} a hole, a single { text) cut nothing: a later using declarator passes,
                // a later plain one reds.
                ("using var a = $\"}} {F(\";\")}\", " + "isolatedRoots = y;", false),
                ("using var " + "isolatedRoots = a; var b = $\"}} {F(\";\")}\", " + "isolatedRoots = c;", false),
                ("using var a = $\"{{\", " + "isolatedRoots = y;", true),
                ("using var " + "isolatedRoots = a; var b = $\"{{\", " + "isolatedRoots = c;", false),
                ("using var a = $$\"\"\"{{x}}\"\"\", " + "isolatedRoots = y;", true),
                ("using var a = $$\"\"\" { \"\"\", " + "isolatedRoots = y;", true),
                ("using var " + "isolatedRoots = a; var b = $$\"\"\" { \"\"\", " + "isolatedRoots = c;", false),
            };
            var declaratorWrong = declaratorPlanted.Where(form => UsingDeclared(form.Snippet, "isolated" + "Roots") != form.Expected).Select(form => form.Snippet).ToList();
            var usingPinOk = isolatedPinned && !plainPlanted && usingPlanted && !bothPlanted && reachWrong.Count == 0 && declaratorWrong.Count == 0;
            selfTest.Add((usingPinOk ? "ok" : "FAIL") + " the shared isolated cache stays a using declaration (this file: " + isolatedPinned + "; planted plain declaration: " + plainPlanted
                + ", planted using declaration: " + usingPlanted + ", using then plain: " + bothPlanted + "; P10-62 nullable, generic, array, no-initializer and multiple plain declarations red, a nullable using declaration and uses pass, "
                + reachPlanted.Length.ToString(CultureInfo.InvariantCulture) + " snippets; wrong: " + string.Join(" ; ", reachWrong)
                + "; P10-64 a later using declarator passes, a later plain declarator reds, a comma in a call, tuple or collection is a use, an attribute or label before using reads as plain (stated, fail closed), "
                + declaratorPlanted.Length.ToString(CultureInfo.InvariantCulture) + " snippets; wrong: " + string.Join(" ; ", declaratorWrong) + ")");
            // P10-68: the statement starts are cached once per source (StatementStarts) and looked up by binary search; the
            // lookup equals the P10-66 scan from 0 (StatementStartScan) at every index of every planted snippet and at each
            // match of the name in this file, and the match and start counts on this file are printed.
            var startsDiffer = new List<string>();
            foreach (var snippet in reachPlanted.Select(form => form.Snippet)
                .Concat(declaratorPlanted.Select(form => form.Snippet)))
            {
                var snippetCode = DocUpdateLinkTests.CodeOf(snippet);
                var snippetStarts = StatementStarts(snippetCode);
                for (var at = 0; at <= snippetCode.Length; at++)
                    if (StatementStart(snippetStarts, at) != StatementStartScan(snippetCode, at))
                    {
                        startsDiffer.Add(snippet + " @" + at.ToString(CultureInfo.InvariantCulture));
                        break;
                    }
            }
            var ownCode = DocUpdateLinkTests.CodeOf(ownSource);
            var ownStatementStarts = StatementStarts(ownCode);
            var ownMatches = NameMatches(ownCode, "isolated" + "Roots");
            var ownLookupsDiffer = ownMatches.Count(found => StatementStart(ownStatementStarts, found.Index)
                != StatementStartScan(ownCode, found.Index));
            var ownDeclaration = UsingDeclaration(ownSource, "isolated" + "Roots");
            var cacheOk = startsDiffer.Count == 0 && ownLookupsDiffer == 0 && ownMatches.Count > 0 && ownDeclaration.Declared
                && ownDeclaration.Matches == ownMatches.Count && ownDeclaration.Starts == ownStatementStarts.Length;
            selfTest.Add((cacheOk ? "ok" : "FAIL") + " P10-68 statement starts cached once per source (this file: "
                + ownStatementStarts.Length.ToString(CultureInfo.InvariantCulture)
                + " starts, " + ownMatches.Count.ToString(CultureInfo.InvariantCulture) + " matches of the cache name,"
                + " each a binary search and one statement scan instead of a scan from 0); the lookup equals the scan at"
                + " every index of "
                + (reachPlanted.Length + declaratorPlanted.Length).ToString(CultureInfo.InvariantCulture)
                + " snippets and at this file's matches (differ: "
                + ownLookupsDiffer.ToString(CultureInfo.InvariantCulture) + "; " + string.Join(" ; ", startsDiffer) + ")");
            // P10-68: the start counters read literal text (CodeOf keeps literals). Guard: no single literal of this file holds
            // a start pattern; a planted message literal holding a using static of Process is caught (and turns a bare Start
            // call into a counted start), the same text split across two literals is in neither and counts nothing.
            var ownPatternLiterals = StartPatternLiterals(ownSource);
            var messagePlanted = "var m = \"using static System.Diagnostics." + "Process; is named\"; var p = " + "Start(info);";
            var messageSplit = "var m = \"using static System.Diagnostics.\" + \"" + "Process;\"; var p = " + "Start(info);";
            var plantedLiterals = StartPatternLiterals(messagePlanted);
            var splitLiterals = StartPatternLiterals(messageSplit);
            var literalGuardOk = ownPatternLiterals.Count == 0 && plantedLiterals.Count == 1 && ProcessStarts(messagePlanted) == 1
                && splitLiterals.Count == 0 && ProcessStarts(messageSplit) == 0;
            selfTest.Add((literalGuardOk ? "ok" : "FAIL") + " P10-68 no literal of this file holds a process start pattern"
                + " (the counters read literal text; found "
                + ownPatternLiterals.Count.ToString(CultureInfo.InvariantCulture)
                + (ownPatternLiterals.Count == 0 ? "" : ": " + string.Join(" ; ", ownPatternLiterals))
                + "); a planted message literal with a using static of Process is caught ("
                + plantedLiterals.Count.ToString(CultureInfo.InvariantCulture) + " literal, starts counted "
                + ProcessStarts(messagePlanted).ToString(CultureInfo.InvariantCulture)
                + "), split across two literals it is in neither (" + splitLiterals.Count.ToString(CultureInfo.InvariantCulture)
                + " literals, starts " + ProcessStarts(messageSplit).ToString(CultureInfo.InvariantCulture) + ")");
            // P10-70: HoleCut reads each interpolated literal's braces by the C# rules, pinned on planted literals (the
            // cut literal's text, or none): an escaped {{ alone, an escaped }} before a cut hole, a $$ raw literal's {{x}}
            // hole and single { text, a raw hole holding a quote, a char literal holding a brace in a hole (before a cut
            // and alone), a verbatim hole cut by a quote and a {{{ run (an escape then a hole).
            var holePins = new (string Code, string? Cut, bool NonCSharp)[]
            {
                ("var a = $\"{{\";", null, false),
                ("var a = $\"}} {F(\";\")}\";", "$\"}} {F(\"", false),
                ("var a = $$\"\"\"{{x}}\"\"\";", null, false),
                ("var a = $$\"\"\" { \"\"\";", null, false),
                ("var a = $$\"\"\"{{F(\")\")}}\"\"\";", null, false),
                ("var a = $\"{F('}', \";\")}\";", "$\"{F('}', \"", false),
                ("var a = $\"{'{'}\";", null, false),
                ("var a = $@\"{F(\"a\")}\";", "$@\"{F(\"", false),
                ("var a = $\"{{{x}}}\";", null, false),
                // P10-72: a lone } outside a hole (the stated skip) before a cut hole and alone; $$ runs longer than n
                // (a {{{ opening: one text brace then a hole; a }}} closing: the hole closes on }} and one } is text),
                // alone and before a cut; a single-$ raw literal cut in a hole and holding a quote in one; a verbatim ""
                // inside a hole (LiteralEnd reads it as an escaped quote, the end C# gives too).
                ("var a = $\"} {F(\";\")}\";", "$\"} {F(\"", true),
                ("var a = $\"a}b\";", null, true),
                ("var a = $$\"\"\"{{{x}}}\"\"\";", null, false),
                ("var a = $$\"\"\"{{{F(\"\"\";", "$$\"\"\"{{{F(\"\"\"", false),
                ("var a = $$\"\"\"{{x}}} {{F(\"\"\";", "$$\"\"\"{{x}}} {{F(\"\"\"", false),
                ("var a = $\"\"\"{F(\"\"\";", "$\"\"\"{F(\"\"\"", false),
                ("var a = $\"\"\"{F(\")\")}\"\"\";", null, false),
                ("var a = $@\"{F(\"\")}\";", null, false),
                // P10-74: $$ runs of 2n or more braces (not valid C#): an opening run of 2n opens one hole (alone and
                // before a cut), a closing run of 2n closes the hole on its first n and leaves n as text (before a cut);
                // a single-$ raw {{ is text (alone it cuts nothing; an even run, a space, then a single { opens a cut hole).
                ("var a = $$\"\"\"{{{{x}}}}\"\"\";", null, true),
                ("var a = $$\"\"\"{{{{F(\"\"\";", "$$\"\"\"{{{{F(\"\"\"", true),
                ("var a = $$\"\"\"{{x}}}} {{F(\"\"\";", "$$\"\"\"{{x}}}} {{F(\"\"\"", true),
                ("var a = $\"\"\"{{x\"\"\";", null, true),
                ("var a = $\"\"\"{{ {F(\"\"\";", "$\"\"\"{{ {F(\"\"\"", true),
                // P10-76: $$ runs beyond 2n (not valid C#): an opening run of 5 (more than 2n = 4) opens one hole like any
                // run of n or more (alone and before a cut), and a closing run of 2n + 1 = 5 closes the hole on its first n
                // and leaves 3 as text (alone and before a cut).
                ("var a = $$\"\"\"{{{{{x}}}}}\"\"\";", null, true),
                ("var a = $$\"\"\"{{{{{F(\"\"\";", "$$\"\"\"{{{{{F(\"\"\"", true),
                ("var a = $$\"\"\"{{x}}}}}\"\"\";", null, true),
                ("var a = $$\"\"\"{{x}}}}} {{F(\"\"\";", "$$\"\"\"{{x}}}}} {{F(\"\"\"", true),
            };
            // P10-76: the pins whose braces C# itself rejects are labelled (NonCSharp: a lone } outside a hole, a single-$
            // raw {{, the $$ runs of 2n and beyond): they pin this reader's stated reading, not a C# result. The label is
            // pinned by count (11) and each labelled pin is listed when the count moves.
            var nonCSharpPins = holePins.Where(pin => pin.NonCSharp).Select(pin => pin.Code).ToList();
            var nonCSharpOk = nonCSharpPins.Count == 11 && nonCSharpPins.Count(code => code.Contains("$$\"\"\"", StringComparison.Ordinal)) == 7
                && nonCSharpPins.Count(code => code.StartsWith("var a = $\"\"\"{{", StringComparison.Ordinal)) == 2;
            // P10-78: the NonCSharp label is about the brace rules only (a brace run C# rejects); it does not mark every
            // pin C# rejects. Stated: the raw pins cut in a hole by their own closing quote run are unterminated (the hole
            // never closes, not valid C#) yet labelled false, since their braces follow the C# rules; they are listed and
            // pinned here (3: a {{{ run, a }}} run before a later hole, a single-$ raw hole).
            var unterminatedFalse = holePins.Where(pin => !pin.NonCSharp && pin.Cut is { } cutText && cutText.EndsWith("\"\"\"", StringComparison.Ordinal))
                .Select(pin => pin.Code).ToList();
            var unterminatedOk = unterminatedFalse.SequenceEqual(new[]
            {
                "var a = $$\"\"\"{{{F(\"\"\";", "var a = $$\"\"\"{{x}}} {{F(\"\"\";", "var a = $\"\"\"{F(\"\"\";",
            });
            selfTest.Add((unterminatedOk ? "ok" : "FAIL") + " P10-78 the NonCSharp label covers the brace rules only;"
                + " unterminated raw pins cut in a hole and labelled false: "
                + unterminatedFalse.Count.ToString(CultureInfo.InvariantCulture) + " (expected 3: "
                + string.Join(" ; ", unterminatedFalse) + ")");
            var holeWrong = holePins.Where(pin => HoleCut(pin.Code) != pin.Cut)
                .Select(pin => pin.Code + " => " + (HoleCut(pin.Code) ?? "none") + " (expected " + (pin.Cut ?? "none") + ")").ToList();
            // P10-70: every planted declarator snippet HoleCut fails is reported by name (its cut literal), and they are
            // exactly the quoted-hole snippets (P10-68's two and the escaped }} pair above).
            var holeNamed = declaratorPlanted.Select(form => (Snippet: form.Snippet, HoleCut: UsingDeclaration(form.Snippet, "isolated" + "Roots").HoleCut))
                .Where(item => item.HoleCut is not null).Select(item => item.Snippet + " => HoleCut " + item.HoleCut).ToList();
            var holeNamedOk = holeNamed.Count == 4 && holeNamed.Count(entry => entry.EndsWith(" => HoleCut $\"{F(\"", StringComparison.Ordinal)) == 2
                && holeNamed.Count(entry => entry.EndsWith(" => HoleCut $\"}} {F(\"", StringComparison.Ordinal)) == 2 && ownDeclaration.HoleCut is null;
            var holeOk = holeWrong.Count == 0 && holeNamedOk && nonCSharpOk;
            selfTest.Add((holeOk ? "ok" : "FAIL") + " P10-70 HoleCut reads interpolated braces by the C# rules ("
                + holePins.Length.ToString(CultureInfo.InvariantCulture)
                + " planted literals: an escaped {{ alone, an escaped }} before a cut hole, a $$ raw {{x}} hole and single"
                + " { text, a raw hole holding a quote, a char brace in a hole, a verbatim cut hole, a {{{ run"
                + "; P10-72: a lone } outside a hole before a cut and alone, $$ runs longer than n opening and closing"
                + " (alone and before a cut), a single-$ raw cut hole and quote in a hole, a verbatim \"\" in a hole;"
                + " P10-74: $$ runs of 2n opening and closing, a single-$ raw {{ as text; P10-76: $$ opening and closing"
                + " runs of 5 (alone and before a cut); labelled not C#: "
                + nonCSharpPins.Count.ToString(CultureInfo.InvariantCulture) + " pins, expected 11 ("
                + string.Join(" ; ", nonCSharpPins) + "); wrong: " + string.Join(" ; ", holeWrong)
                + "); a HoleCut fail-closed is reported by name on "
                + holeNamed.Count.ToString(CultureInfo.InvariantCulture) + " planted snippets (expected 4): "
                + string.Join(" ; ", holeNamed) + "; this file: " + (ownDeclaration.HoleCut ?? "none") + ")");
            // P10-70: the literal guard covers the bare Start( pattern where the counter reads it (a source with a using
            // static of Process: a literal holding Start( is caught and counted), not elsewhere (no using static: neither
            // caught nor counted, as in this file, whose literal pieces hold Start( but whose code does not import Process
            // statically); a real bare call is counted and caught by no literal. The guard runs on every real file the
            // P10-64 count reads (all must hold none). The comment figure for a message literal moving this file's count is
            // replaced by this check: a copy of this file with a planted message literal (a using static of Process) has
            // that literal caught once and its count moves above 1 (printed; the copy then imports Process statically, so
            // the guard also catches this file's literal pieces holding Start(, printed as a total).
            var bareLiteral = "using static System.Diagnostics." + "Process;\nvar m = \"" + "Start(x)\";";
            var bareNoStatic = "var m = \"" + "Start(x)\";";
            var bareCall = "using static System.Diagnostics." + "Process;\nvar p = " + "Start(x);";
            var bareOk = StartPatternLiterals(bareLiteral).Count == 1 && ProcessStarts(bareLiteral) == 1 && StartPatternLiterals(bareNoStatic).Count == 0 && ProcessStarts(bareNoStatic) == 0
                && StartPatternLiterals(bareCall).Count == 0 && ProcessStarts(bareCall) == 1 && !UsingStaticProcess.IsMatch(ownCode);
            var realLiterals = realStarts.Where(file => file.Literals.Count > 0).Select(file => file.Path + ": " + string.Join(" ; ", file.Literals)).ToList();
            var plantedCopy = ownSource + "\nstatic class P10_70PlantedMessage { const string M = \"using static System.Diagnostics." + "Process; in a message\"; }\n";
            var copyStarts = ProcessStarts(plantedCopy);
            var copyLiterals = StartPatternLiterals(plantedCopy);
            var copyMessage = copyLiterals.Count(text => text.StartsWith("\"using static System.Diagnostics." + "Process; in a message", StringComparison.Ordinal));
            var guardScopeOk = bareOk && realLiterals.Count == 0 && realStarts.Count > realFilesFloor && copyStarts > 1 && copyMessage == 1 && ProcessStarts(ownSource) == 1;
            selfTest.Add((guardScopeOk ? "ok" : "FAIL") + " P10-70 the literal guard covers a bare Start( literal where the counter reads it (with a using static of Process: caught "
                + StartPatternLiterals(bareLiteral).Count.ToString(CultureInfo.InvariantCulture) + ", counted " + ProcessStarts(bareLiteral).ToString(CultureInfo.InvariantCulture)
                + "; without: caught " + StartPatternLiterals(bareNoStatic).Count.ToString(CultureInfo.InvariantCulture) + ", counted " + ProcessStarts(bareNoStatic).ToString(CultureInfo.InvariantCulture)
                + "; a real bare call: caught " + StartPatternLiterals(bareCall).Count.ToString(CultureInfo.InvariantCulture) + ", counted " + ProcessStarts(bareCall).ToString(CultureInfo.InvariantCulture)
                + "; this file imports Process statically: " + UsingStaticProcess.IsMatch(ownCode) + "), runs on all " + realStarts.Count.ToString(CultureInfo.InvariantCulture)
                + " files the P10-64 count reads (literals holding a start pattern: " + realLiterals.Count.ToString(CultureInfo.InvariantCulture) + (realLiterals.Count == 0 ? "" : ": " + string.Join(" | ", realLiterals))
                + "), and a copy of this file with a planted message literal is caught (the message " + copyMessage.ToString(CultureInfo.InvariantCulture)
                + " time, and with the copy importing Process statically every literal piece holding Start(: " + copyLiterals.Count.ToString(CultureInfo.InvariantCulture) + " literals in all) with its count moved from "
                + ProcessStarts(ownSource).ToString(CultureInfo.InvariantCulture) + " to " + copyStarts.ToString(CultureInfo.InvariantCulture) + ")");
            // P10-72: the real-file floor (more than 100 files) is one shared constant read by realStartsOk and guardScopeOk
            // (structural: this file's code compares realStarts.Count with the constant twice and with a bare figure never).
            // The copy self-test pins how many of this file's own literal pieces holding a bare Start( it catches: each
            // literal of this file's code (by LiteralEnd) BareStart matches, counted here, is caught (the copy's caught
            // literals are exactly those plus the planted message) and their number is pinned (it moves when a literal
            // piece holding Start( is added to or removed from this file).
            // P10-74: no longer a pinned figure (43 at P10-72, bumped by hand): the count is derived from the copy's caught
            // literals (StartPatternLiterals) less the planted message, and the scan below (BareStartPieces) must match it.
            var ownBareStartPieces = copyLiterals.Count - copyMessage;
            var floorShared = System.Text.RegularExpressions.Regex.Matches(ownCode, System.Text.RegularExpressions.Regex.Escape("realStarts.Count > " + "realFilesFloor")).Count;
            var floorFigures = System.Text.RegularExpressions.Regex.Matches(ownCode, @"realStarts\.Count\s*>\s*[0-9]").Count;
            var floorOk = floorShared == 2 && floorFigures == 0;
            selfTest.Add((floorOk ? "ok" : "FAIL") + " P10-72 the real-file floor is one shared constant for realStartsOk"
                + " and guardScopeOk (compared with the constant: "
                + floorShared.ToString(CultureInfo.InvariantCulture) + " times, expected 2; with a bare figure: "
                + floorFigures.ToString(CultureInfo.InvariantCulture) + " times, expected 0)");
            var ownBarePieces = BareStartPieces(ownCode).Count;
            var piecesOk = ownBarePieces > 0 && ownBarePieces == ownBareStartPieces && copyMessage == 1 && copyLiterals.Count == copyMessage + ownBarePieces;
            selfTest.Add((piecesOk ? "ok" : "FAIL") + " P10-72 the guard copy catches every literal piece of this file"
                + " holding a bare Start call (pieces counted by LiteralEnd: "
                + ownBarePieces.ToString(CultureInfo.InvariantCulture) + ", derived "
                + ownBareStartPieces.ToString(CultureInfo.InvariantCulture) + "; the copy caught "
                + copyLiterals.Count.ToString(CultureInfo.InvariantCulture) + " literals, expected the pieces plus the planted"
                + " message " + copyMessage.ToString(CultureInfo.InvariantCulture) + ")");
            // P10-74: the own-piece count is derived, not pinned: the guard copy's caught literals less the planted
            // message (StartPatternLiterals) must equal the pieces BareStartPieces scans in this file's code (the
            // cross-check), and a copy with one more literal piece holding a bare Start call moves both by one (planted).
            // The piece scan starts each piece at its bare opening quote and hands the $ or @ prefix to LiteralEnd, which
            // reads it by looking back from that quote: a verbatim literal whose \ is plain text, read as regular, would
            // swallow a later Start call (planted with and without its @), and a piece's text starts at the quote.
            var derivedPieces = ownBareStartPieces;
            var scannedPieces = ownBarePieces;
            var extraCopy = plantedCopy + "static class P10_74ExtraPiece { const string M = \"" + "Start(x)\"; }\n";
            var extraDerived = StartPatternLiterals(extraCopy).Count - copyMessage;
            var extraScanned = BareStartPieces(DocUpdateLinkTests.CodeOf(extraCopy)).Count;
            var derivedOk = scannedPieces > 0 && derivedPieces == scannedPieces && extraDerived == derivedPieces + 1 && extraScanned == scannedPieces + 1;
            var prefixed = BareStartPieces("var m = @\"a\\\"; var n = Start(x) + \"b\";");
            var unprefixed = BareStartPieces("var m = \"a\\\"; var n = Start(x) + \"b\";");
            var verbatimPiece = BareStartPieces("var m = @\"Start(x)\";");
            var rawPiece = BareStartPieces("var m = $$\"\"\"Start(x)\"\"\";");
            // P10-76: the prefix self-test also covers interpolated verbatim pieces ($@ and @$: a \\ is plain text there too,
            // so a later Start call is code; a piece holding Start( starts at its quote) and a char literal holding a quote
            // next to a piece (read as a char, it neither swallows a later Start call as a piece nor hides the next piece).
            var interpolatedVerbatim = new[] { "var m = $@\"a\\\"; var n = Start(x) + \"b\";", "var m = @$\"a\\\"; var n = Start(x) + \"b\";" }
                .Select(code => BareStartPieces(code).Count).ToList();
            var interpolatedVerbatimPieces = new[] { "var m = $@\"Start(x)\";", "var m = @$\"Start(x)\";" }.Select(code => string.Join(" ; ", BareStartPieces(code))).ToList();
            var charBeforeCall = BareStartPieces("var c = '\"'; var n = Start(x) + \"b\";");
            var charBeforePiece = BareStartPieces("F('\"', \"Start(x)\");");
            var prefixOk = prefixed.Count == 0 && unprefixed.Count == 1 && verbatimPiece.SequenceEqual(new[] { "\"Start(x)\"" })
                && rawPiece.SequenceEqual(new[] { "\"\"\"Start(x)\"\"\"" })
                && interpolatedVerbatim.All(count => count == 0) && interpolatedVerbatimPieces.All(piece => piece == "\"Start(x)\"")
                && charBeforeCall.Count == 0 && charBeforePiece.SequenceEqual(new[] { "\"Start(x)\"" });
            // P10-76: the derived own-piece count has a floor (both sides of the cross-check read one walker, so a walker
            // that lost pieces would move both alike): at least ownPiecesFloor pieces (50 at P10-74).
            const int ownPiecesFloor = 50;
            var piecesFloorOk = derivedPieces >= ownPiecesFloor && scannedPieces >= ownPiecesFloor;
            // P10-76: StartPatternLiterals and BareStartPieces share one literal walker (LiteralSpans), structurally (each
            // body reads LiteralSpans and calls LiteralEnd nowhere) and by result (this file's BareStart-matching spans are
            // exactly BareStartPieces' pieces; the guard copy's spans holding a start pattern or a bare Start( are exactly
            // its caught literals).
            // P10-78: the body is found by MethodBody (braces matched outside literals), not by a four-space close brace.
            string Body(string signature) => MethodBody(ownCode, signature);
            var walkerBodies = new[] { Body("internal static List<string> " + "StartPatternLiterals(string source)"), Body("internal static List<string> " + "BareStartPieces(string code)") };
            var walkerShared = walkerBodies.All(body => body.Contains("LiteralSpans" + "(code)", StringComparison.Ordinal) && !body.Contains("LiteralEnd" + "(", StringComparison.Ordinal));
            var ownSpans = LiteralSpans(ownCode);
            var spanPieces = ownSpans.Select(span => ownCode[span.Start..span.End]).Where(text => BareStart.IsMatch(text)).ToList();
            var copyCode = DocUpdateLinkTests.CodeOf(plantedCopy);
            var copySpanTexts = LiteralSpans(copyCode).Select(span => copyCode[span.Start..span.End])
                .Where(text => StartPatterns.Any(pattern => pattern.IsMatch(text)) || BareStart.IsMatch(text)).Select(text => text.Length > 80 ? text[..80] + "..." : text).ToList();
            var walkerOk = walkerShared && ownSpans.Count > 0 && spanPieces.SequenceEqual(BareStartPieces(ownCode)) && copySpanTexts.SequenceEqual(copyLiterals);
            selfTest.Add((piecesFloorOk && walkerOk ? "ok" : "FAIL") + " P10-76 the own-piece count has a floor (derived "
                + derivedPieces.ToString(CultureInfo.InvariantCulture) + ", scanned "
                + scannedPieces.ToString(CultureInfo.InvariantCulture) + ", at least "
                + ownPiecesFloor.ToString(CultureInfo.InvariantCulture) + "; P10-78: derived count now "
                + derivedPieces.ToString(CultureInfo.InvariantCulture) + " (scanned "
                + scannedPieces.ToString(CultureInfo.InvariantCulture) + "), fails when either count is below the floor)"
                + " and StartPatternLiterals and BareStartPieces share one literal walker (both bodies read LiteralSpans,"
                + " none calls LiteralEnd: " + walkerShared + "; this file's spans: "
                + ownSpans.Count.ToString(CultureInfo.InvariantCulture) + ", those holding a bare Start call: "
                + spanPieces.Count.ToString(CultureInfo.InvariantCulture) + ", pieces scanned: "
                + scannedPieces.ToString(CultureInfo.InvariantCulture) + "; the guard copy's spans holding a pattern: "
                + copySpanTexts.Count.ToString(CultureInfo.InvariantCulture) + ", caught literals: "
                + copyLiterals.Count.ToString(CultureInfo.InvariantCulture) + ")");
            // P10-78: the floor line prints the current derived count beside the floor, so a failure names the figure.
            // P10-80: that text is part of the P10-76 line above (one floor gate: piecesFloorOk opens one self-test line).
            // P10-78: a walker-independent second count. The shared walker feeds both the derived and the scanned count, so a
            // walker bug moves both alike; the BareStart regex over this file's whole code (CodeOf output, comments removed,
            // no literal walker) counts every bare Start call, and this file spells each one inside a literal (it does not
            // import Process statically), so the regex count must equal the matches inside the walker's pieces. Planted: a
            // walker given a naive next-quote end (a bug LiteralEnd fixes) on a sample whose first literal holds an escaped
            // quote loses the later piece while the regex still counts it; the real walker keeps it.
            var regexBare = BareStart.Matches(ownCode).Count;
            var piecesBare = BareStartPieces(ownCode).Sum(piece => BareStart.Matches(piece).Count);
            static int NaiveEnd(string text, int start)
            {
                var close = text.IndexOf(text[start], start + 1);
                return close < 0 ? text.Length : close + 1;
            }
            int SpanMatches(string text, Func<string, int, int>? end) =>
                LiteralSpans(text, end).Sum(span => BareStart.Matches(text[span.Start..span.End]).Count);
            var walkerSample = "var m = \"a\\\"b\"; var n = \"" + "Start(x)\";";
            var sampleRegex = BareStart.Matches(walkerSample).Count;
            var sampleReal = SpanMatches(walkerSample, null);
            var sampleNaive = SpanMatches(walkerSample, NaiveEnd);
            var ownNaive = SpanMatches(ownCode, NaiveEnd);
            var independentOk = regexBare > 0 && regexBare == piecesBare && sampleRegex == 1 && sampleReal == 1 && sampleNaive == 0;
            selfTest.Add((independentOk ? "ok" : "FAIL")
                + " P10-78 a walker-independent count: bare Start calls by regex over this file's code "
                + regexBare.ToString(CultureInfo.InvariantCulture) + ", inside the shared walker's pieces "
                + piecesBare.ToString(CultureInfo.InvariantCulture) + " (expected equal; derived and scanned pieces "
                + derivedPieces.ToString(CultureInfo.InvariantCulture) + "/"
                + scannedPieces.ToString(CultureInfo.InvariantCulture)
                + "); planted naive-end walker on an escaped-quote sample: regex "
                + sampleRegex.ToString(CultureInfo.InvariantCulture) + ", real walker "
                + sampleReal.ToString(CultureInfo.InvariantCulture) + ", naive walker "
                + sampleNaive.ToString(CultureInfo.InvariantCulture) + " (expected 1, 1, 0); naive walker on this file: "
                + ownNaive.ToString(CultureInfo.InvariantCulture) + " (pinned to differ from the regex count, P10-80)");
            // P10-78: MethodBody does not depend on indentation: planted reformatted bodies (tab indented with a } literal
            // and a '{' char inside, eight-space indented with a nested block, and an expression body) are found whole,
            // where the earlier four-space close-brace locator finds none of the tab body's end.
            var tabSample = "class C\n{\n\tinternal static List<string> Walk(string code)\n\t{\n\t\tvar t = \"}\" + '{';\n\t\treturn [t];\n\t}\n\tint After() => 0;\n}\n";
            var tabExpected = "internal static List<string> Walk(string code)\n\t{\n\t\tvar t = \"}\" + '{';\n\t\treturn [t];\n\t}";
            var deepSample = "        void Deep()\n        {\n            if (a)\n            {\n            }\n        }\n        void Next() { }\n";
            var deepExpected = "void Deep()\n        {\n            if (a)\n            {\n            }\n        }";
            var bodyPins = new[]
            {
                (Got: MethodBody(tabSample, "internal static List<string> " + "Walk(string code)"), Expected: tabExpected),
                (Got: MethodBody(deepSample, "void " + "Deep()"), Expected: deepExpected),
                (Got: MethodBody(tabSample, "int " + "After()"), Expected: "int After() => 0;"),
            };
            var bodyWrong = bodyPins.Where(pin => pin.Got != pin.Expected).Select(pin => pin.Expected.Replace("\n", "\\n", StringComparison.Ordinal)
                + " => " + pin.Got.Replace("\n", "\\n", StringComparison.Ordinal)).ToList();
            var bodyOk = bodyWrong.Count == 0 && tabSample.IndexOf("\n    }", StringComparison.Ordinal) < 0;
            selfTest.Add((bodyOk ? "ok" : "FAIL") + " P10-78 MethodBody finds a method end without the four-space indent ("
                + bodyPins.Length.ToString(CultureInfo.InvariantCulture)
                + " reformatted bodies: tab with a brace literal and char, eight-space with a nested block, expression-bodied;"
                + " wrong: " + string.Join(" ; ", bodyWrong) + ")");
            // P10-78: HoleCut and StatementStarts walk literals through LiteralSpans (each body reads LiteralSpans and calls
            // LiteralEnd nowhere). Stated own walkers: BodyFollows walks from a paren mid-code (a local walk; its parity
            // with BodyFollowsBySpans is checked at every bare Start paren outside a literal of the start-form snippets),
            // LaterDeclarator walks one statement from a start StatementStarts found outside literals, StatementStartScan
            // is kept as the independent reference StatementStarts is compared with (P10-68 self-test), and
            // InterpolatedCut skips char literals inside one literal's hole.
            var spansBodies = new[] { MethodBody(ownCode, "internal static string? " + "HoleCut(string code)"), MethodBody(ownCode, "internal static int[] " + "StatementStarts(string code)") };
            var spansShared = spansBodies.All(body => body.Contains("LiteralSpans" + "(code)", StringComparison.Ordinal) && !body.Contains("LiteralEnd" + "(", StringComparison.Ordinal));
            var parityOpens = 0;
            var parityWrong = new List<string>();
            foreach (var form in startForms)
            {
                var formCode = DocUpdateLinkTests.CodeOf(form.Snippet);
                var formSpans = LiteralSpans(formCode);
                foreach (System.Text.RegularExpressions.Match found in BareStart.Matches(formCode))
                {
                    if (formSpans.Any(span => span.Start <= found.Index && found.Index < span.End)) continue;
                    var parenAt = formCode.IndexOf('(', found.Index);
                    parityOpens++;
                    if (BodyFollows(formCode, parenAt) != BodyFollowsBySpans(formCode, formSpans, parenAt)) parityWrong.Add(form.Snippet + " @" + found.Index.ToString(CultureInfo.InvariantCulture));
                }
            }
            var loopsOk = spansShared && parityOpens > 0 && parityWrong.Count == 0;
            selfTest.Add((loopsOk ? "ok" : "FAIL") + " P10-78 the remaining literal loops: HoleCut and StatementStarts read"
                + " LiteralSpans (" + spansShared
                + "); BodyFollows keeps its own walker, equal to BodyFollowsBySpans at "
                + parityOpens.ToString(CultureInfo.InvariantCulture)
                + " bare Start parens of the start-form snippets (differ: " + string.Join(" ; ", parityWrong) + ")");
            // P10-80: the naive-end walker on this file is pinned to differ from the regex count (P10-78 printed it unpinned),
            // so the walker-independent count tells the naive walker from the real one on the real file too, not only on the
            // planted sample.
            var naiveOwnDiffers = ownNaive != regexBare;
            // P10-80: LiteralSpans builds its end delegate (literalEnd ?? LiteralEnd) once per call, before its loop, not once
            // per literal (structural, on its body as MethodBody finds it).
            var spansWalker = MethodBody(ownCode, "internal static List<(int Start, int End)> "
                + "LiteralSpans(string code, Func<string, int, int>? literalEnd = null)");
            var delegateText = "literalEnd ?? " + "LiteralEnd";
            // P10-82: the pin reads the body it is given, so the planted copies below run through the same check.
            int DelegateBuilt(string body) => System.Text.RegularExpressions.Regex.Matches(body,
                System.Text.RegularExpressions.Regex.Escape(delegateText)).Count;
            // P10-84: the loop is the body's first loop of any form (for, foreach, while, do), a keyword at a word start;
            // no loop at all fails closed.
            // P10-86: read on the body's code (CodeOf: comments removed) outside the literals LiteralSpans walks, so a loop
            // keyword or the delegate text in a comment or a string literal is not a loop start or a build (planted below).
            var loopStart = new System.Text.RegularExpressions.Regex(@"\b(?:for|foreach|while)\s*\(|\bdo\s*\{");
            bool Hoisted(string body)
            {
                var code = DocUpdateLinkTests.CodeOf(body);
                var spans = LiteralSpans(code);
                bool Outside(int index) => !spans.Any(span => span.Start <= index && index < span.End);
                var built = System.Text.RegularExpressions.Regex.Matches(code,
                        System.Text.RegularExpressions.Regex.Escape(delegateText))
                    .Where(found => Outside(found.Index)).ToList();
                var loop = loopStart.Matches(code).FirstOrDefault(found => Outside(found.Index));
                return built.Count == 1 && loop is not null && built[0].Index < loop.Index;
            }
            var delegateBuilt = DelegateBuilt(spansWalker);
            var hoistedOk = Hoisted(spansWalker);
            // P10-80: the optional literalEnd is a self-test hook only: the LiteralSpans calls of this file's code that pass a
            // second argument (a call outside a literal, the declaration skipped, a comma at the top level of its argument
            // list) are none outside the P10-78 self-test (SpanMatches) and one inside it. Planted: of a one-argument call, a
            // two-argument call and a call whose only argument holds a comma, the counter finds the second alone.
            static List<int> SecondArgumentCalls(string code)
            {
                var spans = LiteralSpans(code);
                bool InLiteral(int index) => spans.Any(span => span.Start <= index && index < span.End);
                var calls = new List<int>();
                var name = "LiteralSpans" + "(";
                for (var at = code.IndexOf(name, StringComparison.Ordinal); at >= 0;
                    at = code.IndexOf(name, at + 1, StringComparison.Ordinal))
                {
                    if (InLiteral(at) || (at > 0 && (char.IsLetterOrDigit(code[at - 1]) || code[at - 1] == '_'))) continue;
                    if (string.CompareOrdinal(code, at + name.Length, "string ", 0, 7) == 0) continue;
                    var depth = 0;
                    for (var i = at + name.Length - 1; i < code.Length; i++)
                    {
                        if (InLiteral(i)) continue;
                        var c = code[i];
                        if (c == '(' || c == '[' || c == '{') depth++;
                        else if ((c == ')' || c == ']' || c == '}') && --depth == 0) break;
                        else if (c == ',' && depth == 1)
                        {
                            calls.Add(at);
                            break;
                        }
                    }
                }
                return calls;
            }
            var spanMatchesSignature = "int " + "SpanMatches(string text, Func<string, int, int>? end)";
            var spanMatchesAt = ownCode.IndexOf(spanMatchesSignature, StringComparison.Ordinal);
            var spanMatchesEnd = spanMatchesAt < 0 ? -1 : spanMatchesAt + MethodBody(ownCode, spanMatchesSignature).Length;
            var secondCalls = SecondArgumentCalls(ownCode);
            var secondInside = secondCalls.Count(at => spanMatchesAt <= at && at < spanMatchesEnd);
            var secondOutside = secondCalls.Count - secondInside;
            var plantedSecond = SecondArgumentCalls(
                "var a = LiteralSpans(code); var b = LiteralSpans(code, (t, s) => s + 1); var c = LiteralSpans(F(x, y));");
            var secondOk = spanMatchesAt >= 0 && secondOutside == 0 && secondInside == 1 && plantedSecond.Count == 1;
            // P10-80: one floor gate: piecesFloorOk opens one self-test line (the P10-78 floor text is part of the P10-76 line).
            // P10-82: the count reads the code it is given, so the planted second gate below runs through the same count.
            static int FloorGates(string code) => System.Text.RegularExpressions.Regex.Matches(code,
                System.Text.RegularExpressions.Regex.Escape("selfTest.Add((" + "piecesFloorOk")).Count;
            // P10-84: the one-gate condition is a function over code, so the real file and the planted copy below run through
            // the same condition (the plant fails it), not a separate count on the plant.
            // P10-86: the count it printed (P10-80's floorGates) is folded into its output: one call per code gives the
            // condition and the count, so the printed count is the one the condition read.
            static (bool One, int Count) OneFloorGate(string code)
            {
                var count = FloorGates(code);
                return (count == 1, count);
            }
            var (oneFloorGate, floorGates) = OneFloorGate(ownCode);
            // P10-80: stated MethodBody result: a ; at depth 0 before any { ends the text there, so an abstract (or interface,
            // extern, partial) signature yields the signature and its ; with an empty body, never the next method's body (a
            // caller looking for a call in that body then fails closed); a signature not found yields "". Planted.
            var abstractSample = "abstract class A\n{\n    public abstract int F();\n    public int G() { return 1; }\n}\n";
            var abstractBody = MethodBody(abstractSample, "public abstract int " + "F()");
            var absentBody = MethodBody(abstractSample, "int " + "H()");
            var abstractOk = abstractBody == "public abstract int F();" && absentBody.Length == 0;
            // P10-82: planted copies for the two P10-80 pins. A LiteralSpans body that builds the end delegate inside its
            // loop (the hoisted line removed, each literal's end read through (literalEnd ?? LiteralEnd)) fails the hoisted
            // pin, and so does a body building it both before and inside its loop; a copy of this file's code with a second
            // selfTest.Add((piecesFloorOk line counts two floor gates and fails the one-gate pin. Each copy is derived from
            // the real text, so a copy that no longer differs from it (the real text reworded) fails too.
            var hoistedLine = "Func<string, int, int> endOf = " + delegateText + ";";
            var loopEnd = "endOf" + "(code, at)";
            var loopBuilt = "(" + delegateText + ")(code, at)";
            var plantedInLoop = spansWalker.Replace(hoistedLine, "", StringComparison.Ordinal)
                .Replace(loopEnd, loopBuilt, StringComparison.Ordinal);
            var plantedTwice = spansWalker.Replace(loopEnd, loopBuilt, StringComparison.Ordinal);
            var gateText = "selfTest.Add((" + "piecesFloorOk";
            var gateAt = ownCode.IndexOf(gateText, StringComparison.Ordinal);
            var plantedGates = gateAt < 0 ? ownCode
                : ownCode.Insert(gateAt, gateText + " ? \"ok\" : \"FAIL\") + \" planted second floor gate\");\n            ");
            var plantsDerived = spansWalker.Contains(hoistedLine, StringComparison.Ordinal)
                && spansWalker.Contains(loopEnd, StringComparison.Ordinal)
                && plantedInLoop.Contains(loopBuilt, StringComparison.Ordinal)
                && !plantedInLoop.Contains(hoistedLine, StringComparison.Ordinal)
                && plantedTwice.Contains(hoistedLine, StringComparison.Ordinal)
                && plantedTwice.Contains(loopBuilt, StringComparison.Ordinal) && gateAt >= 0 && plantedGates != ownCode;
            var plantedInLoopHoisted = Hoisted(plantedInLoop);
            var plantedTwiceHoisted = Hoisted(plantedTwice);
            var (plantedOneGate, plantedGateCount) = OneFloorGate(plantedGates);
            var p1082Ok = plantsDerived && !plantedInLoopHoisted && !plantedTwiceHoisted && !plantedOneGate;
            selfTest.Add((p1082Ok ? "ok" : "FAIL") + " P10-82 planted copies for the P10-80 pins (derived from the real text: "
                + plantsDerived
                + "): a LiteralSpans body building the end delegate inside its loop passes the hoisted pin: "
                + plantedInLoopHoisted
                + " (expected False), built before and inside its loop: " + plantedTwiceHoisted
                + " (expected False); a second floor gate line: "
                + plantedGateCount.ToString(CultureInfo.InvariantCulture)
                + " floor gates, passes the one-gate condition the real file uses: " + plantedOneGate + " (expected False)");
            // P10-84: the hoisted pin reads the first loop of the body whatever its form (for, foreach, while, do), not only
            // for (. Planted from the real body with its for header swapped: a while loop building the delegate inside
            // fails, and so does a foreach loop; the same while loop with the delegate built before it passes (recognised,
            // not failed closed); a while loop building it inside and a later for ( loop fails (the first loop counts).
            // P10-86: the plants are C# by shape (no compiler runs here; they are text read by Hoisted only): the foreach
            // plant declares a local named _ (its iteration variable, not a discard) and steps its own at local, so its
            // at = end - 1 assigns no iteration variable (pinned below); the while and do plants declare at before the loop.
            // P10-88: the while and do plants are non-terminating text: their bodies (the for header's at++ is gone with
            // it) never advance at past a non-quote character, so they would not end if run; Hoisted only reads them.
            var forHeader = "for (var at = 0; " + "at < code.Length; at++)";
            var whileHeader = "var at = 0;\n        while (at < code.Length)";
            var foreachHeader = "var at = -1;\n        foreach (var _ in "
                + "code)\n        {\n            if (++at >= code.Length) break;";
            var laterFor = "for (var i = 0; i < 0; i++) { }\n        return spans;";
            var whileInLoop = plantedInLoop.Replace(forHeader, whileHeader, StringComparison.Ordinal);
            // P10-86: the header's { is matched across \r?\n (a Windows checkout reads the file with CRLF line ends).
            var foreachInLoop = System.Text.RegularExpressions.Regex.Replace(plantedInLoop,
                System.Text.RegularExpressions.Regex.Escape(forHeader) + @"\r?\n[ \t]*\{", foreachHeader);
            var whileHoisted = spansWalker.Replace(forHeader, whileHeader, StringComparison.Ordinal);
            var whileThenFor = whileInLoop.Replace("return spans;", laterFor, StringComparison.Ordinal);
            var loopPlantsDerived = spansWalker.Contains(forHeader, StringComparison.Ordinal)
                && spansWalker.Contains("return spans;", StringComparison.Ordinal)
                && !whileInLoop.Contains("for (", StringComparison.Ordinal)
                && whileInLoop.Contains(loopBuilt, StringComparison.Ordinal)
                && foreachInLoop.Contains(foreachHeader, StringComparison.Ordinal)
                && foreachInLoop.Contains(loopBuilt, StringComparison.Ordinal)
                && whileHoisted.Contains(hoistedLine, StringComparison.Ordinal)
                && !whileHoisted.Contains("for (", StringComparison.Ordinal)
                && whileThenFor.Contains(laterFor, StringComparison.Ordinal);
            var whileInLoopHoisted = Hoisted(whileInLoop);
            var foreachInLoopHoisted = Hoisted(foreachInLoop);
            var whileHoistedOk = Hoisted(whileHoisted);
            var whileThenForHoisted = Hoisted(whileThenFor);
            var p1084Ok = loopPlantsDerived && oneFloorGate && !plantedOneGate && !whileInLoopHoisted && !foreachInLoopHoisted
                && whileHoistedOk && !whileThenForHoisted;
            selfTest.Add((p1084Ok ? "ok" : "FAIL") + " P10-84 one floor-gate condition for the real file (" + oneFloorGate
                + ", expected True) and the planted second gate ("
                + plantedOneGate + ", expected False); the hoisted pin on non-for loop forms (derived from the real text: "
                + loopPlantsDerived
                + "): a while loop building the delegate inside: " + whileInLoopHoisted
                + " (expected False), a foreach loop building it inside: " + foreachInLoopHoisted
                + " (expected False), a while loop with it built before: " + whileHoistedOk
                + " (expected True), a while loop building it inside then a later for loop: "
                + whileThenForHoisted + " (expected False)");
            // P10-86: the do form, planted from the real body: a do { } while (...); loop building the delegate inside fails
            // the hoisted pin and the same loop with it built before passes. A loop keyword in a comment or a string literal
            // before the real loop (and before the hoisted line) does not move the loop start: those plants pass, while a
            // real for ( statement planted at the same place fails. The foreach plant assigns no iteration variable.
            var doHeader = "var at = 0;\n        do";
            var doTail = "while (at < code.Length);\n        return spans;";
            var doInLoop = plantedInLoop.Replace(forHeader, doHeader, StringComparison.Ordinal)
                .Replace("return spans;", doTail, StringComparison.Ordinal);
            var doHoisted = spansWalker.Replace(forHeader, doHeader, StringComparison.Ordinal)
                .Replace("return spans;", doTail, StringComparison.Ordinal);
            var commentLoop = "// a for" + " (var i = 0; ...) note\n        /* do { */\n        ";
            var stringLoop = "var note = \"for" + " (\" + \"while (\";\n        ";
            var realLoop = "for (var i = 0; i < 0; i++) { }\n        ";
            var commentFirst = spansWalker.Replace(hoistedLine, commentLoop + hoistedLine, StringComparison.Ordinal);
            var stringFirst = spansWalker.Replace(hoistedLine, stringLoop + hoistedLine, StringComparison.Ordinal);
            var realFirst = spansWalker.Replace(hoistedLine, realLoop + hoistedLine, StringComparison.Ordinal);
            var iterationAssigned = new System.Text.RegularExpressions.Regex(@"foreach\s*\(\s*var\s+(\w+)\s+in\b")
                .Matches(foreachInLoop)
                .Any(found => System.Text.RegularExpressions.Regex.IsMatch(foreachInLoop,
                    @"(?<![\w.])" + found.Groups[1].Value + @"\s*=[^=]"));
            var p1086Derived = doInLoop.Contains(doTail, StringComparison.Ordinal)
                && doInLoop.Contains(loopBuilt, StringComparison.Ordinal) && !doInLoop.Contains("for (", StringComparison.Ordinal)
                && doHoisted.Contains(hoistedLine, StringComparison.Ordinal)
                && doHoisted.Contains(doTail, StringComparison.Ordinal)
                && !doHoisted.Contains("for (", StringComparison.Ordinal)
                && commentFirst != spansWalker && stringFirst != spansWalker && realFirst != spansWalker
                && foreachInLoop != plantedInLoop;
            var doInLoopHoisted = Hoisted(doInLoop);
            var doHoistedOk = Hoisted(doHoisted);
            var commentFirstHoisted = Hoisted(commentFirst);
            var stringFirstHoisted = Hoisted(stringFirst);
            var realFirstHoisted = Hoisted(realFirst);
            var p1086Ok = p1086Derived && !doInLoopHoisted && doHoistedOk && commentFirstHoisted && stringFirstHoisted
                && !realFirstHoisted && !iterationAssigned
                && oneFloorGate && floorGates == 1 && !plantedOneGate && plantedGateCount == 2;
            selfTest.Add((p1086Ok ? "ok" : "FAIL")
                + " P10-86 the hoisted pin on the do form and outside comments and literals (derived from the real text: "
                + p1086Derived
                + "): a do loop building the delegate inside: " + doInLoopHoisted
                + " (expected False), a do loop with it built before: " + doHoistedOk
                + " (expected True); a loop keyword in a comment before the hoisted line: " + commentFirstHoisted
                + " (expected True), in a string literal: " + stringFirstHoisted
                + " (expected True), a real for loop there: " + realFirstHoisted
                + " (expected False); the foreach plant assigns its iteration variable: " + iterationAssigned
                + " (expected False); the floor-gate condition's own count: " + floorGates.ToString(CultureInfo.InvariantCulture)
                + " (expected 1), planted: "
                + plantedGateCount.ToString(CultureInfo.InvariantCulture) + " (expected 2)");
            // P10-88: the delegate text itself in a string literal before the hoisted line is not a build: Hoisted counts the
            // one build outside literals and passes (planted; the plant holds the text twice). A loop keyword inside an
            // interpolated literal's hole is read as literal text: LiteralSpans (CodeOf's grammar) spans an interpolated
            // literal whole, holes included, so a loop in a hole (a lambda's loop there, not LiteralSpans' own walk) does not
            // move the loop start; stated and planted: that plant passes Hoisted. A quoted literal inside a hole ends the
            // literal there (the LiteralSamples limit), so the hole plant holds no quote in its hole.
            var delegateLiteral = "var note = \"" + delegateText + "\";\n        ";
            var holeLoop = "var note = $\"{new Func<int>(() => { while" + " (false) { } return 0; })()}\";\n        ";
            var delegateLiteralFirst = spansWalker.Replace(hoistedLine, delegateLiteral + hoistedLine, StringComparison.Ordinal);
            var holeLoopFirst = spansWalker.Replace(hoistedLine, holeLoop + hoistedLine, StringComparison.Ordinal);
            // P10-88: no plant depends on LF-only text. Plants derives every plant above again from a walker text; it is
            // pinned equal to the plants above on the real body (one derivation), then run on an LF copy and a CRLF copy of
            // the real body (whatever the checkout's line ends): each plant differs from the text it is derived from and
            // Hoisted reads it as expected on both copies. The plants' search keys are one line each (the foreach header's
            // { is matched across \r?\n by a regex); the text they insert is LF, read by Hoisted only.
            string[] Plants(string walker)
            {
                var inLoop = walker.Replace(hoistedLine, "", StringComparison.Ordinal)
                    .Replace(loopEnd, loopBuilt, StringComparison.Ordinal);
                var whileIn = inLoop.Replace(forHeader, whileHeader, StringComparison.Ordinal);
                return new[]
                {
                    inLoop,
                    walker.Replace(loopEnd, loopBuilt, StringComparison.Ordinal),
                    whileIn,
                    System.Text.RegularExpressions.Regex.Replace(inLoop,
                        System.Text.RegularExpressions.Regex.Escape(forHeader) + @"\r?\n[ \t]*\{", foreachHeader),
                    walker.Replace(forHeader, whileHeader, StringComparison.Ordinal),
                    whileIn.Replace("return spans;", laterFor, StringComparison.Ordinal),
                    inLoop.Replace(forHeader, doHeader, StringComparison.Ordinal)
                        .Replace("return spans;", doTail, StringComparison.Ordinal),
                    walker.Replace(forHeader, doHeader, StringComparison.Ordinal)
                        .Replace("return spans;", doTail, StringComparison.Ordinal),
                    walker.Replace(hoistedLine, commentLoop + hoistedLine, StringComparison.Ordinal),
                    walker.Replace(hoistedLine, stringLoop + hoistedLine, StringComparison.Ordinal),
                    walker.Replace(hoistedLine, realLoop + hoistedLine, StringComparison.Ordinal),
                    walker.Replace(hoistedLine, delegateLiteral + hoistedLine, StringComparison.Ordinal),
                    walker.Replace(hoistedLine, holeLoop + hoistedLine, StringComparison.Ordinal),
                };
            }
            var plantNames = new[]
            {
                "in loop", "twice", "while in", "foreach in", "while before", "while then for", "do in", "do before", "comment",
                "string", "real for", "delegate literal", "hole loop"
            };
            var plantExpected = new[] { false, false, false, false, true, false, false, true, true, true, false, true, true };
            // the plant each one is derived from (-1: the walker itself)
            var plantBase = new[] { -1, -1, 0, 0, -1, 2, 0, -1, -1, -1, -1, -1, -1 };
            var ownPlants = new[]
            {
                plantedInLoop, plantedTwice, whileInLoop, foreachInLoop, whileHoisted, whileThenFor, doInLoop, doHoisted,
                commentFirst, stringFirst, realFirst, delegateLiteralFirst, holeLoopFirst
            };
            var lfWalker = spansWalker.Replace("\r\n", "\n", StringComparison.Ordinal);
            var crlfWalker = lfWalker.Replace("\n", "\r\n", StringComparison.Ordinal);
            var lfPlants = Plants(lfWalker);
            var crlfPlants = Plants(crlfWalker);
            var plantsOneDerivation = OneDerivation(ownPlants);
            var keysOneLine = new[] { hoistedLine, loopEnd, loopBuilt, forHeader, "return spans;" }
                .All(key => key.IndexOf('\n', StringComparison.Ordinal) < 0 && key.IndexOf('\r', StringComparison.Ordinal) < 0);
            var lineEndWrong = new List<string>();
            for (var plantIndex = 0; plantIndex < plantNames.Length; plantIndex++)
            {
                var lfFrom = plantBase[plantIndex] < 0 ? lfWalker : lfPlants[plantBase[plantIndex]];
                var crlfFrom = plantBase[plantIndex] < 0 ? crlfWalker : crlfPlants[plantBase[plantIndex]];
                var lfRead = Hoisted(lfPlants[plantIndex]);
                var crlfRead = Hoisted(crlfPlants[plantIndex]);
                if (lfPlants[plantIndex] == lfFrom || crlfPlants[plantIndex] == crlfFrom || lfRead != plantExpected[plantIndex]
                    || crlfRead != plantExpected[plantIndex])
                    lineEndWrong.Add(plantNames[plantIndex] + " (LF " + lfRead + ", CRLF " + crlfRead + ", expected "
                        + plantExpected[plantIndex] + ")");
            }
            // P10-88: the plant comment's wording above, pinned on this file's text: the foreach plant's _ is worded as a
            // declared local (once), never as an iterated discard, and the while and do plants' non-termination is stated
            // (once); this comment does not spell either phrase, so it cannot satisfy the pin.
            int Phrase(string text) => System.Text.RegularExpressions.Regex.Matches(ownSource,
                System.Text.RegularExpressions.Regex.Escape(text)).Count;
            var wordingOk = Phrase("plant declares a " + "local named _") == 1 && Phrase("iterates a " + "discard") == 0
                && Phrase("plants are " + "non-terminating text") == 1;
            var p1088Derived = DelegateBuilt(delegateLiteralFirst) == 2
                && holeLoopFirst.Contains(holeLoop, StringComparison.Ordinal) && holeLoopFirst != spansWalker
                && lfWalker.IndexOf('\r', StringComparison.Ordinal) < 0 && crlfWalker.Contains("\r\n", StringComparison.Ordinal)
                && lfWalker.Contains('\n', StringComparison.Ordinal);
            var delegateLiteralHoisted = Hoisted(delegateLiteralFirst);
            var holeLoopHoisted = Hoisted(holeLoopFirst);
            var p1088Ok = p1088Derived && delegateLiteralHoisted && holeLoopHoisted && plantsOneDerivation && keysOneLine
                && lineEndWrong.Count == 0 && wordingOk;
            selfTest.Add((p1088Ok ? "ok" : "FAIL") + " P10-88 (derived from the real text: " + p1088Derived
                + "): the delegate text in a string literal before the hoisted line: "
                + delegateLiteralHoisted + " (expected True); a loop keyword in an interpolated literal's hole: "
                + holeLoopHoisted + " (expected True, a hole read as literal text); "
                + plantNames.Length.ToString(CultureInfo.InvariantCulture) + " plants derived once: " + plantsOneDerivation
                + " (expected True), one-line search keys: " + keysOneLine
                + " (expected True), on LF and CRLF copies wrong: " + string.Join(" ; ", lineEndWrong)
                + " (expected none); the plant comment wording: " + wordingOk + " (expected True)");
            // P10-90: the P10-80 line's p1080Ok declaration is spaced like the others, and the P10-88 plant comment says what
            // the while and do plant bodies do with at: they move it only past a literal (at = end - 1 after a quote), so
            // the wording is that they never advance it past any other character, and the earlier wording (never stepping
            // it) is absent. Both pinned on this file's text (each pin's own text split, so it does not count itself).
            // P10-90: stated: the plant variables of P10-82..P10-88 keep their own expressions, each beside the comment that
            // describes it (Plants cannot be called there: the key texts it captures are declared after them), so the
            // duplication stays pinned by plantsOneDerivation: the plants equal Plants(spansWalker) one for one. Planted: a
            // copy of the plant list with any one plant left as the text it is derived from (its edit lost) fails that pin.
            // P10-90: stated: Plants inserts LF text (the headers, loops and notes it plants hold \n, whatever the walker's
            // line ends), so a plant of the CRLF copy that inserts text holds mixed line ends: a bare LF beside the copy's
            // CRLF; Hoisted reads both copies alike (pinned above). Planted: the CRLF copy holds no bare LF, its plants hold
            // one exactly where they insert text (each plant but the ones ExpectedNonInserting derives from the plant texts),
            // and the LF copy's plants hold no CR.
            var p1080Spaced = Phrase("var p1080Ok =" + "naive") == 0 && Phrase("var p1080Ok = " + "naive") == 1;
            var walkerWording = WalkerWording(ownSource);
            var limitsStated = Phrase("duplication stays pinned by " + "plantsOneDerivation") == 1
                && Phrase("holds mixed " + "line ends") == 1;
            var driftCaught = DriftCaught(OneDerivation);
            var bareLf = new System.Text.RegularExpressions.Regex("(?<!\r)\n");
            var crlfBareLf = bareLf.IsMatch(crlfWalker);
            var mixedWrong = MixedWrong(plantNames, crlfPlants, lfPlants);
            var p1090Ok = p1080Spaced && walkerWording && limitsStated && driftCaught == ownPlants.Length && !crlfBareLf
                && NonInsertingCounted(plantNames, lfPlants, crlfPlants) && mixedWrong.Count == 0;
            selfTest.Add((p1090Ok ? "ok" : "FAIL") + " P10-90 the p1080Ok declaration spaced: " + p1080Spaced
                + " (expected True); the walker-step wording of the P10-88 plant comment: "
                + walkerWording + " (expected True); the two limits stated: " + limitsStated
                + " (expected True); plant lists with one plant's edit lost that pass the one-derivation pin: "
                + (ownPlants.Length - driftCaught).ToString(CultureInfo.InvariantCulture)
                + " (expected 0); the CRLF copy holds a bare LF: " + crlfBareLf
                + " (expected False); plants whose bare LF in the CRLF copy does not match where they insert text: "
                + string.Join(", ", mixedWrong) + " (expected none)");
            // P10-92: the one-derivation comparison is one local function, OneDerivation: plantsOneDerivation calls it and
            // the P10-90 drift plant hands it to DriftCaught (which takes the comparison as its argument), so the two
            // cannot drift apart. Planted: an always-true comparison handed to DriftCaught catches no drifted list, so the
            // drift plant fails with it.
            // P10-92: the walker-step wording is counted inside the P10-88 plant comment only: PlantComment cuts the run of
            // comment lines that starts with that comment's first line (the earlier wording stays absent file-wide).
            // Planted: the wording moved out of that comment into a comment elsewhere fails WalkerWording, while a
            // file-wide count still finds it once.
            // P10-92: which plants insert text is read at each plant's own index, not from a positional list. Planted:
            // the plant names reversed with their plants read right, and wrong by a positional list like the one P10-90
            // held. P10-94 reads it from the plant texts (PlantInserts), so no plant name decides it.
            bool OneDerivation(string[] plants) => Plants(spansWalker).SequenceEqual(plants);
            int DriftCaught(Func<string[], bool> oneDerivation) => ownPlants
                .Select((_, driftIndex) => ownPlants.Select((driftOther, driftAt) => driftAt != driftIndex ? driftOther
                    : plantBase[driftIndex] < 0 ? spansWalker : ownPlants[plantBase[driftIndex]]).ToArray())
                .Count(drifted => !oneDerivation(drifted));
            static bool PlantAnchor(string line)
                => line.TrimStart().StartsWith("// P10-88: the while and do " + "plants are", StringComparison.Ordinal);
            static int AnchorLines(string source) => source.Split('\n').Count(PlantAnchor);
            string PlantComment(string source)
            {
                var commentLines = source.Split('\n');
                var commentStart = Array.FindIndex(commentLines, PlantAnchor);
                if (commentStart < 0 || AnchorLines(source) != 1) return "";
                var following = commentLines.Skip(commentStart + 1)
                    .TakeWhile(line => line.TrimStart().StartsWith("//", StringComparison.Ordinal)
                        && !line.TrimStart().StartsWith("// P10-", StringComparison.Ordinal));
                return string.Join("\n", following.Prepend(commentLines[commentStart]));
            }
            int Occurrences(string source, string text)
                => System.Text.RegularExpressions.Regex.Matches(source, System.Text.RegularExpressions.Regex.Escape(text)).Count;
            bool WalkerWording(string source)
                => Occurrences(PlantComment(source), "never advance at past a " + "non-quote character") == 1
                && Occurrences(source, "never step " + "at") == 0;
            bool PlantInserts(string lfPlant) => Occurrences(lfPlant, "\n") > Occurrences(lfWalker, "\n");
            List<string> MixedWrong(string[] names, string[] crlf, string[] lf) => names
                .Where((_, mixedIndex) => bareLf.IsMatch(crlf[mixedIndex]) != PlantInserts(lf[mixedIndex])
                    || lf[mixedIndex].IndexOf('\r', StringComparison.Ordinal) >= 0).ToList();
            var weakDrift = DriftCaught(_ => true);
            var sharedDrift = DriftCaught(OneDerivation);
            var sharedWired = Phrase("var plantsOneDerivation = " + "OneDerivation(ownPlants);") == 1
                && Phrase("var driftCaught = " + "DriftCaught(OneDerivation);") == 1
                && Phrase("Plants(spansWalker)" + ".SequenceEqual(") == 1 && Phrase("var real" + "Plants") == 0;
            var plantComment = PlantComment(ownSource);
            var wordingKey = "never advance at past a " + "non-quote character";
            var movedWording = ownSource.Replace(plantComment,
                    plantComment.Replace(wordingKey, "never move at", StringComparison.Ordinal), StringComparison.Ordinal)
                + "\n// " + wordingKey + "\n";
            var movedFileWide = Occurrences(movedWording, wordingKey);
            var anchoredWired = Phrase("var walkerWording = " + "WalkerWording(ownSource);") == 1 && plantComment.Length > 0
                && WalkerWording(ownSource) && !WalkerWording(movedWording) && movedFileWide == 1;
            var reversedNames = Enumerable.Reverse(plantNames).ToArray();
            var reversedCrlf = Enumerable.Reverse(crlfPlants).ToArray();
            var reversedLf = Enumerable.Reverse(lfPlants).ToArray();
            var positionalInserts = lfPlants.Select(PlantInserts).ToArray();
            var positionalReversedWrong = reversedNames
                .Where((_, reversedIndex) => bareLf.IsMatch(reversedCrlf[reversedIndex]) != positionalInserts[reversedIndex])
                .Count();
            var reversedTogetherWrong = MixedWrong(reversedNames, reversedCrlf, reversedLf);
            var insertsFromTexts = Phrase("var plantInserts = " + "new[]") == 0
                && Phrase("var mixedWrong = " + "MixedWrong(plantNames, crlfPlants, lfPlants);") == 1
                && NonInsertingCounted(plantNames, lfPlants, crlfPlants);
            var p1092Ok = weakDrift == 0 && sharedDrift == ownPlants.Length && sharedWired && anchoredWired && insertsFromTexts
                && reversedTogetherWrong.Count == 0 && positionalReversedWrong > 0;
            selfTest.Add((p1092Ok ? "ok" : "FAIL") + " P10-92 drifted plant lists an always-true comparison catches: "
                + weakDrift.ToString(CultureInfo.InvariantCulture) + " (expected 0), OneDerivation catches: "
                + sharedDrift.ToString(CultureInfo.InvariantCulture) + " of "
                + ownPlants.Length.ToString(CultureInfo.InvariantCulture) + "; plantsOneDerivation and the drift plant share"
                + " OneDerivation: " + sharedWired + " (expected True); the"
                + " walker-step wording counted in the P10-88 plant comment only: " + anchoredWired + " (expected True; that"
                + " comment found: " + (plantComment.Length > 0) + ", the wording moved elsewhere found file-wide "
                + movedFileWide.ToString(CultureInfo.InvariantCulture) + " time(s), passes: " + WalkerWording(movedWording)
                + ", expected False);"
                + " plant inserts read from the plant texts: " + insertsFromTexts
                + " (expected True); the plant names reversed with their plants wrong: "
                + string.Join(", ", reversedTogetherWrong) + " (expected none), by position: "
                + positionalReversedWrong.ToString(CultureInfo.InvariantCulture) + " (expected more than 0)");
            // P10-94: PlantComment is bounded: it takes the anchor line and the comment lines after it up to the next line
            // keyed '// P10-' (a following keyed comment belongs to another block). Planted: a keyed comment placed
            // directly after the P10-88 plant comment leaves PlantComment as it was, and the wording moved into that
            // keyed comment fails WalkerWording. The anchor prefix (PlantAnchor) starts exactly one line of this file,
            // and PlantComment reads nothing when it starts more (the anchor line planted twice).
            // P10-94: which plants insert text is derived from the plant texts, not from plant names: PlantInserts reads
            // an LF plant and holds it inserting when it has more line ends than the LF walker. Planted: a renamed plant
            // reads right, and no plant name is spelled in PlantInserts.
            var keyedNote = "\n            // P10-" + "99: a following keyed note";
            var keyedAfter = ownSource.Replace(plantComment, plantComment + keyedNote, StringComparison.Ordinal);
            var keyedBounded = plantComment.Length > 0 && keyedAfter != ownSource
                && PlantComment(keyedAfter) == plantComment;
            var unwordedComment = plantComment.Replace(wordingKey, "never move at", StringComparison.Ordinal);
            var keyedMoved = ownSource.Replace(plantComment, unwordedComment + keyedNote + ": " + wordingKey,
                StringComparison.Ordinal);
            var keyedMovedPasses = WalkerWording(keyedMoved);
            var anchorLine = plantComment.Split('\n')[0];
            var anchorTwice = ownSource.Replace(plantComment, anchorLine + "\n" + plantComment,
                StringComparison.Ordinal);
            var ownAnchors = AnchorLines(ownSource);
            var twiceAnchors = AnchorLines(anchorTwice);
            var twiceComment = PlantComment(anchorTwice);
            var anchorOk = ownAnchors == 1 && twiceAnchors == 2 && twiceComment.Length == 0;
            var renamedNames = plantNames
                .Select((name, renamedIndex) => renamedIndex == 0 ? name + " renamed" : name).ToArray();
            var renamedWrong = MixedWrong(renamedNames, crlfPlants, lfPlants);
            // P10-98: the expected non-inserting names are derived from the plant texts: a plant whose CRLF copy is its
            // LF copy with each LF made CRLF (no line end inserted; P10-100), read at the index of its name; a new
            // non-inserting plant needs no edit.
            string[] NonInserting(string[] names, string[] lf) => names
                .Where((_, insertIndex) => !PlantInserts(lf[insertIndex])).ToArray();
            string[] ExpectedNonInserting(string[] names, string[] lf, string[] crlf) => names
                .Where((_, expectIndex) => lf[expectIndex].Replace("\n", "\r\n", StringComparison.Ordinal) == crlf[expectIndex])
                .ToArray();
            bool InsertsDerived(string[] names, string[] lf, string[] expected) => Phrase("name != \"in " + "loop\"") == 0
                && expected.Length > 0 && NonInserting(names, lf).SequenceEqual(expected);
            var expectedNonInserting = ExpectedNonInserting(plantNames, lfPlants, crlfPlants);
            var nonInserting = NonInserting(plantNames, lfPlants);
            var insertsDerived = InsertsDerived(plantNames, lfPlants, expectedNonInserting);
            var p1094Ok = keyedBounded && !keyedMovedPasses && anchorOk && renamedWrong.Count == 0 && insertsDerived;
            selfTest.Add((p1094Ok ? "ok" : "FAIL") + " P10-94 a keyed comment after the P10-88 plant comment"
                + " leaves it as it was: " + keyedBounded + " (expected True), the wording moved into that"
                + " keyed comment passes: " + keyedMovedPasses + " (expected False); anchor lines: "
                + ownAnchors.ToString(CultureInfo.InvariantCulture) + " (expected 1), planted twice: "
                + twiceAnchors.ToString(CultureInfo.InvariantCulture) + " (expected 2) read as "
                + twiceComment.Length.ToString(CultureInfo.InvariantCulture) + " chars (expected 0); a renamed plant wrong: "
                + string.Join(", ", renamedWrong) + " (expected none); plant inserts derived: " + insertsDerived
                + " (expected True; non-inserting plants: " + string.Join(", ", nonInserting)
                + ", expected " + string.Join(", ", expectedNonInserting) + ")");
            // P10-96: the P10-92 comment, self-test text and Check summary say the plant names are read at the index of
            // their plants (reversed together), and no longer that plant inserts follow the names; pinned on this file's
            // text (each pin's own text split). InsertsDerived compares the non-inserting plant names exactly (the names
            // derived from the plant texts). Planted: the first non-inserting plant's name swapped with the first inserting
            // one's still counts as many non-inserting plants and fails it.
            // P10-96: stated: PlantInserts reads line ends: a plant inserting text holds more line ends than the LF
            // walker, so a plant inserting text with no line end reads as non-inserting. That is the reading MixedWrong
            // needs: only an inserted line end puts a bare LF in a CRLF copy. Planted: a note with no line end inserted
            // before the hoisted line reads non-inserting, and its CRLF copy holds no bare LF.
            var keyedWording = Phrase("keyed by " + "name") + Phrase("keyed by plant " + "name")
                + Phrase("wrong by " + "name");
            var reversedWording = Phrase("names reversed with their " + "plants");
            var wordingFixed = keyedWording == 0 && reversedWording == 3;
            // P10-98: the swap reads no fixed index: the first non-inserting plant's name trades with the first inserting one's.
            var swapFrom = Array.FindIndex(lfPlants, swapPlant => !PlantInserts(swapPlant));
            var swapTo = Array.FindIndex(lfPlants, PlantInserts);
            var swappedNames = plantNames
                .Select((name, swapIndex) => swapIndex == swapFrom ? plantNames[swapTo]
                    : swapIndex == swapTo ? plantNames[swapFrom] : name)
                .ToArray();
            var swappedNonInserting = NonInserting(swappedNames, lfPlants);
            var swappedPasses = InsertsDerived(swappedNames, lfPlants, expectedNonInserting);
            var exactOk = insertsDerived && swapFrom >= 0 && swapTo >= 0
                && swappedNonInserting.Length == expectedNonInserting.Length && !swappedPasses;
            var noEndNote = "/* a note, no line " + "end */ ";
            var lfNoEnd = lfWalker.Replace(hoistedLine, noEndNote + hoistedLine, StringComparison.Ordinal);
            var crlfNoEnd = crlfWalker.Replace(hoistedLine, noEndNote + hoistedLine, StringComparison.Ordinal);
            var noEndInserts = PlantInserts(lfNoEnd);
            var noEndWrong = MixedWrong(new[] { "no line end" }, new[] { crlfNoEnd }, new[] { lfNoEnd });
            var lineCountStated = Phrase("PlantInserts reads line " + "ends") == 1;
            var noEndOk = lfNoEnd != lfWalker && crlfNoEnd != crlfWalker && !noEndInserts && noEndWrong.Count == 0
                && lineCountStated;
            var p1096Ok = wordingFixed && exactOk && noEndOk;
            selfTest.Add((p1096Ok ? "ok" : "FAIL") + " P10-96 the name-keyed wording left: "
                + keyedWording.ToString(CultureInfo.InvariantCulture) + " (expected 0), the reversed-names wording: "
                + reversedWording.ToString(CultureInfo.InvariantCulture) + " (expected 3); non-inserting plant names"
                + " exact: " + insertsDerived + " (expected True), with two names swapped: "
                + string.Join(", ", swappedNonInserting) + " passes: " + swappedPasses + " (expected False);"
                + " a plant inserting text with no line end reads inserting: " + noEndInserts + " (expected False),"
                + " its CRLF copy wrong: " + string.Join(", ", noEndWrong) + " (expected none), the line-end reading"
                + " stated: " + lineCountStated + " (expected True)");
            // P10-98: the P10-92 variables are named for what they read (the inserts read from the plant texts, the
            // reversed plants read wrong); the old names are pinned absent (each pin's own text split).
            // P10-98: the reversed-plant wording is pinned at each location on its own: the P10-92 comment, its
            // self-test text and its Check summary piece hold it once each. Planted: the wording moved from the summary
            // into a comment elsewhere keeps the file-wide count and fails the per-location pin.
            // P10-98: InsertsDerived runs once on the real plant names, the expected non-inserting names are no literal
            // list, and the swap plant reads no fixed index (each pinned on this file's text).
            // P10-98: a chained plant (one built on another plant) with a no-line-end note inserted reads like the plant
            // it is built from: as many line ends, the same PlantInserts reading, no bare LF added to its CRLF copy.
            var oldNamesGone = Phrase("named" + "Wired") == 0 && Phrase("reversedBy" + "Name") == 0;
            var literalGone = Phrase("new[] { \"in loop\", " + "\"twice\" }") == 0;
            var derivedOnce = Phrase("InsertsDerived(plant" + "Names") == 1;
            var swapUnfixed = Phrase("swapIndex == " + "0") == 0 && Phrase("swapIndex == " + "2") == 0;
            string Segment(string segmentSource, string segmentFrom, string segmentTo)
            {
                var fromAt = segmentSource.IndexOf(segmentFrom, StringComparison.Ordinal);
                var toAt = fromAt < 0 ? -1 : segmentSource.IndexOf(segmentTo, fromAt, StringComparison.Ordinal);
                return toAt < 0 ? "" : segmentSource.Substring(fromAt, toAt - fromAt);
            }
            var reversedKey = "names reversed with their " + "plants";
            var summaryFrom = "\"; P10-92: one " + "OneDerivation";
            var summaryTo = "\"; P10-94: PlantComment " + "bounded";
            int[] ReversedAt(string reversedSource) => new[]
            {
                Occurrences(Segment(reversedSource, "// P10-92: which plants " + "insert text",
                    "bool OneDerivation" + "(string[]"),
                    reversedKey),
                Occurrences(Segment(reversedSource, "selfTest.Add((p" + "1092Ok", "// P10-94: PlantComment " + "is bounded"),
                    reversedKey),
                Occurrences(Segment(reversedSource, summaryFrom, summaryTo), reversedKey),
            };
            var locationCounts = ReversedAt(ownSource);
            var summaryPart = Segment(ownSource, summaryFrom, summaryTo);
            var movedReversed = ownSource.Replace(summaryPart,
                    summaryPart.Replace(reversedKey, "names turned with their plants", StringComparison.Ordinal),
                    StringComparison.Ordinal)
                + "\n// " + reversedKey + "\n";
            var movedCounts = ReversedAt(movedReversed);
            var perLocationOk = locationCounts.All(locationCount => locationCount == 1) && summaryPart.Length > 0
                && Occurrences(movedReversed, reversedKey) == 3 && !movedCounts.All(locationCount => locationCount == 1);
            var chainIndex = Array.FindIndex(plantBase, chainFrom => chainFrom >= 0);
            var chainBase = chainIndex < 0 ? -1 : plantBase[chainIndex];
            var chainedLf = chainIndex < 0 ? ""
                : lfPlants[chainIndex].Replace("return spans;", noEndNote + "return spans;", StringComparison.Ordinal);
            var chainedCrlf = chainIndex < 0 ? ""
                : crlfPlants[chainIndex].Replace("return spans;", noEndNote + "return spans;", StringComparison.Ordinal);
            var chainedInserts = chainIndex >= 0 && PlantInserts(chainedLf);
            var chainedOk = chainIndex >= 0 && chainBase >= 0 && chainedLf != lfPlants[chainIndex]
                && chainedCrlf != crlfPlants[chainIndex]
                && Occurrences(chainedLf, "\n") == Occurrences(lfPlants[chainIndex], "\n")
                && chainedInserts == PlantInserts(lfPlants[chainIndex])
                && bareLf.Matches(chainedCrlf).Count == bareLf.Matches(crlfPlants[chainIndex]).Count
                && MixedWrong(new[] { "chained no line end" }, new[] { chainedCrlf }, new[] { chainedLf }).Count == 0
                && Hoisted(chainedLf) == plantExpected[chainIndex] && Hoisted(chainedCrlf) == plantExpected[chainIndex];
            var grownNames = plantNames.Append("no line end").ToArray();
            var grownLf = lfPlants.Append(lfNoEnd).ToArray();
            var grownCrlf = crlfPlants.Append(crlfNoEnd).ToArray();
            var grownExpected = ExpectedNonInserting(grownNames, grownLf, grownCrlf);
            var grownOk = grownExpected.Length == expectedNonInserting.Length + 1 && grownExpected.Last() == "no line end"
                && InsertsDerived(grownNames, grownLf, grownExpected);
            var p1098Ok = oldNamesGone && literalGone && derivedOnce && swapUnfixed && perLocationOk && chainedOk && grownOk;
            selfTest.Add((p1098Ok ? "ok" : "FAIL") + " P10-98 the old P10-92 variable names gone: " + oldNamesGone
                + " (expected True), the literal non-inserting list gone: " + literalGone + " (expected True), InsertsDerived"
                + " on the real names once: " + derivedOnce + " (expected True), a new non-inserting plant with no list edit: "
                + string.Join(", ", grownExpected) + " passes: " + grownOk
                + " (expected True), the swap plant on no fixed index: "
                + swapUnfixed
                + " (expected True); the reversed wording per location (comment, self-test, summary): "
                + string.Join("/", locationCounts.Select(locationCount => locationCount.ToString(CultureInfo.InvariantCulture)))
                + " (expected 1/1/1), moved from the summary: "
                + string.Join("/", movedCounts.Select(locationCount => locationCount.ToString(CultureInfo.InvariantCulture)))
                + " (expected not 1/1/1); a chained plant ("
                + (chainIndex < 0 ? "none" : plantNames[chainIndex] + " on "
                    + (chainBase < 0 ? "the walker" : plantNames[chainBase]))
                + ") with a no-line-end note reads like its plant: " + chainedOk + " (expected True, inserting: "
                + chainedInserts + ")");
            // P10-100: the non-inserting count of P10-90 and P10-92 is derived from the plant texts: NonInsertingCounted
            // holds the LF plants PlantInserts reads non-inserting equal in number to ExpectedNonInserting's names, so a
            // new non-inserting plant needs no count edit (planted: the real plant lists grown by the no-line-end plant).
            // P10-100: ExpectedNonInserting reads the plant texts on its own, not with MixedWrong's bare-LF test: a plant
            // inserts no line end when its CRLF copy is its LF copy with each LF made CRLF. Planted: a CRLF copy drifted
            // from its LF plant by a lone CR (no bare LF, so MixedWrong passes it) is left out of the expected names.
            // P10-100: stated: the single-evaluation pin of P10-98 (derivedOnce) is textual: it counts the call spelled
            // with the real names, so a call through an alias is not counted (a variable holding the names, say).
            // P10-100: the P10-98 and P10-100 lines are at most 130 columns, read from the first P10-98 line (the P10-94
            // expected-names comment) to the P10-80 line (pinned on this file's text; no line read when either is missing).
            bool NonInsertingCounted(string[] names, string[] lf, string[] crlf)
            {
                var countedExpected = ExpectedNonInserting(names, lf, crlf).Length;
                return countedExpected > 0 && lf.Count(countedPlant => !PlantInserts(countedPlant)) == countedExpected;
            }
            var literalCountGone = Phrase("Count(plant => !PlantInserts(plant)) == " + "2") == 0;
            var countedWired = Phrase("NonInsertingCounted(plant" + "Names, lfPlants, crlfPlants)") == 2;
            var grownCounted = NonInsertingCounted(grownNames, grownLf, grownCrlf)
                && grownLf.Count(grownPlant => !PlantInserts(grownPlant))
                    == lfPlants.Count(realPlant => !PlantInserts(realPlant)) + 1;
            var expectedBody = Segment(ownSource, "string[] Expected" + "NonInserting(", "bool Inserts" + "Derived(");
            var expectedOwn = expectedBody.Length > 0 && !expectedBody.Contains("bareLf", StringComparison.Ordinal)
                && !expectedBody.Contains("PlantInserts", StringComparison.Ordinal);
            var loneAt = Array.FindIndex(lfPlants, lonePlant => !PlantInserts(lonePlant));
            var loneCrlf = crlfPlants
                .Select((loneCopy, loneIndex) => loneIndex != loneAt ? loneCopy
                    : loneCopy.Replace("return spans;", "\rreturn spans;", StringComparison.Ordinal))
                .ToArray();
            var loneMixedWrong = MixedWrong(plantNames, loneCrlf, lfPlants);
            var loneExpected = ExpectedNonInserting(plantNames, lfPlants, loneCrlf);
            var loneCaught = loneAt >= 0 && loneCrlf[loneAt] != crlfPlants[loneAt] && loneMixedWrong.Count == 0
                && !loneExpected.Contains(plantNames[loneAt]) && !NonInserting(plantNames, lfPlants).SequenceEqual(loneExpected);
            var p1096Comment = Segment(ownSource, "// P10-96: the P10-92 " + "comment", "// P10-96: stated: " + "PlantInserts");
            var fixedNamesGone = p1096Comment.Length > 0 && Occurrences(p1096Comment, "in loop, " + "twice") == 0
                && Occurrences(p1096Comment, "in loop and " + "while in") == 0;
            var aliasStated = Phrase("a call through an alias " + "is not counted") == 1;
            var wideSegment = Segment(ownSource, "// P10-98: the expected " + "non-inserting names", "var p1080Ok = " + "naive");
            var wideLines = wideSegment.Split('\n').Count(wideLine => wideLine.TrimEnd('\r').Length > 130);
            var p10100Ok = literalCountGone && countedWired && grownCounted && expectedOwn && loneCaught && fixedNamesGone
                && aliasStated && wideSegment.Length > 0 && wideLines == 0;
            selfTest.Add((p10100Ok ? "ok" : "FAIL") + " P10-100 the literal non-inserting count gone: " + literalCountGone
                + " (expected True), NonInsertingCounted in P10-90 and P10-92: " + countedWired + " (expected True), on the"
                + " plant lists grown by a non-inserting plant: " + grownCounted + " (expected True); ExpectedNonInserting"
                + " reads no bare-LF test or PlantInserts: " + expectedOwn + " (expected True), a CRLF copy drifted by a lone"
                + " CR (MixedWrong wrong: " + string.Join(", ", loneMixedWrong) + ", expected none) left out of the expected"
                + " names: " + loneCaught + " (expected True; expected " + string.Join(", ", loneExpected) + "); the P10-96"
                + " comment names no fixed plants: " + fixedNamesGone + " (expected True); the alias limit stated: "
                + aliasStated + " (expected True); P10-98/P10-100 lines (found: " + (wideSegment.Length > 0)
                + ") over 130 columns: "
                + wideLines.ToString(CultureInfo.InvariantCulture) + " (expected 0)");
            // P10-102: the P10-90 plant comment names no fixed plants: where the CRLF plants hold a bare LF is said by the
            // plants ExpectedNonInserting derives from the plant texts, and the old fixed-name phrase is pinned absent.
            // P10-102: NonInsertingCounted evaluates ExpectedNonInserting once (one call in its body, pinned on this file's
            // text); loopBuilt is one of the one-line search keys of keysOneLine (pinned); the two P10-92 lines P10-100 widened
            // (insertsFromTexts and p1092Ok) are at most 130 columns, read from the first of them to the P10-92 self-test
            // line; the lone-CR plant's "return spans;" anchor occurs exactly once in its plant, so the one Replace there
            // plants exactly one lone CR.
            var p90Comment = Segment(ownSource, "// P10-90: stated: Plants " + "inserts LF", "var p1080Spaced = " + "Phrase(");
            var staleGone = p90Comment.Length > 0 && Occurrences(p90Comment, "in loop and " + "twice") == 0
                && Occurrences(p90Comment, "ExpectedNonInserting " + "derives") == 1;
            var countedBody = Segment(ownSource, "bool NonInserting" + "Counted(string[]", "var literalCount" + "Gone = ");
            var countedCalls = CountedCalls(ownSource);
            var loopBuiltKey = Phrase("loopEnd, " + "loopBuilt, forHeader") == 1;
            var narrowSegment = Segment(ownSource, "\n            var insertsFrom" + "Texts = ", "selfTest.Add((p" + "1092Ok");
            var narrowWide = narrowSegment.Split('\n').Count(narrowLine => narrowLine.TrimEnd('\r').Length > 130);
            var loneAnchors = loneAt < 0 ? 0 : Occurrences(crlfPlants[loneAt], "return spans;");
            var loneCrs = loneAt < 0 ? 0 : loneCrlf[loneAt].Count(loneChar => loneChar == '\r')
                - crlfPlants[loneAt].Count(loneChar => loneChar == '\r');
            var p10102Ok = staleGone && countedBody.Length > 0 && countedCalls == 1 && loopBuiltKey && keysOneLine
                && narrowSegment.Length > 0 && narrowWide == 0 && loneAnchors == 1 && loneCrs == 1;
            selfTest.Add((p10102Ok ? "ok" : "FAIL") + " P10-102 the P10-90 comment free of fixed plant names: " + staleGone
                + " (expected True); ExpectedNonInserting calls in NonInsertingCounted: "
                + countedCalls.ToString(CultureInfo.InvariantCulture) + " (expected 1); loopBuilt a one-line key: "
                + loopBuiltKey + " (expected True); P10-92 insertsFromTexts/p1092Ok lines (found: " + (narrowSegment.Length > 0)
                + ") over 130 columns: " + narrowWide.ToString(CultureInfo.InvariantCulture) + " (expected 0); the lone-CR"
                + " plant's anchor: " + loneAnchors.ToString(CultureInfo.InvariantCulture) + " time(s) (expected 1), lone CRs"
                + " planted: " + loneCrs.ToString(CultureInfo.InvariantCulture) + " (expected 1)");
            // P10-104: the P10-92 block (from its first comment to the P10-94 PlantComment comment) and the keysOneLine
            // statement are at most 130 columns (pinned on this file's text; no line read when an end is missing).
            // P10-104: the single-call pin of P10-102 reads NonInsertingCounted's body through CountedCalls. Planted: a
            // second ExpectedNonInserting call in that body counts two calls and fails it. Stated: the pin is textual,
            // so a call through a delegate or alias (a local holding the method group) is not counted; planted, that
            // body counts one call.
            // P10-104: the comments keyed P10-88..P10-100 name no fixed plant: StaleNames reads their comment runs for
            // each plant name holding a space and each one-word name in double quotes (a bare one-word name is an
            // ordinary word there and is not read). Planted: a multi-word name and a quoted one in a P10-96 comment
            // are found; a bare one-word name there is not (the limit pinned).
            int CountedCalls(string countedSource) => Occurrences(Segment(countedSource,
                "bool NonInserting" + "Counted(string[]", "var literalCount" + "Gone = "), "ExpectedNonInserting" + "(");
            List<string> StaleNames(string staleSource)
            {
                var staleFound = new List<string>();
                var staleRun = false;
                foreach (var staleLine in staleSource.Split('\n'))
                {
                    var staleText = staleLine.TrimStart().TrimEnd('\r');
                    if (!staleText.StartsWith("//", StringComparison.Ordinal))
                    {
                        staleRun = false;
                        continue;
                    }
                    var staleKey = System.Text.RegularExpressions.Regex.Match(staleText, @"^// P10-(\d+)(?!\d)(?!\.\.)");
                    var staleProse = System.Text.RegularExpressions.Regex.IsMatch(staleText, @"^// P10-\d+ [A-Za-z]")
                        && !staleText.Contains(':', StringComparison.Ordinal);
                    if (staleKey.Success && !staleProse)
                        staleRun = int.Parse(staleKey.Groups[1].Value, CultureInfo.InvariantCulture) >= 88;
                    if (!staleRun) continue;
                    staleFound.AddRange(plantNames.Where(staleName => staleName.Contains(' ', StringComparison.Ordinal)
                        ? staleText.Contains(staleName, StringComparison.Ordinal)
                        : staleText.Contains("\"" + staleName + "\"", StringComparison.Ordinal)));
                }
                return staleFound;
            }
            var block92 = Segment(ownSource, "\n            // P10-92: the one-" + "derivation comparison",
                "// P10-94: PlantComment " + "is bounded");
            var wide92 = block92.Split('\n').Count(block92Line => block92Line.TrimEnd('\r').Length > 130);
            var keysStatement = Segment(ownSource, "\n            var keysOne" + "Line = ", "var lineEnd" + "Wrong = ");
            var wideKeys = keysStatement.Split('\n').Count(keysLine => keysLine.TrimEnd('\r').Length > 130);
            var countedReturn = "return countedExpected > 0 " + "&& ";
            var returnAnchors = Occurrences(ownSource, countedReturn);
            var twoCallSource = ownSource.Replace(countedReturn,
                countedReturn + "ExpectedNonInserting(names, lf, crlf).Length > 0 && ", StringComparison.Ordinal);
            var aliasSource = ownSource.Replace(countedReturn, "Func<string[], string[], string[], string[]> expectAlias = "
                + "ExpectedNonInserting;\n                " + countedReturn + "expectAlias(names, lf, crlf).Length > 0 && ",
                StringComparison.Ordinal);
            var twoCalls = CountedCalls(twoCallSource);
            var aliasCalls = CountedCalls(aliasSource);
            var aliasLimit = Phrase("through a delegate " + "or alias") == 1;
            var realStale = StaleNames(ownSource);
            var multiName = plantNames.First(multiPlant => multiPlant.Contains(' ', StringComparison.Ordinal));
            var oneName = plantNames.First(onePlant => !onePlant.Contains(' ', StringComparison.Ordinal));
            var staleAnchor = "// P10-96: stated: " + "PlantInserts reads line";
            var staleAnchors = Occurrences(ownSource, staleAnchor);
            var stalePlanted = StaleNames(ownSource.Replace(staleAnchor,
                staleAnchor + " (the " + multiName + " and \"" + oneName + "\" plants)", StringComparison.Ordinal));
            var bareStale = StaleNames(ownSource.Replace(staleAnchor, staleAnchor + " (" + oneName + " read)",
                StringComparison.Ordinal));
            var p10104Ok = block92.Length > 0 && wide92 == 0 && keysStatement.Length > 0 && wideKeys == 0
                && returnAnchors == 1 && countedCalls == 1 && twoCalls == 2 && aliasCalls == 1 && aliasLimit
                && realStale.Count == 0 && staleAnchors == 1 && stalePlanted.SequenceEqual(new[] { multiName, oneName })
                && bareStale.Count == 0;
            selfTest.Add((p10104Ok ? "ok" : "FAIL") + " P10-104 P10-92 block lines (found: " + (block92.Length > 0)
                + ") over 130 columns: " + wide92.ToString(CultureInfo.InvariantCulture) + " (expected 0), keysOneLine"
                + " lines (found: " + (keysStatement.Length > 0) + ") over 130 columns: "
                + wideKeys.ToString(CultureInfo.InvariantCulture) + " (expected 0); NonInsertingCounted calls with a"
                + " second call planted: " + twoCalls.ToString(CultureInfo.InvariantCulture) + " (expected 2), through"
                + " an alias: " + aliasCalls.ToString(CultureInfo.InvariantCulture) + " (expected 1, the limit stated: "
                + aliasLimit + "); fixed plant names in the P10-88..P10-100 comments: " + string.Join(", ", realStale)
                + " (expected none), planted: " + string.Join(", ", stalePlanted) + " (expected " + multiName + ", "
                + oneName + "), a bare one-word name: " + string.Join(", ", bareStale) + " (expected none)");
            // P10-106: the P10-74, P10-80 and P10-82..P10-90 self-test statements and the Check statement with its summary
            // are at most 130 columns: StatementLines reads a statement from the line holding its anchor to the first line
            // ending in ");" (each anchor once in this file's text; a missing one reads no line and fails). Planted: a
            // 131-column line of its own, inserted after the whole first line of the P10-86 statement (AfterFirstLine), is
            // counted there and nowhere else.
            // P10-106: StaleNames reads the comment runs keyed P10-88 or any later key (past P10-100 too), and a key is
            // "// P10-" with digits then any non-digit (P10-108), so a key with no colon is read. Planted: a multi-word
            // plant name in the P10-104 comment (past P10-100) and in a colon-less P10-96 comment are found.
            // P10-106: the CountedCalls delegate/alias blind spot is not read: the planted P10-104 alias reading (one
            // call counted) and its stated limit stay pinned here.
            List<string> StatementLines(string statementSource, string statementAnchor)
            {
                var statementLines = new List<string>();
                var statementAt = statementSource.IndexOf(statementAnchor, StringComparison.Ordinal);
                if (statementAt < 0) return statementLines;
                var statementStart = statementSource.LastIndexOf('\n', statementAt) + 1;
                foreach (var statementLine in statementSource[statementStart..].Split('\n'))
                {
                    statementLines.Add(statementLine.TrimEnd('\r'));
                    if (statementLines[^1].EndsWith(");", StringComparison.Ordinal)) break;
                }
                return statementLines;
            }
            var statementAnchors = new[]
            {
                "selfTest.Add((derivedOk && " + "prefixOk ?", "selfTest.Add((p" + "1080Ok ?", "selfTest.Add((p" + "1082Ok ?",
                "selfTest.Add((p" + "1084Ok ?", "selfTest.Add((p" + "1086Ok ?", "selfTest.Add((p" + "1088Ok ?",
                "selfTest.Add((p" + "1090Ok ?", "Check(missingOk && " + "plantedOk &&",
            };
            var statementNames = new[] { "P10-74", "P10-80", "P10-82", "P10-84", "P10-86", "P10-88", "P10-90", "Check" };
            int[] WideStatements(string wideSource) => statementAnchors
                .Select(wideAnchor => StatementLines(wideSource, wideAnchor).Count(wideLine => wideLine.Length > 130))
                .ToArray();
            var statementsFound = statementAnchors.All(foundAnchor => Occurrences(ownSource, foundAnchor) == 1
                && StatementLines(ownSource, foundAnchor).Count > 0);
            var wideStatements = WideStatements(ownSource);
            var wideAnchor86 = statementAnchors[4];
            var widePlantLine = new string(' ', 16) + "+ " + new string('w', 113);
            string AfterFirstLine(string firstSource, string firstAnchor, string firstPlant)
            {
                var firstAt = firstSource.IndexOf(firstAnchor, StringComparison.Ordinal);
                var firstEnd = firstAt < 0 ? -1 : firstSource.IndexOf('\n', firstAt);
                return firstEnd < 0 ? firstSource : firstSource.Insert(firstEnd + 1, firstPlant + "\n");
            }
            var wideSource86 = AfterFirstLine(ownSource, wideAnchor86, widePlantLine);
            var widePlanted = WideStatements(wideSource86);
            var wideMoved = widePlanted.Select((plantedWide, wideIndex) => plantedWide - wideStatements[wideIndex]).ToArray();
            var multiPlanted = " (the " + multiName + " plant)";
            var pastAnchor = "// P10-104: the comments keyed " + "P10-88..P10-100";
            var pastStale = StaleNames(ownSource.Replace(pastAnchor, pastAnchor + multiPlanted, StringComparison.Ordinal));
            var colonAnchor = "var p1080Ok = " + "naive";
            var colonStale = StaleNames(ownSource.Replace(colonAnchor, "// P10-96 (planted)" + multiPlanted + "\n            "
                + colonAnchor, StringComparison.Ordinal));
            var stalePlants = Occurrences(ownSource, pastAnchor) == 1 && Occurrences(ownSource, colonAnchor) == 1;
            var p10106Ok = statementsFound && wideStatements.All(wideCount => wideCount == 0)
                && wideMoved.SequenceEqual(new[] { 0, 0, 0, 0, 1, 0, 0, 0 }) && realStale.Count == 0 && stalePlants
                && pastStale.SequenceEqual(new[] { multiName }) && colonStale.SequenceEqual(new[] { multiName })
                && aliasCalls == 1 && aliasLimit;
            selfTest.Add((p10106Ok ? "ok" : "FAIL") + " P10-106 statements found once: " + statementsFound + " (expected True),"
                + " lines over 130 columns (" + string.Join("/", statementNames) + "): "
                + string.Join("/", wideStatements.Select(wideCount => wideCount.ToString(CultureInfo.InvariantCulture)))
                + " (expected 0 each), moved by a planted 131-column P10-86 line: "
                + string.Join("/", wideMoved.Select(movedCount => movedCount.ToString(CultureInfo.InvariantCulture)))
                + " (expected 0/0/0/0/1/0/0/0); fixed plant names past P10-100 (planted in the P10-104 comment): "
                + string.Join(", ", pastStale) + " (expected " + multiName + "), in a colon-less P10-96 comment (planted): "
                + string.Join(", ", colonStale) + " (expected " + multiName + "); the alias reading through CountedCalls: "
                + aliasCalls.ToString(CultureInfo.InvariantCulture) + " (expected 1, stays pinned)");
            // P10-108: the P10-106 width plant is a true 131-column line: AfterFirstLine inserts it as a line of its own
            // after the whole first line of the P10-86 statement (not inside that line after its anchor), and the widest
            // line read there is then the planted one, 131 columns; a 130-column line planted the same way moves no count.
            // P10-108: the P10-80..P10-90 blocks (from the first P10-80 comment to the first P10-92 comment) hold no line
            // over 130 columns; planted: a 131-column line there is counted. The P10-70, P10-76 and P10-78 self-test
            // statements listed below keep their lines over 130 columns as exceptions, each statement's count pinned
            // (exceptionWide), so a new wide line there fails (planted: one more in the P10-70 guard-scope statement);
            // wrapped since: by P10-110 the P10-72 floor and pieces and the P10-78 unterminated, body and loops
            // statements, by P10-112 the P10-78 independent one, by P10-114 the P10-70 hole one and by P10-116 the
            // P10-76 floor-and-walker one (the list now holds the P10-70 guard-scope statement alone).
            // P10-108: stated: StatementLines ends a statement at its first line ending in ");", so a middle line ending
            // that way (a lambda block's own statement, say) ends the read early and the lines after it are not read.
            // Planted and pinned: a middle line ending in ");" before a 131-column line reads two lines, none wide.
            // P10-108: StaleNames reads a key "// P10-" with digits then any non-digit (but a range's "..", P10-110) or
            // the line end, so keys written "// P10-NN-" or "// P10-NN." are read as well (planted in a P10-96 comment
            // of each form).
            var plantedLines86 = StatementLines(wideSource86, wideAnchor86);
            var plantedWidth = plantedLines86.Count == 0 ? 0 : plantedLines86.Max(plantedLine => plantedLine.Length);
            var plantedGrown = plantedLines86.Count == StatementLines(ownSource, wideAnchor86).Count + 1;
            var narrowMoved = WideStatements(AfterFirstLine(ownSource, wideAnchor86, widePlantLine[..^1]))
                .Select((plantNarrow, narrowIndex) => plantNarrow - wideStatements[narrowIndex]).ToArray();
            var regionFrom = "\n            // P10-80: the naive-end " + "walker on this file";
            var regionTo = "\n            // P10-92: the one-" + "derivation comparison";
            int RegionWide(string regionSource) => Segment(regionSource, regionFrom, regionTo).Split('\n')
                .Count(regionLine => regionLine.TrimEnd('\r').Length > 130);
            var regionFound = Occurrences(ownSource, regionFrom) == 1 && Occurrences(ownSource, regionTo) == 1
                && Segment(ownSource, regionFrom, regionTo).Length > 0;
            var regionWide = RegionWide(ownSource);
            var regionPlanted = RegionWide(AfterFirstLine(ownSource, "var p1084Ok = " + "loopPlants", widePlantLine));
            var exceptionAnchors = new[]
            {
                "selfTest.Add((guard" + "ScopeOk ?",
            };
            var exceptionWide = new[] { 9 };
            int[] WideExceptions(string exceptionSource) => exceptionAnchors
                .Select(exceptionAnchor => StatementLines(exceptionSource, exceptionAnchor)
                    .Count(exceptionLine => exceptionLine.Length > 130))
                .ToArray();
            var exceptionsFound = exceptionAnchors.All(exceptionAnchor => Occurrences(ownSource, exceptionAnchor) == 1);
            var exceptionCounts = WideExceptions(ownSource);
            var exceptionMoved = WideExceptions(AfterFirstLine(ownSource, exceptionAnchors[0], widePlantLine))
                .Select((movedWide, movedIndex) => movedWide - exceptionCounts[movedIndex]).ToArray();
            var endLine = new string(' ', 16) + "+ Note(() => { Log(1);";
            var endSource = AfterFirstLine(AfterFirstLine(ownSource, wideAnchor86, widePlantLine), wideAnchor86, endLine);
            var endRead = StatementLines(endSource, wideAnchor86);
            var endWide = endRead.Count(endReadLine => endReadLine.Length > 130);
            var endStated = Phrase("ends the read early and the lines " + "after it are not read") == 1;
            var keyFormStale = new[] { "// P10-96-", "// P10-96." }
                .Select(keyForm => StaleNames(ownSource.Replace(colonAnchor, keyForm + " (planted)" + multiPlanted
                    + "\n            " + colonAnchor, StringComparison.Ordinal)))
                .ToArray();
            var keyFormsRead = keyFormStale.All(keyFound => keyFound.SequenceEqual(new[] { multiName }));
            var p10108Ok = widePlantLine.Length == 131 && plantedWidth == 131 && plantedGrown
                && narrowMoved.All(narrowCount => narrowCount == 0) && regionFound && regionWide == 0
                && regionPlanted == regionWide + 1 && exceptionsFound && exceptionCounts.SequenceEqual(exceptionWide)
                && exceptionMoved.SequenceEqual(new[] { 1 }) && endRead.Count == 2
                && endRead[^1] == endLine && endWide == 0 && endStated && keyFormsRead && realStale.Count == 0;
            selfTest.Add((p10108Ok ? "ok" : "FAIL") + " P10-108 the planted P10-86 line: "
                + widePlantLine.Length.ToString(CultureInfo.InvariantCulture) + " columns, the widest line read with it: "
                + plantedWidth.ToString(CultureInfo.InvariantCulture) + " (expected 131), one line added: " + plantedGrown
                + " (expected True), moved by a 130-column line: "
                + string.Join("/", narrowMoved.Select(narrowCount => narrowCount.ToString(CultureInfo.InvariantCulture)))
                + " (expected 0 each); P10-80..P10-90 lines (found: " + regionFound + ") over 130 columns: "
                + regionWide.ToString(CultureInfo.InvariantCulture) + " (expected 0), planted: "
                + regionPlanted.ToString(CultureInfo.InvariantCulture) + " (expected one more); P10-70 guard-scope"
                + " self-test lines over 130 columns (found: " + exceptionsFound + "): "
                + string.Join("/", exceptionCounts.Select(countedWide => countedWide.ToString(CultureInfo.InvariantCulture)))
                + " (expected "
                + string.Join("/", exceptionWide.Select(listedWide => listedWide.ToString(CultureInfo.InvariantCulture)))
                + "), moved by a planted P10-70 line: "
                + string.Join("/", exceptionMoved.Select(movedCount => movedCount.ToString(CultureInfo.InvariantCulture)))
                + " (expected 1); a middle line ending in \");\" ends the read at line "
                + endRead.Count.ToString(CultureInfo.InvariantCulture) + " (expected 2) with "
                + endWide.ToString(CultureInfo.InvariantCulture) + " wide (expected 0, stated: " + endStated + ");"
                + " keys written P10-NN- and P10-NN. read: " + string.Join(" | ", keyFormStale.Select(keyFound
                    => string.Join(", ", keyFound))) + " (expected " + multiName + " each)");
            // P10-110: StaleNames' key is "// P10-" with digits then neither a digit nor "..", so a prose line opening
            // with a key range (P10-80..P10-90 and the like) inside a keyed run is text: the run goes on and a name after
            // it is read (planted after a colon-less P10-96 key). P10-112: a prose line opening "// P10-NN", a space and
            // a letter, with no colon after it, is text as well (planted: a P10-80 line, a name after it read).
            // P10-110: the P10-68 block (from its statement-start comment to the P10-70 HoleCut comment) holds no line
            // over 130 columns: its selfTest.Add statements (cacheOk, literalGuardOk) and wide locals are wrapped
            // (planted: a 131-column line there is counted). The P10-48..P10-64 statements over 130 columns, from the
            // P10-48 L4 comment to that P10-68 comment (the P10-66..P10-70 declarator snippets inside it included), stay
            // listed exceptions by their pinned count (legacyWide; planted: one more is counted); the P10-58 marker
            // statements and the P10-48 repository-root Check are wrapped (each block pinned at no wide line).
            // P10-110: the P10-108 exception list shrinks: the P10-72 floor and pieces and the P10-78 unterminated, body
            // and loops self-test statements are wrapped (no line over 130 columns, the lines read pinned, a planted wide
            // line counted in its own statement only); the P10-70 hole and guard-scope and P10-76 floor-and-walker
            // statements were left listed then (wrapped since: P10-112 the P10-78 independent one, P10-114 the hole
            // one, P10-116 the floor-and-walker one). Each wrapped statement's wrappedLabel phrase stays one literal (one
            // match on this file's text); planted: that wrappedLabel split across two literals is no longer found, the
            // other labels unaffected.
            var rangeKey = "// P10-96 " + "(planted)";
            string RunPlant(string runProse) => ownSource.Replace(colonAnchor, rangeKey + "\n            " + runProse
                + "\n            //" + multiPlanted + "\n            " + colonAnchor, StringComparison.Ordinal);
            var rangeStale = StaleNames(RunPlant("// P10-80..P10-90 " + "blocks (planted)"));
            var spaceStale = StaleNames(RunPlant("// P10-80 " + "blocks (planted)"));
            var keyStated = Phrase("with no colon after it, is text " + "as well") == 1;
            int WideIn(string wideText) => wideText.Split('\n').Count(wideInLine => wideInLine.TrimEnd('\r').Length > 130);
            var segmentEnds = new[]
            {
                ("\n            // P10-68: the statement starts " + "are cached once", "\n            // P10-70: HoleCut reads "
                    + "each interpolated literal", "var cacheOk = " + "startsDiffer"),
                ("\n            // P10-58: a killed " + "child's stderr", "\n            Check(missing" + "Ok && ",
                    "var markerOk = " + "notRead"),
                ("\n            // P10-48: the repository root " + "comes from", "\n            // P10-46: the RunCases "
                    + "listing", "Check(!ownSource" + ".Contains("),
                ("\n            // P10-48: L4 (revit_query_elements) " + "is compared too", "\n            // P10-68: the "
                    + "statement starts are cached once", "var missingOk = " + "missingSinks"),
            };
            const int legacyWide = 139;
            var segmentsFound = segmentEnds.All(segmentEnd => Occurrences(ownSource, segmentEnd.Item1) == 1
                && Occurrences(ownSource, segmentEnd.Item2) == 1 && Occurrences(ownSource, segmentEnd.Item3) == 1
                && Segment(ownSource, segmentEnd.Item1, segmentEnd.Item2).Contains(segmentEnd.Item3,
                    StringComparison.Ordinal));
            var segmentWide = segmentEnds.Select(segmentEnd => WideIn(Segment(ownSource, segmentEnd.Item1,
                segmentEnd.Item2))).ToArray();
            var segmentPlanted = segmentEnds.Select(segmentEnd => WideIn(Segment(AfterFirstLine(ownSource, segmentEnd.Item3,
                widePlantLine), segmentEnd.Item1, segmentEnd.Item2))).ToArray();
            var wrappedAnchors = new[]
            {
                "selfTest.Add((unterminated" + "Ok ?", "selfTest.Add((floor" + "Ok ?", "selfTest.Add((pieces" + "Ok ?",
                "selfTest.Add((body" + "Ok ?", "selfTest.Add((loops" + "Ok ?", "selfTest.Add((hole" + "Ok ?",
                "selfTest.Add((p" + "iecesFloorOk && walkerOk ?", "selfTest.Add((independent" + "Ok ?",
            };
            var wrappedLines = new[] { 4, 4, 6, 4, 5, 13, 13, 11 };
            var wrappedLabels = new[]
            {
                " P10-78 the NonCSharp label " + "covers the brace rules only;",
                " P10-72 the real-file floor " + "is one shared",
                " P10-72 the guard copy catches " + "every literal piece", " P10-78 MethodBody finds a method " + "end without",
                " P10-78 the remaining literal " + "loops:", " P10-70 HoleCut reads interpolated " + "braces by the C# rules (",
                " P10-76 the own-piece count " + "has a floor (derived ",
                " P10-78 a walker-independent " + "count: bare Start",
            };
            int[] WrappedWide(string wrappedSource) => wrappedAnchors
                .Select(wrappedAnchor => StatementLines(wrappedSource, wrappedAnchor)
                    .Count(wrappedLine => wrappedLine.Length > 130))
                .ToArray();
            var wrappedFound = wrappedAnchors.All(wrappedAnchor => Occurrences(ownSource, wrappedAnchor) == 1);
            var wrappedRead = wrappedAnchors.Select(wrappedAnchor => StatementLines(ownSource, wrappedAnchor).Count)
                .ToArray();
            var wrappedWide = WrappedWide(ownSource);
            var wrappedMoved = wrappedAnchors.Select(movedAnchor => WrappedWide(AfterFirstLine(ownSource, movedAnchor,
                widePlantLine)).Select((rowWide, rowIndex) => rowWide - wrappedWide[rowIndex]).ToArray()).ToArray();
            var wrappedOwn = wrappedMoved.Select((movedRow, movedAt) => movedRow.Select((ownWide, ownIndex)
                => ownWide == (ownIndex == movedAt ? 1 : 0)).All(movedRight => movedRight)).ToArray();
            int[] LabelCounts(string labelSource) => wrappedLabels
                .Select(wrappedLabel => Occurrences(labelSource, wrappedLabel)).ToArray();
            var labelCounts = LabelCounts(ownSource);
            var labelSplits = wrappedLabels.Select((wrappedLabel, labelAt) => LabelCounts(ownSource.Replace(wrappedLabel,
                wrappedLabel[..(wrappedLabel.Length / 2)] + "\" + \"" + wrappedLabel[(wrappedLabel.Length / 2)..],
                StringComparison.Ordinal))
                .Select((splitCount, splitAt) => splitCount == (splitAt == labelAt ? 0 : 1)).All(splitRight => splitRight))
                .ToArray();
            var p10110Ok = rangeStale.SequenceEqual(new[] { multiName }) && spaceStale.SequenceEqual(new[] { multiName })
                && keyStated
                && segmentsFound && segmentWide.SequenceEqual(new[] { 0, 0, 0, legacyWide })
                && segmentPlanted.Select((segmentPlantedWide, plantedAt) => segmentPlantedWide - segmentWide[plantedAt])
                    .All(segmentMoved => segmentMoved == 1)
                && wrappedFound && wrappedRead.SequenceEqual(wrappedLines)
                && wrappedWide.All(wrappedWideCount => wrappedWideCount == 0)
                && wrappedOwn.All(ownRight => ownRight) && labelCounts.All(labelCount => labelCount == 1)
                && labelSplits.All(splitRight => splitRight) && realStale.Count == 0;
            static string Figures(IEnumerable<int> figureList)
                => string.Join("/", figureList.Select(figureValue => figureValue.ToString(CultureInfo.InvariantCulture)));
            selfTest.Add((p10110Ok ? "ok" : "FAIL") + " P10-110 a stale name after a P10-80..P10-90 prose line in a keyed"
                + " run: " + string.Join(", ", rangeStale) + " (expected " + multiName + "), after a P10-80 prose line: "
                + string.Join(", ", spaceStale) + " (expected " + multiName + ", P10-112, the text reading stated: " + keyStated
                + "); lines over 130"
                + " columns in the P10-68, P10-58 marker, P10-48 root and P10-48..P10-64 blocks (found: " + segmentsFound
                + "): " + Figures(segmentWide) + " (expected 0/0/0/" + legacyWide.ToString(CultureInfo.InvariantCulture)
                + "), planted: " + Figures(segmentPlanted) + " (expected one more each); the wrapped"
                + " P10-70/P10-72/P10-76/P10-78 statements (found: " + wrappedFound + ") read " + Figures(wrappedRead)
                + " lines (expected "
                + Figures(wrappedLines) + "), over 130 columns: " + Figures(wrappedWide) + " (expected 0 each), a planted"
                + " wide line counted in its own statement only: " + string.Join("/", wrappedOwn) + "; their labels found "
                + Figures(labelCounts) + " time(s) (expected 1 each), a split label alone lost: "
                + string.Join("/", labelSplits) + " (expected True each)");
            // P10-112: the P10-48..P10-64 wide lines are pinned per statement, not only by their region count: WidePieces
            // reads that region (the last segmentEnds pair) as pieces, each ending at a line ending in ";", "{" or "}",
            // and writes one digit per piece, its count of lines over 130 columns (pinned as legacyPieces, the digits
            // summing to legacyWide). Planted: a wide line moved from its statement into a later one keeps the region
            // count and changes the digits.
            // P10-114: re-pin rule: a change to that region's wide lines (one wrapped, one added) fails the pin, and the
            // fix re-pins it: legacyPieces takes the digits the FAIL line prints and legacyWide their sum. A piece with
            // more than 9 wide lines writes '+', which the sum reads as 10 (P10-116; it read minus five before): a piece
            // of ten reads its real width, a wider one reads short and fails the sum pin whatever the re-pin (planted:
            // ten wide lines added to a piece holding one); such a piece is wrapped below eleven lines first.
            // P10-112: StaleNames reads a prose line opening "// P10-NN", a space and a letter, with no colon after it,
            // as text, so the run goes on. Planted in a keyed run: the real P10-64 line of the P10-70 guard-scope
            // comment and a P10-80 line, each followed by a name that is then read. A line opening that way with a
            // colon after it is still a key (planted: no name read after it).
            // P10-114: stated: a key written that way, with no colon ("// P10-112 the ..."), is text too, so a run it
            // would open after code is not read (planted: a name after it unread, read once a colon follows the key).
            // P10-112: the P10-78 independent statement is wrapped and pinned with the P10-110 wrapped statements (no line
            // over 130 columns, a planted wide line counted there only, its label one literal, a split label planted with the
            // other labels unaffected). Since P10-116 the P10-108 exception list holds the P10-70 guard-scope statement alone.
            string WidePieces(string piecesSource)
            {
                var pieceDigits = new System.Text.StringBuilder();
                var pieceWide = 0;
                foreach (var pieceLine in Segment(piecesSource, segmentEnds[3].Item1, segmentEnds[3].Item2).Split('\n'))
                {
                    var pieceText = pieceLine.TrimEnd('\r');
                    if (pieceText.Length > 130) pieceWide++;
                    if (!pieceText.EndsWith(';') && !pieceText.EndsWith('{') && !pieceText.EndsWith('}')) continue;
                    pieceDigits.Append(pieceWide > 9 ? '+' : (char)('0' + pieceWide));
                    pieceWide = 0;
                }
                return pieceDigits.Append(pieceWide > 9 ? '+' : (char)('0' + pieceWide)).ToString();
            }
            const string legacyPieces = "001100201000010011100100000000000104001000000000000000000000001000000000000120010001"
                + "000000000000000112000000000140010001000010000112000000109102310111602010110017000102"
                + "011000101000100000000000011001010140002001112001200000000000000000000000012000001002"
                + "0000011110400003403000101100101150";
            var livePieces = WidePieces(ownSource);
            var pieceSum = PieceSum(livePieces);
            var movedLine = Segment(ownSource, segmentEnds[3].Item1, segmentEnds[3].Item2).Split('\n')
                .FirstOrDefault(legacyLine => legacyLine.TrimEnd('\r').Length > 130
                    && !legacyLine.TrimStart().StartsWith("//", StringComparison.Ordinal)
                    && !legacyLine.TrimEnd('\r').EndsWith(';') && !legacyLine.TrimEnd('\r').EndsWith('{')
                    && !legacyLine.TrimEnd('\r').EndsWith('}')) ?? "";
            var pieceTarget = "var missingOk = " + "missingSinks";
            var movedSource = movedLine.Length == 0 ? ownSource : AfterFirstLine(ownSource.Replace(movedLine + "\n", "",
                StringComparison.Ordinal), pieceTarget, movedLine);
            var movedPieces = WidePieces(movedSource);
            var movedTotal = WideIn(Segment(movedSource, segmentEnds[3].Item1, segmentEnds[3].Item2));
            var realProse = ownSource.Split('\n').Select(proseLine => proseLine.Trim())
                .Where(proseLine => proseLine.StartsWith("// P10-64 " + "count reads", StringComparison.Ordinal)).ToArray();
            var realProseStale = StaleNames(RunPlant(realProse.FirstOrDefault() ?? ""));
            var colonProseStale = StaleNames(RunPlant("// P10-80 blocks: " + "(planted)"));
            var p10112Ok = livePieces == legacyPieces && pieceSum == legacyWide && movedLine.Length > 0
                && Occurrences(ownSource, movedLine) == 1 && movedTotal == legacyWide
                && movedPieces.Length == livePieces.Length && movedPieces != livePieces && realProse.Length == 1
                && realProseStale.SequenceEqual(new[] { multiName }) && spaceStale.SequenceEqual(new[] { multiName })
                && colonProseStale.Count == 0 && !exceptionAnchors.Contains(wrappedAnchors[^1])
                && wrappedRead[^1] == wrappedLines[^1] && wrappedWide[^1] == 0 && wrappedOwn[^1] && labelSplits[^1]
                && realStale.Count == 0;
            selfTest.Add((p10112Ok ? "ok" : "FAIL") + " P10-112 the P10-48..P10-64 wide lines per statement ("
                + livePieces.Length.ToString(CultureInfo.InvariantCulture) + " pieces summing to "
                + pieceSum.ToString(CultureInfo.InvariantCulture) + ", expected "
                + legacyWide.ToString(CultureInfo.InvariantCulture) + "): "
                + (livePieces == legacyPieces ? "as pinned" : livePieces) + "; a wide line moved to a later statement (found: "
                + (movedLine.Length > 0) + "): region count " + movedTotal.ToString(CultureInfo.InvariantCulture)
                + " (expected " + legacyWide.ToString(CultureInfo.InvariantCulture) + "), pieces changed: "
                + (movedPieces != livePieces) + " (expected True); a stale name after the real P10-64 prose line (found "
                + realProse.Length.ToString(CultureInfo.InvariantCulture) + " time(s)) in a keyed run: "
                + string.Join(", ", realProseStale) + " (expected " + multiName + "), after a P10-80 prose line: "
                + string.Join(", ", spaceStale) + " (expected " + multiName + "), after one with a colon: "
                + string.Join(", ", colonProseStale) + " (expected none); the P10-78 independent statement wrapped: "
                + (wrappedWide[^1] == 0 && wrappedOwn[^1] && labelSplits[^1]) + " (expected True)");
            // P10-114: the P10-70 hole statement is wrapped and pinned with the P10-110 wrapped statements (no line over
            // 130 columns, a planted wide line counted there only, its label one literal and a split label planted with
            // the other labels unaffected); the P10-108 exception list then held the guard-scope and floor-and-walker
            // ones (P10-116 wrapped the second).
            // P10-114: a colon-less key opening a word is pinned as text (stated in the P10-112 comment), the re-pin
            // rule and the '+' digit are stated there, and a '+' piece is planted (its place and short sum pinned).
            // P10-114: the P10-110 comment lines after its P10-48 prose line (text since P10-112) are read by
            // StaleNames: planted, a name there is read; with a colon after that P10-48 key the run ends there.
            var holeAt = Array.IndexOf(wrappedAnchors, "selfTest.Add((hole" + "Ok ?");
            var holeWrapped = holeAt >= 0 && wrappedRead[holeAt] == wrappedLines[holeAt] && wrappedWide[holeAt] == 0
                && wrappedOwn[holeAt] && labelCounts[holeAt] == 1 && labelSplits[holeAt]
                && !exceptionAnchors.Contains(wrappedAnchors[holeAt]) && exceptionCounts.SequenceEqual(exceptionWide);
            string KeylessPlant(string keylessLine) => ownSource.Replace(colonAnchor, keylessLine + "\n            //"
                + multiPlanted + "\n            " + colonAnchor, StringComparison.Ordinal);
            var keylessStale = StaleNames(KeylessPlant("// P10-112 the " + "planted key"));
            var keyedStale = StaleNames(KeylessPlant("// P10-112: the " + "planted key"));
            var keylessStated = Phrase("would open after code " + "is not read") == 1;
            var repinStated = Phrase("legacyPieces takes the digits " + "the FAIL line prints") == 1
                && Phrase("which the sum reads " + "as 10") == 1;
            var plusPieces = WidePieces(AfterFirstLine(ownSource, pieceTarget,
                string.Join("\n", Enumerable.Repeat(widePlantLine, 10))));
            var plusAt = plusPieces.IndexOf('+', StringComparison.Ordinal);
            var plusSum = PieceSum(plusPieces);
            var plusFound = plusAt >= 0 && plusAt < livePieces.Length && plusPieces.Length == livePieces.Length
                && plusPieces.Count(plusDigit => plusDigit == '+') == 1
                && plusSum == pieceSum - (livePieces[plusAt] - '0') + 10 && plusSum != legacyWide;
            var proseAnchor110 = "listed exceptions by their pinned " + "count (legacyWide";
            var proseLine110 = "// P10-48 L4 comment " + "to that P10-68 comment";
            var proseRead110 = StaleNames(ownSource.Replace(proseAnchor110, proseAnchor110 + multiPlanted,
                StringComparison.Ordinal));
            var proseKeyed110 = StaleNames(ownSource.Replace(proseAnchor110, proseAnchor110 + multiPlanted,
                StringComparison.Ordinal).Replace(proseLine110, "// P10-48: L4 comment " + "to that P10-68 comment",
                StringComparison.Ordinal));
            var p10114Ok = holeWrapped && keylessStale.Count == 0 && keyedStale.SequenceEqual(new[] { multiName })
                && keylessStated && repinStated && plusFound && Occurrences(ownSource, proseAnchor110) == 1
                && Occurrences(ownSource, proseLine110) == 1 && proseRead110.SequenceEqual(new[] { multiName })
                && proseKeyed110.Count == 0 && realStale.Count == 0;
            selfTest.Add((p10114Ok ? "ok" : "FAIL") + " P10-114 the P10-70 hole statement wrapped (at "
                + holeAt.ToString(CultureInfo.InvariantCulture) + "): " + holeWrapped + " (expected True, exceptions now "
                + Figures(exceptionCounts) + "); a stale name after a colon-less P10-112 key opening a word: "
                + string.Join(", ", keylessStale) + " (expected none, stated: " + keylessStated + "), with a colon: "
                + string.Join(", ", keyedStale) + " (expected " + multiName + "); the re-pin rule and '+' stated: "
                + repinStated + ", a piece with 10 wide lines planted: " + plusPieces + " ('+' at "
                + plusAt.ToString(CultureInfo.InvariantCulture) + ", sum " + plusSum.ToString(CultureInfo.InvariantCulture)
                + ", as expected: " + plusFound + "); a stale name in the P10-110 comment after its P10-48 prose line: "
                + string.Join(", ", proseRead110) + " (expected " + multiName + "), with a colon after that key: "
                + string.Join(", ", proseKeyed110) + " (expected none)");
            // P10-116: the P10-76 floor-and-walker statement is wrapped and pinned with the P10-110 wrapped statements
            // (no line over 130 columns, a planted wide line counted there only, its label one literal and a split
            // label planted with the other labels unaffected); the P10-108 exception list keeps the guard-scope one
            // alone.
            // P10-116: PieceSum reads a '+' digit of WidePieces as 10 in the legacyWide sum (a floor for a wider
            // piece): planted, ten wide lines added to the region's first piece (it holds none) read their real width
            // (the planted region count), and the P10-114 plant (ten added to a piece holding one) reads one short of
            // its region count.
            // P10-116: a comment line opening a key numbered P10-88 or later carries a colon right after the number:
            // ColonlessKeys finds none on this file (planted: a colon-less P10-116 key and a P10-88 key ending in a
            // period are found, a colon-less P10-87 key is not). The P10-112 comment names the current exception list
            // and the '+' reading (phrases pinned, the old ones gone).
            // P10-118: the P10-116 CI runs: red 48075830312, a failed attempt 48078174368 (its FAIL line cut out of the
            // annotations, see FailingFirst) and green 48086347509 (pinned).
            // P10-118: ColonlessKeys' reach: a comment line opening "// P10-", a number of 88 or more and no colon
            // right after it is found, a range opening P10-88.. and a list opening P10-90/P10-92 included (planted,
            // each found): ranges and lists keyed that way take a colon like any other key.
            var floorWalkerAnchor = "selfTest.Add((p" + "iecesFloorOk && walkerOk ?";
            var floorWalkerAt = Array.IndexOf(wrappedAnchors, floorWalkerAnchor);
            var floorWalkerWrapped = floorWalkerAt >= 0 && wrappedRead[floorWalkerAt] == wrappedLines[floorWalkerAt]
                && wrappedWide[floorWalkerAt] == 0 && wrappedOwn[floorWalkerAt] && labelCounts[floorWalkerAt] == 1
                && labelSplits[floorWalkerAt] && !exceptionAnchors.Contains(floorWalkerAnchor)
                && exceptionCounts.SequenceEqual(new[] { 9 }) && exceptionMoved.SequenceEqual(new[] { 1 });
            static int PieceSum(string sumPieces) => sumPieces.Sum(sumDigit => sumDigit == '+' ? 10 : sumDigit - '0');
            var tenAnchor = "// P10-48: L4 (revit_query_elements) " + "is compared too";
            var tenSource = AfterFirstLine(ownSource, tenAnchor, string.Join("\n", Enumerable.Repeat(widePlantLine, 10)));
            var tenPieces = WidePieces(tenSource);
            var tenAt = tenPieces.IndexOf('+', StringComparison.Ordinal);
            var tenWide = WideIn(Segment(tenSource, segmentEnds[3].Item1, segmentEnds[3].Item2));
            var plusWide = WideIn(Segment(AfterFirstLine(ownSource, pieceTarget,
                string.Join("\n", Enumerable.Repeat(widePlantLine, 10))), segmentEnds[3].Item1, segmentEnds[3].Item2));
            var plusShort = plusAt >= 0 && plusAt < livePieces.Length && PieceSum(plusPieces) == plusWide
                - (livePieces[plusAt] - '0') && livePieces[plusAt] != '0';
            var tenRead = Occurrences(ownSource, tenAnchor) == 1 && tenAt == 0 && livePieces[tenAt] == '0'
                && tenPieces.Count(tenDigit => tenDigit == '+') == 1 && tenWide == legacyWide + 10
                && PieceSum(tenPieces) == tenWide && PieceSum(livePieces) == legacyWide && pieceSum == legacyWide;
            static List<string> ColonlessKeys(string keySource) => keySource.Split('\n')
                .Select(keyLine => keyLine.Trim())
                .Where(keyText => System.Text.RegularExpressions.Regex.Match(keyText, @"^// P10-(\d+)(?![\d:])")
                    is { Success: true } keyMatch
                    && int.Parse(keyMatch.Groups[1].Value, CultureInfo.InvariantCulture) >= 88)
                .ToList();
            List<string> KeyPlant(string keyLine) => ColonlessKeys(ownSource.Replace(colonAnchor, keyLine
                + "\n            " + colonAnchor, StringComparison.Ordinal));
            var colonlessReal = ColonlessKeys(ownSource);
            var colonlessPlanted = new[] { "// P10-116 the " + "planted key", "// P10-88. the " + "planted key" }
                .Select(keyLine => KeyPlant(keyLine).SequenceEqual(new[] { keyLine })).ToArray();
            var colonlessBelow = KeyPlant("// P10-87 the " + "planted key");
            var phrases116 = new[]
            {
                Phrase("holds the other " + "three"),
                Phrase("exception list holds the P10-70 guard-scope " + "statement alone"),
                Phrase("which the sum reads " + "as -5"), Phrase("which the sum reads " + "as 10"),
            };
            var p10116Ok = floorWalkerWrapped && tenRead && plusShort && colonlessReal.Count == 0
                && colonlessPlanted.All(keyFound => keyFound) && colonlessBelow.Count == 0
                && phrases116.SequenceEqual(new[] { 0, 1, 0, 1 }) && realStale.Count == 0;
            selfTest.Add((p10116Ok ? "ok" : "FAIL") + " P10-116 the P10-76 floor-and-walker statement wrapped (at "
                + floorWalkerAt.ToString(CultureInfo.InvariantCulture) + "): " + floorWalkerWrapped
                + " (expected True, exceptions now " + Figures(exceptionCounts) + ", moved by a planted line: "
                + Figures(exceptionMoved) + "); ten wide lines planted in one piece: " + tenPieces + " ('+' at "
                + tenAt.ToString(CultureInfo.InvariantCulture) + ", sum "
                + PieceSum(tenPieces).ToString(CultureInfo.InvariantCulture)
                + ", region " + tenWide.ToString(CultureInfo.InvariantCulture) + ", as expected: " + tenRead
                + "), the P10-114 plant read one short per wide line past ten: " + plusShort + " (expected True"
                + "); colon-less keys P10-88 or later: " + string.Join(" | ", colonlessReal) + " (expected none), planted"
                + " P10-116 and P10-88. keys found: " + string.Join("/", colonlessPlanted) + " (expected True each), a"
                + " P10-87 one: " + string.Join(" | ", colonlessBelow) + " (expected none); phrases (old list, new list,"
                + " -5, 10): " + Figures(phrases116) + " (expected 0/1/0/1)");
            var p1080Ok = naiveOwnDiffers && hoistedOk && secondOk && oneFloorGate && abstractOk;
            selfTest.Add((p1080Ok ? "ok" : "FAIL") + " P10-80 the naive-end walker on this file: "
                + ownNaive.ToString(CultureInfo.InvariantCulture) + " bare Start calls, regex "
                + regexBare.ToString(CultureInfo.InvariantCulture)
                + " (expected to differ); LiteralSpans builds literalEnd ?? LiteralEnd "
                + delegateBuilt.ToString(CultureInfo.InvariantCulture)
                + " time, before its loop: " + hoistedOk
                + "; LiteralSpans calls passing a second argument outside the self-test: "
                + secondOutside.ToString(CultureInfo.InvariantCulture)
                + " (expected 0), inside it: " + secondInside.ToString(CultureInfo.InvariantCulture) + " (expected 1), planted: "
                + plantedSecond.Count.ToString(CultureInfo.InvariantCulture)
                + " (expected 1); floor gates: " + floorGates.ToString(CultureInfo.InvariantCulture)
                + " (expected 1); an abstract signature's MethodBody: "
                + abstractBody.Replace("\n", "\\n", StringComparison.Ordinal)
                + " (expected the signature and its ;), an absent one: \"" + absentBody + "\" (expected empty)");
            selfTest.Add((derivedOk && prefixOk ? "ok" : "FAIL")
                + " P10-74 the own-piece count is derived (the copy's caught literals less the message: "
                + derivedPieces.ToString(CultureInfo.InvariantCulture) + "; scanned in this file: "
                + scannedPieces.ToString(CultureInfo.InvariantCulture)
                + ", the new count when they differ; with one planted piece: derived "
                + extraDerived.ToString(CultureInfo.InvariantCulture) + ", scanned "
                + extraScanned.ToString(CultureInfo.InvariantCulture)
                + ", expected one more each) and the piece scan reads a $ or @ prefix (a verbatim \\ before a later call: "
                + prefixed.Count.ToString(CultureInfo.InvariantCulture)
                + " pieces, expected 0; without the @: " + unprefixed.Count.ToString(CultureInfo.InvariantCulture)
                + ", expected 1; verbatim piece: " + string.Join(" ; ", verbatimPiece)
                + "; raw piece: " + string.Join(" ; ", rawPiece) + "; P10-76: $@ and @$ verbatim \\ before a later call: "
                + string.Join(", ", interpolatedVerbatim)
                + " pieces, expected 0 each; $@ and @$ pieces: " + string.Join(" | ", interpolatedVerbatimPieces)
                + "; a char quote before a later call: " + charBeforeCall.Count.ToString(CultureInfo.InvariantCulture)
                + " pieces, expected 0; a char quote next to a piece: " + string.Join(" ; ", charBeforePiece) + ")");
            // P10-58: a killed child's stderr not read in time is the marker with no written char counted (the timeout
            // message then shows the marker alone, no char count); stderr read in time is returned as read.
            var notRead = KilledStderr(new TaskCompletionSource<(string Kept, long Chars, bool PairCut)>().Task, 50);
            var readInTime = KilledStderr(Task.FromResult(("trace", 5L, false)), 50);
            var markerOk = notRead.Text == StderrNotRead && notRead.Chars == 0
                && BoundedStderr(notRead.Text, notRead.Chars) == StderrNotRead
                && readInTime.Text == "trace" && readInTime.Chars == 5;
            selfTest.Add((markerOk ? "ok" : "FAIL") + " a killed child's unread stderr counts no written chars (not read: "
                + notRead.Text + " " + notRead.Chars.ToString(CultureInfo.InvariantCulture)
                + " chars; read in time: " + readInTime.Text + " " + readInTime.Chars.ToString(CultureInfo.InvariantCulture)
                + " chars)");
            var parityHead = "P10-48/P10-50/P10-52/P10-54/P10-56/P10-58 parity/Cli self-tests: "
                + "a missing Release Bim.Cli.dll fails the "
                + "precondition once and launches nothing; a planted send fails its parity case (L2 only launched, stderr "
                + "listed); a missing timeout-child Bim.Mcp.dll is one named precondition failure; Cli kills a child at its "
                + "timeout, its stdin release task ends with it and the message carries its stderr; one launcher (all start "
                + "forms); the L4 case's own label names its policy-file dependence (a plain L4 label reds); stderr bounded and "
                + "reported on a failed launch; release task cancelled after a normal exit; L4 isolated from a malformed policy "
                + "file"
                + "; P10-54: the planted and timeout runs carry the captured host trace text (COREHOST_TRACE), a target-typed "
                + "Process constructor counted, the copy time listed"
                + "; P10-56: stderr kept to StderrKeep chars with its full size stated, a using alias and a using static Start "
                + "counted, one isolated copy reused with its planted policy file removed, the environment an argument of Cli"
                + "; P10-58: the isolated copy removed in a finally (planted throw) and keyed by source dll, no lone high "
                + "surrogate at the kept cut, a method declaration named Start not counted, an unread killed stderr counts no "
                + "chars, no field or closure holds an environment (structural)"
                + "; P10-60: the bounded stderr keeps surrogate pairs whole, the planted-L2 kept length accepts a pair cut, a "
                + "ternary, ref or LINQ Start call counted, the shared isolated cache a using declaration (structural)"
                + "; P10-62: keep - 1 kept only after a recorded pair cut, nullable/generic/array/no-initializer plain "
                + "declarations of the shared cache red, parameter-list literals by CodeOf's grammar, a comparison a > Start "
                + "call counted"
                + "; P10-64: LiteralEnd's span equals CodeOf's on a sample of each literal kind, no real file's start count "
                + "moved by GenericClose (printed), a later using declarator passes and a later plain one reds"
                + "; P10-68: statement starts cached once per source, no literal holds a start pattern (planted message literal "
                + "caught), nested generic and interpolation-hole declarators"
                + "; P10-70: HoleCut reads interpolated braces by the C# rules (escaped {{ and }}, $$ raw runs, char braces in a "
                + "hole) and is reported by name, the literal guard covers a bare Start( literal under a using static of Process "
                + "and runs on every real file"
                + "; P10-72: a lone } outside a hole, $$ runs longer than n, single-$ raw and verbatim \"\" holes pinned, one "
                + "shared real-file floor, the guard copy's own literal pieces counted and pinned"
                + "; P10-74: $$ runs of 2n and a single-$ raw {{ pinned, the own-piece count derived with a planted extra piece, "
                + "the piece scan prefix-aware on verbatim and raw literals"
                + "; P10-76: $$ runs of 5 pinned, non-C# pins labelled, a floor on the own-piece count, one literal walker "
                + "shared by the guard and the piece scan, $@/@$ and char-quote prefix pieces"
                + "; P10-78: a walker-independent regex count with a planted naive-end walker, NonCSharp brace-rule scope and "
                + "unterminated pins, the floor line names the derived count,"
                + " an indent-free MethodBody, HoleCut and StatementStarts on LiteralSpans and BodyFollows parity"
                + "; P10-80: the naive-end walker pinned to differ on this file, LiteralSpans' end delegate built once, no "
                + "second LiteralSpans argument outside the self-test,"
                + " one floor gate, an abstract signature's MethodBody"
                + "; P10-82: planted in-loop and twice-built delegate bodies fail the hoisted pin, a planted second floor gate "
                + "fails the one-gate condition"
                + "; P10-84: one floor-gate condition for the real file and the plant, the hoisted pin on while/foreach loop "
                + "forms (planted)"
                + "; P10-86: a do-loop plant, the hoisted pin outside comments and literals (planted), the floor count from the "
                + "one-gate condition, a foreach plant with no assigned iteration variable"
                + "; P10-88: the delegate text in a literal and a loop in an interpolation hole (planted), every plant derived "
                + "once and read alike on LF and CRLF copies, the plant comment wording"
                + "; P10-90: the p1080Ok spacing and walker-step wording pinned, the plant duplication and the CRLF plants' "
                + "mixed line ends stated and planted"
                + "; P10-92: one OneDerivation comparison for the one-derivation pin and the drift plant"
                + " (always-true planted), the walker-step wording counted in the P10-88 plant comment only"
                + " (moved copy planted),"
                + " plant names reversed with their plants read right (planted)"
                + "; P10-94: PlantComment bounded at the next keyed comment (planted), one anchor line (planted twice),"
                + " plant inserts derived from the plant texts (renamed plant planted)"
                + "; P10-96: the reversed-plant wording pinned, the non-inserting plant names compared exactly (swapped"
                + " names planted), PlantInserts' line-end reading stated (a no-line-end insert planted)"
                + "; P10-98: the P10-92 variables renamed, the non-inserting names derived from the plant texts (a new plant"
                + " planted), the reversed-plant wording pinned per location (moved copy planted), InsertsDerived on the real"
                + " names once, the swap plant on no fixed index, a chained no-line-end plant"
                + "; P10-100: the non-inserting count derived (grown plant lists planted), ExpectedNonInserting read"
                + " on its own (lone-CR drift planted), the P10-96 comment free of fixed plant names, the alias limit"
                + " stated, P10-98/P10-100 lines at most 130 columns"
                + "; P10-102: the P10-90 comment free of fixed plant names, ExpectedNonInserting evaluated once in"
                + " NonInsertingCounted, loopBuilt a one-line key, the P10-92 insertsFromTexts/p1092Ok lines wrapped,"
                + " the lone-CR anchor once in its plant"
                + "; P10-104: the P10-92 block and keysOneLine at most 130 columns, a second ExpectedNonInserting call"
                + " planted in NonInsertingCounted (the alias limit stated and planted), no fixed plant name in the"
                + " P10-88..P10-100 comments (stale names planted)"
                + "; P10-106: the P10-74, P10-80 and P10-82..P10-90 self-test statements and the Check statement at"
                + " most 130 columns (a wide line planted), StaleNames on keys past P10-100 and colon-less keys (planted),"
                + " the planted alias reading kept pinned"
                + "; P10-108: the P10-106 width plant a true 131-column line (a 130-column one moves nothing), the"
                + " P10-80..P10-90 lines at most 130 columns, the P10-70/P10-72/P10-76/P10-78 wide self-test lines pinned"
                + " exceptions, StatementLines' end at a middle line ending in \");\" stated and planted, keys written"
                + " P10-NN- and P10-NN. read by StaleNames (planted)"
                + "; P10-110: a P10-80..P10-90 prose line inside a keyed run read as text (planted, the space-key"
                + " reading stated and planted), the P10-68, P10-58 marker and P10-48 root blocks at most 130 columns,"
                + " the P10-48..P10-64 wide lines a pinned count, the P10-72 floor/pieces and P10-78"
                + " unterminated/body/loops statements wrapped out of the exception list, their labels one literal each"
                + " (split planted)"
                + "; P10-112: the P10-48..P10-64 wide lines pinned per statement (a moved wide line planted), a prose"
                + " line opening P10-NN and a word with no colon read as text by StaleNames (the real P10-64 line and a"
                + " P10-80 line planted), the P10-78 independent statement wrapped out of the exception list"
                + "; P10-114: the P10-70 hole statement wrapped out of the exception list, a colon-less key opening a"
                + " word read as text (planted, stated), the legacyPieces re-pin rule stated and a '+' piece planted, the"
                + " P10-110 comment lines after its P10-48 prose line read by StaleNames (planted)"
                + "; P10-116: the P10-76 floor-and-walker statement wrapped out of the exception list, a '+' piece"
                + " read as 10 in the sum (a planted ten-line piece reads its real width), keys P10-88 or later carry"
                + " a colon (colon-less keys planted), the P10-112 exception list and '+' wording current"
                + "; P10-118: the P10-116 CI runs cited, ColonlessKeys' reach on ranges and lists stated (planted), the"
                + " P10-112 comment reflowed, the P10-110 stay-listed wording gone, the failing self-test lines first in"
                + " this message (a planted FAIL line inside its first 200 characters)"
                + "; P10-120: the P10-118 CI runs cited, the annotation-limit wording measured (4096 cut, 3500 tail),"
                + " the failing line's start derived, parityHead's keys and the wrapped-since lines pinned, the P10-46"
                + " listings' order stated and their messages bounded, the P10-112 comment at most 130 columns"
                + " (a planted 131-column line)"
                + "; P10-122: the P10-120 CI runs cited, the P10-118/P10-120 comments and the P10-46 block at most 120"
                + " columns (planted), the derived start pinned to failStart, p10120Ok's repeated terms dropped, the"
                + " verify.ps1 tail wording read from the script"
                + "; P10-124: the P10-122 CI runs cited, the FailingFirst wording pinned (the old one gone), KeyedWide's"
                + " colon-key and comment-only reading stated (a colon-less key planted), the P10-46 and P10-116"
                + " comments at most 120 columns (a P10-118-run and a 120-column plant), derivedNow re-read on the"
                + " moved copy, the P10-46 tail's to-end-of-file scope named | ";
            // P10-118: FailingFirst builds the Check message below: the FAIL self-test lines first ("failing first: ",
            // then those lines), then parityHead (what the statement checks), then the ok lines; with no FAIL line the
            // message is parityHead and the lines in their order, as before. Planted: the self-test lines read ok,
            // their middle one FAIL, through the Check prefix and FailingFirst: that line starts at the prefix length
            // plus that of "failing first: " (derived, 54 now), so its first 100 characters sit inside the message's
            // first 200, before parityHead and every ok line; read all ok, the lines leave the message as before.
            // P10-120: a failed run shows two error annotations (measured; red 48182020970 showed both, its
            // 647-character probe message whole in the first and the stack trace ending the second): "mcp-contract"
            // carries this message cut to its first 4096 characters (the P10-116 attempt run 48078174368 kept 4096 of
            // about 20,000, its FAIL line cut out); "verify mcp-contract" carries the last 3500 characters of the tail
            // that scripts/verify.ps1 builds as the last 15 lines of the failing gate's evidence log joined with ' | '.
            static string FailingFirst(string ffHead, IReadOnlyList<string> ffLines)
            {
                var ffFailing = ffLines.Where(ffLine => ffLine.StartsWith("FAIL ", StringComparison.Ordinal)).ToList();
                var ffPassing = ffLines.Where(ffLine => !ffLine.StartsWith("FAIL ", StringComparison.Ordinal));
                return (ffFailing.Count == 0 ? "" : "failing first: " + string.Join(" ; ", ffFailing) + " | ") + ffHead
                    + string.Join(" ; ", ffPassing);
            }
            var runsCited = new[]
            {
                Phrase("red 4807583" + "0312"), Phrase("attempt 4807817" + "4368"), Phrase("green 4808634" + "7509"),
            };
            var reachLines = new[] { "// P10-88..P10-90 the " + "planted range", "// P10-90/P10-92 the " + "planted list" };
            var reachFound = reachLines.Select(reachLine => KeyPlant(reachLine).SequenceEqual(new[] { reachLine })).ToArray();
            var reachStated = Phrase("a range opening P10-88.. and a list " + "opening P10-90/P10-92 included") == 1;
            var reflowShort = ownSource.Split('\n').Count(reflowLine => reflowLine.TrimEnd('\r')
                .EndsWith("Since P10-116 the " + "P10-108", StringComparison.Ordinal));
            var stayListed = Phrase("statements stay " + "listed");
            const string parityPrefix = "P10-40 nested repeated " + "params members: ";
            var prefixWired = Phrase("check(condition, \"" + parityPrefix + "\" + name)") == 1
                && Phrase("FailingFirst(parityHead, " + "selfTest)") == 1;
            var okLines = selfTest.Select(okLine => okLine.StartsWith("FAIL ", StringComparison.Ordinal)
                ? "ok " + okLine[5..] : okLine).ToList();
            var failAt = okLines.Count / 2;
            var failLine = "FAIL " + okLines[failAt][3..];
            var failLines = okLines.Select((failCopy, copyAt) => copyAt == failAt ? failLine : failCopy).ToList();
            var failMessage = parityPrefix + FailingFirst(parityHead, failLines);
            var failIndex = failMessage.IndexOf(failLine, StringComparison.Ordinal);
            var headAt = failMessage.IndexOf(parityHead, StringComparison.Ordinal);
            var failStart = parityPrefix.Length + "failing first: ".Length;
            var failFirst = okLines.All(allOk => allOk.StartsWith("ok ", StringComparison.Ordinal)) && failIndex >= 0
                && failIndex == failStart && failStart + 100 <= 200 && Occurrences(failMessage, failLine) == 1
                && headAt > failIndex
                && failLines.Where(passLine => passLine != failLine)
                    .All(passLine => failMessage.IndexOf(passLine, headAt, StringComparison.Ordinal) > headAt);
            var okSame = FailingFirst(parityHead, okLines) == parityHead + string.Join(" ; ", okLines);
            var p10118Ok = runsCited.All(runCount => runCount == 1) && reachFound.All(reachRight => reachRight)
                && reachStated && reflowShort == 0 && stayListed == 0 && prefixWired && failFirst && okSame
                && realStale.Count == 0 && colonlessReal.Count == 0;
            selfTest.Add((p10118Ok ? "ok" : "FAIL") + " P10-118 the P10-116 runs cited (red, attempt, green): "
                + Figures(runsCited) + " (expected 1 each); a planted range and list key found by ColonlessKeys: "
                + string.Join("/", reachFound) + " (expected True each, the reach stated: " + reachStated + "); lines"
                + " ending \"Since P10-116 the " + "P10-108\": " + reflowShort.ToString(CultureInfo.InvariantCulture)
                + " (expected 0); \"statements stay " + "listed\": " + stayListed.ToString(CultureInfo.InvariantCulture)
                + " (expected 0); the Check prefix and FailingFirst wired: " + prefixWired + " (expected True); a"
                + " planted FAIL line (of " + okLines.Count.ToString(CultureInfo.InvariantCulture) + ", at "
                + failAt.ToString(CultureInfo.InvariantCulture) + ") at character "
                + failIndex.ToString(CultureInfo.InvariantCulture) + " (expected the prefix and lead length "
                + failStart.ToString(CultureInfo.InvariantCulture) + ") of the message, before parityHead (at "
                + headAt.ToString(CultureInfo.InvariantCulture) + ") and the ok lines: " + failFirst
                + " (expected True, its first 100 characters inside 200); no FAIL line, the message as before: " + okSame
                + " (expected True)");
            // P10-120: the P10-118 CI runs: red 48182020970 and green 48184323918 (pinned).
            // P10-120: pinned: the annotation-limit wording above and the derived start of the failing line,
            // parityHead's opening, its "; P10-NN: " keys (P10-54..P10-64, then P10-68..P10-122) and its
            // last entry, and the "wrapped since:" history lines of the P10-108 and P10-110 comments (each one line,
            // found once). The comment keyed P10-112 (from its first line to WidePieces) holds no line over 130
            // columns; planted: a 131-column line in it is counted.
            var runs118 = Phrase("red 48182020970 " + "and green 48184323918");
            var limitWords = new[]
            {
                Phrase("this message cut to its first " + "4096 characters"),
                Phrase("the last 3500 " + "characters of the tail"), Phrase("red 48182020970 showed " + "both"),
                Phrase("plus that of \"failing " + "first: \" (derived"),
            };
            var headKeys = System.Text.RegularExpressions.Regex.Matches(parityHead, @"; P10-(\d+): ")
                .Select(headKey => int.Parse(headKey.Groups[1].Value, CultureInfo.InvariantCulture)).ToArray();
            var keysExpected = Enumerable.Range(27, 36).Select(keyHalf => keyHalf * 2)
                .Where(keyNumber => keyNumber != 66).ToArray();
            var headWords = parityHead.StartsWith("P10-48/P10-50/P10-52/P10-54/P10-56/P10-58 parity/Cli self-tests: a"
                    + " missing Release Bim.Cli.dll fails the precondition once", StringComparison.Ordinal)
                && parityHead.Contains("; P10-118: the P10-116 CI runs cited", StringComparison.Ordinal)
                && parityHead.Contains("; P10-120: the P10-118 CI runs cited", StringComparison.Ordinal)
                && parityHead.EndsWith(" the P10-46 tail's to-end-of-file scope named | ", StringComparison.Ordinal);
            var sinceLines = new[]
            {
                Phrase("// wrapped since: by P10-110 the P10-72 floor " + "and pieces and the P10-78 unterminated, body"),
                Phrase("// statements, by P10-112 the P10-78 independent one, " + "by P10-114 the P10-70 hole one and by"),
                Phrase("// P10-76 floor-and-walker one (the list now holds " + "the P10-70 guard-scope statement alone)."),
                Phrase("listed then (wrapped since: P10-112 the P10-78 " + "independent one, P10-114 the hole"),
                Phrase("// one, P10-116 the floor-and-walker " + "one). Each wrapped"),
            };
            var from112 = "\n            // P10-112: the P10-48..P10-64 wide lines " + "are pinned per statement";
            var to112 = "\n            string Wide" + "Pieces(string piecesSource)";
            var anchor112 = "reads that region (the last " + "segmentEnds pair)";
            var block112 = Segment(ownSource, from112, to112);
            var found112 = Occurrences(ownSource, from112) == 1 && Occurrences(ownSource, to112) == 1
                && Occurrences(ownSource, anchor112) == 1 && block112.Contains(anchor112, StringComparison.Ordinal);
            var wide112 = WideIn(block112);
            var planted112 = WideIn(Segment(AfterFirstLine(ownSource, anchor112, widePlantLine), from112, to112));
            var listingStated = Phrase("first by construction, not " + "through FailingFirst");
            var measuredFirst = selfMeasured.Count == 2 && selfMeasured[0].StartsWith("FAIL ", StringComparison.Ordinal);
            var p10120Ok = runs118 == 1 && limitWords.All(limitCount => limitCount == 1)
                && headKeys.SequenceEqual(keysExpected) && headWords && sinceLines.All(sinceCount => sinceCount == 1)
                && found112 && wide112 == 0 && planted112 == 1 && listingStated == 1 && measuredFirst;
            selfTest.Add((p10120Ok ? "ok" : "FAIL") + " P10-120 the P10-118 runs cited (red and green): "
                + runs118.ToString(CultureInfo.InvariantCulture) + " (expected 1); the annotation-limit wording (4096 cut,"
                + " 3500 tail, red run, derived start): " + Figures(limitWords) + " (expected 1 each); parityHead's keys: "
                + Figures(headKeys) + " (expected " + Figures(keysExpected) + "), its wording pinned: " + headWords
                + " (expected True); the wrapped-since lines: " + Figures(sinceLines) + " (expected 1 each); P10-112"
                + " comment lines over 130 columns (found: " + found112 + "): "
                + wide112.ToString(CultureInfo.InvariantCulture) + " (expected 0), planted: "
                + planted112.ToString(CultureInfo.InvariantCulture) + " (expected 1); the P10-46 order stated: "
                + listingStated.ToString(CultureInfo.InvariantCulture) + " (expected 1), the planted FAIL case first: "
                + measuredFirst + " (expected True)");
            // P10-122: the P10-120 CI runs: red 48232378793 and green 48234532732 (pinned).
            // P10-122: pinned: the comment runs keyed P10-118 or P10-120 hold no line over 120 columns (KeyedWide; a
            // planted 121-column line counted); the derived start of the failing line is the text built from failStart
            // (a moved figure planted); the P10-46 block, from its RunCases listing comment to the end of this file,
            // holds no line over 120 columns (a planted 121-column line counted); p10120Ok no longer repeats the
            // realStale/colonlessReal terms p10118Ok holds; the annotation-tail wording is read against
            // scripts/verify.ps1 itself (its -Tail 15, ' | ' join and 3500 cut).
            // P10-124: stated: KeyedWide opens a run only at a comment line keyed "// P10-", a number and a colon, and
            // reads comment lines only (a code or blank line ends the run). A comment line keyed with no colon is read
            // as part of the run before it, so the pin rests on ColonlessKeys finding none (keys P10-88 or later; a key
            // below that, the P10-46 one included, is outside its reach). Planted: a 121-column line after a colon-less
            // key in a P10-118 run is counted there, and ColonlessKeys finds that key.
            static int KeyedWide(string kwSource, int[] kwKeys, int kwLimit)
            {
                var kwCount = 0;
                var kwRun = false;
                foreach (var kwLine in kwSource.Split('\n'))
                {
                    var kwText = kwLine.TrimEnd('\r');
                    var kwTrim = kwText.TrimStart();
                    if (!kwTrim.StartsWith("//", StringComparison.Ordinal))
                    {
                        kwRun = false;
                        continue;
                    }
                    var kwMatch = System.Text.RegularExpressions.Regex.Match(kwTrim, @"^// P10-(\d+):");
                    if (kwMatch.Success)
                        kwRun = kwKeys.Contains(int.Parse(kwMatch.Groups[1].Value, CultureInfo.InvariantCulture));
                    if (kwRun && kwText.Length > kwLimit) kwCount++;
                }
                return kwCount;
            }
            int Over120(string overText) => overText.Split('\n').Count(overLine => overLine.TrimEnd('\r').Length > 120);
            var runs120 = Phrase("red 48232378793 " + "and green 48234532732");
            var comments118Keys = new[] { 118, 120 };
            var comments118Wide = KeyedWide(ownSource, comments118Keys, 120);
            var comments118Anchor = "// P10-120: the P10-118 CI runs: " + "red";
            var plant121Comment = new string(' ', 12) + "// " + new string('w', 106);
            var comments118Planted = KeyedWide(AfterFirstLine(ownSource, comments118Anchor, plant121Comment),
                comments118Keys, 120);
            var derivedFigure = "(derived" + ", " + failStart.ToString(CultureInfo.InvariantCulture) + " now)";
            bool DerivedNowIn(string nowSource) => Occurrences(nowSource, derivedFigure) == 1
                && Occurrences(nowSource, "(derived" + ", ") == 1;
            var derivedNow = DerivedNowIn(ownSource);
            var movedFigure = "(derived" + ", " + (failStart + 1).ToString(CultureInfo.InvariantCulture) + " now)";
            var figureMovedSource = ownSource.Replace(derivedFigure, movedFigure, StringComparison.Ordinal);
            var derivedMoved = DerivedNowIn(figureMovedSource);
            var figureMoved = Occurrences(figureMovedSource, movedFigure) == 1;
            var from46 = "\n            // P10-46: the RunCases " + "listing";
            // P10-124: the P10-46 tail pin (FromKey) reads from the RunCases listing comment to the end of this file,
            // not to the end of the P10-46 block: a line added anywhere after that comment is held to 120 columns.
            string FromKey(string keySource)
            {
                var keyFrom = keySource.IndexOf(from46, StringComparison.Ordinal);
                return keyFrom < 0 ? "" : keySource[keyFrom..];
            }
            var anchor46 = "// P10-46: the P10-40 cases count sends " + "per case";
            var found46 = Occurrences(ownSource, from46) == 1 && Occurrences(ownSource, anchor46) == 1
                && FromKey(ownSource).Contains(anchor46, StringComparison.Ordinal);
            var wide46 = Over120(FromKey(ownSource));
            var plant121Code = new string(' ', 16) + "+ " + new string('w', 103);
            var planted46 = Over120(FromKey(AfterFirstLine(ownSource, anchor46, plant121Code)));
            var statement120 = Segment(ownSource, "var p10120" + "Ok = ", "selfTest.Add((p10120" + "Ok ?");
            var termsDropped = statement120.Length > 0 && !statement120.Contains("realStale", StringComparison.Ordinal)
                && !statement120.Contains("colonlessReal", StringComparison.Ordinal);
            var verifyText = File.ReadAllText(Path.Combine(root, "scripts", "verify.ps1"));
            var verifyTail = verifyText.Contains("-Tail 15) -join ' | ')", StringComparison.Ordinal)
                && verifyText.Contains("$tail.Length -gt 3500", StringComparison.Ordinal);
            var tailWords = Phrase("the last 15 lines of the failing gate's evidence log " + "joined with ' | '");
            var tailOld = Phrase("the failing gate's last 15 " + "log lines");
            var p10122Ok = runs120 == 1 && comments118Wide == 0 && comments118Planted == 1 && derivedNow
                && !derivedMoved && figureMoved && found46 && wide46 == 0 && planted46 == 1 && termsDropped
                && verifyTail && tailWords == 1 && tailOld == 0;
            selfTest.Add((p10122Ok ? "ok" : "FAIL") + " P10-122 the P10-120 runs cited (red and green): "
                + runs120.ToString(CultureInfo.InvariantCulture) + " (expected 1); P10-118/P10-120 comment lines over"
                + " 120 columns: " + comments118Wide.ToString(CultureInfo.InvariantCulture) + " (expected 0), planted: "
                + comments118Planted.ToString(CultureInfo.InvariantCulture) + " (expected 1); the derived start "
                + derivedFigure + " once: " + derivedNow + " (expected True), re-read on a moved-figure copy: "
                + derivedMoved + " (expected False, moved: " + figureMoved + "); P10-46 block lines over 120"
                + " columns (found: " + found46 + "): " + wide46.ToString(CultureInfo.InvariantCulture)
                + " (expected 0), planted: " + planted46.ToString(CultureInfo.InvariantCulture) + " (expected 1);"
                + " p10120Ok free of the P10-118 terms: " + termsDropped + " (expected True); verify.ps1's 15-line"
                + " tail, join and 3500 cut: " + verifyTail + " (expected True), worded (new/old): "
                + tailWords.ToString(CultureInfo.InvariantCulture) + "/"
                + tailOld.ToString(CultureInfo.InvariantCulture) + " (expected 1/0)");
            // P10-124: the P10-122 CI runs: red 48318018959 and green 48321418146 (pinned).
            // P10-124: pinned: the P10-118 FailingFirst wording ("read all ok" as written there; the older wording
            // gone); KeyedWide's reading (stated above it); the comment runs keyed P10-46, P10-116 and each even key
            // from P10-118 to P10-124 hold no line over 120 columns (a 121-column line planted in a P10-118 run
            // counted, a 120-column one there not, and the same for the P10-46 tail); the moved-figure copy is read
            // with the derivedNow test itself (DerivedNowIn), which it fails.
            var runs122 = Phrase("red 48318018959 " + "and green 48321418146");
            var failingWords = Phrase("read all ok, the lines leave the message " + "as before");
            var failingOld = Phrase("give parityHead and the lines " + "unchanged");
            var keyedStated = Phrase("opens a run only at a comment line " + "keyed") == 1
                && Phrase("the pin rests on ColonlessKeys " + "finding none") == 1;
            var keys124 = new[] { 46, 116, 118, 120, 122, 124 };
            var keyedWide124 = KeyedWide(ownSource, keys124, 120);
            var anchor118Run = "// P10-118: ColonlessKeys' " + "reach";
            var plant120Comment = new string(' ', 12) + "// " + new string('w', 105);
            var run118Planted = KeyedWide(AfterFirstLine(ownSource, anchor118Run, plant121Comment), keys124, 120);
            var run118Boundary = KeyedWide(AfterFirstLine(ownSource, anchor118Run, plant120Comment), keys124, 120);
            var colonlessKey = "// P10-119 the " + "planted key";
            var colonlessSource = AfterFirstLine(ownSource, anchor118Run,
                new string(' ', 12) + colonlessKey + "\n" + plant121Comment);
            var colonlessCounted = KeyedWide(colonlessSource, keys124, 120);
            var colonlessFound = ColonlessKeys(colonlessSource).SequenceEqual(new[] { colonlessKey });
            var plant120Code = new string(' ', 16) + "+ " + new string('w', 102);
            var boundary46 = Over120(FromKey(AfterFirstLine(ownSource, anchor46, plant120Code)));
            var scopeNamed = Phrase("reads from the RunCases listing comment to the end of this " + "file");
            var p10124Ok = runs122 == 1 && failingWords == 1 && failingOld == 0 && keyedStated && keyedWide124 == 0
                && Occurrences(ownSource, anchor118Run) == 1 && run118Planted == 1 && run118Boundary == 0
                && colonlessCounted == 1 && colonlessFound && boundary46 == 0 && scopeNamed == 1;
            selfTest.Add((p10124Ok ? "ok" : "FAIL") + " P10-124 the P10-122 runs cited (red and green): "
                + runs122.ToString(CultureInfo.InvariantCulture) + " (expected 1); the FailingFirst wording (new/old): "
                + failingWords.ToString(CultureInfo.InvariantCulture) + "/"
                + failingOld.ToString(CultureInfo.InvariantCulture) + " (expected 1/0); KeyedWide's reading stated: "
                + keyedStated + " (expected True); comment lines keyed " + Figures(keys124) + " over 120 columns: "
                + keyedWide124.ToString(CultureInfo.InvariantCulture) + " (expected 0), a 121-column line planted in"
                + " a P10-118 run: " + run118Planted.ToString(CultureInfo.InvariantCulture) + " (expected 1), a"
                + " 120-column one: " + run118Boundary.ToString(CultureInfo.InvariantCulture) + " (expected 0), a"
                + " 121-column one after a colon-less key: " + colonlessCounted.ToString(CultureInfo.InvariantCulture)
                + " (expected 1, the key found by ColonlessKeys: " + colonlessFound + "); a 120-column line planted"
                + " in the P10-46 tail: " + boundary46.ToString(CultureInfo.InvariantCulture) + " (expected 0); the"
                + " tail's to-end-of-file scope named: " + scopeNamed.ToString(CultureInfo.InvariantCulture)
                + " (expected 1)");
            Check(missingOk && plantedOk && absentTimeoutOk && timeoutRun.Ok && oneLauncher && formsOk && l4Named && boundOk
                    && failedOk && normalOk && malformedOk && noCapturedEnvironment && keepOk
                    && lifetimeOk && cutOk && markerOk && boundPairOk && keptHeadOk && usingPinOk && spansOk && realStartsOk
                    && cacheOk && literalGuardOk && holeOk && guardScopeOk && floorOk && piecesOk && derivedOk && prefixOk
                    && piecesFloorOk && walkerOk
                    && independentOk && bodyOk && loopsOk && unterminatedOk && p1080Ok && p1082Ok && p1084Ok && p1086Ok && p1088Ok
                    && p1090Ok && p1092Ok
                    && p1094Ok && p1096Ok && p1098Ok && p10100Ok && p10102Ok && p10104Ok && p10106Ok
                    && p10108Ok && p10110Ok && p10112Ok && p10114Ok && p10116Ok && p10118Ok && p10120Ok && p10122Ok
                    && p10124Ok,
                FailingFirst(parityHead, selfTest));
            // P10-48: the repository root comes from Program.cs FindRoot (root), not a second walk in this file.
            Check(!ownSource.Contains("AppContext." + "BaseDirectory", StringComparison.Ordinal),
                "one repository-root walk: RepeatedEnvelopeKeyTests.cs takes root from tests/mcp/Program.cs FindRoot,"
                + " no walk of its own");

            // P10-46: the RunCases listing (own-counter self-test above) names every case, the passing one too.
            // P10-120: stated: this listing and the per-case send count below list two cases each, the planted sending
            // case (S1, the expected FAIL line) first by construction, not through FailingFirst; each message is held
            // to 4000 characters, inside the 4096 the first annotation keeps (its Check fails past them).
            var measuredMessage = "RunCases lists every case's response and send count, ok and FAIL alike | "
                + string.Join(" ; ", selfMeasured);
            Check(selfMeasured.Count == 2
                    && selfMeasured[0].StartsWith("FAIL S1 planted send (sends 1) => ", StringComparison.Ordinal)
                    && selfMeasured[1].StartsWith("ok S2 after it (sends 0) => ", StringComparison.Ordinal)
                    && measuredMessage.Length <= 4000,
                "measured listing (" + measuredMessage.Length.ToString(CultureInfo.InvariantCulture)
                + " characters, at most 4000): " + measuredMessage);

            // P10-46: the P10-40 cases count sends per case. Self-test on that server: a send planted before the cases
            // fails none; a case that sends when it expects none fails alone, and the listing names both cases.
            sends++;
            var nestedSelf = new List<string>();
            var nestedSelfFailing = RunNested(new (string, string, string)[]
            {
                ("S1 planted send", Revit("94", """{"category":"OST_Walls"}"""),
                    ToolText("94", RevitFailure("no_response", "pipe_name", "pipe closed without a response line"),
                        true)),
                ("S2 after it", Request("95", "ping", "{}"), Ping("95")),
            }, nestedSelf);
            var nestedMessage = "a send before the cases fails none, a sending case fails alone, every case listed"
                + " | failing: "
                + string.Join(", ", nestedSelfFailing) + " | " + string.Join(" ; ", nestedSelf);
            Check(nestedSelfFailing.Count == 1 && nestedSelfFailing[0] == "S1 planted send" && nestedSelf.Count == 2
                    && nestedSelf[0].StartsWith("FAIL S1 planted send (sends 1) => ", StringComparison.Ordinal)
                    && nestedSelf[1].StartsWith("ok S2 after it (sends 0) => ", StringComparison.Ordinal)
                    && nestedMessage.Length <= 4000,
                "P10-40 per-case send count (" + nestedMessage.Length.ToString(CultureInfo.InvariantCulture)
                + " characters, at most 4000): " + nestedMessage);
        }
    }
}
