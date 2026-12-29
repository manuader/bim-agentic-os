"""IDS unit follow-ups 49 (P10-182), on stand-ins.

The follow-ups 48 limit-swap plants expect the explicit messages of follow-ups 47, never unittest's own texts, so a
pattern that only matches those fails (planted). The KEPT plant is a real swap that keeps the fact, so a swap that
changes nothing fails (planted). Follow-ups 46 CHECKED is the swap total less one, and the one-swap-short plant is
computed from the baseline, so a literal or a plant computed from the total fails (planted). The notes() filler of
follow-ups 48 is a key phrase with a swap, so a phrase no swap breaks fails (planted). normalises() also asks that a
`j(...)` call is left as it is, so a class that respells it fails (planted). The follow-ups 47 subject swaps are
checked after the rewording, so one the rewording removes fails (planted)."""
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
import test_ids_unit_followups48 as followups48

HERE = followups17.HERE
COLUMNS = 120
# What unittest says on its own for a failed assertFalse and a failed assertEqual(1, 0).
DEFAULTS = ('True is not false', '1 != 0')
# The follow-ups 48 test that plants limit swaps in the follow-ups 47 cut test.
PLANTING = 'test_the_follow_ups_47_cut_test_checks_the_limit_swaps_before_and_after_a_rewording'
# The loop of the follow-ups 48 planting test as it was before P10-182.
BEFORE = "for swaps, failure in ((KEPT, 'True is not false'), (REWORDED_AWAY, '1 != 0')):"
# The KEPT plant as it was before P10-182: a swap that changes nothing.
NO_OP = (('as i` is followed', 'as i` is followed'),)
# A swap absent from the IDS notes: with it the baseline is one below the swap total.
ABSENT = ('no such text in the IDS notes', 'nor this one')
# The swap that makes the follow-ups 48 notes() filler a key phrase, and the filler itself.
FILLER = 'normalises() also asks'
FILLER_SWAP = ('normalises() also asks', 'normalises() no longer asks')
# A subject swap whose old text the follow-ups 47 LIMIT_REWORDING removes, and one that keeps the fact.
SUBJECT_AWAY = (('an alias bound by assignment (`i', 'an alias bound by import (`i'),)
SUBJECT_KEPT = (('still taken for the builtin.', 'still taken for the builtin isinstance.'),)
# The P10-182 module docstring of follow-ups 49 and the facts of it turned around or given another number.
DOCSTRING49 = ('The follow-ups 48 limit-swap plants expect the explicit messages of follow-ups 47',
               "never unittest's own texts", 'so a pattern that only matches those fails',
               'The KEPT plant is a real swap that keeps the fact', 'so a swap that changes nothing fails',
               'Follow-ups 46 CHECKED is the swap total less one',
               'the one-swap-short plant is computed from the baseline',
               'so a literal or a plant computed from the total fails',
               'The notes() filler of follow-ups 48 is a key phrase with a swap', 'so a phrase no swap breaks fails',
               'normalises() also asks that a `j(...)` call is left as it is', 'so a class that respells it fails',
               'The follow-ups 47 subject swaps are checked after the rewording',
               'so one the rewording removes fails')
DOCSTRING49_SWAPS = (('The follow-ups 48 limit-swap', 'The follow-ups 47 limit-swap'),
                     ('explicit messages of follow-ups 47', 'explicit messages of follow-ups 46'),
                     ("never unittest's own", "or unittest's own"),
                     ('only matches those fails', 'only matches those passes'),
                     ('is a real swap', 'is a no-op swap'), ('keeps the fact', 'drops the fact'),
                     ('changes nothing fails', 'changes nothing passes'), ('total less one', 'total less two'),
                     ('computed from the baseline', 'computed from the total'),
                     ('from the total fails', 'from the total passes'),
                     ('is a key phrase with a swap', 'is a key phrase without a swap'),
                     ('no swap breaks fails', 'no swap breaks passes'), ('a `j(...)` call', 'a `k(...)` call'),
                     ('respells it fails', 'respells it passes'),
                     ('checked after the rewording', 'checked before the rewording'),
                     ('rewording removes fails', 'rewording removes passes'))
# The facts of the P10-182 paragraph turned around or given another number.
NOTES_SWAPS = (('Since P10-182 the follow-ups 48', 'Since P10-182 the follow-ups 47'),
               ('Since P10-182 the', 'Since P10-181 the'),
               ('explicit messages of follow-ups 47', 'explicit messages of follow-ups 46'),
               ("never unittest's own", "or unittest's own"), ('is a real swap', 'is a no-op swap'),
               ('that keeps the fact;', 'that drops the fact;'), ('total less one', 'total less two'),
               ('computed from the baseline', 'computed from the total'),
               ('is a key phrase with a swap', 'is a key phrase without a swap'),
               ('a `j(...)` call', 'a `k(...)` call'), ('is left as it is too', 'is respelt too'),
               ('checked after the rewording', 'checked before the rewording'),
               ('all planted in `tests/ifc/test_ids_unit_followups49.py`',
                'none planted in `tests/ifc/test_ids_unit_followups49.py`'))


def notes():
    """Key phrases of the P10-182 paragraph of the IDS notes, each carrying its fact."""
    return ('Since P10-182 the follow-ups 48 limit-swap plants',
            'expect the explicit messages of follow-ups 47', "never unittest's own texts",
            'the KEPT plant is a real swap that keeps the fact',
            f'follow-ups 46 CHECKED is the swap total less {followups45.spelt(total() - followups46.CHECKED)}',
            'the one-swap-short plant is computed from the baseline',
            'the notes() filler of follow-ups 48 is a key phrase with a swap',
            'normalises() checks that a `j(...)` call is left as it is too',
            'the follow-ups 47 subject swaps are checked after the rewording',
            'all planted in `tests/ifc/test_ids_unit_followups49.py`')


class WideJ(followups42.Normalised):
    """A Normalised that also respells a `j(...)` call with no import of it: what normalises() must refuse."""

    def __init__(self, spelt=({'isinstance', 'j'}, {'builtins'})):
        super().__init__(spelt)


def total():
    """How many swaps of follow-ups 45 the follow-ups 46 swap-after-rewording test may check."""
    return len(followups45.LATEST_SWAPS) + len(followups45.SWAPS)


def checked(text):
    """How many swaps of follow-ups 45 the follow-ups 46 swap-after-rewording test checks on `text`."""
    return sum(text.count(old) == 1 for old, _ in (*followups45.LATEST_SWAPS, *followups45.SWAPS))


def short_from_total(text):
    """The one-swap-short rewording of follow-ups 48 as it was before P10-182: computed from the swap total."""
    olds = [old for old, _ in (*followups45.LATEST_SWAPS, *followups45.SWAPS) if text.count(old) == 1]
    doubled = ' '.join(olds[:total() - followups46.CHECKED + 1])
    return olds[0], f'{olds[0]} {doubled}'


def derived(source):
    """Whether `source` assigns CHECKED from an expression rather than a bare number."""
    values = [node.value for node in ast.walk(ast.parse(source))
              if isinstance(node, ast.Assign) and any(getattr(target, 'id', None) == 'CHECKED'
                                                      for target in node.targets)]
    return len(values) == 1 and not isinstance(values[0], ast.Constant) and 'len(' in ast.unparse(values[0])


def unswapped(text, phrases, swaps):
    """The `phrases` held by `text` that no swap of `swaps` (its old text found once) breaks."""
    return [phrase for phrase in phrases
            if not any(text.count(old) == 1 and not followups41.holds(text.replace(old, new), (phrase,))
                       for old, new in swaps)]


def real_swaps(swaps, doc, reworded):
    """Whether each swap of `swaps` changes its text, is found once in `doc` and `reworded` and keeps the fact."""
    return all(old != new and all(text.count(old) == 1 and followups41.holds(text.replace(old, new),
                                                                             followups45.LIMITS)
                                  for text in (doc, reworded))
               for old, new in swaps)


def limits():
    """The folded docstring of builtin_isinstance, and it after the follow-ups 47 LIMIT_REWORDING."""
    doc = followups41.folded(followups42.builtin_isinstance.__doc__)
    return doc, doc.replace(*followups47.LIMIT_REWORDING)


def failure(module, name, swaps):
    """The AssertionError the follow-ups 47 cut test raises with `name` of `module` patched to `swaps`, as text."""
    with mock.patch.object(module, name, swaps):
        try:
            getattr(followups47.StandIns(followups48.CUT), followups48.CUT)()
        except AssertionError as error:
            return str(error)
    return ''


class StandIns(followups4.TemperatureStandIns, partof.Reporting):
    """The rules of P10-182: they need no IfcOpenShell nor numpy, so they run everywhere; a failure is also a CI
    annotation."""

    def test_the_follow_ups_48_patterns_are_the_explicit_messages_of_follow_ups_47(self):
        held = getattr(followups47, 'LIMIT_HELD', None)
        not_once = getattr(followups47, 'LIMIT_NOT_ONCE', None)
        self.assertIsNotNone(held, 'follow-ups 47 names no LIMIT_HELD message')
        self.assertIsNotNone(not_once, 'follow-ups 47 names no LIMIT_NOT_ONCE message')
        self.assertEqual([(followups48.KEPT, held), (followups48.REWORDED_AWAY, not_once)],
                         list(getattr(followups48, 'FAILURES', ())))
        for message in (held, not_once):
            with self.subTest(message=message):
                self.assertFalse(any(default in message for default in DEFAULTS))
        source = textwrap.dedent(inspect.getsource(getattr(followups48.StandIns, PLANTING)))
        for default in DEFAULTS:
            with self.subTest(default=default):
                self.assertNotIn(default, source)
        # The follow-ups 48 test as it was before P10-182 names unittest's own texts.
        self.assertTrue(all(f"'{default}'" in BEFORE for default in DEFAULTS))
        # Each plant fails on its own message and not on the other.
        plants = ((followups48.KEPT, held, not_once), (followups48.REWORDED_AWAY, not_once, held))
        for swaps, message, other in plants:
            with self.subTest(swaps=swaps):
                text = failure(followups45, 'LIMITS_SWAPS', swaps)
                self.assertRegex(text, re.escape(message))
                self.assertNotIn(other, text)

    def test_the_kept_plant_is_a_real_swap_that_keeps_the_fact(self):
        doc, reworded = limits()
        self.assertTrue(real_swaps(followups48.KEPT, doc, reworded))
        self.assertFalse(real_swaps(NO_OP, doc, reworded))
        self.assertFalse(real_swaps(followups48.REWORDED_AWAY, doc, reworded))

    def test_checked_is_derived_from_the_swap_total(self):
        self.assertEqual(total() - 1, followups46.CHECKED)
        self.assertTrue(derived(inspect.getsource(followups46)))
        self.assertFalse(derived(inspect.getsource(followups46).replace(
            'CHECKED = len(followups45.LATEST_SWAPS) + len(followups45.SWAPS) - 1', 'CHECKED = 28')))

    def test_the_one_swap_short_plant_is_computed_from_the_baseline(self):
        short = getattr(followups48, 'short', None)
        self.assertIsNotNone(short, 'follow-ups 48 names no short() plant')
        text = followups39.section()
        self.assertEqual(followups46.CHECKED - 1, checked(text.replace(*short(text))))
        # With a swap absent from the notes the baseline is one below the total: the plant still leaves one short,
        # while a plant computed from the total leaves two short.
        with mock.patch.object(followups45, 'SWAPS', (*followups45.SWAPS, ABSENT)):
            self.assertEqual(total() - 1, checked(text))
            self.assertEqual(followups46.CHECKED - 1, checked(text.replace(*short(text))))
            self.assertEqual(followups46.CHECKED - 2, checked(text.replace(*short_from_total(text))))

    def test_the_follow_ups_48_notes_filler_is_a_key_phrase_with_a_swap(self):
        text = followups39.section()
        self.assertNotIn(FILLER, followups48.notes())
        self.assertTrue(any(phrase.startswith(FILLER) for phrase in followups48.notes()))
        self.assertIn(FILLER_SWAP, followups48.NOTES_SWAPS)
        self.assertEqual([], unswapped(text, followups48.notes(), followups48.NOTES_SWAPS))
        others = tuple(swap for swap in followups48.NOTES_SWAPS if swap != FILLER_SWAP)
        self.assertEqual([FILLER], unswapped(text, (FILLER,), others))

    def test_normalises_leaves_a_second_unimported_alias_call_unchanged(self):
        doc = followups41.folded(followups42.__doc__)
        self.assertTrue(followups47.normalises(doc))
        self.assertEqual(ast.dump(ast.parse('j(node, kinds)')),
                         ast.dump(followups42.Normalised().visit(ast.parse('j(node, kinds)'))))
        self.assertEqual(ast.dump(ast.parse('isinstance(node, kinds)')),
                         ast.dump(WideJ().visit(ast.parse('j(node, kinds)'))))
        with mock.patch.object(followups42, 'Normalised', WideJ):
            self.assertFalse(followups47.normalises(doc))
        self.assertIn('j(node, kinds)', inspect.getsource(followups47.normalises))

    def test_the_follow_ups_47_subject_swaps_are_checked_after_the_rewording(self):
        doc, reworded = limits()
        (old, new), = SUBJECT_AWAY
        self.assertEqual((1, 0), (doc.count(old), reworded.count(old)))
        self.assertFalse(followups41.holds(doc.replace(old, new), followups45.LIMITS))
        for old, new in followups47.LIMIT_SUBJECTS:
            with self.subTest(old=old, new=new):
                self.assertEqual(1, reworded.count(old))
                self.assertFalse(followups41.holds(reworded.replace(old, new), followups45.LIMITS))
        not_once = getattr(followups47, 'LIMIT_NOT_ONCE', 'follow-ups 47 names no LIMIT_NOT_ONCE message')
        held = getattr(followups47, 'LIMIT_HELD', 'follow-ups 47 names no LIMIT_HELD message')
        # A subject swap the rewording removes fails on the reworded text only; one that keeps the fact fails as held.
        self.assertTrue(real_swaps(SUBJECT_KEPT, doc, reworded))
        for swaps, message in ((SUBJECT_AWAY, not_once), (SUBJECT_KEPT, held)):
            with self.subTest(swaps=swaps):
                text = failure(followups47, 'LIMIT_SUBJECTS', swaps)
                self.assertIn(message, text)
                self.assertIn(swaps[0][0], text)

    def test_the_follow_ups_49_docstring_holds_its_key_phrases(self):
        doc = followups41.folded(__doc__)
        for phrase in DOCSTRING49:
            with self.subTest(phrase=phrase):
                self.assertEqual(1, len(followups39.places(doc, phrase)))
                self.assertTrue(followups41.holds(doc, (phrase,)))
        for old, new in DOCSTRING49_SWAPS:
            with self.subTest(old=old, new=new):
                self.assertEqual(1, doc.count(old))
                self.assertFalse(followups41.holds(doc.replace(old, new), DOCSTRING49))

    def test_the_p10_182_paragraph_holds_its_key_phrases_once(self):
        text = followups39.section()
        for phrase in notes():
            with self.subTest(phrase=phrase):
                self.assertEqual(1, len(followups39.places(text, phrase)))
                self.assertTrue(followups41.holds(text, (phrase,)))

    def test_the_p10_182_paragraph_fails_on_an_inverted_or_changed_number_text(self):
        text = followups39.section()
        for old, new in NOTES_SWAPS:
            with self.subTest(old=old, new=new):
                self.assertEqual(1, text.count(old))
                self.assertFalse(followups41.holds(text.replace(old, new), notes()))
        self.assertEqual([], unswapped(text, notes(), NOTES_SWAPS))
        with mock.patch.object(followups46, 'CHECKED', followups46.CHECKED - 1):
            self.assertFalse(followups41.holds(text, notes()))

    def test_every_line_of_follow_ups_49_wraps_at_120_columns(self):
        for name in ('test_ids_unit_followups49.py', 'test_ids_unit_followups48.py', 'test_ids_unit_followups47.py',
                     'test_ids_unit_followups46.py'):
            lines = (HERE / name).read_text(encoding='utf-8').splitlines()
            with self.subTest(file=name):
                self.assertEqual([], [index + 1 for index, line in enumerate(lines) if len(line) > COLUMNS])

    def test_the_real_tests_still_have_one_reader(self):
        here = (HERE / 'test_ids_unit_followups49.py').read_text(encoding='utf-8')
        self.assertFalse(followups13.reads_si_factor_source(here))
        self.assertEqual(['test_ids_unit_followups13.py'], followups13.si_factor_source_readers(HERE))

    def test_the_ids_section_of_the_ifc_notes_names_the_new_checks(self):
        text = followups39.section()
        for words in ('P10-182', 'tests/ifc/test_ids_unit_followups49.py'):
            with self.subTest(words=words):
                self.assertIn(words, text)


if __name__ == '__main__':
    unittest.main()
