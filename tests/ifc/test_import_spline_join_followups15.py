"""P8-48: the mutant helper's check kept under python -O, the run ids of the slow test's CI times listed once, a long
docstring line wrapped, the test classes of followups14 found by name.

- Mutant: `mutant` of test_import_spline_join_followups12.py checked that the text it replaces occurs once in
  `crossing_oracle.py` with a bare assert, which python -O drops, so a mutant whose replaced text is missing ran as the
  real solver and its pin passed. It now raises AssertionError itself, so a TestCase records a failure. Planted here:
  the pin of followups12, its replaced text missing, fails also with followups12 compiled as python -O compiles it.
- Run ids: the docstring of test_import_spline_join_followups11.py and its paragraph of docs/ifc.md gave runs
  51438183389, 51469601900 and 51548061270 twice, once for the slow test's own time and once for the IFC test step; the
  step's times now say "in the same runs".
- Wrap: line 14 of that docstring ran to 143 columns; its lines are now at most 120.
- Classes: followups14 took the test class of followups12 and followups13 as the first name of the module starting
  with `SplineJoinFollowUps`, so a class of that prefix imported there would have been taken instead; it now names
  them. Planted here: with `SplineJoinFollowUps11` set on followups12 and followups13 (P8-50), its mutant run test
  still passes.

Pure Python but for the modules test_import_spline_join_followups11.py imports; the geometry kernel is not used.
"""
import ast
from pathlib import Path
import unittest
from unittest import mock

import test_import_spline_join_followups11 as followups11
import test_import_spline_join_followups12 as followups12
import test_import_spline_join_followups13 as followups13
import test_import_spline_join_followups14 as followups14
from test_import_spline_join_followups12 import section

HERE = Path(__file__).resolve().parent
RUNS = ('51438183389', '51469601900', '51548061270')
MISSING = '            this text is not in crossing_oracle.py\n'
PIN = 'test_the_pin_refuses_a_solver_that_retries_a_second_value'


def words(text):
    return ' '.join(text.split())


def optimized_followups12():
    """The names of test_import_spline_join_followups12.py compiled as python -O compiles it (asserts dropped)."""
    path = HERE / 'test_import_spline_join_followups12.py'
    built = {'__name__': 'followups12_optimized', '__file__': str(path)}
    exec(compile(path.read_text(encoding='utf-8'), str(path), 'exec', optimize=1), built)  # noqa: S102
    return built


def outcome(case):
    result = unittest.TestResult()
    case.run(result)
    return result


def paragraph():
    """The paragraph of docs/ifc.md on test_import_spline_join_followups11.py."""
    text = section()
    start = text.index('`tests/ifc/test_import_spline_join_followups11.py` (P8-36)')
    return text[start:text.index('`tests/ifc/test_import_spline_join_followups12.py` (P8-41)')]


class SplineJoinFollowUps15(unittest.TestCase):
    maxDiff = None

    def test_mutant_refuses_a_missing_text_under_python_o(self):
        for name, built in (('followups12', vars(followups12)), ('followups12 under -O', optimized_followups12())):
            with self.assertRaises(AssertionError, msg=name) as caught:
                built['mutant'](MISSING, 'pass\n', 'crossing_oracle_missing')
            self.assertIn('crossing_oracle_missing', str(caught.exception), name)
            built['mutant'](followups12.KEPT, followups12.RETRIED, 'crossing_oracle_retrying')  # the real text is found

    def test_a_pin_whose_replaced_text_is_missing_fails(self):
        optimized = optimized_followups12()
        for name, module in (('followups12', followups12), ('followups12 under -O', None)):
            if module is None:
                case, patch = optimized['SplineJoinFollowUps12'](PIN), mock.patch.dict(optimized, KEPT=MISSING)
            else:
                case, patch = module.SplineJoinFollowUps12(PIN), mock.patch.object(module, 'KEPT', MISSING)
            result = outcome(case)  # green with the real text
            self.assertEqual([], result.failures + result.errors, name)
            with patch:
                result = outcome(case)
            self.assertEqual([], [text for _, text in result.errors], name)
            self.assertEqual(1, len(result.failures), f'{name}: passed with the replaced text missing')
            self.assertIn('crossing_oracle_retrying', result.failures[0][1], name)

    def test_mutant_has_no_bare_assert(self):
        text = (HERE / 'test_import_spline_join_followups12.py').read_text(encoding='utf-8')
        node = next(n for n in ast.walk(ast.parse(text)) if isinstance(n, ast.FunctionDef) and n.name == 'mutant')
        self.assertEqual([], [ast.unparse(n) for n in ast.walk(node) if isinstance(n, ast.Assert)])

    def test_the_run_ids_are_listed_once(self):
        for where, text in (('followups11 docstring', words(followups11.__doc__)), ('docs/ifc.md', paragraph())):
            for run in RUNS:
                self.assertEqual(1, text.count(run), f'{where}: run {run}')
            self.assertIn('10 min 28 s to 15 min 35 s on main in the same runs', text, where)

    def test_the_followups11_docstring_wraps_at_120_columns(self):
        text = (HERE / 'test_import_spline_join_followups11.py').read_text(encoding='utf-8')
        doc = ast.parse(text).body[0]
        lines = text.splitlines()[doc.lineno - 1:doc.end_lineno]
        self.assertEqual([], [(doc.lineno + i, len(line)) for i, line in enumerate(lines) if len(line) > 120])

    def test_followups14_finds_the_test_classes_by_name(self):
        case = followups14.SplineJoinFollowUps14('test_the_mutant_runs_refuse_an_unrelated_value_error')
        result = outcome(case)
        self.assertEqual([], result.failures + result.errors)
        # a class of the prefix imported into followups12 and followups13, first in dir(), is not taken for their test
        # classes (followups12 too since P8-50)
        decoy = followups11.SplineJoinFollowUps11
        with mock.patch.object(followups12, 'SplineJoinFollowUps11', decoy, create=True), \
                mock.patch.object(followups13, 'SplineJoinFollowUps11', decoy, create=True):
            result = outcome(case)
        self.assertEqual([], result.failures + result.errors)
        text = (HERE / 'test_import_spline_join_followups14.py').read_text(encoding='utf-8')
        node = next(n for n in ast.walk(ast.parse(text)) if isinstance(n, ast.FunctionDef)
                    and n.name == 'test_the_mutant_runs_refuse_an_unrelated_value_error')
        calls = {ast.unparse(n.func) for n in ast.walk(node) if isinstance(n, ast.Call)}
        self.assertNotIn('dir', calls)

    def test_the_docs_say_so(self):
        text = section()
        for phrase in ('test_import_spline_join_followups15.py', 'python -O', 'in the same runs', 'by name'):
            self.assertIn(phrase, text)


if __name__ == '__main__':
    unittest.main()
