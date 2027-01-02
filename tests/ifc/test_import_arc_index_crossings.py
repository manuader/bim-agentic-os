"""P8-81: crossings of an IfcArcIndex arc of an IfcIndexedPolyCurve in the outline of an opening are checked and refused.

- Before P8-81 `_outline` bounded an IfcArcIndex arc (by its points and its circle on the side of its crown) but never
  gave it to `_crossings`, so an IfcArbitraryClosedProfileDef whose IfcIndexedPolyCurve held an arc bulging through
  one of its own IfcLineIndex segments was bounded ((2, 3.2), (1, 1.5) at s 2, h 1) though it crosses itself
  (P8-80 pinned it so). Now the arc through its three points goes into the chain as an arc of a circle, as an arc of a
  trimmed circle does since P8-80, and is read by the same rules: refused `whose arc of a circle crosses a straight
  segment`, near where; drawn anticlockwise or clockwise, first or after the lines, over the 0 angle of its circle and
  over more than half of it, and with the SelfIntersect TRUE ending when the curve says it intersects itself.
- Outlines whose arc does not cross (a D, a top rounded between its sides, three quarters of a circle on their chord)
  are bounded by the same boxes as before.

Fixtures are authored with IfcOpenShell (IFC4 in m and in mm; IFC2X3 has no IfcIndexedPolyCurve); the geometry kernel
is not used. Each outline is placed at s 2, h 1 beside a wall, as in the straight crossings tests.
"""
import math
import re
import unittest

from test_import_arched_openings import arc_index
import test_import_spline_trims as trims
import test_import_straight_crossings as straight
from test_import_thirdparty import Annotated

ARC_STRAIGHT = 'it has an outline whose arc of a circle crosses a straight segment near'
NOT_SAID = ', though it does not say it intersects itself'
SAID = '; it says it intersects itself (SelfIntersect TRUE), which the outline of a profile may not'
# A half circle over h 0 from (1, 0) through its crown (0.5, 0.5) to (0, 0), closed by lines to (1.2, 0.3) and back
# to (1, 0): the first line goes in under the arc and out through it at (16/17, 4/17) (the P8-80 bulge).
BULGE = [(1, 0), (0.5, 0.5), (0, 0), (1.2, 0.3)]
THROUGH = (16 / 17, 4 / 17)
# Three quarters of the circle round (0.5, 0.5) of radius 0.5, anticlockwise from (0.5, 0) over its 0 angle (1, 0.5)
# and (0.5, 1) to (0, 0.5), closed by lines to (1.2, 0.5), (1.2, -0.2) and back: the first goes out through the arc at
# its 0 angle.
WRAP = [(0.5, 0), (0.5, 1), (0, 0.5), (1.2, 0.5), (1.2, -0.2)]
AT_WRAP = (1.0, 0.5)


def said(curve):
    curve.SelfIntersect = True
    return curve


CROSSING = {  # name -> (builder, where it crosses)
    'an arc drawn anticlockwise, then the lines': (lambda m: arc_index(m, BULGE, (1, 2, 3), [3, 4, 1]), THROUGH),
    'the lines, then the arc drawn clockwise': (lambda m: arc_index(m, BULGE, [1, 4, 3], (3, 2, 1)), THROUGH),
    'three quarters of a circle over its 0 angle': (lambda m: arc_index(m, WRAP, (1, 2, 3), [3, 4, 5, 1]), AT_WRAP),
}

CLEAR = {  # name -> (builder, box ((s lo, s hi), (h lo, h hi)) at s 2, h 1), as before P8-81
    'a D': (lambda m: arc_index(m, BULGE[:3], (1, 2, 3), [3, 1]), ((2, 3), (1, 1.5))),
    'a D drawn clockwise': (lambda m: arc_index(m, BULGE[:3], [1, 3], (3, 2, 1)), ((2, 3), (1, 1.5))),
    'a top rounded between its sides': (lambda m: arc_index(m, [(0, 0), (1, 0), (1, 0.5), (0.5, 1), (0, 0.5)], [1, 2, 3], (3, 4, 5), [5, 1]), ((2, 3), (1, 2))),
    'three quarters of a circle on their chord': (lambda m: arc_index(m, WRAP[:3], (1, 2, 3), [3, 1]), ((2, 3), (1, 2))),
}


class ArcIndexCrossings(Annotated):
    maxDiff = None
    setUpClass = trims.SplineTrims.__dict__['setUpClass']
    setUp, model, bare = trims.SplineTrims.setUp, trims.SplineTrims.model, trims.SplineTrims.bare
    extents = straight.StraightCrossings.extents  # the other test classes are imported as modules, not run again here

    def schemas(self):
        return (('IFC4', 1), ('IFC4', 1000))

    def where(self, detail):
        found = re.search(r'near \(([-\d.e]+), ([-\d.e]+)\) m', detail or '')
        return (float(found[1]), float(found[2])) if found else None

    def wrongly_refused(self, cases, ending):
        """name -> what is wrong, for each of `cases` not refused as an arc crossing a straight segment near its place."""
        wrong = {}
        for schema, scale in self.schemas():
            got = self.extents(schema, scale, {name: make for name, (make, _) in cases.items()})
            for name, (_, place) in cases.items():
                detail = got[name]
                at = self.where(detail) if type(detail) is str else None
                if (type(detail) is not str or not detail.startswith(ARC_STRAIGHT) or not detail.endswith(ending)
                        or at is None or math.dist(at, place) > 1e-3):
                    wrong[(schema, scale, name)] = f'wanted {ARC_STRAIGHT!r} near {place}, got {"bounded by " if type(detail) is tuple else ""}{detail}'
        return wrong

    def test_an_arc_index_arc_through_a_straight_segment_is_refused_near_where(self):
        self.assertEqual({}, self.wrongly_refused(CROSSING, NOT_SAID))

    def test_an_arc_index_arc_through_a_straight_segment_that_says_it_intersects_itself(self):
        cases = {name: (lambda m, make=make: said(make(m)), place) for name, (make, place) in CROSSING.items()}
        self.assertEqual({}, self.wrongly_refused(cases, SAID))

    def test_arc_index_arcs_that_cross_nothing_keep_their_box(self):
        for schema, scale in self.schemas():
            got = self.extents(schema, scale, {name: make for name, (make, _) in CLEAR.items()})
            wrong = {name: got[name] for name, (_, box) in CLEAR.items()
                     if type(got[name]) is not tuple or any(abs(a - b) > 1e-5 for have, want in zip(got[name], box) for a, b in zip(have, want))}
            self.assertEqual({}, wrong, (schema, scale))


if __name__ == '__main__':
    unittest.main()
