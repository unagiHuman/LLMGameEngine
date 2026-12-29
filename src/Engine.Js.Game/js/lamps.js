// Many lamps. three.js works out every lamp for every pixel; from FEW lamps on, this gives each place only the lamps that reach it.
// Nobody calls it: the engine loads it before the page's own scripts (game.js; publish-js-web.ps1 for a browser), and the page goes on
// writing new PointLight(...), new SpotLight(...). Plain three.js without this file draws the same picture, slower.
//
// How: space (not the screen) is cut into cells, each with the list of its lamps, all in one texture that is written again only when a
// lamp changed. While WebGLRenderer.render collects the scene, lamps say they are no lights (Light.isLight), so three.js does not know them:
// a lamp more or less is no new shader. The light itself is worked out by three.js's own RE_Direct with its own numbers.
//
// Left to three.js, because nothing would be won: lamps with a shadow or a picture (SpotLight.map); lamps without a reach (distance 0, the
// default), which light everything everywhere, unless they are more than its shaders can hold; scenes with fewer than FEW lamps, or fewer
// than MANY that all light the same place, whose shaders stay as they are;
// scenes with a shader of the page's own that goes through pointLights or spotLights itself (said once in the console).
// scene.userData.lamps = false: this scene as three.js does it. Docs: spec/js-lamps-v1.md.
import {DataTexture, Light, Material, NearestFilter, REVISION, RGBAIntegerFormat, ShaderChunk, ShaderLib, UniformsLib, UnsignedIntType, Vector3, Vector4, WebGLRenderer} from 'three';

const FEW = 8, CELLS = 32768, WIDE = 1024, LAMP = 16, MOST = 1023, HOLDS = 32767, WIDER = 8, MANY = 64;
const same = v => { v.clone = () => v; return v; }; // three.js copies the uniforms of a material; these are one for all
const AT = [0, 1, 2].map(() => same(new Vector4())), map = same(new DataTexture(new Uint32Array(4), 1, 1, RGBAIntegerFormat, UnsignedIntType));
map.internalFormat = 'RGBA32UI'; map.minFilter = map.magFilter = NearestFilter; map.generateMipmaps = false; map.needsUpdate = true;

const PARS = `
#define ENGINE_LAMPS
uniform highp usampler2D lampMap; uniform highp vec4 lampAt[3]; // corner, cells in a metre | cells each way, lamps that reach everywhere | first texel of the cells, of the lists, how many of those everywhere are spot lights (they come first)
float lampFar;
uvec4 lampTexel(uint i) { return texelFetch(lampMap, ivec2(int(i & ${WIDE - 1}u), int(i / ${WIDE}u)), 0); }
/** The lamps at a place (as the camera sees it): where their list begins, how many there are. */
uvec2 lampsAt(vec3 p) {
  vec3 g = (((p - viewMatrix[3].xyz) * mat3(viewMatrix)) / dot(viewMatrix[0].xyz, viewMatrix[0].xyz) - lampAt[0].xyz) * lampAt[0].w, many = lampAt[1].xyz; uint always = uint(lampAt[1].w);
  if (any(lessThan(g, vec3(0.))) || any(greaterThanEqual(g, many))) return uvec2(0u, always);
  uvec3 c = uvec3(g), m = uvec3(many); uint i = c.x + m.x * (c.z + m.z * c.y), cell = lampTexel(uint(lampAt[2].x) + i / 4u)[i & 3u]; return uvec2(cell >> 10u, always + (cell & 1023u));
}
/** The nth lamp of lampsAt(p), as getPointLightInfo and getSpotLightInfo of three.js. True: a spot light. */
bool lampLight(uvec2 lamps, uint n, vec3 p, out IncidentLight light) {
  uint always = uint(lampAt[1].w), at = n * 4u; bool spot = n < uint(lampAt[2].z);
  if (n >= always) { uint e = lamps.x + n - always, two = lampTexel(uint(lampAt[2].y) + e / 8u)[(e >> 1u) & 3u], id = (e & 1u) == 0u ? two & 65535u : two >> 16u; at = (id & 32767u) * 4u; spot = id > 32767u; }
  vec4 place = uintBitsToFloat(lampTexel(at)), color = uintBitsToFloat(lampTexel(at + 1u)); vec3 to = (viewMatrix * vec4(place.xyz, 1.)).xyz - p; float far = length(to); light.direction = normalize(to); light.color = color.rgb; lampFar = far;
  if (spot) { vec4 cone = uintBitsToFloat(lampTexel(at + 2u)); light.color *= getSpotAttenuation(cone.w, uintBitsToFloat(lampTexel(at + 3u).x), dot(light.direction, normalize(mat3(viewMatrix) * cone.xyz))); }
  if (light.color != vec3(0.)) light.color *= getDistanceAttenuation(far, place.w, color.w); light.visible = light.color != vec3(0.); return spot;
}
`, LOOP = `
#ifdef RE_Direct
{ uvec2 lamps = lampsAt( geometryPosition );
#if defined( TOON ) && ! defined( USE_GRADIENTMAP )
  lampDn[ 0 ] = dFdx( geometryNormal ); lampDn[ 1 ] = dFdy( geometryNormal ); lampDp[ 0 ] = dFdx( geometryPosition ); lampDp[ 1 ] = dFdy( geometryPosition ); lampOn = true;
#endif
for ( uint n = 0u; n < lamps.y; n ++ ) { lampLight( lamps, n, geometryPosition, directLight ); if ( directLight.visible ) {
#if defined( TOON ) && ! defined( USE_GRADIENTMAP )
  lampTo = directLight.direction / max( lampFar, 1e-6 );
#endif
 RE_Direct( directLight, geometryPosition, geometryNormal, geometryViewDir, geometryClearcoatNormal, material, reflectedLight ); } } }
#endif
`;
// The edge of MeshToonMaterial's step is as wide as a pixel: fwidth(), which has no meaning in a loop that the pixel beside goes through otherwise. So: how N.L changes from here to there, worked out.
const WIDTH = 'fwidth( coord )', TOON = 'lampWidth( normal, lightDirection, coord )', TOONS = `vec3 lampDn[2], lampDp[2], lampTo; bool lampOn = false; // lampTo: the way to the lamp, divided by how far it is
vec2 lampWidth(vec3 n, vec3 l, vec2 coord) { if (!lampOn) return fwidth(coord); vec2 w; for (int i = 0; i < 2; i++) w[i] = dot(lampDn[i], l) - dot(n, lampDp[i] * (dot(lampTo, l)) - lampTo * dot(l, lampDp[i])); return vec2((abs(w.x) + abs(w.y)) * .5, 0.); }
`;
const ADDED = {lights_pars_begin: PARS, lights_fragment_begin: LOOP};
/** Only while a scene with many lamps is drawn, and behind whatever the page has made of them: all other shaders are three.js's own. */
const texts = on => { for (const k in ADDED) { const own = ShaderChunk[k].endsWith(ADDED[k]) ? ShaderChunk[k].slice(0, -ADDED[k].length) : ShaderChunk[k]; ShaderChunk[k] = on ? own + ADDED[k] : own; }
  const toon = ShaderChunk.gradientmap_pars_fragment; if (on !== toon.startsWith(TOONS)) ShaderChunk.gradientmap_pars_fragment = on ? TOONS + toon.replace(WIDTH, TOON) : toon.slice(TOONS.length).replace(TOON, WIDTH); };

// ---------------------------------------------------------------- the lamps of a scene
const _a = new Vector3(), _b = new Vector3();
class Lamps {
  constructor() { this.on = false; this.refused = false; this.made = -1; this.all = false; this.seen = 0; this.checked = 0; this.endless = 0; this.list = []; this.count = 0; this.scale = 1; this.now = new Float32Array(LAMP * 64); this.old = new Float32Array(0); this.data = null; this.high = 0; this.at = [new Vector4(), new Vector4(), new Vector4()]; }
  /** Reads the lamps that three.js came by. False: nothing has changed. A camera in something larger or smaller measures otherwise, and three.js measures as the camera does. */
  read(camera) {
    const e = camera.matrixWorldInverse.elements, long = 1 / Math.hypot(e[0], e[1], e[2]), scale = Math.abs(long - 1) < 1e-3 ? 1 : long, other = Math.abs(scale / this.scale - 1) > 1e-3; if (other) this.scale = scale;
    const n = Math.min(this.list.length, HOLDS); if (this.list.length > HOLDS) say('many', `more than ${HOLDS} lamps: the others are not drawn`);
    if (this.now.length < n * LAMP) this.now = new Float32Array(n * LAMP * 2); const v = this.now; let k = 0;
    for (let i = 0; i < n; i++) {
      const l = this.list[i], e = l.matrixWorld.elements, c = l.color, p = l.intensity, o = k * LAMP; if (!(p !== 0) || c.r === 0 && c.g === 0 && c.b === 0) continue; k++;
      v[o] = e[12]; v[o + 1] = e[13]; v[o + 2] = e[14]; v[o + 3] = l.distance; v[o + 4] = c.r * p; v[o + 5] = c.g * p; v[o + 6] = c.b * p; v[o + 7] = l.decay;
      if (l.isSpotLight) { _a.setFromMatrixPosition(l.matrixWorld).sub(_b.setFromMatrixPosition(l.target.matrixWorld)).normalize(); v[o + 8] = _a.x; v[o + 9] = _a.y; v[o + 10] = _a.z; v[o + 11] = Math.cos(l.angle); v[o + 12] = Math.cos(l.angle * (1 - l.penumbra)); v[o + 13] = 1; v[o + 14] = l.angle; }
      else v.fill(0, o + 8, o + LAMP);
    }
    const all = k * LAMP; if (!other && k === this.count && this.old.length >= all) { let i = 0; while (i < all && v[i] === this.old[i]) i++; if (i === all) return false; }
    if (this.old.length < all) this.old = new Float32Array(v.length); this.now = this.old; this.old = v; this.count = k; return true;
  }
  /** The cells and their lists. */
  build() {
    const v = this.old, n = this.count, balls = new Float64Array(n * 4), always = [], near = []; let x0 = Infinity, y0 = x0, z0 = x0, x1 = -x0, y1 = x1, z1 = x1;
    const reaches = []; for (let i = 0; i < n; i++) if (v[i * LAMP + 3] > 0) reaches.push(v[i * LAMP + 3] * this.scale); reaches.sort((a, b) => a - b); const usual = reaches.length ? reaches[reaches.length >> 1] : 1;
    for (let i = 0; i < n; i++) {
      const o = i * LAMP, r = v[o + 3] * this.scale; if (!(r > 0) || r > usual * WIDER) { always.push(i); continue; } near.push(i);
      let x = v[o], y = v[o + 1], z = v[o + 2], ball = r; const angle = v[o + 14]; // a cone fits into a smaller ball
      if (v[o + 13] && angle < Math.PI / 2) { const c = Math.max(Math.cos(angle), 0), far = angle <= Math.PI / 4 ? r / (2 * c) : r * c; ball = angle <= Math.PI / 4 ? far : r * Math.sin(angle); x -= v[o + 8] * far; y -= v[o + 9] * far; z -= v[o + 10] * far; }
      ball = ball * 1.001 + usual * .002; balls[i * 4] = x; balls[i * 4 + 1] = y; balls[i * 4 + 2] = z; balls[i * 4 + 3] = ball;
      if (x - ball < x0) x0 = x - ball; if (y - ball < y0) y0 = y - ball; if (z - ball < z0) z0 = z - ball; if (x + ball > x1) x1 = x + ball; if (y + ball > y1) y1 = y + ball; if (z + ball > z1) z1 = z + ball;
    }
    let size = usual / 2, nx = 0, ny = 0, nz = 0; if (near.length) for (;;) { nx = Math.max(1, Math.ceil((x1 - x0) / size)); ny = Math.max(1, Math.ceil((y1 - y0) / size)); nz = Math.max(1, Math.ceil((z1 - z0) / size)); if (nx * ny * nz <= CELLS) break; size *= 1.1; } else x0 = y0 = z0 = 0;
    // twice the same walk: how many lamps a cell has, then which
    const cells = nx * ny * nz, counts = new Uint32Array(cells), starts = new Uint32Array(cells); let lists = null, full = false;
    const walk = put => { for (const i of near) {
      const x = (balls[i * 4] - x0) / size, y = (balls[i * 4 + 1] - y0) / size, z = (balls[i * 4 + 2] - z0) / size, r = balls[i * 4 + 3] / size, r2 = r * r, code = put ? put[i] | (v[i * LAMP + 13] ? 32768 : 0) : 0;
      for (let cy = Math.max(0, Math.floor(y - r)), ty = Math.min(ny - 1, Math.floor(y + r)); cy <= ty; cy++) { const dy = y < cy ? cy - y : y > cy + 1 ? y - cy - 1 : 0, ry = r2 - dy * dy; if (ry < 0) continue;
        for (let cz = Math.max(0, Math.floor(z - r)), tz = Math.min(nz - 1, Math.floor(z + r)); cz <= tz; cz++) { const dz = z < cz ? cz - z : z > cz + 1 ? z - cz - 1 : 0, rz = ry - dz * dz; if (rz < 0) continue; const w = Math.sqrt(rz), row = nx * (cz + nz * cy);
          for (let cx = Math.max(0, Math.floor(x - w)), tx = Math.min(nx - 1, Math.floor(x + w)); cx <= tx; cx++) { const c = row + cx; if (counts[c] >= MOST) { full = true; continue; } if (put) lists[starts[c] + counts[c]] = code; counts[c]++; } } } } };
    walk(null); let sum = 0; for (let c = 0; c < cells; c++) { starts[c] = sum; sum += counts[c]; }
    const cellsAt = n * 4, listsAt = cellsAt + Math.ceil(cells / 4), texels = listsAt + Math.ceil(sum / 8); let high = Math.ceil(texels / WIDE); if (high > this.high || high < this.high / 4) { high = Math.ceil(high * 1.25); this.data = new Uint32Array(high * WIDE * 4); this.high = high; }
    const data = this.data; always.sort((a, b) => v[b * LAMP + 13] - v[a * LAMP + 13] || a - b); const lamps = new Float32Array(data.buffer, 0, n * LAMP), place = new Uint16Array(n); [...always, ...near].forEach((i, k) => { place[i] = k; lamps.set(v.subarray(i * LAMP, i * LAMP + LAMP), k * LAMP); }); lists = new Uint16Array(data.buffer, listsAt * 16, sum); 
    counts.fill(0); walk(place); for (let c = 0; c < cells; c++) data[cellsAt * 4 + c] = starts[c] << 10 | counts[c];
    if (full) say('full', `more than ${MOST} lamps reach one place: the others are not drawn there`);
    this.at[0].set(x0, y0, z0, 1 / size); this.at[1].set(nx, ny, nz, always.length); this.at[2].set(cellsAt, listsAt, always.filter(i => v[i * LAMP + 13]).length, 0); this.most = counts.reduce((a, b) => Math.max(a, b), 0) + always.length; this.cells = cells;
  }
}
let shown = null; const show = (s, fresh) => {
  if (shown === s && !fresh) return; shown = s; AT.forEach((a, i) => a.copy(s.at[i])); if (map.image.height !== s.high) map.dispose(); map.image = {data: s.data, width: WIDE, height: s.high}; map.needsUpdate = true;
};
const told = new Set(), say = (key, text) => { if (!told.has(key)) { told.add(key); console.info('[engine] lamps: ' + text); } };

// ---------------------------------------------------------------- between three.js and its lights
const scenes = new WeakMap(), able = l => (l.isPointLight === true || l.isSpotLight === true) && !l.castShadow && !l.map, room = l => l.isSpotLight ? 7 : 4; // room: of the uniforms of a shader
const OWN = /\b(pointLights|spotLights)\s*\[/, alone = m => { const s = m.isShaderMaterial && m.lights ? m.vertexShader + m.fragmentShader : Object.hasOwn(m, 'onBeforeCompile') ? String(m.onBeforeCompile) : ''; return OWN.test(s) && !s.includes('ENGINE_LAMPS'); };
let made = 0, asked = null; const stack = []; // made: lights of the whole page; asked: the scene whose things three.js goes through just now
const refuse = (s, m) => { s.refused = true; say('own', `the shader of a material${m.name ? ` "${m.name}"` : ''} goes through pointLights or spotLights itself; its scene keeps three.js's way, slower with many lamps`); };
/** Do these lamps light different places? How many of them reach where one of them hangs. */
const spread = lamps => {
  if (lamps.length >= MANY) return true; let sum = 0; for (const l of lamps) { l.updateWorldMatrix(true, false); _a.setFromMatrixPosition(l.matrixWorld); for (const o of lamps) { const e = o.matrixWorld.elements; if (_a.distanceTo(_b.set(e[12], e[13], e[14])) < o.distance) sum++; } }
  return sum < lamps.length * lamps.length / 2;
};
function stateOf(scene, renderer) {
  if (made < FEW || scene.userData?.lamps === false) return null; let s = scenes.get(scene); if (!s) scenes.set(scene, s = new Lamps());
  if (s.refused) return null; const most = renderer.capabilities.maxFragmentUniforms / 2;
  if (s.on) { if (s.endless > most) s.all = true; } else if (s.made !== made || s.seen !== s.checked) {
    s.made = made; const lamps = []; let endless = 0, own = null; scene.traverseVisible(o => { if (o.isLight && able(o)) { if (o.distance > 0) lamps.push(o); else endless += room(o); } else if (o.material && !own) own = [o.material].flat().find(alone) ?? null; });
    s.checked = s.seen; s.all = endless > most; if (s.all || lamps.length >= FEW && spread(lamps)) { if (own) { refuse(s, own); return null; } s.on = true; }
    else if (endless >= 16 * 4) say('endless', `${Math.round(endless / 4)} lamps have no distance, so each lights every place, however far. new PointLight(color, intensity, distance) with the metres it reaches makes many lamps quick`);
  } s.seen = s.endless = 0; s.list.length = 0; return s;
}
Object.defineProperty(Light.prototype, 'isLight', {configurable: true, enumerable: true, set() { made++; }, get() {
  const s = asked; if (s === null || !able(this)) return true; if (!(this.distance > 0)) { s.endless += room(this); if (!s.all) return true; } else s.seen++; if (!s.on) return true; s.list.push(this); return false;
}});
const lit = m => m.isMeshStandardMaterial || m.isMeshPhongMaterial || m.isMeshLambertMaterial || m.isMeshToonMaterial || m.isShaderMaterial && m.lights === true, base = Material.prototype.customProgramCacheKey, KEY = Symbol('engine.lamps');
Object.defineProperty(Material.prototype, 'customProgramCacheKey', {configurable: true, enumerable: false, set(f) { this[KEY] = f; }, get() {
  const own = this[KEY] ?? base; return function () { const key = own.call(this), s = stack.at(-1); asked = null; if (!s?.on || !lit(this)) return key; if (!s.refused && alone(this)) refuse(s, this); return key + ' lamps'; };
}});
// A material keeps its shader while three.js counts the same lights; when a scene is taken over it must ask again (its shaders are kept: nothing is made twice).
const first = Material.prototype.onBeforeRender, TAKEN = Symbol('engine.lamps.taken');
Material.prototype.onBeforeRender = function (...a) { if (made >= FEW && lit(this)) { const on = !!stack.at(-1)?.on; if ((this[TAKEN] ?? false) !== on) { this[TAKEN] = on; this.needsUpdate = true; } } first.apply(this, a); };
const enter = (scene, renderer) => { const s = stateOf(scene, renderer), before = asked; stack.push(s); asked = s; texts(!!s?.on); return before; };
const leave = before => { stack.pop(); asked = before; const s = stack.at(-1); texts(!!s?.on); if (s?.on && s.data) show(s, false); };
const wrapped = {
  render: draw => function (scene, camera) {
    if (made < FEW) return draw.call(this, scene, camera); const shadows = this.shadowMap; if (!shadows[KEY]) { // three.js calls it when it has gone through the scene, and before it draws anything
      const cast = shadows.render; shadows[KEY] = true; shadows.render = function (...a) { const s = asked; asked = null; if (s?.on) show(s, s.read(a[2]) && (s.build(), true) || !s.data && (s.build(), true)); return cast.apply(this, a); }; }
    const before = enter(scene, this), s = asked, hook = scene.onBeforeRender;
    if (s && Object.hasOwn(scene, 'onBeforeRender')) { asked = null; scene.onBeforeRender = function (...a) { scene.onBeforeRender = hook; hook.apply(this, a); asked = s; }; } // what the page does there sees its lamps
    try { return draw.call(this, scene, camera); } finally { if (s && Object.hasOwn(scene, 'onBeforeRender')) scene.onBeforeRender = hook; leave(before); }
  },
  compile: make => function (scene, camera, target = null) { const before = enter(target ?? scene, this); try { return make.call(this, scene, camera, target); } finally { leave(before); } },
};
if (REVISION === '174' && ShaderChunk.lights_fragment_begin.includes('RE_Direct( directLight, geometryPosition, geometryNormal, geometryViewDir, geometryClearcoatNormal, material, reflectedLight )')) {
  for (const name in wrapped) Object.defineProperty(WebGLRenderer.prototype, name, {configurable: true, get() { return undefined; }, set(f) { Object.defineProperty(this, name, {value: wrapped[name](f), writable: true, configurable: true, enumerable: true}); }});
  for (const u of [UniformsLib.lights, ...['standard', 'physical', 'phong', 'lambert', 'toon'].map(k => ShaderLib[k].uniforms)]) Object.assign(u, {lampMap: {value: map}, lampAt: {value: AT}});
}
/** For looking at it: how many lamps, cells, and the most in one place. */
export const lampsOf = scene => { const s = scenes.get(scene); return s?.on && s.data ? {lamps: s.count, cells: s.cells, most: s.most, everywhere: s.at[1].w} : null; };
