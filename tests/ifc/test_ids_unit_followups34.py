"""IDS unit follow-ups 34 (P10-167), on stand-ins.

The follow-ups 32 stand-in for sys.version_info has fields as well as items, so a skip written as
`sys.version_info.minor >= 12` is seen as a skip on 3.12 and later and not on 3.11; sys.hexversion is stood in beside
it, so a skip keyed on `sys.hexversion >= 0x030C0000` is seen the same way. The follow-ups 33 check that follow-ups 32
reads no source of shape() or the tokenize-stop check matches those targets exactly, not any call text containing
'check', and follow-ups 33 imports FOLLOWED and CHECK from follow-ups 32 instead of redefining them."""
import ast
import sys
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
CHECK = followups32.CHECK
LATER = [(3, 12), (3, 13)]
# Skips written over a stand-in test through the fields of the stand-in, or sys.hexversion, and where each skips.
SKIPS = {
    'minor_field': ("    @unittest.skipIf(sys.version_info.minor >= 12, '3.12')", LATER),
    'major_and_minor_fields': ("    @unittest.skipUnless((sys.version_info.major, sys.version_info.minor) < (3, 12), "
                               "'3.11')", LATER),
    'minor_field_3_11': ("    @unittest.skipIf(sys.version_info.minor < 12, '3.11')", [(3, 11)]),
    'hexversion': ("    @unittest.skipIf(sys.hexversion >= 0x030C0000, '3.12')", LATER),
    'hexversion_3_11': ("    @unittest.skipIf(sys.hexversion < 0x030C0000, '3.11')", [(3, 11)]),
    'slice': ("    @unittest.skipIf(sys.version_info[:2] >= (3, 12), '3.12')", LATER),
    'tuple': ("    @unittest.skipIf(sys.version_info >= (3, 12), '3.12')", LATER),
}
# getsource calls on shape() or the tokenize-stop check, each of which the follow-ups 33 check must find.
READS = (
    'inspect.getsource(followups31.shape)',
    'getsource(shape)',
    f'getsource({CHECK})',
    f'inspect.getsource(StandIns.{CHECK})',
    f'inspect.getsource(followups31.StandIns.{CHECK})',
    'inspect.getsource(getattr(followups31.StandIns, CHECK))',
    f"inspect.getsource(getattr(followups31.StandIns, '{CHECK}'))",
)
# getsource calls on other code whose text contains 'check' or 'shape', which it must leave alone.
NOT_READS = (
    'inspect.getsource(self.check_the_wrapping)',
    'inspect.getsource(checker)',
    'inspect.getsource(followups31.shape_of_the_tree)',
    'inspect.getsource(followups33.StandIns.test_the_guard_uses_the_every_python_reader)',
)


def found(call):
    """What the follow-ups 33 check finds in a module that makes `call`."""
    return followups33.source_reads(ast.parse(f'import inspect\nfrom inspect import getsource\n{call}\n'))


class StandIns(followups4.TemperatureStandIns, partof.Reporting):
    """The rules of P10-167: they need no IfcOpenShell nor numpy, so they run everywhere; a failure is also a CI
    annotation."""

    def test_a_skip_on_the_fields_or_hexversion_is_seen(self):
        with tempfile.TemporaryDirectory() as directory:
            for name, (decorator, versions) in SKIPS.items():
                with self.subTest(case=name):
                    path = followups33.stand_in(directory, name, [decorator])
                    self.assertEqual(versions, followups32.skipped_on(path, 'StandIns', 'test_it'))

    def test_a_planted_field_skip_fails_the_guard_on_3_12_and_later(self):
        with tempfile.TemporaryDirectory() as directory:
            for decorator in ("    @unittest.skipIf(sys.version_info.minor >= 12, '3.12')",
                              "    @unittest.skipIf(sys.hexversion >= 0x030C0000, '3.12')"):
                with self.subTest(decorator=decorator.strip()):
                    path = followups33.planted_followed(directory, decorator)
                    self.assertEqual(LATER, followups32.skipped_on(path, 'StandIns', CHECK))

    def test_the_stand_in_is_like_the_real_version_info(self):
        with followups32.as_python((3, 12)):
            self.assertEqual((3, 12), (sys.version_info.major, sys.version_info.minor))
            self.assertEqual((3, 12), sys.version_info[:2])
            self.assertEqual(0x030C0000, sys.hexversion & 0xFFFF0000)
            self.assertTrue((3, 11) < sys.version_info < (3, 13))

    def test_the_no_getsource_check_matches_its_targets_exactly(self):
        for call in READS:
            with self.subTest(call=call):
                self.assertEqual([call], found(call))
        for call in NOT_READS:
            with self.subTest(call=call):
                self.assertEqual([], found(call))
        tree = ast.parse((HERE / 'test_ids_unit_followups32.py').read_text(encoding='utf-8'))
        self.assertEqual([], followups33.source_reads(tree))

    def test_follow_ups_33_imports_followed_and_check_from_follow_ups_32(self):
        self.assertIs(followups32.FOLLOWED, followups33.FOLLOWED)
        tree = ast.parse((HERE / 'test_ids_unit_followups33.py').read_text(encoding='utf-8'))
        assigned = {target.id for node in tree.body if isinstance(node, ast.Assign) for target in node.targets
                    if isinstance(target, ast.Name)}
        self.assertEqual(set(), assigned & {'FOLLOWED', 'CHECK'})
        imported = {(node.module, alias.name) for node in tree.body if isinstance(node, ast.ImportFrom)
                    for alias in node.names}
        for name in ('FOLLOWED', 'CHECK'):
            with self.subTest(name=name):
                self.assertIn(('test_ids_unit_followups32', name), imported)

    def test_every_line_of_follow_ups_34_wraps_at_120_columns(self):
        for name in ('test_ids_unit_followups34.py', 'test_ids_unit_followups33.py', 'test_ids_unit_followups32.py'):
            lines = (HERE / name).read_text(encoding='utf-8').splitlines()
            with self.subTest(file=name):
                self.assertEqual([], [index + 1 for index, line in enumerate(lines) if len(line) > COLUMNS])

    def test_the_real_tests_still_have_one_reader(self):
        here = (HERE / 'test_ids_unit_followups34.py').read_text(encoding='utf-8')
        self.assertFalse(followups13.reads_si_factor_source(here))
        self.assertEqual(['test_ids_unit_followups13.py'], followups13.si_factor_source_readers(HERE))

    def test_the_ids_section_of_the_ifc_notes_names_the_new_checks(self):
        text = (REPO / 'docs' / 'ifc.md').read_text(encoding='utf-8')
        section = ' '.join(text[text.index('## IDS checks'):text.index('## IFC import to BIM-IR')].split())
        for words in ('P10-167', 'the sys.version_info stand-in has fields as well as items',
                      'a skip keyed on sys.hexversion is seen the same way',
                      'matches the shape() and tokenize-stop targets exactly',
                      'follow-ups 33 imports FOLLOWED and CHECK from follow-ups 32',
                      'tests/ifc/test_ids_unit_followups34.py'):
            with self.subTest(words=words):
                self.assertIn(words, section)


if __name__ == '__main__':
    unittest.main()
