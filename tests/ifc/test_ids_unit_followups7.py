"""IDS unit follow-ups 7 (P10-140), on models authored with IfcOpenShell and on stand-ins.

The offset, not the unit's name, decides how an absolute temperature is read (test_ids_unit_followups5 names its 5/9 K of zero
offset DEGREE RANKINE for that reason). An IfcConversionBasedUnitWithOffset of offset zero whose factor is given in an
IfcDerivedUnit or an IfcMonetaryUnit is refused because of that unit's type, never said to give no offset from absolute zero.
An absolute temperature in degrees Rankine over a millikelvin, or over another unit of offset zero, is pinned on authored IFC4
and IFC4X3 files, not only on stand-ins (P10-139 pinned them on stand-ins alone)."""
import json
import unittest

import test_ids_base_units as base_units
import test_ids_conversion_units as conversions
import test_ids_quantities as quantities
import test_ids_unit_followups4 as followups4
import test_ids_unit_scope as scope

TEMPERATURE_UNIT = scope.TEMPERATURE_UNIT
TEMPERATURE = followups4.TEMPERATURE
FACTOR = followups4.FACTOR
SCHEMAS_WITH_OFFSET = ('IFC4', 'IFC4X3')  # IFC2X3 has no IfcConversionBasedUnitWithOffset
WITH_OFFSET = 'IfcConversionBasedUnitWithOffset'
NO_OFFSET = 'gives no offset from absolute zero'
RANKINE = 'DEGREE RANKINE'
DOUBLE = 'DOUBLE KELVIN'
GRADIENT = 'TEMPERATUREGRADIENTUNIT'
DERIVED_REASON = f'{TEMPERATURE_UNIT} IfcDerivedUnit cannot be converted to SI: its unit type is {GRADIENT}'
MONETARY_REASON = f'{TEMPERATURE_UNIT} IfcMonetaryUnit cannot be converted to SI: it has no unit type'


def zero_offset(a, name, value, component):
    """A temperature unit worth `value` `component`, written with an offset of zero."""
    return conversions.conversion(a, TEMPERATURE_UNIT, name, value, component, dimensions=(0, 0, 0, 0, 1, 0, 0), measure=TEMPERATURE,
                                  entity=WITH_OFFSET, ConversionOffset=0.0)


def rankine_over_millikelvin(a):
    """5/9 mK of offset zero: counts from absolute zero, as a millikelvin does."""
    return zero_offset(a, RANKINE, FACTOR, a.unit(TEMPERATURE_UNIT, 'KELVIN', 'MILLI'))


def rankine_over_double_kelvin(a):
    """5/9 of 2 K, both units of offset zero: nested, still from absolute zero."""
    return zero_offset(a, RANKINE, FACTOR, zero_offset(a, DOUBLE, 2.0, a.unit(TEMPERATURE_UNIT, 'KELVIN')))


def derived_gradient(a):
    """A kelvin per metre: an IfcDerivedUnit, of the unit type TEMPERATUREGRADIENTUNIT."""
    return a.file.create_entity('IfcDerivedUnit', UnitType=GRADIENT, Elements=[
        a.file.create_entity('IfcDerivedUnitElement', Unit=a.unit(TEMPERATURE_UNIT, 'KELVIN'), Exponent=1),
        a.file.create_entity('IfcDerivedUnitElement', Unit=a.unit('LENGTHUNIT', 'METRE'), Exponent=-1)])


def rankine_over_derived(a):
    return zero_offset(a, RANKINE, FACTOR, derived_gradient(a))


def rankine_over_euro(a):
    return zero_offset(a, RANKINE, FACTOR, a.file.create_entity('IfcMonetaryUnit', Currency='EUR'))


class AuthoredTemperatures(conversions.Case):
    def author_temperature(self, label, unit, schema):
        def fill(a):
            scope.plain_si(a)
            base_units.replace(a, TEMPERATURE_UNIT, unit(a))
            a.wall('w', a.props(a.single(TEMPERATURE, 20.0, None, 'temperature')))
            a.file.create_entity(followups4.LOAD, Name='load', DeltaTConstant=20.0)
        return self.author(label, fill, schema)

    def message(self, model, literal):
        report = self.report(*model[:2], *quantities.QuantityCase.usages(self, 'IFCWALL', 'temperature', literal, None, 'P')['required'])
        return (report['error'] or {}).get('message', ''), json.dumps(report)

    def test_an_absolute_temperature_in_degrees_rankine_over_a_millikelvin_is_converted(self):
        """20 is 20 times the factor read back times 0.001 kelvin: never 20, 20 times the factor (as if over the kelvin) nor 293.15."""
        for schema in SCHEMAS_WITH_OFFSET:
            model = self.author_temperature('rankine-mk', rankine_over_millikelvin, schema)
            with self.subTest(schema=schema):
                factor = scope.read_back_factor(model, RANKINE)
                for wrong in ('20', repr(20.0 * factor), '293.15'):
                    self.assertCompared(model, 'temperature', repr(20.0 * (factor * 0.001)), wrong)

    def test_an_absolute_temperature_in_a_nested_unit_of_zero_offset_is_converted(self):
        """5/9 of a 2 K unit, both of offset zero: 20 is 20 times both factors read back, never 20, 20 times the outer factor alone,
        nor 293.15; DeltaTConstant 20 of the same project the same."""
        for schema in SCHEMAS_WITH_OFFSET:
            model = self.author_temperature('rankine-nested', rankine_over_double_kelvin, schema)
            with self.subTest(schema=schema):
                outer = scope.read_back_factor(model, RANKINE)
                literal = repr(20.0 * (outer * (scope.read_back_factor(model, DOUBLE) * 1.0)))
                for wrong in ('20', repr(20.0 * outer), '293.15'):
                    self.assertCompared(model, 'temperature', literal, wrong)
                self.assertValue(model, followups4.LOAD.upper(), 'load', 'DeltaTConstant', literal)
                self.assertValue(model, followups4.LOAD.upper(), 'load', 'DeltaTConstant', repr(20.0 * outer), found=False)

    def test_a_unit_of_zero_offset_over_a_derived_or_monetary_unit_is_refused_for_its_unit_type(self):
        for label, unit, reason in [('derived', rankine_over_derived, DERIVED_REASON), ('monetary', rankine_over_euro, MONETARY_REASON)]:
            for schema in SCHEMAS_WITH_OFFSET:
                model = self.author_temperature(f'rankine-{label}', unit, schema)
                with self.subTest(schema=schema, component=label):
                    for literal in ('20', repr(20 * FACTOR)):
                        self.assertUnitRefused(model, 'temperature', literal)
                    message, report = self.message(model, '20')
                    self.assertIn(reason, message, report)
                    self.assertNotIn(NO_OFFSET, message, report)


class StandIns(followups4.TemperatureStandIns, unittest.TestCase):
    """The rules of P10-140 on stand-ins for project units: they need no IfcOpenShell, so they run everywhere."""

    def rankine(self, component=None):
        return self.fahrenheit(component, entity=WITH_OFFSET, name=RANKINE, ConversionOffset=0.0)

    def gradient(self):
        kelvin = conversions._Entity('IfcDerivedUnitElement', Unit=self.si(TEMPERATURE_UNIT, 'KELVIN'), Exponent=1)
        per_metre = conversions._Entity('IfcDerivedUnitElement', Unit=self.si('LENGTHUNIT', 'METRE'), Exponent=-1)
        return conversions._Entity('IfcDerivedUnit', UnitType=GRADIENT, Elements=[kelvin, per_metre])

    def euro(self):
        return conversions._Entity('IfcMonetaryUnit', Currency='EUR')

    def refusals(self, unit, difference=True):
        """The refusals of an absolute temperature (a property, an attribute) and, with `difference`, of a temperature difference
        in the project unit `unit`."""
        units = self.units(unit)
        absolute = (self.refusal(lambda: units.property_value(conversions._Entity(TEMPERATURE, wrappedValue=20.0), 'x')),
                    self.refusal(lambda: self.delta(units, 20.0, entity='IfcLightSourceGoniometric', name='ColourTemperature')))
        return absolute + ((self.refusal(lambda: self.delta(units, 20.0)),) if difference else ())

    def test_a_unit_of_zero_offset_over_a_derived_or_monetary_unit_is_refused_for_its_unit_type(self):
        """Directly, or through another unit of offset zero: the same reason for an absolute temperature and for a difference."""
        for label, component, reason in [('derived', self.gradient(), DERIVED_REASON), ('monetary', self.euro(), MONETARY_REASON)]:
            for depth, unit in [('direct', self.rankine(component)), ('nested', self.rankine(self.rankine(component)))]:
                for message in self.refusals(unit):
                    with self.subTest(component=label, depth=depth):
                        self.assertIn(reason, message)
                        self.assertNotIn(NO_OFFSET, message)

    def test_a_plain_conversion_based_unit_still_gives_no_offset(self):
        """The new reason is only for a factor's unit of another type: a plain 5/9 K still gives no offset."""
        for message in self.refusals(self.fahrenheit(), difference=False):
            self.assertIn(f"IfcConversionBasedUnit 'DEGREE FAHRENHEIT' {NO_OFFSET}", message)

    def test_the_docstring_of_no_absolute_zero_reads(self):
        doc = self.ids._no_absolute_zero.__doc__
        self.assertNotIn('one its factor', doc)
        self.assertIn('one its factor'.replace('one its', 'one of its'), doc)


if __name__ == '__main__':
    unittest.main()
