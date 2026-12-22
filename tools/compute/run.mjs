// Converts src/**/*.compute.ts of a JS game into <product>/src/**/*.compute.js. Engine.Js.Game runs it (JsCompute.cs) in the
// engine's own libnode, for a build and for a development session: no Node.js installation.
//   globalThis.__toolInput: {"source": dir, "target": dir}   __toolOutput: {"written": [...], "removed": [...], "errors": [...], "kernels": {file: [...]}}
import {createRequire} from 'node:module';
import {createHash} from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import {convert, VERSION, ComputeError} from './convert.mjs';

const {source, target} = JSON.parse(globalThis.__toolInput);
const out = {written: [], removed: [], errors: [], kernels: {}};
const list = (dir, end) => fs.existsSync(dir) ? fs.readdirSync(dir, {recursive: true}).filter(f => f.endsWith(end)).map(f => f.replaceAll('\\', '/')).sort() : [];
const MARK = '// JS_COMPUTE_GENERATED ', first = f => fs.readFileSync(f, 'utf8').split('\n', 1)[0];
const inputs = list(source, '.compute.ts');
let ts; // loaded only when a file changed
for (const f of inputs) {
  const js = f.slice(0, -3) + '.js', to = path.join(target, js);
  if (fs.existsSync(path.join(source, js))) { out.errors.push(`src/${js}: JS_COMPUTE_OUTPUT_EXISTS: the build makes this file from ${path.basename(f)}. Delete or rename it.`); continue; }
  const text = fs.readFileSync(path.join(source, f), 'utf8');
  const mark = `${MARK}from ${path.basename(f)}, do not edit. ${createHash('sha256').update(VERSION + '\n' + text).digest('hex')}`;
  if (fs.existsSync(to) && first(to) === mark) continue;
  try {
    ts ??= createRequire(import.meta.url)('./typescript.js');
    const r = convert(ts, 'src/' + f, text);
    fs.mkdirSync(path.dirname(to), {recursive: true});
    fs.writeFileSync(to, mark + '\n' + r.code);
    out.written.push(js); out.kernels[js] = r.kernels;
  } catch (e) {
    if (!(e instanceof ComputeError)) throw e;
    out.errors.push(e.message);
  }
}
// a generated file whose source is gone
for (const js of list(target, '.compute.js')) {
  if (inputs.includes(js.slice(0, -3) + '.ts') || fs.existsSync(path.join(source, js)) || !first(path.join(target, js)).startsWith(MARK)) continue;
  fs.rmSync(path.join(target, js)); out.removed.push(js);
}
globalThis.__toolOutput = JSON.stringify(out);
