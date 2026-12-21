import {make} from '/config.mjs'
import {ShadeGrid} from '/school.js'
import {advance,inputs} from '/measure/common.mjs'
import {stats} from '/site/measure.mjs'

function compare(ref,got) {
  if(ref.length!==got.length) throw Error('長さが異なります')
  let abs=0, rel=0, changed=0, zero=0
  for(let i=0;i<ref.length;i++) {
    const d = Math.abs(ref[i]-got[i])
    if(!Number.isFinite(d)) throw Error('非有限値 '+i)
    if(!d) continue
    changed++
    abs=Math.max(abs,d)
    if(ref[i]===0) zero++
    else rel=Math.max(rel,d/Math.abs(ref[i]))
  }
  return {abs,rel,changed,zero}
}
function delta(ref,got) {
  const out={}
  for(const name of Object.keys(ref)) {
    if(ArrayBuffer.isView(ref[name])) out[name]=compare(ref[name],got[name])
  }
  for(const name of ['centroid','guide','guideVel','heading'])
    out[name]=compare(ref[name].toArray(),got[name].toArray())
  out.parity=compare([ref.parity],[got.parity])
  return out
}
function positions(s) {
  return {n:s.n,px:s.px.slice(),py:s.py.slice(),pz:s.pz.slice(),centroid:s.centroid.clone()}
}
function spread(s) {
  const c=s.centroid
  let sum=0
  for(let i=0;i<s.n;i++)
    sum+=(s.px[i]-c.x)**2+(s.py[i]-c.y)**2+(s.pz[i]-c.z)**2
  return Math.sqrt(sum/s.n)
}
function distances(a,b) {
  const list=[]
  for(let i=0;i<a.n;i++)
    list.push(Math.hypot(a.px[i]-b.px[i],a.py[i]-b.py[i],a.pz[i]-b.pz[i]))
  if(!list.every(Number.isFinite)) throw Error('位置差が非有限です')
  const {median,p95,max}=stats(list)
  return {median,p95,max,centroid:a.centroid.distanceTo(b.centroid),spread:spread(b)-spread(a),
    referenceSpread:spread(a),referenceCenter:a.centroid.toArray(),otherCenter:b.centroid.toArray()}
}
export async function run(gpu) {
  const ref=make(), one=make(), stream=make(), g=new ShadeGrid()
  for(let i=-180;i<0;i++) advance(ref,g,inputs(ref,1/30,14+i/30))
  const single=gpu.create(one,true), continuous=gpu.create(stream,true)
  continuous.rows.forEach((row,j)=>{
    row.upload(ref[j])
    stream[j].centroid.copy(ref[j].centroid)
  })
  const steps=[], series=[]
  let t=14
  for(let tick=1;tick<=600;tick++) {
    t+=1/60
    const record=tick%64===0 || tick===600
    const last=record && stream.map(positions)
    const args=inputs(ref,1/60,t), own=inputs(stream,1/60,t)
    single.rows.forEach((row,j)=>row.upload(ref[j]))
    const sync=single.tick(args)
    const next=continuous.tick(own)
    advance(ref,g,args)
    await Promise.all([sync,next])
    steps.push({tick,big:delta(ref[0],one[0]),small:delta(ref[1],one[1]),acc:compare(g.acc,single.shade)})
    if(record) {
      const point={tick}
      for(const [j,key] of ['big','small'].entries()) {
        point[key]={current:distances(ref[j],stream[j]),lag:distances(ref[j],last[j]),
          motion:distances(stream[j],last[j])}
      }
      series.push(point)
      console.log('照合',tick,point.big.current.p95,point.small.current.p95)
    }
  }
  return {initial:180,ticks:steps.length,steps,series}
}
