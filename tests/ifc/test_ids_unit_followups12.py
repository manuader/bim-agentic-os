"""IDS unit follow-ups 12 (P10-145), on stand-ins.

The refusal of a unit with a non-zero ConversionOffset words a numpy boolean, a numpy float that is infinite or not a number and
a Decimal Infinity or NaN as it words their Python counterparts (P10-144 worded the Python values), never as numpy or Decimal
write them (np.True_, np.float32(inf), Decimal('NaN')). numpy is not needed: stand-ins carry the module and class names numpy
gives its types, and real numpy values are checked too where numpy is installed. An integer too large for a float (10**400) is
written out, never an OverflowError. Results and codes are unchanged. Since P10-146 (follow-ups 13) a finite numpy or Decimal
offset is written as a plain number, a number of more than 30 digits is shortened, and the comment over the offset branch of
_si_factor, which this module pinned as one sentence naming the nesting, is pinned there only."""
import math
import unittest
from decimal import Decimal

import ids_unit_helpers as helpers
import test_ids_unit_followups4 as followups4
import test_ids_unit_followups8 as followups8
import test_ids_unit_followups10 as followups10

try:
    import numpy
except ImportError:  # not installed in every CI job, nor needed: the stand-ins below carry what the checker reads
    numpy = None

FAHRENHEIT = followups8.FAHRENHEIT
RANKINE = followups8.RANKINE


def numpy_type(name, base=object):
    """A stand-in class named as numpy names its scalar types, in the module numpy gives them."""
    return type(name, (base,), {'__module__': 'numpy'})


class _NumpyScalar:
    """A numpy scalar stand-in that compares by its value and writes itself as numpy 2 does (np.float32(inf), np.True_)."""

    def __init__(self, value, text):
        self.value, self.text = value, text

    def __eq__(self, other):
        return self.value == getattr(other, 'value', other)

    def __ne__(self, other):
        return self.value != getattr(other, 'value', other)

    def __gt__(self, other):
        return self.value > getattr(other, 'value', other)

    def __lt__(self, other):
        return self.value < getattr(other, 'value', other)

    __hash__ = None

    def __repr__(self):
        return self.text


NumpyBool = numpy_type('bool', _NumpyScalar)  # numpy 2 calls it numpy.bool
NumpyBool_ = numpy_type('bool_', _NumpyScalar)  # numpy 1 called it numpy.bool_
NumpyFloat32 = numpy_type('float32', _NumpyScalar)
NumpyLongdouble = numpy_type('longdouble', _NumpyScalar)


def stand_in_offsets():
    """Offsets of numpy and Decimal types, the words the refusal uses and what numpy or Decimal would have written."""
    inf, nan = float('inf'), float('nan')
    return ((NumpyBool(True, 'np.True_'), 'a boolean, not a number', r'np\.True_'),
            (NumpyBool(False, 'np.False_'), 'a boolean, not a number', r'np\.False_'),
            (NumpyBool_(True, 'True'), 'a boolean, not a number', r'\bTrue\b'),
            (NumpyFloat32(inf, 'np.float32(inf)'), 'infinite', r'\binf\b'),
            (NumpyFloat32(-inf, 'np.float32(-inf)'), 'minus infinite', r'\binf\b'),
            (NumpyFloat32(nan, 'np.float32(nan)'), 'not a number', r'\bnan\b'),
            (NumpyLongdouble(inf, 'np.longdouble(inf)'), 'infinite', r'\binf\b'),
            (NumpyLongdouble(nan, 'np.longdouble(nan)'), 'not a number', r'\bnan\b'),
            (Decimal('Infinity'), 'infinite', r'Decimal|Infinity'),
            (Decimal('-Infinity'), 'minus infinite', r'Decimal|Infinity'),
            (Decimal('NaN'), 'not a number', r'Decimal|NaN'),
            (Decimal('-NaN'), 'not a number', r'Decimal|NaN'),
            (Decimal('sNaN'), 'not a number', r'Decimal|NaN'))


def numpy_offsets():
    """The same offsets as real numpy values, where numpy is installed."""
    if numpy is None:
        return ()
    inf, nan = float('inf'), float('nan')
    return ((numpy.bool_(True), 'a boolean, not a number', r'\bTrue'),
            (numpy.bool_(False), 'a boolean, not a number', r'\bFalse'),
            (numpy.float32(inf), 'infinite', r'\binf\b'), (numpy.float32(-inf), 'minus infinite', r'\binf\b'),
            (numpy.float32(nan), 'not a number', r'\bnan\b'), (numpy.float16(inf), 'infinite', r'\binf\b'),
            (numpy.longdouble(nan), 'not a number', r'\bnan\b'), (numpy.float64(-inf), 'minus infinite', r'\binf\b'))


class StandIns(followups4.TemperatureStandIns, unittest.TestCase):
    """The wording of P10-145: it needs no IfcOpenShell nor numpy, so it runs everywhere."""

    refusals = followups10.StandIns.refusals

    def test_a_numpy_or_decimal_offset_is_worded_as_its_python_counterpart(self):
        """Directly or as the factor's unit of a unit of offset zero: the refusal names the unit refused and words the offset."""
        for offset, what, raw in stand_in_offsets() + numpy_offsets():
            inner = self.fahrenheit(entity=helpers.WITH_OFFSET, ConversionOffset=offset)
            nested = self.fahrenheit(inner, entity=helpers.WITH_OFFSET, name=RANKINE, ConversionOffset=0.0)
            for depth, unit in (('direct', inner), ('nested', nested)):
                for message in self.refusals(unit):
                    with self.subTest(offset=repr(offset), type=type(offset).__name__, depth=depth):
                        self.assertIn('without offset', message)
                        self.assertIn(followups10.refused_for(FAHRENHEIT, what), message)
                        self.assertNotRegex(message, raw)
                        self.assertNotIn('np.', message)
                        self.assertNotIn(helpers.NO_OFFSET, message)
                        self.assertNotIn(RANKINE, message)

    def test_the_words_of_each_numpy_or_decimal_offset(self):
        for offset, words, _ in stand_in_offsets() + numpy_offsets():
            with self.subTest(offset=repr(offset), type=type(offset).__name__):
                self.assertEqual(words, self.ids._offset_words(offset))

    def test_the_stand_ins_carry_the_names_numpy_gives(self):
        """The stand-ins are what the checker reads of a numpy scalar: its class name in the module numpy."""
        for cls, name in ((NumpyBool, 'bool'), (NumpyBool_, 'bool_'), (NumpyFloat32, 'float32'), (NumpyLongdouble, 'longdouble')):
            with self.subTest(name=name):
                self.assertEqual(('numpy', name), (cls.__module__, cls.__name__))
        if numpy is not None:
            for value in (numpy.bool_(True), numpy.float32(1.0), numpy.longdouble(1.0)):
                self.assertEqual('numpy', type(value).__module__)

    def test_a_finite_decimal_or_numpy_offset_too_large_for_a_float_is_not_infinite(self):
        """Decimal('1e400') and a longdouble beyond a float's range are finite: written as plain numbers (P10-146 flipped the
        repr this pinned), never 'infinite'."""
        for offset in (Decimal('1e400'), Decimal('-1e400'), NumpyLongdouble(10 ** 400, 'np.longdouble(1e+400)')):
            with self.subTest(offset=repr(offset)):
                self.assertEqual(f'{offset}, not zero', self.ids._offset_words(offset))
                self.assertNotIn('infinite', self.ids._offset_words(offset))

    def test_an_integer_too_large_for_a_float_is_written_as_the_number(self):
        """10**400 overflows a float: _offset_words writes it, never raising OverflowError, and the refusal says it, shortened
        to 'about 1e400' since P10-146 (this pinned all 401 digits until then)."""
        for offset, number in ((10 ** 400, 'about 1e400'), (-10 ** 400, 'about -1e400')):
            with self.subTest(sign=1 if offset > 0 else -1):
                with self.assertRaises(OverflowError):
                    math.isnan(offset)
                self.assertEqual(f'{number}, not zero', self.ids._offset_words(offset))
                for message in self.refusals(self.fahrenheit(entity=helpers.WITH_OFFSET, ConversionOffset=offset)):
                    self.assertIn(followups10.refused_for(FAHRENHEIT, f'{number}, not zero'), message)

    def test_python_values_keep_their_words(self):
        """The words of P10-143 and P10-144 are unchanged."""
        cases = ((None, 'missing'), (float('nan'), 'not a number'), (float('inf'), 'infinite'), (float('-inf'), 'minus infinite'),
                 (True, 'a boolean, not a number'), (False, 'a boolean, not a number'), ('x', 'a text, not a number'),
                 (-459.67, '-459.67, not zero'), (1, '1, not zero'), (2.5, '2.5, not zero'))
        for offset, words in cases:
            with self.subTest(offset=repr(offset)):
                self.assertEqual(words, self.ids._offset_words(offset))


if __name__ == '__main__':
    unittest.main()
