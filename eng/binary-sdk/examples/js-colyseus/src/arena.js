// What the server and every player share: the state, the inputs, and one step of movement.
import {schema, t} from '@colyseus/schema';

export const Input = schema({x: t.int8(), z: t.int8(), aim: t.float32(), fire: t.boolean()}, 'Input');
export const Player = schema({x: t.float32(), z: t.float32(), vx: t.float32(), vz: t.float32(), aim: t.float32(), life: t.int8(), score: t.int16()}, 'Player');
export const State = schema({players: t.map(Player)}, 'State');

export const SIZE = 12, LIFE = 5, SPEED = 6, RADIUS = .5;
export const walls = [{x: 0, z: 0, w: 4, d: 1.2}, {x: -6, z: 5, w: 1.2, d: 5}, {x: 6, z: -5, w: 1.2, d: 5}, {x: 6, z: 6, w: 3, d: 1.2}, {x: -6, z: -6, w: 3, d: 1.2}];

const blocked = (x, z) => Math.abs(x) > SIZE - RADIUS || Math.abs(z) > SIZE - RADIUS || walls.some(b => Math.abs(x - b.x) < b.w / 2 + RADIUS && Math.abs(z - b.z) < b.d / 2 + RADIUS);

export function move(p, input, dt) {
  const k = 1 - Math.exp(-14 * dt), length = Math.hypot(input.x, input.z) || 1;
  p.vx += (input.x / length * SPEED - p.vx) * k;
  p.vz += (input.z / length * SPEED - p.vz) * k;
  const x = p.x + p.vx * dt, z = p.z + p.vz * dt;
  if (blocked(x, p.z)) p.vx = 0; else p.x = x;
  if (blocked(p.x, z)) p.vz = 0; else p.z = z;
}

/** How far a shot from (x, z) flies before a wall stops it. */
export function reach(x, z, aim) {
  const dx = Math.cos(aim), dz = Math.sin(aim);
  let d = 0;
  while (d < SIZE * 3) {
    d += .1;
    const px = x + dx * d, pz = z + dz * d;
    if (Math.abs(px) > SIZE || Math.abs(pz) > SIZE || walls.some(b => Math.abs(px - b.x) < b.w / 2 && Math.abs(pz - b.z) < b.d / 2)) break;
  }
  return d;
}

/** The distance at which that shot meets somebody at (tx, tz), or Infinity. */
export function meets(x, z, aim, tx, tz) {
  const dx = Math.cos(aim), dz = Math.sin(aim), along = (tx - x) * dx + (tz - z) * dz;
  return along > 0 && Math.abs((tz - z) * dx - (tx - x) * dz) < RADIUS ? along : Infinity;
}
