"""IDS unit follow-ups 44 (P10-177), on stand-ins.

holds() refuses a key phrase with a negation among the few words before it (`no longer at module level`, `isn't at
module level`, planted) and a text holding a phrase once denied and once plainly. The follow-ups 40 GONE checks are key
phrases that occur once in the old prose, so a rewording of it still fails. guard() also finds the Lambda guard written
`builtins.isinstance(node, ast.Lambda)` (planted). The follow-ups 39 to 42 module docstrings name their P10-176
changes, and the follow-ups 39 and 40 prose checks fail on an inverted text (planted, like the follow-ups 42 RULES
test)."""
import ast
import unittest

import test_ids_partof as partof
import test_ids_unit_followups4 as followups4
import test_ids_unit_followups13 as followups13
import test_ids_unit_followups17 as followups17
import test_ids_unit_followups39 as followups39
import test_ids_unit_followups40 as followups40
import test_ids_unit_followups41 as followups41
import test_ids_unit_followups42 as followups42
import test_ids_unit_followups43 as followups43

HERE = followups17.HERE
COLUMNS = 120
# A negation a few words before `at module level` in the NAMED comment: each must deny the phrase.
DENIED = ('no longer at module level', "isn't at module level", 'isn’t at module level', 'not quite at module level',
          'never, as here, at module level', "doesn't sit at module level", 'neither at module level')
# Words before the phrase that deny nothing: the phrase is still held.
PLAIN = ('defined at module level', 'only ever at module level', 'once more at module level',
         'It was never moved. Defined, as here, at module level')
# The follow-ups 39 and 40 GONE claims as the follow-ups 33 source_reads docstring said them before P10-173.
OLD = ('Since P10-172 a function in a class body has its defaults and decorators read in that class body, so `class C:'
       ' f = shape; def a(self, g=f): inspect.getsource(g)` is found, while its own body skips the class body (both '
       'planted).',
       'Known limits: the scopes of type parameters (Python 3.12) are not modelled, nor is a walrus in a function-body '
       'annotation, which Python makes a local name of no value.')
# The same claims reworded: a key phrase of each is still there.
REWORDED = ('Since P10-172 a function in a class body gets its defaults and decorators read in that class body.',
            'Each function in a class body has its defaults and decorators read there since P10-172.',
            'Neither the scopes of type parameters nor a walrus in a function-body annotation are modelled.')
# True sentences on the same subjects: a GONE key phrase cut below its claim would flag them.
TRUE = ('A function in a class body reads its defaults and decorators in that class body, as it did before P10-172.',
        'The defaults and decorators read in a class body were read there before P10-172 too.',
        'Since P10-172 Python never evaluates the annotation of a variable in a function body.',
        'A walrus in the annotation of a variable in a function body binds a local name of no value.')
# The facts of each follow-ups 39 and 40 prose text turned around.
INVERTED = {
    'source_reads': (('Python never evaluates the annotation', 'Python always evaluates the annotation'),
                     ('were already read in that class body before P10-172',
                      'were first read in that class body in P10-172'),
                     ('which never runs', 'which always runs'), ('of no value, as', 'of its value, as')),
    'docs/ifc.md': (('Python never evaluates the annotation', 'Python always evaluates the annotation'),
                    ('were already read in that class body before P10-172',
                     'were first read in that class body in P10-172'),
                    ('which never runs', 'which always runs'), ('of no value, as', 'of its value, as')),
    'local_annotations': (('which Python never evaluates', 'which Python always evaluates'),),
    'visible': (('skipping any class body', 'skipping no class body'),),
    'unevaluated_walruses': (('the walrus never runs', 'the walrus always runs'), ('of no value', 'of its value')),
}
# A key phrase of each follow-ups 39 to 42 module docstring for its P10-176 change, with the P10-176 mark.
DOCSTRINGS = (
    (followups39, ('Since P10-176 holds() matches key phrases at word boundaries',
                   'phrases that carry their facts and occur once')),
    (followups40, ('Since P10-176 the ALREADY and WALRUS checks', 'phrases that carry their facts and occur once')),
    (followups41, ('Since P10-176 holds() is the follow-ups 39 one', 'at word boundaries')),
    (followups42, ('Since P10-176 guard() finds the Lambda guard by ast', 'strips only the docstring',
                   "only inside the guard's isinstance call")),
)


def named():
    """The folded NAMED comment of follow-ups 40, which holds `at module level` once."""
    return followups42.targets()['NAMED']


def where(name):
    """The text a follow-ups 39 or 40 prose check of `name` reads."""
    if name == 'docs/ifc.md':
        return followups39.section()
    return getattr(followups39.followups33, name).__doc__


def checks():
    """Each follow-ups 39 and 40 prose check: the name of its text and its key phrases."""
    found = [(name, phrases) for name, phrases in followups39.DOCS]
    found += [('docs/ifc.md', followups39.NOTES), ('source_reads', followups40.ALREADY),
              ('docs/ifc.md', followups40.ALREADY)]
    found += [(name, phrases) for name, phrases in followups40.WALRUS]
    return found


class StandIns(followups4.TemperatureStandIns, partof.Reporting):
    """The rules of P10-177: they need no IfcOpenShell nor numpy, so they run everywhere; a failure is also a CI
    annotation."""

    def test_holds_refuses_a_phrase_with_a_negation_a_few_words_before(self):
        comment = named()
        self.assertEqual(1, comment.count('at module level'))
        self.assertTrue(followups41.holds(comment, followups41.NAMED))
        for denied in DENIED:
            with self.subTest(denied=denied):
                text = comment.replace('at module level', denied)
                self.assertFalse(followups41.holds(text, followups41.NAMED))
                self.assertTrue(followups41.holds(text, ('class shape',)))
        for plain in PLAIN:
            with self.subTest(plain=plain):
                self.assertTrue(followups41.holds(comment.replace('at module level', plain), followups41.NAMED))

    def test_holds_refuses_a_phrase_once_denied_and_once_plain(self):
        comment = named()
        for text in (f'{comment} It is no longer at module level.', f'Not at module level. {comment}',
                     f"{comment} Here it isn't at module level."):
            with self.subTest(text=text):
                self.assertEqual(2, len(followups39.places(text, 'at module level')))
                self.assertFalse(followups41.holds(text, followups41.NAMED))
        self.assertTrue(followups41.holds(f'{comment} Again at module level.', followups41.NAMED))
        self.assertFalse(followups41.holds('', ('at module level',)))

    def test_the_gone_checks_are_key_phrases_that_occur_once_in_the_old_prose(self):
        old = ' '.join(OLD)
        for phrase in followups40.GONE:
            with self.subTest(phrase=phrase):
                self.assertEqual(1, old.count(phrase))
        for text in OLD:
            with self.subTest(text=text):
                self.assertNotEqual([], followups40.gone(text))
        for name in ('source_reads', 'docs/ifc.md'):
            current = followups41.folded(where(name))
            with self.subTest(name=name):
                self.assertEqual([], followups40.gone(current))
                for text in (*OLD, *REWORDED):
                    self.assertNotEqual([], followups40.gone(f'{current} {text}'))
                for text in TRUE:
                    self.assertEqual([], followups40.gone(f'{current} {text}'))

    def test_guard_finds_a_builtins_isinstance(self):
        text = followups43.source()
        self.assertEqual(1, text.count(followups43.GUARD))
        planted = text.replace(followups43.GUARD, f'builtins.{followups43.GUARD}')
        call = followups42.guard(ast.parse(planted))
        self.assertEqual('builtins.isinstance', ast.unparse(call.func))
        self.assertNotEqual(followups42.real(followups42.drifted(planted)), followups42.real(ast.parse(planted)))
        # Another module's isinstance is not the builtin.
        with self.assertRaises(ValueError):
            followups42.guard(ast.parse(text.replace(followups43.GUARD, f'numpy.{followups43.GUARD}')))
        # Both spellings at once are two guards.
        with self.assertRaises(ValueError):
            followups42.guard(ast.parse(text.replace('names.append(node.target.id)',
                                                     'names.append(node.target.id) if not builtins.isinstance(node, '
                                                     'ast.Lambda) else 0')))

    def test_the_module_docstrings_name_their_p10_176_changes(self):
        for module, phrases in DOCSTRINGS:
            doc = followups41.folded(module.__doc__)
            with self.subTest(module=module.__name__):
                self.assertTrue(followups41.holds(doc, phrases))
                for phrase in phrases:
                    self.assertEqual(1, doc.count(phrase))

    def test_the_follow_ups_39_and_40_prose_checks_fail_on_an_inverted_text(self):
        for name, phrases in checks():
            text = followups41.folded(where(name))
            with self.subTest(name=name, phrases=phrases):
                self.assertTrue(followups41.holds(text, phrases))
                for old, new in INVERTED[name]:
                    self.assertEqual(1, text.count(old))
                    text = text.replace(old, new)
                self.assertFalse(followups41.holds(text, phrases))

    def test_every_line_of_follow_ups_44_wraps_at_120_columns(self):
        for name in ('test_ids_unit_followups44.py', 'test_ids_unit_followups43.py', 'test_ids_unit_followups42.py',
                     'test_ids_unit_followups41.py', 'test_ids_unit_followups40.py', 'test_ids_unit_followups39.py'):
            lines = (HERE / name).read_text(encoding='utf-8').splitlines()
            with self.subTest(file=name):
                self.assertEqual([], [index + 1 for index, line in enumerate(lines) if len(line) > COLUMNS])

    def test_the_real_tests_still_have_one_reader(self):
        here = (HERE / 'test_ids_unit_followups44.py').read_text(encoding='utf-8')
        self.assertFalse(followups13.reads_si_factor_source(here))
        self.assertEqual(['test_ids_unit_followups13.py'], followups13.si_factor_source_readers(HERE))

    def test_the_ids_section_of_the_ifc_notes_names_the_new_checks(self):
        text = followups39.section()
        for words in ('P10-177', 'a few words before', 'builtins.isinstance', 'tests/ifc/test_ids_unit_followups44.py'):
            with self.subTest(words=words):
                self.assertIn(words, text)


if __name__ == '__main__':
    unittest.main()
