import {readFileSync,writeFileSync} from 'node:fs'
import {stats} from '../site/measure.mjs'
import {methods} from '../site/bridge.mjs'
import assert from 'node:assert/strict'
const dir = process.argv[2]
const load = key => JSON.parse(readFileSync(dir+'/'+key+'.json'))
const verify = load('verify').verify
assert.equal(verify.pass,true)
assert.equal(verify.calls,5064)
const summary = {verify:{pass:verify.pass,calls:verify.calls,first:verify.first}}
for (const mode of ['js','wasm']) {
  const runs = [1,2,3].map(i=>load(mode+'-'+i))
  const result = summary[mode] = {runs:runs.map(({methods,firstCallMs,firstDoneMs,peakRSSBytes,wasmMemoryBytes,total,pid})=>({
    firstCallMs,firstDoneMs,peakRSSBytes,wasmMemoryBytes,total,pid,
    methods:Object.fromEntries(Object.entries(methods).map(([k,m])=>[k,m.perTick]))
  }))}
  const total = new Array(1800).fill(0)
  for (const name of methods) {
    const samples = runs.flatMap(r=>{
      assert.equal(r.mode,mode)
      assert.equal(r.threads,1)
      assert.equal(r.methods[name].samples.length,1200)
      return r.methods[name].samples
    })
    result[name] = {}
    for (const k of ['compute','copy','writeback','total']) {
      const pairs = total.map((_,i)=>samples[2*i][k]+samples[2*i+1][k])
      assert(pairs.every(v=>Number.isFinite(v) && v>=0))
      result[name][k] = stats(pairs)
      if (k === 'total') pairs.forEach((v,i)=>total[i]+=v)
    }
  }
  result.all = {total:stats(total)}
}
summary.speedup = {}
for (const name of [...methods,'all']) {
  summary.speedup[name] = summary.js[name].total.median / summary.wasm[name].total.median
  console.log(name,summary.js[name],summary.wasm[name],summary.speedup[name])
}
writeFileSync(dir+'/summary.json',JSON.stringify(summary,null,2)+'\n')
