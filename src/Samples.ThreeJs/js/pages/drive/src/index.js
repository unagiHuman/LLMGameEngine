// A car on hills, in plain cannon-es: CANNON.RaycastVehicle on a Heightfield, tables and chairs of several shapes (Body.addShape with
// offsets), a sign that hangs by a ConeTwistConstraint, a wagon of bodies (CANNON.RigidVehicle).
// ?auto=1: it drives round by itself; ?from=N: N steps before the first picture; ?check=1: the checks of check.js instead.
import * as THREE from 'three';
import * as CANNON from 'cannon-es';

const query = new URLSearchParams(location.search), auto = query.has('auto'); if (query.has('check')) await import('./check.js');
const renderer = new THREE.WebGLRenderer({antialias: true}); renderer.setPixelRatio(devicePixelRatio); renderer.setSize(innerWidth, innerHeight);
renderer.shadowMap.enabled = true; renderer.toneMapping = THREE.ACESFilmicToneMapping; document.body.appendChild(renderer.domElement);
const scene = new THREE.Scene(); scene.background = new THREE.Color(0xa9c8dc); scene.fog = new THREE.Fog(0xa9c8dc, 60, 170);
const camera = new THREE.PerspectiveCamera(50, innerWidth / innerHeight, .1, 400);
addEventListener('resize', () => { camera.aspect = innerWidth / innerHeight; camera.updateProjectionMatrix(); renderer.setSize(innerWidth, innerHeight); });
scene.add(new THREE.HemisphereLight(0xdcecf8, 0x7b7a52, 1.6));
const sun = new THREE.DirectionalLight(0xffeccb, 3.2); sun.castShadow = true; sun.shadow.mapSize.set(2048, 2048); Object.assign(sun.shadow.camera, {left: -28, right: 28, top: 28, bottom: -28, far: 120}); sun.shadow.normalBias = .05; scene.add(sun, sun.target);

const world = new CANNON.World({gravity: new CANNON.Vec3(0, -9.82, 0), allowSleep: true}); world.defaultContactMaterial.friction = .5;
const V = (x, y, z) => new CANNON.Vec3(x, y, z), paint = (color, roughness = .8, metalness = 0) => new THREE.MeshStandardMaterial({color, roughness, metalness});
let seed = 5; const random = () => (seed = (seed * 16807) % 2147483647) / 2147483647;

// The hills: flat along the track, higher away from it.
const SIDE = 121, CELL = 1.25, HALF = (SIDE - 1) * CELL / 2, RADIUS = 34;
const track = (x, z) => Math.abs(Math.hypot(x, z * 1.35) - RADIUS - 5 * Math.sin(Math.atan2(z, x) * 3));
const height = (x, z) => { const off = Math.min(1, Math.max(0, (track(x, z) - 4) / 14)); return .9 * Math.sin(x / 11) * Math.cos(z / 13) + off * off * (2.6 + 2.4 * Math.sin(x / 9 + 1) * Math.sin(z / 8)) + .05 * Math.sin(x * 1.3) * Math.sin(z * 1.1); };
const heights = Array.from({length: SIDE}, (_, i) => Array.from({length: SIDE}, (_, j) => height(i * CELL - HALF, HALF - j * CELL)));
const land = new CANNON.Body({mass: 0, shape: new CANNON.Heightfield(heights, {elementSize: CELL}), position: V(-HALF, 0, HALF)}); land.quaternion.setFromEuler(-Math.PI / 2, 0, 0); world.addBody(land);
{
  const g = new THREE.PlaneGeometry(2 * HALF, 2 * HALF, SIDE - 1, SIDE - 1).rotateX(-Math.PI / 2), p = g.attributes.position, c = new Float32Array(p.count * 3), grass = new THREE.Color(0x7d9a4b), dry = new THREE.Color(0xa7a35c), dirt = new THREE.Color(0xa98a62), k = new THREE.Color();
  for (let i = 0; i < p.count; i++) { const x = p.getX(i), z = p.getZ(i), d = track(x, z); p.setY(i, height(x, z)); k.copy(grass).lerp(dry, .5 + .5 * Math.sin(x * .31 + 2 * Math.sin(z * .23))).lerp(dirt, 1 - Math.min(1, Math.max(0, (d - 2.2) / 1.6))); k.offsetHSL(0, 0, (random() - .5) * .03); k.toArray(c, i * 3); }
  g.setAttribute('color', new THREE.BufferAttribute(c, 3)); g.computeVertexNormals(); const m = new THREE.Mesh(g, new THREE.MeshStandardMaterial({vertexColors: true, roughness: .95})); m.receiveShadow = true; scene.add(m);
}
const at = (a, side = 0) => { const l = (RADIUS + 5 * Math.sin(3 * a) + side) / Math.hypot(Math.cos(a), Math.sin(a) * 1.35); return [Math.cos(a) * l, Math.sin(a) * l]; }; // a point of the track

// Trees: only drawn, except their trunks.
{
  const spots = []; while (spots.length < 170) { const x = (random() * 2 - 1) * (HALF - 3), z = (random() * 2 - 1) * (HALF - 3); if (track(x, z) > 7) spots.push([x, z, .8 + random() * .7]); }
  const trunk = new THREE.InstancedMesh(new THREE.CylinderGeometry(.16, .24, 2, 8).translate(0, 1, 0), paint(0x6d4c33), spots.length), crown = new THREE.InstancedMesh(new THREE.IcosahedronGeometry(1.5, 2).scale(1, 1.25, 1).translate(0, 3.2, 0), paint(0x55793a, .95), spots.length), m = new THREE.Matrix4(), tint = new THREE.Color();
  spots.forEach(([x, z, s], i) => { const y = height(x, z) - .1; m.makeRotationY(i).scale(new THREE.Vector3(s, s, s)).setPosition(x, y, z); trunk.setMatrixAt(i, m); crown.setMatrixAt(i, m); crown.setColorAt(i, tint.setHSL(.22 + random() * .07, .35, .36 + random() * .12)); world.addBody(new CANNON.Body({mass: 0, shape: new CANNON.Cylinder(.24 * s, .24 * s, 2, 8), position: V(x, y + 1, z)})); });
  for (const t of [trunk, crown]) { t.castShadow = t.receiveShadow = true; scene.add(t); }
}

// Bodies with a picture. A body of several shapes gets one mesh per shape, at the shape's own offset.
const shown = [];
function thing(body, material, colors = []) {
  const g = new THREE.Group();
  body.shapes.forEach((s, i) => {
    const geometry = s instanceof CANNON.Sphere ? new THREE.SphereGeometry(s.radius, 24, 16) : s instanceof CANNON.Cylinder ? new THREE.CylinderGeometry(s.radiusTop, s.radiusBottom, s.height, s.numSegments) : new THREE.BoxGeometry(2 * s.halfExtents.x, 2 * s.halfExtents.y, 2 * s.halfExtents.z);
    const m = new THREE.Mesh(geometry, colors[i] ?? material); m.position.copy(body.shapeOffsets[i]); m.quaternion.copy(body.shapeOrientations[i]); m.castShadow = m.receiveShadow = true; g.add(m);
  });
  scene.add(g); world.addBody(body); shown.push([body, g]); return g;
}
const box = (x, y, z) => new CANNON.Box(V(x, y, z)), wood = paint(0x9a6b41), pale = paint(0xc9a877);
function table(x, z) { const b = new CANNON.Body({mass: 14, position: V(x, height(x, z) + .5, z)}); b.addShape(box(.8, .04, .5), V(0, .36, 0)); for (const i of [-.7, .7]) for (const j of [-.4, .4]) b.addShape(box(.04, .36, .04), V(i, -.04, j)); thing(b, wood); }
function chair(x, z, turn) { const b = new CANNON.Body({mass: 5, position: V(x, height(x, z) + .4, z)}); b.quaternion.setFromEuler(0, turn, 0); b.addShape(box(.24, .03, .24), V(0, .08, 0)); b.addShape(box(.24, .26, .03), V(0, .37, -.21)); for (const i of [-.2, .2]) for (const j of [-.2, .2]) b.addShape(box(.025, .2, .025), V(i, -.15, j)); thing(b, pale); }
for (const a of [.55, 2.5, 4.4]) { const [x, z] = at(a, 4); table(x, z); chair(x + 1.2, z, -1.5); chair(x - 1.2, z + .1, 1.6); chair(x + .3, z - 1.1, .1); }
for (const a of [1.5, 3.4]) { const [x, z] = at(a); for (let r = 0; r < 3; r++) for (let i = 0; i < 4 - r; i++) thing(new CANNON.Body({mass: 4, shape: box(.35, .35, .35), position: V(x + (i - (3 - r) / 2) * .74, height(x, z) + .4 + r * .72, z)}), paint(0xb78a4e)); }

// A sign on a post: it swings, but never farther than its joint lets it.
for (const a of [.2, 5.3]) {
  const [x, z] = at(a, 5), y = height(x, z), post = new CANNON.Body({mass: 0, position: V(x, y, z)}); post.addShape(box(.09, 1.7, .09), V(0, 1.7, 0)); post.addShape(box(.9, .07, .07), V(-.8, 3.3, 0)); thing(post, wood);
  const sign = new CANNON.Body({mass: 3, shape: box(.6, .32, .04), position: V(x - 1, y + 2.75, z), linearDamping: .2, angularDamping: .2}); thing(sign, paint(0xd9c48e)); sign.angularVelocity.set(2, 0, 0);
  world.addConstraint(new CANNON.ConeTwistConstraint(post, sign, {pivotA: V(-1, 3.2, 0), pivotB: V(0, .45, 0), axisA: V(0, 1, 0), axisB: V(0, 1, 0), angle: .5, twistAngle: .2}));
}

// The car. Forward is -x, as in the cannon-es example.
const START = 0, [sx, sz] = at(START), chassis = new CANNON.Body({mass: 180, position: V(sx, height(sx, sz) + 1.2, sz), angularDamping: .3}); { const [x, z] = at(START + .1); chassis.quaternion.setFromEuler(0, Math.atan2(z - sz, sx - x), 0); }
chassis.addShape(box(1.9, .28, .85)); chassis.addShape(box(.95, .26, .72), V(.25, .53, 0));
const red = paint(0xc23b2a, .35, .25), glass = paint(0x25303a, .15, .4), car = thing(chassis, red, [red, glass]);
{ const add = (w, h, d, x, y, z, m) => { const b = new THREE.Mesh(new THREE.BoxGeometry(w, h, d), m); b.position.set(x, y, z); b.castShadow = true; car.add(b); }, lamp = new THREE.MeshStandardMaterial({color: 0xfff3d0, emissive: 0xffe6a8, emissiveIntensity: .8}), tail = new THREE.MeshStandardMaterial({color: 0x7a1010, emissive: 0xc01818, emissiveIntensity: .5});
  add(1.9, .05, 1.46, .25, .81, 0, red); add(.12, .16, 1.7, -1.94, -.14, 0, paint(0x2a2c2f)); add(.12, .16, 1.7, 1.94, -.14, 0, paint(0x2a2c2f)); for (const z of [-.6, .6]) { add(.04, .16, .3, -1.91, .08, z, lamp); add(.04, .14, .3, 1.91, .1, z, tail); } }
const vehicle = new CANNON.RaycastVehicle({chassisBody: chassis});
const wheel = {radius: .42, directionLocal: V(0, -1, 0), axleLocal: V(0, 0, 1), suspensionStiffness: 38, suspensionRestLength: .34, maxSuspensionTravel: .3, dampingRelaxation: 2.6, dampingCompression: 4.4, frictionSlip: 1.7, rollInfluence: .05, useCustomSlidingRotationalSpeed: true, customSlidingRotationalSpeed: -30};
for (const [x, z] of [[-1.2, .84], [-1.2, -.84], [1.25, .84], [1.25, -.84]]) vehicle.addWheel({...wheel, chassisConnectionPointLocal: V(x, -.05, z)});
vehicle.addToWorld(world);
const tyre = new THREE.CylinderGeometry(.42, .42, .3, 28).rotateX(Math.PI / 2), rim = new THREE.CylinderGeometry(.24, .24, .32, 6).rotateX(Math.PI / 2), black = paint(0x1b1c1e, .9), silver = paint(0xc9ced4, .35, .7);
const wheels = vehicle.wheelInfos.map(() => { const g = new THREE.Group(); g.add(new THREE.Mesh(tyre, black), new THREE.Mesh(rim, silver)); g.traverse(m => { m.castShadow = true; }); scene.add(g); return g; });

// The wagon: every part is a body, its wheels turn on hinges.
const [wx, wz] = at(.32, -5), bed = new CANNON.Body({mass: 40, position: V(wx, height(wx, wz) + 1, wz)}), wagon = new CANNON.RigidVehicle({chassisBody: bed}); bed.quaternion.setFromEuler(0, -1.9, 0);
bed.addShape(box(1.1, .06, .6)); for (const z of [-.6, .6]) bed.addShape(box(1.1, .16, .04), V(0, .2, z)); const lie = new CANNON.Quaternion(); lie.setFromEuler(Math.PI / 2, 0, 0);
for (const [x, z] of [[-.8, .78], [-.8, -.78], [.8, .78], [.8, -.78]]) { const b = new CANNON.Body({mass: 4, angularDamping: .3}); b.addShape(new CANNON.Cylinder(.34, .34, .12, 20), V(0, 0, 0), lie); wagon.addWheel({body: b, position: V(x, -.12, z), axis: V(0, 0, 1)}); }
thing(bed, wood); for (const b of wagon.wheelBodies) thing(b, paint(0x5b4028)); wagon.addToWorld(world);

const keys = new Set(), held = (...codes) => codes.some(c => keys.has(c)) ? 1 : 0; addEventListener('keydown', e => { keys.add(e.code); if (e.code === 'KeyR') { chassis.position.y += 1.5; chassis.quaternion.setFromEuler(0, 2 * Math.atan2(chassis.quaternion.y, chassis.quaternion.w), 0); chassis.angularVelocity.setZero(); } }); addEventListener('keyup', e => keys.delete(e.code));
let steer = 0, ticks = 0; const nose = new CANNON.Vec3();
function drive() {
  let go = held('KeyW', 'ArrowUp') - held('KeyS', 'ArrowDown'), turn = held('KeyA', 'ArrowLeft') - held('KeyD', 'ArrowRight'), stop = held('Space'); const speed = -vehicle.currentVehicleSpeedKmHour / 3.6;
  if (auto) { const p = chassis.position, here = Math.atan2(p.z, p.x), [x, z] = at(here + .22); chassis.vectorToWorldFrame(V(-1, 0, 0), nose); turn = Math.max(-1, Math.min(1, 2.2 * Math.atan2(nose.z * (x - p.x) - nose.x * (z - p.z), nose.x * (x - p.x) + nose.z * (z - p.z)))); go = speed < 11 ? 1 : 0; }
  steer += (turn * .5 / (1 + Math.max(0, speed) / 16) - steer) * .15; for (const i of [0, 1]) vehicle.setSteeringValue(steer, i);
  for (const i of [2, 3]) vehicle.applyEngineForce(-go * 620, i); for (let i = 0; i < 4; i++) vehicle.setBrake(stop ? 12 : go === 0 ? .5 : 0, i);
}
const STEP = 1 / 60, eye = new THREE.Vector3(), look = new THREE.Vector3(), kmh = document.getElementById('kmh');
function tick() { ticks++; drive(); world.step(STEP); follow(ticks < 3 ? 1 : .07); }
function follow(k) { const c = car.position.copy(chassis.position), q = car.quaternion.copy(chassis.quaternion), back = new THREE.Vector3(1, 0, 0).applyQuaternion(q).setY(0).normalize(); look.copy(c).add(new THREE.Vector3(0, .8, 0)).addScaledVector(back, -2); eye.lerp(back.multiplyScalar(8.5).add(c).add(new THREE.Vector3(0, 3.4, 0)), k); eye.y = Math.max(eye.y, height(eye.x, eye.z) + 1); }
for (let i = 0; i < Number(query.get('from') ?? 0); i++) tick();
let last = -1, rest = 0;
renderer.setAnimationLoop(now => {
  rest += last < 0 ? STEP : Math.min(.1, (now - last) / 1000); last = now; while (rest >= STEP - 1e-6) { tick(); rest -= STEP; }
  for (const [b, g] of shown) { g.position.copy(b.position); g.quaternion.copy(b.quaternion); }
  vehicle.wheelInfos.forEach((_, i) => { vehicle.updateWheelTransform(i); const t = vehicle.wheelInfos[i].worldTransform; wheels[i].position.copy(t.position); wheels[i].quaternion.copy(t.quaternion); });
  camera.position.copy(eye); camera.lookAt(look); sun.target.position.copy(car.position); sun.position.copy(car.position).add(new THREE.Vector3(-24, 34, 18));
  kmh.textContent = Math.abs(vehicle.currentVehicleSpeedKmHour).toFixed(0); renderer.render(scene, camera);
});
globalThis.drive = {world, vehicle, chassis, wagon};
