"""IDS unit follow-ups 40 (P10-173), on stand-ins.

A walrus in the annotation of a variable in a function body (`def a(): x: (f := shape) = 1`) never runs, yet Python
still makes its target a local name of the function, so the follow-ups 33 no-getsource check binds it there to no value
and an outer `f = shape` is not read (planted: unevaluated_walruses finding nothing over-reports). The defaults and
decorators of a function in a class body were already read in that class body before P10-172, which only planted them;
the follow-ups 33 docstring and docs/ifc.md now say so. Dropping ClassDef (or either def) from the def/class binding is
caught by a stand-in whose name, left unbound there, would resolve to an outer non-target. The follow-ups 39 width test
is named for follow-ups 33 too. Since P10-176 the ALREADY and WALRUS checks are phrases that carry their facts and
occur once; since P10-177 GONE is key phrases of the old claims."""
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
SHAPE = 'inspect.getsource(shape)'
# A walrus in a function-body annotation: a local of no value, so the outer `f = shape` is never read.
WALRUSES = (
    'import inspect\nf = shape\ndef a():\n    x: (f := shape) = 1\n    return inspect.getsource(f)',
    'import inspect\nf = shape\ndef a():\n    x: (f := shape)\n    return inspect.getsource(f)',
    'import inspect\nf = shape\nasync def a():\n    x: list[(f := shape)]\n    return inspect.getsource(f)',
    'import inspect\nf = shape\nclass C:\n    def a(self):\n        x: (f := shape)\n'
    '        return inspect.getsource(f)',
    'import inspect\nf = shape\ndef a():\n    x: (f := shape)\n    def b():\n        return inspect.getsource(f)',
)
# A walrus in an annotation Python evaluates (module level, class body): it binds its value, which is read.
EVALUATED = (
    'import inspect\nx: (f := shape) = 1\ninspect.getsource(f)',
    'import inspect\nclass C:\n    x: (f := shape)\n    inspect.getsource(f)',
    'import inspect\ndef a():\n    class C:\n        x: (f := shape)\n        inspect.getsource(f)',
)
# A def or class bearing a target's name where an outer `shape = 1` would be read were it unbound there.
SHADOWED = (
    (ast.FunctionDef, 'import inspect\nshape = 1\ndef a():\n    def shape():\n        pass\n'
                      '    return inspect.getsource(shape)'),
    (ast.AsyncFunctionDef, 'import inspect\nshape = 1\ndef a():\n    async def shape():\n        pass\n'
                           '    return inspect.getsource(shape)'),
    (ast.ClassDef, 'import inspect\nshape = 1\ndef a():\n    class shape:\n        pass\n'
                   '    return inspect.getsource(shape)'),
    (ast.ClassDef, 'import inspect\nshape = 1\nclass C:\n    class shape:\n        pass\n    inspect.getsource(shape)'),
)
OLD_WIDTH = 'test_every_line_of_follow_ups_39_wraps_at_120_columns'
NEW_WIDTH = 'test_every_line_of_follow_ups_39_and_33_wraps_at_120_columns'
# Phrases of the prose checks that carry their facts, each occurring once in its text (P10-176).
ALREADY = ('were already read in that class body before P10-172',)
WALRUS_RULE = 'a walrus in the annotation of a variable in a function body'
WALRUS = (
    ('source_reads', (WALRUS_RULE, 'never runs', 'local name', 'no value, as')),
    ('unevaluated_walruses', (WALRUS_RULE, 'never runs', 'local name', 'of no value')),
    ('docs/ifc.md', (WALRUS_RULE, 'never runs', 'local name', 'no value, as')),
)
# Key phrases of the claims the source_reads docstring made before P10-173, each occurring once in that old text, so a
# rewording of either claim still holds one of them (P10-177).
GONE = ('Since P10-172 a function in a class body', 'has its defaults and decorators read',
        'walrus in a function-body annotation')


def found(module):
    """What the follow-ups 33 check finds in `module`."""
    return followups33.source_reads(ast.parse(module))


def dropping(kind):
    """bindings without the binding a def or class of `kind` gives its name: a planted regression."""
    real = followups33.bindings

    def bindings(scope, hidden=frozenset()):
        bound = real(scope, hidden)
        for node in followups33.own_nodes(scope, hidden):
            if type(node) is kind:
                bound[node.name].remove(followups33.opaque(node.name))
                if not bound[node.name]:
                    del bound[node.name]
        return bound
    return bindings


def gone(text):
    """The GONE key phrases `text` still holds at word boundaries, negated or not (P10-177)."""
    return [phrase for phrase in GONE if followups39.places(text, phrase)]


def docstring():
    """The follow-ups 33 source_reads docstring, its whitespace folded."""
    return ' '.join(followups33.source_reads.__doc__.split())


class StandIns(followups4.TemperatureStandIns, partof.Reporting):
    """The rules of P10-173: they need no IfcOpenShell nor numpy, so they run everywhere; a failure is also a CI
    annotation."""

    def test_a_walrus_in_a_function_body_annotation_binds_a_local_of_no_value(self):
        for module in WALRUSES:
            with self.subTest(module=module):
                self.assertEqual([], found(module))
                with mock.patch.object(followups33, 'unevaluated_walruses', lambda scope, hidden: []):
                    self.assertEqual([READ], found(module))
        for module in EVALUATED:
            with self.subTest(module=module):
                self.assertEqual([READ], found(module))

    def test_dropping_a_def_or_class_binding_is_caught(self):
        for kind, module in SHADOWED:
            with self.subTest(kind=kind.__name__, module=module):
                self.assertEqual([SHAPE], found(module))
                with mock.patch.object(followups33, 'bindings', dropping(kind)):
                    self.assertEqual([], found(module))
        # The follow-ups 39 stand-in alone, `class shape: pass` at module level (DEFINED[2]), misses it: an unbound
        # `shape` resolves to the target anyway.
        with mock.patch.object(followups33, 'bindings', dropping(ast.ClassDef)):
            self.assertEqual([SHAPE], found(followups39.DEFINED[2]))

    def test_class_body_defaults_are_said_to_predate_p10_172(self):
        text = followups39.section()
        for where, words in (('source_reads', docstring()), ('docs/ifc.md', text)):
            with self.subTest(where=where):
                self.assertTrue(followups39.holds(words, ALREADY))
                self.assertEqual([], gone(words))

    def test_the_docstrings_name_the_walrus_rule(self):
        texts = {'source_reads': docstring(), 'unevaluated_walruses': followups33.unevaluated_walruses.__doc__,
                 'docs/ifc.md': followups39.section()}
        for where, phrases in WALRUS:
            for phrase in phrases:
                with self.subTest(where=where, phrase=phrase):
                    self.assertTrue(followups39.holds(texts[where], (phrase,)))

    def test_the_width_test_is_named_for_follow_ups_33_too(self):
        self.assertFalse(hasattr(followups39.StandIns, OLD_WIDTH))
        self.assertTrue(hasattr(followups39.StandIns, NEW_WIDTH))

    def test_every_line_of_follow_ups_40_wraps_at_120_columns(self):
        for name in ('test_ids_unit_followups40.py', 'test_ids_unit_followups39.py', 'test_ids_unit_followups33.py'):
            lines = (HERE / name).read_text(encoding='utf-8').splitlines()
            with self.subTest(file=name):
                self.assertEqual([], [index + 1 for index, line in enumerate(lines) if len(line) > COLUMNS])

    def test_the_real_tests_still_have_one_reader(self):
        here = (HERE / 'test_ids_unit_followups40.py').read_text(encoding='utf-8')
        self.assertFalse(followups13.reads_si_factor_source(here))
        self.assertEqual(['test_ids_unit_followups13.py'], followups13.si_factor_source_readers(HERE))

    def test_the_ids_section_of_the_ifc_notes_names_the_new_checks(self):
        text = followups39.section()
        for words in ('P10-173', 'tests/ifc/test_ids_unit_followups40.py'):
            with self.subTest(words=words):
                self.assertIn(words, text)


if __name__ == '__main__':
    unittest.main()
