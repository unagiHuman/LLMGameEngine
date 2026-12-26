// The npm packages a JS game imports, into its product (trace.mjs). Started in one of two ways:
//   Engine.Js.Game (JsPackages.cs), in the engine's own libnode, for a build and a development session (no Node.js installation):
//     globalThis.__toolInput: {"source": dir, "modules": dir, "target": dir}   __toolOutput: {"packages", "files", "changed", "errors", "warnings"}
//   node run.mjs <the game's src> <its node_modules> <the product's node_modules>      for the page file of an iPhone (eng/ios)
import {createRequire} from 'node:module';
import fs from 'node:fs';
import path from 'node:path';
import {preparePackages} from './trace.mjs';

const typescript = ['../compute/typescript.js', '../../third_party/typescript-5.7.3/typescript.js'].map(f => path.join(import.meta.dirname, f)).find(f => fs.existsSync(f));
const ts = createRequire(import.meta.url)(typescript);
if (globalThis.__toolInput) globalThis.__toolOutput = JSON.stringify(preparePackages(ts, {...JSON.parse(globalThis.__toolInput), engine: true}));
else {
  const [source, modules, target] = process.argv.slice(2), r = preparePackages(ts, {source, modules, target});
  for (const p of r.packages) console.log(`JS_PACKAGE ${p.name} ${p.version} (${p.license || 'no license named'})`);
  for (const w of r.warnings) console.log('warning ' + w);
  for (const e of r.errors) console.error(e);
  process.exitCode = r.errors.length ? 1 : 0;
}
