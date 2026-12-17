using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Bim.Core;
using RevitElement = Autodesk.Revit.DB.Element;
namespace Bim.Revit;

// railing.create (P9-20, P9-24 side and host level), railing.create_on_host (P9-24, Place on Host on a stair or ramp; P9-27
// treads or stringer, top rails and handrails returned)
// Revit executor and the railing types of query.family_symbols. Same admission, receipts,
// transaction group, failure handling and readback-before-receipt as every write (CommandsExecutor.cs Write); the type
// choice, the host check, the path comparison and the readback rules are in CommandsRailing.cs (unit-tested).
// Evidence level: compiled against the Revit 2025 reference assemblies in CI; it has not run in Revit.
//
// Revit 2025 API used (https://www.revitapidocs.com/2025/):
//   Railing.Create(Document, CurveLoop, ElementId railingTypeId, ElementId baseLevelId) (sketched railing; the loop may be
//   open and must be continuous), Railing.GetPath(), Railing.HostId (get and set), RailingType (element type of
//   OST_StairsRailing), BuiltInParameter.STAIRS_RAILING_BASE_LEVEL_PARAM and STAIRS_RAILING_HEIGHT_OFFSET (Base Level and
//   Base Offset), CurveLoop.Append, Line.CreateBound, Arc.Create(end0, end1, pointOnArc), Curve.Evaluate(0.5, true);
//   P9-24: Railing.Flipped and Railing.Flip(), Element.LevelId of the host floor, Railing.Create(Document, ElementId
//   stairsOrRampId, ElementId railingTypeId, RailingPlacementPosition) (Place on Host, returning the new railing ids),
//   Category.BuiltInCategory (OST_Stairs, OST_Ramps); P9-27: RailingPlacementPosition.Stringer, TopRail and HandRail (the
//   continuous rails Place on Host may return with the railings), Enum.TryParse of BuiltInParameter names (the placement
//   position parameter, looked up by name so a name Revit 2025 lacks compiles and reads nothing); P9-30: Element.IsValidObject
//   and ContinuousRail.HostRailingId (the railing a TopRail or HandRail belongs to), read for every rail returned at readback
// Unverified in Revit (owner session required): that GetPath gives the sketch back curve for curve; that the loop drawn
//   at the level's elevation keeps the railing on that level; that STAIRS_RAILING_HEIGHT_OFFSET is the Base Offset of a
//   sketched railing and stays settable once hosted; that HostId accepts a floor; that Flipped reads along GetPath() as
//   given back and Flip() turns it; whether Place on Host accepts a stair that already has railings; whether Revit gives a
//   railing's placement position to read under STAIRS_RAILING_PLACEMENT_POSITION (else it is reported null, not compared);
//   whether Place on Host returns top rail or handrail ids at all, and whether HostRailingId names the new railing (a rail
//   whose host railing reads invalid is reported host_verified false, not compared; P9-33: one whose HostRailingId is a
//   valid id naming no element rolls back). Each is read back
//   and rolls back on a difference, or Revit's own refusal is answered with nothing kept.
internal static partial class CommandExecutor
{
    // Railing types are found by category, like slab edge types (no class filter on element types of this kind).
    static RailingType[] RailingTypes(Document d) => new FilteredElementCollector(d).OfCategory(BuiltInCategory.OST_StairsRailing).WhereElementIsElementType().OfType<RailingType>().ToArray();

    // query.family_symbols with category railing: element types, not family symbols, in the same rows.
    static string QueryRailingTypes(Document d) =>
        CommandReadback.SymbolsJson(RevitFamilyRules.Railing, RailingTypes(d).Select(type => new SymbolRow(type.FamilyName, type.Name, type.UniqueId, true, false)));

    // The path as one curve loop (open or closed) in the level's plane, z in internal units.
    static CurveLoop RailingLoop(IReadOnlyList<RailingPathSegment> path, double z)
    {
        var loop = new CurveLoop();
        foreach (var segment in path)
            loop.Append(segment is RailingPathArc arc
                ? Arc.Create(At(arc.Start, z), At(arc.End, z), At(arc.Mid, z))
                : Line.CreateBound(At(segment.Start, z), At(segment.End, z)));
        return loop;
    }

    static ObservedRailingCurve RailingCurve(Curve curve) => curve switch
    {
        Line line => new ObservedRailingCurve("line", Plan(line.GetEndPoint(0)), Plan(line.GetEndPoint(1)), null, null, null),
        Arc arc => new ObservedRailingCurve("arc", Plan(arc.GetEndPoint(0)), Plan(arc.GetEndPoint(1)), Plan(arc.Evaluate(0.5, true)), Plan(arc.Center), Mm(arc.Radius),
            Plan(arc.Evaluate(0.25, true)), Plan(arc.Evaluate(0.75, true))),
        _ => new ObservedRailingCurve(curve.GetType().Name, Plan(curve.GetEndPoint(0)), Plan(curve.GetEndPoint(1)), Plan(curve.Evaluate(0.5, true)), null, null,
            Plan(curve.Evaluate(0.25, true)), Plan(curve.Evaluate(0.75, true))),
    };

    static string? RailingLevelUid(Document d, Railing railing)
    {
        if (railing.get_Parameter(BuiltInParameter.STAIRS_RAILING_BASE_LEVEL_PARAM) is { HasValue: true, StorageType: StorageType.ElementId } level && level.AsElementId() != ElementId.InvalidElementId)
            return d.GetElement(level.AsElementId())?.UniqueId;
        return railing.LevelId == ElementId.InvalidElementId ? null : d.GetElement(railing.LevelId)?.UniqueId;
    }

    // The railing type a reference names (CommandRulesRailing.PickType over every element type).
    static ElementType PickRailingType(Document d, string reference)
    {
        var candidates = RailingTypes(d).Select(type => (Type: (ElementType)type, IsRailing: true))
            .Concat(new FilteredElementCollector(d).WhereElementIsElementType().Cast<ElementType>().Where(type => type is not RailingType).Select(type => (Type: type, IsRailing: false))).ToArray();
        var picked = CommandRulesRailing.PickType(candidates.Select(candidate => new RailingTypeCandidate(candidate.Type.UniqueId, candidate.Type.Name, candidate.Type.FamilyName,
            candidate.IsRailing, (candidate.Type.Category?.Name ?? candidate.Type.GetType().Name) + " type")).ToArray(), reference);
        return candidates[picked].Type;
    }

    static string? Uid(Document d, ElementId id) => id == ElementId.InvalidElementId ? null : d.GetElement(id)?.UniqueId;

    static WritePlan RailingWrite(Document d, RailingCreateArgs args)
    {
        var level = ResolveLevel(d, args.Level, "args.level");
        var railingType = PickRailingType(d, args.Type);

        Floor? host = null;
        if (args.HostFloorUid is { } hostUid)
        {
            var element = d.GetElement(hostUid) ?? throw new RevitCommandException(RevitCommandCodes.ReferenceNotFound, "args.host_floor_uid", "no element with UniqueId " + hostUid);
            host = element as Floor;
            CommandRulesRailing.CheckHost(element.UniqueId, host is null ? element.GetType().Name + (element.Category is { } category ? " (" + category.Name + ")" : "") : null);
            // P9-24: the floor must stand on the railing's level, refused before the write.
            CommandRulesRailing.CheckHostLevel(host!.UniqueId, Uid(d, host.LevelId), level.UniqueId);
        }
        var loop = RailingLoop(args.Path, level.ProjectElevation);

        Railing? created = null;
        ObservedRailing Observe(Railing railing) => new(railing.UniqueId, d.GetElement(railing.GetTypeId())?.UniqueId, RailingLevelUid(d, railing),
            LengthParameter(railing, BuiltInParameter.STAIRS_RAILING_HEIGHT_OFFSET),
            railing.HostId == ElementId.InvalidElementId ? null : d.GetElement(railing.HostId)?.UniqueId,
            railing.GetPath().Select(RailingCurve).ToArray(), railing.Flipped);
        bool? Reversed(ObservedRailing observed) => CommandRulesRailing.Reversed(args.Path, args.Closed, observed.Path);
        return new WritePlan(
            () =>
            {
                created = Railing.Create(d, loop, railingType.Id, level.Id) ?? throw new RevitCommandException(RevitCommandCodes.TransactionFailed, "args.path", "Revit made no railing along this path");
                if (host is not null)
                {
                    try { created.HostId = host.Id; }
                    catch (Autodesk.Revit.Exceptions.ArgumentException error) { throw CommandRulesRailing.HostRefused(host.UniqueId, error.Message); }
                    catch (Autodesk.Revit.Exceptions.InvalidOperationException error) { throw CommandRulesRailing.HostRefused(host.UniqueId, error.Message); }
                }
                SetRailingOffset(created, args.BaseOffset);
                // P9-24: the side asked, read along the path asked. Revit may give the path back reversed, which puts the
                // railing on the other side of the path asked: flip it once; the readback refuses a side still wrong.
                d.Regenerate();
                var path = created.GetPath().Select(RailingCurve).ToArray();
                if (CommandRulesRailing.FlipNeeded(args.Flipped, created.Flipped, CommandRulesRailing.Reversed(args.Path, args.Closed, path))) created.Flip();
            },
            () => created is { IsValidObject: true } railing
                ? CommandReadbackRailing.Railing(args, level.UniqueId, railingType.UniqueId, host?.UniqueId, Observe(railing))
                : "the railing no longer exists",
            () => { var observed = Observe(created!); return CommandReadbackRailing.RailingJson(observed, Reversed(observed)); },
            () => new[] { created!.UniqueId },
            Array.Empty<string>);
    }

    // railing.create_on_host (P9-24): Revit's Place on Host on a stair or ramp, on the treads. The host and the type are
    // checked before the write; the railings the host already has are listed and left as they are.
    static WritePlan RailingOnHostWrite(Document d, RailingOnHostArgs args)
    {
        var stairOrRamp = d.GetElement(args.Host) ?? throw new RevitCommandException(RevitCommandCodes.ReferenceNotFound, "args.host_uid", "no element with UniqueId " + args.Host);
        var category = stairOrRamp.Category;
        CommandRulesRailing.CheckStairOrRamp(stairOrRamp.UniqueId, category is null || category.BuiltInCategory == BuiltInCategory.INVALID ? null : category.BuiltInCategory.ToString(),
            stairOrRamp.GetType().Name + (category is null ? "" : " (" + category.Name + ")"));
        var railingType = PickRailingType(d, args.Type);
        // The railings the host already has: a stair's own (GetAssociatedRailings) and any railing hosted by it. Revit
        // refuses Place on Host on a host with railings, so that is refused before the write (host_has_railings).
        var associated = stairOrRamp is Stairs stairs ? stairs.GetAssociatedRailings().Select(id => Uid(d, id)).OfType<string>() : Enumerable.Empty<string>();
        var existing = associated.Concat(new FilteredElementCollector(d).OfClass(typeof(Railing)).Cast<Railing>().Where(railing => railing.HostId == stairOrRamp.Id).Select(railing => railing.UniqueId))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        CommandRulesRailing.CheckHostBare(stairOrRamp.UniqueId, existing);

        // P9-27: the position asked, Revit's RailingPlacementPosition (treads when not sent).
        var placement = args.Position == RevitRailingRules.Stringer ? RailingPlacementPosition.Stringer : RailingPlacementPosition.Treads;
        var created = new List<Railing>();
        IReadOnlyList<ReturnedElement> rails = Array.Empty<ReturnedElement>();
        ObservedHostedRailing Observe(Railing railing)
        {
            var (position, undefined) = RailingPosition(railing);
            return new(railing.UniqueId, Uid(d, railing.GetTypeId()), Uid(d, railing.HostId), railing.Flipped, railing.GetPath().Count, position, PositionValue: undefined);
        }
        // P9-30: a rail Place on Host returned, re-read: whether it still exists (IsValidObject), what it is now and its host
        // railing (ContinuousRail.HostRailingId; TopRail and HandRail are continuous rails).
        // P9-33: a HostRailingId that is a valid id but names no element is kept apart (MissingHostRailingId, rolled back)
        // from InvalidElementId (no host railing to read, reported host_verified false).
        ObservedRail ObserveRail(ReturnedElement rail)
        {
            if (d.GetElement(rail.Id) is not { IsValidObject: true } element) return new ObservedRail(rail.Id, rail.Kind, null, null);
            if (element is not ContinuousRail continuous || continuous.HostRailingId == ElementId.InvalidElementId) return new ObservedRail(rail.Id, rail.Kind, ReturnedKind(element), null);
            var hostRailingId = continuous.HostRailingId;
            return d.GetElement(hostRailingId) is { } hostRailing
                ? new ObservedRail(rail.Id, rail.Kind, ReturnedKind(element), hostRailing.UniqueId)
                : new ObservedRail(rail.Id, rail.Kind, ReturnedKind(element), null, MissingHostRailingId: hostRailingId.Value);
        }
        return new WritePlan(
            () =>
            {
                ICollection<ElementId> ids;
                try { ids = Railing.Create(d, stairOrRamp.Id, railingType.Id, placement); }
                catch (Autodesk.Revit.Exceptions.ArgumentException error) { throw CommandRulesRailing.OnHostRefused(stairOrRamp.UniqueId, error.Message); }
                catch (Autodesk.Revit.Exceptions.InvalidOperationException error) { throw CommandRulesRailing.OnHostRefused(stairOrRamp.UniqueId, error.Message); }
                // P9-27: the top rails and handrails Revit returns with the railings are reported; any other element rolls back.
                var returned = ids.Select(id => d.GetElement(id) is { } element ? new ReturnedElement(element.UniqueId, ReturnedKind(element)) : new ReturnedElement(id.ToString(), "missing")).ToArray();
                var split = CommandRulesRailing.SplitReturned(returned);
                rails = split.Rails;
                created.AddRange(split.Railings.Select(uid => d.GetElement(uid)).OfType<Railing>());
                if (created.Count == 0) throw CommandRulesRailing.OnHostRefused(stairOrRamp.UniqueId, "Revit made no railing");
            },
            () => created.All(railing => railing.IsValidObject)
                ? CommandReadbackRailing.OnHost(stairOrRamp.UniqueId, railingType.UniqueId, created.Select(Observe).ToArray(),
                    existing.Select(uid => new ExistingRailing(uid, d.GetElement(uid) is Railing { IsValidObject: true } before ? Observe(before) : null)).ToArray(), args.Position, rails.Select(ObserveRail).ToArray())
                : "a railing placed on the host no longer exists",
            () => CommandReadbackRailing.OnHostJson(created.Select(Observe).ToArray(), existing, rails.Select(ObserveRail).ToArray(), args.Position),
            () => created.Select(railing => railing.UniqueId).ToArray(),
            Array.Empty<string>);
    }

    // P9-27: what an id Place on Host returned is: a railing, a top rail, a handrail, or its Revit class.
    static string ReturnedKind(RevitElement element) => element switch
    {
        Railing => CommandRulesRailing.RailingKind,
        TopRail => CommandRulesRailing.TopRailKind,
        HandRail => CommandRulesRailing.HandRailKind,
        _ => element.GetType().Name,
    };

    // P9-27: a railing's placement position as read, by RailingPlacementPosition name in lower case ("treads", "stringer"),
    // from the first parameter of CommandRulesRailing.PositionParameterNames this Revit has; (null, null) when none gives a
    // value. P9-30: a value that is no RailingPlacementPosition member is kept as Undefined (reported unverified, with it).
    static (string? Name, int? Undefined) RailingPosition(Railing railing)
    {
        foreach (var name in CommandRulesRailing.PositionParameterNames)
        {
            if (!Enum.TryParse<BuiltInParameter>(name, false, out var id) || !Enum.IsDefined(id) || railing.get_Parameter(id) is not { HasValue: true, StorageType: StorageType.Integer } value) continue;
            var raw = value.AsInteger();
            var position = (RailingPlacementPosition)raw;
            return Enum.IsDefined(position) ? (position.ToString().ToLowerInvariant(), null) : (null, raw);
        }
        return (null, null);
    }

    // Written only when sent and different from Revit's value (CommandRulesRailing.WritesOffset): a hosted railing may keep
    // its Base Offset read-only.
    static void SetRailingOffset(RevitElement railing, Length? offset)
    {
        var value = railing.get_Parameter(BuiltInParameter.STAIRS_RAILING_HEIGHT_OFFSET);
        var current = value is { HasValue: true, StorageType: StorageType.Double } ? Mm(value.AsDouble()) : (double?)null;
        if (!CommandRulesRailing.WritesOffset(offset, value is not null, current, value is null || value.IsReadOnly)) return;
        if (!value!.Set(U(offset!.Value.Millimetres)))
            throw new RevitCommandException(RevitCommandCodes.TransactionFailed, "args.base_offset_mm", "the base offset of this railing cannot be set");
    }
}
