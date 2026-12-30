// Each scene twice: with a white-times-colour ShaderMaterial that has #include <engine_light>, and with MeshLambertMaterial (its shine: MeshStandardMaterial).
import * as THREE from 'three';
import {lampsOf} from '../js/engine/lamps.js';
import {Bounce} from '../js/engine/bounce.js';

export async function check(renderer) {
  const W = 320, H = 180, target = new THREE.WebGLRenderTarget(W, H), gl = renderer.getContext(), out = []; let bad = 0, seed = 5; const rnd = () => (seed = (seed * 16807) % 2147483647) / 2147483647;
  const camera = new THREE.PerspectiveCamera(60, W / H, .1, 200); camera.position.set(0, 6, 22); camera.lookAt(0, 0, 0); camera.updateMatrixWorld();
  const draw = (scene, eye = camera) => { renderer.setRenderTarget(target); renderer.render(scene, eye); const p = new Uint8Array(W * H * 4); renderer.readRenderTargetPixels(target, 0, 0, W, H, p); renderer.setRenderTarget(null); return p; };
  const tell = (name, ok, text) => { if (!ok) bad++; out.push(`${ok ? 'ok  ' : 'FAIL'} ${name}: ${text}`); };
  // What a page may have that three.js has too: its own PI, pow2(), saturate, #include <common>.
  const own = (color, head = '', shine = null) => new THREE.ShaderMaterial({uniforms: {color: {value: color}}, vertexShader: 'varying vec3 place, facing; void main() { vec4 w = modelMatrix * vec4(position, 1.); place = w.xyz; facing = mat3(modelMatrix) * normal; gl_Position = projectionMatrix * viewMatrix * w; }',
    fragmentShader: `${head}\n#include <engine_light>\nuniform vec3 color; varying vec3 place, facing;\nvoid main() { ${shine == null ? 'gl_FragColor = vec4(color * engineLight(place, normalize(facing)), 1.);' : `vec3 shine, light = engineLight(place, normalize(facing), ${shine.toFixed(3)}, shine); gl_FragColor = vec4(color * light + shine, 1.);`} }`});
  const world = make => {
    const s = new THREE.Scene(), floor = new THREE.Mesh(new THREE.PlaneGeometry(60, 60), make(new THREE.Color(0x999999))); floor.rotation.x = -Math.PI / 2; floor.receiveShadow = true; s.add(floor);
    for (let i = 0; i < 40; i++) { const o = new THREE.Mesh(i % 2 ? new THREE.BoxGeometry(1.5, 2, 1.5) : new THREE.SphereGeometry(1, 24, 16), make(new THREE.Color().setHSL(i * .37 % 1, .5, .6))); o.position.set((i % 8 - 3.5) * 4, 1, (Math.floor(i / 8) - 2) * 5); o.rotation.y = i; o.castShadow = true; o.receiveShadow = i % 5 !== 0; s.add(o); } return s;
  };
  const lamps = (s, n, spots, cast = 0) => { for (let i = 0; i < n; i++) { const c = new THREE.Color().setHSL(rnd(), .8, .6), l = i % 2 < spots ? new THREE.SpotLight(c, 90, 16, .5 + rnd() * .5, rnd(), 1.5) : new THREE.PointLight(c, 30, 11, 1.5); l.position.set((rnd() - .5) * 30, 3 + rnd() * 4, (rnd() - .5) * 24); l.castShadow = i < cast; l.shadow.normalBias = .03; s.add(l); if (l.target) { l.target.position.set(l.position.x + rnd() * 3, 0, l.position.z + 2); s.add(l.target); } } };
  const sky = s => s.add(new THREE.AmbientLight(0x405060, .7), new THREE.HemisphereLight(0x8899ff, 0x332211, .5)), sun = (s, cast) => { const l = new THREE.DirectionalLight(0xffeecc, 1.5); l.position.set(8, 14, 6); l.castShadow = cast; Object.assign(l.shadow.camera, {left: -25, right: 25, top: 25, bottom: -25}); l.shadow.normalBias = .05; s.add(l); };
  const lambert = c => new THREE.MeshLambertMaterial({color: c}), both = async (name, lights, {a = c => own(c), b = lambert, steps = 1, edge = 0, eye = camera, taken = false, then = null} = {}) => {
    try {
      const made = []; for (const make of [a, b]) { seed = 5; const s = world(make); lights(s); if (then) await then(s); made.push(draw(s, eye)); const took = !!lampsOf(s); if (took !== taken) tell(name, false, `lamps.js ${took ? 'took' : 'left'} it`); }
      const [p, q] = made; let most = 0, many = 0, over = 0, sum = 0; for (let i = 0; i < p.length; i++) { const d = Math.abs(p[i] - q[i]); if (d > most) most = d; if (d) many++; if (d > steps) over++; if (i % 4 < 3) sum += q[i]; } const e = gl.getError(), mean = sum / (W * H * 3);
      tell(name, over <= edge && !e && mean > 4, `most ${most}, ${many} values, ${over} above ${steps}, mean light ${mean.toFixed(1)}${e ? ` glerror ${e}` : ''}`);
    } catch (e) { tell(name, false, e.stack ?? e); }
  };
  const refuses = (name, code, material) => { const s = new THREE.Scene(); s.add(new THREE.Mesh(new THREE.BoxGeometry(), material)); try { draw(s); tell(name, false, 'was drawn'); } catch (e) { tell(name, e.code === code, String(e.message).slice(0, 140)); } finally { renderer.setRenderTarget(null); } };

  renderer.shadowMap.enabled = false;
  await both('ambient and hemisphere', sky);
  await both('a sun', s => { sky(s); sun(s, false); });
  await both('five lamps', s => { sky(s); lamps(s, 5, 1); });
  await both('names of its own', s => { sky(s); lamps(s, 5, 1); }, {a: c => own(c, '#include <common>\n#include <packing>')});
  await both('names of its own, others', s => { sky(s); lamps(s, 5, 1); }, {a: c => own(c, '#define PI 3.\n#define saturate(x) (x)\nfloat pow2(float x) { return x; } struct IncidentLight { float a; }; const float EPSILON2 = 1.;')});
  await both('names of its own, of the engine', s => { sky(s); lamps(s, 70, 1); }, {a: c => own(c, 'uniform float lampMap; vec3 lampAt(vec3 p) { return p; } float lampFar, bounceMap; vec2 lampsAt(vec3 p) { return p.xy; }'), taken: true, steps: 2});
  await both('seventy lamps', s => { sky(s); lamps(s, 70, 1); }, {taken: true, steps: 2});
  await both('a spot light with a picture', s => { lamps(s, 4, 1); const t = new THREE.DataTexture(new Uint8Array([255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 255, 255, 255, 255]), 2, 2); t.needsUpdate = true; s.children.find(o => o.isSpotLight).map = t; }, {edge: 40});
  { const g = new THREE.OrthographicCamera(-16, 16, 9, -9, .1, 100); g.position.set(5, 12, 20); g.lookAt(0, 0, 0); await both('orthographic', s => { sky(s); lamps(s, 5, 1); }, {eye: g}); }
  await both('its shine', s => { sun(s, false); lamps(s, 5, 1); }, {a: c => own(c, '', .4), b: c => new THREE.MeshStandardMaterial({color: c, roughness: .4, metalness: 0}), steps: 6, edge: 500}); // three.js makes round things a little rougher by how they turn from pixel to pixel
  renderer.shadowMap.enabled = true;
  for (const type of ['PCFShadowMap', 'PCFSoftShadowMap', 'BasicShadowMap', 'VSMShadowMap']) { renderer.shadowMap.type = THREE[type]; await both('shadows ' + type, s => { sky(s); sun(s, true); lamps(s, 3, 1, 3); }, {steps: 3, edge: 300}); } // the edge of a shadow by the last digits of the place
  renderer.shadowMap.type = THREE.PCFShadowMap;
  await both('many lamps with shadows', s => { sky(s); lamps(s, 24, 1, 8); }, {taken: true, steps: 3, edge: 300});
  let lights = [], plain; { seed = 5; const s = world(c => own(c)); sky(s); sun(s, true); lamps(s, 4, 0); plain = draw(s); }
  await both('Bounce', s => { sky(s); sun(s, true); lamps(s, 4, 0); }, {steps: 6, edge: 400, then: async s => { s.traverse(o => { if (o.material?.uniforms) o.userData.bounce = {color: o.material.uniforms.color.value, glow: 0}; }); const b = new Bounce(renderer, s, {workers: 0}); await b.prepare(camera); b.settle(); b.update(camera); lights = [...lights, draw(s)]; }});
  { let n = 0; for (let i = 0; i < lights[0].length; i++) if (Math.abs(lights[0][i] - plain[i]) > 1) n++; tell('and it is seen', n > 5000, `${n} values are not those without it`); }
  renderer.shadowMap.enabled = false;
  { const s = world(c => own(c)); sky(s); lamps(s, 4, 0); renderer.setRenderTarget(target); await renderer.compileAsync(s, camera); const n = renderer.info.programs.length; draw(s); tell('compileAsync made what is drawn', renderer.info.programs.length === n, `${n} -> ${renderer.info.programs.length}`); }
  { const s = world(c => own(c)); sky(s); const a = draw(s); s.traverse(o => { if (o.material) o.material = o.material.clone(); }); const b = draw(s); tell('a clone of the material', a.every((v, i) => v === b[i]), 'the same'); const flat = world(c => { const m = own(c); m.fragmentShader = m.fragmentShader.replace('engineLight(place, normalize(facing))', 'engineLight(place)'); return m; }); sky(flat); sun(flat, false); sun(s, false); const p = draw(flat), q = draw(s), at = 4 * (W * 12 + W / 2); tell('without a normal: a flat floor', [0, 1, 2].every(i => Math.abs(p[at + i] - q[at + i]) < 2) && p[at] > 4, `${p.slice(at, at + 3)} and ${q.slice(at, at + 3)}`); }
  const text = f => `${f}\nvoid main() { gl_FragColor = vec4(engineLight(vec3(0.), vec3(0., 1., 0.)), 1.); }`, vertex = 'void main() { gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.); }';
  refuses('besides lights_pars_begin', 'LIGHT_TWICE', new THREE.ShaderMaterial({lights: true, uniforms: THREE.UniformsUtils.clone(THREE.UniformsLib.lights), vertexShader: vertex, fragmentShader: text('#include <common>\n#include <lights_pars_begin>\n#include <engine_light>')}));
  refuses('in the vertex shader', 'LIGHT_IN_VERTEX_SHADER', new THREE.ShaderMaterial({vertexShader: '#include <engine_light>\n' + vertex}));
  refuses('a RawShaderMaterial', 'LIGHT_RAW_SHADER', new THREE.RawShaderMaterial({vertexShader: 'precision highp float; attribute vec3 position; uniform mat4 projectionMatrix, modelViewMatrix; ' + vertex, fragmentShader: text('precision highp float;\n#include <engine_light>')}));
  return {text: out.join('\n'), bad};
}
