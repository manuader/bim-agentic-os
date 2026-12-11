"""P8-17: an IfcTrimmedCurve on an IfcCircle, alone or as a segment of an IfcCompositeCurve, is bounded by its arc, crown
included, instead of its whole circle (P8-16): trimmed by Cartesian points or by parameters, which on a circle are angles
in the project plane angle unit, with SenseAgreement either way. A low arch clear of a clipped door or window no longer
refuses it. Trims that can be read more than one way keep the door or window opening_outside_host, with the cause.

Fixtures are authored here with IfcOpenShell (IFC4 in m and mm, IFC2X3 in mm) and the geometry kernel checks that each
bound holds the solid it makes; no file from a real authoring tool is used. Wall coordinates are those of P8-10.
"""
import math
import unittest

import ifcopenshell
import ifcopenshell.api.unit

import test_import_faceted_boxes as faceted
import test_import_horizontal_openings as horizontal
import test_import_arched_openings as arched
from test_import_arched_openings import across, circle, composite
from test_import_clipped_openings import EDGES, OUTSIDE, hole
from test_import_horizontal_openings import ELEVATION, ROOT, START, ALONG, ACROSS, kernel_bounds
from test_import_thirdparty import Annotated, load

# Wall coordinates as (world direction, offset) lines: s along, d across and h up.
LINES = [((ALONG[0], ALONG[1], 0.0), -START[0] * ALONG[0] - START[1] * ALONG[1]),
         ((ACROSS[0], ACROSS[1], 0.0), -START[0] * ACROSS[0] - START[1] * ACROSS[1]), ((0.0, 0.0, 1.0), -ELEVATION)]
# The low arch of P8-16: over s 4 to 5 and h 1 to 1.4, with a crown at h 1.509; its whole circle goes on to s 5.7.
LOW_CENTRE, LOW_RADIUS = (0.5, 0.4 - math.sqrt(1.19)), 1.2
LOW_ENDS = [math.degrees(math.atan2(0.4 - LOW_CENTRE[1], x - LOW_CENTRE[0])) for x in (1, 0)]  # 65.4 and 114.6 degrees
PAST_THE_END = hole(*EDGES['past the end'][2])


def angle_unit(m, name):
    """Adds the plane angle unit `name` ('radian' or 'degree') to the project units."""
    if name == 'radian':
        unit = ifcopenshell.api.unit.add_si_unit(m.f, unit_type='PLANEANGLEUNIT')
        unit.Prefix = None
    else:
        unit = ifcopenshell.api.unit.add_conversion_based_unit(m.f, name='degree')
    assignment = m.project.UnitsInContext
    if unit not in assignment.Units:
        assignment.Units = (*assignment.Units, unit)
    return unit


def trim(m, value):
    """A trim: a point given as an (x, y) tuple, or a parameter given as a number."""
    return m.pt(*value) if type(value) is tuple else m.f.create_entity('IfcParameterValue', float(value))


def arc(m, centre, radius, first, second, sense=True, master='CARTESIAN', ref=None):
    """A circle trimmed from `first` to `second`, each a list of trims (see `trim`), or one trim."""
    sides = [[trim(m, t) for t in (side if type(side) is list else [side])] for side in (first, second)]
    basis = circle(m, centre, radius)
    if ref:
        basis.Position.RefDirection = m.direction(*ref)
    return m.f.create_entity('IfcTrimmedCurve', BasisCurve=basis, Trim1=sides[0], Trim2=sides[1], SenseAgreement=sense, MasterRepresentation=master)


def on(centre, radius, degrees):
    return centre[0] + radius * math.cos(math.radians(degrees)), centre[1] + radius * math.sin(math.radians(degrees))


def segment_of(m, curve, start, end, same_sense=True):
    """A closed outline: `curve`, drawn from `start` to `end`, then a straight line back to `start`."""
    back = m.polyline([end, start] if same_sense else [start, end], closed=False)
    made = composite(m, curve, back)
    made.Segments[0].SameSense = same_sense
    return made


def exact(centre, radius, start, sweep):
    """((x, x), (y, y)) of the circular arc from `start` degrees anticlockwise over `sweep` degrees, and of its chord."""
    angles = [start, start + sweep] + [90 * k for k in range(math.floor(start / 90), math.ceil((start + sweep) / 90) + 1) if start <= 90 * k <= start + sweep]
    points = [on(centre, radius, a) for a in angles]
    return [(min(c), max(c)) for c in zip(*points)]


def variants(m, unit):
    """name -> (outline, (start, sweep) in degrees of the arc it draws, anticlockwise), all on a circle of radius 0.5
    around (0.5, 0.5), as `unit` writes them."""
    c, r = (0.5, 0.5), 0.5
    at = (lambda d: math.radians(d)) if unit == 'radian' else (lambda d: d)

    def by_points(a, b, sense=True, **options):
        return arc(m, c, r, on(c, r, a), on(c, r, b), sense, **options)

    def by_angles(a, b, sense=True, **options):
        return arc(m, c, r, at(a), at(b), sense, master='PARAMETER', **options)

    def closed(curve, a, b, same_sense=True):
        return segment_of(m, curve, on(c, r, a), on(c, r, b), same_sense)

    made = {
        'points, a low arc': (closed(by_points(30, 150), 30, 150), (30, 120)),
        'points, the long way round': (closed(by_points(150, 30), 150, 30), (150, 240)),
        'points against the sense': (closed(by_points(30, 150, False), 30, 150), (150, 240)),
        'parameters over 0': (closed(by_angles(300, 60), 300, 60), (300, 120)),
        'parameters against the sense': (closed(by_angles(60, 300, False), 60, 300), (300, 120)),
        'parameters past a turn': (closed(by_angles(390, 510), 30, 150), (30, 120)),
        'negative parameters': (closed(by_angles(-120, -60), 240, 300), (240, 60)),
        'parameters of a turned circle': (closed(by_angles(0, 90, ref=(1, 1)), 45, 135), (45, 90)),
        'points of a turned circle': (closed(by_points(45, 135, ref=(1, 1)), 45, 135), (45, 90)),
        'segment drawn the other way': (closed(by_points(30, 150), 30, 150, same_sense=False), (30, 120)),
        'point and parameter, PARAMETER first': (closed(arc(m, c, r, [at(200), on(c, r, 200)], [on(c, r, 340), at(340)], master='PARAMETER'), 200, 340), (200, 140)),
        'point and parameter, CARTESIAN first': (closed(arc(m, c, r, [on(c, r, 200), at(200)], [at(340), on(c, r, 340)]), 200, 340), (200, 140)),
        'parameters with an UNSPECIFIED master': (closed(arc(m, c, r, at(100), at(80), master='UNSPECIFIED'), 100, 80), (100, 340)),
        'points with an UNSPECIFIED master': (closed(arc(m, c, r, on(c, r, 10), on(c, r, 80), master='UNSPECIFIED'), 10, 80), (10, 70)),
    }
    return made


class TrimmedArches(Annotated):
    maxDiff = None
    setUp, model, read = horizontal.HorizontalOpenings.setUp, horizontal.HorizontalOpenings.model, horizontal.HorizontalOpenings.read
    window, bare, beside, details = arched.ArchedOpenings.window, arched.ArchedOpenings.bare, arched.ArchedOpenings.beside, arched.ArchedOpenings.details
    assertOutcomes = faceted.FacetedBoxes.assertOutcomes

    @classmethod
    def setUpClass(cls):
        cls.ifc = load()
        (ROOT / '.bim/ifc-tests').mkdir(parents=True, exist_ok=True)

    def low(self, m, sense=True, by='points', ends=LOW_ENDS, same_sense=True, master=None):
        """The low arch of P8-16 at s 4, h 1, trimmed as asked."""
        start, end = (1, 0.4), (0, 0.4)
        first, second = (start, end) if by == 'points' else ends
        curve = arc(m, LOW_CENTRE, LOW_RADIUS, first, second, sense, master or ('CARTESIAN' if by == 'points' else 'PARAMETER'))
        return [across(m, m.polygon(segment_of(m, curve, start, end, same_sense)), 4, 1)]

    def assertBoundsHoldTheKernel(self, schema, scale, unit):
        m = self.model(schema, scale)
        angle_unit(m, unit)
        made = {name: (self.bare(m, m.wall(), [across(m, m.polygon(outline), 2, 1)]), drawn) for name, (outline, drawn) in variants(m, unit).items()}
        path = m.write(self.dir / 'model.ifc')
        written = ifcopenshell.open(str(path))
        reader = self.ifc.Reader(written)
        for name, (opening, (start, sweep)) in made.items():
            (x0, x1), (y0, y1) = exact((0.5, 0.5), 0.5, start, sweep)
            wanted = [(2 + x0, 2 + x1), (-0.2, 0.2), (1 + y0, 1 + y1)]
            got = reader.extent(written.by_guid(opening.GlobalId), LINES)
            kernel = kernel_bounds(opening)
            for axis, (lo, hi), (want_lo, want_hi), (k_lo, k_hi) in zip('sdh', got, wanted, kernel):
                where = (name, axis, (lo, hi), (want_lo, want_hi), (k_lo, k_hi))
                self.assertAlmostEqual(lo, want_lo, delta=1e-5, msg=where)
                self.assertAlmostEqual(hi, want_hi, delta=1e-5, msg=where)
                self.assertTrue(lo <= k_lo + 1e-6 and k_hi <= hi + 1e-6, where)  # never smaller than the solid
                self.assertTrue(k_lo <= want_lo + 0.02 and k_hi >= want_hi - 0.02, where)  # the kernel draws the same arc

    def test_ifc4_metre_arcs_in_degrees_are_bounded_exactly(self):
        self.assertBoundsHoldTheKernel('IFC4', 1, 'degree')

    def test_ifc4_millimetre_arcs_in_radians_are_bounded_exactly(self):
        self.assertBoundsHoldTheKernel('IFC4', 1000, 'radian')

    def test_ifc2x3_millimetre_arcs_in_degrees_are_bounded_exactly(self):
        self.assertBoundsHoldTheKernel('IFC2X3', 1000, 'degree')

    def test_ifc2x3_metre_arcs_in_radians_are_bounded_exactly(self):
        self.assertBoundsHoldTheKernel('IFC2X3', 1, 'radian')

    def test_a_low_arch_clear_of_the_window_no_longer_refuses_it(self):
        for schema, scale, unit in (('IFC4', 1, 'degree'), ('IFC4', 1000, 'radian'), ('IFC2X3', 1000, 'degree')):
            m = self.model(schema, scale)
            angle_unit(m, unit)
            ends = LOW_ENDS if unit == 'degree' else [math.radians(a) for a in LOW_ENDS]
            made = {
                'points': (self.beside(m, self.low(m)), PAST_THE_END),
                'points against the sense, the other way': (self.beside(m, self.low(m, False, same_sense=False, by='parameters', ends=ends[::-1])), PAST_THE_END),
                'parameters': (self.beside(m, self.low(m, by='parameters', ends=ends)), PAST_THE_END),
                'parameters with points that agree': (self.beside(m, self.low(m, by='parameters', ends=[[e, p] for e, p in zip(ends, ((1, 0.4), (0, 0.4)))])), PAST_THE_END),
                # The same trims the other way round draw the rest of the circle, out to s 5.7.
                'points against the sense': (self.beside(m, self.low(m, False)), OUTSIDE),
                'parameters against the sense': (self.beside(m, self.low(m, False, by='parameters', ends=ends)), OUTSIDE),
            }
            report, outcome = self.read(m)
            self.assertOutcomes({name: wanted for name, (_, wanted) in made.items()}, {name: outcome(window) for name, (window, _) in made.items()})
            for name, (window, wanted) in made.items():
                if wanted == OUTSIDE:
                    self.assertIn('the box around it reaches', self.details(report)[window.GlobalId], (schema, name))

    def test_the_crown_of_a_trimmed_arc_still_reaches_the_window(self):
        m = self.model('IFC4', 1000)
        angle_unit(m, 'degree')
        # Over s 1.1 to 2.1 with its ends at h 1.7 and its crown at h 2.2: the window is left with h 2 to 3.
        c, r, ends = (0.5, 0.5), 0.5, ((1, 0.5), (0, 0.5))
        made = {
            'points': arc(m, c, r, *ends),
            'parameters': arc(m, c, r, 0, 180, master='PARAMETER'),
            'parameters against the sense': arc(m, c, r, 180, 0, False, master='PARAMETER'),
        }
        outline = m.polyline([(0, 0.5), (0, 0), (1, 0), (1, 0.5)], closed=False)
        windows = {name: self.beside(m, [across(m, m.polygon(composite(m, outline, curve)), 1.1, 1.2)], 'above the top') for name, curve in made.items()}
        report, outcome = self.read(m)
        self.assertOutcomes(dict.fromkeys(made, OUTSIDE), {name: outcome(window) for name, window in windows.items()})
        self.assertTrue(all('the box around it reaches' in self.details(report)[window.GlobalId] for window in windows.values()))

    def test_trims_read_more_than_one_way_stay_refused(self):
        m = self.model('IFC4', 1000)
        angle_unit(m, 'degree')
        a, b = LOW_ENDS
        p, q = (1, 0.4), (0, 0.4)
        off = (1.01, 0.4)
        cases = {  # name -> (Trim1, Trim2, MasterRepresentation, what the detail says)
            'point at one end, parameter at the other': (p, b, 'CARTESIAN', 'a point at one end and a parameter at the other'),
            'parameter at one end, point at the other': (a, q, 'PARAMETER', 'a point at one end and a parameter at the other'),
            'mixed and UNSPECIFIED': (p, b, 'UNSPECIFIED', 'a point at one end and a parameter at the other'),
            'both at one end, the other kind at the other': ([p, a], q, 'PARAMETER', 'a point at one end and a parameter at the other'),
            'both at both ends, UNSPECIFIED': ([p, a], [q, b], 'UNSPECIFIED', 'MasterRepresentation UNSPECIFIED'),
            'point and parameter that disagree, CARTESIAN': ([p, a + 30], [q, b], 'CARTESIAN', 'disagree'),
            'point and parameter that disagree, PARAMETER': ([p, a], [on(LOW_CENTRE, LOW_RADIUS, b + 20), b], 'PARAMETER', 'disagree'),
            'two points at one end': ([p, q], q, 'CARTESIAN', 'at one end'),
            'two parameters at one end': ([a, b], b, 'PARAMETER', 'at one end'),
            'nothing at one end': ([], q, 'CARTESIAN', 'at one end'),
            'point off the circle': (off, q, 'CARTESIAN', 'off its circle'),
            'point at the centre': (LOW_CENTRE, q, 'CARTESIAN', 'off its circle'),
        }
        made = {}
        for name, (first, second, master, _) in cases.items():
            curve = arc(m, LOW_CENTRE, LOW_RADIUS, first, second, True, master)
            made[name] = self.beside(m, [across(m, m.polygon(segment_of(m, curve, p, q)), 2, 1)])
        lifted = arc(m, LOW_CENTRE, LOW_RADIUS, p, q)
        lifted.Trim1 = [m.pt(1, 0.4, 0.1)]
        made['point out of the plane of the circle'] = self.beside(m, [across(m, m.polygon(segment_of(m, lifted, p, q)), 2, 1)])
        cases['point out of the plane of the circle'] = (None, None, None, 'off its circle')
        report, outcome = self.read(m)
        self.assertOutcomes(dict.fromkeys(made, OUTSIDE), {name: outcome(window) for name, window in made.items()})
        details = self.details(report)
        for name, (*_, said) in cases.items():
            extent = details[made[name].GlobalId].partition('its extent is not known')
            self.assertTrue(extent[1] and said in extent[2], (name, details[made[name].GlobalId]))

    def test_parameters_without_a_plane_angle_unit_are_not_guessed(self):
        for unit in (None, 'two units', 'degree of a length'):
            m = self.model('IFC4', 1000)
            if unit == 'two units':
                angle_unit(m, 'degree')
                angle_unit(m, 'radian')
            elif unit == 'degree of a length':
                made = angle_unit(m, 'degree')
                made.ConversionFactor.UnitComponent = ifcopenshell.api.unit.add_si_unit(m.f, unit_type='LENGTHUNIT')
            parameters = self.beside(m, self.low(m, by='parameters'))
            points = self.beside(m, self.low(m))
            report, outcome = self.read(m)
            self.assertEqual(OUTSIDE, outcome(parameters), unit)
            self.assertIn('no plane angle unit', self.details(report)[parameters.GlobalId], unit)
            self.assertEqual(PAST_THE_END, outcome(points), unit)

    def test_an_arc_alone_as_the_outline_and_trims_that_meet(self):
        m = self.model('IFC4')
        angle_unit(m, 'degree')
        whole = arc(m, (5.5, 1.5), 0.3, 45, 45, master='PARAMETER')  # the kernel reads a whole circle: s 5.2 to 5.8
        alone = arc(m, (0.5, 0.5), 0.5, 90, 180, master='PARAMETER')  # closed by the profile itself: s 4.8 to 5.3, its circle to 5.8
        windows = {'trims that meet': self.beside(m, [across(m, m.polygon(whole))]), 'an arc alone': self.beside(m, [across(m, m.polygon(alone), 4.8, 1)])}
        _, outcome = self.read(m)
        self.assertOutcomes({'trims that meet': OUTSIDE, 'an arc alone': PAST_THE_END}, {name: outcome(window) for name, window in windows.items()})


if __name__ == '__main__':
    unittest.main()
