import {readFileSync} from 'node:fs'
import assert from 'node:assert/strict'

function read(dir,name) {
  const r=JSON.parse(readFileSync(dir+'/'+name+'.json','utf8'))
  assert.equal(r.ok,true)
  assert.equal(r.ticks,600)
  assert.deepEqual(r.errors,[])
  assert.equal(r.visibilityState,'visible')
  assert.equal(r.hasFocus,true)
  return r
}
const [bench,page,check]=process.argv.slice(2)
const fmt=(x,digits=4)=>x==null?'—':Number(x.toFixed(digits))
function report(name,r) {
  const s=r.stats??{}
  const method=k=>(r.methods?.[k]?.perTick.total??s[k+'Gpu']??s[k])?.median
  const row=[name,...['deposit','step','write'].map(method),s.gpuSpan?.median,s.mapWait?.median,
    s.hostCopy?.median,r.total?.median??s.total.median,r.total?.p95??s.total.p95,
    r.frameMs?.median,r.frameMs?.p95,r.intervalMs?.median,r.intervalMs?.p95,r.fps,r.skipped]
  console.log('|'+row.map((v,i)=>i?fmt(v):v).join('|')+'|')
}
if(bench!=='-') {
  for(const n of [10000,50000,100000]) for(const mode of n===10000?['js','wasm','gpu']:['js','gpu']) {
    const name='bench-'+n+'-'+mode
    const r=read(bench,name)
    assert.equal(r.samples.length,600)
    report(name,r)
  }
}
if(page!=='-') {
  for(let run=1;run<=3;run++) for(const mode of ['js','wasm','gpu','gpu0']) {
    const name=mode+'-'+run
    const r=read(page,name)
    if(r.mode==='gpu') {
      assert.equal(r.lag,mode==='gpu'?1:0)
      assert.equal(r.samples.length,600)
    } else for(const m of Object.values(r.methods)) assert.equal(m.calls,1200)
    report(name,r)
  }
}
if(check!=='-') {
  const {steps,series}=read(check,'check')
  assert.equal(steps.length,600)
  assert.deepEqual(series.map(p=>p.tick),[64,128,192,256,320,384,448,512,576,600])
  function aggregate(rows) {
    const max=k=>Math.max(...rows.map(r=>r[k]))
    const sum=k=>rows.reduce((a,r)=>a+r[k],0)
    return [max('abs'),max('rel'),sum('changed'),sum('zero')].map((x,i)=>i<2?+x.toPrecision(5):x)
  }
  for(const key of Object.keys(steps[0].big))
    console.log('|'+[key,...['big','small'].flatMap(s=>aggregate(steps.map(r=>r[s][key])))].join('|')+'|')
  console.log('|acc|'+aggregate(steps.map(r=>r.acc)).join('|')+'|')
  for(const {tick,big,small} of series) {
    for(const [school,{current:c,lag:l,motion:m}] of [['大',big],['小',small]]) {
      const values=[c.median,c.p95,c.max,c.centroid,c.spread,l.median,l.p95,l.max,l.centroid,l.spread,m.p95]
      console.log('|'+[tick,school,...values.map(v=>+v.toPrecision(5))].join('|')+'|')
    }
  }
}
