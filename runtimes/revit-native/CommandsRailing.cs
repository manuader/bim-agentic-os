using Bim.Core;
namespace Bim.Revit;

// railing.create (P9-20): type choice, host check, path comparison, readback and JSON. Autodesk-free on purpose:
// tests/revit-commands source-links this file. P9-20 red: signatures only.

public sealed record RailingTypeCandidate(string UniqueId, string Name, string Family, bool IsRailing, string Kind);
public sealed record ObservedRailingCurve(string Kind, PlanPoint Start, PlanPoint End, PlanPoint? Mid, PlanPoint? Center, double? RadiusMm);
public sealed record ObservedRailing(string UniqueId, string? TypeUid, string? LevelUid, double? BaseOffsetMm, string? HostUid, IReadOnlyList<ObservedRailingCurve> Path);

public static class CommandRulesRailing
{
    public const double ToleranceMm = RevitRailingRules.ToleranceMm;
    public static int PickType(IReadOnlyList<RailingTypeCandidate> types, string reference) => 0;
    public static void CheckHost(string uniqueId, string? notFloor) { }
    public static RevitCommandException HostRefused(string uniqueId, string message) => new(RevitCommandCodes.ArgsInvalid);
    public static IReadOnlyList<ObservedRailingCurve> Expected(IReadOnlyList<RailingPathSegment> path) => Array.Empty<ObservedRailingCurve>();
    public static bool IsClosed(IReadOnlyList<ObservedRailingCurve> path) => false;
    public static string? ComparePath(IReadOnlyList<RailingPathSegment> path, bool closed, IReadOnlyList<ObservedRailingCurve> observed) => null;
}

public static class CommandReadbackRailing
{
    public const double OffsetToleranceMm = 0;
    public static string? Railing(RailingCreateArgs args, string levelUid, string typeUid, string? hostUid, ObservedRailing observed) => null;
    public static string RailingJson(ObservedRailing observed) => "{}";
}
