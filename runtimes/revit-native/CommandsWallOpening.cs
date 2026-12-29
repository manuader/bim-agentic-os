using Bim.Core;
namespace Bim.Revit;

// wall_opening.create (P9-80) executor decisions, readback check and readback JSON. Signatures only (red).

public sealed record WallOpeningHostFacts(string UniqueId, string? NotWallKind, string? WallKind, bool HasLocationCurve, bool Straight);
public sealed record WallOpeningBoxMm(double UMin, double UMax, double ZMin, double ZMax);
public sealed record ObservedWallOpening(string UniqueId, string? HostUid, bool IsRectBoundary, string? BoxSource, WallOpeningBoxMm? Box);

public static class CommandRulesWallOpening
{
    public const string BoundaryRectSource = "";
    public const string BoundingBoxSource = "";

    public static void CheckHost(WallOpeningHostFacts host) => throw new NotImplementedException();
    public static WallOpeningBoxMm Requested(WallOpeningCreateArgs args) => throw new NotImplementedException();
    public static void CheckBox(WallOpeningBoxMm box, double wallLengthMm, double? wallHeightMm) => throw new NotImplementedException();
    public static WallOpeningBoxMm Box(IEnumerable<(double U, double Z)> corners) => throw new NotImplementedException();
}

public static class CommandReadbackWallOpening
{
    public static string? Opening(string wallUid, WallOpeningBoxMm requested, ObservedWallOpening observed) => throw new NotImplementedException();
    public static string OpeningJson(ObservedWallOpening observed, double wallLengthMm, double? wallHeightMm) => throw new NotImplementedException();
}
