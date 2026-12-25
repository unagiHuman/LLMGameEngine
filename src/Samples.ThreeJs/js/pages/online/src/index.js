// Several players on one lawn, written as for a browser: positions by WebSocket, the best scores by fetch, news by EventSource.
// First: node ../server.mjs   Then start this as often as you like. ?server=http://localhost:8787, ?bot=1 walks by itself.
import * as THREE from 'three';

const query = new URLSearchParams(location.search), SERVER = query.get('server') ?? 'http://localhost:8787', bot = query.has('bot'), $ = id => document.getElementById(id);
const renderer = new THREE.WebGLRenderer({antialias: true}); renderer.setPixelRatio(devicePixelRatio); renderer.setSize(innerWidth, innerHeight); renderer.shadowMap.enabled = true; document.body.appendChild(renderer.domElement);
const scene = new THREE.Scene(); scene.background = new THREE.Color(0xcfe6ee); const camera = new THREE.PerspectiveCamera(45, innerWidth / innerHeight, .1, 100); camera.position.set(0, 13, 12); camera.lookAt(0, 0, 1);
addEventListener('resize', () => { camera.aspect = innerWidth / innerHeight; camera.updateProjectionMatrix(); renderer.setSize(innerWidth, innerHeight); });
scene.add(new THREE.HemisphereLight(0xffffff, 0x86a06a, 2)); const sun = new THREE.DirectionalLight(0xfff2d8, 2.5); sun.position.set(6, 12, 4); sun.castShadow = true; Object.assign(sun.shadow.camera, {left: -12, right: 12, top: 12, bottom: -12}); sun.shadow.mapSize.set(2048, 2048); scene.add(sun);
const lawn = new THREE.Mesh(new THREE.CylinderGeometry(9, 9, .4, 64), new THREE.MeshStandardMaterial({color: 0x8dbb62})); lawn.position.y = -.2; lawn.receiveShadow = true; scene.add(lawn);
const body = new THREE.CapsuleGeometry(.35, .7, 6, 16).translate(0, .7, 0), person = id => { const m = new THREE.Mesh(body, new THREE.MeshStandardMaterial({color: new THREE.Color().setHSL(id * .381 % 1, .65, .5)})); m.castShadow = true; scene.add(m); return m; };
const nut = new THREE.Mesh(new THREE.IcosahedronGeometry(.28, 1), new THREE.MeshStandardMaterial({color: 0xb5651d})); nut.castShadow = true; scene.add(nut); const place = () => { const a = Math.random() * 6.283, r = 8 * Math.sqrt(Math.random()); nut.position.set(r * Math.cos(a), .35, r * Math.sin(a)); }; place();

// ---- the others: a socket that comes back by itself
let socket = null, me = 0, state = 'つないでいます', score = 0; const others = new Map(), at = new THREE.Vector3((Math.random() - .5) * 6, 0, (Math.random() - .5) * 6); let mine = person(0);
const show = () => { $('me').textContent = `木の実 ${score}　${state}`; };
function join() {
  socket = new WebSocket(SERVER.replace('http', 'ws') + '/play');
  socket.onmessage = e => {
    const m = JSON.parse(e.data); if (m.you) { me = m.you; mine.material.color.setHSL(me * .381 % 1, .65, .5); }
    for (const [id, x, y, z] of m.people ?? []) if (id !== me) { let o = others.get(id); if (!o) others.set(id, o = {mesh: person(id), to: new THREE.Vector3(x, y, z)}); o.to.set(x, y, z); }
    if (m.left) { const o = others.get(m.left); if (o) { scene.remove(o.mesh); o.mesh.material.dispose(); others.delete(m.left); } } state = `${others.size + 1} 人`; show();
  };
  socket.onclose = () => { for (const o of others.values()) scene.remove(o.mesh); others.clear(); state = 'サーバーがありません'; show(); setTimeout(join, 2000); };
}
join(); show();

// ---- the best scores and the news
function list(scores) { $('list').replaceChildren(...scores.map((s, i) => { const p = document.createElement('p'), a = document.createElement('span'), b = document.createElement('b'); a.textContent = `${i + 1}. ${s.name}`; b.textContent = s.score; p.append(a, b); return p; })); }
async function ask(options) { try { const r = await fetch(SERVER + '/scores', options); if (!r.ok) throw Error('answer ' + r.status); list(await r.json()); } catch (e) { $('list').textContent = '読めません'; console.log('ONLINE scores: ' + e.message); } }
const send = () => ask({method: 'POST', headers: {'content-type': 'application/json'}, body: JSON.stringify({name: $('name').value, score})}); ask(); $('send').addEventListener('submit', e => { e.preventDefault(); send(); });
const news = new EventSource(SERVER + '/news'); let hide = 0; news.onmessage = e => { const s = JSON.parse(e.data); $('news').textContent = `${s.name} さんが ${s.score} 個の記録`; $('news').hidden = false; clearTimeout(hide); hide = setTimeout(() => { $('news').hidden = true; }, 3000); ask(); };

const down = new Set(); addEventListener('keydown', e => { if (e.target !== $('name')) down.add(e.code); }); addEventListener('keyup', e => down.delete(e.code)); addEventListener('blur', () => down.clear());
const held = (a, b) => down.has(a) || down.has(b) ? 1 : 0, way = new THREE.Vector3(); let last = null, wait = 0, frames = 0;
renderer.setAnimationLoop(now => {
  const dt = last === null ? 1 / 60 : Math.min(.1, (now - last) / 1000); last = now;
  if (bot) way.subVectors(nut.position, at); else way.set(held('KeyD', 'ArrowRight') - held('KeyA', 'ArrowLeft'), 0, held('KeyS', 'ArrowDown') - held('KeyW', 'ArrowUp')); way.y = 0; if (way.lengthSq() > .001) at.addScaledVector(way.normalize(), 4 * dt); if (at.length() > 8.6) at.setLength(8.6); mine.position.copy(at);
  if (Math.hypot(at.x - nut.position.x, at.z - nut.position.z) < .6) { score++; place(); show(); if (bot && score % 3 === 0) send(); }
  for (const o of others.values()) o.mesh.position.lerp(o.to, 1 - Math.exp(-12 * dt)); // twenty times a second from the server, smooth here
  if ((wait -= dt) <= 0 && socket.readyState === WebSocket.OPEN) { wait = .05; socket.send(JSON.stringify({at: at.toArray().map(v => Math.round(v * 100) / 100)})); }
  renderer.render(scene, camera); if (++frames % 120 === 0) console.log(`ONLINE frame ${frames} me ${me} others ${others.size} score ${score} list ${$('list').children.length}`);
});
