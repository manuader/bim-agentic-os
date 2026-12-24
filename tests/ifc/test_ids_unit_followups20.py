"""IDS unit follow-ups 20 (P10-153), on stand-ins.

The follow-ups 13 guard on tests that read the source of _si_factor is planted on the forms P10-152 left open: a single for
target over enumerate, zip or items() of written sequences holds a tuple, never the function; a for over a written dict takes its
keys only; a capture inside a sequence, mapping or class pattern holds a part of the subject; a capture named again with `as`
inside parentheses and a capture in a case with a guard keep or make an alias. Subscripts, keywords and f-string conversions that
look like the followed forms but are not are planted False. Since P10-153 the guard also follows an f-string conversion !s of a
constant text (str of a text is that text) and reads a written dict as Python builds it: of duplicate keys the first key is kept
with the last value (1 and True are the same key), merging only equal constants and plain names; a call, subscript or attribute
key may differ each time it is read, so its pairs stay apart. `from inspect import getsource as gs` is still not followed, as the
comment over the reader says, and is planted with its current result. Red runs 51477707430 and 51508897689 failed on these plants
before the guard followed them; green run 51509051064 is the head merged. Since P10-154 two plain name keys are one key only
when nothing between them may run code (tests/ifc/test_ids_unit_followups21.py)."""
import inspect
import pathlib
import unittest

import test_ids_partof as partof
import test_ids_unit_followups4 as followups4
import test_ids_unit_followups13 as followups13
import test_ids_unit_followups17 as followups17
import test_ids_unit_followups19 as followups19

HERE = followups17.HERE
REPO = followups17.REPO
GET = followups17.GET
SI = followups17.SI
OTHER = followups17.OTHER
NAME = '_si_factor'
body = followups17.body

# Each planted text and whether the guard must take it as reading the source of _si_factor.
TUPLE_LOOPS = {
    # One target over enumerate, zip or items() takes a whole tuple, never the function.
    'for_enumerate_single_target': (body(f'for f in enumerate(({SI},)):', f'    {GET}(f)'), False),
    'for_zip_single_target': (body(f'for f in zip(({SI},)):', f'    {GET}(f)'), False),
    'for_items_single_target': (body(f"for f in {{'a': {SI}}}.items():", f'    {GET}(f)'), False),
    'comprehension_items_single_target': (body(f'x = [{GET}(f)', f"     for f in {{'a': {SI}}}.items()]"), False),
    # A for over a written dict takes its keys only, never its values.
    'for_dict_keys_only': (body(f"for f in {{'a': {SI}}}:", f'    {GET}(f)'), False),
    'for_enumerate_dict_keys_only': (body(f"for i, f in enumerate({{'a': {SI}}}):", f'    {GET}(f)'), False),
}
PATTERNS = {
    # A capture inside a sequence, mapping or class pattern holds a part of the subject, never the subject.
    'match_sequence': (body(f'match {SI}:', '    case [f]:', f'        {GET}(f)'), False),
    'match_class_keyword': (body(f'match {SI}:', '    case C(x=f):', f'        {GET}(f)'), False),
    'match_class_positional': (body(f'match {SI}:', '    case C(f):', f'        {GET}(f)'), False),
    'match_mapping': (body(f'match {SI}:', "    case {'k': f}:", f'        {GET}(f)'), False),
    'match_star': (body(f'match {SI}:', '    case [*f]:', f'        {GET}(f)'), False),
    # A capture named again with `as` in parentheses takes the whole subject under both names.
    'match_as_parenthesized_inner': (body(f'match {SI}:', '    case (f as g):', f'        {GET}(f)'), True),
    'match_as_parenthesized_outer': (body(f'match {SI}:', '    case (f as g):', f'        {GET}(g)'), True),
    # Python binds the capture before the guard (f = 1; match 2: case f if False: pass leaves f == 2), but the reader does not
    # prove the case is reached, so it over-approximates: the alias bound before the match is kept.
    'match_guard_keeps_alias': (body(f'f = {SI}', f'match {OTHER}:', '    case f if self.cond:', '        pass', f'{GET}(f)'),
                                True),
}
LOOKALIKES = {
    # Subscripts by the plain name of anything but vars(one object), globals() and a __dict__.
    'attribute_subscript': (body(f"f = self.ids.foo['{NAME}']", f'{GET}(f)'), False),
    'globals_with_argument': (body(f"f = globals(x)['{NAME}']", f'{GET}(f)'), False),
    'locals': (body(f"f = locals()['{NAME}']", f'{GET}(f)'), False),
    'vars_no_argument': (body(f"f = vars()['{NAME}']", f'{GET}(f)'), False),
    'vars_two_arguments': (body(f"f = vars(a, b)['{NAME}']", f'{GET}(f)'), False),
    'vars_keyword': (body(f"f = vars(o=self.ids)['{NAME}']", f'{GET}(f)'), False),
    'vars_argument_and_keyword': (body(f"f = vars(self.ids, k=v)['{NAME}']", f'{GET}(f)'), False),
    'globals_keyword': (body(f"f = globals(k=v)['{NAME}']", f'{GET}(f)'), False),
    # nullcontext gives its first argument or enter_result, never another keyword.
    'nullcontext_other_keyword': (body('from contextlib import nullcontext as nc', f'with nc(other={SI}) as f:', '    pass',
                                       f'{GET}(f)'), False),
    # keys() of a written dict takes no argument; with one it is no written sequence.
    'dict_keys_with_argument': (body(f'for f in {{{SI}: 1}}.keys(x):', f'    {GET}(f)'), False),
    # An f-string conversion !r or !a quotes the text, and a format spec pads it: never the plain name.
    'getattr_fstring_repr': (body("f = getattr(self.ids, f'{\"_si_factor\"!r}')", f'{GET}(f)'), False),
    'getattr_fstring_ascii': (body("f = getattr(self.ids, f'{\"_si_factor\"!a}')", f'{GET}(f)'), False),
    'getattr_fstring_spec': (body("f = getattr(self.ids, f'{\"_si_factor\":>12}')", f'{GET}(f)'), False),
}
FOLLOWED = {
    # An f-string conversion !s of a constant text is that text (P10-153).
    'getattr_fstring_str': (body("f = getattr(self.ids, f'{\"_si_factor\"!s}')", f'{GET}(f)'), True),
    'getattr_fstring_str_part': (body("f = getattr(self.ids, f'_si_{\"factor\"!s}')", f'{GET}(f)'), True),
    'getattr_fstring_str_other': (body("f = getattr(self.ids, f'{\"_offset_words\"!s}')", f'{GET}(f)'), False),
    'getattr_fstring_str_of_a_name': (body("f = getattr(self.ids, f'{name!s}')", f'{GET}(f)'), False),
    # A written dict as Python builds it: of duplicate keys the first key is kept with the last value (P10-153). Only constants
    # and plain names (since P10-154 with no code between) are known to be the same key; any other key, even written the same
    # way twice (next(it), x(), self.k[0], a property self.k), may differ each time, so its pairs stay apart (since P10-154 a
    # zip over such a dict lets each position take any pair written at it or after it).
    'duplicate_key_last_value_other': (body(f"for f in {{'a': {SI}, 'a': {OTHER}}}.values():", f'    {GET}(f)'), False),
    'duplicate_key_last_value_si': (body(f"for f in {{'a': {OTHER}, 'a': {SI}}}.values():", f'    {GET}(f)'), True),
    'duplicate_key_items': (body(f"for k, f in {{'a': {SI}, 'a': {OTHER}}}.items():", f'    {GET}(f)'), False),
    'duplicate_equal_constants': (body(f'for f in {{1: {SI}, True: {OTHER}}}.values():', f'    {GET}(f)'), False),
    'duplicate_equal_constants_si': (body(f'for k, f in {{1: {OTHER}, 1.0: {SI}}}.items():', f'    {GET}(f)'), True),
    'duplicate_key_named_twice': (body(f'for f in {{{SI}: 1, {SI}: 2}}:', f'    {GET}(f)'), True),
    'duplicate_name_keys_zipped': (body(f'for f, g in zip({{k: 1, k: 2}}, ({OTHER}, {SI})):', f'    {GET}(g)'), False),
    'duplicate_name_keys_last_value': (body(f'for f in {{k: {SI}, k: {OTHER}}}.values():', f'    {GET}(f)'), False),
    'duplicate_attribute_keys_zipped': (body(f'for f, g in zip({{{SI}: 1, {SI}: 2}}, ({OTHER}, {SI})):', f'    {GET}(g)'), True),
    'duplicate_call_keys_next': (body(f'for f in {{next(it): {SI}, next(it): {OTHER}}}.values():', f'    {GET}(f)'), True),
    'duplicate_call_keys': (body(f'for f in {{x(): {SI}, x(): {OTHER}}}.values():', f'    {GET}(f)'), True),
    'duplicate_subscript_keys': (body(f'for f in {{self.k[0]: {SI}, self.k[0]: {OTHER}}}.values():', f'    {GET}(f)'), True),
    'duplicate_property_keys': (body(f'for f in {{self.k: {SI}, self.k: {OTHER}}}.values():', f'    {GET}(f)'), True),
    'duplicate_name_keys_rebound_between': (body(f'for f in {{k: {SI}, j: (k := 1), k: {OTHER}}}.values():', f'    {GET}(f)'),
                                            True),
    'distinct_keys_zipped': (body(f'for f, g in zip({{{SI}: 1, {OTHER}: 2}}, ({OTHER}, {SI})):', f'    {GET}(g)'), True),
}
# Still not followed, as the comment over the reader says; planted with what the guard gives today.
NOT_FOLLOWED = {
    'getsource_imported_as': (body('from inspect import getsource as gs', f'gs({SI})'), False),
    'getsource_imported_as_module': ('from inspect import getsource as gs\nfrom ids_check import _si_factor\ngs(_si_factor)\n',
                                     False),
}
CASES = (TUPLE_LOOPS, PATTERNS, LOOKALIKES, FOLLOWED, NOT_FOLLOWED)


class StandIns(followups4.TemperatureStandIns, partof.Reporting):
    """The rules of P10-153: they need no IfcOpenShell nor numpy, so they run everywhere; a failure is also a CI annotation."""

    planted = followups17.StandIns.planted

    def test_a_single_target_over_tuples_and_a_for_over_dict_keys_bind_no_alias(self):
        self.planted(TUPLE_LOOPS)

    def test_nested_pattern_captures_are_no_alias_and_as_and_guards_keep_one(self):
        self.planted(PATTERNS)

    def test_lookalikes_of_the_followed_forms_are_not_the_function(self):
        self.planted(LOOKALIKES)

    def test_a_str_conversion_and_duplicate_dict_keys_are_read_as_python_does(self):
        self.planted(FOLLOWED)

    def test_what_is_not_followed_is_planted_with_its_current_result(self):
        self.planted(NOT_FOLLOWED)

    def test_no_plant_is_caught_by_the_text_check_alone(self):
        """A line that calls getsource on _si_factor is read as a reader before the code is walked: no plant may hold one."""
        for cases in CASES:
            for name, (text, _) in cases.items():
                with self.subTest(case=name):
                    compile(text, name, 'exec')
                    self.assertFalse(any('getsource' + '(' in line and NAME in line for line in text.splitlines()), text)

    def test_the_real_tests_still_have_one_reader(self):
        self.assertFalse(followups13.reads_si_factor_source(pathlib.Path(__file__).read_text(encoding='utf-8')))
        self.assertEqual(['test_ids_unit_followups13.py'], followups13.si_factor_source_readers(HERE))

    def test_the_comment_over_the_reader_names_the_new_rules_and_what_is_not_followed(self):
        reader = followups13.reads_si_factor_source  # kept off the line below, which the guard's text check reads
        lines = inspect.getsource(reader).splitlines()
        comment = ' '.join(line.strip()[2:] for line in lines if line.strip().startswith('# '))
        for words in ('an f-string conversion !s of a constant text', 'the first key with the last value',
                      'an f-string with a conversion other than !s or a format spec', 'a getsource itself bound to another name',
                      'P10-153'):
            with self.subTest(words=words):
                self.assertIn(words, comment)

    def test_the_follow_ups_19_docstring_cites_its_red_and_green_runs(self):
        """Run 51447407085 is the red run of the P10-152 branch, 51447891363 its green run on the head that was merged."""
        for run in ('51447407085', '51447891363'):
            with self.subTest(run=run):
                self.assertIn(run, followups19.__doc__)

    def test_the_ids_section_of_the_ifc_notes_names_the_new_rules(self):
        text = (REPO / 'docs' / 'ifc.md').read_text(encoding='utf-8')
        section = ' '.join(text[text.index('## IDS checks'):text.index('## IFC import to BIM-IR')].split())
        for words in ('P10-153', '!s', 'duplicate keys', 'a single for target', 'getsource imported as another name',
                      'tests/ifc/test_ids_unit_followups20.py'):
            with self.subTest(words=words):
                self.assertIn(words, section)


if __name__ == '__main__':
    unittest.main()
