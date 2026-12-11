"""P8-18: an IfcTrimmedCurve on an IfcEllipse, alone or as a segment of an IfcCompositeCurve, turned in its plane or not,
is bounded by its arc, extreme points included, instead of its whole ellipse (P8-16): trimmed by Cartesian points or by
parameters, which on an ellipse are angles (its eccentric angle from its x axis) in the project plane angle unit, with
SenseAgreement either way. A low elliptical arch clear of a clipped door or window no longer refuses it. Trims that can
be read more than one way keep the door or window opening_outside_host with the causes of P8-17.

Fixtures are authored here with IfcOpenShell (IFC4 in m and mm, IFC2X3 in m and mm, degrees and radians) and the
geometry kernel checks that each bound holds the solid it makes; no file from a real authoring tool is used. Wall
coordinates are those of P8-10.
"""
import math
import unittest

import ifcopenshell

import test_import_faceted_boxes as faceted
import test_import_horizontal_openings as horizontal
import test_import_arched_openings as arched
from test_import_arched_openings import across, composite
from test_import_clipped_openings import OUTSIDE
from test_import_horizontal_openings import ROOT, kernel_bounds
from test_import_thirdparty import Annotated, load
from test_import_trimmed_arches import LINES, PAST_THE_END, angle_unit, segment_of, trim

# A low elliptical arch over s 4 to 5 and h 1 to 1.4 (crown at h 1.427), whose whole ellipse goes on to s 5.7 at h 1.13,
# into the window past the end of the wall (s 5.5 to 6, h 0.9 to 2.4).
LOW_A, LOW_B = 1.2, 0.3
LOW_T = math.asin(math.sqrt(1 - (0.5 / LOW_A) ** 2))  # eccentric angle of its right end
LOW_CENTRE = (0.5, 0.4 - LOW_B * math.sin(LOW_T))
LOW_ENDS = [math.degrees(LOW_T), 180 - math.degrees(LOW_T)]  # 65.4 and 114.6 degrees


def ellipse(m, centre, a, b, ref=None):
    position = m.f.create_entity('IfcAxis2Placement2D', Location=m.pt(*centre), RefDirection=m.direction(*ref) if ref else None)
    return m.f.create_entity('IfcEllipse', Position=position, SemiAxis1=a * m.scale, SemiAxis2=b * m.scale)


def turn(ref):
    return math.degrees(math.atan2(ref[1], ref[0])) if ref else 0.0


def on(centre, a, b, degrees, ref=None):
    """The point of the ellipse at that eccentric angle."""
    t, phi = math.radians(degrees), math.radians(turn(ref))
    x, y = a * math.cos(t), b * math.sin(t)
    return centre[0] + x * math.cos(phi) - y * math.sin(phi), centre[1] + x * math.sin(phi) + y * math.cos(phi)


def arc(m, centre, a, b, first, second, sense=True, master='CARTESIAN', ref=None):
    """An ellipse trimmed from `first` to `second`, each a list of trims (see `trim`), or one trim."""
    sides = [[trim(m, t) for t in (side if type(side) is list else [side])] for side in (first, second)]
    return m.f.create_entity('IfcTrimmedCurve', BasisCurve=ellipse(m, centre, a, b, ref), Trim1=sides[0], Trim2=sides[1], SenseAgreement=sense, MasterRepresentation=master)


def exact(centre, a, b, ref, start, sweep):
    """((x, x), (y, y)) of the elliptical arc from eccentric angle `start` degrees anticlockwise over `sweep` degrees."""
    phi = math.radians(turn(ref))
    critical = [math.degrees(math.atan2(-b * math.sin(phi), a * math.cos(phi))), math.degrees(math.atan2(b * math.cos(phi), a * math.sin(phi)))]
    angles = [start, start + sweep]
    for c in critical:
        for k in range(-4, 5):
            if start <= c + 180 * k <= start + sweep:
                angles.append(c + 180 * k)
    points = [on(centre, a, b, t, ref) for t in angles]
    return [(min(c), max(c)) for c in zip(*points)]


def variants(m, unit):
    """name -> (outline, (centre, a, b, ref), (start, sweep) in degrees of the arc it draws, anticlockwise), as `unit`
    writes them: wide, tall and turned ellipses."""
    at = (lambda d: math.radians(d)) if unit == 'radian' else (lambda d: d)
    wide = ((0.7, 0.4), 0.6, 0.35, None)
    tall = ((0.4, 0.7), 0.35, 0.6, None)
    turned = ((0.7, 0.7), 0.6, 0.3, (1, 1))
    thirty = ((0.7, 0.7), 0.6, 0.3, (math.cos(math.radians(30)), math.sin(math.radians(30))))

    def by_points(shape, x, y, sense=True, **options):
        c, a, b, ref = shape
        return arc(m, c, a, b, on(c, a, b, x, ref), on(c, a, b, y, ref), sense, ref=ref, **options)

    def by_angles(shape, x, y, sense=True, **options):
        c, a, b, ref = shape
        return arc(m, c, a, b, at(x), at(y), sense, master='PARAMETER', ref=ref, **options)

    def closed(shape, curve, x, y, same_sense=True):
        c, a, b, ref = shape
        return segment_of(m, curve, on(c, a, b, x, ref), on(c, a, b, y, ref), same_sense)

    def both(shape, x, y, master):
        c, a, b, ref = shape
        return arc(m, c, a, b, [at(x), on(c, a, b, x, ref)], [on(c, a, b, y, ref), at(y)], master=master, ref=ref)

    made = {
        'points, a low arc': (wide, by_points(wide, 30, 150), 30, 150, (30, 120)),
        'points, the long way round': (wide, by_points(wide, 150, 30), 150, 30, (150, 240)),
        'points against the sense': (wide, by_points(wide, 30, 150, False), 30, 150, (150, 240)),
        'parameters over 0': (wide, by_angles(wide, 300, 60), 300, 60, (300, 120)),
        'parameters against the sense': (wide, by_angles(wide, 60, 300, False), 60, 300, (300, 120)),
        'parameters past a turn': (wide, by_angles(wide, 390, 510), 30, 150, (30, 120)),
        'negative parameters': (wide, by_angles(wide, -120, -60), 240, 300, (240, 60)),
        'parameters of a tall ellipse': (tall, by_angles(tall, 20, 160), 20, 160, (20, 140)),
        'points of a tall ellipse': (tall, by_points(tall, 200, 330), 200, 330, (200, 130)),
        'parameters of a tall ellipse against the sense': (tall, by_angles(tall, 250, 100, False), 250, 100, (100, 150)),
        'parameters of an ellipse turned 45 degrees': (turned, by_angles(turned, 0, 90), 0, 90, (0, 90)),
        'points of an ellipse turned 45 degrees': (turned, by_points(turned, 100, 200), 100, 200, (100, 100)),
        'parameters of an ellipse turned 30 degrees': (thirty, by_angles(thirty, 200, 340), 200, 340, (200, 140)),
        'points of an ellipse turned 30 degrees, against the sense': (thirty, by_points(thirty, 80, 10, False), 80, 10, (10, 70)),
        'segment drawn the other way': (wide, by_points(wide, 30, 150), 30, 150, (30, 120)),
        'point and parameter, PARAMETER first': (wide, both(wide, 200, 340, 'PARAMETER'), 200, 340, (200, 140)),
        'point and parameter, CARTESIAN first': (thirty, both(thirty, 200, 340, 'CARTESIAN'), 200, 340, (200, 140)),
        'parameters with an UNSPECIFIED master': (wide, by_angles(wide, 100, 80, master='UNSPECIFIED'), 100, 80, (100, 340)),
        'points with an UNSPECIFIED master': (tall, by_points(tall, 10, 80, master='UNSPECIFIED'), 10, 80, (10, 70)),
    }
    return {name: (closed(shape, curve, x, y, name != 'segment drawn the other way'), shape, drawn) for name, (shape, curve, x, y, drawn) in made.items()}


class TrimmedEllipses(Annotated):
    maxDiff = None
    setUp, model, read = horizontal.HorizontalOpenings.setUp, horizontal.HorizontalOpenings.model, horizontal.HorizontalOpenings.read
    window, bare, beside, details = arched.ArchedOpenings.window, arched.ArchedOpenings.bare, arched.ArchedOpenings.beside, arched.ArchedOpenings.details
    assertOutcomes = faceted.FacetedBoxes.assertOutcomes

    @classmethod
    def setUpClass(cls):
        cls.ifc = load()
        (ROOT / '.bim/ifc-tests').mkdir(parents=True, exist_ok=True)

    def low(self, m, sense=True, by='points', ends=LOW_ENDS, same_sense=True, master=None, ref=None):
        """The low elliptical arch at s 4, h 1, trimmed as asked."""
        start, end = (1, 0.4), (0, 0.4)
        first, second = (start, end) if by == 'points' else ends
        curve = arc(m, LOW_CENTRE, LOW_A, LOW_B, first, second, sense, master or ('CARTESIAN' if by == 'points' else 'PARAMETER'), ref)
        return [across(m, m.polygon(segment_of(m, curve, start, end, same_sense)), 4, 1)]

    def assertBoundsHoldTheKernel(self, schema, scale, unit):
        m = self.model(schema, scale)
        angle_unit(m, unit)
        made = {name: (self.bare(m, m.wall(), [across(m, m.polygon(outline), 2, 1)]), shape, drawn) for name, (outline, shape, drawn) in variants(m, unit).items()}
        path = m.write(self.dir / 'model.ifc')
        written = ifcopenshell.open(str(path))
        reader = self.ifc.Reader(written)
        failures = []
        for name, (opening, (centre, a, b, ref), (start, sweep)) in made.items():
            (x0, x1), (y0, y1) = exact(centre, a, b, ref, start, sweep)
            wanted = [(2 + x0, 2 + x1), (-0.2, 0.2), (1 + y0, 1 + y1)]
            try:
                got = reader.extent(written.by_guid(opening.GlobalId), LINES)
            except Exception as error:  # noqa: BLE001 - every variant is reported, not only the first
                failures.append((name, 'refused', str(error)))
                continue
            kernel = kernel_bounds(opening)
            for axis, (lo, hi), (want_lo, want_hi), (k_lo, k_hi) in zip('sdh', got, wanted, kernel):
                where = (name, axis, 'got', (round(lo, 6), round(hi, 6)), 'exact', (round(want_lo, 6), round(want_hi, 6)), 'kernel', (round(k_lo, 6), round(k_hi, 6)))
                if abs(lo - want_lo) > 1e-5 or abs(hi - want_hi) > 1e-5:
                    failures.append(('not the exact box of the arc',) + where)
                if not (lo <= k_lo + 1e-6 and k_hi <= hi + 1e-6):
                    failures.append(('smaller than the solid',) + where)
                if not (k_lo <= want_lo + 0.02 and k_hi >= want_hi - 0.02):
                    failures.append(('the kernel draws another arc',) + where)
        self.assertEqual([], failures, (schema, scale, unit))

    def test_ifc4_metre_elliptical_arcs_in_degrees_are_bounded_exactly(self):
        self.assertBoundsHoldTheKernel('IFC4', 1, 'degree')

    def test_ifc4_millimetre_elliptical_arcs_in_radians_are_bounded_exactly(self):
        self.assertBoundsHoldTheKernel('IFC4', 1000, 'radian')

    def test_ifc2x3_millimetre_elliptical_arcs_in_degrees_are_bounded_exactly(self):
        self.assertBoundsHoldTheKernel('IFC2X3', 1000, 'degree')

    def test_ifc2x3_metre_elliptical_arcs_in_radians_are_bounded_exactly(self):
        self.assertBoundsHoldTheKernel('IFC2X3', 1, 'radian')

    def test_a_low_elliptical_arch_clear_of_the_window_no_longer_refuses_it(self):
        for schema, scale, unit in (('IFC4', 1, 'degree'), ('IFC4', 1000, 'radian'), ('IFC2X3', 1000, 'degree')):
            m = self.model(schema, scale)
            angle_unit(m, unit)
            ends = LOW_ENDS if unit == 'degree' else [math.radians(a) for a in LOW_ENDS]
            made = {
                'points': (self.beside(m, self.low(m)), PAST_THE_END),
                'points against the sense, the other way': (self.beside(m, self.low(m, False, same_sense=False, by='parameters', ends=ends[::-1])), PAST_THE_END),
                'parameters': (self.beside(m, self.low(m, by='parameters', ends=ends)), PAST_THE_END),
                'parameters with points that agree': (self.beside(m, self.low(m, by='parameters', ends=[[e, p] for e, p in zip(ends, ((1, 0.4), (0, 0.4)))])), PAST_THE_END),
                # The same trims the other way round draw the rest of the ellipse, out to s 5.7.
                'points against the sense': (self.beside(m, self.low(m, False)), OUTSIDE),
                'parameters against the sense': (self.beside(m, self.low(m, False, by='parameters', ends=ends)), OUTSIDE),
            }
            report, outcome = self.read(m)
            self.assertOutcomes({name: wanted for name, (_, wanted) in made.items()}, {name: outcome(window) for name, (window, _) in made.items()})
            for name, (window, wanted) in made.items():
                if wanted == OUTSIDE:
                    self.assertIn('the box around it reaches', self.details(report)[window.GlobalId], (schema, name))

    def test_the_extreme_point_of_a_trimmed_elliptical_arc_still_reaches_the_window(self):
        m = self.model('IFC4', 1000)
        angle_unit(m, 'degree')
        # A tall half ellipse over s 1.1 to 2.1 with its ends at h 1.7 and its top at h 2.5: the window is left with h 2 to 3.
        # Turned a little, its highest point is no end and not the end of an axis either.
        c, a, b = (0.5, 0.5), 0.5, 0.8
        tilted = (math.cos(math.radians(10)), math.sin(math.radians(10)))
        made = {
            'points': arc(m, c, a, b, (1, 0.5), (0, 0.5)),
            'parameters': arc(m, c, a, b, 0, 180, master='PARAMETER'),
            'parameters against the sense': arc(m, c, a, b, 180, 0, False, master='PARAMETER'),
            'parameters of a turned ellipse': arc(m, c, a, b, -10, 170, master='PARAMETER', ref=tilted),
        }
        outline = m.polyline([(0, 0.5), (0, 0), (1, 0), (1, 0.5)], closed=False)
        windows = {name: self.beside(m, [across(m, m.polygon(composite(m, outline, curve)), 1.1, 1.2)], 'above the top') for name, curve in made.items()}
        report, outcome = self.read(m)
        self.assertOutcomes(dict.fromkeys(made, OUTSIDE), {name: outcome(window) for name, window in windows.items()})
        self.assertTrue(all('the box around it reaches' in self.details(report)[window.GlobalId] for window in windows.values()), self.details(report))

    def test_elliptical_trims_read_more_than_one_way_stay_refused(self):
        m = self.model('IFC4', 1000)
        angle_unit(m, 'degree')
        a, b = LOW_ENDS
        p, q = (1, 0.4), (0, 0.4)
        cases = {  # name -> (Trim1, Trim2, MasterRepresentation, what the detail says)
            'point at one end, parameter at the other': (p, b, 'CARTESIAN', 'a point at one end and a parameter at the other'),
            'parameter at one end, point at the other': (a, q, 'PARAMETER', 'a point at one end and a parameter at the other'),
            'both at one end, the other kind at the other': ([p, a], q, 'PARAMETER', 'a point at one end and a parameter at the other'),
            'both at both ends, UNSPECIFIED': ([p, a], [q, b], 'UNSPECIFIED', 'MasterRepresentation UNSPECIFIED'),
            'point and parameter that disagree': ([p, a + 30], [q, b], 'CARTESIAN', 'disagree'),
            'two points at one end': ([p, q], q, 'CARTESIAN', 'at one end'),
            'two parameters at one end': ([a, b], b, 'PARAMETER', 'at one end'),
            'nothing at one end': ([], q, 'CARTESIAN', 'at one end'),
            'point off the ellipse': ((1.0, 0.45), q, 'CARTESIAN', 'off its ellipse'),
            'point on the circle of its long axis': (on(LOW_CENTRE, LOW_A, LOW_A, LOW_ENDS[0]), q, 'CARTESIAN', 'off its ellipse'),
            'point at the centre': (LOW_CENTRE, q, 'CARTESIAN', 'off its ellipse'),
        }
        made = {}
        for name, (first, second, master, _) in cases.items():
            curve = arc(m, LOW_CENTRE, LOW_A, LOW_B, first, second, True, master)
            made[name] = self.beside(m, [across(m, m.polygon(segment_of(m, curve, p, q)), 2, 1)])
        lifted = arc(m, LOW_CENTRE, LOW_A, LOW_B, p, q)
        lifted.Trim1 = [m.pt(1, 0.4, 0.1)]
        made['point out of the plane of the ellipse'] = self.beside(m, [across(m, m.polygon(segment_of(m, lifted, p, q)), 2, 1)])
        cases['point out of the plane of the ellipse'] = (None, None, None, 'off its ellipse')
        report, outcome = self.read(m)
        self.assertOutcomes(dict.fromkeys(made, OUTSIDE), {name: outcome(window) for name, window in made.items()})
        details = self.details(report)
        for name, (*_, said) in cases.items():
            extent = details[made[name].GlobalId].partition('its extent is not known')
            self.assertTrue(extent[1] and said in extent[2], (name, details[made[name].GlobalId]))

    def test_elliptical_parameters_without_a_plane_angle_unit_are_not_guessed(self):
        m = self.model('IFC4', 1000)
        parameters = self.beside(m, self.low(m, by='parameters'))
        points = self.beside(m, self.low(m))
        report, outcome = self.read(m)
        self.assertEqual(OUTSIDE, outcome(parameters))
        self.assertIn('no plane angle unit', self.details(report)[parameters.GlobalId])
        self.assertEqual(PAST_THE_END, outcome(points))

    def test_an_elliptical_arc_alone_as_the_outline_and_trims_that_meet(self):
        m = self.model('IFC4')
        angle_unit(m, 'degree')
        whole = arc(m, (5.5, 1.5), 0.4, 0.2, 45, 45, master='PARAMETER')  # the kernel reads a whole ellipse: s 5.1 to 5.9
        alone = arc(m, (0.5, 0.5), 0.5, 0.3, 90, 180, master='PARAMETER')  # closed by the profile itself: s 4.8 to 5.3, its ellipse to 5.8
        windows = {'trims that meet': self.beside(m, [across(m, m.polygon(whole))]), 'an arc alone': self.beside(m, [across(m, m.polygon(alone), 4.8, 1)])}
        _, outcome = self.read(m)
        self.assertOutcomes({'trims that meet': OUTSIDE, 'an arc alone': PAST_THE_END}, {name: outcome(window) for name, window in windows.items()})


if __name__ == '__main__':
    unittest.main()
