using Autodesk.Revit.DB;
using Bim.Core;
namespace Bim.Revit;

// view.create_elevation (P9-14) Revit executor. Same admission, receipts, transaction group, failure handling and
// readback-before-receipt as every write (CommandsExecutor.cs Write); the marker sides and the readback rules are in
// CommandsElevation.cs (unit-tested), the type, template, name and scale handling is the one of the other view commands
// (CommandsExecutorViews.cs). Evidence level: compiled against the Revit 2025 reference assemblies in CI; it has not run
// in Revit.
//
// Revit API used (reference pages read: ElevationMarker, CreateElevationMarker, CreateElevation):
//   ElevationMarker.CreateElevationMarker(Document, ElementId viewFamilyTypeId, XYZ origin, int initialViewScale)
//   ElevationMarker.CreateElevation(Document, ElementId viewPlanId, int index): the marker must be visible in that plan,
//     from which the view takes its extents and settings; "the index ... determines the view direction"
//   ElevationMarker.GetViewId(index) / CurrentViewCount, Element.Location, Element.get_BoundingBox(View)
//   View.ViewDirection / UpDirection
// Unverified in Revit (owner session required): which index looks which way (checked on the view itself, else
//   elevation_side_mismatch and rollback); whether a marker has a LocationPoint and, when not, that its box in the plan
//   holds the requested point; that the plan shows the marker. Crop and far clip are the ones Revit derives from the
//   plan; they are neither set nor reported.
internal static partial class CommandExecutor
{
    // The level's first floor plan by name, independent views first (shared with room_separator.create).
    static ViewPlan LevelFloorPlan(Document d, Level level)
    {
        var views = new FilteredElementCollector(d).OfClass(typeof(ViewPlan)).Cast<ViewPlan>().ToArray();
        return views[CommandRulesSeparatorShaft.PickPlan(views.Select(plan => new PlanViewCandidate(plan.UniqueId, plan.Name, plan.ViewType.ToString(), plan.IsTemplate, plan.GenLevel?.UniqueId, !plan.IsTemplate && plan.GetPrimaryViewId() != ElementId.InvalidElementId)).ToArray(), level.UniqueId)];
    }

    static WritePlan ViewElevationWrite(Document d, ViewElevationCreateArgs args)
    {
        var level = ResolveLevel(d, args.Level, "args.level");
        var plan = LevelFloorPlan(d, level);
        var setup = PrepareView(d, "elevation", args.Options);
        CommandRulesElevation.CheckNamesFree(args.Sides, TakenViewNames(d, setup.ViewType));
        var scale = CommandRulesElevation.EffectiveScale(args.Options.Scale, setup.Template is not null, setup.TypeHasDefaultTemplate);
        ElevationMarker? marker = null;
        var views = new List<ViewSection>();

        ObservedElevationMarker ObserveMarker(ElevationMarker created)
        {
            var box = created.get_BoundingBox(plan);
            return new ObservedElevationMarker(created.UniqueId, created.CurrentViewCount, created.Location is LocationPoint location ? Plan(location.Point) : null,
                box is null ? null : Plan(box.Min), box is null ? null : Plan(box.Max));
        }
        ObservedElevation[] ObserveViews(ElevationMarker created) => views.Select((view, i) => new ObservedElevation(ObserveView(d, view), Direction(view.ViewDirection), Direction(view.UpDirection),
            created.GetViewId(CommandRulesElevation.MarkerIndex(args.Sides[i].Looking)) == view.Id)).ToArray();

        return new WritePlan(
            () =>
            {
                var created = ElevationMarker.CreateElevationMarker(d, setup.Type.Id, At(args.Point, level.ProjectElevation), scale ?? RevitElevationRules.DefaultScale);
                marker = created;
                foreach (var side in args.Sides)
                {
                    try { views.Add(created.CreateElevation(d, plan.Id, CommandRulesElevation.MarkerIndex(side.Looking))); }
                    catch (Autodesk.Revit.Exceptions.ApplicationException error) { throw CommandRulesElevation.NotCreated(side, plan.Name, error.Message); }
                }
                d.Regenerate();
                for (var i = 0; i < views.Count; i++)
                {
                    // Before naming: a view that looks another way never gets the requested name.
                    CommandRulesElevation.CheckSide(args.Sides[i], Direction(views[i].ViewDirection), "args.sides[" + i + "]");
                    ApplyOptions(views[i], setup, args.Options with { Name = args.Sides[i].Name, Scale = scale });
                }
            },
            () => marker is { IsValidObject: true } created && views.All(view => view.IsValidObject)
                ? CommandReadbackElevation.Elevation(args, setup.Type.UniqueId, setup.Template?.UniqueId, setup.TypeHasDefaultTemplate, plan.Name, ObserveMarker(created), ObserveViews(created))
                : "the elevation marker or one of its views no longer exists",
            () => CommandReadbackElevation.ElevationJson(level.UniqueId, plan.UniqueId, ObserveMarker(marker!), ObserveViews(marker!)),
            // The views in request order, then the marker.
            () => views.Select(view => view.UniqueId).Append(marker!.UniqueId).ToArray(),
            Array.Empty<string>);
    }
}
