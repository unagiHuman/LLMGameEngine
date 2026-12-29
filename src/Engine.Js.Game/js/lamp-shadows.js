// Shadows of many lamps, for lamps.js. three.js gives each lamp that casts a texture of its own (a shader holds 16) and draws the scene for each
// again every frame (six times for a PointLight). Here all lie in one picture, cut into square tiles, one for each side of a lamp, and
//   a side is drawn again only when something in it moved, changed, came or went, or the lamp itself did,
//   at most AT_ONCE sides in one picture, near ones and those that waited first: the others follow in the next pictures,
//   sides that nobody sees now, and sides with nothing in them that casts, are not drawn,
//   while there is room every side has the size the page gave (shadow.mapSize); then the lamps that look small give way first.
// Drawing is left to three.js: its WebGLShadowMap.render gets stand-ins for the lamps whose map is a tile, and for the scene only what may be in it.
// The shader is three.js's own text (getShadow, getPointShadow) with another look-up. Docs: spec/js-lamps-v1.md.
import {BasicShadowMap, Frustum, Matrix4, NearestFilter, PCFShadowMap, PCFSoftShadowMap, ShaderChunk, Sphere, Vector2, Vector3, Vector4, WebGLRenderTarget} from 'three';

const NONE = 0x7fffffff, TEXELS = 6, SMALLEST = 32, SIDES = 63, AT_ONCE = 60; // AT_ONCE: sides drawn again in one picture; what never had a shadow comes on top
export const RECORD = TEXELS; // texels of the lamps' texture for each lamp that casts
const phone = () => /iPhone|iPad|Android/.test(globalThis.navigator?.userAgent ?? '');
const atlas = new WebGLRenderTarget(1, 1, {minFilter: NearestFilter, magFilter: NearestFilter}); atlas.scissorTest = true; atlas.texture.name = 'lamp shadows'; atlas.texture.generateMipmaps = false;
atlas.texture.isRenderTargetTexture = false; atlas.texture.clone = () => atlas.texture; // three.js copies the uniforms of a material, but not the texture of a target: this one is for all
export const shade = atlas.texture;

// ---------------------------------------------------------------- the shader
/** The functions of three.js for one kind of shadow map (renderer.shadowMap.type), looking into the tiles. */
export function shadowText(type) {
  const c = ShaderChunk.shadowmap_pars_fragment, from = c.indexOf('float getShadow('), to = c.lastIndexOf('#endif'), kind = {[BasicShadowMap]: 'BASIC', [PCFShadowMap]: 'PCF', [PCFSoftShadowMap]: 'PCF_SOFT'}[type];
  const own = c.slice(from, to).replaceAll('sampler2D shadowMap, ', '').replaceAll('texture2DCompare( shadowMap, ', 'lampCompare( ').replace(/#elif defined\( SHADOWMAP_TYPE_VSM \)\s*shadow = VSMShadow\([^;]*;/, '').replaceAll('SHADOWMAP_TYPE_', 'LAMP_TYPE_').replace(/\bgetShadow\(/g, 'lampFlatShadow(').replace(/\bgetPointShadow\(/g, 'lampCubeShadow(').replace(/\bcubeToUV\(/g, 'lampCubeToUV(');
  return `
#define LAMP_SHADOWS
#define LAMP_TYPE_${kind}
uniform highp sampler2D lampShade; uvec4 lampRound; uvec2 lampPoles; float lampTile; bool lampCube;
float lampCompare(vec2 uv, float z) {
  uint at = lampRound.x; if (lampCube) { vec2 g = uv * vec2(4., 2.), c = clamp(floor(g), vec2(0.), vec2(3., 1.)); uv = g - c; at = c.y > .5 ? lampRound[int(c.x)] : lampPoles[c.x > 1.5 ? 1 : 0]; }
  if (at == ${NONE}u) return 1.; vec4 v = texelFetch(lampShade, ivec2(int(at & 65535u), int(at >> 16u)) + ivec2(clamp(floor(uv * lampTile), vec2(0.), vec2(lampTile - 1.))), 0);
  return step(z, dot(v, vec4(vec3(255. / 256.) / vec3(1., 256., 65536.), 1. / 16777216.)));
}
${own}
/** How much of the lamp's light comes to p (as the camera sees it); n: the surface there. */
float lampShadow(uint caster, vec3 p, vec3 n) {
  uint r = uint(lampAt[2].w) + (caster - 1u) * ${TEXELS}u; uvec4 a = lampTexel(r), b = lampTexel(r + 1u); if (a.x == 0u) return 1.; lampTile = float(a.x); float size = dot(viewMatrix[0].xyz, viewMatrix[0].xyz);
  vec3 w = ((p - viewMatrix[3].xyz) * mat3(viewMatrix)) / size + (n * mat3(viewMatrix)) / sqrt(size) * uintBitsToFloat(a.w), m = uintBitsToFloat(b.xyz); float soft = uintBitsToFloat(a.y), off = uintBitsToFloat(a.z);
  if (b.w == ${NONE}u) { lampCube = true; lampRound = lampTexel(r + 2u); lampPoles = lampTexel(r + 3u).xy; return lampCubeShadow(vec2(lampTile), m.x, off, soft, vec4(w - uintBitsToFloat(lampTexel(r + 4u).xyz), 1.), m.y, m.z); }
  lampCube = false; lampRound = uvec4(b.w); return lampFlatShadow(vec2(lampTile), m.x, off, soft, mat4(uintBitsToFloat(lampTexel(r + 2u)), uintBitsToFloat(lampTexel(r + 3u)), uintBitsToFloat(lampTexel(r + 4u)), uintBitsToFloat(lampTexel(r + 5u))) * vec4(w, 1.));
}
`;
}

// ---------------------------------------------------------------- the picture and its tiles
class Tiles {
  constructor() { this.size = 0; this.free = new Map(); }
  reset(size) { this.size = size; this.free.clear(); this.free.set(size, new Set([0])); }
  /** x + y * 65536 of a free square, or -1. */
  take(size) {
    let s = size; while (s <= this.size && !this.free.get(s)?.size) s *= 2; if (s > this.size) return -1; const [at] = this.free.get(s); this.free.get(s).delete(at);
    while (s > size) { s /= 2; let f = this.free.get(s); if (!f) this.free.set(s, f = new Set()); f.add(at + s); f.add(at + s * 65536); f.add(at + s * 65537); } return at;
  }
  give(at, size) {
    for (; size < this.size; size *= 2) { let f = this.free.get(size); if (!f) this.free.set(size, f = new Set()); const x = at % 65536, y = (at - x) / 65536, px = x - x % (size * 2), py = y - y % (size * 2), all = [px + py * 65536, px + size + py * 65536, px + (py + size) * 65536, px + size + (py + size) * 65536];
      if (!all.every(a => a === at || f.has(a))) { f.add(at); return; } for (const a of all) f.delete(a); at = all[0]; } // four free ones side by side are one of the next size
    this.free.set(this.size, new Set([0]));
  }
}
const tiles = new Tiles(), held = new Map(); let owner = null, texture = null, tick = 0; // held: lamp -> Lamp, all scenes
const forget = () => { for (const l of held.values()) l.drop(); held.clear(); };

// A lamp's sides, in the order of three.js's PointLightShadow: +x -x +z -z +y -y. Where the shader looks for each: round (4 cells), poles (2).
const AXIS = [0, 0, 2, 2, 1, 1], SIGN = [1, -1, 1, -1, 1, -1], CELL = [2, 0, 3, 1, 5, 4];
class Lamp {
  constructor(light) { this.light = light; this.scene = null; this.size = 0; this.wish = 0; this.at = new Array(6).fill(-1); this.stale = SIDES; this.empty = 0; this.seen = 0; this.used = 0; this.lists = null; this.waits = 0; this.was = new Float64Array(11).fill(NaN); this.place = new Vector3(); this.drawn = new Float64Array(5).fill(NaN); this.dir = new Vector3(); this.reach = 0; this.near = 1; this.many = 0; this.sides = light.isPointLight ? 6 : 1; }
  free(i) { if (this.at[i] >= 0) { tiles.give(this.at[i], this.size); this.at[i] = -1; } this.stale |= 1 << i; }
  drop() { for (let i = 0; i < 6; i++) this.free(i); this.size = 0; }
  /** Sides without a picture. */
  none() { let bits = 0; for (let i = 0; i < this.sides; i++) if (this.at[i] < 0) bits |= 1 << i; return bits; }
  moved() { const p = this.place, d = this.drawn; return p.x !== d[0] || p.y !== d[1] || p.z !== d[2]; }
  /** Has the lamp itself changed? */
  look() {
    const l = this.light, e = l.matrixWorld.elements, s = l.shadow, was = this.was, now = _now; now[0] = e[12]; now[1] = e[13]; now[2] = e[14]; now[3] = l.distance || s.camera.far; now[4] = s.camera.near; now[5] = now[6] = now[7] = now[8] = now[9] = now[10] = 0;
    if (this.sides === 1) { const t = l.target.matrixWorld.elements; now[5] = t[12]; now[6] = t[13]; now[7] = t[14]; now[8] = l.angle; now[9] = s.focus; now[10] = s.mapSize.x / s.mapSize.y; }
    let same = true; for (let i = 0; i < 11; i++) if (now[i] !== was[i]) { was[i] = now[i]; same = false; } if (same) return; this.stale = SIDES; this.empty = 0; this.place.set(now[0], now[1], now[2]); this.reach = now[3]; if (this.sides === 1) this.dir.set(now[5], now[6], now[7]).sub(this.place).normalize();
  }
  /** Which sides a ball touches, as bits. */
  touch(x, y, z, r) {
    x -= this.place.x; y -= this.place.y; z -= this.place.z; if (r === Infinity) return this.sides === 6 ? SIDES : 1; const d2 = x * x + y * y + z * z, far = this.reach + r; if (d2 > far * far) return 0;
    if (this.sides === 1) { const a = this.light.angle * (this.light.shadow.focus ?? 1), along = x * this.dir.x + y * this.dir.y + z * this.dir.z; return a < 1.5 && Math.cos(a) * Math.sqrt(Math.max(d2 - along * along, 0)) - Math.sin(a) * along > r * 1.05 + this.reach * .01 ? 0 : 1; }
    const w = r * 1.4143, ax = Math.abs(x), ay = Math.abs(y), az = Math.abs(z); let bits = 0;
    for (let i = 0; i < 6; i++) { const k = AXIS[i], c = SIGN[i] * (k === 0 ? x : k === 1 ? y : z) + w; if (k === 0 ? c >= ay && c >= az : k === 1 ? c >= ax && c >= az : c >= ax && c >= ay) bits |= 1 << i; } return bits;
  }
}
const _now = new Float64Array(11), _ball = new Sphere(), _frustum = new Frustum(), _matrix = new Matrix4(), _eye = new Vector3();

// ---------------------------------------------------------------- what moved
const numbers = v => { let h = 0, i = 1; const go = v => { i = i * 1.37 % 97 + 1; if (typeof v === 'number') h += v * i; else if (typeof v === 'boolean') h += v ? i : 0; else if (v?.isTexture) h += (v.id + v.version * 17) * i; else if (v?.elements) for (const n of v.elements) go(n); else if (ArrayBuffer.isView(v) || Array.isArray(v)) for (const n of v) go(n); else if (v?.toArray) for (const n of v.toArray()) go(n); }; go(v); return h; };
/** A material that makes the shadow, given by the page: what of it may change. NaN: nobody can tell. */
const maker = m => { if (!m) return 0; if (Object.hasOwn(m, 'onBeforeCompile')) return NaN; let h = m.id + m.version * 1.7 + (m.map?.id ?? 0) * .3 + (m.map?.version ?? 0) * .7 + (m.alphaTest ?? 0) * 3.1; if (m.uniforms) { let i = 1; for (const k in m.uniforms) h += numbers(m.uniforms[k].value) * (i = i * 1.61 % 89 + 1); } return h; };
const look = m => (m.id * 1.13 + (m.visible ? 5 : 0) + m.side * 7.1 + (m.shadowSide ?? 9) * 11.3 + (m.wireframe ? 3.3 : 0) + (m.alphaTest ?? 0) * 13.7 + (m.map ? m.map.id * .37 + m.map.version * .73 : 0) + (m.alphaMap ? m.alphaMap.id * .41 + m.alphaMap.version * .83 : 0) + (m.displacementMap ? m.displacementMap.id * .29 + m.displacementMap.version * .59 + m.displacementScale * 1.9 + m.displacementBias * 2.9 : 0)) + (m.clipShadows && m.clippingPlanes?.length ? NaN : 0);
const versions = a => a ? a.version ?? a.data?.version ?? 0 : 0, SIGNS = 13, KEEP = 16 + SIGNS, now = new Float64Array(KEEP);
class Things {
  constructor() { this.list = []; this.last = []; this.known = new WeakMap(); this.moved = []; this.tick = 0; }
  read(scene, camera) {
    const list = this.last; this.last = this.list; this.list = list; list.length = 0; this.moved.length = 0; const t = ++this.tick, layers = camera.layers;
    const visit = o => { if (!o.visible) return; if (o.castShadow && (o.isMesh || o.isLine || o.isPoints) && o.layers.test(layers)) list.push(this.one(o, t)); const c = o.children; for (let i = 0; i < c.length; i++) visit(c[i]); }; visit(scene);
    for (const k of this.last) if (k.tick !== t) { this.move(k, 3); k.kept[0] = NaN; }
  }
  one(o, t) {
    let k = this.known.get(o); if (!k) { this.known.set(o, k = {o, draw: null, tick: 0, x: 0, y: 0, z: 0, r: -1, kept: new Float64Array(KEEP).fill(NaN)}); } k.tick = t; const e = o.matrixWorld.elements, g = o.geometry, m = o.material;
    for (let i = 0; i < 16; i++) now[i] = e[i]; now[16] = g.id; let a = 0; for (const n in g.attributes) a = a * 1.31 + versions(g.attributes[n]); now[17] = a; now[18] = versions(g.index); now[19] = g.drawRange.start; now[20] = g.drawRange.count; now[21] = o.isInstancedMesh ? o.instanceMatrix.version : o.isBatchedMesh ? versions(o._matricesTexture) : 0; now[22] = o.isInstancedMesh ? o.count : o.isBatchedMesh ? versions(o._indirectTexture) + o._multiDrawCount * .37 : 0;
    let pose = 0; if (o.isSkinnedMesh) { let w = 1; for (const b of o.skeleton.bones) { const e = b.matrixWorld.elements; pose += (e[0] + e[1] * 1.3 + e[2] * 1.7 + e[5] * 1.9 + e[6] * 2.3 + e[12] * 3.1 + e[13] * 3.7 + e[14] * 4.1) * (w = w * 1.37 % 97 + 1); } } if (o.morphTargetInfluences?.length) pose += numbers(o.morphTargetInfluences); now[23] = pose;
    let l = 0; if (Array.isArray(m)) for (const x of m) l = l * 1.7 + (x ? look(x) : 0); else l = look(m); now[24] = Object.hasOwn(o, 'onBeforeShadow') ? NaN : l;
    const ball = !o.frustumCulled ? null : o.boundingSphere !== undefined ? (o.boundingSphere === null && o.computeBoundingSphere(), o.boundingSphere) : (g.boundingSphere === null && g.computeBoundingSphere(), g.boundingSphere); now[25] = ball ? ball.radius : -1; now[26] = ball ? ball.center.x + ball.center.y * 1.3 + ball.center.z * 1.7 : 0;
    now[27] = maker(o.customDepthMaterial); now[28] = maker(o.customDistanceMaterial); const was = k.kept; let kinds = 0; for (let i = 0; i < 27; i++) if (now[i] !== was[i]) { kinds = 3; break; } if (now[27] !== was[27]) kinds |= 1; if (now[28] !== was[28]) kinds |= 2; if (!kinds) return k; // kinds: 1 the shadows of spot lights, 2 of point lights
    if (k.r >= 0) this.move(k, kinds); was.set(now); if (ball) { _ball.copy(ball).applyMatrix4(o.matrixWorld); k.x = _ball.center.x; k.y = _ball.center.y; k.z = _ball.center.z; k.r = Math.max(_ball.radius, 0); } else k.r = Infinity; this.move(k, kinds);
    k.draw = o.children.length ? Object.create(o, {children: {value: [], writable: true}}) : o; return k; // three.js goes on to the children of a thing: each is in the list by itself
  }
  move(k, kinds) { this.moved.push(k.x, k.y, k.z, k.r, kinds); }
}

// ---------------------------------------------------------------- the drawing
const root = {visible: true, layers: {test: () => false}, children: []}, tile = new Vector4(), ONE = new Vector2(1, 1);
/** What three.js takes for a lamp with a shadow of one side. */
class Stand {
  constructor() {
    this.lamp = null; this.side = 0; this.things = null; this.isPointLight = false; this.matrixWorld = null; this.name = ''; const it = this;
    this.shadow = {autoUpdate: true, needsUpdate: true, mapSize: new Vector2(1, 1), map: atlas, mapPass: null, camera: null, isPointLightShadow: false, getViewportCount: () => 1, getViewport: () => tile, getFrustum: () => it.lamp.light.shadow.getFrustum(),
      getFrameExtents() { const {at, size} = it.lamp, x = at[it.side] % 65536, y = (at[it.side] - x) / 65536; atlas.scissor.set(x, y, size, size); tile.set(x, y, size, size); return ONE; }, // comes before the target is set, and with it what is cleared
      updateMatrices() { const l = it.lamp.light; l.shadow.updateMatrices(l, it.side); root.children = it.things; }};
  }
  set(lamp, side, things) { const l = lamp.light; this.lamp = lamp; this.side = side; this.things = things; this.isPointLight = this.shadow.isPointLightShadow = l.isPointLight === true; this.matrixWorld = l.matrixWorld; this.name = l.name; this.shadow.camera = l.shadow.camera; return this; }
}
const stands = [], power = v => 2 ** Math.floor(Math.log2(Math.max(v, 1))), QUIET = [{shadow: {autoUpdate: false, needsUpdate: false}}];

/** The shadows of one scene's lamps. */
export class LampShadows {
  constructor() { this.things = new Things(); this.k = Infinity; this.type = -1; this.drew = 0; }
  /** casters: lights of three.js, in the order of the records; words: where the records go; auto: whether shadows may change now (three.js's autoUpdate, needsUpdate);
   * inside: a picture inside another one, which goes on afterwards with the tiles it has. True: the records are not what they were. */
  update({casters, words, scene, camera, renderer, cast, scale, auto, inside}) {
    if (!inside) tick++; const map = renderer.shadowMap, most = Math.min(phone() ? 2048 : 4096, renderer.capabilities.maxTextureSize), lamps = [], live = []; this.drew = 0;
    if (owner !== renderer || texture !== (renderer.properties.get(atlas.texture).__webglTexture ?? null)) { forget(); owner = renderer; if (atlas.width === 1) atlas.setSize(Math.min(1024, most), Math.min(1024, most)); tiles.reset(atlas.width); }
    const draw = lights => { const {autoUpdate, enabled} = map; map.autoUpdate = map.enabled = true; try { cast.call(map, lights, root, camera); } finally { map.autoUpdate = autoUpdate; map.enabled = enabled; root.children = []; } };
    if (this.type !== map.type) { this.type = map.type; for (const l of held.values()) if (l.scene === scene) l.stale = SIDES; draw(QUIET); } // three.js throws pictures away when it sees another kind of shadow: not this one
    this.things.read(scene, camera); const {moved, list} = this.things;
    for (const light of casters) {
      let l = held.get(light); if (!l) held.set(light, l = new Lamp(light)); if (l.scene !== scene) { l.scene = scene; l.stale = SIDES; l.empty = 0; } l.look(); lamps.push(l);
      const s = light.shadow; if (s.map) { s.map.dispose(); s.map = null; } if (s.needsUpdate) { l.stale = SIDES; l.empty = 0; }
    }
    if (moved.length) for (const l of held.values()) if (l.scene === scene) { const kind = l.sides === 6 ? 2 : 1; for (let i = 0; i < moved.length; i += 5) if (moved[i + 4] & kind) { const bits = l.touch(moved[i], moved[i + 1], moved[i + 2], moved[i + 3]); l.stale |= bits; l.empty &= ~bits; } }
    // which sides the camera can see: a side reaches into a ball in front of the lamp
    _frustum.setFromProjectionMatrix(_matrix.multiplyMatrices(camera.projectionMatrix, camera.matrixWorldInverse)); _eye.setFromMatrixPosition(camera.matrixWorld);
    for (const l of lamps) {
      if (l.used !== tick) l.seen = 0; const r = l.reach * scale; let seen = 0; _ball.center.copy(l.place); _ball.radius = r;
      if (globalThis.__engineCollects) seen = l.sides === 6 ? SIDES : 1; else if (_frustum.intersectsSphere(_ball)) { if (l.sides === 1) seen = 1; else for (let i = 0; i < 6; i++) { _ball.center.copy(l.place); const k = AXIS[i]; _ball.center.setComponent(k, _ball.center.getComponent(k) + SIGN[i] * r * .867); _ball.radius = r * .88; if (_frustum.intersectsSphere(_ball)) seen |= 1 << i; } }
      if (seen) { l.seen |= seen; l.used = tick; live.push(l); }
    }
    // what is in the sides that must be drawn
    const fill = l => {
      l.lists = null; let want = l.seen & l.stale & ~l.empty; const none = want & l.none(); if (!want) return; if (!(auto && l.light.shadow.autoUpdate) && !l.light.shadow.needsUpdate) { if (!none) return; if (!l.moved()) want = none; }
      const lists = l.lists = new Array(6).fill(null); for (const k of list) { let bits = l.touch(k.x, k.y, k.z, k.r) & want; for (let i = 0; bits; i++, bits >>= 1) if (bits & 1) (lists[i] ??= []).push(k.draw); }
      let any = false; for (let i = 0; i < l.sides; i++) if (lists[i]) any = true; else if (want >> i & 1) { l.free(i); l.empty |= 1 << i; l.stale &= ~(1 << i); } if (!any) l.lists = null;
    };
    for (const l of live) fill(l); this.fit(live, most, camera, inside); for (const l of live) if (l.size !== l.wish) { l.drop(); l.size = l.wish; fill(l); }
    // not everything at once: a lamp whose sides all have a picture can wait
    const again = live.filter(l => l.lists && !l.light.shadow.needsUpdate && !l.lists.some((v, i) => v && l.at[i] < 0)), count = l => l.lists.reduce((n, v) => n + (v ? 1 : 0), 0); let sum = 0; for (const l of again) sum += count(l);
    if (sum > AT_ONCE) { again.sort((a, b) => b.near * (b.waits + 1) - a.near * (a.waits + 1)); sum = 0; for (const l of again) { sum += count(l); if (sum > AT_ONCE) { l.lists = null; l.waits++; } } }
    if (!live.every(l => this.place(l, inside)) && !inside) { for (const l of held.values()) l.drop(); tiles.reset(tiles.size); live.sort((a, b) => b.wish - a.wish); for (const l of live) { l.size = l.wish; fill(l); this.place(l, false); } } // full of holes: all anew, the largest first
    let n = 0; const jobs = [], done = []; for (const l of live) if (l.lists) { const other = l.moved(); for (let i = 0; i < l.sides; i++) if (l.lists[i] && l.at[i] >= 0) { jobs.push((stands[n++] ??= new Stand()).set(l, i, l.lists[i])); l.stale &= ~(1 << i); } else if (other || l.light.shadow.needsUpdate) l.free(i); l.lists = null; l.waits = 0; done.push(l); }
    if (n) draw(jobs); for (const l of done) { const c = l.light.shadow.camera, d = l.drawn; d[0] = l.place.x; d[1] = l.place.y; d[2] = l.place.z; d[3] = c.near; d[4] = c.far; l.light.shadow.needsUpdate = false; } for (const job of stands) job.things = null;
    texture = renderer.properties.get(atlas.texture).__webglTexture ?? null; this.drew = n; if (tick % 600 === 0) for (const [k, l] of held) if (l.used < tick - 1200) { l.drop(); held.delete(k); }
    return this.write(lamps, words);
  }
  /** How large the sides are to be (wish): as the page says while they fit. */
  fit(live, most, camera, inside) {
    let whole = 0; for (const l of live) { const s = l.light.shadow.mapSize; l.base = Math.max(SMALLEST, Math.min(power(Math.max(s.x, s.y)), most / 2)); l.many = 0; for (let i = 0; i < l.sides; i++) if (l.seen >> i & 1 && !(l.empty >> i & 1)) l.many++; whole += l.many * l.base * l.base; l.near = camera.isOrthographicCamera ? 1 : l.reach / Math.max(_eye.distanceTo(l.place), l.reach * .5, 1e-6); }
    const sized = (l, k) => k === Infinity ? l.base : Math.max(SMALLEST, power(Math.min(l.base, k * l.near))); if (inside) { for (const l of live) l.wish = l.size || sized(l, this.k); return; }
    let size = tiles.size; while (size < most && size * size < whole) size *= 2; if (size !== tiles.size) { for (const l of held.values()) l.drop(); atlas.setSize(size, size); tiles.reset(size); }
    const room = size * size, all = (k, calm) => { let sum = 0; for (const l of live) { const v = k * l.near; l.wish = calm && l.size && l.size <= l.base && v < l.size * 2.4 && v > l.size * .7 ? l.size : sized(l, k); sum += l.many * l.wish * l.wish; } return sum <= room; }; // calm: a lamp keeps its size for a while, or a walk would draw all of them again and again
    if (whole <= room * (this.k < Infinity ? .8 : 1)) { this.k = Infinity; all(Infinity, false); return; }
    const was = this.k; if (was < Infinity && !all(was * 1.42, true) && all(was, true)) return; let k = Math.min(was * 1.42, size); while (k > 1 && !all(k, false)) k /= 1.19; this.k = k;
  }
  /** Room for the sides that are to be drawn. */
  place(l, inside) {
    if (!l.lists) return true; if (inside && !l.size) l.size = l.wish; for (let i = 0; i < l.sides; i++) if (l.lists[i] && l.at[i] < 0) { let at = tiles.take(l.size); while (at < 0 && this.evict()) at = tiles.take(l.size); if (at < 0) return false; l.at[i] = at; } return true;
  }
  /** Sides that nobody sees now make room, the longest unseen first. */
  evict() {
    let old = null; for (const l of held.values()) if (l.used < tick && l.at.some(a => a >= 0) && (!old || l.used < old.used)) old = l; if (old) { old.drop(); return true; }
    for (const l of held.values()) for (let i = 0; i < l.sides; i++) if (l.at[i] >= 0 && !(l.seen >> i & 1)) { l.free(i); return true; } return false;
  }
  write(lamps, words) {
    const f = new Float32Array(words.buffer, words.byteOffset, words.length); let other = false; const put = (i, v) => { if (words[i] !== v) { words[i] = v; other = true; } }, real = (i, v) => { v = Math.fround(v); if (f[i] !== v) { f[i] = v; other = true; } };
    lamps.forEach((l, n) => { const o = n * TEXELS * 4, s = l.light.shadow; put(o, l.at.some(a => a >= 0) ? l.size : 0); real(o + 1, s.radius); real(o + 2, s.bias); real(o + 3, s.normalBias); real(o + 4, s.intensity); real(o + 5, l.drawn[3] || 0); real(o + 6, l.drawn[4] || 0);
      if (l.sides === 1) { put(o + 7, l.at[0] < 0 ? 0 : l.at[0]); const e = s.matrix.elements; for (let i = 0; i < 16; i++) real(o + 8 + i, e[i]); }
      else { put(o + 7, NONE); for (let i = 0; i < 6; i++) put(o + 8 + CELL[i], l.at[i] < 0 ? NONE : l.at[i]); for (let i = 0; i < 3; i++) real(o + 16 + i, l.drawn[i] || 0); } }); return other;
  }
}
/** The shadow of one lamp for a shader of its own (VolumetricLight): undefined when three.js has it. at: the corners x + y * 65536 of its sides, in three.js's order of a 4 x 2 picture; of a spot light the first. */
export const shadowOf = light => { const l = held.get(light); return l && !light.shadow.map ? {texture: shade, size: l.at.some(a => a >= 0) ? l.size : 0, at: l.sides === 1 ? l.at : CELL.reduce((all, c, i) => { all[c] = l.at[i]; return all; }, new Array(6)), near: l.drawn[3], far: l.drawn[4]} : undefined; };
/** For looking at it. */
export const shadowsNow = () => ({picture: tiles.size, lamps: held.size, sides: [...held.values()].reduce((n, l) => n + l.at.filter(a => a >= 0).length, 0)});
