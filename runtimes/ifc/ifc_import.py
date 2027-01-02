"""IFC <-> BIM-IR for levels, walls, doors, windows and spaces through the approved IfcOpenShell (LGPL).

Import reads IfcBuildingStorey, IfcWall (IfcWallStandardCase included), IfcDoor and IfcWindow filling an
IfcOpeningElement that voids a wall, and IfcSpace into the existing BIM-IR element kinds and layouts:
  level  [elevation]                                  no dependencies
  wall   [ax,ay,bx,by,height,thickness]               [level]
  door / window [ax,ay,bx,by,sill,height]             [level, host wall]
  space  [corner x, corner y, width, depth]           [level, bounding walls in id order]
Bodies are read through rigid IfcMappedItem chains (identity MappingOrigin), rectangular
IfcArbitraryClosedProfileDef polylines (IfcPolyline or connected straight IfcIndexedPolyCurve) and horizontal
half-space clips (an exact cut of the top or base); a space without a readable Body may give its FootPrint curve.
A wall is the prism of its body, whose centreline may lie beside the IFC Axis (reference line on a face). A
rectangle standing upright and extruded horizontally (across the wall, or along it when the Axis says so) is that
prism too. A wall, opening or space whose Body is one faceted solid (IfcFacetedBrep, IfcPolygonalFaceSet or
IfcTriangulatedFaceSet) that is exactly a closed box with two horizontal faces is read as that vertical prism; so is
a wall whose solid is exactly that box already cut by all the openings (IfcOpeningElement) of the wall.
An opening may be extruded vertically or, standing in the wall plane, horizontally through the whole wall. What
sticks out past the base, the top or an end of the wall is clipped, if the other openings of the wall take nothing from
what is left: those that are no box count with an outer bounding box, a trimmed circle or ellipse with its arc, a
B-spline or Bezier curve with its control points (those of its trimmed part when trimmed; refused when it crosses its
outline). One with only a Reference shape is read when the wall's Body is already cut by it.
Those are exact (status imported). Walls extruded vertically may be approximated, with the loss stated: other clips
are ignored (boolean_clipping_ignored) and a polygon profile filling at least 90% of its bounding rectangle along
its longest edge becomes that rectangle (profile_bounding_rectangle; less is profile_fill_too_low). Doors and
windows in an approximated wall are approximated too (host_approximated). Anything else that cannot be
represented is listed under `unmapped` with a reason. `entities` gives every listed product's status
(imported / approximated / unsupported) with reasons and `summary` the counts (P8-05, additive to
bim.ifc-import/1).
Export writes BIM-IR of those kinds to a deterministic IFC4 file (GlobalIds derived from BIM-IR ids), so
export -> import -> export gives the same BIM-IR and the same IFC DATA section. See docs/ifc.md.

Usage:
  python ifc_import.py export PROJECT_JSON OUTPUT_IFC   -> stdout {"status":"exported",...}
  python ifc_import.py import INPUT_IFC                 -> stdout the import report (bim.ifc-import/1)
Failures print one JSON object {"error": code, "detail": text} on stderr and exit 1.
"""
import hashlib
import itertools
import json
import math
import os
from pathlib import Path
import re
import sys
import uuid

import ifcopenshell
import ifcopenshell.guid
import ifcopenshell.util.element
import ifcopenshell.validate

REPORT_SCHEMA = 'bim.ifc-import/1'
ID_NAMESPACE = 'bim-agentic-os/ifc-import/v1'
EXPORT_NAMESPACE = 'bim-agentic-os/ifc-export/v1'
OBSERVED = {'Source': 'ifc-import', 'Approval': 'observed'}
PROJECT_PSET = 'BimIrProject'
ELEMENT_PSET = 'BimIrElement'
KINDS = ('level', 'wall', 'door', 'window', 'space')
DOCUMENTATION = ('plan', 'schedule', 'sheet')
RANK = {kind: index for index, kind in enumerate(KINDS)}
ARITY = {'level': 1, 'wall': 6, 'door': 6, 'window': 6, 'space': 4}
# Metres. Structural checks only (alignment, containment, consistency); never used to accept other geometry.
TOLERANCE = 1e-6
# Solids given by their faces, and how many face corners one of them may have (a box cut into triangles has 36).
MESHES = ('IfcFacetedBrep', 'IfcPolygonalFaceSet', 'IfcTriangulatedFaceSet')
MAX_MESH_CORNERS = 1024
# How many entries its point list and its PnIndex may have: several solids may share one list.
MAX_MESH_POINTS = 8192
# More openings than this cannot all be cut in such a mesh: each adds at least two sides of four corners.
MAX_CUT_OPENINGS = MAX_MESH_CORNERS // 8
# An opening that is no box is only bounded: its items and the points and segments of its outlines (a point list each time
# it is used, since it is converted whole), where a mesh counts as MAX_MESH_CORNERS, and how many times the shortest side of its three points the radius of an arc may be. The centre of a
# flatter arc, or of one with two points close together, is not exact enough.
MAX_EXTENT_PARTS = 8192
MAX_ARC_RADIUS = 100
# Curves of an outline bounded by the convex hull of their control points (P8-19), whole or trimmed (P8-21); IFC2X3
# Bezier curves are B-splines whose knots are implied.
BEZIERS = ('IfcBezierCurve', 'IfcRationalBezierCurve')
SPLINES = ('IfcBSplineCurveWithKnots', 'IfcRationalBSplineCurveWithKnots') + BEZIERS
# An outline is refused when a spline, a straight segment or an arc of a circle crosses itself or another of its segments
# (`_crossings`, outlines without a spline too since P8-78, arcs of trimmed circles since P8-80, IfcArcIndex arcs since
# P8-81, arcs of trimmed ellipses and whole circles and ellipses since P8-82; only circles and ellipses whose axis is not
# that of the profile are not read there); curves farther apart than this share of the size of the
# outline (the diagonal of the box of its points) never are, and a crossing shallower than it may pass: its splines and
# arcs are flattened within half of it.
CROSSING_TOLERANCE = 1e-4
# How `_crossings` names the arcs of its chain: of circles ('arc') and of ellipses ('ellipse', P8-82).
CONICS = {'arc': 'arc of a circle', 'ellipse': 'arc of an ellipse'}
# Pieces of an outline whose ends are this share of its size apart meet: they are joined there, and a crossing near the
# join passes only where moving an end that far could make one (P8-22), never farther from it than this; the angle that
# sets how near is read by walking to the neighbours of the join (P8-25); a closing join is read at the end of its last
# piece when only its last vertex went onto the start, and is then excused around both ends of its gap with the
# allowance read at that end (P8-26). That walk, like reading the stretch two polylines share from a meeting, is
# charged to the work budget of the opening (P8-26, P8-27, P8-29). A trim point is taken as on its spline up to about
# (1 + sqrt 2) TRIM_TOLERANCE of its size off it, so a piece may start that far off.
END_TOLERANCE = 2.5e-3
# A trim point of a circle or an ellipse may lie this share of its radius (or semi-axes) off it, and a point and a
# parameter given for the same end of a trimmed circle or ellipse may differ by this many radians; the arc is then read
# from both, the wider way. Trims closer than this give the whole curve. A spline is closed when its ends are this share
# of the size of its control points apart (P8-22: not END_TOLERANCE, so one trimmed past an end that is open is refused).
TRIM_TOLERANCE = 1e-3
# Values read back from placements and profiles carry ~1e-15 m of transform noise; they are snapped to the
# nanometre grid. Export refuses values off that grid (ifc_precision), so the roundtrip is exact.
DECIMALS = 9
MAX_COORDINATE = 1e5
# At most this many IfcProduct instances per import, like Mirror's MaxElements; more is refused, not truncated.
MAX_ELEMENTS = 20000
# Exported openings are slightly deeper than their host wall so the void cut has no coplanar faces.
OPENING_CLEARANCE = 0.005
# BIM-IR spaces have no height; export extrudes them to their tallest bounding wall, or this without walls.
DEFAULT_SPACE_HEIGHT = 3.0
UUID_RE = re.compile(r'^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$')
SI_PREFIX = {None: 1, 'DECI': 10, 'CENTI': 100, 'MILLI': 1000, 'MICRO': 10**6}
SI_MULTIPLE = {'DECA': 10.0, 'HECTO': 100.0, 'KILO': 1000.0}

# Unmapped reasons. The first group repeats the Mirror (P2-01) names where the meaning is the same.
NO_BIM_IR_KIND = 'no_bim_ir_kind'
CATEGORY_UNSUPPORTED = 'category_unsupported'
WALL_BASE_OFFSET = 'wall_base_offset_unsupported'
GLOBAL_ID_MISSING = 'global_id_missing'
DUPLICATE_GLOBAL_ID = 'duplicate_global_id'
MISSING_DATA = 'missing_data'
INVALID_GEOMETRY = 'invalid_geometry'
LEVEL_UNKNOWN = 'level_unknown'
HOST_UNKNOWN = 'host_unknown'
OPENING_OUTSIDE_HOST = 'opening_outside_host'
ROOM_NOT_RECTANGULAR = 'room_not_rectangular'
UNSUPPORTED_REPRESENTATION = 'unsupported_representation'
WALL_AXIS_AMBIGUOUS = 'wall_axis_ambiguous'
WALL_AXIS_BODY_MISMATCH = 'wall_axis_body_mismatch'
OPENING_NOT_ALIGNED = 'opening_not_aligned_with_host'
OPENING_PARTIAL_DEPTH = 'opening_partial_depth'
OPENING_DIMENSION_CONFLICT = 'opening_dimension_conflict'
LEVEL_ELEVATION_CONFLICT = 'level_elevation_conflict'
SPACE_BASE_OFFSET = 'space_base_offset_unsupported'
IDENTITY_MISMATCH = 'identity_mismatch'
HOST_LEVEL_MISMATCH = 'host_level_mismatch'
OPENING_MULTIPLE_FILLS = 'opening_multiple_fills'
COORDINATE_OUT_OF_RANGE = 'coordinate_out_of_range'
# Approximation reasons: the element is imported, with a stated loss (walls only).
BOOLEAN_CLIPPING_IGNORED = 'boolean_clipping_ignored'
PROFILE_BOUNDING_RECTANGLE = 'profile_bounding_rectangle'
HOST_APPROXIMATED = 'host_approximated'
# A polygon profile is approximated only when it fills at least this share of its bounding rectangle.
PROFILE_FILL_TOO_LOW = 'profile_fill_too_low'
MIN_PROFILE_FILL = 0.9
STATUSES = ('imported', 'approximated', 'unsupported')


class IfcAdapterError(ValueError):
    """Whole-file refusal with a stable `code` (export input, unreadable IFC, unsupported units)."""

    def __init__(self, code, detail=''):
        super().__init__(f'{code}: {detail}' if detail else code)
        self.code = code
        self.detail = detail


class Unmappable(Exception):
    """One element cannot be represented in BIM-IR: it is listed under unmapped and reported as unsupported."""

    def __init__(self, reason, detail):
        super().__init__(detail)
        self.reason = reason
        self.detail = detail


# ---------------------------------------------------------------- vectors and frames (metres)

def _dot(a, b):
    return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]


def _norm(v):
    return math.sqrt(_dot(v, v))


def _unit(v, what):
    n = _norm(v)
    if not math.isfinite(n) or n == 0:
        raise Unmappable(INVALID_GEOMETRY, f'{what} has a zero or non-finite direction')
    return (v[0] / n, v[1] / n, v[2] / n)


def _cross(a, b):
    return (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0])


IDENTITY = ((1.0, 0.0, 0.0), (0.0, 1.0, 0.0), (0.0, 0.0, 1.0), (0.0, 0.0, 0.0))


def _apply(frame, p):
    x, y, z, t = frame
    return tuple(x[i] * p[0] + y[i] * p[1] + z[i] * p[2] + t[i] for i in range(3))


def _rotate(frame, v):
    x, y, z, _ = frame
    return tuple(x[i] * v[0] + y[i] * v[1] + z[i] * v[2] for i in range(3))


def _compose(parent, child):
    x, y, z, t = child
    return (_rotate(parent, x), _rotate(parent, y), _rotate(parent, z), _apply(parent, t))


class Reader:
    """Unit-aware geometry access for one opened IFC file."""

    def __init__(self, f):
        self.f = f
        self.notes = []  # (reason, detail) approximations recorded while reading the current element
        self.too_long = set()  # (entity id, attribute) of mesh lists over their limit, not to convert them again
        self.divisor, self.factor = _length_unit(f)
        self.radians = _angle_unit(f)  # per plane angle unit, None when not read

    def m(self, value):
        value = float(value)
        if not math.isfinite(value):
            raise Unmappable(INVALID_GEOMETRY, 'non-finite coordinate')
        return value / self.divisor if self.divisor else value * self.factor

    def point(self, p):
        c = [self.m(v) for v in p.Coordinates] + [0.0, 0.0]
        return (c[0], c[1], c[2])

    def axis_placement(self, a):
        """IfcAxis2Placement3D or 2D as a frame (x, y, z, origin); orthonormalised like the IFC definition."""
        if a is None:
            return IDENTITY
        if a.is_a('IfcAxis2Placement3D'):
            z = _unit(_ratios(a.Axis) if a.Axis else (0.0, 0.0, 1.0), 'placement axis')
            ref = _ratios(a.RefDirection) if a.RefDirection else (1.0, 0.0, 0.0)
            d = _dot(ref, z)
            x = _unit((ref[0] - d * z[0], ref[1] - d * z[1], ref[2] - d * z[2]), 'placement reference direction')
            return (x, _cross(z, x), z, self.point(a.Location))
        if a.is_a('IfcAxis2Placement2D'):
            ref = _ratios(a.RefDirection) if a.RefDirection else (1.0, 0.0, 0.0)
            x = _unit((ref[0], ref[1], 0.0), 'profile reference direction')
            return (x, (-x[1], x[0], 0.0), (0.0, 0.0, 1.0), self.point(a.Location))
        raise Unmappable(UNSUPPORTED_REPRESENTATION, f'{a.is_a()} placements are not read')

    def placement(self, p, depth=0):
        if p is None:
            return IDENTITY
        if not p.is_a('IfcLocalPlacement') or depth > 64:
            raise Unmappable(UNSUPPORTED_REPRESENTATION, f'{p.is_a()} object placements are not read (local placements only)')
        return _compose(self.placement(p.PlacementRelTo, depth + 1), self.axis_placement(p.RelativePlacement))

    def body(self, product, what, approximate=False, footprint=False, sideways=False, upright=False, reference=False):
        """The single extruded rectangle of a product's Body: world frame centred on the profile, sizes, depth.

        Read through IfcMappedItem chains (rigid maps, identity MappingOrigin) and rectangular
        IfcArbitraryClosedProfileDef polylines. Horizontal IfcPlane half-space clips cut the top or base exactly.
        With `approximate`, other half-space clips are ignored (the unclipped extrusion is read) and a non-rectangular
        polygon profile filling at least MIN_PROFILE_FILL of it is read as its bounding rectangle along the longest
        edge; each approximation is recorded in `self.notes`. With `footprint`, a product without a Body, or whose
        Body is an unsupported representation, falls back to its FootPrint curve. With `sideways`, an unclipped
        rectangle extruded horizontally is read too: `sweep` is then its unit extrusion direction, else None. With
        `upright` such a solid is given as the vertical prism it also is (x along the rectangle, y along `sweep`);
        horizontal clips cut it exactly, and nothing about it is approximated. A faceted solid that is exactly an
        upright box is given as its vertical prism, x along the longer side of its plan; with `upright` also one that
        is that box cut by all the openings of the product (`cut` is then True). With `reference`, an opening that
        has only a Reference shape is read from it: IFC4 keeps that form for a hole already in the host's Body."""
        shapes = product.Representation.Representations if product.Representation else ()
        bodies = self._bodies(product, reference)
        prints = [r for r in shapes if r.RepresentationIdentifier == 'FootPrint'] if footprint else []
        if not bodies and len(prints) == 1:
            return self._footprint(product, prints[0], what)
        try:
            return self._body(product, bodies, what, approximate, sideways, upright)
        except Unmappable as problem:
            if problem.reason != UNSUPPORTED_REPRESENTATION or len(prints) != 1:
                raise
            return self._footprint(product, prints[0], what)

    def _bodies(self, product, reference):
        """The representations that may be the Body of a product; see `body`."""
        shapes = product.Representation.Representations if product.Representation else ()
        bodies = [r for r in shapes if r.RepresentationIdentifier == 'Body']
        if not bodies and len(shapes) == 1 and shapes[0].RepresentationIdentifier is None:
            bodies = list(shapes)
        if reference and self.only_reference(product):
            bodies = [r for r in shapes if r.RepresentationIdentifier == 'Reference']
        return bodies

    @staticmethod
    def only_reference(opening):
        """Whether an opening has a Reference representation and no Body."""
        named = {r.RepresentationIdentifier for r in (opening.Representation.Representations if opening.Representation else ())}
        return 'Reference' in named and 'Body' not in named

    def _body(self, product, bodies, what, approximate, sideways, upright):
        if len(bodies) != 1:
            raise Unmappable(UNSUPPORTED_REPRESENTATION, f'{what} needs exactly one Body representation, found {len(bodies)}')
        solid, frame, cuts = self._solid(bodies[0].Items, self.placement(product.ObjectPlacement), what, approximate, 0)
        if solid.is_a() in MESHES:
            return self._mesh_box(solid, frame, what, [r.RelatedOpeningElement for r in product.HasOpenings or ()] if upright else ())
        profile = solid.SweptArea
        direction = _unit(_ratios(solid.ExtrudedDirection), 'extrusion direction')
        position = _compose(frame, self.axis_placement(solid.Position))
        sideways = (sideways or upright) and _horizontal(position[2])
        if abs(direction[0]) > 1e-12 or abs(direction[1]) > 1e-12 or (direction[2] <= 0 and not sideways):
            raise Unmappable(UNSUPPORTED_REPRESENTATION, f'{what} body is not extruded along its local {"Z axis" if sideways else "+Z"}')
        frame = position
        if profile.is_a() == 'IfcRectangleProfileDef' and profile.ProfileType == 'AREA':
            frame = _compose(frame, self.axis_placement(profile.Position))
            xdim, ydim = self.m(profile.XDim), self.m(profile.YDim)
        elif profile.is_a() == 'IfcArbitraryClosedProfileDef' and profile.ProfileType == 'AREA':
            local, xdim, ydim = self._polygon_rectangle(self.curve_points(profile.OuterCurve, what), what, approximate and not sideways)
            frame = _compose(frame, local)
        else:
            raise Unmappable(UNSUPPORTED_REPRESENTATION, f'{what} body profile is {profile.is_a()}, not an AREA rectangle or rectangular polyline')
        x, y, z, origin = frame
        if not sideways and (abs(z[0]) > 1e-9 or abs(z[1]) > 1e-9 or z[2] < 1 - 1e-9):
            raise Unmappable(UNSUPPORTED_REPRESENTATION, f'{what} body is not extruded vertically upwards')
        depth = self.m(solid.Depth)
        if xdim <= 0 or ydim <= 0 or depth <= 0:
            raise Unmappable(INVALID_GEOMETRY, f'{what} body has a non-positive size')
        sweep = None
        if sideways:
            sweep = z if direction[2] > 0 else (-z[0], -z[1], -z[2])
            if not upright:
                if cuts:
                    raise Unmappable(UNSUPPORTED_REPRESENTATION, f'{what} body is extruded horizontally and clipped')
                return dict(x=x, y=y, origin=origin, xdim=xdim, ydim=ydim, depth=depth, sweep=sweep)
            if self.notes:  # Only ignored clips can have left a note by now.
                raise Unmappable(UNSUPPORTED_REPRESENTATION, f'{what} body is extruded horizontally and clipped by a non-horizontal or bounded half-space')
            if _horizontal(y):
                x, xdim, ydim = y, ydim, xdim
            elif not _horizontal(x):
                raise Unmappable(UNSUPPORTED_REPRESENTATION, f'{what} body is extruded horizontally, but its profile sides are not horizontal and vertical')
            origin = (origin[0] + sweep[0] * depth / 2, origin[1] + sweep[1] * depth / 2, origin[2] - ydim / 2)
            y, ydim, depth = sweep, depth, ydim
        base, top = origin[2], origin[2] + depth
        for side, height in cuts:  # Exact horizontal clips: the prism keeps its plan and loses its top or base.
            if side == 'top':
                top = min(top, height)
            else:
                base = max(base, height)
        if top - base <= TOLERANCE:
            raise Unmappable(INVALID_GEOMETRY, f'{what} body is clipped away entirely')
        origin, depth = (origin[0], origin[1], base), top - base
        return dict(x=x, y=y, origin=origin, xdim=xdim, ydim=ydim, depth=depth, sweep=sweep)

    def _solid(self, items, frame, what, approximate, depth):
        """Resolve one Body item to (IfcExtrudedAreaSolid, frame of its object coordinates, exact horizontal cuts),
        or to (one of MESHES, frame, []), which is never clipped."""
        if depth > 16:
            raise Unmappable(UNSUPPORTED_REPRESENTATION, f'{what} body nests more than 16 mapped or boolean items')
        if len(items) != 1:
            raise Unmappable(UNSUPPORTED_REPRESENTATION, f'{what} body is not one solid ({", ".join(i.is_a() for i in items)})')
        item = items[0]
        if item.is_a('IfcMappedItem'):
            inner, mapped = self._mapped(item, frame, what)
            return self._solid(mapped, inner, what, approximate, depth + 1)
        if item.is_a('IfcBooleanClippingResult'):
            cuts, ignored = [], 0
            while item.is_a('IfcBooleanClippingResult'):
                space = item.SecondOperand
                if item.Operator != 'DIFFERENCE' or not space.is_a('IfcHalfSpaceSolid'):
                    raise Unmappable(UNSUPPORTED_REPRESENTATION, f'{what} body is a clipping result that is not a half-space DIFFERENCE')
                cut = self._horizontal_cut(space, frame)
                if cut is None:
                    ignored += 1
                else:
                    cuts.append(cut)
                item = item.FirstOperand
            if ignored and not approximate:
                raise Unmappable(UNSUPPORTED_REPRESENTATION, f'{what} body is clipped by {ignored} non-horizontal or bounded half-space(s); only walls are approximated')
            if ignored:
                self.notes.append((BOOLEAN_CLIPPING_IGNORED, f'{what} body is an IfcBooleanClippingResult: {ignored} non-horizontal or bounded half-space clip(s) ignored and the unclipped extrusion imported (BIM-IR walls are prisms of one height), so the BIM-IR height is the unclipped maximum'))
            solid, inner, more = self._solid([item], frame, what, approximate, depth + 1)
            if solid.is_a() in MESHES:
                raise Unmappable(UNSUPPORTED_REPRESENTATION, f'{what} body is a clipped {solid.is_a()}; faceted boxes are read without clips')
            return solid, inner, more + cuts
        if item.is_a() != 'IfcExtrudedAreaSolid' and item.is_a() not in MESHES:
            raise Unmappable(UNSUPPORTED_REPRESENTATION, f'{what} body is {item.is_a()}, not an IfcExtrudedAreaSolid or a faceted box')
        return item, frame, []

    def _mesh_box(self, item, frame, what, openings=()):
        """The vertical prism of a faceted solid that is exactly an upright box, or that box cut by all of `openings`
        (elements), in the form `body` gives.

        Every refusal is UNSUPPORTED_REPRESENTATION, unreadable data included, so that a space keeps its FootPrint."""
        pierced = False
        try:
            points, faces = self._mesh(item, frame)
            try:
                u, size, centre = _upright_box(points, faces)
            except Unmappable as plain:
                if not openings:
                    raise
                try:
                    u, size, centre = _upright_box(points, faces, self._opening_corners(openings))
                    pierced = True
                except Unmappable as cut:
                    raise Unmappable(UNSUPPORTED_REPRESENTATION, f'{plain.detail}, nor is it one cut by the {len(openings)} opening(s) of the {what}: {cut.detail}') from None
        except Unmappable as problem:
            detail = problem.detail
        except (AttributeError, TypeError, ValueError, IndexError, ArithmeticError) as error:
            detail = f'it is unreadable: {type(error).__name__}: {error}'
        else:
            # A mesh has no profile to give its direction: its length runs towards +x of the mesh coordinates, or
            # towards +y (then +z) when it is square to x. Never by the order of vertices or faces.
            # Square to x is as exact as the points are: both ends of the length may be off by TOLERANCE.
            noise = 2 * TOLERANCE / size[0]
            along = next((d for d in (_dot(u, axis) for axis in frame[:3]) if abs(d) > noise), 1.0)
            if along < 0:
                u = (-u[0], -u[1], 0.0)
            return dict(x=u, y=(-u[1], u[0], 0.0), origin=(centre[0], centre[1], centre[2] - size[2] / 2), xdim=size[0], ydim=size[1], depth=size[2], sweep=None, cut=pierced)
        raise Unmappable(UNSUPPORTED_REPRESENTATION, f'{what} body is an {item.is_a()} that cannot be read as a box: {detail}')

    def _opening_corners(self, openings):
        """The eight world corners of the box of each opening, in either form `body` reads."""
        if len(openings) > MAX_CUT_OPENINGS:
            raise Unmappable(UNSUPPORTED_REPRESENTATION, f'there are too many; at most {MAX_CUT_OPENINGS} are read')
        boxes = []
        for opening in openings:
            if not opening.is_a('IfcOpeningElement'):
                raise Unmappable(UNSUPPORTED_REPRESENTATION, f'{opening.is_a()} {opening.GlobalId} is not an IfcOpeningElement')
            try:
                body = self.body(opening, 'opening', sideways=True, reference=True)
            except Unmappable as problem:
                raise Unmappable(UNSUPPORTED_REPRESENTATION, f'opening {opening.GlobalId} cannot be read ({problem.detail})') from None
            ends = [(-body['xdim'] / 2, body['xdim'] / 2), (-body['ydim'] / 2, body['ydim'] / 2), (0.0, body['depth'])]
            frame = body['x'], body['y'], body['sweep'] or (0.0, 0.0, 1.0), body['origin']
            boxes.append([_apply(frame, corner) for corner in itertools.product(*ends)])
        return boxes

    def _list(self, entity, name, limit=MAX_MESH_CORNERS, said=f'{MAX_MESH_CORNERS} face corners', size=len):
        """A list attribute of at most `limit` entries (by `size`). IfcOpenShell converts a list whole to tell its
        length, so one that is too long is converted once for the whole file; no list is kept."""
        if (entity.id(), name) not in self.too_long:
            values = getattr(entity, name)
            if values is None or size(values) <= limit:
                return values
            self.too_long.add((entity.id(), name))
        _refuse(f'it is too large; at most {said} are read')

    def _mesh(self, item, frame):
        """(world points, faces as lists of rings of point indices) of one of MESHES, at most MAX_MESH_CORNERS corners.
        A face has one ring, and one more for each of its holes, in any order.
        Points within TOLERANCE are one. The Closed flag, the IfcClosedShell class and the sense of the faces (with
        IfcFaceBound.Orientation) are not relied upon: `_upright_box` takes closedness and sense from the faces."""
        read = self._list

        def rings_of(face):
            if kind == 'IfcTriangulatedFaceSet':
                yield face
            elif kind == 'IfcPolygonalFaceSet':
                if face.is_a() not in ('IfcIndexedPolygonalFace', 'IfcIndexedPolygonalFaceWithVoids'):
                    _refuse(f'it has an {face.is_a()}; only plane polygons are read')
                yield read(face, 'CoordIndex')
                if face.is_a() == 'IfcIndexedPolygonalFaceWithVoids':
                    yield from read(face, 'InnerCoordIndices', size=lambda rings: sum(map(len, rings)))
            else:
                bounds = read(face, 'Bounds')
                if face.is_a() != 'IfcFace' or not bounds or any(b.Bound.is_a() != 'IfcPolyLoop' for b in bounds):
                    _refuse('it has a face that is not a plane polygon')
                for bound in bounds:
                    yield read(bound.Bound, 'Polygon')

        def entry(values, index, name):
            return values[index - 1] if 1 <= index <= len(values) else _refuse(f'index {index} is outside its {name} (1 to {len(values)})')

        # Faces first: no coordinate is converted for a mesh that has too many of them.
        kind, faces, count = item.is_a(), [], 0
        source, name = (item.Outer, 'CfsFaces') if kind == 'IfcFacetedBrep' else (item, 'Faces' if kind == 'IfcPolygonalFaceSet' else 'CoordIndex')
        for face in read(source, name, MAX_MESH_CORNERS // 3):
            faces.append([])
            for ring in rings_of(face):
                faces[-1].append(ring)
                count += len(ring)
                if count > MAX_MESH_CORNERS:
                    _refuse(f'it is too large; at most {MAX_MESH_CORNERS} face corners are read')
        if kind != 'IfcFacetedBrep':
            indirect = read(item, 'PnIndex', MAX_MESH_POINTS, f'{MAX_MESH_POINTS} PnIndex entries')
            coordinates = read(item.Coordinates, 'CoordList', MAX_MESH_POINTS, f'{MAX_MESH_POINTS} points in its list')

        points, cells, known, cell = [], {}, {}, 4 * TOLERANCE

        def weld(p):
            """Index of the point within TOLERANCE of `p` (the first one seen), found through a grid."""
            near = [{math.floor((c - TOLERANCE) / cell), math.floor((c + TOLERANCE) / cell)} for c in p]
            for key in itertools.product(*near):
                for i in cells.get(key, ()):
                    if math.dist(points[i], p) <= TOLERANCE:
                        return i
            points.append(p)
            cells.setdefault(tuple(math.floor(c / cell) for c in p), []).append(len(points) - 1)
            return len(points) - 1

        def vertex(corner):
            if kind == 'IfcFacetedBrep':
                key = corner.id()
            else:
                key = corner if indirect is None else entry(indirect, corner, 'PnIndex')
            if key not in known:
                local = self.point(corner) if kind == 'IfcFacetedBrep' else tuple(self.m(v) for v in entry(coordinates, key, 'point list'))
                known[key] = weld(_apply(frame, local))
            return known[key]

        return points, [[[vertex(c) for c in ring] for ring in rings] for rings in faces]

    def extent(self, opening, lines):
        """(lowest, highest) value of each of `lines`, (world direction, offset) pairs, over the solid of an opening of
        any shape. Never less than the solid, and more where that is simpler: what a boolean takes away is not read. Refused (UNSUPPORTED_REPRESENTATION, or what unreadable data raises) when
        any part of the solid is not surely bounded."""
        bodies = self._bodies(opening, True)
        if len(bodies) != 1:
            _refuse(f'it needs exactly one Body representation, found {len(bodies)}')
        room = [MAX_EXTENT_PARTS]

        def spend(parts=1):
            room[0] -= parts
            if room[0] < 0:
                _refuse(f'it has too many parts; at most {MAX_EXTENT_PARTS} are read')

        spans = [(math.inf, -math.inf)] * len(lines)
        items = self._listed(bodies[0], 'Items')
        spend(len(items))
        for frame, sweep, centre, radii, arc in self._hull(items, self.placement(opening.ObjectPlacement), 0, spend):
            for i, (direction, offset) in enumerate(lines):
                g = [_dot(direction, axis) for axis in frame[:3]]
                middle, swept = _dot(direction, frame[3]) + offset + _dot(g, centre), _dot(direction, sweep)
                reach = math.hypot(radii[0] * g[0], radii[1] * g[1])
                if not math.isfinite(middle + reach + swept):
                    _refuse('it has a coordinate that is not finite')
                low, high = middle - reach, middle + reach
                if arc:  # Its ends are pieces of their own; the two extremes of its circle count if they are on its side of them.
                    end, side = arc
                    on = [sign for sign in (-1, 1) if reach and sum((centre[j] + sign * radii[j] ** 2 * g[j] / reach - end[j]) * side[j] for j in (0, 1)) >= -TOLERANCE]
                    if not on:
                        continue
                    low, high = middle + on[0] * reach, middle + on[-1] * reach
                spans[i] = min(spans[i][0], low + min(swept, 0)), max(spans[i][1], high + max(swept, 0))
        if any(low > high for low, high in spans):
            _refuse('it has no solid')
        return [(low - TOLERANCE, high + TOLERANCE) for low, high in spans]  # the points of a mesh are that exact

    def _listed(self, entity, name):
        return self._list(entity, name, MAX_EXTENT_PARTS, f'{MAX_EXTENT_PARTS} entries in its {name}')

    def _hull(self, items, frame, depth, spend):
        """Pieces whose convex hull holds the solids `items`: (frame, sweep, centre, radii, arc), an ellipse on the x and
        y axes of `frame` around `centre`, a point when its radii are 0, together with the same moved by the world vector
        `sweep`. `arc` is None, or (one end, direction towards the arc, square to its chord) of an arc of that ellipse."""
        if depth > 16:
            _refuse('it nests more than 16 mapped or boolean items')
        for item in items:
            spend()
            kind = item.is_a()
            if kind == 'IfcMappedItem':
                inner, mapped = self._mapped(item, frame, 'its')
                spend(len(mapped))
                yield from self._hull(mapped, inner, depth + 1, spend)
            elif kind in ('IfcBooleanResult', 'IfcBooleanClippingResult'):
                if item.Operator not in ('UNION', 'DIFFERENCE', 'INTERSECTION'):
                    _refuse(f'it has an {kind} that is a {item.Operator}')
                # Nothing is left of a difference or an intersection outside its first operand.
                yield from self._hull([item.FirstOperand, item.SecondOperand] if item.Operator == 'UNION' else [item.FirstOperand], frame, depth + 1, spend)
            elif kind in MESHES:
                spend(MAX_MESH_CORNERS)
                for point in self._mesh(item, frame)[0]:
                    yield IDENTITY, IDENTITY[3], point, (0.0, 0.0), None
            elif kind == 'IfcExtrudedAreaSolid':
                length = self.m(item.Depth)
                if length <= 0:
                    _refuse('it has an extrusion without a positive depth')
                inner = _compose(frame, self.axis_placement(item.Position))
                sweep = tuple(length * v for v in _rotate(inner, _unit(_ratios(item.ExtrudedDirection), 'extrusion direction')))
                for at, centre, radii, arc in self._profile(item.SweptArea, inner, spend):
                    yield at, sweep, centre, radii, arc
            else:
                _refuse(f'it has an {kind}, which is not bounded')

    def _profile(self, profile, frame, spend):
        """The pieces of `_hull`, without their sweep, for the outer outline of a profile."""
        kind = profile.is_a()
        if profile.ProfileType != 'AREA':
            _refuse(f'it has an {kind} that is not an AREA')
        if kind in ('IfcArbitraryClosedProfileDef', 'IfcArbitraryProfileDefWithVoids'):
            chain = []
            pieces = list(self._outline(profile.OuterCurve, frame, 0, spend, chain=chain))
            _crossings(chain, spend)
            yield from pieces
            return
        names = {'IfcRectangleProfileDef': ('XDim', 'YDim'), 'IfcRoundedRectangleProfileDef': ('XDim', 'YDim'), 'IfcRectangleHollowProfileDef': ('XDim', 'YDim'),
                 'IfcCircleProfileDef': ('Radius', 'Radius'), 'IfcCircleHollowProfileDef': ('Radius', 'Radius'), 'IfcEllipseProfileDef': ('SemiAxis1', 'SemiAxis2')}.get(kind)
        if names is None:
            _refuse(f'it has an {kind}, which is not bounded')
        sizes = self._sizes(profile, names)
        frame = _compose(frame, self.axis_placement(profile.Position))
        if names[0] == 'XDim':
            for x, y in itertools.product((-0.5, 0.5), repeat=2):
                yield frame, (x * sizes[0], y * sizes[1], 0.0), (0.0, 0.0), None
        else:
            yield frame, IDENTITY[3], sizes, None

    def _sizes(self, entity, names):
        sizes = tuple(self.m(getattr(entity, name)) for name in names)
        if min(sizes) <= 0:
            _refuse(f'it has an {entity.is_a()} without a positive size')
        return sizes

    def _outline(self, curve, frame, depth, spend, crossing=False, chain=None):
        """The pieces of `_profile` for a curve; gaps in it, or between its ends, change nothing. `crossing`: it is a
        segment of a composite curve that says it intersects itself. `chain` gets its straight lines ('line', points)
        and its splines ('spline', clamped spline), whose crossings `_crossings` looks for, its arcs of trimmed circles
        in the plane of the profile ('arc', `_trimmed_conic`; P8-80), its IfcArcIndex arcs (the same 'arc', from
        `_arc_index_arc`; P8-81), its arcs of trimmed ellipses ('ellipse') and its whole circles and ellipses (an arc over
        their whole turn; `_chain_conic`, P8-82), and ('says', None) for each composite or indexed curve in it that says
        it intersects itself (SelfIntersect TRUE); circles and ellipses whose axis is not that of the profile are not
        added."""
        chain = [] if chain is None else chain
        if depth > 16:
            _refuse('it nests more than 16 curves')
        spend()
        kind = curve.is_a()

        def vertex(p):
            spend()
            return frame, p, (0.0, 0.0), None

        if kind == 'IfcPolyline':
            line = []
            for p in self._listed(curve, 'Points'):
                line.append(self.point(p))
                yield vertex(line[-1])
            chain.append(('line', line))
        elif kind == 'IfcIndexedPolyCurve':
            if curve.SelfIntersect is True:
                chain.append(('says', None))
            listed = self._listed(curve.Points, 'CoordList')
            spend(len(listed))  # converted whole on every use

            def at(index):
                if not 1 <= index <= len(listed):
                    _refuse(f'it has a point index {index} outside its point list (1 to {len(listed)})')
                return tuple(self.m(v) for v in (*listed[index - 1], 0.0)[:3])

            segments = self._listed(curve, 'Segments') or ()
            spend(len(segments))
            for segment in segments:
                if segment.is_a() not in ('IfcLineIndex', 'IfcArcIndex'):
                    _refuse(f'it has an {segment.is_a()}, which is not bounded')
                points, indices = [], segment.wrappedValue
                if segment.is_a('IfcArcIndex') and len(indices) != 3:
                    _refuse(f'it has an arc of {len(indices)} points; an IfcArcIndex has 3')
                for index in indices:
                    points.append(at(index))
                    yield vertex(points[-1])
                if segment.is_a('IfcArcIndex'):
                    centre, radii, bulge = _arc(*points)
                    chain.append(('arc', _arc_index_arc(points, centre, radii[0])))
                    yield frame, centre, radii, bulge
                else:
                    chain.append(('line', points))
            if not segments:
                chain.append(('line', [at(index) for index in range(1, len(listed) + 1)]))
                for p in chain[-1][1]:
                    yield vertex(p)
        elif kind in ('IfcCircle', 'IfcEllipse'):
            sizes = self._sizes(curve, ('Radius', 'Radius') if kind == 'IfcCircle' else ('SemiAxis1', 'SemiAxis2'))
            own = self.axis_placement(curve.Position)
            _chain_conic(chain, own, sizes, 0.0, math.tau, kind == 'IfcEllipse')
            yield _compose(frame, own), IDENTITY[3], sizes, None
        elif kind == 'IfcTrimmedCurve':
            trims = [trim for side in (curve.Trim1, curve.Trim2) for trim in side]
            points = [trim for trim in trims if trim.is_a('IfcCartesianPoint')]
            if curve.BasisCurve.is_a() in ('IfcCircle', 'IfcEllipse'):
                yield from self._trimmed_conic(curve, frame, spend, chain)
            elif curve.BasisCurve.is_a() in SPLINES:
                if crossing:
                    _refuse(f'it has a trimmed {curve.BasisCurve.is_a()} in an outline that intersects itself (SelfIntersect TRUE)')
                for p in self._trimmed_spline(curve, spend, chain):
                    yield vertex(p)
            elif curve.BasisCurve.is_a() != 'IfcLine':
                _refuse(f'it has a trimmed {curve.BasisCurve.is_a()}, which is not bounded')
            else:
                if len(points) != 2 or not all(any(trim.is_a('IfcCartesianPoint') for trim in side) for side in (curve.Trim1, curve.Trim2)) or (len(trims) > 2 and curve.MasterRepresentation != 'CARTESIAN'):
                    _refuse('it has a line that is not trimmed by two points')
                chain.append(('line', [self.point(p) for p in points]))
                for p in chain[-1][1]:
                    yield vertex(p)
        elif kind in SPLINES:
            if crossing:
                _refuse(f'it has an {kind} in an outline that intersects itself (SelfIntersect TRUE)')
            form, points = self._spline(curve, spend)
            chain.append(('spline', _spline_part(form, form[1][form[0]], form[1][-form[0] - 1])))
            for p in points:
                yield vertex(p)
        elif kind == 'IfcCompositeCurve':
            segments = self._listed(curve, 'Segments')
            spend(len(segments))
            if curve.SelfIntersect is True:
                chain.append(('says', None))
            for segment in segments:
                if segment.is_a() != 'IfcCompositeCurveSegment':
                    _refuse(f'it has an {segment.is_a()}, which is not bounded')
                yield from self._outline(segment.ParentCurve, frame, depth + 1, spend, crossing or curve.SelfIntersect is True, chain)
        else:
            _refuse(f'it has an {kind}, which is not bounded')

    def _trimmed_conic(self, curve, frame, spend, chain):
        """The pieces of `_outline` for an IfcTrimmedCurve on an IfcCircle or an IfcEllipse: its arc, extreme points
        included, between its trims. An arc in the plane of its profile (its axis that of the profile) also goes to
        `chain` (`_chain_conic`), in the plane of the profile, drawn anticlockwise from `start` over `sweep` radians, for
        `_crossings`: ('arc', (centre, radius, x axis, y axis, start, sweep)) of a circle (P8-80), ('ellipse', (centre,
        semi-axes, x axis, y axis, start, sweep)) of an ellipse in its eccentric angle (P8-82), the whole curve, when
        the trims meet, over its whole turn (P8-82). A trim is a point on the curve or a parameter, an angle in the project plane angle
        unit from the x axis of the curve (on an ellipse its eccentric angle: the point (a cos t, b sin t));
        SenseAgreement FALSE draws the arc clockwise from Trim1 to Trim2. Trims that meet give the whole curve. Refused
        when the trims can be read more than one way, so that no reading draws more than the bound."""
        conic = curve.BasisCurve
        name = 'circle' if conic.is_a('IfcCircle') else 'ellipse'
        a, b = self._sizes(conic, ('Radius', 'Radius') if name == 'circle' else ('SemiAxis1', 'SemiAxis2'))
        own = self.axis_placement(conic.Position)
        placed = _compose(frame, own)
        if curve.SenseAgreement not in (True, False):
            _refuse(f'it has a trimmed {name} whose SenseAgreement is {curve.SenseAgreement}')
        sides, pieces = [], []
        for side in (curve.Trim1, curve.Trim2):
            side = list(side or ())
            spend(len(side))
            points = [t for t in side if t.is_a('IfcCartesianPoint')]
            values = [t for t in side if t.is_a('IfcParameterValue')]
            if not side or len(points) > 1 or len(values) > 1 or len(points) + len(values) != len(side):
                _refuse(f'it has a {name} trimmed by {len(side)} entries at one end ({len(points)} points, {len(values)} parameters)')
            found = {}
            for p in points:
                p = self.point(p)
                d = [p[i] - own[3][i] for i in range(3)]
                x, y, z = (_dot(d, axis) for axis in own[:3])
                if abs(z) > TRIM_TOLERANCE * min(a, b) or abs(math.hypot(x / a, y / b) - 1) > TRIM_TOLERANCE:
                    _refuse(f'it has a trim point off its {name}')
                found['point'] = _conic_angles(a, b, x, y)
                if found['point'] is None:
                    _refuse(f'it has a trim point off its {name}')
                pieces.append((frame, p, (0.0, 0.0), None))  # the point itself, too
            for value in values:
                if self.radians is None:
                    _refuse(f'it has a {name} trimmed by a parameter and no plane angle unit that is read (exactly one, radians or a conversion of them)')
                found['parameter'] = [float(value.wrappedValue) * self.radians]
                if not math.isfinite(found['parameter'][0]):
                    _refuse('it has a trim parameter that is not finite')
            if len(found) == 2:
                for angle in found['point']:
                    apart = (angle - found['parameter'][0]) % math.tau
                    if min(apart, math.tau - apart) > TRIM_TOLERANCE:
                        _refuse(f'it has a {name} whose point and parameter trims disagree')
            sides.append(found)
        # Where both kinds are given, the kind MasterRepresentation names must be at both ends.
        both = [k for k in ('point', 'parameter') if all(k in found for found in sides)]
        master = {'CARTESIAN': 'point', 'PARAMETER': 'parameter'}.get(curve.MasterRepresentation)
        if not both or (len(sides[0]) + len(sides[1]) > 2 and master and master not in both):
            _refuse(f'it has a {name} trimmed by a point at one end and a parameter at the other')
        if len(sides[0]) + len(sides[1]) > 2 and not master:
            _refuse(f'it has a {name} trimmed both by point and by parameter, with MasterRepresentation {curve.MasterRepresentation}')
        first, last = ([angle for angles in found.values() for angle in angles] for found in sides)
        if not curve.SenseAgreement:
            first, last = last, first
        # Anticlockwise from first to last; where an end is read more than one way, the widest of them.
        start, sweep = max(((s, (e - s) % math.tau) for s in first for e in last), key=lambda arc: arc[1])
        if sweep > math.tau - TRIM_TOLERANCE or min((e - s) % math.tau for s in first for e in last) < TRIM_TOLERANCE:  # they meet
            pieces.append((placed, IDENTITY[3], (a, b), None))
            _chain_conic(chain, own, (a, b), 0.0, math.tau, name == 'ellipse')
        else:
            ends = [(a * math.cos(t), b * math.sin(t), 0.0) for t in (start, start + sweep)]
            middle = start + sweep / 2
            # Square to the chord and towards the arc: the arc is the part of the curve on that side of its chord.
            side = (b * math.cos(middle), a * math.sin(middle))
            size = math.hypot(*side)
            pieces += [(placed, end, (0.0, 0.0), None) for end in ends]
            pieces.append((placed, IDENTITY[3], (a, b), (ends[0], (side[0] / size, side[1] / size))))
            _chain_conic(chain, own, (a, b), start, sweep, name == 'ellipse')
        spend(len(pieces))
        yield from pieces

    def _spline(self, curve, spend):
        """((degree, knots each repeated by its multiplicity, homogeneous control points (w x, w y, w)), control points
        (local, metres)) of an IfcBSplineCurveWithKnots, an IfcRationalBSplineCurveWithKnots or an IFC2X3 IfcBezierCurve
        or IfcRationalBezierCurve: over its whole domain the curve lies in the convex hull of its control points, when its
        knot vector is one and its weights are positive. A Bezier curve of degree p has p x pieces + 1 control points and
        knots 0 to pieces, p + 1 times at its ends and p times between (ISO 10303-42). Refused otherwise, or when it is
        off the plane of its profile or says it intersects itself."""
        kind = curve.is_a()
        degree = curve.Degree
        if type(degree) is not int or degree < 1:
            _refuse(f'it has an {kind} of degree {degree}; a degree of at least 1 is read')
        listed = self._listed(curve, 'ControlPointsList')
        spend(len(listed))
        if len(listed) < degree + 1:
            _refuse(f'it has an {kind} of degree {degree} with {len(listed)} control points; it needs at least {degree + 1}')
        if curve.SelfIntersect is True:
            _refuse(f'it has an {kind} that intersects itself (SelfIntersect TRUE)')
        if kind in BEZIERS:
            if (len(listed) - 1) % degree:
                _refuse(f'it has an {kind} of degree {degree} with {len(listed)} control points; a Bezier curve has degree x pieces + 1')
            pieces = (len(listed) - 1) // degree
            multiplicities, knots = [degree + 1] + [degree] * (pieces - 1) + [degree + 1], [float(k) for k in range(pieces + 1)]
        else:
            multiplicities, knots = self._listed(curve, 'KnotMultiplicities'), self._listed(curve, 'Knots')
            spend(len(knots))
            if len(multiplicities) != len(knots) or len(knots) < 2:
                _refuse(f'it has an {kind} whose knot vector is not one: {len(knots)} knots and {len(multiplicities)} multiplicities')
            knots = [float(k) for k in knots]
            if not all(math.isfinite(k) for k in knots) or any(b <= a for a, b in zip(knots, knots[1:])):
                _refuse(f'it has an {kind} whose knot vector is not one: its knots do not increase')
            inner = multiplicities[1:-1]
            if any(type(n) is not int for n in multiplicities) or not all(1 <= n <= degree + 1 for n in (multiplicities[0], multiplicities[-1])) or not all(1 <= n <= degree for n in inner):
                _refuse(f'it has an {kind} whose knot vector is not one: multiplicities {list(multiplicities)} for degree {degree} (1 to {degree + 1} at the ends, 1 to {degree} between)')
            if sum(multiplicities) != len(listed) + degree + 1:
                _refuse(f'it has an {kind} whose knot vector is not one: its multiplicities add up to {sum(multiplicities)}, not {len(listed)} control points + degree {degree} + 1')
        weights = [1.0] * len(listed)
        if kind in ('IfcRationalBSplineCurveWithKnots', 'IfcRationalBezierCurve'):
            weights = self._listed(curve, 'WeightsData')
            if weights is None or len(weights) != len(listed):
                _refuse(f'it has an {kind} with {len(weights or ())} weights for {len(listed)} control points')
            if not all(math.isfinite(float(w)) and float(w) > 0 for w in weights):
                _refuse(f'it has an {kind} with a weight that is not positive; its control points bound it only when all are')
            weights = [float(w) for w in weights]
        points = [self.point(p) for p in listed]
        if any(p[2] for p in points):
            _refuse(f'it has an {kind} with a control point outside the plane of its profile')
        expanded = [k for k, n in zip(knots, multiplicities) for _ in range(n)]
        return (degree, expanded, [(w * p[0], w * p[1], w) for p, w in zip(points, weights)]), points

    def _trimmed_spline(self, curve, spend, chain):
        """The control points (local, metres) of the part of a spline (`_spline`) between the trims of an IfcTrimmedCurve,
        found by inserting its trim parameters as knots, and its trim points; the curve between its trims lies in their
        convex hull. A trim is a parameter of the curve (its knot values; not read on a Bezier curve, whose parameters
        tools do not agree on) or a point on it, found to TRIM_TOLERANCE of the size of its control points; a point and a
        parameter at the same end must agree. SenseAgreement FALSE draws it from Trim1 back to Trim2. Trims that meet,
        or a Trim1 past Trim2 in its sense on a closed curve (its ends within TRIM_TOLERANCE of that size; it goes on
        through its end), give the whole curve. Refused when a trim is off the curve or outside its domain, a trim point
        is on it more than once, or an open curve (its ends farther apart than that) is trimmed past its end."""
        basis = curve.BasisCurve
        kind = basis.is_a()
        form, whole = self._spline(basis, spend)
        degree, knots = form[0], form[1]
        lo, hi = knots[degree], knots[-degree - 1]
        if curve.SenseAgreement not in (True, False):
            _refuse(f'it has a trimmed {kind} whose SenseAgreement is {curve.SenseAgreement}')
        clamped = _spline_part(form, lo, hi)
        size = math.dist(*zip(*((min(c), max(c)) for c in zip(*whole))))
        near, slack = TRIM_TOLERANCE * size, TRIM_TOLERANCE * (hi - lo)
        ends, points = [], []
        for side in (curve.Trim1, curve.Trim2):
            side = list(side or ())
            spend(len(side))
            given = [t for t in side if t.is_a('IfcCartesianPoint')]
            values = [t for t in side if t.is_a('IfcParameterValue')]
            if not side or len(given) > 1 or len(values) > 1 or len(given) + len(values) != len(side):
                _refuse(f'it has an {kind} trimmed by {len(side)} entries at one end ({len(given)} points, {len(values)} parameters)')
            found = []
            for value in values:
                if kind in BEZIERS:
                    _refuse(f'it has an {kind} trimmed by a parameter, which is not read: tools do not agree on the parameters of a Bezier curve')
                t = float(value.wrappedValue)
                if not math.isfinite(t):
                    _refuse('it has a trim parameter that is not finite')
                if not lo - slack <= t <= hi + slack:
                    _refuse(f'it has an {kind} trimmed at parameter {t}, outside its domain {lo} to {hi}')
                found.append(min(max(t, lo), hi))
            for p in given:
                q = self.point(p)
                runs = []
                for a, b in (_locate(clamped, q, near, spend) if abs(q[2]) <= near else ()):
                    if runs and a <= runs[-1][1]:
                        runs[-1][1] = b
                    else:
                        runs.append([a, b])
                if not runs:
                    _refuse(f'it has a trim point off its {kind}')
                if len(runs) > 1:
                    _refuse(f'it has a trim point that is on its {kind} more than once')
                found.append(_nearest(clamped, q, *runs[0]))
                points.append(q)  # the point itself, too
            if len(found) == 2 and abs(found[0] - found[1]) > slack:
                _refuse(f'it has an {kind} whose point and parameter trims disagree')
            ends.append((min(found), max(found)))
        first, last = ends if curve.SenseAgreement else ends[::-1]
        if first[0] > last[1] and math.dist(_at(clamped, lo), _at(clamped, hi)) > near:
            _refuse(f'it has an open {kind} trimmed past its end: Trim1 comes after Trim2 in its sense, which only a closed curve goes on through')
        if first[1] < last[0]:
            parts = [_spline_part(form, first[0], last[1])]
            bound = [(x / w, y / w, 0.0) for x, y, w in parts[0][2]]
        else:
            parts = [_spline_part(form, a, b) for a, b in ((first[0], hi), (lo, last[1])) if a < b]
            bound = whole
        chain.extend(('spline', made) for made in parts)
        spend(len(bound) + len(points))
        return bound + points

    def _horizontal_cut(self, space, frame):
        """('top'|'bottom', world height) for an unbounded IfcHalfSpaceSolid on a horizontal IfcPlane, else None.
        AgreementFlag TRUE means the plane normal points away from the half-space material (IFC definition);
        DIFFERENCE removes that material, so material above the plane cuts the top and material below the base."""
        plane = space.BaseSurface
        if space.is_a() != 'IfcHalfSpaceSolid' or not plane.is_a('IfcPlane'):
            return None
        _, _, normal, point = _compose(frame, self.axis_placement(plane.Position))
        if abs(normal[0]) > 1e-9 or abs(normal[1]) > 1e-9:
            return None
        material_up = (normal[2] > 0) != bool(space.AgreementFlag)
        return ('top' if material_up else 'bottom'), point[2]

    def operator(self, op, what):
        """IfcCartesianTransformationOperator3D as a frame (IFC IfcBaseAxis); only rigid, unscaled maps are read.
        An Axis2 opposite to Axis3 x Axis1 gives a mirrored (left-handed) frame; it is accepted, since the frame's
        axes and origin are used directly and a mirrored extruded rectangle is still the same prism."""
        if op is None or not op.is_a('IfcCartesianTransformationOperator3D'):
            raise Unmappable(UNSUPPORTED_REPRESENTATION, f'{what} mapped item target is {op.is_a() if op else None}, not a 3D transformation operator')
        scales = [getattr(op, 'Scale', None), getattr(op, 'Scale2', None), getattr(op, 'Scale3', None)]
        if any(s is not None and abs(float(s) - 1) > 1e-12 for s in scales):
            raise Unmappable(UNSUPPORTED_REPRESENTATION, f'{what} mapped item is scaled ({scales}); only rigid maps are read')
        z = _unit(_ratios(op.Axis3) if op.Axis3 else (0.0, 0.0, 1.0), 'mapping Axis3')
        ref = _ratios(op.Axis1) if op.Axis1 else (1.0, 0.0, 0.0)
        d = _dot(ref, z)
        x = _unit((ref[0] - d * z[0], ref[1] - d * z[1], ref[2] - d * z[2]), 'mapping Axis1')
        y = _cross(z, x)
        if op.Axis2:
            v = _ratios(op.Axis2)
            dx, dz = _dot(v, x), _dot(v, z)
            y = _unit((v[0] - dx * x[0] - dz * z[0], v[1] - dx * x[1] - dz * z[1], v[2] - dx * x[2] - dz * z[2]), 'mapping Axis2')
        return (x, y, z, self.point(op.LocalOrigin))

    def curve_points(self, curve, what):
        """Vertices (metres, local 2D) of a straight-segment closed curve: IfcPolyline or IfcIndexedPolyCurve of lines."""
        if curve.is_a('IfcPolyline'):
            points = [self.point(p)[:2] for p in curve.Points]
        elif curve.is_a('IfcIndexedPolyCurve'):
            coords = [tuple(self.m(v) for v in c) for c in curve.Points.CoordList]
            if curve.Segments:
                order = []
                for segment in curve.Segments:
                    if not segment.is_a('IfcLineIndex'):
                        raise Unmappable(UNSUPPORTED_REPRESENTATION, f'{what} outline has a {segment.is_a()} segment; only straight lines are read')
                    indices = list(segment.wrappedValue)
                    if order and order[-1] != indices[0]:
                        raise Unmappable(UNSUPPORTED_REPRESENTATION, f'{what} outline segments do not connect (index {order[-1]} then {indices[0]})')
                    order.extend(indices if not order else indices[1:])
                if any(not 1 <= i <= len(coords) for i in order):
                    raise Unmappable(UNSUPPORTED_REPRESENTATION, f'{what} outline segment index is outside its point list')
                coords = [coords[i - 1] for i in order]
            points = [(c[0], c[1]) for c in coords]
        else:
            raise Unmappable(UNSUPPORTED_REPRESENTATION, f'{what} outline is {curve.is_a()}, not a straight polyline')
        cleaned = []
        for p in points:
            if not cleaned or math.hypot(p[0] - cleaned[-1][0], p[1] - cleaned[-1][1]) > TOLERANCE:
                cleaned.append(p)
        if len(cleaned) > 1 and math.hypot(cleaned[0][0] - cleaned[-1][0], cleaned[0][1] - cleaned[-1][1]) <= TOLERANCE:
            cleaned.pop()
        changed = True
        while changed and len(cleaned) >= 3:  # Drop collinear vertices so a rectangle with extra points is still one.
            changed = False
            for i in range(len(cleaned)):
                a, b, c = cleaned[i - 1], cleaned[i], cleaned[(i + 1) % len(cleaned)]
                u = _unit((b[0] - a[0], b[1] - a[1], 0.0), f'{what} outline edge')
                v = _unit((c[0] - b[0], c[1] - b[1], 0.0), f'{what} outline edge')
                if abs(u[0] * v[1] - u[1] * v[0]) <= 1e-9 and _dot(u, v) > 0:
                    del cleaned[i]
                    changed = True
                    break
        if len(cleaned) < 3:
            raise Unmappable(INVALID_GEOMETRY, f'{what} outline has fewer than three distinct vertices')
        return cleaned

    def _polygon_rectangle(self, points, what, approximate):
        """(local 2D frame centred on the rectangle, xdim, ydim) of a polygon; non-rectangles only when approximating."""
        n = len(points)
        edges = [_unit((points[(i + 1) % n][0] - points[i][0], points[(i + 1) % n][1] - points[i][1], 0.0), f'{what} outline edge') for i in range(n)]
        rectangular = n == 4 and all(abs(_dot(edges[i], edges[(i + 1) % 4])) <= 1e-9 for i in range(4))
        if rectangular:
            u = edges[0]
        elif approximate:
            longest = max(range(n), key=lambda i: (math.hypot(points[(i + 1) % n][0] - points[i][0], points[(i + 1) % n][1] - points[i][1]), -i))
            u = edges[longest]
        else:
            raise Unmappable(ROOM_NOT_RECTANGULAR if what == 'space' else UNSUPPORTED_REPRESENTATION, f'{what} outline is a {n}-vertex polygon, not a rectangle')
        v = (-u[1], u[0])
        along = [p[0] * u[0] + p[1] * u[1] for p in points]
        across = [p[0] * v[0] + p[1] * v[1] for p in points]
        if not rectangular:
            polygon, rectangle = abs(_area(points)), (max(along) - min(along)) * (max(across) - min(across))
            ratio = polygon / rectangle if rectangle > 0 else 0.0
            areas = f'polygon area {polygon:.6g} m2, bounding rectangle area {rectangle:.6g} m2, ratio {ratio:.6g}'
            if ratio < MIN_PROFILE_FILL:
                raise Unmappable(PROFILE_FILL_TOO_LOW, f'{what} profile is a {n}-vertex polygon whose bounding rectangle along its longest edge would be mostly empty ({areas}; at least {MIN_PROFILE_FILL} is approximated)')
            self.notes.append((PROFILE_BOUNDING_RECTANGLE, f'{what} profile is a {n}-vertex polygon, imported as its bounding rectangle along its longest edge ({areas})'))
        s, t = (min(along) + max(along)) / 2, (min(across) + max(across)) / 2
        centre = (s * u[0] + t * v[0], s * u[1] + t * v[1], 0.0)
        return ((u[0], u[1], 0.0), (v[0], v[1], 0.0), (0.0, 0.0, 1.0), centre), max(along) - min(along), max(across) - min(across)

    def _footprint(self, product, representation, what):
        """A FootPrint curve (no Body) read as a horizontal rectangle in the product placement; it has no height."""
        items = representation.Items
        if len(items) == 1 and items[0].is_a('IfcGeometricCurveSet') and len(items[0].Elements) == 1:
            items = items[0].Elements
        if len(items) != 1:
            raise Unmappable(UNSUPPORTED_REPRESENTATION, f'{what} FootPrint is not one closed curve')
        local, xdim, ydim = self._polygon_rectangle(self.curve_points(items[0], what), what, False)
        x, y, z, origin = _compose(self.placement(product.ObjectPlacement), local)
        if abs(z[0]) > 1e-9 or abs(z[1]) > 1e-9 or z[2] < 1 - 1e-9:
            raise Unmappable(UNSUPPORTED_REPRESENTATION, f'{what} FootPrint is not horizontal')
        return dict(x=x, y=y, origin=origin, xdim=xdim, ydim=ydim, depth=None)

    def axis(self, product):
        """Start and end (world, metres) of a 2-point IfcPolyline Axis representation, or None without one.
        The polyline may sit behind IfcMappedItem chains (a type's Axis map), read like mapped bodies."""
        shapes = product.Representation.Representations if product.Representation else ()
        axes = [r for r in shapes if r.RepresentationIdentifier == 'Axis']
        if not axes:
            return None
        if len(axes) != 1:
            raise Unmappable(UNSUPPORTED_REPRESENTATION, f'wall has {len(axes)} Axis representations')
        items, frame = axes[0].Items, self.placement(product.ObjectPlacement)
        for _ in range(17):
            if len(items) != 1 or not items[0].is_a('IfcMappedItem'):
                break
            frame, items = self._mapped(items[0], frame, 'wall Axis')
        if len(items) != 1 or items[0].is_a() != 'IfcPolyline' or len(items[0].Points) != 2:
            raise Unmappable(UNSUPPORTED_REPRESENTATION, 'wall Axis representation is not one straight 2-point IfcPolyline')
        return [_apply(frame, self.point(p)) for p in items[0].Points]

    def _mapped(self, item, frame, what):
        """(frame, items) one IfcMappedItem level down; rigid maps with an identity MappingOrigin only."""
        source = item.MappingSource
        target = self.operator(item.MappingTarget, what)
        origin = self.axis_placement(source.MappingOrigin)
        if any(abs(origin[i][j] - IDENTITY[i][j]) > 1e-12 for i in range(4) for j in range(3)):
            # ISO 10303-43 (mapped_item) places the map so its origin coincides with the target (target * origin^-1);
            # the IfcOpenShell 0.9.0.post1 kernel composes target * origin (observed in CI run 41736950234, P8-05).
            # The readings disagree, so a non-identity origin is refused instead of guessed.
            raise Unmappable(UNSUPPORTED_REPRESENTATION, f'{what} mapped item has a non-identity MappingOrigin, whose reading differs between ISO 10303-43 and common kernels')
        return _compose(frame, target), source.MappedRepresentation.Items

def _area(points):
    return sum(points[i - 1][0] * points[i][1] - points[i][0] * points[i - 1][1] for i in range(len(points))) / 2


def _refuse(detail):
    raise Unmappable(UNSUPPORTED_REPRESENTATION, detail)


def _arc(a, through, b):
    """(centre, radii, (one end, unit direction from the chord towards the arc)) of the circular arc from a to b through a
    third point, all in the plane z 0."""
    if a[2] or through[2] or b[2]:
        _refuse('it has an arc outside the plane of its profile')
    (px, py), (qx, qy) = [(p[0] - a[0], p[1] - a[1]) for p in (through, b)]
    p, q, turn = math.hypot(px, py), math.hypot(qx, qy), 2 * (px * qy - py * qx)
    shortest = min(p, q, math.hypot(qx - px, qy - py))
    x, y = ((qy * p * p - py * q * q) / turn, (px * q * q - qx * p * p) / turn) if turn else (math.inf, math.inf)
    radius = math.hypot(x, y)
    if not radius <= MAX_ARC_RADIUS * shortest:
        _refuse('it has an arc too flat, or through points too close together, to find its circle')
    side = (-qy / q, qx / q) if turn < 0 else (qy / q, -qx / q)
    return (a[0] + x, a[1] + y, 0.0), (radius, radius), (a, side)


def _chain_conic(chain, own, sizes, start, sweep, ellipse):
    """Add to the chain of `_crossings` the arc of a circle or an ellipse placed at `own` (in the plane of the profile)
    with radii `sizes`, anticlockwise from eccentric angle `start` over `sweep` radians (a whole curve from 0 over a
    full turn): ('arc', (centre, radius, x axis, y axis, start, sweep)) for a circle (P8-80), ('ellipse', (centre,
    (semi-axis 1, semi-axis 2), x axis, y axis, start, sweep)) for an ellipse (P8-82). Only when its axis is that of the
    profile, so it is drawn anticlockwise in it; a curve turned out of that plane (or over, its axis against the
    profile's) is not added."""
    if own[2][2] < 1 - 1e-12:
        return
    if ellipse:
        chain.append(('ellipse', (own[3][:2], tuple(sizes), own[0][:2], own[1][:2], start, sweep)))
    else:
        chain.append(('arc', (own[3][:2], sizes[0], own[0][:2], own[1][:2], start, sweep)))


def _arc_index_arc(points, centre, radius):
    """The arc of an IfcArcIndex from its first point through its second to its third, on the circle `_arc` found, as an
    arc of a circle in the chain of `_crossings` ('arc', `Reader._trimmed_conic`): anticlockwise from the angle of the
    first over the sweep to the third when the second lies on that side, else from the third to the first (P8-81)."""
    a, through, b = (math.atan2(p[1] - centre[1], p[0] - centre[0]) for p in points)
    sweep = (b - a) % math.tau
    if (through - a) % math.tau > sweep:
        a, sweep = b, (a - b) % math.tau
    return (centre[:2], radius, (1.0, 0.0), (0.0, 1.0), a, sweep)


def _spline_part(form, a, b):
    """The spline `form` (`Reader._spline`) over [a, b] within its domain, as a clamped spline of its own: a and b are
    inserted as knots (Boehm) up to its degree, and its control points are those whose basis functions are not 0 between
    them, the first and the last on the curve."""
    degree, knots, points = form
    for t in (a, b):
        while knots.count(t) < degree:
            share = [1.0 if knots[i + degree] <= t else 0.0 if knots[i] >= t else (t - knots[i]) / (knots[i + degree] - knots[i]) for i in range(len(points) + 1)]
            points = [points[i] if s == 1.0 else points[i - 1] if s == 0.0 else tuple((1 - s) * x + s * y for x, y in zip(points[i - 1], points[i])) for i, s in enumerate(share)]
            knots = sorted(knots + [t])
    chosen = [points[i] for i in range(len(points)) if knots[i] < b and knots[i + degree + 1] > a]
    return degree, [a] * (degree + 1) + [k for k in knots if a < k < b] + [b] * (degree + 1), chosen


def _flat(points):
    return [(x / w, y / w) for x, y, w in points]


def _halves(part):
    degree, knots, _ = part
    a, b = knots[degree], knots[-degree - 1]
    return _spline_part(part, a, (a + b) / 2), _spline_part(part, (a + b) / 2, b)


def _locate(part, q, near, spend, depth=0):
    """(a, b) parameter intervals, in order, of a clamped spline whose control points are within `near` of the point q
    and together within `near` of each other: where the curve passes q."""
    flat = _flat(part[2])
    lows, highs = [min(c) for c in zip(*flat)], [max(c) for c in zip(*flat)]
    if any(q[i] < lows[i] - near or q[i] > highs[i] + near for i in (0, 1)):
        return []
    if math.dist(lows, highs) <= near or depth >= 60:
        return [(part[1][part[0]], part[1][-part[0] - 1])]
    spend()
    return [found for half in _halves(part) for found in _locate(half, q, near, spend, depth + 1)]


def _at(part, t):
    """The point of a clamped spline at parameter t (de Boor)."""
    degree, knots, points = part
    span = max(j for j in range(degree, len(points)) if knots[j] <= t and knots[j] < knots[j + 1])
    d = list(points[span - degree:span + 1])
    for r in range(1, degree + 1):
        for j in range(degree, r - 1, -1):
            k = j + span - degree
            s = (t - knots[k]) / (knots[k + degree + 1 - r] - knots[k])
            d[j] = tuple((1 - s) * x + s * y for x, y in zip(d[j - 1], d[j]))
    return d[degree][0] / d[degree][2], d[degree][1] / d[degree][2]


def _nearest(part, q, a, b):
    """The parameter of the point of a clamped spline nearest q, around the interval [a, b] where it passes q."""
    lo, hi = part[1][part[0]], part[1][-part[0] - 1]
    a, b = max(lo, a - (b - a)), min(hi, b + (b - a))
    golden = (math.sqrt(5) - 1) / 2
    for _ in range(200):
        if b - a <= 1e-15 * max(1.0, abs(a), abs(b)):
            break
        x, y = b - golden * (b - a), a + golden * (b - a)
        if math.dist(_at(part, x), q[:2]) <= math.dist(_at(part, y), q[:2]):
            b = y
        else:
            a = x
    return (a + b) / 2


def _flatten(part, tolerance, spend, depth=0):
    """Segments within `tolerance` of a clamped spline, from its start to its end: halved until every control point is
    that near the chord, so the curve, in their convex hull, is too."""
    flat = _flat(part[2])
    if all(_off(p, flat[0], flat[-1]) <= tolerance for p in flat[1:-1]):
        return [(flat[0], flat[-1])]
    if depth >= 40:
        _refuse('it has a spline too winding to find whether it crosses its outline')
    spend()
    return [segment for half in _halves(part) for segment in _flatten(half, tolerance, spend, depth + 1)]


def _radii(arc):
    """(semi-axis 1, semi-axis 2) of an arc of a circle ('arc', one radius) or of an ellipse ('ellipse', two)."""
    return arc[1] if type(arc[1]) is tuple else (arc[1], arc[1])


def _arc_at(arc, t):
    """The point at (eccentric) angle t of an arc of a circle or an ellipse ('arc' or 'ellipse' in the chain of
    `_crossings`): the centre plus a cos t along its x axis and b sin t along its y axis."""
    (cx, cy), _, (xx, xy), (yx, yy), _, _ = arc
    a, b = _radii(arc)
    c, s = a * math.cos(t), b * math.sin(t)
    return cx + c * xx + s * yx, cy + c * xy + s * yy


def _arc_corners(arc):
    """The ends of an arc of a circle or an ellipse and its points farthest along the axes of the profile: its box is
    theirs."""
    start, sweep = arc[4], arc[5]
    a, b = _radii(arc)
    angles = [start, start + sweep]
    for e in (0, 1):
        towards = math.atan2(b * arc[3][e], a * arc[2][e])
        angles += [t for t in (towards, towards + math.pi) if (t - start) % math.tau <= sweep]
    return [_arc_at(arc, t) for t in angles]


def _arc_chords(arc, tolerance, spend):
    """Points along an arc of a circle from its start to its end, its ends included, whose chords stay within
    `tolerance` of it: each spans at most 4 asin(sqrt(tolerance / (2 r))) (its sagitta r (1 - cos(half of it)) is then
    at most `tolerance`) and never more than a right angle; each chord is charged as a part (P8-80). An arc of an
    ellipse is cut the same way in its eccentric angle with r its larger semi-axis (P8-82): it is the arc of the unit
    circle over the same angles mapped by the linear map (cos t, sin t) -> a cos t x + b sin t y, which moves no
    point farther from another than max(a, b) times, so each point of the arc stays within max(a, b) (1 - cos(half of
    the step)) of the image of the nearest point of the chord of the circle, a point of its own chord."""
    radius, sweep = max(_radii(arc)), arc[5]
    step = min(math.pi / 2, 4 * math.asin(min(1.0, math.sqrt(tolerance / (2 * radius)))))
    count = max(1, math.ceil(sweep / step)) if step > 0 else 1
    spend(count)
    return [_arc_at(arc, arc[4] + sweep * i / count) for i in range(count + 1)]


def _off(p, a, b):
    """Distance from p to the segment ab."""
    d = (b[0] - a[0], b[1] - a[1])
    length = d[0] * d[0] + d[1] * d[1]
    s = min(1.0, max(0.0, ((p[0] - a[0]) * d[0] + (p[1] - a[1]) * d[1]) / length)) if length else 0.0
    return math.hypot(p[0] - a[0] - s * d[0], p[1] - a[1] - s * d[1])


def _closing_join(start, end, kept, count):
    """Where the angle of the join closing a polyline, whose start and end are apart, is read when its last vertex went
    onto the start, `kept` of its `count` vertices left: at that end, as any other join is read at the end before it,
    from its neighbours as drawn, when only that vertex went (from the start, the last segment moved onto it, short at
    the end of a flattened spline, would set it; P8-26); None, at the start, when a piece of no length or a stub onto
    the start went too (P8-25)."""
    return end if kept == count - 1 else None


def _crossings(chain, spend):
    """Refused when two segments of an outline cross: a spline crosses itself or another segment, or a straight segment
    crosses another straight segment (P8-33; since P8-78 also in an outline without a spline, whose straight segments
    are read by the same rules, and whose detail says so; an outline only of circles and ellipses out of the plane of
    the profile has nothing here). Since P8-80 an arc of a trimmed circle is read too (an IfcArcIndex arc since P8-81; an arc of a
    trimmed ellipse, 'ellipse', and a whole circle or ellipse, as an arc over its whole turn, since P8-82): flattened into chords
    within half of CROSSING_TOLERANCE of the size (`_arc_chords`, each charged as a part; an ellipse in its eccentric
    angle), its box (`_arc_corners`) in that size, and read as the flattened segments of a spline are; a crossing at one
    of its chords is refused as an arc of a circle (or of an ellipse, named first) crossing a straight segment, a spline
    or another arc. The detail says when a curve of it says it intersects itself ('says' in `chain`). Its pieces are
    joined end to end into polylines where their ends are within END_TOLERANCE of the size of the outline (the diagonal
    of the box of its points and control points), the start of each moved onto the end before it; each spline is
    flattened within half of CROSSING_TOLERANCE of that size. A pair of segments crosses when each has its ends on both
    sides of the other; where an end of one lies on the other (to 1e-9 of the size), the
    polyline crosses there when it leaves the other on both sides: by its vertices before and after that point, past
    those on the other's line, when it only touches it there; where they run along each other (from a vertex of both
    too), when the four directions in which they leave the whole stretch they share, turns back and corners included,
    alternate round it (`beyond`, P8-29: not past the corners of the other, not cut at a turn back); at a vertex of
    both sharing no stretch, when their directions out of it alternate around it. Ends that meet, touching, running
    along and anything near a join that is not exact (`allowance`) are not crossing. A join's allowance is read from the
    angle between its neighbours, found by walking past the vertices on it and the straight segments near it; a closing
    join is read at the end of its last piece when only its last vertex went onto the start (`_closing_join`), and is
    then excused around both ends of its gap with that allowance, at the start otherwise. So curves farther apart than
    CROSSING_TOLERANCE are never taken as crossing, and a crossing shallower than it may pass. Straight segments are
    checked against each other as any other pair (they were not before P8-33, so an outline whose only crossing was
    between two of them passed); a dense straight polyline beside a small spline so spends about 40 % more parts here
    and may be refused for its work (P8-34: an arc of 3600 vertices beside a 1 m arch, 5202 parts here, 3684 before).
    Each stretch is read once and its verdict given to every meeting found in it, each
    excused only within an allowance. Pairs are found through a tree of boxes over the segments in their order, every 16
    boxes or pairs compared, vertices walked past to read the angle of a join (P8-26), vertices walked past to the side
    of a touch (P8-27) and the parts and points of a shared stretch looked at (`beyond`, P8-29) charged as a part.
    A straight outline spends the same: a closed ring of n straight segments about 1.4 n parts here (3000: 4179, 4000:
    5789; P8-78), on top of about n for its points, so the densest such ring read is about 3390 points, not 8190.
    Whatever SelfIntersect says: TRUE is refused before (`_outline`, `_spline`) only for a spline that says it, or that
    is a segment of a composite curve, at any depth, that says it; any other curve that says it (a composite curve
    without a spline in it, or an IfcIndexedPolyCurve, also beside a spline in a composite curve that does not say it)
    is refused here only where the outline does cross, and the detail says what it said."""
    if not any(kind == 'line' or kind == 'spline' or kind in CONICS for kind, _ in chain):
        return  # only curves out of the plane of the profile
    says = any(kind == 'says' for kind, _ in chain)
    chain = [(kind, part) for kind, part in chain if kind != 'says']
    spline = any(kind == 'spline' for kind, _ in chain)
    corners = [p[:2] for kind, part in chain for p in (part if kind == 'line' else _arc_corners(part) if kind in CONICS else _flat(part[2]))]
    if not corners:
        return  # straight lines without points
    size = math.dist(*zip(*((min(c), max(c)) for c in zip(*corners))))
    tolerance, eps, join = CROSSING_TOLERANCE * size, 1e-9 * size, END_TOLERANCE * size
    # [line, index of its vertex, how far apart the ends were, where its angle is read from (None: that vertex)] where
    # pieces were joined though their ends are apart
    gaps = []

    def near(a, b, within=eps):
        return math.dist(a, b) <= within

    def extend(line, points, curved):
        """`points` after `line`, their first moved onto its end."""
        if not near(points[0], line[0][-1]):
            gaps.append([line, len(line[0]) - 1, math.dist(points[0], line[0][-1]), None])
        for q in points[1:]:
            if not near(q, line[0][-1]):
                line[0].append(q)
                line[1].append(curved)

    def renumber(line, moved, into=None):
        """Gaps noted at vertices of `line` now at moved[index] (of `into`)."""
        for noted in gaps:
            if noted[0] is line:
                noted[0], noted[1] = into or line, moved(noted[1])

    lines = []  # [points, curved flag of the segment after each point, pieces joined, closed]
    for kind, part in chain:
        if kind == 'line':
            points, curved = [p[:2] for p in part], False
        elif kind in CONICS:
            points, curved = _arc_chords(part, tolerance / 2, spend), kind
        else:
            flat = _flatten(part, tolerance / 2, spend)
            points, curved = [flat[0][0]] + [q for _, q in flat], 'spline'
        if lines:
            line = lines[-1]
            end = line[0][-1]
            if line[2] == 1 and not (near(end, points[0], join) or near(end, points[-1], join)) and (near(line[0][0], points[0], join) or near(line[0][0], points[-1], join)):
                line[0].reverse()
                line[1].reverse()
                renumber(line, lambda i, n=len(line[0]): n - 1 - i)
                end = line[0][-1]
            if math.dist(end, points[-1]) < math.dist(end, points[0]) and near(end, points[-1], join):
                points = points[::-1]
            if near(end, points[0], join):
                extend(line, points, curved)
                line[2] += 1
                continue
        line = [[points[0]], [], 1, False]
        extend(line, points, curved)
        lines.append(line)
    if len(lines) > 1 and near(lines[-1][0][-1], lines[0][0][0], join):
        last, first = lines.pop(), lines[0]
        if not near(first[0][0], last[0][-1]):
            gaps.append([last, len(last[0]) - 1, math.dist(first[0][0], last[0][-1]), None])
        # The start of the first moved onto the last end, as at any join, and so any vertex of it on that end: a stub of
        # the first back onto the last end leaves no segment of no length (P8-26).
        moved = [len(last[0]) - 1]
        for q, curved in zip(first[0][1:], first[1]):
            if not near(q, last[0][-1]):
                last[0].append(q)
                last[1].append(curved)
            moved.append(len(last[0]) - 1)
        renumber(first, moved.__getitem__, last)
        last[2] += first[2]
        lines[0] = last
    for line in lines:
        if len(line[0]) > 2 and near(line[0][0], line[0][-1], join):
            start, end, count = line[0][0], line[0][-1], len(line[0])
            line[0].pop()  # the last segment ends at the first point
            # A last piece of no length, or one onto the start, off the end before it leaves that end on the start: it
            # goes too, so no segment has no length (P8-25).
            while len(line[0]) > 3 and near(start, line[0][-1]):
                line[0].pop()
                line[1].pop()
            renumber(line, lambda i, kept=len(line[0]): i if i < kept else 0)
            if not near(start, end):
                gaps.append([line, 0, math.dist(start, end), _closing_join(start, end, len(line[0]), count)])
            line[3] = True

    def step(line, i, way):
        n = len(line[0])
        i += way
        if 0 <= i < n:
            return i
        return i % n if line[3] else None

    def side(a, b, p):
        return ((b[0] - a[0]) * (p[1] - a[1]) - (b[1] - a[1]) * (p[0] - a[0])) / math.dist(a, b)

    def segment(line, j):
        return line[0][j], line[0][(j + 1) % len(line[0])]

    def direction(p, q):
        return math.atan2(q[1] - p[1], q[0] - p[0])

    def real(line, j):
        """Segment j of `line` (counted on round a closed one), None past the ends of an open one."""
        count = len(line[1])
        return j % count if line[3] else j if 0 <= j < count else None

    def fraction(a, b, y):
        return ((y[0] - a[0]) * (b[0] - a[0]) + (y[1] - a[1]) * (b[1] - a[1])) / math.dist(a, b) ** 2

    def overlap(line, j, other, m):
        """The part of segment j of `line` that runs along segment m of `other` (longer than 1e-9 of the size), as
        [(point, its fraction along j, along m)] at both its ends, or None."""
        if line is other and j == m:
            return None
        p, q = segment(line, j)
        c, d = segment(other, m)
        if math.dist(p, q) <= eps or math.dist(c, d) <= eps or abs(side(p, q, c)) > eps or abs(side(p, q, d)) > eps:
            return None
        lo, hi = sorted((fraction(p, q, c), fraction(p, q, d)))
        lo, hi = max(0.0, lo), min(1.0, hi)
        if (hi - lo) * math.dist(p, q) <= eps:
            return None
        ends = [(p[0] + u * (q[0] - p[0]), p[1] + u * (q[1] - p[1])) for u in (lo, hi)]
        return [(y, u, min(1.0, max(0.0, fraction(c, d, y)))) for y, u in zip(ends, (lo, hi))]

    def leaving(line, v, y, way):
        """The direction in which `line` leaves y at its vertex v, `way` along it (None: it ends there)."""
        for _ in range(len(line[0])):
            v = step(line, v, way)
            if v is None:
                return None
            if not near(line[0][v], y):
                return direction(y, line[0][v])
        return None

    judged = {}  # (line, segment, other, segment) of a part of a stretch already read -> whether they cross there

    def beyond(line, i, other, ks):
        """Whether `line` crosses `other` through the stretch they share at vertex i of `line`, on segments ks of
        `other` (P8-29); None when they share none there. The stretch is every part of a segment of one that runs along
        a segment of the other, found from there through the next segments of both where those parts meet at their ends
        (so either may turn back or round a corner along it, P8-27 walked only the line of segment ks), and each leaves
        it at its first and last part: the stretch is shrunk to a point and they cross when the four directions in which
        they leave it alternate round it, read by walking round it. Not crossing when one of them ends in it, it goes
        round a whole loop or folds onto itself (a polyline turning back along itself is not taken as crossing itself).
        A direction out of it along a part of it or along another of those directions (it goes on along another stretch)
        is read turned a hair either way; crossing, as doubtful, when the order depends on that, when the stretch closes
        a loop or two of its parts leave a point the same way. Each stretch is read once, from the first meeting in it.
        Every part tried, every step of the walk and every point of the stretch looked at for each part is charged like
        a pair of segments compared (P8-27), so long runs along a spline are still refused for their work."""
        pieces, tried, queue = {}, set(), []
        known = [judged.get((id(line), real(line, ju), id(other), real(other, mu))) for ju in (i - 1, i) for mu in ks
                 if real(line, ju) is not None and real(other, mu) is not None]
        if any(verdict is not None for verdict in known):
            return next(verdict for verdict in known if verdict is not None)

        def visit(ju, mu, frm=None):
            j, m = real(line, ju), real(other, mu)
            if j is None or m is None or (j, m) in tried:
                return
            ends = overlap(line, j, other, m)
            charge()
            if ends is None:
                tried.add((j, m))
                return
            if frm is not None:  # joined to the part it was found from where they meet at the vertex between
                joined = [y for y, _, _ in ends if any(near(y, z) for z, _, _ in pieces[frm][1])]
                # The vertex of `line` between segment ju and the segment frm[0] the part was found from (they are next
                # to each other: the later one starts there), None when both parts are on the same segment of `line`;
                # the same for `other`. The two parts must meet at an end on those vertices, so the stretch is followed
                # only where both polylines pass from one segment to the next together.
                line_corner = None if ju == frm[0] else line[0][(max(ju, frm[0])) % len(line[0])]
                other_corner = None if mu == frm[1] else other[0][(max(mu, frm[1])) % len(other[0])]
                if not any((line_corner is None or near(y, line_corner)) and (other_corner is None or near(y, other_corner))
                           for y in joined):
                    return
            tried.add((j, m))
            pieces[(ju, mu)] = (ju, mu), ends
            queue.append((ju, mu))

        for ju in (i - 1, i):
            for mu in ks:
                if real(line, ju) is not None and real(other, mu) is not None:
                    ends = overlap(line, real(line, ju), other, real(other, mu))
                    if ends and any(near(y, line[0][i]) for y, _, _ in ends):
                        visit(ju, mu)
        if not pieces:
            return None
        while queue:
            ju, mu = queue.pop()
            for dj in (-1, 0, 1):
                for dm in (-1, 0, 1):
                    if dj or dm:
                        visit(ju + dj, mu + dm, (ju, mu))
        verdict = read(line, other, pieces)
        for ju, mu in pieces:
            judged[(id(line), real(line, ju), id(other), real(other, mu))] = verdict
            judged[(id(other), real(other, mu), id(line), real(line, ju))] = verdict
        return verdict

    def read(line, other, pieces):
        """Whether `line` and `other` cross through the stretch made of `pieces` ((segment of `line`, of `other`),
        counted on round closed ones -> [(point, fraction along the first, along the second)] at both ends)."""
        ends = [(y, ju + u, mu + w, ju, mu, u, w) for (ju, mu), found in pieces.values() for y, u, w in found]
        count = len(line[1])
        if line is other and any(min((s - t) % count, -(s - t) % count) <= 1e-9 for _, s, t, *_ in ends):
            return False  # a polyline turning back along itself: it folds, it does not cross itself
        rays = []
        for which, polyline, at, piece, frac in (('line', line, 1, 3, 5), ('other', other, 2, 4, 6)):
            lowest, highest = min(ends, key=lambda e: e[at]), max(ends, key=lambda e: e[at])
            if polyline[3] and highest[at] - lowest[at] >= len(polyline[1]) - 1e-9:
                return False  # a whole loop is shared
            for end, way in ((lowest, -1), (highest, 1)):
                y, v = end[0], end[piece] + (0 if way == -1 else 1)
                v %= len(polyline[0])
                out = leaving(polyline, v, y, way) if near(y, polyline[0][v]) else direction(y, polyline[0][v])
                if out is None:
                    return False  # it ends in the stretch
                rays.append((y, out, which))
        nodes, cells = [], {}

        def node(y):
            """The number of the point of the stretch within 1e-9 of the size of y, found among those in the cells
            of a grid next to it."""
            cell = (math.floor(y[0] / (2 * eps)), math.floor(y[1] / (2 * eps)))
            for dx in (-1, 0, 1):
                for dy in (-1, 0, 1):
                    for number in cells.get((cell[0] + dx, cell[1] + dy), ()):
                        if near(y, nodes[number]):
                            return number
            nodes.append(y)
            cells.setdefault(cell, []).append(len(nodes) - 1)
            return len(nodes) - 1

        for y, *_ in ends:
            node(y)
        edges = set()
        for _, found in pieces.values():
            y, z = found[0][0], found[1][0]
            on = sorted((math.dist(y, w), n) for n, w in enumerate(nodes) if _off(w, y, z) <= eps)
            edges |= {tuple(sorted((a, b))) for (_, a), (_, b) in zip(on, on[1:]) if a != b}
            # Every point of the stretch looked at for each part: a run of n vertices along a straight part of a
            # spline costs about n * n / 16 parts of the 8192 an opening may have. Given to `_crossings` alone, the
            # P8-29 run spends about 980 parts through 100 vertices, 10800 through 400 (only about 1.3 times the
            # limit), 16700 through 500 and 23700 through 600 (about 2.9 times; P8-31 pins 600 refused for its work).
            charge(len(nodes))
        if len(edges) != len(nodes) - 1:
            return True  # the stretch closes a loop: doubtful
        joins = [[] for _ in nodes]
        for a, b in edges:
            joins[a].append((direction(nodes[a], nodes[b]), b))
            joins[b].append((direction(nodes[b], nodes[a]), a))
        for items in joins:
            items.sort(key=lambda item: item[0])
            if any(abs(t - u) <= 1e-9 for (t, _), (u, _) in zip(items, items[1:] + [(items[0][0] + math.tau, 0)])):
                return True  # two parts of the stretch out of one point the same way: doubtful
        rays = [(node(y), out, which) for y, out, which in rays]

        def same(t, u):
            return abs((t - u + math.pi) % math.tau - math.pi) <= 1e-9

        # A direction out of the stretch along a part of it or along another goes on along it (it shares that part
        # with another stretch): it is read on either side of it, and the order must not depend on which.
        tied = [number for number, (at, out, _) in enumerate(rays)
                if any(same(out, t) for t, _ in joins[at])
                or any(another != number and at == there and same(out, u)
                       for another, (there, u, _) in enumerate(rays))]
        results = set()
        for turned in itertools.product((-1e-6, 1e-6), repeat=len(tied)):
            moved = list(rays)
            for number, by in zip(tied, turned):
                at, out, which = rays[number]
                moved[number] = (at, out + by, which)
            results.add(alternate(joins, moved))
            if len(results) > 1:
                return True  # it depends on that side: doubtful
        return results.pop()

    def alternate(joins, rays):
        """Whether the four directions out of the stretch (`rays`: where, which way, whose) alternate round it: read
        walking round it, the parts of the stretch out of each point (`joins`) and those directions in turn."""
        around = [list(items) for items in joins]
        for at, out, which in rays:
            around[at].append((out, which))
        for items in around:
            items.sort(key=lambda item: item[0])
        here = rays[0][0]
        index = around[here].index((rays[0][1], rays[0][2]))
        seen = []
        for _ in range(4 * sum(len(items) for items in around) + 8):
            index = (index + 1) % len(around[here])
            charge()
            _, to = around[here][index]
            if isinstance(to, str):
                seen.append(to)
                if len(seen) == 4:
                    break
                continue
            back = next(n for n, (t, w) in enumerate(around[to]) if w == here)
            here, index = to, back
        # Two labels only ('line', 'other'), two rays each: they alternate when each differs from the next one met,
        # line, other, line, other or the other way round (round the stretch the fourth is next to the first too).
        return len(seen) == 4 and all(seen[k] != seen[k + 1] for k in range(3))

    def touching(line, i, way, a, b):
        """The side of the line ab of the first vertex from i, `way` along `line`, that is not on it (0: none), each
        vertex walked past charged (P8-27)."""
        for _ in range(len(line[0])):
            i = step(line, i, way)
            if i is None:
                return 0
            charge()
            off = side(a, b, line[0][i])
            if abs(off) > eps:
                return 1 if off > 0 else -1
        return 0

    def turns(line, i):
        ends = [step(line, i, way) for way in (-1, 1)]
        x = line[0][i]
        return None if None in ends else [math.atan2(line[0][k][1] - x[1], line[0][k][0] - x[0]) for k in ends]

    def crosses(line, i, other, k):
        """Whether `line` crosses `other` at its vertex i, which lies on segment k of `other`."""
        a, b = segment(other, k)
        x = line[0][i]
        if near(x, a) or near(x, b):  # a vertex of both
            v = k if near(x, a) else k + 1
            shared = beyond(line, i, other, [v - 1, v])
            if shared is not None:
                return shared
            # no stretch shared there: their directions out of it must alternate
            mine, theirs = turns(line, i), turns(other, v % len(other[0]))
            if mine is None or theirs is None:
                return False
            around = sorted([(t, 0) for t in mine] + [(t, 1) for t in theirs])
            if any(abs(t - u) <= 1e-12 for (t, _), (u, _) in zip(around, around[1:] + [(around[0][0] + math.tau, 0)])):
                return False
            return [w for _, w in around] in ([0, 1, 0, 1], [1, 0, 1, 0])
        shared = beyond(line, i, other, [k])
        if shared is not None:
            return shared
        # it only touches `other` at x: its vertices before and after it, past any on the line of segment k, are on
        # both sides of it
        return touching(line, i, -1, a, b) * touching(line, i, 1, a, b) < 0

    def meeting(number, other):
        """Where segments `number` and `other` cross, or None."""
        (line, j), (them, k) = segments[number], segments[other]
        if line is them:
            n = len(line[1]) if line[3] else None
            if abs(j - k) <= 1 or (n and (j - k) % n in (1, n - 1)):
                return None
        p, q = segment(line, j)
        c, d = segment(them, k)
        x, y, u, v = side(p, q, c), side(p, q, d), side(c, d, p), side(c, d, q)
        if min(abs(x), abs(y), abs(u), abs(v)) > eps and x * y < 0 and u * v < 0:
            return c[0] + x / (x - y) * (d[0] - c[0]), c[1] + x / (x - y) * (d[1] - c[1])
        for mine, i, off, theirs, at in ((line, j, u, them, k), (line, (j + 1) % len(line[0]), v, them, k), (them, k, x, line, j), (them, (k + 1) % len(them[0]), y, line, j)):
            a, b = segment(theirs, at)
            point = mine[0][i]
            along = ((point[0] - a[0]) * (b[0] - a[0]) + (point[1] - a[1]) * (b[1] - a[1])) / math.dist(a, b)
            if abs(off) <= eps and -eps <= along <= math.dist(a, b) + eps and crosses(mine, i, theirs, at):
                return point
        return None

    work = [0]

    def charge(count=1):
        work[0] += count
        while work[0] >= 16:
            work[0] -= 16
            spend()

    def allowance(line, i, gap, at):
        """How near a join, at vertex i of `line` or at `at` if given, whose ends were `gap` apart a crossing passes:
        moving an end that far can make one only where the pieces come within it of each other. Pieces that leave the
        join at an angle a are within gap + CROSSING_TOLERANCE (for the flattening) of each other up to that over sin a
        from it, an angle past a right one taken as a right one; never more than END_TOLERANCE of the size. A join with
        no segment on one side (only an open outline that starts or ends with a piece of no length has one) has no angle
        and nothing to fold onto: it gets the gap allowance, as at a right angle (P8-24; it had the cap before). The angle is that of the flattened
        segments next to the join, so a spline that curves back towards it gets no more for that. Straight segments are
        passed while they stay within gap + CROSSING_TOLERANCE of the join, where the pieces are anyway, and any vertex
        on it: a piece of no length or a straight stub that short, left in the join, does not set its angle, and a
        vertex on the join is never taken as a direction (P8-25). Every vertex walked past is charged like a pair of
        segments compared, so vertices packed near many joins cannot make the walks long (P8-26)."""
        point, out = line[0][i] if at is None else at, []
        for way in (-1, 1):
            j = i
            while True:
                k = step(line, j, way)
                if k is None or k == i:
                    break
                charge()
                away = math.dist(line[0][k], point)
                if away > eps and (line[1][j if way == 1 else k] or away > gap + tolerance):
                    break
                j = k
            if k is None or k == i:
                out = None
                break
            out.append(math.atan2(line[0][k][1] - point[1], line[0][k][0] - point[0]))
        if out is None:
            return min(join, gap + tolerance)
        angle = abs(out[0] - out[1]) % math.tau
        reach = math.sin(min(angle, math.tau - angle, math.pi / 2))
        return min(join, (gap + tolerance) / reach) if reach > 0 else join

    # A join read at the end of its last piece is near both its ends: the start, where its last segment was moved, and
    # that end, where the pieces are as drawn (P8-26). Both get the allowance read at that end.
    excused = [(point, radius) for line, i, gap, at in gaps for radius in [allowance(line, i, gap, at)] for point in [line[0][i]] + ([] if at is None else [at])]
    segments = [(line, j) for line in lines for j in range(len(line[1]))]
    spend(len(segments))

    def tree(lo, hi):
        """(box, first, past the last, halves or None) over segments lo:hi."""
        if hi - lo <= 4:
            ends = [p for line, j in segments[lo:hi] for p in segment(line, j)]
            box = (min(p[0] for p in ends) - eps, min(p[1] for p in ends) - eps, max(p[0] for p in ends) + eps, max(p[1] for p in ends) + eps)
            return box, lo, hi, None
        halves = tree(lo, (lo + hi) // 2), tree((lo + hi) // 2, hi)
        box = tuple(f(halves[0][0][i], halves[1][0][i]) for i, f in enumerate((min, min, max, max)))
        return box, lo, hi, halves

    stack = [(tree(0, len(segments)),) * 2] if segments else []
    while stack:
        a, b = stack.pop()
        charge()
        if a[0][0] > b[0][2] or b[0][0] > a[0][2] or a[0][1] > b[0][3] or b[0][1] > a[0][3]:
            continue
        if a[3] is None and b[3] is None:
            pairs = [(i, j) for i in range(a[1], a[2]) for j in range(b[1], b[2]) if a is not b or i < j]
            charge(len(pairs))
            for i, j in pairs:
                where = meeting(i, j)
                if where and not any(near(where, point, radius) for point, radius in excused):
                    curved = [segments[n][0][1][segments[n][1]] for n in (i, j)]
                    if any(c in CONICS for c in curved):
                        conic = 'ellipse' if 'ellipse' in curved else 'arc'  # an arc of an ellipse named first
                        other = curved[1] if curved[0] == conic else curved[0]
                        said = (f'whose {CONICS[conic]} crosses another {CONICS[conic]}' if other == conic
                                else f'whose {CONICS[conic]} crosses an {CONICS[other]}' if other in CONICS
                                else f'whose spline crosses an {CONICS[conic]}' if other == 'spline'
                                else f'whose {CONICS[conic]} crosses a straight segment')
                    else:
                        said = ('whose spline crosses itself or another spline' if all(curved) else 'whose spline crosses another segment' if any(curved)
                                else 'with a spline in which a straight segment crosses another segment' if spline
                                else 'in which a straight segment crosses another segment')
                    told = ('; it says it intersects itself (SelfIntersect TRUE), which the outline of a profile may not' if says
                            else ', though it does not say it intersects itself')
                    _refuse(f'it has an outline {said} near ({where[0]:.6g}, {where[1]:.6g}) m of its profile{told}')
        elif a is b:
            stack += [(a[3][0], a[3][0]), (a[3][0], a[3][1]), (a[3][1], a[3][1])]
        elif b[3] is None or (a[3] is not None and a[2] - a[1] >= b[2] - b[1]):
            stack += [(a[3][0], b), (a[3][1], b)]
        else:
            stack += [(a, b[3][0]), (a, b[3][1])]


def _upright_box(points, faces, openings=()):
    """(unit direction of the longer plan side, (longer side, shorter side, height), centre) of a mesh that is exactly
    the surface of a box with two horizontal faces, every vertex within TOLERANCE of it; anything else is refused.
    With `openings` (the eight corners of each) the surface is that of the box minus all of them, each a hole or a
    notch through the shorter side.

    It is that surface when its faces lie on it and, all turned to look outwards, use every edge once in each
    direction: such a closed skin covers every point of a connected surface equally often, and the total area says
    that is once. Runs in time linear in the number of face corners, times the number of openings."""
    rings, uses = [], {}
    for loops in faces:
        if len(loops) > 1 and not openings:
            _refuse('it has a face with a hole; a box has none')
        rings.append([])
        for loop in loops:
            ring = [v for i, v in enumerate(loop) if v != loop[i - 1]]
            if len(ring) < 3 or len(set(ring)) != len(ring):
                _refuse('it has a face with fewer than three distinct vertices, or through the same vertex twice')
            rings[-1].append(ring)
            for i, v in enumerate(ring):
                edge = min(ring[i - 1], v), max(ring[i - 1], v)
                uses[edge] = uses.get(edge, 0) + 1
    loose = sum(1 for n in uses.values() if n != 2)
    if loose or not rings:
        _refuse(f'it is not one closed shell ({loose} of its {len(uses)} edges are not shared by exactly two faces)')

    # The point farthest from any point of a box is a corner, and the farthest from that is the opposite one; a third
    # corner is the farthest from the line between both. All in plan; what follows checks every vertex against it.
    def farthest(p):
        return max(points, key=lambda q: math.hypot(q[0] - p[0], q[1] - p[1]))

    a = farthest(points[0])
    c = farthest(a)
    b = max(points, key=lambda q: abs((c[0] - a[0]) * (q[1] - a[1]) - (c[1] - a[1]) * (q[0] - a[0])))
    short, long = sorted(((b[0] - a[0], b[1] - a[1]), (c[0] - b[0], c[1] - b[1])), key=lambda side: math.hypot(*side))
    low, high = min(p[2] for p in points), max(p[2] for p in points)
    length = math.hypot(*long)
    if length <= 2 * TOLERANCE:
        _refuse('it has no volume')
    u = (long[0] / length, long[1] / length, 0.0)
    size = (length, abs(short[1] * u[0] - short[0] * u[1]), high - low)
    if min(size) <= 2 * TOLERANCE:
        _refuse('it has no volume')
    centre = ((a[0] + c[0]) / 2, (a[1] + c[1]) / 2, (low + high) / 2)
    half = tuple(v / 2 for v in size)

    def local(p):
        """Box coordinates from its centre."""
        x, y, z = p[0] - centre[0], p[1] - centre[1], p[2] - centre[2]
        return [x * u[0] + y * u[1], y * u[0] - x * u[1], z]

    placed = []
    for p in points:
        at = local(p)
        for axis in range(3):
            if abs(at[axis]) > half[axis] + TOLERANCE:
                _refuse('it is not a rectangular box with two horizontal faces (a vertex lies outside the box of its corners)')
            if abs(at[axis]) >= half[axis] - TOLERANCE:
                at[axis] = math.copysign(half[axis], at[axis])
        placed.append(at)

    holes = _holes([[local(p) for p in corners] for corners in openings], half)
    sides = _sides(half, holes)
    directed, covered = set(), 0.0
    for face in rings:
        used = [placed[v] for ring in face for v in ring]
        side = next((s for s in sides if all(lo - TOLERANCE <= p[axis] <= hi + TOLERANCE for p in used for axis, (lo, hi) in enumerate(s[2]))), None)
        if side is None:
            _refuse('a face lies neither on a side of its box nor on a side of one of the openings' if holes
                    else 'it is not a rectangular box with two horizontal faces (a face does not lie on one side of it)')
        axis, outwards, _ = side
        measured = [_ring_area(placed, ring, axis) for ring in face]
        outer = max(range(len(face)), key=lambda i: abs(measured[i][0]))  # the other rings are holes in it
        total, noise, turned = 0.0, 0.0, []
        for i, (ring, (area, perimeter)) in enumerate(zip(face, measured)):
            noise += TOLERANCE * perimeter / 2
            total += abs(area) if i == outer else -abs(area)
            if abs(area) <= TOLERANCE * perimeter / 2:
                _refuse('it has a face with no area')
            same = (area > 0) == (outwards == (i == outer))
            turned += [(ring[j - 1], v) if same else (v, ring[j - 1]) for j, v in enumerate(ring)]
        if total <= noise:
            _refuse('it has a face with no area')
        if axis == 1 and any(_covers(placed, turned, hole) for hole in holes):
            _refuse('a face covers one of the openings, which is not cut through there')
        if not directed.isdisjoint(turned):
            _refuse('its faces overlap')
        directed.update(turned)
        covered += total
    surface = 2 * size[0] * size[2] - 2 * sum((s1 - s0) * (h1 - h0) for (s0, s1), (h0, h1) in holes)
    surface += sum(size[1] * max(hi - lo for lo, hi in (ranges[0], ranges[2])) for axis, _, ranges in sides if axis != 1)
    if covered > 1.5 * surface:
        _refuse('its faces overlap')
    return u, size, centre


def _ring_area(placed, ring, axis):
    """(signed area seen against `axis`, perimeter) of a ring of indices into `placed`."""
    j, k = (axis + 1) % 3, (axis + 2) % 3
    origin, area, perimeter = placed[ring[0]], 0.0, 0.0
    for i, v in enumerate(ring):
        p, q = placed[ring[i - 1]], placed[v]
        area += ((p[j] - origin[j]) * (q[k] - origin[k]) - (q[j] - origin[j]) * (p[k] - origin[k])) / 2
        perimeter += math.dist(p, q)
    return area, perimeter


def _holes(openings, half):
    """((along, along), (up, up)) of each opening given by its corners, in the coordinates of a box of half sizes
    `half`: upright rectangles through its whole thickness, apart from each other, that leave the box in one piece.
    What is past an end, the top or the base, or closer than `gap` to it, ends there (a door stands on the base)."""
    gap, holes = 4 * TOLERANCE, []
    for corners in openings:
        across = [p[1] for p in corners]
        if min(across) > TOLERANCE - half[1] or max(across) < half[1] - TOLERANCE:
            _refuse('an opening does not cross the whole thickness')
        hole = []
        for axis in (0, 2):
            values = [p[axis] for p in corners]
            lo, hi = min(values), max(values)
            if any(min(v - lo, hi - v) > TOLERANCE for v in values):
                _refuse('an opening is not a rectangle with horizontal and vertical sides square to the wall')
            if hi <= gap - half[axis] or lo >= half[axis] - gap:
                _refuse('an opening lies outside the box of the mesh')
            lo, hi = (-half[axis] if lo <= gap - half[axis] else lo), (half[axis] if hi >= half[axis] - gap else hi)
            if hi - lo <= gap:
                _refuse('an opening has no size')
            if hi - lo == 2 * half[axis]:
                _refuse('an opening is as long or as high as the box and divides it')
            hole.append((lo, hi))
        if any(all(a[0] - b[1] <= gap and b[0] - a[1] <= gap for a, b in zip(hole, other)) for other in holes):
            _refuse('two openings touch or overlap')
        holes.append(tuple(hole))
    return holes


def _sides(half, holes):
    """The plane rectangles that bound a box (half sizes `half`) cut by `holes`: (axis they are square to, whether
    they look towards its positive sense, range on every axis). The two pierced ones are given whole."""
    whole = [(-h, h) for h in half]
    sides = [(1, outwards, (whole[0], (value, value), whole[2])) for outwards, value in zip((False, True), whole[1])]

    def add(axis, outwards, value, span):
        ranges = [span, whole[1], span]
        ranges[axis] = value, value
        sides.append((axis, outwards, tuple(ranges)))

    for n, axis in enumerate((0, 2)):
        for end, value in enumerate(whole[axis]):
            start, last = whole[2 - axis]
            for hole in sorted(holes, key=lambda hole: hole[1 - n]):
                if hole[n][end] == value:  # It opens this side of the box from `lo` to `hi`.
                    lo, hi = hole[1 - n]
                    if lo > start:
                        add(axis, bool(end), value, (start, lo))
                    start = hi
                else:
                    add(axis, not end, hole[n][end], hole[1 - n])
            if last > start:
                add(axis, bool(end), value, (start, last))
    return sides


def _covers(placed, edges, hole):
    """Whether the polygon with these directed edges, on a pierced side, covers any part of `hole`: an edge enters it,
    or the polygon winds around its centre."""
    (s0, s1), (h0, h1) = [(lo + TOLERANCE, hi - TOLERANCE) for lo, hi in hole]
    s, h, turns = (s0 + s1) / 2, (h0 + h1) / 2, 0
    for a, b in edges:
        (p, _, r), (q, _, t) = placed[a], placed[b]
        first, last = 0.0, 1.0  # the part of the edge strictly inside
        for start, step, lo, hi in ((p, q - p, s0, s1), (r, t - r, h0, h1)):
            if step:
                near, far = sorted(((lo - start) / step, (hi - start) / step))
                first, last = max(first, near), min(last, far)
            elif not lo < start < hi:
                last = -1.0
        if first < last:
            return True
        if (r > h) != (t > h) and p + (h - r) / (t - r) * (q - p) > s:
            turns += 1 if t > r else -1
    return turns != 0


def _ratios(direction):
    r = [float(v) for v in direction.DirectionRatios] + [0.0, 0.0]
    return (r[0], r[1], r[2])


def _length_unit(f):
    """(divisor, factor): metres = value / divisor when the unit is an exact SI submultiple, else value * factor."""
    projects = f.by_type('IfcProject')
    assignment = projects[0].UnitsInContext if projects else None
    units = [u for u in (getattr(assignment, 'Units', None) or ()) if getattr(u, 'UnitType', None) == 'LENGTHUNIT']
    if not units:
        return 1, 1.0  # Like ids_check: a model without a length unit is treated as SI.
    unit = units[0]
    if unit.is_a('IfcSIUnit') and getattr(unit, 'Name', None) == 'METRE':
        if unit.Prefix in SI_PREFIX:
            return SI_PREFIX[unit.Prefix], 1.0
        if unit.Prefix in SI_MULTIPLE:
            return None, SI_MULTIPLE[unit.Prefix]
    if unit.is_a('IfcConversionBasedUnit'):
        factor = getattr(unit, 'ConversionFactor', None)
        component = getattr(factor, 'UnitComponent', None)
        value = getattr(getattr(factor, 'ValueComponent', None), 'wrappedValue', None)
        if (component is not None and component.is_a('IfcSIUnit') and getattr(component, 'Name', None) == 'METRE' and getattr(component, 'Prefix', None) in SI_PREFIX
                and type(value) in (int, float) and math.isfinite(value) and value > 0):
            return None, float(value) / SI_PREFIX[component.Prefix]
    raise IfcAdapterError('ifc_units_unsupported', f'length unit {unit.is_a()} {getattr(unit, "Prefix", None)} {getattr(unit, "Name", None)} is not read')


def _conic_angles(a, b, x, y):
    """Angles that may be read for the point (x, y), near the ellipse (a cos t, b sin t): its eccentric angle (where
    its own ray through the centre, scaled to a circle, meets it) and the foot of the normal through it, which are the
    same on the curve and on a circle. None when the foot is not found near the first."""
    t = math.atan2(y / b, x / a)
    if a == b:
        return [t]
    foot = t
    for _ in range(50):
        g = (a * a - b * b) * math.sin(foot) * math.cos(foot) - x * a * math.sin(foot) + y * b * math.cos(foot)
        slope = (a * a - b * b) * math.cos(2 * foot) - x * a * math.cos(foot) - y * b * math.sin(foot)
        if slope == 0:
            return None
        step = g / slope
        foot -= step
        if abs(step) < 1e-15:
            break
    apart = (foot - t) % math.tau
    if not math.isfinite(foot) or min(apart, math.tau - apart) > 0.1:
        return None
    return [t, t + (foot - t + math.pi) % math.tau - math.pi]


def _angle_unit(f):
    """Radians in the plane angle unit of the project: one IfcSIUnit RADIAN, with a prefix of SI_PREFIX, or one
    IfcConversionBasedUnit of it (the degree). None for anything else, no such unit or several."""
    try:
        projects = f.by_type('IfcProject')
        assignment = projects[0].UnitsInContext if projects else None
        units = [u for u in (getattr(assignment, 'Units', None) or ()) if getattr(u, 'UnitType', None) == 'PLANEANGLEUNIT']
        if len(units) != 1:
            return None
        unit, value = units[0], 1.0
        if unit.is_a('IfcConversionBasedUnit'):
            factor = unit.ConversionFactor
            value = getattr(getattr(factor, 'ValueComponent', None), 'wrappedValue', None)
            unit = getattr(factor, 'UnitComponent', None)
            if type(value) not in (int, float) or not math.isfinite(value) or value <= 0:
                return None
        if unit is not None and unit.is_a('IfcSIUnit') and unit.Name == 'RADIAN' and unit.Prefix in SI_PREFIX:
            return float(value) / SI_PREFIX[unit.Prefix]
    except (AttributeError, TypeError, ValueError, RuntimeError):
        pass
    return None


def _snap(value):
    snapped = round(value, DECIMALS) + 0.0
    if not math.isfinite(snapped):
        raise Unmappable(INVALID_GEOMETRY, 'non-finite value')
    if abs(snapped) > MAX_COORDINATE:
        raise Unmappable(COORDINATE_OUT_OF_RANGE, f'value {snapped} m is beyond +/-{MAX_COORDINATE} m, where the nanometre grid is no longer exact')
    return snapped


def _horizontal(v):
    return abs(v[2]) <= 1e-9


# ---------------------------------------------------------------- identity

def _uuid_from_bytes(data):
    # Same derivation style as Core RoomCompiler.Id and MirrorSnapshotMapper.Id: new Guid(first 16 bytes of SHA-256).
    return str(uuid.UUID(bytes_le=hashlib.sha256(data.encode('utf-8')).digest()[:16]))


def derived_id(project_gid, gid):
    """Stable BIM-IR id for an IFC element without BIM-IR identity. GlobalIds are case-sensitive, so no folding."""
    return _uuid_from_bytes(ID_NAMESPACE + '\n' + project_gid + '\n' + gid)


def _expand(gid):
    try:
        return str(uuid.UUID(ifcopenshell.guid.expand(gid)))
    except Exception:
        return None


def _compress(identifier):
    return ifcopenshell.guid.compress(uuid.UUID(identifier).hex)


def _pset(entity, name):
    return ifcopenshell.util.element.get_psets(entity).get(name, {})


def _identity(product, project_gid):
    """(BIM-IR id, provenance) of a product: its own BIM-IR id when it carries one, else a derived id.
    Provenance is always ifc-import/observed: an unsigned IFC property cannot carry an approval, so any
    Source/Approval found in a property set is ignored rather than honoured."""
    owned = _pset(product, ELEMENT_PSET)
    if 'Id' not in owned:
        return derived_id(project_gid, product.GlobalId), dict(OBSERVED)
    if owned['Id'] != _expand(product.GlobalId):
        raise Unmappable(IDENTITY_MISMATCH, f'{ELEMENT_PSET}.Id {owned["Id"]} does not match the GlobalId (a copied element keeps another element\'s BIM-IR identity)')
    return owned['Id'], dict(OBSERVED)


# ---------------------------------------------------------------- import

def _category(product):
    for ifc_class, category in (('IfcBuildingStorey', 'level'), ('IfcWall', 'wall'), ('IfcDoor', 'door'), ('IfcWindow', 'window'), ('IfcSpace', 'space'), ('IfcOpeningElement', 'opening')):
        if product.is_a(ifc_class):
            return category
    return product.is_a()


def _storey_of(product, levels):
    """BIM-IR id of the mapped storey containing (or, for spaces, aggregating) the product, or None."""
    rels = list(getattr(product, 'ContainedInStructure', None) or ()) if not product.is_a('IfcSpace') else []
    structures = [r.RelatingStructure for r in rels]
    if product.is_a('IfcSpace'):
        structures = [r.RelatingObject for r in (product.Decomposes or ())] or [r.RelatingStructure for r in (getattr(product, 'ContainedInStructure', None) or ())]
    if len(structures) != 1 or structures[0].id() not in levels:
        return None
    return levels[structures[0].id()]


def import_ifc(path):
    """Read an IFC file into a BIM-IR Project plus an unmapped list. Returns the bim.ifc-import/1 report."""
    try:
        f = ifcopenshell.open(str(path))
    except Exception as error:
        raise IfcAdapterError('ifc_unreadable', f'{type(error).__name__}: {error}') from None
    projects = f.by_type('IfcProject')
    if len(projects) != 1:
        raise IfcAdapterError('ifc_project_count', f'expected one IfcProject, found {len(projects)}')
    project = projects[0]
    project_gid = project.GlobalId
    if not isinstance(project_gid, str) or not project_gid:
        raise IfcAdapterError('ifc_project_identity', 'IfcProject has no GlobalId')
    reader = Reader(f)
    products = sorted(f.by_type('IfcProduct'), key=lambda p: p.id())
    if len(products) > MAX_ELEMENTS:
        raise IfcAdapterError('ifc_too_large', f'{len(products)} products; at most {MAX_ELEMENTS} are imported, the file is refused instead of truncated')
    try:
        owned = _pset(project, PROJECT_PSET)
    except Exception as error:
        raise IfcAdapterError('ifc_project_revision', f'{PROJECT_PSET} is unreadable: {type(error).__name__}: {error}') from None
    if owned.get('Id') is not None and owned.get('Id') == _expand(project_gid):
        revision = owned.get('Revision')
        if type(revision) is not int or not -2**31 <= revision < 2**31:
            raise IfcAdapterError('ifc_project_revision', f'{PROJECT_PSET}.Revision {revision!r} is not a 32-bit integer')
        project_id = owned['Id']
    else:
        project_id, revision = derived_id(project_gid, project_gid), 0

    mapped, unmapped = [], []

    def skip(product, reason, detail):
        unmapped.append({'category': _category(product), 'global_id': product.GlobalId or '', 'ifc_class': product.is_a(), 'reason': reason, 'detail': detail})

    counts = {}
    for p in products:
        counts[p.GlobalId] = counts.get(p.GlobalId, 0) + 1
    candidates = {k: [] for k in KINDS}
    for p in products:
        category = _category(p)
        if p.is_a('IfcSite') or p.is_a('IfcBuilding'):
            continue  # Spatial structure above storeys; BIM-IR has no element for it and nothing depends on it.
        if category == 'opening':
            if not p.HasFillings:
                skip(p, NO_BIM_IR_KIND, 'opening without a door or window fill; BIM-IR has no bare opening or void kind')
            continue  # A filled opening is read as part of its door or window.
        if not p.GlobalId:
            skip(p, GLOBAL_ID_MISSING, 'element has no GlobalId, so no stable id can be derived')
        elif counts[p.GlobalId] > 1:
            skip(p, DUPLICATE_GLOBAL_ID, 'GlobalId appears on more than one product in the file')
        elif category in candidates:
            candidates[category].append(p)
        elif p.is_a('IfcSlab') or p.is_a('IfcRoof') or p.is_a('IfcCovering'):
            skip(p, NO_BIM_IR_KIND, f'{p.is_a()}: BIM-IR has no slab, floor, roof or covering kind; adding one needs an owner-accepted ADR')
        else:
            skip(p, CATEGORY_UNSUPPORTED, f'{p.is_a()} is not read (storeys, walls, doors, windows and spaces are)')

    approximated = {}

    def attempt(product, kind, read):
        reader.notes = []
        try:
            identifier, provenance = _identity(product, project_gid)
            geometry, dependencies, extra = read(product)
        except Unmappable as problem:
            skip(product, problem.reason, problem.detail)
            return None
        except (AttributeError, TypeError, ValueError, IndexError, ZeroDivisionError) as error:
            skip(product, INVALID_GEOMETRY, f'unreadable {kind}: {type(error).__name__}: {error}')
            return None
        mapped.append(({'Id': identifier, 'Kind': kind, 'GeometryMetres': geometry, 'Dependencies': dependencies, 'Provenance': provenance}, product))
        if reader.notes:
            approximated[identifier] = sorted(set(reader.notes))
        return identifier, extra

    levels, elevations = {}, {}

    def read_level(storey):
        z = None
        if storey.ObjectPlacement is not None:
            z = reader.placement(storey.ObjectPlacement)[3][2]
        if storey.Elevation is not None:
            attribute = reader.m(storey.Elevation)
            if z is not None and abs(attribute - z) > TOLERANCE:
                raise Unmappable(LEVEL_ELEVATION_CONFLICT, f'Elevation {attribute} m differs from the placement height {z} m')
            z = attribute if z is None else z
        if z is None:
            raise Unmappable(MISSING_DATA, 'storey has neither a placement nor an Elevation')
        return [_snap(z)], [], None

    for storey in candidates['level']:
        result = attempt(storey, 'level', read_level)
        if result:
            levels[storey.id()] = result[0]
            elevations[result[0]] = next(e['GeometryMetres'][0] for e, _ in mapped if e['Id'] == result[0])

    walls = {}

    def read_wall(wall):
        level = _storey_of(wall, levels)
        if level is None:
            raise Unmappable(LEVEL_UNKNOWN, 'wall is not contained in exactly one mapped storey')
        body = reader.body(wall, 'wall', approximate=True, upright=True)
        x, y, c = body['x'], body['y'], body['origin']
        if not _horizontal(x) or not _horizontal(y):
            raise Unmappable(UNSUPPORTED_REPRESENTATION, 'wall profile plane is not horizontal')
        ends = reader.axis(wall)
        if ends is None:
            if abs(body['xdim'] - body['ydim']) <= TOLERANCE:
                raise Unmappable(WALL_AXIS_AMBIGUOUS, 'square wall footprint without an Axis representation: the axis direction cannot be told from the thickness')
            if body['sweep'] and body['ydim'] > body['xdim']:
                raise Unmappable(UNSUPPORTED_REPRESENTATION, 'wall body is extruded horizontally over more than the width of its profile, without an Axis to tell a wall extruded along its length from one shorter than it is thick')
            direction, length, thickness = (x, body['xdim'], body['ydim']) if body['xdim'] > body['ydim'] else (y, body['ydim'], body['xdim'])
            half = length / 2
            ends = [(c[0] - half * direction[0], c[1] - half * direction[1]), (c[0] + half * direction[0], c[1] + half * direction[1])]
        else:
            a, b = ends
            if abs(a[2] - b[2]) > TOLERANCE:
                raise Unmappable(WALL_AXIS_BODY_MISMATCH, 'wall Axis is not horizontal')
            span = (b[0] - a[0], b[1] - a[1], 0.0)
            length = _norm(span)
            direction = _unit(span, 'wall axis')
            if abs(abs(_dot(direction, x)) - 1) <= 1e-9:
                side, along, thickness = x, body['xdim'], body['ydim']
            elif abs(abs(_dot(direction, y)) - 1) <= 1e-9:
                side, along, thickness = y, body['ydim'], body['xdim']
            else:
                raise Unmappable(WALL_AXIS_BODY_MISMATCH, 'wall body is not aligned with its Axis')
            mid = ((a[0] + b[0]) / 2, (a[1] + b[1]) / 2)
            rel = (c[0] - mid[0], c[1] - mid[1])
            if abs(along - length) <= TOLERANCE and math.hypot(*rel) <= TOLERANCE:
                ends = [(a[0], a[1]), (b[0], b[1])]
            else:  # The Axis is a reference line on a face or between layers, or the body is trimmed at a joined wall.
                half = along / 2 if _dot(direction, side) > 0 else -along / 2
                if abs(rel[0] * side[1] - rel[1] * side[0]) > thickness / 2 + TOLERANCE:
                    raise Unmappable(WALL_AXIS_BODY_MISMATCH, 'wall body lies beside its Axis')
                # One thickness, or the length of a wall shorter than that, so an Axis across the body is refused.
                limit, name = min((thickness, 'thickness'), (along, 'length'))
                if abs(rel[0] * side[0] + rel[1] * side[1]) + abs(along - length) / 2 > limit + TOLERANCE:  # the larger end difference
                    raise Unmappable(WALL_AXIS_BODY_MISMATCH, f'wall body ends more than its {name}, {limit:.6g} m, before or after its Axis')
                ends = [(c[0] - half * side[0], c[1] - half * side[1]), (c[0] + half * side[0], c[1] + half * side[1])]
        if abs(c[2] - elevations[level]) > TOLERANCE:
            raise Unmappable(WALL_BASE_OFFSET, f'wall base {c[2]} m is not at its storey elevation {elevations[level]} m; BIM-IR walls start at their level')
        geometry = [_snap(ends[0][0]), _snap(ends[0][1]), _snap(ends[1][0]), _snap(ends[1][1]), _snap(body['depth']), _snap(thickness)]
        if geometry[4] <= 0 or geometry[5] <= 0 or (geometry[0] == geometry[2] and geometry[1] == geometry[3]):
            raise Unmappable(INVALID_GEOMETRY, 'wall axis has zero length or height or thickness is not positive')
        extra = dict(a=ends[0], b=ends[1], thickness=thickness, base=c[2], top=c[2] + body['depth'], level=level, cut=body.get('cut', False))
        return geometry, [level], extra

    for wall in candidates['wall']:
        result = attempt(wall, 'wall', read_wall)
        if result:
            walls[wall.id()] = result

    def read_opening(product, kind):
        level = _storey_of(product, levels)
        if level is None:
            raise Unmappable(LEVEL_UNKNOWN, f'{kind} is not contained in exactly one mapped storey')
        fills = product.FillsVoids or ()
        if len(fills) != 1:
            raise Unmappable(HOST_UNKNOWN, f'{kind} does not fill exactly one opening (IfcRelFillsElement)')
        opening = fills[0].RelatingOpeningElement
        if len(opening.HasFillings or ()) != 1:
            raise Unmappable(OPENING_MULTIPLE_FILLS, f'its opening is filled by {len(opening.HasFillings)} elements; one BIM-IR {kind} per opening cannot say which one is real')
        voids = opening.VoidsElements or ()
        if len(voids) != 1 or voids[0].RelatingBuildingElement.id() not in walls:
            raise Unmappable(HOST_UNKNOWN, f'{kind} opening does not void exactly one mapped wall')
        host_id, host = walls[voids[0].RelatingBuildingElement.id()]
        if host_id in approximated:
            reader.notes.append((HOST_APPROXIMATED, f'{kind} is exact relative to its host wall, but the host is approximated ({", ".join(r for r, _ in approximated[host_id])}), so its position in the real wall may differ'))
        if host['level'] != level:
            raise Unmappable(HOST_LEVEL_MISMATCH, f'{kind} is contained in another storey than its host wall; BIM-IR openings share their host level')
        a, b = host['a'], host['b']
        length = math.hypot(b[0] - a[0], b[1] - a[1])
        u = _unit((b[0] - a[0], b[1] - a[1], 0.0), 'host axis')
        s, along, base, height = whole = rectangle(opening, kind, host, u)
        start, end = s - along / 2, s + along / 2
        ends, heights = within(start, end, 0.0, length), within(base, base + height, host['base'], host['top'])
        if ends or heights:  # It sticks out: only its part in the wall is a hole.
            losses = {reason for reason, _ in approximated.get(host_id, ())}
            if BOOLEAN_CLIPPING_IGNORED in losses or (ends and losses):
                raise Unmappable(OPENING_OUTSIDE_HOST, f'{kind} opening reaches past a side of its host wall that is approximated, so what is left of it there is not known')
            if ends:
                start, end = ends
                along = end - start
            if heights:
                base, height = heights[0], heights[1] - heights[0]
            if along >= length - TOLERANCE and height >= host['top'] - host['base'] - TOLERANCE:
                raise Unmappable(OPENING_OUTSIDE_HOST, f'{kind} opening is larger than its host wall and leaves nothing of it')
            for other, name, box, problem in rectangles(voids[0].RelatingBuildingElement, host, u):
                if other == opening.id():
                    continue
                unknown = f'{kind} opening sticks out of its host wall, and what is left of it is not known because opening {name} of that wall cannot be read'
                if box is None:
                    raise Unmappable(OPENING_OUTSIDE_HOST, f'{unknown} ({problem})')
                (first, last), (low, high) = box
                if min(end, last) - max(start, first) > 4 * TOLERANCE and min(base + height, high) - max(base, low) > 4 * TOLERANCE:
                    if problem:
                        raise Unmappable(OPENING_OUTSIDE_HOST, f'{unknown} ({problem}) and the box around it reaches that part')
                    raise Unmappable(OPENING_OUTSIDE_HOST, f'{kind} opening sticks out of its host wall and its part inside overlaps another opening, so the hole there is not that part')
        sill = base - elevations[level]
        if abs(sill) <= TOLERANCE:
            sill = 0.0  # the base of the wall may be that far from its level
        if sill < -TOLERANCE:
            raise Unmappable(INVALID_GEOMETRY, f'{kind} sill is below its level')
        if kind == 'door' and abs(sill) > TOLERANCE:
            raise Unmappable(INVALID_GEOMETRY, 'door sill is not 0; BIM-IR doors sit on their level')
        for attribute, expected, drawn in (('OverallWidth', along, whole[1]), ('OverallHeight', height, whole[3])):
            value = getattr(product, attribute, None)
            if value is not None and abs(reader.m(value) - expected) > TOLERANCE:
                if abs(reader.m(value) - drawn) <= TOLERANCE:
                    raise Unmappable(OPENING_OUTSIDE_HOST, f'{kind} {attribute} {reader.m(value)} m is that of its whole opening, which sticks out of its host wall ({expected} m of it are inside)')
                raise Unmappable(OPENING_DIMENSION_CONFLICT, f'{kind} {attribute} {reader.m(value)} m differs from its opening ({expected} m)')
        geometry = [_snap(a[0] + start * u[0]), _snap(a[1] + start * u[1]), _snap(a[0] + end * u[0]), _snap(a[1] + end * u[1]), _snap(sill), _snap(height)]
        return geometry, [level, host_id], None

    def rectangle(opening, kind, host, u, recess=False):
        """(centre along the host axis, width, base, height) of an opening box through the host, as it is drawn; with
        `recess` also of one that does not cross the whole thickness."""
        if reader.only_reference(opening) and not host['cut']:
            raise Unmappable(UNSUPPORTED_REPRESENTATION, f'{kind} opening has only a Reference representation, which stands for a hole already in the Body of its host wall, and that Body is not cut')
        body = reader.body(opening, f'{kind} opening', sideways=True, reference=True)
        read = opening_in_wall_plane if body['sweep'] else opening_in_plan
        return read(kind, body, host['a'], u, host['thickness'], recess)

    drawn_in = {}  # wall -> what `rectangles` gives for it

    def rectangles(wall, host, u):
        """(entity id, GlobalId, (its span along the wall, its heights), why it is no rectangle) of every opening of a
        wall, filled or not, that can take something from it: not one beside it, nor one with only a Reference shape
        when the wall is not cut. A recess counts, because it changes the hole it overlaps on one face, or on both with
        another recess. One that is no rectangle is given by the box around it, or None when that is not known."""
        unreadable = AttributeError, TypeError, ValueError, IndexError, ArithmeticError
        if wall.id() not in drawn_in:
            a, half, found = host['a'], host['thickness'] / 2, []
            normal = (-u[1], u[0], 0.0)
            lines = [(axis, -axis[0] * a[0] - axis[1] * a[1]) for axis in (u, (0.0, 0.0, 1.0), normal)]
            for opening in (r.RelatedOpeningElement for r in wall.HasOpenings or ()):
                box = problem = None
                try:
                    if reader.only_reference(opening) and not host['cut']:
                        continue
                    s, along, base, height = rectangle(opening, 'other', host, u, recess=True)
                    box = (s - along / 2, s + along / 2), (base, base + height)
                except Unmappable as refusal:
                    if refusal.reason == OPENING_OUTSIDE_HOST:
                        continue
                    problem = refusal.detail
                except unreadable as error:
                    problem = f'{type(error).__name__}: {error}'
                if problem:
                    try:
                        *around, (near, far) = reader.extent(opening, lines)
                        if near >= half - 2 * TOLERANCE or far <= 2 * TOLERANCE - half:
                            continue  # beside the wall
                        box = tuple(around)
                    except Unmappable as refusal:
                        problem += f'; its extent is not known: {refusal.detail}'
                    except unreadable as error:
                        problem += f'; its extent is not known: {type(error).__name__}: {error}'
                found.append((opening.id(), opening.GlobalId, box, problem))
            drawn_in[wall.id()] = found
        return drawn_in[wall.id()]

    def within(lo, hi, first, last):
        """The part of lo..hi in first..last, or None when nothing sticks out; refused when it is (almost) all outside."""
        if lo >= first - TOLERANCE and hi <= last + TOLERANCE:
            return None
        lo, hi = max(lo, first), min(hi, last)
        if hi - lo <= 4 * TOLERANCE:  # as close as a hole in a mesh may come to a side
            raise Unmappable(OPENING_OUTSIDE_HOST, 'opening lies outside its host wall')
        return lo, hi

    def crosses_host(kind, near, far, thickness, recess):
        """Refuse an opening whose span across the wall, measured from the host axis, does not cover the thickness;
        with `recess`, only one beside the wall."""
        half = thickness / 2
        if near >= half - TOLERANCE or far <= -half + TOLERANCE:
            raise Unmappable(OPENING_OUTSIDE_HOST, f'{kind} opening is beside its host wall')
        if not recess and (near > -half + TOLERANCE or far < half - TOLERANCE):
            raise Unmappable(OPENING_PARTIAL_DEPTH, f'{kind} opening does not cross the whole thickness of its host wall (a recess, not a through opening)')

    def opening_in_plan(kind, body, a, u, thickness, recess):
        """(centre along the host axis, width, base, height) of an opening extruded vertically."""
        x, y, c = body['x'], body['y'], body['origin']
        if not _horizontal(x) or not _horizontal(y):
            raise Unmappable(UNSUPPORTED_REPRESENTATION, f'{kind} opening profile plane is not horizontal')
        if abs(abs(_dot(u, x)) - 1) <= 1e-9:
            along, across = body['xdim'], body['ydim']
        elif abs(abs(_dot(u, y)) - 1) <= 1e-9:
            along, across = body['ydim'], body['xdim']
        else:
            raise Unmappable(OPENING_NOT_ALIGNED, f'{kind} opening is not aligned with its host wall axis')
        rel = (c[0] - a[0], c[1] - a[1])
        offset = rel[1] * u[0] - rel[0] * u[1]
        crosses_host(kind, offset - across / 2, offset + across / 2, thickness, recess)
        return rel[0] * u[0] + rel[1] * u[1], along, c[2], body['depth']

    def opening_in_wall_plane(kind, body, a, u, thickness, recess):
        """The same for a rectangle standing in the wall plane and extruded horizontally through the wall, in either
        sense; it may stick out of either face."""
        x, y, c, sweep = body['x'], body['y'], body['origin'], body['sweep']
        normal = (-u[1], u[0], 0.0)
        facing = _dot(sweep, normal)
        if abs(abs(facing) - 1) > 1e-9:
            raise Unmappable(OPENING_NOT_ALIGNED, f'{kind} opening is extruded horizontally, but not across its host wall')
        if _horizontal(x):
            along, height = body['xdim'], body['ydim']
        elif _horizontal(y):
            along, height = body['ydim'], body['xdim']
        else:
            raise Unmappable(OPENING_NOT_ALIGNED, f'{kind} opening profile is turned in the plane of its host wall (its sides are not horizontal and vertical)')
        rel = (c[0] - a[0], c[1] - a[1], 0.0)
        first = _dot(rel, normal)
        crosses_host(kind, *sorted((first, first + body['depth'] * facing)), thickness, recess)
        # The span is taken where the extrusion crosses the host axis, like the centre of a vertical opening.
        s = _dot(rel, u) - first / facing * _dot(sweep, u)
        return s, along, c[2] - height / 2, height

    for kind in ('door', 'window'):
        for product in candidates[kind]:
            attempt(product, kind, lambda p, k=kind: read_opening(p, k))

    def read_space(space):
        level = _storey_of(space, levels)
        if level is None:
            raise Unmappable(LEVEL_UNKNOWN, 'space is not aggregated into exactly one mapped storey')
        body = reader.body(space, 'space', footprint=True)
        x, y, c = body['x'], body['y'], body['origin']
        if not (_horizontal(x) and (abs(abs(x[0]) - 1) <= 1e-9 or abs(abs(x[1]) - 1) <= 1e-9)):
            raise Unmappable(ROOM_NOT_RECTANGULAR, 'space footprint is not an axis-aligned rectangle (a rotated rectangle is refused too)')
        half_x = (abs(x[0]) * body['xdim'] + abs(y[0]) * body['ydim']) / 2
        half_y = (abs(x[1]) * body['xdim'] + abs(y[1]) * body['ydim']) / 2
        if abs(c[2] - elevations[level]) > TOLERANCE:
            raise Unmappable(SPACE_BASE_OFFSET, f'space base {c[2]} m is not at its storey elevation {elevations[level]} m')
        bounding = sorted({walls[r.RelatedBuildingElement.id()][0] for r in (space.BoundedBy or ()) if r.RelatedBuildingElement is not None and r.RelatedBuildingElement.id() in walls})
        geometry = [_snap(c[0] - half_x), _snap(c[1] - half_y), _snap(2 * half_x), _snap(2 * half_y)]
        return geometry, [level, *bounding], None

    for space in candidates['space']:
        attempt(space, 'space', read_space)

    mapped.sort(key=lambda item: (RANK[item[0]['Kind']], item[0]['Id']))
    ids = [e['Id'] for e, _ in mapped]
    if len(set(ids)) != len(ids):
        raise IfcAdapterError('duplicate_id', 'two IFC elements map to the same BIM-IR id')
    unmapped.sort(key=lambda u: (u['category'], u['global_id'], u['reason'], u['ifc_class']))
    entities = []
    for e, p in mapped:
        notes = approximated.get(e['Id'], [])
        entities.append({'category': e['Kind'], 'global_id': p.GlobalId, 'ifc_class': p.is_a(), 'status': 'approximated' if notes else 'imported', 'id': e['Id'],
                         'reasons': [r for r, _ in notes], 'detail': '; '.join(d for _, d in notes)})
    for u in unmapped:
        entities.append({'category': u['category'], 'global_id': u['global_id'], 'ifc_class': u['ifc_class'], 'status': 'unsupported', 'id': None,
                         'reasons': [u['reason']], 'detail': u['detail']})
    entities.sort(key=lambda r: (r['category'], r['global_id'], r['ifc_class'], r['status'], r['reasons']))
    return {
        'import_version': 1, 'report_schema': REPORT_SCHEMA, 'ifc_schema': f.schema, 'units': 'm',
        'project': {'Id': project_id, 'Revision': revision, 'Elements': [e for e, _ in mapped]},
        'sources': [{'id': e['Id'], 'global_id': p.GlobalId, 'ifc_class': p.is_a()} for e, p in mapped],
        'unmapped': unmapped,
        # Per-product outcome (P8-05): every mapped and every unmapped product once; spatial structure above
        # storeys and openings read as part of their door or window are not listed.
        'entities': entities,
        'summary': {status: sum(1 for r in entities if r['status'] == status) for status in STATUSES},
    }


# ---------------------------------------------------------------- export

def _require(condition, code, detail):
    if not condition:
        raise IfcAdapterError(code, detail)


def _text(value, where):
    _require(isinstance(value, str), 'bim_ir_invalid', f'{where} must be a string')
    try:
        value.encode('utf-8')
    except UnicodeEncodeError:
        raise IfcAdapterError('bim_ir_invalid', f'{where} is not valid Unicode') from None
    return value


def validate_project(project):
    """Core shape and rules, then the stricter shapes this exporter can write losslessly. Returns (supported, unexported)."""
    _require(isinstance(project, dict) and set(project) == {'Id', 'Revision', 'Elements'}, 'bim_ir_invalid', 'Project needs exactly Id, Revision, Elements')
    _require(isinstance(project['Id'], str) and UUID_RE.match(project['Id']), 'bim_ir_invalid', 'Project.Id must be a lowercase UUID string')
    revision = project['Revision']
    _require(type(revision) is int and -2**31 <= revision < 2**31, 'bim_ir_invalid', 'Project.Revision must be a 32-bit integer')
    _require(isinstance(project['Elements'], list), 'bim_ir_invalid', 'Project.Elements must be an array')
    for index, e in enumerate(project['Elements']):
        where = f'Elements[{index}]'
        _require(isinstance(e, dict) and set(e) == {'Id', 'Kind', 'GeometryMetres', 'Dependencies', 'Provenance'}, 'bim_ir_invalid', f'{where} needs exactly Id, Kind, GeometryMetres, Dependencies, Provenance')
        _require(isinstance(e['Id'], str) and UUID_RE.match(e['Id']), 'bim_ir_invalid', f'{where}.Id must be a lowercase UUID string')
        _text(e['Kind'], f'{where}.Kind')
        _require(isinstance(e['GeometryMetres'], list) and all(type(v) in (int, float) for v in e['GeometryMetres']), 'bim_ir_invalid', f'{where}.GeometryMetres must be an array of numbers')
        _require(isinstance(e['Dependencies'], list) and all(isinstance(d, str) and UUID_RE.match(d) for d in e['Dependencies']), 'bim_ir_invalid', f'{where}.Dependencies must be lowercase UUID strings')
        p = e['Provenance']
        _require(isinstance(p, dict) and set(p) == {'Source', 'Approval'}, 'bim_ir_invalid', f'{where}.Provenance needs exactly Source and Approval')
        _text(p['Source'], f'{where}.Provenance.Source')
        _text(p['Approval'], f'{where}.Provenance.Approval')
    elements = project['Elements']
    ids = [e['Id'] for e in elements]
    _require(len(set(ids)) == len(ids), 'duplicate_id', 'Duplicate logical identity')
    by_id = {e['Id']: e for e in elements}
    supported, unexported = [], []
    for e in elements:
        _require(all(d in by_id for d in e['Dependencies']), 'missing_dependency', f"{e['Id']} has a dangling dependency")
        if e['Kind'] in DOCUMENTATION:
            unexported.append({'id': e['Id'], 'kind': e['Kind'], 'reason': 'no_ifc_entity'})
            continue
        _require(e['Kind'] in KINDS, 'geometry_kind_unsupported', f"{e['Id']} kind {e['Kind']!r} has no IFC mapping")
        g = [float(v) for v in e['GeometryMetres']]
        _require(len(g) == ARITY[e['Kind']], f"{e['Kind'] if e['Kind'] in ('wall', 'level', 'space') else 'opening'}_geometry", f"{e['Id']} expects {ARITY[e['Kind']]} values")
        _require(all(math.isfinite(v) for v in g), 'geometry_non_finite', e['Id'])
        _require(all(abs(v) <= MAX_COORDINATE and round(v, DECIMALS) == v for v in g), 'ifc_precision', f"{e['Id']} has a value off the nanometre grid or beyond {MAX_COORDINATE} m")
        supported.append(e)

    def kind(identifier):
        return by_id[identifier]['Kind']

    for e in supported:
        g, deps = [float(v) for v in e['GeometryMetres']], e['Dependencies']
        if e['Kind'] == 'level':
            _require(deps == [], 'ifc_dependency_shape', f"level {e['Id']} must have no dependencies")
        elif e['Kind'] == 'wall':
            _require(len(deps) == 1 and kind(deps[0]) == 'level', 'ifc_dependency_shape', f"wall {e['Id']} must depend on exactly its level")
            _require(g[4] > 0 and g[5] > 0 and not (g[0] == g[2] and g[1] == g[3]), 'wall_geometry', f"{e['Id']} Invalid wall axis/height/thickness")
        elif e['Kind'] in ('door', 'window'):
            _require(len(deps) == 2 and kind(deps[0]) == 'level' and kind(deps[1]) == 'wall', 'ifc_dependency_shape', f"{e['Kind']} {e['Id']} must depend on [level, host wall]")
            host = by_id[deps[1]]
            _require(host['Dependencies'] == [deps[0]], 'ifc_dependency_shape', f"{e['Kind']} {e['Id']} level differs from its host wall level")
            _opening_on_host(e, [float(v) for v in host['GeometryMetres']])
        else:
            walls = deps[1:]
            _require(len(deps) >= 1 and kind(deps[0]) == 'level' and all(kind(w) == 'wall' for w in walls) and walls == sorted(set(walls)), 'ifc_dependency_shape', f"space {e['Id']} must depend on [level, bounding walls in id order]")
            _require(g[2] > 0 and g[3] > 0, 'ifc_space_geometry', f"space {e['Id']} width and depth must be positive")
            _require(abs(g[0] + g[2]) <= MAX_COORDINATE and abs(g[1] + g[3]) <= MAX_COORDINATE, 'ifc_precision', f"space {e['Id']} far corner is beyond {MAX_COORDINATE} m")
    return supported, unexported


def _opening_on_host(e, h):
    g = [float(v) for v in e['GeometryMetres']]
    ax, ay, bx, by = h[:4]
    length = math.hypot(bx - ax, by - ay)
    ux, uy = (bx - ax) / length, (by - ay) / length
    s0 = (g[0] - ax) * ux + (g[1] - ay) * uy
    s1 = (g[2] - ax) * ux + (g[3] - ay) * uy
    off = max(abs((g[0] - ax) * uy - (g[1] - ay) * ux), abs((g[2] - ax) * uy - (g[3] - ay) * ux))
    ok = (off <= TOLERANCE and s1 - s0 > TOLERANCE and s0 >= -TOLERANCE and s1 <= length + TOLERANCE
          and g[4] >= 0 and g[5] > 0 and g[4] + g[5] <= h[4] + TOLERANCE and (e['Kind'] == 'window' or g[4] == 0))
    _require(ok, 'ifc_opening_geometry', f"{e['Kind']} {e['Id']} must lie on its host axis in the host direction, inside the wall, with positive size (doors at sill 0)")


class _Writer:
    def __init__(self, project_id):
        self.f = ifcopenshell.file(schema='IFC4')
        self.project_id = project_id

    def gid(self, key):
        return _compress(_uuid_from_bytes(EXPORT_NAMESPACE + '\n' + self.project_id + '\n' + key))

    def root(self, kind, gid, name, **kw):
        return self.f.create_entity(kind, GlobalId=gid, Name=name, **kw)

    def point(self, xyz):
        return self.f.create_entity('IfcCartesianPoint', Coordinates=tuple(float(v) for v in xyz))

    def placement(self, xyz, parent=None):
        return self.f.create_entity('IfcLocalPlacement', PlacementRelTo=parent, RelativePlacement=self.f.create_entity('IfcAxis2Placement3D', Location=self.point(xyz)))

    def box(self, context, centre, direction, xdim, ydim, base, depth):
        profile_position = self.f.create_entity('IfcAxis2Placement2D', Location=self.point(centre),
                                                RefDirection=self.f.create_entity('IfcDirection', DirectionRatios=tuple(float(v) for v in direction)) if direction else None)
        profile = self.f.create_entity('IfcRectangleProfileDef', ProfileType='AREA', Position=profile_position, XDim=float(xdim), YDim=float(ydim))
        solid = self.f.create_entity('IfcExtrudedAreaSolid', SweptArea=profile, Position=self.f.create_entity('IfcAxis2Placement3D', Location=self.point((0, 0, base))),
                                     ExtrudedDirection=self.f.create_entity('IfcDirection', DirectionRatios=(0., 0., 1.)), Depth=float(depth))
        return self.f.create_entity('IfcShapeRepresentation', ContextOfItems=context, RepresentationIdentifier='Body', RepresentationType='SweptSolid', Items=[solid])

    def props(self, entity, name, values):
        properties = [self.f.create_entity('IfcPropertySingleValue', Name=k, NominalValue=self.f.create_entity('IfcInteger' if type(v) is int else 'IfcText', v)) for k, v in values.items()]
        key = name + ':' + entity.GlobalId
        pset = self.root('IfcPropertySet', self.gid('pset:' + key), name, HasProperties=properties)
        self.root('IfcRelDefinesByProperties', self.gid('defines:' + key), name, RelatedObjects=[entity], RelatingPropertyDefinition=pset)


def build_model(project):
    supported, unexported = validate_project(project)
    supported = sorted(supported, key=lambda e: (RANK[e['Kind']], e['Id']))
    by_id = {e['Id']: e for e in supported}
    w = _Writer(project['Id'])
    f = w.f
    context = f.create_entity('IfcGeometricRepresentationContext', ContextIdentifier='Model', ContextType='Model', CoordinateSpaceDimension=3, Precision=1e-9,
                              WorldCoordinateSystem=f.create_entity('IfcAxis2Placement3D', Location=w.point((0, 0, 0))))
    units = f.create_entity('IfcUnitAssignment', Units=[f.create_entity('IfcSIUnit', UnitType='LENGTHUNIT', Name='METRE'),
                                                        f.create_entity('IfcSIUnit', UnitType='AREAUNIT', Name='SQUARE_METRE'),
                                                        f.create_entity('IfcSIUnit', UnitType='VOLUMEUNIT', Name='CUBIC_METRE')])
    ifc_project = w.root('IfcProject', _compress(project['Id']), 'BIM-IR project', RepresentationContexts=[context], UnitsInContext=units)
    site = w.root('IfcSite', w.gid('site'), 'Site', CompositionType='ELEMENT', ObjectPlacement=w.placement((0, 0, 0)))
    building = w.root('IfcBuilding', w.gid('building'), 'Building', CompositionType='ELEMENT', ObjectPlacement=w.placement((0, 0, 0), site.ObjectPlacement))
    w.root('IfcRelAggregates', w.gid('aggregates:project'), 'Project site', RelatingObject=ifc_project, RelatedObjects=[site])
    w.root('IfcRelAggregates', w.gid('aggregates:site'), 'Site building', RelatingObject=site, RelatedObjects=[building])
    entity, contents, spaces = {}, {}, {}
    for e in supported:
        g = [float(v) for v in e['GeometryMetres']]
        name = e['Id']
        if e['Kind'] == 'level':
            entity[name] = w.root('IfcBuildingStorey', _compress(name), name, CompositionType='ELEMENT', Elevation=g[0], ObjectPlacement=w.placement((0, 0, g[0]), building.ObjectPlacement))
            contents[name], spaces[name] = [], []
            continue
        level = e['Dependencies'][0]
        storey = entity[level].ObjectPlacement
        if e['Kind'] == 'wall':
            ax, ay, bx, by, height, thickness = g
            length = math.hypot(bx - ax, by - ay)
            axis = f.create_entity('IfcShapeRepresentation', ContextOfItems=context, RepresentationIdentifier='Axis', RepresentationType='Curve2D',
                                   Items=[f.create_entity('IfcPolyline', Points=[w.point((ax, ay)), w.point((bx, by))])])
            body = w.box(context, ((ax + bx) / 2, (ay + by) / 2), ((bx - ax) / length, (by - ay) / length), length, thickness, 0, height)
            entity[name] = w.root('IfcWall', _compress(name), name, ObjectPlacement=w.placement((0, 0, 0), storey), Representation=f.create_entity('IfcProductDefinitionShape', Representations=[axis, body]))
            contents[level].append(entity[name])
        elif e['Kind'] in ('door', 'window'):
            ax, ay, bx, by, sill, height = g
            host = by_id[e['Dependencies'][1]]
            hx, hy = float(host['GeometryMetres'][2]) - float(host['GeometryMetres'][0]), float(host['GeometryMetres'][3]) - float(host['GeometryMetres'][1])
            hl = math.hypot(hx, hy)
            direction, width, thickness = (hx / hl, hy / hl), math.hypot(bx - ax, by - ay), float(host['GeometryMetres'][5])
            centre = ((ax + bx) / 2, (ay + by) / 2)
            opening = w.root('IfcOpeningElement', w.gid('opening:' + name), 'opening ' + name, PredefinedType='OPENING', ObjectPlacement=w.placement((0, 0, 0), storey),
                             Representation=f.create_entity('IfcProductDefinitionShape', Representations=[w.box(context, centre, direction, width, thickness + 2 * OPENING_CLEARANCE, sill, height)]))
            kind = 'IfcDoor' if e['Kind'] == 'door' else 'IfcWindow'
            entity[name] = w.root(kind, _compress(name), name, OverallWidth=width, OverallHeight=height, ObjectPlacement=w.placement((0, 0, 0), storey),
                                  Representation=f.create_entity('IfcProductDefinitionShape', Representations=[w.box(context, centre, direction, width, thickness, sill, height)]))
            w.root('IfcRelVoidsElement', w.gid('voids:' + name), 'Voids', RelatingBuildingElement=entity[host['Id']], RelatedOpeningElement=opening)
            w.root('IfcRelFillsElement', w.gid('fills:' + name), 'Fills', RelatingOpeningElement=opening, RelatedBuildingElement=entity[name])
            contents[level].append(entity[name])
        else:
            x, y, width, depth = g
            walls = e['Dependencies'][1:]
            height = max((float(by_id[wall]['GeometryMetres'][4]) for wall in walls), default=DEFAULT_SPACE_HEIGHT)
            entity[name] = w.root('IfcSpace', _compress(name), name, CompositionType='ELEMENT', PredefinedType='INTERNAL', ObjectPlacement=w.placement((0, 0, 0), storey),
                                  Representation=f.create_entity('IfcProductDefinitionShape', Representations=[w.box(context, (x + width / 2, y + depth / 2), None, width, depth, 0, height)]))
            spaces[level].append(entity[name])
            for wall in walls:
                w.root('IfcRelSpaceBoundary', w.gid('boundary:' + name + ':' + wall), 'Boundary', RelatingSpace=entity[name], RelatedBuildingElement=entity[wall],
                       PhysicalOrVirtualBoundary='PHYSICAL', InternalOrExternalBoundary='INTERNAL')
    storeys = [entity[e['Id']] for e in supported if e['Kind'] == 'level']
    if storeys:
        w.root('IfcRelAggregates', w.gid('aggregates:building'), 'Building storeys', RelatingObject=building, RelatedObjects=storeys)
    for level in sorted(contents):
        if contents[level]:
            w.root('IfcRelContainedInSpatialStructure', w.gid('contains:' + level), 'Storey contents', RelatedElements=contents[level], RelatingStructure=entity[level])
        if spaces[level]:
            w.root('IfcRelAggregates', w.gid('spaces:' + level), 'Storey spaces', RelatingObject=entity[level], RelatedObjects=spaces[level])
    w.props(ifc_project, PROJECT_PSET, {'Id': project['Id'], 'Revision': project['Revision']})
    for e in supported:
        w.props(entity[e['Id']], ELEMENT_PSET, {'Id': e['Id']})  # Provenance is never written: import cannot trust it.
    return f, supported, unexported


def _schema_check(f):
    logger = ifcopenshell.validate.json_logger()
    ifcopenshell.validate.validate(f, logger, express_rules=True)
    if logger.statements:
        raise IfcAdapterError('ifc_schema_invalid', str(logger.statements)[:2000])


def export_project(project, output_path):
    """Write the BIM-IR project as IFC4. Refuses an existing output; publishes only a file that validates and reimports exactly."""
    output = Path(output_path)
    if output.exists() or output.is_symlink():
        raise IfcAdapterError('output_exists', str(output))
    f, supported, unexported = build_model(project)
    _schema_check(f)
    pending = output.with_suffix('.pending.ifc')
    try:
        with pending.open('x', encoding='utf-8'):
            pass
    except FileExistsError:
        raise IfcAdapterError('output_exists', f'{pending} (staging file left by an earlier run)') from None
    try:
        f.write(str(pending))
        back = import_ifc(pending)
        expected = {'Id': project['Id'], 'Revision': project['Revision'], 'Elements': [dict(e, Provenance=dict(OBSERVED)) for e in supported]}
        if back['unmapped'] or back['summary']['approximated'] or _shaped(back['project']) != _shaped(expected):
            raise IfcAdapterError('ifc_roundtrip_mismatch', 'the written IFC does not read back to the same BIM-IR; nothing was published')
        try:
            os.link(pending, output)  # Fails instead of replacing a file that appeared meanwhile.
        except FileExistsError:
            raise IfcAdapterError('output_exists', f'{output} appeared during export; it was not replaced') from None
    finally:
        if pending.exists():
            pending.unlink()
    return {'status': 'exported', 'path': str(output), 'elements': len(supported), 'unexported': unexported}


def canonical_data(path):
    """The STEP DATA section: the comparison used for export stability. The HEADER carries a write timestamp."""
    text = Path(path).read_bytes()
    start = text.index(b'\nDATA;')
    end = text.index(b'\nENDSEC;', start)
    return text[start:end]


# ---------------------------------------------------------------- Core-shaped JSON

def _core_number(value):
    # System.Text.Json writes integral doubles without a fraction (3, not 3.0), else the shortest round-trip form.
    if isinstance(value, float) and value.is_integer() and abs(value) < 1e15:
        return int(value)
    return value


def _shaped(project):
    return {'Id': project['Id'], 'Revision': project['Revision'], 'Elements': [
        {'Id': e['Id'], 'Kind': e['Kind'], 'GeometryMetres': [_core_number(float(v)) for v in e['GeometryMetres']],
         'Dependencies': list(e['Dependencies']), 'Provenance': {'Source': e['Provenance']['Source'], 'Approval': e['Provenance']['Approval']}}
        for e in project['Elements']]}


def dumps(report):
    return json.dumps(dict(report, project=_shaped(report['project'])), separators=(',', ':'), allow_nan=False)


def main(argv):
    try:
        if len(argv) == 3 and argv[0] == 'export':
            try:
                project = json.loads(Path(argv[1]).read_text(encoding='utf-8-sig'))
            except (OSError, ValueError, RecursionError) as error:
                raise IfcAdapterError('bim_ir_invalid', f'cannot read {argv[1]}: {type(error).__name__}: {error}') from None
            print(json.dumps(export_project(project, argv[2])))
            return 0
        if len(argv) == 2 and argv[0] == 'import':
            print(dumps(import_ifc(argv[1])))
            return 0
        raise IfcAdapterError('usage', 'ifc_import.py export PROJECT_JSON OUTPUT_IFC | import INPUT_IFC')
    except IfcAdapterError as error:
        print(json.dumps({'error': error.code, 'detail': error.detail}), file=sys.stderr)
        return 1
    except Exception as error:  # One JSON error line, never a traceback.
        print(json.dumps({'error': 'internal_error', 'detail': f'{type(error).__name__}: {error}'}), file=sys.stderr)
        return 1


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
