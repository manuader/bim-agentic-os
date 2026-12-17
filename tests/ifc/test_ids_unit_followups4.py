"""IDS unit follow-ups 4 (P10-137), on models authored with IfcOpenShell and on stand-ins.

A temperature difference (DeltaTConstant, DeltaTY, DeltaTZ of IfcStructuralLoadTemperature; DeltaT_Constant and so on in
IFC2X3) in a project in degrees Fahrenheit written as a plain conversion-based unit (5/9 K, no offset) is converted by that
factor alone: no offset is needed for a difference. A conversion-based unit with an offset, or whose factor is not in kelvin,
still refuses it with the reason. A property typed IfcThermodynamicTemperatureMeasure is read as an absolute temperature even
when its name says it is a difference: it stays refused in degrees Celsius and degrees Fahrenheit. The IFC2X3 names of the
temperature changes are listed apart from those of IFC4 and IFC4X3; they are the only attribute names of the three schemas
that hold an underscore, so the widened attribute-name pattern is pinned by them and on a stand-in."""
import json
import unittest

import test_ids as base
import test_ids_base_units as base_units
import test_ids_conversion_units as conversions
import test_ids_quantities as quantities
import test_ids_unit_followups3 as followups3
import test_ids_unit_scope as scope

SCHEMAS = quantities.SCHEMAS
TEMPERATURE_UNIT = scope.TEMPERATURE_UNIT
TEMPERATURE = 'IfcThermodynamicTemperatureMeasure'
LOAD = followups3.LOAD
FACTOR = 5 / 9


def fahrenheit_with_offset(a):
    """Degrees Fahrenheit as IFC4 can write them: 5/9 K with an offset from absolute zero."""
    return conversions.conversion(a, TEMPERATURE_UNIT, 'DEGREE FAHRENHEIT', FACTOR, a.unit(TEMPERATURE_UNIT, 'KELVIN'),
                                  dimensions=(0, 0, 0, 0, 1, 0, 0), measure=TEMPERATURE, entity='IfcConversionBasedUnitWithOffset',
                                  ConversionOffset=-459.67)


def fahrenheit_over_celsius(a):
    """5/9 of a degree Celsius: the same step, but the factor is not given in kelvin."""
    return conversions.conversion(a, TEMPERATURE_UNIT, 'DEGREE FAHRENHEIT', FACTOR, a.unit(TEMPERATURE_UNIT, 'DEGREE_CELSIUS'),
                                  dimensions=(0, 0, 0, 0, 1, 0, 0), measure=TEMPERATURE)


def project(change):
    return lambda a: (scope.plain_si(a), base_units.replace(a, TEMPERATURE_UNIT, change(a)))


# label -> (how the project temperature unit is given, schemas, the reason a temperature difference is refused)
REFUSED_DIFFERENCES = {
    'fahrenheit-with-offset': (project(fahrenheit_with_offset), ('IFC4', 'IFC4X3'), 'without offset'),
    'fahrenheit-over-celsius': (project(fahrenheit_over_celsius), SCHEMAS, 'it is not the KELVIN'),
}

# label -> (how the project units are given, what the property DeltaT = 20 (IfcThermodynamicTemperatureMeasure) is: its SI
# literal, or the reason it is refused)
DIFFERENCE_PROPERTIES = {
    'celsius': (lambda a: (scope.plain_si(a), followups3.celsius(a)), 'degrees Celsius do not count from absolute zero'),
    'fahrenheit': (project(scope.fahrenheit), 'gives no offset from absolute zero'),
    'millikelvin': (lambda a: (scope.plain_si(a), scope.CHANGES['millikelvin'][0](a)), '0.02'),
}

# The attributes, explicit or inverse, whose name holds an underscore, in each schema: the widened name pattern reads them.
UNDERSCORED = {'IFC2X3': [f'{LOAD}.{name}' for name in ('DeltaT_Constant', 'DeltaT_Y', 'DeltaT_Z')], 'IFC4': [], 'IFC4X3': []}


def underscored(schema):
    """Every attribute of `schema`, explicit or inverse, whose name holds an underscore, as Entity.Attribute (an inverse one under each entity that has it)."""
    names = set()
    for declaration in followups3.declared(schema).declarations():
        entity = declaration.as_entity()
        if entity:
            names.update(f'{entity.name()}.{a.name()}' for a in (*entity.attributes(), *entity.all_inverse_attributes()) if '_' in a.name())
    return sorted(names)


class TemperatureDifferences(conversions.Case):
    def test_the_ifc2x3_names_of_the_temperature_changes_are_listed_apart(self):
        """DeltaTConstant, DeltaTY and DeltaTZ are the temperature changes of IFC4 and IFC4X3, DeltaT_Constant, DeltaT_Y and
        DeltaT_Z those of IFC2X3: each list is exactly the attributes of its schemas typed as a temperature."""
        self.assertEqual(list(self.ids._DELTA_T_IFC2X3), followups3.typed('IFC2X3', LOAD, TEMPERATURE))
        for schema in ('IFC4', 'IFC4X3'):
            self.assertEqual(list(self.ids._DELTA_T), followups3.typed(schema, LOAD, TEMPERATURE), schema)

    def test_a_temperature_difference_in_a_unit_that_cannot_be_converted_is_refused(self):
        """Degrees Fahrenheit with an offset (IFC4 and IFC4X3), or as 5/9 of a degree Celsius: DeltaTConstant = 20 is refused,
        neither 20 nor 11.11 compared, and the refusal says why."""
        for label, (units, schemas, reason) in REFUSED_DIFFERENCES.items():
            for schema in schemas:
                def fill(a):
                    units(a)
                    a.file.create_entity(LOAD, Name='load', **dict(zip(followups3.typed(schema, LOAD, TEMPERATURE), (20.0, 5.0, 5.0))))
                model = self.author(f'delta4-{label}', fill, schema)
                name = followups3.typed(schema, LOAD, TEMPERATURE)[0]
                with self.subTest(schema=schema, project=label):
                    # The unit is refused before any value is compared, so the literal may be off in its last digit from the one
                    # the checker would compute (stored times the factor read back, see test_ids_unit_followups5): any literal is
                    # refused alike, and these two stand for the value as stored and as 5/9 of it.
                    for literal in ('20', repr(20 * FACTOR)):
                        self.assertAttributeRefused(model, LOAD.upper(), 'load', name, literal)
                    report = self.report(*model[:2], *followups3.values_usage(self, LOAD.upper(), 'load', name, repr(20 * FACTOR)))
                    self.assertIn(reason, (report['error'] or {}).get('message', ''), json.dumps(report))

    def test_a_temperature_difference_property_is_read_absolute(self):
        """A property DeltaT typed IfcThermodynamicTemperatureMeasure: its name says nothing to the checker, so 20 in degrees
        Celsius or degrees Fahrenheit is refused as an absolute temperature, with that reason, never compared as 20 or 11.11;
        a millikelvin scales it to 0.02 as it scales any temperature."""
        for schema in SCHEMAS:
            for label, (units, expected) in DIFFERENCE_PROPERTIES.items():
                def fill(a):
                    units(a)
                    a.wall('w', a.props(a.single(TEMPERATURE, 20.0, None, 'DeltaT')))
                model = self.author(f'delta-property-{label}', fill, schema)
                with self.subTest(schema=schema, project=label):
                    if expected[0].isdigit():
                        self.assertCompared(model, 'DeltaT', expected, '20')
                        continue
                    for literal in ('20', repr(20 * FACTOR), '293.15'):  # refused whatever the literal, as above
                        self.assertUnitRefused(model, 'DeltaT', literal)
                    report = self.report(*model[:2], *quantities.QuantityCase.usages(self, 'IFCWALL', 'DeltaT', '20', None, 'P')['required'])
                    self.assertIn(expected, (report['error'] or {}).get('message', ''), json.dumps(report))

    def test_the_attributes_with_an_underscore_are_those_known(self):
        """The attribute-name pattern takes underscores (P10-136). Over the schemas, explicit and inverse attributes alike, the
        three DeltaT_ names of IFC2X3 are the only names that hold one, so no other attribute can pin the pattern end to end:
        test_ids_unit_followups3 reads all three, and a stand-in pins the pattern itself."""
        found = {schema: underscored(schema) for schema in SCHEMAS}
        self.assertEqual(UNDERSCORED, found)


class TemperatureStandIns:
    """Stand-ins for project temperature units, shared by the stand-in cases of the unit follow-ups (P10-137 to P10-139):
    a mixin for a unittest.TestCase, so that no follow-up borrows another's test case."""

    def setUp(self):
        self.ids = base.load('bim_ids_check', base.CHECKER)
        self.si = scope.SharedAsStoredRule.si

    def fahrenheit(self, component=None, entity='IfcConversionBasedUnit', name='DEGREE FAHRENHEIT', **extra):
        """5/9 of `component` (the kelvin by default), named `name`, as an `entity`; `extra` gives a ConversionOffset."""
        exponents = conversions._Entity('IfcDimensionalExponents', LengthExponent=0, MassExponent=0, TimeExponent=0, ElectricCurrentExponent=0,
                                        ThermodynamicTemperatureExponent=1, AmountOfSubstanceExponent=0, LuminousIntensityExponent=0)
        factor = conversions._Entity('IfcMeasureWithUnit', ValueComponent=conversions._Entity(TEMPERATURE, wrappedValue=FACTOR),
                                     UnitComponent=component or self.si(TEMPERATURE_UNIT, 'KELVIN'))
        parents = ('IfcConversionBasedUnit', 'IfcNamedUnit') if entity != 'IfcConversionBasedUnit' else ('IfcNamedUnit',)
        return conversions._Entity(entity, parents, UnitType=TEMPERATURE_UNIT, Name=name, Dimensions=exponents,
                                   ConversionFactor=factor, **extra)

    def units(self, temperature):
        return self.ids._Units([self.si('LENGTHUNIT', 'METRE'), self.si('MASSUNIT', 'GRAM', 'KILO'), self.si('TIMEUNIT', 'SECOND'), temperature])

    def delta(self, units, stored, entity=LOAD, name='DeltaTConstant'):
        return units.attribute_value(conversions._Entity(entity), name, stored, lambda: TEMPERATURE.upper(), 'x')

    def refusal(self, read):
        with self.assertRaises(self.ids.IdsError) as caught:
            read()
        self.assertEqual('IFC_UNSUPPORTED_UNIT', caught.exception.code)
        return caught.exception.message


class StandIns(TemperatureStandIns, unittest.TestCase):
    """The rules of P10-137 on stand-ins for project units: they need no IfcOpenShell, so they run everywhere."""

    def test_the_names_of_the_temperature_changes_are_grouped_by_schema(self):
        self.assertEqual(('DeltaTConstant', 'DeltaTY', 'DeltaTZ'), self.ids._DELTA_T)
        self.assertEqual(('DeltaT_Constant', 'DeltaT_Y', 'DeltaT_Z'), self.ids._DELTA_T_IFC2X3)
        self.assertEqual(self.ids._DELTA_T + self.ids._DELTA_T_IFC2X3, self.ids._TEMPERATURE_DIFFERENCES[LOAD])

    def test_a_temperature_difference_in_degrees_fahrenheit_is_converted_by_its_factor(self):
        """20 degrees Fahrenheit of difference are 11.11 K; over a millikelvin, 0.01111 K. An absolute temperature in the same
        units stays refused for want of an offset."""
        for component, scale in [(None, FACTOR), (self.si(TEMPERATURE_UNIT, 'KELVIN', 'MILLI'), FACTOR / 1000)]:
            units = self.units(self.fahrenheit(component))
            for name in self.ids._DELTA_T + self.ids._DELTA_T_IFC2X3:
                with self.subTest(component=component, attribute=name):
                    self.assertAlmostEqual(20.0 * scale, self.delta(units, 20.0, name=name), delta=1e-12)
            message = self.refusal(lambda: self.delta(units, 68.0, entity='IfcLightSourceGoniometric', name='ColourTemperature'))
            self.assertIn('gives no offset from absolute zero', message)
            message = self.refusal(lambda: units.property_value(conversions._Entity(TEMPERATURE, wrappedValue=68.0), 'x'))
            self.assertIn('gives no offset from absolute zero', message)

    def test_a_temperature_difference_in_a_unit_that_cannot_be_converted_is_refused(self):
        for label, unit, reason in [('with an offset', self.fahrenheit(entity='IfcConversionBasedUnitWithOffset', ConversionOffset=-459.67), 'without offset'),
                                    ('over degrees Celsius', self.fahrenheit(self.si(TEMPERATURE_UNIT, 'DEGREE_CELSIUS')), 'it is not the KELVIN'),
                                    ('context-dependent', conversions._Entity('IfcContextDependentUnit', ('IfcNamedUnit',), UnitType=TEMPERATURE_UNIT, Name='notch'),
                                     'cannot be converted to SI')]:
            with self.subTest(unit=label):
                self.assertIn(reason, self.refusal(lambda: self.delta(self.units(unit), 20.0)))

    def test_a_temperature_difference_property_is_read_absolute(self):
        """The checker knows no property that holds a difference: a property typed as a temperature is absolute."""
        for unit, reason in [(self.si(TEMPERATURE_UNIT, 'DEGREE_CELSIUS'), 'degrees Celsius do not count from absolute zero'),
                             (self.fahrenheit(), 'gives no offset from absolute zero')]:
            with self.subTest(unit=unit.Name):
                self.assertIn(reason, self.refusal(lambda: self.units(unit).property_value(conversions._Entity(TEMPERATURE, wrappedValue=20.0), 'DeltaT')))

    def test_an_attribute_name_with_an_underscore_is_read(self):
        element = conversions._Entity('IfcStandIn', Some_Value=3.0)
        self.assertEqual(3.0, self.ids._attr(element, 'Some_Value'))
        self.assertIsNone(self.ids._attr(element, 'some_Value'))  # still a capital first


if __name__ == '__main__':
    unittest.main()
