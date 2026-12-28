// Has every shader of a scene made before the scene is first drawn, behind a loading picture that goes on moving.
//
//   import {prepare} from '../js/engine/prepare.js';
//   prepare(renderer, scene, camera, {progress: k => { bar.style.width = k * 100 + '%'; }}).then(() => {
//     loading.remove(); renderer.setAnimationLoop(draw);
//   });
//
// It is three.js's own compileAsync, asked for one kind of thing at a time: things that are hidden or out of sight too, each with the lights
// and the fog of the scene. The same steps run in a browser. Docs: spec/js-prepare-v1.md.
const STEP = 50, PATIENCE = 10000; // ms of work between two frames; ms without anything getting ready before it goes on

const drawable = o => o.isMesh || o.isPoints || o.isLine || o.isSprite;
const layout = g => g ? [!!g.index, ...Object.entries(g.attributes).map(([k, a]) => [k, a.itemSize, a.normalized, (a.array ?? a.data?.array)?.constructor.name]).sort(),
  Object.entries(g.morphAttributes).map(([k, a]) => [k, a.length])].join() : '';
/** Things of one kind share their shader. A kind too few costs a stop later, a kind too many almost nothing. */
const kind = (o, m) => [[m].flat().map(x => x?.uuid), o.type, o.isInstancedMesh ? [!!o.instanceColor, !!o.morphTexture, o.uuid] : '', !!o.isBatchedMesh, o.skeleton?.bones.length, o.castShadow, o.receiveShadow, layout(o.geometry)].join('|');
const name = (o, m) => `${o.name || o.type} (${[m].flat().map(x => x?.name || x?.type).join(', ')})`;
/** The next frame. Where none comes (a tab in the background, a module that is still loading) time alone. */
const pause = () => new Promise(go => { let done = false; const on = () => { if (!done) { done = true; clearTimeout(timer); go(); } }, timer = setTimeout(on, 100); requestAnimationFrame(on); });
const wrong = text => { throw new Error(text); };

/**
 * Resolves when everything in the scene can be drawn without a stop for its shaders. Draw the scene only then.
 * target: the render target the scene is drawn into (EffectComposer: composer.readBuffer; TSL: the pass node itself), when it is not the canvas.
 * also: [[object, material], ...] for materials that things of the scene put on later.
 * progress(k): 0 to 1, before each frame in which something happened.
 * Returns {kinds, seconds, failed: [{name, reason}]}: what the graphics system refused, also told on the console.
 */
export async function prepare(renderer, scene, camera, options = {}) {
  if (typeof renderer?.compileAsync !== 'function') wrong('PREPARE_RENDERER: the first argument is the renderer: prepare(renderer, scene, camera)');
  if (!scene?.isScene) wrong('PREPARE_SCENE: the second argument is the scene that is drawn');
  if (!camera?.isCamera) wrong('PREPARE_CAMERA: the third argument is the camera');
  for (const k in options) if (!['target', 'also', 'progress'].includes(k)) wrong(`PREPARE_SETTING: '${k}' is unknown; there are target, also, progress`);
  const {target = null, also = [], progress} = options, pass = target?.isPassNode ? target : null, into = pass ? pass.renderTarget : target;
  if (into && !into.isRenderTarget) wrong('PREPARE_SETTING: target is a render target or a pass node');
  for (const pair of also) if (!pair?.[0]?.isObject3D || ![pair[1]].flat()[0]?.isMaterial) wrong('PREPARE_SETTING: also is a list of [object, material]');
  const began = performance.now(), nodes = renderer.isWebGLRenderer !== true, failed = [];
  if (nodes && renderer._initialized !== true) await renderer.init(); // r174 throws at the second call
  if (pass) { into.samples = renderer.backend.isWebGLBackend ? 0 : pass.options?.samples ?? renderer.samples; into.texture.type = renderer.getColorBufferType?.() ?? into.texture.type; } // as the pass itself does at its first picture

  const first = [], rest = [], known = new Set(), add = (o, m) => { if (!m) return; const k = kind(o, m); if (known.has(k)) rest.push([o, m]); else { known.add(k); first.push([o, m]); } };
  scene.traverse(o => { if (drawable(o)) add(o, o.material); });
  for (const [o, m] of also) add(o, m);
  // A run with fixed time steps (--capture, --self-test) must begin at the same frame each time: everything is asked for at once, and the first draw waits.
  const stepped = globalThis.__randomSeed !== undefined, todo = [...first, ...rest], total = todo.length || 1;
  let waiting = 0, asked = 0, last = performance.now(), wake = null;
  const step = nodes ? withNodes : withGL, going = new Set();
  function ask([o, m]) {
    const job = {name: name(o, m)}, end = reason => { if (!going.delete(job)) return; waiting--; last = performance.now(); if (reason) fail(job, reason); wake?.(); };
    waiting++; going.add(job); let promise; const was = o.material; o.material = m;
    try { promise = step(o, end); } catch (e) { end(String(e?.message ?? e)); return; } finally { o.material = was; }
    promise.then(() => end(), e => end(String(e?.message ?? e)));
  }
  function fail(job, reason) { failed.push({name: job.name, reason}); console.warn(`PREPARE_FAILED: ${job.name}: ${reason}`); }
  const tell = () => progress?.((asked + Math.max(0, asked - waiting)) / total / 2);

  /** WebGLRenderer: compile() takes the things from one object and the lights, the fog and the environment from the scene. */
  function withGL(o) {
    const was = renderer.getRenderTarget(), face = renderer.getActiveCubeFace(), level = renderer.getActiveMipmapLevel(); renderer.setRenderTarget(into);
    try { return renderer.compileAsync({traverse: f => f(o), traverseVisible() {}}, camera, scene); } finally { renderer.setRenderTarget(was, face, level); }
  }
  /** WebGPURenderer: it only knows the fog and the environment when it is given the whole scene, so everything else steps aside for a moment. */
  function withNodes(o, end) {
    const back = [], set = (a, k, v) => { if (a[k] !== v) { const old = a[k]; back.push(() => { a[k] = old; }); a[k] = v; } };
    const walk = (a, seen) => { seen &&= a.visible; if (a !== o && (drawable(a) || a.isLight && !seen)) set(a.layers, 'mask', 0); if (a.isLOD) set(a, 'autoUpdate', false); for (const c of a.children) walk(c, seen); };
    walk(scene, true); for (let a = o; a; a = a.parent) set(a, 'visible', true); set(o, 'frustumCulled', false); set(o.layers, 'mask', camera.layers.mask);
    // What is drawn to the canvas goes through a picture of the renderer's own when there is a tone mapping or a colour space.
    const was = renderer.getRenderTarget(), face = renderer.getActiveCubeFace(), level = renderer.getActiveMipmapLevel(), mrt = renderer.getMRT();
    renderer.setRenderTarget(null); renderer.setRenderTarget(into ?? renderer._getFrameBufferTarget?.() ?? null); if (into) renderer.setMRT(pass ? pass.getMRT() : mrt);
    // three.js forgets a pipeline that WebGPU refuses, and its promise never ends.
    const device = renderer.backend.device, make = device?.createRenderPipelineAsync;
    if (make) device.createRenderPipelineAsync = d => make.call(device, d).catch(e => { end(e.message); return device.createRenderPipeline(d); });
    try { return renderer.compileAsync(scene, camera); }
    finally { if (make) delete device.createRenderPipelineAsync; renderer.setRenderTarget(was, face, level); renderer.setMRT(mrt); while (back.length) back.pop()(); }
  }

  while (todo.length) {
    const t = performance.now(); do { ask(todo.shift()); asked++; } while (todo.length && (stepped || performance.now() - t < STEP));
    if (!stepped) { tell(); await pause(); }
  }
  last = performance.now();
  while (waiting && !stepped) {
    tell(); await Promise.race([pause(), new Promise(go => { wake = go; })]);
    if (performance.now() - last > PATIENCE) { for (const job of going) fail(job, 'not ready after 10 s, the reason may be on the console'); going.clear(); waiting = 0; }
  }
  progress?.(1);
  return {kinds: first.length, seconds: (performance.now() - began) / 1000, failed};
}
