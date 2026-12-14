using System.Globalization;
namespace Bim.Core;

// P9-21 element.array: Revit's Array of 1 to 100 existing elements (by UniqueId), linear by one [dx, dy, dz] millimetre
// step from each member to the next, or radial about one vertical axis through a plan point by one angle in degrees from
// each member to the next (counter-clockwise seen from above when positive), count members in all (the originals are
// the first member), grouped (Revit's Group and Associate: each member is a model group and the array stays editable)
// or not (independent copies). Same envelope (protocol_version 1), schema subset, unit rules, copies-only guard and
// operation_id receipts as the earlier catalogue parts, which are unchanged. A command.batch step. Vendor-free like every
// RevitCommands*.cs file; the add-in executor (CommandsExecutorArray.cs) consumes these types and refuses, with the
// move/copy codes (RevitTransformCodes: pinned, view-specific, group member, host missing) and the code below, elements
// it cannot array and read back.

public abstract record ArrayLayout;
// Vector: from each member to the next (Revit's "Move To: 2nd").
public sealed record LinearArrayLayout(TranslationVector Vector) : ArrayLayout;
// Angle: from each member to the next about the vertical axis through Center; AngleDeg is angle_deg exactly as sent.
public sealed record RadialArrayLayout(Point2 Center, Angle Angle, double AngleDeg) : ArrayLayout;
// Count: members in all, the originals included (Revit's "Number").
public sealed record ElementArrayArgs(IReadOnlyList<string> ElementUids, int Count, bool Grouped, ArrayLayout Layout) : RevitCommandArgs;

public static class RevitArrayRules
{
    public const string Command = "element.array";
    public const int MinTargets = 1;
    public const int MaxTargets = 100;
    // The originals are the first member: fewer than 2 makes no copy.
    public const int MinCount = 2;
    public const int MaxCount = 100;
    // Elements one request may add: targets x (count - 1). More is refused before the pipe (split the request).
    public const int MaxNewElements = 1000;
    // Revit's short-curve tolerance: a shorter step could not be told apart from no step by the readback.
    public const double MinStepMm = RevitCommandGeometry.MinSegmentMm;
    // One kilometre from the originals to the last member at most (a units mistake beyond).
    public const double MaxExtentMm = 1_000_000;
    public const double MinAngleDeg = 0.01;
    // Exclusive: (count - 1) x angle_deg reaching a full turn would put a member on or past the originals.
    public const double MaxSweepDeg = 360;
    // Every copy is read back within this distance of where the array puts it.
    public const double ToleranceMm = 0.5;

    public static long NewElements(int targets, int count) => (long)targets * (count - 1);
}

// Refusals the add-in reports for a target it will not array (Field is args.element_uids[i]; Detail names the UniqueId).
// Executor-produced: the client cannot see these Revit facts.
public static class RevitArrayCodes
{
    // No location point, curve or sketch profile to copy and read back (a radial array also needs more than a box), a
    // hosted element without its host among the targets in a radial or grouped array, a turn the readback could not
    // tell from no turn, or Revit refused to array it.
    public const string ElementNotArrayable = "element_not_arrayable";
    public static IReadOnlyList<string> All { get; } = new[] { ElementNotArrayable };
}

public static partial class RevitCommandCatalogue
{
    // P9-21 red: signatures only, no catalogue entry yet.
    public static IReadOnlyList<RevitCommandSpec> Arrays { get; } = Array.Empty<RevitCommandSpec>();
}
