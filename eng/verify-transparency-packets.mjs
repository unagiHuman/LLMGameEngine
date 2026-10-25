import fs from 'node:fs';
import assert from 'node:assert/strict';
import crypto from 'node:crypto';
import {pathToFileURL} from 'node:url';
import path from 'node:path';
const [input,output,modulePath]=process.argv.slice(2),proof=JSON.parse(fs.readFileSync(input,'utf8')),packet=proof.packet,checks=[];
const {validateScenePacket,validateForwardFrame,validateSceneAgainstPlan}=await import(modulePath?pathToFileURL(path.resolve(modulePath)):new URL('../src/Engine.Rendering.WebGpu/webgpu-scene.mjs',import.meta.url));
const original=JSON.stringify(packet),valid=await validateScenePacket(packet);checks.push('actual C# alpha packet accepted');
assert.equal(JSON.stringify(packet),original);checks.push('public packet arrays unchanged');
async function reject(edit,label){const p=structuredClone(packet);edit(p.scene);p.sceneCanonicalJson=JSON.stringify(p.scene);p.sceneSha256=crypto.createHash('sha256').update(p.sceneCanonicalJson).digest('hex');await assert.rejects(()=>validateScenePacket(p));checks.push(label);}
await reject(s=>{s.materials[4].blend='Unknown';},'unknown blend rejected');
await reject(s=>{s.frame.instances.find(i=>i.objectId===5).values[31]=1.01;},'alpha overflow rejected');
await reject(s=>{s.materials.find(m=>m.id==='cyan').blend='Opaque';},'opaque material cannot silently consume transparent texture');
await reject(s=>{s.frame.instances.find(i=>i.objectId===5).values[31]=NaN;},'nonfinite factor rejected');
await reject(s=>{s.frame.instances.find(i=>i.objectId===5).values[3]=.1;},'projective alpha World rejected before upload');
assert.throws(()=>validateSceneAgainstPlan(valid.scene,{}),/ALPHA_FORWARD_HOST_REQUIRED/);checks.push('authored GBuffer host cannot silently ignore alpha');
const bad=structuredClone(valid.scene.frame);bad.instances[0].values[31]=.5;assert.throws(()=>validateForwardFrame(bad,valid.scene.materials));checks.push('opaque frame alpha remains one');
fs.writeFileSync(output,JSON.stringify({status:'passed',checks},null,2));console.log(checks.length+' alpha packet boundary checks passed');
