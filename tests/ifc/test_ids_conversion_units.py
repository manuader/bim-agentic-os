"""IDS values in conversion-based units (P10-132): feet, inches, square and cubic feet, degrees.

A length, area, volume or plane-angle value whose unit is an IfcConversionBasedUnit (the project's, its own, or the MapUnit of
a coordinate operation) is converted through its ConversionFactor, an IfcMeasureWithUnit over an SI unit or over another
conversion-based unit, at most three deep, and compared in SI. A factor that is missing, not a positive finite number, of
another dimension or not reducible to SI is IFC_UNSUPPORTED_UNIT. Mass and time in pounds or hours are converted the same way
(P10-135)."""
import math
import unittest

import test_ids as base
import test_ids_attribute_values as values
import test_ids_quantities as quantities

SCHEMAS = quantities.SCHEMAS
SCALES = values.SCALES
QTO = quantities.QTO

DIMENSIONS = {'LENGTHUNIT': (1, 0, 0, 0, 0, 0, 0), 'AREAUNIT': (2, 0, 0, 0, 0, 0, 0), 'VOLUMEUNIT': (3, 0, 0, 0, 0, 0, 0),
              'PLANEANGLEUNIT': (0, 0, 0, 0, 0, 0, 0), 'MASSUNIT': (0, 1, 0, 0, 0, 0, 0), 'TIMEUNIT': (0, 0, 1, 0, 0, 0, 0)}
MEASURES = {'LENGTHUNIT': 'IfcLengthMeasure', 'AREAUNIT': 'IfcAreaMeasure', 'VOLUMEUNIT': 'IfcVolumeMeasure',
            'PLANEANGLEUNIT': 'IfcPlaneAngleMeasure', 'MASSUNIT': 'IfcMassMeasure', 'TIMEUNIT': 'IfcTimeMeasure'}
SI = {'LENGTHUNIT': 'METRE', 'AREAUNIT': 'SQUARE_METRE', 'VOLUMEUNIT': 'CUBIC_METRE', 'PLANEANGLEUNIT': 'RADIAN',
      'MASSUNIT': 'GRAM', 'TIMEUNIT': 'SECOND'}


def conversion(a, unit_type, name, value, component, dimensions=None, measure=None, entity='IfcConversionBasedUnit', **extra):
    """A conversion-based unit worth `value` `component`; `value` None gives no ConversionFactor."""
    factor = None
    if value is not None:
        factor = a.file.create_entity('IfcMeasureWithUnit', ValueComponent=a.file.create_entity(measure or MEASURES[unit_type], value),
                                      UnitComponent=component)
    exponents = a.file.create_entity('IfcDimensionalExponents', *(dimensions or DIMENSIONS[unit_type]))
    return a.file.create_entity(entity, Dimensions=exponents, UnitType=unit_type, Name=name, ConversionFactor=factor, **extra)


def si(a, unit_type, prefix=None):
    return a.unit(unit_type, SI[unit_type], prefix)


def foot(a):
    return conversion(a, 'LENGTHUNIT', 'FOOT', 0.3048, si(a, 'LENGTHUNIT'))


def inch(a):
    """Over a prefixed SI unit: 25.4 millimetres."""
    return conversion(a, 'LENGTHUNIT', 'INCH', 25.4, si(a, 'LENGTHUNIT', 'MILLI'))


def yard(a):
    """Two deep: three feet."""
    return conversion(a, 'LENGTHUNIT', 'YARD', 3.0, foot(a))


def square_foot(a):
    return conversion(a, 'AREAUNIT', 'SQUARE FOOT', 0.09290304, si(a, 'AREAUNIT'))


def cubic_foot(a):
    return conversion(a, 'VOLUMEUNIT', 'CUBIC FOOT', 0.028316846592, si(a, 'VOLUMEUNIT'))


def degree(a, measure=None):
    return conversion(a, 'PLANEANGLEUNIT', 'DEGREE', math.pi / 180, si(a, 'PLANEANGLEUNIT'), measure=measure)


def chain(a, depth, unit_type='LENGTHUNIT'):
    """`depth` conversion-based units, each worth two of the next, the last two metres: 2**depth metres in all."""
    unit = si(a, unit_type)
    for level in range(depth):
        unit = conversion(a, unit_type, f'LEVEL{level}', 2.0, unit)
    return unit


def imperial(a):
    """Replace the project length, area and volume units with feet, square and cubic feet, and add the degree."""
    assignment = a.file.by_type('IfcUnitAssignment')[0]
    kept = [u for u in assignment.Units if u.UnitType not in ('LENGTHUNIT', 'AREAUNIT', 'VOLUMEUNIT', 'PLANEANGLEUNIT')]
    assignment.Units = kept + [foot(a), square_foot(a), cubic_foot(a), degree(a)]


# name -> (measure, value stored in the imperial unit, the SI value)
IMPERIAL = {'length': ('IfcLengthMeasure', 10.0, '3.048'), 'positive length': ('IfcPositiveLengthMeasure', 7.0, '2.1336'),
            'area': ('IfcAreaMeasure', 100.0, '9.290304'), 'volume': ('IfcVolumeMeasure', 10.0, '0.28316846592'),
            'angle': ('IfcPlaneAngleMeasure', 90.0, repr(math.pi / 2)), 'positive angle': ('IfcPositivePlaneAngleMeasure', 180.0, repr(math.pi))}
QUANTITIES = {'Length': ('Length', 10, '3.048'), 'NetSideArea': ('Area', 100, '9.290304'), 'NetVolume': ('Volume', 10, '0.28316846592')}


class Case(values.AttributeCase):
    """Both facets on one model: assertValue and assertAttributeRefused use the attribute facet, the rest the property facet."""
    _attribute = False

    def usages(self, entity, *facet):
        return (values.AttributeCase if self._attribute else quantities.QuantityCase).usages(self, entity, *facet)

    def assertValue(self, *args, **kwargs):
        self._attribute = True
        try:
            super().assertValue(*args, **kwargs)
        finally:
            self._attribute = False

    def assertAttributeRefused(self, *args, **kwargs):
        self._attribute = True
        try:
            super().assertAttributeRefused(*args, **kwargs)
        finally:
            self._attribute = False


class ImperialProjects(Case):
    def author_imperial(self, schema):
        def fill(a):
            imperial(a)
            a.wall('w', a.props(*(a.single(kind, value, None, name) for name, (kind, value, _) in IMPERIAL.items()),
                                a.single('IfcTimeMeasure', 60.0, None, 'time'), a.single('IfcMassMeasure', 2400.0, None, 'mass'),
                                a.single('IfcThermodynamicTemperatureMeasure', 293.0, None, 'temperature'), a.single('IfcLabel', 'A1', None, 'text')),
                   a.qto(*(a.quantity(kind, value, name) for name, (kind, value, _) in QUANTITIES.items())))
            a.new('IfcDoor', 'd', OverallHeight=7.0, OverallWidth=3.0)
            a.new('IfcBuildingStorey', 's', Elevation=10.0)
        return self.author('imperial', fill, schema)

    def test_properties_quantities_and_attributes_of_a_project_in_feet_and_degrees(self):
        for schema in SCHEMAS:
            model = self.author_imperial(schema)
            for name, (_, stored, literal) in IMPERIAL.items():
                self.assertCompared(model, name, literal, repr(stored))
            for name, (kind, stored, literal) in QUANTITIES.items():
                self.assertParts(*model, 'IFCWALL', ['w'], ['w'], name, literal, None, QTO)
                self.assertParts(*model, 'IFCWALL', ['w'], [], name, str(stored), None, QTO)
                entity, attribute = values.QuantityValues.ATTRIBUTES[kind]
                self.assertValue(model, entity, name, attribute, literal)
                self.assertValue(model, entity, name, attribute, str(stored), found=False)
            for entity, selector, attribute, literal, stored in [('IFCDOOR', 'd', 'OverallHeight', '2.1336', '7'), ('IFCDOOR', 'd', 'OverallWidth', '0.9144', '3'),
                                                                  ('IFCBUILDINGSTOREY', 's', 'Elevation', '3.048', '10')]:
                self.assertValue(model, entity, selector, attribute, literal)
                self.assertValue(model, entity, selector, attribute, stored, found=False)
            self.assertCompared(model, 'text', 'A1')

    def test_mass_and_time_in_their_si_base_units_are_compared(self):
        """The project in feet keeps the kilogram and the second, so mass and time are compared as stored (P10-133); it assigns no
        temperature unit, so a temperature stays refused (test_ids_base_units covers kelvin, pounds and hours)."""
        for schema in SCHEMAS:
            model = self.author_imperial(schema)
            for name, literal, wrong in [('time', '60', '61'), ('mass', '2400', '2401')]:
                self.assertCompared(model, name, literal, wrong)
                self.assertValue(model, 'IFCPROPERTYSINGLEVALUE', name, 'NominalValue', literal)
            self.assertUnitRefused(model, 'temperature', '293')
            self.assertCompared(model, 'temperature', None)  # present, nothing to convert


class OwnConversionUnits(Case):
    # name -> (measure, stored value, its own unit, the SI value)
    COMPARED = {'feet': ('IfcLengthMeasure', 3.0, foot, '0.9144'), 'inches': ('IfcLengthMeasure', 10.0, inch, '0.254'),
                'yards': ('IfcPositiveLengthMeasure', 2.0, yard, '1.8288'), 'square feet': ('IfcAreaMeasure', 100.0, square_foot, '9.290304'),
                'cubic feet': ('IfcVolumeMeasure', 10.0, cubic_foot, '0.28316846592'), 'degrees': ('IfcPlaneAngleMeasure', 180.0, degree, repr(math.pi)),
                'degrees as a ratio': ('IfcPlaneAngleMeasure', 90.0, lambda a: degree(a, 'IfcRatioMeasure'), repr(math.pi / 2)),
                'three deep': ('IfcLengthMeasure', 1.5, lambda a: chain(a, 3), '12'),
                # A factor given as a unitless number or as the measure of its unit type is applied.
                'feet as a real': ('IfcLengthMeasure', 3.0, lambda a: conversion(a, 'LENGTHUNIT', 'FOOT', 0.3048, si(a, 'LENGTHUNIT'), measure='IfcReal'), '0.9144'),
                'feet as a positive ratio': ('IfcLengthMeasure', 3.0, lambda a: conversion(a, 'LENGTHUNIT', 'FOOT', 0.3048, si(a, 'LENGTHUNIT'), measure='IfcPositiveRatioMeasure'), '0.9144'),
                'feet as a positive length': ('IfcLengthMeasure', 3.0, lambda a: conversion(a, 'LENGTHUNIT', 'FOOT', 0.3048, si(a, 'LENGTHUNIT'), measure='IfcPositiveLengthMeasure'), '0.9144'),
                'square feet as a ratio': ('IfcAreaMeasure', 100.0, lambda a: conversion(a, 'AREAUNIT', 'SQUARE FOOT', 0.09290304, si(a, 'AREAUNIT'), measure='IfcRatioMeasure'), '9.290304'),
                # Mass and time in conversion-based units are converted like lengths (P10-135).
                'pounds': ('IfcMassMeasure', 10.0, lambda a: conversion(a, 'MASSUNIT', 'POUND', 0.45359237, si(a, 'MASSUNIT', 'KILO')), '4.5359237'),
                'hours': ('IfcTimeMeasure', 2.0, lambda a: conversion(a, 'TIMEUNIT', 'HOUR', 3600.0, si(a, 'TIMEUNIT')), '7200')}
    # A type without a unit of its own, and a unit of another dimension, stay refused.
    REFUSED = {'real in feet': ('IfcReal', 3.0, foot, '0.9144'),
               'length in degrees': ('IfcLengthMeasure', 3.0, degree, '3'),
               'length in square feet': ('IfcLengthMeasure', 3.0, square_foot, '3')}

    def test_a_value_in_a_conversion_based_unit_of_its_own_is_converted(self):
        def fill(a):
            a.wall('w', a.props(*(a.single(kind, value, unit(a), name) for name, (kind, value, unit, _) in {**self.COMPARED, **self.REFUSED}.items())),
                   a.qto(a.quantity('Length', 3, 'feet', foot(a)), a.quantity('Area', 100, 'square feet', square_foot(a)),
                         a.quantity('Volume', 10, 'cubic feet', cubic_foot(a)), a.quantity('Length', 1.5, 'three deep', chain(a, 3))))
            a.file.create_entity('IfcPropertyBoundedValue', Name='bounded', Unit=foot(a), UpperBoundValue=a.file.create_entity('IfcLengthMeasure', 10.0),
                                 LowerBoundValue=a.file.create_entity('IfcLengthMeasure', 3.0))
        for schema in SCHEMAS:
            for label, milli in SCALES:
                model = self.author(f'own-{label}', fill, schema, milli=milli)
                for name, (_, stored, _, literal) in self.COMPARED.items():
                    self.assertCompared(model, name, literal, repr(stored))
                    self.assertValue(model, 'IFCPROPERTYSINGLEVALUE', name, 'NominalValue', literal)
                for name, (_, stored, _, literal) in self.REFUSED.items():
                    self.assertUnitRefused(model, name, literal)
                    self.assertUnitRefused(model, name, repr(stored))
                for name, literal, stored in [('feet', '0.9144', '3'), ('square feet', '9.290304', '100'), ('cubic feet', '0.28316846592', '10'), ('three deep', '12', '1.5')]:
                    self.assertParts(*model, 'IFCWALL', ['w'], ['w'], name, literal, None, QTO)
                    self.assertParts(*model, 'IFCWALL', ['w'], [], name, stored, None, QTO)
                self.assertValue(model, 'IFCPROPERTYBOUNDEDVALUE', 'bounded', 'UpperBoundValue', '3.048')
                self.assertValue(model, 'IFCPROPERTYBOUNDEDVALUE', 'bounded', 'LowerBoundValue', '0.9144')
                self.assertValue(model, 'IFCPROPERTYBOUNDEDVALUE', 'bounded', 'UpperBoundValue', '10', found=False)


def _no_factor(a):
    return conversion(a, 'LENGTHUNIT', 'FOOT', None, None)


def _cycle(a):
    unit = conversion(a, 'LENGTHUNIT', 'LOOP', 2.0, si(a, 'LENGTHUNIT'))
    unit.ConversionFactor.UnitComponent = unit
    return unit


def _context_dependent(a):
    pace = a.file.create_entity('IfcContextDependentUnit', Dimensions=a.file.create_entity('IfcDimensionalExponents', 1, 0, 0, 0, 0, 0, 0),
                                UnitType='LENGTHUNIT', Name='pace')
    return conversion(a, 'LENGTHUNIT', 'STRIDE', 2.0, pace)


# name -> how the unit of a length is given
BAD_FACTORS = {
    'no factor': _no_factor,
    'factor in square metres': lambda a: conversion(a, 'LENGTHUNIT', 'FOOT', 0.3048, si(a, 'AREAUNIT')),
    'factor in degrees': lambda a: conversion(a, 'LENGTHUNIT', 'FOOT', 0.3048, degree(a)),
    'dimensions of an area': lambda a: conversion(a, 'LENGTHUNIT', 'FOOT', 0.3048, si(a, 'LENGTHUNIT'), dimensions=DIMENSIONS['AREAUNIT']),
    'factor over a context-dependent unit': _context_dependent,
    'factor over a monetary unit': lambda a: conversion(a, 'LENGTHUNIT', 'FOOT', 0.3048, a.currency('EUR')),
    'zero factor': lambda a: conversion(a, 'LENGTHUNIT', 'FOOT', 0.0, si(a, 'LENGTHUNIT')),
    'negative factor': lambda a: conversion(a, 'LENGTHUNIT', 'FOOT', -0.3048, si(a, 'LENGTHUNIT')),
    'text factor': lambda a: conversion(a, 'LENGTHUNIT', 'FOOT', '0.3048', si(a, 'LENGTHUNIT'), measure='IfcLabel'),
    'factor of a mass measure': lambda a: conversion(a, 'LENGTHUNIT', 'FOOT', 0.3048, si(a, 'LENGTHUNIT'), measure='IfcMassMeasure'),
    'factor of an area measure': lambda a: conversion(a, 'LENGTHUNIT', 'FOOT', 0.3048, si(a, 'LENGTHUNIT'), measure='IfcAreaMeasure'),
    'four deep': lambda a: chain(a, 4),
    'cycle': _cycle,
}
# an offset of zero is converted by the factor since P10-138 (test_ids_unit_followups5); any other is refused
OFFSET = {'with an offset': lambda a: conversion(a, 'LENGTHUNIT', 'FOOT', 0.3048, si(a, 'LENGTHUNIT'), entity='IfcConversionBasedUnitWithOffset',
                                                ConversionOffset=1.0)}


# name -> (measure of the value, stored, how its unit is given): area and plane-angle units with a wrong factor or dimensions.
BAD_AREAS_AND_ANGLES = {
    'square foot with a length factor': ('IfcAreaMeasure', 100.0, lambda a: conversion(a, 'AREAUNIT', 'SQUARE FOOT', 0.3048, si(a, 'AREAUNIT'), measure='IfcLengthMeasure')),
    'square foot of length dimensions': ('IfcAreaMeasure', 100.0, lambda a: conversion(a, 'AREAUNIT', 'SQUARE FOOT', 0.09290304, si(a, 'AREAUNIT'), dimensions=DIMENSIONS['LENGTHUNIT'])),
    'square foot over the metre': ('IfcAreaMeasure', 100.0, lambda a: conversion(a, 'AREAUNIT', 'SQUARE FOOT', 0.09290304, si(a, 'LENGTHUNIT'))),
    'degree in metres': ('IfcPlaneAngleMeasure', 90.0, lambda a: conversion(a, 'PLANEANGLEUNIT', 'DEGREE', math.pi / 180, si(a, 'LENGTHUNIT'))),
    'degree with a length factor': ('IfcPlaneAngleMeasure', 90.0, lambda a: conversion(a, 'PLANEANGLEUNIT', 'DEGREE', math.pi / 180, si(a, 'PLANEANGLEUNIT'), measure='IfcLengthMeasure')),
    'degree of length dimensions': ('IfcPlaneAngleMeasure', 90.0, lambda a: conversion(a, 'PLANEANGLEUNIT', 'DEGREE', math.pi / 180, si(a, 'PLANEANGLEUNIT'), dimensions=DIMENSIONS['LENGTHUNIT'])),
}


class RefusedFactors(Case):
    def bad(self, schema):
        return {**BAD_FACTORS, **(OFFSET if schema != 'IFC2X3' else {})}

    def test_an_own_unit_whose_factor_is_not_reducible_to_si_is_refused(self):
        for schema in SCHEMAS:
            def fill(a):
                a.wall('w', a.props(*(a.single('IfcLengthMeasure', 3.0, unit(a), name) for name, unit in self.bad(schema).items()),
                                    a.single('IfcLengthMeasure', 3.0, chain(a, 3), 'three deep')),
                       a.qto(*(a.quantity('Length', 3, name, unit(a)) for name, unit in self.bad(schema).items())))
            model = self.author('bad-own', fill, schema)
            self.assertCompared(model, 'three deep', '24', '3')
            for name in self.bad(schema):
                for literal in ('3', '0.9144'):
                    self.assertUnitRefused(model, name, literal)
                    self.assertUnitRefused(model, name, literal, QTO)
                    self.assertAttributeRefused(model, 'IFCPROPERTYSINGLEVALUE', name, 'NominalValue', literal)
                    self.assertAttributeRefused(model, 'IFCQUANTITYLENGTH', name, 'LengthValue', literal)

    def test_area_and_angle_units_with_a_factor_or_dimensions_of_another_kind_are_refused(self):
        def fill(a):
            a.wall('w', a.props(*(a.single(kind, value, unit(a), name) for name, (kind, value, unit) in BAD_AREAS_AND_ANGLES.items())))
        for schema in SCHEMAS:
            model = self.author('bad-area-angle', fill, schema)
            for name, (kind, value, _) in BAD_AREAS_AND_ANGLES.items():
                for literal in (repr(value), '30.48', '9.290304', repr(math.pi / 2)):
                    self.assertUnitRefused(model, name, literal)
                    self.assertAttributeRefused(model, 'IFCPROPERTYSINGLEVALUE', name, 'NominalValue', literal)

    def test_a_project_unit_whose_factor_is_not_reducible_to_si_is_refused(self):
        for schema in SCHEMAS:
            for name, unit in self.bad(schema).items():
                def fill(a):
                    assignment = a.file.by_type('IfcUnitAssignment')[0]
                    assignment.Units = [u for u in assignment.Units if u.UnitType != 'LENGTHUNIT'] + [unit(a)]
                    a.wall('w', a.props(a.single('IfcLengthMeasure', 3.0, None, 'length'), a.single('IfcAreaMeasure', 6.0, None, 'area')))
                    a.new('IfcDoor', 'd', OverallHeight=3.0)
                model = self.author(f'bad-project-{name.replace(" ", "-")}', fill, schema)
                with self.subTest(unit=name):
                    self.assertUnitRefused(model, 'length', '3')
                    self.assertAttributeRefused(model, 'IFCDOOR', 'd', 'OverallHeight', '3')
                    self.assertCompared(model, 'area', '6', '7')  # the area unit is still the square metre

    def test_a_map_unit_whose_factor_is_not_reducible_to_si_is_refused(self):
        for schema in ('IFC4', 'IFC4X3'):
            for name, unit in {**self.bad(schema), 'in feet': foot}.items():
                def fill(a):
                    crs = a.file.create_entity('IfcProjectedCRS', Name='EPSG:2263', MapUnit=unit(a))
                    a.file.create_entity('IfcMapConversion', TargetCRS=crs, Eastings=1000.0, Northings=1000.0, OrthogonalHeight=1000.0)
                model = self.author(f'bad-map-{name.replace(" ", "-")}', fill, schema)
                for attribute in ('Eastings', 'Northings', 'OrthogonalHeight'):
                    with self.subTest(unit=name, attribute=attribute):
                        if name == 'in feet':
                            self.assertValue(model, 'IFCMAPCONVERSION', None, attribute, '304.8')
                            self.assertValue(model, 'IFCMAPCONVERSION', None, attribute, '1000', found=False)
                        else:
                            self.assertAttributeRefused(model, 'IFCMAPCONVERSION', None, attribute, '1000')


class _Entity:
    """A stand-in for an IfcOpenShell entity, enough for the unit code: it needs no IfcOpenShell, so it runs everywhere."""

    def __init__(self, kind, supertypes=(), **attributes):
        self._kinds = (kind, *supertypes)
        self.__dict__.update(attributes)

    def is_a(self, kind=None):
        return self._kinds[0] if kind is None else kind in self._kinds


class NonFiniteFactors(unittest.TestCase):
    """IfcOpenShell cannot write an infinite or undefined real, so the factor is checked on stand-ins."""

    def setUp(self):
        self.ids = base.load('bim_ids_check', base.CHECKER)

    def unit(self, factor, component=None):
        metre = _Entity('IfcSIUnit', ('IfcNamedUnit',), UnitType='LENGTHUNIT', Name='METRE', Prefix=None)
        dimensions = _Entity('IfcDimensionalExponents', LengthExponent=1, MassExponent=0, TimeExponent=0, ElectricCurrentExponent=0,
                             ThermodynamicTemperatureExponent=0, AmountOfSubstanceExponent=0, LuminousIntensityExponent=0)
        measure = _Entity('IfcMeasureWithUnit', ValueComponent=_Entity('IfcLengthMeasure', wrappedValue=factor), UnitComponent=component or metre)
        return _Entity('IfcConversionBasedUnit', ('IfcNamedUnit',), UnitType='LENGTHUNIT', Name='FOOT', Dimensions=dimensions, ConversionFactor=measure)

    def value(self, unit, stored=3.0):
        return self.ids._Units([]).own_value(_Entity('IfcLengthMeasure', wrappedValue=stored), unit, 'x')

    def test_a_finite_factor_is_applied(self):
        self.assertAlmostEqual(0.9144, self.value(self.unit(0.3048)))
        self.assertAlmostEqual(0.9144, self.ids._Units([self.unit(0.3048)]).property_value(_Entity('IfcLengthMeasure', wrappedValue=3.0), 'x'))

    def test_a_factor_that_is_not_a_positive_finite_number_is_refused(self):
        for factor in (math.inf, -math.inf, math.nan, 0.0, -0.3048, True, None, '0.3048'):
            for unit in (self.unit(factor), self.unit(0.3048, self.unit(factor))):
                with self.subTest(factor=factor), self.assertRaises(self.ids.IdsError) as caught:
                    self.value(unit)
                self.assertEqual('IFC_UNSUPPORTED_UNIT', caught.exception.code)

    def test_a_product_of_factors_that_overflows_is_refused(self):
        with self.assertRaises(self.ids.IdsError) as caught:
            self.value(self.unit(1e200, self.unit(1e200)))
        self.assertEqual('IFC_UNSUPPORTED_UNIT', caught.exception.code)


if __name__ == '__main__':
    unittest.main()
