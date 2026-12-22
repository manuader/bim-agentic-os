"""IDS unit follow-ups 9 (P10-142), on models authored with IfcOpenShell and on stand-ins.

A unit with a non-zero ConversionOffset is refused for that offset, and the refusal now names the unit and its offset, as the
refusal of a unit that gives no offset from absolute zero names that unit: the unit refused, which may be the factor's unit of
the project's unit. docs/ifc.md says that a temperature difference (DeltaTConstant of a structural load) in such a unit is refused
with the reason, though its factor alone would convert it; this pins it on authored IFC4 and IFC4X3 files, whose units are first
read back from the file."""
import unittest

import ids_unit_helpers as helpers
import test_ids_conversion_units as conversions
import test_ids_unit_followups4 as followups4
import test_ids_unit_followups8 as followups8

TEMPERATURE_UNIT = helpers.TEMPERATURE_UNIT
TEMPERATURE = helpers.TEMPERATURE
FACTOR = followups4.FACTOR
WITH_OFFSET = helpers.WITH_OFFSET
NO_OFFSET = helpers.NO_OFFSET
LOAD = helpers.LOAD
RANKINE = followups8.RANKINE
FAHRENHEIT = followups8.FAHRENHEIT


def refused_for(name, offset):
    """What the refusal of a unit called `name` of ConversionOffset `offset` says, beside 'without offset'."""
    return f"{WITH_OFFSET} {name!r} cannot be converted to SI: its ConversionOffset is {offset!r}, not zero"


def rankine_over_fahrenheit(a):
    """5/9 of degrees Fahrenheit with their offset, written with an offset of zero: the factor's unit is the one refused."""
    return conversions.conversion(a, TEMPERATURE_UNIT, RANKINE, FACTOR, followups4.fahrenheit_with_offset(a),
                                  dimensions=(0, 0, 0, 0, 1, 0, 0), measure=TEMPERATURE, entity=WITH_OFFSET, ConversionOffset=0.0)


# label -> (the project temperature unit, the units read back from the file by name, the unit refused and its offset)
OFFSET_UNITS = {
    'fahrenheit-offset': (followups4.fahrenheit_with_offset, {FAHRENHEIT: [(WITH_OFFSET, -459.67)], RANKINE: []}, (FAHRENHEIT, -459.67)),
    'named-rankine-offset': (followups8.named(RANKINE, -459.67), {RANKINE: [(WITH_OFFSET, -459.67)], FAHRENHEIT: []}, (RANKINE, -459.67)),
    'rankine-offset-one': (followups8.named(RANKINE, 1.0), {RANKINE: [(WITH_OFFSET, 1.0)]}, (RANKINE, 1.0)),
    'rankine-over-fahrenheit': (rankine_over_fahrenheit, {RANKINE: [(WITH_OFFSET, 0.0)], FAHRENHEIT: [(WITH_OFFSET, -459.67)]},
                                (FAHRENHEIT, -459.67)),
}


class AuthoredOffsets(helpers.AuthoredTemperatures):
    def test_a_temperature_difference_in_a_unit_with_an_offset_is_refused_for_it(self):
        """DeltaTConstant 20 in a unit of non-zero offset (or given in one): refused for that offset, as docs/ifc.md says, never
        compared as 20, as 20 times the factor nor in kelvin, and the refusal names the unit; the absolute temperature of the
        same file the same."""
        for label, (unit, names, (name, offset)) in OFFSET_UNITS.items():
            for schema in helpers.SCHEMAS_WITH_OFFSET:
                model = self.author_temperature(f'offset9-{label}', unit, schema, load=True)
                with self.subTest(schema=schema, project=label):
                    for held, units in names.items():
                        self.assertEqual(units, helpers.read_back_units(model, held))
                    # Refused before any value is compared: the literals stand for the value as stored, as 5/9 of it and in kelvin.
                    for literal in ('20', repr(20 * FACTOR), '266.4833333333333'):
                        self.assertAttributeRefused(model, LOAD.upper(), 'load', 'DeltaTConstant', literal)
                        self.assertUnitRefused(model, 'temperature', literal)
                    for message, report in (self.load_message(model, '20'), self.message(model, '20')):
                        self.assertIn('without offset', message, report)
                        self.assertIn(refused_for(name, offset), message, report)
                        self.assertNotIn(NO_OFFSET, message, report)


class StandIns(followups4.TemperatureStandIns, unittest.TestCase):
    """The wording of P10-142 on stand-ins for project units: it needs no IfcOpenShell, so it runs everywhere."""

    def refusals(self, unit):
        """The refusals of an absolute temperature (a property, an attribute) and of a temperature difference in `unit`."""
        units = self.units(unit)
        return (self.refusal(lambda: units.property_value(conversions._Entity(TEMPERATURE, wrappedValue=20.0), 'x')),
                self.refusal(lambda: self.delta(units, 20.0, entity='IfcLightSourceGoniometric', name='ColourTemperature')),
                self.refusal(lambda: self.delta(units, 20.0)))

    def test_the_offset_refusal_names_the_unit_and_its_offset(self):
        """Any numeric offset but zero, directly or as the factor's unit of a unit of offset zero. An offset that is undefined or
        not a number is worded in words since P10-143 (test_ids_unit_followups10 pins it), no longer as None or nan."""
        for offset in (-459.67, 1.0):
            inner = self.fahrenheit(entity=WITH_OFFSET, ConversionOffset=offset)
            for depth, unit in [('direct', inner), ('nested', self.fahrenheit(inner, entity=WITH_OFFSET, name=RANKINE, ConversionOffset=0.0))]:
                for message in self.refusals(unit):
                    with self.subTest(offset=offset, depth=depth):
                        self.assertIn('without offset', message)
                        self.assertIn(refused_for(FAHRENHEIT, offset), message)
                        self.assertNotIn(NO_OFFSET, message)
                        self.assertNotIn(RANKINE, message)  # the unit refused is the factor's, not the project's


if __name__ == '__main__':
    unittest.main()
