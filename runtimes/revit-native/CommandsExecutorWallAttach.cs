using System.Collections;
using System.Reflection;
using Autodesk.Revit.DB;
using Bim.Core;
using RevitElement = Autodesk.Revit.DB.Element;
namespace Bim.Revit;

// wall.attach (P9-81) Revit executor: attach the top or the base of a wall to a roof or a floor (Attach Top/Base).
// Same admission, receipts, transaction group, single write transaction, failure handling and readback-before-receipt
// as every write (CommandsExecutor.cs Write); the wall, target and API rules and the readback check are in
// CommandsWallAttach.cs (unit-tested). Evidence level: compiled against the Revit 2025 reference assemblies in CI; it
// has not run in Revit.
//
// Revit API used (https://www.revitapidocs.com/2025/):
//   Wall, RoofBase, Floor (the wall and target kinds), Element.Category
//   Wall.AddAttachment(ElementId, AttachmentLocation) and Wall.GetAttachmentIds(AttachmentLocation): both added in
//     Revit 2025.3. CI compiles against the Nice3point 2025.0.2 reference assemblies and the owner has Revit 2025.2
//     (docs/revit-playbook.md), where neither exists, so both are found by reflection at run time: without
//     AddAttachment (or the AttachmentLocation enum) the command is refused attach_api_unavailable before any write.
//   BuiltInParameter WALL_TOP_IS_ATTACHED / WALL_BOTTOM_IS_ATTACHED (Top/Base is Attached), parsed by name, as the
//     readback fallback when GetAttachmentIds is missing.
// Unverified in Revit (owner session required, Revit 2025.3 or later): the names AddAttachment, GetAttachmentIds and
//   AttachmentLocation.Top/Base; that GetAttachmentIds lists the target right after AddAttachment in the same
//   transaction; that a target not above (top) or below (base) the wall is refused by Revit (answered
//   transaction_failed with nothing kept).
internal static partial class CommandExecutor
{
    static WritePlan WallAttachWrite(Document d, WallAttachArgs args)
    {
        var element = d.GetElement(args.WallUid) ?? throw new RevitCommandException(RevitCommandCodes.ReferenceNotFound, "args.wall_uid", "no element with UniqueId " + args.WallUid);
        CommandRulesWallAttach.CheckWall(element is Wall ? null : WallAttachDescribe(element));
        var target = d.GetElement(args.TargetUid) ?? throw new RevitCommandException(RevitCommandCodes.ReferenceNotFound, "args.target_uid", "no element with UniqueId " + args.TargetUid);
        CommandRulesWallAttach.CheckTarget(target.UniqueId, target is RoofBase ? CommandRulesWallAttach.Roof : target is Floor ? CommandRulesWallAttach.Floor : null, WallAttachDescribe(target));
        var wall = (Wall)element;
        var locationType = typeof(Wall).Assembly.GetType("Autodesk.Revit.DB.AttachmentLocation");
        var add = locationType is null ? null : typeof(Wall).GetMethod("AddAttachment", new[] { typeof(ElementId), locationType });
        object? location = null;
        if (locationType is not null && Enum.GetNames(locationType).FirstOrDefault(name => string.Equals(name, args.Location, StringComparison.OrdinalIgnoreCase)) is { } member)
            location = Enum.Parse(locationType, member);
        CommandRulesWallAttach.CheckApi(locationType is null ? "AttachmentLocation" : add is null ? "Wall.AddAttachment" : location is null ? "AttachmentLocation." + args.Location : null);
        var getIds = typeof(Wall).GetMethod("GetAttachmentIds", new[] { locationType! });
        var targetId = target.Id;

        ObservedWallAttach Observe()
        {
            if (getIds is not null && getIds.Invoke(wall, new object?[] { location }) is IEnumerable ids)
                return new ObservedWallAttach(wall.UniqueId, args.Location, CommandRulesWallAttach.AttachmentIdsSource, ids.OfType<ElementId>().Select(id => UniqueIdOf(d, id)).ToArray(), null);
            var flagName = args.Location == RevitWallAttachRules.Top ? "WALL_TOP_IS_ATTACHED" : "WALL_BOTTOM_IS_ATTACHED";
            if (Enum.TryParse<BuiltInParameter>(flagName, out var flag) && wall.get_Parameter(flag) is { HasValue: true, StorageType: StorageType.Integer } value)
                return new ObservedWallAttach(wall.UniqueId, args.Location, CommandRulesWallAttach.AttachedFlagSource, null, value.AsInteger() != 0);
            return new ObservedWallAttach(wall.UniqueId, args.Location, null, null, null);
        }
        return new WritePlan(
            () =>
            {
                try { add!.Invoke(wall, new object?[] { targetId, location }); }
                catch (TargetInvocationException error) when (error.InnerException is { } inner)
                {
                    throw new RevitCommandException(RevitCommandCodes.TransactionFailed, "args.target_uid", "Revit refused to attach the wall's " + args.Location + " to " + target.UniqueId + ": " + inner.Message);
                }
            },
            () => wall.IsValidObject ? CommandReadbackWallAttach.Attach(target.UniqueId, args.Location, Observe()) : "the wall no longer exists",
            () => CommandReadbackWallAttach.AttachJson(target.UniqueId, Observe()),
            () => Array.Empty<string>(),
            () => new[] { wall.UniqueId });
    }

    static string WallAttachDescribe(RevitElement element) => element.GetType().Name + (element.Category is { } category ? " (" + category.Name + ")" : "");
}
