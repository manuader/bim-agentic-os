using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Bim.Core;

// P5-82 `skill-qa project.json [--skills dir] [--pack id]... --bcf out.bcfzip|out.bcf --bcf-timestamp yyyy-MM-ddTHH:mm:ssZ`:
// the QA findings (failing and not-evaluable checks) written as a new BCF 3.0 archive by the P10-02 library. Oracles,
// all against real Release CLI processes:
//   1. Failing fixture with --bcf: exit 1 (P5-81's meaning kept) and the archive is still written; stdout is the run
//      without --bcf with exactly ,"bcf":<path as given>,"bcf_topics":N,"bcf_sha256":<upper hex of the file> appended;
//      N = findings + not_evaluable.
//   2. The archive opened with System.IO.Compression: bcf.version, extensions.xml, project.bcfp, one markup.bcf per
//      topic; each topic's Guid is BcfExport.TopicGuid(BcfExport.DeriveGuid("skill-qa-finding", rule + "|" + element)),
//      its Label the qualified rule id, its Priority the rule severity (Error/Warning/Info), its Title
//      "<rule> failed on <kind> <element>" (finding) or "<rule> not evaluable on <kind> <element>", and its viewpoint
//      selects exactly the element (IfcGuid = BcfExport.ToIfcGuid(element)); a finding's Description holds its message.
//   3. Determinism: a second run to another path gives identical bytes (sha256 compared); another timestamp changes them;
//      CreationDate is the timestamp.
//   4. A passing run with not-evaluable entries (clean fixture) exits 0 and writes them; an empty project writes a valid
//      archive with zero topics (the three header entries only), bcf_topics 0, exit 0.
//   5. Usage refusals (skill_qa_usage with the new usage detail, no file): --bcf alone, --bcf-timestamp alone, either
//      option twice, a valueless or empty --bcf, a timestamp with an offset, an impossible date, a year outside 1980..2107.
//   6. Output path refusals before the project is read (the project path is missing, yet the bcf code wins), no file
//      written: an existing file (bytes unchanged) or directory → skill_qa_bcf_exists; a .zip →
//      skill_qa_bcf_invalid detail output_extension_unsupported; a missing parent → output_directory_not_found.
//   7. A project refusal with --bcf (skill_qa_project_invalid) writes no file.
static class SkillQaBcfTests
{
    const string ElementPack = "bim.qa.element-basics";
    const string Stamp = "2026-01-02T03:04:05Z";
    const string Usage = "usage: skill-qa project.json [--skills skills-directory] [--pack id]... [--bcf out.bcfzip|out.bcf --bcf-timestamp yyyy-MM-ddTHH:mm:ssZ]";
    static readonly Provenance Origin = new("skill-qa-bcf-tests", "unit");
    static readonly Guid LevelId = Guid.Parse("00000000-0000-4000-8000-000000000b01");
    static readonly Guid WallId = Guid.Parse("00000000-0000-4000-8000-000000000b10");
    static readonly Guid Wall2Id = Guid.Parse("00000000-0000-4000-8000-000000000b11");
    static readonly Guid DoorId = Guid.Parse("00000000-0000-4000-8000-000000000b20");
    static readonly Guid WindowId = Guid.Parse("00000000-0000-4000-8000-000000000b30");
    static readonly Guid SpaceId = Guid.Parse("00000000-0000-4000-8000-000000000b40");

    static Element Level() => new(LevelId, "level", new[] { 0.0 }, Array.Empty<Guid>(), Origin);
    static Element Wall(Guid id, double ax, double ay, double bx, double by, double thickness) =>
        new(id, "wall", new[] { ax, ay, bx, by, 2.7, thickness }, new[] { LevelId }, Origin);
    static Element Opening(string kind, Guid id, double ax, double bx, double sill, double height) =>
        new(id, kind, new[] { ax, 0, bx, 0, sill, height }, new[] { LevelId, WallId }, Origin);
    static Element Space() => new(SpaceId, "space", new[] { 0.1, 0.1, 3.8, 3.8 }, new[] { LevelId, WallId, Wall2Id }, Origin);
    static Project Model(params Element[] elements) => new(Guid.Parse("00000000-0000-4000-8000-000000000bff"), 0, elements);

    static Project Clean() => Model(Level(), Wall(WallId, 0, 0, 4, 0, 0.2), Wall(Wall2Id, 0, 0, 0, 4, 0.2),
        Opening("door", DoorId, 0.5, 1.4, 0, 2.1), Opening("window", WindowId, 2, 3.2, 0.9, 1.2), Space());
    static Project Failing() => Model(Level(), Wall(WallId, 0, 0, 4, 0, 0.05), Wall(Wall2Id, 0, 0, 0, 4, 0.2),
        Opening("door", DoorId, 0.5, 0.9, 0, 2.1), Opening("window", WindowId, 2, 3.2, 0.9, 1.2));

    public static void Run(string root, string work, string dotnet, string cliDll, Action<bool, string, string> check)
    {
        var scratch = Path.Combine(work, "skill-qa-bcf");
        Directory.CreateDirectory(scratch);
        var outputs = Path.Combine(scratch, "out");
        Directory.CreateDirectory(outputs);
        void Check(bool condition, string name, string detail = "") => check(condition, "skill-qa --bcf: " + name, detail);

        (int Exit, string Out, string Err) Cli(params string[] arguments)
        {
            var start = new ProcessStartInfo(dotnet) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = new UTF8Encoding(false) };
            start.ArgumentList.Add(cliDll);
            start.ArgumentList.Add("skill-qa");
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("CLI process did not start: " + dotnet);
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(120000)) { process.Kill(true); return (-1, "<timed out>", ""); }
            process.WaitForExit();
            var text = stdout.Result;
            if (text.EndsWith('\n')) text = text[..^1];
            if (text.EndsWith('\r')) text = text[..^1];
            return (process.ExitCode, text, stderr.Result.ReplaceLineEndings(" ").Trim());
        }
        static string D((int Exit, string Out, string Err) r) => "exit " + r.Exit.ToString(CultureInfo.InvariantCulture) + " " + (r.Out.Length > 1500 ? r.Out[..1500] + "..." : r.Out) + (r.Err.Length > 0 ? " stderr " + r.Err : "");
        static JsonObject? Parse(string line)
        {
            try { return JsonNode.Parse(line) as JsonObject; }
            catch (JsonException) { return null; }
        }
        string Write(string name, Project project) { var path = Path.Combine(scratch, name); File.WriteAllText(path, JsonSerializer.Serialize(project)); return path; }
        static string Sha(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
        static string Appended(string baseLine, string output, int topics, string sha) =>
            baseLine[..^1] + ",\"bcf\":" + JsonSerializer.Serialize(output) + ",\"bcf_topics\":" + topics.ToString(CultureInfo.InvariantCulture) + ",\"bcf_sha256\":\"" + sha + "\"}";

        var clean = Write("clean.json", Clean());
        var failing = Write("failing.json", Failing());
        var empty = Write("empty.json", Model());

        // ---- 1. failing fixture: the archive is written, exit 1 kept, stdout = base + three members ----
        var baseRun = Cli(failing);
        var baseTop = Parse(baseRun.Out);
        var failOut = Path.Combine(outputs, "failing.bcfzip");
        var failRun = Cli(failing, "--bcf", failOut, "--bcf-timestamp", Stamp);
        Check(baseRun.Exit == 1 && baseTop?["findings"] is JsonArray, "the failing fixture fails without --bcf (exit 1)", D(baseRun));
        Check(failRun.Exit == 1 && File.Exists(failOut), "with --bcf the failing run still exits 1 and writes the archive", D(failRun));
        if (baseTop?["findings"] is not JsonArray findings || baseTop["not_evaluable"] is not JsonArray open || !File.Exists(failOut)) return;
        var failBytes = File.ReadAllBytes(failOut);
        var expectedTopics = findings.Count + open.Count;
        Check(findings.Count >= 2, "the failing fixture has at least two findings", D(baseRun));
        Check(failRun.Out == Appended(baseRun.Out, failOut, expectedTopics, Sha(failBytes)),
            "stdout is the run without --bcf with bcf, bcf_topics (findings + not_evaluable) and bcf_sha256 appended", D(failRun) + " | base " + baseRun.Out);

        // ---- 2. the archive's content ----
        var checks = findings.Select(n => (Node: n!, Failed: true)).Concat(open.Select(n => (Node: n!, Failed: false))).ToArray();
        try
        {
            using var zip = new ZipArchive(new MemoryStream(failBytes), ZipArchiveMode.Read);
            var names = zip.Entries.Select(e => e.FullName).ToArray();
            Check(names.Take(3).SequenceEqual(new[] { "bcf.version", "extensions.xml", "project.bcfp" }), "the archive starts with bcf.version, extensions.xml, project.bcfp", string.Join(",", names));
            var markups = names.Where(n => n.EndsWith("/markup.bcf", StringComparison.Ordinal)).ToArray();
            Check(markups.Length == expectedTopics, "one markup.bcf per failing or not-evaluable check", markups.Length + " vs " + expectedTopics);
            XDocument Entry(string name)
            {
                using var stream = zip.GetEntry(name)!.Open();
                return XDocument.Load(stream);
            }
            Check(Entry("bcf.version").Root?.Attribute("VersionId")?.Value == "3.0", "bcf.version is 3.0", "");
            foreach (var (node, failed) in checks)
            {
                var element = node["element"]!.GetValue<string>();
                var rule = node["rule"]!.GetValue<string>();
                var kind = node["kind"]!.GetValue<string>();
                var severity = node["severity"]!.GetValue<string>();
                var topic = BcfExport.TopicGuid(BcfExport.DeriveGuid("skill-qa-finding", rule + "|" + element));
                var markupName = topic + "/markup.bcf";
                if (!names.Contains(markupName, StringComparer.Ordinal)) { Check(false, "a topic exists for " + rule + " on " + element, string.Join(",", markups)); continue; }
                var markup = Entry(markupName).Root!.Element("Topic")!;
                var title = (failed ? rule + " failed on " : rule + " not evaluable on ") + (kind.Length > 0 ? kind + " " : "") + element;
                var priority = severity switch { "error" => "Error", "warning" => "Warning", _ => "Info" };
                Check(markup.Attribute("Guid")?.Value == topic && markup.Element("Title")?.Value == title && markup.Element("Priority")?.Value == priority
                    && markup.Element("Labels")?.Elements("Label").Select(l => l.Value).SequenceEqual(new[] { rule }) == true
                    && markup.Element("CreationDate")?.Value == Stamp,
                    "the topic of " + rule + " on " + element + " has its guid, title, priority, rule label and creation date", markup.ToString());
                if (failed)
                    Check(markup.Element("Description")?.Value.Contains(node["message"]!.GetValue<string>(), StringComparison.Ordinal) == true,
                        "a finding's description holds its message", markup.ToString());
                var viewpointName = topic + "/" + BcfExport.ViewpointFile;
                var ifc = BcfExport.ToIfcGuid(Guid.Parse(element));
                var components = names.Contains(viewpointName, StringComparer.Ordinal)
                    ? Entry(viewpointName).Root!.Descendants("Component").Select(c => c.Attribute("IfcGuid")?.Value ?? "").ToArray() : Array.Empty<string>();
                Check(components.SequenceEqual(new[] { ifc }), "the viewpoint of " + rule + " on " + element + " selects exactly that element", string.Join(",", components));
            }
            var wall = BcfExport.TopicGuid(BcfExport.DeriveGuid("skill-qa-finding", ElementPack + "/wall-thickness-min|" + WallId.ToString("D"))) + "/markup.bcf";
            Check(names.Contains(wall, StringComparer.Ordinal) && Entry(wall).Root!.Element("Topic")!.Element("Title")!.Value == ElementPack + "/wall-thickness-min failed on wall " + WallId.ToString("D"),
                "the 50 mm wall is a topic titled bim.qa.element-basics/wall-thickness-min failed on wall <id>", string.Join(",", markups));
        }
        catch (InvalidDataException error) { Check(false, "the archive opens with System.IO.Compression", error.Message); }

        // ---- 3. determinism ----
        var againOut = Path.Combine(outputs, "failing-again.bcf");
        var againRun = Cli(failing, "--bcf", againOut, "--bcf-timestamp", Stamp);
        Check(againRun.Exit == 1 && File.Exists(againOut) && Sha(File.ReadAllBytes(againOut)) == Sha(failBytes) && File.ReadAllBytes(againOut).SequenceEqual(failBytes),
            "a second run (.bcf) writes byte-identical archive bytes (sha256 compared)", D(againRun));
        Check(againRun.Out == Appended(baseRun.Out, againOut, expectedTopics, Sha(failBytes)), "the second run's stdout differs only by the path", D(againRun));
        var otherOut = Path.Combine(outputs, "failing-other.bcfzip");
        Cli(failing, "--bcf", otherOut, "--bcf-timestamp", "2026-01-02T03:04:07Z");
        Check(File.Exists(otherOut) && Sha(File.ReadAllBytes(otherOut)) != Sha(failBytes), "another timestamp gives other bytes", otherOut);

        // ---- 4. passing run and zero topics ----
        var cleanBase = Cli(clean);
        var cleanOut = Path.Combine(outputs, "clean.bcfzip");
        var cleanRun = Cli(clean, "--bcf", cleanOut, "--bcf-timestamp", Stamp);
        var cleanTop = Parse(cleanBase.Out);
        if (cleanTop?["not_evaluable"] is JsonArray cleanOpen && cleanTop["findings"] is JsonArray cleanFindings && File.Exists(cleanOut))
        {
            var topics = cleanOpen.Count + cleanFindings.Count;
            Check(cleanRun.Exit == 0 && cleanBase.Exit == 0 && topics > 0 && cleanRun.Out == Appended(cleanBase.Out, cleanOut, topics, Sha(File.ReadAllBytes(cleanOut))),
                "a passing run with not-evaluable entries exits 0 and writes them as topics", D(cleanRun));
        }
        else Check(false, "the clean run writes an archive", D(cleanRun));
        var emptyBase = Cli(empty);
        var emptyOut = Path.Combine(outputs, "empty.bcfzip");
        var emptyRun = Cli(empty, "--bcf", emptyOut, "--bcf-timestamp", Stamp);
        var emptyTop = Parse(emptyBase.Out);
        Check(emptyBase.Exit == 0 && emptyTop?["findings"]?.AsArray().Count == 0 && emptyTop["not_evaluable"]?.AsArray().Count == 0, "an empty project has no findings", D(emptyBase));
        if (File.Exists(emptyOut))
        {
            var bytes = File.ReadAllBytes(emptyOut);
            Check(emptyRun.Exit == 0 && emptyRun.Out == Appended(emptyBase.Out, emptyOut, 0, Sha(bytes)), "an empty project writes an archive with bcf_topics 0, exit 0", D(emptyRun));
            try
            {
                using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
                Check(zip.Entries.Select(e => e.FullName).SequenceEqual(new[] { "bcf.version", "extensions.xml", "project.bcfp" }), "the zero-topic archive holds only the three header entries",
                    string.Join(",", zip.Entries.Select(e => e.FullName)));
            }
            catch (InvalidDataException error) { Check(false, "the zero-topic archive opens", error.Message); }
        }
        else Check(false, "an empty project writes an archive", D(emptyRun));

        // ---- 5. usage ----
        var before = Directory.GetFileSystemEntries(outputs).Length;
        void Refused(string name, string code, string? detail, params string[] arguments)
        {
            var result = Cli(arguments);
            var top = Parse(result.Out);
            Check(result.Exit == 1 && top?["status"]?.GetValue<string>() == "failed" && top["code"]?.GetValue<string>() == code
                && (detail is null || top["detail"]?.GetValue<string>() == detail) && !result.Out.Contains('\n') && Directory.GetFileSystemEntries(outputs).Length == before,
                name + ": " + code + ", no file written", D(result));
        }
        var target = Path.Combine(outputs, "refused.bcfzip");
        Refused("--bcf without --bcf-timestamp", "skill_qa_usage", Usage, failing, "--bcf", target);
        Refused("--bcf-timestamp without --bcf", "skill_qa_usage", Usage, failing, "--bcf-timestamp", Stamp);
        Refused("--bcf twice", "skill_qa_usage", Usage, failing, "--bcf", target, "--bcf", target, "--bcf-timestamp", Stamp);
        Refused("--bcf-timestamp twice", "skill_qa_usage", Usage, failing, "--bcf", target, "--bcf-timestamp", Stamp, "--bcf-timestamp", Stamp);
        Refused("a valueless --bcf", "skill_qa_usage", Usage, failing, "--bcf-timestamp", Stamp, "--bcf");
        Refused("an empty --bcf", "skill_qa_usage", Usage, failing, "--bcf", "", "--bcf-timestamp", Stamp);
        Refused("a timestamp with an offset", "skill_qa_usage", Usage, failing, "--bcf", target, "--bcf-timestamp", "2026-01-02T03:04:05+02:00");
        Refused("an impossible date", "skill_qa_usage", Usage, failing, "--bcf", target, "--bcf-timestamp", "2026-13-02T03:04:05Z");
        Refused("a year before 1980", "skill_qa_usage", Usage, failing, "--bcf", target, "--bcf-timestamp", "1970-01-02T03:04:05Z");
        Refused("a year after 2107", "skill_qa_usage", Usage, failing, "--bcf", target, "--bcf-timestamp", "2108-01-02T03:04:05Z");
        Refused("a timestamp with a trailing newline", "skill_qa_usage", Usage, failing, "--bcf", target, "--bcf-timestamp", Stamp + "\n");

        // ---- 6. output path, checked before the project is read ----
        var missingProject = Path.Combine(scratch, "missing.json");
        var existing = Path.Combine(outputs, "existing.bcfzip");
        File.WriteAllText(existing, "keep");
        var existingDir = Path.Combine(outputs, "existing-dir.bcf");
        Directory.CreateDirectory(existingDir);
        before = Directory.GetFileSystemEntries(outputs).Length;
        Refused("an existing file", "skill_qa_bcf_exists", null, missingProject, "--bcf", existing, "--bcf-timestamp", Stamp);
        Check(File.ReadAllText(existing) == "keep", "an existing file is never overwritten", existing);
        Refused("an existing directory", "skill_qa_bcf_exists", null, missingProject, "--bcf", existingDir, "--bcf-timestamp", Stamp);
        Refused("a .zip output", "skill_qa_bcf_invalid", "output_extension_unsupported", missingProject, "--bcf", Path.Combine(outputs, "x.zip"), "--bcf-timestamp", Stamp);
        Refused("a missing parent", "skill_qa_bcf_invalid", "output_directory_not_found", missingProject, "--bcf", Path.Combine(outputs, "no-such-dir", "x.bcfzip"), "--bcf-timestamp", Stamp);
        Check(!Directory.Exists(Path.Combine(outputs, "no-such-dir")), "a missing parent is not created", outputs);
        var missingRun = Cli(missingProject, "--bcf", target, "--bcf-timestamp", Stamp);
        Check(missingRun.Exit == 1 && missingRun.Out == "{\"status\":\"failed\",\"code\":\"input_not_found\"}" && !File.Exists(target),
            "a good output path with a missing project is input_not_found, no file", D(missingRun));

        // ---- 7. a project refusal writes nothing ----
        var invalid = Path.Combine(scratch, "invalid.json");
        File.WriteAllText(invalid, "{oops");
        Refused("an invalid project", "skill_qa_project_invalid", null, invalid, "--bcf", target, "--bcf-timestamp", Stamp);
        Refused("an unknown pack", "skill_qa_pack_unknown", null, failing, "--pack", "xx.no.such-pack", "--bcf", target, "--bcf-timestamp", Stamp);
        var noOption = Cli(failing, "--pack", ElementPack);
        var withOption = Cli(failing, "--pack", ElementPack, "--bcf", Path.Combine(outputs, "pack.bcfzip"), "--bcf-timestamp", Stamp);
        Check(noOption.Exit == withOption.Exit && withOption.Out.StartsWith(noOption.Out[..^1] + ",\"bcf\":", StringComparison.Ordinal), "--pack with --bcf keeps the --pack report", D(withOption));
    }
}
