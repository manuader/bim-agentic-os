"""P8-26: follow-ups of P8-25 on how the pieces of an outline with a spline are closed and on the work of reading joins.

- The end-to-start merge: when the last piece of an outline does not reach the end before it but ends near its start,
  it is joined in front of the first piece, whose start is moved onto that end. A first piece that is a stub back onto
  that end (pieces: the line from q to (0, 0), the spline from (0, 0) to (10, 0), the line from (10.02, -0.02), 28 mm
  off the end of the spline, past 0.25 % of the size, to (0, 0)) left a segment of no length at (0, 0), and the read
  failed (division by zero; the opening was skipped as INVALID_GEOMETRY). Every vertex of the first piece on that end
  now goes, as at any other join, and it is bounded by its control points.
- The neighbour walk that reads the angle of a join (P8-25) passes the straight segments near it; vertices packed near
  many joins made those walks long (each join walks past all of them). Every vertex walked past is now charged to the
  work budget of the opening like a pair of segments compared: 400 polylines of 0.3 mm in a 0.3 mm cluster, each
  starting 2e-7 m off the end before it, are refused (`too many parts`), 100 of them still bounded.
- The gaps noted at the vertices dropped when an outline is closed are matched by their index, not by id(): a stub
  onto a vertex that the last piece ends on as the same point object no longer moves a join elsewhere (read the same
  as with equal points that are distinct objects).
- An outline drawn from the line, closed onto the end of its spline without a piece of no length: the last segment is
  moved onto the start of the line, so read from there its join took that segment, short at the end of the flattened
  spline, as a direction (about 4.9 degrees) and refused the 2 degree fold with the loop of P8-24. The join is now at
  the end of the last piece, as any other join is at the end before it, its angle read from its neighbours as drawn:
  the 2 degree fold, bounded with and without the loop, as with the piece of no length (P8-25).

Fixtures are authored with IfcOpenShell (IFC4, in m and mm) and checked against their curves evaluated here (de Boor),
not the geometry kernel, which makes no solid of an outline with a spline segment (P8-19). No file from a real authoring
tool is used. Each outline is placed at s 2, h 1.
"""
import math
import unittest
from unittest import mock

from test_import_arched_openings import across, composite
from test_import_clipped_openings import OUTSIDE
from test_import_spline_arches import spline
from test_import_spline_join_angles import CROSSING_TOLERANCE, END_TOLERANCE, GAP, JOIN, OFFSETS, folded, size
from test_import_spline_joins import LOOPED, START, STRAIGHT, crossings
from test_import_spline_trims import SplineTrims, at, between, expanded, homogeneous, part, trimmed
from test_import_thirdparty import Annotated

FOLD = 2  # degrees: the line folds back along the spline, so the join gets the 0.25 % cap (P8-24)
FORMS = {'with the loop': LOOPED, 'without the loop': STRAIGHT}

ARCH = ([(0, 0), (5, 2), (10, 0)], 2, [3, 3], [0, 1], None)  # a quadratic spline from (0, 0) to (10, 0)
FAR = (10.02, -0.02)  # where the last line starts: 28 mm off the end of the spline, past 0.25 % of the size
STUBS = [(0.01, -0.01), (0.02, 0.0), (-0.01, 0.01)]  # where the first line, a stub onto (0, 0), starts

CLUSTER = (5.0, -1.0 + 1e-6)  # the corner of the cluster, 1e-6 m above the line it follows
STEP, WIDE = 2e-7, 3e-4  # each polyline of the cluster starts STEP above the end of the one before and is WIDE long
PACKED, SPARSE = 400, 100


def merged(q):
    """The stub from q onto (0, 0), the spline, the line from FAR back to (0, 0)."""
    return lambda m: composite(m, m.polyline([q, (0, 0)], closed=False), spline(m, *ARCH), m.polyline([FAR, (0, 0)], closed=False))


def cluster(count):
    """`count` polylines WIDE long, back and forth, each starting STEP above the end of the one before."""
    lines = []
    for i in range(count):
        y = CLUSTER[1] + i * STEP
        a, b = (CLUSTER[0], y), (CLUSTER[0] + WIDE, y)
        lines.append([b, a] if i % 2 else [a, b])
    return lines


def packed(count):
    """The spline, down and back to the cluster, the cluster, then on to (0, -1) and up to the start of the spline."""
    after = [(CLUSTER[0], CLUSTER[1] + count * STEP), (0, -1), (0, 0)]
    return [[(10, 0), (10, -1), (5, -1)]] + cluster(count) + [after]


def back(ifc, form):
    """The part of `form` from START to 3, from its end at (10, 0) back to its start, as the importer holds it."""
    degree, knots, points = ifc._spline_part((form[1], expanded(form), homogeneous(form)), START, 3)
    return degree, [knots[-1] + knots[0] - k for k in knots[::-1]], points[::-1]


# A stub from S onto X, X 1 mm along the spline from its end at (10, 0); the spline back to its start; the line from
# there round to X folding back at 2 degrees along the spline. The last line ends on X: as the same point object or not.
SHARED = [((9.999, 0.0), (10.0, -0.001)), ((9.9988, -0.0001), (9.9991, -0.0012)), ((10.0007, 0.0004), (10.002, 0.0))]


# A valid outline whose closing join is inside one polyline (no end-to-start merge) and whose ends are 35 mm apart: the
# last segment, moved onto the start, passes near the spline there; read at the end only, that false crossing fell
# outside the allowance (review of P8-26).
REVIEWED = [(6.422, 4.804), (6.438, 4.835), (-6.48, -3.045), (4.97, 6.508), (4.148, 5.634)]  # S, E, A, C, D


def reviewed(ifc):
    s, e, a, c, d = REVIEWED

    def arc(p, middle, q):
        return 'spline', (2, [0.0, 0.0, 0.0, 1.0, 1.0, 1.0], [(*p, 1.0), (*middle, 1.0), (*q, 1.0)])

    def line(*points):
        return 'line', [(*p, 0.0) for p in points]

    return [line(s, e), arc(e, (-0.912, 0.554), a), arc(c, (-2.212, 3.757), a), arc(d, (7.794, 6.818), c), line(d, e)]


def watching():
    """math.atan2 watched for a direction taken towards a vertex on the one it is read from."""
    seen, real = [], math.atan2

    def watched(y, x):
        if y == 0 and x == 0:
            seen.append((y, x))
        return real(y, x)

    return seen, mock.patch.object(math, 'atan2', watched)


class SplineJoinFollowUps4(Annotated):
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
    def piece(m, form):
        return trimmed(m, spline(m, *form), ('p', at(form, START)), ('p', at(form, 3)))

    @classmethod
    def line_first(cls, form, offset):
        """The line, then the spline, which ends 1e-3 m off the start of the line: no piece closes it."""
        return lambda m: composite(m, m.polyline(folded(FOLD, offset), closed=False), cls.piece(m, form))

    @staticmethod
    def packed_outline(count):
        return lambda m: composite(m, spline(m, *ARCH), *[m.polyline(line, closed=False) for line in packed(count)])

    def test_a_first_stub_back_onto_the_last_end_is_merged_and_bounded(self):
        cases = {f'a stub from {q} onto the last end': (merged(q), ARCH, [(0, 1)], ARCH[0], [q, FAR]) for q in STUBS}
        seen, watch = watching()
        for scale in (1, 1000):
            with watch:
                self.assertBounded('IFC4', scale, cases)
        self.assertEqual([], seen, 'a direction out of a vertex was taken towards a vertex on it (atan2(0, 0))')

    def test_a_first_stub_back_onto_the_last_end_given_to_crossings_leaves_no_segment_of_no_length(self):
        arch = self.ifc._spline_part((ARCH[1], expanded(ARCH), homogeneous(ARCH)), 0, 1)
        failures = []
        for q in STUBS:
            chain = [('line', [(*q, 0.0), (0.0, 0.0, 0.0)]), ('spline', arch), ('line', [(*FAR, 0.0), (0.0, 0.0, 0.0)])]
            try:
                self.ifc._crossings(chain, lambda count=1: None)
            except Exception as error:  # noqa: BLE001 - every case is reported
                failures.append((q, type(error).__name__, str(error)))
        self.assertEqual([], failures)

    def test_the_neighbour_walk_is_charged_to_the_work_budget(self):
        self.refused({f'{PACKED} polylines packed near their joins': self.packed_outline(PACKED)}, 'too many parts')
        for scale in (1, 1000):
            self.assertBounded('IFC4', scale, {f'{SPARSE} polylines packed near their joins': (self.packed_outline(SPARSE), ARCH, [(0, 1)], ARCH[0], [(10, -1), (0, -1)])})

    def test_the_neighbour_walk_given_to_crossings_is_charged(self):
        arch = self.ifc._spline_part((ARCH[1], expanded(ARCH), homogeneous(ARCH)), 0, 1)
        spent = {}
        for count in (SPARSE, PACKED):
            chain = [('spline', arch)] + [('line', [(*p, 0.0) for p in line]) for line in packed(count)]
            total = [0]

            def spend(parts=1):
                total[0] += parts

            self.ifc._crossings(chain, spend)
            spent[count] = total[0]
        # Each of the joins in the cluster walks past most of its vertices, 16 to a part: the work grows with the square
        # of the count, past the 8192 parts of an opening for 400 polylines, well within them for 100.
        self.assertGreater(spent[PACKED], 8 * spent[SPARSE], spent)
        self.assertGreater(spent[PACKED], 8192, spent)
        self.assertLess(spent[SPARSE], 2048, spent)

    def test_closing_gaps_are_matched_by_index_not_by_object(self):
        """The same outline, its last line ending on the end of the stub as that very point object or as an equal one,
        is read the same; both bounded."""
        piece, fold = back(self.ifc, LOOPED), math.radians(FOLD)
        results = {}
        for x, s in SHARED:
            for shared in (True, False):
                end = x if shared else tuple(list(x))
                chain = [('line', [s, x]), ('spline', piece), ('line', [at(LOOPED, START), (0, -2), (10 - 5 * math.cos(fold), -5 * math.sin(fold)), end])]
                try:
                    self.ifc._crossings(chain, lambda count=1: None)
                    results[(x, s, shared)] = 'bounded'
                except Exception as error:  # noqa: BLE001 - every case is reported
                    results[(x, s, shared)] = f'{type(error).__name__}: {error}'
        self.assertEqual({key: 'bounded' for key in results}, results)

    def test_a_closing_join_read_at_its_end_still_excuses_the_segment_moved_onto_its_start(self):
        try:
            self.ifc._crossings(reviewed(self.ifc), lambda count=1: None)
        except Exception as error:  # noqa: BLE001 - reported
            self.fail(f'{type(error).__name__}: {error}')

    def test_a_closing_gap_is_read_at_the_end_exactly_when_only_the_last_vertex_went(self):
        """P8-26 reads a closing join at the end of the last piece when only that vertex went; P8-25 at the start when a
        piece of no length or a stub onto the start went too."""
        piece = self.ifc._spline_part((LOOPED[1], expanded(LOOPED), homogeneous(LOOPED)), START, 3)
        start = self.ifc._flat(piece[2])[0]
        quiet = (start[0], start[1] - GAP, 0.0)
        line = [(x, y, 0.0) for x, y in folded(FOLD, OFFSETS['below'])]
        chains = {
            'line first, closed onto the end of the spline': ([('line', line), ('spline', piece)], 'end'),
            'closed by a polyline of no length below the start': ([('spline', piece), ('line', line[:-1] + [(*start, 0.0)]), ('line', [quiet, quiet])], 'start'),
            'closed by a stub from below the start onto it': ([('spline', piece), ('line', line[:-1] + [(*start, 0.0)]), ('line', [quiet, (*start, 0.0)])], 'start'),
        }
        read = {}
        for name, (chain, _) in chains.items():
            with mock.patch.object(self.ifc, '_closing_join', wraps=self.ifc._closing_join) as spy:
                self.ifc._crossings(chain, lambda count=1: None)
            said = [call.args for call in spy.call_args_list]
            read[name] = ['end' if self.ifc._closing_join(*args) is not None else 'start' for args in said]
        self.assertEqual({name: [wanted] for name, (_, wanted) in chains.items()}, read)
        self.assertEqual((1.0, 1.0), self.ifc._closing_join((0.0, 0.0), (1.0, 1.0), 4, 5))
        self.assertIsNone(self.ifc._closing_join((0.0, 0.0), (1.0, 1.0), 3, 5))

    def test_a_line_first_outline_closed_onto_the_end_of_its_spline_reads_its_fold(self):
        cases = {}
        for said, form in FORMS.items():
            for where, offset in OFFSETS.items():
                cases[f'the line first, {where} the end of the spline {said}, no piece closing it'] = (self.line_first(form, offset), form, [(START, 3)], part(form, START, 3), folded(FOLD, offset))
        seen, watch = watching()
        for scale in (1, 1000):
            with watch:
                self.assertBounded('IFC4', scale, cases)
        self.assertEqual([], seen, 'a direction out of a vertex was taken towards a vertex on it (atan2(0, 0))')

    def test_the_fixtures_are_what_they_say(self):
        whole = size(ARCH[0] + [FAR] + STUBS)
        # The last line starts past 0.25 % of the size from the end of the spline, so it is not joined there; it ends on
        # the start of the spline, within 0.25 % of the size of the start of each stub, so it is merged in front of it.
        self.assertGreater(math.dist(FAR, ARCH[0][-1]), END_TOLERANCE * whole)
        for q in STUBS:
            self.assertTrue(0 < math.dist(q, (0, 0)) < END_TOLERANCE * size(ARCH[0] + [FAR, q]), q)
        self.assertEqual([], crossings([between(ARCH, 0, 1), [FAR, (0, 0)]]))
        # The cluster: every vertex of it within the flattening (0.01 % of the size) of every other, its steps apart.
        corners = [p for line in cluster(PACKED) for p in line]
        reach = CROSSING_TOLERANCE * size(ARCH[0] + [(10, -1), (0, -1)])
        self.assertLess(math.dist(min(corners), max(corners)), reach)
        self.assertGreater(STEP, 1e-9 * 11)
        for count in (SPARSE, PACKED):
            lines = packed(count)
            self.assertTrue(all(0 < math.dist(a[-1], b[0]) <= STEP + 1e-6 for a, b in zip(lines, lines[1:])), count)
            self.assertEqual((0, 0), lines[-1][-1])
        # The line-first outline: the line starts 1e-3 m off the end of the spline and folds back at 2 degrees.
        for offset in OFFSETS.values():
            line = folded(FOLD, offset)
            self.assertAlmostEqual(GAP, math.dist(line[0], JOIN), 12)
            self.assertAlmostEqual(FOLD, math.degrees(math.atan2(-line[1][1], JOIN[0] - line[1][0])), 9)
            self.assertEqual(at(LOOPED, START), line[-1])
        # The stubs of the shared-point outlines end within 0.25 % of the size of the end of the spline.
        for x, s in SHARED:
            self.assertLess(math.dist(x, JOIN), 2e-3)
            self.assertLess(math.dist(x, s), 2e-3)


del SplineTrims  # only its helpers are used here: its tests run in their own module


if __name__ == '__main__':
    unittest.main()
