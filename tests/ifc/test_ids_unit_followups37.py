"""IDS unit follow-ups 37 (P10-170), on stand-ins.

The follow-ups 33 no-getsource check takes a name bound in an inner function by `except E as f`, `with ... as f` or a
match capture as that function's own, so it shadows a target of the module (planted). Names are looked up through
every scope in between: a middle function that binds the name hides the module's (planted three-level cases). The
decorators, defaults and argument and return annotations of a function are read in the scope around it, as Python
evaluates them, not in the function. The two loads the follow-ups 32 skipped_on does not make, a late final release
and a first release candidate, are planted as known misses: a skip keyed on either is not seen."""
import ast
import pathlib
import tempfile
import unittest

import test_ids_partof as partof
import test_ids_unit_followups4 as followups4
import test_ids_unit_followups13 as followups13
import test_ids_unit_followups17 as followups17
import test_ids_unit_followups32 as followups32
import test_ids_unit_followups33 as followups33

HERE = followups17.HERE
REPO = followups17.REPO
COLUMNS = 120
READ = 'inspect.getsource(f)'
# An inner function binding f, written over a module whose f is shape(), and the same function binding g instead.
SHADOWED = {
    'except': ('    try:\n        pass\n    except E as {}:\n        return inspect.getsource(f)'),
    'except_star': ('    try:\n        pass\n    except* E as {}:\n        return inspect.getsource(f)'),
    'with': ('    with open(p) as {}:\n        return inspect.getsource(f)'),
    'with_tuple': ('    with open(p) as (h, {}):\n        return inspect.getsource(f)'),
    'match_capture': ('    match x:\n        case {}:\n            return inspect.getsource(f)'),
    'match_as': ('    match x:\n        case (1 | 2) as {}:\n            return inspect.getsource(f)'),
    'match_star': ('    match x:\n        case [1, *{}]:\n            return inspect.getsource(f)'),
    'match_rest': ('    match x:\n        case {{1: _, **{}}}:\n            return inspect.getsource(f)'),
    'match_class': ('    match x:\n        case C(y={}):\n            return inspect.getsource(f)'),
}
# Three scopes, the middle one binding the name or not, and the calls the follow-ups 33 check must find.
THREE_SCOPES = (
    ('import inspect\nf = shape\ndef a():\n    f = 1\n    def b():\n        return inspect.getsource(f)', []),
    ('import inspect\nf = 1\ndef a():\n    f = shape\n    def b():\n        return inspect.getsource(f)', [READ]),
    ('import inspect\nf = shape\ndef a():\n    def b():\n        return inspect.getsource(f)', [READ]),
    ('import os as i\ndef a():\n    import inspect as i\n    def b():\n        return i.getsource(shape)',
     ['i.getsource(shape)']),
    ('import inspect as i\ndef a():\n    import os as i\n    def b():\n        return i.getsource(shape)', []),
    ('import inspect\nf = 1\ndef a():\n    f = shape\n    class C:\n        f = 2\n        def m(self):\n'
     '            return inspect.getsource(f)', [READ]),
    ('import inspect\nf = shape\ndef a():\n    for f in range(2):\n        pass\n    def b():\n'
     '        return inspect.getsource(f)', []),
)
# Calls Python makes in the scope around a function, though they are written on its line: each reads shape().
ENCLOSING = (
    'import inspect\nf = shape\ndef b(f: inspect.getsource(f)):\n    pass',
    'import inspect\nf = shape\ndef b(f) -> inspect.getsource(f):\n    pass',
    'import inspect\nf = shape\ndef b(*f: inspect.getsource(f), **g: int):\n    pass',
    'import inspect\nf = shape\ndef b(*, f: inspect.getsource(f)):\n    pass',
    'import inspect\nf = shape\ndef b(f, /, g: inspect.getsource(f)):\n    pass',
    'import inspect\nf = shape\nasync def b(f) -> inspect.getsource(f):\n    pass',
    'import inspect\nf = shape\ndef b(f=inspect.getsource(f)):\n    pass',
    'import inspect\nf = shape\ndef b(*, f=inspect.getsource(f)):\n    pass',
    'import inspect\nf = shape\nb = lambda f=inspect.getsource(f): f',
    'import inspect\nf = shape\ndef a():\n    @inspect.getsource(f)\n    def b(f):\n        pass',
    'import inspect\nf = shape\nclass C(inspect.getsource(f)):\n    f = 1',
)
# Annotations whose names are bound only inside the function: in the scope around it they read nothing.
NOT_ENCLOSING = (
    'def b(x: i.getsource(shape)):\n    import inspect as i',
    'def b(x) -> i.getsource(shape):\n    import inspect as i',
    'import inspect\ndef b(f: inspect.getsource(f)):\n    f = shape',
    'def b(x=i.getsource(shape)):\n    import inspect as i',
)
# Skips on the two loads skipped_on does not make, with a load that would see each: known misses.
MISSES = {
    'late_final': ("    @unittest.skipIf(sys.version_info.micro > 0 and sys.version_info.releaselevel == 'final', "
                   "'late final')", 99, 'final'),
    'first_candidate': ("    @unittest.skipIf(sys.version_info.micro == 0 and sys.version_info.releaselevel == "
                        "'candidate', 'first candidate')", 0, 'candidate'),
}


def found(module):
    """What the follow-ups 33 check finds in `module`."""
    return followups33.source_reads(ast.parse(module))


def section():
    """The IDS section of docs/ifc.md, its whitespace folded."""
    text = (REPO / 'docs' / 'ifc.md').read_text(encoding='utf-8')
    return ' '.join(text[text.index('## IDS checks'):text.index('## IFC import to BIM-IR')].split())


class StandIns(followups4.TemperatureStandIns, partof.Reporting):
    """The rules of P10-170: they need no IfcOpenShell nor numpy, so they run everywhere; a failure is also a CI
    annotation."""

    def test_except_with_and_match_bindings_shadow_a_target(self):
        for name, body in SHADOWED.items():
            for binding, calls in (('f', []), ('g', [READ])):
                module = f'import inspect\nf = shape\ndef a(x, p):\n{body.format(binding)}'
                with self.subTest(case=name, binding=binding):
                    self.assertEqual(calls, found(module))

    def test_a_middle_scope_is_looked_up_before_the_module(self):
        for module, calls in THREE_SCOPES:
            with self.subTest(module=module):
                self.assertEqual(calls, found(module))

    def test_annotations_defaults_and_decorators_are_read_in_the_enclosing_scope(self):
        for module in ENCLOSING:
            with self.subTest(module=module):
                self.assertEqual([READ], found(module))
        for module in NOT_ENCLOSING:
            with self.subTest(module=module):
                self.assertEqual([], found(module))
        tree = ast.parse((HERE / 'test_ids_unit_followups32.py').read_text(encoding='utf-8'))
        self.assertEqual([], followups33.source_reads(tree))

    def test_the_late_final_and_first_candidate_skips_are_known_misses(self):
        self.assertEqual(((0, 'final'), (99, 'candidate')), followups32.LOADS)
        with tempfile.TemporaryDirectory() as directory:
            for name, (decorator, micro, level) in MISSES.items():
                path = pathlib.Path(directory) / f'{name}.py'
                path.write_text('\n'.join(['import sys', 'import unittest', '', '',
                                           'class StandIns(unittest.TestCase):', '', decorator,
                                           '    def test_it(self):', '        pass', '']), encoding='utf-8')
                with self.subTest(case=name):
                    # Not seen by skipped_on, though a load at that micro and releaselevel skips it.
                    self.assertEqual([], followups32.skipped_on(path, 'StandIns', 'test_it'))
                    for version in followups32.VERSIONS:
                        result = followups32.run_as(path, 'StandIns', 'test_it', (*version, micro, level))
                        self.assertEqual(1, len(result.skipped))

    def test_the_docstrings_name_the_new_rules_and_their_limits(self):
        for function, phrases in (
                (followups33.source_reads, ('`except E as f`', '`with ... as f`', 'a match capture',
                                            'argument and return annotations', 'read in the scope around it',
                                            'from __future__ import annotations', 'type parameters')),
                (followups32.skipped_on, ('a skip keyed on a late micro and a final release together is not seen',
                                          'nor one keyed on micro 0 with a release candidate', 'P10-170'))):
            doc = ' '.join(function.__doc__.split())
            for words in phrases:
                with self.subTest(function=function.__name__, words=words):
                    self.assertIn(words, doc)

    def test_every_line_of_follow_ups_37_wraps_at_120_columns(self):
        for name in ('test_ids_unit_followups37.py', 'test_ids_unit_followups33.py', 'test_ids_unit_followups32.py'):
            lines = (HERE / name).read_text(encoding='utf-8').splitlines()
            with self.subTest(file=name):
                self.assertEqual([], [index + 1 for index, line in enumerate(lines) if len(line) > COLUMNS])

    def test_the_real_tests_still_have_one_reader(self):
        here = (HERE / 'test_ids_unit_followups37.py').read_text(encoding='utf-8')
        self.assertFalse(followups13.reads_si_factor_source(here))
        self.assertEqual(['test_ids_unit_followups13.py'], followups13.si_factor_source_readers(HERE))

    def test_the_ids_section_of_the_ifc_notes_names_the_new_checks(self):
        for words in ('P10-170', '`except E as f`, `with ... as f` or a match capture',
                      'a middle function that binds the name hides the module', 'argument and return annotations',
                      'read in the scope around it', 'nor one keyed on micro 0 with a release candidate',
                      'tests/ifc/test_ids_unit_followups37.py'):
            with self.subTest(words=words):
                self.assertIn(words, section())


if __name__ == '__main__':
    unittest.main()
