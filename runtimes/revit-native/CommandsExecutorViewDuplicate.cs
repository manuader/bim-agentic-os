using Autodesk.Revit.DB;
using Bim.Core;
namespace Bim.Revit;

// view.duplicate (P9-15) Revit executor. Same admission, receipts, transaction group, failure handling and
// readback-before-receipt as every write (CommandsExecutor.cs Write); the checks and the readback rules are in
// CommandsViewDuplicate.cs (unit-tested). Evidence level: compiled against the Revit 2025 reference assemblies in CI; it
// has not run in Revit.
//
// Revit API used: View.CanViewBeDuplicated(ViewDuplicateOption), View.Duplicate(ViewDuplicateOption) (returns the id of the
//   new view), View.GetPrimaryViewId (InvalidElementId for an independent view), ElementOwnerViewFilter.
// Unverified in Revit (owner session required): which modes each kind of view allows (asked to Revit, never assumed), that
//   a duplicate keeps the type, level, template and scale of its source, and that with_detailing copies every annotation.
internal static partial class CommandExecutor
{
    static WritePlan ViewDuplicateWrite(Document d, ViewDuplicateArgs args)
    {
        static string ReferenceName(View view) => CommandRulesExportSave.ViewReferenceName(CommandRulesViewDuplicate.Kind(view.ViewType.ToString())!, view.Name);
        // A UniqueId of a template, sheet or schedule gets the precise refusal instead of "not found".
        var source = RevitCommandProtocol.IsUniqueId(args.View) && d.GetElement(args.View) is View named ? named
            : Resolve(AllViews(d).Where(view => !view.IsTemplate && CommandRulesViewDuplicate.Kind(view.ViewType.ToString()) is not null).ToArray(),
                view => new CommandCandidate(view.UniqueId, view.Name, ReferenceName(view)), args.View, "args.view", "view");
        CommandRulesViewDuplicate.CheckSource(source.ViewType.ToString(), source.IsTemplate);
        static ViewDuplicateOption Option(string mode) => Enum.Parse<ViewDuplicateOption>(CommandRulesViewDuplicate.RevitOption(mode));
        CommandRulesViewDuplicate.CheckMode(args.Mode, RevitViewDuplicateRules.Modes.Where(mode => source.CanViewBeDuplicated(Option(mode))).ToArray(), ReferenceName(source));
        CommandRulesViews.CheckNameFree(args.Name, TakenViewNames(d, source.ViewType.ToString()));

        var before = ObserveView(d, source);
        var sourceAnnotations = Annotations(d, source);
        View? copy = null;
        ObservedViewDuplicate Observe(View created) => new(ObserveView(d, created),
            created.GetPrimaryViewId() is { } primary && primary != ElementId.InvalidElementId ? UniqueIdOf(d, primary) : null, Annotations(d, created));
        return new WritePlan(
            () =>
            {
                copy = (View)d.GetElement(source.Duplicate(Option(args.Mode)));
                if (args.Name is { } name) copy.Name = name;
            },
            () => copy is { IsValidObject: true } created ? CommandReadbackViewDuplicate.Duplicate(args, before, Observe(created)) : "the new view no longer exists",
            () => CommandReadbackViewDuplicate.DuplicateJson(before.UniqueId, sourceAnnotations, Observe(copy!)),
            // Only the view: the copied annotations are counted in the readback.
            () => new[] { copy!.UniqueId },
            Array.Empty<string>,
            Warnings: () => CommandReadbackViewDuplicate.Warnings(args.Mode, sourceAnnotations, Annotations(d, copy!)));
    }

    // Dimensions, tags, text, filled regions, detail components and symbols the view owns, without
    // locks and automatic sketch dimensions (CountsAsAnnotation). Detail lines are left out: the
    // sketch of a crop region may be made of view lines too, and a plain duplicate would then look annotated.
    static int Annotations(Document d, View view) => new FilteredElementCollector(d).WherePasses(new ElementOwnerViewFilter(view.Id)).WhereElementIsNotElementType()
        .Count(element => CommandRulesViewDuplicate.CountsAsAnnotation(element is Dimension or IndependentTag or SpatialElementTag or TextElement or FilledRegion or FamilyInstance, element.Category?.BuiltInCategory.ToString()));
}
