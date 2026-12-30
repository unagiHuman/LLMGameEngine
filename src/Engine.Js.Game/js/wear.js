// wear(crate); wear(model, {kind: 'painted metal', edges: .6, dirt: .3});
// MeshStandardMaterial and MeshPhysicalMaterial, including skinned meshes. No UV set required.
import {BufferAttribute, DataTexture, LinearFilter, LinearMipmapLinearFilter, RepeatWrapping, Vector3} from 'three';
import {dice, fail, hooked} from './outdoor.js';

const settings = {kind: 'auto', edges: .65, dirt: .42, scratches: .55, scale: 1, seed: null};
const kinds = ['metal', 'painted metal', 'wood', 'stone', 'leather', 'cloth', 'plastic'];
const names = [
  /paint|enamel|lacquer|塗装/, /wood|oak|pine|cedar|timber|plank|crate|木/, /stone|rock|marble|brick|granite|concrete|石|岩/,
  /leather|hide|suede|革/, /cloth|fabric|cotton|denim|linen|canvas|wool|shirt|trousers|布/, /plastic|rubber|vinyl|resin|樹脂/,
  /metal|steel|iron|silver|copper|bronze|brass|gold|alumin|chrome|金属|鉄/
];
function identify(mesh, material) {
  for (const text of [material.name, mesh.name]) {
    const i = names.findIndex(pattern => pattern.test(text.toLowerCase()));
    if (i >= 0) return (i + 1) % kinds.length;
  }
  return material.metalness > .55 ? 0 : 6;
}

// A single tile for all materials. Grime at several scales, small pits, fibres and tapered cuts.
// Let the GPU filter each channel before the shader uses it. Built only on first use.
let tile, users = 0;
function grain() {
  if (tile) return tile;
  const n = 512, random = dice(1771), data = new Uint8Array(n * n * 4);
  const wave = size => {
    const grid = Float32Array.from({length: size * size}, random);
    const v = (a, b) => grid[(a & (size - 1)) + size * (b & (size - 1))];
    return (x, y) => {
      const i = Math.floor(x), j = Math.floor(y);
      let u = x - i, w = y - j; u *= u * (3 - 2 * u); w *= w * (3 - 2 * w);
      return (1 - w) * ((1 - u) * v(i,j) + u * v(i+1,j)) + w * ((1 - u) * v(i,j+1) + u * v(i+1,j+1));
    };
  };
  const low = wave(8), medium = wave(32), high = wave(128);
  for (let y = 0; y < n; y++) for (let x = 0; x < n; x++) {
    const k = (x + n * y) * 4, a = low(x/64, y/64), b = medium(x/16, y/16), c = high(x/4, y/4);
    data[k] = a * 104 + b * 72 + c * 47 + random() * 32;
    data[k+1] = random() * 155 + c * 100;
    data[k+2] = 128 + 70 * Math.sin(x * Math.PI / 4 + 31 * a + 7 * b) + (random() - .5) * 98;
  }
  for (let i = 0; i < 470; i++) {
    const x = random() * n, y = random() * n, angle = random() * 3.14, length = 4 + random() ** 3 * 60;
    const depth = 60 + random() * 195, dx = Math.cos(angle), dy = Math.sin(angle);
    // Integrate a narrow stroke across texel boundaries. A binary line
    // becomes a staircase on a close-up, even with bilinear filtering.
    for (let j = 0; j < length; j += .5) {
      const px = x + dx * j, py = y + dy * j;
      const fade = depth * Math.sin(j * Math.PI / length);
      for (let v = Math.floor(py); v <= Math.floor(py) + 1; v++) for (let u = Math.floor(px); u <= Math.floor(px) + 1; u++) {
        const k = 4 * ((u & (n-1)) + n * (v & (n-1))) + 3;
        const width = Math.max(0, 1 - (px-u) ** 2 - (py-v) ** 2);
        data[k] = Math.max(data[k], fade * width);
      }
    }
  }
  tile = new DataTexture(data, n, n);
  tile.wrapS = tile.wrapT = RepeatWrapping;
  tile.minFilter = LinearMipmapLinearFilter; tile.magFilter = LinearFilter;
  tile.generateMipmaps = tile.needsUpdate = true;
  return tile;
}

// One triangle per three consecutive corners. Weld only while looking up neighbours:
// normals, seams, joints, morph deltas and groups on the actual vertices stay separate.
// Each of the three components measures the distance to one edge, positive for a ridge,
// negative for a valley. Offset by one to keep the sign even at the edge itself.
function edgesOf(source) {
  const g = source.index ? source.toNonIndexed() : source.clone();
  g.setDrawRange(source.drawRange.start, source.drawRange.count);
  g.name = source.name;
  g.computeBoundingBox();
  const p = g.attributes.position, ids = new Map(), pending = new Map(), field = new Float32Array(p.count * 3);
  const extent = g.boundingBox.getSize(new Vector3()).length(), unit = 1e5 / (extent || 1);
  const id = v => {
    const key = Math.round(v.x * unit) + '/' + Math.round(v.y * unit) + '/' + Math.round(v.z * unit);
    if (!ids.has(key)) ids.set(key, ids.size);
    return ids.get(key);
  };
  const mark = (i, j, h, sign) => {
    for (let k = 0; k < 3; k++) field[3 * (i + k) + j] = sign * (1 + (j === k ? h : 0));
  };
  const v = [new Vector3(), new Vector3(), new Vector3()], side = new Vector3(), normal = new Vector3(), across = new Vector3();
  for (let i = 0; i < p.count; i += 3) {
    for (let j = 0; j < 3; j++) v[j].fromBufferAttribute(p, i + j);
    normal.crossVectors(side.subVectors(v[1], v[0]), across.subVectors(v[2], v[0]));
    const area = normal.length();
    if (!area) continue;
    normal.divideScalar(area);
    const keys = v.map(id);
    for (let j = 0; j < 3; j++) {
      const a = (j + 1) % 3, b = (j + 2) % 3;
      if (keys[a] === keys[b]) continue;
      const key = keys[a] * p.count + keys[b], other = pending.get(keys[b] * p.count + keys[a]);
      const h = area / side.subVectors(v[b], v[a]).length();
      if (!other) {
        pending.set(key, {i, j, h, normal: normal.clone()});
        continue;
      }
      pending.delete(keys[b] * p.count + keys[a]);
      const cosine = normal.dot(other.normal);
      if (cosine > .91 || cosine < -.9999) continue; // smooth sides and back-to-back faces
      const sign = across.subVectors(v[j], v[a]).dot(other.normal) < 0 ? 1 : -1;
      mark(i, j, h, sign); mark(other.i, other.j, other.h, sign);
    }
  }
  g.setAttribute('wearEdge', new BufferAttribute(field, 3));
  return g;
}

const vertex = `
attribute vec3 wearEdge;
varying vec3 wearPoint, wearDistance;
varying float wearHeight;
uniform vec3 wearScale, wearShift;
uniform vec2 wearBounds;
`;
const rest = `
  // Before skinning, morphs and instance transforms. A pattern belongs to a piece of material.
  wearPoint = position * wearScale + wearShift;
  #ifdef USE_INSTANCING
    wearPoint += fract(vec3(.618034,.414214,.732051) * float(gl_InstanceID)) * 7.;
  #endif
  wearHeight = clamp((position.y - wearBounds.x) * wearBounds.y, 0., 1.);
  wearDistance = wearEdge;
`;

const fragment = `
varying vec3 wearPoint, wearDistance;
varying float wearHeight;
uniform sampler2D wearMap;
uniform vec3 wearAmount;
#if WEAR_KIND == 2
  uniform vec3 wearAxis;
#endif
uniform float wearWidth;
vec4 wearRead(vec3 p, vec3 w) {
  return texture2D(wearMap, p.zy) * w.x + texture2D(wearMap, p.xy) * w.z + texture2D(wearMap, p.xz) * w.y;
}
float wearAt(vec3 d, float width) {
  vec3 dist = mix(vec3(100.), d - 1., step(vec3(.5), d));
  float x = min(min(dist.x, dist.y), dist.z);
  float aa = min(fwidth(x), width * 3.);
  return 1. - smoothstep(max(.0, width * .32 - aa), width + aa, x);
}
void wearSurface(inout vec3 rgb, inout float rough, inout float metal) {
  vec3 p = wearPoint;
  vec3 w = abs(cross(dFdx(p), dFdy(p)));
  w *= w; w /= max(dot(w, vec3(1.)), 1e-24);
  vec4 a = wearRead(p, w), b = wearRead(p * 4.27, w);
  float speck = a.g - .5, stain = (a.r - .5) * 2.2 + (b.r - .5) * 1.3;
  float cuts = max(a.a, b.a * .65);
  float ridge = wearAt(wearDistance, wearWidth * clamp(1. + stain * 1.8 + speck, .12, 2.4));
  float valley = wearAt(-wearDistance, wearWidth * 3.2);
  float feet = 1. - smoothstep(.0, .36, wearHeight);
  float patches = smoothstep(.14, .75, stain + .15 * speck);
  float soil = clamp(wearAmount.y * (.15 + .8 * feet + valley + patches * (.42 + feet) + .7 * stain), 0., 1.);
  float edge = wearAmount.x * ridge * clamp(.96 + stain + speck, .1, 1.5);
  float scuff = wearAmount.z * cuts;
  float age = max(max(wearAmount.x, wearAmount.y), wearAmount.z);
  float polish = .3;
  vec3 under;
  float bare = 0.;
  #if WEAR_KIND == 0
    under = mix(rgb, vec3(.76,.75,.7), .46);
    bare = 1.;
    rgb = mix(rgb, vec3(.16,.055,.018), soil * patches * .65);
  #elif WEAR_KIND == 1
    under = vec3(.38,.36,.32);
    bare = .94;
    edge = smoothstep(.10, .7, edge + patches * wearAmount.x * .36);
    rgb = mix(rgb, vec3(.19,.052,.013), soil * patches * .86);
  #elif WEAR_KIND == 2
    // Lay the grain along the length of the board, including its two side projections.
    vec3 cut = p * (vec3(1.42) - wearAxis * 1.27);
    vec4 fibre = texture2D(wearMap, mix(cut.zy, cut.yz, wearAxis.z)) * w.x
               + texture2D(wearMap, mix(cut.xy, cut.yx, wearAxis.x)) * w.z
               + texture2D(wearMap, mix(cut.xz, cut.zx, wearAxis.x)) * w.y;
    rgb *= 1. + age * (.47 * (fibre.b - .5) + .55 * (fibre.r - .5));
    under = rgb * 1.22 + vec3(.18,.102,.041);
    polish = .64;
  #elif WEAR_KIND == 3
    rgb *= 1. + age * (speck * .43 + stain * .53);
    under = rgb * 1.4 + vec3(.085);
    polish = .79;
    scuff *= .26;
  #elif WEAR_KIND == 4
    under = rgb * 1.32 + vec3(.14,.064,.024);
    rgb *= 1. + age * (.33 * speck + .23 * (b.g - .5));
    polish = .48;
  #elif WEAR_KIND == 5
    rgb *= 1. + age * (.32 * (b.b - .5) + .21 * (b.g - .5));
    under = rgb * 1.2 + vec3(.1);
    polish = .92;
    scuff *= .12;
  #else
    under = rgb * .85 + vec3(.16);
    polish = .53;
  #endif
  float expose = clamp(edge + scuff, 0., 1.);
  rgb *= 1. + age * (.27 * stain + .13 * speck);
  rgb = mix(rgb, under, expose);
  metal = mix(metal, bare, expose);
  rough = mix(clamp(rough + age * (.22 * stain + .16 * speck), 0., 1.), polish, expose);
  soil *= 1. - .75 * expose;
  rgb = mix(rgb, rgb * vec3(.28,.21,.14) + vec3(.027,.019,.012), soil);
  rough = mix(rough, .91, soil);
  metal *= 1. - soil;
}
`;


function dress(mesh, g, original, options, random) {
  const kind = options.kind === 'auto' ? identify(mesh, original) : kinds.indexOf(options.kind);
  const m = original.clone();
  const scale = mesh.getWorldScale(new Vector3());
  scale.set(Math.abs(scale.x), Math.abs(scale.y), Math.abs(scale.z)).divideScalar(options.scale);
  const {min, max} = g.boundingBox;
  const length = new Vector3().subVectors(max, min).multiply(scale);
  const uniforms = {
    wearMap: {value: grain()}, wearScale: {value: scale},
    wearAxis: {value: length.x >= Math.max(length.y, length.z) ? [1,0,0] : length.z > length.y ? [0,0,1] : [0,1,0]},
    wearShift: {value: new Vector3(random(), random(), random()).multiplyScalar(9)},
    wearBounds: {value: [min.y, 1 / (max.y - min.y || 1)]},
    wearWidth: {value: .012 / (Math.max(scale.x, scale.y, scale.z) || 1)},
    wearAmount: {value: [options.edges, options.dirt, options.scratches]}
  };
  const change = shader => {
    const begin = '#include <begin_vertex>', maps = '#include <normal_fragment_maps>';
    if (!shader.vertexShader.includes(begin) || !shader.fragmentShader.includes(maps))
      fail('WEAR_SHADER', 'keep begin_vertex and normal_fragment_maps in onBeforeCompile');
    Object.assign(shader.uniforms, uniforms);
    shader.vertexShader = vertex + shader.vertexShader.replace(begin, begin + rest);
    shader.fragmentShader = '#define WEAR_KIND ' + kind + '\n' + fragment + shader.fragmentShader.replace(maps,
      maps + '\nwearSurface(diffuseColor.rgb, roughnessFactor, metalnessFactor);');
  };
  hooked(m, change, 'wear' + kind + ':' + original.customProgramCacheKey(), original.onBeforeCompile);
  return m;
}

const active = new WeakSet();
let sequence = 0;
/**
 * Dress every mesh under root. Its own geometry and standard or physical materials replace the originals
 * until dispose(). The seed is per call; give one explicitly to repeat a pattern in a later game.
 */
export function wear(root, options = {}) {
  if (!root?.isObject3D) fail('WEAR_OBJECT', 'pass a mesh or a group such as gltf.scene');
  for (const k in options) if (!Object.hasOwn(settings, k)) fail('WEAR_SETTING', 'unknown ' + k + ', use ' + Object.keys(settings).join(', '));
  const o = {...settings, ...options};
  if (o.kind !== 'auto' && !kinds.includes(o.kind)) fail('WEAR_SETTING', 'kind must be auto or ' + kinds.join(', '));
  for (const k of ['edges', 'dirt', 'scratches'])
    if (!Number.isFinite(o[k]) || o[k] < 0 || o[k] > 1) fail('WEAR_SETTING', k + ' must be between 0 and 1');
  if (!(Number.isFinite(o.scale) && o.scale > 0) || o.seed !== null && !Number.isSafeInteger(o.seed))
    fail('WEAR_SETTING', 'scale must be positive and seed an integer');

  // Validate the entire tree before changing a single mesh. A shared material or geometry outside it is untouched.
  const list = [], geometries = new Map(), materials = [];
  root.traverse(mesh => {
    if (!mesh.isMesh) return;
    const {material, geometry} = mesh, name = mesh.name || mesh.type;
    if (mesh.isBatchedMesh || active.has(mesh)) fail('WEAR_OBJECT', name + ' is batched or has wear already');
    const n = geometry?.index?.count ?? geometry?.attributes.position?.count;
    if (!n || n % 3 || !geometry.attributes.position) fail('WEAR_OBJECT', name + ' needs triangles and positions');
    const parts = [material].flat();
    if (!parts.length || parts.some(m => !m?.isMeshStandardMaterial))
      fail('WEAR_MATERIAL', 'use MeshStandardMaterial or MeshPhysicalMaterial on every part of ' + name);
    list.push({mesh, geometry, material});
  });
  if (!list.length) fail('WEAR_OBJECT', 'no meshes under this object');
  const random = dice(o.seed ?? ++sequence);
  for (const item of list) {
    const {mesh, geometry, material} = item;
    if (!geometries.has(geometry)) geometries.set(geometry, edgesOf(geometry));
    const g = geometries.get(geometry);
    const make = m => {
      const copy = dress(mesh, g, m, o, random);
      materials.push(copy);
      return copy;
    };
    item.worn = Array.isArray(material) ? material.map(make) : make(material);
  }
  for (const {mesh, geometry, worn} of list) {
    mesh.geometry = geometries.get(geometry); mesh.material = worn;
    active.add(mesh);
  }
  users++;
  let on = true;
  return {dispose() {
    if (!on) return;
    on = false;
    for (const {mesh, geometry, material, worn} of list) {
      active.delete(mesh);
      if (mesh.geometry === geometries.get(geometry)) mesh.geometry = geometry;
      if (mesh.material === worn) mesh.material = material;
    }
    for (const m of materials) m.dispose();
    for (const g of geometries.values()) g.dispose();
    if (!--users) { tile.dispose(); tile = null; }
  }};
}
