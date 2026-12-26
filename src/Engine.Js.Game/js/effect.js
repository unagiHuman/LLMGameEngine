// The page of `engine effect` (view-effect.ps1): one effect alone, at some moments, by night and by day, beside a person of 1.7 m and a cube of 10 cm, with numbers. A tool for making a game, not a part of one.
// What a file shows: `export default` (or another name) is  the options of Particles | an Object3D | {object?, update(seconds, camera)} | a list of these | a function ({scene, camera, renderer}) that returns one of these or puts it into the scene itself.
import * as THREE from 'three';
import {Particles} from './particles.js';

const query = new URLSearchParams(location.search), times = (query.get('times') ?? '0.25,1,2,3').split(',').map(Number), name = query.get('name') ?? 'default', measure = query.get('measure'), STEP = 1 / 60, GREY = 0x808080, say = (what, v) => console.log(`EFFECT_${what} ${JSON.stringify(v)}`);
if (!times.length || !times.every((t, i) => Number.isFinite(t) && t >= 0 && t <= 120 && (!i || t > times[i - 1]))) throw Error('EFFECT_TIMES: seconds that go up, at most 120, as 0.25,1,2');
const renderer = new THREE.WebGLRenderer({antialias: true, preserveDrawingBuffer: true}); renderer.setSize(innerWidth, innerHeight); renderer.toneMapping = {none: THREE.NoToneMapping, agx: THREE.AgXToneMapping, neutral: THREE.NeutralToneMapping}[query.get('tone')] ?? THREE.ACESFilmicToneMapping; renderer.autoClear = false; renderer.shadowMap.enabled = true; document.body.append(renderer.domElement);

// ---------------------------------------------------------------- the stage
const stage = new THREE.Scene(), props = new THREE.Group(), sun = new THREE.DirectionalLight(), sky = new THREE.HemisphereLight(0xc8d8f0, 0x504a40), LOOKS = {night: {back: 0x0b1018, sun: .12, sky: .1}, day: {back: 0xa9c0d2, sun: 2.6, sky: 1.3}}; sun.position.set(-4, 8, 5); stage.add(sun, sky, props);
const lines = document.createElement('canvas'); lines.width = lines.height = 256; { const c = lines.getContext('2d'); c.fillStyle = '#6e7068'; c.fillRect(0, 0, 256, 256); c.fillStyle = '#5d5f58'; c.fillRect(0, 0, 256, 3); c.fillRect(0, 0, 3, 256); } const tiles = new THREE.CanvasTexture(lines); tiles.wrapS = tiles.wrapT = THREE.RepeatWrapping; tiles.repeat.set(60, 60); tiles.colorSpace = THREE.SRGBColorSpace; tiles.anisotropy = 8;
const floor = new THREE.Mesh(new THREE.PlaneGeometry(60, 60).rotateX(-Math.PI / 2), new THREE.MeshStandardMaterial({map: tiles, roughness: 1})), grey = new THREE.MeshStandardMaterial({color: 0x8a8f98, roughness: .9}), person = new THREE.Group(), cube = new THREE.Mesh(new THREE.BoxGeometry(.1, .1, .1).translate(0, .05, 0), new THREE.MeshStandardMaterial({color: 0xc05030}));
for (const [g, x, y] of [[new THREE.SphereGeometry(.11), 0, 1.59], [new THREE.CapsuleGeometry(.17, .38), 0, 1.13], [new THREE.CapsuleGeometry(.075, .68), -.09, .415], [new THREE.CapsuleGeometry(.075, .68), .09, .415], [new THREE.CapsuleGeometry(.05, .52), -.25, 1.08], [new THREE.CapsuleGeometry(.05, .52), .25, 1.08]]) { const m = new THREE.Mesh(g, grey); m.position.set(x, y, 0); person.add(m); } props.add(floor, person, cube);
const camera = new THREE.PerspectiveCamera(32, 1, .05, 400), place = (box, aspect) => { // the box fills the picture, seen from a little above
  camera.aspect = aspect; const half = Math.tan(camera.fov * Math.PI / 360), far = Math.max((box.max.y - box.min.y) / 2 / half, (box.max.x - box.min.x) / 2 / half / aspect) * 1.12 + .2, at = box.getCenter(new THREE.Vector3()).setZ(0); camera.position.set(at.x, at.y + far * .12, far); camera.near = far / 100; camera.far = far + 200; camera.lookAt(at); camera.updateProjectionMatrix(); camera.updateMatrixWorld();
};

// ---------------------------------------------------------------- the effect
const file = query.get('file'), module = await import('../../src/' + file); if (!(name in module)) throw Error(`EFFECT_EXPORT: src/${file} has no ${name === 'default' ? 'export default' : `export '${name}'`}. It has ${Object.keys(module).join(', ') || 'none'}`);
/** Made anew for each showing: {root, update(), particles}. */
// Pictures and models that an effect loads without waiting for them: they are there before it is looked at.
let loading = false; const missing = [], files = THREE.DefaultLoadingManager; files.onStart = () => { loading = true; }; files.onLoad = () => { loading = false; }; files.onError = url => missing.push(url);
const loaded = async () => { for (let n = 0; loading; n++) { if (n > 2000) throw Error('EFFECT_LOAD: its files were not loaded within 20 s'); await new Promise(done => setTimeout(done, 10)); } if (missing.length) throw Error(`EFFECT_LOAD: ${missing.join(', ')} could not be loaded`); };
async function make() {
  const root = new THREE.Group(), before = new Set(stage.children), parts = [], particles = []; stage.add(root);
  const take = v => {
    if (!v) return; if (Array.isArray(v)) return v.forEach(take); if (typeof v !== 'object') throw Error(`EFFECT_KIND: ${name} of src/${file} is ${typeof v}; options of Particles, an Object3D, {object, update}, a list or a function giving these`);
    if (v.isObject3D) { let up = v; while (up && up !== root) up = up.parent; if (!up) root.add(v); } else if (v.object || typeof v.update === 'function') { if (v.object) take(v.object); if (typeof v.update === 'function') parts.push(v); return; } else { v = new Particles(v); root.add(v); if (!v.rate) v.burst(Number(query.get('burst') ?? 40)); }
    if (typeof v.update === 'function') parts.push(v); if (v.type === 'Film') v.play();
  };
  const given = module[name]; take(typeof given === 'function' ? await given({scene: root, camera, renderer}) : given); for (const o of [...stage.children]) if (!before.has(o) && o !== root) root.add(o); root.traverse(o => { if (o.type === 'Particles') { particles.push(o); if (!parts.includes(o) && !parts.some(p => p.object)) parts.push(o); } }); let seen = false; root.traverse(o => { seen ||= o !== root; }); if (!seen) throw Error(`EFFECT_EMPTY: ${name} of src/${file} gives nothing to draw`);
  await loaded(); let frame = 0; return {root, particles, async to(time) { for (const n = Math.round(time / STEP); frame < n; frame++) for (const p of parts) await p.update(STEP, camera); }, end() { stage.remove(root); root.traverse(o => { o.geometry?.dispose(); [].concat(o.material ?? []).forEach(m => m.dispose()); }); }};
}
const draw = (look, x, y, w, h) => { stage.background = new THREE.Color(look.back); sun.intensity = look.sun; sky.intensity = look.sky; if (x !== null) { renderer.setViewport(x, y, w, h); renderer.setScissor(x, y, w, h); renderer.setScissorTest(true); } renderer.clear(); renderer.render(stage, camera); };
const ALONE = {back: GREY, sun: 1, sky: 1}, DARK = {back: 0x081020, sun: 1, sky: 1}, /* grey smoke is not seen on grey */ gl = renderer.getContext(), read = (x, y, w, h) => { const p = new Uint8Array(4 * w * h); gl.readPixels(x, y, w, h, gl.RGBA, gl.UNSIGNED_BYTE, p); return p; }, differs = (a, b, i, by) => Math.max(Math.abs(a[i] - b[i]), Math.abs(a[i + 1] - b[i + 1]), Math.abs(a[i + 2] - b[i + 2])) > by;

// ---------------------------------------------------------------- how large it is: seen alone on grey
let unseen = false; const W = innerWidth, H = innerHeight, box = new THREE.Box3(), look = query.get('box')?.split(',').map(Number);
if (look) { if (look.length !== 4 || !look.every(Number.isFinite)) throw Error('EFFECT_BOX: left,bottom,right,top in metres'); box.set(new THREE.Vector3(look[0], look[1], 0), new THREE.Vector3(look[2], look[3], 0)); }
else {
  const S = Math.min(W, H, 720); props.visible = false; camera.fov = 4;
  for (const half of [12, 2]) { // a wide look; a near one for what is small
    if (!box.isEmpty() && Math.max(box.max.x, -box.min.x, box.max.y) > 1.9) break; box.makeEmpty(); const e = await make(); camera.aspect = 1; camera.position.set(0, half * .8, half / Math.tan(2 * Math.PI / 180)); camera.near = 10; camera.far = 2000; camera.lookAt(0, half * .8, 0); camera.updateProjectionMatrix(); camera.updateMatrixWorld();
    for (const t of times) { await e.to(t); for (const alone of [ALONE, DARK]) { e.root.visible = false; draw(alone, 0, 0, S, S); const none = read(0, 0, S, S); e.root.visible = true; draw(alone, 0, 0, S, S); const p = read(0, 0, S, S); for (let y = 0, i = 0; y < S; y++) for (let x = 0; x < S; x++, i += 4) if (differs(p, none, i, 12)) box.expandByPoint(new THREE.Vector3(((x + .5) / S * 2 - 1) * half, ((y + .5) / S * 2 - 1) * half + half * .8, 0)); } }
    e.end();
  }
  camera.fov = 32; props.visible = true; unseen = box.isEmpty();
  if (unseen) { console.warn(`EFFECT_UNSEEN: nothing of it is seen at ${times.join(', ')} s within 12 m of the middle`); box.set(new THREE.Vector3(-1, 0, 0), new THREE.Vector3(1, 2, 0)); }
}
const size = box.getSize(new THREE.Vector3()); if (!look && !unseen) say('SIZE', {width: +size.x.toFixed(2), bottom: +box.min.y.toFixed(2), top: +box.max.y.toFixed(2)}); person.position.x = box.min.x - .45; cube.position.x = box.max.x + .12; const frame = box.clone().expandByPoint(new THREE.Vector3(box.max.x + .2, Math.min(0, box.min.y), 0)); if (!look && Math.max(size.x, size.y) > .8) { frame.expandByPoint(new THREE.Vector3(person.position.x - .35, 1.75, 0)); }

// ---------------------------------------------------------------- the time the GPU needs: a run with it and one without, at the size of a whole screen
if (measure !== null) {
  place(frame, W / H); const e = await make(), warm = Math.max(1, times.at(-1)); await e.to(warm); e.root.visible = measure !== 'without'; let t = warm; renderer.setAnimationLoop(async () => { t += STEP; if (measure !== 'without') await e.to(t); draw(LOOKS.night, 0, 0, W, H); });
} else {
  const columns = Math.min(times.length, Math.ceil(Math.sqrt(times.length * 2 * W / H / 1.1))), rows = Math.ceil(times.length / columns), w = Math.floor(W / columns), h = Math.floor(H / rows / 2), e = await make(), label = (text, x, y) => { const d = document.createElement('div'); d.textContent = text; d.style.cssText = `position:absolute;left:${x + 8}px;top:${y + 5}px;font:15px sans-serif;color:#fff;background:rgba(0,0,0,.5);padding:1px 6px`; document.body.append(d); }; place(frame, w / h); const table = [];
  for (const [n, t] of times.entries()) {
    await e.to(t); const x = n % columns * w, row = Math.floor(n / columns), line = {at: t, particles: e.particles.reduce((a, p) => a + p.alive, 0)}, y0 = H - (row * 2 + 1) * h; props.visible = false; draw(ALONE, x, y0, w, h); const alone = read(x, y0, w, h); e.root.visible = false; draw(ALONE, x, y0, w, h); const none = read(x, y0, w, h); props.visible = true; const mask = []; for (let i = 0; i < alone.length; i += 4) if (differs(alone, none, i, 6)) mask.push(i); line.covers = +(100 * mask.length / w / h).toFixed(1);
    for (const [k, when] of ['night', 'day'].entries()) {
      const y = H - (row * 2 + k + 1) * h; draw(LOOKS[when], x, y, w, h); const without = read(x, y, w, h); e.root.visible = true; draw(LOOKS[when], x, y, w, h); const p = read(x, y, w, h); e.root.visible = false; let white = 0, off = 0, bright = 0; for (const i of mask) { if (Math.max(p[i] - without[i], p[i + 1] - without[i + 1], p[i + 2] - without[i + 2]) > 60) bright++; if (Math.min(p[i], p[i + 1], p[i + 2]) >= 240) white++; off += Math.max(Math.abs(p[i] - without[i]), Math.abs(p[i + 1] - without[i + 1]), Math.abs(p[i + 2] - without[i + 2])); }
      line[when] = {white: bright ? Math.min(100, Math.round(100 * white / bright)) : 0, contrast: mask.length ? Math.round(off / mask.length) : 0}; label(`${t} s  ${when}`, x, H - y - h);
    }
    e.root.visible = true; table.push(line); say('AT', line);
  }
  const worst = (when, k, f) => f(...table.filter(l => l.covers > .05).map(l => l[when][k])), hint = (code, text) => console.log(`EFFECT_HINT ${code}: ${text}`), some = table.some(l => l.covers > .05);
  if (table.some(l => l.covers > .5 && l.night.white > 25)) hint('WHITE', `up to ${worst('night', 'white', Math.max)} % of its bright part is plain white by night: its colours are lost. Lower brightness or opacity, or have fewer over each other`);
  if (some && worst('day', 'contrast', Math.max) < 12) hint('FAINT_BY_DAY', `by day it differs from what is behind it by ${worst('day', 'contrast', Math.max)} of 255 at most: hardly seen`); if (some && worst('night', 'contrast', Math.max) < 12) hint('FAINT_BY_NIGHT', `by night it differs from what is behind it by ${worst('night', 'contrast', Math.max)} of 255 at most: hardly seen`);
  if (e.particles.some(p => p.dropped)) hint('MOST', 'more particles are born than max allows'); if (box.max.x > 11.9 || box.min.x < -11.9 || box.max.y > 21) hint('LARGE', 'it goes out of the 24 m that are looked at; give -Box'); if (box.min.y < -.15) hint('UNDER', `it reaches ${(-box.min.y).toFixed(2)} m under the floor`); say('SHEET', {times, columns, rows: rows * 2, cell: [w, h]});
}
