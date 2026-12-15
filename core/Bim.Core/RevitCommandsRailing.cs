namespace Bim.Core;

// railing.create (P9-20): one sketched railing (Revit's Railing: Sketch Path) of a railing type along an open or closed
// path of lines and arcs in plan on a level, with a base offset and optionally hosted by a floor. Vendor-free like every
// RevitCommands*.cs file; the add-in executor (CommandsExecutorRailing.cs) consumes these types. P9-20 red: signatures only.

public abstract record RailingPathSegment(Point2 Start, Point2 End);
public sealed record RailingPathLine(Point2 Start, Point2 End) : RailingPathSegment(Start, End);
public sealed record RailingPathArc(Point2 Start, Point2 End, Point2 Mid, Point2 Center, Length Radius, Angle Sweep, bool CounterClockwise) : RailingPathSegment(Start, End);
public sealed record RailingCreateArgs(string Level, string Type, IReadOnlyList<RailingPathSegment> Path, bool Closed, Length BaseOffset, string? HostFloorUid) : RevitCommandArgs;

public static class RevitRailingRules
{
    public const string Command = "railing.create";
    public const int MinSegments = 0;
    public const int MaxSegments = 0;
    public const double ConnectToleranceMm = 0;
    public const double MinSegmentMm = 0;
    public const double ToleranceMm = 0;
    public static (IReadOnlyList<RailingPathSegment> Path, bool Closed) CheckPath(IReadOnlyList<RailingPathSegment> segments, string field) => (segments, false);
    public static double LengthMm(RailingPathSegment segment) => 0;
}

public static class RevitRailingCodes
{
    public const string TypeNotRailing = "";
    public const string HostNotFloor = "";
    public static IReadOnlyList<string> All { get; } = Array.Empty<string>();
}

public static partial class RevitCommandCatalogue
{
    public static IReadOnlyList<RevitCommandSpec> Railings { get; } = Array.Empty<RevitCommandSpec>();
}
