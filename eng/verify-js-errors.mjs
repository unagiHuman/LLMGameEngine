// Every error code that a three.js game, the engine command or the installer can print has its section in
// eng/binary-sdk/docs/errors.md, and every section is a code that is still in the sources.
//   node eng/verify-js-errors.mjs
import fs from 'node:fs';
import path from 'node:path';
import {fileURLToPath} from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const places = ['src/Engine.Js', 'src/Engine.Js.Game', 'src/Engine.Js.Physics', 'src/Engine.Js.Offload', 'src/Engine.Js.Ecs', 'src/Engine.Js.Ecs.Fast', 'src/Engine.Rendering.WebGL2',
  'eng/mac/core/plugins.ps1', 'tools/packages', 'tools/world', 'tools/compute', 'tools/typescript', 'tools/offload', 'tools/ts2cs', 'tools/parts', 'eng/distribution', 'eng/binary-sdk/android', 'get.ps1',
  ...['js-tool-product', 'dev-js', 'dev-offload', 'publish-js-web', 'view-effect', 'view-languages', 'bake-effect', 'split-world', 'check-parts', 'sdk-path',
    'sdk-components', 'game-modules'].map(n => `eng/binary-sdk/${n}.ps1`)];
// Not errors: results, progress, names of settings and of WebGL's or the engine's own constants.
const not = new Set(`PARTS_OK PARTS_BAD PARTS_TESTED ENGINE_GPU_MARKERS ENGINE_ANDROID ENGINE_ANDROID_DIAGNOSTICS ENGINE_ANDROID_USER_HOME ENGINE_ANDROID_KEY_PASS ENGINE_GPU_LOCK_MODULE ENGINE_BOUNCE ENGINE_HAZE ENGINE_LYING ENGINE_REVEAL ENGINE_LAMPS ENGINE_CLOUDS JS_GAME_PIPELINES SOFT_GROUND SOFT_DEPTH SPH_SYSTEM ERR_TLS JS_AUDIO_PCM ENGINE_JS_AUDIO_PCM ENGINE_JS_CHECK_MOTION ENGINE_SDK_HOME ENGINE_INSTALL_SIMULATE ENGINE_INSTALL_EXIT ENGINE_INSTALL_ ENGINE_PHYSICS
  EFFECT_GPU EFFECT_HINT EFFECT_LOOK EFFECT_PICTURE JS_BUNDLE JS_COMPUTE JS_COMPUTE_GENERATED JS_DEV_CAPTURE JS_DEV_STARTED JS_DEV_STATUS
  JS_DEV_STOPPED JS_GAME JS_GAME_CAPTURE JS_GAME_CAPTURE_SEQUENCE JS_GAME_COLLECT_SCENES JS_GAME_RELOADED JS_GAME_SAVE_TO_FRAME JS_GAME_SELF_TEST JS_GAME_SHADER_CACHE JS_GAME_SHADER_PACKAGE
  SDK_APP_PRIVATE SDK_APP_DEPS JS_TYPES_OK JS_PLUGINS_OK JS_PLUGIN_SAME JS_GAME_STATS JS_OFFLOAD JS_OFFLOAD_CHECK JS_OFFLOAD_CONVERTED JS_OFFLOAD_CONVERTIBLE JS_OFFLOAD_OK JS_OFFLOAD_ON JS_OFFLOAD_REMOVED
  JS_OFFLOAD_SCAN JS_OFFLOAD_VERIFY JS_PACKAGE JS_SPLIT_DONE JS_SPLIT_NOTE JS_WEB_LEFT_OUT JS_WEB_SITE LANGUAGE_CHECK LANGUAGE_DONE LANGUAGE_IS
  LANGUAGE_PICTURE LANGUAGE_RESULT LANGUAGE_TABLE`.split(/\s+/));
const found = new Map();
const families = /^(ECS_BRIDGE|TS2CS)_/, add = (code, file) => { if (!not.has(code) && !families.test(code) && !found.has(code)) found.set(code, path.relative(root, file)); };
const read = file => {
  for (const line of fs.readFileSync(file, 'utf8').split('\n')) {
    if ((file.endsWith('.ps1') ? /^\s*#/ : /^\s*(\/\/|\*)/).test(line)) continue;
    for (const [code] of line.matchAll(/(?<![A-Z0-9_.])(?:JS|ENGINE|EFFECT|LANGUAGE|ROOM|SAVE|WEBGL2|SOFT|SDK)(?:_[A-Z0-9]+)+(?![A-Za-z0-9_])/g))
      if (!not.has(code) && !found.has(code)) found.set(code, path.relative(root, file));
    // Whatever its first word: fail('CLOTH_PIN', ...), `OCEAN_X: ...`. What cannon-es.js hands to unsupported() gets its family's name.
    if (/\.m?js$/.test(file)) for (const [, code] of line.matchAll(/(?:\bfail\(|\bcode: ?|\bno\(|\btell\(|\? |: |, |\|\| )['"`]([A-Z][A-Z0-9]*(?:_[A-Z0-9]+)+)(?=['"`]\s*,\s*['"`$h]|: )/g))
      add(code, file);
    for (const [, code] of line.matchAll(/[('"`]([A-Z][A-Z0-9]*(?:_[A-Z0-9]+)+): /g)) add(code, file);
    for (const [, code] of line.matchAll(/\bsay\('([A-Z][A-Z0-9]*(?:_[A-Z0-9]+)+)'/g)) add(code, file);
    for (const [, family] of line.matchAll(/(JS_[A-Z]+_UNSUPPORTED|ECS_BRIDGE|TS2CS)_/g)) add(family, file);
  }
};
const walk = p => {
  if (!fs.existsSync(p)) return;
  if (fs.statSync(p).isFile()) { if (/\.(cs|js|mjs|cjs|ps1)$/.test(p)) read(p); return; }
  for (const n of fs.readdirSync(p)) if (!['bin', 'obj', 'node_modules', 'vendor', 'tests'].includes(n)) walk(path.join(p, n));
};
places.forEach(p => walk(path.join(root, p)));
const text = fs.readFileSync(path.join(root, 'eng/binary-sdk/docs/errors.md'), 'utf8');
const sections = [...text.matchAll(/^### ([A-Z0-9_]+)\n\n[^\n]+\n\n\*\*Fix:\*\* [^\n]+$/gm)].map(m => m[1]);
const heads = [...text.matchAll(/^### (.+)$/gm)].map(m => m[1]);
const bad = [...found].filter(([c]) => !sections.includes(c)).map(([c, f]) => `no section: ${c} (${f})`);
bad.push(...heads.filter(h => !sections.includes(h)).map(h => `not cause and fix: ${h}`), ...heads.filter((h, i) => heads.indexOf(h) !== i).map(h => `twice: ${h}`));
// The shared build scripts (GAME_...) are not walked; what the page says about them must still be there.
const game = ['build-game.ps1', 'check-game.ps1', 'dev-game.ps1'].map(n => fs.readFileSync(path.join(root, 'eng/binary-sdk', n), 'utf8')).join('\n');
bad.push(...sections.filter(s => !found.has(s) && !game.includes(s)).map(s => `no longer in the sources: ${s}`));
if (bad.length) { console.error(bad.join('\n')); console.error(`FAIL: ${bad.length}`); process.exit(1); }
console.log(`error codes: ${sections.length} sections, all codes found PASS`);
