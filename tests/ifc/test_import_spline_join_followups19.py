"""P8-56: the run-once check over a module imported from a package under another name and the first iterable of a
comprehension, the names a loop binds after the call, the line of the budget pins named.

- Module alias: `helpers` of test_import_spline_join_followups18.py read `<module>.outcome` for a module brought in by
  `import`, but not for one brought in by `from` (`from pkg import test_import_spline_join_followups16 as f16`, then
  `f16.outcome(case)`), so such a case run twice went unseen. `helpers` here also reads `<name>.outcome` for each name a
  `from` import binds. Planted: with and without `as`, each missed by followups18 and caught here.
- First iterable: followups18 counted the whole of a comprehension as the loop, so `[x for x in outcome(case).failures]`
  was reported as a case run on each turn; the first iterable of a comprehension is evaluated once, before the loop, and
  is now read outside it (planted: no longer reported, and still reported by followups18). An `outcome` call in the
  element, a condition or a later iterable is still in the loop (planted: a call in the second iterable is caught).
- Names bound: `bound` of followups18 counts every name stored in the loop, before or after the call. It is kept so:
  a name stored after the call is a new value on the next turn (`result = outcome(case)` then
  `case = Case(next(names))`), so counting only the names stored before the call would report that loop (planted:
  allowed). The gap it leaves: a name stored again to the same value (`case = case`) or stored only inside a
  comprehension, lambda or function within the loop, which does not rebind it in the loop, is counted as a changed case
  and the call is not reported (pinned in GAPS: not reported).
- Budget pins: the comment by the ADDED list of followups16 gives the line of followups14 it names (line 86, the
  `followups13.SplineJoinFollowUps13(` pin), checked against followups14 here.

Pure Python but for the modules test_import_spline_join_followups11.py imports; the geometry kernel is not used.
"""
import ast
from pathlib import Path
import unittest

import test_import_spline_join_followups16 as followups16
import test_import_spline_join_followups17 as followups17
import test_import_spline_join_followups18 as followups18

HERE = Path(__file__).resolve().parent
NAME = 'test_import_spline_join_followups19.py'
PIN = ('test_import_spline_join_followups14.py', 86, 'followups13.SplineJoinFollowUps13(')
PLANTS = {
    'module alias': ('from tests.ifc import test_import_spline_join_followups16 as f16\n\n\ndef test(self):\n'
                     '    result = f16.outcome(case)\n    result = f16.outcome(case)\n'),
    'module from': ('from tests.ifc import test_import_spline_join_followups16\n\n\ndef test(self):\n'
                    '    result = test_import_spline_join_followups16.outcome(case)\n'
                    '    result = test_import_spline_join_followups16.outcome(case)\n'),
}
CAUGHT = {  # caught by followups18 too, still caught here
    'second iterable': 'def test(self):\n    failures = [x for _ in range(2) for x in outcome(case).failures]\n',
    'element': 'def test(self):\n    results = [outcome(case).failures for _ in range(2)]\n',
    'condition': 'def test(self):\n    results = [n for n in range(2) if outcome(case).failures]\n',
}
ALLOWED = {
    'first iterable': 'def test(self):\n    failures = [x for x in outcome(case).failures]\n',
    'first iterable set': 'def test(self):\n    failures = {x for x in outcome(case).failures}\n',
    'after the call': ('def test(self):\n    case = Case(next(names))\n    for _ in range(2):\n'
                       '        result = outcome(case)\n        case = Case(next(names))\n'),
}
GAPS = {  # each runs one case on every turn and is not reported (the docstring names them)
    'same value': 'def test(self):\n    for _ in range(2):\n        result = outcome(case)\n        case = case\n',
    'inner comprehension': ('def test(self):\n    for _ in range(2):\n        result = outcome(case)\n'
                            '        names = [case.id() for case in cases]\n'),
}


def pin_problem(name, source, number, text):
    """None when `text` is the whole of line `number` of `source` (module `name`), else a message giving the lines it
    is on, found by search (P8-58)."""
    found = [n for n, line in enumerate(source.splitlines(), 1) if line.strip() == text]
    if found == [number]:
        return None
    where = f'on line(s) {found} of {name}' if found else f'not found in {name}'
    return f'the pin {text!r} is {where}, not line {number}: update PIN here and the comment by ADDED of followups16'


def helpers(tree):
    """The names of followups18, and `<name>.outcome` for each name a `from` import binds (a module of a package).
    It over-matches (`Path.outcome` for `from pathlib import Path`); test_import_spline_join_followups20.py adds
    `<name>.outcome` only for a followups module (P8-60)."""
    names = followups18.helpers(tree)
    for node in ast.walk(tree):
        if isinstance(node, ast.ImportFrom):
            names |= {f'{a.asname or a.name}.outcome' for a in node.names if a.name != 'outcome'}
    return names


class _Runs(followups18._Runs):
    """The run-once check of followups18 with the first iterable of a comprehension read outside its loop."""

    def comprehension(self, node):
        first = node.generators[0]
        self.visit(first.iter)  # evaluated once, before the loop
        saved, self.scope = self.scope, self.scope + (('loop', node),)
        for child in ast.iter_child_nodes(node):
            if child is first:
                self.visit(first.target)
                for condition in first.ifs:
                    self.visit(condition)
            else:
                self.visit(child)
        self.scope = saved

    visit_ListComp = visit_SetComp = visit_GeneratorExp = visit_DictComp = comprehension


def runs_twice(text):
    """(function, line) of each `outcome` call that runs a case its function already ran under the same withs."""
    tree = ast.parse(text)
    runs = _Runs(helpers(tree))
    runs.visit(tree)
    return runs.twice


class SplineJoinFollowUps19(unittest.TestCase):
    maxDiff = None

    def test_each_case_is_run_once_per_test(self):
        twice = []
        for path in sorted(HERE.glob('test_import_spline_join*.py')):
            twice += [(path.name, *at) for at in runs_twice(path.read_text(encoding='utf-8'))]
        self.assertEqual([], twice)

    def test_a_module_imported_from_a_package_is_read(self):
        for name, text in PLANTS.items():
            self.assertEqual([], followups18.runs_twice(text), f'{name}: the check of followups18 sees it')
            self.assertEqual(1, len(runs_twice(text)), name)

    def test_the_first_iterable_of_a_comprehension_is_outside_the_loop(self):
        for name in ('first iterable', 'first iterable set'):
            self.assertEqual(1, len(followups18.runs_twice(ALLOWED[name])), f'{name}: not vacuous')
        for name, text in CAUGHT.items():
            self.assertEqual(1, len(followups18.runs_twice(text)), f'{name}: followups18')
            self.assertEqual(1, len(runs_twice(text)), name)

    def test_the_older_plants_and_allowed_cases_hold(self):
        for name, text in {**followups17.PLANTS, **followups18.PLANTS}.items():
            self.assertEqual(1, len(runs_twice(text)), name)
        for name, text in {**ALLOWED, **followups18.ALLOWED}.items():
            self.assertEqual([], runs_twice(text), name)

    def test_the_names_bound_after_the_call_count_and_the_gap_is_named(self):
        loop = next(n for n in ast.walk(ast.parse(ALLOWED['after the call'])) if isinstance(n, ast.For))
        self.assertIn('case', followups18.bound(loop))
        for name, text in GAPS.items():
            self.assertEqual([], runs_twice(text), f'{name}: the gap is pinned as not reported')
        doc = ' '.join(__doc__.split())
        for phrase in ('stored after the call is a new value on the next turn', '`case = case`',
                       'only inside a comprehension, lambda or function within the loop'):
            self.assertIn(phrase, doc)

    def test_followups16_gives_the_budget_pins_line_number(self):
        name, number, text = PIN
        problem = pin_problem(name, (HERE / name).read_text(encoding='utf-8'), number, text)
        if problem:
            self.fail(problem)  # the message once (P8-60)
        lines = (HERE / 'test_import_spline_join_followups16.py').read_text(encoding='utf-8').splitlines()
        at = next(n for n, line in enumerate(lines) if line.startswith('ADDED = '))
        comment = []
        while lines[at - 1].startswith('#'):
            at -= 1
            comment.insert(0, lines[at].lstrip('#').strip())
        self.assertIn(f'(line {number}, the `{text}` pin)', ' '.join(comment))

    def test_the_docs_say_so(self):
        self.assertIn(NAME, followups17.WIDE)
        text = followups16.paragraph(NAME, followups16.docs_text())
        for phrase in ('(P8-56)', '`from` import', 'first iterable', 'before the loop', 'after the call',
                       '`case = case`', 'line 86', 'Not seen'):
            self.assertIn(phrase, text)


if __name__ == '__main__':
    unittest.main()
