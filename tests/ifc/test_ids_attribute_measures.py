"""IDS attribute facet on plain-number attributes typed by a measure in the IFC schema (P10-131), on models authored with
IfcOpenShell.

IfcDoor.OverallHeight, IfcBuildingStorey.Elevation and the like hold a bare number whose meaning the schema gives: a length,
area, volume or plane-angle measure is in the project unit of that measure, so the attribute facet converts it to SI as the
property facet does. Other measures still need a project in plain SI units."""
import math
import unittest

import test_ids_attribute_values as values

SCHEMAS = values.SCHEMAS
SCALES = values.SCALES

# Measure -> (value in SI units, power of the length prefix). Read from the schema: the first concrete entity, by name, with a
# stored attribute of exactly that type (quantities excluded: their value is already converted as a quantity, P10-130).
CONVERTED = {'IfcLengthMeasure': (2.5, 1), 'IfcPositiveLengthMeasure': (0.9, 1), 'IfcNonNegativeLengthMeasure': (0.2, 1),
             'IfcAreaMeasure': (6.0, 2), 'IfcVolumeMeasure': (1.5, 3), 'IfcPlaneAngleMeasure': (0.5, 0),
             'IfcPositivePlaneAngleMeasure': (0.25, 0)}
ANGLES = {'IfcPlaneAngleMeasure', 'IfcPositivePlaneAngleMeasure'}
REQUIRED = {'IfcLengthMeasure', 'IfcPositiveLengthMeasure', 'IfcAreaMeasure', 'IfcPlaneAngleMeasure', 'IfcPositivePlaneAngleMeasure'}
# Measures the project unit of length does not decide. Mass and time are compared where the project gives them the kilogram and
# the second, as the millimetre projects here do (P10-133); a ratio has no unit and is compared in any project (P10-134); a
# temperature (no unit assigned here) needs plain SI.
BASE_UNITS = {'IfcTimeMeasure', 'IfcMassMeasure'}
UNITLESS = {'IfcNormalisedRatioMeasure'}
OTHERS = {'IfcTimeMeasure': 60.0, 'IfcNormalisedRatioMeasure': 0.5, 'IfcMassMeasure': 2400.0, 'IfcThermodynamicTemperatureMeasure': 293.0}


def _schema(file):
    import ifcopenshell
    return ifcopenshell.ifcopenshell_wrapper.schema_by_name(getattr(file, 'schema_identifier', file.schema))


def _below(entity, name):
    while entity is not None:
        if entity.name() == name:
            return True
        entity = entity.supertype()
    return False


def measure_attribute(file, measure):
    """(entity, attribute) of the first concrete entity, by name, storing an attribute of type `measure`, or None."""
    for entity in sorted((d for d in _schema(file).declarations() if d.as_entity()), key=lambda d: d.name()):
        entity = entity.as_entity()
        if entity.is_abstract() or _below(entity, 'IfcPhysicalQuantity'):
            continue
        derived = list(entity.derived())
        for index, attribute in enumerate(entity.all_attributes()):
            named = attribute.type_of_attribute().as_named_type()
            if named and named.declared_type().name() == measure and not derived[index]:
                return entity.name(), attribute.name()
    return None


def radian(a):
    a.assign(a.unit('PLANEANGLEUNIT', 'RADIAN'))


def degree(a):
    factor = a.file.create_entity('IfcMeasureWithUnit', ValueComponent=a.file.create_entity('IfcPlaneAngleMeasure', 0.017453292519943295),
                                  UnitComponent=a.unit('PLANEANGLEUNIT', 'RADIAN'))
    a.assign(a.file.create_entity('IfcConversionBasedUnit', Dimensions=a.file.create_entity('IfcDimensionalExponents', 0, 0, 0, 0, 0, 0, 0),
                                  UnitType='PLANEANGLEUNIT', Name='DEGREE', ConversionFactor=factor))


DEGREE = math.pi / 180
# label -> (millimetre lengths, how the plane angle unit is given, whether angles are converted, radians in one angle unit)
PROJECTS = {'m': (False, None, True, 1.0), 'mm-radian': (True, radian, True, 1.0), 'mm': (True, None, False, 1.0),
            'm-degree': (False, degree, True, DEGREE)}  # the degree, a conversion-based unit, is converted since P10-132


class NamedAttributes(values.AttributeCase):
    def test_door_window_and_storey_dimensions_are_converted_from_the_project_unit(self):
        """A millimetre project compares 2100 mm with 2.1 m."""
        def fill(a):
            a.new('IfcDoor', 'd', OverallHeight=2.1 * a.scale, OverallWidth=0.9 * a.scale)
            a.new('IfcWindow', 'w', OverallHeight=1.2 * a.scale, OverallWidth=1.5 * a.scale)
            a.new('IfcBuildingStorey', 's', Elevation=3.0 * a.scale)
        for schema in SCHEMAS:
            for label, milli in SCALES:
                model = self.author(f'named-{label}', fill, schema, milli=milli)
                for entity, name, attribute, literal, stored in [('IFCDOOR', 'd', 'OverallHeight', '2.1', '2100'), ('IFCDOOR', 'd', 'OverallWidth', '0.9', '900'),
                                                                  ('IFCWINDOW', 'w', 'OverallHeight', '1.2', '1200'), ('IFCWINDOW', 'w', 'OverallWidth', '1.5', '1500'),
                                                                  ('IFCBUILDINGSTOREY', 's', 'Elevation', '3', '3000')]:
                    self.assertValue(model, entity, name, attribute, literal)
                    self.assertValue(model, entity, name, attribute, '1e9', found=False)
                    if milli:  # the stored millimetres are not taken for metres
                        self.assertValue(model, entity, name, attribute, stored, found=False)

    def test_a_length_attribute_in_feet_is_converted(self):
        """A conversion-based project unit is converted through its factor, as for properties (P10-132): 7 ft = 2.1336 m."""
        def fill(a):
            assignment = a.file.by_type('IfcUnitAssignment')[0]
            assignment.Units = [u for u in assignment.Units if u.UnitType != 'LENGTHUNIT'] + [values.units.UnitAuthor.foot(a)]
            a.new('IfcDoor', 'd', OverallHeight=7.0)
        for schema in SCHEMAS:
            model = self.author('feet', fill, schema)
            self.assertValue(model, 'IFCDOOR', 'd', 'OverallHeight', '2.1336')
            self.assertValue(model, 'IFCDOOR', 'd', 'OverallHeight', '7', found=False)


class SchemaMeasures(values.AttributeCase):
    def author_measures(self, label, schema, milli, angle, measures):
        """One instance of each entity found for `measures`; returns the model and {measure: (ENTITY, attribute)}."""
        found = {}

        def fill(a):
            if angle:
                angle(a)
            attributes = {}
            for measure, value in measures.items():
                place = measure_attribute(a.file, measure)
                if place:
                    found[measure] = place[0].upper(), place[1]
                    attributes.setdefault(place[0], {})[place[1]] = value(a)
            for entity, given in attributes.items():
                a.file.create_entity(entity, **given)
        return self.author(label, fill, schema, milli=milli), found

    def test_length_area_volume_and_plane_angle_attributes_are_converted(self):
        for schema in SCHEMAS:
            for label, (milli, angle, angles, radians) in PROJECTS.items():
                measures = {m: (lambda a, v=v, p=p, m=m: v / radians if m in ANGLES else v * a.scale ** p) for m, (v, p) in CONVERTED.items()}
                model, found = self.author_measures(f'measures-{label}', schema, milli, angle, measures)
                # Not every schema stores a plain volume (or a non-negative length) outside quantities; the others are always there.
                self.assertEqual([], sorted(REQUIRED - set(found)), f'{schema}: found {sorted(found)}')
                for measure, (entity, attribute) in found.items():
                    literal = repr(CONVERTED[measure][0])
                    if measure in ANGLES and not angles:
                        self.assertAttributeRefused(model, entity, None, attribute, literal)
                        self.assertValue(model, entity, None, attribute)  # present, nothing to convert
                        continue
                    self.assertValue(model, entity, None, attribute, literal)
                    self.assertValue(model, entity, None, attribute, '1e9', found=False)
                    if milli and measure not in ANGLES:
                        self.assertValue(model, entity, None, attribute, repr(CONVERTED[measure][0] * 1000.0 ** CONVERTED[measure][1]), found=False)
                    if radians != 1.0 and measure in ANGLES:  # the stored degrees are not taken for radians
                        self.assertValue(model, entity, None, attribute, repr(CONVERTED[measure][0] / radians), found=False)

    def test_other_measures_stay_refused_outside_plain_si_unless_in_their_si_base_unit_or_unitless(self):
        for schema in SCHEMAS:
            for label, milli in SCALES:
                model, found = self.author_measures(f'others-{label}', schema, milli, None, {m: (lambda a, v=v: v) for m, v in OTHERS.items()})
                self.assertIn('IfcNormalisedRatioMeasure', found)
                for measure, (entity, attribute) in found.items():
                    if milli and measure not in BASE_UNITS | UNITLESS:
                        self.assertAttributeRefused(model, entity, None, attribute, repr(OTHERS[measure]))
                    else:
                        self.assertValue(model, entity, None, attribute, repr(OTHERS[measure]))
                        self.assertValue(model, entity, None, attribute, '1e9', found=False)


class MapUnits(values.AttributeCase):
    """IfcMapConversion (and IfcRigidOperation of IFC4X3) lengths are in the MapUnit of their target CRS, not the project unit."""

    def author_map(self, label, schema, milli, map_unit, stored):
        def fill(a):
            unit = map_unit(a) if map_unit else None
            crs = a.file.create_entity('IfcProjectedCRS', Name='EPSG:32721', MapUnit=unit)
            a.file.create_entity('IfcMapConversion', TargetCRS=crs, Eastings=stored, Northings=stored, OrthogonalHeight=stored)
            if a.schema == 'IFC4X3':
                a.file.create_entity('IfcRigidOperation', TargetCRS=crs, FirstCoordinate=a.file.create_entity('IfcLengthMeasure', stored),
                                     SecondCoordinate=a.file.create_entity('IfcLengthMeasure', stored), Height=stored)
        return self.author(f'map-{label}', fill, schema, milli=milli)

    def places(self, schema):
        found = [('IFCMAPCONVERSION', name) for name in ('Eastings', 'Northings', 'OrthogonalHeight')]
        return found + ([('IFCRIGIDOPERATION', name) for name in ('FirstCoordinate', 'SecondCoordinate', 'Height')] if schema == 'IFC4X3' else [])

    def test_map_lengths_are_converted_from_the_map_unit(self):
        metre = lambda a: a.unit('LENGTHUNIT', 'METRE')
        kilometre = lambda a: a.unit('LENGTHUNIT', 'METRE', 'KILO')
        millimetre = lambda a: a.unit('LENGTHUNIT', 'METRE', 'MILLI')
        # label -> (millimetre project, MapUnit, stored, the SI value, a wrong reading)
        compared = {'mm-metre': (True, metre, 500000.0, '500000', '500'), 'mm-millimetre': (True, millimetre, 500000.0, '500', '500000'),
                    'm-kilometre': (False, kilometre, 500.0, '500000', '500'), 'm-none': (False, None, 500000.0, '500000', '500'),
                    'm-feet': (False, values.units.UnitAuthor.foot, 500000.0, '152400', '500000')}
        refused = {'mm-none': (True, None, 500000.0, '500000')}
        for schema in ('IFC4', 'IFC4X3'):
            for label, (milli, unit, stored, literal, wrong) in compared.items():
                model = self.author_map(label, schema, milli, unit, stored)
                for entity, name in self.places(schema):
                    self.assertValue(model, entity, None, name, literal)
                    self.assertValue(model, entity, None, name, wrong, found=False)
            for label, (milli, unit, stored, literal) in refused.items():
                model = self.author_map(label, schema, milli, unit, stored)
                for entity, name in self.places(schema):
                    self.assertAttributeRefused(model, entity, None, name, literal)


class PlaneAngleProperties(values.units.PropertyCase):
    def test_a_plane_angle_property_is_converted_as_the_attribute(self):
        """The property facet and the attribute facet read a plane angle in the project unit alike."""
        def fill(label):
            def author(a):
                if PROJECTS[label][1]:
                    PROJECTS[label][1](a)
                a.wall('w', a.props(a.single('IfcPlaneAngleMeasure', 0.5 / PROJECTS[label][3], None, 'angle')))
            return author
        for schema in SCHEMAS:
            for label, (milli, _, angles, radians) in PROJECTS.items():
                model = self.author(f'angle-property-{label}', fill(label), schema, milli=milli)
                if angles:
                    self.assertCompared(model, 'angle', '0.5', '0.6')
                    if radians != 1.0:  # the stored degrees are not taken for radians
                        self.assertParts(*model, 'IFCWALL', ['w'], [], 'angle', repr(0.5 / radians), None, 'P')
                else:
                    self.assertUnitRefused(model, 'angle', '0.5')


if __name__ == '__main__':
    unittest.main()
