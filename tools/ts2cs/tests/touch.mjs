// Plays the same fingers (touch/steps.json) on the game of cases/touch twice: as TypeScript with three.js on the js-three page
// (page.js, ui.js), and as the converted C# on Engine.Three. Every event the game sees and the camera must be the same.
// node tests/touch.mjs --typescript <dir> --three <three.js package> [--dotnet dotnet]   (needs a Release build of src/Engine.Rendering)
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { createRequire } from 'node:module';
import { fileURLToPath, pathToFileURL } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url)), root = path.join(here, '..', '..', '..');
const opt = n => { const i = process.argv.indexOf('--' + n); return i >= 0 ? process.argv[i + 1] : undefined; };
const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'ts2cs-touch-')), game = path.join(here, 'cases', 'touch');
const ts = createRequire(import.meta.url)(path.resolve(opt('typescript'))), three = path.resolve(opt('three'));
const url = f => JSON.stringify(pathToFileURL(f).href);
for (const f of fs.readdirSync(path.join(root, 'src/Engine.Js/js'))) if (f.endsWith('.js')) fs.copyFileSync(path.join(root, 'src/Engine.Js/js', f), path.join(tmp, f));
for (const f of ['ui.js', 'grid.js', 'svg.js', 'clip.js', 'table.js', 'animate.js', 'edit.js', 'scroll.js', 'linebreak.js']) fs.copyFileSync(path.join(root, 'src/Engine.Js.Game/js', f), path.join(tmp, f));
fs.writeFileSync(path.join(tmp, 'package.json'), '{"type":"module"}');
// three.js without a GPU: only the renderer's canvas is used.
fs.writeFileSync(path.join(tmp, 'three.js'), `export * from ${url(path.join(three, 'build/three.module.js'))};
export class WebGLRenderer { domElement = document.createElement('canvas'); setSize(w, h) { const c = this.domElement; c.width = w; c.height = h; c.style.width = w + 'px'; c.style.height = h + 'px'; } setAnimationLoop() {} render() {} }\n`);
fs.writeFileSync(path.join(tmp, 'orbit.js'), fs.readFileSync(path.join(three, 'examples/jsm/controls/OrbitControls.js'), 'utf8').replace(/from 'three'/, "from './three.js'"));
fs.writeFileSync(path.join(tmp, 'game.js'), ts.transpileModule(fs.readFileSync(path.join(game, 'src/index.ts'), 'utf8'), { compilerOptions: { target: 'es2022', module: 'es2022' } }).outputText
  .replace(/'three\/addons[^']*'/, "'./orbit.js'").replace(/'three'/, "'./three.js'"));
fs.writeFileSync(path.join(tmp, 'one.mjs'), `import fs from 'node:fs';
import {page} from './page.js';
import {installUi} from './ui.js';
const measure = (t, px, w) => [...t].reduce((a, c) => a + (c === ' ' ? .25 : .5), 0) * px * (w >= 600 ? 1.125 : 1) + ',' + Math.round(px * 1.25);
const p = page({html: fs.readFileSync(process.argv[2], 'utf8'), url: 'file:///C:/t/index.html', width: 1280, height: 720, devicePixelRatio: 1});
delete globalThis.matchMedia;
const ui = installUi({document, win: globalThis, measure, Element: HTMLElement, Input: HTMLInputElement, Select: HTMLSelectElement});
p.setUi(ui);
const g = await import('./game.js');
const fingers = [], out = [];
const send = (kind, f, x, y) => { // as JsWebGl2Host.Touch
  if (kind === 'down') { if (!fingers.includes(f)) fingers.push(f); if (fingers.length === 1) send.primary = f; } else if (!fingers.includes(f)) return;
  const ends = kind === 'up' || kind === 'cancel';
  if (ends) fingers.splice(fingers.indexOf(f), 1);
  p.dispatch('pointer' + kind, 'canvas', JSON.stringify({clientX: x, clientY: y, button: kind === 'move' ? -1 : 0, buttons: ends ? 0 : 1, pointerId: f + 2, pointerType: 'touch', isPrimary: f === send.primary}));
  if (ends && f === send.primary) send.primary = -1;
};
for (const [kind, f, x, y] of JSON.parse(fs.readFileSync(process.argv[3], 'utf8'))) {
  ui.frame(true);
  g.camera.updateMatrixWorld(); // as drawing a frame does
  const before = g.log.length;
  if (kind === 'blur') { for (const id of [...fingers]) send('cancel', id, 0, 0); p.focus(false); p.focus(true); } else send(kind, f, x, y);
  out.push([g.log.slice(before), [...g.camera.position.toArray(), ...g.controls.target.toArray()]]);
}
fs.writeFileSync(process.argv[4], JSON.stringify(out));
process.exit(0);
`);
fs.mkdirSync(path.join(tmp, 'cs'));
fs.writeFileSync(path.join(tmp, 'cs', 'run.csproj'), `<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup>
<ItemGroup><Compile Include="${path.join(game, 'expected', '*.cs')};${path.join(here, 'touch', 'Touch.cs')}" /><Reference Include="${path.join(root, 'src/Engine.Rendering/bin/Release/net10.0/Engine.Rendering.dll')}" /></ItemGroup></Project>\n`);
fs.writeFileSync(path.join(tmp, 'cs', 'Main.cs'), `using Engine.Rendering;
Touch.Check(new Font(), args[0], args[1]);
sealed class Font : IHtmlTextRasterizer
{
    public int Padding => 2;
    public (double Width, double Height) Measure(string t, double px, int weight) => (t.Sum(c => c == ' ' ? .25 : .5) * px * (weight >= 600 ? 1.125 : 1), Math.Floor(px * 1.25 + .5));
    public Texture2DAsset Cook(string t, double px, int weight) => new(1, 1, new byte[4], TextureColorSpace.Data, TextureSampler.Legacy(TextureFilter.Linear, TextureAddress.Clamp, false));
}
`);
const run = (name, r) => { if (r.status !== 0) { console.log(`FAIL ${name}\n${r.stdout}${r.stderr}`); process.exit(1); } };
const steps = path.join(here, 'touch', 'steps.json');
run('js-three', spawnSync(process.execPath, [path.join(tmp, 'one.mjs'), path.join(game, 'src/index.html'), steps, path.join(tmp, 'js.json')], { encoding: 'utf8' }));
run('Engine.Three', spawnSync(opt('dotnet') ?? 'dotnet', ['run', '--project', path.join(tmp, 'cs', 'run.csproj'), '-c', 'Release', '-p:NuGetAudit=false', '--', steps, path.join(tmp, 'cs.json')], { encoding: 'utf8' }));
const [js, cs] = ['js', 'cs'].map(n => JSON.parse(fs.readFileSync(path.join(tmp, n + '.json'), 'utf8')));
let bad = 0, events = 0, far = 0;
JSON.parse(fs.readFileSync(steps, 'utf8')).forEach((step, i) => {
  const distance = Math.max(...js[i][1].map((v, k) => Math.abs(v - cs[i][1][k])));
  events += js[i][0].length; far = Math.max(far, distance);
  if (JSON.stringify(js[i][0]) === JSON.stringify(cs[i][0]) && distance < 1e-3) return;
  bad++;
  console.log(`FAIL step ${i + 1} ${JSON.stringify(step)}\n  js-three     ${JSON.stringify(js[i])}\n  Engine.Three ${JSON.stringify(cs[i])}`);
});
fs.rmSync(tmp, { recursive: true, force: true });
console.log(bad ? `${bad} steps differ` : `ok   ${js.length} finger steps, ${events} events the same, camera within ${far.toExponential(1)}`);
process.exit(bad ? 1 : 0);
