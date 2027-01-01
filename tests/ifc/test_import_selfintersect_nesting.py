"""P8-79: what a declared SelfIntersect TRUE does, by where it is said, in the outline of an opening.

- A spline that says it intersects itself, or that is a segment of a composite curve (at any depth) that says so, is
  refused before its crossings are looked for (P8-9, P8-21): pinned here as the control, `it has an
  IfcBSplineCurveWithKnots in an outline that intersects itself (SelfIntersect TRUE)`.
- Any other TRUE is not refused for what it says. A composite curve that says it, whose only segment is a plain
  IfcPolyline, and a composite curve that does not say it holding an IfcIndexedPolyCurve that does (with or without a
  spline elsewhere in the outline) are read by `_crossings` (P8-33, P8-78): bounded where they do not cross, refused
  where they do (the whole detail pinned, naming the straight crossing, near where, and what the curve said).
- The docstring of `_crossings` said TRUE was refused before in every outline with a spline; an IfcIndexedPolyCurve
  that says it beside a spline, in a composite curve that does not, shows it is not. The corrected sentence is pinned.

Fixtures are authored with IfcOpenShell (IFC4 in m and mm; IFC2X3 in mm where no indexed curve is used); the geometry
kernel is not used. Each outline is placed at s 2, h 1 beside a wall, as in the straight crossings tests.
"""
import inspect
import unittest

from test_import_arched_openings import arc_index, composite
from test_import_spline_arches import spline
import test_import_spline_trims as trims
import test_import_straight_crossings as straight
from test_import_thirdparty import Annotated

BOW_TIE = straight.BOW_TIE
SQUARE = [(0, 0), (1, 0), (1, 1), (0, 1)]
ARC = ([(0, 0), (0.5, 1), (1, 0)], 2, [3, 3], [0, 1])  # a quadratic spline from (0, 0) to (1, 0), above h 0
BELOW = [(1, 0), (1, -1), (0, -1), (0, 0)]  # from the end of ARC round under it back to its start
CROSSED = [(1, 0), (0, -1), (1, -1), (0, 0)]  # the same, its first and last edges crossing at (0.5, -0.5)
SAID = '; it says it intersects itself (SelfIntersect TRUE), which the outline of a profile may not'
STRAIGHT = 'it has an outline in which a straight segment crosses another segment near (0.5, 0.5) m of its profile' + SAID
BESIDE = 'it has an outline with a spline in which a straight segment crosses another segment near (0.5, -0.5) m of its profile' + SAID
SPLINE = 'it has an IfcBSplineCurveWithKnots in an outline that intersects itself (SelfIntersect TRUE)'
DOCSTRING = ('Whatever SelfIntersect says: TRUE is refused before (`_outline`, `_spline`) only for a spline that says it, '
             'or that is a segment of a composite curve, at any depth, that says it; any other curve that says it (a '
             'composite curve without a spline in it, or an IfcIndexedPolyCurve, also beside a spline in a composite '
             'curve that does not say it) is refused here only where the outline does cross, and the detail says what it said.')
OVERSTATED = 'TRUE is refused before in an outline with a spline'


def says(curve, said=True):
    curve.SelfIntersect = said
    return curve


def polyline_in_true_composite(points):
    """A composite curve that says it intersects itself, whose only segment is a plain closed IfcPolyline."""
    return lambda m: says(composite(m, m.polyline(points)))


def indexed_says(m, points, closed):
    """An IfcIndexedPolyCurve through `points` (one IfcLineIndex, back to the first when `closed`) that says it
    intersects itself."""
    return says(arc_index(m, points, list(range(1, len(points) + 1)) + ([1] if closed else [])))


def indexed_alone(points):
    """A composite curve that does not say it intersects itself, whose only segment is a closed indexed curve that does."""
    return lambda m: composite(m, indexed_says(m, points, closed=True))


def indexed_beside_spline(points):
    """A composite curve that does not say it intersects itself: ARC, then an open indexed curve that says it does."""
    return lambda m: composite(m, spline(m, *ARC), indexed_says(m, points, closed=False))


class SelfIntersectNesting(Annotated):
    maxDiff = None
    setUpClass = trims.SplineTrims.__dict__['setUpClass']
    setUp, model, bare = trims.SplineTrims.setUp, trims.SplineTrims.model, trims.SplineTrims.bare
    extents = straight.StraightCrossings.extents  # the other test classes are imported as modules, not run again here

    def assertRead(self, schema, scales, wanted):
        """Each outline of `wanted` (name -> (builder, box ((s lo, s hi), (h lo, h hi)) or whole detail)) at s 2, h 1."""
        for scale in scales:
            got = self.extents(schema, scale, {name: make for name, (make, _) in wanted.items()})
            wrong = {}
            for name, (_, want) in wanted.items():
                have = got[name]
                if type(want) is str:
                    if have != want:
                        wrong[name] = have
                elif type(have) is not tuple or any(abs(a - b) > 1e-5 for h, w in zip(have, want) for a, b in zip(h, w)):
                    wrong[name] = have
            self.assertEqual({}, wrong, (schema, scale, {name: want for name, (_, want) in wanted.items()}))

    def test_a_plain_polyline_in_a_composite_that_says_it_intersects_itself(self):
        wanted = {'a square': (polyline_in_true_composite(SQUARE), ((2, 3), (1, 2))),
                  'a bow tie': (polyline_in_true_composite(BOW_TIE), STRAIGHT)}
        self.assertRead('IFC4', (1, 1000), wanted)
        self.assertRead('IFC2X3', (1000,), wanted)

    def test_an_indexed_curve_that_says_it_in_a_composite_that_does_not(self):
        self.assertRead('IFC4', (1, 1000), {'a square': (indexed_alone(SQUARE), ((2, 3), (1, 2))),
                                            'a bow tie': (indexed_alone(BOW_TIE), STRAIGHT)})

    def test_an_indexed_curve_that_says_it_beside_a_spline_in_a_composite_that_does_not(self):
        self.assertRead('IFC4', (1, 1000), {'clear under the spline': (indexed_beside_spline(BELOW), ((2, 3), (0, 2))),
                                            'a bow tie under the spline': (indexed_beside_spline(CROSSED), BESIDE)})

    def test_a_spline_in_a_composite_that_says_it_is_refused_before(self):
        def spline_in_true_composite(m):
            return says(composite(m, spline(m, *ARC), m.polyline(BELOW, closed=False)))

        self.assertRead('IFC4', (1, 1000), {'clear under the spline': (spline_in_true_composite, SPLINE)})

    def test_the_docstring_of_crossings_says_what_is_refused_before(self):
        doc = ' '.join(inspect.getdoc(self.ifc._crossings).split())
        self.assertIn(DOCSTRING, doc)
        self.assertNotIn(OVERSTATED, doc)


if __name__ == '__main__':
    unittest.main()
