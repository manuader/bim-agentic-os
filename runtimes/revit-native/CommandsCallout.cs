using Bim.Core;
namespace Bim.Revit;

// view.create_callout (P9-18): signatures only, so the contract oracles compile and fail.
public sealed record CalloutParentCandidate(string UniqueId, string Name, string ViewType, bool IsTemplate);
public sealed record CalloutRectangle(Vec3 Min, Vec3 Max);
public sealed record ObservedCallout(ObservedView View, string? ParentName, bool CropActive, Vec3? CropMin, Vec3? CropMax);

public static class CommandRulesCallout
{
    public static string? Kind(string revitViewType) => throw new NotImplementedException();
    public static string? Refusal(CalloutParentCandidate view) => throw new NotImplementedException();
    public static int PickParent(IReadOnlyList<CalloutParentCandidate> views, string reference) => throw new NotImplementedException();
    public static string CalloutViewType(string typeViewFamily, string parentViewType, string typeName) => throw new NotImplementedException();
    public static CalloutRectangle Rectangle(DetailViewFrame frame, ViewCalloutCreateArgs args) => throw new NotImplementedException();
    public static Vec3 FromView(DetailViewFrame frame, PlanPoint shown) => throw new NotImplementedException();
    public static (PlanPoint Min, PlanPoint Max)? Shown(DetailViewFrame frame, Vec3? cropMin, Vec3? cropMax) => throw new NotImplementedException();
}

public static class CommandReadbackCallout
{
    public const double ToleranceMm = 0.5;
    public static string? Callout(ViewCalloutCreateArgs args, string viewType, string typeUid, string? templateUid, string? levelUid, string parentName, DetailViewFrame frame, CalloutRectangle requested, ObservedCallout observed) => throw new NotImplementedException();
    public static string CalloutJson(string parentUid, DetailViewFrame frame, ObservedCallout observed) => throw new NotImplementedException();
}
