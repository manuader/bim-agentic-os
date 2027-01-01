"""P8-80: crossings of an arc of a trimmed circle in the outline of an opening are checked and refused.

- Before P8-80 `_crossings` never read circles, ellipses and their arcs, so an IfcArbitraryClosedProfileDef whose
  IfcCompositeCurve held an IfcTrimmedCurve on an IfcCircle bulging through one of its own straight segments was
  bounded (by its arc and points) though it crosses itself. Now an arc of a trimmed circle in the plane of the profile,
  trimmed by points, by parameters (angles in the plane angle unit) or both, either sense, on a turned circle too, is
  flattened into chords within half of 0.01% of the size of the outline, as a spline is, and read with the rules of
  P8-33: such an outline is refused (`whose arc of a circle crosses a straight segment`, near where).
- Outlines whose arc does not cross (a D, a segmental arch, a top rounded between two sides it is tangent to) are
  bounded by the same box as before.
- An arc crossing another arc, or a spline, is refused with its own wording (read through `_crossings` directly).
- The work: each chord is charged as a part; a D of a half circle over a chord of 1 spends 257 parts in `_crossings`.
- Still not read (pinned as bounded, a known gap): an IfcArcIndex arc of an IfcIndexedPolyCurve and an arc of a trimmed
  IfcEllipse, each bulging through a straight segment the same way; whole circles are not read either.

Fixtures are authored with IfcOpenShell (IFC4 in m with degrees and in mm with radians, IFC2X3 in mm with degrees); the
geometry kernel is not used. Each outline is placed at s 2, h 1 beside a wall, as in the straight crossings tests.
"""
import math
import re
import unittest

from test_import_arched_openings import arc_index, composite, line
from test_import_trimmed_arches import angle_unit, arc
import test_import_spline_trims as trims
import test_import_straight_crossings as straight
from test_import_thirdparty import Annotated

CENTRE, RADIUS = (0.5, 0.0), 0.5  # a half circle over h 0 from (1, 0) anticlockwise to (0, 0), its crown at (0.5, 0.5)
# From the end of the arc up to (1.2, 0.3) and back down onto its start: the first line goes in under the arc and out
# through it at (16/17, 4/17); the second only meets the arc at its start.
BACK = [(0, 0), (1.2, 0.3), (1, 0)]
THROUGH = (16 / 17, 4 / 17)
ARC_STRAIGHT = 'it has an outline whose arc of a circle crosses a straight segment near'
NOT_SAID = ', though it does not say it intersects itself'
SAID = '; it says it intersects itself (SelfIntersect TRUE), which the outline of a profile may not'
BULGE_BOX = ((2, 3.2), (1, 1.5))  # what the crossing outlines were bounded by before P8-80
ARCH = math.sqrt(0.5)  # the radius of a segmental arch over a chord of 1 whose centre is 0.5 under it
D_SPENT = 257  # parts spent in `_crossings` by the D of a half circle over a chord of 1, in any unit


def units(schema, scale):
    return 'radian' if scale == 1000 and schema == 'IFC4' else 'degree'


def half(unit):
    return math.pi if unit == 'radian' else 180.0


def crossing(unit):
    """name -> builder of the arc over h 0 then BACK, in each way the arc can be given."""
    c, r, top = CENTRE, RADIUS, half(unit)

    def then_back(curve):
        return lambda m: composite(m, curve(m), m.polyline(BACK, closed=False))

    made = {
        'trimmed by points': then_back(lambda m: arc(m, c, r, (1, 0), (0, 0))),
        'trimmed by parameters': then_back(lambda m: arc(m, c, r, 0, top, master='PARAMETER')),
        'trimmed against its sense': then_back(lambda m: arc(m, c, r, top, 0, sense=False, master='PARAMETER')),
        'trimmed by point and parameter': then_back(lambda m: arc(m, c, r, [(1, 0), 0], [top, (0, 0)])),
        'on a turned circle': then_back(lambda m: arc(m, c, r, (1, 0), (0, 0), ref=(0, 1))),
        'after trimmed lines': lambda m: composite(m, line(m, BACK[0], BACK[1]), line(m, BACK[1], BACK[2]), arc(m, c, r, (1, 0), (0, 0))),
    }
    return made


def clear(unit):
    """name -> (builder, box ((s lo, s hi), (h lo, h hi)) at s 2, h 1) of outlines whose arc crosses nothing."""
    c, r, top = CENTRE, RADIUS, half(unit)
    return {
        'a D by points': (lambda m: composite(m, arc(m, c, r, (1, 0), (0, 0)), m.polyline([(0, 0), (1, 0)], closed=False)), ((2, 3), (1, 1.5))),
        'a D by parameters': (lambda m: composite(m, arc(m, c, r, 0, top, master='PARAMETER'), m.polyline([(0, 0), (1, 0)], closed=False)), ((2, 3), (1, 1.5))),
        'a segmental arch': (lambda m: composite(m, arc(m, (0.5, -0.5), ARCH, (1, 0), (0, 0)), m.polyline([(0, 0), (0, -1), (1, -1), (1, 0)], closed=False)),
                             ((2, 3), (0, 0.5 + ARCH))),
        'a top rounded between its sides': (lambda m: composite(m, m.polyline([(0, 0), (1, 0), (1, 0.5)], closed=False), arc(m, (0.5, 0.5), r, (1, 0.5), (0, 0.5)),
                                                                m.polyline([(0, 0.5), (0, 0)], closed=False)), ((2, 3), (1, 2))),
    }


def ellipse(m, centre, semi, first, second):
    """An IfcEllipse around `centre` with semi-axes `semi`, trimmed from point `first` to point `second`."""
    position = m.f.create_entity('IfcAxis2Placement2D', Location=m.pt(*centre))
    basis = m.f.create_entity('IfcEllipse', Position=position, SemiAxis1=semi[0] * m.scale, SemiAxis2=semi[1] * m.scale)
    return m.f.create_entity('IfcTrimmedCurve', BasisCurve=basis, Trim1=[m.pt(*first)], Trim2=[m.pt(*second)], SenseAgreement=True, MasterRepresentation='CARTESIAN')


GAPS = {  # crossing the same way, still bounded (not read by `_crossings`)
    'an IfcArcIndex arc': (lambda m: arc_index(m, [(1, 0), (0.5, 0.5), (0, 0), (1.2, 0.3)], (1, 2, 3), [3, 4, 1]), BULGE_BOX),
    'an arc of a trimmed ellipse': (lambda m: composite(m, ellipse(m, CENTRE, (0.5, 0.6), (1, 0), (0, 0)), m.polyline(BACK, closed=False)), ((2, 3.2), (1, 1.6))),
}


class ArcCrossings(Annotated):
    maxDiff = None
    setUpClass = trims.SplineTrims.__dict__['setUpClass']
    setUp, model, bare = trims.SplineTrims.setUp, trims.SplineTrims.model, trims.SplineTrims.bare
    extents = straight.StraightCrossings.extents  # the other test classes are imported as modules, not run again here

    def schemas(self):
        return (('IFC4', 1), ('IFC4', 1000), ('IFC2X3', 1000))

    def read_with_unit(self, schema, scale, outlines):
        """`extents`, the plane angle unit of the schema and scale added to the model first."""
        model, unit = self.model, units(schema, scale)

        def with_unit(schema, scale):
            m = model(schema, scale)
            angle_unit(m, unit)
            return m

        self.model = with_unit
        try:
            return self.extents(schema, scale, outlines)
        finally:
            del self.model

    def where(self, detail):
        found = re.search(r'near \(([-\d.e]+), ([-\d.e]+)\) m', detail or '')
        return (float(found[1]), float(found[2])) if found else None

    def boxes_wrong(self, wanted, got):
        return {name: got[name] for name, box in wanted.items()
                if type(got[name]) is not tuple or any(abs(a - b) > 1e-5 for have, want in zip(got[name], box) for a, b in zip(have, want))}

    def test_an_arc_through_a_straight_segment_is_refused_near_where(self):
        for schema, scale in self.schemas():
            cases = crossing(units(schema, scale))
            got = self.read_with_unit(schema, scale, cases)
            wrong = {}
            for name in cases:
                detail = got[name]
                at = self.where(detail) if type(detail) is str else None
                if (type(detail) is not str or not detail.startswith(ARC_STRAIGHT) or not detail.endswith(NOT_SAID)
                        or at is None or math.dist(at, THROUGH) > 1e-3):
                    wrong[name] = f'wanted {ARC_STRAIGHT!r} near {THROUGH}, got {"bounded by " if type(detail) is tuple else ""}{detail}'
            self.assertEqual({}, wrong, (schema, scale))

    def test_an_arc_through_a_straight_segment_that_says_it_intersects_itself(self):
        def says(m):
            made = composite(m, arc(m, CENTRE, RADIUS, (1, 0), (0, 0)), m.polyline(BACK, closed=False))
            made.SelfIntersect = True
            return made

        detail = self.extents('IFC4', 1, {'said': says})['said']
        self.assertTrue(type(detail) is str and detail.startswith(ARC_STRAIGHT) and detail.endswith(SAID), detail)

    def test_arcs_that_cross_nothing_keep_their_box(self):
        for schema, scale in self.schemas():
            cases = clear(units(schema, scale))
            got = self.read_with_unit(schema, scale, {name: make for name, (make, _) in cases.items()})
            self.assertEqual({}, self.boxes_wrong({name: box for name, (_, box) in cases.items()}, got), (schema, scale))

    def test_arcs_of_ellipses_and_arc_indices_are_still_not_read(self):
        for schema, scale in self.schemas():
            gaps = {name: made for name, made in GAPS.items() if schema != 'IFC2X3' or 'IfcArcIndex' not in name}
            got = self.extents(schema, scale, {name: make for name, (make, _) in gaps.items()})
            self.assertEqual({}, self.boxes_wrong({name: box for name, (_, box) in gaps.items()}, got), (schema, scale))

    def crossings_of(self, chain):
        """(detail or None, parts spent) of `_crossings` given `chain` directly; anything else it raises, as text."""
        spent = [0]

        def spend(parts=1):
            spent[0] += parts
        try:
            self.ifc._crossings(chain, spend)
        except self.ifc.Unmappable as error:
            return error.detail, spent[0]
        except Exception as error:  # noqa: BLE001 - an arc not read at all is reported, not raised
            return f'{type(error).__name__}: {error}', spent[0]
        return None, spent[0]

    def test_arcs_crossing_an_arc_or_a_spline_are_refused(self):
        top = ('arc', (CENTRE, RADIUS, (1.0, 0.0), (0.0, 1.0), 0.0, math.pi))
        under = ('arc', ((0.5, 0.5), RADIUS, (1.0, 0.0), (0.0, 1.0), math.pi, math.pi))  # crosses top at h 0.25
        spline = ('spline', self.ifc._spline_part((2, [0.0, 0.0, 0.0, 1.0, 1.0, 1.0], [(0.0, 0.0, 1.0), (0.5, 1.0, 1.0), (1.0, 0.0, 1.0)]), 0.0, 1.0))
        for chain, said in (([top, under], 'it has an outline whose arc of a circle crosses another arc of a circle near'),
                            ([spline, under], 'it has an outline whose spline crosses an arc of a circle near')):
            detail, _ = self.crossings_of(chain)
            at = self.where(detail)
            self.assertTrue(detail and detail.startswith(said) and detail.endswith(NOT_SAID), detail)
            self.assertLess(abs(math.dist(at, (0.5, 0.5)) - RADIUS), 1e-3, detail)  # on the arc under

    def test_the_chords_of_an_arc_are_charged(self):
        for size in (1.0, 1000.0):
            d = [('arc', ((0.5 * size, 0.0), 0.5 * size, (1.0, 0.0), (0.0, 1.0), 0.0, math.pi)), ('line', [(0.0, 0.0, 0.0), (size, 0.0, 0.0)])]
            self.assertEqual((None, D_SPENT), self.crossings_of(d), size)


if __name__ == '__main__':
    unittest.main()
