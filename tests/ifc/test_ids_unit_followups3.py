"""IDS unit follow-ups 3 (P10-136), on models authored with IfcOpenShell.

The temperature changes of a structural load (IfcStructuralLoadTemperature.DeltaTConstant, DeltaTY, DeltaTZ; DeltaT_Constant
and so on in IFC2X3) are differences of temperature: in a project in degrees Celsius they are compared as stored, as in kelvin,
while an absolute temperature stays refused; a millikelvin scales them, and degrees Fahrenheit (refused here before P10-137)
convert them by their factor alone. A defined type over IfcMassMeasure, IfcTimeMeasure or IfcThermodynamicTemperatureMeasure
is converted as its measure. A gram inside a derived unit (a density in grams per cubic metre) no longer refuses IfcMassMeasure itself where the project gives
its own mass unit, and still refuses the measures that may hold mass. A number of any dimension (a bare REAL, an
IfcNumericMeasure, an IfcParameterValue) is compared beside degrees Celsius that appear only inside a derived unit beside the
kelvin of the project, and refused when the project gives no kelvin."""
import json
import unittest
from unittest import mock

import test_ids as base
import test_ids_attribute_measures as measures
import test_ids_base_units as base_units
import test_ids_conversion_units as conversions
import test_ids_quantities as quantities
import test_ids_unit_scope as scope

SCHEMAS = quantities.SCHEMAS
TEMPERATURE_UNIT = scope.TEMPERATURE_UNIT
TEMPERATURE = 'IfcThermodynamicTemperatureMeasure'
LOAD = 'IfcStructuralLoadTemperature'


def declared(schema):
    import ifcopenshell
    return ifcopenshell.ifcopenshell_wrapper.schema_by_name('IFC4X3_ADD2' if schema == 'IFC4X3' else schema)


def typed(schema, entity, measure):
    """The attributes of `entity` whose declared type is `measure`, in the order of the schema."""
    return [a.name() for a in declared(schema).declaration_by_name(entity).as_entity().all_attributes()
            if a.type_of_attribute().as_named_type() and a.type_of_attribute().as_named_type().declared_type().name() == measure]


def celsius(a):
    base_units.replace(a, TEMPERATURE_UNIT, a.unit(TEMPERATURE_UNIT, 'DEGREE_CELSIUS'))


# label -> (millimetre lengths, how the project units are given, {'DeltaT' stored: its SI literal} or None when refused)
DIFFERENCE_PROJECTS = {
    'celsius': (False, lambda a: (scope.plain_si(a), celsius(a)), {20.0: '20', 5.0: '5'}),
    'kelvin-and-celsius': (False, lambda a: (scope.plain_si(a), a.assign(a.unit(TEMPERATURE_UNIT, 'DEGREE_CELSIUS'))), {20.0: '20', 5.0: '5'}),
    'mm-degree-celsius': (True, lambda a: (base_units.metric_with_degrees(a), celsius(a)), {20.0: '20', 5.0: '5'}),
    'ft-degree-celsius': (False, lambda a: (base_units.feet_and_degrees(a), celsius(a)), {20.0: '20', 5.0: '5'}),
    'millikelvin': (False, lambda a: (scope.plain_si(a), scope.CHANGES['millikelvin'][0](a)), {20.0: '0.02', 5.0: '0.005'}),
    # converted by the factor alone since P10-137 (refused here before); test_ids_unit_followups4 pins the units still refused
    'fahrenheit': (False, lambda a: (scope.plain_si(a), base_units.replace(a, TEMPERATURE_UNIT, scope.fahrenheit(a))),
                   {20.0: repr(20.0 * 5 / 9), 5.0: repr(5.0 * 5 / 9)}),
}


class TemperatureDifferences(conversions.Case):
    def author_load(self, label, schema, milli, project):
        names = typed(schema, LOAD, TEMPERATURE)

        def fill(a):
            project(a)
            a.file.create_entity(LOAD, Name='load', **dict(zip(names, (20.0, 5.0, 5.0))))
            a.file.create_entity('IfcLightSourceGoniometric', Name='lamp', ColourTemperature=3000.0)
            a.wall('w', a.props(a.single(TEMPERATURE, 293.0, None, 'temperature')))
        return self.author(f'delta-{label}', fill, schema, milli=milli), names

    def test_the_temperature_changes_of_a_load_are_differences_in_the_checker(self):
        """Every attribute of IfcStructuralLoadTemperature typed as a temperature is a change of temperature, listed as one."""
        listed = set(self.ids._TEMPERATURE_DIFFERENCES[LOAD])
        for schema in SCHEMAS:
            names = typed(schema, LOAD, TEMPERATURE)
            with self.subTest(schema=schema):
                self.assertTrue(names, f'{schema}: {LOAD} has no attribute typed {TEMPERATURE}')
                self.assertEqual([], sorted(set(names) - listed), f'{schema}: {names} not all listed in {sorted(listed)}')
                self.assertEqual(['ColourTemperature'], typed(schema, 'IfcLightSourceGoniometric', TEMPERATURE), schema)

    def test_a_temperature_difference_is_compared_in_degrees_celsius(self):
        """DeltaTConstant = 20 in a project in degrees Celsius is a change of 20 K: compared as 20, never as 293.15; a colour
        temperature and a temperature property of the same project, absolute temperatures, stay refused."""
        for schema in SCHEMAS:
            for label, (milli, project, compared) in DIFFERENCE_PROJECTS.items():
                model, names = self.author_load(label, schema, milli, project)
                for name, stored in zip(names, (20.0, 5.0, 5.0)):
                    with self.subTest(schema=schema, project=label, attribute=name):
                        if compared is None:
                            for literal in (repr(stored), repr(stored * 5 / 9)):
                                self.assertAttributeRefused(model, LOAD.upper(), 'load', name, literal)
                            report = self.report(*model[:2], *values_usage(self, LOAD.upper(), 'load', name, repr(stored * 5 / 9)))
                            self.assertIn('temperature difference', (report['error'] or {}).get('message', ''), json.dumps(report))
                            continue
                        self.assertValue(model, LOAD.upper(), 'load', name, compared[stored])
                        if float(compared[stored]) != stored:
                            self.assertValue(model, LOAD.upper(), 'load', name, repr(stored), found=False)
                        self.assertValue(model, LOAD.upper(), 'load', name, repr(stored + 273.15), found=False)
                        self.assertValue(model, LOAD.upper(), 'load', name, '1e9', found=False)
                with self.subTest(schema=schema, project=label, attribute='ColourTemperature'):
                    if label.startswith('millikelvin'):
                        self.assertValue(model, 'IFCLIGHTSOURCEGONIOMETRIC', 'lamp', 'ColourTemperature', '3')
                        self.assertCompared(model, 'temperature', '0.293', '293')
                    else:
                        self.assertAttributeRefused(model, 'IFCLIGHTSOURCEGONIOMETRIC', 'lamp', 'ColourTemperature', '3000')
                        self.assertUnitRefused(model, 'temperature', '293')


def values_usage(case, entity, selector, name, literal):
    """The required usage of an attribute facet, for a report whose message is read."""
    return scope.values.AttributeCase.usages(case, entity, selector, name, literal)['required']


def gram_density_without_mass(a):
    a.assign(base_units.gram_density(a))
    base_units.replace(a, 'MASSUNIT', None)


# label -> (how the project mass is changed beside a density in grams, what the mass is: 'compared', a scaled literal or
# 'refused')
GRAM_INSIDE = {
    'kilogram': (lambda a: a.assign(base_units.gram_density(a)), 'compared'),
    'milligram': (lambda a: (a.assign(base_units.gram_density(a)), scope.CHANGES['milligram'][0](a)), '0.0024'),
    'no mass unit': (gram_density_without_mass, 'refused'),
}


class GramInsideADerivedUnit(conversions.Case):
    assertBaseCompared = base_units.BaseUnits.assertBaseCompared
    assertBaseRefused = base_units.BaseUnits.assertBaseRefused
    assertBaseScaled = base_units.BaseUnits.assertBaseScaled

    def test_a_gram_inside_a_derived_unit_leaves_the_mass_of_a_kilogram_project(self):
        """A density in grams per cubic metre beside the kilogram of the project: 2400 kg are compared as 2400, never as 2.4; the
        density, which holds mass, stays refused, a volumetric flow rate stays compared in plain SI. With a milligram as the
        project unit the mass is scaled by it; with no mass unit of the project it is refused and says why."""
        for schema in SCHEMAS:
            for label, (milli, project, plain) in scope.PROJECTS.items():
                for change, (how, mass) in GRAM_INSIDE.items():
                    if change == 'no mass unit' and label != 'm':
                        continue
                    model = self.author(f'gram-inside-{label}-{change.replace(" ", "-")}', scope.fill(project, how), schema, milli=milli)
                    with self.subTest(schema=schema, project=label, change=change):
                        if mass == 'compared':
                            self.assertBaseCompared(model, 'mass')
                            self.assertCompared(model, 'mass', '2400', '2.4')
                        elif mass == 'refused':
                            self.assertBaseRefused(model, 'mass')
                            scope.UnitScope.assertSaysNoBaseUnit(self, model, 'mass', '2400.0', 'a derived unit holds a MASSUNIT other than the GRAM')
                        else:
                            self.assertBaseScaled(model, 'mass', mass, mass)
                        for name in ('time', 'temperature'):
                            self.assertBaseCompared(model, name)
                        self.assertUnitRefused(model, 'density', '700.0')
                        if plain:
                            self.assertCompared(model, 'flow', '0.5', '1.5')

    def test_a_mass_attribute_beside_a_gram_inside_a_derived_unit(self):
        """A plain-number IfcMassMeasure attribute, where the schema has one, follows the mass property."""
        given = {'IfcMassMeasure': (lambda a: 2400.0), 'IfcTimeMeasure': (lambda a: 60.0)}
        for schema in SCHEMAS:
            model, found = measures.SchemaMeasures.author_measures(
                self, 'gram-inside-attributes', schema, False, lambda a: (scope.plain_si(a), a.assign(base_units.gram_density(a))), given)
            self.assertIn('IfcTimeMeasure', found, f'{schema}: found {sorted(found)}')
            for measure, (entity, attribute) in found.items():
                literal = repr(given[measure](None))
                with self.subTest(schema=schema, measure=measure, entity=entity, attribute=attribute):
                    self.assertValue(model, entity, None, attribute, literal)
                    self.assertValue(model, entity, None, attribute, '1e9', found=False)


def bare_real_attribute(schema):
    """(entity, attribute) of the first concrete entity, by name, storing a scalar attribute of the simple type REAL, or None."""
    for entity in sorted((d for d in declared(schema).declarations() if d.as_entity()), key=lambda d: d.name()):
        entity = entity.as_entity()
        if entity.is_abstract() or measures._below(entity, 'IfcPhysicalQuantity'):
            continue
        derived = list(entity.derived())
        for index, attribute in enumerate(entity.all_attributes()):
            kind = attribute.type_of_attribute()
            plain = not kind.as_named_type() and not getattr(kind, 'as_aggregation_type', lambda: True)()
            simple = getattr(kind, 'as_simple_type', lambda: None)() if plain else None
            if simple and str(simple.declared_type()).lower() == 'real' and not derived[index]:
                return entity.name(), attribute.name()
    return None


# label -> (how a project in plain SI units is changed, whether numbers of any dimension are compared)
ANY_DIMENSION = {
    'Celsius inside a derived unit beside the kelvin': (lambda a: a.assign(base_units.celsius_transmittance(a)), True),
    'Celsius inside a derived unit without kelvin': (lambda a: (a.assign(base_units.celsius_transmittance(a)), base_units.replace(a, TEMPERATURE_UNIT, None)), False),
    'degrees Celsius': (celsius, False),
}


class NumbersBesideCelsiusInsideADerivedUnit(conversions.Case):
    def test_numbers_of_any_dimension_are_compared_beside_derived_only_celsius_and_the_kelvin(self):
        """Degrees Celsius only inside a derived unit (watts per square metre and degree Celsius) beside the kelvin of the project
        measure differences, as kelvin do: IfcSweptDiskSolid.StartParam (IfcParameterValue), the NumberValue of an
        IfcQuantityNumber (IfcNumericMeasure) and a bare REAL attribute, where a schema has one, are compared; without the
        kelvin, or with degrees Celsius as the project unit, they are refused."""
        for schema in SCHEMAS:
            real = bare_real_attribute(schema)
            for label, (how, compared) in ANY_DIMENSION.items():
                def fill(a, how=how):
                    scope.plain_si(a)
                    how(a)
                    a.file.create_entity('IfcSweptDiskSolid', Radius=0.1, StartParam=0.5)
                    if a.schema == 'IFC4X3':
                        a.file.create_entity('IfcQuantityNumber', Name='n', NumberValue=2.0)
                    if real:
                        a.file.create_entity(real[0], **{real[1]: 0.75})
                model = self.author(f'any-dimension-{label.replace(" ", "-")}', fill, schema)
                places = [('IFCSWEPTDISKSOLID', None, 'StartParam', 0.5)] + ([('IFCQUANTITYNUMBER', 'n', 'NumberValue', 2.0)] if schema == 'IFC4X3' else [])
                places += [(real[0].upper(), None, real[1], 0.75)] if real else []
                for entity, selector, attribute, stored in places:
                    with self.subTest(schema=schema, project=label, entity=entity, attribute=attribute):
                        if compared:
                            self.assertValue(model, entity, selector, attribute, repr(stored))
                            self.assertValue(model, entity, selector, attribute, repr(stored + 1), found=False)
                        else:
                            self.assertAttributeRefused(model, entity, selector, attribute, repr(stored))


# Stand-ins for the schema declarations _attribute_type reads, to give an attribute a defined type over a base measure.
class _Named:
    def __init__(self, declaration):
        self._declaration = declaration

    def declared_type(self):
        return self._declaration


class _Parameter:
    def __init__(self, declaration):
        self._named = _Named(declaration) if declaration else None

    def as_named_type(self):
        return self._named


class _Type:
    """TYPE name = over; `over` None for a simple type such as REAL."""

    def __init__(self, name, over=None):
        self._name, self._over = name, over

    def name(self):
        return self._name

    def as_type_declaration(self):
        return self

    def declared_type(self):
        return _Parameter(self._over)


class _Attribute:
    def __init__(self, name, declaration):
        self._name, self._declaration = name, declaration

    def name(self):
        return self._name

    def type_of_attribute(self):
        return _Parameter(self._declaration)


class _Declared:
    def __init__(self, *attributes):
        self._attributes = attributes

    def all_attributes(self):
        return list(self._attributes)


class DefinedTypes(unittest.TestCase):
    """No schema has a defined type over a mass, time or temperature measure today; stand-ins give one."""

    def setUp(self):
        self.ids = base.load('bim_ids_check', base.CHECKER)

    @staticmethod
    def si(unit_type, name, prefix=None):
        return conversions._Entity('IfcSIUnit', ('IfcNamedUnit',), UnitType=unit_type, Name=name, Prefix=prefix)

    def test_a_defined_type_over_a_base_measure_is_converted_as_its_measure(self):
        """TYPE IfcLoadMass = IfcMassMeasure and so on: 2400 in a gram project are 2.4 kg, 2 in an hour project 7200 s and 293
        in a millikelvin project 0.293 K, two defined types deep as one, never compared as stored."""
        model = conversions._Entity('IfcProject', schema='IFC4', schema_identifier='IFC4')
        exponents = conversions._Entity('IfcDimensionalExponents', LengthExponent=0, MassExponent=0, TimeExponent=1, ElectricCurrentExponent=0,
                                        ThermodynamicTemperatureExponent=0, AmountOfSubstanceExponent=0, LuminousIntensityExponent=0)
        hours = conversions._Entity('IfcConversionBasedUnit', ('IfcNamedUnit',), UnitType='TIMEUNIT', Name='HOUR', Dimensions=exponents,
                                    ConversionFactor=conversions._Entity('IfcMeasureWithUnit', ValueComponent=conversions._Entity('IfcTimeMeasure', wrappedValue=3600.0),
                                                                         UnitComponent=self.si('TIMEUNIT', 'SECOND')))
        metre = self.si('LENGTHUNIT', 'METRE')
        for measure, unit, stored, expected in [('IfcMassMeasure', self.si('MASSUNIT', 'GRAM'), 2400.0, 2.4), ('IfcTimeMeasure', hours, 2.0, 7200.0),
                                                (TEMPERATURE, self.si(TEMPERATURE_UNIT, 'KELVIN', 'MILLI'), 293.0, 0.293)]:
            over = _Type(measure)
            for depth, declaration in [(1, _Type('IfcOwn' + measure[3:], over)), (2, _Type('IfcOwnOwn' + measure[3:], _Type('IfcOwn' + measure[3:], over)))]:
                entity = _Declared(_Attribute('Value', declaration))
                element = conversions._Entity('IfcStandIn')
                with self.subTest(measure=measure, depth=depth), mock.patch.object(self.ids, '_entity', lambda schema, name: entity):
                    kind = self.ids._attribute_type(model, element, 'Value')
                    self.assertEqual(measure.upper(), kind, f'{measure} {depth} deep read as {kind}')
                    units = self.ids._Units([metre, unit])
                    got = units.attribute_value(element, 'Value', stored, lambda: self.ids._attribute_type(model, element, 'Value'), 'x')
                    self.assertAlmostEqual(expected, got, delta=1e-9 * expected, msg=f'{measure} {depth} deep: {got}')

    def test_every_attribute_of_the_schemas_reads_as_the_converted_measure_it_is_defined_over(self):
        """Over the schemas themselves: an attribute whose type is, or is defined over, a length, area, volume, plane-angle,
        mass, time or temperature measure reads as that measure."""
        try:
            import ifcopenshell  # noqa: F401
        except ImportError:
            self.skipTest('IfcOpenShell is not installed')
        converted = {m for m in self.ids._SCALED_MEASURES} | {m for m in self.ids._BASE_MEASURES}
        for schema in self.ids.IFC_VERSIONS:
            model = conversions._Entity('IfcProject', schema=schema, schema_identifier=schema)
            wrong, checked = [], 0
            for declaration in declared(schema).declarations():
                entity = declaration.as_entity()
                if not entity:
                    continue
                seen = set()
                for attribute in entity.all_attributes():
                    named = attribute.type_of_attribute().as_named_type()
                    if not named or attribute.name() in seen:
                        continue
                    seen.add(attribute.name())
                    chain, current = [], named.declared_type()
                    while current is not None:
                        chain.append(current.name().upper())
                        if chain[-1] in converted or not current.as_type_declaration():
                            break
                        inner = current.as_type_declaration().declared_type().as_named_type()
                        current = inner.declared_type() if inner else None
                    if chain[-1] not in converted:
                        continue
                    checked += 1
                    got = self.ids._attribute_type(model, conversions._Entity(entity.name()), attribute.name())
                    if got != chain[-1]:
                        wrong.append(f'{entity.name()}.{attribute.name()} ({" > ".join(chain)}) read as {got}')
            with self.subTest(schema=schema):
                self.assertTrue(checked, f'{schema}: no attribute of a converted measure')
                self.assertEqual([], wrong[:20], f'{schema}: {len(wrong)} of {checked}')


class StandIns(unittest.TestCase):
    """The rules of P10-136 on stand-ins for project units: they need no IfcOpenShell, so they run everywhere."""

    def setUp(self):
        self.ids = base.load('bim_ids_check', base.CHECKER)
        self.shared = scope.SharedAsStoredRule()
        self.shared.ids = self.ids

    def si(self, unit_type, name, prefix=None):
        return scope.SharedAsStoredRule.si(unit_type, name, prefix)

    def gram_density(self):
        elements = [conversions._Entity('IfcDerivedUnitElement', Unit=unit, Exponent=exponent)
                    for unit, exponent in [(self.si('MASSUNIT', 'GRAM'), 1), (self.si('LENGTHUNIT', 'METRE'), -3)]]
        return conversions._Entity('IfcDerivedUnit', Elements=elements, UnitType='MASSDENSITYUNIT')

    def delta(self, units, stored, entity=LOAD, name='DeltaTConstant'):
        return units.attribute_value(conversions._Entity(entity), name, stored, lambda: TEMPERATURE.upper(), 'x')

    def test_a_temperature_difference_in_degrees_celsius(self):
        for given, expected in [((('DEGREE_CELSIUS', None),), 20.0), ((('KELVIN', None), ('DEGREE_CELSIUS', None)), 20.0),
                                ((('KELVIN', 'MILLI'),), 0.02), ((('KELVIN', None),), 20.0)]:
            units = self.shared.units(*given)
            for name in ('DeltaTConstant', 'DeltaTY', 'DeltaTZ', 'DeltaT_Constant'):
                with self.subTest(units=given, attribute=name):
                    self.assertAlmostEqual(expected, self.delta(units, 20.0, name=name), delta=1e-12)
        with self.assertRaises(self.ids.IdsError) as caught:  # an absolute temperature attribute of another entity
            self.delta(self.shared.units(('DEGREE_CELSIUS', None)), 3000.0, entity='IfcLightSourceGoniometric', name='ColourTemperature')
        self.assertIn('degrees Celsius do not count from absolute zero', caught.exception.message)

    def test_a_gram_inside_a_derived_unit_leaves_the_kilogram_of_the_project(self):
        units = self.shared.units(('KELVIN', None), extra=[self.gram_density()])
        self.assertTrue(units._as_stored('IFCMASSMEASURE'))
        self.assertEqual(2400.0, self.shared.value(units, 'IfcMassMeasure', 2400.0))
        self.assertFalse(units._as_stored('IFCMASSDENSITYMEASURE'))
        self.assertTrue(units._as_stored('IFCVOLUMETRICFLOWRATEMEASURE'))
        self.assertFalse(units._as_stored(''))  # a number of any dimension may hold mass
        self.assertAlmostEqual(0.0024, self.shared.value(self.shared.units(('KELVIN', None), mass=('GRAM', 'MILLI'), extra=[self.gram_density()]),
                                                         'IfcMassMeasure', 2400.0), delta=1e-15)
        without = self.ids._Units([self.si('LENGTHUNIT', 'METRE'), self.gram_density()])
        self.assertFalse(without._as_stored('IFCMASSMEASURE'))
        with self.assertRaises(self.ids.IdsError) as caught:
            self.shared.value(without, 'IfcMassMeasure', 2400.0)
        self.assertIn('a derived unit holds a MASSUNIT other than the GRAM', caught.exception.message)

    def test_numbers_of_any_dimension_beside_derived_only_celsius_and_the_kelvin(self):
        for kind in ('', 'IFCNUMERICMEASURE', 'IFCPARAMETERVALUE'):
            with self.subTest(kind=kind):
                self.assertTrue(self.shared.rule(('KELVIN', None), extra=[self.shared.celsius_inside()])(kind))
                self.assertFalse(self.shared.rule(extra=[self.shared.celsius_inside()])(kind))  # no kelvin beside them
                self.assertFalse(self.shared.rule(('KELVIN', None), ('DEGREE_CELSIUS', None))(kind))


if __name__ == '__main__':
    unittest.main()
