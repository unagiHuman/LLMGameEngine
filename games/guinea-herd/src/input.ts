import type {EcsBridge} from '../js/engine/ecs.js';
import type {follow} from './camera.ts';
import type {hud as makeHud} from './hud.ts';

export function bind(ecs: EcsBridge, rig: ReturnType<typeof follow>, hud: ReturnType<typeof makeHud>, demo: boolean) {
  const held = new Set<string>();
  let drag = false, x: number, y: number;
  function drive(toggle = 0) {
    if (demo) return;
    const right = +held.has('KeyD') - +held.has('KeyA');
    const back = +held.has('KeyS') - +held.has('KeyW');
    const norm = Math.hypot(right, back) || 1;
    const c = Math.cos(rig.yaw) / norm, s = Math.sin(rig.yaw) / norm;
    ecs.request('drive', right*c + back*s, back*c - right*s, toggle);
  }
  const code = (e: KeyboardEvent) => e.code || (e.key === ' ' ? 'Space' : 'Key' + e.key.toUpperCase());
  window.addEventListener('keydown', e => {
    const k = code(e);
    if (held.has(k)) return;
    held.add(k);
    if (k === 'KeyH') hud.toggle();
    else drive(k === 'Space' ? 1 : 0);
  });
  window.addEventListener('keyup', e => { held.delete(code(e)); drive(); });
  window.addEventListener('blur', () => { held.clear(); drag = false; drive(); });
  window.addEventListener('contextmenu', e => e.preventDefault());
  window.addEventListener('pointerdown', e => {
    if (e.button === 2) { drag = true; x = e.clientX; y = e.clientY; }
  });
  window.addEventListener('pointermove', e => {
    if (!drag) return;
    rig.yaw -= (e.clientX-x) * .006;
    rig.pitch = Math.min(1.48, Math.max(.10, rig.pitch + (e.clientY-y)*.005));
    x = e.clientX; y = e.clientY;
    if (held.size) drive();
  });
  window.addEventListener('pointerup', () => { drag = false; });
  window.addEventListener('wheel', e => {
    rig.zoom = Math.min(10, Math.max(.045, rig.zoom * Math.exp(Math.sign(e.deltaY)*.15)));
  });
  drive();
}
