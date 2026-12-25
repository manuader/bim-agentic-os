"""IDS unit follow-ups 32 (P10-165), on stand-ins.

The follow-ups 31 check that tokens are read up to the first tokenize error runs on every Python: on 3.11, whose
tokenize reads on past an unterminated string, it asserts that read-on result instead of skipping. The follow-ups 31
shape drops only empty lists and missing (None) fields, so Constant(value=None) prints as Constant(). The pinned
TEST_IDS_DIGEST is checked against test_ids.py as committed in 84eb0f76 whenever git and that commit are at hand (a
shallow CI checkout has not got it, and the check skips, saying so). A prefixed (`r'NAME':`) or triple-quoted key is
not counted by the follow-ups 27 key_lines reader (planted), and its docstring gives its rules as a short list."""
import ast
import hashlib
import inspect
import shutil
import subprocess
import unittest

import test_ids_partof as partof
import test_ids_unit_followups4 as followups4
import test_ids_unit_followups13 as followups13
import test_ids_unit_followups17 as followups17
import test_ids_unit_followups27 as followups27
import test_ids_unit_followups31 as followups31

HERE = followups17.HERE
REPO = followups17.REPO
COLUMNS = 120
NAME = followups27.NEVER_READS
# The commit whose test_ids.py TEST_IDS_DIGEST was taken from (P10-163).
ORIGIN = '84eb0f76'
# Keys written with a string prefix or in triple quotes: key_lines counts none of them.
NOT_COUNTED = {
    'raw_prefix': f"    r'{NAME}': 1,",
    'upper_raw_prefix': f"    R'{NAME}': 1,",
    'bytes_prefix': f"    b'{NAME}': 1,",
    'unicode_prefix': f"    u'{NAME}': 1,",
    'f_string': f"    f'{NAME}': 1,",
    'raw_double_quoted': f'    r"{NAME}": 1,',
    'triple_single_quoted': f"    '''{NAME}''': 1,",
    'triple_double_quoted': f'    """{NAME}""": 1,',
}
# key_lines' docstring: the most rules, and the most lines one rule may take.
MOST_RULES = 8
MOST_LINES_A_RULE = 3


class LikeAnEmptyList:
    """A field value that is no list though it compares equal to an empty one."""

    def __eq__(self, other):
        return other == []

    __hash__ = object.__hash__

    def __repr__(self):
        return 'LikeAnEmptyList()'


def origin_source():
    """test_ids.py as committed in ORIGIN, or None with the reason it cannot be read here."""
    if shutil.which('git') is None:
        return None, 'git is not installed'
    found = subprocess.run(['git', '-C', str(REPO), 'cat-file', '-e', f'{ORIGIN}^{{commit}}'],
                           capture_output=True, check=False)
    if found.returncode != 0:
        return None, f'commit {ORIGIN} is not in this clone (a shallow checkout)'
    shown = subprocess.run(['git', '-C', str(REPO), 'show', f'{ORIGIN}:tests/ifc/test_ids.py'],
                           capture_output=True, check=True)
    return shown.stdout.decode('utf-8'), None


def rules(doc):
    """The rules of a docstring written as a list: each item starts with '- ' and goes on over indented lines."""
    items = []
    for line in doc.splitlines():
        if line.startswith('- '):
            items.append([line])
        elif items and line.startswith('  ') and line.strip():
            items[-1].append(line)
    return items


class StandIns(followups4.TemperatureStandIns, partof.Reporting):
    """The rules of P10-165: they need no IfcOpenShell nor numpy, so they run everywhere; a failure is also a CI
    annotation."""

    def test_the_tokenize_stop_check_runs_on_every_python(self):
        check = followups31.StandIns.test_tokens_are_read_up_to_the_first_error
        self.assertFalse(getattr(check, '__unittest_skip__', False))
        source = inspect.getsource(check)
        self.assertIn('TOKENIZE_RAISES', source)
        self.assertIn('READ_ON', source)
        # On 3.11 the key after the unterminated string (line 2) is read on and counted.
        self.assertEqual([2], followups31.READ_ON['key_after_an_unterminated_string'])
        self.assertEqual([1], followups31.READ_ON['key_before_an_unterminated_string'])

    def test_the_shape_drops_only_empty_lists_and_none(self):
        self.assertEqual('Constant(value=LikeAnEmptyList())', followups31.shape(ast.Constant(value=LikeAnEmptyList())))
        self.assertEqual('Constant()', followups31.shape(ast.parse('None', mode='eval').body))
        self.assertEqual('Tuple(ctx=Load())', followups31.shape(ast.parse('()', mode='eval').body))
        self.assertIn('isinstance(value, list) and not value', inspect.getsource(followups31.shape))

    def test_the_shape_docstring_names_how_none_prints(self):
        doc = ' '.join(inspect.getdoc(followups31.shape).split())
        self.assertIn('Constant(value=None) prints as Constant()', doc)
        self.assertIn('only empty lists', doc)

    def test_the_pinned_digest_is_that_of_test_ids_at_its_origin(self):
        source, reason = origin_source()
        if source is None:
            self.skipTest(f'TEST_IDS_DIGEST origin not checked: {reason}')
        got = hashlib.sha256(followups31.shape(ast.parse(source)).encode('utf-8')).hexdigest()
        self.assertEqual(followups31.TEST_IDS_DIGEST, got)

    def test_prefixed_and_triple_quoted_keys_are_not_counted(self):
        for name, line in NOT_COUNTED.items():
            with self.subTest(case=name):
                self.assertEqual([], followups27.key_lines('\n'.join(['FOLLOWED = {', line, '}']), NAME))
        # The same dict with a plain key is counted, so only the prefix or the triple quotes keep it out.
        self.assertEqual([1], followups27.key_lines('\n'.join(['FOLLOWED = {', f"    '{NAME}': 1,", '}']), NAME))

    def test_the_key_lines_docstring_is_a_short_list_of_rules(self):
        doc = inspect.getdoc(followups27.key_lines)
        items = rules(doc)
        self.assertTrue(4 <= len(items) <= MOST_RULES, items)
        for item in items:
            with self.subTest(rule=item[0]):
                self.assertLessEqual(len(item), MOST_LINES_A_RULE)
        flat = ' '.join(doc.split())
        for words in ('P10-165', "prefixed (`r'NAME':`)", 'triple-quoted', 'is not counted',
                      '3.11 reads on and counts it'):
            with self.subTest(words=words):
                self.assertIn(words, flat)

    def test_every_line_of_follow_ups_32_wraps_at_120_columns(self):
        lines = (HERE / 'test_ids_unit_followups32.py').read_text(encoding='utf-8').splitlines()
        self.assertEqual([], [index + 1 for index, line in enumerate(lines) if len(line) > COLUMNS])

    def test_the_real_tests_still_have_one_reader(self):
        here = (HERE / 'test_ids_unit_followups32.py').read_text(encoding='utf-8')
        self.assertFalse(followups13.reads_si_factor_source(here))
        self.assertEqual(['test_ids_unit_followups13.py'], followups13.si_factor_source_readers(HERE))

    def test_the_ids_section_of_the_ifc_notes_names_the_new_checks(self):
        text = (REPO / 'docs' / 'ifc.md').read_text(encoding='utf-8')
        section = ' '.join(text[text.index('## IDS checks'):text.index('## IFC import to BIM-IR')].split())
        for words in ('P10-165', 'on Python 3.11 the tokenize-stop check asserts the read-on result',
                      'Constant(value=None) prints as Constant()',
                      'checked against test_ids.py as committed in 84eb0f76',
                      "a prefixed (`r'NAME':`) or triple-quoted key is not counted",
                      'tests/ifc/test_ids_unit_followups32.py'):
            with self.subTest(words=words):
                self.assertIn(words, section)


if __name__ == '__main__':
    unittest.main()
