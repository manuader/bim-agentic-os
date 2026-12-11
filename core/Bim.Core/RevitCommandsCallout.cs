using System.Globalization;
using System.Text.Json;
namespace Bim.Core;

// Drafting views and callouts (P9-18): view.create_drafting makes an empty drafting view; view.create_callout makes a
// callout of a floor plan, ceiling plan or section, cropped to a rectangle drawn on that parent view. Same envelope
// (protocol_version 1), schema subset, unit rules, copies-only guard and operation_id receipts as the earlier catalogue
// parts. Vendor-free like every RevitCommands*.cs file; the add-in executor (CommandsExecutorCallout.cs) consumes these
// types. Legends are not made by these commands.

// Options.Name is always given: a drafting view has nothing but its name to be found by.
public sealed record ViewDraftingCreateArgs(ViewOptions Options) : RevitCommandArgs;
// Parent: name, "kind: name" or UniqueId of a floor plan, ceiling plan or section. First and Second: opposite corners of
// the rectangle in model millimetres, [x, y] for a plan and [x, y, z] for a section, as the detail item points of P9-16
// (moved straight onto the parent's plane). Options.Type null: the parent's own view family type.
public sealed record ViewCalloutCreateArgs(string Parent, DetailPoint First, DetailPoint Second, ViewOptions Options) : RevitCommandArgs;

public static class RevitCalloutRules
{
    // The rectangle as the parent view shows it (x right, y up; x and y of the model in a plan): both sides at least
    // 1.2 mm and at most Revit's 30000 ft. Returns its low and high corners, whatever order the corners were given in.
    public static ((double X, double Y) Min, (double X, double Y) Max) CheckRectangle((double X, double Y) first, (double X, double Y) second, string field)
    {
        double width = Math.Abs(second.X - first.X), height = Math.Abs(second.Y - first.Y);
        if (!(width >= RevitCommandGeometry.MinSegmentMm) || !(height >= RevitCommandGeometry.MinSegmentMm))
            throw new RevitCommandException(RevitCommandCodes.LengthInvalid, field, "the rectangle is " + F(width) + " mm wide and " + F(height) + " mm high as the parent view shows it; both sides must be at least 1.2 mm");
        if (width > RevitCommandGeometry.MaxRevitLengthMm || height > RevitCommandGeometry.MaxRevitLengthMm)
            throw new RevitCommandException(RevitCommandCodes.LengthInvalid, field, "the rectangle is wider or higher than 9144000 mm (Revit's 30000 ft limit)");
        return ((Math.Min(first.X, second.X), Math.Min(first.Y, second.Y)), (Math.Max(first.X, second.X), Math.Max(first.Y, second.Y)));
    }

    static string F(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}

// Executor-produced: only Revit knows what kind of view the parent reference names.
public static class RevitCalloutCodes
{
    // The parent takes no callout from this command (3D view, elevation, drafting view, legend, sheet, schedule, view
    // template ...); nothing is created.
    public const string ParentNotCalloutCapable = "view_cannot_hold_callout";
}

public static partial class RevitCommandCatalogue
{
    // Built on first use, after every static field of every part exists (the v1 schema helpers are reused).
    static readonly Lazy<IReadOnlyList<RevitCommandSpec>> CalloutSpecs = new(BuildCallouts);

    public static IReadOnlyList<RevitCommandSpec> Callouts => CalloutSpecs.Value;

    static IReadOnlyList<RevitCommandSpec> BuildCallouts()
    {
        const string Scale = """{"type":"integer","description":"View scale denominator N for 1:N, 1 to 24000; omit to keep the one Revit gives; not together with view_template"}""";
        const string Corner = """{"type":"array","description":"[x, y] for a plan, [x, y, z] for a section (z as a level's project elevation); model millimetres, moved straight onto the parent's plane","items":{"type":"number"},"minItems":2,"maxItems":3}""";
        var name = Text("View name; unique among views of its type and view templates, ignoring case; none of \\\\ : { } [ ] | ; < > ? ` ~ and no leading or trailing space", 256);
        var template = Reference("View template: name or UniqueId from revit_query_view_templates, of the same view type; optional");
        var drafting = Fill("""{"type":"object","properties":{"name":@0@,"type":@1@,"view_template":@2@,"scale":@3@},"required":["name"],"additionalProperties":false}""",
            name, Reference("Drafting view family type: name or UniqueId from revit_query_view_family_types; default: the document's only Drafting type"), template, Scale);
        var callout = Fill("""{"type":"object","properties":{"parent":@0@,"rectangle":{"type":"array","description":"Two opposite corners of the callout's crop region, in any order; each side at least 1.2 mm as the parent shows it","items":@1@,"minItems":2,"maxItems":2},"name":@2@,"type":@3@,"view_template":@4@,"scale":@5@},"required":["parent","rectangle"],"additionalProperties":false}""",
            Reference("Parent view: name, kind: name (for example floor_plan: Level 1 or section: Corte A) or UniqueId of a floor plan, ceiling plan or section; not 3D views, elevations, drafting views, legends, sheets, schedules or view templates"),
            Corner, Text("View name; optional; unique among views of its type and view templates, ignoring case; none of \\\\ : { } [ ] | ; < > ? ` ~ and no leading or trailing space; default: the name Revit gives", 256),
            Reference("View family type of the callout: name or UniqueId from revit_query_view_family_types, a Detail type or one of the parent's family (FloorPlan, CeilingPlan or Section); default: the parent's own type"),
            template, Scale);
        return new[]
        {
            new RevitCommandSpec("view.create_drafting", true, "Create an empty drafting view with a name and an optional scale, view family type or view template. The view, its type, name and scale are read back. Allowed only on enabled test copies.", drafting, BindViewDrafting),
            new RevitCommandSpec("view.create_callout", true, "Create a callout of a floor plan, ceiling plan or section, cropped to a rectangle given by two opposite corners in model millimetres ([x, y] in a plan, [x, y, z] in a section), with an optional name, scale, view family type (Detail or the parent's family) or view template. "
                + "A parent that takes no callout (3D view, elevation, drafting view, legend, sheet ...) is refused. The view type, parent, crop rectangle, name and scale are read back. Allowed only on enabled test copies.", callout, BindViewCallout),
        };
    }

    static RevitCommandArgs BindViewDrafting(JsonElement args) => new ViewDraftingCreateArgs(BindViewOptions(args));

    static RevitCommandArgs BindViewCallout(JsonElement args)
    {
        var corners = BindDetailPoints(args, "rectangle");
        // In a plan the rectangle is already what the parent shows; in a section the add-in checks it on the parent's plane.
        if (corners[0].Z is null)
        {
            var flat = Flat(corners);
            RevitCalloutRules.CheckRectangle(flat[0], flat[1], "args.rectangle");
        }
        return new ViewCalloutCreateArgs(args.GetProperty("parent").GetString()!, corners[0], corners[1], BindViewOptions(args));
    }
}
