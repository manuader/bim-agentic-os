"""P8-13: a wall, opening or space whose Body is one faceted solid (IfcFacetedBrep, IfcPolygonalFaceSet or
IfcTriangulatedFaceSet) that is exactly a closed box with two horizontal faces imports exactly like the same element
extruded vertically; any other mesh keeps a typed reason.

Fixtures are authored here with IfcOpenShell; no file from a real authoring tool is used. They are those of P8-10:
wall coordinates (s along, d across, h up) on a rotated storey, and a body at s 0 to 6, d -0.15 to 0.15, h 0 to 3.
A mesh is a list of faces; a face is a list of points, counterclockwise seen from outside.
"""
import math
import random
import unittest

import ifcopenshell.api.aggregate

import test_import_horizontal_openings as horizontal
import test_import_wall_offset as offset
from test_import_horizontal_openings import DOOR, HEIGHT, LENGTH, ROOT, THICKNESS, WALL, WINDOW
from test_import_thirdparty import Annotated, derived, load, world_box
from test_import_wall_elevation import CENTRED, ON_A_FACE, clipped, lying

UNSUPPORTED = ['unsupported_representation']
BODY = (0, LENGTH), (-THICKNESS / 2, THICKNESS / 2), (0, HEIGHT)
KINDS = 'IfcFacetedBrep', 'IfcPolygonalFaceSet', 'IfcTriangulatedFaceSet'


# ---------------------------------------------------------------- meshes

def box(*cuts):
    """The surface of a box cut at the given s, d and h values (first and last are its sides), as rectangles."""
    faces = []
    for axis in range(3):
        j, k = (axis + 1) % 3, (axis + 2) % 3
        for side in (0, -1):
            for j0, j1 in zip(cuts[j], cuts[j][1:]):
                for k0, k1 in zip(cuts[k], cuts[k][1:]):
                    face = []
                    for a, b in ((j0, k0), (j1, k0), (j1, k1), (j0, k1)):
                        p = [0.0] * 3
                        p[axis], p[j], p[k] = cuts[axis][side], a, b
                        face.append(tuple(p))
                    faces.append(face if side else face[::-1])
    return faces


def triangles(faces):
    return [[face[0], face[i], face[i + 1]] for face in faces for i in range(1, len(face) - 1)]


def halved(faces, where=lambda a, b: True):
    """Every edge (`where` true) with an extra vertex in its middle, in both faces that share it."""
    return [[p for a, b in zip(face, face[1:] + face[:1]) for p in ((a, tuple((x + y) / 2 for x, y in zip(a, b))) if where(a, b) else (a,))] for face in faces]


def joined(faces, *which):
    """The given faces as one, by their common outline."""
    edges = {edge for i in which for edge in zip(faces[i], faces[i][1:] + faces[i][:1])}
    after = dict(edge for edge in edges if edge[::-1] not in edges)
    outline = [min(after)]
    while after[outline[-1]] != outline[0]:
        outline.append(after[outline[-1]])
    return [face for i, face in enumerate(faces) if i not in which] + [outline]


def side(faces, axis, value):
    """Indices of the faces lying on a plane."""
    return [i for i, face in enumerate(faces) if all(p[axis] == value for p in face)]


def without(faces, *which):
    return [face for i, face in enumerate(faces) if i not in which]


def moved(faces, change):
    return [[tuple(change(*p)) for p in face] for face in faces]


def shuffled(faces, seed, flip):
    """The same mesh with faces, first vertices and (with `flip`) the sense of some faces in another order."""
    rng, result = random.Random(seed), []
    for face in faces:
        start = rng.randrange(len(face))
        face = face[start:] + face[:start]
        result.append(face[::-1] if flip and rng.random() < 0.5 else face)
    rng.shuffle(result)
    return result


# ---------------------------------------------------------------- IFC items

def shell(m, faces, shared=True, against=()):
    """An IfcClosedShell; `against` lists faces written backwards with IfcFaceBound.Orientation FALSE."""
    points = {}

    def point(p):
        return points.setdefault(p, m.pt(*p)) if shared else m.pt(*p)

    made = []
    for i, face in enumerate(faces):
        loop = m.f.create_entity('IfcPolyLoop', Polygon=[point(p) for p in (face[::-1] if i in against else face)])
        made.append(m.f.create_entity('IfcFace', Bounds=[m.f.create_entity('IfcFaceOuterBound', Bound=loop, Orientation=i not in against)]))
    return m.f.create_entity('IfcClosedShell', CfsFaces=made)


def brep(m, faces, **options):
    return m.f.create_entity('IfcFacetedBrep', Outer=shell(m, faces, **options))


def indexed(m, faces, indirect=False):
    """(point list, 1-based faces, PnIndex); `indirect` goes through a PnIndex into a list with unused points."""
    order = sorted({p for face in faces for p in face})
    number = {p: i + 1 for i, p in enumerate(order)}
    listed, pn = order, None
    if indirect:
        listed = [(99, 99, 99), *order[::-1], (-99, 0, 0)]
        pn = [listed.index(p) + 1 for p in order]
    coordinates = m.f.create_entity('IfcCartesianPointList3D', CoordList=[[float(v * m.scale) for v in p] for p in listed])
    return coordinates, [[number[p] for p in face] for face in faces], pn


def polygonal(m, faces, closed=True, indirect=False):
    coordinates, numbers, pn = indexed(m, faces, indirect)
    return m.f.create_entity('IfcPolygonalFaceSet', Coordinates=coordinates, Closed=closed, PnIndex=pn,
                             Faces=[m.f.create_entity('IfcIndexedPolygonalFace', CoordIndex=n) for n in numbers])


def triangulated(m, faces, closed=True, indirect=False):
    coordinates, numbers, pn = indexed(m, triangles(faces), indirect)
    return m.f.create_entity('IfcTriangulatedFaceSet', Coordinates=coordinates, Closed=closed, CoordIndex=numbers, PnIndex=pn)


def written(m, kind, faces, **options):
    return dict(zip(KINDS, (brep, polygonal, triangulated)))[kind](m, faces, **options)


def forms(m):
    """name -> (s, d, h) ranges -> Body item, all of them that box, with consistently oriented faces."""
    def halves(r):
        return [(a, a + (b - a) * 0.4, b) for a, b in r]

    def ell(r):
        faces = box(*halves(r))
        return joined(faces, *side(faces, 1, r[1][0])[:3])

    result = {
        'extruded': lambda *r: lying(m, r[0][0], r[0][1] - r[0][0], r[2][0], r[2][1] - r[2][0], *r[1]),
        'brep': lambda *r: brep(m, box(*r)),
        'brep, points not shared': lambda *r: brep(m, box(*r), shared=False),
        'brep, some bounds written backwards': lambda *r: brep(m, box(*r), against=(1, 2, 5)),
        'brep of triangles': lambda *r: brep(m, triangles(box(*r))),
        'brep in coplanar parts': lambda *r: brep(m, box(*halves(r))),
        'brep with an L-shaped part': lambda *r: brep(m, ell(r)),
        'brep with collinear vertices': lambda *r: brep(m, halved(box(*r))),
        'mapped brep': lambda *r: m.mapped(brep(m, moved(box(*r), lambda s, d, h: (s - 2, d + 1, h - 0.5))), (2, -1, 0.5), (1, 0, 0), (0, 0, 1)),
        'mapped brep standing up': lambda *r: m.mapped(brep(m, moved(box(*r), lambda s, d, h: (s, h, -d))), (0, 0, 0), (1, 0, 0), (0, -1, 0)),
    }
    if m.schema != 'IFC2X3':
        result.update({
            'polygonal': lambda *r: polygonal(m, box(*r)),
            'polygonal with an L-shaped part': lambda *r: polygonal(m, ell(r)),
            'triangulated': lambda *r: triangulated(m, box(*r)),
            'triangulated in coplanar parts': lambda *r: triangulated(m, box(*halves(r))),
            'mapped triangulated': lambda *r: m.mapped(triangulated(m, moved(box(*r), lambda s, d, h: (s - 2, d, h))), (2, 0, 0), (1, 0, 0), (0, 0, 1)),
        })
    return result


class Watched:
    """An entity that writes down which of its attributes, and of its point list, are converted."""

    def __init__(self, entity, log):
        self._entity, self._log = entity, log

    def __getattr__(self, name):
        value = getattr(self._entity, name)
        if name in ('is_a', 'id'):
            return value
        self._log.append(name)
        return Watched(value, self._log) if name == 'Coordinates' else value


def held(value):
    """How many leaves the lists and dictionaries of a value hold."""
    if isinstance(value, dict):
        return sum(map(held, value.values()))
    return sum(map(held, value)) if isinstance(value, (list, tuple, set)) else 1


class FacetedBoxes(Annotated):
    maxDiff = None
    setUp, model, read = horizontal.HorizontalOpenings.setUp, horizontal.HorizontalOpenings.model, horizontal.HorizontalOpenings.read
    openings, assertPrism = offset.WallOffset.openings, offset.WallOffset.assertPrism

    @classmethod
    def setUpClass(cls):
        cls.ifc = load()
        (ROOT / '.bim/ifc-tests').mkdir(parents=True, exist_ok=True)

    def assertOutcomes(self, wanted, actual):
        """Only what differs, so that an annotation can hold it."""
        self.assertEqual(wanted.keys(), actual.keys())
        self.assertEqual({k: v for k, v in wanted.items() if v != actual[k]}, {k: v for k, v in actual.items() if v != wanted[k]})

    def space(self, m, *representations, location=(1, 2, 0), ref=None):
        space = m.create('IfcSpace', 'space')
        ifcopenshell.api.aggregate.assign_object(m.f, products=[space], relating_object=m.level)
        space.ObjectPlacement = m.local(m.level, location, ref=ref)
        m.assign(space, *representations)
        return space

    def assertFormsImport(self, schema, scale):
        m = self.model(schema, scale)
        made = {}
        for name, form in forms(m).items():
            for where, axis in (('no Axis', None), ('Axis on the centreline', CENTRED), ('Axis on a face', ON_A_FACE)):
                wall = m.wall(form(*BODY), axis)
                door, _ = m.fill(wall, [form((3.0, 3.9), (-0.2, 0.25), (0, 2.1))], 'IfcDoor', OverallWidth=0.9, OverallHeight=2.1)
                window, _ = m.fill(wall, [form((1.0, 2.2), (-0.15, 0.4), (0.9, 2.4))], OverallWidth=1.2, OverallHeight=1.5)
                made[f'{name}, {where}'] = wall, door, window
        for name, (wall, _, _) in made.items():  # The fixture is what it says: the kernel sees that box and its two holes.
            self.assertPrism(WALL, wall, name)
            self.assertAlmostEqual((LENGTH * HEIGHT - 0.9 * 2.1 - 1.2 * 1.5) * THICKNESS, world_box(wall)[2], places=6, msg=name)
        spaces = {name: self.space(m, m.representation([form((0, 4), (0, 3), (0, 2.5))])) for name, form in forms(m).items()}
        for name, space in spaces.items():
            lo, hi, volume = world_box(space)
            for wanted, actual in zip((-3, 2, 3.2, 0, 6, 5.7, 30), (*lo, *hi, volume)):
                self.assertAlmostEqual(wanted, actual, places=6, msg=name)
        report, outcome = self.read(m)
        self.assertOutcomes({name: [WALL, DOOR, WINDOW] for name in made}, {name: [outcome(p) for p in products] for name, products in made.items()})
        self.assertOutcomes({name: [-3, 2, 3, 4] for name in spaces}, {name: outcome(space) for name, space in spaces.items()})
        self.assertEqual([], report['unmapped'])

    def test_ifc4_metre_forms_import_like_the_extruded_one(self):
        self.assertFormsImport('IFC4', 1)

    def test_ifc4_millimetre_forms_import_like_the_extruded_one(self):
        self.assertFormsImport('IFC4', 1000)

    def test_ifc2x3_millimetre_forms_import_like_the_extruded_one(self):
        self.assertFormsImport('IFC2X3', 1000)

    def test_face_order_and_sense_closed_flag_and_pnindex(self):
        m = self.model('IFC4', 1000)
        faces = box((0, 2.5, 6), BODY[1], (0, 3))
        made = {}
        for seed in range(4):
            for kind in KINDS:
                made[kind, seed] = m.wall(written(m, kind, shuffled(faces, seed, flip=True)))
        for kind in KINDS:
            made[kind, 'inside out'] = m.wall(written(m, kind, [face[::-1] for face in faces]))
        for kind in KINDS[1:]:
            made[kind, 'Closed FALSE'] = m.wall(written(m, kind, faces, closed=False))
            made[kind, 'Closed not given'] = m.wall(written(m, kind, faces, closed=None))
            made[kind, 'PnIndex'] = m.wall(written(m, kind, faces, indirect=True))
        _, outcome = self.read(m)
        self.assertOutcomes({name: WALL for name in made}, {name: outcome(wall) for name, wall in made.items()})

    def test_without_an_axis_the_wall_runs_along_the_first_axis_of_its_mesh(self):
        """Never by vertex order: towards +x of the mesh coordinates, or +y when its length is square to x."""
        m = self.model('IFC4')
        faces, back = box(*BODY), offset.REVERSED
        made = {
            'x': (m.wall(brep(m, faces)), WALL),
            # 36.87 degrees further in plan the wall runs along world -x.
            'x, turned in plan': (m.wall(brep(m, moved(faces, lambda s, d, h: (0.8 * s - 0.6 * d, 0.6 * s + 0.8 * d, h)))), [6, 11, 0, 11, 3, 0.3]),
            'placement turned round': (m.wall(brep(m, moved(faces, lambda s, d, h: (6 - s, -d, h)))), back),
            'map turned round': (m.wall(m.mapped(brep(m, faces), (6, 0, 0), (-1, 0, 0), (0, 0, 1))), back),
            'y': (m.wall(brep(m, moved(faces, lambda s, d, h: (-d, s, h)))), WALL),
        }
        made['placement turned round'][0].ObjectPlacement = m.local(m.level, (13.6, 0.8, 0), ref=(-0.6, -0.8, 0))
        made['y'][0].ObjectPlacement = m.local(m.level, (10, -4, 0), ref=(0.8, -0.6, 0))
        _, outcome = self.read(m)
        self.assertOutcomes({name: wanted for name, (_, wanted) in made.items()}, {name: outcome(wall) for name, (wall, _) in made.items()})

    def test_coordinate_noise_does_not_turn_a_short_wall_round(self):
        """Half a metre along +y of the mesh, its far end off by up to 0.001 mm: the sense is that of the exact mesh."""
        m = self.model('IFC4')
        made = {}
        for kind in KINDS:
            for noise in (-1e-6, -6e-7, 0, 6e-7, 1e-6):
                faces = moved(box((0, 0.5), (-0.1, 0.1), BODY[2]), lambda s, d, h: (-d + noise * s / 0.5, s, h))
                made[kind, noise] = m.wall(written(m, kind, faces))
                made[kind, noise].ObjectPlacement = m.local(m.level, (10, -4, 0), ref=(0.8, -0.6, 0))
        _, outcome = self.read(m)
        for name, wall in made.items():
            for wanted, actual in zip([6, 11, 5.6, 11.3, 3, 0.2], outcome(wall)):
                self.assertAlmostEqual(wanted, actual, delta=3e-6, msg=name)

    def test_same_outcome_as_the_extruded_form(self):
        """The same box and Axis in both forms: same geometry, or same reason."""
        m = self.model('IFC4', 1000)
        cases = {name: (BODY, axis) for name, axis in {
            **offset.ACCEPTED, 'backwards': [(6, 0.15), (0, 0.15)], 'just outside one face': [(0, 0.1501), (6, 0.1501)], 'starts too late': [(0.3001, 0.15), (6, 0.15)],
            'turned in plan': [(0, 0), (6, 0.1)], 'across the wall': [(3, -3), (3, 3)], 'tilted': [(0, 0.15, 0), (6, 0.15, 0.1)]}.items()}
        s, d, h = BODY
        cases.update({
            'base above the storey': ((s, d, (0.5, 3.5)), None), 'base below the storey': ((s, d, (-0.5, 2.5)), CENTRED), 'square in plan': (((0, 0.3), d, h), None),
            'shorter than thick': (((0, 0.2), d, h), None), 'shorter than thick, Axis': (((0, 0.2), d, h), [(0, 0.15), (0.2, 0.15)]), 'taller than long': (((0, 1), d, h), None),
            'too far away': (((1e6, 1e6 + 6), d, h), None)})
        twins = {name: m.wall(lying(m, r[0][0], r[0][1] - r[0][0], r[2][0], r[2][1] - r[2][0], *r[1]), axis) for name, (r, axis) in cases.items()}
        made = {(kind, name): m.wall(written(m, kind, box(*r)), axis) for kind in KINDS for name, (r, axis) in cases.items()}
        window = (1.0, 2.2), (-0.2, 0.2), (0.9, 2.4)
        through = {'recess': (window[0], (-0.15, 0.05), window[2]), 'beside the wall': (window[0], (0.5, 1), window[2]), 'past the end': ((5.5, 6.7), *window[1:]),
                   'above the top': (window[0], window[1], (2, 3.5)), 'through': window}
        for name, r in through.items():
            twins['opening', name] = m.fill(m.wall(), [lying(m, r[0][0], r[0][1] - r[0][0], r[2][0], r[2][1] - r[2][0], *r[1])])[0]
            for kind in KINDS:
                made[kind, ('opening', name)] = m.fill(m.wall(), [written(m, kind, box(*r))])[0]
        askew = dict(placement=((0, 0, 0), None, (1, 0.1, 0)))
        twins['opening', 'askew'] = m.fill(m.wall(), [lying(m, 1, 1.2, 0.9, 1.5, -0.9, 0.9)], **askew)[0]
        for kind in KINDS:
            made[kind, ('opening', 'askew')] = m.fill(m.wall(), [written(m, kind, box(window[0], (-0.9, 0.9), window[2]))], **askew)[0]
        _, outcome = self.read(m)
        expected = {name: outcome(twin) for name, twin in twins.items()}
        self.assertOutcomes({(kind, name): expected[name] for kind, name in made}, {name: outcome(product) for name, product in made.items()})
        wanted = {'backwards': offset.REVERSED, 'across the wall': ['wall_axis_body_mismatch'], 'base above the storey': ['wall_base_offset_unsupported'], 'square in plan': ['wall_axis_ambiguous'],
                  'too far away': ['coordinate_out_of_range'], ('opening', 'recess'): ['opening_partial_depth'], ('opening', 'beside the wall'): ['opening_outside_host'],
                  ('opening', 'askew'): ['opening_not_aligned_with_host'], ('opening', 'through'): WINDOW}
        self.assertOutcomes(wanted, {name: expected[name] for name in wanted})

    def test_moved_wall_reads_the_same_in_every_form_and_exports_stably(self):
        m = self.model('IFC4', 1000)
        r = (-0.3, 6.1), (0, 0.3), (0, 3)  # beside the Axis and trimmed at both ends, as in P8-11
        wall = m.wall(forms(m)['extruded'](*r), CENTRED)
        self.openings(m, wall, 0.15)
        m.fill(wall, [m.through(4.5, 0.9, 0.6, 0.6, -0.15, 0.15)])
        extruded, _ = self.read(m)
        body = next(b for b in wall.Representation.Representations if b.RepresentationIdentifier == 'Body')
        for kind in KINDS:
            body.Items = [written(m, kind, box(*r))]
            report, outcome = self.read(m)
            self.assertEqual(extruded, report, kind)
        self.assertEqual([6.15, 10.7, 1.03, 14.54, 3, 0.3], outcome(wall))
        first, second = self.dir / 'first.ifc', self.dir / 'second.ifc'
        self.ifc.export_project(report['project'], first)
        back = self.ifc.import_ifc(first)
        self.assertEqual((report['project'], []), (back['project'], back['unmapped']))
        self.ifc.export_project(back['project'], second)
        self.assertEqual(self.ifc.canonical_data(first), self.ifc.canonical_data(second))

    def test_spaces_keep_their_rules_and_their_footprint(self):
        m = self.model('IFC4')
        room = box((0, 4), (0, 3), (0, 2.5))
        corner = [(0, 0), (4, 0), (4, 2), (2, 2), (2, 3), (0, 3)]
        ell = [[(*p, 2.5) for p in corner], [(*p, 0) for p in corner[::-1]], *([(*a, 0), (*b, 0), (*b, 2.5), (*a, 2.5)] for a, b in zip(corner, corner[1:] + corner[:1]))]
        made, wanted = {}, {}

        def footprint():
            return m.representation([m.polyline([(0, 0), (4, 0), (4, 3), (0, 3)])], 'FootPrint', 'Curve2D', m.footprint_context)

        for kind in KINDS:
            cases = {
                'rotated': (room, dict(ref=(0.6, 0.8, 0)), ['room_not_rectangular']), 'quarter turn': (room, dict(ref=(0, 1, 0)), [-4, -1, 4, 3]),
                'raised': (room, dict(location=(1, 2, 0.1)), ['space_base_offset_unsupported']), 'L-shaped': (ell, {}, UNSUPPORTED), 'open': (without(room, 2), {}, UNSUPPORTED),
            }
            for name, (faces, placement, outcome) in cases.items():
                made[kind, name], wanted[kind, name] = self.space(m, m.representation([written(m, kind, faces)]), **placement), outcome
            for name, faces in (('L-shaped', ell), ('open', without(room, 2)), ('flat', moved(room, lambda x, y, z: (x, y, 0)))):
                # As before: a Body that is not read leaves the FootPrint, which is.
                made[kind, name, 'FootPrint'], wanted[kind, name, 'FootPrint'] = self.space(m, m.representation([written(m, kind, faces)]), footprint()), [-3, 2, 3, 4]
            # A box Body is read, so its own rules decide: the FootPrint does not stand in for a raised or rotated one.
            for name, placement in (('raised', dict(location=(1, 2, 0.1))), ('rotated', dict(ref=(0.6, 0.8, 0)))):
                made[kind, name, 'FootPrint'] = self.space(m, m.representation([written(m, kind, room)]), footprint(), **placement)
                wanted[kind, name, 'FootPrint'] = wanted[kind, name]
        for name, placement in (('raised', dict(location=(1, 2, 0.1))), ('rotated', dict(ref=(0.6, 0.8, 0)))):
            made['extruded', name, 'FootPrint'] = self.space(m, m.representation([forms(m)['extruded']((0, 4), (0, 3), (0, 2.5))]), footprint(), **placement)
            wanted['extruded', name, 'FootPrint'] = wanted[KINDS[0], name]
        broken = polygonal(m, room)
        broken.Faces[0].CoordIndex = (1, 2, 99)
        made['bad index', 'FootPrint'], wanted['bad index', 'FootPrint'] = self.space(m, m.representation([broken]), footprint()), [-3, 2, 3, 4]
        _, outcome = self.read(m)
        self.assertOutcomes(wanted, {name: outcome(space) for name, space in made.items()})

    def test_a_mesh_that_is_not_exactly_a_closed_upright_box_is_refused(self):
        m = self.model('IFC4', 1000)
        plain, (s, d, h) = box(*BODY), BODY
        bottom, top = side(plain, 2, 0)[0], side(plain, 2, 3)[0]
        middle = (3, 0, 1.5)
        t0, t1, t2, t3 = plain[top]
        between = tuple((x + y) / 2 for x, y in zip(t0, t1))
        nudged = {f'one corner moved by 0.01 mm along {"sdh"[axis]}': moved(plain, lambda *p, axis=axis: [v + (1e-5 if i == axis and p == (6, 0.15, 3) else 0) for i, v in enumerate(p)]) for axis in range(3)}
        cut = [(0, 0), (6, 0), (6, 2.5), (3, 3), (0, 2.5)]
        gable = [[(a, -0.15, b) for a, b in cut], [(a, 0.15, b) for a, b in cut[::-1]], *([(a0, 0.15, b0), (a1, 0.15, b1), (a1, -0.15, b1), (a0, -0.15, b0)] for (a0, b0), (a1, b1) in zip(cut, cut[1:] + cut[:1]))]
        cases = {  # name -> (faces, what the detail says)
            'a missing side': (without(plain, top), 'exactly two faces'),
            'a missing triangle': (without(triangles(plain), 3), 'exactly two faces'),
            'a duplicated side': (plain + [plain[top]], 'exactly two faces'),
            'one side twice and another missing': (without(plain, bottom) + [plain[top]], 'exactly two faces'),
            'the box twice': (plain + plain, 'exactly two faces'),
            'an inner diagonal face': (plain + [[(0, -0.15, 0), (6, -0.15, 0), (6, 0.15, 3), (0, 0.15, 3)]], 'exactly two faces'),
            'a vertex on an edge of one face only': ([halved([face])[0] if i == top else face for i, face in enumerate(plain)], 'exactly two faces'),
            'a sliver closing that gap': (without(plain, top) + [[t2, t3, t0, between, t1], [t0, between, t1]], 'no area'),
            'a side dented to the middle': (without(plain, top) + [[a, b, middle] for a, b in zip(plain[top], plain[top][1:] + plain[top][:1])], 'not a rectangular box'),
            'a second box beside it': (plain + box((7, 8), d, h), 'not a rectangular box'),
            'a second box inside it': (plain + box((1, 2), (-0.1, 0.1), (1, 2)), 'not a rectangular box'),
            'the box twice, divided differently': (plain + box((0, 3, 6), (-0.15, 0, 0.15), (0, 1, 3)), 'overlap'),
            'a gable': (gable, 'not a rectangular box'),
            'a wedge': (moved(plain, lambda a, b, c: (a, b, c if a == 0 else c * 0.9)), 'not a rectangular box'),
            'tilted': (moved(plain, lambda a, b, c: (a, 0.8 * b - 0.6 * c, 0.6 * b + 0.8 * c)), 'not a rectangular box'),
            'leaning': (moved(plain, lambda a, b, c: (a + c / 10, b, c)), 'not a rectangular box'),
            'a parallelogram in plan': (moved(plain, lambda a, b, c: (a + b, b, c)), 'not a rectangular box'),
            'flat': (moved(plain, lambda a, b, c: (a, 0, c)), 'fewer than three'),
            'flat upright sheets': ([plain[i] for i in side(plain, 1, 0.15)] + [plain[side(plain, 1, 0.15)[0]][::-1]], 'no volume'),
            **{name: (faces, 'not a rectangular box') for name, faces in nudged.items()},
        }
        made, said = {}, {}
        for kind in KINDS:
            for name, (faces, detail) in cases.items():
                made[kind, name], said[kind, name] = m.wall(written(m, kind, faces), CENTRED), detail
        door, window = self.openings(m, made[KINDS[0], 'a gable'])
        # Closed, every edge in two faces, but a skin folded back on itself: half of the box is covered twice, the rest not.
        skin, again = (without(faces, *side(faces, 0, 3)) for faces in (box((0, 3), d, h), box((0, 1, 3), d, h)))
        again = halved(again, lambda a, b: a[0] == b[0] < 3)
        made['folded'], said['folded'] = m.wall(brep(m, skin + [face[::-1] for face in again]), CENTRED), 'overlap'
        within = {name: m.wall(written(m, KINDS[0], moved(plain, lambda *p, axis=axis: [v + (4e-7 if i == axis and p == (6, 0.15, 3) else 0) for i, v in enumerate(p)])), CENTRED) for axis, name in enumerate('sdh')}
        report, outcome = self.read(m)
        self.assertOutcomes({name: UNSUPPORTED for name in made}, {name: outcome(wall) for name, wall in made.items()})
        details = {u['global_id']: u['detail'] for u in report['unmapped']}
        self.assertOutcomes(said, {name: said[name] if said[name] in details[wall.GlobalId] else details[wall.GlobalId] for name, wall in made.items()})
        self.assertEqual([['host_unknown']] * 2, [outcome(door), outcome(window)])
        for name, wall in within.items():  # 0.0004 mm is inside the importer's tolerance
            for wanted, actual in zip(WALL, outcome(wall)):
                self.assertAlmostEqual(wanted, actual, delta=1e-6, msg=name)

    def test_faces_and_shells_that_are_not_plain_polygons_are_refused(self):
        m = self.model('IFC4')
        plain, hole = box(*BODY), [(1, -0.15, 1), (2, -0.15, 1), (2, -0.15, 2), (1, -0.15, 2)]
        near = side(plain, 1, -0.15)[0]

        def pierced(faces):
            """One more bound in the near face."""
            item = brep(m, faces)
            loop = m.f.create_entity('IfcPolyLoop', Polygon=[m.pt(*p) for p in hole])
            face = item.Outer.CfsFaces[near]
            face.Bounds = [*face.Bounds, m.f.create_entity('IfcFaceBound', Bound=loop, Orientation=True)]
            return item

        def with_voids():
            coordinates, numbers, _ = indexed(m, plain + [hole])
            faces = [m.f.create_entity('IfcIndexedPolygonalFace', CoordIndex=n) for n in numbers[:-1]]
            faces[near] = m.f.create_entity('IfcIndexedPolygonalFaceWithVoids', CoordIndex=numbers[near], InnerCoordIndices=[numbers[-1]])
            return m.f.create_entity('IfcPolygonalFaceSet', Coordinates=coordinates, Closed=True, Faces=faces)

        def changed(item, **attributes):
            for name, value in attributes.items():
                setattr(item, name, value)
            return item

        last, zero, inner = polygonal(m, plain), polygonal(m, plain), polygonal(m, plain)
        last.Faces[0].CoordIndex, zero.Faces[0].CoordIndex = (1, 2, 9), (0, 1, 2)
        inner.PnIndex = (1, 2, 3, 4, 5, 6, 7, 9)
        numbers = triangulated(m, plain).CoordIndex
        needle = polygonal(m, plain)
        needle.Faces = [*needle.Faces, m.f.create_entity('IfcIndexedPolygonalFace', CoordIndex=(1, 2, 1))]
        items = {
            'inner bound': [pierced(plain)], 'inner bound with its reveals': [pierced(plain + [[a, b, (b[0], 0.15, b[2]), (a[0], 0.15, a[2])] for a, b in zip(hole, hole[1:] + hole[:1])])],
            'inner indices': [with_voids()], 'brep with voids': [m.f.create_entity('IfcFacetedBrepWithVoids', Outer=shell(m, plain), Voids=[shell(m, box((1, 2), (-0.1, 0.1), (1, 2)))])],
            'index past the points': [last], 'index zero': [zero], 'PnIndex past the points': [inner], 'a face of two points': [needle],
            'triangle index past the points': [changed(triangulated(m, plain), CoordIndex=((1, 2, 9), *numbers[1:]))], 'PnIndex shorter than the indices': [changed(triangulated(m, plain), PnIndex=(1, 2, 3))],
            'two solids': [brep(m, box((0, 3), *BODY[1:])), brep(m, box((3, 6), *BODY[1:]))],
            'horizontally clipped': [clipped(m, brep(m, plain), (0, 0, 2.5))], 'clipped by a slope': [clipped(m, brep(m, plain), (0, 0, 2.5), (-0.05, 0, 1))],
            'clipped, then mapped': [m.mapped(clipped(m, polygonal(m, plain), (0, 0, 2.5)), (0, 0, 0), (1, 0, 0), (0, 0, 1))],
            'tilted by its map': [m.mapped(brep(m, plain), (0, 0, 0), (1, 0, 0), (0, 0.1, 1))],
        }
        made = {}
        for name, body in items.items():
            made[name] = m.wall(axis=CENTRED)
            next(b for b in made[name].Representation.Representations if b.RepresentationIdentifier == 'Body').Items = body
        report, outcome = self.read(m)
        self.assertOutcomes({name: UNSUPPORTED for name in made}, {name: outcome(wall) for name, wall in made.items()})
        self.assertEqual({'imported': 1, 'approximated': 0, 'unsupported': len(made)}, report['summary'])

    def test_mesh_size_is_bounded(self):
        m = self.model('IFC4')

        def grid(n):  # 2n2 + 4n rectangles
            return box([6 * i / n for i in range(n + 1)], BODY[1], [3 * i / n for i in range(n + 1)])

        largest = {kind: m.wall(written(m, kind, grid(n)), CENTRED) for kind, n in zip(KINDS, (10, 10, 8))}
        beyond = {kind: m.wall(written(m, kind, grid(n)), CENTRED) for kind, n in zip(KINDS, (11, 11, 9))}
        beyond['many'] = m.wall(triangulated(m, grid(60)), CENTRED)
        long = halved(halved(halved(halved(halved(halved(box(*BODY)))))))  # six faces of 256 vertices
        beyond['long faces'] = m.wall(polygonal(m, long), CENTRED)
        report, outcome = self.read(m)
        self.assertOutcomes({kind: WALL for kind in largest}, {kind: outcome(wall) for kind, wall in largest.items()})
        self.assertOutcomes({name: UNSUPPORTED for name in beyond}, {name: outcome(wall) for name, wall in beyond.items()})
        self.assertEqual([True] * len(beyond), ['at most 1024' in u['detail'] for u in report['unmapped']])

    def test_counts_are_checked_before_coordinates_and_lists_are_not_kept(self):
        m = self.model('IFC4')
        reader, plain = self.ifc.Reader(m.f), box(*BODY)
        before = held({k: v for k, v in vars(reader).items() if k != 'f'})

        def attempt(item):
            log = []
            try:
                reader._mesh_box(Watched(item, log), self.ifc.IDENTITY, 'wall')
                said = 'read'
            except self.ifc.Unmappable as problem:
                said = problem.detail
            return said, log

        def padded(item, **lists):
            """Points that no face uses, and a PnIndex when asked for."""
            points = [list(p) for p in item.Coordinates.CoordList]
            item.Coordinates.CoordList = points + [[0.0, 0.0, 0.0]] * (lists.get('points', len(points)) - len(points))
            if 'indirect' in lists:
                item.PnIndex = [*range(1, 9), *[1] * (lists['indirect'] - 8)]
            return item

        many = box([6 * i / 40 for i in range(41)], BODY[1], [3 * i / 40 for i in range(41)])
        long = plain
        for _ in range(6):
            long = halved(long)
        for make in (polygonal, triangulated):
            for name, faces in (('faces', many), ('corners', long)):
                said, log = attempt(make(m, faces, indirect=True))
                self.assertIn('at most 1024 face corners', said, (make.__name__, name))
                self.assertEqual([], [a for a in log if a in ('Coordinates', 'CoordList', 'PnIndex')], (make.__name__, name))
            said, log = attempt(padded(make(m, plain), indirect=8193))
            self.assertIn('at most 8192', said)
            self.assertNotIn('CoordList', log)
            self.assertEqual('read', attempt(padded(make(m, plain), points=8192, indirect=8192))[0])
            long_list = padded(make(m, plain), points=8193)
            said, log = attempt(long_list)
            self.assertIn('at most 8192', said)
            self.assertEqual(1, log.count('CoordList'))
            # Its length is remembered, not its points: no other solid that shares the list converts it again.
            again, log = attempt(long_list)
            self.assertEqual((said, 0), (again, log.count('CoordList')))
            self.assertEqual('read', attempt(make(m, plain))[0])
            beyond = make(m, plain)
            beyond.PnIndex = [1, 2, 3, 4, 5, 6, 7, 9]
            self.assertIn('outside its point list', attempt(beyond)[0])
        for faces in (many, long):
            self.assertIn('at most 1024 face corners', attempt(brep(m, faces))[0])
        self.assertEqual('read', attempt(brep(m, plain))[0])
        self.assertLess(held({k: v for k, v in vars(reader).items() if k != 'f'}) - before, 64)


if __name__ == '__main__':
    unittest.main()
