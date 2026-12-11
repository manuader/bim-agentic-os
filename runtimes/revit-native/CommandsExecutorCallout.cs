using Autodesk.Revit.DB;
using Bim.Core;
namespace Bim.Revit;

// view.create_drafting and view.create_callout (P9-18) Revit executor. Same admission, receipts, transaction group,
// failure handling and readback-before-receipt as every write (CommandsExecutor.cs Write); the parent choice, the
// rectangle on the parent's plane and the readback rules are in CommandsCallout.cs (unit-tested), the type, template, name
// and scale handling is the one of the other view commands (CommandsExecutorViews.cs). Evidence level: compiled against
// the Revit 2025 reference assemblies in CI; it has not run in Revit.
//
// Revit 2025 API used (https://www.revitapidocs.com/2025/):
//   ViewDrafting.Create(Document, ElementId viewFamilyTypeId)
//   ViewSection.CreateCallout(Document, ElementId parentViewId, ElementId viewFamilyTypeId, XYZ point1, XYZ point2)
//   View.Origin / RightDirection / UpDirection / ViewDirection, View.CropBox / CropBoxActive, Element.GetTypeId,
//   BuiltInParameter.SECTION_PARENT_VIEW_NAME (the callout's Parent View)
// Unverified in Revit (owner session required): that CreateCallout takes the two corners on the parent's plane as the
//   crop region and reports it back through CropBox; that a callout of a section accepts the section's own type as well
//   as a Detail type; that the Parent View parameter holds the parent's name; that a plan callout keeps the parent's
//   level; that the only Drafting type is the default. Each is read back and rolls back on a difference, or Revit's own
//   refusal is answered transaction_failed with nothing kept.
internal static partial class CommandExecutor
{
    static WritePlan ViewDraftingWrite(Document d, ViewDraftingCreateArgs args)
    {
        var setup = PrepareView(d, "drafting", args.Options);
        ViewDrafting? view = null;
        return new WritePlan(
            () =>
            {
                view = ViewDrafting.Create(d, setup.Type.Id);
                ApplyOptions(view, setup, args.Options);
            },
            () => view is { IsValidObject: true } created
                ? CommandReadbackViews.View(setup.ViewType, setup.Type.UniqueId, args.Options, setup.Template?.UniqueId, null, ObserveView(d, created))
                : "the drafting view no longer exists",
            () => CommandReadbackViews.ViewJson(ObserveView(d, view!)),
            () => new[] { view!.UniqueId },
            Array.Empty<string>);
    }

    // The frame of a view, as CommandsExecutorDetailItems.cs reads it (unrounded millimetres: the corners have to lie on
    // the plane of the view).
    static DetailViewFrame CalloutFrame(View view)
    {
        static double Exact(double length) => UnitUtils.ConvertFromInternalUnits(length, UnitTypeId.Millimeters);
        return new DetailViewFrame(new Vec3(Exact(view.Origin.X), Exact(view.Origin.Y), Exact(view.Origin.Z)), Direction(view.RightDirection), Direction(view.UpDirection), Direction(view.ViewDirection));
    }

    static WritePlan ViewCalloutWrite(Document d, ViewCalloutCreateArgs args)
    {
        var views = AllViews(d);
        var parent = views[CommandRulesCallout.PickParent(views.Select(candidate => new CalloutParentCandidate(candidate.UniqueId,
            candidate is ViewSheet sheet ? CommandRulesExportSave.SheetReferenceName(sheet.SheetNumber, sheet.Name) : candidate.Name, candidate.ViewType.ToString(), candidate.IsTemplate)).ToArray(), args.Parent)];
        var frame = CalloutFrame(parent);
        var rectangle = CommandRulesCallout.Rectangle(frame, args);

        var type = args.Options.Type is { } reference
            ? Resolve(ViewFamilyTypes(d), candidate => new CommandCandidate(candidate.UniqueId, candidate.Name), reference, "args.type", "view family type")
            : d.GetElement(parent.GetTypeId()) as ViewFamilyType ?? throw new RevitCommandException(RevitCommandCodes.ReferenceNotFound, "args.type", "the parent view has no view family type; give type");
        var viewType = CommandRulesCallout.CalloutViewType(type.ViewFamily.ToString(), parent.ViewType.ToString(), type.Name);
        View? template = null;
        if (args.Options.Template is { } templateReference)
        {
            template = Resolve(ViewTemplates(d), candidate => new CommandCandidate(candidate.UniqueId, candidate.Name), templateReference, "args.view_template", "view template");
            CommandRulesViews.CheckTemplate(template.ViewType.ToString(), viewType);
        }
        var hasDefaultTemplate = type.DefaultTemplateId != ElementId.InvalidElementId && d.GetElement(type.DefaultTemplateId) is View;
        CommandRulesViews.CheckScaleAllowed(hasDefaultTemplate, args.Options.Scale);
        CommandRulesViews.CheckNameFree(args.Options.Name, TakenViewNames(d, viewType));
        var setup = new ViewSetup(type, template, viewType, hasDefaultTemplate);
        // A plan callout is a plan of the parent's level; a detail view has none.
        var levelUid = viewType is "FloorPlan" or "CeilingPlan" ? (parent as ViewPlan)?.GenLevel?.UniqueId : null;
        var parentName = parent.Name;

        View? callout = null;
        ObservedCallout Observe(View created)
        {
            var crop = created.CropBox;
            return new ObservedCallout(ObserveView(d, created), created.get_Parameter(BuiltInParameter.SECTION_PARENT_VIEW_NAME)?.AsString(), created.CropBoxActive,
                crop is null ? null : Position(crop.Transform.OfPoint(crop.Min)), crop is null ? null : Position(crop.Transform.OfPoint(crop.Max)));
        }
        return new WritePlan(
            () =>
            {
                callout = ViewSection.CreateCallout(d, parent.Id, type.Id, At(rectangle.Min), At(rectangle.Max));
                ApplyOptions(callout, setup, args.Options);
            },
            () => callout is { IsValidObject: true } created
                ? CommandReadbackCallout.Callout(args, viewType, type.UniqueId, template?.UniqueId, levelUid, parentName, frame, rectangle, Observe(created))
                : "the callout view no longer exists",
            () => CommandReadbackCallout.CalloutJson(parent.UniqueId, frame, Observe(callout!)),
            // Only the view: the callout's marker in the parent is not diffed, as for sections.
            () => new[] { callout!.UniqueId },
            Array.Empty<string>);
    }
}
