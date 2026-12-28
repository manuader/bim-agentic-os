"""IDS unit follow-ups 42 (P10-175), on stand-ins.

A walrus in a comprehension's if clause in the annotation of a variable in a function body (`def a(): x: [y for y in
z if (f := y)]`) binds its target in the function, as Python does, so an outer `f = shape` is not read (planted:
unevaluated_walruses stopping at ast.comprehension over-reports). The follow-ups 41 stopping replica is compared with
the real unevaluated_walruses by ast dump once its guard is put back, so a drift no fixture shows still fails. The
follow-ups 41 prose checks match key phrases, not whole sentences, where they only pin a fact.
Since P10-176 guard() finds the Lambda guard by ast however it is written, real() strips only the docstring and Guarded
puts ast.Lambda back only inside the guard's isinstance call. Since P10-178 guard() follows
`from builtins import isinstance as i` and `import builtins as b`, and real() and Guarded spell every builtin isinstance
`isinstance` (Normalised), so a `builtins.isinstance` guard still matches; an alias bound by assignment is not
followed."""
import ast
import unittest
from unittest import mock

import test_ids_partof as partof
import test_ids_unit_followups4 as followups4
import test_ids_unit_followups13 as followups13
import test_ids_unit_followups17 as followups17
import test_ids_unit_followups33 as followups33
import test_ids_unit_followups39 as followups39
import test_ids_unit_followups41 as followups41

HERE = followups17.HERE
COLUMNS = 120
READ = 'inspect.getsource(f)'
WORDS = 3
# A walrus in a comprehension's if clause in a function-body annotation: a local of the function of no value.
CLAUSES = (
    'import inspect\nf = shape\ndef a():\n    x: [y for y in z if (f := y)]\n    return inspect.getsource(f)',
    'import inspect\nf = shape\ndef a():\n    x: {y for y in z if y if (f := y)} = 1\n    return inspect.getsource(f)',
    'import inspect\nf = shape\ndef a():\n    x: {y: y for y in z if (f := y)}\n    return inspect.getsource(f)',
    'import inspect\nf = shape\nasync def a():\n    x: list[(y for y in z if (f := y))]\n'
    '    return inspect.getsource(f)',
    'import inspect\nf = shape\nclass C:\n    def a(self):\n        x: [y for w in z for y in w if (f := y)]\n'
    '        return inspect.getsource(f)',
)
# The same walrus in a lambda: left to the lambda, so the outer `f = shape` is still read.
LAMBDA_CLAUSES = (
    'import inspect\nf = shape\ndef a():\n    x: (lambda: [y for y in z if (f := y)])\n    return inspect.getsource(f)',
)
# The followups41 constants and helper that hold its prose checks.
PROSE = ('NAMED', 'ALREADY', 'RULES')
# The docstring rules inverted: a lambda's walrus left to the function, a comprehension's bound in the comprehension.
INVERTED = (('left to the lambda', 'left to the function'), ('binds in the function', 'binds in the comprehension'))
# The kinds of the unevaluated_walruses guard, as ast dumps it.
LAMBDA = ast.dump(ast.parse('ast.Lambda', mode='eval').body)


def targets():
    """Each followups41 prose constant with the folded text it pins."""
    return {'NAMED': followups41.comment_above('test_ids_unit_followups40.py', 'followups39.DEFINED[2]'),
            'ALREADY': followups41.folded(followups39.__doc__),
            'RULES': followups41.folded(followups33.unevaluated_walruses.__doc__)}


def tree(name):
    """The parsed source of file `name` next to this one."""
    return ast.parse((HERE / name).read_text(encoding='utf-8'))


def function(body, name):
    """The def called `name` directly in `body`."""
    return next(node for node in body if isinstance(node, ast.FunctionDef) and node.name == name)


def spellings(module):
    """The names and the module names `module` spells the builtin isinstance with: `isinstance` and `builtins`, and
    those bound by `from builtins import isinstance as i` or `import builtins as b` anywhere in it (P10-178)."""
    names, modules = {'isinstance'}, {'builtins'}
    for node in ast.walk(module):
        if isinstance(node, ast.ImportFrom) and node.module == 'builtins' and not node.level:
            names.update(alias.asname or alias.name for alias in node.names if alias.name == 'isinstance')
        elif isinstance(node, ast.Import):
            modules.update(alias.asname or alias.name for alias in node.names if alias.name == 'builtins')
    return frozenset(names), frozenset(modules)


BARE = spellings(ast.Module([], []))


def builtin_isinstance(func, spelt=BARE):
    """Whether `func` names the builtin isinstance, bare or as `builtins.isinstance` (P10-177), or by a name or module
    of `spelt` (from spellings), so `from builtins import isinstance as i` is followed (P10-178); an alias bound by
    assignment (`i = isinstance`) or by getattr is not followed; a shadowed isinstance is still taken for the
    builtin."""
    names, modules = spelt
    if isinstance(func, ast.Name):
        return func.id in names
    return isinstance(func, ast.Attribute) and func.attr == 'isinstance' and isinstance(func.value, ast.Name) \
        and func.value.id in modules


def guard(module):
    """The isinstance call of unevaluated_walruses in `module` whose kinds are ast.Lambda, found by ast however it is
    written (P10-176), `builtins.isinstance` (P10-177) and its aliases (P10-178) included; a ValueError unless there
    is exactly one."""
    spelt = spellings(module)
    calls = [node for node in ast.walk(function(module.body, 'unevaluated_walruses')) if isinstance(node, ast.Call)
             and builtin_isinstance(node.func, spelt) and len(node.args) == 2 and ast.dump(node.args[1]) == LAMBDA]
    if len(calls) != 1:
        raise ValueError(f'{len(calls)} Lambda guards in unevaluated_walruses')
    return calls[0]


def drifted(source):
    """The module of `source` with the kinds of its guard widened to (ast.Lambda, ast.Starred): a drift no fixture
    shows."""
    module = ast.parse(source)
    guard(module).args[1] = ast.parse('(ast.Lambda, ast.Starred)', mode='eval').body
    return module


class Normalised(ast.NodeTransformer):
    """Every call of the builtin isinstance spelt `isinstance`, however `spelt` (from spellings) names it (P10-178)."""

    def __init__(self, spelt=BARE):
        self.spelt = spelt

    def visit_Call(self, node):
        if builtin_isinstance(node.func, self.spelt):
            node.func = ast.Name('isinstance', ast.Load())
        return self.generic_visit(node)


class Guarded(Normalised):
    """The follow-ups 41 replica with `kinds` put back to ast.Lambda inside the guard's isinstance call only (P10-176)
    and `followups33.own_nodes` to own_nodes; every builtin isinstance is spelt `isinstance` first (P10-178)."""

    def visit_Call(self, node):
        if builtin_isinstance(node.func, self.spelt) and len(node.args) == 2 and isinstance(node.args[1], ast.Name) \
                and node.args[1].id == 'kinds':
            node.args[1] = ast.parse('ast.Lambda', mode='eval').body
        return super().visit_Call(node)

    def visit_Attribute(self, node):
        if isinstance(node.value, ast.Name) and node.value.id == 'followups33' and node.attr == 'own_nodes':
            return ast.Name('own_nodes', ast.Load())
        return self.generic_visit(node)


def real(module=None):
    """The ast dump of the real unevaluated_walruses in `module` (follow-ups 33 by default) without its docstring; any
    other bare string is kept (P10-176); every builtin isinstance is spelt `isinstance` (P10-178)."""
    module = module or tree('test_ids_unit_followups33.py')
    node = function(module.body, 'unevaluated_walruses')
    if ast.get_docstring(node, clean=False) is not None:
        node.body = node.body[1:]
    return ast.dump(Normalised(spellings(module)).visit(node))


def replica(module=None):
    """The ast dump of the follow-ups 41 stopping replica in `module` (follow-ups 41 by default) with its guard put
    back."""
    module = module or tree('test_ids_unit_followups41.py')
    stopping = function(module.body, 'stopping')
    return ast.dump(Guarded(spellings(module)).visit(function(stopping.body, 'unevaluated_walruses')))


class StandIns(followups4.TemperatureStandIns, partof.Reporting):
    """The rules of P10-175: they need no IfcOpenShell nor numpy, so they run everywhere; a failure is also a CI
    annotation."""

    def test_a_walrus_in_a_comprehension_if_clause_binds_a_local_of_no_value(self):
        for module in CLAUSES:
            with self.subTest(module=module):
                self.assertEqual([], followups41.found(module))
                for planted in (lambda scope, hidden: [], followups41.stopping((ast.Lambda, ast.comprehension))):
                    with mock.patch.object(followups33, 'unevaluated_walruses', planted):
                        self.assertEqual([READ], followups41.found(module))

    def test_a_walrus_in_a_comprehension_if_clause_in_a_lambda_is_left_to_the_lambda(self):
        for module in LAMBDA_CLAUSES:
            with self.subTest(module=module):
                self.assertEqual([READ], followups41.found(module))
                with mock.patch.object(followups33, 'unevaluated_walruses', followups41.stopping(())):
                    self.assertEqual([], followups41.found(module))

    def test_the_stopping_replica_with_its_guard_is_the_real_rule_by_ast_dump(self):
        self.assertEqual(real(), replica())

    def test_a_drift_of_the_real_rule_outside_the_fixtures_is_seen_by_the_dump(self):
        # The guard is found by ast, not by its text (P10-176).
        self.assertNotEqual(real(drifted((HERE / 'test_ids_unit_followups33.py').read_text(encoding='utf-8'))),
                            replica())
        # The drift is not seen by behaviour on the follow-ups 41 and 42 fixtures, only by the dump.
        for module in (*followups41.LAMBDAS, *followups41.CAPTURED, *CLAUSES, *LAMBDA_CLAUSES):
            with self.subTest(module=module):
                expected = followups41.found(module)
                with mock.patch.object(followups33, 'unevaluated_walruses',
                                       followups41.stopping((ast.Lambda, ast.Starred))):
                    self.assertEqual(expected, followups41.found(module))

    def test_the_follow_ups_41_prose_checks_are_key_phrases(self):
        for name in PROSE:
            for phrases in getattr(followups41, name):
                phrases = (phrases,) if isinstance(phrases, str) else phrases
                for phrase in phrases:
                    with self.subTest(name=name, phrase=phrase):
                        self.assertLessEqual(len(phrase.split()), WORDS)

    def test_key_phrases_survive_a_rewording_of_the_sentence(self):
        self.assertTrue(followups41.holds('Only `class shape: pass`, defined at module level here.',
                                          followups41.NAMED))
        self.assertFalse(followups41.holds('Only `class shape: pass`, in a function.', followups41.NAMED))
        self.assertTrue(followups41.holds('These defaults were, in fact, already read in that class body, so before '
                                          'P10-172 too.', followups41.ALREADY))

    def test_the_rules_fail_on_an_inverted_docstring(self):
        doc = targets()['RULES']
        for old, new in INVERTED:
            self.assertEqual(1, doc.count(old))
            doc = doc.replace(old, new)
        for phrases in followups41.RULES:
            with self.subTest(phrases=phrases):
                self.assertFalse(followups41.holds(doc, phrases))

    def test_each_key_phrase_occurs_once_in_its_text(self):
        for name, text in targets().items():
            for phrases in getattr(followups41, name):
                for phrase in (phrases,) if isinstance(phrases, str) else phrases:
                    with self.subTest(name=name, phrase=phrase):
                        self.assertEqual(1, text.count(phrase))

    def test_the_unevaluated_walruses_docstring_names_the_if_clause(self):
        doc = followups41.folded(followups33.unevaluated_walruses.__doc__)
        for words in ('if clause', 'P10-175'):
            with self.subTest(words=words):
                self.assertIn(words, doc)

    def test_every_line_of_follow_ups_42_wraps_at_120_columns(self):
        for name in ('test_ids_unit_followups42.py', 'test_ids_unit_followups41.py', 'test_ids_unit_followups33.py'):
            lines = (HERE / name).read_text(encoding='utf-8').splitlines()
            with self.subTest(file=name):
                self.assertEqual([], [index + 1 for index, line in enumerate(lines) if len(line) > COLUMNS])

    def test_the_real_tests_still_have_one_reader(self):
        here = (HERE / 'test_ids_unit_followups42.py').read_text(encoding='utf-8')
        self.assertFalse(followups13.reads_si_factor_source(here))
        self.assertEqual(['test_ids_unit_followups13.py'], followups13.si_factor_source_readers(HERE))

    def test_the_ids_section_of_the_ifc_notes_names_the_new_checks(self):
        text = followups39.section()
        for words in ('P10-175', 'if clause', 'ast dump', 'tests/ifc/test_ids_unit_followups42.py'):
            with self.subTest(words=words):
                self.assertIn(words, text)


if __name__ == '__main__':
    unittest.main()
