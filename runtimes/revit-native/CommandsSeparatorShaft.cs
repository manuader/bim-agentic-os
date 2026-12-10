using Bim.Core;
namespace Bim.Revit;

// room_separator.create and shaft.create (P9-11): rule and readback signatures only, not implemented yet.
public sealed record PlanViewCandidate(string UniqueId, string Name, string ViewType, bool IsTemplate, string? LevelUid);
public sealed record ObservedSeparatorLine(string UniqueId, string? Category, bool Straight, PlanPoint Start, double StartZ, PlanPoint End, double EndZ);
public sealed record ObservedShaft(string UniqueId, string? Category, string? HostUid, string? BaseLevelUid, string? TopLevelUid, double? BaseOffsetMm, double? TopOffsetMm, double? HeightMm, IReadOnlyList<(PlanPoint Start, PlanPoint End)> Edges);

public static class CommandRulesSeparatorShaft
{
    public static int PickPlan(IReadOnlyList<PlanViewCandidate> views, string levelUid) => -2;
    public static double ShaftHeightMm(string baseUid, double baseElevationMm, double baseOffsetMm, string topUid, double topElevationMm, double topOffsetMm) => double.NaN;
    public static IReadOnlyList<(PlanPoint Start, PlanPoint End)> RectangleEdges(PlanPoint a, PlanPoint b) => Array.Empty<(PlanPoint, PlanPoint)>();
}

public static class CommandReadbackSeparatorShaft
{
    public static string? Separator(RoomSeparatorCreateArgs args, double levelElevationMm, IReadOnlyList<ObservedSeparatorLine> observed) => "not implemented";
    public static string? Shaft(string baseLevelUid, string topLevelUid, double heightMm, ShaftCreateArgs args, ObservedShaft observed) => "not implemented";
    public static string SeparatorJson(RoomSeparatorCreateArgs args, string levelUid, string planViewUid, IReadOnlyList<ObservedSeparatorLine> observed) => "{}";
    public static string ShaftJson(ShaftCreateArgs args, ObservedShaft shaft) => "{}";
}
