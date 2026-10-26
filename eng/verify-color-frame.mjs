import assert from 'node:assert/strict';
import {colorFrameUpdates} from '../src/Engine.Rendering.WebGpu/webgpu-color-frame.mjs';
const passes=new Map([['water',{metadata:{uniforms:[{name:'clock',count:1},{name:'splash',count:4}]},uniforms:{clock:[0],splash:[0,0,0,0]}}]]);
const original=JSON.stringify([...passes]);let count=0;
for(const bad of [null,[],{missing:{}},{water:{}},{water:{clock:[NaN],splash:[0,0,0,0]}},{water:{clock:[1e40],splash:[0,0,0,0]}},{water:{clock:['1'],splash:[0,0,0,0]}},{water:{clock:[1],splash:[0]}},{water:{clock:[1],splash:[0,0,0,0],extra:[1]}}]){
  assert.throws(()=>colorFrameUpdates(bad,passes));assert.equal(JSON.stringify([...passes]),original);count++;
}
const values={water:{clock:[1],splash:[1,2,3,4]}};const result=colorFrameUpdates(values,passes);values.water.clock[0]=999;
assert.equal(result[0][2][0],1);assert.equal(JSON.stringify([...passes]),original);assert.deepEqual(colorFrameUpdates(undefined,passes),[]);
// Even after an earlier valid pass, a later invalid pass must commit nothing.
assert.throws(()=>colorFrameUpdates({water:{clock:[1],splash:[1,2,3,4]},missing:{}},passes));assert.equal(JSON.stringify([...passes]),original);
console.log(JSON.stringify({status:'passed',checks:count+3}));
