"""IDS attribute facet on the values of properties and quantities (P10-130), on models authored with IfcOpenShell.

NominalValue of an IfcPropertySingleValue and the value of a simple quantity are measures in the unit of the property or
quantity, or of the project: the attribute facet converts them as the property facet does, or refuses them."""
import json
import unittest

import test_ids as base
import test_ids_partof as partof
import test_ids_property_units as units
import test_ids_quantities as quantities

SCHEMAS = quantities.SCHEMAS
SCALES = [('m', False), ('mm', True)]


def attribute(name, value=None, cardinality=None):
    value = f'<ids:value>{value if value.startswith("<") else partof.simple(value)}</ids:value>' if value is not None else ''
    occurs = f' cardinality="{cardinality}"' if cardinality else ''
    return f'<ids:attribute{occurs}><ids:name>{partof.simple(name)}</ids:name>{value}</ids:attribute>'


class AttributeCase(units.PropertyCase):
    def usages(self, entity, selector, name, literal):
        """The attribute facet as applicability filter, requirement and prohibition, on the one item `selector` picks by Name."""
        pick = attribute('Name', selector) if selector else ''
        return {'applicability': ('', partof.applicability(entity, pick + attribute(name, literal)))} | {
            c: (base.requirement(attribute(name, literal, c)), partof.applicability(entity, pick, 'minOccurs="1" maxOccurs="unbounded"'))
            for c in ('required', 'prohibited')}

    def assertValue(self, model, entity, selector, name, literal=None, found=True):
        """`found`: whether the value of the one picked item, in SI units, is `literal`."""
        for usage, (body, applies) in self.usages(entity, selector, name, literal).items():
            with self.subTest(schema=model[0], file=model[1].name, entity=entity, selector=selector, literal=literal, usage=usage):
                report = self.report(*model[:2], body, applies)
                self.assertIsNone(report['error'], json.dumps(report))
                entry = report['specifications'][0]
                if usage == 'applicability':
                    self.assertEqual(int(found), entry['applicable_count'], json.dumps(report))
                else:
                    self.assertEqual(1, entry['applicable_count'], json.dumps(report))
                    self.assertEqual(found == (usage == 'prohibited'), bool(entry['failures']), json.dumps(report))

    def assertAttributeRefused(self, model, entity, selector, name, literal, code='IFC_UNSUPPORTED_UNIT'):
        for usage, (body, applies) in self.usages(entity, selector, name, literal).items():
            with self.subTest(schema=model[0], file=model[1].name, entity=entity, selector=selector, literal=literal, usage=usage):
                report = self.report(*model[:2], body, applies)
                self.assertEqual(code, (report['error'] or {}).get('code'), json.dumps(report))
                self.assertEqual(2, self.ids.EXIT_CODES[report['status']])


# name -> (type, value stored in a metre project, the SI value); stored * 1000 ** power in a millimetre project
PLAIN = {
    'length': ('IfcLengthMeasure', 3.0, 1, '3'),
    'positive length': ('IfcPositiveLengthMeasure', 0.9, 1, '0.9'),
    'area': ('IfcAreaMeasure', 2.0, 2, '2'),
    'volume': ('IfcVolumeMeasure', 1.5, 3, '1.5'),
    'real': ('IfcReal', 7.0, 0, '7'),
    'text': ('IfcLabel', 'A1', 0, 'A1'),
}
# Measures that hold no length. Mass and time are compared where the project gives them the kilogram and the second, as the
# millimetre projects here do (P10-133); a pressure, whose unit holds a length, needs a project in plain SI units.
NEEDS_SI = {'mass': ('IfcMassMeasure', 2400.0, '2400'), 'time': ('IfcTimeMeasure', 60.0, '60'), 'pressure': ('IfcPressureMeasure', 50.0, '50')}


class NominalValues(AttributeCase):
    def test_nominal_value_is_converted_from_the_project_unit(self):
        def fill(a):
            plain = [a.single(kind, value * a.scale ** power if power else value, None, name) for name, (kind, value, power, _) in PLAIN.items()]
            a.wall('w', a.props(*plain, *(a.single(kind, value, None, name) for name, (kind, value, _) in NEEDS_SI.items()),
                                a.single('IfcCountMeasure', 2 if a.schema == 'IFC4X3' else 2.0, None, 'count')))
        for schema in SCHEMAS:
            for label, milli in SCALES:
                model = self.author(f'nominal-{label}', fill, schema, milli=milli)
                for name, (*_, literal) in PLAIN.items():
                    self.assertValue(model, 'IFCPROPERTYSINGLEVALUE', name, 'NominalValue', literal)
                    self.assertValue(model, 'IFCPROPERTYSINGLEVALUE', name, 'NominalValue', '1e9', found=False)
                self.assertValue(model, 'IFCPROPERTYSINGLEVALUE', 'count', 'NominalValue', '<xs:restriction base="xs:integer"><xs:enumeration value="2"/></xs:restriction>')
                if milli:  # the value in millimetres is not taken for metres
                    self.assertValue(model, 'IFCPROPERTYSINGLEVALUE', 'length', 'NominalValue', '3000', found=False)
                for name, (*_, literal) in NEEDS_SI.items():
                    if milli and name == 'pressure':
                        self.assertAttributeRefused(model, 'IFCPROPERTYSINGLEVALUE', name, 'NominalValue', literal)
                    else:
                        self.assertValue(model, 'IFCPROPERTYSINGLEVALUE', name, 'NominalValue', literal)
                        self.assertValue(model, 'IFCPROPERTYSINGLEVALUE', name, 'NominalValue', '1e9', found=False)

    def test_the_unit_of_the_property_replaces_the_project_unit(self):
        def fill(a):
            a.wall('w', a.props(*(a.single(kind, value, unit(a), name) for name, (kind, value, unit, _) in {**units.COMPARED, **units.REFUSED}.items())))
        for schema in SCHEMAS:
            for label, milli in SCALES:
                model = self.author(f'nominal-own-{label}', fill, schema, milli=milli)
                for name, (*_, literal) in units.COMPARED.items():
                    self.assertValue(model, 'IFCPROPERTYSINGLEVALUE', name, 'NominalValue', literal)
                    self.assertValue(model, 'IFCPROPERTYSINGLEVALUE', name, 'NominalValue', '1e9', found=False)
                for name, (*_, literal) in units.REFUSED.items():
                    self.assertAttributeRefused(model, 'IFCPROPERTYSINGLEVALUE', name, 'NominalValue', literal)
                    self.assertValue(model, 'IFCPROPERTYSINGLEVALUE', name, 'NominalValue')  # present, nothing to convert

    def test_bounded_values_use_the_unit_of_the_property(self):
        def fill(a):
            for name, unit in [('own', a.unit('LENGTHUNIT', 'METRE', 'KILO')), ('project', None)]:
                bounded = a.file.create_entity('IfcPropertyBoundedValue', Name=name, Unit=unit, UpperBoundValue=a.file.create_entity('IfcLengthMeasure', 3.0 if unit else 3.0 * a.scale),
                                               LowerBoundValue=a.file.create_entity('IfcLengthMeasure', 1.0 if unit else 1.0 * a.scale))
                a.wall(name, a.props(bounded))
        for schema in SCHEMAS:
            for label, milli in SCALES:
                model = self.author(f'bounded-{label}', fill, schema, milli=milli)
                self.assertValue(model, 'IFCPROPERTYBOUNDEDVALUE', 'own', 'UpperBoundValue', '3000')
                self.assertValue(model, 'IFCPROPERTYBOUNDEDVALUE', 'own', 'LowerBoundValue', '1000')
                self.assertValue(model, 'IFCPROPERTYBOUNDEDVALUE', 'project', 'UpperBoundValue', '3')
                self.assertValue(model, 'IFCPROPERTYBOUNDEDVALUE', 'project', 'LowerBoundValue', '1')
                self.assertValue(model, 'IFCPROPERTYBOUNDEDVALUE', 'project', 'UpperBoundValue', '3000', found=False)

    def test_a_measure_with_unit_is_in_its_unit_component(self):
        for schema in SCHEMAS:
            for label, milli in SCALES:
                for prefix, stored in [(None, 0.3048), ('MILLI', 304.8)]:
                    def fill(a):
                        a.file.create_entity('IfcMeasureWithUnit', ValueComponent=a.file.create_entity('IfcLengthMeasure', stored),
                                             UnitComponent=a.unit('LENGTHUNIT', 'METRE', prefix))
                    model = self.author(f'with-unit-{label}-{prefix}', fill, schema, milli=milli)
                    self.assertValue(model, 'IFCMEASUREWITHUNIT', None, 'ValueComponent', '0.3048')
                    self.assertValue(model, 'IFCMEASUREWITHUNIT', None, 'ValueComponent', str(stored), found=stored == 0.3048)


class QuantityValues(AttributeCase):
    ATTRIBUTES = {kind: (f'IFCQUANTITY{kind.upper()}', f'{kind}Value') for kind in quantities.KINDS}

    def test_quantity_values_are_converted_from_the_project_unit(self):
        def fill(a):
            a.wall('w', a.quantities(quantities.SMALL))
        for schema in SCHEMAS:
            for label, milli in SCALES:
                model = self.author(f'quantities-{label}', fill, schema, milli=milli)
                for kind, (entity, name) in self.ATTRIBUTES.items():
                    literal = str(quantities.SMALL[kind])
                    # Weight and time too: the millimetre project gives them the kilogram and the second (P10-133).
                    self.assertValue(model, entity, None, name, literal)
                    self.assertValue(model, entity, None, name, str(quantities.LARGE[kind]), found=False)
                if milli:
                    self.assertValue(model, 'IFCQUANTITYLENGTH', None, 'LengthValue', '3000', found=False)
                self.assertValue(model, 'IFCQUANTITYCOUNT', None, 'CountValue', '<xs:restriction base="xs:integer"><xs:enumeration value="2"/></xs:restriction>')

    def test_the_unit_of_the_quantity_replaces_the_project_unit(self):
        own = {'metres': ('Length', 3, lambda a: a.unit('LENGTHUNIT', 'METRE'), '3'),
               'kilometres': ('Length', 3, lambda a: a.unit('LENGTHUNIT', 'METRE', 'KILO'), '3000'),
               'square metres': ('Area', 6, lambda a: a.unit('AREAUNIT', 'SQUARE_METRE'), '6'),
               'kilograms': ('Weight', 2400, lambda a: a.unit('MASSUNIT', 'GRAM', 'KILO'), '2400'),
               'grams': ('Weight', 2400, lambda a: a.unit('MASSUNIT', 'GRAM'), '2.4'),  # scaled by its prefix (P10-135)
               'seconds': ('Time', 60, lambda a: a.unit('TIMEUNIT', 'SECOND'), '60'), 'feet': ('Length', 3, units.UnitAuthor.foot, '0.9144')}
        refused = {'area unit': ('Length', 3, lambda a: a.unit('AREAUNIT', 'SQUARE_METRE'), '3'),
                   'count in percent': ('Count', 2, units.UnitAuthor.percent, '2')}

        def fill(a):
            a.wall('w', a.qto(*(a.quantity(kind, value, name, unit(a)) for name, (kind, value, unit, _) in {**own, **refused}.items())))
        for schema in SCHEMAS:
            for label, milli in SCALES:
                model = self.author(f'quantities-own-{label}', fill, schema, milli=milli)
                for name, (kind, _, _, literal) in own.items():
                    self.assertValue(model, self.ATTRIBUTES[kind][0], name, self.ATTRIBUTES[kind][1], literal)
                    self.assertValue(model, self.ATTRIBUTES[kind][0], name, self.ATTRIBUTES[kind][1], '1e9', found=False)
                for name, (kind, _, _, literal) in refused.items():
                    self.assertAttributeRefused(model, self.ATTRIBUTES[kind][0], name, self.ATTRIBUTES[kind][1], literal)

    def test_a_number_quantity_with_a_unit_of_its_own_is_refused(self):
        """IfcQuantityNumber (IFC4X3) names no measure type, so its own Unit cannot be applied; the property facet refuses it too."""
        def fill(a):
            for name, unit in [('own', a.unit('LENGTHUNIT', 'METRE', 'MILLI')), ('plain', None)]:
                a.file.create_entity('IfcQuantityNumber', Name=name, NumberValue=2500.0, Unit=unit)
        for label, milli in SCALES:
            model = self.author(f'number-{label}', fill, 'IFC4X3', milli=milli)
            self.assertAttributeRefused(model, 'IFCQUANTITYNUMBER', 'own', 'NumberValue', '2500')
            self.assertValue(model, 'IFCQUANTITYNUMBER', 'own', 'NumberValue')  # present, nothing to convert
            if milli:  # a plain number in a project that is not in SI base units, as before
                self.assertAttributeRefused(model, 'IFCQUANTITYNUMBER', 'plain', 'NumberValue', '2500')
            else:
                self.assertValue(model, 'IFCQUANTITYNUMBER', 'plain', 'NumberValue', '2500')
                self.assertValue(model, 'IFCQUANTITYNUMBER', 'plain', 'NumberValue', '2.5', found=False)


class SpaceInteriorOrExterior(AttributeCase):
    def test_internal_is_no_predefined_type_of_an_ifc2x3_space(self):
        """IFC2X3 keeps INTERNAL in InteriorOrExteriorSpace; its IfcSpaceType only has USERDEFINED and NOTDEFINED."""
        def fill(a):
            space = a.new('IfcSpace', 'inside')
            if a.schema == 'IFC2X3':
                space.InteriorOrExteriorSpace = 'INTERNAL'
            else:
                space.PredefinedType = 'INTERNAL'
        for schema in SCHEMAS:
            model = self.author('space', fill, schema)
            entity = f'<ids:entity><ids:name>{partof.simple("IFCSPACE")}</ids:name><ids:predefinedType>{partof.simple("INTERNAL")}</ids:predefinedType></ids:entity>'
            report = self.report(*model[:2], '', f'<ids:applicability minOccurs="0" maxOccurs="unbounded">{entity}</ids:applicability>')
            self.assertIsNone(report['error'], json.dumps(report))
            self.assertEqual(0 if schema == 'IFC2X3' else 1, report['specifications'][0]['applicable_count'], schema)
            if schema == 'IFC2X3':
                self.assertValue(model, 'IFCSPACE', None, 'InteriorOrExteriorSpace', 'INTERNAL')


if __name__ == '__main__':
    unittest.main()
