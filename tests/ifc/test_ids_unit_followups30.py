"""IDS unit follow-ups 30 (P10-163), on stand-ins.

The check that the comment over the reader has no ragged line lives in follow-ups 28 alone; follow-ups 29 only checks
that it calls ragged_lines. The follow-ups 27 comment_block reader counts a line as writing the plant name as a key
only when the name is a string token of code starting its line and followed by ':', so a docstring or other string
line, or a comment line, that starts with the key is neither the key line nor a duplicate of it. The ragged_lines
docstring says that a short line without '.' is ragged even before a blank comment line, and every line of
test_ids.py wraps at 120 columns, its code unchanged."""
import ast
import inspect
import unittest

import test_ids_partof as partof
import test_ids_unit_followups4 as followups4
import test_ids_unit_followups13 as followups13
import test_ids_unit_followups17 as followups17
import test_ids_unit_followups27 as followups27
import test_ids_unit_followups28 as followups28
import test_ids_unit_followups29 as followups29

HERE = followups17.HERE
REPO = followups17.REPO
COLUMNS = 120
NAME = followups27.NEVER_READS
PLANT_LINE = followups28.PLANT_LINE
OTHER_LINE = followups28.OTHER_LINE
READER_CHECK = 'def test_the_comment_over_the_reader_' + 'has_no_ragged_line('  # split, so this file is not found
QUOTES = '"' * 3
# Plants for comment_block where the key appears in a string or a comment: the source lines and the block it gives.
KEYS_OUTSIDE_CODE = {
    'docstring_line_starting_with_the_key': (
        ['def f():', f'    {QUOTES}A docstring.', f"    '{NAME}': is the plant named below.", f'    {QUOTES}',
         'FOLLOWED = {', '    # Python never gives f SI.', PLANT_LINE, '}'], 'Python never gives f SI.'),
    'docstring_closing_on_the_key_line': (
        [f'{QUOTES}A module docstring.', f"'{NAME}': (body('...'), True),{QUOTES}",
         'FOLLOWED = {', '    # Python never gives f SI.', PLANT_LINE, '}'], 'Python never gives f SI.'),
    'single_quoted_docstring_line': (
        ["'''A docstring.", f"    '{NAME}': is the plant named below.", "'''",
         'FOLLOWED = {', '    # Python never gives f SI.', PLANT_LINE, '}'], 'Python never gives f SI.'),
    'comment_line_writing_the_key': (
        ['FOLLOWED = {', f"    # '{NAME}': once more", '    # Python never gives f SI.', PLANT_LINE, '}'],
        f"'{NAME}': once more Python never gives f SI."),
}
# Plants where the key appears only in strings or comments, or as code twice: the message comment_block must give.
KEYS_MISSING_OR_TWICE = {
    'only_in_a_docstring': ([f'{QUOTES}Doc.', f"    '{NAME}': (body('...'), True),", f'{QUOTES}', OTHER_LINE],
                            f"no line writes '{NAME}' as a key"),
    'only_in_a_comment': ([f"# '{NAME}': (body('...'), True),", OTHER_LINE], f"no line writes '{NAME}' as a key"),
    'twice_as_code_beside_a_docstring': (
        [f'{QUOTES}Doc.', f"'{NAME}': x", f'{QUOTES}', 'FOLLOWED = {', PLANT_LINE, PLANT_LINE, '}'],
        f"2 lines write '{NAME}' as a key"),
    'key_not_starting_its_line': ([f"FOLLOWED = {{'{NAME}': 1}}"], f"no line writes '{NAME}' as a key"),
}
FULL = followups29.FULL
CODE = followups29.CODE


def long_lines(name):
    lines = (HERE / name).read_text(encoding='utf-8').splitlines()
    return [index + 1 for index, line in enumerate(lines) if len(line) > COLUMNS]


class StandIns(followups4.TemperatureStandIns, partof.Reporting):
    """The rules of P10-163: they need no IfcOpenShell nor numpy, so they run everywhere; a failure is also a CI
    annotation."""

    def test_the_reader_comment_check_lives_in_one_file(self):
        found = [path.name for path in sorted(HERE.glob('test_ids*.py'))
                 if READER_CHECK in path.read_text(encoding='utf-8')]
        self.assertEqual(['test_ids_unit_followups28.py'], found)
        self.assertTrue(hasattr(followups29.StandIns, 'test_the_follow_ups_28_check_uses_the_ragged_line_rule'))

    def test_comment_block_skips_keys_in_strings_and_comments(self):
        for name, (lines, block) in KEYS_OUTSIDE_CODE.items():
            with self.subTest(case=name):
                self.assertEqual(block, followups27.comment_block('\n'.join(lines), NAME))

    def test_comment_block_names_keys_missing_from_code_or_written_twice(self):
        for name, (lines, message) in KEYS_MISSING_OR_TWICE.items():
            with self.subTest(case=name):
                with self.assertRaises(AssertionError) as raised:
                    followups27.comment_block('\n'.join(lines), NAME)
                self.assertIn(message, str(raised.exception))

    def test_comment_block_still_raises_rather_than_asserts(self):
        tree = ast.parse(inspect.getsource(followups27.comment_block))
        self.assertEqual([], [node for node in ast.walk(tree) if isinstance(node, ast.Assert)])

    def test_the_comment_block_docstring_names_the_rule(self):
        doc = ' '.join(inspect.getdoc(followups27.comment_block).split())
        # The rule is key_lines' own; the docstring points at it rather than repeating it (P10-166).
        self.assertIn("key_lines' rules", doc)
        self.assertIn('P10-163', doc)

    def test_a_short_line_without_a_period_is_ragged_before_a_blank_line(self):
        for after in ('    #', '', CODE):
            with self.subTest(after=after):
                self.assertEqual(['    # never a'], followups28.ragged_lines([FULL, '    # never a', after]))
        doc = ' '.join(inspect.getdoc(followups28.ragged_lines).split())
        self.assertIn("a short line without '.' is ragged even before a blank comment line", doc)

    def test_every_line_of_test_ids_wraps_at_120_columns(self):
        self.assertEqual([], long_lines('test_ids.py'))

    def test_every_line_of_follow_ups_30_wraps_at_120_columns(self):
        self.assertEqual([], long_lines('test_ids_unit_followups30.py'))

    def test_the_real_tests_still_have_one_reader(self):
        here = (HERE / 'test_ids_unit_followups30.py').read_text(encoding='utf-8')
        self.assertFalse(followups13.reads_si_factor_source(here))
        self.assertEqual(['test_ids_unit_followups13.py'], followups13.si_factor_source_readers(HERE))

    def test_the_ids_section_of_the_ifc_notes_names_the_new_checks(self):
        text = (REPO / 'docs' / 'ifc.md').read_text(encoding='utf-8')
        section = ' '.join(text[text.index('## IDS checks'):text.index('## IFC import to BIM-IR')].split())
        for words in ('P10-163', 'a docstring or comment line that starts with the key is not counted',
                      "a short line without '.' is ragged even before a blank comment line",
                      'every line of test_ids.py wraps at 120 columns', 'tests/ifc/test_ids_unit_followups30.py'):
            with self.subTest(words=words):
                self.assertIn(words, section)


if __name__ == '__main__':
    unittest.main()
