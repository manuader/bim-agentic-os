"""IDS unit follow-ups 38 (P10-171), on stand-ins.

The follow-ups 33 no-getsource check reads the annotation of a positional-only argument and a class keyword such as
`metaclass=` in the scope around the function or class (planted: an outer_parts without them fails). A name bound to no
value in a scope (`except E as shape`, an argument, a with or match capture, a for target over a call) is that scope's
own unknown value, not the target it is called after, so `inspect.getsource(shape)` there reads nothing; a name
imported or defined by def or class still passes for what it is called. Under `from __future__ import annotations`
argument, return and variable annotations are left unevaluated, so their calls and walruses are skipped."""
import ast
import unittest
from unittest import mock

import test_ids_partof as partof
import test_ids_unit_followups4 as followups4
import test_ids_unit_followups13 as followups13
import test_ids_unit_followups17 as followups17
import test_ids_unit_followups33 as followups33

HERE = followups17.HERE
REPO = followups17.REPO
COLUMNS = 120
READ = 'inspect.getsource(f)'
FUTURE = 'from __future__ import annotations\n'
# Parts read in the scope around a function or class, each written where the inner scope binds f to something else.
POSITIONAL_ONLY = (
    'import inspect\nf = shape\ndef b(f: inspect.getsource(f), /):\n    pass',
    'import inspect\nf = shape\ndef b(g, f: inspect.getsource(f), /, h=1):\n    pass',
    'import inspect\nf = shape\nasync def b(f: inspect.getsource(f), /) -> int:\n    pass',
)
KEYWORDS = (
    'import inspect\nf = shape\nclass C(metaclass=inspect.getsource(f)):\n    f = 1',
    'import inspect\nf = shape\nclass C(B, flag=inspect.getsource(f)):\n    f = 1',
    'import inspect\nf = shape\ndef a():\n    class C(metaclass=inspect.getsource(f)):\n        f = 1',
)
# A target's own name bound to no value in the scope that reads it: the call reads that unknown value, not shape().
SHADOWS = (
    'import inspect\ntry:\n    pass\nexcept E as shape:\n    inspect.getsource(shape)',
    'import inspect\ndef a():\n    try:\n        pass\n    except E as shape:\n        return inspect.getsource(shape)',
    'import inspect\ndef a(p):\n    with open(p) as shape:\n        return inspect.getsource(shape)',
    'import inspect\ndef a(x):\n    match x:\n        case shape:\n            return inspect.getsource(shape)',
    'import inspect\ndef a(shape):\n    return inspect.getsource(shape)',
    'import inspect\nb = lambda shape: inspect.getsource(shape)',
    'import inspect\ndef a():\n    for shape in g():\n        return inspect.getsource(shape)',
    'import inspect\ndef a():\n    shape, x = g()\n    return inspect.getsource(shape)',
    'import inspect\ndef a(followups31):\n    return inspect.getsource(followups31.shape)',
    'import inspect\ndef a():\n    with open(p) as followups31:\n        return inspect.getsource(followups31.shape)',
)
# A target's name imported or defined: it still passes for the target, and the call is found.
STILL_READ = (
    ('import inspect\nfrom test_ids_unit_followups31 import shape\ninspect.getsource(shape)',
     'inspect.getsource(shape)'),
    ('import inspect\nimport test_ids_unit_followups31 as followups31\ninspect.getsource(followups31.shape)',
     'inspect.getsource(followups31.shape)'),
    ('import inspect\ndef shape():\n    pass\ninspect.getsource(shape)', 'inspect.getsource(shape)'),
    ('import inspect\ndef a():\n    from test_ids_unit_followups31 import shape\n    return inspect.getsource(shape)',
     'inspect.getsource(shape)'),
)
# A defaulted argument holds its default, read in the scope around the function, as well as any value passed in.
DEFAULTS = (
    ('import inspect\nfrom test_ids_unit_followups31 import shape\ndef a(shape=shape):\n'
     '    return inspect.getsource(shape)', 'inspect.getsource(shape)'),
    ('import inspect\nfrom test_ids_unit_followups31 import shape\nb = lambda shape=shape: inspect.getsource(shape)',
     'inspect.getsource(shape)'),
    ('import inspect\nimport test_ids_unit_followups31 as followups31\ndef a(followups31=followups31):\n'
     '    return inspect.getsource(followups31.shape)', 'inspect.getsource(followups31.shape)'),
    ('import inspect\ndef a(f=shape):\n    return inspect.getsource(f)', READ),
    ('import inspect\ndef a(f=shape, /):\n    return inspect.getsource(f)', READ),
    ('import inspect\ndef a(g, f=shape, /, h=1):\n    return inspect.getsource(f)', READ),
    ('import inspect\ndef a(*, g, f=shape):\n    return inspect.getsource(f)', READ),
    ('import inspect\nb = lambda *, f=shape: inspect.getsource(f)', READ),
    ('import inspect\ndef a():\n    f = shape\n    def b(f=f):\n        return inspect.getsource(f)', READ),
)
# Arguments whose default is something else, or that have none: they read nothing.
NOT_DEFAULTS = (
    'import inspect\ndef a(f, g=shape):\n    return inspect.getsource(f)',
    'import inspect\ndef a(f=1, g=shape):\n    return inspect.getsource(f)',
    'import inspect\ndef a(f, /, g=shape):\n    return inspect.getsource(f)',
    'import inspect\ndef a(*, f, g=shape):\n    return inspect.getsource(f)',
    'import inspect\nshape = 1\ndef a(shape=shape):\n    return inspect.getsource(shape)',
    'import inspect\ndef a():\n    f = 1\n    def b(f=f):\n        return inspect.getsource(f)',
)
# Modules whose only read is in an annotation, found without the future import and skipped with it.
ANNOTATED = (
    'import inspect\nf = shape\ndef b(x: inspect.getsource(f)):\n    pass',
    'import inspect\nf = shape\ndef b(x, /) -> inspect.getsource(f):\n    pass',
    'import inspect\nf = shape\ndef b(x: inspect.getsource(f), /):\n    pass',
    'import inspect\nf = shape\ndef b(*x: inspect.getsource(f), **y: inspect.getsource(f)):\n    pass',
    'import inspect\nf = shape\nx: inspect.getsource(f) = 1',
    'import inspect\nf = shape\nclass C:\n    x: inspect.getsource(f)',
    'import inspect\ndef b(x: (f := shape)):\n    pass\ninspect.getsource(f)',
)
# Modules whose read is evaluated under the future import as well: defaults, decorators, bases and assigned values.
EVALUATED = (
    'import inspect\nf = shape\ndef b(x=inspect.getsource(f)):\n    pass',
    'import inspect\nf = shape\n@inspect.getsource(f)\ndef b(x: int):\n    pass',
    'import inspect\nf = shape\nclass C(inspect.getsource(f)):\n    x: int',
    'import inspect\nf = shape\nx: int = inspect.getsource(f)',
)


def found(module):
    """What the follow-ups 33 check finds in `module`."""
    return followups33.source_reads(ast.parse(module))


def without(kind):
    """outer_parts with the positional-only annotations or the class keyword values dropped: a planted regression."""
    real = followups33.outer_parts

    def parts(scope):
        arguments = getattr(scope, 'args', None)
        if kind == 'posonlyargs' and arguments:
            dropped = [argument.annotation for argument in arguments.posonlyargs]
        elif kind == 'keywords':
            dropped = [word.value for word in getattr(scope, 'keywords', [])]
        else:
            dropped = []
        return [part for part in real(scope) if not any(part is gone for gone in dropped)]
    return parts


def section():
    """The IDS section of docs/ifc.md, its whitespace folded."""
    text = (REPO / 'docs' / 'ifc.md').read_text(encoding='utf-8')
    return ' '.join(text[text.index('## IDS checks'):text.index('## IFC import to BIM-IR')].split())


class StandIns(followups4.TemperatureStandIns, partof.Reporting):
    """The rules of P10-171: they need no IfcOpenShell nor numpy, so they run everywhere; a failure is also a CI
    annotation."""

    def test_positional_only_annotations_and_class_keywords_are_read_in_the_enclosing_scope(self):
        for kind, modules in (('posonlyargs', POSITIONAL_ONLY), ('keywords', KEYWORDS)):
            for module in modules:
                with self.subTest(module=module):
                    self.assertEqual([READ], found(module))
                    with mock.patch.object(followups33, 'outer_parts', without(kind)):
                        self.assertEqual([], found(module))

    def test_a_target_name_bound_to_no_value_reads_nothing(self):
        for module in SHADOWS:
            with self.subTest(module=module):
                self.assertEqual([], found(module))
        for module, call in STILL_READ:
            with self.subTest(module=module):
                self.assertEqual([call], found(module))

    def test_a_defaulted_argument_holds_its_default_read_in_the_enclosing_scope(self):
        for module, call in DEFAULTS:
            with self.subTest(module=module):
                self.assertEqual([call], found(module))
        for module in NOT_DEFAULTS:
            with self.subTest(module=module):
                self.assertEqual([], found(module))

    def test_annotations_are_skipped_under_the_future_import(self):
        for module in ANNOTATED:
            with self.subTest(module=module):
                self.assertNotEqual([], found(module))
                self.assertEqual([], found(FUTURE + module))
                self.assertNotEqual([], found(module.replace('import inspect', 'from __future__ import division\n'
                                                                               'import inspect', 1)))
        for module in EVALUATED:
            with self.subTest(module=module):
                self.assertEqual([READ], found(FUTURE + module))

    def test_follow_ups_32_still_reads_no_source(self):
        tree = ast.parse((HERE / 'test_ids_unit_followups32.py').read_text(encoding='utf-8'))
        self.assertEqual([], followups33.source_reads(tree))

    def test_the_docstrings_name_the_new_rules(self):
        for function, phrases in (
                (followups33.source_reads, ('a positional-only argument', 'class keywords such as `metaclass=`',
                                            'bound to no value', '`except E as shape`',
                                            'an argument without a default',
                                            'its default read in the scope around the function',
                                            'imported or defined by def or class',
                                            'skipped under `from __future__ import annotations`',
                                            'type parameters')),
                (followups33.outer_parts, ('positional-only', 'class keywords'))):
            doc = ' '.join(function.__doc__.split())
            for words in phrases:
                with self.subTest(function=function.__name__, words=words):
                    self.assertIn(words, doc)
        self.assertNotIn('annotations count as read even under', ' '.join(followups33.source_reads.__doc__.split()))

    def test_every_line_of_follow_ups_38_wraps_at_120_columns(self):
        for name in ('test_ids_unit_followups38.py', 'test_ids_unit_followups33.py', 'test_ids_unit_followups37.py'):
            lines = (HERE / name).read_text(encoding='utf-8').splitlines()
            with self.subTest(file=name):
                self.assertEqual([], [index + 1 for index, line in enumerate(lines) if len(line) > COLUMNS])

    def test_the_real_tests_still_have_one_reader(self):
        here = (HERE / 'test_ids_unit_followups38.py').read_text(encoding='utf-8')
        self.assertFalse(followups13.reads_si_factor_source(here))
        self.assertEqual(['test_ids_unit_followups13.py'], followups13.si_factor_source_readers(HERE))

    def test_the_ids_section_of_the_ifc_notes_names_the_new_checks(self):
        text = section()
        for words in ('P10-171', 'a positional-only argument', 'class keywords such as `metaclass=`',
                      'a target name bound to no value', 'an argument without a default',
                      'its default read in the scope around the function',
                      'skipped under `from __future__ import annotations`', 'tests/ifc/test_ids_unit_followups38.py'):
            with self.subTest(words=words):
                self.assertIn(words, text)
        self.assertNotIn('annotations still count under', text)


if __name__ == '__main__':
    unittest.main()
