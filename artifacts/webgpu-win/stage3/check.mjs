// Offline checks. Replay captured JSON through the page without launching a browser.
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {createHash} from 'node:crypto';
import {cases, describe, times, verify} from './site/stats.mjs';

const read = path => readFileSync(new URL(path,import.meta.url),'utf8');
const dir = process.argv[2] ?? 'measure-01';
const records = read('game/SOURCE.txt').trimEnd().split(/\r?\n/).slice(2);
assert.equal(records.length,34);
for (const row of records) {
  const [hash,name] = row.split(' *');
  const source = read('game/'+name).replace(/^#(?:if !HERD_WASM|endif)\n/gm,'');
  assert.equal(createHash('sha256').update(source).digest('hex'),hash,name);
}
const wasm = new WebAssembly.Module(readFileSync(new URL('./site/Herd.wasm',import.meta.url)));
const exports = WebAssembly.Module.exports(wasm).map(e=>e.name);
for (const key of ['init','load','buffer','tick','result','error','dispose'])
  assert.ok(exports.includes('herd_'+key));
const snapshots = read(dir+'/processes.jsonl').trim().split(/\r?\n/).map(line=>JSON.parse(line));
let pos=0;
for (const name of Object.keys(cases)) for (const round of [1,2,3]) {
  for (const target of ['win','wasm']) for (const phase of ['before','after']) {
    const row=snapshots[pos++];
    assert.deepEqual([row.run,row.phase],[name+'-'+round+'-'+target,phase]);
    for (const tool of ['dotnet','codex','node']) assert.ok(Array.isArray(row[tool]));
  }
}
assert.equal(pos,snapshots.length);
const references=JSON.parse(read('site/hashes.json'));
const fixture = name => JSON.parse(read(dir+'/'+name+'-1-wasm.json'));
const tour = fixture('tour');
const bad = structuredClone(tour);
bad.imported[tour.tick]='0'.repeat(64);
assert.ok(verify('tour',bad,references.tour,true).some(e=>e.includes('imported')));
const html=read('site/index.html');
const elements = {};
const events = new EventTarget();
globalThis.window=events;
globalThis.document=Object.assign(events,{
  visibilityState:'visible', hasFocus:()=>true,
  getElementById(id) {
    assert.ok(html.includes('id="'+id+'"'));
    return elements[id] ??= {};
  }
});
globalThis.fetch=async url=>{
  assert.equal(url,'./hashes.json');
  return {ok:true,json:async()=>references};
};
for (const negative of [false,true]) {
  const logged=[];
  let disposed=0;
  globalThis.createHerd=async()=>{
    let d, tick=0, replay=false;
    return {
      _herd_init(count) {
        const name=Object.keys(cases).find(k=>cases[k]===count);
        d=fixture(name);
        d.imported={};
        delete d.fromWin;
        if (negative && count===30000) {
          d.hashes[64]='A'.repeat(64);
          document.visibilityState='hidden';
          events.dispatchEvent(new Event('visibilitychange'));
          document.visibilityState='visible';
        }
        return 1;
      },
      _herd_tick(mode) {
        assert.equal(mode,Number(replay));
        return Number(++tick===d.tick);
      },
      _herd_load() {
        assert.equal(tick,d.tick);
        replay=true;
        tick=d.savedTick;
        return 1;
      },
      _herd_result() {
        assert.equal(replay,d.route==='tour');
        assert.equal(tick,d.tick);
        return 1;
      },
      UTF8ToString:()=>JSON.stringify(d), HEAPU8:{byteLength:0},
      _herd_dispose(){ disposed++; }
    };
  };
  const log=console.log;
  console.log=(key,data)=>logged.push([key,JSON.parse(data)]);
  try { await import('./site/page.mjs?negative='+negative); }
  finally { console.log=log; }
  const report=JSON.parse(elements.result.textContent);
  assert.deepEqual(logged.at(-1),['HERD_STAGE3',report]);
  assert.equal(report.status,negative?'failed':'verified');
  assert.equal(report.foreground,!negative);
  assert.equal(disposed,4);
  assert.equal(report.results.length,4);
  assert.equal(report.errors.length,negative?1:0);
  if (negative) assert.match(report.errors[0],/hashes.*64/);
  for (const result of report.results) {
    assert.deepEqual(result.total,describe(times(fixture(result.name))).total);
  }
}
console.log('原本 34 件、wasm 出力関数 7 件、前後の記録 48 件、ページの模擬実行 4 条件、ハッシュ不一致・再開不一致・非表示の検出を確認');
