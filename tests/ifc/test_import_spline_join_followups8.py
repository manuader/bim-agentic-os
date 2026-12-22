"""P8-31: the work margin of a run along a spline, the outlines the review oracle still called crossings, and the oracle.

- Work: a run back along the straight part of a spline through n vertices costs about n * n / 16 parts; through 400
  (P8-29) it is only about 1.3 times the 8192 an opening may have. Through 600 it is about 2.9 times: refused for its
  work (`too many parts`), and the margin is stated beside the charge.
- The review of P8-29 moved outlines by tiny random amounts in exact fractions and counted the crossings left; two of
  its outlines that cross still passed, as on main. One is the cubic outline below, the line from the end of a cubic
  straight along h 0 to (6, 0) and bending up to (10, 3) round (10, 3), (3, 0), (5, 0), (1, 0), (-1, 0), (1, 3), (4, 0),
  back to its start. Its only crossing that no move removes is between two of its straight segments, (10, 3)-(3, 0)
  and (1, 3)-(4, 0) at (3.7, 0.3), which `_crossings` never checks: counted on the pairs with a spline segment only,
  a move removes every crossing. It passed (a known gap then: crossings between straight segments were not checked;
  P8-33 checks them and refuses it, test_import_spline_join_followups9.py); with the cubic leaving h 0 before s 5 the
  line crosses the spline and it is refused. The other outline was
  not recorded; the same count says R3 of P8-29, refused, also crosses only between its straight segments.
- The oracle is kept as a helper (`crossing_oracle.py`, pure Python): this module checks it on the R1-R5 outlines of
  P8-29 and their touching twin.
- A crossing through a stretch is reported at the first of its meetings: (2, 0) for the run of P8-29 leaving above at s 2
  (pinned to that point by P8-33).

Fixtures are authored with IfcOpenShell (IFC4, in m and mm); the geometry kernel is not used (P8-19). Each outline is
placed at s 2, h 1.
"""
from pathlib import Path
import re
import unittest

from crossing_oracle import count, curve, fewest
from spline_join_checks import refused
from test_import_arched_openings import composite
from test_import_spline_arches import spline
from test_import_spline_join_followups7 import BENDS, TO, TOUCHING, TURNING, along
from test_import_spline_trims import SplineTrims, between, expanded, homogeneous
from test_import_thirdparty import Annotated

ROOT = Path(__file__).resolve().parents[2]
WIDE = 600
# A cubic straight along h 0 from (0, 0) to (6, 0) (t 1; its first four control points on h 0), then bending up to (10, 3).
CUBIC = ([(0, 0), (3, 0), (6, 0), (9, 0), (10, 3)], 3, [4, 1, 4], [0, 1, 2], None)
# The same leaving h 0 at (4, 0), before the line comes back up from (5, 0).
EARLY = ([(0, 0), (2, 0), (4, 0), (6, 0), (10, 3)], 3, [4, 1, 4], [0, 1, 2], None)
OUTLINE = [(10, 3), (3, 0), (5, 0), (1, 0), (-1, 0), (1, 3), (4, 0), (0, 0)]
STRAIGHT_CROSSING = (3.7, 0.3)  # where (10, 3)-(3, 0) and (1, 3)-(4, 0) cross


def sampled(form, line, params):
    """(points, flags) of the closed outline: the spline evaluated exactly at `params` (from its start to its end), then
    the line from its end back to its start; a flag for each segment of the spline."""
    points = curve(form, params)
    assert points[0] == line[-1] and points[-1] == line[0], (points[0], points[-1])
    return points + [tuple(p) for p in line[1:-1]], [True] * (len(points) - 1) + [False] * (len(line) - 1)


# Parameters at which the oracle evaluates each spline: the ends of its straight part and points along its bend.
CUBIC_AT = [0, 1] + [1 + k / 8 for k in range(1, 9)]
BENDS_AT = [0, 1, 2] + [2 + k / 8 for k in range(1, 9)]


class SplineJoinFollowUps8(Annotated):
    maxDiff = None
    setUpClass = SplineTrims.__dict__['setUpClass']
    setUp, model, read, bare, beside, details, window = SplineTrims.setUp, SplineTrims.model, SplineTrims.read, SplineTrims.bare, SplineTrims.beside, SplineTrims.details, SplineTrims.window
    assertOutcomes, assertBounded = SplineTrims.assertOutcomes, SplineTrims.assertBounded
    refused = refused

    def crossings_of(self, form, line):
        """What `_crossings` makes of the outline (the whole spline `form`, then `line`) given its plan points directly,
        and the parts it spent."""
        total = [0]

        def spend(parts=1):
            total[0] += parts

        part = self.ifc._spline_part((form[1], expanded(form), homogeneous(form)), form[3][0], form[3][-1])
        try:
            self.ifc._crossings([('spline', part), ('line', [(x, y, 0.0) for x, y in line])], spend)
        except self.ifc.Unmappable as error:
            return error.detail, total[0]
        return None, total[0]

    def test_a_run_of_600_vertices_is_refused_for_its_work(self):
        self.refused({f'an outline back along its spline through {WIDE} vertices': lambda m: composite(m, spline(m, *BENDS), m.polyline(along(WIDE), closed=False))}, 'too many parts')
        spent = {vertices: self.crossings_of(BENDS, along(vertices))[1] for vertices in (400, WIDE)}
        self.assertGreater(spent[WIDE], 2 * 8192, spent)
        self.assertLess(spent[400], 2 * 8192, spent)

    def test_the_margin_is_stated_beside_the_charge(self):
        source = (ROOT / 'runtimes/ifc/ifc_import.py').read_text(encoding='utf-8')
        at = source.index('            charge(len(nodes))\n')
        comment = source[source.rindex('\n\n', 0, at):at]
        for words in ('n * n / 16', '400 (only about 1.3 times', '600', 'P8-31'):
            self.assertIn(words, comment)

    def test_the_stretch_code_reads_plainly(self):
        source = (ROOT / 'runtimes/ifc/ifc_import.py').read_text(encoding='utf-8')
        body = source[source.index('    def beyond('):source.index('    def touching(')]
        self.assertNotIn('vertex_l', body)
        self.assertNotIn('vertex_o', body)
        self.assertIn('line_corner', body)
        self.assertIn('other_corner', body)
        self.assertNotIn('seen[0] != seen[1] != seen[2] != seen[3]', body)
        self.assertIn('they alternate when each differs from the next one met', body)

    def test_the_cubic_outline_on_a_cubic_leaving_h0_early_is_refused(self):
        detail, _ = self.crossings_of(EARLY, OUTLINE)
        self.assertIn('crosses another segment', detail or 'passed')
        self.refused({'the cubic outline on a cubic leaving h 0 at s 4': lambda m: composite(m, spline(m, *EARLY), m.polyline(OUTLINE, closed=False))}, 'crosses another segment')

    def test_the_oracle_calls_the_cubic_outline_a_crossing_only_between_straight_segments(self):
        points, flags = sampled(CUBIC, OUTLINE, CUBIC_AT)
        self.assertEqual(0, fewest(points, flags, 400, 31))
        self.assertGreater(fewest(points, flags, 50, 31, spline_only=False), 0)
        self.assertEqual(0, count(points, flags))
        self.assertEqual(1, count(points, flags, spline_only=False))
        points, flags = sampled(EARLY, OUTLINE, CUBIC_AT)
        self.assertGreater(fewest(points, flags, 50, 31), 0)

    def test_the_oracle_on_the_outlines_of_p8_29(self):
        got = {}
        for name, (form, line) in list(TURNING.items()) + [('touching', TOUCHING)]:
            points, flags = sampled(form, line, BENDS_AT)
            got[name[:2]] = (fewest(points, flags, 400, 31), fewest(points, flags, 400, 31, spline_only=False))
        # Every R crosses (all pairs counted, as the review did); R3 only between its straight segments (it runs under
        # the spline past its start and comes back up under it, through its own line); the twin only touches.
        self.assertEqual({'R1': (1, 1), 'R2': (1, 1), 'R3': (0, 1), 'R4': (1, 1), 'R5': (1, 1), 'to': (0, 0)}, got)
        # Refused first at (6, 0), where its line comes back up through itself (P8-33, pinned here by P8-34).
        detail = self.crossings_of(*TURNING[next(n for n in TURNING if n.startswith('R3'))])[0]
        self.assertIn('crosses another segment', detail or 'passed')
        where = re.search(r'near \(([-\d.e]+), ([-\d.e]+)\) m', detail)
        self.assertEqual((6.0, 0.0), (float(where[1]), float(where[2])), detail)

    def test_a_crossing_through_a_stretch_is_reported_at_its_first_meeting(self):
        # P8-33: the first meeting the search finds, (2, 0) where the run leaves above at s TO, as docs/ifc.md says.
        for vertices in (2, 3, 100):
            detail, _ = self.crossings_of(BENDS, along(vertices, 1))
            where = re.search(r'near \(([-\d.e]+), ([-\d.e]+)\) m', detail or '')
            self.assertIsNotNone(where, detail)
            self.assertEqual((float(TO), 0.0), (float(where[1]), float(where[2])), detail)

    def test_the_docs_say_so(self):
        text = (ROOT / 'docs/ifc.md').read_text(encoding='utf-8')
        section = text[text.index('### Trimmed B-spline curves, Bezier curves and crossing spline outlines (P8-21)'):text.index('## Schema validation of exported IFC')]
        for words in ('test_import_spline_join_followups8.py', 'reported at the first of its meetings',
                      'within the allowance of a join whose ends did not quite meet', '(10, 3), (3, 0), (5, 0), (1, 0), (-1, 0), (1, 3), (4, 0)',
                      'crossing_oracle.py', '7500 random outlines', 'about 2.9 times'):
            self.assertTrue(words in section, f'docs/ifc.md import section lacks {words!r}')
        self.assertIn('Known gaps', section[section.index('test_import_spline_join_followups8.py'):])

    def test_the_fixtures_are_what_they_say(self):
        straight = between(CUBIC, 0, 1)
        self.assertTrue(all(abs(y) < 1e-12 for _, y in straight))
        self.assertAlmostEqual(6.0, straight[-1][0])
        self.assertEqual((10, 3), tuple(between(CUBIC, 0, 2)[-1]))
        # The bend stays below the first line of the outline, (10, 3)-(3, 0), and above h 0 past s 6.
        self.assertTrue(all(0 < y < 3 * (x - 3) / 7 + 1e-9 for x, y in between(CUBIC, 1, 2)[1:]))
        self.assertAlmostEqual(4.0, between(EARLY, 0, 1)[-1][0])
        self.assertTrue(all(y > 0 for x, y in between(EARLY, 1, 2)[1:]))
        a, b, c, d = OUTLINE[0], OUTLINE[1], OUTLINE[5], OUTLINE[6]
        s = ((c[0] - a[0]) * (d[1] - c[1]) - (c[1] - a[1]) * (d[0] - c[0])) / ((b[0] - a[0]) * (d[1] - c[1]) - (b[1] - a[1]) * (d[0] - c[0]))
        self.assertAlmostEqual(STRAIGHT_CROSSING[0], a[0] + s * (b[0] - a[0]))
        self.assertAlmostEqual(STRAIGHT_CROSSING[1], a[1] + s * (b[1] - a[1]))
        self.assertTrue(0 < s < 1)


del SplineTrims  # only its helpers are used here: its tests run in their own module


if __name__ == '__main__':
    unittest.main()
