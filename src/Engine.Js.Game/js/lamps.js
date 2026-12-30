// Many lamps. three.js works out every lamp for every pixel; from FEW lamps on, this gives each place only the lamps that reach it.
// Nobody calls it: the engine loads it before the page's own scripts (game.js; publish-js-web.ps1 for a browser), and the page goes on
// writing new PointLight(...), new SpotLight(...). Plain three.js without this file draws the same picture, slower.
//
// How: space (not the screen) is cut into cells, each with the list of its lamps, all in one texture that is written again only when a
// lamp changed. While WebGLRenderer.render collects the scene, lamps say they are no lights (Light.isLight), so three.js does not know them:
// a lamp more or less is no new shader. The light itself is worked out by three.js's own RE_Direct with its own numbers.
//
// Lamps with a shadow: three.js as long as they are few; from SHADES on their shadows lie in one picture (lamp-shadows.js).
//
// Left to three.js, because nothing would be won: lamps with a picture (SpotLight.map); lamps without a reach (distance 0, the
// default), which light everything everywhere, unless they are more than its shaders can hold; scenes with fewer than FEW lamps, or fewer
// than MANY that all light the same place, whose shaders stay as they are;
// scenes with a shader of the page's own that goes through pointLights or spotLights itself (said once in the console).
// scene.userData.lamps = false: this scene as three.js does it. Docs: spec/js-lamps-v1.md.
import {DataTexture, Light, Material, NearestFilter, REVISION, RGBAIntegerFormat, ShaderChunk, ShaderLib, UniformsLib, UnsignedIntType, Vector3, Vector4, VSMShadowMap, WebGLRenderer} from 'three';
import {LampShadows, RECORD, shade, shadowText} from './lamp-shadows.js';
import {prepare} from './light.js';

const FEW = 8, SHADES = 4, LEFT = 8, CELLS = 32768, WIDE = 1024, LAMP = 16, MOST = 1023, HOLDS = 32767, WIDER = 8, MANY = 64;
const same = v => { v.clone = () => v; return v; }; // three.js copies the uniforms of a material; these are one for all
const AT = [0, 1, 2].map(() => same(new Vector4())), map = same(new DataTexture(new Uint32Array(4), 1, 1, RGBAIntegerFormat, UnsignedIntType));
map.internalFormat = 'RGBA32UI'; map.minFilter = map.magFilter = NearestFilter; map.generateMipmaps = false; map.needsUpdate = true;

const PARS = `
#define ENGINE_LAMPS
uniform highp usampler2D lampMap; uniform highp vec4 lampAt[3]; // corner, cells in a metre | cells each way, lamps that reach everywhere | first texel of the cells, of the lists, how many of those everywhere are spot lights (they come first), first texel of what is known of the shadows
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
for ( uint n = 0u; n < lamps.y; n ++ ) { lampLight( lamps, n, geometryPosition, directLight );
#ifdef LAMP_SHADOWS
  if ( directLight.visible && receiveShadow && lampCaster > 0u ) { directLight.color *= lampShadow( lampCaster, geometryPosition, LAMP_NORMAL ); directLight.visible = directLight.color != vec3( 0. ); }
#endif
 if ( directLight.visible ) {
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
const PLAIN = {lights_pars_begin: PARS, lights_fragment_begin: LOOP}, SHADED = new Map(); // what three.js moves a place by (normalBias) goes along the normal of the corners, not of the normalMap
const shaded = type => { let t = SHADED.get(type); if (!t) SHADED.set(type, t = {normal_pars_fragment: '\n#ifdef FLAT_SHADED\n#define LAMP_NORMAL normal\n#else\n#define LAMP_NORMAL vNormal\n#endif\n', lights_fragment_begin: '\n#ifndef LAMP_NORMAL\n#define LAMP_NORMAL geometryNormal\n#endif' + LOOP,
  lights_pars_begin: PARS.replace('float lampFar;', 'float lampFar; uint lampCaster; // the lamp of lampLight() that casts a shadow, 0: none').replace('return spot;\n}\n', 'lampCaster = uint(uintBitsToFloat(lampTexel(at + 3u).w)); return spot;\n}\n') + shadowText(type)}); return t; };
let added = {};
/** Only while a scene with many lamps is drawn, and behind whatever the page has made of them: all other shaders are three.js's own. */
const texts = s => { const next = !s?.on ? {} : s.shade ? shaded(s.kind) : PLAIN, on = !!s?.on; if (next !== added && !(!on && !Object.keys(added).length)) { for (const k in added) if (ShaderChunk[k].endsWith(added[k])) ShaderChunk[k] = ShaderChunk[k].slice(0, -added[k].length); for (const k in next) ShaderChunk[k] += next[k]; added = next; }
  const toon = ShaderChunk.gradientmap_pars_fragment; if (on !== toon.startsWith(TOONS)) ShaderChunk.gradientmap_pars_fragment = on ? TOONS + toon.replace(WIDTH, TOON) : toon.slice(TOONS.length).replace(TOON, WIDTH); };

// ---------------------------------------------------------------- the lamps of a scene
const _a = new Vector3(), _b = new Vector3();
class Lamps {
  constructor() { this.on = false; this.shade = null; this.unshaded = false; this.casts = false; this.kind = 0; this.cast = this.castChecked = 0; this.casters = []; this.refused = false; this.made = -1; this.all = false; this.seen = 0; this.checked = 0; this.endless = 0; this.list = []; this.count = 0; this.scale = 1; this.now = new Float32Array(LAMP * 64); this.old = new Float32Array(0); this.data = null; this.high = 0; this.at = [new Vector4(), new Vector4(), new Vector4()]; }
  /** Reads the lamps that three.js came by. False: nothing has changed. A camera in something larger or smaller measures otherwise, and three.js measures as the camera does. */
  read(camera) {
    const e = camera.matrixWorldInverse.elements, long = 1 / Math.hypot(e[0], e[1], e[2]), scale = Math.abs(long - 1) < 1e-3 ? 1 : long, other = Math.abs(scale / this.scale - 1) > 1e-3; if (other) this.scale = scale;
    const n = Math.min(this.list.length, HOLDS); if (this.list.length > HOLDS) say('many', `more than ${HOLDS} lamps: the others are not drawn`);
    if (this.now.length < n * LAMP) this.now = new Float32Array(n * LAMP * 2); const v = this.now; let k = 0; this.casters.length = 0;
    for (let i = 0; i < n; i++) {
      const l = this.list[i], e = l.matrixWorld.elements, c = l.color, p = l.intensity, o = k * LAMP; if (!(p !== 0) || c.r === 0 && c.g === 0 && c.b === 0) continue; k++;
      v[o] = e[12]; v[o + 1] = e[13]; v[o + 2] = e[14]; v[o + 3] = l.distance; v[o + 4] = c.r * p; v[o + 5] = c.g * p; v[o + 6] = c.b * p; v[o + 7] = l.decay;
      if (l.isSpotLight) { _a.setFromMatrixPosition(l.matrixWorld).sub(_b.setFromMatrixPosition(l.target.matrixWorld)).normalize(); v[o + 8] = _a.x; v[o + 9] = _a.y; v[o + 10] = _a.z; v[o + 11] = Math.cos(l.angle); v[o + 12] = Math.cos(l.angle * (1 - l.penumbra)); v[o + 13] = 1; v[o + 14] = l.angle; }
      else v.fill(0, o + 8, o + LAMP);
      v[o + 15] = l.castShadow && this.casts && this.shade ? this.casters.push(l) : 0;
    }
    const all = k * LAMP; if (!other && k === this.count && this.old.length >= all) { let i = 0; while (i < all && v[i] === this.old[i]) i++; if (i === all) return false; }
    if (this.old.length < all) this.old = new Float32Array(v.length); this.now = this.old; this.old = v; this.count = k; return true;
  }
  /** Everything for a picture: the scene has been gone through, nothing is drawn yet. True: other data than before. */
  ready(scene, camera, renderer, cast, auto) {
    let fresh = this.read(camera) || !this.data; if (fresh) this.build(); if (!this.casters.length) return fresh; const o = this.at[2].w * 4;
    return this.shade.update({casters: this.casters, words: this.data.subarray(o, o + this.casters.length * RECORD * 4), scene, camera, renderer, cast, scale: this.scale, auto, inside: stack.length > 1}) || fresh;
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
    const cellsAt = n * 4, listsAt = cellsAt + Math.ceil(cells / 4), shadowsAt = listsAt + Math.ceil(sum / 8), texels = shadowsAt + this.casters.length * RECORD; let high = Math.max(1, Math.ceil(texels / WIDE)); /* none may be lit yet */ if (high > this.high || high < this.high / 4) { high = Math.ceil(high * 1.25); this.data = new Uint32Array(high * WIDE * 4); this.high = high; }
    const data = this.data; always.sort((a, b) => v[b * LAMP + 13] - v[a * LAMP + 13] || a - b); const lamps = new Float32Array(data.buffer, 0, n * LAMP), place = new Uint16Array(n); [...always, ...near].forEach((i, k) => { place[i] = k; lamps.set(v.subarray(i * LAMP, i * LAMP + LAMP), k * LAMP); }); lists = new Uint16Array(data.buffer, listsAt * 16, sum); 
    counts.fill(0); walk(place); for (let c = 0; c < cells; c++) data[cellsAt * 4 + c] = starts[c] << 10 | counts[c];
    if (full) say('full', `more than ${MOST} lamps reach one place: the others are not drawn there`);
    this.at[0].set(x0, y0, z0, 1 / size); this.at[1].set(nx, ny, nz, always.length); this.at[2].set(cellsAt, listsAt, always.filter(i => v[i * LAMP + 13]).length, shadowsAt); this.most = counts.reduce((a, b) => Math.max(a, b), 0) + always.length; this.cells = cells;
  }
}
let shown = null; const show = (s, fresh) => {
  if (shown === s && !fresh) return; shown = s; AT.forEach((a, i) => a.copy(s.at[i])); if (map.image.height !== s.high) map.dispose(); map.image = {data: s.data, width: WIDE, height: s.high}; map.needsUpdate = true;
};
const told = new Set(), say = (key, text) => { if (!told.has(key)) { told.add(key); console.info('[engine] lamps: ' + text); } };

// ---------------------------------------------------------------- between three.js and its lights
const scenes = new WeakMap(), able = l => (l.isPointLight === true || l.isSpotLight === true) && !l.map, room = l => l.isSpotLight ? 7 : 4; // room: of the uniforms of a shader
const code = m => m.isShaderMaterial && m.lights ? m.vertexShader + m.fragmentShader : Object.hasOwn(m, 'onBeforeCompile') ? String(m.onBeforeCompile) : '', OWN = /\b(pointLights|spotLights)\s*\[/, alone = m => { const s = code(m); return OWN.test(s) && !s.includes('ENGINE_LAMPS'); };
const MASK = /\b(getShadowMask\s*\(|(point|spot)(LightShadows|ShadowMap)\s*\[)/, masks = m => m.isShadowMaterial === true || MASK.test(code(m)); // reads the shadows of three.js itself
let made = 0, asked = null; const stack = []; // made: lights of the whole page; asked: the scene whose things three.js goes through just now
const refuse = (s, m) => { s.refused = true; say('own', `the shader of a material${m.name ? ` "${m.name}"` : ''} goes through pointLights or spotLights itself; its scene keeps three.js's way, slower with many lamps`); };
const unshade = (s, m) => { s.unshaded = true; s.shade = null; say('mask', `a material${m.name ? ` "${m.name}"` : ''} (${m.type}) reads the shadows of three.js itself: the lamps with shadows of its scene stay with three.js, which can do about a dozen`); };
/** Do these lamps light different places? How many of them reach where one of them hangs. */
const spread = lamps => {
  if (lamps.length >= MANY) return true; let sum = 0; for (const l of lamps) { l.updateWorldMatrix(true, false); _a.setFromMatrixPosition(l.matrixWorld); for (const o of lamps) { const e = o.matrixWorld.elements; if (_a.distanceTo(_b.set(e[12], e[13], e[14])) < o.distance) sum++; } }
  return sum < lamps.length * lamps.length / 2;
};
function stateOf(scene, renderer) {
  if (made < SHADES || scene.userData?.lamps === false) return null; let s = scenes.get(scene); if (!s) scenes.set(scene, s = new Lamps());
  s.casts = renderer.shadowMap.enabled && renderer.shadowMap.type !== VSMShadowMap; s.kind = renderer.shadowMap.type; if (s.refused) return null; const most = renderer.capabilities.maxFragmentUniforms / 2;
  if (s.on && s.endless > most) s.all = true;
  if (s.made !== made || s.cast !== s.castChecked || !s.on && s.seen !== s.checked) {
    s.made = made; const lamps = []; let endless = 0, casters = 0, own = null, mask = null; scene.traverseVisible(o => { if (o.isLight && able(o)) { if (o.castShadow && renderer.shadowMap.enabled) casters++; else if (o.distance > 0) lamps.push(o); else endless += room(o); } else if (o.material) for (const m of [o.material].flat()) { if (!own && alone(m)) own = m; if (!mask && masks(m)) mask = m; } });
    s.checked = s.seen; s.castChecked = s.cast; const many = casters >= SHADES && s.casts && !s.unshaded; if (!s.on) s.all = endless > most;
    if (!s.on && (s.all || many && !mask || lamps.length >= FEW && spread(lamps))) { if (own) { refuse(s, own); return null; } s.on = true; }
    if (many && !s.shade) { if (mask) unshade(s, mask); else if (s.on) s.shade = new LampShadows(); }
    if (!s.on && endless >= 16 * 4) say('endless', `${Math.round(endless / 4)} lamps have no distance, so each lights every place, however far. new PointLight(color, intensity, distance) with the metres it reaches makes many lamps quick`);
  } s.seen = s.endless = s.cast = 0; s.list.length = 0; return s;
}
Object.defineProperty(Light.prototype, 'isLight', {configurable: true, enumerable: true, set() { made++; }, get() {
  const s = asked; if (s === null || !able(this)) return true;
  if (this.castShadow && s.casts) { s.cast++; if (!s.shade) { if (s.unshaded || s.cast <= LEFT) return true; s.on = true; s.shade = new LampShadows(); texts(s); } s.list.push(this); return false; } // so many at once: more would be too many textures for a shader of three.js
  if (this.castShadow && s.kind === VSMShadowMap) return true; if (!(this.distance > 0)) { s.endless += room(this); if (!s.all) return true; } else s.seen++; if (!s.on) return true; s.list.push(this); return false;
}});
const lit = m => m.isMeshStandardMaterial || m.isMeshPhongMaterial || m.isMeshLambertMaterial || m.isMeshToonMaterial || m.isShaderMaterial && m.lights === true, base = Material.prototype.customProgramCacheKey, KEY = Symbol('engine.lamps');
Object.defineProperty(Material.prototype, 'customProgramCacheKey', {configurable: true, enumerable: false, set(f) { this[KEY] = f; }, get() {
  const own = this[KEY] ?? base; return function () { const key = own.call(this), s = stack.at(-1); asked = null; prepare(this); if (s?.shade && this.isShadowMaterial) unshade(s, this); if (!s?.on || !lit(this)) return key; if (!s.refused && alone(this)) refuse(s, this); if (s.shade && masks(this)) unshade(s, this); return key + ' lamps' + (added.normal_pars_fragment ? ' shadows ' + s.kind : ''); };
}});
// A material keeps its shader while three.js counts the same lights; when a scene is taken over it must ask again (its shaders are kept: nothing is made twice).
const first = Material.prototype.onBeforeRender, TAKEN = Symbol('engine.lamps.taken');
Material.prototype.onBeforeRender = function (...a) { if (made >= SHADES && lit(this)) { const s = stack.at(-1), on = !s?.on ? 0 : s.shade ? 2 + s.kind : 1; if ((this[TAKEN] ?? 0) !== on) { this[TAKEN] = on; this.needsUpdate = true; } } first.apply(this, a); };
const enter = (scene, renderer) => { const s = stateOf(scene, renderer), before = asked; stack.push(s); asked = s; texts(s); return before; };
const leave = before => { stack.pop(); asked = before; const s = stack.at(-1); texts(s); if (s?.on && s.data) show(s, false); };
const wrapped = {
  render: draw => function (scene, camera) {
    if (made < SHADES) return draw.call(this, scene, camera); const renderer = this, shadows = this.shadowMap; if (!shadows[KEY]) { // three.js calls it when it has gone through the scene, and before it draws anything
      const cast = shadows.render; shadows[KEY] = true; shadows.render = function (...a) { const s = asked, auto = this.autoUpdate || this.needsUpdate; asked = null; cast.apply(this, a); if (s?.on) { show(s, s.ready(a[1], a[2], renderer, cast, auto)); if (s.casters.length) this.needsUpdate = false; } }; }
    const before = enter(scene, this), s = asked, own = s && Object.getOwnPropertyDescriptor(scene, 'onBeforeRender'); let away = false; const back = () => { if (away) { away = false; Object.defineProperty(scene, 'onBeforeRender', own); } };
    if (own?.configurable) { const hook = scene.onBeforeRender; asked = null; away = true; Object.defineProperty(scene, 'onBeforeRender', {configurable: true, enumerable: true, writable: true, value: function (...a) { back(); hook.apply(this, a); asked = s; }}); } // what the page does there sees its lamps. Not by an assignment: it may be a property with a setter (collect.js)
    try { return draw.call(this, scene, camera); } finally { back(); leave(before); }
  },
  compile: make => function (scene, camera, target = null) { const before = enter(target ?? scene, this); try { return make.call(this, scene, camera, target); } finally { leave(before); } },
};
if (REVISION === '174' && ShaderChunk.lights_fragment_begin.includes('RE_Direct( directLight, geometryPosition, geometryNormal, geometryViewDir, geometryClearcoatNormal, material, reflectedLight )')) {
  for (const name in wrapped) Object.defineProperty(WebGLRenderer.prototype, name, {configurable: true, get() { return undefined; }, set(f) { Object.defineProperty(this, name, {value: wrapped[name](f), writable: true, configurable: true, enumerable: true}); }});
  for (const u of [UniformsLib.lights, ...['standard', 'physical', 'phong', 'lambert', 'toon'].map(k => ShaderLib[k].uniforms)]) Object.assign(u, {lampMap: {value: map}, lampAt: {value: AT}, lampShade: {value: shade}});
}
/** For looking at it: how many lamps, cells, and the most in one place; how many of them cast shadows, and the sides drawn for them in the last picture, of them those where only what moves was. */
export const lampsOf = scene => { const s = scenes.get(scene); return s?.on && s.data ? {lamps: s.count, cells: s.cells, most: s.most, everywhere: s.at[1].w, shadows: s.casters.length, drew: s.casters.length ? s.shade.drew : 0, copied: s.casters.length ? s.shade.copied : 0} : null; };
