"""The own Unit of an IDS property value, and complex properties (P10-129), on models authored with IfcOpenShell."""
import json
import unittest

import test_ids as base
import test_ids_partof as partof
import test_ids_quantities as quantities

SCHEMAS = quantities.SCHEMAS


class UnitAuthor(quantities.QuantityAuthor):
    def single(self, kind, value, unit=None, name='X'):
        return self.file.create_entity('IfcPropertySingleValue', Name=name, NominalValue=self.file.create_entity(kind, value), Unit=unit)

    def props(self, *properties):
        return self.new('IfcPropertySet', 'P', HasProperties=properties)

    def foot(self):
        size = self.file.create_entity('IfcMeasureWithUnit', ValueComponent=self.file.create_entity('IfcLengthMeasure', 0.3048),
                                       UnitComponent=self.unit('LENGTHUNIT', 'METRE'))
        return self.file.create_entity('IfcConversionBasedUnit', Dimensions=self.file.create_entity('IfcDimensionalExponents', 1, 0, 0, 0, 0, 0, 0),
                                       UnitType='LENGTHUNIT', Name='FOOT', ConversionFactor=size)

    def percent(self):
        return self.file.create_entity('IfcContextDependentUnit', Dimensions=self.file.create_entity('IfcDimensionalExponents', 0, 0, 0, 0, 0, 0, 0),
                                       UnitType='USERDEFINED', Name='percent')

    def density(self, mass_prefix):
        elements = [self.file.create_entity('IfcDerivedUnitElement', Unit=unit, Exponent=exponent)
                    for unit, exponent in [(self.unit('MASSUNIT', 'GRAM', mass_prefix), 1), (self.unit('LENGTHUNIT', 'METRE'), -3)]]
        return self.file.create_entity('IfcDerivedUnit', Elements=elements, UnitType='MASSDENSITYUNIT')

    def currency(self, code):
        return self.file.create_entity('IfcMonetaryUnit', Currency=code)

    def assign(self, *units):
        assignment = self.file.by_type('IfcUnitAssignment')[0]
        assignment.Units = [*assignment.Units, *units]


# name -> (type, stored value, its own unit, the SI value)
COMPARED = {
    'metres': ('IfcLengthMeasure', 3.0, lambda a: a.unit('LENGTHUNIT', 'METRE'), '3'),
    'kilometres': ('IfcLengthMeasure', 3.0, lambda a: a.unit('LENGTHUNIT', 'METRE', 'KILO'), '3000'),
    'millimetres': ('IfcPositiveLengthMeasure', 3000.0, lambda a: a.unit('LENGTHUNIT', 'METRE', 'MILLI'), '3'),
    'square millimetres': ('IfcAreaMeasure', 2e6, lambda a: a.unit('AREAUNIT', 'SQUARE_METRE', 'MILLI'), '2'),
    'cubic metres': ('IfcVolumeMeasure', 1.5, lambda a: a.unit('VOLUMEUNIT', 'CUBIC_METRE'), '1.5'),
    'kilograms': ('IfcMassMeasure', 2400.0, lambda a: a.unit('MASSUNIT', 'GRAM', 'KILO'), '2400'),
    'grams': ('IfcMassMeasure', 2400.0, lambda a: a.unit('MASSUNIT', 'GRAM'), '2.4'),  # scaled by its prefix (P10-135)
    'seconds': ('IfcTimeMeasure', 60.0, lambda a: a.unit('TIMEUNIT', 'SECOND'), '60'),
    'pascals': ('IfcPressureMeasure', 50.0, lambda a: a.unit('PRESSUREUNIT', 'PASCAL'), '50'),
    'kelvin': ('IfcThermodynamicTemperatureMeasure', 293.0, lambda a: a.unit('THERMODYNAMICTEMPERATUREUNIT', 'KELVIN'), '293'),
    'kilograms per cubic metre': ('IfcMassDensityMeasure', 700.0, lambda a: a.density('KILO'), '700'),
    'real in metres': ('IfcReal', 7.0, lambda a: a.unit('LENGTHUNIT', 'METRE'), '7'),
    'text': ('IfcLabel', 'A1', lambda a: a.unit('LENGTHUNIT', 'METRE', 'MILLI'), 'A1'),
    'feet': ('IfcLengthMeasure', 3.0, lambda a: a.foot(), '0.9144'),  # a conversion-based unit over the metre (P10-132)
}
REFUSED = {
    'length in an area unit': ('IfcLengthMeasure', 3.0, lambda a: a.unit('AREAUNIT', 'SQUARE_METRE'), '3'),
    'length in a currency': ('IfcLengthMeasure', 3.0, lambda a: a.currency('EUR'), '3'),
    'time in kilograms': ('IfcTimeMeasure', 60.0, lambda a: a.unit('MASSUNIT', 'GRAM', 'KILO'), '60'),
    'kilopascals': ('IfcPressureMeasure', 50.0, lambda a: a.unit('PRESSUREUNIT', 'PASCAL', 'KILO'), '50'),
    'degrees Celsius': ('IfcThermodynamicTemperatureMeasure', 20.0, lambda a: a.unit('THERMODYNAMICTEMPERATUREUNIT', 'DEGREE_CELSIUS'), '20'),
    'grams per cubic metre': ('IfcMassDensityMeasure', 700.0, lambda a: a.density(None), '700'),
    # A type without a unit of its own: the unit changes what the number means, and nothing says how to convert it.
    'real in millimetres': ('IfcReal', 7.0, lambda a: a.unit('LENGTHUNIT', 'METRE', 'MILLI'), '7'),
    'real in grams': ('IfcReal', 7.0, lambda a: a.unit('MASSUNIT', 'GRAM'), '7'),
    'real in degrees Celsius': ('IfcReal', 7.0, lambda a: a.unit('THERMODYNAMICTEMPERATUREUNIT', 'DEGREE_CELSIUS'), '7'),
    'ratio in percent': ('IfcRatioMeasure', 50.0, UnitAuthor.percent, '50'),
    'integer in percent': ('IfcInteger', 50, UnitAuthor.percent, '50'),
}


class PropertyCase(quantities.QuantityCase):
    def author(self, label, fill, schema='IFC4', **units):
        a = UnitAuthor(schema, **units)
        fill(a)
        path = self.dir / f'{label}-{schema}.ifc'
        a.file.write(str(path))
        return schema, path, a.names

    def assertCompared(self, model, name, literal, wrong=None):
        self.assertParts(*model, 'IFCWALL', ['w'], ['w'], name, literal, None, 'P')
        if wrong:
            self.assertParts(*model, 'IFCWALL', ['w'], [], name, wrong, None, 'P')

    def assertUnitRefused(self, model, name, literal, pset='P'):
        self.assertRefused(*model[:2], 'IFC_UNSUPPORTED_UNIT', 'IFCWALL', name, literal, None, pset)


class OwnUnits(PropertyCase):
    def test_the_unit_of_a_property_replaces_the_project_unit(self):
        def fill(a):
            a.wall('w', a.props(*(a.single(kind, value, unit(a), name) for name, (kind, value, unit, _) in {**COMPARED, **REFUSED}.items())))
        for schema in SCHEMAS:
            for label, milli in [('m', False), ('mm', True)]:
                model = self.author(label, fill, schema, milli=milli)
                for name, (*_, literal) in COMPARED.items():
                    self.assertCompared(model, name, literal, '1e9')
                for name, (*_, literal) in REFUSED.items():
                    self.assertUnitRefused(model, name, literal)
                    self.assertCompared(model, name, None)  # no value, nothing to convert

    def test_every_measure_names_its_unit_as_the_schema_does(self):
        """Counts, ratios and the like have no unit type; a descriptive measure is a text."""
        import ifcopenshell
        for version in self.ids.IFC_VERSIONS:
            schema = ifcopenshell.ifcopenshell_wrapper.schema_by_name(version)
            units = {item for name in ('IfcUnitEnum', 'IfcDerivedUnitEnum') for item in schema.declaration_by_name(name).as_enumeration_type().enumeration_items()}
            measures = {d.name().upper() for d in schema.declarations() if d.as_type_declaration() and d.name().endswith('Measure')}
            wrong = sorted(m for m in measures - self.ids._UNITLESS - {'IFCDESCRIPTIVEMEASURE', 'IFCCONTEXTDEPENDENTMEASURE'} if self.ids._unit_type(m) not in units)
            with self.subTest(schema=version):
                if wrong:
                    self.fail(' '.join(m[3:-7] for m in wrong) + ' | ' + ' '.join(sorted(u for u in units - {self.ids._unit_type(m) for m in measures})))

    def test_thermal_conductivity_in_its_own_unit(self):
        def fill(a):
            elements = [a.file.create_entity('IfcDerivedUnitElement', Unit=unit, Exponent=exponent) for unit, exponent in [
                (a.unit('POWERUNIT', 'WATT'), 1), (a.unit('LENGTHUNIT', 'METRE'), -1), (a.unit('THERMODYNAMICTEMPERATUREUNIT', 'KELVIN'), -1)]]
            unit = a.file.create_entity('IfcDerivedUnit', Elements=elements, UnitType='THERMALCONDUCTANCEUNIT')
            a.wall('w', a.props(a.single('IfcThermalConductivityMeasure', 0.5, unit, 'lambda')))
        for schema in SCHEMAS:
            self.assertCompared(self.author('conductivity', fill, schema, milli=True), 'lambda', '0.5', '0.6')

    def test_a_count_in_a_unit_of_its_own_is_refused(self):
        def fill(a):
            a.wall('w', a.props(a.single('IfcCountMeasure', 2 if a.schema == 'IFC4X3' else 2.0, a.percent(), 'Layers')),
                   a.qto(a.quantity('Count', 2, 'Layers', a.percent())))
        for schema in SCHEMAS:
            model = self.author('count-unit', fill, schema)
            for pset in ['P', quantities.QTO]:
                self.assertUnitRefused(model, 'Layers', '2', pset)

    def test_an_amount_in_its_own_currency_is_compared_only_in_the_currency_of_the_project(self):
        def fill(a):
            a.wall('w', a.props(a.single('IfcMonetaryMeasure', 100.0, a.currency('EUR'), 'euros'), a.single('IfcMonetaryMeasure', 100.0, a.currency('USD'), 'dollars'),
                                a.single('IfcMonetaryMeasure', 100.0, a.unit('LENGTHUNIT', 'METRE'), 'metres'), a.single('IfcMonetaryMeasure', 100.0, None, 'plain')))

        def in_euros(a):
            fill(a)
            a.assign(a.currency('EUR'))
        for schema in SCHEMAS:
            for label, author, refused in [('euro', in_euros, ['dollars', 'metres']), ('no-currency', fill, ['euros', 'dollars', 'metres'])]:
                model = self.author(label, author, schema)
                for name in ['euros', 'dollars', 'metres', 'plain']:
                    if name in refused:
                        self.assertUnitRefused(model, name, '100')
                    else:
                        self.assertCompared(model, name, '100', '101')

    def test_a_project_in_degrees_celsius_refuses_temperatures_only(self):
        def fill(a):
            kelvin, celsius = (a.unit('THERMODYNAMICTEMPERATUREUNIT', name) for name in ('KELVIN', 'DEGREE_CELSIUS'))
            a.assign(celsius)
            a.wall('w', a.props(a.single('IfcThermodynamicTemperatureMeasure', 20.0, None, 'plain'), a.single('IfcThermodynamicTemperatureMeasure', 293.0, kelvin, 'kelvin'),
                                a.single('IfcTimeMeasure', 60.0, None, 'time')))
        for schema in SCHEMAS:
            model = self.author('celsius', fill, schema)
            self.assertUnitRefused(model, 'plain', '20')
            self.assertCompared(model, 'kelvin', '293', '20')
            self.assertCompared(model, 'time', '60', '61')

    def test_temperature_attributes_are_refused_in_a_project_in_degrees_celsius(self):
        """An absolute temperature attribute (BoilingPoint in IFC2X3, the ColourTemperature of a light source after it) is
        refused; DeltaTConstant, a change of temperature, the same in kelvin and in degrees Celsius, is compared (P10-136)."""
        def fill(scale):
            def author(a):
                a.assign(a.unit('THERMODYNAMICTEMPERATUREUNIT', scale))
                a.new('IfcDoor', 'd', OverallHeight=2.1)
                if a.schema == 'IFC2X3':
                    a.file.create_entity('IfcThermalMaterialProperties', Material=a.file.create_entity('IfcMaterial', Name='water'), BoilingPoint=100.0)
                else:
                    a.file.create_entity('IfcLightSourceGoniometric', ColourTemperature=100.0)
                    a.file.create_entity('IfcStructuralLoadTemperature', DeltaTConstant=100.0)
            return author
        for schema in SCHEMAS:
            kind, name = ('IFCTHERMALMATERIALPROPERTIES', 'BoilingPoint') if schema == 'IFC2X3' else ('IFCLIGHTSOURCEGONIOMETRIC', 'ColourTemperature')
            differences = [] if schema == 'IFC2X3' else [('IFCSTRUCTURALLOADTEMPERATURE', 'DeltaTConstant', '100', None)]
            for scale, want in [('KELVIN', None), ('DEGREE_CELSIUS', 'IFC_UNSUPPORTED_UNIT')]:
                model = self.author(f'attribute-{scale}', fill(scale), schema)
                for entity, attribute, literal, code in [(kind, name, '100', want), ('IFCDOOR', 'OverallHeight', '2.1', None), *differences]:
                    facet = f'<ids:attribute><ids:name>{partof.simple(attribute)}</ids:name><ids:value>{partof.simple(literal)}</ids:value></ids:attribute>'
                    with self.subTest(schema=schema, scale=scale, attribute=attribute):
                        report = self.report(*model[:2], base.requirement(facet), partof.applicability(entity, occurs='minOccurs="1" maxOccurs="unbounded"'))
                        self.assertEqual((code, 'invalid' if code else 'pass'), ((report['error'] or {}).get('code'), report['status']), json.dumps(report))


class ComplexProperties(PropertyCase):
    def test_complex_properties_are_refused_by_their_name_and_by_what_they_hold(self):
        def fill(a):
            def complex_property(name, *parts):
                return a.file.create_entity('IfcComplexProperty', Name=name, UsageName='layer', HasProperties=parts)
            inner = complex_property('Inner', a.single('IfcReal', 1.0, None, 'Depth'))
            a.wall('w', a.props(a.single('IfcReal', 3.0, None, 'Length'), complex_property('Layer', a.single('IfcReal', 1.0, None, 'Width'), inner)))
        for schema in SCHEMAS:
            model = self.author('complex-property', fill, schema)
            for name in ['Layer', 'Width', 'Inner', 'Depth', partof.strings(('pattern', '.*'))]:
                self.assertRefused(*model[:2], 'IFC_UNSUPPORTED_PROPERTY_KIND', 'IFCWALL', name, None, None, 'P')
            self.assertCompared(model, 'Length', '3', '1')
            self.assertParts(*model, 'IFCWALL', ['w'], [], 'Height', None, None, 'P')


if __name__ == '__main__':
    unittest.main()
