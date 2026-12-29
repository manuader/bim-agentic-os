"""IDS unit follow-ups 46 (P10-179), on stand-ins.

The follow-ups 42 module docstring names its P10-178 changes, pinned by key phrases that fail on an inverted text
(planted). The longest P10-178 key phrases of the follow-ups 45 checks are cut to the fact they carry, at most twelve
words each, so a rewording that keeps the fact passes while the old phrase fails, and a swap still fails, another
subject of a cut fact included (planted). e.g., i.e., cf., vs. and bare quotes are skipped by the negation window, so
`not quite yet, e.g. at module level` is denied (planted). A window that follow-ups 45 NUMBERS cannot spell fails
with an AssertionError, not a KeyError (planted). Since P10-180 DOCSTRING42 pins `isinstance` (Normalised), the alias
rewording keeps `as i`) whole, and length() raises an AssertionError for a LONGEST that LENGTHS cannot spell; since
P10-181 each rewording leaves at least 28 swaps checked, and LENGTHS spells every LONGEST from 10 to 15."""
import sys
import unittest
from unittest import mock

import test_ids_partof as partof
import test_ids_unit_followups4 as followups4
import test_ids_unit_followups13 as followups13
import test_ids_unit_followups17 as followups17
import test_ids_unit_followups39 as followups39
import test_ids_unit_followups41 as followups41
import test_ids_unit_followups42 as followups42
import test_ids_unit_followups45 as followups45

HERE = followups17.HERE
COLUMNS = 120
# The most words a P10-178 key phrase may have once cut to its fact.
LONGEST = 12
# The words for every LONGEST from 10 to 15 (P10-181).
LENGTHS = {10: 'ten', 11: 'eleven', 12: 'twelve', 13: 'thirteen', 14: 'fourteen', 15: 'fifteen'}
# The P10-178 sentence of the follow-ups 42 module docstring and the facts of it turned around or given another number.
DOCSTRING42 = ('Since P10-178 guard() follows', '`from builtins import isinstance as i`', 'and `import builtins as b`',
               'real() and Guarded spell every builtin isinstance', '`isinstance` (Normalised)',
               'so a `builtins.isinstance` guard still matches',
               'an alias bound by assignment is not followed')
DOCSTRING42_SWAPS = (('Since P10-178 guard() follows', 'Since P10-178 guard() ignores'),
                     ('Since P10-178 guard()', 'Since P10-177 guard()'),
                     ('and `import builtins as b`', 'but not `import builtins as b`'),
                     ('Guarded spell every builtin', 'Guarded spell no builtin'),
                     ('guard still matches', 'guard no longer matches'),
                     ('by assignment is not followed', 'by assignment is followed'))
# The longest P10-178 key phrases before P10-179, each with a rewording of the IDS notes that keeps its fact and that
# the old phrase does not survive.
REWORDINGS = (
    ("the P10-177 paragraph and the follow-ups 39 docstring's rule fail on an inverted or changed-number text",
     ("docstring's rule fail on", "docstring's rule both fail on")),
    ('cf. and vs. end no sentence, so that `NOT, e.g. at module level` is refused',
     ('end no sentence, so that `NOT', 'end no sentence, which means that `NOT')),
    ('`from builtins import isinstance as i` is followed, as is `import builtins as b`',
     ('as i` is followed, as is', 'as i` is followed too, as is')),
    ('an alias bound by assignment (`i = isinstance`) or by getattr is not followed',
     ('an alias bound by assignment', 'a name bound by assignment')),
    ('an alias of isinstance (`from builtins import isinstance as i`) was not followed until P10-178',
     ('as i`) was not followed', 'as i`) in the drift test was not followed')))
# The fewest swaps of follow-ups 45 each rewording must leave checked: one may occur other than once (P10-181), so
# the swap total less one (P10-182).
CHECKED = len(followups45.LATEST_SWAPS) + len(followups45.SWAPS) - 1
# Each fact of the cut phrases given another subject or turned around: the cut phrases still fail on them.
CUT_SWAPS = (("the P10-177 paragraph and the follow-ups 39 docstring's rule fail",
              "the P10-176 paragraph and the follow-ups 39 docstring's rule fail"),
             ("and the follow-ups 39 docstring's rule fail", "and the follow-ups 40 docstring's rule fail"),
             ('changed-number text', 'changed-word text'),
             ('cf. and vs. end no sentence, so', 'cf. and vs. end a sentence, so'),
             ('at module level` is refused', 'at module level` is held'),
             ('as i` is followed, as is', 'as i` is ignored, as is'), ('as is `import builtins as b`', 'as is `b`'),
             ('bound by assignment (`i = isinstance', 'bound by import (`i = isinstance'),
             ('or by getattr is not followed', 'is not followed'),
             ('an alias of isinstance (`from', 'a shadowed isinstance (`from'),
             ('was not followed until P10-178', 'was not followed until P10-177'))
# A negation three words back with an abbreviation or bare quotes between: refused, as they take no window slot.
REFUSED = ('Defined not quite yet e.g. at module level', 'Defined not quite yet, i.e. at module level',
           'never quite yet cf. at module level', 'no quite yet vs. at module level',
           'Defined not quite yet, E.g. at module level', "Defined not quite yet '' at module level",
           'Defined not quite yet \u2019 at module level', "Defined not quite yet 'e.g.' at module level",
           "not quite yet e.g. '' i.e. at module level")
# A negation four real words back, abbreviations or not: the phrase is held.
HELD = ('Defined not quite yet again e.g. at module level', 'Defined not quite yet again at module level',
        "not quite yet again, i.e. '' at module level")
# The follow-ups 45 tests that spell the window with NUMBERS, a window they cannot spell and the number missing.
SPELLING = (('test_the_window_is_the_number_the_notes_and_the_docstring_give', 7, 7),
            ('test_the_p10_177_paragraph_holds_its_key_phrases_once', 7, 7),
            ('test_the_p10_178_paragraph_holds_its_key_phrases_once', 6, 7))


def length(longest):
    """The word LENGTHS gives for `longest`, or an AssertionError that names it rather than a KeyError (P10-180)."""
    if longest not in LENGTHS:
        raise AssertionError(f'LENGTHS spells no {longest}: add its word to name such a LONGEST')
    return LENGTHS[longest]


def cut():
    """The P10-178 key phrases of follow-ups 45: the P10-178 paragraph, the follow-ups 39 docstring rule and those of
    the P10-177 paragraph but the NEGATIONS list, which grows with it."""
    return (*followups45.latest(), *followups45.DOCSTRING,
            *(phrase for phrase in followups45.paragraph() if phrase != followups45.negations()))


def notes():
    """Key phrases of the P10-179 paragraph of the IDS notes, each carrying its fact."""
    return ('Since P10-179 the follow-ups 42 module docstring names its P10-178 changes',
            'the longest P10-178 key phrases are cut to the fact they carry',
            f'at most {length(LONGEST)} words each', 'a rewording that keeps the fact passes',
            'and a swap still fails',
            'e.g., i.e., cf., vs. and bare quotes are skipped',
            f'by the {followups45.spelt(followups39.WINDOW)}-word negation window',
            '`not quite yet, e.g. at module level` is denied',
            'a window NUMBERS cannot spell fails with an AssertionError, not a KeyError',
            'all planted in `tests/ifc/test_ids_unit_followups46.py`')


# The facts of the P10-179 paragraph turned around or given another number.
NOTES_SWAPS = (('names its P10-178 changes', 'names no P10-178 changes'),
               ('Since P10-179 the follow-ups 42', 'Since P10-179 the follow-ups 41'),
               ('are cut to the fact', 'are cut below the fact'), ('at most twelve words', 'at most fifteen words'),
               ('keeps the fact passes', 'keeps the fact fails'), ('and a swap still fails', 'and a swap now passes'),
               ('quotes are skipped', 'quotes are counted'), ('by the three-word', 'by the four-word'),
               ('at module level` is denied', 'at module level` is held'),
               ('with an AssertionError, not a KeyError', 'with a KeyError, not an AssertionError'),
               ('all planted in `tests/ifc/test_ids_unit_followups46.py`',
                'none planted in `tests/ifc/test_ids_unit_followups46.py`'))


class StandIns(followups4.TemperatureStandIns, partof.Reporting):
    """The rules of P10-179: they need no IfcOpenShell nor numpy, so they run everywhere; a failure is also a CI
    annotation."""

    def test_the_follow_ups_42_docstring_names_its_p10_178_changes(self):
        doc = followups41.folded(followups42.__doc__)
        self.assertTrue(followups41.holds(doc, DOCSTRING42))
        for phrase in DOCSTRING42:
            with self.subTest(phrase=phrase):
                self.assertEqual(1, len(followups39.places(doc, phrase)))
        for old, new in DOCSTRING42_SWAPS:
            with self.subTest(old=old, new=new):
                self.assertEqual(1, doc.count(old))
                self.assertFalse(followups41.holds(doc.replace(old, new), DOCSTRING42))

    def test_the_p10_178_key_phrases_are_cut_to_their_fact(self):
        for phrase in cut():
            with self.subTest(phrase=phrase):
                self.assertLessEqual(len(phrase.split()), LONGEST)

    def test_a_rewording_that_keeps_the_fact_passes_and_the_old_phrase_fails(self):
        text = followups39.section()
        for old, (before, after) in REWORDINGS:
            with self.subTest(old=old):
                self.assertTrue(followups41.holds(text, (old,)))
                self.assertEqual(1, text.count(before))
                reworded = text.replace(before, after)
                self.assertFalse(followups41.holds(reworded, (old,)))
                self.assertTrue(followups41.holds(reworded, followups45.latest()))
                self.assertTrue(followups41.holds(reworded, followups45.paragraph()))

    def test_a_swap_still_fails_after_a_rewording(self):
        text = followups39.section()
        for _, (before, after) in REWORDINGS:
            reworded = text.replace(before, after)
            checked = 0
            for swaps, phrases in ((followups45.LATEST_SWAPS, followups45.latest()),
                                   (followups45.SWAPS, followups45.paragraph())):
                for old, new in swaps:
                    if reworded.count(old) != 1:
                        continue
                    checked += 1
                    with self.subTest(rewording=after, old=old, new=new):
                        self.assertFalse(followups41.holds(reworded.replace(old, new), phrases))
            # Counted (P10-181): a rewording that leaves an old text twice or not at all skips its swap.
            with self.subTest(rewording=after):
                self.assertGreaterEqual(checked, CHECKED, f'{checked} swaps checked after the rewording {after!r}')

    def test_the_cut_phrases_still_carry_their_facts(self):
        text = followups39.section()
        for old, new in CUT_SWAPS:
            with self.subTest(old=old, new=new):
                self.assertEqual(1, text.count(old))
                self.assertFalse(followups41.holds(text.replace(old, new),
                                                   (*followups45.latest(), *followups45.paragraph())))

    def test_abbreviations_and_bare_quotes_take_no_window_slot(self):
        for text in REFUSED:
            with self.subTest(text=text):
                self.assertFalse(followups41.holds(text, ('at module level',)))
        for text in HELD:
            with self.subTest(text=text):
                self.assertTrue(followups41.holds(text, ('at module level',)))

    def test_a_window_numbers_cannot_spell_is_a_clear_assertion(self):
        for name, window, missing in SPELLING:
            with self.subTest(name=name, window=window):
                with mock.patch.object(followups39, 'WINDOW', window):
                    with self.assertRaisesRegex(AssertionError, f'NUMBERS spells no {missing}:'):
                        getattr(followups45.StandIns(name), name)()
        self.assertEqual('three', followups45.spelt(3))
        with self.assertRaisesRegex(AssertionError, 'NUMBERS spells no 0'):
            followups45.spelt(0)

    def test_the_p10_179_paragraph_holds_its_key_phrases_once(self):
        text = followups39.section()
        for phrase in notes():
            with self.subTest(phrase=phrase):
                self.assertEqual(1, len(followups39.places(text, phrase)))
                self.assertTrue(followups41.holds(text, (phrase,)))

    def test_the_p10_179_paragraph_fails_on_an_inverted_or_changed_number_text(self):
        text = followups39.section()
        for old, new in NOTES_SWAPS:
            with self.subTest(old=old, new=new):
                self.assertEqual(1, text.count(old))
                self.assertFalse(followups41.holds(text.replace(old, new), notes()))
        for name, value in (('LONGEST', 11), ('LONGEST', 13)):
            with self.subTest(name=name, value=value):
                with mock.patch.object(sys.modules[__name__], name, value):
                    self.assertFalse(followups41.holds(text, notes()))
        with mock.patch.object(followups39, 'WINDOW', 4):
            self.assertFalse(followups41.holds(text, notes()))

    def test_every_line_of_follow_ups_46_wraps_at_120_columns(self):
        for name in ('test_ids_unit_followups46.py', 'test_ids_unit_followups45.py', 'test_ids_unit_followups42.py',
                     'test_ids_unit_followups39.py'):
            lines = (HERE / name).read_text(encoding='utf-8').splitlines()
            with self.subTest(file=name):
                self.assertEqual([], [index + 1 for index, line in enumerate(lines) if len(line) > COLUMNS])

    def test_the_real_tests_still_have_one_reader(self):
        here = (HERE / 'test_ids_unit_followups46.py').read_text(encoding='utf-8')
        self.assertFalse(followups13.reads_si_factor_source(here))
        self.assertEqual(['test_ids_unit_followups13.py'], followups13.si_factor_source_readers(HERE))

    def test_the_ids_section_of_the_ifc_notes_names_the_new_checks(self):
        text = followups39.section()
        for words in ('P10-179', 'tests/ifc/test_ids_unit_followups46.py'):
            with self.subTest(words=words):
                self.assertIn(words, text)


if __name__ == '__main__':
    unittest.main()
