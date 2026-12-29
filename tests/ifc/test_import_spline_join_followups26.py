"""P8-70: the binding kinds of `calls` that no plant covered, the '.' of the dotted-path rule of `lookup` pinned, a
binding in another function named, a rebound plain `pin_problem` refused, the remaining lookups of `outcome`.

- Binding kinds: `calls` of followups20 also reads a def, a class, an `except ... as` name and the names a match
  pattern captures (a capture, a star, the rest of a mapping), but no plant covered them, so dropping any of those
  branches passed every test. Each is planted as refused here, and a copy of `calls` with that branch dropped counts
  its plant (dropping it fails).
- Dotted path: `attrgetter('checks.myoutcome')` is not a lookup of `outcome` (FINE), and a copy of `lookup` of
  followups21 that takes any path ending in `outcome`, the '.' dropped, gives it as a stray.
- Scope: `calls` reads the bindings of the whole text, not by scope, so a followups module imported at the top and
  used in one function is refused when another function binds the same name (an argument `followups19`). Planted as
  refused and named in the calls docstring: the safe side, a use not seen makes the check fail, never pass.
- Plain name: `calls` took a plain `pin_problem` by its name alone, so `pin_problem = other` then `pin_problem(*PIN)`
  was a use. A plain name bound in the text is now a use only when every binding imports it from a followups module
  (`from test_import_spline_join_followups19 import pin_problem`); an assignment, a def, an argument or an import
  from another module is refused (planted). Unbound, as in the budget pins test of followups19, it is still a use.
- Lookups: `lookup` of followups21 now also sees `operator.methodcaller('outcome', ...)` (also a plain
  `methodcaller`), and a subscript `['outcome']` of `dict(...)` of a namespace: `dict(vars(m))['outcome']`,
  `dict(m.__dict__)['outcome']` and `dict(inspect.getmembers(m))['outcome']` (planted; each also fails the
  followups21 home test when added to spline_join_checks.py). UNSEEN here, pinned as not given: a bare
  `inspect.getmembers(m)` whose pairs are searched by a loop, the lookup being a comparison of names the rule does not
  read.

Pure Python but for the modules test_import_spline_join_followups11.py imports; the geometry kernel is not used.
"""
import ast
import sys
import textwrap
import unittest
from unittest import mock

import test_import_spline_join_followups16 as followups16
import test_import_spline_join_followups17 as followups17
import test_import_spline_join_followups19 as followups19
import test_import_spline_join_followups20 as followups20
import test_import_spline_join_followups21 as followups21
import test_import_spline_join_followups23 as followups23

NAME = 'test_import_spline_join_followups26.py'
CHECK = followups19.SplineJoinFollowUps19.test_followups16_gives_the_budget_pins_line_number
BINDINGS = {  # binding kind -> (a marker of its branch in `calls`, a plant it refuses)
    'def': ('ast.FunctionDef', 'def followups99():\n    pass\n\n\nproblem = followups99.pin_problem(*PIN)\n'),
    'async def': ('ast.FunctionDef', 'async def followups99():\n    pass\n\n\n'
                                     'problem = followups99.pin_problem(*PIN)\n'),
    'class': ('ast.FunctionDef', 'class followups99:\n    pass\n\n\nproblem = followups99.pin_problem(*PIN)\n'),
    'except as': ('ast.ExceptHandler', 'try:\n    pass\nexcept E as followups99:\n'
                                       '    problem = followups99.pin_problem(*PIN)\n'),
    'match capture': ('ast.MatchAs', 'match x:\n    case followups99:\n'
                                     '        problem = followups99.pin_problem(*PIN)\n'),
    'match as': ('ast.MatchAs', 'match x:\n    case [1] as followups99:\n'
                                '        problem = followups99.pin_problem(*PIN)\n'),
    'match star': ('ast.MatchAs', 'match x:\n    case [*followups99]:\n'
                                  '        problem = followups99.pin_problem(*PIN)\n'),
    'match rest': ('ast.MatchMapping', 'match x:\n    case {**followups99}:\n'
                                       '        problem = followups99.pin_problem(*PIN)\n'),
}
DOT = "result = attrgetter('checks.myoutcome')(m)\n"  # not a lookup of outcome: the '.' of the rule
SCOPE = ('import test_import_spline_join_followups19 as followups19\n\n\ndef helper(followups19):\n'
         '    return followups19\n\n\ndef test(self):\n    problem = followups19.pin_problem(*PIN)\n')
REBOUND = {  # a plain pin_problem bound in the text to something else, not a use
    'assignment': 'pin_problem = other\nproblem = pin_problem(*PIN)\n',
    'def': 'def pin_problem(*args):\n    pass\n\n\nproblem = pin_problem(*PIN)\n',
    'argument': 'def test(pin_problem):\n    problem = pin_problem(*PIN)\n',
    'from other import': 'from other import pin_problem\nproblem = pin_problem(*PIN)\n',
    'import and assignment': ('from test_import_spline_join_followups19 import pin_problem\npin_problem = other\n'
                              'problem = pin_problem(*PIN)\n'),
}
PLAIN = {  # a plain pin_problem unbound, or imported from a followups module, a use
    'unbound': 'problem = pin_problem(*PIN)\n',
    'from import': 'from test_import_spline_join_followups19 import pin_problem\nproblem = pin_problem(*PIN)\n',
    'dotted from import': ('from tests.ifc.test_import_spline_join_followups19 import pin_problem\n'
                           'problem = pin_problem(*PIN)\n'),
}
SEEN = {  # lookups `strays` gives since P8-70
    'methodcaller': ("import operator\n\n\ndef test(self):\n    result = operator.methodcaller('outcome', case)(m)\n",
                     [(5, "operator.methodcaller('outcome', case)")]),
    'plain methodcaller': ("result = methodcaller('outcome', case)(m)\n", [(1, "methodcaller('outcome', case)")]),
    'dict of vars': ("result = dict(vars(m))['outcome'](case)\n", [(1, "dict(vars(m))['outcome']")]),
    'dict of __dict__': ("result = dict(m.__dict__)['outcome'](case)\n", [(1, "dict(m.__dict__)['outcome']")]),
    'dict of getmembers': ("result = dict(inspect.getmembers(m))['outcome'](case)\n",
                           [(1, "dict(inspect.getmembers(m))['outcome']")]),
}
FINE = {  # the same forms for another name or another owner
    'methodcaller other': "result = operator.methodcaller('refused')(m)\n",
    'methodcaller later argument': "result = operator.methodcaller('run', 'outcome')(m)\n",
    'dict of a plain dict': "result = dict(found)['outcome']\n",
    'dict of vars other': "result = dict(vars(m))['refused']\n",
}
UNSEEN = {  # a lookup of outcome `strays` does not give (the docstring names it)
    'getmembers loop': ("for name, run in inspect.getmembers(m):\n    if name == 'outcome':\n"
                        "        result = run(case)\n"),
}


def doc(obj):
    return ' '.join(obj.__doc__.split())


def mutant(function, transformer):
    """A copy of `function` (a module-level function) rewritten by `transformer`, run in its module's namespace."""
    tree = transformer.visit(ast.parse(textwrap.dedent(followups21.GETSOURCE(function))))
    space = dict(vars(sys.modules[function.__module__]))
    exec(compile(ast.fix_missing_locations(tree), function.__code__.co_filename, 'exec'), space)
    return space[function.__name__]


class Drop(ast.NodeTransformer):
    """Drops each `if`/`elif` branch whose test holds `marker`, keeping the branches after it."""

    def __init__(self, marker):
        self.marker = marker

    def visit_If(self, node):
        self.generic_visit(node)
        if self.marker in ast.unparse(node.test):
            return node.orelse or None
        return node


class Undot(ast.NodeTransformer):
    """Turns the path ending `'.outcome'` into `'outcome'`."""

    def visit_Constant(self, node):
        return ast.Constant('outcome') if node.value == '.outcome' else node


class SplineJoinFollowUps26(unittest.TestCase):
    maxDiff = None

    def test_the_unplanted_binding_kinds_are_refused(self):
        for name, (marker, text) in BINDINGS.items():
            self.assertFalse(followups20.calls(text, 'pin_problem'), name)
            self.assertFalse(mutant(followups20.calls, Drop('no such branch'))(text, 'pin_problem'), f'{name}: control')
            self.assertTrue(mutant(followups20.calls, Drop(marker))(text, 'pin_problem'), f'{name}: dropping {marker}')

    def test_the_dot_of_the_dotted_path_is_pinned(self):
        self.assertEqual([], followups21.strays(DOT))
        undotted = mutant(followups21.lookup, Undot())
        self.assertTrue(any(undotted(node) for node in ast.walk(ast.parse(DOT))), 'the copy without the dot')
        self.assertFalse(any(followups21.lookup(node) for node in ast.walk(ast.parse(DOT))))

    def test_a_binding_in_another_function_is_named(self):
        self.assertFalse(followups20.calls(SCOPE, 'pin_problem'))
        self.assertTrue(followups20.calls(SCOPE.replace('def helper(followups19)', 'def helper(other)'), 'pin_problem'))
        calls = doc(followups20.calls)
        for text in ('(P8-70)', 'not by scope', 'another function', 'the safe side'):
            self.assertIn(text, calls)

    def test_a_rebound_plain_pin_problem_is_refused(self):
        for name, text in REBOUND.items():
            self.assertFalse(followups20.calls(text, 'pin_problem'), name)
        for name, text in PLAIN.items():
            self.assertTrue(followups20.calls(text, 'pin_problem'), name)
        check = followups21.GETSOURCE(CHECK)
        self.assertTrue(followups20.calls(check, 'pin_problem'))
        self.assertIn('`pin_problem = other`', doc(followups20.calls))

    def test_the_remaining_lookups(self):
        for name, (text, found) in SEEN.items():
            self.assertEqual(found, followups21.strays(text), name)
        for name, text in FINE.items():
            self.assertEqual([], followups21.strays(text), name)
        for name, text in UNSEEN.items():
            self.assertEqual([], followups21.strays(text), f'{name}: pinned as not given')
        check = followups21.SplineJoinFollowUps21('test_outcome_has_a_home_the_check_sees')
        for name, (text, found) in SEEN.items():
            with mock.patch.object(followups21, 'sources', return_value=followups23.planted(text)):
                result = followups16.outcome(check)
            self.assertEqual(1, len(result.failures), (name, result.errors))
            self.assertIn(found[0][1], result.failures[0][1], name)
        lookup = doc(followups21.lookup)
        for text in ("`operator.methodcaller('outcome', ...)`", "`dict(vars(<x>))['outcome']`",
                     '`inspect.getmembers(<x>)`', '(P8-70)'):
            self.assertIn(text, lookup)
        self.assertNotIn('Not seen', lookup)
        self.assertIn("`operator.methodcaller('outcome', ...)`", doc(followups21.strays))

    def test_the_docs_say_so(self):
        self.assertIn(NAME, followups17.WIDE)
        text = followups16.paragraph(NAME, followups16.docs_text())
        for phrase in ('(P8-70)', '`except E as followups99`', 'match', 'dropping', "`attrgetter('checks.myoutcome')`",
                       'not by scope', '`pin_problem = other`', "`operator.methodcaller('outcome', case)`",
                       "`dict(vars(m))['outcome']`", '`inspect.getmembers(m)`', 'UNSEEN'):
            self.assertIn(phrase, text)


if __name__ == '__main__':
    unittest.main()
