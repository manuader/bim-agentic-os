using System.Text.Json;
using System.Text.RegularExpressions;
namespace Bim.Core;

// Family commands: family.load and family_instance.place, plus the family category vocabulary query.family_symbols
// uses. Same envelope (protocol_version 1), schema subset, unit rules, copies-only guard and operation_id receipts as
// the earlier catalogue parts. family.load additionally reads a file: its path must lie under the repository's
// .bim/families or a read-only content library listed in config/revit-content-libraries.txt (the Revit 2025
// library by default; the path is data, so Core names no vendor), with no link on the way, which the
// client (RevitCommandService) and the add-in executor (CommandsExecutorFamilies.cs) both check. Vendor-free like
// every RevitCommands*.cs file.

// Path: the absolute .rfa path as given; FamilyName: its file name without .rfa, the name Revit gives the family.
public sealed record FamilyLoadArgs(string Path, string FamilyName, bool Overwrite) : RevitCommandArgs;
// A non-hosted family instance of a symbol of Category at a plan point on Level, Offset above it (Revit's Elevation
// from Level), turned by Rotation about the vertical axis through the point.
public sealed record FamilyInstancePlaceArgs(string Category, string Symbol, string Level, Point2 Point, Length Offset, Angle Rotation) : RevitCommandArgs
{
    // P9-17, architectural columns only (category column): the level the top is attached to and the offset from it;
    // Level and Offset are then the column's base level and base offset. Null and 0 for every other category.
    public string? TopLevel { get; init; }
    public Length TopOffset { get; init; }
}

// P9-17: typed refusals of the family commands answered by the add-in.
public static class RevitFamilyCodes
{
    // A column type of the other column category: a structural column asked as an architectural one, or the reverse.
    public const string ColumnCategoryMismatch = "column_category_mismatch";
}

public static class RevitFamilyRules
{
    // query.family_symbols categories (door and window first, as before); names and BuiltInCategory as in the element
    // query vocabulary (RevitElementQueryRules.Categories).
    public static IReadOnlyList<string> SymbolCategories { get; } = new[]
    {
        "door", "window", "column", "structural_column", "structural_framing", "generic_model", "specialty_equipment", "furniture",
        "lighting_fixture", "plumbing_fixture", "mechanical_equipment", "casework", "planting", "site", "entourage", SlabEdge, Railing,
    };

    // P9-19: slab edge types (OST_EdgeSlab) are element types, not family symbols; query.family_symbols lists them in the
    // same row shape for slab_edge.create.
    public const string SlabEdge = "slab_edge";
    // P9-20: railing types (OST_StairsRailing) are element types too; listed in the same row shape for railing.create.
    public const string Railing = "railing";

    // family_instance.place categories: model families placed free on a level, without a host. Planting (RPC trees
    // and shrubs), site and entourage stand on terrain through offset_mm: the caller gives the terrain height above
    // the level (no toposolid host). P9-17: column (architectural columns, OST_Columns) also takes a top level.
    public static IReadOnlyList<string> PlaceableCategories { get; } = new[]
    {
        "generic_model", "specialty_equipment", "furniture", "lighting_fixture", "plumbing_fixture", "mechanical_equipment", "casework", "planting", "site", "entourage", ArchitecturalColumn,
    };

    // The architectural column category (OST_Columns); structural columns stay structural_column (OST_StructuralColumns),
    // placed by structural_column.create.
    public const string ArchitecturalColumn = "column";

    public const double MaxRotationDegrees = 360;

    public static string BuiltInCategory(string category)
    {
        if (!SymbolCategories.Contains(category, StringComparer.Ordinal)) throw new RevitCommandException(RevitCommandCodes.ArgsInvalid, "args.category", "not a family category: " + category);
        return RevitElementQueryRules.BuiltInCategory(category, "args.category");
    }

    // The family category name for a BuiltInCategory name, or null when it is not one of SymbolCategories.
    public static string? FriendlyCategory(string? builtInCategory) =>
        builtInCategory is null ? null : SymbolCategories.FirstOrDefault(category => RevitElementQueryRules.BuiltInCategory(category, "category") == builtInCategory);
}

// Where family.load may read from. Pure text and link decisions; the probe supplies the file-system facts.
public static class RevitFamilySourceGuard
{
    public const string RepositoryFamiliesDirectory = ".bim/families";
    // Tracked repository file listing the read-only content library roots, one absolute path per line (blank lines
    // and # comments ignored; same entry rules as the enabled-roots allowlist).
    public const string ContentLibrariesFile = "config/revit-content-libraries.txt";
    // Manufacturer families are typically a few MB; anything above 100 MiB is refused.
    public const long MaxFamilyBytes = 100L * 1024 * 1024;

    static readonly Regex ShortName = new(@"~[0-9]", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    // <repository>/.bim/families (when the repository is known), then the content libraries.
    public static IReadOnlyList<string> Roots(string? repositoryDirectory, IReadOnlyList<string> contentLibraries) => repositoryDirectory is null
        ? contentLibraries.ToArray()
        : new[] { Path.Combine(repositoryDirectory, ".bim", "families") }.Concat(contentLibraries).ToArray();

    // The last path segment without its .rfa extension.
    public static string FamilyName(string path)
    {
        var name = path.Split('/', '\\').Last();
        return name.EndsWith(".rfa", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

    // Shape rules the binder applies; null when the path is acceptable text.
    public static string? PathProblem(string path)
    {
        if (!RevitCopiesGuard.IsAbsoluteNormalized(path)) return "absolute path without . or .. segments, device prefixes or ':' streams required";
        if (!path.EndsWith(".rfa", StringComparison.OrdinalIgnoreCase)) return "a Revit family file (.rfa) is required";
        if (FamilyName(path).Trim().Length == 0) return "the family file needs a name before .rfa";
        // An 8.3 short name (PROGRA~1) is another spelling of a directory; only long names compare against the roots.
        if (path.Split('/', '\\').Any(segment => ShortName.IsMatch(segment))) return "8.3 short names (with ~ and a digit) are not accepted; give the long path";
        return null;
    }

    // Null when allowed, else the reason (the caller reports family_source_refused at args.path). The family must lie
    // strictly inside one root (whole segments, the copies guard's case rules), and no component from that root down
    // to the file may be a symlink or junction, nor the file a hard link (same rule as RevitLinkGuard).
    public static string? Check(string path, IReadOnlyList<string> roots, RevitFileSystemProbe probe)
    {
        if (PathProblem(path) is { } problem) return problem;
        var root = roots.Where(candidate => RevitCopiesGuard.IsUnder(path, candidate) && !RevitCopiesGuard.IsUnder(candidate, path)).FirstOrDefault();
        if (root is null) return "families load only from the repository's " + RepositoryFamiliesDirectory + " folder or a content library listed in " + ContentLibrariesFile + " (" + string.Join("; ", roots) + "); copy the .rfa into " + RepositoryFamiliesDirectory;
        if (RevitLinkGuard.Check(path, root, probe) is not null) return "a symlink, junction or hard link between " + root + " and the family file";
        return null;
    }

    // length: the file size in bytes, null when the file does not exist or cannot be read.
    public static string? SizeProblem(long? length) => length switch
    {
        null => "family file not found or unreadable",
        <= 0 => "the family file is empty",
        > MaxFamilyBytes => "the family file is larger than 100 MiB",
        _ => null,
    };
}

public static partial class RevitCommandCatalogue
{
    // Built on first use, after every static field of every part exists (the v1 schema helpers are reused).
    static readonly Lazy<IReadOnlyList<RevitCommandSpec>> FamilySpecs = new(BuildFamilies);

    public static IReadOnlyList<RevitCommandSpec> Families => FamilySpecs.Value;

    static string FamilyCategoryEnum(IEnumerable<string> categories) => string.Join(",", categories.Select(category => "\"" + category + "\""));

    static IReadOnlyList<RevitCommandSpec> BuildFamilies()
    {
        var load = Fill("""{"type":"object","properties":{"path":{"type":"string","description":"Absolute path of the .rfa file, under the repository's .bim/families folder or a content library listed in @1@ (long names, no links)","minLength":5,"maxLength":1024,"pattern":"@0@"},"overwrite":{"type":"boolean","description":"Reload a family of the same name that is already loaded, overwriting its parameter values; default false (an already loaded family is left unchanged and read back)"}},"required":["path"],"additionalProperties":false}""",
            NoControl, RevitFamilySourceGuard.ContentLibrariesFile);

        var place = Fill("""{"type":"object","properties":{"category":{"type":"string","description":"Family category of the type; column is an architectural column (Columns), not a structural one","enum":[@0@]},"symbol":@1@,"level":@2@,"point":@3@,"offset_mm":{"type":"number","description":"Elevation of the instance above the level in millimetres (Revit Elevation from Level; on terrain, the terrain height above the level; for a column, its Base Offset); may be negative, at most 9144000 either way; default 0"},"rotation_deg":{"type":"number","description":"Rotation about the vertical axis through the point, counter-clockwise in degrees, from -360 to 360; default 0"},"top_level":@4@,"top_offset_mm":{"type":"number","description":"Architectural column only: Top Offset from top_level in millimetres; may be negative, at most 9144000 either way; default 0"}},"required":["category","symbol","level","point"],"additionalProperties":false}""",
            FamilyCategoryEnum(RevitFamilyRules.PlaceableCategories), Reference("Family type: Family: Type, type name or UniqueId from revit_query_family_symbols (for category column: an architectural column type listed with category column)"),
            Reference("Level: name or UniqueId from revit_query_levels (for a column: its base level)"), Point,
            Reference("Architectural column only, and required for it: the level its top is attached to, another level than level; name or UniqueId from revit_query_levels"));

        return new[]
        {
            new RevitCommandSpec("family.load", true, "Load a Revit family (.rfa) into the document from an absolute path under the repository's .bim/families folder or a read-only content library listed in " + RevitFamilySourceGuard.ContentLibrariesFile + " (by default the Revit 2025 library under ProgramData); links and files over 100 MiB are refused; a family already loaded is left unchanged unless overwrite is true; reads back the family, its category and its types with UniqueIds. Allowed only on enabled test copies.", load, BindFamilyLoad),
            new RevitCommandSpec("family_instance.place", true, "Place one non-hosted, level-based family instance (generic model, specialty equipment, furniture, lighting, plumbing, mechanical equipment, casework, planting, site, entourage, architectural column) of a loaded type at a plan point in millimetres on a level, offset_mm above it (for a tree on sloping terrain: the terrain height above the level) and rotated rotation_deg about the vertical; families that need a host (wall, ceiling, floor or face based) are refused. An architectural column (category column) stands from level plus offset_mm up to top_level plus top_offset_mm; a structural column type is refused here (use structural_column.create). Allowed only on enabled test copies.", place, BindFamilyInstancePlace),
        };
    }

    static RevitCommandArgs BindFamilyLoad(JsonElement args)
    {
        var path = args.GetProperty("path").GetString()!;
        if (RevitFamilySourceGuard.PathProblem(path) is { } problem) throw new RevitCommandException(RevitCommandCodes.ArgsInvalid, "args.path", problem);
        var overwrite = args.TryGetProperty("overwrite", out var flag) && flag.GetBoolean();
        return new FamilyLoadArgs(path, RevitFamilySourceGuard.FamilyName(path), overwrite);
    }

    static RevitCommandArgs BindFamilyInstancePlace(JsonElement args)
    {
        var point = Coordinates(args, "point", "args.point");
        var offset = OptionalOffset(args, "offset_mm");
        var rotation = Angle.FromDegrees(0);
        if (args.TryGetProperty("rotation_deg", out var rotationElement))
        {
            var degrees = Number(rotationElement);
            rotation = RevitUnits.Degrees(degrees, "args.rotation_deg");
            if (Math.Abs(degrees) > RevitFamilyRules.MaxRotationDegrees) throw new RevitCommandException(RevitCommandCodes.AngleInvalid, "args.rotation_deg", "rotation beyond 360 degrees either way");
        }
        var category = args.GetProperty("category").GetString()!;
        var level = args.GetProperty("level").GetString()!;
        // P9-17: only an architectural column has a top; it needs one, on another level.
        string? topLevel = args.TryGetProperty("top_level", out var topElement) ? topElement.GetString() : null;
        if (category != RevitFamilyRules.ArchitecturalColumn)
        {
            if (topLevel is not null) throw new RevitCommandException(RevitCommandCodes.ArgsInvalid, "args.top_level", "only an architectural column (category column) takes top_level; a " + category + " family stands on one level");
            if (args.TryGetProperty("top_offset_mm", out _)) throw new RevitCommandException(RevitCommandCodes.ArgsInvalid, "args.top_offset_mm", "only an architectural column (category column) takes top_offset_mm");
        }
        else
        {
            if (topLevel is null) throw new RevitCommandException(RevitCommandCodes.ArgsInvalid, "args.top_level", "an architectural column (category column) needs top_level, the level its top is attached to");
            if (string.Equals(level, topLevel, StringComparison.Ordinal)) throw new RevitCommandException(RevitCommandCodes.LevelsNotDistinct, "args.top_level", "level (the column base) and top_level must name different levels");
        }
        var topOffset = OptionalOffset(args, "top_offset_mm");
        return new FamilyInstancePlaceArgs(category, args.GetProperty("symbol").GetString()!, level, ToPoint(point), offset, rotation) { TopLevel = topLevel, TopOffset = topOffset };
    }
}
