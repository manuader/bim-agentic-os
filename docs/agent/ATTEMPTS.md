# Attempts ledger

Maximum three failing attempts per test, each with a distinct recorded hypothesis. Never relax an oracle to obtain green. Intentional TDD red is recorded explicitly. On exhaustion, restore the affected implementation to its last green commit without deleting unrelated work, record a blocker and continue independently. New scope applies prospectively; earlier historical evidence is preserved, not reconstructed as imaginary attempts.

| Test / attempt | Hypothesis | Change | Observed result | Evidence / next action |
| --- | --- | --- | --- | --- |
| legacy-status rejection / 1 (intentional TDD red) | Existing status enum admits legacy implemented claims | Add legacy enum and missing-evidence regressions before production changes | Exit 1: Gate failed to reject legacy-implemented | .bim/status-red.log; change enum and evidence rule |
| capability-state regressions / green | Exact enum and evidence requirement reject false claims | Migrate gate and registry, preserve existing architecture/artifact regressions | Exit 0 | .bim/status-green.log |

| full SDK completion gate / green | Migration preserves all available gates | Run scripts/verify.ps1 using .NET 8 SDK after final allowed-state acceptance tests | Exit 0; 50 core assertions; no native execution claimed | .bim/status-final-verify.log; .bim/verification/20261023T012014276Z |

Initial sandbox-denied write did not modify files or execute tests; approved worktree escalation used subsequently.

The temporary-isolation worker originally numbered its chronological discoveries 1/2/3. They are different individual tests, not three failed attempts at one test. Per-test accounting follows; raw logs are retained in `.bim/temp-isolation-evidence/`.

| Individual test / failing attempts | Hypothesis and change | Result / evidence |
| --- | --- | --- |
| Child temporary directory / 1 intentional red | Inherited host temp escapes evidence; scope TEMP/TMP/TMPDIR inside helper try/finally | Green including child exit7 and parent restoration; temp-green3.log |
| No-Git fixture / 1 | Fixture moved inside checkout discovers ancestor Git; bound discovery to fixture parent | Green without weakening missing-Git oracle |
| Invalid PowerShell syntax fixture / 1 | Absolute ancestor .bim exclusion skips fixture scripts; filter paths relative to checked root | Green, syntax oracle preserved |
| Failed fixture move environment restoration / 1 observed baseline leak | Move outside try leaks ceiling variable; track move and nest finally | Baseline restored=False, corrected restored=True; temp-review-move.log |
| Move reproduction setup / 1 | Missing Stop preference differs from original script; reproduce original error semantics | Second probe reproduces baseline and correction; no fixture created/deleted |
| Full isolated SDK gate / 0 | Check integrated regressions after review fix | Exit0; temp-review-verify.log, verification/20261023T013546572Z |

The CRLF edit guard stopped before writing; it was an edit-precondition failure, not a test attempt. Independent static review accepted commit979c9c1 after the environment-restoration correction. No native model operations were performed by these workers.

Evaluation TDD accounting (each listed case had one intentional failing observation before its correction; no case exhausted three attempts):

| Individual case | Hypothesis / correction | Observed evidence |
| --- | --- | --- |
| Missing evaluator API | Implement typed C# oracle after compile red | Worker evaluation-attempts.md; initial missing-feature compile red |
| Metric test compilation | Enumerate dictionary entries rather than values when reading keys | Test correction only; assertions unchanged |
| Claimed width with unchanged geometry | Compare measured inner-face rectangle and hosted positions | Regression red then green |
| Missing single-command launcher | Implement shared CLI runner and JSON-only stdout | Expected exit2 instead of missing-script exit64 |
| Duplicate width dimension references | Require distinct opposite width walls | Review regression red then green |
| Unrelated opening displacement | Derive movement from host geometry; caller IDs cannot authorize arbitrary changes | Review regression red then green |
| Category drift | Preserve category and host per logical ID | Review regression red then green |
| IFC unsupported masking measured failure | Preserve actual failed criteria while classifying native-only outputs | Review regression red then green |
| Per-element wall/door/dimension values and unknown Room area | Require nullable individual measurements; missing values block | Parameter regressions red then green; 40 synthetic assertions at commit258198e |

Two initial full evaluation gates were interrupted before completion while temporary isolation was being corrected; neither is recorded as passing. Independent read-only review of258198e found the reported oracle issues resolved. Synthetic fixtures establish unit-tested scope only, never backend acceptance.

| Later individual case / failing attempts | Hypothesis / change | Observed result |
| --- | --- | --- |
| Launcher absent environment restoration / 2 | PowerShell coerces null to empty for the .NET setter; remove originally absent Env: entries in finally | Green; launcher success/failure restoration and blocked report persistence covered at4138608 |
| Evidence helper absent environment restoration / 1 intentional red | Earlier tests captured environment after it was already normalized; explicitly unset each variable before success/failure child | Red: absent TEMP became defined; null branch correction green at5af4186; independent review accepted |
| Controller launcher build permission / 1 per backend | Restricted build returned Build FAILED with zero diagnostic errors; rerun identical code with authorized elevated build access | Both launchers built; Revit40blocked, IFC32blocked/8unsupported, exit2 and ProductAcceptance=false. No source change or backend execution; artifacts/evaluation-launcher-result.json |
| Missing after/retry revision tokens / 1 intentional red | Null equality could admit missing revision evidence; require all revision tokens nonempty | Red then43 assertions green; reviewed6bbdda3, root equivalent a4f26ba |
| Controller scoped CLI invocation / 1 | CliDll is a parameter of another integration script, not this evaluator health script; inspect actual signature and pass only Dotnet | Corrected invocation exit0; five CLI checks; no source change |

Controller full gate atf40b7c7 passed50 core/42 evaluator/17 checkpoint assertions and five evaluator CLI checks. The final evaluator-only guard at a4f26ba passed fresh warning-free builds,43 evaluator assertions and five CLI checks. Nine-project dependency vulnerability audit passed. Evidence summary: artifacts/evaluation-engineering-result.json. No full A/B backend acceptance was issued.

## Approved real IFC executor block

User approved Named Pipes and isolated IfcOpenShell LGPL on2026-10-22 (America/Buenos_Aires). Separate worktrees owned the worker and C# bridge; a third agent independently reviewed source. Raw logs are copied to local .bim/ifc-worker-evidence and .bim/ifc-bridge-evidence before archival.

| Individual test / failed attempts | Hypothesis and correction | Observed result |
| --- | --- | --- |
| Actual IFC roundtrip pipeline / 2 including intentional red | Worker absent; then upstream EXPRESS imports undeclared _pytest. Implement worker and pin permissive pytest runtime without disabling EXPRESS | Green21.264s; final four-case controller suite25.986s |
| Shifted opening profile / 2 including intentional red | Volume and nominal bounds did not detect translated opening profile; first CRLF edit missed the source call, then independent opening triangulation applied | Negative rejected; final worker suite green |
| Foreign before.ifc preservation / 1 intentional red | Preflight guarded only room.ifc; guard all named artifacts before authorship | Existing bytes/file set preserved; green |
| Foreign staging preservation / 1 intentional red | Pending file overwrite/cleanup could remove foreign data; exclusive-create and clean only owned staging | Existing pending and model bytes preserved; green |
| Portable missing native outputs / 1 intentional red | IFC-native distinction must leave absent documentation unsupported while preserving measured violations | Existing native regressions retained; portable tests green |
| Process options compile / 2 including intentional missing-API red | Add bounded process port; correct extra parenthesis in root discovery | Release builds green, no oracle change |
| Internal protocol validator / 1 intentional compile red | Extract private validator for malformed/version/check/metric rejection coverage, no public JSON provenance API | Parser rejection coverage green |
| Owned process timeout / 1 intentional compile red | Bound process and stream lifetime, kill only owned process tree | Actual isolated timeout test green |
| Process/check agreement / 1 intentional compile red | A successful process cannot report failed checks or vice versa without rejection | Truth-table and runtime wiring green;58 evaluator assertions |
| Cloud path classification / filesystem diagnosis | OneDrive ancestors have ReparsePoint=true but LinkTarget=null; broad reparse rejection falsely blocks trusted files | Guard actual links/junctions; controller real IFC execution passed on OneDrive. No pre-fix CLI failure is invented |

Official42,827,327-byte wheel was downloaded after initial pip transfer stalled and SHA256 matched PyPI. Metadata/download failures were dependency setup, not passing integration. Worker main pipeline had two failures total; opening regression had two; other named cases one. No individual test exhausted three failures. Reviewer accepted final worker e0ddd09/cb2597b and bridge5d92766/b2170f0/ad32f0d; controller equivalents b5ff122/b060474/551a4e8/cc557dd/03d2a97.

Controller actual IFC result:41 case checks pass,0 fail/blocked,9 unsupported; eight mandatory backend checks pass; backend acceptance true, product acceptance false, exit2. Full engineering gate03d2a97 passed50 core/58 evaluator/17 checkpoint assertions and five CLI checks. Four Python integration tests passed25.986s. Pip check found no broken requirements. Single-run benchmarks/hashes and precise limits are in artifacts/ifc-integration-result.json. No new Revit execution or arbitrary BIM-IR compilation is claimed.

Exact-commit remote verification: e689aaa GitHub run39889181516 succeeded on its first run, including actual Ubuntu IFC tests/enforced portable acceptance, core gate, C# CodeQL and Python CodeQL. No CI failure or retry is invented. Public evidence is artifacts/ifc-ci-result.json; raw generated IFCs remain local.


## Baton / compiler-driven IFC relay —2026-10-23

| Individual case / failures | Hypothesis and change | Evidence |
|---|---|---|
| Baton missing adapter /1 intended red | native coordination absent |28 assertions final and independent review |
| Unauthorized progress update /1 intended red | update bypassed lease | guarded holder requirement; board bytes preserved |
| Tab heading preservation /1 intended red | space-only section boundary | unified heading grammar; unrelated section retained |
| Incomplete lease metadata /1 intended red | update used partial validator | shared full fail-closed validator; malformed timestamps rejected |
| C# IFC packet missing /1 intended red | typed exporter absent |10 contract assertions; Core unchanged |
| Worker request intake missing /1 intended red | execute overload absent | strict prewrite packet validation and actual packets |
| Consecutive revision /1 intended red | after-plan hash omitted committed revision increment | exact C# CommittedAfterJson;7→8→9 and stable identities |
| No-op A/B preflight /1 intended red | created directory before rejecting no-op | reject before mkdir; lowlevel bytes unchanged |
| Corrupt retry metadata /1 intended red | receipt branch skipped persistent-state integrity | exact state/receipt checks; bytes unchanged |
| Corrupt before revision /1 intended red | public revision token not checked | compare r+ExpectedRevision before mutation |
| Actual CLI envelope /1 integration red | strict Disallow parser rejected new undeclared metadata | typed internal fields plus request/native mapping checks; strictness retained |
| Binding validation port /1 intended red | helper absent and null nested payload unsafe |68 evaluator assertions including10 new cases |
| Controller evaluation build /2 restricted failures | MSBuild reference-framework task failed with0errors/0warnings | same source/SDK/TEMP/args passed elevated; complete gate passed. Exact failing OS operation unknown; no source workaround |

No individual case exhausted3failed attempts. Syntax-only unmatched brace and whitespace amendment were edits, not passing backend tests. Worker complete suite10tests93.744s preceded final revision guard; its affected final-source3tests30.107s passed. Controller supersedes this with fresh final-source11tests90.026s, complete engineering gate and actual CLI41pass/0fail/0blocked/9unsupported,8backend checks, exit2/backend=true/product=false. Raw ledgers/logs preserved in ignored .bim/baton/2026-10-23-core-ifc. Native Revit did not execute this relay.

## Native Room A/B (relay2 Codex, recorded by relay3)
- Attempt1: hypothesis fixed Instance field type is valid for Room schedules → AddField ArgumentsInconsistentException, whole Create group rolled back → select fields from GetSchedulableFields by native parameter id (6a9f0ef).
- Attempt2: hypothesis instance DOOR_WIDTH carries the hosted door width → empty/zero instance value masked the type parameter, 47/52 → read populated instance-or-type width (287014c).
- Attempt3: same oracle, fix 287014c → 52/52, 8/8 backend checks, product_acceptance true. Budget 3/3 used for this test; no further blind retry.

## C04 catalogue owner session, headless gate (relay68)
- Attempt1: hypothesis hashtable members read with dot syntax return $null under Set-StrictMode Latest → test-catalogue-session failed on core and core-windows ("property 'Replayed' cannot be found") → optional keys read by index (3c79048). Same oracle then passed on all 8 jobs. Job logs and artifacts are not reachable from the agent session (blob host 403); verify.ps1 now annotates the failing gate with its log tail.

## Relay139 (cloud)
- P1-02 Attempt1: hypothesis a core comment naming the add-in path trips the harness "Core dependency boundary" gate (`runtimes/` in core) → reworded comment (2b1ac32). Attempt2 (review round): spec id literals containing the vendor name trip the same gate → match spec ids by shape (4a51ca6). No test changed.
- P3-02 Attempt1: hypothesis test locals named `args` clash with the implicit top-level-statements `args` (CS0136) → renamed to `values` (6198975). Golden output hash pinned from CI output (regression pin, 9e0884c).
- P8-01: no failed attempts.

### Relay140 (2026-11-03, cloud)
- P6-02: no failed attempts across three rounds (initial, review blockers B1–B4, re-review blockers).
- P7-02 Attempt1 ("64 alternatives differ in total"): hypothesis a 3-room 6x6 brief yields layouts with different totals → wrong, 4 ranked with equal totals (run 41599100287). Attempt2: richer 4-room brief with preferred pairs → wrong, 8 ranked all equal (run 41599597953; small briefs give equal-score mirrored layouts). Attempt3 succeeded: the 64 case uses apartment-2br from seed 0 (run 41600090447). Oracle not relaxed (still ≥2 ranked and ≥2 distinct totals).
- P10-02: no failed attempts; golden zip SHA-256 pinned from CI output (identical on Linux and Windows, run 41602416672).

### Relay141 (2026-11-03, cloud)
- P9-02: no failed attempts (initial and review rounds).
- P5-03 Attempt1 (red push 747f783, run 41615318757): test helper `Check` passed as `Action<bool,string,string>` but called with 2 arguments (compile error, not an oracle failure) → local wrapper with optional detail (2225179). Review round: no failed attempts; qa clear-height default changed 2.5→2.6 as a value fix (CABA minimum), the Program.cs assertion follows the value.
- P2-03 Attempt1: hypothesis a core comment naming the add-in path trips the harness "Core dependency boundary" gate → reworded comment (5f6c382). Review round: no failed attempts.

### Relay142 (2026-11-03, cloud)
- P4-02 Attempt1 (run 41634179122, ee2de53, native-build only): hypothesis `Point2` is a reference type → wrong, it is a struct; optional `Point2?` did not convert (CS1503) → unwrapped with `is { } x` patterns (70941f9). Review round: no failed attempts.
- P3-03: no failed attempts in the first round. Review round Attempt1 (run 41637892756, a033b62): new test local `again` clashed with an existing method-level local (CS0136) → renamed (79c2457, valid red 41639513716).
- P8-04: no failed attempts (initial and review rounds); golden SHA-256 values unchanged by review fixes, equal on Linux and Windows.

### Relay144 (2026-11-03, cloud)
- P1-05 Attempt1 (run 41661234606, 48c21ae, native-build only): hypothesis the core typed-value record names are free in the native compile → wrong, `IntegerParameterValue` clashes with `Autodesk.Revit.DB.IntegerParameterValue`; renamed the seven records to `*ValueArg` (76082c4, green 41662074736). Review round: no failed attempts.
- P6-04 Attempt1 (run 41662294013, 3ca8990): CS7036 — a bulk replace of ", -1, " also dropped the segment-index argument of one Register call → restored (76f48e7). Attempt2 (run 41663209845, 76f48e7): "dxf west wall" expectation copied the north wall ratio 5600/6000; the correct hand value is 3600/4000 = 0.9, which the code returned → expectation corrected, still exact (1de790e). Review round Attempt1 (run 41671381838, b1e8271): CS1061, `FinalWall.MergedSharedFace` property missing → added (7c80bc0).
- P7-03: no failed attempts. Review round: the canonical JSON SHA-256 pin was pushed with a PENDING placeholder to read the digest from CI annotations (run 41674359546; same digest on Linux and Windows), then pinned (f4895e2) — a deliberate read, not an oracle change.

### Relay145 (2026-11-03, cloud)
- P1-06 Attempt1 (run 41694113303, 25be556, Linux only): hypothesis the journal.read wire client in the test's pwsh reaches the fake pipe under .NET's Unix pipe path → wrong, pwsh fixes the CoreFxPipe path before the test sets TMPDIR; off Windows the client now connects to `<temp>/CoreFxPipe_<name>` directly with retry (833b8d2, green 41695576582). Review round Attempt1 (run 41703771852, 943dc87): the test row filter `recorte*` also matched the existing `recorte activo` row → filter `recorte:*`/`origen:*`; code unchanged (6316dac, green 41704794976).
- P5-06 Attempt1 (run 41691025636, 3193351): the S5 assertion looked for the literal "to confirm" in the dormitorio citation, which the owner's confirmation removes → assertion now checks dormitorio/bedroom say "confirmed by the owner" and escritorio/estudio/biblioteca still say "to confirm" (new truth, not relaxed; f526353). Review round: no failed attempts.
- P10-05, P2-04: no failed attempts (initial and two review rounds for P2-04; a cancelled macOS ifc-portable job was re-run, not a failure).

### Relay147 (2026-11-04, cloud)
- P8-05 Attempt1 (run 41736950234, 3de74ab): hypothesis IfcMappedItem geometry is MappingTarget ∘ inverse(MappingOrigin) (ISO 10303-43 mapped_item reading) → wrong against the IfcOpenShell 0.9.0.post1 kernel, which composes target ∘ origin (world y 7..11 vs importer 5..9). Non-identity MappingOrigin is now reported unsupported_representation instead of guessed; identity-origin mapped walls stay exact and kernel-checked (1e61958, green 41738076157). The test's expectation for that ambiguous case changed from imported to unsupported (narrower, not a relaxed check). Review round: no failed attempts.
- P3-04: no failed attempts (initial red 41736650256 from a NotImplementedException stub; an earlier compile red 41735421446 from an unused test helper, removed in a test-only commit). Review round added tests only against the reviewed implementation (green 41743664466; a sound implementation cannot go red on them).
- P9-06 (not merged; duplicate of the owner chat's chat-materials-types): Attempt1 (run 41736758909): a core comment naming the vendor namespace tripped the harness core-boundary gate → reworded (bbf4049). Review round: no failed attempts.

### Relay148 (2026-11-04, cloud)
- P4-03: no failed attempts. Reds from NotImplementedException stubs (41751742782) and from stricter review oracles (41755088266, 41760520985), each followed by one green fix (41752470200, 41755567519, 41761011983). Second review round replaced a minimality check that restated the implementation's own rule with a strict content-differs oracle (stronger, not relaxed).
- P6-05: no failed attempts. A first red 41751195235 was a test compile error (Point2 in both Bim.Cad and Bim.Core; alias added in the test), not an attempt. Assertion reds 41752281978, 41756681420, 41761968917 each followed by one green (41752953004, 41756968524, 41762098208). One existing expectation changed with the review's sign rule: "Comedor -12 m²" → "Comedor: -12 m²" (a spaced dash is now a separator, per review blocker).
- P7-04: no failed attempts (red 41751286259 → green 41752337010; review red 41758412039 → green 41758872020). Two own earlier expectations changed with new review rules (unreachable dry room also fails circulation_passage; two-level case now Valid with soft circulation_unsupported).

### Relay149 (2026-11-04, cloud)
- P10-04 Attempt1 (run 41771209622, 1697a7d): hypothesis PowerShell can call the generic JsonSerializer.Serialize with one argument → wrong ("Cannot find an overload for 'Serialize'") → ConvertTo-Json -InputObject -Compress (green 41771650673). An earlier run 41770168338 did not reach the test (verify.ps1 hook missing; a literal private-key header tripped the credential scan) — not an attempt. Review round: 0 attempts (red 41773123609 → green 41773791843).
- P2-05 Attempt1 (run 41770982087, 77eb478): hypothesis a core comment naming the native executor path is harmless → wrong, the harness core-boundary scan rejects any core source mentioning runtimes/ → comment reworded (green 41771382126). Review round: 0 attempts (red 41774729673 → green 41775145810).
- P5-05: no failed attempts in the first round (red 41770682412 → green 41771404693). Review round Attempt1 (run 41776470479, a057b80): the trace test still expected pack version 1.0.0 after the bump to 1.1.0 → expectation updated (2fecab7, green 41777099861); no bound relaxed.

### Relay150 (2026-11-04, cloud)
- P1-07: no failed attempts (red 41783202390 → green 41786172875; review red 41788320098 → green 41789389908). Two own slips, not hypotheses: CS8604 from a cross-partial static initializer (41783994697) and reused JSON nodes in a test helper (41785135196).
- P9-04: no failed attempts (red 41782777772 → green 41783619497; review red 41790838549 → green 41792117807).
- P8-07 Attempt1 (run 41795229811, 9ecdfe6): hypothesis the test validator's outward-face check can use one centroid for the whole wall mesh → wrong once a full-height door splits the wall into separate closed pieces → the validator checks each connected piece against its own centroid (stricter; a flipped face in a two-box mesh is still caught), green 41796553365/41797924226. Earlier red 41782803843 intended; 41783906713 was an unstaged test edit.

### Relay151 (2026-11-04, cloud)
- P4-04: no failed attempts (red 41804430030 → green 41805667983; review red 41808247828 → green 41809487719). One compile slip (checker passed as Action without the optional detail argument, run 41803509993), not an attempt.
- P6-06: no failed attempts (red 41804007889 → green 41806106763; review red 41810785252 → green 41811167558; second review red 41815426981 → green 41815912317). One fixture slip (999 comment outside any section, run 41805207603). Review correction, not a relaxation: the original oracle expected non-constant ATTDEF defaults to be drawn through inserts; AutoCAD never draws them, so the expectation was replaced by the stricter "no room from an ATTRIB-less tag" checks.
- P7-05 Attempt1 (run 41813323962, 7c4aa29): hypothesis exact never-undershoot whole-mm sizing could compare required area directly; failed because the pack's 0.1 is stored as a slightly larger double (2.4000000000000004 m² → 2.401 m). Fix a1dc1af: width test uses the same 1e-12 relative slack as the post-placement check (oracle uses 1e-12 too, far tighter than P5-02's 1e-9). Green 41814107348; final round red 41816874404 → green 41817395508. The earlier area_m2<=5 applies_if expectation changed with the review rule (an evaluable unmet condition drops the rule, as P5-02).

### Relay152 (2026-11-04, cloud)
- P2-06 Attempt1 (run 41826859979, 717f695): hypothesis the chain-refusal checks could compare the full `code#entry@detail` string and a digit-only GUID would exercise the canonical-case check → wrong on both counts (the helper appended the detail; upper-casing digits changes nothing) → checks compare code + entry, case check uses a lettered id and now expects exactly provenance_not_canonical (stricter). Green 41828338507; review round red 41830562019 → green 41830824151, 0 attempts.
- P10-06: no failed attempts (red 41826892892 → green 41828339068; review red 41832627501 → green 41833656639). One compile slip (two-argument check vs Action<bool,string,string>, run 41825543973).
- P5-04: no failed attempts (red 41825281521 → green 41826002911; review red 41835551718 → green 41836125195/41837332397). One compile slip (int? Storey used by the old fill, run 41835153795).

### Relay153 (2026-11-04, cloud)
- P1-08: no failed attempts (red 41843728108 → green 41845412339; review red 41853561811 → green 41854608933). One harness slip (MCP test reused a JSON node across two calls, run 41844723828), not an attempt.
- P8-06 Attempt1 (run 41846579340, 16e41b8): hypothesis arcs reach rhino3dm as ArcCurve → wrong, rhino3dm 8.17 stores arcs/circles added through Objects.AddArc/AddCircle as rational NurbsCurve → arcs recognised by shape (ArcCurve, or degree ≥2 NURBS that is a level circular arc on 33 samples). Green 41847657825. Review rounds red 41858210496 → green 41861079576/41862605911; red 41873773325 → green 41875504076 (0 attempts). Slips: test used a second bim_rhino module copy (41844495904), ArcCurve constructor missing (41845441176), rhino3dm segfault exit 139 once (41871976938; run.py now runs the suite in a child process with faulthandler). Integration run 41882159923 hit the same rhino3dm segfault in the block-definition test construction (InstanceDefinitions.Add after a model with a block was written in the same process; probe 41888222643) → each block file is built in its own child process, assertions stricter, 50-construction stability test; green twice 41889889497 (0 attempts, test construction only).
- P9-07: no failed attempts (red 41845762559 → green 41847684744; review red 41850833106 → green 41851839555; re-review red 41869343965 → green 41870326635). Compile slips: nullable warning in the red stub and missing ExtrusionRoof.ExtrusionStart/End in the 2025 API (run 41844805513); order check + JSON node reuse in tests (41846750236).

### Relay155 (2026-11-04, cloud)
- P4-05: no failed attempts (red 41902544798 → green 41904414374; review red 41913071671 → green 41917253830).
- P6-07 Attempt1 (run 41904029640, 4846ba3): hypothesis the CLI verbs only need the Bim.Cad project reference → wrong, scripts/package.ps1 copies a fixed source list without adapters/cad/Bim.Cad (CS0234 in packaging-reproducible) → added to package sources (5bdad8e), green 41905973151. Review red 41918971069 → green 41920420097 (0 attempts; the new cli/Bim.Cad.dll package requirement is a regression guard, it could not go red first).
- P7-06: build slip (run 41904526611, nullable warnings under --warnaserror), not an attempt. Attempt1 (run 41907009597): hypothesis every ranked prototype plan compiles through IntentCompiler with 0.15 m walls → false, TwoBedroom 8.66x20 alt 3 has a 2.66 cm stagger refused as wall_clash (diagnostic run 41908754385) → such plans are an explicit typed refusal, independent stagger finder in the test, other prototypes must pass every check; green 41910638575.

### Relay156 (2026-11-04/05, cloud)
- P2-07: no failed attempts (red 41930130294 → green 41931899995; review red 41933672582 → green 41934750332). One compile slip (CS0136 shadowed `steps` local, run 41931282202), not an attempt.
- P5-07: no failed attempts (red 41929913861 → green 41931202221; review red 41935947819 → green 41937157242).
- P10-07: no failed attempts (red 41929591249 → green 41930792081; review red 41938591628 → green 41938674297).

### Relay157 (2026-11-05, cloud)
- P1-09 Attempt1 (run 41952461590, 262a028): hypothesis nearest-first global pairing maps every copy to its source → wrong when all copies are 0.5 mm off (a source is stranded after its nearest copy is taken by a neighbour) → nearest-first plus augmenting paths (bipartite match within 1 mm), green 41953640792. Reds 41945946857/41946946583/41948185837 (stubs) and review red 41951385049 were intended.
- P3-05 Attempt1 (run 41946548655, 78784b7): hypothesis edited elements can be serialized before validity checks → wrong, System.Text.Json throws on NaN before the invalid_ir refusal → checks moved before serialization, green 41947771055; review red 41955010456 → green 41956142359.
- P9-09: no failed attempts (red 41945858175 → green 41946817036; review red 41957340069 → green 41959286079). One slip (schema placeholder @5@ for @4@, run 41958353461), not an attempt.

### Relay159 (2026-11-05, cloud)
- P4-06: no failed attempts (red 41965712152 → green 41966585544; review red 41973671243 → green 41974540346). One compile slip in test code (CS0165, run 41964999967), not an attempt.
- P6-09: no failed attempts (red 41965721659 → green 41966656787; review red 41968502384 → green 41969132742). One syntax slip (run 41965047303), not an attempt; baseline digest probe 41968339713 on throwaway branch relay159-P6-09-baseline.
- P7-07: no failed attempts (red 41965200434 → green 41965816230; review red 41971196839 → green 41972006351). One invalid red (test helper generic constraint, run 41970416543), not an attempt.

### Relay160 (2026-11-05, cloud)
- P2-08 Attempt1 (run 41986782413, 19cd27a): hypothesis the existing MCP test pins the core tool list from the injected catalogue only → wrong, tests/mcp/Program.cs:133 hard-codes the core tool names → mirror_drift added to that expected list (oracle not relaxed), green 41987958037; review red 41989771640 → green 41989880727. Compile slip in the first red (41984282875), not an attempt.
- P5-08: no failed attempts (red 41983932849 → green 41985065469; review red 41991496133 → green 41991684029).
- P10-09: no failed attempts (red 41983890324 compile red → green 41984918492, one compile slip 41984050644 (test locals clashing with top-level names), not an attempt; review red 41993013697 → green 41993168316).

### Relay161 (2026-11-05, cloud)
- P1-10: no failed test attempts (red 42000494415 → green 42001156947; review red 42005842348 → green 42007394205). Compile slips, not attempts: top-level name clash in tests/mcp (41999434457), doubled quote in a description (42005209599), pattern variable collision (42006756913).
- P3-06: no failed attempts (red 41998448544 → green 41999504722; review red 42009289955 → green 42010080321).
- P8-08 Attempt1 (run 42000960012, 18620b7): hypothesis the validator anchors a duplicate GlobalId on the first instance (the wall) → wrong, the anchor is the door on ubuntu/windows and the wall on macOS → test accepts either duplicate and still requires unique_rule, IfcRoot.UR1 and both STEP ids; green 42002056141. Review red 42012119306 → green 42012222589 (0 attempts).

### Relay162 (2026-11-05, cloud)
- P4-07: no failed attempts (red 42023285220 → green 42024173720; review red 42029523294 → green 42030387084). One compile slip in test code (`.Count` on an array, run 42028762984), not an attempt.
- P6-08: no failed attempts (red 42023139520 compile red → green 42024176366; review red 42033774848 → green 42034941467). One invalid fixture (all-Cyrillic labels are not extracted by P6-05, run 42032518982), replaced by Latin+non-ASCII labels; not an attempt (gap → P6-11).
- P7-08: no failed attempts (diagnostic digest run 42022995164, reverted; red 42024783818 compile red → green 42025388127/42026612209; review red 42037618668 → green 42038221886).

### Relay164 (2026-11-05, cloud)
- P2-09: no failed attempts (red 42050267331 → green 42053306609; review red 42057004079 → green 42059574519).
- P5-09: red 42050527620 → green 42051621858; review red 42061959924. Attempt1 (run 42062766941, a55d8a2): hypothesis the static "pin writes only through an exclusive create" check tripped on a new comment naming `SkillLockFile.Write` → confirmed, comment reworded, check unchanged; green 42063596832.
- P10-08: red 42050344726 → green 42051827079; review red 42067515495. Attempt1 (run 42068613144, db392f39): relative-path test saw a non-zero `$LASTEXITCODE` although outputs landed correctly; hypothesis the script ended without `exit 0` so in-process callers read a stale exit code → confirmed; green 42070078862.

### Relay166 (2026-11-05, cloud)
- P9-06: no failed attempts (red 42079534722 → green 42081753813; review red 42088743974 → green 42088830631).
- P1-11 Attempt1 (run 42083809945, 6537406): hypothesis the fake save_copy handler can reuse `$sha` for the copy hash → wrong, `$sha` is the request hash the receipt echoes, so the real-CLI pass got response_invalid; renamed `$copySha`, green 42084994501. Review red 42091583347 → green 42092176694, no further attempts.
- P3-07: no failed attempts (compile slip 42079678269 — test locals clashing with enclosing names, not an attempt; red 42081207010 → green 42082226772; review red 42094495789 → green 42095406642).

### Relay168 (2026-11-09, cloud)
- P4-08: no failed attempts (red 42660367951 → green 42662042513; review red 42680566316 → green 42682045940).
- P6-11: no failed attempts (red 42660083366, pin capture 42662381263 → green 42665024555 after a re-run of an unrelated flaky `pipe_io_error` in the real-CLI one-run test; review red 42669852315, then 42672669522 after the first red drawing could not show the blocker (stray texts only inside vocabulary rooms) — a test-design correction, not an attempt; main baseline via probe branch run 42672673209 (deleted); green 42674160689).
- P7-10: no failed attempts (relay167 pin capture 42107977912; red 42660034271 → green 42662455732; review red 42684396478 → green 42687195714).

### Relay169 (2026-11-09, cloud)
- P2-10: no failed attempts (red 42698245612 → green 42700577456; review tests-only 42707806711 green).
- P5-10: no failed attempts (compile slip 42697907201 — missing constants, not an attempt; red 42699789308 → green 42702120305; review red 42710926268 → green 42713067042 after re-running the flaky ubuntu real-CLI one-run `pipe_io_error` at step 68).
- P10-10: red 42697985017 → green 42701261565 (ubuntu catalogue-session-cli flake re-run). Review: red 42717484448; attempt 1 failed (42717670869, windows) — hypothesis "TEMP/TMP pointing at a missing folder makes the installer refuse staging_temp_invalid" disproved: the child pwsh recreates a missing TEMP on Windows; corrected the test to point temp at a file on both OSes and keep the missing-folder case Unix-only → green 42720517108.

### Relay171 (2026-11-10, cloud)
- P8-09 Attempt1 (run 42733151269, 3748258): `test_millimetre_writer_output_with_openings` — hypothesis the millimetre copy of the writer file is faithful → wrong, the test's copy dropped the user strings so the space's wall dependencies were legitimately missing; the copy now carries the user strings (oracle unchanged: dependencies and geometry still compared in full). Review round: no failed attempts.
- P9-08 Attempt1 (1e389ef): tests/revit-commands/CatalogueModify.cs pins the exact destructive set; document.save_as was made destructive without extending the pin → pin extended (3a2a192), stricter not relaxed. Review round: one compile slip (unescaped '\' literal, 3515dbe), no failed attempts. macOS "Build CLI and bounded CLI input tests" step failed twice without annotation and passed on rerun (flaky, also seen on relay171-P1-12).
- P1-12: no failed attempts (one compile slip in the review red push, d98b7da).

### Relay174 (2026-11-10, cloud)
- P1-13 Attempt1 (bd8579e, run 42760194205): implementation commit failed in core/core-windows — hypothesis "the new test file has a syntax error, the implementation is fine" held (missing ')' at ElementQueryCursor.cs:187; Bim.Core and native-build compiled) → 683d49d green. Review round: no failed attempts (macOS "Bounded CLI input tests" failed without annotation on the red run and passed on green — known flake).
- P3-08 Attempt1 (44051f1, run 42766092936, macOS): 8-process race test expected exactly one success without --expected-revision — wrong expectation, a late run legitimately read head 1 and committed revision 2; all racers now pass --expected-revision 0 (still catches the original replay bug) → 0f00dec green. Oracle not relaxed: exactly one success, others stale_head/store_unavailable, one journal line.
- P4-09 Attempt1 (review round): add-in missing-target gone case — the test fake refused already-sent deletes as missing instead of replaying them from their receipt; fake now replays known operation ids first → d98ecb7 green.


### Relay176 (2026-11-10, cloud)
- P6-10 Attempt1 (63fd010, run 42782411285): implementation assumed complete — failed in core/core-windows on a --warnaserror nullability warning (BriefTextSource?[] vs IReadOnlyList<BriefTextSource>, CadPlanBriefCommand.cs:206); null sources now refused explicitly → 2b08a1a green. Two earlier red pushes were a missing registration line and a CS0165 test compile slip (not attempts). Review round Attempt1 (3c657b1, run 42795654406): dangling-symlink output test crashed the harness — the shared refusal helper's File.Exists is true for a dangling link on Unix and then read it; test now checks the refusal without the helper (CLI unchanged) → 0fc0fde green.
- P7-09 Attempt1 (30be42b, run 42780139519): packaging failed CS0246 PrototypeRequest — hypothesis "scripts/package.ps1 source list lacks core/Bim.Generative" held → d542fb4 green. Review round: no failed attempts against the implementation; the outside-repo test first copied the CLI under TMPDIR, which verify.ps1 points inside the checkout — test revised to pick a temp root with no global.json above it (oracle unchanged).
- P5-11: no failed attempts (red 42787338649 → green 42788507940; review red 42803818216 → green 42805199628).
- P2-11: not started — blocked by the P2-06 ledger format (ADR0010 proposed); no attempts.

### Relay178 (2026-11-10, cloud)
- P10-11: no failed attempts (red 42811823793 → green 42812956696; review red 42827752441 → green 42829463239; the new core audit tests were not reached in the red run because verify.ps1 stops at the cli-inputs gate first — they pass in green).
- P3-09: no failed attempts (one --warnaserror CS8619 compile slip 42813987277 and one CS0219 slip 42831824415, not attempts; red 42812044156 → green 42815451044; review red 42833038699 → green 42834677864). Oracle scoped, not relaxed: byte identity with Compiler.Diff(compile(before), compile(after)) is impossible when a create sorts before a survivor because P3-05 appends creates (confirmed by independent review); the tests pin the strongest holding oracle both ways and P3-10 is filed for full identity.
- P1-15 Attempt1 (review round, CLI --all walls check): hypothesis "the original document path is current" → wrong, the earlier c-save step re-pointed the fake add-in to its copy (document_conflict); fixed by naming the copy. Build-only issues, not attempts: JsonNode.Also on DeepClone (compile), analyzer AD0001 crash under --warnaserror bisected to JsonObject creations inside a tuple array (built from JSON text instead), shared args node "already has a parent" (cloned). NIT 5 keeps `explicit_process_pipe_required` because an existing test pins it (field + detail now name the extra argument).
- P9-03: not started — ADR0011 (guarded free path) written proposed; no attempts.

### Relay181 (2026-11-10, cloud)
- P4-10: no failed attempts (red 42850465603 → green 42851792519; review red 42859559692 → green 42860615743). Probe-mode refusal envelope uses field/detail consistently; plain-mode P4-08 envelope deliberately unchanged.
- P1-14: no failed attempts (red 42850218024 → green 42853259446; review red 42863458581 → green 42864247011). Build slips, not attempts: missing journal.read wire invoker in one in-process scenario; P1-12 catalogue-report e2e scenarios needed their own owner-enabled-roots file (tests/cli/catalogue-report-record.ps1).
- P2-12: no failed attempts (red 42851415073 → green 42853024289; review red 42867411286 → green 42869190717, its ubuntu job hit the known step-68 pipe_io_error flake, windows reached and failed the new checks). Compile slip 42849933652: name MirrorDriftAdopt already taken (CS0101) → MirrorDriftAdoptCommit.

### Relay183 (2026-11-10, cloud)
- P5-13: 1 failed attempt on "stricter pack, every bedroom ≥ X" (red 42880542772 → intermediate 42881706636 → green 42882779700; review red 42889236815 → green 42889460850). Hypothesis 1: a 3.5 m bedroom side is feasible on the 12x12 lot — false, planner search ended at 3.46 m. Hypothesis 2 (passed): 3.2 m (10.24 m²) is feasible and still stricter than every P5-11 bedroom (short sides 2.61–2.99 m). Oracle unchanged; only the test pack value moved. Side² above the programme maximum is now a typed refusal (review).
- P6-12: no failed attempts (red 42882221368 → green 42884390488; review green 42891766974). Test-only compile slip 42880271526 (out var after &&).
- P7-11: no failed attempts (red 42880375102 → green 42882133062; review green 42894097712). Linux core needed 3 job reruns on the unrelated catalogue-session-cli `revit-command --all` pipe_io_error flake (also on relay181-P2-12 and relay183-P6-12 red) → new task P1-19.

### Relay184 (2026-11-10, cloud)
- P3-10: no failed attempts (red 42900155912 → green 42900943413; review green 42915932076).
- P10-12: 1 failed attempt on the tests/mcp build (runs 42900288056, 42900538507). Hypothesis: Roslyn AD0001 (UseCollectionInitializerDiagnosticAnalyzer crash) on `new JsonArray()` inside a tuple in an implicitly typed array → replaced with a local function parsing JSON text → green 42902992456 (confirmed). Red evidence from test-only branch relay184-P10-12-red 42905599580 (tools/list assertion). Review green 42913047401.
- P4-11: 2 failed attempts. 1 (42902715951): test-side strict mode `.Count` on an empty function result → `@(...)`. 2 (42903460434): step code piped `Get-CatalogueList` output (one list object) so empty dependents counted 1 → assign then enumerate. Green 42904609025. Review (1 blocker: blanket acceptance of untracked section dependents) red 42909552877 → green 42909679196 (Linux core rerun once on the P1-19 `revit-command --all` pipe_io_error flake).

### Relay185 (2026-11-10/11, cloud)
- P1-19: 1 failed attempt (run 42928840973, head ef4a429). Hypothesis: a 2000-request fake-server budget suffices for 200 stress runs — wrong (11 walls × 200 runs ≈ 2200 page requests), the server stopped at its limit and run ~170 got pipe_connect_timeout on Linux and Windows; no pipe_io_error before that → budget 5000, later computed as 1000 + runs × 20 → green 42930825232. Red evidence 42927364048 (1/50 runs pipe_io_error without the fix). Review green 42935480549.
- P2-13: no failed attempts (red 42927683523 → green 42930250939; one core run 42928615491 failed only on the then-unfixed P1-19 flake and was re-triggered). Review red 42933487880 → green 42933556749.
- P6-13: no failed attempts (red 42927416675 = pinned-digest placeholder → green 42929293306; review green 42937560412).

### Relay186 (2026-11-11, cloud)
- P5-12: no failed attempts (red 42942656762 → placeholder-pin read 42943922405 → green 42945770818; review placeholder-pin read 42948017660 → green 42949856832).
- P7-13: no failed attempts (red 42942742275 → green 42943881517; review red 42951916888 → green 42952935652).
- P3-11: no failed attempts (red 42942878532 → green 42944305451; review green 42954721581).

### Relay187 (2026-11-11, cloud)
- P1-17: 3 failed attempts, distinct causes, oracle unchanged — (1) run 42963271303: stray `}` after the try/finally → `using var` refactor (compile error); (2) run 42963748659: core-windows IOException "Pipe is broken" on close-without-reply — StreamWriter dispose flush on a broken Windows pipe; fixed by writing the identical bytes directly (behaviour change: Windows close-without-reply is now no_response, was pipe_io_error); (3) run 42972140451: CS0128 local name clash in tests/plan-to-commands/PlanRunnerTests.cs; renamed. Red 42962679193 → green 42964972283; review red 42971664563 → green 42972760593.
- P4-12: no failed attempts (red 42962945423 → green 42963892631; review red 42968757425 → green 42969538210).
- P10-13: 1 failed attempt — run 42963261965: core-windows package-verify refused the extracted archive as sbom_mismatch (non-canonical); hypothesis FileVersionInfo depends on the Windows file-version API/path; versions now read from assembly bytes via System.Reflection.Metadata. Red 42962728184 → green 42966315083; review red 42974651912 → green 42974975958.

### Relay188 (2026-11-11, cloud)
- P1-16: 2 failed attempts, distinct causes, oracle unchanged — (1) run 42984292322 (b9da113): ubuntu fake-pipe parity check threw ArgumentOutOfRangeException, Unix socket path > 108 chars under verify.ps1's long TMPDIR; TMPDIR pointed at /tmp for that section (restored in finally) → green 42986703668; (2) run 42996302277 (468707c): page-cap byte check called Direct(...) before reading the "exactly 1000 sent" counter, counting Direct's own requests; count taken first → green 42997716419. Red 42983336938; review red 42994986316.
- P2-14: no failed attempts (red 42983599263 = deliberately inverted second-drift check → green 42985259803; review hardening green 42999991673).
- P6-14: no failed attempts (red 42983360377 → green 42984926046; review placeholder-pin red 42989848662 → green 42992146562).

### Relay190 (2026-11-11, cloud)
- P7-12: no failed attempts (red 43007834744 → green 43009419027; review red 43013468121 → green 43014850081).
- P3-12: no failed attempts (red 43007872834 → green 43009808461; review tests already green 43017474972, no red because behaviour was already correct).
- P5-14: no failed attempts (red 43007881318 compile → placeholder-pin red 43008867735 → green 43010911469; review red 43020311373 compile → green 43021645045).

### Relay191 (2026-11-11, cloud)
- P4-13: 1 failed attempt, oracle unchanged — run 43043459838 (f1e2a2e): review-round test compile error, a text replacement also rewrote the `From` helper's own definition (self-call with 3 arguments); fixed in 879bfa5 → valid red 43044249333 → green 43045934229. First round red 43033957185 → green 43036029825.
- P2-15: no failed attempts (red 43033953076 → green 43035023695; review tests green 43048882203, no red because the behaviour was already correct).
- P10-14: 3 failed attempts on distinct tests/causes, oracle unchanged — (1) run 43036494962 (67153ea): test line selector `"name": "Beta.Core"` also matched the assembly line; selector anchored to the reference line; (2) run 43052859027 (ceeaa0e): review-round red masked later assertions because the test wrote VERSION before creating the package folder; folder created first → clean red 43054876471; (3) run 43054937163 (c5496d4): tests/packaging/test-install-addin.ps1 synthetic `revit/Bim.Revit.dll` had no deps.json and the new first-party rule refused it as sbom_unattributed; fixture given the deps.json a real build emits (rule not weakened) → green 43058280336.

### Relay192 (2026-11-11, cloud)
- P1-20: no failed attempts (red 43073359788 → green 43075435525; review red 43083652387 = contract-doc check for the new ClientSide codes → green 43086519631).
- P2-16: no failed attempts (red 43073561189 = deliberately pinned wrong expectation, second drift == 3 → green 43075645689; review tests green 43089718042, no red because the behaviour was already correct).
- P6-15: 1 failed attempt, oracle not relaxed — run 43076754909 (a3d280a): hypothesis "planner brief has 7 rooms" was wrong (BriefPlanner drops `bano` for area-mismatch + low confidence, documented); PDF and DXF room lists were identical; assertion changed to PDF planner rooms == DXF planner rooms, and the review round pinned the exact kept/dropped lists (green 43092611434). Build error 43073136257 (Point2 ambiguity) was a compile fix, not a test attempt.

### Relay193 (2026-11-11, cloud)
- P3-13: no failed attempts (red 43107221958 = new static checks requiring IntentPlan → green 43109253148; review tests green 43112753940, no red because the behaviour was already correct).
- P5-15: no failed attempts (red 43107368116 compile, RunComposed missing → green 43109205242; review red 43115474002 compile, 43115509389 assertions → green 43117947248).
- P7-14: no failed attempts (red 43107527837 verb unknown → green 43109424365; review tests green 43120709470, no red because the behaviour was already correct).

### Relay194 (2026-11-12, cloud)
- P4-15: no failed attempts (red 43130960366 verb unknown → green 43132233200; review red 43141602918 = 8 MiB CLI cap vs 32 MiB record bound → green 43143266206).
- P2-17: 1 failed attempt, oracle unchanged — review round run 43141581931 (1bf4676): test compile error CS0136, new local `missingStore` clashed with an existing local; renamed `previewMissingStore` → green 43142673384. First round red 43130822808 (Preview stub) → green 43132966479.
- P10-15: no failed attempts (red 43130808434 → green 43138707648 by workflow_dispatch, push run 43132715553 core-windows hung > 50 min with every other job green, cancelled; review red 43141685293 pathless sbom entries → green 43143789557). One red-round fixture setup bug (last-array-element sbom line without trailing comma) fixed in a separate test commit, no assertion loosened.

### Relay195 (2026-11-12, cloud)
- P1-21: no failed attempts (red 43151595118 CS2001 missing RevitDeadlineTransport.cs → green 43152122711; review tests pinned existing behaviour, green 43163347980, comments 43165743640).
- P2-18: no failed attempts (red 43151779386 pipe script lacked -ExternalEdits → green 43153831165; review red 43159370704 blank option/case/object/duplicate parsing → green 43161374794).
- P6-16: no failed attempts (red 43151778821 CIDs as Latin-1, no rooms, warnings absent → green 43153070188; review red 43156979215 document-wide bound, decoded-length charge, codespace cap, surrogate carry, /ToUnicode null → green 43157029343). Superseded red 43156955649 (7d19314) had a wrong expected character in a new test, corrected in 0f326a1 before the implementation; no assertion loosened.

### Relay197 (2026-11-12, cloud)
- P3-14: no failed attempts (red 43171708125 diff_intent missing from tools/list → green 43173176518; review red 43176571475 empty path still diff_intent_usage → green 43178665401).
- P5-16: no failed attempts (red 43171602064 skills/precedence refused as unknown members → green 43173255032; review red 43181804179 non-id/oversize precedence came back precedence_unknown → green 43184471713).
- P7-15: no failed attempts (red 43171474254 six package checks → green 43172800830; review tests+comments green 43187267711 first try).

### Relay198 (2026-11-12, cloud)
- P4-14: 3 failed pushes, each a distinct test-harness defect, oracle unchanged (red 43198296774 missing -InvokeDocUpdate → 43199097526 strict-mode $_.reply_lost read; 43199729320 step-contract loop / bindings.document.path / @() count; 43200417392 catalogue-report-record.ps1 had no doc-update channel → green 43202889177). Review red 43206935234 (owner session not wired, unusable --execute did not abort) → green 43207050532, no failures.
- P2-19: 1 failed attempt (43197687058: test held the store lock FileShare.None while its own snapshot read the lock file; snapshot moved outside the hold) — red 43195815206 → green 43199978494; review green 43210710717 first try.
- P10-16: 1 failed attempt (43198258616: worker's own accepted-text fixture began with literal MZ, contradicting the spec; fixture changed, detection unchanged and the MZ-text refusal later pinned) — red 43195694182 → green 43201257316; review red 43214415283 (dangling link / unreadable file threw) → green 43214567594.

### Relay199 (2026-11-12, cloud)
- P1-22: no failed attempts (red 43222777518 static check: McpServer.ParseOptions did not read through RevitOptionGrammar → green 43224422380; review nits green 43239443477 first try). The new MCP +5/" 5"/overflow refusals are regression pins (already held on main).
- P2-20: 1 failed attempt (43230479175: the new diff script assigned `$cases`, which shadows the script's `-Cases` parameter case-insensitively; renamed `$caseDiffs`, no assertion changed) — red 43223243005 → green 43225256279; review red 43233228746 (kind "Wall" looked up case-insensitively) → green 43235982933.
- P6-17: no failed attempts (red 43223308971 missing variant fixture / generator flag / no FlateDecode+Form → green 43225242821; review nits green 43243827436).

### Relay200 (2026-11-12, cloud)
- P3-15: no failed attempts (red 43253372709 compile: IntentPlan.Failed / TryGet missing → green 43255429352; review tests green 43273742972 first try).
- P5-17: 1 failed attempt (43255878651: the exact tools/list order pins in tests/mcp/Program.cs did not list generate_typology; added after diff_intent, order unchanged) — red 43253601980 (GenerateTypologyTool missing) → green 43259222759; review message fix green 43278984905 (macOS ifc-portable cancelled once, rerun green).
- P7-17: no failed attempts against the oracle (red 43253277222 by a temporary negative check, one per verb; 43257265603 macOS package.ps1 sbom_unattributed on first-party Bim.*.dll — a packaging defect, recorded as P10-18 and SKIPped on macOS only through a tested predicate; macOS runner not acquired twice, rerun) → green 43262717876; review green 43287543943.

### Relay201 (2026-11-12, cloud)
- P4-16: attempt 1 failed (43307997924), test-harness defects only, oracle unchanged: the document-path checks did not know the offline doc-realized step (it names only the document UniqueId); the record steps were piped straight out of Get-CatalogueList (one object, count 1); without a channel doc-up-realize-plan now stops on the missing doc-realized map before the channel check (the channel reason is asserted on doc-up-elements). Red 43305770454.
- P10-17: attempt 1 failed (43310543497, 4edf542): FIFOs were classified by PowerShell's UnixMode/UnixStat first, falling back to POSIX `test` only when that property was absent; on the Ubuntu runner the provider property was present but did not mark the FIFO (in-process kind ''), so package-verify still opened it and hung (bounded run killed after 90 s). Hypothesis 2: classify by POSIX `test -p/-S/-c/-b` via /bin/sh alone (batched, stat only). Red 43305452588 → green 43315327377 (282e71a); oracle unchanged.
- P4-16 review: red 43328761013 → green 43328848169 (6ee9430). P10-17 review: red 43320124473 → green 43324318365 (89decbd). P2-21: no failed attempts — red 43304953442 → green 43308359776; review red 43332065936.

### Relay203 (2026-11-13, cloud)
- P1-23: no failed attempts — red 43340971765 (f259129, static check on the shared transport) → green 43342471333 (39e62b5); review (scoped RevitCallAll check, internal transport, cut-path bytes pinned) green 43348417160 (7ccc2e1; the macOS CLI build step failed once with no annotation while the same --warnaserror builds passed on core/core-windows — rerun of the failed job only passed with no code change; recorded as a runner flake, not an attempt).
- P2-22: no failed oracle attempts — red 43342879679 (cddd5ec) → green 43345132195 (deb7c9e). Harness slip before it: run 43341050187 (7670274) failed because the script helper `Move` collided with PowerShell's `move` alias (script never ran); renamed `MoveWall`, no assertion changed. Review (case-insensitive UniqueId/path checks) green 43353102152 (e6dd19f; passed first run, fake already case-insensitive).
- P6-18: attempt 1 failed (43342867447, a3f132d): the unknown-glyph test used `/bar`, which is the standard glyph name for "|" (hypothesis "not in the table" wrong); renamed to `/notaglyph`, oracle unchanged. Red 43341226832 → green 43345036655 (b5b2a7c). Review (per-document encoding cache, /Differences charged to MaxParsedElements) red 43355607967 → green 43357686671 (ea62688).

### Relay204 (2026-11-13, cloud)
- P3-16: no failed oracle attempts — harness slip 43368778886 (9453638: test local `code` clashed with an enclosing name, did not compile; renamed) → red 43369622514 (0694a1f: return types void, Execute missing) → green 43370990889 (afc50a0); review green 43378917834 (1362dca) first try.
- P7-16: attempt 1 failed (43370344422, b08b8be): the test expected composing xx.example.codigo-ejemplo with the typology pack to succeed, but it is a real typology_minimum_conflict (10 m2 vs 9 m2); the CLI matched in-process bytes; test now asserts the typed refusal and a separate strict success case — red 43368744628 → green 43372457353 (5e7278c); review green 43381294764 (50fff48).
- P10-18: attempt 1 failed (core-windows 43373384176): resolver unit test expected Windows to drop the trailing separator (hypothesis wrong; GetFullPath keeps it), expectation now per OS. Red 43368648383 (macOS sbom_unattributed, deps.json Bim.*=reference) and 43371055614 (Linux symlinked TMPDIR reproduces) → green 43375835744 (c725090); review green 43383892581 (9cec222). One unrelated core-windows apply-edits race flake in 43371055614.

### Relay205/206 (2026-11-13, cloud)
- P1-24: no failed attempts — red 43397635208 (64847fe) → green 43398967732 (6768c20); review (export check scoped to built assemblies, RevitOptionValues covered) green 43413447598 (e326fd9).
- P4-17: no failed oracle attempts on the first pass — red 43397774986 → green 43399133841 (09fe6f7); review 1 (cross-listing names, typed) green 43406208212 (5feb09c); review 2 red 43413886113 (1030d0a: one page read, unnamed create sent) → 1 failed attempt 43416111737 (ab749b4: test wrapped Get-CatalogueList's array in @() and nested it; test-side fix, no expectation changed) → green 43418296675 (fd15f66).
- P10-19: no failed oracle attempts — red 43397435722 → green 43401512169 (c616c94); review red 43413538810 (d9e11d0: FIFO json in Find-PackageForbidden timed out at 60 s; link case setup slip — missing parent folder, fixed in the next commit without changing the oracle) → green 43416253764 (c58a637; the unrelated ifc "Real IFC integration regressions" job failed once with no annotation detail and passed on re-run — recorded as a runner flake, not an attempt).

### Relay208 (2026-11-13, cloud)
- P3-17: no failed attempts — red 43454473275 (f927403) → green 43457705408 (5208175); attempt 1 of the green run failed only in core-windows on the unrelated apply-edits 8-process race check (one racer `apply_edits_commit_incomplete`, the known flake recorded under P10-18; ApplyEditsCommand.cs untouched), failed jobs re-run once, all green.
- P7-18: no failed attempts — red 43454272873 (5103d8b) → green 43456249524 (94e21f8).
- P4-18: no failed attempts — red 43454907676 (e5e2312) → green 43458261487 (1a97203); review red 43465011283 (601e8bd) → green 43468205404 (2e614cf).

### Relay211 (2026-11-16, cloud)
- P5-19: no failed attempts — red 43923698787 (53485d9) → green 43925524888 (2d85355); review hardening green 43932755569 (22a7f99).
- P6-20: 1 failed attempt — implementation run 43926326570 (85427a0) failed to compile (CS8602 nullable on static Lazy fields declared before the base tables they read); hypothesis: static field order under nullable analysis → declared after the tables, green 43928092328 (ee5dffd). Red 43923918941 (ce672d9). Review red 43937168519 (ab3b237) → green 43939750890 (39c6db8).
- P3-18: no failed attempts — red 43923600200 (fa8495b) → green 43925901646 (7331258).

### Relay212/213 (2026-11-16, cloud; relay213 took the stale LOCK and integrated)
- P4-19: no failed attempts — red 43955003700 (8d06254) → green 43955097553 (b0afa44); review red 43965727627 (bb31104) → green 43968719330 (2110b50).
- P7-19: no failed attempts — characterization green 43955000634 (99a0393); deliberate detection reds 43955212491 (7aa9d54) and 43958696368 (d044345), reverted 43961964233 (0353d06); review nits 43973391629 (eef6b73).
- P10-21: 1 failed attempt — implementation run 43957994586 (f8af7e5) failed only the static check that wants the literal IntentPlan.Internal("jurisdiction-resolve" (hypothesis: verb name passed through a constant) → literal, green 43961094378 (ff51669). Red 43955018142 (4a5e01e). Review hardening (skills tree digest) 43974537843 (6e98e5d).

### Relay214 (2026-11-16/17, cloud)
- P1-25: no failed attempts — red 43983649557 (e0e10a5) → green 43985584892 (2a8c7ee).
- P2-25: no failed attempts — red 43983628078 (6acb487) → green 43986119970 (90d6229); review tests 43991000455 (176cd56).
- P5-20: no failed attempts — characterization green 43983471387 (0c71398); deliberate detection red 43986334542 (0d0f252), reverted 43988470404 (698049c); review tests 43993398956 (161a742).

### Relay217 (2026-11-17, cloud)
- P7-20: 1 failed attempt — implementation run 44036344359 (2622cdc) failed to compile (PlanLayoutsTool missing in tests/cli and tests/revit-commands); hypothesis: only Bim.Mcp and Bim.Mcp.Tests compile McpServer.cs — wrong, both test projects also compile it; linked the sources there. Red 44035035936 (268bdab) → green 44038349793 (f65c672); review pins green 44054329853 (2da57fe).
- P5-21: no failed attempts — red 44034963800 (6821854) → green 44036668745 (691aef9); review red 44041974987 (628080a) → green 44043953028 (ea218d7). An earlier commit 45763d1 added the test file without registering it (run 44034947546 passed vacuously; not counted as red evidence).
- P6-22: no failed attempts — red 44034850877 (0894eb3) → green 44037286821 (8ce90e8); review red 44047618622 (3e416cf) → green 44050432124 (30b9be2).

### Relay221 (2026-11-17, cloud)
- P5-23: no failed attempts — red 44108572317 (5e5d2a5) → green 44110773912 (1afae4b); review green 44123472372 (9393a31). A test defect (the 'no issue' check matched the fixture directory name) was fixed by renaming the fixture, not counted. macOS ifc-portable re-run twice (runner not acquired).
- P6-24: no failed attempts — red 44108546930 (f1cc109) → green 44111641935 (c6e9df8); review red 44128541644 (7b36da0) → green 44131276445 (4122a86); macOS ifc-portable runner-capacity cancel re-run, not an attempt.
- P7-22: no failed attempts — red 44108688858 (d844cb6) → green 44109616700 (ed0f6f5); review green 44140731482 (b05f93f).

### Relay223 (2026-11-17, cloud)
- P1-28: no failed attempts — red 44164056844 (83cf762) → green 44167597560 (546909a); review red 44174751893 (6bfb0ea) → green 44178127185 (7775237); macOS ifc-portable runner-not-acquired cancel re-run, not an attempt.
- P2-28: no failed attempts — deliberate probe red 44163810969 (049203b; uncaught-throw stderr claimed to be the gate line, rejected on Linux and Windows) → green 44167542770 (bbc2588); review green 44190170163 (6ce92ed).
- P3-21: 1 failed attempt on "no interfaces/mcp source hand-builds an audit_verify_internal_error envelope" — run 44167238040 (288e1f3); hypothesis 1 (a bare `Failure(InternalError` anywhere in interfaces/mcp is a hand-built audit_verify envelope) wrong: MirrorDriftTool has its own InternalError (mirror_drift_internal_error); hypothesis 2 (check the bare pattern only in AuditVerifyTool.cs, the qualified name and the literal everywhere) green 44170314032 (afd6132). Red 44163877978 (7904fb1); review green 44185326172 (6ed63ca).

### Relay225 (2026-11-17/18, cloud)
- P4-22: no failed attempts — red 44203790617 (0edf95e; static check named the probe/execute links) → green 44204921152 (4b1bdd1).
- P10-25: no failed attempts — no red possible (production already refused a trailing newline via the `\z` anchor; tests pin behaviour) green 44203380992 (f46b228), 44207466850 (314203e); review fix 038c6b8 (+200 pinned, comment corrected).
- P6-23: 1 failed attempt — run 44203489694 (9a9ec75) failed to compile (CS0136: pattern variable `r` clashed with a later local); hypothesis "the test was correct" wrong, renamed. Deliberate probe red 44204728280 (93a0550; block region asserted without the flag, exactly the three without-flag checks failed on Linux/Windows/macOS) → green 44206837154 (94c5090); review fix 0304e16 (empty stderr on refusals, insert handle I1, 180 s timeout).

### Relay226 (2026-11-18, cloud)
- P5-24: no failed attempts — red 44219312842 (c202ae6; the two static checks found SkillLoader.LoadDirectory and the race branch) → green 44219413459 (15fecbf); review red 44225252963 (4270b4d; LoadLocked LoaderError null) → green 44225380175 (bcfa446).
- P7-21: no failed attempts — red 44219627281 (5b3333a; tools/list pin and missing tool) → green 44219938454 (0c3d539).
- P1-29: 1 failed attempt on the review pin "global usage lists --fail-on-failures" — run 44228551313 (cff2e09); hypothesis 1 (substring match on raw stdout) wrong: the usage is the `code` of a JSON envelope where < > are escaped \u003C/\u003E; hypothesis 2 (parse the envelope, check the decoded code) green 44230381758 (77de579). Red 44219479345 (7084460) → green 44221871058 (2dc60f7).

### Relay227 (2026-11-18, cloud)
- P2-29: no failed attempts — deliberate probe red 44240630631 (264200b; asserted code `probe_code`, observed `no_response` / pipe_name / "pipe closed without a response line" on Linux core and Windows core-windows) → green 44243259312 (bffdf5d).
- P3-23: no failed attempts — red 44240609093 (ea9cd42; seam + tests, no catch: InvalidOperationException escaped Document) → green 44242263962 (0718a08); review static pin green 44247631745 (39ee651).
- P10-26: no failed attempts — deliberate probe reds 44240683936 (a3abcd6; twin directory / ExitCode probes) and 44250658836 (82345ae; printed in-process output for the odd lock paths per OS) → greens 44242454433 (74d4778), 44252686953 (2309a08).

### Relay229 (2026-11-18, cloud)
- P4-23: 1 failed attempt on "the installed writer is still Console.Out after the call" — run 44262712982 (2895ad0); hypothesis 1 (after Console.SetOut(w), Console.Out is w) wrong: SetOut installs a synchronized wrapper; fixed by comparing against the wrapper read right after SetOut (0794995). Intended red 44264455046 (0794995; DocRealizedWrite.cs missing) → green 44266871414 (dd33bfc); review red 44271389423 (cb3be34; CLI guard satisfied only by a comment) → green 44274255458 (642b9eb).
- P5-25: no failed attempts — run 44262643442 (3536967) was a test compile error (CS0136 local name clash), renamed, not a hypothesis; red 44264137650 (6f3c158; LoaderError public init) → green 44265916987 (8e965ff); review green 44283677270 (afe4950).
- P6-25: no failed attempts — red 44262688319 (86a8d14; two static checks) → green 44265801905 (cf90ce3); review compile red 44278187304 (938e429; CS0122, Bim.Cad internals not visible to tests) → green 44280751904 (11f2642; InternalsVisibleTo Bim.Cad.Tests).

### Relay232 (2026-11-18, cloud)
- P1-30: no failed attempts — red 44299240575 (470977b; absent-pipe CLI N=1/2, in-process and MCP all:true ended pipe_connect_timeout after ~5 s) → green 44301595888 (77632ba); review red 44307960804 (b2c3997; stale-comment static check) → green 44310402689 (5fb5489).
- P7-23: no failed attempts — build-only run 44299479480 (48103b5; Roslyn AD0001 UseCollectionInitializer crash on JsonObject in a tuple array, known P10-12 cause; argument objects built from JSON text, no oracle change, counted build-only as under P1-15); red 44301138736 (c964344; forced exception returned McpServer's generic failure) → green 44302746005 (c838579); review green 44314549993 (83a08f6).
- P2-30: no failed attempts — deliberate probe red 44299538961 (a87fef8; asserted `probe_code`, observed pipe_io_error / pipe_name / IOException on Linux and Windows) → green 44303037494 (1c56127); review green 44319195275 (8e8db74).

### Relay328 (2026-12-02, cloud)
- P3-63: no failed attempts — red 46783296166 (0635b180) → green 46786693683 (99d009bf).
- P7-65: 1 failed attempt — red 46783286896 (f64d628c); attempt 1 46786917391 (f3aab3b7) read VariablePath.UnqualifiedPath, which is not a public property, so every assignment target was $null and the P7-61 self-tests read runs/skips 0 of 0; attempt 2 (distinct hypothesis: strip the scope/drive qualifier from UserPath) green 46789582475 (3cf86bfb).
- P1-57: no failed attempts — red 46783331810 (c01319a1) → green 46785705448 (78f204e4).

### Relay329 (2026-12-02, cloud)
- P5-51: no failed attempts — red 46798752512 (227d3514) → green 46800965653 (647039bf).
- P2-56: no failed attempts — red 46799405016 (6a63f810) → green 46801597700 (6dcd4a4e).
- P10-69: no failed attempts — red 46798733449 (65009fa5) → green 46801059113 (e7caf59a).

### Relay330 (2026-12-02, cloud)
- P6-65: no failed attempts — red 46813502967 (2bb2e4a0) → green 46815753894 (1020611e).
- P4-50: no failed attempts — red 46813932364 (0f552593) → green 46817327119 (b1d83126); independent review found the width pin compared $p449Width to itself (oracle relaxed) → fix ac1e6ad8 pins the literal 130 with a planted 131 copy, green 46821643637 first attempt.
- P10-70: no failed attempts — red 46814033121 (b9125df4) → green 46816128732 (6a7a2984).

### Relay331 (2026-12-02, cloud)
- P3-64: no failed attempts — red 46837029763 (7c988e3a) → green 46839991741 (44fb2373).
- P7-67: no failed attempts — red 46837031786 (9ce017e4) → green 46840015261 (1ded5288).
- P1-58: no failed attempts — red 46836846423 (09235f8e) → green 46839707905 (72c07dc2).

### Relay332 (2026-12-02, cloud)
- P5-53: no failed attempts — red 46855879924 (f8edda5a) → green 46858007864 (af7d9ab6).
- P2-57: no failed attempts — red 46856066514 (57049349) → green 46859456261 (dcaddd25).
- P10-71: no failed attempts — red 46856048061 (e7b4282a) → green 46860907222 (06ec09eb).

### Relay333 (2026-12-02, cloud)
- P6-67: no failed attempts — red 46886721740 (fe36f346) → green 46890541416 (0e923104).
- P4-51: no failed attempts — red 46886952349 (6183bff6) → green 46890820858 (774946a1; macOS job cancelled for runner capacity on attempt 1, re-run passed).
- P10-72: no failed attempts — red 46886433140 (3309e2a6) → green 46890132363 (e736e2f9).

### Relay334 (2026-12-02, cloud)
- P3-65: no failed attempts — red 46921008450 (ccc436f1) → green 46924112401 (e11f5f6a). A stray commit d35a706 (file overwritten from a clobbered scratch copy; run 46924012466 failed) was reverted by e11f5f6 and squashed out on integration; not a test attempt.
- P7-68: no failed attempts — red 46920750193 (5f1103d9) → green 46926281847 (787dfab0).
- P1-59: no failed attempts — red 46923539013 (8286705c) → green 46927665357 (89ceb63f). An earlier compile-error run 46921573882 (LS/PS characters written literally instead of \u escapes) is not counted as red or as a failed attempt.

### Relay335 (2026-12-02, cloud)
- P5-54: no failed attempts — red 46935111189 (62d9c01a) → green 46937687308 (c43fe400).
- P2-58: no failed attempts — red 46935135537 (d0e4908b) → green 46938611434 (bf392bb0; macOS job cancelled for runner capacity on attempts 1 and 2, re-runs passed).
- P10-73: no failed attempts — red 46935142516 (9f15926) → green 46937963749 (4b761367).

### Relay336 (2026-12-02, cloud)
- P6-68: no failed attempts — red 46969119676 (a746f47d) → green 46973050078 (a4c41978).
- P4-52: no failed attempts — red 46968990515 (fda90158) → green 46973418307 (7a944bb4).
- P10-74: no failed attempts — red 46968930474 (d206014) → green 46971459176 (7a70659d).

### Relay337 (2026-12-02, cloud)
- P3-67: no failed attempts — red 46989702391 (48e793a2; the third red, a singular count note, was the worker's own wording caught by the new rule and fixed in the green commit) → green 46992691221 (005101d7).
- P7-69: no failed attempts — red 46989938134 (accfa8aa) → green 46991597935 (32f1587f).
- P1-60: no failed attempts — red 46989860526 (c66c5c81) → green 46992774046 (77e94dac).

### Relay338 (2026-12-03, cloud)
- P5-55: no failed attempts — red 47007370059 (e8ab2516) → green 47009283189 (e8d0c803).
- P2-59: no failed attempts — red 47007582873 (41466c83) → green 47010594104 (509c0257).
- P10-75: no failed attempts — red 47007415207 (d54e9ffd) → green 47010481024 (e595a605).

### Relay339 (2026-12-03, cloud)
- P6-69: no failed attempts — red 47023690823 (19e201d3) → green 47025681534 (2aaa13b0).
- P4-53: 1 failed attempt — red 47024061386 (3c821029): besides the planned misses, the nested-try self-test cases were built as nested @(...) arrays, which PowerShell flattened into the outer list (hypothesis: array flattening, not the try reader); fixed with hashtables → green 47027450463 (57200535).
- P10-76: no failed attempts — red 47023787970 (7e3a14d4) → green 47025034845 (bb7afb14).

### Relay340 (2026-12-03, cloud)
- P3-66: no failed attempts — red 47038924898 (c26ec3c4) → green 47040617370 (664cdeeb).
- P7-71: no failed attempts — red 47038925155 (e6d17454) → green 47041404865 (380ef545).
- P1-61: no failed attempts — red 47038926312 (2a42a9bb) → green 47041730340 (27532aad); the rhino job's pip install step failed once on attempt 1 (infrastructure, files untouched) and passed on a job re-run — not counted.

### Relay341 (2026-12-03, cloud)
- P5-56: no failed attempts — red 47054012351 (316d344f) → green 47055877121 (86973224).
- P2-60: no failed attempts — red 47054221654 (9f6ccf17) → green 47056810033 (0b427e63).
- P10-77: no failed attempts — red 47054112190 (d613f6a1) → green 47056414855 (a3bcac4c).

### Relay342 (2026-12-03, cloud)
- P6-70: no failed attempts — red 47071571752 (17c54be) → green 47074539863 (0ddf378).
- P4-54: no failed attempts — red 47071177107 (ad0b11d) → green 47075132324 (86b8ac4).
- P10-78: no failed attempts — red 47071349220 (c74c01d) → green 47073527746 (4a63c03).

### Relay343 (2026-12-03, cloud)
- P3-68: no failed attempts — red 47090856899 (d059e50b) → green 47094438161 (ebafb5a).
- P7-72: no failed attempts — red 47091144652 → green 47094574532 (52af30e).
- P1-62: no failed attempts — red 47091278401 → green 47094382166 (65694df).

### Relay344 (2026-12-03, cloud)
- P5-52: no failed attempts — red 47110880118 (8115217) → green 47116828880 (52ec86f).
- P2-61: no failed attempts — red 47110998048 (2a7c007) → green 47114342943 (aea37b0).
- P10-79: 1 failed attempt — red 47110930102 (5634ffc); attempt 1 bacfd29 run 47114550773 failed (hypothesis: `@\$?"` alone reads @$ verbatim — wrong, an unclosed verbatim backtracked to close at the first quote of a doubled pair); attempt 2 5820bce run 47117518441 green (closing quote not followed by another, `""(?!"")`); macOS runner-unavailable cancel re-run, not counted.

### Relay345 (2026-12-03, cloud; integrated by relay346)
- P6-71: no failed attempts — red 47144639649 (c24ac090) → green 47147836180 (639815c1).
- P4-55: no failed attempts — red 47144744568 (2bfbc6b4) → green 47149105335 (0ff6d792).
- P10-80: no failed attempts — red 47144788807 (8704f58a) → green 47147912864 (c5fdd3e9).

### Relay346 (2026-12-03, cloud)
- P3-69: no failed attempts — red 47156634506 (0ce62c60) → green 47159416634 (e2a4c3c7).
- P7-73: no failed attempts — red 47156525647 (835d3987) → green 47160716851 (f74f1991; macOS job cancelled for runner capacity twice, re-runs passed).
- P1-65: no failed attempts — red 47157271699 (4b2550aa) → green 47160876210 (11b7352d).

### Relay347 (2026-12-03, cloud)
- P5-57: no failed attempts — red 47190344071 (739645ac) → green 47192957528 (7a9bec47).
- P2-62: no failed attempts — red 47190759134 (f0a43f55) → green 47194162130 (3ff7ba83; macOS job cancelled for runner capacity, re-run passed).
- P10-81: no failed attempts — red 47190645910 (7e0b5524) → green 47193579756 (a7f32196); docs-only head 19e4e17f green 47194900479.

### Relay348 (2026-12-03, cloud)
- P6-72: no failed attempts — red 47211935323 (19c1af57) → green 47216335101 (2744be51).
- P4-56: no failed attempts — red 47211904263 (e19420c) → green 47216890072 (d72cc07b).
- P10-82: no failed attempts — red 47211870717 (7dd259f0) → green 47215186458 (0092fae4; core job re-run after an unrelated tests/integration/test-puente-modelado.ps1 failure "sin Claude Code: 409", passed on attempt 2).

### Relay349 (2026-12-04, cloud)
- P3-70: no failed attempts — red 47231806311 (514b2d03) → green 47234595109 (d4a7ae93).
- P7-70: no failed attempts — red 47231781122 (55f48ec9) → green 47234544357 (45f8e1f2).
- P1-63: no failed attempts — red 47231909498 (269223fd) → green 47235311914 (46507e6a).

### Relay350 (2026-12-04, cloud)
- P5-58: no failed attempts — red 47247901528 (c2574552) → green 47249639379 (fc283fd0).
- P2-63: no failed attempts — red 47248012015 (1812ce82) → green 47250931912 (7f0581b2); independent review found the first OneWord regex let wrap tails such as 'columns).' through, fixed by exclusion-only exemptions: red 47255100905 (2ccb98c2) → green 47258304069 (5577833a), first attempt.
- P10-83: no failed attempts — red 47247925749 (b3ecc1a7) → green 47251063257 (1e29d837).

### Relay351 (2026-12-04, cloud)
- P6-73: no failed attempts — red 47270018631 (05501183) → green 47272438654 (f340cc74); the first attempt of the green run failed only on core in the unrelated tests/integration/test-puente-modelado.ps1 (bridge server did not start), failed jobs re-run green.
- P4-57: one failed attempt — red 47270032428 (8ee39243) → run 47273299662 (79371c67) failed harness-check: PowerShell parse "$(subexpression) is missing the closing ')'" from a single-quoted string with a double quote nested inside $() inside an expandable string (hypothesis: parser quote nesting) → fix b00dc901 builds that text outside the expandable string → green 47274661099.
- P10-84: no failed attempts — red 47270011803 (857d5725) → green 47271609086 (b4967b17).

### Relay352 (2026-12-04, cloud)
- P3-71: no failed attempts — red 47285046559 (096df55a) → green 47286671094 (91fafc0e).
- P7-74: no failed attempts — red 47285299746 (58d219dd) → green 47287307468 (e2ba946b).
- P1-64: no failed attempts — red 47285657247 (7344d1dd) → green 47288789042 (98748cd7).

### Relay513 (2027-01-01, cloud; recorded by relay515)
- P3-102: 1 failed attempt — "leaves the store files of the flag-last run": hypothesis 1 dashed Guid key pattern wrong (key is `{Guid:N}`), red 53212594708 (6a69ac58) → green 53216352630 (c8a4548e).
- P2-93, P4-88: no failed attempts.

### Relay514 (2027-01-02, cloud; recorded by relay515)
- P5-89, P6-123, P8-81: no failed attempts recorded (relay514 ended without notes); red runs 53231071452, 53230325116, 53226093333.

### Relay518 (2027-01-02, cloud)
- P6-124: 1 failed attempt — hypothesis: .NET Math.Cos/Math.Sin of 45° are correctly rounded (one ulp apart) on every runner; Windows .NET returns both 0.7071067811865476 (fd925783, run 53281354428 core-windows) → test reads the runtime pair and pins the matching derivation → green 53284584907 (0f6d35f6).
- P8-82: 1 failed attempt — hypothesis: rewriting the `_crossings` early return as `kind in (...)` is harmless; two docs tests slice the docstring on `    if not any(kind ==` (d86322ac, run 53283391349) → marker restored → green 53285518680 (188b8c5c).
- P5-90: no failed attempts.

### Relay519 (2027-01-02, cloud)
- P9-82, P7-106, P1-98: no failed attempts. P1-98's first test run had an unrelated core-windows apply-edits race flake (apply_edits_commit_incomplete in cli-inputs), re-run green.

### Relay520 (2027-01-02, cloud)
- P2-95, P3-104, P4-90: no failed attempts. P2-95 macOS ifc-portable job cancelled three times for lack of a hosted runner (capacity, not a test failure), re-run green each time.
