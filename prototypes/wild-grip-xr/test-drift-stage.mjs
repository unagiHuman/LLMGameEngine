import {readFileSync} from 'node:fs';
import assert from 'node:assert/strict';
// Exercise the real commit ordering with a controllable, one-reply queue.
const src=readFileSync(new URL('./wild-src/async-page.js',import.meta.url),'utf8');
const trace=[],sent=[];
let receive,next,stops=0;
const spawn=()=>({peers:[],stop(){stops++}});
const engine={
  createSimulation(worker,{apply}){
    receive=apply;
    return {
      start(){apply({commands:[],frame:0,stats:{ticks:1,sent:1}},0);},
      begin(now){
        if(next){const obj=next;next=undefined;apply(obj,obj.stats.ticks,0,now)}
        return {ready:true,due:true,phase:1,ageMs:0};
      },
      submit(x){sent.push(x);return true;},stop(){stops++}
    };
  }
};
const factory=Function('thermalPeer','skinPeers','EngineXR','Worker','url',
  src.slice(src.indexOf('export async')).replace('export async','async').replaceAll('import.meta.url','url')+';return asyncPage;');
const run=factory(spawn,spawn,engine,class{},import.meta.url);
const port={
  beginSnapshot(id){trace.push('begin'+id);},
  stageCut(cmd){cmd[0][0]='adoptMesh';trace.push('stage');return 200;},
  mesh(n){trace.push('mesh'+n);},adoptMesh(n){trace.push('commit'+n);},
  draw(id){trace.push('draw'+id);}
};
const stats={};
const page=await run(port,stats,new Uint8Array(4),new ArrayBuffer(4),36);
const reply=(ticks,owner=0)=>({commands:[['mesh',ticks,{}]],frame:ticks,recycle:new ArrayBuffer(128),
  stats:{ticks,sent:ticks*9000000,xrGrip:[owner]}});
assert.equal(stats.ticks,1);
const pending=next=reply(2);
page.begin(10);page.pointer(1,1,.2,.3);page.step();
assert.equal(sent.length,0);assert.equal(stats.ticks,1);
assert.deepEqual(trace,['begin0','stage']);
page.begin(24);page.pointer(1,2,.2,.3);page.step();
assert.deepEqual(trace.slice(-3),['begin2','commit2','draw2']);
assert.equal(sent.length,1);assert.equal(sent[0].recycle,pending.recycle);
assert.deepEqual(sent[0].events.map(x=>x[2]),[1,2]);
next=reply(3,1);page.begin(38);page.step();
next=reply(4);page.begin(52);page.step();
assert.equal(stats.stagedCuts,1);
assert.equal(stats.ticks,4);
next=reply(5);page.begin(66);page.stop();
assert.equal(stats.ticks,5);assert.equal(stops,3);
assert.equal(stats.stagedCuts,2);
console.log('Staged snapshot ownership, input edges, grips, release and shutdown passed.');
