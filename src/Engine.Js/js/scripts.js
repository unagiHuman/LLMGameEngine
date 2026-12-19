// Engine.Js (J9b-2): the page's <script> elements as a browser runs them, on Node's module loader.
// - <script type="importmap">: its "imports" and "scopes" map specifiers (exact keys and keys ending in "/", longest
//   match first; scopes by the importing module's URL) before Node's resolver. Unmapped bare specifiers keep Node's
//   resolution (node_modules), as before.
// - <script type="module">, with src or inline, in document order. An inline module's URL is the page URL with
//   "#inline-module-N" (relative imports resolve against the page, as in a browser).
// - Other types (x-shader/x-vertex, application/json, ...) are data blocks: not run, as in a browser.
// - Classic scripts (no type or a JavaScript type) stop with <prefix>_CLASSIC_SCRIPT.
// With an import map or an inline module, every .js / .mjs file outside node_modules loads as an ES module, as a
// browser loads module scripts (Node would otherwise guess CommonJS without a "type": "module" package.json).
const nodeModule = process.getBuiltinModule('node:module');

const classic = /^((text|application)\/(x-)?(java|ecma)script|text\/jscript|text\/livescript|text\/x-ecmascript|text\/javascript1\.[0-5])$/;
const urlLike = s => /^(\/|\.\/|\.\.\/)/.test(s);
const isUrl = s => { try { new URL(s); return true; } catch { return false; } };
// A specifier or map key: relative and absolute URLs as URLs, others (bare) as they are.
const asKey = (s, base) => urlLike(s) ? new URL(s, base).href : isUrl(s) ? new URL(s).href : s;

/** Reads the page's scripts and returns the module URLs to import in order. Installs the loader hooks they need. */
export function pageScripts(document, pageUrl, prefix) {
  const entries = [], inline = new Map();
  let map = null, mapAfterModule = false;
  for (const s of document.getElementsByTagName('script')) {
    const type = (s.getAttribute('type') ?? '').trim().toLowerCase();
    if (type === 'importmap') {
      if (s.hasAttribute('src')) throw Error(prefix + '_IMPORTMAP_SRC: <script type="importmap" src> is not read (browsers do not load it either); put the map inline');
      if (entries.length) mapAfterModule = true;
      let json;
      try { json = JSON.parse(s.textContent); } catch (e) { throw Error(prefix + '_IMPORTMAP_INVALID: ' + e.message); }
      map = merge(map, parse(json, pageUrl, prefix));
    } else if (type === 'module') {
      if (s.hasAttribute('src')) entries.push(new URL(s.getAttribute('src'), pageUrl).href);
      else {
        const u = new URL(pageUrl); u.hash = 'inline-module-' + inline.size;
        inline.set(u.href, s.textContent);
        entries.push(u.href);
      }
    } else if (type === '' || classic.test(type)) {
      if (s.hasAttribute('src') || s.textContent.trim())
        throw Error(prefix + '_CLASSIC_SCRIPT: only module scripts are run (found ' + (s.getAttribute('src') || 'an inline classic script') + ')');
    }
    // else: a data block (e.g. type="x-shader/x-fragment"), read by the page through the DOM
  }
  if (mapAfterModule) throw Error(prefix + '_IMPORTMAP_LATE: an import map after a module script (a browser ignores it); put it first');
  if (map || inline.size) install(map, inline);
  return {entries, importMap: map, resolve: (specifier, parent = pageUrl) => (map && lookupAll(map, specifier, parent)) ?? null};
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

function install(map, inline) {
  nodeModule.registerHooks({
    resolve(specifier, context, next) {
      if (inline.has(specifier)) return {url: specifier, format: 'module', shortCircuit: true};
      const mapped = map && !specifier.startsWith('node:') ? lookupAll(map, specifier, context.parentURL) : null;
      const r = mapped ? {url: mapped, shortCircuit: true} : next(specifier, context);
      if (r.url.startsWith('file:') && /\.m?js$/.test(new URL(r.url).pathname) && !/\/node_modules\//.test(r.url)) return {...r, format: 'module'};
      return r;
    },
    load(u, context, next) {
      if (inline.has(u)) return {format: 'module', source: inline.get(u), shortCircuit: true};
      return next(u, context);
    },
  });
}
