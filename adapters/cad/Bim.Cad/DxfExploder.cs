using System.Globalization;
namespace Bim.Cad;

// Replaces every INSERT, recursively, by its block's entities in world coordinates:
// world = parent ∘ translate(insertion) ∘ rotate(rotation) ∘ scale(sx, sy) ∘ translate(-block base point).
// Under a similarity (uniform scale, rotation, mirror) arcs and circles stay arcs and circles (a mirror keeps the
// counter-clockwise sense by swapping the end angles, and negates polyline bulges); under a non-uniform scale they
// and bulged polyline segments are tessellated into straight polylines with an arc-tessellated warning (P6-104: points
// of a bulged segment up to half a turn taken from its chord, so a huge radius keeps them on the arc; P6-105: a bulged
// segment without a finite centre is drawn straight with an arc-drawn-straight warning per segment; P6-107: under a
// similarity a bulged segment whose block segment had a centre and whose placed segment has none, as a unit chord with
// bulge 1e-300 under a uniform scale 1e10, keeps its bulge with an arc-centre-lost warning per segment). Missing
// blocks and block cycles are skipped with warnings; nesting deeper than MaxDepth or more than MaxEntities output
// entities raise explode-limit. Every visited entity or INSERT and every warning also counts against MaxWork, so
// exponential nesting raises explode-limit quickly even when its leaves are empty, unsupported or missing blocks. P6-96:
// so do the vertices of every classic POLYLINE placed by an INSERT (VERTEX entities in the file; a model-space POLYLINE,
// which is not placed, and LWPOLYLINE vertices are not charged). P6-97: an ELLIPSE stays an ellipse under every insert
// transform, non-uniform and mirrored ones included (an affine image of an ellipse is an ellipse: DxfGeometry.Ellipse
// finds its new axes), and counts one unit like a LINE; a placed copy that is not finite is dropped with the warning
// ellipse-non-finite. P6-98: a SPLINE is placed by its control and fit points (an affine map of the control points
// maps a B-spline, rational or not, so non-uniform and mirrored transforms stay exact; knots, weights and flags are
// kept, the curve is never re-fitted); a placed copy counts one unit plus its control and fit points, and one that is
// not finite is dropped with the warning spline-non-finite. P6-114: a HATCH is placed edge by edge (points and arc axes
// through the affine map, exact under non-uniform and mirrored transforms; a bulge becomes an arc edge under a non-uniform
// one); a placed copy counts one unit plus its edges, and one that is not finite is dropped with hatch-non-finite.
// P6-115: a POINT is placed by its location and a SOLID or TRACE corner by corner (exact under every affine map; corner
// and loop order are kept, so a mirror reverses the loop's turning sense); each counts one unit, and a placed copy that
// is not finite is dropped with point-non-finite, solid-non-finite or trace-non-finite. P6-116: a DIMENSION is placed
// point by point (exact under every affine map) with its rotation turned through the map's linear part; it counts one
// unit, a placed copy that is not finite is dropped with dimension-non-finite, and the *D block it names is never
// placed (only INSERTs place blocks), so a dimension's drawn lines and text never become plan entities. P6-117: its clone
// point 12 is mapped like the other points, 51 like 50, 53 relative to the placed 50; 40, 41, 71, 72 are kept.
// Paper-space and invisible flags are inherited from enclosing INSERTs. A MINSERT array places the block once per cell
// (row-major), each cell's insert-path element written "key[row,column]"; every cell counts against MaxWork, its
// entities against MaxEntities.
// P6-34: a block's z axis is followed to first order. Every placement carries, next to its XY transform, where one
// unit of block z lands in world XY (zero at the top level and under exact +-Z normals); a nested INSERT's insertion
// height (DxfInsert.Elevation) shifts its placement by that much, and its own normal's horizontal part (ZAxisXY,
// through the XY transform) plus the enclosing z direction times its ZAxisZ becomes its block's. Under near +-Z
// normals this keeps nested elevations within 1e-6 of ezdxf. P6-36: the insert's Z scale (group 43) scales its block's
// z direction, the BLOCK base point z is subtracted along it, and a leaf LWPOLYLINE's elevation (group 38) shifts it
// like a nested insertion height; all are zero shifts when every level is exact +-Z. P6-38: so do the z of LINE end
// points (StartZ/EndZ), of a CIRCLE/ARC centre and of a TEXT/MTEXT or ATTDEF insertion (Elevation) under the block's
// z direction, and an INSERT's ATTRIBs (which live where the INSERT lives) under the enclosing z direction. The z
// members are consumed here: every placed copy has them 0, also one placed by an identity transform (P6-40); a
// model-space entity keeps what was read.
public static class DxfExploder
{
    public static DxfExplodedDrawing Explode(DxfDrawing drawing, DxfExplodeOptions options)
    {
        ArgumentNullException.ThrowIfNull(drawing);
        ArgumentNullException.ThrowIfNull(options);
        if (options.MaxDepth < 1) throw new ArgumentOutOfRangeException(nameof(options), "MaxDepth must be at least 1");
        if (options.MaxEntities < 1) throw new ArgumentOutOfRangeException(nameof(options), "MaxEntities must be at least 1");
        if (options.MaxWork < 1) throw new ArgumentOutOfRangeException(nameof(options), "MaxWork must be at least 1");
        if (options.ArcTessellationSegments < 4 || options.ArcTessellationSegments > 4096) throw new ArgumentOutOfRangeException(nameof(options), "ArcTessellationSegments must be in 4..4096");
        var context = new Context(drawing, options);
        foreach (var entity in drawing.Entities) context.Emit(entity, Affine.Identity, Array.Empty<string>(), null, false, false, 0);
        return new DxfExplodedDrawing(context.Output.ToArray(), context.Warnings.ToArray());
    }

    private sealed class Context
    {
        private static readonly Dictionary<string, int> repeatSkips = new(StringComparer.Ordinal);
        private readonly Dictionary<string, DxfBlock> blocks = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> stack = new();
        private readonly DxfExplodeOptions options;
        private long work;

        public Context(DxfDrawing drawing, DxfExplodeOptions options)
        {
            this.options = options;
            foreach (var block in drawing.Blocks) blocks.TryAdd(block.Name, block);
        }

        public List<DxfEntity> Output { get; } = new();
        public List<DxfWarning> Warnings { get; } = new();

        private void Spend(int line, int units = 1)
        {
            work += units;
            if (work > options.MaxWork)
                throw new DxfFormatException("explode-limit", line, "exploding inserts needs more than " + options.MaxWork.ToString(CultureInfo.InvariantCulture) + " work units (entities, inserts and warnings)");
        }

        private void Warn(string code, int line, string message)
        {
            Spend(line);
            Warnings.Add(new DxfWarning(code, line, message));
        }

        public void Emit(DxfEntity entity, Affine transform, IReadOnlyList<string> path, string? inheritedLayer, bool inheritedPaper, bool inheritedInvisible, int depth, Point2 zToXY = default)
        {
            var source = entity.Provenance;
            Spend(source.Line);
            if (depth > 0 && entity is DxfPolyline { Provenance.EntityType: "POLYLINE" } classic) Spend(source.Line, classic.Vertices.Count);
            if (depth > 0 && entity is DxfSpline placedSpline) Spend(source.Line, placedSpline.ControlPoints.Count + placedSpline.FitPoints.Count);
            if (depth > 0 && entity is DxfHatch placedHatch) Spend(source.Line, placedHatch.Loops.Sum(l => l.Edges.Count));
            var layer = inheritedLayer is not null && source.Layer == "0" ? inheritedLayer : source.Layer;
            var paper = source.PaperSpace || inheritedPaper;
            var invisible = source.Invisible || inheritedInvisible;
            var provenance = path.Count == 0 && layer == source.Layer && paper == source.PaperSpace && invisible == source.Invisible
                ? source
                : source with { Layer = layer, InsertPath = path, PaperSpace = paper, Invisible = invisible };
            if (entity is DxfInsert insert)
            {
                if (!blocks.TryGetValue(insert.BlockName, out var block))
                {
                    Warn("block-missing", source.Line, "INSERT references undefined block " + insert.BlockName);
                    return;
                }
                if (stack.Contains(block.Name, StringComparer.OrdinalIgnoreCase))
                {
                    Warn("block-cycle", source.Line, "INSERT of block " + block.Name + " inside itself skipped");
                    return;
                }
                if (depth + 1 > options.MaxDepth)
                    throw new DxfFormatException("explode-limit", source.Line, "block nesting deeper than " + options.MaxDepth.ToString(CultureInfo.InvariantCulture));
                var key = source.Handle ?? "@" + source.Line.ToString(CultureInfo.InvariantCulture);
                // The block's z direction in world XY (times the Z scale); the insertion's height moves the placement by
                // zToXY times it and the BLOCK base point z by -blockZ times it.
                var blockZ = (transform.ApplyVector(insert.ZAxisXY) + zToXY * insert.ZAxisZ) * insert.ScaleZ;
                var shift = zToXY * insert.Elevation - blockZ * block.BaseZ;
                var placed = shift.X != 0 || shift.Y != 0 ? Affine.Translate(shift).Compose(transform) : transform;
                if (!insert.IsArray)
                {
                    var local = Affine.Translate(insert.Insertion)
                        .Compose(Affine.Rotate(insert.RotationDegrees))
                        .Compose(Affine.Scale(insert.ScaleX, insert.ScaleY))
                        .Compose(Affine.Translate(new Point2(-block.BasePoint.X, -block.BasePoint.Y)));
                    EmitBlock(insert, block, key, transform, placed.Compose(local), zToXY, blockZ, path.Append(key).ToArray(), layer, paper, invisible, depth);
                    return;
                }
                // MINSERT: one placement per cell, row by row; every cell after the first also counts as visited work.
                for (var row = 0; row < insert.Rows; row++)
                {
                    for (var column = 0; column < insert.Columns; column++)
                    {
                        if (row > 0 || column > 0) Spend(source.Line);
                        var offset = new Point2(column * insert.ColumnSpacing, row * insert.RowSpacing);
                        var rotation = Affine.Rotate(insert.RotationDegrees);
                        var local = Affine.Translate(insert.Insertion)
                            .Compose(rotation)
                            .Compose(Affine.Translate(offset))
                            .Compose(Affine.Scale(insert.ScaleX, insert.ScaleY))
                            .Compose(Affine.Translate(new Point2(-block.BasePoint.X, -block.BasePoint.Y)));
                        // ATTRIBs are placed for cell (0,0); other cells shift them by the rotated cell offset.
                        var attributes = transform.Compose(Affine.Translate(rotation.ApplyVector(offset)));
                        EmitBlock(insert, block, key, attributes, placed.Compose(local), zToXY, blockZ, path.Append(DxfInsertPath.Cell(key, row, column)).ToArray(), layer, paper, invisible, depth);
                    }
                }
                return;
            }
            // P6-36/P6-38: a leaf's z (a LWPOLYLINE plane height, a centre or insertion z, a LINE start z) reaches world
            // XY through the enclosing near +-Z normals; a LINE end moves by its own z below.
            var lifted = zToXY.X != 0 || zToXY.Y != 0;
            if (lifted && LeafZ(entity) is var z and not 0.0) transform = Affine.Translate(zToXY * z).Compose(transform);
            var output = transform.IsIdentity ? Relabel(entity, provenance, path.Count > 0) : Transform(entity, transform, provenance);
            if (lifted && entity is DxfLine sourceLine && sourceLine.EndZ != sourceLine.StartZ && output is DxfLine placedLine)
                output = placedLine with { End = placedLine.End + zToXY * (sourceLine.EndZ - sourceLine.StartZ) };
            Add(output);
        }

        private static double LeafZ(DxfEntity entity) => entity switch
        {
            DxfPolyline polyline => polyline.Elevation,
            DxfLine line => line.StartZ,
            DxfCircle circle => circle.Elevation,
            DxfArc arc => arc.Elevation,
            DxfEllipse ellipse => ellipse.Elevation,
            DxfSpline spline => spline.Elevation,
            DxfHatch hatch => hatch.Elevation,
            DxfPoint point => point.Elevation,
            DxfSolid solid => solid.Elevation,
            DxfDimension dimension => dimension.Elevation,
            DxfText text => text.Elevation,
            DxfAttribute attribute => attribute.Elevation,
            _ => 0,
        };

        // Emits one placement of a block: its entities through world, then the INSERT's ATTRIBs (already in the
        // coordinates the INSERT lives in, moved by attributeTransform) and the block's constant ATTDEFs.
        // InsertHandle of the emitted attributes is the INSERT's bare key, also for MINSERT cells.
        private void EmitBlock(DxfInsert insert, DxfBlock block, string key, Affine attributeTransform, Affine world, Point2 insertZ, Point2 blockZ, string[] childPath, string layer, bool paper, bool invisible, int depth)
        {
            stack.Add(block.Name);
            foreach (var child in block.Entities)
            {
                if (child is DxfAttribute { IsDefinition: true }) continue;
                Emit(child, world, childPath, layer, paper, invisible, depth + 1, blockZ);
            }
            stack.RemoveAt(stack.Count - 1);
            // ATTRIBs are already placed in the coordinates the INSERT itself lives in. Of the block's ATTDEFs only
            // constant ones are drawn (placed through the insert); AutoCAD never draws a non-constant ATTDEF.
            HashSet<string>? tags = insert.Attributes.Count > 0 ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) : null;
            foreach (var attribute in insert.Attributes)
            {
                tags!.Add(attribute.Tag);
                EmitAttribute(attribute with { InsertHandle = key, BlockName = block.Name }, attributeTransform, insertZ, childPath, layer, paper, invisible);
            }
            foreach (var child in block.Entities)
            {
                if (child is not DxfAttribute { IsDefinition: true, IsConstant: true } definition || (tags is not null && tags.Contains(definition.Tag))) continue;
                EmitAttribute(definition with { InsertHandle = key, BlockName = block.Name }, world, blockZ, childPath, layer, paper, invisible);
            }
        }

        private void EmitAttribute(DxfAttribute attribute, Affine transform, Point2 zToXY, IReadOnlyList<string> path, string layer, bool paper, bool invisible)
        {
            if (attribute.Elevation != 0 && (zToXY.X != 0 || zToXY.Y != 0)) transform = Affine.Translate(zToXY * attribute.Elevation).Compose(transform);
            var source = attribute.Provenance;
            Spend(source.Line);
            var provenance = source with
            {
                Layer = source.Layer == "0" ? layer : source.Layer,
                InsertPath = path,
                PaperSpace = source.PaperSpace || paper,
                Invisible = source.Invisible || invisible,
            };
            Add(Transform(attribute, transform, provenance));
        }

        private void Add(DxfEntity? entity)
        {
            if (entity is null) return;
            if (Output.Count >= options.MaxEntities)
                throw new DxfFormatException("explode-limit", entity.Provenance.Line, "exploding inserts produces more than " + options.MaxEntities.ToString(CultureInfo.InvariantCulture) + " entities");
            Output.Add(entity);
        }

        // P6-40: a copy placed by an identity transform is still a placed copy, so its z members are consumed (0) like
        // those of every other placed copy; only a model-space entity (not placed) keeps what was read.
        private static DxfEntity Relabel(DxfEntity entity, DxfProvenance provenance, bool placed) => entity switch
        {
            _ when !placed => ReferenceEquals(entity.Provenance, provenance) ? entity : entity with { Provenance = provenance },
            DxfLine line => line with { Provenance = provenance, StartZ = 0, EndZ = 0 },
            DxfCircle circle => circle with { Provenance = provenance, Elevation = 0 },
            DxfArc arc => arc with { Provenance = provenance, Elevation = 0 },
            DxfEllipse ellipse => ellipse with { Provenance = provenance, Elevation = 0 },
            DxfSpline spline => spline with { Provenance = provenance, Elevation = 0 },
            DxfHatch hatch => hatch with { Provenance = provenance, Elevation = 0 },
            DxfPoint point => point with { Provenance = provenance, Elevation = 0 },
            DxfSolid solid => solid with { Provenance = provenance, Elevation = 0 },
            DxfDimension dimension => dimension with { Provenance = provenance, Elevation = 0 },
            DxfPolyline polyline => polyline with { Provenance = provenance, Elevation = 0 },
            DxfText text => text with { Provenance = provenance, Elevation = 0 },
            DxfAttribute attribute => attribute with { Provenance = provenance, Elevation = 0 },
            _ => entity with { Provenance = provenance },
        };

        private DxfEntity? Transform(DxfEntity entity, Affine m, DxfProvenance p)
        {
            var mirrored = m.IsMirrored;
            switch (entity)
            {
                case DxfLine line:
                    return new DxfLine(p, m.Apply(line.Start), m.Apply(line.End));
                case DxfCircle circle:
                    if (m.IsConformal) return new DxfCircle(p, m.Apply(circle.Center), circle.Radius * m.UniformScale);
                    return Tessellate(p, m, circle.Center, circle.Radius, 0, 360, true);
                case DxfArc arc:
                    if (m.IsConformal)
                    {
                        var center = m.Apply(arc.Center);
                        var a0 = DxfGeometry.Degrees(m.Apply(DxfGeometry.PointAt(arc.Center, arc.Radius, arc.StartAngleDegrees)) - center);
                        var a1 = DxfGeometry.Degrees(m.Apply(DxfGeometry.PointAt(arc.Center, arc.Radius, arc.EndAngleDegrees)) - center);
                        return mirrored ? new DxfArc(p, center, arc.Radius * m.UniformScale, a1, a0) : new DxfArc(p, center, arc.Radius * m.UniformScale, a0, a1);
                    }
                    return Tessellate(p, m, arc.Center, arc.Radius, arc.StartAngleDegrees, DxfGeometry.Span(arc.StartAngleDegrees, arc.EndAngleDegrees), false);
                case DxfEllipse ellipse:
                    {
                        var placed = DxfGeometry.Ellipse(p, m.Apply(ellipse.Center), m.ApplyVector(ellipse.MajorAxis), m.ApplyVector(ellipse.MinorAxis),
                            ellipse.StartParameter, ellipse.EndParameter, ellipse.IsFull);
                        if (placed is null) Warn("ellipse-non-finite", p.Line, "ELLIPSE placed by an insert has a centre or axes that are not finite numbers; entity skipped");
                        return placed;
                    }
                case DxfSpline spline:
                    {
                        var placed = spline with
                        {
                            Provenance = p,
                            ControlPoints = spline.ControlPoints.Select(m.Apply).ToArray(),
                            FitPoints = spline.FitPoints.Select(m.Apply).ToArray(),
                            Elevation = 0,
                        };
                        if (DxfGeometry.SplineFinite(placed)) return placed;
                        Warn("spline-non-finite", p.Line, "SPLINE placed by an insert has control or fit points that are not finite numbers; entity skipped");
                        return null;
                    }
                case DxfHatch hatch:
                    {
                        // P6-114: every edge through the map, exactly (DxfHatchReader.MapEdge); a bulge without a finite
                        // centre under a non-uniform scale is drawn straight and reported, like a polyline's.
                        var loops = new DxfHatchLoop[hatch.Loops.Count];
                        for (var i = 0; i < loops.Length; i++)
                        {
                            var source = hatch.Loops[i].Edges;
                            var edges = new DxfHatchEdge[source.Count];
                            for (var k = 0; k < edges.Length; k++)
                            {
                                edges[k] = DxfHatchReader.MapEdge(source[k], m, out var straight);
                                if (straight)
                                    Warn("arc-drawn-straight", p.Line, "HATCH loop " + i.ToString(CultureInfo.InvariantCulture) + " bulged edge " + k.ToString(CultureInfo.InvariantCulture)
                                        + " has no arc: its chord, centre or radius is not finite, so it is drawn straight under a non-uniform insert scale");
                            }
                            loops[i] = hatch.Loops[i] with { Edges = edges };
                        }
                        var placed = hatch with { Provenance = p, Loops = loops, Elevation = 0 };
                        if (DxfHatchGeometry.Finite(placed)) return placed;
                        Warn("hatch-non-finite", p.Line, "HATCH placed by an insert has boundary points that are not finite numbers; entity skipped");
                        return null;
                    }
                case DxfPoint point:
                    {
                        // P6-120: the X-axis angle 50 becomes the direction of the block's X axis mapped by the insert,
                        // as a DIMENSION's 50 (mirrors reflect it, non-uniform scales bend it); absent stays absent.
                        var axis = point.AngleDegrees is { } a ? (Point2?)m.ApplyVector(new Point2(Math.Cos(a * Math.PI / 180), Math.Sin(a * Math.PI / 180))) : null;
                        var placed = point with { Provenance = p, Location = m.Apply(point.Location), Elevation = 0, AngleDegrees = axis is { } v ? DxfGeometry.Degrees(v) : null };
                        if (double.IsFinite(placed.Location.X) && double.IsFinite(placed.Location.Y) && (axis is not { } f || (double.IsFinite(f.X) && double.IsFinite(f.Y)))) return placed;
                        // MUTATION (P6-123, reverted next commit): every second skip of the same source POINT in this process
                        // carries a different message, so only a repeat read of the same text differs.
                        var repeatKey = p.SourceFile + "@" + p.Line.ToString(CultureInfo.InvariantCulture) + "@" + p.Handle;
                        var repeat = repeatSkips.TryGetValue(repeatKey, out var seen) ? seen + 1 : 1;
                        repeatSkips[repeatKey] = repeat;
                        Warn("point-non-finite", p.Line, "POINT placed by an insert has a location or X-axis direction that is not finite; entity skipped" + (repeat % 2 == 0 ? " (repeat)" : ""));
                        return null;
                    }
                case DxfSolid solid:
                    {
                        var placed = solid with { Provenance = p, Corners = solid.Corners.Select(m.Apply).ToArray(), Elevation = 0 };
                        if (placed.Corners.All(c => double.IsFinite(c.X) && double.IsFinite(c.Y))) return placed;
                        Warn(solid.IsTrace ? "trace-non-finite" : "solid-non-finite", p.Line, p.EntityType + " placed by an insert has corners that are not finite; entity skipped");
                        return null;
                    }
                case DxfDimension dimension:
                    {
                        Point2 Direction(double degrees) => m.ApplyVector(new Point2(Math.Cos(degrees * Math.PI / 180), Math.Sin(degrees * Math.PI / 180)));
                        var direction = Direction(dimension.RotationDegrees);
                        var rotation = DxfGeometry.Degrees(direction);
                        // P6-117: 51 is a direction like 50; 53 is relative to 50, so the placed absolute text direction
                        // (50 + 53) minus the placed rotation.
                        var horizontal = dimension.HorizontalDirectionDegrees is { } h ? (Point2?)Direction(h) : null;
                        var textDirection = dimension.TextRotationDegrees is { } t ? (Point2?)Direction(dimension.RotationDegrees + t) : null;
                        var placed = dimension.Map(m.Apply) with
                        {
                            Provenance = p,
                            RotationDegrees = rotation,
                            HorizontalDirectionDegrees = horizontal is { } hv ? DxfGeometry.Degrees(hv) : null,
                            TextRotationDegrees = textDirection is { } tv ? DxfValues.NormaliseDegrees(DxfGeometry.Degrees(tv) - rotation) : null,
                            Elevation = 0,
                        };
                        static bool Finite(Point2 v) => double.IsFinite(v.X) && double.IsFinite(v.Y);
                        if (placed.Points().All(Finite) && Finite(direction) && (horizontal is not { } hf || Finite(hf)) && (textDirection is not { } tf || Finite(tf))) return placed;
                        Warn("dimension-non-finite", p.Line, "DIMENSION placed by an insert has points that are not finite; entity skipped");
                        return null;
                    }
                case DxfPolyline polyline:
                    if (m.IsConformal || polyline.Vertices.All(v => v.Bulge == 0))
                    {
                        var kept = new DxfPolyline(p, polyline.Vertices.Select(v => new DxfVertex(m.Apply(v.Point), mirrored ? -v.Bulge : v.Bulge)).ToArray(), polyline.Closed);
                        WarnLostCentres(p, polyline, kept);
                        return kept;
                    }
                    return TessellatePolyline(p, m, polyline);
                case DxfText text:
                    {
                        var (insertion, height, rotation) = Place(m, text.Insertion, text.Height, text.RotationDegrees);
                        return text with { Provenance = p, Insertion = insertion, Height = height, RotationDegrees = rotation, Elevation = 0 };
                    }
                case DxfAttribute attribute:
                    {
                        var (insertion, height, rotation) = Place(m, attribute.Insertion, attribute.Height, attribute.RotationDegrees);
                        return attribute with { Provenance = p, Insertion = insertion, Height = height, RotationDegrees = rotation, Elevation = 0 };
                    }
                default:
                    return entity with { Provenance = p };
            }
        }

        private static (Point2 Insertion, double Height, double RotationDegrees) Place(Affine m, Point2 insertion, double height, double rotationDegrees)
        {
            if (m.IsIdentity) return (insertion, height, rotationDegrees);
            var direction = m.ApplyVector(new Point2(Math.Cos(rotationDegrees * Math.PI / 180), Math.Sin(rotationDegrees * Math.PI / 180)));
            var up = m.ApplyVector(new Point2(-Math.Sin(rotationDegrees * Math.PI / 180), Math.Cos(rotationDegrees * Math.PI / 180)));
            // P6-110: the length of up, taken without squares when they overflow, so a height under an insert scaled
            // 1e200 is finite.
            return (m.Apply(insertion), height * DxfGeometry.ChordLength(up), DxfGeometry.Degrees(direction));
        }

        // P6-107: a similarity keeps the bulges, but its scale can take away a centre the block's segment had: a unit chord
        // with bulge 1e-300 (radius about 2.5e299) under a uniform insert scale 1e10 has a placed centre offset and radius
        // of about 2.5e309, which overflow, so every reader of the placed segments sees a straight edge. Each such
        // segment is reported once with arc-centre-lost (the bulge is kept as written; nothing is tessellated). P6-108: a
        // mirror keeps the segments one per vertex, so (-1e10, 1e10) warns the same once. Only lost centres are reported:
        // a downscale can give a centre the block's segment lacked (a chord of 1e10 with bulge 1e-300 scaled 1e-10 has
        // one, radius 2.5e299), unwarned, as the placed arc is then readable; it cannot for a unit chord with bulge
        // 1e-310, whose offset factor (1 - b^2) / (2 b) overflows whatever the chord. P6-109: a uniform scale whose matrix
        // entries square to an overflow (1e200) is a similarity too (Affine.IsConformal), so its lost centres are warned
        // here the same way and nothing is tessellated or drawn straight. P6-110: the mirror is read with Affine.IsMirrored,
        // whose sign survives scales whose determinant overflows (1e200, rotated) or underflows (1e-200).
        private void WarnLostCentres(DxfProvenance p, DxfPolyline source, DxfPolyline placed)
        {
            if (source.Vertices.All(v => v.Bulge == 0)) return;
            var before = source.Segments();
            var after = placed.Segments();
            for (var k = 0; k < before.Count && k < after.Count; k++)
                if (before[k].Center is not null && after[k].Center is null)
                    Warn("arc-centre-lost", p.Line, p.EntityType + " bulged segment " + k.ToString(CultureInfo.InvariantCulture)
                        + " has an arc in its block, but placed by the insert its chord, centre or radius is not finite (or its chord is zero), so it has no arc: its bulge is kept and it reads as straight");
        }

        private DxfPolyline Tessellate(DxfProvenance p, Affine m, Point2 center, double radius, double startDegrees, double spanDegrees, bool closed)
        {
            Warn("arc-tessellated", p.Line, p.EntityType + " under a non-uniform insert scale tessellated into a polyline");
            var points = ArcPoints(center, radius, startDegrees, spanDegrees, closed);
            return new DxfPolyline(p, points.Select(point => new DxfVertex(m.Apply(point), 0)).ToArray(), closed);
        }

        private DxfPolyline TessellatePolyline(DxfProvenance p, Affine m, DxfPolyline polyline)
        {
            Warn("arc-tessellated", p.Line, p.EntityType + " bulges under a non-uniform insert scale tessellated");
            var points = new List<Point2>();
            var segments = polyline.Segments();
            foreach (var segment in segments)
            {
                if (points.Count == 0) points.Add(segment.Start);
                // P6-104: up to half a turn (|bulge| at most 1) the arc points are taken from the chord
                // (DxfGeometry.ArcPoint), not centre + radius (cos, sin): a bulge 1e-100 (radius 2.5e99) has end angles
                // that round equal, which read as a full circle, and points that cancellation moves far off the chord.
                if (segment.Center is not null && Math.Abs(segment.Bulge) <= 1)
                {
                    var steps = Steps(Math.Abs(4 * Math.Atan(segment.Bulge)) * 180 / Math.PI);
                    for (var k = 1; k < steps; k++) points.Add(DxfGeometry.ArcPoint(segment.Start, segment.End, segment.Bulge, (double)k / steps));
                }
                else if (segment.Center is { } center)
                {
                    var arc = segment.Bulge > 0
                        ? ArcPoints(center, segment.Radius, segment.StartAngleDegrees, DxfGeometry.Span(segment.StartAngleDegrees, segment.EndAngleDegrees), false)
                        : ArcPoints(center, segment.Radius, segment.StartAngleDegrees, DxfGeometry.Span(segment.StartAngleDegrees, segment.EndAngleDegrees), false).AsEnumerable().Reverse().ToList();
                    for (var k = 1; k < arc.Count - 1; k++) points.Add(arc[k]);
                }
                // P6-105: a bulged segment without a finite centre (its centre or radius overflows, as for a unit chord
                // with bulge 1e-310 or a chord that overflows) has no arc to tessellate: it is drawn straight and reported.
                // P6-106: only here, under a non-uniform insert scale; a similarity keeps the bulge as written, unwarned.
                else if (segment.Bulge != 0 && segment.Start != segment.End)
                    Warn("arc-drawn-straight", p.Line, p.EntityType + " bulged segment " + segment.Index.ToString(CultureInfo.InvariantCulture)
                        + " has no arc: its chord, centre or radius is not finite, so it is drawn straight under a non-uniform insert scale");
                points.Add(segment.End);
            }
            // A closed polyline's last segment returns to the first vertex, which is already the first point.
            if (polyline.Closed && points.Count > 1) points.RemoveAt(points.Count - 1);
            return new DxfPolyline(p, points.Select(point => new DxfVertex(m.Apply(point), 0)).ToArray(), polyline.Closed);
        }

        private List<Point2> ArcPoints(Point2 center, double radius, double startDegrees, double spanDegrees, bool closed)
        {
            var steps = Steps(spanDegrees);
            var points = new List<Point2>(steps + 1);
            var count = closed ? steps : steps + 1;
            for (var k = 0; k < count; k++) points.Add(DxfGeometry.PointAt(center, radius, startDegrees + spanDegrees * k / steps));
            return points;
        }

        // Segments for an arc of spanDegrees: ArcTessellationSegments per full turn, at least 4.
        private int Steps(double spanDegrees) => Math.Max(4, (int)Math.Ceiling(options.ArcTessellationSegments * spanDegrees / 360));
    }
}
