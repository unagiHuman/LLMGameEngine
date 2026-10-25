// Artifact-only raster ABI check; this does not create a browser or GPU.
import {readFile} from 'node:fs/promises';
import {dirname,resolve} from 'node:path';
import {createHash} from 'node:crypto';
const [manifestPath]=process.argv.slice(2);
if(!manifestPath)throw Error('Usage: node verify-webgpu-gbuffer-projection.mjs <authoring.manifest.json>');
const manifest=JSON.parse(await readFile(manifestPath,'utf8')),artifacts=new Map();
function walk(value){if(!value||typeof value!=='object')return;if(value.stage==='fragment'&&value.wgsl&&value.fragmentOutputs)artifacts.set(value.wgsl,value);for(const item of Object.values(value))walk(item);}
walk(manifest);
const checks=[],errors=[];
for(const [path,a] of artifacts){
 const code=await readFile(resolve(dirname(manifestPath),path),'utf8');
 if(createHash('sha256').update(code).digest('hex')!==a.wgslSha256)errors.push(path+': artifact hash');
 const structs=new Map([...code.matchAll(/\bstruct\s+(\w+)\s*\{([^}]*)\}/g)].map(m=>[m[1],m[2]]));
 for(const [name,body] of structs){const locations=[...body.matchAll(/@location\((\d+)\)/g)].map(m=>m[1]);if(new Set(locations).size!==locations.length)errors.push(path+': duplicate locations in '+name);
  for(const field of body.matchAll(/((?:\s*@\w+\([^)]*\)\s*)+)(?=\w+\s*:)/g))if(field[1].includes('@interpolate(')&&!field[1].includes('@location('))errors.push(path+': interpolation without location in '+name);
 }
 const marker='fn '+a.entryPoint+'(',start=code.indexOf(marker);
 if(start<0)throw Error(path+': missing fragment entry');
 let position=start+marker.length,depth=1;while(depth&&position<code.length){const ch=code[position++];if(ch==='(')depth++;else if(ch===')')depth--;}
 const type=/^\s*->\s*(\w+)/.exec(code.slice(position))?.[1],body=structs.get(type);
 if(!body)throw Error(path+': missing fragment output struct');
 const outputs=body.split('\n').filter(line=>line.includes('@location(')).map(line=>{
  const location=Number(/@location\((\d+)\)/.exec(line)[1]),type=/:\s*(vec[234]<f32>|u32|f32)/.exec(line)?.[1];
  const format=type==='u32'?'uint32':type==='f32'?'float32':type?.startsWith('vec')?'float32x'+type[3]:null;return {location,format};
 }).sort((a,b)=>a.location-b.location);
 const expected=a.fragmentOutputs.map(({location,format})=>({location,format})).sort((a,b)=>a.location-b.location);
 if(JSON.stringify(outputs)!==JSON.stringify(expected))errors.push(path+': fragment output shape');
 if(['fragmentGBufferBaseMain','fragmentGBufferUvMain','fragmentGBufferDeformationMain','fragmentGBufferAuxiliaryMain'].includes(a.entryPoint)){
  const values=[...structs].find(([name])=>name.startsWith('_engineGBufferOutput'));
  if(values&&values[1].includes('@location('))errors.push(path+': internal Surface result has output semantics');
 }
 checks.push({path,entryPoint:a.entryPoint,outputs});
}
console.log(JSON.stringify({passed:errors.length===0,scope:'artifact-only WGSL raster struct and exact MRT/scalar projection ABI; no GPU execution',manifestPath,rasterArtifacts:checks.length,checks,errors},null,2));
if(errors.length)process.exitCode=1;
