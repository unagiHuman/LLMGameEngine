import {stats} from '/site/measure.mjs'
export const status = ()=>({visibilityState:document.visibilityState,hasFocus:document.hasFocus()})
export const summary = rows=>Object.fromEntries(Object.keys(rows[0]).map(k=>[k,stats(rows.map(r=>r[k]))]))
export function inputs(schools,dt,t) {
  const [b,s] = schools
  const c = b.centroid
  const f = s ? c.clone().multiplyScalar(.55).addScaledVector(s.centroid,.45) : c
  const cam = {x:f.x-8+Math.sin(t*.05)*.8,y:-8.4+Math.sin(t*.07)*.25,z:f.z+7.5}
  return [[dt,t,cam,[]],[dt,t,cam,[{x:c.x,y:c.y,z:c.z,r:6,w:1.5}]]]
}
export function advance(schools,g,args) {
  schools.forEach((s,i)=>s.step(...args[i]))
  g.clear()
  for(const s of schools) s.deposit(g)
  for(const s of schools) s.write(g,args[0][0])
}
