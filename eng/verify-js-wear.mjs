// node eng/verify-js-wear.mjs (Node 24, no GPU). For the image, see pages/look.
import assert from 'node:assert/strict';
import {registerHooks} from 'node:module';
import {readFileSync} from 'node:fs';
const url = new URL('../third_party/three/r174/build/three.module.js', import.meta.url).href;
registerHooks({resolve: (s, c, next) => s === 'three' ? {url, shortCircuit: true} : next(s,c)});
const T = await import('three'), {wear} = await import('../src/Engine.Js.Game/js/wear.js');
const {Sky} = await import('../src/Engine.Js.Game/js/sky.js');
const {GLTFLoader} = await import('../third_party/three/r174/examples/jsm/loaders/GLTFLoader.js');
const bytes = readFileSync(new URL('./binary-sdk/examples/js-character/src/hero.glb', import.meta.url));
const hero = (await new GLTFLoader().parseAsync(bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.length), '')).scene;
const code = (code, f) => assert.throws(f, e => e.code === code && e.message.startsWith(code));
const box = (material = new T.MeshStandardMaterial()) => new T.Mesh(new T.BoxGeometry(),material);
function compile(m) {
  const {vertexShader, fragmentShader} = T.ShaderLib.physical;
  const shader = {vertexShader,fragmentShader,uniforms:{}};
  m.onBeforeCompile(shader, {});
  return shader;
}
const field = mesh => mesh.geometry.attributes.wearEdge.array;
const checks = {
  'no UV: all twelve box edges, no face diagonals, seams welded on a cylinder'() {
    const o = box(); o.geometry.deleteAttribute('uv');
    const a = wear(o);
    assert.equal(field(o).filter(x => x >= 1).length, 12 * 2 * 3);
    assert.equal(field(o).filter(x => x > 1).length, 12 * 2);
    assert.equal(field(o).filter(x => x < 0).length, 0);
    assert(!o.geometry.attributes.uv);
    const b = box(); b.geometry = new T.CylinderGeometry(.42,.42,1,32);
    const w = wear(b);
    assert.equal(field(b).filter(x => x >= 1).length, 32 * 2 * 2 * 3);
    a.dispose(); w.dispose();
  },
  'crease direction follows winding, open and flat edges carry no distance'() {
    for (const sign of [-1,1]) {
      const o = box(); o.geometry = new T.BufferGeometry();
      o.geometry.setAttribute('position',new T.Float32BufferAttribute([0,0,0, 1,0,0, 0,1,0, 1,0,0, 0,0,0, 0,0,sign],3));
      const a = wear(o);
      assert.equal(field(o).filter(x => x * sign < 0).length, 6);
      assert.equal(field(o).filter(x => !x).length, 12);
      a.dispose();
    }
  },
  'same geometry, different marks, seed reproduces marks, original survives disposal'() {
    const root = new T.Group(), a = box(), b = a.clone(), other = a.clone();
    root.add(a,b);
    const before = a.geometry, material = a.material;
    before.setDrawRange(0,12);
    const w = wear(root,{seed: 65});
    assert.equal(a.geometry,b.geometry); assert.notEqual(a.material,b.material);
    assert.equal(other.geometry,before); assert.equal(other.material,material);
    assert.deepEqual(a.geometry.drawRange,before.drawRange);
    assert.deepEqual(a.geometry.groups,before.groups);
    const x = compile(a.material).uniforms, y = compile(b.material).uniforms;
    assert.equal(x.wearMap.value,y.wearMap.value); assert(x.wearMap.value.generateMipmaps);
    assert.notDeepEqual(x.wearShift.value,y.wearShift.value);
    code('WEAR_OBJECT', () => wear(a));
    let count = 0;
    for (const t of [a.geometry,a.material,b.material,x.wearMap.value]) t.addEventListener('dispose',()=>count++);
    w.dispose(); w.dispose(); assert.equal(count,4);
    assert.equal(a.geometry,before); assert.equal(a.material,material);
    const again = wear(a,{seed:65}); assert.deepEqual(compile(a.material).uniforms.wearShift.value,x.wearShift.value);
    again.dispose();
  },
  'all seven types by name, explicit override and inference from metalness'() {
    const keys = new Set();
    for (const [i,name] of ['steel','enamel','oak','stone','leather','cloth','plastic'].entries()) {
      const o = box(); o.material.name = name;
      const w = wear(o);
      keys.add(o.material.customProgramCacheKey());
      assert(compile(o.material).fragmentShader.includes('#define WEAR_KIND ' + i));
      w.dispose();
    }
    assert.equal(keys.size,7);
    const o = box(); o.material.metalness = .8;
    const w = wear(o); assert(compile(o.material).fragmentShader.includes('#define WEAR_KIND 0')); w.dispose();
    const v = wear(o,{kind:'painted metal'}); assert(compile(o.material).fragmentShader.includes('#define WEAR_KIND 1')); v.dispose();
  },
  'physical material, map inputs and both earlier and later shader hooks survive'() {
    const m = new T.MeshPhysicalMaterial({map:new T.Texture(),normalMap:new T.Texture(),roughnessMap:new T.Texture(),clearcoat:.5});
    m.onBeforeCompile = s => { s.uniforms.earlier = {value: 7}; };
    const o = box(m), w = wear(o);
    assert(o.material.isMeshPhysicalMaterial); assert.equal(o.material.clearcoat,.5);
    for (const k of ['map','normalMap','roughnessMap']) assert.equal(o.material[k],m[k]);
    o.material.onBeforeCompile = s => { s.uniforms.later = {value:8}; };
    const shader = compile(o.material);
    assert.equal(shader.uniforms.earlier.value,7); assert.equal(shader.uniforms.later.value,8);
    for (const name of ['map_fragment','roughnessmap_fragment','normal_fragment_maps'])
      assert(shader.fragmentShader.includes('#include <' + name + '>'));
    assert(shader.fragmentShader.includes('wearSurface(diffuseColor.rgb'));
    w.dispose();
  },
  'Sky.soak in either order and instancing'() {
    const sky = new Sky();
    for (const first of [true,false]) {
      const o = new T.InstancedMesh(new T.BoxGeometry(),new T.MeshStandardMaterial(),2);
      if (first) sky.soak(o);
      const w = wear(o); if (!first) sky.soak(o);
      const shader = compile(o.material);
      assert(shader.vertexShader.includes('gl_InstanceID'));
      assert(shader.fragmentShader.includes('weathered(diffuseColor.rgb'));
      assert(shader.fragmentShader.includes('wearSurface(diffuseColor.rgb'));
      w.dispose();
    }
  },
  'GLB skin: groups, bind positions, joint indices and weights follow the old index'() {
    const saved = new Map(); hero.traverse(m => { if (m.isSkinnedMesh) saved.set(m,m.geometry); });
    assert(saved.size > 0);
    const w = wear(hero);
    for (const [mesh, g] of saved) {
      const a = mesh.geometry.attributes;
      assert.equal(a.wearEdge.count,a.position.count);
      for (const k of ['skinWeight','skinIndex','position']) {
        for (let i=0;i<a[k].count;i++) for (let j=0;j<a[k].itemSize;j++)
          assert.equal(a[k].getComponent(i,j),g.attributes[k].getComponent(g.index?.getX(i) ?? i,j));
      }
      const m = [mesh.material].flat()[0], s = compile(m).vertexShader;
      assert(s.indexOf('wearPoint = position') < s.indexOf('#include <skinning_vertex>'));
    }
    w.dispose();
  },
  'bad options and mixed trees fail before any change'() {
    const good = box(), g = good.geometry, m = good.material;
    code('WEAR_SETTING',()=>wear(good,{scale:0})); code('WEAR_SETTING',()=>wear(good,{dirt:NaN}));
    code('WEAR_SETTING',()=>wear(good,{kind:'sugar'})); code('WEAR_SETTING',()=>wear(good,{edge:.4}));
    code('WEAR_OBJECT',()=>wear(new T.Group()));
    code('WEAR_OBJECT',()=>wear(new T.BatchedMesh(2,24,36,m)));
    const root = new T.Group(); root.add(good,box([m,new T.MeshBasicMaterial()]));
    code('WEAR_MATERIAL',()=>wear(root)); assert.equal(good.material,m); assert.equal(good.geometry,g);
    good.material.onBeforeCompile = s => {s.vertexShader='';};
    const w = wear(good); code('WEAR_SHADER',()=>compile(good.material)); w.dispose();
  }
};
for (const [name, check] of Object.entries(checks)) { check(); console.log('ok', name); }
console.log('WEAR PASS');
