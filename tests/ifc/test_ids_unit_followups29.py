"""IDS unit follow-ups 29 (P10-162), on stand-ins.

The follow-ups 27 comment_block reader says plainly what is wrong when the plant name is written as a key on no line,
or on more than one, instead of a bare StopIteration or the block of the first line; it raises, so it says so under
python -O too. The follow-ups 28 rule on the comment over the reader takes a short line as the end of a paragraph only
when it ends in '.' and the next comment line is blank or its block ends: a short line ending in '.' in the middle of
a paragraph is ragged. The comment over the reader marks its paragraph ends that way, and every line of follow-ups 13,
code, comments and docstrings, wraps at 120 columns, its code unchanged (the guard reads the same tree)."""
import ast
import inspect
import unittest

import test_ids_partof as partof
import test_ids_unit_followups4 as followups4
import test_ids_unit_followups13 as followups13
import test_ids_unit_followups17 as followups17
import test_ids_unit_followups27 as followups27
import test_ids_unit_followups28 as followups28

HERE = followups17.HERE
REPO = followups17.REPO
COLUMNS = 120
NAME = followups27.NEVER_READS
PLANT_LINE = followups28.PLANT_LINE
OTHER_LINE = followups28.OTHER_LINE
# Plants for the key checks of comment_block: the source lines and the message it must give.
KEYS = {
    'no_line_writes_the_key': (['FOLLOWED = {', '    # Python never gives f SI.', OTHER_LINE, '}'],
                               f"no line writes '{NAME}' as a key"),
    'two_lines_write_the_key': (['FOLLOWED = {', '    # Python never gives f SI.', PLANT_LINE, PLANT_LINE, '}'],
                                f"2 lines write '{NAME}' as a key"),
    'three_lines_write_the_key': (['    # Python never.', PLANT_LINE, OTHER_LINE, PLANT_LINE, PLANT_LINE],
                                  f"3 lines write '{NAME}' as a key"),
}
FULL = '    # ' + 'each leaf from the starred set on takes any element of it, more than Python gives it, so it is'
SHORT = '    # never a missed read.'
CODE = '    imports = []'
# Plants for the ragged-line rule: the source lines and the lines it must find ragged.
RAGGED = {
    'short_end_before_a_blank_comment_line': ([FULL, SHORT, '    #', FULL, SHORT], []),
    'short_end_at_the_end_of_its_block': ([FULL, SHORT, CODE, FULL, SHORT], []),
    'short_end_at_the_end_of_the_source': ([FULL, SHORT], []),
    'short_end_before_a_blank_line': ([FULL, SHORT, '', FULL, SHORT], []),
    'short_line_ending_in_a_period_mid_paragraph': ([FULL, SHORT, FULL, SHORT], [SHORT]),
    'short_line_without_a_period_at_a_block_end': ([FULL, '    # never a missed read', CODE],
                                                   ['    # never a missed read']),
    'short_line_without_a_period_mid_paragraph': ([FULL, '    # never a', FULL, SHORT], ['    # never a']),
    'line_past_120_columns': ([FULL + ' and still more words here.', SHORT], [FULL + ' and still more words here.']),
    'blank_comment_lines_alone': (['    #', '    #', CODE], []),
}


class StandIns(followups4.TemperatureStandIns, partof.Reporting):
    """The rules of P10-162: they need no IfcOpenShell nor numpy, so they run everywhere; a failure is also a CI
    annotation."""

    def test_comment_block_says_when_the_key_line_is_missing_or_written_again(self):
        for name, (lines, message) in KEYS.items():
            with self.subTest(case=name):
                with self.assertRaises(AssertionError) as raised:
                    followups27.comment_block('\n'.join(lines), NAME)
                self.assertIn(message, str(raised.exception))
        self.assertEqual('Python never gives f SI.', followups27.comment_block(
            '\n'.join(['FOLLOWED = {', '    # Python never gives f SI.', PLANT_LINE, '}']), NAME))

    def test_comment_block_raises_rather_than_asserts(self):
        """An assert statement is dropped under python -O, so the key checks raise AssertionError themselves."""
        tree = ast.parse(inspect.getsource(followups27.comment_block))
        self.assertEqual([], [node for node in ast.walk(tree) if isinstance(node, ast.Assert)])
        self.assertTrue(any(isinstance(node, ast.Raise) for node in ast.walk(tree)))

    def test_the_ragged_line_rule_is_planted(self):
        for name, (lines, ragged) in RAGGED.items():
            with self.subTest(case=name):
                self.assertEqual(ragged, followups28.ragged_lines(lines))
        self.assertTrue(followups28.SHORTEST <= len(FULL) <= COLUMNS)
        self.assertLess(len(SHORT), followups28.SHORTEST)

    def test_the_follow_ups_28_check_uses_the_ragged_line_rule(self):
        check = inspect.getsource(followups28.StandIns.test_the_comment_over_the_reader_has_no_ragged_line)
        self.assertIn('ragged_lines(', check)
        self.assertNotIn("endswith('.')", check)

    def test_the_comment_over_the_reader_has_no_ragged_line(self):
        reader = followups13.reads_si_factor_source  # kept off the line below, which the guard's text check reads
        self.assertEqual([], followups28.ragged_lines(inspect.getsource(reader).splitlines()))

    def test_every_line_of_follow_ups_13_wraps_at_120_columns(self):
        lines = (HERE / 'test_ids_unit_followups13.py').read_text(encoding='utf-8').splitlines()
        self.assertEqual([], [index + 1 for index, line in enumerate(lines) if len(line) > COLUMNS])

    def test_every_line_of_follow_ups_29_wraps_at_120_columns(self):
        lines = (HERE / 'test_ids_unit_followups29.py').read_text(encoding='utf-8').splitlines()
        self.assertEqual([], [index + 1 for index, line in enumerate(lines) if len(line) > COLUMNS])

    def test_the_real_tests_still_have_one_reader(self):
        here = (HERE / 'test_ids_unit_followups29.py').read_text(encoding='utf-8')
        self.assertFalse(followups13.reads_si_factor_source(here))
        self.assertEqual(['test_ids_unit_followups13.py'], followups13.si_factor_source_readers(HERE))

    def test_the_ids_section_of_the_ifc_notes_names_the_new_checks(self):
        text = (REPO / 'docs' / 'ifc.md').read_text(encoding='utf-8')
        section = ' '.join(text[text.index('## IDS checks'):text.index('## IFC import to BIM-IR')].split())
        for words in ('P10-162', 'a short line ends a paragraph only when the next comment line is blank or its block',
                      'every line of follow-ups 13 wraps at 120 columns', 'tests/ifc/test_ids_unit_followups29.py'):
            with self.subTest(words=words):
                self.assertIn(words, section)


if __name__ == '__main__':
    unittest.main()
