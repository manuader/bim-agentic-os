"""IDS property facet on quantity sets (P10-128), on IFC2X3, IFC4 and IFC4X3 models authored with IfcOpenShell."""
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
    """`milli` gives the project millimetre lengths, areas and volumes; `gram` a mass unit without prefix."""

    def __init__(self, schema, milli=False, gram=False):
        super().__init__(schema)
        self.schema = schema
        self.scale = 1000.0 if milli else 1.0
        units = [self.unit(kind, name, 'MILLI' if milli and power else 'KILO' if name == 'GRAM' and not gram else None)
                 for _, kind, name, power, _ in KINDS.values() if kind]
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

    def test_weight_and_time_need_si_base_units(self):
        """As for mass and time properties: compared as stored in an SI project, refused in any other."""
        for kind in ['Weight', 'Time']:
            name, literal = KINDS[kind][0], str(SMALL[kind])
            self.assertWalls(SMALL_WALLS, name, literal, models=self.metre)
            for schema, path, _ in self.milli:
                self.assertRefused(schema, path, 'IFC_UNSUPPORTED_UNIT', 'IFCWALL', name, literal)

    def test_data_types(self):
        for name, *_, data_type in KINDS.values():
            self.assertWalls(WITH_QUANTITIES, name, None, data_type)
            self.assertWalls([], name, None, 'IFCREAL')
        self.assertWalls(SMALL_WALLS, 'Length', '3', 'IfcLengthMeasure')
        self.assertWalls([], 'Length', '3', 'IFCAREAMEASURE')
        self.assertWalls([], 'Length', None, 'IFCPOSITIVELENGTHMEASURE')

    def test_weight_measure_is_another_name_of_mass_measure(self):
        import ifcopenshell
        for schema in ['IFC2X3', 'IFC4', 'IFC4X3_ADD2']:
            declared = ifcopenshell.ifcopenshell_wrapper.schema_by_name(schema)
            declared.declaration_by_name('IfcMassMeasure')
            with self.subTest(schema=schema), self.assertRaises(Exception):
                declared.declaration_by_name('IfcWeightMeasure')
        self.assertWalls(WITH_QUANTITIES, 'NetWeight', None, 'IFCWEIGHTMEASURE')
        self.assertWalls(SMALL_WALLS, 'NetWeight', '2400', 'IfcWeightMeasure', models=self.metre)
        self.assertWalls([], 'CuringTime', None, 'IFCWEIGHTMEASURE')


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
        self.assertParts(*self.author('same-name', fill), 'IFCWALL', everyone, ['both', 'both-swapped'], 'Length', '3')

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
                for name, literal in [('metres', '3'), ('kilometres', '3000'), ('square metres', '6'), ('kilograms', '2400'), ('seconds', '60')]:
                    self.assertParts(*model, 'IFCWALL', ['w'], ['w'], name, literal)
                for name, literal in [('feet', '3'), ('area unit', '3'), ('grams', '2400')]:
                    self.assertRefused(*model[:2], 'IFC_UNSUPPORTED_UNIT', 'IFCWALL', name, literal)

    def test_grams_are_not_taken_for_kilograms(self):
        def fill(a):
            a.wall('w', a.quantities({'Weight': 2400}), a.pset('IfcMassMeasure', 2400.0, 'Mass', 'Pset_W'))
        model = self.author('gram', fill, gram=True)
        self.assertRefused(*model[:2], 'IFC_UNSUPPORTED_UNIT', 'IFCWALL', 'NetWeight', '2400')
        self.assertRefused(*model[:2], 'IFC_UNSUPPORTED_UNIT', 'IFCWALL', 'Mass', '2400', None, 'Pset_W')


if __name__ == '__main__':
    unittest.main()
