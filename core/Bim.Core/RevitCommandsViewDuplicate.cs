using System.Text.Json;
namespace Bim.Core;

// View duplicates (P9-15): view.duplicate makes one new view from an existing one, alone, with its annotations, or as a
// dependent of it. Same envelope (protocol_version 1), schema subset, copies-only guard and operation_id receipts as the
// earlier catalogue parts. Vendor-free like every RevitCommands*.cs file; the add-in executor
// (CommandsExecutorViewDuplicate.cs) consumes these types.

// View: name, "kind: name" or UniqueId. Mode: one of RevitViewDuplicateRules.Modes. Name null: Revit names the view.
public sealed record ViewDuplicateArgs(string View, string Mode, string? Name) : RevitCommandArgs;

public static class RevitViewDuplicateRules
{
    // Schema order.
    public static IReadOnlyList<string> Modes { get; } = new[] { "duplicate", "with_detailing", "as_dependent" };
}

// Executor-produced: only Revit knows which modes a view allows.
public static class RevitViewDuplicateCodes
{
    // View.CanViewBeDuplicated is false for args.mode; nothing is created.
    public const string ModeNotAllowed = "view_duplicate_mode_not_allowed";
}

public static partial class RevitCommandCatalogue
{
    // Built on first use, after every static field of every part exists (the v1 schema helpers are reused).
    static readonly Lazy<IReadOnlyList<RevitCommandSpec>> ViewDuplicateSpecs = new(BuildViewDuplicates);

    public static IReadOnlyList<RevitCommandSpec> ViewDuplicates => ViewDuplicateSpecs.Value;

    static IReadOnlyList<RevitCommandSpec> BuildViewDuplicates()
    {
        var schema = Fill("""{"type":"object","properties":{"view":@0@,"mode":{"type":"string","description":"duplicate: the model as the view shows it, without annotations; with_detailing: with a copy of its annotations; as_dependent: a dependent view that shares the annotations of this one, its primary view","enum":[@1@]},"name":@2@},"required":["view","mode"],"additionalProperties":false}""",
            Reference("View to duplicate: name, kind: name (for example floor_plan: Level 1) or UniqueId; 3D views, plans, sections, elevations, detail and drafting views and legends; not sheets, schedules or view templates"),
            string.Join(",", RevitViewDuplicateRules.Modes.Select(mode => "\"" + mode + "\"")),
            Text("Name of the new view; optional; unique among views of that type and view templates, ignoring case; none of \\\\ : { } [ ] | ; < > ? ` ~ and no leading or trailing space; default: the name Revit gives", 256));
        return new[]
        {
            new RevitCommandSpec("view.duplicate", true, "Duplicate a view: alone (duplicate), with its annotations (with_detailing) or as a dependent view of it (as_dependent), with an optional name. "
                + "A mode Revit does not allow for that view (for example a 3D view as_dependent) is refused naming the modes it allows. The new view, its primary view and how many annotations it owns are read back (a dependent view shows those its primary view owns); annotations Revit did not copy with_detailing are reported as a warning. Allowed only on enabled test copies.", schema, BindViewDuplicate),
        };
    }

    static RevitCommandArgs BindViewDuplicate(JsonElement args)
    {
        var name = args.TryGetProperty("name", out var text) ? text.GetString() : null;
        if (name is not null) CheckViewName(name, "args.name");
        return new ViewDuplicateArgs(args.GetProperty("view").GetString()!, args.GetProperty("mode").GetString()!, name);
    }
}
