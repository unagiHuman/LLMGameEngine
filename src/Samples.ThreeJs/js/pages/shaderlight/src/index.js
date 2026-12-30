// A ShaderMaterial of the page's own, lit by whatever lights the scene: #include <engine_light> (js/engine/light.js).
// ?check=1: the same scenes with it and with three.js's own materials; the pictures must agree.
import * as THREE from 'three';
import {check} from './check.js';

const query = new URLSearchParams(location.search), renderer = new THREE.WebGLRenderer({canvas: document.getElementById('view'), antialias: true}), say = t => { document.getElementById('out').textContent = t; };
renderer.setSize(innerWidth, innerHeight); renderer.shadowMap.enabled = true;

/** Reef rock: the shape and the colour come from the shader, the light from the scene. */
const rock = color => new THREE.ShaderMaterial({
  uniforms: {color: {value: new THREE.Color(color)}},
  vertexShader: 'varying vec3 place, facing; void main() { vec4 w = modelMatrix * vec4(position, 1.); place = w.xyz; facing = mat3(modelMatrix) * normal; gl_Position = projectionMatrix * viewMatrix * w; }',
  fragmentShader: `
    #include <engine_light>
    uniform vec3 color; varying vec3 place, facing;
    void main() {
      float grain = .75 + .25 * sin(place.x * 9. + sin(place.y * 7.) * 2.) * sin(place.z * 8.); vec3 shine, light = engineLight(place, facing, .45, shine);
      gl_FragColor = vec4(color * grain * light + shine, 1.);
      #include <tonemapping_fragment>
      #include <colorspace_fragment>
    }`,
});
if (query.get('check')) {
  const {text, bad} = await check(renderer); renderer.setAnimationLoop(() => { renderer.setClearColor(bad ? 0x400000 : 0x002010); renderer.clear(); }); say(text); console.log(text); window.CHECKED = bad ? 'FAIL' : 'PASS'; console.log('SHADERLIGHT ' + window.CHECKED);
} else {
  const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(50, innerWidth / innerHeight, .1, 100), lamps = []; scene.add(new THREE.AmbientLight(0x334455, .5));
  const floor = new THREE.Mesh(new THREE.PlaneGeometry(40, 40), rock(0x8a8f88)); floor.rotation.x = -Math.PI / 2; floor.receiveShadow = true; scene.add(floor);
  for (let i = 0; i < 26; i++) { const o = new THREE.Mesh(i % 3 ? new THREE.DodecahedronGeometry(.5 + i % 4 * .2, 1) : new THREE.TorusGeometry(.8, .22, 12, 32), rock([0xb9a184, 0x8d7f78, 0xc9c0a8][i % 3])), a = i * 2.4, r = 1.2 + i * .33; o.position.set(Math.cos(a) * r, .6, Math.sin(a) * r); o.rotation.set(i, i * 2, 0); o.castShadow = o.receiveShadow = true; scene.add(o); }
  for (let i = 0; i < 12; i++) { const l = new THREE.PointLight(new THREE.Color().setHSL(.45 + i % 5 * .12, .8, .6), 14, 7); l.castShadow = i < 6; l.add(new THREE.Mesh(new THREE.SphereGeometry(.07), new THREE.MeshBasicMaterial({color: l.color}))); scene.add(l); lamps.push(l); }
  renderer.setAnimationLoop(t => { t /= 4000; camera.position.set(Math.sin(t * .3) * 12, 6, Math.cos(t * .3) * 12); camera.lookAt(0, .5, 0); lamps.forEach((l, i) => l.position.set(Math.cos(i * 2.1 + t) * (2 + i * .55), 1.2 + Math.sin(t * 2 + i) * .5, Math.sin(i * 2.1 + t) * (2 + i * .55))); renderer.render(scene, camera); });
}
