"""P8-45: the slow test's own CI time read from the job log, the budget message matched in the pins, a mutant read as a
failure, a weak runtime check of followups12 gone.

- Runtime: the slow test of test_import_spline_join_followups11.py was given only whole IFC test step times on the
  iterative solver, set against the step before that test (9 min 18 s, 51304958314), which read as its own cost. Its
  own time, read from the timestamps of the `unittest -v` lines of the Linux ifc job log (the line before it ends at its
  start, its own line at its end), was 2 min 40 s, 3 min 59 s and 3 min 59 s in runs 51438183389, 51469601900 and
  51548061270 (jobs 158978501652, 159080796338, 159313002964): about 3 to 4 minutes. Its docstring, skip reason and
  docs/ifc.md say so; the comparison with the step before it is gone.
- Budget: the budget-4 case of the unsatisfiable CNF of followups13, the 1799 and 6 cases of followups12, the long fold
  of followups11 and the two mutant runs checked only that a ValueError was raised, so any ValueError passed them; they
  now check that its message equals `crossing_oracle.BUDGET_SPENT`. Planted here: each, run with the solver's budget
  message replaced by an unrelated one, fails.
- Failure: under the mutant whose backtrack keeps the second value of a decision as not set (`second=False`, the mutant
  of followups13) the 5-decision pin of followups13 raised the solver's ValueError uncaught, an error; it now fails
  with an assertion naming the spent budget. Planted here.
- followups12: its check that the skip reason says 'minutes on CI' only repeated a word; it is gone, its comment
  points at followups13 and this module.

Pure Python but for the modules test_import_spline_join_followups11.py imports; the geometry kernel is not used.
"""
import ast
from pathlib import Path
import unittest
from unittest import mock

import crossing_oracle
import test_import_spline_join_followups11 as followups11
import test_import_spline_join_followups12 as followups12
import test_import_spline_join_followups13 as followups13
from test_import_spline_join_followups12 import section, slow_test

HERE = Path(__file__).resolve().parent
OWN = ('2 min 40 s to 3 min 59 s (about 3 to 4 minutes) in runs 51438183389, 51469601900 and 51548061270, '
       'read from the job log')
OTHER = 'math domain error'


def words(text):
    return ' '.join(text.split())


def disguised(solve):
    """`solve`, its budget message replaced by an unrelated ValueError."""
    def wrapped(*args, **kwargs):
        try:
            return solve(*args, **kwargs)
        except ValueError as error:
            if str(error) == crossing_oracle.BUDGET_SPENT:
                raise ValueError(OTHER) from None
            raise
    return wrapped


def outcome(case):
    result = unittest.TestResult()
    case.run(result)
    return result


class SplineJoinFollowUps14(unittest.TestCase):
    maxDiff = None

    def assert_fails(self, case, *named):
        result = outcome(case)
        self.assertEqual([], [text for _, text in result.errors], case.id())
        self.assertEqual(1, len(result.failures), f'{case.id()} passed')
        for text in named:
            self.assertIn(text, result.failures[0][1], case.id())

    def test_the_slow_test_states_its_own_ci_time(self):
        decorator = next(node for node in slow_test().decorator_list if isinstance(node, ast.Call))
        reason = decorator.args[1].value
        self.assertIn('about 3 to 4 minutes of its own on CI on the iterative solver', reason)
        self.assertNotIn('IFC test step', reason)
        for text in (words(followups11.__doc__), section()):
            self.assertIn(f'its own time on the iterative solver was {OWN}', text)
            self.assertNotIn('9 min 18 s', text)
            self.assertNotIn('before this test', text)
        self.assertNotIn('before this test', words(followups13.__doc__))

    def test_the_budget_pins_refuse_an_unrelated_value_error(self):
        pins = [followups11.SplineJoinFollowUps11('test_untangles_survives_a_long_fold'),
                followups12.SplineJoinFollowUps12('test_the_long_fold_takes_exactly_1800_decisions'),
                followups12.SplineJoinFollowUps12('test_a_fixed_cnf_takes_exactly_7_decisions'),
                followups13.SplineJoinFollowUps13(
                    'test_an_unsatisfiable_cnf_that_backtracks_is_refused_in_exactly_5_decisions')]
        for case in pins:
            result = outcome(case)  # green on the real solver
            self.assertEqual([], result.failures + result.errors, case.id())
            with mock.patch.object(crossing_oracle, '_satisfiable', disguised(crossing_oracle._satisfiable)):
                self.assert_fails(case, OTHER)

    def test_the_mutant_runs_refuse_an_unrelated_value_error(self):
        for module, kind, name in (
                (followups12, 'SplineJoinFollowUps12', 'test_the_pin_refuses_a_solver_that_retries_a_second_value'),
                (followups13, 'SplineJoinFollowUps13',
                 'test_the_pin_refuses_a_solver_that_drops_the_second_value_on_a_backtrack')):
            case = getattr(module, kind)(name)  # by name, not the first match of dir() (P8-48)
            result = outcome(case)
            self.assertEqual([], result.failures + result.errors, case.id())
            real = followups12.mutant

            def mutant(*args, real=real):
                built = real(*args)
                return dict(built, _satisfiable=disguised(built['_satisfiable']))

            with mock.patch.object(module, 'mutant', mutant):
                self.assert_fails(case, OTHER)

    def test_the_5_decision_pin_fails_under_the_dropping_mutant(self):
        dropping = followups12.mutant(followups13.KEPT, followups13.DROPPED, 'crossing_oracle_dropping')
        case = followups13.SplineJoinFollowUps13(
            'test_an_unsatisfiable_cnf_that_backtracks_is_refused_in_exactly_5_decisions')
        with mock.patch.object(crossing_oracle, '_satisfiable', dropping['_satisfiable']):
            self.assert_fails(case, 'spent its budget of 5 decisions', crossing_oracle.BUDGET_SPENT)

    def test_followups12_no_longer_checks_minutes_on_ci(self):
        text = (HERE / 'test_import_spline_join_followups12.py').read_text(encoding='utf-8')
        node = next(n for n in ast.walk(ast.parse(text))
                    if isinstance(n, ast.FunctionDef) and n.name == 'test_the_slow_test_states_its_runtime_on_ci')
        body = ast.get_source_segment(text, node)
        self.assertNotIn("'minutes on CI'", body)
        self.assertIn('test_import_spline_join_followups13.py', body)
        self.assertIn('test_import_spline_join_followups14.py', body)

    def test_the_docs_say_so(self):
        text = section()
        self.assertIn('test_import_spline_join_followups14.py', text)
        self.assertIn('equals `crossing_oracle.BUDGET_SPENT`', text)
        self.assertNotIn('as CI logs were not read', text)


if __name__ == '__main__':
    unittest.main()
