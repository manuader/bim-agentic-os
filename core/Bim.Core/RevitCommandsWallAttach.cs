using System.Text.Json;
namespace Bim.Core;

// wall.attach (P9-81): attach the top or the base of an existing wall to a roof or a floor (Revit's Attach Top/Base,
// Wall.AddAttachment(ElementId, AttachmentLocation), a method that only exists from Revit 2025.3). Same envelope
// (protocol_version 1), schema subset, copies-only guard and operation_id receipts as the earlier catalogue parts.
// Vendor-free like every RevitCommands*.cs file; the add-in executor (CommandsExecutorWallAttach.cs) consumes these
// types, and the vendor-free wall, target and API rules and the readback are in the add-in's CommandsWallAttach.cs.

// WallUid: the wall whose top or base moves; TargetUid: the roof or floor it is attached to; Location: "top" or "base".
public sealed record WallAttachArgs(string WallUid, string TargetUid, string Location) : RevitCommandArgs;

public static class RevitWallAttachRules
{
    public const string Command = "wall.attach";
    public const string Top = "top";
    public const string Base = "base";
    public static IReadOnlyList<string> Locations { get; } = new[] { Top, Base };
}

// Executor-produced: only Revit knows what the two elements are and whether its API has the attach call.
public static class RevitWallAttachCodes
{
    // The wall_uid element is not a wall (a floor, a roof, a door ...).
    public const string ElementNotWall = "attach_not_wall";
    // The target_uid element is neither a roof nor a floor (a wall, a ceiling, a door ...).
    public const string TargetNotRoofOrFloor = "target_not_roof_or_floor";
    // The running Revit has no Wall.AddAttachment (it exists from Revit 2025.3): nothing is written.
    public const string ApiUnavailable = "attach_api_unavailable";

    public static IReadOnlyList<string> All { get; } = new[] { ElementNotWall, TargetNotRoofOrFloor, ApiUnavailable };
}

public static partial class RevitCommandCatalogue
{
    // Built on first use, after every static field of every part exists (the v1 schema helpers are reused).
    static readonly Lazy<IReadOnlyList<RevitCommandSpec>> WallAttachSpecs = new(BuildWallAttaches);

    public static IReadOnlyList<RevitCommandSpec> WallAttaches => WallAttachSpecs.Value;

    static IReadOnlyList<RevitCommandSpec> BuildWallAttaches()
    {
        var schema = Fill("""{"type":"object","properties":{"wall_uid":@0@,"target_uid":@1@,"location":{"type":"string","description":"Which end of the wall is attached: top (Attach Top) or base (Attach Base)","enum":["top","base"]}},"required":["wall_uid","target_uid","location"],"additionalProperties":false}""",
            UniqueIdSchema, UniqueIdSchema);
        return new[]
        {
            new RevitCommandSpec(RevitWallAttachRules.Command, true, "Attach the top or the base of an existing wall to a roof or a floor (Revit's Attach Top/Base), given by the wall's UniqueId, the target's UniqueId and location top or base; "
                + "for example a gable end wall closed up to its roof is {wall_uid: <wall>, target_uid: <roof>, location: top}. "
                + "A target equal to the wall and a location other than top or base are refused args_invalid before Revit; an element that is not a wall (attach_not_wall), a target that is neither a roof nor a floor (target_not_roof_or_floor) and a Revit without Wall.AddAttachment, which exists from Revit 2025.3 (attach_api_unavailable), are refused by the add-in before any write. "
                + "The wall's attachments at that end are read back and must contain the target. Allowed only on enabled test copies.", schema, BindWallAttach),
        };
    }

    static RevitCommandArgs BindWallAttach(JsonElement args)
    {
        var wall = args.GetProperty("wall_uid").GetString()!;
        var target = args.GetProperty("target_uid").GetString()!;
        var location = args.GetProperty("location").GetString()!;
        if (!RevitWallAttachRules.Locations.Contains(location, StringComparer.Ordinal)) throw new RevitCommandException(RevitCommandCodes.ArgsInvalid, "args.location", "location must be top or base");
        if (string.Equals(wall, target, StringComparison.OrdinalIgnoreCase))
            throw new RevitCommandException(RevitCommandCodes.ArgsInvalid, "args.target_uid", "the target is the wall itself (the same UniqueId as wall_uid); attach the wall to a roof or a floor");
        return new WallAttachArgs(wall, target, location);
    }
}
