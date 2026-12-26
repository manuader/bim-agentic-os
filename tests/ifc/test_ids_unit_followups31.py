"""IDS unit follow-ups 31 (P10-164), on stand-ins.

The follow-ups 27 key_lines reader counts a line as writing the plant name as a key only when the quoted name is
followed by ':', so a set or list element written `'NAME',` is no key line; a double-quoted key `"NAME":` is counted
like a single-quoted one; tokens are read up to the first tokenize error, so a key written after an unterminated
string is not counted (Python 3.12 and later raise there; 3.11 reads on, and the 3.11 result is pinned). The code
tree of test_ids.py, as last wrapped in P10-163, is pinned by a digest of its shape, and the follow-ups 29 docstring
leaves the paragraph-end check of the comment over the reader to follow-ups 28."""
import ast
import hashlib
import inspect
import sys
import unittest

import test_ids_partof as partof
import test_ids_unit_followups4 as followups4
import test_ids_unit_followups13 as followups13
import test_ids_unit_followups17 as followups17
import test_ids_unit_followups27 as followups27
import test_ids_unit_followups29 as followups29

HERE = followups17.HERE
REPO = followups17.REPO
COLUMNS = 120
NAME = followups27.NEVER_READS
# Fields that differ between Python versions for the same code, left out of the shape.
VERSION_FIELDS = ('kind', 'type_comment', 'type_params')
# The shape digest of test_ids.py as wrapped in P10-163 (commit 84eb0f76). After a deliberate change to its code, set
# it to the value printed by: cd tests/ifc && python -c "import test_ids_unit_followups31 as f; print(f.digest())"
TEST_IDS_DIGEST = 'a3bfc4220c6f182628b85dce286e664d678001a2098a1e52c233663f660307be'
# Plants for key_lines: the source lines and the indexes of the lines it must count.
KEYS = {
    'set_element': (['FOLLOWED = {', f"    '{NAME}',", '}'], []),
    'list_element': (['FOLLOWED = [', f"    '{NAME}',", ']'], []),
    'element_then_key': (['NAMES = {', f"    '{NAME}',", '}', 'FOLLOWED = {', f"    '{NAME}': 1,", '}'], [4]),
    'double_quoted_key': (['FOLLOWED = {', f'    "{NAME}": 1,', '}'], [1]),
    'double_quoted_element': (['FOLLOWED = {', f'    "{NAME}",', '}'], []),
    'key_before_an_unterminated_string': (['FOLLOWED = {', f"    '{NAME}': 1,", '}', "x = 'open"], [1]),
    'key_after_an_unterminated_string': (["x = 'open", 'FOLLOWED = {', f"    '{NAME}': 1,", '}'], []),
}
TOKENIZE_RAISES = sys.version_info >= (3, 12)
# What key_lines counts on Python 3.11, whose tokenize reads on past the unterminated string (P10-165).
READ_ON = {'key_before_an_unterminated_string': [1], 'key_after_an_unterminated_string': [2]}


def shape(node):
    """The tree of `node` as text: each node's type and its fields, the empty and version-dependent ones left out, so
    the same code gives the same text on Python 3.12 and 3.13 (ast.dump does not: 3.13 drops empty fields). A field
    left out is a missing (None) one or only empty lists (P10-165), so Constant(value=None) prints as Constant()."""
    if isinstance(node, ast.AST):
        fields = []
        for field in node._fields:
            value = getattr(node, field, None)
            if field in VERSION_FIELDS or value is None or isinstance(value, list) and not value:
                continue
            fields.append(f'{field}={shape(value)}')
        return f"{type(node).__name__}({', '.join(fields)})"
    if isinstance(node, list):
        return f"[{', '.join(shape(item) for item in node)}]"
    return repr(node)


def digest(name='test_ids.py'):
    source = (HERE / name).read_text(encoding='utf-8')
    return hashlib.sha256(shape(ast.parse(source)).encode('utf-8')).hexdigest()


class StandIns(followups4.TemperatureStandIns, partof.Reporting):
    """The rules of P10-164: they need no IfcOpenShell nor numpy, so they run everywhere; a failure is also a CI
    annotation."""

    def check(self, name):
        lines, keys = KEYS[name]
        self.assertEqual(keys, followups27.key_lines('\n'.join(lines), NAME))

    def test_a_set_or_list_element_is_no_key_line(self):
        for name in ('set_element', 'list_element', 'element_then_key', 'double_quoted_element'):
            with self.subTest(case=name):
                self.check(name)
        with self.assertRaises(AssertionError) as raised:
            followups27.comment_block('\n'.join(KEYS['set_element'][0]), NAME)
        self.assertIn(f"no line writes '{NAME}' as a key", str(raised.exception))

    def test_a_double_quoted_key_is_counted(self):
        self.check('double_quoted_key')
        lines = ['FOLLOWED = {', '    # Python never gives f SI.', f'    "{NAME}": 1,', '}']
        self.assertEqual('Python never gives f SI.', followups27.comment_block('\n'.join(lines), NAME))

    def test_tokens_are_read_up_to_the_first_error(self):
        """From Python 3.12 tokenize raises at the unterminated string; 3.11 reads on, so it counts the key after it
        (P10-165)."""
        for name in ('key_before_an_unterminated_string', 'key_after_an_unterminated_string'):
            with self.subTest(case=name):
                if TOKENIZE_RAISES:
                    self.check(name)
                else:
                    self.assertEqual(READ_ON[name], followups27.key_lines('\n'.join(KEYS[name][0]), NAME))

    def test_the_key_lines_docstring_names_the_rules(self):
        doc = ' '.join(inspect.getdoc(followups27.key_lines).split())
        for words in ('P10-164', "a set or list element `'NAME',` is not a key line",
                      'double-quoted', 'a key after an unterminated string is not counted'):
            with self.subTest(words=words):
                self.assertIn(words, doc)

    def test_test_ids_keeps_its_code_tree(self):
        """The shape of test_ids.py as wrapped in P10-163; see TEST_IDS_DIGEST to update it after a deliberate
        change."""
        self.assertEqual(TEST_IDS_DIGEST, digest())

    def test_the_shape_skips_version_fields_and_tells_code_apart(self):
        self.assertEqual(shape(ast.parse('x = 1')), shape(ast.parse('x = 1  # a comment')))
        self.assertNotEqual(shape(ast.parse('x = 1')), shape(ast.parse('x = 2')))
        self.assertNotIn('type_params', shape(ast.parse('def f(): pass')))

    def test_the_follow_ups_29_docstring_leaves_the_reader_comment_to_follow_ups_28(self):
        doc = ' '.join(inspect.getdoc(followups29).split())
        self.assertNotIn('The comment over the reader marks its paragraph ends', doc)
        self.assertIn('follow-ups 28 alone', doc)

    def test_every_line_of_follow_ups_31_wraps_at_120_columns(self):
        lines = (HERE / 'test_ids_unit_followups31.py').read_text(encoding='utf-8').splitlines()
        self.assertEqual([], [index + 1 for index, line in enumerate(lines) if len(line) > COLUMNS])

    def test_the_real_tests_still_have_one_reader(self):
        here = (HERE / 'test_ids_unit_followups31.py').read_text(encoding='utf-8')
        self.assertFalse(followups13.reads_si_factor_source(here))
        self.assertEqual(['test_ids_unit_followups13.py'], followups13.si_factor_source_readers(HERE))

    def test_the_ids_section_of_the_ifc_notes_names_the_new_checks(self):
        text = (REPO / 'docs' / 'ifc.md').read_text(encoding='utf-8')
        section = ' '.join(text[text.index('## IDS checks'):text.index('## IFC import to BIM-IR')].split())
        for words in ('P10-164', "a set or list element `'NAME',` is not a key line",
                      'a key after an unterminated string is not counted', 'the code tree of test_ids.py is pinned',
                      'tests/ifc/test_ids_unit_followups31.py'):
            with self.subTest(words=words):
                self.assertIn(words, section)


if __name__ == '__main__':
    unittest.main()
