import {school, THREE} from './load.mjs'

export function scenario() {
const {School, ShadeGrid} = school
const VIEW_T0 = {default: 14}, view = 'default'
const TWO_PI = Math.PI * 2;
const big = new School({
  count: 1600, seed: 11, lenMin: 0.52, lenMax: 0.82,
  cruise: 0.62, minSpeed: 0.3, maxSpeed: 1.6,
  rNear: 1.6, rSep: 0.9, maxNb: 9,
  wSep: 1.6, wAli: 1.1, wCoh: 0.35, wHome: 0.9, wHead: 0.35,
  radii: [8.0, 3.6, 6.0], stride: 0.62, amp: 0.075, camRadius: 2.6,
  path: (t, o) => { const a = TWO_PI * t / 105 + 0.6; o.set(4 + 12.5 * Math.cos(a), -7.0 + 0.9 * Math.sin(2 * a + 1), -4 + 8.5 * Math.sin(a)); },
}, VIEW_T0[view] - 6);
const small = new School({
  count: 8400, seed: 23, lenMin: 0.15, lenMax: 0.22,
  cruise: 0.42, minSpeed: 0.18, maxSpeed: 1.3,
  rNear: 0.5, rSep: 0.24, maxNb: 8,
  wSep: 1.5, wAli: 1.4, wCoh: 0.4, wHome: 1.1, wHead: 0.4,
  radii: [3.5, 2.7, 3.3], stride: 0.55, amp: 0.09, camRadius: 1.0, floorClear: 1.3,
  path: (t, o) => { const a = -TWO_PI * t / 95 + 2.4; o.set(-1.5 + 7.5 * Math.cos(a), -9.8 + 0.7 * Math.sin(1.7 * a), 1.0 + 6.0 * Math.sin(a)); },
}, VIEW_T0[view] - 6);
const shadeGrid = new ShadeGrid();
const camera = {position: new THREE.Vector3()}
const bigRep = {x: 0, y: 0, z: 0, r: 6.0, w: 1.5}
let time = VIEW_T0[view]
return i => {
  const dt = i < 0 ? 1 / 30 : 1 / 60
  const t = i < 0 ? VIEW_T0[view] + i * dt : (time += dt)
  const F = new THREE.Vector3().copy(big.centroid).multiplyScalar(0.55).addScaledVector(small.centroid, 0.45);
  camera.position.set(F.x - 8.0 + Math.sin(t * 0.05) * 0.8, -8.4 + Math.sin(t * 0.07) * 0.25, F.z + 7.5);
  bigRep.x = big.centroid.x; bigRep.y = big.centroid.y; bigRep.z = big.centroid.z;
  big.step(dt, t, camera.position, []);
  small.step(dt, t, camera.position, [bigRep]);
  shadeGrid.clear();
  big.deposit(shadeGrid); small.deposit(shadeGrid);
  big.write(shadeGrid, dt); small.write(shadeGrid, dt);
}
}
