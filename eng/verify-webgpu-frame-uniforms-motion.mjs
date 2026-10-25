import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';
import {fileURLToPath} from 'node:url';
import {passUniformUpload} from '../src/Engine.Rendering.WebGpu/webgpu-uniform-preparation.mjs';
import {prepareMotionFrame} from '../src/Engine.Rendering.WebGpu/webgpu-motion.mjs';

const outputFlag=process.argv.indexOf('--output');
const output=path.resolve(outputFlag<0?'artifacts/frame-preparation-cpu':process.argv[outputFlag+1]);
if(fs.existsSync(output))throw new Error('Use a new output directory');fs.mkdirSync(output,{recursive:true});
const report={schemaVersion:1,status:'running',scope:'Production CPU uniform uploads and Motion preparation with synthetic owned metadata/buffer mocks. No GPU, Native execution or speed claim.',checks:[],sources:[]};
const check=(name,passed,detail)=>{report.checks.push({name,passed,...(detail===undefined?{}:{detail})});if(!passed)throw new Error(name);};
const bytes=value=>Buffer.from(value.buffer??value,value.byteOffset??0,value.byteLength);
const exact=(a,b)=>bytes(a).equals(bytes(b));
const identity=[1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1];
const fail=(code,detail)=>new Error(code+':'+detail);
function uploadOwner(enabled){
  const kinds=['storageBuffer','texture2D','depth2D','motion2D','textureCube','directionalShadow2D'];
  const samples=kinds.map((kind,i)=>({kind,resource:['buf','tex','depth','motion','cube','shadow'][i],binding:12+i,uniformOffset:4+i*16,filter:i%2?'Linear':'Nearest',address:i%2?'Repeat':'Clamp'}));
  const pass={recipe:{id:'generic',output:'out'},metadata:{uniforms:[{name:'a',offset:0,count:4}],uniformFloatCount:4,samples,viewUniformFloatCount:44,shadowUniformFloatCount:20,shadowUniformOffset:144,resourceLayout:{uniformByteSize:672}},uniforms:{a:[-0,1.5,1e-30,Math.PI]},arena:{binding:12,slices:[{resource:'buf',baseWord:70001}]},geometryDistanceLod:null};
  const owner={width:960,height:540,framePreparationCache:{enabled},uniformPreparations:new Map(),resources:new Map([['out',{width:480,height:270,channels:4}],['buf',{width:24,height:8,channels:2}]]),textures:new Map([['tex',{width:64,height:32,mipCount:4,channels:4}]]),cubes:new Map([['cube',{width:16,height:16,mipCount:5,channels:4}]]),shadows:new Map([['shadow',{metadata:{arraySize:64,declaration:{viewProjection:identity,size:64,depthBias:.001,pcfRadius:1}}}]]),view:new Float32Array(Array.from({length:44},(_,i)=>i/7))};
  return {owner,pass};
}
function motionOwner(enabled){
  const vertices=[0,0,0,0,1,0,0,0,1,0,0,0,1,0,1,0,0,0,1,0,1,0,0,1];
  const definition={name:'mesh',vertices,indices:[0,1,2],fixedTopologyMotion:false};
  const buffer={},mesh={name:'mesh',vertexCount:3,previousWorld:buffer,previousWorldZeroState:{buffer,zero:true}};
  const writes=[],contents=new Map([[buffer,new Float32Array(12)]]);
  const host={width:960,height:540,device:{queue:{writeBuffer(buffer,offset,data){writes.push({buffer,offset,data:Float32Array.from(data)});contents.set(buffer,Float32Array.from(data));}}},sceneAssets:{scene:{instanceCapacity:32},meshDefinitions:new Map([['mesh',definition]]),motionMeshHashes:new Map([['mesh','b'.repeat(64)]]),meshes:[mesh]}};
  const owner={framePreparationCache:{enabled},safe:new Map(),passes:new Map(),shadows:new Map(),manifest:{gbuffer:{vertexArtifact:{wgslSha256:'c'.repeat(64)}}}};
  const uniform=Array(52).fill(0);uniform.splice(0,16,...identity);uniform.splice(36,3,0,0,-1);
  const values=[...identity,...Array(24).fill(0)];
  const frame={uniform,instances:[{objectId:1,sourceEntityId:'source',motionIdentity:'motion',meshId:'mesh',materialId:'material',values}],motion:{binding:{runId:'run',buildHash:'a'.repeat(64),assetHash:'d'.repeat(64),renderEpoch:1,simEpoch:1,tick:1},jitterPixels:[0,0],resetReason:null}};
  return {owner,host,mesh,definition,frame,writes,contents};
}
try{
  for(const enabled of [false,true]){
    const state=uploadOwner(enabled);state.owner.host={options:{geometryEvaluationLod:false}};
    state.pass.geometryDistanceLod={meshId:'mesh',nearDistance:17,transitionDistance:4};
    state.owner.distanceLodFrame={uniform:[...Array(32).fill(0),0,2,4],instances:[{meshId:'mesh',values:[...identity,...Array(24).fill(0)]}]};
    const off=passUniformUpload(state.owner,state.pass,fail),offBytes=Uint8Array.from(new Uint8Array(off.params));
    check('evaluation-off-only-private-enable-'+enabled,new Float32Array(off.params)[13]===0);
    state.owner.host.options.geometryEvaluationLod=true;
    const on=passUniformUpload(state.owner,state.pass,fail),onBytes=new Uint8Array(on.params);
    check('evaluation-on-original-private-enable-'+enabled,new Float32Array(on.params)[13]===1);
    check('evaluation-off-other-parameters-unchanged-'+enabled,offBytes.every((v,i)=>i>=52&&i<56||v===onBytes[i]));
  }
  const before=uploadOwner(false),after=uploadOwner(true);
  const first=passUniformUpload(after.owner,after.pass,fail),scratch=first.data,params=first.params;
  const legacy=passUniformUpload(before.owner,before.pass,fail);
  check('all-sample-kinds-upload-bits',exact(first.data,legacy.data));check('parameter-bits',exact(first.params,legacy.params));
  check('signed-zero-preserved',Object.is(first.data[0],-0));check('arena-high-low-words',first.data[10]===4465&&first.data[11]===1);
  for(const count of [24,44]){
    before.pass.metadata.viewUniformFloatCount=count;after.pass.metadata.viewUniformFloatCount=count;
    // A real ABI/layout change creates a new Owner; reset the private fixture plan accordingly.
    after.owner.uniformPreparations.clear();
    for(let tick=0;tick<3;tick++){
      const values=[tick,-0,Math.PI/(tick+1),tick*.25];before.pass.uniforms.a=values;after.pass.uniforms.a=values;
      before.owner.view[0]=after.owner.view[0]=tick+.125;before.owner.view[19]=after.owner.view[19]=960;
      const a=passUniformUpload(before.owner,before.pass,fail),b=passUniformUpload(after.owner,after.pass,fail);
      check('changing-uniform-view-'+count+'-'+tick,exact(a.data,b.data)&&exact(a.params,b.params));
    }
  }
  after.owner.uniformPreparations.clear();const fresh=passUniformUpload(after.owner,after.pass,fail),next=passUniformUpload(after.owner,after.pass,fail);
  check('steady-scratch-identity',fresh.data===next.data&&fresh.params===next.params);check('disabled-does-not-retain-plan',before.owner.uniformPreparations.size===0);
  check('old-scratch-not-retained-after-owner-plan-reset',fresh.data!==scratch&&fresh.params!==params);
  after.pass.uniforms.a=[NaN,Infinity,-0,0];before.pass.uniforms.a=after.pass.uniforms.a;
  check('exceptional-author-values-not-hidden',exact(passUniformUpload(after.owner,after.pass,fail).data,passUniformUpload(before.owner,before.pass,fail).data));
  const resized=uploadOwner(true);resized.owner.width=640;resized.owner.height=360;
  const resizedData=passUniformUpload(resized.owner,resized.pass,fail);
  check('new-owner-resize-parameters',new Uint32Array(resizedData.params)[0]===640&&new Uint32Array(resizedData.params)[1]===360);
  for(const enabled of [false,true]){
    const state=motionOwner(enabled),first=prepareMotionFrame(state.host,state.owner,state.frame);
    check('static-zero-content-'+enabled,state.contents.get(state.mesh.previousWorld).every(v=>v===0));
    check('static-zero-write-policy-'+enabled,state.writes.length===(enabled?0:1));
    check('zero-observation-'+enabled,first.observation.zeroStreamReuses===(enabled?1:0)&&first.observation.zeroStreamUploadBytes===(enabled?0:48));
    const oldBuffer=state.mesh.previousWorld;state.mesh.previousWorld={};state.contents.set(state.mesh.previousWorld,new Float32Array(12).fill(9));
    prepareMotionFrame(state.host,state.owner,state.frame);
    check('replacement-buffer-zeroed-'+enabled,state.contents.get(state.mesh.previousWorld).every(v=>v===0)&&state.mesh.previousWorldZeroState.buffer!==oldBuffer);
    state.definition.fixedTopologyMotion=true;const cold=prepareMotionFrame(state.host,state.owner,state.frame);
    check('cold-cpu-deformation-sentinel-'+enabled,[3,7,11].every(i=>state.contents.get(state.mesh.previousWorld)[i]===-1)&&!state.mesh.previousWorldZeroState.zero);
    state.owner.motionPrevious=cold.current;state.frame.motion.binding.tick++;
    const warm=prepareMotionFrame(state.host,state.owner,state.frame),positions=state.contents.get(state.mesh.previousWorld);
    check('previous-world-cpu-deformation-'+enabled,warm.observation.cpuDeformationMatched===1&&[3,7,11].every(i=>positions[i]===1)&&positions[4]===1&&positions[10]===1);
    state.definition.fixedTopologyMotion=false;prepareMotionFrame(state.host,state.owner,state.frame);
    check('nonzero-to-zero-is-written-'+enabled,state.contents.get(state.mesh.previousWorld).every(v=>v===0)&&state.mesh.previousWorldZeroState.zero);
    const n=state.writes.length;prepareMotionFrame(state.host,state.owner,state.frame);
    check('subsequent-static-write-policy-'+enabled,state.writes.length===n+(enabled?0:1));
    state.frame.uniform[0]=NaN;let rejected=false;try{prepareMotionFrame(state.host,state.owner,state.frame);}catch(e){rejected=e.message==='WEBGPU_VIEW_CAMERA';}
    check('nonfinite-camera-still-rejected-'+enabled,rejected&&state.writes.length===n+(enabled?0:1));
  }
  report.status='passed';
}catch(error){report.status='failed';report.error=String(error.stack||error);process.exitCode=1;}
for(const relative of ['src/Engine.Rendering.WebGpu/webgpu-uniform-preparation.mjs','src/Engine.Rendering.WebGpu/webgpu-motion.mjs',path.relative(process.cwd(),fileURLToPath(import.meta.url))]){
  const file=path.resolve(relative);if(fs.existsSync(file))report.sources.push({path:relative.replaceAll('\\','/'),sha256:crypto.createHash('sha256').update(fs.readFileSync(file)).digest('hex')});
}
fs.writeFileSync(path.join(output,'report.json'),JSON.stringify(report,null,2));console.log(JSON.stringify({status:report.status,checks:report.checks.length,error:report.error}));
