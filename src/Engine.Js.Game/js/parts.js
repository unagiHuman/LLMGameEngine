// A game made of parts, so that several people or agents can work on it at the same time (template js-three-parts,
// spec/js-parts-v1.md). Each part is a folder src/parts/<name>/ and knows the others only through what src/parts.json says it uses.
//
//   import {startParts} from '../js/engine/parts.js';
//   const game = await startParts({world, player}, {scene, camera, renderer, base: import.meta.url});   // the modules of all parts
//   renderer.setAnimationLoop(...): game.update(seconds)          game.save() -> data, game.load(data), game.dispose()
//
// A part:  export function create({name, scene, camera, renderer, random, events, uses}) { return {update(seconds) {}, ...}; }
//   uses.player   the player as contracts/player.d.ts describes it, without update, save, load and dispose
//   events.tell('hit', value), events.on('hit', value => ...)   news; they arrive together after all parts were updated
//   random()      0..1, each part its own numbers: use it instead of Math.random. Other ones each time the game is played, the same ones in
//                 --capture, --self-test and the test of a part, or with a seed: startParts(modules, {..., seed: 7})
// With ?part=enemies the page runs src/parts/enemies/test.js instead of the game: that part, and fake.js of what it uses.
//   export default ({part, uses, events, scene, camera, renderer, check}) => ({update(seconds, time) {}})
//   check(true or false, 'what must hold')      check.by(seconds, () => true or false, 'what must have happened by then')
// The test ends after 1.9 s (--self-test runs 2 s); a longer one says export const seconds = 5 and needs --self-test --frames 310.
import {GridHelper} from 'three';

const OWN = new Set(['update', 'save', 'load', 'dispose']);
const fail = (code, text) => { throw Object.assign(Error(`${code}: ${text}`), {code}); };

/** The names in the order of what they use. */
function ordered(table) {
  const list = [], state = {};
  const visit = (name, way) => {
    if (state[name] === 2) return;
    if (!table[name]) fail('PARTS_TABLE', `${way.at(-1)} uses '${name}', which is not in parts.json`);
    if (state[name] === 1) fail('PARTS_TABLE', `the parts use each other in a circle: ${[...way.slice(way.indexOf(name)), name].join(' > ')}`);
    state[name] = 1;
    for (const u of table[name].uses ?? []) visit(u, [...way, name]);
    state[name] = 2; list.push(name);
  };
  for (const name of Object.keys(table)) visit(name, []);
  return list;
}

function randomOf(text) { // mulberry32 from the letters of the text
  let a = 2166136261; for (const c of text) a = Math.imul(a ^ c.codePointAt(0), 16777619);
  return () => { a = a + 0x6d2b79f5 | 0; let t = Math.imul(a ^ a >>> 15, 1 | a); t = t + Math.imul(t ^ t >>> 7, 61 | t) ^ t; return ((t ^ t >>> 14) >>> 0) / 4294967296; };
}

/** What others may touch of a part. */
function face(name, part) {
  const view = {};
  for (const [key, d] of Object.entries(Object.getOwnPropertyDescriptors(part))) if (!OWN.has(key))
    Object.defineProperty(view, key, {enumerable: true, get: typeof d.value === 'function' ? (f => () => f)(d.value.bind(part)) : () => part[key],
      set: () => fail('PARTS_USES', `${name}.${key} was written from outside; ${name} changes itself, through what its contract offers`)});
  return new Proxy(Object.freeze(view), {get: (o, k) => k in o || typeof k === 'symbol' || k === 'then' || k === 'toJSON' ? o[k] : fail('PARTS_USES', `${name} has no '${k}'. It has ${Object.keys(o).join(', ') || 'nothing for others'}`)});
}

export async function startParts(modules, {scene, camera, renderer, base, seed = null, table = null, part: only = undefined}) {
  if (!table) {
    if (!base) fail('PARTS_TABLE', 'startParts needs base: import.meta.url');
    const answer = await fetch(new URL('./parts.json', base)); if (!answer.ok) fail('PARTS_TABLE', `src/parts.json is not there (${answer.status})`);
    try { table = await answer.json(); } catch (e) { fail('PARTS_TABLE', `src/parts.json: ${e.message}`); }
  }
  table = table.parts ?? fail('PARTS_TABLE', 'parts.json needs {"parts": {...}}');
  if (only === undefined) only = new URLSearchParams(globalThis.location?.search ?? '').get('part');
  seed ??= only ? 1 : Math.floor(Math.random() * 2 ** 32);
  const news = new Map(), waiting = [], names = new Set(Object.values(table).flatMap(p => p.tells ?? []));
  for (const n of names) news.set(n, new Set());
  const eventsOf = name => ({
    on(event, run) {
      if (!names.has(event)) fail('PARTS_EVENT', `${name} listens for '${event}', which no part tells. There are ${[...names].join(', ') || 'none'}`);
      news.get(event).add(run); return () => news.get(event).delete(run);
    },
    tell(event, value) {
      if (name !== 'test' && !(table[name].tells ?? []).includes(event)) fail('PARTS_EVENT', `${name} tells '${event}', which is not among its tells in parts.json`);
      if (!names.has(event)) fail('PARTS_EVENT', `no part tells '${event}'. There are ${[...names].join(', ') || 'none'}`);
      waiting.push([event, value]);
    },
  });
  const parts = new Map();
  const make = async (name, module, file) => {
    if (typeof module?.create !== 'function') fail('PARTS_CREATE', `${file} has no export function create(...)`);
    const uses = new Proxy(Object.fromEntries((table[name].uses ?? []).map(u => [u, face(u, parts.get(u))])),
      {get: (o, k) => k in o || typeof k === 'symbol' ? o[k] : fail('PARTS_USES', `${name} uses '${k}', which is not among its uses in parts.json`)});
    const part = await module.create({name, scene, camera, renderer, random: randomOf(`${name} ${seed}`), events: eventsOf(name), uses});
    if (!part || typeof part !== 'object') fail('PARTS_CREATE', `create() of ${file} must return an object`);
    parts.set(name, part);
  };
  const all = ordered(table); let test = null, checks = null;
  if (only) {
    if (!table[only]) fail('PARTS_TABLE', `?part=${only}: there is no such part. There are ${all.join(', ')}`);
    const load = file => import(new URL(`./parts/${file}`, base).href);
    const needed = new Set(), need = n => { for (const u of table[n].uses ?? []) if (!needed.has(u)) { need(u); needed.add(u); } }; need(only);
    for (const n of all) if (needed.has(n)) await make(n, await load(`${n}/fake.js`), `parts/${n}/fake.js`);
    await make(only, await load(`${only}/index.js`), `parts/${only}/index.js`);
    const module = await load(`${only}/test.js`), begin = module.default, end = module.seconds ?? 1.9; if (typeof begin !== 'function') fail('PARTS_CREATE', `parts/${only}/test.js has no export default ({part, check, ...}) => ...`);
    checks = {count: 0, wrong: 0, by: [], time: 0, done: false};
    scene.add(checks.floor = new GridHelper(10, 10, 0x6b7787, 0x39424f)); checks.floor.position.y = -.01; // one sees where things are, and a part that draws nothing itself is no empty picture
    const wrong = text => ++checks.wrong && console.error(`PARTS_CHECK: ${only}: ${text} (at ${checks.time.toFixed(2)} s)`);
    const check = (ok, text) => { checks.count++; if (!ok) wrong(text); };
    check.by = (seconds, ok, text) => { if (!(seconds <= end)) fail('PARTS_CHECK', `${only}: '${text}' within ${seconds} s, but the test ends after ${end} s. Longer: export const seconds = ...`); checks.count++; checks.by.push({seconds, ok, text}); };
    checks.look = () => { checks.by = checks.by.filter(c => { if (c.ok()) return false; if (checks.time < c.seconds) return true; wrong(`${c.text}: not within ${c.seconds} s`); return false; });
      if (checks.time >= end && !checks.done) { checks.done = true; if (!checks.count) wrong('the test checks nothing'); console.log(`PARTS_TESTED ${only} checks=${checks.count} wrong=${checks.wrong}`); } };
    // The test holds the part itself, so that it can call save() and load() too.
    test = await begin({part: parts.get(only), uses: Object.fromEntries((table[only].uses ?? []).map(u => [u, parts.get(u)])), events: eventsOf('test'), scene, camera, renderer, check}) ?? {};
  } else {
    const missing = all.filter(n => !modules[n]), more = Object.keys(modules).filter(n => !table[n]);
    if (missing.length || more.length) fail('PARTS_TABLE', `${missing.length ? `src/index.js does not give ${missing.join(', ')}` : `${more.join(', ')} is not in parts.json`}`);
    for (const n of all) await make(n, modules[n], `parts/${n}/index.js`);
  }
  const hand = () => { // news told while news are handed out arrive in the next frame
    for (const [event, value] of waiting.splice(0)) for (const run of [...news.get(event)]) run(value);
  };
  return {
    testing: only ?? null,
    update(seconds) {
      for (const p of parts.values()) p.update?.(seconds);
      hand();
      if (test) { checks.time += seconds; test.update?.(seconds, checks.time); checks.look(); }
    },
    save() { return Object.fromEntries([...parts].filter(([, p]) => p.save).map(([n, p]) => [n, p.save()])); },
    load(data) { waiting.length = 0; for (const [n, p] of parts) if (p.load && data[n] !== undefined) p.load(data[n]); },
    dispose() { if (checks) { scene.remove(checks.floor); checks.floor.dispose(); } for (const p of [...parts.values()].reverse()) p.dispose?.(); parts.clear(); waiting.length = 0; for (const s of news.values()) s.clear(); },
  };
}
