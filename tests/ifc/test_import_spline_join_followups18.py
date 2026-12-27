"""P8-54: the run-once check over sibling with statements, loops and other names of `outcome`, one `outcome` helper,
paragraphs split on blank lines that hold spaces or CRLF, a width check with no upper bound, the budget pins line named.

- Run once: the check of test_import_spline_join_followups17.py keyed each `outcome` call by the with statements
  themselves, so two sibling with statements with the same patch running one case were two keys; it did not look at
  loops, so a case run by each turn of a loop that does not change it went unseen; and it read only calls written
  `outcome(...)`, so a call through the module (`followups16.outcome(case)`) or an import alias
  (`from test_import_spline_join_followups16 import outcome as run`) went unseen. The check here keys the with
  statements by their header text, reads a call through any imported module name or alias of `outcome`, and reports a
  call inside a for or while loop or a comprehension when neither its case nor the header of a with statement between
  the loop and the call uses a name the loop binds. Planted here: sibling withs, a for loop, a while loop, a
  comprehension, a module name and an import alias, each missed by the check of followups17 and caught here. Allowed:
  a loop over the cases, a case built in the loop, a loop over the patches of one case. What it does not see: a case
  run through another helper (`assert_fails` of followups14), by `case.run` directly, or by `outcome` passed as a value
  (`map(outcome, cases)`) or looked up with getattr; a name bound to another case between two calls is reported as the
  same case; a call under an if inside a loop that runs once is reported.
- Helper: followups17 defined its own copy of `outcome`; it now imports the one of followups16.
- Paragraphs: `paragraph` of followups16 split the docs on '\\n\\n' only, so a blank line holding spaces or a file
  with CRLF line ends joined paragraphs and the lookup failed; it now splits on any blank line, CRLF read as LF.
  Planted here: both.
- Width: followups17 checked followups13 to followups17 by a fixed range; it now checks followups13 and every later
  module found on disk (planted: a followups99 counts, followups12 does not).
- Budget pins: a comment by the ADDED list of followups16 names the line of
  `test_the_budget_pins_refuse_an_unrelated_value_error` of followups14 that P8-50 edited, which followups16 does not
  list and followups17 now checks with followups14 whole.

Pure Python but for the modules test_import_spline_join_followups11.py imports; the geometry kernel is not used.
"""
import ast
from pathlib import Path
import unittest

import test_import_spline_join_followups16 as followups16
import test_import_spline_join_followups17 as followups17

HERE = Path(__file__).resolve().parent
NAME = 'test_import_spline_join_followups18.py'
PLANTS = {
    'sibling withs': ('def test(self):\n    with patch:\n        result = outcome(case)\n'
                      '    with patch:\n        result = outcome(case)\n'),
    'for loop': 'def test(self):\n    for _ in range(2):\n        result = outcome(case)\n',
    'while loop': 'def test(self):\n    while more():\n        result = outcome(case)\n',
    'comprehension': 'def test(self):\n    results = [outcome(case) for _ in range(2)]\n',
    'module name': ('import test_import_spline_join_followups16 as followups16\n\n\ndef test(self):\n'
                    '    result = followups16.outcome(case)\n    result = followups16.outcome(case)\n'),
    'import alias': ('from test_import_spline_join_followups16 import outcome as run\n\n\ndef test(self):\n'
                     '    result = run(case)\n    result = run(case)\n'),
}
ALLOWED = {
    'cases': 'def test(self):\n    for case in cases:\n        result = outcome(case)\n',
    'built': 'def test(self):\n    for name in names:\n        case = Case(name)\n        result = outcome(case)\n',
    'patches': ('def test(self):\n    result = outcome(case)\n    for value in values:\n'
                '        with mock.patch.object(module, "x", value):\n            result = outcome(case)\n'),
    'comprehension': 'def test(self):\n    results = [outcome(case) for case in cases]\n',
    'other withs': ('def test(self):\n    with patch:\n        result = outcome(case)\n'
                    '    with other:\n        result = outcome(case)\n'),
    'followups17': followups17.ALLOWED,
}
LOOPS = (ast.For, ast.AsyncFor, ast.While, ast.ListComp, ast.SetComp, ast.GeneratorExp, ast.DictComp)


def bound(node):
    """The names a loop binds on each turn: its targets and every name stored in it."""
    return {n.id for n in ast.walk(node) if isinstance(n, ast.Name) and isinstance(n.ctx, ast.Store)}


def loaded(nodes):
    return {n.id for node in nodes for n in ast.walk(node) if isinstance(n, ast.Name)}


def helpers(tree):
    """The names that call `outcome`: itself, its import aliases, and `<module>.outcome` for each imported module.
    It over-matches (`pathlib.outcome` for `import pathlib`); test_import_spline_join_followups20.py adds
    `<name>.outcome` only for a followups module (P8-60)."""
    names, modules = {'outcome'}, set()
    for node in ast.walk(tree):
        if isinstance(node, ast.ImportFrom):
            names |= {a.asname or a.name for a in node.names if a.name == 'outcome'}
        elif isinstance(node, ast.Import):
            modules |= {a.asname or a.name for a in node.names}
    return names | {f'{module}.outcome' for module in modules}


class _Runs(ast.NodeVisitor):
    """The `outcome` calls of each function: keyed by the function, the header text of the with statements around them
    and the case; a call in a loop that changes neither the case nor a with header inside the loop runs it again."""

    def __init__(self, names):
        self.names, self.function, self.scope, self.seen, self.twice = names, None, (), set(), []

    def visit_FunctionDef(self, node):
        saved = self.function, self.scope
        self.function, self.scope = node, ()
        self.generic_visit(node)
        self.function, self.scope = saved

    visit_AsyncFunctionDef = visit_FunctionDef

    def visit_With(self, node):
        for item in node.items:  # the header runs outside the with statement
            self.visit(item)
        saved, self.scope = self.scope, self.scope + (('with', node),)
        for statement in node.body:
            self.visit(statement)
        self.scope = saved

    visit_AsyncWith = visit_With

    def visit_For(self, node):
        self.visit(node.iter)  # evaluated once, before the loop
        saved, self.scope = self.scope, self.scope + (('loop', node),)
        self.visit(node.target)
        for statement in node.body:
            self.visit(statement)
        self.scope = saved
        for statement in node.orelse:
            self.visit(statement)

    visit_AsyncFor = visit_For

    def loop(self, node):
        saved, self.scope = self.scope, self.scope + (('loop', node),)
        self.generic_visit(node)
        self.scope = saved

    visit_While = visit_ListComp = visit_SetComp = visit_GeneratorExp = visit_DictComp = loop

    def visit_Call(self, node):
        if self.function is not None and ast.unparse(node.func) in self.names and node.args:
            case = node.args[0]
            withs = tuple(tuple(map(ast.unparse, n.items)) for kind, n in self.scope if kind == 'with')
            key = (self.function, withs, ast.unparse(case))
            if key in self.seen or self.repeated(case):
                self.twice.append((self.function.name, node.lineno))
            self.seen.add(key)
        self.generic_visit(node)

    def repeated(self, case):
        """True when a loop around the call binds no name of the case or of a with header inside that loop."""
        for at, (kind, node) in enumerate(self.scope):
            if kind == 'loop':
                inner = [item for k, n in self.scope[at + 1:] if k == 'with' for item in n.items]
                if not loaded([case, *inner]) & bound(node):
                    return True
        return False


def runs_twice(text):
    """(function, line) of each `outcome` call that runs a case its function already ran under the same withs."""
    tree = ast.parse(text)
    runs = _Runs(helpers(tree))
    runs.visit(tree)
    return runs.twice


class SplineJoinFollowUps18(unittest.TestCase):
    maxDiff = None

    def test_each_case_is_run_once_per_test(self):
        twice = []
        for path in sorted(HERE.glob('test_import_spline_join*.py')):
            twice += [(path.name, *at) for at in runs_twice(path.read_text(encoding='utf-8'))]
        self.assertEqual([], twice)

    def test_the_run_once_check_catches_the_planted_cases(self):
        for name, text in PLANTS.items():
            self.assertEqual([], followups17.runs_twice(text), f'{name}: the check of followups17 sees it')
            self.assertEqual(1, len(runs_twice(text)), name)
        for name, text in followups17.PLANTS.items():
            self.assertEqual(1, len(runs_twice(text)), name)
        for name, text in ALLOWED.items():
            self.assertEqual([], runs_twice(text), name)

    def test_followups17_imports_outcome_from_followups16(self):
        self.assertIs(followups16.outcome, followups17.outcome)
        tree = ast.parse((HERE / 'test_import_spline_join_followups17.py').read_text(encoding='utf-8'))
        defined = [n.lineno for n in ast.walk(tree) if isinstance(n, ast.FunctionDef) and n.name == 'outcome']
        self.assertEqual([], defined)

    def test_paragraph_splits_on_blank_lines_with_spaces_and_crlf(self):
        text = followups16.docs_text()
        name = 'test_import_spline_join_followups16.py'
        own = followups16.paragraph(name, text)
        for plant in ('\n \n', '\n\t\n', '\n  \t \n'):
            spaced = text.replace('\n\n', plant)
            self.assertNotIn('\n\n', spaced)  # not vacuous
            self.assertEqual(own, followups16.paragraph(name, spaced), repr(plant))
        crlf = text.replace('\n', '\r\n')
        self.assertNotIn('\n\n', crlf)
        self.assertEqual(own, followups16.paragraph(name, crlf))
        self.assertEqual(own, followups16.paragraph(name, crlf.replace('\r\n\r\n', '\r\n \r\n')))

    def test_the_width_check_has_no_upper_bound(self):
        self.assertIn(NAME, followups17.WIDE)
        names = ['test_import_spline_join_followups12.py', 'test_import_spline_join_followups13.py',
                 'test_import_spline_join_followups99.py', 'test_import_spline_join_angles.py']
        self.assertEqual(('test_import_spline_join_followups13.py', 'test_import_spline_join_followups99.py'),
                         followups17.wide(names))
        tree = ast.parse((HERE / 'test_import_spline_join_followups17.py').read_text(encoding='utf-8'))
        ranges = [n.lineno for n in ast.walk(tree) if isinstance(n, ast.Call) and ast.unparse(n.func) == 'range'
                  and len(n.args) > 1 and ast.unparse(n.args[0]) == '13']
        self.assertEqual([], ranges)

    def test_followups16_names_the_budget_pins_line(self):
        lines = (HERE / 'test_import_spline_join_followups16.py').read_text(encoding='utf-8').splitlines()
        at = next(n for n, line in enumerate(lines) if line.startswith('ADDED = '))
        comment = []
        while lines[at - 1].startswith('#'):
            at -= 1
            comment.insert(0, lines[at])
        comment = ' '.join(' '.join(comment).replace('#', ' ').split())
        for phrase in ('test_the_budget_pins_refuse_an_unrelated_value_error', 'P8-50', 'followups17'):
            self.assertIn(phrase, comment)

    def test_the_docs_say_so(self):
        text = followups16.paragraph(NAME, followups16.docs_text())
        for phrase in ('(P8-54)', 'header text', 'loop', 'import alias', 'imports the one of followups16',
                       'CRLF', 'followups13 and every later module', 'budget pins', 'Not seen'):
            self.assertIn(phrase, text)


if __name__ == '__main__':
    unittest.main()
