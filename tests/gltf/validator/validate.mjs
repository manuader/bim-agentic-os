// P8-20/P8-23/P8-30 Khronos glTF-Validator check of the export-gltf verb.
//
// Exports projects through the CLI verb as .glb and .gltf and runs every file through the Khronos glTF-Validator (npm
// gltf-validator, Apache-2.0); every file must report 0 errors. The projects (fixtures/):
//   walls, openings, empty   the tests/gltf fixtures; each envelope and its bytes are checked against the golden SHA-256
//                            values tests/gltf/Program.cs asserts; empty.gltf (no golden of its own) must equal the JSON
//                            chunk of the golden-checked empty.glb (padding removed: an empty project has no buffer, so
//                            the .gltf text and the GLB JSON chunk are one JSON).
//   diagonal-window          the tests/gltf diagonal host on an elevated level with a window (axis (1,1)->(4,5)).
//   transom-door             the tests/gltf transom window above a door on one stretch of a host wall (with a space).
//   layout                   a compiled layout intent: layout.intent.json (one room, a door south, a window north, the
//                            tests/gltf compiled-intent case) committed through the CLI (`init` of layout-head.json,
//                            then `apply-intent`, i.e. IntentCompiler), and the committed store head is exported.
//   multi-level              a compiled two-level layout (multi-level.intent.json, compiled like layout): the ground room
//                            has stacked windows and a transom staggered over a door; the first floor has two rooms
//                            sharing a wall, each with a window.
//   stacked-windows          the tests/gltf stacked case: two windows one above the other on one stretch of a wall.
//   staggered-door-window    the tests/gltf staggered case: a door and a window over partly overlapping stretches.
// Every report's listed messages are counted per severity and must equal its numErrors, numWarnings, numInfos and
// numHints (maxIssues 0, so nothing may be truncated); warnings, infos and hints are listed. The count check is shown
// not to be vacuous: synthetic reports (1 error, 2 warnings, 3 infos, 4 hints) with one warning, info or hint removed or
// moved, or with truncated removed or set, must each be flagged, and mutants of the real countProblems source
// (wrong-index, numErrors-only, total-only, dropped-truncated, truncated-only-when-true) must each be caught (the
// synthetic count proof, a required check that also runs on a local skip); a real report with one message removed must
// be flagged by it. The mutants are text edits of the live countProblems source; after a refactor an edit that no longer
// matches fails as did-not-apply (never silently untested). The skip guard is proven: a failure planted before a local
// skip (a self-test child) must exit 1; a failed self-test ends the run by itself (exit 1 before skipOrFail), shown on a
// scratch copy with the guard line removed from skipOrFail (a guard written over several lines fails as did-not-apply).
// The step emits at most 9 of its own notices (GitHub's per-step limit is 10); a 10th fails the run as it is emitted,
// pinned by a self-test child that plants 10 notices before the local skip, and a child that plants exactly 9 must still
// skip with exit 0 (so a stricter limit, the 9th failing, is caught too). The children plant the literal counts 10 and 9,
// not counts computed from MaxNotices, so MaxNotices itself is pinned to 9 (8 or 12 fails a child). The 9-notice child's
// failure path is pinned on its own by a scratch copy whose limit fails at the 9th notice with a message still naming 9;
// the 10-notice child's by a copy whose limit fails only at the 11th notice (message still naming 9).
// Planted broken copies must each be reported with their own validator error code, so the check is not vacuous:
//   accessor longer than its buffer view (openings, .gltf and .glb)     ACCESSOR_TOO_LONG
//   an index past the vertex count (openings, .gltf and .glb)           ACCESSOR_INDEX_OOB
//   POSITION min below the data / max above it (.gltf and .glb)         ACCESSOR_MIN_MISMATCH / ACCESSOR_MAX_MISMATCH
//   GLB BIN chunk length 4 bytes past the end of the file (.glb)        GLB_CHUNK_TOO_BIG
//   GLB magic with its last byte changed (.glb)                         GLB_INVALID_MAGIC
//   GLB container version 1 (.glb)                                      GLB_INVALID_VERSION
//   POSITION buffer view byteStride 8 (.gltf and .glb)                  ACCESSOR_SMALL_BYTESTRIDE
//   POSITION accessor byteOffset not a multiple of 4 (.gltf and .glb)   ACCESSOR_OFFSET_ALIGNMENT
//
// usage: node tests/gltf/validator/validate.mjs [--require] --validator <dir with node_modules/gltf-validator>
//            --cli <Bim.Cli.dll> --work <directory> [--dotnet <dotnet>]
// Without --require a missing validator, CLI build or dotnet is a stated SKIP (exit 0); CI passes --require.
import { createHash } from 'node:crypto';
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { createRequire } from 'node:module';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const repo = path.resolve(here, '..', '..', '..');
const ExpectedLicence = 'Apache-2.0';
const Severity = ['error', 'warning', 'info', 'hint'];
const CountField = ['numErrors', 'numWarnings', 'numInfos', 'numHints'];

const args = { require: false, validator: process.env.GLTF_VALIDATOR_DIR ?? '', cli: '', work: '', dotnet: 'dotnet' };
for (let i = 2; i < process.argv.length; i++) {
  const a = process.argv[i];
  if (a === '--require') args.require = true;
  else if (['--validator', '--cli', '--work', '--dotnet'].includes(a) && i + 1 < process.argv.length) args[a.slice(2)] = process.argv[++i];
  else { console.log(`::error title=gltf-validator::unknown or incomplete argument ${a}`); process.exit(2); }
}

const escape = (s) => String(s).replace(/%/g, '%25').replace(/\r/g, '%0D').replace(/\n/g, '%0A');
// GitHub shows at most 10 annotations of a kind per step, so the harness emits at most MaxNotices notices (one per kind
// of result) and a run that emits more fails: a failure is never hidden behind proof notices.
const MaxNotices = 9;
let notices = 0;
// The limit is checked as each notice is emitted (the step's MaxNotices + 1-th notice fails the run at once, before any
// skip or the end of the run), so it covers only the notices this harness prints, not those of other steps or tools.
const annotate = (level, title, message) => {
  console.log(`::${level} title=${title}::${escape(message)}`);
  if (level === 'notice' && ++notices === MaxNotices + 1) fail('gltf-validator', `the step emitted more than ${MaxNotices} notices (notice ${notices}: ${title}); fold them so GitHub's per-step annotation limit cannot hide a failure`);
};
let failures = 0;
const fail = (title, message) => { failures++; annotate('error', title, message); };
const pass = (message) => console.log('PASS ' + message);

// ---------------- the count check flags every severity and the truncated flag (synthetic reports) ----------------
// Pure, so it runs before any prerequisite (also on a local skip) and is a required check, not a notice; its results are
// the synthetic count proof (SyntheticProof, also the title of its notice and failures). The base report lists 1 error,
// 2 warnings, 3 infos and 4 hints with matching counts and must pass: every count differs, so a count field compared with
// another severity's listed messages (a wrong index) already flags the base. Each variant must be flagged: one warning,
// info or hint removed (counts kept); a message moved to another severity (the total kept); the truncated flag removed or
// set. Mutants of the real countProblems (its own source text, edited and compiled here, not a re-implementation) must
// each flag the base or miss a variant, and the unmutated source compiled the same way must pass, so the proof is not
// vacuous. A wrong-index mutant must print the count it compared (it reads its own index), so a failure message never
// shows a count other than the one the check used.
const SyntheticProof = 'gltf-validator-count-synthetic';
// Set only in the skip-guard self-test children (below), which skip the synthetic proof so their exit reflects the skip
// guard alone.
const SelfTest = process.env.GLTF_VALIDATOR_SELF_TEST ?? '';
const syntheticLines = [];
if (!SelfTest) {
  const msg = (severity, code) => ({ code, severity, message: 'synthetic', pointer: '/' });
  const of = (severity, n) => Array.from({ length: n }, (_, k) => msg(severity, `SYN_${Severity[severity].toUpperCase()}_${k}`));
  const [E, W, I, H] = [of(0, 1), of(1, 2), of(2, 3), of(3, 4)];
  const counts = { numErrors: 1, numWarnings: 2, numInfos: 3, numHints: 4 };
  const base = { issues: { ...counts, truncated: false }, messages: [...E, ...W, ...I, ...H] };
  const moved = (from, to) => base.messages.map((m) => (m === [E, W, I, H][from][0] ? { ...m, severity: to } : m));
  const variants = [
    { name: 'one listed warning removed', issues: base.issues, messages: [...E, ...W.slice(1), ...I, ...H] },
    { name: 'one listed info removed', issues: base.issues, messages: [...E, ...W, ...I.slice(1), ...H] },
    { name: 'one listed hint removed', issues: base.issues, messages: [...E, ...W, ...I, ...H.slice(1)] },
    { name: 'a warning listed as an info', issues: base.issues, messages: moved(1, 2) },
    { name: 'an info listed as a hint', issues: base.issues, messages: moved(2, 3) },
    { name: 'a hint listed as a warning', issues: base.issues, messages: moved(3, 1) },
    { name: 'truncated removed', issues: { ...counts }, messages: base.messages },
    { name: 'truncated true', issues: { ...counts, truncated: true }, messages: base.messages },
  ];
  const listedOf = (messages, s) => messages.filter((m) => m.severity === s).length;
  const onBase = countProblems(base.issues, base.messages);
  if (onBase.length) fail(SyntheticProof, `the synthetic base report (1 error, 2 warnings, 3 infos, 4 hints, counts matching, not truncated) is flagged: ${onBase.join(', ')}`);
  else pass('count check accepts the synthetic base report (1 error, 2 warnings, 3 infos, 4 hints; not truncated)');
  for (const v of variants) {
    const problems = countProblems(v.issues, v.messages);
    if (problems.length === 0) fail(SyntheticProof, `the count check does not flag the synthetic report with ${v.name}`);
    else pass(`count check flags the synthetic report with ${v.name} (${problems.join(', ')})`);
  }
  syntheticLines.push(`base 1 error, 2 warnings, 3 infos, 4 hints accepted; ${variants.length} variants flagged (${variants.map((v) => v.name).join('; ')})`);

  // Mutants of the real countProblems: each edit is applied to countProblems.toString() (the function this harness runs
  // on every report) and must change it; the result is compiled with the same CountField. index (wrong-index mutants
  // only) is the severity offset whose listed count must appear in every base problem message.
  const source = countProblems.toString();
  const compile = (text) => new Function('CountField', `return (${text});`)(CountField);
  const loop = /CountField\.forEach\([\s\S]*?\}\);/;
  const mutants = [
    ...[1, 2, 3].map((k) => ({ name: `wrong-index (s + ${k})`, index: k, edit: (t) => t.replace('listed(s)', `listed((s + ${k}) % 4)`) })),
    { name: 'numErrors-only', edit: (t) => t.replace('CountField.forEach(', 'CountField.slice(0, 1).forEach(') },
    { name: 'total-only', edit: (t) => t.replace(loop, "if (CountField.reduce((a, f) => a + i[f], 0) !== messages.length) problems.push('total');") },
    { name: 'dropped-truncated', edit: (t) => t.replace(/if \(i\.truncated !== false\)[^\n]*\n/, '') },
    { name: 'truncated-only-when-true', edit: (t) => t.replace('i.truncated !== false', 'i.truncated === true') },
  ];
  const judge = (check) => ({
    onBase: check(base.issues, base.messages),
    missed: variants.filter((v) => check(v.issues, v.messages).length === 0).map((v) => v.name),
  });
  const control = judge(compile(source));
  if (control.onBase.length || control.missed.length) fail(SyntheticProof, `the unmutated countProblems source, compiled for the mutants, ${control.onBase.length ? 'flags the base (' + control.onBase.join(', ') + ')' : 'misses: ' + control.missed.join('; ')}`);
  else pass('the unmutated countProblems source, compiled for the mutants, accepts the base and flags every variant');
  for (const m of mutants) {
    const text = m.edit(source);
    if (text === source) { fail(SyntheticProof, `mutant ${m.name} did not apply to the countProblems source, so it was not tested`); continue; }
    let r;
    try { r = judge(compile(text)); } catch (error) { fail(SyntheticProof, `mutant ${m.name} does not compile: ${error.message}`); continue; }
    if (!r.onBase.length && !r.missed.length) { fail(SyntheticProof, `mutant ${m.name} of countProblems is not caught by the synthetic reports`); continue; }
    if (m.index) {
      const wrong = CountField.map((f, s) => `${f} ${counts[f]} vs ${listedOf(base.messages, (s + m.index) % 4)} listed`).filter((w) => !r.onBase.includes(w));
      if (wrong.length) { fail(SyntheticProof, `mutant ${m.name} flags the base but its messages do not print the count it compared: expected ${wrong.join(', ')}; got ${r.onBase.join(', ')}`); continue; }
    }
    const how = r.onBase.length ? `flags the matching base (${r.onBase.join(', ')})` : `misses: ${r.missed.join('; ')}`;
    pass(`mutant ${m.name} of countProblems is caught: it ${how}`);
    syntheticLines.push(`mutant ${m.name} caught: ${how}`);
  }
}
if (!SelfTest) annotate('notice', SyntheticProof, syntheticLines.join('\n'));

// ---------------- the skip guard: earlier failures make a local skip exit 1 ----------------
// The harness runs itself as a child with no validator (so it reaches the local skip) and no --require: clean, it must
// print SKIP and exit 0; with a failure planted before the skip it must exit 1 with the skipOrFail guard line and no
// SKIP. Without the guard in skipOrFail the planted child would skip with exit 0, and this check fails. A third child
// plants 10 notices before the skip and must fail on the notice limit (exit 1, guard line, no SKIP); a fourth plants
// exactly 9 and must skip with exit 0. The counts are literals (PinnedOver, PinnedLimit), not MaxNotices + 1 and
// MaxNotices, so the limit itself is pinned to 9: MaxNotices = 8 or 12 fails one of the two children.
// The self-exit sentence: one constant, read by the self-exit log line and by the selfExited check.
const SelfExit = 'the skip-guard self-test failed, so the run stops before any skip';
// The grandchild fields the unguarded proof's failure ends with, in this order, each one JSON string: its last stdout
// line, its stderr (first 400 characters) and the stderr line its error starts on, read by the broken-plant check.
const ErrorLineAt = '; error line ';
const GrandchildFields = ['; last line ', '; stderr ', ErrorLineAt];
// The notice limit the self-test children plant at and over: literals, so a changed MaxNotices is caught.
const PinnedLimit = 9;
const PinnedOver = 10;
// A self-test child must never see the copy markers (they are removed from the child env before the first child runs).
if (SelfTest && (process.env.GLTF_VALIDATOR_COPY_OF !== undefined || process.env.GLTF_VALIDATOR_COPY_PATH !== undefined)) fail('gltf-validator-skip-guard', `self-test child ${SelfTest} inherited the copy markers (GLTF_VALIDATOR_COPY_OF ${process.env.GLTF_VALIDATOR_COPY_OF ?? 'unset'}, GLTF_VALIDATOR_COPY_PATH ${process.env.GLTF_VALIDATOR_COPY_PATH ?? 'unset'})`);
if (SelfTest === 'plant-failure') fail('gltf-validator-skip-guard', 'planted failure before the local skip (self-test child)');
else if (SelfTest === 'too-many-notices' || SelfTest === 'notices-at-limit') {
  // Literal counts, not computed from MaxNotices: the limit itself is pinned to 9 (GitHub keeps 10 per step), so
  // MaxNotices = 8 fails the 9-notice child and MaxNotices = 10 or more lets the 10-notice child pass, and either fails.
  const planted = SelfTest === 'too-many-notices' ? PinnedOver : PinnedLimit;
  for (let k = 1; k <= planted; k++) annotate('notice', 'gltf-validator-self-test', `planted notice ${k} of ${planted} (self-test child)`);
}
else if (!SelfTest) {
  // A copy is marked by GLTF_VALIDATOR_COPY_OF (its role) and GLTF_VALIDATOR_COPY_PATH (its own path); a marker that does
  // not name this very file is refused, so an inherited marker cannot silently skip the copy proofs. The markers are read
  // and removed from the child env here, before the first child runs.
  const self = fileURLToPath(import.meta.url);
  const copyOf = process.env.GLTF_VALIDATOR_COPY_OF ?? '';
  const env = { ...process.env };
  delete env.GLTF_VALIDATOR_DIR;
  delete env.GLTF_VALIDATOR_COPY_OF;
  delete env.GLTF_VALIDATOR_COPY_PATH;
  let ok = true;
  if (copyOf && process.env.GLTF_VALIDATOR_COPY_PATH !== self) { ok = false; fail('gltf-validator-skip-guard', `GLTF_VALIDATOR_COPY_OF=${copyOf} is set but GLTF_VALIDATOR_COPY_PATH (${process.env.GLTF_VALIDATOR_COPY_PATH ?? 'unset'}) is not this file, so the scratch-copy proofs would be skipped`); }
  const child = (mode) => spawnSync(process.execPath, [self], { encoding: 'utf8', env: { ...env, GLTF_VALIDATOR_SELF_TEST: mode } });
  const last = (r) => String(r.stdout).trim().split('\n').pop()?.replace(/^::/, '') ?? '';
  const clean = child('clean');
  const planted = child('plant-failure');
  // Matched at the start of a line: a failure annotation quoting a child's last line does not count as that line.
  const skipped = (r) => /^SKIP gltf-validator: no glTF-Validator directory given/m.test(String(r.stdout));
  const guarded = (r) => /^gltf-validator: FAIL \(\d+ failures before the skip\)/m.test(String(r.stdout));
  const selfExited = (r) => String(r.stdout).split('\n').some((l) => /^gltf-validator: FAIL \(\d+ failures; /.test(l) && l.endsWith(`; ${SelfExit})`));
  const lines = [`clean child: exit ${clean.status}, ${skipped(clean) ? 'SKIP printed' : 'no SKIP'}`,
    `child with a planted failure: exit ${planted.status}, ${guarded(planted) ? 'guard line printed' : 'no guard line'}, ${skipped(planted) ? 'SKIP printed' : 'no SKIP'}`];
  if (clean.status !== 0 || !skipped(clean)) { ok = false; fail('gltf-validator-skip-guard', `the clean self-test child did not reach the local skip: ${lines[0]}; last line ${last(clean)}; stderr ${String(clean.stderr).slice(0, 400)}`); }
  else if (planted.status !== 1 || !guarded(planted) || skipped(planted)) { ok = false; fail('gltf-validator-skip-guard', `a failure planted before the local skip did not make the run exit 1: ${lines[1]}; last line ${last(planted)}; stderr ${String(planted.stderr).slice(0, 400)}`); }
  else pass('skip guard: ' + lines.join('; '));
  // More than 9 notices fail the run, also on a local skip: a child that plants 10 notices before the skip must exit 1
  // with the notice-limit failure (naming the limit 9) and the guard line, and no SKIP.
  const overLimit = (r) => new RegExp(`^::error title=gltf-validator::the step emitted more than ${PinnedLimit} notices`, 'm').test(String(r.stdout));
  const over = child('too-many-notices');
  const overLine = `child with ${PinnedOver} planted notices: exit ${over.status}, ${overLimit(over) ? 'notice-limit failure printed' : 'no notice-limit failure'}, ${guarded(over) ? 'guard line printed' : 'no guard line'}, ${skipped(over) ? 'SKIP printed' : 'no SKIP'}`;
  lines.push(overLine);
  if (over.status !== 1 || !overLimit(over) || !guarded(over) || skipped(over)) { ok = false; fail('gltf-validator-notice-limit', `${PinnedOver} notices before the local skip did not fail the run: ${overLine}; last line ${last(over)}; stderr ${String(over.stderr).slice(0, 400)}`); }
  else pass('notice limit: ' + overLine);
  // Exactly 9 notices are allowed: a child that plants 9 notices before the skip must exit 0 with SKIP and no
  // notice-limit failure, so a stricter limit (the 9th notice failing) is caught.
  const atLimit = child('notices-at-limit');
  const atLimitLine = `child with ${PinnedLimit} planted notices: exit ${atLimit.status}, ${overLimit(atLimit) ? 'notice-limit failure printed' : 'no notice-limit failure'}, ${skipped(atLimit) ? 'SKIP printed' : 'no SKIP'}`;
  lines.push(atLimitLine);
  if (atLimit.status !== 0 || overLimit(atLimit) || !skipped(atLimit)) { ok = false; fail('gltf-validator-notice-limit', `exactly ${PinnedLimit} notices before the local skip did not skip with exit 0 (the limit is stricter than ${PinnedLimit}): ${atLimitLine}; last line ${last(atLimit)}; stderr ${String(atLimit.stderr).slice(0, 400)}`); }
  else pass('notice limit: ' + atLimitLine);
  // The self-exit sentence lives in one constant: the harness source holds it once (its definition).
  const text = fs.readFileSync(self, 'utf8');
  const sentenceCount = text.split(SelfExit).length - 1;
  if (sentenceCount !== 1) { ok = false; fail('gltf-validator-skip-guard', `the self-exit sentence appears ${sentenceCount} times in the harness source; it must be one shared constant (SelfExit) read by the self-exit line and the selfExited check`); }
  // A failed self-test must end the run by itself, not through the guard it tests. Scratch copies of this harness (text
  // edits of the live source, each failing as did-not-apply if its line moves) run with no validator and no --require,
  // each in a temporary directory:
  //   unguarded   the guard line removed from skipOrFail: its planted child skips, so its self-test fails and it must
  //               exit 1 by itself (the self-exit line), with no guard line and no SKIP;
  //   altered     the guard line rewritten so the unguarded edit cannot match: its own unguarded copy does not apply, and
  //               that did-not-apply failure must also end it by itself (the self-exit line), not through the guard;
  //   multi-line  the guard written over several lines: its own unguarded edit must fail as did-not-apply with that
  //               wording (and end it by itself), never produce a copy that does not parse.
  //   open-template, open-quote  a template, or a '...' string continued by a backslash, left open at the end of the
  //               guard line (closed on the next): the line is not complete, so it fails as did-not-apply like
  //               multi-line.
  //   string-bracket  a one-line guard whose message holds an unmatched ( in template text and an unmatched { in string
  //               text: brackets inside quotes are not code, so it is not reported as written over several lines; its
  //               own unguarded copy applies and fails as it should, and it skips with exit 0.
  //   string-bracket-escaped  the same with "...(", an escaped \' before a ( inside '...' and a trailing // ( comment, so
  //               dropping the double-quote case, the escape skip or the comment cut is caught.
  //   open-brace  the whole one-line guard followed by a { opened at the end of its line and closed on the next
  //               (parentheses balanced): dropping the {} count from closed() is caught; did-not-apply like multi-line.
  //   block-comment, nested-template  documented-accepted limits, not supported: a /* ( */ comment on the guard
  //               line, or a template holding a ( nested in a template's ${...}; the ( counts as code, so each is
  //               refused as written over several lines (did-not-apply), although the guard is one line and the copy
  //               parses.
  //   regex-quote, regex-bracket  documented-accepted limits, not supported: a regex literal /'/ on the guard line (its
  //               quote opens a string for this check, left open at the end of the line) or /[(]/ (its ( counts as
  //               code); each is refused as written over several lines (did-not-apply), although the copy parses.
  //   regex-quote-multi  documented-accepted: a guard really over several lines whose first line hides (() => { between
  //               two regex quotes /'/: taken as one line, so its unguarded copy does not parse and that proof fails.
  //   regex-slashes  documented-accepted: a regex literal /[//(]/ on the guard line: its // is read as a comment and cuts
  //               the line (the ( is not counted), so the guard is taken as one line and its unguarded proof passes.
  //   regex-slashes-cut  documented-accepted: a guard really over several lines whose first line holds /[//]/ before a
  //               real (() => {: the // cuts those brackets off, so it is taken as one line, its unguarded copy does not
  //               parse and that proof fails (pinned like regex-quote-multi).
  //   unguarded-throws  the broken-plant check's control: a top-level throw once the guard line is gone, so its
  //               unguarded copy parses but exits 1 with an Error, not a SyntaxError; the broken check must refuse it on
  //               that alone.
  //   stdout-syntax-error  unguarded-throws whose unguarded copy first prints a SyntaxError line on stdout: only the
  //               reported stderr may be read, so it is refused on the missing SyntaxError alone.
  //   long-source-line  regex-slashes-cut whose offending source line is 500 characters longer, so SyntaxError lies past
  //               the 400-character stderr cut: the broken check reads the line SyntaxError: starts and still finds it.
  //   typeerror-source-line  regex-slashes-cut whose offending source line starts with the label `TypeError: ;`: the
  //               broken check takes the first ^\w*Error: line after Node's caret line, not that quoted source line.
  //   field-markers  unguarded-throws whose unguarded copy prints `; stderr ` and `; error line ` on stdout and in its
  //               Error message: each grandchild field is one JSON string, so that text stays inside its own field.
  //   quote-percent  unguarded-throws whose unguarded copy prints a ", a %, a literal %0A and a closing backslash on
  //               stdout and in its Error message: the JSON scan's backslash skip and the %25 round-trip read them.
  //   no-caret    documented-accepted: an unguarded copy whose stderr has no caret line and starts with a line
  //               `XError: ...`: the error line is read from the top, so that line is taken (pinned; Node quotes a
  //               source line only above a caret line, so with none there is no quoted line to skip).
  //   trailing-text  regex-slashes-cut whose unguarded failure line goes on after its error line field: the fields
  //               must end the line, so it is not read (refused on the missing SyntaxError alone).
  //   strict-limit  the notice limit failing at the 9th notice (message still naming 9): only the 9-notice child can
  //               catch it, so the copy must report that failure alone (below).
  //   lenient-limit  the notice limit failing only at the 11th notice (message still naming 9): only the 10-notice child
  //               can catch it, so the copy must report that failure alone (below).
  //   annotate-reformatted  the annotate limit test rewritten with the same meaning (`1 + MaxNotices`): it runs the
  //               strict-limit proof, whose edit no longer matches, so it must fail with that named did-not-apply.
  //   comment-width  four code lines with a trailing // comment, 122 and three times 123 columns wide (two after a
  //               regex literal holding a quote, one of them escaping a slash): it runs the comment-width check, which
  //               must report the three 123-column lines alone (below), and leaves comment-width out of the proofs it
  //               prints as not run. Two more copies share the role: one 123-column line (the singular message) and
  //               no plant with a hard-coded notice listing comment-width (it passes and is read as listing it).
  //               Both of its verdicts come from the one call `[r, h].map(widthNoticeVerdict)`, pinned in the source:
  //               a verdict computed from copyProofsSkipped at the call site fails (below).
  //   duplicate-anchor  the hard-coded-notice copy's anchor written a second time (in a comment): it resolves only
  //               the comment-width edit points, so it must fail with the anchor's did-not-apply message alone.
  //   missing-anchor  the hard-coded-notice copy itself (its anchor gone) with the SelfTestLine also changed: it
  //               resolves only the comment-width edit points and must report the missing SelfTestLine together with
  //               the missing anchor, each with its did-not-apply message.
  //   anchor-only-missing  the hard-coded-notice copy itself (its anchor gone, the SelfTestLine intact): it resolves
  //               only the comment-width edit points and must fail with the missing anchor's did-not-apply message
  //               alone.
  // The altered, multi-line, open-template, open-quote, open-brace, block-comment, nested-template, regex-quote,
  // regex-bracket, regex-quote-multi, regex-slashes, regex-slashes-cut, unguarded-throws, stdout-syntax-error,
  // long-source-line, typeerror-source-line, field-markers, quote-percent, no-caret, trailing-text, string-bracket and
  // string-bracket-escaped copies run only the unguarded proof (they need it); the annotate-reformatted copy runs only
  // the strict-limit and lenient-limit proofs; the comment-width copy runs only the comment-width check; the
  // duplicate-anchor, missing-anchor and anchor-only-missing copies only resolve the comment-width edit points; the
  // unguarded copy, the strict-limit and lenient-limit copies and a copy marked with its own path (any other role) run
  // no copy proof. A run marked as a copy says in its notice which copy proofs it skipped. The plain run also starts
  // itself marked as a copy of this very file (no copy proof applies to it) and requires that notice.
  const CopyRoles = ['altered', 'multi-line', 'open-template', 'open-quote', 'open-brace', 'block-comment',
    'nested-template', 'regex-quote', 'regex-bracket', 'regex-quote-multi', 'regex-slashes', 'regex-slashes-cut',
    'unguarded-throws', 'stdout-syntax-error', 'long-source-line', 'typeerror-source-line', 'field-markers',
    'quote-percent', 'no-caret', 'trailing-text', 'string-bracket', 'string-bracket-escaped'];
  const LimitCopyRoles = ['annotate-reformatted'];
  const WidthCopyRole = 'comment-width';
  const AnchorCopyRoles = ['duplicate-anchor', 'missing-anchor', 'anchor-only-missing'];
  const runsUnguarded = !copyOf || CopyRoles.includes(copyOf);
  const runsLimitCopies = !copyOf || LimitCopyRoles.includes(copyOf);
  // The proofs a copy with this role lists in its notice as not run: every copy role (its own too) and every proof
  // but the one it runs (unguarded, or strict-limit and lenient-limit). Only the comment-width copy leaves its own
  // role out, since comment-width names the check it runs.
  const copyProofsSkipped = (role) => [...CopyRoles, ...LimitCopyRoles, ...AnchorCopyRoles,
    ...(role === WidthCopyRole ? [] : [WidthCopyRole]),
    ...(CopyRoles.includes(role) ? [] : ['unguarded']),
    ...(LimitCopyRoles.includes(role) ? [] : ['strict-limit', 'lenient-limit']), 'marked-copy'];
  if (!copyOf) {
    const marked = spawnSync(process.execPath, [self], { encoding: 'utf8', env: { ...env, GLTF_VALIDATOR_COPY_OF: self, GLTF_VALIDATOR_COPY_PATH: self } });
    const notice = String(marked.stdout).split('\n').find((l) => l.startsWith('::notice title=gltf-validator-skip-guard::')) ?? '';
    const said = notice.includes('copy proofs skipped');
    const markedLine = `run marked as a copy of this harness: exit ${marked.status}, ${said ? 'copy proofs skipped stated in its notice' : 'no copy-proofs-skipped notice'}, ${skipped(marked) ? 'SKIP printed' : 'no SKIP'}`;
    lines.push(markedLine);
    if (marked.status !== 0 || !said || !skipped(marked)) { ok = false; fail('gltf-validator-skip-guard', `a run marked as a copy does not state that the copy proofs were skipped: ${markedLine}; last line ${last(marked)}; stderr ${String(marked.stderr).slice(0, 400)}`); }
    else pass('skip guard: ' + markedLine);
  } else {
    // Printed on stdout too, so it is read also when the copy fails (its notice is emitted only on success).
    const copyNotice = `copy proofs skipped: this run is marked as a copy (GLTF_VALIDATOR_COPY_OF ${copyOf}), so the `
      + `${copyProofsSkipped(copyOf).join(', ')} proofs were not run`;
    console.log(copyNotice);
    lines.push(copyNotice);
  }
  const runCopy = (role, edited) => {
    const dir = fs.mkdtempSync(path.join(os.tmpdir(), `gltf-validator-${role}-`));
    const copy = path.join(dir, 'validate.mjs');
    fs.writeFileSync(copy, edited);
    const r = spawnSync(process.execPath, [copy], { encoding: 'utf8', env: { ...env, GLTF_VALIDATOR_COPY_OF: role, GLTF_VALIDATOR_COPY_PATH: copy } });
    fs.rmSync(dir, { recursive: true, force: true });
    return r;
  };
  const shownCopy = (r) => `exit ${r.status}, ${selfExited(r) ? 'self-exit line printed' : 'no self-exit line'}, ${guarded(r) ? 'guard line printed' : 'no guard line'}, ${skipped(r) ? 'SKIP printed' : 'no SKIP'}`;
  if (ok && !copyOf) {
    const edited = text.replace(/(\nfunction skipOrFail\(reason\) \{\n[ \t]*)if \(failures\)/, '$1if (failures > 0)');
    if (edited === text) { ok = false; fail('gltf-validator-skip-guard', 'the guard line `if (failures) ...` was not found at the top of skipOrFail, so the altered scratch copy did not apply and was not run'); }
    else {
      const r = runCopy('altered', edited);
      const notApplied = String(r.stdout).includes('so the unguarded scratch copy did not apply and was not run');
      const line = `scratch copy with the skipOrFail guard line altered (its unguarded copy cannot apply): ${shownCopy(r)}, ${notApplied ? 'did-not-apply reported' : 'no did-not-apply'}`;
      lines.push(line);
      if (r.status !== 1 || !selfExited(r) || !notApplied || guarded(r) || skipped(r)) { ok = false; fail('gltf-validator-skip-guard', `a did-not-apply scratch copy does not end the run by itself: ${line}; last line ${last(r)}; stderr ${String(r.stderr).slice(0, 400)}`); }
      else pass('skip guard: ' + line);
    }
  }
  // The 9-notice child's own failure path (a limit stricter than 9), shown on its own: a scratch copy (strict-limit)
  // whose annotate test is `++notices === MaxNotices`, so it fails at the 9th notice while its message still names 9:
  // its 10-notice child still passes and only its 9-notice child can catch it. The copy must exit 1 through the
  // self-exit line with the 9-notice failure and without the 10-notice one, so a harness whose 9-notice check never
  // fails is caught. Its edit needs the annotate line exactly as written: a reformatted line fails as did-not-apply
  // (annotate-reformatted).
  if (ok && runsLimitCopies) {
    const edited = text.replace(/(\n  if \(level === 'notice' && \+\+notices === MaxNotices) \+ 1\)/, '$1)');
    if (edited === text) { ok = false; fail('gltf-validator-notice-limit', 'the notice-limit test `++notices === MaxNotices + 1` was not found in annotate, so the strict-limit scratch copy did not apply and was not run'); }
    else {
      const r = runCopy('strict-limit', edited);
      const out = String(r.stdout);
      const atLimitFailed = out.includes(`::error title=gltf-validator-notice-limit::exactly ${PinnedLimit} notices before the local skip did not skip with exit 0`);
      const overFailed = out.includes(`::error title=gltf-validator-notice-limit::${PinnedOver} notices before the local skip did not fail the run`);
      const line = `scratch copy whose notice limit fails at the ${PinnedLimit}th notice: ${shownCopy(r)}, ${atLimitFailed ? `${PinnedLimit}-notice failure reported` : `no ${PinnedLimit}-notice failure`}, ${overFailed ? `${PinnedOver}-notice failure reported` : `no ${PinnedOver}-notice failure`}`;
      lines.push(line);
      if (r.status !== 1 || !selfExited(r) || !atLimitFailed || overFailed || guarded(r) || skipped(r)) { ok = false; fail('gltf-validator-notice-limit', `a notice limit stricter than ${PinnedLimit} is not caught by the ${PinnedLimit}-notice child alone: ${line}; last line ${last(r)}; stderr ${String(r.stderr).slice(0, 400)}`); }
      else pass('notice limit: ' + line);
    }
  }
  // The 10-notice child's own failure path (a limit more lenient than 9), shown the same way: a scratch copy
  // (lenient-limit) whose annotate test is `++notices === MaxNotices + 2`, so it fails only at the 11th notice while its
  // message still names 9: its 9-notice child still passes and only its 10-notice child can catch it. The copy must exit
  // 1 through the self-exit line with the 10-notice failure and without the 9-notice one, so a harness whose 10-notice
  // check never fails (replaced by if (false)) is caught.
  // Its did-not-apply branch below is unreachable: the strict-limit and lenient-limit patterns match the very same text
  // (`++notices === MaxNotices + 1)` on the annotate line; only where the capture group ends differs, the strict
  // group being a prefix of this one), so whenever this edit misses, the strict edit (run first) missed too, which
  // already set ok to false and skips this proof. The miss is proven on the strict edit (annotate-reformatted); the
  // branch is kept so the two edits cannot silently diverge.
  if (ok && runsLimitCopies) {
    const edited = text.replace(/(\n  if \(level === 'notice' && \+\+notices === MaxNotices \+ )1\)/, '$12)');
    if (edited === text) { ok = false; fail('gltf-validator-notice-limit', 'the notice-limit test `++notices === MaxNotices + 1` was not found in annotate, so the lenient-limit scratch copy did not apply and was not run'); }
    else {
      const r = runCopy('lenient-limit', edited);
      const out = String(r.stdout);
      const atLimitFailed = out.includes(`::error title=gltf-validator-notice-limit::exactly ${PinnedLimit} notices before the local skip did not skip with exit 0`);
      const overFailed = out.includes(`::error title=gltf-validator-notice-limit::${PinnedOver} notices before the local skip did not fail the run`);
      const line = `scratch copy whose notice limit fails only at the ${PinnedOver + 1}th notice: ${shownCopy(r)}, ${overFailed ? `${PinnedOver}-notice failure reported` : `no ${PinnedOver}-notice failure`}, ${atLimitFailed ? `${PinnedLimit}-notice failure reported` : `no ${PinnedLimit}-notice failure`}`;
      lines.push(line);
      if (r.status !== 1 || !selfExited(r) || !overFailed || atLimitFailed || guarded(r) || skipped(r)) { ok = false; fail('gltf-validator-notice-limit', `a notice limit more lenient than ${PinnedLimit} is not caught by the ${PinnedOver}-notice child alone: ${line}; last line ${last(r)}; stderr ${String(r.stderr).slice(0, 400)}`); }
      else pass('notice limit: ' + line);
    }
  }
  // The limit-copy edits are text edits of the annotate line: a scratch copy (annotate-reformatted) whose limit test
  // reads `++notices === 1 + MaxNotices` (same meaning) runs the strict-limit proof, which must fail with its named
  // did-not-apply and end the copy through the self-exit line, never pass silently untested.
  if (ok && !copyOf) {
    const edited = text.replace(/(\n  if \(level === 'notice' && \+\+notices === )MaxNotices \+ 1\)/, '$11 + MaxNotices)');
    if (edited === text) { ok = false; fail('gltf-validator-notice-limit', 'the notice-limit test `++notices === MaxNotices + 1` was not found in annotate, so the annotate-reformatted scratch copy did not apply and was not run'); }
    else {
      const r = runCopy('annotate-reformatted', edited);
      const notApplied = String(r.stdout).includes('::error title=gltf-validator-notice-limit::the notice-limit test `++notices === MaxNotices + 1` was not found in annotate, so the strict-limit scratch copy did not apply and was not run');
      const line = `scratch copy with the annotate limit test reformatted: ${shownCopy(r)}, ${notApplied ? 'strict-limit did-not-apply reported' : 'no strict-limit did-not-apply'}`;
      lines.push(line);
      if (r.status !== 1 || !selfExited(r) || !notApplied || guarded(r) || skipped(r)) { ok = false; fail('gltf-validator-notice-limit', `a reformatted annotate line does not make the strict-limit copy fail as did-not-apply: ${line}; last line ${last(r)}; stderr ${String(r.stderr).slice(0, 400)}`); }
      else pass('notice limit: ' + line);
    }
  }
  // Guard-line plants, each a text edit of the live guard that fails as did-not-apply if the guard moves. several: the
  // copy's own unguarded proof must refuse the guard as written over several lines (exit 1 through the self-exit line,
  // no guard line, no SKIP); otherwise the guard must be taken as one line (its unguarded proof runs and passes, exit 0
  // with SKIP).
  const GuardAt = String.raw`\nfunction skipOrFail\(reason\) \{\n`;
  // For the top-level plants below (unguarded-throws, stdout-syntax-error, field-markers, quote-percent, no-caret;
  // the comment-width copy uses SelfTestLine too): the SelfTest constant line they follow, the test that is true once
  // the copy's own guard line is gone, and the text with a quote, a %, a literal %0A and a closing backslash
  // (quote-percent).
  const SelfTestLine = /\nconst SelfTest = process\.env\.GLTF_VALIDATOR_SELF_TEST \?\? '';\n/;
  const GuardGone = String.raw`if (!/\nfunction skipOrFail\(reason\) \{\n[ \t]*if \(failures\)/`
    + ".test(fs.readFileSync(fileURLToPath(import.meta.url), 'utf8')))";
  const QuotedText = 'quote " percent 100% literal %0A backslash \\';
  const guardPlants = [
    { role: 'multi-line', several: true, what: 'the skipOrFail guard written over several lines',
      find: 'the one-line guard `if (failures) { ... }`',
      edit: (t) => t.replace(new RegExp(`(${GuardAt}([ \\t]*))if \\(failures\\) \\{ ([^\\n]*) \\}\\n`), '$1if (failures) {\n$2  $3\n$2}\n') },
    // A template opened at the end of the guard line and closed on the next (the copy still parses): the line's brackets
    // are closed, but its quote is not, so it is not one complete line.
    { role: 'open-template', several: true, what: 'a template left open at the end of the skipOrFail guard line',
      find: 'the one-line guard `if (failures) { ... }`',
      edit: (t) => t.replace(new RegExp(`(${GuardAt}[ \\t]*if \\(failures\\) \\{ [^\\n]* \\})\\n`), '$1 void `\n`;\n') },
    // A '...' string continued past the end of the guard line by a backslash (the copy still parses).
    { role: 'open-quote', several: true, what: 'a quote left open (continued by a backslash) at the end of the skipOrFail guard line',
      find: 'the one-line guard `if (failures) { ... }`',
      edit: (t) => t.replace(new RegExp(`(${GuardAt}[ \\t]*if \\(failures\\) \\{ [^\\n]* \\})\\n`), "$1 void 'x\\\n';\n") },
    // The whole one-line guard followed by a block opened at the end of its line and closed on the next (the copy still
    // parses): the line's parentheses are balanced and no quote is open, only a { is, so dropping the {} count from
    // closed() lets the line pass as complete (its unguarded copy then leaves a stray } and does not parse). The
    // multi-line plant also catches a dropped {} count (its first line `if (failures) {` leaves only a { open).
    { role: 'open-brace', several: true, what: 'a { left open (parentheses balanced) at the end of the skipOrFail guard line',
      find: 'the one-line guard `if (failures) { ... }`',
      edit: (t) => t.replace(new RegExp(`(${GuardAt}[ \\t]*if \\(failures\\) \\{ [^\\n]* \\})\\n`), '$1 {\n}\n') },
    // Documented-accepted, not supported: a block comment holding a ( on the guard line. Its bracket still counts as
    // code, so the line is refused as written over several lines (the copy still parses and the guard is really one
    // line).
    { role: 'block-comment', several: true, what: 'a block comment /* ( */ on the skipOrFail guard line (documented: its bracket counts)',
      find: 'the one-line guard `if (failures) { ... }`',
      edit: (t) => t.replace(new RegExp(`(${GuardAt}[ \\t]*if \\(failures\\) \\{ [^\\n]* \\})\\n`), '$1 /* ( */\n') },
    // Documented-accepted, not supported: a template nested in a template's ${...}. The inner backtick ends the outer
    // template for this check, so the ( inside the inner template counts as code and the line is refused as written over
    // several lines (the copy still parses and the guard is really one line).
    { role: 'nested-template', several: true, what: 'a template nested in ${...} holding a ( on the skipOrFail guard line (documented: its backtick ends the outer template)',
      find: 'the one-line guard `if (failures) { ... }`',
      edit: (t) => t.replace(new RegExp(`(${GuardAt}[ \\t]*if \\(failures\\) \\{ [^\\n]* \\})\\n`), '$1 void `${`(`}`;\n') },
    // Documented-accepted, not supported: a regex literal holding a quote. Its ' opens a string for this check that is
    // still open at the end of the line, so the line is refused as written over several lines (the copy still parses).
    { role: 'regex-quote', several: true, what: "a regex literal /'/ on the skipOrFail guard line (documented: its quote opens a string)",
      find: 'the one-line guard `if (failures) { ... }`',
      edit: (t) => t.replace(new RegExp(`(${GuardAt}[ \\t]*if \\(failures\\) \\{ [^\\n]* \\})\\n`), "$1 void /'/;\n") },
    // Documented-accepted, not supported: a regex literal holding a ( with no quote. Its bracket counts as code, so the
    // line is refused as written over several lines (the copy still parses and the guard is really one line).
    { role: 'regex-bracket', several: true, what: 'a regex literal /[(]/ on the skipOrFail guard line (documented: its bracket counts)',
      find: 'the one-line guard `if (failures) { ... }`',
      edit: (t) => t.replace(new RegExp(`(${GuardAt}[ \\t]*if \\(failures\\) \\{ [^\\n]* \\})\\n`), '$1 void /[(]/;\n') },
    // Documented-accepted, not supported: a guard really written over several lines whose first line holds two regex
    // literals /'/ with the opening (() => { between them. For this check the two quotes pair up as one string and hide
    // those brackets, so the first line looks complete: no several-lines did-not-apply, and its unguarded copy (only the
    // first line removed) does not parse, so that proof fails as not ending the run by itself (exit 1 through the
    // self-exit line, no guard line, no SKIP). Current result, pinned (the copy itself parses and the guard still works).
    { role: 'regex-quote-multi', broken: true, what: "a guard over several lines whose first line hides (() => { between two regex quotes /'/ (documented: taken as one line)",
      find: 'the one-line guard `if (failures) { ... }`',
      edit: (t) => t.replace(new RegExp(`(${GuardAt}([ \\t]*))if \\(failures\\) \\{ ([^\\n]*) \\}\\n`), "$1if (failures) void /'/, (() => { void /'/;\n$2  $3\n$2})();\n") },
    // Documented-accepted, not supported: a // inside a regex literal /[//(]/ on the guard line. It is read as a comment
    // and cuts the rest of the line, so the regex's ( is not counted and the guard is taken as one line (correct here
    // only because the cut text is all inside the regex): its unguarded proof runs and passes, and it skips with exit 0.
    // Current result, pinned.
    { role: 'regex-slashes', several: false, what: 'a regex literal /[//(]/ on the skipOrFail guard line (documented: its // cuts the line)',
      find: 'the one-line guard `if (failures) { ... }`',
      edit: (t) => t.replace(new RegExp(`(${GuardAt}[ \\t]*if \\(failures\\) \\{ [^\\n]* \\})\\n`), '$1 void /[//(]/;\n') },
    // Documented-accepted, not supported: a guard really written over several lines whose first line holds a regex
    // literal /[//]/ before the opening (() => {. Its // is read as a comment and cuts off those real brackets, so the
    // first line looks complete: no several-lines did-not-apply, and its unguarded copy (only the first line removed)
    // does not parse, so that proof fails (exit 1 through the self-exit line, no guard line, no SKIP). Current result,
    // pinned.
    { role: 'regex-slashes-cut', broken: true, what: 'a guard over several lines whose first line cuts off (() => { after a regex /[//]/ (documented: its // cuts the line)',
      find: 'the one-line guard `if (failures) { ... }`',
      edit: (t) => t.replace(new RegExp(`(${GuardAt}([ \\t]*))if \\(failures\\) \\{ ([^\\n]*) \\}\\n`), '$1if (failures) void /[//]/, (() => { void 0;\n$2  $3\n$2})();\n') },
    // The broken check's own control: a one-line guard (its unguarded proof runs) and a top-level line that throws once
    // its own source has lost the guard, so its unguarded copy parses but exits 1 with no self-exit line and an Error,
    // not a SyntaxError, on stderr. The broken check must refuse it for that stderr alone.
    { role: 'unguarded-throws', otherExit: 'planted runtime exit', what: 'a top-level throw once the skipOrFail guard line is gone (an exit-1 cause other than a SyntaxError)',
      find: 'the SelfTest constant line', where: 'at the top level of the harness',
      edit: (t) => t.replace(SelfTestLine, (m) => `${m}${GuardGone} `
        + "throw new Error('planted runtime exit: the skipOrFail guard line is gone');\n") },
    // The same control, but its unguarded copy first prints a SyntaxError line on stdout (its last stdout line, quoted in
    // the failure as `last line`), so only its stdout names SyntaxError: a check reading the whole failure line instead
    // of the reported stderr accepts it. The broken check must refuse it for the missing SyntaxError alone. The text is
    // joined at run time, so the source line quoted in the grandchild's stderr does not spell it.
    { role: 'stdout-syntax-error', otherExit: 'planted runtime exit', stdoutText: 'SyntaxError: planted on stdout only',
      what: 'a top-level throw once the skipOrFail guard line is gone, after a SyntaxError line printed on stdout',
      find: 'the SelfTest constant line', where: 'at the top level of the harness',
      edit: (t) => t.replace(SelfTestLine, (m) => `${m}${GuardGone} { `
        + "console.log('Syntax' + 'Error: planted on stdout only'); "
        + "throw new Error('planted runtime exit: the skipOrFail guard line is gone'); }\n") },
    // regex-slashes-cut with a long offending source line: its stray `})();` line ends with a 500-character comment, so
    // the grandchild's stderr (the file line, that source line, the caret, then SyntaxError) passes SyntaxError beyond
    // the first 400 characters. The broken check must still find it (it reads the line SyntaxError: starts, not that
    // cut).
    { role: 'long-source-line', broken: true, longLine: true, what: 'regex-slashes-cut with a 500-character comment on its offending source line',
      find: 'the one-line guard `if (failures) { ... }`',
      edit: (t) => t.replace(new RegExp(`(${GuardAt}([ \\t]*))if \\(failures\\) \\{ ([^\\n]*) \\}\\n`), `$1if (failures) void /[//]/, (() => { void 0;\n$2  $3\n$2})(); // ${'x'.repeat(500)}\n`) },
    // regex-slashes-cut whose stray `})();` line, unindented, starts with the label `TypeError: ;` (the copy still
    // parses): the grandchild's stderr quotes that source line before the caret and SyntaxError, so a check taking the
    // first line that starts like an error name reads `TypeError: ; })();`. The broken check must still find the
    // SyntaxError.
    { role: 'typeerror-source-line', broken: true, what: 'regex-slashes-cut whose offending source line starts with the label TypeError: ;',
      find: 'the one-line guard `if (failures) { ... }`',
      edit: (t) => t.replace(new RegExp(`(${GuardAt}([ \\t]*))if \\(failures\\) \\{ ([^\\n]*) \\}\\n`), '$1if (failures) void /[//]/, (() => { void 0;\n$2  $3\nTypeError: ; })();\n') },
    // unguarded-throws whose unguarded copy prints `; stderr ` and `; error line ` (each before a SyntaxError text) on
    // stdout and in its Error message, so those markers sit in its last line, stderr and error line fields: a check that
    // splits the failure at the last (or first) marker reads a SyntaxError that is not the error line. It must be refused
    // for the missing SyntaxError alone. The texts are joined at run time, so the quoted source line does not spell them.
    { role: 'field-markers', otherExit: 'planted runtime exit', stdoutText: 'stdout; stderr SyntaxError: planted on stdout; error line SyntaxError: planted on stdout',
      what: 'a top-level throw once the skipOrFail guard line is gone, with the field markers on stdout and in its message',
      find: 'the SelfTest constant line', where: 'at the top level of the harness',
      edit: (t) => t.replace(SelfTestLine, (m) => `${m}${GuardGone} { `
        + "console.log('stdout; stderr Syntax' + 'Error: planted on stdout; error line Syntax' "
        + "+ 'Error: planted on stdout'); "
        + "throw new Error('planted runtime exit; stderr Syntax' + 'Error: planted in the message; error line Syntax' "
        + "+ 'Error: planted in the message'); }\n") },
    // unguarded-throws whose unguarded copy prints QuotedText (a ", a %, a literal %0A and a closing backslash) on
    // stdout and in its Error message: each field is read by skipping the escaped character after a backslash in its
    // JSON string and by undoing the annotation's %25 last, so dropping the backslash skip (the field ends at \"),
    // the %25 round-trip (100%25 is read) or its order (%250A read as a newline) each loses the text. Its error line
    // must be exactly `Error: planted runtime exit ` and QuotedText. The texts are joined at run time.
    { role: 'quote-percent', otherExit: 'planted runtime exit', stdoutText: 'stdout ' + QuotedText,
      errorLineIs: 'Error: planted runtime exit ' + QuotedText,
      what: 'a top-level throw once the skipOrFail guard line is gone, with a quote, a % and a backslash on stdout and '
        + 'in its message',
      find: 'the SelfTest constant line', where: 'at the top level of the harness',
      edit: (t) => t.replace(SelfTestLine, (m) => `${m}${GuardGone} { `
        + `console.log('stdout ' + ${JSON.stringify(QuotedText)}); `
        + `throw new Error('planted runtime exit ' + ${JSON.stringify(QuotedText)}); }\n`) },
    // Documented-accepted: a stderr with no caret line. The error line is then read from the top, so a quoted source
    // line that starts `XError: ` is taken. Its unguarded copy writes `XError: planted source line` and then
    // `Error: planted runtime exit with no caret line` to stderr, with no caret line, and exits 1: it must be refused
    // for the missing SyntaxError alone and its error line must be that XError line. Current result, pinned, not fixed:
    // Node writes a caret line under every source line it quotes, so a stderr with no caret line quotes none, and
    // nothing in it tells a source line from the error line (taking the last match instead would only move the guess to
    // an error message that runs over several lines).
    { role: 'no-caret', otherExit: 'planted runtime exit', errorLineIs: 'XError: planted source line',
      what: 'an exit 1 once the skipOrFail guard line is gone, whose stderr has no caret line and starts with XError: '
        + '(documented)',
      find: 'the SelfTest constant line', where: 'at the top level of the harness',
      edit: (t) => t.replace(SelfTestLine, (m) => `${m}${GuardGone} { `
        + `fs.writeSync(2, 'X' + 'Error: planted source line\\n' `
        + `+ 'Error: planted runtime exit with no caret line\\n'); process.exit(1); }\n`) },
    // regex-slashes-cut whose copy writes text after the error line field of its unguarded proof's failure: the fields
    // are read only when they end the line, so the line is not read (no SyntaxError) although its error line field
    // starts with SyntaxError: dropping the end-of-line check in unguardedFields accepts it. Both edits must apply.
    { role: 'trailing-text', trailing: true,
      what: 'regex-slashes-cut whose unguarded failure line goes on after its error line field',
      find: 'the one-line guard `if (failures) { ... }` and the error line field at the end of the unguarded failure',
      edit: (t) => {
        const guarded = t.replace(new RegExp(`(${GuardAt}([ \\t]*))if \\(failures\\) \\{ ([^\\n]*) \\}\\n`),
          '$1if (failures) void /[//]/, (() => { void 0;\n$2  $3\n$2})();\n');
        const end = '${ErrorLineAt}${JSON.stringify(' + 'errorLine)}`); }';
        if (guarded === t || guarded.split(end).length !== 2) return t;
        return guarded.replace(end, () => end.replace('`); }', '; trailing text`); }'));
      } },
    // One line, brackets closed in code, but an unmatched ( inside the template text and an unmatched { inside a string.
    { role: 'string-bracket', several: false, what: 'a one-line guard whose message holds an unmatched ( and { in quotes',
      find: 'the guard `if (failures) { console.log(`...`) ... }`',
      edit: (t) => t.replace(new RegExp(`(${GuardAt}[ \\t]*if \\(failures\\) \\{ console\\.log\\(\`[^\`\\n]*)\`\\)`), "$1 :(` + ' {')") },
    // One line, brackets closed in code, with an unmatched ( in "..." text, an escaped \' inside a '...' string
    // followed by an unmatched ( in it, and a trailing // ( comment: dropping the double-quote case, the escape skip or
    // the comment cut each leaves a ( in code (or a quote open), so the guard would be reported as written over several
    // lines.
    { role: 'string-bracket-escaped', several: false, what: 'a one-line guard with "...(", an escaped \\\' quote before a ( in \'...\' and a trailing // ( comment',
      find: 'the guard `if (failures) { console.log(`...`) ... }`',
      edit: (t) => t.replace(new RegExp(`(${GuardAt}[ \\t]*if \\(failures\\) \\{ console\\.log\\(\`[^\`\\n]*\`)(\\)[^\\n]* \\})\\n`), "$1 + \" :(\" + ' it\\'s ('$2 // (\n") },
  ];
  // A broken plant's copy reports its own unguarded proof failing: the failure line names the grandchild's exit 1 with
  // no self-exit line, then the grandchild fields (GrandchildFields, each one JSON string): its last stdout line, its
  // stderr (first 400 characters) and last the stderr line its error starts on, which must start with SyntaxError: (the
  // unguarded copy does not parse), not name another exit-1 cause (planted as unguarded-throws). Only that error line is
  // read: not the stdout (planted as stdout-syntax-error), not the source line quoted in the stderr (planted as
  // typeerror-source-line), and not the 400-character cut, which a long offending source line fills before SyntaxError
  // (planted as long-source-line). Each field is read by scanning its JSON string to the closing quote, never by
  // searching for the next marker, so a grandchild printing `; stderr ` or `; error line ` cannot move a field boundary
  // (planted as field-markers); inside it a backslash skips the next character, the JSON string is parsed and the
  // annotation's %25 is undone last (planted as quote-percent). The three fields must end the line (planted as
  // trailing-text).
  const UnguardedNotEnded = '::error title=gltf-validator-skip-guard::a failed skip-guard self-test does not end the run by itself: scratch copy with the skipOrFail guard line removed: exit 1, no self-exit line';
  const unguardedLine = (out) => out.split('\n').find((l) => l.startsWith(UnguardedNotEnded)) ?? '';
  const unguardedNotEnded = (out) => unguardedLine(out) !== '';
  const unescapeAnnotation = (s) => s.replace(/%0A/g, '\n').replace(/%0D/g, '\r').replace(/%25/g, '%');
  // The three grandchild fields, or null when the line does not end with them in order.
  const unguardedFields = (out) => {
    const l = unguardedLine(out).trimEnd();
    let at = l.indexOf(GrandchildFields[0] + '"', UnguardedNotEnded.length);
    if (at < 0) return null;
    const fields = [];
    for (const name of GrandchildFields) {
      if (!l.startsWith(name + '"', at)) return null;
      let end = at + name.length + 1;
      while (end < l.length && l[end] !== '"') end += l[end] === '\\' ? 2 : 1;
      if (end >= l.length) return null;
      try { fields.push(unescapeAnnotation(JSON.parse(l.slice(at + name.length, end + 1)))); } catch { return null; }
      at = end + 1;
    }
    return at === l.length ? fields : null;
  };
  const unguardedStderr = (out) => unguardedFields(out)?.[1] ?? '';
  const unguardedErrorLine = (out) => unguardedFields(out)?.[2] ?? '';
  const NoSyntaxError = 'no SyntaxError in the reported stderr of its unguarded copy';
  const LongLineShort = 'its SyntaxError fits in the 400-character stderr cut (the long-line plant is too short)';
  for (const g of guardPlants) {
    if (!ok || copyOf) break;
    const edited = g.edit(text);
    if (edited === text) { ok = false; fail('gltf-validator-skip-guard', `${g.find} was not found ${g.where ?? 'at the top of skipOrFail'}, so the ${g.role} scratch copy did not apply and was not run`); continue; }
    const r = runCopy(g.role, edited);
    const out = String(r.stdout);
    const several = out.includes('is written over several lines, so the unguarded scratch copy did not apply and was not run');
    if (g.broken || g.otherExit || g.trailing) {
      const brokenProblems = [];
      if (r.status !== 1 || !selfExited(r) || guarded(r) || skipped(r)) brokenProblems.push('not ended through the self-exit line');
      if (several) brokenProblems.push('reported as written over several lines');
      if (!unguardedNotEnded(out)) brokenProblems.push('no unguarded-copy failure ending exit 1 without the self-exit line');
      const reportedStderr = unguardedStderr(out);
      const syntaxError = unguardedErrorLine(out).startsWith('SyntaxError:');
      if (!syntaxError) brokenProblems.push(NoSyntaxError);
      // The long-line plant must really push SyntaxError past the cut, or it would not tell the two readings apart.
      if (g.longLine && reportedStderr.includes('SyntaxError')) brokenProblems.push(LongLineShort);
      const line = `scratch copy with ${g.what}: ${shownCopy(r)}, ${several ? 'reported as written over several lines' : 'not reported as several lines'}, ${unguardedNotEnded(out) ? 'its unguarded copy exits 1 without the self-exit line (proof failed)' : 'no unguarded-copy failure'}, ${syntaxError ? 'SyntaxError in its reported stderr' : 'no SyntaxError in its reported stderr'}${g.longLine ? `, ${reportedStderr.includes('SyntaxError') ? 'SyntaxError within the 400-character cut' : 'SyntaxError past the 400-character cut'}` : ''}`;
      lines.push(line);
      if (g.broken) {
        if (brokenProblems.length) { ok = false; fail('gltf-validator-skip-guard', `a guard plant pinned as taken for one line with an unguarded copy that does not parse (${g.role}) no longer gives that result (${brokenProblems.join('; ')}): ${line}; last line ${last(r)}; stderr ${String(r.stderr).slice(0, 400)}`); }
        else pass('skip guard: ' + line);
      } else {
        // The broken check must refuse this copy for its stderr alone: its unguarded copy parses and exits 1 by a
        // planted throw, so only the SyntaxError criterion tells it from an unguarded copy that does not parse.
        // A stdoutText control must show that text in its `; last line` field (its last stdout line), outside its
        // reported stderr, or it would not tell a check reading the whole line from one reading the stderr.
        // A trailing-text plant must still hold a SyntaxError error line field (before its trailing text), so only the
        // end-of-line check refuses it. An errorLineIs control must have exactly that error line read.
        const planted = g.trailing ? unguardedLine(out).includes(`${ErrorLineAt}"SyntaxError:`)
          : reportedStderr.includes(g.otherExit);
        const inLastLine = !g.stdoutText
          || ((unguardedFields(out)?.[0] ?? '').includes(g.stdoutText) && !reportedStderr.includes(g.stdoutText));
        const errorLineRead = g.errorLineIs === undefined || unguardedErrorLine(out) === g.errorLineIs;
        const refusedForStderrAlone = brokenProblems.length === 1 && brokenProblems[0] === NoSyntaxError;
        if (!refusedForStderrAlone || !planted || !inLastLine || !errorLineRead) {
          ok = false;
          const notPlanted = g.trailing ? '; no SyntaxError error line field before its trailing text'
            : `; reported stderr without ${g.otherExit}`;
          const why = `${planted ? '' : notPlanted}`
            + (inLastLine ? '' : `; ${g.stdoutText} not shown in its last line field alone`)
            + (errorLineRead ? ''
              : `; error line ${JSON.stringify(unguardedErrorLine(out))}, not ${JSON.stringify(g.errorLineIs)}`);
          const problems = brokenProblems.join('; ') || 'none, accepted';
          fail('gltf-validator-skip-guard', `the broken-plant check does not refuse an unguarded copy that exits 1 for `
            + `another cause (${g.role}) on its stderr alone (its problems: ${problems}${why}): ${line}; `
            + `last line ${last(r)}; stderr ${String(r.stderr).slice(0, 400)}`);
        }
        else pass('skip guard: ' + line);
      }
    } else if (g.several) {
      const line = `scratch copy with ${g.what}: ${shownCopy(r)}, ${several ? 'several-lines did-not-apply reported' : 'no several-lines did-not-apply'}`;
      lines.push(line);
      if (r.status !== 1 || !selfExited(r) || !several || guarded(r) || skipped(r)) { ok = false; fail('gltf-validator-skip-guard', `a guard that is not one complete line (${g.role}) is not reported as did-not-apply: ${line}; last line ${last(r)}; stderr ${String(r.stderr).slice(0, 400)}`); }
      else pass('skip guard: ' + line);
    } else {
      const unguardedRan = /scratch copy with the skipOrFail guard line removed: exit 1, self-exit line printed, no guard line, no SKIP, self-test failure reported/.test(out);
      const line = `scratch copy with ${g.what}: exit ${r.status}, ${several ? 'reported as written over several lines' : 'not reported as several lines'}, ${unguardedRan ? 'its unguarded proof ran and passed' : 'its unguarded proof did not pass'}, ${skipped(r) ? 'SKIP printed' : 'no SKIP'}`;
      lines.push(line);
      if (r.status !== 0 || several || !unguardedRan || !skipped(r)) { ok = false; fail('gltf-validator-skip-guard', `a one-line guard with brackets inside its quotes or comment (${g.role}) is not taken as one line: ${line}; last line ${last(r)}; stderr ${String(r.stderr).slice(0, 400)}`); }
      else pass('skip guard: ' + line);
    }
  }
  if (ok && runsUnguarded) {
    // The guard must be one complete line (its brackets closed on it): removing only the first line of a guard written
    // over several lines would leave a copy that does not parse, so that is a did-not-apply of its own. Only code counts:
    // text inside '...', "..." and `...` (a template's ${...} included; a backslash skips the next character) and a
    // trailing // comment is dropped first, so a bracket in the message is not taken for an open one. A quote or template
    // still open at the end of the line (continued on the next) means the line is not complete either. Not supported:
    // regular expression literals (a quote inside a regex starts a string for this check and hides the brackets after
    // it, planted as regex-quote and, with a later quote hiding real brackets on a guard over several lines, as
    // regex-quote-multi; a bracket inside a regex literal with no quote in it is counted as code, planted as
    // regex-bracket; a // inside a regex literal is read as a comment, cutting the rest of the line, planted as
    // regex-slashes and, cutting off real brackets on a guard over several lines, as regex-slashes-cut), block comments
    // (a bracket inside one still counts; planted as block-comment) and a template nested in a template's ${...} (its
    // backtick ends the outer template early; planted as nested-template). Both braces and parentheses must balance
    // (planted as open-brace).
    const guard = text.match(/\nfunction skipOrFail\(reason\) \{\n[ \t]*(if \(failures\)[^\n]*)\n/);
    const codeOf = (l) => {
      let code = '';
      let quote = '';
      for (let k = 0; k < l.length; k++) {
        const ch = l[k];
        if (quote) { if (ch === '\\') k++; else if (ch === quote) quote = ''; }
        else if (ch === '/' && l[k + 1] === '/') break;
        else if (ch === "'" || ch === '"' || ch === '`') quote = ch;
        else code += ch;
      }
      return quote ? null : code;
    };
    const closed = (l) => { const code = codeOf(l); return code !== null && ['{}', '()'].every(([o, c]) => code.split(o).length === code.split(c).length); };
    if (!guard) { ok = false; fail('gltf-validator-skip-guard', 'the guard line `if (failures) ...` was not found at the top of skipOrFail, so the unguarded scratch copy did not apply and was not run'); }
    else if (!closed(guard[1])) { ok = false; fail('gltf-validator-skip-guard', `the guard \`if (failures) ...\` at the top of skipOrFail is written over several lines, so the unguarded scratch copy did not apply and was not run (its first line \`${guard[1].trim()}\` leaves a bracket or a quote open)`); }
    else {
      const r = runCopy('unguarded', text.replace(guard[0], '\nfunction skipOrFail(reason) {\n'));
      const selfTestFailed = String(r.stdout).includes('::error title=gltf-validator-skip-guard::');
      const line = `scratch copy with the skipOrFail guard line removed: ${shownCopy(r)}, ${selfTestFailed ? 'self-test failure reported' : 'no self-test failure'}`;
      lines.push(line);
      // Its failure also names the stderr line the error starts on (`SyntaxError: ...` when the copy does not parse),
      // whole and last, so the broken-plant check does not depend on the 400-character stderr cut (planted as
      // long-source-line). That line is the first one matching ^\w*Error: after Node's caret line, so the offending
      // source line Node quotes above the caret is not taken (planted as typeerror-source-line); with no caret line it
      // is read from the top, so a quoted source line starting XError: is taken (documented, planted as no-caret; kept
      // because Node quotes a source line only above a caret line, so with none there is no quoted line to skip). The
      // grandchild fields are JSON strings in the GrandchildFields order (planted as field-markers, quote-percent and
      // trailing-text).
      const stderrLines = String(r.stderr).split(/\r?\n/);
      const caret = stderrLines.findIndex((l) => /^\s*\^+\s*$/.test(l));
      const errorLine = stderrLines.slice(caret + 1).find((l) => /^\w*Error: /.test(l)) ?? '(none)';
      const [lastAt, stderrAt] = GrandchildFields;
      if (r.status !== 1 || !selfTestFailed || !selfExited(r) || guarded(r) || skipped(r)) { ok = false; fail('gltf-validator-skip-guard', `a failed skip-guard self-test does not end the run by itself: ${line}${lastAt}${JSON.stringify(last(r))}${stderrAt}${JSON.stringify(String(r.stderr).slice(0, 400))}${ErrorLineAt}${JSON.stringify(errorLine)}`); }
      else pass('skip guard: ' + line);
    }
  }
  // The comment-width check's own plant (comment-width): a scratch copy with four code lines that end in a trailing
  // // comment, one exactly CommentWidth columns wide (allowed) and three a column wider: a plain one, one whose code
  // holds a regex literal with a quote (`/'/`, so a scan that opens a string at that quote misses the comment) and one
  // whose regex escapes a slash before its quote (`/\/'/`, so a scan that ends the regex at the escaped slash opens a
  // string at the quote and misses the comment). That copy runs the width check (no other copy does: their edits may
  // add long lines), so it must exit 1 through the self-exit line with one width failure exactly naming the three
  // wider lines (the exact match pins the boundary: the allowed line is not in it), and the allowed line's number must
  // not appear in it either: a check reading only lines that start with //, a limit off by one, a regex quote read as
  // a string or a regex escape not skipped fails. The `copy proofs skipped:` line the copy prints on stdout must not
  // list comment-width (it runs that check). A second comment-width copy with a single 123-column line must fail with
  // the singular message naming that line alone. A third comment-width copy with no width plant (it passes) builds
  // its notice from a hard-coded list holding comment-width, so its printed line differs from copyProofsSkipped: it
  // must print that line once (several are named) and go through the same verdict as the first copy, read as listing
  // comment-width, so a verdict read from copyProofsSkipped instead of the printed line fails. Its edit point is one
  // unique anchor in the harness and the plants' edit point is the SelfTestLine: both are resolved in the plain run
  // and in the duplicate-anchor and missing-anchor copies, and each problem is reported with its own did-not-apply
  // message, a missing SelfTestLine together with the anchor problem. The duplicate-anchor copy (anchor written twice)
  // must fail with the anchor message alone, the missing-anchor copy (no anchor, SelfTestLine changed) with both and
  // the anchor-only-missing copy (no anchor, SelfTestLine intact) with the missing anchor's message alone. A failure
  // prints the expected text of the copies that failed, and only theirs.
  const CommentWidth = 122;
  // The repository's comment limit, written apart from CommentWidth: the plants and the expected messages follow
  // CommentWidth, so without this pin a changed CommentWidth would move the check and its test together. Known gap:
  // the pin is beaten by editing both literals (CommentWidth and RepositoryCommentWidth changed together pass).
  const RepositoryCommentWidth = 122;
  const CopyNoticeLead = 'copy proofs skipped: ';
  // Every `copy proofs skipped:` line a copy printed on stdout, and the proofs the line lists as not run when there
  // is exactly one (null otherwise: none, several or unreadable).
  const printedNotice = (r) => {
    const printed = String(r.stdout).split('\n').filter((l) => l.startsWith(CopyNoticeLead));
    const m = printed.length === 1 ? /, so the (.*) proofs were not run$/.exec(printed[0]) : null;
    return { printed, skippedProofs: m ? m[1].split(', ') : null };
  };
  // The one comment-width verdict on a copy's notice, read from the line the copy printed and never from
  // copyProofsSkipped: `listed` or `not listed` (comment-width among the proofs not run), or why no single line was
  // read, naming every line when it was printed more than once.
  const widthNoticeVerdict = (r) => {
    const { printed, skippedProofs } = printedNotice(r);
    if (printed.length > 1) {
      return `copy proofs skipped line printed ${printed.length} times: ${printed.map((l) => JSON.stringify(l))
        .join(' | ')}`;
    }
    if (!printed.length) return 'no copy proofs skipped line printed';
    if (!skippedProofs) return `copy proofs skipped line unreadable: ${JSON.stringify(printed[0])}`;
    return skippedProofs.includes(WidthCopyRole) ? 'listed' : 'not listed';
  };
  const trailing = (width, code = 'void 0;') => {
    const head = `${code} // planted trailing comment `;
    return head + 'x'.repeat(width - head.length);
  };
  const plant = (planted) => text.replace(SelfTestLine, (m) => `${m}${planted.map((l) => `${l}\n`).join('')}`);
  const allowed = trailing(CommentWidth);
  const wider = trailing(CommentWidth + 1);
  const regexQuote = trailing(CommentWidth + 1, "const plantedRegexQuote = /'/;");
  const regexEscape = trailing(CommentWidth + 1, "const plantedRegexEscape = /\\/'/;");
  const edited = plant([allowed, wider, regexQuote, regexEscape]);
  const single = plant([wider]);
  // Written in two pieces, so the anchor's text stands in the harness only where the copy notice is built.
  const HardCodedFrom = '${copyProofsSkipped' + "(copyOf).join(', ')}";
  const anchors = text.split(HardCodedFrom).length - 1;
  const hardCoded = anchors !== 1 ? text : text.replace(HardCodedFrom, () => '${[...CopyRoles, ...LimitCopyRoles, '
    + "...AnchorCopyRoles, WidthCopyRole, 'unguarded', 'strict-limit', 'lenient-limit', 'marked-copy'].join(', ')}");
  const selfTestMissing = `the SelfTestLine was not found at the top level of the harness, so the ${WidthCopyRole} `
    + 'scratch copies did not apply and were not run';
  const anchorMissing = (n) => `${HardCodedFrom} was found ${n} times in the harness (its edit point must be one `
    + `unique anchor), so the hard-coded-notice ${WidthCopyRole} scratch copy did not apply and was not run`;
  if (!copyOf || AnchorCopyRoles.includes(copyOf)) {
    if (edited === text || single === text) { ok = false; fail('gltf-validator-comment-width', selfTestMissing); }
    if (anchors !== 1) { ok = false; fail('gltf-validator-comment-width', anchorMissing(anchors)); }
  }
  if (ok && !copyOf) {
    const widthTitle = '::error title=gltf-validator-comment-width::';
    const widthErrors = (c) => String(c.stdout).split('\n').filter((l) => l.startsWith(widthTitle));
    const r = runCopy(WidthCopyRole, edited);
    const editedLines = edited.split(/\r?\n/);
    const [atAllowed, at, atRegex, atEscape] = [allowed, wider, regexQuote, regexEscape]
      .map((l) => editedLines.indexOf(l) + 1);
    const expected = `${widthTitle}3 comment lines of the harness are over ${CommentWidth} columns: `
      + [at, atRegex, atEscape].map((n) => `line ${n} (${CommentWidth + 1})`).join(', ');
    const rErrors = widthErrors(r);
    const named = rErrors.length === 1 && rErrors[0] === expected;
    // Already excluded by the exact match; named on its own so a failure says the boundary moved.
    const allowedNamed = rErrors.some((l) => l.includes(` line ${atAllowed} (`));
    const s = runCopy(WidthCopyRole, single);
    const expectedSingle = `${widthTitle}1 comment line of the harness is over ${CommentWidth} columns: `
      + `line ${single.split(/\r?\n/).indexOf(wider) + 1} (${CommentWidth + 1})`;
    const sErrors = widthErrors(s);
    const singleNamed = sErrors.length === 1 && sErrors[0] === expectedSingle;
    const h = runCopy(WidthCopyRole, hardCoded);
    // Both copies go through the same verdict: the planted copy must leave comment-width out of its printed line,
    // the hard-coded-notice copy (whose printed line differs from copyProofsSkipped) must be read as listing it.
    const [ownNotice, hardNotice] = [r, h].map(widthNoticeVerdict);
    // The anchor written a second time (in a comment after the SelfTestLine), and the hard-coded-notice copy (no
    // anchor) with the SelfTestLine's quotes changed (same meaning): each resolves only the edit points.
    const dup = runCopy(AnchorCopyRoles[0], plant([`// ${HardCodedFrom}`]));
    const gone = runCopy(AnchorCopyRoles[1], hardCoded.replace(SelfTestLine, (m) => m.replace("?? '';", '?? "";')));
    // The hard-coded-notice copy (no anchor) run with an anchor role, its SelfTestLine intact: the anchor alone.
    const only = runCopy(AnchorCopyRoles[2], hardCoded);
    const expectedDup = [anchorMissing(2)].map((l) => widthTitle + l);
    const expectedGone = [selfTestMissing, anchorMissing(0)].map((l) => widthTitle + l);
    const expectedOnly = [anchorMissing(0)].map((l) => widthTitle + l);
    const exactly = (c, want) => widthErrors(c).join('\n') === want.join('\n');
    const [dupNamed, goneNamed, onlyNamed] = [exactly(dup, expectedDup), exactly(gone, expectedGone),
      exactly(only, expectedOnly)];
    const errorsOf = (c, good) => (good ? `its did-not-apply message${c === gone ? 's' : ''} alone`
      : `width failures: ${widthErrors(c).join(' | ') || 'none'}`);
    const line = `scratch copy with trailing comments of ${CommentWidth} and ${CommentWidth + 1} columns and `
      + `${CommentWidth + 1}-column ones after a regex quote and a regex escape: ${shownCopy(r)}, `
      + (named ? `only the three ${CommentWidth + 1}-column lines reported`
        : `width failures: ${rErrors.join(' | ') || 'none'}`)
      + (allowedNamed ? `, the ${CommentWidth}-column line reported` : '')
      + `, ${WidthCopyRole} in its printed notice: ${ownNotice}`
      + `; its single-line copy: ${shownCopy(s)}, `
      + (singleNamed ? 'the one line reported in the singular' : `width failures: ${sErrors.join(' | ') || 'none'}`)
      + `; its hard-coded-notice copy: ${shownCopy(h)}, ${WidthCopyRole} in its printed notice: ${hardNotice}`
      + `; its duplicate-anchor copy: ${shownCopy(dup)}, ${errorsOf(dup, dupNamed)}`
      + `; its missing-anchor copy: ${shownCopy(gone)}, ${errorsOf(gone, goneNamed)}`
      + `; its anchor-only-missing copy: ${shownCopy(only)}, ${errorsOf(only, onlyNamed)}`;
    lines.push(line);
    // Only the copies that failed are named, each with its own expected text, last line and stderr.
    const failed = [];
    const report = (c, what, want) => failed.push(`${what} (expected ${want}; last line ${last(c)}; stderr `
      + `${String(c.stderr).slice(0, 400)})`);
    const viaSelfExit = (c) => c.status === 1 && selfExited(c) && !guarded(c) && !skipped(c);
    if (!viaSelfExit(r) || !named || allowedNamed || ownNotice !== 'not listed') {
      report(r, 'planted copy', `exit 1 through the self-exit line with ${JSON.stringify(expected)} alone and `
        + `${WidthCopyRole} not listed in its printed notice`);
    }
    if (!viaSelfExit(s) || !singleNamed) {
      report(s, 'single-line copy', `exit 1 through the self-exit line with ${JSON.stringify(expectedSingle)} alone`);
    }
    if (h.status !== 0 || !skipped(h) || hardNotice !== 'listed') {
      report(h, 'hard-coded-notice copy', `exit 0 with SKIP and ${WidthCopyRole} listed in its printed notice`);
    }
    if (!viaSelfExit(dup) || !dupNamed) {
      report(dup, 'duplicate-anchor copy', `exit 1 through the self-exit line with ${JSON.stringify(expectedDup)}`);
    }
    if (!viaSelfExit(gone) || !goneNamed) {
      report(gone, 'missing-anchor copy', `exit 1 through the self-exit line with ${JSON.stringify(expectedGone)}`);
    }
    if (!viaSelfExit(only) || !onlyNamed) {
      report(only, 'anchor-only-missing copy', 'exit 1 through the self-exit line with '
        + JSON.stringify(expectedOnly));
    }
    if (failed.length) {
      ok = false;
      fail('gltf-validator-comment-width', `trailing comments over ${CommentWidth} columns are not caught alone, `
        + `a copy's printed notice is not read or an edit point is not resolved: ${failed.join(' | ')}; ${line}`);
    } else pass('comment width: ' + line);
  }
  // Every line of the harness that holds a // comment, whole-line or trailing after code, is at most CommentWidth
  // columns. A // inside '...', "..." or `...` text is not a comment (a backslash skips the next character there). A /
  // (not // or /*) at the start of the line or after an operator, an opening bracket, a comma, a semicolon or a keyword
  // such as return starts a regex literal that ends at the next / outside [...] (a backslash skipping the next
  // character): its quotes open no string (`const r = /'/; // ...` is read as a comment), and a // inside it is read
  // as a comment (safe side: a long code line is flagged). Any other / is a division, and so is one whose regex would
  // stay open to the end of the line. Known gap: a regex literal right after ) or ] or an identifier other than those
  // keywords is read as a division, so a quote inside it opens a string and may hide a comment after it.
  // Checked last, so the copy proofs still run when it fails; copies skip it (their text is this one, edited), except
  // the comment-width copy, whose plant it must report.
  const RegexBefore = new RegExp('(?:^|[(,=:[!&|?{};+\\-*%<>~^]'
    + '|\\b(?:return|typeof|void|delete|in|of|case|throw|new|else|do|yield|await))\\s*$');
  const regexEnd = (l, start) => {
    let inClass = false;
    for (let k = start + 1; k < l.length; k++) {
      const ch = l[k];
      if (ch === '\\') k++;
      else if (inClass) { if (ch === ']') inClass = false; }
      else if (ch === '[') inClass = true;
      else if (ch === '/') return k;
    }
    return -1;
  };
  const commentAt = (l) => {
    let quote = '';
    for (let k = 0; k < l.length; k++) {
      const ch = l[k];
      if (quote) { if (ch === '\\') k++; else if (ch === quote) quote = ''; }
      else if (ch === '/' && l[k + 1] === '/') return k;
      else if (ch === "'" || ch === '"' || ch === '`') quote = ch;
      else if (ch === '/' && l[k + 1] !== '*' && RegexBefore.test(l.slice(0, k))) {
        const end = regexEnd(l, k);
        const inner = end < 0 ? -1 : l.slice(k + 1, end).indexOf('//');
        if (inner >= 0) return k + 1 + inner;
        if (end >= 0) k = end;
      }
    }
    return -1;
  };
  // The call-site binding (P8-63, P8-65, P8-67, P8-69, P8-71): both comment-width verdicts come from the one call
  // `[r, h].map(widthNoticeVerdict)` (its whole line found once), and copyProofsSkipped is used in code only where it
  // is defined, where the copy notice is built and in the hard-coded-notice anchor, each of those lines holding it once
  // (counted per use: a second use on an allowed line is a helper-use), so a verdict computed from it at the call site
  // fails. A copy of its list under another name (any CopyRoles in code but a CopyRoles.includes read, outside its
  // definition and the helper's: a spread, another member, also through ?., a CopyRoles[...] read, or the list passed
  // whole), a name looked up at run time (any globalThis, eval, Function or Reflect word and any this[...] read in
  // code) and a unicode escape left in code (it can spell any name, P8-71) are helper-uses too; the harness's own new
  // Function is allowed only on the first line whose code is exactly its line. Planted on this harness's text
  // (twenty-eight call-site plants): a call computing a verdict from the helper, a helper read added after the call,
  // a call with hard-coded verdicts, an alias of the helper added on the copy notice line, verdicts from a copy of its
  // list (in order, reordered, through CopyRoles.concat, CopyRoles?.concat and CopyRoles['concat'], and, P8-71, a
  // destructuring rest, Array.from and [].concat), verdicts from the name built at run time (on globalThis and
  // globalThis?., in eval, (0, eval) and window.eval?., in a new Function, a new (Function) and an alias of Function,
  // and, P8-71, escaped as copyProofs\u0053kipped and \u0065val, through Reflect.get and on this[...]), and an exact
  // copy of the own new Function line and a line faking its start must each be caught with their own problems (an
  // edit that no longer matches fails as did-not-apply; a plant whose helper-use base was not made says so in its own
  // message, planted on a text with the verdict call gone, P8-69). A problem of the text itself is printed before any
  // did-not-apply it causes (planted on the helper-use base: the not-bound failure comes first, P8-71). A plant is
  // judged by the problems it adds over the harness's own (compared by kind and code, not line number), so a
  // helper-use already in the text cannot stand in for one the plant should add: a plant adding only one-call to a
  // text that already holds a helper-use is not read as verdict-from-helper (planted). That key is pinned on the
  // helper-use base (P8-67): another helper-use replacing the base's must be added (matching by kind alone fails) and
  // a line added above it must add nothing (matching by the line-numbered text fails). Safe side: any of those words
  // or escapes in code, whatever it does, and those words, a CopyRoles or an escape in backtick text are flagged too
  // (backtick text is not blanked). Known gap: the roles written out, a CopyRoles after a quote that opens no string
  // on its line (an apostrophe in template text) and a lookup through another global name (global, self, window
  // without eval) are not seen.
  if (!copyOf) {
    const Helper = 'copyProofs' + 'Skipped';
    const HelperAt = new RegExp(`\\b${Helper}\\b`, 'g');
    const VerdictCall = 'const [ownNotice, hardNotice] = [r, h].map(widthNoticeVerdict);';
    const HelperSites = [['definition', (c) => c.startsWith(`const ${Helper} = `)],
      ['copy notice', (c) => c.includes('${' + Helper + '(copyOf)')],
      ['hard-coded-notice anchor', (c) => c.includes("'${" + Helper + "' + ")]];
    // Any CopyRoles in code but a CopyRoles.includes (or ?.includes) read: a spread, another member (also through
    // ?.), a CopyRoles[...] read or the list passed whole (Array.from, [].concat, a destructuring rest, an alias);
    // any globalThis, eval, Function or Reflect word and any this[...] (or this?.[...]) read in code (a lookup on the
    // global object, in eval, through a Function body or Reflect, however reached); any unicode escape left in code
    // (it can spell any name). CopyRoles's own definition is allowed on the first line whose code starts with it,
    // the helper's spread of it on the helper's definition, and the harness's own new Function (its synthetic
    // compile) on the first line whose code is exactly that line, and on no other.
    const ListAt = /\bCopyRoles\b(?!\s*(?:\?\.|\.)\s*includes\b)/g;
    const LookupAt = /\bglobalThis\b|\beval\b|\bFunction\b|\bReflect\b|\bthis\s*(?:\?\.\s*)?\[/g;
    const Escape = '\\u';
    const ListDefinition = 'const CopyRoles = [';
    const OwnFunctionLine = "const compile = (text) => new Function('CountField', `return (${text});`)(CountField);";
    const bindingProblems = (src) => {
      const code = src.split(/\r?\n/)
        .map((l, k) => ({ n: k + 1, c: (commentAt(l) < 0 ? l : l.slice(0, commentAt(l))).trim() }));
      const problems = [];
      const calls = code.filter(({ c }) => c === VerdictCall).length;
      if (calls !== 1) problems.push({ kind: 'one-call', text: `\`${VerdictCall}\` found ${calls} times` });
      // Counted per use: an allowed site's line accounts for one use, every other use on any line is a helper-use.
      const uses = code.map((u) => ({ ...u, k: (u.c.match(HelperAt) ?? []).length })).filter(({ k }) => k > 0);
      for (const { n, c, k } of uses) {
        const extra = k - (HelperSites.some(([, is]) => is(c)) ? 1 : 0);
        for (let e = 0; e < extra; e++) {
          problems.push({ kind: 'helper-use', text: `${Helper} used at line ${n} outside its three sites`
            + `${k > 1 ? ` (${extra} of its ${k} uses)` : ''}: \`${c}\``, key: `${c} #${e}` });
        }
      }
      // Helper-uses too, read in code with its '...' and "..." strings blanked (one line at a time): a copy of the
      // helper's list under another name (any CopyRoles but a CopyRoles.includes read, outside the list's and the
      // helper's definitions: a spread, a CopyRoles?. or other member, a CopyRoles[...] read, the list passed whole
      // or a destructuring rest of it); a name looked up at run time (any globalThis, eval, Function or Reflect
      // word, whatever it does, and any this[...] read); and a unicode escape left in code, which can spell any name.
      let ownFunctionSeen = false;
      let listDefinitionSeen = false;
      for (const { n, c } of code) {
        const own = !ownFunctionSeen && c === OwnFunctionLine;
        if (own) ownFunctionSeen = true;
        const listDefinition = !listDefinitionSeen && c.startsWith(ListDefinition);
        if (listDefinition) listDefinitionSeen = true;
        const bare = c.replace(/'(?:\\.|[^'\\])*'?|"(?:\\.|[^"\\])*"?/g, '""');
        const spreads = (bare.match(ListAt) ?? []).length - (HelperSites[0][1](c) ? 1 : 0) - (listDefinition ? 1 : 0);
        const lookups = (bare.match(LookupAt) ?? []).length - (own ? 1 : 0);
        const escapes = bare.split(Escape).length - 1;
        for (let e = 0; e < spreads; e++) {
          problems.push({ kind: 'helper-use', text: `a copy of the list of ${Helper} (the list spread, read or passed `
            + `whole) at line ${n} outside its definition: \`${c}\``, key: `list ${c} #${e}` });
        }
        for (let e = 0; e < escapes; e++) {
          problems.push({ kind: 'helper-use', text: `a unicode escape in code (it can spell any name) at line ${n}: `
            + `\`${c}\``, key: `escape ${c} #${e}` });
        }
        for (let e = 0; e < lookups; e++) {
          problems.push({ kind: 'helper-use', text: `a name looked up at run time (on the global object, through `
            + `an evaluated string or a function body) at line ${n}: \`${c}\``, key: `lookup ${c} #${e}` });
        }
      }
      for (const [what, is] of HelperSites) {
        const k = uses.filter(({ c }) => is(c)).length;
        if (k !== 1) problems.push({ kind: 'helper-site', text: `${Helper}'s ${what} found ${k} times` });
      }
      return problems;
    };
    // The problems a planted text adds over a base text's own, and their kinds in order of first appearance.
    const judge = (base, planted) => {
      const left = bindingProblems(base).map((p) => `${p.kind}: ${p.key ?? p.text}`);
      const problems = bindingProblems(planted).filter((p) => {
        const k = left.indexOf(`${p.kind}: ${p.key ?? p.text}`);
        if (k >= 0) left.splice(k, 1);
        return k < 0;
      });
      return { problems, kinds: [...new Set(problems.map((p) => p.kind))] };
    };
    const shown = (problems) => problems.map((p) => `${p.kind}: ${p.text}`).join(' | ') || 'no problem found';
    // Replaces the first line whose code (trimmed) passes the test with the given lines, kept indented; the text is
    // unchanged when there is none.
    const atLine = (t, is, to) => {
      const ls = t.split('\n');
      const k = ls.findIndex((l) => is(l.trim()));
      if (k >= 0) ls.splice(k, 1, ...to(ls[k].trim()).map((l) => ls[k].slice(0, ls[k].indexOf(ls[k].trim())) + l));
      return ls.join('\n');
    };
    const atCall = (t, to) => atLine(t, (c) => c === VerdictCall, to);
    // The verdict call rewritten to read both verdicts from the list the given expression returns.
    const fromList = (f) => `const [ownNotice, hardNotice] = [r, h].map((c) => (${f}(c === h ? 'altered' : `
      + "WidthCopyRole).includes(WidthCopyRole) ? 'listed' : 'not listed'));";
    const bindingPlants = [
      { name: 'verdict-from-helper', kinds: ['one-call', 'helper-use'], edit: (t) => atCall(t, () => [
        fromList(Helper)]) },
      { name: 'helper-read-after-call', kinds: ['helper-use'],
        edit: (t) => atCall(t, (call) => [call, `const hardFromHelper = ${Helper}(WidthCopyRole);`]) },
      { name: 'verdicts-hard-coded', kinds: ['one-call'],
        edit: (t) => atCall(t, () => ["const [ownNotice, hardNotice] = ['not listed', 'listed'];"]) },
      { name: 'alias-on-allowed-line', kinds: ['helper-use'],
        edit: (t) => atLine(t, (c) => c.includes('${' + Helper + '(copyOf)') && c.endsWith(';'),
          (c) => [`${c.slice(0, -1)}; const alias = ${Helper};`]) },
      // Copies of the helper's list: spread in its order, spread reordered, and through CopyRoles.concat,
      // CopyRoles?.concat and CopyRoles['concat'].
      ...[['list-copy', 'const listed = (role) => [...CopyRoles, ...LimitCopyRoles, ...AnchorCopyRoles,',
        '  ...(role === WidthCopyRole ? [] : [WidthCopyRole])];'],
      ['reordered-list-copy', 'const listed = (role) => [...LimitCopyRoles, ...CopyRoles, ...AnchorCopyRoles,',
        '  ...(role === WidthCopyRole ? [] : [WidthCopyRole])];'],
      ['list-concat', 'const listed = (role) => CopyRoles.concat(LimitCopyRoles, AnchorCopyRoles,',
        '  role === WidthCopyRole ? [] : [WidthCopyRole]);'],
      ['list-optional-concat', 'const listed = (role) => CopyRoles?.concat(LimitCopyRoles, AnchorCopyRoles,',
        '  role === WidthCopyRole ? [] : [WidthCopyRole]);'],
      ['list-bracket-concat', "const listed = (role) => CopyRoles['concat'](LimitCopyRoles, AnchorCopyRoles,",
        '  role === WidthCopyRole ? [] : [WidthCopyRole]);']].map(([name, ...list]) => ({ name,
        kinds: ['one-call', 'helper-use'], edit: (t) => atCall(t, () => [...list, fromList('listed')]) })),
      // The helper's name built at run time: on globalThis (also through ?.), in eval (also indirect and through
      // window.eval?.), in a new Function body (also through new (Function) and an alias of Function).
      ...[['name-built-on-globalThis', "globalThis['copyProofs' + 'Skipped']"],
        ['name-built-on-optional-globalThis', "globalThis?.['copyProofs' + 'Skipped']"],
        ['name-built-in-eval', "eval('copyProofs' + 'Skipped')"],
        ['name-built-in-indirect-eval', "(0, eval)('copyProofs' + 'Skipped')"],
        ['name-built-in-window-eval', "window.eval?.('copyProofs' + 'Skipped')"],
        ['name-built-in-new-Function', "new Function('return copyProofs' + 'Skipped')()"],
        ['name-built-in-new-parenthesized-Function', "new (Function)('return copyProofs' + 'Skipped')()"],
        ['name-built-in-aliased-Function', "F('return copyProofs' + 'Skipped')()", 'const F = Function;']]
        .map(([name, f, ...before]) => ({ name, kinds: ['one-call', 'helper-use'],
          edit: (t) => atCall(t, () => [...before, fromList(f)]) })),
      // The harness's own new Function line is allowed once, by its exact text: an exact copy of it after the call
      // and a line that starts like it but looks the helper up must each add a helper-use.
      ...[['own-Function-copied', OwnFunctionLine],
        ['own-Function-prefix-faked', "const compile = (text) => new Function('CountField', 'return copyProofs' "
          + "+ 'Skipped')(CountField);"]].map(([name, line]) => ({ name, kinds: ['helper-use'],
        edit: (t) => atCall(t, (call) => [call, line]) })),
      // P8-71: the helper's name spelled with a unicode escape (copyProofs\u0053kipped, \u0065val), looked up
      // through Reflect.get and this[...], and its list passed whole (a destructuring rest, Array.from, [].concat).
      ...[['name-unicode-escaped', 'copyProofs\\u0053kipped'],
        ['eval-unicode-escaped', "\\u0065val('copyProofs' + 'Skipped')"],
        ['name-looked-up-through-Reflect', "Reflect.get(scope, 'copyProofs' + 'Skipped')"],
        ['name-looked-up-on-this', "this['copyProofs' + 'Skipped']"]]
        .map(([name, f]) => ({ name, kinds: ['one-call', 'helper-use'], edit: (t) => atCall(t, () => [fromList(f)]) })),
      ...[['list-destructuring-rest', 'const {includes: inc, ...rest} = CopyRoles;',
        'const listed = (role) => Object.values(rest).concat(LimitCopyRoles, AnchorCopyRoles,',
        '  role === WidthCopyRole ? [] : [WidthCopyRole]);'],
      ['list-array-from', 'const listed = (role) => Array.from(CopyRoles).concat(LimitCopyRoles, AnchorCopyRoles,',
        '  role === WidthCopyRole ? [] : [WidthCopyRole]);'],
      ['list-empty-concat', 'const listed = (role) => [].concat(CopyRoles, LimitCopyRoles, AnchorCopyRoles,',
        '  role === WidthCopyRole ? [] : [WidthCopyRole]);']].map(([name, ...list]) => ({ name,
        kinds: ['one-call', 'helper-use'], edit: (t) => atCall(t, () => [...list, fromList('listed')]) })),
      // On the helper-use base (below): its helper-use replaced by another one (the same kind on other code) adds
      // that helper-use, so matching by kind alone fails; a code line added above it (its line number shifted, its
      // code unchanged) adds nothing, so matching by the line-numbered text fails.
      { name: 'other-helper-use-on-base', kinds: ['helper-use'], base: true,
        edit: (t) => atLine(t, (c) => c === `void ${Helper};`,
          () => [`const hardFromHelper = ${Helper}(WidthCopyRole);`]) },
      { name: 'line-shift-on-base', kinds: [], base: true, edit: (t) => atCall(t, (call) => ['void 0;', call]) }];
    // The helper-use base: a text with one helper use added after the verdict call.
    const baseOf = (src) => atCall(src, (call) => [call, `void ${Helper};`]);
    const editNotFound = (m) => `call-site plant ${m.name} did not apply (its edit point was not found), so it was `
      + 'not tested';
    const baseNotMade = (m) => `call-site plant ${m.name} did not apply (its helper-use base was not made: the verdict `
      + 'call was not found), so it was not tested';
    const NotBound = 'the comment-width verdicts are not bound to the one call: ';
    const BaselineNotApplied = 'the baseline call-site plant did not apply';
    // A plant tried on a text: its did-not-apply message, or the problems it adds over its base text's own.
    const tryPlant = (m, src) => {
      const from = m.base ? baseOf(src) : src;
      const planted = m.edit(from);
      if (m.base && from === src) return { message: baseNotMade(m) };
      if (planted === from) return { message: editNotFound(m) };
      return judge(from, planted);
    };
    // The README's validator list gives the number of call-site plants.
    const Counts = ['zero', 'one', 'two', 'three', 'four', 'five', 'six', 'seven', 'eight', 'nine', 'ten', 'eleven',
      'twelve', 'thirteen', 'fourteen', 'fifteen', 'sixteen', 'seventeen', 'eighteen', 'nineteen', 'twenty',
      'twenty-one', 'twenty-two', 'twenty-three', 'twenty-four', 'twenty-five', 'twenty-six', 'twenty-seven',
      'twenty-eight', 'twenty-nine', 'thirty'];
    const readme = fs.readFileSync(path.join(repo, 'adapters', 'gltf', 'README.md'), 'utf8').replace(/\s+/g, ' ');
    const counted = `${Counts[bindingPlants.length] ?? bindingPlants.length} call-site plants`;
    // Every call-site binding check run on a text: its failures in the order they are printed, and its pass line
    // when there is none.
    const bindingChecks = (src) => {
      const failures = [];
      const base = baseOf(src);
      const own = bindingProblems(src);
      // The real problem first (P8-71): a problem of the text itself is printed before any plant's or the
      // baseline's did-not-apply that it may cause.
      if (own.length) failures.push(NotBound + shown(own));
      const caught = [];
      for (const m of bindingPlants) {
        const { message, problems, kinds } = tryPlant(m, src);
        if (message) { failures.push(message); continue; }
        if (kinds.join(', ') !== m.kinds.join(', ')) {
          failures.push(`call-site plant ${m.name} was not caught as `
            + `${m.kinds.join(' and ') || 'adding no problem'}: ${shown(problems)}`);
        } else caught.push(`${m.name} (${kinds.join(' and ') || 'nothing added'})`);
      }
      // The baseline plant: a text already holding a helper-use (after the call), then given only hard-coded
      // verdicts (one-call), must not be judged as verdict-from-helper (one-call and helper-use).
      const [fromHelper, hardCodedPlant] = [bindingPlants[0], bindingPlants[2]];
      const baseKinds = bindingProblems(base).map((p) => p.kind);
      const onBase = hardCodedPlant.edit(base);
      let baseline = '';
      if (base === src || onBase === base || baseKinds.join(', ') !== 'helper-use') {
        failures.push(`${BaselineNotApplied} (its base must hold one helper-use and take the `
          + `${hardCodedPlant.name} edit), so it was not tested: base ${shown(bindingProblems(base))}`);
      } else {
        const { problems, kinds } = judge(base, onBase);
        if (kinds.join(', ') === fromHelper.kinds.join(', ')) {
          failures.push(`a pre-existing helper-use makes a plant adding only one-call count as `
            + `${fromHelper.name}: the plant is judged by every problem of its text, not the ones it adds: `
            + shown(problems));
        } else {
          baseline = `a ${hardCodedPlant.name} plant on a text already holding a helper-use adds ${kinds.join(' and ')
            || 'nothing'}, not read as ${fromHelper.name}`;
        }
      }
      // The did-not-apply guard plant: on a text with the verdict call gone, a plant on the helper-use base must
      // report that its base was not made (its own message), and a plant on the call that its edit point was not
      // found.
      const noCall = atCall(src, () => ['void 0;']);
      const guardChecked = bindingPlants.filter((m) => m.base || m === fromHelper);
      const guardWrong = noCall === src ? ['the verdict call was not found to remove']
        : guardChecked.map((m) => ({ m, said: tryPlant(m, noCall).message, want: (m.base ? baseNotMade : editNotFound)(m) }))
          .filter(({ said, want }) => said !== want)
          .map(({ m, said, want }) => `${m.name} said ${JSON.stringify(said ?? 'nothing')}, not ${JSON.stringify(want)}`);
      if (guardWrong.length) {
        failures.push(`the did-not-apply guard plant (the verdict call gone) is not reported by each plant's own `
          + `message: ${guardWrong.join('; ')}`);
      }
      const guardLine = `with the verdict call gone, ${guardChecked.filter((m) => m.base).map((m) => m.name)
        .join(' and ')} report their base was not made and ${fromHelper.name} its edit point not found`;
      if (!readme.includes(counted)) {
        failures.push(`adapters/gltf/README.md does not give the current number of call-site plants (\`${counted}\`)`);
      }
      const bound = failures.length ? '' : `call-site binding: both verdicts through \`${VerdictCall}\`, ${Helper} `
        + `only at its three sites (once each); plants caught: ${caught.join(', ')}; ${baseline}; ${guardLine}; `
        + `README: ${counted}`;
      return { failures, bound };
    };
    const { failures: bindingFailures, bound } = bindingChecks(text);
    for (const f of bindingFailures) { ok = false; fail('gltf-validator-comment-width', f); }
    // The real problem first (P8-71): on a text holding a helper-use (the helper-use base), the not-bound failure
    // naming that helper-use is printed first, before the baseline's did-not-apply that it also causes.
    const onBase = bindingChecks(baseOf(text)).failures;
    const notBoundFirst = onBase.length > 1 && onBase[0].startsWith(NotBound) && onBase[0].includes(`void ${Helper};`)
      && onBase.slice(1).some((f) => f.startsWith(BaselineNotApplied));
    if (!notBoundFirst) {
      ok = false;
      fail('gltf-validator-comment-width', 'on a text holding a helper-use the real problem is not printed first, '
        + `before the baseline's did-not-apply: ${onBase.map((f) => JSON.stringify(f)).join(', ') || 'no failure'}`);
    }
    // The comment above the ownFunctionSeen loop names what the loop flags (P8-71).
    const LoopNames = ['any globalThis, eval, Function or Reflect', 'this[...]', 'a unicode escape', 'CopyRoles?.',
      'CopyRoles[...]', 'a destructuring rest'];
    const srcLines = text.split(/\r?\n/);
    const loopAt = srcLines.findIndex((l) => l.trim() === 'let ownFunctionSeen = false;');
    let top = loopAt;
    while (top > 0 && srcLines[top - 1].trim().startsWith('//')) top--;
    const loopComment = srcLines.slice(top, Math.max(loopAt, 0)).map((l) => l.trim().slice(2).trim()).join(' ');
    const unnamed = LoopNames.filter((w) => !loopComment.includes(w));
    if (loopAt < 0 || unnamed.length) {
      ok = false;
      fail('gltf-validator-comment-width', loopAt < 0 ? 'the ownFunctionSeen loop was not found'
        : `the comment above the ownFunctionSeen loop does not name ${unnamed.map((w) => `\`${w}\``).join(', ')}`);
    }
    if (bound && notBoundFirst && loopAt >= 0 && !unnamed.length) {
      const done = `${bound}; on a text holding a helper-use the not-bound failure is printed first; the loop `
        + 'comment names what it flags';
      lines.push(done);
      pass('comment width: ' + done);
    }
  }
  const wide = text.split(/\r?\n/).map((l, n) => ({ n: n + 1, l }))
    .filter(({ l }) => commentAt(l) >= 0 && l.length > CommentWidth);
  const checksWidth = !copyOf || copyOf === WidthCopyRole;
  if (checksWidth && CommentWidth !== RepositoryCommentWidth) {
    ok = false;
    fail('gltf-validator-comment-width', `CommentWidth is ${CommentWidth}, not the repository's `
      + `${RepositoryCommentWidth}-column comment limit (the plants follow CommentWidth, so they cannot catch it)`);
  }
  if (checksWidth && wide.length) {
    ok = false;
    fail('gltf-validator-comment-width', `${wide.length} comment ${wide.length === 1 ? 'line of the harness is'
      : 'lines of the harness are'} over ${CommentWidth} columns: `
      + wide.map(({ n, l }) => `line ${n} (${l.length})`).join(', '));
  } else if (checksWidth) lines.push(`comment lines of the harness: all at most ${CommentWidth} columns`);
  // A failed self-test ends the run here, by itself: it does not wait for skipOrFail, whose guard it tests.
  if (!ok) { console.log(`gltf-validator: FAIL (${failures} failures; ${SelfExit})`); process.exit(1); }
  annotate('notice', 'gltf-validator-skip-guard', lines.join('\n'));
}

function skipOrFail(reason) {
  if (failures) { console.log(`gltf-validator: FAIL (${failures} failures before the skip)`); process.exit(1); }
  if (args.require) { fail('gltf-validator', reason + ' (--require: a skip is not allowed here)'); process.exit(1); }
  console.log('SKIP gltf-validator: ' + reason + '. The Khronos glTF-Validator check runs in CI (job gltf-validator); locally: '
    + 'npm install --no-save gltf-validator@<pinned version in .github/workflows/ci.yml> in a directory outside the checkout, '
    + 'dotnet build interfaces/cli --configuration Release, then pass --validator <that directory> --cli <Bim.Cli.dll> --work <directory>.');
  process.exit(0);
}

// ---------------- prerequisites (a stated skip locally, an error under --require) ----------------
let validator, pkg;
if (!args.validator) skipOrFail('no glTF-Validator directory given (--validator or GLTF_VALIDATOR_DIR)');
try {
  const req = createRequire(path.join(path.resolve(args.validator), 'package.json'));
  pkg = req('gltf-validator/package.json');
  validator = req('gltf-validator');
} catch (error) {
  skipOrFail(`gltf-validator is not installed under ${args.validator} (${error.code ?? error.message})`);
}
if (!args.cli || !fs.existsSync(args.cli)) skipOrFail(`the CLI build ${args.cli || '(no --cli given)'} does not exist`);
const probe = spawnSync(args.dotnet, ['--version'], { encoding: 'utf8' });
if (probe.error || probe.status !== 0) skipOrFail(`${args.dotnet} is not runnable (${probe.error?.code ?? 'exit ' + probe.status})`);
if (!args.work) skipOrFail('no --work directory given');

const runtimeVersion = typeof validator.version === 'function' ? validator.version() : '(no version())';
annotate('notice', 'gltf-validator-package', `${pkg.name} ${pkg.version} (validator ${runtimeVersion}), licence ${pkg.license}, node ${process.version}`);
if (pkg.name !== 'gltf-validator' || pkg.license !== ExpectedLicence) fail('gltf-validator-licence', `expected package gltf-validator licensed ${ExpectedLicence}, got ${pkg.name} licensed ${pkg.license}`);
else pass(`validator package ${pkg.name} ${pkg.version} is licensed ${ExpectedLicence}`);

// ---------------- goldens, read from tests/gltf/Program.cs (the source of truth) ----------------
const program = fs.readFileSync(path.join(repo, 'tests', 'gltf', 'Program.cs'), 'utf8');
function golden(name) {
  const m = program.match(new RegExp(`const string ${name} = "([0-9A-F]{64})";`));
  if (!m) { fail('gltf-validator-golden', `tests/gltf/Program.cs holds no golden ${name}`); return null; }
  return m[1];
}

fs.mkdirSync(args.work, { recursive: true });
const out = fs.mkdtempSync(path.join(path.resolve(args.work), 'p8-30-'));
const sha = (bytes) => createHash('sha256').update(bytes).digest('hex').toUpperCase();
const fixture = (name) => path.join(here, 'fixtures', name);
const cli = (...cliArgs) => spawnSync(args.dotnet, [args.cli, ...cliArgs], { encoding: 'utf8' });
const shown = (r) => `exit ${r.status}, stdout ${String(r.stdout).trim().slice(0, 600)} stderr ${String(r.stderr).trim().slice(0, 400)}`;

// ---------------- compiled layout intents: init + apply-intent through the CLI ----------------
// expect: exact door, window and level counts and the exact number of walls on each level.
function compileLayout(name, intentFile, expect) {
  const store = path.join(out, `${name}-store`);
  const init = cli('init', store, fixture('layout-head.json'));
  if (init.status !== 0 || !String(init.stdout).includes('"succeeded"')) { fail('gltf-validator-layout', `${name}: init of layout-head.json: ${shown(init)}`); return null; }
  const apply = cli('apply-intent', '--store', store, '--intent', fixture(intentFile));
  let envelope = null;
  try { envelope = JSON.parse(apply.stdout); } catch { /* reported below */ }
  if (apply.status !== 0 || envelope?.status !== 'succeeded') { fail('gltf-validator-layout', `${name}: apply-intent of ${intentFile}: ${shown(apply)}`); return null; }
  const project = JSON.parse(fs.readFileSync(path.join(store, 'project.json'), 'utf8')).Project;
  const elements = project?.Elements ?? [];
  const kinds = (k) => elements.filter((e) => e.Kind === k);
  const levels = kinds('level');
  const wallsOn = levels.map((l) => kinds('wall').filter((w) => w.Dependencies?.[0] === l.Id).length);
  const problems = [];
  if (kinds('door').length !== expect.doors || kinds('window').length !== expect.windows) problems.push(`${kinds('door').length} doors and ${kinds('window').length} windows, expected ${expect.doors} and ${expect.windows}`);
  if (levels.length !== expect.wallsPerLevel.length) problems.push(`${levels.length} levels, expected ${expect.wallsPerLevel.length}`);
  else expect.wallsPerLevel.forEach((w, n) => {
    if (wallsOn[n] !== w) problems.push(`level ${n} (elevation ${levels[n].GeometryMetres?.[0]}) holds ${wallsOn[n]} walls, expected ${w}`);
  });
  if (wallsOn.reduce((a, b) => a + b, 0) !== kinds('wall').length) problems.push('a wall depends on no compiled level');
  if (problems.length) { fail('gltf-validator-layout', `${name}: the compiled layout holds ${problems.join('; ')}`); return null; }
  const file = path.join(out, `${name}.json`);
  fs.writeFileSync(file, JSON.stringify(project));
  const compiled = `${intentFile} compiled through init + apply-intent (revision ${envelope.revision}): ${elements.length} elements, `
    + `${levels.length} levels at ${levels.map((l) => l.GeometryMetres?.[0]).join('/')} m with ${wallsOn.join('/')} walls, `
    + `${kinds('space').length} spaces, ${kinds('door').length} doors, ${kinds('window').length} windows`;
  pass(compiled);
  return { file, compiled };
}
const layout = compileLayout('layout', 'layout.intent.json', { doors: 1, windows: 1, wallsPerLevel: [4] });
// Two levels: the ground room carries stacked windows (south) and a transom staggered over a door (north); the first
// floor holds two rooms sharing a wall, each with a window: 4 walls below and exactly 7 upstairs (the shared wall
// counted once), as P8-30 compiled it.
const multiLevel = compileLayout('multi-level', 'multi-level.intent.json', { doors: 1, windows: 5, wallsPerLevel: [4, 7] });
annotate('notice', 'gltf-validator-layout', [layout, multiLevel].map((l) => l?.compiled ?? '(not compiled)').join('\n'));

const cases = [
  { name: 'walls', ext: 'glb', input: fixture('walls.json'), golden: golden('GoldenGlb'), openings: 0 },
  { name: 'walls', ext: 'gltf', input: fixture('walls.json'), golden: golden('GoldenGltf'), openings: 0 },
  { name: 'openings', ext: 'glb', input: fixture('openings.json'), golden: golden('GoldenOpeningsGlb'), openings: 2 },
  { name: 'openings', ext: 'gltf', input: fixture('openings.json'), golden: golden('GoldenOpeningsGltf'), openings: 2 },
  { name: 'empty', ext: 'glb', input: fixture('empty.json'), golden: golden('GoldenEmptyGlb'), openings: 0 },
  // tests/gltf holds no .gltf golden for the empty project: its bytes must equal the JSON chunk of the golden empty.glb.
  { name: 'empty', ext: 'gltf', input: fixture('empty.json'), golden: null, sameAsGlbJsonOf: 'empty.glb', openings: 0 },
  { name: 'diagonal-window', ext: 'glb', input: fixture('diagonal-window.json'), golden: null, openings: 1 },
  { name: 'diagonal-window', ext: 'gltf', input: fixture('diagonal-window.json'), golden: null, openings: 1 },
  { name: 'transom-door', ext: 'glb', input: fixture('transom-door.json'), golden: null, openings: 2 },
  { name: 'transom-door', ext: 'gltf', input: fixture('transom-door.json'), golden: null, openings: 2 },
  { name: 'layout', ext: 'glb', input: layout?.file, golden: null, openings: 2 },
  { name: 'layout', ext: 'gltf', input: layout?.file, golden: null, openings: 2 },
  { name: 'multi-level', ext: 'glb', input: multiLevel?.file, golden: null, openings: 6 },
  { name: 'multi-level', ext: 'gltf', input: multiLevel?.file, golden: null, openings: 6 },
  { name: 'stacked-windows', ext: 'glb', input: fixture('stacked-windows.json'), golden: null, openings: 2 },
  { name: 'stacked-windows', ext: 'gltf', input: fixture('stacked-windows.json'), golden: null, openings: 2 },
  { name: 'staggered-door-window', ext: 'glb', input: fixture('staggered-door-window.json'), golden: null, openings: 2 },
  { name: 'staggered-door-window', ext: 'gltf', input: fixture('staggered-door-window.json'), golden: null, openings: 2 },
];

function glbJsonChunk(bytes) {
  const jsonLength = bytes.readUInt32LE(12);
  return { jsonLength, text: bytes.subarray(20, 20 + jsonLength).toString('utf8').replace(/ +$/, '') };
}

const exported = {};
function exportCase(c) {
  const name = `${c.name}.${c.ext}`;
  if (!c.input) { fail('gltf-validator-export', `${name}: no input project (an earlier step failed)`); return null; }
  const output = path.join(out, name);
  const r = cli('export-gltf', c.input, output);
  let envelope = null;
  try { envelope = JSON.parse(r.stdout); } catch { /* reported below */ }
  if (r.status !== 0 || envelope?.status !== 'succeeded' || !fs.existsSync(output)) { fail('gltf-validator-export', `export-gltf ${name}: ${shown(r)}`); return null; }
  const bytes = fs.readFileSync(output);
  const hash = sha(bytes);
  const problems = [];
  if (envelope.format !== c.ext || envelope.sha256 !== hash || envelope.bytes !== bytes.length) problems.push(`envelope ${r.stdout.trim()} does not match the written file (sha256 ${hash}, ${bytes.length} bytes)`);
  if (envelope.openings !== c.openings) problems.push(`envelope openings ${envelope.openings}, expected ${c.openings}`);
  if (c.golden && hash !== c.golden) problems.push(`sha256 ${hash} is not the tests/gltf golden ${c.golden}, so the fixture JSON is not the tests/gltf fixture`);
  if (c.sameAsGlbJsonOf) {
    const glb = exported[c.sameAsGlbJsonOf];
    if (!glb) problems.push(`${c.sameAsGlbJsonOf} was not exported, so there is no GLB JSON chunk to compare with`);
    else if (glbJsonChunk(glb).text !== bytes.toString('utf8')) problems.push(`its text ${bytes.toString('utf8').slice(0, 300)} is not the JSON chunk of ${c.sameAsGlbJsonOf} ${glbJsonChunk(glb).text.slice(0, 300)}`);
  }
  if (problems.length) { fail('gltf-validator-export', `${name}: ${problems.join('; ')}`); return null; }
  c.bytesNote = `${bytes.length} bytes, ${c.golden ? 'sha256 = tests/gltf golden' : c.sameAsGlbJsonOf ? 'bytes = JSON chunk of ' + c.sameAsGlbJsonOf : 'no golden'}, ${c.openings} openings`;
  pass(`export-gltf ${name}: ${c.bytesNote}, sha256 ${hash}`);
  return bytes;
}

const describe = (m) => `${m.code}${m.pointer ? ' at ' + m.pointer : ''}${m.offset !== undefined ? ' at byte ' + m.offset : ''}: ${m.message}`;
// The count check: the listed messages, counted per severity, must equal the report's numErrors, numWarnings, numInfos
// and numHints, every message must have a known severity and nothing may be truncated. Returns the problems found.
function countProblems(issues, messages) {
  const i = issues ?? {};
  const listed = (s) => messages.filter((m) => m.severity === s).length;
  const problems = [];
  // The count is read once, so the message prints the very count compared (a wrong index shows its own count).
  CountField.forEach((field, s) => { const n = listed(s); if (i[field] !== n) problems.push(`${field} ${i[field]} vs ${n} listed`); });
  const unknown = messages.filter((m) => !(m.severity >= 0 && m.severity <= 3));
  if (unknown.length) problems.push(`${unknown.length} messages of unknown severity`);
  if (i.truncated !== false) problems.push(`truncated ${i.truncated}`);
  return problems;
}
// Validates and checks the listed messages against the report's counts (every report, planted ones included).
async function validate(bytes, uri) {
  const report = await validator.validateBytes(new Uint8Array(bytes), { uri, maxIssues: 0, writeTimestamp: false });
  const messages = report.issues?.messages ?? [];
  const bySeverity = (s) => messages.filter((m) => m.severity === s);
  const i = report.issues ?? {};
  const problems = countProblems(i, messages);
  if (problems.length) fail('gltf-validator-counts', `${uri}: listed messages do not match the report counts: ${problems.join(', ')}`);
  else pass(`${uri}: listed messages match the report counts (${CountField.map((f) => `${f} ${i[f]}`).join(', ')}, not truncated)`);
  const counts = `${i.numErrors} errors, ${i.numWarnings} warnings, ${i.numInfos} infos, ${i.numHints} hints${i.truncated ? ' (truncated)' : ''}`;
  return { report, messages, bySeverity, counts };
}

// ---------------- the exported projects: 0 errors, warnings listed and counted ----------------
const reports = []; // every validated report, for the count-check proof
const warningsSeen = [];
const reportLines = [];
let validated = 0;
for (const c of cases) {
  const bytes = exportCase(c);
  if (!bytes) continue;
  const name = `${c.name}.${c.ext}`;
  exported[name] = bytes;
  const { report, messages, bySeverity, counts } = await validate(bytes, name);
  reports.push({ name, issues: report.issues, messages });
  validated++;
  for (const m of messages) console.log(`${Severity[m.severity]?.toUpperCase() ?? 'SEVERITY ' + m.severity} ${name} ${describe(m)}`);
  for (const w of bySeverity(1)) warningsSeen.push(`${name} ${describe(w)}`);
  if (report.issues.numErrors !== 0 || bySeverity(0).length !== 0 || report.issues.truncated) fail('gltf-validator-errors', `${name}: ${counts}: ${bySeverity(0).map(describe).join('; ').slice(0, 800)}`);
  else pass(`${name}: Khronos glTF-Validator reports ${counts}`);
  const listed = messages.filter((m) => m.severity >= 2).map((m) => `${Severity[m.severity]} ${m.code}`);
  reportLines.push(`${name} (${c.bytesNote}): ${counts}; generator ${report.info?.generator ?? '-'}; ${listed.length ? 'infos/hints: ' + [...new Set(listed)].join(', ') : 'no infos or hints'}`);
}
// One notice per kind of result (GitHub keeps only 10 notices per step).
annotate('notice', 'gltf-validator-report', `${validated} exported files validated:\n` + reportLines.join('\n'));
if (validated !== cases.length) fail('gltf-validator-errors', `${validated} of ${cases.length} exported files were validated`);
if (warningsSeen.length) annotate('warning', 'gltf-validator-warnings', `${warningsSeen.length} validator warnings on the exported projects:\n` + warningsSeen.join('\n').slice(0, 3000));
else annotate('notice', 'gltf-validator-warnings', 'validator warnings on the exported projects: none');
console.log(`warnings on the exported projects: ${warningsSeen.length ? warningsSeen.join(' ; ') : 'none'}`);

// ---------------- planted broken files ----------------
// A planted copy rewrites the JSON and/or the binary buffer of an exported file, keeping every other byte. For .gltf the
// buffer is the base64 data: URI; for .glb it is the BIN chunk, and the JSON chunk is re-padded with spaces.
const DataUri = 'data:application/octet-stream;base64,';
const GlbBin = 0x004e4942;
function plantGltf(bytes, editJson, editBin) {
  const json = JSON.parse(bytes.toString('utf8'));
  if (editBin) {
    const uri = json.buffers?.[0]?.uri;
    if (!uri?.startsWith(DataUri)) throw new Error('buffer 0 is not an embedded data: URI');
    const bin = Buffer.from(uri.slice(DataUri.length), 'base64');
    editBin(bin, json);
    json.buffers[0].uri = DataUri + bin.toString('base64');
  }
  if (editJson) editJson(json);
  return Buffer.from(JSON.stringify(json), 'utf8');
}
function plantGlb(bytes, editJson, editBin) {
  const { jsonLength, text } = glbJsonChunk(bytes);
  const json = JSON.parse(text);
  const binHeader = 20 + jsonLength;
  if (bytes.length < binHeader + 8 || bytes.readUInt32LE(binHeader + 4) !== GlbBin) throw new Error('no BIN chunk after the JSON chunk');
  const bin = Buffer.from(bytes.subarray(binHeader + 8, binHeader + 8 + bytes.readUInt32LE(binHeader)));
  if (editBin) editBin(bin, json);
  if (editJson) editJson(json);
  let jsonBytes = Buffer.from(JSON.stringify(json), 'utf8');
  jsonBytes = Buffer.concat([jsonBytes, Buffer.alloc((4 - (jsonBytes.length % 4)) % 4, 0x20)]);
  const header = Buffer.alloc(20);
  header.writeUInt32LE(0x46546c67, 0); header.writeUInt32LE(2, 4); header.writeUInt32LE(20 + jsonBytes.length + 8 + bin.length, 8);
  header.writeUInt32LE(jsonBytes.length, 12); header.writeUInt32LE(0x4e4f534a, 16);
  const binChunkHeader = Buffer.alloc(8);
  binChunkHeader.writeUInt32LE(bin.length, 0); binChunkHeader.writeUInt32LE(GlbBin, 4);
  return Buffer.concat([header, jsonBytes, binChunkHeader, bin]);
}
function firstPrimitive(json) {
  const primitive = json.meshes?.[0]?.primitives?.[0];
  const position = json.accessors?.[primitive?.attributes?.POSITION];
  const indices = json.accessors?.[primitive?.indices];
  if (!position || !indices || position.min?.length !== 3 || position.max?.length !== 3) throw new Error('mesh 0 primitive 0 has no POSITION accessor with min/max or no indices accessor');
  return { position, indices };
}
const longerAccessor = (json) => { firstPrimitive(json).position.count += 1000; }; // 12 000 bytes past its buffer view
function indexPastVertexCount(bin, json) {
  const { position, indices } = firstPrimitive(json);
  const view = json.bufferViews?.[indices.bufferView];
  if (indices.componentType !== 5125 || !view) throw new Error('the indices accessor is not UNSIGNED_INT in a buffer view');
  // The first index is set to one past the last vertex.
  bin.writeUInt32LE(position.count, (view.byteOffset ?? 0) + (indices.byteOffset ?? 0));
}
const minBelowData = (json) => { firstPrimitive(json).position.min[0] -= 1; };
const maxAboveData = (json) => { firstPrimitive(json).position.max[1] += 1; };
function binChunkLengthPastEnd(bytes) {
  const copy = Buffer.from(bytes);
  const binHeader = 20 + copy.readUInt32LE(12);
  if (copy.readUInt32LE(binHeader + 4) !== GlbBin) throw new Error('no BIN chunk after the JSON chunk');
  copy.writeUInt32LE(copy.readUInt32LE(binHeader) + 4, binHeader); // 4 bytes past the file end, still 4-aligned
  return copy;
}

// Planted GLB header faults: the magic "glTF" with its last byte changed (the first byte stays "g", so the file is
// still read as GLB) and the container version 2 changed to 1.
function glbHeader(offset, value) {
  return (bytes) => {
    const copy = Buffer.from(bytes);
    if (copy.readUInt32LE(0) !== 0x46546c67 || copy.readUInt32LE(4) !== 2) throw new Error('not a version 2 GLB');
    if (offset === 3) copy[3] = value; else copy.writeUInt32LE(value, offset);
    return copy;
  };
}
// The POSITION buffer view's byteStride 12 lowered to 8 (still a valid stride value, but less than a VEC3 FLOAT element).
const smallByteStride = (json) => { json.bufferViews[firstPrimitive(json).position.bufferView].byteStride = 8; };
// The POSITION accessor's byteOffset moved by 2 bytes, so it is no longer a multiple of the FLOAT component size 4.
const misalignedOffset = (json) => { const { position } = firstPrimitive(json); position.byteOffset = (position.byteOffset ?? 0) + 2; };

const planted = [
  { kind: 'accessor-out-of-range', source: 'openings.gltf', code: 'ACCESSOR_TOO_LONG', make: (b) => plantGltf(b, longerAccessor) },
  { kind: 'accessor-out-of-range', source: 'openings.glb', code: 'ACCESSOR_TOO_LONG', make: (b) => plantGlb(b, longerAccessor) },
  { kind: 'index-past-vertex-count', source: 'openings.gltf', code: 'ACCESSOR_INDEX_OOB', make: (b) => plantGltf(b, null, indexPastVertexCount) },
  { kind: 'index-past-vertex-count', source: 'openings.glb', code: 'ACCESSOR_INDEX_OOB', make: (b) => plantGlb(b, null, indexPastVertexCount) },
  { kind: 'position-min-below-data', source: 'diagonal-window.gltf', code: 'ACCESSOR_MIN_MISMATCH', make: (b) => plantGltf(b, minBelowData) },
  { kind: 'position-min-below-data', source: 'diagonal-window.glb', code: 'ACCESSOR_MIN_MISMATCH', make: (b) => plantGlb(b, minBelowData) },
  { kind: 'position-max-above-data', source: 'transom-door.gltf', code: 'ACCESSOR_MAX_MISMATCH', make: (b) => plantGltf(b, maxAboveData) },
  { kind: 'position-max-above-data', source: 'transom-door.glb', code: 'ACCESSOR_MAX_MISMATCH', make: (b) => plantGlb(b, maxAboveData) },
  { kind: 'bin-chunk-length-past-end', source: 'openings.glb', code: 'GLB_CHUNK_TOO_BIG', make: binChunkLengthPastEnd },
  { kind: 'glb-bad-magic', source: 'multi-level.glb', code: 'GLB_INVALID_MAGIC', make: glbHeader(3, 0x58) },
  { kind: 'glb-bad-version', source: 'layout.glb', code: 'GLB_INVALID_VERSION', make: glbHeader(4, 1) },
  { kind: 'byte-stride-below-element', source: 'stacked-windows.gltf', code: 'ACCESSOR_SMALL_BYTESTRIDE', make: (b) => plantGltf(b, smallByteStride) },
  { kind: 'byte-stride-below-element', source: 'stacked-windows.glb', code: 'ACCESSOR_SMALL_BYTESTRIDE', make: (b) => plantGlb(b, smallByteStride) },
  { kind: 'accessor-offset-misaligned', source: 'staggered-door-window.gltf', code: 'ACCESSOR_OFFSET_ALIGNMENT', make: (b) => plantGltf(b, misalignedOffset) },
  { kind: 'accessor-offset-misaligned', source: 'staggered-door-window.glb', code: 'ACCESSOR_OFFSET_ALIGNMENT', make: (b) => plantGlb(b, misalignedOffset) },
];
const plantedLines = [];
for (const p of planted) {
  const name = `planted-${p.kind}-${p.source}`;
  if (!exported[p.source]) { fail('gltf-validator-planted', `${name}: ${p.source} was not exported, so nothing was planted`); continue; }
  let bytes;
  try { bytes = p.make(exported[p.source]); } catch (error) { fail('gltf-validator-planted', `${name}: could not plant: ${error.message}`); continue; }
  if (bytes.equals(exported[p.source])) { fail('gltf-validator-planted', `${name}: the planted copy equals ${p.source}`); continue; }
  const { report, messages, bySeverity, counts } = await validate(bytes, name);
  reports.push({ name, issues: report.issues, messages });
  const errors = bySeverity(0);
  const codes = [...new Set(errors.map((m) => m.code))];
  const caught = errors.filter((m) => m.code === p.code);
  if (report.issues.numErrors > 0 && caught.length > 0) {
    pass(`${name}: caught as ${p.code} (${caught.slice(0, 3).map(describe).join('; ')})`);
    plantedLines.push(`${name}: caught as ${p.code}; ${counts}; error codes: ${codes.join(', ')}`);
  } else {
    fail('gltf-validator-planted', `${name}: NOT caught as ${p.code}; ${counts}; error codes: ${codes.join(', ') || 'none'}: ${errors.map(describe).join('; ').slice(0, 800)}`);
  }
}
annotate('notice', 'gltf-validator-planted', `${plantedLines.length} of ${planted.length} planted broken files caught:\n` + plantedLines.join('\n'));
// Each kind of break has its own expected code.
const kindsByCode = new Map();
for (const p of planted) kindsByCode.set(p.code, new Set([...(kindsByCode.get(p.code) ?? []), p.kind]));
for (const [code, kinds] of kindsByCode) if (kinds.size !== 1) fail('gltf-validator-planted', `code ${code} is expected for ${[...kinds].join(' and ')}; each planted break needs its own code`);

// ---------------- the count check is not vacuous ----------------
// For each severity, one real report that lists a message of that severity is copied with one such message removed
// (its counts kept); the count check must flag the copy and accept the unchanged report. The error severity must be
// proven (every planted report lists errors); a severity no real report lists is noted as proven only by the synthetic
// count proof, named in the notice.
const proofLines = [];
Severity.forEach((label, s) => {
  const source = reports.find((r) => r.messages.some((m) => m.severity === s));
  if (!source) {
    if (s === 0) fail('gltf-validator-count-proof', 'no validated report lists an error, so the count check was not shown to catch a removed message');
    else proofLines.push(`${label}: no validated report lists one, so not proven on a real report; proven by the synthetic count proof ${SyntheticProof} (its notice and PASS lines: a listed ${label} removed or moved is flagged, and every countProblems mutant is caught)`);
    return;
  }
  const removed = source.messages.findIndex((m) => m.severity === s);
  const fewer = source.messages.filter((_, n) => n !== removed);
  const onOriginal = countProblems(source.issues, source.messages);
  const onFewer = countProblems(source.issues, fewer);
  if (onOriginal.length || onFewer.length === 0) {
    fail('gltf-validator-count-proof', `${source.name} with its ${label} ${source.messages[removed].code} removed (${fewer.length} of ${source.messages.length} messages listed): `
      + `the count check reported ${onFewer.length ? onFewer.join(', ') : 'nothing'}; on the unchanged report it reported ${onOriginal.length ? onOriginal.join(', ') : 'nothing'}`);
    return;
  }
  const line = `${label}: ${source.name} with one ${source.messages[removed].code} removed is caught (${onFewer.join(', ')}); the unchanged report passes`;
  pass('count check ' + line);
  proofLines.push(line);
});
annotate('notice', 'gltf-validator-count-proof', proofLines.join('\n'));

console.log(`gltf-validator: ${failures === 0 ? 'PASS' : 'FAIL'} (${failures} failures, ${notices} notices), outputs in ${out}`);
process.exit(failures === 0 ? 0 : 1);
