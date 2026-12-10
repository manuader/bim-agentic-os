namespace Bim.Core;

// view.export_pdf (P9-12): contract types only, not offered yet.
public sealed record ViewExportPdfArgs(IReadOnlyList<string> Views, string OutputName) : RevitCommandArgs;

public static class RevitExportPdfRules
{
    public const int MaxViews = 50;
    public const string DefaultOutputName = "export";
}

public static partial class RevitCommandCatalogue
{
    public static IReadOnlyList<RevitCommandSpec> ExportPdf { get; } = Array.Empty<RevitCommandSpec>();
}
