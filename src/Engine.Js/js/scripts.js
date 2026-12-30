import {displayUrl, displayError} from './network.js';
// Engine.Js (J9b-2): the page's <script> elements as a browser runs them, on Node's module loader.
// - <script type="importmap">: its "imports" and "scopes" map specifiers (exact keys and keys ending in "/", longest
//   match first; scopes by the importing module's URL) before Node's resolver. Unmapped bare specifiers keep Node's
//   resolution (node_modules), as before.
// - <script type="module">, with src or inline, in document order. An inline module's URL is the page URL with
//   "#inline-module-N" (relative imports resolve against the page, as in a browser).
// - Other types (x-shader/x-vertex, application/json, ...) are data blocks: not run, as in a browser.
// - Classic scripts (no type or a JavaScript type; J21b), with src (a file: URL) or inline: run in the global scope
//   (node:vm in this context: top-level var and function declarations become window properties, let / const are shared
//   by the classic scripts), with document.currentScript set. nomodule ones are skipped (a browser with modules skips
//   them). An exception is reported as a browser reports it (Uncaught ...) and the next script still runs.
// - The order (run()), as a browser's parser gives it: parser-blocking classic scripts (no defer / async) in document
//   order with readyState "loading"; then readyState "interactive" and the deferred list in document order (classic
//   defer scripts and module scripts without async); DOMContentLoaded; then the async scripts (classic async and module
//   async, in document order: a browser runs them when they arrive, so any order is allowed); readyState "complete" and
//   window "load". Where it differs: the whole page is parsed before the first script runs (a parser-blocking script in
//   a browser sees the elements before it only), and document.write stops with JS_DOCUMENT_WRITE_UNSUPPORTED.
// With an import map or an inline module, every .js / .mjs file outside node_modules loads as an ES module, as a
// browser loads module scripts (Node would otherwise guess CommonJS without a "type": "module" package.json).
//
// npm packages: the product's node_modules/packages.json (tools/packages: the names the game's scripts import and the files a browser
// would run for them) is read as a part of the import map; the page's own map wins. Those files are all ES modules.
const nodeModule = process.getBuiltinModule('node:module');
const fs = process.getBuiltinModule('node:fs');

const classic = /^((text|application)\/(x-)?(java|ecma)script|text\/jscript|text\/livescript|text\/x-ecmascript|text\/javascript1\.[0-5])$/;
const urlLike = s => /^(\/|\.\/|\.\.\/)/.test(s);
const isUrl = s => { try { new URL(s); return true; } catch { return false; } };
// A specifier or map key: relative and absolute URLs as URLs, others (bare) as they are.
const asKey = (s, base) => urlLike(s) ? new URL(s, base).href : isUrl(s) ? new URL(s).href : s;

/** Reads the page's scripts: the module URLs (entries) and every script to run (steps), and run() to run them in a
 * browser's order. Installs the loader hooks they need. */
export function pageScripts(document, pageUrl, prefix) {
  const entries = [], inline = new Map(), steps = [];
  let map = null, mapAfterModule = false, inlineClassic = 0;
  for (const s of document.getElementsByTagName('script')) {
    const type = (s.getAttribute('type') ?? '').trim().toLowerCase();
    if (type === 'importmap') {
      if (s.hasAttribute('src')) throw Error(prefix + '_IMPORTMAP_SRC: <script type="importmap" src> is not read (browsers do not load it either); put the map inline');
      if (entries.length) mapAfterModule = true;
      let json;
      try { json = JSON.parse(s.textContent); } catch (e) { throw Error(prefix + '_IMPORTMAP_INVALID: ' + e.message); }
      map = merge(map, parse(json, pageUrl, prefix));
    } else if (type === 'module') {
      let u;
      if (s.hasAttribute('src')) u = new URL(s.getAttribute('src'), pageUrl).href;
      else {
        const v = new URL(pageUrl); v.hash = 'inline-module-' + inline.size; u = v.href;
        inline.set(u, s.textContent);
      }
      entries.push(u);
      // async applies to module scripts with or without src
      steps.push({kind: 'module', url: u, el: s, when: s.hasAttribute('async') ? 'async' : 'defer'});
    } else if (type === '' || classic.test(type)) {
      if (s.hasAttribute('nomodule')) continue;
      if (s.hasAttribute('src')) {
        const src = s.getAttribute('src');
        if (!src.trim()) { steps.push({kind: 'classic', el: s, when: 'block', emptySrc: true}); continue; } // Chrome: an 'error' event only
        const u = new URL(src, pageUrl).href;
        if (!u.startsWith('file:')) throw Error(prefix + '_CLASSIC_SCRIPT_SRC: <script src="' + displayUrl(src) + '"> is not a file beside the page (' + displayUrl(u) + '); the engine reads page files only');
        // defer and async apply to classic scripts with src only (async wins)
        steps.push({kind: 'classic', url: u, el: s, when: s.hasAttribute('async') ? 'async' : s.hasAttribute('defer') ? 'defer' : 'block'});
      } else if (s.textContent.trim()) {
        const v = new URL(pageUrl); v.hash = 'inline-script-' + inlineClassic++;
        steps.push({kind: 'classic', url: v.href, el: s, code: s.textContent, when: 'block'});
      }
    }
    // else: a data block (e.g. type="x-shader/x-fragment"), read by the page through the DOM
  }
  if (mapAfterModule) throw Error(prefix + '_IMPORTMAP_LATE: an import map after a module script (a browser ignores it); put it first');
  const packages = packageList();
  if (packages) map = merge(map, parse({imports: packages.imports}, packages.root, prefix));
  if (map || inline.size) install(map, inline, packages);
  return {entries, steps, importMap: map, resolve: (specifier, parent = pageUrl) => (map && lookupAll(map, specifier, parent)) ?? null,
    run: importModule => run(document, steps, importModule ?? (u => import(u)))};
}

// The steps in a browser's order (see the top). importModule(url) imports a module script (the caller's import, so that
// its loader hooks and error handling apply); it may reject, which stops run() as before for module scripts.
async function run(document, steps, importModule) {
  const vm = process.getBuiltinModule('node:vm'), url = process.getBuiltinModule('node:url');
  const win = globalThis.__pageWindow;
  // load / error at a script, readystatechange at the document: not bubbling; DOMContentLoaded bubbles to the window.
  const fire = (type, target) => document._dispatch(document.makeEvent(type, {cancelable: false, bubbles: type === 'DOMContentLoaded'}), target);
  // Engine.Js.Game reports it and goes on (a browser's way); without a reporter (the sample runner) it stops the run.
  const report = e => { if (globalThis.__pageError) globalThis.__pageError(e); else throw e; };
  const classicScript = st => {
    if (st.emptySrc) { fire('error', st.el); return; }
    let code = st.code;
    if (code === undefined) {
      try { code = fs.readFileSync(url.fileURLToPath(st.url), 'utf8'); }
      catch (e) { console.error('JS_SCRIPT_LOAD_FAILED: ' + displayUrl(st.url) + ': ' + displayError(e.message)); fire('error', st.el); return; }
    }
    document.currentScript = st.el;
    try {
      new vm.Script(code, {filename: st.url, importModuleDynamically: vm.constants.USE_MAIN_CONTEXT_DEFAULT_LOADER}).runInThisContext();
    } catch (e) { report(e); }
    finally { document.currentScript = null; }
    if (st.code === undefined) fire('load', st.el);
  };
  const state = s => { document.readyState = s; fire('readystatechange', document); };
  document.readyState = 'loading';
  for (const st of steps) if (st.when === 'block') classicScript(st);
  state('interactive');
  for (const st of steps) if (st.when === 'defer') { if (st.kind === 'classic') classicScript(st); else await importModule(st.url); }
  fire('DOMContentLoaded', document);
  for (const st of steps) if (st.when === 'async') { if (st.kind === 'classic') classicScript(st); else await importModule(st.url); }
  state('complete');
  if (win) fire('load', win);
}

// {root: the product's folder as a URL, imports}, or null. This file is <product>/js/engine/scripts.js.
function packageList() {
  const root = new URL('../../', import.meta.url).href;
  let text;
  try { text = fs.readFileSync(new URL('node_modules/packages.json', root), 'utf8'); } catch { return null; }
  return globalThis.__npmPackages = {root, imports: JSON.parse(text).imports}; // the page's workers take it too (worker.js)
}

function parse(json, base, prefix) {
  if (!json || typeof json !== 'object') throw Error(prefix + '_IMPORTMAP_INVALID: not an object');
  const list = obj => {
    const out = [];
    for (const [k, v] of Object.entries(obj ?? {})) {
      if (typeof v !== 'string') continue;
      const key = asKey(k, base);
      out.push([key, new URL(v, base).href]);
    }
    return out.sort((a, b) => b[0].length - a[0].length);
  };
  const scopes = Object.entries(json.scopes ?? {}).map(([s, m]) => [new URL(s, base).href, list(m)]).sort((a, b) => b[0].length - a[0].length);
  return {imports: list(json.imports), scopes};
}

// Several maps: a key already mapped keeps its first value (the HTML rule for merging import maps).
function merge(a, b) {
  if (!a) return b;
  const keys = new Set(a.imports.map(e => e[0]));
  return {imports: a.imports.concat(b.imports.filter(e => !keys.has(e[0]))).sort((x, y) => y[0].length - x[0].length), scopes: a.scopes.concat(b.scopes)};
}

function lookup(list, key) {
  for (const [k, v] of list) {
    if (k === key) return v;
    if (k.endsWith('/') && key.startsWith(k)) return v + key.slice(k.length);
  }
  return null;
}

function lookupAll(map, specifier, parent) {
  const key = asKey(specifier, parent);
  for (const [scope, list] of map.scopes) {
    if (parent && (parent === scope || (scope.endsWith('/') && parent.startsWith(scope)))) { const r = lookup(list, key); if (r) return r; }
  }
  return lookup(map.imports, key);
}

function install(map, inline, packages) {
  const inPackages = u => packages && u.startsWith(packages.root + 'node_modules/') && !u.startsWith(packages.root + 'node_modules/three/');
  nodeModule.registerHooks({
    resolve(specifier, context, next) {
      if (inline.has(specifier)) return {url: specifier, format: 'module', shortCircuit: true};
      const mapped = map && !specifier.startsWith('node:') ? lookupAll(map, specifier, context.parentURL) : null;
      // On a PC the engine's physics answers for cannon-es (Engine.Js.Physics), also when the npm package is there.
      if (specifier === 'cannon-es' && packages?.imports[specifier] && inPackages(mapped)) { try { const own = next(specifier, context); if (own.url.startsWith('engine:')) return own; } catch { } }
      const r = mapped ? {url: mapped, shortCircuit: true} : next(specifier, context);
      if (r.url.startsWith('file:') && /\.m?js$/.test(new URL(r.url).pathname) && (inPackages(r.url) || !/\/node_modules\//.test(r.url))) return {...r, format: 'module'};
      return r;
    },
    load(u, context, next) {
      if (inline.has(u)) return {format: 'module', source: inline.get(u), shortCircuit: true};
      return next(u, context);
    },
  });
}
