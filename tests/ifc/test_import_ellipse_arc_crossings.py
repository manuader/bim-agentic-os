"""P8-82: crossings of an arc of a trimmed ellipse, and of a whole circle or ellipse, in the outline of an opening are
checked and refused.

- Before P8-82 `_crossings` read arcs of trimmed circles (P8-80) and IfcArcIndex arcs (P8-81) but never an arc of a
  trimmed IfcEllipse, so an IfcArbitraryClosedProfileDef whose IfcCompositeCurve held a half ellipse over h 0 (semi-axes
  0.5 and 0.6) bulging through one of its own straight segments was bounded ((2, 3.2), (1, 1.6) at s 2, h 1) though it
  crosses itself (P8-80 pinned it so in tests/ifc/test_import_arc_crossings.py). Now such an arc, in the plane of the
  profile, trimmed by points, by parameters (eccentric angles in the plane angle unit) or both, either sense, on a
  turned ellipse too, is flattened into chords in its eccentric angle, as an arc of a circle is, and read by the same
  rules: refused `whose arc of an ellipse crosses a straight segment`, near where (the chord crossing, within 1e-3 of
  the exact (576/601, 144/601)), with the SelfIntersect TRUE ending when the curve says it intersects itself.
- A whole IfcCircle or IfcEllipse as a segment of a composite curve (or a trimmed one whose trims meet) was not read
  either: it is now read as an arc over its whole turn, so a straight segment running out through it is refused; a
  whole circle or ellipse alone as the outline keeps its box.
- Outlines whose arc of an ellipse crosses nothing (a D, a segmental arch, a top rounded between its sides, a D on a
  turned ellipse) are bounded by the same boxes as before.
- An arc of an ellipse crossing an arc of a circle, another arc of an ellipse or a spline is refused with its own
  wording (read through `_crossings` directly); its chords are charged as parts: a D of a half ellipse of semi-axes 0.5
  and 0.6 over a chord of 1 spends 276 parts in `_crossings` (the D of a half circle 257), in any unit.

Fixtures are authored with IfcOpenShell (IFC4 in m with degrees and in mm with radians, IFC2X3 in mm with degrees); the
geometry kernel is not used. Each outline is placed at s 2, h 1 beside a wall, as in the straight crossings tests.
"""
import math
import unittest

from test_import_arched_openings import circle, composite, line
import test_import_arc_crossings as circles
from test_import_arc_crossings import units, half
from test_import_trimmed_ellipses import arc, ellipse

CENTRE, SEMI = (0.5, 0.0), (0.5, 0.6)  # a half ellipse over h 0 from (1, 0) anticlockwise to (0, 0), its crown at (0.5, 0.6)
# From the end of the arc up to (1.2, 0.3) and back down onto its start: the first line goes in under the arc and out
# through it at (576/601, 144/601); the second only meets the arc at its start.
BACK = [(0, 0), (1.2, 0.3), (1, 0)]
THROUGH = (576 / 601, 144 / 601)
ELLIPSE_STRAIGHT = 'it has an outline whose arc of an ellipse crosses a straight segment near'
CIRCLE_STRAIGHT = 'it has an outline whose arc of a circle crosses a straight segment near'
NOT_SAID = ', though it does not say it intersects itself'
SAID = '; it says it intersects itself (SelfIntersect TRUE), which the outline of a profile may not'
# Segmental: an ellipse of semi-axes 1 and sqrt(1/3) round (0.5, -0.5) passes (1, 0) and (0, 0); its crown is at h 0.077.
LOW = math.sqrt(1 / 3)
ELLIPSE_D_SPENT = 276  # parts spent in `_crossings` by the D of a half ellipse of semi-axes 0.5 and 0.6 over a chord of 1
# A whole circle (or ellipse) round (0.5, 0.5) and a straight segment from that centre out to (1.5, 1.5): it crosses
# the circle of radius 0.5 at 0.5 + sqrt(1/8) and the ellipse of semi-axes 0.5 and 0.3 at 0.5 + 3 / sqrt(136).
OUT = [(0.5, 0.5), (1.5, 1.5)]
AT_CIRCLE = (0.5 + math.sqrt(1 / 8),) * 2
AT_ELLIPSE = (0.5 + 3 / math.sqrt(136),) * 2


def crossing(unit):
    """name -> builder of the half ellipse over h 0 then BACK, in each way the arc can be given."""
    c, (a, b), top = CENTRE, SEMI, half(unit)

    def then_back(curve):
        return lambda m: composite(m, curve(m), m.polyline(BACK, closed=False))

    return {
        'trimmed by points': then_back(lambda m: arc(m, c, a, b, (1, 0), (0, 0))),
        'trimmed by parameters': then_back(lambda m: arc(m, c, a, b, 0, top, master='PARAMETER')),
        'trimmed against its sense by parameters': then_back(lambda m: arc(m, c, a, b, top, 0, sense=False, master='PARAMETER')),
        'trimmed against its sense by points': then_back(lambda m: arc(m, c, a, b, (0, 0), (1, 0), sense=False)),
        'trimmed by point and parameter': then_back(lambda m: arc(m, c, a, b, [(1, 0), 0], [top, (0, 0)])),
        'on a turned ellipse': then_back(lambda m: arc(m, c, b, a, (1, 0), (0, 0), ref=(0, 1))),
        'after trimmed lines': lambda m: composite(m, line(m, BACK[0], BACK[1]), line(m, BACK[1], BACK[2]), arc(m, c, a, b, (1, 0), (0, 0))),
    }


def clear(unit):
    """name -> (builder, box ((s lo, s hi), (h lo, h hi)) at s 2, h 1) of outlines whose arc of an ellipse crosses nothing."""
    c, (a, b), top = CENTRE, SEMI, half(unit)
    return {
        'a D by points': (lambda m: composite(m, arc(m, c, a, b, (1, 0), (0, 0)), m.polyline([(0, 0), (1, 0)], closed=False)), ((2, 3), (1, 1.6))),
        'a D by parameters': (lambda m: composite(m, arc(m, c, a, b, 0, top, master='PARAMETER'), m.polyline([(0, 0), (1, 0)], closed=False)), ((2, 3), (1, 1.6))),
        'a D on a turned ellipse': (lambda m: composite(m, arc(m, c, b, a, (1, 0), (0, 0), ref=(0, 1)), m.polyline([(0, 0), (1, 0)], closed=False)), ((2, 3), (1, 1.6))),
        'a segmental arch': (lambda m: composite(m, arc(m, (0.5, -0.5), 1, LOW, (1, 0), (0, 0)), m.polyline([(0, 0), (0, -1), (1, -1), (1, 0)], closed=False)),
                             ((2, 3), (0, 0.5 + LOW))),
        'an elliptic top rounded between its sides': (lambda m: composite(m, m.polyline([(0, 0), (1, 0), (1, 0.5)], closed=False), arc(m, (0.5, 0.5), 0.5, 0.3, (1, 0.5), (0, 0.5)),
                                                                          m.polyline([(0, 0.5), (0, 0)], closed=False)), ((2, 3), (1, 1.8))),
        'a whole circle alone': (lambda m: circle(m, (0.5, 0.5), 0.5), ((2, 3), (1, 2))),
        'a whole ellipse alone': (lambda m: ellipse(m, (0.5, 0.5), 0.5, 0.3), ((2, 3), (1.2, 1.8))),
    }


WHOLE = {  # name -> (builder, wanted start of the detail, where it crosses)
    'a whole circle and a line out of it': (lambda m: composite(m, circle(m, (0.5, 0.5), 0.5), m.polyline(OUT, closed=False)), CIRCLE_STRAIGHT, AT_CIRCLE),
    'a whole ellipse and a line out of it': (lambda m: composite(m, ellipse(m, (0.5, 0.5), 0.5, 0.3), m.polyline(OUT, closed=False)), ELLIPSE_STRAIGHT, AT_ELLIPSE),
    'a circle whose trims meet and a line out of it': (lambda m: composite(m, m.f.create_entity(
        'IfcTrimmedCurve', BasisCurve=circle(m, (0.5, 0.5), 0.5), Trim1=[m.pt(1, 0.5)], Trim2=[m.pt(1, 0.5)], SenseAgreement=True, MasterRepresentation='CARTESIAN'),
        m.polyline(OUT, closed=False)), CIRCLE_STRAIGHT, AT_CIRCLE),
}


class EllipseArcCrossings(circles.ArcCrossings):
    """Reuses the fixture plumbing of the P8-80 tests; their own tests are not run again here."""

    def wrongly_refused(self, got, cases, ending):
        """name -> what is wrong, for each of `cases` (name -> (wanted start, place)) not refused so near its place."""
        wrong = {}
        for name, (start, place) in cases.items():
            detail = got[name]
            at = self.where(detail) if type(detail) is str else None
            if (type(detail) is not str or not detail.startswith(start) or not detail.endswith(ending)
                    or at is None or math.dist(at, place) > 1e-3):
                wrong[name] = f'wanted {start!r} near {place}, got {"bounded by " if type(detail) is tuple else ""}{detail}'
        return wrong

    def test_an_ellipse_arc_through_a_straight_segment_is_refused_near_where(self):
        for schema, scale in self.schemas():
            cases = crossing(units(schema, scale))
            got = self.read_with_unit(schema, scale, cases)
            self.assertEqual({}, self.wrongly_refused(got, {name: (ELLIPSE_STRAIGHT, THROUGH) for name in cases}, NOT_SAID), (schema, scale))

    def test_an_ellipse_arc_through_a_straight_segment_that_says_it_intersects_itself(self):
        for schema, scale in self.schemas():
            cases = crossing(units(schema, scale))

            def says(m, make):
                made = make(m)
                made.SelfIntersect = True
                return made

            got = self.read_with_unit(schema, scale, {name: (lambda m, make=make: says(m, make)) for name, make in cases.items()})
            self.assertEqual({}, self.wrongly_refused(got, {name: (ELLIPSE_STRAIGHT, THROUGH) for name in cases}, SAID), (schema, scale))

    def test_ellipse_arcs_and_whole_curves_that_cross_nothing_keep_their_box(self):
        for schema, scale in self.schemas():
            cases = clear(units(schema, scale))
            got = self.read_with_unit(schema, scale, {name: make for name, (make, _) in cases.items()})
            self.assertEqual({}, self.boxes_wrong({name: box for name, (_, box) in cases.items()}, got), (schema, scale))

    def test_a_straight_segment_out_through_a_whole_circle_or_ellipse_is_refused(self):
        for schema, scale in self.schemas():
            got = self.extents(schema, scale, {name: make for name, (make, _, _) in WHOLE.items()})
            self.assertEqual({}, self.wrongly_refused(got, {name: (start, place) for name, (_, start, place) in WHOLE.items()}, NOT_SAID), (schema, scale))

    def test_ellipse_arcs_crossing_an_arc_or_a_spline_are_refused(self):
        x, y = (1.0, 0.0), (0.0, 1.0)
        top = ('ellipse', (CENTRE, SEMI, x, y, 0.0, math.pi))
        under_circle = ('arc', ((0.5, 0.5), 0.5, x, y, math.pi, math.pi))
        under_ellipse = ('ellipse', ((0.5, 0.5), (0.5, 0.4), x, y, math.pi, math.pi))
        spline = ('spline', self.ifc._spline_part((2, [0.0, 0.0, 0.0, 1.0, 1.0, 1.0], [(0.0, 0.0, 1.0), (0.5, 1.0, 1.0), (1.0, 0.0, 1.0)]), 0.0, 1.0))
        wrong = {}
        for name, chain, said in (('an ellipse, then a circle', [top, under_circle], 'it has an outline whose arc of an ellipse crosses an arc of a circle near'),
                                  ('a circle, then an ellipse', [under_circle, top], 'it has an outline whose arc of an ellipse crosses an arc of a circle near'),
                                  ('two ellipses', [top, under_ellipse], 'it has an outline whose arc of an ellipse crosses another arc of an ellipse near'),
                                  ('a spline and an ellipse', [spline, under_ellipse], 'it has an outline whose spline crosses an arc of an ellipse near')):
            detail, _ = self.crossings_of(chain)
            if not (detail and detail.startswith(said) and detail.endswith(NOT_SAID) and self.where(detail)):
                wrong[name] = detail
        self.assertEqual({}, wrong)

    def test_the_chords_of_an_ellipse_arc_are_charged(self):
        for size in (1.0, 1000.0):
            d = [('ellipse', ((0.5 * size, 0.0), (0.5 * size, 0.6 * size), (1.0, 0.0), (0.0, 1.0), 0.0, math.pi)), ('line', [(0.0, 0.0, 0.0), (size, 0.0, 0.0)])]
            self.assertEqual((None, ELLIPSE_D_SPENT), self.crossings_of(d), size)


for _inherited in [name for name in vars(circles.ArcCrossings) if name.startswith('test_')]:
    setattr(EllipseArcCrossings, _inherited, None)  # run once, in tests/ifc/test_import_arc_crossings.py


if __name__ == '__main__':
    unittest.main()
