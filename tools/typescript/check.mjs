// Do the types of a game's .ts files hold? The browser's and three.js' own types come from two archives beside this file.
import fs from 'node:fs';
import path from 'node:path';
import {gunzipSync} from 'node:zlib';

const archive = name => {
  const file = [`./${name}`, `../../third_party/typescript-types/${name}`].map(f => new URL(f, import.meta.url)).find(f => fs.existsSync(f));
  const b = gunzipSync(fs.readFileSync(file)), files = new Map();
  for (let at = 0; at + 512 <= b.length && b[at];) {
    const text = (from, size) => b.toString('utf8', at + from, at + from + size).replace(/\0.*$/s, ''), size = parseInt(text(124, 12), 8) || 0;
    if (text(156, 1) !== '5') files.set(((text(345, 155) ? text(345, 155) + '/' : '') + text(0, 100)).replace(/^[^/]+\//, ''), b.toString('utf8', at + 512, at + 512 + size));
    at += 512 + Math.ceil(size / 512) * 512;
  }
  return files;
};
// What the engine gives a page beyond a browser has no types of its own: it is any.
const ENGINE = `declare module 'engine/*';\ndeclare module 'engine/plugins' { export const native: boolean; export function plugin<T extends (...args: any[]) => number | void>(name: string, fn: string, script: T): T; }\ndeclare module 'cannon-es';\ndeclare var EngineXR: any;\n`;

export function checkTypes(ts, game) {
  const src = path.join(game, 'src'), unix = f => f.replaceAll('\\', '/');
  const files = fs.readdirSync(src, {recursive: true}).filter(f => /\.m?ts$/.test(f) && !/node_modules/.test(f)).map(f => unix(path.join(src, f)));
  const inputs = files.filter(f => !f.endsWith('.compute.ts'));
  if (!inputs.length) return [];
  const made = new Map(), put = (dir, list) => { for (const [n, t] of list) made.set(unix(path.join(dir, n)), t); };
  const libs = unix(path.join(game, '.cache/typescript-lib')), engine = unix(path.join(libs, 'engine.d.ts'));
  put(libs, [...archive('typescript-lib-5.9.3.tgz')].map(([n, t]) => [path.basename(n), t])); made.set(engine, ENGINE);
  const own = ['three', '@types/three'].some(n => fs.existsSync(path.join(game, 'node_modules', n, n === 'three' ? 'index.d.ts' : 'package.json')));
  if (!own) put(path.join(game, 'node_modules/@types/three'), archive('types-three-0.174.0.tgz'));
  const folders = new Set(); for (const f of made.keys()) for (let d = path.posix.dirname(f); !folders.has(d) && d.length > 1; d = path.posix.dirname(d)) folders.add(d);
  let wish = {};
  const config = path.join(game, 'tsconfig.json');
  if (fs.existsSync(config)) {
    const r = ts.parseConfigFileTextToJson(config, fs.readFileSync(config, 'utf8'));
    if (r.error) return [`tsconfig.json JS_TYPE TS${r.error.code}: ${ts.flattenDiagnosticMessageText(r.error.messageText, ' ')}`];
    wish = ts.convertCompilerOptionsFromJson(r.config.compilerOptions ?? {}, game).options;
  }
  const options = {strict: true, ...wish, target: ts.ScriptTarget.ESNext, module: ts.ModuleKind.ESNext, moduleResolution: ts.ModuleResolutionKind.Bundler, lib: ['lib.esnext.d.ts', 'lib.dom.d.ts', 'lib.dom.iterable.d.ts', 'lib.dom.asynciterable.d.ts'],
    allowImportingTsExtensions: true, noEmit: true, skipLibCheck: true, allowJs: false, types: [], incremental: false, composite: false};
  const host = ts.createCompilerHost(options), base = {...host};
  host.getDefaultLibLocation = () => libs; host.getDefaultLibFileName = () => libs + '/lib.esnext.d.ts'; host.getCurrentDirectory = () => game;
  host.fileExists = f => made.has(unix(f)) || base.fileExists(f);
  host.readFile = f => made.get(unix(f)) ?? base.readFile(f);
  host.directoryExists = d => folders.has(unix(d).replace(/\/$/, '')) || base.directoryExists(d);
  host.realpath = f => made.has(unix(f)) ? f : base.realpath(f);
  host.getSourceFile = (f, language) => { const t = host.readFile(f); return t === undefined ? undefined : ts.createSourceFile(f, t, language, true); };
  const program = ts.createProgram([...inputs, engine], options, host), mine = new Set(inputs), found = [];
  for (const d of [...program.getGlobalDiagnostics(), ...inputs.flatMap(f => { const s = program.getSourceFile(f); return [...program.getSyntacticDiagnostics(s), ...program.getSemanticDiagnostics(s)]; })]) {
    const text = ts.flattenDiagnosticMessageText(d.messageText, ' ');
    if (d.code === 7016 || d.code === 2307 && /js\/engine\//.test(text)) continue; // a .js file without types
    if (d.file && !mine.has(unix(d.file.fileName))) continue;
    const at = d.file?.getLineAndCharacterOfPosition(d.start);
    found.push(`${d.file ? `${unix(path.relative(game, d.file.fileName))}:${at.line + 1}:${at.character + 1}` : 'src'} JS_TYPE TS${d.code}: ${text.slice(0, 600)}`);
  }
  return found;
}
