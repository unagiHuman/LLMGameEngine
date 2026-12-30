// node eng/verify-js-lens.mjs (Node 24, no GPU). For the image, see pages/look.
import assert from 'node:assert/strict';
import {registerHooks} from 'node:module';
import {readFileSync} from 'node:fs';
const url = new URL('../third_party/three/r174/build/three.module.js', import.meta.url).href;
registerHooks({resolve: (s, c, next) => s === 'three' ? {url, shortCircuit: true} : next(s,c)});
const T = await import('three'), {Lens} = await import('../src/Engine.Js.Game/js/lens.js');
const {VolumetricLight} = await import('../src/Engine.Js.Game/js/volumetric.js');
const {GLTFLoader} = await import('../third_party/three/r174/examples/jsm/loaders/GLTFLoader.js');
const scene = new T.Scene(), camera = new T.PerspectiveCamera(45, 1, .05, 80);
function fake() {
  return {
    isWebGLRenderer: true, capabilities: {}, autoClear: true, shadowMap: {}, target: null, draws: [],
    getContext: () => ({getContextAttributes: () => ({antialias: true})}), properties: {get: () => ({})},
    getRenderTarget() { return this.target; }, setRenderTarget(t) { this.target = t; },
    getDrawingBufferSize: v => v.set(641, 359), getClearColor() {}, setClearColor() {}, getClearAlpha() { return 1; }, clear() {},
    render(o,c) {
      this.draws.push({o, target: this.target, material: o.material});
      c.updateMatrixWorld();
      if (this.failAt === this.draws.length) throw Error('draw failed');
    }
  };
}
const near = (a,b) => assert.ok(Math.abs(a-b) < 1e-6, a + ' != ' + b);
const code = (code, f) => assert.throws(f, e => e.code === code && e.message.startsWith(code));
const bytes = readFileSync(new URL('./binary-sdk/examples/js-character/src/hero.glb', import.meta.url));
const hero = (await new GLTFLoader().parseAsync(bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.length), '')).scene;
const checks = {
  'signed circle of confusion, exact focus, odd sizes, one scene draw'() {
    const r = fake(), l = new Lens(r);
    l.render(scene,camera);
    assert.equal(l.distance, 4); assert.equal(l.target.samples, 4);
    assert.equal(r.target, null); assert.equal(r.draws.filter(x => x.o === scene).length, 1);
    assert.deepEqual(r.draws.map(x => x.target && [x.target.width,x.target.height]), [[641,359],[321,180],[41,23],[321,180],null]);
    const radius = z => {
      const d = new T.Vector3(0,0,-z).project(camera).z * .5 + .5;
      const {x,y} = l._inputs.coc.value;
      return 2 * (x + (d-1) * y);
    };
    near(radius(4), 0);
    near(radius(8), 641 * 50 ** 2 / (2 * 2 * 36 * (4000-50)) * .5);
    assert(radius(3) < 0);
    const old = radius(8); l.fStop *= 2; l.render(scene,camera); near(radius(8), old / 2);
    assert.equal(l._inputs.depth.value, null);
  },
  'world points, callbacks, axis depth and turned cameras'() {
    const r = fake(), c = camera.clone(), l = new Lens(r, {pull: 0, focus: [6,0,-3]});
    l.render(scene,c); near(l.distance, 3);
    c.position.set(3,0,0); c.lookAt(-10,0,0);
    l.focus = cam => { assert.equal(cam,c); return new T.Vector3(-2,0,3); };
    l.render(scene,c); near(l.distance, 5);
    l.focus = [7,0,0]; l.render(scene,c); near(l.distance, 5);
  },
  'hero without eyes, named eyes take precedence and follow animated parents'() {
    const r = fake(), l = new Lens(r, {focus: hero, pull: 0});
    hero.position.z = -3; hero.rotation.y = .7;
    l.render(scene,camera);
    near(l.distance, -hero.getObjectByName('head').getWorldPosition(new T.Vector3()).z);
    const root = new T.Group(), head = new T.Bone(), left = new T.Bone(), right = new T.Bone();
    root.add(head); head.add(left,right); head.name = 'Head'; left.name = 'LeftEye'; right.name = 'Eye_R';
    root.position.z = -5; left.position.z = .2; right.position.z = .1;
    l.focus = root; l.render(scene,camera); near(l.distance, 4.85);
    head.position.z = 1; l.render(scene,camera); near(l.distance, 3.85);
  },
  'pull is independent of frame rate, cut snaps'() {
    const move = frames => {
      const l = new Lens(fake(), {focus: 1, pull: .4});
      l.render(scene,camera); l.focus = 10;
      for (let i=0; i<frames; i++) l.render(scene,camera,.4/frames);
      const d = l.distance; l.reset().render(scene,camera,0); near(l.distance,10);
      return d;
    };
    near(move(1), 1/.19); near(move(12), move(48));
  },
  'VolumetricLight shares depth, direct and over, screen or target'() {
    const r = fake(), air = new VolumetricLight(r), l = new Lens(r,{air});
    const out = r.target = new T.WebGLRenderTarget(320,200);
    let depth, picture;
    const render = r.render;
    r.render = function(o,c) {
      if (o.material === l._reduce) { depth = l._inputs.depth.value; picture = l._inputs.picture.value; }
      render.call(this,o,c);
    };
    scene.add(new T.DirectionalLight()); l.render(scene,camera);
    assert.equal(r.draws.filter(x => x.o === scene).length,1);
    assert.equal(depth,air.target.depthTexture); assert.equal(picture,l._lit.texture);
    assert.equal(r.draws.at(-1).target,out); assert.equal(l._small.width,160);
    r.draws.length = 0;
    const input = new T.WebGLRenderTarget(500,300,{depthTexture:new T.DepthTexture(500,300)});
    l.over(input,scene,camera);
    assert(!r.draws.some(x => x.o === scene || x.target === input));
    assert.equal(depth,input.depthTexture); assert.equal(l._small.width,250);
    l.air = null; l.over(input,scene,camera); assert.equal(picture,input.texture);
  },
  'state after failed draw and resource disposal'() {
    const r = fake(), l = new Lens(r);
    r.autoClear = false; r.failAt = 3; const out = r.target = new T.WebGLRenderTarget(63,57);
    assert.throws(() => l.render(scene,camera), /draw failed/);
    assert.equal(r.target,out); assert.equal(r.autoClear,false); assert.equal(l._inputs.picture.value,null);
    const disposable = [l.target,l._lit,l._small,l._tiles,l._layers,l._reduce,l._max,l._gather,l._finish,l._mesh.geometry];
    let n = 0; disposable.forEach(t => t.addEventListener('dispose',()=>n++));
    l.dispose(); assert.equal(n,disposable.length);
  },
  'only the full canvas is given up, never a scissored one or the first frame'() {
    const r = fake(), l = new Lens(r), dropped = [];
    const gl = {DRAW_FRAMEBUFFER: 1, READ_FRAMEBUFFER: 2, COLOR: 3, COLOR_ATTACHMENT0: 4, DEPTH_ATTACHMENT: 5,
      invalidateFramebuffer(t, list) { if (t === 1) dropped.push(list.slice()); }, getParameter() {return null;}, bindFramebuffer() {}};
    r.getContext = () => gl;
    const frame = {__webglFramebuffer: {}, __webglMultisampledFramebuffer: {}};
    r.properties.get = t => t === l.target ? frame : {};
    r.autoClearColor = true;
    r.getScissorTest = () => false;
    r.getCurrentViewport = v => v.set(0,0,641,359);
    l.render(scene,camera); assert.equal(dropped.length,0);
    l.render(scene,camera); assert.deepEqual(dropped,[[3]]);
    r.getScissorTest = () => true;
    l.render(scene,camera); assert.equal(dropped.length,1);
    r.getScissorTest = () => false;
    r.getCurrentViewport = v => v.set(0,0,123,45);
    l.render(scene,camera); assert.equal(dropped.length,1);
  },
  'invalid input is diagnosed'() {
    const r = fake(), l = new Lens(r);
    code('LENS_RENDERER', () => new Lens({}));
    code('LENS_SETTING', () => new Lens(r,{aperture:2}));
    code('LENS_SETTING', () => new Lens(r,{fStop:0}));
    code('LENS_SETTING', () => new Lens(r,{air:new VolumetricLight(fake())}));
    code('LENS_DEPTH', () => l.over(new T.WebGLRenderTarget(),scene,camera));
    code('LENS_RENDERER', () => l.render(scene,new T.OrthographicCamera()));
    l.focus = [1,2,NaN]; code('LENS_FOCUS', () => l.render(scene,camera));
    l.focus = -5; code('LENS_FOCUS', () => l.render(scene,camera));
    r.target = l.target; code('LENS_DEPTH', () => l.over(l.target,scene,camera));
  }
};
for (const [name, check] of Object.entries(checks)) { check(); console.log('ok', name); }
console.log('LENS PASS');
