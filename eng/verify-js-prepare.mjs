// node eng/verify-js-prepare.mjs <product folder>   (a built js-three game on a PC with a GPU; about 20 s)
// js/engine/prepare.js on the engine: the page prepare counts what is still made at the first picture. In Chrome the same page says OK too.
import fs from 'node:fs'; import os from 'node:os'; import path from 'node:path'; import {spawn} from 'node:child_process';
const from = process.argv[2], exe = from && fs.readdirSync(from).find(f => f.endsWith('.exe')); if (!exe) throw Error('needs the folder of a built js-three game');
const at = f => new URL('../' + f, import.meta.url), tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'js-prepare-'));
const run = (query, args) => new Promise(done => { let text = ''; const n = Math.random().toString(36).slice(2), p = spawn(path.join(tmp, exe), [...args(n), '--size', '640x360', '--query', query], {cwd: tmp}), late = setTimeout(() => { text += '\nTIMEOUT'; p.kill(); }, 25000);
  for (const s of [p.stdout, p.stderr]) s.on('data', d => { text += d; }); p.on('close', code => { clearTimeout(late); done({code, text}); }); });
const real = n => ['--hidden', '--stats', path.join(tmp, n + '.json'), '--seconds', '5', '--storage', path.join(tmp, n)], still = n => ['--capture', path.join(tmp, n + '.png'), '--frames', '30'];
const cases = [...['?r=gl', '?r=gl&t=target', '?r=gl&bad=1', '?r=gl&top=1', '?r=nodes', '?r=nodes&t=target', '?r=nodes&t=pass', '?r=nodes&bad=1', '?r=nodes&top=1'].map(q => [q, real]), ['?r=gl', still], ['?r=nodes', still]]; let bad = 0; const all = cases.length;
try {
  for (const f of fs.readdirSync(from)) if (!['src', '.cache', 'shaders.pkg', 'pipelines.txt'].includes(f)) fs.cpSync(path.join(from, f), path.join(tmp, f), {recursive: true});
  fs.cpSync(at('src/Samples.ThreeJs/js/pages/prepare/src'), path.join(tmp, 'src'), {recursive: true}); fs.cpSync(at('src/Engine.Js.Game/js/prepare.js'), path.join(tmp, 'js/engine/prepare.js'));
  await Promise.all([1, 2, 3].map(async () => { for (let c; c = cases.shift();) { const [q, how] = c, r = await run(q, how), lines = r.text.split(/\r?\n/).filter(l => l.startsWith('prepare ')), want = q.includes('bad') ? 5 : 4;
    // The broken shader is an error on the console, which makes the exit code of a capture 1; with --stats it is 0.
    if (r.code !== 0 || lines.length !== want || lines.some(l => / DIFF/.test(l))) { bad++; console.log(`  ${q} ${how === still ? 'capture' : ''} exit ${r.code}\n    ${lines.join('\n    ') || r.text.slice(-600)}`); } } }));
} finally { fs.rmSync(tmp, {recursive: true, force: true}); }
console.log(bad ? `JS_PREPARE FAIL: ${bad} of ${all}` : `JS_PREPARE PASS: ${all}`); process.exit(bad ? 1 : 0);
