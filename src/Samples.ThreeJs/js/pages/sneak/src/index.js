// A small game of hiding: take the three papers from the storehouse and leave by the green mat. js/engine/brain.js gives the guards eyes
// and ears; the floor shows what they see. Green: calm, yellow: something was there, red: it is after you.
// ?auto=1: somebody plays by itself; ?from=N: N steps of it before the first picture. ?floor=1: the floor that navigation.js found.
import * as THREE from 'three';
import {NavMesh, NavMeshHelper, Crowd} from '../js/engine/navigation.js';
import {Brains, SightHelper} from '../js/engine/brain.js';

const query = new URLSearchParams(location.search), auto = query.has('auto');
const renderer = new THREE.WebGLRenderer({antialias: true}); renderer.setPixelRatio(devicePixelRatio); renderer.setSize(innerWidth, innerHeight); renderer.shadowMap.enabled = true; renderer.toneMapping = THREE.ACESFilmicToneMapping; document.body.appendChild(renderer.domElement);
const scene = new THREE.Scene(); scene.background = new THREE.Color(0x10151d); const camera = new THREE.PerspectiveCamera(42, innerWidth / innerHeight, .5, 200);
addEventListener('resize', () => { camera.aspect = innerWidth / innerHeight; camera.updateProjectionMatrix(); renderer.setSize(innerWidth, innerHeight); });
scene.add(new THREE.HemisphereLight(0x9db6d6, 0x3a3530, 1.6)); const moon = new THREE.DirectionalLight(0xcfe0ff, 2.2); moon.position.set(-14, 30, 12); moon.castShadow = true; moon.shadow.mapSize.set(2048, 2048); Object.assign(moon.shadow.camera, {left: -26, right: 26, top: 22, bottom: -22, near: 1, far: 80}); moon.shadow.normalBias = .04; scene.add(moon);
const V = (x, z) => new THREE.Vector3(x, 0, z), paint = (color, more) => new THREE.MeshStandardMaterial({color, roughness: .85, ...more});

// The storehouse: what is walked on, what is in the way and what hides are the same meshes.
const level = new THREE.Group(), wall = paint(0x5d6b7d), crate = paint(0x9a7146), shelf = paint(0x7f8b99), glass = new THREE.MeshStandardMaterial({color: 0x9fd3e8, transparent: true, opacity: .28, roughness: .1}); scene.add(level);
const box = (material, x, z, w, d, h) => { const m = new THREE.Mesh(new THREE.BoxGeometry(w, h, d), material); m.position.set(x, h / 2, z); m.castShadow = material !== glass; m.receiveShadow = true; m.userData.navigation = 'block'; level.add(m); return m; };
const floor = new THREE.Mesh(new THREE.PlaneGeometry(40, 28).rotateX(-Math.PI / 2), paint(0x3d4653)); floor.receiveShadow = true; level.add(floor);
for (const [x, z, w, d] of [[0, -14, 40.4, .4], [0, 14, 40.4, .4], [-20, 0, .4, 28], [20, 0, .4, 28], [-8, -9.5, .4, 9], [-8, 5, .4, 8], [-14.5, 1, 7, .4], [6, -3, .4, 12], [10.5, 3, 9, .4], [6, 11.5, .4, 5]]) box(wall, x, z, w, d, 2.6);
box(glass, 17.5, 3, 5, .15, 2.6);                                                                    // seen through, not walked through
for (const [x, z, w, d, h] of [[-3, -9, 5, 1.2, 2.2], [-3, -5, 5, 1.2, 2.2], [0, 1, 1.6, 1.6, 1.1], [-3.5, 3, 1.6, 1.6, 1.1], [1.5, 6, 3, 1.2, 1.1], [-4, 9, 1.6, 1.6, 1.8], [-14, -7, 1.6, 3.4, 1.1], [-16, 7, 3, 1.4, 1.1], [-12, 10, 1.6, 1.6, 1.8], [12, -8, 4, 1.4, 1.1], [15, -3, 1.6, 1.6, 1.8], [10, -1, 1.6, 1.6, 1.1], [12, 8, 4, 1.4, 2.2]]) box(h > 2 ? shelf : crate, x, z, w, d, h);
const exit = new THREE.Mesh(new THREE.PlaneGeometry(2.4, 2.4).rotateX(-Math.PI / 2), new THREE.MeshBasicMaterial({color: 0x2fae6a})), START = V(-17.5, 11.5); exit.position.set(START.x, .02, START.z); scene.add(exit);
const papers = [V(-17, -11), V(17.5, -11), V(17, 11.5)].map(p => { const m = new THREE.Mesh(new THREE.BoxGeometry(.6, .08, .8), new THREE.MeshStandardMaterial({color: 0xffe9a8, emissive: 0xffc94a, emissiveIntensity: .7})); m.position.set(p.x, .9, p.z); scene.add(m); return m; });

const nav = new NavMesh(level, {radius: .35, height: 1.8}), crowd = new Crowd(nav), brains = new Brains(level, crowd, {seed: 3}); if (query.has('floor')) scene.add(new NavMeshHelper(nav));

const person = (coat, skin) => { const g = new THREE.Group(), body = new THREE.Mesh(new THREE.CapsuleGeometry(.28, .8, 6, 16), coat), head = new THREE.Mesh(new THREE.SphereGeometry(.19, 20, 14), skin), cap = new THREE.Mesh(new THREE.BoxGeometry(.3, .07, .22), coat), arm = new THREE.Mesh(new THREE.CapsuleGeometry(.08, .5, 4, 8).translate(0, -.25, 0), coat); body.position.y = .72; head.position.y = 1.52; cap.position.set(0, 1.6, .2); arm.position.set(-.34, 1.12, 0); g.add(body, head, cap, arm); g.traverse(o => { o.castShadow = true; }); scene.add(g); return Object.assign(g, {arm}); };
const skin = paint(0xe0b08c), mark = text => { const c = document.createElement('canvas'); c.width = c.height = 64; const g = c.getContext('2d'); g.font = 'bold 60px sans-serif'; g.textAlign = 'center'; g.textBaseline = 'middle'; g.fillStyle = text === '!' ? '#ff5a46' : '#ffd23c'; g.fillText(text, 32, 35); return new THREE.CanvasTexture(c); }, marks = {'?': mark('?'), '!': mark('!')};

const player = person(paint(0x2f7fd0), skin), hero = brains.watch(player), body = crowd.add(START, {body: true}); player.position.copy(START); let life = 1, taken = 0, over = 0, crouch = false;
const guards = [
  [[-5.6, -11.8], [.6, -11.8], [.6, -7], [-5.6, -7]], [[-18, -4], [-10, -4], [-10, -12], [-18, -9]], [[9, -11.5], [18, -5.5], [8, -5.5]], [[8.5, 11.5], [18, 9.5], [15, 5], [8.5, 5]], [[-5.5, 6.5], [4, 9], [4, -1], [-1.5, 3.6]],
].map((way, i) => {
  const guard = brains.add(crowd.add(V(...way[0]), {speed: 3.7}), {patrol: way.map(p => V(...p)), sight: 9, angle: 80, call: 9, notice: 1.1}), model = person(paint(0x9b2f35), skin), view = new SightHelper(guard, {height: 1}), sign = new THREE.Sprite(new THREE.SpriteMaterial({map: marks['?'], depthTest: false}));
  guard.onAttack = () => { life -= .25; if (life <= 0) finish('つかまった'); }; sign.scale.setScalar(.8); model.add(sign); sign.position.y = 2.4; scene.add(view); return Object.assign(guard, {model, view, sign});
});

const goal = document.getElementById('goal'), bar = document.getElementById('bar'), end = document.getElementById('end'), show = () => { goal.textContent = taken < 3 ? `書類 ${taken} / 3` : '緑のマットへ戻る'; }; show();
function finish(text) { over = 2.5; end.textContent = text; }
function restart() { over = 0; end.textContent = ''; life = 1; taken = 0; for (const p of papers) p.visible = true; player.position.copy(START); show(); for (const g of guards) { g.calm(); g.agent.teleport(g.patrol[g.index = 0]); g.go('patrol'); } robot.way = robot.hide = null; }

let seed = 11; const rnd = () => (seed = seed * 16807 % 2147483647) / 2147483647, down = new Set(); addEventListener('keydown', e => { down.add(e.code); if (e.code === 'KeyC') crouch = !crouch; if (e.code === 'Space') brains.noise(player.position, 11, hero); }); addEventListener('keyup', e => down.delete(e.code)); addEventListener('blur', () => down.clear());
const held = (...codes) => codes.some(c => down.has(c)) ? 1 : 0, robot = {way: null, at: 0, hide: null, calm: 0, eye: new THREE.Vector3(), ahead: new THREE.Vector3()}, aim = new THREE.Vector3();
function wish() { // where to, and how fast
  if (!auto) { aim.set(held('KeyD', 'ArrowRight') - held('KeyA', 'ArrowLeft'), 0, held('KeyS', 'ArrowDown') - held('KeyW', 'ArrowUp')); if (aim.lengthSq() > 1) aim.normalize(); return aim.multiplyScalar(crouch ? 1.5 : held('ShiftLeft', 'ShiftRight') ? 4.4 : 2.6); }
  // By itself: waits where the next steps would be seen, runs behind something when it is found, and goes on when they have calmed down.
  const near = guards.filter(g => g.position.distanceTo(player.position) < 13), found = near.some(g => g.sure || g.awareness > .5), eyes = p => near.some(g => g.canSee(robot.eye.set(p.x, .8, p.z))); if (found) robot.calm = 0; else robot.calm++;
  if (found && !robot.hide) { let most = -Infinity; for (let i = 0; i < 24; i++) { const p = nav.random(rnd, {near: player.position, within: 13}), d = Math.min(...near.map(g => g.position.distanceTo(p))), score = Math.min(d, 9) - (eyes(p) ? 9 : 0) - .4 * p.distanceTo(player.position); if (score > most) { most = score; robot.hide = p; } } robot.way = nav.findPath(player.position, robot.hide)?.points; robot.at = 1; }
  if (robot.hide && robot.at >= (robot.way?.length ?? 0)) { crouch = true; if (found && robot.calm === 0 && eyes(player.position)) robot.hide = null; else if (robot.calm > 240) robot.hide = robot.way = null; return aim.set(0, 0, 0); }
  if (!robot.way || robot.at >= robot.way.length) { const to = papers.find(p => p.visible)?.position ?? START; robot.way = nav.findPath(player.position, to, {reach: 3})?.points ?? [START]; robot.at = 1; }
  const next = robot.way[Math.min(robot.at, robot.way.length - 1)]; aim.subVectors(next, player.position).setY(0); if (aim.length() < .1) robot.at++; aim.normalize(); crouch = !robot.hide && near.some(g => g.position.distanceTo(player.position) < 7);
  if (!robot.hide && !eyes(player.position) && [1, 2].some(d => eyes(robot.ahead.copy(player.position).addScaledVector(aim, d)))) return aim.set(0, 0, 0); return aim.multiplyScalar(robot.hide ? 4.4 : crouch ? 1.5 : 2.6);
}
const STEP = 1 / 60; let ticks = 0, worst = 0, spent = 0; const states = new Set();
function tick() {
  ticks++; if (over > 0) { over -= STEP; if (over <= 0) restart(); return; } const w = wish(), speed = w.length();
  if (speed > 0) { nav.slide(player.position, w.x * STEP, w.z * STEP); player.rotation.y = Math.atan2(w.x, w.z); }
  hero.height = crouch ? .95 : 1.7; hero.noise = speed > 4 ? 7 : 0; body.position.copy(player.position); brains.update(STEP); crowd.update(STEP); spent += brains.stats.ms; worst = Math.max(worst, brains.stats.ms);
  for (const p of papers) if (p.visible && Math.hypot(p.position.x - player.position.x, p.position.z - player.position.z) < 1) { p.visible = false; taken++; show(); robot.way = null; } if (taken === 3 && player.position.distanceTo(START) < 1.2) finish('脱出成功'); for (const g of guards) states.add(g.state);
}
for (let i = Number(query.get('from')) || 0; i > 0; i--) tick(); let last = null, left = 0, frames = 0; const look = player.position.clone(), side = THREE.MathUtils.clamp;
renderer.setAnimationLoop(now => {
  left += last === null ? STEP : Math.min(.1, (now - last) / 1000); last = now; frames++; while (left > STEP - 1e-6) { left -= STEP; tick(); }
  player.scale.y = crouch ? .6 : 1; papers.forEach((p, i) => { p.rotation.y = ticks * .02 + i; });
  for (const g of guards) { g.model.position.copy(g.position); g.model.rotation.y = g.heading; g.view.update(); const blow = g.state === 'attack' && g.data.blow !== undefined ? (g.time - g.data.blow) / g.before : 0; g.model.arm.rotation.x = -2.6 * blow; g.sign.visible = g.state !== 'patrol' || g.awareness > .15; g.sign.material.map = marks[g.sure ? '!' : '?']; }
  bar.style.width = `${Math.max(0, life) * 100}%`; look.lerp(player.position, .08); const x = side(look.x, -10, 10), z = side(look.z, -6, 6); camera.position.set(x, 19, z + 13); camera.lookAt(x, 0, z); renderer.render(scene, camera);
  if (frames % 60 === 0) { let h = 0; for (const o of [player, ...guards]) for (const v of o.position) h = Math.imul(h ^ Math.round(v * 1e6), 16777619) >>> 0; console.log(`SNEAK ticks ${ticks} hash ${h} papers ${taken} life ${life} guards ${guards.map(g => g.state).join()} been ${[...states].join()} think ms ${(spent / ticks).toFixed(3)} worst ${worst.toFixed(2)}`); }
});
