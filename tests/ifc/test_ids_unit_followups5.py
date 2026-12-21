"""IDS unit follow-ups 5 (P10-138), on models authored with IfcOpenShell and on stand-ins.

An IfcConversionBasedUnitWithOffset whose ConversionOffset is zero is the same unit as a plain IfcConversionBasedUnit: it is
converted by its factor (a foot of zero offset, a temperature difference in 5/9 K of zero offset), while any other offset is
still refused. An absolute temperature in such a unit over the kelvin counts from absolute zero (degrees Rankine) and is
converted by its factor too (P10-139, see test_ids_unit_followups6): the offset, not the unit's name, decides how it is read,
so the 5/9 K of zero offset here is named DEGREE RANKINE, what it is (P10-140). The expected literals of values in 5/9 K are
the stored value times the factor read back from the file, as the checker computes them, not 5/9 computed here."""
import unittest

import test_ids_base_units as base_units
import test_ids_conversion_units as conversions
import test_ids_unit_followups3 as followups3
import test_ids_unit_followups4 as followups4
import test_ids_unit_scope as scope

TEMPERATURE_UNIT = scope.TEMPERATURE_UNIT
TEMPERATURE = followups4.TEMPERATURE
LOAD = followups3.LOAD
FACTOR = followups4.FACTOR
SCHEMAS_WITH_OFFSET = ('IFC4', 'IFC4X3')  # IFC2X3 has no IfcConversionBasedUnitWithOffset


RANKINE = 'DEGREE RANKINE'


def rankine_zero_offset(a):
    """5/9 K written as a unit with an offset of zero: degrees Rankine, which count from absolute zero (P10-140: it was named
    DEGREE FAHRENHEIT, whose zero is not absolute zero; the checker reads the offset, never the name)."""
    return conversions.conversion(a, TEMPERATURE_UNIT, RANKINE, FACTOR, a.unit(TEMPERATURE_UNIT, 'KELVIN'),
                                  dimensions=(0, 0, 0, 0, 1, 0, 0), measure=TEMPERATURE, entity='IfcConversionBasedUnitWithOffset',
                                  ConversionOffset=0.0)


def foot_zero_offset(a):
    return conversions.conversion(a, 'LENGTHUNIT', 'FOOT', 0.3048, conversions.si(a, 'LENGTHUNIT'), entity='IfcConversionBasedUnitWithOffset',
                                  ConversionOffset=0.0)


class ZeroOffsets(conversions.Case):
    def test_a_unit_with_an_offset_of_zero_is_converted_by_its_factor(self):
        """A foot of zero offset as the own unit of a length (3 compared as 0.9144, never 3) and 5/9 K of zero offset as the
        project temperature unit (DeltaTConstant 20 compared as 20 times the factor read back, never 20); an absolute temperature
        of the same project counts from absolute zero, so 68 is 68 times the factor read back too, never 68 nor 293.15 (P10-139:
        it was refused before)."""
        for schema in SCHEMAS_WITH_OFFSET:
            def fill(a):
                scope.plain_si(a)
                base_units.replace(a, TEMPERATURE_UNIT, rankine_zero_offset(a))
                a.file.create_entity(LOAD, Name='load', DeltaTConstant=20.0)
                a.wall('w', a.props(a.single('IfcLengthMeasure', 3.0, foot_zero_offset(a), 'length'),
                                    a.single(TEMPERATURE, 68.0, None, 'temperature')))
            model = self.author('zero-offset', fill, schema)
            with self.subTest(schema=schema, value='length'):
                self.assertCompared(model, 'length', '0.9144', '3')
            with self.subTest(schema=schema, value='DeltaTConstant'):
                literal = repr(20.0 * scope.read_back_factor(model, RANKINE))
                self.assertValue(model, LOAD.upper(), 'load', 'DeltaTConstant', literal)
                self.assertValue(model, LOAD.upper(), 'load', 'DeltaTConstant', '20', found=False)
            with self.subTest(schema=schema, value='temperature'):
                for wrong in ('68', '293.15'):
                    self.assertCompared(model, 'temperature', repr(68.0 * scope.read_back_factor(model, RANKINE)), wrong)


class StandIns(followups4.TemperatureStandIns, unittest.TestCase):
    """The rules of P10-138 on stand-ins for project units: they need no IfcOpenShell, so they run everywhere."""

    def foot(self, offset):
        exponents = conversions._Entity('IfcDimensionalExponents', LengthExponent=1, MassExponent=0, TimeExponent=0, ElectricCurrentExponent=0,
                                        ThermodynamicTemperatureExponent=0, AmountOfSubstanceExponent=0, LuminousIntensityExponent=0)
        factor = conversions._Entity('IfcMeasureWithUnit', ValueComponent=conversions._Entity('IfcRatioMeasure', wrappedValue=0.3048),
                                     UnitComponent=self.si('LENGTHUNIT', 'METRE'))
        return conversions._Entity('IfcConversionBasedUnitWithOffset', ('IfcConversionBasedUnit', 'IfcNamedUnit'), UnitType='LENGTHUNIT',
                                   Name='FOOT', Dimensions=exponents, ConversionFactor=factor, ConversionOffset=offset)

    def test_an_offset_of_zero_is_converted_by_the_factor(self):
        self.assertEqual(0.3048, self.ids._si_factor(self.foot(0.0), 'LENGTHUNIT', 'METRE', 1, 'x'))
        self.assertEqual(0.3048, self.ids._si_factor(self.foot(0), 'LENGTHUNIT', 'METRE', 1, 'x'))
        units = self.units(self.fahrenheit(entity='IfcConversionBasedUnitWithOffset', name=RANKINE, ConversionOffset=0.0))
        for name in self.ids._DELTA_T + self.ids._DELTA_T_IFC2X3:
            with self.subTest(attribute=name):
                self.assertEqual(20.0 * FACTOR, self.delta(units, 20.0, name=name))
        # An absolute temperature in it counts from absolute zero: converted too since P10-139 (test_ids_unit_followups6).
        self.assertEqual(68.0 * FACTOR, units.property_value(conversions._Entity(TEMPERATURE, wrappedValue=68.0), 'x'))

    def test_any_other_offset_is_refused(self):
        for offset in (-459.67, 1.0, -0.0001, float('nan'), None):
            with self.subTest(offset=offset):
                message = self.refusal(lambda: self.ids._si_factor(self.foot(offset), 'LENGTHUNIT', 'METRE', 1, 'x'))
                self.assertIn('without offset', message)
                units = self.units(self.fahrenheit(entity='IfcConversionBasedUnitWithOffset', ConversionOffset=offset))
                self.assertIn('without offset', self.refusal(lambda: self.delta(units, 20.0)))


if __name__ == '__main__':
    unittest.main()
