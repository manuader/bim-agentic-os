"""IDS unit follow-ups 22 (P10-155), on stand-ins.

The follow-ups 13 guard on tests that read the source of _si_factor expanded a for over a zip of written sequences into
every combination of the options of its columns at each position: 5 columns of 10 pairs a dict may shorten gave 10**5
combinations at the first position and took about 9 s. Since P10-155 a position past ZIP_ROWS combinations gives as many
tuples as its longest options hold, the i-th taking the i-th option of each column, so each target leaf still takes
every option of its column there (a for target never ends an alias, so it finds every alias the combinations give),
never None; such a line now takes milliseconds. enumerate(seq, start), list(), sorted(), reversed() and dict(zip()) over
written sequences were not followed, as the comment over the reader said, each planted with its current result, and so
was f'{"_si_factor":s}' (named in docs/ifc.md); since P10-156 all but dict(zip()) are followed and planted True here
(tests/ifc/test_ids_unit_followups23.py)."""
import ast
import inspect
import time
import unittest

import test_ids_partof as partof
import test_ids_unit_followups4 as followups4
import test_ids_unit_followups13 as followups13
import test_ids_unit_followups17 as followups17
import test_ids_unit_followups21 as followups21

HERE = followups17.HERE
REPO = followups17.REPO
GET = followups17.GET
SI = followups17.SI
OTHER = followups17.OTHER
body = followups17.body
TARGETS = ('a', 'b', 'c', 'd', 'f')


def wide_zip(si_column, read, si_pair=9):
    """A for over a zip of 5 written dicts of 10 pairs each, every dict with a call between two places of one name key, so
    that Python may hold fewer pairs and the guard takes none of them as exact; SI is the value of pair `si_pair` of column
    `si_column` (None: of none), and the body reads the source of target `read`."""
    columns = []
    for column in range(5):
        pairs = [f'k{column}: 0' if pair % 2 == 0 else f'g{column}(): 0' for pair in range(10)]
        if column == si_column:
            pairs[si_pair] = f'j{column}: {SI}'
        columns.append('{' + ', '.join(pairs) + '}.values()')
    return body(f'for {", ".join(TARGETS)} in zip({", ".join(columns)}):', f'    {GET}({read})')


# Each planted text and whether the guard must take it as reading the source of _si_factor.
CAPPED = {
    # Past ZIP_ROWS combinations each target leaf still takes every option of its column (P10-155).
    'last_column_last_pair': (wide_zip(4, 'f'), True),
    'middle_column_last_pair': (wide_zip(2, 'c'), True),
    'first_column_first_pair': (wide_zip(0, 'a', si_pair=1), True),
    'middle_column_middle_pair': (wide_zip(2, 'c', si_pair=5), True),
    # A leaf takes only options of its own column.
    'other_column_read': (wide_zip(4, 'a'), False),
    'no_alias_written': (wide_zip(None, 'f'), False),
}
# Planted with what the guard gives today: each is a real read, missed until P10-156 followed all but dict(zip(...)).
SEQUENCE_CALLS = {
    'enumerate_with_start': (body(f'for i, f in enumerate(({SI},), 1):', f'    {GET}(f)'), True),
    'enumerate_with_start_keyword': (body(f'for i, f in enumerate(({SI},), start=1):', f'    {GET}(f)'), True),
    'list_of_written': (body(f'for f in list(({SI},)):', f'    {GET}(f)'), True),
    'sorted_of_written': (body(f'for f in sorted([{SI}]):', f'    {GET}(f)'), True),
    'reversed_of_written': (body(f'for f in reversed(({OTHER}, {SI})):', f'    {GET}(f)'), True),
    'dict_of_zip': (body(f'for f in dict(zip(({SI},), (0,))):', f'    {GET}(f)'), False),
    'dict_of_zip_values': (body(f'for f in dict(zip((0,), ({SI},))).values():', f'    {GET}(f)'), False),
    # The followed forms beside them still give the alias.
    'enumerate_without_start': (body(f'for i, f in enumerate(({SI},)):', f'    {GET}(f)'), True),
    'zip_of_written': (body(f'for h, f in zip((0,), ({SI},)):', f'    {GET}(f)'), True),
}
CASES = (CAPPED, SEQUENCE_CALLS)


class StandIns(followups4.TemperatureStandIns, partof.Reporting):
    """The rules of P10-155: they need no IfcOpenShell nor numpy, so they run everywhere; a failure is also a CI annotation."""

    planted = followups17.StandIns.planted

    def test_a_zip_past_the_row_cap_gives_each_leaf_every_option_of_its_column(self):
        self.planted(CAPPED)

    def test_a_five_column_by_ten_pair_inexact_zip_line_finishes_in_under_a_second(self):
        """Every combination took about 9 s on one such line (10**5 at the first position); the cap keeps it to milliseconds."""
        for name, (text, reads) in CAPPED.items():
            with self.subTest(case=name):
                start = time.perf_counter()
                self.assertEqual(reads, followups13.reads_si_factor_source(text))
                self.assertLess(time.perf_counter() - start, 1.0)

    def test_the_rows_of_one_position_past_the_cap_cover_each_column_never_none(self):
        """At ZIP_ROWS combinations or fewer every combination is given; past it, as many tuples as the longest options, each
        option of each column in its slot of at least one of them."""
        cap = followups13.ZIP_ROWS
        self.assertGreaterEqual(cap, 1)
        options = [[ast.Name(id=f'c{column}_{option}', ctx=ast.Load()) for option in range(count)]
                   for column, count in enumerate((10, 3, 1, 10, 7))]
        rows = followups13._rows(options)
        self.assertIsNotNone(rows)
        self.assertEqual(10, len(rows))
        for column, choices in enumerate(options):
            with self.subTest(column=column):
                self.assertEqual(sorted(ast.unparse(choice) for choice in choices),
                                 sorted({ast.unparse(row.elts[column]) for row in rows}))
        small = [choices[:2] for choices in options[:3]]  # 2 * 2 * 1 combinations, under the cap
        self.assertEqual(4, len(followups13._rows(small)))
        side = 17  # written out (P10-156): 17 * 17 = 289 combinations, past a cap of 256
        self.assertGreater(side * side, cap)
        exact = [options[0][:1], [ast.Constant(index) for index in range(cap)]]  # exactly the cap: every combination
        self.assertEqual(cap, len(followups13._rows(exact)))
        past = [[ast.Constant(index) for index in range(side)]] * 2
        self.assertEqual(side, len(followups13._rows(past)))

    def test_sequence_calls_are_planted_with_their_current_result(self):
        self.planted(SEQUENCE_CALLS)

    def test_the_format_spec_s_is_followed_and_a_width_spec_planted_false(self):
        """f'{"_si_factor":s}' gives the text back and is followed since P10-156 (planted False until then); a width
        spec, which gives it back too, is still not followed: follow-ups 21 plants it False."""
        self.assertTrue(followups13.reads_si_factor_source(followups21.getattr_of("f'{\"_si_factor\":s}'")))
        text, reads = followups21.NOT_FOLLOWED['spec_width']
        self.assertFalse(reads)
        self.assertFalse(followups13.reads_si_factor_source(text))
        self.assertEqual(followups21.NAME, eval("f'{\"_si_factor\":s}'"))

    def test_no_plant_is_caught_by_the_text_check_alone(self):
        """A line that calls getsource on _si_factor is read as a reader before the code is walked: no plant may hold one."""
        for cases in CASES:
            for name, (text, _) in cases.items():
                with self.subTest(case=name):
                    compile(text, name, 'exec')
                    self.assertFalse(any('getsource' + '(' in line and followups21.NAME in line for line in text.splitlines()))

    def test_the_real_tests_still_have_one_reader(self):
        self.assertFalse(followups13.reads_si_factor_source((HERE / 'test_ids_unit_followups22.py').read_text(encoding='utf-8')))
        self.assertEqual(['test_ids_unit_followups13.py'], followups13.si_factor_source_readers(HERE))

    def test_the_comment_over_the_reader_names_the_cap_and_the_sequence_calls_not_followed(self):
        reader = followups13.reads_si_factor_source  # kept off the line below, which the guard's text check reads
        lines = inspect.getsource(reader).splitlines()
        comment = ' '.join(line.strip()[2:] for line in lines if line.strip().startswith('# '))
        for words in ('P10-155', 'ZIP_ROWS', 'every option of its column', 'never None', 'enumerate(seq, start)', 'list(seq)',
                      'sorted(seq)', 'reversed(seq)', 'dict(zip(...))', 'over written sequences'):
            with self.subTest(words=words):
                self.assertIn(words, comment)

    def test_the_column_docstring_says_each_real_element_is_among_its_options(self):
        doc = ' '.join(inspect.getdoc(followups13._AliasReader._column).split())
        for words in ("Each position's real element is among its options", 'never miss one that is', 'ZIP_ROWS', 'P10-155'):
            with self.subTest(words=words):
                self.assertIn(words, doc)
        rows = ' '.join(inspect.getdoc(followups13._rows).split())
        for words in ('ZIP_ROWS', 'every option of its column', 'Never None', 'P10-155'):
            with self.subTest(words=words):
                self.assertIn(words, rows)

    def test_the_follow_ups_21_docstring_cites_its_red_and_green_runs(self):
        """Runs 51550197848 and 51572297293 are red runs of the P10-154 branch, 51550651350 and 51572478127 its green runs."""
        doc = ' '.join(followups21.__doc__.split())
        for run in ('51550197848', '51572297293', '51550651350', '51572478127'):
            with self.subTest(run=run):
                self.assertIn(run, doc)
        self.assertIn('red runs 51550197848 and 51572297293', doc.lower())

    def test_the_ids_section_of_the_ifc_notes_names_the_cap_and_what_is_not_followed(self):
        text = (REPO / 'docs' / 'ifc.md').read_text(encoding='utf-8')
        section = ' '.join(text[text.index('## IDS checks'):text.index('## IFC import to BIM-IR')].split())
        for words in ('P10-155', 'ZIP_ROWS', 'every option of its column', 'enumerate(seq, start)', 'list()', 'sorted()',
                      'reversed()', 'dict(zip())', """f'{"_si_factor":s}'""", 'planted False',
                      'tests/ifc/test_ids_unit_followups22.py'):
            with self.subTest(words=words):
                self.assertIn(words, section)


if __name__ == '__main__':
    unittest.main()
