"""IDS partOf facet (P10-127) on IFC2X3, IFC4 and IFC4X3 models authored with IfcOpenShell."""
import json
import pathlib
import tempfile
import unittest

import test_ids as base

ROOT = base.ROOT
AGGREGATES = 'IFCRELAGGREGATES'
GROUP = 'IFCRELASSIGNSTOGROUP'
CONTAINED = 'IFCRELCONTAINEDINSPATIALSTRUCTURE'
NESTS = 'IFCRELNESTS'
VOIDS_FILLS = 'IFCRELVOIDSELEMENT IFCRELFILLSELEMENT'
RELATIONS = (AGGREGATES, GROUP, CONTAINED, NESTS, VOIDS_FILLS)


def simple(text):
    return f'<ids:simpleValue>{text}</ids:simpleValue>'


def strings(*facets):
    return '<xs:restriction base="xs:string">' + ''.join(f'<xs:{name} value="{literal}"/>' for name, literal in facets) + '</xs:restriction>'


def part_of(name, relation=None, predefined=None, cardinality=None):
    """`name` and `predefined` are plain text or restriction XML; no cardinality is the applicability form."""
    def xml(value):
        return value if value.startswith('<') else simple(value)
    attributes = ''.join(f' {key}="{v}"' for key, v in [('relation', relation), ('cardinality', cardinality)] if v is not None)
    predefined = f'<ids:predefinedType>{xml(predefined)}</ids:predefinedType>' if predefined else ''
    return f'<ids:partOf{attributes}><ids:entity><ids:name>{xml(name)}</ids:name>{predefined}</ids:entity></ids:partOf>'


def applicability(entity='IFCWALL', extra='', occurs='minOccurs="0" maxOccurs="unbounded"'):
    return f'<ids:applicability {occurs}><ids:entity><ids:name>{simple(entity)}</ids:name></ids:entity>{extra}</ids:applicability>'


class Reporting(unittest.TestCase):
    """CI logs cannot be read back, so failures of a class are also printed as one GitHub annotation."""

    def run(self, result=None):
        result = result or self.defaultTestResult()
        before = len(result.failures), len(result.errors)
        super().run(result)
        found = result.failures[before[0]:] + result.errors[before[1]:]
        if found:
            def why(trace):
                lines = trace.strip().splitlines()
                return next((line for line in lines if not line.startswith(' ') and 'Error' in line), lines[-1])[:200]
            lines = [f'{str(test)[:240]}: {why(trace)}' for test, trace in found[:6]]
            text = f'{len(found)} failed%0A' + '%0A'.join(line.replace('%', '%25') for line in lines)
            print(f'\n::error title=IDS {type(self).__name__}.{self._testMethodName}::{text}', flush=True)
        return result


class Author:
    """Small IfcOpenShell authoring helper: `names` maps GlobalId to the Name of every rooted entity."""

    def __init__(self, schema):
        import ifcopenshell
        import ifcopenshell.guid
        self.file = ifcopenshell.file(schema=schema)
        self.guid = ifcopenshell.guid.new
        self.names = {}

    def new(self, kind, name=None, **attributes):
        item = self.file.create_entity(kind, GlobalId=self.guid(), Name=name, **attributes)
        self.names[item.GlobalId] = name
        return item

    def aggregate(self, whole, *parts):
        self.new('IfcRelAggregates', RelatingObject=whole, RelatedObjects=parts)

    def nest(self, whole, *parts):
        self.new('IfcRelNests', RelatingObject=whole, RelatedObjects=parts)

    def contain(self, structure, *elements):
        self.new('IfcRelContainedInSpatialStructure', RelatingStructure=structure, RelatedElements=elements)

    def group(self, group, *members):
        self.new('IfcRelAssignsToGroup', RelatingGroup=group, RelatedObjects=members)


def build(path, schema):
    """One IfcWall per way of being part of something; the wall Name says which."""
    a = Author(schema)
    new = a.new
    project, site, building, storey, space = (new(f'Ifc{k}', k) for k in ('Project', 'Site', 'Building', 'BuildingStorey', 'Space'))
    for whole, part in [(project, site), (site, building), (building, storey), (storey, space)]:
        a.aggregate(whole, part)
    if schema != 'IFC2X3':
        space.PredefinedType = 'INTERNAL'
    new('IfcWall', 'loose')
    a.contain(storey, new('IfcWall', 'contained'))
    a.contain(space, new('IfcWall', 'in-space'))
    frame = new('IfcElementAssembly', 'frame', PredefinedType='USERDEFINED', ObjectType='Megaframe')
    truss = new('IfcElementAssembly', 'truss', PredefinedType='TRUSS')
    a.contain(storey, frame)
    a.aggregate(frame, truss)
    a.aggregate(truss, new('IfcWall', 'part'))
    system, group = new('IfcSystem', 'system'), new('IfcGroup', 'group')
    a.group(system, group, new('IfcWall', 'in-system'))
    a.group(group, new('IfcWall', 'grouped'))
    beam, member = new('IfcBeam', 'beam'), new('IfcMember', 'member')
    a.nest(beam, member)
    a.nest(member, new('IfcWall', 'nested'))
    slab, opening = new('IfcSlab', 'slab', PredefinedType='FLOOR'), new('IfcOpeningElement', 'opening')
    new('IfcRelDefinesByType', RelatedObjects=[slab], RelatingType=new('IfcSlabType', 'slab-type', PredefinedType='ROOF'))
    a.contain(storey, slab)
    new('IfcRelVoidsElement', RelatingBuildingElement=slab, RelatedOpeningElement=opening)
    new('IfcRelFillsElement', RelatingOpeningElement=opening, RelatedBuildingElement=new('IfcWall', 'filler'))
    a.file.write(str(path))
    return a.names


WALLS = ['loose', 'contained', 'in-space', 'part', 'in-system', 'grouped', 'nested', 'filler']


class PartOfParsing(Reporting):
    def setUp(self):
        self.ids = base.load('bim_ids_check', base.CHECKER)

    def assertCode(self, code, facet):
        for text in [base.spec(base.requirement(facet)), base.spec('', applicability=applicability(extra=facet))]:
            with self.subTest(text=text), self.assertRaises(self.ids.IdsError) as caught:
                self.ids.parse_ids(text)
            self.assertEqual(code, caught.exception.code, str(caught.exception))

    def test_every_relation_parses(self):
        for relation in (None,) + RELATIONS:
            for cardinality in ['required', 'prohibited']:
                with self.subTest(relation=relation, cardinality=cardinality):
                    facet = self.ids.parse_ids(base.spec(base.requirement(part_of('IfcSlab', relation, 'FLOOR', cardinality)))).specifications[0].requirements[0]
                    self.assertEqual(('partOf', cardinality, relation), (facet.kind, facet.cardinality, facet.relation))
                    self.assertEqual(('IFCSLAB',), facet.parts['name'].values)

    def test_unknown_relations_are_refused(self):
        for relation in ['', 'IfcRelAggregates', 'IFCRELVOIDSELEMENT', 'IFCRELFILLSELEMENT', 'IFCRELFILLSELEMENT IFCRELVOIDSELEMENT',
                         'IFCRELREFERENCEDINSPATIALSTRUCTURE', 'IFCRELAGGREGATES IFCRELNESTS', 'IFCRELASSOCIATESMATERIAL']:
            self.assertCode('IDS_UNSUPPORTED_FACET', part_of('IFCSLAB', relation))

    def test_malformed_facets_are_refused(self):
        entity = '<ids:entity><ids:name>' + simple('IFCSLAB') + '</ids:name></ids:entity>'
        self.assertCode('IDS_UNSUPPORTED_FACET', '<ids:partOf relation="IFCRELNESTS"/>')
        self.assertCode('IDS_INVALID', f'<ids:partOf>{entity}{entity}</ids:partOf>')
        self.assertCode('IDS_INVALID', '<ids:partOf><ids:name>' + simple('IFCSLAB') + '</ids:name></ids:partOf>')
        self.assertCode('IDS_INVALID', '<ids:partOf><entity/></ids:partOf>')
        self.assertCode('IDS_INVALID', '<ids:partOf><ids:entity/></ids:partOf>')
        self.assertCode('IDS_INVALID', '<ids:partOf>' + entity.replace('ids:name', 'ids:value') + '</ids:partOf>')
        self.assertCode('IDS_UNSUPPORTED_ATTRIBUTE', f'<ids:partOf uri="urn:x">{entity}</ids:partOf>')
        self.assertCode('IDS_UNSUPPORTED_ATTRIBUTE', '<ids:partOf>' + entity.replace('<ids:entity>', '<ids:entity cardinality="prohibited">') + '</ids:partOf>')

    def test_cardinality(self):
        def code(text):
            with self.assertRaises(self.ids.IdsError) as caught:
                self.ids.parse_ids(text)
            return caught.exception.code
        self.assertEqual('IDS_UNSUPPORTED_CARDINALITY', code(base.spec(base.requirement(part_of('IFCSLAB', cardinality='optional')))))
        self.assertEqual('IDS_INVALID', code(base.spec(base.requirement(part_of('IFCSLAB', cardinality='sometimes')))))
        self.assertEqual('IDS_UNSUPPORTED_ATTRIBUTE', code(base.spec('', applicability=applicability(extra=part_of('IFCSLAB', cardinality='required')))))

    def test_restrictions_that_can_never_match_are_refused(self):
        self.assertCode('IDS_UNSUPPORTED_RESTRICTION', part_of(strings(('pattern', 'IFC.*'))))
        self.assertCode('IDS_UNSUPPORTED_RESTRICTION', part_of('IFCSLAB', predefined='<xs:restriction base="xs:double"><xs:minInclusive value="1"/></xs:restriction>'))
        # USERDEFINED resolves to the user's own text, so the literal never matches and a prohibition would always pass.
        self.assertCode('IDS_UNSUPPORTED_RESTRICTION', part_of('IFCSLAB', predefined='USERDEFINED'))
        self.assertCode('IDS_UNSUPPORTED_RESTRICTION', part_of('IFCSLAB', predefined=strings(('enumeration', 'FLOOR'), ('enumeration', 'USERDEFINED'))))
        self.assertCode('IDS_UNSUPPORTED_RESTRICTION', part_of('IFCSLAB', predefined=strings(('pattern', 'USERDEFINED'))))
        self.assertCode('IDS_UNSUPPORTED_RESTRICTION', part_of('IFCSLAB', predefined=strings(('pattern', 'FL.*'), ('pattern', 'USERDEFINED'))))

    def test_applicability_still_needs_its_own_entity(self):
        with self.assertRaises(self.ids.IdsError) as caught:
            self.ids.parse_ids(base.spec('', applicability=f'<ids:applicability>{part_of("IFCSLAB")}</ids:applicability>'))
        self.assertEqual('IDS_UNSUPPORTED_FACET', caught.exception.code)


class ModelCase(Reporting):
    @classmethod
    def setUpClass(cls):
        cls.ids = base.load('bim_ids_check', base.CHECKER)
        (ROOT / '.bim/ifc-tests').mkdir(parents=True, exist_ok=True)
        cls.tmp = tempfile.TemporaryDirectory(dir=ROOT / '.bim/ifc-tests')
        cls.addClassCleanup(cls.tmp.cleanup)
        cls.dir = pathlib.Path(cls.tmp.name)

    def report(self, schema, path, body, applies):
        case = self.dir / 'case.ids'
        version = 'IFC4X3_ADD2' if schema == 'IFC4X3' else schema
        case.write_text(base.spec(body, f'name="s" ifcVersion="{version}"', applies), encoding='utf-8')
        return self.ids.check(case, path)

    def usages(self, entity, *facet):
        """The same facet as applicability filter, requirement and prohibition."""
        return {'applicability': ('', applicability(entity, part_of(*facet)))} | {
            c: (base.requirement(part_of(*facet, cardinality=c)), applicability(entity)) for c in ('required', 'prohibited')}

    def assertParts(self, schema, path, names, entity, everyone, want, *facet):
        """`facet` = name, relation, predefinedType; `want` = names of the elements that are part of it."""
        facet += (None,) * (3 - len(facet))
        for usage, (body, applies) in self.usages(entity, *facet).items():
            with self.subTest(schema=schema, facet=facet, usage=usage):
                report = self.report(schema, path, body, applies)
                self.assertIsNone(report['error'], json.dumps(report['error']))
                entry = report['specifications'][0]
                if usage == 'applicability':
                    self.assertEqual(len(want), entry['applicable_count'])
                    continue
                self.assertEqual(len(everyone), entry['applicable_count'])
                failing = set(want) if usage == 'prohibited' else set(everyone) - set(want)
                self.assertEqual(sorted(failing), sorted(names[f['global_id']] for f in entry['failures']))
                self.assertEqual('fail' if failing else 'pass', report['status'])

    def assertRefused(self, schema, path, code, entity, *facet):
        facet += (None,) * (3 - len(facet))
        for usage, (body, applies) in self.usages(entity, *facet).items():
            with self.subTest(schema=schema, facet=facet, usage=usage):
                report = self.report(schema, path, body, applies)
                self.assertEqual(code, (report['error'] or {}).get('code'), json.dumps(report))
                self.assertEqual(2, self.ids.EXIT_CODES[report['status']])


class PartOfOnModels(ModelCase):
    @classmethod
    def setUpClass(cls):
        super().setUpClass()
        cls.models = {}
        for schema in ['IFC2X3', 'IFC4', 'IFC4X3']:
            path = cls.dir / f'{schema}.ifc'
            cls.models[schema] = path, build(path, schema)

    def assertWalls(self, want, *facet, schemas=('IFC2X3', 'IFC4', 'IFC4X3')):
        for schema in schemas:
            self.assertParts(schema, *self.models[schema], 'IFCWALL', WALLS, want, *facet)

    def assertWallsRefused(self, code, *facet, schemas=('IFC2X3', 'IFC4', 'IFC4X3'), entity='IFCWALL'):
        for schema in schemas:
            self.assertRefused(schema, self.models[schema][0], code, entity, *facet)

    def test_aggregates_reach_every_ancestor(self):
        self.assertWalls(['part'], 'IFCELEMENTASSEMBLY', AGGREGATES)
        self.assertWalls(['part'], 'IFCELEMENTASSEMBLY', AGGREGATES, 'TRUSS')
        self.assertWalls(['part'], 'IFCELEMENTASSEMBLY', AGGREGATES, 'Megaframe')
        self.assertWalls([], 'IFCELEMENTASSEMBLY', AGGREGATES, 'RIGID_FRAME')

    def test_one_relation_does_not_follow_the_others(self):
        self.assertWalls([], 'IFCBUILDINGSTOREY', AGGREGATES)
        self.assertWalls([], 'IFCMEMBER', AGGREGATES)  # IFC2X3 keeps nesting and aggregation under one inverse
        self.assertWalls([], 'IFCELEMENTASSEMBLY', NESTS)
        self.assertWalls([], 'IFCSLAB', GROUP)

    def test_containment(self):
        self.assertWalls(['contained'], 'IFCBUILDINGSTOREY', CONTAINED)
        self.assertWalls(['in-space'], 'IFCSPACE', CONTAINED)
        self.assertWalls([], 'IFCBUILDING', CONTAINED)

    def test_groups(self):
        self.assertWalls(['grouped'], 'IFCGROUP', GROUP)  # exact class: an IfcSystem is not an IFCGROUP
        self.assertWalls(['grouped', 'in-system'], 'IFCSYSTEM', GROUP)

    def test_nests(self):
        self.assertWalls(['nested'], 'IFCMEMBER', NESTS)
        self.assertWalls(['nested'], 'IFCBEAM', NESTS)

    def test_voids_and_fills(self):
        self.assertWalls(['filler'], 'IFCSLAB', VOIDS_FILLS)
        self.assertWalls(['filler'], 'IFCOPENINGELEMENT', VOIDS_FILLS)
        self.assertWalls([], 'IFCWALL', VOIDS_FILLS)
        for schema, (path, names) in self.models.items():
            self.assertParts(schema, path, names, 'IFCOPENINGELEMENT', ['opening'], ['opening'], 'IFCSLAB', VOIDS_FILLS)
            self.assertParts(schema, path, names, 'IFCSLAB', ['slab'], [], 'IFCSLAB', VOIDS_FILLS)

    def test_no_relation_means_any_of_them_combined(self):
        in_storey = ['contained', 'in-space', 'part', 'filler']
        for name in ['IFCBUILDINGSTOREY', 'IFCBUILDING', 'IFCSITE', 'IFCPROJECT']:
            self.assertWalls(in_storey, name)
        self.assertWalls(['grouped', 'in-system'], 'IFCSYSTEM')
        self.assertWalls(['nested'], 'IFCBEAM')
        self.assertWalls([], 'IFCWALL')  # nothing is part of itself

    def test_restrictions_on_the_parent(self):
        self.assertWalls(['grouped', 'in-system', 'nested'], strings(('enumeration', 'IFCSYSTEM'), ('enumeration', 'IFCMEMBER')))
        for rule in [strings(('pattern', 'TR.*')), strings(('enumeration', 'ARCH'), ('enumeration', 'TRUSS')), strings(('length', '5'))]:
            self.assertWalls(['part'], 'IFCELEMENTASSEMBLY', None, rule)
        self.assertWalls([], 'IFCELEMENTASSEMBLY', None, strings(('pattern', 'TR')))
        # Wider patterns see the effective type, the user's text; one that only finds the word USERDEFINED is refused.
        self.assertWalls(['part'], 'IFCELEMENTASSEMBLY', None, strings(('pattern', 'Mega.*')))
        self.assertWallsRefused('IDS_UNSUPPORTED_RESTRICTION', 'IFCELEMENTASSEMBLY', None, strings(('pattern', 'USER.*')))

    def test_parent_predefined_type_follows_its_type_object(self):
        self.assertWalls(['filler'], 'IFCSLAB', VOIDS_FILLS, 'ROOF')
        self.assertWalls([], 'IFCSLAB', VOIDS_FILLS, 'FLOOR')

    def test_parent_without_a_predefined_type_attribute_is_refused(self):
        self.assertWallsRefused('IFC_UNSUPPORTED_PREDEFINED_TYPE', 'IFCBUILDINGSTOREY', CONTAINED, 'X')
        self.assertWalls(['in-space'], 'IFCSPACE', CONTAINED, 'INTERNAL', schemas=['IFC4', 'IFC4X3'])
        self.assertWallsRefused('IFC_UNSUPPORTED_PREDEFINED_TYPE', 'IFCSPACE', CONTAINED, 'INTERNAL', schemas=['IFC2X3'])

    def test_parent_names_must_exist_and_be_concrete(self):
        # Checked even when nothing applies (there is no door): a typo must not turn a prohibition into a pass.
        for entity in ['IFCWALL', 'IFCDOOR']:
            self.assertWallsRefused('IDS_UNKNOWN_ENTITY', 'IFCBUILDINGSTORY', entity=entity)
            self.assertWallsRefused('IDS_UNKNOWN_ENTITY', 'IFCLABEL', entity=entity)
            self.assertWallsRefused('IDS_UNSUPPORTED_FACET', 'IFCELEMENT', entity=entity)  # abstract, and subtypes do not match
            self.assertWallsRefused('IDS_UNKNOWN_ENTITY', strings(('enumeration', 'IFCSLAB'), ('enumeration', 'IFCSLAP')), entity=entity)
            self.assertWallsRefused('IDS_UNKNOWN_ENTITY', 'IFCDISTRIBUTIONSYSTEM', GROUP, entity=entity, schemas=['IFC2X3'])
        self.assertWalls([], 'IFCDISTRIBUTIONSYSTEM', GROUP, schemas=['IFC4', 'IFC4X3'])

    def test_failure_reasons(self):
        path, names = self.models['IFC4']
        report = self.report('IFC4', path, base.requirement(part_of('IFCSYSTEM', GROUP, None, 'prohibited') + part_of('IFCELEMENTASSEMBLY', AGGREGATES, 'ARCH', 'required')), applicability())
        reasons = {(names[f['global_id']], f['reason']) for f in report['specifications'][0]['failures']}
        parent = "partOf entity 'IFCELEMENTASSEMBLY' with predefinedType 'ARCH' through IFCRELAGGREGATES"
        self.assertEqual({(n, f'required {parent} missing') for n in WALLS if n != 'part'} | {('part', f'required {parent} not satisfied')}
                         | {(n, "prohibited partOf entity 'IFCSYSTEM' through IFCRELASSIGNSTOGROUP present") for n in ('grouped', 'in-system')}, reasons)

    def test_no_applicable_element_fails_a_required_specification(self):
        path, _ = self.models['IFC4']
        report = self.report('IFC4', path, '', applicability(extra=part_of('IFCBEAM', GROUP), occurs='minOccurs="1" maxOccurs="unbounded"'))
        self.assertEqual(('fail', 0), (report['status'], report['specifications'][0]['applicable_count']), json.dumps(report))


class DamagedRelations(ModelCase):
    def author(self, label, fill, schema='IFC4'):
        a = Author(schema)
        fill(a)
        path = self.dir / f'{label}-{schema}.ifc'
        a.file.write(str(path))
        return schema, path, a.names

    def test_relation_cycles_end(self):
        def fill(a):
            upper, lower, alone = (a.new('IfcElementAssembly', n) for n in ('upper', 'lower', 'alone'))
            a.aggregate(upper, lower)
            a.aggregate(lower, upper, a.new('IfcWall', 'w'))
            a.aggregate(alone, alone)
        for schema in ['IFC2X3', 'IFC4']:
            model = self.author('cycle', fill, schema)
            for relation in [None, AGGREGATES]:
                self.assertParts(*model, 'IFCWALL', ['w'], ['w'], 'IFCELEMENTASSEMBLY', relation)
                self.assertParts(*model, 'IFCWALL', ['w'], [], 'IFCSLAB', relation)
                self.assertParts(*model, 'IFCELEMENTASSEMBLY', ['upper', 'lower', 'alone'], ['upper', 'lower'], 'IFCELEMENTASSEMBLY', relation)

    def test_depth_is_bounded(self):
        def chain(levels):
            def fill(a):
                part = a.new('IfcWall', 'w')
                for level in range(levels - 1):
                    whole = a.new('IfcElementAssembly', f'a{level}')
                    a.aggregate(whole, part)
                    part = whole
                a.aggregate(a.new('IfcBuilding', 'top'), part)
            return fill
        self.assertParts(*self.author('deep64', chain(64)), 'IFCWALL', ['w'], ['w'], 'IFCBUILDING', AGGREGATES)
        schema, path, _ = self.author('deep65', chain(65))
        self.assertRefused(schema, path, 'IFC_RELATION_TOO_DEEP', 'IFCWALL', 'IFCBUILDING', AGGREGATES)

    def test_shared_groups_do_not_multiply_the_work(self):
        def fill(a):
            members = [a.new('IfcWall', 'w')]
            for level in range(40):  # 2^40 paths, 80 groups
                groups = [a.new('IfcGroup', f'g{level}{side}') for side in 'ab']
                for group in groups:
                    a.group(group, *members)
                members = groups
            a.group(a.new('IfcSystem', 'top'), *members)
        self.assertParts(*self.author('lattice', fill), 'IFCWALL', ['w'], ['w'], 'IFCSYSTEM')

    def test_a_relation_without_its_ends_is_refused(self):
        for schema in ['IFC2X3', 'IFC4']:
            for label, ends in [('whole', lambda w: {'RelatedObjects': [w]}), ('parts', lambda w: {'RelatingObject': w}),
                                ('members', lambda w: {'RelatingObject': w, 'RelatedObjects': []})]:
                def fill(a):
                    wall = a.new('IfcWall', 'w')
                    a.new('IfcRelAggregates', **ends(wall))
                    a.contain(a.new('IfcBuildingStorey', 's'), wall)
                model = self.author(f'no-{label}', fill, schema)
                for relation in [AGGREGATES, None]:
                    self.assertRefused(*model[:2], 'IFC_INVALID_RELATION', 'IFCWALL', 'IFCELEMENTASSEMBLY', relation)
                self.assertParts(*model, 'IFCWALL', ['w'], ['w'], 'IFCBUILDINGSTOREY', CONTAINED)  # an unrelated relation is not read


if __name__ == '__main__':
    unittest.main()
