"""P8-33: crossings between straight segments of an outline with a spline, the meetings of an excused stretch, the oracle.

- Straight segments: `_crossings` checked only pairs with a spline segment, so an outline whose only crossing is between
  two of its straight segments passed (the cubic outline of P8-31, crossing at (3.7, 0.3)). Every pair of segments of
  an outline that holds a spline is now checked, straight pairs read as any other (touching, running along, folding
  and the allowance of a join that does not quite meet as before): the cubic outline is refused (`a straight segment
  crosses another segment`), R3 of P8-29 too (now found first at (6, 0), where its line comes back up through itself),
  and straight segments that only touch or run along each other pass. Fuzzed: seeded random outlines on four splines;
  that every one refused at a straight pair is a crossing for the oracle counting all pairs (its exact proper crossings
  or every move of 200 leaving one) holds for its 400-outline fuzz (seed 33), not everywhere: 13 of the 12000 outlines
  of the P8-34 fuzz refused at a straight pair are clear (pinned in test_import_spline_join_followups11.py), all
  refused before P8-33 too (at a spline segment then), so conservative, not new.
- The meetings of a stretch: each stretch is read once and its verdict given to every meeting found in it; each meeting
  is excused only within the allowance of a join whose ends did not quite meet, so one meeting inside it does not
  excuse the others (a run up onto the spline 5 mm from its start, along it to 30 mm and up through it, beside a
  closing join 20 mm apart, is refused at (0.03, 0) though its first meeting, (0.005, 0), is excused).
- The oracle (`crossing_oracle.py`): its docstring says what `fewest` does, each vertex moved independently at random,
  and the unused `lifts` parameter is gone.

Fixtures are authored with IfcOpenShell (IFC4, in m and mm); the geometry kernel is not used (P8-19). Each outline is
placed at s 2, h 1.
"""
import inspect
from pathlib import Path
import random
import re
import unittest

import crossing_oracle
from crossing_oracle import count, curve, fewest
from spline_join_checks import refused
from test_import_arched_openings import composite
from test_import_spline_arches import spline
from test_import_spline_join_followups7 import BENDS, DOWN, TURNING
from test_import_spline_join_followups8 import CUBIC, OUTLINE, STRAIGHT_CROSSING, sampled
from test_import_spline_trims import SplineTrims, expanded, homogeneous
from test_import_thirdparty import Annotated

ROOT = Path(__file__).resolve().parents[2]
STRAIGHT = 'a straight segment crosses another segment'
# Off the end of the cubic: up, left, down, onto its own top line at (2, 6) from below, along it to (5, 6), down off it
# (the side it came from: it only touches and runs along itself) and back to the start of the cubic.
TOUCHING = [(10, 3), (10, 6), (-1, 6), (-1, 3), (2, 6), (5, 6), (5, 5), (0, 0)]
LINEAR = ([(0, 0), (4, 0), (8, 0), (10, 2)], 1, [2, 1, 1, 2], [0, 1, 2, 3], None)  # a polyline-like spline with corners
FORMS = {'bends': (BENDS, [0, 1, 2] + [2 + k / 16 for k in range(1, 17)]), 'down': (DOWN, [0, 1, 2] + [2 + k / 16 for k in range(1, 17)]),
         'linear': (LINEAR, [0, 1, 2, 3]), 'cubic': (CUBIC, [0, 1] + [1 + k / 16 for k in range(1, 17)])}
FUZZ, SEED = 400, 33


def run(a, b, end=(0, -0.02)):
    """After BENDS: down, up onto it at s a, along it to s b, up through it, round and back from (-1, -1) to `end`, 20 mm
    under its start (a closing join whose ends are apart) or on it."""
    return [(12, 2), (12, -1), (a, -1), (a, 0), (b, 0), (b, 1), (-1, 1), (-1, -1), end]


def random_line(rng, end):
    """From `end` through 2 to 8 vertices, each on h 0 or anywhere on a grid of whole metres, back to (0, 0)."""
    points = [end]
    for _ in range(rng.randint(2, 8)):
        while True:
            p = (rng.randint(-2, 12), 0) if rng.random() < 0.5 else (rng.randint(-2, 14), rng.randint(-3, 4))
            if p != points[-1] and p != (0, 0):
                break
        points.append(p)
    return points + [(0, 0)]


class SplineJoinFollowUps9(Annotated):
    maxDiff = None
    setUpClass = SplineTrims.__dict__['setUpClass']
    setUp, model, read, bare, beside, details, window = SplineTrims.setUp, SplineTrims.model, SplineTrims.read, SplineTrims.bare, SplineTrims.beside, SplineTrims.details, SplineTrims.window
    assertOutcomes, assertBounded = SplineTrims.assertOutcomes, SplineTrims.assertBounded
    refused = refused

    def crossings_of(self, form, line):
        """What `_crossings` makes of the outline (the whole spline `form`, then `line`) given its plan points directly."""
        part = self.ifc._spline_part((form[1], expanded(form), homogeneous(form)), form[3][0], form[3][-1])
        try:
            self.ifc._crossings([('spline', part), ('line', [(float(x), float(y), 0.0) for x, y in line])], lambda parts=1: None)
        except self.ifc.Unmappable as error:
            return error.detail
        return None

    def where(self, detail):
        found = re.search(r'near \(([-\d.e]+), ([-\d.e]+)\) m', detail or '')
        self.assertIsNotNone(found, detail)
        return float(found[1]), float(found[2])

    def test_the_cubic_outline_crossing_between_straight_segments_is_refused(self):
        detail = self.crossings_of(CUBIC, OUTLINE)
        self.assertIn(STRAIGHT, detail or 'passed')
        x, y = self.where(detail)
        self.assertAlmostEqual(STRAIGHT_CROSSING[0], x, places=5)
        self.assertAlmostEqual(STRAIGHT_CROSSING[1], y, places=5)
        self.refused({'the cubic outline of the review': lambda m: composite(m, spline(m, *CUBIC), m.polyline(OUTLINE, closed=False))}, STRAIGHT)

    def test_r3_is_refused_where_its_line_comes_back_up_through_itself(self):
        detail = self.crossings_of(*TURNING[next(name for name in TURNING if name.startswith('R3'))])
        self.assertIn(STRAIGHT, detail or 'passed')
        self.assertEqual((6.0, 0.0), self.where(detail))

    def test_straight_segments_that_only_touch_and_run_along_each_other_pass(self):
        self.assertIsNone(self.crossings_of(CUBIC, TOUCHING))
        points, flags = sampled(CUBIC, TOUCHING, FORMS['cubic'][1])
        self.assertEqual(0, fewest(points, flags, 400, SEED, spline_only=False))
        for scale in (1, 1000):
            self.assertBounded('IFC4', scale, {'the cubic outline touching itself': (lambda m: composite(m, spline(m, *CUBIC), m.polyline(TOUCHING, closed=False)), CUBIC, [(0, 2)], CUBIC[0], TOUCHING)})

    def test_refusals_at_straight_pairs_are_crossings_for_the_oracle(self):
        rng, refused_here, clear = random.Random(SEED), [], 0
        for _ in range(FUZZ):
            name = rng.choice(sorted(FORMS))
            form, at = FORMS[name]
            line = random_line(rng, tuple(form[0][-1]))
            detail = self.crossings_of(form, line)
            points, flags = sampled(form, line, at)
            if detail and STRAIGHT in detail:
                # A proper crossing of two straight segments stays whatever the move; otherwise no move of 200 removes
                # every crossing.
                if not (count(points, flags, spline_only=False) > count(points, flags) or fewest(points, flags, 200, SEED, spline_only=False)):
                    refused_here.append((name, line, detail))
                else:
                    clear += 1
        self.assertEqual([], refused_here)
        self.assertGreater(clear, 10)  # the fuzz does reach refusals at straight pairs

    def test_every_meeting_of_an_excused_stretch_must_lie_within_the_allowance(self):
        # The closing join is 20 mm apart: its allowance is about 21 mm round (0, 0) and (0, -0.02).
        self.assertIsNone(self.crossings_of(BENDS, run(0.005, 0.015)))
        self.assertIsNone(self.crossings_of(BENDS, run(0.015, 0.005)))
        # On an exact join nothing is excused: the first meeting found is (0.005, 0).
        self.assertEqual((0.005, 0.0), self.where(self.crossings_of(BENDS, run(0.005, 0.03, (0, 0)))))
        # With the gap that first meeting is excused, the other one of the same stretch is not.
        for a, b in ((0.005, 0.03), (0.03, 0.005)):
            detail = self.crossings_of(BENDS, run(a, b))
            self.assertIn('crosses another segment', detail or 'passed')
            self.assertEqual((0.03, 0.0), self.where(detail))

    def test_the_oracle_says_what_it_does(self):
        self.assertNotIn('lifts', inspect.signature(fewest).parameters)
        doc = ' '.join(crossing_oracle.__doc__.split())
        self.assertNotIn('moved apart from it', doc)
        self.assertNotIn('lifts', doc)
        self.assertIn('each vertex moved independently by its own random amount', doc)
        self.assertIn('nothing moves a touching pair apart on purpose', doc)

    def test_the_docs_say_so(self):
        text = (ROOT / 'docs/ifc.md').read_text(encoding='utf-8')
        section = ' '.join(text[text.index('### Trimmed B-spline curves, Bezier curves and crossing spline outlines (P8-21)'):text.index('## Schema validation of exported IFC')].split())
        for words in ('test_import_spline_join_followups9.py', 'every meeting found in that stretch', 'not only the first',
                      'Straight segments are checked against each other', STRAIGHT, 'moved independently',
                      'the other outline the review still called a crossing'):
            self.assertTrue(words in section, f'docs/ifc.md import section lacks {words!r}')
        self.assertNotIn('it passes only where that point lies within the allowance', section)
        self.assertNotIn('an outline with a spline whose only crossing is between two of its straight segments passes', section)
        source = (ROOT / 'runtimes/ifc/ifc_import.py').read_text(encoding='utf-8')
        doc = ' '.join(source[source.index('def _crossings('):source.index('    if not any(kind ==', source.index('def _crossings('))].split())
        self.assertNotIn('Straight segments are not checked against each other', doc)
        self.assertIn('Straight segments are checked against each other', doc)


del SplineTrims  # only its helpers are used here: its tests run in their own module


if __name__ == '__main__':
    unittest.main()
