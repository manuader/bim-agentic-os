using System.Globalization;
using System.Text.Json;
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
    // One kilometre from the originals to the last member at most (a units mistake beyond); in a radial array, from the
    // axis to any point of a target.
    public const double MaxExtentMm = 1_000_000;
    public const double MinAngleDeg = 0.01;
    // Exclusive: (count - 1) x angle_deg reaching a full turn would put a member on or past the originals.
    public const double MaxSweepDeg = 360;
    // Every copy is read back within this distance of where the array puts it.
    public const double ToleranceMm = 0.5;

    public static long NewElements(int targets, int count) => (long)targets * (count - 1);

    // P9-26/P9-29: value (above limit) to 0.001, or to as many more places as it takes to print it above the limit
    // (0.5004 is "0.5004" and 1000000.0004 is "1000000.0004", never the limit itself); past the 15 digits of a custom
    // format, the shortest round-trip text, which is the value itself and so above the limit.
    // P9-32: precondition, value and limit finite and value above limit; else ArgumentOutOfRangeException (a caller bug).
    public static string Above(double value, double limit)
    {
        if (!double.IsFinite(limit)) throw new ArgumentOutOfRangeException(nameof(limit), limit, "the limit must be finite");
        if (!double.IsFinite(value) || !(value > limit)) throw new ArgumentOutOfRangeException(nameof(value), value, "Above prints a finite value above its limit");
        return Places(value, text => text > limit);
    }

    // P9-32: value (below limit) printed below it the same way: a 1.19996 mm step is "1.19996", never "1.2", the 1.2 mm
    // minimum itself. Precondition, value and limit finite and value below limit; else ArgumentOutOfRangeException.
    // P9-35: minPlaces, the decimals tried first (5 for an angle in degrees).
    public static string Below(double value, double limit, int minPlaces = 3)
    {
        if (!double.IsFinite(limit)) throw new ArgumentOutOfRangeException(nameof(limit), limit, "the limit must be finite");
        if (!double.IsFinite(value) || !(value < limit)) throw new ArgumentOutOfRangeException(nameof(value), value, "Below prints a finite value below its limit");
        return Places(value, text => text < limit, minPlaces);
    }

    // P9-29: the figure of one of steps equal parts of a total above limit, printed so that steps x the printed figure
    // is still above limit (0.2502 mm per step for 2 steps and 0.5004 mm, never 0.25). P9-32: precondition, figure and
    // limit finite, steps at least 1 and figure x steps finite and above limit (so the round-trip text, the figure itself,
    // always qualifies); else ArgumentOutOfRangeException.
    public static string PerStep(double figure, int steps, double limit)
    {
        if (!double.IsFinite(limit)) throw new ArgumentOutOfRangeException(nameof(limit), limit, "the limit must be finite");
        if (steps < 1) throw new ArgumentOutOfRangeException(nameof(steps), steps, "at least one step");
        var total = figure * steps;
        if (!double.IsFinite(figure) || !double.IsFinite(total) || !(total > limit))
            throw new ArgumentOutOfRangeException(nameof(figure), figure, "PerStep prints a finite figure whose finite total over its steps is above the limit");
        return Places(figure, text => text * steps > limit);
    }

    // P9-35: the length of (x, y, z). Where the squares overflow or underflow it is scaled by its largest component, so it
    // is 0 only for a zero vector and not finite only when a component or the length itself is not.
    public static double Norm(double x, double y, double z = 0)
    {
        var plain = Math.Sqrt(x * x + y * y + z * z);
        if (double.IsFinite(plain) && plain >= 1e-100) return plain;
        var largest = Math.Max(Math.Abs(x), Math.Max(Math.Abs(y), Math.Abs(z)));
        if (largest == 0 || !double.IsFinite(largest)) return largest;
        x /= largest; y /= largest; z /= largest;
        return largest * Math.Sqrt(x * x + y * y + z * z);
    }

    // P9-35: a value other than zero is never printed as zero, and one past the 15 digits goes straight to round-trip text.
    static string Places(double value, Func<double, bool> enough, int minPlaces = 3)
    {
        for (var places = minPlaces; places <= 15 && Math.Abs(value) < 1e15; places++)
        {
            var text = value.ToString("0." + new string('#', places), CultureInfo.InvariantCulture);
            var printed = double.Parse(text, CultureInfo.InvariantCulture);
            if (enough(printed) && (printed != 0 || value == 0)) return text;
        }
        return value.ToString("R", CultureInfo.InvariantCulture);
    }
}

// Refusals the add-in reports for a target it will not array (Field is args.element_uids[i]; Detail names the UniqueId).
// Executor-produced: the client cannot see these Revit facts.
public static class RevitArrayCodes
{
    // No location point, curve or sketch profile to copy and read back (a radial array also needs more than a box), a
    // hosted or face-hosted element without its host among the targets in a radial or grouped array (or with it in a
    // grouped one), a radial reach past 1 km (the farthest point of an arc included) or not finite, a turn the
    // readback could not tell from no turn, or Revit refused to array it.
    public const string ElementNotArrayable = "element_not_arrayable";
    // More new elements than RevitArrayRules.MaxNewElements (the copies and the doors, windows and openings Revit copies
    // with their walls; the member groups and the array element are not counted): counted before the write from the
    // targets' inserts (P9-23), and again after it, when everything is rolled back.
    public const string ArrayTooLarge = "array_too_large";
    // P9-23: the active view cannot hold the array (none, a sheet, schedule, legend, drafting or other non-model view, a
    // perspective 3D view, or a section, elevation or detail view for a radial array or a step out of its plane);
    // checked before the write, first.
    public const string ViewCannotHoldArray = "view_cannot_hold_array";
    public static IReadOnlyList<string> All { get; } = new[] { ElementNotArrayable, ArrayTooLarge, ViewCannotHoldArray };
}

public static partial class RevitCommandCatalogue
{
    // Built on first use, after every static field of every part exists (the v1 schema helpers are reused).
    static readonly Lazy<IReadOnlyList<RevitCommandSpec>> ArraySpecs = new(BuildArrays);

    public static IReadOnlyList<RevitCommandSpec> Arrays => ArraySpecs.Value;

    static IReadOnlyList<RevitCommandSpec> BuildArrays()
    {
        static string Whole(int value) => value.ToString(CultureInfo.InvariantCulture);
        var schema = Fill("""{"type":"object","properties":{"element_uids":{"type":"array","description":"Elements to array, by UniqueId (from revit_query_elements), distinct, @0@ to @1@","items":@2@,"minItems":@0@,"maxItems":@1@},"count":{"type":"integer","description":"Members in all, the originals being the first one (Revit's Number): @3@ to @4@; element_uids x (count - 1) new elements, at most @5@"},"grouped":{"type":"boolean","description":"true: Revit's Group and Associate (each member becomes a model group, the originals included, and the array stays editable); false: independent copies"},"linear":{"type":"object","description":"A linear array: give linear or radial, not both","properties":{"vector_mm":{"type":"array","description":"Step [dx, dy, dz] in millimetres from each member to the next (Revit's Move To: 2nd), project coordinates; at least 1.2 mm, and (count - 1) steps at most 1000000 mm","items":{"type":"number"},"minItems":3,"maxItems":3}},"required":["vector_mm"],"additionalProperties":false},"radial":{"type":"object","description":"A radial array about the vertical axis through center: give linear or radial, not both","properties":{"center":@6@,"angle_deg":{"type":"number","description":"Angle in degrees from each member to the next, counter-clockwise seen from above when positive; at least 0.01 either way, and (count - 1) x angle_deg under 360 either way"}},"required":["center","angle_deg"],"additionalProperties":false}},"required":["element_uids","count","grouped"],"additionalProperties":false}""",
            Whole(RevitArrayRules.MinTargets), Whole(RevitArrayRules.MaxTargets), UniqueIdSchema, Whole(RevitArrayRules.MinCount), Whole(RevitArrayRules.MaxCount), Whole(RevitArrayRules.MaxNewElements), Point);
        return new[]
        {
            new RevitCommandSpec(RevitArrayRules.Command, true,
                "Array 1 to 100 elements (by UniqueId) like Revit's Array: linear by one [dx, dy, dz] millimetre step from each member to the next, or radial about the vertical axis through a plan point [x, y] by one angle in degrees from each member to the next, count members in all (the originals are the first), grouped (Group and Associate) or not. "
                + "The reply maps every copy to its source and member number (readback copies[].source_unique_id / step / copy_unique_id) and lists any extra element Revit copied with them (hosted doors and windows) in also_created; each copy must sit where the array puts it within 0.5 mm (a radial copy also turned by its angle) and the sources must not move, else everything is rolled back. "
                + "Example: five columns 3 m apart is element_uids [column], count 5, grouped false, linear {vector_mm: [3000, 0, 0]}; eight chairs round a table at (0, 0) is count 8, radial {center: [0, 0], angle_deg: 45}. "
                + "A count under 2, a zero step or angle, a radial array that turns a full circle or more, or more than 1000 new elements is refused before Revit; pinned, view-specific and group member elements and hosted elements whose host is missing are refused with typed codes, and elements that cannot be arrayed and read back (no location, a hosted or face-hosted element without its host in a radial or grouped array, a radial reach past 1 km counting the farthest point of an arc) are element_not_arrayable. "
                + "The doors, windows, openings and embedded walls Revit copies with their hosts (the host's inserts) are counted before the write towards the 1000 new elements (array_too_large); anything else Revit copies is caught after the write, when everything is rolled back. The array is made in the active view: none, a sheet, schedule, legend or drafting view, a perspective 3D view, a section, elevation or detail view whose direction cannot be read (zero, not finite or made only of subnormal components), or for a radial array (a detail view looking straight down or up is held like a plan), or for a step that would put the last member more than 0.5 mm out of its plane, is view_cannot_hold_array (open a plan or 3D view). Allowed only on enabled test copies.",
                schema, BindArray),
        };
    }

    // Distinct UniqueIds, a whole count from 2 to 100 with at most 1000 new elements, grouped, and exactly one layout.
    static RevitCommandArgs BindArray(JsonElement args)
    {
        var uids = DistinctUniqueIds(args.GetProperty("element_uids"), "args.element_uids", null);
        var countElement = args.GetProperty("count");
        if (!countElement.TryGetInt32(out var count) || count < RevitArrayRules.MinCount || count > RevitArrayRules.MaxCount)
            throw new RevitCommandException(RevitCommandCodes.ArgsInvalid, "args.count", "a whole number of members from 2 to 100, the originals being the first (a count under 2 makes no copy)");
        var made = RevitArrayRules.NewElements(uids.Length, count);
        if (made > RevitArrayRules.MaxNewElements)
            throw new RevitCommandException(RevitCommandCodes.ArgsInvalid, "args.count", "the array would add " + made.ToString(CultureInfo.InvariantCulture) + " elements (" + uids.Length.ToString(CultureInfo.InvariantCulture) + " x " + (count - 1).ToString(CultureInfo.InvariantCulture) + "); at most 1000 in one request: array fewer elements or members at a time");
        var grouped = args.GetProperty("grouped").GetBoolean();
        var hasLinear = args.TryGetProperty("linear", out var linear);
        var hasRadial = args.TryGetProperty("radial", out var radial);
        if (hasLinear && hasRadial) throw new RevitCommandException(RevitCommandCodes.ArgsInvalid, "args.radial", "give linear or radial, not both");
        if (!hasLinear && !hasRadial) throw new RevitCommandException(RevitCommandCodes.ArgsInvalid, "args.linear", "give linear {vector_mm} or radial {center, angle_deg}");
        ArrayLayout layout = hasLinear ? BindLinearLayout(linear, count) : BindRadialLayout(radial, count);
        return new ElementArrayArgs(uids, count, grouped, layout);
    }

    static LinearArrayLayout BindLinearLayout(JsonElement linear, int count)
    {
        const string field = "args.linear.vector_mm";
        var element = linear.GetProperty("vector_mm");
        var components = new double[3];
        for (var i = 0; i < 3; i++)
        {
            components[i] = Number(element[i]);
            RevitUnits.Millimetres(components[i], field + "[" + i.ToString(CultureInfo.InvariantCulture) + "]", allowNegative: true, allowZero: true);
        }
        var magnitude = RevitArrayRules.Norm(components[0], components[1], components[2]);
        if (magnitude == 0) throw new RevitCommandException(RevitCommandCodes.LengthInvalid, field, "zero vector: every member would sit on the originals");
        if (!(magnitude >= RevitArrayRules.MinStepMm)) throw new RevitCommandException(RevitCommandCodes.LengthInvalid, field, "step shorter than 1.2 mm (" + RevitArrayRules.Below(magnitude, RevitArrayRules.MinStepMm) + " mm)");
        var extent = magnitude * (count - 1);
        if (extent > RevitArrayRules.MaxExtentMm) throw new RevitCommandException(RevitCommandCodes.LengthInvalid, field, "the last member would be " + RevitArrayRules.Above(extent, RevitArrayRules.MaxExtentMm) + " mm from the originals; at most 1000000 mm (1 km)");
        return new LinearArrayLayout(new TranslationVector(Length.FromMillimetres(components[0]), Length.FromMillimetres(components[1]), Length.FromMillimetres(components[2])));
    }

    static RadialArrayLayout BindRadialLayout(JsonElement radial, int count)
    {
        const string field = "args.radial.angle_deg";
        var center = Coordinates(radial, "center", "args.radial.center");
        var degrees = Number(radial.GetProperty("angle_deg"));
        var angle = RevitUnits.Degrees(degrees, field);
        if (degrees == 0) throw new RevitCommandException(RevitCommandCodes.AngleInvalid, field, "zero angle: every member would sit on the originals");
        if (Math.Abs(degrees) < RevitArrayRules.MinAngleDeg) throw new RevitCommandException(RevitCommandCodes.AngleInvalid, field, "angle under 0.01 degrees (" + (degrees < 0 ? "-" : "") + RevitArrayRules.Below(Math.Abs(degrees), RevitArrayRules.MinAngleDeg, 5) + ")");
        var sweep = Math.Abs(degrees) * (count - 1);
        if (sweep >= RevitArrayRules.MaxSweepDeg)
            throw new RevitCommandException(RevitCommandCodes.AngleInvalid, field, "a full turn or more: (count - 1) x angle_deg is " + sweep.ToString("0.###", CultureInfo.InvariantCulture) + " degrees, so a member would sit on or past the originals; keep it under 360 (for n members evenly round a circle use 360 / n)");
        return new RadialArrayLayout(ToPoint(center), angle, degrees);
    }
}
