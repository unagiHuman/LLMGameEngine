#!/usr/bin/env node
// J18 offload tool (development only; dev-game.ps1 offload <command> runs it). It never runs during a build.
//   scan   <scan.json>            heavy methods (from a measured run) and whether each converts, with the reason if not
//   convert <file.ts>:<Class>.<method>   writes offload/<Class>_<method>.g.cs and its offload/offload.json entry (pending)
//   record <file.ts>:<Class>.<method> <verify.json>   the match check's result: state on or failed
//   remove <file.ts>:<Class>.<method>   deletes the C# and the entry
//   check                         whether each entry still matches its TypeScript and compiled JavaScript
//   try    <file.ts>:<Class>.<method>   converts without writing (prints the C# head or the reason)
// Options: --game <dir with tsconfig.json> (default .), --json (machine output)
import fs from 'node:fs';
import path from 'node:path';
import {createRequire} from 'node:module';
import {Converter, Refuse, sha256} from './convert.mjs';

const argv = process.argv.slice(2);
const opt = {game: '.', json: false};
const pos = [];
for (let i = 0; i < argv.length; i++) {
  if (argv[i] === '--game') opt.game = argv[++i];
  else if (argv[i] === '--json') opt.json = true;
  else if (argv[i] === '--top') opt.top = Number(argv[++i]);
  else pos.push(argv[i]);
}
const [cmd, ...rest] = pos;
const gameDir = path.resolve(opt.game);
const offDir = path.join(gameDir, 'offload');
const jsonPath = path.join(offDir, 'offload.json');
const fail = (code, msg) => { console.error(`${code}: ${msg}`); process.exit(2); };

function loadTs() {
  // the TypeScript the game's tsconfig points to (its typeRoots: <tools>/node_modules/@types -> <tools>/node_modules/typescript)
  const cfg = JSON.parse(fs.readFileSync(path.join(gameDir, 'tsconfig.json'), 'utf8').replace(/^﻿/, ''));
  const roots = cfg.compilerOptions?.typeRoots ?? [];
  const tried = [];
  for (const r of roots) {
    const dir = path.resolve(gameDir, r, '..', 'typescript');
    tried.push(dir);
    if (fs.existsSync(path.join(dir, 'package.json'))) return createRequire(path.join(dir, 'package.json'))(dir);
  }
  const local = path.join(gameDir, 'node_modules', 'typescript');
  tried.push(local);
  if (fs.existsSync(path.join(local, 'package.json'))) return createRequire(path.join(local, 'package.json'))(local);
  fail('JS_OFFLOAD_TYPESCRIPT', `no TypeScript package next to the tsconfig's typeRoots (looked in ${tried.join(', ')}); nothing is downloaded`);
}

function readJson() {
  if (!fs.existsSync(jsonPath)) return {schema: 1, note: 'J18 offload: methods of the TypeScript converted to C# (dev-game offload ...). Edit with the tool only.', entries: []};
  const j = JSON.parse(fs.readFileSync(jsonPath, 'utf8'));
  if (j.schema !== 1) fail('JS_OFFLOAD_JSON', `${jsonPath} is not schema 1`);
  return j;
}
function writeJson(j) {
  fs.mkdirSync(offDir, {recursive: true});
  fs.writeFileSync(jsonPath, JSON.stringify(j, null, 2) + '\n');
}
const normKey = spec => spec.replace(/\\/g, '/').replace(/^\.\//, '');

/** src/*.js must be what tsc makes from ts/*.ts now (the C# follows the JavaScript that runs). */
function checkEmitted(conv, entryOrFiles) {
  const stale = [];
  for (const sf of conv.program.getSourceFiles()) {
    if (sf.isDeclarationFile) continue;
    const js = conv.jsOf(sf);
    if (!entryOrFiles.includes(js)) continue;
    const want = conv.emitted(sf);
    const p = path.join(gameDir, js);
    const have = fs.existsSync(p) ? fs.readFileSync(p, 'utf8') : null;
    if (want == null || have == null || sha256(want) !== sha256(have)) stale.push(`${js} is not the JavaScript tsc makes from ${conv.rel(sf.fileName)} now (run tsc first)`);
  }
  return stale;
}

const loc = e => e instanceof Refuse ? e.message : e.message;

switch (cmd) {
  case 'try': case 'convert': {
    const spec = normKey(rest[0] ?? fail('JS_OFFLOAD_SPEC', 'which method? <file.ts>:<Class>.<method>'));
    const ts = loadTs();
    const conv = new Converter(ts, gameDir);
    let r;
    try { r = conv.convert(spec); }
    catch (e) {
      if (!(e instanceof Refuse)) throw e;
      console.log(`JS_OFFLOAD_REFUSED ${spec}: ${e.message}`);
      process.exit(3);
    }
    const stale = checkEmitted(conv, Object.keys(r.entry.files));
    if (stale.length) fail('JS_OFFLOAD_TSC', stale.join('; '));
    if (cmd === 'try') {
      console.log(`JS_OFFLOAD_CONVERTIBLE ${spec}`);
      for (const l of r.loops) console.log(`  loop ${l.where}: ${l.parallel ? 'parallel' : 'JS thread'} (${l.why})`);
      if (r.jsCalls.length) console.log(`  calls into JavaScript: ${r.jsCalls.join(', ')}`);
      if (rest.includes('--full')) console.log(r.cs);
      else console.log(r.cs.split('\n').slice(0, 12).join('\n') + '\n  ... (--full prints all of the C#)');
      break;
    }
    fs.mkdirSync(offDir, {recursive: true});
    const csPath = path.join(gameDir, r.entry.cs);
    fs.writeFileSync(csPath, r.cs);
    const j = readJson();
    j.entries = j.entries.filter(e => e.key !== r.key);
    j.entries.push({...r.entry, converted: new Date().toISOString()});
    j.entries.sort((a, b) => a.key.localeCompare(b.key));
    writeJson(j);
    console.log(`JS_OFFLOAD_CONVERTED ${r.key} -> ${r.entry.cs} (${r.cs.split('\n').length} lines; pending until the match check passes)`);
    for (const l of r.loops) console.log(`  loop ${l.where}: ${l.parallel ? 'parallel' : 'JS thread'} (${l.why})`);
    if (r.jsCalls.length) console.log(`  calls into JavaScript: ${r.jsCalls.join(', ')}`);
    break;
  }
  case 'record': {
    const spec = normKey(rest[0]);
    const report = JSON.parse(fs.readFileSync(rest[1], 'utf8'));
    const j = readJson();
    const e = j.entries.find(x => x.key === spec) ?? fail('JS_OFFLOAD_SPEC', `${spec} is not in offload.json`);
    const ve = (report.entries ?? []).find(x => x.key === spec);
    const pass = !!(ve && ve.calls > 0 && ve.failedCalls === 0);
    const worst = ve ? Object.entries(ve.fields).reduce((m, [k, f]) => f.maxAbs > m.maxAbs ? {field: k, ...f} : m, {maxAbs: 0}) : null;
    e.state = pass ? 'on' : 'failed';
    e.check = {when: new Date().toISOString(), calls: ve?.calls ?? 0, failedCalls: ve?.failedCalls ?? 0, threads: report.threads,
      tolerance: report.tolerance, worst: worst && {field: worst.field, maxAbs: worst.maxAbs, maxRel: worst.maxRel, values: worst.values, first: worst.first}};
    writeJson(j);
    if (!ve || ve.calls === 0) console.log(`JS_OFFLOAD_CHECK_NOT_RUN ${spec}: the run never called it (state failed)`);
    else console.log(`JS_OFFLOAD_CHECK_${pass ? 'PASS' : 'FAIL'} ${spec}: ${ve.calls} calls, ${ve.failedCalls} differed; largest difference ${worst?.field ?? '-'} abs ${worst?.maxAbs?.toExponential(2) ?? 0} rel ${worst?.maxRel?.toExponential(2) ?? 0}${pass ? ' -> on' : ' -> failed (runs as JavaScript)'}`);
    if (!pass && ve) for (const [k, f] of Object.entries(ve.fields)) if (f.over) console.log(`  ${k}: ${f.over} of ${f.values} values over the tolerance; first at index ${f.first.index}, call ${f.first.call}: js ${f.first.js} cs ${f.first.cs}`);
    process.exit(pass ? 0 : 4);
  }
  case 'remove': {
    const spec = normKey(rest[0]);
    const j = readJson();
    const e = j.entries.find(x => x.key === spec) ?? fail('JS_OFFLOAD_SPEC', `${spec} is not in offload.json`);
    const p = path.join(gameDir, e.cs);
    if (fs.existsSync(p)) fs.rmSync(p);
    j.entries = j.entries.filter(x => x !== e);
    writeJson(j);
    console.log(`JS_OFFLOAD_REMOVED ${spec} (${e.cs} deleted; build the game)`);
    break;
  }
  case 'check': {
    const j = readJson();
    if (!j.entries.length) { console.log('JS_OFFLOAD_CHECK no converted methods'); break; }
    const ts = loadTs();
    const conv = new Converter(ts, gameDir);
    let bad = 0;
    const out = [];
    for (const e of j.entries) {
      const reasons = [];
      for (const [f, h] of Object.entries(e.files)) {
        const p = path.join(gameDir, f);
        if (!fs.existsSync(p)) reasons.push(`${f} missing`);
        else if (sha256(fs.readFileSync(p, 'utf8')) !== h) reasons.push(`${f} changed`);
      }
      for (const [f, h] of Object.entries(e.ts ?? {})) {
        const p = path.join(gameDir, f);
        if (!fs.existsSync(p)) reasons.push(`${f} missing`);
        else if (sha256(fs.readFileSync(p, 'utf8')) !== h) reasons.push(`${f} changed`);
      }
      reasons.push(...checkEmitted(conv, Object.keys(e.files)));
      if (!fs.existsSync(path.join(gameDir, e.cs))) reasons.push(`${e.cs} missing`);
      // whether the converted declarations themselves changed (else only other code in the files did)
      let same = null;
      if (reasons.length) {
        try { same = conv.convert(e.key).entry.declarations === e.declarations; } catch (x) { same = false; reasons.push('now refused: ' + loc(x)); }
      }
      const state = reasons.length ? 'stale' : e.state;
      if (reasons.length || e.state !== 'on') bad++;
      out.push({key: e.key, state, reasons, declarationsChanged: same === null ? false : !same});
      if (!opt.json) {
        if (!reasons.length) console.log(`JS_OFFLOAD_OK ${e.key} (${e.state}${e.check ? `, checked ${e.check.calls} calls` : ''})`);
        else console.log(`JS_OFFLOAD_STALE ${e.key}: ${reasons.join('; ')}${same ? ' (the converted code is unchanged: offload add gives the same C#)' : ''}. Re-convert: dev-game offload add ${e.key}`);
      }
    }
    if (opt.json) console.log(JSON.stringify(out, null, 2));
    process.exit(bad ? 5 : 0);
  }
  case 'scan': {
    const timings = rest[0] ? JSON.parse(fs.readFileSync(rest[0], 'utf8')) : {};
    const ts = loadTs();
    const conv = new Converter(ts, gameDir);
    const rows = [];
    for (const m of conv.methods()) {
      const t = timings[`${m.js}:${m.cls}.${m.method}`] ?? {calls: 0, selfMs: 0, totalMs: 0};
      let verdict, loops = [];
      try { const r = conv.convert(m); verdict = 'convertible'; loops = r.loops; }
      catch (e) { if (!(e instanceof Refuse)) throw e; verdict = 'no: ' + e.message.replace(/^[^:]+:\d+: /, '') + ` (${e.message.match(/^[^:]+:\d+/)?.[0] ?? ''})`; }
      rows.push({key: `${m.file}:${m.cls}.${m.method}`, calls: t.calls, selfMs: t.selfMs, totalMs: t.totalMs, verdict, loops: loops.map(l => l.parallel ? 'parallel' : 'JS thread')});
    }
    rows.sort((a, b) => b.totalMs - a.totalMs || a.key.localeCompare(b.key));
    const top = rows.filter(r => r.calls > 0).slice(0, opt.top ?? 15);
    if (opt.json) { console.log(JSON.stringify(rows, null, 2)); break; }
    const sum = rows.reduce((s, r) => s + r.selfMs, 0);
    console.log(`JS_OFFLOAD_SCAN ${rows.length} methods; measured ${top.length} with calls (total self ${sum.toFixed(1)} ms)`);
    console.log('  inclusive ms  self ms   calls  method  ->  verdict');
    for (const r of top) console.log(`  ${r.totalMs.toFixed(1).padStart(12)} ${r.selfMs.toFixed(1).padStart(8)} ${String(r.calls).padStart(7)}  ${r.key}  ->  ${r.verdict}${r.loops.length ? ` [loops: ${r.loops.join(', ')}]` : ''}`);
    break;
  }
  default:
    fail('JS_OFFLOAD_COMMAND', `unknown command "${cmd ?? ''}" (scan, convert, record, remove, check, try)`);
}
