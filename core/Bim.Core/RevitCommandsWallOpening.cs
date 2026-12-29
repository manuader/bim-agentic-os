namespace Bim.Core;

// wall_opening.create (P9-80): one rectangular opening cut through an existing straight wall. Signatures only (red):
// the catalogue entry, its binder and the rules follow.

// The opening in the wall's own frame, in millimetres: Offset along the wall's location line from its start (its first
// end), Width along it from there; Bottom and Top above the wall's base (its base level plus its Base Offset).
public sealed record WallOpeningCreateArgs(string WallUid, Length Offset, Length Width, Length Bottom, Length Top) : RevitCommandArgs;

public static class RevitWallOpeningRules
{
    public const string Command = "wall_opening.create";
    public const double MinSizeMm = 0;
    public const double ToleranceMm = 0;
}

public static class RevitWallOpeningCodes
{
    public const string HostNotWall = "";
    public const string HostWallCurved = "";
    public const string OpeningOutsideWall = "";

    public static IReadOnlyList<string> All { get; } = Array.Empty<string>();
}

public static partial class RevitCommandCatalogue
{
    public static IReadOnlyList<RevitCommandSpec> WallOpenings { get; } = Array.Empty<RevitCommandSpec>();
}
