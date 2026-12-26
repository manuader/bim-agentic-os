"""IDS unit follow-ups 35 (P10-168), on stand-ins.

Every target of the follow-ups 33 no-getsource check is read by one of the follow-ups 34 plants, so dropping a target
or a plant fails. That check also sees a getsource call given its target as `object=`, reached through `import inspect
as i` or `from inspect import getsource as gs`, or given a name bound to a target. The follow-ups 32 stand-in for
Python stands in sys.version, platform.python_version() and python_version_tuple() and sys.implementation.version
beside sys.version_info and sys.hexversion, and loads each version at micro 0 and at a late micro, so a skip keyed on
any of them, or on a micro such as `sys.version_info >= (3, 12, 1)`, is seen; releaselevel was then always 'final'
(varied since P10-169)."""
import ast
import pathlib
import platform
import sys
import tempfile
import unittest

import test_ids_partof as partof
import test_ids_unit_followups4 as followups4
import test_ids_unit_followups13 as followups13
import test_ids_unit_followups17 as followups17
import test_ids_unit_followups32 as followups32
import test_ids_unit_followups33 as followups33
import test_ids_unit_followups34 as followups34

HERE = followups17.HERE
REPO = followups17.REPO
COLUMNS = 120
CHECK = followups32.CHECK
LATER = [(3, 12), (3, 13)]
ALL = [(3, 11), (3, 12), (3, 13)]
# Skips keyed on the other ways of telling the version, or on its micro, and the versions each one skips on.
SKIPS = {
    'version_string': ("    @unittest.skipUnless(sys.version.startswith('3.11.'), '3.11')", LATER),
    'version_string_3_11': ("    @unittest.skipIf(sys.version.split()[0] < '3.12', '3.11')", [(3, 11)]),
    'python_version_tuple': ("    @unittest.skipIf(platform.python_version_tuple()[:2] >= ('3', '12'), '3.12')",
                             LATER),
    'python_version': ("    @unittest.skipIf(platform.python_version().startswith('3.11'), '3.11')", [(3, 11)]),
    'implementation': ("    @unittest.skipIf(sys.implementation.version >= (3, 12), '3.12')", LATER),
    'implementation_minor': ("    @unittest.skipIf(sys.implementation.version.minor < 12, '3.11')", [(3, 11)]),
    'micro': ("    @unittest.skipIf(sys.version_info >= (3, 12, 1), '3.12.1')", LATER),
    'micro_3_11': ("    @unittest.skipIf(sys.version_info < (3, 11, 1), '3.11.0')", [(3, 11)]),
    'micro_field': ("    @unittest.skipIf(sys.version_info.micro >= 1, 'not a .0')", ALL),
    'micro_hexversion': ("    @unittest.skipIf(sys.hexversion >= 0x030C01F0, '3.12.1')", LATER),
}
# Skips planted over the follow-ups 31 tokenize-stop check, each of which fails the guard on 3.12 and later.
PLANTED = (
    "    @unittest.skipUnless(sys.version.startswith('3.11.'), '3.11')",
    "    @unittest.skipIf(sys.implementation.version >= (3, 12), '3.12')",
    "    @unittest.skipIf(sys.version_info >= (3, 12, 1), '3.12.1')",
)
# Modules whose last call reads shape() or the tokenize-stop check, which the follow-ups 33 check must find.
READS = (
    'import inspect as i\ni.getsource(followups31.shape)',
    'from inspect import getsource as gs\ngs(shape)',
    'import inspect\ninspect.getsource(object=followups31.shape)',
    f'from inspect import getsource\ngetsource(object=StandIns.{CHECK})',
    'import inspect\nf = followups31.shape\ninspect.getsource(f)',
    'import inspect\ng = followups31.shape\nf = g\ninspect.getsource(f)',
    'import inspect as i\nf = getattr(followups31.StandIns, CHECK)\ni.getsource(object=f)',
    'import inspect\nf: object = followups31.shape\ninspect.getsource(f)',
)
# Modules whose last call reads other code or is not inspect's getsource, which it must leave alone.
NOT_READS = (
    'import inspect as i\ni.getsource(checker)',
    'import inspect\ninspect.getsource(object=checker)',
    'import inspect\nf = followups31.shape_of_the_tree\ninspect.getsource(f)',
    'import os as i\ni.getsource(followups31.shape)',
    'import inspect\ninspect.getsourcefile(followups31.shape)',
)


def stand_in(directory, name, decorator):
    """A test module in `directory`, importing platform as well, whose one test carries `decorator`."""
    path = pathlib.Path(directory) / f'{name}.py'
    path.write_text('\n'.join(['import platform', 'import sys', 'import unittest', '', '',
                               'class StandIns(unittest.TestCase):', '', decorator, '    def test_it(self):',
                               '        pass', '']), encoding='utf-8')
    return path


def last_call(module):
    """What the follow-ups 33 check finds in `module`."""
    return followups33.source_reads(ast.parse(module))


class StandIns(followups4.TemperatureStandIns, partof.Reporting):
    """The rules of P10-168: they need no IfcOpenShell nor numpy, so they run everywhere; a failure is also a CI
    annotation."""

    def test_every_target_of_the_no_getsource_check_is_planted(self):
        planted = set()
        for call in followups34.READS:
            node = ast.parse(call).body[0].value
            planted.update(ast.unparse(arg) for arg in node.args)
        self.assertEqual(followups33.TARGETS, planted)
        self.assertIn(f'getsource({CHECK})', followups34.READS)
        self.assertIn(f'inspect.getsource(StandIns.{CHECK})', followups34.READS)

    def test_the_no_getsource_check_sees_keywords_aliases_and_bound_names(self):
        for module in READS:
            with self.subTest(module=module):
                self.assertEqual([module.splitlines()[-1]], last_call(module))
        for module in NOT_READS:
            with self.subTest(module=module):
                self.assertEqual([], last_call(module))
        tree = ast.parse((HERE / 'test_ids_unit_followups32.py').read_text(encoding='utf-8'))
        self.assertEqual([], followups33.source_reads(tree))

    def test_a_skip_on_the_version_string_implementation_or_micro_is_seen(self):
        with tempfile.TemporaryDirectory() as directory:
            for name, (decorator, versions) in SKIPS.items():
                with self.subTest(case=name):
                    path = stand_in(directory, name, decorator)
                    self.assertEqual(versions, followups32.skipped_on(path, 'StandIns', 'test_it', ALL))

    def test_a_planted_string_implementation_or_micro_skip_fails_the_guard(self):
        with tempfile.TemporaryDirectory() as directory:
            for decorator in PLANTED:
                with self.subTest(decorator=decorator.strip()):
                    path = followups33.planted_followed(directory, decorator)
                    self.assertEqual(LATER, followups32.skipped_on(path, 'StandIns', CHECK, ALL))

    def test_the_stand_in_tells_the_version_every_way(self):
        real = (sys.version, platform.python_version(), platform.python_version_tuple(), sys.implementation.version)
        for micro in followups32.MICROS:
            with self.subTest(micro=micro), followups32.as_python((3, 12, micro)):
                self.assertEqual((3, 12, micro, 'final'), tuple(sys.version_info[:4]))
                self.assertEqual(f'3.12.{micro}', sys.version.split()[0])
                self.assertEqual(f'3.12.{micro}', platform.python_version())
                self.assertEqual(('3', '12', str(micro)), platform.python_version_tuple())
                self.assertEqual(sys.version_info, sys.implementation.version)
                self.assertEqual(0x030C0000 | micro << 8 | 0xF0, sys.hexversion)
        with followups32.as_python((3, 11)):
            self.assertEqual((3, 11, 0), tuple(sys.version_info[:3]))
        self.assertEqual(real, (sys.version, platform.python_version(), platform.python_version_tuple(),
                                sys.implementation.version))
        self.assertEqual(0, followups32.MICROS[0])
        self.assertGreater(followups32.MICROS[-1], 1)

    def test_the_stand_in_docstring_names_what_it_stands_in(self):
        doc = ' '.join(followups32.as_python.__doc__.split())
        for words in ('sys.version', 'platform.python_version()', 'python_version_tuple()',
                      'sys.implementation.version', "releaselevel 'final' when left out", 'LOADS'):
            with self.subTest(words=words):
                self.assertIn(words, doc)
        doc = ' '.join(followups33.source_reads.__doc__.split())
        for words in ('object=', 'import inspect as i', 'a name bound to'):
            with self.subTest(words=words):
                self.assertIn(words, doc)

    def test_every_line_of_follow_ups_35_wraps_at_120_columns(self):
        for name in ('test_ids_unit_followups35.py', 'test_ids_unit_followups34.py', 'test_ids_unit_followups33.py',
                     'test_ids_unit_followups32.py'):
            lines = (HERE / name).read_text(encoding='utf-8').splitlines()
            with self.subTest(file=name):
                self.assertEqual([], [index + 1 for index, line in enumerate(lines) if len(line) > COLUMNS])

    def test_the_real_tests_still_have_one_reader(self):
        here = (HERE / 'test_ids_unit_followups35.py').read_text(encoding='utf-8')
        self.assertFalse(followups13.reads_si_factor_source(here))
        self.assertEqual(['test_ids_unit_followups13.py'], followups13.si_factor_source_readers(HERE))

    def test_the_ids_section_of_the_ifc_notes_names_the_new_checks(self):
        text = (REPO / 'docs' / 'ifc.md').read_text(encoding='utf-8')
        section = ' '.join(text[text.index('## IDS checks'):text.index('## IFC import to BIM-IR')].split())
        for words in ('P10-168',
                      'every target of the follow-ups 33 no-getsource check is read by a follow-ups 34 plant',
                      'given its target as `object=`', '`import inspect as i`', 'a name bound to a target',
                      'sys.version, platform.python_version() and python_version_tuple() and '
                      'sys.implementation.version', 'at micro 0 and at a late micro',
                      '`sys.version_info >= (3, 12, 1)`', "releaselevel was then always 'final', varied since P10-169",
                      'tests/ifc/test_ids_unit_followups35.py'):
            with self.subTest(words=words):
                self.assertIn(words, section)


if __name__ == '__main__':
    unittest.main()
