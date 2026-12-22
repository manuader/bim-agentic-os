"""IDS unit follow-ups 10 (P10-143), on models authored with IfcOpenShell and on stand-ins.

The refusal of a unit with a non-zero ConversionOffset names the unit and its offset (P10-142); an offset that is missing or not
a number is now worded as such, never as Python writes it (None, nan). The authored temperature files of the follow-ups hold an
IfcStructuralLoadTemperature only when the test reads it, so the files of follow-ups 6 hold none. The follow-ups 6 to 8 read the
shared constants from the helper instead of keeping aliases of them, and the helper's docstring names the follow-ups it serves."""
import inspect
import unittest

import ids_unit_helpers as helpers
import test_ids_conversion_units as conversions
import test_ids_unit_followups4 as followups4
import test_ids_unit_followups6 as followups6
import test_ids_unit_followups7 as followups7
import test_ids_unit_followups8 as followups8

FAHRENHEIT = followups8.FAHRENHEIT
RANKINE = followups8.RANKINE
# The constants of the helper that the follow-ups 6 to 8 kept as aliases until P10-143.
HELPER_CONSTANTS = ('TEMPERATURE_UNIT', 'TEMPERATURE', 'SCHEMAS_WITH_OFFSET', 'WITH_OFFSET', 'NO_OFFSET', 'LOAD')


def refused_for(name, what):
    """The refusal of a unit called `name` whose ConversionOffset is `what` ('missing', 'not a number')."""
    return f"{helpers.WITH_OFFSET} {name!r} cannot be converted to SI: its ConversionOffset is {what};"


class AuthoredLoads(helpers.AuthoredTemperatures):
    def test_an_authored_temperature_file_holds_a_structural_load_only_when_asked(self):
        """Without `load` the file holds the wall and its unit and no IfcStructuralLoadTemperature; with it, the one load."""
        import ifcopenshell
        for schema in helpers.SCHEMAS_WITH_OFFSET:
            for load, expected in ((False, []), (True, ['load'])):
                model = self.author_temperature(f'loads10-{load}', followups6.rankine, schema, load=load)
                with self.subTest(schema=schema, load=load):
                    held = ifcopenshell.open(str(model[1]))
                    self.assertEqual(expected, [entity.Name for entity in held.by_type(helpers.LOAD)])
                    self.assertEqual([(helpers.WITH_OFFSET, 0.0)], helpers.read_back_units(model, RANKINE))


class StandIns(followups4.TemperatureStandIns, unittest.TestCase):
    """The wording and the test layout of P10-143: they need no IfcOpenShell, so they run everywhere."""

    def refusals(self, unit):
        """The refusals of an absolute temperature (a property, an attribute) and of a temperature difference in `unit`."""
        units = self.units(unit)
        return (self.refusal(lambda: units.property_value(conversions._Entity(helpers.TEMPERATURE, wrappedValue=20.0), 'x')),
                self.refusal(lambda: self.delta(units, 20.0, entity='IfcLightSourceGoniometric', name='ColourTemperature')),
                self.refusal(lambda: self.delta(units, 20.0)))

    def test_a_missing_or_not_a_number_offset_is_worded_readably(self):
        """A ConversionOffset that is missing or not a number, directly or as the factor's unit of a unit of offset zero: the
        refusal says so in words and names the unit refused, never None or nan."""
        for offset, what, raw in ((None, 'missing', 'None'), (float('nan'), 'not a number', 'nan')):
            inner = self.fahrenheit(entity=helpers.WITH_OFFSET, ConversionOffset=offset)
            nested = self.fahrenheit(inner, entity=helpers.WITH_OFFSET, name=RANKINE, ConversionOffset=0.0)
            for depth, unit in (('direct', inner), ('nested', nested)):
                for message in self.refusals(unit):
                    with self.subTest(offset=raw, depth=depth):
                        self.assertIn('without offset', message)
                        self.assertIn(refused_for(FAHRENHEIT, what), message)
                        self.assertNotRegex(message, rf'\b{raw}\b')
                        self.assertNotIn('not zero', message)  # nothing to compare with zero
                        self.assertNotIn(helpers.NO_OFFSET, message)
                        self.assertNotIn(RANKINE, message)

    def test_a_numeric_offset_is_still_written_as_the_number(self):
        """Directly or as the factor's unit of a unit of offset zero (P10-144): the number, the unit refused, never the outer one."""
        for offset in (-459.67, 1.0):
            inner = self.fahrenheit(entity=helpers.WITH_OFFSET, ConversionOffset=offset)
            nested = self.fahrenheit(inner, entity=helpers.WITH_OFFSET, name=RANKINE, ConversionOffset=0.0)
            for depth, unit in (('direct', inner), ('nested', nested)):
                for message in self.refusals(unit):
                    with self.subTest(offset=offset, depth=depth):
                        self.assertIn(f"{helpers.WITH_OFFSET} {FAHRENHEIT!r} cannot be converted to SI: its ConversionOffset is "
                                      f"{offset!r}, not zero;", message)
                        self.assertNotIn(RANKINE, message)

    def test_the_offset_branch_comment_is_a_plain_sentence(self):
        source = inspect.getsource(self.ids._si_factor)
        self.assertNotIn('Named as the unit that gives no offset from absolute zero is:', source)
        self.assertNotIn("the factor's unit of the project's (P10-142)", source)

    def test_the_helper_takes_the_structural_load_on_request(self):
        parameter = inspect.signature(helpers.AuthoredTemperatures.author_temperature).parameters.get('load')
        self.assertIsNotNone(parameter)
        self.assertIs(False, parameter.default)

    def test_the_files_of_follow_ups_6_ask_for_no_structural_load(self):
        source = inspect.getsource(followups6)
        self.assertNotIn('load=True', source)
        self.assertNotIn('load_message', source)

    def test_the_helper_docstring_names_follow_ups_6_to_9(self):
        doc = ' '.join(helpers.__doc__.split())
        self.assertIn('follow-ups 6 to 9', doc)
        self.assertIn('P10-139 to P10-142', doc)

    def test_follow_ups_6_to_8_keep_no_aliases_of_the_helper_constants(self):
        for module in (followups6, followups7, followups8):
            for name in HELPER_CONSTANTS:
                with self.subTest(module=module.__name__, name=name):
                    self.assertFalse(hasattr(module, name), f'{module.__name__}.{name} aliases helpers.{name}')


if __name__ == '__main__':
    unittest.main()
