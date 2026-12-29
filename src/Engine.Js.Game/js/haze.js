// The haze of a sky has the colour of the sky behind it: red towards a low sun, blue away from it. Part of sky.js: new Sky({hazeSun: 1}). Pages do not import this.
// Every material that takes scene.fog looks up the colour for its own direction; until a sky asks for it, all shaders are three.js's own.
// Plain three.js: the same in a browser. Docs: spec/js-sky-v1.md.
import {REVISION, ShaderChunk, ShaderLib, UniformsLib, Vector4} from 'three';

const PARTS = 5, same = v => { v.clone = () => v; return v; }; // three.js copies the uniforms of a material; these are one for all
/** The colour round the horizon as the sum of PARTS shapes; the last: where the sun stands (x, z), how much (0: not at all). */
export const ROUND = Array.from({length: PARTS + 1}, () => same(new Vector4()));
export const HAZE = `
#ifndef ENGINE_HAZE
#define ENGINE_HAZE
uniform highp vec4 hazeRound[${PARTS + 1}];
/** The haze in a direction of the world; plain: what it is where the direction says nothing (straight down). */
vec3 hazeToward(vec3 d, vec3 plain) {
  vec4 s = hazeRound[${PARTS}]; float l = length(d.xz), much = s.z * smoothstep(.02, .3, l / max(length(d), 1e-6)), c = dot(d.xz, s.xy) / max(l, 1e-6);
  return mix(plain, max(vec3(0.), hazeRound[0].rgb + hazeRound[1].rgb * c + hazeRound[2].rgb * c * c + hazeRound[3].rgb / (1.12 - c) + hazeRound[4].rgb / (1.03 - c)), much);
}
#endif
`;
// The shapes of hazeToward: a sum costs a pixel less than looking up a row of colours, and grass and leaves are many pixels over each other.
// The last two are the glow round a low sun; together they are within 3 % of the sky at every hour.
const shapes = c => [1, c, c * c, 1 / (1.12 - c), 1 / (1.03 - c)];
/** Cosines of the turns away from the sun at which roundOf wants to know the colour, closer together near the sun. */
export const TURNS = Array.from({length: 17}, (_, i) => Math.cos(Math.PI * (i / 16) ** 1.6));
// Least squares, worked out once: the weight of each colour in each part.
const WEIGHTS = (() => {
  const m = TURNS.map(shapes), a = Array.from({length: PARTS}, (_, i) => [...Array.from({length: PARTS}, (_, j) => m.reduce((n, r) => n + r[i] * r[j], 0)), ...m.map(r => r[i])]);
  for (let i = 0; i < PARTS; i++) { let k = i; for (let j = i + 1; j < PARTS; j++) if (Math.abs(a[j][i]) > Math.abs(a[k][i])) k = j; [a[i], a[k]] = [a[k], a[i]]; const v = a[i][i]; a[i] = a[i].map(x => x / v); for (let j = 0; j < PARTS; j++) if (j !== i) { const f = a[j][i]; a[j] = a[j].map((x, n) => x - f * a[i][n]); } } return a.map(r => r.slice(PARTS));
})();
/** The colours at TURNS become what the shaders have; sunward: where the sun stands. */
export function roundOf(colors, sunward, much) {
  WEIGHTS.forEach((w, i) => { let r = 0, g = 0, b = 0; w.forEach((k, n) => { const c = colors[n]; r += k * c.r; g += k * c.g; b += k * c.b; }); ROUND[i].set(r, g, b, 0); }); const l = Math.hypot(sunward.x, sunward.z); ROUND[PARTS].set(l ? sunward.x / l : 1, l ? sunward.z / l : 0, much, 0);
}
/** What hazeToward gives for the cosine of a turn: for checks. */
export const hazeAt = c => shapes(c).reduce((a, k, i) => [a[0] + k * ROUND[i].x, a[1] + k * ROUND[i].y, a[2] + k * ROUND[i].z], [0, 0, 0]).map(v => Math.max(0, v));
const MIX = 'mix( gl_FragColor.rgb, fogColor, fogFactor )', DEPTH = 'vFogDepth = - mvPosition.z;'; let on = false;
/** From now on: materials whose shader is made later take part. */
export function hook() {
  if (on) return; const c = ShaderChunk; if (REVISION !== '174' || !c.fog_fragment.includes(MIX) || !c.fog_vertex.includes(DEPTH)) throw Object.assign(Error(`SKY_THREE: hazeSun needs the shaders of three.js r174, this is r${REVISION}`), {code: 'SKY_THREE'}); on = true;
  c.fog_pars_vertex += '\n#ifdef USE_FOG\n\tvarying vec3 vHazeWay;\n#endif'; c.fog_vertex = c.fog_vertex.replace(DEPTH, DEPTH + '\n\tvHazeWay = mvPosition.xyz * mat3( viewMatrix );');
  c.fog_pars_fragment = `#ifdef USE_FOG\n\tvarying vec3 vHazeWay;\n${HAZE}\n#endif\n${c.fog_pars_fragment}`;
  // Here the colours are those of the canvas already; the dome has the haze before tone mapping, so it goes the same way.
  c.fog_fragment = c.fog_fragment.replace(MIX, 'mix( gl_FragColor.rgb, hazeShown( fogColor, fogFactor ), fogFactor )');
  c.fog_pars_fragment += `\n#ifdef USE_FOG\nvec3 hazeShown( vec3 plain, float much ) {\n\tif ( much < .002 || hazeRound[ ${PARTS} ].z <= 0. ) return plain; // so little is not seen\n\tvec3 h = hazeToward( vHazeWay, hazeRound[ 0 ].rgb );\n#if defined( TONE_MAPPING )\n\th = toneMapping( h );\n#endif\n\treturn linearToOutputTexel( vec4( h, 1. ) ).rgb;\n}\n#endif`;
  for (const u of [UniformsLib.fog, ...Object.values(ShaderLib).map(s => s.uniforms).filter(u => u.fogColor)]) u.hazeRound = {value: ROUND};
}
/** For a shader of the engine that mixes in fogColor itself, before tone mapping: `way` is the direction in the world. As it was while no sky has asked. */
export const hazy = (text, way, from = 'fogColor', find = from) => on ? text.replace('void main() {', `${HAZE}void main() {`).replace(find, find.replace(from, `hazeToward(${way}, ${from})`)) : text;
/** The direction as a varying, for the two shaders of such a material: set behind `find` in the vertex shader. */
export const hazyWay = (text, find = null, way = '') => { if (!on) return text; const t = text.replace('void main() {', 'varying vec3 vHazeWay;\nvoid main() {'); return find ? t.replace(find, `${find} vHazeWay = ${way};`) : t; };
