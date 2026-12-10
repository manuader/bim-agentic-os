using Bim.Core;
namespace Bim.Revit;

// view.export_pdf (P9-12): rule, file and readback signatures only, not implemented yet.
public sealed record ExportedPdf(string Path, long Bytes, string PdfVersion, int? Pages, string Sha256);

public static class CommandRulesExportPdf
{
    public static string? PdfKind(string revitViewType) => null;
    public static void CheckPdfView(string? kind, bool isTemplate, bool isPlaceholder, bool canBePrinted, string revitViewType, string field) { }
    public static void CheckDistinct(IReadOnlyList<string> uniqueIds, string field) { }
}

public static partial class CommandExportFiles
{
    public const long MaxPageScanBytes = 64L * 1024 * 1024;
    public static T OrDiscard<T>(string repositoryRoot, string directory, Func<T> export) => export();
    public static ExportedPdf CollectPdf(string repositoryRoot, string directory, string outputName) => new("", 0, "", null, "");
}

public static class PdfFile
{
    public static string? Version(ReadOnlySpan<byte> head, ReadOnlySpan<byte> tail) => null;
    public static int? Pages(byte[] bytes) => -1;
}

public static class CommandReadbackExportPdf
{
    public static string? Export(int views, ExportedPdf file, string exportsRoot, bool hadUnsavedChanges, bool hasUnsavedChanges) => "not implemented";
    public static string ExportJson(IReadOnlyList<ExportedView> views, string directory, bool hadUnsavedChanges, ExportedPdf file) => "{}";
}
