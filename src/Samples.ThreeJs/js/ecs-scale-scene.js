// J12: the scene both sides draw (engine page ecs-scale-entry.js and the Chrome page j12-chrome use this same file).
// One InstancedMesh look: a small cone pointing +Z (the boid faces its velocity), MeshStandardMaterial, one directional
// light, no shadow. camera 'full': the whole cube is on screen; 'half': the same camera turned so about half of it is off.
export function makeScene(THREE, {side, camera: which, width, height}) {
  const scene = new THREE.Scene();
  scene.background = new THREE.Color(0x101820);
  const light = new THREE.DirectionalLight(0xffffff, 3.0);
  light.position.set(0.6, 1.0, 0.8);
  scene.add(light);
  const geometry = new THREE.ConeGeometry(0.12, 0.4, 6);
  geometry.rotateX(Math.PI / 2); // tip +Y -> +Z
  const material = new THREE.MeshStandardMaterial({color: 0x9fd4ff, roughness: 0.5, metalness: 0.0});
  const camera = new THREE.PerspectiveCamera(50, width / height, 0.1, side * 6);
  camera.position.set(0, side * 0.4, side * 1.9);
  if (which === 'half') camera.lookAt(side * 1.55, 0, 0);
  else camera.lookAt(0, 0, 0);
  return {scene, camera, geometry, material};
}

// Share of boids whose centre is inside the view (every 7th boid), from column-major matrices.
export function visibleFraction(THREE, camera, arrays) {
  const v = new THREE.Vector3();
  let seen = 0, inside = 0;
  for (const {matrices, count} of arrays)
    for (let r = 0; r < count; r += 7) {
      v.set(matrices[r * 16 + 12], matrices[r * 16 + 13], matrices[r * 16 + 14]).project(camera);
      seen++;
      if (v.x >= -1 && v.x <= 1 && v.y >= -1 && v.y <= 1 && v.z >= -1 && v.z <= 1) inside++;
    }
  return {sampled: seen, inside, fraction: seen ? inside / seen : 0};
}
