"""P8-12: a wall whose Body is one rectangle standing in the wall plane and extruded horizontally across its thickness
imports exactly like the same wall extruded vertically, with its doors and windows; other shapes keep a typed reason.

Fixtures are authored here with IfcOpenShell; no file from a real authoring tool is used. They are those of P8-10:
wall coordinates (s along, d across, h up) on a rotated storey, and a body at s 0 to 6, d -0.15 to 0.15, h 0 to 3.
"""
import math
import unittest

import test_import_horizontal_openings as horizontal
import test_import_wall_offset as offset
from test_import_horizontal_openings import DOOR, DOWN, HEIGHT, LENGTH, ROOT, THICKNESS, WALL, WINDOW
from test_import_thirdparty import Annotated, load, world_box

CENTRED, ON_A_FACE = [(0, 0), (LENGTH, 0)], [(0, 0.15), (LENGTH, 0.15)]
ALONG_THE_WALL = 'extruded along the wall'
# Without an Axis a wall runs in the sense its profile is drawn, in both forms. These two are drawn from s 6 to s 0.
DRAWN_BACKWARDS = ('profile Position offset and turned, no Axis', 'polyline profile, no Axis')


def standing(m, s=0.0, length=LENGTH, h=0.0, height=HEIGHT, d0=-0.15, d1=0.15, **changes):
    """The rectangle s to s + length, h to h + height, extruded across the wall from d0 to d1."""
    return m.through(s, h, length, height, d0, d1, **changes)


def lying(m, s=0.0, length=LENGTH, h=0.0, height=HEIGHT, d0=-0.15, d1=0.15):
    """The same box extruded vertically from its footprint."""
    return m.extrusion(m.rectangle((s + length / 2, (d0 + d1) / 2), length, d1 - d0), height, base=h)


def outline(m, points):
    """A polygon given by its (s, h) vertices, extruded across the wall."""
    return m.solid(m.polygon(m.polyline(points)), THICKNESS, (0, 0.15, 0), (0, -1, 0), (1, 0, 0))


def clipped(m, body, location, normal=None, ref=None):
    """`body` without what lies on the side of the plane its normal (up by default) points to."""
    space = m.f.create_entity('IfcHalfSpaceSolid', BaseSurface=m.f.create_entity('IfcPlane', Position=m.placement3(location, normal, ref)), AgreementFlag=False)
    return m.f.create_entity('IfcBooleanClippingResult', Operator='DIFFERENCE', FirstOperand=body, SecondOperand=space)


def forms(m):
    """name -> Body item: all of them the same 6 x 0.3 x 3 m box."""
    back = dict(axis=(0, -1, 0), ref=(1, 0, 0))  # local y is up, extruded towards -d
    mirrored = m.mapped(m.extrusion(m.rectangle((3, 1.5), LENGTH, HEIGHT), THICKNESS), (0, -0.15, 0), (1, 0, 0), (0, 1, 0))
    mirrored.MappingTarget.Axis2 = m.direction(0, 0, 1)
    return {
        'vertical': lying(m),
        'face to face': standing(m),
        'opposite sense': standing(m, location=(3, 0.15, 1.5), axis=(0, -1, 0)),
        'negative ExtrudedDirection': standing(m, location=(3, 0.15, 1.5), direction=DOWN),
        'height along XDim': m.solid(m.rectangle((0, 0), HEIGHT, LENGTH), THICKNESS, (3, -0.15, 1.5), (0, 1, 0), (0, 0, 1)),
        'profile Position offset and turned': m.solid(m.rectangle((3, 1.5), HEIGHT, LENGTH, ref=(0, 1)), THICKNESS, (0, 0.15, 0), **back),
        'polyline profile': outline(m, [(0, 0), (0, 3), (4, 3), (6, 3), (6, 0)]),
        'mapped horizontal solid': m.mapped(standing(m, -3, h=-1.5, d0=0, d1=0.3), (3, -0.15, 1.5), (1, 0, 0), (0, 0, 1)),
        'map turning a vertical solid': m.mapped(m.extrusion(m.rectangle((3, 1.5), LENGTH, HEIGHT), THICKNESS), (0, 0.15, 0), (1, 0, 0), (0, -1, 0)),
        'mirrored map': mirrored,
        # Not an elevation: the cross-section swept from end to end. Only the Axis tells it from a very thick wall.
        ALONG_THE_WALL: m.solid(m.rectangle((0, 1.5), THICKNESS, HEIGHT), LENGTH, (0, 0, 0), (1, 0, 0), (0, 1, 0)),
        ALONG_THE_WALL + ', backwards': m.solid(m.rectangle((0, -1.5), THICKNESS, HEIGHT), LENGTH, (6, 0, 0), (-1, 0, 0), (0, 1, 0)),
    }


class WallElevation(Annotated):
    maxDiff = None
    setUp, model, read = horizontal.HorizontalOpenings.setUp, horizontal.HorizontalOpenings.model, horizontal.HorizontalOpenings.read
    openings, assertPrism = offset.WallOffset.openings, offset.WallOffset.assertPrism

    @classmethod
    def setUpClass(cls):
        cls.ifc = load()
        (ROOT / '.bim/ifc-tests').mkdir(parents=True, exist_ok=True)

    def assertFormsImport(self, schema, scale):
        m = self.model(schema, scale)
        made = {}
        for where, axis in (('no Axis', None), ('Axis on the centreline', CENTRED), ('Axis on a face', ON_A_FACE)):
            for name, body in forms(m).items():
                if axis or not name.startswith(ALONG_THE_WALL):
                    wall = m.wall(body, axis)
                    made[f'{name}, {where}'] = wall, *self.openings(m, wall)
        for name, (wall, _, _) in made.items():  # The fixture is what it says: the kernel sees that box and its two holes.
            self.assertPrism(WALL, wall, name)
            self.assertAlmostEqual((LENGTH * HEIGHT - 0.9 * 2.1 - 1.2 * 1.5) * THICKNESS, world_box(wall)[2], places=6, msg=name)
        report, outcome = self.read(m)
        forwards = [WALL, DOOR, WINDOW]
        backwards = [[*g[2:4], *g[:2], *g[4:]] for g in forwards]
        self.assertEqual({name: backwards if name in DRAWN_BACKWARDS else forwards for name in made}, {name: [outcome(p) for p in products] for name, products in made.items()})
        self.assertEqual([], report['unmapped'])

    def test_ifc4_metre_forms_import_like_the_vertical_one(self):
        self.assertFormsImport('IFC4', 1)

    def test_ifc4_millimetre_forms_import_like_the_vertical_one(self):
        self.assertFormsImport('IFC4', 1000)

    def test_ifc2x3_millimetre_forms_import_like_the_vertical_one(self):
        self.assertFormsImport('IFC2X3', 1000)

    def test_object_placement_standing_in_the_wall_plane(self):
        m = self.model('IFC4', 1000)
        # The wall's own z runs across it, towards -d from s 0, d 0.15: the solid itself is a plain +Z extrusion.
        wall = m.wall(m.extrusion(m.rectangle((3, 1.5), LENGTH, HEIGHT), THICKNESS), [(0, 0, 0.15), (LENGTH, 0, 0.15)])
        wall.ObjectPlacement = m.local(m.level, (9.88, -3.91, 0), (0.8, -0.6, 0), (0.6, 0.8, 0))
        door, opening = m.fill(wall, [m.through(3.0, 0, 0.9, 2.1)], 'IfcDoor')
        opening.ObjectPlacement = m.local(m.level, (10, -4, 0), ref=(0.6, 0.8, 0))
        self.assertPrism(WALL, wall)
        _, outcome = self.read(m)
        self.assertEqual((WALL, DOOR), (outcome(wall), outcome(door)))

    def test_same_outcome_as_the_vertical_form(self):
        """The same box and Axis in both forms: same geometry, or same reason."""
        m = self.model('IFC4')
        across = {
            'just outside one face': [(0, 0.1501), (6, 0.1501)], 'well beside': [(0, 1), (6, 1)], 'starts too late': [(0.3001, 0.15), (6, 0.15)],
            'ends too early': [(0, 0), (5.6999, 0)], 'turned in plan': [(0, 0), (6, 0.1)], 'across the wall': [(3, -3), (3, 3)], 'tilted': [(0, 0.15, 0), (6, 0.15, 0.1)],
        }
        cases = {name: (dict(), axis) for name, axis in {**offset.ACCEPTED, **across, 'backwards': [(6, 0.15), (0, 0.15)]}.items()}
        stub = [(0, 0.15), (0.2, 0.15)]
        for name, box, axis in (
                ('base above the storey', dict(h=0.5), None), ('base below the storey', dict(h=-0.5), CENTRED), ('lower', dict(height=2.2), None),
                ('square in plan', dict(length=THICKNESS), None), ('shorter than thick', dict(length=0.2), stub), ('shorter than thick, limit', dict(length=0.2), [(0, 0.15), (0.5, 0.15)]),
                ('taller than long', dict(length=1.0), None)):
            cases[name] = box, axis
        made = {name: [m.wall(form(m, **box), axis) for form in (lying, standing)] for name, (box, axis) in cases.items()}
        _, outcome = self.read(m)
        self.assertEqual({name: outcome(vertical) for name, (vertical, _) in made.items()}, {name: outcome(wall) for name, (_, wall) in made.items()})
        wanted = {**{name: WALL for name in offset.ACCEPTED}, **{name: ['wall_axis_body_mismatch'] for name in across}, 'backwards': offset.REVERSED,
                  'base above the storey': ['wall_base_offset_unsupported'], 'base below the storey': ['wall_base_offset_unsupported'], 'lower': [*WALL[:4], 2.2, 0.3],
                  'square in plan': ['wall_axis_ambiguous'], 'shorter than thick': [6, 11, 5.84, 11.12, 3, 0.3], 'shorter than thick, limit': ['wall_axis_body_mismatch'],
                  'taller than long': [6, 11, 5.2, 11.6, 3, 0.3]}
        self.assertEqual(wanted, {name: outcome(wall) for name, (_, wall) in made.items()})

    def test_length_and_thickness_are_never_swapped(self):
        m = self.model('IFC4')
        # A swept side longer than the rectangle is a wall shorter than thick, or one extruded along its length.
        made = {'shorter than thick': m.wall(standing(m, length=0.2)), 'along': m.wall(forms(m)[ALONG_THE_WALL])}
        named = m.wall(forms(m)[ALONG_THE_WALL], [(3, -3), (3, 3)])
        report, outcome = self.read(m)
        self.assertEqual({name: ['unsupported_representation'] for name in made}, {name: outcome(wall) for name, wall in made.items()})
        self.assertEqual(['wall_axis_body_mismatch'], outcome(named))
        self.assertEqual(2, sum('without an Axis' in u['detail'] for u in report['unmapped']))

    def test_moved_wall_reads_the_same_in_both_forms_and_exports_stably(self):
        m = self.model('IFC4', 1000)
        box = dict(s=-0.3, length=6.4, d0=0, d1=0.3)  # beside the Axis and trimmed at both ends, as in P8-11
        wall = m.wall(lying(m, **box), CENTRED)
        door, window = self.openings(m, wall, 0.15)
        recess, _ = m.fill(wall, [m.through(4.5, 0.9, 0.6, 0.6, -0.15, 0.15)])
        vertical, _ = self.read(m)
        body = next(r for r in wall.Representation.Representations if r.RepresentationIdentifier == 'Body')
        body.Items = [standing(m, **box)]
        report, outcome = self.read(m)
        self.assertEqual(vertical, report)
        self.assertEqual(([6.15, 10.7, 1.03, 14.54, 3, 0.3], [3.51, 12.68, 2.79, 13.22, 0, 2.1], [5.11, 11.48, 4.15, 12.2, 0.9, 1.5], ['opening_partial_depth']),
                         tuple(outcome(p) for p in (wall, door, window, recess)))
        self.assertPrism(outcome(wall), wall)
        first, second = self.dir / 'first.ifc', self.dir / 'second.ifc'
        self.ifc.export_project(report['project'], first)
        back = self.ifc.import_ifc(first)
        self.assertEqual((report['project'], []), (back['project'], back['unmapped']))
        self.ifc.export_project(back['project'], second)
        self.assertEqual(self.ifc.canonical_data(first), self.ifc.canonical_data(second))

    def test_horizontal_clips_are_exact_and_other_clips_are_refused(self):
        m = self.model('IFC4', 1000)
        cut = m.wall(clipped(m, standing(m), (0, 0, 2.5)), ON_A_FACE)
        mapped = m.wall(m.mapped(clipped(m, clipped(m, standing(m, -3), (0, 0, 2.5)), (0, 0, 2.8)), (3, 0, 0), (1, 0, 0), (0, 0, 1)))
        door, window = self.openings(m, cut)
        raised = m.wall(clipped(m, standing(m), (0, 0, 0.5), (0, 0, -1)))
        refused = {name: m.wall(body, CENTRED) for name, body in {
            'sloped top': clipped(m, standing(m), (0, 0, 2.5), (-0.05, 0, 1)),
            'sloped top over an exact cut': clipped(m, clipped(m, standing(m), (0, 0, 2.8)), (0, 0, 2.5), (-0.05, 0, 1)),
            'end cut upright': clipped(m, standing(m), (5.5, 0, 0), (1, 0, 0), (0, 1, 0)),
        }.items()}
        report, outcome = self.read(m)
        low = [*WALL[:4], 2.5, 0.3]
        self.assertEqual((low, low, DOOR, WINDOW, ['wall_base_offset_unsupported']), tuple(outcome(p) for p in (cut, mapped, door, window, raised)))
        for wall in (cut, mapped):
            self.assertPrism(low, wall)
        self.assertEqual({name: ['unsupported_representation'] for name in refused}, {name: outcome(wall) for name, wall in refused.items()})
        self.assertEqual(0, report['summary']['approximated'])

    def test_other_shapes_stay_unsupported_with_a_typed_reason(self):
        m = self.model('IFC4')
        turned = (math.cos(math.radians(10)), 0, math.sin(math.radians(10)))
        cases = {
            # These polygons fill over 90% of their bounding rectangle: a footprint like that would be approximated.
            'gable': (outline(m, [(0, 0), (6, 0), (6, 2.5), (3, 3), (0, 2.5)]), 'unsupported_representation'),
            'sloped top': (outline(m, [(0, 0), (6, 0), (6, 3), (0, 2.8)]), 'unsupported_representation'),
            'notch': (outline(m, [(0, 0), (6, 0), (6, 3), (0.5, 3), (0.5, 2.5), (0, 2.5)]), 'unsupported_representation'),
            'turned in its own plane': (standing(m, ref=turned), 'unsupported_representation'),
            'sloping': (standing(m, axis=(0, 1, 0.2)), 'unsupported_representation'),
            'skewed ExtrudedDirection': (standing(m, direction=(0.2, 0, 1)), 'unsupported_representation'),
            'oblique to the Axis': (standing(m, axis=(0.6, 0.8, 0), ref=(0.8, -0.6, 0)), 'wall_axis_body_mismatch'),
            'vertical, extruded downwards': (m.solid(m.rectangle((3, 0), LENGTH, THICKNESS), HEIGHT, (0, 0, 3), (0, 0, 1), (1, 0, 0), direction=DOWN), 'unsupported_representation'),
        }
        made = {name: m.wall(body, CENTRED) for name, (body, _) in cases.items()}
        door, window = self.openings(m, made['gable'])
        report, outcome = self.read(m)
        self.assertEqual({name: [reason] for name, (_, reason) in cases.items()}, {name: outcome(wall) for name, wall in made.items()})
        self.assertEqual([['host_unknown']] * 2, [outcome(door), outcome(window)])
        self.assertEqual({'imported': 1, 'approximated': 0, 'unsupported': len(made) + 2}, report['summary'])


if __name__ == '__main__':
    unittest.main()
