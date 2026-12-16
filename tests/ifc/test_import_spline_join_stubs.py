"""P8-25: follow-ups of P8-24 on the angle of a join that a piece of no length, or a tiny stub, sits in.

The crossing allowance near a join whose ends are a gap apart is the gap plus 0.01 % of the size of the outline, over the
sine of the angle between the pieces there, never more than 0.25 % of that size (P8-22, P8-24). The angle is read from
the real neighbours of the join: the first vertex each way farther from it than its gap, so a piece of no length or a
stub no longer than the gap, left between the pieces, does not set it, and a vertex on the join itself is never taken
as a direction (atan2(0, 0)). Pinned on the 10.39 m outline of P8-24 whose point-trimmed spline makes a 10 mm loop
25.4 mm before its end, the line folding back at 2 degrees from 1e-3 m below or past that end, which passes under the
0.25 % cap (26 mm):
- the same outline drawn from the line, the spline last, closed by a polyline of no length on the start of the line,
  1e-3 m off the end of the spline: the closing join reads the 2 degree fold, not the 1e-3 m step across the gap (square
  to the spline below it, along it past it, which gave 2 mm and the cap), so it is bounded as without that piece (the
  loop was refused below the end);
- the outline of P8-24 closed by a polyline of no length 1e-3 m below its start (the start of the spline), or by a
  stub from there exactly onto its start: the closing segment would have no length, a vertex on the start, and the
  read failed (division by zero, the direction out of the start atan2(0, 0)); it is bounded as without it;
- a stub 0.5 mm long from 1e-3 m below the end of the spline down towards the line, which starts on its end: the join
  reads the 2 degree fold, not the stub square to the spline (2 mm, the loop was refused), so it is bounded.
Without the loop each is bounded too.

Fixtures are authored with IfcOpenShell (IFC4, in m and mm) and checked against their curves evaluated here (de Boor),
not the geometry kernel, which makes no solid of an outline with a spline segment (P8-19). No file from a real authoring
tool is used. Each outline is placed at s 2, h 1.
"""
import math
import unittest
from unittest import mock

from test_import_arched_openings import composite
from test_import_spline_arches import spline
from test_import_spline_join_angles import BOTTOM, CROSSING_TOLERANCE, END_TOLERANCE, GAP, JOIN, OFFSETS, folded, size
from test_import_spline_joins import LOOPED, START, STRAIGHT, crossings
from test_import_spline_trims import SplineTrims, at, between, part, trimmed
from test_import_thirdparty import Annotated

FOLD = 2  # degrees: the line folds back along the spline, so the join gets the 0.25 % cap
FORMS = {'with the loop': LOOPED, 'without the loop': STRAIGHT}
BELOW_START = 'below the start'


def below_start(form):
    """1e-3 m below the start of the outline, the point where the spline is trimmed."""
    start = at(form, START)
    return start[0], start[1] - GAP


STUB = [(JOIN[0], -GAP), (JOIN[0], -GAP / 2)]  # 0.5 mm down, from 1e-3 m below the end of the spline


def stubbed(form):
    """The line folding back from the end of the stub, which is not on the spline, round to its start."""
    return [STUB[1]] + folded(FOLD, OFFSETS['below'])[1:]


class SplineJoinStubs(Annotated):
    maxDiff = None
    setUpClass = SplineTrims.__dict__['setUpClass']
    setUp, model, read, bare, beside, details, window = SplineTrims.setUp, SplineTrims.model, SplineTrims.read, SplineTrims.bare, SplineTrims.beside, SplineTrims.details, SplineTrims.window
    assertOutcomes, assertBounded = SplineTrims.assertOutcomes, SplineTrims.assertBounded

    @staticmethod
    def piece(m, form):
        return trimmed(m, spline(m, *form), ('p', at(form, START)), ('p', at(form, 3)))

    @classmethod
    def line_first(cls, form, offset):
        """The line, then the spline, then a polyline of no length on the start of the line."""
        line = folded(FOLD, offset)
        return lambda m: composite(m, m.polyline(line, closed=False), cls.piece(m, form), m.polyline([line[0], line[0]], closed=False))

    @classmethod
    def closed_by(cls, form, offset, last):
        """The spline, then the line back to its start, then the polyline `last`."""
        return lambda m: composite(m, cls.piece(m, form), m.polyline(folded(FOLD, offset), closed=False), m.polyline(last, closed=False))

    @classmethod
    def with_stub(cls, form):
        return lambda m: composite(m, cls.piece(m, form), m.polyline(STUB, closed=False), m.polyline(stubbed(form), closed=False))

    def cases(self):
        cases = {}
        for said, form in FORMS.items():
            drawn, wanted = [(START, 3)], part(form, START, 3)
            for where, offset in OFFSETS.items():
                line = folded(FOLD, offset)
                cases[f'the line first, {where} the end of the spline {said}, closed by a polyline of no length on its start'] = (self.line_first(form, offset), form, drawn, wanted, line)
                quiet = below_start(form)
                cases[f'the line {where} the end of the spline {said}, closed by a polyline of no length {BELOW_START}'] = (self.closed_by(form, offset, [quiet, quiet]), form, drawn, wanted, line + [quiet])
                cases[f'the line {where} the end of the spline {said}, closed by a stub from {BELOW_START} onto it'] = (self.closed_by(form, offset, [quiet, at(form, START)]), form, drawn, wanted, line + [quiet])
            cases[f'a stub 0.5 mm long from below the end of the spline {said} to the line'] = (self.with_stub(form), form, drawn, wanted, STUB + stubbed(form))
        return cases

    def test_pieces_of_no_length_and_stubs_do_not_set_the_angle_of_their_join(self):
        directions, real = [], math.atan2

        def watched(y, x):
            if y == 0 and x == 0:
                directions.append((y, x))
            return real(y, x)

        for scale in (1, 1000):
            with mock.patch.object(math, 'atan2', watched):
                self.assertBounded('IFC4', scale, self.cases())
        self.assertEqual([], directions, 'a direction out of a vertex was taken towards a vertex on it (atan2(0, 0))')

    def test_the_fixtures_are_what_they_say(self):
        loop = between(LOOPED, START, 3, 999)
        controls = part(LOOPED, START, 3)
        # The loop crosses itself 25.4 mm before the end of the spline: past the 2 mm of a square join with a 1e-3 m gap,
        # within the 26 mm cap that a fold of 2 degrees gets.
        found = crossings([loop])
        self.assertEqual(1, len(found), found)
        away = math.dist(found[0], JOIN)
        for offset in OFFSETS.values():
            line = folded(FOLD, offset)
            whole = size(controls + line)
            square = GAP + CROSSING_TOLERANCE * whole
            self.assertTrue(square + 0.02 < away < END_TOLERANCE * whole, (square, away, whole))
            self.assertGreater(CROSSING_TOLERANCE * whole / math.sin(math.radians(FOLD)), END_TOLERANCE * whole)
            # Drawn from the line, its start is 1e-3 m off the end of the spline: square to it below, along it past it.
            self.assertAlmostEqual(GAP, math.dist(line[0], JOIN), 12)
            self.assertAlmostEqual(FOLD, math.degrees(math.atan2(-line[1][1], JOIN[0] - line[1][0])), 9)
            self.assertEqual([], crossings([between(STRAIGHT, START, 3, 999), line]))
            # It ends on the start of the outline; 1e-3 m below that is inside the outline, far from the loop.
            self.assertEqual(at(LOOPED, START), line[-1])
            self.assertGreater(math.dist(below_start(LOOPED), JOIN), 9)
        # The stub is square to the spline, 0.5 mm long, starting 1e-3 m off its end, within that gap of it; the line goes
        # on from its end, folding back at 2 degrees from the end of the spline.
        self.assertEqual([0, 0, 0], [p[1] for p in LOOPED[0][-3:]])
        self.assertEqual(STUB[0][0], STUB[1][0])
        self.assertAlmostEqual(GAP / 2, math.dist(*STUB), 12)
        self.assertTrue(all(math.dist(p, JOIN) <= GAP for p in STUB))
        others = stubbed(LOOPED)
        self.assertAlmostEqual(FOLD, math.degrees(math.atan2(-others[1][1], JOIN[0] - others[1][0])), 9)
        self.assertEqual((0, BOTTOM), others[2])
        self.assertEqual(1, len(crossings([loop, STUB, others])))
        self.assertEqual([], crossings([between(STRAIGHT, START, 3, 999), STUB, stubbed(STRAIGHT)]))


del SplineTrims  # only its helpers are used here: its tests run in their own module


if __name__ == '__main__':
    unittest.main()