// node eng/verify-js-volumetric.mjs   (Node 24; no GPU, no .NET; a second)
// js/engine/volumetric.js: which lights are seen, sizes, what it leaves of the renderer's settings, mistakes. How it looks: the page volumetric.
import {registerHooks} from 'node:module'; import assert from 'node:assert/strict';
const three = new URL('../third_party/three/r174/build/three.module.js', import.meta.url).href; registerHooks({resolve: (s, c, next) => s === 'three' ? {url: three, shortCircuit: true} : next(s, c)});
const THREE = await import('three'), {VolumetricLight} = await import('../src/Engine.Js.Game/js/volumetric.js'), code = (c, f) => assert.throws(f, e => e.code === c && e.message.startsWith(c), c), camera = new THREE.PerspectiveCamera();
function fake(more) { // as much of a WebGLRenderer as is asked for
  const r = {isWebGLRenderer: true, capabilities: {}, shadowMap: {enabled: true, type: THREE.PCFSoftShadowMap}, autoClear: true, target: null, drawn: [], clear() { }, getRenderTarget: () => r.target, setRenderTarget: t => { r.target = t; }, getDrawingBufferSize: v => v.set(640, 361), color: new THREE.Color(.1, .2, .3), alpha: .5,
    getScissorTest: () => false, getCurrentViewport: v => v.set(0, 0, 640, 361),
    getClearColor: c => c.copy(r.color), getClearAlpha: () => r.alpha, setClearColor: (c, a) => { r.color.set(c); r.alpha = a; }, getContext: () => ({getContextAttributes: () => ({antialias: true}), invalidateFramebuffer() {}}), properties: {get: () => ({})}, render: (what, c) => { if (r.fails) throw Error('no'); r.drawn.push({what, material: what.material, target: r.target}); }, ...more}; return r;
}
const world = () => { const s = new THREE.Scene(), sun = new THREE.DirectionalLight(), spot = new THREE.SpotLight(), lamp = new THREE.PointLight(); s.add(sun, spot, lamp, new THREE.AmbientLight(), new THREE.HemisphereLight()); return {s, sun, spot, lamp}; };
const tests = {
  'a picture: both edge layers in one render, then the picture goes where it was to go'() { const r = fake(), {s} = world(), a = new VolumetricLight(r); a.render(s, camera); assert.equal(r.drawn.length, 7); assert.equal(r.drawn[0].target, a.target); assert.equal(r.drawn.at(-1).target, null); assert.equal(a.target.samples, 4);
    const edge = r.drawn.at(-2); assert.equal(edge.target, a.target); assert.deepEqual(edge.what.children.map(o => [o.material.depthFunc, o.material.depthWrite, o.material.defines.LAYER]), [[THREE.GreaterEqualDepth, false, 0], [THREE.LessDepth, false, 1]]);
    assert.deepEqual([a.target.width, a.target.height, a._raw.width, a._raw.height], [640, 361, 320, 181]); const out = r.target = new THREE.WebGLRenderTarget(100, 50); a.render(s, camera); assert.equal(r.drawn.at(-1).target, out); assert.equal(r.target, out); assert.equal(a.target.width, 100); },
  'only a full canvas and a colour that will be resolved again are given up'() {
    const {s} = world(), log = [], f = {__webglFramebuffer: 'resolved', __webglMultisampledFramebuffer: 'ms'};
    let read = 'old';
    const gl = {getContextAttributes: () => ({antialias: true}), READ_FRAMEBUFFER: 1, DRAW_FRAMEBUFFER: 2, COLOR: 3, COLOR_ATTACHMENT0: 4, DEPTH_ATTACHMENT: 5,
      getParameter: () => read, bindFramebuffer: (t, b) => { assert.equal(t, 1); read = b; },
      invalidateFramebuffer: (t, list) => log.push([t === 1 ? read : 'canvas', ...list, r.drawn.length])};
    const r = fake({getContext: () => gl, properties: {get: t => t === a.target ? f : {}}}), a = new VolumetricLight(r);
    const render = () => { log.length = r.drawn.length = 0; a.render(s, camera); assert.equal(read, 'old'); return log; };
    assert.deepEqual(render(), [['canvas', 3, 0], ['resolved', 4, 1], ['ms', 4, 5, 6]]);
    a.density = 0; assert.deepEqual(render(), [['canvas', 3, 0], ['ms', 4, 5, 1]]);
    assert.equal(r.drawn.length, 2); assert.equal(a._over.uniforms.light.value, null); assert.equal(a._over.uniforms.strength.value, 0);
    r.target = new THREE.WebGLRenderTarget(100, 50); assert.deepEqual(render(), [['ms', 4, 5, 1]]);
    r.target = null; r.getScissorTest = () => true; assert.deepEqual(render(), [['ms', 4, 5, 1]]);
    r.getScissorTest = () => false; r.getCurrentViewport = v => v.set(1, 0, 639, 361); assert.deepEqual(render(), [['ms', 4, 5, 1]]);
    a.density = .01; a.target.scissorTest = true; assert.deepEqual(render(), [['ms', 4, 5, 6]]);
    assert.equal(a._over.uniforms.light.value, a._even.texture); assert.equal(a._over.uniforms.strength.value, 1);
    r.getCurrentViewport = v => v.set(0, 0, 640, 361);
    a.target.scissorTest = false; r.autoClear = false; assert.deepEqual(render(), [['resolved', 4, 1], ['ms', 4, 5, 6]]);
    r.autoClear = true; r.xr = {isPresenting: true}; assert.deepEqual(render(), [['resolved', 4, 1], ['ms', 4, 5, 6]]);
    r.xr.isPresenting = false; delete f.__webglMultisampledFramebuffer; assert.deepEqual(render(), []);
    log.length = 0; a.over(a.target, s, camera); assert.deepEqual(log, []);
    new VolumetricLight(r, {samples: 0}).render(s, camera); assert.deepEqual(log, []);
  },
  'the first frame and a resize start with the scene buffers, and the edge meshes share the triangle'() {
    const log = [], r = fake(), {s} = world(), a = new VolumetricLight(r);
    const gl = {DRAW_FRAMEBUFFER: 1, READ_FRAMEBUFFER: 2, COLOR: 3, COLOR_ATTACHMENT0: 4, DEPTH_ATTACHMENT: 5,
      getParameter: () => null, bindFramebuffer() {}, invalidateFramebuffer: t => { if (t === 1) log.push(r.drawn.length); }};
    let f = {};
    r.getContext = () => gl; r.properties.get = t => t === a.target ? f : {};
    a.target.addEventListener('dispose', () => { f = {}; });
    const draw = r.render;
    r.render = (o, c) => { if (o === s) f = {__webglFramebuffer: {}, __webglMultisampledFramebuffer: {}}; draw(o, c); };
    a.render(s, camera); a.render(s, camera);
    r.getDrawingBufferSize = v => v.set(320, 180); r.getCurrentViewport = v => v.set(0, 0, 320, 180);
    a.render(s, camera); a.render(s, camera); assert.deepEqual(log, [7, 21]);
    const disposed = [];
    for (const edge of a._edges.children) { assert.equal(edge.geometry, a._mesh.geometry); edge.material.addEventListener('dispose', () => disposed.push('material')); }
    a._mesh.geometry.addEventListener('dispose', () => disposed.push('triangle'));
    a.dispose(); assert.deepEqual(disposed.sort(), ['material', 'material', 'triangle']);
  },
  'lights that are out, hidden or left out do not count'() { const r = fake(), {s, sun, spot, lamp} = world(), a = new VolumetricLight(r); sun.intensity = 0; spot.visible = false; a.render(s, camera); assert.deepEqual(a.lights, [lamp]); lamp.userData.volumetric = 0; a.render(s, camera); assert.equal(a.lights.length, 0); lamp.userData.volumetric = 3; a.render(s, camera); assert.equal(a._made.get('2').uniforms.color.value.r, 3); a.density = 0; a.render(s, camera); assert.equal(a.lights.length, 0); },
  'the shadow map of the light is read, and another kind of shadow makes another shader'() { const r = fake(), {s, sun} = world(), a = new VolumetricLight(r); sun.castShadow = true; a.render(s, camera); assert.ok(a._made.has('0')); sun.shadow.map = new THREE.WebGLRenderTarget(8, 8); a.render(s, camera); assert.equal(a._made.get('0s').uniforms.shadowMap.value, sun.shadow.map.texture); r.shadowMap.type = THREE.VSMShadowMap; a.render(s, camera); assert.ok('VSM' in a._made.get('0sv').defines); },
  'the settings of the renderer stay, also after a mistake in the scene'() { const r = fake(), {s} = world(), a = new VolumetricLight(r); a.render(s, camera); assert.equal(r.autoClear, true); assert.equal(r.alpha, .5); assert.ok(Math.abs(r.color.g - .2) < 1e-6); r.fails = true; assert.throws(() => a.render(s, camera)); assert.equal(r.target, null); assert.equal(r.autoClear, true); },
  'over(): what a game has drawn itself'() { const r = fake(), {s} = world(), a = new VolumetricLight(r), t = new THREE.WebGLRenderTarget(64, 64); code('VOLUMETRIC_DEPTH', () => a.over(t, s, camera)); t.depthTexture = new THREE.DepthTexture(64, 64); a.over(t, s, camera); assert.equal(r.drawn.length, 5); r.target = t; code('VOLUMETRIC_DEPTH', () => a.over(t, s, camera)); },
  'mistakes are named'() { const r = fake(), {s} = world(); code('VOLUMETRIC_RENDERER', () => new VolumetricLight({})); code('VOLUMETRIC_RENDERER', () => new VolumetricLight(fake({capabilities: {logarithmicDepthBuffer: true}}))); code('VOLUMETRIC_SETTING', () => new VolumetricLight(r, {densty: 1})); code('VOLUMETRIC_SETTING', () => new VolumetricLight(r, {wind: 1})); code('VOLUMETRIC_NUMBER', () => new VolumetricLight(r, {density: '1'})); code('VOLUMETRIC_NUMBER', () => new VolumetricLight(r).update(-1)); const a = new VolumetricLight(r); a.steps = 1e4; code('VOLUMETRIC_NUMBER', () => a.render(s, camera)); },
};
let bad = 0; for (const [name, f] of Object.entries(tests)) try { f(); console.log('ok  ', name); } catch (e) { bad++; console.log('FAIL', name, '\n', e.message.slice(0, 600)); }
console.log(bad ? `${bad} FAILED` : 'ALL OK'); process.exit(bad ? 1 : 0);
