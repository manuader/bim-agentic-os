"""IDS unit follow-ups 32 (P10-165), on stand-ins.

The follow-ups 31 check that tokens are read up to the first tokenize error runs on every Python: on 3.11, whose
tokenize reads on past an unterminated string, it asserts that read-on result instead of skipping. The follow-ups 31
shape drops only empty lists and missing (None) fields, so Constant(value=None) prints as Constant(). The pinned
TEST_IDS_DIGEST is checked against test_ids.py as committed in 84eb0f76 whenever git and that commit are at hand (a
shallow CI checkout has not got it, and the check skips, saying so). A prefixed (`r'NAME':`) or triple-quoted key is
not counted by the follow-ups 27 key_lines reader (planted), and its docstring gives its rules as a short list.

The no-skip guard loads follow-ups 31 as Python 3.11, 3.12 and 3.13 would and runs the check on each (P10-166), so it
fails on every Python; the 3.11 read-on branch against a real 3.11 tokenize and the digest-origin test run only locally:
CI runs Python 3.12 on a shallow checkout. On CI the read-on branch runs on a stand-in 3.11 alone."""
import ast
import collections
import contextlib
import hashlib
import importlib.util
import inspect
import io
import platform
import shutil
import subprocess
import sys
import unittest
from unittest import mock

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
# The Python versions the no-skip guard loads a test as (P10-166), the running one included.
VERSIONS = sorted({(3, 11), (3, 12), (3, 13), tuple(sys.version_info[:2])})
# The follow-ups 31 tokenize-stop check, guarded against a skip.
FOLLOWED = HERE / 'test_ids_unit_followups31.py'
CHECK = 'test_tokens_are_read_up_to_the_first_error'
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


# A stand-in for sys.version_info: items and fields alike (P10-167), compared with tuples as the real one is.
VersionInfo = collections.namedtuple('VersionInfo', 'major minor micro releaselevel serial')
# The micros skipped_on loads each version at: the first and a late one (P10-168).
MICROS = (0, 99)
# The releaselevel each micro is loaded with (P10-169): a final release, then a release candidate.
LEVELS = ('final', 'candidate')
# What skipped_on loads each version as: a first final release and a late release candidate.
LOADS = tuple(zip(MICROS, LEVELS))
# How a releaselevel is written in sys.version and in sys.hexversion.
SUFFIXES = {'alpha': ('a', 0xA), 'beta': ('b', 0xB), 'candidate': ('rc', 0xC), 'final': ('', 0xF)}


@contextlib.contextmanager
def as_python(version):
    """sys.version_info and sys.hexversion stood in for `version`, a (major, minor) pair, a (major, minor, micro)
    triple or a (major, minor, micro, releaselevel) quadruple whose micro is 0 and releaselevel 'final' when left out
    (P10-167): a version check through items, fields (`sys.version_info.minor`) or sys.hexversion sees that version.
    sys.version, platform.python_version() and python_version_tuple() and sys.implementation.version are stood in
    beside them (P10-168). A releaselevel other than 'final', such as 'candidate', comes with serial 1 and is written
    as CPython writes it (3.12.99rc1, hexversion 0x030C63C1; P10-169). skipped_on loads each version as every pair of
    LOADS, so a skip keyed on a micro, such as `sys.version_info >= (3, 12, 1)`, or on the releaselevel, such as
    `sys.version_info.releaselevel != 'final'`, is seen too."""
    major, minor, micro, level = (*version, *(0, 'final')[len(version) - 2:])
    serial = 0 if level == 'final' else 1
    suffix, nibble = SUFFIXES[level]
    info = VersionInfo(major, minor, micro, level, serial)
    text = f"{major}.{minor}.{micro}{suffix}{serial if serial else ''}"
    with mock.patch.object(sys, 'version_info', info), \
            mock.patch.object(sys, 'hexversion', major << 24 | minor << 16 | micro << 8 | nibble << 4 | serial), \
            mock.patch.object(sys, 'version', f'{text} (stand-in)'), \
            mock.patch.object(sys.implementation, 'version', info), \
            mock.patch.object(platform, 'python_version', lambda: text), \
            mock.patch.object(platform, 'python_version_tuple', lambda: tuple(text.split('.'))):
        yield


def run_as(path, case, test, version):
    """The result of `test` of the TestCase `case` in the module at `path`, loaded and run as Python `version` would:
    a skip decorator and a version check in the body both see that version. What the test prints is dropped."""
    spec = importlib.util.spec_from_file_location(f"_{path.stem}_as_{'_'.join(map(str, version))}", path)
    module = importlib.util.module_from_spec(spec)
    result = unittest.TestResult()
    with as_python(version), contextlib.redirect_stdout(io.StringIO()):
        spec.loader.exec_module(module)
        getattr(module, case)(test).run(result)
    return result


def skipped_on(path, case, test, versions=VERSIONS):
    """The versions of `versions` on which `test` is skipped (P10-166): a skip for one version only is seen on any. A
    version counts as skipped when the test is skipped as any pair of LOADS (P10-168, P10-169): a first final release
    and a late release candidate. That is two loads a version, twice the cost of one: the follow-ups 31 guard over
    3.11, 3.12 and 3.13 takes about 2 ms against 1 ms with one load (a mean of 50 runs on Python 3.11 to 3.13,
    P10-169), small beside the IDS unit tests, so both loads are always made rather than the second only when needed.
    Known limit: a skip keyed on a late micro and a final release together is not seen, nor one keyed on micro 0 with
    a release candidate (both planted as known misses, P10-170)."""
    return [version for version in versions
            if any(run_as(path, case, test, (*version, micro, level)).skipped for micro, level in LOADS)]


def read_on_failures(version, answers):
    """The failures of the follow-ups 31 tokenize-stop check loaded as Python `version`, with key_lines answering
    `answers` (plant name to key lines) as that version's tokenize would (P10-166): a behavioural check that 3.11 reads
    READ_ON and later versions the plants' own keys. A skip counts as a failure."""
    sources = {'\n'.join(lines): answers[name] for name, (lines, _) in followups31.KEYS.items() if name in answers}
    real = followups27.key_lines

    def key_lines(source, name):
        return list(sources[source]) if source in sources else real(source, name)

    with mock.patch.object(followups27, 'key_lines', key_lines):
        result = run_as(FOLLOWED, 'StandIns', CHECK, version)
    return [str(test) for test, _ in result.failures + result.errors + [(test, '') for test, _ in result.skipped]]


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
        # Loaded as each version would, so a skip meant for 3.11 alone also fails here on 3.12 and later (P10-166).
        self.assertEqual([], skipped_on(FOLLOWED, 'StandIns', CHECK))
        # On 3.11 the key after the unterminated string (line 2) is read on and counted: run on a stand-in 3.11.
        self.assertEqual([2], followups31.READ_ON['key_after_an_unterminated_string'])
        self.assertEqual([1], followups31.READ_ON['key_before_an_unterminated_string'])
        self.assertEqual([], read_on_failures((3, 11), followups31.READ_ON))

    def test_the_shape_drops_only_empty_lists_and_none(self):
        self.assertEqual('Constant(value=LikeAnEmptyList())', followups31.shape(ast.Constant(value=LikeAnEmptyList())))
        self.assertEqual('Constant()', followups31.shape(ast.parse('None', mode='eval').body))
        self.assertEqual('Tuple(ctx=Load())', followups31.shape(ast.parse('()', mode='eval').body))
        # Falsy values that are no list nor None are kept: a plain `not value` would drop them.
        for value in (0, 0.0, '', False, b'', ()):
            with self.subTest(value=value):
                self.assertEqual(f'Constant(value={value!r})', followups31.shape(ast.Constant(value=value)))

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
