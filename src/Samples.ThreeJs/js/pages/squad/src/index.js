// A patrol of six in a ruined fort. brains.squad of js/engine/brain.js makes them one: they march in a wedge, one behind the other through
// the gates, tell each other whom they see, stand around the player and go in two at a time; the two with bows stay farther off.
// ?auto=1: the player fights by itself; ?from=N: N steps of it before the first picture; ?alone=1: the same six without a squad.
import * as THREE from 'three';
import {NavMesh, Crowd} from '../js/engine/navigation.js';
import {Brains} from '../js/engine/brain.js';

const query = new URLSearchParams(location.search), auto = query.has('auto');
const renderer = new THREE.WebGLRenderer({antialias: true}); renderer.setPixelRatio(devicePixelRatio); renderer.setSize(innerWidth, innerHeight); renderer.shadowMap.enabled = true; renderer.toneMapping = THREE.ACESFilmicToneMapping; document.body.appendChild(renderer.domElement);
const scene = new THREE.Scene(); scene.background = new THREE.Color(0xb8c6cf); const camera = new THREE.PerspectiveCamera(42, innerWidth / innerHeight, .5, 200);
addEventListener('resize', () => { camera.aspect = innerWidth / innerHeight; camera.updateProjectionMatrix(); renderer.setSize(innerWidth, innerHeight); });
scene.add(new THREE.HemisphereLight(0xdfeaf5, 0x86765c, 1.5)); const sun = new THREE.DirectionalLight(0xfff0d8, 3); sun.position.set(-16, 28, 12); sun.castShadow = true; sun.shadow.mapSize.set(2048, 2048); Object.assign(sun.shadow.camera, {left: -26, right: 26, top: 24, bottom: -24, near: 1, far: 80}); sun.shadow.normalBias = .04; scene.add(sun);
const V = (x, z) => new THREE.Vector3(x, 0, z), paint = color => new THREE.MeshStandardMaterial({color, roughness: .88});

// The fort: a wall across it with two gates, pillars, crates.
const level = new THREE.Group(), stone = paint(0xa39c8c), wood = paint(0x8d6440); scene.add(level);
const box = (material, x, z, w, d, h) => { const m = new THREE.Mesh(new THREE.BoxGeometry(w, h, d), material); m.position.set(x, h / 2, z); m.castShadow = m.receiveShadow = true; m.userData.navigation = 'block'; level.add(m); };
const ground = new THREE.Mesh(new THREE.PlaneGeometry(40, 32).rotateX(-Math.PI / 2), paint(0xb5a684)); ground.receiveShadow = true; level.add(ground);
for (const [x, z, w, d] of [[0, -16, 40.6, .6], [0, 16, 40.6, .6], [-20, 0, .6, 32], [20, 0, .6, 32], [-16.5, 0, 7, .8], [0, 0, 22, .8], [16.5, 0, 7, .8]]) box(stone, x, z, w, d, 2.2);
for (const [x, z] of [[-6, -10], [6, -10], [-6, 9], [6, 9]]) box(stone, x, z, 1.1, 1.1, 3); for (const [x, z] of [[-17.5, -13.5], [-15.9, -13.8], [17.6, 13.6], [0, -14.6], [17.4, -5]]) box(wood, x, z, 1.3, 1.3, 1.1);
const nav = new NavMesh(level, {radius: .35, height: 1.8}), crowd = new Crowd(nav), brains = new Brains(level, crowd, {seed: 7});

const skin = paint(0xe0b08c), steel = new THREE.MeshStandardMaterial({color: 0xdde4ea, roughness: .35, metalness: .6});
function person(coat, bow) {
  const g = new THREE.Group(), body = new THREE.Mesh(new THREE.CapsuleGeometry(.28, .8, 6, 16), coat), head = new THREE.Mesh(new THREE.SphereGeometry(.19, 20, 14), skin), helm = new THREE.Mesh(new THREE.SphereGeometry(.215, 20, 8, 0, 2 * Math.PI, 0, 1.4), coat), arm = new THREE.Group();
  const sleeve = new THREE.Mesh(new THREE.CapsuleGeometry(.08, .5, 4, 8).translate(0, -.25, 0), coat), tool = bow ? new THREE.Mesh(new THREE.TorusGeometry(.42, .03, 8, 24, 2.4).rotateZ(-1.2).rotateY(-Math.PI / 2), wood) : new THREE.Mesh(new THREE.BoxGeometry(.05, .9, .09).translate(0, .4, 0).rotateX(Math.PI / 2), steel);
  body.position.y = .72; head.position.y = 1.52; helm.position.y = 1.54; arm.position.set(-.36, 1.12, 0); tool.position.set(0, -.55, bow ? 0 : .05); arm.add(sleeve, tool); g.add(body, head, helm, arm); g.traverse(o => { o.castShadow = o.isMesh; }); scene.add(g); return Object.assign(g, {arm, coat});
}
const START = V(-12, 11), player = person(paint(0x2f7fd0)), hero = brains.watch(player), body = crowd.add(START, {body: true}); let life = 1, blow = 0, down = 0, rounds = 0; player.position.copy(START);

const ring = new THREE.InstancedMesh(new THREE.RingGeometry(.42, .52, 32).rotateX(-Math.PI / 2), new THREE.MeshBasicMaterial({color: 0xff4a30}), 6); ring.frustumCulled = false; scene.add(ring); // under those whose turn it is
const ROUND = [V(12, 9), V(-12, 9), V(-12, -9), V(12, -9)]; let foes = [], pack = null; const arrows = [], shaft = new THREE.CylinderGeometry(.02, .02, .7, 6).rotateX(Math.PI / 2);
function muster() { // six of them, two with bows
  for (const f of foes) { brains.remove(f.brain); crowd.remove(f.brain.agent); scene.remove(f.model); }
  foes = Array.from({length: 6}, (_, i) => {
    const bow = i > 3, model = person(paint(i === 0 ? 0x7a2430 : bow ? 0x6b5a2e : 0xa8443c), bow), brain = brains.add(crowd.add(V(11 + i % 3, -6 - Math.floor(i / 3)), {speed: 3.8}), {attack: bow ? 8 : 1.5, before: bow ? .6 : .35, sight: 13, flee: b => !query.has('alone') && b.squad?.members.length === 1});
    const f = {model, brain, life: 3, hurt: 0}; brain.onAttack = () => { if (bow) { const a = new THREE.Mesh(shaft, wood); a.position.copy(brain.position).setY(1.15); a.lookAt(player.position.x, 1, player.position.z); scene.add(a); arrows.push({a, left: 1.2}); } else hurt(.06); }; return f;
  });
  pack = query.has('alone') ? null : brains.squad(foes.map(f => f.brain), {formation: 'wedge', patrol: ROUND}); if (!pack) for (const f of foes) f.brain.patrol = ROUND;
}
const goal = document.getElementById('goal'), bar = document.getElementById('bar'), show = () => { goal.textContent = `見回り隊 残り ${foes.length} 人`; };
function hurt(n) { life -= n; if (life <= 0) { life = 1; rounds++; player.position.copy(START); muster(); show(); } }
function strike() { // the sword reaches those in front
  blow = .45; for (const f of [...foes]) {
    const x = f.brain.position.x - player.position.x, z = f.brain.position.z - player.position.z, d = Math.hypot(x, z); if (d > 1.9 || (x * Math.sin(player.rotation.y) + z * Math.cos(player.rotation.y)) < .3 * d) continue; f.hurt = .25; if (--f.life > 0) continue;
    brains.remove(f.brain); crowd.remove(f.brain.agent); scene.remove(f.model); foes.splice(foes.indexOf(f), 1); show(); // the squad goes on without it
  }
}
muster(); show();

const keys = new Set(), aim = new THREE.Vector3(), held = (...codes) => codes.some(c => keys.has(c)) ? 1 : 0; addEventListener('keydown', e => { keys.add(e.code); if (e.code === 'Space' && blow <= 0) strike(); }); addEventListener('keyup', e => keys.delete(e.code)); addEventListener('blur', () => keys.clear());
function wish() {
  if (!auto) { aim.set(held('KeyD', 'ArrowRight') - held('KeyA', 'ArrowLeft'), 0, held('KeyS', 'ArrowDown') - held('KeyW', 'ArrowUp')); if (aim.lengthSq() > 1) aim.normalize(); return aim.multiplyScalar(held('ShiftLeft', 'ShiftRight') ? 4.4 : 2.8); }
  // By itself: waits until they come, faces the nearest one, strikes about each second, circles slowly.
  let near = null, least = 3.2; for (const f of foes) { const d = f.brain.position.distanceTo(player.position); if (d < least) { least = d; near = f; } } if (near) { player.rotation.y = Math.atan2(near.brain.position.x - player.position.x, near.brain.position.z - player.position.z); if (least < 1.8 && blow < -.6) strike(); }
  return aim.set(Math.sin(ticks / 200), 0, Math.cos(ticks / 200)).multiplyScalar(foes.some(f => f.brain.sure) ? .7 : 0);
}
const STEP = 1 / 60; let ticks = 0, spent = 0, most = 0;
function tick() {
  ticks++; const w = wish(), speed = w.length(); if (speed > 0) { nav.slide(player.position, w.x * STEP, w.z * STEP); if (!auto) player.rotation.y = Math.atan2(w.x, w.z); } blow -= STEP; hero.noise = speed > 4 ? 7 : 0; body.position.copy(player.position);
  brains.update(STEP); crowd.update(STEP); spent += brains.stats.ms; if (pack) most = Math.max(most, pack.attacking.length);
  for (let i = arrows.length - 1; i >= 0; i--) { const {a} = arrows[i]; a.translateZ(14 * STEP); if (Math.hypot(a.position.x - player.position.x, a.position.z - player.position.z) < .35) { arrows[i].left = 0; hurt(.03); } if ((arrows[i].left -= STEP) <= 0) { scene.remove(a); arrows.splice(i, 1); } }
}
for (let i = Number(query.get('from')) || 0; i > 0; i--) tick();
let last = null, left = 0, frames = 0; const look = player.position.clone(), place = new THREE.Matrix4(), side = THREE.MathUtils.clamp;
renderer.setAnimationLoop(now => {
  left += last === null ? STEP : Math.min(.1, (now - last) / 1000); last = now; frames++; while (left > STEP - 1e-6) { left -= STEP; tick(); }
  player.arm.rotation.x = blow > 0 ? -2.4 * Math.sin(blow / .45 * Math.PI) : 0; let turns = 0;
  for (const f of foes) { const b = f.brain, hit = b.state === 'attack' && b.data.blow !== undefined ? (b.time - b.data.blow) / b.before : 0; f.model.position.copy(b.position); f.model.rotation.y = b.heading; f.model.arm.rotation.x = b.attack > 3 ? -1.5 * Math.min(1, 2 * hit) : -2.4 * hit; f.hurt -= STEP; f.model.coat.emissive.setScalar(f.hurt > 0 ? .6 : 0); if (b.part?.turn) ring.setMatrixAt(turns++, place.makeTranslation(b.position.x, .03, b.position.z)); }
  ring.count = Math.max(1, turns); if (!turns) ring.setMatrixAt(0, place.makeScale(0, 0, 0)); ring.instanceMatrix.needsUpdate = true;
  bar.style.width = `${Math.max(0, life) * 100}%`; look.lerp(player.position, .08); const x = side(look.x, -9, 9), z = side(look.z, -7, 7); camera.position.set(x, 17, z + 13); camera.lookAt(x, 0, z); renderer.render(scene, camera);
  if (frames % 60 === 0) { let h = 0; for (const o of [player, ...foes.map(f => f.brain)]) for (const v of o.position) h = Math.imul(h ^ Math.round(v * 1e6), 16777619) >>> 0; console.log(`SQUAD ticks ${ticks} hash ${h} life ${life.toFixed(2)} rounds ${rounds} left ${foes.length} states ${foes.map(f => f.brain.state).join()} at once ${most} think ms ${(spent / ticks).toFixed(3)}`); }
});
