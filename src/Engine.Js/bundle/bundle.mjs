// Engine.Js (iOS stage 6): puts a game page's ES modules into one classic script for JavaScriptCore, whose public API
// has no module loader. Runs on the developer's machine with Node 24+; the app carries only the result.
//   node --experimental-import-meta-resolve bundle.mjs --root <app folder> --html src/index.html --out <file> [--module <path> ...]
// <app folder> is the built game's folder (js/engine, src, node_modules). Specifiers resolve as in the Node host: the page's
// import map first, then the npm packages prepared by tools/packages (node_modules/packages.json), then Node's resolver; .ts files have their types removed; .json modules are supported.
// All modules share one function scope, so an import is the exporter's variable itself (live, no property reads). Names that
// collide are renamed. Function declarations exist before any module runs, as when modules link. Import cycles work; reading a
// let/const/class of a module that has not run gives undefined instead of a ReferenceError.
// Stops with a named error: JS_BUNDLE_RESOLVE, JS_BUNDLE_SYNTAX, JS_BUNDLE_EXPORT_MISSING, JS_BUNDLE_BUILTIN, JS_BUNDLE_CONST_WRITE.
import fs from 'node:fs';
import path from 'node:path';
import {pathToFileURL, fileURLToPath} from 'node:url';
import {stripTypeScriptTypes} from 'node:module';

// In the engine's own Node (JsTool) the arguments come as a list, an error is thrown and the report is the result.
const inTool = typeof globalThis.__toolInput === 'string', report = [];
const args = inTool ? JSON.parse(globalThis.__toolInput) : process.argv.slice(2), opt = {module: []};
for (let i = 0; i < args.length; i += 2) { const k = args[i].replace(/^--/, ''); if (k === 'module') opt.module.push(args[i + 1]); else opt[k] = args[i + 1]; }
const stop = (code, message) => { if (inTool) throw new Error(code + ': ' + message); console.error(code + ': ' + message); process.exit(1); };
if (!opt.root || !opt.out) stop('JS_BUNDLE_ARGUMENTS', 'needs --root and --out');
const root = fs.realpathSync(path.resolve(opt.root)), rootUrl = pathToFileURL(root + '/').href;

// The parser: acorn (MIT), as Node carries it.
process.removeAllListeners('warning'); process.on('warning', () => { });
let acorn;
try {
  const source = process.binding('natives')['internal/deps/acorn/acorn/dist/acorn'], m = {exports: {}};
  new Function('exports', 'module', source)(m.exports, m); acorn = m.exports;
} catch (e) { stop('JS_BUNDLE_PARSER', 'this Node (' + process.version + ') does not give its acorn: ' + e.message); }

const warnings = [];
const rel = u => u.startsWith(rootUrl) ? u.slice(rootUrl.length) : u;

// ---- the page: import map, module entries, inline modules (scripts.js reads them as the engine does) ----
const inline = new Map(), entries = [];
let mapped = () => null;
if (opt.html) {
  const file = path.join(root, opt.html), url = pathToFileURL(file).href, html = fs.readFileSync(file, 'utf8');
  const elements = [];
  for (const m of html.replace(/<!--[\s\S]*?-->/g, '').matchAll(/<script\b((?:"[^"]*"|'[^']*'|[^>"'])*)>([\s\S]*?)<\/script/gi)) {
    const attributes = new Map();
    for (const a of m[1].matchAll(/([^\s=\/]+)(?:\s*=\s*(?:"([^"]*)"|'([^']*)'|(\S+)))?/g)) attributes.set(a[1].toLowerCase(), a[2] ?? a[3] ?? a[4] ?? '');
    elements.push({getAttribute: n => attributes.get(n) ?? null, hasAttribute: n => attributes.has(n), textContent: m[2]});
  }
  const {pageScripts} = await import(pathToFileURL(path.join(root, 'js/engine/scripts.js')).href);
  const scripts = pageScripts({getElementsByTagName: () => elements}, url, 'JS_GAME');
  for (const s of scripts.steps) if (s.kind === 'module') { entries.push(s.url); if (!s.el.hasAttribute('src')) inline.set(s.url, s.el.textContent); }
  mapped = scripts.resolve;
} else if (fs.existsSync(path.join(root, 'node_modules/packages.json'))) {
  const list = JSON.parse(fs.readFileSync(path.join(root, 'node_modules/packages.json'), 'utf8')).imports;
  mapped = name => Object.hasOwn(list, name) ? new URL(list[name], rootUrl).href : null;
}

function resolve(specifier, parent) {
  if (specifier.startsWith('node:')) stop('JS_BUNDLE_BUILTIN', `'${specifier}' in ${rel(parent)}: Node's modules are not on JavaScriptCore`);
  // The engine's own module name, as js/engine/game.js resolves it.
  const base = parent.replace(/#.*$/, '');
  const m = mapped(specifier, base);
  if (m) return m;
  const helper = /^engine\/([a-z][a-z0-9-]*)(?:\.js)?$/.exec(specifier);
  if (helper && helper[1] !== 'physics') return rootUrl + 'js/engine/' + helper[1] + '.js';
  try { return import.meta.resolve(specifier, base); }
  catch (e) { stop('JS_BUNDLE_RESOLVE', `'${specifier}' in ${rel(parent)}: ${e.message}`); }
}

// ---- reading and analysis ----
const modules = new Map(), order = [];
class Scope { constructor(parent, isFunction) { this.parent = parent; this.isFunction = isFunction; this.names = new Set(); } }

function patternNames(p, out = []) {
  if (!p) return out;
  if (p.type === 'Identifier') out.push(p.name);
  else if (p.type === 'ObjectPattern') p.properties.forEach(q => patternNames(q.type === 'RestElement' ? q.argument : q.value, out));
  else if (p.type === 'ArrayPattern') p.elements.forEach(q => patternNames(q, out));
  else if (p.type === 'AssignmentPattern') patternNames(p.left, out);
  else if (p.type === 'RestElement') patternNames(p.argument, out);
  return out;
}
const children = function* (n) {
  for (const k in n) {
    if (k === 'type' || k === 'start' || k === 'end') continue;
    const v = n[k];
    if (Array.isArray(v)) { for (const x of v) if (x && typeof x.type === 'string') yield x; } else if (v && typeof v.type === 'string') yield v;
  }
};
const isFunction = n => n.type === 'FunctionDeclaration' || n.type === 'FunctionExpression' || n.type === 'ArrowFunctionExpression';

function analyze(m) {
  const scopes = new Map(), top = m.top = new Scope(null, true);
  m.refs = []; m.vars = []; m.writes = []; m.consts = new Set(); m.metas = []; m.dynamic = []; m.async = false;
  const declareVar = (scope, name) => { while (!scope.isFunction) scope = scope.parent; scope.names.add(name); };
  (function declare(n, scope, depth) { // depth: inside a function (await belongs to it)
    if (n.type === 'ImportDeclaration') return;
    if (n.type === 'AwaitExpression' && !depth || n.type === 'ForOfStatement' && n.await && !depth) m.async = true;
    if (n.type === 'VariableDeclaration') {
      if (scope === top && n.kind === 'const') for (const d of n.declarations) for (const name of patternNames(d.id)) m.consts.add(name);
      for (const d of n.declarations) for (const name of patternNames(d.id)) n.kind === 'var' ? declareVar(scope, name) : scope.names.add(name);
    } else if (n.type === 'FunctionDeclaration' || n.type === 'ClassDeclaration') { if (n.id) scope.names.add(n.id.name); }
    let inner = scope;
    if (isFunction(n)) {
      if (n.type === 'FunctionExpression' && n.id) { inner = new Scope(inner, false); inner.names.add(n.id.name); }
      inner = new Scope(inner, true); if (n.type !== 'ArrowFunctionExpression') inner.names.add('arguments');
      for (const p of n.params) for (const name of patternNames(p)) inner.names.add(name);
      depth++;
    } else if (n.type === 'ClassDeclaration' || n.type === 'ClassExpression') { inner = new Scope(scope, false); if (n.id) inner.names.add(n.id.name); }
    else if (n.type === 'StaticBlock' || n.type === 'PropertyDefinition') { inner = new Scope(scope, true); depth++; }
    else if (n.type === 'BlockStatement' || /^For/.test(n.type) || n.type === 'SwitchStatement') inner = new Scope(scope, false);
    else if (n.type === 'CatchClause') { inner = new Scope(scope, false); for (const name of patternNames(n.param)) inner.names.add(name); }
    if (inner !== scope) scopes.set(n, inner);
    for (const c of children(n)) declare(c, inner, depth);
  })(m.ast, top, 0);
  const use = (node, scope, extra) => m.refs.push({node, scope, ...extra});
  (function refs(n, scope) {
    if (!n) return;
    const inner = scopes.get(n) ?? scope;
    switch (n.type) {
      case 'Identifier': use(n, scope); return;
      case 'ImportDeclaration': case 'ExportAllDeclaration': return;
      case 'ExportNamedDeclaration': if (n.declaration) refs(n.declaration, scope); return;
      case 'ExportDefaultDeclaration': refs(n.declaration, scope); return;
      case 'MemberExpression': refs(n.object, scope); if (n.object.type === 'Identifier' && !n.computed && n.property.type === 'Identifier') m.refs[m.refs.length - 1].member = n; if (n.computed) refs(n.property, scope); return;
      case 'Property':
        if (n.computed) refs(n.key, scope);
        if (n.shorthand) {
          const id = n.value.type === 'AssignmentPattern' ? n.value.left : n.value;
          use(id, scope, {shorthand: true});
          if (n.value.type === 'AssignmentPattern') refs(n.value.right, scope);
        } else refs(n.value, scope);
        return;
      case 'MethodDefinition': case 'PropertyDefinition': case 'AccessorProperty':
        if (n.computed) refs(n.key, scope);
        refs(n.value, inner); return;
      case 'AssignmentExpression': case 'UpdateExpression': { // const and imports are variables here: a write would not throw
        const t = n.left ?? n.argument;
        if (t.type === 'Identifier') m.writes.push([t, scope]);
        break;
      }
      case 'LabeledStatement': refs(n.body, scope); return;
      case 'BreakStatement': case 'ContinueStatement': return;
      case 'MetaProperty': if (n.meta.name === 'import') m.metas.push(n); return;
      case 'ImportExpression': m.dynamic.push(n); refs(n.source, scope); return;
      case 'VariableDeclaration': {
        let s = scope; if (n.kind === 'var') while (!s.isFunction) s = s.parent;
        if (s === top) m.vars.push(n);
        break;
      }
      case 'FunctionExpression': n.params.forEach(p => refs(p, inner)); refs(n.body, inner); return;
      case 'FunctionDeclaration': if (n.id) use(n.id, scope); n.params.forEach(p => refs(p, inner)); refs(n.body, inner); return;
      case 'ClassDeclaration': case 'ClassExpression': refs(n.superClass, inner); refs(n.body, inner); return; // the class's own name: see emit
    }
    for (const c of children(n)) refs(c, inner);
  })(m.ast, top);
}

function load(url) {
  if (modules.has(url)) return modules.get(url);
  const m = {url, index: modules.size, deps: [], imports: new Map(), exports: new Map(), stars: [], names: new Map()};
  modules.set(url, m);
  let source = inline.get(url);
  if (source === undefined) {
    if (!url.startsWith('file:')) stop('JS_BUNDLE_RESOLVE', url + ' is not a file (the engine has no network)');
    try { source = fs.readFileSync(fileURLToPath(url), 'utf8'); } catch (e) { stop('JS_BUNDLE_RESOLVE', rel(url) + ': ' + e.message); }
  }
  const ext = new URL(url).pathname.split('.').pop();
  if (ext === 'json' && !inline.has(url)) { m.json = JSON.stringify(JSON.parse(source)); m.source = ''; m.top = new Scope(null, true); m.top.names.add('default'); m.exports.set('default', {local: 'default'}); m.refs = []; order.push(m); return m; }
  if (ext === 'ts' || ext === 'mts') { try { source = stripTypeScriptTypes(source); } catch (e) { stop('JS_BUNDLE_SYNTAX', rel(url) + ': ' + e.message); } }
  m.source = source.replace(/^#!/, '//').replace(/\r\n?/g, '\n');
  try { m.ast = acorn.parse(m.source, {ecmaVersion: 'latest', sourceType: 'module', allowHashBang: true}); }
  catch (e) { stop('JS_BUNDLE_SYNTAX', rel(url) + ': ' + e.message); }
  if (!/\/(node_modules|js\/engine)\//.test(url)) {
    if (/\bnew Worker\b/.test(m.source)) warnings.push('JS_BUNDLE_WORKER: ' + rel(url) + ' makes a Worker; this host has none (JS_WORKER_UNSUPPORTED when it runs)');
    if (/\bWebAssembly\b/.test(m.source)) warnings.push('JS_BUNDLE_WEBASSEMBLY: ' + rel(url) + ' names WebAssembly; iPhone apps do not have it');
  }
  analyze(m);
  const dep = node => { const d = load(resolve(node.value, url)); if (!m.deps.includes(d)) m.deps.push(d); return d; };
  const nameOf = n => n.type === 'Literal' ? n.value : n.name;
  for (const n of m.ast.body) {
    if (n.type === 'ImportDeclaration') {
      const d = dep(n.source);
      for (const s of n.specifiers) {
        m.top.names.add(s.local.name);
        m.imports.set(s.local.name, {from: d, name: s.type === 'ImportNamespaceSpecifier' ? '*' : s.type === 'ImportDefaultSpecifier' ? 'default' : nameOf(s.imported)});
      }
    } else if (n.type === 'ExportNamedDeclaration') {
      if (n.source) { const d = dep(n.source); for (const s of n.specifiers) m.exports.set(nameOf(s.exported), {from: d, name: nameOf(s.local)}); }
      else if (n.declaration) for (const name of n.declaration.type === 'VariableDeclaration' ? n.declaration.declarations.flatMap(d => patternNames(d.id)) : [n.declaration.id.name]) m.exports.set(name, {local: name});
      else for (const s of n.specifiers) m.exports.set(nameOf(s.exported), {local: nameOf(s.local)});
    } else if (n.type === 'ExportAllDeclaration') {
      const d = dep(n.source);
      if (n.exported) m.exports.set(nameOf(n.exported), {from: d, name: '*'}); else m.stars.push(d);
    } else if (n.type === 'ExportDefaultDeclaration') {
      const d = n.declaration, local = /Declaration$/.test(d.type) && d.id ? d.id.name : '*default';
      if (local === '*default') m.top.names.add(local);
      m.exports.set('default', {local});
    }
  }
  for (const [t, scope] of m.writes) {
    let s = scope; while (s && !s.names.has(t.name)) s = s.parent;
    if (s === m.top && (m.consts.has(t.name) || m.imports.has(t.name)))
      stop('JS_BUNDLE_CONST_WRITE', `${rel(url)}:${m.source.slice(0, t.start).split('\n').length} writes '${t.name}', which is ${m.imports.has(t.name) ? 'an import' : 'a const'} (a TypeError in a browser)`);
  }
  for (const d of m.dynamic) if (d.source.type === 'Literal') d.target = load(resolve(d.source.value, url));
  order.push(m);
  return m;
}

// The binding behind an export: {m, local} or {ns: module}; null when absent.
function exported(m, name, seen = new Set()) {
  const key = m.index + ' ' + name;
  if (seen.has(key)) return null;
  seen.add(key);
  if (name === '*') return {ns: m};
  const e = m.exports.get(name);
  if (e) return e.from ? exported(e.from, e.name, seen) : binding(m, e.local, seen);
  if (name === 'default') return null;
  for (const s of m.stars) { const r = exported(s, name, seen); if (r) return r; }
  return null;
}
function binding(m, local, seen) {
  const i = m.imports.get(local);
  if (!i) return {m, local};
  const r = exported(i.from, i.name, seen);
  if (!r) stop('JS_BUNDLE_EXPORT_MISSING', `${rel(m.url)} imports '${i.name}' from ${rel(i.from.url)}, which does not export it`);
  return r;
}
function exportNames(m, seen = new Set()) {
  if (seen.has(m)) return new Set();
  seen.add(m);
  const names = new Set(m.exports.keys());
  for (const s of m.stars) for (const n of exportNames(s, seen)) if (n !== 'default') names.add(n);
  return names;
}

const engineEntry = 'js/engine/game.js';
const roots = [...(opt.html ? [pathToFileURL(path.join(root, engineEntry)).href] : []), ...opt.module.map(p => pathToFileURL(path.join(root, p)).href), ...entries];
for (const u of roots) load(u);
// The engine asks for parts of its own that need three.js (game.js: lamps.js) and goes on without them where the page's three.js is another build, such as
// three.webgpu.js, which lacks what they import. A browser refuses such an import() when it links it; so does the bundle, and it leaves out what only that import wanted.
function lacking(m, seen = new Set()) {
  if (seen.has(m)) return null; seen.add(m);
  for (const i of [...m.imports.values(), ...[...m.exports.values()].filter(e => e.from)])
    if (i.name !== '*' && /\/node_modules\/three\/build\//.test(i.from.url) && !exported(i.from, i.name)) return i.name;
  for (const d of m.deps) { const name = lacking(d, seen); if (name) return name; }
  return null;
}
for (const m of modules.values()) if (/\/js\/engine\//.test(m.url)) for (const d of m.dynamic ?? []) {
  const name = d.target && lacking(d.target); if (!name) continue;
  d.target = null; d.lacks = `The requested module 'three' does not provide an export named '${name}'`;
}
const reached = new Set();
for (const u of roots) (function reach(m) { if (reached.has(m)) return; reached.add(m); m.deps.forEach(reach); for (const d of m.dynamic ?? []) if (d.target) reach(d.target); })(modules.get(u));
for (const [u, m] of modules) if (!reached.has(m)) modules.delete(u);
const list = [...modules.values()];

// ---- names ----
const every = new Set(['__bundle', '__import', 'undefined', 'arguments', 'eval']), globals = new Set(['__bundle', '__import', 'undefined', 'arguments', 'eval']);
for (const m of list) for (const r of m.refs) {
  every.add(r.node.name);
  let s = r.scope; while (s && !s.names.has(r.node.name)) s = s.parent;
  r.top = s === m.top; r.global = !s;
  if (r.global) globals.add(r.node.name);
}
for (const m of list) (function walk(n) { if (n?.type === 'Identifier') every.add(n.name); if (n) for (const c of children(n)) walk(c); })(m.ast);
const reserved = acorn.isIdentifierStart ? new Set('default null true false this super new delete typeof void in instanceof class const let var function return if else for while do switch case break continue try catch finally throw import export extends static yield await enum implements interface package private protected public debugger with'.split(' ')) : new Set();
const taken = new Set(globals);
const fresh = base => { for (let i = 2; ; i++) { const n = base + '$' + i; if (!every.has(n) && !taken.has(n)) return n; } };
const own = m => [...m.top.names].filter(n => !m.imports.has(n));
const readable = m => path.posix.basename(new URL(m.url).pathname).replace(/\.\w+$/, '').replace(/[^\w$]/g, '_').replace(/^(\d)/, '_$1');
for (const m of list) for (const n of own(m)) {
  const base = n === '*default' || reserved.has(n) ? readable(m) + '_default' : n;
  const name = taken.has(base) || (base !== n && every.has(base)) ? fresh(base) : base;
  taken.add(name); m.names.set(n, name);
}
const namespaces = new Map();
const namespace = m => { if (!namespaces.has(m)) { const n = fresh(readable(m) + '_ns'); taken.add(n); namespaces.set(m, n); } return namespaces.get(m); };
const target = r => { // what a top-level reference stands for
  const b = binding(r.m, r.node.name);
  if (b.ns && r.member) { const e = exported(b.ns, r.member.property.name); if (e && !e.ns) return {...e, whole: true}; }
  return b;
};
// A name of another module must not be caught by an inner scope of the importer.
for (const m of list) for (const r of m.refs) if (r.top) {
  r.m = m; r.to = target(r);
  if (r.to.ns) { namespace(r.to.ns); continue; }
  const name = r.to.m.names.get(r.to.local);
  if (name === r.node.name && !r.to.whole) continue;
  for (let s = r.scope; s !== m.top; s = s.parent) if (s.names.has(name)) { const n = fresh(name); taken.add(n); r.to.m.names.set(r.to.local, n); break; }
}

// ---- output ----
const asyncOf = new Map();
const isAsync = (m, path = new Set()) => { if (asyncOf.get(m)) return true; if (path.has(m)) return false; path.add(m); const a = m.async || m.deps.some(d => isAsync(d, path)); if (a) asyncOf.set(m, true); return a; };
const out = [], lines = []; let line = 1;
const put = (text, m, source) => { if (m) lines.push([line, m.index, source]); out.push(text); line += text.split('\n').length; };
const blank = s => s.replace(/[^\n]/g, '');
const lineAt = (m, at) => { let n = 1; for (let i = m.source.indexOf('\n'); i >= 0 && i < at; i = m.source.indexOf('\n', i + 1)) n++; return n; };

function emit(m) {
  const edits = [], edit = (start, end, text) => edits.push({start, end, text});
  const finalName = b => b.ns ? namespace(b.ns) : b.m.names.get(b.local);
  for (const r of m.refs) if (r.global && r.node.name === 'arguments') edit(r.node.start, r.node.end, 'void 0'); // a module has none
  for (const r of m.refs) if (r.top) {
    const name = finalName(r.to);
    if (r.to.whole) edit(r.member.start, r.member.end, name + blank(m.source.slice(r.member.start, r.member.end)));
    else if (r.shorthand) { if (name !== r.node.name) edit(r.node.start, r.node.end, r.node.name + ': ' + name); }
    else if (name !== r.node.name) edit(r.node.start, r.node.end, name);
  }
  for (const n of m.metas) edit(n.start, n.end, `__bundle.meta(${m.index})`);
  for (const n of m.dynamic) {
    if (n.lacks) edit(n.start, n.end, `Promise.reject(new SyntaxError(${JSON.stringify(n.lacks)}))` + blank(m.source.slice(n.start, n.end)));
    else if (n.target) { namespace(n.target); edit(n.start, n.end, `__import(${n.target.index})` + blank(m.source.slice(n.start, n.end))); }
    else { edit(n.start, n.source.start, '__import(('); edit(n.source.end, n.end, `), ${m.index})`); }
  }
  const src = m.source;
  for (const v of m.vars) {
    const loop = v.loop; // set below for `for (var ...`
    if (loop === 'in') { edit(v.start, v.declarations[0].start, ''); continue; }
    edit(v.start, v.declarations[0].start, (loop ? '' : ';') + blank(src.slice(v.start, v.declarations[0].start)));
    for (const d of v.declarations) {
      if (d.id.type !== 'Identifier') { edit(d.start, d.start, '('); edit(d.end, d.end, ')'); }
      else if (!d.init) edit(d.end, d.end, v.kind === 'var' ? '' : ' = void 0');
      else if (m.names.get(d.id.name) !== d.id.name && (d.init.type === 'ArrowFunctionExpression' || /^(Class|Function)Expression$/.test(d.init.type) && !d.init.id))
        { edit(d.init.start, d.init.start, `({${JSON.stringify(d.id.name)}: `); edit(d.init.end, d.init.end, `})[${JSON.stringify(d.id.name)}]`); }
    }
    if (!loop && src[v.end - 1] !== ';') edit(v.end, v.end, ';');
  }
  const functions = [];
  for (const n of m.ast.body) {
    if (n.type === 'ImportDeclaration' || n.type === 'ExportAllDeclaration' || n.type === 'ExportNamedDeclaration' && !n.declaration) { edit(n.start, n.end, ';' + blank(src.slice(n.start, n.end))); continue; }
    const d = /^Export/.test(n.type) ? n.declaration : n;
    if (d !== n && !(d.type === 'FunctionDeclaration')) {
      const keep = blank(src.slice(n.start, d.start));
      if (n.type === 'ExportDefaultDeclaration' && d.type !== 'ClassDeclaration') {
        const anonymous = d.type === 'ArrowFunctionExpression' || /^(Class|Function)Expression$/.test(d.type) && !d.id;
        edit(n.start, d.start, ';' + m.names.get('*default') + ' = ' + keep + (anonymous ? '({default: ' : '('));
        edit(d.end, n.end, (anonymous ? '}).default' : ')') + ';' + blank(src.slice(d.end, n.end)));
      } else edit(n.start, d.start, ';' + keep);
    }
    if (d.type === 'ClassDeclaration') {
      edit(d.start, d.start, ';' + m.names.get(d.id ? d.id.name : '*default') + ' = ' + (d.id ? '' : '({default: '));
      edit(d.end, d.end, (d.id ? '' : '}).default') + ';');
    }
    if (d.type === 'FunctionDeclaration') {
      if (!d.id) { const at = src.indexOf('(', d.start); edit(at, at, ' ' + m.names.get('*default')); }
      functions.push({start: n.start, end: n.end, from: d.start, to: d.end, name: d.id?.name ?? 'default', final: m.names.get(d.id ? d.id.name : '*default')});
    }
  }
  edits.sort((a, b) => a.start - b.start || a.end - b.end);
  const render = (start, end, skip = []) => {
    let text = '', at = start;
    for (const e of [...edits.filter(e => e.start >= start && e.end <= end && !skip.some(f => e.start >= f.start && e.end <= f.end)), ...skip.map(f => ({start: f.start, end: f.end, text: ';' + blank(src.slice(f.start, f.end))}))].sort((a, b) => a.start - b.start || a.end - b.end)) {
      if (e.start < at) continue; // inside a replaced member expression
      text += src.slice(at, e.start) + e.text; at = e.end;
    }
    return text + src.slice(at, end);
  };
  for (const f of functions) {
    put(render(f.from, f.to), m, lineAt(m, f.from));
    if (f.final !== f.name) put(`Object.defineProperty(${f.final}, 'name', {value: ${JSON.stringify(f.name)}, configurable: true});`);
  }
  put(`__bundle.add(${m.index}, ${JSON.stringify(rel(m.url))}, [${m.deps.map(d => d.index)}], ${isAsync(m)}, ${m.async ? 'async ' : ''}function () {`);
  put(render(0, src.length, functions), m, 1);
  put('});');
}
// `for (var ...` keeps its own punctuation.
for (const m of list) if (m.ast) (function walk(n) {
  if (n.type === 'ForStatement' && n.init?.type === 'VariableDeclaration') n.init.loop = 'for';
  if ((n.type === 'ForInStatement' || n.type === 'ForOfStatement') && n.left.type === 'VariableDeclaration') n.left.loop = 'in';
  for (const c of children(n)) walk(c);
})(m.ast);

put('// Made by Engine.Js bundle.mjs from the game\'s modules. Do not edit.');
put('(function () { "use strict"; const __bundle = globalThis.__bundle, __import = __bundle.import;');
const nameLine = out.length; put('');
for (const m of order) {
  if (!reached.has(m)) continue;
  if (m.json !== undefined) { put(`__bundle.add(${m.index}, ${JSON.stringify(rel(m.url))}, [], false, function () { ${m.names.get('default')} = ${m.json}; });`); }
  else emit(m);
}
for (const u of roots) namespace(modules.get(u));
if (opt.html) for (const m of list) if (/node_modules\/three\/build\/three\.module\.js$/.test(m.url)) namespace(m); // game.js logs its revision
for (const [m, name] of namespaces) {
  const parts = [...exportNames(m)].sort().map(n => { const b = exported(m, n); return b && `${JSON.stringify(n)}: () => ${b.ns ? namespace(b.ns) : b.m.names.get(b.local)}`; }).filter(Boolean);
  put(`${name} = __bundle.namespace(${m.index}, {${parts.join(', ')}});`);
}
const functionNames = new Set(list.flatMap(m => (m.ast?.body ?? []).map(n => n.declaration ?? n).filter(d => d.type === 'FunctionDeclaration').map(d => m.names.get(d.id ? d.id.name : '*default'))));
const variables = [...list.flatMap(m => [...m.names.values()]), ...namespaces.values()].filter(n => !functionNames.has(n));
out[nameLine] = 'var ' + variables.join(', ') + ';';
put(`__bundle.lines = ${JSON.stringify(lines)};`);
put('})();');
fs.mkdirSync(path.dirname(path.resolve(opt.out)), {recursive: true});
fs.writeFileSync(opt.out, out.join('\n') + '\n');
for (const w of new Set(warnings)) if (inTool) report.push('warning: ' + w); else console.error('warning: ' + w);
report.push(`JS_BUNDLE ${list.length} modules, ${(fs.statSync(opt.out).size / 1048576).toFixed(2)} MB -> ${opt.out}`);
if (inTool) globalThis.__toolOutput = report.join('\n'); else console.log(report.at(-1));
