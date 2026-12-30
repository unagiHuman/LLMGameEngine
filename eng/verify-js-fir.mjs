// node eng/verify-js-fir.mjs (Node 24, no GPU)
import assert from 'node:assert/strict';
import {registerHooks} from 'node:module';
const three = new URL('../third_party/three/r174/build/three.module.js',import.meta.url).href;
registerHooks({resolve:(s,c,next)=>s==='three' ? {url:three,shortCircuit:true} : next(s,c)});
const {fir} = await import('../src/Engine.Js.Game/js/fir.js');
const a = fir(), b = fir({height:24,seed:1}), c = fir({height:12,seed:2});
assert.throws(()=>fir({height:0}),{code:'TERRAIN_NUMBER'});
assert.throws(()=>fir({seed:NaN}),{code:'TERRAIN_NUMBER'});
assert.throws(()=>fir({kind:'pine'}),{code:'TERRAIN_SETTING'});
assert.equal(a.clone().levels.length,3);
let previous = Infinity;
for (const [i,level] of a.levels.entries()) {
  const [trunk,leaves] = level.object.children;
  const other = tree => tree.levels[i].object.children[1];
  assert.equal(leaves.material.map,other(c).material.map);
  assert.deepEqual(leaves.geometry.attributes.position.array,other(b).geometry.attributes.position.array);
  assert.notDeepEqual(leaves.geometry.attributes.position.array,other(c).geometry.attributes.position.array);
  for (const mesh of [trunk,leaves]) {
    const g = mesh.geometry;
    assert.ok(mesh.castShadow && mesh.receiveShadow);
    for (const attr of Object.values(g.attributes)) {
      assert.equal(attr.count,g.attributes.position.count);
      assert.ok(attr.array.every(Number.isFinite));
    }
    assert.ok(g.index.array.every(n=>n<g.attributes.position.count));
  }
  leaves.geometry.computeBoundingBox();
  assert.ok(Math.abs(leaves.geometry.boundingBox.max.y-24)<1);
  const triangles = (trunk.geometry.index.count+leaves.geometry.index.count)/3;
  console.log('level',i,triangles,'triangles');
  assert.ok(triangles<previous);
  previous = triangles;
}
globalThis.self = globalThis;
const {Terrain} = await import('../src/Engine.Js.Game/js/terrain.js');
const {Object3D,PerspectiveCamera} = await import('three');
const land = new Terrain({size:64,spacing:1,height:0});
const stand = land.plant([a,c],{spacing:7});
assert.ok(stand.count>2);
land.reveal(new Object3D());
land.update(new PerspectiveCamera(),1/60);
for (const k of stand.kinds) {
  assert.ok(k.sway>0 && k.reach>0 && k.reach<1);
  assert.equal(k.lods.length,2);
  assert.equal(k.lods[1].meshes.length,3);
  assert.ok(k.lods[1].shadowMesh.customDepthMaterial.alphaTest>0);
  assert.equal(k.lods[1].shadowMesh.geometry.attributes.position.count,
    k.lods[1].meshes[2].geometry.attributes.position.count);
  for(const mesh of k.lods[1].meshes) assert.ok(mesh.material.defines.ENGINE_REVEAL);
}
land.reveal(null);
land.dispose();
console.log('fir: standalone, repeatability, planted forms and shadows PASS');
