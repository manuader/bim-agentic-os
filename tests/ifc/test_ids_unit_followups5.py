"""IDS unit follow-ups 5 (P10-138), on models authored with IfcOpenShell and on stand-ins.

An IfcConversionBasedUnitWithOffset whose ConversionOffset is zero is the same unit as a plain IfcConversionBasedUnit: it is
converted by its factor (a foot of zero offset, a temperature difference in degrees Fahrenheit of zero offset), while any
other offset is still refused and an absolute temperature in it still refused for want of a start from absolute zero. The
expected literals of values in degrees Fahrenheit are the stored value times the factor read back from the file, as the
checker computes them, not 5/9 computed here."""
import json
import unittest

import test_ids as base
import test_ids_base_units as base_units
import test_ids_conversion_units as conversions
import test_ids_quantities as quantities
import test_ids_unit_followups3 as followups3
import test_ids_unit_followups4 as followups4
import test_ids_unit_scope as scope

TEMPERATURE_UNIT = scope.TEMPERATURE_UNIT
TEMPERATURE = followups4.TEMPERATURE
LOAD = followups3.LOAD
FACTOR = followups4.FACTOR
SCHEMAS_WITH_OFFSET = ('IFC4', 'IFC4X3')  # IFC2X3 has no IfcConversionBasedUnitWithOffset


def fahrenheit_zero_offset(a):
    """5/9 K written as a unit with an offset of zero."""
    return conversions.conversion(a, TEMPERATURE_UNIT, 'DEGREE FAHRENHEIT', FACTOR, a.unit(TEMPERATURE_UNIT, 'KELVIN'),
                                  dimensions=(0, 0, 0, 0, 1, 0, 0), measure=TEMPERATURE, entity='IfcConversionBasedUnitWithOffset',
                                  ConversionOffset=0.0)


def foot_zero_offset(a):
    return conversions.conversion(a, 'LENGTHUNIT', 'FOOT', 0.3048, conversions.si(a, 'LENGTHUNIT'), entity='IfcConversionBasedUnitWithOffset',
                                  ConversionOffset=0.0)


class ZeroOffsets(conversions.Case):
    def test_a_unit_with_an_offset_of_zero_is_converted_by_its_factor(self):
        """A foot of zero offset as the own unit of a length (3 compared as 0.9144, never 3) and degrees Fahrenheit of zero offset
        as the project temperature unit (DeltaTConstant 20 compared as 20 times the factor read back, never 20); an absolute
        temperature of the same project stays refused for want of a start from absolute zero."""
        for schema in SCHEMAS_WITH_OFFSET:
            def fill(a):
                scope.plain_si(a)
                base_units.replace(a, TEMPERATURE_UNIT, fahrenheit_zero_offset(a))
                a.file.create_entity(LOAD, Name='load', DeltaTConstant=20.0)
                a.wall('w', a.props(a.single('IfcLengthMeasure', 3.0, foot_zero_offset(a), 'length'),
                                    a.single(TEMPERATURE, 68.0, None, 'temperature')))
            model = self.author('zero-offset', fill, schema)
            with self.subTest(schema=schema, value='length'):
                self.assertCompared(model, 'length', '0.9144', '3')
            with self.subTest(schema=schema, value='DeltaTConstant'):
                literal = repr(20.0 * scope.read_back_factor(model))
                self.assertValue(model, LOAD.upper(), 'load', 'DeltaTConstant', literal)
                self.assertValue(model, LOAD.upper(), 'load', 'DeltaTConstant', '20', found=False)
            with self.subTest(schema=schema, value='temperature'):
                for literal in ('68', '37.77777777777778', '293.15'):
                    self.assertUnitRefused(model, 'temperature', literal)
                report = self.report(*model[:2], *quantities.QuantityCase.usages(self, 'IFCWALL', 'temperature', '293.15', None, 'P')['required'])
                self.assertIn('gives no offset from absolute zero', (report['error'] or {}).get('message', ''), json.dumps(report))


class StandIns(unittest.TestCase):
    """The rules of P10-138 on stand-ins for project units: they need no IfcOpenShell, so they run everywhere."""

    def setUp(self):
        self.ids = base.load('bim_ids_check', base.CHECKER)
        self.si = scope.SharedAsStoredRule.si
        self.followups4 = followups4.StandIns()
        self.followups4.ids, self.followups4.si = self.ids, self.si

    def foot(self, offset):
        exponents = conversions._Entity('IfcDimensionalExponents', LengthExponent=1, MassExponent=0, TimeExponent=0, ElectricCurrentExponent=0,
                                        ThermodynamicTemperatureExponent=0, AmountOfSubstanceExponent=0, LuminousIntensityExponent=0)
        factor = conversions._Entity('IfcMeasureWithUnit', ValueComponent=conversions._Entity('IfcRatioMeasure', wrappedValue=0.3048),
                                     UnitComponent=self.si('LENGTHUNIT', 'METRE'))
        return conversions._Entity('IfcConversionBasedUnitWithOffset', ('IfcConversionBasedUnit', 'IfcNamedUnit'), UnitType='LENGTHUNIT',
                                   Name='FOOT', Dimensions=exponents, ConversionFactor=factor, ConversionOffset=offset)

    def refusal(self, read):
        with self.assertRaises(self.ids.IdsError) as caught:
            read()
        self.assertEqual('IFC_UNSUPPORTED_UNIT', caught.exception.code)
        return caught.exception.message

    def test_an_offset_of_zero_is_converted_by_the_factor(self):
        self.assertEqual(0.3048, self.ids._si_factor(self.foot(0.0), 'LENGTHUNIT', 'METRE', 1, 'x'))
        self.assertEqual(0.3048, self.ids._si_factor(self.foot(0), 'LENGTHUNIT', 'METRE', 1, 'x'))
        units = self.followups4.units(self.followups4.fahrenheit(entity='IfcConversionBasedUnitWithOffset', ConversionOffset=0.0))
        for name in self.ids._DELTA_T + self.ids._DELTA_T_IFC2X3:
            with self.subTest(attribute=name):
                self.assertEqual(20.0 * FACTOR, self.followups4.delta(units, 20.0, name=name))
        message = self.refusal(lambda: units.property_value(conversions._Entity(TEMPERATURE, wrappedValue=68.0), 'x'))
        self.assertIn('gives no offset from absolute zero', message)

    def test_any_other_offset_is_refused(self):
        for offset in (-459.67, 1.0, -0.0001, float('nan'), None):
            with self.subTest(offset=offset):
                message = self.refusal(lambda: self.ids._si_factor(self.foot(offset), 'LENGTHUNIT', 'METRE', 1, 'x'))
                self.assertIn('without offset', message)
                units = self.followups4.units(self.followups4.fahrenheit(entity='IfcConversionBasedUnitWithOffset', ConversionOffset=offset))
                self.assertIn('without offset', self.refusal(lambda: self.followups4.delta(units, 20.0)))


if __name__ == '__main__':
    unittest.main()
