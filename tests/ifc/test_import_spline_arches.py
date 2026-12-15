"""P8-19: an opening profile with an IfcBSplineCurveWithKnots or IfcRationalBSplineCurveWithKnots (positive weights), alone
or as a segment of an IfcCompositeCurve, is bounded by the box of its control points: their convex hull holds the curve.
A spline arch clear of a clipped door or window no longer refuses it. A spline with a weight that is not positive, a knot
vector that is not one (knots not increasing, multiplicities out of range or not adding up to the control points and the
degree), a degree below 1, control points off the plane of the profile, or that says it intersects itself (or sits in a
composite curve that says so) leaves the extent not known, so the door or window stays opening_outside_host with the
cause.

Fixtures are authored here with IfcOpenShell (IFC4 in m and mm; IFC2X3 has no such curve); the curve itself is evaluated
here (de Boor) to check the box holds it, and the geometry kernel checks that each bound holds the solid it makes of a
closed spline (it makes none where the spline is a segment of a composite curve). No file from a real authoring tool is
used. Wall coordinates are those of P8-10.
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
from test_import_trimmed_arches import LINES, PAST_THE_END

HALF = math.sqrt(0.5)
# name -> (control points, degree, multiplicities, knots, weights or None): arches from (0, 0.4) to (1, 0.4).
ARCHES = {
    'cubic, clamped': ([(0, 0.4), (0, 0.7), (0.5, 0.85), (1, 0.7), (1, 0.4)], 3, [4, 1, 4], [0, 0.5, 1], None),
    'quadratic, knots not from 0': ([(0, 0.4), (0.1, 0.9), (0.9, 0.9), (1, 0.4)], 2, [3, 1, 3], [2.5, 3, 7], None),
    'half a circle, rational': ([(0, 0.4), (0, 0.9), (0.5, 0.9), (1, 0.9), (1, 0.4)], 2, [3, 2, 3], [0, 0.5, 1], [1, HALF, 1, HALF, 1]),
    'rational with a heavy weight': ([(0, 0.4), (0.2, 1.0), (0.8, 1.0), (1, 0.4)], 2, [3, 1, 3], [0, 0.5, 1], [1, 8, 0.5, 1]),
    'rational, all weights equal': ([(0, 0.4), (0.3, 0.8), (0.7, 0.8), (1, 0.4)], 3, [4, 4], [0, 1], [2, 2, 2, 2]),
    'cubic, control points given in 3D': ([(0, 0.4, 0), (0, 0.7, 0), (0.5, 0.85, 0), (1, 0.7, 0), (1, 0.4, 0)], 3, [4, 1, 4], [0, 0.5, 1], None),
}
# Closed curves that are the whole outline: a degree 1 triangle, a quadratic spline with uniform, unclamped knots whose
# first two control points are repeated at its end, and a whole arch as one quadratic spline, its corners and the ends of
# its top knots of multiplicity 2 (its sides straight, its top two quarters of a circle when rational).
LOOP = [(0.5, 0), (1, 0.3), (0.9, 0.9), (0.4, 1), (0, 0.5), (0.1, 0.1)]
WHOLE = [(0, 0.4), (0, 0.2), (0, 0), (0.5, 0), (1, 0), (1, 0.2), (1, 0.4), (1, 0.9), (0.5, 0.9), (0, 0.9), (0, 0.4)]
CLOSED = {
    'triangle of degree 1': ([(0, 0), (1, 0), (0, 1), (0, 0)], 1, [2, 1, 1, 2], [0, 1, 2, 3], None),
    'closed, unclamped knots': (LOOP + LOOP[:2], 2, [1] * 11, list(range(11)), None),
    'closed, unclamped knots, rational': (LOOP + LOOP[:2], 2, [1] * 11, list(range(11)), [1, 3, 1, 0.5, 1, 2, 1, 3]),
    'whole arch, one spline': (WHOLE, 2, [3, 2, 2, 2, 2, 3], [0, 1, 2, 3, 4, 5], None),
    'whole arch, one rational spline': (WHOLE, 2, [3, 2, 2, 2, 2, 3], [0, 1, 2, 3, 4, 5], [1] * 7 + [HALF, 1, HALF, 1]),
}
# The IfcOpenShell 0.9.0.post1 kernel makes no solid of an outline with a spline as a segment of an IfcCompositeCurve
# (CI runs 49426501850 and 49427918748, every form of ARCHES, 2D or 3D control points): those are checked against their
# curve only, the closed ones against the kernel too.
BASE = [(1, 0.4), (1, 0), (0, 0), (0, 0.4)]


def spline(m, points, degree, multiplicities, knots, weights=None, crossing=False, closed=False):
    kind = 'IfcBSplineCurveWithKnots' if weights is None else 'IfcRationalBSplineCurveWithKnots'
    extra = {} if weights is None else {'WeightsData': [float(w) for w in weights]}
    return m.f.create_entity(kind, Degree=degree, ControlPointsList=[m.pt(*p) for p in points], CurveForm='UNSPECIFIED', ClosedCurve=closed, SelfIntersect=crossing,
                             KnotMultiplicities=list(multiplicities), Knots=[float(k) for k in knots], KnotSpec='UNSPECIFIED', **extra)


def arch(m, form, same_sense=True, crossing=False):
    """The outline of an arch: three sides of a box, then the spline back to its start (or the other way)."""
    curve = spline(m, *form)
    made = composite(m, m.polyline(BASE if same_sense else BASE[::-1], closed=False), curve)
    made.Segments[1].SameSense = same_sense
    made.SelfIntersect = crossing
    return made


def nested(m, inner, crossing=False):
    """`inner`, a composite curve, as the only segment of another one, which says it intersects itself or not."""
    outer = composite(m, inner)
    outer.SelfIntersect = crossing
    return outer


def evaluate(points, degree, multiplicities, knots, weights=None, samples=400):
    """Points of the curve over its whole domain, by de Boor's algorithm in homogeneous coordinates."""
    u = [k for k, n in zip(knots, multiplicities) for _ in range(n)]
    weights = weights or [1.0] * len(points)
    lo, hi = u[degree], u[len(points)]
    found = []
    for i in range(samples + 1):
        t = lo + (hi - lo) * i / samples
        span = max(j for j in range(degree, len(points)) if u[j] <= t)
        d = [(weights[j] * points[j][0], weights[j] * points[j][1], weights[j]) for j in range(span - degree, span + 1)]
        for r in range(1, degree + 1):
            for j in range(degree, r - 1, -1):
                k = j + span - degree
                alpha = (t - u[k]) / (u[k + degree + 1 - r] - u[k])
                d[j] = tuple((1 - alpha) * d[j - 1][c] + alpha * d[j][c] for c in range(3))
        found.append((d[degree][0] / d[degree][2], d[degree][1] / d[degree][2]))
    return found


def box(points):
    return [(min(c), max(c)) for c in zip(*points)]


class SplineArches(Annotated):
    maxDiff = None
    setUp, model, read = horizontal.HorizontalOpenings.setUp, horizontal.HorizontalOpenings.model, horizontal.HorizontalOpenings.read
    window, bare, beside, details = arched.ArchedOpenings.window, arched.ArchedOpenings.bare, arched.ArchedOpenings.beside, arched.ArchedOpenings.details
    assertOutcomes = faceted.FacetedBoxes.assertOutcomes

    @classmethod
    def setUpClass(cls):
        cls.ifc = load()
        (ROOT / '.bim/ifc-tests').mkdir(parents=True, exist_ok=True)

    def assertHullsHoldTheKernel(self, scale):
        m = self.model('IFC4', scale)
        made = {}  # name -> (opening, form, the other points of the outline, whether the kernel must make its solid)
        for name, form in ARCHES.items():
            made[name] = self.bare(m, m.wall(), [across(m, m.polygon(arch(m, form)), 2, 1)]), form, BASE, False
            made[name + ', drawn the other way'] = self.bare(m, m.wall(), [across(m, m.polygon(arch(m, form, same_sense=False)), 2, 1)]), form, BASE, False
        for name, form in CLOSED.items():
            made[name] = self.bare(m, m.wall(), [across(m, m.polygon(spline(m, *form, closed=True)), 2, 1)]), form, [], True
        written = ifcopenshell.open(str(m.write(self.dir / 'model.ifc')))
        reader = self.ifc.Reader(written)
        failures = []
        drawn = []
        for name, (opening, form, others, required) in made.items():
            hull = box(form[0] + others)
            curve = box(evaluate(*form) + others)
            try:
                got = reader.extent(written.by_guid(opening.GlobalId), LINES)
            except Exception as error:  # noqa: BLE001 - every variant is reported, not only the first
                failures.append((name, 'refused', str(error)))
                continue
            try:
                kernel = kernel_bounds(opening)
                drawn.append(name)
            except RuntimeError as error:
                if required:
                    failures.append((name, 'the kernel makes no solid', str(error)[:160]))
                kernel = None
            for axis, (lo, hi), (want_lo, want_hi), (c_lo, c_hi), (k_lo, k_hi) in zip('sh', (got[0], got[2]), hull, curve, (kernel[0], kernel[2]) if kernel else ((-math.inf, math.inf),) * 2):
                shift = 2 if axis == 's' else 1
                want_lo, want_hi, c_lo, c_hi = want_lo + shift, want_hi + shift, c_lo + shift, c_hi + shift
                where = (name, axis, 'got', (round(lo, 7), round(hi, 7)), 'control points', (round(want_lo, 7), round(want_hi, 7)),
                         'curve', (round(c_lo, 7), round(c_hi, 7)), 'kernel', (round(k_lo, 7), round(k_hi, 7)))
                if abs(lo - want_lo) > 1e-5 or abs(hi - want_hi) > 1e-5:
                    failures.append(('not the box of the control points',) + where)
                if not (lo <= c_lo and c_hi <= hi):
                    failures.append(('smaller than the curve',) + where)
                if kernel and not (lo <= k_lo + 1e-6 and k_hi <= hi + 1e-6):
                    failures.append(('smaller than the solid',) + where)
                if kernel and not (k_lo <= c_lo + 0.02 and k_hi >= c_hi - 0.02):
                    failures.append(('the kernel draws another curve',) + where)
            if kernel and not (got[1][0] <= kernel[1][0] + 1e-6 and kernel[1][1] <= got[1][1] + 1e-6):
                failures.append(('smaller than the solid across the wall', name, got[1], kernel[1]))
        self.assertEqual([], failures, scale)
        self.assertTrue(set(CLOSED) <= set(drawn), drawn)

    def test_ifc4_metre_spline_arches_are_bounded_by_their_control_points(self):
        self.assertHullsHoldTheKernel(1)

    def test_ifc4_millimetre_spline_arches_are_bounded_by_their_control_points(self):
        self.assertHullsHoldTheKernel(1000)

    def test_a_spline_arch_clear_of_the_window_no_longer_refuses_it(self):
        for scale in (1, 1000):
            m = self.model('IFC4', scale)
            reaching = ([(0, 0.4), (0.3, 0.9), (1.4, 0.9), (1, 0.4)], 2, [3, 1, 3], [0, 0.5, 1], None)  # a control point at s 5.6
            made = {
                'cubic': (self.beside(m, [across(m, m.polygon(arch(m, ARCHES['cubic, clamped'])), 4.2, 1)]), PAST_THE_END),
                'rational': (self.beside(m, [across(m, m.polygon(arch(m, ARCHES['half a circle, rational'], same_sense=False)), 4.2, 1)]), PAST_THE_END),
                'closed': (self.beside(m, [across(m, m.polygon(spline(m, *CLOSED['closed, unclamped knots'], closed=True)), 4.2, 1)]), PAST_THE_END),
                # Its curve stays before s 5.5, but nothing tells that from its control points.
                'a control point in the window': (self.beside(m, [across(m, m.polygon(arch(m, reaching)), 4.2, 1)]), OUTSIDE),
            }
            self.assertLess(max(p[0] for p in evaluate(*reaching)) + 4.2, 5.5)
            report, outcome = self.read(m)
            self.assertOutcomes({name: wanted for name, (_, wanted) in made.items()}, {name: outcome(window) for name, (window, _) in made.items()})
            self.assertIn('the box around it reaches', self.details(report)[made['a control point in the window'][0].GlobalId], scale)

    def test_splines_that_are_not_bounded_by_their_control_points_are_refused(self):
        m = self.model('IFC4', 1000)
        points = ARCHES['cubic, clamped'][0]
        cubic = dict(points=points, degree=3, multiplicities=[4, 1, 4], knots=[0, 0.5, 1], weights=None)

        def outline(crossing=False, **changes):
            form = dict(cubic, **changes)
            return arch(m, (form['points'], form['degree'], form['multiplicities'], form['knots'], form['weights']), crossing=crossing)

        crossing = spline(m, points, 3, [4, 1, 4], [0, 0.5, 1], crossing=True)
        cases = {  # name -> (outline, what the detail says)
            'a weight of 0': (outline(weights=[1, 0, 1, 1, 1]), 'weight'),
            'a negative weight': (outline(weights=[1, 1, -0.5, 1, 1]), 'weight'),
            'fewer weights than control points': (outline(weights=[1, 1, 1, 1]), 'weight'),
            'knots that go down': (outline(knots=[0, 0.7, 0.5]), 'knot'),
            'a knot repeated instead of counted twice': (outline(knots=[0, 0, 1]), 'knot'),
            'multiplicities that do not add up': (outline(multiplicities=[4, 1, 3]), 'knot'),
            'an end knot more than degree + 1 times': (outline(multiplicities=[5, 1, 3]), 'knot'),
            'an inner knot more than degree times': (outline(degree=2, multiplicities=[3, 3, 2]), 'knot'),
            'more multiplicities than knots': (outline(knots=[0, 1]), 'knot'),
            'degree 0': (outline(degree=0, multiplicities=[1, 3, 1], knots=[0, 0.5, 1]), 'degree'),
            'fewer control points than the degree needs': (outline(points=points[:3], multiplicities=[4, 2], knots=[0, 1]), 'control points'),
            'control point out of the plane of the profile': (outline(points=[(0, 0.4), (0, 0.7, 0.1), (0.5, 0.85), (1, 0.7), (1, 0.4)]), 'outside the plane'),
            'a spline that says it intersects itself': (composite(m, m.polyline(BASE, closed=False), crossing), 'intersects itself'),
            'an outline that says it intersects itself': (outline(crossing=True), 'intersects itself'),
            'a closed spline that says it intersects itself': (spline(m, *CLOSED['triangle of degree 1'], crossing=True, closed=True), 'intersects itself'),
            'more weights than control points': (outline(weights=[1, 1, 1, 1, 1, 1]), 'weight'),
            'a spline under a nested composite whose outer one says it intersects itself': (nested(m, outline(), crossing=True), 'intersects itself'),
        }
        made = {name: self.beside(m, [across(m, m.polygon(curve), 2, 1)]) for name, (curve, _) in cases.items()}
        report, outcome = self.read(m)
        self.assertOutcomes(dict.fromkeys(made, OUTSIDE), {name: outcome(window) for name, window in made.items()})
        details = self.details(report)
        for name, (_, said) in cases.items():
            extent = details[made[name].GlobalId].partition('its extent is not known')
            self.assertTrue(extent[1] and said in extent[2], (name, details[made[name].GlobalId]))

    def test_weights_that_are_not_finite_are_refused(self):
        # IfcOpenShell refuses to set a weight that is not finite (CI run 49458047344), so a real spline is read through a
        # stand-in that gives such weights and everything else from it.
        m = self.model('IFC4')
        form = ARCHES['half a circle, rational']
        curve = spline(m, *form)
        reader = self.ifc.Reader(m.f)

        class Weighted:
            def __init__(self, weights):
                self.WeightsData = weights

            def __getattr__(self, name):
                return getattr(curve, name)

        reader._spline(Weighted(curve.WeightsData), lambda parts=1: None)  # the stand-in itself is read
        for weight in (math.nan, math.inf, -math.inf):
            weights = list(form[4])
            weights[1] = weight
            with self.assertRaises(self.ifc.Unmappable, msg=weight) as refused:
                reader._spline(Weighted(tuple(weights)), lambda parts=1: None)
            self.assertIn('weight', refused.exception.detail, weight)

if __name__ == '__main__':
    unittest.main()
