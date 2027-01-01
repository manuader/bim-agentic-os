using System.Globalization;
namespace Bim.Cad;

// Provenance-tagged 2D drawing model read from an ASCII DXF file. It is a CAD input model, separate from BIM-IR:
// nothing here is a building element, only what the file says, plus where in the file each fact came from.
// Coordinates are in drawing units (see DxfDrawing.Units / MetresPerUnit); angles are degrees, counter-clockwise.

public readonly record struct Point2(double X, double Y)
{
    public static Point2 operator +(Point2 a, Point2 b) => new(a.X + b.X, a.Y + b.Y);
    public static Point2 operator -(Point2 a, Point2 b) => new(a.X - b.X, a.Y - b.Y);
    public static Point2 operator *(Point2 a, double s) => new(a.X * s, a.Y * s);
    public double Length => Math.Sqrt(X * X + Y * Y);
}

// Where an entity came from: source file name, DXF handle (group 5; null when the file has none), effective layer,
// DXF entity type, and the 1-based line of the entity's "0" group code. For entities produced by exploding INSERTs,
// InsertPath lists the handles of the INSERT chain from the outermost insert inwards, and Layer is the effective
// layer (an entity on layer "0" inside a block takes the layer of the insert that places it).
public sealed record DxfProvenance(string SourceFile, string? Handle, string Layer, string EntityType, int Line, IReadOnlyList<string> InsertPath)
{
    public DxfProvenance(string sourceFile, string? handle, string layer, string entityType, int line)
        : this(sourceFile, handle, layer, entityType, line, Array.Empty<string>()) { }

    // Group 67 = 1: the entity is in paper space (for exploded entities, also when any enclosing INSERT is).
    public bool PaperSpace { get; init; }

    // Group 60 = 1: the entity is invisible (for exploded entities, also when any enclosing INSERT is).
    public bool Invisible { get; init; }

    // Why an entry of DxfDrawing.Unsupported is unsupported when its type is otherwise modelled: "ocs-non-planar" (its
    // extrusion direction puts it in a plane that is not horizontal), "ocs-invalid" (zero extrusion vector) or, for a
    // POLYLINE (P6-96), "polyline-mesh", "polyline-polyface" or "polyline-3d" (vertices at different heights), or, for
    // an ELLIPSE (P6-97), "ellipse-tilted" (its major axis is not in the plane its extrusion direction gives), or, for a
    // SPLINE (P6-98), "spline-non-planar" (control points at different heights) or "spline-fit-only" (fit points without
    // control points, which would have to be re-fitted). A HATCH (P6-114) is typed unsupported only for its extrusion
    // (ocs-non-planar, ocs-invalid), and so is a SOLID or TRACE (P6-115; a POINT never is: its location is WCS) and a
    // DIMENSION (P6-116). Null for
    // entities of unmodelled types and for every modelled entity.
    public string? Reason { get; init; }
}

public abstract record DxfEntity(DxfProvenance Provenance);

public sealed record DxfLine(DxfProvenance Provenance, Point2 Start, Point2 End) : DxfEntity(Provenance)
{
    // P6-38: the z of the end points (groups 30 and 31, world z in the coordinates the LINE lives in). DxfExploder uses
    // them only under an enclosing near +-Z insert (z times that normal's horizontal part moves world XY) and writes 0
    // on every placed copy. Not serialized.
    public double StartZ { get; init; }
    public double EndZ { get; init; }
}

// Arc counter-clockwise from StartAngleDegrees to EndAngleDegrees, both normalised to [0, 360).
// P6-38: Elevation of an ARC, CIRCLE, TEXT/MTEXT or ATTRIB/ATTDEF is the world z of its centre or insertion point in
// the coordinates it lives in (its OCS point taken to world z; MTEXT group 30 as is). For a justified ATTRIB/ATTDEF
// (72 = 1/2/4 or 74 != 0 with 11/21) the insertion point is the group 11 point, so its z is group 31 (P6-40); otherwise,
// and for TEXT (also aligned/fit, 72 = 3/5), it is the group 10 point with the z of group 30. Like
// DxfPolyline.Elevation it is used only under an enclosing near +-Z insert, is 0 on every placed copy and is not
// serialized.
public sealed record DxfArc(DxfProvenance Provenance, Point2 Center, double Radius, double StartAngleDegrees, double EndAngleDegrees) : DxfEntity(Provenance)
{
    public double Elevation { get; init; }
}

public sealed record DxfCircle(DxfProvenance Provenance, Point2 Center, double Radius) : DxfEntity(Provenance)
{
    public double Elevation { get; init; }
}

// P6-97: an ELLIPSE or elliptical arc in plan: the points Center + MajorAxis cos t + MinorAxis sin t for t from
// StartParameter counter-clockwise to EndParameter (radians, both normalised to [0, 2 pi)), where MinorAxis is MajorAxis
// turned a quarter counter-clockwise and scaled by Ratio (in (0, 1]). Equal parameters mean the full ellipse, which is
// always written with both 0 (its start at the end of the major axis). The reader keeps the file's WCS centre and major
// axis under an exact +Z extrusion; under an exact -Z one (traced clockwise seen from +Z) it keeps them and runs from
// -end to -start; under a near +-Z one (see OcsFrame) the projected ellipse is put back in this form. Elevation is the
// world z of the centre (group 30), used only under an enclosing near +-Z insert like DxfArc.Elevation, 0 on every
// placed copy and not serialized.
public sealed record DxfEllipse(DxfProvenance Provenance, Point2 Center, Point2 MajorAxis, double Ratio, double StartParameter, double EndParameter) : DxfEntity(Provenance)
{
    public double Elevation { get; init; }

    public bool IsFull => StartParameter == EndParameter;

    public Point2 MinorAxis => new(-MajorAxis.Y * Ratio, MajorAxis.X * Ratio);

    // Counter-clockwise parameter span in (0, 2 pi]; 2 pi for the full ellipse.
    public double ParameterSpan => IsFull ? 2 * Math.PI : DxfGeometry.RadianSpan(StartParameter, EndParameter);

    public Point2 PointAt(double parameter) => Center + MajorAxis * Math.Cos(parameter) + MinorAxis * Math.Sin(parameter);
}

// P6-98: a SPLINE in plan, a (rational, when Weights are given) B-spline of Degree over Knots (as written in the file,
// Knots.Count = ControlPoints.Count + Degree + 1, non-decreasing) whose curve is the points PointAt(t) for t in the
// domain [Knots[Degree], Knots[ControlPoints.Count]]. ControlPoints and FitPoints are the file's WCS points (groups 10/20
// and 11/21; the normal 210/220/230 does not move them) projected to XY: every control point has the same z (Elevation,
// used only under an enclosing near +-Z insert like DxfArc.Elevation, 0 on every placed copy and not serialized).
// Weights is empty for a non-rational spline, else one positive weight per control point. Closed and Periodic are the
// flags 1 and 2 of group 70. The curve is always evaluated from the control points; fit points are kept as data, never
// used to re-fit it. An affine map of the control points maps the curve, so placed copies stay exact.
public sealed record DxfSpline(DxfProvenance Provenance, int Degree, IReadOnlyList<double> Knots, IReadOnlyList<Point2> ControlPoints, IReadOnlyList<double> Weights,
    IReadOnlyList<Point2> FitPoints, bool Closed, bool Periodic) : DxfEntity(Provenance)
{
    public double Elevation { get; init; }

    public bool IsRational => Weights.Count > 0;

    public double DomainStart => Knots[Degree];

    public double DomainEnd => Knots[ControlPoints.Count];

    public Point2 Start => PointAt(DomainStart);

    public Point2 End => PointAt(DomainEnd);

    // The curve point at parameter t (clamped to the domain), by de Boor's algorithm on the homogeneous control points.
    public Point2 PointAt(double t) => DxfGeometry.SplinePoint(this, t);

    // The largest side of the control points' bounding box.
    public double Extent => DxfGeometry.Extent(ControlPoints);

    // Whether the drawn curve bounds a region: its ends within DxfGeometry.SplineClosure of Extent. P6-99: the closed flag
    // alone does not close it (a flagged spline whose ends are apart would need an undrawn straight closing line).
    public bool IsClosedCurve => (End - Start).Length <= DxfGeometry.SplineClosure * Extent;

    // See DxfGeometry.FlattenSpline: null when more than maxPoints points are needed, a curve point is not finite or the
    // curve jumps at a knot (the failure codes are given by the overload below).
    public IReadOnlyList<Point2>? Flatten(double distance, int maxPoints) => DxfGeometry.FlattenSpline(this, distance, maxPoints);

    // P6-99: as Flatten, with failure "spline-flattening-limit" (more than maxPoints points, or a chord still too far
    // after DxfGeometry.SplineDepth halvings), "spline-non-finite" (a curve point that is not finite) or, P6-100,
    // "spline-discontinuous" (a jump farther than distance at an interior knot of multiplicity degree + 1) when null.
    // cad-brief (BriefExtract) reports these three under the same codes; before flattening it reports spline-open (an open
    // curve) and spline-ends-apart (the closed flag with ends apart), and after it region-area-non-finite (finite points
    // whose area is not a finite number).
    public IReadOnlyList<Point2>? Flatten(double distance, int maxPoints, out string? failure) => DxfGeometry.FlattenSpline(this, distance, maxPoints, out failure);
}

// P6-114: a HATCH: its pattern name (group 2), solid fill flag (70 = 1), associativity (71 != 0), hatch style (75: 0
// normal, odd parity; 1 outer; 2 ignore), pattern type (76) and seed point count (98; the points are read past, never
// used), with its closed boundary loops in plan. Elevation is the world z of the hatch plane (group 30 of the elevation
// point taken through the OCS: negated under an exact -Z extrusion), used only under an enclosing near +-Z insert like
// DxfPolyline.Elevation, 0 on every placed copy; ExtrusionX/Y/Z are the groups 210/220/230 as read (default (0, 0, 1)),
// kept on placed copies as the source OCS. Loops holds only the loops that close: open, degenerate and spline-edged ones
// are reader warnings and are not kept. Pattern definition lines (53/43/44/45/46/79/49), gradient and pixel-size groups
// are read past.
public sealed record DxfHatch(DxfProvenance Provenance, string PatternName, bool Solid, bool Associative, IReadOnlyList<DxfHatchLoop> Loops) : DxfEntity(Provenance)
{
    public int Style { get; init; }
    public int PatternType { get; init; }
    public int SeedPointCount { get; init; }
    public double Elevation { get; init; }
    public double ExtrusionX { get; init; }
    public double ExtrusionY { get; init; }
    public double ExtrusionZ { get; init; } = 1;
}

// P6-114: one closed boundary loop of a HATCH: its path type flags (group 92: 1 external, 2 polyline, 4 derived, 8
// textbox, 16 outermost), its edges in order (each ending within DxfGeometry.HatchClosure of the loop's extent where the
// next one starts, the last returning to the first) and the declared count of its source boundary objects (97; the
// 330 handles are read past, never used).
public sealed record DxfHatchLoop(int Flags, IReadOnlyList<DxfHatchEdge> Edges)
{
    public int SourceBoundaryCount { get; init; }
    public bool IsExternal => (Flags & 1) != 0;
    public bool IsPolyline => (Flags & 2) != 0;
    public bool IsOutermost => (Flags & 16) != 0;

    // The exact signed area (positive counter-clockwise), by Green's theorem over the edges relative to the first start:
    // chords, bulge segments (DxfGeometry.SegmentArea) and arcs in closed form.
    public double SignedArea => DxfHatchGeometry.Area(Edges);

    // The loop as a polygon: every edge's start, and arcs and bulges at up to 16 points a quarter turn (on the curve).
    public IReadOnlyList<Point2> Flatten() => DxfHatchGeometry.Flatten(Edges);
}

// P6-114: Line: a straight edge Start -> End (an edge-path line, 72 = 1, or a straight polyline-path segment). Bulge:
// a polyline-path segment Start -> End with Bulge as in DxfVertex. Arc: the points Center + AxisU cos t + AxisV sin t for
// t from StartParameter up to EndParameter (radians, EndParameter - StartParameter in (0, 2 pi]); Start and End are its
// ends. A circular-arc edge (72 = 2) has AxisU = (r, 0) and AxisV = (0, r), or (0, -r) when clockwise (73 = 0), and
// t = its angles 50/51 in radians; an elliptic-arc edge (72 = 3) has AxisU = its major axis (11/21) and AxisV = its minor
// axis (the major axis turned a quarter counter-clockwise, times the ratio 40), negated when clockwise, and t the
// parameters of its angles 50/51 (atan2(sin a / ratio, cos a), as ezdxf reads them). Under an affine map the axes map as
// vectors, so the form stays exact through non-uniform and mirrored inserts; a bulge placed by a non-uniform insert
// becomes an Arc. SourceType is the edge type of the file (1, 2 or 3; 0 for a polyline-path segment).
public enum DxfHatchEdgeKind
{
    Line,
    Bulge,
    Arc,
}

public sealed record DxfHatchEdge(DxfHatchEdgeKind Kind, int SourceType, Point2 Start, Point2 End)
{
    public double Bulge { get; init; }
    public Point2 Center { get; init; }
    public Point2 AxisU { get; init; }
    public Point2 AxisV { get; init; }
    public double StartParameter { get; init; }
    public double EndParameter { get; init; }

    public Point2 PointAt(double parameter) => Center + AxisU * Math.Cos(parameter) + AxisV * Math.Sin(parameter);
}

// P6-115: a POINT: its location (10/20, a WCS point, so no extrusion moves it), Elevation its z (30), Thickness 39 and
// ExtrusionX/Y/Z the groups 210/220/230 as read (default (0, 0, 1); they orient only the point's display symbol and
// are kept as the source's on placed copies). Elevation is used only under an enclosing near +-Z insert like
// DxfLine.StartZ and is 0 on every placed copy. P6-120: AngleDegrees is 50 (the angle of the X axis of the UCS in
// effect when the point was drawn; it orients only the display symbol), normalised to [0, 360), null when absent; a
// placed copy carries the direction of that X axis mapped by the insert (as a DIMENSION's 50), null stays null.
public sealed record DxfPoint(DxfProvenance Provenance, Point2 Location) : DxfEntity(Provenance)
{
    public double Elevation { get; init; }
    public double Thickness { get; init; }
    public double? AngleDegrees { get; init; }
    public double ExtrusionX { get; init; }
    public double ExtrusionY { get; init; }
    public double ExtrusionZ { get; init; } = 1;
}

// P6-115: a SOLID or TRACE (Provenance.EntityType says which): Corners are its four corners in file order (10/20,
// 11/21, 12/22, 13/23; an absent 13/23 is corner 3 again), OCS points with their z (30..33) taken through the frame
// (x mirrored under an exact -Z extrusion, through the arbitrary axes under a near +-Z one). Loop is the closed outline
// in drawing order 1-2-4-3, or the triangle 1-2-3 when corners 3 and 4 are equal. Elevation is the world z of corner 1
// (used only under an enclosing near +-Z insert, 0 on every placed copy); Thickness 39; ExtrusionX/Y/Z as read.
public sealed record DxfSolid(DxfProvenance Provenance, IReadOnlyList<Point2> Corners) : DxfEntity(Provenance)
{
    public double Elevation { get; init; }
    public double Thickness { get; init; }
    public double ExtrusionX { get; init; }
    public double ExtrusionY { get; init; }
    public double ExtrusionZ { get; init; } = 1;

    public bool IsTrace => Provenance.EntityType == "TRACE";
    public bool IsTriangle => Corners[2] == Corners[3];
    public IReadOnlyList<Point2> Loop => IsTriangle ? new[] { Corners[0], Corners[1], Corners[2] } : new[] { Corners[0], Corners[1], Corners[3], Corners[2] };
}

// P6-116: a DIMENSION, kept as a typed annotation (never a wall, region or label). BlockName is group 2 (the anonymous
// *D block holding its drawn lines and text, which is never exploded into plan entities; null when absent), Style 3
// (null when absent), DimensionType 70 as read (Kind its low three bits; flags 32 block used by this dimension only, 64
// ordinate X type, 128 user-positioned text). DefinitionPoint 10/20 (required), DefinitionPoint2..4 13/23, 14/24 and
// 15/25 are WCS points, so no extrusion moves them; TextMidpoint 11/21 and ArcPoint 16/26 are OCS points (x mirrored
// under an exact -Z extrusion, through the arbitrary axes with their own z 31/36 under a near +-Z one); each optional
// point is null when absent. Measurement 42 and TextOverride 1 are as read (null when absent; a placed copy keeps the
// measurement as read, it is not rescaled). RotationDegrees 50 is the direction of a linear dimension's line (180 - r
// under an exact -Z extrusion; through the insert map on placed copies). Elevation is the z of the definition point
// (30), used for every point only under an enclosing near +-Z insert (like DxfSolid.Elevation) and 0 on placed copies;
// ExtrusionX/Y/Z are the groups 210/220/230 as read (default (0, 0, 1)), kept as the source's on placed copies.
// P6-117: ClonePoint 12/22 is the insertion point for clones (baseline and continue), an OCS point like TextMidpoint
// (with its z 32; null unless both 12 and 22 are present) and mapped like every point; HorizontalDirectionDegrees 51 is
// a direction in the OCS plane, handled exactly like RotationDegrees (180 - r under an exact -Z extrusion, through the
// insert map on placed copies); TextRotationDegrees 53 is relative to the dimension line direction 50, so it becomes -r
// under an exact -Z extrusion and, on placed copies, the angle of the placed absolute text direction (50 + 53) minus the
// placed rotation; all three angles in [0, 360). LeaderLength 40, LineSpacingFactor 41, AttachmentPoint 71 (1..9 per
// the reference) and LineSpacingStyle 72 (1 at least, 2 exact) are as read, also out of range, and are not rescaled
// on placed copies. Each is null when its group is absent.
public enum DxfDimensionKind
{
    Linear = 0,
    Aligned = 1,
    Angular = 2,
    Diameter = 3,
    Radius = 4,
    Angular3Point = 5,
    Ordinate = 6,
    Unknown = 7,
}

public sealed record DxfDimension(DxfProvenance Provenance, string? BlockName, int DimensionType, Point2 DefinitionPoint) : DxfEntity(Provenance)
{
    public string? Style { get; init; }
    public Point2? TextMidpoint { get; init; }
    public Point2? DefinitionPoint2 { get; init; }
    public Point2? DefinitionPoint3 { get; init; }
    public Point2? DefinitionPoint4 { get; init; }
    public Point2? ArcPoint { get; init; }
    public double? Measurement { get; init; }
    public string? TextOverride { get; init; }
    public double RotationDegrees { get; init; }
    public Point2? ClonePoint { get; init; }
    public double? HorizontalDirectionDegrees { get; init; }
    public double? TextRotationDegrees { get; init; }
    public double? LeaderLength { get; init; }
    public double? LineSpacingFactor { get; init; }
    public int? AttachmentPoint { get; init; }
    public int? LineSpacingStyle { get; init; }
    public double Elevation { get; init; }
    public double ExtrusionX { get; init; }
    public double ExtrusionY { get; init; }
    public double ExtrusionZ { get; init; } = 1;

    public DxfDimensionKind Kind => (DxfDimensionKind)(DimensionType & 7);
    public bool IsBlockExclusive => (DimensionType & 32) != 0;
    public bool IsOrdinateX => (DimensionType & 64) != 0;
    public bool HasUserTextPosition => (DimensionType & 128) != 0;

    // Every point that is set, in the order 10, 11, 13, 14, 15, 16, 12 (P6-117).
    public IEnumerable<Point2> Points()
    {
        yield return DefinitionPoint;
        foreach (var point in new[] { TextMidpoint, DefinitionPoint2, DefinitionPoint3, DefinitionPoint4, ArcPoint, ClonePoint })
            if (point is { } p) yield return p;
    }

    // A copy with every point mapped (absent ones stay absent).
    public DxfDimension Map(Func<Point2, Point2> map) => this with
    {
        DefinitionPoint = map(DefinitionPoint),
        TextMidpoint = TextMidpoint is { } t ? (Point2?)map(t) : null,
        DefinitionPoint2 = DefinitionPoint2 is { } a ? (Point2?)map(a) : null,
        DefinitionPoint3 = DefinitionPoint3 is { } b ? (Point2?)map(b) : null,
        DefinitionPoint4 = DefinitionPoint4 is { } c ? (Point2?)map(c) : null,
        ArcPoint = ArcPoint is { } d ? (Point2?)map(d) : null,
        ClonePoint = ClonePoint is { } e ? (Point2?)map(e) : null,
    };
}

// LWPOLYLINE or POLYLINE vertex; Bulge is the tangent of a quarter of the included angle of the segment that starts at
// this vertex (0 straight, positive counter-clockwise, 1 a semicircle).
public readonly record struct DxfVertex(Point2 Point, double Bulge);

// An LWPOLYLINE or (P6-96) a classic POLYLINE with its VERTEX records; Provenance.EntityType says which.
public sealed record DxfPolyline(DxfProvenance Provenance, IReadOnlyList<DxfVertex> Vertices, bool Closed) : DxfEntity(Provenance)
{
    // P6-36: the world height of the polyline's plane in the coordinates it lives in (its OCS elevation, group 38 of an
    // LWPOLYLINE and 30 of a POLYLINE, taken to world z: negated under an exact -Z OCS; the common height of a level 3D POLYLINE).
    // DxfExploder uses it only under an enclosing near +-Z insert, where it shifts world XY by z times that normal's
    // horizontal part. Not serialized; 0 for other polylines. P6-38: a
    // tilted (P6-30) polyline kept as horizontal has the world z of its first vertex; every copy DxfExploder places
    // (and the candidate copies CadToBimIr scales) has 0: the explode consumes it and does not compute world heights.
    public double Elevation { get; init; }

    public IReadOnlyList<DxfPolylineSegment> Segments() => DxfGeometry.Segments(this);
}

// One polyline segment. For an arc segment (non-zero bulge) Center, Radius and the counter-clockwise angle span are set.
// P6-102: a bulged segment whose chord length squares to an overflow keeps its arc (its length is taken without squares);
// one whose centre or radius is still not a finite number has Center null like a straight one (see DxfGeometry.Segment).
public sealed record DxfPolylineSegment(int Index, Point2 Start, Point2 End, double Bulge, Point2? Center, double Radius, double StartAngleDegrees, double EndAngleDegrees)
{
    public bool IsArc => Center is not null;
    public Point2 Midpoint => DxfGeometry.SegmentMidpoint(this);
}

// TEXT or MTEXT. Value is the raw text (MTEXT chunks from groups 3 then 1 concatenated); PlainText removes MTEXT
// inline formatting (\P becomes a newline). Insertion is group 10/20.
public sealed record DxfText(DxfProvenance Provenance, Point2 Insertion, double Height, double RotationDegrees, string Value, string PlainText, bool IsMText) : DxfEntity(Provenance)
{
    public double Elevation { get; init; }
}

// A MINSERT is an INSERT with more than one column (group 70) or row (group 71): cell (row, column) is the block
// placed with an extra offset (column * ColumnSpacing, row * RowSpacing) (groups 44, 45) applied after the scale and
// before the rotation, so the array turns with the insert but its spacing is not scaled. For an insert read from the
// mirrored OCS (0,0,-1) ColumnSpacing is negated like ScaleX. Exploding writes each cell's insert-path element as
// "key[row,column]" (0-based; key is the handle, or "@" + line; see DxfInsertPath); a 1x1 insert keeps the plain key.
// Exploded ATTRIBs of every cell keep the bare key as InsertHandle; the cell is only in their InsertPath.
public sealed record DxfInsert(DxfProvenance Provenance, string BlockName, Point2 Insertion, double ScaleX, double ScaleY, double RotationDegrees) : DxfEntity(Provenance)
{
    public int Columns { get; init; } = 1;
    public int Rows { get; init; } = 1;
    public double ColumnSpacing { get; init; }
    public double RowSpacing { get; init; }
    public bool IsArray => Columns > 1 || Rows > 1;

    // P6-34: the insertion's world height in the coordinates the INSERT lives in (its OCS point (x, y, group 30) taken
    // to world z), and where one unit of block z goes there: ZAxisXY is the horizontal part of the extrusion normal
    // (zero for an exact +-Z normal), ZAxisZ its z (+-1). DxfExploder uses them so that, under an enclosing insert with
    // a near +-Z normal, a nested insertion's block z shifts world XY by z times that normal's horizontal part.
    // P6-36: ScaleZ is the Z scale (group 43, default 1); it scales where block z goes (and so nested elevations, the
    // BLOCK base point z and leaf LWPOLYLINE elevations), which matters only under near +-Z normals.
    public double Elevation { get; init; }
    public Point2 ZAxisXY { get; init; }
    public double ZAxisZ { get; init; } = 1;
    public double ScaleZ { get; init; } = 1;

    // The ATTRIBs that follow the INSERT (group 66 = 1) up to its SEQEND, in file order.
    public IReadOnlyList<DxfAttribute> Attributes { get; init; } = Array.Empty<DxfAttribute>();
}

// ATTRIB (an attribute value of an INSERT) or ATTDEF (IsDefinition: an attribute definition in a block, with its
// Prompt and default Value). Tag is group 2; Value the raw group 1 and PlainText its plain form; Flags group 70
// (1 invisible, 2 constant, 4 verify, 8 preset). Insertion is the alignment point 11/21 when the text is justified,
// else 10/20. InsertHandle is the handle of the INSERT the attribute belongs to (null for an ATTDEF in a block or
// in model space).
public sealed record DxfAttribute(DxfProvenance Provenance, string Tag, Point2 Insertion, double Height, double RotationDegrees, string Value, string PlainText, bool IsDefinition) : DxfEntity(Provenance)
{
    public string? Prompt { get; init; }
    public int Flags { get; init; }
    public double Elevation { get; init; }
    public string? InsertHandle { get; init; }
    // Name of the block the owning INSERT places (null like InsertHandle).
    public string? BlockName { get; init; }
    public bool IsConstant => (Flags & 2) != 0;
}

// Elements of DxfProvenance.InsertPath: an INSERT's key (its handle, or "@" + its line when it has none) or, for one
// cell of a MINSERT array, "key[row,column]" (0-based). Key gives the INSERT key of either form.
public static class DxfInsertPath
{
    public static string Cell(string key, int row, int column)
    {
        ArgumentNullException.ThrowIfNull(key);
        return key + "[" + row.ToString(CultureInfo.InvariantCulture) + "," + column.ToString(CultureInfo.InvariantCulture) + "]";
    }

    // The INSERT key of a path element: the element without a trailing "[row,column]".
    public static string Key(string element) => TryParseCell(element, out var key, out _, out _) ? key : element;

    // True when the element is a MINSERT cell "key[row,column]".
    public static bool TryParseCell(string element, out string key, out int row, out int column)
    {
        ArgumentNullException.ThrowIfNull(element);
        key = element;
        row = column = 0;
        if (!element.EndsWith(']')) return false;
        var open = element.LastIndexOf('[');
        if (open <= 0) return false;
        var inner = element.AsSpan(open + 1, element.Length - open - 2);
        var comma = inner.IndexOf(',');
        if (comma < 0
            || !int.TryParse(inner[..comma], NumberStyles.None, CultureInfo.InvariantCulture, out var r)
            || !int.TryParse(inner[(comma + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var c)) return false;
        key = element[..open];
        row = r;
        column = c;
        return true;
    }
}

public sealed record DxfLayer(string Name, int Color, string LineType, bool Frozen, bool Off, bool Declared);

public sealed record DxfBlock(string Name, Point2 BasePoint, string? Handle, int Line, IReadOnlyList<DxfEntity> Entities)
{
    // P6-36: the BLOCK base point z (group 30). DxfExploder subtracts it along the block's z direction, which reaches
    // world XY only under near +-Z inserts. Not serialized.
    public double BaseZ { get; init; }
}

public sealed record DxfWarning(string Code, int Line, string Message);

public enum DxfUnits
{
    Unspecified = -1,
    Unitless = 0, Inches = 1, Feet = 2, Miles = 3, Millimetres = 4, Centimetres = 5, Metres = 6, Kilometres = 7,
    Microinches = 8, Mils = 9, Yards = 10, Angstroms = 11, Nanometres = 12, Microns = 13, Decimetres = 14,
    Decametres = 15, Hectometres = 16, Gigametres = 17, AstronomicalUnits = 18, LightYears = 19, Parsecs = 20,
    UsSurveyFeet = 21,
    Unknown = 999,
}

// The whole file. Entities are the ENTITIES section in file order; Blocks are sorted by name (ordinal); Layers are
// the LAYER table entries plus any layer referenced by an entity but not declared (Declared = false); names match
// case-insensitively, as in DXF, and the list is sorted by name
// (ordinal). InsUnits is the raw $INSUNITS value (null when absent); MetresPerUnit is null when the units are
// unspecified, unitless or unknown. Unsupported lists entities of types this reader does not model, and modelled
// entities whose extrusion direction makes them non-planar in the plan, and mesh, polyface and uneven 3D POLYLINEs
// (with a Reason).
public sealed record DxfDrawing(
    string SourceFile,
    int? InsUnits,
    DxfUnits Units,
    double? MetresPerUnit,
    IReadOnlyList<DxfLayer> Layers,
    IReadOnlyList<DxfBlock> Blocks,
    IReadOnlyList<DxfEntity> Entities,
    IReadOnlyList<DxfProvenance> Unsupported,
    IReadOnlyList<DxfWarning> Warnings)
{
    public DxfExplodedDrawing Explode(DxfExplodeOptions? options = null) => DxfExploder.Explode(this, options ?? new DxfExplodeOptions());
}

// MaxWork bounds the total work of one explode: emitted entities, visited INSERTs, warnings and (P6-96) the vertices of
// every classic POLYLINE placed by an INSERT (each a VERTEX entity in the file) all count. An ELLIPSE (P6-97) counts one,
// like a LINE; a SPLINE (P6-98) placed by an INSERT counts one plus its control and fit points; a HATCH (P6-114) placed
// by an INSERT counts one plus its edges; a POINT, SOLID or TRACE (P6-115) and a DIMENSION (P6-116) count one, like a
// LINE.
public sealed record DxfExplodeOptions(int MaxDepth = 32, int MaxEntities = 1_000_000, int ArcTessellationSegments = 32, int MaxWork = 2_000_000);

// Model-space entities with every INSERT replaced, recursively, by its block's entities in world coordinates.
public sealed record DxfExplodedDrawing(IReadOnlyList<DxfEntity> Entities, IReadOnlyList<DxfWarning> Warnings);

public sealed record DxfReadOptions(long MaxBytes = 256L * 1024 * 1024);

// Thrown for input that is not a readable ASCII DXF: Code is a stable identifier (binary-dxf, empty, too-large,
// malformed-group-code, missing-value, bad-number, malformed-structure, unterminated-section, missing-eof,
// explode-limit; detect-limit from wall-pair detection), Line the
// 1-based line where the problem was found (0 when not tied to a line).
public sealed class DxfFormatException : Exception
{
    public DxfFormatException(string code, int line, string message) : base(message + (line > 0 ? " (line " + line.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")" : ""))
    {
        Code = code;
        Line = line;
    }

    public string Code { get; }
    public int Line { get; }
}
