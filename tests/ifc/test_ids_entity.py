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


def entity(*values):
    return f'<ids:entity><ids:name>{names(*values)}</ids:name></ids:entity>'


def applies(*values, occurs=OPTIONAL):
    return f'<ids:applicability {occurs}>{entity(*values)}</ids:applicability>'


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
