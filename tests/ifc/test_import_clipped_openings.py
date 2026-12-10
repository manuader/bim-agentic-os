"""P8-15: an opening box that sticks out past the base, the top or an end of its wall imports as the part that is in
the wall, for extruded walls and for meshes already cut by it; an opening that has only a Reference representation is
read from it when the wall's mesh is cut by it. Anything that would be a guess keeps a typed reason.

Fixtures are authored here with IfcOpenShell; no file from a real authoring tool is used. They are those of P8-10:
wall coordinates (s along, d across, h up) on a rotated storey, and a body at s 0 to 6, d -0.15 to 0.15, h 0 to 3.
"""
import unittest

import test_import_cut_walls as cut
import test_import_faceted_boxes as faceted
import test_import_horizontal_openings as horizontal
import test_import_wall_offset as offset
from test_import_cut_walls import THROUGH, WINDOW_VOID, carved, merged
from test_import_faceted_boxes import BODY, UNSUPPORTED, box
from test_import_horizontal_openings import ALONG, LENGTH, ROOT, START, WALL
from test_import_thirdparty import Annotated, derived, load, world_box
from test_import_wall_elevation import CENTRED, ON_A_FACE, clipped, lying, outline, standing

OUTSIDE = ['opening_outside_host']
# name -> (class, the opening's s and h, the s and h of what is in the wall)
EDGES = {
    'below the base': ('IfcDoor', ((3, 3.9), (-0.1, 2.1)), ((3, 3.9), (0, 2.1))),
    'before the start': ('IfcWindow', ((-0.5, 0.7), (0.9, 2.4)), ((0, 0.7), (0.9, 2.4))),
    'past the end': ('IfcWindow', ((5.5, 6.7), (0.9, 2.4)), ((5.5, 6), (0.9, 2.4))),
    'above the top': ('IfcWindow', ((1, 2.2), (2, 3.5)), ((1, 2.2), (2, 3))),
    'round a corner': ('IfcWindow', ((5, 8), (2.5, 4)), ((5, 6), (2.5, 3))),
}


def void(s, h):
    return s, THROUGH, h


def hole(s, h):
    """The BIM-IR geometry of a door or window in that rectangle of the wall."""
    return [round(v, 9) for v in (*(START[i] + s[0] * ALONG[i] for i in (0, 1)), *(START[i] + s[1] * ALONG[i] for i in (0, 1)), h[0], h[1] - h[0])]


def opening_forms(m):
    """name -> (s, h) -> opening item."""
    return {
        'vertical': lambda s, h: lying(m, s[0], s[1] - s[0], h[0], h[1] - h[0], -0.2, 0.2),
        'horizontal': lambda s, h: standing(m, s[0], s[1] - s[0], h[0], h[1] - h[0]),
        'brep': lambda s, h: faceted.brep(m, box(s, (-0.15, 0.4), h)),
    }


def only_reference(opening):
    shape, = opening.Representation.Representations
    shape.RepresentationIdentifier = 'Reference'


class ClippedOpenings(Annotated):
    maxDiff = None
    setUp, model, read = horizontal.HorizontalOpenings.setUp, horizontal.HorizontalOpenings.model, horizontal.HorizontalOpenings.read
    assertPrism, assertOutcomes = offset.WallOffset.assertPrism, faceted.FacetedBoxes.assertOutcomes

    @classmethod
    def setUpClass(cls):
        cls.ifc = load()
        (ROOT / '.bim/ifc-tests').mkdir(parents=True, exist_ok=True)

    def edges(self, m, wall, form, sized=True, reference=False):
        """The fills of the openings of EDGES; `sized` ones say the size of what is in the wall."""
        fills = []
        for ifc_class, sticking, inside in EDGES.values():
            size = dict(zip(('OverallWidth', 'OverallHeight'), (hi - lo for lo, hi in inside))) if sized else {}
            fill, opening = m.fill(wall, [form(*sticking)], ifc_class, **size)
            if reference:
                only_reference(opening)
            fills.append(fill)
        return fills

    def assertEdgesImport(self, schema, scale):
        m = self.model(schema, scale)
        voids = [void(*inside) for _, _, inside in EDGES.values()]
        volume = (6 * 3 - sum((s[1] - s[0]) * (h[1] - h[0]) for s, _, h in voids)) * 0.3
        bodies = {'extruded': lambda: lying(m), 'standing': lambda: standing(m)}
        bodies.update({name: lambda form=form: form(*voids) for name, form in cut.forms(m).items()})
        made = {}
        for name, body in bodies.items():
            mesh = name not in ('extruded', 'standing')
            for shape, form in opening_forms(m).items():
                for said, options in (('sized', {}), ('not sized', dict(sized=False)), ('Reference', dict(reference=True))):
                    if said == 'Reference' and not mesh:
                        continue
                    wall = m.wall(body(), ON_A_FACE if shape == 'brep' else CENTRED)
                    if mesh and shape == 'brep':  # The kernel sees the holes in the mesh before any opening cuts it.
                        self.assertAlmostEqual(volume, world_box(wall)[2], places=6, msg=name)
                    made[f'{name}, {shape} opening, {said}'] = wall, *self.edges(m, wall, form, **options)
                    if not mesh and said == 'sized':  # The kernel cuts the same holes out of the wall.
                        self.assertPrism(WALL, wall, name)
                        self.assertAlmostEqual(volume, world_box(wall)[2], places=6, msg=name)
        report, outcome = self.read(m)
        wanted = [WALL, *(hole(*inside) for _, _, inside in EDGES.values())]
        self.assertOutcomes({name: wanted for name in made}, {name: [outcome(p) for p in products] for name, products in made.items()})
        self.assertEqual([], report['unmapped'])

    def test_ifc4_metre_openings_past_every_edge_import_as_their_part_in_the_wall(self):
        self.assertEdgesImport('IFC4', 1)

    def test_ifc4_millimetre_openings_past_every_edge_import_as_their_part_in_the_wall(self):
        self.assertEdgesImport('IFC4', 1000)

    def test_ifc2x3_millimetre_openings_past_every_edge_import_as_their_part_in_the_wall(self):
        self.assertEdgesImport('IFC2X3', 1000)

    def test_host_drawn_backwards_and_roundtrip(self):
        m = self.model('IFC4', 1000)
        wall = m.wall(axis=[(LENGTH, 0), (0, 0)])
        fills = self.edges(m, wall, opening_forms(m)['horizontal'])
        report, outcome = self.read(m)
        forwards = [hole(*inside) for _, _, inside in EDGES.values()]
        self.assertEqual([[*g[2:4], *g[:2], *g[4:]] for g in forwards], [outcome(fill) for fill in fills])
        first = self.dir / 'first.ifc'
        self.ifc.export_project(report['project'], first)
        back = self.ifc.import_ifc(first)
        self.assertEqual((report['project'], []), (back['project'], back['unmapped']))

    def test_full_height_is_that_of_the_same_opening_drawn_to_the_edges(self):
        m = self.model('IFC4')
        made = {h: m.fill(m.wall(), [lying(m, 2, 1, h[0], h[1] - h[0])], 'IfcDoor')[0] for h in ((0, 3), (-0.1, 3.2))}
        _, outcome = self.read(m)
        self.assertEqual([hole((2, 3), (0, 3))] * 2, [outcome(door) for door in made.values()])

    def test_openings_of_an_extruded_wall_that_stay_refused(self):
        m = self.model('IFC4', 1000)
        cases = {  # name -> (s, h, class, attributes, reason)
            'beyond the end': ((7, 8), (1, 2), 'IfcWindow', {}, OUTSIDE),
            'touching the end': ((6, 7), (1, 2), 'IfcWindow', {}, OUTSIDE),
            'touching the start': ((-1, 0), (1, 2), 'IfcWindow', {}, OUTSIDE),
            'above the wall': ((1, 2), (3, 4), 'IfcWindow', {}, OUTSIDE),
            'under the wall': ((1, 2), (-2, 0), 'IfcDoor', {}, OUTSIDE),
            'in the wall by 0.003 mm': ((6 - 3e-6, 7), (1, 2), 'IfcWindow', {}, OUTSIDE),
            'larger than the wall': ((-1, 7), (-1, 4), 'IfcWindow', {}, OUTSIDE),
            'door as high as its opening, below the base': ((3, 3.9), (-0.1, 2.1), 'IfcDoor', dict(OverallHeight=2.2), OUTSIDE),
            'window as wide as its opening, past the end': ((5.5, 6.7), (0.9, 2.4), 'IfcWindow', dict(OverallWidth=1.2), OUTSIDE),
            'window of another width': ((5.5, 6.7), (0.9, 2.4), 'IfcWindow', dict(OverallWidth=0.6), ['opening_dimension_conflict']),
            'window of another height, past the end': ((5.5, 6.7), (0.9, 2.4), 'IfcWindow', dict(OverallHeight=1.4), ['opening_dimension_conflict']),
            'raised door past the top': ((3, 3.9), (1, 3.5), 'IfcDoor', {}, ['invalid_geometry']),
        }
        made = {(shape, name): m.fill(m.wall(), [form(s, h)], ifc_class, **attributes)[0]
                for shape, form in opening_forms(m).items() for name, (s, h, ifc_class, attributes, _) in cases.items()}
        made['recess', 'past the end'] = m.fill(m.wall(), [standing(m, 5.5, 1.2, 0.9, 1.5, -0.15, 0.05)])[0]
        made['beside', 'past the end'] = m.fill(m.wall(), [standing(m, 5.5, 1.2, 0.9, 1.5, 0.5, 1)])[0]
        _, outcome = self.read(m)
        wanted = {key: cases[key[1]][-1] for key in made if key[0] in opening_forms(m)}
        wanted.update({('recess', 'past the end'): ['opening_partial_depth'], ('beside', 'past the end'): OUTSIDE})
        self.assertOutcomes(wanted, {name: outcome(fill) for name, fill in made.items()})

    def test_an_overlap_leaves_no_hole_of_its_own(self):
        m = self.model('IFC4')
        s, h = EDGES['past the end'][1]
        form, made = opening_forms(m)['vertical'], {}
        for name, filled, other in (('overlapping', True, ((5, 5.6), (1, 2))), ('overlapping a bare opening', False, ((5.8, 5.9), (2, 2.8))), ('side by side', True, ((5, 5.5), (1, 2))), ('apart', False, ((5, 5.9), (2.5, 2.8)))):
            wall = m.wall()
            made[name], _ = m.fill(wall, [form(s, h)])
            fill, _ = m.fill(wall, [form(*other)])
            if not filled:
                m.f.remove(fill.FillsVoids[0])
        _, outcome = self.read(m)
        inside = hole(*EDGES['past the end'][2])
        self.assertOutcomes({'overlapping': OUTSIDE, 'overlapping a bare opening': OUTSIDE, 'side by side': inside, 'apart': inside}, {name: outcome(fill) for name, fill in made.items()})

    def test_another_opening_that_cannot_be_read_leaves_the_hole_unknown(self):
        m = self.model('IFC4', 1000)
        s, h = EDGES['past the end'][1]
        ell = [(5, 1), (5.9, 1), (5.9, 1.5), (5.4, 1.5), (5.4, 2), (5, 2)]
        round_profile = m.f.create_entity('IfcCircleProfileDef', ProfileType='AREA', Position=m.f.create_entity('IfcAxis2Placement2D', Location=m.pt(0, 0)), Radius=300.0)
        over = 5, 0.9, 1, 1  # s, length, h, height of an opening over the part of the window in the wall
        cases = {  # name -> (items of the bare opening, what the refusal says, None when it is harmless)
            'L-shaped': ([outline(m, ell)], 'cannot be read'),
            'round': ([m.solid(round_profile, 0.4, (5.6, -0.2, 1.5), (0, 1, 0), (1, 0, 0))], 'cannot be read'),
            'two solids': ([lying(m, 5, 0.6, 1, 0.5), lying(m, 5, 0.9, 1.5, 0.5)], 'cannot be read'),
            'recess over it': ([standing(m, *over, -0.15, 0.05)], 'overlaps'),
            'recess apart': ([standing(m, 4, 1, 1, 1, -0.15, 0.05)], None),
            'beside the wall': ([standing(m, *over, 0.5, 1)], None),
            'Reference of an uncut wall': ([lying(m, *over)], None),
        }
        made = {}
        for name, (items, _) in cases.items():
            wall = m.wall()
            made[name], _ = m.fill(wall, [lying(m, s[0], s[1] - s[0], h[0], h[1] - h[0])])
            fill, opening = m.fill(wall, items)
            m.f.remove(fill.FillsVoids[0])
            if name.startswith('Reference'):
                only_reference(opening)
        # A window that does not stick out reads as before, whatever the other openings are.
        wall = m.wall()
        whole, _ = m.fill(wall, [lying(m, 1, 1.2, 0.9, 1.5)])
        m.fill(wall, cases['L-shaped'][0])
        report, outcome = self.read(m)
        inside = hole(*EDGES['past the end'][2])
        self.assertOutcomes({name: OUTSIDE if said else inside for name, (_, said) in cases.items()}, {name: outcome(fill) for name, fill in made.items()})
        self.assertEqual(hole(*WINDOW_VOID[::2]), outcome(whole))
        details = {u['global_id']: u['detail'] for u in report['unmapped']}
        for name, (_, said) in cases.items():
            if said:
                self.assertIn(said, details[made[name].GlobalId], name)

    def test_an_opening_without_shapes_leaves_every_clipped_hole_of_the_wall_unknown(self):
        m = self.model('IFC4')
        wall = m.wall()

        def bare(items):
            fill, opening = m.fill(wall, items)
            m.f.remove(fill.FillsVoids[0])
            return opening
        bare([lying(m, 2, 0.5, 1, 1)]).Representation = m.f.create_entity('IfcProductDefinitionShape')  # Representations is $
        windows = {}
        for name in ('before the start', 'past the end'):
            s, h = EDGES[name][1]
            windows[name], _ = m.fill(wall, [lying(m, s[0], s[1] - s[0], h[0], h[1] - h[0])])
            bare([lying(m, max(s[0], 0), 0.2, h[0], 0.5)])
        _, outcome = self.read(m)
        self.assertOutcomes(dict.fromkeys(windows, OUTSIDE), {name: outcome(fill) for name, fill in windows.items()})

    def test_a_sill_within_tolerance_of_the_level_is_on_it_and_exports(self):
        for offset_of_the_wall in (-5e-7, 5e-7):
            m = self.model('IFC4')
            wall = m.wall()
            wall.ObjectPlacement = m.local(m.level, (10, -4, offset_of_the_wall), ref=(0.6, 0.8, 0))
            window, _ = m.fill(wall, [lying(m, 1, 1.2, -0.3, 1.5)])
            door, _ = m.fill(wall, [lying(m, 3, 0.9, -0.1, 2.2)], 'IfcDoor')
            report, outcome = self.read(m)
            self.assertEqual((WALL, hole((1, 2.2), (0, 1.2)), hole((3, 3.9), (0, 2.1))), (outcome(wall), outcome(window), outcome(door)))
            first = self.dir / f'sill {offset_of_the_wall}.ifc'
            self.ifc.export_project(report['project'], first)
            self.assertEqual(report['project'], self.ifc.import_ifc(first)['project'])

    def test_approximated_walls_clip_only_at_the_sides_they_really_have(self):
        m = self.model('IFC4')
        sloped = lambda: m.wall(clipped(m, lying(m), (0, 0, 2.5), (-0.05, 0, 1)), CENTRED)
        mitred = lambda: m.wall(m.extrusion(m.polygon(m.polyline([(0, -0.15), (6, -0.15), (5.8, 0.15), (0.2, 0.15)])), 3), CENTRED)
        form, made = opening_forms(m)['horizontal'], {}
        for name, host in (('sloped', sloped), ('mitred', mitred)):
            for edge, (ifc_class, sticking, _) in EDGES.items():
                made[name, edge] = m.fill(host(), [form(*sticking)], ifc_class)[0]
        report, _ = self.read(m)
        reasons = {r['global_id']: r['reasons'] for r in report['entities']}
        clips = {('mitred', 'below the base'), ('mitred', 'above the top')}
        self.assertOutcomes({name: ['host_approximated'] if name in clips else OUTSIDE for name in made}, {name: reasons[fill.GlobalId] for name, fill in made.items()})
        elements = {e['Id']: e['GeometryMetres'] for e in report['project']['Elements']}
        for name, edge in clips:
            self.assertEqual(hole(*EDGES[edge][2]), elements[derived(m.project.GlobalId, made[name, edge].GlobalId)])

    def test_cut_meshes_that_stay_refused(self):
        m = self.model('IFC4', 1000)
        end, past, off = void((5.5, 6), (0.9, 2.4)), EDGES['past the end'][1], 'neither on a side of its box'
        cases = {  # name -> (voids of the mesh, s and h of the openings, what the detail says)
            'not cut by the opening past its end': ([WINDOW_VOID], [WINDOW_VOID[::2], past], off),
            'hole narrower than what is in the wall': ([void((5.6, 6), (0.9, 2.4))], [past], off),
            'hole that stops short of the end': ([void((5.5, 5.9), (0.9, 2.4))], [past], off),
            'recess': ([((5.5, 6), (-0.15, 0.05), (0.9, 2.4))], [past], off),
            'another opening outside': ([end], [past, ((7, 8), (1, 2))], 'outside the box'),
            'another opening that only touches the end': ([WINDOW_VOID], [WINDOW_VOID[::2], ((6, 7), (1, 2))], 'outside the box'),
            'another opening above the top': ([WINDOW_VOID], [WINDOW_VOID[::2], ((1, 2), (3, 4))], 'outside the box'),
            'openings that touch': ([void((0, 2), (1, 2))], [((-1, 1), (1, 2)), ((1, 2), (1, 2))], 'touch or overlap'),
            'openings that overlap': ([void((0, 2), (1, 2))], [((-1, 1.5), (1, 2)), ((1, 2), (1, 2))], 'touch or overlap'),
            'higher than the wall': ([void((2, 3), BODY[2])], [((2, 3), (-0.1, 3.1))], 'divides it'),
            'longer than the wall': ([void(BODY[0], (1, 2))], [((-1, 7), (1, 2))], 'divides it'),
        }
        made, fills = {}, []
        for name, (voids, openings, _) in cases.items():
            for reference in (False, True):
                wall = made[name, reference] = m.wall(faceted.brep(m, [ring for ring, in carved(*voids)]), CENTRED)
                for s, h in openings:
                    fill, opening = m.fill(wall, [lying(m, s[0], s[1] - s[0], h[0], h[1] - h[0])])
                    fills.append(fill)
                    if reference:
                        only_reference(opening)
        # The end that an opening took away whole is no part of the wall: its box is what is left.
        short = m.wall(faceted.brep(m, box((0, 5), *BODY[1:])), [(0, 0), (5, 0)])
        gone, _ = m.fill(short, [lying(m, 5, 1.5, -0.1, 3.3)])
        report, outcome = self.read(m)
        self.assertOutcomes({name: UNSUPPORTED for name in made}, {name: outcome(wall) for name, wall in made.items()})
        self.assertEqual([['host_unknown']] * len(fills), [outcome(fill) for fill in fills])
        self.assertEqual(([6, 11, 2, 14, 3, 0.3], OUTSIDE), (outcome(short), outcome(gone)))
        details = {u['global_id']: u['detail'] for u in report['unmapped']}
        for key, wall in made.items():
            self.assertIn(cases[key[0]][2], details[wall.GlobalId], key)

    def test_a_reference_shape_of_a_wall_that_is_not_cut_is_refused(self):
        m = self.model('IFC4', 1000)
        made, wanted, shapes = {}, {}, {
            'extruded': lying, 'standing': standing, 'brep': lambda m: faceted.brep(m, box(*BODY)), 'triangulated': lambda m: faceted.triangulated(m, box(*BODY))}
        for name, body in shapes.items():
            for ifc_class, s, h in (('IfcWindow', *WINDOW_VOID[::2]), ('IfcDoor', *EDGES['below the base'][1]), ('IfcWindow', (7, 8), (1, 2))):
                wall = m.wall(body(m), CENTRED)
                fill, opening = m.fill(wall, [lying(m, s[0], s[1] - s[0], h[0], h[1] - h[0])], ifc_class)
                only_reference(opening)
                made[name, ifc_class, s] = wall, fill
        report, outcome = self.read(m)
        self.assertOutcomes({name: [WALL, UNSUPPORTED] for name in made}, {name: [outcome(p) for p in products] for name, products in made.items()})
        details = {u['global_id']: u['detail'] for u in report['unmapped']}
        for name, (_, fill) in made.items():
            self.assertIn('only a Reference representation', details[fill.GlobalId], name)
            self.assertIn('is not cut', details[fill.GlobalId], name)

    def test_which_shape_of_an_opening_is_read(self):
        m = self.model('IFC4', 1000)
        mesh = lambda: m.wall(faceted.polygonal(m, [ring for ring, in carved(WINDOW_VOID)]), CENTRED)
        here, elsewhere = [lambda s=s: lying(m, s, 1.2, 0.9, 1.5) for s in (1, 4)]

        def reference(item):
            return m.representation([item], 'Reference')

        made = {name: mesh() for name in ('Body and another Reference', 'Reference elsewhere', 'two References', 'Reference and a Box', 'Body and Reference openings')}
        fills = {}
        for name, shown, more in (('Body and another Reference', here, [reference(elsewhere())]), ('Reference elsewhere', elsewhere, []),
                                  ('two References', here, [reference(here())]), ('Reference and a Box', here, [m.representation([elsewhere()], 'Box')])):
            fills[name], opening = m.fill(made[name], [shown()])
            if name != 'Body and another Reference':
                only_reference(opening)
            m.assign(opening, *more)
        # A hole in the mesh for a Reference, and one still to be cut for a Body: the mesh is not cut by both.
        name = 'Body and Reference openings'
        fills[name], opening = m.fill(made[name], [here()])
        only_reference(opening)
        m.fill(made[name], [elsewhere()])
        _, outcome = self.read(m)
        read, refused = [WALL, hole(*WINDOW_VOID[::2])], [UNSUPPORTED, ['host_unknown']]
        self.assertOutcomes({name: read if name in ('Body and another Reference', 'Reference and a Box') else refused for name in made},
                            {name: [outcome(made[name]), outcome(fills[name])] for name in made})


if __name__ == '__main__':
    unittest.main()
