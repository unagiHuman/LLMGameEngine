// Runs the same TypeScript in Node and as converted C#, and compares what both print.
// node tests/behaviour.mjs --typescript <dir> --three-types <dir> [--dotnet dotnet]   (needs the .NET 10 SDK)
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const argv = process.argv.slice(2);
const opt = n => { const i = argv.indexOf('--' + n); return i >= 0 ? argv[i + 1] : undefined; };
const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'ts2cs-run-'));
const step = (name, r) => { if (r.status !== 0) { console.log(`FAIL ${name}\n${r.stdout}${r.stderr}`); process.exit(1); } return r.stdout; };
step('convert', spawnSync(process.execPath, [path.join(here, '..', 'ts2cs.mjs'), '--typescript', opt('typescript'), '--three-types', opt('three-types'),
  '--in', path.join(here, 'cases', 'semantics'), '--out', path.join(tmp, 'cs'), '--emit-js', path.join(tmp, 'js')], { encoding: 'utf8' }));
// Only the number and collection semantics: no window, so no reference to Engine.Three.
fs.rmSync(path.join(tmp, 'cs', 'ThreeScene.cs'));
for (const f of fs.readdirSync(path.join(tmp, 'cs'))) {
  const p = path.join(tmp, 'cs', f);
  fs.writeFileSync(p, fs.readFileSync(p, 'utf8').replace(/^using (THREE = )?Engine\.Three.*\r?\n/gm, ''));
}
fs.writeFileSync(path.join(tmp, 'cs', 'Main.cs'), 'Semantics.Init(); Semantics.run();\n');
fs.writeFileSync(path.join(tmp, 'cs', 'run.csproj'), '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup></Project>\n');
const cs = step('C#', spawnSync(opt('dotnet') ?? 'dotnet', ['run', '--project', path.join(tmp, 'cs', 'run.csproj'), '-c', 'Release', '-p:NuGetAudit=false'], { encoding: 'utf8' })).trim().split(/\r?\n/);
const file = fs.readdirSync(path.join(tmp, 'js'), { recursive: true }).find(f => path.basename(f) === 'semantics.js');
fs.writeFileSync(path.join(tmp, 'js', 'package.json'), '{"type":"module"}');
fs.writeFileSync(path.join(tmp, 'js', 'main.mjs'), `import { run } from ${JSON.stringify(pathToFileURL(path.join(tmp, 'js', file)).href)};\nrun();\n`);
const js = step('JavaScript', spawnSync(process.execPath, [path.join(tmp, 'js', 'main.mjs')], { encoding: 'utf8' })).trim().split(/\r?\n/);
let bad = 0;
for (let i = 0; i < Math.max(cs.length, js.length); i++) if (cs[i] !== js[i]) { bad++; console.log(`differs line ${i + 1}: JavaScript '${js[i]}', C# '${cs[i]}'`); }
console.log(bad ? `FAIL ${bad} of ${js.length} lines differ` : `ok   ${js.length} lines are the same in JavaScript and C#`);
fs.rmSync(tmp, { recursive: true, force: true });
process.exit(bad ? 1 : 0);
