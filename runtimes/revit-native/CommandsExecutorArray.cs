using Autodesk.Revit.DB;
using Bim.Core;
namespace Bim.Revit;

// element.array (P9-21) Revit executor: LinearArray / RadialArray of the targets in the active view, with or without
// association (grouped or not), in the command's one write transaction, read back before commit and again after failure
// processing. Same admission (copies-only guard), receipts, transaction group, failure handling and
// readback-before-receipt as catalogue v1 (CommandsExecutor.cs Write); the Revit facts of each target (location point,
// curve, sketch profile or box; pinned, view-specific, group, host) are read with the element.move readers
// (CommandsExecutorTransform.cs), and every decision that needs no Revit object (refusals, expected copy locations, the
// 0.5 mm comparison, mapping each copy to its source and member, the grouped members, readback JSON) is in
// CommandsArray.cs (unit-tested); the argument rules (1 to 100 distinct UniqueIds, count 2 to 100 with at most 1000 new
// elements, a step from 1.2 mm or an angle from 0.01 degrees, under a full turn) are checked in Core before the pipe.
// Evidence level: compiled against the Revit 2025 reference assemblies in CI; nothing here has run in Revit.
//
// Revit 2025 API used (https://www.revitapidocs.com/2025/):
//   LinearArray.ArrayElementsWithoutAssociation(Document, View, ICollection<ElementId>, int count, XYZ, ArrayAnchorMember)
//     and RadialArray.ArrayElementsWithoutAssociation(Document, View, ICollection<ElementId>, int count, Line axis,
//     double angle, ArrayAnchorMember) (return the new ids), LinearArray.Create / RadialArray.Create with the same
//     arguments (Group and Associate; return the array), ArrayAnchorMember.Second (the vector or angle reaches the second
//     member), BaseArray.NumMembers / GetOriginalMemberIds / GetCopiedMemberIds, Group.GetMemberIds, Document.ActiveView,
//     Line.CreateBound, XYZ.BasisZ
// Unverified in Revit (owner session required): that the active view may be any plan or 3D view for model elements and
//   that a radial array about a vertical axis is accepted in it (Revit's refusal is answered element_not_arrayable
//   at args.element_uids with nothing kept); that ArrayAnchorMember.Second makes the vector and the angle the step between
//   neighbours; that the ids returned without association are the copies (and the hosted elements copied with their
//   hosts), in any order; that a grouped array's original member is a new model group holding the targets, and each
//   copied member a model group holding one copy of each (a member that is not a group is read as holding itself);
//   that a copy of a sketch-based element keeps its sketch in its source's order; that a radial copy of a point-located
//   instance reports its rotation grown by the angle. Each is read back and rolls back on a difference.
internal static partial class CommandExecutor
{
    static ArrayMemberFacts ArrayMember(Document d, ElementId id)
    {
        var element = d.GetElement(id);
        if (element is Group group) return new ArrayMemberFacts(group.UniqueId, group.GetMemberIds().Select(member => UniqueIdOf(d, member)).Where(uid => uid.Length > 0).ToArray());
        return new ArrayMemberFacts(element?.UniqueId ?? "", element is null ? Array.Empty<string>() : new[] { element.UniqueId });
    }

    // The grouped array as Revit reports it now; empty when it was not made or is gone.
    static ArrayGroupFacts ArrayGroups(Document d, ElementId? arrayId)
    {
        if (arrayId is null || d.GetElement(arrayId) is not BaseArray { IsValidObject: true } array)
            return new ArrayGroupFacts(null, null, Array.Empty<ArrayMemberFacts>(), Array.Empty<ArrayMemberFacts>());
        return new ArrayGroupFacts(array.UniqueId, array.NumMembers,
            array.GetOriginalMemberIds().Select(id => ArrayMember(d, id)).ToArray(),
            array.GetCopiedMemberIds().Select(id => ArrayMember(d, id)).ToArray());
    }

    // Revit's own refusal of the array call (an element it cannot array, a view it cannot array in) as element_not_arrayable.
    static T Arraying<T>(Func<T> call)
    {
        try { return call(); }
        catch (Autodesk.Revit.Exceptions.ArgumentException error) { throw CommandRulesArray.RevitRefused(error.Message); }
        catch (Autodesk.Revit.Exceptions.InvalidOperationException error) { throw CommandRulesArray.RevitRefused(error.Message); }
    }

    static WritePlan ArrayPlan(Document d, ElementArrayArgs args)
    {
        var (targets, facts) = PlanTargets(d, args.ElementUids);
        var pattern = CommandRulesArray.PatternOf(args);
        CommandRulesArray.CheckTargets(facts, pattern, args.Grouped);
        var view = d.ActiveView ?? throw new RevitCommandException(RevitCommandCodes.ArgsInvalid, "args.element_uids", "Revit has no active view to array in; open a plan or 3D view of the document");
        var sources = targets.Select((element, i) => new TransformCandidate(facts[i].Uid, CandidateKey(d, element), facts[i].Location)).ToArray();
        var ids = TransformedIds(targets, facts);
        var made = Array.Empty<ElementId>();
        ElementId? arrayId = null;
        void Apply()
        {
            if (pattern.Vector is { } vector)
            {
                var step = Xyz(vector);
                if (args.Grouped) arrayId = Arraying(() => LinearArray.Create(d, view, ids, args.Count, step, ArrayAnchorMember.Second)).Id;
                else made = Arraying(() => LinearArray.ArrayElementsWithoutAssociation(d, view, ids, args.Count, step, ArrayAnchorMember.Second)).ToArray();
                return;
            }
            var turn = pattern.Turn!;
            var bottom = Xyz(new[] { turn.CenterX, turn.CenterY, 0.0 });
            var axis = Line.CreateBound(bottom, bottom + XYZ.BasisZ);
            if (args.Grouped) arrayId = Arraying(() => RadialArray.Create(d, view, ids, args.Count, axis, turn.AngleRad, ArrayAnchorMember.Second)).Id;
            else made = Arraying(() => RadialArray.ArrayElementsWithoutAssociation(d, view, ids, args.Count, axis, turn.AngleRad, ArrayAnchorMember.Second)).ToArray();
        }
        ArrayGroupFacts? Groups() => args.Grouped ? ArrayGroups(d, arrayId) : null;
        // The new elements, read from the elements themselves: without association the ids Revit returned, grouped every
        // element of the copied members (one failure processing deleted is skipped, so a copy that is gone fails the readback).
        TransformCandidate[] Created()
        {
            var elements = args.Grouped ? (Groups()?.Copied ?? Array.Empty<ArrayMemberFacts>()).SelectMany(member => member.ElementUids).Select(uid => d.GetElement(uid)) : made.Select(id => d.GetElement(id));
            return elements.Where(element => element is { IsValidObject: true })
                .Select(element => new TransformCandidate(element!.UniqueId, CandidateKey(d, element), ObserveLocation(element))).ToArray();
        }
        ArrayMapping Map() => CommandRulesArray.MapCopies(sources, Created(), pattern);
        return new WritePlan(
            Apply,
            () =>
            {
                // A typed refusal, not a mismatch: Write rolls the transaction and the group back on any exception.
                CommandRulesArray.CheckTotal(Created().Length);
                return CommandReadbackArray.Arrayed(sources, LocationsNow(targets), Created(), pattern, Groups());
            },
            () => CommandReadbackArray.ArrayJson(pattern, args.Grouped, Map(), Created(), Groups()),
            () => CommandRulesArray.Created(Map(), Groups()),
            () => args.Grouped ? sources.Select(source => source.Uid).ToArray() : Array.Empty<string>());
    }
}
