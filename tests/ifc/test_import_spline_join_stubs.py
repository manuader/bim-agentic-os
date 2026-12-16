"""P8-25: follow-ups of P8-24 on the angle of a join that a piece of no length, or a tiny stub, sits in.

The crossing allowance near a join whose ends are a gap apart is the gap plus 0.01 % of the size of the outline, over
the sine of the angle between the pieces there, never more than 0.25 % of that size (P8-22, P8-24). The angle is read
from the real neighbours of the join: straight segments are passed while they stay within the gap plus 0.01 % of the
size of it (where the pieces are anyway), so a piece of no length or a straight stub that short, left between the
pieces, does not set it, and a vertex on the join itself is never taken as a direction (atan2(0, 0)); the flattened
segment of a spline next to the join still sets it (P8-24). Pinned on the 10.39 m outline of P8-24 whose point-trimmed
spline makes a 10 mm loop 25.4 mm before its end, the line folding back at 2 degrees from 1e-3 m below or past that
end, which passes under the 0.25 % cap (26 mm):
- the same outline drawn from the line, the spline last, closed by a polyline of no length on the start of the line,
  1e-3 m off the end of the spline: the closing join reads the 2 degree fold, not the 1e-3 m step across the gap (square
  to the spline below its end, straight on from it past it, both read as a right angle, 2 mm, so the loop was refused),
  and it is bounded as without that piece;
- the outline of P8-24 closed by a polyline of no length 1e-3 m below its start (the start of the spline), or by a
  stub from there exactly onto its start: the line ends on the start, so the last vertex is on the first. Given to
  `_crossings` exactly so, the closing segment had no length and the read failed (division by zero, the direction out
  of the start atan2(0, 0)); read from IFC, the start of the trimmed spline is evaluated a hair off the trim point, so
  the closing segment was about 1e-13 m long and its direction arbitrary. Either way the vertex on the start goes and it
  is bounded as without that piece;
- a stub from 0.5 mm below the end of the spline down to the line, which starts 1e-3 m below it: the stub stays within
  the gap plus 0.01 % of the size (1.5 mm) of the join, so the join reads the 2 degree fold, not the stub square to the
  spline (1.5 mm, the loop was refused), and it is bounded. A stub down to 3.5 mm below the end leaves that reach and
  sets the angle: the loop is refused (`crosses itself`).
Without the loop each is bounded too.

Fixtures are authored with IfcOpenShell (IFC4, in m and mm) and checked against their curves evaluated here (de Boor),
not the geometry kernel, which makes no solid of an outline with a spline segment (P8-19). No file from a real authoring
tool is used. Each outline is placed at s 2, h 1.
"""
import math
import unittest
from unittest import mock

from test_import_arched_openings import across, composite
from test_import_clipped_openings import OUTSIDE
from test_import_spline_arches import spline
from test_import_spline_join_angles import BOTTOM, CROSSING_TOLERANCE, END_TOLERANCE, GAP, JOIN, OFFSETS, folded, size
from test_import_spline_joins import LOOPED, START, STRAIGHT, crossings
from test_import_spline_trims import SplineTrims, at, between, expanded, homogeneous, part, trimmed
from test_import_thirdparty import Annotated

FOLD = 2  # degrees: the line folds back along the spline, so the join gets the 0.25 % cap
FORMS = {'with the loop': LOOPED, 'without the loop': STRAIGHT}
BELOW_START = 'below the start'


def below_start(form):
    """1e-3 m below the start of the outline, the point where the spline is trimmed."""
    start = at(form, START)
    return start[0], start[1] - GAP


STUB = [(JOIN[0], -GAP / 2), (JOIN[0], -GAP)]  # 0.5 mm down, from 0.5 mm below the end of the spline to the line
LONG = 3.5e-3  # a stub down to here leaves the reach of the join


def stubbed(form, end=GAP):
    """The line folding back from `end` below the end of the spline, where the stub ends, round to its start."""
    return [(JOIN[0], -end)] + folded(FOLD, OFFSETS['below'])[1:]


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
    def with_stub(cls, form, end=GAP):
        return lambda m: composite(m, cls.piece(m, form), m.polyline([STUB[0], (JOIN[0], -end)], closed=False), m.polyline(stubbed(form, end), closed=False))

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
        cases['a stub 3 mm long from below the end of the spline without the loop to the line'] = (self.with_stub(STRAIGHT, LONG), STRAIGHT, [(START, 3)], part(STRAIGHT, START, 3), [STUB[0]] + stubbed(STRAIGHT, LONG))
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

    def test_a_closing_piece_exactly_onto_the_start_leaves_no_segment_of_no_length(self):
        """Read from IFC, the start of the trimmed spline is evaluated, a hair (about 1e-13 m) off the trim point where
        the line ends; given to `_crossings` directly, as the importer's own chain, the line ends exactly on it."""
        directions, real = [], math.atan2

        def watched(y, x):
            if y == 0 and x == 0:
                directions.append((y, x))
            return real(y, x)

        failures = []
        for said, form in FORMS.items():
            piece = self.ifc._spline_part((form[1], expanded(form), homogeneous(form)), START, 3)
            start = self.ifc._flat(piece[2])[0]
            quiet = (start[0], start[1] - GAP, 0.0)
            for where, offset in OFFSETS.items():
                line = [(x, y, 0.0) for x, y in folded(FOLD, offset)[:-1]] + [(*start, 0.0)]
                for last, closing in (('a polyline of no length below the start', [quiet, quiet]), ('a stub from below the start onto it', [quiet, (*start, 0.0)])):
                    chain = [('spline', piece), ('line', line), ('line', closing)]
                    try:
                        with mock.patch.object(math, 'atan2', watched):
                            self.ifc._crossings(chain, lambda count=1: None)
                    except Exception as error:  # noqa: BLE001 - every case is reported
                        failures.append((said, where, last, type(error).__name__, str(error)))
        self.assertEqual([], failures)
        self.assertEqual([], directions, 'a direction out of a vertex was taken towards a vertex on it (atan2(0, 0))')

    def test_a_stub_past_the_reach_of_its_join_sets_its_angle(self):
        for scale in (1, 1000):
            m = self.model('IFC4', scale)
            window = self.beside(m, [across(m, m.polygon(self.with_stub(LOOPED, LONG)(m)), 2, 1)])
            report, outcome = self.read(m)
            self.assertEqual(OUTSIDE, outcome(window), scale)
            detail = self.details(report)[window.GlobalId]
            extent = detail.partition('its extent is not known')
            self.assertTrue(extent[1] and 'crosses itself' in extent[2], (scale, detail))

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
        # The stub is square to the spline, which ends along -s, 0.5 mm off its end; it ends where the line starts,
        # 1e-3 m below the end, within the gap plus the flattening (1.5 mm) of the join, and the line folds back at 2
        # degrees from the end of the spline. Read from the stub the join would be square: 1.5 mm, short of the loop.
        # The long stub ends 3.5 mm below the end, past that reach.
        self.assertEqual([0, 0, 0], [p[1] for p in LOOPED[0][-3:]])
        self.assertEqual(STUB[0][0], STUB[1][0])
        self.assertAlmostEqual(GAP / 2, math.dist(*STUB), 12)
        for end in (GAP, LONG):
            others = stubbed(LOOPED, end)
            whole = size(controls + [STUB[0]] + others)
            reach = math.dist(STUB[0], JOIN) + CROSSING_TOLERANCE * whole
            self.assertTrue(0.0015 < reach < 0.0016 and reach + 0.02 < away, (reach, away))
            self.assertEqual(end == GAP, math.dist(others[0], JOIN) <= reach, (end, reach))
            self.assertAlmostEqual(FOLD, math.degrees(math.atan2(-others[1][1], JOIN[0] - others[1][0])), 9)
            self.assertEqual((0, BOTTOM), others[2])
            self.assertTrue(away < END_TOLERANCE * whole, (away, whole))
            self.assertEqual(1, len(crossings([loop, [STUB[0]] + others])))
            self.assertEqual([], crossings([between(STRAIGHT, START, 3, 999), [STUB[0]] + stubbed(STRAIGHT, end)]))


del SplineTrims  # only its helpers are used here: its tests run in their own module


if __name__ == '__main__':
    unittest.main()