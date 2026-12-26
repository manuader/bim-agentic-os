"""IDS unit follow-ups 36 (P10-169), on stand-ins.

The follow-ups 33 no-getsource check sees a target bound by tuple unpacking, by a walrus or as a for target, inspect
or its getsource bound by assignment (`i = inspect`), and getsourcelines as well as getsource; names are looked up per
scope, as Python does, so an alias imported in one function does not count in another. The follow-ups 32 stand-in for
Python also varies releaselevel: skipped_on loads each version as a first final release and as a late release
candidate, two loads a version, so a skip keyed on `sys.version_info.releaselevel != 'final'` is seen."""
import ast
import pathlib
import platform
import sys
import tempfile
import unittest
from unittest import mock

import test_ids_partof as partof
import test_ids_unit_followups4 as followups4
import test_ids_unit_followups13 as followups13
import test_ids_unit_followups17 as followups17
import test_ids_unit_followups32 as followups32
import test_ids_unit_followups33 as followups33

HERE = followups17.HERE
REPO = followups17.REPO
COLUMNS = 120
CHECK = followups32.CHECK
ALL = [(3, 11), (3, 12), (3, 13)]
LATER = [(3, 12), (3, 13)]
# Modules reading shape() or the tokenize-stop check, and the one call the follow-ups 33 check must find in each.
READS = (
    ('import inspect\nf, g = followups31.shape, 1\ninspect.getsource(f)', 'inspect.getsource(f)'),
    ('import inspect\n[f, (g, h)] = (1, (2, followups31.shape))\ninspect.getsource(h)', 'inspect.getsource(h)'),
    ('import inspect\nprint(f := followups31.shape)\ninspect.getsource(f)', 'inspect.getsource(f)'),
    ('import inspect\nif (f := shape):\n    inspect.getsource(object=f)', 'inspect.getsource(object=f)'),
    ('import inspect\nfor f in (1, followups31.shape):\n    inspect.getsource(f)', 'inspect.getsource(f)'),
    ('import inspect\n[inspect.getsource(f) for f in [shape]]', 'inspect.getsource(f)'),
    ('import inspect\ni = inspect\ni.getsource(followups31.shape)', 'i.getsource(followups31.shape)'),
    ('import inspect as j\ni = j\nk = i\nk.getsource(shape)', 'k.getsource(shape)'),
    ('import inspect\ngs = inspect.getsource\ngs(shape)', 'gs(shape)'),
    ('import inspect\ninspect.getsourcelines(followups31.shape)', 'inspect.getsourcelines(followups31.shape)'),
    ('from inspect import getsourcelines\ngetsourcelines(object=shape)', 'getsourcelines(object=shape)'),
    (f'getsourcelines(StandIns.{CHECK})', f'getsourcelines(StandIns.{CHECK})'),
    ('import inspect as i\ndef a():\n    return i.getsource(shape)', 'i.getsource(shape)'),
    ('def a():\n    import inspect as i\n    return i.getsource(shape)', 'i.getsource(shape)'),
    ('def a():\n    f = shape\n    def b():\n        import inspect as i\n        return i.getsource(f)',
     'i.getsource(f)'),
)
# Modules whose getsource-like calls read other code or are not inspect's, which it must leave alone.
NOT_READS = (
    'import inspect\nf, g = 1, followups31.shape\ninspect.getsource(f)',
    'import inspect\nfor f in (1, 2):\n    inspect.getsource(f)',
    'import inspect\nf, g, h = followups31.shape, 1\ninspect.getsource(f)',
    'import inspect\nprint(f := followups31.shape_of_the_tree)\ninspect.getsource(f)',
    'import inspect\ni = os\ni.getsource(shape)',
    'import inspect\ninspect.getsourcefile(followups31.shape)',
    'def getsource(x):\n    return x\ngetsource(shape)',
    'import inspect as getsource\ngetsource(shape)',
)
# Modules where the alias is bound in another scope than the call, which a module-wide collection would count.
OTHER_SCOPES = (
    'def a():\n    import inspect as i\ndef b(i):\n    return i.getsource(shape)',
    'def a():\n    import inspect as i\ndef b():\n    import os as i\n    return i.getsource(shape)',
    'def a():\n    import inspect as i\ni.getsource(shape)',
    'class C:\n    import inspect as i\n    def m(self):\n        return i.getsource(shape)',
    'def a():\n    f = shape\ndef b():\n    import inspect\n    return inspect.getsource(f)',
    'import inspect\ndef a(inspect):\n    return inspect.getsource(shape)',
)
# Skips keyed on the releaselevel (or the serial), and the versions each one skips on.
SKIPS = {
    'releaselevel': ("    @unittest.skipIf(sys.version_info.releaselevel != 'final', 'pre-release')", ALL),
    'releaselevel_item': ("    @unittest.skipUnless(sys.version_info[3] == 'final', 'pre-release')", ALL),
    'serial': ("    @unittest.skipIf(sys.version_info.serial > 0, 'pre-release')", ALL),
    'hexversion_level': ("    @unittest.skipIf(sys.hexversion & 0xF0 != 0xF0, 'pre-release')", ALL),
    'version_string': ("    @unittest.skipIf('rc' in sys.version.split()[0], 'pre-release')", ALL),
    'python_version': ("    @unittest.skipIf('rc' in platform.python_version(), 'pre-release')", ALL),
    'final_only_on_3_12': ("    @unittest.skipIf(sys.version_info >= (3, 12, 0, 'final'), '3.12')", LATER),
}
# Skips planted over the follow-ups 31 tokenize-stop check, each of which fails the guard on every Python.
PLANTED = (
    "    @unittest.skipIf(sys.version_info.releaselevel != 'final', 'pre-release')",
    "    @unittest.skipIf(sys.version_info[3] == 'candidate', 'pre-release')",
)


def found(module):
    """What the follow-ups 33 check finds in `module`."""
    return followups33.source_reads(ast.parse(module))


def stand_in(directory, name, decorator):
    """A test module in `directory`, importing platform as well, whose one test carries `decorator`."""
    path = pathlib.Path(directory) / f'{name}.py'
    path.write_text('\n'.join(['import platform', 'import sys', 'import unittest', '', '',
                               'class StandIns(unittest.TestCase):', '', decorator, '    def test_it(self):',
                               '        pass', '']), encoding='utf-8')
    return path


def section():
    """The IDS section of docs/ifc.md, its whitespace folded."""
    text = (REPO / 'docs' / 'ifc.md').read_text(encoding='utf-8')
    return ' '.join(text[text.index('## IDS checks'):text.index('## IFC import to BIM-IR')].split())


class StandIns(followups4.TemperatureStandIns, partof.Reporting):
    """The rules of P10-169: they need no IfcOpenShell nor numpy, so they run everywhere; a failure is also a CI
    annotation."""

    def test_the_no_getsource_check_sees_unpacking_walrus_for_and_assigned_aliases(self):
        for module, call in READS:
            with self.subTest(module=module):
                self.assertEqual([call], found(module))
        for module in NOT_READS:
            with self.subTest(module=module):
                self.assertEqual([], found(module))
        tree = ast.parse((HERE / 'test_ids_unit_followups32.py').read_text(encoding='utf-8'))
        self.assertEqual([], followups33.source_reads(tree))

    def test_the_inspect_alias_is_collected_per_scope(self):
        for module in OTHER_SCOPES:
            with self.subTest(module=module):
                self.assertEqual([], found(module))

    def test_a_releaselevel_skip_is_seen(self):
        with tempfile.TemporaryDirectory() as directory:
            for name, (decorator, versions) in SKIPS.items():
                with self.subTest(case=name):
                    path = stand_in(directory, name, decorator)
                    self.assertEqual(versions, followups32.skipped_on(path, 'StandIns', 'test_it', ALL))

    def test_a_planted_releaselevel_skip_fails_the_guard(self):
        self.assertEqual([], followups32.skipped_on(followups33.FOLLOWED, 'StandIns', CHECK))
        with tempfile.TemporaryDirectory() as directory:
            for decorator in PLANTED:
                with self.subTest(decorator=decorator.strip()):
                    path = followups33.planted_followed(directory, decorator)
                    self.assertEqual(followups32.VERSIONS, followups32.skipped_on(path, 'StandIns', CHECK))

    def test_the_stand_in_tells_a_release_candidate_every_way(self):
        real = (sys.version_info, sys.hexversion, sys.version, platform.python_version())
        with followups32.as_python((3, 12, 99, 'candidate')):
            self.assertEqual((3, 12, 99, 'candidate', 1), tuple(sys.version_info))
            self.assertEqual('candidate', sys.version_info.releaselevel)
            self.assertEqual(1, sys.version_info.serial)
            self.assertEqual(0x030C63C1, sys.hexversion)
            self.assertEqual('3.12.99rc1', sys.version.split()[0])
            self.assertEqual('3.12.99rc1', platform.python_version())
            self.assertEqual(('3', '12', '99rc1'), platform.python_version_tuple())
            self.assertEqual(sys.version_info, sys.implementation.version)
        with followups32.as_python((3, 12, 1)):
            self.assertEqual((3, 12, 1, 'final', 0), tuple(sys.version_info))
            self.assertEqual(0x030C01F0, sys.hexversion)
        self.assertEqual(real, (sys.version_info, sys.hexversion, sys.version, platform.python_version()))

    def test_skipped_on_loads_each_version_once_a_load(self):
        self.assertEqual(((0, 'final'), (99, 'candidate')), followups32.LOADS)
        result = mock.Mock(skipped=[])
        with mock.patch.object(followups32, 'run_as', return_value=result) as run_as:
            self.assertEqual([], followups32.skipped_on(followups33.FOLLOWED, 'StandIns', CHECK, ALL))
        self.assertEqual([(*version, micro, level) for version in ALL for micro, level in followups32.LOADS],
                         [call.args[3] for call in run_as.call_args_list])

    def test_the_docstrings_name_the_new_rules_and_their_limits(self):
        for function, phrases in (
                (followups33.source_reads, ('tuple unpacking', 'a walrus', 'a for target', '`i = inspect`',
                                            'getsourcelines', 'per scope', 'comprehension', 'global and nonlocal',
                                            'object=', 'import inspect as i', 'a name bound to')),
                (followups32.as_python, ('releaselevel', "'candidate'", 'sys.version', 'sys.implementation.version',
                                         'python_version_tuple()')),
                (followups32.skipped_on, ('two loads a version', 'twice the cost of one', ' ms ',
                                          'a skip keyed on a late micro and a final release together is not seen'))):
            doc = ' '.join(function.__doc__.split())
            for words in phrases:
                with self.subTest(function=function.__name__, words=words):
                    self.assertIn(words, doc)

    def test_every_line_of_follow_ups_36_wraps_at_120_columns(self):
        for name in ('test_ids_unit_followups36.py', 'test_ids_unit_followups35.py', 'test_ids_unit_followups33.py',
                     'test_ids_unit_followups32.py'):
            lines = (HERE / name).read_text(encoding='utf-8').splitlines()
            with self.subTest(file=name):
                self.assertEqual([], [index + 1 for index, line in enumerate(lines) if len(line) > COLUMNS])

    def test_the_real_tests_still_have_one_reader(self):
        here = (HERE / 'test_ids_unit_followups36.py').read_text(encoding='utf-8')
        self.assertFalse(followups13.reads_si_factor_source(here))
        self.assertEqual(['test_ids_unit_followups13.py'], followups13.si_factor_source_readers(HERE))

    def test_the_ids_section_of_the_ifc_notes_names_the_new_checks(self):
        for words in ('P10-169', 'a target bound by tuple unpacking, by a walrus or as a for target',
                      '`i = inspect`', 'getsourcelines', 'names are looked up per scope',
                      'a first final release and as a late release candidate',
                      "`sys.version_info.releaselevel != 'final'`", 'two loads a version',
                      'tests/ifc/test_ids_unit_followups36.py'):
            with self.subTest(words=words):
                self.assertIn(words, section())


if __name__ == '__main__':
    unittest.main()
