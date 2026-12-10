using Bim.Core;
using System.Text;
using System.Text.Json;
namespace Bim.Revit;

// view.duplicate (P9-15): source and mode checks, readback checks and readback JSON. Autodesk-free on purpose:
// tests/revit-commands source-links this file. CommandsExecutorViewDuplicate.cs reads the Revit facts.

// PrimaryUid: View.GetPrimaryViewId, null when the view is independent. Annotations: how many the view owns.
public sealed record ObservedViewDuplicate(ObservedView View, string? PrimaryUid, int Annotations);

public static class CommandRulesViewDuplicate
{
    // Request mode -> Revit ViewDuplicateOption member name.
    public static string RevitOption(string mode) => mode switch
    {
        "duplicate" => "Duplicate",
        "with_detailing" => "WithDetailing",
        "as_dependent" => "AsDependent",
        _ => throw new RevitCommandException(RevitCommandCodes.ArgsInvalid, "args.mode", "unknown mode " + mode),
    };

    // Revit ViewType member name -> kind in a "kind: name" reference: those of view.export_pdf but sheets, which Revit
    // duplicates with another call. Null: not a source of this command.
    public static string? Kind(string revitViewType) => CommandRulesExportPdf.PdfKind(revitViewType) is { } kind && kind != "sheet" ? kind : null;

    // annotationClass: the element is of one of the annotation classes the executor looks for. category: its
    // BuiltInCategory name. Locks and automatic sketch dimensions are Dimension elements too, but nobody placed them as
    // annotations and Revit need not copy them.
    public static bool CountsAsAnnotation(bool annotationClass, string? category) => annotationClass && category is not ("OST_Constraints" or "OST_WeakDims");

    public static void CheckSource(string revitViewType, bool isTemplate)
    {
        if (isTemplate) throw new RevitCommandException(RevitCommandCodes.ArgsInvalid, "args.view", "a view template is not duplicated by this command; pick a view");
        if (Kind(revitViewType) is null) throw new RevitCommandException(RevitCommandCodes.ArgsInvalid, "args.view", "a " + revitViewType + " view is not duplicated by this command; pick a 3D view, plan, section, elevation, detail or drafting view or legend");
    }

    // allowed: the modes for which View.CanViewBeDuplicated is true. view: "kind: name".
    public static void CheckMode(string mode, IReadOnlyList<string> allowed, string view)
    {
        if (!allowed.Contains(mode)) throw new RevitCommandException(RevitViewDuplicateCodes.ModeNotAllowed, "args.mode", "Revit does not allow " + mode + " for " + view + "; it allows " + (allowed.Count == 0 ? "no mode" : string.Join(", ", allowed)));
    }
}

public static class CommandReadbackViewDuplicate
{
    // Null when the new view is as requested, else a plain-English mismatch. source: read before the write. A view Revit gave a template its source does not have may take that template's scale.
    public static string? Duplicate(ViewDuplicateArgs args, ObservedView source, ObservedViewDuplicate observed)
    {
        bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        var view = observed.View;
        if (Same(view.UniqueId, source.UniqueId)) return "Revit returned the source view, not a new one";
        var options = new ViewOptions(null, args.Name, null, Same(view.TemplateUid, source.TemplateUid) ? source.Scale : null);
        if (CommandReadbackViews.View(source.ViewType, source.TypeUid, options, source.TemplateUid, source.LevelUid, view) is { } mismatch) return mismatch;
        if (args.Mode == "as_dependent") return Same(observed.PrimaryUid, source.UniqueId) ? null : "the primary view is " + (observed.PrimaryUid ?? "none") + ", expected " + source.UniqueId;
        if (observed.PrimaryUid is { } primary) return "the new view is a dependent view of " + primary + ", expected an independent view";
        // with_detailing: fewer annotations than the source is a warning (Warnings), not a mismatch.
        return args.Mode == "duplicate" && observed.Annotations != 0 ? "the new view has " + observed.Annotations + " annotations, expected none" : null;
    }

    // Annotations Revit did not copy would not be copied by asking again either, so the view is kept and the reply warns.
    public static IReadOnlyList<string> Warnings(string mode, int sourceAnnotations, int annotations) =>
        mode == "with_detailing" && annotations < sourceAnnotations
            ? new[] { "the new view has " + annotations + " of the " + sourceAnnotations + " annotations of its source; Revit did not copy the others" }
            : Array.Empty<string>();

    public static string DuplicateJson(string sourceUid, int sourceAnnotations, ObservedViewDuplicate observed)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartObject("view");
            CommandReadbackViews.ViewMembers(writer, observed.View);
            writer.WriteString("source_view_unique_id", sourceUid);
            CommandReadbackViews.Text(writer, "primary_view_unique_id", observed.PrimaryUid);
            writer.WriteNumber("annotations", observed.Annotations);
            writer.WriteNumber("source_annotations", sourceAnnotations);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }
}
