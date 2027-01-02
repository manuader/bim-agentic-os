# Relay514 worker results (for the integrating relay)

Relay514 (session_014pxpsRCb1V4V7HrW1ve3AG) lost the LOCK to relay515 at 2027-01-02T02:52:49Z: its heartbeat was not refreshed while it waited about 2 h for three background workers. Relay514 did not write main or baton/state after that. The texts below are the workers' proposals for tasks.md, docs/contracts/module-contracts.md and docs/features.json. No independent review has been done by relay514.

Lesson for relays: keep refreshing `last_heartbeat` while workers run (at most every 30 min), for example by polling the workers' CI in a foreground loop that pushes the heartbeat, instead of one blocking wait of 2 h.

## P5-89 — branch relay514-P5-89, head a614fae7

Commits 0a8ef4be (pin, green 53226045035 10/10), 58ed4176 (mutation, red 53231071452 core only at the stdio A pin; core-windows green, skip), a614fae7 (revert, green 53233166907 10/10). 0 failed attempts. Net diff: tests/mcp/SkillQaDeletedCwdStdioTests.cs (new) and 2 lines in tests/mcp/Program.cs (before the P5-88 block).

Board row:

| P5-89 | MCP skill_qa relative project_path under a deleted working directory over the real stdio server (Unix) | ✅ | P5-88 | tests/mcp/SkillQaDeletedCwdStdioTests.cs (new) and its tests/mcp/Program.cs call line (before the P5-88 block); interfaces/mcp/SkillQaTool.cs (mutation and revert only, net unchanged); docs/contracts (new P5-89 section) | real Release Bim.Mcp.dll over stdio: control process (cwd = root) whole skill_qa_pack_unknown line for A (absolute skills_path) and B (both relative), exit 0, stderr empty; deleted-cwd process (temp cwd deleted after initialize answered) whole input_io_error line for A and B, each followed by an absolute-path skill_qa answering the in-process line byte for byte, tools/list lists skill_qa once, exit 0, stdout rest and stderr empty; in-process Handle lines under a deleted cwd equal the stdio lines; Windows skip pinned; mutation red then revert | unit-tested (relay514: pin 0a8ef4be green 53226045035 10/10; mutation 58ed4176 red 53231071452 core at the stdio A pin (skill_qa_path_invalid returned; core-windows green, skip); head a614fae7 green 53233166907 10/10; 0 failed test attempts). Gaps: macOS compiles but does not run; only A is shown red (the runner stops at the first failure); the server's cwd is deleted after initialize, not before the runtime starts; input_io_error still comes from new FileInfo throwing inside BoundedInput's link-test catch. Open question unchanged: typed skill_qa_path_invalid refusal |

Contracts section (after P5-88):

## P5-89 — MCP skill_qa with a relative project_path under a deleted working directory over the real stdio server

- Test only (`tests/mcp/SkillQaDeletedCwdStdioTests.cs`, called in `tests/mcp/Program.cs` right before the P5-88 block); product code net unchanged. Closes the P5-88 gap "in process only, no stdio run".
- Control process (every OS): real Release `Bim.Mcp.dll`, cwd = repository root; `initialize` (8901), then `skill_qa` with relative `project_path` `examples/after.json`, `pack` `["p5-89.absent"]` and (A, 8902) absolute `<root>/skills`, (B, 8903) relative `skills`. Each answers the whole `skill_qa_pack_unknown` line; exit 0; stderr empty.
- Deleted-cwd process (Linux): cwd a fresh temp directory, deleted once `initialize` (8911) answered (checked gone). A (8912) and B (8914) each answer exactly the `input_io_error` line (P5-88 text). After each, a `skill_qa` with absolute paths (8913, 8915) answers the in-process `McpServer.Handle` line byte for byte; `tools/list` (8916) lists `skill_qa` once; on stdin close exit 0, nothing more on stdout, stderr empty. The in-process lines for A and B under a deleted cwd of the test process (restored in a `finally`) equal the stdio lines.
- Windows: SKIP line and one counted check; control process runs. macOS: compiled, not run.
- Discrimination: mutation 58ed4176 (relative `project_path` whose cwd read throws returns `skill_qa_path_invalid`) red 53231071452 on core at the stdio A pin; revert a614fae7 green 53233166907 10/10. 0 failed attempts.
- Gaps: only A shown red; macOS not run; cwd deleted after the runtime started; `input_io_error` depends on `new FileInfo` throwing inside BoundedInput's link-test catch.

features.json: unit-tested.

## P6-123 — branch relay514-P6-123, head b55d07eb

Commits facaf3e8 (test, green 53226064329 10/10; ifc job rerun after "runner lost communication"), 9f5115a5 (mutation, red 53230325116 core/core-windows exactly on the two same-text checks), b55d07eb (revert, empty diff to facaf3e8, green 53233601875 10/10). 0 failed attempts. Only tests/cad/PointPlacedAxisNonFiniteTests.cs changed net.

Board row:

| P6-123 | DXF POINT placed X-axis non-finite skip: same-text full-dump equality shown red by its own mutation; expected dumps carry exact angles | ✅ | P6-122 | tests/cad/PointPlacedAxisNonFiniteTests.cs (extended; same runner line); adapters/cad/Bim.Cad/DxfExploder.cs (mutation and revert only, net unchanged); docs/contracts (new P6-123 section) | the A-masking Shape() is removed: the expected, shifted and reordered dumps compare exact R-form angles computed in the test from the composed map and the unit axis (atan2 in degrees, normalised), with a precondition on their ranges; the same-text equality of two fresh reads (original and shifted) is its own named check and only the first dump is compared with the expected one; repeat-skip message mutation red exactly on the two same-text checks, reverted; head green | unit-tested (relay514: test green 53226064329 10/10 (ifc job rerun after a runner lost communication); mutation 9f5115a5 red 53230325116 core/core-windows exactly on "same text: two fresh reads" and "same text (shifted)"; revert/head b55d07eb green 53233601875 10/10; 0 failed attempts). Gaps: the nested 45 copy's exact angle is platform-dependent (Linux 2.87e-283, Windows 90), so it is pinned against a same-platform computation, not a literal; reader warnings not in the dump |

Contracts section (after P6-122):

## P6-123 — DXF placed POINT axis skip: same-text equality shown red; exact angles in the expected dumps

- Test only (`tests/cad/PointPlacedAxisNonFiniteTests.cs`, same runner line); product code net unchanged. Closes the P6-122 gaps "same-text equality not shown red by its own mutation" and "expected-dump angles range-checked only".
- The A-masking `Shape()` is removed; expected angles computed in the test by the exploder's rule (`atan2(y, x)*180/PI % 360`, normalised to [0, 360)): nested `O>I1:K` from the composed map, plain `P:S` and `P:K` from (cos 315°, sin 315°) and (cos 45°, sin 45°); a precondition checks ranges (nested in [0, 360), plain within 1e-9 of 315 and 45). Dumps compared as whole strings with exact `"R"` angles.
- Same-text equality is its own named check ("same text: two fresh reads …", "same text (shifted): …"); only the first dump is compared with the expected one.
- Evidence: test green 53226064329; mutation 9f5115a5 (static per-process count of placed-POINT skips keyed by source file, line and handle; every second skip's message gets " (repeat)") red 53230325116 core/core-windows exactly on the two same-text checks; revert b55d07eb green 53233601875 10/10. 0 failed attempts.
- Finding: the nested 45 copy's exact angle is platform-dependent (Linux `2.8707597115542475E-283`, Windows `90`), cancellation near 1e308 − 1e308; pinned against a same-platform computation.
- Gaps: nested angle not a cross-platform literal; reader warnings not in the dump; macOS does not run the cad runner.

features.json: `dxf-point-placed-axis-determinism` stays unit-tested; blocker "Nested 45 copy's exact angle is platform-dependent (Linux 2.87e-283, Windows 90), pinned against a same-platform computation; reader warnings not in the dump."; append to scope " P6-123: expected dumps compare exact R-form angles; same-text equality (original and shifted) shown red by a repeat-skip message mutation 53230325116, revert/head green 53233601875 10/10. relay514."

## P8-81 — branch relay514-P8-81, head f1f92a81

Commits 96479ed5 (test, red 53226093333 ifc/ifc-portable windows/macOS on the 2 intended tests), f1f92a81 (feat, green 53228483953 10/10). 0 failed attempts. Files: runtimes/ifc/ifc_import.py (`_outline` adds IfcArcIndex arcs to the crossing chain via new `_arc_index_arc`; docstrings), tests/ifc/test_import_arc_index_crossings.py (new), tests/ifc/test_import_arc_crossings.py (P8-80's "IfcArcIndex arc is bounded" gap pin retired, renamed `test_arcs_of_ellipses_are_still_not_read`, ellipse gap kept), docs/ifc.md (P8-81 paragraph, known-gaps sentences). Reviewer note: the retired gap pin is replaced by a stronger refusal check, not relaxed — confirm in review.

Board row:

| P8-81 | IFC import: crossings of IfcArcIndex arcs in an opening outline refused | ✅ | P8-80 | runtimes/ifc/ifc_import.py (_outline adds IfcArcIndex arcs to the chain via _arc_index_arc; docstrings); tests/ifc/test_import_arc_index_crossings.py (new); tests/ifc/test_import_arc_crossings.py (IfcArcIndex gap pin retired, ellipse gap kept); docs/ifc.md (P8-81 paragraph, known-gaps sentences) | an IfcArbitraryClosedProfileDef whose IfcIndexedPolyCurve holds an IfcArcIndex arc bulging through an IfcLineIndex segment (arc first anticlockwise, lines first clockwise, three quarters over the 0 angle) refused with a typed message naming the crossing and near where; D (both ways) / rounded top / three-quarter circle on its chord bounded with their previous boxes; every existing IFC test and fixture green (ifc and ifc-portable); red first on CI | integration-tested (ifc) (relay514: red 53226093333 on 96479ed5, ifc/ifc-portable windows/macOS on the 2 intended tests; head f1f92a81 green 53228483953 10/10; 0 failed attempts). Refused `whose arc of a circle crosses a straight segment near (0.941124, 0.235281)` (and near (1, 0.5) over the 0 angle), with the SelfIntersect TRUE ending when said; boxes unchanged. Gaps: whole circles and trimmed ellipse arcs still unchecked (ellipse pinned bounded); circle arcs off the profile axis not read; crossings shallower than 0.01% of the size may pass; IfcArcIndex arc crossing another arc or a spline not pinned end to end (same `_crossings` path as P8-80) |

Contracts section (after P8-80):

## P8-81 — Crossings of IfcArcIndex arcs refused in an opening outline

- `tests/ifc/test_import_arc_index_crossings.py` reads openings placed at s 2, h 1 with `Reader.extent`, in IFC4 m and IFC4 mm (IFC2X3 has no IfcIndexedPolyCurve); pins refusal detail and near where (within 1e-3 m) or the box (to 1e-5 m).
- Crossing: points (1, 0), (0.5, 0.5), (0, 0), (1.2, 0.3) as arc (1, 2, 3) then line [3, 4, 1], and as line [1, 4, 3] then arc (3, 2, 1): refused `it has an outline whose arc of a circle crosses a straight segment near (0.941124, 0.235281) m of its profile, though it does not say it intersects itself`. Three quarters of a circle over its 0 angle (points (0.5, 0), (0.5, 1), (0, 0.5), (1.2, 0.5), (1.2, -0.2)): refused near (1, 0.5). With SelfIntersect TRUE all three end with the SelfIntersect TRUE sentence. Before P8-81 the first two were bounded ((2, 3.2), (1, 1.5)).
- Clear outlines keep their boxes: D both ways ((2, 3), (1, 1.5)); rounded top ((2, 3), (1, 2)); three quarters on their chord ((2, 3), (1, 2)).
- How: `_outline` adds ('arc', (centre, radius, (1, 0), (0, 1), start, sweep)) for each IfcArcIndex via `_arc_index_arc` (anticlockwise first→third when the middle point lies on that side, otherwise third→first); `_crossings` reads it as P8-80 arcs. Box pieces unchanged. No persisted format or BIM-IR schema change.
- Evidence: red 96479ed5 (53226093333); head f1f92a81 green (53228483953, 10/10); 0 failed attempts.
- Gaps: whole circles and trimmed ellipse arcs not read; arcs off the profile axis not read; crossings shallower than 0.01% of the size may pass; arc–arc / arc–spline with IfcArcIndex not pinned end to end.

features.json: integration-tested (ifc). Evidence: "P8-81: opening outlines whose IfcIndexedPolyCurve IfcArcIndex arc crosses an IfcLineIndex segment are refused near the crossing (either sense, over the 0 angle, SelfIntersect TRUE wording); non-crossing arc-index outlines keep their boxes; red 53226093333, green 53228483953 (ifc, ifc-portable). relay514."
