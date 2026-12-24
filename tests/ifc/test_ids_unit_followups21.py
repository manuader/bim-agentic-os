"""IDS unit follow-ups 21 (P10-154), on stand-ins.

The follow-ups 13 guard on tests that read the source of _si_factor is planted on the f-string and dict forms P10-153 left open.
Since P10-154 it follows an empty format spec (f'{"_si_factor":}' formats a text as it is) and a nested f-string of constants
(f'{f"_si_factor"!s}'), and a plain name written twice as a dict key is one key only when nothing between its two places may run
code: a call, subscript, operator, := or any expression but a constant, a name or an attribute read between them (g() may rebind
k) keeps both pairs. A non-empty format spec that leaves the text as it is (:s), a constant under unary minus (-1 and -1.0 are one
key, but are not folded, so both pairs stay) and a property read between two name keys that rebinds the name are not followed, as
the comment over the reader says, each planted with its current result. Red runs 51550197848 and 51572297293 failed on these
plants before the guard followed them; green runs 51550651350 and 51572478127 passed on the branch, the latter on the head merged.
Since P10-155 a zip past ZIP_ROWS combinations at one position gives each target leaf every option of its column
(tests/ifc/test_ids_unit_followups22.py)."""
import inspect
import pathlib
import unittest

import test_ids_partof as partof
import test_ids_unit_followups4 as followups4
import test_ids_unit_followups13 as followups13
import test_ids_unit_followups17 as followups17
import test_ids_unit_followups20 as followups20

HERE = followups17.HERE
REPO = followups17.REPO
GET = followups17.GET
SI = followups17.SI
OTHER = followups17.OTHER
NAME = '_si_factor'
body = followups17.body


def getattr_of(name):
    """A plant that reads getattr(self.ids, <name>) into f and the source of f; `name` is written as Python source."""
    return body(f'f = getattr(self.ids, {name})', f'{GET}(f)')


# Each planted text and whether the guard must take it as reading the source of _si_factor.
FSTRINGS = {
    # An empty format spec formats a text as it is: format('_si_factor', '') == '_si_factor' (P10-154).
    'empty_spec': (getattr_of("f'{\"_si_factor\":}'"), True),
    'empty_spec_after_str': (getattr_of("f'{\"_si_factor\"!s:}'"), True),
    'empty_spec_of_constants': (getattr_of("f'{\"_si_factor\":{\"\"}}'"), True),
    'empty_spec_part': (getattr_of("f'_si_{\"factor\":}'"), True),
    'empty_spec_other': (getattr_of("f'{\"_offset_words\":}'"), False),
    'empty_spec_after_repr': (getattr_of("f'{\"_si_factor\"!r:}'"), False),
    'spec_of_constants_not_empty': (getattr_of("f'{\"_si_factor\":{\">12\"}}'"), False),
    'spec_with_placeholder': (getattr_of("f'{\"_si_factor\":{w}}'"), False),
    # A nested f-string of constants is its text (P10-154).
    'nested': (getattr_of("f'{f\"_si_factor\"!s}'"), True),
    'nested_no_conversion': (getattr_of("f'{f\"_si_factor\"}'"), True),
    'nested_part': (getattr_of("f'_si_{f\"factor\"}'"), True),
    'nested_twice': (getattr_of("f'{f\"{\"_si_factor\"}\"}'"), True),
    'nested_other': (getattr_of("f'{f\"_offset_words\"!s}'"), False),
    'nested_repr': (getattr_of("f'{f\"_si_factor\"!r}'"), False),
    'nested_spec': (getattr_of("f'{f\"_si_factor\":>12}'"), False),
    'nested_placeholder': (getattr_of("f'{f\"{name}\"}'"), False),
}
NAME_KEYS = {
    # A plain name written twice is one key only when nothing between its two places may run code (P10-154): g() may rebind k,
    # so {k: SI, g(): 0, k: OTHER} may hold SI under the first k.
    'call_key_between': (body(f'for f in {{k: {SI}, g(): 0, k: {OTHER}}}.values():', f'    {GET}(f)'), True),
    'call_value_between': (body(f'for f in {{k: {SI}, j: g(), k: {OTHER}}}.values():', f'    {GET}(f)'), True),
    'subscript_between': (body(f'for f in {{k: {SI}, j: m[0], k: {OTHER}}}.values():', f'    {GET}(f)'), True),
    'operator_between': (body(f'for f in {{k: {SI}, j: a + b, k: {OTHER}}}.values():', f'    {GET}(f)'), True),
    'comprehension_between': (body(f'for f in {{k: {SI}, j: [x for x in y], k: {OTHER}}}.values():', f'    {GET}(f)'), True),
    'call_between_zipped': (body(f'for f, g in zip({{k: 1, g(): 0, k: 2}}, ({OTHER}, {OTHER}, {SI})):', f'    {GET}(g)'), True),
    # Nothing that runs code between: one key, the first with the last value.
    'name_and_constant_between': (body(f'for f in {{k: {SI}, j: 0, m: n, k: {OTHER}}}.values():', f'    {GET}(f)'), False),
    'call_before_both': (body(f'for f in {{g(): 0, k: {SI}, k: {OTHER}}}.values():', f'    {GET}(f)'), False),
    'call_after_both': (body(f'for f in {{k: {SI}, k: {OTHER}, j: g()}}.values():', f'    {GET}(f)'), False),
    'call_between_then_none': (body(f'for f in {{k: {OTHER}, g(): 0, k: {SI}, k: {OTHER}}}.values():', f'    {GET}(f)'), False),
    # A constant is the same key whatever runs between its two places.
    'constant_keys_call_between': (body(f"for f in {{'a': {SI}, g(): 0, 'a': {OTHER}}}.values():", f'    {GET}(f)'), False),
}
ZIPPED = {
    # Python may merge pairs kept apart (k may be rebound by g(), x() may give one key twice, k may equal 'a'), and then holds
    # fewer pairs, so each position may hold any pair written at it or after it: a zip may reach a pair past the shorter
    # column's length as written (P10-154).
    'zip_dict_keys_first': (body(f'for f, h in zip({{k: 0, g(): 0, k: 0, {SI}: 0}}, (1, 2, 3)):', f'    {GET}(f)'), True),
    'zip_dict_values_second': (body(f'for h, f in zip((1, 2, 3), {{k: 0, g(): 0, k: 1, j: {SI}}}.values()):', f'    {GET}(f)'),
                               True),
    'zip_dict_keys_method': (body(f'for h, f in zip((1, 2, 3), {{k: 0, g(): 0, k: 1, {SI}: 0}}.keys()):', f'    {GET}(f)'),
                             True),
    'zip_list_dict_values': (body(f'for h, f in zip([1, 2, 3], {{k: 0, g(): 0, k: 1, j: {SI}}}.values()):', f'    {GET}(f)'),
                             True),
    'zip_call_keys': (body(f'for f, h in zip({{x(): 0, x(): 0, {SI}: 0}}, (1, 2)):', f'    {GET}(f)'), True),
    'zip_name_beside_constant': (body(f"for h, f in zip((1,), {{k: 0, 'a': {SI}}}.values()):", f'    {GET}(f)'), True),
    'enumerate_zip_dict': (body(f'for i, (h, f) in enumerate(zip((1, 2), {{k: 0, g(): 0, k: 0, j: {SI}}}.values())):',
                                f'    {GET}(f)'), True),
    'zip_dict_items': (body(f'for h, (k2, f) in zip((1,), {{x(): 0, x(): {SI}}}.items()):', f'    {GET}(f)'), True),
    # Unequal constants are always distinct keys, so the positions are Python's; the other column holds no alias.
    'zip_constant_keys_truncated': (body(f"for h, f in zip((1,), {{'a': 0, 'b': 1, 'c': {SI}}}.values()):", f'    {GET}(f)'),
                                    False),
    'zip_empty_column': (body(f'for h, f in zip((), {{k: 0, g(): 0, j: {SI}}}.values()):', f'    {GET}(f)'), False),
    'zip_other_column': (body(f'for h, f in zip((1, 2), {{k: 0, g(): 0, k: 0, j: {SI}}}.values()):', f'    {GET}(h)'), False),
}
# Not followed, as the comment over the reader says; planted with what the guard gives today.
NOT_FOLLOWED = {
    # format('_si_factor', '10') is the text too, but only an empty format spec and s (since P10-156, which follows the
    # spec s planted here until then; follow-ups 23) are read.
    'spec_width': (getattr_of("f'{\"_si_factor\":10}'"), False),
    # -1 == -1.0, so Python holds OTHER only; a constant under unary minus is not folded, so both pairs stay.
    'unary_minus_keys': (body(f'for f in {{-1: {SI}, -1.0: {OTHER}}}.values():', f'    {GET}(f)'), True),
    'unary_minus_keys_other': (body(f'for f in {{-1: {OTHER}, -1.0: {SI}}}.values():', f'    {GET}(f)'), True),
    # An attribute read between two name keys is taken to run no code: a property that rebinds k is not followed.
    'attribute_between': (body(f'for f in {{k: {SI}, j: self.k, k: {OTHER}}}.values():', f'    {GET}(f)'), False),
}
CASES = (FSTRINGS, NAME_KEYS, ZIPPED, NOT_FOLLOWED)


class StandIns(followups4.TemperatureStandIns, partof.Reporting):
    """The rules of P10-154: they need no IfcOpenShell nor numpy, so they run everywhere; a failure is also a CI annotation."""

    planted = followups17.StandIns.planted

    def test_an_empty_format_spec_and_a_nested_fstring_of_constants_are_the_text(self):
        self.planted(FSTRINGS)

    def test_a_name_key_is_one_key_only_when_nothing_between_may_run_code(self):
        self.planted(NAME_KEYS)

    def test_a_zip_over_a_dict_that_python_may_shorten_reaches_every_later_pair(self):
        self.planted(ZIPPED)

    def test_what_is_not_followed_is_planted_with_its_current_result(self):
        self.planted(NOT_FOLLOWED)

    def test_the_plants_are_python_and_reach_python_as_the_guard_reads_them(self):
        """Each f-string plant gives the name the guard reads it as, and a plant read as the function gives _si_factor."""
        class Ids:
            _si_factor = _offset_words = None
        for cases in (FSTRINGS, NOT_FOLLOWED):
            for name, (text, reads) in cases.items():
                if 'getattr(self.ids, ' not in text:
                    continue
                with self.subTest(case=name):
                    written = text.split('getattr(self.ids, ', 1)[1].split(')\n', 1)[0]
                    try:
                        value = eval(written, {'name': 'n', 'w': '>12'})
                    except NameError:
                        value = None
                    if reads:
                        self.assertEqual(NAME, value)
                        self.assertTrue(hasattr(Ids, value))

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
        for words in ('an empty format spec', 'a nested f-string of constants', 'nothing between its two places may run code',
                      'conservatively', 'any pair written at it or after it',
                      'a non-empty format spec that gives the text back', 'a constant under unary minus',
                      'a property read between two name keys', 'P10-154'):
            with self.subTest(words=words):
                self.assertIn(words, comment)
        for narrowed in ('only equal constants and a plain name with no := in the dict are taken as one key',):
            with self.subTest(narrowed=narrowed):
                self.assertNotIn(narrowed, comment)

    def test_the_follow_ups_20_docstring_cites_its_red_and_green_runs(self):
        """Runs 51477707430 and 51508897689 are red runs of the P10-153 branch, 51509051064 its green run on the head merged."""
        for run in ('51477707430', '51508897689', '51509051064'):
            with self.subTest(run=run):
                self.assertIn(run, followups20.__doc__)

    def test_the_ids_section_of_the_ifc_notes_names_the_new_rules(self):
        text = (REPO / 'docs' / 'ifc.md').read_text(encoding='utf-8')
        section = ' '.join(text[text.index('## IDS checks'):text.index('## IFC import to BIM-IR')].split())
        for words in ('P10-154', 'empty format spec', 'nested f-string', 'a call between', 'unary minus',
                      'any pair written at it or after it',
                      'tests/ifc/test_ids_unit_followups21.py'):
            with self.subTest(words=words):
                self.assertIn(words, section)
        self.assertNotIn('only equal constants and a plain name are merged', section)


if __name__ == '__main__':
    unittest.main()
