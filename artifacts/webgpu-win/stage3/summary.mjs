import {readFileSync, writeFileSync, readdirSync} from 'node:fs';
import {join} from 'node:path';
import {gzipSync} from 'node:zlib';
import {cases, describe, times, verify} from './site/stats.mjs';

const dir = process.argv[2];
const site = new URL('./site/',import.meta.url);
const dump = x => JSON.stringify(x,null,2)+'\n';
const runs = [], pooled = {}, hashes = {}, errors = [];
for (const name of Object.keys(cases)) {
  const all = {win:[],wasm:[]};
  for (let round=1; round<=3; ++round) {
    for (const runtime of ['win','wasm']) {
      const id = [name,round,runtime].join('-');
      const d = JSON.parse(readFileSync(join(dir,id+'.json'),'utf8'));
      hashes[name] ??= d.hashes;
      const issues = verify(name,d,hashes[name],runtime==='wasm');
      if (!(d.peakBytes>0 && d.firstUs>0)) issues.push('メモリ・起動時間');
      if (runtime==='wasm' && (!/^v24\./.test(d.node) || !d.heapBytes)) issues.push('Node・線形メモリ');
      for (const issue of issues) errors.push(id+' '+issue);
      const ms = times(d);
      all[runtime].push(ms);
      runs.push({name,round,runtime,firstMs:d.firstUs/1000,peakBytes:d.peakBytes,heapBytes:d.heapBytes,
        tick:d.tick,finalCount:d.finalCount,checks:Object.keys(d.hashes).length,savedTick:d.savedTick,
        resumed:Object.keys(d.local).length,imported:Object.keys(d.imported).length,...describe(ms)});
    }
  }
  const group = pooled[name] = {};
  for (const [runtime,rounds] of Object.entries(all)) {
    group[runtime] = describe(Object.fromEntries(['step','bridge','total'].map(k=>[k,rounds.flatMap(r=>r[k])])));
  }
  group.ratio = {};
  for (const k of ['step','bridge','total']) {
    group.ratio[k]=Object.fromEntries(['median','p95','max'].map(m=>[m,group.wasm[k][m]/group.win[k][m]]));
  }
}
const limits = {};
for (const k of ['step','total']) {
  limits[k] = {};
  for (const m of ['median','p95','max']) {
    limits[k][m] = Object.values(cases).filter(n=>n && runs.filter(r=>cases[r.name]===n && r.runtime==='wasm')
      .every(r=>r[k][m]<=15.6)).at(-1) ?? null;
  }
}
if (!errors.length) writeFileSync(new URL('hashes.json',site),dump(hashes));
const files = readdirSync(site).map(name => {
  const data=readFileSync(new URL(name,site));
  return {name,raw:data.length,gzip:gzipSync(data,{level:9}).length};
});
const bytes = {files,raw:files.reduce((s,f)=>s+f.raw,0),gzip:files.reduce((s,f)=>s+f.gzip,0)};
writeFileSync(join(dir,'summary.json'),dump({unit:'ms',limits,pooled,runs,bytes,errors}));
if (errors.length) {
  console.error(errors.join('\n'));
  process.exitCode=1;
} else console.log('24 回の照合に成功',JSON.stringify(limits));
