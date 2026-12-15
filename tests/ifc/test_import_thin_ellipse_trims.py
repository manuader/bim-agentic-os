"""P8-19: a trim point near a thin ellipse but off it (up to 0.1% of the ellipse scaled to a circle) is read both at its
eccentric angle and at the foot of the normal through it, and the extent of the opening holds both arcs, the point and
the solid the IfcOpenShell kernel makes of it; a point 0.2% off is refused with the cause.

The point is pushed off the ellipse from its centre: (a cos t, b sin t) times 1.0009 (or 0.9991, or 1.002 and 0.998 to
be refused). On an ellipse 30 times as wide as it is high, the foot of the normal near its tips is far from the eccentric
angle (2.3 instead of 3 degrees), and each of the two readings gives a side of the box the other does not.

Fixtures are authored here with IfcOpenShell (IFC4 in m and mm, IFC2X3 in mm); the foot of the normal is found here by
search, independently of the importer. No file from a real authoring tool is used. Wall coordinates are those of P8-10.
"""
import math
import unittest

import ifcopenshell

import test_import_faceted_boxes as faceted
import test_import_horizontal_openings as horizontal
import test_import_arched_openings as arched
from test_import_arched_openings import across
from test_import_clipped_openings import OUTSIDE
from test_import_horizontal_openings import ROOT, kernel_bounds
from test_import_thirdparty import Annotated, load
from test_import_trimmed_arches import LINES, PAST_THE_END, segment_of
from test_import_trimmed_ellipses import arc, exact

THIN_A, THIN_B = 1.2, 0.04
THIN_CENTRE = (1.2, 0.4)
# name -> (eccentric angles of both trim points in degrees, how far from the centre they are pushed, whether each of the
# two readings gives a side of the box that neither the other nor the points give, whether the kernel draws the arc).
# Trimmed near both tips, the IfcOpenShell 0.9.0.post1 kernel draws only the straight side, whether that side ends at the
# points or at the feet (CI runs 49424845955 and 49426501850, all three OS): the box still holds that solid, but nothing
# checks the arc against the kernel there.
VARIANTS = {
    'pushed 0.09% outwards, high on the ellipse': ((100, 170), 1.0009, True, True),
    'pushed 0.09% outwards, near its tip': ((3, 60), 1.0009, True, True),
    'pushed 0.09% outwards, near both tips': ((3, 177), 1.0009, False, False),
    'pulled 0.09% inwards, high on the ellipse': ((100, 170), 0.9991, False, True),
    'pulled 0.09% inwards, near both tips': ((2, 178), 0.9991, False, False),
}


def pushed(centre, a, b, degrees, k):
    t = math.radians(degrees)
    return centre[0] + k * a * math.cos(t), centre[1] + k * b * math.sin(t)


def foot(centre, a, b, point):
    """Eccentric angle (radians) of the point of the ellipse nearest to `point`: a search over the whole ellipse, then a
    golden-section refinement."""
    x, y = point[0] - centre[0], point[1] - centre[1]

    def far(t):
        return (a * math.cos(t) - x) ** 2 + (b * math.sin(t) - y) ** 2

    steps = 72000
    best = min(range(steps), key=lambda i: far(math.tau * i / steps)) * math.tau / steps
    lo, hi = best - math.tau / steps, best + math.tau / steps
    ratio = (math.sqrt(5) - 1) / 2
    for _ in range(200):
        c, d = hi - ratio * (hi - lo), lo + ratio * (hi - lo)
        if far(c) < far(d):
            hi = d
        else:
            lo = c
    return (lo + hi) / 2


def union(*boxes):
    return [(min(box[i][0] for box in boxes), max(box[i][1] for box in boxes)) for i in range(2)]


def readings(centre, a, b, ends, k):
    """(box of the arc read at the eccentric angles, box of the arc read at the feet, box of the points)."""
    points = [pushed(centre, a, b, t, k) for t in ends]
    feet = [math.degrees(foot(centre, a, b, p)) for p in points]
    eccentric = [math.degrees(math.atan2((p[1] - centre[1]) / b, (p[0] - centre[0]) / a)) for p in points]
    boxes = [exact(centre, a, b, None, angles[0], (angles[1] - angles[0]) % 360) for angles in (eccentric, feet)]
    return boxes[0], boxes[1], [(min(c), max(c)) for c in zip(*points)]


class ThinEllipseTrims(Annotated):
    maxDiff = None
    setUp, model, read = horizontal.HorizontalOpenings.setUp, horizontal.HorizontalOpenings.model, horizontal.HorizontalOpenings.read
    window, bare, beside, details = arched.ArchedOpenings.window, arched.ArchedOpenings.bare, arched.ArchedOpenings.beside, arched.ArchedOpenings.details
    assertOutcomes = faceted.FacetedBoxes.assertOutcomes

    @classmethod
    def setUpClass(cls):
        cls.ifc = load()
        (ROOT / '.bim/ifc-tests').mkdir(parents=True, exist_ok=True)

    def outline(self, m, ends, k, centre=THIN_CENTRE, a=THIN_A, b=THIN_B):
        """The thin elliptical arc between the pushed points, closed by a straight line between the feet of their normals,
        where a kernel that projects the points ends the arc."""
        first, second = (pushed(centre, a, b, t, k) for t in ends)
        feet = [(centre[0] + a * math.cos(f), centre[1] + b * math.sin(f)) for f in (foot(centre, a, b, p) for p in (first, second))]
        return m.polygon(segment_of(m, arc(m, centre, a, b, first, second), *feet))

    def assertReadBothWays(self, schema, scale):
        m = self.model(schema, scale)
        made = {name: self.bare(m, m.wall(), [across(m, self.outline(m, ends, k), 2, 1)]) for name, (ends, k, *_) in VARIANTS.items()}
        written = ifcopenshell.open(str(m.write(self.dir / 'model.ifc')))
        reader = self.ifc.Reader(written)
        failures = []
        for name, opening in made.items():
            ends, k, both_matter, drawn = VARIANTS[name]
            eccentric, feet, points = readings(THIN_CENTRE, THIN_A, THIN_B, ends, k)
            whole = union(eccentric, feet, points)
            try:
                got = reader.extent(written.by_guid(opening.GlobalId), LINES)
            except Exception as error:  # noqa: BLE001 - every variant is reported, not only the first
                failures.append((name, 'refused', str(error)))
                continue
            kernel = kernel_bounds(opening)
            plane = [got[0], got[2]]
            shift = (2, 1)
            for axis, (lo, hi), (want_lo, want_hi), (k_lo, k_hi) in zip('sh', plane, whole, (kernel[0], kernel[2])):
                want_lo, want_hi = want_lo + shift['sh'.index(axis)], want_hi + shift['sh'.index(axis)]
                where = (name, axis, 'got', (round(lo, 7), round(hi, 7)), 'both arcs and the points', (round(want_lo, 7), round(want_hi, 7)), 'kernel', (round(k_lo, 7), round(k_hi, 7)))
                if abs(lo - want_lo) > 1e-5 or abs(hi - want_hi) > 1e-5:
                    failures.append(('not the box of both arcs and the points',) + where)
                if not (lo <= k_lo + 1e-6 and k_hi <= hi + 1e-6):
                    failures.append(('smaller than the solid',) + where)
                if drawn and not (k_lo <= want_lo + 0.01 and k_hi >= want_hi - 0.01):
                    failures.append(('the kernel draws another arc',) + where)
            if not (got[1][0] <= kernel[1][0] + 1e-6 and kernel[1][1] <= got[1][1] + 1e-6):
                failures.append(('smaller than the solid across the wall', name, got[1], kernel[1]))
            if both_matter:  # The fixture is what it says: each reading gives a side of the box.
                for without in (union(feet, points), union(eccentric, points)):
                    if all(abs(whole[i][j] - without[i][j]) < 1e-4 for i in range(2) for j in range(2)):
                        failures.append(('one reading is enough here', name, whole, without))
        self.assertEqual([], failures, (schema, scale))

    def test_ifc4_metre_trim_points_off_a_thin_ellipse_are_read_both_ways(self):
        self.assertReadBothWays('IFC4', 1)

    def test_ifc4_millimetre_trim_points_off_a_thin_ellipse_are_read_both_ways(self):
        self.assertReadBothWays('IFC4', 1000)

    def test_ifc2x3_millimetre_trim_points_off_a_thin_ellipse_are_read_both_ways(self):
        self.assertReadBothWays('IFC2X3', 1000)

    def test_a_trim_point_0_2_percent_off_a_thin_ellipse_is_refused(self):
        for schema, scale in (('IFC4', 1), ('IFC4', 1000), ('IFC2X3', 1000)):
            m = self.model(schema, scale)
            # A thin arch at s 4.1 to 5.3, clear of the window past the end of the wall (s 5.5 to 6).
            centre, a, b = (0.6, 0.4), 0.6, 0.02
            made = {
                'pushed 0.09% outwards': (self.beside(m, [across(m, self.outline(m, (3, 177), 1.0009, centre, a, b), 4.1, 1)]), PAST_THE_END),
                'pulled 0.09% inwards': (self.beside(m, [across(m, self.outline(m, (3, 177), 0.9991, centre, a, b), 4.1, 1)]), PAST_THE_END),
                'pushed 0.2% outwards': (self.beside(m, [across(m, self.outline(m, (3, 177), 1.002, centre, a, b), 4.1, 1)]), OUTSIDE),
                'pulled 0.2% inwards': (self.beside(m, [across(m, self.outline(m, (100, 170), 0.998, centre, a, b), 4.1, 1)]), OUTSIDE),
            }
            report, outcome = self.read(m)
            self.assertOutcomes({name: wanted for name, (_, wanted) in made.items()}, {name: outcome(window) for name, (window, _) in made.items()})
            details = self.details(report)
            for name, (window, wanted) in made.items():
                if wanted == OUTSIDE:
                    extent = details[window.GlobalId].partition('its extent is not known')
                    self.assertTrue(extent[1] and 'off its ellipse' in extent[2], (schema, name, details[window.GlobalId]))


if __name__ == '__main__':
    unittest.main()
