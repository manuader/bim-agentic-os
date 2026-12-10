using System.Globalization;
using System.Text.Json;
namespace Bim.Core;

// Sheets and views to PDF (P9-12): read-only view.export_pdf writes one combined PDF file only under the repository's
// .bim/exports/<utc> folder and never changes the model (it opens no transaction), so like a plain view.export_image it
// is allowed on any document. Same envelope (protocol_version 1), schema subset and guard as catalogue v1; earlier
// commands are unchanged. Vendor-free like every RevitCommands*.cs file; the add-in executor
// (CommandsExecutorExportPdf.cs) consumes these types.

// Views: 1 to MaxViews references in page order, each a name, "kind: name", "number - name" (sheets) or UniqueId.
// OutputName is the file name without folder or extension.
public sealed record ViewExportPdfArgs(IReadOnlyList<string> Views, string OutputName) : RevitCommandArgs;

public static class RevitExportPdfRules
{
    // Revit is busy until the whole file is written.
    public const int MaxViews = 50;
    public const string DefaultOutputName = "export";
}

public static partial class RevitCommandCatalogue
{
    // Built on first use, after every static field of every part exists (the v1 schema helpers are reused).
    static readonly Lazy<IReadOnlyList<RevitCommandSpec>> ExportPdfSpecs = new(BuildExportPdf);

    public static IReadOnlyList<RevitCommandSpec> ExportPdf => ExportPdfSpecs.Value;

    static IReadOnlyList<RevitCommandSpec> BuildExportPdf()
    {
        var max = RevitExportPdfRules.MaxViews.ToString(CultureInfo.InvariantCulture);
        var schema = Fill("""{"type":"object","properties":{"views":{"type":"array","description":"Sheets and views to print, in page order, distinct, 1 to @1@","items":@0@,"minItems":1,"maxItems":@1@},"output_name":@2@},"required":["views"],"additionalProperties":false}""",
            Reference("Sheet or view: number - name for a sheet (for example A101 - Plan), name, kind: name (for example floor_plan: Level 1), or UniqueId; sheets, 3D views, plans, sections, elevations, detail and drafting views and legends"), max,
            Text("File name without folder or extension (letters, digits, space, . _ -); optional, default " + RevitExportPdfRules.DefaultOutputName, RevitExportRules.MaxOutputNameChars));
        return new[]
        {
            new RevitCommandSpec("view.export_pdf", false, "Export 1 to " + max + " sheets and views (sheet, 3D, plan, section, elevation, detail, drafting view or legend) as one PDF file with a page per view into a new folder of the repository's .bim/exports (never anywhere else); the model is not changed. "
                + "A view listed twice, a template, a schedule or a view Revit cannot print is refused before anything is written, and a failed export leaves no file. Reads back the absolute file path, size in bytes, PDF version, page count when the file states it plainly (else null) and sha256. Read-only: allowed on any document.", schema, BindExportPdf),
        };
    }

    static RevitCommandArgs BindExportPdf(JsonElement args)
    {
        var views = new List<string>();
        foreach (var reference in args.GetProperty("views").EnumerateArray().Select(item => item.GetString()!))
        {
            // Names are compared as written; UniqueIds ignore case, as they are resolved.
            var comparison = RevitCommandProtocol.IsUniqueId(reference) ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (views.Any(earlier => string.Equals(earlier, reference, comparison)))
                throw new RevitCommandException(RevitCommandCodes.ArgsInvalid, "args.views[" + views.Count + "]", reference + " is listed twice");
            views.Add(reference);
        }
        var outputName = args.TryGetProperty("output_name", out var name) ? name.GetString()! : RevitExportPdfRules.DefaultOutputName;
        RevitExportRules.CheckOutputName(outputName, "args.output_name");
        return new ViewExportPdfArgs(views.ToArray(), outputName);
    }
}
