"""P8-78: crossings between straight segments of an outline without a spline are checked and refused.

- Before P8-78 `_crossings` read only an outline that holds a spline (P8-33 checks its straight pairs too), so the
  outline of an opening that is no box, made of straight segments alone (IfcPolyline, IfcIndexedPolyCurve, or an
  IfcCompositeCurve of them and of trimmed lines), passed when it crossed itself: a bow tie, or a figure with one edge
  through an edge that is not next to it, was bounded by its points. Now every outline with a straight segment is
  read, with the rules of P8-33 (touching, running along, folding, a vertex of both, joins that do not quite meet),
  and refused (`in which a straight segment crosses another segment`, near where). Circles, ellipses and their arcs
  are still not added to it.
- A vertex of both: through a vertex it reaches twice, the outline crosses itself when its directions out of it
  alternate round it (it passes through itself there: refused) and not when both visits stay on their side (two loops
  that only touch there: bounded).
- SelfIntersect TRUE on a curve of the outline: an outline of straight segments that says it intersects itself is
  refused only where it does cross, and the detail says what it said.
- Work: the check is charged to the work budget of the opening (8192 parts, `too many parts`). A ring of n straight
  segments spends about 1.4 n parts in `_crossings` (3000 segments: 4179, 4000 segments: 5789) on top of about n
  for its points, so a ring of 3000 is still bounded and one of 4000 (bounded before P8-78, about 4006 parts) is
  refused for its work.

Fixtures are authored with IfcOpenShell (IFC4 in m and mm, IFC2X3 in mm); the geometry kernel is not used. Each outline
is placed at s 2, h 1 beside a wall, as in the spline join tests.
"""
import math
import re
import unittest

import ifcopenshell

from spline_join_checks import refused
from test_import_arched_openings import across, arc_index, composite, line
from test_import_clipped_openings import OUTSIDE
from test_import_spline_trims import SplineTrims
from test_import_thirdparty import Annotated
from test_import_trimmed_arches import LINES

STRAIGHT = 'it has an outline in which a straight segment crosses another segment near'
BOW_TIE = [(0, 0), (1, 0), (0, 1), (1, 1)]  # its second and fourth edges cross at (0.5, 0.5)
# Its fourth edge, down from (1, 2) to (1, -1), crosses its first, (0, 0) to (3, 0), at (1, 0): not next to it.
SKEW = [(0, 0), (3, 0), (3, 2), (1, 2), (1, -1), (0, -1)]
# Two triangles that only touch at (1, 1), a vertex it reaches twice: each visit stays on its own side.
HOURGLASS = [(0, 0), (1, 1), (2, 0), (2, 2), (1, 1), (0, 2)]
# The same vertex reached twice along the diagonals of a square: there it passes through itself.
THROUGH = [(0, 0), (1, 1), (2, 2), (2, 0), (1, 1), (0, 2)]
# Up onto its own bottom edge from above, along it and back up (it touches and runs along itself, never crosses).
ALONG = [(0, 0), (3, 0), (3, 2), (2, 2), (2, 0.5), (1.5, 0), (1, 0), (1, 1), (0, 1)]
CROSSINGS = {'a bow tie': (BOW_TIE, (0.5, 0.5)), 'an edge through one not next to it': (SKEW, (1.0, 0.0)),
             'through a vertex it reaches twice': (THROUGH, (1.0, 1.0))}
CLEAR = {'two loops touching at a vertex': (HOURGLASS, (0, 2), (0, 2)), 'touching and running along itself': (ALONG, (0, 3), (0, 2))}
DENSE, TOO_DENSE = 3000, 4000
SPENT = {DENSE: 4179, TOO_DENSE: 5789}  # parts spent in `_crossings` alone by a closed ring of that many segments


def ring(n):
    """n points round a circle of diameter 1 from (0, 0) to (1, 1)."""
    return [(0.5 + 0.5 * math.cos(math.tau * i / n), 0.5 + 0.5 * math.sin(math.tau * i / n)) for i in range(n)]


def indexed(m, points, segments=True):
    """An IfcIndexedPolyCurve round `points`: one IfcLineIndex back to its first point, or no segments and its first
    point listed again at the end (a list without segments is drawn in its order, open)."""
    if segments:
        return arc_index(m, points, list(range(1, len(points) + 1)) + [1])
    curve = arc_index(m, points + points[:1], [1, 2])
    curve.Segments = None
    return curve


def trimmed_lines(m, points):
    """An IfcCompositeCurve of lines trimmed from each point to the next, round to the first."""
    return composite(m, *(line(m, points[i], points[(i + 1) % len(points)]) for i in range(len(points))))


def curves(m, points):
    """name -> outline of the same points, in every straight form the importer reads in the schema of `m`."""
    made = {'IfcPolyline': lambda: m.polyline(points), 'lines trimmed in a composite curve': lambda: trimmed_lines(m, points)}
    if m.schema != 'IFC2X3':
        made['IfcIndexedPolyCurve'] = lambda: indexed(m, points)
        made['IfcIndexedPolyCurve without segments'] = lambda: indexed(m, points, segments=False)
    return made


class StraightCrossings(Annotated):
    maxDiff = None
    setUpClass = SplineTrims.__dict__['setUpClass']
    setUp, model, read, bare, beside, details, window = SplineTrims.setUp, SplineTrims.model, SplineTrims.read, SplineTrims.bare, SplineTrims.beside, SplineTrims.details, SplineTrims.window

    def crossings_of(self, *lines, spent=None):
        """What `_crossings` makes of an outline of straight lines (plan points), given to it directly."""
        def spend(parts=1):
            if spent is not None:
                spent[0] += parts
        try:
            self.ifc._crossings([('line', [(float(x), float(y), 0.0) for x, y in points]) for points in lines], spend)
        except self.ifc.Unmappable as error:
            return error.detail
        return None

    def where(self, detail):
        found = re.search(r'near \(([-\d.e]+), ([-\d.e]+)\) m', detail or '')
        self.assertIsNotNone(found, detail)
        return float(found[1]), float(found[2])

    def extents(self, schema, scale, outlines):
        """name -> the (s, h) extent of an opening of that outline at s 2, h 1, or the detail it is refused with."""
        m = self.model(schema, scale)
        made = {name: self.bare(m, m.wall(), [across(m, m.polygon(outline(m)), 2, 1)]) for name, outline in outlines.items()}
        written = ifcopenshell.open(str(m.write(self.dir / 'model.ifc')))
        reader, found = self.ifc.Reader(written), {}
        for name, opening in made.items():
            try:
                got = reader.extent(written.by_guid(opening.GlobalId), LINES)
                found[name] = got[0], got[2]
            except self.ifc.Unmappable as error:
                found[name] = error.detail
        return found

    def test_straight_crossings_are_refused_where_they_cross(self):
        wrong = []
        for name, (points, at) in CROSSINGS.items():
            detail = self.crossings_of(points + points[:1])
            if STRAIGHT not in (detail or '') or self.where(detail) != at or 'does not say it intersects itself' not in detail:
                wrong.append(f'{name}: {detail or "passed"}, wanted a straight crossing near {at}')
        self.assertEqual([], wrong)

    def test_straight_outlines_that_only_touch_themselves_pass(self):
        for name, (points, _, _) in CLEAR.items():
            self.assertIsNone(self.crossings_of(points + points[:1]), name)

    def test_openings_whose_straight_outline_crosses_itself_are_refused(self):
        for schema, scales in (('IFC4', (1, 1000)), ('IFC2X3', (1000,))):
            for scale in scales:
                m = self.model(schema, scale)
                cases = {f'{name}, {form}': (make, at) for name, (points, at) in CROSSINGS.items() for form, make in curves(m, points).items()}
                made = {name: self.beside(m, [across(m, m.polygon(make()), 2, 1)]) for name, (make, _) in cases.items()}
                report, outcome = self.read(m)
                details, wrong = self.details(report), []
                for name, window in made.items():
                    got, detail = outcome(window), details.get(window.GlobalId, 'none')
                    extent = detail.partition('its extent is not known: ')
                    at = cases[name][1]
                    if got != OUTSIDE or not extent[2].startswith(STRAIGHT) or self.where(extent[2]) != at:
                        wrong.append(f'{name}: not refused for a straight crossing near {at}; outcome: {got}; detail: {detail}')
                self.assertEqual([], wrong, (schema, scale))

    def assertBoxes(self, wanted, got, said):
        """got (from `extents`) is, for each name, the box `wanted` ((s lo, s hi), (h lo, h hi)) to 1e-5 m."""
        wrong = {name: got[name] for name, box in wanted.items()
                 if type(got[name]) is not tuple or any(abs(a - b) > 1e-5 for have, want in zip(got[name], box) for a, b in zip(have, want))}
        self.assertEqual({}, wrong, (said, wanted))

    def test_openings_whose_straight_outline_only_touches_itself_are_bounded(self):
        for schema, scales in (('IFC4', (1, 1000)), ('IFC2X3', (1000,))):
            for scale in scales:
                outlines, wanted = {}, {}
                for name, (points, s, h) in CLEAR.items():
                    for form in ('IfcPolyline', 'lines trimmed in a composite curve') + (('IfcIndexedPolyCurve', 'IfcIndexedPolyCurve without segments') if schema != 'IFC2X3' else ()):
                        outlines[f'{name}, {form}'] = lambda m, points=points, form=form: curves(m, points)[form]()
                        wanted[f'{name}, {form}'] = ((2 + s[0], 2 + s[1]), (1 + h[0], 1 + h[1]))
                self.assertBoxes(wanted, self.extents(schema, scale, outlines), (schema, scale))

    def test_a_straight_outline_that_says_it_intersects_itself_is_refused_where_it_crosses(self):
        def says(curve):
            curve.SelfIntersect = True
            return curve

        crossing = {'a bow tie of trimmed lines that says it intersects itself': lambda m: says(trimmed_lines(m, BOW_TIE)),
                    'an indexed bow tie that says it intersects itself': lambda m: says(indexed(m, BOW_TIE))}
        refused(self, crossing, 'straight segment crosses another segment near (0.5, 0.5) m of its profile; it says it intersects itself (SelfIntersect TRUE)')
        name = 'two loops touching at a vertex that say they intersect'
        self.assertBoxes({name: ((2, 4), (1, 3))}, self.extents('IFC4', 1, {name: lambda m: says(indexed(m, HOURGLASS))}), 'SelfIntersect TRUE')

    def test_the_work_of_a_dense_straight_outline_is_charged(self):
        for n, parts in SPENT.items():
            spent = [0]
            points = ring(n)
            self.assertIsNone(self.crossings_of(points + points[:1], spent=spent))
            self.assertEqual(parts, spent[0], n)
        for scale in (1, 1000):
            got = self.extents('IFC4', scale, {DENSE: lambda m: m.polyline(ring(DENSE)), TOO_DENSE: lambda m: m.polyline(ring(TOO_DENSE))})
            self.assertBoxes({DENSE: ((2, 3), (1, 2))}, got, scale)
            self.assertIn('too many parts', got[TOO_DENSE] if type(got[TOO_DENSE]) is str else f'bounded: {got[TOO_DENSE]}', scale)

if __name__ == '__main__':
    unittest.main()
