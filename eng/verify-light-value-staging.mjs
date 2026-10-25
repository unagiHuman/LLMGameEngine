import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import {pathToFileURL} from 'node:url';
const [sdk,proof,output]=process.argv.slice(2);
const {stageSceneLights}=await import(pathToFileURL(path.resolve(sdk,'web/browser-surface/engine/webgpu-lighting.mjs')));
const manifest=JSON.parse(fs.readFileSync(path.join(sdk,'web/browser-surface/plan/authoring.manifest.json'))),
  lighting=JSON.parse(fs.readFileSync(proof)).lights,owner={manifest,lightingBindings:new Map([['lighting',{}]])},checks=[];
const batch=lights=>[{passId:'lighting',lighting:lights}],original=JSON.stringify(lighting),valid=stageSceneLights(owner,batch(lighting));
assert.equal(valid.length,1);assert.equal(valid[0].bytes.length,1040);assert.equal(JSON.stringify(lighting),original);checks.push('owned 1040 byte value batch without input mutation');
const reject=(name,change)=>{const candidate=structuredClone(lighting);change(candidate);assert.throws(()=>stageSceneLights(owner,batch(candidate)));assert.equal(owner.sceneLightValues,undefined);checks.push(name);};
reject('nonfinite position rejected before writes',l=>l.lights[0].position[0]=NaN);
reject('negative intensity rejected before writes',l=>l.lights[0].intensity=-1);
reject('slot identity change rejected',l=>l.lights[0].id='other');
reject('shadow direction mismatch rejected',l=>l.lights.find(x=>x.id==='sun').direction=[0,1,0]);
reject('collapsed f32 spot cone rejected',l=>{const spot=l.lights.find(x=>x.type==='Spot');spot.innerRadians=.0001;spot.outerRadians=.0002;});
assert.throws(()=>stageSceneLights(owner,[...batch(lighting),...batch(lighting)]));assert.equal(owner.sceneLightValues,undefined);checks.push('late duplicate batch cannot publish partial values');
fs.writeFileSync(output,JSON.stringify({status:'passed',checks,scope:'Distributed CPU value preflight only; actual GPU update/rollback separately verified in Windows and Chrome.'},null,2),{flag:'wx'});
console.log('Scene light staging: '+checks.length+' checks passed');
