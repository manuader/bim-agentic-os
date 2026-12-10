"""IDS entity names that could find nothing (P10-128), and exact integers, on models authored with IfcOpenShell."""
import json
import unittest

import test_ids as base
import test_ids_partof as partof

OPTIONAL = 'minOccurs="0" maxOccurs="unbounded"'
REQUIRED = 'minOccurs="1" maxOccurs="unbounded"'
PROHIBITED = 'minOccurs="0" maxOccurs="0"'
SCHEMAS = ('IFC2X3', 'IFC4', 'IFC4X3')
TOKENS = {'IFC4X3': 'IFC4X3_ADD2'}


def names(*values):
    """A simpleValue, or an enumeration of several names."""
    return partof.simple(values[0]) if len(values) == 1 else partof.strings(*(('enumeration', v) for v in values))


def entity(*values, predefined=None):
    """`predefined` is the XML of the restriction on predefinedType."""
    predefined = f'<ids:predefinedType>{predefined}</ids:predefinedType>' if predefined else ''
    return f'<ids:entity><ids:name>{names(*values)}</ids:name>{predefined}</ids:entity>'


def applies(*values, occurs=OPTIONAL, predefined=None):
    return f'<ids:applicability {occurs}>{entity(*values, predefined=predefined)}</ids:applicability>'


def places(*values):
    """Every place of a specification that accepts an entity name, as (requirements, applicability)."""
    found = {f'applicability {occurs}': ('', applies(*values, occurs=occurs)) for occurs in (OPTIONAL, REQUIRED, PROHIBITED)}
    for applicable in ('IFCWALL', 'IFCDOOR'):  # the models hold walls and no door, so the rule may never be reached
        found[f'requirement on {applicable}'] = base.requirement(entity(*values)), applies(applicable)
        found[f'prohibited parent of {applicable}'] = base.requirement(partof.part_of(names(*values), cardinality='prohibited')), applies(applicable)
    found['parent in applicability'] = '', partof.applicability(extra=partof.part_of(names(*values)))
    return found


class EntityCase(partof.ModelCase):
    @classmethod
    def setUpClass(cls):
        super().setUpClass()
        cls.models = {}
        for schema in SCHEMAS:
            a = partof.Author(schema)
            stair = {'NumberOfRiser' if schema == 'IFC2X3' else 'NumberOfRisers': 5000001}
            a.new('IfcStairFlight', 'stair', **stair)
            for wall, value in [('exact', 5000000), ('next', 5000001)]:
                count = value if schema == 'IFC4X3' else float(value)  # NUMBER before IFC4X3, INTEGER in it
                properties = [a.file.create_entity('IfcPropertySingleValue', Name=kind, NominalValue=a.file.create_entity(kind, v))
                              for kind, v in [('IfcInteger', value), ('IfcReal', float(value)), ('IfcCountMeasure', count)]]
                a.new('IfcRelDefinesByProperties', RelatedObjects=[a.new('IfcWall', wall)],
                      RelatingPropertyDefinition=a.new('IfcPropertySet', 'P', HasProperties=properties))
            path = cls.dir / f'{schema}.ifc'
            a.file.write(str(path))
            cls.models[schema] = path, a.names

    def check(self, schema, body, applicability, versions=None):
        case = self.dir / 'case.ids'
        versions = ' '.join(TOKENS.get(v, v) for v in versions or [schema])
        case.write_text(base.spec(body, f'name="s" ifcVersion="{versions}"', applicability), encoding='utf-8')
        return self.ids.check(case, self.models[schema][0])


class EntityNames(EntityCase):
    def assertNamesRefused(self, code, *values, schemas=SCHEMAS, versions=None):
        for schema in schemas:
            for place, (body, applicability) in places(*values).items():
                with self.subTest(schema=schema, versions=versions, names=values, place=place):
                    report = self.check(schema, body, applicability, versions)
                    self.assertEqual(code, (report['error'] or {}).get('code'), json.dumps(report))
                    self.assertEqual(2, self.ids.EXIT_CODES[report['status']])

    def test_abstract_classes_are_refused(self):
        for values in [('IFCELEMENT',), ('IfcProduct',), ('IFCWALL', 'IFCELEMENT'), ('IFCELEMENT', 'IFCWALL')]:
            self.assertNamesRefused('IDS_UNSUPPORTED_FACET', *values)

    def test_names_unknown_to_every_listed_schema_are_refused(self):
        for values in [('IFCWAL',), ('IFCLABEL',), ('IFCWALL', 'IFCWAL')]:
            self.assertNamesRefused('IDS_UNKNOWN_ENTITY', *values)
            self.assertNamesRefused('IDS_UNKNOWN_ENTITY', *values, versions=SCHEMAS)
        # Real classes, but of a version the specification does not list.
        self.assertNamesRefused('IDS_UNKNOWN_ENTITY', 'IFCDISTRIBUTIONSYSTEM', schemas=['IFC2X3'])
        self.assertNamesRefused('IDS_UNKNOWN_ENTITY', 'IFCROAD', schemas=['IFC2X3', 'IFC4'], versions=['IFC2X3', 'IFC4'])

    def test_a_class_of_another_listed_version_finds_nothing(self):
        """No element of the file can be of that class, so evaluating it is exact, not a skipped check."""
        versions = ['IFC2X3', 'IFC4']
        other = 'IFCDISTRIBUTIONSYSTEM'  # new in IFC4
        for occurs, status in [(OPTIONAL, 'pass'), (PROHIBITED, 'pass'), (REQUIRED, 'fail')]:
            for values, count in [((other,), 0), ((other, 'IFCWALL'), 2)]:
                want = {OPTIONAL: 'pass', PROHIBITED: 'fail', REQUIRED: 'pass'}[occurs] if count else status
                with self.subTest(occurs=occurs, names=values):
                    report = self.check('IFC2X3', '', applies(*values, occurs=occurs), versions)
                    self.assertIsNone(report['error'], json.dumps(report))
                    self.assertEqual((want, count), (report['status'], report['specifications'][0]['applicable_count']), json.dumps(report))
        for body, want in [(entity(other, 'IFCWALL'), 'pass'), (entity(other), 'fail'),
                           (partof.part_of(other, cardinality='prohibited'), 'pass'), (partof.part_of(other, cardinality='required'), 'fail')]:
            with self.subTest(requirement=body):
                report = self.check('IFC2X3', base.requirement(body), applies('IFCWALL'), versions)
                self.assertEqual((None, want), (report['error'], report['status']), json.dumps(report))

    def test_a_class_that_is_abstract_where_it_exists_is_refused(self):
        self.assertNamesRefused('IDS_UNSUPPORTED_FACET', 'IFCSPATIALELEMENT', schemas=['IFC2X3'], versions=['IFC2X3', 'IFC4'])

    def test_a_specification_for_another_schema_is_skipped_unread(self):
        report = self.check('IFC4', '', applies('IFCELEMENT'), ['IFC2X3'])
        self.assertEqual((None, 'skipped'), (report['error'], report['specifications'][0]['status']), json.dumps(report))


class PredefinedTypes(EntityCase):
    def assertTypeRefused(self, code, name, predefined, schemas=SCHEMAS):
        usages = {occurs: ('', applies(name, occurs=occurs, predefined=predefined)) for occurs in (OPTIONAL, REQUIRED, PROHIBITED)}
        usages['requirement'] = base.requirement(entity(name, predefined=predefined)), applies(name)
        for schema in schemas:
            for usage, rule in usages.items():
                with self.subTest(schema=schema, predefined=predefined, usage=usage):
                    report = self.check(schema, *rule)
                    self.assertEqual(code, (report['error'] or {}).get('code'), json.dumps(report))
                    self.assertEqual(2, self.ids.EXIT_CODES[report['status']])

    def test_userdefined_is_refused(self):
        """It stands for the text in ObjectType or ElementType, so the literal would find nothing."""
        for predefined in [names('USERDEFINED'), names('STRAIGHT', 'USERDEFINED'), partof.strings(('pattern', 'ST.*'), ('pattern', 'USERDEFINED'))]:
            self.assertTypeRefused('IDS_UNSUPPORTED_RESTRICTION', 'IFCSTAIRFLIGHT', predefined)


class PredefinedTypesOnModels(partof.ModelCase):
    """Each model holds only what a test is about, because one refusal invalidates the whole report."""

    def author(self, label, schema, *items):
        """`items` = (class, Name, attributes, type class or None, attributes of the type). A footing is part of each item."""
        a = partof.Author(schema)
        for kind, name, attributes, type_class, type_attributes in items:
            item = a.new(kind, name, **attributes)
            a.aggregate(item, a.new('IfcFooting', f'part of {name}'))
            if type_class:
                a.new('IfcRelDefinesByType', RelatedObjects=[item], RelatingType=a.new(type_class, f'{name}-type', **type_attributes))
        path = self.dir / f'{label}-{schema}.ifc'
        a.file.write(str(path))
        return schema, path, a.names

    def usages(self, name, predefined):
        usages = {occurs: ('', applies(name, occurs=occurs, predefined=predefined)) for occurs in (OPTIONAL, PROHIBITED)}
        usages['requirement'] = base.requirement(entity(name, predefined=predefined)), applies(name)
        return usages

    def parents(self, name, predefined):
        return {c: (base.requirement(partof.part_of(name, None, predefined, c)), applies('IFCFOOTING')) for c in ('required', 'prohibited')}

    def assertCode(self, code, model, usages):
        for usage, rule in usages.items():
            with self.subTest(schema=model[0], usage=usage, rule=rule):
                report = self.report(*model[:2], *rule)
                self.assertEqual(code, (report['error'] or {}).get('code'), json.dumps(report))

    def assertFound(self, want, model, name, predefined, everyone):
        for usage, rule in self.usages(name, predefined).items():
            with self.subTest(schema=model[0], usage=usage, predefined=predefined):
                report = self.report(*model[:2], *rule)
                self.assertIsNone(report['error'], json.dumps(report))
                entry = report['specifications'][0]
                if usage == OPTIONAL:
                    self.assertEqual(len(want), entry['applicable_count'])
                else:
                    failing = want if usage == PROHIBITED else sorted(set(everyone) - set(want))
                    self.assertEqual(failing, sorted(model[2][f['global_id']] for f in entry['failures']))

    def test_patterns_that_only_find_the_word_userdefined_are_refused(self):
        pattern = lambda text: partof.strings(('pattern', text))
        for schema in SCHEMAS:
            own = self.author('own', schema, ('IfcElementAssembly', 'curved', {'PredefinedType': 'USERDEFINED', 'ObjectType': 'Curved'}, None, {}),
                              ('IfcElementAssembly', 'truss', {'PredefinedType': 'TRUSS'}, None, {}))
            typed = self.author('typed', schema, ('IfcSlab', 'curved', {'PredefinedType': 'FLOOR'}, 'IfcSlabType', {'PredefinedType': 'USERDEFINED', 'ElementType': 'Curved'}))
            blank = self.author('blank', schema, ('IfcElementAssembly', 'blank', {'PredefinedType': 'USERDEFINED'}, None, {}))
            for model, name in [(own, 'IFCELEMENTASSEMBLY'), (typed, 'IFCSLAB'), (blank, 'IFCELEMENTASSEMBLY')]:
                for text in ['USERDEFINED|TRUSS', '(USERDEFINED)', 'USER.*', '[U]SERDEFINED'] + (['.*'] if model is blank else []):
                    self.assertCode('IDS_UNSUPPORTED_RESTRICTION', model, self.usages(name, pattern(text)))
                    self.assertCode('IDS_UNSUPPORTED_RESTRICTION', model, self.parents(name, pattern(text)))
            for text, want in [('.*', ['curved', 'truss']), ('Cur.*', ['curved']), ('Curved|USERDEFINED', ['curved']), ('TR.*', ['truss'])]:
                self.assertFound(want, own, 'IFCELEMENTASSEMBLY', pattern(text), ['curved', 'truss'])
            self.assertFound(['curved'], typed, 'IFCSLAB', pattern('.*'), ['curved'])
            self.assertFound([], blank, 'IFCELEMENTASSEMBLY', names('TRUSS'), ['blank'])

    def test_an_element_without_a_type_does_not_match_where_its_class_can_have_one(self):
        """In IFC2X3 the predefined type of a wall is only in its IfcWallType, that of a pipe in a subtype of IfcFlowSegmentType."""
        for kind, type_class, value in [('IfcWall', 'IfcWallType', 'SHEAR'), ('IfcWallStandardCase', 'IfcWallType', 'SHEAR'), ('IfcFlowSegment', 'IfcPipeSegmentType', 'GUTTER')]:
            model = self.author(kind, 'IFC2X3', (kind, 'plain', {}, None, {}), (kind, 'typed', {}, type_class, {'PredefinedType': value}))
            self.assertFound(['typed'], model, kind.upper(), names(value), ['plain', 'typed'])
            self.assertFound([], model, kind.upper(), names('OTHER'), ['plain', 'typed'])

    def test_a_class_that_can_never_have_a_predefined_type_is_refused(self):
        door = {'OperationType': 'SINGLE_SWING_LEFT', 'ConstructionType': 'STEEL', 'ParameterTakesPrecedence': False, 'Sizeable': False}
        for schema, item in [('IFC2X3', ('IfcDoor', 'd', {}, None, {})), ('IFC2X3', ('IfcDoor', 'd', {}, 'IfcDoorStyle', door)), ('IFC2X3', ('IfcStair', 's', {}, None, {})),
                             *((schema, ('IfcBuildingStorey', 's', {}, None, {})) for schema in SCHEMAS)]:
            model = self.author(f'never-{item[0]}-{item[3]}', schema, item)
            self.assertCode('IFC_UNSUPPORTED_PREDEFINED_TYPE', model, self.usages(item[0].upper(), names('DOOR')))

    def test_a_space_takes_its_predefined_type_from_its_type_in_ifc2x3(self):
        """The schema has an IfcSpaceType with a PredefinedType, whose only values are USERDEFINED and NOTDEFINED."""
        model = self.author('space', 'IFC2X3', ('IfcSpace', 'plain', {}, None, {}),
                            ('IfcSpace', 'typed', {}, 'IfcSpaceType', {'PredefinedType': 'USERDEFINED', 'ElementType': 'Lobby'}))
        self.assertFound(['typed'], model, 'IFCSPACE', names('Lobby'), ['plain', 'typed'])


class DataTypes(EntityCase):
    def usages(self, data_type, name='IfcReal'):
        """Every place of a property facet, on an entity the models hold and on one they do not."""
        def facet(cardinality=''):
            return (f'<ids:property{cardinality} dataType="{data_type}"><ids:propertySet>{names("P")}</ids:propertySet>'
                    f'<ids:baseName>{names(name)}</ids:baseName></ids:property>')
        found = {'applicability': ('', partof.applicability(extra=facet()))}
        for applicable in ('IFCWALL', 'IFCDOOR'):
            for c in ('required', 'optional', 'prohibited'):
                found[f'{c} on {applicable}'] = base.requirement(facet(f' cardinality="{c}"')), applies(applicable)
        return found

    def assertTypeRefused(self, *data_types, schemas=SCHEMAS, versions=None):
        for schema in schemas:
            for data_type in data_types:
                for usage, (body, applicability) in self.usages(data_type).items():
                    with self.subTest(schema=schema, versions=versions, data_type=data_type, usage=usage):
                        report = self.check(schema, body, applicability, versions)
                        self.assertEqual('IDS_UNKNOWN_DATA_TYPE', (report['error'] or {}).get('code'), json.dumps(report))
                        self.assertEqual(2, self.ids.EXIT_CODES[report['status']])

    def test_names_that_are_no_defined_type_are_refused(self):
        self.assertTypeRefused('IFCLENGHTMEASURE', 'IFCWEIGHTMEASURE', 'IFCWALL', 'REAL', '')
        self.assertTypeRefused('IFCLENGHTMEASURE', 'IFCWEIGHTMEASURE', versions=SCHEMAS)
        self.assertTypeRefused('IFCDATETIME', schemas=['IFC2X3'])  # new in IFC4, which the specification does not list

    def test_types_no_property_value_can_have_are_refused(self):
        self.assertTypeRefused('IFCGLOBALLYUNIQUEID', 'IFCDIMENSIONCOUNT', 'IFCVALUE')
        self.assertTypeRefused('IFCGLOBALLYUNIQUEID', versions=SCHEMAS)

    def test_every_kind_of_property_value_type_is_accepted(self):
        for schema in SCHEMAS:
            for data_type in ['IFCBOOLEAN', 'IFCIDENTIFIER', 'IFCMASSMEASURE', 'IFCPOSITIVELENGTHMEASURE', 'IFCPRESSUREMEASURE', 'IFCMONETARYMEASURE']:
                with self.subTest(schema=schema, data_type=data_type):
                    report = self.check(schema, *self.usages(data_type)['prohibited on IFCWALL'])
                    self.assertEqual((None, 'pass'), (report['error'], report['status']), json.dumps(report))

    def test_a_type_of_another_listed_version_finds_nothing(self):
        for usage, want in [('applicability', 'pass'), ('required on IFCWALL', 'fail'), ('optional on IFCWALL', 'fail'), ('prohibited on IFCWALL', 'pass')]:
            with self.subTest(usage=usage):
                report = self.check('IFC2X3', *self.usages('IFCDATETIME')[usage], ['IFC2X3', 'IFC4'])
                self.assertEqual((None, want), (report['error'], report['status']), json.dumps(report))

    def test_defined_types_are_compared_in_any_case(self):
        for schema in SCHEMAS:
            for data_type, want in [('IFCREAL', 'pass'), ('IfcReal', 'pass'), ('IFCLABEL', 'fail')]:
                with self.subTest(schema=schema, data_type=data_type):
                    report = self.check(schema, *self.usages(data_type)['required on IFCWALL'])
                    self.assertEqual((None, want), (report['error'], report['status']), json.dumps(report))


class ProhibitedAttributes(EntityCase):
    def test_one_of_several_names_breaks_a_prohibition(self):
        for schema, (_, found) in self.models.items():
            for literal, want in [('exact', ['exact']), ('other', [])]:
                facet = (f'<ids:attribute cardinality="prohibited"><ids:name>{names("Name", "GlobalId")}</ids:name>'
                         f'<ids:value>{names(literal)}</ids:value></ids:attribute>')
                with self.subTest(schema=schema, value=literal):
                    report = self.check(schema, base.requirement(facet), applies('IFCWALL'))
                    self.assertEqual(want, [found[f['global_id']] for f in report['specifications'][0]['failures']], json.dumps(report))


class IntegersOnModels(EntityCase):
    def assertFailing(self, want, entity_name, facet):
        for schema, (_, found) in self.models.items():
            with self.subTest(schema=schema, facet=facet):
                report = self.check(schema, base.requirement(facet(schema)), applies(entity_name))
                self.assertIsNone(report['error'], json.dumps(report))
                self.assertEqual(want, sorted(found[f['global_id']] for f in report['specifications'][0]['failures']), json.dumps(report))

    def test_simple_values(self):
        for kind, literal, want in [('IfcInteger', '5000000', ['next']), ('IfcInteger', '5000001.0', ['exact']), ('IfcInteger', '5000000.5', ['exact', 'next']),
                                    ('IfcCountMeasure', '5000000', ['next']), ('IfcCountMeasure', '5e6', ['next']),
                                    ('IfcReal', '5000000', []), ('IfcReal', '5000100', ['exact', 'next'])]:
            self.assertFailing(want, 'IFCWALL', lambda schema: (
                f'<ids:property><ids:propertySet>{names("P")}</ids:propertySet><ids:baseName>{names(kind)}</ids:baseName>'
                f'<ids:value>{names(literal)}</ids:value></ids:property>'))

    def test_integer_attributes(self):
        for literal, want in [('5000001', []), ('5000000', ['stair'])]:
            self.assertFailing(want, 'IFCSTAIRFLIGHT', lambda schema: (
                f'<ids:attribute><ids:name>{names("NumberOfRiser" if schema == "IFC2X3" else "NumberOfRisers")}</ids:name>'
                f'<ids:value>{names(literal)}</ids:value></ids:attribute>'))


if __name__ == '__main__':
    unittest.main()
