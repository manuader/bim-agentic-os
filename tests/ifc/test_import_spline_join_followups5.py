"""P8-27: follow-ups of P8-26 on the work of reading crossings near meetings, and on points shared between pieces.

- Where an end of a segment lies on another (a candidate meeting), whether the polyline crosses there is read from its
  vertices before and after that point, past those on the line of the other (`beyond`). A polyline whose vertices run
  along a straight part of a spline made those walks long: each of its vertices on the spline walks past all the others
  on its line, so the work grew with the square of their count and was not charged. Every vertex walked past is now
  charged to the work budget of the opening like a pair of segments compared: a straight quadratic spline from (0, 0)
  to (10, 0) whose outline comes back along it, from (8, 0) to (2, 0), through 400 vertices, is refused (`too many
  parts`), through 100 still bounded (it runs along the spline, touching it, so it does not cross it).
- A point shared between pieces as one object (P8-26 matched the gaps noted at the closing vertices by index, not by
  id()): the importer makes a new tuple of every point it reads (`Reader.point`, every index of an
  `IfcIndexedPolyCurve`, every point of a flattened spline), even of one `IfcCartesianPoint` used by two pieces, and
  `_crossings` takes the plan of each (a new tuple), so the case of two vertices that are one object is reached only by
  giving `_crossings` plan points directly (P8-26 pins it so). Pinned here from an IFC file whose stub, spline and last
  line share the `IfcCartesianPoint` at (0, 0): the chain read from it holds distinct objects there, and it is bounded
  as with distinct points (P8-26).

Fixtures are authored with IfcOpenShell (IFC4, in m and mm) and checked against their curves evaluated here (de Boor),
not the geometry kernel, which makes no solid of an outline with a spline segment (P8-19). No file from a real authoring
tool is used. Each outline is placed at s 2, h 1.
"""
import unittest
from unittest import mock

from spline_join_checks import refused, watching
from test_import_arched_openings import composite
from test_import_spline_arches import spline
from test_import_spline_join_followups4 import ARCH, FAR, STUBS
from test_import_spline_joins import crossings
from test_import_spline_trims import SplineTrims, between, expanded, homogeneous
from test_import_thirdparty import Annotated

FLAT = ([(0, 0), (5, 0), (10, 0)], 2, [3, 3], [0, 1], None)  # a straight quadratic spline from (0, 0) to (10, 0)
FROM, TO = 8, 2  # the outline comes back along the spline from (FROM, 0) to (TO, 0)
LONG, SHORT = 400, 100


def along(count):
    """The outline after the spline: down, back up onto it at s FROM, along it through `count` vertices to s TO, down
    and back to its start."""
    run = [(FROM - (FROM - TO) * i / (count - 1), 0.0) for i in range(count)]
    return [(10, 0), (10, -1), (FROM, -1)] + run + [(TO, -1), (0, -1), (0, 0)]


def shared(q):
    """The outline of P8-26 (the stub from q onto (0, 0), the spline, the line from FAR back to (0, 0)), its stub, spline
    and last line using one IfcCartesianPoint at (0, 0)."""
    def outline(m):
        origin = m.pt(0, 0)
        curve = spline(m, *ARCH)
        curve.ControlPointsList = [origin] + list(curve.ControlPointsList)[1:]
        stub = m.f.create_entity('IfcPolyline', Points=[m.pt(*q), origin])
        last = m.f.create_entity('IfcPolyline', Points=[m.pt(*FAR), origin])
        return composite(m, stub, curve, last)
    return outline


class SplineJoinFollowUps5(Annotated):
    maxDiff = None
    setUpClass = SplineTrims.__dict__['setUpClass']
    setUp, model, read, bare, beside, details, window = SplineTrims.setUp, SplineTrims.model, SplineTrims.read, SplineTrims.bare, SplineTrims.beside, SplineTrims.details, SplineTrims.window
    assertOutcomes, assertBounded = SplineTrims.assertOutcomes, SplineTrims.assertBounded
    refused = refused

    @staticmethod
    def along_outline(count):
        return lambda m: composite(m, spline(m, *FLAT), m.polyline(along(count), closed=False))

    def test_the_walk_past_vertices_on_the_line_of_a_meeting_is_charged_to_the_work_budget(self):
        self.refused({f'an outline back along its spline through {LONG} vertices': self.along_outline(LONG)}, 'too many parts')
        for scale in (1, 1000):
            self.assertBounded('IFC4', scale, {f'an outline back along its spline through {SHORT} vertices': (self.along_outline(SHORT), FLAT, [(0, 1)], FLAT[0], along(SHORT))})

    def test_the_walk_past_vertices_on_the_line_of_a_meeting_given_to_crossings_is_charged(self):
        flat = self.ifc._spline_part((FLAT[1], expanded(FLAT), homogeneous(FLAT)), 0, 1)
        spent = {}
        for count in (SHORT, LONG):
            chain = [('spline', flat), ('line', [(x, y, 0.0) for x, y in along(count)])]
            total = [0]

            def spend(parts=1):
                total[0] += parts

            self.ifc._crossings(chain, spend)
            spent[count] = total[0]
        # Each vertex of the run on the spline walks past the others of the run, 16 to a part: the work grows with the
        # square of the count, past the 8192 parts of an opening for 400 vertices, well within them for 100.
        self.assertGreater(spent[LONG], 8 * spent[SHORT], spent)
        self.assertGreater(spent[LONG], 8192, spent)
        self.assertLess(spent[SHORT], 2048, spent)

    def test_a_point_shared_by_pieces_in_an_ifc_file_is_read_as_distinct_objects(self):
        cases = {f'a stub from {q} onto the last end, sharing (0, 0) with the spline and the last line': (shared(q), ARCH, [(0, 1)], ARCH[0], [q, FAR]) for q in STUBS}
        seen, watch = watching()
        for scale in (1, 1000):
            with watch, mock.patch.object(self.ifc, '_crossings', wraps=self.ifc._crossings) as spy:
                self.assertBounded('IFC4', scale, cases)
            chains = [call.args[0] for call in spy.call_args_list if any(kind == 'spline' for kind, _ in call.args[0])]
            self.assertEqual(len(cases), len(chains), scale)
            for chain in chains:
                kinds, (stub, _, last) = [kind for kind, _ in chain], [part for _, part in chain]
                self.assertEqual(['line', 'spline', 'line'], kinds)
                # Both ends at (0, 0) are 3-D tuples of their own, so their plans are new tuples too.
                self.assertEqual((0.0, 0.0), stub[-1][:2])
                self.assertEqual((0.0, 0.0), last[-1][:2])
                self.assertIsNot(stub[-1], last[-1])
                self.assertEqual(3, len(stub[-1]))
        self.assertEqual([], seen, 'a direction out of a vertex was taken towards a vertex on it (atan2(0, 0))')

    def test_the_fixtures_are_what_they_say(self):
        # The spline is straight along h 0; the run is on it, between its ends, and nothing crosses it strictly.
        self.assertTrue(all(abs(y) < 1e-12 and -1e-12 < x < 10 + 1e-12 for x, y in between(FLAT, 0, 1)))
        for count in (SHORT, LONG):
            line = along(count)
            run = line[3:3 + count]
            self.assertEqual(count, len(run))
            self.assertEqual([(FROM, 0.0), (TO, 0.0)], [run[0], run[-1]])
            self.assertTrue(all(y == 0.0 and 0 < x < 10 for x, y in run), count)
            self.assertEqual(len(run), len(set(run)))
            self.assertEqual([], crossings([[(0, 0), (10, 0)], line]))
            self.assertEqual((0, 0), line[-1])


del SplineTrims  # only its helpers are used here: its tests run in their own module


if __name__ == '__main__':
    unittest.main()
