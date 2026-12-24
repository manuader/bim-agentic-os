"""P8-43: an unsatisfiable CNF that backtracks pinned, the runtime and 15-minute wording of the slow test, the budget
message matched, the 1785 count's scope stated.

- Backtrack: the pins of test_import_spline_join_followups12.py end in True, or in False with no backtrack, so a solver
  whose backtrack branch kept the second value of a decision as not set (`stack.append((var, mark, False))` after
  `assign(-var)`) went unpinned: it takes that value again and again until its budget is spent. A fixed unsatisfiable
  CNF of five variables whose search backtracks to the second value of variable 1 is now refused at exactly 5
  decisions and spends its budget at 4; that solver, built by the test from the source of `crossing_oracle.py`, spends
  any budget there (5 and 10000 are checked).
- Runtime: the slow test of followups11 was said to take about 3 to 21 minutes on CI; the 21 were measured in the red
  run of P8-36 (51376379401) on the recursive solver it replaced. Its docstring, skip reason and docs/ifc.md now say so
  and give the CI times of the iterative solver: the whole IFC test step of the Linux ifc job, this test with it, took
  10 min 28 s to 15 min 35 s on main (runs 51438183389, 51469601900, 51548061270), 9 min 18 s before this test
  (51304958314). The ifc job sets no timeout of its own. The slow test's own time is not in these figures: CI logs were
  not read.
- 15 minutes: the claim that 200 blind moves on each refused outline with no proper crossing take about 15 minutes is
  worded as what it is, the P8-34 review's measurement on about 1500 such outlines, not re-measured on the 1785.
- Budget: `untangled` of followups11 reported any ValueError of `untangles` as a spent budget; only the message
  `crossing_oracle.BUDGET_SPENT` is reported so now, any other ValueError raised on.
- Count: the 1785 refused outlines with no proper crossing are checked by the slow test only (the Linux ifc job of CI, or
  BIM_IFC_SLOW=1); docs/ifc.md says so.

Pure Python but for the modules test_import_spline_join_followups11.py imports; the geometry kernel is not used.
"""
import ast
from pathlib import Path
import unittest
from unittest import mock

import crossing_oracle
import test_import_spline_join_followups11 as followups11
from test_import_spline_join_followups11 import folded_comb
from test_import_spline_join_followups12 import section, slow_test

HERE = Path(__file__).resolve().parent
# 1 then 2 are taken, then both values of 3 fail (4 and not 4); the second value of 2 fails at once (5 and not 5), so the
# search goes back to the second value of 1, takes 2 and 3 again, fails the same way, and has nothing left: 5 decisions.
CNF = [[-1, -3, 4], [-1, -3, -4], [-1, 3, 4], [-1, 3, -4], [1, -3, 4], [1, -3, -4], [1, 3, 4], [1, 3, -4], [2, 5], [2, -5]]
KEPT = '                    if assign(-var):\n                        stack.append((var, mark, True))'
DROPPED = '                    if assign(-var):\n                        stack.append((var, mark, False))'


def cnf():
    return [list(c) for c in CNF]


def words(text):
    return ' '.join(text.split())


class SplineJoinFollowUps13(unittest.TestCase):
    maxDiff = None

    def test_an_unsatisfiable_cnf_that_backtracks_is_refused_in_exactly_5_decisions(self):
        self.assertFalse(crossing_oracle._satisfiable(cnf(), 5, 5))
        with self.assertRaises(ValueError):
            crossing_oracle._satisfiable(cnf(), 5, 4)

    def test_the_pin_refuses_a_solver_that_drops_the_second_value_on_a_backtrack(self):
        source = Path(crossing_oracle.__file__).read_text(encoding='utf-8')
        self.assertEqual(1, source.count(KEPT), 'the backtrack no longer keeps the second value as this test expects')
        dropping = {'__name__': 'crossing_oracle_dropping'}
        exec(compile(source.replace(KEPT, DROPPED), 'crossing_oracle_dropping', 'exec'), dropping)  # noqa: S102
        for budget in (5, 10 ** 4):
            with self.assertRaises(ValueError):
                dropping['_satisfiable'](cnf(), 5, budget)

    def test_untangled_raises_on_a_value_error_that_is_not_a_spent_budget(self):
        case = followups11.SplineJoinFollowUps11('test_untangles_survives_a_long_fold')
        for message in ('math domain error', 'budget spent', 'untangles: budget spent, and more'):
            with mock.patch.object(followups11, 'untangles', side_effect=ValueError(message)):
                with self.assertRaises(ValueError) as caught:
                    case.untangled(folded_comb(3, 2), 'seed 331, outline 7')
            self.assertEqual(message, str(caught.exception))

    def test_untangled_reports_a_spent_budget_as_an_assertion(self):
        self.assertEqual('untangles: budget spent', crossing_oracle.BUDGET_SPENT)
        case = followups11.SplineJoinFollowUps11('test_untangles_survives_a_long_fold')
        with mock.patch.object(followups11, 'untangles', side_effect=ValueError(crossing_oracle.BUDGET_SPENT)):
            with self.assertRaises(AssertionError) as caught:
                case.untangled(folded_comb(3, 2), 'seed 331, outline 7')
        self.assertIn('seed 331, outline 7', str(caught.exception))
        with self.assertRaises(AssertionError):  # the real solver, its real message
            case.untangled(folded_comb(30, 6), 'seed 331, outline 7', budget=10)

    def test_the_runtime_says_where_the_21_minutes_were_measured(self):
        decorator = next(node for node in slow_test().decorator_list if isinstance(node, ast.Call))
        reason = decorator.args[1].value
        self.assertIn('21 on the recursive solver in the red run of P8-36', reason)
        self.assertNotIn('about 3 to 21 minutes on CI', reason)
        for text in (words(followups11.__doc__), section()):
            for phrase in ('about 21 minutes in the red CI run of P8-36 (51376379401), on the recursive solver',
                           '10 min 28 s to 15 min 35 s on main (runs 51438183389, 51469601900, 51548061270)',
                           '9 min 18 s before this test (51304958314)', 'the ifc job sets no timeout'):
                self.assertIn(phrase, text)
            self.assertNotIn('about 3 to 21 minutes on CI', text)

    def test_the_15_minutes_are_the_p8_34_review_measurement(self):
        for text in (words(followups11.__doc__), section()):
            self.assertIn('the P8-34 review measured about 15 minutes for 200 blind moves on each of about 1500', text)
            self.assertIn('not re-measured on the 1785 refused outlines with no proper crossing', text)
            self.assertNotIn('take about 15 minutes', text)
            self.assertNotIn('the P8-34 review said about 1500', text)
            self.assertNotIn('the P8-34 review said on about 1500', text)

    def test_the_docs_say_the_1785_are_checked_by_the_slow_test_only(self):
        text = section()
        self.assertIn('the 1785 are checked by the slow test only, so only on the Linux ifc job of CI or with BIM_IFC_SLOW=1', text)
        self.assertIn('test_import_spline_join_followups13.py', text)
        self.assertIn('refused at exactly 5 decisions', text)


if __name__ == '__main__':
    unittest.main()
