"""Deterministic checker for a documented subset of buildingSMART IDS 1.0.

Supported: entity (name, predefinedType; one per applicability), attribute,
property (propertySet, baseName, value, dataType; property and quantity sets), classification (value,
system), material (value) and partOf (relation, parent entity) facets; ids:simpleValue, xs:enumeration, xs:pattern,
numeric bounds and text length restrictions on xs:string or numeric bases; SI
unit conversion (prefixes, and conversion-based units such as feet and degrees) for length/area/volume/plane-angle values;
mass, time and temperature converted from the project unit of their type (prefixes, and conversion-based units such as pounds and hours) whatever the other project units; specification cardinality required/optional/prohibited and facet
cardinality required/optional/prohibited. Everything else fails closed with a
stable error code (exit 2) instead of passing silently. See docs/ifc.md.

Usage: python ids_check.py SPEC.ids MODEL.ifc [--output report.json]
Exit codes: 0 pass, 1 fail, 2 invalid/unsupported IDS or unreadable IFC.
"""
import argparse
from decimal import (MAX_EMAX, MIN_EMIN, ROUND_HALF_DOWN, ROUND_HALF_EVEN, ROUND_HALF_UP, Context, Decimal, InvalidOperation,
                     getcontext, localcontext)
from fractions import Fraction
from functools import lru_cache
import hashlib
import json
import math
from pathlib import Path
import re
import sys
import xml.etree.ElementTree as ET

REPORT_SCHEMA = 'bim.ids-report/1'
IDS_NS = 'http://standards.buildingsmart.org/IDS'
XS_NS = 'http://www.w3.org/2001/XMLSchema'
MAX_IDS_BYTES = 4 * 1024 * 1024
SUPPORTED_FACETS = ('entity', 'attribute', 'property', 'classification', 'material', 'partOf')
CARDINALITIES = ('required', 'optional', 'prohibited')
IFC_VERSIONS = ('IFC2X3', 'IFC4', 'IFC4X3_ADD2')
SPECIFICATION_ATTRIBUTES = {'name', 'ifcVersion', 'identifier', 'description', 'instructions'}
_XML_ENCODING = re.compile(r'^\s*<\?xml[^>]*\bencoding\s*=\s*["\']([^"\']+)["\']')


def normalise_schema(schema):
    """Map an IfcOpenShell schema identifier to the IDS ifcVersion token."""
    schema = str(schema).upper()
    return 'IFC4X3_ADD2' if schema in ('IFC4X3', 'IFC4X3_ADD2') else schema


class IdsError(Exception):
    """Invalid or unsupported IDS/IFC input; `code` is stable for callers."""

    def __init__(self, code, message):
        super().__init__(f'{code}: {message}')
        self.code = code
        self.message = message


def _ids(tag):
    return f'{{{IDS_NS}}}{tag}'


def _xs(tag):
    return f'{{{XS_NS}}}{tag}'


def _local(element):
    tag = element.tag
    return tag.split('}', 1)[1] if tag.startswith('{') else tag


def _children(element):
    return list(element)


# --------------------------------------------------------------------------- restrictions

MAX_VALUE_CHARS = 4096
_DECIMAL = r'[+-]?([0-9]+(\.[0-9]*)?|\.[0-9]+)'
_LITERAL = {
    'xs:integer': re.compile(r'[+-]?[0-9]+'),
    'xs:decimal': re.compile(_DECIMAL),
    'xs:double': re.compile(_DECIMAL + r'([eE][+-]?[0-9]+)?'),
    'xs:float': re.compile(_DECIMAL + r'([eE][+-]?[0-9]+)?'),
}
NUMERIC_BASES = tuple(_LITERAL)
SUPPORTED_BASES = ('xs:string',) + NUMERIC_BASES
_NUMBER = _LITERAL['xs:double']
# XSD escapes copied verbatim; \s, \S and '.' are translated, everything else is refused.
_VERBATIM_ESCAPES = set('nrt\\|.-^?*+{}()[]dD')
_XSD_SPACE = ' \\t\\n\\r'


def _normalise(actual):
    """Return a comparable scalar or None (absent/non-scalar)."""
    if actual is None:
        return None
    if hasattr(actual, 'wrappedValue'):
        actual = actual.wrappedValue
    if isinstance(actual, bool):
        return 'TRUE' if actual else 'FALSE'
    if isinstance(actual, (int, float, str)):
        if isinstance(actual, str) and actual == '':
            return None
        if isinstance(actual, float) and not math.isfinite(actual):
            return None
        return actual
    return None


def _is_number(actual):
    return isinstance(actual, (int, float)) and not isinstance(actual, bool)


def _num_equal(expected, actual):
    # An overflowed literal is infinite and would otherwise equal every number.
    return math.isfinite(expected) and abs(float(actual) - expected) <= 1e-6 * max(1.0, abs(expected))


def _whole(actual):
    """Return the whole number `actual` stands for, or None; unit conversion leaves noise such as 15.000000000000002."""
    if isinstance(actual, int):
        return actual
    nearest = round(actual)
    return nearest if abs(actual - nearest) <= 1e-6 else None


def _exactly(literal, actual):
    """Whether a numeric literal, whole or real (42, 42.0, 4.2e1), is exactly the integer `actual`."""
    try:
        return Decimal(literal) == actual
    except InvalidOperation:  # exponent beyond what Decimal can represent
        return float(literal) == actual


_BOUNDS = {'minInclusive': '>=', 'minExclusive': '>', 'maxInclusive': '<=', 'maxExclusive': '<'}
_LENGTHS = ('length', 'minLength', 'maxLength')
_LENGTH_LITERAL = re.compile(r'\+?[0-9]+|-0+')
MAX_LENGTH_DIGITS = 18


def _within(name, bound, actual):
    """Compare with one bound; a value numerically equal to it (same tolerance as _num_equal) is on the bound."""
    on_bound = actual == bound if isinstance(bound, int) else _num_equal(bound, actual)
    if on_bound:
        return name.endswith('Inclusive')
    return actual > bound if name.startswith('min') else actual < bound


def _as_text(actual):
    if isinstance(actual, float) and actual.is_integer():
        return str(int(actual))
    return str(actual)


class Restriction:
    """One IDS value constraint: simpleValue, enumeration, pattern (alternatives), bounds or length (all must hold)."""

    def __init__(self, kind, values, regex=None, base=None, limits=None):
        self.kind = kind
        self.values = tuple(values)
        self.base = base
        self._regex = regex
        self._limits = dict(limits or {})  # facet name -> number, for kinds bounds and length
        self._numbers = tuple(int(Decimal(v)) if base == 'xs:integer' else float(v) for v in values) if base in NUMERIC_BASES else None

    def matches(self, actual):
        is_boolean = isinstance(getattr(actual, 'wrappedValue', actual), bool)
        actual = _normalise(actual)
        if actual is None:
            return False
        if isinstance(actual, str) and len(actual) > MAX_VALUE_CHARS:
            raise IdsError('IFC_VALUE_TOO_LONG', f'value longer than {MAX_VALUE_CHARS} characters')
        if self.kind == 'pattern':
            # Sibling xs:pattern facets are alternatives (XSD 1.0 section 4.3.4.3).
            return isinstance(actual, str) and any(r.fullmatch(actual) is not None for r in self._regex)
        if self.kind == 'length':
            if is_boolean or not isinstance(actual, str):
                return False
            size = len(actual)  # code points, as XSD counts characters
            return all(size == n if name == 'length' else size >= n if name == 'minLength' else size <= n
                       for name, n in self._limits.items())
        if self.base in NUMERIC_BASES:
            if not _is_number(actual):
                return False
            raw = actual
            if self.base == 'xs:integer':
                actual = _whole(actual)
                if actual is None:
                    return False
            if self.kind == 'bounds':
                return all(_within(name, bound, actual) for name, bound in self._limits.items())
            if self.base == 'xs:integer':
                # Exact; a float beyond 2**53 may not hold the literal, so its nearest float counts as it.
                return any(n == actual or (isinstance(raw, float) and float(n) == raw) for n in self._numbers)
            return any(_num_equal(n, actual) for n in self._numbers)
        if self.base == 'xs:string':
            return isinstance(actual, str) and actual in self.values
        # simpleValue: a numeric literal compares exactly with integers and within the tolerance with reals, otherwise exact text.
        if _is_number(actual):
            return any(_NUMBER.fullmatch(v) is not None and (_exactly(v, actual) if isinstance(actual, int) else _num_equal(float(v), actual))
                       for v in self.values)
        return actual in self.values

    def describe(self):
        if self.kind == 'simpleValue':
            return repr(self.values[0])
        if self.kind == 'enumeration':
            return 'one of ' + ', '.join(repr(v) for v in self.values)
        if self.kind == 'bounds':
            return ' and '.join(f'{_BOUNDS[name]} {v}' for name, v in zip(self._limits, self.values))
        if self.kind == 'length':
            return ' and '.join(f'{name} {v}' for name, v in zip(self._limits, self.values))
        return 'pattern ' + ' or '.join(repr(v) for v in self.values)


def _unsupported(pattern, why):
    return IdsError('IDS_UNSUPPORTED_RESTRICTION', f'pattern {pattern!r}: {why}')


def _translate_pattern(pattern):
    """Translate the supported XSD regex subset to Python, refusing divergent or ReDoS-prone syntax."""
    out = []
    groups = []  # per open group: does it contain a repeating quantifier?
    in_class = False
    after_group_repeat = False  # previous atom was a group that repeats internally
    after_quantifier = False
    i = 0
    n = len(pattern)
    while i < n:
        c = pattern[i]
        if c == '\\':
            if i + 1 >= n:
                raise IdsError('IDS_INVALID', f'dangling escape in pattern {pattern!r}')
            e = pattern[i + 1]
            if e == 's':
                out.append(_XSD_SPACE if in_class else f'[{_XSD_SPACE}]')
            elif e == 'S' and not in_class:
                out.append(f'[^{_XSD_SPACE}]')
            elif e in _VERBATIM_ESCAPES:
                out.append('\\' + e)
            else:
                raise _unsupported(pattern, f'escape \\{e} is not supported')
            i += 2
            after_group_repeat = after_quantifier = False
            continue
        if in_class:
            if c == '[':
                raise _unsupported(pattern, 'nested class or class subtraction is not supported')
            if c == ']':
                in_class = False
            out.append(c)
            i += 1
            continue
        repeat = c in '*+{'
        if repeat or c == '?':
            if after_quantifier:
                raise _unsupported(pattern, 'stacked or lazy quantifiers are not XSD')
            if c == '{':
                close = pattern.find('}', i)
                if close < 0 or not re.fullmatch(r'[0-9]+(,[0-9]*)?', pattern[i + 1:close]):
                    raise IdsError('IDS_INVALID', f'invalid quantifier in pattern {pattern!r}')
                out.append(pattern[i:close + 1])
                i = close + 1
            else:
                out.append(c)
                i += 1
            if repeat and after_group_repeat:
                raise _unsupported(pattern, 'nested repeating quantifiers risk catastrophic backtracking')
            if repeat and groups:
                groups[-1] = True
            after_quantifier = True
            after_group_repeat = False
            continue
        after_quantifier = False
        after_group_repeat = False
        if c == '[':
            in_class = True
            out.append(c)
            if pattern[i + 1:i + 2] == '^':
                out.append('^')
                i += 1
        elif c in '^$':
            raise _unsupported(pattern, f'unescaped {c!r} is literal in XSD but an anchor in Python')
        elif c == '.':
            out.append('[^\\n\\r]')
        elif c == '(':
            if pattern[i + 1:i + 2] == '?':
                raise _unsupported(pattern, 'non-XSD group syntax')
            groups.append(False)
            out.append(c)
        elif c == ')':
            if not groups:
                raise IdsError('IDS_INVALID', f'unbalanced parenthesis in pattern {pattern!r}')
            inner = groups.pop()
            if inner and groups:
                groups[-1] = True
            after_group_repeat = inner
            out.append(c)
        else:
            out.append(c)
        i += 1
    if in_class or groups:
        raise IdsError('IDS_INVALID', f'unbalanced pattern {pattern!r}')
    try:
        return re.compile(''.join(out))
    except re.error as exc:
        raise IdsError('IDS_INVALID', f'invalid pattern {pattern!r}: {exc}') from None


def _single_facets(facets):
    """Return {facet name: literal} in a stable order, refusing repeats (XSD allows each bound/length facet once)."""
    found = {}
    for facet in facets:
        name = _local(facet)
        if name in found:
            raise IdsError('IDS_INVALID', f'xs:{name} appears more than once in one restriction')
        found[name] = facet.get('value').strip()
    return {name: found[name] for name in (*_BOUNDS, *_LENGTHS) if name in found}


def _parse_bounds(facets, base):
    if base not in NUMERIC_BASES:
        raise IdsError('IDS_INVALID', f'numeric bounds do not apply to base {base!r}')
    literals = _single_facets(facets)
    for pair in (('minInclusive', 'minExclusive'), ('maxInclusive', 'maxExclusive')):
        if all(name in literals for name in pair):
            raise IdsError('IDS_INVALID', f'xs:{pair[0]} and xs:{pair[1]} cannot be combined')
    bad = [v for v in literals.values() if _LITERAL[base].fullmatch(v) is None or not math.isfinite(float(v))]
    if bad:
        raise IdsError('IDS_INVALID', f'{bad} are not finite {base} literals')
    try:
        exact = {name: Decimal(v) for name, v in literals.items()}
    except InvalidOperation:  # exponent beyond what Decimal can represent
        raise IdsError('IDS_INVALID', f'{list(literals.values())} are outside the supported exponent range') from None
    limits = {name: int(v) if base == 'xs:integer' else float(v) for name, v in exact.items()}
    low = next((name for name in literals if name.startswith('min')), None)
    high = next((name for name in literals if name.startswith('max')), None)
    if low and high:
        open_ends = low.endswith('Exclusive') + high.endswith('Exclusive')
        if base == 'xs:integer':
            empty = limits[high] - limits[low] < open_ends
        else:
            # An open end also excludes values within the comparison tolerance of the bound.
            margin = sum(1e-6 * max(1.0, abs(limits[name])) for name in (low, high) if name.endswith('Exclusive'))
            empty = exact[high] < exact[low] or (open_ends > 0 and float(exact[high] - exact[low]) <= margin)
        if empty:
            raise IdsError('IDS_INVALID', f'no value satisfies xs:{low} {literals[low]} and xs:{high} {literals[high]}')
    return Restriction('bounds', literals.values(), base=base, limits=limits)


def _parse_lengths(facets, base):
    if base != 'xs:string':
        raise IdsError('IDS_INVALID', f'text lengths do not apply to base {base!r}')
    literals = _single_facets(facets)
    if 'length' in literals and len(literals) > 1:
        raise IdsError('IDS_INVALID', 'xs:length cannot be combined with xs:minLength or xs:maxLength')
    bad = [v for v in literals.values() if _LENGTH_LITERAL.fullmatch(v) is None]
    if bad:
        raise IdsError('IDS_INVALID', f'{bad} are not non-negative integers')
    if any(len(v) > MAX_LENGTH_DIGITS for v in literals.values()):
        raise IdsError('IDS_UNSUPPORTED_RESTRICTION', f'text length literals are limited to {MAX_LENGTH_DIGITS} characters')
    limits = {name: int(v) for name, v in literals.items()}
    if 'minLength' in limits and 'maxLength' in limits and limits['minLength'] > limits['maxLength']:
        raise IdsError('IDS_INVALID', 'xs:minLength is greater than xs:maxLength')
    if limits.get('length', limits.get('maxLength')) == 0:
        raise IdsError('IDS_UNSUPPORTED_RESTRICTION', 'only empty text has length 0, and empty text counts as absent')
    return Restriction('length', literals.values(), base=base, limits=limits)


def parse_value(element):
    """Parse an IDS idsValue element (e.g. ids:name, ids:value) into a Restriction."""
    children = _children(element)
    if len(children) != 1:
        raise IdsError('IDS_INVALID', f'{_local(element)} must contain exactly one simpleValue or xs:restriction')
    child = children[0]
    if child.tag == _ids('simpleValue'):
        if len(child) or child.text is None or child.text.strip() == '':
            raise IdsError('IDS_INVALID', f'empty simpleValue in {_local(element)}')
        return Restriction('simpleValue', [child.text.strip()])
    if child.tag != _xs('restriction'):
        raise IdsError('IDS_INVALID', f'unexpected <{_local(child)}> in {_local(element)}')
    base = child.get('base')
    if not base:
        raise IdsError('IDS_INVALID', f'xs:restriction without base in {_local(element)}')
    if base not in SUPPORTED_BASES:
        raise IdsError('IDS_UNSUPPORTED_RESTRICTION', f'xs:restriction base {base!r} is not supported (use one of {list(SUPPORTED_BASES)})')
    facets = _children(child)
    if not facets:
        raise IdsError('IDS_INVALID', f'empty xs:restriction in {_local(element)}')
    kinds = {_local(f) if f.tag.startswith(f'{{{XS_NS}}}') else f.tag for f in facets}
    unsupported = sorted(k for k in kinds if k not in ('enumeration', 'pattern', *_BOUNDS, *_LENGTHS))
    if unsupported:
        raise IdsError('IDS_UNSUPPORTED_RESTRICTION', f'xs:restriction facets {unsupported} are not supported')
    families = {'bounds' if k in _BOUNDS else 'length' if k in _LENGTHS else k for k in kinds}
    if len(families) != 1:
        raise IdsError('IDS_UNSUPPORTED_RESTRICTION', f'mixing {sorted(families)} in one restriction is not supported')
    values = []
    for facet in facets:
        v = facet.get('value')
        if v is None:
            raise IdsError('IDS_INVALID', f'xs:{_local(facet)} without value attribute')
        values.append(v)
    kind = families.pop()
    if kind == 'bounds':
        return _parse_bounds(facets, base)
    if kind == 'length':
        return _parse_lengths(facets, base)
    if kind == 'pattern':
        if base != 'xs:string':
            raise IdsError('IDS_UNSUPPORTED_RESTRICTION', f'xs:pattern is only supported with base xs:string, not {base!r}')
        return Restriction('pattern', values, [_translate_pattern(v) for v in values], base)
    if base in NUMERIC_BASES:
        bad = [v for v in values if _LITERAL[base].fullmatch(v.strip()) is None or not math.isfinite(float(v))]
        if bad:
            raise IdsError('IDS_INVALID', f'{bad} are not finite {base} literals')
        values = [v.strip() for v in values]
    return Restriction('enumeration', values, base=base)


# --------------------------------------------------------------------------- IDS model

class Facet:
    def __init__(self, kind, cardinality, parts, data_type=None, relation=None):
        self.kind = kind
        self.cardinality = cardinality
        self.parts = parts
        self.data_type = data_type
        self.relation = relation  # partOf only; None means any relation


class Specification:
    def __init__(self, name, identifier, versions, cardinality, applicability, requirements):
        self.name = name
        self.identifier = identifier
        self.ifc_versions = versions
        self.cardinality = cardinality
        self.applicability = applicability
        self.requirements = requirements


class IdsDocument:
    def __init__(self, title, specifications):
        self.title = title
        self.specifications = specifications


_FACET_PARTS = {
    'entity': (('name',), ('predefinedType',)),
    'attribute': (('name',), ('value',)),
    'property': (('propertySet', 'baseName'), ('value',)),
    'classification': ((), ('value', 'system')),
    'material': ((), ('value',)),
}
# Parts whose IFC value is always text: a numeric base could never match, so prohibited/optional facets would pass silently.
_TEXT_PARTS = {
    'entity': ('name', 'predefinedType'),
    'attribute': ('name',),
    'property': ('propertySet', 'baseName'),
    'classification': ('value', 'system'),
    'material': ('value',),
}
_FACET_ATTRIBUTES = {
    'entity': set(),
    'attribute': {'cardinality'},
    'property': {'cardinality', 'dataType', 'uri'},
    'classification': {'cardinality', 'uri'},
    'material': {'cardinality', 'uri'},
    'partOf': {'cardinality', 'relation'},
}
# IDS relation -> (IFC relationship, attribute of the whole, attribute of the parts) it walks.
_PART_OF = {
    'IFCRELAGGREGATES': (('IfcRelAggregates', 'RelatingObject', 'RelatedObjects'),),
    'IFCRELASSIGNSTOGROUP': (('IfcRelAssignsToGroup', 'RelatingGroup', 'RelatedObjects'),),
    'IFCRELCONTAINEDINSPATIALSTRUCTURE': (('IfcRelContainedInSpatialStructure', 'RelatingStructure', 'RelatedElements'),),
    'IFCRELNESTS': (('IfcRelNests', 'RelatingObject', 'RelatedObjects'),),
    'IFCRELVOIDSELEMENT IFCRELFILLSELEMENT': (('IfcRelVoidsElement', 'RelatingBuildingElement', 'RelatedOpeningElement'),
                                              ('IfcRelFillsElement', 'RelatingOpeningElement', 'RelatedBuildingElement')),
}
MAX_PART_OF_DEPTH = 64


def _parse_part_of(element, cardinality):
    relation = element.get('relation')
    if relation is not None and relation not in _PART_OF:
        raise IdsError('IDS_UNSUPPORTED_FACET', f'<partOf> relation {relation!r} is not one of {list(_PART_OF)}')
    if cardinality == 'optional':
        raise IdsError('IDS_UNSUPPORTED_CARDINALITY', '<partOf> is either required or prohibited')
    children = _children(element)
    if not children:
        raise IdsError('IDS_UNSUPPORTED_FACET', '<partOf> without a parent <entity> is not supported')
    if len(children) != 1 or children[0].tag != _ids('entity'):
        raise IdsError('IDS_INVALID', '<partOf> must contain exactly one <entity>')
    if children[0].attrib:
        raise IdsError('IDS_UNSUPPORTED_ATTRIBUTE', f'<entity> attributes {sorted(children[0].attrib)} are not supported in <partOf>')
    return Facet('partOf', cardinality, _parse_facet(children[0], False).parts, relation=relation)


def _parse_facet(element, in_requirements):
    kind = _local(element) if element.tag.startswith(f'{{{IDS_NS}}}') else None
    if kind not in SUPPORTED_FACETS:
        raise IdsError('IDS_INVALID', f'unexpected element <{_local(element)}> where a facet was expected')
    allowed = set(_FACET_ATTRIBUTES[kind]) | {'instructions'}
    if not in_requirements:
        allowed -= {'cardinality'}
    extra = sorted(set(element.attrib) - allowed)
    if extra:
        raise IdsError('IDS_UNSUPPORTED_ATTRIBUTE', f'<{kind}> attributes {extra} are not supported here')
    cardinality = element.get('cardinality', 'required')
    if cardinality not in CARDINALITIES:
        raise IdsError('IDS_INVALID', f'<{kind}> cardinality {cardinality!r} is not one of {CARDINALITIES}')
    if kind == 'partOf':
        return _parse_part_of(element, cardinality)
    required, optional = _FACET_PARTS[kind]
    parts = {}
    for child in _children(element):
        name = _local(child)
        if child.tag != _ids(name) or name not in required + optional or name in parts:
            raise IdsError('IDS_INVALID', f'unexpected or duplicate <{name}> in <{kind}>')
        parts[name] = parse_value(child)
    missing = [p for p in required if p not in parts]
    if missing:
        raise IdsError('IDS_INVALID', f'<{kind}> is missing {missing}')
    for name in _TEXT_PARTS[kind]:
        if name in parts and parts[name].base in NUMERIC_BASES:
            raise IdsError('IDS_UNSUPPORTED_RESTRICTION', f'<{name}> of <{kind}> is text; base {parts[name].base!r} can never match it')
    if kind in ('entity', 'attribute') and parts['name'].kind not in ('simpleValue', 'enumeration'):
        raise IdsError('IDS_UNSUPPORTED_RESTRICTION', f"{kind} name {parts['name'].kind} restrictions are not supported (use simpleValue or enumeration)")
    if kind == 'entity':
        parts['name'] = Restriction(parts['name'].kind, [v.upper() for v in parts['name'].values])
        if 'predefinedType' in parts and 'USERDEFINED' in parts['predefinedType'].values:
            raise IdsError('IDS_UNSUPPORTED_RESTRICTION', 'USERDEFINED stands for the text in ObjectType or ElementType; ask for that text')
    data_type = element.get('dataType')
    return Facet(kind, cardinality, parts, None if data_type is None else data_type.upper())


def _occurs(element):
    low = element.get('minOccurs', '1')
    high = element.get('maxOccurs', 'unbounded')
    mapping = {('1', 'unbounded'): 'required', ('0', 'unbounded'): 'optional', ('0', '0'): 'prohibited'}
    if (low, high) not in mapping:
        raise IdsError('IDS_UNSUPPORTED_CARDINALITY', f'applicability minOccurs={low!r} maxOccurs={high!r} is not supported')
    return mapping[(low, high)]


def parse_ids(text):
    """Parse IDS XML text into an IdsDocument or raise IdsError."""
    if isinstance(text, bytes):
        raw = text
        try:
            text = text.decode('utf-8-sig')
        except UnicodeDecodeError:
            raise IdsError('IDS_XML_MALFORMED', 'IDS must be UTF-8') from None
    else:
        raw = text.encode('utf-8')
    if len(raw) > MAX_IDS_BYTES:
        raise IdsError('IDS_INVALID', f'IDS larger than {MAX_IDS_BYTES} bytes')
    declared = _XML_ENCODING.match(text)
    if declared and declared.group(1).strip().upper().replace('_', '-') not in ('UTF-8', 'UTF8'):
        raise IdsError('IDS_XML_MALFORMED', f'IDS must be UTF-8, not {declared.group(1)!r}')
    upper = text.upper()
    if '<!DOCTYPE' in upper or '<!ENTITY' in upper:
        raise IdsError('IDS_DOCTYPE_FORBIDDEN', 'DOCTYPE/ENTITY declarations are refused')
    try:
        root = ET.fromstring(text)
    except ET.ParseError as exc:
        raise IdsError('IDS_XML_MALFORMED', str(exc)) from None
    if root.tag != _ids('ids'):
        raise IdsError('IDS_NOT_IDS', f'root element {root.tag!r} is not {{{IDS_NS}}}ids')
    title = root.findtext(f'{_ids("info")}/{_ids("title")}')
    container = root.find(_ids('specifications'))
    if container is None:
        raise IdsError('IDS_INVALID', 'missing <specifications>')
    specifications = []
    for element in _children(container):
        if element.tag != _ids('specification'):
            raise IdsError('IDS_INVALID', f'unexpected <{_local(element)}> in <specifications>')
        name = element.get('name')
        extra = sorted(set(element.attrib) - SPECIFICATION_ATTRIBUTES)
        if extra:
            raise IdsError('IDS_UNSUPPORTED_ATTRIBUTE', f'specification attributes {extra} are not supported (IDS 1.0 puts minOccurs/maxOccurs on applicability)')
        versions = (element.get('ifcVersion') or '').split()
        if not name:
            raise IdsError('IDS_INVALID', 'specification without name')
        if not versions:
            raise IdsError('IDS_INVALID', f'specification {name!r} without ifcVersion')
        bad = [v for v in versions if v not in IFC_VERSIONS]
        if bad:
            raise IdsError('IDS_INVALID', f'specification {name!r} ifcVersion {bad} not in {list(IFC_VERSIONS)}')
        applicability = element.find(_ids('applicability'))
        if applicability is None:
            raise IdsError('IDS_INVALID', f'specification {name!r} without applicability')
        cardinality = _occurs(applicability)
        applies = [_parse_facet(f, False) for f in _children(applicability)]
        if not applies:
            raise IdsError('IDS_INVALID', f'specification {name!r} has an empty applicability')
        if sum(f.kind == 'entity' for f in applies) != 1:
            raise IdsError('IDS_UNSUPPORTED_FACET', f'specification {name!r}: applicability requires exactly one entity facet')
        requirements = []
        node = element.find(_ids('requirements'))
        for child in _children(element):
            if child.tag not in (_ids('applicability'), _ids('requirements')):
                raise IdsError('IDS_INVALID', f'unexpected <{_local(child)}> in specification {name!r}')
        if node is not None:
            requirements = [_parse_facet(f, True) for f in _children(node)]
        if cardinality == 'prohibited' and requirements:
            raise IdsError('IDS_UNSUPPORTED_CARDINALITY', f'prohibited specification {name!r} with requirements is not supported')
        specifications.append(Specification(name, element.get('identifier'), versions, cardinality, applies, requirements))
    if not specifications:
        raise IdsError('IDS_INVALID', 'IDS contains no specification')
    return IdsDocument(title, specifications)


# --------------------------------------------------------------------------- IFC evaluation

def _attr(element, name):
    # An IFC attribute name: a capital, then letters, digits and underscores (DeltaT_Constant of IFC2X3; P10-136).
    if not re.fullmatch(r'[A-Z][A-Za-z0-9_]*', name):
        return None
    try:
        return getattr(element, name)
    except (AttributeError, RuntimeError):
        return None


def _type_object(element):
    for rel in _attr(element, 'IsTypedBy') or ():
        return rel.RelatingType
    for rel in _attr(element, 'IsDefinedBy') or ():  # IFC2X3 stores the type relation here
        if rel.is_a('IfcRelDefinesByType'):
            return rel.RelatingType
    return None


def _predefined_type(element):
    """(PredefinedType, the effective text, which for USERDEFINED is the user's own). IDS 1.0: a type object's
    PredefinedType (other than NOTDEFINED) takes precedence over the occurrence."""
    kind = _type_object(element)
    item, user_attribute = element, 'ObjectType'
    if kind is not None and _attr(kind, 'PredefinedType') not in (None, 'NOTDEFINED'):
        item, user_attribute = kind, 'ElementType'
    stored = _attr(item, 'PredefinedType')
    return stored, _attr(item, user_attribute) if stored == 'USERDEFINED' else stored


_PREFIX = {'EXA': 1e18, 'PETA': 1e15, 'TERA': 1e12, 'GIGA': 1e9, 'MEGA': 1e6, 'KILO': 1e3, 'HECTO': 1e2, 'DECA': 1e1,
           'DECI': 1e-1, 'CENTI': 1e-2, 'MILLI': 1e-3, 'MICRO': 1e-6, 'NANO': 1e-9, 'PICO': 1e-12, 'FEMTO': 1e-15, 'ATTO': 1e-18}
_SCALED_MEASURES = {
    'IFCLENGTHMEASURE': ('LENGTHUNIT', 'METRE', 1), 'IFCPOSITIVELENGTHMEASURE': ('LENGTHUNIT', 'METRE', 1),
    'IFCNONNEGATIVELENGTHMEASURE': ('LENGTHUNIT', 'METRE', 1), 'IFCAREAMEASURE': ('AREAUNIT', 'SQUARE_METRE', 2),
    'IFCVOLUMEMEASURE': ('VOLUMEUNIT', 'CUBIC_METRE', 3),
    # A plane angle is in the PLANEANGLEUNIT alone; degrees, as feet, are converted through their factor (P10-132).
    'IFCPLANEANGLEMEASURE': ('PLANEANGLEUNIT', 'RADIAN', 1), 'IFCPOSITIVEPLANEANGLEMEASURE': ('PLANEANGLEUNIT', 'RADIAN', 1),
}
_UNITLESS = {'IFCREAL', 'IFCINTEGER', 'IFCNUMERICMEASURE', 'IFCCOUNTMEASURE', 'IFCRATIOMEASURE', 'IFCPOSITIVERATIOMEASURE',
             'IFCNORMALISEDRATIOMEASURE', 'IFCPARAMETERVALUE', 'IFCMONETARYMEASURE', 'IFCPOSITIVEINTEGER'}
def _si(L=0, M=0, T=0, I=0, K=0, N=0, J=0, per=()):
    """Exponents of (length, mass, time, electric current, temperature, amount of substance, luminous intensity) of the SI unit of
    a measure, and the base dimensions `per` that its unit holds although they cancel out (a heating value, J/kg, is per mass)."""
    return (L, M, T, I, K, N, J), frozenset(per)


# The SI dimensions of every measure type of the schemas (P10-135), checked against them by a test; None for a measure of no
# fixed dimension (a context-dependent or descriptive measure, an IfcNumericMeasure, a currency) or one whose unit we are unsure
# of. Our own reading of the SI units of each measure.
_MEASURE_DIMENSIONS = {
    'IFCABSORBEDDOSEMEASURE': _si(L=2, T=-2, per=['mass']), 'IFCACCELERATIONMEASURE': _si(L=1, T=-2), 'IFCAMOUNTOFSUBSTANCEMEASURE': _si(N=1),
    'IFCANGULARVELOCITYMEASURE': _si(T=-1), 'IFCAREADENSITYMEASURE': _si(L=-2, M=1), 'IFCAREAMEASURE': _si(L=2),
    'IFCCOMPOUNDPLANEANGLEMEASURE': _si(), 'IFCCONTEXTDEPENDENTMEASURE': None, 'IFCCOUNTMEASURE': _si(), 'IFCCURVATUREMEASURE': _si(L=-1),
    'IFCDESCRIPTIVEMEASURE': None, 'IFCDOSEEQUIVALENTMEASURE': _si(L=2, T=-2, per=['mass']), 'IFCDYNAMICVISCOSITYMEASURE': _si(L=-1, M=1, T=-1),
    'IFCELECTRICCAPACITANCEMEASURE': _si(L=-2, M=-1, T=4, I=2), 'IFCELECTRICCHARGEMEASURE': _si(T=1, I=1),
    'IFCELECTRICCONDUCTANCEMEASURE': _si(L=-2, M=-1, T=3, I=2), 'IFCELECTRICCURRENTMEASURE': _si(I=1),
    'IFCELECTRICRESISTANCEMEASURE': _si(L=2, M=1, T=-3, I=-2), 'IFCELECTRICVOLTAGEMEASURE': _si(L=2, M=1, T=-3, I=-1),
    'IFCENERGYMEASURE': _si(L=2, M=1, T=-2), 'IFCFORCEMEASURE': _si(L=1, M=1, T=-2), 'IFCFREQUENCYMEASURE': _si(T=-1),
    'IFCHEATFLUXDENSITYMEASURE': _si(M=1, T=-3), 'IFCHEATINGVALUEMEASURE': _si(L=2, T=-2, per=['mass']), 'IFCILLUMINANCEMEASURE': _si(L=-2, J=1),
    'IFCINDUCTANCEMEASURE': _si(L=2, M=1, T=-2, I=-2), 'IFCINTEGERCOUNTRATEMEASURE': _si(T=-1), 'IFCIONCONCENTRATIONMEASURE': None,
    'IFCISOTHERMALMOISTURECAPACITYMEASURE': _si(L=3, M=-1), 'IFCKINEMATICVISCOSITYMEASURE': _si(L=2, T=-1), 'IFCLENGTHMEASURE': _si(L=1),
    'IFCLINEARFORCEMEASURE': _si(M=1, T=-2), 'IFCLINEARMOMENTMEASURE': _si(L=1, M=1, T=-2), 'IFCLINEARSTIFFNESSMEASURE': _si(M=1, T=-2),
    'IFCLINEARVELOCITYMEASURE': _si(L=1, T=-1), 'IFCLUMINOUSFLUXMEASURE': _si(J=1), 'IFCLUMINOUSINTENSITYDISTRIBUTIONMEASURE': None,
    'IFCLUMINOUSINTENSITYMEASURE': _si(J=1), 'IFCMAGNETICFLUXDENSITYMEASURE': _si(M=1, T=-2, I=-1), 'IFCMAGNETICFLUXMEASURE': _si(L=2, M=1, T=-2, I=-1),
    'IFCMASSDENSITYMEASURE': _si(L=-3, M=1), 'IFCMASSFLOWRATEMEASURE': _si(M=1, T=-1), 'IFCMASSMEASURE': _si(M=1), 'IFCMASSPERLENGTHMEASURE': _si(L=-1, M=1),
    'IFCMODULUSOFELASTICITYMEASURE': _si(L=-1, M=1, T=-2), 'IFCMODULUSOFLINEARSUBGRADEREACTIONMEASURE': _si(L=-1, M=1, T=-2),
    'IFCMODULUSOFROTATIONALSUBGRADEREACTIONMEASURE': _si(L=1, M=1, T=-2), 'IFCMODULUSOFSUBGRADEREACTIONMEASURE': _si(L=-2, M=1, T=-2),
    'IFCMOISTUREDIFFUSIVITYMEASURE': _si(L=2, T=-1), 'IFCMOLECULARWEIGHTMEASURE': _si(M=1, N=-1), 'IFCMOMENTOFINERTIAMEASURE': _si(L=4),
    'IFCMONETARYMEASURE': None, 'IFCNONNEGATIVELENGTHMEASURE': _si(L=1), 'IFCNORMALISEDRATIOMEASURE': _si(), 'IFCNUMERICMEASURE': None,
    'IFCPHMEASURE': _si(), 'IFCPLANARFORCEMEASURE': _si(L=-1, M=1, T=-2), 'IFCPLANEANGLEMEASURE': _si(), 'IFCPOSITIVELENGTHMEASURE': _si(L=1),
    'IFCPOSITIVEPLANEANGLEMEASURE': _si(), 'IFCPOSITIVERATIOMEASURE': _si(), 'IFCPOWERMEASURE': _si(L=2, M=1, T=-3),
    'IFCPRESSUREMEASURE': _si(L=-1, M=1, T=-2), 'IFCRADIOACTIVITYMEASURE': _si(T=-1), 'IFCRATIOMEASURE': _si(),
    'IFCROTATIONALFREQUENCYMEASURE': _si(T=-1), 'IFCROTATIONALMASSMEASURE': _si(L=2, M=1), 'IFCROTATIONALSTIFFNESSMEASURE': _si(L=2, M=1, T=-2),
    'IFCSECTIONALAREAINTEGRALMEASURE': _si(L=5), 'IFCSECTIONMODULUSMEASURE': _si(L=3), 'IFCSHEARMODULUSMEASURE': _si(L=-1, M=1, T=-2),
    'IFCSOLIDANGLEMEASURE': _si(), 'IFCSOUNDPOWERLEVELMEASURE': _si(), 'IFCSOUNDPOWERMEASURE': _si(L=2, M=1, T=-3), 'IFCSOUNDPRESSURELEVELMEASURE': _si(),
    'IFCSOUNDPRESSUREMEASURE': _si(L=-1, M=1, T=-2), 'IFCSPECIFICHEATCAPACITYMEASURE': _si(L=2, T=-2, K=-1, per=['mass']),
    'IFCTEMPERATUREGRADIENTMEASURE': _si(L=-1, K=1), 'IFCTEMPERATURERATEOFCHANGEMEASURE': _si(T=-1, K=1),
    'IFCTHERMALADMITTANCEMEASURE': _si(M=1, T=-3, K=-1), 'IFCTHERMALCONDUCTIVITYMEASURE': _si(L=1, M=1, T=-3, K=-1),
    'IFCTHERMALEXPANSIONCOEFFICIENTMEASURE': _si(K=-1), 'IFCTHERMALRESISTANCEMEASURE': _si(M=-1, T=3, K=1),
    'IFCTHERMALTRANSMITTANCEMEASURE': _si(M=1, T=-3, K=-1), 'IFCTHERMODYNAMICTEMPERATUREMEASURE': _si(K=1), 'IFCTIMEMEASURE': _si(T=1),
    'IFCTORQUEMEASURE': _si(L=2, M=1, T=-2), 'IFCVAPORPERMEABILITYMEASURE': _si(T=1, per=['mass']), 'IFCVOLUMEMEASURE': _si(L=3),
    'IFCVOLUMETRICFLOWRATEMEASURE': _si(L=3, T=-1), 'IFCWARPINGCONSTANTMEASURE': _si(L=6), 'IFCWARPINGMOMENTMEASURE': _si(L=3, M=1, T=-2),
}


def _free_of(dimension, index):
    """The measures whose unit holds no `dimension` (mass, time, temperature: exponent `index`); a measure not listed, or of no
    fixed dimension, is taken to hold it, so a project unit of it other than the SI base unit refuses the measure (P10-134)."""
    return frozenset(m for m, entry in _MEASURE_DIMENSIONS.items() if entry is not None and entry[0][index] == 0 and dimension not in entry[1])


# A difference of temperature, as in a thermal transmittance, holds the temperature: only an absolute temperature tells degrees
# Celsius from kelvin, but a millikelvin scales both.
_MASS_FREE = _free_of('mass', 1)
_TIME_FREE = _free_of('time', 2)
_TEMPERATURE_FREE = _free_of('temperature', 4)

_TEMPERATURE = 'IFCTHERMODYNAMICTEMPERATUREMEASURE'
# The unit types of mass, time and temperature, their measure, their SI base unit (name, prefix) and the measures free of them.
# A project that gives one of them that unit, and no other of its type anywhere (also inside a derived unit), has its measure
# in SI whatever its other units are (millimetres, feet, degrees; P10-133). Any other unit of that type (a gram, a pound, a
# millikelvin, a kilosecond, a context-dependent unit) refuses the measures that may hold it (P10-134); the project's own unit of
# that type converts its measure through its prefix or conversion factor, as a foot is, or refuses it (P10-135).
_BASE_DIMENSIONS = {'MASSUNIT': ('IFCMASSMEASURE', 'GRAM', 'KILO', _MASS_FREE), 'TIMEUNIT': ('IFCTIMEMEASURE', 'SECOND', None, _TIME_FREE),
                    'THERMODYNAMICTEMPERATUREUNIT': (_TEMPERATURE, 'KELVIN', None, _TEMPERATURE_FREE)}
_BASE_MEASURES = {measure: unit_type for unit_type, (measure, *_) in _BASE_DIMENSIONS.items()}
# The measures a plain-number attribute is converted as, also through a defined type over one of them (P10-136).
_CONVERTED_MEASURES = frozenset(_SCALED_MEASURES) | frozenset(_BASE_MEASURES)
# Attributes typed as an absolute temperature that hold a difference of temperatures, the same in kelvin and in degrees Celsius
# and converted by the factor alone of a conversion-based unit (P10-136, P10-137): the uniform and the non-uniform temperature
# changes of a structural load. Properties typed as a temperature are all read as absolute, whatever their name.
_DELTA_T = ('DeltaTConstant', 'DeltaTY', 'DeltaTZ')  # IFC4 and IFC4X3
_DELTA_T_IFC2X3 = ('DeltaT_Constant', 'DeltaT_Y', 'DeltaT_Z')  # the same attributes in IFC2X3
_TEMPERATURE_DIFFERENCES = {'IfcStructuralLoadTemperature': _DELTA_T + _DELTA_T_IFC2X3}
# The SI unit names of those unit types, for an IfcSIUnit inside a derived unit whatever UnitType it was given.
_BASE_NAMES = {'GRAM': 'MASSUNIT', 'SECOND': 'TIMEUNIT', 'KELVIN': 'THERMODYNAMICTEMPERATUREUNIT', 'DEGREE_CELSIUS': 'THERMODYNAMICTEMPERATUREUNIT'}

# The dimensional exponents (length, mass, time, current, temperature, substance, luminous intensity) of each unit type a
# conversion-based unit may be converted in, and how many conversion-based units may lead to the SI unit.
_EXPONENTS = ('LengthExponent', 'MassExponent', 'TimeExponent', 'ElectricCurrentExponent', 'ThermodynamicTemperatureExponent',
              'AmountOfSubstanceExponent', 'LuminousIntensityExponent')
_DIMENSIONS = {'LENGTHUNIT': (1, 0, 0, 0, 0, 0, 0), 'AREAUNIT': (2, 0, 0, 0, 0, 0, 0), 'VOLUMEUNIT': (3, 0, 0, 0, 0, 0, 0),
               'PLANEANGLEUNIT': (0, 0, 0, 0, 0, 0, 0), 'MASSUNIT': (0, 1, 0, 0, 0, 0, 0), 'TIMEUNIT': (0, 0, 1, 0, 0, 0, 0),
               'THERMODYNAMICTEMPERATUREUNIT': (0, 0, 0, 0, 1, 0, 0)}
# A factor typed IfcThermodynamicTemperatureMeasure (see _FACTOR_MEASURES) is accepted only as a scale, how many kelvin one
# step of the unit is: never as an absolute temperature, which would need a start from absolute zero (P10-138).
# A plain conversion-based temperature unit converts only a temperature difference: its factor (5/9 K for degrees Fahrenheit,
# which IFC2X3 can only write without its offset) says nothing of where the scale starts, so an absolute temperature in it is
# refused (P10-135 review); a difference needs no start (P10-137). An IfcConversionBasedUnitWithOffset of offset zero over the
# kelvin (degrees Rankine) says that it starts at absolute zero, so an absolute temperature in it is converted by its factor too
# (P10-139). A unit with a non-zero offset is refused for that offset as any other is.
_CONVERSION_DEPTH = 3
# The types a ConversionFactor's ValueComponent may have: a unitless number (Revit writes IfcRatioMeasure), or the measure of
# the unit type converted. Any other measure (a length factor of a square foot, a mass factor of a foot) is refused.
_FACTOR_NUMBERS = {'IFCRATIOMEASURE', 'IFCPOSITIVERATIOMEASURE', 'IFCNORMALISEDRATIOMEASURE', 'IFCREAL', 'IFCNUMERICMEASURE'}
_FACTOR_MEASURES = {'LENGTHUNIT': {'IFCLENGTHMEASURE', 'IFCPOSITIVELENGTHMEASURE', 'IFCNONNEGATIVELENGTHMEASURE'},
                    'AREAUNIT': {'IFCAREAMEASURE'}, 'VOLUMEUNIT': {'IFCVOLUMEMEASURE'},
                    'PLANEANGLEUNIT': {'IFCPLANEANGLEMEASURE', 'IFCPOSITIVEPLANEANGLEMEASURE'}, 'MASSUNIT': {'IFCMASSMEASURE'},
                    'TIMEUNIT': {'IFCTIMEMEASURE'}, 'THERMODYNAMICTEMPERATUREUNIT': {'IFCTHERMODYNAMICTEMPERATUREMEASURE'}}


def _si_factor(unit, unit_type, base_name, power, label, depth=0):
    """How many SI units (`base_name`, a `unit_type`) one `unit` is worth, or IFC_UNSUPPORTED_UNIT.

    An IfcSIUnit of that name gives its prefix; an IfcConversionBasedUnit (foot, square foot, degree, pound, hour) of the same unit type and
    dimensions gives its ConversionFactor: a positive finite number, unitless or a measure of that unit type, times its
    UnitComponent, which is read the same way, at most _CONVERSION_DEPTH conversion-based units deep (so a cycle ends). An
    IfcConversionBasedUnitWithOffset whose ConversionOffset is zero is the same unit and is read the same way (P10-138).
    Anything else is refused."""
    def refuse(why):
        raise IdsError('IFC_UNSUPPORTED_UNIT', f'{label}: {unit_type} {unit.is_a()} cannot be converted to SI: {why}')
    if _attr(unit, 'UnitType') != unit_type:
        # A monetary unit has none (P10-140).
        refuse(f'its unit type is {_attr(unit, "UnitType")}' if _attr(unit, 'UnitType') is not None else 'it has no unit type')
    if unit.is_a('IfcSIUnit'):
        if _attr(unit, 'Name') != base_name:
            refuse(f'it is not the {base_name}')
        return _PREFIX.get(_attr(unit, 'Prefix'), 1.0) ** power
    only = 'only SI and conversion-based units without offset (or with an offset of zero) are converted'
    if unit.is_a('IfcConversionBasedUnitWithOffset') and not _zero_offset(unit):
        # The refusal names this unit.
        # This holds when a project unit of offset zero is given only through it (P10-142).
        # A missing, not-a-number, infinite, boolean or text offset is said in words (P10-143, P10-144).
        # A numpy or Decimal offset is worded as its Python counterpart (P10-145).
        # A finite one is written as a plain number, a long one shortened (P10-146).
        raise IdsError('IFC_UNSUPPORTED_UNIT', f'{label}: {unit_type} {unit.is_a()} {_attr(unit, "Name")!r} cannot be converted to SI: '
                                               f'its ConversionOffset is {_offset_words(_attr(unit, "ConversionOffset"))}; {only}')
    if not unit.is_a('IfcConversionBasedUnit') or unit_type not in _DIMENSIONS:
        refuse(only)
    if depth >= _CONVERSION_DEPTH:
        refuse(f'more than {_CONVERSION_DEPTH} conversion-based units lead to SI')
    dimensions = _attr(unit, 'Dimensions')
    if dimensions is not None and tuple(_attr(dimensions, name) for name in _EXPONENTS) != _DIMENSIONS[unit_type]:
        refuse('its dimensions are not those of its unit type')
    factor = _attr(unit, 'ConversionFactor')
    component_value = _attr(factor, 'ValueComponent') if factor is not None else None
    if hasattr(component_value, 'is_a') and component_value.is_a().upper() not in _FACTOR_NUMBERS | _FACTOR_MEASURES[unit_type]:
        refuse('its conversion factor is neither a unitless number nor a measure of its unit type')
    value = getattr(component_value, 'wrappedValue', component_value)  # a bare number, as a reader may give, is unitless
    component = _attr(factor, 'UnitComponent') if factor is not None else None
    if not _is_number(value) or not math.isfinite(value) or value <= 0 or component is None:
        refuse('its conversion factor is not a positive finite number of another unit')
    scale = value * _si_factor(component, unit_type, base_name, power, label, depth + 1)
    if not math.isfinite(scale) or scale <= 0:
        refuse('its conversion factor is out of range')
    return scale


def _numpy_type(value):
    """The class name numpy gives a numpy scalar (float32, int64, bool), or '' for any other value."""
    return type(value).__name__ if type(value).__module__.split('.')[0] == 'numpy' else ''


def _offset_number(offset):
    """Whether a ConversionOffset is a number: a Python, numpy or Decimal number, never a boolean (np.False_ equals 0 too)."""
    if isinstance(offset, Decimal) or _is_number(offset):
        return True
    return _numpy_type(offset).startswith(('float', 'longdouble', 'int', 'uint'))


def _offset_words(offset):
    """A non-zero ConversionOffset as a refusal says it: 'missing', 'not a number', 'infinite' or 'minus infinite', a boolean or a
    text as such (P10-144), or the value and 'not zero'. A numpy boolean or float and a Decimal are worded as their Python
    counterparts, and an integer is read at any size, even one too large for a float (P10-145). A finite number of any of these
    types is written plainly (-459.67, never np.float32(-459.67) or Decimal('-459.67')) up to 30 digits; a longer one is shortened
    to its first three (about 1e400; P10-146), an integer sized from its bit_length first (P10-147)."""
    if offset is None:
        return 'missing'
    numpy_type = _numpy_type(offset)
    if isinstance(offset, bool) or numpy_type in ('bool', 'bool_'):
        return 'a boolean, not a number'
    if isinstance(offset, str):
        return 'a text, not a number'
    if isinstance(offset, Decimal):  # its own test: float() would make Decimal('1e400') infinite and refuse a signalling NaN
        nan, infinite = offset.is_nan(), offset.is_infinite()
    elif isinstance(offset, float) or numpy_type.startswith(('float', 'longdouble')):  # compared in its own precision
        nan, infinite = offset != offset, not offset != offset and offset in (math.inf, -math.inf)
    else:  # an integer (10**400 overflows math.isnan) or another value is written as itself
        nan = infinite = False
    if nan:
        return 'not a number'
    if infinite:
        return 'infinite' if offset > 0 else 'minus infinite'
    if not _offset_number(offset):
        return f'{offset!r}, not zero'
    return f'{_plain_number(offset)}, not zero'


def _plain_number(number):
    """A finite number as a reader writes it: str() of it (-459.67, 1.50, 1E+400), or 'about' its first three digits when it
    has more than 30 (about 1e400, about 1.23e48, about 0.123). An integer is sized from its bit_length before it is converted:
    one of more than 100 bits has more than 30 digits and is read from its leading digits alone, so 10**(10**6) is worded at once
    (a full Decimal of it takes seconds, and str() refuses more than 4300 digits); a shorter one is read through Decimal (P10-147)."""
    wide = isinstance(number, int) and number.bit_length() > 100  # 2**100 has 31 digits
    if wide:
        exact = _leading_digits(number)
    elif isinstance(number, int):
        exact = Decimal(number)
    else:
        try:
            exact = Decimal(str(number))
        except ArithmeticError:  # a number Decimal cannot read is written as str() writes it
            return str(number)
    if not wide and len(exact.as_tuple().digits) <= 30:
        return str(exact) if isinstance(number, int) else str(number)
    mantissa, exponent = format(exact, '.2e').split('e')
    mantissa, exponent = mantissa.rstrip('0').rstrip('.') if '.' in mantissa else mantissa, int(exponent)
    if -5 < exponent < 3:  # small enough to write without an exponent
        return f"about {format(Decimal(f'{mantissa}e{exponent}'), 'f')}"
    return f'about {mantissa}e{exponent}'


_TO_NEAREST = (ROUND_HALF_EVEN, ROUND_HALF_UP, ROUND_HALF_DOWN)  # the roundings near a half is hard for
_NEAR_HALF = ('5' + '0' * 46, '4' + '9' * 46)  # digits 4 to 50 for which the 80 digits may round to the nearest otherwise
_NEAR_BOUNDARY = ('0' * 47, '9' * 47)  # the same for the other roundings, which a three-digit boundary is hard for


def _leading_digits(integer):
    """An integer of more than 30 digits as a Decimal that rounds to three digits exactly as the integer does and has the same
    exponent, without computing the integer's own digits (P10-147).

    It is first read from its top 200 bits times a power of two, to 80 digits (P10-148): a few milliseconds even for 2**(10**7).
    Those 80 digits are off by far less than one in 10**50, so they round as the integer does under any rounding unless the
    digits after the third are within that of a half (5000… or 4999…) under a rounding to the nearest, or of a three-digit
    boundary (000… or 999…, as 10**k is) under another (P10-149; until then every integer took the exact path under those).
    Only then is the exact path taken: six to eight leading digits, then a 1 if any digit after them is not 0. They come from a
    divmod of the integer shifted right by `shift` bits by 5**shift, half the time of a divmod by 10**shift (P10-149): the
    integer's low `shift` bits only add a fraction under 1 before the division by 2**shift, so they change the remainder alone."""
    magnitude = abs(integer)
    drop = max(magnitude.bit_length() - 200, 0)
    if drop:
        with localcontext(Context(prec=80, Emax=MAX_EMAX, Emin=MIN_EMIN)):
            near = Decimal(magnitude >> drop) * Decimal(2) ** drop
        tail = ''.join(map(str, near.as_tuple().digits[3:50]))
        if tail not in (_NEAR_HALF if getcontext().rounding in _TO_NEAREST else _NEAR_BOUNDARY):
            return near.copy_negate() if integer < 0 else near
    shift = max(int(math.log10(magnitude)) - 6, 0)  # math.log10 reads an integer of any size; off by one at most
    head, rest = divmod(magnitude >> shift, 5 ** shift)
    sticky = '1' if rest or magnitude & ((1 << shift) - 1) else ''
    return Decimal(f"{'-' if integer < 0 else ''}{head}{sticky}E{shift - len(sticky)}")


def _zero_offset(unit):
    """Whether `unit` is an IfcConversionBasedUnitWithOffset whose ConversionOffset is zero: 0, 0.0 or -0.0, also as a numpy
    float or integer (np.float32(0.0), np.float16(-0.0)) or a Decimal (Decimal(0), Decimal('-0'), Decimal('0E+5')), which
    until P10-146 were refused as not zero, or a Fraction (Fraction(0)), refused until P10-147; never a boolean."""
    offset = _attr(unit, 'ConversionOffset')
    if not unit.is_a('IfcConversionBasedUnitWithOffset'):
        return False
    if isinstance(offset, Fraction):  # only its zero is read: any other Fraction stays refused and worded as before (P10-147)
        return offset == 0
    if not _offset_number(offset):
        return False
    return offset.is_zero() if isinstance(offset, Decimal) else bool(offset == 0)  # a Decimal NaN, even signalling, is no zero


def _no_absolute_zero(unit):
    """The unit, `unit` or one of its factors is given in, that says nothing of where its scale starts, or None.

    An IfcConversionBasedUnitWithOffset of offset zero starts where its factor's unit starts, which is read in turn; an IfcSIUnit,
    a unit with a non-zero offset or a unit of another type than a temperature (an IfcDerivedUnit, an IfcMonetaryUnit, which has
    none) ends the walk with None, for _si_factor to convert or refuse (a degree Celsius, an offset, the unit type; P10-140).
    Any other temperature unit (a plain conversion-based or a context-dependent unit) gives no offset from absolute zero (P10-139)."""
    for _ in range(_CONVERSION_DEPTH + 1):
        if unit is None or unit.is_a('IfcSIUnit') or (unit.is_a('IfcConversionBasedUnitWithOffset') and not _zero_offset(unit)):
            return None
        if _attr(unit, 'UnitType') != 'THERMODYNAMICTEMPERATUREUNIT':
            return None
        if not _zero_offset(unit):
            return unit
        factor = _attr(unit, 'ConversionFactor')
        unit = _attr(factor, 'UnitComponent') if factor is not None else None
    return None  # deeper than _si_factor reads: it refuses


def _may_hold(kind, unit_type):
    """Whether a measure may hold the dimension of `unit_type` (mass, time or temperature): it is not known to be free of it."""
    return kind.endswith('MEASURE') and kind not in _SCALED_MEASURES and kind not in _UNITLESS and kind not in _BASE_DIMENSIONS[unit_type][3]


# Attribute types that carry no unit: a plain-number attribute of one of them (IfcMapConversion.Scale, the factors of
# IfcMapConversionScaled, a ratio) is compared as stored in any project. IfcParameterValue (a trimming parameter may be an angle),
# IfcMonetaryMeasure (a currency) and IfcNumericMeasure (the value of an IfcQuantityNumber, whose unit may be implied) are not
# among them (P10-134).
_UNITLESS_ATTRIBUTES = _UNITLESS - {'IFCPARAMETERVALUE', 'IFCMONETARYMEASURE', 'IFCNUMERICMEASURE'}
# Numbers whose type says nothing of their dimension: as stored only in a project whose every unit is an SI base unit.
_ANY_DIMENSION = {'IFCPARAMETERVALUE', 'IFCNUMERICMEASURE'}


# The measures whose unit type has another name than theirs, in IfcUnitEnum and IfcDerivedUnitEnum of every schema.
_UNIT_TYPES = {'IFCTHERMALCONDUCTIVITYMEASURE': 'THERMALCONDUCTANCEUNIT', 'IFCSECTIONALAREAINTEGRALMEASURE': 'SECTIONAREAINTEGRALUNIT'}


def _unit_type(kind):
    """The UnitType of the units a measure is given in: LENGTHUNIT for IFCPOSITIVELENGTHMEASURE."""
    return _UNIT_TYPES.get(kind) or re.sub('^(POSITIVE|NONNEGATIVE)', '', kind[len('IFC'):-len('MEASURE')]) + 'UNIT'


# IfcPhysicalSimpleQuantity -> (attribute with its value, measure type of that attribute)
_QUANTITIES = {
    'IfcQuantityLength': ('LengthValue', 'IfcLengthMeasure'),
    'IfcQuantityArea': ('AreaValue', 'IfcAreaMeasure'),
    'IfcQuantityVolume': ('VolumeValue', 'IfcVolumeMeasure'),
    'IfcQuantityCount': ('CountValue', 'IfcCountMeasure'),
    'IfcQuantityWeight': ('WeightValue', 'IfcMassMeasure'),
    'IfcQuantityTime': ('TimeValue', 'IfcTimeMeasure'),
}


# Entities whose numeric values are in a unit of their own when they give one, and the attribute that gives it.
_OWN_UNITS = (('IfcPropertySingleValue', 'Unit'), ('IfcPropertyBoundedValue', 'Unit'), ('IfcPhysicalSimpleQuantity', 'Unit'),
              ('IfcMeasureWithUnit', 'UnitComponent'))


class _QuantityValue:
    """The value of a simple quantity in the form of a property's NominalValue: a number that knows its measure type."""

    def __init__(self, quantity):
        attribute, self._measure = _QUANTITIES[quantity.is_a()]
        self.wrappedValue = _attr(quantity, attribute)

    def is_a(self):
        return self._measure


def _project_units(model):
    for project in model.by_type('IfcProject'):
        assignment = _attr(project, 'UnitsInContext')
        return list(_attr(assignment, 'Units') or ()) if assignment is not None else []
    return []


class _Units:
    """IDS 1.0 compares numeric measures in SI units; convert or fail closed."""

    def __init__(self, units):
        self.units = units
        self.given = {_attr(u, 'UnitType') for u in units}
        self.deviant = set()  # mass, time and temperature unit types with a unit, anywhere, other than their SI base unit
        self.inside = set()  # those of them with such a unit inside a derived unit
        self.outside = set()  # those of them with such a unit among the project units themselves
        self.celsius = False  # degrees Celsius anywhere: SI, but not from zero kelvin, so only an absolute temperature differs
        # Every unit is an SI base unit, apart from those of mass, time and temperature, which only concern the measures that hold them.
        self.si_base = all([self._scan(u) for u in units])  # a list: every unit is scanned
        # An absolute temperature is in degrees Celsius when the project gives them as its temperature unit, or has them inside a
        # derived unit and no kelvin of its own; inside a derived unit beside the kelvin they measure a difference (P10-135).
        temperatures = [u for u in units if _attr(u, 'UnitType') == 'THERMODYNAMICTEMPERATUREUNIT']
        names = [_attr(u, 'Name') if u.is_a('IfcSIUnit') else None for u in temperatures]
        self.celsius_absolute = 'DEGREE_CELSIUS' in names or (self.celsius and 'KELVIN' not in names)
        # A number of any dimension is SI as stored in a project wholly in SI base units; degrees Celsius only inside a derived unit
        # beside the kelvin measure differences, as kelvin do, so they leave it compared (P10-136).
        self.plain = self.si_base and not self.deviant and not self.celsius_absolute

    def _scan(self, unit, inside=False):
        """Whether `unit` is an SI base unit, alone or derived from such units, leaving those of mass, time and temperature to
        self.deviant, self.inside and self.celsius."""
        if unit.is_a('IfcDerivedUnit'):
            return all([self._scan(e.Unit, True) for e in _attr(unit, 'Elements') or ()])
        name = _attr(unit, 'Name') if unit.is_a('IfcSIUnit') else None
        unit_type = _BASE_NAMES.get(name) or _attr(unit, 'UnitType')
        if unit_type in _BASE_DIMENSIONS:
            _, base, prefix, _ = _BASE_DIMENSIONS[unit_type]
            if name == 'DEGREE_CELSIUS' and _attr(unit, 'Prefix') is None:
                self.celsius = True
            elif name != base or _attr(unit, 'Prefix') != prefix:
                self.deviant.add(unit_type)
                (self.inside if inside else self.outside).add(unit_type)
            return True
        if unit.is_a('IfcSIUnit'):
            return _attr(unit, 'Prefix') is None
        return unit.is_a('IfcMonetaryUnit')

    def _as_stored(self, kind, difference=False):
        """Whether a number of measure `kind` is SI as stored. A mass, time or temperature measure is when no project unit of
        its type is anything but its SI base unit (the kilogram, the second, the kelvin; degrees Celsius refuse an absolute
        temperature unless they are only inside a derived unit beside the kelvin, and never a temperature `difference`) and the
        project gives it that unit or every other unit is an SI base unit (P10-133). Another unit of its type inside a derived
        unit (grams per cubic metre) leaves it alone when the project gives it its own unit, and refuses it otherwise (P10-136).
        Any other measure is when every project unit is an SI base unit, apart from mass, time and temperature units that it
        cannot hold (P10-134). A mass, time or temperature not SI as stored may still be converted: see _base_scale."""
        unit_type = _BASE_MEASURES.get(kind)
        if unit_type:
            if unit_type in self.outside or (unit_type in self.inside and unit_type not in self.given):
                return False
            if kind == _TEMPERATURE and self.celsius_absolute and not difference:
                return False
            return unit_type in self.given or self.si_base
        if not kind.endswith('MEASURE') or kind in _ANY_DIMENSION:
            return self.plain  # a bare REAL, an IfcNumericMeasure or an IfcParameterValue may hold any dimension
        return self.si_base and not any(_may_hold(kind, deviant) for deviant in self.deviant)

    def _base_scale(self, kind, label, difference=False):
        """How many kilograms, seconds or kelvin one stored unit of a mass, time or temperature measure `kind` is.

        1 when it is SI as stored; else the SI prefix or conversion factor of the project's one unit of its type, read as a foot
        is (a gram, a pound, a kilosecond, an hour, a millikelvin; P10-135).

        Refused when that unit cannot be converted (a context-dependent unit, a conversion-based unit with a non-zero offset or whose
        factor is not in the SI unit), when the project gives none or several, or when it gives none and a derived unit holds
        another unit of that type (P10-136).

        An absolute temperature is also refused in degrees Celsius and in a conversion-based unit that gives no offset from
        absolute zero: a plain IfcConversionBasedUnit, such as degrees Fahrenheit as IFC2X3 writes them, or one given in such a
        unit. An IfcConversionBasedUnitWithOffset of offset zero over the kelvin (degrees Rankine) starts at absolute zero and
        converts it by its factor; one with another offset (degrees Fahrenheit with their -459.67) is refused for that offset
        (P10-139). A temperature `difference` is not refused in those: degrees Celsius give it as kelvin do, and a
        conversion-based unit by its factor alone (P10-137)."""
        if self._as_stored(kind, difference):
            return 1.0
        unit_type = _BASE_MEASURES[kind]
        _, base, prefix, _ = _BASE_DIMENSIONS[unit_type]

        def refuse(why):
            raise IdsError('IFC_UNSUPPORTED_UNIT', f'{label}: the project gives {kind} no SI base unit, and it is not converted: {why}')
        given = [u for u in self.units if _attr(u, 'UnitType') == unit_type]
        if kind == _TEMPERATURE and self.celsius_absolute and not difference:
            refuse('degrees Celsius do not count from absolute zero')
        if unit_type in self.inside and not given:
            refuse(f'a derived unit holds a {unit_type} other than the {base}, and the project gives none of its own')
        if len(given) != 1:
            refuse(f'it assigns {"no" if not given else "more than one"} {unit_type}' + ('' if given else ' and not every other unit is an SI base unit'))
        unknown = _no_absolute_zero(given[0]) if kind == _TEMPERATURE and not difference else None
        if unknown is not None:
            named = f'{unknown.is_a()} {_attr(unknown, "Name")!r} gives no offset from absolute zero'
            start = '' if unknown is given[0] else f'{given[0].is_a()} {_attr(given[0], "Name")!r} starts where its factor\'s unit does, and '
            refuse(f'{start}{named}; only the kelvin, with any prefix, or a unit of offset zero over it is converted')
        scale = _si_factor(given[0], unit_type, base, 1, f'{label}: the project gives {kind} no SI base unit, and its unit')
        return scale / _PREFIX[prefix] if prefix else scale

    def _in_plain_metres(self):
        return any(u.is_a('IfcSIUnit') and _attr(u, 'Name') == 'METRE' and _attr(u, 'Prefix') is None for u in self.units)

    def _scale(self, unit_type, base_name, power, label):
        for unit in self.units:
            if _attr(unit, 'UnitType') == unit_type:
                return _si_factor(unit, unit_type, base_name, power, label)
        if self.units and not self._in_plain_metres():
            raise IdsError('IFC_UNSUPPORTED_UNIT', f'{label}: the project assigns units but no {unit_type}, and its length unit is not the metre')
        return 1.0

    def own_value(self, nominal, unit, label):
        """As property_value, but in `unit`, the value's own, when it has one: it replaces those of the project."""
        if unit is None or not _is_number(getattr(nominal, 'wrappedValue', None)):
            return self.property_value(nominal, label)
        kind = nominal.is_a().upper()
        if kind == 'IFCMONETARYMEASURE':
            if not unit.is_a('IfcMonetaryUnit') or _attr(unit, 'Currency') not in [_attr(u, 'Currency') for u in self.units if u.is_a('IfcMonetaryUnit')]:
                raise IdsError('IFC_UNSUPPORTED_UNIT', f'{label}: the unit of the value is not the currency of the project')
            return self.property_value(nominal, label)
        if kind.endswith('MEASURE') and kind not in _UNITLESS and _attr(unit, 'UnitType') != _unit_type(kind):
            raise IdsError('IFC_UNSUPPORTED_UNIT', f'{label}: the unit of the value is not a {_unit_type(kind)}')
        own = _Units([unit])
        if kind not in _SCALED_MEASURES and kind not in _BASE_MEASURES and (unit.is_a('IfcMonetaryUnit') or not own.plain):
            raise IdsError('IFC_UNSUPPORTED_UNIT', f'{label}: {kind} with a unit of its own that is not an SI base unit')
        return own.property_value(nominal, label)

    def property_value(self, nominal, label):
        raw = getattr(nominal, 'wrappedValue', None)
        if not _is_number(raw) or not hasattr(nominal, 'is_a'):
            return nominal
        kind = nominal.is_a().upper()
        if kind == 'IFCCOUNTMEASURE' and isinstance(raw, float) and raw.is_integer() and abs(raw) < 2 ** 53:
            return int(raw)  # a NUMBER before IFC4X3, so whole counts are stored as reals there
        if kind in _SCALED_MEASURES:
            return raw * self._scale(*_SCALED_MEASURES[kind], label)
        if kind in _BASE_MEASURES:
            return raw * self._base_scale(kind, label)
        if kind in _UNITLESS or not kind.endswith('MEASURE') or self._as_stored(kind):
            return raw
        raise self._no_base_unit(kind, label)

    def _no_base_unit(self, kind, label):
        return IdsError('IFC_UNSUPPORTED_UNIT', f'{label}: the project gives {kind or "a plain number"} no SI base unit, and it is not converted')

    def _map_value(self, element, raw, measure, label):
        """A length of a coordinate operation (Eastings, Height, ...) is in the MapUnit of its target CRS, not the project unit."""
        target = _attr(element, 'TargetCRS')
        unit = _attr(target, 'MapUnit') if target is not None else None
        if _SCALED_MEASURES[measure][0] != 'LENGTHUNIT':
            raise IdsError('IFC_UNSUPPORTED_UNIT', f'{label}: {measure} of {element.is_a()} is not converted')
        if unit is None:
            if self.si_base and (not self.units or self._in_plain_metres()):
                return raw
            raise IdsError('IFC_UNSUPPORTED_UNIT', f'{label}: {element.is_a()} gives no MapUnit and the project is not in plain SI units')
        return raw * _si_factor(unit, 'LENGTHUNIT', 'METRE', 1, f'{label}: the MapUnit')

    def attribute_value(self, element, name, raw, kind, label):
        """The value of attribute `name` of `element`, in SI units, or IFC_UNSUPPORTED_UNIT.

        A value that knows its measure type (NominalValue, a bound, ValueComponent: a member of a select such as IfcValue) or the
        value of a simple quantity is converted as a property value is, in the unit of its own entity when it has one. Any other
        number carries no unit of its own; `kind` gives its declared type in the schema: a length, area, volume or plane-angle
        measure is in the project unit of that measure and converted as a property of that type is; any other number is only
        compared in a project in plain SI units, or, for a mass, time or temperature, converted from the project unit of its type
        (P10-133, P10-135)."""
        if element.is_a('IfcCoordinateOperation'):
            measure = raw.is_a().upper() if _is_number(getattr(raw, 'wrappedValue', None)) and hasattr(raw, 'is_a') else kind() if _is_number(raw) else None
            if measure in _SCALED_MEASURES:
                return self._map_value(element, getattr(raw, 'wrappedValue', raw), measure, label)
        quantity = _QUANTITIES.get(element.is_a())
        if quantity and name == quantity[0] and _is_number(raw):
            raw = _QuantityValue(element)
        elif _is_number(raw) and element.is_a('IfcPhysicalSimpleQuantity') and _attr(element, 'Unit') is not None:
            # IfcQuantityNumber of IFC4X3 names no measure type, so its own unit cannot be applied (the property facet refuses it too).
            raise IdsError('IFC_UNSUPPORTED_UNIT', f'{label}: {element.is_a()} with a unit of its own is not converted')
        if _is_number(getattr(raw, 'wrappedValue', None)) and hasattr(raw, 'is_a'):
            own = next((_attr(element, unit) for owner, unit in _OWN_UNITS if element.is_a(owner)), None)
            return self.own_value(raw, own, label)
        if _is_number(raw) and kind() in _SCALED_MEASURES:
            return raw * self._scale(*_SCALED_MEASURES[kind()], label)
        if _is_number(raw) and kind() in _BASE_MEASURES:
            difference = kind() == _TEMPERATURE and any(element.is_a(owner) and name in names for owner, names in _TEMPERATURE_DIFFERENCES.items())
            return raw * self._base_scale(kind(), label, difference)
        if isinstance(raw, float) and kind() not in _UNITLESS_ATTRIBUTES and not self._as_stored(kind()):
            raise self._no_base_unit(kind(), label)
        return raw


def _property_sets(element):
    """Yield property definitions, type first so occurrence values can override."""
    kind = _type_object(element)
    if kind is not None:
        yield from _attr(kind, 'HasPropertySets') or ()
    for rel in _attr(element, 'IsDefinedBy') or ():
        if rel.is_a('IfcRelDefinesByProperties'):
            definition = rel.RelatingPropertyDefinition
            if isinstance(definition, (list, tuple)):
                yield from definition
            else:
                yield definition


def _names(item, members):
    """The name of a property or quantity and, for a complex one, of everything it holds in its `members` attribute."""
    pending, seen = [item], set()
    while pending:
        item = pending.pop()
        if item.id() not in seen:
            seen.add(item.id())
            yield item.Name
            pending += _attr(item, members) or ()


def _quantities(definition, name_rule):
    """Yield (name, value, own unit) for the quantities of an IfcElementQuantity whose name matches."""
    for quantity in _attr(definition, 'Quantities') or ():
        if not any(name_rule.matches(name) for name in _names(quantity, 'HasQuantities')):
            continue
        if quantity.is_a() not in _QUANTITIES:
            raise IdsError('IFC_UNSUPPORTED_PROPERTY_KIND', f'{quantity.is_a()} {definition.Name}.{quantity.Name} matched; only {list(_QUANTITIES)} are supported')
        yield quantity.Name, _QuantityValue(quantity), _attr(quantity, 'Unit')


def _single_values(definition, name_rule):
    """Yield (name, value, own unit) for the properties of an IfcPropertySet whose name matches."""
    for prop in definition.HasProperties or ():
        if not any(name_rule.matches(name) for name in _names(prop, 'HasProperties')):
            continue
        if not prop.is_a('IfcPropertySingleValue'):
            raise IdsError('IFC_UNSUPPORTED_PROPERTY_KIND', f'{prop.is_a()} {definition.Name}.{prop.Name} matched; only IfcPropertySingleValue is supported')
        yield prop.Name, prop.NominalValue, prop.Unit


def _properties(element, facet):
    """Return [(value, own unit)] for the properties and quantities whose names match the facet."""
    found = {}
    for definition in _property_sets(element):
        set_name = _attr(definition, 'Name')
        if not facet.parts['propertySet'].matches(set_name):
            continue
        if definition.is_a('IfcElementQuantity'):
            read = _quantities
        elif definition.is_a('IfcPropertySet'):
            read = _single_values
        else:
            raise IdsError('IFC_UNSUPPORTED_PROPERTY_KIND', f'{definition.is_a()} {set_name!r} matched; only IfcPropertySet and IfcElementQuantity are supported')
        for name, value, unit in read(definition, facet.parts['baseName']):
            found[(read, set_name, name)] = value, unit  # a property and a quantity of one name do not replace each other
    return [(value, unit) for value, unit in found.values() if _normalise(value) is not None]


def _classifications(element):
    refs = []
    sources = [element]
    kind = _type_object(element)
    if kind is not None:
        sources.append(kind)
    for source in sources:
        for rel in _attr(source, 'HasAssociations') or ():
            if not rel.is_a('IfcRelAssociatesClassification'):
                continue
            item = rel.RelatingClassification
            if item.is_a('IfcClassification'):
                refs.append((None, item.Name))
                continue
            identification = _attr(item, 'Identification') or _attr(item, 'ItemReference')
            system, seen = _attr(item, 'ReferencedSource'), 0
            while system is not None and system.is_a('IfcClassificationReference') and seen < 32:
                system, seen = _attr(system, 'ReferencedSource'), seen + 1
            refs.append((identification, _attr(system, 'Name') if system is not None else None))
    return refs


# Set entity -> (set name attribute, items attribute). Items carry Name/Category from IFC4 on.
_MATERIAL_SETS = {
    'IfcMaterialLayerSet': ('LayerSetName', 'MaterialLayers'),
    'IfcMaterialConstituentSet': ('Name', 'MaterialConstituents'),
    'IfcMaterialProfileSet': ('Name', 'MaterialProfiles'),
}
_MATERIAL_ITEMS = ('IfcMaterial', 'IfcMaterialLayer', 'IfcMaterialConstituent', 'IfcMaterialProfile')
_MATERIAL_USAGES = {
    'IfcMaterialLayerSetUsage': ('ForLayerSet',),
    'IfcMaterialProfileSetUsage': ('ForProfileSet', 'ForProfileEndSet'),  # the end set only exists on the tapering subtype
}


def _material_labels(material):
    """Names and categories of an IfcMaterialSelect and of everything it is made of."""
    for usage, attributes in _MATERIAL_USAGES.items():
        if material.is_a(usage):
            sets = [_attr(material, name) for name in attributes]
            return [label for s in sets if s is not None for label in _material_labels(s)]
    if material.is_a('IfcMaterialList'):
        labels, items = [], _attr(material, 'Materials')
    elif any(material.is_a(item) for item in _MATERIAL_ITEMS):
        # A layer, constituent or profile refers to its IfcMaterial; an IfcMaterial has no Material attribute.
        labels = [_attr(material, 'Name'), _attr(material, 'Category')]
        items = [_attr(material, 'Material')]
    else:
        for kind, (name, members) in _MATERIAL_SETS.items():
            if material.is_a(kind):
                labels, items = [_attr(material, name)], _attr(material, members)
                break
        else:
            raise IdsError('IFC_UNSUPPORTED_MATERIAL_KIND', f'{material.is_a()} is not a supported material definition')
    return labels + [label for item in items or () if item is not None for label in _material_labels(item)]


def _materials(element):
    """Material definitions of the occurrence or, only when it has none, of its type."""
    for source in (element, _type_object(element)):
        found = [rel.RelatingMaterial for rel in (_attr(source, 'HasAssociations') or () if source is not None else ())
                 if rel.is_a('IfcRelAssociatesMaterial') and rel.RelatingMaterial is not None]
        if found:
            return found
    return []


class _Wholes:
    """What each entity is part of. Read from the relationship entities, so inverse attribute names, which differ
    between IFC2X3 and IFC4, play no role."""

    def __init__(self, model):
        self._model = model
        self._direct = {}  # IFC relationship -> {part id: [whole]}
        self._ancestors = {}  # (relation, element id) -> [ancestor]

    def _edges(self, relationship, whole_name, parts_name):
        if relationship not in self._direct:
            edges = {}
            for rel in self._model.by_type(relationship):
                whole, parts = _attr(rel, whole_name), _attr(rel, parts_name)
                if whole is None or not parts:
                    raise IdsError('IFC_INVALID_RELATION', f'{rel.is_a()} #{rel.id()} lacks {whole_name if whole is None else parts_name}')
                for part in parts if isinstance(parts, (list, tuple)) else (parts,):
                    edges.setdefault(part.id(), []).append(whole)
            self._direct[relationship] = edges
        return self._direct[relationship]

    def ancestors(self, element, relation):
        """Every entity reached by following `relation` (None: any mix of relations) upwards, never the element itself."""
        key = relation, element.id()
        if key not in self._ancestors:
            walked = _PART_OF[relation] if relation else [step for steps in _PART_OF.values() for step in steps]
            edges = [self._edges(*step) for step in walked]
            seen, found, level = {element.id()}, [], [element]
            for depth in range(MAX_PART_OF_DEPTH + 1):
                above = {whole.id(): whole for part in level for e in edges for whole in e.get(part.id(), ()) if whole.id() not in seen}
                if not above:
                    break
                if depth == MAX_PART_OF_DEPTH:
                    raise IdsError('IFC_RELATION_TOO_DEEP', f'#{element.id()} is part of more than {MAX_PART_OF_DEPTH} nested levels')
                seen.update(above)
                level = list(above.values())
                found += level
            self._ancestors[key] = found
        return self._ancestors[key]


def _declaration(schema_name, name):
    """What an IFC schema declares under `name` (an entity, a defined type, ...), or None."""
    import ifcopenshell
    schema = ifcopenshell.ifcopenshell_wrapper.schema_by_name(schema_name)
    try:
        return schema.declaration_by_name(name)
    except Exception:  # ifcopenshell signals unknown names with varying types
        return None


def _entity(schema_name, name):
    declaration = _declaration(schema_name, name)
    return declaration.as_entity() or None if declaration else None  # None for a type such as IfcLabel


def _value_type(schema_name, name):
    """The name of a type a property value can have (a member of the IfcValue select, or of a select in it), or None."""
    pending = [_declaration(schema_name, 'IfcValue')]
    while pending:
        declaration = pending.pop()
        select = declaration.as_select_type()
        if select:
            pending += select.select_list()
        elif declaration.name().upper() == name:
            return declaration.name()
    return None


def _schema_name(model):
    return getattr(model, 'schema_identifier', model.schema)


def _attribute_type(model, element, name):
    """The declared type of an attribute in upper case, or '' when it is a plain number such as REAL. A defined type over a
    measure that the project unit converts (TYPE X = IfcLengthMeasure, or IfcMassMeasure, IfcTimeMeasure or
    IfcThermodynamicTemperatureMeasure; P10-136) reads as that measure."""
    for attribute in _entity(_schema_name(model), element.is_a()).all_attributes():
        if attribute.name() == name:
            named = attribute.type_of_attribute().as_named_type()
            if not named:
                return ''
            kind = declared = named.declared_type()
            while declared.name().upper() not in _CONVERTED_MEASURES and declared.as_type_declaration():
                named = declared.as_type_declaration().declared_type().as_named_type()
                if not named:
                    break
                declared = named.declared_type()
            return (declared if declared.name().upper() in _CONVERTED_MEASURES else kind).name().upper()
    return 'UNKNOWN MEASURE'


def _check_names(model, spec):
    """Refuse entity names and data types that can never be found: a prohibited or optional rule on them would pass without
    checking anything. One that only another listed IFC version has is fine: the file cannot hold any, so finding none is exact."""
    others = [v for v in spec.ifc_versions if v != normalise_schema(model.schema)]

    def declared(find, name, code, what):
        own = find(_schema_name(model), name)
        found = [own] if own else [d for d in (find(v, name) for v in others) if d]
        if not found:
            raise IdsError(code, f'{name or repr(name)} is not {what} of schema {model.schema}' + (f' nor of {others}' if others else ''))
        return found

    for facet in spec.applicability + spec.requirements:
        for name in facet.parts['name'].values if facet.kind in ('entity', 'partOf') else ():
            if all(e.is_abstract() for e in declared(_entity, name, 'IDS_UNKNOWN_ENTITY', 'an entity')):
                raise IdsError('IDS_UNSUPPORTED_FACET', f'<{facet.kind}> {name} is abstract and subtypes are not matched')
        if facet.data_type is not None:
            declared(_value_type, facet.data_type, 'IDS_UNKNOWN_DATA_TYPE', 'the type of a property value')


def _tree(entity):
    yield entity
    for subtype in entity.subtypes():
        yield from _tree(subtype)


@lru_cache(maxsize=None)
def _can_be_predefined(schema_name, class_name):
    """Whether the schema lets an element of a class have a PredefinedType, its own or that of a type object.

    No schema says which type classes define a class, so they are told by name: IfcWallType, with its subtypes, for an IfcWall
    (IfcDoorStyle for an IfcDoor). A class without one, such as IfcWallStandardCase, takes that of its nearest concrete supertype."""
    entity = _entity(schema_name, class_name)
    while entity:
        kinds = [k for k in (_entity(schema_name, entity.name() + end) for end in ('Type', 'Style')) if k]
        if any(a.name() == 'PredefinedType' for e in [entity] + [t for k in kinds for t in _tree(k)] for a in e.all_attributes()):
            return True
        entity = None if kinds else entity.supertype()
        if entity and entity.is_abstract():
            return False
    return False


def _is_entity(facet, item, schema_name):
    """Whether `item` is of the class and predefinedType that an entity facet, or the parent of a partOf, asks for."""
    if not facet.parts['name'].matches(item.is_a().upper()):
        return False
    if 'predefinedType' not in facet.parts:
        return True
    if not any(hasattr(i, 'PredefinedType') for i in (item, _type_object(item)) if i is not None):
        if facet.kind == 'entity' and _can_be_predefined(schema_name, item.is_a()):
            return False
        raise IdsError('IFC_UNSUPPORTED_PREDEFINED_TYPE', f'{item.is_a()} has no PredefinedType in this schema')
    rule = facet.parts['predefinedType']
    stored, effective = _predefined_type(item)
    if rule.matches(effective):
        return True
    if stored == 'USERDEFINED' and rule.matches(stored):
        raise IdsError('IDS_UNSUPPORTED_RESTRICTION', f'predefinedType {rule.describe()} only matches the word USERDEFINED of {item.is_a()} #{item.id()}, '
                       'which stands for the text in ObjectType or ElementType; ask for that text')
    return False


def _evaluate(facet, element, model, units, wholes, prohibited):
    """Return (present, satisfied, description) for one facet on one element.

    Of several matching properties or attributes all must satisfy the facet, but one is enough to break a prohibition."""
    parts = facet.parts
    enough = any if prohibited else all
    if facet.kind == 'entity':
        text = f"entity {parts['name'].describe()}" + (f" with predefinedType {parts['predefinedType'].describe()}" if 'predefinedType' in parts else '')
        return True, _is_entity(facet, element, _schema_name(model)), text
    if facet.kind == 'attribute':
        raw = [(n, _attr(element, n)) for n in parts['name'].values]
        present = [(n, v) for n, v in raw if v is not None and v != '' and v != ()]
        text = f"attribute {parts['name'].describe()}" + (f" = {parts['value'].describe()}" if 'value' in parts else '')
        if not present:
            return False, False, text
        # Lists, not generators: every value is converted, so one that cannot be is always refused.
        ok = enough(['value' not in parts or parts['value'].matches(units.attribute_value(element, n, v, lambda: _attribute_type(model, element, n), text))
                     for n, v in present])
        return True, ok, text
    if facet.kind == 'property':
        found = _properties(element, facet)
        text = f"property {parts['propertySet'].describe()}.{parts['baseName'].describe()}"
        if 'value' in parts:
            text += f" = {parts['value'].describe()}"
        if facet.data_type:
            text += f' ({facet.data_type})'
        if not found:
            return False, False, text
        results = []
        for nominal, unit in found:
            ok = not facet.data_type or (hasattr(nominal, 'is_a') and nominal.is_a().upper() == facet.data_type)
            if 'value' in parts:
                ok = parts['value'].matches(units.own_value(nominal, unit, text)) and ok
            results.append(ok)
        return True, enough(results), text
    if facet.kind == 'material':
        materials = _materials(element)
        text = 'material' + (f" {parts['value'].describe()}" if 'value' in parts else '')
        if not materials:
            return False, False, text
        ok = 'value' not in parts or any(parts['value'].matches(label) for m in materials for label in _material_labels(m))
        return True, ok, text
    if facet.kind == 'partOf':
        ancestors = wholes.ancestors(element, facet.relation)
        text = (f"partOf entity {parts['name'].describe()}" + (f" with predefinedType {parts['predefinedType'].describe()}" if 'predefinedType' in parts else '')
                + (f' through {facet.relation}' if facet.relation else ''))
        return bool(ancestors), any([_is_entity(facet, whole, _schema_name(model)) for whole in ancestors]), text
    refs = _classifications(element)
    if 'system' in parts:
        refs = [r for r in refs if parts['system'].matches(r[1])]
    text = 'classification' + (f" system {parts['system'].describe()}" if 'system' in parts else '') + (f" value {parts['value'].describe()}" if 'value' in parts else '')
    if not refs:
        return False, False, text
    ok = 'value' not in parts or any(parts['value'].matches(r[0]) for r in refs)
    return True, ok, text


def _requirement_failure(facet, element, model, units, wholes):
    present, satisfied, text = _evaluate(facet, element, model, units, wholes, facet.cardinality == 'prohibited')
    if facet.cardinality == 'required' and not satisfied:
        return f'required {text} ' + ('not satisfied' if present else 'missing')
    if facet.cardinality == 'prohibited' and satisfied:
        return f'prohibited {text} present'
    if facet.cardinality == 'optional' and present and not satisfied:
        return f'optional {text} present but not satisfied'
    return None


def _candidates(model, facets):
    entity = next(f for f in facets if f.kind == 'entity')
    found = {}
    for name in entity.parts['name'].values:
        if _entity(_schema_name(model), name):  # otherwise a class of another listed version, see _check_names
            for item in model.by_type(name, include_subtypes=False):
                found[item.id()] = item
    return [found[k] for k in sorted(found)]


def _failure(element, reason):
    return {'entity': element.is_a(), 'global_id': _attr(element, 'GlobalId'), 'step_id': element.id(), 'reason': reason}


def evaluate(document, model):
    """Evaluate a parsed IdsDocument against an open ifcopenshell model."""
    schema = normalise_schema(model.schema)
    units = _Units(_project_units(model))
    wholes = _Wholes(model)
    results = []
    for spec in document.specifications:
        entry = {'name': spec.name, 'identifier': spec.identifier, 'cardinality': spec.cardinality,
                 'ifc_versions': spec.ifc_versions, 'applicable_count': 0, 'status': 'pass', 'reason': None, 'failures': []}
        results.append(entry)
        if not any(v.upper() == schema for v in spec.ifc_versions):
            entry.update(status='skipped', reason=f'ifcVersion {spec.ifc_versions} does not include {schema}')
            continue
        _check_names(model, spec)
        applicable = [e for e in _candidates(model, spec.applicability)
                      if all(_evaluate(f, e, model, units, wholes, spec.cardinality == 'prohibited')[1] for f in spec.applicability)]
        entry['applicable_count'] = len(applicable)
        failures = []
        if spec.cardinality == 'prohibited':
            failures = [_failure(e, 'prohibited specification: entity matches applicability') for e in applicable]
        else:
            for element in applicable:
                for facet in spec.requirements:
                    reason = _requirement_failure(facet, element, model, units, wholes)
                    if reason:
                        failures.append(_failure(element, reason))
            if spec.cardinality == 'required' and not applicable:
                entry['reason'] = 'required specification has no applicable entities'
        failures.sort(key=lambda f: (f['global_id'] or '', f['step_id'], f['reason']))
        entry['failures'] = failures
        if failures or entry['reason']:
            entry['status'] = 'fail'
            entry['reason'] = entry['reason'] or f'{len(failures)} failing requirement(s)'
    counts = {'specifications': len(results), 'passed': sum(r['status'] == 'pass' for r in results),
              'failed': sum(r['status'] == 'fail' for r in results), 'skipped': sum(r['status'] == 'skipped' for r in results)}
    status, reason = 'pass', None
    if counts['failed']:
        status, reason = 'fail', f"{counts['failed']} specification(s) failed"
    elif counts['passed'] == 0:
        status, reason = 'fail', f'no specification applies to IFC schema {schema}'
    return status, reason, counts, results


def _digest(data):
    return hashlib.sha256(data).hexdigest()


def check(ids_path, ifc_path):
    """Check an IFC file against an IDS file; always return a report dict."""
    ids_path, ifc_path = Path(ids_path), Path(ifc_path)
    report = {'schema': REPORT_SCHEMA, 'ids': {'file': ids_path.name, 'sha256': None, 'title': None},
              'ifc': {'file': ifc_path.name, 'sha256': None}, 'ifc_schema': None, 'status': 'invalid', 'reason': None,
              'error': None, 'counts': {'specifications': 0, 'passed': 0, 'failed': 0, 'skipped': 0}, 'specifications': []}
    try:
        try:
            ids_bytes = ids_path.read_bytes()
        except OSError as exc:
            raise IdsError('IDS_UNREADABLE', exc.strerror or type(exc).__name__) from None
        report['ids']['sha256'] = _digest(ids_bytes)
        document = parse_ids(ids_bytes)
        report['ids']['title'] = document.title
        try:
            report['ifc']['sha256'] = _digest(ifc_path.read_bytes())
        except OSError as exc:
            raise IdsError('IFC_UNREADABLE', exc.strerror or type(exc).__name__) from None
        import ifcopenshell  # deferred so IDS parsing works without the IFC venv
        try:
            model = ifcopenshell.open(str(ifc_path))
        except Exception as exc:  # ifcopenshell raises several unrelated types
            raise IdsError('IFC_UNREADABLE', f'{type(exc).__name__}') from None
        report['ifc_schema'] = normalise_schema(model.schema)
        status, reason, counts, results = evaluate(document, model)
        report.update(status=status, reason=reason, counts=counts, specifications=results)
    except IdsError as exc:
        _invalidate(report, exc.code, exc.message)
    except Exception as exc:  # fail closed: never a traceback or a silent pass
        _invalidate(report, 'INTERNAL', f'unexpected {type(exc).__name__}')
    return report


def _invalidate(report, code, message):
    report.update(status='invalid', reason=message, error={'code': code, 'message': message},
                  counts={'specifications': 0, 'passed': 0, 'failed': 0, 'skipped': 0}, specifications=[])


EXIT_CODES = {'pass': 0, 'fail': 1, 'invalid': 2}


def render(report):
    return json.dumps(report, indent=2, sort_keys=True, ensure_ascii=False, allow_nan=False) + '\n'


def main(argv=None):
    parser = argparse.ArgumentParser(description='Check an IFC file against a supported IDS 1.0 subset.')
    parser.add_argument('ids')
    parser.add_argument('ifc')
    parser.add_argument('--output', help='also write the JSON report to this path')
    args = parser.parse_args(argv)
    try:
        report = check(args.ids, args.ifc)
        text = render(report)
    except Exception as exc:  # check() already fails closed; this guards rendering
        report = {'schema': REPORT_SCHEMA, 'specifications': []}
        _invalidate(report, 'INTERNAL', f'unexpected {type(exc).__name__}')
        text = render(report)
    if args.output:
        try:
            Path(args.output).write_text(text, encoding='utf-8')
        except OSError as exc:
            _invalidate(report, 'OUTPUT_UNWRITABLE', f'cannot write report: {exc.strerror or type(exc).__name__}')
            text = render(report)
    sys.stdout.write(text)
    return EXIT_CODES[report['status']]


if __name__ == '__main__':
    sys.exit(main())
