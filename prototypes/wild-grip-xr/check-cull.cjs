const fs=require('fs'),assert=require('node:assert/strict')
let code=fs.readFileSync('wild-src/draw.js','utf8')
const {meshBounds,visible}=Function(code.slice(code.indexOf('function meshBounds('),code.indexOf('export class WebGL2Renderer')) + 'return {meshBounds,visible}')();
let s=17; const rnd=()=>((s=Math.imul(s,1664525)+1013904223>>>0)/2**32)*4-2;
let total=0,culled=0;
for(let n=0;n<5000;n++){
 const v=new Float32Array(8*100)
 for(let i=0;i<v.length;i+=8){v[i]=rnd()*.1;v[i+1]=rnd()*.1;v[i+2]=rnd()*.1}
 const box=meshBounds(v),a=24,world=Float32Array.from({length:40},rnd),view=Float32Array.from({length:32},rnd)
 function transform(m,o,p){return [0,1,2,3].map(i=>p.reduce((c,x,j)=>c+x*m[o+i+j*4],0))}
 for(let o of [0,16]){
 const corners=[]
 for(let k=0;k<8;k++){
 const pos=box.slice(0,3).map((c,i)=>c+(k&(1<<i)?1:-1)*box[i+3])
 const [x,y,z,w]=transform(view,o,[...transform(world,a,[...pos,1]).slice(0,3),1])
 corners.push([w+x,w-x,w+y,w-y,z,w-z])
 }
 const ref=!corners[0].some((_,i)=>corners.every(c=>c[i]<-1e-4))
 assert.equal(visible(box,world,a,view,o),ref);total++;culled+=!ref
 }
}
console.log({total,culled})
