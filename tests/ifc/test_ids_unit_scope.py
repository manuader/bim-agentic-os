"""IDS unit follow-ups (P10-134, P10-135), on models authored with IfcOpenShell.

A mass, time or temperature unit that is not the SI base unit converts its own measure through its SI prefix or conversion
factor (a millikelvin, a kilosecond, a milligram, a pound; P10-135) or, when it cannot be converted (a context-dependent mass
unit), refuses it with the reason; the derived measures that may hold that dimension are refused, those free of it stay compared
where the project is otherwise in plain SI units. Which measures are free of mass, time or temperature comes from one dimension
table, checked against the measure types of the schemas. A value with a kilogram of its own is compared in a project in pounds.
Degrees Celsius refuse an absolute temperature in the same as-stored rule, unless they only appear inside a derived unit beside
the kelvin, and refuse numbers of any dimension unless, again, they only appear inside a derived unit beside the kelvin
(P10-136). Unitless REAL attributes (the Scale and the factors of a map conversion) and
ratio measures carry no unit and are compared in any project. A refused measure says that the project gives it no SI base unit."""
import json
import unittest

import test_ids as base
import test_ids_attribute_measures as measures
import test_ids_attribute_values as values
import test_ids_base_units as base_units
import test_ids_conversion_units as conversions
import test_ids_quantities as quantities

SCHEMAS = quantities.SCHEMAS
QTO = quantities.QTO
TEMPERATURE_UNIT = 'THERMODYNAMICTEMPERATUREUNIT'
# name -> (measure, stored value): derived measures beside the base measures of test_ids_base_units.
DERIVED = {'pressure': ('IfcPressureMeasure', 50.0), 'density': ('IfcMassDensityMeasure', 700.0),
           'flow': ('IfcVolumetricFlowRateMeasure', 0.5), 'transmittance': ('IfcThermalTransmittanceMeasure', 0.25)}
MEASURE_OF = {name: kind.upper() for name, (kind, _) in {**base_units.BASE, **DERIVED}.items()}


def fahrenheit(a):
    """Degrees Fahrenheit as a plain conversion-based unit, as IFC2X3 can only write them: 5/9 of a kelvin, offset unknown."""
    return conversions.conversion(a, TEMPERATURE_UNIT, 'DEGREE FAHRENHEIT', 5 / 9, a.unit(TEMPERATURE_UNIT, 'KELVIN'),
                                  dimensions=(0, 0, 0, 0, 1, 0, 0), measure='IfcThermodynamicTemperatureMeasure')


def read_back_factor(model, name='DEGREE FAHRENHEIT'):
    """The ConversionFactor of the units `name` of an authored `model` as IfcOpenShell reads it back from the file, as the checker
    does: the SI literal of a difference stored in degrees Fahrenheit over the kelvin is the stored value times this, which may
    differ in the last digit from the stored value times 5/9 computed here (P10-138)."""
    import ifcopenshell
    factors = {u.ConversionFactor.ValueComponent.wrappedValue for u in ifcopenshell.open(str(model[1])).by_type('IfcConversionBasedUnit')
               if u.Name == name}
    assert len(factors) == 1, f'{model[1]}: factors of {name}: {sorted(factors)}'
    return factors.pop()


def sack(a):
    """A context-dependent mass unit: nothing says how many kilograms it is."""
    return a.file.create_entity('IfcContextDependentUnit', Dimensions=a.file.create_entity('IfcDimensionalExponents', 0, 1, 0, 0, 0, 0, 0),
                                UnitType='MASSUNIT', Name='sack')


# label -> (how the project unit is changed, the base measure it concerns, (SI literal of its property, of its quantity) when it
# is converted or None when it is refused, the derived measures free of it, compared in plain SI)
CHANGES = {
    'millikelvin': (lambda a: base_units.replace(a, TEMPERATURE_UNIT, a.unit(TEMPERATURE_UNIT, 'KELVIN', 'MILLI')), 'temperature', ('0.293',),
                    {'pressure', 'density', 'flow'}),
    'kilosecond': (lambda a: base_units.replace(a, 'TIMEUNIT', a.unit('TIMEUNIT', 'SECOND', 'KILO')), 'time', ('60000', '3600000'), {'density'}),
    'milligram': (lambda a: base_units.replace(a, 'MASSUNIT', a.unit('MASSUNIT', 'GRAM', 'MILLI')), 'mass', ('0.0024', '0.0024'), {'flow'}),
    'context-dependent mass': (lambda a: base_units.replace(a, 'MASSUNIT', sack(a)), 'mass', None, {'flow'}),
}


def plain_si(a):
    """Metres, square and cubic metres, the kilogram, the second and the kelvin: every unit an SI base unit."""
    a.assign(base_units.kelvin(a))


# label -> (millimetre lengths, how the project units are given, whether the project is otherwise in plain SI units)
PROJECTS = {'m': (False, plain_si, True), 'mm-degree': (True, base_units.metric_with_degrees, False),
            'ft-degree': (False, base_units.feet_and_degrees, False)}


def fill(project, change):
    def author(a):
        project(a)
        change(a)
        a.wall('w', a.props(*(a.single(kind, value, None, name) for name, (kind, value) in {**base_units.BASE, **DERIVED}.items())),
               a.qto(*(a.quantity(kind, value, name) for kind, (name, value, _) in base_units.QUANTITIES.items())))
    return author


class UnitScope(conversions.Case):
    assertBaseCompared = base_units.BaseUnits.assertBaseCompared
    assertBaseRefused = base_units.BaseUnits.assertBaseRefused
    assertBaseScaled = base_units.BaseUnits.assertBaseScaled

    def assertSaysNoBaseUnit(self, model, name, literal, reason=None):
        """The refusal of property `name`, in both facets, says the project gives its measure no SI base unit (and `reason`)."""
        expected = f'the project gives {MEASURE_OF[name]} no SI base unit'
        usages = {f'property {k}': v for k, v in quantities.QuantityCase.usages(self, 'IFCWALL', name, literal, None, 'P').items()}
        usages.update({f'attribute {k}': v for k, v in values.AttributeCase.usages(self, 'IFCPROPERTYSINGLEVALUE', name, 'NominalValue', literal).items()})
        for usage, (body, applies) in usages.items():
            with self.subTest(schema=model[0], file=model[1].name, value=name, usage=usage):
                report = self.report(*model[:2], body, applies)
                self.assertEqual('IFC_UNSUPPORTED_UNIT', (report['error'] or {}).get('code'), json.dumps(report))
                self.assertIn(expected, report['error']['message'], json.dumps(report))
                if reason:
                    self.assertIn(reason, report['error']['message'], json.dumps(report))

    def test_a_prefixed_base_unit_is_scaled_and_a_context_dependent_one_refused(self):
        """A millikelvin, a kilosecond and a milligram convert their own measure by their SI prefix (P10-135); a context-dependent
        mass unit refuses masses and says why; the other two base measures stay compared. In a project otherwise in plain SI units
        the derived measures free of that dimension stay compared too, and those that may hold it are refused."""
        for schema in SCHEMAS:
            for label, (milli, project, plain) in PROJECTS.items():
                for change, (how, concerned, scaled, free) in CHANGES.items():
                    model = self.author(f'scope-{label}-{change.replace(" ", "-")}', fill(project, how), schema, milli=milli)
                    for name in base_units.BASE:
                        with self.subTest(project=label, change=change, value=name):
                            if name != concerned:
                                self.assertBaseCompared(model, name)
                            elif scaled:
                                self.assertBaseScaled(model, name, *scaled)
                            else:
                                self.assertBaseRefused(model, name)
                    if not scaled:
                        self.assertSaysNoBaseUnit(model, concerned, repr(base_units.BASE[concerned][1]), 'IfcContextDependentUnit cannot be converted to SI')
                    for name, (_, stored) in DERIVED.items():
                        with self.subTest(project=label, change=change, value=name):
                            if plain and name in free:
                                self.assertCompared(model, name, repr(stored), repr(stored + 1))
                            else:
                                self.assertUnitRefused(model, name, repr(stored))

    def test_plain_number_attributes_are_scaled_or_refused_only_for_the_measure_of_that_unit(self):
        """A plain-number attribute of a mass, time or temperature measure is converted by the prefix of its project unit, or
        refused where that unit cannot be converted; a ratio is compared whatever the units."""
        values_given = {m: (lambda a, v=v: v) for m, v in base_units.ATTRIBUTES.items()}
        for schema in SCHEMAS:
            for label, (milli, project, _) in PROJECTS.items():
                for change, (how, concerned, scaled, _) in CHANGES.items():
                    model, found = measures.SchemaMeasures.author_measures(
                        self, f'scope-attributes-{label}-{change.replace(" ", "-")}', schema, milli, lambda a, p=project, h=how: (p(a), h(a)), values_given)
                    self.assertEqual([], sorted(base_units.NEEDED - set(found)), f'{schema}: found {sorted(found)}')
                    for measure, (entity, attribute) in found.items():
                        literal = repr(base_units.ATTRIBUTES[measure])
                        with self.subTest(project=label, change=change, measure=measure, entity=entity, attribute=attribute):
                            if base_units.NAMES.get(measure) == concerned and not scaled:
                                self.assertAttributeRefused(model, entity, None, attribute, literal)
                            elif base_units.NAMES.get(measure) == concerned:  # the attribute holds what the property holds
                                self.assertValue(model, entity, None, attribute, scaled[0])
                                self.assertValue(model, entity, None, attribute, literal, found=False)
                            else:
                                self.assertValue(model, entity, None, attribute, literal)
                                self.assertValue(model, entity, None, attribute, '1e9', found=False)

    def test_a_kilogram_of_its_own_is_compared_in_a_pound_project(self):
        """The own unit replaces the project's: a property or quantity in kilograms is compared in a project in pounds, where a
        mass without a unit of its own is in pounds and converted (P10-135)."""
        for schema in SCHEMAS:
            for label, (milli, project, _) in PROJECTS.items():
                def author(a, project=project):
                    project(a)
                    base_units.replace(a, 'MASSUNIT', base_units.pound(a))
                    kilogram = a.unit('MASSUNIT', 'GRAM', 'KILO')
                    a.wall('w', a.props(a.single('IfcMassMeasure', 2400.0, kilogram, 'own'), a.single('IfcMassMeasure', 2400.0, None, 'project')),
                           a.qto(a.quantity('Weight', 2400, 'NetWeight', kilogram)))
                model = self.author(f'scope-kilogram-in-pounds-{label}', author, schema, milli=milli)
                with self.subTest(project=label):
                    self.assertCompared(model, 'own', '2400', '1088.621688')
                    self.assertValue(model, 'IFCPROPERTYSINGLEVALUE', 'own', 'NominalValue', '2400')
                    self.assertValue(model, 'IFCPROPERTYSINGLEVALUE', 'own', 'NominalValue', '1088.621688', found=False)
                    self.assertParts(*model, 'IFCWALL', ['w'], ['w'], 'NetWeight', '2400', None, QTO)
                    self.assertParts(*model, 'IFCWALL', ['w'], [], 'NetWeight', '1088.621688', None, QTO)
                    self.assertValue(model, 'IFCQUANTITYWEIGHT', 'NetWeight', 'WeightValue', '2400')
                    self.assertCompared(model, 'project', '1088.621688', '2400')
                    self.assertValue(model, 'IFCPROPERTYSINGLEVALUE', 'project', 'NominalValue', '1088.621688')

    def test_degrees_celsius_refuse_only_absolute_temperatures(self):
        """A temperature difference is the same in kelvin and in degrees Celsius: a thermal transmittance stays compared in a
        project in plain SI units that measures temperatures in degrees Celsius, an absolute temperature does not."""
        for schema in SCHEMAS:
            how = lambda a: base_units.replace(a, TEMPERATURE_UNIT, a.unit(TEMPERATURE_UNIT, 'DEGREE_CELSIUS'))
            model = self.author('scope-celsius', fill(plain_si, how), schema)
            self.assertBaseRefused(model, 'temperature')
            self.assertSaysNoBaseUnit(model, 'temperature', '293.0')
            for name in ('mass', 'time'):
                self.assertBaseCompared(model, name)
            for name, (_, stored) in DERIVED.items():
                self.assertCompared(model, name, repr(stored), repr(stored + 1))

    def test_a_conversion_based_temperature_unit_is_refused(self):
        """Degrees Fahrenheit written as a plain IfcConversionBasedUnit (IFC2X3 has no unit with an offset): 5/9 K says nothing of
        the offset from absolute zero, so an absolute temperature in it, of the project or of its own, is refused with the
        reason, never read as 37.78 K (68 degrees Fahrenheit are 293.15 K); a time in hours of the same project is converted. A
        temperature difference (DeltaTConstant = 68; DeltaT_Constant in IFC2X3) needs no offset: it is 37.78 K (P10-137), 68
        times the factor read back (P10-138)."""
        for schema in SCHEMAS:
            delta = 'DeltaT_Constant' if schema == 'IFC2X3' else 'DeltaTConstant'

            def author(a):
                plain_si(a)
                base_units.replace(a, TEMPERATURE_UNIT, fahrenheit(a))
                base_units.replace(a, 'TIMEUNIT', base_units.hour(a))
                a.wall('w', a.props(a.single('IfcThermodynamicTemperatureMeasure', 68.0, None, 'project'),
                                    a.single('IfcThermodynamicTemperatureMeasure', 68.0, fahrenheit(a), 'own'),
                                    a.single('IfcTimeMeasure', 2.0, None, 'time')))
                a.file.create_entity('IfcStructuralLoadTemperature', Name='load', **{delta: 68.0})
            model = self.author('scope-fahrenheit', author, schema)
            for name in ('project', 'own'):
                for literal in ('68', '37.77777777777778', '293.15'):
                    with self.subTest(schema=schema, value=name, literal=literal):
                        self.assertUnitRefused(model, name, literal)
                        self.assertAttributeRefused(model, 'IFCPROPERTYSINGLEVALUE', name, 'NominalValue', literal)
                report = self.report(*model[:2], *quantities.QuantityCase.usages(self, 'IFCWALL', name, '293.15', None, 'P')['required'])
                self.assertIn('offset', (report['error'] or {}).get('message', ''), json.dumps(report))
            # a temperature difference, converted by the factor alone (P10-137), in IFC2X3 as in IFC4 and IFC4X3
            with self.subTest(schema=schema, value=delta):
                self.assertValue(model, 'IFCSTRUCTURALLOADTEMPERATURE', 'load', delta, repr(68.0 * read_back_factor(model)))
                self.assertValue(model, 'IFCSTRUCTURALLOADTEMPERATURE', 'load', delta, '68', found=False)
            self.assertCompared(model, 'time', '7200', '2')

    def test_degrees_celsius_inside_a_derived_unit_leave_the_kelvin_of_the_project(self):
        """A thermal transmittance unit per degree Celsius measures a difference: an absolute temperature stays compared in the
        project's kelvin (P10-135), in a project in metres, millimetres or feet; without a temperature unit it is refused."""
        for schema in SCHEMAS:
            for label, (milli, project, plain) in PROJECTS.items():
                how = lambda a: a.assign(base_units.celsius_transmittance(a))
                model = self.author(f'scope-celsius-inside-{label}', fill(project, how), schema, milli=milli)
                with self.subTest(project=label):
                    for name in base_units.BASE:
                        self.assertBaseCompared(model, name)
                    if plain:
                        for name, (_, stored) in DERIVED.items():
                            self.assertCompared(model, name, repr(stored), repr(stored + 1))
            how = lambda a: (a.assign(base_units.celsius_transmittance(a)), base_units.replace(a, TEMPERATURE_UNIT, None))
            model = self.author('scope-celsius-inside-no-kelvin', fill(lambda a: None, how), schema)
            self.assertBaseRefused(model, 'temperature')
            self.assertSaysNoBaseUnit(model, 'temperature', '293.0')


# schema -> {entity: {attribute: stored}}: unitless REAL attributes of a coordinate operation.
UNITLESS = {'IFC4': {'IfcMapConversion': {'Scale': 0.9996, 'XAxisAbscissa': 0.8, 'XAxisOrdinate': 0.6}},
            'IFC4X3': {'IfcMapConversion': {'Scale': 0.9996, 'XAxisAbscissa': 0.8, 'XAxisOrdinate': 0.6},
                       'IfcMapConversionScaled': {'Scale': 0.9996, 'FactorX': 0.9995, 'FactorY': 0.9994, 'FactorZ': 1.0002}}}
RATIOS = {'IfcNormalisedRatioMeasure': 0.5, 'IfcRatioMeasure': 0.25, 'IfcPositiveRatioMeasure': 0.75}
# label -> (millimetre lengths, how the project units are given)
ANY_PROJECT = {'m': (False, plain_si), 'mm': (True, lambda a: None), 'mm-degree': (True, base_units.metric_with_degrees),
               'ft-degree': (False, base_units.feet_and_degrees),
               'm-millikelvin': (False, lambda a: (plain_si(a), CHANGES['millikelvin'][0](a)))}


class UnitlessAttributes(conversions.Case):
    def test_unitless_real_attributes_of_a_map_conversion_are_compared_in_any_project(self):
        for schema, entities in UNITLESS.items():
            for label, (milli, project) in ANY_PROJECT.items():
                def author(a, project=project):
                    project(a)
                    crs = a.file.create_entity('IfcProjectedCRS', Name='EPSG:32721')
                    for entity, given in entities.items():
                        a.file.create_entity(entity, TargetCRS=crs, **given)
                model = self.author(f'unitless-{label}', author, schema, milli=milli)
                for entity, given in entities.items():
                    for attribute, stored in given.items():
                        with self.subTest(schema=schema, project=label, entity=entity, attribute=attribute):
                            self.assertValue(model, entity.upper(), None, attribute, repr(stored))
                            self.assertValue(model, entity.upper(), None, attribute, '1e9', found=False)

    def test_the_unitless_attributes_are_reals_in_the_schemas(self):
        """The test above needs these attributes, typed IfcReal; a schema that typed them otherwise would test nothing."""
        import ifcopenshell
        for schema, entities in UNITLESS.items():
            declared = ifcopenshell.ifcopenshell_wrapper.schema_by_name('IFC4X3_ADD2' if schema == 'IFC4X3' else schema)
            for entity, given in entities.items():
                types = {a.name(): a.type_of_attribute().as_named_type().declared_type().name()
                         for a in declared.declaration_by_name(entity).as_entity().all_attributes() if a.type_of_attribute().as_named_type()}
                with self.subTest(schema=schema, entity=entity):
                    self.assertEqual({name: 'IfcReal' for name in given}, {name: types.get(name) for name in given}, f'{schema} {entity}: {types}')

    def test_ratio_attributes_are_compared_in_any_project(self):
        values_given = {m: (lambda a, v=v: v) for m, v in RATIOS.items()}
        for schema in SCHEMAS:
            for label, (milli, project) in ANY_PROJECT.items():
                model, found = measures.SchemaMeasures.author_measures(self, f'ratios-{label}', schema, milli, project, values_given)
                self.assertIn('IfcNormalisedRatioMeasure', found, f'{schema}: found {sorted(found)}')
                for measure, (entity, attribute) in found.items():
                    with self.subTest(schema=schema, project=label, measure=measure, entity=entity, attribute=attribute):
                        self.assertValue(model, entity, None, attribute, repr(RATIOS[measure]))
                        self.assertValue(model, entity, None, attribute, '1e9', found=False)


# label -> how a project otherwise in plain SI units gets a mass, time or temperature unit other than its SI base unit
OTHER_BASE_UNITS = {
    'hour': lambda a: base_units.replace(a, 'TIMEUNIT', base_units.hour(a)),
    'pound': lambda a: base_units.replace(a, 'MASSUNIT', base_units.pound(a)),
    'millikelvin': CHANGES['millikelvin'][0],
    'kilosecond': CHANGES['kilosecond'][0],
    # Degrees Celsius of the project refuse numbers of any dimension too (P10-135); inside a derived unit beside the kelvin they
    # leave them compared (P10-136, test_ids_unit_followups3).
    'degrees Celsius': lambda a: base_units.replace(a, TEMPERATURE_UNIT, a.unit(TEMPERATURE_UNIT, 'DEGREE_CELSIUS')),
}


class NumbersOfAnyDimension(conversions.Case):
    """A number whose type says nothing of its dimension (IfcNumericMeasure, a bare REAL) may hold mass, time or temperature,
    so any project unit other than an SI base unit refuses it, also one of mass, time or temperature."""

    def test_a_quantity_number_without_a_unit_needs_a_project_in_plain_si(self):
        def author(change):
            def fill(a):
                plain_si(a)
                if change:
                    change(a)
                a.file.create_entity('IfcQuantityNumber', Name='n', NumberValue=2.0)
            return fill
        for label, change in {'plain SI': None, **OTHER_BASE_UNITS}.items():
            model = self.author(f'number-{label.replace(" ", "-")}', author(change), 'IFC4X3')
            with self.subTest(project=label):
                if change is None:
                    self.assertValue(model, 'IFCQUANTITYNUMBER', 'n', 'NumberValue', '2')
                    self.assertValue(model, 'IFCQUANTITYNUMBER', 'n', 'NumberValue', '3', found=False)
                else:
                    self.assertAttributeRefused(model, 'IFCQUANTITYNUMBER', 'n', 'NumberValue', '2')

    def test_a_parameter_value_attribute_needs_a_project_in_plain_si(self):
        """IfcSweptDiskSolid.StartParam, an IfcParameterValue, may be a length or an angle: refused beside any unit of mass,
        time or temperature other than its SI base unit, degrees Celsius included."""
        def author(change):
            def fill(a):
                plain_si(a)
                if change:
                    change(a)
                a.file.create_entity('IfcSweptDiskSolid', Radius=0.1, StartParam=0.5)
            return fill
        for schema in SCHEMAS:
            for label, change in {'plain SI': None, **OTHER_BASE_UNITS}.items():
                model = self.author(f'parameter-{label.replace(" ", "-")}', author(change), schema)
                with self.subTest(schema=schema, project=label):
                    if change is None:
                        self.assertValue(model, 'IFCSWEPTDISKSOLID', None, 'StartParam', '0.5')
                        self.assertValue(model, 'IFCSWEPTDISKSOLID', None, 'StartParam', '0.6', found=False)
                    else:
                        self.assertAttributeRefused(model, 'IFCSWEPTDISKSOLID', None, 'StartParam', '0.5')

    def test_the_parameter_value_attribute_is_one_in_the_schemas(self):
        """The test above needs StartParam typed IfcParameterValue; a schema that typed it otherwise would test nothing."""
        import ifcopenshell
        for schema in SCHEMAS:
            declared = ifcopenshell.ifcopenshell_wrapper.schema_by_name('IFC4X3_ADD2' if schema == 'IFC4X3' else schema)
            types = {a.name(): a.type_of_attribute().as_named_type().declared_type().name()
                     for a in declared.declaration_by_name('IfcSweptDiskSolid').as_entity().all_attributes() if a.type_of_attribute().as_named_type()}
            with self.subTest(schema=schema):
                self.assertEqual('IfcParameterValue', types.get('StartParam'), f'{schema}: {types}')

    def test_a_derived_measure_attribute_is_refused_only_by_a_unit_it_may_hold(self):
        """IfcStructuralLoadLinearForce.LinearForceX, a force per length (kg/s2), holds time but no temperature."""
        def author(change):
            def fill(a):
                plain_si(a)
                if change:
                    change(a)
                a.file.create_entity('IfcStructuralLoadLinearForce', Name='f', LinearForceX=5.0)
            return fill
        for schema in SCHEMAS:
            for label, change, refused in [('plain SI', None, False), ('millikelvin', CHANGES['millikelvin'][0], False),
                                           ('kilosecond', CHANGES['kilosecond'][0], True)]:
                model = self.author(f'linear-force-{label.replace(" ", "-")}', author(change), schema)
                with self.subTest(schema=schema, project=label):
                    if refused:
                        self.assertAttributeRefused(model, 'IFCSTRUCTURALLOADLINEARFORCE', 'f', 'LinearForceX', '5')
                    else:
                        self.assertValue(model, 'IFCSTRUCTURALLOADLINEARFORCE', 'f', 'LinearForceX', '5')
                        self.assertValue(model, 'IFCSTRUCTURALLOADLINEARFORCE', 'f', 'LinearForceX', '6', found=False)


class SharedAsStoredRule(unittest.TestCase):
    """The as-stored rule on stand-ins for project units: it needs no IfcOpenShell, so it runs everywhere."""

    def setUp(self):
        self.ids = base.load('bim_ids_check', base.CHECKER)

    @staticmethod
    def si(unit_type, name, prefix=None):
        return conversions._Entity('IfcSIUnit', ('IfcNamedUnit',), UnitType=unit_type, Name=name, Prefix=prefix)

    def units(self, *temperature_units, time=('SECOND', None), mass=('GRAM', 'KILO'), extra=()):
        units = [self.si('LENGTHUNIT', 'METRE'), self.si('MASSUNIT', *mass), self.si('TIMEUNIT', *time),
                 *(self.si(TEMPERATURE_UNIT, *unit) for unit in temperature_units), *extra]
        return self.ids._Units(units)

    def rule(self, *temperature_units, **given):
        return self.units(*temperature_units, **given)._as_stored

    def celsius_inside(self):
        """W/(m2 degree Celsius): degrees Celsius inside a derived unit."""
        elements = [conversions._Entity('IfcDerivedUnitElement', Unit=unit, Exponent=exponent)
                    for unit, exponent in [(self.si('POWERUNIT', 'WATT'), 1), (self.si('LENGTHUNIT', 'METRE'), -2),
                                           (self.si(TEMPERATURE_UNIT, 'DEGREE_CELSIUS'), -1)]]
        return conversions._Entity('IfcDerivedUnit', Elements=elements, UnitType='THERMALTRANSMITTANCEUNIT')

    def value(self, units, kind, stored):
        return units.property_value(conversions._Entity(kind, wrappedValue=stored), 'x')

    def test_degrees_celsius_are_refused_in_the_as_stored_rule(self):
        for given in [(('DEGREE_CELSIUS', None),), (('KELVIN', None), ('DEGREE_CELSIUS', None))]:
            with self.subTest(units=given):
                rule = self.rule(*given)
                self.assertFalse(rule('IFCTHERMODYNAMICTEMPERATUREMEASURE'))
                self.assertTrue(rule('IFCTHERMALTRANSMITTANCEMEASURE'))  # a difference is the same in both
                self.assertTrue(rule('IFCTIMEMEASURE'))
        self.assertTrue(self.rule(('KELVIN', None))('IFCTHERMODYNAMICTEMPERATUREMEASURE'))

    def test_degrees_celsius_inside_a_derived_unit_leave_the_kelvin_of_the_project(self):
        """P10-135: only the project's temperature unit says what an absolute temperature is in."""
        rule = self.rule(('KELVIN', None), extra=[self.celsius_inside()])
        self.assertTrue(rule('IFCTHERMODYNAMICTEMPERATUREMEASURE'))
        self.assertTrue(rule('IFCTHERMALTRANSMITTANCEMEASURE'))
        self.assertAlmostEqual(293.0, self.value(self.units(('KELVIN', None), extra=[self.celsius_inside()]), 'IfcThermodynamicTemperatureMeasure', 293.0))
        self.assertAlmostEqual(0.293, self.value(self.units(('KELVIN', 'MILLI'), extra=[self.celsius_inside()]), 'IfcThermodynamicTemperatureMeasure', 293.0))
        self.assertFalse(self.rule(extra=[self.celsius_inside()])('IFCTHERMODYNAMICTEMPERATUREMEASURE'))  # no kelvin beside them

    def test_a_prefixed_base_unit_scales_its_own_measure(self):
        """P10-135: a millikelvin, a kilosecond, a milligram and a gram are converted by their SI prefix."""
        kelvin = (('KELVIN', None),)
        for given, other, measure, stored, expected in [
                ((('KELVIN', 'MILLI'),), {}, 'IfcThermodynamicTemperatureMeasure', 293.0, 0.293),
                (kelvin, {'time': ('SECOND', 'KILO')}, 'IfcTimeMeasure', 60.0, 60000.0),
                (kelvin, {'mass': ('GRAM', 'MILLI')}, 'IfcMassMeasure', 2400.0, 0.0024),
                (kelvin, {'mass': ('GRAM', None)}, 'IfcMassMeasure', 2400.0, 2.4),
                (kelvin, {}, 'IfcMassMeasure', 2400.0, 2400.0)]:
            with self.subTest(units=given, other=other, measure=measure):
                self.assertAlmostEqual(expected, self.value(self.units(*given, **other), measure, stored), delta=1e-9 * expected)

    def test_a_conversion_based_temperature_unit_is_refused_on_stand_ins(self):
        exponents = conversions._Entity('IfcDimensionalExponents', LengthExponent=0, MassExponent=0, TimeExponent=0, ElectricCurrentExponent=0,
                                        ThermodynamicTemperatureExponent=1, AmountOfSubstanceExponent=0, LuminousIntensityExponent=0)
        factor = conversions._Entity('IfcMeasureWithUnit', ValueComponent=conversions._Entity('IfcThermodynamicTemperatureMeasure', wrappedValue=5 / 9),
                                     UnitComponent=self.si(TEMPERATURE_UNIT, 'KELVIN'))
        fahrenheit = conversions._Entity('IfcConversionBasedUnit', ('IfcNamedUnit',), UnitType=TEMPERATURE_UNIT, Name='DEGREE FAHRENHEIT',
                                         Dimensions=exponents, ConversionFactor=factor)
        for label, read in [('project', lambda: self.value(self.ids._Units([self.si('LENGTHUNIT', 'METRE'), fahrenheit]), 'IfcThermodynamicTemperatureMeasure', 68.0)),
                            ('own', lambda: self.ids._Units([self.si(TEMPERATURE_UNIT, 'KELVIN')]).own_value(
                                conversions._Entity('IfcThermodynamicTemperatureMeasure', wrappedValue=68.0), fahrenheit, 'x'))]:
            with self.subTest(unit=label), self.assertRaises(self.ids.IdsError) as caught:
                read()
            self.assertEqual('IFC_UNSUPPORTED_UNIT', caught.exception.code)
            self.assertIn('offset', caught.exception.message)

    def test_a_base_unit_that_cannot_be_converted_is_refused_with_the_reason(self):
        sack = conversions._Entity('IfcContextDependentUnit', ('IfcNamedUnit',), UnitType='MASSUNIT', Name='sack')
        units = self.ids._Units([self.si('LENGTHUNIT', 'METRE'), sack])
        with self.assertRaises(self.ids.IdsError) as caught:
            self.value(units, 'IfcMassMeasure', 2400.0)
        self.assertEqual('IFC_UNSUPPORTED_UNIT', caught.exception.code)
        self.assertIn('the project gives IFCMASSMEASURE no SI base unit', caught.exception.message)
        self.assertIn('IfcContextDependentUnit cannot be converted to SI', caught.exception.message)
        for celsius in [self.units(('DEGREE_CELSIUS', None)), self.units(('KELVIN', None), ('DEGREE_CELSIUS', None)), self.units(extra=[self.celsius_inside()])]:
            with self.subTest(units=celsius.units), self.assertRaises(self.ids.IdsError) as caught:
                self.value(celsius, 'IfcThermodynamicTemperatureMeasure', 293.0)
            self.assertIn('the project gives IFCTHERMODYNAMICTEMPERATUREMEASURE no SI base unit', caught.exception.message)

    def test_a_prefixed_base_unit_refuses_only_the_measures_that_hold_it(self):
        rule = self.rule(('KELVIN', 'MILLI'))
        self.assertEqual((False, True, True, True, False),
                         tuple(rule(k) for k in ('IFCTHERMODYNAMICTEMPERATUREMEASURE', 'IFCTIMEMEASURE', 'IFCMASSMEASURE', 'IFCPRESSUREMEASURE',
                                                 'IFCTHERMALTRANSMITTANCEMEASURE')))
        rule = self.rule(('KELVIN', None), time=('SECOND', 'KILO'))
        self.assertEqual((True, False, True, False, True),
                         tuple(rule(k) for k in ('IFCTHERMODYNAMICTEMPERATUREMEASURE', 'IFCTIMEMEASURE', 'IFCMASSMEASURE', 'IFCPRESSUREMEASURE',
                                                 'IFCMASSDENSITYMEASURE')))

    def test_a_number_of_any_dimension_needs_a_project_in_plain_si(self):
        """A bare REAL (kind ''), an IfcNumericMeasure or an IfcParameterValue may hold any dimension."""
        for kind in ('', 'IFCNUMERICMEASURE', 'IFCPARAMETERVALUE'):
            with self.subTest(kind=kind):
                self.assertTrue(self.rule(('KELVIN', None))(kind))
                self.assertFalse(self.rule(('KELVIN', 'MILLI'))(kind))
                self.assertFalse(self.rule(('KELVIN', None), time=('SECOND', 'KILO'))(kind))
                self.assertFalse(self.rule(('KELVIN', None), mass=('GRAM', None))(kind))
                # Degrees Celsius of the project (P10-135), or inside a derived unit with no kelvin; beside the kelvin they
                # measure differences, as kelvin do (P10-136).
                self.assertFalse(self.rule(('DEGREE_CELSIUS', None))(kind))
                self.assertFalse(self.rule(extra=[self.celsius_inside()])(kind))
                self.assertTrue(self.rule(('KELVIN', None), extra=[self.celsius_inside()])(kind))

    def test_the_measures_listed_free_of_time_and_temperature_are_measures(self):
        for name in ('_MASS_FREE', '_TIME_FREE', '_TEMPERATURE_FREE'):
            listed = getattr(self.ids, name)
            with self.subTest(listed=name):
                self.assertEqual([], sorted(k for k in listed if not (k.startswith('IFC') and k.endswith('MEASURE'))))


class DimensionTable(unittest.TestCase):
    """The free-of-mass, time and temperature lists come from one table of the SI dimensions of each measure (P10-135)."""

    # (length, mass, time, electric current, temperature, amount of substance, luminous intensity)
    EXPECTED = {'IFCMASSMEASURE': (0, 1, 0, 0, 0, 0, 0), 'IFCTIMEMEASURE': (0, 0, 1, 0, 0, 0, 0),
                'IFCTHERMODYNAMICTEMPERATUREMEASURE': (0, 0, 0, 0, 1, 0, 0), 'IFCLENGTHMEASURE': (1, 0, 0, 0, 0, 0, 0),
                'IFCPRESSUREMEASURE': (-1, 1, -2, 0, 0, 0, 0), 'IFCMASSDENSITYMEASURE': (-3, 1, 0, 0, 0, 0, 0),
                'IFCVOLUMETRICFLOWRATEMEASURE': (3, 0, -1, 0, 0, 0, 0), 'IFCTHERMALTRANSMITTANCEMEASURE': (0, 1, -3, 0, -1, 0, 0),
                'IFCLINEARFORCEMEASURE': (0, 1, -2, 0, 0, 0, 0), 'IFCELECTRICVOLTAGEMEASURE': (2, 1, -3, -1, 0, 0, 0),
                'IFCVAPORPERMEABILITYMEASURE': (0, 0, 1, 0, 0, 0, 0), 'IFCTHERMALRESISTANCEMEASURE': (0, -1, 3, 0, 1, 0, 0),
                'IFCMOLECULARWEIGHTMEASURE': (0, 1, 0, 0, 0, -1, 0)}
    # Measures whose dimension does not show a mass that their unit holds: a heating value is in joules per kilogram.
    PER_MASS = {'IFCHEATINGVALUEMEASURE', 'IFCSPECIFICHEATCAPACITYMEASURE', 'IFCABSORBEDDOSEMEASURE', 'IFCDOSEEQUIVALENTMEASURE',
                'IFCVAPORPERMEABILITYMEASURE'}

    def setUp(self):
        self.ids = base.load('bim_ids_check', base.CHECKER)
        self.table = self.ids._MEASURE_DIMENSIONS

    def test_the_table_gives_the_si_dimensions_of_the_measures(self):
        for measure, exponents in self.EXPECTED.items():
            with self.subTest(measure=measure):
                self.assertEqual(exponents, self.table[measure][0])
        for measure, entry in self.table.items():
            with self.subTest(measure=measure):
                if entry is not None:
                    self.assertEqual(7, len(entry[0]))
                    self.assertTrue(all(isinstance(e, int) for e in entry[0]))
                    self.assertTrue(set(entry[1]) <= {'mass', 'time', 'temperature'})

    def test_the_free_lists_come_from_the_table(self):
        for name, index in (('_MASS_FREE', 1), ('_TIME_FREE', 2), ('_TEMPERATURE_FREE', 4)):
            dimension = name[1:-5].lower()
            expected = {m for m, entry in self.table.items() if entry is not None and entry[0][index] == 0 and dimension not in entry[1]}
            with self.subTest(listed=name):
                self.assertEqual(sorted(expected), sorted(getattr(self.ids, name)))
        self.assertEqual([], sorted(self.PER_MASS & set(self.ids._MASS_FREE)))
        self.assertIn('IFCVOLUMETRICFLOWRATEMEASURE', self.ids._MASS_FREE)
        self.assertIn('IFCMASSDENSITYMEASURE', self.ids._TIME_FREE)
        self.assertNotIn('IFCTHERMALTRANSMITTANCEMEASURE', self.ids._TEMPERATURE_FREE)
        self.assertIn('IFCPRESSUREMEASURE', self.ids._TEMPERATURE_FREE)

    def test_the_table_holds_every_measure_type_of_the_schemas_and_no_other(self):
        try:
            import ifcopenshell
        except ImportError:
            self.skipTest('IfcOpenShell is not installed')
        measures = set()
        for version in self.ids.IFC_VERSIONS:
            schema = ifcopenshell.ifcopenshell_wrapper.schema_by_name(version)
            measures |= {d.name().upper() for d in schema.declarations() if d.as_type_declaration() and d.name().endswith('Measure')}
        self.assertEqual(([], []), (sorted(measures - set(self.table)), sorted(set(self.table) - measures)))


if __name__ == '__main__':
    unittest.main()
