"""IDS unit follow-ups 6 (P10-139), on models authored with IfcOpenShell and on stand-ins.

An IfcConversionBasedUnitWithOffset whose ConversionOffset is zero says that its zero is that of its factor's unit: over the
kelvin (with any prefix), it counts from absolute zero, as degrees Rankine (5/9 K) do, so an absolute temperature in it is
converted by its factor alone, as a temperature difference is. A plain IfcConversionBasedUnit says nothing of its zero, and
an absolute temperature in it is still refused because it gives no offset from absolute zero; one with a non-zero offset,
such as degrees Fahrenheit with their -459.67, is refused for that offset, and the refusal no longer says it gives none. An
offset written -0.0 is zero."""
import json
import math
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


def rankine(a):
    """Degrees Rankine: 5/9 K, counted from absolute zero, written with an offset of zero."""
    return conversions.conversion(a, TEMPERATURE_UNIT, 'DEGREE RANKINE', FACTOR, a.unit(TEMPERATURE_UNIT, 'KELVIN'),
                                  dimensions=(0, 0, 0, 0, 1, 0, 0), measure=TEMPERATURE, entity=WITH_OFFSET, ConversionOffset=0.0)


class AbsoluteTemperatures(conversions.Case):
    def author_temperature(self, label, unit, schema):
        def fill(a):
            scope.plain_si(a)
            base_units.replace(a, TEMPERATURE_UNIT, unit(a))
            a.wall('w', a.props(a.single(TEMPERATURE, 20.0, None, 'temperature')))
        return self.author(label, fill, schema)

    def message(self, model, literal):
        report = self.report(*model[:2], *quantities.QuantityCase.usages(self, 'IFCWALL', 'temperature', literal, None, 'P')['required'])
        return (report['error'] or {}).get('message', ''), json.dumps(report)

    def test_an_absolute_temperature_in_degrees_rankine_is_converted_by_its_factor(self):
        """20 degrees Rankine are 20 times the factor read back from the file in kelvin, never 20 nor 20 + 273.15."""
        for schema in SCHEMAS_WITH_OFFSET:
            model = self.author_temperature('rankine', rankine, schema)
            with self.subTest(schema=schema):
                literal = repr(20.0 * scope.read_back_factor(model, 'DEGREE RANKINE'))
                for wrong in ('20', '293.15'):
                    self.assertCompared(model, 'temperature', literal, wrong)

    def test_an_absolute_temperature_in_degrees_fahrenheit_with_their_offset_is_refused_for_it(self):
        """Degrees Fahrenheit with ConversionOffset -459.67 do give an offset: 20 is refused for it, never said to give none."""
        for schema in SCHEMAS_WITH_OFFSET:
            model = self.author_temperature('fahrenheit-offset', followups4.fahrenheit_with_offset, schema)
            with self.subTest(schema=schema):
                # Refused before any value is compared: the literals stand for the value as stored, as 5/9 of it and in kelvin.
                for literal in ('20', repr(20 * FACTOR), '266.4833333333333'):
                    self.assertUnitRefused(model, 'temperature', literal)
                message, report = self.message(model, '20')
                self.assertIn('without offset', message, report)
                self.assertNotIn(NO_OFFSET, message, report)


class StandIns(followups4.TemperatureStandIns, unittest.TestCase):
    """The rules of P10-139 on stand-ins for project units: they need no IfcOpenShell, so they run everywhere."""

    def absolute(self, unit, stored=20.0):
        """An absolute temperature `stored` in the project temperature unit `unit`, as a property and as an attribute."""
        units = self.units(unit)
        return (units.property_value(conversions._Entity(TEMPERATURE, wrappedValue=stored), 'x'),
                self.delta(units, stored, entity='IfcLightSourceGoniometric', name='ColourTemperature'))

    def refusals(self, unit):
        units = self.units(unit)
        return (self.refusal(lambda: units.property_value(conversions._Entity(TEMPERATURE, wrappedValue=20.0), 'x')),
                self.refusal(lambda: self.delta(units, 20.0, entity='IfcLightSourceGoniometric', name='ColourTemperature')))

    def rankine(self, component=None, offset=0.0):
        return self.fahrenheit(component, entity=WITH_OFFSET, name='DEGREE RANKINE', ConversionOffset=offset)

    def test_an_absolute_temperature_in_a_unit_of_zero_offset_over_the_kelvin_is_converted_by_its_factor(self):
        """Degrees Rankine over the kelvin or a millikelvin, of offset 0.0, 0 or -0.0; and over another such unit."""
        for offset in (0.0, 0, -0.0):
            for component, scale in [(None, FACTOR), (self.si(TEMPERATURE_UNIT, 'KELVIN', 'MILLI'), FACTOR / 1000),
                                     (self.rankine(), FACTOR * FACTOR)]:
                with self.subTest(offset=offset, component=getattr(component, 'Name', 'KELVIN')):
                    for value in self.absolute(self.rankine(component, offset)):
                        self.assertAlmostEqual(20.0 * scale, value, delta=1e-12)

    def test_an_absolute_temperature_over_a_unit_that_does_not_count_from_absolute_zero_is_refused(self):
        """Of zero offset, but over a plain conversion-based unit (which says nothing of its zero; the refusal names it) or over
        degrees Celsius (not the kelvin)."""
        step = self.fahrenheit(name='STEP')
        for label, unit, reasons in [('over a plain conversion-based unit', self.rankine(step),
                                      (f"{WITH_OFFSET} 'DEGREE RANKINE'", f"IfcConversionBasedUnit 'STEP' {NO_OFFSET}")),
                                     ('over degrees Celsius', self.rankine(self.si(TEMPERATURE_UNIT, 'DEGREE_CELSIUS')), ('it is not the KELVIN',))]:
            for message in self.refusals(unit):
                with self.subTest(unit=label):
                    for reason in reasons:
                        self.assertIn(reason, message)

    def test_a_plain_conversion_based_unit_still_gives_no_offset(self):
        for message in self.refusals(self.fahrenheit()):
            self.assertIn(f"IfcConversionBasedUnit 'DEGREE FAHRENHEIT' {NO_OFFSET}", message)

    def test_an_absolute_temperature_in_a_unit_with_another_offset_is_refused_for_it(self):
        """Degrees Fahrenheit with their real offset of -459.67, or any other offset, undefined or not a number: refused for the
        offset, never said to give none."""
        for offset in (-459.67, 1.0, float('nan'), None):
            unit = self.fahrenheit(entity=WITH_OFFSET, ConversionOffset=offset)
            for message in self.refusals(unit):
                with self.subTest(offset=offset):
                    self.assertIn('without offset', message)
                    self.assertNotIn(NO_OFFSET, message)

    def test_an_offset_of_minus_zero_is_zero(self):
        """-0.0 is a negative zero, and still an offset of zero: the factor alone, for a difference and an absolute temperature."""
        self.assertEqual(-1.0, math.copysign(1.0, -0.0))
        unit = self.fahrenheit(entity=WITH_OFFSET, ConversionOffset=-0.0)
        self.assertEqual(FACTOR, self.ids._si_factor(unit, TEMPERATURE_UNIT, 'KELVIN', 1, 'x'))
        self.assertEqual(20.0 * FACTOR, self.delta(self.units(unit), 20.0))
        self.assertEqual((20.0 * FACTOR,) * 2, self.absolute(unit))


if __name__ == '__main__':
    unittest.main()
