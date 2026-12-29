// --collect-scenes: a run that collects the translated shaders of a game (--shader-package-out) without playing through all of it.
// Whenever a scene shows things of a kind it has not shown before, that one picture has everything in it: hidden things, those out of
// view or in other layers and every level of an LOD, with the shadows and the passes behind it. three.js then makes what each of
// them needs, as Unity makes the variants of a scene's materials. The game's files stay as they are: three.js tells each new Scene
// to its developer tools (__THREE_DEVTOOLS__). Not seen: what the game has not put into a scene yet; play on until it has.
const drawable = o => (o.isMesh || o.isPoints || o.isLine || o.isSprite) && o.material && o.geometry;
const layout = g => [!!g.index, ...Object.entries(g.attributes).map(([name, a]) => [name, a.itemSize, a.normalized]).sort(), ...Object.keys(g.morphAttributes)].join();
// Never less than what three.js tells programs apart by; more only draws the scene once more.
const kind = o => [[o.material].flat().map(m => m ? m.uuid + m.version : ''), o.type, !!o.isInstancedMesh, !!o.instanceColor, !!o.isBatchedMesh, o.castShadow, o.receiveShadow, layout(o.geometry)].join('|');

export function collectShaders(global) {
  const seen = new Map(), stats = {scenes: 0, pictures: 0, kinds: 0}, open = []; let busy = false;
  const begin = (scene, camera, target) => {
    if (busy) return null; // a picture inside of one that has everything
    const place = [scene.uuid, ...target ? [target.texture.type, target.texture.format, target.samples, target.textures?.length] : ['canvas']].join('|');
    if (!seen.has(place)) seen.set(place, new Set());
    const known = seen.get(place), things = [], lights = []; let fresh = false;
    // A light that is off stays off: another set of lights is another shader for everything.
    const dark = new Set(); (function walk(o, on) { on &&= o.visible; if (o.isLight) { if (on) lights.push(o.type + o.castShadow); else dark.add(o); } if (drawable(o)) things.push(o); for (const c of o.children) walk(c, on); })(scene, true);
    const light = lights.sort().join();
    for (const o of things) { const k = light + '|' + kind(o); if (!known.has(k)) { known.add(k); fresh = true; stats.kinds++; } }
    if (!fresh) return null;
    const back = [], set = (o, name, value) => { const old = o[name]; if (old !== value) { back.push(() => { o[name] = old; }); o[name] = value; } };
    scene.traverse(o => { set(o, 'visible', !dark.has(o)); if (o.isLOD) set(o, 'autoUpdate', false); });
    for (const o of things) { set(o, 'frustumCulled', false); set(o.layers, 'mask', o.layers.mask | camera.layers.mask); }
    busy = global.__engineCollects = true; stats.pictures++; // lamp-shadows.js then draws the shadows of lamps out of view too
    const end = () => { if (busy) { busy = global.__engineCollects = false; while (back.length) back.pop()(); } };
    queueMicrotask(end); return end; // render() ends in onAfterRender; compileAsync() never calls it
  };
  const watch = scene => {
    stats.scenes++; let before = scene.onBeforeRender, after = scene.onAfterRender; // the game may set its own at any time
    Object.defineProperty(scene, 'onBeforeRender', {configurable: true, set: f => { before = f; }, get: () => function (renderer, s, camera, target) { before.apply(this, arguments); open.push(begin(scene, camera, target)); }});
    Object.defineProperty(scene, 'onAfterRender', {configurable: true, set: f => { after = f; }, get: () => function () { open.pop()?.(); after.apply(this, arguments); }});
  };
  const tools = new EventTarget(); tools.addEventListener('observe', e => { if (e.detail?.isScene) watch(e.detail); });
  global.__THREE_DEVTOOLS__ = tools; return stats;
}
