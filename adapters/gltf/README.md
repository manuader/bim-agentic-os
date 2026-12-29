# glTF 2.0 export (Blender interchange, no Blender)

`Bim.Gltf` converts a compiled BIM-IR `Project` to glTF 2.0: a binary `.glb` (`GltfExporter.ExportGlb`, `GltfExporter.WriteGlb`) or a self-contained `.gltf` whose buffer is an embedded base64 `data:` URI (`GltfExporter.ExportGltf`). It is BCL-only and references `core/Bim.Core` for the BIM-IR records and validation. Blender is not installed or needed to produce the files; Blender imports glTF 2.0 natively. The BIM-IR schema is unchanged.

Regressions: `dotnet run --project tests/gltf --configuration Release` (registered in `scripts/verify.ps1`, so CI runs it on Linux and Windows); the CLI verb is covered by `tests/cli`.

Khronos glTF-Validator (P8-20, P8-23, P8-30, P8-32, P8-35, P8-37, P8-38, P8-39, P8-40, P8-42, P8-44, P8-46, P8-47,
P8-49, P8-51, P8-53, P8-55, P8-57, P8-59, P8-61, P8-63, P8-65, P8-67, P8-69, P8-71), CI job `gltf-validator`, harness
`tests/gltf/validator/validate.mjs`:

- **Fetch:** npm `gltf-validator` 2.0.0-dev.3.10 (Apache-2.0) on Node 22.12.0 via `npm pack`, in a step that runs with
  `set -euo pipefail`. The tarball is refused unless its sha512 equals the integrity pinned in
  `.github/workflows/ci.yml` (`GLTF_VALIDATOR_INTEGRITY`, also the registry `dist.integrity`) and it declares no
  dependencies; only then is it installed under the runner temp directory (`--no-save --offline --ignore-scripts`, never
  committed). The harness also checks the licence is `Apache-2.0`.
- **Projects (0 errors each, as `.glb` and `.gltf`):** the `tests/gltf` fixtures
  `tests/gltf/validator/fixtures/{walls,openings,empty}.json` (envelope and bytes matched to the golden SHA-256 values
  read from `tests/gltf/Program.cs`; the empty `.gltf`, with no golden, must equal the JSON chunk of the golden empty
  `.glb`), a diagonal wall with a window (`diagonal-window.json`), a transom over a door (`transom-door.json`), stacked
  windows (`stacked-windows.json`), a door and window staggered (`staggered-door-window.json`), and two layout intents
  compiled through the CLI `init` of `layout-head.json` and `apply-intent` (store head exported): `layout.intent.json`
  (one room, a door and a window) and `multi-level.intent.json` (two levels; stacked windows and a transom staggered
  over a door on the ground floor, two rooms sharing a wall upstairs; exactly 4 walls on the ground floor and 7
  upstairs). Each envelope's opening count is checked.
- **Counts:** in every report, planted ones included, the listed messages per severity must equal `numErrors`,
  `numWarnings`, `numInfos` and `numHints` (nothing truncated); warnings, infos and hints are listed. The check is
  proven not vacuous (P8-32): synthetic reports (1 error, 2 warnings, 3 infos and 4 hints, so a count compared with the
  wrong severity flags the matching report) with one listed warning, info or hint removed, a message moved to another
  severity, or `truncated` removed or set to true must each be flagged, as a required check that also runs on a local
  skip (the synthetic count proof, notice `gltf-validator-count-synthetic`). Mutants of the real `countProblems` (P8-35)
  are text edits of the live `countProblems` source (`countProblems.toString()`), compiled in the harness; an edit that
  no longer matches after a refactor fails as did-not-apply, so a mutant is never silently untested. Each must be
  caught: wrong index (s + 1, s + 2, s + 3), only `numErrors` compared, only the total compared, `truncated` check
  dropped, `truncated` flagged only when true; the unmutated source compiled the same way must pass. Each count is read
  once, so a failure message prints the count it compared (a wrong-index mutant shows its own index's count, and the
  harness requires it). A real report with one message removed must also be flagged; warning, info and hint appear in no
  real export, so the real-report notice (`gltf-validator-count-proof`) says they are not proven there and points to the
  synthetic count proof by name.
- **Skip guard (P8-35):** the harness runs itself twice as a child without a validator and without `--require`: clean it
  must print `SKIP` and exit 0; with a failure planted before the skip it must exit 1 with the guard line and no `SKIP`
  (notice `gltf-validator-skip-guard`). Removing the guard in `skipOrFail` makes this check fail. A failed self-test
  ends the run by itself (P8-37): it exits 1 at once, before `skipOrFail`, without relying on the guard it tests; the
  harness shows this on a scratch copy of itself with the `if (failures)` line removed from `skipOrFail`, run with no
  `--validator` and no `--require`, which must exit 1 through its self-exit line with the self-test failure, no guard
  line and no `SKIP` (the edit fails as did-not-apply if that line moves). A did-not-apply also ends the run by itself:
  a second scratch copy with the guard line rewritten (`if (failures > 0)`), so its own unguarded copy cannot apply,
  must exit 1 through the self-exit line, not the guard line. A guard written over several lines is reported as
  did-not-apply with that wording (P8-38), never turned into a copy that does not parse: a third scratch copy with the
  guard spread over three lines must exit 1 through the self-exit line with the "is written over several lines"
  did-not-apply. Only code counts for that check (P8-39): text inside `'...'`, `"..."` and `` `...` `` (a template's
  `${...}` included; a backslash skips the next character) and a trailing `//` comment is dropped before the brackets
  are counted, so a scratch copy (string-bracket), a one-line guard whose message holds an unmatched `(` in template
  text and an unmatched `{` in string text, must not be reported as written over several lines: its unguarded proof must
  run and pass, and it must skip with exit 0. A second such copy (string-bracket-escaped, P8-40) holds an unmatched `(`
  in `"..."` text, an escaped `\'` before a `(` inside `'...'` and a trailing `// (` comment, so dropping the
  double-quote case, the escape skip or the comment cut fails the run. A quote or template still open at the end of the
  guard line (continued on the next line) means the line is not complete (P8-40): two scratch copies, a template opened
  at the end of the guard line (open-template) and a `'...'` string continued by a backslash (open-quote), must each
  fail as did-not-apply with the "is written over several lines" wording. Braces and parentheses must both balance
  (P8-42): a scratch copy (open-brace) with the whole one-line guard followed by a `{` opened at the end of its line and
  closed on the next (parentheses balanced, the copy parses) must fail as did-not-apply the same way, so dropping the
  `{}` count is caught. Not supported: regular expression literals (a quote inside a regex starts a string for this
  check and hides the brackets after it, up to the next quote; a bracket inside a regex literal with no quote in it is
  counted as code; a `//` inside a regex literal is read as a comment, so the rest of the line is cut), block comments
  (a bracket inside one still counts) and a template nested in a template's `${...}` (its backtick ends the outer
  template early). The last two are planted as documented-accepted (P8-42): a `/* ( */` comment on the guard line
  (block-comment) and a template holding a `(` nested in `${...}` (nested-template) must each be refused as written over
  several lines (did-not-apply), although the guard is one line and the copy parses. Regex literals are planted the same
  way (P8-44): a `/'/` regex on the guard line (regex-quote, its quote opens a string still open at the end of the line)
  and a `/[(]/` regex (regex-bracket, its `(` counts as code) must each be refused as written over several lines
  (did-not-apply), although the copy parses. Two more regex plants pin the current result (P8-46): a guard really
  written over several lines whose first line holds `(() => {` between two `/'/` regex literals (regex-quote-multi: the
  two quotes pair up and hide those brackets) is taken as one line, so its unguarded copy (only the first line removed)
  does not parse and that proof fails, the copy exiting 1 through the self-exit line without the several-lines
  did-not-apply; a `/[//(]/` regex on the guard line (regex-slashes: its `//` is read as a comment and cuts the `(`) is
  taken as one line, its unguarded proof runs and passes, and it skips with exit 0. A `//` in a regex literal that cuts
  off real brackets is pinned the same way (P8-47): a guard really written over several lines whose first line holds
  `/[//]/` before a real `(() => {` (regex-slashes-cut) is taken as one line, so its unguarded copy does not parse and
  that proof fails. For both of these broken plants the harness also requires the unguarded copy's stderr, as reported
  in that failure, to hold `SyntaxError`, so an unguarded copy that exits 1 for another cause does not pass as one that
  does not parse; this is pinned by a control copy (unguarded-throws) with a one-line guard and a top-level line that
  throws once the guard line is gone: its unguarded copy parses and exits 1 with an `Error`, and the broken-plant check
  must refuse it for the missing `SyntaxError` alone. Only the stderr line the error starts on is read, which the
  unguarded proof's failure reports whole as its last field (`; error line ...`), so the check reads neither the stdout
  nor the source line quoted in the stderr, and does not depend on the 400-character stderr cut (P8-49): a second
  control (stdout-syntax-error) whose unguarded copy prints a `SyntaxError` line on stdout before the same throw must be
  refused the same way, and a broken plant (long-source-line, regex-slashes-cut with a 500-character comment on its
  offending source line, so `SyntaxError` lies past the cut) must still be found to hold it. That error line is the
  first stderr line matching `^\w*Error: ` after Node's caret line (from the top when there is none), so the offending
  source line Node quotes above the caret is never taken (P8-51): a broken plant (typeerror-source-line,
  regex-slashes-cut whose offending source line starts with the label `TypeError: ;`) must still be found to hold
  `SyntaxError`. The failure ends with three fields in a fixed order, `; last line`, `; stderr` and `; error line`, each
  written as one JSON string and read by scanning that string to its closing quote, so a field boundary never moves when
  the unguarded copy prints those markers itself (P8-51): a third control (field-markers) whose unguarded copy prints `;
  stderr SyntaxError: ...` and `; error line SyntaxError: ...` on stdout and in its `Error` message must be refused for
  the missing `SyntaxError` alone. The self-exit sentence is one constant (`SelfExit`) read by both the self-exit line
  and the check that looks for it, and the harness requires its source to hold that sentence once. A copy is marked by
  `GLTF_VALIDATOR_COPY_OF` and `GLTF_VALIDATOR_COPY_PATH` (its own path); a marker that does not name the running file
  fails the run, so an inherited marker cannot skip the copy proofs. The markers are removed from the child environment
  before the first self-test child runs, and a self-test child that sees them fails. Which copies run which proofs: the
  altered, multi-line, open-template, open-quote, open-brace, block-comment, nested-template, regex-quote,
  regex-bracket, regex-quote-multi, regex-slashes, regex-slashes-cut, unguarded-throws, stdout-syntax-error,
  long-source-line, typeerror-source-line, field-markers, quote-percent, no-caret, trailing-text, string-bracket and
  string-bracket-escaped copies run only the unguarded proof (they need it); the annotate-reformatted copy runs only the
  strict-limit and lenient-limit proofs; the comment-width copy runs only the comment-width check; the duplicate-anchor,
  missing-anchor and anchor-only-missing copies only resolve the comment-width edit points; the unguarded copy, the
  strict-limit and lenient-limit copies and a copy marked with its own path (any other role) run none. Every copy says
  in its skip-guard notice which copy proofs it skipped (every copy role and every proof but the one it runs;
  only the comment-width copy leaves its own role out) and prints that `copy proofs skipped:` line on stdout too, so it
  is read also when the copy fails; the plain run starts itself marked as a copy of its own
  file (`GLTF_VALIDATOR_COPY_OF` and `GLTF_VALIDATOR_COPY_PATH` both the real harness path) and requires that notice,
  exit 0 and `SKIP`.
- **Field reads (P8-53, P8-55):** three more copies run only the unguarded proof, like field-markers. A control
  (quote-percent) whose unguarded copy prints a `"`, a `%`, a literal `%0A` and a closing backslash on stdout and in its
  `Error` message must be refused for the missing `SyntaxError` alone, with that text read back whole from its `; last
  line` field (the grandchild's last stdout line: the harness names the three fields `; last line`, `; stderr` and `;
  error line`, in that order, in `GrandchildFields`) and its error line exactly `Error: planted runtime exit ` and that
  text: dropping the backslash skip in the JSON scan, the `%25` round-trip or its order fails the run. A broken plant
  (trailing-text, regex-slashes-cut whose copy writes text after the `; error line` field) must not be read, although
  that field starts with `SyntaxError:`: the three fields must end the line, so dropping that check fails the run. With
  no caret line in the stderr the error line is read from the top, so a quoted source line that starts `XError: ` is
  taken: this is documented and pinned by a control (no-caret) whose stderr starts with `XError: planted source line`
  and has no caret line. It is kept, not fixed (P8-55): Node quotes a source line only above a caret line, so a stderr
  with none quotes no source line, and nothing in it tells a source line from the error line. The older top-level
  controls (unguarded-throws, stdout-syntax-error, field-markers) are written with the same helpers as quote-percent and
  no-caret (`SelfTestLine`, `GuardGone`; their copies are unchanged).
- **Comment width (P8-53, P8-55, P8-57, P8-59, P8-61, P8-63, P8-65, P8-67, P8-69, P8-71):** every line of
  the harness that holds a `//` comment, a whole-line one or one trailing after code, is at most 122 columns (failure title
  `gltf-validator-comment-width`). A `//` inside quoted or template text is not a comment. A `/` at the start of a line
  or after an operator, an opening bracket, a comma, a semicolon or a keyword such as `return` starts a regex literal:
  its quotes open no string, so in `const r = /'/; // ...` the comment is found (P8-57), and a `//` inside it is read as
  a comment (safe side: a long code line is flagged). A backslash in a regex literal skips the next character, so in
  `/\/'/` the escaped slash does not end it (P8-59). Known gap: a regex literal right after `)`, `]` or another
  identifier is read as a division, so a quote in it can still hide a comment. The check has a scratch copy of its own
  (comment-width) holding four code lines with a trailing comment, 122 and three times 123 columns wide, two of them
  after `/'/` and `/\/'/`: that copy runs the width check and must exit 1 through the self-exit line with one failure
  exactly naming the three 123-column lines (the exact match pins the boundary: the 122-column line is not in it; its
  number is also checked absent, so a failure says the boundary moved); reading only whole-line comments, an off-by-one
  limit, a regex quote read as a string or a regex escape not skipped fails the run. The `copy proofs skipped:` line
  that copy prints must not list comment-width. A second comment-width copy with one 123-column line must fail with the
  singular message (`1 comment line of the harness is over 122 columns: line N (123)`) naming it alone (P8-61). A third
  comment-width copy with no width plant, whose notice is built from a hard-coded list holding comment-width (so its
  printed line differs from the `copyProofsSkipped` helper), must pass, print its `copy proofs skipped:` line once (a
  duplicate is named with every printed line) and go through the same verdict as the first copy, read as listing it: a
  verdict taken from the helper instead of the printed line fails the run (P8-61). That copy's edit point is one unique
  anchor in the harness; found zero or several times, it fails as did-not-apply (P8-61). Both verdicts come from the one
  call `[r, h].map(widthNoticeVerdict)`, pinned in the source: that whole line must stand once and `copyProofsSkipped`
  may be used in code only at its definition, the copy notice and the anchor, once on each of those lines (counted per
  use, so `; const alias = copyProofsSkipped` added on the copy notice line is caught, P8-65), so a verdict computed
  from the helper at the call site fails; twenty-eight call-site plants (a verdict from the helper, a helper read after
  the call, hard-coded verdicts, that alias, P8-63; eight list copies, twelve run-time names, two own-`Function` fakes
  and two on the helper-use base, below) must each be caught with their own problems, a count the harness checks in
  this sentence (P8-69, P8-71). Each plant is
  judged by the problems it adds over the harness's own (by kind and code, not line number), so a helper use already in
  the harness cannot make a plant count as caught: hard-coded verdicts planted on a text that already holds a helper use
  add only the one-call problem and are not read as a verdict from the helper (planted, P8-65). A copy of the
  helper's list under another name (any `CopyRoles` in code but a `CopyRoles.includes` read, outside its definition
  and the helper's: a spread, another member, also through `?.`, a `CopyRoles[...]` read or the list passed whole,
  P8-71), a name built at run time (any `globalThis`, `eval`, `Function` or `Reflect` in code and any `this[...]` read,
  P8-71) and a unicode escape left in code once strings are blanked (it can spell any name, P8-71) are helper-uses
  too: a verdict from such a list copy (in order, reordered as `[...LimitCopyRoles, ...CopyRoles, ...]`, through
  `CopyRoles.concat(...)`, `CopyRoles?.concat(...)` and `CopyRoles['concat']`, P8-69; through a destructuring rest
  `const {includes: inc, ...rest} = CopyRoles`, `Array.from(CopyRoles)` and `[].concat(CopyRoles, ...)`, P8-71) and
  from the name built on `globalThis` and `globalThis?.[...]`, in `eval`, `(0, eval)` and `window.eval?.()`, and in
  `new Function('return copyProofs' + 'Skipped')`, `new (Function)(...)` and `const F = Function; F(...)` (P8-69),
  spelled `copyProofs\u0053kipped` or looked up through `\u0065val(...)`, `Reflect.get(scope, ...)` and
  `this['copyProofs' + 'Skipped']` (P8-71) are planted and must be caught as one-call and helper-use (P8-67). The
  harness's own `new Function` (its synthetic compile) is allowed only on the first line whose code is exactly that
  line: an exact copy of it after the verdict call and a line that starts like it but looks the helper up are planted
  and must each add a helper-use (P8-69). On the safe side, any of those words or escapes in code, whatever it does,
  and those words, a `CopyRoles` or an escape inside backtick text are flagged too: template text is not blanked. A
  plant whose helper-use base was not made reports that in its own message, not as an edit point not found (planted on
  a text with the verdict call gone, P8-69). A problem of the harness's own text is printed first, before any
  did-not-apply it causes: on the helper-use base the not-bound failure naming its helper-use must come before the
  baseline's did-not-apply (planted, P8-71). The comment above the loop that reads these list copies and lookups must
  name each form it flags (any `globalThis`, `eval`, `Function` or `Reflect`, `this[...]`, a unicode escape,
  `CopyRoles?.`, `CopyRoles[...]` and a destructuring rest), so a stale comment fails the run (P8-71). The judge's key
  is pinned on the helper-use base: another helper-use replacing the base's must be added (matching by kind alone
  fails) and a line added above it must add nothing (matching by the line-numbered text fails, P8-67). Known gap: the
  roles written out, a `CopyRoles` after an apostrophe in template text, and a lookup through another global name
  (`global`, `self`, or `window` without `eval`) are not seen. Three more copies,
  duplicate-anchor (the anchor written twice), missing-anchor (no anchor and a changed `SelfTestLine`) and
  anchor-only-missing (no anchor, `SelfTestLine` intact, P8-65), only resolve the edit points and must fail with the
  anchor's did-not-apply message alone, the missing-anchor one together with the missing-`SelfTestLine` one; the plain
  run reports both problems too. The 122-column limit is pinned apart from `CommentWidth` (`RepositoryCommentWidth`), so
  changing `CommentWidth` alone fails the run; the pin can be beaten by editing both literals together (P8-65). A
  failure prints the expected text of the copies that failed only (P8-63).
- **Annotations (P8-37, P8-38, P8-39, P8-40, P8-42, P8-44, P8-51):** the validation step emits at most 9 notices, one
  per kind of result, and a run that emits more fails, so GitHub's limit of 10 annotations of a kind per step never
  hides a failure. The run's last log line prints how many notices it emitted: it begins with `gltf-validator: PASS (0
  failures, N notices)` and goes on with `, outputs in <dir>`. The count covers only the harness's own notices (those it
  prints through its `annotate`), not notices from other steps of the job such as the fetch step's, nor anything a tool
  prints by itself. The 10th notice fails the run as it is emitted, also before a local skip; this is pinned by a
  self-test child that plants 10 notices before the skip and must exit 1 with the notice-limit failure and the guard
  line, and no `SKIP`. A second self-test child plants exactly 9 notices and must exit 0 with `SKIP` and no notice-limit
  failure, so a stricter limit (the 9th failing) is caught too (P8-39). The two children plant the literal counts 10 and
  9, not counts computed from `MaxNotices`, so the limit itself is pinned to 9: `MaxNotices = 8` or `12` fails a child
  (P8-40). The 9-notice child's failure path is pinned on its own (P8-42): a scratch copy (strict-limit) whose limit
  fails at the 9th notice while its message still names 9 (`++notices === MaxNotices`) keeps its 10-notice child
  passing, so it must exit 1 through the self-exit line with the 9-notice failure and without the 10-notice one; a
  harness whose 9-notice check never fails is caught. The 10-notice child's failure path is pinned the same way (P8-44):
  a scratch copy (lenient-limit) whose limit fails only at the 11th notice while its message still names 9 (`++notices
  === MaxNotices + 2`) keeps its 9-notice child passing, so it must exit 1 through the self-exit line with the 10-notice
  failure and without the 9-notice one; replacing the 10-notice check with `if (false)` is caught. The lenient-limit
  copy's own did-not-apply cannot happen: its edit matches the very same text as the strict-limit edit (which runs first
  and whose miss already ends the proofs), so the miss is proven on the strict edit only (P8-46). Both limit copies are
  text edits of the annotate line: a scratch copy (annotate-reformatted) whose test reads `++notices === 1 + MaxNotices`
  (same meaning) runs the strict-limit proof and must exit 1 through the self-exit line with its named did-not-apply, so
  a reformatted annotate line never leaves the limit copies silently untested.
- **Limits:** the first bullet of Limits below (the evidence sentence P8-30 extended to stacked and staggered openings and the two compiled layouts) names the same projects as this list; keep the two in step.
- **Planted breaks, each with its own error code:** POSITION accessor 1000 vertices too long (`ACCESSOR_TOO_LONG`),
  first index equal to the vertex count (`ACCESSOR_INDEX_OOB`), POSITION min below / max above the data
  (`ACCESSOR_MIN_MISMATCH`, `ACCESSOR_MAX_MISMATCH`), POSITION buffer view byteStride 8 (`ACCESSOR_SMALL_BYTESTRIDE`)
  and POSITION byteOffset off by 2 bytes (`ACCESSOR_OFFSET_ALIGNMENT`), each in both forms; GLB BIN chunk length past
  the end of the file (`GLB_CHUNK_TOO_BIG`), GLB magic with its last byte changed (`GLB_INVALID_MAGIC`) and GLB version
  1 (`GLB_INVALID_VERSION`).
- **Local runs:** `--validator <dir holding node_modules/gltf-validator> --cli interfaces/cli/bin/Release/net8.0/Bim.Cli.dll --work <dir>`; without the validator, the CLI build or `dotnet` it prints a `SKIP` line with the reason and exits 0 (`--require`, used in CI, turns that into an error).

## CLI

`dotnet interfaces/cli/bin/Release/net8.0/Bim.Cli.dll export-gltf project.json output.glb` (or `output.gltf`). Arguments are positional like the other CLI verbs. `project.json` is a BIM-IR `Project` in the default `System.Text.Json` form the other verbs read, read through the CLI's bounded reader (8 MiB, regular file, no links; `input_*` codes). The output path must end in `.glb` or `.gltf` (any case), hold no `:` other than a leading Windows drive designator (refused on every OS; on Windows `host.txt:model.glb` would be an NTFS alternate data stream of `host.txt`), sit in an existing directory that is not a link, not be a link itself (dangling links included) or a Windows `\\.\`/`\\?\` device path, and not exist: the file is created exclusively and never replaced. The output path is checked before the input is read.

- Success, exit 0: `{"status":"succeeded","format":"glb","output":"<path as given>","bytes":N,"sha256":"<upper-case hex>","elements":N,"openings":N}`. The bytes are exactly `ExportGlb`, or `ExportGltf` as UTF-8 without BOM, so rerunning on the same input gives the same bytes.
- Refusal, exit 1, nothing written: `{"status":"failed","code":"<code>"}`; exporter refusals (codes below) add `"detail"`. CLI codes: `output_path_invalid` (empty, unparsable, or a `:` after the drive designator), `output_extension_unsupported`, `output_directory_not_found`, `output_link_rejected`, `output_not_regular_file`, `output_exists`, `output_io_error` (the exclusive create or write failed for another reason; `detail` is the .NET exception type name only), `bim_ir_json_invalid`, the `input_*` codes, and the usage text for a wrong argument count.

## Import into Blender

File → Import → glTF 2.0 (.glb/.gltf), pick the file. The importer converts glTF Y-up back to its Z-up, so BIM X/Y/Z become Blender X/Y/Z in metres. Element identity shows on each object under Object Properties → Custom Properties (`bim_id`, `kind`, `level`; `type` is null and Blender may omit it). The project root object carries `bim_project_id`, `revision`, `schema`.

## Mapping

- Units are metres. BIM Z-up maps to glTF Y-up as (x, y, z) → (x, z, −y), a proper rotation, so winding stays counter-clockwise.
- One root node `project <id>` (extras `schema` = `bim-agentic-os.gltf/1`, `bim_project_id`, `revision`, `units` = `m`, `up` = `Y`). Its children are one node per element in element order, named `<kind> <id>`, with extras `{bim_id, kind, type, level}`. BIM-IR carries no element type, so `type` is always `null`. `level` is the element's first level dependency, else the level of its first dependency that has one (a space gets its walls' level, a sheet its plan's), or `null`. A level's `level` is itself.
- Wall: one mesh, a flat-shaded box of 24 vertices and 12 triangles with normals. The axis is the centre line; thickness is split equally to each side; it stands from its level elevation (0 without a level) up by its height. Material `bim-wall`.
- Space: one mesh, its clear interior rectangle at its level elevation (BIM-IR has no space height), 4 vertices and 2 triangles with an up normal. Material `bim-space`, double-sided.
- Level: an empty node translated to (0, elevation, 0). Plan, schedule and sheet have no geometry in BIM-IR; they are empty nodes at the origin that carry identity only.
- Door and window (P8-07): BIM-IR carries them as `IntentCompiler` emits them, kind `door`/`window`, geometry `[ax, ay, bx, by, sill, height]` (the opening's two ends on its host's axis, then sill and height above the host base) and dependencies `[level, host wall]`; `GeometryCodec` has no typed view for them, so the exporter reads that layout directly (no schema change). The host is the opening's single wall dependency. The opening's own node is empty (no mesh) and its extras add `host` (the host wall id) after `level`. Openings are rectangles in the host's wall plane (distance along the axis × height above the host base). Each host wall's axis is split at every opening end (ends within `OpeningTolerance` of each other, of the axis start or of its end are one break point), and each stretch between break points keeps, bottom up, the height ranges no opening covers; each range is one box of 24 vertices and 12 triangles, all in the wall's one mesh. So a lone opening gives the pier before it, the part below it (when its sill is above the base), the part above it (when its head is below the top) and the pier after it; a transom window above a door, or windows stacked in one stretch, keep the solid bands between them. A box's ends are `A + t·u` on the axis (exactly `A` at 0 and `B` at the axis length), so its long faces sit exactly thickness/2 either side of the axis even when an opening end is up to 1e-6 m off it. End points are sorted along the host, so their order and the element order do not change the bytes. Adjacent boxes share coincident faces (not merged), so a split wall is a set of closed boxes rather than one closed manifold. A wall without openings is the same single box as before (golden bytes unchanged).
- Hosted openings `[offset, width]` (the other door/window layout `DocRegeneration` reads) carry no sill or height, so they are refused (`gltf_opening_geometry`) rather than guessed. Kind `opening`, floors/slabs and arc walls are not in BIM-IR's geometry codec and stay refused (`geometry_kind_unsupported`) or absent.
- Buffers: one buffer, three buffer views (all positions, all normals, all `UNSIGNED_INT` indices) with `byteStride` 12 on the two shared vertex views; every POSITION accessor has exact `min`/`max`. Materials appear only for kinds that have a mesh. An empty project gives a root node and no buffer (a GLB with only the JSON chunk).

## Determinism

The same `Project` gives the same bytes on every OS and culture: fixed member order, invariant shortest round-trip float32 text (zero always `0`), little-endian binary, no timestamps or random ids. `tests/gltf` checks golden SHA-256 values for the fixture `.glb`, `.gltf` and the empty project, and (P8-07) for the opening fixture `.glb` and `.gltf` (a 6 m wall with a door and a window); the goldens come from an independent byte-level reimplementation (Python, which reproduces the P8-04 goldens before producing the opening ones), asserted on Linux, Windows and macOS.

## Refusals

`GltfExportException.Code`: `bim_ir_invalid` (null project, elements or element members), `gltf_too_many_elements` (more than `MaxElements` = 10 000, checked before any other work), the Core `Compiler.Validate` codes (`duplicate_id`, `units`, `missing_dependency`, `wall_geometry`, `dependency_cycle`) and `GeometryCodec` codes (`geometry_kind_unsupported`, `level_geometry`, `space_geometry`, `documentation_geometry`), `gltf_space_geometry` (space width or depth not positive), `gltf_opening_geometry` (a door/window whose geometry is not 6 values, or whose width or height is not positive), `gltf_opening_host` (not exactly one wall dependency), `gltf_opening_outside_wall` (an end more than `OpeningTolerance` = 1e-6 m off the host axis or past its ends, a negative sill, or a head above the wall top), `gltf_opening_overlap` (two openings on one host overlap by more than 1e-6 m both along the axis and in height; touching, such as a window sill on a door head, is fine), `gltf_precision` (any coordinate beyond ±1e4 m, including a wall top and the wall face corners thickness/2 either side of the axis, or a wall axis, height, thickness, space size, opening width or height, or a remaining pier, sill wall, lintel or band between stacked openings under 1 mm (gaps up to 1e-6 m are snapped closed); float32 values near 1e4 m are 2^-10 m, about 0.98 mm, apart), and `output_exists` (`WriteGlb`, `WriteGltf` and `WriteNew(bytes, path)` never replace a file or directory; Windows reports a directory as access denied, which is mapped to the same code). If writing fails after `WriteGlb` created the file, it deletes that file and rethrows the original exception, so no truncated `.glb` is left.

## Limits

- Not exercised in Blender itself; evidence is the structural validation in `tests/gltf` plus the Khronos glTF-Validator run in CI on the CLI-exported fixtures, a diagonal wall with a window, a transom over a door, stacked and staggered openings, a compiled layout intent and a compiled two-level layout intent (integration-tested (gltf validator), P8-20, P8-23, P8-30).
- The CLI link check covers the output path and its immediate parent directory only; links further up the parent chain (for example macOS `/var` → `/private/var`) are followed.
- Openings are rectangular through-cuts only: no frames, panels, glass, swing or reveal geometry, and the opening's own level is not used (its sill is measured from the host base, as `IntentCompiler` emits it).
- Wall joins are not resolved: corner walls overlap by half a thickness, as their centre-line boxes do.
