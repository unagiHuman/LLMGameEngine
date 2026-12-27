import * as THREE from 'three';
import {colors, sizes} from '../../look.js';
import {FIRST, MOST, EVERY_SECONDS, SPEED} from './data.js';

export function create({scene, events, random, uses}) {
  const geometry = new THREE.SphereGeometry(sizes.enemy, 24, 12), material = new THREE.MeshStandardMaterial({color: colors.danger, roughness: 0.5});
  const {world, player} = uses, balls = [], way = new THREE.Vector3(), touch = sizes.enemy + sizes.player;
  let next = EVERY_SECONDS;
  const place = (x, z, speed) => {
    const mesh = new THREE.Mesh(geometry, material);
    mesh.position.set(x, sizes.enemy, z);
    scene.add(mesh); balls.push({mesh, speed});
  };
  const add = () => { // on a random edge
    const along = (2 * random() - 1) * world.half, side = random() < 0.5 ? -world.half : world.half, turn = random() < 0.5;
    place(turn ? along : side, turn ? side : along, SPEED * (0.8 + 0.4 * random()));
  };
  const clear = () => { for (const b of balls.splice(0)) scene.remove(b.mesh); };
  for (let i = 0; i < FIRST; i++) add();
  return {
    get count() { return balls.length; },
    update(seconds) {
      if (player.lives <= 0) return;
      next -= seconds;
      if (next <= 0 && balls.length < MOST) { next += EVERY_SECONDS; add(); }
      for (const b of balls) {
        way.subVectors(player.position, b.mesh.position).setY(0);
        const far = way.length();
        if (far > 1e-6) b.mesh.position.addScaledVector(way, Math.min(1, b.speed * seconds / far));
        for (const o of balls) if (o !== b) { // they do not roll into each other
          way.subVectors(b.mesh.position, o.mesh.position).setY(0);
          const gap = 2 * sizes.enemy - way.length();
          if (gap > 0) b.mesh.position.addScaledVector(way.normalize(), gap / 2);
        }
        world.keepInside(b.mesh.position, sizes.enemy);
        if (far < touch) events.tell('hit', {from: b.mesh.position.clone()});
      }
    },
    save() { return {next, balls: balls.map(b => [b.mesh.position.x, b.mesh.position.z, b.speed])}; },
    load(data) { clear(); next = data.next; for (const [x, z, speed] of data.balls) place(x, z, speed); },
    dispose() { clear(); geometry.dispose(); material.dispose(); },
  };
}
