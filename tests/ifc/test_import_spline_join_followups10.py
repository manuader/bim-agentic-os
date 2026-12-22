"""P8-34: the work of comparing straight pairs, a fold-aware oracle for the outlines the blind one could not judge.

- Work: since P8-33 every pair of segments of an outline that holds a spline is compared, straight pairs too, so a dense
  straight polyline beside a small spline spends about 40 % more parts in `_crossings` than before (measured on the
  code before P8-33: 3684 for the arc below through 3600 vertices, 5202 now; 5216 and 7007 for a comb of 1000 teeth).
  The arc of 3600 vertices beside a 1 m arch, about 7300 parts in all before (it passed), is now refused for its work
  (`too many parts`); the same arc through 1000 vertices is read and bounded.
- Oracle: `crossing_oracle.untangles` decides exactly, without random moves, whether some move of the vertices however
  small leaves an outline with no crossing (it is weakly simple), reading the order of the strands of every edge the
  outline passes several times (it runs back along itself, folds, spurs). It agrees with the blind `fewest` wherever
  that one settles an outline (a proper crossing: crossing; a move found that clears all: clear), and judges the
  outlines it leaves unsettled: the 116 recorded below that `_crossings` passes are all clear (none passes a crossing).
- R3 of P8-29 is refused first at (6, 0) (pinned again in test_import_spline_join_followups8.py, where it was only
  refused).

Fixtures are authored with IfcOpenShell (IFC4, in m and mm); the geometry kernel is not used (P8-19). Each outline is
placed at s 2, h 1.
"""
import math
from pathlib import Path
import random
import unittest

from crossing_oracle import count, fewest, untangles
from spline_join_checks import refused
from test_import_arched_openings import composite
from test_import_spline_arches import spline
from test_import_spline_join_followups7 import BENDS, TOUCHING as TWIN, TURNING
from test_import_spline_join_followups8 import CUBIC, OUTLINE, sampled
from test_import_spline_join_followups9 import FORMS, TOUCHING, random_line
from test_import_spline_trims import SplineTrims, expanded, homogeneous
from test_import_thirdparty import Annotated

ROOT = Path(__file__).resolve().parents[2]
SMALL = ([(0, 0), (0.5, 0.5), (1, 0)], 2, [3, 3], [0, 1], None)  # a quadratic arch 1 m wide
DENSE, READ = 3600, 1000
BENDS_AT = [0, 1, 2] + [2 + k / 8 for k in range(1, 9)]
CUBIC_AT = [0, 1] + [1 + k / 8 for k in range(1, 9)]
SEED, FRESH = 34, 300
# Outlines of the fuzz of P8-33 (seeds 331 to 333, 2000 each; seeds 7001 to 7004 of its review, 1500 each), by seed and
# index as `random_line` draws them after `FORMS`, that `_crossings` passes though the blind oracle could not clear
# them: on 331 to 333 every one any of 50, 100 or 200 moves (seeded by the seed of the fuzz, or 200 by 33) left with a
# crossing, on 7001 to 7004 every one 200 moves seeded by its seed did. Each of them runs back along itself.
RUN_BACK = {
    331: [7, 10, 52, 58, 101, 123, 204, 234, 261, 419, 473, 520, 575, 628, 720, 736, 906, 943, 973, 974, 1053, 1072, 1075,
          1296, 1322, 1337, 1366, 1402, 1439, 1462, 1519, 1584, 1724, 1734, 1737, 1810, 1815, 1816, 1841, 1866],
    332: [238, 286, 361, 487, 522, 557, 571, 665, 716, 749, 800, 884, 896, 944, 1094, 1110, 1127, 1185, 1208, 1228, 1277,
          1670, 1719, 1834, 1948],
    333: [145, 238, 325, 397, 414, 530, 620, 692, 712, 756, 761, 1165, 1354, 1408, 1409, 1548, 1629, 1682, 1787, 1848],
    7001: [162, 278, 530, 586, 741, 987, 988, 1260, 1349],
    7002: [18, 811, 895, 1003, 1034],
    7003: [29, 349, 429, 545, 642, 753, 865, 931, 1042, 1212, 1329, 1351],
    7004: [41, 705, 745, 1161, 1436],
}
# One of them, judged by hand: off the end of the cubic down its chord to (6, 0), back along it to (-1, 0), out to
# (10, 0) under its bend, back to (-1, 0) and onto its start. Going east on h 0 the strands lie, north to south: the
# first line back, the cubic, the last line back, the line out; the line out turns back at (10, 0) and the first line
# back at (-1, 0), each round the strand next to it, so nothing crosses.
HAND = (332, 1127, 'cubic', [(10, 3), (6, 0), (-1, 0), (10, 0), (-1, 0), (0, 0)])


def arc(vertices):
    """From the end of SMALL, out to (10.5, 0), down round half a circle of radius 10 about (0.5, 0) through `vertices`
    + 1 points to (-9.5, 0), and back along h 0 to its start."""
    return [(1, 0)] + [(0.5 + 10 * math.cos(math.pi * k / vertices), -10 * math.sin(math.pi * k / vertices)) for k in range(vertices + 1)] + [(0, 0)]


def comb(teeth):
    """From the end of SMALL, out to (10, 0), then `teeth` teeth 5 m deep back to (0, -0.5) and up onto its start."""
    points, x, step = [(1, 0), (10, 0)], 10.0, 10.0 / teeth
    for _ in range(teeth):
        points += [(x, -5), (x - step / 2, -5), (x - step / 2, -0.5)]
        x -= step
        points.append((x, -0.5))
    return points + [(0, -0.5), (0, 0)]


def replay(seed, wanted):
    """index -> (form name, line) of the outlines `wanted` of the fuzz seeded by `seed`."""
    rng, got = random.Random(seed), {}
    for i in range(max(wanted) + 1):
        name = rng.choice(sorted(FORMS))
        line = random_line(rng, tuple(FORMS[name][0][0][-1]))
        if i in wanted:
            got[i] = (name, line)
    return got


class SplineJoinFollowUps10(Annotated):
    maxDiff = None
    setUpClass = SplineTrims.__dict__['setUpClass']
    setUp, model, read, bare, beside, details, window = SplineTrims.setUp, SplineTrims.model, SplineTrims.read, SplineTrims.bare, SplineTrims.beside, SplineTrims.details, SplineTrims.window
    assertOutcomes, assertBounded = SplineTrims.assertOutcomes, SplineTrims.assertBounded
    refused = refused

    def crossings_of(self, form, line):
        """What `_crossings` makes of the outline (the whole spline `form`, then `line`) and the parts it spent."""
        total = [0]

        def spend(parts=1):
            total[0] += parts

        part = self.ifc._spline_part((form[1], expanded(form), homogeneous(form)), form[3][0], form[3][-1])
        try:
            self.ifc._crossings([('spline', part), ('line', [(float(x), float(y), 0.0) for x, y in line])], spend)
        except self.ifc.Unmappable as error:
            return error.detail, total[0]
        return None, total[0]

    def test_a_dense_arc_beside_a_small_spline_is_refused_for_its_work(self):
        detail, spent = self.crossings_of(SMALL, arc(DENSE))
        self.assertIsNone(detail)
        self.assertTrue(5100 < spent < 5300, spent)  # 5202; 3684 before P8-33, about 1.41 times
        # With its 3603 points read it is past the 8192 parts an opening may have (about 7300 before P8-33).
        self.assertGreater(spent + len(arc(DENSE)), 8192)
        self.assertLess(3684 + len(arc(DENSE)) + 100, 8192)
        self.refused({f'an arc of {DENSE} vertices beside a 1 m arch': lambda m: composite(m, spline(m, *SMALL), m.polyline(arc(DENSE), closed=False))}, 'too many parts')
        _, spent = self.crossings_of(SMALL, comb(1000))
        self.assertTrue(6900 < spent < 7100, spent)  # 7007; 5216 before P8-33, about 1.34 times

    def test_a_lighter_arc_beside_a_small_spline_is_read_and_bounded(self):
        detail, spent = self.crossings_of(SMALL, arc(READ))
        self.assertIsNone(detail)
        self.assertTrue(1450 < spent < 1600, spent)  # 1527; 1083 before P8-33
        for scale in (1, 1000):
            self.assertBounded('IFC4', scale, {f'an arc of {READ} vertices beside a 1 m arch': (lambda m: composite(m, spline(m, *SMALL), m.polyline(arc(READ), closed=False)), SMALL, [(0, 1)], SMALL[0], arc(READ))})

    def test_the_fold_aware_oracle_on_known_outlines(self):
        self.assertFalse(untangles(sampled(CUBIC, OUTLINE, CUBIC_AT)[0]))
        self.assertTrue(untangles(sampled(CUBIC, TOUCHING, CUBIC_AT)[0]))
        got = {name[:2]: untangles(sampled(form, line, BENDS_AT)[0]) for name, (form, line) in list(TURNING.items()) + [('twin', TWIN)]}
        self.assertEqual({'R1': False, 'R2': False, 'R3': False, 'R4': False, 'R5': False, 'tw': True}, got)
        self.assertTrue(untangles([(0, 0), (1, 0), (1, 1), (0, 1)]))  # a square
        self.assertFalse(untangles([(0, 0), (1, 1), (1, 0), (0, 1)]))  # a figure of eight
        self.assertTrue(untangles([(0, 0), (2, 0), (1, 0), (1, 1)]))  # a spur out to (2, 0) and back
        self.assertTrue(untangles([(0, 0), (2, 0)]))  # a segment there and back
        self.assertTrue(untangles([(0, 0), (2, 0), (2, 2), (1, 0), (0, 2)]))  # a vertex touching a segment
        self.assertFalse(untangles([(0, 0), (2, 0), (2, 2), (1, 0), (0, -2)]))  # a vertex going through one

    def test_the_outline_judged_by_hand_is_clear(self):
        seed, index, name, line = HAND
        self.assertEqual((name, line), replay(seed, {index})[index])
        form, at = FORMS[name]
        points, flags = sampled(form, line, at)
        self.assertIsNone(self.crossings_of(form, line)[0])
        self.assertEqual(0, count(points, flags, spline_only=False))
        self.assertGreater(fewest(points, flags, 200, seed, spline_only=False), 0)  # the blind oracle cannot tell
        self.assertTrue(untangles(points))

    def test_the_run_back_outlines_of_the_fuzz_are_clear(self):
        crossing, unsettled = [], 0
        for seed, wanted in RUN_BACK.items():
            for index, (name, line) in replay(seed, set(wanted)).items():
                form, at = FORMS[name]
                points, flags = sampled(form, line, at)
                if self.crossings_of(form, line)[0] is not None or count(points, flags, spline_only=False) or not untangles(points):
                    crossing.append((seed, index, name, line))
                unsettled += bool(fewest(points, flags, 50, SEED, spline_only=False))
        self.assertEqual(116, sum(len(wanted) for wanted in RUN_BACK.values()))
        self.assertEqual([], crossing)
        self.assertEqual(90, unsettled)  # still left with a crossing by 50 blind moves seeded 34

    def test_a_fresh_fuzz_agrees_with_the_fold_aware_oracle(self):
        rng, got, wrong = random.Random(SEED), {}, []
        for _ in range(FRESH):
            name = rng.choice(sorted(FORMS))
            form, at = FORMS[name]
            line = random_line(rng, tuple(form[0][-1]))
            detail = self.crossings_of(form, line)[0]
            points, flags = sampled(form, line, at)
            proper, clear = count(points, flags, spline_only=False) > 0, untangles(points)
            blind = None if proper else fewest(points, flags, 50, SEED, spline_only=False)
            if (proper and clear) or (blind == 0 and not clear) or (detail is None and not clear):
                wrong.append((name, line, detail, proper, blind, clear))
            key = ('refused' if detail else 'passed', 'clear' if clear else 'crossing', 'blind unsettled' if blind else 'blind settled')
            got[key] = got.get(key, 0) + 1
        self.assertEqual([], wrong)
        # Refused though clear: the conservative readings of a doubtful stretch, refused before P8-33 too.
        self.assertEqual({('refused', 'crossing', 'blind settled'): 225, ('refused', 'crossing', 'blind unsettled'): 29,
                          ('refused', 'clear', 'blind settled'): 4, ('refused', 'clear', 'blind unsettled'): 1,
                          ('passed', 'clear', 'blind settled'): 34, ('passed', 'clear', 'blind unsettled'): 7}, got)

    def test_the_docs_and_the_comment_say_so(self):
        text = (ROOT / 'docs/ifc.md').read_text(encoding='utf-8')
        section = ' '.join(text[text.index('### Trimmed B-spline curves, Bezier curves and crossing spline outlines (P8-21)'):text.index('## Schema validation of exported IFC')].split())
        for words in ('test_import_spline_join_followups10.py', 'compare every straight pair', 'about 40 % more parts',
                      'may be refused for their work', 'crossing_oracle.untangles', 'weakly simple', '116', 'all clear',
                      '164 of the 12000', 'refused before P8-33 too'):
            self.assertTrue(words in section, f'docs/ifc.md import section lacks {words!r}')
        self.assertNotIn('so the oracle does not settle them', section)
        source = (ROOT / 'runtimes/ifc/ifc_import.py').read_text(encoding='utf-8')
        doc = ' '.join(source[source.index('def _crossings('):source.index('    if not any(kind ==', source.index('def _crossings('))].split())
        self.assertIn('about 40 % more parts', doc)
        self.assertIn('P8-34', doc)


del SplineTrims  # only its helpers are used here: its tests run in their own module


if __name__ == '__main__':
    unittest.main()
