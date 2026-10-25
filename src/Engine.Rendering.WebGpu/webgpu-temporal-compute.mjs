// Optional WebGPU execution policy. It does not alter the public authoring plan.
export const temporalComputeAbi='webgpu-temporal-compute-ray-v1';
export const temporalComputeUniformBytes=400;
export const temporalComputeReuseBit=0x80000000;
const fail=detail=>new Error('WEBGPU_TEMPORAL_COMPUTE'+(detail?': '+detail:''));
const same=(a,b)=>JSON.stringify(a)===JSON.stringify(b);
const finite=x=>Number.isFinite(x)&&Number.isFinite(Math.fround(x));
const text=x=>typeof x==='string'&&x.length>0&&x.length<=8192;
const bits=values=>Array.from(new Uint32Array(new Float32Array(values).buffer));
const destinations=r=>[r.output,r.computePair?.secondResource].filter(Boolean);
const integer=(x,low,high)=>Number.isSafeInteger(x)&&x>=low&&x<=high;
const bounded=(x,low,high)=>finite(x)&&x>=low&&x<=high;

/** Validate opt-in policies against the already validated publication, before allocating caches. */
export function validateTemporalComputeOptions(manifest,options={}) {
  if(!options||Object.keys(options).some(k=>k!=='passes')||!Array.isArray(options.passes??[]))throw fail('options');
  const result=new Map(),plan=manifest.plan,buffers=new Map((plan.buffers||[]).map(b=>[b.resource,b]));
  for(const supplied of options.passes||[]) {
    const allowed=['passId','mode','depthResource','refreshPeriod','maxAgeFrames','maxTranslationMeters',
      'maxRayAngleRadians','maxReprojectionPixels','absoluteDepthTolerance','relativeDepthTolerance','qualityContract','temporalResources'];
    if(!supplied||Object.keys(supplied).some(k=>!allowed.includes(k))||!text(supplied.passId)||result.has(supplied.passId))throw fail('policy');
    const r=plan.passes.find(p=>p.id===supplied.passId),m=manifest.passes.find(p=>p.id===supplied.passId);
    if(!r||!m||r.kind!=='compute'||r.updateMode==='WhenInputsChange'||!r.computePair||r.input!=='dummy'||r.auxiliaryInput!=null
      ||r.outputSpace!=='None'||r.program?.stage!=='compute'||r.program.nodes.some(n=>n.operation==='Input'&&n.name!=='uv')
      ||(r.numericHistoryInputs||[]).length||(r.historyClocks||[]).length||manifest.geometryPrepassIds?.includes(r.id)
      ||destinations(r).some(id=>buffers.get(id)?.format!=='Rgba32Float')||!m.artifact?.wgslSha256
      ||m.motionTableBinding!==undefined)throw fail('paired post-compute required');
    const mode=supplied.mode??'exact';
    if(!['exact','ray-reprojection'].includes(mode))throw fail('mode');
    const depth=Object.values(r.samples||{}).find(s=>s.resource===supplied.depthResource&&['depth2D','layerDepthBuffer'].includes(s.kind));
    if(supplied.depthResource!==undefined&&!depth)throw fail('depth resource must be a sampled device-depth field');
    const temporalResources=supplied.temporalResources??[];
    if(!Array.isArray(temporalResources)||new Set(temporalResources).size!==temporalResources.length
      ||temporalResources.some(id=>!text(id)||id===supplied.depthResource||!Object.values(r.samples||{}).some(s=>s.resource===id)))throw fail('temporal resources');
    const policy={passId:r.id,mode,depthResource:supplied.depthResource,temporalResources:[...temporalResources],
      refreshPeriod:supplied.refreshPeriod??2,maxAgeFrames:supplied.maxAgeFrames??1,
      maxTranslationMeters:supplied.maxTranslationMeters??0,maxRayAngleRadians:supplied.maxRayAngleRadians??0.01,
      maxReprojectionPixels:supplied.maxReprojectionPixels??32,absoluteDepthTolerance:supplied.absoluteDepthTolerance??0.05,
      relativeDepthTolerance:supplied.relativeDepthTolerance??0.025,qualityContract:supplied.qualityContract};
    if(mode==='exact'&&(temporalResources.length||allowed.slice(3).some(k=>Object.hasOwn(supplied,k))))throw fail('exact policy has no approximation fields');
    if(mode==='ray-reprojection'&&(!depth||m.viewUniformFloatCount!==44||!text(policy.qualityContract)
      ||![2,4].includes(policy.refreshPeriod)||!integer(policy.maxAgeFrames,1,policy.refreshPeriod-1)
      // Volumetric transport has no single world-space anchor. This first policy permits rotation only.
      ||policy.maxTranslationMeters!==0||!bounded(policy.maxRayAngleRadians,0,0.025)
      ||!bounded(policy.maxReprojectionPixels,0,64)||!bounded(policy.absoluteDepthTolerance,0,0.25)
      ||!bounded(policy.relativeDepthTolerance,0,0.05)))throw fail('bounded rotation policy required');
    result.set(r.id,Object.freeze(policy));
  }
  return result;
}

function signature(pass,extent,context) {
  const m=pass.metadata,r=pass.recipe,count=m.viewUniformFloatCount||0;
  if(!Array.isArray(extent)||extent.length!==2||extent.some(x=>!integer(x,1,4096))
    ||!text(context.resetKey)||!text(context.appearanceKey)||!context.resources||!(context.resources instanceof Map)
    ||!context.parameters||context.parameters.length!==16||!Array.from(context.parameters).every(finite)
    ||count&&(!context.view||context.view.length!==44||!Array.from(context.view).every(finite)))throw fail('complete inputs required');
  const uniforms=m.uniforms.flatMap(u=>{
    const value=pass.uniforms[u.name];if(!value||value.length!==u.count||!Array.from(value).every(finite))throw fail('uniform input');return Array.from(value);
  });
  const ids=new Set(Object.values(r.samples||{}).map(s=>s.resource));
  if(m.artifact.bindings?.some(b=>b.group===0&&b.binding===0&&b.kind==='sampled-texture'))ids.add('depth');
  const resources=[...ids].sort().map(id=>{
    const value=context.resources.get(id);
    if(!value||value.valid!==true||!text(value.contentKey)||!text(value.semanticKey))throw fail('validated complete resource identity required: '+id);
    return [id,value.contentKey,value.semanticKey];
  });
  return {shader:m.artifact.wgslSha256,extent:[...extent],uniforms:bits(uniforms),parameters:bits(context.parameters),
    view:count?bits(context.view):[],resources,resetKey:context.resetKey,appearanceKey:context.appearanceKey};
}

/** All metadata changes are pending until the same transaction that accepts GPU caches succeeds. */
export class TemporalComputeState {
  constructor(policies) {
    this.policies=policies;this.pending=new Map();this.states=new Map();
    for(const [id] of policies)this.states.set(id,{valid:false,exact:false,generation:0,frames:0,executions:0,exactReuses:0,
      reprojectedFrames:0,reason:'cold',signature:null,view:null});
  }
  begin(){this.pending.clear();}
  decide(pass,extent,context) {
    const id=pass.recipe.id,policy=this.policies.get(id);if(!policy)return null;
    if(this.pending.has(id))throw fail('duplicate decision');
    const state=this.states.get(id),next=signature(pass,extent,context),old=state.signature;
    let action='execute',reason=!state.valid?state.reason:'inputs-changed';
    if(state.valid&&!context.cameraCut) {
      if(state.exact&&same(old,next)){action='exact-reuse';reason='complete-inputs-unchanged';}
      else if(policy.mode==='ray-reprojection') {
        const varying=new Set([policy.depthResource,...policy.temporalResources]);
        const stable=x=>({...x,view:[],resources:x.resources.map(([resource,content,semantic])=>[resource,varying.has(resource)?null:content,semantic])});
        if(same(stable(old),stable(next))) {
          if(context.view[40]!==0||state.view[40]!==0)reason='orthographic-transport';
          else if([16,17,18].some(i=>bits([context.view[i]])[0]!==bits([state.view[i]])[0]))reason='translation';
          else if(context.view[19]!==state.view[19]||context.view[23]!==state.view[23])reason='viewport-changed';
          else {action='reproject';reason='bounded-ray-reprojection';}
        } else if(old.resetKey!==next.resetKey)reason='reset';
        else if(old.appearanceKey!==next.appearanceKey)reason='appearance-changed';
        else if(!same(old.uniforms,next.uniforms))reason='uniform-input-changed';
        else if(!same(old.parameters,next.parameters))reason='parameters-changed';
        else if(!same(old.extent,next.extent))reason='extent-changed';
        else reason='resource-content-or-scene-changed';
      }
    } else if(context.cameraCut)reason='camera-cut';
    const decision={action,reason,phase:state.frames%policy.refreshPeriod,cacheValid:action!=='execute',
      generation:state.generation+Number(action!=='exact-reuse'),policy,previousView:state.view?.slice()??null};
    this.pending.set(id,{decision,signature:next,view:context.view?.slice()??null});return decision;
  }
  commit() {
    for(const [id,p] of this.pending){const s=this.states.get(id),d=p.decision;
      s.valid=true;s.exact=d.action==='execute'||d.action==='exact-reuse'&&s.exact;s.signature=p.signature;s.view=p.view;
      s.generation=d.generation;s.frames++;s.executions+=Number(d.action==='execute');s.exactReuses+=Number(d.action==='exact-reuse');
      s.reprojectedFrames+=Number(d.action==='reproject');s.reason=d.reason;}
    this.pending.clear();
  }
  rollback(){this.pending.clear();}
  reset(id) {
    if(id!==undefined&&!this.states.has(id))throw fail('unknown pass');this.pending.clear();
    for(const [key,s] of this.states)if(id===undefined||key===id){s.valid=false;s.exact=false;s.reason='explicit-reset';}
  }
  inspect(){return [...this.states].map(([passId,{signature,view,...s}])=>({passId,...s}));}
}

/** Two private 10-word caches plus an r32uint mask. Existing output tensors are not included. */
export function temporalComputeAllocation(width,height) {
  if(!integer(width,1,4096)||!integer(height,1,4096))throw fail('extent');
  const pixels=width*height;return {cacheBytes:pixels*40,maskBytes:pixels*4,uniformBytes:temporalComputeUniformBytes,
    logicalBytes:pixels*84+temporalComputeUniformBytes};
}

export function temporalComputeUniforms(decision,currentView,width,height,depthWidth,depthHeight) {
  const d=decision,p=d.policy,v=currentView||new Float32Array(44),old=d.previousView||v;
  if(v.length!==44||old.length!==44||![...v,...old].every(finite)||[width,height,depthWidth,depthHeight].some(x=>!integer(x,1,4096)))throw fail('GPU inputs');
  const data=new ArrayBuffer(temporalComputeUniformBytes),f=new Float32Array(data),u=new Uint32Array(data);
  f.set(v,0);f.set(old,44);u.set([width,height,depthWidth,depthHeight],88);
  u.set([d.phase,p.refreshPeriod,p.maxAgeFrames,d.action==='exact-reuse'?2:d.cacheValid?1:0],92);
  f.set([p.absoluteDepthTolerance,p.relativeDepthTolerance,p.maxRayAngleRadians,p.maxReprojectionPixels],96);return data;
}

const declarations=`
struct TemporalParameters {
 current:array<vec4<f32>,11>, previous:array<vec4<f32>,11>, extent:vec4<u32>, cadence:vec4<u32>, limits:vec4<f32>
}
@group(0) @binding(0) var<uniform> t:TemporalParameters;
fn finite1(v:f32)->bool {return (bitcast<u32>(v)&0x7f800000u)!=0x7f800000u;}
fn finite3(v:vec3<f32>)->bool {return all((bitcast<vec3<u32>>(v)&vec3<u32>(0x7f800000u))!=vec3<u32>(0x7f800000u));}
fn finite4(v:vec4<f32>)->bool {return all((bitcast<vec4<u32>>(v)&vec4<u32>(0x7f800000u))!=vec4<u32>(0x7f800000u));}
fn world(v:array<vec4<f32>,11>,uv:vec2<f32>,z:f32)->vec4<f32> {
 let xy=uv*2.0-1.0;return xy.x*v[0]+xy.y*v[1]+z*v[2]+v[3];
}
fn project(v:array<vec4<f32>,11>,p:vec3<f32>)->vec4<f32> {return p.x*v[6]+p.y*v[7]+p.z*v[8]+v[9];}
fn ray(v:array<vec4<f32>,11>,uv:vec2<f32>)->vec3<f32> {
 let a=world(v,uv,0.5);if(!finite4(a)||abs(a.w)<1e-8){return vec3<f32>(0.0);}
 let delta=a.xyz/a.w-v[4].xyz;let square=dot(delta,delta);
 if(!finite3(delta)||!finite1(square)||square<1e-16){return vec3<f32>(0.0);}return delta/sqrt(square);
}
fn sourcePixel(uv:vec2<f32>)->vec2<i32> {return vec2<i32>(min(vec2<u32>(uv*vec2<f32>(t.extent.zw)),t.extent.zw-vec2<u32>(1u)));}
`;

/** Separate inexpensive GPU passes: reproject/copy valid pixels, then pack the completed pair for transaction commit. */
export function temporalComputeShaders({hasDepth=true}={}) {
  const depth=hasDepth?'@group(0) @binding(4) var currentDepth:texture_2d<f32>;':'';
  const loadDepth=hasDepth?'textureLoad(currentDepth,sourcePixel(uv),0).x':'1.0';
  const reproject=declarations+`
@group(0) @binding(1) var<storage,read> previousCache:array<u32>;
@group(0) @binding(2) var<storage,read_write> firstOutput:array<u32>;
@group(0) @binding(3) var<storage,read_write> secondOutput:array<u32>;
${depth}
@group(0) @binding(5) var reuseMask:texture_storage_2d<r32uint,write>;
fn cached4(i:u32)->vec4<f32> {return bitcast<vec4<f32>>(vec4<u32>(previousCache[i],previousCache[i+1u],previousCache[i+2u],previousCache[i+3u]));}
@compute @workgroup_size(8,8,1) fn temporalReproject(@builtin(global_invocation_id) gid:vec3<u32>) {
 if(any(gid.xy>=t.extent.xy)){return;}let index=gid.y*t.extent.x+gid.x;
 textureStore(reuseMask,vec2<i32>(gid.xy),vec4<u32>(0u));
 let uv=(vec2<f32>(gid.xy)+0.5)/vec2<f32>(t.extent.xy);let depthValue=${loadDepth};
 if(t.cadence.w==0u||!finite1(depthValue)||depthValue<0.0||depthValue>1.0){return;}
 var oldIndex=index;var age=0u;
 if(t.cadence.w!=2u) {
  if(t.current[10].x!=0.0||t.previous[10].x!=0.0||any(bitcast<vec3<u32>>(t.current[4].xyz)!=bitcast<vec3<u32>>(t.previous[4].xyz))){return;}
  if((gid.x+gid.y)%t.cadence.y==t.cadence.x){return;}
  let direction=ray(t.current,uv);if(dot(direction,direction)<0.5){return;}
  let clip=project(t.previous,t.previous[4].xyz+direction);
  if(!finite4(clip)||clip.w<1e-8){return;}let oldUv=clip.xy/clip.w*0.5+0.5;
  if(any(oldUv<vec2<f32>(0.0))||any(oldUv>=vec2<f32>(1.0))){return;}
  if(length((oldUv-uv)*vec2<f32>(t.extent.xy))>t.limits.w){return;}
  let oldPixel=vec2<u32>(oldUv*vec2<f32>(t.extent.xy));oldIndex=oldPixel.y*t.extent.x+oldPixel.x;
  let oldRay=ray(t.previous,(vec2<f32>(oldPixel)+0.5)/vec2<f32>(t.extent.xy));
  if(dot(direction,oldRay)<cos(t.limits.z)){return;}
  let oldDepth=bitcast<f32>(previousCache[oldIndex*10u+8u]);
  let oldAge=previousCache[oldIndex*10u+9u];if(oldAge>=t.cadence.z){return;}age=oldAge+1u;
  if(age>t.cadence.z||!finite1(oldDepth)||oldDepth<0.0||oldDepth>1.0||(depthValue==1.0)!=(oldDepth==1.0)){return;}
  if(depthValue<1.0) {
   let nowWorld=world(t.current,uv,depthValue);let oldWorld=world(t.previous,(vec2<f32>(oldPixel)+0.5)/vec2<f32>(t.extent.xy),oldDepth);
   if(!finite4(nowWorld)||!finite4(oldWorld)||abs(nowWorld.w)<1e-8||abs(oldWorld.w)<1e-8){return;}
   let nowDistance=length(nowWorld.xyz/nowWorld.w-t.current[4].xyz);let oldDistance=length(oldWorld.xyz/oldWorld.w-t.previous[4].xyz);
   if(!finite1(nowDistance)||!finite1(oldDistance)||abs(nowDistance-oldDistance)>max(t.limits.x,t.limits.y*max(nowDistance,oldDistance))){return;}
  }
 } else {age=previousCache[oldIndex*10u+9u];}
 let a=cached4(oldIndex*10u);let b=cached4(oldIndex*10u+4u);if(!finite4(a)||!finite4(b)){return;}
 for(var lane=0u;lane<4u;lane++){firstOutput[index*4u+lane]=previousCache[oldIndex*10u+lane];secondOutput[index*4u+lane]=previousCache[oldIndex*10u+4u+lane];}
 textureStore(reuseMask,vec2<i32>(gid.xy),vec4<u32>(0x80000000u|age,0u,0u,0u));
}
`;
  const pack=declarations+`
@group(0) @binding(1) var<storage,read> firstOutput:array<u32>;
@group(0) @binding(2) var<storage,read> secondOutput:array<u32>;
@group(0) @binding(3) var<storage,read_write> candidateCache:array<u32>;
${depth}
@group(0) @binding(5) var reuseMask:texture_2d<u32>;
@compute @workgroup_size(8,8,1) fn temporalPack(@builtin(global_invocation_id) gid:vec3<u32>) {
 if(any(gid.xy>=t.extent.xy)){return;}let index=gid.y*t.extent.x+gid.x;
 for(var lane=0u;lane<4u;lane++){candidateCache[index*10u+lane]=firstOutput[index*4u+lane];candidateCache[index*10u+4u+lane]=secondOutput[index*4u+lane];}
 let uv=(vec2<f32>(gid.xy)+0.5)/vec2<f32>(t.extent.xy);
 candidateCache[index*10u+8u]=bitcast<u32>(${loadDepth});candidateCache[index*10u+9u]=textureLoad(reuseMask,vec2<i32>(gid.xy),0).x&0x7fffffffu;
}
`;
  return {reproject,pack,maskDeclaration:'@group(1) @binding(0) var _engineTemporalMask:texture_2d<u32>;',
    // The caller must insert this AFTER the original invocation bounds check and BEFORE any authored expression.
    maskReturn:coordinate=>`if ((textureLoad(_engineTemporalMask,vec2<i32>(${coordinate}),0).x & 0x80000000u) != 0u) { return; }`};
}

// CPU reference for policy diagnostics and focused tests; no runtime GPU readback is introduced.
const add=(a,b)=>a.map((x,i)=>x+b[i]),sub=(a,b)=>a.map((x,i)=>x-b[i]),scale=(a,k)=>a.map(x=>x*k);
const dot=(a,b)=>a.reduce((s,x,i)=>s+x*b[i],0),length=a=>Math.sqrt(dot(a,a));
const transform=(v,p,start=0)=>Array.from({length:4},(_,i)=>p.reduce((sum,x,j)=>sum+x*v[start+j*4+i],0));
function point(v,uv,z){const p=transform(v,[uv[0]*2-1,uv[1]*2-1,z,1]);return p.every(finite)&&Math.abs(p[3])>=1e-8?scale(p.slice(0,3),1/p[3]):null;}
function direction(v,uv){const p=point(v,uv,.5);if(!p)return null;const d=sub(p,v.slice(16,19)),size=length(d);return finite(size)&&size>1e-8?scale(d,1/size):null;}
export function reprojectTemporalPixel({x,y,width,height,currentView,previousView,depth,previous,policy,phase,cacheValid=true,exact=false}) {
  const reject=reason=>({reuse:false,reason});
  if(!cacheValid||!bounded(depth,0,1))return reject('invalid-current-depth-or-cold');
  let oldX=x,oldY=y,age=0;
  if(!exact) {
    if((x+y)%policy.refreshPeriod===phase)return reject('refresh-phase');
    if(currentView[40]!==0||previousView[40]!==0)return reject('orthographic-transport');
    if([16,17,18].some(i=>bits([currentView[i]])[0]!==bits([previousView[i]])[0]))return reject('translation');
    const uv=[(x+.5)/width,(y+.5)/height],d=direction(currentView,uv);if(!d)return reject('ray');
    const clip=transform(previousView,[...add(previousView.slice(16,19),d),1],24);
    if(!clip.every(finite)||clip[3]<1e-8)return reject('projection');const oldUv=[clip[0]/clip[3]*.5+.5,clip[1]/clip[3]*.5+.5];
    if(oldUv.some(v=>v<0||v>=1)||length(scale(sub(oldUv,uv),1).map((v,i)=>v*[width,height][i]))>policy.maxReprojectionPixels)return reject('coverage');
    oldX=Math.floor(oldUv[0]*width);oldY=Math.floor(oldUv[1]*height);const oldUvCentre=[(oldX+.5)/width,(oldY+.5)/height],oldRay=direction(previousView,oldUvCentre);
    if(!oldRay||dot(d,oldRay)<Math.cos(policy.maxRayAngleRadians))return reject('ray-angle');
    const old=previous[oldY*width+oldX];age=old.age+1;
    if(!integer(age,1,policy.maxAgeFrames))return reject('age');
    if(!bounded(old.depth,0,1)||(depth===1)!==(old.depth===1))return reject('disocclusion');
    if(depth<1){const now=point(currentView,uv,depth),before=point(previousView,oldUvCentre,old.depth);if(!now||!before)return reject('depth');
      const a=length(sub(now,currentView.slice(16,19))),b=length(sub(before,previousView.slice(16,19)));
      if(Math.abs(a-b)>Math.max(policy.absoluteDepthTolerance,policy.relativeDepthTolerance*Math.max(a,b)))return reject('depth');}
  } else age=previous[y*width+x].age;
  const old=previous[oldY*width+oldX];if(!old.first.every(finite)||!old.second.every(finite))return reject('non-finite-cache');
  return {reuse:true,oldIndex:oldY*width+oldX,age,first:old.first.slice(),second:old.second.slice()};
}
