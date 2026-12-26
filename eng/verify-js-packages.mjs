// node eng/verify-js-packages.mjs [--no-build]   (Node 24 and .tools/dotnet; no GPU, no downloads; about 20 s)
// npm packages in a JS game (tools/packages): small packages made here, one for each way of offering files to a page, go through the tool and then
// 1. through the engine's page loader (scripts.js), 2. as a browser reads them (relative imports of files that are there, and an import map),
// 3. as an iPhone's page file (bundle.mjs) on the page host of tests/JsAppleNetwork. The three must say the same.
import {spawnSync} from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import {fileURLToPath, pathToFileURL} from 'node:url';

const root = path.join(path.dirname(fileURLToPath(import.meta.url)), '..'), at = (...p) => path.join(root, ...p), dotnet = at('.tools/dotnet'), host = at('artifacts/js-apple-network');
const env = {...process.env, DOTNET_ROOT: dotnet, DOTNET_CLI_TELEMETRY_OPTOUT: '1'};
if (!process.argv.includes('--no-build')) {
  const b = spawnSync(path.join(dotnet, 'dotnet'), ['build', at('tests/JsAppleNetwork/JsAppleNetwork.csproj'), '-c', 'Release', '-v', 'q', '-nologo', '-o', host], {env, stdio: 'inherit'});
  if (b.status !== 0) process.exit(1);
}
let failed = 0, count = 0;
const check = (name, ok, seen) => { count++; if (!ok) { failed++; console.log('FAIL ' + name + ': ' + (typeof seen === 'string' ? seen : JSON.stringify(seen))); } else console.log('ok   ' + name); };
const temp = fs.mkdtempSync(path.join(os.tmpdir(), 'js-packages-'));
const write = (base, files) => { for (const [f, text] of Object.entries(files)) { const p = path.join(base, f); fs.mkdirSync(path.dirname(p), {recursive: true}); fs.writeFileSync(p, typeof text === 'string' ? text : JSON.stringify(text)); } };
const tool = (game, product) => { const r = spawnSync(process.execPath, [at('tools/packages/run.mjs'), path.join(game, 'src'), path.join(game, 'node_modules'), path.join(product, 'node_modules')], {encoding: 'utf8'}); return {code: r.status, text: r.stdout + r.stderr}; };

const packages = {
  // "exports": what a page gets, not Node's file; a subpath, a pattern, .mjs, and a dependency of its own in another version.
  'picky/package.json': {name: 'picky', version: '1.0.0', license: 'MIT', type: 'module', exports: {'.': {node: './node.js', browser: './page.mjs', default: './other.js'}, './sub': {import: './sub.js', require: './sub.cjs'}, './parts/*': './parts/*.js', './data.json': './data.json'}, imports: {'#inner': {node: './node.js', default: './inner.js'}}},
  'picky/LICENSE': 'MIT', 'picky/node.js': 'import "node:stream"; export const where = "node";', 'picky/page.mjs': 'import {version} from "dep"; import {inner} from "#inner"; export const where = "page dep " + version + " " + inner; export const later = () => import("./later.js").then(m => m.default);',
  'picky/inner.js': 'export const inner = "inner";', 'picky/other.js': 'export const where = "other";', 'picky/later.js': 'export default "later";', 'picky/sub.js': 'export default "sub";', 'picky/sub.cjs': 'module.exports = "cjs";', 'picky/parts/one.js': 'export const one = 1;', 'picky/data.json': {n: 5}, 'picky/shape.wasm': '\0asm', 'picky/unused.js': 'x',
  'picky/node_modules/dep/package.json': {name: 'dep', version: '2.0.0', main: 'index.js'}, 'picky/node_modules/dep/index.js': 'exports.version = 2;',
  'dep/package.json': {name: 'dep', version: '1.0.0', main: 'index.js'}, 'dep/index.js': 'exports.version = 1;',
  // the "browser" table: a file replaced, a file and a package left out; "module" before "main"; imports without the end of the name.
  'table/package.json': {name: 'table', version: '1.0.0', main: './main.js', module: './es/index.js', browser: {'./es/net.js': './es/net-page.js', './es/disk.js': false, fs: false}}, 'table/main.js': 'module.exports = "main";',
  'table/es/index.js': 'import {net} from "./net"; import disk, {read} from "./disk"; import fs from "fs"; import folder from "./folder"; export default [net, typeof read, Object.keys(disk).length, Object.keys(fs).length, folder, process.env.NODE_ENV, "process.env.NODE_ENV"].join();',
  'table/es/net.js': 'export const net = "node";', 'table/es/net-page.js': 'export const net = "page";', 'table/es/disk.js': 'import "node:fs"; export const read = 1; export default 1;', 'table/es/folder/index.js': 'export default "folder";',
  // CommonJS: a function with properties, a circle, JSON, a guarded Node module, "default" of a converted module, export * of another, the names process and global.
  'old/package.json': {name: 'old', version: '1.0.0', main: 'lib'}, 'old/lib/index.js': '#!/usr/bin/env node\n"use strict"; const a = require("./a"); const data = require("../package.json"); let guarded; try { require("not-there"); } catch { guarded = "guarded"; }\nmodule.exports = function old() { return [a.name, a.b(), data.version, guarded, process.env.NODE_ENV, typeof global.setTimeout].join(); }; module.exports.extra = "extra"; module.exports.picky = require("picky/sub");',
  'old/lib/a.js': 'exports.name = "a"; const b = require("./b"); exports.b = () => b.fromA();', 'old/lib/b.js': 'const a = require("./a"); exports.fromA = () => "b sees " + a.name;',
  'converted/package.json': {name: 'converted', version: '1.0.0', main: 'index.js'}, 'converted/index.js': 'Object.defineProperty(exports, "__esModule", {value: true}); exports.default = "the default"; __exportStar(require("./more"), exports); function __exportStar(m, e) { for (const k in m) if (k !== "default") e[k] = m[k]; }', 'converted/more.js': 'exports.more = "more"; exports.class = 1;',
  '@scope/umd/package.json': {name: '@scope/umd', version: '3.0.0', main: 'umd.js'}, '@scope/umd/umd.js': '(function (g, f) { typeof exports === "object" && typeof module !== "undefined" ? f(exports) : f(g.umd = {}); })(this, function (e) { e.value = 3; });',
};
const page = `import {where, later} from 'picky'; import sub from 'picky/sub'; import {one} from 'picky/parts/one'; import data from 'picky/data.json';
import {version} from 'dep'; import table from 'table'; import old, {extra} from 'old'; import converted, {more} from 'converted'; import * as all from 'converted'; import {value} from '@scope/umd'; import {mine} from './mine.js';
export const said = {where, sub, one, n: data.n, version, table, old: old(), extra, converted, more, all: Object.keys(all).sort().join(), value, mine, later: await later()};
`;
const expected = {where: 'page dep 2 inner', sub: 'sub', one: 1, n: 5, version: 1, table: 'page,undefined,0,0,folder,production,process.env.NODE_ENV', old: 'a,b sees a,1.0.0,guarded,production,function', extra: 'extra', converted: 'the default', more: 'more', all: 'class,default,more', value: 3, mine: 'mine 1', later: 'later'};

try {
  const game = path.join(temp, 'game'), product = path.join(temp, 'product');
  write(path.join(game, 'node_modules'), packages);
  write(path.join(game, 'src'), {'index.html': '<!doctype html><script type="module" src="./index.js"></script>', 'index.js': page + 'globalThis.__say?.(JSON.stringify(said)); globalThis.__result = "PASS"; globalThis.__said = said;\n', 'mine.js': 'import {version} from "dep"; export const mine = "mine " + version;'});
  const first = tool(game, product);
  check('the tool takes the packages', first.code === 0, first.text);
  fs.cpSync(path.join(game, 'src'), path.join(product, 'src'), {recursive: true});
  fs.mkdirSync(path.join(product, 'js/engine/jsc'), {recursive: true});
  for (const f of ['network.js', 'resources.js', 'scripts.js', 'jsc/web.js']) fs.copyFileSync(at('src/Engine.Js/js', f), path.join(product, 'js/engine', f));
  const list = JSON.parse(fs.readFileSync(path.join(product, 'node_modules/packages.json'), 'utf8'));
  check('only what is used is copied, with licences and wasm', ['picky/LICENSE', 'picky/shape.wasm'].every(f => list.files.includes(f)) && !list.files.some(f => /unused|node\.js$|other\.js|main\.js/.test(f)), list.files);
  check('a second time changes nothing', (() => { const before = fs.statSync(path.join(product, 'node_modules/packages.json')).mtimeMs; tool(game, product); return fs.statSync(path.join(product, 'node_modules/packages.json')).mtimeMs === before; })());

  // 1. the engine's page loader
  const engine = path.join(temp, 'engine.mjs');
  fs.writeFileSync(engine, `const {pageScripts} = await import(${JSON.stringify(pathToFileURL(path.join(product, 'js/engine/scripts.js')).href)});
const url = ${JSON.stringify(pathToFileURL(path.join(product, 'src/index.html')).href)};
pageScripts({getElementsByTagName: () => [{getAttribute: n => ({type: 'module', src: './index.js'})[n] ?? null, hasAttribute: n => n === 'type' || n === 'src', textContent: ''}]}, url, 'JS_GAME');
await import(new URL('./index.js', url)); console.log(JSON.stringify(globalThis.__said));`);
  const ran = spawnSync(process.execPath, [engine], {encoding: 'utf8'});
  check('the engine', ran.stdout.trim() === JSON.stringify(expected), ran.stdout + ran.stderr);

  // 2. a browser: every import of every file is a relative path to a file that is there, or a name of the map
  const bad = [];
  for (const f of list.files.filter(f => f.endsWith('.js'))) {
    const file = path.join(product, 'node_modules', f), text = fs.readFileSync(file, 'utf8');
    for (const m of text.matchAll(/(?:\bfrom|\bimport|\bimport\() ?["']([^"'\n]+)["']/g)) if (!/^\.\.?\//.test(m[1]) || !fs.existsSync(path.join(path.dirname(file), m[1]))) bad.push(f + ' ' + m[1]);
  }
  check('a browser finds every file', !bad.length && Object.values(list.imports).every(f => fs.existsSync(path.join(product, f))), bad);

  // 3. an iPhone's page file
  const pack = spawnSync(process.execPath, ['--experimental-import-meta-resolve', at('src/Engine.Js/bundle/bundle.mjs'), '--root', product, '--module', 'src/index.js', '--out', path.join(product, 'page.bundle.js')], {encoding: 'utf8'});
  check('the page file is made', pack.status === 0, pack.stdout + pack.stderr);
  const exe = path.join(host, process.platform === 'win32' ? 'JsAppleNetwork.exe' : 'JsAppleNetwork'), phone = spawnSync(exe, [product, 'src/index.js'], {env, encoding: 'utf8', timeout: 60000});
  check('the page file says the same', phone.stdout.includes(JSON.stringify(expected)), phone.stdout + phone.stderr);

  // What cannot work is said when the game is built.
  const refused = (name, source, files, words) => { const g = path.join(temp, 'bad-' + count); write(path.join(g, 'node_modules'), {'x/package.json': {name: 'x', version: '1.0.0', type: 'module'}, ...files}); write(path.join(g, 'src'), {'index.html': '<script type="module" src="index.js"></script>', 'index.js': source}); const r = tool(g, g + '-out'); check(name, r.code === 1 && words.every(w => r.text.includes(w)), r.text); };
  refused('a package that is not installed', 'import a from "nothing/deep";', {}, ['JS_PACKAGE_MISSING', 'npm install nothing', 'src/index.js']);
  refused('a package that needs Node', 'import "x";', {'x/index.js': 'import {readFileSync} from "fs"; export default readFileSync;'}, ['JS_PACKAGE_NODE_ONLY', "'fs'", 'node_modules/x/index.js']);
  refused('a path the package does not offer', 'import "x/secret.js";', {'x/package.json': {name: 'x', exports: './index.js'}, 'x/index.js': '', 'x/secret.js': ''}, ['JS_PACKAGE_NO_ENTRY']);
  refused('a style sheet', 'import "x/a.css";', {'x/a.css': ''}, ['JS_PACKAGE_NOT_SCRIPT', 'stylesheet']);
} finally { fs.rmSync(temp, {recursive: true, force: true}); }
console.log(failed ? `JS_PACKAGES FAIL ${failed} of ${count}` : `JS_PACKAGES PASS ${count}`);
process.exitCode = failed ? 1 : 0;
