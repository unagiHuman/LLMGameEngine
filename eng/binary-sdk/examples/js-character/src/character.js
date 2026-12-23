// Character movement on a static level: walking, running, jumping, slopes, steps, sliding along walls.
// Plain three.js: no page, no renderer. The level does not move:
//   const world = new LevelOctree().fromGraphNode(levelGroup);
//   const character = new Character(world, new THREE.Vector3(0, 0, 0));
//   each frame: character.update(seconds, {x, z, run});   mesh.position.copy(character.position);
import {Vector3} from 'three';
import {Capsule} from 'three/addons/math/Capsule.js';
import {Octree} from 'three/addons/math/Octree.js';

export const defaults = {
  height: 1.7, radius: 0.35,         // m
  walkSpeed: 3, runSpeed: 6,         // m/s
  acceleration: 30, airControl: 8,   // m/s^2, on the ground and in the air
  gravity: 22, maxFallSpeed: 30,     // m/s^2, m/s
  jumpHeight: 1.2,                   // m
  jumpGrace: 0.1,                    // s: a jump still counts this long after leaving the ground, or before landing
  maxSlope: 45,                      // degrees: walkable up to here, slides down above
  stepHeight: 0.3,                   // m: walked up without a jump
  snap: 0.3,                         // m: kept on the ground when it drops by no more than this
  respawnBelow: -20,                 // m: falling below this height goes back to the last safe place
};
const STEP = 1 / 60, MAX_STEPS = 5;  // the simulation always moves in 1/60 s steps; a slow frame does at most 5
const TOUCH = 0.001;                 // m: contacts shallower than this are touching, not blocked

/** three.js' Octree with two of its (r174) traps avoided: a flat top of the level can be lost to rounding, and more than
 * eight triangles on one spot (boxes with sides in the same plane) are split until the memory is full. */
export class LevelOctree extends Octree {
  build() {
    this.calcBox();
    this.box.max.addScalar(0.01);
    this.split(8);                     // 8 of the 16 levels: cells of 0.4 m in a level of 100 m
    return this;
  }
}

export class Character {
  constructor(world, position = new Vector3(), settings = {}) {
    this.world = world;
    this.settings = {...defaults, ...settings};
    this.position = position.clone();  // the feet, between the last two steps: draw this one
    this.velocity = new Vector3();
    this.grounded = false;
    this.capsule = new Capsule();
    this.near = [];
    this.time = 0;
    this.teleport(position);
  }

  teleport(position) {
    this.feet = position.clone();
    this.previous = position.clone();
    this.position.copy(position);
    this.velocity.set(0, 0, 0);
    this.grounded = false;
    this.floor = position.y;           // the height of the ground last stood on: steps are measured from it
    this.safe = [position.clone(), position.clone()];
    this.safeTime = this.sinceGround = this.sinceJump = Infinity;
  }

  jump() { this.sinceJump = 0; }

  /** seconds: the frame's time. wish: the direction to go on the ground plane, length 0..1. */
  update(seconds, {x = 0, z = 0, run = false} = {}) {
    this.time = Math.min(this.time + seconds, MAX_STEPS * STEP);
    while (this.time > STEP - 1e-9) {
      this.time -= STEP;
      this.previous.copy(this.feet);
      this.step(x, z, run);
    }
    this.position.lerpVectors(this.previous, this.feet, Math.max(0, this.time / STEP));
  }

  step(x, z, run) {
    const s = this.settings, v = this.velocity;
    // Towards the wished speed; a diagonal is not faster.
    const speed = (run ? s.runSpeed : s.walkSpeed) / Math.max(1, Math.hypot(x, z));
    const dx = x * speed - v.x, dz = z * speed - v.z, change = Math.hypot(dx, dz);
    const most = (this.grounded ? s.acceleration : s.airControl) * STEP, part = change > most ? most / change : 1;
    v.x += dx * part; v.z += dz * part;

    this.sinceGround = this.grounded ? 0 : this.sinceGround + STEP;
    if (this.sinceJump <= s.jumpGrace + 1e-9 && this.sinceGround <= s.jumpGrace + 1e-9) {
      v.y = Math.sqrt(2 * s.gravity * s.jumpHeight);
      this.grounded = false;
      this.sinceJump = this.sinceGround = Infinity;
    }
    this.sinceJump += STEP;

    // No move is longer than half the radius: nothing is jumped over.
    const count = Math.ceil(Math.max(Math.hypot(v.x, v.z), this.grounded ? 0 : Math.abs(v.y)) * STEP / (s.radius / 2)) || 1;
    for (let i = 0; i < count; i++) this.grounded ? this.walk(STEP / count) : this.fly(STEP / count);

    // The place to come back to: solid ground, a moment ago.
    this.safeTime += STEP;
    if (this.grounded && this.feet.y === this.floorAt && this.safeTime > 0.5) {
      this.safe = [this.safe[1], this.feet.clone()]; this.safeTime = 0;
    }
    if (this.feet.y < s.respawnBelow) this.teleport(this.safe[0]);
  }

  // On the ground: go sideways, then find the height there, from a step up to a snap down.
  walk(dt) {
    const {feet, velocity: v} = this;
    const target = new Vector3(feet.x + v.x * dt, feet.y, feet.z + v.z * dt);
    this.collect(feet, Math.hypot(v.x, v.z) * dt);
    for (let i = 0; i < 6; i++) {
      const ground = this.support(target);
      if (ground === 'none') { feet.copy(target); v.y = 0; this.grounded = false; return; }
      if (ground !== 'blocked') { feet.copy(target); feet.y = ground; return; }
      const wall = this.wall(target);
      if (!wall) break;
      target.x += wall.x * wall.push; target.z += wall.z * wall.push;
      const into = v.x * wall.x + v.z * wall.z;
      if (into < 0) { v.x -= into * wall.x; v.z -= into * wall.z; }
    }
    // A corner with no way out: stay. If the ground here is not walkable either, fall (and slide).
    v.x = v.z = 0;
    const ground = this.support(feet);
    if (ground === 'none' || ground === 'blocked') { v.y = 0; this.grounded = false; } else feet.y = ground;
  }

  // The height to stand at over p, 'none' (nothing within reach below) or 'blocked' (a wall, a high step, a steep slope).
  support(p) {
    const s = this.settings, slope = this.walkable();
    let free = null;
    for (const up of [s.stepHeight, s.stepHeight / 3, 0.02, 0])  // less of a rise under a low ceiling
      if (!this.blocked(p, p.y + up)) { free = p.y + up; break; }
    if (free === null) return 'blocked';
    let low = p.y - s.snap;
    if (!this.blocked(p, low)) return 'none';
    while (free - low > TOUCH / 4) { const middle = (free + low) / 2; if (this.blocked(p, middle)) low = middle; else free = middle; }
    let level = -1, height = Infinity;
    for (const c of this.contacts(p, low - TOUCH)) {
      if (c.normal.y <= 0 || c.face < slope) continue;           // a wall or too steep: does not carry
      if (c.normal.y > level) level = c.normal.y;
      height = Math.min(height, c.point.y);
    }
    if (level < 0) return 'blocked';
    // Beside an edge the capsule rolls up over it: only when the edge is no higher than a step from the ground.
    if (level >= slope) { this.floor = height; this.floorAt = free; }
    else if (height > this.floor + s.stepHeight + 2 * TOUCH) return 'blocked';
    return free;
  }

  // What stops the character at p: the horizontal direction away from it and how far to go.
  wall(p) {
    const slope = this.walkable();
    let best = null;
    for (const c of this.contacts(p, p.y + 0.02)) {
      const flat = Math.hypot(c.normal.x, c.normal.z);
      if (flat < 1e-3 || (c.face >= slope && c.normal.y >= slope)) continue;
      const push = c.depth / flat;
      if (!best || push > best.push) best = {x: c.normal.x / flat, z: c.normal.z / flat, push};
    }
    if (best) best.push += TOUCH / 10;
    return best;
  }

  // In the air: move, push out of what was hit, lose the speed into it. Too steep a slope is slid down here.
  fly(dt) {
    const s = this.settings, {feet, velocity: v} = this, slope = this.walkable();
    this.collect(feet, v.length() * dt + s.gravity * dt * dt);
    feet.x += v.x * dt; feet.z += v.z * dt; feet.y += v.y * dt - s.gravity * dt * dt / 2;
    v.y = Math.max(v.y - s.gravity * dt, -s.maxFallSpeed);
    for (let i = 0; i < 6; i++) {
      let deepest = null;
      for (const c of this.contacts(feet, feet.y)) if (!deepest || c.depth > deepest.depth) deepest = c;
      if (!deepest || deepest.depth < TOUCH / 10) break;
      const n = deepest.normal;
      feet.addScaledVector(n, deepest.depth);
      if (v.y <= 0 && n.y >= slope && deepest.face >= slope) {
        this.grounded = true; v.y = 0; this.floor = deepest.point.y; return;
      }
      const into = v.dot(n);
      if (into < 0) v.addScaledVector(n, -into);
    }
  }

  // The level's triangles within reach of this move: asked once, tested often.
  collect(p, move) {
    const s = this.settings;
    this.place(p, p.y);
    this.capsule.start.y -= s.snap + move; this.capsule.end.y += s.stepHeight + move;
    this.capsule.radius = s.radius + 2 * move + 0.05;
    this.near.length = 0;
    this.world.getCapsuleTriangles(this.capsule, this.near);
  }
  place(p, y) {
    const {radius, height} = this.settings;
    this.capsule.start.set(p.x, y + radius, p.z); this.capsule.end.set(p.x, y + height - radius, p.z);
    this.capsule.radius = radius;
  }
  walkable() { return Math.cos(this.settings.maxSlope * Math.PI / 180) - 1e-3; }   // the smallest upward part of a normal

  contacts(p, y) {
    this.place(p, y);
    return this.near.map(triangle => touch(this.capsule, triangle)).filter(c => c);
  }
  blocked(p, y) {
    this.place(p, y);
    return this.near.some(triangle => touch(this.capsule, triangle)?.depth > TOUCH);
  }
}

// Where an upright capsule touches a triangle: the nearest point, the direction from it, how deep, and how level the triangle
// is (face, 0..1). null: apart. (Octree.triangleCapsuleIntersect gives a point on the axis, and the first edge it finds.)
const face = new Vector3(), on = new Vector3(), at = new Vector3(), side = new Vector3(), toEdge = new Vector3();
function touch({start, end, radius}, triangle) {
  triangle.getNormal(face);
  const level = Math.abs(face.y), low = at.subVectors(start, triangle.a).dot(face), high = at.subVectors(end, triangle.a).dot(face);
  if (Math.min(low, high) > radius || Math.max(low, high) < -radius) return null;
  if (low * high < 0) {                                        // the axis goes through: out on the triangle's front
    at.lerpVectors(start, end, low / (low - high));
    if (triangle.containsPoint(at)) return {normal: face.clone(), point: at.clone(), depth: radius - Math.min(low, high), face: level};
  }
  let nearest = radius * radius, normal = null, point = null;
  const test = (axisY, p) => {
    at.set(start.x, axisY, start.z).sub(p);
    const d = at.lengthSq();
    if (d < nearest && d > 1e-12) { nearest = d; (normal ??= new Vector3()).copy(at); (point ??= new Vector3()).copy(p); }
  };
  test(start.y, triangle.closestPointToPoint(start, on));
  test(end.y, triangle.closestPointToPoint(end, on));
  for (const [a, b] of [[triangle.a, triangle.b], [triangle.b, triangle.c], [triangle.c, triangle.a]]) {
    // The edge's point nearest to the axis' line; the axis' ends are tested above.
    side.subVectors(b, a); toEdge.subVectors(start, a);
    const flat = side.x * side.x + side.z * side.z;
    if (flat > 1e-12) on.copy(a).addScaledVector(side, Math.min(1, Math.max(0, (toEdge.x * side.x + toEdge.z * side.z) / flat)));
    else on.copy(a).setY(Math.min(Math.max(a.y, b.y), Math.max(Math.min(a.y, b.y), start.y)));
    test(Math.min(end.y, Math.max(start.y, on.y)), on);
  }
  if (!normal) return null;
  const distance = Math.sqrt(nearest);
  return {normal: normal.divideScalar(distance), point, depth: radius - distance, face: level};
}
