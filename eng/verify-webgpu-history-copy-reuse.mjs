import assert from 'node:assert/strict';
import {initializeHistoryStorage,resetHistoryStorage,planHistoryCopies,encodeHistoryCopies,commitHistoryCopies}
  from '../src/Engine.Rendering.WebGpu/webgpu-history-copy-reuse.mjs';
import {readPassTimings} from '../src/Engine.Rendering.WebGpu/webgpu-measurement.mjs';

// CPU doubles model command ordering, byte copies and pointer ownership only.
// No adapter, shader compiler, GPU execution or speed measurement is used.
class Buffer{
  constructor(name,size=256){this.name=name;this.size=size;this.bytes=new Uint8Array(size);this.destroyCount=0;}
  destroy(){this.destroyCount++;}
}
function fixture(count=1){
  const source={id:'field',width:4,height:4,channels:4,bytes:256,lifetime:'Retained',front:new Buffer('accepted'),back:new Buffer('candidate')};
  const histories=Array.from({length:count},(_,i)=>({id:'old-'+i,history:true,width:4,height:4,channels:4,bytes:256,
    definition:{source:'field',initial:[i+1,0,0,0]},front:new Buffer('history-'+i+'-accepted'),back:new Buffer('history-'+i+'-candidate')}));
  const owner={resources:new Map([[source.id,source],...histories.map(h=>[h.id,h])]),histories,owned:new Set([source.front,source.back,...histories.flatMap(h=>[h.front,h.back])]),disposed:false,reusedResources:new Set(),currentCalls:0,
    current(id){this.currentCalls++;const r=this.resources.get(id);if(!r)throw Error('unknown source');return r.history?r.initial||r.front:this.reusedResources.has(id)?r.front:r.back;}};
  histories.forEach(initializeHistoryStorage);
  return {owner,source,h:histories[0],histories};
}
function encoder(){
  const events=[],actions=[];return {events,actions,
    beginComputePass(descriptor){events.push({kind:'marker',descriptor});return {end(){}};},
    copyBufferToBuffer(source,from,destination,to,bytes){events.push({kind:'copy',source,destination,bytes});actions.push(()=>destination.bytes.set(source.bytes.subarray(from,from+bytes),to));},
    execute(){actions.forEach(action=>action());}};
}
const swap=resource=>{[resource.front,resource.back]=[resource.back,resource.front];};
const fill=(buffer,value)=>buffer.bytes.fill(value);
const equal=(a,b)=>assert.deepEqual(a.bytes,b.bytes);
const pointerSnapshot=owner=>owner.histories.map(h=>({h,front:h.front,back:h.back,frontBytes:h.front.bytes.slice()}));
const held=(snapshot)=>snapshot.forEach(({h,front,back,frontBytes})=>{assert.equal(h.front,front);assert.equal(h.back,back);assert.deepEqual(front.bytes,frontBytes);});
function accept(f,enabled=true){const plan=planHistoryCopies(f.owner,enabled),e=encoder();encodeHistoryCopies(f.owner,e,plan);e.execute();if(!f.owner.reusedResources.has(f.source.id))swap(f.source);commitHistoryCopies(plan);return {plan,e};}
const checks=[];
function check(name,action){action();checks.push({name,passed:true});}

check('initialization-records-two-dedicated-allocations-once',()=>{
  const f=fixture(),storage=f.h.historyStorage;assert.equal(initializeHistoryStorage(f.h),storage);assert.ok(Object.isFrozen(storage.buffers));
  accept(f);assert.equal(initializeHistoryStorage(f.h),storage);assert.ok(!storage.buffers.includes(f.h.front));
});
check('plan-captures-candidate-without-changing-owner',()=>{
  const f=fixture(),before=pointerSnapshot(f.owner),front=f.source.front,back=f.source.back,owned=[...f.owner.owned];
  const plan=planHistoryCopies(f.owner);held(before);assert.equal(f.source.front,front);assert.equal(f.source.back,back);assert.deepEqual([...f.owner.owned],owned);
  assert.equal(plan.entries[0].sourceBuffer,back);assert.equal(plan.entries[0].destination,null);assert.equal(plan.entries[0].mode,'source-reference');
  assert.ok(Object.isFrozen(plan)&&Object.isFrozen(plan.entries)&&Object.isFrozen(plan.entries[0]));
});
check('normal-reference-frame-has-no-extra-GPU-command-or-allocation',()=>{
  const f=fixture(),owned=f.owner.owned.size;fill(f.source.back,13);const {plan,e}=accept(f);
  assert.equal(e.events.length,0);assert.equal(f.h.front,f.source.front);assert.ok(f.h.historyStorage.buffers.includes(f.h.back));
  assert.equal(f.owner.owned.size,owned);assert.equal(plan.observation.savedCopyBytes,256);assert.equal(plan.observation.copyBytes,0);
});
check('reference-front-stays-stable-while-next-source-candidate-is-written',()=>{
  const f=fixture();fill(f.source.back,17);accept(f);const old=f.h.front;fill(f.source.back,29);assert.equal(old.bytes[0],17);
  accept(f);assert.equal(f.h.front,f.source.front);assert.equal(f.h.front.bytes[0],29);assert.notEqual(f.h.front,old);assert.notEqual(f.h.back,old);
});
check('disabled-copy-preserves-all-float-bits-and-private-storage',()=>{
  const f=fixture(),words=new Uint32Array(f.source.back.bytes.buffer);words.set([0,0x80000000,0x3f800000,0x7fc00000,0x7f800000]);
  const {plan,e}=accept(f,false);equal(f.h.front,f.source.front);assert.ok(f.h.historyStorage.buffers.includes(f.h.front)&&f.h.historyStorage.buffers.includes(f.h.back));
  assert.equal(e.events.length,1);assert.equal(plan.entries[0].reason,'disabled');assert.equal(plan.observation.copyBytes,256);assert.equal(plan.observation.savedCopyBytes,0);
});
check('multiple-history-same-source-share-accepted-front-but-private-backs',()=>{
  const f=fixture(2);fill(f.source.back,31);const {plan}=accept(f);assert.equal(plan.observation.referenceCount,2);assert.equal(plan.observation.referenceBytes,512);
  assert.equal(f.histories[0].front,f.histories[1].front);assert.notEqual(f.histories[0].back,f.histories[1].back);
  assert.equal(f.owner.owned.size,6);
});
check('WhenInputsChange-captures-accepted-front-and-keeps-it-on-commit',()=>{
  const f=fixture();fill(f.source.back,41);accept(f);f.owner.reusedResources.add('field');const sourceFront=f.source.front;
  const {plan,e}=accept(f);assert.equal(plan.entries[0].sourceBuffer,sourceFront);assert.equal(f.h.front,sourceFront);assert.equal(f.source.front,sourceFront);assert.equal(e.events.length,0);
});
check('WhenInputsChange-copy-fallback-reads-current-front',()=>{
  const f=fixture();fill(f.source.front,43);fill(f.source.back,99);f.owner.reusedResources.add('field');accept(f,false);assert.equal(f.h.front.bytes[0],43);
});
check('nonMotion-reset-writes-only-dedicated-buffers-not-source-or-peer',()=>{
  const f=fixture(2);fill(f.source.back,47);accept(f);const accepted=f.source.front,peer=f.histories[1].front,heldBytes=accepted.bytes.slice();
  resetHistoryStorage(f.h);f.h.historyStorage.buffers.forEach(buffer=>fill(buffer,0));
  assert.deepEqual(accepted.bytes,heldBytes);assert.equal(f.source.front,accepted);assert.equal(f.histories[1].front,peer);assert.equal(peer.bytes[0],47);
  assert.equal(f.h.front,f.h.historyStorage.buffers[0]);assert.equal(f.h.back,f.h.historyStorage.buffers[1]);
});
check('Motion-private-seed-does-not-change-reference-or-enter-storage',()=>{
  const f=fixture();fill(f.source.back,53);accept(f);const front=f.h.front,seed=new Buffer('private-seed');f.h.initial=seed;
  assert.equal(f.owner.current(f.h.id),seed);fill(f.source.back,59);const plan=planHistoryCopies(f.owner);assert.equal(plan.entries[0].sourceBuffer,f.source.back);
  assert.equal(f.h.front,front);assert.ok(!f.h.historyStorage.buffers.includes(seed));delete f.h.initial;const e=encoder();encodeHistoryCopies(f.owner,e,plan);swap(f.source);commitHistoryCopies(plan);assert.equal(f.h.front.bytes[0],59);
});
check('late-failed-reference-plan-keeps-all-fronts-then-retry-commits',()=>{
  const f=fixture(2);fill(f.source.back,61);accept(f);const before=pointerSnapshot(f.owner),sourceFront=f.source.front;
  fill(f.source.back,67);const failed=planHistoryCopies(f.owner),e=encoder();encodeHistoryCopies(f.owner,e,failed);e.execute(); // No CPU commit after simulated failed scope.
  held(before);assert.equal(f.source.front,sourceFront);fill(f.source.back,71);accept(f);assert.equal(f.h.front.bytes[0],71);assert.equal(f.histories[1].front,f.h.front);
});
check('late-failed-copy-changes-candidate-only-then-retry-copies-new-bytes',()=>{
  const f=fixture();fill(f.source.back,73);accept(f,false);const before=pointerSnapshot(f.owner);
  fill(f.source.back,79);const failed=planHistoryCopies(f.owner,false),e=encoder();encodeHistoryCopies(f.owner,e,failed);e.execute();held(before);
  fill(f.source.back,83);accept(f,false);assert.equal(f.h.front.bytes[0],83);equal(f.h.front,f.source.front);
});
check('fallback-after-reference-never-swaps-borrowed-front-into-back',()=>{
  const f=fixture();fill(f.source.back,89);accept(f);const borrowed=f.h.front;fill(f.source.back,97);
  const {plan}=accept(f,false);assert.equal(plan.entries[0].destination,f.h.front);assert.ok(f.h.historyStorage.buffers.includes(f.h.back));assert.notEqual(f.h.back,borrowed);
  accept(f,true);accept(f,false);assert.ok(f.h.historyStorage.buffers.includes(f.h.front)&&f.h.historyStorage.buffers.includes(f.h.back));
});
check('mixed-copy-and-reference-commit-publishes-all-prepared-pointers',()=>{
  const f=fixture(2),second={id:'other',...f.source,front:new Buffer('other-front'),back:new Buffer('other-back'),lifetime:'FrameTransient'};
  f.owner.resources.set('other',second);f.owner.owned.add(second.front);f.owner.owned.add(second.back);f.histories[1].definition.source='other';fill(f.source.back,101);fill(second.back,103);
  const plan=planHistoryCopies(f.owner),e=encoder();encodeHistoryCopies(f.owner,e,plan);e.execute();swap(f.source);swap(second);commitHistoryCopies(plan);
  assert.equal(f.h.front,f.source.front);assert.equal(f.histories[1].front.bytes[0],103);assert.ok(f.histories[1].historyStorage.buffers.includes(f.histories[1].back));
  assert.equal(plan.observation.copyCount,1);assert.equal(plan.observation.referenceCount,1);
});
const exclusions=[
  ['source-is-history',f=>{f.source.history=true;}],
  ['source-not-retained',f=>{f.source.lifetime='FrameTransient';}],
  ['source-not-dedicated',f=>{f.source.front=f.source.back;}],
  ['source-shape-mismatch',f=>{f.source.width=8;}],
  ['source-shape-mismatch/channels',f=>{f.source.channels=2;}],
  ['source-shape-mismatch/bytes',f=>{f.source.bytes=128;}],
  ['source-current-not-front-or-back',f=>{f.owner.current=()=>new Buffer('foreign-current');}],
  ['source-unowned',f=>{f.owner.owned.delete(f.source.front);}],
  ['history-storage-unowned',f=>{f.owner.owned.delete(f.h.front);}],
  ['storage-overlap',f=>{f.source.front=f.histories[1].historyStorage.buffers[0];}],
  ['source-resource-overlap',f=>{f.owner.resources.set('other',{...f.source,id:'other'});}]
];
for(const [name,change] of exclusions)check('static-exclusion/'+name,()=>{
  const f=fixture(2);change(f);const before=pointerSnapshot(f.owner),plan=planHistoryCopies(f.owner);held(before);
  assert.equal(plan.entries[0].mode,'copy');assert.equal(plan.entries[0].reason,name.split('/')[0]);assert.equal(plan.entries[0].destination,f.h.back);
});
check('unknown-source-does-not-weaken-existing-resource-error',()=>{const f=fixture();f.h.definition.source='unknown';assert.throws(()=>planHistoryCopies(f.owner),/unknown source/);});
check('invalid-History-candidate-cannot-be-a-borrowed-source',()=>{const f=fixture();f.h.back=f.source.back;assert.throws(()=>planHistoryCopies(f.owner),/History state/);});
check('copy-self-overlap-is-rejected-before-any-command',()=>{const f=fixture();f.source.back=f.h.back;assert.throws(()=>planHistoryCopies(f.owner),/copy source\/destination overlap/);});
check('duplicate-History-and-shared-private-storage-are-rejected',()=>{
  const f=fixture();f.owner.histories.push(f.h);assert.throws(()=>planHistoryCopies(f.owner),/shared dedicated/);
  const g=fixture(2);g.histories[1].historyStorage=g.h.historyStorage;assert.throws(()=>planHistoryCopies(g.owner),/shared dedicated/);
});
check('failed-later-entry-plan-does-not-partially-change-earlier-History',()=>{
  const f=fixture(2),before=pointerSnapshot(f.owner);f.histories[1].channels=2;assert.throws(()=>planHistoryCopies(f.owner),/History state/);held(before);
});
check('plan-is-captured-once-and-encode-does-not-requery-current',()=>{
  const f=fixture(),plan=planHistoryCopies(f.owner,false),calls=f.owner.currentCalls;f.owner.current=()=>{throw Error('must not requery');};
  const e=encoder();encodeHistoryCopies(f.owner,e,plan);assert.equal(f.owner.currentCalls,calls);assert.equal(e.events[0].source,plan.entries[0].sourceBuffer);
});
check('encode-rejects-reset-stale-and-foreign-plan-before-commands',()=>{
  const f=fixture();accept(f);const plan=planHistoryCopies(f.owner),e=encoder();resetHistoryStorage(f.h);assert.throws(()=>encodeHistoryCopies(f.owner,e,plan),/History changed/);assert.equal(e.events.length,0);
  const g=fixture(),other=fixture(),p=planHistoryCopies(g.owner);assert.throws(()=>encodeHistoryCopies(other.owner,e,p),/foreign plan/);assert.equal(e.events.length,0);
});
check('success-commit-is-prepared-assignments-only-after-source-swaps',()=>{
  const f=fixture(),plan=planHistoryCopies(f.owner),sourceBuffer=f.source.back;swap(f.source);
  f.owner.current=()=>{throw Error('commit queried current');};f.owner.owned.has=()=>{throw Error('commit queried ownership');};f.owner.resources.get=()=>{throw Error('commit queried resource');};
  commitHistoryCopies(plan);assert.equal(f.h.front,sourceBuffer);assert.ok(f.h.historyStorage.buffers.includes(f.h.back));
});
check('diagnostic-span-wraps-copies-with-two-queries-and-is-not-legacy',()=>{
  const f=fixture(),plan=planHistoryCopies(f.owner,false),e=encoder(),timing={index:0,count:8,query:{},passes:[]};encodeHistoryCopies(f.owner,e,plan,timing);
  assert.deepEqual(e.events.map(event=>event.kind),['marker','copy','marker']);assert.equal(timing.index,2);assert.equal(timing.passes.length,1);assert.equal(timing.passes[0].legacy,false);
  assert.equal(e.events[0].descriptor.timestampWrites.beginningOfPassWriteIndex,0);assert.equal(e.events[0].descriptor.timestampWrites.endOfPassWriteIndex,undefined);
  assert.equal(e.events[2].descriptor.timestampWrites.endOfPassWriteIndex,1);assert.equal(e.events[2].descriptor.timestampWrites.beginningOfPassWriteIndex,undefined);
  const result=readPassTimings(timing,[10n,210n]);assert.equal(result[0].category,'history-copy');assert.equal(result[0].milliseconds,.0002);
});
check('reference-only-diagnostic-span-and-no-timing-default-are-distinct',()=>{
  const f=fixture(),p=planHistoryCopies(f.owner),e=encoder(),t={index:0,count:8,query:{},passes:[]};encodeHistoryCopies(f.owner,e,p,t);assert.deepEqual(e.events.map(event=>event.kind),['marker','marker']);
  const normal=encoder();encodeHistoryCopies(f.owner,normal,p);assert.equal(normal.events.length,0);
});
check('timestamp-capacity-failure-precedes-markers-and-copies',()=>{
  const f=fixture(),e=encoder();assert.throws(()=>encodeHistoryCopies(f.owner,e,planHistoryCopies(f.owner,false),{index:8,count:8,query:{},passes:[]}),/TIMESTAMP_CAPACITY/);assert.equal(e.events.length,0);
});
check('fresh-owner-Scene-exchange-never-borrows-previous-owner-buffer',()=>{
  const previous=fixture(),candidate=fixture();accept(previous);accept(candidate);assert.notEqual(candidate.h.front,previous.h.front);assert.ok(candidate.owner.owned.has(candidate.h.front));assert.ok(!candidate.owner.owned.has(previous.h.front));
});
check('owner-disposal-destroys-original-allocations-once-with-alias-deduplication',()=>{
  const f=fixture(2);accept(f);const allocated=[...f.owner.owned];assert.equal(allocated.length,6);f.owner.disposed=true;for(const buffer of f.owner.owned)buffer.destroy();f.owner.owned.clear();
  assert.ok(allocated.every(buffer=>buffer.destroyCount===1));assert.throws(()=>planHistoryCopies(f.owner),/Owner/);
});
check('invalid-settings-and-nonfinite-History-shapes-are-rejected',()=>{
  const f=fixture();for(const enabled of [0,null,'true'])assert.throws(()=>planHistoryCopies(f.owner,enabled),/settings/);
  for(const [key,value] of [['width',NaN],['height',Infinity],['bytes',Infinity],['bytes',255],['channels',1]]){const g=fixture();g.h[key]=value;assert.throws(()=>planHistoryCopies(g.owner),/History state/);}
});
check('invalid-initial-storage-is-rejected-and-empty-plan-is-safe',()=>{
  for(const h of [{history:false,front:{},back:{}},{history:true,front:{},back:null},{history:true,front:null,back:{} }])assert.throws(()=>initializeHistoryStorage(h),/initial History/);
  const same={};assert.throws(()=>initializeHistoryStorage({history:true,front:same,back:same}),/initial History/);
  const f=fixture(0),plan=planHistoryCopies(f.owner),e=encoder();encodeHistoryCopies(f.owner,e,plan);commitHistoryCopies(plan);assert.equal(plan.observation.historyCount,0);assert.equal(e.events.length,0);
});
assert.equal(new Set(checks.map(check=>check.name)).size,checks.length);
console.log(JSON.stringify({status:'passed',scope:'CPU-only actual helper byte copies, captured buffer identities, reset/failure/retry, bounded original ownership and diagnostic command ordering; no GPU equivalence or performance claim.',checkCount:checks.length,passedCount:checks.length,checks},null,2));
