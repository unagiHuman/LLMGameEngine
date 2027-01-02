#!/usr/bin/env node
// Builds a js-three game with its own SDK (Apple Silicon), runs its self-test, then plays and photographs the scenes of longrun/scenes.json.
//   node check-game.mjs <game> <folder for the results> [scene]
// Exit 0: everything passed. A warning of the engine fails too: whoever builds alone overlooks warnings. What is allowed, and how slow a
// frame may be, stands in "limits" of longrun/config.json, which the maker cannot change.
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';

const [gameFolder, outFolder, only] = process.argv.slice(2);
const fail = (code, text) => { console.log(`${code}: ${text}`); process.exit(1); };
if (!gameFolder || !outFolder) fail('LONGRUN_CHECK', 'node check-game.mjs <game> <folder for the results> [scene]');
if (process.platform !== 'darwin' || process.arch !== 'arm64') fail('LONGRUN_CHECK_HOST', 'this check is for Apple Silicon. On another PC name your own command as "check" in longrun/config.json');
const game = path.resolve(gameFolder), out = path.resolve(outFolder);
let plan;
try { plan = JSON.parse(fs.readFileSync(path.join(game, 'longrun/scenes.json'), 'utf8')); } catch (e) { fail('LONGRUN_SCENES', `longrun/scenes.json: ${e.message}`); }
let limits;
try { limits = JSON.parse(fs.readFileSync(path.join(game, 'longrun/config.json'), 'utf8')).limits ?? {}; } catch (e) { fail('LONGRUN_CONFIG', `longrun/config.json: ${e.message}`); }
const allowed = limits.allowWarnings ?? [], scenes = plan.scenes ?? [];
if (!scenes.length) fail('LONGRUN_SCENES', 'longrun/scenes.json names no scene');
for (const s of scenes) {
  if (!/^[a-z0-9-]+$/.test(s.name ?? '')) fail('LONGRUN_SCENES', `"${s.name}": a name has small letters, digits and -`);
  if (!(Number.isInteger(s.frames) && s.frames > 0 && s.frames <= 36000)) fail('LONGRUN_SCENES', `${s.name}: frames from 1 to 36000`);
  if (s.shots && !s.shots.every(n => Number.isInteger(n) && n > 0 && n < s.frames)) fail('LONGRUN_SCENES', `${s.name}: shots lie between 1 and frames`);
}
if (new Set(scenes.map(s => s.name)).size !== scenes.length) fail('LONGRUN_SCENES', 'two scenes have one name');
for (const s of scenes) if (s.film && !(Number.isInteger(s.film) && s.film >= 12 && s.film <= 600 && s.film <= s.frames)) fail('LONGRUN_SCENES', `${s.name}: film is a number of frames from 12 to 600, not more than frames`);
const wanted = only ? scenes.filter(s => s.name === only) : scenes;
if (!wanted.length) fail('LONGRUN_SCENES', `no scene ${only}`);

const run = (file, args, minutes = 5) => {
  const r = spawnSync(file, args, { cwd: game, encoding: 'utf8', maxBuffer: 1 << 28, timeout: minutes * 60000, killSignal: 'SIGKILL' });
  return { code: r.status, text: (r.stdout ?? '') + (r.stderr ?? '') + (r.error ? `\n${r.error.message}` : ''), last: (r.stdout ?? '').trim().split('\n').at(-1) };
};
// The SDK serves one command at a time; another game on this PC may be using it.
const engine = (args, minutes) => { for (let n = 0; ; n++) { const r = run('engine', args, minutes); if (r.code === 0 || n === 30 || !/guard' because it is being used/.test(r.text)) return r; spawnSync('sleep', ['5']); } };
const sdk = engine(['sdk'], 1);
if (sdk.code !== 0) fail('LONGRUN_ENGINE', `engine sdk: ${sdk.text.trim().slice(-400)}`);
const { dotnet } = JSON.parse(fs.readFileSync(path.join(sdk.last, '../../../current.json'), 'utf8'));
const build = engine(['build'], 5);
if (build.code !== 0) { console.log(build.text.slice(-3000)); fail('LONGRUN_BUILD', 'engine build failed (above)'); }
const product = build.last, name = fs.readdirSync(game).find(f => f.endsWith('.csproj')).slice(0, -7);
if (!product.startsWith(path.join(game, '.cache/runs/'))) fail('LONGRUN_BUILD', `unexpected product folder ${product}`);

const problems = [], speeds = [], warnings = new Map();
function play(title, args) {
  const r = run(dotnet, [path.join(product, `${name}.dll`), ...args]);
  const lines = r.text.split('\n').filter(x => !/^\[mvk-|^\tVK_/.test(x)); // MoltenVK talks a lot, also when all is well
  for (const line of lines) {
    const code = /^(?:\[?warn(?:ing)?\]?:? *)?((?:JS|WEBGL2?|ENGINE|THREE|GPU|MATERIAL)_[A-Z0-9_]{4,}):/i.exec(line)?.[1];
    if (code && !/^JS_(TYPES|PLUGIN_SAME)/.test(code) && !allowed.includes(code)) warnings.set(line.slice(0, 300), title);
  }
  if (r.code !== 0) problems.push(`${title} failed (exit ${r.code}):\n${lines.filter(x => x.trim()).slice(-15).join('\n').slice(-2000)}`);
  return r;
}
try {
  const pictures = path.join(out, 'pictures'); fs.rmSync(pictures, { recursive: true, force: true }); fs.mkdirSync(pictures, { recursive: true });
  const seen = s => [...s.query ? ['--query', s.query] : []];
  const types = path.join(sdk.last, 'tools/typescript'); // not in an SDK before 2027-01-02
  if (!only && fs.existsSync(types)) play('types', ['--typescript', game, '--typescript-check', '--typescript-tools', types]);
  const plugins = fs.existsSync(path.join(product, 'plugins/plugins.json')) ? ['--plugin-check'] : []; // also compares C# with the TypeScript
  if (!only) play('self-test', ['--self-test', ...plugins]);
  for (const s of wanted) {
    for (const frames of [...s.shots ?? [], s.frames]) {
      const picture = path.join(pictures, frames === s.frames ? `${s.name}.png` : `${s.name}-${frames}.png`);
      const args = ['--capture', picture, '--frames', String(frames), '--size', s.size ?? '1280x720'];
      args.push(...seen(s));
      if (s.input) args.push('--input-replay', path.resolve(game, 'longrun', s.input));
      const r = play(`scene ${s.name}, frame ${frames}`, args);
      if (r.code === 0 && !fs.existsSync(picture)) problems.push(`scene ${s.name}: no picture`);
      if (frames === s.frames && s.expect && !r.text.includes(s.expect)) problems.push(`LONGRUN_EXPECT: scene ${s.name} ended at frame ${frames} without printing "${s.expect}"`);
    }
    if (s.film) { // twelve moments of the last frames, small: how things move
      const film = path.join(pictures, `${s.name}-film`); fs.mkdirSync(film);
      const args = ['--capture', path.join(film, 'f.png'), '--frames', String(s.frames), '--capture-from', String(s.frames - s.film), '--size', '640x360', ...seen(s)];
      if (s.input) args.push('--input-replay', path.resolve(game, 'longrun', s.input));
      play(`film of ${s.name}`, args);
      const all = fs.readdirSync(film).filter(f => /^f-\d+\.png$/.test(f)).sort();
      if (all.length !== s.film) problems.push(`film of ${s.name}: ${all.length} of ${s.film} pictures`);
      const kept = new Set(Array.from({ length: 12 }, (_, i) => all[Math.round(i * (all.length - 1) / 11)]));
      for (const f of fs.readdirSync(film)) if (!kept.has(f)) fs.rmSync(path.join(film, f));
    }
    if ((limits.gpuMs || limits.scriptMs) && !s.input) { // input cannot be replayed at real speed
      let best = null; // another program may have been busy: the better of two
      for (let n = 0; n < 2; n++) {
        const file = path.join(out, `speed-${s.name}.json`); fs.rmSync(file, { force: true });
        const r = play(`speed of ${s.name}`, ['--stats', file, '--seconds', '5', '--hidden', '--size', s.size ?? '1280x720', ...seen(s)]);
        if (r.code !== 0 || !fs.existsSync(file)) { best = null; if (r.code === 0) problems.push(`speed of ${s.name}: no result`); break; }
        const d = JSON.parse(fs.readFileSync(file, 'utf8')), now = { gpu: d.gpuFrameMs?.median, script: d.scriptMs?.median };
        if (!(now.gpu >= 0) || !(now.script >= 0)) { problems.push(`speed of ${s.name}: no times in the result`); best = null; break; }
        best = best ? { gpu: Math.min(best.gpu, now.gpu), script: Math.min(best.script, now.script) } : now;
        if (!(best.gpu > limits.gpuMs) && !(best.script > limits.scriptMs)) break;
      }
      if (best) {
        speeds.push(`${s.name} gpu ${best.gpu.toFixed(1)} ms, script ${best.script.toFixed(1)} ms`);
        if (best.gpu > limits.gpuMs) problems.push(`LONGRUN_SPEED: scene ${s.name}: the GPU needs ${best.gpu.toFixed(1)} ms for a frame, ${limits.gpuMs} are allowed (1280x720, median)`);
        if (best.script > limits.scriptMs) problems.push(`LONGRUN_SPEED: scene ${s.name}: the page needs ${best.script.toFixed(1)} ms for a frame, ${limits.scriptMs} are allowed (median)`);
      }
    }
  }
} finally { fs.rmSync(product, { recursive: true, force: true }); }
for (const [line, title] of warnings) problems.push(`warning in ${title}: ${line}`);
if (problems.length) { console.log(problems.join('\n\n').slice(0, 9000)); process.exit(1); }
if (speeds.length) console.log('speed: ' + speeds.join('; '));
console.log(`LONGRUN_CHECK_OK self-test and ${wanted.length} scenes, pictures in ${path.join(out, 'pictures')}`);
