"""IDS unit follow-ups 28 (P10-161), on stand-ins.

Since P10-160 the follow-ups 13 guard reads a starred written tuple or list inside a set as a set. That also holds
through starred tuples or lists: a tuple or list is followed when it is starred, directly or through starred tuples or
lists, in a set (`x, f = {*(*(*xs, SI),)}` lets f take SI, planted True), while the same chain starred in a written
tuple stays out of scope. The comment over the reader and the IFC notes say so; the comment's short ragged line is
rewrapped, so each of its lines runs between 100 and 120 columns but at a paragraph end. The follow-ups 27 check that
the over-approximation plant says Python never reads it now reads the plant's own comment block, not a fixed window
of 240 characters, and the P10-160 conditional is quoted with its parentheses (`f, = {*((SI,) if xs else ())}`), as
Python reads it, wherever it appears."""
import inspect
import re
import time
import unittest

import test_ids_partof as partof
import test_ids_unit_followups4 as followups4
import test_ids_unit_followups13 as followups13
import test_ids_unit_followups17 as followups17
import test_ids_unit_followups21 as followups21
import test_ids_unit_followups25 as followups25
import test_ids_unit_followups26 as followups26
import test_ids_unit_followups27 as followups27

HERE = followups17.HERE
REPO = followups17.REPO
GET = followups17.GET
SI = followups17.SI
OTHER = followups17.OTHER
body = followups17.body
run = followups26.run
comment_block = followups27.comment_block
COLUMNS = 120
SHORTEST = 100  # columns of a comment line over the reader that does not end a paragraph
BOUND = 1.0  # seconds for one text
NEVER_READS = followups27.NEVER_READS
CHAIN = 'a tuple or list is followed when it is starred, directly or through starred tuples or lists, in a set'
# The P10-160 conditional without the parentheses Python needs around it, as SI, {SI} or the name it stands for.
BOARD_FORM = re.compile(r'\{\*\((?:SI|\{SI\}|self\.ids\._si_factor),\) if')

# Each planted text and whether the guard must take it as reading the source of _si_factor.
FOLLOWED = {
    'leaf_through_two_starred_tuples_in_a_set': (body(f'x, f = {{*(*(*xs, {SI}),)}}', f'{GET}(f)'), True),
    'other_leaf_through_them': (body(f'x, f = {{*(*(*xs, {SI}),)}}', f'{GET}(x)'), True),
    'through_a_starred_list_and_tuple': (body(f'x, f = {{*[*(*xs, {SI})]}}', f'{GET}(f)'), True),
    'through_three_starred_tuples': (body(f'x, f = {{*(*(*(*xs, {SI}),),)}}', f'{GET}(f)'), True),
    'starred_target_through_them': (body(f'*_, f = {{*(*(*xs, {SI}),)}}', f'{GET}(f)'), True),
    'for_over_them': (body(f'for f in {{*(*(*xs, {SI}),)}}:', f'    {GET}(f)'), True),
}
# Lookalikes, planted with what the guard gives.
NOT_FOLLOWED = {
    'the_same_chain_in_a_tuple': (body(f'x, f = (*(*(*xs, {SI}),),)', f'{GET}(f)'), False),
    'the_same_chain_in_a_list': (body(f'x, f = [*(*(*xs, {SI}),)]', f'{GET}(f)'), False),
    'the_chain_without_it': (body(f'x, f = {{*(*(*xs, {OTHER}),)}}', f'{GET}(f)'), False),
    'the_chain_ends_an_alias': (body(f'f = {SI}', f'x, f = {{*(*(*xs, {OTHER}),)}}', f'{GET}(f)'), False),
}
CASES = (FOLLOWED, NOT_FOLLOWED)
# Plants for the comment block reader: the lines over the plant line and whether 'Python never' is read in its block.
PLANT_LINE = f"    '{NEVER_READS}': (body('...'), True),"
OTHER_LINE = "    'other': (body('...'), True),"
LONG = ['    # ' + 'and each leaf from the starred set on takes any element of it. ' * 2] * 4
BLOCKS = {
    'the_comment_as_written': ([OTHER_LINE, '    # More than Python: Python never gives f SI.'], True),
    'reflowed_across_lines': (['    # More than Python: each leaf takes any, so Python', '    #     never gives f SI.'],
                              True),
    'long_comment_past_240_characters': (['    # Python never gives f SI.'] + LONG, True),
    'python_never_removed': (['    # More than Python: f is a or b, never SI.'], False),
    'python_never_only_over_another_plant': (['    # Python never gives f SI.', OTHER_LINE], False),
}


def ragged_lines(lines):
    """The comment lines of `lines` past 120 columns, or under 100 columns but at the end of a paragraph: a line ending
    in '.' whose next line is a blank comment line or no comment at all, or the last line (P10-162). Both parts are
    needed, so a short line without '.' is ragged even before a blank comment line, a blank line or code (P10-163)."""
    ragged = []
    for index, line in enumerate(lines):
        if not line.strip().startswith('#') or line.strip() == '#':
            continue
        after = lines[index + 1].strip() if index + 1 < len(lines) else ''
        end = line.endswith('.') and (after == '#' or not after.startswith('#'))
        if len(line) > COLUMNS or (len(line) < SHORTEST and not end):
            ragged.append(line)
    return ragged


def comment_lines(function):
    return [line for line in inspect.getsource(function).splitlines() if line.strip().startswith('#')]


class StandIns(followups4.TemperatureStandIns, partof.Reporting):
    """The rules of P10-161: they need no IfcOpenShell nor numpy, so they run everywhere; a failure is also a CI
    annotation."""

    planted = followups17.StandIns.planted

    def test_a_tuple_starred_through_starred_tuples_in_a_set_is_followed(self):
        self.planted(FOLLOWED)

    def test_lookalikes_are_planted_with_their_result(self):
        self.planted(NOT_FOLLOWED)

    def test_python_reads_as_the_plants_say(self):
        """Python's own reading: the chain starred in a set spreads xs and SI into the set, so f may take SI; in a
        tuple it does too, which the guard leaves out of scope, as the comment over the reader names."""
        self.assertEqual([8], run(FOLLOWED['leaf_through_two_starred_tuples_in_a_set'][0]))
        self.assertEqual([8], run(FOLLOWED['through_three_starred_tuples'][0]))
        self.assertEqual([8], run(FOLLOWED['other_leaf_through_them'][0], xs=(9,)))
        self.assertEqual([8], run(NOT_FOLLOWED['the_same_chain_in_a_tuple'][0]))
        self.assertNotIn(8, run(NOT_FOLLOWED['the_chain_without_it'][0]))

    def test_the_comment_block_reader_is_planted(self):
        for name, (over, reads) in BLOCKS.items():
            with self.subTest(case=name):
                source = '\n'.join(['FOLLOWED = {'] + over + [PLANT_LINE, '}'])
                self.assertEqual(reads, 'Python never' in comment_block(source, NEVER_READS))
        self.assertGreater(len(' '.join(BLOCKS['long_comment_past_240_characters'][0])), 240)

    def test_the_follow_ups_27_check_reads_the_comment_block(self):
        check = inspect.getsource(followups27.StandIns.test_the_over_approximation_plant_says_python_never_reads_it)
        self.assertIn('comment_block(source, NEVER_READS)', check)
        self.assertNotIn('240', check)

    def test_the_comment_over_the_reader_names_the_chain(self):
        comment = ' '.join(line.strip()[2:] for line in comment_lines(followups13.reads_si_factor_source))
        for words in ('P10-161', CHAIN, '{*(*(*xs, SI),)}'):
            with self.subTest(words=words):
                self.assertIn(words, comment)

    def test_the_comment_over_the_reader_has_no_ragged_line(self):
        """Each comment line over the reader runs between 100 and 120 columns, but one that ends a paragraph: it ends in
        '.' and the next comment line is blank or its block ends (P10-162)."""
        reader = followups13.reads_si_factor_source  # kept off the line below, which the guard's text check reads
        self.assertEqual([], ragged_lines(inspect.getsource(reader).splitlines()))

    def test_the_conditional_is_quoted_with_its_parentheses(self):
        paths = sorted(HERE.glob('test_ids*.py')) + [REPO / 'docs' / 'ifc.md']
        found = [path.name for path in paths if BOARD_FORM.search(path.read_text(encoding='utf-8'))]
        self.assertEqual([], found)
        for text, found in (('f, = {*(SI,' + ') if xs else ()}', True), ('f, = {*((SI,) if xs else ())}', False),
                            ("f'f, = {{*({SI}," + ") if xs else ()}}'", True)):
            with self.subTest(text=text):
                self.assertEqual(found, bool(BOARD_FORM.search(text.replace('{{', '{'))))

    def test_chains_starred_deep_in_a_set_stay_fast(self):
        """Starred tuples with a starred name nested 5 deep, each starred again, in a set over 9 names, under 1 s."""
        inner = ', '.join(followups25.NAMES)
        for _ in range(5):
            inner = f'*(*(*xs, {inner}),)'
        start = time.perf_counter()
        self.assertTrue(followups13.reads_si_factor_source(body(f'x, f = {{{inner}}}', f'{GET}(f)')))
        self.assertLess(time.perf_counter() - start, BOUND)

    def test_every_line_of_follow_ups_28_wraps_at_120_columns(self):
        lines = (HERE / 'test_ids_unit_followups28.py').read_text(encoding='utf-8').splitlines()
        self.assertEqual([], [index + 1 for index, line in enumerate(lines) if len(line) > COLUMNS])

    def test_no_plant_is_caught_by_the_text_check_alone(self):
        for cases in CASES:
            for name, (text, _) in cases.items():
                with self.subTest(case=name):
                    compile(text, name, 'exec')
                    lines = text.splitlines()
                    self.assertFalse(any('getsource' + '(' in line and followups21.NAME in line for line in lines))

    def test_the_real_tests_still_have_one_reader(self):
        here = (HERE / 'test_ids_unit_followups28.py').read_text(encoding='utf-8')
        self.assertFalse(followups13.reads_si_factor_source(here))
        self.assertEqual(['test_ids_unit_followups13.py'], followups13.si_factor_source_readers(HERE))

    def test_the_ids_section_of_the_ifc_notes_names_the_chain(self):
        text = (REPO / 'docs' / 'ifc.md').read_text(encoding='utf-8')
        section = ' '.join(text[text.index('## IDS checks'):text.index('## IFC import to BIM-IR')].split())
        for words in ('P10-161', CHAIN, '{*(*(*xs, SI),)}', 'tests/ifc/test_ids_unit_followups28.py'):
            with self.subTest(words=words):
                self.assertIn(words, section)


if __name__ == '__main__':
    unittest.main()
