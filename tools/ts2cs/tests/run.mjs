// Fixture tests for ts2cs.
// node tests/run.mjs --typescript <dir> --three-types <dir> [--update]
//   cases/<name>: converts twice; the output must match expected/ byte for byte, and both runs must agree.
//   stops/<name>: conversion must stop; the TS2CS_* lines must match expected-stops.txt.
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const argv = process.argv.slice(2);
const opt = n => { const i = argv.indexOf('--' + n); return i >= 0 ? argv[i + 1] : undefined; };
const update = argv.includes('--update');
const tool = path.join(here, '..', 'ts2cs.mjs');
const base = ['--typescript', opt('typescript'), '--three-types', opt('three-types')];
let failed = 0;

function run(dir, out) {
  return spawnSync(process.execPath, [tool, ...base, '--in', dir, ...(out ? ['--out', out] : [])], { encoding: 'utf8' });
}
function readDir(d) {
  return Object.fromEntries(fs.readdirSync(d).sort().map(f => [f, fs.readFileSync(path.join(d, f))]));
}
function same(a, b) {
  const ka = Object.keys(a), kb = Object.keys(b);
  return ka.length === kb.length && ka.every((k, i) => k === kb[i] && a[k].equals(b[k]));
}

for (const name of fs.readdirSync(path.join(here, 'cases')).sort()) {
  const dir = path.join(here, 'cases', name);
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'ts2cs-'));
  const r1 = run(dir, path.join(tmp, 'a')), r2 = run(dir, path.join(tmp, 'b'));
  if (r1.status !== 0) { console.log(`FAIL case ${name}: ${r1.stderr}`); failed++; continue; }
  const a = readDir(path.join(tmp, 'a')), b = readDir(path.join(tmp, 'b'));
  if (!same(a, b)) { console.log(`FAIL case ${name}: two runs differ`); failed++; continue; }
  const exp = path.join(dir, 'expected');
  if (update) { fs.rmSync(exp, { recursive: true, force: true }); fs.cpSync(path.join(tmp, 'a'), exp, { recursive: true }); }
  if (!same(a, readDir(exp))) { console.log(`FAIL case ${name}: output differs from expected/`); failed++; continue; }
  console.log(`ok   case ${name} (${Object.keys(a).length} files, two runs identical)`);
  fs.rmSync(tmp, { recursive: true, force: true });
}
for (const name of fs.readdirSync(path.join(here, 'stops')).sort()) {
  const dir = path.join(here, 'stops', name);
  const r = run(dir, null);
  const lines = r.stderr.split(/\r?\n/).filter(l => l.startsWith('TS2CS_')).map(l => l.split(' ').slice(0, 2).join(' '));
  const got = lines.join('\n') + '\n';
  const expFile = path.join(dir, 'expected-stops.txt');
  if (update) fs.writeFileSync(expFile, got);
  const exp = fs.existsSync(expFile) ? fs.readFileSync(expFile, 'utf8') : '';
  if (r.status !== 1 || got !== exp) { console.log(`FAIL stop ${name}: status ${r.status}\n${r.stderr}`); failed++; continue; }
  console.log(`ok   stop ${name}: ${lines.join('; ')}`);
}
console.log(failed ? `${failed} failed` : 'all passed');
process.exit(failed ? 1 : 0);
