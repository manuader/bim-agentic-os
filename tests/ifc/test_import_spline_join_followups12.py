"""P8-41: the decisions of the `untangles` solver pinned, the refused outlines with no proper crossing counted, the slow
test's runtime and budget failure, Tóth spelled with its accent.

- Decisions: the solver of `untangles`, `_satisfiable`, was pinned only by its answers, so a solver that tried a second
  value it had already tried (an open decision kept as if its second value were not set, `second=False`) gave the same
  answers and only spent more decisions. The comb of 30 teeth each folded back six times is now judged at exactly 1800
  decisions and refused at 1799, and a fixed CNF of five variables, whose search takes one value that fails at once,
  then backtracks across it, at exactly 7 and refused at 6. That solver spends 8 there: the test builds it from the
  source of `crossing_oracle.py` and checks that the pin refuses it.
- Count: docs/ifc.md and the docstring of test_import_spline_join_followups11.py spoke of the about 1500 crossings with
  no proper crossing on which 200 blind moves take about 15 minutes; they are the outlines `_crossings` refuses with no
  proper crossing, 1785 of the 12000, now counted by the slow test of followups11 (with the fast `count`, so that slow
  test takes no longer); the 15 minutes stay a recorded measurement.
- Runtime: the slow test took about 3 minutes in the green CI run of P8-36 and about 21 in its red one; its docstring,
  its skip reason and docs/ifc.md say about 3 to 21 minutes on CI.
- Budget: a ValueError of `untangles` spending its budget in the slow test raised as an error with no outline named; it
  now fails the test as an assertion naming the seed and the index of the outline.
- Tóth: Akitaya, Aloupis, Erickson and Tóth is spelled with its accent in `untangles` and docs/ifc.md.

Red run 51478271142 failed the wording, budget and Tóth checks here (the decision pins passed: the solver was right).

Pure Python but for the modules test_import_spline_join_followups11.py imports; the geometry kernel is not used.
"""
import ast
from pathlib import Path
import unittest

import crossing_oracle
from crossing_oracle import untangles
import test_import_spline_join_followups11 as followups11
from test_import_spline_join_followups11 import folded_comb

ROOT = Path(__file__).resolve().parents[2]
HERE = Path(__file__).resolve().parent
# Variable 1 is taken first, then 2, whose first value fails at once (2 needs both 5 and not 5), so its second is taken;
# with 1, both values of 3 fail (4 and not 4), so the search goes back across 2 to the second value of 1: 7 decisions.
CNF = [[-2, 5], [-2, -5], [-1, -3, 4], [-1, -3, -4], [-1, 3, 4], [-1, 3, -4]]
KEPT = '            if assign(-open_):\n                stack.append((open_, mark, True))'
RETRIED = '            if assign(-open_):\n                stack.append((open_, mark, False))'


def section():
    text = (ROOT / 'docs/ifc.md').read_text(encoding='utf-8')
    start = text.index('### Trimmed B-spline curves, Bezier curves and crossing spline outlines (P8-21)')
    return ' '.join(text[start:text.index('## Schema validation of exported IFC')].split())


def mutant(kept, changed, name):
    """The names of `crossing_oracle.py` built from its source with `kept` (found once) replaced by `changed`."""
    source = Path(crossing_oracle.__file__).read_text(encoding='utf-8')
    if source.count(kept) != 1:  # raised, not asserted, so python -O keeps the check (P8-48)
        raise AssertionError(f'{name}: the solver no longer reads as this test expects')
    built = {'__name__': name}
    exec(compile(source.replace(kept, changed), name, 'exec'), built)  # noqa: S102
    return built


def spends_budget(case, solve, *args):
    """`solve(*args)` raises the ValueError of a spent budget, its message `crossing_oracle.BUDGET_SPENT` (P8-45)."""
    with case.assertRaises(ValueError) as caught:
        solve(*args)
    case.assertEqual(crossing_oracle.BUDGET_SPENT, str(caught.exception))


def slow_test():
    tree = ast.parse((HERE / 'test_import_spline_join_followups11.py').read_text(encoding='utf-8'))
    return next(node for node in ast.walk(tree) if isinstance(node, ast.FunctionDef) and node.name == 'test_the_12000_outlines_of_the_p8_33_fuzz')


class SplineJoinFollowUps12(unittest.TestCase):
    maxDiff = None

    def test_the_long_fold_takes_exactly_1800_decisions(self):
        comb = folded_comb(30, 6)
        self.assertTrue(untangles(comb, budget=1800))
        spends_budget(self, untangles, comb, 1799)

    def test_a_fixed_cnf_takes_exactly_7_decisions(self):
        self.assertTrue(crossing_oracle._satisfiable([list(c) for c in CNF], 5, 7))
        spends_budget(self, crossing_oracle._satisfiable, [list(c) for c in CNF], 5, 6)
        self.assertFalse(crossing_oracle._satisfiable([list(c) for c in CNF] + [[1], [2, 3]], 5, 7))

    def test_the_pin_refuses_a_solver_that_retries_a_second_value(self):
        retrying = mutant(KEPT, RETRIED, 'crossing_oracle_retrying')
        self.assertTrue(retrying['_satisfiable']([list(c) for c in CNF], 5, 8))  # the same answer, one decision more
        spends_budget(self, retrying['_satisfiable'], [list(c) for c in CNF], 5, 7)

    def test_a_spent_budget_fails_the_slow_test_as_an_assertion(self):
        case = followups11.SplineJoinFollowUps11('test_untangles_survives_a_long_fold')
        with self.assertRaises(AssertionError) as caught:
            case.untangled(folded_comb(30, 6), 'seed 331, outline 7', budget=10)
        self.assertIn('seed 331, outline 7', str(caught.exception))
        self.assertIn('budget', str(caught.exception))
        self.assertTrue(case.untangled(folded_comb(3, 2), 'a small fold'))
        calls = {ast.unparse(node.func) for node in ast.walk(slow_test()) if isinstance(node, ast.Call)}
        self.assertIn('self.untangled', calls)
        self.assertNotIn('untangles', calls)

    def test_the_slow_test_counts_the_refused_outlines_with_no_proper_crossing(self):
        self.assertIn("'refused, no proper crossing': 1785", ast.unparse(slow_test()))
        doc = ' '.join(followups11.__doc__.split())
        for text in (doc, section()):
            self.assertIn('the 1785 refused outlines with no proper crossing', text)
            self.assertNotIn('about 1500 crossing', text)

    def test_the_slow_test_states_its_runtime_on_ci(self):
        # The skip reason is checked by test_import_spline_join_followups13.py (where the 21 minutes were measured) and
        # test_import_spline_join_followups14.py (the slow test's own time on CI, read from the job log).
        for text in (' '.join(followups11.__doc__.split()), section()):
            self.assertIn('about 21 minutes in the red CI run of P8-36', text)
            self.assertNotIn('takes about 3 minutes', text)

    def test_toth_is_spelled_with_its_accent(self):
        texts = {'untangles': ' '.join(untangles.__doc__.split()), 'docs/ifc.md': section()}
        for name in sorted(HERE.glob('test_import_spline_*.py')) + [HERE / 'crossing_oracle.py']:
            if name.name != Path(__file__).name:  # this module names the spelling it refuses
                texts[name.name] = name.read_text(encoding='utf-8')
        for where in ('untangles', 'docs/ifc.md'):
            self.assertIn('Akitaya, Aloupis, Erickson and Tóth', texts[where], where)
        for where, text in texts.items():
            self.assertNotIn('Toth', text, where)

    def test_the_docs_say_so(self):
        for words in ('test_import_spline_join_followups12.py', 'exactly 1800 decisions', 'exactly 7',
                      'a second value it had already tried'):
            self.assertIn(words, section())


if __name__ == '__main__':
    unittest.main()
