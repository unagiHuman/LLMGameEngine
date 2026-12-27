// Six guards with rifles in a yard full of things. {cover: true} of js/engine/brain.js is all they are told: they find what to hide behind, come out
// by turns to shoot, duck when a shot passes close, and go somewhere else when the player comes round. brains.shot tells them of the player's shots.
// ?auto=1: the player fights by itself; ?from=N: N steps of it before the first picture; ?marks=1: a mark at the place each of them has taken.
import * as THREE from 'three';
import {NavMesh, Crowd} from '../js/engine/navigation.js';
import {Brains} from '../js/engine/brain.js';

const query = new URLSearchParams(location.search), auto = query.has('auto');
const renderer = new THREE.WebGLRenderer({antialias: true}); renderer.setPixelRatio(devicePixelRatio); renderer.setSize(innerWidth, innerHeight); renderer.shadowMap.enabled = true; renderer.toneMapping = THREE.ACESFilmicToneMapping; document.body.appendChild(renderer.domElement);
const scene = new THREE.Scene(); scene.background = new THREE.Color(0xaebfc9); const camera = new THREE.PerspectiveCamera(42, innerWidth / innerHeight, .5, 200);
addEventListener('resize', () => { camera.aspect = innerWidth / innerHeight; camera.updateProjectionMatrix(); renderer.setSize(innerWidth, innerHeight); });
scene.add(new THREE.HemisphereLight(0xdfeaf5, 0x7d725e, 1.6)); const sun = new THREE.DirectionalLight(0xfff0d8, 3); sun.position.set(-14, 26, 14); sun.castShadow = true; sun.shadow.mapSize.set(2048, 2048); Object.assign(sun.shadow.camera, {left: -26, right: 26, top: 24, bottom: -24, near: 1, far: 80}); sun.shadow.normalBias = .04; scene.add(sun);
const V = (x, z) => new THREE.Vector3(x, 0, z), paint = color => new THREE.MeshStandardMaterial({color, roughness: .85});

// The yard: crates to look over, containers and pillars to lean round.
const level = new THREE.Group(), wood = paint(0x9a6d42), stone = paint(0x9d9a92), blue = paint(0x3d6480), rust = paint(0x9c5236); scene.add(level);
const box = (material, x, z, w, d, h, turn = 0) => { const m = new THREE.Mesh(new THREE.BoxGeometry(w, h, d), material); m.position.set(x, h / 2, z); m.rotation.y = turn; m.castShadow = m.receiveShadow = true; m.userData.navigation = 'block'; level.add(m); };
const ground = new THREE.Mesh(new THREE.PlaneGeometry(44, 34).rotateX(-Math.PI / 2), paint(0xaca28c)); ground.receiveShadow = true; level.add(ground);
for (const [x, z, w, d] of [[0, -17, 44.6, .6], [0, 17, 44.6, .6], [-22, 0, .6, 34], [22, 0, .6, 34]]) box(stone, x, z, w, d, 2.2);
for (const [x, z, t] of [[-6, -6, .2], [5, -7, -.3], [-13, -3, .5], [13, -4, 0], [0, -1.5, .1], [-8, 5, -.2], [8, 4, .3], [-1, 9, 0], [15, 6, .4], [-16, 8, .1], [2, -12.5, 0]]) box(wood, x, z, 1.9, 1.2, 1.1, t);
box(blue, -12, -9.5, 6, 2.4, 2.5, .12); box(rust, 11, -11, 2.4, 6, 2.5, -.1); for (const [x, z] of [[-3, -9.5], [6, -1], [-6, 0]]) box(stone, x, z, 1.1, 1.1, 2.9);
const nav = new NavMesh(level, {radius: .35, height: 1.8}), crowd = new Crowd(nav), brains = new Brains(level, crowd, {seed: 5});

const skin = paint(0xe0b08c), iron = new THREE.MeshStandardMaterial({color: 0x2c3036, roughness: .5, metalness: .4});
function person(coat) { // the upper part sinks when it crouches
  const g = new THREE.Group(), top = new THREE.Group(), legs = new THREE.Mesh(new THREE.CylinderGeometry(.17, .15, .75, 14).translate(0, .375, 0), iron), chest = new THREE.Mesh(new THREE.CapsuleGeometry(.24, .4, 6, 16), coat), head = new THREE.Mesh(new THREE.SphereGeometry(.17, 20, 14), skin), hat = new THREE.Mesh(new THREE.SphereGeometry(.195, 20, 8, 0, 2 * Math.PI, 0, 1.4), coat), gun = new THREE.Mesh(new THREE.BoxGeometry(.07, .1, .85).translate(0, 0, .35), iron);
  chest.position.y = .3; head.position.y = .77; hat.position.y = .79; gun.position.set(-.2, .42, .15); top.position.y = .75; top.add(chest, head, hat, gun); g.add(legs, top); g.traverse(o => { o.castShadow = o.isMesh; }); scene.add(g);
  return Object.assign(g, {coat, pose(low, aiming) { top.position.y = .75 - .62 * low; legs.scale.y = 1 - .8 * low; top.rotation.x = .25 * low; gun.rotation.x = aiming ? 0 : .7; }});
}
const START = V(0, 11.5), player = person(paint(0x2f7fd0)), hero = brains.watch(player), body = crowd.add(START, {body: true}); let life = 1, rounds = 0, wait = 0, low = 0; player.position.copy(START);

// Shots: a line for a moment. They end at whatever hides, or at whom they hit.
const lines = new THREE.InstancedMesh(new THREE.BoxGeometry(.03, .03, 1).translate(0, 0, .5), new THREE.MeshBasicMaterial({color: 0xffd98a}), 48), traces = []; lines.frustumCulled = false; scene.add(lines);
const from = new THREE.Vector3(), way = new THREE.Vector3(), to = new THREE.Vector3(), chestOf = (p, low) => to.set(p.x, p.y + 1.15 - .55 * low, p.z);
function shoot(shooter, h, aim, spread, targets) { // returns whom it hits
  from.set(shooter.x, shooter.y + h, shooter.z); way.subVectors(aim, from).normalize(); way.x += (brains.random() - .5) * spread; way.z += (brains.random() - .5) * spread; way.normalize(); let far = brains.sight.reach(from, way, 40), hit = null;
  for (const t of targets) { const c = chestOf(t.position, t.low), k = (c.x - from.x) * way.x + (c.y - from.y) * way.y + (c.z - from.z) * way.z; if (k > 0 && k < far && (from.x + k * way.x - c.x) ** 2 + (from.z + k * way.z - c.z) ** 2 < .1 && Math.abs(from.y + k * way.y - c.y) < .7 - .3 * t.low) { far = k; hit = t; } }
  from.addScaledVector(way, .7); if (traces.length === 48) traces.shift(); traces.push({m: new THREE.Matrix4().lookAt(way, new THREE.Vector3(), THREE.Object3D.DEFAULT_UP).scale(new THREE.Vector3(1, 1, Math.max(.1, far - .7))).setPosition(from), left: .06}); return {hit, end: from.clone().addScaledVector(way, far - .7)};
}

const marks = new THREE.InstancedMesh(new THREE.RingGeometry(.3, .4, 24).rotateX(-Math.PI / 2), new THREE.MeshBasicMaterial({color: 0xff4a30}), 6); marks.frustumCulled = false; marks.visible = query.has('marks'); scene.add(marks);
let foes = [], pack = null, fired = 0; const goal = document.getElementById('goal'), bar = document.getElementById('bar'), show = () => { goal.textContent = `警備 残り ${foes.length} 人`; };
const gone = f => { brains.remove(f.brain); crowd.remove(f.brain.agent); scene.remove(f.model); };
function muster() {
  foes.forEach(gone); foes = Array.from({length: 6}, (_, i) => {
    const f = {model: person(paint([0xa8443c, 0x8a5a2e, 0x7a2430][i % 3])), life: 3, hurt: 0, get position() { return f.brain.position; }, get low() { return f.brain.low; }};
    f.brain = brains.add(crowd.add(V(-17 + 6.8 * i, -14.8), {speed: 4.2}), {attack: 17, every: .16, before: .45, burst: 4, sight: 34, notice: .5, cover: true, patrol: [V(-15 + 6 * i, -14.5), V(-9 + 3.6 * i, -4)]});
    f.brain.onAttack = () => { fired++; const s = shoot(f.position, 1.35, chestOf(player.position, low).clone(), .09, [{position: player.position, low}]); if (s.hit) hurt(.035); }; return f;
  });
  pack = brains.squad(foes.map(f => f.brain), {attackers: 3});
}
function hurt(n) { life -= n; if (life <= 0) { life = 1; rounds++; player.position.copy(START); muster(); show(); } }
function fire(aim) { // the player's shot: a hit, or heads go down where it passes
  wait = .18; const s = shoot(player.position, 1.35 - .5 * low, aim, auto ? .12 : .03, foes); brains.shot(new THREE.Vector3(player.position.x, 1.3, player.position.z), s.end, hero); if (!s.hit) return; s.hit.hurt = .2; if (--s.hit.life > 0) return; gone(s.hit); foes.splice(foes.indexOf(s.hit), 1); show(); if (!foes.length) { muster(); show(); }
}
muster(); show();

const keys = new Set(), aim = V(0, -5), wish = new THREE.Vector3(), mouse = new THREE.Vector2(), ray = new THREE.Raycaster(), floor = new THREE.Plane(new THREE.Vector3(0, 1, 0), -1), held = (...codes) => codes.some(c => keys.has(c)) ? 1 : 0; let down = false;
addEventListener('keydown', e => keys.add(e.code)); addEventListener('keyup', e => keys.delete(e.code)); addEventListener('blur', () => { keys.clear(); down = false; }); addEventListener('pointermove', e => mouse.set(e.clientX / innerWidth * 2 - 1, 1 - e.clientY / innerHeight * 2)); addEventListener('pointerdown', () => { down = true; }); addEventListener('pointerup', () => { down = false; });
const PLACES = [V(-1, 10.4), V(-8, 6.4), V(-1, 10.4), V(8, 5.4)]; // behind crates, for the one that fights by itself
function play() {
  if (!auto) { wish.set(held('KeyD', 'ArrowRight') - held('KeyA', 'ArrowLeft'), 0, held('KeyS', 'ArrowDown') - held('KeyW', 'ArrowUp')); if (wish.lengthSq() > 1) wish.normalize(); wish.multiplyScalar(held('KeyC') ? 1.5 : 3.6); ray.setFromCamera(mouse, camera); ray.ray.intersectPlane(floor, aim); if (down && wait <= 0) fire(aim); return held('KeyC'); }
  const p = PLACES[Math.floor(ticks / 720) % 4], d = Math.hypot(p.x - player.position.x, p.z - player.position.z); wish.set(p.x - player.position.x, 0, p.z - player.position.z).multiplyScalar(d > .2 ? 3.2 / d : 0); const beat = ticks % 150 < 70; let best = null, least = 16;
  for (const f of foes) { const l = Math.hypot(f.position.x - player.position.x, f.position.z - player.position.z), c = chestOf(f.position, f.low).clone().setY(1.5 - .6 * f.low); if (l < least && !brains.sight.blocked(from.set(player.position.x, 1.35, player.position.z), c)) { least = l; best = c; } } if (best) { aim.copy(best); if (!beat && low < .3 && wait <= 0 && ticks % 150 > 100) fire(aim); } return d < .3 && beat ? 1 : 0;
}
const STEP = 1 / 60; let ticks = 0, spent = 0, out = 0, hash = 0;
function tick() {
  ticks++; wait -= STEP; const crouch = play(); low += THREE.MathUtils.clamp(crouch - low, -5 * STEP, 5 * STEP); hero.height = 1.7 - .7 * low; if (wish.lengthSq() > 0) nav.slide(player.position, wish.x * STEP, wish.z * STEP); player.rotation.y = Math.atan2(aim.x - player.position.x, aim.z - player.position.z); body.position.copy(player.position); life = Math.min(1, life + .02 * STEP);
  brains.update(STEP); crowd.update(STEP); spent += brains.stats.ms; out = Math.max(out, foes.filter(f => f.brain.aiming && f.brain.data.spot).length); for (let i = traces.length - 1; i >= 0; i--) if ((traces[i].left -= STEP) <= 0) traces.splice(i, 1); for (const f of foes) f.hurt -= STEP;
  if (ticks % 60 === 0) { hash = 0; for (const o of [player, ...foes]) for (const v of o.position) hash = Math.imul(hash ^ Math.round(v * 1e6), 16777619) >>> 0; }
}
for (let i = Number(query.get('from')) || 0; i > 0; i--) tick();
let last = null, left = 0, frames = 0; const look = player.position.clone(), place = new THREE.Matrix4(), side = THREE.MathUtils.clamp;
renderer.setAnimationLoop(now => {
  left += last === null ? STEP : Math.min(.1, (now - last) / 1000); last = now; frames++; while (left > STEP - 1e-6) { left -= STEP; tick(); }
  player.pose(low, true); marks.count = foes.length; foes.forEach((f, i) => { const b = f.brain, s = b.data.spot; f.model.position.copy(b.position); f.model.rotation.y = b.heading; f.model.pose(b.low, b.aiming); f.model.coat.emissive.setScalar(f.hurt > 0 ? .6 : 0); marks.setMatrixAt(i, s ? place.makeTranslation(s[0], .03, s[2]) : place.makeScale(0, 0, 0)); }); marks.instanceMatrix.needsUpdate = true;
  lines.count = Math.max(1, traces.length); if (traces.length) traces.forEach((t, i) => lines.setMatrixAt(i, t.m)); else lines.setMatrixAt(0, place.makeScale(0, 0, 0)); lines.instanceMatrix.needsUpdate = true;
  bar.style.width = `${Math.max(0, life) * 100}%`; look.lerp(player.position, .08); const x = side(look.x, -9, 9), z = side(look.z - 5, -6, 5); camera.position.set(x, 18, z + 14); camera.lookAt(x, 0, z); renderer.render(scene, camera);
  if (frames % 8 === 0) { console.log(`AA SHOOTOUT ticks ${ticks} hash ${hash} at ${ticks - ticks % 60} life ${life.toFixed(2)} rounds ${rounds} left ${foes.length} fired ${fired} at once ${out} ${foes.map(f => f.brain.data.phase ?? f.brain.state).join()} think ms ${(spent / ticks).toFixed(3)}`); globalThis.__done = true; }
});
