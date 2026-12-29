namespace Bim.Core;

// P4-79 opt-in default building sections (stub).
public sealed record DocDefaultsOptions
{
    public bool Sections { get; init; }
}

static class DocDefaultsSections
{
    public static void Add(IReadOnlyList<Element> walls, List<DocView> views, List<DocSheet> sheets, List<DocPlacement> placements)
    {
    }
}
