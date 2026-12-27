"""IDS unit follow-ups 41 (P10-174), on stand-ins.

A walrus in a lambda in the annotation of a variable in a function body (`def a(): x: (lambda: (f := shape))`) binds
its target in the lambda, not in the function, so an outer `f = shape` is still read (planted: unevaluated_walruses
without its Lambda guard finds nothing). A walrus in a comprehension there (`x: [(f := y) for y in z]`) binds its
target in the function, as Python does, so the outer `f = shape` is not read (planted: unevaluated_walruses finding
nothing, or stopping at the comprehension, over-reports). The follow-ups 40 use of follow-ups 39 DEFINED[2] names its
shape in a comment, and the follow-ups 39 docstring says class-body defaults were read before P10-172.
Since P10-176 holds() is the follow-ups 39 one, matching key phrases at word boundaries."""
import ast
import unittest
from unittest import mock

import test_ids_partof as partof
import test_ids_unit_followups4 as followups4
import test_ids_unit_followups13 as followups13
import test_ids_unit_followups17 as followups17
import test_ids_unit_followups33 as followups33
import test_ids_unit_followups39 as followups39

HERE = followups17.HERE
REPO = followups17.REPO
COLUMNS = 120
READ = 'inspect.getsource(f)'
COMPREHENSIONS = (ast.ListComp, ast.SetComp, ast.DictComp, ast.GeneratorExp)
# A walrus in a lambda in a function-body annotation: the lambda's own name, so the outer `f = shape` is read.
LAMBDAS = (
    'import inspect\nf = shape\ndef a():\n    x: (lambda: (f := shape))\n    return inspect.getsource(f)',
    'import inspect\nf = shape\ndef a():\n    x: (lambda: (f := shape)) = 1\n    return inspect.getsource(f)',
    'import inspect\nf = shape\nasync def a():\n    x: list[lambda: (f := shape)]\n    return inspect.getsource(f)',
    'import inspect\nf = shape\nclass C:\n    def a(self):\n        x: (lambda: (f := shape))\n'
    '        return inspect.getsource(f)',
    'import inspect\nf = shape\ndef a():\n    x: (lambda: [(f := y) for y in z])\n    return inspect.getsource(f)',
)
# A walrus in a comprehension in a function-body annotation: a local of the function of no value, so nothing is read.
CAPTURED = (
    'import inspect\nf = shape\ndef a():\n    x: [(f := y) for y in z]\n    return inspect.getsource(f)',
    'import inspect\nf = shape\ndef a():\n    x: {(f := y) for y in z} = 1\n    return inspect.getsource(f)',
    'import inspect\nf = shape\ndef a():\n    x: {y: (f := y) for y in z}\n    return inspect.getsource(f)',
    'import inspect\nf = shape\ndef a():\n    x: list[((f := y) for y in z)]\n    return inspect.getsource(f)',
    'import inspect\nf = shape\nclass C:\n    def a(self):\n        x: [(f := y) for y in z]\n'
    '        return inspect.getsource(f)',
)
STAND_IN = 'import inspect\nclass shape:\n    pass\ninspect.getsource(shape)'
# Key phrases, not whole sentences, where a prose check only pins a fact (P10-175).
NAMED = ('class shape', 'at module level')
ALREADY = ('already read', 'that class body', 'before P10-172')
RULES = (('lambda there', 'to the lambda'), ('comprehension there binds', 'in the function'))


def found(module):
    """What the follow-ups 33 check finds in `module`."""
    return followups33.source_reads(ast.parse(module))


def stopping(kinds):
    """unevaluated_walruses not looking inside a node of `kinds`: () drops the Lambda guard, more kinds than Lambda
    take a comprehension for a scope of its own; each but (ast.Lambda,) is a planted regression."""

    def unevaluated_walruses(scope, hidden):
        names, stack = [], [node.annotation for node in followups33.own_nodes(scope, hidden)
                            if isinstance(node, ast.AnnAssign) and id(node.annotation) in hidden]
        while stack:
            node = stack.pop()
            if isinstance(node, ast.NamedExpr):
                names.append(node.target.id)
            if not isinstance(node, kinds):
                stack.extend(ast.iter_child_nodes(node))
        return names
    return unevaluated_walruses


def folded(text):
    """`text` with its whitespace folded."""
    return ' '.join(text.split())


def holds(text, phrases):
    """Whether folded `text` holds each of the key `phrases` at word boundaries, not right after a negation (P10-176:
    follow-ups 39 holds)."""
    return followups39.holds(text, phrases)


def comment_above(name, words):
    """The nearest comment above the first line of file `name` holding `words`, within its block of code (no blank
    line nor def between them), folded into one text."""
    lines = (HERE / name).read_text(encoding='utf-8').splitlines()
    index = next(index for index, line in enumerate(lines) if words in line)
    while index > 0 and not lines[index - 1].strip().startswith('#'):
        index -= 1
        if not lines[index].strip() or lines[index].strip().startswith('def '):
            return ''
    above = []
    while index > 0 and lines[index - 1].strip().startswith('#'):
        index -= 1
        above.insert(0, lines[index].strip().lstrip('#'))
    return folded(' '.join(above))


class StandIns(followups4.TemperatureStandIns, partof.Reporting):
    """The rules of P10-174: they need no IfcOpenShell nor numpy, so they run everywhere; a failure is also a CI
    annotation."""

    def test_the_stopping_stand_in_with_the_lambda_guard_is_the_real_rule(self):
        for module in (*LAMBDAS, *CAPTURED):
            with self.subTest(module=module):
                expected = found(module)
                with mock.patch.object(followups33, 'unevaluated_walruses', stopping((ast.Lambda,))):
                    self.assertEqual(expected, found(module))

    def test_a_walrus_in_a_lambda_in_a_function_body_annotation_is_left_to_the_lambda(self):
        for module in LAMBDAS:
            with self.subTest(module=module):
                self.assertEqual([READ], found(module))
                with mock.patch.object(followups33, 'unevaluated_walruses', stopping(())):
                    self.assertEqual([], found(module))

    def test_a_walrus_in_a_comprehension_in_a_function_body_annotation_binds_a_local_of_no_value(self):
        for module in CAPTURED:
            with self.subTest(module=module):
                self.assertEqual([], found(module))
                for planted in (lambda scope, hidden: [], stopping((ast.Lambda, *COMPREHENSIONS))):
                    with mock.patch.object(followups33, 'unevaluated_walruses', planted):
                        self.assertEqual([READ], found(module))

    def test_follow_ups_40_names_the_shape_of_the_follow_ups_39_stand_in(self):
        self.assertEqual(STAND_IN, followups39.DEFINED[2])
        self.assertTrue(holds(comment_above('test_ids_unit_followups40.py', 'followups39.DEFINED[2]'), NAMED))

    def test_the_follow_ups_39_docstring_says_class_body_defaults_predate_p10_172(self):
        self.assertTrue(holds(followups39.__doc__, ALREADY))

    def test_the_unevaluated_walruses_docstring_names_the_comprehension_rule(self):
        for phrases in RULES:
            with self.subTest(phrases=phrases):
                self.assertTrue(holds(followups33.unevaluated_walruses.__doc__, phrases))

    def test_every_line_of_follow_ups_41_wraps_at_120_columns(self):
        for name in ('test_ids_unit_followups41.py', 'test_ids_unit_followups40.py', 'test_ids_unit_followups39.py',
                     'test_ids_unit_followups33.py'):
            lines = (HERE / name).read_text(encoding='utf-8').splitlines()
            with self.subTest(file=name):
                self.assertEqual([], [index + 1 for index, line in enumerate(lines) if len(line) > COLUMNS])

    def test_the_real_tests_still_have_one_reader(self):
        here = (HERE / 'test_ids_unit_followups41.py').read_text(encoding='utf-8')
        self.assertFalse(followups13.reads_si_factor_source(here))
        self.assertEqual(['test_ids_unit_followups13.py'], followups13.si_factor_source_readers(HERE))

    def test_the_ids_section_of_the_ifc_notes_names_the_new_checks(self):
        text = followups39.section()
        for words in ('P10-174', 'a walrus in a lambda', 'a walrus in a comprehension',
                      'tests/ifc/test_ids_unit_followups41.py'):
            with self.subTest(words=words):
                self.assertIn(words, text)


if __name__ == '__main__':
    unittest.main()
