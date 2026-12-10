"""IDS numeric bounds and text lengths (P10-126)."""
import json
import pathlib
import tempfile
import unittest

import test_ids as base

ROOT = base.ROOT


def restriction(base_type, *facets):
    body = ''.join(f'<xs:{name} value="{literal}"/>' for name, literal in facets)
    return f'<xs:restriction base="{base_type}">{body}</xs:restriction>'


class RestrictionCase(unittest.TestCase):
    def setUp(self):
        self.ids = base.load('bim_ids_check', base.CHECKER)

    def assertMatches(self, rule, good, bad):
        for actual in good:
            with self.subTest(accepts=actual):
                self.assertTrue(rule.matches(actual), f'{rule.describe()} must accept {actual!r}')
        for actual in bad:
            with self.subTest(rejects=actual):
                self.assertFalse(rule.matches(actual), f'{rule.describe()} must reject {actual!r}')

    def assertRefused(self, code, *args):
        with self.subTest(restriction=str(args)[:200]):
            with self.assertRaises(self.ids.IdsError) as caught:
                base.value(restriction(*args))
            self.assertEqual(code, caught.exception.code, str(caught.exception)[:400])


class Bounds(RestrictionCase):
    def test_single_bounds_at_the_boundary(self):
        for name, good, bad in [('minInclusive', [10, 10.0, 10.1, 1e9], [9.9, -10]),
                                ('maxInclusive', [10, 10.0, 9.9, -1e9], [10.1]),
                                ('minExclusive', [10.1, 11], [10, 10.0, 9.9]),
                                ('maxExclusive', [9.9, -5], [10, 10.0, 10.1])]:
            rule = base.value(restriction('xs:double', (name, '10')))
            self.assertEqual('bounds', rule.kind)
            self.assertMatches(rule, good, bad)

    def test_combined_bounds_are_anded(self):
        self.assertMatches(base.value(restriction('xs:decimal', ('minInclusive', '0.2'), ('maxInclusive', '0.5'))),
                           [0.2, 0.3, 0.5], [0.19, 0.51])
        self.assertMatches(base.value(restriction('xs:float', ('maxExclusive', '5e-1'), ('minInclusive', '-.5'))),
                           [-0.5, 0, 0.49], [-0.51, 0.5])
        self.assertMatches(base.value(restriction('xs:double', ('minExclusive', '0'), ('maxExclusive', '1'))), [0.5], [0, 1])
        self.assertMatches(base.value(restriction('xs:double', ('minInclusive', '3'), ('maxInclusive', '3'))), [3], [2.9, 3.1])

    def test_tolerance_agrees_with_numeric_equality(self):
        # Equal within 1e-6 relative counts as "on the bound": inside inclusive, outside exclusive.
        self.assertMatches(base.value(restriction('xs:double', ('minInclusive', '3000'))), [2999.9999], [2999.99])
        self.assertMatches(base.value(restriction('xs:double', ('maxInclusive', '3000'))), [3000.0001], [3000.01])
        self.assertMatches(base.value(restriction('xs:double', ('minExclusive', '3000'))), [3000.01], [3000.0001])
        self.assertMatches(base.value(restriction('xs:double', ('maxExclusive', '3000'))), [2999.99], [2999.9999])
        self.assertMatches(base.value(restriction('xs:double', ('minInclusive', '0.3'))), [0.1 + 0.2, 0.3 - 1e-9], [0.29999])

    def test_integer_bounds_are_exact(self):
        self.assertMatches(base.value(restriction('xs:integer', ('minExclusive', '5000000'))), [5000001, 5000001.0], [5000000, 5000001.5])
        self.assertMatches(base.value(restriction('xs:integer', ('minInclusive', '2'), ('maxInclusive', '4'))), [2, 3, 4], [1, 5, 2.5])

    def test_only_numbers_satisfy_bounds(self):
        self.assertMatches(base.value(restriction('xs:double', ('minInclusive', '0'))), [], ['5', 'TRUE', True, None, '', float('nan'), float('inf'), (1, 2)])

    def test_contradictory_or_misplaced_bounds_are_invalid(self):
        for facets in [(('minInclusive', '1'), ('minExclusive', '0')), (('maxInclusive', '1'), ('maxExclusive', '2')),
                       (('minInclusive', '2'), ('maxInclusive', '1')), (('minExclusive', '2'), ('maxExclusive', '1')),
                       (('minInclusive', '1.00000001'), ('maxInclusive', '1')),
                       (('minInclusive', '1'), ('maxExclusive', '1')), (('minExclusive', '1'), ('maxInclusive', '1')),
                       (('minExclusive', '1'), ('maxExclusive', '1')), (('minInclusive', '1'), ('minInclusive', '2'))]:
            self.assertRefused('IDS_INVALID', 'xs:double', *facets)
        self.assertRefused('IDS_INVALID', 'xs:integer', ('minExclusive', '3'), ('maxExclusive', '4'))
        for literal in ['abc', '', 'INF', 'NaN', '1,5', '1e999']:
            self.assertRefused('IDS_INVALID', 'xs:double', ('minInclusive', literal))
        self.assertRefused('IDS_INVALID', 'xs:integer', ('maxInclusive', '1.5'))
        self.assertRefused('IDS_INVALID', 'xs:decimal', ('maxInclusive', '1e3'))
        for name in ['minInclusive', 'maxInclusive', 'minExclusive', 'maxExclusive']:
            self.assertRefused('IDS_INVALID', 'xs:string', (name, '1'))


    def test_extreme_exponents_are_invalid_not_internal(self):
        for literal in ['1e-99999999999999999999', '0e99999999999999999999999']:
            self.assertRefused('IDS_INVALID', 'xs:double', ('minInclusive', literal))
            self.assertRefused('IDS_INVALID', 'xs:float', ('minExclusive', '0'), ('maxInclusive', literal))

    def test_integer_bounds_use_the_whole_number(self):
        self.assertMatches(base.value(restriction('xs:integer', ('minInclusive', '0'))), [2 ** 53 + 1], [])
        self.assertMatches(base.value(restriction('xs:integer', ('minExclusive', str(2 ** 53)))), [2 ** 53 + 1], [2 ** 53])
        self.assertMatches(base.value(restriction('xs:integer', ('maxInclusive', '15'))), [15.000000000000002, 14.999999999999998], [15.00001, 16])
        self.assertMatches(base.value(restriction('xs:integer', ('minInclusive', '15'))), [14.999999999999998], [14.99999])
        self.assertMatches(base.value(restriction('xs:integer', ('maxExclusive', '15'))), [14], [14.999999999999998])
        self.assertMatches(base.value(restriction('xs:integer', ('enumeration', '15'))), [15, 15.000000000000002], [15.00001])

    def test_integer_enumerations_are_exact(self):
        rule = base.value(restriction('xs:integer', ('enumeration', '5000000'), ('enumeration', '-7000000')))
        self.assertMatches(rule, [5000000, 5000000.0, 5000000.000000001, -7000000], [5000001, 5000001.0, 4999999, -7000001, 5000000.5])
        self.assertMatches(base.value(restriction('xs:integer', ('enumeration', str(2 ** 53)))), [2 ** 53], [2 ** 53 + 1])
        # A float this large cannot hold the literal exactly; its nearest float still reads as it.
        self.assertMatches(base.value(restriction('xs:integer', ('enumeration', '1' + '0' * 23))), [1e23], [1.1e23])


class SimpleValueOnNumbers(RestrictionCase):
    """P10-128: exact on an integer value, the IDS tolerance on a real one."""

    def rule(self, literal):
        return base.value(f'<ids:simpleValue>{literal}</ids:simpleValue>')

    def test_integer_values_are_exact(self):
        self.assertMatches(self.rule('5000000'), [5000000], [5000001, 4999999])
        self.assertMatches(self.rule('-7000000'), [-7000000], [-7000001, 7000000])
        self.assertMatches(self.rule(str(2 ** 53)), [2 ** 53], [2 ** 53 + 1])
        self.assertMatches(self.rule('0'), [0], [1, -1])

    def test_real_values_keep_the_tolerance(self):
        self.assertMatches(self.rule('5000000'), [5000000.0, 5000001.0, 4999996.0], [5000010.0])
        self.assertMatches(self.rule('0.3'), [0.1 + 0.2], [0.30001])

    def test_real_literals_on_integer_values(self):
        for literal in ['42', '42.', '42.0', '+42', '4.2e1', '420E-1']:
            self.assertMatches(self.rule(literal), [42, 42.0], [41, 43, '42.00'])
        self.assertMatches(self.rule('5000000.5'), [5000000.5, 5000000.0], [5000000, 5000001])
        self.assertMatches(self.rule('42.0000001'), [42.0], [42])
        self.assertMatches(self.rule('1e99999999999999999999'), [], [0, 5, 5.0])


class NonFiniteLiterals(RestrictionCase):
    def test_overflowing_enumerations_are_invalid(self):
        for args in [('xs:double', '1e999'), ('xs:float', '-1e999'), ('xs:integer', '9' * 400), ('xs:decimal', '9' * 400 + '.5')]:
            self.assertRefused('IDS_INVALID', args[0], ('enumeration', '1'), ('enumeration', args[1]))

    def test_overflowing_simple_value_is_only_text(self):
        for literal in ['1e999', '-1e999']:
            rule = base.value(f'<ids:simpleValue>{literal}</ids:simpleValue>')
            self.assertMatches(rule, [literal], [0, 1, 42.0, -1e308, 1e308])


class NumericRulesOnText(RestrictionCase):
    """Parts that are always text can never satisfy a numeric base: refuse instead of passing prohibited/optional facets."""

    def test_refused_with_exit_code_2(self):
        def part(name, value):
            return f'<ids:{name}>{value}</ids:{name}>'
        text = '<ids:simpleValue>A</ids:simpleValue>'
        (ROOT / '.bim/ifc-tests').mkdir(parents=True, exist_ok=True)
        with tempfile.TemporaryDirectory(dir=ROOT / '.bim/ifc-tests') as directory:
            path = pathlib.Path(directory) / 'case.ids'
            for rule in [restriction('xs:double', ('minInclusive', '1')), restriction('xs:integer', ('enumeration', '1'))]:
                facets = {
                    'material value': part('material', part('value', rule)),
                    'classification value': part('classification', part('value', rule)),
                    'classification system': part('classification', part('system', rule)),
                    'propertySet': part('property', part('propertySet', rule) + part('baseName', text)),
                    'baseName': part('property', part('propertySet', text) + part('baseName', rule)),
                    'attribute name': part('attribute', part('name', rule)),
                    'predefinedType': part('entity', part('name', '<ids:simpleValue>IFCWALL</ids:simpleValue>') + part('predefinedType', rule)),
                    'entity name': part('entity', part('name', rule)),
                }
                for label, facet in facets.items():
                    documents = [base.spec(base.requirement(facet))]
                    if not label.startswith('entity') and label != 'predefinedType':
                        documents += [base.spec(base.requirement(facet.replace('>', f' cardinality="{c}">', 1))) for c in ('optional', 'prohibited')]
                        documents.append(base.spec('', applicability=base.door_applicability(facet)))
                    else:
                        documents.append(base.spec('', applicability=f'<ids:applicability minOccurs="0" maxOccurs="unbounded">{facet}</ids:applicability>'))
                    for document in documents:
                        with self.subTest(part=label, document=document):
                            path.write_text(document, encoding='utf-8')
                            report = self.ids.check(path, path)  # refused before the IFC is opened
                            self.assertEqual('IDS_UNSUPPORTED_RESTRICTION', (report['error'] or {}).get('code'), json.dumps(report))
                            self.assertEqual(2, self.ids.EXIT_CODES[report['status']])

    def test_numeric_rules_stay_allowed_on_values(self):
        rule = restriction('xs:double', ('minInclusive', '1'))
        self.ids.parse_ids(base.spec(base.requirement(
            f'<ids:attribute><ids:name><ids:simpleValue>Name</ids:simpleValue></ids:name><ids:value>{rule}</ids:value></ids:attribute>')))


class Lengths(RestrictionCase):
    def test_lengths(self):
        rule = base.value(restriction('xs:string', ('length', '3')))
        self.assertEqual('length', rule.kind)
        self.assertMatches(rule, ['abc', '123'], ['ab', 'abcd', None, '', 123, 123.0])
        self.assertMatches(base.value(restriction('xs:string', ('minLength', '2'))), ['ab', 'abc'], ['a', ''])
        self.assertMatches(base.value(restriction('xs:string', ('maxLength', '2'))), ['a', 'ab'], ['abc', ''])
        self.assertMatches(base.value(restriction('xs:string', ('maxLength', '3'), ('minLength', '2'))), ['ab', 'abc'], ['a', 'abcd'])
        self.assertMatches(base.value(restriction('xs:string', ('minLength', '2'), ('maxLength', '2'))), ['ab'], ['a', 'abc'])

    def test_booleans_are_not_text(self):
        self.assertFalse(base.value(restriction('xs:string', ('length', '4'))).matches(True))

    def test_length_counts_code_points(self):
        rule = base.value(restriction('xs:string', ('length', '2')))
        self.assertMatches(rule, ['\U0001F600a', 'é', 'ññ', ' a'], ['\U0001F600', 'é'])

    def test_invalid_lengths(self):
        for facets in [(('length', '2'), ('minLength', '1')), (('length', '2'), ('maxLength', '3')),
                       (('minLength', '3'), ('maxLength', '2')), (('length', '2'), ('length', '2')),
                       (('length', '-1'),), (('length', '1.5'),), (('minLength', 'x'),), (('maxLength', ''),)]:
            self.assertRefused('IDS_INVALID', 'xs:string', *facets)
        for numeric in ['xs:integer', 'xs:double', 'xs:decimal', 'xs:float']:
            self.assertRefused('IDS_INVALID', numeric, ('length', '2'))
        # Empty text counts as absent, so a rule only empty text can satisfy is refused, not silently unsatisfiable.
        self.assertRefused('IDS_UNSUPPORTED_RESTRICTION', 'xs:string', ('length', '0'))
        self.assertRefused('IDS_UNSUPPORTED_RESTRICTION', 'xs:string', ('maxLength', '0'))


class Combinations(RestrictionCase):
    def test_mixed_families_still_fail_closed(self):
        for args in [('xs:string', ('pattern', 'A.*'), ('maxLength', '3')), ('xs:string', ('enumeration', 'A'), ('length', '1')),
                     ('xs:double', ('enumeration', '1'), ('minInclusive', '0')), ('xs:double', ('minInclusive', '0'), ('fractionDigits', '2')),
                     ('xs:double', ('totalDigits', '2')), ('xs:date', ('minInclusive', '2026-01-01'))]:
            self.assertRefused('IDS_UNSUPPORTED_RESTRICTION', *args)

    def test_entity_and_attribute_names_accept_no_ranges(self):
        for rule in [restriction('xs:string', ('minLength', '2')), restriction('xs:double', ('minInclusive', '2'))]:
            for text in [base.spec('', applicability=f'<ids:applicability><ids:entity><ids:name>{rule}</ids:name></ids:entity></ids:applicability>'),
                         base.spec(base.requirement(f'<ids:attribute><ids:name>{rule}</ids:name></ids:attribute>'))]:
                with self.subTest(text=text), self.assertRaises(self.ids.IdsError) as caught:
                    self.ids.parse_ids(text)
                self.assertEqual('IDS_UNSUPPORTED_RESTRICTION', caught.exception.code)


def build(path, schema, prefix):
    """Walls w0..w3 with the same SI sizes whatever the project length unit is."""
    import ifcopenshell
    import ifcopenshell.guid
    f = ifcopenshell.file(schema=schema)
    gid = ifcopenshell.guid.new
    units = [f.create_entity('IfcSIUnit', UnitType=kind, Name=name, Prefix=prefix)
             for kind, name in [('LENGTHUNIT', 'METRE'), ('AREAUNIT', 'SQUARE_METRE'), ('VOLUMEUNIT', 'CUBIC_METRE')]]
    f.create_entity('IfcProject', GlobalId=gid(), Name='p', UnitsInContext=f.create_entity('IfcUnitAssignment', Units=units))
    scale = 1000.0 if prefix else 1.0
    ids = {}
    for i, (width, area, count, code) in enumerate([(0.2, 1.0, 1, 'AB'), (0.3, 2.0, 2, 'ABC'), (0.5, 3.0, 3, 'ABCD'), (None, None, None, None)]):
        wall = f.create_entity('IfcWall', GlobalId=gid(), Name=f'w{i}')
        ids[wall.GlobalId] = wall.Name
        if width is None:
            continue
        values = [('Width', 'IfcLengthMeasure', width * scale), ('Area', 'IfcAreaMeasure', area * scale ** 2),
                  ('Volume', 'IfcVolumeMeasure', (14.0 + count) * scale ** 3), ('Count', 'IfcInteger', count), ('Code', 'IfcLabel', code)]
        props = [f.create_entity('IfcPropertySingleValue', Name=n, NominalValue=f.create_entity(k, v)) for n, k, v in values]
        pset = f.create_entity('IfcPropertySet', GlobalId=gid(), Name='Pset_T', HasProperties=props)
        f.create_entity('IfcRelDefinesByProperties', GlobalId=gid(), RelatedObjects=[wall], RelatingPropertyDefinition=pset)
    f.write(str(path))
    return ids


class RestrictionsOnModels(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.ids = base.load('bim_ids_check', base.CHECKER)
        (ROOT / '.bim/ifc-tests').mkdir(parents=True, exist_ok=True)
        cls.tmp = tempfile.TemporaryDirectory(dir=ROOT / '.bim/ifc-tests')
        cls.addClassCleanup(cls.tmp.cleanup)
        cls.dir = pathlib.Path(cls.tmp.name)
        cls.models = []
        for schema in ['IFC2X3', 'IFC4']:
            for unit, prefix in [('m', None), ('mm', 'MILLI')]:
                path = cls.dir / f'{schema}-{unit}.ifc'
                cls.models.append((f'{schema}-{unit}', schema, path, build(path, schema, prefix)))

    def property(self, name, rule, cardinality):
        return (f'<ids:property{cardinality}><ids:propertySet><ids:simpleValue>Pset_T</ids:simpleValue></ids:propertySet>'
                f'<ids:baseName><ids:simpleValue>{name}</ids:simpleValue></ids:baseName><ids:value>{rule}</ids:value></ids:property>')

    def assertFailing(self, want, name, rule, cardinality='required'):
        for label, schema, path, names in self.models:
            with self.subTest(model=label, property=name, rule=rule, cardinality=cardinality):
                text = base.spec(base.requirement(self.property(name, rule, f' cardinality="{cardinality}"')), f'name="s" ifcVersion="{schema}"')
                case = self.dir / 'case.ids'
                case.write_text(text, encoding='utf-8')
                report = self.ids.check(case, path)
                self.assertIsNone(report['error'], json.dumps(report))
                self.assertEqual(want, sorted(names[f['global_id']] for f in report['specifications'][0]['failures']), json.dumps(report))

    def test_bounds_are_si_in_metre_and_millimetre_models(self):
        self.assertFailing(['w2', 'w3'], 'Width', restriction('xs:double', ('minInclusive', '0.2'), ('maxInclusive', '0.3')))
        self.assertFailing(['w0', 'w2', 'w3'], 'Width', restriction('xs:double', ('minExclusive', '0.2'), ('maxExclusive', '0.5')))
        self.assertFailing(['w0', 'w3'], 'Area', restriction('xs:double', ('minInclusive', '2')))
        self.assertFailing(['w2', 'w3'], 'Count', restriction('xs:integer', ('maxExclusive', '3')))

    def test_integer_bound_on_a_converted_volume(self):
        rule = restriction('xs:integer', ('maxInclusive', '15'))
        self.assertFailing(['w1', 'w2', 'w3'], 'Volume', rule)
        self.assertFailing(['w0'], 'Volume', rule, 'prohibited')

    def test_cardinality(self):
        rule = restriction('xs:double', ('minInclusive', '0.3'))
        self.assertFailing(['w0'], 'Width', rule, 'optional')
        self.assertFailing(['w1', 'w2'], 'Width', rule, 'prohibited')

    def test_text_length(self):
        self.assertFailing(['w0', 'w2', 'w3'], 'Code', restriction('xs:string', ('length', '3')))
        self.assertFailing(['w2', 'w3'], 'Code', restriction('xs:string', ('minLength', '2'), ('maxLength', '3')))
        self.assertFailing(['w0', 'w1', 'w2', 'w3'], 'Width', restriction('xs:string', ('minLength', '1')))

    def test_bounds_in_applicability(self):
        for label, schema, path, _ in self.models:
            with self.subTest(model=label):
                extra = self.property('Width', restriction('xs:double', ('minExclusive', '0.2')), '')
                case = self.dir / 'applies.ids'
                case.write_text(base.spec('', f'name="s" ifcVersion="{schema}"',
                                          base.WALL_APPLICABILITY.replace('</ids:applicability>', extra + '</ids:applicability>')), encoding='utf-8')
                report = self.ids.check(case, path)
                self.assertIsNone(report['error'], json.dumps(report))
                self.assertEqual(2, report['specifications'][0]['applicable_count'], json.dumps(report))


if __name__ == '__main__':
    unittest.main()
