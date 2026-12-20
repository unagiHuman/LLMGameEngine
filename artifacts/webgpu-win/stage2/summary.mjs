import {readFileSync, writeFileSync} from 'node:fs';
import {join} from 'node:path';
import assert from 'node:assert/strict';

const dir = process.argv[2];
const summary = [], hashes = {};
const counts = [1024,4096,16384,32768];
function stats(values) {
  const x = values.toSorted((a,b) => a-b);
  assert.equal(x.length,384);
  assert.ok(x.every(n => Number.isFinite(n) && n >= 0));
  return {median:(x[191]+x[192])/2, p95:x[Math.ceil(.95*x.length)-1], max:x.at(-1)};
}

for (const count of counts) {
  for (const round of [1,2,3]) {
    for (const runtime of ['win','wasm']) {
      const name = [count,round,runtime].join('-');
      const data = JSON.parse(readFileSync(join(dir,name+'.json'),'utf8'));
      assert.deepEqual([data.count,data.threads,data.warmup,data.tick,data.allocatedBytes],[count,1,64,448,0]);
      if (runtime === 'wasm') assert.match(data.node,/^v24\./);
      assert.match(data.sha256,/^[0-9A-F]{64}$/);
      hashes[count] ??= data.sha256;
      assert.equal(data.sha256,hashes[count],name);
      const ms = n => n*1000/data.frequency;
      const step = data.step.map(ms), write = data.write.map(ms);
      summary.push({count,round,runtime,step:stats(step),write:stats(write),
        total:stats(step.map((n,i) => n+write[i]))});
    }
  }
}
const limits = {};
for (const key of ['step','total']) {
  limits[key] = {};
  for (const metric of ['median','p95']) {
    limits[key][metric] = counts.filter(n => summary.filter(r => r.count===n && r.runtime==='wasm')
      .every(r => r[key][metric] <= 15.6)).at(-1) ?? null;
  }
}
const dump = x => JSON.stringify(x,null,2)+'\n';
writeFileSync(join(dir,'summary.json'),dump({unit:'ms',limits,hashes,summary}));
writeFileSync(new URL('./site/hashes.json',import.meta.url),dump(hashes));
console.log('24 回の照合に成功',JSON.stringify(limits));
