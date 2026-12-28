"""IDS unit follow-ups 45 (P10-178), on stand-ins.

The negation window of holds() is the number of words the IDS notes and the follow-ups 39 docstring give, so a window
of 4 fails while they say three (planted). The P10-177 paragraph of the IDS notes and the follow-ups 39 docstring's
'refusing one after a negation' are key phrases that fail on an inverted or changed-number text (planted). A quoted
negation (`it is 'not' at module level`) and one before an abbreviation (`NOT, e.g. at module level`) deny the phrase.
guard() follows `from builtins import isinstance as i` and `import builtins as b`; real() and replica() spell every
builtin isinstance as `isinstance`, so they agree on a `builtins.isinstance` guard (Guarded normalises it). Known
limits: an alias bound by assignment (`i = isinstance`) or by getattr is not followed, nor is a shadowed isinstance
seen; abbreviations other than e.g., i.e., cf. and vs. still end a sentence.
Since P10-180 the alias phrase of the P10-177 paragraph names `from builtins import isinstance as i`, the follow-ups 39
docstring's quoted negation counts as one, and LIMITS holds the known limits of builtin_isinstance cut to their fact;
since P10-181 test_the_known_limits_are_named leaves their swaps to follow-ups 47."""
import ast
import unittest
from unittest import mock

import test_ids_partof as partof
import test_ids_unit_followups4 as followups4
import test_ids_unit_followups13 as followups13
import test_ids_unit_followups17 as followups17
import test_ids_unit_followups39 as followups39
import test_ids_unit_followups41 as followups41
import test_ids_unit_followups42 as followups42
import test_ids_unit_followups43 as followups43

HERE = followups17.HERE
COLUMNS = 120
# The words for the numbers a negation window can have.
NUMBERS = {1: 'one', 2: 'two', 3: 'three', 4: 'four', 5: 'five', 6: 'six'}
# Quoted negations, and negations before an abbreviation that does not end the sentence or before bare quotes (no
# words): each denies the phrase.
DENIED = ("it is 'not' at module level", 'it is ’not’ at module level', 'it is ‘not’ at module level',
          "it 'isn't' at module level", 'NOT, e.g. at module level', 'not, i.e. at module level',
          'never (cf. at module level', 'no, vs. at module level', 'Not, E.g. at module level',
          "not '' '' '' at module level")
# Abbreviations and quotes that deny nothing: the phrase is still held.
PLAIN = ('defined, e.g. at module level', "it is 'here' at module level", 'Not that one. Defined at module level',
         "it's at module level", 'it is ‘here’ at module level', 'Not for devs. Defined at module level')


def spelt(number):
    """The word NUMBERS gives for `number`, or an AssertionError that names it rather than a KeyError (P10-179)."""
    if number not in NUMBERS:
        raise AssertionError(f'NUMBERS spells no {number}: add its word to name such a window')
    return NUMBERS[number]


def window():
    """The key phrases that name the negation window in the IDS notes and the follow-ups 39 docstring."""
    word = spelt(followups39.WINDOW)
    return ((followups39.section(), (f'only the {word} words before a phrase in its sentence are read',)),
            (followups41.folded(followups39.__doc__), (f'one of the {word} words before it in its sentence',)))


def negations():
    """The words the P10-177 paragraph lists as negations, from followups39.NEGATIONS."""
    return f"one of {', '.join(followups39.NEGATIONS)} or a word ending in n't"


def paragraph():
    """Key phrases of the P10-177 paragraph of the IDS notes, each carrying its fact."""
    return ('Since P10-177 a prose check also refuses a phrase with a negation',
            'a few words before it in its sentence', negations(),
            'a phrase written once denied and once plainly', 'key phrases that occur once in the old text',
            'a rewording of them still fails',
            'also finds a guard written `builtins.isinstance(node, ast.Lambda)`',
            'an inverted text fails the follow-ups 39 and 40 prose checks',
            f'only the {spelt(followups39.WINDOW)} words before a phrase in its sentence are read',
            'a negation further back or in an earlier sentence is missed',
            'a removed claim reworded without any of its key phrases passes',
            'the follow-ups 40 checks of claims removed in P10-173',
            'the follow-ups 39 to 42 module docstrings name their P10-176 changes',
            'all planted in `tests/ifc/test_ids_unit_followups44.py`',
            'an alias of isinstance (`from builtins import isinstance as i`)', 'was not followed until P10-178')


# The facts of the P10-177 paragraph turned around or given another number.
SWAPS = (('a prose check also refuses a phrase', 'a prose check also accepts a phrase'),
         ('and a phrase written once denied', 'but not a phrase written once denied'),
         ('occur once in the old text', 'occur twice in the old text'),
         ('a rewording of them still fails', 'a rewording of them now passes'),
         ('the drift test also finds a guard', 'the drift test no longer finds a guard'),
         ('an inverted text fails the', 'an inverted text passes the'),
         ('only the three words before a phrase', 'only the four words before a phrase'),
         ('in an earlier sentence is missed', 'in an earlier sentence is caught'),
         ('without any of its key phrases passes', 'without any of its key phrases fails'),
         ('claims removed in P10-173', 'claims removed in P10-170'),
         ('the follow-ups 39 to 42 module docstrings', 'the follow-ups 39 to 41 module docstrings'),
         ('name their P10-176 changes', 'name no P10-176 changes'),
         ('Since P10-177 a prose check', 'Since P10-175 a prose check'),
         ('all planted in `tests/ifc/test_ids_unit_followups44.py`',
          'none planted in `tests/ifc/test_ids_unit_followups44.py`'),
         ('was not followed until P10-178', 'is not followed'),
         ('(`from builtins import isinstance as i`)', '(`import builtins as b`)'))


def latest():
    """Key phrases of the P10-178 paragraph of the IDS notes, each carrying its fact."""
    window = followups39.WINDOW
    return ('Since P10-178 the window is pinned to the number of words',
            'these notes and the follow-ups 39 docstring give',
            f'so a window of {spelt(window + 1)} fails while they say {spelt(window)}',
            "the P10-177 paragraph and the follow-ups 39 docstring's rule",
            'fail on an inverted or changed-number text',
            "a quoted negation (`it is 'not' at module level`) denies a phrase",
            'cf. and vs. end no sentence', '`NOT, e.g. at module level` is refused',
            '`from builtins import isinstance as i` is followed', 'as is `import builtins as b`',
            'every builtin isinstance `isinstance`, so they agree on a `builtins.isinstance` guard',
            'all planted in `tests/ifc/test_ids_unit_followups45.py`',
            'by assignment (`i = isinstance`) or by getattr is not followed',
            'a shadowed isinstance is still taken for the builtin',
            'abbreviations other than e.g., i.e., cf. and vs. still end a sentence')


# The facts of the P10-178 paragraph turned around or given another number.
LATEST_SWAPS = (('Since P10-178 the window is pinned', 'Since P10-178 the window is not pinned'),
                ('so a window of four fails', 'so a window of four passes'),
                ('while they say three', 'while they say four'),
                ("docstring's rule fail on an inverted", "docstring's rule pass on an inverted"),
                ('at module level`) denies a phrase', 'at module level`) keeps a phrase'),
                ('vs. end no sentence, so that', 'vs. end a sentence, so that'),
                ('at module level` is refused', 'at module level` is accepted'),
                ('is followed, as is `import builtins as b`', 'is followed, but not `import builtins as b`'),
                ('so they agree on a', 'so they disagree on a'),
                ('all planted in `tests/ifc/test_ids_unit_followups45.py`',
                 'none planted in `tests/ifc/test_ids_unit_followups45.py`'),
                ('or by getattr is not followed', 'or by getattr is followed'),
                ('a shadowed isinstance is still taken for', 'a shadowed isinstance is no longer taken for'),
                ('cf. and vs. still end a sentence', 'cf. and vs. end no sentence'))
# The follow-ups 39 docstring's negation rule and the facts of it turned around or given another number.
DOCSTRING = ('refusing one after a negation', 'one of the three words before it in its sentence since P10-177',
             "Since P10-178 a quoted negation (`'not'`) counts as one", 'cf. and vs. end no sentence')
DOCSTRING_SWAPS = (('refusing one after a negation', 'keeping one after a negation'),
                   ('one after a negation', 'one before a negation'),
                   ('one of the three words before it', 'one of the four words before it'),
                   ('one of the three words before it', 'none of the three words before it'),
                   ("(`'not'`) counts", "(`'not'`) is ignored"), ('vs. end no sentence', 'vs. end a sentence'),
                   ('Since P10-178 a quoted', 'Since P10-175 a quoted'))
# The Lambda guard of follow-ups 33 under other spellings of the builtin isinstance, with what makes them so.
ALIASES = (('from builtins import isinstance as i\n', 'i'), ('import builtins as b\n', 'b.isinstance'),
           ('import builtins as b, ast\n', 'b.isinstance'), ('from builtins import len, isinstance as j\n', 'j'))
# The known limits of builtin_isinstance, each cut to its fact (P10-180), and the facts of them turned around.
LIMITS = ('`from builtins import isinstance as i` is followed',
          'by assignment (`i = isinstance`) or by getattr is not followed',
          'a shadowed isinstance is still taken for the builtin')
LIMITS_SWAPS = (('as i` is followed', 'as i` is not followed'), ('or by getattr is not', 'or by getattr is'),
                ('is still taken for', 'is no longer taken for'))
# Spellings that are not the builtin, or not followed: no guard is found.
OTHERS = (('from numpy import isinstance as i\n', 'i'), ('import numpy as b\n', 'b.isinstance'), ('', 'i'),
          ('i = isinstance\n', 'i'), ('import builtins\n', "getattr(builtins, 'isinstance')"),
          ('from .builtins import isinstance as i\n', 'i'), ('from ..builtins import isinstance as i\n', 'i'))


def planted(prefix, spelling, text=None):
    """The follow-ups 33 source with `prefix` above it and the Lambda guard called through `spelling`."""
    text = text or followups43.source()
    return prefix + text.replace(followups43.GUARD, f'{spelling}({followups43.GUARD[len("isinstance("):]}')


class StandIns(followups4.TemperatureStandIns, partof.Reporting):
    """The rules of P10-178: they need no IfcOpenShell nor numpy, so they run everywhere; a failure is also a CI
    annotation."""

    def test_the_window_is_the_number_the_notes_and_the_docstring_give(self):
        for text, phrases in window():
            with self.subTest(phrases=phrases):
                self.assertTrue(followups41.holds(text, phrases))
        for planted_window in (2, 4):
            with mock.patch.object(followups39, 'WINDOW', planted_window):
                for text, phrases in window():
                    with self.subTest(window=planted_window, phrases=phrases):
                        self.assertFalse(followups41.holds(text, phrases))

    def test_a_negation_is_read_exactly_window_words_back(self):
        filler = ('quite', 'yet', 'again', 'here', 'now', 'there')
        for back in range(followups39.WINDOW + 2):
            text = ' '.join(('Defined', 'not', *filler[:back], 'at module level'))
            with self.subTest(back=back):
                self.assertEqual(back >= followups39.WINDOW, followups41.holds(text, ('at module level',)))

    def test_the_p10_177_paragraph_holds_its_key_phrases_once(self):
        text = followups39.section()
        for phrase in paragraph():
            with self.subTest(phrase=phrase):
                self.assertEqual(1, len(followups39.places(text, phrase)))
                self.assertTrue(followups41.holds(text, (phrase,)))

    def test_the_p10_177_paragraph_fails_on_an_inverted_or_changed_number_text(self):
        text = followups39.section()
        for old, new in SWAPS:
            with self.subTest(old=old, new=new):
                self.assertEqual(1, text.count(old))
                self.assertFalse(followups41.holds(text.replace(old, new), paragraph()))
        with mock.patch.object(followups39, 'NEGATIONS', (*followups39.NEGATIONS, 'nothing')):
            self.assertFalse(followups41.holds(text, paragraph()))

    def test_the_follow_ups_39_docstring_fails_on_an_inverted_or_changed_number_text(self):
        doc = followups41.folded(followups39.__doc__)
        self.assertTrue(followups41.holds(doc, DOCSTRING))
        for phrase in DOCSTRING:
            self.assertEqual(1, doc.count(phrase))
        for old, new in DOCSTRING_SWAPS:
            with self.subTest(old=old, new=new):
                self.assertEqual(1, doc.count(old))
                self.assertFalse(followups41.holds(doc.replace(old, new), DOCSTRING))

    def test_quoted_and_abbreviated_negations_deny_the_phrase(self):
        comment = followups42.targets()['NAMED']
        self.assertEqual(1, comment.count('at module level'))
        for denied in DENIED:
            with self.subTest(denied=denied):
                text = comment.replace('at module level', denied)
                self.assertFalse(followups41.holds(text, followups41.NAMED))
                self.assertTrue(followups41.holds(text, ('class shape',)))
        for plain in PLAIN:
            with self.subTest(plain=plain):
                self.assertTrue(followups41.holds(comment.replace('at module level', plain), followups41.NAMED))

    def test_guard_follows_aliases_of_the_builtin_isinstance(self):
        for prefix, spelling in ALIASES:
            source = planted(prefix, spelling)
            with self.subTest(prefix=prefix, spelling=spelling):
                self.assertEqual(spelling, ast.unparse(followups42.guard(ast.parse(source)).func))
                self.assertNotEqual(followups42.real(followups42.drifted(source)),
                                    followups42.real(ast.parse(source)))
        for prefix, spelling in OTHERS:
            with self.subTest(prefix=prefix, spelling=spelling):
                with self.assertRaises(ValueError):
                    followups42.guard(ast.parse(planted(prefix, spelling)))

    def test_real_and_replica_agree_on_every_spelling_of_the_builtin_isinstance(self):
        self.assertEqual(followups42.real(), followups42.replica())
        source = followups43.source()
        for prefix, spelling in (*ALIASES, ('', 'builtins.isinstance')):
            # Every isinstance of the real rule respelt, the guard included.
            text = prefix + source.replace('isinstance(node,', f'{spelling}(node,')
            with self.subTest(prefix=prefix, spelling=spelling):
                self.assertEqual(followups42.real(), followups42.real(ast.parse(text)))
                self.assertEqual(followups42.replica(), followups42.real(ast.parse(text)))
                self.assertNotEqual(followups42.replica(), followups42.real(followups42.drifted(text)))
        replica = (HERE / 'test_ids_unit_followups41.py').read_text(encoding='utf-8')
        self.assertEqual(1, replica.count('isinstance(node, kinds)'))
        for prefix, spelling in (*ALIASES, ('import builtins\n', 'builtins.isinstance')):
            respelt = prefix + replica.replace('isinstance(node, kinds)', f'{spelling}(node, kinds)')
            with self.subTest(replica=prefix, spelling=spelling):
                self.assertEqual(followups42.real(), followups42.replica(ast.parse(respelt)))

    def test_guarded_normalises_a_builtins_isinstance(self):
        for written in ('builtins.isinstance(node, kinds)', 'isinstance(node, kinds)'):
            with self.subTest(written=written):
                self.assertEqual(ast.dump(ast.parse('isinstance(node, ast.Lambda)')),
                                 ast.dump(followups42.Guarded().visit(ast.parse(written))))
        # Another module's isinstance keeps its spelling and its kinds.
        self.assertEqual(ast.dump(ast.parse('numpy.isinstance(node, kinds)')),
                         ast.dump(followups42.Guarded().visit(ast.parse('numpy.isinstance(node, kinds)'))))

    def test_the_known_limits_are_named(self):
        """The known limits of builtin_isinstance hold LIMITS; its swaps are checked in follow-ups 47, before and
        after a rewording (P10-181)."""
        doc = followups41.folded(followups42.builtin_isinstance.__doc__)
        self.assertTrue(followups41.holds(doc, LIMITS))

    def test_the_p10_178_paragraph_holds_its_key_phrases_once(self):
        text = followups39.section()
        for phrase in latest():
            with self.subTest(phrase=phrase):
                self.assertEqual(1, len(followups39.places(text, phrase)))
                self.assertTrue(followups41.holds(text, (phrase,)))

    def test_the_p10_178_paragraph_fails_on_an_inverted_or_changed_number_text(self):
        text = followups39.section()
        for old, new in LATEST_SWAPS:
            with self.subTest(old=old, new=new):
                self.assertEqual(1, text.count(old))
                self.assertFalse(followups41.holds(text.replace(old, new), latest()))
        with mock.patch.object(followups39, 'WINDOW', 4):
            self.assertFalse(followups41.holds(text, latest()))

    def test_every_line_of_follow_ups_45_wraps_at_120_columns(self):
        for name in ('test_ids_unit_followups45.py', 'test_ids_unit_followups42.py', 'test_ids_unit_followups39.py'):
            lines = (HERE / name).read_text(encoding='utf-8').splitlines()
            with self.subTest(file=name):
                self.assertEqual([], [index + 1 for index, line in enumerate(lines) if len(line) > COLUMNS])

    def test_the_real_tests_still_have_one_reader(self):
        here = (HERE / 'test_ids_unit_followups45.py').read_text(encoding='utf-8')
        self.assertFalse(followups13.reads_si_factor_source(here))
        self.assertEqual(['test_ids_unit_followups13.py'], followups13.si_factor_source_readers(HERE))

    def test_the_ids_section_of_the_ifc_notes_names_the_new_checks(self):
        text = followups39.section()
        for words in ('P10-178', 'tests/ifc/test_ids_unit_followups45.py'):
            with self.subTest(words=words):
                self.assertIn(words, text)


if __name__ == '__main__':
    unittest.main()
