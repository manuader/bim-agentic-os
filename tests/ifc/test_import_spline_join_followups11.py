"""P8-36: the 12000-outline figures of P8-34 pinned, the limits and literature of `untangles`, an unused import.

- Figures: the figures docs/ifc.md gives for the 12000 outlines of the P8-33 fuzz (seeds 331 to 333, 2000 each, and
  7001 to 7004 of its review, 1500 each) lived in the docs only; the slow test below recomputes them with the code under
  test: 1994 passed, every one clear for `untangles` (so every outline of seeds 331 to 333 that `_crossings` passes is
  clear, and the 71 run-back outlines of the P8-33 record, a subset of those, are clear whichever they were); 10006
  refused, 164 of them clear (151 at a spline segment, 13 at a straight pair); 68 passed with no proper crossing that
  200 blind moves seeded by the seed of the fuzz leave crossing (37 of seeds 331 to 333, 31 of 7001 to 7004); every
  outline with a proper crossing a crossing for `untangles`; and 1785 refused with no proper crossing (P8-41). It took
  about 21 minutes in the red CI run of P8-36 (51376379401), on the recursive solver that run replaced, and about 3 in
  its green run; its own time on the iterative solver was 2 min 40 s to 3 min 59 s (about 3 to 4 minutes) in runs
  51438183389, 51469601900 and 51548061270, read from the job log (the timestamps of its `unittest -v` line and the
  one before it, P8-45), within a whole IFC test step of the Linux ifc job of 10 min 28 s to 15 min 35 s on main (runs
  51438183389, 51469601900, 51548061270); the ifc job sets no timeout of its own (P8-43). So it runs on the Linux ifc job of CI (GITHUB_ACTIONS
  and RUNNER_OS Linux) and elsewhere only with BIM_IFC_SLOW=1. Two claims stay recorded measurements of the P8-34
  review: that the 164 were all refused before P8-33 too (the code before P8-33 is not kept in the tests) and that
  every outline of the 12000 a blind move clears is clear for `untangles` (the P8-34 review measured about 15 minutes
  for 200 blind moves on each of about 1500 refused outlines with no proper crossing; not re-measured on the 1785
  refused outlines with no proper crossing the slow test counts; the 300-outline fuzz of
  test_import_spline_join_followups10.py checks it with 50). A budget spent by `untangles` there fails the test as an
  assertion naming the outline (P8-41); any other ValueError is raised as it is (P8-43).
- `untangles`: its docstring cites the literature on weakly simple polygons and strip systems and says that its strand
  order formulation agrees with small moves of the vertices is checked by tests, not proved. Its solver, `_satisfiable`,
  recursed once per decision, so an outline needing more decisions than the recursion limit (about 1000) raised
  RecursionError: a comb of 30 teeth each folded back six times needs about 1800 (red run 51376379401 raised
  RecursionError). It is now iterative.
- The unused BENDS import of test_import_spline_join_followups10.py is gone; the docstring of
  test_import_spline_join_followups9.py says its straight pair sentence holds for its 400-outline fuzz.

Pure Python but for the IFC runtime loaded as the other spline join tests load it; the geometry kernel is not used.
"""
import ast
import os
from pathlib import Path
import random
import sys
import unittest

import crossing_oracle
from crossing_oracle import count, fewest, untangles
from test_import_spline_join_followups8 import sampled
from test_import_spline_join_followups9 import FORMS, STRAIGHT, random_line
from test_import_spline_trims import SplineTrims, expanded, homogeneous

ROOT = Path(__file__).resolve().parents[2]
HERE = Path(__file__).resolve().parent
SLOW = os.environ.get('BIM_IFC_SLOW') == '1' or (os.environ.get('GITHUB_ACTIONS') == 'true' and os.environ.get('RUNNER_OS') == 'Linux')
SEEDS = {331: 2000, 332: 2000, 333: 2000, 7001: 1500, 7002: 1500, 7003: 1500, 7004: 1500}


def folded_comb(teeth, folds):
    """A comb along h 0 whose every tooth, 1 m up, is drawn up and back down `folds` times, closed under it."""
    points = []
    for i in range(teeth):
        points.append((i, 0))
        for _ in range(folds):
            points += [(i, 1), (i, 0)]
    return points + [(teeth, 0), (teeth, -1), (0, -1)]


class SplineJoinFollowUps11(unittest.TestCase):
    maxDiff = None
    setUpClass = SplineTrims.__dict__['setUpClass']

    def crossings_of(self, form, line):
        part = self.ifc._spline_part((form[1], expanded(form), homogeneous(form)), form[3][0], form[3][-1])
        try:
            self.ifc._crossings([('spline', part), ('line', [(float(x), float(y), 0.0) for x, y in line])], lambda parts=1: None)
        except self.ifc.Unmappable as error:
            return error.detail
        return None

    def untangled(self, points, where, budget=10 ** 5):
        """`untangles(points)`, a budget it spends failing the test as an assertion naming `where` (P8-41)."""
        try:
            return untangles(points, budget=budget)
        except ValueError as error:
            if str(error) != crossing_oracle.BUDGET_SPENT:  # any other ValueError is no spent budget (P8-43)
                raise
            self.fail(f'untangles spent its budget of {budget} decisions on {where}: {error}')

    @unittest.skipUnless(SLOW, ('slow (about 3 to 4 minutes of its own on CI on the iterative solver, '
                                '21 on the recursive solver in the red run of P8-36): '
                                'runs on the Linux ifc job of CI, elsewhere with BIM_IFC_SLOW=1'))
    def test_the_12000_outlines_of_the_p8_33_fuzz(self):
        got, wrong = {}, []
        for seed, outlines in SEEDS.items():
            rng, tally = random.Random(seed), {'passed': 0, 'refused': 0, 'clear spline': 0, 'clear straight': 0, 'run back': 0,
                                               'refused, no proper crossing': 0}
            for index in range(outlines):
                name = rng.choice(sorted(FORMS))
                form, at = FORMS[name]
                line = random_line(rng, tuple(form[0][-1]))
                detail = self.crossings_of(form, line)
                points, flags = sampled(form, line, at)
                proper, clear = count(points, flags, spline_only=False) > 0, self.untangled(points, f'seed {seed}, outline {index}')
                if (proper and clear) or (detail is None and not clear):
                    wrong.append((seed, index, name, line, detail, proper, clear))
                if detail is None:
                    tally['passed'] += 1
                    tally['run back'] += not proper and bool(fewest(points, flags, 200, seed, spline_only=False))
                else:
                    tally['refused'] += 1
                    tally['refused, no proper crossing'] += not proper
                    if clear:
                        tally['clear straight' if STRAIGHT in detail else 'clear spline'] += 1
            got[seed] = tally
        self.assertEqual([], wrong)
        total = {key: sum(tally[key] for tally in got.values()) for key in got[331]}
        self.assertEqual({'passed': 1994, 'refused': 10006, 'clear spline': 151, 'clear straight': 13, 'run back': 68,
                          'refused, no proper crossing': 1785}, total, got)
        self.assertEqual(37, sum(got[seed]['run back'] for seed in (331, 332, 333)), got)
        self.assertEqual(31, sum(got[seed]['run back'] for seed in (7001, 7002, 7003, 7004)), got)

    def test_untangles_survives_a_long_fold(self):
        comb = folded_comb(30, 6)
        with self.assertRaises(ValueError) as caught:  # it needs more decisions than the recursion limit
            untangles(comb, budget=sys.getrecursionlimit())
        self.assertEqual(crossing_oracle.BUDGET_SPENT, str(caught.exception))  # no other ValueError (P8-45)
        self.assertTrue(untangles(comb))
        self.assertFalse(untangles(comb[:-1] + [(0.5, 2)]))  # closed across the teeth instead

    def test_untangles_cites_its_literature_and_limits(self):
        doc = ' '.join(untangles.__doc__.split())
        for words in ('Chang, Erickson and Xu', 'Akitaya, Aloupis, Erickson and Tóth', 'strip system', 'weakly simple',
                      'checked by tests, not proved'):
            self.assertIn(words, doc)
        doc = ' '.join(crossing_oracle._satisfiable.__doc__.split())
        self.assertIn('iterative', doc)

    def test_no_unused_imports_in_these_modules(self):
        for module in ('test_import_spline_join_followups10.py', 'test_import_spline_join_followups11.py'):
            tree = ast.parse((HERE / module).read_text(encoding='utf-8'))
            imported = {(alias.asname or alias.name).split('.')[0] for node in ast.walk(tree) if isinstance(node, (ast.Import, ast.ImportFrom)) for alias in node.names}
            used = {node.id for node in ast.walk(tree) if isinstance(node, ast.Name)}
            self.assertEqual(set(), imported - used, module)

    def test_the_followups9_docstring_bounds_its_straight_pair_sentence(self):
        text = (HERE / 'test_import_spline_join_followups9.py').read_text(encoding='utf-8')
        doc = ' '.join(ast.get_docstring(ast.parse(text)).split())
        self.assertIn('holds for its 400-outline fuzz', doc)
        self.assertIn('13 of the 12000', doc)
        self.assertIn('refused before P8-33', doc)

    def test_the_docs_say_so(self):
        text = (ROOT / 'docs/ifc.md').read_text(encoding='utf-8')
        section = ' '.join(text[text.index('### Trimmed B-spline curves, Bezier curves and crossing spline outlines (P8-21)'):text.index('## Schema validation of exported IFC')].split())
        for words in ('test_import_spline_join_followups11.py', 'BIM_IFC_SLOW=1', 'Linux ifc job',
                      'every outline of seeds 331 to 333 that `_crossings` passes is clear', 'recorded measurement',
                      'checked by tests, not proved', 'strip system', 'iterative'):
            self.assertTrue(words in section, f'docs/ifc.md import section lacks {words!r}')


del SplineTrims  # only its helpers are used here: its tests run in their own module


if __name__ == '__main__':
    unittest.main()
