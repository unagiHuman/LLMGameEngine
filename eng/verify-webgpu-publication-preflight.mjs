// Artifact-only checks; these assumed limits are reported, never claimed as a real adapter.
import {readFile} from 'node:fs/promises';
import {webcrypto} from 'node:crypto';
import {validateManifest,allocationBudget} from '../src/Engine.Rendering.WebGpu/webgpu-authoring.mjs';
import {validateScenePacket,validateSceneAgainstPlan} from '../src/Engine.Rendering.WebGpu/webgpu-scene.mjs';
if(!globalThis.crypto)globalThis.crypto=webcrypto;
const [manifestPath,scenePath,width='1920',height='1080',colorBytes='32',colorAttachments='4']=process.argv.slice(2);
if(!manifestPath||!scenePath)throw Error('Usage: node verify-webgpu-publication-preflight.mjs <manifest> <scene-packet> [width height color-bytes color-attachments]');
const manifest=JSON.parse(await readFile(manifestPath,'utf8')),packet=JSON.parse(await readFile(scenePath,'utf8'));
const cubes=await validateManifest(manifest),scene=await validateScenePacket(packet);validateSceneAgainstPlan(scene.scene,manifest);
const limits={maxTextureDimension2D:8192,maxTextureArrayLayers:256,maxUniformBufferBindingSize:65536,maxStorageBufferBindingSize:134217728,maxBufferSize:268435456,maxColorAttachments:Number(colorAttachments),maxColorAttachmentBytesPerSample:Number(colorBytes),maxSampledTexturesPerShaderStage:16,maxStorageBuffersPerShaderStage:8};
const budget=allocationBudget(manifest,Number(width),Number(height),{limits},scene.logicalBytes,cubes,false);
console.log(JSON.stringify({passed:true,kind:'artifact-only; assumed WebGPU default limits; not measured GPU or VRAM',validatorScope:'checkout source JS; publication JS is not modified by this check',manifestPath,scenePath,size:[Number(width),Number(height)],limits,manifestBytes:(await readFile(manifestPath)).length,profile:manifest.plan.resourceProfile,planPassCount:manifest.plan.passes.length,materialPrograms:manifest.materialPrograms?.length||0,meshCount:scene.scene.meshes.length,instances:scene.scene.frame.instances.length,instanceCapacity:scene.scene.instanceCapacity??32,sceneLogicalBytes:scene.logicalBytes,...budget},null,2));
