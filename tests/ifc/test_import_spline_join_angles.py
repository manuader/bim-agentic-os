"""P8-24: follow-ups of P8-22 on the crossing allowance near a join where two pieces of a spline outline do not quite meet.

The allowance is the gap plus 0.01 % of the size of the outline (the flattening), over the sine of the angle between the
pieces at the join, never more than 0.25 % of that size (the cap). Pinned here on a 10 m outline whose point-trimmed spline
makes a 10 mm loop about 25 mm before its end, where a line starts 1e-3 m below or past it:
- the line leaving at 10 degrees from the spline: the allowance is about 12 mm, so the loop is refused;
- the line folding back at 2 degrees along the spline: the allowance would be about 58 mm and is capped at 0.25 % of the
  10.39 m size, 26 mm, which holds the loop, so it passes and is bounded like any trimmed spline;
- a join with no piece before it (the outline starts with a polyline of no length, 1e-3 m below the end of the spline,
  and is left open): there is no angle there, so it gets the gap allowance, as at a right angle, and the loop is refused
  (it was given the cap before P8-24 and passed);
- a spline that leaves its join square to the next line and curves back towards it: the angle is read from the
  flattened segments next to the join, which meet the line at about 80.5 degrees, so the allowance is about 5 mm for a
  4 mm gap. Where the line
  moved onto the join cuts the hook 8 to 15 mm from it, the outline is refused though its curves stay 1.5 mm apart: a
  refusal, never a wrong box. A hook that stays behind the join is bounded; one that really crosses the line is refused.

Fixtures are authored with IfcOpenShell (IFC4, in m and mm) and checked against their curves evaluated here (de Boor),
not the geometry kernel, which makes no solid of an outline with a spline segment (P8-19). No file from a real authoring
tool is used. Each outline is placed at s 2, h 1.
"""
import math
import unittest

from test_import_arched_openings import across, composite
from test_import_clipped_openings import OUTSIDE
from test_import_spline_arches import spline
from test_import_spline_joins import LOOPED, START, STRAIGHT, crossings
from test_import_spline_trims import SplineTrims, at, between, domain, part, trimmed
from test_import_thirdparty import Annotated

CROSSING_TOLERANCE, END_TOLERANCE = 1e-4, 2.5e-3  # of the importer, shares of the size of the outline
GAP = 1e-3
OFFSETS = {'below': (0, -1), 'past': (1, 0)}  # where the line starts, from the end of the spline at (10, 0)
JOIN = (10, 0)
BOTTOM = -2  # the outlines reach down to h -2, so their size is about 10.39 m


def folded(degrees, offset):
    """From just off the end of the spline back along it at `degrees` from it, 5 m, then down and back to its start."""
    a = math.radians(degrees)
    return [(10 + GAP * offset[0], GAP * offset[1]), (10 - 5 * math.cos(a), -5 * math.sin(a)), (0, BOTTOM), at(LOOPED, START)]


QUIET = (10, -GAP)  # the polyline of no length that starts the outline without neighbours, 1e-3 m below the join


def open_after(form):
    """After the spline, from its start down and to the right, ending 2 m below the join: the outline is not closed."""
    return [at(form, START), (0, BOTTOM), (10, BOTTOM)]


HOOK_GAP = 4e-3


def hook(reach):
    """A cubic spline from the join, leaving it along -s, that bends down and comes back to s `reach` about 11 mm below
    it, then goes off to (9.9, -0.1)."""
    points = [JOIN, (9.994, 0), (9.99, -0.006), (reach, -0.008), (reach, -0.014), (9.99, -0.02), (9.95, -0.05), (9.9, -0.1)]
    return points, 3, [4, 1, 1, 1, 1, 4], [0, 1, 2, 3, 4, 5], None


HOOKS = {'behind the join': 9.996, 'between the line and the join': 10.003, 'across the line': 10.009}
# From the end of the hook round the outline to just past the join, from where the line comes down at a right angle.
AROUND = [(9.9, -0.1), (0, -0.1), (0, BOTTOM), (10, BOTTOM), (10 + HOOK_GAP, 0)]


def size(points):
    return math.dist(*zip(*((min(c), max(c)) for c in zip(*points))))


class SplineJoinAngles(Annotated):
    maxDiff = None
    setUpClass = SplineTrims.__dict__['setUpClass']
    setUp, model, read, bare, beside, details, window = SplineTrims.setUp, SplineTrims.model, SplineTrims.read, SplineTrims.bare, SplineTrims.beside, SplineTrims.details, SplineTrims.window
    assertOutcomes, assertBounded = SplineTrims.assertOutcomes, SplineTrims.assertBounded

    def refused(self, cases, cause):
        for scale in (1, 1000):
            m = self.model('IFC4', scale)
            made = {name: self.beside(m, [across(m, m.polygon(outline(m)), 2, 1)]) for name, outline in cases.items()}
            report, outcome = self.read(m)
            self.assertOutcomes(dict.fromkeys(made, OUTSIDE), {name: outcome(window) for name, window in made.items()})
            for name, window in made.items():
                detail = self.details(report)[window.GlobalId]
                extent = detail.partition('its extent is not known')
                self.assertTrue(extent[1] and cause in extent[2], (scale, name, detail))

    @staticmethod
    def fold(form, degrees, offset):
        return lambda m: composite(m, trimmed(m, spline(m, *form), ('p', at(form, START)), ('p', at(form, 3))), m.polyline(folded(degrees, offset), closed=False))

    @staticmethod
    def quiet(form):
        return lambda m: composite(m, m.polyline([QUIET, QUIET], closed=False), trimmed(m, spline(m, *form), ('p', at(form, START)), ('p', at(form, 3))), m.polyline(open_after(form), closed=False))

    @staticmethod
    def hooked(reach):
        return lambda m: composite(m, spline(m, *hook(reach)), m.polyline(AROUND, closed=False))

    def test_a_loop_near_a_10_degree_join_is_refused(self):
        self.refused({f'a line leaving at 10 degrees, starting {GAP} m {said} the end of a spline with a loop': self.fold(LOOPED, 10, offset) for said, offset in OFFSETS.items()}, 'crosses itself')

    def test_the_same_loop_beside_a_2_degree_fold_passes_under_the_cap(self):
        cases = {f'a line folding back at 2 degrees, starting {GAP} m {said} the end of a spline with a loop': (self.fold(LOOPED, 2, offset), LOOPED, [(START, 3)], part(LOOPED, START, 3), folded(2, offset))
                 for said, offset in OFFSETS.items()}
        cases.update({f'a line leaving at {degrees} degrees, starting {GAP} m {said} the end of a spline without the loop': (self.fold(STRAIGHT, degrees, offset), STRAIGHT, [(START, 3)], part(STRAIGHT, START, 3), folded(degrees, offset))
                      for degrees in (10, 2) for said, offset in OFFSETS.items()})
        for scale in (1, 1000):
            self.assertBounded('IFC4', scale, cases)

    def test_a_join_without_neighbours_gets_the_gap_allowance(self):
        self.refused({'an open outline starting with a polyline of no length 1e-3 m below the end of a spline with a loop': self.quiet(LOOPED)}, 'crosses itself')
        cases = {'the same without the loop': (self.quiet(STRAIGHT), STRAIGHT, [(START, 3)], part(STRAIGHT, START, 3), [QUIET] + open_after(STRAIGHT))}
        for scale in (1, 1000):
            self.assertBounded('IFC4', scale, cases)

    def test_a_spline_that_curves_back_towards_its_join_is_read_from_the_join(self):
        self.refused({f'a hook {said}': self.hooked(HOOKS[said]) for said in ('between the line and the join', 'across the line')}, 'crosses another segment')
        form = hook(HOOKS['behind the join'])
        cases = {'a hook behind the join': (self.hooked(HOOKS['behind the join']), form, [domain(form)], form[0], AROUND)}
        for scale in (1, 1000):
            self.assertBounded('IFC4', scale, cases)

    def test_the_fixtures_are_what_they_say(self):
        loop = between(LOOPED, START, 3, 999)
        controls = part(LOOPED, START, 3)
        # The spline ends along -s (its last control points are on h 0), so the line leaves it at the angle given.
        self.assertEqual([0, 0, 0], [p[1] for p in LOOPED[0][-3:]])
        for degrees in (10, 2):
            for offset in OFFSETS.values():
                line = folded(degrees, offset)
                self.assertAlmostEqual(degrees, math.degrees(math.atan2(-line[1][1], 10 - line[1][0])), 9)
                found = crossings([loop, line])
                self.assertEqual(1, len(found), (degrees, offset, found))
                away = math.dist(found[0], JOIN)
                self.assertTrue(0.02 < away < 0.03, found)
                gap = math.dist(line[0], JOIN)
                cap = END_TOLERANCE * size(controls + line)
                allowance = min(cap, (gap + CROSSING_TOLERANCE * size(controls + line)) / math.sin(math.radians(degrees)))
                # 10 degrees: about 12 mm, the loop is past it; 2 degrees: the cap, 26 mm, which holds the loop by 0.6 mm.
                if degrees == 10:
                    self.assertTrue(0.011 < allowance < 0.012 and allowance < away - 0.01, (allowance, away))
                else:
                    self.assertTrue(allowance == cap and 0.0259 < cap and cap > away + 0.0005, (allowance, cap, away))
                self.assertEqual([], crossings([between(STRAIGHT, START, 3, 999), folded(degrees, offset)]))
        # Without neighbours: the loop is 25.4 mm from the start of the outline, within the 26 mm cap, past the gap
        # allowance of 2 mm; the outline is open by 2 m.
        others = [QUIET] + open_after(LOOPED)
        found = crossings([[QUIET], loop, open_after(LOOPED)])
        self.assertEqual(1, len(found), found)
        whole = size(controls + others)
        self.assertTrue(GAP + CROSSING_TOLERANCE * whole + 0.02 < math.dist(found[0], QUIET) < END_TOLERANCE * whole, (found, whole))
        self.assertEqual([], crossings([[QUIET], between(STRAIGHT, START, 3, 999), open_after(STRAIGHT)]))
        # The hooks leave the join along -s, square to the line that comes down into it; their flattened segment next
        # to the join meets the line at about 80.5 degrees, so the allowance is about 5 mm (the gap plus the flattening
        # at a right angle, 5.04 mm, checked here). Moved onto the join, the line cuts the hook between them 8 to 15 mm from it;
        # the line where it is crosses only the hook across it; the hook behind the join meets neither.
        line, moved = AROUND[-2:], [AROUND[-2], JOIN]
        self.assertEqual((JOIN[0], BOTTOM), AROUND[-2])
        for said, reach in HOOKS.items():
            form = hook(reach)
            curve = between(form, *domain(form), 4000)
            self.assertEqual((9.994, 0), form[0][1])
            whole = size(form[0] + AROUND)
            allowance = HOOK_GAP + CROSSING_TOLERANCE * whole
            self.assertTrue(0.005 < allowance < 0.0052 < END_TOLERANCE * whole, allowance)
            cut, true = crossings([curve, moved]), crossings([curve, line])
            if said == 'behind the join':
                self.assertEqual(([], []), (cut, true))
                self.assertTrue(all(p[0] <= 10 for p in curve))
            elif said == 'between the line and the join':
                self.assertEqual([], true)
                self.assertEqual(2, len(cut), cut)
                self.assertTrue(all(allowance + 0.003 < math.dist(p, JOIN) < 0.02 for p in cut), cut)
                # The curves stay farther apart than the crossing tolerance: 1.5 mm at the tip of the hook.
                tip = max(curve)
                self.assertGreater(10 + HOOK_GAP * (1 + tip[1] / -BOTTOM) - tip[0], 0.0015)
                self.assertGreater(0.0015, CROSSING_TOLERANCE * whole + 0.0004)
            else:
                self.assertEqual(2, len(true), true)
                self.assertTrue(all(allowance < math.dist(p, JOIN) for p in true), true)


del SplineTrims  # only its helpers are used here: its tests run in their own module


if __name__ == '__main__':
    unittest.main()
