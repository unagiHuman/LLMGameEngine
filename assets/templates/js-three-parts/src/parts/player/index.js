import * as THREE from 'three';
import {colors, sizes} from '../../look.js';
import {SPEED, LIVES, SAFE_SECONDS} from './data.js';

const WAYS = {ArrowLeft: [-1, 0], KeyA: [-1, 0], ArrowRight: [1, 0], KeyD: [1, 0], ArrowUp: [0, -1], KeyW: [0, -1], ArrowDown: [0, 1], KeyS: [0, 1]};

export function create({scene, events, uses}) {
  const body = new THREE.Mesh(new THREE.SphereGeometry(sizes.player, 32, 16), new THREE.MeshStandardMaterial({color: colors.player, roughness: 0.4}));
  body.position.y = sizes.player;
  scene.add(body);
  const held = new Set(), way = new THREE.Vector3();
  let lives = LIVES, safe = 0;
  const down = e => { if (WAYS[e.code]) held.add(e.code); }, up = e => held.delete(e.code), away = () => held.clear();
  window.addEventListener('keydown', down);
  window.addEventListener('keyup', up);
  window.addEventListener('blur', away);
  events.on('hit', () => { if (safe <= 0 && lives > 0) { lives--; safe = SAFE_SECONDS; } });
  return {
    position: body.position,
    get lives() { return lives; },
    update(seconds) {
      safe = Math.max(0, safe - seconds);
      way.set(0, 0, 0);
      if (lives > 0) for (const code of held) { way.x += WAYS[code][0]; way.z += WAYS[code][1]; }
      if (way.lengthSq() > 0) body.position.addScaledVector(way.normalize(), SPEED * seconds);
      uses.world.keepInside(body.position, sizes.player);
      body.visible = safe <= 0 || Math.floor(safe * 10) % 2 === 0; // it blinks while it cannot be hit
    },
    save() { return {place: body.position.toArray(), lives}; },
    load(data) { body.position.fromArray(data.place); lives = data.lives; safe = 0; },
    dispose() {
      window.removeEventListener('keydown', down);
      window.removeEventListener('keyup', up);
      window.removeEventListener('blur', away);
      scene.remove(body); body.geometry.dispose(); body.material.dispose();
    },
  };
}
