"""IDS unit follow-ups 33 (P10-166), on stand-ins.

The follow-ups 32 guard that the follow-ups 31 tokenize-stop check is not skipped loads that module as Python 3.11,
3.12 and 3.13 would (sys.version_info stood in) and runs the check on each, so a skip written for one version only, as
a planted skipUnless, fails the guard on every Python, 3.12 and later included. The follow-ups 32 checks on shape() and
READ_ON read no source text: they run the code (no getsource call is given shape() or that check, written out
exactly; P10-167). The 3.11 read-on branch against a real 3.11 tokenize and the digest-origin test run only locally
(CI runs Python 3.12 on a shallow checkout). The comment_block docstring points at key_lines' rules instead of
repeating them, and the follow-ups 31 docstring says the 3.11 result is pinned."""
import ast
import inspect
import pathlib
import sys
import tempfile
import unittest

import test_ids_partof as partof
import test_ids_unit_followups4 as followups4
import test_ids_unit_followups13 as followups13
import test_ids_unit_followups17 as followups17
import test_ids_unit_followups27 as followups27
import test_ids_unit_followups31 as followups31
import test_ids_unit_followups32 as followups32
from test_ids_unit_followups32 import CHECK, FOLLOWED

HERE = followups17.HERE
REPO = followups17.REPO
COLUMNS = 120
# The versions the guard loads a test as; those of them from 3.12 on.
VERSIONS = [(3, 11), (3, 12), (3, 13)]
LATER = [(3, 12), (3, 13)]
# Skips written into a stand-in test, and the versions each one skips on.
SKIPS = {
    'no_skip': ([], []),
    'skip_unless_3_11': (["    @unittest.skipUnless(sys.version_info < (3, 12), 'reads on')"], LATER),
    'skip_if_3_11': (["    @unittest.skipIf(sys.version_info < (3, 12), 'reads on')"], [(3, 11)]),
    'skip_in_the_body': ([], LATER),
}
# What a getsource call reading shape() or the tokenize-stop check is given, written out exactly (P10-167).
TARGETS = {'shape', 'followups31.shape', CHECK, f'StandIns.{CHECK}', f'followups31.StandIns.{CHECK}',
           'getattr(followups31.StandIns, CHECK)', f"getattr(followups31.StandIns, '{CHECK}')"}
# The words of key_lines' rules that comment_block's docstring no longer repeats.
RULE_WORDS = ('a string token of code starting its line', "followed by ':'")


def stand_in(directory, name, decorators, body='pass'):
    """A test module in `directory` whose one test carries `decorators` and runs `body`."""
    path = pathlib.Path(directory) / f'{name}.py'
    path.write_text('\n'.join(['import sys', 'import unittest', '', '', 'class StandIns(unittest.TestCase):', '',
                               *decorators, '    def test_it(self):', f'        {body}', '']), encoding='utf-8')
    return path


def source_reads(tree):
    """The getsource calls of `tree` that read shape() or the tokenize-stop check: those given exactly one of TARGETS,
    not any call whose text holds 'check' (P10-167). The target may be given as `object=` or through a name bound to a
    target (`f = followups31.shape`, chains included), and getsource may be reached through `import inspect as i` or
    `from inspect import getsource as gs` (P10-168)."""
    modules, functions = {'inspect'}, {'getsource'}
    for node in ast.walk(tree):
        if isinstance(node, ast.Import):
            modules.update(alias.asname for alias in node.names if alias.name == 'inspect' and alias.asname)
        elif isinstance(node, ast.ImportFrom) and node.module == 'inspect':
            functions.update(alias.asname or alias.name for alias in node.names if alias.name == 'getsource')
    readers = functions | {f'{module}.getsource' for module in modules}
    bindings = [(node.targets if isinstance(node, ast.Assign) else [node.target], node.value)
                for node in ast.walk(tree) if isinstance(node, (ast.Assign, ast.AnnAssign)) and node.value is not None]
    targets, more = set(TARGETS), True
    while more:
        more = {name.id for names, value in bindings if ast.unparse(value) in targets
                for name in names if isinstance(name, ast.Name)} - targets
        targets |= more
    return [ast.unparse(node) for node in ast.walk(tree) if isinstance(node, ast.Call)
            and ast.unparse(node.func) in readers
            and any(ast.unparse(value) in targets
                    for value in [*node.args, *(word.value for word in node.keywords if word.arg == 'object')])]


def planted_followed(directory, decorator):
    """Follow-ups 31 with `decorator` written over its tokenize-stop check."""
    lines = FOLLOWED.read_text(encoding='utf-8').splitlines()
    index = lines.index(f'    def {CHECK}(self):')
    path = pathlib.Path(directory) / 'planted_followups31.py'
    path.write_text('\n'.join(lines[:index] + [decorator] + lines[index:]) + '\n', encoding='utf-8')
    return path


class StandIns(followups4.TemperatureStandIns, partof.Reporting):
    """The rules of P10-166: they need no IfcOpenShell nor numpy, so they run everywhere; a failure is also a CI
    annotation."""

    def test_a_skip_on_any_python_is_seen_on_every_python(self):
        self.assertEqual(VERSIONS, [version for version in followups32.VERSIONS if version <= (3, 13)])
        with tempfile.TemporaryDirectory() as directory:
            for name, (decorators, versions) in SKIPS.items():
                body = "self.skipTest('3.12') if sys.version_info >= (3, 12) else None" \
                    if name == 'skip_in_the_body' else 'pass'
                with self.subTest(case=name):
                    path = stand_in(directory, name, decorators, body)
                    self.assertEqual(versions, followups32.skipped_on(path, 'StandIns', 'test_it'))

    def test_a_planted_skip_unless_fails_the_guard_on_3_12_and_later(self):
        self.assertEqual([], followups32.skipped_on(FOLLOWED, 'StandIns', CHECK))
        with tempfile.TemporaryDirectory() as directory:
            for decorator, versions in (("    @unittest.skipUnless(sys.version_info < (3, 12), '3.11')", LATER),
                                        ("    @unittest.skipUnless(sys.version_info >= (3, 12), '3.12')", [(3, 11)])):
                with self.subTest(decorator=decorator.strip()):
                    path = planted_followed(directory, decorator)
                    self.assertEqual(versions, followups32.skipped_on(path, 'StandIns', CHECK))

    def test_the_guard_uses_the_every_python_reader(self):
        guard = followups32.StandIns.test_the_tokenize_stop_check_runs_on_every_python
        names = {node.attr if isinstance(node, ast.Attribute) else node.id
                 for node in ast.walk(ast.parse(inspect.getsource(guard).strip()))
                 if isinstance(node, (ast.Name, ast.Attribute))}
        self.assertIn('skipped_on', names)

    def test_the_read_on_branch_runs_on_a_stand_in_3_11(self):
        keys = {name: keys for name, (_, keys) in followups31.KEYS.items()}
        self.assertEqual([], followups32.read_on_failures((3, 11), followups31.READ_ON))
        self.assertEqual([], followups32.read_on_failures((3, 12), keys))
        self.assertNotEqual([], followups32.read_on_failures((3, 11), keys))
        self.assertNotEqual([], followups32.read_on_failures((3, 12), followups31.READ_ON))

    def test_follow_ups_32_reads_no_source_of_shape_or_the_tokenize_stop_check(self):
        tree = ast.parse((HERE / 'test_ids_unit_followups32.py').read_text(encoding='utf-8'))
        self.assertEqual([], source_reads(tree))

    def test_the_local_only_checks_are_named(self):
        doc = ' '.join(inspect.getdoc(followups32).split())
        text = (REPO / 'docs' / 'ifc.md').read_text(encoding='utf-8')
        section = ' '.join(text[text.index('## IDS checks'):text.index('## IFC import to BIM-IR')].split())
        for where, words in (('followups32', doc), ('docs/ifc.md', section)):
            for phrase in ('the 3.11 read-on branch against a real 3.11 tokenize and the digest-origin test run only '
                           'locally', 'CI runs Python 3.12 on a shallow checkout'):
                with self.subTest(where=where, phrase=phrase):
                    self.assertIn(phrase, words)

    def test_the_comment_block_docstring_points_at_key_lines(self):
        doc = ' '.join(inspect.getdoc(followups27.comment_block).split())
        self.assertIn("key_lines' rules", doc)
        for words in RULE_WORDS:
            with self.subTest(words=words):
                self.assertNotIn(words, doc)

    def test_the_follow_ups_31_docstring_says_the_3_11_result_is_pinned(self):
        doc = ' '.join(inspect.getdoc(followups31).split())
        self.assertIn('the 3.11 result is pinned', doc)
        self.assertNotIn('3.11 read on)', doc)

    def test_every_line_of_follow_ups_33_wraps_at_120_columns(self):
        for name in ('test_ids_unit_followups33.py', 'test_ids_unit_followups32.py'):
            lines = (HERE / name).read_text(encoding='utf-8').splitlines()
            with self.subTest(file=name):
                self.assertEqual([], [index + 1 for index, line in enumerate(lines) if len(line) > COLUMNS])

    def test_the_real_tests_still_have_one_reader(self):
        here = (HERE / 'test_ids_unit_followups33.py').read_text(encoding='utf-8')
        self.assertFalse(followups13.reads_si_factor_source(here))
        self.assertEqual(['test_ids_unit_followups13.py'], followups13.si_factor_source_readers(HERE))

    def test_the_ids_section_of_the_ifc_notes_names_the_new_checks(self):
        text = (REPO / 'docs' / 'ifc.md').read_text(encoding='utf-8')
        section = ' '.join(text[text.index('## IDS checks'):text.index('## IFC import to BIM-IR')].split())
        for words in ('P10-166', 'loaded as Python 3.11, 3.12 and 3.13 would',
                      'a skip written for one version only fails the guard on every Python',
                      "the comment_block docstring points at key_lines' rules",
                      'tests/ifc/test_ids_unit_followups33.py'):
            with self.subTest(words=words):
                self.assertIn(words, section)


if __name__ == '__main__':
    unittest.main()
