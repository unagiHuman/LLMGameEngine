// Engine.Js.Game (J9a): a game's page on the engine. C# sets __gameConfig {html, url, width, height, devicePixelRatio,
// realTime}. The HTML becomes the DOM tree of page.js; its <script type="module" src> is imported with Node's resolver,
// so a bare 'three' comes from the game's node_modules (the SDK's r174 copy when the game has none).
import {page} from './page.js';
import {displayError} from './network.js';
import {environment} from './gl.js';
import {png} from './png.js';
import {installUi} from './ui.js';
import {pageScripts} from './scripts.js';
import {loads} from './resources.js';
import {installAudio} from './audio.js';
import {installStorage} from './storage.js';
import {installGamepads} from './gamepad.js';
import {collectShaders} from './collect.js';
const host = globalThis.__host;
const info = JSON.parse(host.info());
const cfg = JSON.parse(globalThis.__gameConfig);
const zlib = process.getBuiltinModule('node:zlib'), fs = process.getBuiltinModule('node:fs'), url = process.getBuiltinModule('node:url');
const path = process.getBuiltinModule('node:path');

// Math.random with a seed (--seed; the fixed steps of --capture and --self-test): the same numbers in each run. They begin anew in each frame, from
// the seed and the frame's number, so that files which arrived in another order change nothing after the loading. Workers: worker.js.
let randomState = cfg.seed >>> 0;
const seedFrame = frame => { randomState = Math.imul(cfg.seed ^ Math.imul(frame + 1, 0x9e3779b1), 0x85ebca6b) >>> 0; };
if (cfg.seed) {
  globalThis.__randomSeed = cfg.seed;
  Math.random = () => { randomState = randomState + 0x6d2b79f5 | 0; let t = Math.imul(randomState ^ randomState >>> 15, 1 | randomState); t = t + Math.imul(t ^ t >>> 7, 61 | t) ^ t; return ((t ^ t >>> 14) >>> 0) / 4294967296; };
}

const collected = cfg.collect ? collectShaders(globalThis) : null; // --collect-scenes
globalThis.collectedScenes = () => JSON.stringify(collected);

// The page's console and errors go to C# (takeLogs) as well as stdout.
const logs = [];
let errors = 0;
const describe = globalThis.__engineDescribe ?? (e => (e && e.stack) || String(e)); // JavaScriptCore's: jsc/web.js
const text = a => a.map(v => typeof v === 'string' ? v : describe(v)).join(' ');
for (const level of ['log', 'info', 'warn', 'error', 'debug']) {
  // C# prints these (dev: with the game's source paths), after load and after each frame.
  console[level] = (...a) => { if (level === 'error') errors++; logs.push({level, text: level === 'error' || level === 'warn' ? displayError(text(a)) : text(a)}); };
}
// Like a browser, an exception in one animation frame callback or event listener is reported and the others still run.
globalThis.__pageError = e => { errors++; logs.push({level: 'error', text: 'Uncaught ' + displayError(describe(e))}); };
globalThis.reportError = globalThis.__pageError;
process.on?.('unhandledRejection', e => globalThis.__pageError(e));

let env = null;
const pg = page({html: cfg.html, url: cfg.url, width: cfg.width, height: cfg.height, devicePixelRatio: cfg.devicePixelRatio ?? 1, makeGl(canvas, attrs) {
  if (env) throw Error('a second WebGL2 canvas is not in the Engine.Js browser surface');
  env = environment({host, ring: globalThis.__ring, partWords: globalThis.__partWords, info, width: 0, height: 0, canvas});
  // The backend's canvas starts at 300x150: a page that sized its canvas before getContext (WebGPURenderer does) tells it here.
  canvas.resizeDrawingBuffer(canvas.width, canvas.height);
  env.attributes = attrs || {};
  return env.context(attrs);
}});
globalThis.__dom = pg;
// Web Audio (J22): C# renders the graph; nothing starts until the page makes an AudioContext.
const audio = globalThis.__audio ? installAudio(globalThis, globalThis.__audio) : null;
// J28: localStorage / sessionStorage and the gamepads, where the host has them.
if (globalThis.__storage) installStorage(globalThis, globalThis.__storage, globalThis.__sessionStorage);
const gamepads = globalThis.__gamepads ? installGamepads(globalThis, globalThis.__gamepads) : null;
// The page's visible HTML through the engine UI (JsGameOptions.HtmlUi): C# takes the display list after each frame.
let ui = null, notesShown = 0, frameTime = 0;
if (cfg.ui) {
  const clip = globalThis.__clipboardHost;
  ui = installUi({document, win: globalThis, measure: globalThis.__uiMeasure, image: globalThis.__uiImage, advances: globalThis.__uiAdvances, textInput: globalThis.__textInputHost,
    clipboard: clip && {read: () => clip(), write: t => { clip(t); }}, Element: globalThis.HTMLElement, Input: globalThis.HTMLInputElement, Select: globalThis.HTMLSelectElement});
  pg.setUi(ui);
  // navigator.clipboard: writing; a browser asks the user before a page reads.
  if (clip && !navigator.clipboard) Object.defineProperty(navigator, 'clipboard', {value: {writeText: async t => { clip(String(t)); }, readText: async () => { throw new DOMException('Read permission denied.', 'NotAllowedError'); }}, configurable: true});
}
globalThis.uiTake = force => {
  if (!ui) return null;
  const json = ui.frame(force, frameTime);
  const notes = pg.notes();
  for (; notesShown < notes.length; notesShown++) console.warn(notes[notesShown]);
  return json;
};
globalThis.takeLogs = () => JSON.stringify(logs.splice(0));
globalThis.errorCount = () => errors;
globalThis.canvasWidth = () => env ? env.gl.drawingBufferWidth : 0;
globalThis.frame = (t, frame, base) => {
  if (cfg.seed) seedFrame(frame);
  audio?.tick();
  frameTime = cfg.realTime ? performance.now() : t; if (ui) ui.stepped = !cfg.realTime;
  gamepads?.update(frameTime);
  if (!env) { pg.runAnimationFrame(frameTime); return base; }
  env.begin(base);
  pg.runAnimationFrame(frameTime);
  return env.endFrame();
};
// readPixels of the page's WebGL2 canvas through the command ring, written as a PNG.
globalThis.capture = (file, base) => {
  if (!env) throw Error('JS_GAME_NO_WEBGL2_CANVAS: the page made no WebGL2 canvas to capture');
  env.begin(base);
  const w = env.gl.drawingBufferWidth, h = env.gl.drawingBufferHeight, px = new Uint8Array(w * h * 4);
  env.readCanvas(w, h, px);
  fs.mkdirSync(path.dirname(file), {recursive: true});
  fs.writeFileSync(file, png(px, w, h, zlib));
  return env.endFrame();
};
globalThis.evaluate = src => JSON.stringify((0, eval)(src)) ?? 'undefined';
let three = null;
globalThis.finish = () => JSON.stringify({node: process.version, three, unknown: env ? env.unknown() : [], ext: env ? env.stats() : {},
  canvas: env ? [env.gl.drawingBufferWidth, env.gl.drawingBufferHeight] : null, pageNotes: pg.notes(), title: document.title, errors});

// The entry: the page's scripts as a browser runs them (scripts.js): the import map, then the classic and module scripts
// (src or inline) in a browser's order (J21b: classic scripts in the global scope, defer / async). Data blocks are not run.
const scriptsOfPage = pageScripts(document, cfg.url, 'JS_GAME');
const entries = scriptsOfPage.entries;
if (!scriptsOfPage.steps.length) throw Error('JS_GAME_NO_ENTRY: ' + cfg.url + ' has no <script> to run (module or classic)');
// Both spellings lead to the same module URL (and the same singleton).
// Explicit page maps retain precedence. The build only ships selected files.
process.getBuiltinModule('node:module').registerHooks({
  resolve(specifier, context, next) {
    const m = /^engine\/([a-z][a-z0-9-]*)(?:\.js)?$/.exec(specifier);
    const own = m && m[1] !== 'physics' ? './' + m[1] + '.js' : null;
    const parent = context.parentURL;
    const target = own ? new URL(own, import.meta.url) :
      parent?.startsWith('file:') && /^\.{1,2}\//.test(specifier) ? new URL(specifier, parent) : null;
    if (target && target.href.startsWith(new URL('./', import.meta.url).href) && !fs.existsSync(target)) {
      const table = new URL('./selection.json', import.meta.url);
      if (fs.existsSync(table)) {
        const selection = JSON.parse(fs.readFileSync(table, 'utf8'));
        const id = selection.owners[target.pathname.split('/').pop()];
        if (id) {
          const src = parent?.startsWith('file:') ? fs.readFileSync(new URL(parent), 'utf8') : '';
          const line = src.slice(0, Math.max(0, src.indexOf(specifier))).split('\n').length;
          throw Error('SDK_MODULE_MISSING: ' + parent + ':' + line + ' ' + specifier + ' requires ' + id +
            ' (' + selection.bytes + ' B). engine modules add ' + id + ' then engine dev update');
        }
      }
    }
    return own ? {url: target.href, format: 'module', shortCircuit: true} : next(specifier, context);
  },
});
// J18: a page extension (Engine.Js.Offload) may add text to the end of the page's own modules as they load
// (globalThis.__pageModuleAppend(url, source) -> string or null): the module runs unchanged, then the added lines in its
// scope.
if (typeof globalThis.__pageModuleAppend === 'function') {
  process.getBuiltinModule('node:module').registerHooks({
    load(u, context, next) {
      const r = next(u, context);
      if (r.format !== 'module' || !u.startsWith('file:') || /\/node_modules\//.test(u)) return r;
      const text = typeof r.source === 'string' ? r.source : new TextDecoder().decode(r.source);
      const add = globalThis.__pageModuleAppend(u, text);
      return add ? {...r, source: text + add} : r;
    },
  });
}
// A module that waits at its top level (await) for a picture frame or for the player: the frames begin meanwhile, as in a browser. The
// loading of files, and workers that have not answered, are waited for, so that the first frame shows a loaded game as before.
// Many lamps (lamps.js) lies between three.js and its lights, so it comes before the page's scripts. No three.js: nothing to do.
try { await import('./lamps.js'); } catch (e) { if (!/\bthree\b/.test(e?.message ?? '')) throw e; }
let started = false;
const running = scriptsOfPage.run(u => import(u)).then(() => { started = true; }, e => { if (!started) throw located(e); globalThis.__pageError(located(e)); });
await Promise.race([running, new Promise(go => {
  let still = 0, silent = 0; const step = 50, look = () => { // a worker that never answers (it was only told something) is waited for 20 s
    if (started) return; const frames = pg.waitsForFrame(); silent = loads.workers && !loads.files ? silent + step : 0; still = loads.files || loads.workers && silent < 20000 ? 0 : still + step;
    if (still >= (frames ? 500 : 3000)) { started = true; go(); } else setTimeout(look, step);
  }; setTimeout(look, step);
})]);

// Node reports a module's syntax error without its file and line: find them by parsing the page's .js files as
// scripts (import/export lines blanked, the body inside an async function so top-level await parses).
function located(e) {
  if (!(e instanceof SyntaxError) || /\.m?js:\d+/.test(String(e.stack))) return e;
  const vm = process.getBuiltinModule('node:vm');
  const dir = path.dirname(url.fileURLToPath(cfg.url));
  const files = fs.readdirSync(dir, {recursive: true}).filter(f => /\.m?js$/.test(f) && !/node_modules/.test(f));
  for (const f of files) {
    const file = path.join(dir, f);
    const code = fs.readFileSync(file, 'utf8')
      .replace(/^\s*import\s+[^;'"]*?(['"][^'"]+['"])\s*;?/gm, m => m.replace(/[^\n]/g, ' '))
      .replace(/^\s*export\s+default\s+/gm, m => ' '.repeat(m.length - 5) + 'void ')
      .replace(/^\s*export\s+(?=(const|let|var|function|class|async)\b)/gm, m => ' '.repeat(m.length))
      .replace(/^\s*export\s*\{[^}]*\}\s*(from\s*['"][^'"]+['"])?\s*;?/gm, m => m.replace(/[^\n]/g, ' '));
    try { new vm.Script('(async function () {' + code + '\n})', {filename: url.pathToFileURL(file).href}); }
    catch (s) {
      if (!(s instanceof SyntaxError)) continue;
      const where = String(s.stack).split('\n').slice(0, 3).join('\n');
      const err = new SyntaxError(e.message + '\n' + where);
      err.stack = 'SyntaxError: ' + e.message + '\n    at ' + where.split('\n')[0] + '\n' + where.split('\n').slice(1).join('\n');
      return err;
    }
  }
  return e;
}

// The three.js the page resolved (the same module instance when the page imported 'three'): log its revision.
// Through the import map when it maps 'three', else Node's node_modules lookup from the first module entry (a page of
// classic scripts only carries its own copy, if any: not looked up).
const mappedThree = scriptsOfPage.resolve('three');
const threeDir = !mappedThree && !entries.length ? null : mappedThree?.startsWith('file:') ? (() => {
  for (let d = path.dirname(url.fileURLToPath(mappedThree)); ; d = path.dirname(d)) {
    const p = path.join(d, 'package.json');
    if (fs.existsSync(p) && JSON.parse(fs.readFileSync(p, 'utf8')).name === 'three') return d;
    if (path.dirname(d) === d) return null;
  }
})() : (() => {
  for (let d = path.dirname(url.fileURLToPath(entries[0])); ; d = path.dirname(d)) {
    const p = path.join(d, 'node_modules', 'three', 'package.json');
    if (fs.existsSync(p)) return path.dirname(p);
    if (path.dirname(d) === d) return null;
  }
})();
if (threeDir) {
  const pkg = JSON.parse(fs.readFileSync(path.join(threeDir, 'package.json'), 'utf8'));
  const build = mappedThree?.startsWith('file:') ? url.fileURLToPath(mappedThree) : path.join(threeDir, 'build', 'three.module.js');
  let revision = null;
  if (fs.existsSync(build)) { try { revision = (await import(url.pathToFileURL(build).href)).REVISION; } catch { } }
  three = {version: pkg.version, revision, path: threeDir};
  console.log(`[engine] three.js r${revision ?? '?'} (${pkg.version}) from ${threeDir}` + (revision === '174' ? '' : ' (not checked: the engine checks r174)'));
} else if (mappedThree) {
  three = {version: null, revision: null, path: mappedThree};
  console.log(`[engine] three.js from ${mappedThree} (import map; no three package.json above it)`);
}
