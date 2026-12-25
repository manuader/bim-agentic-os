"""IDS unit follow-ups 25 (P10-158), on stand-ins.

Since P10-157 the options of each position were de-duplicated by node identity, but enumerate, zip and a dict's
items() build a new tuple for each option, so sorted(enumerate(...)) nested 5 deep took about 25 s and
sorted(zip(X, X)) nested 4 deep about 50 s over 9 written names. Since P10-158 options are de-duplicated by
structure: two tuples are one option when their parts are, every constant counting as one part (a constant, as an
enumerate index, is never an alias), so each position holds at most what the written names can make, and both
nestings take milliseconds; this module times every depth against a bound of 1 s. A starred set in a written tuple,
list or set (`(*{SI},)`, `{OTHER, *{SI}}`) is spread with no written order: from it on, each position may take any
element from it on. A tuple or starred target assigned a set (`x, f = {OTHER, SI}`, `*_, f = {OTHER, SI}`), or a
written tuple or list that spreads one, lets each leaf take any element, and binds none when the set can never have
enough elements. A starred dict in a written sequence stays out of scope, planted with its current result. Line 78
of follow-ups 24 wraps at 120 columns."""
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
NAMES = [f'n{index}' for index in range(8)] + [SI]  # 9 written names, SI last
WRITTEN = f'({", ".join(NAMES)})'
DEPTHS = {'enumerate': 5, 'zip': 4}  # the depths the board row names
BOUND = 1.0  # seconds for one text; identity alone took about 2 s at depth 4 and 25 s at depth 5 of enumerate
COLUMNS = 120


def nested(kind, depth, read='f'):
    """A for over sorted(enumerate(...)) or sorted(zip(X, X)) nested `depth` deep around the 9 written names, its
    target taking the tuples apart down to one leaf called `read` (the other leaves i and h)."""
    inner, target = WRITTEN, read
    for _ in range(depth):
        if kind == 'enumerate':
            inner, target = f'sorted(enumerate({inner}))', f'(i, {target})'
        else:
            inner, target = f'sorted(zip({inner}, {inner}))', f'({target}, h)'
    return body(f'for {target} in {inner}:', f'    {GET}(f)')


# Each planted text and whether the guard must take it as reading the source of _si_factor.
FOLLOWED = {
    'for_over_a_starred_set': (body(f'for f in (*{{{SI}}},):', f'    {GET}(f)'), True),
    'zip_of_a_set_with_a_starred_set': (body(f'for h, f in zip((0,), {{{OTHER}, *{{{SI}}}}}):', f'    {GET}(f)'),
                                        True),
    # {OTHER, n1} may hold one element (OTHER == n1), so SI may be second.
    'zip_of_a_list_after_a_starred_set': (body(f'for h, f in zip((0, 1), [*{{{OTHER}, n1}}, {SI}]):',
                                               f'    {GET}(f)'), True),
    'zip_of_a_tuple_with_a_starred_set_in_a_starred_tuple': (
        body(f'for h, f in zip((0,), (*(*{{{OTHER}, {SI}}},),)):', f'    {GET}(f)'), True),
    'tuple_target_from_a_set': (body(f'x, f = {{{OTHER}, {SI}}}', f'{GET}(f)'), True),
    'starred_target_from_a_set': (body(f'*_, f = {{{OTHER}, {SI}}}', f'{GET}(f)'), True),
    'list_target_from_a_set_with_a_starred_set': (body(f'[x, f] = {{{OTHER}, *{{{SI}}}}}', f'{GET}(f)'), True),
    'nested_target_from_a_set': (body(f'x, (h, f) = {{{OTHER}, ({OTHER}, {SI})}}', f'{GET}(f)'), True),
    'tuple_target_from_a_spread_set': (body(f'f, g = *{{{OTHER}}}, {SI}', f'{GET}(g)'), True),
    'for_target_from_a_set_element': (body(f'for x, f in ({{{OTHER}, {SI}}},):', f'    {GET}(f)'), True),
    'rebound_from_a_set_only_in_a_branch': (body(f'f = {SI}', 'if x:', f'    x, f = {{{OTHER}, n1}}', f'{GET}(f)'),
                                            True),
}
# Lookalikes and forms not followed, planted with what the guard gives today.
NOT_FOLLOWED = {
    'tuple_target_from_a_set_without_it': (body(f'x, f = {{{OTHER}, n1}}', f'{GET}(f)'), False),
    # Three targets and two written elements: Python raises before binding any, so f is never bound.
    'too_many_targets_for_the_set': (body(f'x, f, g = {{{OTHER}, {SI}}}', f'{GET}(f)'), False),
    'too_many_targets_past_a_star': (body(f'x, *_, f, g = {{{SI}}}', f'{GET}(f)'), False),
    'set_assignment_then_rebound': (body(f'x, f = {{{OTHER}, {SI}}}', f'f = {OTHER}', f'{GET}(f)'), False),
    'set_assignment_ends_an_alias': (body(f'f = {SI}', f'x, f = {{{OTHER}, n1}}', f'{GET}(f)'), False),
    'starred_set_before_the_zip_ends': (body(f'for h, f in zip((0,), ({OTHER}, *{{{SI}}})):', f'    {GET}(f)'),
                                        False),
    # Out of scope: a starred dict spreads its keys, but the guard does not follow it.
    'starred_dict_in_a_set': (body(f'for f in {{*{{{SI}: 0}}}}:', f'    {GET}(f)'), False),
    'starred_dict_in_a_tuple_target': (body(f'x, f = *{{{OTHER}: 0, {SI}: 0}},', f'{GET}(f)'), False),
}
CASES = (FOLLOWED, NOT_FOLLOWED)


class StandIns(followups4.TemperatureStandIns, partof.Reporting):
    """The rules of P10-158: they need no IfcOpenShell nor numpy, so they run everywhere; a failure is also a CI
    annotation."""

    planted = followups17.StandIns.planted

    def test_starred_sets_and_set_assignments_are_followed(self):
        self.planted(FOLLOWED)

    def test_lookalikes_and_starred_dicts_are_planted_with_their_current_result(self):
        self.planted(NOT_FOLLOWED)

    def test_nested_enumerate_and_zip_finish_in_under_a_second_at_every_depth(self):
        """Depth by depth, so identity alone fails at the first depth past the bound (enumerate 5, zip 3 or 4), not
        after minutes; each text also gives the right answer, f read and h not, so the time is never bought with a
        missed read."""
        slow = []
        for kind, deepest in DEPTHS.items():
            for read, reads in (('f', True), ('h', False)):
                for depth in range(1, deepest + 1):
                    start = time.perf_counter()
                    self.assertEqual(reads, followups13.reads_si_factor_source(nested(kind, depth, read)),
                                     (kind, depth, read))
                    elapsed = time.perf_counter() - start
                    if elapsed >= BOUND:
                        slow.append(f'{kind} {depth} deep took {elapsed:.2f} s')
                        break  # a deeper one would take longer still
        self.assertEqual([], slow)

    def test_each_position_of_a_nested_enumerate_or_zip_holds_each_shape_once(self):
        """Counted from _column: sorted(enumerate(...)) gives each position the 9 names, one tuple each, at every
        depth; sorted(zip(X, X)) 9 pairs at depth 1 and 81 at depth 2, never more past it (the row cap keeps 81)."""
        reader = followups13._AliasReader(set())
        expected = {'enumerate': (9, 9, 9), 'zip': (9, 81, 81)}
        for kind, counts in expected.items():
            for depth, count in enumerate(counts, start=1):
                with self.subTest(kind=kind, depth=depth):
                    call = ast.parse(nested(kind, depth)).body[0].body[0].iter
                    column = reader._column(call)
                    self.assertEqual(len(NAMES), len(column))
                    self.assertEqual([count] * len(NAMES), [len(options) for options in column])
                    for options in column:
                        shapes = {followups13._shape(option) for option in options}
                        self.assertEqual(len(options), len(shapes))

    def test_tuples_of_one_shape_are_one_option(self):
        """Parts compared by node, constants all as one: (0, a) and (1, a) are one option, (0, a) and (0, b) two."""
        a, b = ast.Name(id='a', ctx=ast.Load()), ast.Name(id='b', ctx=ast.Load())
        pair = lambda index, name: ast.Tuple(elts=[ast.Constant(index), name], ctx=ast.Load())
        self.assertEqual(1, len(followups13._distinct([pair(0, a), pair(1, a), pair(2, a)])))
        self.assertEqual(2, len(followups13._distinct([pair(0, a), pair(0, b), pair(5, b)])))
        self.assertEqual(2, len(followups13._distinct([a, ast.Name(id='a', ctx=ast.Load())])))  # two nodes

    def test_a_starred_set_gives_every_element_from_it_on(self):
        """From _column: positions before the first starred set keep their element, those from it on take any
        element from it on, since the set may be shorter than written."""
        reader = followups13._AliasReader(set())
        cases = {
            '(*{a, b},)': [['a', 'b'], ['a', 'b']],
            '[x, *{a, b}, c]': [['x'], ['a', 'b', 'c'], ['a', 'b', 'c'], ['a', 'b', 'c']],
            '{x, *{a}}': [['x', 'a'], ['x', 'a']],
            '(x, *(y, *{a}))': [['x'], ['y'], ['a']],
        }
        for text, expected in cases.items():
            with self.subTest(text=text):
                column = reader._column(ast.parse(text, mode='eval').body)
                self.assertEqual(expected, [[ast.unparse(option) for option in options] for options in column])

    def test_python_may_put_any_element_of_a_set_at_any_target(self):
        """Python's own reading: a set unpacks in hash order, so the first written element may land last, a starred
        set may put its second written element first, and a set of equal elements is shorter than written. The
        literals rely on CPython's small-int hashing (hash(n) == n, so 8 takes slot 0 and 1 slot 1 of a new set's 8
        slots)."""
        x, f = {1, 8}
        self.assertEqual((8, 1), (x, f))
        *_, f = {1, 8}
        self.assertEqual(1, f)
        self.assertEqual((8, 1, 0), (*{1, 8}, 0))
        self.assertEqual((1, 0), (*{1, 1.0}, 0))

    def test_set_plants_still_run_as_planted(self):
        """Python's own reading of the set assignment plants: each binds f to an element of the set, and the plant
        with too many targets raises before binding any."""
        for name, values in (('tuple_target_from_a_set', {1, 8}), ('starred_target_from_a_set', {1, 8})):
            with self.subTest(case=name):
                code = FOLLOWED[name][0].replace(f'{GET}(f)', 'seen.append(f)')
                code = code.replace(OTHER, '1').replace(SI, '8')
                seen = []
                exec(code + 'test(None)\n', {'seen': seen})
                self.assertEqual(1, len(seen))
                self.assertIn(seen[0], values)
        code = NOT_FOLLOWED['too_many_targets_for_the_set'][0].replace(OTHER, '1').replace(SI, '8')
        with self.assertRaises(ValueError):
            exec(code + 'test(None)\n', {})

    def test_the_comment_over_the_reader_names_the_new_rules(self):
        reader = followups13.reads_si_factor_source  # kept off the line below, which the guard's text check reads
        lines = inspect.getsource(reader).splitlines()
        comment = ' '.join(line.strip()[2:] for line in lines if line.strip().startswith('# '))
        for words in ('P10-158', 'de-duplicated by structure', 'a starred set', 'a starred dict',
                      'a tuple or starred target assigned a set'):
            with self.subTest(words=words):
                self.assertIn(words, comment)

    def test_the_column_and_leaves_docstrings_name_the_new_rules(self):
        docs = {
            '_column': (followups13._AliasReader._column, ('P10-158', 'by structure', 'a starred set')),
            '_distinct': (followups13._distinct, ('P10-158', 'constant')),
            '_leaves': (followups13._leaves, ('P10-158', 'a set')),
        }
        for name, (function, words) in docs.items():
            doc = ' '.join(inspect.getdoc(function).split())
            for word in words:
                with self.subTest(function=name, words=word):
                    self.assertIn(word, doc)

    def test_every_line_of_follow_ups_24_and_25_wraps_at_120_columns(self):
        for name in ('test_ids_unit_followups24.py', 'test_ids_unit_followups25.py'):
            with self.subTest(module=name):
                lines = (HERE / name).read_text(encoding='utf-8').splitlines()
                self.assertEqual([], [index + 1 for index, line in enumerate(lines) if len(line) > COLUMNS])

    def test_no_plant_is_caught_by_the_text_check_alone(self):
        for cases in CASES:
            for name, (text, _) in cases.items():
                with self.subTest(case=name):
                    compile(text, name, 'exec')
                    lines = text.splitlines()
                    self.assertFalse(any('getsource' + '(' in line and followups21.NAME in line for line in lines))

    def test_the_real_tests_still_have_one_reader(self):
        here = (HERE / 'test_ids_unit_followups25.py').read_text(encoding='utf-8')
        self.assertFalse(followups13.reads_si_factor_source(here))
        self.assertEqual(['test_ids_unit_followups13.py'], followups13.si_factor_source_readers(HERE))

    def test_the_ids_section_of_the_ifc_notes_names_the_new_rules(self):
        text = (REPO / 'docs' / 'ifc.md').read_text(encoding='utf-8')
        section = ' '.join(text[text.index('## IDS checks'):text.index('## IFC import to BIM-IR')].split())
        for words in ('P10-158', 'de-duplicated by structure', 'a starred set', 'x, f = {OTHER, SI}',
                      'a starred dict', 'tests/ifc/test_ids_unit_followups25.py'):
            with self.subTest(words=words):
                self.assertIn(words, section)


if __name__ == '__main__':
    unittest.main()
