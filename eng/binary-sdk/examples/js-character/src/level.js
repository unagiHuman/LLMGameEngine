// The test level, which never moves: slopes of 30 and 60 degrees, steps of 0.2 and 0.5 m, stairs, a narrow passage, a corner, a gap to jump.
import * as THREE from 'three';

export function makeLevel() {
  const level = new THREE.Group();
  const grey = new THREE.MeshStandardMaterial({color: 0x9aa39a, roughness: 0.95}), blue = new THREE.MeshStandardMaterial({color: 0x5f8297, roughness: 0.9});
  const sand = new THREE.MeshStandardMaterial({color: 0xc7a468, roughness: 0.9}), red = new THREE.MeshStandardMaterial({color: 0xb45a48, roughness: 0.9});
  // A box from its low corner (x, y, z) with its size.
  const box = (x, y, z, w, h, d, material) => {
    const mesh = new THREE.Mesh(new THREE.BoxGeometry(w, h, d), material);
    mesh.position.set(x + w / 2, y + h / 2, z + d / 2);
    mesh.castShadow = mesh.receiveShadow = true;
    level.add(mesh);
  };
  // A wedge that rises towards -z from (x, 0, z), with a flat top behind it.
  const ramp = (x, z, width, height, degrees, material) => {
    const run = height / Math.tan(degrees * Math.PI / 180);
    const side = new THREE.Shape([new THREE.Vector2(0, 0), new THREE.Vector2(run + 2, 0), new THREE.Vector2(run + 2, height), new THREE.Vector2(run, height)]);
    const mesh = new THREE.Mesh(new THREE.ExtrudeGeometry(side, {depth: width, bevelEnabled: false}), material);
    mesh.rotation.y = Math.PI / 2; mesh.position.set(x, 0, z);
    mesh.castShadow = mesh.receiveShadow = true;
    level.add(mesh);
  };
  box(-20, -1, -14, 40, 1, 24, grey);
  ramp(-12, -2, 3, 2, 30, sand);
  ramp(-8, -2, 3, 2, 60, red);
  box(-4, 0, -4, 2, 0.2, 2, sand);
  box(-1.5, 0, -4, 2, 0.5, 2, red);
  for (let i = 0; i < 10; i++) box(2, 0, -2 - 0.3 * (i + 1), 2, 0.2 * (i + 1), 0.3, blue);
  box(2, 0, -8, 2, 2, 3, blue);
  // The way over the gap (2 m wide) from the stairs.
  box(6, 0, -8, 3, 2, 3, blue);
  // Walls: a passage 0.9 m wide, and a corner.
  box(10, 0, -4, 0.3, 2.4, 6, grey); box(11.2, 0, -4, 0.3, 2.4, 6, grey);
  box(14, 0, -4, 4, 2.4, 0.3, grey); box(17.7, 0, -4, 0.3, 2.4, 6, grey);
  level.updateMatrixWorld(true);
  return level;
}

// What moves: a lift to the top of the stairs, a platform that goes on from there, a turntable, and a door in the passage.
// move(time, people) puts them where they are at that time.
export function makeMovers() {
  const yellow = new THREE.MeshStandardMaterial({color: 0xd8b23c, roughness: 0.7}), group = new THREE.Group();
  const add = (geometry, x, y, z) => {
    const mesh = new THREE.Mesh(geometry, yellow);
    mesh.position.set(x, y, z); mesh.castShadow = mesh.receiveShadow = true;
    group.add(mesh); return mesh;
  };
  const lift = add(new THREE.BoxGeometry(2.4, 0.2, 2.4), 0.7, 0.1, -6.5);
  const shuttle = add(new THREE.BoxGeometry(2.4, 0.2, 2.4), 10.3, 1.9, -6.5);
  const table = add(new THREE.CylinderGeometry(2, 2, 0.12, 32), -6, 0.06, 4);
  const door = add(new THREE.BoxGeometry(0.88, 2.2, 0.15), 10.75, 1.1, -1);
  // There and back in `period` seconds, with a rest at both ends: 0..1.
  const shuttling = (time, period) => THREE.MathUtils.smootherstep(Math.abs((time / period) % 1 * 2 - 1), 0.2, 0.8);
  let open = 0, last = 0;
  const move = (time, people) => {
    lift.position.y = 0.1 + 1.8 * (1 - shuttling(time - 1.5, 8));
    shuttle.position.x = 10.3 + 6 * (1 - shuttling(time + 2.5, 9));
    table.rotation.y = time * 0.8;
    const near = people.some(({feet}) => Math.hypot(feet.x - door.position.x, feet.z - door.position.z) < 2.2);
    open = THREE.MathUtils.clamp(open + (near ? 1 : -1) * (time - last) * 2.5, 0, 1); last = time;
    door.position.y = 1.1 + 2.1 * open;
  };
  return {group, meshes: [lift, shuttle, table, door], move};
}
