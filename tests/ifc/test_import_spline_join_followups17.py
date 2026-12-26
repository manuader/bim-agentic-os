"""P8-52: the run-once check over the statements of a test, the line of the budget pins P8-50 left long, the docs
phrases of followups16 read in its own paragraph, the older long lines of followups13 and followups14 wrapped.

- Run once: the check of test_import_spline_join_followups16.py looked for two `outcome` calls in one simple statement
  only, so a test that ran the same case in two statements (`failures = outcome(case).failures` then
  `errors = outcome(case).errors`) or twice in the header of an if, with or assert went unseen. The check here reads
  every `outcome` call of each function of the spline join tests: the same case (the source text of its argument) run
  twice under the same with statements fails. Planted here: two statements, an if header, a with header and an assert,
  each missed by the check of followups16 and caught here. What it does not see: a case run through another helper
  (`assert_fails` of followups14 calls `outcome` in its own function, so `assert_fails(case)` then `outcome(case)` in
  one test is not caught), a case run by `case.run` directly, and a name bound to another case between two calls,
  which it reports as the same case. A case run once before a with statement and once inside it (the green baseline,
  then the plant) is two runs under different conditions and is allowed.
- Wrap: line 85 of test_import_spline_join_followups14.py, in `test_the_budget_pins_refuse_an_unrelated_value_error`
  and edited by P8-50, ran to 129 columns; it is wrapped, and so are lines 20, 36, 38 and 107 of followups13 and lines
  34, 111 and 117 of followups14. The width check here covers followups13 to followups17 whole (since P8-54
  followups13 and every later module), each line at most 120 columns; the older spline join modules (OLDER) are not
  counted.
- Docs: `test_the_docs_say_so` of followups16 looked for its phrases in the whole import section of docs/ifc.md; it
  now reads only the paragraph on followups16. Planted here: a phrase moved from that paragraph to the one on
  followups15 fails it, while the whole section still holds the phrase.

Pure Python but for the modules test_import_spline_join_followups11.py imports; the geometry kernel is not used.
"""
import ast
from pathlib import Path
import re
import unittest
from unittest import mock

import test_import_spline_join_followups16 as followups16
from test_import_spline_join_followups16 import outcome  # one helper, not a copy (P8-54)

HERE = Path(__file__).resolve().parent


def wide(names):
    """followups13 and every later module of `names`, with no upper bound (P8-54)."""
    later = [m for m in map(re.compile(r'test_import_spline_join_followups(\d+)\.py').fullmatch, names)
             if m and int(m[1]) >= 13]
    return tuple(m[0] for m in sorted(later, key=lambda m: int(m[1])))


WIDE = wide([path.name for path in HERE.glob('test_import_spline_join*.py')])
# not counted by the width check: older modules with lines over 120 columns
OLDER = ('test_import_spline_join_angles.py', 'test_import_spline_joins.py', 'test_import_spline_join_stubs.py',
         *(f'test_import_spline_join_followups{n}.py' for n in range(4, 13)))
PLANTS = {
    'two statements': 'def test(self):\n    failures = outcome(case).failures\n    errors = outcome(case).errors\n',
    'if header': 'def test(self):\n    if outcome(case).failures or outcome(case).errors:\n        pass\n',
    'with header': ('def test(self):\n    with self.subTest(outcome(case).failures, outcome(case).errors):\n'
                    '        pass\n'),
    'assert': 'def test(self):\n    assert not outcome(case).failures + outcome(case).errors\n',
}
ALLOWED = ('def test(self):\n    for case in cases:\n        result = outcome(case)\n'
           '        with patch:\n            result = outcome(case)\n')
MOVED = 'runs each case once'


class _Runs(ast.NodeVisitor):
    """The `outcome` calls of each function, keyed by the function, the with statements around them and the case."""

    def __init__(self):
        self.function, self.withs, self.seen, self.twice = None, (), set(), []

    def visit_FunctionDef(self, node):
        saved = self.function, self.withs
        self.function, self.withs = node, ()
        self.generic_visit(node)
        self.function, self.withs = saved

    visit_AsyncFunctionDef = visit_FunctionDef

    def visit_With(self, node):
        for item in node.items:  # the header runs outside the with statement
            self.visit(item)
        saved, self.withs = self.withs, self.withs + (node,)
        for statement in node.body:
            self.visit(statement)
        self.withs = saved

    def visit_Call(self, node):
        if self.function is not None and ast.unparse(node.func) == 'outcome' and node.args:
            key = (self.function, self.withs, ast.unparse(node.args[0]))
            if key in self.seen:
                self.twice.append((self.function.name, node.lineno))
            self.seen.add(key)
        self.generic_visit(node)


def runs_twice(text):
    """(function, line) of each `outcome` call whose case the same function already ran under the same withs."""
    runs = _Runs()
    runs.visit(ast.parse(text))
    return runs.twice


def twice_per_statement(text):
    """The check of followups16: two `outcome` calls in one simple statement."""
    found = []
    for node in ast.walk(ast.parse(text)):
        if isinstance(node, followups16.SIMPLE):
            if len([n for n in ast.walk(node) if isinstance(n, ast.Call) and ast.unparse(n.func) == 'outcome']) > 1:
                found.append(node.lineno)
    return found


class SplineJoinFollowUps17(unittest.TestCase):
    maxDiff = None

    def test_each_case_is_run_once_per_test(self):
        twice = []
        for path in sorted(HERE.glob('test_import_spline_join*.py')):
            twice += [(path.name, *at) for at in runs_twice(path.read_text(encoding='utf-8'))]
        self.assertEqual([], twice)

    def test_the_run_once_check_catches_the_planted_cases(self):
        for name, text in PLANTS.items():
            self.assertEqual([], twice_per_statement(text), f'{name}: the check of followups16 sees it')
            self.assertEqual(1, len(runs_twice(text)), name)
        self.assertEqual([], runs_twice(ALLOWED))

    def test_followups13_and_later_wrap_at_120_columns(self):
        self.assertEqual(set(), set(WIDE) & set(OLDER))
        wide = []
        for name in WIDE:
            lines = (HERE / name).read_text(encoding='utf-8').splitlines()
            wide += [(name, n, len(line)) for n, line in enumerate(lines, 1) if len(line) > 120]
        self.assertEqual([], wide)
        names = {path.name for path in HERE.glob('test_import_spline_join*.py')}
        self.assertEqual(names, set(WIDE) | set(OLDER))

    def test_the_followups16_docs_check_reads_its_own_paragraph(self):
        case = followups16.SplineJoinFollowUps16('test_the_docs_say_so')
        result = outcome(case)  # green on the real docs
        self.assertEqual([], result.failures + result.errors)
        text = followups16.docs_text()
        own = followups16.paragraph('test_import_spline_join_followups16.py', text)
        other = followups16.paragraph('test_import_spline_join_followups15.py', text)
        self.assertIn(MOVED, own)
        moved = text.replace(own, own.replace(MOVED, 'runs every case one time'))
        moved = moved.replace(other, f'{other} It {MOVED}.')
        self.assertNotIn(MOVED, followups16.paragraph('test_import_spline_join_followups16.py', moved))
        self.assertIn(MOVED, ' '.join(moved.split()))  # not vacuous: the whole section still holds it
        with mock.patch.object(followups16, 'docs_text', lambda: moved):
            result = outcome(case)
        self.assertEqual([], [error for _, error in result.errors])
        self.assertEqual(1, len(result.failures), 'passed with the phrase moved to another paragraph')

    def test_the_docs_say_so(self):
        text = followups16.paragraph('test_import_spline_join_followups17.py', followups16.docs_text())
        for phrase in ('(P8-52)', 'under the same with statements', 'if, with or assert', 'only the paragraph',
                       'followups13 to followups17', 'Not seen'):
            self.assertIn(phrase, text)


if __name__ == '__main__':
    unittest.main()
