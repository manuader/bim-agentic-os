"""IDS property facet on quantity sets (P10-128), on IFC2X3, IFC4 and IFC4X3 models authored with IfcOpenShell."""
import json
import unittest

import test_ids as base
import test_ids_partof as partof

QTO = 'Qto_WallBaseQuantities'
SCHEMAS = ('IFC2X3', 'IFC4', 'IFC4X3')
# Quantity kind -> (name used here, unit type, SI unit, power of the length prefix, dataType)
KINDS = {
    'Length': ('Length', 'LENGTHUNIT', 'METRE', 1, 'IFCLENGTHMEASURE'),
    'Area': ('NetSideArea', 'AREAUNIT', 'SQUARE_METRE', 2, 'IFCAREAMEASURE'),
    'Volume': ('NetVolume', 'VOLUMEUNIT', 'CUBIC_METRE', 3, 'IFCVOLUMEMEASURE'),
    'Count': ('Layers', None, None, 0, 'IFCCOUNTMEASURE'),
    'Weight': ('NetWeight', 'MASSUNIT', 'GRAM', 0, 'IFCMASSMEASURE'),
    'Time': ('CuringTime', 'TIMEUNIT', 'SECOND', 0, 'IFCTIMEMEASURE'),
}
SMALL = {'Length': 3, 'Area': 6, 'Volume': 1.5, 'Count': 2, 'Weight': 2400, 'Time': 3600}
LARGE = {'Length': 5, 'Area': 10, 'Volume': 2.5, 'Count': 4, 'Weight': 4000, 'Time': 7200}


class QuantityAuthor(partof.Author):
    """`milli` gives the project millimetre lengths, areas and volumes; `gram` a mass unit without prefix; `only` these unit types."""

    def __init__(self, schema, milli=False, gram=False, only=None):
        super().__init__(schema)
        self.schema = schema
        self.scale = 1000.0 if milli else 1.0
        units = [self.unit(kind, name, 'MILLI' if milli and power else 'KILO' if name == 'GRAM' and not gram else None)
                 for _, kind, name, power, _ in KINDS.values() if kind and (only is None or kind in only)]
        self.new('IfcProject', 'p', UnitsInContext=self.file.create_entity('IfcUnitAssignment', Units=units))

    def unit(self, kind, name, prefix=None):
        return self.file.create_entity('IfcSIUnit', UnitType=kind, Name=name, Prefix=prefix)

    def quantity(self, kind, value, name=None, unit=None):
        """`value` is written as given; IfcCountMeasure is NUMBER before IFC4X3 and INTEGER in it."""
        value = int(value) if kind == 'Count' and self.schema == 'IFC4X3' else float(value)
        return self.file.create_entity(f'IfcQuantity{kind}', Name=name or KINDS[kind][0], Unit=unit, **{f'{kind}Value': value})

    def quantities(self, values):
        return self.qto(*(self.quantity(kind, value * self.scale ** KINDS[kind][3]) for kind, value in values.items()))

    def qto(self, *quantities, name=QTO):
        return self.new('IfcElementQuantity', name, Quantities=quantities)

    def pset(self, kind, value, name, pset=QTO):
        value = self.file.create_entity('IfcPropertySingleValue', Name=name, NominalValue=self.file.create_entity(kind, value))
        return self.new('IfcPropertySet', pset, HasProperties=[value])

    def wall(self, name, *definitions, inherited=()):
        wall = self.new('IfcWall', name)
        for definition in definitions:
            self.new('IfcRelDefinesByProperties', RelatedObjects=[wall], RelatingPropertyDefinition=definition)
        if inherited:
            kind = self.new('IfcWallType', f'{name}-type', PredefinedType='STANDARD', HasPropertySets=inherited)
            self.new('IfcRelDefinesByType', RelatedObjects=[wall], RelatingType=kind)
        return wall


class QuantityCase(partof.ModelCase):
    def usages(self, entity, name, value=None, data_type=None, qto=QTO):
        """The same facet as applicability filter, requirement and prohibition."""
        def part(tag, content):
            return f'<ids:{tag}>{content if content.startswith("<") else partof.simple(content)}</ids:{tag}>'

        def facet(cardinality=None):
            attributes = (f' cardinality="{cardinality}"' if cardinality else '') + (f' dataType="{data_type}"' if data_type else '')
            return f'<ids:property{attributes}>{part("propertySet", qto)}{part("baseName", name)}{part("value", value) if value else ""}</ids:property>'
        return {'applicability': ('', partof.applicability(entity, facet()))} | {
            c: (base.requirement(facet(c)), partof.applicability(entity)) for c in ('required', 'prohibited')}

    def assertMatches(self, model, everyone, every, some, *facet):
        """`every` = walls where all the matches satisfy the facet, as a requirement or filter asks; `some` = where at least
        one does, which is what a prohibition (of the facet or of the specification) looks for."""
        schema, path, names = model
        usages = self.usages('IFCWALL', *facet)
        filtered = usages['applicability'][1]
        usages['prohibited specification'] = '', filtered.replace('maxOccurs="unbounded"', 'maxOccurs="0"')
        for usage, (body, applies) in usages.items():
            with self.subTest(facet=facet, usage=usage):
                report = self.report(schema, path, body, applies)
                self.assertIsNone(report['error'], json.dumps(report['error']))
                entry = report['specifications'][0]
                if usage == 'applicability':
                    self.assertEqual(len(every), entry['applicable_count'])
                    continue
                failing = set(everyone) - set(every) if usage == 'required' else set(some)
                self.assertEqual(sorted(failing), sorted(names[f['global_id']] for f in entry['failures']))

    def author(self, label, fill, schema='IFC4', **units):
        a = QuantityAuthor(schema, **units)
        fill(a)
        path = self.dir / f'{label}-{schema}.ifc'
        a.file.write(str(path))
        return schema, path, a.names


def build(a):
    a.wall('small', a.quantities(SMALL))
    a.wall('large', a.quantities(LARGE))
    a.wall('inherited', inherited=[a.quantities(SMALL)])
    a.wall('overridden', a.quantities(LARGE), inherited=[a.quantities(SMALL)])
    a.wall('none')


WALLS = ['small', 'large', 'inherited', 'overridden', 'none']
SMALL_WALLS = ['small', 'inherited']
WITH_QUANTITIES = ['small', 'large', 'inherited', 'overridden']


class QuantitySets(QuantityCase):
    @classmethod
    def setUpClass(cls):
        super().setUpClass()
        cls.models = [cls.author(cls, label, build, schema, milli=milli)
                      for schema in SCHEMAS for label, milli in [('m', False), ('mm', True)]]
        cls.metre, cls.milli = cls.models[::2], cls.models[1::2]

    def assertWalls(self, want, *facet, models=None):
        for model in models or self.models:
            self.assertParts(*model, 'IFCWALL', WALLS, want, *facet)

    def test_names(self):
        for name, *_ in KINDS.values():
            self.assertWalls(WITH_QUANTITIES, name)
        self.assertWalls([], 'Height')
        self.assertWalls([], 'Length', None, None, 'Qto_Other')
        self.assertWalls(WITH_QUANTITIES, partof.strings(('pattern', 'Net.*')), None, None, partof.strings(('pattern', 'Qto_.*')))

    def test_values_are_si(self):
        for kind in ['Length', 'Area', 'Volume', 'Count']:
            self.assertWalls(SMALL_WALLS, KINDS[kind][0], str(SMALL[kind]))
            self.assertWalls(['large', 'overridden'], KINDS[kind][0], str(LARGE[kind]))
        self.assertWalls([], 'Length', '3000')
        self.assertWalls(['large', 'overridden'], 'NetSideArea', '<xs:restriction base="xs:double"><xs:minExclusive value="6"/></xs:restriction>')
        self.assertWalls(SMALL_WALLS, 'Layers', '<xs:restriction base="xs:integer"><xs:enumeration value="2"/></xs:restriction>')

    def test_weight_and_time_in_their_si_base_units(self):
        """As for mass and time properties: compared as stored where the project gives them the kilogram and the second, which
        both projects here do, millimetre lengths included (P10-133)."""
        for kind in ['Weight', 'Time']:
            name = KINDS[kind][0]
            self.assertWalls(SMALL_WALLS, name, str(SMALL[kind]))
            self.assertWalls(['large', 'overridden'], name, str(LARGE[kind]))

    def test_data_types(self):
        for name, *_, data_type in KINDS.values():
            self.assertWalls(WITH_QUANTITIES, name, None, data_type)
            self.assertWalls([], name, None, 'IFCREAL')
        self.assertWalls(SMALL_WALLS, 'Length', '3', 'IfcLengthMeasure')
        self.assertWalls([], 'Length', '3', 'IFCAREAMEASURE')
        self.assertWalls([], 'Length', None, 'IFCPOSITIVELENGTHMEASURE')

    def test_there_is_no_weight_measure(self):
        for schema, path, _ in self.models:
            self.assertRefused(schema, path, 'IDS_UNKNOWN_DATA_TYPE', 'IFCWALL', 'NetWeight', None, 'IFCWEIGHTMEASURE')


class QuantityDetails(QuantityCase):
    def test_counts_are_exact(self):
        def fill(a):
            for name, value in [('exact', 5000000), ('next', 5000001)]:
                a.wall(name, a.qto(a.quantity('Count', value)))
        for schema in SCHEMAS:
            self.assertParts(*self.author('count', fill, schema), 'IFCWALL', ['exact', 'next'], ['exact'], 'Layers', '5000000')

    def test_a_property_and_a_quantity_of_one_name_both_count(self):
        def fill(a):
            for name, prop, quantity in [('both', 3.0, 3), ('property', 3.0, 5), ('quantity', 5.0, 3)]:
                a.wall(name, a.pset('IfcLengthMeasure', prop, 'Length'), a.qto(a.quantity('Length', quantity)))
                a.wall(f'{name}-swapped', a.qto(a.quantity('Length', quantity)), a.pset('IfcLengthMeasure', prop, 'Length'))
        everyone = [name + end for name in ('both', 'property', 'quantity') for end in ('', '-swapped')]
        self.assertMatches(self.author('same-name', fill), everyone, ['both', 'both-swapped'], everyone, 'Length', '3')

    def test_one_of_several_matching_property_sets_breaks_a_prohibition(self):
        def fill(a):
            for name, first, second in [('both', 3.0, 3.0), ('first', 3.0, 5.0), ('second', 5.0, 3.0), ('neither', 5.0, 5.0)]:
                a.wall(name, a.pset('IfcLengthMeasure', first, 'Width', 'Pset_A'), a.pset('IfcReal', second, 'Width', 'Pset_B'))
        everyone = ['both', 'first', 'second', 'neither']
        sets = partof.strings(('pattern', 'Pset_.*'))
        model = self.author('several-sets', fill)
        self.assertMatches(model, everyone, ['both'], ['both', 'first', 'second'], 'Width', '3', None, sets)
        # Value and dataType must hold for the same property.
        self.assertMatches(model, everyone, [], ['both', 'first'], 'Width', '3', 'IFCLENGTHMEASURE', sets)
        self.assertMatches(model, everyone, [], ['both', 'second'], 'Width', '3', 'IFCREAL', sets)

    def test_complex_quantities_are_refused_by_their_name_and_by_what_they_hold(self):
        def fill(a):
            def complex_quantity(name, *parts):
                return a.file.create_entity('IfcPhysicalComplexQuantity', Name=name, Discrimination='layer', HasQuantities=parts)
            inner = complex_quantity('Inner', a.quantity('Length', 1, 'Depth'))
            a.wall('w', a.qto(a.quantity('Length', 3), complex_quantity('Layer', a.quantity('Length', 1, 'Width'), inner)))
        for schema in SCHEMAS:
            model = self.author('complex', fill, schema)
            for name in ['Layer', 'Width', 'Inner', 'Depth', partof.strings(('pattern', '.*'))]:
                self.assertRefused(*model[:2], 'IFC_UNSUPPORTED_PROPERTY_KIND', 'IFCWALL', name)
            self.assertParts(*model, 'IFCWALL', ['w'], ['w'], 'Length', '3')
            self.assertParts(*model, 'IFCWALL', ['w'], [], 'Height')

    def test_quantities_of_another_kind_are_refused(self):
        def fill(a):
            a.wall('w', a.qto(a.file.create_entity('IfcQuantityNumber', Name='Ratio', NumberValue=0.5), a.quantity('Length', 3)))
        model = self.author('number', fill, 'IFC4X3')
        self.assertRefused(*model[:2], 'IFC_UNSUPPORTED_PROPERTY_KIND', 'IFCWALL', 'Ratio')
        self.assertParts(*model, 'IFCWALL', ['w'], ['w'], 'Length', '3')

    def test_the_unit_of_a_quantity_replaces_the_project_unit(self):
        def fill(a):
            def foot():
                size = a.file.create_entity('IfcMeasureWithUnit', ValueComponent=a.file.create_entity('IfcLengthMeasure', 0.3048),
                                            UnitComponent=a.unit('LENGTHUNIT', 'METRE'))
                return a.file.create_entity('IfcConversionBasedUnit', Dimensions=a.file.create_entity('IfcDimensionalExponents', 1, 0, 0, 0, 0, 0, 0),
                                            UnitType='LENGTHUNIT', Name='FOOT', ConversionFactor=size)
            a.wall('w', a.qto(a.quantity('Length', 3, 'metres', a.unit('LENGTHUNIT', 'METRE')),
                              a.quantity('Length', 3, 'kilometres', a.unit('LENGTHUNIT', 'METRE', 'KILO')),
                              a.quantity('Area', 6, 'square metres', a.unit('AREAUNIT', 'SQUARE_METRE')),
                              a.quantity('Weight', 2400, 'kilograms', a.unit('MASSUNIT', 'GRAM', 'KILO')),
                              a.quantity('Time', 60, 'seconds', a.unit('TIMEUNIT', 'SECOND')),
                              a.quantity('Length', 3, 'feet', foot()),
                              a.quantity('Length', 3, 'area unit', a.unit('AREAUNIT', 'SQUARE_METRE')),
                              a.quantity('Weight', 2400, 'grams', a.unit('MASSUNIT', 'GRAM'))))
        for schema in SCHEMAS:
            for label, milli in [('own-m', False), ('own-mm', True)]:
                model = self.author(label, fill, schema, milli=milli)
                for name, literal in [('metres', '3'), ('kilometres', '3000'), ('square metres', '6'), ('kilograms', '2400'), ('seconds', '60'), ('feet', '0.9144'),
                                      ('grams', '2.4')]:  # grams scaled by their prefix (P10-135)
                    self.assertParts(*model, 'IFCWALL', ['w'], ['w'], name, literal)
                self.assertParts(*model, 'IFCWALL', ['w'], [], 'grams', '2400')
                for name, literal in [('area unit', '3')]:
                    self.assertRefused(*model[:2], 'IFC_UNSUPPORTED_UNIT', 'IFCWALL', name, literal)



class PartialUnits(QuantityCase):
    """A unit that is missing or unusual decides only about the measures that need it."""

    WITH_MASS = {'IfcMassMeasure': 2400.0, 'IfcMassDensityMeasure': 700.0, 'IfcPressureMeasure': 50.0, 'IfcThermalTransmittanceMeasure': 0.25}
    WITHOUT_MASS = {'IfcTimeMeasure': 60.0, 'IfcPlaneAngleMeasure': 1.5, 'IfcThermodynamicTemperatureMeasure': 293.0,
                    'IfcVolumetricFlowRateMeasure': 0.5, 'IfcLengthMeasure': 3.0, 'IfcReal': 7.0}

    def fill(self, a):
        a.wall('w', a.quantities(SMALL), *(a.pset(kind, value, kind, 'P') for kind, value in {**self.WITH_MASS, **self.WITHOUT_MASS}.items()))
        a.new('IfcDoor', 'd', OverallHeight=2.1)

    def attribute(self, model, entity, name, literal):
        """(error code, status) of a required attribute value."""
        facet = (f'<ids:attribute><ids:name>{partof.simple(name)}</ids:name><ids:value>{partof.simple(literal)}</ids:value></ids:attribute>')
        report = self.report(*model[:2], base.requirement(facet), partof.applicability(entity))
        return (report['error'] or {}).get('code'), report['status']

    def assertMassRefused(self, model, mass=True):
        """The measures that may hold mass are refused; `mass`: the mass measure too, not only those derived from it."""
        for kind, value in self.WITH_MASS.items():
            if mass or kind != 'IfcMassMeasure':
                self.assertRefused(*model[:2], 'IFC_UNSUPPORTED_UNIT', 'IFCWALL', kind, str(value), None, 'P')
        if mass:
            self.assertRefused(*model[:2], 'IFC_UNSUPPORTED_UNIT', 'IFCWALL', 'NetWeight', '2400')
            self.assertEqual(('IFC_UNSUPPORTED_UNIT', 'invalid'), self.attribute(model, 'IFCQUANTITYWEIGHT', 'WeightValue', '2400'))

    def assertOthersCompared(self, model):
        for kind, value in self.WITHOUT_MASS.items():
            self.assertParts(*model, 'IFCWALL', ['w'], ['w'], kind, str(value), None, 'P')
            self.assertParts(*model, 'IFCWALL', ['w'], [], kind, str(value + 1), None, 'P')
        for kind in ['Length', 'Area', 'Volume', 'Count', 'Time']:
            self.assertParts(*model, 'IFCWALL', ['w'], ['w'], KINDS[kind][0], str(SMALL[kind]))
        self.assertEqual((None, 'pass'), self.attribute(model, 'IFCDOOR', 'OverallHeight', '2.1'))
        self.assertEqual((None, 'fail'), self.attribute(model, 'IFCDOOR', 'OverallHeight', '2.2'))
        self.assertEqual((None, 'pass'), self.attribute(model, 'IFCQUANTITYLENGTH', 'LengthValue', '3'))

    def test_a_gram_project_refuses_only_measures_derived_from_mass(self):
        """The mass measure itself is scaled by the prefix of the gram (P10-135): 2400 g are 2.4 kg."""
        for schema in SCHEMAS:
            model = self.author('gram', self.fill, schema, gram=True)
            self.assertMassRefused(model, mass=False)
            self.assertOthersCompared(model)
            for literal, found in [('2.4', ['w']), ('2400', [])]:
                self.assertParts(*model, 'IFCWALL', ['w'], found, 'IfcMassMeasure', literal, None, 'P')
                self.assertParts(*model, 'IFCWALL', ['w'], found, 'NetWeight', literal)
                self.assertEqual((None, 'pass' if found else 'fail'), self.attribute(model, 'IFCQUANTITYWEIGHT', 'WeightValue', literal))

    def test_a_derived_unit_in_grams_refuses_only_measures_that_hold_mass(self):
        def fill(a):
            self.fill(a)
            elements = [a.file.create_entity('IfcDerivedUnitElement', Unit=unit, Exponent=exponent)
                        for unit, exponent in [(a.unit('MASSUNIT', 'GRAM'), 1), (a.unit('LENGTHUNIT', 'METRE'), -3)]]
            density = a.file.create_entity('IfcDerivedUnit', Elements=elements, UnitType='MASSDENSITYUNIT')
            assignment = a.file.by_type('IfcUnitAssignment')[0]
            assignment.Units = [*assignment.Units, density]
        for schema in SCHEMAS:
            model = self.author('gram-density', fill, schema)
            # The mass itself is in the project's kilogram: a gram inside a derived unit no longer refuses it (P10-136).
            self.assertMassRefused(model, mass=False)
            self.assertParts(*model, 'IFCWALL', ['w'], ['w'], 'IfcMassMeasure', '2400.0', None, 'P')
            self.assertParts(*model, 'IFCWALL', ['w'], [], 'IfcMassMeasure', '2.4', None, 'P')
            self.assertParts(*model, 'IFCWALL', ['w'], ['w'], 'NetWeight', '2400')
            self.assertEqual((None, 'pass'), self.attribute(model, 'IFCQUANTITYWEIGHT', 'WeightValue', '2400'))
            self.assertOthersCompared(model)

    def test_a_kilogram_project_compares_every_measure(self):
        for schema in SCHEMAS:
            model = self.author('kilogram', self.fill, schema)
            self.assertOthersCompared(model)
            for kind, value in self.WITH_MASS.items():
                self.assertParts(*model, 'IFCWALL', ['w'], ['w'], kind, str(value), None, 'P')
            self.assertEqual((None, 'pass'), self.attribute(model, 'IFCQUANTITYWEIGHT', 'WeightValue', '2400'))

    def test_the_measures_listed_without_mass_exist(self):
        import ifcopenshell
        schemas = [ifcopenshell.ifcopenshell_wrapper.schema_by_name(v) for v in self.ids.IFC_VERSIONS]
        known = {declaration.name().upper() for schema in schemas for declaration in schema.declarations()}
        self.assertEqual([], sorted(set(self.ids._MASS_FREE) - known))

    def test_a_missing_area_or_volume_unit_is_not_taken_for_si(self):
        def fill(a):
            a.wall('w', a.quantities(SMALL), a.pset('IfcAreaMeasure', 6.0, 'Area', 'P'), a.pset('IfcVolumeMeasure', 1.5, 'Volume', 'P'))
        sizes = [('NetSideArea', '6', None, QTO), ('NetVolume', '1.5', None, QTO), ('Area', '6', None, 'P'), ('Volume', '1.5', None, 'P')]
        for schema in SCHEMAS:
            milli = self.author('mm-only', fill, schema, milli=True, only=['LENGTHUNIT'])
            area_only = self.author('area-only', fill, schema, only=['AREAUNIT'])
            for model, refused in [(milli, sizes), (area_only, [sizes[1], sizes[3], ('Length', '3')])]:
                for facet in refused:
                    self.assertRefused(*model[:2], 'IFC_UNSUPPORTED_UNIT', 'IFCWALL', *facet)
            self.assertParts(*milli, 'IFCWALL', ['w'], ['w'], 'Length', '3')
            self.assertParts(*milli, 'IFCWALL', ['w'], ['w'], 'NetSideArea')  # no value, nothing to convert
            self.assertParts(*area_only, 'IFCWALL', ['w'], ['w'], 'NetSideArea', '6')
            # With plain metres, or no units at all, the values are SI.
            for label, only in [('m-only', ['LENGTHUNIT']), ('no-units', [])]:
                model = self.author(label, fill, schema, only=only)
                for facet in [*sizes, ('Length', '3')]:
                    self.assertParts(*model, 'IFCWALL', ['w'], ['w'], *facet)


if __name__ == '__main__':
    unittest.main()
