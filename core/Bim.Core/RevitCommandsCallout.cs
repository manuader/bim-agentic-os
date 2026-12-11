namespace Bim.Core;

// Drafting views and callouts (P9-18): signatures only, so the contract oracles compile and fail.
public sealed record ViewDraftingCreateArgs(ViewOptions Options) : RevitCommandArgs;
public sealed record ViewCalloutCreateArgs(string Parent, DetailPoint First, DetailPoint Second, ViewOptions Options) : RevitCommandArgs;

public static class RevitCalloutRules
{
    public static ((double X, double Y) Min, (double X, double Y) Max) CheckRectangle((double X, double Y) first, (double X, double Y) second, string field) => throw new NotImplementedException();
}

public static class RevitCalloutCodes
{
    public const string ParentNotCalloutCapable = "view_cannot_hold_callout";
}

public static partial class RevitCommandCatalogue
{
    public static IReadOnlyList<RevitCommandSpec> Callouts => Array.Empty<RevitCommandSpec>();
}
