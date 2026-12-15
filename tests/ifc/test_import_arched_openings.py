"""P8-16: an opening box that sticks out of its wall is clipped to it (P8-15) also when the wall has openings that are no
box, as long as an outer bounding box of each is known and clear of what is left. The box is never smaller than the
solid: where that is not certain the door or window keeps opening_outside_host, with the cause.

Fixtures are authored here with IfcOpenShell; no file from a real authoring tool is used. They are those of P8-10:
wall coordinates (s along, d across, h up) on a rotated storey, and a body at s 0 to 6, d -0.15 to 0.15, h 0 to 3.
"""
import math
import unittest

import test_import_faceted_boxes as faceted
import test_import_horizontal_openings as horizontal
from test_import_clipped_openings import EDGES, OUTSIDE, hole, only_reference
from test_import_horizontal_openings import ROOT, kernel_bounds
from test_import_thirdparty import Annotated, load
from test_import_wall_elevation import clipped, lying, standing

COS, SIN = math.cos(math.radians(30)), math.sin(math.radians(30))
ARCH = [(0, 0), (1, 0), (1, 0.5), (0.5 + COS / 2, 0.5 + SIN / 2), (0, 0.5)]  # only the arc through the last three is higher than 0.75
R = 0.725  # of an arc over a chord of 1 that rises 0.2
ELL = [(0, 0), (1, 0), (1, 1), (0.6, 1), (0.6, 0.5), (0, 0.5)]
SIDE = math.sqrt(0.5)  # of a square whose diagonal is 1
# A window past an edge of the wall, where the 1 x 1 box of a form touches what is left of it, and the way into it.
TOUCHING = {'above the top': ((1.1, 1.0), (0, 1)), 'past the end': ((4.5, 1.0), (1, 0))}


def profile(m, kind, *centre, ref=None, **sizes):
    position = m.f.create_entity('IfcAxis2Placement2D', Location=m.pt(*centre), RefDirection=m.direction(*ref) if ref else None)
    return m.f.create_entity(kind, ProfileType='AREA', Position=position, **{k: v * m.scale for k, v in sizes.items()})


def across(m, shape, s=0.0, h=0.0, d0=-0.2, d1=0.2):
    """A profile given in (s, h), moved by s and h and extruded across the wall."""
    return m.solid(shape, d1 - d0, (s, d1, h), (0, -1, 0), (1, 0, 0))


def arc_index(m, points, *segments):
    """An IfcIndexedPolyCurve of lines (two or more indices given as a list) and arcs (given as a tuple of three)."""
    made = [m.f.create_entity('IfcArcIndex' if type(i) is tuple else 'IfcLineIndex', tuple(i)) for i in segments]
    listed = m.f.create_entity('IfcCartesianPointList2D', CoordList=[[float(v * m.scale) for v in p] for p in points])
    return m.f.create_entity('IfcIndexedPolyCurve', Points=listed, Segments=made, SelfIntersect=False)


def trimmed(m, basis, start, end):
    return m.f.create_entity('IfcTrimmedCurve', BasisCurve=basis, Trim1=[m.pt(*start)], Trim2=[m.pt(*end)], SenseAgreement=True, MasterRepresentation='CARTESIAN')


def circle(m, centre, radius):
    return m.f.create_entity('IfcCircle', Position=m.f.create_entity('IfcAxis2Placement2D', Location=m.pt(*centre)), Radius=radius * m.scale)


def line(m, start, end, against=False):
    """A line trimmed from start to end; `against` its own sense, which then points from end to start."""
    sense = -1 if against else 1
    towards = m.f.create_entity('IfcVector', Orientation=m.direction(sense * (end[0] - start[0]), sense * (end[1] - start[1])), Magnitude=1.0)
    made = trimmed(m, m.f.create_entity('IfcLine', Pnt=m.pt(*start), Dir=towards), start, end)
    made.SenseAgreement = not against
    return made


def composite(m, *curves):
    segments = [m.f.create_entity('IfcCompositeCurveSegment', Transition='CONTINUOUS', SameSense=True, ParentCurve=curve) for curve in curves]
    return m.f.create_entity('IfcCompositeCurve', Segments=segments, SelfIntersect=False)


def boolean(m, operator, first, second):
    return m.f.create_entity('IfcBooleanResult', Operator=operator, FirstOperand=first, SecondOperand=second)


def prism(points, d0=-0.2, d1=0.2):
    """The faces of a polygon given in (s, h), extruded across the wall."""
    near, far = [[(s, d, h) for s, h in points] for d in (d0, d1)]
    return [near, far[::-1], *([near[i - 1], far[i - 1], far[i], near[i]] for i in range(len(points)))]


def arch(m):
    """The profile of an arch in any schema: an IfcCompositeCurve with half a circle."""
    return m.polygon(composite(m, m.polyline([(0, 0.5), (0, 0), (1, 0), (1, 0.5)], closed=False), trimmed(m, circle(m, (0.5, 0.5), 0.5), (1, 0.5), (0, 0.5))))


def arched(m, s=0.0, h=0.0, **depth):
    """That arch extruded across the wall."""
    return across(m, arch(m), s, h, **depth)


def mirrored(m, item, origin):
    """`item` mapped with x along the wall, y up and z across: a left-handed map."""
    made = m.mapped(item, origin, (1, 0, 0), (0, 1, 0))
    made.MappingTarget.Axis2 = m.direction(0, 0, 1)
    return made


def forms(m):
    """name -> (s, h) -> opening items, or (items, placement): none is a box, and the box around each is s to s + 1,
    h to h + 1."""
    def outlined(curve):
        return lambda s, h: [across(m, m.polygon(curve()), s, h)]

    def ell(s, h):
        return [[p[0] + s, p[1] + h] for p in ELL]

    made = {
        'round': lambda s, h: [across(m, profile(m, 'IfcCircleProfileDef', 0.5, 0.5, Radius=0.5), s, h)],
        'round and hollow': lambda s, h: [across(m, profile(m, 'IfcCircleHollowProfileDef', 0.5, 0.5, Radius=0.5, WallThickness=0.1), s, h)],
        'ellipse turned by 45 degrees': lambda s, h: [across(m, profile(m, 'IfcEllipseProfileDef', 0.5, 0.5, ref=(1, 1), SemiAxis1=0.6, SemiAxis2=math.sqrt(0.14)), s, h)],
        'arch of a composite curve': lambda s, h: [arched(m, s, h)],
        'arch between trimmed lines': outlined(lambda: composite(m, line(m, (0, 0), (1, 0)), line(m, (1, 0), (1, 0.5)), trimmed(m, circle(m, (0.5, 0.5), 0.5), (1, 0.5), (0, 0.5)), line(m, (0, 0.5), (0, 0)))),
        'L-shaped': outlined(lambda: m.polyline(ELL)),
        'L-shaped in plan': lambda s, h: [m.extrusion(m.polygon(m.polyline([(s, -0.2), (s + 1, -0.2), (s + 1, 0.2), (s + 0.5, 0.2), (s + 0.5, 0), (s, 0)])), 1, base=h)],
        'two solids': lambda s, h: [standing(m, s, 1, h, 0.4, -0.2, 0.2), lying(m, s + 0.5, 0.5, h + 0.4, 0.6, -0.2, 0.2)],
        'union': lambda s, h: [boolean(m, 'UNION', standing(m, s, 0.6, h, 0.5, -0.2, 0.2), standing(m, s + 0.4, 0.6, h, 1, -0.2, 0.2))],
        'arch less a block': lambda s, h: [boolean(m, 'DIFFERENCE', arched(m, s, h), lying(m, s + 0.4, 0.2, h, 0.2, -0.3, 0.3))],
        'what an arch and a block share': lambda s, h: [boolean(m, 'INTERSECTION', arched(m, s, h), lying(m, s - 1, 3, h - 1, 3, -0.1, 0.4))],
        'with a sloping top': lambda s, h: [clipped(m, standing(m, s, 1, h, 1, -0.2, 0.2), (s + 1, 0, h + 1), (-0.5, 0, 1))],
        'arch extruded backwards': lambda s, h: [m.solid(arch(m), 0.4, (s, -0.2, h), (0, -1, 0), (1, 0, 0), (0, 0, -1))],
        'arch in a mirrored map': lambda s, h: [mirrored(m, m.extrusion(arch(m), 0.4, base=-0.2), (s, 0, h))],
        'arch with a line trimmed against its sense': outlined(lambda: composite(m, line(m, (0, 0), (1, 0), against=True), line(m, (1, 0), (1, 0.5)), trimmed(m, circle(m, (0.5, 0.5), 0.5), (1, 0.5), (0, 0.5)), line(m, (0, 0.5), (0, 0), against=True))),
        'mapped arch': lambda s, h: [m.mapped(arched(m, -1, 2), (s + 1, 0, h - 2), (1, 0, 0), (0, 0, 1))],
        'turned square': lambda s, h: [across(m, m.rectangle((0.5, 0.5), SIDE, SIDE, ref=(1, 1)), s, h)],
        'square turned by the placement of the opening': lambda s, h: ([m.extrusion(m.rectangle((0, 0), SIDE, SIDE), 0.4, base=-0.2)], ((s + 0.5, 0, h + 0.5), (0, 1, 0), (1, 0, 1))),
        'extruded obliquely': lambda s, h: [m.solid(profile(m, 'IfcCircleProfileDef', 0, 0, Radius=0.4), math.hypot(0.2, 0.4), (s + 0.4, -0.2, h + 0.6), (0, 1, 0), (1, 0, 0), (0.2, 0, 0.4))],
        'brep': lambda s, h: [faceted.brep(m, prism(ell(s, h)))],
    }
    if m.schema != 'IFC2X3':
        made.update({
            'arch of an indexed curve': outlined(lambda: arc_index(m, ARCH, [1, 2, 3], (3, 4, 5), [5, 1])),
            'low arch of an indexed curve': outlined(lambda: arc_index(m, [(0, 0), (1, 0), (1, 0.8), (0.5 + R * 0.6, 1 - R + R * 0.8), (0, 0.8)], [1, 2, 3], (3, 4, 5), [5, 1])),
            'indexed curve without segments': outlined(lambda: m.f.create_entity('IfcIndexedPolyCurve', Points=arc_index(m, ELL, [1, 2]).Points)),
            'polygonal': lambda s, h: [faceted.polygonal(m, prism(ell(s, h)))],
        })
    return made


class ArchedOpenings(Annotated):
    maxDiff = None
    setUp, model, read = horizontal.HorizontalOpenings.setUp, horizontal.HorizontalOpenings.model, horizontal.HorizontalOpenings.read
    assertOutcomes = faceted.FacetedBoxes.assertOutcomes

    @classmethod
    def setUpClass(cls):
        cls.ifc = load()
        (ROOT / '.bim/ifc-tests').mkdir(parents=True, exist_ok=True)

    def window(self, m, wall, edge):
        """A window (or door) of EDGES, which sticks out of the wall."""
        ifc_class, (s, h), _ = EDGES[edge]
        return m.fill(wall, [lying(m, s[0], s[1] - s[0], h[0], h[1] - h[0])], ifc_class)[0]

    def bare(self, m, wall, items, **options):
        """An opening without a fill."""
        fill, opening = m.fill(wall, items, **options)
        m.f.remove(fill.FillsVoids[0])
        return opening

    def beside(self, m, items, edge='past the end', **options):
        """The window past that edge of a new wall that also has an opening of those items."""
        wall = m.wall()
        window = self.window(m, wall, edge)
        self.bare(m, wall, items, **options)
        return window

    def details(self, report):
        return {u['global_id']: u['detail'] for u in report['unmapped']}

    def assertFormsBound(self, schema, scale):
        m = self.model(schema, scale)
        made, wanted = {}, {}
        for name, form in forms(m).items():
            for edge, ((s, h), inwards) in TOUCHING.items():
                for said, step, result in (('touching', 0, hole(*EDGES[edge][2])), ('reaching in by 0.01 mm', 1e-5, OUTSIDE)):
                    items = form(s + step * inwards[0], h + step * inwards[1])
                    items, placement = items if type(items) is tuple else (items, ((0, 0, 0), None, None))
                    wall = m.wall()
                    window = self.window(m, wall, edge)
                    opening = self.bare(m, wall, items, placement=placement)
                    made[name, edge, said], wanted[name, edge, said] = window, result
                    if not step:  # The fixture is what it says: the kernel sees the solid in that box, filling it (an arc is cut into chords).
                        along, through, up = kernel_bounds(opening)
                        for (lo, hi), first in ((along, s), (up, h)):
                            self.assertTrue(lo >= first - 1e-6 and hi <= first + 1 + 1e-6, (name, edge, along, up))
                            self.assertTrue(hi >= first + 0.97, (name, edge, along, up))
                        self.assertTrue(through[0] < 0.15 and through[1] > -0.15, (name, through))
        report, outcome = self.read(m)
        self.assertOutcomes(wanted, {name: outcome(window) for name, window in made.items()})
        details = self.details(report)
        for name, window in made.items():
            if wanted[name] == OUTSIDE:
                self.assertIn('the box around it reaches', details[window.GlobalId], name)

    def test_ifc4_metre_openings_that_are_no_box_are_bounded(self):
        self.assertFormsBound('IFC4', 1)

    def test_ifc4_millimetre_openings_that_are_no_box_are_bounded(self):
        self.assertFormsBound('IFC4', 1000)

    def test_ifc2x3_millimetre_openings_that_are_no_box_are_bounded(self):
        self.assertFormsBound('IFC2X3', 1000)

    def test_every_edge_beside_an_arch_and_a_round_opening(self):
        for schema in ('IFC4', 'IFC2X3'):
            m = self.model(schema, 1000)
            wall = m.wall()
            self.bare(m, wall, forms(m)['round'](4.2, 1))
            products = {edge: self.window(m, wall, edge) for edge in EDGES}
            m.fill(wall, [arched(m, 1, 0.5)])
            _, outcome = self.read(m)
            self.assertOutcomes({edge: hole(*inside) for edge, (_, _, inside) in EDGES.items()}, {edge: outcome(p) for edge, p in products.items()})

    def test_a_crown_reaches_the_window_although_no_point_of_the_outline_does(self):
        m = self.model('IFC4', 1000)
        # The window is left with h 2 to 3. The outlines have points up to h 1.95, 1.905 and 1.7; their crowns are at 2.2, 2.05 and 2.2.
        low = [(0, 0), (1, 0), (1, 0.8), (0.5 + R * 0.6, 1 - R + R * 0.8), (0, 0.8)]
        made = {
            'half a circle': self.beside(m, [across(m, m.polygon(arc_index(m, ARCH, [1, 2, 3], (3, 4, 5), [5, 1])), 1.1, 1.2)], 'above the top'),
            'a low arc': self.beside(m, [across(m, m.polygon(arc_index(m, low, [1, 2, 3], (3, 4, 5), [5, 1])), 1.1, 1.05)], 'above the top'),
            'a trimmed circle': self.beside(m, [arched(m, 1.1, 1.2)], 'above the top'),
        }
        report, outcome = self.read(m)
        self.assertOutcomes(dict.fromkeys(made, OUTSIDE), {name: outcome(window) for name, window in made.items()})
        self.assertTrue(all('the box around it reaches' in self.details(report)[window.GlobalId] for window in made.values()))

    def test_the_side_of_an_arc_that_is_drawn(self):
        m = self.model('IFC4')
        # Three quarters of a circle bulge past their chord; one quarter through the other side of the same circle does not.
        c, r = (5.1, 1.5), 0.5
        a, b = (c[0] + r * SIDE, c[1] - r * SIDE), (c[0] + r * SIDE, c[1] + r * SIDE)  # s 5.4536
        made = {
            'the long way, through the far side': self.beside(m, [across(m, m.polygon(arc_index(m, [a, b, (c[0] - r, c[1])], (1, 3, 2), [2, 1])))]),
            'the short way, through s 5.6': self.beside(m, [across(m, m.polygon(arc_index(m, [a, b, (c[0] + r, c[1])], (1, 3, 2), [2, 1])))]),
            'the short way, by a point near its start': self.beside(m, [across(m, m.polygon(arc_index(m, [a, b, (c[0] + r * 0.8, c[1] - r * 0.6)], (1, 3, 2), [2, 1])))]),
        }
        _, outcome = self.read(m)
        self.assertOutcomes({name: hole(*EDGES['past the end'][2]) if name.startswith('the long') else OUTSIDE for name in made}, {name: outcome(window) for name, window in made.items()})

    def test_a_trimmed_circle_is_bounded_by_its_arc(self):
        m = self.model('IFC2X3', 1000)
        # A low arch over s 4 to 5 whose circle goes on to s 5.7: the solid is clear of the window, and so is its arc (P8-17).
        low = composite(m, m.polyline([(0, 0.4), (0, 0), (1, 0), (1, 0.4)], closed=False), trimmed(m, circle(m, (0.5, 0.4 - math.sqrt(1.19)), 1.2), (1, 0.4), (0, 0.4)))
        window = self.beside(m, [across(m, m.polygon(low), 4, 1)])
        _, outcome = self.read(m)
        self.assertEqual(hole(*EDGES['past the end'][2]), outcome(window))

    def test_openings_that_take_nothing_from_the_wall(self):
        m = self.model('IFC4', 1000)
        wall = m.wall()
        reference = self.window(m, wall, 'past the end')
        only_reference(self.bare(m, wall, [arched(m, 5, 1)]))
        made = {
            'recess over it': self.beside(m, [arched(m, 5, 1, d0=-0.15, d1=0.05)]),
            'recess apart': self.beside(m, [arched(m, 4, 1, d0=-0.15, d1=0.05)]),
            'beside the wall': self.beside(m, [arched(m, 5, 1, d0=0.5, d1=1)]),
            'touching a face': self.beside(m, [arched(m, 5, 1, d0=0.15, d1=1)]),
            'Reference of an uncut wall': reference,
        }
        _, outcome = self.read(m)
        inside = hole(*EDGES['past the end'][2])
        self.assertOutcomes({name: OUTSIDE if name == 'recess over it' else inside for name in made}, {name: outcome(window) for name, window in made.items()})

    def test_each_window_of_a_wall_is_compared_with_every_opening(self):
        m = self.model('IFC4', 1000)
        over_the_start, unknown = lambda: [arched(m, 0.2, 1)], lambda: [m.f.create_entity('IfcBlock', Position=m.placement3((3, 0, 1)), XLength=1.0, YLength=1.0, ZLength=1.0)]
        edges = 'before the start', 'past the end', 'above the top'
        made, wanted = {}, {}
        for name, others, clear in (('arch first', [over_the_start, lambda: [arched(m, 3, 1)]], True), ('unknown first', [unknown, over_the_start], False), ('unknown last', [over_the_start, unknown], False)):
            wall = m.wall()
            self.bare(m, wall, others[0]())
            for edge in edges:
                made[name, edge] = self.window(m, wall, edge)
                wanted[name, edge] = hole(*EDGES[edge][2]) if clear and edge != 'before the start' else OUTSIDE
            self.bare(m, wall, others[1]())
        _, outcome = self.read(m)
        self.assertOutcomes(wanted, {name: outcome(window) for name, window in made.items()})

    def test_openings_whose_extent_is_not_known(self):
        m = self.model('IFC4', 1000)
        f, here = m.f, dict(s=2, h=1)  # all of them far from the window

        def outlined(curve):
            return [across(m, m.polygon(curve), **here)]

        def nested(curve, width, levels):
            for _ in range(levels):
                curve = composite(m, *[curve] * width)
            return curve

        scaled, moved = m.mapped(arched(m), (2, 0, 1), (1, 0, 0), (0, 0, 1)), m.mapped(arched(m), (2, 0, 1), (1, 0, 0), (0, 0, 1))
        scaled.MappingTarget.Scale = 2.0
        moved.MappingSource.MappingOrigin = m.placement3((0.1, 0, 0))
        space = f.create_entity('IfcHalfSpaceSolid', BaseSurface=f.create_entity('IfcPlane', Position=m.placement3((0, 0, 1))), AgreementFlag=False)
        tapered = f.create_entity('IfcExtrudedAreaSolidTapered', SweptArea=profile(m, 'IfcCircleProfileDef', 0, 0, Radius=0.1), Position=m.placement3((2, -0.2, 1), (0, 1, 0), (1, 0, 0)),
                                  ExtrudedDirection=m.direction(0, 0, 1), Depth=400.0, EndSweptArea=profile(m, 'IfcCircleProfileDef', 0, 0, Radius=0.2))
        # Since P8-19 a spline is bounded by its control points; this one's multiplicities add up to 5, not 4 + 1 + 1.
        spline = f.create_entity('IfcBSplineCurveWithKnots', Degree=1, ControlPointsList=[m.pt(*p) for p in ((0, 0), (1, 0), (0, 1), (0, 0))], CurveForm='UNSPECIFIED', ClosedCurve=True, SelfIntersect=False,
                                 KnotMultiplicities=[2, 1, 1, 1], Knots=[0.0, 1.0, 2.0, 3.0], KnotSpec='UNSPECIFIED')
        parameters = line(m, (1, 0), (1, 1))
        parameters.Trim2, parameters.MasterRepresentation = [f.create_entity('IfcParameterValue', 5000.0)], 'PARAMETER'
        ring = [(0.5 + 0.5 * math.cos(math.tau * i / 600), 0.5 + 0.5 * math.sin(math.tau * i / 600)) for i in range(600)]
        cases = {  # name -> (items, what the detail says)
            'block': ([f.create_entity('IfcBlock', Position=m.placement3((2, 0, 1)), XLength=1.0, YLength=1.0, ZLength=1.0)], 'IfcBlock'),
            'arch and block': ([arched(m, 2, 1), f.create_entity('IfcBlock', Position=m.placement3((2, 0, 1)), XLength=1.0, YLength=1.0, ZLength=1.0)], 'IfcBlock'),
            'tapered': ([tapered], 'IfcExtrudedAreaSolidTapered'),
            'union with a half-space': ([boolean(m, 'UNION', arched(m, 2, 1), space)], 'IfcHalfSpaceSolid'),
            'spline': (outlined(spline), 'IfcBSplineCurveWithKnots'),
            'spline in a composite curve': (outlined(composite(m, m.polyline([(0, 0), (1, 0)], closed=False), spline)), 'IfcBSplineCurveWithKnots'),
            'line trimmed by parameters': (outlined(composite(m, m.polyline([(1, 1), (0, 0), (1, 0)], closed=False), parameters)), 'trimmed'),
            'trapezium': ([across(m, profile(m, 'IfcTrapeziumProfileDef', 0, 0, BottomXDim=1, TopXDim=0.5, YDim=1, TopXOffset=0.1), **here)], 'IfcTrapeziumProfileDef'),
            'scaled map': ([scaled], 'scaled'),
            'map with an origin': ([moved], 'MappingOrigin'),
            'arc through points on a line': (outlined(arc_index(m, [(0, 0), (1, 0), (0.5, 0), (0.5, 1)], (1, 3, 2), [2, 4, 1])), 'arc'),
            'arc that is almost straight': (outlined(arc_index(m, [(0, 0), (1, 0), (0.5, 1e-5), (0.5, 1)], (1, 3, 2), [2, 4, 1])), 'arc'),
            'index outside the list': (outlined(arc_index(m, ELL, [1, 2, 3], (3, 4, 9), [5, 1])), 'index'),
            'index 0': (outlined(arc_index(m, ELL, [1, 2, 3], (3, 4, 0), [5, 1])), 'index'),
            'arc of two points': (outlined(arc_index(m, ELL, [1, 2, 3], (3, 4), [4, 5, 6, 1])), 'arc of 2 points'),
            'arc of four points': (outlined(arc_index(m, ELL, [1, 2, 3], (3, 4, 5, 6), [6, 1])), 'arc of 4 points'),
            'arc out of the plane': (outlined(raised(m, arc_index(m, ARCH, [1, 2, 3], (3, 4, 5), [5, 1]))), 'outside the plane'),
            'mesh of 1200 side corners': ([faceted.brep(m, prism(ring))], 'too large'),
            'outlines in outlines': (outlined(nested(m.polyline(ELL), 8, 12)), 'too many'),
            'solids in solids': ([nested_union(m, arched(m, 2, 1), 14)], 'too many'),
        }
        made = {name: self.beside(m, items) for name, (items, _) in cases.items()}
        twice = self.beside(m, [arched(m, 2, 1)])
        opening = next(r.RelatedOpeningElement for r in twice.FillsVoids[0].RelatingOpeningElement.VoidsElements[0].RelatingBuildingElement.HasOpenings if not r.RelatedOpeningElement.HasFillings)
        opening.Representation.Representations = [*opening.Representation.Representations, m.representation([arched(m, 5, 1)])]
        cases['two Bodies'], made['two Bodies'] = (None, 'one Body'), twice
        report, outcome = self.read(m)
        self.assertOutcomes(dict.fromkeys(made, OUTSIDE), {name: outcome(window) for name, window in made.items()})
        details = self.details(report)
        for name, (_, said) in cases.items():
            extent = details[made[name].GlobalId].partition('its extent is not known')
            self.assertTrue(extent[1] and said in extent[2], (name, details[made[name].GlobalId]))

    def test_a_long_point_list_used_many_times_is_read_once(self):
        m = self.model('IFC4')
        many = [(0.5 + 0.5 * math.cos(math.tau * i / 8000), 0.5 + 0.5 * math.sin(math.tau * i / 8000)) for i in range(8000)]
        shared = arc_index(m, many, [1, 2, 3])
        window = self.beside(m, [across(m, m.polygon(composite(m, *[shared] * 5000)), s=2, h=1)])
        reader, seen = self.ifc.Reader, []
        original = reader._list

        def counted(self, entity, name, *rest, **options):
            seen.append(name)
            return original(self, entity, name, *rest, **options)
        reader._list = counted
        self.addCleanup(setattr, reader, '_list', original)
        report, outcome = self.read(m)
        self.assertEqual(OUTSIDE, outcome(window))
        self.assertIn('too many', self.details(report)[window.GlobalId])
        self.assertLessEqual(seen.count('CoordList'), 2, 'the list of 8000 points is converted once for each use')


def raised(m, curve):
    """The same curve with its points in 3D, lifted off its plane."""
    curve.Points = m.f.create_entity('IfcCartesianPointList3D', CoordList=[[*p, 0.1 * m.scale] for p in curve.Points.CoordList])
    return curve


def nested_union(m, item, levels):
    for _ in range(levels):
        item = boolean(m, 'UNION', item, item)
    return item


if __name__ == '__main__':
    unittest.main()
