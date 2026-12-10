"""IDS material facet (P10-126) on IFC2X3 and IFC4 models authored with IfcOpenShell."""
import json
import pathlib
import tempfile
import unittest

import test_ids as base

ROOT = base.ROOT


def simple(text):
    return f'<ids:value><ids:simpleValue>{text}</ids:simpleValue></ids:value>'


def strings(*facets):
    body = ''.join(f'<xs:{name} value="{literal}"/>' for name, literal in facets)
    return f'<ids:value><xs:restriction base="xs:string">{body}</xs:restriction></ids:value>'


def material_facet(value='', cardinality='required'):
    return f'<ids:material cardinality="{cardinality}">{value}</ids:material>'


def build(path, schema, prefix=None):
    """One wall per material assignment; the wall Name says which."""
    import ifcopenshell
    import ifcopenshell.guid
    f = ifcopenshell.file(schema=schema)
    gid = ifcopenshell.guid.new
    new = f.create_entity
    names = {}
    length = new('IfcSIUnit', UnitType='LENGTHUNIT', Name='METRE', Prefix=prefix)
    new('IfcProject', GlobalId=gid(), Name='p', UnitsInContext=new('IfcUnitAssignment', Units=[length]))

    def wall(name, material=None, kind=None):
        element = new('IfcWall', GlobalId=gid(), Name=name)
        names[element.GlobalId] = name
        if material is not None:
            assign(element, material)
        if kind is not None:
            new('IfcRelDefinesByType', GlobalId=gid(), RelatedObjects=[element], RelatingType=kind)

    def assign(target, material):
        new('IfcRelAssociatesMaterial', GlobalId=gid(), RelatedObjects=[target], RelatingMaterial=material)

    def wall_type(name, material):
        kind = new('IfcWallType', GlobalId=gid(), Name=name, PredefinedType='STANDARD')
        assign(kind, material)
        return kind

    def usage(layer_set):
        return new('IfcMaterialLayerSetUsage', ForLayerSet=layer_set, LayerSetDirection='AXIS2', DirectionSense='POSITIVE', OffsetFromReferenceLine=0.0)

    def layers(name, *materials, **extra):
        return new('IfcMaterialLayerSet', LayerSetName=name, MaterialLayers=[new('IfcMaterialLayer', Material=m, LayerThickness=0.1, **extra) for m in materials])

    brick, wool, steel = (new('IfcMaterial', Name=n) for n in ('Brick', 'Wool', 'Steel'))
    wall('none')
    wall('single', brick)
    wall('list', new('IfcMaterialList', Materials=[wool, brick]))
    wall('layers', layers('Cavity', wool, None))
    wall('usage', usage(layers('Solid', brick)))
    inherited = wall_type('t', usage(layers('TypeSet', brick)))
    wall('typed', kind=inherited)
    wall('override', steel, inherited)
    if schema != 'IFC2X3':
        oak = new('IfcMaterial', Name='Oak', Category='wood')
        wall('category', oak)
        wall('layer-own', layers(None, steel, Name='Core', Category='LoadBearing'))
        wall('constituents', new('IfcMaterialConstituentSet', Name='Window', MaterialConstituents=[
            new('IfcMaterialConstituent', Name='Frame', Material=oak, Category='Framing'),
            new('IfcMaterialConstituent', Name='Pane', Material=steel)]))
        outline = new('IfcRectangleProfileDef', ProfileType='AREA', XDim=0.1, YDim=0.2)
        profiles = new('IfcMaterialProfileSet', Name='Post', MaterialProfiles=[
            new('IfcMaterialProfile', Name='Flange', Material=steel, Profile=outline, Category='Rolled')])
        wall('profiles', profiles)
        wall('profile-usage', new('IfcMaterialProfileSetUsage', ForProfileSet=profiles))
        start, end = (new('IfcMaterialProfileSet', Name=n, MaterialProfiles=[
            new('IfcMaterialProfile', Material=new('IfcMaterial', Name=m), Profile=outline)]) for n, m in (('Root', 'Zinc'), ('Tip', 'Copper')))
        wall('tapering', new('IfcMaterialProfileSetUsageTapering', ForProfileSet=start, ForProfileEndSet=end))
    f.write(str(path))
    return names


class MaterialParsing(unittest.TestCase):
    def setUp(self):
        self.ids = base.load('bim_ids_check', base.CHECKER)

    def assertCode(self, code, facet):
        with self.subTest(facet=facet), self.assertRaises(self.ids.IdsError) as caught:
            self.ids.parse_ids(base.spec(base.requirement(facet)))
        self.assertEqual(code, caught.exception.code, str(caught.exception))

    def test_material_parses(self):
        document = self.ids.parse_ids(base.spec(base.requirement(
            '<ids:material uri="urn:x" instructions="i">' + simple('Brick') + '</ids:material>' + material_facet('', 'optional'))))
        self.assertEqual([('material', 'required'), ('material', 'optional')],
                         [(f.kind, f.cardinality) for f in document.specifications[0].requirements])

    def test_malformed_material_fails_closed(self):
        self.assertCode('IDS_INVALID', material_facet('', 'sometimes'))
        self.assertCode('IDS_INVALID', material_facet(simple('A') + simple('B')))
        self.assertCode('IDS_INVALID', material_facet('<ids:name><ids:simpleValue>A</ids:simpleValue></ids:name>'))
        self.assertCode('IDS_INVALID', material_facet('<ids:value/>'))
        self.assertCode('IDS_UNSUPPORTED_ATTRIBUTE', '<ids:material dataType="IFCLABEL"/>')
        self.assertCode('IDS_UNSUPPORTED_FACET', '<ids:partOf/>')

    def test_cardinality_is_refused_in_applicability(self):
        applicability = base.WALL_APPLICABILITY.replace('</ids:applicability>', material_facet() + '</ids:applicability>')
        with self.assertRaises(self.ids.IdsError) as caught:
            self.ids.parse_ids(base.spec('', applicability=applicability))
        self.assertEqual('IDS_UNSUPPORTED_ATTRIBUTE', caught.exception.code)


class Stub:
    """Minimal stand-in for an IFC entity of a kind that no supported schema lets a file associate as material."""

    def __init__(self, kind, **attributes):
        self.kind = kind
        self.__dict__.update(attributes)

    def is_a(self, name=None):
        return self.kind if name is None else self.kind == name

    def id(self):
        return 1


class UnknownMaterialKind(unittest.TestCase):
    def test_fails_closed(self):
        ids = base.load('bim_ids_check', base.CHECKER)
        relation = Stub('IfcRelAssociatesMaterial', RelatingMaterial=Stub('IfcMaterialFuture', Name='Brick'))
        wall = Stub('IfcWall', GlobalId='w', HasAssociations=(relation,))

        class Model:
            schema = 'IFC4'

            def by_type(self, name, include_subtypes=True):
                return [wall] if name.upper() == 'IFCWALL' else []
        for cardinality in ['required', 'optional', 'prohibited']:
            with self.subTest(cardinality=cardinality), self.assertRaises(ids.IdsError) as caught:
                ids.evaluate(ids.parse_ids(base.spec(base.requirement(material_facet(simple('Brick'), cardinality)))), Model())
            self.assertEqual('IFC_UNSUPPORTED_MATERIAL_KIND', caught.exception.code)


class MaterialOnModels(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.ids = base.load('bim_ids_check', base.CHECKER)
        (ROOT / '.bim/ifc-tests').mkdir(parents=True, exist_ok=True)
        cls.tmp = tempfile.TemporaryDirectory(dir=ROOT / '.bim/ifc-tests')
        cls.addClassCleanup(cls.tmp.cleanup)
        cls.dir = pathlib.Path(cls.tmp.name)
        cls.models = {}
        for label, schema, prefix in [('IFC2X3', 'IFC2X3', None), ('IFC4', 'IFC4', None), ('IFC4-mm', 'IFC4', 'MILLI')]:
            path = cls.dir / f'{label}.ifc'
            cls.models[label] = (schema, path, build(path, schema, prefix))

    def check(self, label, body, applicability=base.WALL_APPLICABILITY):
        schema, path, names = self.models[label]
        case = self.dir / 'case.ids'
        case.write_text(base.spec(body, f'name="s" ifcVersion="{schema}"', applicability), encoding='utf-8')
        report = self.ids.check(case, path)
        self.assertIsNone(report['error'], json.dumps(report))
        entry = report['specifications'][0]
        return entry, sorted(names[f['global_id']] for f in entry['failures'])

    def assertHolding(self, labels, value, want):
        """Walls holding a matching material: required fails exactly on the others, prohibited exactly on these."""
        for label in labels:
            with self.subTest(model=label, value=value):
                everyone = self.models[label][2].values()
                _, failing = self.check(label, base.requirement(material_facet(value)))
                self.assertEqual(sorted(set(everyone) - set(want)), failing)
                _, failing = self.check(label, base.requirement(material_facet(value, 'prohibited')))
                self.assertEqual(sorted(want), failing)

    IFC4 = ('IFC4', 'IFC4-mm')

    def test_no_value_means_any_material(self):
        for label, (_, _, names) in self.models.items():
            self.assertHolding([label], '', [n for n in names.values() if n != 'none'])

    def test_material_names_lists_layers_and_type_inheritance(self):
        self.assertHolding(self.models, simple('Brick'), ['single', 'list', 'usage', 'typed'])
        self.assertHolding(self.models, simple('Wool'), ['list', 'layers'])
        self.assertHolding(self.models, simple('brick'), [])

    def test_occurrence_overrides_type(self):
        self.assertHolding(['IFC2X3'], simple('Steel'), ['override'])
        self.assertHolding(self.IFC4, simple('Steel'), ['override', 'layer-own', 'constituents', 'profiles', 'profile-usage'])
        self.assertHolding(self.models, simple('TypeSet'), ['typed'])

    def test_set_names(self):
        self.assertHolding(self.models, simple('Cavity'), ['layers'])
        self.assertHolding(self.models, simple('Solid'), ['usage'])
        self.assertHolding(self.IFC4, simple('Window'), ['constituents'])
        self.assertHolding(self.IFC4, simple('Post'), ['profiles', 'profile-usage'])

    def test_ifc4_categories_and_item_names(self):
        for value, want in [('wood', ['category', 'constituents']), ('Core', ['layer-own']), ('LoadBearing', ['layer-own']),
                            ('Frame', ['constituents']), ('Framing', ['constituents']), ('Pane', ['constituents']),
                            ('Flange', ['profiles', 'profile-usage']), ('Rolled', ['profiles', 'profile-usage'])]:
            self.assertHolding(self.IFC4, simple(value), want)
        self.assertHolding(['IFC2X3'], simple('LoadBearing'), [])

    def test_tapering_usage_reads_both_profile_sets(self):
        for text in ['Root', 'Zinc', 'Tip', 'Copper']:
            self.assertHolding(self.IFC4, simple(text), ['tapering'])

    def test_restrictions(self):
        self.assertHolding(['IFC2X3'], strings(('enumeration', 'Wool'), ('enumeration', 'Steel')), ['list', 'layers', 'override'])
        self.assertHolding(['IFC2X3'], strings(('pattern', 'Br.*')), ['single', 'list', 'usage', 'typed'])
        self.assertHolding(['IFC2X3'], strings(('length', '4')), ['list', 'layers'])

    def test_optional_accepts_absence_but_not_a_mismatch(self):
        _, failing = self.check('IFC2X3', base.requirement(material_facet(simple('Brick'), 'optional')))
        self.assertEqual(['layers', 'override'], failing)
        _, failing = self.check('IFC4', base.requirement(material_facet('', 'optional')))
        self.assertEqual([], failing)

    def test_failure_reasons_name_the_material(self):
        entry, _ = self.check('IFC2X3', base.requirement(material_facet(simple('Brick'))))
        reasons = {self.models['IFC2X3'][2][f['global_id']]: f['reason'] for f in entry['failures']}
        self.assertEqual({'none': "required material 'Brick' missing", 'layers': "required material 'Brick' not satisfied",
                          'override': "required material 'Brick' not satisfied"}, reasons)

    def test_applicability(self):
        def applies(value):
            return base.WALL_APPLICABILITY.replace('</ids:applicability>', f'<ids:material>{value}</ids:material></ids:applicability>')
        for label in self.models:
            with self.subTest(model=label):
                self.assertEqual(4, self.check(label, '', applies(simple('Brick')))[0]['applicable_count'])
                self.assertEqual(len(self.models[label][2]) - 1, self.check(label, '', applies(''))[0]['applicable_count'])
                entry, _ = self.check(label, '', applies(simple('Gold')))
                self.assertEqual((0, 'fail'), (entry['applicable_count'], entry['status']))


if __name__ == '__main__':
    unittest.main()
