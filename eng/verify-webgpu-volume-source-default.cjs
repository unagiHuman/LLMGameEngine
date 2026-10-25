// Verify the real WebGPU Source exporter, including ownership retained by generated games.
const fs = require('node:fs'), path = require('node:path'), crypto = require('node:crypto');
const {spawnSync} = require('node:child_process');
const options = new Map();
for (let i = 2; i < process.argv.length; i += 2) {
  if (!process.argv[i + 1] || options.has(process.argv[i])) throw Error('Use unique option/value pairs.');
  options.set(process.argv[i], process.argv[i + 1]);
}
const allowed = ['--dotnet', '--exporter', '--manifest', '--configuration', '--output', '--reference-skip', '--reference-eager', '--execution-policy', '--volume-downsample'];
for (const key of options.keys()) if (!allowed.includes(key)) throw Error('Unknown option: ' + key);
const need = key => path.resolve(options.get(key) || (() => { throw Error('Missing ' + key); })());
const root = need('--output');
if (fs.existsSync(root)) throw Error('Use a new verification output directory.');
fs.mkdirSync(root, {recursive: true});
const report = {schemaVersion: 1, status: 'running', scope: 'Actual Source exports; no shader compilation or GPU measurement.', checks: []};
const check = (name, passed, detail) => { report.checks.push({name, passed: !!passed, detail}); if (!passed) throw Error(name); };
const hash = file => crypto.createHash('sha256').update(fs.readFileSync(file)).digest('hex');
const read = file => JSON.parse(fs.readFileSync(file, 'utf8'));
// Mesh builders own fresh GUID namespaces. Preserve handle suffixes and identity aliasing,
// and compare every other Scene field exactly; never overwrite the exported Scene itself.
function comparableScene(file) {
  const scene = read(file), owners = new Map();
  for (const instance of scene.instances) {
    const identity = instance.motionIdentity;
    if (typeof identity !== 'string') continue;
    const match = /^([0-9a-f]{32}):([0-9]+)$/.exec(identity);
    if (!match) continue;
    if (!owners.has(match[1])) owners.set(match[1], owners.size);
    instance.motionIdentity = 'owner' + owners.get(match[1]) + ':' + match[2];
  }
  return JSON.stringify(scene);
}
function run(name, volumeArgs, accepted = true) {
  const output = path.join(root, name);
  const args = [need('--exporter'), '--manifest', need('--manifest'), '--output', output];
  for (const key of ['--configuration', '--execution-policy', '--volume-downsample']) if (options.has(key)) args.push(key, options.get(key));
  const child = spawnSync(need('--dotnet'), [...args, ...volumeArgs], {encoding: 'utf8', maxBuffer: 16 * 1024 * 1024});
  fs.writeFileSync(path.join(root, name + '.log'), (child.stdout || '') + (child.stderr || ''));
  check(name + '-exit', !child.error && (accepted ? child.status === 0 : child.status !== 0), {exitCode: child.status, error: child.error?.message});
  if (!accepted) check(name + '-no-output', !fs.existsSync(output));
  return output;
}
try {
  const automatic = run('Default', []);
  const explicit = run('ExplicitSkip', ['--volume-space-skip', 'true', '--volume-transmittance-cutoff', '0']);
  const eager = run('Eager', ['--volume-space-skip', 'false', '--volume-transmittance-cutoff', '0']);
  for (const file of ['plan.json', 'runtime-game.cs', 'source-game.json', 'source-desktop-equivalence.json'])
    check('default-explicit-' + file, hash(path.join(automatic, file)) === hash(path.join(explicit, file)));
  check('default-explicit-scene-owned-identity', comparableScene(path.join(automatic, 'scene.json')) === comparableScene(path.join(explicit, 'scene.json')),
    'Fresh builder GUID namespaces mapped bijectively; handle suffixes, aliasing and all remaining Scene fields exact. Raw products are preserved.');
  const sourceGame = read(path.join(automatic, 'source-game.json'));
  for (const file of sourceGame.sourceFiles) check('default-explicit-' + file, hash(path.join(automatic, file)) === hash(path.join(explicit, file)));
  for (const directory of ['desktop-probes', 'original-desktop-probes'])
    for (const file of fs.readdirSync(path.join(automatic, directory)))
      check('default-explicit-' + directory + '/' + file, hash(path.join(automatic, directory, file)) === hash(path.join(explicit, directory, file)));
  const config = sourceGame.configuration;
  check('default-owned-skip-no-cutoff', config.__ENGINE_RENDER_VOLUME_SPACE_SKIP === 'true' && config.__ENGINE_RENDER_VOLUME_TRANSMITTANCE_CUTOFF === '0');
  const eagerConfig = read(path.join(eager, 'source-game.json')).configuration;
  check('eager-owned-opt-out', eagerConfig.__ENGINE_RENDER_VOLUME_SPACE_SKIP === 'false' && eagerConfig.__ENGINE_RENDER_VOLUME_TRANSMITTANCE_CUTOFF === '0');
  for (const [key, actual] of [['--reference-skip', automatic], ['--reference-eager', eager]]) {
    if (options.has(key)) check(key + '-plan-exact', hash(path.join(need(key), 'plan.json')) === hash(path.join(actual, 'plan.json')));
  }
  run('InvalidSkip', ['--volume-space-skip', 'TRUE'], false);
  run('InvalidCutoff', ['--volume-transmittance-cutoff', '0.1'], false);
  report.products = {default: automatic, eager, planSha256: read(path.join(automatic, 'source-export-receipt.json')).planSha256};
  report.status = 'passed';
} catch (error) {
  report.status = 'failed'; report.error = String(error.stack || error); process.exitCode = 1;
} finally {
  fs.writeFileSync(path.join(root, 'report.json'), JSON.stringify(report, null, 2));
  console.log(JSON.stringify({status: report.status, checks: report.checks.length, error: report.error, products: report.products}, null, 2));
}
