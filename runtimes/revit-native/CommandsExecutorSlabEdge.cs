using Autodesk.Revit.DB;
using Bim.Core;
namespace Bim.Revit;

// slab_edge.create (P9-19) Revit executor and the slab edge types of query.family_symbols. Same admission, receipts,
// transaction group, failure handling and readback-before-receipt as every write (CommandsExecutor.cs Write); the type
// choice, the top edge each request item names and the readback rules are in CommandsSlabEdge.cs (unit-tested).
// Evidence level: compiled against the Revit 2025 reference assemblies in CI; it has not run in Revit.
//
// Revit 2025 API used (https://www.revitapidocs.com/2025/):
//   Autodesk.Revit.Creation.Document.NewSlabEdge(SlabEdgeType, ReferenceArray), SlabEdgeType, SlabEdge (HostedSweep)
//   HostedSweep.HorizontalOffset / VerticalOffset (Horizontal and Vertical Profile Offset)
//   HostObjectUtils.GetTopFaces(HostObject), Reference.ConvertToStableRepresentation(Document)
//   Element.get_Geometry(Options { ComputeReferences = true }), Solid.Faces, Face.EdgeLoops, Edge.AsCurve, Edge.Reference
//   Element.GetDependentElements(ElementClassFilter(Sketch)) and (ElementCategoryFilter(OST_EdgeSlab)), Sketch.Profile,
//   Curve.IsBound (P9-31: an unbound sketch curve has no ends and is counted, not read; P9-34: a line pick on such a
//   floor replies index null with index_note saying why),
//   Curve.Tessellate() and Curve.Evaluate(0.5, true) (points along a curved sketch edge), Arc.Center and Arc.Radius, and
//   Ellipse.Center, RadiusX, RadiusY and XDirection (its extremes, P9-25 and P9-28: a tessellation can miss an arc's
//   apex, and an ellipse's need not be at its parameter midpoint), so the outer loop is found by its true plan extent,
//   FilteredElementCollector.WherePasses(ElementCategoryFilter(OST_EdgeSlab)).WhereElementIsElementType() (slab edge types)
// Unverified in Revit (owner session required): that the edges of the floor's solid whose face is one of GetTopFaces
//   carry the references NewSlabEdge takes; that the floor's sketch keeps the order floor.create gave its boundary; that
//   a slab edge is among its host floor's dependent elements; that the profile offsets read back as set. Each is read
//   back and rolls back on a difference, or Revit's own refusal is answered transaction_failed with nothing kept.
internal static partial class CommandExecutor
{
    // HostedSweep subclasses (SlabEdge, Fascia, Gutter) and their types cannot be filtered by class (ElementClassFilter and
    // OfClass throw for them): slab edges and their types are found by category.
    static ElementCategoryFilter SlabEdgeCategory() => new(BuiltInCategory.OST_EdgeSlab);
    static SlabEdgeType[] SlabEdgeTypes(Document d) => new FilteredElementCollector(d).WherePasses(SlabEdgeCategory()).WhereElementIsElementType().OfType<SlabEdgeType>().ToArray();

    // query.family_symbols with category slab_edge: element types, not family symbols, in the same rows.
    static string QuerySlabEdgeTypes(Document d) =>
        CommandReadback.SymbolsJson(RevitFamilyRules.SlabEdge, SlabEdgeTypes(d).Select(type => new SymbolRow(type.FamilyName, type.Name, type.UniqueId, true, false)));

    // The floor's own sketch boundary, every loop in order with its loop number, and how many sketches the floor owns;
    // the curves are empty unless it owns exactly one (CommandRulesSlabEdge.Pick then refuses an index). Unbound: how many
    // of its curves have no ends (P9-31: GetEndPoint throws for them); the curves are then empty too, and Pick refuses an
    // index (a line pick is found with no index and says why, P9-34).
    static (SlabEdgeSketchCurve[] Curves, int Sketches, int Unbound) FloorSketch(Floor floor)
    {
        var sketches = floor.GetDependentElements(new ElementClassFilter(typeof(Sketch)))
            .Select(id => floor.Document.GetElement(id)).OfType<Sketch>().Where(sketch => sketch.OwnerId == floor.Id).ToArray();
        if (sketches.Length != 1) return (Array.Empty<SlabEdgeSketchCurve>(), sketches.Length, 0);
        var curves = new List<SlabEdgeSketchCurve>();
        var number = 0;
        var unbound = 0;
        foreach (CurveArray loop in sketches[0].Profile)
        {
            foreach (Curve curve in loop)
            {
                if (!curve.IsBound)
                {
                    unbound++;
                }
                else
                {
                    curves.Add(new SlabEdgeSketchCurve(curve is Line, Plan(curve.GetEndPoint(0)), Plan(curve.GetEndPoint(1)), number,
                        curve is Line ? null : curve.Tessellate().Select(Plan).Append(Plan(curve.Evaluate(0.5, true))).ToArray(),
                        curve switch { Arc arcAt => Plan(arcAt.Center), Ellipse ellipseAt => Plan(ellipseAt.Center), _ => null },
                        curve switch { Arc arcRadius => Mm(arcRadius.Radius), Ellipse ellipseRadius => Mm(ellipseRadius.RadiusX), _ => (double?)null },
                        curve is Ellipse across ? Mm(across.RadiusY) : null,
                        curve is Ellipse axis ? new PlanPoint(axis.XDirection.X, axis.XDirection.Y) : null));
                }
            }
            number++;
        }
        return (unbound > 0 ? Array.Empty<SlabEdgeSketchCurve>() : curves.ToArray(), 1, unbound);
    }

    // The straight edges of the floor's top faces with their references; Key indexes the returned references.
    static (SlabEdgeTopEdge[] Edges, Reference[] References) FloorTopEdges(Document d, Floor floor)
    {
        var top = HostObjectUtils.GetTopFaces(floor).Select(reference => reference.ConvertToStableRepresentation(d)).ToHashSet(StringComparer.Ordinal);
        var edges = new List<SlabEdgeTopEdge>();
        var references = new List<Reference>();
        var geometry = floor.get_Geometry(new Options { ComputeReferences = true });
        if (geometry is null) return (edges.ToArray(), references.ToArray());
        foreach (var item in geometry)
        {
            if (item is not Solid solid) continue;
            foreach (Face face in solid.Faces)
            {
                if (face.Reference is not { } faceReference || !top.Contains(faceReference.ConvertToStableRepresentation(d))) continue;
                foreach (EdgeArray loop in face.EdgeLoops)
                    foreach (Edge edge in loop)
                        if (edge.AsCurve() is Line line && edge.Reference is { } reference)
                        {
                            edges.Add(new SlabEdgeTopEdge(references.Count, Position(line.GetEndPoint(0)), Position(line.GetEndPoint(1))));
                            references.Add(reference);
                        }
            }
        }
        return (edges.ToArray(), references.ToArray());
    }

    static WritePlan SlabEdgeWrite(Document d, SlabEdgeCreateArgs args)
    {
        var candidates = SlabEdgeTypes(d).Select(type => (Type: (ElementType)type, IsSlabEdge: true))
            .Concat(new FilteredElementCollector(d).WhereElementIsElementType().Cast<ElementType>().Where(type => type is not SlabEdgeType).Select(type => (Type: type, IsSlabEdge: false))).ToArray();
        var picked = CommandRulesSlabEdge.PickType(candidates.Select(candidate => new SlabEdgeTypeCandidate(candidate.Type.UniqueId, candidate.Type.Name, candidate.Type.FamilyName,
            candidate.IsSlabEdge, (candidate.Type.Category?.Name ?? candidate.Type.GetType().Name) + " type")).ToArray(), args.Type);
        var slabEdgeType = (SlabEdgeType)candidates[picked].Type;

        var resolved = new List<ResolvedSlabEdge>();
        var references = new ReferenceArray();
        for (var i = 0; i < args.Edges.Count; i++)
        {
            var field = "args.edges[" + i + "]";
            var element = d.GetElement(args.Edges[i].FloorUid) ?? throw new RevitCommandException(RevitCommandCodes.ReferenceNotFound, field + ".floor_uid", "no element with UniqueId " + args.Edges[i].FloorUid);
            var floor = element as Floor;
            var facts = floor is null
                ? new SlabEdgeFloorFacts(element.UniqueId, element.GetType().Name + (element.Category is { } category ? " (" + category.Name + ")" : ""), Array.Empty<SlabEdgeSketchCurve>(), Array.Empty<SlabEdgeTopEdge>(), 0)
                : null;
            Reference[] edgeReferences = Array.Empty<Reference>();
            if (floor is not null)
            {
                var (edges, found) = FloorTopEdges(d, floor);
                edgeReferences = found;
                var (sketch, sketches, unbound) = FloorSketch(floor);
                facts = new SlabEdgeFloorFacts(floor.UniqueId, null, sketch, edges, sketches, unbound);
            }
            var edge = CommandRulesSlabEdge.Pick(facts!, args.Edges[i], field);
            resolved.Add(edge);
            CommandRulesSlabEdge.CheckDistinct(resolved);
            references.Append(edgeReferences[edge.Edge.Key]);
        }

        SlabEdge? created = null;
        ObservedSlabEdge Observe(SlabEdge sweep)
        {
            // Every floor of the document, not only the requested ones, so a host that was not asked for shows.
            var hosts = CommandRulesSlabEdge.Hosts(new FilteredElementCollector(d).OfClass(typeof(Floor)).Cast<Floor>()
                .Select(floor => new SlabEdgeFloorDependents(floor.UniqueId, floor.GetDependentElements(SlabEdgeCategory()).Select(id => d.GetElement(id)?.UniqueId).OfType<string>().ToArray())), sweep.UniqueId);
            var box = sweep.get_BoundingBox(null);
            return new ObservedSlabEdge(sweep.UniqueId, d.GetElement(sweep.GetTypeId())?.UniqueId, hosts, Mm(sweep.VerticalOffset), Mm(sweep.HorizontalOffset),
                box is null ? null : Position(box.Min), box is null ? null : Position(box.Max));
        }
        return new WritePlan(
            () =>
            {
                created = d.Create.NewSlabEdge(slabEdgeType, references) ?? throw new RevitCommandException(RevitCommandCodes.TransactionFailed, "args.edges", "Revit made no slab edge along these edges");
                if (args.VerticalOffset is { } vertical) created.VerticalOffset = U(vertical.Millimetres);
                if (args.HorizontalOffset is { } horizontal) created.HorizontalOffset = U(horizontal.Millimetres);
            },
            () => created is { IsValidObject: true } sweep
                ? CommandReadbackSlabEdge.SlabEdge(args, slabEdgeType.UniqueId, resolved, Observe(sweep))
                : "the slab edge no longer exists",
            () => CommandReadbackSlabEdge.SlabEdgeJson(resolved, Observe(created!)),
            () => new[] { created!.UniqueId },
            Array.Empty<string>);
    }
}
