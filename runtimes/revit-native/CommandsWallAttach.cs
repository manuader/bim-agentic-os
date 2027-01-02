using Bim.Core;
using System.Text;
using System.Text.Json;
namespace Bim.Revit;

// wall.attach (P9-81) executor decisions, readback check and readback JSON. Autodesk-free on purpose:
// tests/revit-commands source-links this file. CommandsExecutorWallAttach.cs reads the Revit facts and calls the
// Revit API (Wall.AddAttachment through reflection, because it only exists from Revit 2025.3 and the add-in compiles
// against the Revit 2025.0 reference assemblies).

// What the add-in reads back after the attach. IdsSource: attachment_ids (Wall.GetAttachmentIds at that end, the
// UniqueIds in AttachmentUids) or attached_flag (only the wall's Top/Base is Attached parameter, in AttachedFlag, when
// the running Revit has no GetAttachmentIds); null when neither can be read.
public sealed record ObservedWallAttach(string WallUid, string Location, string? IdsSource, IReadOnlyList<string>? AttachmentUids, bool? AttachedFlag);

public static class CommandRulesWallAttach
{
    public const string AttachmentIdsSource = "attachment_ids";
    public const string AttachedFlagSource = "attached_flag";
    public const string Roof = "roof";
    public const string Floor = "floor";

    // Refuses, before any write, a wall_uid element that is not a wall (notWallKind: null for a Wall, else what it is,
    // for example "Floor (Floors)").
    public static void CheckWall(string? notWallKind)
    {
        if (notWallKind is { } kind)
            throw new RevitCommandException(RevitWallAttachCodes.ElementNotWall, "args.wall_uid", "the element is a " + kind + ", not a wall; wall.attach attaches the top or base of a wall");
    }

    // Refuses, before any write, a target that is neither a roof nor a floor (targetKind: roof or floor, else null;
    // description: what the element is, for example "Wall (Walls)").
    public static void CheckTarget(string targetUid, string? targetKind, string description)
    {
        if (targetKind is not (Roof or Floor))
            throw new RevitCommandException(RevitWallAttachCodes.TargetNotRoofOrFloor, "args.target_uid", "the element " + targetUid + " is a " + description + ", neither a roof nor a floor; a wall attaches to a roof or a floor");
    }

    // Refuses, before any write, a Revit without the attach call (missing: the member not found, for the detail).
    public static void CheckApi(string? missing)
    {
        if (missing is { } member)
            throw new RevitCommandException(RevitWallAttachCodes.ApiUnavailable, null, "this Revit has no " + member + " (Wall.AddAttachment exists from Revit 2025.3); nothing was changed; attach the wall by hand (Attach Top/Base) or edit its profile with wall.set_profile");
    }
}

// Returns null when the readback matches, else a plain-English mismatch; the executor then rolls the whole transaction
// group back and answers transaction_failed with that text.
public static class CommandReadbackWallAttach
{
    public static string? Attach(string targetUid, string location, ObservedWallAttach observed)
    {
        if (!string.Equals(observed.Location, location, StringComparison.Ordinal)) return "the readback is for the wall's " + observed.Location + ", expected its " + location;
        switch (observed.IdsSource)
        {
            case CommandRulesWallAttach.AttachmentIdsSource:
                var ids = observed.AttachmentUids ?? Array.Empty<string>();
                return ids.Any(id => string.Equals(id, targetUid, StringComparison.OrdinalIgnoreCase)) ? null
                    : "the wall's " + location + " attachments are [" + string.Join(", ", ids) + "], expected them to contain " + targetUid;
            case CommandRulesWallAttach.AttachedFlagSource:
                return observed.AttachedFlag == true ? null : "the wall's " + location + " is not attached after the attach";
            default:
                return "the wall's " + location + " attachments cannot be read";
        }
    }

    // ---- Readback JSON (snake_case) ----

    public static string AttachJson(string targetUid, ObservedWallAttach observed)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartObject("wall_attach");
            writer.WriteString("wall_unique_id", observed.WallUid);
            writer.WriteString("target_unique_id", targetUid);
            writer.WriteString("location", observed.Location);
            if (observed.IdsSource is null) writer.WriteNull("attachment_source"); else writer.WriteString("attachment_source", observed.IdsSource);
            if (observed.AttachmentUids is null) writer.WriteNull("attachment_unique_ids");
            else
            {
                writer.WriteStartArray("attachment_unique_ids");
                foreach (var id in observed.AttachmentUids) writer.WriteStringValue(id);
                writer.WriteEndArray();
            }
            var attached = observed.IdsSource == CommandRulesWallAttach.AttachmentIdsSource ? observed.AttachmentUids?.Count > 0 : observed.AttachedFlag;
            if (attached is { } isAttached) writer.WriteBoolean("attached", isAttached); else writer.WriteNull("attached");
            if (observed.AttachmentUids is null) writer.WriteNull("target_attached");
            else writer.WriteBoolean("target_attached", observed.AttachmentUids.Any(id => string.Equals(id, targetUid, StringComparison.OrdinalIgnoreCase)));
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }
}
