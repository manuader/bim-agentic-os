"""IDS unit follow-ups 8 (P10-141), on models authored with IfcOpenShell and on stand-ins.

docs/ifc.md says that the offset, not the unit's name, decides how an absolute temperature is read (P10-140). This pins it on
authored IFC4 and IFC4X3 files with the names swapped: a unit named DEGREE FAHRENHEIT written with an offset of zero over the
kelvin counts from absolute zero and is converted by its factor, and a unit named DEGREE RANKINE written with the Fahrenheit
offset of -459.67 is refused for that offset, never said to give none. The _no_absolute_zero docstring reads 'one of its
factors'."""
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
FAHRENHEIT = 'DEGREE FAHRENHEIT'
RANKINE = 'DEGREE RANKINE'


def named(name, offset):
    """5/9 K called `name`, written with ConversionOffset `offset`: the name says nothing to the checker."""
    def unit(a):
        return conversions.conversion(a, TEMPERATURE_UNIT, name, FACTOR, a.unit(TEMPERATURE_UNIT, 'KELVIN'),
                                      dimensions=(0, 0, 0, 0, 1, 0, 0), measure=TEMPERATURE, entity=WITH_OFFSET,
                                      ConversionOffset=offset)
    return unit


class AuthoredNames(conversions.Case):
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

    def test_a_unit_named_degree_fahrenheit_of_zero_offset_is_converted_by_its_factor(self):
        """20 is 20 times the factor read back in kelvin, never 20, 293.15 nor 266.48 (as if the Fahrenheit offset were applied);
        DeltaTConstant 20 of the same project the same."""
        for schema in SCHEMAS_WITH_OFFSET:
            model = self.author_temperature('named-fahrenheit-zero', named(FAHRENHEIT, 0.0), schema)
            with self.subTest(schema=schema):
                literal = repr(20.0 * scope.read_back_factor(model, FAHRENHEIT))
                for wrong in ('20', '293.15', '266.4833333333333'):
                    self.assertCompared(model, 'temperature', literal, wrong)
                self.assertValue(model, followups4.LOAD.upper(), 'load', 'DeltaTConstant', literal)
                self.assertValue(model, followups4.LOAD.upper(), 'load', 'DeltaTConstant', '20', found=False)

    def test_a_unit_named_degree_rankine_with_an_offset_is_refused_for_it(self):
        """Called DEGREE RANKINE but written with ConversionOffset -459.67: refused for the offset, never said to give none."""
        for schema in SCHEMAS_WITH_OFFSET:
            model = self.author_temperature('named-rankine-offset', named(RANKINE, -459.67), schema)
            with self.subTest(schema=schema):
                # Refused before any value is compared: the literals stand for the value as stored, as 5/9 of it and in kelvin.
                for literal in ('20', repr(20 * FACTOR), '266.4833333333333'):
                    self.assertUnitRefused(model, 'temperature', literal)
                message, report = self.message(model, '20')
                self.assertIn('without offset', message, report)
                self.assertNotIn(NO_OFFSET, message, report)
                self.assertNotIn(RANKINE, message, report)


class StandIns(followups4.TemperatureStandIns, unittest.TestCase):
    """The docstring wording of P10-141: needs no IfcOpenShell, so it runs everywhere."""

    def test_the_docstring_of_no_absolute_zero_reads_one_of_its_factors(self):
        doc = ' '.join(self.ids._no_absolute_zero.__doc__.split())
        self.assertIn('`unit` or one of its factors is given in', doc)
        self.assertNotIn('one its factor', doc)


if __name__ == '__main__':
    unittest.main()
