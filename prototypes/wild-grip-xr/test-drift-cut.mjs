// Deterministic cut. Hash the effective geometry after applying deltas,
// including slots that did not need a new upload at all.
import assert from 'node:assert/strict';
import {readFileSync,writeFileSync} from 'node:fs';
import {createHash} from 'node:crypto';
import {pathToFileURL} from 'node:url';
import {join} from 'node:path';
const base=process.argv[2]||'.', out=process.argv[3];
const root=pathToFileURL(join(base,'wild-src')+'/');
const {MeatPage}=await import(new URL('bridge.js',root));
const {default:createMeat}=await import(new URL('wild-module.js',root));
const {host}=await import(new URL('native.js',root));
const last=new Map(),labels=new Map(),materials=[],rows=[];
let bytes=0,matches=0,live=0,hash,text,parts;
const page=host(new MeatPage(null,{
  gpuHair:true,colorOnly:true,program(){},material(i,m){materials[i]=m.name},texture(){},
  text(i,s){labels.set(i,s)},freeTexture(i){labels.delete(i)},freeMesh(i){last.delete(i)},
  mesh(id,u){
    const prev=last.get(id), before=prev?.density===u.density?prev:null;
    const m={density:u.density};
    for(const f of ['vertices','indices','colors']){
      const v=u[f];
      if(v){
        bytes+=v.byteLength;
        m[f]=createHash('sha256').update(v).digest('hex');
        if(f==='vertices' && before?.[f]===m[f] && !u.indices&&!u.colors)matches+=v.byteLength;
      } else m[f]=before?.[f];
    }
    if(!u.tinted)m.colors=undefined;
    assert(m.vertices);
    last.set(id,m);
  },
  draw(s){
    const d=createHash('sha256');parts=0;
    for(const o of s.items){
      const name=materials[o.material];
      if(name!=='meat'&&name!=='skin')continue;
      const m=last.get(o.slot);
      assert(m);
      d.update(JSON.stringify([name,o.count,m]));
      d.update(new Uint8Array(s.transforms.buffer,s.transforms.byteOffset+o.worldOffset*4,64));
      parts++;
    }
    hash=d.digest('hex');
    text=s.runs.map(x=>labels.get(x.image)).join(' ');
    return true;
  }
}),{ticks:0});
let stamp=123456;
Object.defineProperty(performance,'now',{value:()=>stamp,configurable:true});
Date.now=()=>1800000000000+Math.floor(stamp);
page.xrHand=new Float32Array(21);
createMeat({arguments:[],wasmBinary:new Uint8Array(readFileSync(new URL('Meat.wasm',root))),page});
let held=false;
function point(x,y,down){
  if(down||held)page.pointer(1,down?held?0:1:2,x,y);
  held=down;
}
for(let n=1;n<=460;n++){
  if(n>=5&&n<=9)point(656/1920,89/1080,n<=8);
  if(n>=50&&n<=85)point(.48,.34+Math.min(34,n-50)*.009,n<=84);
  if(n>=99&&n<=102)point(.595,.496,n<=101);
  if(n>=160&&n<=198)point(.48+.22*(n-160)/38,.50-.11*(n-160)/38,n<=197);
  if(n>=235&&n<=286){
    const angle=Math.min(50,n-235)*Math.PI/25;
    point(.49+.040*Math.cos(angle),.50+.095*Math.sin(angle),n<=285);
  }
  if(n>=366&&n<=369)point(.36,.448,n<=368);
  stamp+=1000/72;
  bytes=matches=0;
  page.step();
  if(!live&&text.includes('切れた'))live=n;
  rows.push({n,bytes,matches,parts,hash});
}
assert(live>365&&rows[live-1].parts>0);
console.log(live,rows[live-1]);
writeFileSync(out,JSON.stringify({cut:live,rows}));
