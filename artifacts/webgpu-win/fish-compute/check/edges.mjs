// Replay the original JS trajectory on the CPU at the largest one-tick deltas.
import {school} from '../../fish/node/load.mjs'
import {scenario} from '../../fish/node/scenario.mjs'
const f=Math.fround
const hash=(x,y,z)=>(Math.imul(x,73856093)^Math.imul(y,19349663)^Math.imul(z,83492791))&32767
let tick
const step=school.School.prototype.step
school.School.prototype.step=function(...args) {
  step.apply(this,args)
  if(this.n!==8400) return
  const {sid,sx,sy,sz,start,parity,cfg,px,py,pz,len}=this
  if([55,163,241].includes(tick)) {
    for(let k=0;k<this.n;k++) {
      if((sid[k]+parity)&1) continue
      const x=sx[k],y=sy[k],z=sz[k]
      let nb=0
      search: for(let dz=-1;dz<=1;dz++) for(let dy=-1;dy<=1;dy++) for(let dx=-1;dx<=1;dx++) {
        const c=hash(Math.floor(x*2)+dx,Math.floor(y*2)+dy,Math.floor(z*2)+dz)
        for(let m=start[c];m<start[c+1];m++) {
          if(m===k) continue
          const a=sx[m]-x,b=sy[m]-y,d=sz[m]-z
          const d2=a*a+b*b+d*d
          const rounded=f(f(f(f(a)**2)+f(f(b)**2))+f(f(d)**2))
          if(Math.abs(d2-.25)<5e-8)
            console.log(JSON.stringify({tick,fish:sid[k],candidate:sid[m],nb,d2,rounded}))
          if(d2<=.25 && ++nb>=cfg.maxNb) break search
        }
      }
    }
  }
  if([90,176,341,405].includes(tick)) {
    for(let i=0;i<this.n;i++) for(const [axis,v] of [['x',px[i]],['y',py[i]],['z',pz[i]]]) {
      const cell=Math.floor(v*.625),rounded=Math.floor(f(v*.625))
      if(cell!==rounded) console.log(JSON.stringify({tick,fish:i,axis,v,cell,rounded,deposit:len[i]**2*.046875}))
    }
  }
}
const advance=scenario()
for(tick=-179;tick<=405;tick++) advance(tick-1)
