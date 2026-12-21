import {methods, bridge} from './bridge.mjs'
import {verifier} from './verify.mjs'

export function stats(values) {
  const a = values.toSorted((x,y)=>x-y), n = a.length
  return {median:(a[(n-1)>>1]+a[n>>1])/2, p95:a[Math.ceil(n*.95)-1], max:a[n-1],
    sum:a.reduce((a,b)=>a+b,0)}
}
const metrics = ['total','compute','copy','writeback']
function summary(rows) {
  return Object.fromEntries(metrics.map(k=>[k,stats(rows.map(r=>r[k]))]))
}
function combined(pair) {
  return Object.fromEntries(metrics.map(k=>[k,pair[0][k]+pair[1][k]]))
}

export function install(mode, school, world, wasm, threads=1) {
  if (!['js','wasm','verify'].includes(mode)) throw Error('offload の値を確認してください')
  const call = mode === 'js' ? null : bridge(wasm,threads,school,world)
  const verify = mode === 'verify' ? verifier() : null
  const rows = Object.fromEntries(methods.map(k=>[k,[]]))
  let tick = -180, active = false, firstCallMs, firstDoneMs
  methods.forEach((name,index) => {
    const original = school.School.prototype[name]
    school.School.prototype[name] = function(...args) {
      firstCallMs ??= performance.now()
      const run = () => {
        const sample = {count:this.n,copy:0,writeback:0}
        const t = performance.now()
        const value = call ? call(index,this,args,sample) : original.apply(this,args)
        sample.total = performance.now()-t
        sample.compute = sample.total - sample.copy - sample.writeback
        if (active) rows[name].push(sample)
        return value
      }
      const value = verify ? verify.check(name,tick,this,args,original,run) : run()
      firstDoneMs ??= performance.now()
      if (name === 'write' && this.n === 8400) tick++
      return value
    }
  })
  function finish(ticks, raw=false) {
    active = false
    const results = {}, total = new Array(ticks).fill(0)
    for (const [name,r] of Object.entries(rows)) {
      if (r.length !== ticks*2) throw Error(name+' 呼び出し回数 '+r.length)
      const pairs = total.map((_,i)=>{
        if (r[i*2].count !== 1600 || r[i*2+1].count !== 8400) throw Error(name+' 順序')
        const row = combined(r.slice(i*2,i*2+2))
        total[i] += row.total
        return row
      })
      results[name] = {calls:r.length, perTick:summary(pairs), perCall:summary(r), samples:raw?r:undefined}
    }
    return {mode,threads,firstCallMs,firstDoneMs,ticks,methods:results,total:stats(total),verify:verify?.result}
  }
  return {get tick(){return tick}, start(){active=true}, finish, verify:verify?.result}
}
