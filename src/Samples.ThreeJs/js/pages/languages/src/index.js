// One screen and its options in seven languages (js/engine/language.js). ?lang=de, ?hash: what every key gives, as one number.
import * as THREE from 'three';
import {Language, misfits} from '../js/engine/language.js';
import {texts} from './texts.js';

const language = new Language(texts, {name: 'languages'}), {t} = language, $ = id => document.getElementById(id);
let found = 0; const show = () => language.put($('score'), 'found', {n: found, all: 1200, name: 'Mia'}); show();
$('open').onclick = () => { $('menu').hidden = true; $('options').hidden = false; };
$('start').onclick = () => { $('menu').hidden = true; };
const names = () => { $('names').replaceChildren(...language.list.map(l => { const b = document.createElement('button'); b.lang = l.code; b.textContent = l.name; b.className = l.current ? 'now' : ''; b.onclick = () => language.use(l.code); return b; })); };
language.onChange(names); names();

const renderer = new THREE.WebGLRenderer({antialias: true}); renderer.setSize(innerWidth, innerHeight); document.body.append(renderer.domElement);
const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(45, innerWidth / innerHeight, .1, 50); scene.background = new THREE.Color(0x2f6f8f); camera.position.z = 8; scene.add(new THREE.HemisphereLight(0xffffff, 0x806040, 3));
const shells = Array.from({length: 24}, (_, i) => { const m = new THREE.Mesh(new THREE.ConeGeometry(.35, .5, 9), new THREE.MeshStandardMaterial({color: 0xffc9a0, flatShading: true})); m.position.set((i % 8 - 3.5) * 1.3, (Math.floor(i / 8) - 1) * 2, 0); m.rotation.set(i, i * 2, 0); scene.add(m); return m; });
let frame = 0; renderer.setAnimationLoop(() => {
  if (++frame === 5) { found = 3; show(); }
  if (frame === 12 && !location.search.includes('language-check')) {
    const lines = []; for (const c of language.codes) { language.use(c); for (const n of [0, 1, 2, 5, 21, 1100]) lines.push(t('found', {n, all: 1200, name: 'Mia'})); lines.push(t('menu.start'), $('open').textContent, $('score').textContent, document.documentElement.dir, misfits().length); }
    let h = 0; for (const c of lines.join('|')) h = Math.imul(h, 31) + c.codePointAt(0) >>> 0; console.log(`LANGUAGES ${h.toString(16)} ${lines.length} texts`); language.use(new URLSearchParams(location.search).get('lang') ?? 'en');
  }
  for (const m of shells) m.rotation.y += .01; renderer.render(scene, camera); if (frame === 30) globalThis.__done = true;
});
