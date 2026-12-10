using Bim.Core;
using Bim.Revit;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
// view.export_pdf (P9-12) contract oracle: catalogue entry, binding and refusals, the guarded client path and the
// add-in admission, and the Autodesk-free rules, export folder, PDF reading, readback and JSON of
// runtimes/revit-native/CommandsExportPdf.cs against a temporary repository. No Revit is involved: a passing run is
// unit-tested evidence only; CommandsExecutorExportPdf.cs is compiled, not run.
static class CatalogueExportPdfChecks
{
    const string Uid = "60f91daf-3dd7-4283-a86d-24137b73f3da-0001fd0b";
    const string SheetUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-0003e001";
    const string PlanUid = "60f91daf-3dd7-4283-a86d-24137b73f3da-0003e002";
    const string FixturePath = @"C:\Repo\.bim\native-runs\run-1\BIM-Agentic-Test.rvt";
    const string RealPath = @"C:\Projects\Real\Tower.rvt";
    const string Command = "view.export_pdf";

    static Action<bool, string, string> check = (_, _, _) => { };
    static void Check(bool condition, string name, string detail = "") => check(condition, name, detail);

    static JsonObject Args(params string[] views) => new() { ["views"] = new JsonArray(views.Select(view => (JsonNode?)view).ToArray()) };
    static JsonObject Named(string outputName) { var args = Args("A101 - Planta"); args["output_name"] = outputName; return args; }
    static string Envelope(JsonObject args, string path = FixturePath) => new JsonObject
    {
        ["protocol_version"] = 1,
        ["operation_id"] = "op-pdf",
        ["document"] = new JsonObject { ["path"] = path, ["unique_id"] = Uid },
        ["command"] = Command,
        ["args"] = args.DeepClone(),
    }.ToJsonString();

    static RevitCommandException? Thrown(Action action)
    {
        try { action(); return null; }
        catch (RevitCommandException error) { return error; }
    }
    static ViewExportPdfArgs? Accepts(string name, JsonObject args)
    {
        ViewExportPdfArgs? bound = null;
        var error = Thrown(() => bound = RevitCommandProtocol.Parse(Envelope(args)).Args as ViewExportPdfArgs);
        Check(bound is not null, name, error is null ? "" : error.Code + " at " + error.Field + " (" + error.Detail + ")");
        return bound;
    }
    static void Rejects(string name, JsonObject args, string field)
    {
        var error = Thrown(() => RevitCommandProtocol.Parse(Envelope(args)));
        Check(error is { Code: RevitCommandCodes.ArgsInvalid } && error.Field == field, name, error is null ? "accepted" : error.Code + " at " + error.Field + " (" + error.Detail + ")");
    }

    // A plain PDF as text: catalog, one page tree node and its pages, trailer.
    static byte[] Pdf(int pages, int? count = null, string extra = "")
    {
        var text = new StringBuilder("%PDF-1.7\n1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n2 0 obj\n<< /Type /Pages /Count ").Append(count ?? pages).Append(" /Kids [] >>\nendobj\n").Append(extra);
        for (var i = 0; i < pages; i++) text.Append(i + 3).Append(" 0 obj\n<</Type/Page/Parent 2 0 R>>\nendobj\n");
        return Encoding.Latin1.GetBytes(text.Append("trailer\n<< /Root 1 0 R >>\nstartxref\n0\n%%EOF\n").ToString());
    }
    static string Sha(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    public static void Run(Action<bool, string, string> checker)
    {
        check = checker;
        Catalogue();
        if (RevitCommandCatalogue.Find(Command) is not null) { Binding(); ClientPath(); AddInAdmission(); }
        Rules();
        Reading();
        Folder();
        Readback();
    }

    static void Catalogue()
    {
        Check(RevitCommandCatalogue.ExportPdf.Select(item => item.Name).SequenceEqual(new[] { Command }) && RevitCommandCatalogue.ExportPdf.All(item => item.ToolName == "revit_view_export_pdf" && ReferenceEquals(RevitCommandCatalogue.Find(Command), item)), "the PDF part of the catalogue is view.export_pdf");
        var spec = RevitCommandCatalogue.Find(Command);
        if (spec is null) return;
        Check(!spec.Writes && RevitCommandCatalogue.WritesFiles(Command) && !RevitCommandCatalogue.IsDestructive(Command) && !RevitCommandCatalogue.BatchStepCommands.Contains(spec), "view.export_pdf is read-only for the model, writes files, is not destructive and is not a batch step");
        Check(new[] { ".bim/exports", "sha256", "one PDF", "50", "not changed" }.All(text => spec.Description.Contains(text, StringComparison.Ordinal)) && spec.Description.EndsWith('.'), "view.export_pdf states the folder, the single file, the limit and what is read back", spec.Description);
        string? problem = null;
        try { using var schema = JsonDocument.Parse(spec.ArgsSchemaJson); RevitCommandSchema.CheckSupported(schema.RootElement); }
        catch (Exception error) when (error is JsonException or InvalidOperationException) { problem = error.Message; }
        Check(problem is null, "view.export_pdf args schema uses only enforced keywords", problem ?? "");
        var copies = new[] { @"C:\Repo\.bim\native-runs" };
        Check(PermissionPolicy.RequiredLevel(Command, RealPath, copies) == PermissionLevel.Read && PermissionPolicy.RequiredLevel(Command, FixturePath, copies) == PermissionLevel.Read, "view.export_pdf needs read on any document");
    }

    static void Binding()
    {
        Check(Accepts("one sheet accepted", Args("A101 - Planta")) is { OutputName: "export" } one && one.Views.SequenceEqual(new[] { "A101 - Planta" }), "the default file name is export");
        var several = Args(SheetUid, "floor_plan: Level 1", "{3D}");
        several["output_name"] = "entrega v2.1";
        Check(Accepts("several sheets and views accepted", several) is { OutputName: "entrega v2.1" } all && all.Views.SequenceEqual(new[] { SheetUid, "floor_plan: Level 1", "{3D}" }), "the references keep the request order");
        Accepts("50 views accepted", Args(Enumerable.Range(0, RevitExportPdfRules.MaxViews).Select(i => "S" + i).ToArray()));
        Accepts("names that differ only in case are different references", Args("Planta", "planta"));
        Rejects("51 views refused", Args(Enumerable.Range(0, RevitExportPdfRules.MaxViews + 1).Select(i => "S" + i).ToArray()), "args.views");
        Rejects("no view refused", Args(), "args.views");
        Rejects("missing views refused", new JsonObject(), "args.views");
        Rejects("an empty reference refused", Args("A101", ""), "args.views[1]");
        Rejects("the same name twice refused, naming the second", Args("A101 - Planta", "{3D}", "A101 - Planta"), "args.views[2]");
        Rejects("the same UniqueId twice refused ignoring case", Args(SheetUid, SheetUid.ToUpperInvariant()), "args.views[1]");
        var path = Args("{3D}"); path["path"] = "C:/x.pdf";
        Rejects("a path is not accepted", path, "args.path");
        foreach (var name in new[] { "../fuera", "a/b", @"a\b", "C:x", "CON", "nombre.", "", new string('a', 101) })
            Rejects("output name '" + name + "' refused", Named(name), "args.output_name");
    }

    static void ClientPath()
    {
        var forwarded = new List<string>();
        string? Transport(string pipe, string line) { forwarded.Add(line); return null; }
        var policy = new RevitCommandPolicy(new[] { @"C:\Repo\.bim\native-runs" });
        var noLinks = new RevitFileSystemProbe(_ => false, _ => null);
        RevitCommandService.Run("bim-agentic-os-2025-4242", Envelope(Args("A101 - Planta"), RealPath), policy, Transport, noLinks);
        Check(forwarded.Count == 1, "view.export_pdf is forwarded on a real project (it opens no transaction)");
        RevitCommandService.Run("bim-agentic-os-2025-4242", Envelope(Args("A", "A")), policy, Transport, noLinks);
        Check(forwarded.Count == 1, "a repeated view is refused before the pipe");
    }

    static void AddInAdmission()
    {
        var calls = 0;
        RevitCommandPolicy Policy() { calls++; return new RevitCommandPolicy(new[] { @"C:\Repo\.bim\native-runs" }); }
        Check(Thrown(() => CommandAdmission.Check(RevitCommandProtocol.Parse(Envelope(Args("A101"), RealPath)), new CommandDocumentFacts(RealPath, Uid, true, false, true, false), Policy, new RevitFileSystemProbe(_ => false, _ => null))) is null && calls == 0,
            "add-in: a PDF export of a read-only, workshared real project is allowed without loading the write policy");
    }

    static void Rules()
    {
        foreach (var (revit, kind) in new[] { ("ThreeD", "3d"), ("FloorPlan", "floor_plan"), ("CeilingPlan", "ceiling_plan"), ("EngineeringPlan", "structural_plan"), ("AreaPlan", "area_plan"), ("Section", "section"), ("Elevation", "elevation"), ("Detail", "detail"), ("DrawingSheet", "sheet"), ("DraftingView", "drafting"), ("Legend", "legend") })
            Check(CommandRulesExportPdf.PdfKind(revit) == kind, "Revit ViewType." + revit + " prints as " + kind, CommandRulesExportPdf.PdfKind(revit) ?? "null");
        foreach (var revit in new[] { "Schedule", "ColumnSchedule", "PanelSchedule", "ProjectBrowser", "SystemBrowser", "Internal", "Undefined", "Report", "CostReport", "Walkthrough", "Rendering" })
            Check(CommandRulesExportPdf.PdfKind(revit) is null, "Revit ViewType." + revit + " is not exported");
        RevitCommandException? View(string? kind, bool isTemplate, bool isPlaceholder, bool printable, string type) => Thrown(() => CommandRulesExportPdf.CheckPdfView(kind, isTemplate, isPlaceholder, printable, type, "args.views[3]"));
        Check(View("sheet", false, false, true, "DrawingSheet") is null, "a printable sheet is accepted");
        Check(View("floor_plan", true, false, false, "FloorPlan") is { Code: RevitCommandCodes.ArgsInvalid, Field: "args.views[3]" } template && template.Detail!.Contains("template", StringComparison.Ordinal), "a view template is refused at its index");
        Check(View(null, false, false, true, "Schedule") is { Code: RevitCommandCodes.ArgsInvalid, Field: "args.views[3]" } schedule && schedule.Detail!.Contains("Schedule", StringComparison.Ordinal) && schedule.Detail.Contains("sheet", StringComparison.Ordinal), "a schedule is refused, naming its type and the sheet it can be placed on");
        Check(View("sheet", false, true, false, "DrawingSheet") is { Code: RevitCommandCodes.ArgsInvalid } placeholder && placeholder.Detail!.Contains("placeholder", StringComparison.Ordinal), "a placeholder sheet is refused");
        Check(View("3d", false, false, false, "ThreeD") is { Code: RevitCommandCodes.ArgsInvalid, Field: "args.views[3]" } unprintable && unprintable.Detail!.Contains("CanBePrinted", StringComparison.Ordinal), "a view Revit says cannot be printed is refused");
        Check(Thrown(() => CommandRulesExportPdf.CheckDistinct(new[] { SheetUid, PlanUid }, "args.views")) is null, "two views are distinct");
        Check(Thrown(() => CommandRulesExportPdf.CheckDistinct(new[] { SheetUid, PlanUid, SheetUid }, "args.views")) is { Code: RevitCommandCodes.ArgsInvalid, Field: "args.views[2]" } same && same.Detail!.Contains("args.views[0]", StringComparison.Ordinal), "two references to one view are refused, naming both");
    }

    static void Reading()
    {
        string? Version(byte[] bytes) => PdfFile.Version(bytes, bytes);
        Check(Version(Pdf(1)) == "1.7", "the version is read from the %PDF- header", Version(Pdf(1)) ?? "null");
        Check(Version(Encoding.ASCII.GetBytes("<html>%PDF-1.7 %%EOF")) is null && Version(Encoding.ASCII.GetBytes("%PDF-x.y\n%%EOF")) is null && Version(Array.Empty<byte>()) is null && Version(Pdf(1)[..^8]) is null, "no header at the start or no %%EOF at the end is not a complete PDF");
        Check(PdfFile.Pages(Pdf(1)) == 1 && PdfFile.Pages(Pdf(12)) == 12, "pages are counted when page objects and page tree agree");
        Check(PdfFile.Pages(Pdf(4, extra: "90 0 obj\n<< /Count 2 /Type /Pages /Parent 2 0 R >>\nendobj\n91 0 obj\n<< /Type /Outlines /Count 40 >>\nendobj\n")) == 4, "nested page tree nodes and bookmarks do not change the count");
        Check(PdfFile.Pages(Pdf(2, 3)) is null && PdfFile.Pages(Pdf(0)) is null && PdfFile.Pages(Pdf(2, extra: "90 0 obj\n<< /Type /ObjStm /N 5 >>\nendobj\n")) is null && PdfFile.Pages(Encoding.ASCII.GetBytes("%PDF-1.7\n%%EOF")) is null,
            "a count that disagrees, no page or compressed objects read as unknown, never as a guess");
    }

    static void Folder()
    {
        var repo = Path.Combine(Path.GetTempPath(), "export-pdf-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(repo);
        try
        {
            var utc = new DateTime(2026, 12, 10, 9, 8, 7, 6, DateTimeKind.Utc);
            string NewFolder() => CommandExportFiles.CreateDirectory(repo, utc);
            var folder = NewFolder();
            var bytes = Pdf(2);
            File.WriteAllBytes(Path.Combine(folder, "view.pdf"), bytes);
            var file = CommandExportFiles.CollectPdf(repo, folder, "entrega v2.1");
            Check(file.Path == Path.Combine(folder, "entrega v2.1.pdf") && file.Bytes == bytes.Length && file.PdfVersion == "1.7" && file.Pages == 2 && file.Sha256 == Sha(bytes) && Directory.GetFiles(folder).SequenceEqual(new[] { file.Path }),
                "the PDF is renamed to output_name and read back with path, bytes, version, pages and sha256", file.ToString());
            var empty = NewFolder();
            Check(Thrown(() => CommandExportFiles.CollectPdf(repo, empty, "x")) is { Code: RevitCommandCodes.TransactionFailed } none && none.Detail!.Contains("no PDF", StringComparison.Ordinal), "no PDF is transaction_failed");
            var two = NewFolder();
            foreach (var name in new[] { "a.pdf", "b.PDF" }) File.WriteAllBytes(Path.Combine(two, name), bytes);
            Check(Thrown(() => CommandExportFiles.CollectPdf(repo, two, "x")) is { Code: RevitCommandCodes.TransactionFailed } many && many.Detail!.Contains("2 PDF", StringComparison.Ordinal), "more than one PDF is transaction_failed");
            var broken = NewFolder();
            File.WriteAllBytes(Path.Combine(broken, "view.pdf"), bytes[..^8]);
            Check(Thrown(() => CommandExportFiles.CollectPdf(repo, broken, "x")) is { Code: RevitCommandCodes.TransactionFailed } cut && cut.Detail!.Contains("complete PDF", StringComparison.Ordinal), "a cut file is transaction_failed");
            var outside = Path.Combine(repo, "elsewhere");
            Directory.CreateDirectory(outside);
            File.WriteAllBytes(Path.Combine(outside, "view.pdf"), bytes);
            Check(Thrown(() => CommandExportFiles.CollectPdf(repo, outside, "x")) is { Code: RevitCommandCodes.TransactionFailed } escaped && escaped.Detail!.Contains(".bim/exports", StringComparison.Ordinal) && File.Exists(Path.Combine(outside, "view.pdf")), "a PDF outside .bim/exports is neither read nor renamed");
            if (!OperatingSystem.IsWindows())
            {
                var linked = NewFolder();
                File.CreateSymbolicLink(Path.Combine(linked, "view.pdf"), Path.Combine(outside, "view.pdf"));
                Check(Thrown(() => CommandExportFiles.CollectPdf(repo, linked, "x")) is { Code: RevitCommandCodes.TransactionFailed } link && link.Detail!.Contains("link", StringComparison.Ordinal), "a linked PDF is refused");
            }

            Check(CommandExportFiles.OrDiscard(repo, folder, () => 7) == 7 && File.Exists(file.Path), "a successful export keeps its folder");
            var failure = new RevitCommandException(RevitCommandCodes.TransactionFailed, "args.views", "cut");
            Check(ReferenceEquals(Thrown(() => CommandExportFiles.OrDiscard<int>(repo, two, () => throw failure)), failure) && !Directory.Exists(two), "a failed export removes its folder and keeps the refusal");
            var other = "";
            try { CommandExportFiles.OrDiscard<int>(repo, broken, () => throw new InvalidOperationException("boom")); } catch (InvalidOperationException error) { other = error.Message; }
            Check(other == "boom" && !Directory.Exists(broken), "any other failure removes the folder too");
            Check(Thrown(() => CommandExportFiles.OrDiscard<int>(repo, outside, () => throw failure)) is { Code: RevitCommandCodes.TransactionFailed, Field: "args.views" } left && left.Detail!.StartsWith("cut", StringComparison.Ordinal) && left.Detail.Contains(outside, StringComparison.Ordinal) && File.Exists(Path.Combine(outside, "view.pdf")),
                "output that cannot be removed is named with the original refusal; nothing outside .bim/exports is deleted");
        }
        finally { try { Directory.Delete(repo, true); } catch (IOException) { } }
    }

    static void Readback()
    {
        const string exports = @"C:\Repo\.bim\exports";
        const string folder = @"C:\Repo\.bim\exports\20261210T090807006Z";
        var file = new ExportedPdf(folder + @"\entrega.pdf", 4321, "1.7", 2, new string('a', 64));
        Check(CommandReadbackExportPdf.Export(2, file, exports, false, false) is null && CommandReadbackExportPdf.Export(2, file, exports, true, true) is null, "one page per view and an unchanged model pass");
        Check(CommandReadbackExportPdf.Export(9, file with { Pages = null }, exports, false, false) is null, "an unknown page count is not a mismatch");
        Check(CommandReadbackExportPdf.Export(3, file, exports, false, false) is { } pages && pages.Contains("2", StringComparison.Ordinal) && pages.Contains("3", StringComparison.Ordinal), "a missing page is a mismatch naming both counts");
        Check(CommandReadbackExportPdf.Export(2, file with { Path = @"C:\Repo\x.pdf" }, exports, false, false) is { } escaped && escaped.Contains(".bim/exports", StringComparison.Ordinal), "a file outside .bim/exports is a mismatch");
        Check(CommandReadbackExportPdf.Export(2, file, exports, false, true) is { } changed && changed.Contains("unsaved changes", StringComparison.Ordinal), "unsaved changes that appear during the export are a mismatch");
        string Json(bool unsaved, ExportedPdf pdf) => CommandReadbackExportPdf.ExportJson(new[] { new ExportedView(SheetUid, "A101 - Planta", "sheet"), new ExportedView(PlanUid, "Level 1", "floor_plan") }, folder, unsaved, pdf);
        Check(Json(true, file) == "{\"export\":{\"format\":\"pdf\",\"views\":[{\"unique_id\":\"" + SheetUid + "\",\"name\":\"A101 - Planta\",\"kind\":\"sheet\"},{\"unique_id\":\"" + PlanUid + "\",\"name\":\"Level 1\",\"kind\":\"floor_plan\"}],\"directory\":" + JsonSerializer.Serialize(folder)
            + ",\"had_unsaved_changes\":true,\"model_changed\":false,\"files\":[{\"path\":" + JsonSerializer.Serialize(file.Path) + ",\"bytes\":4321,\"pdf_version\":\"1.7\",\"pages\":2,\"sha256\":\"" + file.Sha256 + "\"}]}}", "readback JSON: views in order, folder, unsaved state and the one file", Json(true, file));
        Check(JsonNode.Parse(Json(false, file with { Pages = null }))!["export"]?["files"]?[0] is JsonObject listed && listed.ContainsKey("pages") && listed["pages"] is null, "an unknown page count is listed as null");
    }
}
