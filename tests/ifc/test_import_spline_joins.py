"""P8-22: follow-ups of P8-21 on spline outlines whose pieces do not quite meet.

A crossing near a join where two pieces of an outline do not quite meet passes only as near as moving an end by that gap
could make one (the gap, and the flattening tolerance, over the sine of the angle of the pieces there), not within a flat
0.25 % of the size of the outline: a 10 m outline whose point-trimmed spline makes a 10 mm loop 25 mm before it meets
the next line, 1e-8 to 1e-3 m off its end, is refused; without the loop it is bounded. A spline is closed only when its
ends are within 0.1 % of the size of its control points (P8-21 had loosened it to 0.25 %): one whose ends are 0.2 %
apart, trimmed past its end, is refused, as its reading between its trims would cross the outline; one whose ends are
0.05 % apart is read as closed, as before.

Fixtures are authored with IfcOpenShell (IFC4, in m and mm) and checked against their curves evaluated here (de Boor),
not the geometry kernel, which makes no solid of an outline with a spline segment (P8-19). No file from a real authoring
tool is used. Each outline is placed at s 2, h 1.
"""
import math
import unittest

from test_import_arched_openings import across, composite
from test_import_clipped_openings import OUTSIDE
from test_import_spline_arches import spline
from test_import_spline_trims import SplineTrims, at, between, domain, part, trimmed
from test_import_thirdparty import Annotated

LOOP = [(0, 0), (1.5, 1), (-0.5, 1), (1, 0)]  # a cubic that crosses itself (P8-21 LOOPING), scaled to 10 mm below


def joined(looped):
    """A 10 m cubic spline of three pieces along h 0: an arch from (0, 0) that comes down to (9.97, 0), a 10 mm piece that
    loops (or runs straight) to (9.98, 0), and a straight run to (10, 0), where the next line starts."""
    loop = [(9.97 + 0.01 * x, 0.01 * y) for x, y in LOOP] if looped else [(9.97 + 0.01 * i / 3, 0) for i in range(4)]
    points = [(0, 0), (0, 1), (9.9, 0)] + loop + [(9.985, 0), (9.995, 0), (10, 0)]
    return points, 3, [4, 3, 3, 4], [0, 1, 2, 3], None


LOOPED, STRAIGHT = joined(True), joined(False)
START = 0.1  # Trim1, as the point of the curve there; Trim2 is the point (10, 0), its end
GAPS = (1e-8, 1e-6, 1e-4, 1e-3)
OFFSETS = {'below': (0, -1), 'past': (1, 0)}  # where the line starts, from the end of the spline


def nearly_closed(share):
    """A quadratic loop around the unit square from (0.5, 0) back to h 0, its end `share` of the diagonal of its control
    points short of its start."""
    gap = share * math.sqrt(2)
    return [(0.5, 0), (1, 0), (1, 1), (0, 1), (0, 0), (0.5 - gap, 0)], 2, [3, 1, 1, 1, 3], [0, 1, 2, 3, 4], None


TRIMS = (3.9, 0.1)  # Trim1 past Trim2: the curve from 3.9 through its end to 0.1, or between them, 0.1 to 3.9
SPIKE = (0.5, 1.1)  # the outline goes from the curve at 0.1 up across the loop to here and back to the curve at 3.9


def crossings(polylines):
    """Points where segments of the polylines, not next to each other, cross (strictly)."""
    segments = [(p, q) for line in polylines for p, q in zip(line, line[1:])]
    found = []
    for i, (a, b) in enumerate(segments):
        for c, d in segments[i + 2:]:
            sides = [((b[0] - a[0]) * (y[1] - a[1]) - (b[1] - a[1]) * (y[0] - a[0])) for y in (c, d)]
            other = [((d[0] - c[0]) * (y[1] - c[1]) - (d[1] - c[1]) * (y[0] - c[0])) for y in (a, b)]
            if sides[0] * sides[1] < 0 and other[0] * other[1] < 0:
                s = sides[0] / (sides[0] - sides[1])
                found.append((c[0] + s * (d[0] - c[0]), c[1] + s * (d[1] - c[1])))
    return found


def closing(gap, offset):
    """The line from just off the end of the spline round under it back to its start."""
    return [(10 + gap * offset[0], gap * offset[1]), (10, -1), (0, -1), at(LOOPED, START)]


class SplineJoins(Annotated):
    maxDiff = None
    setUpClass = SplineTrims.__dict__['setUpClass']
    setUp, model, read, bare, beside, details, window = SplineTrims.setUp, SplineTrims.model, SplineTrims.read, SplineTrims.bare, SplineTrims.beside, SplineTrims.details, SplineTrims.window
    assertOutcomes, assertBounded = SplineTrims.assertOutcomes, SplineTrims.assertBounded

    def outline(self, form, gap, offset):
        return lambda m: composite(m, trimmed(m, spline(m, *form), ('p', at(form, START)), ('p', at(form, 3))), m.polyline(closing(gap, offset), closed=False))

    def refused(self, m, cases):
        made = {name: self.beside(m, [across(m, m.polygon(outline(m)), 2, 1)]) for name, outline in cases.items()}
        report, outcome = self.read(m)
        self.assertOutcomes(dict.fromkeys(made, OUTSIDE), {name: outcome(window) for name, window in made.items()})
        return {name: self.details(report)[window.GlobalId] for name, window in made.items()}

    def test_a_loop_near_a_join_that_does_not_quite_meet_is_refused(self):
        for scale in (1, 1000):
            m = self.model('IFC4', scale)
            cases = {f'a line starting {gap} m {said} the end of a spline with a loop': self.outline(LOOPED, gap, offset) for gap in GAPS for said, offset in OFFSETS.items()}
            for name, detail in self.refused(m, cases).items():
                extent = detail.partition('its extent is not known')
                self.assertTrue(extent[1] and 'crosses itself' in extent[2], (scale, name, detail))

    def test_the_same_join_without_the_loop_is_bounded(self):
        cases = {f'a line starting {gap} m {said} the end of a spline': (self.outline(STRAIGHT, gap, offset), STRAIGHT, [(START, 3)], part(STRAIGHT, START, 3), closing(gap, offset))
                 for gap in GAPS for said, offset in OFFSETS.items()}
        for scale in (1, 1000):
            self.assertBounded('IFC4', scale, cases)

    def test_an_open_spline_whose_ends_are_apart_trimmed_past_its_end_is_refused(self):
        form = nearly_closed(0.002)
        outline = lambda m: composite(m, trimmed(m, spline(m, *form), ('t', TRIMS[0]), ('t', TRIMS[1])), m.polyline([at(form, TRIMS[1]), SPIKE, at(form, TRIMS[0])], closed=False))
        for scale in (1, 1000):
            m = self.model('IFC4', scale)
            detail = self.refused(m, {'ends 0.2 % apart': outline})['ends 0.2 % apart']
            extent = detail.partition('its extent is not known')
            self.assertTrue(extent[1] and 'past its end' in extent[2], (scale, detail))

    def test_a_spline_whose_ends_are_within_0_1_percent_is_closed(self):
        form = nearly_closed(0.0005)
        lo, hi = domain(form)
        others = [at(form, TRIMS[1]), SPIKE, at(form, TRIMS[0])]
        outline = lambda m: composite(m, trimmed(m, spline(m, *form), ('t', TRIMS[0]), ('t', TRIMS[1])), m.polyline(others, closed=False))
        cases = {'ends 0.05 % apart, trimmed past its end': (outline, form, [(TRIMS[0], hi), (lo, TRIMS[1])], form[0], others)}
        for scale in (1, 1000):
            self.assertBounded('IFC4', scale, cases)

    def test_the_fixtures_cross_where_planted(self):
        # The loop crosses itself 20 to 30 mm from the join, and nothing else crosses; without it nothing does.
        for gap in GAPS:
            for offset in OFFSETS.values():
                found = crossings([between(LOOPED, START, 3, 999), closing(gap, offset)])
                self.assertEqual(1, len(found), (gap, offset, found))
                self.assertTrue(0.02 < math.dist(found[0], (10, 0)) < 0.03, found)
                self.assertEqual([], crossings([between(STRAIGHT, START, 3, 999), closing(gap, offset)]), (gap, offset))
        # The size of the outline is that of its points and control points, 10.2 m, so the former flat allowance, 0.25 %
        # of it, held the loop.
        size = math.dist((0, -1), (10, 1))
        self.assertGreater(0.0025 * size, math.dist(crossings([between(LOOPED, START, 3, 999), closing(1e-3, (0, -1))])[0], (10, 0)))
        # Ends 0.2 % and 0.05 % of the diagonal of the control points apart; read between its trims the loop crosses the
        # spike twice, read through its end it does not.
        for share in (0.002, 0.0005):
            form = nearly_closed(share)
            lo, hi = domain(form)
            self.assertAlmostEqual(share * math.sqrt(2), math.dist(at(form, lo), at(form, hi)), 12)
            spike = [at(form, TRIMS[1]), SPIKE, at(form, TRIMS[0])]
            self.assertEqual(2, len(crossings([between(form, TRIMS[1], TRIMS[0], 1999), spike])), share)
            self.assertEqual([], crossings([between(form, TRIMS[0], hi, 200) + between(form, lo, TRIMS[1], 200), spike]), share)


del SplineTrims  # only its helpers are used here: its tests run in their own module


if __name__ == '__main__':
    unittest.main()
