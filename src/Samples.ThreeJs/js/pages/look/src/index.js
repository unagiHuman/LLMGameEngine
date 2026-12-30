// Last train. Put eng/binary-sdk/examples/js-character/src/hero.glb beside this file.
// ?view=near|mid|far&at=1.25&lens=0&wear=0   L and W toggle each effect. 1/2/3: change camera.
// ?air=1 adds VolumetricLight. ?focus=case|hero|lamp holds the focus. ?move=1: a short dolly shot.
// ?view=detail fills the frame with the leather and fittings. ?f=1.4 opens the lens.
import * as T from 'three';
import {GLTFLoader} from 'three/addons/loaders/GLTFLoader.js';
import {RoomEnvironment} from 'three/addons/environments/RoomEnvironment.js';
import {Lens} from '../js/engine/lens.js';
import {wear} from '../js/engine/wear.js';
import {VolumetricLight} from '../js/engine/volumetric.js';

const q = new URLSearchParams(location.search), fixed = q.has('at');
const renderer = new T.WebGLRenderer({antialias: q.get('aa') !== '0'});
renderer.setSize(innerWidth, innerHeight);
renderer.toneMapping = T.ACESFilmicToneMapping;
renderer.toneMappingExposure = 1.06;
renderer.shadowMap.enabled = true;
renderer.shadowMap.type = T.PCFSoftShadowMap;
document.body.appendChild(renderer.domElement);
const scene = new T.Scene(), camera = new T.PerspectiveCamera(38, innerWidth / innerHeight, .04, 85);
scene.background = new T.Color(0x264258);
scene.fog = new T.FogExp2(0x425a70, .064);
const room = new RoomEnvironment(), generator = new T.PMREMGenerator(renderer);
scene.environment = generator.fromScene(room, .04).texture;
scene.environmentIntensity = .37;
room.dispose(); generator.dispose();
const mat = (name, color, metalness = 0, roughness = .65) => new T.MeshStandardMaterial({name, color, metalness, roughness});
const place = (parent, obj, x, y, z) => { obj.position.set(x, y, z); parent.add(obj); return obj; };
function mesh(parent, g, m, x, y, z) {
  const o = place(parent, new T.Mesh(g, m), x, y, z);
  o.castShadow = o.receiveShadow = true;
  return o;
}
const box = (p, m, x, y, z, w, h, d) => mesh(p, new T.BoxGeometry(w, h, d), m, x, y, z);
const tube = (p, m, x, y, z, r, h, top = r) => mesh(p, new T.CylinderGeometry(top, r, h, 48), m, x, y, z);
const goods = new T.Group(); scene.add(goods);
const brass = mat('brass', 0xf7b85d, .78, .31), steel = mat('steel', 0x738195, .83, .32);
const iron = mat('iron', 0x25323b, .57, .52), pine = mat('pine', 0x995530), oak = mat('oak', 0xc48650);
const paint = mat('painted metal', 0x137878, .19, .35), red = mat('enamel', 0xaf3824, .21, .42);
const ivory = mat('paint', 0xf1d292, .06, .51), leather = mat('leather', 0x7e321c, 0, .46), dark = mat('leather', 0x441d14);
const stone = mat('granite', 0x707077, .04, .9);
const group = (p, x, y, z, a = 0) => { const o = place(p, new T.Group(), x, y, z); o.rotation.y = a; return o; };
function crate(x, y, z, angle) {
  const root = group(goods, x, y, z, angle);
  for (let i = 0; i < 6; i++) box(root, i % 2 ? pine : oak, 0, .071 + .135 * i, 0, .93, .131, .76);
  for (const s of [-1, 1]) {
    for (const d of [-1, 1]) {
      box(root, oak, s * .44, .41, d * .375, .092, .82, .1);
      for (const h of [.08, .74]) tube(root, iron, s * .44, h, d * .438, .012, .012).rotation.x = Math.PI / 2;
    }
    box(root, pine, 0, .41, s * .401, 1.02, .089, .044).rotation.z = .685;
    for (const h of [.049, .771]) box(root, oak, 0, h, s * .405, .96, .094, .052);
  }
  return root;
}
function drum(x, z, m) {
  const o = group(goods, x, 0, z);
  tube(o, m, 0, .54, 0, .385, 1.08);
  tube(o, ivory, 0, .57, 0, .386, .19);
  for (const y of [.024,.31,.82,1.075]) tube(o, y < .1 || y > 1 ? steel : m, 0, y, 0, .403, .037);
  tube(o, m, 0, 1.095, 0, .36, .008);
  tube(o, brass, .225, 1.115, .12, .047, .032);
  return o;
}
crate(-1.13, 0, .52, .23); crate(-2.1, 0, -.02, -.1);
drum(1.05, .28, red); drum(1.8, -.33, paint); drum(-1.96, .99, paint);
const trunk = group(goods, -1, .821, .57, .04);
box(trunk, leather, 0, .156, 0, .81, .29, .44);
box(trunk, leather, 0, .356, 0, .816, .11, .446);
for (const s of [-1, 1]) {
  box(trunk, dark, s * .278, .214, 0, .062, .425, .456);
  box(trunk, brass, s * .278, .286, .238, .077, .083, .016);
  box(trunk, iron, s * .278, .292, .248, .035, .033, .006);
  box(trunk, brass, s * .105, .444, 0, .032, .07, .054);
  for (const y of [.033,.38]) box(trunk, brass, s * .388, y, .213, .055, .057, .047);
}
box(trunk, dark, 0, .474, 0, .232, .038, .046);
const trunkFocus = place(trunk, new T.Object3D(), 0, .25, .224);
const trunk2 = group(goods, 1.76, 1.094, -.33, -.12);
box(trunk2, paint, 0, .13, 0, .62, .25, .38);
box(trunk2, paint, 0, .29, 0, .64, .064, .396);
for (const s of [-1, 1]) box(trunk2, brass, s * .19, .24, .211, .064, .089, .022);
for (let i = 0; i < 7; i++) box(goods, stone, (i - 3) * 1.31, -.11, .1, 1.3, .22, 4.2);
box(scene, stone, 0, -.22, -3, 35, .4, 30);
const windowLight = new T.MeshBasicMaterial({color: new T.Color(.15, .32, .43)});
// The rails, windows, lintels and bays of a long platform.
for (const s of [-1,1]) {
  for (const x of [2.66, 2.83]) box(scene, steel, s * x, .006, -5, .048, .012, 21);
  for (const y of [.25, 2.94, 3.24]) box(scene, iron, s * 4.48, y, -6, .27, .12, 19);
  for (let i = 0; i < 7; i++) {
    const z = -i * 2.6 - 1.8;
    box(scene, iron, s * 3.5, 2, z, .16, 4, .2);
    box(scene, iron, s * 2.7, 3.71, z, 2.3, .12, .15).rotation.z = -.54 * s;
    box(scene, stone, s * 3.5, .38, z, .5, .76, .48);
    box(scene, iron, s * 4.7, 1.67, z, .28, 3.4, 2.62);
    box(scene, paint, s * 4.52, .76, z, .16, .88, 2.38);
    for (const d of [-.76, 0, .76]) {
      for (const y of [1.68, 2.49]) box(scene, windowLight, s * 4.55, y, z + d, .09, .72, .68);
    }
    for (const y of [.8, 2.76, 3.2]) box(scene, brass, s * 3.5, y, z, .223, .065, .26);
  }
  const roof = box(scene, iron, s * 2.4, 4.11, -7, 5.2, .14, 19);
  roof.rotation.z = -.16 * s; roof.castShadow = false;
}
const glow = new T.MeshBasicMaterial({color: new T.Color(16, 7.2, 1.9)});
function lamp(x, y, z, scale) {
  const root = group(scene, x, y, z);
  tube(root, iron, 0, .98, 0, .012, 1.6);
  tube(root, brass, 0, .18, 0, .27, .18, .085);
  mesh(root, new T.SphereGeometry(.097, 20, 12), glow, 0, .081, 0).castShadow = false;
  root.scale.setScalar(scale);
  return root;
}
const farLamp = lamp(-1.72, 1.98, -3.85, 1.2);
for (let i = 0; i < 5; i++) for (const s of [-1,1]) lamp(s * 2.24, 2.47, -1.65 - i * 2.6, 1.05);
for (let i = -17; i <= 17; i++) {
  const y = 1.93 + Math.sin(i * .33) * .28;
  mesh(scene, new T.SphereGeometry(.036, 12, 8), glow, i * .39, y, -6.6).castShadow = false;
}
box(scene, iron, 0, 1.85, -8.4, 12, 3.7, .35);
for (let i = -6; i <= 6; i++) {
  box(scene, steel, i * .97, 1.76, -8.12, .1, 3.5, .26);
  for (const y of [1.25, 2.28]) box(scene, windowLight, i * .97 + .48, y, -8.2, .8, .86, .08);
}
scene.add(new T.HemisphereLight(0xc4e3ff, 0x867163, .67));
const sun = place(scene, new T.DirectionalLight(0xffdaad, 3.12), -4.5, 5, 5.5);
sun.castShadow = true; sun.shadow.mapSize.set(2048,2048);
Object.assign(sun.shadow.camera, {left: -4, right: 4, bottom: -3, top: 3, far: 25});
sun.shadow.normalBias = .006; sun.shadow.bias = -.00018;
place(scene, new T.DirectionalLight(0xaccfff, 2.2), 1, 2, -5);
place(scene, new T.PointLight(0xffa04c, 13, 6), -1.72, 2, -3.85);
place(scene, new T.PointLight(0xffac54, 3, 4), -2.24, 2.45, -1.65);
const file = await new GLTFLoader().loadAsync('hero.glb');
const hero = place(scene, file.scene, .01, .005, -.14);
hero.rotation.y = -.23;
hero.traverse(o => { if (o.isMesh) o.castShadow = o.receiveShadow = true; });
const mixer = new T.AnimationMixer(hero);
mixer.clipAction(T.AnimationClip.findByName(file.animations, 'idle')).play();
let finish, view = q.get('view') ?? 'mid', enabled = q.get('lens') !== '0';
const toggle = () => {
  if (finish) { finish.dispose(); finish = null; }
  else finish = wear(goods, {seed: 111});
};
if (q.get('wear') !== '0') toggle();
const air = q.has('air') ? new VolumetricLight(renderer, {density: .012}) : null;
const lens = new Lens(renderer, {focus: hero, fStop: +(q.get('f') ?? 2), air});
addEventListener('keydown', e => {
  if (e.repeat) return;
  if (e.code === 'KeyW') toggle();
  if (e.code === 'KeyL') enabled = !enabled;
  view = {Digit1:'near', Digit2:'mid', Digit3:'far', Digit4:'detail'}[e.code] ?? view;
  if (fixed) lens.reset();
});
addEventListener('resize', () => {
  renderer.setSize(innerWidth, innerHeight); camera.aspect = innerWidth / innerHeight; camera.updateProjectionMatrix();
});
let frame = 0, previous;
renderer.setAnimationLoop(now => {
  const t = fixed ? +q.get('at') : q.has('move') ? frame / 60 : now * .001, dt = previous == null ? 0 : Math.max(0, t - previous);
  previous = t; mixer.setTime(t);
  const dx = .33 * Math.sin(t * 1.25);
  if (view === 'detail') {
    camera.position.set(-.97 + dx * .25, 1.16, 1.36);
    camera.lookAt(-1, 1.04, .75);
  } else if (view === 'near') {
    camera.position.set(-.27 + dx * .46, 1.43, 1.99);
    camera.lookAt(-.88, .99, .58);
  } else {
    camera.position.set(.43 + dx, 1.53, view === 'far' ? 7.35 : 3.35);
    camera.lookAt(0, 1.13, -.1);
  }
  lens.focus = {case: trunkFocus, hero, lamp: farLamp}[q.get('focus')] ?? (view === 'near' || view === 'detail' ? trunkFocus : hero);
  air?.update(dt);
  if (enabled) lens.render(scene, camera, dt);
  else (air ?? renderer).render(scene, camera);
  if (++frame === 4) {
    console.log('LOOK', view, t, enabled, !!finish, 'focus', lens.distance?.toFixed(6), 'gl', renderer.getContext().getError());
    globalThis.ready = globalThis.__done = true;
  }
});
