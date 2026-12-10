"""P8-14: a wall whose Body is one faceted solid that is an upright box already cut by its openings imports exactly
like the uncut extruded wall with the same openings, doors and windows; any other cut mesh keeps a typed reason.

Fixtures are authored here with IfcOpenShell; no file from a real authoring tool is used. They are those of P8-10:
wall coordinates (s along, d across, h up) on a rotated storey, and a body at s 0 to 6, d -0.15 to 0.15, h 0 to 3.
A mesh is a list of faces; a face is a list of rings, its outline (counterclockwise seen from outside) and then its
holes (clockwise); a void is three ranges (s, d, h).
"""
import unittest

import ifcopenshell.guid

import test_import_faceted_boxes as faceted
import test_import_horizontal_openings as horizontal
import test_import_wall_offset as offset
from test_import_faceted_boxes import BODY, KINDS, UNSUPPORTED, Watched, box, halved
from test_import_horizontal_openings import DOOR, LENGTH, ROOT, WALL, WINDOW
from test_import_thirdparty import Annotated, load, world_box
from test_import_wall_elevation import CENTRED, ON_A_FACE, lying

THROUGH = BODY[1]
DOOR_VOID = (3.0, 3.9), THROUGH, (0, 2.1)
WINDOW_VOID = (1.0, 2.2), THROUGH, (0.9, 2.4)
SMALL = (4.5, 5.1), THROUGH, (0.9, 2.1)  # its head is as high as that of the door


# ---------------------------------------------------------------- meshes

def carved(*voids, body=BODY):
    """The surface of the body minus the voids, as the rectangles of the grid that all their sides make."""
    cuts = [sorted({v for r in (body, *voids) for v in r[axis]}) for axis in range(3)]

    def solid(cell):
        middle = []
        for axis, i in enumerate(cell):
            if not 0 <= i < len(cuts[axis]) - 1:
                return False
            middle.append((cuts[axis][i] + cuts[axis][i + 1]) / 2)

        def within(ranges):
            return all(lo < v < hi for v, (lo, hi) in zip(middle, ranges))
        return within(body) and not any(map(within, voids))

    faces = []
    for cell in ((i, j, k) for i in range(len(cuts[0]) - 1) for j in range(len(cuts[1]) - 1) for k in range(len(cuts[2]) - 1)):
        if not solid(cell):
            continue
        for axis in range(3):
            j, k = (axis + 1) % 3, (axis + 2) % 3
            for end in (0, 1):
                beside = list(cell)
                beside[axis] += 1 if end else -1
                if solid(beside):
                    continue
                ring = []
                for a, b in ((0, 0), (1, 0), (1, 1), (0, 1)):
                    p = [0.0] * 3
                    p[axis], p[j], p[k] = cuts[axis][cell[axis] + end], cuts[j][cell[j] + a], cuts[k][cell[k] + b]
                    ring.append(tuple(p))
                faces.append([ring if end else ring[::-1]])
    return faces


def sides_of(ring):
    return list(zip(ring, ring[1:] + ring[:1]))


def size_of(ring):
    """Twice the area of a plane ring, by its vector."""
    total = [0.0] * 3
    for a, b in sides_of(ring):
        for i in range(3):
            j, k = (i + 1) % 3, (i + 2) % 3
            total[i] += a[j] * b[k] - a[k] * b[j]
    return sum(v * v for v in total) ** 0.5


def straight(a, b, c):
    """Whether b lies on the straight axis-parallel way from a to c."""
    return sum(1 for x, y, z in zip(a, b, c) if not x == y == z) == 1


def merged(faces):
    """The same surface with one face for each connected plane part, holes as inner rings, and no needless vertex."""
    groups = []
    for (ring,) in faces:
        axis = next(i for i in range(3) if len({p[i] for p in ring}) == 1)
        edges, joined = set(sides_of(ring)), []
        for group in groups:
            (joined if group[0] == axis and any(e[::-1] in group[1] for e in edges) else []).append(group)
        groups = [g for g in groups if g not in joined] + [(axis, edges.union(*(g[1] for g in joined)))]
    result = []
    for _, edges in groups:
        after, rings = dict(e for e in sorted(edges) if e[::-1] not in edges), []
        while after:
            ring = [min(after)]
            while after[ring[-1]] != ring[0]:
                ring.append(after[ring[-1]])
            for p in ring:
                del after[p]
            rings.append(ring)
        result.append(sorted(rings, key=size_of, reverse=True))
    corners = {b for face in result for ring in face for a, b, c in zip(ring[-1:] + ring[:-1], ring, ring[1:] + ring[:1]) if not straight(a, b, c)}
    return [[[p for p in ring if p in corners] for ring in face] for face in result]


def scrambled(faces, *flips):
    """Faces in another order, each from another vertex; the rings at some places written the other way round."""
    result = []
    for i, face in enumerate(faces[::-1]):
        result.append([(ring[1:] + ring[:1])[::-1 if (i + n) % 3 in flips else 1] for n, ring in enumerate(face)])
    return result


def moved(faces, change):
    return [[[tuple(change(*p)) for p in ring] for ring in face] for face in faces]


# ---------------------------------------------------------------- IFC items

def brep(m, faces, shared=True):
    points = {}

    def loop(ring):
        return m.f.create_entity('IfcPolyLoop', Polygon=[points.setdefault(p, m.pt(*p)) if shared else m.pt(*p) for p in ring])

    made = [m.f.create_entity('IfcFace', Bounds=[m.f.create_entity('IfcFaceBound' if n else 'IfcFaceOuterBound', Bound=loop(ring), Orientation=True) for n, ring in enumerate(face)]) for face in faces]
    return m.f.create_entity('IfcFacetedBrep', Outer=m.f.create_entity('IfcClosedShell', CfsFaces=made))


def polygonal(m, faces, indirect=False):
    coordinates, numbers, pn = faceted.indexed(m, [ring for face in faces for ring in face], indirect)
    numbers, made = iter(numbers), []
    for face in faces:
        outline, *inner = [next(numbers) for _ in face]
        made.append(m.f.create_entity('IfcIndexedPolygonalFaceWithVoids', CoordIndex=outline, InnerCoordIndices=inner) if inner else m.f.create_entity('IfcIndexedPolygonalFace', CoordIndex=outline))
    return m.f.create_entity('IfcPolygonalFaceSet', Coordinates=coordinates, Closed=True, PnIndex=pn, Faces=made)


def triangulated(m, faces, **options):
    return faceted.triangulated(m, [ring for ring, in faces], **options)


def forms(m):
    """name -> voids -> Body item: the wall box without those voids."""
    result = {
        'brep': lambda *v: brep(m, carved(*v)),
        'brep with inner bounds': lambda *v: brep(m, merged(carved(*v))),
        'brep with inner bounds, points not shared': lambda *v: brep(m, merged(carved(*v)), shared=False),
        'brep of triangles': lambda *v: faceted.brep(m, faceted.triangles([ring for ring, in carved(*v)])),
        'mapped brep': lambda *v: m.mapped(brep(m, moved(merged(carved(*v)), lambda s, d, h: (s - 2, d + 1, h - 0.5))), (2, -1, 0.5), (1, 0, 0), (0, 0, 1)),
    }
    if m.schema != 'IFC2X3':
        result.update({
            'polygonal': lambda *v: polygonal(m, carved(*v)),
            'polygonal with voids': lambda *v: polygonal(m, merged(carved(*v))),
            'polygonal with voids, PnIndex': lambda *v: polygonal(m, merged(carved(*v)), indirect=True),
            'triangulated': lambda *v: triangulated(m, carved(*v)),
        })
    return result


def grid(n):
    """Window voids in n columns and n rows."""
    return [((6 * (i + 0.25) / n, 6 * (i + 0.75) / n), THROUGH, (3 * (k + 0.25) / n, 3 * (k + 0.75) / n)) for i in range(n) for k in range(n)]


class CutWalls(Annotated):
    maxDiff = None
    setUp, model, read = horizontal.HorizontalOpenings.setUp, horizontal.HorizontalOpenings.model, horizontal.HorizontalOpenings.read
    openings, assertPrism = offset.WallOffset.openings, offset.WallOffset.assertPrism
    assertOutcomes = faceted.FacetedBoxes.assertOutcomes

    @classmethod
    def setUpClass(cls):
        cls.ifc = load()
        (ROOT / '.bim/ifc-tests').mkdir(parents=True, exist_ok=True)

    def pierce(self, m, wall, *voids):
        """An opening filled by a window for each void."""
        return [m.fill(wall, [lying(m, s[0], s[1] - s[0], h[0], h[1] - h[0], *d)])[0] for s, d, h in voids]

    def assertFormsImport(self, schema, scale):
        m = self.model(schema, scale)
        made = {}
        for name, form in forms(m).items():
            for where, axis in (('no Axis', None), ('Axis on the centreline', CENTRED), ('Axis on a face', ON_A_FACE)):
                wall = m.wall(form(DOOR_VOID, WINDOW_VOID), axis)
                # The fixture is what it says, before any opening is cut again: the kernel sees the box and its two holes.
                self.assertPrism(WALL, wall, name)
                self.assertAlmostEqual((6 * 3 - 0.9 * 2.1 - 1.2 * 1.5) * 0.3, world_box(wall)[2], places=6, msg=name)
                made[f'{name}, {where}'] = wall, *self.openings(m, wall)
        report, outcome = self.read(m)
        self.assertOutcomes({name: [WALL, DOOR, WINDOW] for name in made}, {name: [outcome(p) for p in products] for name, products in made.items()})
        self.assertEqual([], report['unmapped'])

    def test_ifc4_metre_forms_import_like_the_uncut_wall(self):
        self.assertFormsImport('IFC4', 1)

    def test_ifc4_millimetre_forms_import_like_the_uncut_wall(self):
        self.assertFormsImport('IFC4', 1000)

    def test_ifc2x3_millimetre_forms_import_like_the_uncut_wall(self):
        self.assertFormsImport('IFC2X3', 1000)

    def test_the_whole_report_is_that_of_the_uncut_extruded_wall(self):
        """Doors and windows at the ends, on the base, under the top, aligned; one opening without a fill."""
        m = self.model('IFC4', 1000)
        voids = [DOOR_VOID, WINDOW_VOID, SMALL, ((0, 0.8), THROUGH, (0, 2.1)), ((5.5, 6), THROUGH, (1, 2)), ((1.0, 2.2), THROUGH, (2.6, 3)), ((1.0, 2.2), THROUGH, (0, 0.4))]
        wall = m.wall(lying(m), CENTRED)
        self.openings(m, wall)
        m.fill(wall, [m.through(4.5, 0.9, 0.6, 1.2, -1, 0.15)])  # sticks out of one face
        m.fill(wall, [lying(m, 0, 0.8, 0, 2.1, -0.2, 0.3)], 'IfcDoor')
        m.fill(wall, [faceted.brep(m, box((5.5, 6), (-0.2, 0.2), (1, 2)))])
        self.pierce(m, wall, voids[5])
        bare = m.create('IfcOpeningElement', 'not filled')
        bare.ObjectPlacement = m.local(wall, (0, 0, 0))
        m.assign(bare, m.representation([lying(m, 1.0, 1.2, 0, 0.4)]))
        m.create('IfcRelVoidsElement', 'voids', RelatingBuildingElement=wall, RelatedOpeningElement=bare)
        extruded, outcome = self.read(m)
        self.assertEqual((WALL, 'no_bim_ir_kind', 8), (outcome(wall), extruded['unmapped'][0]['reason'], len(extruded['project']['Elements'])))
        body = next(b for b in wall.Representation.Representations if b.RepresentationIdentifier == 'Body')
        whole = {name: form for name, form in forms(m).items() if 'inner bounds' in name or 'voids' in name}
        self.assertEqual(4, len(whole))  # the other forms would have more face corners than are read
        for name, form in whole.items():
            body.Items = [form(*voids)]
            report, _ = self.read(m)
            self.assertEqual(extruded, report, name)
        first = self.dir / 'first.ifc'
        self.ifc.export_project(report['project'], first)
        back = self.ifc.import_ifc(first)
        self.assertEqual((report['project'], []), (back['project'], back['unmapped']))

    def test_face_order_and_sense_decide_nothing(self):
        m = self.model('IFC4', 1000)
        made = {}
        for name, faces in (('rectangles', carved(DOOR_VOID, WINDOW_VOID)), ('whole faces', merged(carved(DOOR_VOID, WINDOW_VOID)))):
            for flips in ((), (0,), (1, 2), (0, 1, 2)):
                for make in (brep, polygonal):
                    made[name, flips, make.__name__] = m.wall(make(m, scrambled(faces, *flips)))
        for wall in made.values():
            self.openings(m, wall)
        _, outcome = self.read(m)
        self.assertOutcomes({name: WALL for name in made}, {name: outcome(wall) for name, wall in made.items()})

    def test_an_uncut_mesh_with_openings_reads_as_before(self):
        m = self.model('IFC4')
        made = {kind: m.wall(faceted.written(m, kind, box(*BODY))) for kind in KINDS}
        for wall in made.values():
            self.openings(m, wall)
            self.pierce(m, wall, ((5, 5.5), (-0.15, 0), (1, 2)), ((1.5, 2.5), THROUGH, (1, 2)))  # a recess, and an overlap
        # A face in two parts, one inside the other, has a hole although the wall has none.
        near, plug = next([ring] for ring in box(*BODY) if all(p[1] == -0.15 for p in ring)), [(1, -0.15, 1), (2, -0.15, 1), (2, -0.15, 2), (1, -0.15, 2)]
        ringed = [[ring] for ring in box(*BODY) if [ring] != near] + [near + [plug[::-1]], [plug]]
        made['inner bound'] = m.wall(brep(m, ringed))
        self.openings(m, made['inner bound'])
        _, outcome = self.read(m)
        self.assertOutcomes({**{kind: WALL for kind in KINDS}, 'inner bound': UNSUPPORTED}, {name: outcome(wall) for name, wall in made.items()})

    def test_any_other_cut_mesh_is_refused(self):
        m = self.model('IFC4', 1000)
        s, d, h = BODY
        window, full = carved(WINDOW_VOID), merged(carved(WINDOW_VOID))
        far = [(1, 0.15, 0.9), (1, 0.15, 2.4), (2.2, 0.15, 2.4), (2.2, 0.15, 0.9)]
        lid = halved([far])[0]
        elsewhere = next(i for i, (ring,) in enumerate(window) if {p[0] for p in ring} == {2.2, 6} and {p[1] for p in ring} == {0.15} and {p[2] for p in ring} == {0.9, 2.4})
        off, covers = 'neither on a side of its box', 'covers one of the openings'

        def shifted(by, where):
            return moved(window, lambda *p: (p[0] + by, p[1], p[2]) if where(p) else p)

        cases = {  # name -> (faces, openings, what the detail says)
            'a hole without an opening': (carved(WINDOW_VOID, SMALL), [WINDOW_VOID], off),
            'a hole elsewhere than its opening': (window, [((2.5, 3.7), *WINDOW_VOID[1:])], off),
            'a hole where two openings leave a pier': (carved(((1, 4), THROUGH, (1, 2))), [((1, 2), THROUGH, (1, 2)), ((3, 4), THROUGH, (1, 2))], off),
            'two holes joined along a line of the openings': (carved(((1, 3), THROUGH, (1, 2))), [((1, 2), THROUGH, (1, 2)), ((3, 4), THROUGH, (1, 2))], off),
            'an opening without its hole': (window, [WINDOW_VOID, SMALL], covers),
            'an opening without its hole, whole faces': (full, [WINDOW_VOID, SMALL], covers),
            'a door opening without its notch': (window, [WINDOW_VOID, DOOR_VOID], covers),
            'a hole larger than its opening': (window, [((1.001, 2.2), *WINDOW_VOID[1:])], off),
            'a hole smaller than its opening': (window, [((0.999, 2.2), *WINDOW_VOID[1:])], off),
            'a recess': (carved(((1, 2.2), (-0.15, 0.05), (0.9, 2.4))), [WINDOW_VOID], off),
            'a recess with its opening': (carved(((1, 2.2), (-0.15, 0.05), (0.9, 2.4))), [((1, 2.2), (-0.15, 0.05), (0.9, 2.4))], 'whole thickness'),
            'a hole whose opening is a recess': (window, [((1, 2.2), (-0.15, 0.05), (0.9, 2.4))], 'whole thickness'),
            'a hole that narrows half way': (carved(((1, 2.2), (-0.15, 0), (0.9, 2.4)), ((1.2, 2), THROUGH, (0.9, 2.4))), [WINDOW_VOID], off),
            'a hidden cavity': (carved(WINDOW_VOID, ((4, 5), (-0.1, 0.1), (1, 2))), [WINDOW_VOID], off),
            'a recess in the top': (carved(WINDOW_VOID, ((4, 5), (-0.1, 0.1), (2.5, 3))), [WINDOW_VOID], off),
            'an L-shaped hole': (carved(WINDOW_VOID, ((2.2, 2.6), THROUGH, (0.9, 1.5))), [((1, 2.6), THROUGH, (0.9, 2.4))], off),
            'a trapezoidal hole': (shifted(0.2, lambda p: p[::2] == (1, 2.4)), [WINDOW_VOID], off),
            'oblique jambs': (shifted(0.1, lambda p: p[1] > 0 and p[0] in (1, 2.2) and p[2] in (0.9, 2.4)), [WINDOW_VOID], off),
            'a hole off by 0.01 mm': (shifted(1e-5, lambda p: p[::2] in ((1, 2.4), (1, 0.9))), [WINDOW_VOID], off),
            'touching openings': (carved(((1, 3), THROUGH, (1, 2))), [((1, 2), THROUGH, (1, 2)), ((2, 3), THROUGH, (1, 2))], 'touch or overlap'),
            'openings touching at a corner': (carved(((1, 2), THROUGH, (1, 2))), [((1, 2), THROUGH, (1, 2)), ((2, 3), THROUGH, (2, 2.5))], 'touch or overlap'),
            'overlapping openings': (carved(((1, 3), THROUGH, (1, 2))), [((1, 2.5), THROUGH, (1, 2)), ((2, 3), THROUGH, (1, 2))], 'touch or overlap'),
            'the same opening twice': (window, [WINDOW_VOID, WINDOW_VOID], 'touch or overlap'),
            'an opening inside another': (window, [WINDOW_VOID, ((1.2, 2), THROUGH, (1, 2))], 'touch or overlap'),
            'an opening as high as the wall': (carved(((2, 3), THROUGH, h)), [((2, 3), THROUGH, h)], 'divides it'),
            'an opening as long as the wall': (carved((s, THROUGH, (1, 2))), [(s, THROUGH, (1, 2))], 'divides it'),
            'an opening past the end': (carved(((5, 6), THROUGH, (1, 2))), [((5, 6.5), THROUGH, (1, 2))], 'outside the box'),
            'an opening below the base': (carved(DOOR_VOID), [((3, 3.9), THROUGH, (-0.1, 2.1))], 'outside the box'),
            'an opening beside the wall': (window, [((1, 2.2), (0.5, 1), (0.9, 2.4))], 'whole thickness'),
            'a side missing': (window[1:], [WINDOW_VOID], 'exactly two faces'),
            'a side twice': (window + window[:1], [WINDOW_VOID], 'exactly two faces'),
            'a side twice, once turned round': (window + [[window[0][0][::-1]]], [WINDOW_VOID], 'exactly two faces'),
            'the mesh twice, divided differently': (window + [halved(face) for face in window], [WINDOW_VOID], 'overlap'),
            'a solid in the hole': (window + [halved([ring]) for ring in box(*WINDOW_VOID)], [WINDOW_VOID], covers),
            'a bar across the hole': (window + [[ring] for ring in box((1.5, 1.6), d, (0.9, 2.4))], [WINDOW_VOID], off),
            'a lid that a misplaced inner bound balances': ([face + [lid] if i == elsewhere else face for i, face in enumerate(window)] + [[lid[::-1]]], [WINDOW_VOID], covers),
            'a face that is all hole': (full + [[lid, lid[::-1]]], [WINDOW_VOID], 'no area'),
            'a sloping top': (moved(window, lambda a, b, c: (a, b, c - a / 100 if c == 3 else c)), [WINDOW_VOID], off),
            'leaning': (moved(window, lambda a, b, c: (a, b + c / 10, c)), [WINDOW_VOID], 'whole thickness'),
        }
        made, said, kept = {}, {}, []
        for name, (faces, voids, detail) in cases.items():
            for make in (brep, polygonal):
                wall = made[make.__name__, name] = m.wall(make(m, faces), CENTRED)
                kept += self.pierce(m, wall, *voids)
                said[make.__name__, name] = detail
        # Openings that are no box square to the wall, or no IfcOpeningElement at all.
        turned = made['opening turned in the wall plane'] = m.wall(brep(m, window), CENTRED)
        m.fill(turned, [m.through(1.0, 0.9, 1.2, 1.5, ref=(0.8, 0, 0.6))])
        oblique = made['oblique opening'] = m.wall(brep(m, window), CENTRED)
        m.fill(oblique, [lying(m, 1, 1.2, 0.9, 1.5, -0.9, 0.9)], placement=((0, 0, 0), None, (1, 0.1, 0)))
        double = made['opening of two solids'] = m.wall(brep(m, window), CENTRED)
        m.fill(double, [lying(m, 1, 0.6, 0.9, 1.5), lying(m, 1.6, 0.6, 0.9, 1.5)])
        other = made['another feature'] = m.wall(brep(m, window), CENTRED)
        feature = m.create('IfcVoidingFeature', 'notch')
        feature.ObjectPlacement = m.local(other, (0, 0, 0))
        m.assign(feature, m.representation([lying(m, 1, 1.2, 0.9, 1.5)]))
        m.create('IfcRelVoidsElement', 'voids', RelatingBuildingElement=other, RelatedOpeningElement=feature)
        said.update({'opening turned in the wall plane': 'not a rectangle with', 'oblique opening': 'not a rectangle with', 'opening of two solids': 'cannot be read', 'another feature': 'not an IfcOpeningElement'})
        made['no openings'], said['no openings'] = m.wall(brep(m, window), CENTRED), 'not a rectangular box'
        made['no openings, inner bounds'], said['no openings, inner bounds'] = m.wall(brep(m, full), CENTRED), 'a face with a hole'
        report, outcome = self.read(m)
        self.assertOutcomes({name: UNSUPPORTED for name in made}, {name: outcome(wall) for name, wall in made.items()})
        self.assertEqual([['host_unknown']] * len(kept), [outcome(fill) for fill in kept])
        details = {u['global_id']: u['detail'] for u in report['unmapped']}
        self.assertOutcomes(said, {name: said[name] if said[name] in details[wall.GlobalId] else details[wall.GlobalId] for name, wall in made.items()})

    def test_coordinates_within_tolerance_are_read(self):
        m = self.model('IFC4')
        made = {}
        for noise in (4e-7, -4e-7):
            faces = moved(carved(WINDOW_VOID), lambda a, b, c, noise=noise: (a + noise if (a, c) == (1, 2.4) else a, b, c))
            made[noise] = m.wall(brep(m, faces), CENTRED)
            window, = self.pierce(m, made[noise], WINDOW_VOID)
            made[noise, 'window'] = window
        _, outcome = self.read(m)
        self.assertOutcomes({name: WINDOW if isinstance(name, tuple) else WALL for name in made}, {name: outcome(p) for name, p in made.items()})

    def test_mesh_size_and_number_of_openings_are_bounded(self):
        m = self.model('IFC4')
        most = m.wall(brep(m, merged(carved(*grid(6)))), CENTRED)  # 2 x 37 rings, 36 x 4 + 4 sides: 888 corners
        windows = self.pierce(m, most, *grid(6))
        beyond = m.wall(brep(m, merged(carved(*grid(7)))), CENTRED)
        self.pierce(m, beyond, *grid(7))
        crowded = m.wall(brep(m, carved(WINDOW_VOID)), CENTRED)
        for _ in range(129):
            opening = m.f.create_entity('IfcOpeningElement', GlobalId=ifcopenshell.guid.new())
            m.f.create_entity('IfcRelVoidsElement', GlobalId=ifcopenshell.guid.new(), RelatingBuildingElement=crowded, RelatedOpeningElement=opening)
        report, outcome = self.read(m)
        self.assertEqual((WALL, UNSUPPORTED, UNSUPPORTED), (outcome(most), outcome(beyond), outcome(crowded)))
        self.assertEqual([6, 2], [len(outcome(windows[0])), report['summary']['unsupported'] - 49 - 129])
        details = {u['global_id']: u['detail'] for u in report['unmapped']}
        self.assertIn('at most 1024 face corners', details[beyond.GlobalId])
        self.assertIn('at most 128', details[crowded.GlobalId])

    def test_holes_are_counted_before_coordinates(self):
        m = self.model('IFC4')
        reader, faces = self.ifc.Reader(m.f), merged(carved(WINDOW_VOID))
        pierced = next(i for i, face in enumerate(faces) if len(face) == 2)

        def attempt(item):
            log = []
            with self.assertRaises(self.ifc.Unmappable) as caught:
                reader._mesh_box(Watched(item, log), self.ifc.IDENTITY, 'wall')
            return caught.exception.detail, [a for a in log if a in ('Coordinates', 'CoordList', 'PnIndex')]

        for inner in ([[1, 2, 3]] * 350, [[1, 2, 3] * 350], [[1, 2, 3] * 100] * 4):
            item = polygonal(m, faces, indirect=True)
            item.Faces[pierced].InnerCoordIndices = inner
            said, log = attempt(item)
            self.assertIn('at most 1024 face corners', said)
            self.assertEqual([], log)
        item = brep(m, faces)
        face = item.Outer.CfsFaces[pierced]
        face.Bounds = [*face.Bounds] * 200
        self.assertIn('at most 1024 face corners', attempt(item)[0])


if __name__ == '__main__':
    unittest.main()
