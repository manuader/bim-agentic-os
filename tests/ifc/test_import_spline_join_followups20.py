"""P8-58: the run-once check over the first iterable of a comprehension inside a loop, the names a `from` import binds,
the target of a comprehension, the line of the budget pins found by search.

- First iterable: test_import_spline_join_followups19.py reads the first iterable of a comprehension outside its loop,
  but no plant there put that iterable inside another loop, so a check that skipped the first iterable entirely passed
  every test. Planted here: `[x for x in outcome(case).failures]` inside a for loop that does not change the case is
  reported once.
- Over-match: `helpers` of followups19 added `<name>.outcome` for every name a `from` import binds, so
  `from pathlib import Path` made `Path.outcome(case)` a call of `outcome`; the same held for `import pathlib` in
  followups18. `helpers` here adds `<name>.outcome` only for a name imported from a module named
  test_import_spline_join_followups<n> (the last part of a dotted name; planted: `Path.outcome` and `pathlib.outcome`
  are not read; a followups module, dotted or not, with and without `as`, still is). Not seen: a followups module
  brought in under another module's name (`from test_import_spline_join_followups19 import followups16`), pinned as
  not reported.
- Target: the target of each generator of a comprehension is visited inside its loop, the first one too (planted:
  `[0 for found[outcome(case)] in range(2)]` is reported).
- Budget pins: followups19 compared one fixed line of followups14 with the pin text, so a line added above it gave a
  bare mismatch. `pin_problem` of followups19 now searches followups14 for the pin text and gives the lines it is on
  (planted: one line added above it, and the text gone).

Pure Python but for the modules test_import_spline_join_followups11.py imports; the geometry kernel is not used.
"""
import ast
import inspect
from pathlib import Path
import re
import textwrap
import unittest

import test_import_spline_join_followups16 as followups16
import test_import_spline_join_followups17 as followups17
import test_import_spline_join_followups19 as followups19

HERE = Path(__file__).resolve().parent
NAME = 'test_import_spline_join_followups20.py'
MODULE = re.compile(r'test_import_spline_join_followups\d+')
ALIAS = re.compile(r'followups\d+')  # the name the spline join tests give a followups module
FIRST = 'def test(self):\n    for _ in range(2):\n        failures = [x for x in outcome(case).failures]\n'
TARGET = 'def test(self):\n    results = [0 for found[outcome(case)] in range(2)]\n'
OVER = {  # reported by followups19, not here
    'from pathlib': ('from pathlib import Path\n\n\ndef test(self):\n'
                     '    result = Path.outcome(case)\n    result = Path.outcome(case)\n'),
    'import pathlib': ('import pathlib\n\n\ndef test(self):\n'
                       '    result = pathlib.outcome(case)\n    result = pathlib.outcome(case)\n'),
}
DOTTED = {  # a followups module named by a dotted name, reported
    'dotted as': ('import tests.ifc.test_import_spline_join_followups16 as f16\n\n\ndef test(self):\n'
                  '    result = f16.outcome(case)\n    result = f16.outcome(case)\n'),
    'dotted': ('import tests.ifc.test_import_spline_join_followups16\n\n\ndef test(self):\n'
               '    result = tests.ifc.test_import_spline_join_followups16.outcome(case)\n'
               '    result = tests.ifc.test_import_spline_join_followups16.outcome(case)\n'),
}
GAPS = {  # runs one case twice and is not reported (the docstring names it)
    'module under another name': ('from test_import_spline_join_followups19 import followups16\n\n\ndef test(self):\n'
                                  '    result = followups16.outcome(case)\n    result = followups16.outcome(case)\n'),
}


def module(name, alias=False):
    """True for a module test_import_spline_join_followups<n>, also as the last part of a dotted name; with `alias`,
    also for `followups<n>`, the alias the spline join tests give one (the owner rule of `calls`, P8-66)."""
    last = name.rpartition('.')[2]
    return MODULE.fullmatch(last) is not None or alias and ALIAS.fullmatch(last) is not None


def helpers(tree):
    """The names that call `outcome`: itself, its import aliases, and `<name>.outcome` for each name bound to a
    followups module by `import` or `from` (not `Path.outcome` for `from pathlib import Path`)."""
    names = {'outcome'}
    for node in ast.walk(tree):
        if isinstance(node, (ast.Import, ast.ImportFrom)):
            for alias in node.names:
                if isinstance(node, ast.ImportFrom) and alias.name == 'outcome':
                    names.add(alias.asname or alias.name)
                elif module(alias.name):
                    names.add(f'{alias.asname or alias.name}.outcome')
    return names


def calls(text, name):
    """True when the source `text` calls a function named `name`, read by ast: a comment or a string holding `name(`
    is not a call (P8-60). The function is a plain name or an attribute of a followups module (P8-62): a name
    test_import_spline_join_followups<n>, also as the last part of a dotted name, or `followups<n>`, the alias the
    spline join tests give one, also as the last part of a dotted name (P8-64: `pkg.followups19.pin_problem` counts
    like `pkg.test_import_spline_join_followups19.pin_problem`); `other.pin_problem` is not counted. The owner must be
    a dotted name, names joined by dots, so `f().followups19.pin_problem` and `x[0].followups19.pin_problem` are not
    counted (P8-66); the rule is `module` with `alias=True`. The binding of the first name of the owner is read
    (P8-68): bound anywhere in the text by anything but an import (an assignment, a for or with target, an argument, a
    walrus, a def), the owner is not a followups module, so `followups99 = other` then `followups99.pin_problem` is
    not counted; bound by an import, the imported name stands in for it (`import other as followups99` is not
    counted). The over-match left: a name the text does not bind (a method read alone) is taken for a followups module
    by its name alone. A plain `name` bound in the text is a use only when every binding imports it from a followups
    module, so `pin_problem = other` then `pin_problem(*PIN)` is not counted (P8-70). The bindings are read over the
    whole text, not by scope (P8-70): a followups module imported at the top and used in one function is not counted
    when another function binds the same name, the safe side (a use not counted fails the check, never passes it).
    Raises a SyntaxError on unparsable source."""
    tree = ast.parse(textwrap.dedent(text))
    bound = {}  # name -> what each binding makes it: the imported dotted name, or None for any other binding
    for node in ast.walk(tree):
        if isinstance(node, (ast.Import, ast.ImportFrom)):
            for alias in node.names:
                if alias.asname is None and isinstance(node, ast.Import):
                    first = alias.name.partition('.')[0]
                    bound.setdefault(first, []).append(first)
                else:
                    real = alias.name if isinstance(node, ast.Import) else '.'.join(filter(None, (node.module,
                                                                                               alias.name)))
                    bound.setdefault(alias.asname or alias.name, []).append(real)
        elif isinstance(node, ast.Name) and not isinstance(node.ctx, ast.Load):
            bound.setdefault(node.id, []).append(None)
        elif isinstance(node, ast.arg):
            bound.setdefault(node.arg, []).append(None)
        elif isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef, ast.ClassDef)):
            bound.setdefault(node.name, []).append(None)
        elif isinstance(node, ast.ExceptHandler) and node.name:
            bound.setdefault(node.name, []).append(None)
        elif isinstance(node, (ast.MatchAs, ast.MatchStar)) and node.name:
            bound.setdefault(node.name, []).append(None)
        elif isinstance(node, ast.MatchMapping) and node.rest:
            bound.setdefault(node.rest, []).append(None)

    def dotted(node):
        while isinstance(node, ast.Attribute):
            node = node.value
        return isinstance(node, ast.Name)

    def owner(value):
        first, dot, rest = ast.unparse(value).partition('.')
        if first not in bound:
            return module(first + dot + rest, alias=True)
        return all(real is not None and module(real + dot + rest, alias=True) for real in bound[first])

    def plain(func):
        if func.id != name:
            return False
        return all(real is not None and real.endswith('.' + name) and module(real[:-len(name) - 1], alias=True)
                   for real in bound.get(name, ()))

    def owned(func):
        if isinstance(func, ast.Name):
            return plain(func)
        return isinstance(func, ast.Attribute) and func.attr == name and dotted(func.value) and owner(func.value)

    return any(isinstance(node, ast.Call) and owned(node.func) for node in ast.walk(tree))


def runs_twice(text):
    """(function, line) of each `outcome` call that runs a case its function already ran under the same withs."""
    tree = ast.parse(text)
    runs = followups19._Runs(helpers(tree))
    runs.visit(tree)
    return runs.twice


class SplineJoinFollowUps20(unittest.TestCase):
    maxDiff = None

    def test_each_case_is_run_once_per_test(self):
        twice = []
        for path in sorted(HERE.glob('test_import_spline_join*.py')):
            twice += [(path.name, *at) for at in runs_twice(path.read_text(encoding='utf-8'))]
        self.assertEqual([], twice)

    def test_the_first_iterable_inside_a_loop_is_read(self):
        self.assertEqual([('test', 3)], followups19.runs_twice(FIRST))
        self.assertEqual([('test', 3)], runs_twice(FIRST))

    def test_the_comprehension_target_is_visited(self):
        self.assertEqual([('test', 2)], followups19.runs_twice(TARGET))
        self.assertEqual([('test', 2)], runs_twice(TARGET))

    def test_only_followups_modules_add_outcome(self):
        for name, text in OVER.items():
            self.assertEqual(1, len(followups19.runs_twice(text)), f'{name}: followups19 over-matches')
            self.assertEqual([], runs_twice(text), name)
        for name, text in DOTTED.items():
            self.assertEqual(1, len(runs_twice(text)), name)
        tree = ast.parse(OVER['from pathlib'] + OVER['import pathlib'])
        self.assertEqual(set(), {'Path.outcome', 'pathlib.outcome'} & helpers(tree))
        for name, text in GAPS.items():
            self.assertEqual([], runs_twice(text), f'{name}: the gap is pinned as not reported')
        self.assertIn('(`from test_import_spline_join_followups19 import followups16`)', ' '.join(__doc__.split()))

    def test_the_older_plants_and_allowed_cases_hold(self):
        followups18 = followups19.followups18
        for name, text in {**followups17.PLANTS, **followups18.PLANTS, **followups19.PLANTS,
                           **followups19.CAUGHT}.items():
            self.assertEqual(1, len(runs_twice(text)), name)
        for name, text in {**followups18.ALLOWED, **followups19.ALLOWED, **followups19.GAPS}.items():
            self.assertEqual([], runs_twice(text), name)

    def test_the_budget_pins_line_is_found_by_search(self):
        name, number, text = followups19.PIN
        source = (HERE / name).read_text(encoding='utf-8')
        self.assertIsNone(followups19.pin_problem(name, source, number, text))
        shifted = followups19.pin_problem(name, '# added\n' + source, number, text)
        self.assertIn(f'on line(s) [{number + 1}] of {name}, not line {number}', shifted)
        gone = followups19.pin_problem(name, source.replace(text, 'gone('), number, text)
        self.assertIn(f'not found in {name}', gone)
        check = inspect.getsource(followups19.SplineJoinFollowUps19.test_followups16_gives_the_budget_pins_line_number)
        self.assertTrue(calls(check, 'pin_problem'), 'the budget pins test of followups19 does not call pin_problem')

    def test_the_docs_say_so(self):
        self.assertIn(NAME, followups17.WIDE)
        text = followups16.paragraph(NAME, followups16.docs_text())
        for phrase in ('(P8-58)', 'first iterable', 'inside a for loop', '`Path.outcome`',
                       'test_import_spline_join_followups<n>', 'target', 'by search', 'Not seen'):
            self.assertIn(phrase, text)


if __name__ == '__main__':
    unittest.main()
