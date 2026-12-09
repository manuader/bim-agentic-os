"""P8-10: an opening extruded horizontally through its host wall imports exactly like the same opening extruded
vertically, whatever its placements; anything that is not such a through opening keeps a typed reason.

Fixtures are authored here with IfcOpenShell in that exporter form; no file from a real authoring tool is used.
Walls and openings are given in wall coordinates: s along the wall from its start, d across it (0 on the axis),
h above its base. Every wall is 6 x 0.3 x 3 m, on a rotated storey at +3.2 m and rotated again in plan.
"""
import math
import pathlib
import tempfile
import unittest

import ifcopenshell.api.aggregate
import ifcopenshell.geom

from test_import_thirdparty import ROOT, Annotated, Model, derived, load, world_box

LENGTH, THICKNESS, HEIGHT, ELEVATION = 6.0, 0.3, 3.0, 3.2
# World plan of the wall: the storey x axis is world +y and the wall x axis is (0.6, 0.8) in the storey.
START, ALONG, ACROSS = (6.0, 11.0), (-0.8, 0.6), (-0.6, -0.8)
WALL = [6, 11, 1.2, 14.6, 3, 0.3]
# The window used by every supported form: s 1.0 to 2.2, h 0.9 to 2.4.
WINDOW = [5.2, 11.6, 4.24, 12.32, 0.9, 1.5]
# The door of the roundtrip: s 3.0 to 3.9, h 0 to 2.1.
DOOR = [3.6, 12.8, 2.88, 13.34, 0, 2.1]
UP, DOWN = (0, 0, 1), (0, 0, -1)


class Openings(Model):
    """`Model` in metres or millimetres (`scale` 1000) with explicit nested placements; arguments stay in metres."""

    def __init__(self, schema, scale=1):
        self.scale = scale
        super().__init__(schema)
        if scale == 1000:
            for unit in self.f.by_type('IfcSIUnit'):
                unit.Prefix = 'MILLI'
        self.level = self.create('IfcBuildingStorey', 'storey', Elevation=ELEVATION * scale)
        ifcopenshell.api.aggregate.assign_object(self.f, products=[self.level], relating_object=self.building)
        self.level.ObjectPlacement = self.local(self.building, (2, 1, ELEVATION), ref=(0, 1, 0))

    def pt(self, *c):
        return super().pt(*(v * self.scale for v in c))

    def rectangle(self, centre, xdim, ydim, ref=None):
        return super().rectangle(centre, xdim * self.scale, ydim * self.scale, ref)

    def extrusion(self, profile, depth, base=0.0):
        return super().extrusion(profile, depth * self.scale, base)

    def solid(self, profile, depth, location, axis, ref, direction=UP):
        solid = self.extrusion(profile, depth)
        solid.Position, solid.ExtrudedDirection = self.placement3(location, axis, ref), self.direction(*direction)
        return solid

    def through(self, s, h, width, height, d0=-0.2, d1=0.2, **changes):
        """A rectangle standing in the wall plane, extruded across the wall from d0 to d1."""
        frame = dict(location=(s + width / 2, d0, h + height / 2), axis=(0, 1, 0), ref=(1, 0, 0))
        return self.solid(self.rectangle((0, 0), width, height), d1 - d0, **dict(frame, **changes))

    def mapped(self, item, origin, axis1, axis3):
        source = self.f.create_entity('IfcRepresentationMap', MappingOrigin=self.placement3(), MappedRepresentation=self.representation([item]))
        target = self.f.create_entity('IfcCartesianTransformationOperator3D', Axis1=self.direction(*axis1), Axis3=self.direction(*axis3), LocalOrigin=self.pt(*origin))
        return self.f.create_entity('IfcMappedItem', MappingSource=source, MappingTarget=target)

    def local(self, parent, location, axis=None, ref=None):
        return self.f.create_entity('IfcLocalPlacement', PlacementRelTo=parent.ObjectPlacement, RelativePlacement=self.placement3(location, axis, ref))

    def wall(self, body=None, axis=None):
        wall = self.create('IfcWall', 'wall')
        self.contain(self.level, wall)
        wall.ObjectPlacement = self.local(self.level, (10, -4, 0), ref=(0.6, 0.8, 0))
        if axis:
            self.assign(wall, self.representation([self.polyline(axis, closed=False)], 'Axis', 'Curve2D', self.axis_context))
        self.assign(wall, self.representation([body or self.extrusion(self.rectangle((LENGTH / 2, 0), LENGTH, THICKNESS), HEIGHT)]))
        return wall

    def fill(self, wall, items, ifc_class='IfcWindow', placement=((0, 0, 0), None, None), **attributes):
        """A window or door filling an opening of `wall`; `placement` is the opening's, relative to the wall's."""
        opening = self.create('IfcOpeningElement', 'opening')
        opening.ObjectPlacement = self.local(wall, *placement)
        self.assign(opening, self.representation(items))
        fill = self.create(ifc_class, 'fill', **{k: v * self.scale for k, v in attributes.items()})
        self.contain(self.level, fill)
        fill.ObjectPlacement = self.local(opening, (0, 0, 0))
        self.create('IfcRelVoidsElement', 'voids', RelatingBuildingElement=wall, RelatedOpeningElement=opening)
        self.create('IfcRelFillsElement', 'fills', RelatingOpeningElement=opening, RelatedBuildingElement=fill)
        return fill, opening


def kernel_bounds(product):
    """((s, s), (d, d), (h, h)) of a product in wall coordinates, from the IfcOpenShell geometry kernel."""
    settings = ifcopenshell.geom.settings()
    settings.set(settings.USE_WORLD_COORDS, True)
    verts = ifcopenshell.geom.create_shape(settings, product).geometry.verts
    points = [(verts[i] - START[0], verts[i + 1] - START[1], verts[i + 2] - ELEVATION) for i in range(0, len(verts), 3)]
    rows = [[x * ALONG[0] + y * ALONG[1], x * ACROSS[0] + y * ACROSS[1], z] for x, y, z in points]
    return [(min(column), max(column)) for column in zip(*rows)]


def supported_forms(m):
    """name -> (opening items, opening placement): all of them the s 1.0-2.2, h 0.9-2.4 window through the wall."""
    here = ((0, 0, 0), None, None)
    standing = dict(axis=(0, -1, 0), ref=(1, 0, 0))  # local y is up, extruded towards -d
    corner = [(0, 0), (0, 1.5), (1.2, 1.5), (1.2, 0)]
    return {
        'vertical': ([m.extrusion(m.rectangle((1.6, 0), 1.2, 0.3), 1.5, base=0.9)], here),
        'face to face': ([m.through(1.0, 0.9, 1.2, 1.5, -0.15, 0.15)], here),
        'opposite sense': ([m.through(1.0, 0.9, 1.2, 1.5, -0.15, 0.15, location=(1.6, 0.15, 1.65), axis=(0, -1, 0))], here),
        'negative ExtrudedDirection': ([m.through(1.0, 0.9, 1.2, 1.5, -0.25, 0.25, location=(1.6, 0.25, 1.65), direction=DOWN)], here),
        'height along XDim, sticking out on one side': ([m.solid(m.rectangle((0, 0), 1.5, 1.2), 2.0, (1.6, -0.5, 1.65), (0, 1, 0), (0, 0, 1))], here),
        'profile Position offset and turned': ([m.solid(m.rectangle((0.6, 0.75), 1.5, 1.2, ref=(0, 1)), 0.5, (1.0, 0.35, 0.9), **standing)], here),
        'opening placement turned': ([m.extrusion(m.rectangle((0.6, 0.75), 1.2, 1.5), 0.4)], ((1.0, 0.2, 0.9), (0, -1, 0), (1, 0, 0))),
        'polyline profile': ([m.solid(m.polygon(m.polyline(corner)), 0.3, (1.0, 0.15, 0.9), **standing)], here),
        'mapped horizontal solid': ([m.mapped(m.through(-0.6, -0.75, 1.2, 1.5, 0, 1.0), (1.6, -0.5, 1.65), (1, 0, 0), (0, 0, 1))], here),
        'map turning a vertical solid': ([m.mapped(m.extrusion(m.rectangle((0.6, 0.75), 1.2, 1.5), 1.0), (1.0, 0.5, 0.9), (1, 0, 0), (0, -1, 0))], here),
    }


class HorizontalOpenings(Annotated):
    maxDiff = None

    @classmethod
    def setUpClass(cls):
        cls.ifc = load()
        (ROOT / '.bim/ifc-tests').mkdir(parents=True, exist_ok=True)

    def setUp(self):
        tmp = tempfile.TemporaryDirectory(dir=ROOT / '.bim/ifc-tests')
        self.addCleanup(tmp.cleanup)
        self.dir = pathlib.Path(tmp.name)

    def model(self, schema, scale=1):
        m = Openings(schema, scale)
        self.addCleanup(m.close)
        return m

    def read(self, m, name='model.ifc'):
        """(report, outcome by product): the BIM-IR geometry of a product, or the reasons it has none."""
        report = self.ifc.import_ifc(m.write(self.dir / name))
        rows = {r['global_id']: r for r in report['entities']}
        elements = {e['Id']: e for e in report['project']['Elements']}

        def outcome(product):
            row = rows[product.GlobalId]
            return elements[row['id']]['GeometryMetres'] if row['status'] == 'imported' else row['reasons']
        return report, outcome

    def assertFormsImport(self, schema, scale):
        m = self.model(schema, scale)
        made = {}
        for name, (items, placement) in supported_forms(m).items():
            wall = m.wall()
            made[name] = wall, *m.fill(wall, items, placement=placement, OverallWidth=1.2, OverallHeight=1.5)
        # The fixture is what it says: the kernel sees the same hole, through the whole wall, for every form.
        for name, (wall, _, opening) in made.items():
            (s0, s1), (d0, d1), (h0, h1) = kernel_bounds(opening)
            for wanted, actual in ((1.0, s0), (2.2, s1), (0.9, h0), (2.4, h1)):
                self.assertAlmostEqual(wanted, actual, places=6, msg=name)
            self.assertTrue(d0 <= -0.15 + 1e-6 and d1 >= 0.15 - 1e-6, (name, d0, d1))
            self.assertAlmostEqual((LENGTH * HEIGHT - 1.2 * 1.5) * THICKNESS, world_box(wall)[2], places=6, msg=name)
        report, outcome = self.read(m)
        self.assertEqual({name: (WALL, WINDOW) for name in made}, {name: (outcome(wall), outcome(window)) for name, (wall, window, _) in made.items()})
        self.assertEqual([], report['unmapped'])
        level = derived(m.project.GlobalId, m.level.GlobalId)
        dependencies = {e['Id']: e['Dependencies'] for e in report['project']['Elements']}
        for name, (wall, window, _) in made.items():
            self.assertEqual([level, derived(m.project.GlobalId, wall.GlobalId)], dependencies[derived(m.project.GlobalId, window.GlobalId)], name)

    def test_ifc4_metre_forms_import_like_the_vertical_one(self):
        self.assertFormsImport('IFC4', 1)

    def test_ifc4_millimetre_forms_import_like_the_vertical_one(self):
        self.assertFormsImport('IFC4', 1000)

    def test_ifc2x3_millimetre_forms_import_like_the_vertical_one(self):
        self.assertFormsImport('IFC2X3', 1000)

    def test_host_axis_drawn_backwards_gives_the_span_in_host_direction(self):
        m = self.model('IFC4')
        wall = m.wall(axis=[(LENGTH, 0), (0, 0)])
        window, _ = m.fill(wall, [m.through(1.0, 0.9, 1.2, 1.5)])
        _, outcome = self.read(m)
        self.assertEqual(([1.2, 14.6, 6, 11, 3, 0.3], [4.24, 12.32, 5.2, 11.6, 0.9, 1.5]), (outcome(wall), outcome(window)))

    def test_door_and_window_export_and_read_back_stably(self):
        m = self.model('IFC4', 1000)
        wall = m.wall()
        door, _ = m.fill(wall, [m.through(3.0, 0, 0.9, 2.1, -0.15, 1.0)], 'IfcDoor', OverallWidth=0.9, OverallHeight=2.1)
        window, _ = m.fill(wall, [m.through(1.0, 0.9, 1.2, 1.5)])
        report, outcome = self.read(m)
        self.assertEqual((DOOR, WINDOW), (outcome(door), outcome(window)))
        first, second = self.dir / 'first.ifc', self.dir / 'second.ifc'
        self.ifc.export_project(report['project'], first)
        back = self.ifc.import_ifc(first)
        self.assertEqual((report['project'], []), (back['project'], back['unmapped']))
        self.ifc.export_project(back['project'], second)
        self.assertEqual(self.ifc.canonical_data(first), self.ifc.canonical_data(second))

    def test_other_openings_stay_unsupported_with_a_typed_reason(self):
        m = self.model('IFC4')
        size = (1.0, 0.9, 1.2, 1.5)
        turned = (math.cos(math.radians(10)), 0, math.sin(math.radians(10)))
        plane = m.f.create_entity('IfcPlane', Position=m.placement3((0, 0, 2)))
        clipped = m.f.create_entity('IfcBooleanClippingResult', Operator='DIFFERENCE', FirstOperand=m.through(*size),
                                    SecondOperand=m.f.create_entity('IfcHalfSpaceSolid', BaseSurface=plane, AgreementFlag=False))
        trapezoid = m.polygon(m.polyline([(0, 0), (1.2, 0), (1.0, 1.5), (0.2, 1.5)]))
        cases = {
            'recess from one face': ([m.through(*size, -0.15, 0.05)], 'opening_partial_depth'),
            'recess from the other face': ([m.through(*size, -0.1, 0.4)], 'opening_partial_depth'),
            'beside the wall': ([m.through(*size, 0.5, 1.0)], 'opening_outside_host'),
            'turned in its own plane': ([m.through(*size, ref=turned)], 'opening_not_aligned_with_host'),
            'oblique in plan': ([m.through(*size, -0.5, 0.5, axis=(0.6, 0.8, 0), ref=(0, 0, 1))], 'opening_not_aligned_with_host'),
            'along the wall': ([m.solid(m.rectangle((0, 0), 1.5, 0.5), 1.2, (1.0, 0, 1.65), (1, 0, 0), (0, 0, 1))], 'opening_not_aligned_with_host'),
            'sloping': ([m.through(*size, axis=(0, 1, 0.2))], 'unsupported_representation'),
            'skewed ExtrudedDirection': ([m.through(*size, direction=(0.2, 0, 1))], 'unsupported_representation'),
            'before the start': ([m.through(-0.5, 0.9, 1.2, 1.5)], 'opening_outside_host'),
            'past the end': ([m.through(5.5, 0.9, 1.2, 1.5)], 'opening_outside_host'),
            'above the top': ([m.through(1.0, 2.0, 1.2, 1.5)], 'opening_outside_host'),
            'below the base': ([m.through(1.0, -0.3, 1.2, 1.5)], 'opening_outside_host'),
            'not a rectangle': ([m.solid(trapezoid, 0.4, (1.0, 0.2, 0.9), (0, -1, 0), (1, 0, 0))], 'unsupported_representation'),
            'clipped': ([clipped], 'unsupported_representation'),
            'two solids': ([m.through(*size), m.through(3.0, 0.9, 1.2, 1.5)], 'unsupported_representation'),
            # The vertical form keeps its rules.
            'vertical recess': ([m.extrusion(m.rectangle((1.6, 0), 1.2, 0.1), 1.5, base=0.9)], 'opening_partial_depth'),
            'vertical, extruded downwards': ([m.solid(m.rectangle((1.6, 0), 1.2, 0.3), 1.5, (0, 0, 2.4), UP, (1, 0, 0), direction=DOWN)], 'unsupported_representation'),
        }
        made = {name: m.fill(m.wall(), items)[0] for name, (items, _) in cases.items()}
        wanted = {name: [reason] for name, (_, reason) in cases.items()}
        made['another OverallWidth'] = m.fill(m.wall(), [m.through(*size)], OverallWidth=1.1)[0]
        wanted['another OverallWidth'] = ['opening_dimension_conflict']
        made['raised door'] = m.fill(m.wall(), [m.through(1.0, 0.2, 0.9, 2.1)], 'IfcDoor')[0]
        wanted['raised door'] = ['invalid_geometry']
        # Only openings are read in this form: a wall extruded along its length is still not a vertical prism.
        made['wall extruded along its length'] = m.wall(m.solid(m.rectangle((0, 1.5), THICKNESS, HEIGHT), LENGTH, (0, 0, 0), (1, 0, 0), (0, 1, 0)))
        wanted['wall extruded along its length'] = ['unsupported_representation']
        report, outcome = self.read(m)
        self.assertEqual(wanted, {name: outcome(product) for name, product in made.items()})
        self.assertEqual({'imported': 1 + len(made) - 1, 'approximated': 0, 'unsupported': len(made)}, report['summary'])


if __name__ == '__main__':
    unittest.main()
