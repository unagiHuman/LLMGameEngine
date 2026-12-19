// J15: a plain three.js game written the usual way: one Mesh per object, moved in animate().
// Query: scene=A|B|C|D, n=<objects>. With stats=1 the page measures itself (measure.js) and sets window.frameStats.
//   A  one shared BoxGeometry + MeshStandardMaterial, N meshes spinning on small orbits
//   B  4 geometries x 8 materials mixed over N meshes
//   C  A plus per-object logic: a uniform grid to steer away from near objects, turn at the bounds, now and then a new color
//   D  A grouped 10 per parent Group, the parents turning (updateMatrixWorld through two levels)
import * as THREE from 'three';

const qs = new URLSearchParams(location.search);
const kind = (qs.get('scene') || 'A').toUpperCase();
const N = Number(qs.get('n') || 1000);

const renderer = new THREE.WebGLRenderer({antialias: false, powerPreference: 'high-performance'});
renderer.setPixelRatio(window.devicePixelRatio);
renderer.setSize(innerWidth, innerHeight);
document.body.appendChild(renderer.domElement);

const scene = new THREE.Scene();
scene.background = new THREE.Color(0x101418);
const R = 3 * Math.cbrt(N * 3 / (4 * Math.PI)) + 4;             // about 3 units between objects
const camera = new THREE.PerspectiveCamera(60, innerWidth / innerHeight, 0.5, R * 6);
camera.position.set(0, R * 0.6, R * 2.1);
camera.lookAt(0, 0, 0);

const sun = new THREE.DirectionalLight(0xffffff, 2.5);
sun.position.set(1, 2, 1.5);
scene.add(sun);
scene.add(new THREE.AmbientLight(0xffffff, 0.4));

function randomInBall(r) {
  for (;;) {
    const x = Math.random() * 2 - 1, y = Math.random() * 2 - 1, z = Math.random() * 2 - 1;
    if (x * x + y * y + z * z <= 1) return new THREE.Vector3(x * r, y * r * 0.5, z * r);
  }
}

const box = new THREE.BoxGeometry(1, 1, 1);
const palette = [];
for (let i = 0; i < 8; i++) palette.push(new THREE.MeshStandardMaterial({color: new THREE.Color().setHSL(i / 8, 0.6, 0.55), roughness: 0.5}));

const things = [];   // {mesh, center, radius, speed, phase, spin, vel}
const groups = [];

if (kind === 'B') {
  const geometries = [box, new THREE.SphereGeometry(0.6, 16, 12), new THREE.CylinderGeometry(0.4, 0.4, 1.1, 16), new THREE.TorusGeometry(0.45, 0.16, 10, 20)];
  const materials = [
    ...palette.slice(0, 4),
    new THREE.MeshPhongMaterial({color: 0xd08040, shininess: 40}), new THREE.MeshPhongMaterial({color: 0x40a0d0, shininess: 80}),
    new THREE.MeshLambertMaterial({color: 0x80c060}), new THREE.MeshLambertMaterial({color: 0xc0c0c0}),
  ];
  for (let i = 0; i < N; i++) {
    const mesh = new THREE.Mesh(geometries[Math.floor(Math.random() * 4)], materials[Math.floor(Math.random() * 8)]);
    addThing(mesh, scene);
  }
} else {
  const material = palette[0];
  let parent = scene;
  for (let i = 0; i < N; i++) {
    if (kind === 'D' && i % 10 === 0) {
      parent = new THREE.Group();
      parent.position.copy(randomInBall(R));
      parent.userData.spin = (Math.random() - 0.5) * 1.5;
      scene.add(parent); groups.push(parent);
    }
    const mesh = new THREE.Mesh(box, kind === 'C' ? palette[Math.floor(Math.random() * 8)] : material);
    addThing(mesh, parent);
  }
}

function addThing(mesh, parent) {
  const t = {
    mesh, center: kind === 'D' ? new THREE.Vector3((Math.random() - 0.5) * 6, (Math.random() - 0.5) * 6, (Math.random() - 0.5) * 6) : randomInBall(R),
    radius: 0.5 + Math.random() * 2, speed: 0.3 + Math.random(), phase: Math.random() * Math.PI * 2,
    spin: new THREE.Vector3(Math.random() - 0.5, Math.random() - 0.5, 0).multiplyScalar(3),
    vel: new THREE.Vector3(Math.random() - 0.5, (Math.random() - 0.5) * 0.3, Math.random() - 0.5).multiplyScalar(4),
  };
  mesh.position.copy(t.center);
  mesh.rotation.set(Math.random() * 6, Math.random() * 6, 0);
  parent.add(mesh);
  things.push(t);
}

// C: a uniform grid, rebuilt every frame (cell = 4 units)
const CELL = 4, grid = new Map();
const key = (x, y, z) => ((x & 1023) << 20) | ((y & 1023) << 10) | (z & 1023);
const away = new THREE.Vector3();

function updateC(dt) {
  grid.clear();
  for (const t of things) {
    const p = t.mesh.position, k = key(Math.floor(p.x / CELL), Math.floor(p.y / CELL), Math.floor(p.z / CELL));
    let list = grid.get(k);
    if (!list) grid.set(k, list = []);
    list.push(t);
  }
  for (const t of things) {
    const p = t.mesh.position;
    const cx = Math.floor(p.x / CELL), cy = Math.floor(p.y / CELL), cz = Math.floor(p.z / CELL);
    away.set(0, 0, 0);
    for (let dx = -1; dx <= 1; dx++) for (let dy = -1; dy <= 1; dy++) for (let dz = -1; dz <= 1; dz++) {
      const list = grid.get(key(cx + dx, cy + dy, cz + dz));
      if (!list) continue;
      for (const o of list) {
        if (o === t) continue;
        const d2 = p.distanceToSquared(o.mesh.position);
        if (d2 < 4 && d2 > 1e-6) away.addScaledVector(p.clone().sub(o.mesh.position), 1 / d2);
      }
    }
    t.vel.addScaledVector(away, dt * 6);
    if (t.vel.lengthSq() > 36) t.vel.setLength(6);
    p.addScaledVector(t.vel, dt);
    if (Math.abs(p.x) > R) { t.vel.x = -t.vel.x; p.x = Math.sign(p.x) * R; }
    if (Math.abs(p.y) > R * 0.5) { t.vel.y = -t.vel.y; p.y = Math.sign(p.y) * R * 0.5; }
    if (Math.abs(p.z) > R) { t.vel.z = -t.vel.z; p.z = Math.sign(p.z) * R; }
    t.mesh.rotation.x += t.spin.x * dt;
    t.mesh.rotation.y += t.spin.y * dt;
    if (Math.random() < 0.002) t.mesh.material = palette[Math.floor(Math.random() * 8)];
  }
}

function updateOrbit(time, dt) {
  for (const t of things) {
    const a = time * t.speed + t.phase;
    t.mesh.position.set(t.center.x + Math.cos(a) * t.radius, t.center.y + Math.sin(a * 0.7) * 0.5, t.center.z + Math.sin(a) * t.radius);
    t.mesh.rotation.x += t.spin.x * dt;
    t.mesh.rotation.y += t.spin.y * dt;
  }
  for (const g of groups) g.rotation.y += g.userData.spin * dt;
}

let probe = null;
if (qs.has('stats')) probe = await (await import('./measure.js')).attach({renderer, scene, camera, kind, N});

addEventListener('resize', () => {
  camera.aspect = innerWidth / innerHeight; camera.updateProjectionMatrix();
  renderer.setSize(innerWidth, innerHeight);
});

const clock = new THREE.Clock();
let time = 0;
function animate() {
  probe?.frameStart();
  const dt = Math.min(clock.getDelta(), 0.05);
  time += dt;
  if (kind === 'C') updateC(dt); else updateOrbit(time, dt);
  probe?.logicDone();
  renderer.render(scene, camera);
  probe?.frameEnd();
}
renderer.setAnimationLoop(animate);
window.ready = true;
