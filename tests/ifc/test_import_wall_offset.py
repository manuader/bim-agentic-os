"""P8-11: a wall whose body is parallel to its Axis but beside it (reference line on a face or between layers), or a
little longer or shorter than it (joined walls), imports as the exact prism of its body, with its doors and windows.

Fixtures are authored here with IfcOpenShell; no file from a real authoring tool is used. They are those of P8-10:
wall coordinates (s along, d across, h up) on a rotated storey, and a body at s 0 to 6, d -0.15 to 0.15, h 0 to 3.
Except in the test of a moved body, the Axis is what moves, so every accepted wall has the same expected geometry.
"""
import unittest

import test_import_horizontal_openings as horizontal
from test_import_horizontal_openings import ACROSS, ALONG, DOOR, HEIGHT, LENGTH, ROOT, START, THICKNESS, WALL, WINDOW, kernel_bounds
from test_import_thirdparty import Annotated, derived, load, world_box

REVERSED = [*WALL[2:4], *WALL[:2], *WALL[4:]]
# Axis -> why it still describes the body. Half the thickness is 0.15 m, one thickness 0.3 m.
ACCEPTED = {
    'on one face': [(0, 0.15), (6, 0.15)],
    'on the other face': [(0, -0.15), (6, -0.15)],
    'between layers': [(0, 0.05), (6, 0.05)],
    'centred, one thickness short at both ends': [(0.3, 0), (5.7, 0)],
    'centred, one thickness long at both ends': [(-0.3, 0), (6.3, 0)],
    'on a face and slid by one thickness': [(0.3, 0.15), (6.3, 0.15)],
    'on a face and short at one end': [(0, -0.15), (5.85, -0.15)],
}


def bounds_of(geometry):
    """The box a BIM-IR wall stands for, in the wall coordinates of `kernel_bounds`."""
    ax, ay, bx, by, height, thickness = geometry
    ends = [(x - START[0], y - START[1]) for x, y in ((ax, ay), (bx, by))]
    s = sorted(x * ALONG[0] + y * ALONG[1] for x, y in ends)
    d = sorted(x * ACROSS[0] + y * ACROSS[1] for x, y in ends)
    return [tuple(s), (d[0] - thickness / 2, d[1] + thickness / 2), (0, height)]


class WallOffset(Annotated):
    maxDiff = None
    setUp, model, read = horizontal.HorizontalOpenings.setUp, horizontal.HorizontalOpenings.model, horizontal.HorizontalOpenings.read

    @classmethod
    def setUpClass(cls):
        cls.ifc = load()
        (ROOT / '.bim/ifc-tests').mkdir(parents=True, exist_ok=True)

    def assertPrism(self, geometry, wall, name=None):
        for wanted, actual in zip(kernel_bounds(wall), bounds_of(geometry)):
            for a, b in zip(wanted, actual):
                self.assertAlmostEqual(a, b, places=6, msg=name)

    def openings(self, m, wall, d=0):
        """The P8-10 door, extruded horizontally face to face, and window, extruded vertically, at `d` across."""
        door, _ = m.fill(wall, [m.through(3.0, 0, 0.9, 2.1, d - 0.15, d + 0.15)], 'IfcDoor', OverallWidth=0.9, OverallHeight=2.1)
        window, _ = m.fill(wall, [m.extrusion(m.rectangle((1.6, d), 1.2, 0.3), 1.5, base=0.9)], OverallWidth=1.2, OverallHeight=1.5)
        return door, window

    def assertAxesImport(self, schema, scale):
        m = self.model(schema, scale)
        made = {}
        for name, axis in ACCEPTED.items():
            wall = m.wall(axis=axis)
            made[name] = wall, *self.openings(m, wall)
        report, outcome = self.read(m)
        self.assertEqual({name: [WALL, DOOR, WINDOW] for name in made}, {name: [outcome(p) for p in products] for name, products in made.items()})
        self.assertEqual([], report['unmapped'])
        for name, (wall, _, _) in made.items():
            self.assertPrism(outcome(wall), wall, name)

    def test_ifc4_metre_axes_give_the_body(self):
        self.assertAxesImport('IFC4', 1)

    def test_ifc4_millimetre_axes_give_the_body(self):
        self.assertAxesImport('IFC4', 1000)

    def test_ifc2x3_millimetre_axes_give_the_body(self):
        self.assertAxesImport('IFC2X3', 1000)

    def test_direction_is_that_of_the_axis_and_position_that_of_the_body(self):
        m = self.model('IFC4')
        backwards = m.wall(axis=[(6, 0.15), (0, 0.15)])
        _, window = self.openings(m, backwards)
        # 0.1 mm askew over 6 m is within the alignment tolerance: the body still gives the exact line.
        askew = m.wall(axis=[(0, 0.15), (6, 0.1499)])
        stub = m.wall(m.extrusion(m.rectangle((0.1, 0), 0.2, THICKNESS), HEIGHT), [(0, 0.15), (0.2, 0.15)])
        # Within a micrometre of the centre the Axis points are kept, as before P8-11.
        centred = m.wall(axis=[(0, 4e-7), (6, 4e-7)])
        _, outcome = self.read(m)
        self.assertEqual({
            'backwards': REVERSED, 'its window': [*WINDOW[2:4], *WINDOW[:2], *WINDOW[4:]], 'askew': WALL,
            'shorter than thick': [6, 11, 5.84, 11.12, 3, 0.3], 'centred': [5.99999976, 10.99999968, 1.19999976, 14.59999968, 3, 0.3],
        }, {'backwards': outcome(backwards), 'its window': outcome(window), 'askew': outcome(askew), 'shorter than thick': outcome(stub), 'centred': outcome(centred)})

    def test_mapped_axis_and_body(self):
        m = self.model('IFC4', 1000)
        turned = ((6, 0, 0), (-1, 0, 0), (0, 0, 1))  # the type's s runs back from the far end and its d is mirrored
        wall = m.wall(m.mapped(m.extrusion(m.rectangle((3, 0), LENGTH, THICKNESS), HEIGHT), *turned))
        m.assign(wall, m.representation([m.mapped(m.polyline([(0, 0.15), (5.8, 0.15)], closed=False), *turned)], 'Axis', 'MappedRepresentation', m.axis_context))
        door, _ = self.openings(m, wall)
        _, outcome = self.read(m)
        self.assertEqual((REVERSED, [*DOOR[2:4], *DOOR[:2], *DOOR[4:]]), (outcome(wall), outcome(door)))
        self.assertPrism(outcome(wall), wall)

    def test_clipped_and_mitred_bodies(self):
        m = self.model('IFC4')
        face = [(0.2, 0.15), (5.8, 0.15)]

        def clipped(location, axis=None):
            space = m.f.create_entity('IfcHalfSpaceSolid', BaseSurface=m.f.create_entity('IfcPlane', Position=m.placement3(location, axis)), AgreementFlag=False)
            return m.f.create_entity('IfcBooleanClippingResult', Operator='DIFFERENCE', FirstOperand=m.extrusion(m.rectangle((3, 0), LENGTH, THICKNESS), HEIGHT), SecondOperand=space)

        cut = m.wall(clipped((0, 0, 2.5)), face)
        sloped = m.wall(clipped((0, 0, 2.5), (-0.05, 0, 1)), face)
        mitred = m.wall(m.extrusion(m.polygon(m.polyline([(0, -0.15), (6, -0.15), (5.8, 0.15), (0.2, 0.15)])), HEIGHT), face)
        report, outcome = self.read(m)
        self.assertEqual([*WALL[:4], 2.5, 0.3], outcome(cut))
        self.assertPrism(outcome(cut), cut)
        self.assertEqual((['boolean_clipping_ignored'], ['profile_bounding_rectangle']), (outcome(sloped), outcome(mitred)))
        elements = {e['Id']: e['GeometryMetres'] for e in report['project']['Elements']}
        self.assertEqual([WALL, WALL], [elements[derived(m.project.GlobalId, wall.GlobalId)] for wall in (sloped, mitred)])

    def test_moved_body_with_door_and_window_exports_and_reads_back(self):
        m = self.model('IFC4', 1000)
        # Placed on its reference line (s 0 to 6, d 0); the body lies at s -0.3 to 6.1, d 0 to 0.3.
        wall = m.wall(m.extrusion(m.rectangle((2.9, 0.15), 6.4, THICKNESS), HEIGHT), [(0, 0), (LENGTH, 0)])
        door, window = self.openings(m, wall, 0.15)
        halfway, _ = m.fill(wall, [m.through(4.5, 0.9, 0.6, 0.6, -0.15, 0.15)])  # centred on the Axis: it stops inside the wall
        report, outcome = self.read(m)
        self.assertEqual(([6.15, 10.7, 1.03, 14.54, 3, 0.3], [3.51, 12.68, 2.79, 13.22, 0, 2.1], [5.11, 11.48, 4.15, 12.2, 0.9, 1.5], ['opening_partial_depth']),
                         tuple(outcome(p) for p in (wall, door, window, halfway)))
        self.assertPrism(outcome(wall), wall)
        first, second = self.dir / 'first.ifc', self.dir / 'second.ifc'
        self.ifc.export_project(report['project'], first)
        back = self.ifc.import_ifc(first)
        self.assertEqual((report['project'], []), (back['project'], back['unmapped']))
        self.ifc.export_project(back['project'], second)
        self.assertEqual(self.ifc.canonical_data(first), self.ifc.canonical_data(second))

    def test_an_axis_that_does_not_describe_the_body_stays_a_mismatch(self):
        m = self.model('IFC4')
        made = {name: m.wall(axis=axis) for name, axis in {
            'just outside one face': [(0, 0.1501), (6, 0.1501)],
            'just outside the other face': [(0, -0.1501), (6, -0.1501)],
            'well beside': [(0, 1), (6, 1)],
            'body starts more than one thickness after it': [(-0.3001, 0.15), (6, 0.15)],
            'body starts more than one thickness before it': [(0.3001, 0.15), (6, 0.15)],
            'body ends more than one thickness after it': [(0, 0), (5.6999, 0)],
            'same length, slid too far': [(0.3001, 0), (6.3001, 0)],
            'turned in plan': [(0, 0), (6, 0.1)],
            'across the wall': [(3, -3), (3, 3)],
            'tilted': [(0, 0.15, 0), (6, 0.15, 0.1)],
        }.items()}
        report, outcome = self.read(m)
        self.assertEqual({name: ['wall_axis_body_mismatch'] for name in made}, {name: outcome(wall) for name, wall in made.items()})
        self.assertEqual({'imported': 1, 'approximated': 0, 'unsupported': len(made)}, report['summary'])

    def test_vertical_openings_need_not_be_centred_on_the_body(self):
        m = self.model('IFC4')

        def face_aligned():
            return m.wall(m.extrusion(m.rectangle((3, 0.15), LENGTH, THICKNESS), HEIGHT), [(0, 0), (LENGTH, 0)])  # body at d 0 to 0.3

        def vertical(wall, near, far):
            middle, depth = (near + far) / 2, far - near
            return (m.fill(wall, [m.extrusion(m.rectangle((3.45, middle), 0.9, depth), 2.1)], 'IfcDoor', OverallWidth=0.9, OverallHeight=2.1)[0],
                    m.fill(wall, [m.extrusion(m.rectangle((1.6, middle), 1.2, depth), 1.5, base=0.9)], OverallWidth=1.2, OverallHeight=1.5)[0])

        through = {}
        for name, near, far in (('centred', 0, 0.3), ('centred on the Axis', -0.4, 0.4), ('up to the far face', -0.3, 0.3), ('from the Axis outwards', 0, 1)):
            wall = face_aligned()
            through[name] = wall, vertical(wall, near, far)
        wall = face_aligned()
        through['horizontal'] = wall, (m.fill(wall, [m.through(3.0, 0, 0.9, 2.1, -0.4, 0.4)], 'IfcDoor')[0], m.fill(wall, [m.through(1.0, 0.9, 1.2, 1.5, -0.4, 0.4)])[0])
        blocked = {name: (vertical(face_aligned(), near, far), reason) for name, near, far, reason in (
            ('recess centred on the Axis', -0.15, 0.15, 'opening_partial_depth'), ('0.1 mm short of the far face', -0.4, 0.2999, 'opening_partial_depth'),
            ('recess inside the wall', 0.1, 0.2, 'opening_partial_depth'),
            ('beside the wall', -0.5, -0.1, 'opening_outside_host'), ('touching a face', -0.3, 0, 'opening_outside_host'))}
        _, outcome = self.read(m)
        self.assertEqual({name: [[3.51, 12.68, 2.79, 13.22, 0, 2.1], [5.11, 11.48, 4.15, 12.2, 0.9, 1.5]] for name in through},
                         {name: [outcome(fill) for fill in fills] for name, (_, fills) in through.items()})
        self.assertEqual({name: [[reason]] * 2 for name, (_, reason) in blocked.items()}, {name: [outcome(fill) for fill in fills] for name, (fills, _) in blocked.items()})
        for name, (wall, _) in through.items():  # The kernel cuts the same full-thickness holes in every form.
            self.assertAlmostEqual((LENGTH * HEIGHT - 0.9 * 2.1 - 1.2 * 1.5) * THICKNESS, world_box(wall)[2], places=6, msg=name)

    def test_mismatch_detail_states_the_limit_that_applies(self):
        m = self.model('IFC4')
        long = m.wall(axis=[(0, 0), (5, 0)])
        stub = m.wall(m.extrusion(m.rectangle((0.1, 0), 0.2, THICKNESS), HEIGHT), [(0, 0.15), (0.5, 0.15)])
        report, _ = self.read(m)
        details = {u['global_id']: (u['reason'], u['detail']) for u in report['unmapped']}
        for wall, limit in ((long, 'its thickness, 0.3 m'), (stub, 'its length, 0.2 m')):
            self.assertEqual(('wall_axis_body_mismatch', f'wall body ends more than {limit}, before or after its Axis'), details[wall.GlobalId])


if __name__ == '__main__':
    unittest.main()
