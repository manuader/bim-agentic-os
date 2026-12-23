"""IDS unit follow-ups 17 (P10-150), on stand-ins.

The follow-ups 13 guard follows chained aliases (f = ids._si_factor; g = f; a getsource of g reads that function's source) and
keeps an alias that is bound again only inside a branch (if False: f = ids._offset_words), a loop, a try, a match case, a conditional
expression or the right side of `and`/`or`: such a binding may not run, so the alias is still taken as one. docs/ifc.md gives the
exact-path times as measured on CI: about 0.5 to 0.7 s for a half-to-even tie at 3,000,000 digits, up to about 1.5 s on the macOS
arm64 job (1.45 s at most so far, run 51321207824). The follow-ups 16 fuzz reads the P10-148 _plain_number and _leading_digits
from tests/ifc/ids_check_p10_148_excerpt.txt, lines 840 to 887 of runtimes/ifc/ids_check.py at commit c3b0c0a, copied byte for
byte, instead of a hand copy."""
import hashlib
import inspect
import pathlib
import subprocess
import tempfile
import unittest

import test_ids_partof as partof
import test_ids_unit_followups4 as followups4
import test_ids_unit_followups13 as followups13
import test_ids_unit_followups16 as followups16

HERE = pathlib.Path(__file__).resolve().parent
REPO = HERE.parent.parent
GET = 'inspect.' + 'getsource'
SI = 'self.ids._si_factor'
OTHER = 'self.ids._offset_words'
EXCERPT = HERE / 'ids_check_p10_148_excerpt.txt'
EXCERPT_COMMIT = 'c3b0c0a'
EXCERPT_LINES = (840, 887)
EXCERPT_SHA256 = '547f3067c81d6f1028e48745f7ec85131d620f0cccd0a8f5574272068f1e8bb2'


def body(*lines):
    return 'def test(self):\n' + ''.join(f'    {line}\n' for line in lines)


# Each planted text and whether the guard must take it as reading the source of _si_factor.
CHAINED = {
    'chained': (body(f'f = {SI}', 'g = f', f'source = {GET}(g)'), True),
    'chained_twice': (body(f'f = {SI}', 'g = f', 'h = g', f'{GET}(h)'), True),
    'chained_attribute': (body(f'f = {SI}', 'self.g = f', f'{GET}(self.g)'), True),
    'chained_from_attribute': (body(f'self.f = {SI}', 'g = self.f', f'{GET}(g)'), True),
    'chained_walrus': (body(f'f = {SI}', 'x = (g := f)', f'{GET}(g)'), True),
    'chained_import': ('from ids_check import _si_factor as s\nf = s\nsource = ' + GET + '(f)\n', True),
    'chained_then_rebound': (body(f'f = {SI}', 'g = f', f'g = {OTHER}', f'{GET}(g)'), False),
    'chained_after_rebound': (body(f'f = {SI}', f'f = {OTHER}', 'g = f', f'{GET}(g)'), False),
    'chained_other': (body(f'f = {OTHER}', 'g = f', f'{GET}(g)'), False),
}
BRANCH_ONLY = {
    'if_false': (body(f'f = {SI}', 'if False:', f'    f = {OTHER}', f'source = {GET}(f)'), True),
    'else': (body(f'f = {SI}', 'if self:', '    pass', 'else:', f'    f = {OTHER}', f'{GET}(f)'), True),
    'elif': (body(f'f = {SI}', 'if self:', '    pass', 'elif self.x:', f'    f = {OTHER}', f'{GET}(f)'), True),
    'for': (body(f'f = {SI}', 'for _ in ():', f'    f = {OTHER}', f'{GET}(f)'), True),
    'while': (body(f'f = {SI}', 'while False:', f'    f = {OTHER}', f'{GET}(f)'), True),
    'try': (body(f'f = {SI}', 'try:', '    raise ValueError', f'    f = {OTHER}', 'except ValueError:', '    pass',
                 f'{GET}(f)'), True),
    'except': (body(f'f = {SI}', 'try:', '    pass', 'except ValueError:', f'    f = {OTHER}', f'{GET}(f)'), True),
    'match': (body(f'f = {SI}', 'match self:', '    case None:', f'        f = {OTHER}', f'{GET}(f)'), True),
    'if_expression': (body(f'f = {SI}', f'x = (f := {OTHER}) if False else None', f'{GET}(f)'), True),
    'and': (body(f'f = {SI}', f'x = False and (f := {OTHER})', f'{GET}(f)'), True),
    'comprehension': (body(f'f = {SI}', f'x = [f := {OTHER} for _ in ()]', f'{GET}(f)'), True),
    'chained_in_branch': (body(f'f = {SI}', 'if self:', '    g = f', f'{GET}(g)'), True),
    # After the branch, a binding that always runs still ends the alias, and a branch that binds _si_factor still makes one.
    'if_then_rebound': (body(f'f = {SI}', 'if False:', f'    f = {OTHER}', f'f = {OTHER}', f'{GET}(f)'), False),
    'try_finally': (body(f'f = {SI}', 'try:', '    pass', 'finally:', f'    f = {OTHER}', f'{GET}(f)'), False),
    # A with body may stop before its binding (contextlib.suppress), so since P10-151 it keeps the alias (follow-ups 18).
    'with': (body(f'f = {SI}', 'with self:', f'    f = {OTHER}', f'{GET}(f)'), True),
    'bound_in_branch': (body(f'f = {OTHER}', 'if self:', f'    f = {SI}', f'{GET}(f)'), True),
    'never_bound': (body(f'f = {OTHER}', 'if self:', f'    f = {OTHER}', f'{GET}(f)'), False),
}


class StandIns(followups4.TemperatureStandIns, partof.Reporting):
    """The rules of P10-150: they need no IfcOpenShell nor numpy, so they run everywhere; a failure is also a CI annotation."""

    def planted(self, cases):
        """The guard on each planted text alone and on a directory of them, as the follow-ups 13 test reads the real ones."""
        for name, (text, reads) in cases.items():
            with self.subTest(case=name):
                self.assertEqual(reads, followups13.reads_si_factor_source(text), text)
        with tempfile.TemporaryDirectory() as directory:
            for name, (text, _) in cases.items():
                (pathlib.Path(directory) / f'test_ids_planted_{name}.py').write_text(text, encoding='utf-8')
            self.assertEqual(sorted(f'test_ids_planted_{name}.py' for name, (_, reads) in cases.items() if reads),
                             followups13.si_factor_source_readers(directory))

    def test_the_guard_follows_chained_aliases(self):
        """g = f, with f an alias of _si_factor, makes g one too, by name or attribute, until g or f is bound again first."""
        self.planted(CHAINED)

    def test_a_rebinding_only_in_a_branch_keeps_the_alias(self):
        """if False: f = ids._offset_words may not run, so a getsource of f still reads _si_factor; one that always runs ends it."""
        self.planted(BRANCH_ONLY)

    def test_the_real_tests_still_have_one_reader(self):
        self.assertFalse(followups13.reads_si_factor_source(pathlib.Path(__file__).read_text(encoding='utf-8')))
        self.assertEqual(['test_ids_unit_followups13.py'], followups13.si_factor_source_readers(HERE))

    def test_the_out_of_scope_comment_names_what_is_still_not_followed(self):
        """The comment over the reader names what it does not follow, now that chains and branches are followed."""
        reader = followups13.reads_si_factor_source
        lines = inspect.getsource(reader).splitlines()
        comment = ' '.join(line.strip()[2:] for line in lines if line.strip().startswith('# '))
        for words in ('a nested function', 'a container'):  # getattr and tuples are followed since P10-151 (follow-ups 18)
            with self.subTest(words=words):
                self.assertIn(words, comment)
        self.assertIn('branch', comment)
        self.assertNotIn('every branch as taken', comment)

    def test_the_fuzz_reads_the_p10_148_code_from_the_pinned_excerpt(self):
        """The reference functions of follow-ups 16 are compiled from the excerpt, not written in the test module."""
        for function in (followups16.p10_148_leading_digits, followups16.p10_148_plain_number):
            with self.subTest(function=function.__name__):
                self.assertEqual(EXCERPT, pathlib.Path(function.__code__.co_filename).resolve())
        source = pathlib.Path(followups16.__file__).read_text(encoding='utf-8')
        self.assertNotIn('def p10_148_leading_digits', source)
        self.assertNotIn('divmod(magnitude, 10 ** shift)', source)
        self.assertIn(EXCERPT.name, followups16.__doc__)

    def test_the_excerpt_is_the_p10_148_code_byte_for_byte(self):
        """Its hash, of the text with LF line ends, is pinned here; where the repository history holds c3b0c0a (not in the shallow CI checkout), the excerpt is
        also compared with those lines of ids_check.py at that commit."""
        data = EXCERPT.read_bytes().replace(b'\r\n', b'\n')  # a Windows checkout may end its lines with CRLF
        self.assertEqual(EXCERPT_SHA256, hashlib.sha256(data).hexdigest())
        text = data.decode('utf-8')
        self.assertTrue(text.startswith('def _plain_number(number):\n'))
        self.assertIn('    head, rest = divmod(magnitude, 10 ** shift)\n', text)
        try:
            shown = subprocess.run(['git', 'show', f'{EXCERPT_COMMIT}:runtimes/ifc/ids_check.py'], cwd=REPO, capture_output=True,
                                   timeout=60)
        except (OSError, subprocess.SubprocessError):
            shown = None
        if shown is None or shown.returncode != 0:
            self.skipTest(f'{EXCERPT_COMMIT} is not in this checkout: only the pinned hash is checked')
        first, last = EXCERPT_LINES
        lines = shown.stdout.replace(b'\r\n', b'\n').decode('utf-8').splitlines(keepends=True)
        self.assertEqual(''.join(lines[first - 1:last]), text)

    def test_the_ids_section_of_the_ifc_notes_gives_the_measured_times(self):
        text = (REPO / 'docs' / 'ifc.md').read_text(encoding='utf-8')
        section = ' '.join(text[text.index('## IDS checks'):text.index('## IFC import to BIM-IR')].split())
        for words in ('P10-150', 'about 0.5 to 0.7 s', 'half-to-even tie', 'up to about 1.5 s as measured on the macOS arm64 CI job',
                      'tests/ifc/test_ids_unit_followups17.py'):
            with self.subTest(words=words):
                self.assertIn(words, section)
        self.assertNotIn('1.1 to 1.2 s on the macOS arm64 job', section)


if __name__ == '__main__':
    unittest.main()
