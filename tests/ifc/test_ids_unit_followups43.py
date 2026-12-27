"""IDS unit follow-ups 43 (P10-176), on stand-ins.

The follow-ups 42 drift test finds the Lambda guard of unevaluated_walruses by ast, not by its text, so a guard written
another way still passes (planted); real() strips only the docstring, so a second bare string is kept (planted);
Guarded puts ast.Lambda back only inside the guard's isinstance call. holds() matches key phrases at word boundaries
and never right after a negation, so NAMED no longer passes on 'not at module level'. The follow-ups 39 and 40 prose
checks are key phrases that occur once in their text."""
import ast
import unittest

import test_ids_partof as partof
import test_ids_unit_followups4 as followups4
import test_ids_unit_followups13 as followups13
import test_ids_unit_followups17 as followups17
import test_ids_unit_followups33 as followups33
import test_ids_unit_followups39 as followups39
import test_ids_unit_followups40 as followups40
import test_ids_unit_followups41 as followups41
import test_ids_unit_followups42 as followups42

HERE = followups17.HERE
COLUMNS = 120
# The guard as follow-ups 33 writes it, and the text follow-ups 42 used to pin before P10-176.
GUARD = 'isinstance(node, ast.Lambda)'
PIN = 'node, ast.Lambda)'
# The same guard written other ways: the same ast, none holding the old text pin.
REFORMATTED = (
    'isinstance(node,ast.Lambda)',
    'isinstance(\n                node, ast.Lambda,\n        )',
    'isinstance( node , ast . Lambda )',
)
# A `kinds` outside the guard's isinstance call stays `kinds`; only the guard's is put back to ast.Lambda.
KINDS = 'def u(node):\n    seen = kinds\n    if not isinstance(node, kinds):\n        return isinstance(kinds, tuple)'
LAMBDA_KINDS = ('def u(node):\n    seen = kinds\n    if not isinstance(node, ast.Lambda):\n'
                '        return isinstance(kinds, tuple)')
# Phrases found only inside a longer word, so not held.
UNBOUNDED = (('module levels', ('module level',)), ('a subclass shape', ('class shape',)),
             ('the class shapes', ('class shape',)), ('were already reader', ('already read',)))
# Phrases at word boundaries, punctuation and backticks around them included, so held.
BOUNDED = (('defined at module level.', ('at module level',)), ('`class shape: pass`', ('class shape',)),
           ('(already read)', ('already read',)))
NEGATIONS = ('not', 'never')
# A fact of a follow-ups 39 or 40 prose check swapped for a false one in its text: the check must then fail.
SWAPS = (
    ('followups39 source_reads', 'CI runs Python 3.12', 'CI runs Python 3.14'),
    ('followups39 docs/ifc.md', 'and CI runs Python 3.12', 'and CI runs Python 3.10'),
    ('followups39 source_reads', 'never evaluates the annotation of a variable in a function body',
     'never evaluates the annotation of an argument of a function'),
    ('followups39 docs/ifc.md', 'never evaluates the annotation of a variable in a function body',
     'never evaluates the annotation of an argument of a function'),
    ('followups39 source_reads', 'of a function in a class body', 'of a class in a function body'),
    ('followups39 docs/ifc.md', 'of a function in a class body', 'of a class in a function body'),
    ('followups40 ALREADY source_reads', 'were already read in that class body before P10-172',
     'were already read in the function, not in that class body, before P10-172'),
    ('followups40 WALRUS unevaluated_walruses', 'a walrus in the annotation of a variable in a function body',
     'a walrus in the annotation of an argument of a function'),
)


def source():
    """The text of the follow-ups 33 file."""
    return (HERE / 'test_ids_unit_followups33.py').read_text(encoding='utf-8')


def walruses(module):
    """The def unevaluated_walruses of `module`."""
    return followups42.function(module.body, 'unevaluated_walruses')


def prose():
    """Each follow-ups 39 and 40 prose check: where it looks, its key phrases and the text they pin."""
    section, reads = followups39.section(), followups33.source_reads.__doc__
    checks = [(f'followups39 {name}', phrases, getattr(followups33, name).__doc__)
              for name, phrases in followups39.DOCS]
    checks += [('followups39 docs/ifc.md', followups39.NOTES, section),
               ('followups40 ALREADY source_reads', followups40.ALREADY, reads),
               ('followups40 ALREADY docs/ifc.md', followups40.ALREADY, section)]
    checks += [(f'followups40 WALRUS {name}', phrases,
                section if name == 'docs/ifc.md' else getattr(followups33, name).__doc__)
               for name, phrases in followups40.WALRUS]
    return checks


class StandIns(followups4.TemperatureStandIns, partof.Reporting):
    """The rules of P10-176: they need no IfcOpenShell nor numpy, so they run everywhere; a failure is also a CI
    annotation."""

    def test_a_reformatted_guard_is_found_by_ast_and_its_drift_still_seen(self):
        text = source()
        self.assertEqual(1, text.count(GUARD))
        for written in REFORMATTED:
            with self.subTest(written=written):
                reformatted = text.replace(GUARD, written)
                # The old text pin would not find it.
                self.assertEqual(0, reformatted.count(PIN))
                self.assertEqual(followups42.real(ast.parse(reformatted)), followups42.replica())
                self.assertIs(ast.Call, type(followups42.guard(ast.parse(reformatted))))
                self.assertNotEqual(followups42.real(followups42.drifted(reformatted)), followups42.replica())

    def test_the_guard_is_exactly_one(self):
        text = source()
        for planted in (text.replace(GUARD, 'isinstance(node, ast.Starred)'),
                        text.replace('names.append(node.target.id)',
                                     'names.append(node.target.id) if not isinstance(node, ast.Lambda) else 0')):
            with self.subTest(planted=planted):
                with self.assertRaises(ValueError):
                    followups42.guard(ast.parse(planted))

    def test_real_strips_only_the_docstring(self):
        module = ast.parse(source())
        walruses(module).body.insert(1, ast.Expr(ast.Constant('A second bare string.')))
        self.assertNotEqual(followups42.real(module), followups42.replica())
        module = ast.parse(source())
        walruses(module).body[0] = ast.Expr(ast.Constant('Another docstring.'))
        self.assertEqual(followups42.real(module), followups42.replica())
        module = ast.parse(source())
        del walruses(module).body[0]
        self.assertEqual(followups42.real(module), followups42.replica())

    def test_guarded_puts_the_lambda_back_only_inside_the_guard(self):
        self.assertEqual(ast.dump(ast.parse(LAMBDA_KINDS)), ast.dump(followups42.Guarded().visit(ast.parse(KINDS))))

    def test_holds_matches_key_phrases_at_word_boundaries(self):
        for text, phrases in UNBOUNDED:
            with self.subTest(text=text):
                self.assertFalse(followups41.holds(text, phrases))
        for text, phrases in BOUNDED:
            with self.subTest(text=text):
                self.assertTrue(followups41.holds(text, phrases))

    def test_named_no_longer_passes_on_not_at_module_level(self):
        comment = followups42.targets()['NAMED']
        self.assertTrue(followups41.holds(comment, followups41.NAMED))
        self.assertEqual(1, comment.count('at module level'))
        for negation in NEGATIONS:
            negated = comment.replace('at module level', f'{negation} at module level')
            with self.subTest(negation=negation):
                self.assertFalse(followups41.holds(negated, followups41.NAMED))
                # The phrase before it is still held; `module level` is denied too since P10-177 (a negation a few
                # words before it).
                self.assertTrue(followups41.holds(negated, ('class shape',)))
                self.assertFalse(followups41.holds(negated, ('module level',)))

    def test_the_follow_ups_39_and_40_prose_checks_are_key_phrases_that_occur_once(self):
        for where, phrases, text in prose():
            for phrase in phrases:
                with self.subTest(where=where, phrase=phrase):
                    self.assertEqual(1, len(followups39.places(text, phrase)))
                    self.assertTrue(followups41.holds(text, (phrase,)))

    def test_a_false_fact_fails_the_follow_ups_39_and_40_prose_checks(self):
        checks = {}
        for where, phrases, text in prose():
            checks.setdefault(where, []).append((phrases, text))
        for where, old, new in SWAPS:
            for phrases, text in checks[where]:
                with self.subTest(where=where, old=old, new=new):
                    text = followups41.folded(text)
                    self.assertEqual(1, text.count(old))
                    self.assertTrue(followups41.holds(text, phrases))
                    self.assertFalse(followups41.holds(text.replace(old, new), phrases))

    def test_every_line_of_follow_ups_43_wraps_at_120_columns(self):
        for name in ('test_ids_unit_followups43.py', 'test_ids_unit_followups42.py', 'test_ids_unit_followups41.py',
                     'test_ids_unit_followups40.py', 'test_ids_unit_followups39.py'):
            lines = (HERE / name).read_text(encoding='utf-8').splitlines()
            with self.subTest(file=name):
                self.assertEqual([], [index + 1 for index, line in enumerate(lines) if len(line) > COLUMNS])

    def test_the_real_tests_still_have_one_reader(self):
        here = (HERE / 'test_ids_unit_followups43.py').read_text(encoding='utf-8')
        self.assertFalse(followups13.reads_si_factor_source(here))
        self.assertEqual(['test_ids_unit_followups13.py'], followups13.si_factor_source_readers(HERE))

    def test_the_ids_section_of_the_ifc_notes_names_the_new_checks(self):
        text = followups39.section()
        for words in ('P10-176', 'word boundaries', 'tests/ifc/test_ids_unit_followups43.py'):
            with self.subTest(words=words):
                self.assertIn(words, text)


if __name__ == '__main__':
    unittest.main()
