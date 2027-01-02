// The TypeScript of a JS game (src/**/*.ts), run by Engine.Js.Game (JsTypeScript.cs) in the engine's own libnode: no Node.js installation.
//   globalThis.__toolInput: {"game": dir, "source": dir, "target": dir, "files": ["rules.ts"], "types": bool}
//   __toolOutput: {"written": [...], "errors": ["src/rules.ts:3:5 JS_TYPE TS2322: ..."]}
// files: these get the code for enum, namespace and parameter properties in target. types: checks the types of all of them.
import {createRequire} from 'node:module';
import fs from 'node:fs';
import path from 'node:path';
import {erasable} from './erasable.mjs';
import {checkTypes} from './check.mjs';

const {game, source, target, files, types} = JSON.parse(globalThis.__toolInput);
const ts = createRequire(import.meta.url)(['./typescript.js', '../../third_party/typescript-5.7.3/typescript.js'].find(f => fs.existsSync(new URL(f, import.meta.url))));
const out = {written: [], errors: []};
for (const f of files ?? []) {
  const text = fs.readFileSync(path.join(source, f), 'utf8'), code = erasable(ts, f, text);
  if (code !== text) { fs.writeFileSync(path.join(target, f), code); out.written.push(f.replaceAll('\\', '/')); }
}
if (types) out.errors = checkTypes(ts, game);
globalThis.__toolOutput = JSON.stringify(out);
