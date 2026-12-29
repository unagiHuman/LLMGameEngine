// ?hall=24: a hall with columns, torches on them that all cast shadows, and people who walk through. Plain three.js; ?air=1 adds js/engine/volumetric.js.
//   ?lamps=0: as three.js does it (up to about 12 torches)   ?still=1   ?crowd=2000: that many more things that cast shadows   ?measure=1
import * as THREE from 'three';
export async function hall(renderer, ask) {
  const num = (k, d) => ask.has(k) ? Number(ask.get(k)) : d, N = num('hall', 24), scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(58, renderer.domElement.width / renderer.domElement.height, .1, 120), stone = new THREE.MeshStandardMaterial({color: 0x9a8f80, roughness: .85}), torches = [], people = [];
  const put = (g, m, x, y, z) => { const o = new THREE.Mesh(g, m); o.position.set(x, y, z); o.castShadow = o.receiveShadow = true; scene.add(o); return o; }, rows = Math.ceil(N / 2), long = rows * 5 + 10; scene.background = new THREE.Color(0x020203); scene.add(new THREE.AmbientLight(0x334466, .25)); renderer.shadowMap.enabled = true;
  put(new THREE.BoxGeometry(24, .4, long), stone, 0, -.2, -long / 2 + 8); for (const x of [-9, 9]) put(new THREE.BoxGeometry(.5, 9, long), stone, x, 4.5, -long / 2 + 8);
  for (let i = 0; i < rows; i++) for (const s of [-1, 1]) { const z = 2 - i * 5; put(new THREE.CylinderGeometry(.55, .65, 8, 20), stone, s * 4.6, 4, z); put(new THREE.BoxGeometry(1.8, .4, 1.8), stone, s * 4.6, .2, z); put(new THREE.BoxGeometry(1.7, .5, 1.7), stone, s * 4.6, 7.9, z);
    if (torches.length < N) { const l = new THREE.PointLight(0xff8a3a, 26, 11); l.position.set(s * 7.6, 3.1 , z - 2.5); l.castShadow = true; l.shadow.bias = -.003; l.shadow.normalBias = .03; l.shadow.camera.near = .1; l.add(new THREE.Mesh(new THREE.SphereGeometry(.12, 12, 8), new THREE.MeshBasicMaterial({color: 0xffc070}))); scene.add(l); torches.push(l); } }
  const cloth = [0x7a3b2e, 0x2f4f6a, 0x5b6b38, 0x6a5476].map(color => new THREE.MeshStandardMaterial({color, roughness: .9})), skin = new THREE.MeshStandardMaterial({color: 0xc79a78, roughness: .7});
  for (let i = 0; i < 9; i++) { const p = new THREE.Group(); for (const [g, m, y] of [[new THREE.CylinderGeometry(.2, .42, 1.35, 14), cloth[i % 4], .68], [new THREE.SphereGeometry(.17, 16, 12), skin, 1.55]]) { const o = new THREE.Mesh(g, m); o.position.y = y; o.castShadow = o.receiveShadow = true; p.add(o); } scene.add(p); people.push(p); }
  const small = new THREE.BoxGeometry(.12, .12, .12); for (let i = 0; i < num('crowd', 0); i++) put(small, stone, (i % 40 - 19.5) * .4, .06, 6 - Math.floor(i / 40) * .5);
  if (ask.get('lamps') === '0') scene.userData.lamps = false; let air = null; if (ask.has('air')) { const {VolumetricLight} = await import('../js/engine/volumetric.js'); air = new VolumetricLight(renderer, {density: .03}); }
  camera.position.set(2.2, 2.5, 7); camera.lookAt(-1, 1.7, -8); let frame = 0;
  const draw = t => { if (ask.has('still')) t = 0; people.forEach((p, i) => p.position.set(Math.sin(i * 2.1) * 3, 0, 1 - (i * 3.7 + t * (.9 + i % 3 * .2)) % (rows * 5))); if (!ask.has('still')) torches.forEach((l, i) => { l.intensity = 26 * (.85 + .15 * Math.sin(t * 9 + i * 2) * Math.sin(t * 13 + i)); }); renderer.render(scene, camera); air?.render(scene, camera); };
  renderer.setAnimationLoop(() => {
    draw(frame / 60); if (++frame !== 8) return; const gl = renderer.getContext(), one = new Uint8Array(4), wait = () => gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, one), times = [];
    if (ask.has('measure')) { for (let r = 0; r < 5; r++) { wait(); const from = performance.now(); for (let i = 0; i < 20; i++) draw((frame + r * 20 + i) / 60); const cpu = performance.now() - from; wait(); times.push([(performance.now() - from) / 20, cpu / 20]); } times.sort((a, b) => a[0] - b[0]); console.log(`LIGHTS measure hall ${N}: ${times[2][0].toFixed(2)} ms a picture, script ${times[2][1].toFixed(2)} ms`); }
    import('../js/engine/lamps.js').then(m => { console.log(`LIGHTS hall ${JSON.stringify(m.lampsOf(scene))} glerror ${gl.getError()}`); globalThis.__done = true; });
  });
}
