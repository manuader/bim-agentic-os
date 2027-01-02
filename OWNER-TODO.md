# Owner-only actions
- [x] 2026-10-23 — Explicit hourly same-chat heartbeat approval received; native creation ACTIVE id bim-agentic-os-baton.
No current owner action required for the completed bounded IFC slice. Future existing BIM-IR schema changes require a concrete proposed ADR and explicit approval, as stated in standing rules; do not ask for an unspecified migration now.

- [x] 2026-10-23 owner confirmed Load Once in chat. Native relay2: Revit child PID49416 is at actual TaskDialog_Security_Unsigned_File_Loading (journal.0253.txt). Choose Load Once / Cargar una vez for BIM Agentic OS Fixture in that new instance, only if accepting this compiled add-in. Never interact with production PID2544 for the fixture. Await fixture-result.json in cf04a54c-61a3-4fd2-a572-fc0a66eb0bad; no A/B dispatch yet.
- [x] Owner confirmed Load Once in chat. Second isolated fixture PID37936: actual unsigned add-in dialog observed journal0254. Choose Load Once for BIM Agentic OS Fixture to load the corrected DLL. New run eb4d5b32-6924-433d-ae4b-2e6e2ad4e169; first child49416 closed normally; production2544 untouched.
- [x] Actual journal0255 API_SUCCESS confirms add-in started after human UI choice (no chat answer inferred). Third isolated fixture PID41316: actual unsigned add-in dialog journal0255. Choose Load Once for BIM Agentic OS Fixture to load width-readback fix. Third/final native attempt budget; no blanket Always Load requested. Run e2ce96ec-17a1-4763-9359-0eb60dce5123.

## Relay3 (2026-10-23)
- [ ] Publish relay3 work (relay3 could not push). In the repo folder on Windows:
  `git fetch .bim/baton/2026-10-23-core-ifc/relay3.bundle relay3:relay3` then `git push origin relay3`. Do not merge to main until CI on that branch is green (M01 was never compiled). Owner chose to link GitHub (Settings → Connectors); the next Claude relay pushes it once linked. The bundle now includes 5ab0313 (ADR acceptance).
- [x] 2026-10-23 owner approved option A — Decide ADR0007 cross-store recovery (docs/architecture/adr/0007-cross-store-recovery.md): approve option A (recommended, no schema change), choose B/C, or defer. Unblocks R02.
- [x] 2026-10-23 owner approved option A — Decide ADR0008 typed Geometry/Units (docs/architecture/adr/0008-typed-geometry-units.md): approve option A (recommended, persisted bytes unchanged), choose B/C, or defer. Unblocks G02.
- [ ] N21 native repeatability + full-rebuild baseline: needs ≥3 new isolated Revit launches, each with your Load Once for the fixture add-in. Say when you can be at the machine.
- [ ] Close the isolated fixture Revit (PID 41316) if still open; never production (2544).
- [x] 2026-10-23 approved; scheduled task bim-agentic-os-relay created — Approve or edit the hourly Claude relay prompt shown in chat (not created yet).

## Relay4 (2026-10-23T17:05Z, scheduled) — blockers, nothing else runnable
- [ ] Publish relay3 (still unpushed). Relay4 verified the bundle (d159594..5ab0313, 12 commits, all authored Ezequiel Ader, no AI attribution) but could not push: the cloud git proxy says `manuader/bim-agentic-os is not in this session's authorized repository set` and the computer's VM gets HTTP 403 from its proxy for github.com. Either run on Windows: `git fetch .bim/baton/2026-10-23-core-ifc/relay3.bundle relay3:relay3` then `git push origin relay3`, or add manuader/bim-agentic-os to the scheduled task's repository sources so the next relay can push.
- [ ] R02/G02 (ADR0007/0008 option A) need a .NET 8 SDK for TDD. Neither the cloud workspace nor the computer's VM can reach dot.net / builds.dotnet.microsoft.com / api.nuget.org (egress blocked). Allow those hosts in the organization's network egress settings, or run R02/G02 in a Windows-side Codex/Claude session with the SDK. Relay4 did not write untested C#.
- [ ] Git in the connected folder needs delete permission (git lock files); the relay will request it when it has a commit to land.
- [ ] (relay4, owner chat, revised) The Cowork task bim-agentic-os-relay has no Repository field. Instead, create a local task in Claude Desktop → Code → Scheduled → New task → Advanced settings → Only on this computer, folder = the repo, Hourly. It uses Windows git credentials and the local .NET SDK (no egress needed). The prompt is in the relay4 chat. Then pause bim-agentic-os-relay.
- [ ] (relay4) Until then, publish from Windows: `git push origin relay3`. The relay3 branch is already in your local repo, 14 commits, up to 5a1c3b6. Afterwards relay3.bundle and relay4.bundle can be deleted.

## Relay5 (2026-10-23)
- [x] Publication: GitHub linked; relay3/relay4 pushed and merged; main d9d6278 CI green.
- [ ] `git pull` in the Windows checkout (main moved d159594 → d9d6278).
- [ ] On Windows: `pwsh -NoProfile -File scripts/verify.ps1` and `pwsh -File scripts/check-native-source.ps1` (MCP, typed units and reconcile only verified on Ubuntu CI; Revit add-in compile not rechecked).
- [ ] N21: when you can be at the machine, ≥3 isolated Revit launches with Load Once each, plus a full-rebuild run.

## Relay7 (2026-10-23)
- [ ] `git pull` (main is now b836e2a).
- [ ] With Revit on your machine: `pwsh -File scripts/check-native-source.ps1` — the Revit add-in compile was not rechecked after the typed-units/reconcile core changes (CI has no Revit). Windows `verify.ps1` now runs in CI on windows-latest.
- [ ] N21 remains: native repeatability (≥3 isolated runs, Load Once each) + native full-rebuild comparison. The IFC rebuild baseline is done (no time delta; identity delta).

## Relay14 (2026-10-24)
- [ ] `git pull` (main is now bbb3264).
- [ ] With Revit: `pwsh -File scripts/check-native-source.ps1`. The add-in now also compiles runtimes/revit-native/NativeReconcileContract.cs, and the Bim.Core changes (typed units, CloudGuard, durable writes) were never compiled against Revit.
- [ ] N21 unchanged, plus the native reconcile step: in an isolated fixture run BatchExecutor.Run → fixture.checkpoint, take the Payload after verify_reopened_storage, call NativeReconcileContract.ParsePayload(payload, uid, true) + Reconcile(coreDirectory, …) against Core at r → expect `replayed`; close-without-save case must not commit Core.

## Relay27 (2026-10-25)
- [ ] GitHub access for the scheduled relay: this run could not push nor read the GitHub API ("manuader/bim-agentic-os is not in this session's authorized repository set"; computer VM has no route to github.com). Re-add the repository / GitHub connection to the scheduled task bim-agentic-os-relay (or reconnect GitHub in Settings → Connectors). Until then relays cannot use CI as oracle or publish, so the rule-4c batch is on hold.
- [ ] Still open: `git pull` (main fff4196), `pwsh -File scripts/check-native-source.ps1` with Revit, N21.

## Relay68 (2026-10-30)
- [x] git pull, check-native-source.ps1 (PASSED), N21 runs 1–2 pass.
- [ ] Close the leftover test Revit "BIM-Agentic-Test" without saving (third N21 run, timed out).
- [ ] N21 third run, later: `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Runs 1` and click Load Once.

## Relay134 (2026-11-02, cloud)
- [x] GitHub access for the cloud scheduled relay works now (push to baton/state and main, API/CI reads). Older "give the scheduled task GitHub access" items are resolved.
- [ ] 🔒 P1-04/C04 catalogue re-run with the pipe fix (main includes ed5c759): `git pull` then `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (click Load Once). Expect 17/17.
- [ ] 🔒 N21 third run: `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Runs 1`.
- Optional: allow dot.net / builds.dotnet.microsoft.com / api.nuget.org in network egress so cloud relays can build locally (faster than CI round-trips). Not required.

## Relay135 (2026-11-02, cloud)
- No new owner action. Still open: 🔒 P1-04/C04 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once) and 🔒 N21 `... -Runs 1`.

## Relay136 (2026-11-03, cloud)
- [ ] Optional, when convenient: register the MCP server in Claude Desktop (P1-03). Quit Claude Desktop, `git pull`, then `pwsh -NoProfile -File scripts/install-mcp.ps1 -Build` (prints CONFIG path and makes a backup; roll back with `-Uninstall`). Check Settings → Developer shows bim-agentic-os. See docs/mcp-setup.md.
- [ ] 🔒 Catalogue v2 (P9-01: roof, stair, curtain wall, floor opening) still needs an owner-attended smoke run on a test copy; it will be added to `-Catalogue` in a later relay. Still open: 🔒 P1-04/C04 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once) and 🔒 N21 `... -Runs 1`.

## Relay137 (2026-11-03, cloud)
- [ ] 🔒 P4-01 view commands probe, in the same owner session as the catalogue re-run (after `git pull`): run `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once), then with its result values `./tests/integration/native-views-probe.ps1 -DocumentPath <result.documentPath> -DocumentIdentity <result.documentUniqueId> -PipeName <result.pipeName> -Dotnet <absolute dotnet.exe> -CliDll <absolute Bim.Cli.dll> -EvidenceDirectory <absolute run dir>`. Only on the BIM-Agentic-Test*.rvt copy. Exit 0 = section + boxed 3D view created and read back; exit 2 = mismatch (report.json shows requested vs observed).
- Still open: 🔒 P1-04/C04 `-Catalogue`, 🔒 N21 `-Runs 1`, optional MCP install (`scripts/install-mcp.ps1 -Build`; tools/list now includes catalogue v2 and the view commands).

## Relay138 (2026-11-03, cloud)
- [ ] Review the CABA rule pack values marked `source_confidence=to-verify` in skills/ar.caba.codigo-edificacion/skill.json (1st-class height 2.60 m, 3rd-class 2.40 m, corridor 2.10 m, illumination x = 10, ventilation k = i/3, dormitorio as 3rd class per the housing RT). Tell a relay which numbers to change or mark cited (article + source).
- [ ] 🔒 P2-01 query.snapshot, in the same owner session as the catalogue re-run (after `git pull`, on the BIM-Agentic-Test*.rvt copy only): send `{"command":"query.snapshot","args":{}}` through the CLI `revit-command` verb or the MCP tool `revit_query_snapshot` with a straight centreline wall, a door, a window, a floor and a rectangular room in the model; run twice and confirm byte-identical replies, door/window ends on the wall axis, and the floor under `unmapped` as `no_bim_ir_kind`.
- Still open: 🔒 P1-04/C04 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once), 🔒 P4-01 views probe, 🔒 N21 `... -Runs 1`, optional MCP install.

## Relay139 (2026-11-03, cloud)
- [ ] 🔒 P1-02 element queries, in the same owner session as the catalogue re-run (after `git pull`, on the BIM-Agentic-Test*.rvt copy only), through the CLI `revit-command` verb or MCP tools `revit_query_elements` / `revit_query_inspect`: (1) `{"category":"wall"}` → fixture walls by ascending id with level, family, type, Mark/Comments; (2) `{"category":"door","level":"<Level 1 UniqueId>","parameters":["Width","Fire Rating"]}` → Width in mm, Fire Rating present or under missing_parameters; (3) `{"level":"Level 1","limit":2}` → returned 2, truncated true, no views/annotations listed; (4) `{"category":"OST_NotACategory"}` → reference_not_found; (5) inspect a wall UniqueId → Unconnected Height in mm, Area m2, Volume m3, Base Constraint with the level UniqueId (compare with the Properties panel); (6) inspect an unknown UniqueId → reference_not_found; (7) document has no unsaved change / new undo entry afterwards.
- Still open: 🔒 P1-04/C04 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once), 🔒 P4-01 views probe, 🔒 P2-01 query.snapshot, 🔒 N21 `... -Runs 1`, CABA to-verify values review, optional MCP install.

## Relay140 (2026-11-03, cloud)
- No new owner action (PDF reader, alternatives scoring and BCF export are headless and unit-tested in CI).
- Optional: if you have a BCF viewer (e.g. BIMcollab Zoom, Solibri), open a BCF produced by tests/bcf to confirm it loads; the official buildingSMART XSDs could not be fetched from the cloud.
- Still open: 🔒 P1-04/C04 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once), 🔒 P4-01 views probe, 🔒 P2-01 query.snapshot, 🔒 P1-02 query.elements/inspect, 🔒 N21 `... -Runs 1`, CABA to-verify values review, optional MCP install.

## Relay141 (2026-11-03, cloud)
- [ ] 🔒 P9-02 structure commands + P2-03 edit journal, in the same Revit session on a test copy (never production): `git pull` (main 2b3b36e), then `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once). Probe steps are in docs/SESSION-2026-11-03-relay141-structure-styles-journal.md ("Owner probes"). No new decision needed.

## Relay142 (2026-11-03, cloud)
- [ ] 🔒 P4-02 documentation commands, in the same owner session as the catalogue re-run (after `git pull`, only on a BIM-Agentic-Test*.rvt copy with two parallel grids, a wall, a door and a Level 1 floor plan), through the CLI `revit-command` verb or the MCP tools: `query.title_blocks`; `dimension.create_linear` between the two grids (expect value_mm = grid spacing) and between two parallel walls with `wall_face` interior; `tag.create` on the wall with and without `head`; `schedule.create {"category":"door","fields":["Mark","Type"],"sort_by":"Mark"}`; `sheet.create {"number":"A101","name":"Test"}`; `sheet.place_view` of the plan and the schedule at [420,297]; place the plan again → args_invalid naming A101; a legend on two sheets is allowed; replay one operation_id → same receipt. Record requested vs observed values.
- Optional (no Blender installed now): open a .glb written by `GltfExporter.WriteGlb` (adapters/gltf/README.md) via Blender File → Import → glTF 2.0; walls upright in metres, Custom Properties show bim_id/kind/level.
- Still open: 🔒 P1-04/C04 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once), 🔒 P4-01 views probe, 🔒 P2-01 query.snapshot, 🔒 P1-02 query.elements/inspect, 🔒 P9-02 structure, 🔒 P2-03 journal.read, 🔒 N21 `... -Runs 1`, CABA to-verify values review, optional MCP install.

## Relay144 (2026-11-03, cloud)
- [ ] 🔒 P1-05 modify/delete probe (fixture copy only, never production): `git pull` (main a31af61), then in an owner Revit session (`pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1`, Load Once) run the recipe in docs/SESSION-2026-11-03-relay144-modify-cad-draft-prototypes.md "Owner probe": element.set_parameter dry-run/real/replay, read-only refusal, type parameter also_modified; element.delete dry-run dependents, pinned dependent refusal, confirm_dependents.
- Still open: 🔒 -Catalogue re-run (P1-04/C04) + views/snapshot/elements/structure/journal/documentation probes; N21 run 3; CABA to-verify review; optional MCP install; optional Blender .glb check.

## Relay145 (2026-11-03, cloud)
- [x] P1-04/C04 catalogue v1 17/17 in Revit (owner session 20261103T174908Z) → ✅ verified-in-revit. CABA values confirmed → owner-confirmed in the rule pack (P5-06).
- [ ] 🔒 ONE run verifies everything waiting for Revit (P1-06, replaces the separate views/snapshot/elements/structure/journal/documentation/modify probes): `git pull`, then `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue`, click Load Once, don't touch the child Revit until it ends. Pass = line ends `resultado: TODO OK` (total 81/81). `OK con bloqueados: …` = the test template lacks a family/type/level (named in "Bloqueado el paso" lines). Schedule fields assume an English Revit UI. Close the child Revit without saving. Evidence: .bim/native-sessions/<utc>/summary.json. Details: docs/owner-verification-session.md.
- [ ] Decide: are escritorio, estudio and biblioteca third class like dormitorio? (9 CABA rules stay to-verify until you say so.)
- [ ] Decide: OK to keep the 4-code Uniclass 2015 excerpt (CC BY-ND 4.0, attributed, unmodified) in the repo? (core/Bim.Core/Classification/README.md)
- Still open: 🔒 N21 run 3 (`... -Runs 1`); optional Blender .glb check.

## Relay147 (2026-11-04, cloud)
- [ ] Materials/types overlap: your chat branch `chat-materials-types` and the relay branch `relay147-P9-06` implement the same commands (material.create, wall_type.create, floor_type.create). The relay did NOT merge its version. Tell a relay (OWNER.md) whether to independently review and merge `chat-materials-types` (porting relay147-P9-06's hardening: core/shell readback, ordinal-first name pick, 1.2 mm minimum layer, Revit name errors → args_invalid), or merge it from the chat yourself.
- No Revit action new this relay (P8-05 IFC import and P3-04 local validation are headless, CI-tested). Still open: 🔒 one `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` run (81 steps) on a test copy, 🔒 N21 `... -Runs 1`, escritorio/estudio/biblioteca class, Uniclass CC BY-ND excerpt OK?

## Relay148 (2026-11-04, cloud)
- No new owner action (P4-03 documentation regeneration, P6-05 brief extraction, P7-04 circulation are headless and unit-tested in CI).
- [ ] Decide P9-06: should a scheduled relay independently review and merge the chat branch `chat-materials-types` (material.create/set, wall_type.create, floor_type.create, query.fill_patterns, element.change_type) and port the relay147 hardening, or will the owner chat merge it? Answer in OWNER.md.
- Optional: send a real DXF/PDF floor plan with room labels (no client data) into `.bim/` so a relay can test P6-05 brief extraction beyond synthetic fixtures.
- Still open: 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` on a test copy (Load Once), escritorio/estudio/biblioteca class, Uniclass CC BY-ND excerpt, 🔒 N21 `... -Runs 1`.

## Relay149 (2026-11-04, cloud)
- No new owner action. New on main (bb0ccc2): `pwsh -File scripts/package.ps1 -OutputDirectory <new folder>` builds a release package (CLI + MCP + add-in manifest template) and `scripts/package-verify.ps1 -PackageDirectory <folder>` checks it; `query.journal` (read-only) is compiled but not yet in the owner -Catalogue steps.
- Still open: 🔒 ONE `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` on a test copy (Load Once); 🔒 N21 `... -Runs 1`; escritorio/estudio/biblioteca class; Uniclass licence.

## Relay151 (2026-11-04, cloud)
- No new required owner action (P4-04 default documentation set, P6-06 DXF attributes/MTEXT, P7-05 facade openings are headless and unit-tested in CI).
- Optional decision: for lots between party walls (medianeras), confirm that illumination windows may go only on the front and back (contrafrente) footprint edges; P7-05 currently takes the allowed edges as an option (default all four).
- Optional: if you have a real CAD plan with room-tag blocks (ATTRIB NAME/AREA), drop a copy in the repo's tests/cad/fixtures via a relay request to replace the hand-written fixture.
- Still open: 🔒 one `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` run on a test copy (Load Once), 🔒 N21 `... -Runs 1`, escritorio/estudio/biblioteca class, Uniclass licence.

## Relay152 (2026-11-04, cloud)
- No new required owner action (P2-06 provenance ledger, P10-06 jurisdiction registry, P5-04 style defaults into the intent compiler are headless and unit-tested in CI).
- FYI: skills/ now contains a clearly fictitious stub jurisdiction pack `xx.example.codigo-ejemplo` (every rule marked STUB, refused unless a caller opts in) used only to prove multi-jurisdiction selection. Say in OWNER.md if you'd rather it lived under tests/.
- Optional: the style packs don't define a door height or an interior wall type name; if you want defaults (e.g. door 2.05 m, interior "Tabique 10"), tell a relay the values.
- Still open: 🔒 one `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` run on a test copy (Load Once), 🔒 N21 `... -Runs 1`, escritorio/estudio/biblioteca class, Uniclass licence, party-wall facade edges (P7-05).

## Relay153 (2026-11-04, cloud)
- [ ] 🔒 P1-08 document.save_copy, in the same owner session as the catalogue run (after `git pull`, on `.bim/native-runs/<run>/BIM-Agentic-Test.rvt` only): make one change (e.g. wall.create); `revit_document_save_copy` with `path = <run>\BIM-Agentic-Test-copy-1.rvt` → success, `sha256` equals `Get-FileHash` of the file (while Revit still has it open), `source_unchanged` true, `is_modified` false, the Revit title shows the copy; `query.levels` with `document.path` = the copy succeeds; repeat → `save_copy_refused` `target_exists`; a target outside `.bim/native-runs` → `outside_copies_root` before the pipe.
- [ ] 🔒 P9-07 roof.create_extrusion on an enabled test copy: `level` "Level 1", `type` from `revit_query_roof_types`, `plane` {start [0,0], end [6000,0]}, `profile` [{kind: arc, start [-300,2700], end [6300,2700], through [3000,3800]}], extrusion -300 to 10300 → success, created = [roof, reference plane], roof spans y -300…10300. Repeat with the plane reversed ([6000,0]→[0,0]) → roof along -y. Diagonal: plane [0,0]→[6000,6000], flat line profile u 0..8485 at z 3000, extrusion 0..1000 → roof on the north-west side. A transaction_failed detail tells which unverified API assumption is wrong. (P1-11 will add these to `-Catalogue`.)
- Still open: ONE `-Catalogue` run (81 steps) on a test copy, N21 run 3, escritorio/estudio/biblioteca class, Uniclass licence, party-wall facade edges (P7-05), style-pack door height / interior wall type defaults.

## Relay155 (2026-11-04, cloud)
- No new owner action: P4-05 (documentation replacement plan), P6-07 (cad-draft/cad-brief CLI) and P7-06 (facade windows in BIM-IR) are headless and unit-tested in CI.
- Optional: try `dotnet Bim.Cli.dll cad-draft <your plan>.dxf out.json --metres-per-unit 0.001` (or cad-brief) on a real plan of yours and tell a relay what it got wrong; all fixtures so far are synthetic.
- Still open: one `-Catalogue` owner session on a test copy (OWNER-TODO Relay153 steps), N21 run 3, escritorio/estudio/biblioteca class, Uniclass licence.

## Relay156 (2026-11-05, cloud)
- No required owner action: P2-07 (drift resolution plan), P5-07 (vivienda unifamiliar typology pack) and P10-07 (add-in install script) are headless and unit-tested in CI.
- Optional 🔒 P10-07 on your PC, only into a scratch folder first: after `git pull` and `pwsh -File scripts/package.ps1 -OutputDirectory .bim/release`, run `pwsh -File scripts/install-addin.ps1 -PackageDirectory .bim/release -AddinsDirectory .bim/addins-test -AssemblyPath <path to your built Bim.Revit.dll>` and check the generated Bim.addin; `-Uninstall -AddinsDirectory .bim/addins-test` removes it. Only use `-RevitUserAddins` when you want it in the real Revit 2025 Addins folder (backs up any existing Bim.addin).
- Optional: the vivienda programme values (bedrooms per 2 persons, bathrooms per 4, min/target areas) are illustrative; tell a relay which to change.
- Still open: one `-Catalogue` owner session on a test copy (OWNER-TODO Relay153 steps), N21 run 3, escritorio/estudio/biblioteca class, Uniclass licence.

## Relay157 (2026-11-05, cloud)
- No new decision needed. New commands compiled + unit-tested only; add them to the next owner-attended session on a test copy (after `git pull`, BIM-Agentic-Test*.rvt only, Load Once via `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue`):
- [ ] 🔒 P1-09 element.move / element.copy: move a free wall 1 m east (`revit_element_move {element_uids:[W], vector_mm:[1000,0,0]}` → both curve ends +1000 x); copy a column up 3000 mm (copies[0] maps source→new id); copy a wall with a door 4 m north (door in also_created); move a wall together with its own door (door moves once); move a floor 500 mm (readback location kind "profile"); same operation_id again → replayed; pinned wall → element_pinned; a tag → element_view_specific; zero vector → length_invalid before the pipe; a batch of move+copy then one Ctrl+Z undoes both.
- [ ] 🔒 P9-09 direct_shape.create: `{category: site, shape: {kind: extrusion, level: <Level 1>, outline: [[0,0],[1200,0],[1200,800],[0,800]], height_mm: 900}, name: "boulder 1", material: <from query.materials>}` → bbox (0,0,L)-(1200,800,L+900), volume ≈ 864000000 mm³; box `{category: planting, shape: {kind: box, min: [2000,0,0], max: [2600,600,700]}}`; try generic_model / entourage / topography and note which return args_invalid at args.category; same operation_id → replay; bow-tie outline → boundary_self_intersecting before the pipe.
- Still open: ONE -Catalogue run + save_copy / roof.create_extrusion steps (Relay153), optional install-addin scratch try (Relay156), escritorio/estudio/biblioteca class, Uniclass licence, N21 run 3.

## Relay159 (2026-11-05, cloud)
- No new Revit step (P4-06, P6-09, P7-07 are headless, unit-tested in CI). Still open: the Relay153/Relay157 test-copy -Catalogue smoke steps, N21 run 3, escritorio/estudio/biblioteca class, Uniclass licence.
- [ ] Housekeeping: delete the throwaway branch `relay159-P6-09-baseline` on GitHub (a digest probe; the cloud relay was not allowed to delete branches): `git push origin --delete relay159-P6-09-baseline`.
- FYI: P4-06 dimension chains assume BIM-IR walls are realized unflipped in Revit (exterior face left of start→end); the first real -Catalogue/doc run will confirm or refute the chosen wall face.

## Relay160 (2026-11-05, cloud)
- No new Revit step (P2-08, P5-08, P10-09 are headless, unit-tested in CI). Still open: the Relay153/Relay157 test-copy -Catalogue smoke steps, N21 run 3, escritorio/estudio/biblioteca class, Uniclass licence, delete branch relay159-P6-09-baseline.
- FYI: main now has a root `.gitattributes` with `skills/** -text` (skill pack hashes for the new skills.lock.json must match on Windows and Linux). After `git pull` on Windows, if `git status` shows files under skills/ as modified (line endings only), run `git checkout -- skills` to restore the LF bytes.

## Relay161 (2026-11-05, cloud)
- [ ] 🔒 P1-10 element.rotate / element.mirror (compiled + unit-tested; never run in Revit): add to the next owner session on a BIM-Agentic-Test* copy (never production): `git pull` (main 875a483), then `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once) and, in that session, rotate a wall 90° about its start, rotate a door-hosting wall with its door, mirror a wall keep_original true and false, mirror a door/column (Mirrored flag must toggle). Expected: readback passes or rolls back with a typed code; report any `deleted` in mirror replies. P1-11 will script these steps.
- [ ] Delete stray remote branch `relay161-P8-08-probe` (cloud delete refused by proxy 403): `git push origin --delete relay161-P8-08-probe`.
- No new decision needed.

## Relay162 (2026-11-05, cloud)
- No new Revit step (P4-07, P6-08, P7-08 are headless, unit-tested in CI). `git pull` (main 8a8189b). Still open: the Relay153/157/161 test-copy -Catalogue smoke steps, N21 run 3, escritorio/estudio/biblioteca class, Uniclass licence, delete stray branches relay159-P6-09-baseline and relay161-P8-08-probe.
- No new decision needed.

## Relay164 (2026-11-05, cloud)
- No new Revit step (all headless). Note after `git pull`: `skills-lock update <ids>` now keeps pins it is not told about; dropping a pin is the explicit `skills-lock unpin`. New `scripts/package-archive.ps1` (zip + SHA256SUMS, `-Extract` before `install-addin.ps1 -PackageDirectory`). Still open: the relay162 list in STATUS.md.

## Relay166 (2026-11-05, cloud)
- [ ] 🔒 The single owner run now has 103 steps: after `git pull`, `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once). New groups after diario: formas (direct_shape box/site extrusion/bow-tie refusal), extrusion (barrel roofs on axis, reversed and diagonal planes; closed-profile refusal), transformar (move/replay/copy/rotate/mirror + refusals), copia (save_copy into the run folder with sha256 check, target_exists, outside-root refusal); modificar then runs on the saved copy. At the end Revit has the copy open: answer **No** to the save prompt so it keeps the recorded sha256. This run replaces the separate save_copy / roof.create_extrusion / move-copy / direct_shape / rotate-mirror items from relays 153, 157 and 161.
- Still open: escritorio/estudio/biblioteca class; Uniclass licence; N21 run 3; delete stray branches relay159-P6-09-baseline and relay161-P8-08-probe.

## Relay168 (2026-11-09, cloud)
- No new Revit step (P4-08, P6-11, P7-10 are headless, unit-tested in CI). `git pull` (main 1486c8a). New CLI verb `doc-update` (dry plan of documentation updates, needs `--bindings`).
- Delete stray branch relay168-P6-11-baseline too (the cloud proxy refuses branch deletes): `git push origin --delete relay168-P6-11-baseline relay159-P6-09-baseline relay161-P8-08-probe`.
- Still open: the relay166 -Catalogue run (103 steps, answer No at the save prompt); escritorio/estudio/biblioteca class; Uniclass licence; N21 run 3.

## Relay169 (2026-11-09, cloud)
- No new owner action (P2-10 drift-select CLI/MCP, P5-10 lock-checked jurisdictions, P10-10 install-addin -Archive are headless and unit-tested in CI; main 308c756).
- Optional, when convenient: try `pwsh -NoProfile -File scripts/install-addin.ps1 -Archive <release.zip> -AssemblyPath <Bim.Revit.dll> -RevitUserAddins` on your machine after `git pull` (Windows staging uses a protected ACL).
- Still open: 🔒 ONE `-Catalogue` run (103 steps), N21 run 3, escritorio/estudio/biblioteca class, Uniclass licence, delete stray branches relay159-P6-09-baseline, relay161-P8-08-probe, relay168-P6-11-baseline.

## Relay171 (2026-11-10, cloud)
- `git pull` (main 89b29cd). New: CLI `catalogue-report --run .bim/native-runs/<run>` — after your next `-Catalogue` run, it summarises the result (per-group counts, failing steps requested vs observed, copy sha256). New Revit command `document.save_as` (compiled only): a test copy may only Save As into .bim/native-runs; an owner project into an enabled root, never overwriting.
- [ ] 🔒 Optional, with Revit: `document.save_as` has never run in Revit. It will be added to the -Catalogue copia group by a later relay; until then nothing to do. After the next `-Catalogue` run, `dotnet run --project interfaces/cli -- catalogue-report --run .bim/native-runs/<run-guid>` and paste the output in chat if anything failed.
- Still open: 🔒 ONE `-Catalogue` run (103 steps, answer No at the save prompt), N21 run 3, escritorio/estudio/biblioteca class, Uniclass licence, delete stray branches (`git push origin --delete relay168-P6-11-baseline relay159-P6-09-baseline relay161-P8-08-probe`).

## Relay174 (2026-11-10, cloud)
- [ ] `git pull` (main is now 4854d3e).
- [ ] 🔒 The single -Catalogue run now has 104 steps: consultas gains read-only `q-walls-next` (follows the query.elements pagination cursor from q-walls-limit). Same command as before: `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once; answer No at Revit's save prompt), then `catalogue-report --run .bim/native-runs/<run>`.
- No new decision needed. New code this run (apply-edits CLI, two-pass documentation dependents) is headless only.

## Relay176 (2026-11-10, cloud)
- [ ] Decide ADR0010 (docs/architecture/adr/0010-drift-adopt-provenance.md, status proposed): how adopted Revit edits are recorded in the provenance ledger. Recommended A (new `drift_adopt` ledger kind; existing records unchanged). Reply "ADR0010 A" (or B/C/defer) in chat or here. Unblocks P2-11; P2-12 (commit without provenance) proceeds meanwhile.
- [ ] `git pull` (main is now 58bec24: new CLI verbs `cad-plan-brief` and `generate-prototypes`, typology → prototypes).
- Still open: 🔒 one `-Catalogue` run + catalogue-report; P9-03 ADR; N21 run 3.

## Relay178 (2026-11-10, cloud)
- [ ] Decide ADR0011 (docs/architecture/adr/0011-guarded-free-path.md, status proposed): design of the "vía libre" you approved on 2026-10-30 — Claude writes Revit API C#, the add-in compiles it with Roslyn (MIT) against an allowlist of API symbols (no files/network/processes/reflection/save/close), runs it only on test copies inside a transaction group that is rolled back by default, returns a change report, and commits only with a confirm token from a previous identical dry run; 30 s limit; every run in the audit log. Recommended A. Reply "ADR0011 A" (or B/C/defer) in chat. Unblocks P9-03.
- [ ] `git pull` (main is now fae94cb: new CLI verb `audit-verify` with head anchor; `revit-command envelope.json pipe --all` pages query.elements to the end; IntentEdits).
- Still open: ADR0010; 🔒 one `-Catalogue` run + catalogue-report; N21 run 3.

## Relay181 (2026-11-10, cloud)
- [ ] `git pull` (main f4662dc).
- [ ] 🔒 P1-14 one -Catalogue run (now includes 5 document.save_as steps; copia 10/10, total 109): `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once), then `catalogue-report --run <run folder>`. Revit ends with the test copy's `-guardado.rvt` open; close it without touching production.
- [ ] Optional, so c-as-outside is not reported blocked: add one owner project folder outside `.bim/native-runs` to `.bim/revit-enabled-roots.txt` (e.g. `C:\Users\ezead\OneDrive\Documentos\ARQ.ARG`). The step only targets a non-existent subfolder and is refused before the pipe; nothing is written there.
- [ ] Decide ADR0010 (P2-11) and ADR0011 (P9-03), recommended A in both.
- Optional cleanup: remote branch `relay181-P4-10b` (duplicate of relay181-P4-10) can be deleted; the cloud relay got HTTP 403 on branch deletion.

## Relay183 (2026-11-10, cloud)
- Merged to main 09f4b65 (CI 42896620605 green): P5-13 composed pack rules for the typology planner, P6-12 `cad-plan-brief --site-width/--site-depth/--name`, P7-11 `plan-layouts` CLI verb. Nothing needs Revit.
- [ ] Confirm P5-13 semantics: only error-severity pack rules (area/side minimums) constrain the typology planner; warning rules (e.g. bim.typology.dwelling bedroom-min-area) are ignored by the planner. Reply "P5-13 OK" or say which warnings should bind.
- Still open: ADR0010 (P2-11), ADR0011 (P9-03), recommended A in both; 🔒 one `-Catalogue` run + catalogue-report; N21 run 3.

## Relay184 (2026-11-10, cloud)
- [ ] 🔒 `git pull` (main 924c8f4), then ONE `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once): now 129 steps; the documentacion group adds 20 doc-up-* steps (P4-11) that move a test wall and delete/re-create only its own stale section, tag and dimension on the test copy. If doc-up-section-baseline or doc-up-probe-section fails, send the run record — it tells us what Revit lists as a section's dependents.
- [ ] Decide: P4-11 accepts up to 2 untracked dependents of the freshly made test section (its plan marker). OK as is, or require an OST_Viewers category check?
- [ ] Delete stray remote branch `relay184-P10-12-red` (test-only red evidence; the cloud could not delete it): `git push origin --delete relay184-P10-12-red`. Same for `relay181-P4-10b`.
- Still open: ADR0010 (P2-11) and ADR0011 (P9-03), recommended option A; N21 run 3.

## Relay185 (2026-11-11, cloud)
- No new owner action. `git pull` (main is now f2a6091): the intermittent Linux CI failure in `revit-command --all` (fake pipe) is fixed; new CLI verb `mirror-drift-adopt`. Still open: ADR0010/ADR0011 decisions, one 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` run (Load Once), N21 `... -Runs 1`, delete stray branches relay184-P10-12-red and relay181-P4-10b.

## Relay186 (2026-11-11, cloud)
- No new owner action. `git pull` (main is now 0fb0429): new CLI verb `apply-intent`, `plan-layouts --pack <id>` (e.g. ar.caba.codigo-edificacion), TypologyPipeline in core. Still open: ADR0010/ADR0011 decisions, one 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` run (Load Once), N21 `... -Runs 1`, delete stray branches relay184-P10-12-red and relay181-P4-10b.

## Relay187 (2026-11-11, cloud)
- No new required owner action. `git pull` (main is now 4bb0e6e): new `doc-update ... --probe-dependents <pipe> --execute --expected-document <plan-sha256>` (runs a documentation update plan once over the pipe; test copies only), client `pipe_read_timeout` (a stalled add-in reply now ends after 30 min with "outcome unknown" instead of hanging; the -Catalogue run stops on it), and `sbom.json` in release packages.
- [ ] Optional: declare a licence for the repository (e.g. add a LICENSE file); until then first-party Bim.* assemblies show NOASSERTION in sbom.json.
- Still open: ADR0010 (P2-11) / ADR0011 (P9-03) decisions (recommended A); one 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` run (Load Once) then catalogue-report; N21 `... -Runs 1`; delete stray branches relay184-P10-12-red and relay181-P4-10b.

## Relay188 (2026-11-11, cloud)
- No new required owner action. `git pull` (main is now d062a06): MCP `revit_query_elements` accepts `all: true` (pages the whole listing; 32 MiB / 30 min caps), `cad-plan-brief ... --brief-only` writes a brief that `plan-layouts` reads directly, and a new end-to-end drift-loop test (needs pwsh; verify.ps1 passes its own path via BIM_PWSH).
- Still open: ADR0010 (P2-11) / ADR0011 (P9-03) decisions (recommended A); one 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` run (Load Once) then catalogue-report; N21 `... -Runs 1`; optional repo licence; delete stray branches relay184-P10-12-red and relay181-P4-10b.

## Relay190 (2026-11-11, cloud)
- No new required owner action. `git pull` (main is now 89fa0dd): release packages now ship skills/ so `generate-prototypes` works from an extracted package; new read-only `diff-intent --project p --intent i` (previews what apply-intent would commit); TypologyPipeline can plan with the composed pack rules (opt-in, library only).
- Still open: ADR0010 (P2-11) / ADR0011 (P9-03) decisions (recommended A); one 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` run (Load Once) then catalogue-report; N21 `... -Runs 1`; optional repo licence; delete stray branches relay184-P10-12-red and relay181-P4-10b.

## Relay191 (2026-11-11, cloud)
- No new owner action. Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03); 🔒 one `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once) then catalogue-report; 🔒 N21 `... -Runs 1`; `git pull` (main 06fd2a6). Optional: a repository licence (first-party sbom lines stay NOASSERTION until then).

## Relay192 (2026-11-11, cloud)
- No new owner action. Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03); 🔒 one `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once) then catalogue-report; 🔒 N21 `... -Runs 1`; `git pull` (main b74af57). Optional: a repository licence. New and optional: `revit-command … --read-timeout-seconds n` / `Bim.Mcp.dll --read-timeout-seconds n` exist if a long Revit step needs more or less than the 1800 s default. Note: the push CI run 43095718636 for relay192-integration stayed queued with no jobs (GitHub side); a workflow_dispatch run on the same head went green.

## Relay193 (2026-11-12, cloud)
- No new owner action. `git pull` (main c539c6e): new `generate-typology request.json output.json` (house typology alternatives from a pack, proposal only); apply-intent/diff-intent share one plan helper (bytes unchanged); TypologyPipeline.RunComposed (library). Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03); 🔒 one `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once) then catalogue-report; 🔒 N21 `... -Runs 1`. Optional: a repository licence; delete stray branches relay184-P10-12-red and relay181-P4-10b.

## Relay194 (2026-11-12, cloud)
- No new owner action. main is 076e571 (`git pull`). Still open: ADR0010 / ADR0011 decisions, 🔒 one `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` run (Load Once), 🔒 N21 `... -Runs 1`.

## Relay195 (2026-11-12, cloud)
- No new owner action. main is a4a4448 (`git pull`). Still open: ADR0010 / ADR0011 decisions, 🔒 one `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` run (Load Once), 🔒 N21 `... -Runs 1`.

## Relay197 (2026-11-12, cloud)
- No new owner action. main is da82863 (`git pull`): new MCP tool diff_intent (read-only), generate-typology skills/precedence, plan-layouts --pack works from the release package. Still open: ADR0010 / ADR0011 decisions, 🔒 one `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` run (Load Once), 🔒 N21 `... -Runs 1`.

## Relay198 (2026-11-12, cloud)
- No new owner action. main is a7fc6d9 (`git pull`). The 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` run now also drives `doc-update --execute` in its documentation group (new optional `-DocUpdateTimeoutSeconds`, default 3600); on a test copy whose template already has sheets A101/A900, "Level 1 Plan" or Door/Room Schedule, that step may fail (P4-17 will check first). New: `mirror-drift-adopt store selection.json --preview`; package-verify refuses disguised native binaries. Still open: ADR0010 / ADR0011 decisions, 🔒 N21 `... -Runs 1`.

## Relay199 (2026-11-12, cloud)
- No new owner action. main is 1def804 (`git pull`): revit-command and the MCP server now share one option grammar (same refusal bytes); fake add-in journal diff matches production; PDF Flate/Form XObject twin pinned. Still open: ADR0010 / ADR0011 decisions, 🔒 one `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` run (Load Once), 🔒 N21 `... -Runs 1`.

## Relay200 (2026-11-12, cloud)
- No new owner action. `git pull` (main is now 7307c51). Still open: ADR0010 / ADR0011 decisions; 🔒 one `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` run (Load Once); 🔒 N21 `... -Runs 1`.
- FYI: the new MCP tool generate_typology is available after `pwsh -NoProfile -File scripts/install-mcp.ps1 -Build` (repository checkout; the packaged mcp/ server cannot find skill packs yet → P5-18).

## Relay201 (2026-11-13, cloud)
- No new owner action. `git pull` (main is now e8a5e98). The 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` run (Load Once) now also has an offline step doc-up-elements that builds the realized map with `doc-realized` from the run's own record (folder NN-doc-up-elements.doc-realized/ in the run folder). package-verify now refuses FIFOs/sockets/devices and types unreadable files. Still open: ADR0010 / ADR0011 decisions; 🔒 N21 `... -Runs 1`.

## Relay203 (2026-11-13, cloud)
- No new owner action. `git pull` (main is now e2a43dc). FYI: PDF room labels in fonts with /Differences encodings (e.g. Baño without ToUnicode) now decode; MCP all:true deadline shares the CLI rule (bytes unchanged). Still open: ADR0010 / ADR0011 decisions; 🔒 one `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` run (Load Once); 🔒 N21 `... -Runs 1`.

## Relay204 (2026-11-13, cloud)
- No new owner action. `git pull` (main b1240e0). macOS packaging now works (scripts/package.ps1 on a Mac no longer fails with sbom_unattributed). Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03), recommended A; 🔒 one `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` run (Load Once) then catalogue-report; 🔒 N21 `... -Runs 1`.

## Relay205/206 (2026-11-13, cloud)
- No new owner action. `git pull` (main 6991358). The 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` run (Load Once, test copy only) now lists existing views/sheets/schedules read-only before the documentation update and refuses it typed (doc_update_name_collision) if "Level 1 Plan", A101/A900 or the door/room schedule names already exist. If that step fails for every run with "View Name" missing, tell the relay (real OST_Views rows may lack that parameter). Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03), recommended A; then catalogue-report; 🔒 N21 `... -Runs 1`.

## Relay207 (2026-11-13, cloud)
- No new owner action. `git pull` (main 75e54b6). FYI: the packaged MCP server (mcp/ in a release package) now finds skill packs for generate_typology. Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03), recommended A; 🔒 one `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` run (Load Once, test copy only) then catalogue-report; 🔒 N21 `... -Runs 1`.

## Relay208 (2026-11-13, cloud)
- No new owner action. `git pull` (main 0b9240c). FYI: after your 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` run (Load Once, test copy only), `catalogue-report --run .bim/native-runs/<run>` now also shows a `realized` block for the doc-up-elements step (entry count + sha256, trusted only if the folder files agree with the step reply). Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03), recommended A; 🔒 N21 `... -Runs 1`.

## Relay209/210 (2026-11-16, cloud)
- No new owner action. `git pull` (main 612169a). FYI: after your 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` run (Load Once, test copy only), catalogue-run<N>.json now records `save_as_path` and `save_as_sha256` of the -guardado.rvt file; new CLI verb `bim bcf-export issues.json out.bcfzip`. Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03), recommended A; then catalogue-report; 🔒 N21 `... -Runs 1`.

## Relay211 (2026-11-16, cloud)
- No new owner action. Still open: 🔒 ADR0010 (P2-11) and ADR0011 (P9-03) decisions; 🔒 one `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` run (Load Once) then catalogue-report; 🔒 N21 run 3 (`... -Runs 1`); `git pull` (main is now de7a967).

## Relay212/213 (2026-11-16, cloud)
- No new owner action. `git pull` (main ea11bc6). FYI: new read-only CLI verb `bim jurisdiction-resolve --code ar.caba` (or `--country ar --municipality caba`, optional `--lock skills.lock.json`); catalogue-report now flags a doc-realized step whose recorded request names another folder (request_mismatch). Still open: 🔒 ADR0010 (P2-11) and ADR0011 (P9-03) decisions, recommended A; 🔒 one `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` run (Load Once, test copy only) then catalogue-report; 🔒 N21 run 3 (`... -Runs 1`).

## Relay214 (2026-11-17, cloud)
- No new owner action. `git pull` (main 3fe3326). FYI: catalogue-report now adds a `save_as` member (re-hash of the `-guardado.rvt` against the recorded sha256) — your next 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` run (Load Once) then `catalogue-report --run <dir>` will exercise it. Still open: 🔒 ADR0010 (P2-11) and ADR0011 (P9-03); 🔒 N21 run 3 (`... -Runs 1`).

## Relay215 (2026-11-17, cloud)
- No new owner action. `git pull` (main 8b4caaf). FYI: `cad-brief` accepts `--include-block-regions` (rooms drawn inside PDF forms / DXF blocks); packaging refuses dangling links in staging with `package_dangling_link`. Still open: 🔒 ADR0010 (P2-11) and ADR0011 (P9-03); 🔒 one `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` run (Load Once) then `catalogue-report --run <dir>`; 🔒 N21 run 3.

## Relay216 (2026-11-17, cloud)
- No new owner action. New read-only MCP tool doc_update (needs `git pull` + `pwsh -NoProfile -File scripts/install-mcp.ps1 -Build` and a Claude Desktop restart to appear). Still open: ADR0010/ADR0011 decisions; 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once) then catalogue-report; 🔒 N21 `... -Runs 1`.

## Relay217 (2026-11-17, cloud)
- No new owner action. Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03); 🔒 `git pull` then `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once) and catalogue-report; 🔒 N21 `... -Runs 1`. New headless commands (nothing to run): MCP plan_layouts, CLI skill-list.

## Relay219 (2026-11-17, cloud)
- No new owner action. Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03); 🔒 `git pull` then `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once) and catalogue-report; 🔒 N21 `... -Runs 1`. Changes this relay are test seams, refusal edges and test hardening (nothing to install or run).

## Relay220 (2026-11-17, cloud)
- No new owner action. Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03); 🔒 `git pull` (main 731d255) then `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once); 🔒 N21 `... -Runs 1`.

## Relay221 (2026-11-17, cloud)
- No new owner action. Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03); 🔒 one `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` run (Load Once) then catalogue-report; 🔒 N21 `... -Runs 1`; `git pull` (main c633488).

## Relay223 (2026-11-17, cloud)
- No new owner action. Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03); 🔒 one `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` run (Load Once) then catalogue-report; 🔒 N21 `... -Runs 1`; `git pull` (main 699f99e).

## Relay225 (2026-11-18, cloud)
- No new owner action. `git pull` (main 3b5d0d5). Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03); 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once) then catalogue-report; 🔒 N21 `... -Runs 1`.

## Relay226 (2026-11-18, cloud)
- No new owner action. `git pull` (main af6bc79). New: after the -Catalogue run, `catalogue-report --run .bim/native-runs/<run> --fail-on-failures` exits 2 on failed steps or copy/save_as drift (a -CatalogueV1Only run always exits 2 — tell a relay if v1-only should pass). Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03); 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once) then catalogue-report; 🔒 N21 `... -Runs 1`.

## Relay229 (2026-11-18, cloud)
- No new owner action. Optional: `git pull` (main is now 2b10897). Still open: ADR0010/ADR0011 decisions, 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once), 🔒 N21 `... -Runs 1`.

## Relay232 (2026-11-18, cloud)
- No new owner action. Optional: `git pull` (main is now 5e9139d). Still open: ADR0010/ADR0011 decisions, 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once), 🔒 N21 `... -Runs 1`.

## Relay233 (2026-11-18, cloud)
- No new owner action. Optional: `git pull` (main is now 2328193). Still open: ADR0010/ADR0011 decisions, 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once), 🔒 N21 `... -Runs 1`.

## Relay236 (2026-11-18, cloud)
- No new owner action. Still open: ADR0010 / ADR0011 decisions; 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once); 🔒 N21 `... -Runs 1`; `git pull` (main aaa8135).

## Relay238 (2026-11-19, cloud)
- No new owner action. Still open: ADR0010 / ADR0011 decisions; 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once); 🔒 N21 `... -Runs 1`; `git pull` (main 343194a). FYI: P2-31 closed with a recorded deviation (client-still-writing not observable server-side; follow-up P2-32).

## Relay239 (2026-11-19, cloud)
- No new owner action. Still open: ADR0010 / ADR0011 decisions; 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once); 🔒 N21 `... -Runs 1`; `git pull` (main d1dcd98).

## Relay240 (2026-11-19, cloud)
- No new owner action. Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03/C05); 🔒 `git pull` (main ad27b14) then `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once) and 🔒 N21 `... -Runs 1`.

## Relay241 (2026-11-19, cloud)
- No new owner action. Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03/C05); 🔒 `git pull` (main 895c6bc) then `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once) and 🔒 N21 `... -Runs 1`. FYI: P2-32 closed P2-31's deviation on Windows (the client was still writing at the break).

## Relay242 (2026-11-19, cloud)
- No new owner action. Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03/C05); 🔒 `git pull` (main 4422b56) then `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once) and 🔒 N21 `... -Runs 1`. FYI: new read-only MCP tool jurisdiction_resolve (reinstall MCP with `scripts/install-mcp.ps1 -Build` when convenient to get it in Claude Desktop).

## Relay243 (2026-11-19, cloud)
- No new owner action. Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03); 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once) then catalogue-report; 🔒 N21 `... -Runs 1`; `git pull` (main b3a8986). New MCP tool skill_list appears after restarting Claude Desktop if the MCP server is registered.

## Relay244 (2026-11-19, cloud)
- [ ] Delete stray probe branch `relay244-P4-27-red` (red evidence only; the cloud proxy refused the delete): `git push origin --delete relay244-P4-27-red`.
- Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03); 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once) then catalogue-report; 🔒 N21 `... -Runs 1`; `git pull` (main ee952a3). No MCP tool list change (the MCP binary no longer contains any glTF writer).

## Relay245 (2026-11-20, cloud)
- No new owner action. Still pending: ADR0010 (P2-11) and ADR0011 (P9-03); ONE -Catalogue run then catalogue-report; N21 run 3; delete branch relay244-P4-27-red; git pull (main = c7f4ebe).
- Optional contract question (no action needed): under a deleted working directory a relative CLI input path reports input_io_error, not input_not_found/input_path_invalid (pinned as measured in P10-30). Say if you want it changed.

## Relay246 (2026-11-20, cloud)
- No new owner action. Still pending: ADR0010 (P2-11) and ADR0011 (P9-03); ONE -Catalogue run then catalogue-report; N21 run 3; delete branch relay244-P4-27-red; git pull (main = 5b2768b).

## Relay247 (2026-11-20, cloud)
- Nothing new requires you. Still open: decide ADR0011 (P9-03) and ADR0010 (P2-11) (recommended A); ONE -Catalogue run then catalogue-report; N21 run 3; delete branch relay244-P4-27-red; `git pull` in your checkout (main = 87b2b9d). P4-29 (next relay) will drop mcp/Bim.Gltf.dll from the package layout — no action needed unless you rely on that file next to the MCP server.

## Relay248 (2026-11-20, cloud)
- Nothing new requires you. Still open: decide ADR0011 (P9-03) and ADR0010 (P2-11) (recommended A); ONE -Catalogue run then catalogue-report; N21 run 3; delete branch relay244-P4-27-red; `git pull` in your checkout (main = 4d0e588).
- Behaviour change to know about (no action): MCP tools now refuse a call that repeats an argument name with -32602 "invalid_params: repeated argument <name>" (before, the last value silently won).

## Relay249 (2026-11-20, cloud)
- Nothing new requires you. Still open: decide ADR0011 (P9-03) and ADR0010 (P2-11) (recommended A); ONE -Catalogue run then catalogue-report; N21 run 3; delete branch relay244-P4-27-red; `git pull` in your checkout (main = 8b26452).

## Relay250 (2026-11-20, cloud)
- Nothing new requires you. Still open: decide ADR0011 (P9-03) and ADR0010 (P2-11) (recommended A); ONE -Catalogue run then catalogue-report; N21 run 3; delete branch relay244-P4-27-red; `git pull` in your checkout (main = 440b635).

## Relay251 (2026-11-20)
- Nothing new requires you. Still open: decide ADR0011 (P9-03) and ADR0010 (P2-11) (recommended A); ONE -Catalogue run then catalogue-report; N21 run 3; delete branch relay244-P4-27-red; `git pull` in your checkout (main = 7822c1b).

## Relay252 (2026-11-20, cloud)
- No new owner action. Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03/C05); 🔒 `git pull` then `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once); 🔒 N21 `... -Runs 1`.

## Relay253 (2026-11-20, cloud)
- No new owner action. Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03/C05); 🔒 `git pull` then `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once); 🔒 N21 `... -Runs 1`.

## Relay254 (2026-11-20, cloud)
- No new owner action. Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03/C05); 🔒 `git pull` then `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once); 🔒 N21 `... -Runs 1`. Upcoming (P6-34): a written proposal on whether CAD briefs should surface dropped tilted inserts (opt-in flag); it will need your decision, nothing to do yet.

## Relay255 (2026-11-21, cloud)
- No new owner action. Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03/C05); 🔒 `git pull` (main = 390731b) then `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once); 🔒 N21 `... -Runs 1`. Upcoming (P6-34): proposal on surfacing dropped tilted inserts in CAD briefs (decision later).

## Relay256 (2026-11-21, cloud)
- No new owner action. Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03/C05); 🔒 `git pull` (main = 5258a3a) then `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once); 🔒 N21 `... -Runs 1`.

## Relay257 (2026-11-21, cloud)
- [ ] `git pull` (main is now defdcdc).
- [ ] Optional decision (P6-35): a PDF form whose /Matrix × page matrix overflows now runs under the outer matrix with an operand-error warning. Alternative: skip the form's content entirely. Say "keep" (default) or "skip" in OWNER.md.
- Still open: ADR0010 (P2-11), ADR0011 (P9-03), 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once), 🔒 N21 `... -Runs 1`.

## Relay258 (2026-11-21, cloud)
- Nothing new for you: P1-39, P5-33, P7-35 merged (main a794700, CI green). Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03); optional P6-35 skip-the-form choice; ONE `scripts/owner-native-session.ps1 -Catalogue` run then catalogue-report; N21 run 3; delete branch relay244-P4-27-red; `git pull` on Windows.

## Relay260 (2026-11-21, cloud)
- Nothing new for you: P2-38, P3-29, P4-32 merged (main c38431d, CI green; relay259 stopped mid-run, relay260 took over its stale lock and finished its branches). Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03); optional P6-35 skip-the-form choice; ONE `scripts/owner-native-session.ps1 -Catalogue` run then catalogue-report; N21 run 3; delete branch relay244-P4-27-red; `git pull` on Windows.

## Relay261 (2026-11-21, cloud)
- P3-32, P10-35, P6-34 merged (main d537bd4, CI green). New optional decision (P6-34): the cad-brief does not list reader warnings for dropped tilted inserts. Proposed opt-in BriefExtractOptions.IncludeReaderWarnings + `--include-reader-warnings` (default off, existing bytes unchanged) is written up in docs/contracts/module-contracts.md (cad-brief section). Say "implement" or "leave" in OWNER.md.
- Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03); optional P6-35 skip-the-form choice; ONE `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` run then catalogue-report; N21 run 3; delete branch relay244-P4-27-red; `git pull`.

## Relay262 (2026-11-21, cloud)
- P10-36, P6-35, P7-36 merged (main 8b5fb43, CI 44907345368 green). The P6-35 skip-the-form option is now written up in docs/contracts (cad-brief section); a malformed PDF form /Matrix now warns instead of silently using the identity. If you approve the P6-34 reader-warnings opt-in, it would also carry these PDF warnings into the brief.
- Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03); optional P6-35 "keep"/"skip" and P6-34 reader-warnings opt-in; ONE `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` run then catalogue-report; N21 run 3; delete branch relay244-P4-27-red; `git pull`.

## Relay263 (2026-11-21, cloud)
- P1-40, P5-34, P7-37 merged (main 42a0eb3, CI 44921096745 green). No new owner decision. P1-40 changes only the MCP server's in-memory transport wiring when it uses the real pipe (the configured transport was never called there); an owner -Catalogue run would confirm nothing regressed in Revit.
- Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03); optional P6-35 "keep"/"skip" and P6-34 reader-warnings opt-in; ONE `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` run then catalogue-report; N21 run 3; delete branch relay244-P4-27-red; `git pull`.

## Relay264 (2026-11-21)
- [ ] `git pull` (main is now 6ea3c08). No new owner action; ADR0010/ADR0011 decisions and the -Catalogue run remain open (see above).

## Relay265 (2026-11-21)
- [ ] `git pull` (main is now e6cdf02). No new owner action. P6-36 changed DXF explode geometry only under near-±Z (tilted-normal) inserts; exact ±Z drawings are byte-unchanged. ADR0010/ADR0011 decisions and the -Catalogue run remain open (see above).

## Relay267 (2026-11-23, cloud)
- No new required action. `git pull` (main f7f1b8c). Optional decision: P6-37 measured that each `Do` of a form with a malformed /Matrix warns once per invocation; say if you prefer warn-once per form. Still open: ADR0010/ADR0011, 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once), 🔒 N21 `... -Runs 1`.

## Relay268 (2026-11-23, cloud)
- No new required action. `git pull` (main 34dc072). P5-35 changed only stream-failure handling of jurisdiction-resolve and the MCP jurisdiction_resolve tool (success/refusal bytes unchanged). Still open: ADR0010/ADR0011, 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once), 🔒 N21 `... -Runs 1`.

## Relay269 (2026-11-23, cloud)
- No new required action. `git pull` (main 1a6a041). P6-38 changed DXF explode geometry only for LINE/CIRCLE/ARC/TEXT/ATTRIB with a z value inside near-±Z (tilted-normal) inserts, and an INSERT with group 43 = 0 is now refused entity-invalid like 41/42; exact ±Z drawings are byte-unchanged. Still open: ADR0010/ADR0011, 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once), 🔒 N21 `... -Runs 1`.

## Relay270 (2026-11-24, cloud)
- No new owner action. Still open: ADR0010/ADR0011 decisions, 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once), 🔒 N21 `... -Runs 1`, `git pull` (main 85d682d).

## Relay271 (2026-11-24, cloud)
- No new required action. `git pull` (main d1749f9). P6-39 added the public Bim.Cad CadBriefDocument builder (cad-brief output bytes unchanged). Still open: ADR0010/ADR0011 decisions, 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once), 🔒 N21 `... -Runs 1`.

## Relay272 (2026-11-24, cloud)
- No new owner action. Still open: decide ADR0010/ADR0011; 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once) and N21 `... -Runs 1`; `git pull` (main c2f88b1).

## Relay278 (2026-11-24, cloud)
- No new required action. Optional decision: P10-43 recorded that the MCP and CLI generic catch put an unexpected exception message (e.g. `plan` with a missing store → absolute path) into the `code`; making it a typed `*_internal_error` would change CLI/MCP bytes and needs a proposed ADR — say yes/no in OWNER.md. Still open: decide ADR0010/ADR0011; 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once) and N21 `... -Runs 1`; `git pull` (main 7881bfb).

## Relay279 (2026-11-24, cloud)
- No new required action. The optional generic-catch decision (Relay278) now also covers nested lone-surrogate argument values on MCP validate/diff (System.Text.Json message with byte position becomes the `code`, P10-44). Still open: decide ADR0010/ADR0011; 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once) and N21 `... -Runs 1`; `git pull` (main de6b7de).

## Relay280 (2026-11-24, cloud)
- No new required action. `git pull` (main 3509d4b; includes your modelado-3d commits, CI green). Test-only changes (P1-44, P2-43, P5-38). Still open: decide ADR0010/ADR0011; optional typed generic-catch decision (Relay278/279); 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once) and N21 `... -Runs 1`.

## Relay281 (2026-11-25, cloud)
- No new required action. `git pull` (main ba45044e, CI green). Test-only changes (P3-41, P4-37, P6-44). Optional decision: P6-44 found that justified DXF TEXT is placed on its insertion point (group 10) while ezdxf/AutoCAD place it on the alignment point (group 11); fixing it needs a new serialized member in the CAD brief — say if you want it (pinned as a documented limit until then). Still open: decide ADR0010/ADR0011; optional typed generic-catch decision (Relay278/279); 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once) and N21 `... -Runs 1`.

## Relay282 (2026-11-25, cloud)
- No new required action. `git pull` (main 7be2663a, CI green; includes your modelado-3d bridge commits). Test/CI-only changes (P3-42, P10-45, P7-45). Still open: decide ADR0010/ADR0011; optional typed generic-catch decision (Relay278/279) and justified DXF TEXT (Relay281); 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once) and N21 `... -Runs 1`.

## Relay283 (2026-11-25, cloud)
- No new required action. `git pull` (main 7ff2d8fb, CI green). Test-only changes (P10-46, P6-45, P7-46). P10-46 confirmed the nested lone-surrogate error code is the same System.Text.Json message on CLI and MCP (feeds the optional typed generic-catch decision). Still open: decide ADR0010/ADR0011; optional typed generic-catch decision (Relay278/279) and justified DXF TEXT (Relay281); 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once) and N21 `... -Runs 1`.

## Relay284 (2026-11-25, cloud)
- No new required action. Merged P1-45, P2-44, P5-39 (main 65e76ff, CI 45558710699 green 9/9). P5-39 fixed a real defect: the MCP server's 'mcp stdout failed' error line on stderr could split into several lines when the message held line breaks; now always one line. Still open from before: decide ADR0010 (P2-11) and ADR0011 (P9-03), recommended option A; ONE -Catalogue run then catalogue-report; N21 run 3; git pull.

## Relay285 (2026-11-25, cloud)
- No new required action. `git pull` (main 29515018, CI green). Test/CI-only changes (P3-43, P4-38, P6-46); CI now also runs the ezdxf 1.4.2 cross-check of the CAD test constants on every push. Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03), recommended option A; optional typed generic-catch decision (Relay278/279) and justified DXF TEXT (Relay281); 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once) and N21 `... -Runs 1`.

## Relay286 (2026-11-25, cloud)
- No new required action. `git pull` (main 9caa236d, CI 45590940815 green 9/9). Test/CI/docs-only changes (P3-44, P10-47, P7-47). Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03); ONE -Catalogue run then catalogue-report; N21 run 3.

## Relay287 (2026-11-25, cloud)
- No new required action. `git pull` (main 9d04fde4, CI 45607649475 green 9/9). Test-only changes (P10-48, P6-47, P7-48). Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03); ONE -Catalogue run then catalogue-report; N21 run 3.

## Relay288 (2026-11-25, cloud)
- No new required action. `git pull` (main ba42ac41, CI 45629888683 green 9/9). Test-only changes (P1-46, P5-40, P2-45). Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03); ONE -Catalogue run then catalogue-report; N21 run 3.

## Relay289 (2026-11-25, cloud)
- No new required action. `git pull` (main b2312a91, CI 45652664339 green 9/9). Test/CI-only changes (P3-45, P4-39, P6-48). Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03); ONE -Catalogue run then catalogue-report; N21 run 3.

## Relay290 (2026-11-25, cloud)
- No new required action. `git pull` (main ef3514e5, CI 45671314551 green 9/9). Test-only changes (P3-46, P10-49, P7-49). Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03); ONE -Catalogue run then catalogue-report; N21 run 3.

## Relay291 (2026-11-25, cloud)
- No new required action. `git pull` (main a26b5164, CI 45689267572 green 9/9). Test-only changes (P10-50, P6-49, P7-50). Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03); ONE -Catalogue run then catalogue-report; N21 run 3.

## Relay292 (2026-11-25, cloud)
- No new required action. `git pull` (main 36398c0a, CI 45714141805 green 9/9). P1-47 and P2-46 test-only; P5-41 small product change (skill-list internal-error fallback when an exception's Message getter throws; MCP stderr line falls back to exception types) — success/refusal output unchanged. Still open: decide ADR0010 (P2-11) and ADR0011 (P9-03); ONE -Catalogue run then catalogue-report; N21 run 3.

## Relay293 (2026-11-26)
- Nothing new required. main is now f38e42e (P3-47, P4-40, P6-50 merged, CI green). Pending items above (ADR0010, ADR0011, -Catalogue run, N21 run 3, git pull) unchanged.

Relay294 (Claude, cloud scheduled) closed 2026-11-26; LOCK FREE. Merged P3-48, P10-51, P7-51 (all test-only, CI green, main b06a7004). No new owner action required; pending decisions unchanged (ADR0010, ADR0011, -Catalogue run, N21 run 3, git pull).
Relay295 (Claude, cloud scheduled) closed 2026-11-26; LOCK FREE. Merged P10-52, P6-51, P7-52 (all test-only, CI green, main 2ee0a9b3). No new owner action required; pending decisions unchanged (ADR0010, ADR0011, -Catalogue run, N21 run 3, git pull).
Relay296 (Claude, cloud scheduled) closed 2026-11-26; LOCK FREE. Merged P1-48, P5-42, P2-47 (all test-only, CI green, main 96337235). No new owner action required; pending decisions unchanged (ADR0010, ADR0011, -Catalogue run, N21 run 3, git pull).
Relay297 (Claude, cloud scheduled) closed 2026-11-26; LOCK FREE. Merged P3-49, P4-41 (test-only), P6-52 (test/CI-only), CI green, main 0e9110eb. No new owner action required; pending decisions unchanged (ADR0010, ADR0011, -Catalogue run, N21 run 3, git pull).
Relay298 (Claude, cloud scheduled) closed 2026-11-26; LOCK FREE. Merged P3-50, P10-53, P7-53 (test-only), CI green, main 728e1bb6. No new owner action required; pending decisions unchanged (ADR0010, ADR0011, -Catalogue run, N21 run 3, git pull).
Relay299 (Claude, cloud scheduled) closed 2026-11-26; LOCK FREE. Merged P10-54, P6-53, P7-54 (test-only), CI green, main 0708ab20. No new owner action required; pending decisions unchanged (ADR0010, ADR0011, -Catalogue run, N21 run 3, git pull).
Relay300 (Claude, cloud scheduled) closed 2026-11-26; LOCK FREE. Merged P1-49, P5-43, P2-48 (test-only), CI green, main 9754d295. No new owner action required; pending decisions unchanged (ADR0010, ADR0011, -Catalogue run, N21 run 3, git pull).
Relay301 (Claude, cloud scheduled) closed 2026-11-26; LOCK FREE. Merged P3-51, P4-42 (test-only), P6-54 (CI+test), CI green, main 3f8feafd. No new owner action required; pending decisions unchanged (ADR0010, ADR0011, -Catalogue run, N21 run 3, git pull).
Relay302 (Claude, cloud scheduled) closed 2026-11-26; LOCK FREE. Merged P3-52, P10-55, P7-55 (test-only), CI green, main d958b34b. No new owner action required; pending decisions unchanged (ADR0010, ADR0011, -Catalogue run, N21 run 3, git pull).

## Relay303 (2026-11-26, cloud scheduled)
- Relay303 merged P10-56, P6-55, P7-56 (all test-only). No new owner action required; pending items above unchanged (ADR0010, ADR0011, -Catalogue run, N21 run 3, git pull).

Relay304 (cloud, 2026-11-26): merged P1-50, P5-44, P2-49 (test-only). No new owner action required; pending items above unchanged (ADR0010/ADR0011, -Catalogue run, N21 run 3, git pull — main is now 41111f8d).

Relay305 (cloud, 2026-11-27): merged P3-53, P4-43, P6-56 (test-only / CI+test). No new owner action required; pending items above unchanged (ADR0010/ADR0011, -Catalogue run, N21 run 3, git pull — main is now fc0b1f8e).

Relay306 (cloud, 2026-11-27): merged P3-54, P10-57, P7-57 (test-only). No new owner action required; pending items above unchanged (ADR0010/ADR0011, -Catalogue run, N21 run 3, git pull — main is now a7f23242).

## Relay307 (2026-11-27, cloud scheduled)
- Relay307 merged P10-58, P6-57, P7-58 (all test-only). No new owner action required; pending items above unchanged (ADR0010, ADR0011, -Catalogue run, N21 run 3, git pull).

## Relay308 (2026-11-27, cloud scheduled)
- Relay308 merged P1-51, P5-45, P2-50 (all test-only). No new owner action required; pending items above unchanged (ADR0010, ADR0011, -Catalogue run, N21 run 3, git pull — main is now d2c7efb2).

## Relay309 (2026-11-27)
- [ ] No new required action. `git pull` (main is now ad4a5dc2). Pending decisions unchanged: ADR0010 (P2-11) and ADR0011 (P9-03), ONE -Catalogue run (scripts/owner-native-session.ps1), N21 run 3.

Relay310 (Claude, cloud scheduled) closed 2026-11-27; LOCK FREE. Merged P3-56, P10-59, P7-59 (test-only; review approve, 0 blockers). Progress 459/478 (96.0 %). main = 1f505768 (CI 45991019788 green). No new owner action required; pending items above unchanged (ADR0010, ADR0011, -Catalogue run, N21, git pull).

## Relay311 (2026-11-27)

Relay311 (Claude, cloud scheduled) closed 2026-11-27; LOCK FREE. Merged P10-60, P6-59, P7-60 (test-only; review approve, 0 blockers). Progress 462/481 (96.0 %). main = bd5bc425 (CI 46011283295 green). No new owner action required; pending items above unchanged (ADR0010, ADR0011, -Catalogue run, N21, git pull).

## Relay312 (2026-11-27)

Relay312 (Claude, cloud scheduled) closed 2026-11-27; LOCK FREE. Merged P1-52, P5-46, P2-51 (test-only; review approve, 0 blockers). Progress 465/484 (96.1 %). main = 46affdf3 (CI 46029549202 green). No new owner action required; pending items above unchanged (ADR0010, ADR0011, -Catalogue run, N21, git pull).

## Relay313 (2026-11-27)

Relay313 (Claude, cloud scheduled) closed 2026-11-27; LOCK FREE. Merged P3-57, P4-45, P6-60 (test-only / CI+test; review approve, 0 blockers). Progress 468/487 (96.1 %). main = 5e8c3372 (CI 46048251468 green; includes your c798f830 puente commit). No new owner action required; pending items above unchanged (ADR0010, ADR0011, -Catalogue run, N21, git pull).

## Relay315 (2026-11-30)

Relay315 (Claude, cloud scheduled) closed 2026-11-30; LOCK FREE. Merged P3-58, P10-61, P7-61 (test-only; review approve, 0 blockers). Progress 471/491 (95.9 %). main = 57b10466 (CI 46489316680 green; includes your 0ce660b3 puente commit). No new owner action required; pending items above unchanged (ADR0010, ADR0011, -Catalogue run, N21, git pull).

## Relay316 (2026-11-30)

Relay316 (Claude, cloud scheduled) closed 2026-11-30; LOCK FREE. Merged P10-62, P6-61, P7-62 (test-only; review approve, 0 blockers). Progress 474/494 (96.0 %). main = 1818be5f (CI 46516585352 green 9/9). No new owner action required; pending items above unchanged (ADR0010, ADR0011, -Catalogue run, N21, git pull).

## Relay317 (2026-12-01)
- No new required action. main = 5bbb4dab (P1-53, P5-47, P2-52 merged, test-only). Pending owner items unchanged: ADR0010/ADR0011 decisions, -Catalogue run, N21 run 3, `git pull`.

## Relay318 (2026-12-01)
- No new required action. main = 71befbcd (P3-59, P4-46, P6-62 merged, test/CI-only). Pending owner items unchanged: ADR0010/ADR0011 decisions, -Catalogue run, N21 run 3, `git pull`.

## Relay319 (2026-12-01)
- No new required action. main = 4d09bbd1 (P3-60, P10-63, P7-63 merged, test-only). Pending owner items unchanged: ADR0010/ADR0011 decisions, -Catalogue run, N21 run 3, `git pull`.

## Relay320 (2026-12-01)
- No new required action. main = fc37974f (P1-54, P5-48, P2-53 merged, test-only; P5-48 should end the recurring Linux skill-list flake). Pending owner items unchanged: ADR0010/ADR0011 decisions, -Catalogue run, N21 run 3, `git pull`.

## Relay321 (2026-12-01)
- No new required action. main = 7848c700 (P6-63, P4-47, P10-64 merged, test-only). Pending owner items unchanged: ADR0010/ADR0011 decisions, -Catalogue run, N21 run 3, `git pull`.

## Relay322 (2026-12-01)
- No new required action. main = 51c558d8 (P3-61, P7-64, P1-55 merged, test-only). Pending owner items unchanged: ADR0010/ADR0011 decisions, -Catalogue run, N21 run 3, `git pull`.

## Relay323 (2026-12-01, cloud)
- No new owner action. Merged P5-49, P2-54, P10-65 (test-only). Still open: decide ADR0010/ADR0011; 🔒 `git pull` then `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once); 🔒 N21 `... -Runs 1`.

## Relay324 (2026-12-01, cloud)
- No new owner action. Merged P6-64, P4-48, P10-66 (test-only). Still open: decide ADR0010/ADR0011; 🔒 `git pull` then `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once); 🔒 N21 `... -Runs 1`.

## Relay325 (2026-12-01, cloud)
- No new owner action. Still open: decide ADR0011 (P9-03) and ADR0010 (P2-11); 🔒 ONE `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` run (Load Once) then catalogue-report; 🔒 N21 `... -Runs 1`; `git pull` (main is now 98d87e45).

Relay326 (Claude, cloud scheduled) closed; LOCK FREE. Merged P5-50 (plus-free oracle 16 and P5-32 headers, named stderr bound, ChildGone with injected exit reader, PipeProbe notice per OS and flake history), P2-55 (malformed other file skips only the de-DE pin, MacBodyCalls argument parser, early pipe_io_error stated limit), P10-67 (P10-65 green pin). Review approve, 0 blockers.
Progress: 504/524 done (96.2 %; new P5-52, P2-56, P10-69). main = e33faf54 (CI 46759090884 green 9/9, first attempt).
Phases (board tasks done): P1 56/59 (~95 %) · P2 54/56 (~96 %) · P3 62/64 (~97 %) · P4 48/49 (~98 %) · P5 50/52 (~96 %) · P6 64/66 (~97 %) · P7 65/67 (~97 %) · P8 8/9 (~89 %) · P9 8/9 (~89 %) · P10 67/69 (~97 %).
Owner: decide ADR0011 (P9-03) and ADR0010 (P2-11); optional decisions unchanged; ONE -Catalogue run then catalogue-report; N21 run 3; git pull.
Next: P6-65/P6-66, P4-49, P10-68; then P3-63/P3-64, P7-65/P7-67, P1-57/P1-58/P1-59; then P5-51/P5-52, P2-56, P10-69.

## Relay327 (2026-12-02, cloud)
- No new owner action. Merged P6-66, P4-49, P10-68 (test-only). Still open: decide ADR0011 (P9-03) and ADR0010 (P2-11); 🔒 ONE `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` run (Load Once) then catalogue-report; 🔒 N21 `... -Runs 1`; `git pull` (main is now cf3a62d4).
Progress: 507/527 done (96.2 %; new P6-67, P4-50, P10-70). main = cf3a62d4 (CI 46777909231 green 9/9, first attempt).
Phases (board tasks done): P1 56/59 (~95 %) · P2 54/56 (~96 %) · P3 62/64 (~97 %) · P4 49/50 (~98 %) · P5 50/52 (~96 %) · P6 65/67 (~97 %) · P7 65/67 (~97 %) · P8 8/9 (~89 %) · P9 8/9 (~89 %) · P10 68/70 (~97 %).
Next: P3-63/P3-64, P7-65/P7-67, one of P1-57/P1-58/P1-59; then P5-51/P5-52, P2-56, P10-69; then P6-65/P6-67, P4-50, P10-70.

## Relay328 (2026-12-02, cloud)
- No new owner action. Merged P3-63, P7-65, P1-57 (test-only). Still open: decide ADR0011 (P9-03) and ADR0010 (P2-11); 🔒 ONE `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` run (Load Once) then catalogue-report; 🔒 N21 `... -Runs 1`; `git pull` in the Windows checkout (main now ec20bd42).
Progress: 510/530 done (96.2 %; new P3-65, P7-68, P1-60). main = ec20bd42 (CI 46793518846 green 9/9, first attempt).
Phases (board tasks done): P1 57/60 (~95 %) · P2 54/56 (~96 %) · P3 63/65 (~97 %) · P4 49/50 (~98 %) · P5 50/52 (~96 %) · P6 65/67 (~97 %) · P7 66/68 (~97 %) · P8 8/9 (~89 %) · P9 8/9 (~89 %) · P10 68/70 (~97 %).
Next: P5-51/P5-52, P2-56, P10-69; then P6-65/P6-67, P4-50, P10-70; then P3-64/P3-65, P7-67/P7-68, one of P1-58/P1-59/P1-60.

## Relay329 (2026-12-02)
- [ ] Nothing new required. Still pending: ADR0010/ADR0011 decision (recommended A), one -Catalogue Revit run, N21 run 3. Optional: git pull (main is now 6063e2ed).

## Relay330 (2026-12-02)
- [ ] Nothing new required. Still pending: ADR0010/ADR0011 decision (recommended A), one -Catalogue Revit run, N21 run 3. Optional: git pull (main is now 3438e199).

## Relay331 (2026-12-02)
- [ ] Nothing new required. Still pending: ADR0010/ADR0011 decision (recommended A), one -Catalogue Revit run, N21 run 3. Optional: git pull (main is now 8a7eaad8).
Progress: 519/539 done (96.3 %; new P3-66, P7-69, P1-61). main = 8a7eaad8 (CI 46846839933 green 9/9, first attempt).
Phases (board tasks done): P1 58/61 (~95 %) · P2 55/57 (~96 %) · P3 64/66 (~97 %) · P4 50/51 (~98 %) · P5 51/53 (~96 %) · P6 66/68 (~97 %) · P7 67/69 (~97 %) · P8 8/9 (~89 %) · P9 8/9 (~89 %) · P10 70/72 (~97 %).

## Relay332 (2026-12-02)
- [ ] Nothing new required. Still pending: ADR0010/ADR0011 decision (recommended A), one -Catalogue Revit run, N21 run 3. Optional: git pull (main is now b4d5695e).
Progress: 522/542 done (96.3 %; new P5-54, P2-58, P10-73). main = b4d5695e (CI 46867186606 green 9/9 after one macOS capacity rerun).
Phases (board tasks done): P1 58/61 (~95 %) · P2 56/58 (~97 %) · P3 64/66 (~97 %) · P4 50/51 (~98 %) · P5 52/54 (~96 %) · P6 66/68 (~97 %) · P7 67/69 (~97 %) · P8 8/9 (~89 %) · P9 8/9 (~89 %) · P10 71/73 (~97 %).

## Relay333 (2026-12-02)
- [ ] Nothing new required. Still pending: ADR0010/ADR0011 decision (recommended A), one -Catalogue Revit run, N21 run 3. Optional: git pull (main is now abd20493).
Progress: 525/545 done (96.3 %; new P6-69, P4-52, P10-74). main = abd20493 (CI 46902428269 green 9/9 after one macOS capacity rerun).
Phases (board tasks done): P1 58/61 (~95 %) · P2 56/58 (~97 %) · P3 64/66 (~97 %) · P4 51/52 (~98 %) · P5 52/54 (~96 %) · P6 67/69 (~97 %) · P7 67/69 (~97 %) · P8 8/9 (~89 %) · P9 8/9 (~89 %) · P10 72/74 (~97 %).

## Relay334 (2026-12-02)
- [ ] Nothing new required. Still pending: ADR0010/ADR0011 decision (recommended A), one -Catalogue Revit run, N21 run 3. Optional: git pull (main is now 25fd298f).
Progress: 528/548 done (96.4 %; new P3-67, P7-70, P1-62). main = 25fd298f (CI 46932604895 green 9/9, first attempt).
Phases (board tasks done): P1 59/62 (~95 %) · P2 56/58 (~97 %) · P3 65/67 (~97 %) · P4 51/52 (~98 %) · P5 52/54 (~96 %) · P6 67/69 (~97 %) · P7 68/70 (~97 %) · P8 8/9 (~89 %) · P9 8/9 (~89 %) · P10 72/74 (~97 %).

## Relay335 (2026-12-02)
- [ ] Nothing new required. Still pending: ADR0010/ADR0011 decision (recommended A), one -Catalogue Revit run, N21 run 3. Optional: git pull (main is now 09c1ef35).
Progress: 531/551 done (96.4 %; new P5-55, P2-59, P10-75). main = 09c1ef35 (CI 46959387508 green 9/9, first attempt).
Phases (board tasks done): P1 59/62 (~95 %) · P2 57/59 (~97 %) · P3 65/67 (~97 %) · P4 51/52 (~98 %) · P5 53/55 (~96 %) · P6 67/69 (~97 %) · P7 68/70 (~97 %) · P8 8/9 (~89 %) · P9 8/9 (~89 %) · P10 73/75 (~97 %).

## Relay336 (2026-12-02, cloud)
- No new owner action. Merged P6-68, P4-52, P10-74 (test-only). Still open: ADR0010/ADR0011 decisions; 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once); 🔒 N21 `... -Runs 1`.

## Relay337 (2026-12-02/03, cloud)
- [x] P3-67, P7-69, P1-60 merged (main 53db817, CI 46997908839 green). No new owner action required; ADR0010/ADR0011, the -Catalogue run and N21 run 3 remain as listed above.

## Relay338 (2026-12-03T02:27:49Z)
- [x] No new owner action: P5-55, P2-59, P10-75 merged (test-only, CI green). Pending owner items unchanged (ADR0010/ADR0011, -Catalogue run, N21 run 3, Blender).

## Relay339 (2026-12-03T04:24:19Z)
- [x] No new owner action: P6-69, P4-53, P10-76 merged (test-only, CI green; main d61489ce). Pending owner items unchanged (ADR0010/ADR0011, -Catalogue run, N21 run 3, Blender).
Progress: 543/563 done (96.4 %; new P6-71, P4-54, P10-78).
Phases (board tasks done): P1 60/63 · P2 58/60 · P3 66/68 · P4 53/54 · P5 54/56 · P6 69/71 · P7 69/71 · P8 8/9 · P9 8/9 · P10 76/78.

## Relay340 (2026-12-03T06:30:08Z)
- [x] No new owner action: P3-66, P7-71, P1-61 merged (test-only, CI green; main 0b019944). Pending owner items unchanged (ADR0010/ADR0011, -Catalogue run, N21 run 3, Blender).
Progress: 546/566 done (96.5 %; new P3-69, P7-72, P1-64).
Phases (board tasks done): P1 61/64 · P2 58/60 · P3 67/69 · P4 53/54 · P5 54/56 · P6 69/71 · P7 70/72 · P8 8/9 · P9 8/9 · P10 76/78.

## Relay341 (2026-12-03T08:21:00Z)
- [x] No new owner action: P5-56, P2-60, P10-77 merged (test-only, CI green; main a6cfedca). Pending owner items unchanged (ADR0010/ADR0011, -Catalogue run, N21 run 3, Blender).
Progress: 549/569 done (96.5 %; new P5-57, P2-61, P10-79).
Phases (board tasks done): P1 61/64 · P2 59/61 · P3 67/69 · P4 53/54 · P5 55/57 · P6 69/71 · P7 70/72 · P8 8/9 · P9 8/9 · P10 77/79.

## Relay342 (2026-12-03T10:19:17Z)
- [x] No new owner action: P6-70, P4-54, P10-78 merged (test-only, CI green; main 60db0448). Pending owner items unchanged (ADR0010/ADR0011, -Catalogue run, N21 run 3, Blender).
Progress: 552/572 done (96.5 %; new P6-72, P4-55, P10-80).
Phases (board tasks done): P1 61/64 · P2 59/61 · P3 67/69 · P4 54/55 · P5 55/57 · P6 70/72 · P7 70/72 · P8 8/9 · P9 8/9 · P10 78/80.

## Relay343 (2026-12-03T12:22:08Z)
- [x] No new owner action: P3-68, P7-72, P1-62 merged (test-only, CI green; main efc60ef4). Pending owner items unchanged (ADR0010/ADR0011, -Catalogue run, N21 run 3, Blender).
Progress: 555/575 done (96.5 %; new P3-70, P7-73, P1-65).
Phases (board tasks done): P1 62/65 · P2 59/61 · P3 68/70 · P4 54/55 · P5 55/57 · P6 70/72 · P7 71/73 · P8 8/9 · P9 8/9 · P10 78/80.

## Relay344 (2026-12-03T15:10:36Z)
- [x] No new owner action: P5-52, P2-61, P10-79 merged (test-only, CI green; main 77bf1d02). Pending owner items unchanged (ADR0010/ADR0011, -Catalogue run, N21 run 3, Blender).
Progress: 558/578 done (96.5 %; new P5-58, P2-62, P10-81).
Phases (board tasks done): P1 62/65 · P2 60/62 · P3 68/70 · P4 54/55 · P5 56/58 · P6 70/72 · P7 71/73 · P8 8/9 · P9 8/9 · P10 79/81.

## Relay345 (2026-12-03)
- [x] (resuelto por relay346: las 3 ramas se revisaron e integraron en main) Nada que hacer en Revit. Aviso: se alcanzó el límite semanal de uso de la cuenta (se renueva el 2026-12-07 16:00 UTC). Hasta entonces los relays programados probablemente no avancen. Quedaron 3 ramas listas para revisar e integrar (relay345-P6-71, relay345-P4-55, relay345-P10-80); main no cambió.

## Relay346 (2026-12-03)
- Nada que hacer en Revit ni acción nueva. Se integraron en main las 3 ramas pendientes del relay345 (P6-71, P4-55, P10-80) y 3 tareas nuevas (P3-69, P7-73, P1-65), todas solo de pruebas, con CI verde y revisión independiente. main = e41debd3.
Progress: 564/584 done (96.6 %; new P6-73, P4-56, P10-82, P3-71, P7-74, P1-66).
Phases (board tasks done): P1 63/66 · P2 60/62 · P3 69/71 · P4 55/56 · P5 56/58 · P6 71/73 · P7 72/74 · P8 8/9 · P9 8/9 · P10 80/82.
Pendientes del owner sin cambios: ADR0010/ADR0011, una corrida -Catalogue, N21 run 3.

## Relay347 (2026-12-03, cloud)
- No new owner action. P5-57, P2-62, P10-81 merged (test-only). Still open: ADR0010/ADR0011 decisions, 🔒 -Catalogue re-run, 🔒 N21 run 3.

## Relay348 (2026-12-03, cloud)
- No new owner action. P6-72, P4-56, P10-82 merged (main 42de26c5). Still open: ADR0010/ADR0011 decisions, 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once), 🔒 N21 `... -Runs 1`.

## Relay349 (2026-12-04, cloud)
- No new owner action. P3-70, P7-70, P1-63 merged (main e13e42be). Still open: ADR0010/ADR0011 decisions, 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once), 🔒 N21 `... -Runs 1`.

## Relay350 (2026-12-04, cloud)
- Nada que hacer en Revit ni acción nueva. Se integraron en main 3 tareas solo de pruebas (P5-58, P2-63, P10-83), con CI verde y revisión independiente (la revisión encontró un problema en P2-63 y se corrigió antes de integrar). main = 075ecb20. Siguen pendientes tus decisiones sobre ADR0010/ADR0011 y la corrida -Catalogue / N21.

## Relay351 (2026-12-04, cloud)
- No new owner action. P6-73, P4-57, P10-84 merged (test-only, CI green, main f1005592). Still open: ADR0010/ADR0011 decisions, one -Catalogue run, N21 run 3, Phase 8 Blender.

## Relay352 (2026-12-04, cloud)
- No new owner action. P3-71, P7-74, P1-64 merged (test-only, CI green, main bcfed279). Still open: ADR0010/ADR0011 decisions, 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once), 🔒 N21 run 3, Phase 8 Blender.
Progress: 582/602 done (96.7 %; new P3-73, P7-76, P1-68).
Phases (board tasks done): P1 65/68 · P2 62/64 · P3 71/73 · P4 57/58 · P5 58/60 · P6 73/75 · P7 74/76 · P8 8/9 · P9 8/9 · P10 84/86.

## Relay353 (2026-12-04, cloud)
- No new owner action. P5-59, P2-64, P10-85 merged (test-only, CI green, main f2c320a6). Still open: ADR0010/ADR0011 decisions, 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once), 🔒 N21 run 3, Phase 8 Blender.
Progress: 585/605 done (96.7 %; new P5-61, P2-65, P10-87).
Phases (board tasks done): P1 65/68 · P2 63/65 · P3 71/73 · P4 57/58 · P5 59/61 · P6 73/75 · P7 74/76 · P8 8/9 · P9 8/9 · P10 85/87.

## Relay354 (2026-12-04, cloud)
- No new owner action. P6-74, P4-58, P10-86 merged (test-only, CI green, main 081172ce). Still open: ADR0010/ADR0011 decisions, 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once), 🔒 N21 run 3, Phase 8 Blender.
Progress: 588/608 done (96.7 %; new P6-76, P4-59, P10-88).
Phases (board tasks done): P1 65/68 · P2 63/65 · P3 71/73 · P4 58/59 · P5 59/61 · P6 74/76 · P7 74/76 · P8 8/9 · P9 8/9 · P10 86/88.
- Note for the owner: for many relays each merged task has opened one new follow-up of the same kind (tests checking other tests), so the percentage stays at ~96.7 %. The real remaining progress needs your decisions (ADR0010/ADR0011), a Revit session (-Catalogue, N21) or Blender. If you would rather point the relays at something else, write it in OWNER.md.

## Relay355 (2026-12-04, cloud)
- No new owner action. P3-72, P7-75, P1-66 merged (test-only, CI green, main f812bf0a). Still open: ADR0010/ADR0011 decisions, 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once), 🔒 N21 run 3, Phase 8 Blender.
Progress: 591/611 done (96.7 %; new P3-74, P7-77, P1-69).
Phases (board tasks done): P1 66/69 · P2 63/65 · P3 72/74 · P4 58/59 · P5 59/61 · P6 74/76 · P7 75/77 · P8 8/9 · P9 8/9 · P10 86/88.
- The relay354 note still holds: the percentage stays at ~96.7 % because each merged follow-up opens another; real progress needs your ADR0010/ADR0011 decisions, a Revit session or Blender, or a new direction in OWNER.md.

## Relay356 (2026-12-04, cloud)
- No new owner action. P5-60, P2-65, P10-87 merged (test-only, CI green, main 114c49b1). Still open: ADR0010/ADR0011 decisions, 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once), 🔒 N21 run 3, Phase 8 Blender.
Progress: 594/614 done (96.7 %; new P5-62, P2-66, P10-89).
Phases (board tasks done): P1 66/69 · P2 64/66 · P3 72/74 · P4 58/59 · P5 60/62 · P6 74/76 · P7 75/77 · P8 8/9 · P9 8/9 · P10 87/89.
- Same note as relay354/355: the percentage stays ~96.7 % because each merged follow-up opens another; real progress needs your ADR0010/ADR0011 decisions, a Revit session or Blender, or a new direction in OWNER.md.
## Relay357 (2026-12-04, cloud)
- No new owner action. P6-75, P4-59, P10-88 merged (test-only, CI green, main bb16f33b). Still open: ADR0010/ADR0011 decisions, 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once), 🔒 N21 run 3, Phase 8 Blender.
Progress: 597/617 done (96.8 %; new P6-77, P4-60, P10-90).
Phases (board tasks done): P1 66/69 · P2 64/66 · P3 72/74 · P4 59/60 · P5 60/62 · P6 75/77 · P7 75/77 · P8 8/9 · P9 8/9 · P10 88/90.
- Same note as relay354–356: the percentage stays ~96.8 % because each merged follow-up opens another; real progress needs your ADR0010/ADR0011 decisions, a Revit session or Blender, or a new direction in OWNER.md.
## Relay358 (2026-12-04, cloud)
- No new owner action. P3-73, P7-76, P1-67 merged (test-only, CI green, main 736a2ed2). Still open: ADR0010/ADR0011 decisions, 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once), 🔒 N21 run 3, Phase 8 Blender.
Progress: 600/620 done (96.8 %; new P3-75, P7-78, P1-70).
Phases (board tasks done): P1 67/70 · P2 64/66 · P3 73/75 · P4 59/60 · P5 60/62 · P6 75/77 · P7 76/78 · P8 8/9 · P9 8/9 · P10 88/90.
- Same note as relay354–357: the percentage stays ~96.8 % because each merged follow-up opens another; real progress needs your ADR0010/ADR0011 decisions, a Revit session or Blender, or a new direction in OWNER.md.
## Relay359 (2026-12-04, cloud)
- No new owner action. P5-61, P2-66, P10-89 merged (test-only, CI green, main a9a18447). Still open: ADR0010/ADR0011 decisions, 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once), 🔒 N21 run 3, Phase 8 Blender.
Progress: 603/623 done (96.8 %; new P5-63, P2-67, P10-91).
Phases (board tasks done): P1 67/70 · P2 65/67 · P3 73/75 · P4 59/60 · P5 61/63 · P6 75/77 · P7 76/78 · P8 8/9 · P9 8/9 · P10 89/91.
- Same note as relay354–358: the percentage stays ~96.8 % because each merged follow-up opens another; real progress needs your ADR0010/ADR0011 decisions, a Revit session or Blender, or a new direction in OWNER.md.
## Relay360 (2026-12-05, cloud)
- No new owner action. P6-76, P4-60, P10-90 merged (test-only, CI green, main 6b1b8623). Still open: ADR0010/ADR0011 decisions, 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once), 🔒 N21 run 3, Phase 8 Blender.
Progress: 606/626 done (96.8 %; new P6-78, P4-61, P10-92).
Phases (board tasks done): P1 67/70 · P2 65/67 · P3 73/75 · P4 60/61 · P5 61/63 · P6 76/78 · P7 76/78 · P8 8/9 · P9 8/9 · P10 90/92.
- Same note as relay354–359: the percentage stays ~96.8 % because each merged follow-up opens another; real progress needs your ADR0010/ADR0011 decisions, a Revit session or Blender, or a new direction in OWNER.md.
## Relay361 (2026-12-05, cloud)
- No new owner action. P3-74, P7-77, P1-68 merged (test-only, CI green, main ef4fa402). Still open: ADR0010/ADR0011 decisions, 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once), 🔒 N21 run 3, Phase 8 Blender.
Progress: 609/629 done (96.8 %; new P3-76, P7-79, P1-71).
Phases (board tasks done): P1 68/71 · P2 65/67 · P3 74/76 · P4 60/61 · P5 61/63 · P6 76/78 · P7 77/79 · P8 8/9 · P9 8/9 · P10 90/92.
- Same note as relay354–360: the percentage stays ~96.8 % because each merged follow-up opens another; real progress needs your ADR0010/ADR0011 decisions, a Revit session or Blender, or a new direction in OWNER.md.

## Relay362 (2026-12-05, cloud)
- No new owner action. P5-62, P2-67, P10-91 merged (test-only, CI green, main b25831ef). Still open: ADR0010/ADR0011 decisions, 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once), 🔒 N21 run 3, Phase 8 Blender.
Progress: 612/632 done (96.8 %; new P5-64, P2-68, P10-93).
Phases (board tasks done): P1 68/71 · P2 66/68 · P3 74/76 · P4 60/61 · P5 62/64 · P6 76/78 · P7 77/79 · P8 8/9 · P9 8/9 · P10 91/93.
- Same note as relay354–361: the percentage stays ~96.8 % because each merged follow-up opens another; real progress needs your ADR0010/ADR0011 decisions, a Revit session or Blender, or a new direction in OWNER.md.

## Relay363 (2026-12-05, cloud)
- No new owner action. P6-77, P4-61, P10-92 merged (test-only, CI green, main 14ec8df8). Still open: ADR0010/ADR0011 decisions, 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once), 🔒 N21 run 3, Phase 8 Blender.
Progress: 615/635 done (96.9 %; new P6-79, P4-62, P10-94).
Phases (board tasks done): P1 68/71 · P2 66/68 · P3 74/76 · P4 61/62 · P5 62/64 · P6 77/79 · P7 77/79 · P8 8/9 · P9 8/9 · P10 92/94.
- Same note as relay354–362: the percentage stays ~96.9 % because each merged follow-up opens another; real progress needs your ADR0010/ADR0011 decisions, a Revit session or Blender, or a new direction in OWNER.md.

## Relay364 (2026-12-05, cloud)
- No new owner action. P3-75, P7-78, P1-69 merged (test-only, CI green, main 95a4b55e). Still open: ADR0010/ADR0011 decisions, 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once), 🔒 N21 run 3, Phase 8 Blender.
Progress: 618/638 done (96.9 %; new P3-77, P7-80, P1-72).
Phases (board tasks done): P1 69/72 · P2 66/68 · P3 75/77 · P4 61/62 · P5 62/64 · P6 77/79 · P7 78/80 · P8 8/9 · P9 8/9 · P10 92/94.
- Same note as relay354–363: the percentage stays ~96.9 % because each merged follow-up opens another; real progress needs your ADR0010/ADR0011 decisions, a Revit session or Blender, or a new direction in OWNER.md.

## Relay365 (2026-12-05, cloud)
- No new owner action. P5-63, P2-68, P10-93 merged (test-only, CI green, main 7dc3b462). Still open: ADR0010/ADR0011 decisions, 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once), 🔒 N21 run 3, Phase 8 Blender.
Progress: 621/641 done (96.9 %; new P5-65, P2-69, P10-95).
Phases (board tasks done): P1 69/72 · P2 67/69 · P3 75/77 · P4 61/62 · P5 63/65 · P6 77/79 · P7 78/80 · P8 8/9 · P9 8/9 · P10 93/95.
- Same note as relay354–364: the percentage stays ~96.9 % because each merged follow-up opens another; real progress needs your ADR0010/ADR0011 decisions, a Revit session or Blender, or a new direction in OWNER.md.

## Relay366 (2026-12-05)
- [x] No new owner action. P6-78, P4-62, P10-94 merged (test-only, CI green). ADR0010/ADR0011, the -Catalogue run and N21 run 3 still await you (see earlier entries).

## Relay367 (2026-12-05, cloud)
- No new owner action. P3-76, P7-79, P1-70 merged (test-only, CI green, main dba7ab06). Still open: ADR0010/ADR0011 decisions, 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once), 🔒 N21 run 3, Phase 8 Blender.
Progress: 627/647 done (96.9 %; new P3-78, P7-81, P1-73).
- Same note as relay354–366: the percentage stays ~96.9 % because each merged follow-up opens another; real progress needs your ADR0010/ADR0011 decisions, a Revit session or Blender, or a new direction in OWNER.md.

## Relay368 (2026-12-05T17:25:42Z)
- No new required owner action. Merged P5-64, P2-69, P10-95 (test-only). Still pending from earlier: ADR0010/ADR0011 decisions, one -Catalogue run, N21 run 3. P5-66 needs the dotnet/runtime release-tag read, which the cloud sandbox cannot reach (optional; relays keep the UNREACHABLE note otherwise).

## Relay369 (2026-12-05T19:58:40Z)
- [x] No new owner action. P6-79, P4-63, P10-96 merged (test-only, CI green). ADR0010/ADR0011, the -Catalogue run and N21 run 3 remain as listed above.

## Relay370 (2026-12-05)
- No new owner action. P3-77, P7-80, P1-71 merged (test-only, CI green). Still pending from before: ADR0010/ADR0011 decisions, one -Catalogue run, N21 run 3; Phase 8 remainder needs Blender.

## Relay371 (2026-12-06T00:18:07Z)
- No new owner action. P5-65, P2-70, P10-97 merged (test-only, CI green). Still pending from before: ADR0010/ADR0011 decisions, one -Catalogue run, N21 run 3; Phase 8 remainder needs Blender.

## Relay372 (2026-12-06T02:24:35Z)
- No new owner action. P6-80, P4-64, P10-98 merged (test-only, CI green). Still pending from before: ADR0010/ADR0011 decisions, one -Catalogue run, N21 run 3; Phase 8 remainder needs Blender.

## Relay373 (2026-12-06T04:46:13Z)
- No new owner action. P3-78, P7-81, P1-72 merged (test-only, CI green). Still pending from before: ADR0010/ADR0011 decisions, one -Catalogue run, N21 run 3; Phase 8 remainder needs Blender.

## Relay374 (2026-12-06T06:38:43Z)
- No new owner action. P5-66, P2-71, P10-99 merged (test-only, CI green). Still pending from before: ADR0010/ADR0011 decisions, one -Catalogue run, N21 run 3; Phase 8 remainder needs Blender. Note: scheduled cloud runs cannot read dotnet/runtime (only this repo is granted), so P5's runtime-tag citation stays "unreachable" until a session has that access.

## Relay375 (2026-12-06T09:04:08Z)
- No new owner action. P6-81, P4-65, P10-100 merged (test-only, CI 47628563841 green). Still pending from before: ADR0010/ADR0011 decisions, one -Catalogue run, N21 run 3; Phase 8 remainder is 🔒 Blender.

## Relay376 (2026-12-06T12:31:11Z)
- No new owner action. P3-79, P7-82, P1-73 merged (test-only, CI 47646972702 green). Still pending from before: ADR0010/ADR0011 decisions, one -Catalogue run, N21 run 3; Phase 8 remainder is 🔒 Blender.

## Relay377 (2026-12-06T14:21:55Z)
- No new owner action. P5-67, P2-72, P10-101 merged (test-only, CI 47657580101 green). Still pending from before: ADR0010/ADR0011 decisions, one -Catalogue run, N21 run 3; Phase 8 remainder is 🔒 Blender.

## Relay378 (2026-12-06T16:21:58Z)
- No new owner action. P6-82, P4-66, P10-102 merged (test-only, CI 47669877754 green). Still pending from before: ADR0010/ADR0011 decisions, one -Catalogue run, N21 run 3; Phase 8 remainder is 🔒 Blender.

## Relay379 (2026-12-06T18:31:01Z)
- No new owner action. P3-80, P7-83, P1-74 merged (test-only, CI 47682623961 green). Still pending from before: ADR0010/ADR0011 decisions, one -Catalogue run, N21 run 3; Phase 8 remainder is 🔒 Blender.

## Relay380 (2026-12-06T20:33:00Z)
- No new owner action. Merged P5-68, P2-73, P10-103 (test-only). Still pending: ADR0010/ADR0011 decisions, one -Catalogue run, N21 run 3; Phase 8 remainder is 🔒 Blender.

## Relay381 (2026-12-06T22:33:11Z)
- No new owner action. Merged P6-83, P4-67, P10-104 (test-only, CI 47707741167 green). Still pending: ADR0010/ADR0011 decisions, one -Catalogue run, N21 run 3; Phase 8 remainder is 🔒 Blender.

## Relay382 (2026-12-07)
- No new owner action. Merged P3-81, P7-84, P1-75 (test-only, unit-tested by CI). Still pending: ADR0010/ADR0011 decisions, one -Catalogue run, N21 run 3; Phase 8 remainder 🔒 Blender.

## Relay383 (2026-12-07T02:32:12Z)
- No new owner action. Merged P5-69, P2-74, P10-105 (test-only, integration CI 47732886555 green). Still pending: ADR0010/ADR0011 decisions, one -Catalogue run, N21 run 3; Phase 8 remainder is 🔒 Blender.

## Relay384 (2026-12-07T04:27:00Z)
- No new owner action. Merged P6-84, P4-68, P10-106 (test-only, integration CI 47745821524 green). Still pending: ADR0010/ADR0011 decisions, one -Catalogue run, N21 run 3; Phase 8 remainder is 🔒 Blender.

## Relay385 (2026-12-07T06:27:58Z)
- No new owner action. Merged P3-82, P7-85, P1-76 (test-only, integration CI 47759588510 green). Still pending: ADR0010/ADR0011 decisions, one -Catalogue run, N21 run 3; Phase 8 remainder is 🔒 Blender.

## Relay386 (2026-12-07T08:50:28Z)
- No new owner action. Merged P5-70, P2-75, P10-107 (test-only, integration CI 47779334840 green). Still pending: ADR0010/ADR0011 decisions, one -Catalogue run, N21 run 3; Phase 8 remainder is 🔒 Blender.

## Relay387 (2026-12-07T10:30:59Z)
- No new owner action. Merged P6-85, P4-69, P10-108 (test-only, integration CI 47796616038 green). Still pending: ADR0010/ADR0011 decisions, one -Catalogue run, N21 run 3; Phase 8 remainder is 🔒 Blender.

## Relay388 (2026-12-07T12:29:29Z)
- No new owner action. Merged P3-83, P7-86, P1-77 (test-only, integration CI 47814905084 green). Still pending: ADR0010/ADR0011 decisions, one -Catalogue run, N21 run 3; Phase 8 remainder is 🔒 Blender.

## Relay389 (2026-12-07T14:26:31Z)
- No new owner action. Merged P5-71, P2-76, P10-109 (test-only, integration CI 47835961905 green). Still pending: ADR0010/ADR0011 decisions, one -Catalogue run, N21 run 3; Phase 8 remainder is 🔒 Blender.

## Relay390 (2026-12-07T17:19:07Z)
- No new owner action. Merged P6-86, P4-70, P10-110 (test-only, integration CI 47862144481 green on attempt 3 — attempts 1-2 lost only the macOS job to runner capacity). Still pending: ADR0010/ADR0011 decisions, one -Catalogue run, N21 run 3; Phase 8 remainder is 🔒 Blender.

## Relay391 (2026-12-07T20:09:42Z)
- No new owner action. Merged P3-84, P7-87, P1-78 (test-only, integration CI 47901900427 green 9/9 first attempt). Still pending: ADR0010/ADR0011 decisions, one -Catalogue run, N21 run 3; Phase 8 remainder is 🔒 Blender.

## Relay392 (2026-12-07T23:43:59Z)
- No new owner action. Merged P5-72, P2-77, P10-111 (test-only). Still waiting: ADR0010/ADR0011 decisions, one -Catalogue run, N21 run 3; Phase 8 remainder needs Blender.

## Relay393 (2026-12-08T01:33:28Z)
- No new owner action. Merged P6-87, P4-71, P10-112 (test-only). Still waiting: ADR0010/ADR0011 decisions, one -Catalogue run, N21 run 3; Phase 8 remainder needs Blender.

## Relay394 (2026-12-08T03:18:47Z)
- No new owner action. Merged P3-85, P7-88, P1-79 (test-only). Still waiting: ADR0010/ADR0011 decisions, one -Catalogue run, N21 run 3; Phase 8 remainder needs Blender.

## Relay395 (2026-12-08T05:24:38Z)
- No new owner action. Merged P5-73, P2-78, P10-113 (test-only). Still waiting: ADR0010/ADR0011 decisions, one -Catalogue run, N21 run 3; Phase 8 remainder needs Blender.

## Relay396 (2026-12-08T07:22:56Z)
- No new owner action. Merged P6-88, P4-72, P3-86 (test-only). Still waiting: ADR0010/ADR0011 decisions, one -Catalogue run, N21 run 3; Phase 8 remainder needs Blender.

## Relay397 (2026-12-08T09:20:35Z)
- No new owner action. Merged P7-89, P1-80, P10-114 (test-only). Still waiting: ADR0010/ADR0011 decisions, one -Catalogue run, N21 run 3; Phase 8 remainder needs Blender.

## Relay398 (2026-12-08T11:46:20Z)
- No new owner action. Merged P5-74, P2-79, P10-115 (test-only). Still waiting: ADR0010/ADR0011 decisions, one -Catalogue run, N21 run 3; Phase 8 remainder needs Blender.

## Relay399 (2026-12-08, cloud)
- No new owner action. P6-89, P4-73, P3-87 merged (test-only, main bf9963c7). Still open: ADR0010/ADR0011 decisions, 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once), 🔒 N21 `... -Runs 1`.

## Relay400 (2026-12-08T16:03:02Z)
- No new owner action. P7-90, P1-81, P10-116 merged (test-only, main 47542097). Still open: ADR0010/ADR0011 decisions, 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once), 🔒 N21 `... -Runs 1`; Phase 8 remainder needs Blender.

## Relay401 (2026-12-08)
- No new owner action. P5-75, P2-80, P10-117 merged (test-only, CI green). Pending as before: ADR0010/ADR0011 decisions, one -Catalogue run, N21 run 3, Phase 8 Blender (🔒).

## Relay402 (2026-12-08T22:40:28Z)
- No new owner action. P6-90, P4-74, P3-88 merged (test-only, CI green). Pending as before: ADR0010/ADR0011 decisions, one -Catalogue run, N21 run 3, Phase 8 Blender (🔒).

## Relay403 (2026-12-09T00:28:57Z)
- No new owner action. Merged P7-91, P1-82, P10-118 (test-only, CI green). Still pending from earlier: ADR0010/ADR0011 decisions, one -Catalogue run, N21 run 3; Phase 8 remainder is Blender (owner machine).

## Relay404 (2026-12-09T02:48:24Z)
- No new owner action. Merged P5-76, P2-81, P10-119 (test-only, CI green). Still pending from earlier: ADR0010/ADR0011 decisions, one -Catalogue run, N21 run 3; Phase 8 remainder is Blender (owner machine).

## Relay405 (2026-12-09T04:39:50Z)
- No new owner action. Merged P6-91, P4-75, P3-89 (test-only, CI green). Still pending from earlier: ADR0010/ADR0011 decisions, one -Catalogue run, N21 run 3; Phase 8 remainder is Blender (owner machine).

## Relay406 (2026-12-09, cloud)
- No new owner action. Merged P7-92, P1-83, P10-120 (test-only). Still open: ADR0010/ADR0011 decisions, 🔒 `-Catalogue` run and 🔒 N21 `-Runs 1` (scripts/owner-native-session.ps1, Load Once).

## Relay407 (2026-12-09T08:56:55Z, cloud)
- No new owner action. Merged P5-77, P2-82, P10-121 (test-only, CI green). Still open: ADR0010/ADR0011 decisions, 🔒 `-Catalogue` run and 🔒 N21 `-Runs 1` (scripts/owner-native-session.ps1, Load Once); Phase 8 remainder is Blender (owner machine).

## Relay408 (2026-12-09T13:13:40Z, cloud)
- No new owner action. Merged P6-92, P4-76, P3-90 (test-only, CI green). Still open: ADR0010/ADR0011 decisions, 🔒 `-Catalogue` run and 🔒 N21 `-Runs 1` (scripts/owner-native-session.ps1, Load Once); Phase 8 remainder is Blender (owner machine).

- 2026-12-09T17:10:13Z relay409: P7-93, P1-84, P10-122 done and reviewed; merge to main waits only on GitHub's macOS runner capacity (the next relay reruns and fast-forwards). No owner action needed.

## Relay410 (2026-12-09T19:43:53Z, cloud)
- No new owner action. Landed relay409 (P7-93, P1-84, P10-122) and merged P5-78, P2-83, P6-93 (test-only, CI green). Still open: ADR0010/ADR0011 decisions, 🔒 `-Catalogue` run and 🔒 N21 `-Runs 1` (scripts/owner-native-session.ps1, Load Once); Phase 8 remainder is Blender (owner machine).

## Relay411 (2026-12-09T21:32:30Z, cloud)
- No new owner action. Merged P10-123, P4-77, P3-91 (test-only, CI green). Still open: ADR0010/ADR0011 decisions, 🔒 `-Catalogue` run and 🔒 N21 `-Runs 1` (scripts/owner-native-session.ps1, Load Once); Phase 8 remainder is Blender (owner machine).

## Relay412 (2026-12-10T00:17:54Z, cloud)
- [ ] **Decisión (contestar en OWNER.md):** quedan 15 tareas ⏳ en las fases 1–7 y 10 que solo retocan tests de otros tests, y cada una que se cerraba abría otra igual. ¿Las damos por descartadas y dedicamos los relays a funciones nuevas (Revit e IFC)? Recomendado: sí. Faltan 50 de las 109 funciones de Revit del censo.
- [ ] 🔒 P9-10 en Revit, solo sobre una copia BIM-Agentic-Test*.rvt: los pasos automáticos todavía no existen (los agrega P9-13), así que conviene esperar a esa tarea y hacer una sola corrida: `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once). A confirmar: losa con altura, losa con pendiente de 10° o más (la unidad de la pendiente está inferida; si está mal, el comando deshace el cambio) y cielorraso.
- [ ] Opcional: un IFC exportado desde Revit o ArchiCAD que se pueda compartir, para probar P8-10 con un archivo real (hasta ahora solo archivos generados por nosotros).
- Siguen abiertos: ADR0010, ADR0011, una corrida -Catalogue, 🔒 N21 `-Runs 1`, Blender (fase 8).

## Relay413 (2026-12-10T02:49:58Z, cloud)
- [ ] 🔒 P9-10/P9-13 en Revit (reemplaza el "conviene esperar" de relay412: los pasos ya están). Es solo sobre la copia de prueba: `git pull` y después `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (clic en Load Once). Tiene que decir `suelos 4/4` y, si nada queda bloqueado, `total 126/126`. En el modelo: una losa 500 mm sobre el nivel, una losa que sube 2309 mm hacia +x y un cielorraso a 2600 mm. Si la plantilla no tiene tipos de cielorraso, los dos últimos pasos salen bloqueados, no fallidos.
- [ ] Opcional: un IFC exportado desde Revit o ArchiCAD que se pueda compartir; serviría para P8-10 y P8-11, probados solo con archivos generados por nosotros.
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests, ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8).

## Relay414 (2026-12-10T05:00:27Z, cloud)
- [ ] 🔒 P9-10/P9-13/P9-11 en Revit, una sola corrida sobre la copia de prueba (reemplaza la de relay413): `git pull` y después `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (clic en Load Once). Tiene que decir `suelos 4/4`, `recintos 8/8` y, si nada queda bloqueado, `total 134/134`. Lo nuevo: una habitación de 12 m2 cerrada solo con separadores, y un shaft que baja el suelo superior de 12 a 11 m2. Si la copia tiene un solo nivel, los pasos del shaft salen bloqueados, no fallidos; si el nivel más bajo no tiene planta, los de separadores fallan (crear la planta antes).
- [ ] Opcional: para comparar el control IDS con el texto oficial, agregar el repositorio `buildingSMART/IDS` a la tarea programada, o dejar una copia de su documentación.
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests, un IFC real de Revit o ArchiCAD para probar, ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8).

## Relay415 (2026-12-10T09:37:32Z, cloud)
- [ ] 🔒 P9-10/P9-13/P9-11/P9-12 en Revit, una sola corrida sobre la copia de prueba (reemplaza la de relay414): `git pull` y después `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (clic en Load Once). Tiene que decir `suelos 4/4`, `recintos 8/8`, `pdf 7/7`, `copia 11/11` y, si nada queda bloqueado, `total 142/142`. Después abrir el PDF `C04-r1-laminas.pdf` (queda en `.bim/exports`) y mirar que la página 1 sea la lámina y la 2 la planta: eso el programa no lo puede comprobar. Si falla el paso `c-pdf-clean`, significa que Revit deja el modelo marcado como modificado al exportar; avisar, porque entonces hay que cambiar el comando.
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests, un IFC real de Revit o ArchiCAD para probar, la documentación oficial de IDS, ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8).

## Relay416 (2026-12-10T13:56:36Z, cloud)
- [ ] 🔒 P9-10/P9-13/P9-11/P9-12/P9-14 en Revit, una sola corrida sobre la copia de prueba (reemplaza la de relay415): `git pull` y después `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (clic en Load Once). Tiene que decir `suelos 4/4`, `recintos 8/8`, `pdf 7/7`, `copia 11/11`, `alzados 5/5` y, si nada queda bloqueado, `total 147/147`. Lo nuevo son los alzados: un marcador con cuatro vistas y otro con una. Si fallan con `elevation_side_mismatch`, no se rompió nada: copiar el mensaje acá, porque dice hacia dónde mira cada lado en Revit y con eso se corrige en una línea. Después abrir el PDF `C04-r1-laminas.pdf` (en `.bim/exports`) y mirar que la página 1 sea la lámina y la 2 la planta.
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests, un IFC real de Revit o ArchiCAD para probar, la documentación oficial de IDS, ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8).

## Relay417 (2026-12-10T20:34:35Z, cloud)
- [ ] 🔒 P9-10/P9-13/P9-11/P9-12/P9-14/P9-15 en Revit, una sola corrida sobre la copia de prueba (reemplaza la de relay416): `git pull` y después `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (clic en Load Once). Tiene que decir `suelos 4/4`, `recintos 8/8`, `pdf 7/7`, `copia 11/11`, `alzados 5/5`, `duplicados 7/7` y, si nada queda bloqueado, `total 154/154`. Lo nuevo es duplicar vistas. Mirar en Revit: la copia "con detalle" de la planta tiene las mismas cotas y etiquetas que la original, y la copia dependiente aparece colgada de su vista original en el navegador de proyectos. Si fallan `u-detailing` o `u-3d-dependent`, no se rompió nada: copiar el mensaje acá, porque dice cómo se comporta Revit de verdad. Si los alzados fallan con `elevation_side_mismatch`, lo mismo. Después abrir el PDF `C04-r1-laminas.pdf` (en `.bim/exports`) y mirar que la página 1 sea la lámina y la 2 la planta.
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests, un IFC real de Revit o ArchiCAD para probar, la documentación oficial de IDS, ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8).

## Relay418 (2026-12-11T01:10:45Z, cloud)
- [ ] 🔒 P9-10/P9-13/P9-11/P9-12/P9-14/P9-15/P9-16 en Revit, una sola corrida sobre la copia de prueba (reemplaza la de relay417): `git pull` y después `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (clic en Load Once). Tiene que decir `suelos 4/4`, `recintos 8/8`, `pdf 7/7`, `copia 11/11`, `alzados 5/5`, `duplicados 7/7`, `detalle 11/11` y, si nada queda bloqueado, `total 165/165`. Lo nuevo son textos, líneas de detalle y regiones rellenas. Mirar en Revit: en la planta `documentacion`, a la izquierda de los ejes, un texto de dos renglones cuyo primer renglón empieza arriba a la izquierda en (-9000, 9000), un triángulo cerrado y una L rellena; en el corte de `vistas`, un texto, una línea horizontal a 500 mm de altura y un cuadrado relleno de 1000 x 1000. Si un paso de `detalle` falla solo por una posición, no se rompió nada: copiar esa línea acá. Si fallan `u-detailing`, `u-3d-dependent` o los alzados con `elevation_side_mismatch`, lo mismo. Después abrir el PDF `C04-r1-laminas.pdf` (en `.bim/exports`) y mirar que la página 1 sea la lámina y la 2 la planta.
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests, un IFC real de Revit o ArchiCAD para probar (ahora también con aberturas en arco), un DXF real de oficina (los R12 con POLYLINE ya se leen), la documentación oficial de IDS, ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8).

## Relay419 (2026-12-11T04:19:20Z, cloud)
- [ ] 🔒 P9-10/P9-13/P9-11/P9-12/P9-14/P9-15/P9-16/P9-17 en Revit, una sola corrida sobre la copia de prueba (reemplaza la de relay418): `git pull` y después `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (clic en Load Once). Tiene que decir `suelos 4/4`, `recintos 8/8`, `pdf 7/7`, `copia 11/11`, `alzados 5/5`, `duplicados 7/7`, `detalle 11/11`, `columnas 9/9` y, si nada queda bloqueado, `total 174/174`. Lo nuevo son columnas arquitectónicas: mirar en Revit, cerca de x = 120000 y x = 123000, dos columnas que van de un nivel al siguiente; la primera arranca 150 mm arriba del nivel, termina 250 mm abajo del de arriba y está girada 30°; la segunda está girada -45°. Si la plantilla no tiene una familia de columna arquitectónica, esos pasos salen bloqueados, no fallidos (cargar una columna arquitectónica y repetir). Si un paso de `columnas` falla por un parámetro de nivel superior o de desfase, no se rompió nada: copiar esa línea acá. Lo mismo vale para `detalle`, `u-detailing`, `u-3d-dependent` y los alzados con `elevation_side_mismatch`. Después abrir el PDF `C04-r1-laminas.pdf` (en `.bim/exports`) y mirar que la página 1 sea la lámina y la 2 la planta.
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests, un IFC real de Revit o ArchiCAD para probar (ahora también con arcos rebajados), un DXF real de oficina, la documentación oficial de IDS, ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8).

## Relay420 (2026-12-11T07:46:56Z, cloud)
- [ ] 🔒 P9-10/P9-13/P9-11/P9-12/P9-14/P9-15/P9-16/P9-17/P9-18 en Revit, una sola corrida sobre la copia de prueba (reemplaza la de relay419): `git pull` y después `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (clic en Load Once). Tiene que decir `suelos 4/4`, `recintos 8/8`, `pdf 7/7`, `copia 11/11`, `alzados 5/5`, `duplicados 7/7`, `detalle 11/11`, `columnas 9/9`, `llamadas 8/8` y, si nada queda bloqueado, `total 182/182`. Lo nuevo son vistas de dibujo y llamadas (callouts): mirar en el Navegador de proyectos una vista de dibujo nueva, una llamada colgando de la planta y otra del corte de `vistas`, cada una con su recuadro en la vista madre. Si un paso de `llamadas` falla solo por el recorte (crop), el nombre de la vista madre o el nivel, no se rompió nada: copiar esa línea acá. Lo mismo vale para `columnas`, `detalle`, `u-detailing`, `u-3d-dependent` y los alzados con `elevation_side_mismatch`. Después abrir el PDF `C04-r1-laminas.pdf` (en `.bim/exports`) y mirar que la página 1 sea la lámina y la 2 la planta.
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests, un IFC real de Revit o ArchiCAD para probar, un DXF real de oficina (ahora también con elipses), la documentación oficial de IDS, ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8).

## Relay422 (2026-12-14T17:32:34Z, cloud)
- [ ] 🔒 P9-10/P9-13/P9-11/P9-12/P9-14/P9-15/P9-16/P9-17/P9-18/P9-19 en Revit, una sola corrida sobre la copia de prueba (reemplaza la de relay420): `git pull` y después `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (clic en Load Once). Tiene que decir `suelos 4/4`, `recintos 8/8`, `pdf 7/7`, `copia 11/11`, `alzados 5/5`, `duplicados 7/7`, `detalle 11/11`, `columnas 9/9`, `llamadas 8/8`, `bordes 9/9` y, si nada queda bloqueado, `total 191/191`. Lo nuevo son bordes de losa: en la vista 3D, un suelo propio cerca de x = 130 m con un borde de losa en una arista (bajado 50 mm) y otro que recorre dos aristas (corrido 100 mm hacia afuera). Si un paso de `bordes` falla porque no encuentra el borde entre los elementos del suelo o por el orden de las aristas, no se rompió nada: copiar esa línea acá. Lo mismo vale para `llamadas`, `columnas`, `detalle`, `u-detailing`, `u-3d-dependent` y los alzados con `elevation_side_mismatch`. Después abrir el PDF `C04-r1-laminas.pdf` (en `.bim/exports`) y mirar que la página 1 sea la lámina y la 2 la planta.
- Nota: relay421 se cortó sin liberar el candado; relay422 lo encontró vencido (3 días) y terminó su trabajo. No hace falta hacer nada.
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests, un IFC real de Revit o ArchiCAD para probar (ahora también con arcos elípticos), un DXF real de oficina (ahora también con splines), la documentación oficial de IDS, ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8).

## Relay423 (2026-12-14T23:00:45Z, cloud)
- [ ] 🔒 P9-10 a P9-21 en Revit, una sola corrida sobre la copia de prueba (reemplaza la de relay422): `git pull` y después `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (clic en Load Once). Tiene que decir `suelos 4/4`, `recintos 8/8`, `pdf 7/7`, `copia 11/11`, `alzados 5/5`, `duplicados 7/7`, `detalle 11/11`, `columnas 9/9`, `llamadas 8/8`, `bordes 9/9`, `matrices 9/9` y, si nada queda bloqueado, `total 200/200`. Lo nuevo son matrices (arrays): en la planta, cerca de x = 140 m, un muro de 2 m con dos copias cada 1,5 m hacia el norte, dos copias giradas de a 90° alrededor de un punto 1 m a su izquierda, y una matriz agrupada con una copia 2 m al sur (el muro original queda dentro del grupo de la matriz). Si un paso de `matrices` falla por la posición de una copia o por cómo Revit arma los grupos, no se rompió nada: copiar esa línea acá, porque dice cómo se comporta Revit de verdad. Lo mismo vale para `bordes`, `llamadas`, `columnas`, `detalle`, `u-detailing`, `u-3d-dependent` y los alzados con `elevation_side_mismatch`. Después abrir el PDF `C04-r1-laminas.pdf` (en `.bim/exports`) y mirar que la página 1 sea la lámina y la 2 la planta.
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests, un IFC real de Revit o ArchiCAD para probar (ahora también en pies o con ángulos en grados), un DXF real de oficina (con splines), la documentación oficial de IDS, ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8).

## Relay424 (2026-12-15T08:07:07Z, cloud)
- [ ] 🔒 P9-10 a P9-21 y P9-20 en Revit, una sola corrida sobre la copia de prueba (reemplaza la de relay423): `git pull` y después `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (clic en Load Once; al final, No a guardar). Tiene que decir `suelos 4/4`, `recintos 8/8`, `pdf 7/7`, `copia 11/11`, `alzados 5/5`, `duplicados 7/7`, `detalle 11/11`, `columnas 9/9`, `llamadas 8/8`, `bordes 9/9`, `matrices 9/9`, `barandas 10/10` y, si nada queda bloqueado, `total 210/210`. Lo nuevo son barandas: cerca de x = 150 m, un suelo propio de 4 x 3 m, una baranda abierta (recta, cuarto de arco y recta, 150 mm sobre el nivel) y una baranda cerrada de 3 x 2 m alojada en ese suelo. Si un paso de `barandas` falla por el orden o el sentido del recorrido, por el desfase de base en la baranda alojada o porque Revit no acepta el suelo como anfitrión, no se rompió nada (todo se deshace): copiar esa línea acá, porque dice cómo se comporta Revit de verdad. Lo mismo vale para `matrices`, `bordes`, `llamadas`, `columnas`, `detalle`, `u-detailing`, `u-3d-dependent` y los alzados con `elevation_side_mismatch`. Después abrir el PDF `C04-r1-laminas.pdf` (en `.bim/exports`) y mirar que la página 1 sea la lámina y la 2 la planta.
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests, un IFC real de Revit o ArchiCAD para probar (ahora también con curvas B-spline), un DXF real de oficina (con splines), la documentación oficial de IDS, ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8).

## Relay425 (2026-12-15T13:22:11Z, cloud)
- No hay pasos nuevos de Revit: la corrida de relay424 (`-Catalogue`, `total 210/210`) sigue siendo la que vale. P9-22 cambió cómo se eligen las aristas del borde de losa (el índice cuenta solo el contorno exterior del suelo; 1 mm es una distancia), así que en esa misma corrida, si un paso de `bordes` falla, copiar la línea acá.
- Limpieza opcional en GitHub: borrar las ramas temporales `relay425-P6-101-probe` y `relay425-P6-101-probe-new` (desde la página Branches del repo, el tachito). Desde la nube no se pudieron borrar.
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests, un IFC real de Revit o ArchiCAD para probar (ahora también métrico con grados, como exporta Revit), un DXF real de oficina, la documentación oficial de IDS, ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8).

## Relay427 (2026-12-16T01:08:04Z, cloud)
- No hay pasos nuevos de Revit: la corrida de relay424 (`-Catalogue`, `total 210/210`) sigue siendo la que vale. P9-23 cambió las matrices (arrays): ahora se revisa primero la vista activa (en un corte o alzado, la última copia puede quedar a lo sumo 0,5 mm fuera del plano; una vista de detalle mirando hacia abajo cuenta como planta). Si en esa corrida un paso de `matrices` falla, copiar la línea acá.
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests, borrar las ramas `relay425-P6-101-probe` y `relay425-P6-101-probe-new`, un IFC real de Revit o ArchiCAD para probar (ahora también con B-splines recortadas), un DXF real de oficina, la documentación oficial de IDS, ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8).

## Relay428 (2026-12-16, cloud)
- [ ] 🔒 P9-24 en Revit, una sola corrida sobre la copia de prueba (reemplaza la de relay424): `git pull` y después `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (clic en Load Once; al final, No a guardar). Ahora tiene que decir `barandas 14/14`, `modificar 16/16` y, si nada queda bloqueado, `total 218/218` (los demás grupos igual que antes). Lo nuevo: una baranda del otro lado (`h-flipped`), una escalera en x = 158 m (`h-stair`), dos rechazos (`h-host-level`: suelo de otro nivel; `h-on-floor`: un suelo no es escalera) y, al final de `modificar`, se borran las barandas que Revit le puso a esa escalera y se le pone una con "Colocar en anfitrión" (`m-on-stair`), y un segundo intento que tiene que rechazarse (`m-on-stair-again`, `host_has_railings`). Si falla `h-flipped` o `m-on-stair` (por el lado de la baranda, o porque Revit no deja colocarla), no se rompió nada (todo se deshace): copiar esa línea acá, porque dice cómo se comporta Revit de verdad.
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests, borrar las ramas `relay425-P6-101-probe` y `relay425-P6-101-probe-new`, un IFC real de Revit o ArchiCAD para probar (ahora también con unidades en mK, ks o libras), un DXF real de oficina, la documentación oficial de IDS, ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8).

## Relay429 (2026-12-16T08:59:52Z, cloud)
- No hay pasos nuevos de Revit: sigue pendiente la corrida de relay428 (`-Catalogue`, `total 218/218`). P9-25 cambió cómo se reconoce el contorno exterior de un suelo con bordes curvos (cuenta la parte más alta del arco y 1 mm de tolerancia); si en esa corrida un paso de `bordes` falla, copiar la línea acá.
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests, borrar las ramas `relay425-P6-101-probe` y `relay425-P6-101-probe-new`, un IFC real de Revit o ArchiCAD para probar, un DXF real de oficina, la documentación oficial de IDS, ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8).

## Relay430 (2026-12-16T12:56:17Z, cloud)
- No hay pasos nuevos de Revit: sigue pendiente la corrida de relay428 (`-Catalogue`, `total 218/218`). P9-26 cambió cómo se revisa la vista activa en las matrices (acepta direcciones de vista de cualquier largo y muestra el desvío con los decimales necesarios); si en esa corrida un paso de `matrices` falla, copiar la línea acá.
- Nuevo en IFC/IDS: una temperatura en Fahrenheit (o cualquier unidad de temperatura por conversión) se rechaza con el motivo; masa y tiempo en libras, gramos, horas o kilosegundos ahora se convierten. Si tenés un IFC real de Revit en unidades imperiales, sirve para probarlo.
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests, borrar las ramas `relay425-P6-101-probe` y `relay425-P6-101-probe-new`, un IFC real de Revit o ArchiCAD para probar, un DXF real de oficina, la documentación oficial de IDS, ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8).

## Relay431 (2026-12-16T17:11:58Z, cloud)
- No hay pasos nuevos de Revit: sigue pendiente la corrida de relay428 (`-Catalogue`, `total 218/218`). P9-27 cambió dos cosas de barandas que esa misma corrida prueba: el paso `m-stair-railings-dry` ahora revisa que borrar las barandas de la escalera no arrastre la escalera ni otro elemento del catálogo (si falla, no se borra nada: copiar la línea acá), y "Colocar en anfitrión" (`m-on-stair`) ahora contesta en qué posición quedó la baranda (huella o zanca). Si en la respuesta `position` sale vacío (`null`), no se rompió nada: quiere decir que Revit no expone ese dato con el nombre que supusimos; copiá la línea acá.
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests, borrar las ramas `relay425-P6-101-probe` y `relay425-P6-101-probe-new`, un IFC real de Revit o ArchiCAD para probar, un DXF real de oficina, la documentación oficial de IDS, ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8).

## Relay432 (2026-12-16T20:26:27Z, cloud)
- No hay pasos nuevos de Revit: sigue pendiente la corrida de relay428 (`-Catalogue`, `total 218/218`). P9-28 cambió cómo "bordes de losa" reconoce el contorno exterior de un piso con un borde elíptico; si en esa corrida el grupo `bordes` da un error con "outer boundary", copiar la línea acá.
- Nuevo en IFC/IDS: las diferencias de temperatura de cargas estructurales (DeltaT) se comparan bien en proyectos en grados Celsius; una densidad en gramos por m³ ya no bloquea las masas. Un IFC real con cargas de temperatura serviría para probarlo.
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests, borrar las ramas `relay425-P6-101-probe` y `relay425-P6-101-probe-new`, un IFC real de Revit o ArchiCAD para probar, un DXF real de oficina, la documentación oficial de IDS, ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8).

## Relay433 (2026-12-17T00:00:38Z, cloud)
- No hay pasos nuevos de Revit: sigue pendiente la corrida de relay428 (`-Catalogue`, `total 218/218`). P9-29 solo cambió cómo se escriben los números en los mensajes de rechazo de matrices (arrays), así que esa corrida no cambia.
- Nuevo en IFC y DXF: contornos con piezas vacías o tramos muy cortos en las uniones ya no se rechazan por error ni rompen la importación; los bloques DXF escalados muchísimo avisan cuando un arco casi recto deja de poder dibujarse como arco.
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests, borrar las ramas `relay425-P6-101-probe` y `relay425-P6-101-probe-new`, un IFC real de Revit o ArchiCAD para probar, un DXF real de oficina, la documentación oficial de IDS, ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8).

## Relay434 (2026-12-17T04:26:20Z, cloud)
- 🔒 La corrida de Revit cambia: el catálogo ahora tiene **221 pasos** (antes 218). Son 3 pasos nuevos de barandas, solo sobre la copia de prueba: borra las barandas que se pusieron en la escalera (primero en seco, confirmando que no se lleva la escalera ni otra cosa) y las vuelve a colocar "sobre la zanca" (stringer). Comando, igual que siempre: `pwsh -NoProfile -File scripts/owner-native-session.ps1 -Catalogue` → esperado `total 221/221`. Fijate en la respuesta de las barandas: si dice `position_verified: false` o `host_verified: false`, Revit no dejó comprobar la posición o el pasamanos; anotalo.
- Nuevo en IDS: diferencias de temperatura en proyectos en grados Fahrenheit ahora se comparan (20 °F de diferencia = 11,11 K); en DXF, más casos de bloques espejados o muy escalados quedan fijados con su aviso.
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests, borrar las ramas `relay425-P6-101-probe` y `relay425-P6-101-probe-new`, un IFC real de Revit o ArchiCAD para probar, un DXF real de oficina, la documentación oficial de IDS, ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8).

## Relay435 (2026-12-17T07:39:01Z, cloud)
- Nada nuevo para correr en Revit: el catálogo sigue en **221 pasos** (`pwsh -NoProfile -File scripts/owner-native-session.ps1 -Catalogue` → esperado `total 221/221`).
- Nuevo: en IFC, contornos con curvas que antes se caían por una división por cero ahora se leen; en DXF, bloques escalados de forma enorme (1e200) conservan sus arcos; en bordes de losa, un arco minúsculo ya no se confunde con un círculo entero, y si Revit devolviera una curva sin extremos (círculo completo) en el croquis, el comando avisa en vez de fallar.
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests, borrar las ramas `relay425-P6-101-probe` y `relay425-P6-101-probe-new`, un IFC real de Revit o ArchiCAD para probar, un DXF real de oficina, la documentación oficial de IDS, ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8).

## Relay436 (2026-12-17, cloud)
- No new Revit steps; -Catalogue stays at 221 steps: `pwsh -NoProfile -File scripts/owner-native-session.ps1 -Catalogue` (Load Once). Still open: relay412 question (15 test-of-test follow-ups), ADR0010/ADR0011, N21 run 3.

## Relay437 (2026-12-17T14:03:52Z, cloud)
- No new Revit steps; -Catalogue stays at 221 steps: `pwsh -NoProfile -File scripts/owner-native-session.ps1 -Catalogue` (Load Once). The railing steps now record unverified positions or rail hosts as "sin verificar" rows and picked.railing_unverified in catalogue-runN.json (the console still prints TODO OK; P9-36 will surface them). Still open: relay412 question (15 test-of-test follow-ups), ADR0010/ADR0011, N21 run 3.

## Relay438 (2026-12-17T16:59:01Z, cloud)
- No new Revit steps; -Catalogue stays at 221 steps: `pwsh -NoProfile -File scripts/owner-native-session.ps1 -Catalogue` (Load Once). The slab edge steps now also return an index_note telling why a line-picked edge has no index (never run in Revit). Still open: relay412 question (15 test-of-test follow-ups), ADR0010/ADR0011, N21 run 3.

## Relay440 (2026-12-21T20:00:59Z, cloud)
- No new Revit steps; -Catalogue stays at 221 steps: `pwsh -NoProfile -File scripts/owner-native-session.ps1 -Catalogue` (Load Once). Still open: relay412 question (15 test-of-test follow-ups), ADR0010/ADR0011, N21 run 3.

## Relay441 (2026-12-21T23:13:58Z, cloud)
- Sin pasos nuevos en Revit: la corrida pendiente sigue siendo la misma (221 pasos, solo sobre la copia de prueba): `git pull` y después `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (clic en Load Once). Novedad: si algún dato de barandas no se puede leer, la consola ahora lo muestra en líneas "Sin verificar (barandas): ..." y lo cuenta en la línea final, en vez de decir solo TODO OK. Si aparecen, copiá esas líneas acá.
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests, ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8), borrar dos ramas de prueba.

## Relay442 (2026-12-22)
- [ ] No new Revit steps; -Catalogue stays at 221: `pwsh -NoProfile -File scripts/owner-native-session.ps1 -Catalogue`. When it runs, check that slab edge replies carry `edges[*].index_note` (null for index picks); if possible, pick by line an edge of a floor whose top edge a join shortened and check the one-loop note.
- [ ] Still open: the relay412 question (drop the 15 test-of-test follow-ups?), ADR0010/ADR0011, N21 run 3, two probe branches to delete.

## Relay443 (2026-12-22, cloud)
- [ ] Sin pasos nuevos en Revit; -Catalogue sigue en 221 pasos, solo sobre la copia de prueba: `git pull` y después `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (clic en Load Once). Si algún dato de barandas no se puede leer, la consola ahora lo muestra como líneas "Sin verificar (barandas)" (probado con un tubo de prueba, nunca en Revit).
- [ ] Siguen abiertos: la pregunta de relay412 (¿dejamos las 15 tareas que solo retocan tests?), ADR0010, ADR0011, N21 corrida 3, borrar dos ramas de prueba.

## Relay444 (2026-12-22, cloud)
- [ ] Sin pasos nuevos en Revit; -Catalogue sigue en 221 pasos, solo sobre la copia de prueba: `git pull` y después `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (clic en Load Once). Lo de esta vez (bordes de losa, IFC, IDS) se probó solo en la nube.
- [ ] Siguen abiertos: la pregunta de relay412 (¿dejamos las 15 tareas que solo retocan tests?), ADR0010, ADR0011, N21 corrida 3, borrar dos ramas de prueba.

## Relay445 (2026-12-22, cloud)
- [ ] Sin pasos nuevos en Revit; -Catalogue sigue en 221 pasos, solo sobre la copia de prueba: `git pull` y después `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (clic en Load Once). Lo de esta vez (cruces en contornos IFC con curvas, prueba de barandas con el tubo falso, mensajes de IDS) se probó solo en la nube. Novedad: un IFC con un contorno de abertura que se cruza a sí mismo en tramos rectos ahora se rechaza en vez de pasar.
- [ ] Siguen abiertos: la pregunta de relay412 (¿dejamos las 15 tareas que solo retocan tests?), ADR0010, ADR0011, N21 corrida 3, borrar dos ramas de prueba.

## Relay446 (2026-12-22, cloud)
- [ ] Sin pasos nuevos en Revit; -Catalogue sigue en 221 pasos, solo sobre la copia de prueba: `git pull` y después `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (clic en Load Once). Lo de esta vez (chequeo del validador glTF, reconocimiento de código en la prueba de bordes de losa, mensajes de IDS) se probó solo en la nube. No cambia ningún resultado para tus archivos.
- [ ] Siguen abiertos: la pregunta de relay412 (¿dejamos las 15 tareas que solo retocan tests?), ADR0010, ADR0011, N21 corrida 3, borrar dos ramas de prueba.

## Relay447 (2026-12-22, cloud)
- [ ] Sin pasos nuevos en Revit; -Catalogue sigue en 221 pasos, solo sobre la copia de prueba: `git pull` y después `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (clic en Load Once). Lo de esta vez (contornos IFC con curvas, limpieza de la prueba de barandas, unidades de temperatura en IDS) se probó solo en la nube. Novedad: en IDS, una unidad con desplazamiento cero escrito como número de numpy o Decimal ahora se convierte en vez de rechazarse.
- [ ] Siguen abiertos: la pregunta de relay412 (¿dejamos las 15 tareas que solo retocan tests?), ADR0010, ADR0011, N21 corrida 3, borrar dos ramas de prueba.

## Relay448 (2026-12-23, cloud)
- [ ] Sin pasos nuevos en Revit; -Catalogue sigue en 221 pasos, solo sobre la copia de prueba: `git pull` y después `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (clic en Load Once). Lo de esta vez (pruebas del validador glTF, reglas con nombre en el chequeo de bordes de losa, unidades IDS con números enormes y fracciones) se verificó en la nube.
- [ ] Siguen abiertos: la pregunta de relay412 (¿dejamos las 15 tareas que solo retocan tests?), ADR0010, ADR0011, N21 corrida 3, borrar dos ramas de prueba.

## Relay449 (2026-12-23, cloud)
- [ ] Sin pasos nuevos en Revit; -Catalogue sigue en 221 pasos, solo sobre la copia de prueba: `git pull` y después `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (clic en Load Once). Lo de esta vez (validador glTF que corta solo si su autoprueba falla, limpieza de carpetas de exportación de la prueba de barandas, números enormes en IDS) se probó en GitHub y no necesita Revit.
- [ ] Siguen abiertos: la pregunta de relay412 (¿dejamos las 15 tareas que solo retocan tests?), ADR0010, ADR0011, N21 corrida 3, borrar dos ramas de prueba.

## Relay450 (2026-12-23, cloud)
- [ ] Sin pasos nuevos en Revit; -Catalogue sigue en 221 pasos, solo sobre la copia de prueba: `git pull` y después `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (clic en Load Once). Lo de esta vez (avisos del validador glTF, tipos de retorno en el chequeo de bordes de losa, redondeos de números enormes en IDS) se probó en GitHub y no necesita Revit.
- [ ] Siguen abiertos: la pregunta de relay412 (¿dejamos las 15 tareas que solo retocan tests?), ADR0010, ADR0011, N21 corrida 3, borrar dos ramas de prueba.

## Relay451 (2026-12-23, cloud)
- [ ] Sin pasos nuevos en Revit; -Catalogue sigue en 221 pasos, solo sobre la copia de prueba: `git pull` y después `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (clic en Load Once). Lo de esta vez (límite de avisos del validador glTF, limpieza de carpetas de exportación en la prueba de barandas, guardia de alias en los tests de IDS) es todo de pruebas automáticas y ya pasó en la nube.
- [ ] Siguen abiertos: la pregunta de relay412 (¿dejamos las 15 tareas que solo retocan tests?), ADR0010, ADR0011, N21 corrida 3, borrar dos ramas de prueba.

## Relay452 (2026-12-23, cloud)
- [ ] Sin pasos nuevos en Revit; -Catalogue sigue en 221 pasos, solo sobre la copia de prueba: `git pull` y después `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (clic en Load Once). Lo de esta vez (cifras del chequeo de contornos con splines al importar IFC, chequeo de bordes de losa, guardia de alias en los tests de IDS) es todo de pruebas automáticas y ya pasó en la nube.
- [ ] Siguen abiertos: la pregunta de relay412 (¿dejamos las 15 tareas que solo retocan tests?), ADR0010, ADR0011, N21 corrida 3, borrar dos ramas de prueba.

## Relay453 (2026-12-23, cloud)
- [ ] Sin pasos nuevos en Revit; -Catalogue sigue en 221 pasos, solo sobre la copia de prueba: `git pull` y después `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (clic en Load Once). Lo de esta vez (validador glTF, prueba de barandas con el nombre de la tubería, guardia de alias en los tests de IDS) es todo de pruebas automáticas en la nube.
- [ ] Siguen abiertos: la pregunta de relay412 (¿dejamos las 15 tareas que solo retocan tests?), ADR0010, ADR0011, N21 corrida 3, borrar dos ramas de prueba.

## Relay454 (2026-12-24T08:43:04Z, cloud)
- Sin pasos nuevos en Revit: la corrida -Catalogue sigue en 221 pasos (`git pull` y después `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue`, clic en Load Once). P9-49 solo cambió las pruebas del borde de losa.
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests (contestar en OWNER.md), ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8), borrar dos ramas de prueba.

## Relay455 (2026-12-24T13:41:45Z, cloud)
- Sin pasos nuevos en Revit: la corrida -Catalogue sigue en 221 pasos (`git pull` y después `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue`, clic en Load Once). P9-50 solo cambió las pruebas de barandas (limpieza segura del socket de la tubería de prueba).
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests (contestar en OWNER.md), ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8), borrar dos ramas de prueba.

## Relay456 (2026-12-24T18:51:51Z, cloud)
- Sin pasos nuevos en Revit: la corrida -Catalogue sigue en 221 pasos (`git pull` y después `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue`, clic en Load Once). P9-51 solo cambió las pruebas del reconocedor de bordes de losa; P8-43 y P10-155 son pruebas de IFC que corren en la CI.
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests (contestar en OWNER.md), ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8), borrar dos ramas de prueba.

## Relay457 (2026-12-24T21:50:02Z, cloud)
- Sin pasos nuevos en Revit: la corrida -Catalogue sigue en 221 pasos (`git pull` y después `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue`, clic en Load Once). P9-52 solo cambió las pruebas de barandas (archivos de prueba borrados solo si los creó la corrida); P8-44 y P10-156 son pruebas de glTF e IFC que corren en la CI.
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests (contestar en OWNER.md), ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8), borrar dos ramas de prueba.

## Relay458 (2026-12-25T02:52:56Z, cloud)
- Sin pasos nuevos en Revit: la corrida -Catalogue sigue en 221 pasos (`git pull` y después `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue`, clic en Load Once). P9-53 solo cambió las pruebas del reconocedor de bordes de losa; P8-46 y P10-157 son pruebas de glTF e IFC que corren en la CI.
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests (contestar en OWNER.md), ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8), borrar dos ramas de prueba.

## Relay459 (2026-12-25T06:24:52Z, cloud)
- Sin pasos nuevos en Revit: la corrida -Catalogue sigue en 221 pasos (`git pull` y después `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue`, clic en Load Once). P9-54 solo cambió las pruebas de barandas (ahora borran un archivo de prueba solo si sigue siendo el que creó la corrida); P8-45 y P10-158 son pruebas de IFC que corren en la CI.
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests (contestar en OWNER.md), ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8), borrar dos ramas de prueba.

## Relay460 (2026-12-25T10:49:23Z, cloud)
- Sin pasos nuevos en Revit: la corrida -Catalogue sigue en 221 pasos (`git pull` y después `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue`, clic en Load Once). P9-55 solo cambió la regla que reconoce etiquetas en el chequeo de bordes de losa (ahora acepta más formas válidas de C#); se prueba sola en CI, no necesita Revit.
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests (contestar en OWNER.md), ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8), borrar dos ramas de prueba.

## Relay461 (2026-12-25T13:04:03Z, cloud)
- Sin pasos nuevos en Revit: la corrida -Catalogue sigue en 221 pasos (`git pull` y después `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue`, clic en Load Once). P9-56 solo endureció las pruebas de barandas (si una prueba no puede borrar su archivo de prueba, ahora lo dice en vez de callarlo); P8-48 y P10-160 son pruebas de IFC que corren en la CI.
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests (contestar en OWNER.md), ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8), borrar dos ramas de prueba.

## Relay462 (2026-12-25, cloud)
- No new owner action and no new Revit steps (-Catalogue stays 221: `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue`). Still open: relay412 question (drop the 15 test-of-test follow-ups?), ADR0010/ADR0011, N21 run 3, two probe branches.

## Relay463 (2026-12-25)
- No new Revit steps; -Catalogue stays at 221 steps (`pwsh -NoProfile -File scripts/owner-native-session.ps1 -Catalogue`). Still open: the relay412 question (drop the 15 test-of-test follow-ups?), ADR0010/ADR0011, N21 run 3.

## Relay464 (2026-12-25)
- No new Revit steps; -Catalogue stays at 221 steps (`pwsh -NoProfile -File scripts/owner-native-session.ps1 -Catalogue`). Still open: the relay412 question (drop the 15 test-of-test follow-ups?), ADR0010/ADR0011, N21 run 3.

## Relay465 (2026-12-25, cloud)
- [ ] No new Revit steps. -Catalogue stays at 221 steps (P9-60 changed only railing test helpers): `pwsh -NoProfile -File scripts/owner-native-session.ps1 -Catalogue`. Still open: relay412 question (drop the 15 test-of-test follow-ups?), ADR0010/ADR0011, N21 run 3, delete two probe branches.

## Relay466 (2026-12-26, cloud)
- [ ] No new Revit steps. -Catalogue stays at 221 steps (P9-61 changed only the slab edge source scanner tests): `pwsh -NoProfile -File scripts/owner-native-session.ps1 -Catalogue`. Still open: relay412 question (drop the 15 test-of-test follow-ups and put relays on new Revit/IFC functions? phases 8-10 rows are also follow-up loops now), ADR0010/ADR0011, N21 run 3, delete two probe branches.

## Relay467 (2026-12-26, cloud)
- [ ] No new Revit steps. -Catalogue stays at 221 steps (P9-62 added a railing socket plant that runs only in the headless test session): `pwsh -NoProfile -File scripts/owner-native-session.ps1 -Catalogue`. Still open: relay412 question (drop the 15 test-of-test follow-ups and put relays on new Revit/IFC functions? phases 8-10 rows are also follow-up loops now), ADR0010/ADR0011, N21 run 3, delete two probe branches.

## Relay468 (2026-12-26T11:03:29Z, cloud)
- Sin pasos nuevos de Revit: la sesión de catálogo sigue en 221 pasos (`pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue`, clic en Load Once; solo copia de prueba).
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests, un IFC real de Revit o ArchiCAD para probar, un DXF real de oficina, la documentación oficial de IDS, ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8).

## Relay469 (2026-12-26T14:02:22Z, cloud)
- Sin pasos nuevos de Revit: la sesión de catálogo sigue en 221 pasos (P9-64 solo cambió ayudas de prueba de barandas): `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue`, clic en Load Once; solo copia de prueba.
- Siguen abiertos: la decisión de relay412 (¿dejar las tareas que solo retocan tests y pasar a funciones nuevas de Revit/IFC? las filas de fases 8-10 también son ya bucles de seguimiento), ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8), borrar dos ramas de prueba.

## Relay470 (2026-12-26T17:13:39Z, cloud)
- Sin pasos nuevos de Revit: la sesión de catálogo sigue en 221 pasos (P9-65 solo cambió reglas y pruebas del catálogo de bordes de losa): `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue`, clic en Load Once; solo copia de prueba.
- Siguen abiertos: la decisión de relay412 (¿dejar las tareas que solo retocan tests y pasar a funciones nuevas de Revit/IFC? las filas de fases 8-10 también son ya bucles de seguimiento), ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8), borrar dos ramas de prueba.

## Relay471 (2026-12-26T20:48:22Z, cloud)
- Sin pasos nuevos de Revit: la sesión de catálogo sigue en 221 pasos (P9-66 solo cambió pruebas del catálogo de barandas): `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue`, clic en Load Once; solo copia de prueba.
- Siguen abiertos: la decisión de relay412 (¿dejar las tareas que solo retocan tests y pasar a funciones nuevas de Revit/IFC? las filas de fases 8-10 también son ya bucles de seguimiento), ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8), borrar dos ramas de prueba.

## Relay472 (2026-12-27T00:12:37Z, cloud)
- Sin pasos nuevos de Revit: la sesión de catálogo sigue en 221 pasos (P9-67 solo cambió pruebas del catálogo de bordes de losa): `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue`, clic en Load Once; solo copia de prueba.
- Siguen abiertos: la decisión de relay412 (¿dejar las tareas que solo retocan tests y pasar a funciones nuevas de Revit/IFC? las filas de fases 8-10 también son ya bucles de seguimiento), ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8), borrar dos ramas de prueba.

## Relay473 (2026-12-27T02:49:16Z, cloud)
- Sin pasos nuevos de Revit: la sesión de catálogo sigue en 221 pasos (P9-68 solo cambió pruebas del catálogo de barandas): `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue`, clic en Load Once; solo copia de prueba.
- Siguen abiertos: la decisión de relay412 (¿dejar las tareas que solo retocan tests y pasar a funciones nuevas de Revit/IFC? las filas de fases 8-10 también son ya bucles de seguimiento), ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8), borrar dos ramas de prueba.

## Relay474 (2026-12-27T05:48:06Z, cloud)
- Sin pasos nuevos en Revit: -Catalogue sigue en 221 pasos (`pwsh -NoProfile -File scripts/owner-native-session.ps1 -Catalogue`).
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests, un IFC real de Revit o ArchiCAD para probar, un DXF real de oficina, la documentación oficial de IDS, ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8).

## Relay475 (2026-12-27T07:46:54Z, cloud)
- Sin pasos nuevos de Revit: la corrida `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` sigue en 221 pasos (sobre la copia de prueba, clic en Load Once).
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests, ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8), borrar dos ramas de prueba.

## Relay476 (2026-12-27T10:42:02Z, cloud)
- Sin pasos nuevos de Revit: la corrida `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` sigue en 221 pasos (sobre la copia de prueba, clic en Load Once).
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests, ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8), borrar dos ramas de prueba.

## Relay477 (2026-12-27T14:24:08Z, cloud)
- Sin pasos nuevos de Revit: la corrida `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` sigue en 221 pasos (sobre la copia de prueba, clic en Load Once).
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests, ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8), borrar dos ramas de prueba.

## Relay478 (2026-12-27T18:50:51Z, cloud)
- Sin pasos nuevos de Revit: la corrida `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` sigue en 221 pasos (sobre la copia de prueba, clic en Load Once).
- Pregunta nueva (P9-75, sin apuro): en bordes de losa, arreglar la lectura de `or`/`not` con `{ }` quitaría un rechazo que ya existe; ¿lo autorizás? Mientras tanto queda como límite conocido.
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests, ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8), borrar dos ramas de prueba.

## Relay479 (2026-12-27T23:15:09Z, cloud)
- Sin pasos nuevos de Revit: la corrida `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` sigue en 221 pasos (sobre la copia de prueba, clic en Load Once).
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests, la pregunta de relay478 (P9-75, `or`/`not` en bordes de losa), ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8), borrar dos ramas de prueba.

## Relay480 (2026-12-28T03:34:38Z, cloud)
- Sin pasos nuevos de Revit: la corrida `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` sigue en 221 pasos (sobre la copia de prueba, clic en Load Once).
- P9-75 se hizo sin quitar ningún rechazo: la lectura de `or`/`not` con `{ }` sigue como límite conocido hasta que respondas la pregunta de relay478.
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests, la pregunta de relay478 (P9-75, `or`/`not` en bordes de losa), ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8), borrar dos ramas de prueba.

## Relay481 (2026-12-28T08:04:35Z, cloud)
- Sin pasos nuevos de Revit: la corrida `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` sigue en 221 pasos (sobre la copia de prueba, clic en Load Once).
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests, la pregunta de relay478 (P9-75, `or`/`not` en bordes de losa), ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8), borrar dos ramas de prueba.

## Relay482 (2026-12-28T17:16:17Z, cloud)
- Sin pasos nuevos de Revit: la corrida `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` sigue en 221 pasos (sobre la copia de prueba, clic en Load Once).
- [ ] Borrar dos ramas de prueba más (la nube no pudo, HTTP 403): `git push origin --delete relay482-P9-77-probe-a relay482-P9-77-probe-b`.
- Siguen abiertos: la decisión de relay412 sobre las 15 tareas que retocan tests, la pregunta de relay478 (P9-75, `or`/`not` en bordes de losa), ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8), borrar las ramas de prueba anteriores.

## Relay483 (2026-12-28T20:35:42Z, cloud)
- Sin pasos nuevos de Revit: la corrida `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` sigue en 221 pasos (sobre la copia de prueba, clic en Load Once).
- Esta vez se tomaron las fases 1, 2 y 5 (las más viejas, sin tocar desde el 9/12) y no se abrieron tareas de seguimiento nuevas: si querés cerrar del todo las tareas que solo retocan tests (pregunta de relay412), contestá en OWNER.md "sí, cerrarlas" o "no, seguir".
- Siguen abiertos: la pregunta de relay478 (P9-75, `or`/`not` en bordes de losa), ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8), borrar las ramas de prueba anteriores.

## Relay484 (2026-12-28T23:12:45Z, cloud)
- Sin pasos nuevos de Revit: la corrida `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` sigue en 221 pasos (sobre la copia de prueba, clic en Load Once).
- Se tomaron las fases 3, 4 y 7 (las más viejas); la fase 4 quedó sin tareas abiertas en el tablero. No se abrieron tareas de seguimiento nuevas. La pregunta de relay412 (cerrar las tareas que solo retocan tests: "sí, cerrarlas" o "no, seguir" en OWNER.md) sigue esperando.
- Siguen abiertos: la pregunta de relay478 (P9-75, `or`/`not` en bordes de losa), ADR0010, ADR0011, 🔒 N21 `-Runs 1`, Blender (fase 8), borrar las ramas de prueba anteriores.

## Relay485 (2026-12-29, cloud)
- No new Revit steps. Still open: 🔒 `pwsh -NoProfile -File scripts/owner-native-session.ps1 -Catalogue` (221 steps, Load Once), N21 run 3, ADR0010/ADR0011, the relay482 probe branches to delete, and the relay412 / relay478 questions.

## Relay486 (2026-12-29, cloud)
- No new Revit steps. Still open: 🔒 `pwsh -NoProfile -File scripts/owner-native-session.ps1 -Catalogue` (221 steps, Load Once), N21 run 3, ADR0010/ADR0011, the relay482 probe branches to delete, and the relay412 / relay478 questions. Phase 5 now has no open board rows.

## Relay487 (2026-12-29, cloud)
- No new Revit steps. Still open: 🔒 `pwsh -NoProfile -File scripts/owner-native-session.ps1 -Catalogue` (221 steps, Load Once), N21 run 3, ADR0010/ADR0011, the relay482 probe branches to delete, and the relay412 / relay478 questions. Phases 3 and 7 now have no open board rows; only about ten rows remain on the whole board, so an answer to relay412 ("sí, cerrarlas" / "no, seguir") decides whether relays keep opening follow-up rows once those run out.

## Relay488 (2026-12-29, cloud)
- No new Revit steps. Still open: 🔒 `pwsh -NoProfile -File scripts/owner-native-session.ps1 -Catalogue` (221 steps, Load Once), N21 run 3, ADR0010/ADR0011, the relay482 probe branches to delete, and the relay412 / relay478 questions. Phases 1 and 6 now have no open board rows; only P10-124 and P10-125 remain. Once they are done, relays will load new roadmap rows that add real capability instead of more test follow-ups, unless you answer relay412 in OWNER.md ("sí, cerrarlas" / "no, seguir").

## Relay489 (2026-12-29, cloud)
- [ ] 🔒 Nuevo en Revit: aberturas rectangulares en muros (`wall_opening.create`). La corrida de prueba ahora tiene 231 pasos (antes 221); el grupo nuevo se llama `aberturas`. Solo sobre la copia de prueba: `git pull` y después `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (clic en Load Once). Tiene que decir `aberturas 10/10` (4 aberturas o repeticiones bien hechas y 6 rechazos esperados). En el modelo: un muro de 4 m en x = 160 m con dos huecos (1000 de ancho de 900 a 2100, y 600 de ancho de 1500 a 2400).
- Hecho en la nube: secciones de edificio opcionales en la documentación por defecto (P4-79) y retoques de tests del MCP (P10-124). Siguen abiertos: N21 run 3, ADR0010/ADR0011, las ramas de prueba de relay482 para borrar y las preguntas de relay412 / relay478. Desde ahora los relays cargan tareas de funciones nuevas reales (una por relay en el catálogo de Revit), no más retoques de tests.

## Relay490 (2026-12-29, cloud)
- Sin pasos nuevos en Revit (la corrida -Catalogue sigue en 231 pasos, pendiente de relay489).
- Hecho en la nube: dos comandos nuevos de solo lectura en la línea de comandos. `graph-query` responde qué depende de qué en el modelo (por ejemplo, qué puertas están en un muro o qué muros cierran un local). `skill-qa` revisa un proyecto con los paquetes de control de calidad (espesores de muro, anchos de puertas y ventanas, locales) y dice si pasa; si una regla importante no se pudo revisar, no lo da por aprobado. Siguen abiertos: N21 run 3, ADR0010/ADR0011, las ramas de prueba de relay482 para borrar y las preguntas de relay412 / relay478.

## Relay491 (2026-12-30, cloud)
- Sin pasos nuevos en Revit (la corrida -Catalogue sigue en 231 pasos).
- Hecho en la nube: tres comandos nuevos en la línea de comandos. `export-obj` guarda el modelo como archivo OBJ, que Blender y Rhino abren sin instalar nada nuestro (en Rhino conviene marcar "Y hacia arriba" al importar). `plan-commands` muestra, sin tocar Revit, la lista exacta de comandos que se mandarían a Revit para construir un proyecto compilado. `analyze-circulation` revisa la circulación (puertas, recorridos, locales alcanzables) de una distribución generada. La ayuda de la línea de comandos ahora lista también `graph-query` y `skill-qa`.
- Opcional, cuando quieras: abrir en Blender un .obj generado con `export-obj` y decir si se ve bien (no bloquea nada).
- Siguen abiertos: N21 run 3, ADR0010/ADR0011, las ramas de prueba de relay482 para borrar y las preguntas de relay412 / relay478.

## Relay492 (2026-12-30, cloud)
- Sin pasos nuevos en Revit (la corrida -Catalogue sigue en 231 pasos).
- Hecho en la nube: (1) el lector de DXF ahora entiende los sombreados (HATCH): si un local está dibujado como sombreado en la capa de locales, `cad-brief` lo toma como ambiente con su área exacta, descontando islas. (2) `doc-update --sections` agrega los cortes de edificio por defecto al plan de actualización de documentación. (3) Todos los comandos que leen un proyecto responden con un error claro si el archivo tiene texto mal formado.
- Opcional, cuando quieras: pasar por `cad-brief` un DXF real de la oficina con locales sombreados y decir si las áreas coinciden (sería la primera prueba con un archivo real; no bloquea nada).
- Siguen abiertos: N21 run 3, ADR0010/ADR0011, las ramas de prueba de relay482 para borrar y las preguntas de relay412 / relay478.

## Relay493 (2026-12-30, cloud)
- Sin pasos nuevos en Revit (la corrida -Catalogue sigue en 231 pasos).
- Hecho en la nube: (1) Claude ya puede consultar el grafo del modelo desde la app (herramienta MCP `graph_query`: qué depende de qué elemento, en qué nivel está, qué lo hospeda). (2) `skill-qa ... --bcf archivo.bcfzip --bcf-timestamp 2026-12-30T00:00:00Z` guarda los problemas del control de calidad como un archivo BCF que se abre en Revit (con un plugin BCF), BIMcollab, Solibri, etc. (3) `export-stl proyecto.json modelo.stl` exporta el modelo para impresión 3D o para abrir en Rhino/Blender (viene "acostado": eje Y hacia arriba).
- Opcional, cuando quieras: abrir un .bcfzip de skill-qa en tu visor BCF y un .stl en un visor 3D, y decir si se ven bien (no bloquea nada).
- Siguen abiertos: N21 run 3, ADR0010/ADR0011, las ramas de prueba de relay482 para borrar y las preguntas de relay412 / relay478.

## Relay494 (2026-12-30, cloud)
- Sin pasos nuevos en Revit (la corrida -Catalogue sigue en 231 pasos).
- Hecho en la nube: (1) `doc-update --sections` ahora también funciona junto con `--probe-dependents` y `--execute`: los cortes de edificio entran en el plan que se ejecuta en Revit, con la misma verificación de huella (sha256) de siempre. (2) El lector de DXF entiende puntos (POINT) y rellenos sólidos (SOLID/TRACE), también dentro de bloques; no cambia nada de lo que ya leía.
- [ ] **Decisión (P1-89):** ¿querés que Claude pueda *exportar archivos* (por ejemplo un .stl) directamente desde la app, vía MCP? Hoy el servidor MCP está armado a propósito para no escribir archivos 3D (decisión de P4-28..P4-31). Opciones: (1) "Sí, permitilo": se habilita para las herramientas que exportan (cambia esas pruebas de diseño); (2) "Sí, pero por la línea de comandos": la app llama al comando `export-stl` empaquetado, sin tocar el diseño del servidor; (3) "No": el servidor MCP sigue solo-lectura y se descarta la tarea. Respondé con el número en OWNER.md o en el chat.
- Siguen abiertos: N21 run 3, ADR0010/ADR0011, las ramas de prueba de relay482 para borrar y las preguntas de relay412 / relay478.

## Relay495 (2026-12-30, cloud)
- Sin pasos nuevos en Revit (la corrida -Catalogue sigue en 231 pasos).
- Hecho en la nube: (1) `validate-change antes.json despues.json salida.json`: revisa solo lo que cambió entre dos versiones del modelo (puertas fuera de su muro, locales despegados de sus muros) y da el mismo resultado que revisar todo. (2) `plan-facade`: ubica las ventanas de una planta generada usando las reglas de un paquete (por ejemplo CABA). (3) `export-stl` y `export-obj` aceptan `--z-up` para que el archivo entre "parado" en Rhino o en un programa de impresión 3D.
- Opcional, cuando quieras: abrir en Rhino un .obj exportado con `--z-up` y decir si queda bien orientado (no bloquea nada).
- Sigue pendiente tu decisión P1-89 (opción 1, 2 o 3, sección Relay494). Siguen abiertos: N21 run 3, ADR0010/ADR0011, las ramas de prueba de relay482 para borrar y las preguntas de relay412 / relay478.

## Relay496 (2026-12-30, cloud)
- No new Revit steps (catalogue run still 231 steps). Still open: P1-89 choice (relay494 options 1/2/3), relay412/relay478 questions, ADR0010/ADR0011, N21 run 3.
- Optional cleanup: the cloud relay could not delete the check-only branch `relay496-P4-82-pincheck` (push --delete was cut off); delete it on GitHub together with the other probe branches.

## Relay497 (2026-12-30, cloud)
- No new Revit steps (catalogue run still 231 steps). Still open: P1-89 choice (relay494 options 1/2/3), relay412/relay478 questions, ADR0010/ADR0011, N21 run 3, probe-branch cleanup (incl. relay496-P4-82-pincheck).
- Optional: if you use MCP in Claude Desktop, after `git pull` re-run `scripts/install-mcp.ps1 -Build` to get the new read-only tool skill_qa (QA of a project against its skill packs).

## Relay498 (2026-12-31, cloud)
- Sin pasos nuevos en Revit (la corrida -Catalogue sigue en 231 pasos).
- Hecho en la nube: (1) `diff-edits --max-affected n`: podés ponerle un tope a cuántos elementos puede tocar un cambio; si se pasa, lo rechaza en vez de armar el plan. (2) El lector de DXF ahora lee más datos de las cotas (punto de clones, ángulo horizontal, rotación del texto, interlineado, punto de anclaje). (3) Se arregló una prueba que fallaba de a ratos en la máquina Mac de GitHub (medía el tiempo una sola vez; ahora toma la mejor de 3 sin aflojar el límite).
- Siguen abiertos: tu decisión P1-89 (opciones 1/2/3 en Relay494), las preguntas de relay412 / relay478, ADR0010/ADR0011, N21 run 3 y borrar las ramas de prueba (incluida relay496-P4-82-pincheck).

## Relay499 (2026-12-31, cloud)
- Sin pasos nuevos en Revit (la corrida -Catalogue sigue en 231 pasos).
- Hecho en la nube: (1) la herramienta MCP `graph_query` ahora acepta `path`: te dice el camino más corto de dependencias entre dos elementos (igual que `graph-query --path` en la consola). (2) La actualización de documentación con dependientes ya acepta las opciones (por ejemplo, cortes por defecto) también al ejecutar, no solo al planear. (3) `analyze-circulation` acepta `--plan-index i` para analizar la alternativa que elijas, igual que `plan-facade`.
- Opcional: si usás MCP en Claude Desktop, después de `git pull` corré `scripts/install-mcp.ps1 -Build` para tener el nuevo parámetro `path` de graph_query.
- Siguen abiertos: tu decisión P1-89 (opciones 1/2/3 en Relay494), las preguntas de relay412 / relay478, ADR0010/ADR0011, N21 run 3 y borrar las ramas de prueba (incluida relay496-P4-82-pincheck).

## Relay500 (2026-12-31, cloud)
- Sin pasos nuevos en Revit (la corrida -Catalogue sigue en 231 pasos).
- Hecho en la nube: (1) `apply-edits --max-affected n`: el mismo tope de `diff-edits`, pero al aplicar; si el cambio toca más elementos que n, lo rechaza sin escribir nada en el proyecto. (2) Pruebas nuevas que fijan cómo `graph-query --path` elige entre caminos empatados y que ignora las autoreferencias (sin cambios de código). (3) La herramienta MCP `skill_qa` ahora explica en su descripción todos sus rechazos y da un mensaje de uso propio (sin mencionar `--bcf`, que no existe en MCP).
- Opcional: si usás MCP en Claude Desktop, después de `git pull` corré `scripts/install-mcp.ps1 -Build` para tener la nueva descripción de skill_qa.
- Siguen abiertos: tu decisión P1-89 (opciones 1/2/3 en Relay494), las preguntas de relay412 / relay478, ADR0010/ADR0011, N21 run 3 y borrar las ramas de prueba (incluida relay496-P4-82-pincheck).

## Relay501 (2026-12-31, cloud)
- Sin pasos nuevos en Revit (la corrida -Catalogue sigue en 231 pasos).
- Hecho en la nube: (1) una prueba nueva del lector DXF confirma que el giro del texto de las cotas se calcula bien aunque los ángulos de la cota no coincidan (sin cambios de código). (2) `plan-facade` y `analyze-circulation` ahora eligen la alternativa de planta (`--plan-index`) con un solo código compartido; el resultado es idéntico al de antes. (3) Otra prueba de tiempos que podía fallar de a ratos en la Mac de GitHub ahora toma la mejor de 3 mediciones, sin aflojar el límite.
- Siguen abiertos: tu decisión P1-89 (opciones 1/2/3 en Relay494), las preguntas de relay412 / relay478, ADR0010/ADR0011, N21 run 3 y borrar las ramas de prueba (incluida relay496-P4-82-pincheck).

## Relay502 (2026-12-31, cloud)
- Sin pasos nuevos en Revit (la corrida -Catalogue sigue en 231 pasos).
- Hecho en la nube: (1) Claude (por MCP) ya puede pedir una vista previa de cambios con `diff_edits`, igual que el comando `diff-edits`, incluido el límite de elementos afectados; solo lee, nunca escribe. (2) `apply-intent` acepta `--max-affected n`: si el cambio tocaría más elementos que n, se niega sin escribir nada. (3) Pruebas nuevas, con valores fijos, de la actualización de documentación con cortes (sin cambios de código).
- Opcional: reinstalar el servidor MCP para tener la herramienta `diff_edits` (`pwsh -File scripts/install-mcp.ps1` si lo usás así).
- Siguen abiertos: tu decisión P1-89 (opciones 1/2/3 en Relay494), las preguntas de relay412 / relay478, ADR0010/ADR0011, N21 run 3 y borrar las ramas de prueba (incluida relay496-P4-82-pincheck).

## Relay503 (2026-12-31)
- [ ] No new Revit steps (catalogue run still 231 steps). Optional: reinstall the MCP server to pick up the new skill_qa description (lone-surrogate clause). Branches relay503-* can be deleted after review.

## Relay504 (2026-12-31)
- [ ] No new Revit steps (catalogue run still 231 steps); no MCP reinstall needed (test-only rows). Branches relay504-* can be deleted after review. Still open: P1-89 choice (1/2/3, relay494), relay412 and relay478 questions, ADR0010/ADR0011, N21 run 3.

## Relay505 (2026-12-31)
- [ ] No new Revit steps (catalogue run still 231 steps); no MCP reinstall needed (test-only rows). Branches relay505-* can be deleted after review, including the temporary red branches relay505-P2-90-redpath and relay505-P2-90-reddep (the cloud relay could not delete them: proxy refused). Still open: P1-89 choice (1/2/3, relay494), relay412 and relay478 questions, ADR0010/ADR0011, N21 run 3.

## Relay506 (2027-01-01)
- [ ] No new Revit steps (catalogue run still 231 steps); optional MCP reinstall (scripts/install-mcp.ps1 -Build) only picks up the test-only skill_qa seam, no behaviour change. Branches relay506-* can be deleted after review, including the temporary mutation branch relay506-P5-86-mutation (the cloud relay could not delete it: proxy refused). FYI (P8-78): IFC import now refuses opening outlines without a spline whose straight segments cross; as a side effect very dense straight openings (more than about 3400 points) are now refused for work instead of read. Still open: P1-89 choice (1/2/3, relay494), relay412 and relay478 questions, ADR0010/ADR0011, N21 run 3.

## Relay507 (2027-01-01)
- [ ] No new Revit steps (catalogue run still 231 steps); no MCP reinstall needed (test-only rows, product unchanged). Branches relay507-* can be deleted after review. Still open: P1-89 choice (1/2/3, relay494), relay412 and relay478 questions, ADR0010/ADR0011, N21 run 3.

## Relay508 (2027-01-01)
- [ ] No new Revit steps (catalogue run still 231 steps); no MCP reinstall needed (test-only rows, product unchanged). Branches relay508-* can be deleted after review.
- [ ] Decision (optional, P5-87): today `skill_qa` with a relative skills_path when the working folder was deleted answers a generic `skill_qa_internal_error`. Proposal: answer a clear `skill_qa_path_invalid` (detail skills_path) instead, like other tools do. Reply in OWNER.md "P5-87: sí" or "P5-87: no"; a yes is a small contract change a relay would make with a test. Still open: P1-89 choice (1/2/3, relay494), relay412 and relay478 questions, ADR0010/ADR0011, N21 run 3.

## Relay509 (2027-01-01)
- [ ] Sin pasos nuevos en Revit (la corrida -Catalogue sigue en 231 pasos); no hace falta reinstalar el MCP (solo pruebas; el producto no cambió, salvo un comentario interno del importador IFC). Las ramas relay509-* se pueden borrar después de revisar. Aviso: una confirmación de la rama relay509-P8-79 quedó firmada como "Claude" en vez de a tu nombre; en main entró todo en una sola confirmación a tu nombre, así que main está limpio; al borrar esa rama desaparece. Siguen abiertos: P1-89 (opciones 1/2/3, relay494), P5-87 sí/no, preguntas de relay412 y relay478, ADR0010/ADR0011, N21 run 3.

## Relay510 (2027-01-01)
- [ ] Sin pasos nuevos en Revit (la corrida -Catalogue sigue en 231 pasos); no hace falta reinstalar el MCP (solo pruebas; el producto no cambió). Las ramas relay510-* se pueden borrar después de revisar, incluidas las cuatro ramas temporales relay510-P2-92-mut-sort-path, relay510-P2-92-mut-sort-closure, relay510-P2-92-mut-dup-path y relay510-P2-92-mut-dup-closure (la nube no pudo borrarlas: el proxy lo rechazó). Siguen abiertos: P1-89 (opciones 1/2/3, relay494), P5-87 sí/no, preguntas de relay412 y relay478, ADR0010/ADR0011, N21 run 3.

## Relay511 (2027-01-01)
- [ ] Sin pasos nuevos en Revit (la corrida -Catalogue sigue en 231 pasos). Cambió el importador IFC (ahora rechaza contornos de aberturas donde un arco de círculo cruza otro tramo); si usás el MCP con IFC, conviene reinstalarlo cuando quieras: `git pull` y `pwsh -NoProfile -File scripts/install-mcp.ps1 -Build`. Las ramas relay511-* se pueden borrar después de revisar. Dato para P5-87: con project_path relativo y carpeta de trabajo borrada la respuesta ya es un rechazo tipado (input_io_error), solo skills_path relativo da error interno. Siguen abiertos: P1-89 (opciones 1/2/3, relay494), P5-87 sí/no, preguntas de relay412 y relay478, ADR0010/ADR0011, N21 run 3.

## Relay512 (2027-01-01)
- [ ] Sin pasos nuevos en Revit (la corrida -Catalogue sigue en 231 pasos); no hace falta reinstalar el MCP (esta vez solo se agregaron pruebas, el producto no cambió). Las ramas relay512-* se pueden borrar después de revisar. Siguen abiertos: P1-89 (opciones 1/2/3, relay494), P5-87 sí/no, preguntas de relay412 y relay478, ADR0010/ADR0011, N21 run 3.

## Relay515 (2027-01-02)
- [ ] Sin pasos nuevos en Revit (la corrida -Catalogue sigue en 231 pasos). Esta vez no se empezó trabajo nuevo: se revisaron e integraron a main las seis tareas que dejaron terminadas las dos sesiones anteriores (se cortaron antes de integrar). Cambió el importador IFC (ahora también rechaza aberturas donde un arco tipo IfcArcIndex cruza otro tramo); si usás el MCP con IFC, conviene reinstalarlo cuando quieras: `git pull` y `pwsh -NoProfile -File scripts/install-mcp.ps1 -Build`. Las ramas relay513-*, relay514-* y relay515-integration se pueden borrar. Siguen abiertos: P1-89 (opciones 1/2/3, relay494), P5-87 sí/no, preguntas de relay412 y relay478, ADR0010/ADR0011, N21 run 3.

## Relay516 (2027-01-02)
- [ ] Nuevo comando de Revit: **wall.attach** (Enlazar parte superior/base de un muro a un techo o losa). La corrida -Catalogue pasa de 231 a 241 pasos (grupo nuevo `enlazar`). Ojo: la función de Revit que usa (Wall.AddAttachment) existe recién desde **Revit 2025.3**. Cuando puedas: `git pull` y `pwsh -NoProfile -File scripts/owner-native-session.ps1 -Catalogue`. En 2025.3 o superior el grupo `enlazar` debería dar 10/10; en tu 2025.2 actual, los pasos at-top, at-top-retry y at-base van a fallar con `attach_api_unavailable` (esperado) y los otros siete deberían pasar. Si querés usarlo desde el MCP, reinstalalo: `pwsh -NoProfile -File scripts/install-mcp.ps1 -Build`. Las ramas relay516-* (incluida relay516-P9-81-red) se pueden borrar. Siguen abiertos: P1-89 (opciones 1/2/3, relay494), P5-87 sí/no, preguntas de relay412 y relay478, ADR0010/ADR0011, N21 run 3.

## Relay517 (2027-01-02)
- [ ] relay517 (2027-01-02T09:08:20Z): nada nuevo para Revit (los pasos siguen en 241). Tres pruebas nuevas, solo de tests (P2-94, P3-103, P4-89); no hace falta reinstalar el MCP. Las ramas relay517-* se pueden borrar. Siguen abiertos: P1-89 (opciones 1/2/3, relay494), P5-87 sí/no, preguntas de relay412 y relay478, ADR0010/ADR0011, N21 run 3, y la corrida -Catalogue de relay516.

## Relay518 (2027-01-02, cloud)
- No new Revit steps (241 unchanged). Optional: the IFC import change P8-82 is picked up by the next `git pull`; no MCP reinstall needed for it. Still open from earlier relays: 🔒 `pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/owner-native-session.ps1 -Catalogue` (Load Once; wall.attach steps need Revit 2025.3+), MCP reinstall for revit_wall_attach, P1-89 choice, relay412/relay478, P5-87, ADR0010/ADR0011, N21 run 3.

## Relay519 (2027-01-02)
- [ ] 🔒 New Revit command foundation.create_slab (losa de fundación). Run it with the usual catalogue session on a test copy: `pwsh -File scripts/owner-native-session.ps1 -Catalogue` (now 247 steps; new group `platea`, 6 steps). The template needs at least one Foundation Slab floor type, otherwise pl-slab answers foundation_slab_type_missing (by design). Report the result file.
- [ ] Reinstall the MCP so Claude Desktop sees revit_foundation_create_slab (and revit_wall_attach from relay516): `pwsh -File scripts/install-mcp.ps1 -Build`, then restart Claude Desktop.
- P1-98 and P7-106 are test-only; nothing to do.
