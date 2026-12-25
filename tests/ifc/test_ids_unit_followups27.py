"""IDS unit follow-ups 27 (P10-160), on stand-ins.

Since P10-159 the follow-ups 13 guard reads a starred name, call or dict in a set (`f, g = {*xs, SI}`) as elements
that are never an alias. Any other starred value in a set that is not a written tuple, list or set (a slice, a
comprehension, a conditional: `x, f = {*[SI][:1], 0}`, `f, = {*((SI,) if xs else ())}`) is read the same way, though
Python may well spread SI from it: the comment over the reader names that, and those forms are planted False here
with Python's own reading shown beside them. Since P10-160 a starred written tuple or list inside a set is read as a
set, since a set keeps no order: a starred name in it (`x, f = {*(*xs, SI)}`) is spread as one directly in the set,
so each leaf may take SI (planted True), while the same tuple starred in a written tuple or list stays out of scope.
The follow-ups 26 plant that lets f take SI where Python never gives it (`f, x = (*{a, b}, SI)`) now says so in its
name."""
import ast
import inspect
import io
import time
import tokenize
import unittest

import test_ids_partof as partof
import test_ids_unit_followups4 as followups4
import test_ids_unit_followups13 as followups13
import test_ids_unit_followups17 as followups17
import test_ids_unit_followups21 as followups21
import test_ids_unit_followups25 as followups25
import test_ids_unit_followups26 as followups26

HERE = followups17.HERE
REPO = followups17.REPO
GET = followups17.GET
SI = followups17.SI
OTHER = followups17.OTHER
body = followups17.body
run = followups26.run
COLUMNS = 120
BOUND = 1.0  # seconds for one text
NEVER_READS = 'slot_from_a_starred_set_on_python_never_reads'

# Each planted text and whether the guard must take it as reading the source of _si_factor.
FOLLOWED = {
    'leaf_from_a_starred_tuple_with_a_starred_name_in_a_set': (body(f'x, f = {{*(*xs, {SI})}}', f'{GET}(f)'), True),
    'other_leaf_from_it': (body(f'x, f = {{*(*xs, {SI})}}', f'{GET}(x)'), True),
    'order_inside_a_set_does_not_matter': (body(f'x, f = {{*({SI}, *xs)}}', f'{GET}(x)'), True),
    'starred_list_with_a_starred_name_in_a_set': (body(f'x, f = {{*[*xs, {SI}]}}', f'{GET}(f)'), True),
    'starred_target_from_it': (body(f'*_, f = {{*(*xs, {SI})}}', f'{GET}(f)'), True),
    'for_over_it': (body(f'for f in {{*(*xs, {SI})}}:', f'    {GET}(f)'), True),
    'zip_over_it': (body(f'for h, f in zip((0, 1), {{*(*xs, {SI})}}):', f'    {GET}(f)'), True),
    'nested_starred_tuples_in_a_set': (body(f'x, f = {{*(*(*xs, {OTHER}), {SI})}}', f'{GET}(f)'), True),
    'spread_set_with_it_in_a_tuple': (body(f'x, f = (*{{*(*xs, {SI})}},)', f'{GET}(f)'), True),
}
# Forms read as never an alias, though Python may give SI from them, and lookalikes, planted with what the guard gives.
NOT_FOLLOWED = {
    'starred_slice_in_a_set': (body(f'x, f = {{*[{SI}][:1], 0}}', f'{GET}(x)'), False),
    'starred_conditional_in_a_set': (body(f'f, = {{*(({SI},) if xs else ())}}', f'{GET}(f)'), False),
    'starred_comprehension_in_a_set': (body(f'x, f = {{*[g for g in ({SI},)], 0}}', f'{GET}(x)'), False),
    'starred_tuple_with_a_starred_name_in_a_tuple': (body(f'x, f = (*(*xs, {SI}),)', f'{GET}(f)'), False),
    'starred_tuple_with_a_starred_name_without_it': (body(f'x, f = {{*(*xs, {OTHER})}}', f'{GET}(f)'), False),
    'starred_tuple_in_a_set_ends_an_alias': (body(f'f = {SI}', f'x, f = {{*(*xs, {OTHER})}}', f'{GET}(f)'), False),
}
CASES = (FOLLOWED, NOT_FOLLOWED)


def key_lines(source, name):
    """The indexes of the lines of `source` that write `name` as a key. The rules:

    - the name quoted is a string token of code starting its line and followed by ':' (P10-163);
    - a line inside a docstring or another string, or a comment line, holds no such token, whatever it starts with;
    - the ':' is needed, so a set or list element `'NAME',` is not a key line (P10-164);
    - a double-quoted key `"NAME":` is counted like a single-quoted one (P10-164);
    - a prefixed (`r'NAME':`) or triple-quoted key is not counted: the token is not the name in plain quotes (P10-165);
    - tokens are read up to the first error, as a stand-in may be a fragment: from Python 3.12 tokenize raises at an
      unterminated string, so a key after an unterminated string is not counted; 3.11 reads on and counts it."""
    quoted = (f"'{name}'", f'"{name}"')
    tokens = []
    try:
        for token in tokenize.generate_tokens(io.StringIO(source).readline):
            tokens.append(token)
    except (tokenize.TokenError, SyntaxError):
        pass
    code = [token for token in tokens if token.type not in (tokenize.NL, tokenize.COMMENT)]
    keys = []
    for index, token in enumerate(code):
        before = code[index - 1] if index else None
        first = before is None or before.end[0] < token.start[0] or before.type in (tokenize.INDENT, tokenize.DEDENT)
        after = code[index + 1] if index + 1 < len(code) else None
        if token.type == tokenize.STRING and token.string in quoted and first and after is not None \
                and after.type == tokenize.OP and after.string == ':':
            keys.append(token.start[0] - 1)
    return keys


def comment_block(source, name):
    """The comment lines right over the line that writes the plant name as a key, joined as one text (P10-161). That
    line must be one: none, or more than one, raises AssertionError saying so, also under python -O (P10-162). A line
    writes the key when the name quoted is a string token of code starting its line and followed by ':', so a docstring
    or comment line starting with the key is neither that line nor a duplicate of it (P10-163, key_lines)."""
    lines = source.splitlines()
    keys = key_lines(source, name)
    if not keys:
        raise AssertionError(f"no line writes '{name}' as a key")
    if len(keys) > 1:
        raise AssertionError(f"{len(keys)} lines write '{name}' as a key (lines {', '.join(str(k + 1) for k in keys)})")
    index = keys[0]
    block = []
    while index > 0 and lines[index - 1].strip().startswith('#'):
        index -= 1
        block.insert(0, lines[index].strip()[1:].strip())
    return ' '.join(block)


class StandIns(followups4.TemperatureStandIns, partof.Reporting):
    """The rules of P10-160: they need no IfcOpenShell nor numpy, so they run everywhere; a failure is also a CI
    annotation."""

    planted = followups17.StandIns.planted

    def test_a_starred_tuple_or_list_in_a_set_is_read_as_a_set(self):
        self.planted(FOLLOWED)

    def test_other_starred_values_in_a_set_and_lookalikes_are_planted_with_their_result(self):
        self.planted(NOT_FOLLOWED)

    def test_python_reads_as_the_plants_say(self):
        """Python's own reading: each starred value in a set that the guard reads as never an alias may give SI, which
        the guard misses, as the comment over the reader names; a starred tuple in a set gives SI as the plants say.
        CPython's small-int hashing (hash(n) == n) puts 0 and 8 in one slot of a new set's 8 slots, so the first added
        comes first: {8, 0} gives 8 to x, {0, 8} gives 8 to f."""
        self.assertEqual([0, 8], [hash(0), hash(8)])
        self.assertEqual([8], run(NOT_FOLLOWED['starred_slice_in_a_set'][0]))
        self.assertEqual([8], run(NOT_FOLLOWED['starred_conditional_in_a_set'][0]))
        self.assertEqual([8], run(NOT_FOLLOWED['starred_comprehension_in_a_set'][0]))
        self.assertEqual([8], run(FOLLOWED['leaf_from_a_starred_tuple_with_a_starred_name_in_a_set'][0]))
        self.assertEqual([8], run(FOLLOWED['order_inside_a_set_does_not_matter'][0]))
        self.assertEqual([8], run(FOLLOWED['other_leaf_from_it'][0], xs=(9,)))
        with self.assertRaises(ValueError):  # x, f = {8}: too few values, so nothing is bound
            run(FOLLOWED['leaf_from_a_starred_tuple_with_a_starred_name_in_a_set'][0], xs=())
        self.assertNotIn(8, run(NOT_FOLLOWED['starred_tuple_with_a_starred_name_without_it'][0]))

    def test_the_over_approximation_plant_says_python_never_reads_it(self):
        """The follow-ups 26 plant that lets f take SI is named for what Python does: it never gives f SI."""
        self.assertNotIn('slot_from_a_starred_set_on', followups26.FOLLOWED)
        self.assertIn(NEVER_READS, followups26.FOLLOWED)
        text, reads = followups26.FOLLOWED[NEVER_READS]
        self.assertTrue(reads)
        self.assertNotIn(8, run(text))
        source = (HERE / 'test_ids_unit_followups26.py').read_text(encoding='utf-8')
        self.assertIn('Python never', comment_block(source, NEVER_READS))  # P10-161: its own block, however wrapped

    def test_the_loose_spread_reads_a_starred_tuple_in_a_set_as_a_set(self):
        """From _loose: (*xs, SI) starred in a set gives SI, the order lost from its first position and more elements
        than written; in a tuple it is still not read."""
        spread, unordered, unbounded = followups13._loose(ast.parse('{*(*xs, a)}', mode='eval').body.elts, True)
        self.assertEqual((['a'], 0, True), ([ast.unparse(element) for element in spread], unordered, unbounded))
        self.assertIsNone(followups13._loose(ast.parse('(*(*xs, a),)', mode='eval').body.elts))

    def test_nested_starred_tuples_in_a_set_stay_fast(self):
        """Starred tuples with a starred name nested 5 deep in a set over 9 names, under 1 s."""
        inner = ', '.join(followups25.NAMES)
        for _ in range(5):
            inner = f'*(*xs, {inner})'
        for text in (body(f'x, f = {{{inner}}}', f'{GET}(f)'), body(f'for f in sorted({{{inner}}}):', f'    {GET}(f)')):
            with self.subTest(text=text):
                start = time.perf_counter()
                self.assertTrue(followups13.reads_si_factor_source(text))
                self.assertLess(time.perf_counter() - start, BOUND)

    def test_the_comment_over_the_reader_names_the_new_rules(self):
        reader = followups13.reads_si_factor_source  # kept off the line below, which the guard's text check reads
        lines = inspect.getsource(reader).splitlines()
        comment = ' '.join(line.strip()[2:] for line in lines if line.strip().startswith('# '))
        for words in ('P10-160', 'any starred value in a set other than a written tuple, list or set',
                      'x, f = {*[SI][:1], 0}', 'f, = {*((SI,) if xs else ())}', 'x, f = {*(*xs, SI)}',
                      'read as never an alias'):
            with self.subTest(words=words):
                self.assertIn(words, comment)
        self.assertNotIn('the elements a starred name, call or dict in a set spreads', comment)

    def test_the_loose_docstring_names_the_new_rule(self):
        doc = ' '.join(inspect.getdoc(followups13._loose).split())
        for words in ('P10-160', 'read as a set'):
            with self.subTest(words=words):
                self.assertIn(words, doc)

    def test_every_line_of_follow_ups_27_wraps_at_120_columns(self):
        lines = (HERE / 'test_ids_unit_followups27.py').read_text(encoding='utf-8').splitlines()
        self.assertEqual([], [index + 1 for index, line in enumerate(lines) if len(line) > COLUMNS])

    def test_no_plant_is_caught_by_the_text_check_alone(self):
        for cases in CASES:
            for name, (text, _) in cases.items():
                with self.subTest(case=name):
                    compile(text, name, 'exec')
                    lines = text.splitlines()
                    self.assertFalse(any('getsource' + '(' in line and followups21.NAME in line for line in lines))

    def test_the_real_tests_still_have_one_reader(self):
        here = (HERE / 'test_ids_unit_followups27.py').read_text(encoding='utf-8')
        self.assertFalse(followups13.reads_si_factor_source(here))
        self.assertEqual(['test_ids_unit_followups13.py'], followups13.si_factor_source_readers(HERE))

    def test_the_ids_section_of_the_ifc_notes_names_the_new_rules(self):
        text = (REPO / 'docs' / 'ifc.md').read_text(encoding='utf-8')
        section = ' '.join(text[text.index('## IDS checks'):text.index('## IFC import to BIM-IR')].split())
        for words in ('P10-160', 'x, f = {*(*xs, SI)}', 'x, f = {*[SI][:1], 0}', 'f, = {*((SI,) if xs else ())}',
                      'tests/ifc/test_ids_unit_followups27.py'):
            with self.subTest(words=words):
                self.assertIn(words, section)


if __name__ == '__main__':
    unittest.main()
