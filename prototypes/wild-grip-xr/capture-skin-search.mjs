// Capture the actual compact planes, hashed cells and ordered points from
// the game's skinning path in isolation, leaving the solver on its fallback.
import assert from 'node:assert/strict';
import {readFileSync, writeFileSync} from 'node:fs';
import {serialize} from 'node:v8';
import {MeatPage} from './wild-src/bridge.js';
import createMeat from './wild-src/wild-module.js';
import {host} from './wild-src/native.js';

const page=host(new MeatPage(null,{
  gpuHair:true,program(){},material(){},texture(){},text(){},freeTexture(){},
  freeMesh(){},mesh(){},draw(){return true}
}),{ticks:0});
let tasks=[];
page.skinPool={
  ready(){return true},
  search(heap,n,f,m,q,cap,...args){
    const sizes=[n*12,n*12,n*12,n*4,f*72,65537*4,m*4,q*4];
    tasks.push({n,f,m,q,cap,inputs:sizes.map((size,k)=>heap.slice(args[k],args[k]+size))});
    return -1;
  }
};
createMeat({arguments:[],wasmBinary:new Uint8Array(readFileSync('./wild-src/Meat.wasm')),page});
let held=false;
function point(x,y,down){
 if(down||held)page.pointer(1,down?held?0:1:2,x,y)
 held=down
}
for(let n=1;n<=210;++n){
    if(n>=5&&n<=9)point(656/1920,89/1080,n<=8)
    if(n>=50&&n<=85)point(.48,.34+Math.min(34,n-50)*.009,n<=84)
    if(n>=99&&n<=102)point(.595,.496,n<=101)
    if(n>=160&&n<=198)point(.48+.22*(n-160)/38,.50-.11*(n-160)/38,n<=197)
    page.step();await new Promise(r=>setTimeout(r,17));
}
console.log(tasks.length,page.xrMetrics);assert(tasks.length>0);
console.log(tasks.map(({n,f,m,q})=>[n,f,m,q]));
writeFileSync(process.argv[2],serialize(tasks));
