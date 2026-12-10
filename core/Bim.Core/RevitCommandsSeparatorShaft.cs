namespace Bim.Core;

// room_separator.create and shaft.create (P9-11): contract types only, not offered yet.
public sealed record RoomSeparatorCreateArgs(string Level, IReadOnlyList<Point2> Points, bool Closed) : RevitCommandArgs;
public sealed record ShaftCreateArgs(string BaseLevel, string TopLevel, Length BaseOffset, Length TopOffset, IReadOnlyList<Point2> Boundary) : RevitCommandArgs;

public static partial class RevitCommandCatalogue
{
    public static IReadOnlyList<RevitCommandSpec> SeparatorShaft { get; } = Array.Empty<RevitCommandSpec>();
}
