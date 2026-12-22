"""P8-29: an outline that runs back along its spline over a flattened vertex is not taken as crossing it.

- Where an end of a segment lies inside another (a candidate meeting), whether the polyline crosses there was read from
  its vertices before and after that point, past those on the line of the other, however far: past the corners of
  the other, where it had already turned away. A quadratic spline straight along h 0 from (0, 0) to (10, 0), then
  bending up to (12, 2), is flattened with a vertex at (8, 0); its outline comes down to (12, -1) and (9, -1), back up
  onto the spline at s 9, along it to s 2 through 2, 3 or 100 vertices and down and back to its start. The vertex
  (8, 0) of the spline lies inside the run; walked along the spline past the run, it went on to (0, 0) and then down
  on one side and up the bend on the other, so the outline was refused (`crosses another segment near (8, 0)`)
  though it only touches its spline. The sides are now read where the two polylines separate at both ends of the
  stretch they share: at s 9 and at s 2 the run leaves the spline downwards both times, so it touches; bounded.
- The same run leaving the spline upwards at s 2 (to (2, 1), (0, 1)) goes through it: still refused.
- The other way round: an outline that comes down onto the straight part of the spline at s 6 from above, runs along it
  past the bend at s 10 on to (13, 0), under the bend, and only then goes up, goes through the spline where it bends up
  away from the run. Walked past the bend along h 0, its run went on up at (13, 0), on the side it came from, so it
  passed; it is now refused where the two separate (`crosses another segment`), on an IFC fixture and on _crossings.
- Turning back along the spline (review of P8-29): an outline that goes along its spline, turns back along it and only
  then leaves it is read through the whole stretch the two share, turns included, not cut where one of them turns back
  (it was then taken as touching). Five outlines that go through their spline that way (R1 to R5: turning back on the
  spline, at the join of the line and the spline, or twice) are refused, as on main (`crosses another segment`), and
  R5 with its last leg below the spline, which only touches it, is bounded. R5 and its touching twin are also read
  from IFC files.
- The work of those walks stays charged: through 400 vertices the run is refused (`too many parts`).

Fixtures are authored with IfcOpenShell (IFC4, in m and mm) and checked against their curves evaluated here (de Boor),
not the geometry kernel, which makes no solid of an outline with a spline segment (P8-19). No file from a real authoring
tool is used. Each outline is placed at s 2, h 1.
"""
import unittest

from spline_join_checks import refused
from test_import_arched_openings import composite
from test_import_spline_arches import spline
from test_import_spline_joins import crossings
from test_import_spline_trims import SplineTrims, between, expanded, homogeneous
from test_import_thirdparty import Annotated

# Straight along h 0 to (10, 0) at t 2 (control points (4, 0), (8, 0), (12, 0) in a row), then bending up to (12, 2).
BENDS = ([(0, 0), (4, 0), (8, 0), (12, 0), (12, 2)], 2, [3, 1, 1, 3], [0, 1, 2, 3], None)
VERTEX = (8.0, 0.0)  # a vertex of the flattened spline (t 1.5), inside the run
FROM, TO = 9, 2  # the outline comes back along the spline from (FROM, 0) to (TO, 0)
COUNTS, LONG = (2, 3, 100), 400
# Down onto the spline at s 6 from above, along it past its bend to (13, 0), then up and round back to its start.
UNDER = [(12, 2), (6, 1), (6, 0), (13, 0), (13, 3), (-1, 3), (-1, 0), (0, 0)]
# BENDS bending down to (12, -2) instead.
DOWN = ([(0, 0), (4, 0), (8, 0), (12, 0), (12, -2)], 2, [3, 1, 1, 3], [0, 1, 2, 3], None)
# Outlines that turn back along their spline and go through it (the review of P8-29; each judged so by an exact count of
# the crossings left when the outline is moved by tiny random amounts), with the spline they follow.
TURNING = {
    'R1, up onto it at s 6, along to s 9, back to s 4, up': (BENDS, [(12, 2), (14, 2), (14, -1), (6, -1), (6, 0), (9, 0), (4, 0), (4, 1), (-1, 1), (-1, 0), (0, 0)]),
    'R2, from the bend onto it at s 5, along to s 9, back to s 7, down': (BENDS, [(12, 2), (5, 0), (9, 0), (7, 0), (7, -1), (3, 0), (0, 0)]),
    'R3, down to s 12, along past its start, back under it onto s 6': (BENDS, [(12, 2), (12, 0), (-1, 0), (-1, -1), (6, 0), (0, 0)]),
    'R4, onto it at s 9 from below, back to s 7, to s 9 again, up': (DOWN, [(12, -2), (9, 0), (7, 0), (9, 0), (9, 1), (-1, 1), (-1, 0), (0, 0)]),
    'R5, up onto it at s 9, along to s 2, back to s 5, to s 3, up': (BENDS, [(12, 2), (14, 2), (14, -1), (9, -1), (9, 0), (2, 0), (5, 0), (3, 0), (3, 1), (0, 1), (0, 0)]),
}
# R5 leaving downwards at s 3: it comes from below and leaves below, so it only touches the spline.
TOUCHING = (BENDS, [(12, 2), (14, 2), (14, -1), (9, -1), (9, 0), (2, 0), (5, 0), (3, 0), (3, -1), (0, -1), (0, 0)])


def along(count, leaving=-1):
    """The outline after the spline: down, back up onto it at s FROM, along it through `count` vertices to s TO, then
    off it to h `leaving` (below it, as it came, or above it: through it) and back to its start."""
    run = [(FROM - (FROM - TO) * i / (count - 1), 0.0) for i in range(count)]
    return [(12, 2), (12, -1), (FROM, -1)] + run + [(TO, leaving), (0, leaving), (0, 0)]


class SplineJoinFollowUps7(Annotated):
    maxDiff = None
    setUpClass = SplineTrims.__dict__['setUpClass']
    setUp, model, read, bare, beside, details, window = SplineTrims.setUp, SplineTrims.model, SplineTrims.read, SplineTrims.bare, SplineTrims.beside, SplineTrims.details, SplineTrims.window
    assertOutcomes, assertBounded = SplineTrims.assertOutcomes, SplineTrims.assertBounded
    refused = refused

    @staticmethod
    def along_outline(count, leaving=-1):
        return lambda m: composite(m, spline(m, *BENDS), m.polyline(along(count, leaving), closed=False))

    def flattened(self, form=BENDS):
        return self.ifc._spline_part((form[1], expanded(form), homogeneous(form)), 0, 3)

    def crossings_of(self, count, leaving=-1, line=None, form=BENDS):
        """What `_crossings` makes of the outline (`line`, or the run of `count` vertices) given its plan points
        directly, and the parts it spent."""
        total = [0]

        def spend(parts=1):
            total[0] += parts

        chain = [('spline', self.flattened(form)), ('line', [(x, y, 0.0) for x, y in line or along(count, leaving)])]
        try:
            self.ifc._crossings(chain, spend)
        except self.ifc.Unmappable as error:
            return error.detail, total[0]
        return None, total[0]

    def test_a_run_back_along_the_spline_over_a_flattened_vertex_is_bounded(self):
        cases = {f'an outline back along its spline over its vertex through {count} vertices': (self.along_outline(count), BENDS, [(0, 3)], BENDS[0], along(count)) for count in COUNTS}
        for scale in (1, 1000):
            self.assertBounded('IFC4', scale, cases)

    def test_a_run_back_along_the_spline_over_a_flattened_vertex_given_to_crossings_passes(self):
        got = {count: self.crossings_of(count) for count in COUNTS}
        self.assertEqual({count: None for count in COUNTS}, {count: detail for count, (detail, _) in got.items()}, got)

    def test_the_run_leaving_the_spline_on_the_other_side_still_crosses_it(self):
        self.refused({f'an outline through its spline at s {TO} after a run of {count} vertices': self.along_outline(count, 1) for count in COUNTS}, 'crosses another segment')
        for count in COUNTS:
            detail, _ = self.crossings_of(count, 1)
            self.assertIn('crosses another segment', detail or 'passed', count)

    def test_a_run_going_on_under_the_bend_of_the_spline_crosses_it(self):
        self.refused({'an outline along its spline past its bend from above, then up': lambda m: composite(m, spline(m, *BENDS), m.polyline(UNDER, closed=False))}, 'crosses another segment')
        detail, _ = self.crossings_of(0, line=UNDER)
        self.assertIn('crosses another segment', detail or 'passed')

    def test_outlines_turning_back_along_the_spline_through_it_given_to_crossings_are_refused(self):
        got = {name: self.crossings_of(0, line=line, form=form)[0] for name, (form, line) in TURNING.items()}
        self.assertEqual({name: True for name in TURNING}, {name: 'crosses another segment' in (detail or '') for name, detail in got.items()}, got)
        self.assertIsNone(self.crossings_of(0, line=TOUCHING[1])[0])

    def test_an_outline_turning_back_along_the_spline_through_it_is_refused_and_its_touching_twin_bounded(self):
        name = next(name for name in TURNING if name.startswith('R5'))
        self.refused({name: lambda m: composite(m, spline(m, *BENDS), m.polyline(TURNING[name][1], closed=False))}, 'crosses another segment')
        for scale in (1, 1000):
            self.assertBounded('IFC4', scale, {'R5 leaving below: touching': (lambda m: composite(m, spline(m, *BENDS), m.polyline(TOUCHING[1], closed=False)), BENDS, [(0, 3)], BENDS[0], TOUCHING[1])})

    def test_the_long_run_is_still_refused_for_its_work(self):
        self.refused({f'an outline back along its spline over its vertex through {LONG} vertices': self.along_outline(LONG)}, 'too many parts')
        spent = {count: self.crossings_of(count)[1] for count in (COUNTS[-1], LONG)}
        self.assertGreater(spent[LONG], 8192, spent)
        self.assertLess(spent[COUNTS[-1]], 2048, spent)

    def test_the_fixtures_are_what_they_say(self):
        ends = [start for start, _ in self.ifc._flatten(self.flattened(), 5e-4, lambda: None)]
        self.assertIn(VERTEX, ends)
        self.assertTrue(all(abs(y) < 1e-12 for _, y in between(BENDS, 0, 2)))
        self.assertTrue(all(y > 0 for _, y in between(BENDS, 2, 3)[1:]))
        for count in COUNTS + (LONG,):
            for leaving in (-1, 1):
                line = along(count, leaving)
                run = line[3:3 + count]
                self.assertEqual([(FROM, 0.0), (TO, 0.0)], [run[0], run[-1]])
                self.assertEqual(count, len(set(run)))
                self.assertTrue(all(y == 0.0 for _, y in run))
                # The vertex of the spline is strictly inside a segment of the run, never on one of its vertices (the
                # run of 400 has one there, its 58th: it is refused for its work before that matters).
                self.assertEqual(count == LONG, VERTEX in run, count)
                if count != LONG:
                    self.assertTrue(any(b[0] < VERTEX[0] < a[0] for a, b in zip(run, run[1:])), count)
                # The run comes from below at s FROM and leaves below (touching) or above (through) at s TO.
                self.assertEqual((FROM, -1), line[2])
                self.assertEqual((TO, leaving), line[3 + count])
                # Nothing crosses strictly: the crossing of the run leaving above is along the spline.
                self.assertEqual([], crossings([between(BENDS, 0, 3), line]))
        # The outline going on under the bend: it comes from above at s 6 and the spline bends up from h 0 at s 10,
        # above (13, 0), so the run is left below it there; nothing crosses strictly (the run is along the spline).
        self.assertEqual([(6, 1), (6, 0), (13, 0), (13, 3)], UNDER[1:5])
        self.assertTrue(all(y > 0 and x < 13 for x, y in between(BENDS, 2, 3)[1:]))
        self.assertEqual([], crossings([between(BENDS, 0, 3), UNDER]))
        # The turning outlines start at the end of their spline and end at its start, with a turn back along h 0.
        self.assertTrue(all(y < 0 and x <= 12 for x, y in between(DOWN, 2, 3)[1:]))
        for name, (form, line) in list(TURNING.items()) + [('touching', TOUCHING)]:
            self.assertEqual((form[0][-1], (0, 0)), (line[0], line[-1]), name)
            on = [x for x, y in line if y == 0]
            self.assertTrue(any((b - a) * (c - b) < 0 for a, b, c in zip(on, on[1:], on[2:])), name)


del SplineTrims  # only its helpers are used here: its tests run in their own module


if __name__ == '__main__':
    unittest.main()
