// eng/verify-js-collect.mjs: from frame 30 on, one thing after the other comes into the picture that was hidden, out of view, in another layer or a far level.
// --collect-scenes must have its shaders after 5 frames. ?r=gl|nodes  ?late=1: at frame 60 something is added that was in no scene before (must be missing)
const Q = new URLSearchParams(location.search), nodes = Q.get('r') === 'nodes', THREE = await (nodes ? import('three/webgpu') : import('three'));
const renderer = nodes ? new THREE.WebGPURenderer() : new THREE.WebGLRenderer(); if (nodes) await renderer.init(); renderer.setSize(innerWidth, innerHeight); renderer.shadowMap.enabled = true; document.body.appendChild(renderer.domElement);
const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(50, innerWidth / innerHeight, .1, 100); camera.position.set(0, 2, 10); scene.add(new THREE.HemisphereLight());
const sun = new THREE.DirectionalLight(); sun.position.set(3, 8, 5); sun.castShadow = true; scene.add(sun); const lamp = new THREE.PointLight(); lamp.visible = false; scene.add(lamp); // off for good
const mesh = (type, more, to = scene) => { const o = new THREE.Mesh(new THREE.SphereGeometry(.7, 12, 8), new THREE[type](more)); o.castShadow = o.receiveShadow = true; to.add(o); return o; };
mesh('MeshBasicMaterial', {color: 0x4080ff}); const hidden = mesh('MeshStandardMaterial', {roughness: .4}); hidden.visible = false; const group = new THREE.Group(); group.visible = false; scene.add(group); mesh('MeshPhysicalMaterial', {clearcoat: 1}, group);
const away = mesh('MeshPhongMaterial'); away.position.z = 60; const layer = mesh('MeshToonMaterial'); layer.layers.set(3); const lod = new THREE.LOD(); scene.add(lod);
for (const [type, at] of [['MeshLambertMaterial', 0], ['MeshNormalMaterial', 40]]) { const o = mesh(type, {}); lod.addLevel(o, at); }
const many = new THREE.InstancedMesh(new THREE.BoxGeometry(), new THREE.MeshLambertMaterial({flatShading: true}), 2); many.visible = false; scene.add(many); let own = 0; hidden.onBeforeRender = () => { own++; };
const state = () => JSON.stringify(scene.children.map(o => [o.visible, o.layers.mask, o.frustumCulled, o.autoUpdate])), before = state(); let frame = 0;
const steps = [() => { hidden.visible = true; }, () => { group.visible = true; }, () => { away.position.z = 0; }, () => { camera.layers.enable(3); }, () => { lod.position.z = -45; }, () => { many.visible = true; }, () => { if (Q.has('late')) mesh('MeshMatcapMaterial'); }];
renderer.setAnimationLoop(() => {
  if (frame === 20) console.log(state() === before ? 'collect scene as before OK' : 'collect scene as before DIFF'); if (frame >= 30 && frame % 5 === 0) steps[frame / 5 - 6]?.(); frame++; renderer.render(scene, camera);
});
