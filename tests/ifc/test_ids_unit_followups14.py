"""IDS unit follow-ups 14 (P10-147), on stand-ins.

One test module alone reads the source of _si_factor: follow-ups 10 no longer reads the comment over its offset branch, and the
follow-ups 13 guard now finds any IDS test that reads that source, which a planted reader proves. An integer offset is sized
from its bit_length before it is converted, so 10**(10**6) is worded at once ('about 1e1000000'), never through str() or a full
Decimal; its first three digits are rounded exactly as before (tests/ifc/test_ids_unit_followups15.py fuzzes them against
the P10-147 code). A ConversionOffset of Fraction(0) is an offset of zero, as 0.0 is (until P10-147 it was refused as not zero).
Follow-ups 11 keeps no comment in its tests, and the _offset_words docstring no longer says an integer is written as the number
at any size."""
import inspect
import pathlib
import random
import tempfile
import time
import unittest
from fractions import Fraction

import ids_unit_helpers as helpers
import test_ids_partof as partof
import test_ids_unit_followups4 as followups4
import test_ids_unit_followups8 as followups8
import test_ids_unit_followups10 as followups10
import test_ids_unit_followups11 as followups11
import test_ids_unit_followups13 as followups13

FACTOR = followups4.FACTOR
FAHRENHEIT = followups8.FAHRENHEIT
RANKINE = followups8.RANKINE
HUGE = 10 ** (10 ** 6)
# A planted reader of the source of _si_factor, written so that this module's own text is no such reader.
PLANTED_READER = 'source = inspect.{}(self.ids.{})'.format('getsource', '_si_factor')


def leading_three(integer):
    """The oracle: 'about' an integer of more than 30 digits as its first three digits rounded half to even, from its digits."""
    digits = str(abs(integer))
    quotient, remainder = divmod(abs(integer), 10 ** (len(digits) - 3))
    half = 5 * 10 ** (len(digits) - 4)
    exponent = len(digits) - 1
    if remainder > half or (remainder == half and quotient % 2):
        quotient += 1
    if quotient == 1000:
        quotient, exponent = 100, exponent + 1
    mantissa = f'{quotient // 100}.{quotient % 100:02d}'.rstrip('0').rstrip('.')
    return f"about {'-' if integer < 0 else ''}{mantissa}e{exponent}"


class StandIns(followups4.TemperatureStandIns, partof.Reporting):
    """The rules of P10-147: they need no IfcOpenShell nor numpy, so they run everywhere; a failure is also a CI annotation."""

    refusals = followups10.StandIns.refusals
    rankine = followups13.StandIns.rankine
    absolute = followups13.StandIns.absolute

    def test_follow_ups_10_no_longer_reads_the_offset_branch_comment(self):
        self.assertFalse(hasattr(followups10.StandIns, 'test_the_offset_branch_comment_is_a_plain_sentence'))
        source = inspect.getsource(followups10)
        self.assertNotIn('_si_factor', source)

    def test_the_guard_finds_a_planted_reader_of_the_si_factor_source(self):
        """A planted test reading the source of _si_factor, by getsource or by the offset branch's `if`, is found; one reading
        another function's source is not; and among the real tests only follow-ups 13 reads it."""
        here = pathlib.Path(__file__).resolve().parent
        planted = {'test_ids_planted_getsource.py': f'def test():\n    {PLANTED_READER}\n',
                   'test_ids_planted_module.py': PLANTED_READER.replace('self.ids', 'ids_check') + '\n',
                   'test_ids_planted_if.py': f'IF = {followups13.OFFSET_IF!r}\n',
                   'test_ids_planted_other.py': 'source = inspect.getsource(self.ids._offset_words)\n',
                   'planted_not_a_test.py': PLANTED_READER + '\n'}
        with tempfile.TemporaryDirectory() as directory:
            for name, text in planted.items():
                (pathlib.Path(directory) / name).write_text(text, encoding='utf-8')
            self.assertEqual(['test_ids_planted_getsource.py', 'test_ids_planted_if.py', 'test_ids_planted_module.py'],
                             followups13.si_factor_source_readers(directory))
        self.assertFalse(followups13.reads_si_factor_source(pathlib.Path(__file__).read_text(encoding='utf-8')))
        self.assertEqual(['test_ids_unit_followups13.py'], followups13.si_factor_source_readers(here))

    def test_a_huge_integer_is_worded_in_under_a_second(self):
        """10**(10**6), a million and one digits, is 'about 1e1000000' in under 1 s, in the words and in each refusal."""
        for offset, number in ((HUGE, 'about 1e1000000'), (-HUGE, 'about -1e1000000'), (HUGE * 1235, 'about 1.24e1000003'),
                               (HUGE * 9995 + 1, 'about 1e1000004'), (HUGE - 1, 'about 1e1000000')):
            with self.subTest(number=number):
                start = time.perf_counter()
                self.assertEqual(number, self.ids._plain_number(offset))
                self.assertLess(time.perf_counter() - start, 1.0)
        start = time.perf_counter()
        self.assertEqual('about 1e1000000, not zero', self.ids._offset_words(HUGE))
        self.assertLess(time.perf_counter() - start, 1.0)
        for message in self.refusals(self.fahrenheit(entity=helpers.WITH_OFFSET, ConversionOffset=HUGE)):
            self.assertIn(followups10.refused_for(FAHRENHEIT, 'about 1e1000000, not zero'), message)

    def test_a_long_integer_keeps_its_first_three_digits_rounded_half_to_even(self):
        """From 31 digits up, at the 100-bit edge, on ties and on carries: the same words as the digits give."""
        rng = random.Random(147)
        cases = [2 ** 100, 2 ** 100 - 1, 2 ** 99, 10 ** 30, 10 ** 30 - 1, 10 ** 31, 1235 * 10 ** 40, 1225 * 10 ** 40,
                 1225 * 10 ** 40 + 1, 1245 * 10 ** 40 - 1, 9995 * 10 ** 40, 9994 * 10 ** 40, 99949 * 10 ** 300, 10 ** 4000 + 1]
        cases += [rng.randrange(10 ** (digits - 1), 10 ** digits) for digits in (31, 32, 40, 100, 1000, 4000) for _ in range(20)]
        cases += [-case for case in cases[:40]]
        for integer in cases:
            with self.subTest(digits=len(str(abs(integer))), negative=integer < 0):
                expected = leading_three(integer) if len(str(abs(integer))) > 30 else str(integer)
                self.assertEqual(expected, self.ids._plain_number(integer))

    def test_a_fraction_zero_offset_is_converted_like_zero(self):
        """Fraction(0), also Fraction(0, 7) and -Fraction(0): directly, over and under a unit of offset zero, as 0.0."""
        for offset in (Fraction(0), Fraction(0, 7), -Fraction(0)):
            for label, unit, scale in (('direct', self.rankine(offset), FACTOR),
                                       ('over 0.0', self.rankine(offset, self.rankine(0.0)), FACTOR * FACTOR),
                                       ('under 0.0', self.rankine(0.0, self.rankine(offset)), FACTOR * FACTOR)):
                with self.subTest(offset=repr(offset), unit=label):
                    self.assertTrue(self.ids._zero_offset(unit))
                    self.assertIsNone(self.ids._no_absolute_zero(unit))
                    self.assertEqual(scale, self.ids._si_factor(unit, helpers.TEMPERATURE_UNIT, 'KELVIN', 1, 'x'))
                    reference = self.absolute(self.rankine(0.0, self.rankine(0.0)) if label != 'direct' else self.rankine(0.0))
                    self.assertEqual(reference, self.absolute(unit))

    def test_a_non_zero_fraction_offset_stays_refused(self):
        for offset in (Fraction(-45967, 100), Fraction(1, 3), Fraction(5)):
            with self.subTest(offset=repr(offset)):
                self.assertFalse(self.ids._zero_offset(self.rankine(offset)))
                for message in self.refusals(self.rankine(offset)):
                    self.assertIn(f'{helpers.WITH_OFFSET} {RANKINE!r} cannot be converted to SI: its ConversionOffset is', message)
                    self.assertIn('not zero', message)

    def test_follow_ups_11_keeps_no_comment_in_its_tests(self):
        """The lone comment left in its test class, which pointed to follow-ups 13, is gone (the module keeps the one over its
        WORDED constant, which says what the rows hold)."""
        lines = inspect.getsource(followups11.StandIns).splitlines()
        self.assertEqual([], [line for line in lines if line.strip().startswith('#')])

    def test_the_offset_words_docstring_no_longer_writes_an_integer_as_the_number_at_any_size(self):
        doc = ' '.join(self.ids._offset_words.__doc__.split())
        self.assertNotIn('written as the number', doc)
        self.assertNotIn('finite at any size', doc)
        self.assertIn('shortened', doc)


if __name__ == '__main__':
    unittest.main()
