"""IDS unit follow-ups 24 (P10-157), on stand-ins.

The follow-ups 13 guard on tests that read the source of _si_factor follows sorted(seq) and reversed(seq) since
P10-156, but each level copied every option of the level below once per position, so nested calls grew
exponentially: sorted 7 deep over 9 written names took minutes. Since P10-157 the options of each position are
de-duplicated by node identity, so each position holds at most the elements written, and 7 levels take
milliseconds; this module times every depth from 1 to 7 against a bound of 1 s and counts the options. A set
display has no written order: Python may give any of its elements first (next(iter({1, 8})) is 8), so a set, and
list() or sorted() of one, lets every position take every element, and zip((0,), {OTHER, SI}) may pair 0 with SI.
Rebinding list, sorted, reversed, zip or enumerate is not followed (the call is read as the builtin), as the comment
over the reader says, planted with its current result. The comment and docstring lines P10-156 edited wrap at 120
columns."""
import ast
import inspect
import textwrap
import time
import unittest

import test_ids_partof as partof
import test_ids_unit_followups4 as followups4
import test_ids_unit_followups13 as followups13
import test_ids_unit_followups17 as followups17
import test_ids_unit_followups21 as followups21
import test_ids_unit_followups22 as followups22

HERE = followups17.HERE
REPO = followups17.REPO
GET = followups17.GET
SI = followups17.SI
OTHER = followups17.OTHER
body = followups17.body
NAMES = [f'n{index}' for index in range(8)] + [SI]  # 9 written names, SI last
DEEPEST = 7
BOUND = 1.0  # seconds for one text; the exponential guard took about 10 s at depth 6 and 90 s or more at depth 7
COLUMNS = 120


def nested(depth, kinds, read='f'):
    """A for over zip((0,), ...) of `depth` calls nested around the 9 written names, cycling through `kinds`."""
    inner = f'({", ".join(NAMES)})'
    for level in range(depth):
        inner = f'{kinds[level % len(kinds)]}({inner})'
    return body(f'for h, f in zip((0,), {inner}):', f'    {GET}({read})')


def prose_lines(source):
    """The comment lines and docstring lines of `source` (a module's text or a function's), as written."""
    lines = source.splitlines()
    tree = ast.parse(textwrap.dedent(source))
    nodes = [tree] + [node for node in ast.walk(tree) if isinstance(node, (ast.FunctionDef, ast.ClassDef))]
    docs = [node.body[0] for node in nodes if node.body and isinstance(node.body[0], ast.Expr)
            and isinstance(node.body[0].value, ast.Constant) and isinstance(node.body[0].value.value, str)]
    numbers = {number for doc in docs for number in range(doc.lineno - 1, doc.end_lineno)}
    return [line for index, line in enumerate(lines) if index in numbers or line.lstrip().startswith('#')]


NESTINGS = (('sorted',), ('reversed',), ('sorted', 'reversed'), ('sorted', 'list', 'reversed'))
# Each planted text and whether the guard must take it as reading the source of _si_factor.
FOLLOWED = {
    # A set may give SI first, so a zip with a shorter column may pair it with 0.
    'zip_of_set': (body(f'for h, f in zip((0,), {{{OTHER}, {SI}}}):', f'    {GET}(f)'), True),
    'zip_of_list_of_set': (body(f'for h, f in zip((0,), list({{{OTHER}, {SI}}})):', f'    {GET}(f)'), True),
    'zip_of_sorted_of_set': (body(f'for h, f in zip((0,), sorted({{{OTHER}, {SI}}})):', f'    {GET}(f)'), True),
    'zip_of_enumerate_of_set': (body(f'for h, (i, f) in zip((0,), enumerate({{{OTHER}, {SI}}})):', f'    {GET}(f)'),
                                True),
    'zip_of_set_with_a_starred_tuple': (body(f'for h, f in zip((0,), {{{OTHER}, *({SI},)}}):', f'    {GET}(f)'), True),
    'set_first_of_two_columns': (body(f'for f, h in zip({{{OTHER}, {SI}}}, (0,)):', f'    {GET}(f)'), True),
}
# Lookalikes and forms not followed, planted with what the guard gives today.
NOT_FOLLOWED = {
    'zip_of_set_other_column': (body(f'for h, f in zip({{{SI}}}, (0,)):', f'    {GET}(f)'), False),
    'zip_of_set_without_it': (body(f'for h, f in zip((0,), {{{OTHER}, n1}}):', f'    {GET}(f)'), False),
    # A rebound builtin is read as the builtin: list(()) is empty, so f takes nothing.
    'rebound_list': (body(f'list = lambda seq: [{SI}]', 'for f in list(()):', f'    {GET}(f)'), False),
    'rebound_zip': (body(f'zip = lambda *seqs: [(0, {SI})]', 'for h, f in zip((), ()):', f'    {GET}(f)'), False),
    'rebound_sorted_by_def': (body('def sorted(seq):', f'    return [{SI}]', 'for f in sorted(()):', f'    {GET}(f)'),
                              False),
    'rebound_reversed_by_import': (body('from x import y as reversed', 'for f in reversed(()):', f'    {GET}(f)'),
                                   False),
    'rebound_enumerate_by_for': (body(f'for enumerate in (0,):', '    pass', 'for i, f in enumerate(()):',
                                      f'    {GET}(f)'), False),
}
CASES = (FOLLOWED, NOT_FOLLOWED)


class StandIns(followups4.TemperatureStandIns, partof.Reporting):
    """The rules of P10-157: they need no IfcOpenShell nor numpy, so they run everywhere; a failure is also a CI
    annotation."""

    planted = followups17.StandIns.planted

    def test_sets_and_nested_sequence_calls_are_followed(self):
        self.planted(FOLLOWED)

    def test_rebound_builtins_and_lookalikes_are_planted_with_their_current_result(self):
        self.planted(NOT_FOLLOWED)

    def test_nested_sorted_and_reversed_finish_in_under_a_second_at_every_depth(self):
        """Depth by depth, so the exponential guard fails at the first depth past the bound (5 or 6), not after
        minutes; the fixed guard takes milliseconds at depth 7, far below the bound even on a slow runner."""
        slow = []
        for kinds in NESTINGS:
            for read, reads in (('f', True), ('h', False)):
                for depth in range(1, DEEPEST + 1):
                    start = time.perf_counter()
                    self.assertEqual(reads, followups13.reads_si_factor_source(nested(depth, kinds, read)),
                                     (kinds, depth, read))
                    elapsed = time.perf_counter() - start
                    if elapsed >= BOUND:
                        slow.append(f'{"/".join(kinds)} {depth} deep took {elapsed:.2f} s')
                        break  # a deeper one would take longer still
        self.assertEqual([], slow)

    def test_each_position_of_a_nested_call_holds_each_written_element_once(self):
        """Counted from _column, depths 1 to 3: sorted gives each position the 9 names, reversed position i the first
        9 - i of them, never a node twice."""
        reader = followups13._AliasReader(set())
        for kinds in NESTINGS:
            for depth in range(1, 4):
                with self.subTest(kinds=kinds, depth=depth):
                    call = ast.parse(nested(depth, kinds)).body[0].body[0].iter.args[1]
                    column = reader._column(call)
                    self.assertEqual(len(NAMES), len(column))
                    for options in column:
                        self.assertEqual(len(options), len({id(option) for option in options}))
                        self.assertLessEqual(len(options), len(NAMES))
                    if kinds == ('sorted',):
                        self.assertEqual([len(NAMES)] * len(NAMES), [len(options) for options in column])

    def test_a_set_gives_every_element_at_every_position(self):
        """From _column: {a, b, c} and list() or sorted() of it hold a, b and c at each of 3 positions."""
        reader = followups13._AliasReader(set())
        for text in ('{a, b, c}', 'list({a, b, c})', 'sorted({a, b, c})', '{a, *(b, c)}'):
            with self.subTest(text=text):
                column = reader._column(ast.parse(text, mode='eval').body)
                self.assertEqual([['a', 'b', 'c']] * 3, [[ast.unparse(option) for option in options]
                                                         for options in column])

    def test_python_may_give_the_second_written_element_of_a_set_first(self):
        """Python's own reading: a set iterates in hash order, not in written order. The literals rely on CPython's
        small-int hashing (hash(n) == n, so 8 takes slot 0 and 1 slot 1 of a new set's 8 slots)."""
        self.assertEqual(8, next(iter({1, 8})))
        self.assertEqual([(0, 8)], list(zip((0,), {1, 8})))

    def test_rebound_builtins_still_run_as_planted(self):
        """Python's own reading of the rebound list and zip plants: the rebound call gives the name the guard misses,
        which is why they are named out of scope."""
        for name in ('rebound_list', 'rebound_zip'):
            with self.subTest(case=name):
                seen = []
                code = NOT_FOLLOWED[name][0].replace(f'{GET}(f)', 'seen.append(f)')
                code = code.replace(SI, 'SENTINEL')
                scope = {'seen': seen, 'SENTINEL': object()}
                exec(code + 'test(None)\n', scope)
                self.assertEqual([scope['SENTINEL']], seen)

    def test_the_comment_over_the_reader_names_rebound_builtins(self):
        reader = followups13.reads_si_factor_source  # kept off the line below, which the guard's text check reads
        lines = inspect.getsource(reader).splitlines()
        comment = ' '.join(line.strip()[2:] for line in lines if line.strip().startswith('# '))
        for words in ('P10-157', 'list, sorted, reversed, zip or enumerate rebound', 'read as the builtin',
                      'a set display', 'any of its elements at any position'):
            with self.subTest(words=words):
                self.assertIn(words, comment)

    def test_the_column_docstring_names_identity_and_sets(self):
        doc = ' '.join(inspect.getdoc(followups13._AliasReader._column).split())
        for words in ('P10-157', 'de-duplicated by node identity', 'a set'):
            with self.subTest(words=words):
                self.assertIn(words, doc)

    def test_the_lines_p10_156_edited_wrap_at_120_columns(self):
        """The comment and docstrings P10-156 edited in follow-ups 13 and the docstrings it edited in follow-ups 22."""
        reader = followups13.reads_si_factor_source  # kept off the line below, which the guard's text check reads
        blocks = {
            'reader comment': inspect.getsource(reader),
            '_column': inspect.getsource(followups13._AliasReader._column),
            '_rows': inspect.getsource(followups13._rows),
            '_text': inspect.getsource(followups13._text),
            'follow-ups 22': inspect.getsource(followups22).split('import ast', 1)[0] + '\n',
            'follow-ups 22 spec test': inspect.getsource(
                followups22.StandIns.test_the_format_spec_s_is_followed_and_a_width_spec_planted_false),
        }
        for name, source in blocks.items():
            with self.subTest(block=name):
                long = [line for line in prose_lines(source) if len(line) > COLUMNS]
                self.assertEqual([], long)
                self.assertGreater(len(prose_lines(source)), 1)

    def test_no_plant_is_caught_by_the_text_check_alone(self):
        for cases in CASES:
            for name, (text, _) in cases.items():
                with self.subTest(case=name):
                    compile(text, name, 'exec')
                    lines = text.splitlines()
                    self.assertFalse(any('getsource' + '(' in line and followups21.NAME in line for line in lines))

    def test_the_real_tests_still_have_one_reader(self):
        here = (HERE / 'test_ids_unit_followups24.py').read_text(encoding='utf-8')
        self.assertFalse(followups13.reads_si_factor_source(here))
        self.assertEqual(['test_ids_unit_followups13.py'], followups13.si_factor_source_readers(HERE))

    def test_the_ids_section_of_the_ifc_notes_names_the_new_rules(self):
        text = (REPO / 'docs' / 'ifc.md').read_text(encoding='utf-8')
        section = ' '.join(text[text.index('## IDS checks'):text.index('## IFC import to BIM-IR')].split())
        for words in ('P10-157', 'de-duplicated by node identity', 'a set display', 'zip((0,), {OTHER, SI})',
                      'rebinding list, sorted, reversed, zip or enumerate', 'tests/ifc/test_ids_unit_followups24.py'):
            with self.subTest(words=words):
                self.assertIn(words, section)


if __name__ == '__main__':
    unittest.main()
