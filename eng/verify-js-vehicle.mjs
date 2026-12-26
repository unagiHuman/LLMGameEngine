// node eng/verify-js-vehicle.mjs <product folder>   (a built js-three game; about ten seconds)
// Runs src/Samples.ThreeJs/js/pages/drive with ?check=1 in the product's exe: several shapes per body, cone-twist joints, RaycastVehicle and RigidVehicle.
import fs from 'node:fs'; import os from 'node:os'; import path from 'node:path'; import {spawnSync} from 'node:child_process'; import {fileURLToPath} from 'node:url';
const from = process.argv[2], exe = from && fs.readdirSync(from).find(f => f.endsWith('.exe') || fs.existsSync(path.join(from, f + '.runtimeconfig.json'))); if (!exe) throw Error('needs the folder of a built js-three game');
const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'js-vehicle-')); let text = '', code = 0;
try {
  for (const f of fs.readdirSync(from)) if (f !== 'src' && f !== '.cache') fs.cpSync(path.join(from, f), path.join(tmp, f), {recursive: true});
  fs.cpSync(fileURLToPath(new URL('../src/Samples.ThreeJs/js/pages/drive/src/', import.meta.url)), path.join(tmp, 'src'), {recursive: true});
  const r = spawnSync(path.join(tmp, exe), ['--capture', path.join(tmp, 'drive.png'), '--frames', '3', '--size', '640x360', '--query', '?check=1&auto=1'], {cwd: tmp, encoding: 'utf8', timeout: 120000}); text = r.stdout + r.stderr; code = r.status;
} finally { fs.rmSync(tmp, {recursive: true, force: true}); }
const lines = text.split(/\r?\n/), passed = lines.filter(l => l.includes('[check] PASS')).length, failed = lines.filter(l => l.includes('[check] FAIL')), done = lines.some(l => l.includes('[check] summary 0 failed'));
for (const l of [...failed, ...lines.filter(l => l.includes('[cost]'))]) console.log('  ' + l.trim());
if (code !== 0 || !done && !failed.length) console.log(text.trim().split(/\r?\n/).slice(-5).join('\n'));
const ok = code === 0 && done && !failed.length; console.log(`JS_VEHICLE ${ok ? 'PASS' : 'FAIL'}: ${passed} of ${passed + failed.length}`); process.exit(ok ? 0 : 1);
