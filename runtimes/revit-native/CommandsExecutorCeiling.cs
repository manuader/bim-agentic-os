using Autodesk.Revit.DB;
using Bim.Core;
namespace Bim.Revit;

// query.ceiling_types and ceiling.create (P9-10) Revit executor. Same admission, receipts, transaction group, failure
// handling and readback-before-receipt as every write (CommandsExecutor.cs Write); the readback rules are in
// CommandsCeiling.cs (unit-tested). Evidence level: compiled against the Revit 2025 reference assemblies in CI; it has
// not run in Revit.
//
// Revit 2025 API used (https://www.revitapidocs.com/2025/):
//   Ceiling.Create(Document, IList<CurveLoop>, ElementId ceilingTypeId, ElementId levelId)
//     63030aa3-d58d-b830-db18-0882c5990507 (2022+), BuiltInParameter.CEILING_HEIGHTABOVELEVEL_PARAM,
//     CeilingType (HostObjAttributes.GetCompoundStructure), ElementType.FamilyName
// Unverified in Revit (owner session required): that Element.LevelId of a new ceiling is its level and that
//   HOST_AREA_COMPUTED is the outline's area for both ceiling families; a difference rolls back.
internal static partial class CommandExecutor
{
    static CeilingType[] CeilingTypes(Document d) => new FilteredElementCollector(d).OfClass(typeof(CeilingType)).Cast<CeilingType>().ToArray();

    static string QueryCeilingTypes(Document d) =>
        CommandReadbackCeiling.CeilingTypesJson(CeilingTypes(d).Select(type => new CeilingTypeRow(type.FamilyName, type.Name, type.UniqueId, type.GetCompoundStructure() is { } layers ? Mm(layers.GetWidth()) : null)));

    static WritePlan CeilingWrite(Document d, CeilingCreateArgs args)
    {
        var level = ResolveLevel(d, args.Level, "args.level");
        var type = Resolve(CeilingTypes(d), candidate => new CommandCandidate(candidate.UniqueId, candidate.Name, CommandReferences.Qualified(candidate.FamilyName, candidate.Name)), args.Type, "args.type", "ceiling type");
        var loops = OutlineLoops(args.Boundary, level.ProjectElevation);
        Ceiling? ceiling = null;
        ObservedCeiling Observe(Ceiling created) => new(created.UniqueId, UniqueIdOf(d, created.LevelId), UniqueIdOf(d, created.GetTypeId()),
            AreaParameter(created), LengthParameter(created, BuiltInParameter.CEILING_HEIGHTABOVELEVEL_PARAM));
        return new WritePlan(
            () =>
            {
                var created = Ceiling.Create(d, loops, type.Id, level.Id);
                ceiling = created;
                SetHeightOffset(created, BuiltInParameter.CEILING_HEIGHTABOVELEVEL_PARAM, args.HeightOffset, "ceiling");
            },
            () => ceiling is { IsValidObject: true } created ? CommandReadbackCeiling.Ceiling(level.UniqueId, type.UniqueId, args, Observe(created)) : "the ceiling no longer exists",
            () => CommandReadbackCeiling.CeilingJson(Observe(ceiling!)),
            () => new[] { ceiling!.UniqueId },
            Array.Empty<string>);
    }
}
