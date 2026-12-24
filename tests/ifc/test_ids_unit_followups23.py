"""IDS unit follow-ups 23 (P10-156), on stand-ins.

The follow-ups 13 guard on tests that read the source of _si_factor gives each target leaf every option of its
column past ZIP_ROWS combinations (P10-155). That is sound only because _column, and so _rows, is reached only from
_for_target, which runs at loop depth above 0, where an assignment adds aliases and never ends one: this module pins
that dependency, from the code and on every plant, and shows that a tuple assignment outside a loop never reaches
the cap. _column's docstring states the per-leaf rule past the cap: each leaf's real element is among its options,
not each real tuple among the rows. Since P10-156 a for over list(seq), sorted(seq) (also with key or reverse),
reversed(seq) or enumerate(seq, start) (start given or by keyword) over a written sequence is followed, and so is
f'{"_si_factor":s}'; dict(zip(...)) and a format spec other than an empty one or s are still not followed, as the
comment over the reader says, each planted with its current result. The cap test of follow-ups 22 uses a literal
side length, asserted to exceed ZIP_ROWS when squared."""
import ast
import inspect
import re
import time
import unittest
from unittest import mock

import test_ids_partof as partof
import test_ids_unit_followups4 as followups4
import test_ids_unit_followups13 as followups13
import test_ids_unit_followups17 as followups17
import test_ids_unit_followups18 as followups18
import test_ids_unit_followups19 as followups19
import test_ids_unit_followups20 as followups20
import test_ids_unit_followups21 as followups21
import test_ids_unit_followups22 as followups22

HERE = followups17.HERE
REPO = followups17.REPO
GET = followups17.GET
SI = followups17.SI
OTHER = followups17.OTHER
body = followups17.body
# Python may merge the two k keys, so SI may be at position 1, 2 or 3.
DICT_SHORTENED = f'{{k: 0, g(): 0, k: 0, j: {SI}}}'


def wide_sorted_zip(read):
    """A for over a zip of 5 sorted() calls over 10 written names each, the last column holding SI: sorted() lets every
    position take every element, so the first position has 10**5 combinations, past ZIP_ROWS."""
    columns = []
    for column in range(5):
        names = [f'n{column}_{index}' for index in range(10)]
        if column == 4:
            names[9] = SI
        columns.append(f'sorted(({", ".join(names)}))')
    return body(f'for a, b, c, d, f in zip({", ".join(columns)}):', f'    {GET}({read})')


# Each planted text and whether the guard must take it as reading the source of _si_factor.
FOLLOWED = {
    'list_of_written': (body(f'for f in list(({SI},)):', f'    {GET}(f)'), True),
    'list_of_dict_values': (body(f"for f in list({{'a': {SI}}}.values()):", f'    {GET}(f)'), True),
    'sorted_of_written': (body(f'for f in sorted([{SI}]):', f'    {GET}(f)'), True),
    'sorted_with_key_and_reverse': (body(f'for f in sorted(({OTHER}, {SI}), key=id, reverse=True):', f'    {GET}(f)'),
                                    True),
    'reversed_of_written': (body(f'for f in reversed(({OTHER}, {SI})):', f'    {GET}(f)'), True),
    'enumerate_with_start': (body(f'for i, f in enumerate(({SI},), 1):', f'    {GET}(f)'), True),
    'enumerate_with_start_keyword': (body(f'for i, f in enumerate(({SI},), start=1):', f'    {GET}(f)'), True),
    # sorted() may put any element at any position, so zip with a shorter column may pair SI with its first one.
    'zip_of_sorted': (body(f'for h, f in zip((0,), sorted(({OTHER}, {SI}))):', f'    {GET}(f)'), True),
    # reversed() of a dict Python may shorten starts with its last pair whatever the real length.
    'zip_of_reversed_shortened_dict': (
        body(f'for h, f in zip((0,), reversed({DICT_SHORTENED}.values())):', f'    {GET}(f)'), True),
    'enumerate_of_reversed_with_start': (body(f'for i, f in enumerate(reversed(({SI}, {OTHER})), 5):', f'    {GET}(f)'),
                                         True),
    'comprehension_over_list': (body(f'x = [{GET}(f)', f'     for f in list(({SI},))]'), True),
    # format('_si_factor', 's') is the text as it is (P10-156; planted False in follow-ups 21 until then).
    'spec_s': (followups21.getattr_of("f'{\"_si_factor\":s}'"), True),
    'nested_spec_s': (followups21.getattr_of("f'{f\"_si_factor\":s}'"), True),
    'wide_sorted_zip': (wide_sorted_zip('f'), True),
}
# Lookalikes and forms still not followed, planted with what the guard gives today.
NOT_FOLLOWED = {
    'dict_of_zip': (body(f'for f in dict(zip(({SI},), (0,))):', f'    {GET}(f)'), False),
    'dict_of_zip_values': (body(f'for f in dict(zip((0,), ({SI},))).values():', f'    {GET}(f)'), False),
    'list_of_a_name': (body(f'x = ({SI},)', 'for f in list(x):', f'    {GET}(f)'), False),
    'sorted_with_another_keyword': (body(f'for f in sorted(({SI},), cmp=None):', f'    {GET}(f)'), False),
    'enumerate_with_two_starts': (body(f'for i, f in enumerate(({SI},), 1, start=2):', f'    {GET}(f)'), False),
    'list_of_two': (body(f'for f in list(({SI},), ()):', f'    {GET}(f)'), False),
    # Each leaf takes only options of its own column: the index of enumerate and the other column of a zip are no alias.
    'enumerate_index': (body(f'for i, f in enumerate(({SI},), start=1):', f'    {GET}(i)'), False),
    'zip_other_column': (body(f'for h, f in zip(sorted(({SI},)), (0,)):', f'    {GET}(f)'), False),
    'wide_sorted_zip_other_column': (wide_sorted_zip('a'), False),
    # Width 10 gives the 10-letter name back too, but only an empty spec and s are read; >12s pads it.
    'spec_width': (followups21.getattr_of("f'{\"_si_factor\":10}'"), False),
    'spec_padded': (followups21.getattr_of("f'{\"_si_factor\":>12s}'"), False),
    'spec_r_conversion': (followups21.getattr_of("f'{\"_si_factor\"!r:s}'"), False),
}
CASES = (FOLLOWED, NOT_FOLLOWED)
EARLIER = (followups17.CHAINED, followups17.BRANCH_ONLY, followups18.WITH_BODY, followups18.LOOP_SECOND_PASS,
           followups18.ALIAS_FORMS, followups18.NOT_FOLLOWED, followups19.TARGETS, followups19.ALIAS_FORMS,
           followups19.NOT_FOLLOWED, *followups20.CASES,
           *followups21.CASES, *followups22.CASES)


def calls_in(tree, name):
    """The calls of self.<name>(...) or <name>(...) in `tree`, each with its chain of enclosing functions (innermost
    last)."""
    found = []

    def walk(node, chain):
        for child in ast.iter_child_nodes(node):
            inner = chain + [child] if isinstance(child, (ast.FunctionDef, ast.Lambda)) else chain
            if isinstance(child, ast.Call) and followups13._attribute_or_name(child.func) == name:
                found.append((child, inner))
            walk(child, inner)

    walk(tree, [])
    return found


class StandIns(followups4.TemperatureStandIns, partof.Reporting):
    """The rules of P10-156: they need no IfcOpenShell nor numpy, so they run everywhere; a failure is also a CI
    annotation."""

    planted = followups17.StandIns.planted

    def test_list_sorted_reversed_and_enumerate_with_start_over_written_sequences_are_followed(self):
        self.planted(FOLLOWED)

    def test_dict_of_zip_other_spec_and_lookalikes_are_planted_with_their_current_result(self):
        self.planted(NOT_FOLLOWED)

    def test_the_spec_s_gives_the_text_back_and_the_width_spec_does_too(self):
        """Python's own reading of the f-strings planted: :s and :10 give the name back, :>12s pads it, !r quotes it."""
        self.assertEqual(followups21.NAME, eval("f'{\"_si_factor\":s}'"))
        self.assertEqual(followups21.NAME, eval("f'{\"_si_factor\":10}'"))
        self.assertNotEqual(followups21.NAME, eval("f'{\"_si_factor\":>12s}'"))
        self.assertNotEqual(followups21.NAME, eval("f'{\"_si_factor\"!r:s}'"))

    def test_column_and_rows_are_reached_only_from_for_target_inside_a_loop(self):
        """From the code: _rows is called only by _column, _column only by itself and _elements, _elements only by
        _for_target, and each call of _for_target is in a lambda or a nested def handed to self._loop, which raises the
        depth before it runs it."""
        tree = ast.parse(inspect.getsource(followups13))
        def caller(chain):
            if not chain:
                return '<module>'
            return chain[-1].name if isinstance(chain[-1], ast.FunctionDef) else type(chain[-1]).__name__

        callers = {name: {caller(chain) for _, chain in calls_in(tree, name)}
                   for name in ('_rows', '_column', '_elements', '_for_target')}
        self.assertEqual({'_column'}, callers['_rows'])
        self.assertEqual({'_column', '_elements'}, callers['_column'])
        self.assertEqual({'_for_target'}, callers['_elements'])
        self.assertTrue(callers['_for_target'] <= {'Lambda', 'run'}, callers['_for_target'])
        loops = calls_in(tree, '_loop')
        for call, chain in calls_in(tree, '_for_target'):
            with self.subTest(line=call.lineno):
                inner = chain[-1]
                handed = [loop for loop, _ in loops if loop.args and (loop.args[0] is inner or (
                    isinstance(inner, ast.FunctionDef) and isinstance(loop.args[0], ast.Name)
                    and loop.args[0].id == inner.name and inner in ast.walk(chain[-2])
                    and loop in ast.walk(chain[-2])))]
                self.assertEqual(1, len(handed))
        loop = inspect.getsource(followups13._AliasReader._loop)
        self.assertIn('self.depth += 1', loop)
        self.assertLess(loop.index('self.depth += 1'), loop.index('run()'))

    def test_column_runs_at_loop_depth_above_zero_on_every_plant(self):
        """Every call of _column on every plant of follow-ups 17 to 23 and on the real tests runs at depth above 0."""
        depths, column = [], followups13._AliasReader._column

        def recording(reader, iterable):
            depths.append(reader.depth)
            return column(reader, iterable)

        texts = [text for cases in (*EARLIER, *CASES) for text, _ in cases.values()]
        texts += [path.read_text(encoding='utf-8') for path in sorted(HERE.glob('test_ids*.py'))]
        with mock.patch.object(followups13._AliasReader, '_column', recording):
            for text in texts:
                followups13.reads_si_factor_source(text)
        self.assertGreater(len(depths), 100)
        self.assertEqual([], [depth for depth in depths if depth <= 0])

    def test_a_tuple_assignment_outside_a_loop_never_reaches_the_cap(self):
        """With _rows made to raise, assignments outside any loop, from written tuples as wide as a capped zip, still
        read as before; a for over a zip at the same place does reach it, so the patch is in force."""
        names = ', '.join(f't{index}' for index in range(300))
        texts = {
            body(f'f, g = {SI}, {OTHER}', f'{GET}(f)'): True,
            body(f'f, g = {SI}, {OTHER}', f'{GET}(g)'): False,
            body(f'({names}, f) = ({names}, {SI})', f'{GET}(f)'): True,
            body(f'f, *rest = ({SI}, {names})', f'{GET}(f)'): True,
            body(f'x = zip({DICT_SHORTENED}.values(), ({names},))', f'{GET}(x)'): False,
        }

        def refused(options):
            raise AssertionError('the zip cap was reached')

        with mock.patch.object(followups13, '_rows', refused):
            for text, reads in texts.items():
                with self.subTest(text=text.splitlines()[1][:60]):
                    self.assertEqual(reads, followups13.reads_si_factor_source(text))
            with self.assertRaises(AssertionError):
                followups13.reads_si_factor_source(body(f'for h, f in zip(({SI},), (0,)):', f'    {GET}(f)'))

    def test_a_wide_sorted_zip_line_finishes_in_under_a_second(self):
        """10**5 combinations at the first position, past the cap: milliseconds, not seconds."""
        self.assertGreater(10 ** 5, followups13.ZIP_ROWS)
        for read, reads in (('f', True), ('a', False)):
            with self.subTest(read=read):
                start = time.perf_counter()
                self.assertEqual(reads, followups13.reads_si_factor_source(wide_sorted_zip(read)))
                self.assertLess(time.perf_counter() - start, 1.0)

    def test_the_column_docstring_states_the_per_leaf_rule_past_the_cap(self):
        doc = ' '.join(inspect.getdoc(followups13._AliasReader._column).split())
        for words in ("each leaf's real element is among the options of its column", 'not each real tuple', 'P10-156',
                      'list(seq)', 'sorted(seq)', 'reversed(seq)', 'enumerate(seq, start)'):
            with self.subTest(words=words):
                self.assertIn(words, doc)

    def test_the_rows_docstring_names_the_loop_depth_dependency(self):
        doc = ' '.join(inspect.getdoc(followups13._rows).split())
        for words in ('_for_target', 'loop depth above 0', 'test_ids_unit_followups23.py', 'P10-156'):
            with self.subTest(words=words):
                self.assertIn(words, doc)

    def test_the_comment_over_the_reader_names_what_is_followed_and_what_is_not(self):
        reader = followups13.reads_si_factor_source  # kept off the line below, which the guard's text check reads
        lines = inspect.getsource(reader).splitlines()
        comment = ' '.join(line.strip()[2:] for line in lines if line.strip().startswith('# '))
        for words in ('P10-156', 'list(seq), sorted(seq), reversed(seq) and enumerate(seq, start)', 'dict(zip(...))',
                      'a format spec other than an empty one or s', """f'{"_si_factor":10}'"""):
            with self.subTest(words=words):
                self.assertIn(words, comment)
        self.assertNotIn("a non-empty format spec that gives the text back (f'{\"_si_factor\":s}')", comment)

    def test_the_cap_test_of_follow_ups_22_uses_a_literal_side_length(self):
        """The side of the square zip past the cap is written as a number, its square asserted to exceed ZIP_ROWS, not
        searched for by a loop."""
        test = followups22.StandIns.test_the_rows_of_one_position_past_the_cap_cover_each_column_never_none
        source = inspect.getsource(test)
        self.assertNotIn('while', source)
        self.assertRegex(source, r'\n\s*side = \d+\s')
        self.assertIn('self.assertGreater(side * side, cap)', source)
        side = int(re.search(r'\n\s*side = (\d+)\s', source).group(1))
        self.assertGreater(side * side, followups13.ZIP_ROWS)

    def test_no_plant_is_caught_by_the_text_check_alone(self):
        for cases in CASES:
            for name, (text, _) in cases.items():
                with self.subTest(case=name):
                    compile(text, name, 'exec')
                    lines = text.splitlines()
                    self.assertFalse(any('getsource' + '(' in line and followups21.NAME in line for line in lines))

    def test_the_real_tests_still_have_one_reader(self):
        here = (HERE / 'test_ids_unit_followups23.py').read_text(encoding='utf-8')
        self.assertFalse(followups13.reads_si_factor_source(here))
        self.assertEqual(['test_ids_unit_followups13.py'], followups13.si_factor_source_readers(HERE))

    def test_the_ids_section_of_the_ifc_notes_names_the_new_forms(self):
        text = (REPO / 'docs' / 'ifc.md').read_text(encoding='utf-8')
        section = ' '.join(text[text.index('## IDS checks'):text.index('## IFC import to BIM-IR')].split())
        for words in ('P10-156', 'list(seq)', 'sorted(seq)', 'reversed(seq)', 'enumerate(seq, start)',
                      'loop depth above 0',
                      """f'{"_si_factor":s}' is followed""", 'tests/ifc/test_ids_unit_followups23.py'):
            with self.subTest(words=words):
                self.assertIn(words, section)


if __name__ == '__main__':
    unittest.main()
