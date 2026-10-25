import fs from 'node:fs';
import path from 'node:path';
import {pathToFileURL} from 'node:url';
import {createRequire} from 'node:module';
import assert from 'node:assert/strict';
const [site,output]=process.argv.slice(2),root=path.resolve(site),require=createRequire(import.meta.url);
const {validateSurfacePlan}=await import(pathToFileURL(path.join(root,'gpu-scene.mjs')).href);
const module=await require(path.join(root,'SurfaceGame.js'))();
assert.equal(module._host_init(),1);
try{
  const pointer=module._host_scene_plan();assert(pointer,'actual WASM Plan export');
  const actual=JSON.parse(module.UTF8ToString(pointer)),expected=JSON.parse(fs.readFileSync(path.join(root,'plan/authoring.manifest.json'))).plan;
  validateSurfacePlan(actual,expected);
  const cases=[
    ['changed Surface IR',p=>{p.materialPrograms[0].fragment.nodes.find(n=>n.operation==='Constant'&&n.type==='Float').values[0]+=.25;}],
    ['changed light',p=>{p.lightingBindings[0].lighting.lights[0].intensity+=1;}],
    ['removed shadow declaration',p=>{p.shadows=[];}]
  ];
  for(const [,edit]of cases){const candidate=structuredClone(actual);edit(candidate);assert.throws(()=>validateSurfacePlan(candidate,expected),/SURFACE_SHADER_PRODUCTS_OUTDATED/);}
  fs.writeFileSync(output,JSON.stringify({status:'passed',checks:['actual WASM Plan matches cooked SDK',...cases.map(c=>c[0]+' rejected')],scope:'No browser/GPU initialization for mismatching authoring inputs.'},null,2),{flag:'wx'});
}finally{assert.equal(module._host_dispose(),1);}
