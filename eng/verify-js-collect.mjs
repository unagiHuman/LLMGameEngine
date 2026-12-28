// node eng/verify-js-collect.mjs <product folder>   (a built js-three game on a PC with a GPU; about 30 s)
// js/engine/collect.js: 5 frames with --collect-scenes must collect what the page "collect" shows later; without it, or for a thing that was in no scene, a shader must be missing.
import fs from 'node:fs'; import os from 'node:os'; import path from 'node:path'; import {spawnSync} from 'node:child_process';
const from = process.argv[2], exe = from && fs.readdirSync(from).find(f => f.endsWith('.exe')); if (!exe) throw Error('needs the folder of a built js-three game');
const at = f => new URL('../' + f, import.meta.url), tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'js-collect-')); let bad = 0, n = 0;
const run = (...args) => { const r = spawnSync(path.join(tmp, exe), ['--self-test', '--size', '320x180', '--storage', path.join(tmp, 'store'), ...args], {cwd: tmp, encoding: 'utf8', timeout: 60000}); return {code: r.status, text: r.stdout + r.stderr}; };
try {
  for (const f of fs.readdirSync(from)) if (!['src', '.cache', 'shaders.pkg', 'pipelines.txt'].includes(f)) fs.cpSync(path.join(from, f), path.join(tmp, f), {recursive: true});
  fs.cpSync(at('src/Samples.ThreeJs/js/pages/collect/src'), path.join(tmp, 'src'), {recursive: true});
  for (const r of ['gl', 'nodes']) for (const [collect, late, complete] of [[true, false, true], [false, false, false], [true, true, false]]) {
    const pkg = path.join(tmp, `${n++}.pkg`), a = run('--frames', '25', ...collect ? ['--collect-scenes'] : [], '--query', '?r=' + r, '--shader-package-out', pkg), b = run('--frames', '90', '--query', `?r=${r}${late ? '&late=1' : ''}`, '--shader-package', pkg);
    const missing = /WEBGL2_SHADER_NOT_PACKAGED/.test(b.text), ok = a.code === 0 && /as before OK/.test(a.text) && !/DIFF/.test(a.text) && missing !== complete && (b.code === 0) === complete;
    if (!ok) bad++; console.log(`${ok ? 'ok  ' : 'FAIL'} ${r} ${collect ? '--collect-scenes' : 'plain'}${late ? ', then a new thing' : ''}: ${/JS_GAME_SHADER_PACKAGE \d+/.exec(a.text)}, ${missing ? 'some missing' : 'none missing'}${ok ? '' : `\n  exits ${a.code} ${b.code}\n${a.text.slice(-500)}\n${b.text.slice(-500)}`}`);
  }
} finally { fs.rmSync(tmp, {recursive: true, force: true}); }
console.log(bad ? `JS_COLLECT FAIL: ${bad} of ${n}` : `JS_COLLECT PASS: ${n}`); process.exit(bad ? 1 : 0);
