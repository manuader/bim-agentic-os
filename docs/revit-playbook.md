# Revit playbook — oficio aprendido trabajando con el dueño

Read this before driving Revit for ANY project (owner chat, project chats, relays). Every time the owner corrects
how something is done in Revit, or a command hits a Revit limit, add a line here (date, what, how) and, when it needs
code, a task on the board. Goal: each lesson becomes a tested command usable in every future project.

## Working rules
- Writes only on documents under `.bim/native-runs` (test copies) or a folder in `.bim/revit-enabled-roots.txt`
  (owner-enabled projects; 2026-11-03: `C:\Users\ezead\OneDrive\Documentos\ARQ.ARG`). Never touch any other
  running Revit (Casa Ángel).
- Keep projects separate: design work happens in a project chat; capability gaps found there are logged here and
  on the board, not designed around silently.
- Query before writing: levels, wall/floor/roof types, materials, loaded family symbols. Names differ per template
  (e.g. "Generic - 200mm Masonry" does not exist in the default metric template; use `query.wall_types`).

## Lessons (2026-11-03, cabin "Zona Sur")
- **Gable end walls**: in the UI the owner closes them with *Attach Top/Base* to the roof. API `Wall.AddAttachment`
  only exists from Revit 2025.3; the owner has 25.2 → use `wall.set_profile` (edit the wall's elevation profile:
  rectangle + triangle up to the ridge) or ask the owner to attach by hand. Command `wall.attach` (P9-81) works
  only on 2025.3+ (older Revit answers `attach_api_unavailable`).
- **Gable roof**: `roof.create_footprint` with `slope_deg` and `sloped_edges` = the two long edges. Base offset is at
  the footprint (eave) line: base = wall top − overhang × tan(slope). Layered roof: `roof_type.create`
  (finish1 → membrane 0 mm → insulation → structure); the core must be the structure layer(s).
- **Sloped beams / rafters**: `structural_beam.create` on a level, then `element.set_parameter`
  `STRUCTURAL_BEAM_END0_ELEVATION` / `END1_ELEVATION` (start/end level offsets). Revit auto-joins rafters to eave beams.
- **Window bands**: set the window *type* Height/Width with `element.set_parameter` on the type UniqueId (e.g. 1500×400
  for a 2.00–2.40 m clerestory); adjacent windows touching = centres one width apart.
- **Low walls that should not split rooms** (benches): set `WALL_ATTR_ROOM_BOUNDING` = No.
- **Families**: `family.load` from the Revit library (`C:\ProgramData\Autodesk\RVT 2025\Libraries\Spanish\...`:
  `Pilares estructurales\Madera\Madera-Pilar.rfa`, `Armazón estructural\Madera\Madera.rfa`, `Vegetación\RPC Árbol -
  Conífera.rfa`, `Vegetación\Árbol en forma de elipse 3D.rfa`, `Vegetación\RPC Arbusto.rfa`) or from
  `<repo>/.bim/families` (manufacturer files the owner downloads, e.g. DOMOFOCUS.rfa = specialty equipment, level based).
- **Terrain**: `toposolid.create` — Revit keeps a flat bottom at level − type thickness (300 mm for "Toposolid 1");
  keep every point above that, or create the terrain on a lower level. Boulders = small 10-point toposolids.
  Trails = `toposolid.create_subdivision` with a material (no gravel in the template: "Earth").
- **Trees on slopes**: `family_instance.place` with `offset_mm` = terrain height at that point.
- **Architectural columns** (P9-17, not yet run in Revit): list types with `query.family_symbols` category `column`
  (not `structural_column`), then `family_instance.place` category `column` with `level` + `offset_mm` as the base and
  `top_level` + `top_offset_mm` as the top. A structural type there (or an architectural one in
  `structural_column.create`) answers `column_category_mismatch`: switch command, not type.
- **Template gaps**: the default metric template has no ceramic tile, stone, dark metal or wood cladding materials and
  no wood-clad wall types. Use `material.create` (duplicate a close material with `base_material`, e.g. "Metal Deck" or
  "Softwood, Lumber", so it keeps a render appearance; set `color` for shaded views; pick stone/wood patterns with
  `query.fill_patterns`), `material.set` to darken/adjust, then `wall_type.create` / `floor_type.create` (structure =
  core; `thermal_air` = Revit's Thermal/Air Layer) and `element.change_type` to switch existing walls/floors/roofs.
  Realistic views still show the base material's appearance asset (textures are not authored by the commands).
- **Saving**: `document.save` (2026-11-04, chat-export-save) saves the open document to its own path when it is under an
  enabled folder (not workshared, cloud, read-only or never saved); the first save of a new project is still *Guardar
  como* in Revit. Enabling a folder in `.bim/revit-enabled-roots.txt` no longer needs a Claude restart.
- **Saving a test copy**: `document.save_copy {path}` (P1-08) saves the open `BIM-Agentic-Test*.rvt` test copy as a new
  `BIM-Agentic-Test*.rvt` inside `<repo>/.bim/native-runs` (existing folder, never over an existing file, not a
  `*.NNNN.rvt` backup name; real projects, even owner-enabled ones, are refused) and returns its path and sha256.
  Revit's Save As re-points the open document: afterwards it IS the copy, so send later requests with the returned
  path; a retry is refused `target_exists`. Not run in an owner session yet.
- **Save As of a real project** (`document.save_as {path}`, P9-08): saves the open document as a NEW `.rvt` (existing
  folder, never over an existing file): an owner-enabled project into a folder of `.bim/revit-enabled-roots.txt` or
  `.bim/native-runs`; a test copy only inside `.bim/native-runs` (`outside_copies_root` otherwise). At most 249
  characters (room for Revit's backup names). Give a plain drive path with backslashes (`C:\...\Cabaña v2.rvt`): UNC, relative or `/`
  paths, `..`, device names (`CON`, `NUL`, ...), `:` streams, 8.3 short names, `.rfa`/`.rte` and `*.NNNN.rvt` backup
  names are refused `args_invalid`/`save_as_refused` before Revit is touched. Not for workshared, cloud or family
  documents. Afterwards the open document IS the new file (reply: `path`, `previous_path`, sha256); send later
  requests with the new path. The check after the save (links in parent folders resolved, link guard re-walked) only
  DETECTS a file written outside the enabled roots, it cannot prevent it: on that failure close the document in Revit
  and do not continue. Not run in an owner session yet; unverified there: relative links (Revit links, CAD imports by
  relative path) may stop resolving after Save As to another folder.
- **Reviewing from the phone**: `view.export_image` (a 3D view, plan, section, elevation or sheet; `pixel_size` 1600 by
  default; optional `visual_style` realistic/shaded/hidden_line/consistent_colors, rolled back after the export) writes a
  PNG/JPG under `<repo>/.bim/exports/<utc>/` and returns its absolute path, size and sha256; nothing in the model changes.
- **Elevations**: `view.create_elevation {level, point, sides, type, view_template, scale}` (P9-14, unit-tested, executor
  compiled only, never run in Revit) puts one marker on the level's first floor plan by name (dependent plans last) and opens 1 to 4 sides, each
  `{looking, name}`. `looking` is where the view LOOKS: for the north facade put the marker north of the building and
  ask `south`. One marker cannot show four outside facades (use one marker per facade); four sides of one marker are for
  the inside of a room. If the reply is `elevation_side_mismatch`, nothing was created and the message says which side
  number looks where: correct `CommandRulesElevation.MarkerIndex`. The owner `-Catalogue` session tries it in its group
  `alzados`. Not known yet: whether the marker's symbol box in the plan always holds its point (if not, it rolls back;
  the message names the floor plan used, so check that the marker is visible in that plan).
- **Duplicating views**: `view.duplicate {view, mode, name}` (P9-15, unit-tested, executor compiled only, never run in
  Revit): `duplicate` is the view without annotations, `with_detailing` with a copy of them (a warning says how many Revit did not copy), `as_dependent` a view that
  shares those of its primary view (the way to split a large plan over several sheets). `view` is a name,
  `"floor_plan: Level 1"` or a UniqueId; no sheets, schedules or templates. `view_duplicate_mode_not_allowed` means Revit
  does not offer that mode for that view; the message lists the modes it does. The owner `-Catalogue` session tries it in
  its group `duplicados`.
- **Text, lines and hatches in a view**: `text_note.create {view, point, text, type}`, `detail_line.create {view, points,
  closed, line_style}` and `filled_region.create {view, boundary, type}` (P9-16, unit-tested, executor compiled only,
  never run in Revit) draw in one view only. Points are model millimetres: `[x, y]` in a plan; `[x, y, z]` in a section or
  elevation, where they are moved straight onto the view's plane, so the coordinates of a wall or window can be used as they are.
  `point_not_mapped_in_view` means the other form is needed; `view_cannot_hold_detail_items` that the view is a 3D view,
  sheet, schedule, template or dependent view (draw in its primary view). `\n` starts a new line of text (Revit stores it as `\r`). A filled region vertex on the line of its neighbours is refused
  (`boundary_collinear_vertices`): leave it out. Nothing warns
  when a point falls outside the crop region. The owner `-Catalogue` session tries them in its group `detalle`.
- **Drafting views and callouts**: `view.create_drafting {name, scale}` (P9-18, unit-tested, executor compiled only, not yet
  run in Revit) makes an empty drafting view; draw in it with `text_note.create`, `detail_line.create` and
  `filled_region.create` using `[x, y]` points. `view.create_callout {parent, rectangle, name, scale, type}` crops a
  callout of a floor plan, ceiling plan or section to two opposite corners: `[x, y]` in a plan, `[x, y, z]` in a section
  (moved onto its plane, as for detail items). Without `type` it is a view like its parent; pass a `Detail` type (from
  `query.view_family_types`) for a detail view. `view_cannot_hold_callout` means the parent is a 3D view, elevation,
  drafting view, legend, sheet or template. Legends cannot be created through the API. The owner `-Catalogue` session
  tries them in its group `llamadas`.
- **Slab edges**: `slab_edge.create {type, edges, vertical_offset_mm, horizontal_offset_mm}` (P9-19, unit-tested,
  executor compiled only, not yet run in Revit) runs one slab edge along straight top edges of floors. Take the type
  from `query.family_symbols {category: slab_edge}`; name each edge as `{floor_uid, index}` (edge i of the outer
  boundary given to `floor.create`, from vertex i to vertex i + 1) or `{floor_uid, line: [[x, y], [x, y]]}` (its two
  ends in plan, each within 1 mm measured as a distance, either way). Edges of a hole drawn in the floor's sketch, or of
  a separate outline inside the outer boundary's box, have no index: pick them by line (P9-22). The outer boundary is
  the loop whose plan box holds every other loop's within a 1 mm box tolerance; that box counts the arc extremes of
  circular and elliptical edges (from centre, radii and axis, P9-25 and P9-28), not only their tessellated points, which
  can miss an apex. `edge_not_floor_top_edge` means the element is not a floor or no straight top edge lies there (the
  message lists the top edges); `type_not_slab_edge` means the type is another kind (a floor type, say). The owner
  `-Catalogue` session tries it in its group `bordes`. The reply's `edges` are the floor edges as read before the write,
  not traced on the slab edge itself; its box only shows it reaches them. Each reply edge carries `index_note` (P9-34,
  P9-37): null when the edge has an index; for a line pick without one it says why: the floor has no single sketch, its
  sketch has an unbound curve, the edge belongs to a hole or a separate outline rather than the outer boundary, or, on a
  floor of one loop, a join or cut has changed the top edge. Never filter slab edges, fascias, gutters or their types by
  class (`OfClass` / `ElementClassFilter` throw): use their category.
- **Arrays**: `element.array {element_uids, count, grouped, linear: {vector_mm} or radial: {center, angle_deg}}` (P9-21,
  unit-tested, executor compiled only, not yet run in Revit) is Revit's Array. `count` counts the originals as the
  first member; the vector or the angle is the step from one member to the next (Move To: 2nd), so eight chairs evenly
  round a table are `count: 8, angle_deg: 45`, never 360. `grouped: true` is Group and Associate: the originals end up
  in the array's first group, and a later move, copy or array of them is refused `element_in_group`. Doors and windows
  can be arrayed along their wall only ungrouped and linear; radially or grouped, include the host
  (`element_not_arrayable` otherwise); grouped, array the host alone (its inserts go with it). Inserts copied with their
  walls count towards the 1000 new elements of one request (`array_too_large`, nothing kept). The reply maps each copy to its source and member (`copies[].step`). The owner
  `-Catalogue` session tries it in its group `matrices`.
- **Railings**: `railing.create {level, type, path, base_offset_mm?, host_floor_uid?}` (P9-20, unit-tested, executor
  compiled only, not yet run in Revit) is Railing: Sketch Path. Take the type from `query.family_symbols {category:
  railing}`. `path` is 1 to 100 segments in plan, each `{kind: line, start, end}` or an arc (`start, end, through` or
  `center, radius_mm, start_angle_deg, end_angle_deg`), each starting where the previous one ends (within 0.5 mm); it is
  closed when the last one ends where the first starts. Refused before Revit: a gap (`path_not_continuous` since
  P9-24, "not continuous"), a crossing or fold-back (`boundary_self_intersecting`), a segment under 1.2 mm (`curve_too_short`).
  A balcony or stair-well guard on a slab is the closed or open outline plus `host_floor_uid`; a host that is not a
  floor is `host_not_floor`, a floor on another level than `level` is `host_level_mismatch` (P9-24: send the floor's own
  level), a floor or wall type as type is `type_not_railing`. The reply's `railing.path` is the
  path as Revit gives it back (it may start elsewhere or run the other way); every curve is checked within 0.5 mm, arcs
  also at their midpoint and quarter points. Leave `base_offset_mm` out to keep Revit's value (it is written only when
  it differs, so a hosted railing whose offset Revit locks is not refused for nothing); a railing Revit hosts without
  being asked is a mismatch and nothing is kept. `flipped: true` (P9-24) puts the railing on the other side of the
  path as you drew it; the reply reports Revit's `flipped` and `path_reversed` (side = flipped xor path_reversed), and
  the add-in flips the railing itself when Revit gives the path back the other way round.
  Railings on a stair or ramp: `railing.create_on_host {host_uid, type, position?}` (P9-24, Place on Host; compiled
  only) places railings on every side Revit chooses; `position` (P9-27) is `treads` (the default) or `stringer` (on the
  stair's stringer). A host that is not a stair or ramp is
  `host_not_stair_or_ramp`, a host that already has railings (a stair usually comes with its own from `stair.create`)
  is `host_has_railings`: delete those first (`element.delete`, dry run then confirmed), then place; to switch from the
  treads to the stringer, delete the placed railings the same way and place again with `position: stringer`; any other
  Revit refusal is `railing_host_refused`. The reply lists the new railings and the ones the host already had, names
  `position_requested` and says per railing whether its position was checked (`position_verified`; false with a
  `position_note` when Revit gives no position to read, or gives a value that is no `RailingPlacementPosition` member,
  then `position` is null and `position_value` is the value read; both still unproven in Revit 2025, so look at the
  stair before trusting it); `rails` are the top rails and handrails Revit returned, re-read with their host railing
  (`host_verified` false when Revit gives none to read; a host railing id that names no element rolls everything back,
  P9-33). The `-Catalogue` record lists anything left unverified as `sin verificar` rows and under `railing_unverified`.
  Railings made by `stair.create` are not touched. The owner `-Catalogue` session tries it in its group `barandas`
  (Place on Host on the treads, then on the stringer, at the end of `modificar`).
- **Wall openings**: `wall_opening.create {wall_uid, offset_mm, width_mm, bottom_mm, top_mm}` (P9-80, unit-tested,
  executor compiled only, not yet run in Revit) is Wall Opening: one rectangular hole through a straight wall, without a
  family. Measure the box in the wall's own frame: `offset_mm` along its location line from its start (the first end
  `wall.create` was given), `width_mm` along it, `bottom_mm` and `top_mm` above the wall's base (base level plus
  Base Offset, not the level). A 1200 x 1200 hole 1000 mm in, sill at 900, is `{offset_mm: 1000, width_mm: 1200,
  bottom_mm: 900, top_mm: 2100}`. Width and height under 1.2 mm are refused before Revit; a floor, a door or a curtain
  wall is `host_not_wall`, an arc wall `host_wall_curved`, and a box past the wall's end or above its top
  `opening_outside_wall`, all before anything is written. The reply reads the box back from Revit's own rectangle
  (`box_source`) within 1 mm. For a door or a window with a frame use `opening.place`; this is the bare hole. The owner
  `-Catalogue` session tries it in its group `aberturas`.
- **Wall attach**: `wall.attach {wall_uid, target_uid, location}` (P9-81, unit-tested, executor compiled only, not yet
  run in Revit) is Attach Top/Base: `location` `top` or `base`, the target a roof or a floor (not a ceiling). It calls
  `Wall.AddAttachment`, which only exists from Revit 2025.3: on an older Revit (the owner's 2025.2) the add-in answers
  `attach_api_unavailable` and writes nothing, so a gable end wall still needs `wall.set_profile` or a manual attach
  there. The wall as its own target and another location are refused before Revit; an element that is not a wall is
  `attach_not_wall` and a target that is neither a roof nor a floor `target_not_roof_or_floor`, before anything is
  written. The reply lists the wall's attachments at that end (`attachment_unique_ids`) and must contain the target.
  The owner `-Catalogue` session tries it in its group `enlazar`.
- **Foundation slab**: `foundation.create_slab {level, boundary, type?, height_offset_mm?}` (P9-82, unit-tested,
  executor compiled only, not yet run in Revit) is Structure > Foundation: Slab (the *platea*): a flat structural slab
  from a closed outline, like `floor.create` (same outline rules), of a foundation slab type (a floor type whose
  Foundation Slab flag is set; `floor.create` and `query.floor_types` never offer those). Omit `type` for the first
  foundation slab type by name; the reply names it (`type_name`). A template without one answers
  `foundation_slab_type_missing` and an ordinary floor type `type_not_foundation_slab` (the detail lists the foundation
  slab types), both before anything is written. The slab's level, type, area and height offset (within 0.5 mm) are read
  back. For a slab below the ground floor give a negative `height_offset_mm`. The owner `-Catalogue` session tries it in
  its group `platea`.
- **Sheets to PDF**: `view.export_pdf {views, output_name}` (P9-12, unit-tested, executor compiled only, never run in
  Revit) prints 1 to 50 sheets and views into ONE PDF under `<repo>/.bim/exports/<utc>/`, asked
  for in the order given; the page order Revit writes is unverified and the reply cannot tell it, so look at the PDF
  (`"A101 - Planta"`, `"floor_plan: Level 1"` or UniqueIds). For one file per sheet, send one command per sheet. A
  schedule prints only on a sheet. If any view fails nothing is kept. The reply has path, size, sha256 and the page count
  (`null` when the file does not state it). The owner `-Catalogue` session tries it in its group `pdf`.

## Lessons (2026-11-04, cabin redesign on the real project)
- **Change a wall/roof type** without a dedicated command: `element.set_parameter` `ELEM_TYPE_PARAM` = the new type's
  UniqueId (works for walls and roofs; Revit keeps hosted openings).
- **Curtain wall between two walls**: Revit snaps the new wall's ends to the joined walls' location lines, so ask for
  the endpoints on those lines (not the inner faces) or the readback rolls back.
- **Gable triangle above a glass wall**: create a basic wall with `base_offset_mm` = eave height, set its height so its
  top equals the ridge (Revit keeps the bounding box until the height changes), then `wall.set_profile` with the
  triangle `[[0,eave],[L,eave],[L/2,ridge]]`.
- **Foundation wall types** ("Foundation - 300mm Concrete") are structural by definition: pass `structural: true`.
- **Plinth (zócalo) of concrete**: 300 mm foundation walls just outside the stone walls, base −250, height 650.
- **Porch carved into the mass (sustracción)**: delete the end wall (dry run → confirm dependents), set back a glass
  wall under the existing roof overhang, keep the long stone walls as blind porch sides.

- **Profiled wall joined at corners** (`wall.set_profile`): a triangle `[[0,3000],[4570.66,3000],[0,6151]]` whose high
  point sits at a wall end was refused ("bounding box top is 6233.28 mm above the base level, expected 6151"): the corner
  join extends the wall past u 0 along the sloped top. Workaround that worked: a 300 mm flat at the high end
  (`[[0,3000],[4570.66,3000],[300,6151],[0,6151]]`). Fixed in chat-section-profile-fixes: the readback still compares the
  sketch outline within 1 mm, and the box top may now exceed the profile by at most wall width × slope of a top edge
  that reaches a wall end (plus 25 mm); flat ends and gables with a mid-wall ridge get no allowance.
- **Diagonal sections** (`view.create_section`): every section was created looking to the RIGHT of start → end, so the
  readback refused it ("section right direction is (-0.707,-0.707,0), expected (0.707,0.707,0)"; reversing the line gave
  the mirror). Revit takes the view direction from the section box `Transform.BasisZ` (the looking direction, into the
  model) and computes right = BasisZ × BasisY; `View.ViewDirection` then points toward the viewer. Fixed in
  chat-section-profile-fixes (BasisZ = left of the line, cut plane at Min.Z 0, far clip at Max.Z = depth); axis-aligned
  sections had never run in Revit either.
- **3D views from another side** (`view.create_3d`): the default isometric looks from the south-east, which shows a
  NW–SE ridge edge-on. Pass `view_from` (ne, nw, se, sw, n, s, e, w, top) or `eye_direction` [x, y, z] (from the model
  toward the eye); readback checks forward and up and reports `eye_direction`. Convention: `ForwardDirection` points
  from the eye toward the model, so `ne` = eye north-east and above, looking south-west (you see the N and E faces).
  Presets use project north (+Y), not true north. Open: on the owner's model the default view (forward
  (-0.577, 0.577, -0.577), i.e. eye at the SE in project coordinates) looked "from the NW"; check the first `view_from`
  export there (suspect a rotated True North / plan orientation) before trusting the preset names.
- **Wall exterior side** (`wall.create`): in Revit 2025.2 a basic wall drawn start → end puts its EXTERIOR face on the
  LEFT of the direction of travel. A counter-clockwise loop therefore ends up with the exterior inside: draw outer
  walls clockwise, pass `flip: true` (Wall.Flip after creation; readback reports `flipped` and `exterior_side`), or use a
  type with mirrored layers.
- **Deleting curtain walls and profiled walls/roofs** (`element.delete`): refused because the dependent check asked
  Revit's `CanDeleteElement` of the target's own sub-elements (curtain grid ...896, sketch ...904). Fixed in
  chat-section-profile-fixes: sub-elements a target owns (curtain grid lines, panels, mullions, its sketch with its plane
  and lines, internal elements without a category) are still listed in the dry run but skip `CanDeleteElement`; foreign
  dependents that cannot be deleted still refuse.
- **Layered floor types** (`floor_type.create`): a build-up [finish1 lenga 25, substrate plywood 20, structure concrete
  150, membrane 0, insulation rigid 100] from "Generic Floor - 400mm" was refused by `SetCompoundStructure`: "Input
  compound structure has wrong EndCap condition for this element type" (`CreateSimpleCompoundStructure` starts with a
  wall end cap; the API says floors and roofs must use `EndCapCondition.NoEndCap`). Fixed in chat-floor-fixes: wall,
  floor and roof types share one builder; floors and roofs get NoEndCap and keep the base type's opening wrapping, walls
  keep the base wall type's conditions. Insulation above the substrate is refused by Revit as BadShellOrder (correct).
- **Floor offset over a toposolid** (`element.set_parameter` FLOOR_HEIGHTABOVELEVEL_PARAM 600) was refused: "the change
  would delete 1 element(s) (ids 215987)", an internal element with no category (probably a join/warning helper with
  the toposolid). Fixed in chat-floor-fixes: run a dry run, read `deleted` (UniqueId, id, category, class), and repeat
  the real change with `confirm_deletions` = those UniqueIds; unconfirmed deletions are still refused.
- **Deleting a curtain wall with pinned panels** (`element.delete` ...00034a49): refused because its own panel ...00034a4c
  is pinned (Revit pins the panels and mullions its type's grid layout places). Fixed in chat-floor-fixes: pinned grid
  lines, panels and mullions of a delete target no longer refuse it; a pinned target, foreign pinned dependents and
  grouped grid members still do. The API cannot tell a layout pin from a user's pin on a panel of the wall being deleted.

## Pending capabilities found in real use
- `wall.set_profile` (gable walls on 2025.2) — in progress.
- Open an owner project (not a fixture copy) with the command pipe — in progress (`scripts/owner-open-project.ps1`).
- Materials (color, patterns, duplicate-for-appearance), wall/floor types with layers and element.change_type — added
  (chat-materials-types, unit-tested, executor compiled only); authoring appearance assets/textures is still pending.
- Curved roofs (extrusion roofs) for barrel/curved sheet-metal roofs: added as `roof.create_extrusion` (P9-07,
  unit-tested, executor compiled only): plane = plan line, profile in [u, z] above the level, extruded to the line's
  left. Barrel over 6000 x 10000 with 300 overhangs: plane [0,0]->[6000,0], arc [-300,2700]->[6300,2700] through
  [3000,3800], extrusion -300 to 10300.
- Document save: added (chat-export-save, unit-tested, executor compiled only). Save as a new test copy under
  `.bim/native-runs`: added (P1-08 `document.save_copy`, unit-tested, executor compiled only); Save As of real
  projects into enabled folders: added (P9-08 `document.save_as`, unit-tested, executor compiled only).
- View image export for phone review: added (chat-export-save, unit-tested, executor compiled only).
- Model in-place / direct shapes for site-specific elements (a boulder kept inside the building): added as
  `direct_shape.create` (P9-09, unit-tested, executor compiled only): category site/planting/entourage/topography/
  generic_model, shape = extrusion (closed plan polygon of 3-256 [x, y] mm vertices on a level + `base_offset_mm`,
  `height_mm`) or box (`min`/`max` [x, y, z] mm, z as project elevation), optional `material` and `name`. Boulder
  1200 x 800 x 900 on Level 1: `{category: site, shape: {kind: extrusion, level: Level 1, outline:
  [[0,0],[1200,0],[1200,800],[0,800]], height_mm: 900}}`. Faceted rock shapes need several boxes/extrusions for now.

## Lessons (2026-11-04, cabin C7 "Lago Escondido")
- **Auto-join moves wall ends**: Revit snaps a new wall's endpoint to the location line of a wall it meets (also
  across base offsets: a plinth at −600 snapped to the stone wall's centre line). `wall.create` then fails its
  readback. Draw every end on the centre line of the wall it meets; it cost 7 retries of a 22-step batch.
- **Profile frame after joins**: once a wall's ends moved by joining, `wall.set_profile` reads back u from the joined
  location line. Send the profile in that frame (use the readback the refusal reports, or query the wall first).
- **Diagonal roof fold** (a facet that comes down below the eave, like the Lago Escondido reference): one plane
  through three points split on its eave-height contour into two footprint roofs, each with its sloped edge on a
  contour line (the low piece gets a 20 mm contour stub at its lowest corner). The wall under it takes the fold's
  trace as its profile top.
- Slab on top of an interior block, sloped floors and ceilings: added (P9-10, unit-tested, executor compiled only).
  `floor.create` takes optional `height_offset_mm` (top face above the level, may be negative) and `slope`
  `{tail: [x, y], head: [x, y], slope_deg}`: the top is at level + offset under the tail and rises towards the head.
  `query.ceiling_types` and `ceiling.create {level, type, boundary, height_offset_mm}` make flat ceilings. First run in
  Revit: try a slope of 10 degrees or more, so a wrong reading of Revit's slope number shows (it rolls back). If Revit
  refuses the arrow, draw its tail on an outline edge. A raised floor's top face is measured too: if it is not at level +
  offset the floor rolls back (P9-13). The owner `-Catalogue` session tries all four in its group `suelos` (30 degree
  slope, arrow edge to edge); not run yet.
- Room separators and shafts: added (P9-11, unit-tested, executor compiled only, never run in Revit).
  `room_separator.create {level, points, closed}` draws up to 100 room separation lines on the level, in its first floor
  plan by name (none: `view.create_plan` first); `closed: true` adds the last line of a loop. Lines of one request must
  not touch each other: draw a T junction with a second command. The new lines take that plan's phase.
  `shaft.create {base_level, top_level, base_offset_mm, top_offset_mm, boundary}` cuts every floor, roof and ceiling
  between its two ends. A floor's top face is at its level, so without offsets the floor of the top level is cut and the
  one of the base level is not: give a negative `base_offset_mm` larger than its thickness to cut that one too. For a hole
  in one floor only use `floor.create_opening`. The owner `-Catalogue` session tries both in its group `recintos`.
  Not known yet: how Revit reports a rectangular shaft turned in plan; if it gives an axis-aligned box the command rolls back.
- Pending: negative-slope roof pieces / slope arrows on roofs.
