using Bim.Core;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace Bim.Revit;

// Sheets and views to PDF (P9-12): executor decisions, the written file, readback checks and readback JSON.
// Autodesk-free on purpose: tests/revit-commands source-links this file and runs the file code against a temporary
// repository. CommandsExecutorExportPdf.cs reads the Revit facts and calls Document.Export.

// The PDF written by an export: absolute path, size in bytes, version from its header, page count when the file states
// it plainly (else null), lowercase hex SHA-256.
public sealed record ExportedPdf(string Path, long Bytes, string PdfVersion, int? Pages, string Sha256);

public static class CommandRulesExportPdf
{
    // Revit ViewType member name -> printed kind: those of view.export_image, drafting views and legends. Null for
    // schedules (Revit prints them on a sheet only), browsers, reports, walkthroughs and renderings.
    public static string? PdfKind(string revitViewType) => revitViewType switch
    {
        "DraftingView" => "drafting",
        "Legend" => "legend",
        _ => CommandRulesExportSave.ExportKind(revitViewType),
    };

    // canBePrinted: View.CanBePrinted, checked last because it says nothing about the reason.
    public static void CheckPdfView(string? kind, bool isTemplate, bool isPlaceholder, bool canBePrinted, string revitViewType, string field)
    {
        var refusal = isTemplate ? "a view template cannot be printed; pick a view or sheet"
            : kind is null ? "a " + revitViewType + " view cannot be exported to PDF; pick a 3D view, plan, section, elevation, detail or drafting view, legend or sheet (a schedule prints on the sheet it is placed on)"
            : isPlaceholder ? "a placeholder sheet cannot be printed"
            : !canBePrinted ? "Revit reports that this " + kind + " cannot be printed (View.CanBePrinted)"
            : null;
        if (refusal is not null) throw new RevitCommandException(RevitCommandCodes.ArgsInvalid, field, refusal);
    }

    // Two references (for example a UniqueId and a name) may resolve to one view.
    public static void CheckDistinct(IReadOnlyList<string> uniqueIds, string field)
    {
        for (var i = 1; i < uniqueIds.Count; i++)
            for (var j = 0; j < i; j++)
                if (string.Equals(uniqueIds[i], uniqueIds[j], StringComparison.OrdinalIgnoreCase))
                    throw new RevitCommandException(RevitCommandCodes.ArgsInvalid, field + "[" + i + "]", "the same view as " + field + "[" + j + "]");
    }
}

public static partial class CommandExportFiles
{
    // Larger files are not searched for their page count (it reads as unknown).
    public const long MaxPageScanBytes = 64L * 1024 * 1024;
    const int PdfTailBytes = 1024;

    // Runs an export into directory and removes that folder when it fails, keeping the failure. A folder that cannot be
    // removed is named in the failure.
    public static T OrDiscard<T>(string repositoryRoot, string directory, Func<T> export)
    {
        try { return export(); }
        catch (Exception error)
        {
            try { Discard(repositoryRoot, directory); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException or RevitCommandException)
            {
                var refusal = error as RevitCommandException;
                throw new RevitCommandException(refusal?.Code ?? RevitCommandCodes.TransactionFailed, refusal?.Field, (refusal?.Detail ?? error.Message) + "; partial output may be left in " + directory);
            }
            throw;
        }
    }

    // The one PDF Revit wrote into directory (one export folder), renamed to outputName.pdf and read back.
    public static ExportedPdf CollectPdf(string repositoryRoot, string directory, string outputName)
    {
        CheckUnderExports(repositoryRoot, directory);
        RefuseLink(directory);
        var files = Directory.GetFiles(directory).Where(file => Path.GetExtension(file).Equals(".pdf", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (files.Length == 0) throw Failed("Revit wrote no PDF into " + directory);
        if (files.Length > 1) throw Failed("Revit wrote " + files.Length + " PDF files; one combined file expected");
        var source = files[0];
        if (new FileInfo(source).LinkTarget is not null) throw Failed(source + " is a link");
        var target = Path.Combine(directory, outputName + ".pdf");
        CheckUnderExports(repositoryRoot, target);
        if (!string.Equals(source, target, StringComparison.Ordinal)) File.Move(source, target);

        using var stream = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read);
        var head = ReadAt(stream, 0);
        var tail = ReadAt(stream, Math.Max(0, stream.Length - PdfTailBytes));
        var version = PdfFile.Version(head, tail) ?? throw Failed(Path.GetFileName(target) + " is not a complete PDF (%PDF- header and %%EOF end)");
        int? pages = null;
        if (stream.Length <= MaxPageScanBytes)
        {
            var bytes = new byte[stream.Length];
            stream.Position = 0;
            stream.ReadExactly(bytes);
            pages = PdfFile.Pages(bytes);
        }
        stream.Position = 0;
        return new ExportedPdf(Path.GetFullPath(target), stream.Length, version, pages, Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant());
    }

    static byte[] ReadAt(FileStream stream, long position)
    {
        var bytes = new byte[Math.Min(PdfTailBytes, stream.Length - position)];
        stream.Position = position;
        stream.ReadExactly(bytes);
        return bytes;
    }
}

// What a PDF says about itself without decoding any stream.
public static class PdfFile
{
    static readonly Regex Header = new(@"\A%PDF-([0-9]\.[0-9])(?![0-9])", RegexOptions.CultureInvariant);
    static readonly Regex PageObject = new(@"/Type\s*/Page(?![A-Za-z0-9])", RegexOptions.CultureInvariant);
    static readonly Regex TreeNode = new(@"/Type\s*/Pages(?![A-Za-z0-9])", RegexOptions.CultureInvariant);
    static readonly Regex CompressedObjects = new(@"/Type\s*/ObjStm(?![A-Za-z0-9])", RegexOptions.CultureInvariant);
    static readonly Regex Count = new(@"/Count\s+([0-9]{1,9})(?![0-9])", RegexOptions.CultureInvariant);

    // The version of the %PDF-x.y header at the very start, or null when it is missing or the end has no %%EOF (a cut file).
    public static string? Version(ReadOnlySpan<byte> head, ReadOnlySpan<byte> tail)
    {
        var match = Header.Match(Encoding.Latin1.GetString(head));
        return match.Success && tail.IndexOf("%%EOF"u8) >= 0 ? match.Groups[1].Value : null;
    }

    // Page count when the file states it plainly: the page objects are all readable (no compressed object streams) and as
    // many as the largest /Count of the page tree (its root). Otherwise null. Limit: the cross-reference table is not
    // followed, so in a file with an incremental update (objects replaced by appending) superseded pages and page trees
    // are counted too; usually the two then disagree (null), but pages removed by an update can still be counted. Revit is
    // expected to write each export in one go.
    public static int? Pages(byte[] bytes)
    {
        var text = Encoding.Latin1.GetString(bytes);
        if (CompressedObjects.IsMatch(text)) return null;
        var objects = PageObject.Count(text);
        var root = 0;
        foreach (Match node in TreeNode.Matches(text))
        {
            // The whole "n 0 obj ... endobj" around this node: /Count may come before or after /Type.
            var start = text.LastIndexOf(" obj", node.Index, StringComparison.Ordinal);
            var end = text.IndexOf("endobj", node.Index, StringComparison.Ordinal);
            if (start < 0 || end < 0) return null;
            var count = Count.Match(text, start, end - start);
            if (!count.Success) return null;
            root = Math.Max(root, int.Parse(count.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture));
        }
        return objects > 0 && objects == root ? objects : null;
    }
}

public static class CommandReadbackExportPdf
{
    // Null when the file is under .bim/exports, has one page per view (when its page count is known) and the export left
    // no unsaved changes that were not there before.
    public static string? Export(int views, ExportedPdf file, string exportsRoot, bool hadUnsavedChanges, bool hasUnsavedChanges)
    {
        if (!RevitCopiesGuard.IsUnder(file.Path, exportsRoot)) return file.Path + " is outside " + RevitExportRules.ExportsDirectory;
        if (file.Pages is { } pages && pages != views) return "the PDF has " + pages + " pages, expected " + views + " (one per view)";
        if (hasUnsavedChanges && !hadUnsavedChanges) return "the document has unsaved changes that were not there before the export";
        return null;
    }

    // {export: {format: pdf, views: [{unique_id, name, kind}], directory, had_unsaved_changes, model_changed: false,
    // files: [{path, bytes, pdf_version, pages, sha256}]}}
    public static string ExportJson(IReadOnlyList<ExportedView> views, string directory, bool hadUnsavedChanges, ExportedPdf file)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartObject("export");
            writer.WriteString("format", "pdf");
            writer.WriteStartArray("views");
            foreach (var view in views)
            {
                writer.WriteStartObject();
                writer.WriteString("unique_id", view.UniqueId);
                writer.WriteString("name", view.Name);
                writer.WriteString("kind", view.Kind);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteString("directory", directory);
            writer.WriteBoolean("had_unsaved_changes", hadUnsavedChanges);
            writer.WriteBoolean("model_changed", false);
            writer.WriteStartArray("files");
            writer.WriteStartObject();
            writer.WriteString("path", file.Path);
            writer.WriteNumber("bytes", file.Bytes);
            writer.WriteString("pdf_version", file.PdfVersion);
            if (file.Pages is { } pages) writer.WriteNumber("pages", pages);
            else writer.WriteNull("pages");
            writer.WriteString("sha256", file.Sha256);
            writer.WriteEndObject();
            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }
}
