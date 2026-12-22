"""IDS unit follow-ups 11 (P10-144), on stand-ins.

The comment over the offset branch of _si_factor is one plain sentence. The refusal of a unit with a non-zero ConversionOffset
words an infinite offset, a boolean and a text the way a reader says them, never as Python writes them (inf, True, a quoted
value); a finite number is still written as the number, and results and codes are unchanged (P10-143 worded a missing offset and
one that is not a number). The follow-ups 6 test that loops over NaN and None points to follow-ups 10 for their wording, and
follow-ups 10 pins a numeric offset nested under a unit of offset zero beside the direct one."""
import inspect
import unittest

import ids_unit_helpers as helpers
import test_ids_unit_followups4 as followups4
import test_ids_unit_followups6 as followups6
import test_ids_unit_followups8 as followups8
import test_ids_unit_followups10 as followups10

FAHRENHEIT = followups8.FAHRENHEIT
RANKINE = followups8.RANKINE
# The comment over the offset branch of _si_factor, as one plain sentence (P10-144).
OFFSET_COMMENT = ("The refusal names this unit, even when the project's unit is only given in it (P10-142), and says its offset "
                  "in words when it is missing, not a number, infinite, a boolean or a text (P10-143, P10-144).")
# Offsets a reader would not write as Python does, the words the refusal uses and what Python would have written.
WORDED = ((float('inf'), 'infinite', r'\binf\b'),
          (float('-inf'), 'minus infinite', r'\binf\b'),
          (True, 'a boolean, not a number', r'\bTrue\b'),
          (False, 'a boolean, not a number', r'\bFalse\b'),
          ('-459.67', 'a text, not a number', r"'-459\.67'"))


class StandIns(followups4.TemperatureStandIns, unittest.TestCase):
    """The wording and the test layout of P10-144: they need no IfcOpenShell, so they run everywhere."""

    refusals = followups10.StandIns.refusals

    def test_the_offset_branch_comment_is_one_plain_sentence(self):
        """The comment lines between the offset branch's `if` and its `raise`, joined, are exactly the one sentence."""
        source = inspect.getsource(self.ids._si_factor)
        lines = [line.strip() for line in source.splitlines()]
        start = lines.index("if unit.is_a('IfcConversionBasedUnitWithOffset') and not _zero_offset(unit):") + 1
        end = next(index for index in range(start, len(lines)) if lines[index].startswith('raise '))
        self.assertTrue(all(line.startswith('# ') for line in lines[start:end]), lines[start:end])
        self.assertEqual(OFFSET_COMMENT, ' '.join(line[2:] for line in lines[start:end]))
        self.assertEqual(1, OFFSET_COMMENT.count('. ') + OFFSET_COMMENT.count('; ') + 1)
        self.assertNotIn("the factor's unit of the project's unit", ' '.join(source.split()))
        self.assertNotIn("the factor's unit of the project", ' '.join(source.split()))

    def test_an_infinite_boolean_or_text_offset_is_worded_readably(self):
        """Directly or as the factor's unit of a unit of offset zero: the refusal names the unit refused and words the offset."""
        for offset, what, raw in WORDED:
            inner = self.fahrenheit(entity=helpers.WITH_OFFSET, ConversionOffset=offset)
            nested = self.fahrenheit(inner, entity=helpers.WITH_OFFSET, name=RANKINE, ConversionOffset=0.0)
            for depth, unit in (('direct', inner), ('nested', nested)):
                for message in self.refusals(unit):
                    with self.subTest(offset=repr(offset), depth=depth):
                        self.assertIn('without offset', message)
                        self.assertIn(followups10.refused_for(FAHRENHEIT, what), message)
                        self.assertNotRegex(message, raw)
                        self.assertNotIn(helpers.NO_OFFSET, message)
                        self.assertNotIn(RANKINE, message)

    def test_the_words_of_each_offset(self):
        cases = ((None, 'missing'), (float('nan'), 'not a number'), (float('inf'), 'infinite'), (float('-inf'), 'minus infinite'),
                 (True, 'a boolean, not a number'), (False, 'a boolean, not a number'), ('x', 'a text, not a number'),
                 ('', 'a text, not a number'), (-459.67, '-459.67, not zero'), (1, '1, not zero'), (2.5, '2.5, not zero'))
        for offset, words in cases:
            with self.subTest(offset=repr(offset)):
                self.assertEqual(words, self.ids._offset_words(offset))

    def test_the_follow_ups_6_loop_over_nan_and_none_points_to_follow_ups_10(self):
        test = followups6.StandIns.test_an_absolute_temperature_in_a_unit_with_another_offset_is_refused_for_it
        doc = ' '.join(test.__doc__.split())
        self.assertIn("float('nan')", inspect.getsource(test))
        self.assertIn('follow-ups 10', doc)

    def test_follow_ups_10_pins_a_nested_numeric_offset_beside_the_direct_one(self):
        source = inspect.getsource(followups10.StandIns.test_a_numeric_offset_is_still_written_as_the_number)
        self.assertIn("'nested'", source)
        self.assertIn("'direct'", source)
        self.assertIn('ConversionOffset=0.0', source)


if __name__ == '__main__':
    unittest.main()
