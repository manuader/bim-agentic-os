using Bim.Core;
namespace Bim.Revit;

// text_note.create, detail_line.create and filled_region.create (P9-16): view choice, where the requested points lie on
// the view's plane, readback checks and readback JSON, in millimetres. Autodesk-free on purpose: tests/revit-commands
// source-links this file. CommandsExecutorDetailItems.cs reads the Revit facts.

// A view of the document. PrimaryName: the view it is a dependent of, null when it is independent.
public sealed record DetailViewCandidate(string UniqueId, string Name, string ViewType, bool IsTemplate, string? PrimaryName = null);
// View.Origin (mm), RightDirection, UpDirection and ViewDirection (unit vectors, the last one toward the viewer).
public sealed record DetailViewFrame(Vec3 Origin, Vec3 Right, Vec3 Up, Vec3 Direction);
// What Revit holds. ViewUid: OwnerViewId. Points in model millimetres.
public sealed record ObservedTextNote(string UniqueId, string? ViewUid, string? TypeUid, string Text, Vec3 Point);
public sealed record ObservedDetailLine(string UniqueId, string? ViewUid, string? StyleUid, string? StyleName, bool Straight, Vec3 Start, Vec3 End);
public sealed record ObservedRegionEdge(bool Straight, Vec3 Start, Vec3 End);
public sealed record ObservedFilledRegion(string UniqueId, string? ViewUid, string? TypeUid, IReadOnlyList<IReadOnlyList<ObservedRegionEdge>> Loops);

public static class CommandRulesDetailItems
{
    public static string? Kind(string revitViewType) => null;
    public static int PickView(IReadOnlyList<DetailViewCandidate> views, string reference) => 0;
    public static Vec3 OnPlane(DetailViewFrame frame, DetailPoint point, string field) => frame.Origin;
    public static PlanPoint InView(DetailViewFrame frame, Vec3 point) => new(0, 0);
    public static IReadOnlyList<Vec3> LinesOnPlane(DetailViewFrame frame, DetailLineCreateArgs args) => Array.Empty<Vec3>();
    public static IReadOnlyList<Vec3> RegionOnPlane(DetailViewFrame frame, FilledRegionCreateArgs args) => Array.Empty<Vec3>();
}

public static class CommandReadbackDetailItems
{
    public static string? Text(string viewUid, string typeUid, string text, DetailViewFrame frame, Vec3 point, ObservedTextNote observed) => null;
    public static string? Lines(string viewUid, string? styleUid, DetailViewFrame frame, IReadOnlyList<Vec3> points, bool closed, IReadOnlyList<ObservedDetailLine> observed) => null;
    public static string? Region(string viewUid, string typeUid, DetailViewFrame frame, IReadOnlyList<Vec3> boundary, ObservedFilledRegion observed) => null;
    public static string TextJson(DetailViewFrame frame, ObservedTextNote observed) => """{"text_note":{"point":[]}}""";
    public static string LinesJson(DetailViewFrame frame, IReadOnlyList<Vec3> points, bool closed, IReadOnlyList<ObservedDetailLine> observed) => """{"detail_line":{"lines":[]}}""";
    public static string RegionJson(DetailViewFrame frame, IReadOnlyList<Vec3> boundary, ObservedFilledRegion observed) => """{"filled_region":{"edges":[]}}""";
}
