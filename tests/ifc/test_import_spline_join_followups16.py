"""P8-50: the long lines P8-48 added wrapped, the decoy class planted on followups12 too, each green baseline run once,
the run ids of the slow test's CI times left to followups11.

- Wrap: P8-48 added line 94 of test_import_spline_join_followups14.py at 132 columns and line 6 of the docstring of
  test_import_spline_join_followups15.py at 121; the lines P8-48 added to the spline join tests are now at most 120
  (the prose paragraphs of docs/ifc.md are one line each and not counted).
- Decoy: the plant of followups15 set a `SplineJoinFollowUps11` class on followups13 only, so a lookup of the first
  name of followups12 starting with `SplineJoinFollowUps` went untested there; it now sets one on followups12 too, and
  followups14 still runs `SplineJoinFollowUps12` and `SplineJoinFollowUps13`. Checked here: under that plant a lookup
  by the first match of dir() takes the decoy of followups12, so the plant is not vacuous.
- Baseline: `test_a_pin_whose_replaced_text_is_missing_fails` of followups15 and the baselines of followups14 ran a
  case twice, `outcome(case).failures + outcome(case).errors`; each now runs it once and reads both lists of the one
  result.
- Run ids: the docstring of test_import_spline_join_followups13.py listed runs 51438183389, 51469601900 and
  51548061270 a second time for the IFC test step; it now points at test_import_spline_join_followups11.py, which
  lists them once.

Pure Python but for the modules test_import_spline_join_followups11.py imports; the geometry kernel is not used.
"""
import ast
from pathlib import Path
import re
import unittest
from unittest import mock

import test_import_spline_join_followups11 as followups11
import test_import_spline_join_followups12 as followups12
import test_import_spline_join_followups13 as followups13
import test_import_spline_join_followups14 as followups14

HERE = Path(__file__).resolve().parent
DOCS = HERE.parent.parent / 'docs' / 'ifc.md'
RUNS = ('51438183389', '51469601900', '51548061270')
# The code P8-48 added or changed: whole modules, or one function of a module (None: its docstring).
# Not listed: the line of followups14 `test_the_budget_pins_refuse_an_unrelated_value_error` that P8-50 edited
# (line 86, the `followups13.SplineJoinFollowUps13(` pin); followups17 checks it with followups14 whole (P8-52, P8-54).
ADDED = (('test_import_spline_join_followups15.py', '*'),
         ('test_import_spline_join_followups16.py', '*'),
         ('test_import_spline_join_followups14.py', 'test_the_mutant_runs_refuse_an_unrelated_value_error'),
         ('test_import_spline_join_followups13.py', 'test_the_runtime_says_where_the_21_minutes_were_measured'),
         ('test_import_spline_join_followups12.py', 'mutant'),
         ('test_import_spline_join_followups11.py', None))
SIMPLE = (ast.Expr, ast.Assign, ast.AugAssign, ast.AnnAssign, ast.Return)


def words(text):
    return ' '.join(text.split())


def source(name):
    return (HERE / name).read_text(encoding='utf-8')


def function(name, text):
    return next(n for n in ast.walk(ast.parse(text)) if isinstance(n, ast.FunctionDef) and n.name == name)


def docs_text():
    return DOCS.read_text(encoding='utf-8')


def paragraph(name, text):
    """The one paragraph of the docs `text` that starts with tests/ifc/`name` (P8-52); any blank line, also one
    holding spaces, ends a paragraph, and CRLF is read as LF (P8-54)."""
    blocks = re.split(r'\n[ \t]*\n', text.replace('\r\n', '\n'))
    found = [block.strip() for block in blocks if block.strip().startswith(f'`tests/ifc/{name}`')]
    if len(found) != 1:
        raise AssertionError(f'{len(found)} paragraphs of docs/ifc.md start with tests/ifc/{name}')
    return ' '.join(found[0].split())


def outcome(case):
    result = unittest.TestResult()
    case.run(result)
    return result


class SplineJoinFollowUps16(unittest.TestCase):
    maxDiff = None

    def test_the_lines_p8_48_added_wrap_at_120_columns(self):
        wide = []
        for name, part in ADDED:
            text = source(name)
            lines = text.splitlines()
            if part == '*':
                first, last = 1, len(lines)
            else:
                node = ast.parse(text).body[0] if part is None else function(part, text)
                first, last = node.lineno, node.end_lineno
            wide += [(name, n, len(lines[n - 1])) for n in range(first, last + 1) if len(lines[n - 1]) > 120]
        self.assertEqual([], wide)

    def test_the_decoy_class_is_planted_on_followups12_too(self):
        node = function('test_followups14_finds_the_test_classes_by_name',
                        source('test_import_spline_join_followups15.py'))
        planted = {ast.unparse(n.args[0]) for n in ast.walk(node) if isinstance(n, ast.Call)
                   and ast.unparse(n.func) == 'mock.patch.object' and len(n.args) > 1
                   and isinstance(n.args[1], ast.Constant) and n.args[1].value == 'SplineJoinFollowUps11'}
        self.assertEqual({'followups12', 'followups13'}, planted)

    def test_followups14_runs_the_right_classes_under_the_decoy(self):
        decoy = followups11.SplineJoinFollowUps11
        plants = [mock.patch.object(m, 'SplineJoinFollowUps11', decoy, create=True) for m in (followups12, followups13)]
        case = followups14.SplineJoinFollowUps14('test_the_mutant_runs_refuse_an_unrelated_value_error')
        with plants[0], plants[1]:
            # not vacuous: the first match of dir() is the decoy on both modules
            for module in (followups12, followups13):
                first = [n for n in dir(module) if n.startswith('SplineJoinFollowUps')][0]
                self.assertIs(decoy, getattr(module, first), module.__name__)
            result = outcome(case)
        self.assertEqual([], result.failures + result.errors)
        self.assertEqual(1, result.testsRun)

    def test_each_case_is_run_once_per_statement(self):
        twice = []
        for path in sorted(HERE.glob('test_import_spline_join*.py')):
            for node in ast.walk(ast.parse(path.read_text(encoding='utf-8'))):
                if isinstance(node, SIMPLE):
                    calls = [n for n in ast.walk(node) if isinstance(n, ast.Call) and ast.unparse(n.func) == 'outcome']
                    if len(calls) > 1:
                        twice.append((path.name, node.lineno))
        self.assertEqual([], twice)
        for number, part in ((15, 'test_a_pin_whose_replaced_text_is_missing_fails'),
                             (14, 'test_the_budget_pins_refuse_an_unrelated_value_error'),
                             (14, 'test_the_mutant_runs_refuse_an_unrelated_value_error')):
            body = ast.unparse(function(part, source(f'test_import_spline_join_followups{number}.py')))
            self.assertNotIn('outcome(case).failures + outcome(case).errors', body, part)
            self.assertIn('result.failures + result.errors', body, part)

    def test_the_followups13_docstring_leaves_the_run_ids_to_followups11(self):
        doc = words(followups13.__doc__)
        self.assertEqual([], [run for run in RUNS if run in doc])
        listed = '10 min 28 s to 15 min 35 s on main in the runs that test_import_spline_join_followups11.py lists'
        self.assertIn(listed, doc)
        for run in RUNS:
            self.assertEqual(1, words(followups11.__doc__).count(run), run)

    def test_the_docs_say_so(self):
        text = paragraph('test_import_spline_join_followups16.py', docs_text())  # its own paragraph only (P8-52)
        for phrase in ('test_import_spline_join_followups16.py', 'at most 120 columns', 'on followups12 too',
                       'runs each case once'):
            self.assertIn(phrase, text)


if __name__ == '__main__':
    unittest.main()
