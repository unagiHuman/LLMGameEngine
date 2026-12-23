// The body answers to what is around it: feet stand on steps and slopes, head and chest look at a point, the body leans into
// starts, stops and curves. On top of the clips of model.js. The numbers are an ECS table (pose-systems.js): this file fills it from
// the bones and the level, runs its systems, and gives the bones the result.
//   const poses = new Poses();   poses.add(model);   each frame, after the characters: poses.update(dt)   (it calls model.update)
//   model.look = new THREE.Vector3(...);   null: straight ahead
import {Matrix4, Quaternion, Ray, Vector3} from 'three';
import {PoseSystems} from './pose-systems.js';

export const defaults = {
  settle: 0.045, bodySettle: 0.08,    // s: a foot (the body) has made two thirds of a step's height after this time
  stayLow: 0.5,                      // s: and comes up again this slowly, so that it does not bob on a slope
  maxDrop: 0.35,                     // m: the body goes down by no more than this for a low foot
  toe: 0.16, heel: 0.06,             // m, from the ankle: the sole, which looks for a place on one step
  shiftMost: 0.12, shiftTime: 0.04,  // m forward or back from where the clip puts the foot; s
  ahead: 0.04,                       // s: a foot in motion rises this long before it comes to a step
  leanMost: 0.16, leanGain: 0.25, leanTime: 0.15,          // radians; part of the lean that would balance; s
  lookSide: 1.2, lookUp: 0.6, lookBehind: 2, lookTime: 0.18,   // radians: as far as it turns; not at what is further round; s
};
// For another model: the names of its bones. thigh, shin and foot hang on each other, and the thighs on the hips.
export const bones = {hips: 'hips', chest: 'chest', neck: 'neck', head: 'head', thigh: ['thighL', 'thighR'], shin: ['shinL', 'shinR'], foot: ['footL', 'footR']};

const matrix = new Matrix4(), point = new Vector3(), scale = new Vector3(), turn = new Quaternion(), ray = new Ray(), down = new Vector3(0, -1, 0), found = [];

export class Poses {
  constructor({capacity = 64, ...settings} = {}) {
    this.settings = {...defaults, ...settings};
    this.systems = new PoseSystems(capacity);
    this.rows = [];                    // the model of each row, and its bones
  }

  /** names: only what differs from `bones`. chest, neck and head may be null. */
  add(model, names = {}) {
    const {systems: t} = this, i = this.rows.length, n = {...bones, ...names}, missing = [];
    if (i === t.capacity) throw new Error(`Poses is full: new Poses({capacity: ${2 * i}}).`);
    const find = name => { const bone = name && model.object.getObjectByName(name); if (name && !bone) missing.push(name); return bone || null; };
    const hips = find(n.hips), spine = [n.chest, n.neck, n.head].map(find), legs = [0, 1].map(k => [n.thigh, n.shin, n.foot].map(pair => find(pair[k])));
    if (missing.length || !hips) {
      const all = []; model.object.traverse(node => { if (node.name) all.push(node.name); });
      throw new Error(`The model has no bone ${missing.join(', ') || 'hips'}. It has: ${all.join(', ')}. Set their names: poses.add(model, {hips: '...'}).`);
    }
    for (const leg of legs) leg.forEach((bone, k) => { if (bone.parent !== (k ? leg[k - 1] : hips)) throw new Error(`Bone ${bone.name} hangs on ${bone.parent.name}, not on ${(k ? leg[k - 1] : hips).name}: this leg cannot be bent.`); });

    // What does not change: the place of what the hips hang on, the lengths of the legs, the height of the ankles and the eyes.
    matrix.identity();
    for (let node = hips.parent; node !== model.object; node = node.parent) { node.updateMatrix(); matrix.premultiply(node.matrix); }
    matrix.premultiply(new Matrix4().makeScale(model.object.scale.x, model.object.scale.y, model.object.scale.z)).decompose(point, turn, scale);
    const size = scale.x * hips.scale.x;
    t.base.set([...point, ...turn, scale.x], i * 8);
    model.object.updateMatrixWorld(true);
    const height = bone => bone.getWorldPosition(point).y - model.object.getWorldPosition(scale).y;
    legs.forEach((leg, k) => t.bones.set([...leg.flatMap(bone => bone.position.toArray().map(v => v * size)), Math.max(0, height(leg[2]))], (i * 2 + k) * 10));
    t.eyes[i] = spine[2] ? height(spine[2]) + 0.1 : model.character.settings.height * 0.9;
    t.face.set([Math.sin(-model.settings.facing), Math.cos(-model.settings.facing)], i * 2);
    const shares = [0.3, 0.3, 0.4].map((v, k) => spine[k] ? v : 0), sum = shares.reduce((a, b) => a + b);
    t.share.set(shares.map(v => sum ? v / sum : 0), i * 3);
    // The bones between two of the spine: their turns are gathered on the way.
    const between = spine.map((bone, k) => { const way = []; if (bone) for (let node = bone.parent; node && node !== hips && !spine.slice(0, k).includes(node); node = node.parent) way.unshift(node); return way; });
    const row = {model, hips, spine, legs, between, own: [hips, ...spine.filter(bone => bone), ...legs.flat()], place: hips.position.clone(), turns: []};
    row.turns = row.own.map(bone => bone.quaternion.clone());
    this.clear(i);
    this.rows.push(row); t.count = this.rows.length;
    return model;
  }

  remove(model) {
    const i = this.rows.findIndex(row => row.model === model), {systems: t} = this, last = this.rows.length - 1;
    if (i < 0) return;
    this.restore(this.rows[i]);
    this.rows[i] = this.rows[last]; this.rows.pop(); t.count = last;       // the last row fills the gap
    for (const column of Object.values(t)) if (ArrayBuffer.isView(column) && column !== t.owner) { const size = column.length / t.capacity; column.copyWithin(i * size, last * size, (last + 1) * size); }
  }
  clear(i) { const {systems: t} = this; for (const c of [t.on, t.drop, t.need, t.high, t.climb, t.lagX, t.lagZ, t.lookYaw, t.lookPitch]) c[i] = 0; for (const c of [t.was, t.late, t.offset, t.shift, t.want, t.tiltX, t.tiltZ]) c[2 * i] = c[2 * i + 1] = 0; }

  // The mixer writes a bone only when its clip's value changes: it must find what it wrote last, not what was made of it.
  restore({hips, own, place, turns}) { hips.position.copy(place); for (let k = 0; k < own.length; k++) own[k].quaternion.copy(turns[k]); }

  update(dt) {
    const {systems: t, rows, settings} = this;
    for (let i = 0; i < rows.length; i++) { this.restore(rows[i]); rows[i].model.update(dt); this.gather(rows[i], i); }
    t.reach(dt, settings);
    for (let i = 0; i < rows.length; i++) if (t.grounded[i]) for (let k = 2 * i; k < 2 * i + 2; k++) this.ground(rows[i].model.character, k);
    t.solve(dt, settings);
    for (let i = 0; i < rows.length; i++) this.apply(rows[i], i);
  }

  gather(row, i) {
    const {systems: t} = this, {model, hips, spine, legs, between, own, place, turns} = row, {character} = model, {position, velocity} = character;
    place.copy(hips.position); for (let k = 0; k < own.length; k++) turns[k].copy(own[k].quaternion);
    position.toArray(t.place, i * 3);
    t.turn[i * 2] = Math.sin(model.object.rotation.y); t.turn[i * 2 + 1] = Math.cos(model.object.rotation.y);
    t.speed[i * 2] = velocity.x; t.speed[i * 2 + 1] = velocity.z;
    t.grounded[i] = character.grounded ? 1 : 0; t.rise[i] = character.ground.y;
    if (model.look) model.look.toArray(t.look, i * 4);
    t.look[i * 4 + 3] = model.look ? 1 : 0;
    hips.position.toArray(t.hips, i * 7); hips.quaternion.toArray(t.hips, i * 7 + 3);
    for (let k = 0; k < 3; k++) {
      turn.identity(); for (const node of between[k]) turn.multiply(node.quaternion);
      turn.toArray(t.spine, i * 24 + k * 8);
      (spine[k]?.quaternion ?? turn.identity()).toArray(t.spine, i * 24 + k * 8 + 4);
    }
    for (let k = 0; k < 2; k++) for (let j = 0; j < 3; j++) legs[k][j].quaternion.toArray(t.clip, (i * 2 + k) * 12 + j * 4);
  }

  apply({hips, spine, legs}, i) {
    const {systems: t} = this;
    hips.position.fromArray(t.hipsOut, i * 7); hips.quaternion.fromArray(t.hipsOut, i * 7 + 3);
    for (let k = 0; k < 3; k++) spine[k]?.quaternion.fromArray(t.spineOut, i * 12 + k * 4);
    for (let k = 0; k < 2; k++) for (let j = 0; j < 3; j++) legs[k][j].quaternion.fromArray(t.legOut, (i * 2 + k) * 12 + j * 4);
  }

  // The ground for one foot: under its ankle, or a step that its toes are over, or soon will be. Each is a plane, taken at the ankle.
  ground(character, k) {
    const {systems: {hit, foot, shift, want, ankle, bones}, settings: {toe, heel, shiftMost}} = this, f = k * 6, x = foot[f], z = foot[f + 1];
    const {stepHeight} = character.settings, root = character.position.y, top = root + stepHeight + 0.15, none = root - stepHeight - 0.3;
    let best = none, most = none;      // most: the highest ground met; a plane that falls away does not lift the foot over it
    hit[k * 5 + 4] = 0;
    for (let end = 0; end < 3; end++) {
      const px = foot[f + end * 2], pz = foot[f + end * 2 + 1];
      if (end === 2 && Math.hypot(px - foot[f + 2], pz - foot[f + 3]) < 0.02) break;
      if (!probe(character, px, pz, top, none)) continue;
      most = Math.max(most, under.y);
      const at = Math.min(most, planeAt(px, pz, x, z));
      if (at <= best) continue;
      best = at; hit[k * 5] = at; hit[k * 5 + 1] = under.nx; hit[k * 5 + 2] = under.ny; hit[k * 5 + 3] = under.nz; hit[k * 5 + 4] = 1;
    }
    // A place for the whole sole on one step, forward or back from where the clip puts it: the nearest one, and rather the one chosen before.
    const ax = (foot[f + 2] - x) / toe, az = (foot[f + 3] - z) / toe, now = shift[k], old = want[k];
    const fits = by => {                 // heel, ankle and toes on one plane
      let first = null;
      for (const along of [-heel, 0, toe]) {
        const px = x + ax * (by - now + along), pz = z + az * (by - now + along);
        if (!probe(character, px, pz, top, none)) return false;
        const at = planeAt(px, pz, x, z);
        if (Math.abs(at - (first ??= at)) > 0.04) return false;
      }
      return true;
    };
    let cost = Infinity, whole = fits(0); want[k] = 0;
    if (!whole) for (let n = -4; n <= 4; n++) {
      const by = n * shiftMost / 4, c = Math.abs(by) + Math.abs(by - old);
      if (n && c < cost && fits(by)) { cost = c; want[k] = by; whole = true; }
    }
    // A foot that is about to stand, or stands, is on that step, also while its toes are still a little over the next one.
    if (whole && Math.abs(want[k] - now) < 0.035 && ankle[k * 7 + 1] - bones[k * 10 + 9] < 0.03 && probe(character, x + ax * (want[k] - now), z + az * (want[k] - now), top, none)) {
      hit[k * 5] = planeAt(x + ax * (want[k] - now), z + az * (want[k] - now), x, z); hit[k * 5 + 1] = under.nx; hit[k * 5 + 2] = under.ny; hit[k * 5 + 3] = under.nz; hit[k * 5 + 4] = 1;
    }
  }
}

// The highest walkable ground between `none` and `top` at a place: its height and normal in `under`.
const under = {y: 0, nx: 0, ny: 1, nz: 0};
const planeAt = (px, pz, x, z) => under.y + (under.nx * (px - x) + under.nz * (pz - z)) / under.ny;    // that plane's height at x, z
function probe(character, px, pz, top, none) {
  const slope = character.walkable();
  found.length = 0;
  character.world.getRayTriangles(ray.set(point.set(px, top, pz), down), found);
  for (const mover of character.movers) if (px > mover.box.min.x && px < mover.box.max.x && pz > mover.box.min.z && pz < mover.box.max.z) found.push(...mover.triangles);
  under.y = none;
  for (const {a, b, c} of found) {
    const ux = b.x - a.x, uy = b.y - a.y, uz = b.z - a.z, vx = c.x - a.x, vy = c.y - a.y, vz = c.z - a.z, up = uz * vx - ux * vz;   // twice its area from above; its front is up
    if (up < 1e-9) continue;
    const wx = px - a.x, wz = pz - a.z, s = (wz * vx - wx * vz) / up, r = (uz * wx - ux * wz) / up;
    if (s < -1e-6 || r < -1e-6 || s + r > 1 + 1e-6) continue;
    const y = a.y + uy * s + vy * r;
    if (y <= under.y || y > top) continue;
    const fx = uy * vz - uz * vy, fz = ux * vy - uy * vx, size = Math.hypot(fx, up, fz);
    if (up / size < slope) continue;
    under.y = y; under.nx = fx / size; under.ny = up / size; under.nz = fz / size;
  }
  return under.y > none;
}
