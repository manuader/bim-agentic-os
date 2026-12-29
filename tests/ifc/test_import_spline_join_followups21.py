"""P8-60: the use of pin_problem read by ast, one failure message for the budget pins, the older `helpers` pointing to
the narrower one, the home of `outcome` pinned.

- Use of pin_problem: test_import_spline_join_followups20.py checked that the budget pins test of followups19 uses
  `pin_problem` by looking for the text `pin_problem(` in its source, so a test that compared one fixed line again and
  kept `# pin_problem(` in a comment passed. `calls` of followups20 now parses the source and looks for a call of
  `pin_problem`: `pin_problem` counts as a plain name or an attribute of a followups module (P8-62, P8-64); a comment
  or a string is not a call. `calls` raises a SyntaxError on unparsable source (P8-62). Planted: the fixed-line test
  with the comment is not a use, and the followups20 test fails on it.
- One message: the budget pins test of followups19 gave its message twice (`assertIsNone(problem, problem)` prints
  `'...' is not None : ...`); it now calls `self.fail(problem)`, so the message is printed once (planted: a message
  from a patched pin_problem appears once in the failure).
- Older helpers: the docstrings of `helpers` of followups18 and followups19 say they over-match (any imported module,
  any name a `from` import binds) and point to test_import_spline_join_followups20.py, which adds `<name>.outcome` only
  for a followups module.
- Outcome home: the run-once check reads `<name>.outcome` only for a name bound to a module named
  test_import_spline_join_followups<n>. Not seen: a call through any other module, so if `outcome` moved to
  spline_join_checks.py and a test called `checks.outcome(case)` twice, it would go unseen (pinned in GAPS: not
  reported). The home is pinned instead: every `def outcome` of the spline join tests is in a followups module and
  every `<name>.outcome` they read is one the check sees (`strays`; planted: `checks.outcome` is a stray). A followups
  module re-exported under another module's name (`from test_import_spline_join_followups19 import followups16`) stays
  pinned as not reported.

Pure Python but for the modules test_import_spline_join_followups11.py imports; the geometry kernel is not used.
"""
import ast
import inspect
from pathlib import Path
import unittest
from unittest import mock

import test_import_spline_join_followups16 as followups16
import test_import_spline_join_followups17 as followups17
import test_import_spline_join_followups18 as followups18
import test_import_spline_join_followups19 as followups19
import test_import_spline_join_followups20 as followups20

HERE = Path(__file__).resolve().parent
GETSOURCE = inspect.getsource  # taken before any patch
NAME = 'test_import_spline_join_followups21.py'
FIXED = ('    def test_followups16_gives_the_budget_pins_line_number(self):\n'
         '        lines = (HERE / PIN[0]).read_text(encoding="utf-8").splitlines()\n'
         '        self.assertEqual(PIN[2], lines[PIN[1] - 1].strip())  # pin_problem(\n')
USES = {  # a call of pin_problem
    'name': 'def test(self):\n    problem = pin_problem(*PIN)\n',
    'attribute': 'def test(self):\n    problem = followups19.pin_problem(*PIN)\n',
}
NOT_USES = {  # pin_problem( in the text, not called
    'comment': FIXED,
    'string': 'def test(self):\n    self.assertIn("pin_problem(", source)\n',
    'other call': 'def test(self):\n    problem = pin_problems(*PIN)\n',
}
MOVED = ('import spline_join_checks as checks\n\n\ndef test(self):\n'
         '    result = checks.outcome(case)\n    result = checks.outcome(case)\n')
GAPS = {  # runs one case twice and is not reported (the docstring names it)
    'outcome moved': MOVED,
    'module under another name': followups20.GAPS['module under another name'],
}


def lookup(node):
    """True for a call `getattr(<x>, 'outcome')`, with or without a default (P8-62), also a getattr reached as an
    attribute (`builtins.getattr(<x>, 'outcome')`), and for `vars(<x>)['outcome']` and `<x>.__dict__['outcome']`
    (P8-64), `locals()['outcome']` and `inspect.getattr_static(<x>, 'outcome')`, also a plain `getattr_static` (P8-66).
    The rule reads the call or the subscript, not what they reach: any attribute named getattr and any `__dict__` count,
    so `self.getattr(x, 'outcome')` on an unrelated object and `f().__dict__['outcome']` are lookups (P8-66; a stray
    too many is reported, never let through). Also `globals()['outcome']`, `<x>.__getattribute__('outcome')` (also
    `object.__getattribute__(<x>, 'outcome')`) and `operator.attrgetter('outcome')`, also a plain `attrgetter`, a later
    argument and a dotted path ending in `.outcome` (P8-68). Also `operator.methodcaller('outcome', ...)`, also a plain
    `methodcaller`, and `['outcome']` of `dict(...)` of a namespace: `dict(vars(<x>))['outcome']`,
    `dict(<x>.__dict__)['outcome']` and `dict(inspect.getmembers(<x>))['outcome']` (P8-70). UNSEEN of followups26: a
    bare `inspect.getmembers(<x>)` searched by a loop, the names compared there not read."""
    getters = ('getattr', 'getattr_static')

    def named(func, names):
        return (isinstance(func, ast.Name) and func.id in names
                or isinstance(func, ast.Attribute) and func.attr in names)

    def key(arg, dotted=False):
        return (isinstance(arg, ast.Constant) and isinstance(arg.value, str)
                and (arg.value == 'outcome' or dotted and arg.value.endswith('.outcome')))

    def namespace(owner, wrapped=False):
        return (isinstance(owner, ast.Call) and isinstance(owner.func, ast.Name)
                and owner.func.id in ('vars', 'locals', 'globals')
                or isinstance(owner, ast.Attribute) and owner.attr == '__dict__'
                or wrapped and isinstance(owner, ast.Call) and named(owner.func, ('getmembers',))
                or isinstance(owner, ast.Call) and isinstance(owner.func, ast.Name) and owner.func.id == 'dict'
                and len(owner.args) == 1 and namespace(owner.args[0], wrapped=True))

    if isinstance(node, ast.Subscript):
        return key(node.slice) and namespace(node.value)
    if not isinstance(node, ast.Call):
        return False
    if named(node.func, getters):
        return len(node.args) > 1 and key(node.args[1])
    if named(node.func, ('__getattribute__',)):
        return any(key(arg) for arg in node.args[:2])
    if named(node.func, ('methodcaller',)):
        return bool(node.args) and key(node.args[0])
    return named(node.func, ('attrgetter',)) and any(key(arg, dotted=True) for arg in node.args)


def strays(text):
    """(line, text) of each `<name>.outcome` in `text` that the run-once check of followups20 does not read, and of
    each lookup of `outcome` it never reads: `getattr(<x>, 'outcome')` (P8-62), `builtins.getattr(<x>, 'outcome')`,
    `vars(<x>)['outcome']` and `<x>.__dict__['outcome']` (P8-64), `locals()['outcome']` and
    `inspect.getattr_static(<x>, 'outcome')` (P8-66), `globals()['outcome']`, `<x>.__getattribute__('outcome')` and
    `operator.attrgetter('outcome')` (P8-68), `operator.methodcaller('outcome', ...)` and
    `dict(vars(<x>))['outcome']` (P8-70); the rule is `lookup`."""
    tree = ast.parse(text)
    seen = followups20.helpers(tree)
    return [(node.lineno, ast.unparse(node)) for node in ast.walk(tree)
            if isinstance(node, ast.Attribute) and node.attr == 'outcome' and ast.unparse(node) not in seen
            or lookup(node)]


def sources():
    """Module name -> source of spline_join_checks.py and every test_import_spline_join*.py (P8-62)."""
    paths = [HERE / 'spline_join_checks.py', *sorted(HERE.glob('test_import_spline_join*.py'))]
    return {path.stem: path.read_text(encoding='utf-8') for path in paths}


def homes(texts=None):
    """The modules of `texts` (default: `sources()`) that define `outcome`."""
    found = []
    for name, text in (sources() if texts is None else texts).items():
        tree = ast.parse(text)
        if any(isinstance(n, (ast.FunctionDef, ast.AsyncFunctionDef)) and n.name == 'outcome' for n in ast.walk(tree)):
            found.append(name)
    return found


def fixed_source(obj):
    """The side_effect of the fixed-line plant: FIXED for the budget pins test of followups19, the real source of any
    other object (P8-62)."""
    if obj is followups19.SplineJoinFollowUps19.test_followups16_gives_the_budget_pins_line_number:
        return FIXED
    return GETSOURCE(obj)


class SplineJoinFollowUps21(unittest.TestCase):
    maxDiff = None

    def test_the_use_of_pin_problem_is_a_call(self):
        for name, text in USES.items():
            self.assertTrue(followups20.calls(text, 'pin_problem'), name)
        for name, text in NOT_USES.items():
            self.assertFalse(followups20.calls(text, 'pin_problem'), name)
        check = followups19.SplineJoinFollowUps19.test_followups16_gives_the_budget_pins_line_number
        self.assertTrue(followups20.calls(inspect.getsource(check), 'pin_problem'))

    def test_followups20_fails_on_a_fixed_line_with_the_name_in_a_comment(self):
        fixed = followups20.SplineJoinFollowUps20('test_the_budget_pins_line_is_found_by_search')
        with mock.patch('inspect.getsource', side_effect=fixed_source):
            result = followups16.outcome(fixed)
        self.assertEqual(1, len(result.failures), result.errors)

    def test_the_budget_pins_message_is_printed_once(self):
        pin = followups19.SplineJoinFollowUps19('test_followups16_gives_the_budget_pins_line_number')
        with mock.patch.object(followups19, 'pin_problem', return_value='PIN MOVED'):
            result = followups16.outcome(pin)
        self.assertEqual(1, len(result.failures), result.errors)
        self.assertEqual(1, result.failures[0][1].count('PIN MOVED'), result.failures[0][1])

    def test_the_older_helpers_point_to_followups20(self):
        for helpers in (followups18.helpers, followups19.helpers):
            doc = ' '.join(helpers.__doc__.split())
            self.assertIn('over-match', doc, helpers.__module__)
            self.assertIn('test_import_spline_join_followups20.py', doc, helpers.__module__)

    def test_outcome_has_a_home_the_check_sees(self):
        for name, text in GAPS.items():
            self.assertEqual([], followups20.runs_twice(text), f'{name}: the gap is pinned as not reported')
        self.assertEqual([(5, 'checks.outcome'), (6, 'checks.outcome')], strays(MOVED))
        self.assertEqual([], strays(followups20.DOTTED['dotted as']))
        texts = sources()
        self.assertEqual([], [n for n in homes(texts) if not followups20.module(n)])
        self.assertIn('test_import_spline_join_followups16', homes(texts))
        self.assertEqual('test_import_spline_join_followups16', followups17.outcome.__module__)
        found = []
        for name, text in texts.items():
            found += [(name, *at) for at in strays(text)]
        self.assertEqual([], found)
        doc = ' '.join(__doc__.split())
        self.assertIn('if `outcome` moved to spline_join_checks.py', doc)
        self.assertIn('(`from test_import_spline_join_followups19 import followups16`) stays pinned', doc)

    def test_the_docs_say_so(self):
        self.assertIn(NAME, followups17.WIDE)
        text = followups16.paragraph(NAME, followups16.docs_text())
        for phrase in ('(P8-60)', 'ast', 'comment', '`self.fail(problem)`', 'once', 'over-match',
                       'test_import_spline_join_followups20.py', 'spline_join_checks.py', 'Not seen',
                       'stays pinned'):
            self.assertIn(phrase, text)


if __name__ == '__main__':
    unittest.main()
