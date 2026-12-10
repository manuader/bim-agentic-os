using Autodesk.Revit.DB;
using Bim.Core;
namespace Bim.Revit;

// Sheets and views to PDF (P9-12) Revit executor: read-only view.export_pdf. Every decision that needs no Revit object
// and the reading of the written file are in CommandsExportPdf.cs (unit-tested); the export folder is the one of
// view.export_image (CommandExportFiles).
// Evidence level: compiled against the Revit 2025 reference assemblies in CI; nothing here has run in Revit.
//
// Revit API used (reference pages read: Document.Export and PDFExportOptions):
//   Document.Export(folder, viewIds, PDFExportOptions): folder must exist, viewIds is ordered and must hold no duplicate
//     and only printable views (ArgumentException), false when any view failed even if others were written; no page asks
//     for a transaction, and none is opened here
//   PDFExportOptions.Combine (one file), FileName (Revit appends .pdf), PaperFormat = ExportPaperFormat.Default ("Use
//     Sheet Size"), StopOnError, SetExportInBackground(false): the file must be complete when Export returns
//   View.CanBePrinted / IsTemplate / ViewType, ViewSheet.IsPlaceholder / SheetNumber, Document.IsModified
// Everything else keeps the options' defaults (vector processing, crop boundaries, scope boxes and reference planes as
// a new PDFExportOptions has them). Any failure removes the new folder, so no partial PDF is left or reported.
// Unverified in Revit (owner session required): that Export returns only after the file is complete, that the pages
// follow the request order (the readback cannot tell), the paper a view that is not a sheet gets with "Use Sheet Size",
// that the export leaves IsModified false, the PDF version and whether the page count is readable in Revit's files.
internal static partial class CommandExecutor
{
    static string ExportPdf(Document d, ViewExportPdfArgs args)
    {
        var views = ResolvePdfViews(d, args.Views);
        var repository = RepositoryOfAddIn();
        var hadUnsavedChanges = d.IsModified;
        var directory = CommandExportFiles.CreateDirectory(repository, DateTime.UtcNow);
        return CommandExportFiles.OrDiscard(repository!, directory, () =>
        {
            // A fixed file name for Revit; CollectPdf gives the file the requested one.
            using var options = new PDFExportOptions { Combine = true, FileName = "view", PaperFormat = ExportPaperFormat.Default, StopOnError = true };
            options.SetExportInBackground(false);
            bool complete;
            try { complete = d.Export(directory, views.Select(view => view.Id).ToList(), options); }
            catch (Autodesk.Revit.Exceptions.ApplicationException error)
            {
                throw new RevitCommandException(RevitCommandCodes.TransactionFailed, null, "Revit did not export the PDF: " + error.Message);
            }
            if (!complete) throw new RevitCommandException(RevitCommandCodes.TransactionFailed, null, "Revit reported that at least one view was not exported; no PDF is kept");
            var file = CommandExportFiles.CollectPdf(repository!, directory, args.OutputName);
            if (CommandReadbackExportPdf.Export(views.Length, file, CommandExportFiles.ExportsRoot(repository!), hadUnsavedChanges, d.IsModified) is { } mismatch)
                throw new RevitCommandException(RevitCommandCodes.TransactionFailed, null, "export readback mismatch: " + mismatch);
            return CommandReadbackExportPdf.ExportJson(views.Select(view => new ExportedView(view.UniqueId, view is ViewSheet sheet ? CommandRulesExportSave.SheetReferenceName(sheet.SheetNumber, sheet.Name) : view.Name, PdfKindOf(view)!)).ToArray(), directory, hadUnsavedChanges, file);
        });
    }

    static string? PdfKindOf(View view) => CommandRulesExportPdf.PdfKind(view.ViewType.ToString());

    // Every reference is resolved and checked before anything is written.
    static View[] ResolvePdfViews(Document d, IReadOnlyList<string> references)
    {
        var all = AllViews(d).Where(view => !view.IsTemplate && PdfKindOf(view) is not null).ToArray();
        var views = references.Select((reference, index) =>
        {
            var field = "args.views[" + index + "]";
            // A UniqueId of a template or a schedule gets the precise refusal instead of "not found".
            var view = RevitCommandProtocol.IsUniqueId(reference) && d.GetElement(reference) is View named ? named
                : Resolve(all, candidate => new CommandCandidate(candidate.UniqueId, candidate.Name, candidate is ViewSheet sheet
                    ? CommandRulesExportSave.SheetReferenceName(sheet.SheetNumber, sheet.Name)
                    : CommandRulesExportSave.ViewReferenceName(PdfKindOf(candidate)!, candidate.Name)), reference, field, "view or sheet");
            CommandRulesExportPdf.CheckPdfView(PdfKindOf(view), view.IsTemplate, view is ViewSheet { IsPlaceholder: true }, view.CanBePrinted, view.ViewType.ToString(), field);
            return view;
        }).ToArray();
        CommandRulesExportPdf.CheckDistinct(views.Select(view => view.UniqueId).ToArray(), "args.views");
        return views;
    }
}
