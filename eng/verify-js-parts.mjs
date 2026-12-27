// node eng/verify-js-parts.mjs   (Node 24; no GPU, no .NET; some seconds)
// The template js-three-parts: tools/parts finds each broken border and nothing in a sound game; js/engine/parts.js refuses the same at run time.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import {execFileSync, spawnSync} from 'node:child_process';
import {createRequire, registerHooks} from 'node:module';
import {checkParts} from '../tools/parts/parts.mjs';

const root = path.resolve(import.meta.dirname, '..'), ts = createRequire(import.meta.url)('../third_party/typescript-5.7.3/typescript.js');
const work = fs.mkdtempSync(path.join(os.tmpdir(), 'js-parts-')); process.on('exit', () => fs.rmSync(work, {recursive: true, force: true}));
let count = 0; const game = () => { const g = path.join(work, 'g' + count++); fs.cpSync(path.join(root, 'assets/templates/js-three-parts'), g, {recursive: true}); return g; };
const edit = (g, file, from, to) => { const f = path.join(g, file), s = fs.readFileSync(f, 'utf8'); assert(s.includes(from), `${file} has no ${from}`); fs.writeFileSync(f, s.replace(from, to)); };
const codes = (g, o = {}) => checkParts(g, {ts, ...o}).found.map(f => f.code), E = 'src/parts/enemies/index.js';

assert.deepEqual(checkParts(game(), {ts}).found, []);
const broken = [
  ['reads the inside of another part', 'PARTS_IMPORT', g => edit(g, E, "from './data.js'", "from '../player/data.js'")],
  ['imports another part whole', 'PARTS_IMPORT', g => edit(g, E, 'import {colors', "import * as hud from '../hud/index.js';\nimport {colors")],
  ['the same through import()', 'PARTS_IMPORT', g => edit(g, E, 'let next', "import('../hud/index.js'); let next")],
  ['uses a part it did not declare', 'PARTS_USES', g => edit(g, E, 'if (player.lives', 'uses.hud; if (player.lives')],
  ['the same by taking it apart', 'PARTS_USES', g => edit(g, 'src/parts/hud/index.js', 'const {lives} = uses.player', 'const {world} = uses, {lives} = uses.player')],
  ['uses what the contract does not offer', 'PARTS_CONTRACT', g => edit(g, E, 'player.lives <= 0', 'player.body.visible')],
  ['the same through uses.', 'PARTS_CONTRACT', g => edit(g, 'src/parts/hud/index.js', '{lives} = uses.player', '{lives, speed} = uses.player')],
  ['does not keep its own contract', 'PARTS_CONTRACT', g => edit(g, 'src/parts/player/index.js', 'get lives() { return lives; },', '')],
  ['offers more than its contract', 'PARTS_CONTRACT', g => edit(g, 'src/parts/player/index.js', 'position: body.position,', 'position: body.position, held,')],
  ['the stand-in differs from the contract', 'PARTS_CONTRACT', g => edit(g, 'src/parts/player/fake.js', 'lives: 3,', '')],
  ['hides what create() returns', 'PARTS_CONTRACT', g => edit(g, 'src/parts/enemies/fake.js', 'return {count: 3};', 'const e = {count: 3}; return e;')],
  ['tells what it did not declare', 'PARTS_EVENT', g => edit(g, E, "events.tell('hit'", "events.tell('bang'")],
  ['listens for what nobody tells', 'PARTS_EVENT', g => edit(g, 'src/parts/player/index.js', "events.on('hit'", "events.on('hurt'")],
  ['Math.random', 'PARTS_RANDOM', g => edit(g, E, '2 * random()', '2 * Math.random()')],
  ['performance.now', 'PARTS_TIME', g => edit(g, E, 'let next', 'const t = performance.now(); let next')],
  ['THREE.Clock', 'PARTS_TIME', g => edit(g, E, 'let next', 'const c = new THREE.Clock(); let next')],
  ['Clock by its name', 'PARTS_TIME', g => edit(g, E, 'import {colors', "import {Clock} from 'three';\nimport {colors")],
  ['writes a global', 'PARTS_GLOBAL', g => edit(g, E, 'let next', 'window.enemies = balls; let next')],
  ['writes into a global', 'PARTS_GLOBAL', g => edit(g, E, 'let next', 'globalThis.game.score += 1; let next')],
  ['a circle', 'PARTS_TABLE', g => edit(g, 'src/parts.json', '"player": {"uses": ["world"]}', '"player": {"uses": ["world", "enemies"]}')],
  ['more time than a frame has', 'PARTS_TABLE', g => edit(g, 'src/parts.json', '"world": {"uses": []}', '"world": {"uses": [], "gpuMs": 17}')],
  ['a part without a test', 'PARTS_FILE', g => fs.rmSync(path.join(g, 'src/parts/hud/test.js'))],
  ['a part without a contract', 'PARTS_FILE', g => fs.rmSync(path.join(g, 'contracts/hud.d.ts'))],
  ['a syntax error', 'PARTS_FILE', g => edit(g, E, 'let next = EVERY_SECONDS;', 'let next = ;')],
  ['a folder that is no part', 'PARTS_TABLE', g => fs.mkdirSync(path.join(g, 'src/parts/shop'))],
  ['index.js forgets a part', 'PARTS_TABLE', g => edit(g, 'src/index.js', "import * as hud from './parts/hud/index.js';", '')],
];
for (const [what, code, change] of broken) { const g = game(); change(g); const got = codes(g); assert(got.includes(code) && got.every(c => c === code), `${what}: expected only ${code}, got ${got}`); }

// Allowed: packages, three, engine modules, look.js, a file of one's own in a folder, a name that only looks like a part.
{ const g = game(); fs.mkdirSync(path.join(g, 'src/parts/enemies/ways')); fs.writeFileSync(path.join(g, 'src/parts/enemies/ways/near.js'), "import {colors} from '../../../look.js';\nimport {FIRST} from '../data.js';\nimport {NavMesh} from '../../../../js/engine/navigation.js';\nexport const near = [colors, FIRST, NavMesh];\n");
  edit(g, E, 'import {colors', "import gsap from 'gsap';\nimport {near} from './ways/near.js';\nimport {colors"); edit(g, E, 'let next', 'const hud = {x: near, y: gsap}; hud.x; window.addEventListener("blur", () => {}); let next'); assert.deepEqual(checkParts(g, {ts}).found, []); }

// Who changed what, with git: committed, not yet committed, new and renamed files; a game that is a folder of a larger repository.
for (const sub of ['', 'games/run']) {
  const g = game(), top = sub ? path.join(work, 'repo' + count++) : g, at = sub ? path.join(top, sub) : g; if (sub) { fs.mkdirSync(path.dirname(at), {recursive: true}); fs.renameSync(g, at); }
  const git = (...a) => execFileSync('git', ['-C', top, '-c', 'user.name=t', '-c', 'user.email=t@example.com', '-c', 'commit.gpgsign=false', ...a], {stdio: 'pipe'});
  git('init', '-q', '-b', 'main'); git('add', '.'); git('commit', '-q', '-m', 'start'); git('switch', '-q', '-c', 'enemies'); const o = {part: 'enemies', base: 'main'};
  edit(at, 'src/parts/enemies/data.js', 'FIRST = 3', 'FIRST = 4'); fs.writeFileSync(path.join(at, 'src/parts/enemies/new.js'), 'export const a = 1;\n'); git('add', '.'); git('commit', '-q', '-m', 'mine'); assert.deepEqual(codes(at, o), []);
  for (const f of ['.cache/js-dev/status.json', 'obj/a.txt', 'packages.binary-coreclr.lock.json']) { fs.mkdirSync(path.dirname(path.join(at, f)), {recursive: true}); fs.writeFileSync(path.join(at, f), 'x'); } assert.deepEqual(codes(at, o), [], 'what the build makes is nobody\'s change');
  edit(at, 'src/look.js', '0.35', '0.5'); assert.deepEqual(codes(at, o), ['PARTS_OUTSIDE']); git('add', '.'); git('commit', '-q', '-m', 'not mine'); assert.deepEqual(codes(at, o), ['PARTS_OUTSIDE']);
  fs.writeFileSync(path.join(at, 'notes.txt'), 'x'); assert.deepEqual(codes(at, o), ['PARTS_OUTSIDE', 'PARTS_OUTSIDE']); if (sub) { fs.writeFileSync(path.join(top, 'else.txt'), 'x'); assert.equal(codes(at, o).length, 3); fs.rmSync(path.join(top, 'else.txt')); }
  git('switch', '-q', 'main'); git('commit', '-q', '--allow-empty', '-m', 'on'); fs.rmSync(path.join(at, 'notes.txt')); edit(at, 'src/index.html', '<body>', '<body >'); git('commit', '-q', '-am', 'main went on'); git('switch', '-q', 'enemies'); assert.deepEqual(codes(at, o), ['PARTS_OUTSIDE'], 'what others put on main is not mine');
  assert.deepEqual(codes(at, {part: 'enemies', base: 'nowhere'}), ['PARTS_GIT']); assert.deepEqual(codes(at, {part: 'shop'}), ['PARTS_TABLE']);
}
{ const g = game(), run = () => spawnSync(process.execPath, [path.join(root, 'tools/parts/parts.mjs'), g], {encoding: 'utf8'}); let r = run(); assert(r.status === 0 && r.stdout.includes('PARTS_OK 4 parts')); edit(g, E, '2 * random()', '2 * Math.random()'); r = run(); assert(r.status === 1 && /PARTS_RANDOM: src\/parts\/enemies\/index\.js:\d+:/.test(r.stdout) && r.stdout.includes('engine explain PARTS_RANDOM')); }

// ---- the same at run time ----
const three = new URL('../third_party/three/r174/build/three.module.js', import.meta.url).href; registerHooks({resolve: (s, c, next) => s === 'three' ? {url: three, shortCircuit: true} : next(s, c)});
const {startParts} = await import('../src/Engine.Js.Game/js/parts.js'), refuse = async (code, modules, parts, run = () => {}) => { let e = null; try { await run(await startParts(modules, {table: {parts}, part: null})); } catch (x) { e = x; } assert.equal(e?.code, code, e?.stack ?? code); };
const nothing = {create: () => ({})}, log = [];
const mods = {
  a: {create: ({random}) => ({x: 1, n: random(), get y() { return this.x * 2; }, add(k) { this.x += k; return this.x; }, update() { log.push('a'); }, save() { return this.x; }, load(v) { this.x = v; }, dispose() { log.push('-a'); }})},
  b: {create: ({uses, events}) => { events.on('done', v => log.push('done ' + v)); return {update() { log.push('b' + uses.a.y); uses.a.add(1); events.tell('done', uses.a.x); log.push('told'); }, dispose() { log.push('-b'); }}; }},
};
const table = {b: {uses: ['a'], tells: ['done']}, a: {}}, g = await startParts(mods, {table: {parts: table}, part: null});
g.update(1); assert.deepEqual(log.splice(0), ['a', 'b2', 'told', 'done 2']); assert.deepEqual(g.save(), {a: 2}); g.load({a: 9}); g.update(1); assert.deepEqual(log.splice(0), ['a', 'b18', 'told', 'done 10']); g.dispose(); assert.deepEqual(log.splice(0), ['-b', '-a']);
const numbers = async seed => { let n; await startParts({a: mods.a, c: {create: ({uses}) => { n = uses.a.n; return {}; }}}, {table: {parts: {a: {}, c: {uses: ['a']}}}, part: null, seed}); return n; }; assert.equal(await numbers(1), await numbers(1)); assert.notEqual(await numbers(1), await numbers(2)); assert.notEqual(await numbers(), await numbers());
await refuse('PARTS_USES', {a: mods.a, c: {create: ({uses}) => { uses.a; return {}; }}}, {a: {}, c: {}});
for (const bad of [a => a.save(), a => a.update, a => a.z, a => { a.x = 5; }]) await refuse('PARTS_USES', {a: mods.a, c: {create: ({uses}) => { bad(uses.a); return {}; }}}, {a: {}, c: {uses: ['a']}});
await refuse('PARTS_EVENT', {a: {create: ({events}) => { events.on('x', () => {}); return {}; }}}, {a: {}}); await refuse('PARTS_EVENT', {a: {create: ({events}) => { events.tell('x'); return {}; }}, b: nothing}, {a: {}, b: {tells: ['x']}});
await refuse('PARTS_TABLE', {a: nothing}, {a: {}, b: {}}); await refuse('PARTS_TABLE', {a: nothing, b: nothing}, {a: {}}); await refuse('PARTS_TABLE', {a: nothing, b: nothing}, {a: {uses: ['b']}, b: {uses: ['a']}}); await refuse('PARTS_CREATE', {a: {}}, {a: {}}); await refuse('PARTS_CREATE', {a: {create: () => {}}}, {a: {}});
// ---- the test of one part (the four of the template run on the engine: ?part=enemies) ----
{ const at = game(), base = 'file://' + at + '/src/index.js', said = [], keep = [console.error, console.log]; fs.writeFileSync(path.join(at, 'package.json'), '{"type": "module"}');
  const parts = JSON.parse(fs.readFileSync(path.join(at, 'src/parts.json'), 'utf8')), {Scene} = await import('three'), test = async (text, ticks = 120) => { said.length = 0; const n = 't' + count++; fs.cpSync(path.join(at, 'src/parts/world'), path.join(at, 'src/parts', n), {recursive: true}); fs.writeFileSync(path.join(at, 'src/parts', n, 'test.js'), text); parts.parts[n] = {}; console.error = console.log = t => said.push(t);
    try { const g = await startParts({}, {scene: new Scene(), base, table: parts, part: n}); for (let i = 0; i < ticks; i++) g.update(i ? 1 / 60 : 0); g.dispose(); } finally { [console.error, console.log] = keep; delete parts.parts[n]; } return said.map(t => t.replaceAll(n, 'P')); };
  assert.deepEqual(await test('export default ({part, check}) => { check(part.half === 8, "size"); };'), ['PARTS_TESTED P checks=1 wrong=0']);
  assert.deepEqual(await test('export default ({part, check}) => { check(part.half === 7, "size"); let t = 0; check.by(1, () => t > 2, "late"); return {update(s) { t += s; }}; };'), ['PARTS_CHECK: P: size (at 0.00 s)', 'PARTS_CHECK: P: late: not within 1 s (at 1.00 s)', 'PARTS_TESTED P checks=2 wrong=2']);
  assert.deepEqual(await test('export default () => {};'), ['PARTS_CHECK: P: the test checks nothing (at 1.92 s)', 'PARTS_TESTED P checks=0 wrong=1']);
  await assert.rejects(test('export default ({check}) => { check.by(3, () => true, "late"); };'), /PARTS_CHECK: .* the test ends after 1.9 s/); assert.deepEqual(await test('export const seconds = 3; export default ({check}) => { check.by(3, () => true, "x"); };'), []); }
console.log(`js-three-parts: ${broken.length} broken borders found, git, run time, tests of parts PASS`);
