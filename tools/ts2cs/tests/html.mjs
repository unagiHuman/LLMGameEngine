// Lays out the pages of html/pages.mjs with the js-three backend (ui.js) and with Engine.Three, and compares what they draw.
// Then plays the converted game of cases/html (html/Pointer.cs).
// node tests/html.mjs [--dotnet dotnet] [--show name]   (needs the .NET 10 SDK and a Release build of src/Engine.Rendering)
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import pages from './html/pages.mjs';

const here = path.dirname(fileURLToPath(import.meta.url)), root = path.join(here, '..', '..', '..');
const opt = n => { const i = process.argv.indexOf('--' + n); return i >= 0 ? process.argv[i + 1] : undefined; };
const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'ts2cs-html-'));
// Both sides measure text with the same made-up font, so only the layout is compared.
const measure = (t, px, w) => [...t].reduce((a, c) => a + (c > '\u2e7f' ? 1 : c === ' ' ? .25 : .5), 0) * px * (w >= 600 ? 1.125 : 1) + ',' + Math.round(px * 1.25);

for (const f of fs.readdirSync(path.join(root, 'src/Engine.Js/js'))) if (f.endsWith('.js')) fs.copyFileSync(path.join(root, 'src/Engine.Js/js', f), path.join(tmp, f));
for (const f of ['ui.js', 'grid.js', 'svg.js', 'clip.js', 'table.js', 'animate.js', 'edit.js', 'scroll.js', 'linebreak.js']) fs.copyFileSync(path.join(root, 'src/Engine.Js.Game/js', f), path.join(tmp, f));
fs.writeFileSync(path.join(tmp, 'package.json'), '{"type":"module"}');
fs.writeFileSync(path.join(tmp, 'pages.json'), JSON.stringify(pages));
fs.writeFileSync(path.join(tmp, 'one.mjs'), `import fs from 'node:fs';
import {page} from './page.js';
import {installUi} from './ui.js';
const measure = ${measure};
const out = [];
for (const [name, width, height, scale, html] of JSON.parse(fs.readFileSync(process.argv[2], 'utf8'))) {
  page({html, url: 'file:///C:/t/index.html', width, height, devicePixelRatio: scale});
  delete globalThis.matchMedia;
  const ui = installUi({document, win: globalThis, measure, Element: HTMLElement, Input: HTMLInputElement, Select: HTMLSelectElement});
  out.push(JSON.parse(ui.frame(true)));
}
fs.writeFileSync(process.argv[3], JSON.stringify(out));
`);
fs.mkdirSync(path.join(tmp, 'cs'));
fs.writeFileSync(path.join(tmp, 'cs', 'run.csproj'), `<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup>
<ItemGroup><Compile Include="${path.join(here, 'cases', 'html', 'expected', '*.cs')};${path.join(here, 'html', 'Pointer.cs')}" /><Reference Include="${path.join(root, 'src/Engine.Rendering/bin/Release/net10.0/Engine.Rendering.dll')}" /></ItemGroup></Project>\n`);
fs.writeFileSync(path.join(tmp, 'cs', 'Main.cs'), `using System.Text.Json;
using System.Text.Encodings.Web;
using Engine.Rendering;
using THREE = Engine.Three.THREE;
var all = new List<object>();
foreach (var p in JsonDocument.Parse(File.ReadAllText(args[0])).RootElement.EnumerateArray())
{
    var page = new THREE.HtmlPage();
    page.Load(p[4].GetString()!);
    all.Add(page.DisplayList(p[1].GetDouble(), p[2].GetDouble(), p[3].GetDouble(), new Font()).Select(i => (object?[])(i.Kind switch
    {
        HtmlDrawKind.Fill => ["f", i.X, i.Y, i.Width, i.Height, i.Radius, i.Colors[0], i.Clip],
        HtmlDrawKind.Ring => ["F", i.X, i.Y, i.Width, i.Height, i.Radius, i.Borders[0], i.Colors[0], i.Clip],
        HtmlDrawKind.Edges => ["b", i.X, i.Y, i.Width, i.Height, i.Borders, i.Colors, i.Clip],
        HtmlDrawKind.RoundEdges => ["B", i.X, i.Y, i.Width, i.Height, i.Borders, i.Colors, i.Radii, i.Clip],
        HtmlDrawKind.Gradient => ["g", i.X, i.Y, i.Width, i.Height, i.Horizontal ? "h" : "v", i.Stops, i.Radius, i.Clip],
        _ => ["t", i.X, i.Y, i.Width, i.Height, i.Text, i.FontSize, i.FontWeight, i.Colors[0], i.Clip]
    })).ToList());
}
File.WriteAllText(args[1], JsonSerializer.Serialize(all, new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
Pointer.Check(new Font());
sealed class Font : IHtmlTextRasterizer
{
    public int Padding => 2;
    public (double Width, double Height) Measure(string t, double px, int weight)
        => (t.EnumerateRunes().Sum(c => c.Value > 0x2e7f ? 1 : c.Value == ' ' ? .25 : .5) * px * (weight >= 600 ? 1.125 : 1), Math.Floor(px * 1.25 + .5));
    public Texture2DAsset Cook(string t, double px, int weight) => new(1, 1, new byte[4], TextureColorSpace.Data, TextureSampler.Legacy(TextureFilter.Linear, TextureAddress.Clamp, false));
}
`);
const run = (name, r) => { if (r.status !== 0) { console.log(`FAIL ${name}\n${r.stdout}${r.stderr}`); process.exit(1); } if (process.argv.includes('--notes')) console.log(r.stderr); if (r.stdout) console.log(`ok   ${r.stdout.trim()}`); };
const input = path.join(tmp, 'pages.json');
run('ui.js', spawnSync(process.execPath, [path.join(tmp, 'one.mjs'), input, path.join(tmp, 'js.json')], { encoding: 'utf8' }));
run('Engine.Three', spawnSync(opt('dotnet') ?? 'dotnet', ['run', '--project', path.join(tmp, 'cs', 'run.csproj'), '-c', 'Release', '-p:NuGetAudit=false', '--', input, path.join(tmp, 'cs.json')], { encoding: 'utf8' }));
const [js, cs] = ['js', 'cs'].map(n => JSON.parse(fs.readFileSync(path.join(tmp, n + '.json'), 'utf8')));
// Positions are rounded to 1/100 of a pixel: the last digit may differ.
const same = (a, b) => typeof a === 'number' && typeof b === 'number' ? Math.abs(a - b) <= 0.0101
  : Array.isArray(a) && Array.isArray(b) ? a.length === b.length && a.every((v, i) => same(v, b[i])) : a === b;
let bad = 0;
pages.forEach(([name], i) => {
  const n = Math.max(js[i].length, cs[i].length), wrong = [];
  for (let k = 0; k < n; k++) if (!same(js[i][k], cs[i][k])) wrong.push(`  item ${k + 1}\n    ui.js        ${JSON.stringify(js[i][k])}\n    Engine.Three ${JSON.stringify(cs[i][k])}`);
  if (wrong.length || n === 0) { bad++; console.log(`FAIL ${name}: ${wrong.length} of ${n} items differ\n${wrong.slice(0, 4).join('\n')}`); }
  else console.log(`ok   ${name}: ${n} items are the same`);
  if (opt('show') === name) console.log(cs[i].map(x => JSON.stringify(x)).join('\n'));
});
fs.rmSync(tmp, { recursive: true, force: true });
console.log(bad ? `${bad} failed` : 'all passed');
process.exit(bad ? 1 : 0);
