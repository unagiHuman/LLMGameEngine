import assert from 'node:assert/strict';
import {FramePreparationCache} from '../src/Engine.Rendering.WebGpu/webgpu-frame-preparation.mjs';

// Deterministic CPU doubles. No adapter, browser, shader compiler, or GPU is used.
class Buffer{constructor(size=64){this.size=size;this.value=0;}}
class Sampler{}
class View{constructor(texture,descriptor){this.texture=texture;this.descriptor=descriptor;}}
class Texture{calls=0;createView(descriptor){this.calls++;return new View(this,descriptor);}}
class Layout{}
class Pipeline{calls=0;getBindGroupLayout(index){this.calls++;if(!Number.isInteger(index)||index<0||index>3)throw new Error('native-index');return new Layout();}}
class Device{
  calls=0;fail=false;
  createBindGroup(descriptor){
    this.calls++;if(this.fail){this.fail=false;throw new Error('native-creation');}
    const used=new Set();
    for(const entry of descriptor.entries){
      if(!Number.isSafeInteger(entry.binding)||entry.binding<0||entry.binding>0xffffffff||used.has(entry.binding))throw new Error('native-binding');
      used.add(entry.binding);
      if(entry.resource?.buffer){
        const {buffer,offset=0,size=buffer.size-offset}=entry.resource;
        if(!Number.isSafeInteger(offset)||offset<0||offset%4||!Number.isSafeInteger(size)||size<=0||size%4||offset+size>buffer.size)throw new Error('native-range');
      }
    }
    return {device:this,descriptor,serial:this.calls};
  }
}
const checks=[];
function check(name,action){action();checks.push({name,passed:true});}
const binding=(buffer,offset,size)=>({binding:0,resource:{buffer,...(offset===undefined?{}:{offset}),...(size===undefined?{}:{size})}});
const cache=new FramePreparationCache(),device=new Device(),layout=new Layout(),buffer=new Buffer(),sampler=new Sampler(),texture=new Texture(),view=cache.textureView(texture);

check('same-complete-bindings-hit',()=>{
  const a=cache.bindGroup(device,layout,[binding(buffer),{binding:1,resource:sampler},{binding:2,resource:view}],'first');
  const b=cache.bindGroup(device,layout,[{binding:2,resource:view},{binding:1,resource:sampler},binding(buffer,0)],'later');
  assert.equal(a,b);assert.equal(a.descriptor.label,'first');assert.equal(device.calls,1);
});
check('device-and-layout-identity-invalidate',()=>{
  const entries=[binding(buffer)],a=cache.bindGroup(device,layout,entries);
  assert.notEqual(a,cache.bindGroup(new Device(),layout,entries));assert.notEqual(a,cache.bindGroup(device,new Layout(),entries));
});
check('empty-bind-group-key-is-distinct',()=>{
  const c=new FramePreparationCache(),d=new Device(),l=new Layout(),empty=c.bindGroup(d,l,[]),filled=c.bindGroup(d,l,[binding(buffer)]);
  assert.equal(empty,c.bindGroup(d,l,[]));assert.equal(filled,c.bindGroup(d,l,[binding(buffer)]));assert.notEqual(empty,filled);assert.equal(d.calls,2);
});
check('front-back-identity-is-preserved',()=>{
  const front=new Buffer(),back=new Buffer(),a=cache.bindGroup(device,layout,[binding(front)]),b=cache.bindGroup(device,layout,[binding(back)]);
  assert.notEqual(a,b);assert.equal(a,cache.bindGroup(device,layout,[binding(front)]));
});
check('offset-size-and-default-size-invalidate',()=>{
  const a=cache.bindGroup(device,layout,[binding(buffer)]),b=cache.bindGroup(device,layout,[binding(buffer,0,64)]),c=cache.bindGroup(device,layout,[binding(buffer,4,60)]);
  assert.notEqual(a,b);assert.notEqual(b,c);assert.equal(c,cache.bindGroup(device,layout,[binding(buffer,4,60)]));
});
check('sampler-and-view-identity-invalidate',()=>{
  const a=cache.bindGroup(device,layout,[{binding:0,resource:sampler},{binding:1,resource:view}]);
  assert.notEqual(a,cache.bindGroup(device,layout,[{binding:0,resource:new Sampler()},{binding:1,resource:view}]));
  assert.notEqual(a,cache.bindGroup(device,layout,[{binding:0,resource:sampler},{binding:1,resource:texture.createView()}]));
});
check('resource-contents-remain-live',()=>{
  const a=cache.bindGroup(device,layout,[binding(buffer)]);buffer.value=42;
  assert.equal(a,cache.bindGroup(device,layout,[binding(buffer)]));assert.equal(a.descriptor.entries[0].resource.buffer.value,42);
});
check('finite-input-guard-still-runs-on-warm-bindings',()=>{
  let guarded=0;
  const draw=value=>{guarded++;if(!Number.isFinite(value))throw new Error('finite-input');buffer.value=value;return cache.bindGroup(device,layout,[binding(buffer)]);};
  const a=draw(1);assert.equal(a,draw(2));assert.throws(()=>draw(NaN),/finite-input/);assert.throws(()=>draw(Infinity),/finite-input/);assert.equal(guarded,4);
});
check('duplicate-binding-never-hits',()=>{
  const before=device.calls,nodes=cache.inspect().trieNodes,entries=[binding(buffer),binding(buffer)];
  assert.throws(()=>cache.bindGroup(device,layout,entries),/native-binding/);assert.throws(()=>cache.bindGroup(device,layout,entries),/native-binding/);
  assert.equal(device.calls,before+2);assert.equal(cache.inspect().trieNodes,nodes);
});
for(const invalid of [NaN,Infinity,-1,0.5,0x100000000])check('unsafe-binding-native/'+String(invalid),()=>{
  const before=device.calls,nodes=cache.inspect().trieNodes;
  assert.throws(()=>cache.bindGroup(device,layout,[{binding:invalid,resource:{buffer}}]),/native-binding/);
  assert.throws(()=>cache.bindGroup(device,layout,[{binding:invalid,resource:{buffer}}]),/native-binding/);
  assert.equal(device.calls,before+2);assert.equal(cache.inspect().trieNodes,nodes);
});
for(const offset of [NaN,Infinity,-4,1,68])check('unsafe-offset-native/'+String(offset),()=>{
  const before=device.calls;assert.throws(()=>cache.bindGroup(device,layout,[binding(buffer,offset,4)]),/native-range/);
  assert.throws(()=>cache.bindGroup(device,layout,[binding(buffer,offset,4)]),/native-range/);assert.equal(device.calls,before+2);
});
for(const size of [NaN,Infinity,-4,0,3,68])check('unsafe-size-native/'+String(size),()=>{
  const before=device.calls;assert.throws(()=>cache.bindGroup(device,layout,[binding(buffer,0,size)]),/native-range/);
  assert.throws(()=>cache.bindGroup(device,layout,[binding(buffer,0,size)]),/native-range/);assert.equal(device.calls,before+2);
});
check('extra-descriptor-fields-uncached',()=>{
  const entries=[{binding:0,resource:{buffer,offset:0,size:64,extra:true}}],before=device.calls;
  assert.notEqual(cache.bindGroup(device,layout,entries),cache.bindGroup(device,layout,entries));assert.equal(device.calls,before+2);
});
check('extra-entry-fields-uncached',()=>{
  const entries=[{...binding(buffer),extra:true}],before=device.calls;
  assert.notEqual(cache.bindGroup(device,layout,entries),cache.bindGroup(device,layout,entries));assert.equal(device.calls,before+2);
});
check('accessor-descriptors-forward-to-native',()=>{
  let reads=0;const entry={resource:{buffer}};Object.defineProperty(entry,'binding',{get(){reads++;return 0;},enumerable:true});
  const before=device.calls;assert.notEqual(cache.bindGroup(device,layout,[entry]),cache.bindGroup(device,layout,[entry]));assert.equal(device.calls,before+2);assert.ok(reads>0);
});
check('inherited-buffer-descriptor-uncached',()=>{
  class Descriptor{get buffer(){return buffer;}}
  const entries=[{binding:0,resource:new Descriptor()}],before=device.calls;
  assert.notEqual(cache.bindGroup(device,layout,entries),cache.bindGroup(device,layout,entries));assert.equal(device.calls,before+2);
});
check('proxy-introspection-native-fallback',()=>{
  const resource=new Proxy({buffer},{ownKeys(){throw new Error('introspection');}}),d=new Device(),entries=[{binding:0,resource}];
  assert.notEqual(cache.bindGroup(d,layout,entries),cache.bindGroup(d,layout,entries));assert.equal(d.calls,2);
});
check('plain-opaque-resource-is-native-fallback',()=>{
  const d=new Device(),entries=[{binding:0,resource:{label:'not-a-known-gpu-object'}}],before=cache.inspect().trieNodes;
  assert.notEqual(cache.bindGroup(d,layout,entries),cache.bindGroup(d,layout,entries));assert.equal(d.calls,2);assert.equal(cache.inspect().trieNodes,before);
});
check('oversized-binding-list-native-fallback',()=>{
  const d=new Device(),entries=Array.from({length:65},(_,binding)=>({binding,resource:{buffer}})),before=cache.inspect().trieNodes;
  assert.notEqual(cache.bindGroup(d,layout,entries),cache.bindGroup(d,layout,entries));assert.equal(d.calls,2);assert.equal(cache.inspect().trieNodes,before);
});
check('throwing-native-create-leaves-no-trie-record',()=>{
  const isolated=new FramePreparationCache(),d=new Device();d.fail=true;
  assert.throws(()=>isolated.bindGroup(d,layout,[binding(buffer)]),/native-creation/);assert.equal(isolated.inspect().trieNodes,1);assert.equal(isolated.inspect().bindGroups,0);
  const group=isolated.bindGroup(d,layout,[binding(buffer)]);assert.equal(group,isolated.bindGroup(d,layout,[binding(buffer)]));assert.equal(d.calls,2);
});
check('asynchronous-validity-needs-owner-reset',()=>{
  const c=new FramePreparationCache(),d=new Device();let invalid=true;
  const create=d.createBindGroup.bind(d);d.createBindGroup=descriptor=>({...create(descriptor),invalid});
  const first=c.bindGroup(d,layout,[binding(buffer)]);assert.equal(first.invalid,true);
  invalid=false;assert.equal(first,c.bindGroup(d,layout,[binding(buffer)]));
  c.reset();assert.equal(c.bindGroup(d,layout,[binding(buffer)]).invalid,false);assert.equal(d.calls,2);
});
check('bind-group-lru-keeps-recent-entry',()=>{
  const c=new FramePreparationCache({maxBindGroups:2}),d=new Device(),a=new Buffer(),b=new Buffer(),third=new Buffer();
  const ga=c.bindGroup(d,layout,[binding(a)]),gb=c.bindGroup(d,layout,[binding(b)]);assert.equal(ga,c.bindGroup(d,layout,[binding(a)]));
  c.bindGroup(d,layout,[binding(third)]);assert.equal(ga,c.bindGroup(d,layout,[binding(a)]));assert.notEqual(gb,c.bindGroup(d,layout,[binding(b)]));assert.equal(c.inspect().bindGroups,2);
});
check('lru-prunes-layout-device-and-resource-branches',()=>{
  const c=new FramePreparationCache({maxBindGroups:2});
  for(let i=0;i<1000;i++){c.bindGroup(new Device(),new Layout(),[binding(new Buffer())]);const s=c.inspect();assert.equal(s.bindGroups,Math.min(i+1,2));assert.ok(s.trieNodes<=15);}
  assert.equal(c.inspect().bindGroupEvictions,998);c.reset();assert.equal(c.inspect().trieNodes,1);
});
check('default-texture-view-hit-and-identity',()=>{
  const a=cache.textureView(texture);assert.equal(view,a);assert.equal(a,cache.textureView(texture,undefined));assert.notEqual(a,cache.textureView(new Texture()));
});
check('described-texture-views-stay-uncached',()=>{
  const descriptor={dimension:'2d',baseArrayLayer:1},before=texture.calls;
  const a=cache.textureView(texture,descriptor),b=cache.textureView(texture,descriptor),empty=cache.textureView(texture,{});
  assert.notEqual(a,b);assert.notEqual(empty,view);assert.equal(a.descriptor,descriptor);assert.equal(texture.calls,before+3);
});
check('texture-view-lru-keeps-recent-entry',()=>{
  const c=new FramePreparationCache({maxTextureViews:2}),a=new Texture(),b=new Texture(),third=new Texture();
  const va=c.textureView(a),vb=c.textureView(b);assert.equal(va,c.textureView(a));c.textureView(third);assert.equal(va,c.textureView(a));assert.notEqual(vb,c.textureView(b));assert.equal(c.inspect().textureViews,2);
});
check('pipeline-layout-wrapper-stabilized',()=>{
  const p=new Pipeline(),a=cache.layout(p);assert.equal(a,cache.layout(p,0));assert.equal(p.calls,1);
  assert.notEqual(a,cache.layout(p,1));assert.notEqual(a,cache.layout(new Pipeline(),0));assert.equal(cache.layout(p,1),cache.layout(p,1));
});
check('invalid-layout-index-native-fallback',()=>{
  const p=new Pipeline();assert.throws(()=>cache.layout(p,4),/native-index/);assert.throws(()=>cache.layout(p,4),/native-index/);assert.equal(p.calls,2);
});
check('disabled-every-call-is-native',()=>{
  const c=new FramePreparationCache({enabled:false}),d=new Device(),t=new Texture(),p=new Pipeline(),entries=[binding(buffer)];
  assert.notEqual(c.bindGroup(d,layout,entries,'off'),c.bindGroup(d,layout,entries,'off'));assert.notEqual(c.textureView(t),c.textureView(t));assert.notEqual(c.layout(p),c.layout(p));
  assert.equal(d.calls,2);assert.equal(t.calls,2);assert.equal(p.calls,2);assert.equal(c.inspect().trieNodes,1);assert.equal(c.inspect().bindGroups,0);assert.equal(c.inspect().textureViews,0);
});
check('zero-capacities-use-native-fallback',()=>{
  const c=new FramePreparationCache({maxBindGroups:0,maxTextureViews:0}),d=new Device(),t=new Texture();
  assert.notEqual(c.bindGroup(d,layout,[binding(buffer)]),c.bindGroup(d,layout,[binding(buffer)]));assert.notEqual(c.textureView(t),c.textureView(t));assert.equal(c.inspect().trieNodes,1);
});
check('reset-releases-all-cache-paths-and-layouts',()=>{
  const c=new FramePreparationCache(),d=new Device(),t=new Texture(),p=new Pipeline(),l=c.layout(p),v=c.textureView(t),g=c.bindGroup(d,l,[{binding:0,resource:v}]);
  c.reset();assert.equal(c.inspect().bindGroups,0);assert.equal(c.inspect().textureViews,0);assert.equal(c.inspect().trieNodes,1);
  assert.notEqual(l,c.layout(p));assert.notEqual(v,c.textureView(t));assert.notEqual(g,c.bindGroup(d,l,[{binding:0,resource:v}]));
});
check('dispose-releases-and-prevents-revival',()=>{
  const c=new FramePreparationCache(),d=new Device(),t=new Texture(),p=new Pipeline();c.bindGroup(d,c.layout(p),[binding(buffer)]);c.textureView(t);c.dispose();c.dispose();
  assert.equal(c.inspect().disposed,true);assert.equal(c.inspect().bindGroups,0);assert.equal(c.inspect().textureViews,0);assert.equal(c.inspect().trieNodes,1);assert.equal(c.inspect().disposals,1);
  assert.throws(()=>c.bindGroup(d,layout,[binding(buffer)]),/DISPOSED/);assert.throws(()=>c.textureView(t),/DISPOSED/);assert.throws(()=>c.layout(p),/DISPOSED/);assert.throws(()=>c.reset(),/DISPOSED/);
});
for(const options of [{enabled:1},{maxBindGroups:Infinity},{maxBindGroups:NaN},{maxBindGroups:-1},{maxBindGroups:1.5},{maxTextureViews:Infinity},{maxTextureViews:-1},{maxTextureViews:Number.MAX_SAFE_INTEGER+1}])
  check('invalid-capacity-settings/'+Object.entries(options).map(([key,value])=>key+'='+String(value)).join(','),()=>assert.throws(()=>new FramePreparationCache(options),/SETTINGS/));
check('inspect-contains-only-scalars',()=>assert.ok(Object.values(cache.inspect()).every(value=>['boolean','number'].includes(typeof value)&&(!Number.isFinite(value)?typeof value==='boolean':true))));
assert.equal(new Set(checks.map(check=>check.name)).size,checks.length);
console.log(JSON.stringify({status:'passed',scope:'CPU-only cache identity, native fallback, bounded LRU/trie pruning and lifecycle; no GPU validity or speed certification.',checkCount:checks.length,passedCount:checks.length,checks},null,2));
