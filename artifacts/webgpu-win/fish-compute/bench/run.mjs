import * as school from '/school.js'
import * as world from '/world.js'
import {make} from '/config.mjs'
import {bridge} from '/site/bridge.mjs'
import {summary,inputs} from '/measure/common.mjs'

async function load() {
  const s = document.createElement('script')
  s.src = '/Fish.js'
  await new Promise((resolve,reject)=>{s.onload=resolve;s.onerror=reject;document.head.append(s)})
  return bridge(await window.createFish(),1,school,world)
}
export async function run(gpu,q) {
  const count = Number(q.get('count')), mode = q.get('mode')
  const schools = make(count), [s] = schools
  const g = new school.ShadeGrid()
  const call = mode==='wasm' && await load()
  const simulation = mode==='gpu' && gpu.create(schools)
  const samples = [], warm=64, ticks=600
  function cpu(args) {
    const row = {}
    const a = performance.now()
    function invoke(name,index,params) {
      const t = performance.now()
      if(call) call(index,s,params,{})
      else s[name](...params)
      row[name] = performance.now()-t
    }
    invoke('step',1,args)
    g.clear()
    invoke('deposit',0,[g])
    invoke('write',2,[g,args[0]])
    row.total = performance.now()-a
    return row
  }
  for(let i=0;i<warm+ticks;i++) {
    const args = inputs(schools,1/60,8+(i+1)/60)
    const row = simulation ? await simulation.tick(args) : cpu(args[0])
    if(i>=warm) samples.push(row)
    if(i%100===0) console.log(mode,count,i)
  }
  if(!s.inst.every(Number.isFinite)) throw Error('描画値が非有限です')
  return {mode,count,warm,ticks,bytes:simulation?.bytes,centroid:s.centroid,stats:summary(samples),samples}
}
