# Owner one-run verification session (P1-06, P1-11, P1-14)

One owner-attended Revit 2025 session verifies, in one go, everything the catalogue commands still need from real
Revit. The script is [scripts/owner-native-session.ps1](../scripts/owner-native-session.ps1); the step lists, checks and
the sequence runner are in [scripts/owner-catalogue-steps.ps1](../scripts/owner-catalogue-steps.ps1). Headless tests (a
fake executor in process, and the real CLI against a fake add-in pipe) are in
[tests/integration/test-catalogue-session.ps1](../tests/integration/test-catalogue-session.ps1) and run in
`scripts/verify.ps1` (`catalogue-session`, `catalogue-session-cli`). Evidence level of the new groups: unit-tested;
each becomes verified-in-revit only after this session passes on the owner's machine.

## Command

```powershell
pwsh -NoProfile -File scripts/owner-native-session.ps1 -Catalogue
```

The script checks the native source against the installed Revit DLLs, builds the add-in and the CLI (Release), starts
one new child Revit on a fresh fixture copy (`.bim/native-runs/<guid>/BIM-Agentic-Test.rvt`; running Revit processes,
such as a production model, are recorded and never touched) and waits for the owner's **Load Once**. Then it sends every
step through the CLI `revit-command` verb on that child's pipe (`journal.read` goes straight to the same pipe as a wire
line, because it is not a catalogue command). Do not touch the child Revit until the script says the session ended.

`-CatalogueV1Only` runs only the 17 catalogue v1 steps (the run that already passed 17/17).

## What passes

The last lines are:

```
>>> Ejecución 1: Catálogo: 17/17 pasos OK; grupos: v2 6/6, vistas 5/5, snapshot 2/2, consultas 7/7, estructura 12/12, documentacion 28/28, diario 6/6, formas 3/3, extrusion 5/5, suelos 4/4, recintos 8/8, pdf 7/7, alzados 5/5, duplicados 7/7, detalle 11/11, columnas 9/9, llamadas 8/8, bordes 9/9, transformar 9/9, copia 11/11, modificar 12/12; total 191/191; resultado: TODO OK
>>> Sesión terminada. Catálogo: 17/17 pasos OK; grupos: ...; resultado: TODO OK
```

- `Catálogo: 17/17 pasos OK` keeps its v1 meaning: the 17 v1 steps run first and are unchanged.
- Each group shows passed/total. `resultado: TODO OK` means every step passed.
- `resultado: FALLÓ en <grupos>` names every group with a failed step. A failed step or group never stops later groups.
  A later step that needs something a failed step should have made is not sent and says what is missing.
- `resultado: OK con bloqueados: estructura (2)` means nothing failed, but the fixture lacked a precondition (a second
  level, or a loaded type of a kind such as a structural column family): that step and every step that needs what it
  should have picked are reported **blocked** (`Bloqueado el paso N ...: bloqueado: falta en el modelo de prueba: ...`),
  counted apart from failures (`estructura 10/12 (2 bloqueados)`). With failures as well the verdict is
  `FALLÓ en <grupos>; bloqueados en <grupo (n)>`.
- `(DETENIDO: ...)` means the run stopped: a step timed out (unknown completion), the pipe was lost
  (`pipe_connect_timeout`, `pipe_io_error`, `no_response`, from the CLI or from the journal.read wire line) or the
  child Revit closed. Nothing after that step was sent. This also applies inside the 17 v1 steps (new with P1-06:
  before, every later v1 step was still sent and failed); a v1-only run that stopped prints
  `Catálogo: n/17 pasos OK; DETENIDO: ...`.
- One `Falló el paso N [grupo] (...)` line per failed step gives the reason as `<check>: se pidió <requested>, se observó
  <observed>`.

Evidence: `.bim/native-sessions/<utc>/catalogue-run1.json` (per step: group, request, response, `comparisons` rows with
`requested`/`observed`/`ok`, pass/fail, reason; plus `counts` for v1, `groups`, `overall`, `all_passed`, `aborted`),
`session.log` and `summary.json` (`catalogue_scope`, `catalogue_all_passed`). Request files are in
`.bim/native-runs/<guid>/catalogue-requests/`.

The fixture model itself is never saved. The `copia` group saves two new files next to it, both under
`.bim/native-runs/<guid>/`:

1. `document.save_copy` writes `BIM-Agentic-Test-c04-<utc>-r<run>-copia.rvt` and Revit keeps **the copy** open in place
   of the fixture.
2. `document.save_as` (P1-14) saves that open copy as `BIM-Agentic-Test-c04-<utc>-r<run>-guardado.rvt` and Revit keeps
   **the new file** open in place of the copy.

Each sha256 is compared with the file on disk and recorded in the step's readback. The last group (which deletes the v1
south wall and its door) changes the `-guardado.rvt` file only in memory, and the run ends with it open. When Revit asks
at close whether to save, answer **No**, so both files stay equal to their recorded sha256. `catalogue-run<N>.json`
records `fixture_saved` (false), `copy_path`, `save_as_path` and `save_as_sha256` (P1-18: the `-guardado.rvt` file and
its read-back sha256 when `c-as-save` passed, otherwise null), `open_document_path` (the `-guardado.rvt` file after a successful run) and
`document_switched_by`: `c-as-save`; `c-as-levels-new` when save_as failed after Save As had already re-pointed the
document and the probe naming the new file succeeded; `c-save` or `c-levels-copy` when no save_as switched it.

If a save_as reply says Revit wrote the file outside the enabled roots or through a link ("do not continue until the
owner has checked that file"), the run stops there (`DETENIDO`): nothing more is sent. Close that Revit without saving
and check the file the reply names.

### Owner folder for the `c-as-outside` refusal

`c-as-outside` proves that a test copy is never saved as a new file in an owner folder (`outside_copies_root`, refused by
the CLI before the pipe). It needs one owner-enabled folder outside `.bim/native-runs`, listed in
`.bim/revit-enabled-roots.txt` (one absolute path per line; `#` starts a comment), for example:

```
# owner-enabled folders
C:\Proyectos\BIM-Agentic-Owner
```

The step uses the first usable entry and aims at a subfolder that does not exist
(`<owner>\bim-agentic-no-existe-<utc>-r<run>\...-fuera-como.rvt`), so nothing is written there even if the guard
failed. Without such an entry the step is **blocked** (`OK con bloqueados: copia (1)`), not failed.

## Preconditions

- Revit 2025 with the UI in **English**: `schedule.create` finds the fields `Mark` and `Type` by Revit's visible
  (localized) name; the catalogue has no built-in id form for schedule fields, so a failure of that step carries
  "precondición: Revit con la interfaz en inglés". Parameters are otherwise addressed by built-in id
  (`ALL_MODEL_INSTANCE_COMMENTS`, `WALL_USER_HEIGHT_PARAM`, `CURVE_ELEM_LENGTH`), never by localized name.
- The default metric template: two levels, a floor plan of the lower one, a basic and a curtain wall type, a non-glazed roof type, wall-hosted door
  and window types, and (for `estructura`) structural column, framing, isolated and wall foundation types,
  (for `suelos`) a ceiling type and (for `alzados`) an elevation view type. A missing
  one blocks the steps that need it.

## Groups, in order

| Group | Task | Steps and what each one checks |
|---|---|---|
| `v1` | C04 | The 17 unchanged v1 steps: queries, four walls, curved wall, door, window, floor, room, replay, conflict, client-side arc refusal. |
| `v2` | P9-01 | Levels pair; roof types; hip roof (30 degrees) on the upper level over the 6000 x 4000 rectangle (level, type, 4 sloped edges, area); straight stair Level 1 to Level 2 at x = -8000 (levels, width 1000, run ends, risers = desired); straight curtain wall with 3 vertical + 2 horizontal added grid lines (type, height, 5 added lines); 1000 x 1000 opening in the v1 floor (host, profile, area). |
| `vistas` | P4-01 | Section view family types; view templates; floor plan of the v1 level (name, type, level); section (0,0)-(6000,0), depth 3000, -500 to 4000 (right (1,0,0), up (0,0,1), view (0,-1,0), origin y 0, crop x 0 to 6000 and z -500 to 4000, far clip, crop active); isometric 3D with box (0,0,0)-(8000,6000,3500). Same requests and expected values as `tests/integration/native-views-probe.ps1`. |
| `snapshot` | P2-01 | `query.snapshot` (document, v1 door 1500 mm and window 2000 mm along their host wall axes with sills 0 and 900, floor unmapped `no_bim_ir_kind`, curved wall unmapped `curved_wall_unsupported`); a second snapshot whose readback is byte-identical. |
| `consultas` | P1-02 | `query.elements` walls (OST_Walls, at least 5, south wall listed, not truncated); limit 1 (truncated, reason `limit`); doors on the v1 level; default parameters include Comments by built-in id; a missing parameter name (`missing_parameters`); `query.inspect` of the south wall (WALL_USER_HEIGHT_PARAM 3000 mm); unknown UniqueId (`reference_not_found`). |
| `estructura` | P9-02 | Levels pair; structural types column, framing, foundation, wall_foundation; `query.grids`; grid (20000,-2000)-(20000,6000) and its replay; column at (20000,0) base to top level; beam (20000,0)-(26000,0) on the upper level; isolated footing at (20000,0); wall foundation under the v1 north wall. A template without a loaded structural family fails that type query and the steps that need it say so. |
| `documentacion` | P4-02, P4-11 | Title blocks; its own floor plan; two grids 3000 mm apart; dimension between the grids (3000 mm); dimensions between the south and north walls on their interior and on their exterior faces (each 4000 mm ± the wall type width, the two differing by 2 × width; which face pair is the inner one depends on Revit's wall orientation, so it is not asserted); wall tag; door tag with leader and head (1500,-1500); door schedule Mark, Type sorted by Mark; sheet `C04-r1-A101` and its replay; plan and schedule placed on the sheet; the same plan placed again refused with `args_invalid` naming the sheet. P4-11 two-pass documentation update (20 `doc-up-*` steps): test wall + reference wall, section (dry-run baseline of its dependents, at most 2, its plan marker), tag, dimension; move the wall 1000 mm; probe, confirm and real `element.delete` of the stale dimension, tag and section in that order with exact `confirm_dependents` (only the section baseline is accepted; this group deletes only what it made); then re-created section, tag (head moved, not orphaned) and dimension (+1000 mm), stale tag `reference_not_found`. |
| `diario` | P2-03 | `journal.read` baseline (attached, document, `baseline_existed` false); one CLI wall; read again (`skipped_add_in` grew, the wall is in `diff.added`, no external entry for it); an empty read; two `peek` reads that are byte-identical. |
| `formas` | P9-09 | `direct_shape.create` generic_model box (50000,0,0)-(51000,1000,1000) (category, OST_GenericModel, name, volume 1e9 mm3, box within 1 mm); site extrusion 1200 x 800 at (52000,0), 900 high on the v1 level (OST_Site, volume 8.64e8 mm3, box z from the level elevation); a crossed outline refused by the CLI (`boundary_self_intersecting`, `args.shape.outline[0]`). |
| `extrusion` | P9-07 | Roof types; `roof.create_extrusion` barrel (arc (-300,2700)-(6300,2700) through (3000,3800), extents 0 to 4000) on an axis-aligned plane (30000,0)->(36000,0), the reversed plane (36000,10000)->(30000,10000) and a diagonal plane (40000,0)->(43600,4800) (roof and reference plane created, level, type, plane echo, extents, one arc with its crown at (3000,3800), the box holds the profile swept to the plane's left within 25 mm and not the one swept to its right); a closed profile refused by the CLI (`args_invalid`, `args.profile`). |
| `suelos` | P9-10, P9-13 | `floor.create` 4000 x 3000 at (60000,0) with `height_offset_mm` 500 (element, level, type, offset, area); the same outline at (66000,0) with a 30 degree slope, arrow (66000,1500)->(70000,1500) (measured slope, top face at the level under the tail and 2309.4 mm above it under the head within 0.1 mm, sloped area 13.856 m2); `query.ceiling_types` (first type, its `Family: Type` reference); `ceiling.create` at (72000,0), 2600 mm above the level (element, level, type, offset, area). A template without a ceiling type blocks the last two. |
| `recintos` | P9-11 | `room_separator.create` loop (80000,0)-(84000,3000) on the v1 level (4 lines, height, total length); a room inside it whose area is the loop's 12 m2 (the lines bound rooms); an open polyline (86000,0), (88000,0), (88000,2000) (2 lines); a crossed loop refused by the CLI (`boundary_self_intersecting`, `args.points[0]`); `floor.create` at (90000,0) on the upper level; `shaft.create` 1000 x 1000 at (91000,1000) from the lower level -200 mm to the upper level +300 mm (levels, offsets, height, 4 edges); `query.inspect` of that floor: 11 m2 left (the shaft cut it); one level given twice refused by the CLI (`levels_not_distinct`, `args.top_level`). A model with one level blocks the floor, the shaft and the inspection. |
| `pdf` | P9-12 | Its own floor plan and sheet `C04-r1-P101`, the plan placed on it; `view.export_pdf` of the sheet and the plan into one file `C04-r1-laminas.pdf` (both views in the order asked, one file in a new `.bim/exports/<utc>` folder, `%PDF-` header, size and sha256 equal to the file on disk, 2 pages or `null` when the file does not state them plainly); the sheet alone with the default name `export.pdf`; the same sheet twice refused by the CLI (`args_invalid`, `args.views[1]`); the same sheet by UniqueId and by `number - name` refused by the add-in (`args_invalid`, `args.views[1]`, nothing exported). The two PDF files stay in `.bim/exports`: open `C04-r1-laminas.pdf` and check by eye that page 1 is the sheet and page 2 the plan, because the readback cannot tell the page order. These exports run with unsaved changes already in the document, so they do not test that the model stays unchanged: `c-pdf-clean` in group `copia` does. |
| `alzados` | P9-14 | View family types (an elevation type; none blocks the next three steps); `view.create_elevation` at (100000,1500) on the v1 level with the four sides named, 1:50 (4 views and the marker created, each view's type, name, scale and real view direction; marker position); another marker at (106000,6500) that only looks east, with the default type, name and scale (1:100): a fixed position or direction in the readback cannot pass both; a name already used, in capitals, refused by the add-in (`args_invalid`, `args.sides[1].name`); the same side twice refused by the CLI (`args_invalid`, `args.sides[1].looking`). `elevation_side_mismatch` means that a side of the marker looks another way than the code assumes (the Revit documentation does not say which index is which): nothing was created, and the message gives the side number and where it looks, which is what is needed to correct it. The marker position is compared within 2500 mm because Revit may give only its symbol's box in the plan (`point_source` `plan_box`). No step tries a view template: the test model has none that is known to fit. |
| `duplicados` | P9-15 | `view.duplicate` of the plan `doc-plan` of `documentacion`, which has dimensions and tags: `duplicate` (a new view, same type, its name, no primary view, 0 annotations while the source has at least one); the same request again (`replayed`, same view); `with_detailing`, the source given as `floor_plan: <name>` (as many annotations as the source); `as_dependent` (the primary view is the source). The 3D view of `vistas` duplicated without a name (a `ThreeD` view Revit names: a fixed type in the readback cannot pass both). Refused by the add-in, nothing created: that 3D view `as_dependent` (`view_duplicate_mode_not_allowed`, `args.mode`, naming the modes it allows) and a name already used, in capitals (`args_invalid`, `args.name`). If the 3D step succeeds instead, Revit does allow it and the step has to change, not the command, which only asks Revit. If `u-detailing` fails because the two annotation counts differ, the session is not broken: that is a finding about what Revit copies (the command keeps the view and warns); paste us the line and the `warnings` of the reply. Detail lines, locks and automatic sketch dimensions are not counted as annotations. |
| `detalle` | P9-16 | In the plan `doc-plan` of `documentacion`: a text of two lines at (-9000,9000) with the default text type (view, text stored with Revit's `\r` between its lines, position); the same request again (`replayed`, same text); a closed triangle of detail lines (3 lines, 6000 mm, both ends of each); an L-shaped filled region (its 6 edges). In the section of `vistas`, given as `section: <name>`, whose plane is y = 0: a text asked at y = 2000 with the type of the first one, a line asked from y = 700 to y = -200 and a 1000 x 1000 region asked at y = 300, all read back at y = 0 (a readback that repeats the request cannot pass). Refused by the add-in, nothing created: a text in the 3D view (`view_cannot_hold_detail_items`, `args.view`), a text in the section with an [x, y] point (`point_not_mapped_in_view`, `args.point`), a region with a type that does not exist (`reference_not_found`, `args.type`). Refused by the CLI: a crossed outline (`boundary_self_intersecting`, `args.boundary[0]`). Look at both views afterwards: the plan shows, left of the grids, the two-line text, the triangle and the hatched L; the section shows the text, a horizontal line at height 500 and a hatched square. The first line of the plan text must start at (-9000,9000), 1500 mm above the top vertex of the triangle: the readback cannot tell which corner of the text Revit put there. If a step fails only in a position, paste us the line. |
| `columnas` | P9-17 | Levels (the two lowest), architectural column types (`query.family_symbols` with category `column`: the first one placed by levels; none blocks the steps that need it) and structural column types. `family_instance.place` with category `column` at (120000,0) from the lower level +150 mm to the upper level -250 mm, turned 30 degrees (category `column` / `OST_Columns`, type, base and top level, point, both offsets and rotation read back); the same request again (`replayed`, same column); a second column at (123000,0) with no offsets, turned -45 degrees (read back 315, offsets 0). Refused by the add-in, nothing created: the structural column type asked as an architectural column (`column_category_mismatch`, `args.symbol`) and the architectural type asked in `structural_column.create` (`column_category_mismatch`, `args.type`). Refused by the CLI: a column without `top_level` (`args_invalid`, `args.top_level`). Look at the two columns afterwards in 3D: the first starts 150 mm above the lower level and ends 250 mm below the upper one, the second spans the two levels; both are turned about their centre. A template without an architectural column family blocks those steps: load one (for example `M_Rectangular Column` from the library's Columns folder) and run again. |
| `llamadas` | P9-18 | `view.create_drafting` named `C04 <stamp> r1 diseno encuentro` at 1:5 (a `DraftingView`, its type, name and scale read back); the same request again (`replayed`, same view); the same name in capitals refused by the add-in (`args_invalid`, `args.name`). View family types (a `Detail` type; none blocks the section callout). `view.create_callout` of the plan `doc-plan` of `documentacion` from (4000,3000) to (1000,1000), named, 1:20, with no type (a `FloorPlan` with the plan's own type, the parent's UniqueId and name, crop region active from (1000,1000) to (4000,3000)); a callout of the section of `vistas` with the `Detail` type, its corners asked at y = 800 and y = -400 and read back on the section plane, from (1000,0,0) to (3000,0,2500) (a `Detail` view Revit names). Refused by the add-in, nothing created: a callout of the 3D view (`view_cannot_hold_callout`, `args.parent`). Refused by the CLI: a rectangle of zero width (`length_invalid`, `args.rectangle`). Look at the plan and the section afterwards: each shows a callout bubble around that rectangle, and the drafting view is empty. If a callout step fails only in its parent name, its crop corners or because Revit refuses the type, the session is not broken: paste us the line. |
| `bordes` | P9-19 | Slab edge types (`query.family_symbols` with category `slab_edge`: the first one; none blocks the steps that need it). A floor of its own from (130000,0) to (134000,3000) on the level of v1. `slab_edge.create` along edge 0 of that floor given by its index, with a vertical offset of -50 mm (the slab edge, its type, the floor as its only host, the offset, and the edge read on the floor's top: index 0, from (130000,0) to (134000,0) at the level's height); the same request again (`replayed`, same slab edge); a second slab edge along the east and north edges given by their ends, asked the other way round, with a horizontal offset of 100 mm (indices 1 and 2 and their ends read back). Refused by the add-in, nothing created: the floor's diagonal (`edge_not_floor_top_edge`, `args.edges[0].line`), the curved wall of v1 as floor (`edge_not_floor_top_edge`, `args.edges[0].floor_uid`), the floor type as slab edge type (`type_not_slab_edge`, `args.type`). Refused by the CLI: the same edge twice (`args_invalid`, `args.edges[1]`). Look at the floor afterwards in 3D: a slab edge under its south edge, 50 mm lower than the other two, and one along its east and north edges, 100 mm out. If a step fails only in an index (Revit kept the boundary in another order), an end or a host, the session is not broken: paste us the line. A template without a slab edge type blocks those steps: load one (for example from a template that has `Slab Edge`) and run again. |
| `transformar` | P1-09, P1-10 | A wall (0,15000)-(3000,15000); `element.move` (1000,500,0) and its replay (`replayed`); a zero vector refused by the CLI (`length_invalid`); `element.copy` (0,2000,0) (one copy at (1000,17500)-(4000,17500)); `element.rotate` of the copy 90 degrees about (1000,17500) (end at (1000,20500)); the v1 door turned without its wall (`element_not_rotatable`, "include the host"); 360 degrees refused by the CLI (`angle_invalid`); `element.mirror` across x = 6000 keeping the original (new wall at (8000..11000,15500)). |
| `copia` | P1-08, P1-14 | `document.save_copy` into `.bim` outside `.bim/native-runs` refused by the CLI (`save_copy_refused`, `outside_copies_root:`); the copy next to the fixture (path, open document = the copy, source unchanged, not modified, sha256 and size equal to the file on disk, warning); the same request again refused by the CLI (`target_exists:`, not replayed); `query.levels` naming the copy (succeeds; if `c-save` failed after Save As this probe switches the run to the copy); `query.levels` naming the fixture (`document_conflict`). Then `c-pdf-clean` (P9-12), the one step that tests that a PDF export leaves the model unchanged: `view.export_pdf` of the `pdf` group's sheet while the copy has no unsaved changes (`had_unsaved_changes` must be false); if the export leaves any, the add-in answers `transaction_failed` ("unsaved changes that were not there before the export") and the step fails. Then P1-14 `document.save_as` on the copy: a target in a missing subfolder of the first owner folder of `.bim/revit-enabled-roots.txt` refused by the CLI (`c-as-outside`, `save_as_refused`, `outside_copies_root:`; blocked when no owner folder is listed); the copy saved as `-guardado.rvt` next to the fixture (`c-as-save`: new path, open document = the new file, previous path = the copy and unchanged on disk, not modified, sha256 and size equal to the file on disk, moved-document warning); the same request again refused by the CLI (`c-as-save-again`, `target_exists:`, not replayed); `query.levels` naming the new file (`c-as-levels-new`, the post-save path readback; if `c-as-save` failed after Save As this probe switches the run to the new file); `query.levels` naming the copy (`c-as-levels-previous`, `document_conflict`). Every later step names the new file. |
| `modificar` | P1-05, destructive, last (on the file Revit has open: the `-guardado.rvt` file, or the copy, or the fixture) | Inspect the west wall height (3000); `element.set_parameter` WALL_USER_HEIGHT_PARAM 3200 dry run (before 3000, after 3200, modified empty), inspect (still 3000), real (modified), replay (`replayed`), inspect (3200); Comments text (ALL_MODEL_INSTANCE_COMMENTS); read-only CURVE_ELEM_LENGTH refused (`args_invalid`, field `args.parameter`, detail "read-only"); `element.delete` of the south wall dry run (the door among the dependents), refused without `confirm_dependents` (`args_invalid`, field `args.confirm_dependents`, detail "unconfirmed"), deleted with exactly the dry-run dependents; inspect the deleted wall (`reference_not_found`). |

Every write uses a new `operation_id` (`c04-<utc>-r<run>-<step>`); replays reuse the original step's id on purpose.
Nothing is retried automatically.
