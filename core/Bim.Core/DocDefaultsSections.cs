using System.Globalization;
namespace Bim.Core;

// P4-79 opt-in default building sections. Vendor-free, BCL only, no BIM-IR or persisted format change. Contract:
// docs/contracts/module-contracts.md, "Default building sections (P4-79)".
//
// Sections: one "section" DocView per building, false by default (DocDefaults.From(project) is unchanged).
public sealed record DocDefaultsOptions
{
    public bool Sections { get; init; }
}

// Buildings: every wall of the project with valid geometry and an axis longer than Tolerance, joined into components as
// P4-06 joins a level's walls (an axis endpoint of one within Tolerance of the other's axis), over all levels at once
// (stacked storeys share axes, so they join). A component of two or more walls is a building; a lone wall (a
// free-standing site wall) is not. Its key wall is its first wall by id ("D", ordinal), so keys hold under geometry
// edits that keep the components and under any element order.
// Items: DocView "section-<key:N>", kind section, Elements = the building's walls by id, name "Section i" with i
// numbering buildings 1..n in key order, scale DocDefaults.PlanScale, DepthMetres 0 (the cut covers exactly the box);
// DocRegeneration derives the cut from those walls (a multi-wall section). One sheet "sheet-sections", number A300,
// name Sections, only when there is a building; placements "place-section-<key:N>" at (150 + 250 (i - 1), 300) mm.
static class DocDefaultsSections
{
    public const string SheetKey = "sheet-sections";
    public const string SheetNumber = "A300";
    public const string SheetName = "Sections";
    const double Tolerance = 1e-6;

    static string K(Guid id) => id.ToString("N");
    static double Length(double[] g) => Math.Sqrt((g[2] - g[0]) * (g[2] - g[0]) + (g[3] - g[1]) * (g[3] - g[1]));

    static bool OnSegment(double px, double py, double[] g)
    {
        double rx = g[2] - g[0], ry = g[3] - g[1];
        var t = Math.Clamp(((px - g[0]) * rx + (py - g[1]) * ry) / (rx * rx + ry * ry), 0, 1);
        double cx = g[0] + rx * t - px, cy = g[1] + ry * t - py;
        return Math.Sqrt(cx * cx + cy * cy) <= Tolerance;
    }

    static bool Touch(double[] a, double[] b) =>
        OnSegment(a[0], a[1], b) || OnSegment(a[2], a[3], b) || OnSegment(b[0], b[1], a) || OnSegment(b[2], b[3], a);

    // walls: every wall of the project, ordered by id ("D", ordinal).
    public static void Add(IReadOnlyList<Element> walls, List<DocView> views, List<DocSheet> sheets, List<DocPlacement> placements)
    {
        var usable = walls.Where(wall => wall.GeometryMetres.All(double.IsFinite) && GeometryCodec.IsValidWall(wall.GeometryMetres) && Length(wall.GeometryMetres) > Tolerance).ToArray();
        var parent = Enumerable.Range(0, usable.Length).ToArray();
        int Root(int index)
        {
            while (parent[index] != index) index = parent[index] = parent[parent[index]];
            return index;
        }
        for (var i = 0; i < usable.Length; i++)
            for (var j = i + 1; j < usable.Length; j++)
                if (Touch(usable[i].GeometryMetres, usable[j].GeometryMetres)) parent[Root(i)] = Root(j);
        var component = Enumerable.Range(0, usable.Length).Select(Root).ToArray();
        // Members ascending, buildings by their first member: the first wall by id is the key, buildings in key order.
        var buildings = Enumerable.Range(0, usable.Length).GroupBy(index => component[index]).Select(group => group.Order().ToArray())
            .Where(members => members.Length >= 2).OrderBy(members => members[0]).ToArray();
        if (buildings.Length == 0) return;
        for (var i = 0; i < buildings.Length; i++)
        {
            var key = K(usable[buildings[i][0]].Id);
            views.Add(new DocView("section-" + key, "section", buildings[i].Select(member => usable[member].Id).ToArray(),
                "Section " + (i + 1).ToString(CultureInfo.InvariantCulture), DocDefaults.PlanScale, 0, null));
            placements.Add(new DocPlacement("place-section-" + key, SheetKey, "section-" + key, 150 + 250 * i, 300));
        }
        sheets.Add(new DocSheet(SheetKey, SheetNumber, SheetName));
    }
}
