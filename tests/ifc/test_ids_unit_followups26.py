"""IDS unit follow-ups 26 (P10-159), on stand-ins.

Since P10-158 the follow-ups 13 guard lets a tuple or list target assigned a set, or a written tuple or list that
spreads one, take any element at any leaf. Since P10-159 the positions before the first starred set keep their exact
element, as a for over the same value does (`f, g = (SI, *{OTHER})` gives f SI only, so `g` is no alias, and
`f, = (SI, OTHER, *{n1})` binds nothing, as Python raises); from the first starred set on, each leaf may still take
any element from it on, so `f, x = (*{a, b}, SI)` lets f take SI though Python never gives it (planted True: more
than Python, never a missed read). A starred name, call or dict inside a set (`f, g = {*xs, SI}`) spreads elements
the guard does not read, as many as it holds: each is never an alias, and the set may then be longer than written,
so a zip over it pairs every later position of the other sequences too. A tuple bound to a name and unpacked later
(`for t in zip(...): h, f = t`) is not followed, nor is a starred name in a written tuple or list, as the comment over
the reader says, both planted False. The set-order tests of follow-ups 24 and 25 say they rely on CPython's
small-int hashing, and the out-of-scope clause on tuple assignment now excepts sets."""
import ast
import inspect
import time
import unittest

import test_ids_partof as partof
import test_ids_unit_followups4 as followups4
import test_ids_unit_followups13 as followups13
import test_ids_unit_followups17 as followups17
import test_ids_unit_followups21 as followups21
import test_ids_unit_followups24 as followups24
import test_ids_unit_followups25 as followups25

HERE = followups17.HERE
REPO = followups17.REPO
GET = followups17.GET
SI = followups17.SI
OTHER = followups17.OTHER
body = followups17.body
COLUMNS = 120
BOUND = 1.0  # seconds for one text

# Each planted text and whether the guard must take it as reading the source of _si_factor.
FOLLOWED = {
    'tuple_target_from_a_set_with_a_starred_name': (body(f'f, g = {{*xs, {SI}}}', f'{GET}(g)'), True),
    'other_leaf_from_a_set_with_a_starred_name': (body(f'f, g = {{*xs, {SI}}}', f'{GET}(f)'), True),
    'tuple_target_from_a_set_with_a_starred_call': (body(f'f, g = {{*self.pairs(), {SI}}}', f'{GET}(f)'), True),
    'starred_target_from_a_set_with_a_starred_name': (body(f'*_, f = {{*xs, {SI}}}', f'{GET}(f)'), True),
    'for_over_a_set_with_a_starred_name': (body(f'for f in {{*xs, {SI}}}:', f'    {GET}(f)'), True),
    'for_over_a_set_with_a_starred_dict': (body(f'for f in {{*{{0: 0}}, {SI}}}:', f'    {GET}(f)'), True),
    # The set may be longer than written, so the zip may reach SI at the second position of the tuple.
    'zip_past_a_set_with_a_starred_name': (body(f'for h, f in zip((0, {SI}), {{*xs, 1}}):', f'    {GET}(h)'), True),
    'zip_of_a_set_with_a_starred_name': (body(f'for h, f in zip((0, 1), {{*xs, {SI}}}):', f'    {GET}(f)'), True),
    'tuple_target_from_a_spread_set_with_a_starred_name': (body(f'x, f = (*{{*xs, {SI}}},)', f'{GET}(f)'), True),
    'exact_slot_before_a_starred_set': (body(f'f, g = ({SI}, *{{{OTHER}}})', f'{GET}(f)'), True),
    'set_slot_after_an_exact_one': (body(f'f, g = ({OTHER}, *{{n1, {SI}}})', f'{GET}(g)'), True),
    'trailing_slot_past_a_star_may_be_exact': (body(f'*_, f = ({SI}, *{{*()}})', f'{GET}(f)'), True),
    # More than Python: Python never gives f SI (f is a or b, a == b), but each leaf from the starred set on takes any
    # element, so the guard reads it as an alias: an over-approximation, never a missed read.
    'slot_from_a_starred_set_on_python_never_reads': (body(f'f, x = (*{{a, b}}, {SI})', f'{GET}(f)'), True),
}
# Lookalikes and forms not followed, planted with what the guard gives.
NOT_FOLLOWED = {
    'slot_before_a_starred_set_is_exact': (body(f'g, f = ({SI}, *{{{OTHER}}})', f'{GET}(f)'), False),
    'exact_slot_ends_an_alias': (body(f'f = {SI}', f'f, g = ({OTHER}, *{{n1}})', f'{GET}(f)'), False),
    # One target and at least two values: Python raises before binding any.
    'fewer_targets_than_the_exact_slots': (body(f'f, = ({SI}, {OTHER}, *{{n1}})', f'{GET}(f)'), False),
    'set_with_a_starred_name_without_it': (body(f'f, g = {{*xs, {OTHER}}}', f'{GET}(g)'), False),
    'set_with_a_starred_name_ends_an_alias': (body(f'f = {SI}', f'f, g = {{*xs, {OTHER}}}', f'{GET}(f)'), False),
    'starred_dict_keys_in_a_set': (body(f'for f in {{*{{{SI}: 0}}, {OTHER}}}:', f'    {GET}(f)'), False),
    # Out of scope: a starred name in a written tuple or list, and a tuple bound to a name and unpacked later.
    'starred_name_in_a_tuple': (body(f'f, g = (*xs, {SI})', f'{GET}(g)'), False),
    'tuple_name_unpacked_later': (body(f'for t in sorted(zip((0, 1), (a, {SI}))):', '    h, f = t', f'    {GET}(f)'),
                                  False),
}
CASES = (FOLLOWED, NOT_FOLLOWED)


def run(text, xs=(0,)):
    """What Python binds where the plant reads: each value getsource is called with, OTHER as 1 and SI as 8."""
    code = text.replace(GET, 'seen.append').replace(OTHER, '1').replace(SI, '8')
    seen = []
    scope = {'seen': seen, 'xs': list(xs), 'a': 2, 'b': 2, 'n1': 3}
    exec(code + 'test(None)\n', scope)
    return seen


class StandIns(followups4.TemperatureStandIns, partof.Reporting):
    """The rules of P10-159: they need no IfcOpenShell nor numpy, so they run everywhere; a failure is also a CI
    annotation."""

    planted = followups17.StandIns.planted

    def test_exact_slots_and_starred_names_in_sets_are_followed(self):
        self.planted(FOLLOWED)

    def test_lookalikes_and_forms_out_of_scope_are_planted_with_their_result(self):
        self.planted(NOT_FOLLOWED)

    def test_python_reads_as_the_plants_say(self):
        """Python's own reading: an exact slot holds its element, a set with a starred name may hold more than written
        and may put SI anywhere, and the unpacked tuple name does give f SI (which the guard misses, as named)."""
        self.assertEqual([8], run(FOLLOWED['exact_slot_before_a_starred_set'][0]))
        self.assertEqual([1], run(NOT_FOLLOWED['slot_before_a_starred_set_is_exact'][0]))
        self.assertEqual([8], run(FOLLOWED['trailing_slot_past_a_star_may_be_exact'][0]))
        with self.assertRaises(ValueError):
            run(NOT_FOLLOWED['fewer_targets_than_the_exact_slots'][0])
        self.assertEqual([2], run(FOLLOWED['slot_from_a_starred_set_on_python_never_reads'][0]))
        self.assertIn(8, run(FOLLOWED['tuple_target_from_a_set_with_a_starred_name'][0])
                      + run(FOLLOWED['other_leaf_from_a_set_with_a_starred_name'][0]))
        self.assertEqual([0, 8], run(FOLLOWED['zip_past_a_set_with_a_starred_name'][0], xs=(2,)))
        self.assertIn(8, run(NOT_FOLLOWED['tuple_name_unpacked_later'][0]))
        self.assertIn(8, run(NOT_FOLLOWED['starred_name_in_a_tuple'][0]))

    def test_a_set_with_a_starred_name_is_an_open_column(self):
        """From _column: {*xs, a, b} gives a and b at each written position, and past them any of a, b or an element
        that is no alias; a zip pads it to the other sequences, so each of their positions is paired."""
        reader = followups13._AliasReader(set())
        column = reader._column(ast.parse('{*xs, a, b}', mode='eval').body)
        self.assertEqual([['a', 'b'], ['a', 'b']], [[ast.unparse(option) for option in options] for options in column])
        self.assertEqual(['a', 'b', 'None'], [ast.unparse(option) for option in column.beyond])
        rows = reader._column(ast.parse('zip((0, 1, 2), {*xs, a})', mode='eval').body)
        self.assertEqual(3, len(rows))
        self.assertEqual(['(2, a)', '(2, None)'], [ast.unparse(option) for option in rows[2]])
        self.assertFalse(hasattr(reader._column(ast.parse('{a, b}', mode='eval').body), 'beyond'))

    def test_open_columns_stay_fast(self):
        """sorted, reversed and enumerate of a set with a starred name, nested 5 deep over 9 names, under 1 s."""
        names = ', '.join(followups25.NAMES)
        for kind in ('sorted', 'reversed', 'enumerate'):
            inner, target = f'{{*xs, {names}}}', 'f'
            for _ in range(5):
                inner = f'{kind}({inner})'
                if kind == 'enumerate':
                    target = f'(i, {target})'
            if kind != 'enumerate':
                inner, target = f'zip((0,), {inner})', 'h, f'
            text = body(f'for {target} in {inner}:', f'    {GET}(f)')
            with self.subTest(kind=kind):
                start = time.perf_counter()
                self.assertTrue(followups13.reads_si_factor_source(text))
                self.assertLess(time.perf_counter() - start, BOUND)

    def test_the_comment_over_the_reader_names_the_new_rules(self):
        reader = followups13.reads_si_factor_source  # kept off the line below, which the guard's text check reads
        lines = inspect.getsource(reader).splitlines()
        comment = ' '.join(line.strip()[2:] for line in lines if line.strip().startswith('# '))
        for words in ('P10-159', 'a tuple or list assignment from anything but a written tuple, list or set',
                      'a starred value in a written tuple or list that is not a written tuple, list or set',
                      'a tuple bound to a name and unpacked later', 'exact element', 'a starred name, call or dict'):
            with self.subTest(words=words):
                self.assertIn(words, comment)
        self.assertNotIn('a tuple or list assignment from anything but a written tuple or list', comment)

    def test_the_leaves_and_loose_docstrings_name_the_new_rules(self):
        docs = {
            '_leaves': (followups13._leaves, ('P10-159', 'exact element', 'a starred name')),
            '_loose': (followups13._loose, ('P10-159', 'never an alias')),
            '_column': (followups13._AliasReader._column, ('P10-159', 'longer than written')),
        }
        for name, (function, words) in docs.items():
            doc = ' '.join(inspect.getdoc(function).split())
            for word in words:
                with self.subTest(function=name, words=word):
                    self.assertIn(word, doc)

    def test_the_set_order_tests_say_they_rely_on_cpython_small_int_hashing(self):
        tests = (followups24.StandIns.test_python_may_give_the_second_written_element_of_a_set_first,
                 followups25.StandIns.test_python_may_put_any_element_of_a_set_at_any_target)
        for test in tests:
            doc = ' '.join(inspect.getdoc(test).split())
            with self.subTest(test=test.__name__):
                self.assertIn("CPython's small-int hashing", doc)
                self.assertIn('hash(n) == n', doc)
        self.assertEqual([1, 8], [hash(1), hash(8)])

    def test_every_line_of_follow_ups_26_wraps_at_120_columns(self):
        lines = (HERE / 'test_ids_unit_followups26.py').read_text(encoding='utf-8').splitlines()
        self.assertEqual([], [index + 1 for index, line in enumerate(lines) if len(line) > COLUMNS])

    def test_no_plant_is_caught_by_the_text_check_alone(self):
        for cases in CASES:
            for name, (text, _) in cases.items():
                with self.subTest(case=name):
                    compile(text, name, 'exec')
                    lines = text.splitlines()
                    self.assertFalse(any('getsource' + '(' in line and followups21.NAME in line for line in lines))

    def test_the_real_tests_still_have_one_reader(self):
        here = (HERE / 'test_ids_unit_followups26.py').read_text(encoding='utf-8')
        self.assertFalse(followups13.reads_si_factor_source(here))
        self.assertEqual(['test_ids_unit_followups13.py'], followups13.si_factor_source_readers(HERE))

    def test_the_ids_section_of_the_ifc_notes_names_the_new_rules(self):
        text = (REPO / 'docs' / 'ifc.md').read_text(encoding='utf-8')
        section = ' '.join(text[text.index('## IDS checks'):text.index('## IFC import to BIM-IR')].split())
        for words in ('P10-159', 'exact element', 'f, g = {*xs, SI}', 'a tuple bound to a name and unpacked later',
                      'tests/ifc/test_ids_unit_followups26.py'):
            with self.subTest(words=words):
                self.assertIn(words, section)


if __name__ == '__main__':
    unittest.main()
