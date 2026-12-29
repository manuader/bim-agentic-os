"""IDS unit follow-ups 48 (P10-181), on stand-ins.

The follow-ups 46 swap-after-rewording test counts the swaps each rewording leaves checked, so a rewording that drops
every swap fails (planted). The follow-ups 45 known-limits test leaves the limit swaps to follow-ups 47, which checks
them before and after a rewording, so that loop put back in follow-ups 45 fails (planted). normalises() also asks that
an `i(...)` call stays unchanged under the default spelling, so a class that respells it fails (planted). The
follow-ups 45 and 46 module docstrings name their P10-180 changes, and a swap of them fails (planted). LENGTHS spells
every LONGEST from 10 to 15, so a gap fails (planted)."""
import ast
import inspect
import re
import textwrap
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
import test_ids_unit_followups46 as followups46
import test_ids_unit_followups47 as followups47

HERE = followups17.HERE
COLUMNS = 120
# Every LONGEST that follow-ups 46 LENGTHS must spell.
SPELT = range(10, 16)
# The follow-ups 46 test that counts the swaps a rewording leaves checked.
AFTER_REWORDING = 'test_a_swap_still_fails_after_a_rewording'
# The follow-ups 45 test that names the known limits, and the follow-ups 47 test that checks their swaps.
NAMED = 'test_the_known_limits_are_named'
CUT = 'test_the_known_limits_are_cut_to_their_fact'
# A real limit swap that keeps the fact (its old text found once before and after the rewording): the follow-ups 47
# cut test must fail on it as held (P10-182).
KEPT = (('is followed (P10-178)', 'is followed (since P10-178)'),)
# A true limit swap whose old text the follow-ups 47 LIMIT_REWORDING removes: it fails only on the reworded text.
REWORDED_AWAY = (('an alias bound by assignment (`i', 'an alias bound by import (`i'),)
# Each plant and the explicit follow-ups 47 message it must fail with (P10-182).
FAILURES = ((KEPT, followups47.LIMIT_HELD), (REWORDED_AWAY, followups47.LIMIT_NOT_ONCE))
# The follow-ups 45 limit-swap loop as it was before P10-181.
OLD_LOOP = '''
        for old, new in LIMITS_SWAPS:
            with self.subTest(old=old, new=new):
                self.assertEqual(1, doc.count(old))
                self.assertFalse(followups41.holds(doc.replace(old, new), LIMITS))
'''
# The P10-180 sentence of the follow-ups 45 module docstring and the facts of it turned around or given another number.
DOCSTRING45 = ('Since P10-180 the alias phrase of the P10-177 paragraph',
               'names `from builtins import isinstance as i`',
               "the follow-ups 39 docstring's quoted negation counts as one",
               'LIMITS holds the known limits of builtin_isinstance', 'cut to their fact',
               'since P10-181 test_the_known_limits_are_named', 'leaves their swaps to follow-ups 47')
DOCSTRING45_SWAPS = (('Since P10-180 the alias', 'Since P10-179 the alias'),
                     ('of the P10-177 paragraph names', 'of the P10-176 paragraph names'),
                     ('names `from builtins import isinstance as i`', 'names `import builtins as b`'),
                     ("39 docstring's quoted", "40 docstring's quoted"),
                     ('negation counts as one', 'negation counts as two'),
                     ('LIMITS holds the known', 'LIMITS drops the known'),
                     ('cut to their fact', 'cut below their fact'),
                     ('since P10-181 test_the', 'since P10-180 test_the'),
                     ('leaves their swaps to follow-ups 47', 'leaves their swaps to follow-ups 46'),
                     ('leaves their swaps to', 'repeats their swaps of'))


def docstring46():
    """The P10-180 and P10-181 sentence of the follow-ups 46 module docstring, by key phrases."""
    return ('Since P10-180 DOCSTRING42 pins `isinstance` (Normalised)', 'the alias rewording keeps `as i`) whole',
            'length() raises an AssertionError for a LONGEST that LENGTHS cannot spell', 'since P10-181 each rewording',
            f'leaves at least {followups46.CHECKED} swaps checked',
            f'LENGTHS spells every LONGEST from {SPELT[0]} to {SPELT[-1]}')


# The facts of the follow-ups 46 sentence turned around or given another number.
DOCSTRING46_SWAPS = (('Since P10-180 DOCSTRING42', 'Since P10-179 DOCSTRING42'),
                     ('DOCSTRING42 pins', 'DOCSTRING42 drops'), ('(Normalised)', '(Guarded)'),
                     ('keeps `as i`) whole', 'splits `as i`) up'),
                     ('raises an AssertionError for', 'raises a KeyError for'),
                     ('that LENGTHS cannot spell', 'that LENGTHS can spell'),
                     ('since P10-181 each', 'since P10-180 each'), ('at least 28 swaps', 'at least 27 swaps'),
                     ('swaps checked', 'swaps skipped'), ('from 10 to 15', 'from 11 to 15'),
                     ('from 10 to 15', 'from 10 to 14'))
# The P10-181 module docstring of follow-ups 48 and the facts of it turned around or given another number.
DOCSTRING48 = ('The follow-ups 46 swap-after-rewording test counts the swaps',
               'each rewording leaves checked', 'so a rewording that drops every swap fails',
               'The follow-ups 45 known-limits test leaves the limit swaps to follow-ups 47',
               'checks them before and after a rewording', 'so that loop put back in follow-ups 45 fails',
               'an `i(...)` call stays unchanged under the default spelling',
               'so a class that respells it fails',
               'follow-ups 45 and 46 module docstrings name their P10-180 changes',
               'and a swap of them fails', 'LENGTHS spells every LONGEST from 10 to 15', 'so a gap fails')
DOCSTRING48_SWAPS = (('46 swap-after-rewording', '45 swap-after-rewording'),
                     ('leaves checked', 'leaves unchecked'), ('drops every swap fails', 'drops every swap passes'),
                     ('swaps to follow-ups 47', 'swaps to follow-ups 46'),
                     ('before and after a rewording', 'before a rewording'),
                     ('back in follow-ups 45 fails', 'back in follow-ups 45 passes'),
                     ('call stays unchanged', 'call is respelt'), ('respells it fails', 'respells it passes'),
                     ('45 and 46 module docstrings', '45 and 47 module docstrings'),
                     ('their P10-180 changes', 'their P10-179 changes'),
                     ('a swap of them fails', 'a swap of them passes'),
                     ('from 10 to 15', 'from 11 to 15'), ('so a gap fails', 'so a gap passes'))


def notes():
    """Key phrases of the P10-181 paragraph of the IDS notes, each carrying its fact."""
    swaps = len(followups45.LATEST_SWAPS) + len(followups45.SWAPS)
    return ('Since P10-181 the follow-ups 46 swap-after-rewording test',
            'counts the swaps each rewording leaves checked', f'at least {followups46.CHECKED} of {swaps}',
            'so a rewording that drops every swap fails',
            'the follow-ups 45 known-limits test leaves the limit swaps to follow-ups 47',
            'normalises() also asks that an `i(...)` call stays unchanged under the default spelling',
            'the follow-ups 45 and 46 module docstrings name their P10-180 changes',
            f'LENGTHS spells every LONGEST from {SPELT[0]} to {SPELT[-1]}',
            'all planted in `tests/ifc/test_ids_unit_followups48.py`')


# The facts of the P10-181 paragraph turned around or given another number.
NOTES_SWAPS = (('Since P10-181 the follow-ups 46', 'Since P10-181 the follow-ups 45'),
               ('Since P10-181 the', 'Since P10-180 the'), ('leaves checked', 'leaves unchecked'),
               ('at least 28 of', 'at least 27 of'), ('28 of 29', '28 of 30'),
               ('drops every swap fails', 'drops every swap passes'),
               ('swaps to follow-ups 47', 'swaps to follow-ups 46'),
               ('test leaves the limit', 'test repeats the limit'),
               ('normalises() also asks', 'normalises() no longer asks'),
               ('call stays unchanged', 'call is respelt'), ('under the default spelling', 'under a wide spelling'),
               ('45 and 46 module docstrings', '45 and 47 module docstrings'),
               ('name their P10-180 changes', 'name their P10-179 changes'),
               ('from 10 to 15', 'from 11 to 15'), ('from 10 to 15', 'from 10 to 14'),
               ('all planted in `tests/ifc/test_ids_unit_followups48.py`',
                'none planted in `tests/ifc/test_ids_unit_followups48.py`'))


class Wide(followups42.Normalised):
    """A Normalised that also respells an `i(...)` call with no import of it: what normalises() must refuse."""

    def __init__(self, spelt=({'isinstance', 'i'}, {'builtins'})):
        super().__init__(spelt)


def short(text):
    """The rewording of `text` that leaves one swap fewer than follow-ups 46 CHECKED: as many old texts found once
    doubled as the baseline (the swaps checked on `text`) exceeds CHECKED by, plus one (P10-182)."""
    olds = [old for old, _ in (*followups45.LATEST_SWAPS, *followups45.SWAPS) if text.count(old) == 1]
    doubled = ' '.join(olds[:len(olds) - followups46.CHECKED + 1])
    return olds[0], f'{olds[0]} {doubled}'


def test_source(module, name):
    """The dedented source of test `name` of the StandIns of `module`."""
    return textwrap.dedent(inspect.getsource(getattr(module.StandIns, name)))


def loops_limit_swaps(source):
    """Whether the test function in `source` loops over LIMITS_SWAPS (or followups45.LIMITS_SWAPS)."""
    return any(isinstance(node, ast.For) and 'LIMITS_SWAPS' in ast.unparse(node.iter)
               for node in ast.walk(ast.parse(source)))


class StandIns(followups4.TemperatureStandIns, partof.Reporting):
    """The rules of P10-181: they need no IfcOpenShell nor numpy, so they run everywhere; a failure is also a CI
    annotation."""

    def test_a_rewording_must_leave_enough_swaps_checked(self):
        swaps = len(followups45.LATEST_SWAPS) + len(followups45.SWAPS)
        self.assertLess(0, followups46.CHECKED)
        self.assertLessEqual(followups46.CHECKED, swaps)
        getattr(followups46.StandIns(AFTER_REWORDING), AFTER_REWORDING)()
        text = followups39.section()
        # A rewording that doubles the section leaves every old text twice: no swap is checked.
        dropping = (('every swap', (text, f'{text} {text}')),)
        # A rewording that leaves one swap fewer than CHECKED, computed from the baseline.
        for planted in (dropping, (('one swap short', short(text)),)):
            with self.subTest(planted=planted[0][0]):
                with mock.patch.object(followups46, 'REWORDINGS', planted):
                    with self.assertRaisesRegex(AssertionError, 'swaps checked after the rewording'):
                        getattr(followups46.StandIns(AFTER_REWORDING), AFTER_REWORDING)()

    def test_the_follow_ups_45_known_limits_test_leaves_the_swaps_to_follow_ups_47(self):
        self.assertFalse(loops_limit_swaps(test_source(followups45, NAMED)))
        self.assertTrue(loops_limit_swaps(test_source(followups47, CUT)))
        old = test_source(followups45, NAMED) + textwrap.dedent(OLD_LOOP).replace('\n', '\n    ')
        self.assertTrue(loops_limit_swaps(old))
        doc = followups41.folded(getattr(followups45.StandIns, NAMED).__doc__ or '')
        self.assertTrue(followups41.holds(doc, ('its swaps are checked in follow-ups 47',)))

    def test_the_follow_ups_47_cut_test_checks_the_limit_swaps_before_and_after_a_rewording(self):
        getattr(followups47.StandIns(CUT), CUT)()
        doc = followups41.folded(followups42.builtin_isinstance.__doc__)
        reworded = doc.replace(*followups47.LIMIT_REWORDING)
        (old, new), = REWORDED_AWAY
        self.assertEqual((1, 0), (doc.count(old), reworded.count(old)))
        self.assertFalse(followups41.holds(doc.replace(old, new), followups45.LIMITS))
        for swaps, message in FAILURES:
            with self.subTest(swaps=swaps):
                with mock.patch.object(followups45, 'LIMITS_SWAPS', swaps):
                    with self.assertRaisesRegex(AssertionError, re.escape(message)):
                        getattr(followups47.StandIns(CUT), CUT)()

    def test_normalises_leaves_an_unimported_alias_call_unchanged(self):
        doc = followups41.folded(followups42.__doc__)
        self.assertTrue(followups47.normalises(doc))
        self.assertEqual(ast.dump(ast.parse('i(node, kinds)')),
                         ast.dump(followups42.Normalised().visit(ast.parse('i(node, kinds)'))))
        self.assertEqual(ast.dump(ast.parse('isinstance(node, kinds)')),
                         ast.dump(Wide().visit(ast.parse('i(node, kinds)'))))
        with mock.patch.object(followups42, 'Normalised', Wide):
            self.assertFalse(followups47.normalises(doc))
        self.assertIn('i(node, kinds)', inspect.getsource(followups47.normalises))

    def test_the_follow_ups_45_docstring_names_its_p10_180_changes(self):
        doc = followups41.folded(followups45.__doc__)
        for phrase in DOCSTRING45:
            with self.subTest(phrase=phrase):
                self.assertEqual(1, len(followups39.places(doc, phrase)))
                self.assertTrue(followups41.holds(doc, (phrase,)))
        for old, new in DOCSTRING45_SWAPS:
            with self.subTest(old=old, new=new):
                self.assertEqual(1, doc.count(old))
                self.assertFalse(followups41.holds(doc.replace(old, new), DOCSTRING45))

    def test_the_follow_ups_46_docstring_names_its_p10_180_changes(self):
        doc = followups41.folded(followups46.__doc__)
        for phrase in docstring46():
            with self.subTest(phrase=phrase):
                self.assertEqual(1, len(followups39.places(doc, phrase)))
                self.assertTrue(followups41.holds(doc, (phrase,)))
        for old, new in DOCSTRING46_SWAPS:
            with self.subTest(old=old, new=new):
                self.assertEqual(1, doc.count(old))
                self.assertFalse(followups41.holds(doc.replace(old, new), docstring46()))
        for checked in (followups46.CHECKED - 1, followups46.CHECKED + 1):
            with self.subTest(checked=checked):
                with mock.patch.object(followups46, 'CHECKED', checked):
                    self.assertFalse(followups41.holds(doc, docstring46()))

    def test_lengths_spells_every_longest_from_10_to_15(self):
        words = [followups46.length(longest) for longest in SPELT]
        self.assertEqual(['ten', 'eleven', 'twelve', 'thirteen', 'fourteen', 'fifteen'], words)
        for gap in SPELT:
            with self.subTest(gap=gap):
                with mock.patch.dict(followups46.LENGTHS):
                    del followups46.LENGTHS[gap]
                    with self.assertRaisesRegex(AssertionError, f'LENGTHS spells no {gap}:'):
                        followups46.length(gap)
        for longest in followups47.UNSPELT:
            with self.subTest(unspelt=longest):
                self.assertNotIn(longest, SPELT)
        # UNSPELT probes on both sides of SPELT.
        self.assertTrue(any(longest < SPELT[0] for longest in followups47.UNSPELT))
        self.assertTrue(any(longest > SPELT[-1] for longest in followups47.UNSPELT))

    def test_the_follow_ups_48_docstring_holds_its_key_phrases(self):
        doc = followups41.folded(__doc__)
        for phrase in DOCSTRING48:
            with self.subTest(phrase=phrase):
                self.assertEqual(1, len(followups39.places(doc, phrase)))
                self.assertTrue(followups41.holds(doc, (phrase,)))
        for old, new in DOCSTRING48_SWAPS:
            with self.subTest(old=old, new=new):
                self.assertEqual(1, doc.count(old))
                self.assertFalse(followups41.holds(doc.replace(old, new), DOCSTRING48))

    def test_the_p10_181_paragraph_holds_its_key_phrases_once(self):
        text = followups39.section()
        for phrase in notes():
            with self.subTest(phrase=phrase):
                self.assertEqual(1, len(followups39.places(text, phrase)))
                self.assertTrue(followups41.holds(text, (phrase,)))

    def test_the_p10_181_paragraph_fails_on_an_inverted_or_changed_number_text(self):
        text = followups39.section()
        for old, new in NOTES_SWAPS:
            with self.subTest(old=old, new=new):
                self.assertEqual(1, text.count(old))
                self.assertFalse(followups41.holds(text.replace(old, new), notes()))
        for checked in (followups46.CHECKED - 1, followups46.CHECKED + 1):
            with self.subTest(checked=checked):
                with mock.patch.object(followups46, 'CHECKED', checked):
                    self.assertFalse(followups41.holds(text, notes()))
        with mock.patch.object(followups45, 'SWAPS', followups45.SWAPS[1:]):
            self.assertFalse(followups41.holds(text, notes()))

    def test_every_line_of_follow_ups_48_wraps_at_120_columns(self):
        for name in ('test_ids_unit_followups48.py', 'test_ids_unit_followups47.py', 'test_ids_unit_followups46.py',
                     'test_ids_unit_followups45.py'):
            lines = (HERE / name).read_text(encoding='utf-8').splitlines()
            with self.subTest(file=name):
                self.assertEqual([], [index + 1 for index, line in enumerate(lines) if len(line) > COLUMNS])

    def test_the_real_tests_still_have_one_reader(self):
        here = (HERE / 'test_ids_unit_followups48.py').read_text(encoding='utf-8')
        self.assertFalse(followups13.reads_si_factor_source(here))
        self.assertEqual(['test_ids_unit_followups13.py'], followups13.si_factor_source_readers(HERE))

    def test_the_ids_section_of_the_ifc_notes_names_the_new_checks(self):
        text = followups39.section()
        for words in ('P10-181', 'tests/ifc/test_ids_unit_followups48.py'):
            with self.subTest(words=words):
                self.assertIn(words, text)


if __name__ == '__main__':
    unittest.main()
