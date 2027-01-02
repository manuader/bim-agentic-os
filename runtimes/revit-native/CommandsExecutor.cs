using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using Bim.Core;
using RevitElement = Autodesk.Revit.DB.Element;
namespace Bim.Revit;

// C03 (ADR0009) Revit executor for catalogue v1. Only invoked by App.Execute on Revit's serialized ExternalEvent
// thread, before any transaction exists. Every decision that needs no Revit object lives in CommandsContract.cs and
// CommandsReadback.cs (unit-tested); this file only reads Revit facts, calls the Revit API and converts units.
// Evidence level: compiled against the Revit 2025 reference assemblies in CI; nothing here has run in Revit (C04).
//
// Revit 2025 API used (https://www.revitapidocs.com/2025/):
//   Wall.Create(Document, Curve, ElementId, ElementId, double, double, bool, bool)  0ce4c555-4cee-f5fd-2e84-43cacf34ac5c
//   Arc.Create(XYZ center, double radius, double startAngle, double endAngle, XYZ xAxis, XYZ yAxis)  bb8e759b-a0a6-ce55-59df-529f228d5c06
//     (angles in radians, start < end, radius at most 30000 ft)
//   Arc.Create(XYZ end0, XYZ end1, XYZ pointOnArc), Line.CreateBound(XYZ, XYZ)
//   Floor.Create(Document, IList<CurveLoop>, ElementId, ElementId)  a9c74a9f-46eb-a1b7-608e-2039f06be579 (2022+)
//   BoundaryValidation.IsValidHorizontalBoundary(IList<CurveLoop>)  4bd740a2-fa9e-24c5-eb53-c0dac642f1e9
//   Level.ProjectElevation (elevation relative to the project origin, whatever Elevation Base says)
//   Document.Create.NewFamilyInstance(XYZ, FamilySymbol, Element host, Level, StructuralType) and
//   Document.Create.NewRoom(Level, UV): same calls as NativeRoomFixture.cs, which ran in Revit 2025.
//   FailureHandlingOptions.SetFailuresPreprocessor / SetClearAfterRollback, FailuresAccessor.GetFailureMessages /
//   DeleteWarning (FailuresAccessor dea68b06-a061-fc05-d814-db741f2e7f14).
// Partial: catalogue v2 (roofs, stairs, curtain walls, floor openings) is in CommandsExecutorV2.cs; view commands
// (P4-01: plan, section, 3D) are in CommandsExecutorViews.cs; structure commands (P9-02: grids, columns, beams,
// foundations) are in CommandsExecutorStructure.cs; documentation commands (P4-02: dimensions, tags, schedules,
// sheets) are in CommandsExecutorDocumentation.cs; element.set_parameter and element.delete (P1-05) are in
// CommandsExecutorModify.cs; query.materials and roof_type.create are in CommandsExecutorMaterials.cs;
// family.load and family_instance.place are in CommandsExecutorFamilies.cs; site commands (toposolids and
// subdivisions) are in CommandsExecutorSite.cs; wall.set_profile is in CommandsExecutorWallProfile.cs; fill patterns,
// materials, layered wall/floor types and element.change_type are in CommandsExecutorMaterialTypes.cs;
// view.export_image and document.save are in CommandsExecutorExportSave.cs; document.save_copy is in
// CommandsExecutorSaveCopy.cs; document.save_as is in CommandsExecutorSaveAs.cs; command.batch is in CommandsExecutorBatch.cs; roof.create_extrusion is in
// CommandsExecutorRoofExtrusion.cs; direct_shape.create is in CommandsExecutorDirectShape.cs;
// element.move and element.copy are in CommandsExecutorTransform.cs; element.rotate and element.mirror are in
// CommandsExecutorRotateMirror.cs; query.ceiling_types and ceiling.create are in CommandsExecutorCeiling.cs, and the
// height offset and slope arrow of floor.create (P9-10) in CommandsExecutorFloorPlacement.cs; room_separator.create and
// shaft.create are in CommandsExecutorSeparatorShaft.cs; view.export_pdf is in CommandsExecutorExportPdf.cs;
// view.create_elevation is in CommandsExecutorElevation.cs; view.duplicate is in CommandsExecutorViewDuplicate.cs;
// text_note.create, detail_line.create and filled_region.create are in CommandsExecutorDetailItems.cs;
// view.create_drafting and view.create_callout are in CommandsExecutorCallout.cs; slab_edge.create and the slab edge
// types of query.family_symbols are in CommandsExecutorSlabEdge.cs; element.array is in CommandsExecutorArray.cs;
// railing.create, railing.create_on_host and the railing types of query.family_symbols are in CommandsExecutorRailing.cs;
// wall_opening.create is in CommandsExecutorWallOpening.cs; wall.attach is in CommandsExecutorWallAttach.cs;
// foundation.create_slab is in CommandsExecutorFoundationSlab.cs.
internal static partial class CommandExecutor
{
    public static string Run(UIApplication app, Request request)
    {
        try { return Execute(app, request); }
        catch (RevitCommandException error) { return CommandResponses.Failure(error); }
        catch (Exception error) { return CommandResponses.Failure(error); }
    }

    static string Execute(UIApplication app, Request r)
    {
        // Raw text of the Command member as received: JsonElement keeps the original bytes.
        var request = CommandWire.Bind(r.DocumentPath, r.UniqueId, r.Metres, r.Batch is not null || r.Checkpoint is not null, r.Command?.GetRawText());
        var envelope = request.Envelope;
        var d = app.ActiveUIDocument?.Document ?? throw new RevitCommandException(RevitCommandCodes.DocumentConflict, "document.path", "no active document");
        CommandAdmission.Check(envelope, Facts(d), Policy, RevitFileSystemProbe.Real);
        return Dispatch(d, request);
    }

    // After admission. command.batch (CommandsExecutorBatch.cs) calls this once per step inside its transaction group.
    static string Dispatch(Document d, CommandRequest request)
    {
        var envelope = request.Envelope;
        // Queries never read or write the receipt store.
        if (!envelope.Spec.Writes) return CommandResponses.Success(request, Array.Empty<string>(), Array.Empty<string>(), Query(d, envelope), Array.Empty<string>()).ToJson();
        var store = ReadReceipts(d);
        switch (CommandReceiptStore.Decide(store.Receipts, envelope.OperationId, request.RequestSha256))
        {
            case CommandReceiptAction.Replay: return CommandReceiptStore.ReplayJson(store.Receipts[envelope.OperationId]);
            case CommandReceiptAction.Conflict: throw CommandReceiptStore.Conflict(envelope.OperationId);
        }
        // document.save (CommandsExecutorExportSave.cs) saves without a transaction and stores no receipt: recording one
        // would leave the document modified again right after the save.
        if (envelope.Args is DocumentSaveArgs) return SaveExecute(d, request);
        // document.save_copy (P1-08, CommandsExecutorSaveCopy.cs): Save As to a new test copy, no transaction, no receipt.
        if (envelope.Args is DocumentSaveCopyArgs saveCopy) return SaveCopyExecute(d, request, saveCopy);
        // document.save_as (P9-08, CommandsExecutorSaveAs.cs): Save As into an enabled root, no transaction, no receipt.
        if (envelope.Args is DocumentSaveAsArgs saveAs) return SaveAsExecute(d, request, saveAs);
        if (envelope.Args is CommandBatchArgs batch) return BatchExecute(d, request, store, batch);
        // Modify and delete (P1-05, CommandsExecutorModify.cs) run their own transactions: a dry run stores no receipt.
        if (envelope.Args is ElementSetParameterArgs or ElementDeleteArgs) return ModifyExecute(d, request, store);
        CommandReceiptStore.EnsureRoom(store.Receipts);
        var plan = envelope.Args switch
        {
            WallCreateArgs wall => WallPlan(d, wall),
            OpeningPlaceArgs opening => OpeningPlan(d, opening),
            FloorCreateArgs floor => FloorPlan(d, floor),
            CeilingCreateArgs ceiling => CeilingWrite(d, ceiling),
            RoomCreateArgs room => RoomPlan(d, room),
            RoomSeparatorCreateArgs separator => RoomSeparatorWrite(d, separator),
            ShaftCreateArgs shaft => ShaftWrite(d, shaft),
            RoofFootprintCreateArgs roof => RoofPlan(d, roof),
            RoofExtrusionCreateArgs extrusion => RoofExtrusionPlan(d, extrusion),
            DirectShapeCreateArgs directShape => DirectShapeWrite(d, directShape),
            ElementMoveArgs move => MovePlan(d, move),
            ElementCopyArgs copy => CopyPlan(d, copy),
            ElementRotateArgs rotate => RotatePlan(d, rotate),
            ElementMirrorArgs mirror => MirrorPlan(d, mirror),
            ElementArrayArgs array => ArrayPlan(d, array),
            RailingCreateArgs railing => RailingWrite(d, railing),
            RailingOnHostArgs onHost => RailingOnHostWrite(d, onHost),
            WallOpeningCreateArgs wallOpening => WallOpeningWrite(d, wallOpening),
            WallAttachArgs wallAttach => WallAttachWrite(d, wallAttach),
            FoundationSlabCreateArgs foundationSlab => FoundationSlabWrite(d, foundationSlab),
            CurtainWallCreateArgs curtain => CurtainWallPlan(d, curtain),
            FloorOpeningCreateArgs opening => FloorOpeningPlan(d, opening),
            ViewPlanCreateArgs view => ViewPlanWrite(d, view),
            ViewSectionCreateArgs view => ViewSectionWrite(d, view),
            View3DCreateArgs view => View3DWrite(d, view),
            ViewElevationCreateArgs view => ViewElevationWrite(d, view),
            ViewDuplicateArgs view => ViewDuplicateWrite(d, view),
            TextNoteCreateArgs note => TextNoteWrite(d, note),
            DetailLineCreateArgs line => DetailLineWrite(d, line),
            FilledRegionCreateArgs region => FilledRegionWrite(d, region),
            ViewDraftingCreateArgs view => ViewDraftingWrite(d, view),
            ViewCalloutCreateArgs view => ViewCalloutWrite(d, view),
            SlabEdgeCreateArgs edge => SlabEdgeWrite(d, edge),
            GridCreateArgs grid => GridWrite(d, grid),
            StructuralColumnCreateArgs column => ColumnWrite(d, column),
            StructuralBeamCreateArgs beam => BeamWrite(d, beam),
            IsolatedFoundationCreateArgs footing => IsolatedFoundationWrite(d, footing),
            WallFoundationCreateArgs foundation => WallFoundationWrite(d, foundation),
            DimensionLinearCreateArgs dimension => DimensionWrite(d, dimension),
            TagCreateArgs tag => TagWrite(d, tag),
            ScheduleCreateArgs schedule => ScheduleWrite(d, schedule),
            SheetCreateArgs sheet => SheetWrite(d, sheet),
            SheetPlaceViewArgs place => PlaceViewWrite(d, place),
            RoofTypeCreateArgs roofType => RoofTypeWrite(d, roofType),
            FamilyLoadArgs load => FamilyLoadWrite(d, load),
            FamilyInstancePlaceArgs instance => FamilyInstanceWrite(d, instance),
            ToposolidCreateArgs toposolid => ToposolidWrite(d, toposolid),
            ToposolidSubdivisionCreateArgs subdivision => ToposolidSubdivisionWrite(d, subdivision),
            MaterialCreateArgs material => MaterialCreateWrite(d, material),
            MaterialSetArgs material => MaterialSetWrite(d, material),
            WallTypeCreateArgs wallType => WallTypeWrite(d, wallType),
            FloorTypeCreateArgs floorType => FloorTypeWrite(d, floorType),
            ElementChangeTypeArgs change => ChangeTypeWrite(d, change),
            // A stair is created through a StairsEditScope, which cannot start inside the plan's write transaction.
            StairCreateArgs => null,
            // A wall profile is edited through a SketchEditScope (CommandsExecutorWallProfile.cs), for the same reason.
            WallSetProfileArgs => null,
            _ => throw new RevitCommandException(RevitCommandCodes.CommandUnknown, "command", envelope.Command),
        };
        if (plan is null && envelope.Args is WallSetProfileArgs profile) return WriteWallProfile(d, request, store, profile);
        if (plan is null) return WriteStair(d, request, store, (StairCreateArgs)envelope.Args);
        return Write(d, request, store, plan);
    }

    // The repository allowlist found from the add-in's own location (staged under .bim/native-runs/<run>/addin).
    internal static CommandDocumentFacts Facts(Document d) =>
        new(d.PathName, d.ProjectInformation?.UniqueId, d.IsReadOnly, d.IsFamilyDocument, d.IsWorkshared, d.IsModifiable);

    internal static RevitCommandPolicy Policy()
    {
        var directory = Path.GetDirectoryName(typeof(CommandExecutor).Assembly.Location);
        return string.IsNullOrEmpty(directory) ? RevitCommandPolicy.None : RevitCommandPolicy.ForRepository(directory);
    }

    // ---- Units: millimetres at the boundary, Revit internal units inside, always through UnitUtils ----
    static double U(double millimetres) => UnitUtils.ConvertToInternalUnits(millimetres, UnitTypeId.Millimeters);
    static double Mm(double internalLength) => LengthUnits.NormalizeMillimetres(UnitUtils.ConvertFromInternalUnits(internalLength, UnitTypeId.Millimeters));
    static double Mm2(double internalArea) => UnitUtils.ConvertFromInternalUnits(internalArea, UnitTypeId.SquareMeters) * 1e6;
    static PlanPoint Plan(XYZ point) => new(Mm(point.X), Mm(point.Y));
    static XYZ At(Point2 point, double z) => new(U(point.X.Millimetres), U(point.Y.Millimetres), z);
    static double? LengthParameter(RevitElement element, BuiltInParameter parameter) =>
        element.get_Parameter(parameter) is { HasValue: true, StorageType: StorageType.Double } value ? Mm(value.AsDouble()) : null;
    static string UniqueIdOf(Document d, ElementId id) => d.GetElement(id)?.UniqueId ?? "";

    // ---- Collections and reference resolution (rules in CommandReferences) ----
    static Level[] Levels(Document d) => new FilteredElementCollector(d).OfClass(typeof(Level)).Cast<Level>().ToArray();
    static WallType[] WallTypes(Document d) => new FilteredElementCollector(d).OfClass(typeof(WallType)).Cast<WallType>().ToArray();
    static FloorType[] FloorTypes(Document d) => new FilteredElementCollector(d).OfClass(typeof(FloorType)).Cast<FloorType>().Where(type => CommandRules.OffersFloorType(type.IsFoundationSlab)).ToArray();
    // category: a query.family_symbols category (RevitFamilyRules.SymbolCategories), door and window included.
    static FamilySymbol[] Symbols(Document d, string category) => new FilteredElementCollector(d).OfClass(typeof(FamilySymbol))
        .OfCategory(Enum.Parse<BuiltInCategory>(RevitFamilyRules.BuiltInCategory(category))).Cast<FamilySymbol>().ToArray();
    static bool WallHosted(FamilySymbol symbol) => symbol.Family.FamilyPlacementType == FamilyPlacementType.OneLevelBasedHosted;

    static T Resolve<T>(T[] items, Func<T, CommandCandidate> candidate, string reference, string field, string kind) =>
        items[CommandReferences.Resolve(reference, items.Select(candidate).ToArray(), field, kind)];
    static Level ResolveLevel(Document d, string reference, string field) => Resolve(Levels(d), level => new CommandCandidate(level.UniqueId, level.Name), reference, field, "level");

    // ---- Queries: no transaction, no write ----
    static string Query(Document d, RevitCommandEnvelope envelope) => envelope.Args switch
    {
        EmptyQueryArgs when envelope.Command == "query.levels" =>
            CommandReadback.LevelsJson(Levels(d).Select(level => new LevelRow(level.Name, level.UniqueId, Mm(level.Elevation), Mm(level.ProjectElevation)))),
        EmptyQueryArgs when envelope.Command == "query.wall_types" =>
            CommandReadback.WallTypesJson(WallTypes(d).Select(type => new WallTypeRow(type.Name, type.UniqueId, type.Kind.ToString(), WallTypeWidth(type)))),
        EmptyQueryArgs when envelope.Command == "query.floor_types" =>
            CommandReadback.FloorTypesJson(FloorTypes(d).Select(type => new FloorTypeRow(type.Name, type.UniqueId, type.GetCompoundStructure() is { } layers ? Mm(layers.GetWidth()) : null))),
        FamilySymbolQueryArgs { Category: RevitFamilyRules.SlabEdge } => QuerySlabEdgeTypes(d),
        FamilySymbolQueryArgs { Category: RevitFamilyRules.Railing } => QueryRailingTypes(d),
        FamilySymbolQueryArgs symbols =>
            CommandReadback.SymbolsJson(symbols.Category, Symbols(d, symbols.Category).Select(symbol => new SymbolRow(symbol.Family.Name, symbol.Name, symbol.UniqueId, symbol.IsActive, WallHosted(symbol), symbol.Family.FamilyPlacementType.ToString()))),
        EmptyQueryArgs when envelope.Command == "query.toposolid_types" => QuerySite(d),
        EmptyQueryArgs when envelope.Command == "query.ceiling_types" => QueryCeilingTypes(d),
        FillPatternQueryArgs patterns => QueryFillPatterns(d, patterns),
        // Read-only: writes image files under .bim/exports only; a visual style change is rolled back.
        ViewExportImageArgs export => ExportImage(d, export),
        // Read-only: writes one PDF under .bim/exports only, no transaction.
        ViewExportPdfArgs pdf => ExportPdf(d, pdf),
        JournalQueryArgs journal => QueryJournal(d, journal),
        _ => QueryV2(d, envelope),
    };

    static double? WallTypeWidth(WallType type) => CommandRules.ReportsWallTypeWidth(type.Kind.ToString()) ? Mm(type.Width) : null;

    // ---- Writes ----
    // Apply runs inside the one write Transaction; Check returns a readback mismatch (or null) and runs before the
    // transaction commits and again after Revit's failure processing; Readback is the reply's readback JSON.
    // Deleted: the elements the write removed (element.mirror without keep_original when Revit replaces an original); none when omitted.
    // Warnings: what the committed result lacks without being a mismatch, added to Revit's own; none when omitted.
    sealed record WritePlan(Action Apply, Func<string?> Check, Func<string> Readback, Func<IReadOnlyList<string>> Created, Func<IReadOnlyList<string>> Modified, Func<IReadOnlyList<string>>? Deleted = null, Func<IReadOnlyList<string>>? Warnings = null);

    static string Write(Document d, CommandRequest request, ReceiptStore store, WritePlan plan)
    {
        var envelope = request.Envelope;
        var failures = new CommandFailures();
        using var group = new TransactionGroup(d, "BIM Agentic OS " + envelope.Command + " " + envelope.OperationId);
        if (group.Start() != TransactionStatus.Started) throw new RevitCommandException(RevitCommandCodes.TransactionFailed, null, "transaction group did not start");
        try
        {
            using (var tx = new Transaction(d, "BIM Agentic OS " + envelope.Command))
            {
                if (tx.Start() != TransactionStatus.Started) throw new RevitCommandException(RevitCommandCodes.TransactionFailed, null, "transaction did not start");
                var options = tx.GetFailureHandlingOptions();
                options.SetFailuresPreprocessor(failures);
                options.SetClearAfterRollback(true);
                tx.SetFailureHandlingOptions(options);
                try
                {
                    plan.Apply();
                    d.Regenerate();
                    if (plan.Check() is { } before) throw Mismatch(before);
                    var status = tx.Commit();
                    if (status != TransactionStatus.Committed)
                        throw new RevitCommandException(RevitCommandCodes.TransactionFailed, null, failures.Errors.Count > 0 ? string.Join("; ", failures.Errors) : "Revit did not commit the transaction (" + status + ")");
                }
                catch
                {
                    if (tx.GetStatus() == TransactionStatus.Started) tx.RollBack();
                    throw;
                }
            }
            // Failure processing may delete or change elements: read back again before the receipt is persisted.
            if (plan.Check() is { } after) throw Mismatch(after);
            var response = CommandResponses.Success(request, plan.Created(), plan.Modified(), plan.Readback(), failures.Warnings.Concat(plan.Warnings?.Invoke() ?? Array.Empty<string>()).ToArray(), plan.Deleted?.Invoke());
            return Persist(d, request, store, group, response);
        }
        catch
        {
            if (group.GetStatus() == TransactionStatus.Started) group.RollBack();
            throw;
        }
    }

    // Records the receipt in its own transaction inside the started group, then assimilates the group. The caller
    // rolls the group back if this throws.
    static string Persist(Document d, CommandRequest request, ReceiptStore store, TransactionGroup group, RevitCommandResponse response)
    {
        var envelope = request.Envelope;
        store.Receipts[envelope.OperationId] = CommandReceiptStore.Record(request, response);
        using (var receiptTx = new Transaction(d, "BIM Agentic OS command receipt"))
        {
            if (receiptTx.Start() != TransactionStatus.Started) throw new RevitCommandException(RevitCommandCodes.TransactionFailed, null, "receipt transaction did not start");
            try
            {
                var storage = store.Storage ?? DataStorage.Create(d);
                var entity = new Entity(ReceiptSchema());
                entity.Set(CommandReceiptStore.PayloadField, CommandReceiptStore.SerializeBounded(store.Receipts));
                storage.SetEntity(entity);
                if (receiptTx.Commit() != TransactionStatus.Committed) throw new RevitCommandException(RevitCommandCodes.TransactionFailed, null, "receipt transaction did not commit");
            }
            catch
            {
                if (receiptTx.GetStatus() == TransactionStatus.Started) receiptTx.RollBack();
                throw;
            }
        }
        if (group.Assimilate() != TransactionStatus.Committed) throw new RevitCommandException(RevitCommandCodes.TransactionFailed, null, "transaction group did not commit");
        return response.ToJson();
    }

    static RevitCommandException Mismatch(string detail) => new(RevitCommandCodes.TransactionFailed, null, "readback mismatch, rolled back: " + detail);

    static WritePlan WallPlan(Document d, WallCreateArgs args)
    {
        var level = ResolveLevel(d, args.Level, "args.level");
        var type = Resolve(WallTypes(d), wallType => new CommandCandidate(wallType.UniqueId, wallType.Name), args.Type, "args.type", "wall type");
        CommandRules.CheckWallTypeForCreate(type.Kind.ToString());
        var expected = CommandGeometry.Wall(args.Curve);
        Wall? wall = null;
        ObservedWall Observe(Wall created) => ObserveWall(d, created);
        return new WritePlan(
            () =>
            {
                // The base line lies in the level's plane; Base Offset is the separate offset argument.
                wall = Wall.Create(d, WallCurveAt(args.Curve, level.ProjectElevation), type.Id, level.Id, U(args.Height.Millimetres), U(args.BaseOffset.Millimetres), false, args.Structural);
                // Owner, Revit 2025.2: the exterior face lands on the left of start -> end; flip swaps it.
                if (args.Flip) wall.Flip();
            },
            () => wall is { IsValidObject: true } created
                ? CommandReadback.Wall(expected, level.UniqueId, type.UniqueId, args.Height.Millimetres, args.BaseOffset.Millimetres, args.Structural, Observe(created), args.Flip)
                : "the wall no longer exists",
            () => CommandReadback.WallJson(Observe(wall!)),
            () => new[] { wall!.UniqueId },
            Array.Empty<string>);
    }

    // Shared with curtain_wall.create (CommandsExecutorV2.cs).
    static ObservedWall ObserveWall(Document d, Wall created)
    {
        var curve = (created.Location as LocationCurve)?.Curve ?? throw Mismatch("wall has no location curve");
        var arc = curve as Arc;
        return new ObservedWall(created.UniqueId, UniqueIdOf(d, created.LevelId), created.WallType.UniqueId, arc is not null,
            Plan(curve.GetEndPoint(0)), Plan(curve.GetEndPoint(1)), Mm(curve.Length), arc is null ? null : Mm(arc.Radius), arc is null ? null : Plan(arc.Center),
            LengthParameter(created, BuiltInParameter.WALL_USER_HEIGHT_PARAM), LengthParameter(created, BuiltInParameter.WALL_BASE_OFFSET),
            created.get_Parameter(BuiltInParameter.WALL_STRUCTURAL_SIGNIFICANT) is { HasValue: true, StorageType: StorageType.Integer } flag ? flag.AsInteger() != 0 : null,
            created.Flipped, arc is null ? CommandReadback.ExteriorSide(Plan(curve.GetEndPoint(0)), Plan(curve.GetEndPoint(1)), created.Orientation.X, created.Orientation.Y) : null);
    }

    // The wall location curve in the plane z (internal units).
    static Curve WallCurveAt(WallCurve curve, double z) => curve switch
    {
        LineWallCurve line => Line.CreateBound(At(line.Start, z), At(line.End, z)),
        ArcThroughWallCurve arc => Arc.Create(At(arc.Start, z), At(arc.End, z), At(arc.Through, z)),
        ArcCenterWallCurve arc => Arc.Create(At(arc.Center, z), U(arc.Radius.Millimetres), arc.StartAngle.Radians, arc.EndAngle.Radians, XYZ.BasisX, XYZ.BasisY),
        _ => throw new RevitCommandException(RevitCommandCodes.ArgsInvalid, "args.curve", "unsupported curve"),
    };

    static WritePlan OpeningPlan(Document d, OpeningPlaceArgs args)
    {
        var host = d.GetElement(args.HostWallUid) as Wall ?? throw new RevitCommandException(RevitCommandCodes.ReferenceNotFound, "args.host_wall_uid", "no wall with UniqueId " + args.HostWallUid);
        var hostCurve = (host.Location as LocationCurve)?.Curve ?? throw new RevitCommandException(RevitCommandCodes.ReferenceNotFound, "args.host_wall_uid", "the host wall has no location curve");
        // WALL_KEY_REF_PARAM holds the WallLocationLine; only Wall Centerline puts the location curve in the wall's middle.
        var centerline = host.get_Parameter(BuiltInParameter.WALL_KEY_REF_PARAM) is { HasValue: true, StorageType: StorageType.Integer } keyRef && keyRef.AsInteger() == (int)WallLocationLine.WallCenterline;
        CommandRules.CheckOpeningHost(host.WallType.Kind.ToString(), centerline);
        var level = d.GetElement(host.LevelId) as Level ?? throw new RevitCommandException(RevitCommandCodes.TransactionFailed, null, "the host wall has no base level");
        var symbol = Resolve(Symbols(d, args.Category), candidate => new CommandCandidate(candidate.UniqueId, candidate.Name, CommandReferences.Qualified(candidate.Family.Name, candidate.Name)), args.Symbol, "args.symbol", args.Category + " family type");
        if (!WallHosted(symbol)) throw new RevitCommandException(RevitCommandCodes.ReferenceNotFound, "args.symbol", "family type is not wall-hosted");
        // position_along_mm from the host curve start -> normalized parameter -> Curve.Evaluate(parameter, normalized: true).
        var parameter = CommandGeometry.OpeningParameter(Mm(hostCurve.Length), args.PositionAlong.Millimetres, "args.position_along_mm");
        var onCurve = hostCurve.Evaluate(parameter, true);
        var expectedPoint = Plan(onCurve);
        var sill = args.Category == "window" ? args.Sill : null;
        FamilyInstance? instance = null;
        var activated = false;
        ObservedOpening Observe(FamilyInstance created) => new(created.UniqueId, created.Host?.UniqueId, created.Symbol.UniqueId,
            created.Location is LocationPoint point ? Plan(point.Point) : null, LengthParameter(created, BuiltInParameter.INSTANCE_SILL_HEIGHT_PARAM));
        return new WritePlan(
            () =>
            {
                if (!symbol.IsActive) { symbol.Activate(); activated = true; d.Regenerate(); }
                var location = new XYZ(onCurve.X, onCurve.Y, level.ProjectElevation + (sill is { } height ? U(height.Millimetres) : 0));
                instance = d.Create.NewFamilyInstance(location, symbol, host, level, StructuralType.NonStructural);
                if (sill is { } requested)
                {
                    var sillParameter = instance.get_Parameter(BuiltInParameter.INSTANCE_SILL_HEIGHT_PARAM);
                    if (sillParameter is null || sillParameter.IsReadOnly || !sillParameter.Set(U(requested.Millimetres)))
                        throw new RevitCommandException(RevitCommandCodes.TransactionFailed, "args.sill_mm", "the sill height of this window cannot be set");
                }
            },
            () => instance is { IsValidObject: true } created
                ? CommandReadback.Opening(host.UniqueId, symbol.UniqueId, expectedPoint, sill?.Millimetres, Observe(created))
                : "the " + args.Category + " no longer exists",
            () => CommandReadback.OpeningJson(args.Category, Observe(instance!)),
            () => new[] { instance!.UniqueId },
            () => activated ? new[] { host.UniqueId, symbol.UniqueId } : new[] { host.UniqueId });
    }

    // The one closed outline of a floor or ceiling. Floor.Create ignores the loop elevation; the loop is drawn in the
    // level plane z (internal units) anyway.
    static List<CurveLoop> OutlineLoops(IReadOnlyList<Point2> boundary, double z)
    {
        var points = boundary.Select(point => At(point, z)).ToArray();
        var loop = new CurveLoop();
        for (var i = 0; i < points.Length; i++) loop.Append(Line.CreateBound(points[i], points[(i + 1) % points.Length]));
        var loops = new List<CurveLoop> { loop };
        if (!BoundaryValidation.IsValidHorizontalBoundary(loops))
            throw new RevitCommandException(RevitCommandCodes.TransactionFailed, "args.boundary", "Revit BoundaryValidation.IsValidHorizontalBoundary refused the outline");
        return loops;
    }

    static WritePlan FloorPlan(Document d, FloorCreateArgs args)
    {
        var level = ResolveLevel(d, args.Level, "args.level");
        var type = Resolve(FloorTypes(d), floorType => new CommandCandidate(floorType.UniqueId, floorType.Name), args.Type, "args.type", "floor type");
        var loops = OutlineLoops(args.Boundary, level.ProjectElevation);
        // height_offset_mm or slope requested: CommandsExecutorFloorPlacement.cs. Without them this path is unchanged.
        if (args.HeightOffset is not null || args.Slope is not null) return FloorPlacementPlan(d, args, level, type, loops);
        var expectedArea = CommandGeometry.PolygonAreaMm2(args.Boundary);
        Floor? floor = null;
        ObservedFloor Observe(Floor created) => new(created.UniqueId, UniqueIdOf(d, created.LevelId), created.FloorType.UniqueId,
            created.get_Parameter(BuiltInParameter.HOST_AREA_COMPUTED) is { HasValue: true, StorageType: StorageType.Double } area ? Mm2(area.AsDouble()) : null);
        return new WritePlan(
            () => floor = Floor.Create(d, loops, type.Id, level.Id),
            () => floor is { IsValidObject: true } created ? CommandReadback.Floor(level.UniqueId, type.UniqueId, expectedArea, Observe(created)) : "the floor no longer exists",
            () => CommandReadback.FloorJson(Observe(floor!)),
            () => new[] { floor!.UniqueId },
            Array.Empty<string>);
    }

    static WritePlan RoomPlan(Document d, RoomCreateArgs args)
    {
        var level = ResolveLevel(d, args.Level, "args.level");
        Room? room = null;
        // Room.Name may read back as "name number"; ROOM_NAME holds the name alone.
        ObservedRoom Observe(Room created) => new(created.UniqueId, UniqueIdOf(d, created.LevelId), created.get_Parameter(BuiltInParameter.ROOM_NAME)?.AsString(), created.Number, Mm2(created.Area));
        return new WritePlan(
            () =>
            {
                room = d.Create.NewRoom(level, new UV(U(args.Point.X.Millimetres), U(args.Point.Y.Millimetres)));
                if (args.Name is { } name) room.Name = name;
                if (args.Number is { } number) room.Number = number;
            },
            () => room is { IsValidObject: true } created ? CommandReadback.Room(level.UniqueId, args.Name, args.Number, Observe(created)) : "the room no longer exists",
            () => CommandReadback.RoomJson(Observe(room!)),
            () => new[] { room!.UniqueId },
            Array.Empty<string>);
    }

    // ---- Receipt store: one DataStorage with its own schema (CommandReceiptStore.SchemaGuid) ----
    sealed record ReceiptStore(DataStorage? Storage, Dictionary<string, StoredCommandReceipt> Receipts);

    static ReceiptStore ReadReceipts(Document d)
    {
        var schema = Schema.Lookup(CommandReceiptStore.SchemaGuid);
        if (schema is null) return new ReceiptStore(null, CommandReceiptStore.Parse(null));
        var stores = new FilteredElementCollector(d).OfClass(typeof(DataStorage)).Cast<DataStorage>().Where(storage => storage.GetEntity(schema).IsValid()).ToArray();
        if (stores.Length > 1) throw new RevitCommandException(RevitCommandCodes.TransactionFailed, null, "receipt store ambiguous: " + stores.Length + " DataStorage elements");
        if (stores.Length == 0) return new ReceiptStore(null, CommandReceiptStore.Parse(null));
        return new ReceiptStore(stores[0], CommandReceiptStore.Parse(stores[0].GetEntity(schema).Get<string>(CommandReceiptStore.PayloadField)));
    }

    static Schema ReceiptSchema()
    {
        var existing = Schema.Lookup(CommandReceiptStore.SchemaGuid);
        if (existing != null) return existing;
        var builder = new SchemaBuilder(CommandReceiptStore.SchemaGuid);
        builder.SetSchemaName(CommandReceiptStore.SchemaName);
        builder.SetReadAccessLevel(AccessLevel.Public);
        builder.SetWriteAccessLevel(AccessLevel.Public);
        builder.AddSimpleField(CommandReceiptStore.PayloadField, typeof(string));
        return builder.Finish();
    }
}

// Collects Revit's failure messages for the write transaction: warnings are reported in the reply and removed so no
// modal dialog blocks the ExternalEvent; any error rolls the transaction back and becomes transaction_failed.
sealed class CommandFailures : IFailuresPreprocessor
{
    public List<string> Warnings { get; } = new();
    public List<string> Errors { get; } = new();

    public FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor)
    {
        var warnings = new List<FailureMessageAccessor>();
        var errors = false;
        foreach (var failure in failuresAccessor.GetFailureMessages())
        {
            var text = failure.GetDescriptionText();
            if (failure.GetSeverity() == FailureSeverity.Warning)
            {
                Warnings.Add(text);
                warnings.Add(failure);
            }
            else
            {
                Errors.Add(text);
                errors = true;
            }
        }
        if (errors) return FailureProcessingResult.ProceedWithRollBack;
        foreach (var warning in warnings) failuresAccessor.DeleteWarning(warning);
        return FailureProcessingResult.Continue;
    }
}
