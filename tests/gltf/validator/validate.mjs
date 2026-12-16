// P8-20 Khronos glTF-Validator check of the export-gltf verb.
//
// Exports the tests/gltf fixtures (walls, openings, empty model; fixtures/*.json, the same projects whose golden SHA-256
// values tests/gltf/Program.cs asserts) through the CLI verb as .glb and .gltf, checks each envelope and its bytes against
// those goldens, and runs every file through the Khronos glTF-Validator (npm gltf-validator, Apache-2.0). Every file must
// report 0 errors; warnings, infos and hints are listed. A planted broken file (a POSITION accessor longer than its buffer
// view, in .gltf and .glb form) must be reported as an ACCESSOR_TOO_LONG error, so the check is not vacuous.
//
// usage: node tests/gltf/validator/validate.mjs [--require] --validator <dir with node_modules/gltf-validator>
//            --cli <Bim.Cli.dll> --work <directory> [--dotnet <dotnet>]
// Without --require a missing validator, CLI build or dotnet is a stated SKIP (exit 0); CI passes --require.
import { createHash } from 'node:crypto';
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import { createRequire } from 'node:module';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const repo = path.resolve(here, '..', '..', '..');
const ExpectedLicence = 'Apache-2.0';
const PlantedCode = 'ACCESSOR_TOO_LONG';
const Severity = ['error', 'warning', 'info', 'hint'];

const args = { require: false, validator: process.env.GLTF_VALIDATOR_DIR ?? '', cli: '', work: '', dotnet: 'dotnet' };
for (let i = 2; i < process.argv.length; i++) {
  const a = process.argv[i];
  if (a === '--require') args.require = true;
  else if (['--validator', '--cli', '--work', '--dotnet'].includes(a) && i + 1 < process.argv.length) args[a.slice(2)] = process.argv[++i];
  else { console.log(`::error title=gltf-validator::unknown or incomplete argument ${a}`); process.exit(2); }
}

const escape = (s) => String(s).replace(/%/g, '%25').replace(/\r/g, '%0D').replace(/\n/g, '%0A');
const annotate = (level, title, message) => console.log(`::${level} title=${title}::${escape(message)}`);
let failures = 0;
const fail = (title, message) => { failures++; annotate('error', title, message); };
const pass = (message) => console.log('PASS ' + message);

function skipOrFail(reason) {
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
const cases = [
  { fixture: 'walls', ext: 'glb', golden: golden('GoldenGlb') },
  { fixture: 'walls', ext: 'gltf', golden: golden('GoldenGltf') },
  { fixture: 'openings', ext: 'glb', golden: golden('GoldenOpeningsGlb') },
  { fixture: 'openings', ext: 'gltf', golden: golden('GoldenOpeningsGltf') },
  { fixture: 'empty', ext: 'glb', golden: golden('GoldenEmptyGlb') },
  // tests/gltf holds no .gltf golden for the empty project; its bytes are checked against the envelope only.
  { fixture: 'empty', ext: 'gltf', golden: null },
];

fs.mkdirSync(args.work, { recursive: true });
const out = fs.mkdtempSync(path.join(path.resolve(args.work), 'p8-20-'));
const sha = (bytes) => createHash('sha256').update(bytes).digest('hex').toUpperCase();

function exportFixture(c) {
  const input = path.join(here, 'fixtures', c.fixture + '.json');
  const output = path.join(out, `${c.fixture}.${c.ext}`);
  const r = spawnSync(args.dotnet, [args.cli, 'export-gltf', input, output], { encoding: 'utf8' });
  let envelope = null;
  try { envelope = JSON.parse(r.stdout); } catch { /* reported below */ }
  if (r.status !== 0 || envelope?.status !== 'succeeded' || !fs.existsSync(output)) {
    fail('gltf-validator-export', `export-gltf ${c.fixture}.${c.ext}: exit ${r.status}, stdout ${String(r.stdout).trim()} stderr ${String(r.stderr).trim().slice(0, 400)}`);
    return null;
  }
  const bytes = fs.readFileSync(output);
  const hash = sha(bytes);
  if (envelope.format !== c.ext || envelope.sha256 !== hash || envelope.bytes !== bytes.length) fail('gltf-validator-export', `${c.fixture}.${c.ext}: envelope ${r.stdout.trim()} does not match the written file (sha256 ${hash}, ${bytes.length} bytes)`);
  else if (c.golden && hash !== c.golden) fail('gltf-validator-export', `${c.fixture}.${c.ext}: sha256 ${hash} is not the tests/gltf golden ${c.golden}, so the fixture JSON is not the tests/gltf fixture`);
  else { pass(`export-gltf ${c.fixture}.${c.ext}: ${bytes.length} bytes, sha256 ${hash}${c.golden ? ' (tests/gltf golden)' : ''}`); c.bytesNote = `${bytes.length} bytes, ${c.golden ? 'sha256 = tests/gltf golden' : 'no tests/gltf golden'}`; }
  return bytes;
}

const describe = (m) => `${m.code}${m.pointer ? ' at ' + m.pointer : ''}${m.offset !== undefined ? ' at byte ' + m.offset : ''}: ${m.message}`;
async function validate(bytes, uri) {
  const report = await validator.validateBytes(new Uint8Array(bytes), { uri, maxIssues: 0, writeTimestamp: false });
  const messages = report.issues?.messages ?? [];
  return { report, messages, bySeverity: (s) => messages.filter((m) => m.severity === s) };
}

// ---------------- the exported fixtures: 0 errors, warnings listed ----------------
const exported = {};
const warningsSeen = [];
for (const c of cases) {
  const bytes = exportFixture(c);
  if (!bytes) continue;
  const name = `${c.fixture}.${c.ext}`;
  exported[name] = bytes;
  const { report, messages, bySeverity } = await validate(bytes, name);
  for (const m of messages) console.log(`${Severity[m.severity]?.toUpperCase() ?? 'SEVERITY ' + m.severity} ${name} ${describe(m)}`);
  const i = report.issues;
  const counts = `${i.numErrors} errors, ${i.numWarnings} warnings, ${i.numInfos} infos, ${i.numHints} hints${i.truncated ? ' (truncated)' : ''}`;
  const warnings = bySeverity(1);
  for (const w of warnings) warningsSeen.push(`${name} ${describe(w)}`);
  if (i.numErrors !== 0 || i.truncated) fail('gltf-validator-errors', `${name}: ${counts}: ${bySeverity(0).map(describe).join('; ').slice(0, 800)}`);
  else pass(`${name}: Khronos glTF-Validator reports ${counts}`);
  const listed = messages.filter((m) => m.severity >= 2).map((m) => `${Severity[m.severity]} ${m.code}`);
  annotate('notice', 'gltf-validator-report', `${name} (${c.bytesNote ?? 'export check failed'}): ${counts}; generator ${report.info?.generator ?? '-'}; ${listed.length ? 'infos/hints: ' + [...new Set(listed)].join(', ') : 'no infos or hints'}`);
}
if (warningsSeen.length) annotate('warning', 'gltf-validator-warnings', `${warningsSeen.length} validator warnings on the exported fixtures:\n` + warningsSeen.join('\n').slice(0, 3000));
else annotate('notice', 'gltf-validator-warnings', 'validator warnings on the exported fixtures: none');
console.log(`warnings on the exported fixtures: ${warningsSeen.length ? warningsSeen.join(' | ') : 'none'}`);

// ---------------- planted broken files: accessor out of range must be an error ----------------
function plantJson(json) {
  const accessor = json.accessors?.[0];
  if (!accessor || json.meshes?.[0]?.primitives?.[0]?.attributes?.POSITION !== 0) throw new Error('accessor 0 is not the first POSITION accessor');
  accessor.count += 1000; // 12 000 more bytes than its buffer view holds
  return json;
}
function plantedGltf(bytes) {
  return Buffer.from(JSON.stringify(plantJson(JSON.parse(bytes.toString('utf8')))), 'utf8');
}
function plantedGlb(bytes) {
  const jsonLength = bytes.readUInt32LE(12);
  const json = plantJson(JSON.parse(bytes.subarray(20, 20 + jsonLength).toString('utf8').trimEnd()));
  let text = Buffer.from(JSON.stringify(json), 'utf8');
  text = Buffer.concat([text, Buffer.alloc((4 - (text.length % 4)) % 4, 0x20)]);
  const rest = bytes.subarray(20 + jsonLength); // the BIN chunk, unchanged
  const header = Buffer.alloc(20);
  header.writeUInt32LE(0x46546c67, 0); header.writeUInt32LE(2, 4); header.writeUInt32LE(20 + text.length + rest.length, 8);
  header.writeUInt32LE(text.length, 12); header.writeUInt32LE(0x4e4f534a, 16);
  return Buffer.concat([header, text, rest]);
}
for (const [source, plant] of [['openings.gltf', plantedGltf], ['openings.glb', plantedGlb]]) {
  const name = 'planted-accessor-out-of-range-' + source;
  if (!exported[source]) { fail('gltf-validator-planted', `${name}: ${source} was not exported, so nothing was planted`); continue; }
  let bytes;
  try { bytes = plant(exported[source]); } catch (error) { fail('gltf-validator-planted', `${name}: could not plant: ${error.message}`); continue; }
  const { report, bySeverity } = await validate(bytes, name);
  const errors = bySeverity(0);
  const caught = errors.filter((m) => m.code === PlantedCode);
  if (report.issues.numErrors > 0 && caught.length > 0) {
    pass(`${name}: caught as ${PlantedCode} (${caught.map(describe).join('; ')})`);
    annotate('notice', 'gltf-validator-planted', `${name}: caught, ${report.issues.numErrors} errors: ${[...new Set(errors.map((m) => m.code))].join(', ')}`);
  } else {
    fail('gltf-validator-planted', `${name}: NOT caught as ${PlantedCode}; ${report.issues.numErrors} errors: ${errors.map(describe).join('; ').slice(0, 800)}`);
  }
}

console.log(`gltf-validator: ${failures === 0 ? 'PASS' : 'FAIL'} (${failures} failures), outputs in ${out}`);
process.exit(failures === 0 ? 0 : 1);
