using System.Globalization;
using System.Text.Json;
namespace Bim.Core;

// Elevation views (P9-14): view.create_elevation puts one elevation marker on a level's floor plan and opens one to four
// of its sides as elevation views. Same envelope (protocol_version 1), schema subset, unit rules, copies-only guard and
// operation_id receipts as the earlier catalogue parts. Vendor-free like every RevitCommands*.cs file; the add-in
// executor (CommandsExecutorElevation.cs) consumes these types.

// Looking: where the view looks from the marker in project coordinates (north = +Y, east = +X), never the name of the
// facade it shows. Name null: Revit names the view.
public sealed record ElevationSide(string Looking, string? Name);
// Options.Name is always null: names are given per side. Type, template and scale apply to every side.
public sealed record ViewElevationCreateArgs(string Level, Point2 Point, IReadOnlyList<ElevationSide> Sides, ViewOptions Options) : RevitCommandArgs;

public static class RevitElevationRules
{
    // Revit needs a scale to create a marker; it is also the new views' scale when the request gives none and no template
    // may control it.
    public const int DefaultScale = 100;
    // Schema order; a marker has four sides.
    public static IReadOnlyList<string> Directions { get; } = new[] { "north", "east", "south", "west" };
}

// Executor-produced: the client cannot see where a side of the marker looks.
public static class RevitElevationCodes
{
    // The view Revit made for args.sides[i] looks another way than asked; everything is rolled back.
    public const string SideMismatch = "elevation_side_mismatch";
}

public static partial class RevitCommandCatalogue
{
    // Built on first use, after every static field of every part exists (the v1 schema helpers are reused).
    static readonly Lazy<IReadOnlyList<RevitCommandSpec>> ElevationSpecs = new(BuildElevations);

    public static IReadOnlyList<RevitCommandSpec> Elevations => ElevationSpecs.Value;

    static IReadOnlyList<RevitCommandSpec> BuildElevations()
    {
        var directions = string.Join(",", RevitElevationRules.Directions.Select(direction => "\"" + direction + "\""));
        var side = Fill("""{"type":"object","properties":{"looking":{"type":"string","description":"Where the view looks from the marker, in project coordinates (north = +Y, east = +X); a marker north of a building needs south to show its north facade","enum":[@0@]},"name":@1@},"required":["looking"],"additionalProperties":false}""",
            directions, Text("View name; optional; unique among elevations and view templates, ignoring case; none of \\\\ : { } [ ] | ; < > ? ` ~ and no leading or trailing space", 256));
        var schema = Fill("""{"type":"object","properties":{"level":@0@,"point":@1@,"sides":{"type":"array","description":"The sides of the marker to open as views, each direction once","items":@2@,"minItems":1,"maxItems":4},"type":@3@,"view_template":@4@,"scale":{"type":"integer","description":"View scale denominator N for 1:N, 1 to 24000, for every side; default @5@; not together with view_template"}},"required":["level","point","sides"],"additionalProperties":false}""",
            Reference("Level: name or UniqueId from revit_query_levels; it needs a floor plan view"), Point, side,
            Reference("Elevation view family type: name or UniqueId from revit_query_view_family_types; default: the document default elevation type"),
            Reference("View template for elevations: name or UniqueId from revit_query_view_templates; optional"),
            RevitElevationRules.DefaultScale.ToString(CultureInfo.InvariantCulture));
        return new[]
        {
            new RevitCommandSpec("view.create_elevation", true, "Create an elevation marker at a point in millimetres on a level's floor plan and one to four elevation views from it, each named by where it looks (north, east, south, west), with optional names, view family type, view template or scale. "
                + "The direction of every view is read back and a wrong one is rolled back. Allowed only on enabled test copies.", schema, BindViewElevation),
        };
    }

    static RevitCommandArgs BindViewElevation(JsonElement args)
    {
        var point = ToPoint(Coordinates(args, "point", "args.point"));
        var sides = new List<ElevationSide>();
        foreach (var item in args.GetProperty("sides").EnumerateArray())
        {
            var field = "args.sides[" + sides.Count + "]";
            var looking = item.GetProperty("looking").GetString()!;
            if (sides.Any(side => side.Looking == looking))
                throw new RevitCommandException(RevitCommandCodes.ArgsInvalid, field + ".looking", looking + " is given twice; a marker has one side per direction");
            var name = item.TryGetProperty("name", out var text) ? text.GetString() : null;
            if (name is not null)
            {
                CheckViewName(name, field + ".name");
                // As against the existing views: ignoring case.
                if (sides.Any(side => string.Equals(side.Name, name, StringComparison.OrdinalIgnoreCase)))
                    throw new RevitCommandException(RevitCommandCodes.ArgsInvalid, field + ".name", "two sides are named '" + name + "' (ignoring case)");
            }
            sides.Add(new ElevationSide(looking, name));
        }
        return new ViewElevationCreateArgs(args.GetProperty("level").GetString()!, point, sides.ToArray(), BindViewOptions(args));
    }
}
