import fs from 'node:fs';
import assert from 'node:assert/strict';
import crypto from 'node:crypto';
import path from 'node:path';
import {pathToFileURL} from 'node:url';
const [engine,manifestPath,scenePath,output]=process.argv.slice(2),moduleUrl=p=>pathToFileURL(path.resolve(engine,p));
const {validateManifest}=await import(moduleUrl('webgpu-authoring.mjs'));
const {validateScenePacket,validateSceneAgainstPlan}=await import(moduleUrl('webgpu-scene.mjs'));
const {validateSortedAlphaFrame}=await import(moduleUrl('webgpu-sorted-alpha.mjs'));
const manifest=JSON.parse(fs.readFileSync(manifestPath)),packet=JSON.parse(fs.readFileSync(scenePath)),checks=[];
const sha=s=>crypto.createHash('sha256').update(s).digest('hex');
function seal(m){m.planCanonicalJson=JSON.stringify(m.plan);m.planSha256=sha(m.planCanonicalJson);const metadata=JSON.parse(m.executionMetadataJson);metadata.passes=m.passes;m.executionMetadataJson=JSON.stringify(metadata);m.executionMetadataSha256=sha(m.executionMetadataJson);}
await validateManifest(manifest);const valid=await validateScenePacket(packet);validateSceneAgainstPlan(valid.scene,manifest);checks.push('delivered common Plan and mixed alpha Scene accepted');
async function refuse(edit,label){const candidate=structuredClone(manifest);edit(candidate);seal(candidate);await assert.rejects(()=>validateManifest(candidate));checks.push(label);}
await refuse(m=>m.plan.passes[1].transparentObjectIds=[5,5,7],'duplicate selected identity refused after rehash');
await refuse(m=>m.plan.passes[1].input='dummy','nonlighting source refused after rehash');
await refuse(m=>m.passes[1].transparency.scratchFormat='rgba32float','unblendable replacement format refused');
await refuse(m=>m.passes[1].transparency.vertex.entryPoint='vertexMain','mismatched dedicated vertex ABI refused');
await refuse(m=>m.passes[1].transparency.fragment.wgsl='../outside.wgsl','redirected shader artifact refused');
await refuse(m=>m.plan.schemaVersion=10,'new phase cannot masquerade as old schema');
await refuse(m=>m.plan.materialPrograms.find(p=>p.id==='alpha').fragment.entryPoint='engineStraightAlpha_wrong','named phase IR mismatch refused');
await refuse(m=>m.materialPrograms.find(p=>p.id==='alpha').artifact.bindings.find(b=>b.group===2&&b.binding===0).minBindingSize=64,'undersized alpha material uniform ABI refused');
const before=JSON.stringify(valid.scene.frame);
for(const [edit,label] of [[f=>f.instances=f.instances.filter(i=>i.objectId!==5),'missing selected object'],[f=>f.instances.find(i=>i.objectId===5).materialId='box-material','opaque object substituted for alpha'],[f=>f.shadow={},'unsupported shadow input']]){
  const frame=structuredClone(valid.scene.frame);edit(frame);assert.throws(()=>validateSortedAlphaFrame(valid.scene,manifest,frame));checks.push(label+' refused');
}
for(const [edit,label] of [[s=>s.materials.find(m=>m.id==='red').program=null,'missing bound alpha material'],[s=>s.materials.find(m=>m.id==='box-material').program=structuredClone(s.materials.find(m=>m.id==='red').program),'opaque uses alpha program'],[s=>s.materials.find(m=>m.id==='red').program.shadows[0].resource='directional-shadow-other','unowned material shadow'],[s=>s.materials.find(m=>m.id==='red').program.shadows[0].uniformBytes[64]^=1,'mismatched shadow projection bytes']]){const candidate=structuredClone(valid.scene);edit(candidate);assert.throws(()=>validateSceneAgainstPlan(candidate,manifest));checks.push(label+' refused');}
assert.equal(JSON.stringify(valid.scene.frame),before);checks.push('all rejected candidates retain accepted frame arrays');
fs.writeFileSync(output,JSON.stringify({status:'passed',checks},null,2),{flag:'wx'});console.log(checks.length+' delivered bound alpha contract checks passed');
