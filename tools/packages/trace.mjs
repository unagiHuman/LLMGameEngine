// The npm packages of a JS game, made ready for a page. From the game's pages and scripts it follows every import into node_modules, picks
// the files a browser's bundler picks ("browser", "import", "module", "default" of a package's "exports"; its "browser" and "module" fields)
// and writes them into the product: ES modules whose own imports are relative paths, CommonJS files wrapped as ES modules. The names the
// game's scripts use are in node_modules/packages.json: the engine (scripts.js), a browser build (its import map) and the iPhone's page file
// (bundle.mjs) all read that one list, so the three run the same files.
//   preparePackages(ts, {source, modules, target, engine}) -> {packages, files, changed, errors, warnings}
//     source: the game's src, modules: its node_modules (both only read), target: the product's node_modules
//     engine: the product also runs on the engine on a PC, which has Node's own modules: a package that needs them is a warning, and an
//     entry of "blocked" that stops a browser build.
// three.js and 'engine/...' are not packages here: the product, the browser build and the bundler place them.
import fs from 'node:fs';
import path from 'node:path';

export const LIST = 'packages.json';
const PAGE = ['browser', 'import', 'module', 'default'], REQUIRE = ['browser', 'require', 'module', 'default'];
const NODE = /^(node:.+|(assert|async_hooks|buffer|child_process|cluster|console|constants|crypto|dgram|diagnostics_channel|dns|events|fs|http|http2|https|inspector|module|net|os|path|perf_hooks|process|punycode|querystring|readline|repl|stream|string_decoder|timers|tls|tty|url|util|v8|vm|worker_threads|zlib)(\/.+)?)$/;
const engineName = s => /^(three|engine)(\/|$)/.test(s), relative = s => /^\.{1,2}(\/|$)/.test(s), script = f => /\.[cm]?js$/.test(f);
const slash = p => p.replaceAll('\\', '/');
const isFile = p => { try { return fs.statSync(p).isFile(); } catch { return false; } };
const text = f => fs.readFileSync(f, 'utf8').replace(/^\uFEFF/, ''), json = f => JSON.parse(text(f));
const asFile = p => [p, p + '.js', p + '.mjs', p + '.cjs', p + '.json', p + '/index.js', p + '/index.mjs', p + '/index.cjs'].find(isFile) ?? null;

export function preparePackages(ts, {source, modules, target, engine = false}) {
  source = path.resolve(source); modules = path.resolve(modules); target = path.resolve(target);
  const errors = [], warnings = [], blocked = [];
  const inside = f => f.startsWith(modules + path.sep), inModules = f => slash(path.relative(modules, f));
  const say = f => inside(f) ? 'node_modules/' + inModules(f) : 'src/' + slash(path.relative(source, f));

  // ---- packages ----
  const packages = new Map(); // folder -> {dir, json, name, browser}
  function packageAt(dir) {
    if (!packages.has(dir)) {
      const j = json(path.join(dir, 'package.json'));
      packages.set(dir, {dir, json: j, name: j.name ?? inModules(dir), browser: j.browser && typeof j.browser === 'object' ? j.browser : null});
    }
    return packages.get(dir);
  }
  function packageOf(f) {
    const parts = inModules(f).split('/'), at = parts.lastIndexOf('node_modules') + 1;
    return packageAt(path.join(modules, ...parts.slice(0, at + (parts[at].startsWith('@') ? 2 : 1))));
  }
  // The nearest package.json decides whether a .js file is a module (some packages carry one for each of their formats).
  function typeOf(f) {
    for (let d = path.dirname(f); inside(d); d = path.dirname(d)) { const p = path.join(d, 'package.json'); if (isFile(p)) return json(p).type ?? 'commonjs'; }
    return 'commonjs';
  }
  function pick(entry, conditions) {
    if (typeof entry === 'string') return entry;
    for (const [k, v] of Array.isArray(entry) ? entry.map(v => ['default', v]) : Object.entries(entry ?? {}))
      if (conditions.includes(k)) { const r = pick(v, conditions); if (r) return r; }
    return null;
  }
  function entry(table, key, conditions) { // a package's "exports" or "imports", with its patterns
    if (key in table && !key.includes('*')) return pick(table[key], conditions);
    let best = null;
    for (const k of Object.keys(table)) {
      const star = k.indexOf('*'), before = star < 0 ? k : k.slice(0, star), after = star < 0 ? '' : k.slice(star + 1);
      if (star < 0 && !k.endsWith('/') || !key.startsWith(before) || !key.endsWith(after) || key.length < before.length + after.length) continue;
      if (!best || before.length > best.before.length) best = {k, star, before, rest: key.slice(before.length, key.length - after.length)};
    }
    const r = best && pick(table[best.k], conditions);
    return r ? best.star < 0 ? r + best.rest : r.replaceAll('*', best.rest) : null;
  }
  // Where a specifier leads: {file}, {empty} (the package's "browser" table leaves it out), {missing} or {hidden} (not offered to a page).
  function replaced(file) {
    const p = file && inside(file) ? packageOf(file) : null;
    for (const [k, v] of Object.entries(p?.browser ?? {}))
      if (relative(k) && asFile(path.join(p.dir, k)) === file) return v === false ? {empty: true} : {file: asFile(path.join(p.dir, v))};
    return file ? {file} : {hidden: true};
  }
  function bare(name, from, conditions) {
    if (name.startsWith('#')) {
      const p = inside(from) ? packageOf(from) : null, r = p && entry(p.json.imports ?? {}, name, conditions);
      return !r ? {missing: true} : relative(r) ? replaced(asFile(path.join(p.dir, r))) : bare(r, from, conditions);
    }
    const m = /^(@[^/]+\/[^/]+|[^/@][^/]*)(\/.*)?$/.exec(name);
    if (!m) return {missing: true};
    for (let d = inside(from) ? path.dirname(from) : path.dirname(modules); ; d = path.dirname(d)) {
      const at = path.join(d, 'node_modules', m[1]);
      if (path.basename(d) !== 'node_modules' && isFile(path.join(at, 'package.json'))) {
        const {json: j} = packageAt(at), x = j.exports;
        let r;
        if (x !== undefined && x !== null) r = entry(typeof x === 'object' && Object.keys(x)[0]?.startsWith('.') ? x : {'.': x}, '.' + (m[2] ?? ''), conditions);
        else if (m[2]) r = '.' + m[2];
        else r = typeof j.browser === 'string' ? j.browser : (conditions === PAGE ? j.module ?? j.main : j.main ?? j.module) ?? 'index.js';
        return r ? replaced(asFile(path.join(at, r))) : {hidden: true};
      }
      if (d === path.dirname(modules)) return {missing: true};
    }
  }
  function resolve(name, from, conditions) {
    if (relative(name)) { const f = asFile(path.resolve(path.dirname(from), name.replace(/[?#].*$/, ''))); return f ? replaced(f) : {missing: true}; }
    const table = inside(from) ? packageOf(from).browser : null;
    if (table && name in table) return table[name] === false ? {empty: true} : relative(table[name]) ? replaced(asFile(path.join(packageOf(from).dir, table[name]))) : bare(table[name], from, conditions);
    return bare(name, from, conditions);
  }

  // ---- reading a file ----
  // uses: {name, at: [start, end] of the text naming it, wants: exported names (or '*'), require, dynamic, worker, raw (JSON as JSON)}
  const files = new Map();
  function read(f, given) {
    let r = files.get(f);
    if (r) return r;
    files.set(f, r = {file: f, kind: 'module', uses: [], wants: new Set(), exports: new Set(), again: [], env: [], raw: false});
    if (f.endsWith('.json')) { r.kind = 'json'; return r; }
    r.text = (given ?? text(f)).replace(/^#!.*/, '');
    const S = ts.SyntaxKind, t = ts.createSourceFile(f, r.text, ts.ScriptTarget.Latest, false, /\.m?ts$/.test(f) ? ts.ScriptKind.TS : ts.ScriptKind.JS);
    const id = n => n?.kind === S.Identifier ? n.text : null, literal = n => n?.kind === S.StringLiteral || n?.kind === S.NoSubstitutionTemplateLiteral ? n.text : null;
    const use = (n, wants, more) => { if (literal(n) !== null) r.uses.push({name: n.text, at: [n.getStart(t), n.end], wants, ...more}); };
    const names = list => list.filter(s => !s.isTypeOnly).map(s => (s.propertyName ?? s.name).text);
    const asJson = n => ({raw: (n.attributes ?? n.assertClause)?.elements.some(a => literal(a.value) === 'json') ?? false});
    const isExports = n => id(n) === 'exports' || n?.kind === S.PropertyAccessExpression && id(n.expression) === 'module' && n.name.text === 'exports';
    const required = n => n?.kind === S.CallExpression && id(n.expression) === 'require' && n.arguments.length === 1 ? literal(n.arguments[0]) : null;
    const isEnv = n => n.kind === S.PropertyAccessExpression && n.name.text === 'NODE_ENV' && n.expression.kind === S.PropertyAccessExpression && n.expression.name.text === 'env' && id(n.expression.expression) === 'process';
    let module = false;
    for (const s of t.statements) {
      if (s.kind === S.ImportDeclaration) {
        module = true;
        const c = s.importClause, b = c?.namedBindings;
        if (!c?.isTypeOnly) use(s.moduleSpecifier, [...c?.name ? ['default'] : [], ...b ? b.elements ? names(b.elements) : ['*'] : []], asJson(s));
      } else if (s.kind === S.ExportDeclaration) {
        module = true;
        if (s.moduleSpecifier && !s.isTypeOnly) use(s.moduleSpecifier, s.exportClause?.elements ? names(s.exportClause.elements) : ['*'], asJson(s));
      } else if (s.kind === S.ExportAssignment || s.modifiers?.some(m => m.kind === S.ExportKeyword)) module = true;
    }
    (function walk(n) {
      if (n.kind === S.CallExpression) {
        const a = n.arguments;
        if (n.expression.kind === S.ImportKeyword) use(a[0], ['*'], {dynamic: true, raw: /\bjson\b/.test(a[1]?.getText(t) ?? '')});
        else if (required(n) !== null) use(a[0], [], {require: true});
        else if (n.expression.name?.text === 'defineProperty' && isExports(a[0]) && literal(a[1])) r.exports.add(a[1].text);
        else if (/^(__exportStar|__export|_export_star)$/.test(id(n.expression) ?? n.expression.name?.text ?? '') && required(a[0])) r.again.push(required(a[0]));
      } else if (n.kind === S.MetaProperty && n.keywordToken === S.ImportKeyword) module = true;
      else if (isEnv(n)) r.env.push([n.getStart(t), n.end]);
      else if (n.kind === S.NewExpression && id(n.expression) === 'URL' && n.arguments?.length === 2 && script(literal(n.arguments[0]) ?? '')
        && n.arguments[1].expression?.kind === S.MetaProperty) use(n.arguments[0], ['*'], {dynamic: true, worker: true});
      else if (n.kind === S.BinaryExpression && n.operatorToken.kind === S.EqualsToken) {
        if (n.left.kind === S.PropertyAccessExpression && isExports(n.left.expression)) r.exports.add(n.left.name.text);
        else if (isExports(n.left)) {
          if (required(n.right)) r.again.push(required(n.right));
          for (const p of n.right.kind === S.ObjectLiteralExpression ? n.right.properties : []) { const k = id(p.name) ?? literal(p.name); if (k) r.exports.add(k); }
        }
      }
      ts.forEachChild(n, walk);
    })(t);
    // A file that imports or exports is a module whatever its package says ("module" fields point at such files).
    if (!module && inside(f) && !f.endsWith('.mjs') && (f.endsWith('.cjs') || typeOf(f) !== 'module')) r.kind = 'commonjs';
    else r.uses = r.uses.filter(u => !u.require);
    return r;
  }

  // ---- the pages ----
  const todo = [], seen = new Set(), visit = f => { if (!seen.has(f)) { seen.add(f); todo.push(f); } };
  const pageKeys = []; // what a page's own import map says stays as it is
  for (const page of fs.readdirSync(source, {recursive: true}).filter(f => /\.html?$/i.test(f)).map(f => path.join(source, f))) {
    const aim = p => { if (/^[a-z][a-z+.-]*:|^\/\//i.test(p)) return; const f = path.resolve(path.dirname(page), p.replace(/[?#].*$/, '')); if (isFile(f) && /\.([cm]?js|m?ts)$/.test(f) && !(inside(f) && engineName(inModules(f)))) { read(f).wants.add('*'); visit(f); } };
    let inline = 0;
    for (const m of text(page).replace(/<!--[\s\S]*?-->/g, '').matchAll(/<script\b((?:"[^"]*"|'[^']*'|[^>"'])*)>([\s\S]*?)<\/script/gi)) {
      const attribute = n => { const a = new RegExp(`(?:^|\\s)${n}\\s*=\\s*(?:"([^"]*)"|'([^']*)'|([^\\s>]+))`, 'i').exec(m[1]); return a && (a[1] ?? a[2] ?? a[3]); };
      const type = attribute('type')?.trim().toLowerCase(), src = attribute('src');
      if (type === 'importmap') {
        let map; try { map = JSON.parse(m[2]); } catch { continue; } // the page's loader names the mistake
        pageKeys.push(...Object.keys(map.imports ?? {}));
        for (const table of [map.imports ?? {}, ...Object.values(map.scopes ?? {})]) for (const v of Object.values(table)) if (typeof v === 'string') aim(v);
      } else if (type === 'module') { if (src !== null && src !== undefined) aim(src); else { const f = `${page}#${inline++}`; read(f, m[2]); visit(f); } }
    }
  }

  // ---- following the imports ----
  const imports = {}, add = (list, line) => { if (!list.includes(line)) list.push(line); };
  function problem(u, from, line, nodeOnly) {
    line += ` (${say(from)})`;
    if (u.require || u.dynamic) add(warnings, line); // it may never run
    else if (u.name === 'cannon-es') { add(warnings, line + '; the engine brings its own on a PC'); add(blocked, line); }
    else if (nodeOnly && engine) { add(warnings, line); add(blocked, line); }
    else add(errors, line);
  }
  const inWorker = new Set();
  while (todo.length) {
    const f = todo.pop(), r = read(f), page = !inside(f);
    for (const u of r.uses) {
      const s = u.name;
      if (/^(https?|data|blob|file):/.test(s) || s.startsWith('/')) continue;
      if (page && inWorker.has(f) && !relative(s)) add(warnings, `JS_PACKAGE_WORKER: '${s}' in a worker works on the engine only: a browser's worker has no import map; import a relative path there (${say(f)})`);
      if (engineName(s) || page && pageKeys.some(k => k === s || k.endsWith('/') && s.startsWith(k))) continue;
      const at = u.worker && !relative(s) ? './' + s : s, t = resolve(at, f, u.require ? REQUIRE : PAGE);
      if (page && relative(at) && !(t.file && inside(t.file)) && !inside(path.resolve(path.dirname(f), at))) { // the game's own file; its loader names a missing one
        if (t.file && /\.([cm]?js|m?ts)$/.test(t.file)) { if (u.worker || inWorker.has(f)) inWorker.add(t.file); visit(t.file); }
        continue;
      }
      if (t.missing && NODE.test(s)) { problem(u, f, `JS_PACKAGE_NODE_ONLY: '${s}' is a part of Node.js, which browsers and iPhones do not have`, true); continue; }
      if (t.missing) { problem(u, f, `JS_PACKAGE_MISSING: '${s}' is not in node_modules` + (relative(s) ? '' : `; run: npm install ${/^(@[^/]+\/)?[^/]+/.exec(s)[0]}`)); continue; }
      if (t.hidden || t.file === null) { problem(u, f, `JS_PACKAGE_NO_ENTRY: '${s}': its package.json names no file for a page`); continue; }
      if (t.file && !script(t.file) && !t.file.endsWith('.json')) { problem(u, f, `JS_PACKAGE_NOT_SCRIPT: '${s}' is ${path.basename(t.file)}; a page imports JavaScript and JSON` + (t.file.endsWith('.css') ? ' (a style sheet: <link rel="stylesheet">)' : '')); continue; }
      Object.assign(u, t);
      if (!t.file || engineName(inModules(t.file))) continue;
      const to = read(t.file);
      if (u.raw) to.raw = true; else if (!u.require) { to.asModule = true; for (const w of u.wants) to.wants.add(w); }
      visit(t.file);
    }
  }

  // ---- the product's files ----
  const out = new Map(), used = new Set(), link = (from, to) => { const p = slash(path.relative(path.dirname(from), to)); return JSON.stringify(relative(p) ? p : './' + p); };
  // .mjs and .cjs get .js at the end: some web servers do not know them as scripts.
  const landed = f => f.endsWith('.js') ? f : f + '.js', body = f => landed(f).replace(/\.js$/, '.require.js');
  const put = (f, content) => out.set(inModules(f), content), word = n => /^[A-Za-z_$][\w$]*$/.test(n) && n !== 'default' && n !== '__esModule';
  const exportList = l => `${l.map(([, value], i) => `const $${i} = ${value};`).join(' ')}\nexport {${l.map(([n], i) => `$${i} as ${n}`).join(', ')}};\n`;
  const known = (f, done = new Set()) => { // the names a CommonJS file exports, as far as its text shows them
    const r = files.get(f), l = new Set(r?.exports);
    if (r && !done.has(f)) { done.add(f); for (const a of r.again) { const u = r.uses.find(u => u.name === a && u.file); if (u) for (const n of known(u.file, done)) l.add(n); } }
    return l;
  };
  let empties = 0;
  const empty = wants => { const f = path.join(modules, `engine-empty/${empties++}.js`); put(f, 'export default {};\n' + exportList([...new Set(wants)].filter(word).map(n => [n, 'undefined']))); return f; };
  function edited(r, more = []) {
    let s = r.text;
    for (const [[start, end], by] of [...r.env.map(at => [at, '"production"']), ...more].sort((a, b) => b[0][0] - a[0][0])) s = s.slice(0, start) + by + s.slice(end);
    return s;
  }
  const own = f => engineName(inModules(f));
  for (const f of [...seen].sort()) {
    const r = files.get(f);
    if (!inside(f)) {
      for (const u of r.uses) if (u.file || u.empty) {
        const key = relative(u.name) ? './node_modules/' + inModules(path.resolve(path.dirname(f), u.name)) : u.name, to = './node_modules/' + inModules(u.empty ? empty(u.wants) : u.raw ? u.file : landed(u.file));
        if (key !== to) imports[key] = to;
      }
      continue;
    }
    used.add(packageOf(f));
    if (r.kind === 'module') {
      put(landed(f), edited(r, r.uses.filter(u => u.empty || u.file && !own(u.file)).map(u => [u.at, link(f, u.empty ? empty(u.wants) : u.raw ? u.file : landed(u.file))])));
      continue;
    }
    if (r.kind === 'json') {
      if (r.raw) put(f, text(f));
      put(body(f), `const value = ${JSON.stringify(json(f))};\nexport function __require() { return value; }\n`);
    } else {
      const head = [], table = [];
      for (const [i, u] of [...new Map(r.uses.filter(u => u.require).map(u => [u.name, u])).values()].entries()) {
        const key = JSON.stringify(u.name);
        if (u.empty) table.push(`${key}: () => ({})`);
        else if (engineName(u.name)) { head.push(`import * as $${i} from ${key};`); table.push(`${key}: () => $${i}`); }
        else if (u.file && files.get(u.file).kind === 'module') { head.push(`import * as $${i} from ${link(f, landed(u.file))};`); table.push(`${key}: () => $${i}`); }
        else if (u.file) { head.push(`import {__require as $${i}} from ${link(f, body(u.file))};`); table.push(`${key}: () => $${i}()`); }
      }
      // A name that is not there throws when it is asked for (packages try and catch); on a PC Node's own modules answer.
      put(body(f), `${head.join(' ')} var $module; const global = globalThis, process = {env: {NODE_ENV: "production"}, browser: true, versions: {}, argv: []};
export function __require() { if (!$module) { $module = {exports: {}}; $run.call($module.exports, $module, $module.exports, $need); } return $module.exports; }
function $need(name) { const f = ({${table.join(', ')}})[name]; if (f) return f(); const own = globalThis.process?.getBuiltinModule?.(name); if (own) return own; throw Error("JS_PACKAGE_REQUIRE: '" + name + "' in ${say(f)} is not there for a page"); }
function $run(module, exports, require) {
${edited(r, r.uses.filter(u => u.dynamic && u.file && !own(u.file)).map(u => [u.at, link(f, landed(u.file))]))}
}
`);
    }
    if (!r.asModule && !r.wants.size) continue;
    const names = [...new Set([...r.wants, ...r.wants.has('*') && r.kind === 'commonjs' ? known(f) : []])].filter(word);
    put(landed(f), `import {__require} from ${link(f, body(f))};\nconst all = __require();\nexport default ${r.kind === 'json' ? 'all' : "all?.__esModule && 'default' in all ? all.default : all"};\n${exportList(names.map(n => [n, `all[${JSON.stringify(n)}]`]))}`);
  }
  // Beside the scripts: what a package may read (wasm, images, fonts, sounds) and its licence.
  (function () {
    const copy = dir => {
      for (const e of fs.readdirSync(dir, {withFileTypes: true})) {
        const f = path.join(dir, e.name);
        if (e.isDirectory()) { if (!/^(node_modules|\..*|tests?|__tests__|docs?|examples?|demos?|src|source|coverage|benchmarks?)$/i.test(e.name)) copy(f); }
        else if (/^(licen[cs]e|copying|notice)/i.test(e.name) || /\.(wasm|bin|data|png|jpe?g|webp|avif|gif|svg|ktx2|basis|hdr|exr|glb|gltf|drc|ttf|otf|woff2?|css|mp3|ogg|wav|m4a|aac|mp4|webm)$/i.test(e.name)) out.set(inModules(f), fs.readFileSync(f));
      }
    };
    for (const p of used) copy(p.dir);
  })();

  const packed = [...used].map(p => ({name: p.name, version: p.json.version ?? '', license: typeof p.json.license === 'string' ? p.json.license : p.json.license?.type ?? ''})).sort((a, b) => a.name < b.name ? -1 : 1);
  let changed = 0;
  if (!errors.length) {
    const listed = path.join(target, LIST), before = isFile(listed) ? json(listed).files : [], list = [...out.keys()].sort();
    const write = (f, content) => { const b = Buffer.from(content); if (isFile(f) && fs.readFileSync(f).equals(b)) return; fs.mkdirSync(path.dirname(f), {recursive: true}); fs.writeFileSync(f, b); changed++; };
    for (const f of list) write(path.join(target, f), out.get(f));
    for (const f of before) if (!out.has(f)) { fs.rmSync(path.join(target, f), {force: true}); changed++; }
    if (list.length || blocked.length || before.length) write(listed, JSON.stringify({imports, packages: packed, blocked, warnings, files: list}, null, 1) + '\n');
  }
  return {packages: packed, files: out.size, changed, errors, warnings};
}
