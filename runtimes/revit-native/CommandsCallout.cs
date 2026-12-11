using Bim.Core;
using System.Globalization;
using System.Text;
using System.Text.Json;
namespace Bim.Revit;

// view.create_callout (P9-18): the parent choice, the callout's view type, the rectangle on the parent's plane, readback
// checks and readback JSON, in millimetres. view.create_drafting needs nothing beyond the view rules of CommandsViews.cs.
// Autodesk-free on purpose: tests/revit-commands source-links this file. CommandsExecutorCallout.cs reads the Revit facts.

// A view of the document that a parent reference may name. A sheet goes by "number - name".
public sealed record CalloutParentCandidate(string UniqueId, string Name, string ViewType, bool IsTemplate);
// The rectangle handed to ViewSection.CreateCallout: its low and high corners as the parent shows it, on the parent's
// plane, in model millimetres.
public sealed record CalloutRectangle(Vec3 Min, Vec3 Max);
// A created callout. ParentName: its Parent View parameter, null when unread. CropMin and CropMax: two opposite corners
// of its crop box in model millimetres, null when the box cannot be read. CropActive: View.CropBoxActive.
public sealed record ObservedCallout(ObservedView View, string? ParentName, bool CropActive, Vec3? CropMin, Vec3? CropMax);

public static class CommandRulesCallout
{
    // Revit ViewType member name -> kind in a "kind: name" reference, for the views that take a callout here.
    public static string? Kind(string revitViewType) => revitViewType switch
    {
        "FloorPlan" => "floor_plan",
        "CeilingPlan" => "ceiling_plan",
        "Section" => "section",
        _ => null,
    };

    // Why the view takes no callout from this command, or null.
    public static string? Refusal(CalloutParentCandidate view) =>
        view.IsTemplate ? "a view template shows no model; pick a floor plan, ceiling plan or section"
        : Kind(view.ViewType) is null ? "a " + view.ViewType + " view takes no callout from this command; pick a floor plan, ceiling plan or section"
        : null;

    // The parent a reference names. A name goes to the views that take a callout first, so a 3D view or sheet of the same
    // name is no ambiguity; a reference only another view answers to is refused saying why, not as missing.
    public static int PickParent(IReadOnlyList<CalloutParentCandidate> views, string reference)
    {
        static CommandCandidate Candidate(CalloutParentCandidate view) =>
            new(view.UniqueId, view.Name, (Kind(view.ViewType) ?? CommandRulesExportPdf.PdfKind(view.ViewType)) is { } kind ? CommandRulesExportSave.ViewReferenceName(kind, view.Name) : null);
        var capable = Enumerable.Range(0, views.Count).Where(i => Refusal(views[i]) is null).ToArray();
        try { return capable[CommandReferences.Resolve(reference, capable.Select(i => Candidate(views[i])).ToArray(), "args.parent", "view")]; }
        catch (RevitCommandException)
        {
            // An ambiguous name stays ambiguous; only a name or UniqueId none of them has is looked up in the others.
            if (capable.Any(i => Answers(Candidate(views[i]), reference))) throw;
            var other = views.FirstOrDefault(view => Refusal(view) is not null && Answers(Candidate(view), reference));
            if (other is null) throw;
            throw new RevitCommandException(RevitCalloutCodes.ParentNotCalloutCapable, "args.parent", Refusal(other));
        }
    }

    static bool Answers(CommandCandidate view, string reference) =>
        string.Equals(view.UniqueId, reference, StringComparison.OrdinalIgnoreCase) || view.Name == reference || view.QualifiedName == reference;

    // The ViewType of the callout made with a view family type of that ViewFamily: a Detail type makes a detail view, a
    // type of the parent's own family (FloorPlan, CeilingPlan or Section: the same names as the parent's ViewType) a view
    // like the parent. Any other family is refused before the write.
    public static string CalloutViewType(string typeViewFamily, string parentViewType, string typeName)
    {
        if (typeViewFamily == "Detail") return "Detail";
        if (typeViewFamily == parentViewType && Kind(parentViewType) is not null) return parentViewType;
        throw new RevitCommandException(RevitCommandCodes.ArgsInvalid, "args.type", "view family type '" + typeName + "' is a " + typeViewFamily + " type; a callout of a " + parentViewType + " view takes a Detail type or a " + parentViewType + " type");
    }

    // The rectangle on the parent's plane, checked as the parent shows it (corners in space can be flat there).
    public static CalloutRectangle Rectangle(DetailViewFrame frame, ViewCalloutCreateArgs args)
    {
        var first = CommandRulesDetailItems.InView(frame, CommandRulesDetailItems.OnPlane(frame, args.First, "args.rectangle[0]"));
        var second = CommandRulesDetailItems.InView(frame, CommandRulesDetailItems.OnPlane(frame, args.Second, "args.rectangle[1]"));
        var (min, max) = RevitCalloutRules.CheckRectangle((first.X, first.Y), (second.X, second.Y), "args.rectangle");
        return new CalloutRectangle(FromView(frame, new PlanPoint(min.X, min.Y)), FromView(frame, new PlanPoint(max.X, max.Y)));
    }

    // The model point on the parent's plane that the parent shows at that place (the inverse of CommandRulesDetailItems.InView).
    public static Vec3 FromView(DetailViewFrame frame, PlanPoint shown) => CommandRulesDetailItems.Horizontal(frame)
        ? new Vec3(shown.X, shown.Y, frame.Origin.Z)
        : new Vec3(frame.Origin.X + shown.X * frame.Right.X + shown.Y * frame.Up.X, frame.Origin.Y + shown.X * frame.Right.Y + shown.Y * frame.Up.Y, frame.Origin.Z + shown.X * frame.Right.Z + shown.Y * frame.Up.Z);

    // The crop box as the parent shows it: its low and high corners, or null when it cannot be read.
    public static (PlanPoint Min, PlanPoint Max)? Shown(DetailViewFrame frame, Vec3? cropMin, Vec3? cropMax)
    {
        if (cropMin is null || cropMax is null) return null;
        PlanPoint a = CommandRulesDetailItems.InView(frame, cropMin), b = CommandRulesDetailItems.InView(frame, cropMax);
        return (new PlanPoint(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y)), new PlanPoint(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y)));
    }
}

// Each check returns null when the readback matches, else a plain-English mismatch; the executor then rolls the whole
// transaction group back and answers transaction_failed with that text.
public static class CommandReadbackCallout
{
    // As for detail items: well under the 1.2 mm a side must have.
    public const double ToleranceMm = 0.5;

    static string F(PlanPoint point) => "(" + point.X.ToString("0.###", CultureInfo.InvariantCulture) + ", " + point.Y.ToString("0.###", CultureInfo.InvariantCulture) + ")";
    static bool Near(PlanPoint a, PlanPoint b) => Math.Abs(a.X - b.X) <= ToleranceMm && Math.Abs(a.Y - b.Y) <= ToleranceMm;

    // viewType: CommandRulesCallout.CalloutViewType. typeUid and templateUid: resolved before the write. levelUid: the
    // parent plan's level when the callout is a plan, else null. parentName: the parent's name as read before the write.
    public static string? Callout(ViewCalloutCreateArgs args, string viewType, string typeUid, string? templateUid, string? levelUid, string parentName, DetailViewFrame frame, CalloutRectangle requested, ObservedCallout observed)
    {
        if (CommandReadbackViews.View(viewType, typeUid, args.Options, templateUid, levelUid, observed.View) is { } mismatch) return mismatch;
        if (!string.Equals(observed.ParentName, parentName, StringComparison.Ordinal)) return "the parent view is " + (observed.ParentName is { } read ? "'" + read + "'" : "unreadable") + ", expected '" + parentName + "'";
        if (!observed.CropActive) return "the callout's crop region is not active";
        if (CommandRulesCallout.Shown(frame, observed.CropMin, observed.CropMax) is not { } shown) return "the callout's crop box cannot be read";
        PlanPoint min = CommandRulesDetailItems.InView(frame, requested.Min), max = CommandRulesDetailItems.InView(frame, requested.Max);
        return Near(shown.Min, min) && Near(shown.Max, max) ? null
            : "the crop region spans " + F(shown.Min) + " to " + F(shown.Max) + " mm as the parent shows it, expected " + F(min) + " to " + F(max);
    }

    // ---- Readback JSON (snake_case, millimetres), only what was read from Revit, but the parent's UniqueId (the view
    // the callout was asked of). crop_min and crop_max: the crop region's low and high corners on the parent's plane,
    // [x, y] in a plan and [x, y, z] in a section, as in the request. ----
    static void Corner(Utf8JsonWriter writer, string name, DetailViewFrame frame, PlanPoint? shown)
    {
        if (shown is null) { writer.WriteNull(name); return; }
        var point = CommandRulesCallout.FromView(frame, shown);
        writer.WriteStartArray(name);
        writer.WriteNumberValue(point.X);
        writer.WriteNumberValue(point.Y);
        if (!CommandRulesDetailItems.Horizontal(frame)) writer.WriteNumberValue(point.Z);
        writer.WriteEndArray();
    }

    public static string CalloutJson(string parentUid, DetailViewFrame frame, ObservedCallout observed)
    {
        var shown = CommandRulesCallout.Shown(frame, observed.CropMin, observed.CropMax);
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartObject("view");
            CommandReadbackViews.ViewMembers(writer, observed.View);
            writer.WriteString("parent_view_unique_id", parentUid);
            CommandReadbackViews.Text(writer, "parent_view_name", observed.ParentName);
            writer.WriteBoolean("crop_box_active", observed.CropActive);
            Corner(writer, "crop_min", frame, shown?.Min);
            Corner(writer, "crop_max", frame, shown?.Max);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }
}
