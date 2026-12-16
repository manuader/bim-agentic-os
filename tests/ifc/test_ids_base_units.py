"""IDS mass, time and temperature in projects whose other units are not SI base units (P10-133), on models authored with
IfcOpenShell.

A project in millimetres or feet, with angles in degrees, as Revit exports them, may still give mass, time and temperature their
SI base units: the kilogram, the second and the kelvin. Those values are then SI as stored and compared, in properties, quantities
and plain-number attributes alike. A pound, a gram, an hour or a millisecond is converted through its prefix or conversion factor,
as a foot is (P10-135); degrees Celsius or no unit of that type at all still refuse them with IFC_UNSUPPORTED_UNIT, while a
gram inside a derived unit leaves the kilogram of the project (P10-136). Lengths of a coordinate operation in such a project are in the MapUnit of its target CRS."""
import unittest

import test_ids_attribute_measures as measures
import test_ids_conversion_units as conversions
import test_ids_quantities as quantities

SCHEMAS = quantities.SCHEMAS
QTO = quantities.QTO
# name -> (measure, stored value): properties without a unit of their own, in the project unit of their type.
BASE = {'mass': ('IfcMassMeasure', 2400.0), 'time': ('IfcTimeMeasure', 60.0), 'temperature': ('IfcThermodynamicTemperatureMeasure', 293.0)}
# quantity kind -> (name, stored value, attribute entity)
QUANTITIES = {'Weight': ('NetWeight', 2400, 'IFCQUANTITYWEIGHT'), 'Time': ('CuringTime', 3600, 'IFCQUANTITYTIME')}
# Plain-number attributes typed by a measure in the schema: mass and time when the schema stores one outside quantities.
ATTRIBUTES = {'IfcMassMeasure': 2400.0, 'IfcTimeMeasure': 60.0, 'IfcThermodynamicTemperatureMeasure': 293.0, 'IfcNormalisedRatioMeasure': 0.5}
NEEDED = {'IfcTimeMeasure', 'IfcThermodynamicTemperatureMeasure', 'IfcNormalisedRatioMeasure'}
# measure -> the facet names that read it
NAMES = {'IfcMassMeasure': 'mass', 'IfcTimeMeasure': 'time', 'IfcThermodynamicTemperatureMeasure': 'temperature'}


def kelvin(a):
    return a.unit('THERMODYNAMICTEMPERATUREUNIT', 'KELVIN')


def replace(a, unit_type, unit):
    assignment = a.file.by_type('IfcUnitAssignment')[0]
    assignment.Units = [u for u in assignment.Units if getattr(u, 'UnitType', None) != unit_type] + ([unit] if unit else [])


def metric_with_degrees(a):
    """As Revit exports a metric project: millimetres (the author's `milli`), the degree, the kilogram, the second and the kelvin."""
    a.assign(conversions.degree(a), kelvin(a))


def feet_and_degrees(a):
    """Feet, square and cubic feet and the degree, with the kilogram, the second and the kelvin."""
    conversions.imperial(a)
    a.assign(kelvin(a))


# label -> (millimetre lengths, how the project units are given)
PROJECTS = {'mm-degree': (True, metric_with_degrees), 'ft-degree': (False, feet_and_degrees)}


def pound(a):
    return conversions.conversion(a, 'MASSUNIT', 'POUND', 0.45359237, conversions.si(a, 'MASSUNIT', 'KILO'))


def hour(a):
    return conversions.conversion(a, 'TIMEUNIT', 'HOUR', 3600.0, conversions.si(a, 'TIMEUNIT'))


def gram_density(a):
    elements = [a.file.create_entity('IfcDerivedUnitElement', Unit=unit, Exponent=exponent)
                for unit, exponent in [(a.unit('MASSUNIT', 'GRAM'), 1), (a.unit('LENGTHUNIT', 'METRE'), -3)]]
    return a.file.create_entity('IfcDerivedUnit', Elements=elements, UnitType='MASSDENSITYUNIT')


def celsius_transmittance(a):
    """A thermal transmittance unit in watts per square metre and degree Celsius: a temperature difference, as in kelvin."""
    elements = [a.file.create_entity('IfcDerivedUnitElement', Unit=unit, Exponent=exponent)
                for unit, exponent in [(a.unit('POWERUNIT', 'WATT'), 1), (a.unit('LENGTHUNIT', 'METRE'), -2),
                                       (a.unit('THERMODYNAMICTEMPERATUREUNIT', 'DEGREE_CELSIUS'), -1)]]
    return a.file.create_entity('IfcDerivedUnit', Elements=elements, UnitType='THERMALTRANSMITTANCEUNIT')


# label -> (how the project units are changed, the names it refuses, {name: (SI literal of the property, of the quantity)} it
# converts: the others stay compared as stored)
CHANGES = {
    'pound': (lambda a: replace(a, 'MASSUNIT', pound(a)), set(), {'mass': ('1088.621688', '1088.621688')}),
    'gram': (lambda a: replace(a, 'MASSUNIT', a.unit('MASSUNIT', 'GRAM')), set(), {'mass': ('2.4', '2.4')}),
    'hour': (lambda a: replace(a, 'TIMEUNIT', hour(a)), set(), {'time': ('216000', '12960000')}),
    'millisecond': (lambda a: replace(a, 'TIMEUNIT', a.unit('TIMEUNIT', 'SECOND', 'MILLI')), set(), {'time': ('0.06', '3.6')}),
    'no mass unit': (lambda a: replace(a, 'MASSUNIT', None), {'mass'}, {}),
    'no temperature unit': (lambda a: replace(a, 'THERMODYNAMICTEMPERATUREUNIT', None), {'temperature'}, {}),
    'degrees Celsius': (lambda a: replace(a, 'THERMODYNAMICTEMPERATUREUNIT', a.unit('THERMODYNAMICTEMPERATUREUNIT', 'DEGREE_CELSIUS')), {'temperature'}, {}),
    'kelvin and degrees Celsius': (lambda a: a.assign(a.unit('THERMODYNAMICTEMPERATUREUNIT', 'DEGREE_CELSIUS')), {'temperature'}, {}),
    # A gram inside a derived unit refuses the measures that may hold mass, but the mass itself is in the project's kilogram (P10-136).
    'density in grams': (lambda a: a.assign(gram_density(a)), set(), {}),
    # Degrees Celsius inside a derived unit measure a difference; the project's temperature unit is still the kelvin (P10-135).
    'Celsius inside a derived unit': (lambda a: a.assign(celsius_transmittance(a)), set(), {}),
}


# The changes also tried on the metric project (every change is tried on the project in feet).
METRIC_CHANGES = {'pound', 'hour', 'no temperature unit', 'Celsius inside a derived unit'}


def fill(project, change=None):
    def author(a):
        project(a)
        if change:
            change(a)
        a.wall('w', a.props(*(a.single(kind, value, None, name) for name, (kind, value) in BASE.items()),
                            a.single('IfcPressureMeasure', 50.0, None, 'pressure')),
               a.qto(*(a.quantity(kind, value, name) for kind, (name, value, _) in QUANTITIES.items())))
    return author


class BaseUnits(conversions.Case):
    def assertBaseCompared(self, model, name):
        """Property `name` (mass, time or temperature), and its quantity, compared as stored, in both facets."""
        stored = BASE[name][1]
        self.assertCompared(model, name, repr(stored), repr(stored + 1))
        self.assertValue(model, 'IFCPROPERTYSINGLEVALUE', name, 'NominalValue', repr(stored))
        self.assertValue(model, 'IFCPROPERTYSINGLEVALUE', name, 'NominalValue', repr(stored + 1), found=False)
        for quantity, value, entity in [QUANTITIES[kind] for kind, of in (('Weight', 'mass'), ('Time', 'time')) if of == name]:
            self.assertParts(*model, 'IFCWALL', ['w'], ['w'], quantity, str(value), None, QTO)
            self.assertParts(*model, 'IFCWALL', ['w'], [], quantity, str(value + 1), None, QTO)
            self.assertValue(model, entity, quantity, entity[len('IFCQUANTITY'):].title() + 'Value', str(value))
            self.assertValue(model, entity, quantity, entity[len('IFCQUANTITY'):].title() + 'Value', str(value + 1), found=False)

    def assertBaseScaled(self, model, name, literal, quantity_literal=None):
        """Property `name` (mass, time or temperature), and its quantity, compared after conversion to `literal` (the quantity
        to `quantity_literal`), never as stored, in both facets."""
        stored = BASE[name][1]
        self.assertCompared(model, name, literal, repr(stored))
        self.assertValue(model, 'IFCPROPERTYSINGLEVALUE', name, 'NominalValue', literal)
        self.assertValue(model, 'IFCPROPERTYSINGLEVALUE', name, 'NominalValue', repr(stored), found=False)
        for quantity, value, entity in [QUANTITIES[kind] for kind, of in (('Weight', 'mass'), ('Time', 'time')) if of == name]:
            attribute = entity[len('IFCQUANTITY'):].title() + 'Value'
            self.assertParts(*model, 'IFCWALL', ['w'], ['w'], quantity, quantity_literal, None, QTO)
            self.assertParts(*model, 'IFCWALL', ['w'], [], quantity, str(value), None, QTO)
            self.assertValue(model, entity, quantity, attribute, quantity_literal)
            self.assertValue(model, entity, quantity, attribute, str(value), found=False)

    def assertBaseRefused(self, model, name):
        stored = BASE[name][1]
        self.assertUnitRefused(model, name, repr(stored))
        self.assertAttributeRefused(model, 'IFCPROPERTYSINGLEVALUE', name, 'NominalValue', repr(stored))
        self.assertCompared(model, name, None)  # present, nothing to convert
        for quantity, value, entity in [QUANTITIES[kind] for kind, of in (('Weight', 'mass'), ('Time', 'time')) if of == name]:
            self.assertUnitRefused(model, quantity, str(value), QTO)
            self.assertAttributeRefused(model, entity, quantity, entity[len('IFCQUANTITY'):].title() + 'Value', str(value))

    def test_mass_time_and_temperature_in_their_si_base_units_are_compared(self):
        """A metric project with degrees, as Revit exports it, and a project in feet compare them as stored; a pressure, whose
        unit holds a length, still needs a project in plain SI units."""
        for schema in SCHEMAS:
            for label, (milli, project) in PROJECTS.items():
                model = self.author(f'base-{label}', fill(project), schema, milli=milli)
                for name in BASE:
                    with self.subTest(project=label, value=name):
                        self.assertBaseCompared(model, name)
                self.assertUnitRefused(model, 'pressure', '50')

    def test_another_unit_is_converted_or_refuses_its_measure(self):
        """A pound, a gram, an hour or a millisecond is converted (P10-135); degrees Celsius refuse a temperature, and no unit
        of that type its measure in a project not otherwise in SI base units; degrees Celsius or a gram inside a derived unit
        leave the kelvin or the kilogram of the project alone (P10-135, P10-136). The other two stay compared."""
        for schema in SCHEMAS:
            for label, (milli, project) in PROJECTS.items():
                for change, (how, refused, scaled) in CHANGES.items():
                    if milli and change not in METRIC_CHANGES:
                        continue
                    model = self.author(f'base-{label}-{change.replace(" ", "-")}', fill(project, how), schema, milli=milli)
                    for name in BASE:
                        with self.subTest(project=label, change=change, value=name):
                            if name in refused:
                                self.assertBaseRefused(model, name)
                            elif name in scaled:
                                self.assertBaseScaled(model, name, *scaled[name])
                            else:
                                self.assertBaseCompared(model, name)
                    if change == 'density in grams':  # the mass is not taken for grams
                        self.assertCompared(model, 'mass', '2400', '2.4')
                        self.assertUnitRefused(model, 'pressure', '50')

    def test_plain_number_attributes_follow_the_same_rule(self):
        """IfcDoor-style attributes holding a bare number of a mass, time or temperature measure are compared as stored where
        the project gives that measure its SI base unit, converted where it gives a pound or an hour (P10-135), and refused where
        it gives degrees Celsius or none; a ratio has no unit and is compared in any project (P10-134)."""
        values = {m: (lambda a, v=v: v) for m, v in ATTRIBUTES.items()}
        variants = {label: (milli, project, set(), {}) for label, (milli, project) in PROJECTS.items()}
        variants.update({f'ft-{change}': (False, lambda a, how=how: (feet_and_degrees(a), how(a)), refused, scaled)
                         for change, (how, refused, scaled) in CHANGES.items()
                         if change in ('pound', 'hour', 'degrees Celsius', 'no temperature unit', 'Celsius inside a derived unit')})
        for schema in SCHEMAS:
            for label, (milli, project, refused, scaled) in variants.items():
                model, found = measures.SchemaMeasures.author_measures(self, f'base-attributes-{label.replace(" ", "-")}', schema, milli, project, values)
                self.assertEqual([], sorted(NEEDED - set(found)), f'{schema}: found {sorted(found)}')
                for measure, (entity, attribute) in found.items():
                    literal = repr(ATTRIBUTES[measure])
                    with self.subTest(project=label, measure=measure, entity=entity, attribute=attribute):
                        if NAMES.get(measure) in refused:
                            self.assertAttributeRefused(model, entity, None, attribute, literal)
                            self.assertValue(model, entity, None, attribute)  # present, nothing to convert
                        elif NAMES.get(measure) in scaled:  # the attribute holds what the property holds
                            self.assertValue(model, entity, None, attribute, scaled[NAMES[measure]][0])
                            self.assertValue(model, entity, None, attribute, literal, found=False)
                        else:
                            self.assertValue(model, entity, None, attribute, literal)
                            self.assertValue(model, entity, None, attribute, '1e9', found=False)


# label -> (MapUnit, stored, the SI value, a wrong reading)
US_SURVEY_FOOT = 1200 / 3937
MAP_UNITS = {
    'feet': (conversions.foot, 500000.0, '152400', '500000'),
    'US survey feet': (lambda a: conversions.conversion(a, 'LENGTHUNIT', 'US SURVEY FOOT', US_SURVEY_FOOT, conversions.si(a, 'LENGTHUNIT')),
                       500000.0, repr(500000.0 * US_SURVEY_FOOT), '152400'),
    'metres': (lambda a: conversions.si(a, 'LENGTHUNIT'), 500000.0, '500000', '152400'),
    'kilometres': (lambda a: conversions.si(a, 'LENGTHUNIT', 'KILO'), 500.0, '500000', '152.4'),
}
OPERATIONS = {'IFC4': {'IfcMapConversion': ('Eastings', 'Northings', 'OrthogonalHeight')},
              'IFC4X3': {'IfcMapConversion': ('Eastings', 'Northings', 'OrthogonalHeight'),
                         'IfcMapConversionScaled': ('Eastings', 'Northings', 'OrthogonalHeight'),
                         'IfcRigidOperation': ('FirstCoordinate', 'SecondCoordinate', 'Height')}}


class MapUnitsInFeetProjects(conversions.Case):
    """IfcMapConversion, IfcMapConversionScaled and IfcRigidOperation lengths are in the MapUnit, not the project's feet."""

    def author_map(self, label, schema, map_unit, stored):
        def fill(a):
            feet_and_degrees(a)
            crs = a.file.create_entity('IfcProjectedCRS', Name='EPSG:2263', MapUnit=map_unit(a) if map_unit else None)
            for entity, names in OPERATIONS[schema].items():
                if entity == 'IfcRigidOperation':
                    given = {name: a.file.create_entity('IfcLengthMeasure', stored) for name in names[:2]} | {names[2]: stored}
                else:
                    given = {name: stored for name in names}
                a.file.create_entity(entity, TargetCRS=crs, **given)
        return self.author(f'map-ft-{label.replace(" ", "-")}', fill, schema)

    def test_map_lengths_in_a_project_in_feet_are_converted_from_the_map_unit(self):
        for schema in OPERATIONS:
            for label, (unit, stored, literal, wrong) in MAP_UNITS.items():
                model = self.author_map(label, schema, unit, stored)
                for entity, names in OPERATIONS[schema].items():
                    for name in names:
                        with self.subTest(map_unit=label, entity=entity, attribute=name):
                            self.assertValue(model, entity.upper(), None, name, literal)
                            self.assertValue(model, entity.upper(), None, name, wrong, found=False)

    def test_map_lengths_without_a_map_unit_are_refused_in_a_project_in_feet(self):
        for schema in OPERATIONS:
            model = self.author_map('none', schema, None, 1000.0)
            for entity, names in OPERATIONS[schema].items():
                for name in names:
                    for literal in ('1000', '304.8'):
                        with self.subTest(entity=entity, attribute=name, literal=literal):
                            self.assertAttributeRefused(model, entity.upper(), None, name, literal)

    def test_the_operations_exist_in_the_schemas(self):
        """The checks above need IfcMapConversionScaled and IfcRigidOperation in IFC4X3; a schema without them would skip them."""
        import ifcopenshell
        for schema, entities in OPERATIONS.items():
            declared = ifcopenshell.ifcopenshell_wrapper.schema_by_name('IFC4X3_ADD2' if schema == 'IFC4X3' else schema)
            for entity, names in entities.items():
                with self.subTest(schema=schema, entity=entity):
                    attributes = [a.name() for a in declared.declaration_by_name(entity).as_entity().all_attributes()]
                    self.assertEqual([], sorted(set(names) - set(attributes)), f'{schema} {entity}: {attributes}')


if __name__ == '__main__':
    unittest.main()
