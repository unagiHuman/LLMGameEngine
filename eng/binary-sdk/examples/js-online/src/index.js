// Several players gather nuts on one lawn and chase a boar away. First: node server.mjs   Then start this as often as you like (WASD or arrows, Space near the boar).
// ?server=ws://localhost:8787  ?room=lawn  ?name=Mika  ?bot=1 walks by itself
import * as THREE from 'three';
import {Room} from '../js/engine/room.js';

const query = new URLSearchParams(location.search), $ = id => document.getElementById(id), NUTS = 12, bot = query.has('bot');
const renderer = new THREE.WebGLRenderer({antialias: true}); renderer.setPixelRatio(devicePixelRatio); renderer.setSize(innerWidth, innerHeight); renderer.shadowMap.enabled = true; document.body.appendChild(renderer.domElement);
const scene = new THREE.Scene(); scene.background = new THREE.Color(0xcfe6ee); const camera = new THREE.PerspectiveCamera(45, innerWidth / innerHeight, .1, 100); camera.position.set(0, 14, 13); camera.lookAt(0, 0, 1);
addEventListener('resize', () => { camera.aspect = innerWidth / innerHeight; camera.updateProjectionMatrix(); renderer.setPixelRatio(devicePixelRatio); renderer.setSize(innerWidth, innerHeight); });
scene.add(new THREE.HemisphereLight(0xffffff, 0x86a06a, 2)); const sun = new THREE.DirectionalLight(0xfff2d8, 2.5); sun.position.set(6, 12, 4); sun.castShadow = true; Object.assign(sun.shadow.camera, {left: -12, right: 12, top: 12, bottom: -12}); sun.shadow.mapSize.set(2048, 2048); scene.add(sun);
const lawn = new THREE.Mesh(new THREE.CylinderGeometry(9, 9, .4, 64), new THREE.MeshStandardMaterial({color: 0x8dbb62})); lawn.position.y = -.2; lawn.receiveShadow = true; scene.add(lawn);

const bodyShape = new THREE.CapsuleGeometry(.35, .7, 6, 16).translate(0, .7, 0), noseShape = new THREE.SphereGeometry(.1).translate(0, 1.15, .36), dark = new THREE.MeshStandardMaterial({color: 0x27312e});
function makePerson(name, id) {
  const person = new THREE.Group(), body = new THREE.Mesh(bodyShape, new THREE.MeshStandardMaterial({color: new THREE.Color().setHSL(id * .381 % 1, .65, .5)})); body.castShadow = true; person.add(body, new THREE.Mesh(noseShape, dark));
  person.userData = {body, step: 0, label: Object.assign(document.createElement('div'), {className: 'name', textContent: name})}; document.body.append(person.userData.label); scene.add(person); return person;
}
function removePerson(person) { scene.remove(person); person.userData.body.material.dispose(); person.userData.label.remove(); }
const corner = new THREE.Vector3();
function dress(person, running, dt) { // a hop while running, and the name above
  const u = person.userData; u.step = running ? u.step + dt * 12 : 0; u.body.position.y = Math.abs(Math.sin(u.step)) * .15; corner.copy(person.position).setY(1.9).project(camera); u.label.style.transform = `translate(${((corner.x + 1) / 2 * innerWidth).toFixed(1)}px, ${((1 - corner.y) / 2 * innerHeight).toFixed(1)}px) translate(-50%, -50%)`;
}

// The boar goes to whoever is nearest. One player moves it for all (the referee, room.isHost); alone, that is you.
const boar = new THREE.Group(), fur = new THREE.MeshStandardMaterial({color: 0x6b4a35}); { const part = (g, x, y, z, m = fur) => { const o = new THREE.Mesh(g, m); o.position.set(x, y, z); o.castShadow = true; boar.add(o); }; part(new THREE.CapsuleGeometry(.38, .7, 6, 16).rotateX(Math.PI / 2), 0, .62, 0); part(new THREE.CylinderGeometry(.13, .24, .45, 16).rotateX(Math.PI / 2), 0, .58, .85); for (const x of [-.2, .2]) { for (const z of [-.35, .35]) part(new THREE.CylinderGeometry(.07, .06, .4), x, .2, z, dark); part(new THREE.ConeGeometry(.09, .2), x, 1, .5); } }
boar.position.set(0, 0, -6); scene.add(boar); let fleeing = 0; const from = new THREE.Vector3();
function moveBoar(dt) {
  const near = [me, ...room ? [...room.people.values()].filter(p => p.object && !p.away).map(p => p.object) : []].sort((a, b) => a.position.distanceToSquared(boar.position) - b.position.distanceToSquared(boar.position))[0]; fleeing = Math.max(0, fleeing - dt); from.subVectors(near.position, boar.position).setY(0); const far = from.length(); if (far < 1.1 && !fleeing || far < .01) return;
  from.multiplyScalar((fleeing ? -6 : 1.6) * dt / far); boar.rotation.y = Math.atan2(from.x, from.z); boar.position.add(from); if (boar.position.length() > 8.3) boar.position.setLength(8.3);
}

// Alone when there is no server: the game goes on, room is null.
const name = query.get('name') ?? 'Player ' + (100 + Math.floor(Math.random() * 900)); let room = null, words = '';
try { room = await Room.join(query.get('server') ?? 'ws://localhost:8787', query.get('room') ?? 'lawn', {name}); } catch (e) { words = e.code === 'ROOM_FULL' ? '満員です。一人で遊びます' : 'サーバーがありません。一人で遊びます'; }
const me = makePerson(name, room?.id ?? 1); me.position.set((Math.random() - .5) * 8, 0, (Math.random() - .5) * 8); let running = false, taken = 0;

// Nut n of round r lies at the same place for everybody; the room knows who has it.
const nutShape = new THREE.IcosahedronGeometry(.28, 1), nutSkin = new THREE.MeshStandardMaterial({color: 0xb5651d}), nuts = Array.from({length: NUTS}, () => { const n = new THREE.Mesh(nutShape, nutSkin); n.castShadow = true; scene.add(n); return n; }), noise = n => { const v = Math.sin(n * 127.1) * 43758.5453; return v - Math.floor(v); };
let round = 0; const asked = new Set(), key = i => `nut ${round} ${i}`;
function lay() { round = room?.get('round') ?? round; nuts.forEach((n, i) => { const a = 6.283 * noise(round * 50 + i), r = 8.3 * Math.sqrt(noise(round * 50 + i + 25)); n.position.set(r * Math.cos(a), .35, r * Math.sin(a)); n.visible = !(room ? room.get(key(i)) : asked.has(key(i))); }); }
async function take(i) {
  const k = key(i); if (asked.has(k)) return; asked.add(k); nuts[i].visible = false; if (room && !await room.claim(k)) { if (room.state !== 'open') { asked.delete(k); lay(); } return; } // somebody else was first
  taken++; room?.set('score ' + room.id, {name, taken}); show(); if (!room && nuts.every(n => !n.visible)) { round++; lay(); }
}
function show() {
  const scores = room ? Object.entries(room.values).filter(([k]) => k.startsWith('score ')).map(([, v]) => v) : [{name, taken}]; scores.sort((a, b) => b.taken - a.taken); $('list').replaceChildren(...scores.slice(0, 8).map(s => { const p = document.createElement('p'), a = document.createElement('span'), b = document.createElement('b'); a.textContent = s.name; b.textContent = s.taken; p.append(a, b); return p; }));
  $('state').textContent = !room ? words : room.state === 'lost' ? 'つなぎ直しています' : `${room.people.size + 1} 人　Space でイノシシを追い払う`;
}
if (room) {
  room.share(me, () => ({running})); room.onJoin = p => { p.object = makePerson(p.info.name ?? '?', p.id); show(); }; room.onLeave = p => { removePerson(p.object); if (room.isHost) room.set('score ' + p.id, undefined); show(); }; room.onState = show;
  room.onChange = () => { lay(); show(); if (room.isHost && nuts.every(n => !n.visible)) { const old = round; room.set('round', old + 1); for (let i = 0; i < NUTS; i++) room.set(`nut ${old} ${i}`, undefined); } }; // one player lays the next ones
}
lay(); show();

// Who was near enough to frighten it? One player decides, so that all see the same. Everybody sets this up: anyone can be the next referee.
const shooed = (question, person) => { if (question !== 'shoo' || fleeing || person.object.position.distanceTo(boar.position) > 2.5) return false; fleeing = 2; return true; };
const shared = room?.hosted('boar', boar, () => ({fleeing: Math.round(fleeing * 10) / 10})); let asking = false;
if (room) { room.onAsk = shooed; room.onHost = (person, mine) => { if (mine) fleeing = shared.data?.fleeing ?? 0; }; } // the new referee goes on from what the last one said
async function shoo() { if (asking) return; asking = true; const did = room ? await room.ask('shoo') : shooed('shoo', {object: me}); if (did) { taken += 3; room?.set('score ' + room.id, {name, taken}); show(); } setTimeout(() => { asking = false; }, 400); }

// A beam that turns by the clock of the room: at the same angle on every screen.
const beam = new THREE.Mesh(new THREE.BoxGeometry(5, .3, .3), new THREE.MeshStandardMaterial({color: 0xd8a24a})); beam.position.y = 2.6; beam.castShadow = true; scene.add(beam);

const down = new Set(); addEventListener('keydown', e => { down.add(e.code); if (e.code === 'Space' && !e.repeat) shoo(); }); addEventListener('keyup', e => down.delete(e.code)); addEventListener('blur', () => down.clear());
const held = (...k) => k.some(c => down.has(c)) ? 1 : 0, way = new THREE.Vector3(); let last = null, frames = 0, clock = 0;
renderer.setAnimationLoop(now => {
  const dt = last === null ? 1 / 60 : Math.min(.1, (now - last) / 1000); last = now; clock += dt;
  if (bot) { const near = nuts.filter(n => n.visible).sort((a, b) => a.position.distanceToSquared(me.position) - b.position.distanceToSquared(me.position))[0]; near ? way.subVectors(near.position, me.position) : way.set(0, 0, 0); } else way.set(held('KeyD', 'ArrowRight') - held('KeyA', 'ArrowLeft'), 0, held('KeyS', 'ArrowDown') - held('KeyW', 'ArrowUp'));
  way.y = 0; running = way.lengthSq() > .001; if (running) { way.normalize(); me.position.addScaledVector(way, 4 * dt); if (me.position.length() > 8.6) me.position.setLength(8.6); const turn = Math.atan2(way.x, way.z) - me.rotation.y; me.rotation.y += Math.atan2(Math.sin(turn), Math.cos(turn)) * Math.min(1, 12 * dt); }
  nuts.forEach((n, i) => { if (n.visible && Math.hypot(n.position.x - me.position.x, n.position.z - me.position.z) < .6) take(i); });

  if (bot && !(shared?.data?.fleeing ?? fleeing) && boar.position.distanceTo(me.position) < 2) shoo();
  if (room ? room.isHost : true) moveBoar(dt);
  room?.update();
  dress(me, running, dt); if (room) for (const p of room.people.values()) { p.object.visible = !p.away; p.object.userData.label.style.opacity = p.away ? .4 : 1; dress(p.object, p.data?.running, dt); }
  beam.rotation.y = room?.time ?? clock; renderer.render(scene, camera);
  if (++frames % 120 === 0) console.log(`ONLINE frame ${frames} id ${room?.id} others ${room?.people.size} round ${round} taken ${taken} referee ${room?.isHost ?? true} boar ${boar.position.x.toFixed(1)},${boar.position.z.toFixed(1)} ping ${room?.ping} time ${(room?.time ?? clock).toFixed(2)}`);
});
