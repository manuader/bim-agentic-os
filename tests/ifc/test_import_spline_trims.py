"""P8-21: an IfcTrimmedCurve on an IfcBSplineCurveWithKnots or IfcRationalBSplineCurveWithKnots, trimmed by points, by
parameters or by both, is bounded by the box of the control points of its trimmed part (found by knot insertion), and
that box holds the curve between its trims. An outline with a spline whose curve crosses itself, another spline or
another segment of the outline is refused with the cause, also when it says it does not intersect itself
(SelfIntersect FALSE) or says nothing. IFC2X3 IfcBezierCurve and IfcRationalBezierCurve are bounded the same way.

Fixtures are authored here with IfcOpenShell (IFC4 and IFC2X3, in m and mm). The curve is evaluated here (de Boor) and
the control points of a trimmed part are found here another way (blossoms: each is the curve's polar form at a run of
its knots), so the importer is checked against neither its own insertion nor the geometry kernel, which makes no solid
of an outline with a spline segment (P8-19). No file from a real authoring tool is used. Wall coordinates are those of
P8-10; each outline is placed at s 2, h 1.
"""
import math
import time
import unittest

import ifcopenshell

import test_import_faceted_boxes as faceted
import test_import_horizontal_openings as horizontal
import test_import_arched_openings as arched
from test_import_arched_openings import across, composite
from test_import_clipped_openings import OUTSIDE
from test_import_horizontal_openings import ROOT
from test_import_spline_arches import ARCHES, BASE, CLOSED, spline
from test_import_thirdparty import Annotated, load
from test_import_trimmed_arches import LINES

HALF = math.sqrt(0.5)
# name -> (control points, degree, multiplicities, knots, weights or None); their curves are convex, so a chord between
# two of their points never crosses them.
FORMS = {name: ARCHES[name] for name in ('cubic, clamped', 'quadratic, knots not from 0', 'half a circle, rational', 'rational with a heavy weight')}
FORMS.update({name: CLOSED[name] for name in ('closed, unclamped knots', 'closed, unclamped knots, rational')})
# A cubic arch that dips below its base, h 0, between s 0 and 1.
DIPPING = ([(0, 0.4), (0.2, -0.6), (0.8, -0.6), (1, 0.4)], 3, [4, 4], [0, 1], None)
# A cubic that makes a loop: its curve crosses itself (y is 3 t (1 - t), the same at t and 1 - t).
LOOPING = ([(0, 0), (1.5, 1), (-0.5, 1), (1, 0)], 3, [4, 4], [0, 1], None)
# A closed spline of degree 1 drawn as a bow tie: it crosses itself at (0.5, 0.5).
BOW_TIE = ([(0, 0), (1, 1), (1, 0), (0, 1), (0, 0)], 1, [2, 1, 1, 1, 2], [0, 1, 2, 3, 4], None)
# Crossings exactly where the curve is halved to flatten it (review of P8-21): closed by the line from (1, 0) to (0, 0),
# the first crosses it at t 0.5, at (0.5, 0), the second at t 0.25, where y = 10 t (1 - t) (4 t - 1) / 10 is 0.
HALVED = ([(0, 0), (0.3, 0.4), (0.7, -0.4), (1, 0)], 3, [4, 4], [0, 1], None)
QUARTER = ([(0, 0), (1 / 3, -1 / 3), (2 / 3, 1), (1, 0)], 3, [4, 4], [0, 1], None)
# An arch whose top, (0.5, 0.6) at t 0.5, is a corner of a polyline that passes through it there and nowhere else.
CAP = ([(0, 0), (0, 0.8), (1, 0.8), (1, 0)], 3, [4, 4], [0, 1], None)
CAP_LINE = [(1, 0), (0.5, 0.3), (0.5, 0.6), (0.5, 0.9), (-0.1, 0.9), (-0.1, 0), (0, 0)]
# Two splines that cross at their middles, (0.5, 0.5), where both are halved; closed by lines on the right and the left.
RISING = ([(0, 0), (0.2, 0.4), (0.8, 0.6), (1, 1)], 3, [4, 4], [0, 1], None)
FALLING = ([(1, 0), (0.8, 0.4), (0.2, 0.6), (0, 1)], 3, [4, 4], [0, 1], None)
CROSSING_TOLERANCE = 1e-4  # of the importer: a share of the diagonal of the box of the points of the outline


def near_miss(times):
    """An arch that dips towards its base, h 0, and comes `times` CROSSING_TOLERANCE of the size of its outline above
    it at t 0.5 (y = 0.1 + 0.75 c there), without touching it."""
    low = -0.5
    for _ in range(60):
        size = math.hypot(1, 0.4 - low)
        low = (times * CROSSING_TOLERANCE * size - 0.1) / 0.75
    return [(0, 0.4), (0.2, low), (0.8, low), (1, 0.4)], 3, [4, 4], [0, 1], None


def expanded(form):
    points, degree, multiplicities, knots, weights = form
    return [float(k) for k, n in zip(knots, multiplicities) for _ in range(n)]


def domain(form):
    u = expanded(form)
    return u[form[1]], u[len(form[0])]


def homogeneous(form):
    points, _, _, _, weights = form
    weights = weights or [1.0] * len(points)
    return [(w * p[0], w * p[1], w) for p, w in zip(points, weights)]


def de_boor(form, span, arguments):
    """The polar form (blossom) of the polynomial piece of the curve on knot span `span` at `arguments` (degree of
    them); with all of them the same parameter t it is the point at t. Homogeneous, then projected."""
    u, degree, h = expanded(form), form[1], homogeneous(form)
    d = [h[j] for j in range(span - degree, span + 1)]
    for r in range(1, degree + 1):
        x = arguments[r - 1]
        for j in range(degree, r - 1, -1):
            k = j + span - degree
            alpha = (x - u[k]) / (u[k + degree + 1 - r] - u[k])
            d[j] = tuple((1 - alpha) * d[j - 1][c] + alpha * d[j][c] for c in range(3))
    return d[degree][0] / d[degree][2], d[degree][1] / d[degree][2]


def span_of(form, t):
    u, degree, count = expanded(form), form[1], len(form[0])
    return max(j for j in range(degree, count) if u[j] <= t and u[j] < u[j + 1])


def at(form, t):
    return de_boor(form, span_of(form, t), [t] * form[1])


def between(form, a, b, samples=400):
    """Points of the curve from parameter a to b."""
    return [at(form, a + (b - a) * i / samples) for i in range(samples + 1)]


def part(form, a, b):
    """The control points of the curve over [a, b] as a clamped spline: knots a and b degree + 1 times with the knots
    between; control point i is the polar form at its knots i + 1 to i + degree, on any knot span among i to i + degree
    that is not empty."""
    degree = form[1]
    v = [a] * (degree + 1) + [k for k in expanded(form) if a < k < b] + [b] * (degree + 1)
    found = []
    for i in range(len(v) - degree - 1):
        k = next(k for k in range(i, i + degree + 1) if v[k] < v[k + 1])
        found.append(de_boor(form, span_of(form, (v[k] + v[k + 1]) / 2), v[i + 1:i + degree + 1]))
    return found


def box(points):
    return [(min(c), max(c)) for c in zip(*points)]


def bezier(form):
    """The same curve as an IFC2X3 Bezier curve: knots 0 to segments, degree + 1 times at the ends and degree times
    between (ISO 10303-42)."""
    points, degree, _, _, weights = form
    segments = (len(points) - 1) // degree
    return points, degree, [degree + 1] + [degree] * (segments - 1) + [degree + 1], list(range(segments + 1)), weights


def bezier_curve(m, points, degree, weights=None, crossing=False, closed=False):
    kind = 'IfcBezierCurve' if weights is None else 'IfcRationalBezierCurve'
    extra = {} if weights is None else {'WeightsData': [float(w) for w in weights]}
    return m.f.create_entity(kind, Degree=degree, ControlPointsList=[m.pt(*p) for p in points], CurveForm='UNSPECIFIED', ClosedCurve=closed, SelfIntersect=crossing, **extra)


def trim(m, end):
    """A trim select list: ('t', parameter), ('p', point) or a list of both."""
    ends = end if type(end) is list else [end]
    return [m.f.create_entity('IfcParameterValue', float(value)) if kind == 't' else m.pt(*value) for kind, value in ends]


def trimmed(m, basis, trim1, trim2, sense=True, master=None):
    kinds = {kind for end in (trim1, trim2) for kind, _ in (end if type(end) is list else [end])}
    master = master or ('PARAMETER' if kinds == {'t'} else 'CARTESIAN' if kinds == {'p'} else 'UNSPECIFIED')
    return m.f.create_entity('IfcTrimmedCurve', BasisCurve=basis, Trim1=trim(m, trim1), Trim2=trim(m, trim2), SenseAgreement=sense, MasterRepresentation=master)


def chord(m, piece, start, end):
    """The outline of a trimmed piece closed by the straight line back from its end to its start."""
    return composite(m, piece, m.polyline([end, start], closed=False))


class SplineTrims(Annotated):
    maxDiff = None
    setUp, model, read = horizontal.HorizontalOpenings.setUp, horizontal.HorizontalOpenings.model, horizontal.HorizontalOpenings.read
    bare, beside, details = arched.ArchedOpenings.bare, arched.ArchedOpenings.beside, arched.ArchedOpenings.details
    window = arched.ArchedOpenings.window
    assertOutcomes = faceted.FacetedBoxes.assertOutcomes

    @classmethod
    def setUpClass(cls):
        cls.ifc = load()
        (ROOT / '.bim/ifc-tests').mkdir(parents=True, exist_ok=True)

    def trims(self, name, form):
        """name -> (outline builder, the parts of the curve it draws as (a, b) parameter pairs, its expected control
        points): the curve trimmed in several ways, closed by the straight line back from the end of its piece."""
        lo, hi = domain(form)
        a, b = lo + 0.2 * (hi - lo), lo + 0.7 * (hi - lo)
        knot = next((k for k in expanded(form) if lo + 0.3 * (hi - lo) < k < hi), None)
        closed = math.dist(at(form, lo), at(form, hi)) < 1e-9
        end = ('t', hi) if closed else ('p', at(form, hi))  # the end of a closed curve is also its start, met twice
        rows = {  # said -> (Trim1, Trim2, SenseAgreement, start and end of the closing line, parts drawn, control points)
            'by parameters': (('t', a), ('t', b), True, (a, b), [(a, b)], part(form, a, b)),
            'by parameters, against its sense': (('t', b), ('t', a), False, (a, b), [(a, b)], part(form, a, b)),
            'by points': (('p', at(form, a)), ('p', at(form, b)), True, (a, b), [(a, b)], part(form, a, b)),
            'by points, against its sense': (('p', at(form, b)), ('p', at(form, a)), False, (a, b), [(a, b)], part(form, a, b)),
            'by both': ([('p', at(form, a)), ('t', a)], [('t', b), ('p', at(form, b))], True, (a, b), [(a, b)], part(form, a, b)),
            'from its start': (('t', lo), ('t', b), True, (lo, b), [(lo, b)], part(form, lo, b)),
            'to its end': (('t', a), end, True, (a, hi), [(a, hi)], part(form, a, hi)),
            'trims that meet': (('t', a), ('t', a), True, (a, hi), [(lo, hi)], form[0]),
        }
        if closed:  # Trim1 after Trim2 in its sense: the curve goes on through its end; the whole curve bounds it.
            rows['past its end'] = (('t', b), ('t', a), True, (b, a), [(b, hi), (lo, a)], form[0])
        if knot is not None:
            rows['at an inner knot'] = (('t', a), ('t', knot), True, (a, knot), [(a, knot)], part(form, a, knot))

        def outline(trim1, trim2, sense, ends):
            return lambda m: chord(m, trimmed(m, spline(m, *form), trim1, trim2, sense), at(form, ends[0]), at(form, ends[1]))

        return {f'{name}, {said}': (outline(*row[:4]), row[4], row[5]) for said, row in rows.items()}

    def assertBounded(self, schema, scale, cases):
        """cases: name -> (outline, form, its parts drawn, expected control points, the other points of the outline)."""
        m = self.model(schema, scale)
        made = {name: (self.bare(m, m.wall(), [across(m, m.polygon(outline(m)), 2, 1)]), form, drawn, wanted, others) for name, (outline, form, drawn, wanted, others) in cases.items()}
        written = ifcopenshell.open(str(m.write(self.dir / 'model.ifc')))
        reader = self.ifc.Reader(written)
        failures = []
        for name, (opening, form, drawn, wanted, others) in made.items():
            try:
                got = reader.extent(written.by_guid(opening.GlobalId), LINES)
            except Exception as error:  # noqa: BLE001 - every case is reported, not only the first
                failures.append((name, 'refused', str(error)))
                continue
            whole = box(list(form[0]) + others)
            hull = box(list(wanted) + others)
            curve = box([p for a, b in drawn for p in between(form, a, b)] + others)
            for axis, (lo, hi), (w_lo, w_hi), (c_lo, c_hi), (h_lo, h_hi) in zip('sh', (got[0], got[2]), hull, curve, whole):
                shift = 2 if axis == 's' else 1
                w_lo, w_hi, c_lo, c_hi, h_lo, h_hi = w_lo + shift, w_hi + shift, c_lo + shift, c_hi + shift, h_lo + shift, h_hi + shift
                where = (name, axis, 'got', (round(lo, 7), round(hi, 7)), 'control points of the part', (round(w_lo, 7), round(w_hi, 7)),
                         'curve', (round(c_lo, 7), round(c_hi, 7)), 'whole control points', (round(h_lo, 7), round(h_hi, 7)))
                if abs(lo - w_lo) > 1e-5 or abs(hi - w_hi) > 1e-5:
                    failures.append(('not the box of the control points of its part',) + where)
                if not (lo <= c_lo and c_hi <= hi):
                    failures.append(('smaller than the curve',) + where)
        self.assertEqual([], failures, (schema, scale))

    def assertTrimsBounded(self, scale):
        cases = {case: (outline, form, drawn, wanted, []) for name, form in FORMS.items() for case, (outline, drawn, wanted) in self.trims(name, form).items()}
        self.assertBounded('IFC4', scale, cases)
        # The planted trims are tighter than the whole curve: a box of all its control points would not pass.
        tighter = [case for case, (_, form, _, wanted, _) in cases.items() if box(wanted) != box(form[0])]
        self.assertGreater(len(tighter), 30, tighter)
        self.assertEqual(2, sum(case.endswith('past its end') for case in cases))

    def test_ifc4_metre_trimmed_splines_are_bounded_by_the_control_points_of_their_part(self):
        self.assertTrimsBounded(1)

    def test_ifc4_millimetre_trimmed_splines_are_bounded_by_the_control_points_of_their_part(self):
        self.assertTrimsBounded(1000)

    def test_the_blossoms_of_a_part_draw_the_same_curve(self):
        # The test's own control points of a part, as a clamped spline, give the curve's points between its trims
        # (polynomial forms; the rational ones are the same blossoms taken in homogeneous coordinates).
        for name, form in FORMS.items():
            if form[4]:
                continue
            lo, hi = domain(form)
            a, b = lo + 0.2 * (hi - lo), lo + 0.7 * (hi - lo)
            v = [a] * (form[1] + 1) + [k for k in expanded(form) if a < k < b] + [b] * (form[1] + 1)
            points = part(form, a, b)
            multiplicities, knots = [], []
            for k in v:
                if knots and knots[-1] == k:
                    multiplicities[-1] += 1
                else:
                    knots.append(k)
                    multiplicities.append(1)
            sub = (points, form[1], multiplicities, knots, None)
            for i in range(11):
                t = a + (b - a) * i / 10
                for got, want in zip(at(sub, t), at(form, t)):
                    self.assertAlmostEqual(got, want, 9, (name, t))

    def test_ifc2x3_bezier_curves_are_bounded_like_splines(self):
        quarter = bezier(([(0, 0.4), (0, 0.9), (0.5, 0.9), (1, 0.9), (1, 0.4)], 2, None, None, [1, HALF, 1, HALF, 1]))
        cubic = bezier(([(0, 0.4), (0, 0.7), (0.5, 0.85), (1, 0.7), (1, 0.4)], 4, None, None, None))
        pieces = bezier(([(0, 0.4), (0, 0.6), (0.2, 0.8), (0.5, 0.85), (0.8, 0.8), (1, 0.6), (1, 0.4)], 3, None, None, None))
        loop = bezier(([(0.5, 0), (1, 0), (1, 0.5), (1, 1), (0.5, 1), (0, 1), (0, 0.5), (0, 0), (0.5, 0)], 2, None, None, [1, HALF, 1, HALF, 1, HALF, 1, HALF, 1]))
        cases = {}
        for name, form in (('rational, half a circle', quarter), ('one piece of degree 4', cubic), ('two cubic pieces', pieces)):
            points, degree, _, _, weights = form
            cases[name] = (lambda m, f=form: composite(m, m.polyline(BASE, closed=False), bezier_curve(m, f[0], f[1], f[4])), form, [domain(form)], points, BASE)
            lo, hi = domain(form)
            a, b = lo + 0.2 * (hi - lo), lo + 0.7 * (hi - lo)
            cases[name + ', trimmed by points'] = (lambda m, f=form, a=a, b=b: chord(m, trimmed(m, bezier_curve(m, f[0], f[1], f[4]), ('p', at(f, a)), ('p', at(f, b))), at(f, a), at(f, b)),
                                                   form, [(a, b)], part(form, a, b), [])
        cases['closed, rational, a whole circle'] = (lambda m: bezier_curve(m, loop[0], loop[1], loop[4], closed=True), loop, [domain(loop)], loop[0], [])
        for scale in (1, 1000):
            self.assertBounded('IFC2X3', scale, cases)

    def test_outlines_whose_splines_cross_are_refused(self):
        for schema in ('IFC4', 'IFC2X3'):
            m = self.model(schema, 1000)

            def curve(form, crossing=False, closed=False):
                if schema == 'IFC2X3':
                    return bezier_curve(m, form[0], form[1], form[4], crossing=crossing, closed=closed)
                return spline(m, *form, crossing=crossing, closed=closed)

            def flagged(made, flag):
                made.SelfIntersect = flag
                return made

            lo, hi = domain(DIPPING)
            cases = {}
            for said, flag in (('FALSE', False), ('unset', None)):
                cases.update({
                    f'an arch that dips through its base, SelfIntersect {said}': flagged(composite(m, m.polyline(BASE, closed=False), curve(DIPPING)), flag),
                    f'a loop, SelfIntersect {said}': flagged(composite(m, curve(LOOPING), m.polyline([(1, 0), (0, 0)], closed=False)), flag),
                    f'a closed spline drawn as a bow tie, SelfIntersect {said}': flagged(curve(BOW_TIE, closed=True), flag),
                    f'a crossing where the curve is halved, SelfIntersect {said}': flagged(composite(m, curve(HALVED), m.polyline([(1, 0), (0, 0)], closed=False)), flag),
                    f'a crossing at a quarter of the curve, SelfIntersect {said}': flagged(composite(m, curve(QUARTER), m.polyline([(1, 0), (0, 0)], closed=False)), flag),
                    f'a polyline corner on the curve, passing through it, SelfIntersect {said}': flagged(composite(m, curve(CAP), m.polyline(CAP_LINE, closed=False)), flag),
                    f'two splines crossing where both are halved, SelfIntersect {said}': flagged(composite(m, curve(RISING), m.polyline([(1, 1), (1, 0)], closed=False), curve(FALLING), m.polyline([(0, 1), (0, 0)], closed=False)), flag),
                })
            # Two splines that cross each other once, each clear of the base and of itself: the second runs back over the first
            # and under it.
            first = ([(0, 0.4), (0.3, 1.2), (1, 0.6)], 2, [3, 3], [0, 1], None)
            second = ([(1, 0.6), (0.2, 1.4), (0.2, 0.3), (1, 0.4)], 3, [4, 4], [0, 1], None)
            cases['two splines that cross each other'] = composite(m, m.polyline(BASE, closed=False), curve(first), curve(second))
            cases['a nested outline whose spline crosses its base'] = composite(m, composite(m, m.polyline(BASE, closed=False), curve(DIPPING)))
            if schema == 'IFC4':
                a, b = lo + 0.05 * (hi - lo), lo + 0.95 * (hi - lo)
                cases['a trimmed spline that crosses the base'] = composite(m, trimmed(m, curve(DIPPING), ('t', a), ('t', b)), m.polyline([at(DIPPING, b), (1, 0), (0, 0), at(DIPPING, a)], closed=False))
                # An open curve trimmed from 0.95 past its end to 0.05: a kernel draws it from 0.05 to 0.95, which
                # crosses the base; it is refused for its trims, never read as the two ends.
                cases['an open spline trimmed past its end'] = composite(m, trimmed(m, curve(DIPPING), ('t', b), ('t', a)), m.polyline([at(DIPPING, a), (0, 0), (1, 0), at(DIPPING, b)], closed=False))
            made = {name: self.beside(m, [across(m, m.polygon(outline), 2, 1)]) for name, outline in cases.items()}
            report, outcome = self.read(m)
            self.assertOutcomes(dict.fromkeys(made, OUTSIDE), {name: outcome(window) for name, window in made.items()})
            details = self.details(report)
            for name in cases:
                extent = details[made[name].GlobalId].partition('its extent is not known')
                said = 'past its end' if name == 'an open spline trimmed past its end' else 'crosses'
                self.assertTrue(extent[1] and said in extent[2], (schema, name, details[made[name].GlobalId]))

    def test_splines_that_come_near_without_crossing_are_bounded(self):
        # 1.2 and 2 times CROSSING_TOLERANCE of the size of the outline above its base: not a crossing.
        for schema in ('IFC4', 'IFC2X3'):
            cases = {}
            for times in (1.2, 2):
                form = near_miss(times)
                make = bezier_curve if schema == 'IFC2X3' else None
                cases[f'{times} tolerances above the base'] = (
                    lambda m, f=form, make=make: composite(m, m.polyline(BASE, closed=False), make(m, f[0], f[1]) if make else spline(m, *f)), form, [(0, 1)], form[0], BASE)
            for scale in (1, 1000):
                self.assertBounded(schema, scale, cases)

    def test_pieces_that_do_not_quite_meet_are_joined(self):
        # Second review of P8-21: an outline whose next piece starts a little off the end of a spline, above or below
        # it, is read as joined there, not as crossing it (trim points are taken as on a curve up to ~2.4e-3 of its size).
        meeting = ([(0, 0), (0, 0.5), (0.5, 0.5), (1, 0.5)], 3, [4, 4], [0, 1], None)
        cubic = FORMS['cubic, clamped']
        cases = {}
        for d in (1e-7, 1e-5, 1e-3):
            for said, sign in (('above', 1), ('below', -1)):
                others = [(1 - d, 0.5 + sign * d), (1, 0), (0, 0)]
                cases[f'a line starting {d} m {said} the end of a spline'] = (lambda m, others=others: composite(m, spline(m, *meeting), m.polyline(others, closed=False)), meeting, [(0, 1)], meeting[0], others)
        for off in (1e-3, -1e-3):
            others = [(at(cubic, 0.7)[0], at(cubic, 0.7)[1] + off), (at(cubic, 0.2)[0], at(cubic, 0.2)[1] + off)]
            cases[f'a trimmed spline closed by a line {off} m off its ends'] = (lambda m, others=others: composite(m, trimmed(m, spline(m, *cubic), ('t', 0.2), ('t', 0.7)), m.polyline(others, closed=False)),
                                                                              cubic, [(0.2, 0.7)], part(cubic, 0.2, 0.7), others)
        for scale in (1, 1000):
            self.assertBounded('IFC4', scale, cases)

    def test_detailed_splines_in_a_large_outline_take_little_time(self):
        # Second review of P8-21: a spline of many control points in a corner of a 1000 m square, and a zigzag across
        # the square closed by one spline, are read or refused for their size in seconds, never minutes.
        m = self.model('IFC4')
        wiggle = [(i * 0.02, i % 2) for i in range(1000)]

        def clustered(points):
            n = len(points)
            return spline(m, points, 3, [4] + [1] * (n - 4) + [4], list(range(n - 2)))

        zigzag = [(i * 0.5, (i % 2) * 1000) for i in range(2001)]
        cases = {
            '1000 control points': composite(m, clustered(wiggle), m.polyline([wiggle[-1], (1000, 1), (1000, 1000), (0, 1000), (0, 0)], closed=False)),
            '300 control points': composite(m, clustered(wiggle[:300]), m.polyline([wiggle[299], (1000, 1), (1000, 1000), (0, 1000), (0, 0)], closed=False)),
            'a zigzag of 2001 points': composite(m, m.polyline(zigzag, closed=False), spline(m, [(1000, 0), (700, -300), (300, -300), (0, 0)], 3, [4, 4], [0, 1])),
        }
        # 300 parallel strokes 0.2 m apart as a spline of degree 1, each 76 m long, so that the box of every one of its
        # 600 segments holds all the others: every pair is compared, and charged, so it is refused for its size.
        strokes = []
        for k in range(300):
            ends = [(10, 0.2 * k + 10), (40, 0.2 * k + 80)]
            strokes += ends if k % 2 == 0 else ends[::-1]
        cases['300 parallel strokes'] = composite(m, spline(m, strokes, 1, [2] + [1] * 598 + [2], list(range(600))),
                                                  m.polyline([strokes[-1], (0, strokes[-1][1]), (0, 1000), (1000, 1000), (1000, 0), (10, 0), strokes[0]], closed=False))
        made = {name: self.bare(m, m.wall(), [across(m, m.polygon(outline), 2, 1)]) for name, outline in cases.items()}
        written = ifcopenshell.open(str(m.write(self.dir / 'model.ifc')))
        reader = self.ifc.Reader(written)
        found = {}
        for name, opening in made.items():
            start = time.perf_counter()
            try:
                reader.extent(written.by_guid(opening.GlobalId), LINES)
                said = 'bounded'
            except self.ifc.Unmappable as refused:
                said = refused.detail
            found[name] = (round(time.perf_counter() - start, 1), said)
        self.assertTrue(all(seconds < 30 and (said == 'bounded' or 'too many parts' in said) for seconds, said in found.values()), found)
        self.assertIn('too many parts', found['300 parallel strokes'][1], found)

    def test_the_planted_crossings_are_real_and_the_bounded_outlines_have_none(self):
        # The fixtures themselves, checked on the evaluated curves: the refused ones cross, the others only touch.
        def crossings(polylines):
            segments = [(p, q) for line in polylines for p, q in zip(line, line[1:])]
            found = 0
            for i, (a, b) in enumerate(segments):
                for c, d in segments[i + 2:]:
                    sides = [((b[0] - a[0]) * (y[1] - a[1]) - (b[1] - a[1]) * (y[0] - a[0])) for y in (c, d)]
                    other = [((d[0] - c[0]) * (y[1] - c[1]) - (d[1] - c[1]) * (y[0] - c[0])) for y in (a, b)]
                    if sides[0] * sides[1] < -1e-12 and other[0] * other[1] < -1e-12:
                        found += 1
            return found

        lo, hi = domain(DIPPING)
        self.assertGreater(crossings([between(DIPPING, lo, hi, 200), BASE]), 0)
        # 199 samples, so that no sample is the very point where the curve crosses.
        for form, line in ((HALVED, [(1, 0), (0, 0)]), (QUARTER, [(1, 0), (0, 0)]), (CAP, CAP_LINE)):
            self.assertGreater(crossings([between(form, 0, 1, 199), line]), 0, form)
        self.assertGreater(crossings([between(RISING, 0, 1, 199), between(FALLING, 0, 1, 199)]), 0)
        self.assertEqual((0.5, 0.0), tuple(round(v, 12) + 0.0 for v in at(HALVED, 0.5)))
        self.assertAlmostEqual(0.0, at(QUARTER, 0.25)[1], 12)
        self.assertEqual((0.5, 0.6), tuple(round(v, 12) for v in at(CAP, 0.5)))
        for times in (1.2, 2):
            form = near_miss(times)
            size = math.hypot(1, 0.4 - form[0][1][1])
            self.assertAlmostEqual(times * CROSSING_TOLERANCE * size, min(p[1] for p in between(form, 0, 1, 400)), 12)
        self.assertGreater(crossings([between(LOOPING, 0, 1, 200), [(1, 0), (0, 0)]]), 0)
        for name, form in FORMS.items():
            lo, hi = domain(form)
            a, b = lo + 0.2 * (hi - lo), lo + 0.7 * (hi - lo)
            self.assertEqual(0, crossings([between(form, a, b, 200), [at(form, b), at(form, a)]]), name)

    def test_trims_that_cannot_be_read_one_way_are_refused(self):
        m = self.model('IFC4', 1000)
        cubic = FORMS['cubic, clamped']
        loop = FORMS['closed, unclamped knots']
        lo, hi = domain(loop)
        pa, pb = at(cubic, 0.3), at(cubic, 0.6)
        off = (pa[0], pa[1] + 0.02)  # 2 % of the size of the curve above it
        cases = {  # name -> (outline, what the detail says)
            'an open curve trimmed past its end': (chord(m, trimmed(m, spline(m, *cubic), ('t', 0.6), ('t', 0.3)), pb, pa), 'past its end'),
            'a parameter past its end': (chord(m, trimmed(m, spline(m, *cubic), ('t', 0.3), ('t', 1.5)), pa, at(cubic, 1)), 'outside'),
            'a parameter before its start': (chord(m, trimmed(m, spline(m, *loop), ('t', lo - 1), ('t', lo + 3)), at(loop, lo), at(loop, lo + 3)), 'outside'),
            'a point off it': (chord(m, trimmed(m, spline(m, *cubic), ('p', off), ('p', pb)), off, pb), 'off its'),
            'a point and a parameter that disagree': (chord(m, trimmed(m, spline(m, *cubic), [('p', pa), ('t', 0.5)], ('t', 0.6)), pa, pb), 'disagree'),
            'two parameters at one end': (chord(m, trimmed(m, spline(m, *cubic), [('t', 0.3), ('t', 0.31)], ('t', 0.6)), pa, pb), 'trimmed by 2'),
            'a point where a closed curve meets itself': (chord(m, trimmed(m, spline(m, *loop), ('p', at(loop, lo)), ('t', lo + 3)), at(loop, lo), at(loop, lo + 3)), 'more than once'),
            'a basis that says it intersects itself': (chord(m, trimmed(m, spline(m, *cubic, crossing=True), ('t', 0.3), ('t', 0.6)), pa, pb), 'intersects itself'),
            'a trimmed spline in an outline that says it intersects itself': (arched_flag(chord(m, trimmed(m, spline(m, *cubic), ('t', 0.3), ('t', 0.6)), pa, pb)), 'intersects itself'),
            'a knot vector that is not one': (chord(m, trimmed(m, spline(m, cubic[0], 3, [4, 1, 3], [0, 0.5, 1]), ('t', 0.3), ('t', 0.6)), pa, pb), 'knot'),
        }
        made = {name: self.beside(m, [across(m, m.polygon(outline), 2, 1)]) for name, (outline, _) in cases.items()}
        report, outcome = self.read(m)
        self.assertOutcomes(dict.fromkeys(made, OUTSIDE), {name: outcome(window) for name, window in made.items()})
        details = self.details(report)
        for name, (_, said) in cases.items():
            extent = details[made[name].GlobalId].partition('its extent is not known')
            self.assertTrue(extent[1] and said in extent[2], (name, details[made[name].GlobalId]))

    def test_bezier_curves_that_cannot_be_bounded_are_refused(self):
        m = self.model('IFC2X3', 1000)
        arch_points = [(0, 0.4), (0, 0.7), (0.5, 0.85), (1, 0.7), (1, 0.4)]
        form = bezier((arch_points, 2, None, None, None))
        cases = {
            'control points that are no whole number of pieces': (composite(m, m.polyline(BASE, closed=False), bezier_curve(m, arch_points, 3)), 'control points'),
            'a weight of 0': (composite(m, m.polyline(BASE, closed=False), bezier_curve(m, arch_points, 2, [1, 0, 1, 1, 1])), 'weight'),
            'trimmed by a parameter': (chord(m, trimmed(m, bezier_curve(m, arch_points, 2), ('t', 0.4), ('t', 1.4)), at(form, 0.4), at(form, 1.4)), 'parameter'),
            'a Bezier curve that says it intersects itself': (composite(m, m.polyline(BASE, closed=False), bezier_curve(m, arch_points, 2, crossing=True)), 'intersects itself'),
        }
        made = {name: self.beside(m, [across(m, m.polygon(outline), 2, 1)]) for name, (outline, _) in cases.items()}
        report, outcome = self.read(m)
        self.assertOutcomes(dict.fromkeys(made, OUTSIDE), {name: outcome(window) for name, window in made.items()})
        details = self.details(report)
        for name, (_, said) in cases.items():
            extent = details[made[name].GlobalId].partition('its extent is not known')
            self.assertTrue(extent[1] and said in extent[2], (name, details[made[name].GlobalId]))


def arched_flag(outline):
    outline.SelfIntersect = True
    return outline


if __name__ == '__main__':
    unittest.main()
