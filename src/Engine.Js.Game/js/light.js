// The light of the scene in a shader of the page's own. In the fragmentShader of a ShaderMaterial:
//
//   #include <engine_light>
//   ...   gl_FragColor = vec4(colour * engineLight(place, normal), 1.);     // place and normal in the world, colour linear
//
// Nothing to import, no `lights: true`, no uniforms, nothing in the vertex shader: every lamp, the sun, their shadows (receiveShadow),
// AmbientLight, HemisphereLight, LightProbe, the many lamps of lamps.js and the light of Bounce. A white surface is that of a white MeshLambertMaterial, for this is
// three.js's own text, read when the shader is made (so it has what lamps.js, bounce.js and clouds.js have added), with other names so that nothing meets those of the page.
// Docs: spec/js-shader-light-v1.md.
import {REVISION, ShaderChunk, UniformsLib, UniformsUtils} from 'three';

const NAME = 'engine_light', LINE = /^[ \t]*#include[ \t]+<engine_light>/m, OTHERS = /^[ \t]*#include[ \t]+<(lights_pars_begin|shadowmap_pars_fragment|lights_\w+_pars_fragment)>/m;
const OWN = 'engineLit_', OURS = /^(lamp|bounce|cloud)[A-Z]/; // uniforms that are not three.js's: they too get names of their own
const fail = (code, text) => { throw Object.assign(Error(`${code}: ${text}`), {code}); };

// What three.js hands over from the corners of a mesh is worked out here from the place, so the page's vertex shader need not know of it.
const moved = (matrix, light) => `( ${matrix}[ i ] * vec4( lightPlace + lightFacing * ${light}.shadowNormalBias, 1. ) )`;
const WAYS = [
  [/varying vec4 vSpotLightCoord\[ (\w+) \];/, 'uniform mat4 spotLightMatrix[ $1 ];'], [/varying vec4 vDirectionalShadowCoord\[ (\w+) \];/, 'uniform mat4 directionalShadowMatrix[ $1 ];'], [/varying vec4 vPointShadowCoord\[ (\w+) \];/, 'uniform mat4 pointShadowMatrix[ $1 ];'],
], PLACES = [
  ['spotLightCoord = vSpotLightCoord[ i ].xyz / vSpotLightCoord[ i ].w;', `
		#if defined( USE_SHADOWMAP ) && ( UNROLLED_LOOP_INDEX < NUM_SPOT_LIGHT_SHADOWS )
			lightCone = ${moved('spotLightMatrix', 'spotLightShadows[ i ]')};
		#else
			lightCone = spotLightMatrix[ i ] * vec4( lightPlace, 1. );
		#endif
			spotLightCoord = lightCone.xyz / lightCone.w;`],
  ['vSpotLightCoord[ i ]', moved('spotLightMatrix', 'spotLightShadow')], ['vDirectionalShadowCoord[ i ]', moved('directionalShadowMatrix', 'directionalLightShadow')], ['vPointShadowCoord[ i ]', moved('pointShadowMatrix', 'pointLightShadow')],
];
const SHINE = `
float lightRough; // 1 or more: no shine is asked for
void lightDirect(const in IncidentLight light, const in vec3 p, const in vec3 n, const in vec3 eye, const in vec3 coat, const in LambertMaterial material, inout ReflectedLight sum) {
  RE_Direct_Lambert(light, p, n, eye, coat, material, sum); if (lightRough < 0.) return; float nl = saturate(dot(n, light.direction)); if (nl <= 0.) return;
  float a = lightRough * lightRough, a2 = a * a, nv = saturate(dot(n, eye)); vec3 h = normalize(light.direction + eye); float nh = saturate(dot(n, h)), d = nh * nh * (a2 - 1.) + 1.; // GGX, as MeshStandardMaterial (water and wet stone: .04 seen from the front)
  sum.directSpecular += nl * light.color * F_Schlick(vec3(.04), 1., saturate(dot(eye, h))) * (RECIPROCAL_PI * a2 / (d * d)) * .5 / max(nl * sqrt(a2 + (1. - a2) * nv * nv) + nv * sqrt(a2 + (1. - a2) * nl * nl), EPSILON);
}
#undef RE_Direct
#define RE_Direct lightDirect
`;
const chunk = name => { const text = ShaderChunk[name]; return text.replace(/^[ \t]*#include[ \t]+<(\w+)>/gm, (_, n) => chunk(n)); };
/** Other names for all that the text defines: the page may have its own PI, pow2() or #include <common>. */
function apart(text) {
  const names = new Set(); let deep = 0;
  for (const line of text.split('\n')) {
    const bare = line.replace(/\/\/.*/, ''); let m;
    if ((m = /^\s*#define\s+(\w+)/.exec(bare)) || (m = /^\s*struct\s+(\w+)/.exec(bare))) names.add(m[1]);
    else if (deep === 0) { for (const c of bare.matchAll(/\buniform\s+[^;]*?(\w+)\s*(?:\[[^\]]*\])?\s*;/g)) if (OURS.test(c[1])) names.add(c[1]); for (const c of bare.matchAll(/(?:^|;)\s*(?:float|bool|uint|uvec\d|vec\d)\s+(\w+)\s*(?=;)/g)) names.add(c[1]); if ((m = /^\s*(?:highp\s+|mediump\s+|lowp\s+)?\w+\s+(\w+)\s*\(/.exec(bare)) && !/^\s*(#|uniform|varying|layout|return)/.test(bare)) names.add(m[1]); for (const c of bare.matchAll(/\bconst\s+(?:highp\s+)?\w+\s+(\w+)\s*=/g)) names.add(c[1]); }
    for (const c of bare) if (c === '{') deep++; else if (c === '}') deep--;
  }
  names.delete('engineLight'); return text.replace(/\b[A-Za-z_]\w*\b/g, (n, at) => names.has(n) && text[at - 1] !== '.' ? OWN + n : n);
}
let last = '', made = '';
function build() {
  let pars = ['common', 'packing', 'lights_pars_begin', 'shadowmap_pars_fragment', 'lights_lambert_pars_fragment'].map(chunk).join('\n'), body = ['lights_fragment_begin', 'lights_fragment_maps', 'lights_fragment_end'].map(chunk).join('\n');
  if (pars.length + body.length === last.length && pars + body === last) return made; last = pars + body;
  pars = pars.replace(/^\s*varying vec3 (vViewPosition|vPosition);/gm, ''); for (const [from, to] of WAYS) pars = pars.replace(from, to); for (const [from, to] of PLACES) body = body.replaceAll(from, to);
  return made = apart(`${pars}
${SHINE}
/** The light at a place of the world on a surface that looks towards facing, to multiply a linear colour with; shine: what a wet or polished surface throws back, to add. */
vec3 engineLight(vec3 lightPlace, vec3 facing, float roughness, out vec3 shine) {
  vec3 lightFacing = normalize(facing), normal = normalize(mat3(viewMatrix) * lightFacing), vViewPosition = -(viewMatrix * vec4(lightPlace, 1.)).xyz; vec4 lightCone; lightRough = roughness < 0. ? -1. : clamp(roughness, .0525, 1.);
  LambertMaterial material; material.diffuseColor = vec3(1.); material.specularStrength = 1.; ReflectedLight reflectedLight = ReflectedLight(vec3(0.), vec3(0.), vec3(0.), vec3(0.));
${body}
  shine = reflectedLight.directSpecular; return reflectedLight.directDiffuse + reflectedLight.indirectDiffuse;
}
vec3 engineLight(vec3 place, vec3 facing) { vec3 shine; return engineLight(place, facing, -1., shine); }
/** Of a surface with flat faces: which way it looks is seen from the places beside. */
vec3 engineLight(vec3 place) { return engineLight(place, cross(dFdx(place), dFdy(place))); }
`);
}
Object.defineProperty(ShaderChunk, NAME, {configurable: true, enumerable: false, get() { if (REVISION !== '174') fail('LIGHT_THREE_VERSION', `#include <${NAME}> is for three.js r174; this is r${REVISION}`); return build(); }});

/** Does this material take the light of the scene by the line above? */
export const takesLight = m => m.isShaderMaterial === true && LINE.test(m.fragmentShader);
/** lamps.js asks for every material before three.js makes its shader: gives it what three.js wants of a material with lights. */
export function prepare(m) {
  if (m.isShaderMaterial !== true) return; const name = m.name ? ` "${m.name}"` : '';
  if (LINE.test(m.vertexShader)) fail('LIGHT_IN_VERTEX_SHADER', `the material${name} has #include <${NAME}> in its vertexShader; it belongs into the fragmentShader`);
  if (!takesLight(m)) return;
  if (m.isRawShaderMaterial) fail('LIGHT_RAW_SHADER', `#include <${NAME}> needs a ShaderMaterial, not a RawShaderMaterial${name}`);
  const other = OTHERS.exec(m.fragmentShader); if (other) fail('LIGHT_TWICE', `the material${name} has #include <${other[1]}> besides #include <${NAME}>, which has all of it already; take it out`);
  m.lights = true; const all = Object.entries(UniformsLib.lights).map(([k, u]) => [OURS.test(k) ? OWN + k : k, u]).filter(([k]) => !(k in m.uniforms)); if (all.length) Object.assign(m.uniforms, UniformsUtils.clone(Object.fromEntries(all)));
}
