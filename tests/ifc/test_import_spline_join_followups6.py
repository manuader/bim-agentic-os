"""P8-28: follow-ups of P8-27 on the refusal check of the spline join tests and on a run that starts inside a segment.

- `refused()` (`spline_join_checks`) says what the window beside the outline came out as and the full detail read when
  a cause is missing (it gave the detail without the outcome, or the outcomes without the detail).
- A run of vertices along the straight part of a spline that also bends: flattened, that part is one segment from
  (0, 0) to (7.5, 0), and the run starts inside it, at s 6, not at a flattened vertex. It is charged to the work budget
  like the run of P8-27 (there the whole spline is one segment): refused (`too many parts`) through 400 vertices,
  bounded through 100. This already held (P8-27): these two tests pin it and were never red.

Fixtures are authored with IfcOpenShell (IFC4, in m and mm) and checked against their curves evaluated here (de Boor),
not the geometry kernel, which makes no solid of an outline with a spline segment (P8-19). No file from a real authoring
tool is used. Each outline is placed at s 2, h 1.
"""
import unittest
from unittest import mock

from spline_join_checks import refused
from test_import_arched_openings import composite
from test_import_clipped_openings import OUTSIDE
from test_import_spline_arches import spline
from test_import_spline_joins import crossings
from test_import_spline_trims import SplineTrims, between, expanded, homogeneous
from test_import_thirdparty import Annotated

BENT = ([(0, 0), (5, 0), (10, 0), (12, 1)], 2, [3, 1, 3], [0, 1, 2], None)  # straight to (7.5, 0) at t 1, then bends up
STRAIGHT_END = 7.5
FROM, TO = 6, 2  # the outline comes back along the straight part from (FROM, 0) to (TO, 0)
LONG, SHORT = 400, 100


def along(count):
    """The outline after the spline: down, back up onto it at s FROM, along it through `count` vertices to s TO, down
    and back to its start."""
    run = [(FROM - (FROM - TO) * i / (count - 1), 0.0) for i in range(count)]
    return [(12, 1), (12, -1), (FROM, -1)] + run + [(TO, -1), (0, -1), (0, 0)]


class SplineJoinFollowUps6(Annotated):
    maxDiff = None
    setUpClass = SplineTrims.__dict__['setUpClass']
    setUp, model, read, bare, beside, details, window = SplineTrims.setUp, SplineTrims.model, SplineTrims.read, SplineTrims.bare, SplineTrims.beside, SplineTrims.details, SplineTrims.window
    assertOutcomes, assertBounded = SplineTrims.assertOutcomes, SplineTrims.assertBounded
    refused = refused

    @staticmethod
    def along_outline(count):
        return lambda m: composite(m, spline(m, *BENT), m.polyline(along(count), closed=False))

    def test_a_missing_cause_is_told_with_the_outcome_and_the_full_detail(self):
        # The bounded outline reaches the part of the window in the wall, so its window is OUTSIDE for that reason.
        for name, count, cause in (('refused for another cause', LONG, 'crosses itself'), ('bounded', SHORT, 'too many parts')):
            windows, read = [], []

            def beside(*args, made=self.beside):
                windows.append(made(*args))
                return windows[-1]

            def details(report, found=self.details):
                read.append(found(report))
                return read[-1]

            with mock.patch.multiple(self, beside=beside, details=details), self.assertRaises(AssertionError) as failure:
                self.refused({name: self.along_outline(count)}, cause)
            detail = read[-1][windows[-1].GlobalId]
            self.assertNotIn(cause, detail)
            for part in (name, cause, str(OUTSIDE), detail):
                self.assertIn(part, str(failure.exception))

    def test_a_run_that_starts_inside_a_segment_is_charged_to_the_work_budget(self):
        self.refused({f'an outline back along part of its spline through {LONG} vertices': self.along_outline(LONG)}, 'too many parts')
        for scale in (1, 1000):
            self.assertBounded('IFC4', scale, {f'an outline back along part of its spline through {SHORT} vertices': (self.along_outline(SHORT), BENT, [(0, 2)], BENT[0], along(SHORT))})

    def test_a_run_that_starts_inside_a_segment_given_to_crossings_is_charged(self):
        bent = self.ifc._spline_part((BENT[1], expanded(BENT), homogeneous(BENT)), 0, 2)
        spent = {}
        for count in (SHORT, LONG):
            total = [0]

            def spend(parts=1):
                total[0] += parts

            self.ifc._crossings([('spline', bent), ('line', [(x, y, 0.0) for x, y in along(count)])], spend)
            spent[count] = total[0]
        # The bounds of P8-27: the work grows with the square of the count, past the 8192 parts of an opening for 400.
        self.assertGreater(spent[LONG], 8 * spent[SHORT], spent)
        self.assertGreater(spent[LONG], 8192, spent)
        self.assertLess(spent[SHORT], 2048, spent)

    def test_the_fixtures_are_what_they_say(self):
        bent = self.ifc._spline_part((BENT[1], expanded(BENT), homogeneous(BENT)), 0, 2)
        ends = [start[0] for start, _ in self.ifc._flatten(bent, 5e-4, lambda: None)]
        # The straight part is one flattened segment, and the run lies strictly inside it.
        self.assertAlmostEqual(0, ends[0], 12)
        self.assertAlmostEqual(STRAIGHT_END, ends[1], 12)
        self.assertGreater(len(ends), 2)
        self.assertTrue(all(abs(y) < 1e-12 for _, y in between(BENT, 0, 1)))
        self.assertTrue(all(y > 0 for _, y in between(BENT, 1, 2)[1:]))
        for count in (SHORT, LONG):
            line = along(count)
            run = line[3:3 + count]
            self.assertEqual([(FROM, 0.0), (TO, 0.0)], [run[0], run[-1]])
            self.assertTrue(all(y == 0.0 and 0 < x < STRAIGHT_END for x, y in run), count)
            self.assertEqual(count, len(set(run)))
            self.assertEqual([], crossings([[(0, 0), (STRAIGHT_END, 0)] + between(BENT, 1, 2)[1:], line]))


del SplineTrims  # only its helpers are used here: its tests run in their own module


if __name__ == '__main__':
    unittest.main()
