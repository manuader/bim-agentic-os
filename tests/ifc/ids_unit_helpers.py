"""Helpers shared by the IDS unit follow-ups on authored temperature files, follow-ups 6 to 9 (P10-139 to P10-142) and
follow-ups 10 (P10-143): one place for the way such a file is authored and its refusal read, so that no follow-up borrows another's test
case. Not a test module itself."""
import json

import test_ids_base_units as base_units
import test_ids_conversion_units as conversions
import test_ids_quantities as quantities
import test_ids_unit_followups3 as followups3
import test_ids_unit_scope as scope

TEMPERATURE_UNIT = scope.TEMPERATURE_UNIT
TEMPERATURE = 'IfcThermodynamicTemperatureMeasure'
LOAD = followups3.LOAD
SCHEMAS_WITH_OFFSET = ('IFC4', 'IFC4X3')  # IFC2X3 has no IfcConversionBasedUnitWithOffset
WITH_OFFSET = 'IfcConversionBasedUnitWithOffset'
NO_OFFSET = 'gives no offset from absolute zero'


def read_back_units(model, name):
    """The units called `name` in an authored `model`, as IfcOpenShell reads them back from the file: (entity, ConversionOffset)
    for each, the offset None when the entity has no such attribute."""
    import ifcopenshell
    return sorted((u.is_a(), getattr(u, 'ConversionOffset', None))
                  for u in ifcopenshell.open(str(model[1])).by_type('IfcNamedUnit') if getattr(u, 'Name', None) == name)


class AuthoredTemperatures(conversions.Case):
    """A wall with a property `temperature` = 20 (IfcThermodynamicTemperatureMeasure), in a project in plain SI units whose
    temperature unit is replaced; with `load`, also an IfcStructuralLoadTemperature `load` with DeltaTConstant = 20."""

    def author_temperature(self, label, unit, schema, load=False):
        """The load only on request (P10-143): a test that never reads it gets a file without it, which holds only what it pins."""
        def fill(a):
            scope.plain_si(a)
            base_units.replace(a, TEMPERATURE_UNIT, unit(a))
            a.wall('w', a.props(a.single(TEMPERATURE, 20.0, None, 'temperature')))
            if load:
                a.file.create_entity(LOAD, Name='load', DeltaTConstant=20.0)
        return self.author(label, fill, schema)

    def message(self, model, literal):
        """The refusal message of the property `temperature` compared to `literal` ('' when not refused), and the report."""
        report = self.report(*model[:2], *quantities.QuantityCase.usages(self, 'IFCWALL', 'temperature', literal, None, 'P')['required'])
        return (report['error'] or {}).get('message', ''), json.dumps(report)

    def load_message(self, model, literal):
        """The same for the attribute DeltaTConstant of `load`."""
        report = self.report(*model[:2], *followups3.values_usage(self, LOAD.upper(), 'load', 'DeltaTConstant', literal))
        return (report['error'] or {}).get('message', ''), json.dumps(report)
