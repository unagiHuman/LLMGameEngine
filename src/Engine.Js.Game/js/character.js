// Someone who walks, runs and jumps through the level: slopes, steps, walls, floors that move, boxes that can be pushed, pulled and stood on. Plain three.js.
//   import {Character} from '../js/engine/character.js';
//   const hero = new Character(gltf.scene, {level, physics: world});      // level: a group or the scene. physics: a world of cannon-es, if there is one
//   each frame, after the game has moved its lifts and after world.step():  hero.update(seconds, {x, z, run});
//   hero.jump();   hero.grab();   anim.update(seconds, hero.values);
// Nothing is to be told about lifts, turntables and doors: a mesh of the level that moves carries and pushes who is there.
// Nor about edges and water: in the air he takes hold of an edge he goes towards and pulls himself up, in deep water he swims. ladder.userData.climb = true: he climbs it.
// Walker is the walking alone, without a model, on an Octree of three.js (examples/js-character).
import {Box3, EventDispatcher, Matrix4, Quaternion, Triangle, Vector3} from 'three';
import {Capsule} from 'three/addons/math/Capsule.js';
import {Octree} from 'three/addons/math/Octree.js';

export const defaults = {
  height: 1.7, radius: 0.35,         // m
  walkSpeed: 3, runSpeed: 6,         // m/s
  acceleration: 30, airControl: 8,   // m/s^2, on the ground and in the air
  gravity: 22, maxFallSpeed: 30,     // m/s^2, m/s
  jumpHeight: 1.2, jumpMin: 0.4,     // m: with the button held, and let go at once (releaseJump)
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

/** A lift, moving platform or door: a mesh (or group) that the game moves and turns as it likes, before the characters' update.
 * Use few triangles (boxes). It must not move by more than a character's radius in one frame. */
export class Mover {
  constructor(object) {
    this.object = object;
    this.matrix = new Matrix4();       // the place the triangles are at
    this.local = []; this.triangles = [];
    object.updateWorldMatrix(true, true);
    const inverse = object.matrixWorld.clone().invert(), toObject = new Matrix4();
    object.traverse(mesh => {
      if (!mesh.isMesh) return;
      toObject.multiplyMatrices(inverse, mesh.matrixWorld);
      const {index, attributes: {position}} = mesh.geometry;
      for (let i = 0; i + 2 < (index ?? position).count; i += 3) {
        const [a, b, c] = [i, i + 1, i + 2].map(k => new Vector3().fromBufferAttribute(position, index ? index.getX(k) : k).applyMatrix4(toObject));
        this.local.push([a, b, c]); this.triangles.push(Object.assign(new Triangle(), {mover: this}));
      }
    });
    this.box = new Box3();
    this.place();
  }
  refresh() {
    this.object.updateWorldMatrix(true, false);
    if (!this.matrix.equals(this.object.matrixWorld)) this.place();
  }
  place() {
    this.matrix.copy(this.object.matrixWorld);
    this.box.makeEmpty();
    this.local.forEach((corners, i) => ['a', 'b', 'c'].forEach((k, n) => this.box.expandByPoint(this.triangles[i][k].copy(corners[n]).applyMatrix4(this.matrix))));
  }
}

/** Events (addEventListener): 'jump'; 'land' with {speed, fall}: m/s downwards and m from the highest point; 'crushed': between
 * a mover and something else, the character is put back to its last safe place. */
export class Walker extends EventDispatcher {
  constructor(world, position = new Vector3(), settings = {}) {
    super();
    this.world = world;
    this.movers = [];                  // Mover[]
    this.others = [];                  // Walker[]: not walked through. May hold this one too: one list for everybody
    this.turned = 0;                   // radians the platform under the feet turned in this frame: add it to the model's rotation.y
    this.ground = new Vector3();       // the speed of the platform stood on; on the ground `velocity` is relative to it
    this.drift = new Vector3();        // the part of it kept in the air
    this.seen = new Map();             // each mover's place at the last update, and its move since
    this.events = [];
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
    this.velocity.set(0, 0, 0); this.ground.set(0, 0, 0); this.drift.set(0, 0, 0);
    this.grounded = false;
    this.ride = null;                  // the mover stood on
    this.peak = position.y; this.squeezed = 0; this.rising = false;
    this.floor = position.y;           // the height of the ground last stood on: steps are measured from it
    this.safe = [position.clone(), position.clone()];
    this.safeTime = this.sinceGround = this.sinceJump = Infinity;
    this.held = false;
  }

  /** When the button goes down. With releaseJump() when it comes up, a short press jumps less high. */
  jump() { this.sinceJump = 0; this.held = true; }
  releaseJump() { this.held = false; }

  /** seconds: the frame's time. wish: the direction to go on the ground plane, length 0..1. */
  update(seconds, {x = 0, z = 0, run = false} = {}) {
    this.time = Math.min(this.time + seconds, MAX_STEPS * STEP);
    this.follow(seconds);
    while (this.time > STEP - 1e-9) {
      this.time -= STEP;
      this.left = Math.floor(this.time / STEP + 1e-6);         // steps still to come in this frame
      this.previous.copy(this.feet);
      this.step(x, z, run);
    }
    this.position.lerpVectors(this.previous, this.feet, Math.max(0, this.time / STEP));
    for (const event of this.events.splice(0)) this.dispatchEvent(event);
  }

  // Go along with the platform stood on, whole frames at a time: the picture shows both at the same moment.
  follow(seconds) {
    this.turned = 0;
    this.frame = seconds;
    for (const mover of this.seen.keys()) if (!this.movers.includes(mover)) this.seen.delete(mover);
    for (const mover of this.movers) {
      mover.refresh();
      const seen = this.seen.get(mover);
      let now = seen; if (!now) { this.seen.set(mover, now = {last: (mover.before ?? mover.matrix).clone(), move: new Matrix4(), moved: false}); if (!mover.before) continue; }
      now.moved = !now.last.equals(mover.matrix);
      if (!now.moved) continue;
      now.move.copy(now.last).invert().premultiply(mover.matrix);
      now.last.copy(mover.matrix);
    }
    const seen = this.grounded && this.seen.get(this.ride);
    if (!seen?.moved) return;
    const y = this.feet.y, e = seen.move.elements;
    this.feet.applyMatrix4(seen.move); this.previous.applyMatrix4(seen.move);
    this.floor += this.feet.y - y;
    this.turned = Math.atan2(e[8], e[10]);
  }

  // How fast a mover (null: the level) goes at p.
  speedOf(mover, p, out) {
    const seen = this.seen.get(mover);
    return seen?.moved && this.frame > 0 ? out.copy(p).applyMatrix4(seen.move).sub(p).divideScalar(this.frame) : out.set(0, 0, 0);
  }

  leave() {                            // the ground: its speed is kept in the air
    this.velocity.add(this.ground);
    this.drift.copy(this.ground).setY(0);
    this.feet.addScaledVector(this.drift, -this.left * STEP);  // follow() went the whole frame along; these steps go by themselves
    this.grounded = this.rising = false; this.ride = null; this.peak = this.feet.y;
  }

  step(x, z, run) {
    const s = this.settings, v = this.velocity;
    // Towards the wished speed; a diagonal is not faster.
    if (this.grounded) this.speedOf(this.ride, this.feet, this.ground);
    const drift = this.grounded ? zero : this.drift, speed = (run ? s.runSpeed : s.walkSpeed) / Math.max(1, Math.hypot(x, z));
    this.wishX = x * speed + (this.grounded ? this.ground.x : drift.x); this.wishZ = z * speed + (this.grounded ? this.ground.z : drift.z);
    const dx = x * speed + drift.x - v.x, dz = z * speed + drift.z - v.z, change = Math.hypot(dx, dz);
    const most = (this.grounded ? s.acceleration : s.airControl) * STEP, part = change > most ? most / change : 1;
    v.x += dx * part; v.z += dz * part;
    this.meetBodies?.();

    this.sinceGround = this.grounded ? 0 : this.sinceGround + STEP;
    if (this.sinceJump <= s.jumpGrace + 1e-9 && this.sinceGround <= s.jumpGrace + 1e-9) {
      if (this.grounded) this.leave();
      else this.peak = this.feet.y;
      v.y = Math.sqrt(2 * s.gravity * s.jumpHeight) + this.ground.y;
      this.rising = true; this.rise = 0;
      this.sinceJump = this.sinceGround = Infinity;
      this.events.push({type: 'jump'});
    }
    if (this.rising) {                 // let go early: only as much speed as jumpMin still needs
      const up = v.y - this.ground.y;
      if (up <= 0) this.rising = false;
      else if (!this.held) { v.y = Math.min(up, Math.sqrt(2 * s.gravity * Math.max(0.05, s.jumpMin - this.rise))) + this.ground.y; this.rising = false; }
      this.rise += up * STEP - s.gravity * STEP * STEP / 2;
    }
    this.sinceJump += STEP;

    // No move is longer than half the radius: nothing is jumped over.
    const count = Math.ceil(Math.max(Math.hypot(v.x, v.z), this.grounded ? 0 : Math.abs(v.y)) * STEP / (s.radius / 2)) || 1;
    const ride = this.ride;
    for (let i = 0; i < count; i++) this.grounded ? this.walk(STEP / count) : this.fly(STEP / count);
    if (this.grounded && this.ride !== ride && this.sinceGround === 0) {   // walked from one floor to another: keep the speed
      v.x += this.ground.x; v.z += this.ground.z;
      this.speedOf(this.ride, this.feet, this.ground);
      v.x -= this.ground.x; v.z -= this.ground.z;
    }
    if (!this.grounded) this.peak = Math.max(this.peak, this.feet.y);
    this.squeeze();

    // The place to come back to: solid ground, a moment ago.
    this.safeTime += STEP;
    if (this.grounded && (!this.ride || this.ride.moves === false) && this.feet.y === this.floorAt && this.safeTime > 0.5) {
      this.safe = [this.safe[1], this.feet.clone()]; this.safeTime = 0;
    }
    if (this.feet.y < s.respawnBelow) this.teleport(this.safe[0]);
  }

  // Still deep in something after the move, with a mover near: there is no way out.
  squeeze() {
    if (!this.near.some(triangle => triangle.mover && !triangle.mover.body && triangle.mover.moves !== false)) { this.squeezed = 0; return; }
    this.place(this.feet, this.feet.y);
    this.squeezed = this.near.some(triangle => !triangle.mover?.body && touch(this.capsule, triangle)?.depth > 0.06) ? this.squeezed + STEP : 0;
    if (this.squeezed < 0.1) return;
    this.events.push({type: 'crushed'});
    this.teleport(this.safe[0]);
  }

  // On the ground: go sideways, then find the height there, from a step up to a snap down.
  walk(dt) {
    const {feet, velocity: v} = this;
    const target = new Vector3(feet.x + v.x * dt, feet.y, feet.z + v.z * dt);
    this.collect(feet, Math.hypot(v.x, v.z) * dt);
    for (let i = 0; i < 6; i++) {
      const ground = this.support(target);
      if (ground === 'none') { feet.copy(target); v.y = 0; this.leave(); return; }
      if (ground !== 'blocked') { feet.copy(target); feet.y = ground; return; }
      const wall = this.wall(target);
      if (!wall) break;
      target.x += wall.x * wall.push; target.z += wall.z * wall.push;
      const b = wall.mover?.body, into = v.x * wall.x + v.z * wall.z - (b ? (b.velocity.x - this.ground.x) * wall.x + (b.velocity.z - this.ground.z) * wall.z : 0);   // what is pushed goes on ahead
      if (into < 0) { v.x -= into * wall.x; v.z -= into * wall.z; }
    }
    // A corner with no way out: stay. If the ground here is not walkable either, fall (and slide).
    v.x = v.z = 0;
    const ground = this.support(feet);
    if (ground === 'none' || ground === 'blocked') { v.y = 0; this.leave(); } else feet.y = ground;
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
    let level = -1, height = Infinity, ride = null;
    for (const c of this.contacts(p, low - TOUCH)) {
      if (c.normal.y <= 0 || c.face < slope) continue;           // a wall or too steep: does not carry
      if (c.normal.y > level + 1e-6) { level = c.normal.y; ride = c.mover; }
      height = Math.min(height, c.point.y);
    }
    if (level < 0) return 'blocked';
    // Beside an edge the capsule rolls up over it: only when the edge is no higher than a step from the ground.
    if (level >= slope) { this.floor = height; this.floorAt = free; }
    else if (height > this.floor + s.stepHeight + 2 * TOUCH) return 'blocked';
    this.ride = ride;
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
      if (!best || push > best.push) best = {x: c.normal.x / flat, z: c.normal.z / flat, push, mover: c.mover};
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
      for (const c of this.contacts(feet, feet.y))               // right on an edge the top and the side are as deep: the top counts
        if (!deepest || c.depth > deepest.depth + 1e-6 || (c.depth > deepest.depth - 1e-6 && c.face > deepest.face)) deepest = c;
      if (!deepest || deepest.depth < TOUCH / 10) break;
      const n = deepest.normal;
      feet.addScaledVector(n, deepest.depth);
      this.speedOf(deepest.mover, feet, speed);                  // of what was hit
      if (v.y <= speed.y && n.y >= slope && deepest.face >= slope) {
        const fall = Math.max(this.peak, feet.y) - feet.y;
        if (fall > 0.05) this.events.push({type: 'land', speed: speed.y - v.y, fall});
        this.grounded = true; this.floor = deepest.point.y; this.ride = deepest.mover;
        this.ground.copy(speed); v.sub(speed).setY(0);
        const late = (this.left - 1) * STEP;                    // the picture is a step behind in the air, not on a platform
        feet.x += speed.x * late; feet.z += speed.z * late;
        return;
      }
      const into = v.dot(n) - speed.dot(n);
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
    const {start, end, radius} = this.capsule;
    reach.makeEmpty().expandByPoint(start).expandByPoint(end).expandByScalar(radius);
    for (const mover of this.movers) if (reach.intersectsBox(mover.box))
      for (const triangle of mover.triangles) if (reach.intersectsTriangle(triangle)) this.near.push(triangle);
    this.beside = this.others.filter(other => other !== this && Math.hypot(other.feet.x - p.x, other.feet.z - p.z) < radius + other.settings.radius);
  }
  place(p, y) {
    const {radius, height} = this.settings;
    this.capsule.start.set(p.x, y + radius, p.z); this.capsule.end.set(p.x, y + height - radius, p.z);
    this.capsule.radius = radius;
  }
  walkable() { return Math.cos(this.settings.maxSlope * Math.PI / 180) - 1e-3; }   // the smallest upward part of a normal

  contacts(p, y) {
    this.place(p, y);
    return [...this.near.map(triangle => touch(this.capsule, triangle)), ...this.beside.map(other => meet(this.capsule, other))].filter(c => c);
  }
  blocked(p, y) {
    this.place(p, y);
    return this.near.some(triangle => touch(this.capsule, triangle)?.depth > TOUCH) || this.beside.some(other => meet(this.capsule, other)?.depth > TOUCH);
  }
}

const zero = new Vector3(), speed = new Vector3(), reach = new Box3();

// Where an upright capsule touches another character: like a wall, and round on top (nobody stands on a head).
function meet({start, end, radius}, {feet, settings}) {
  const low = feet.y + settings.radius, high = feet.y + settings.height - settings.radius, both = radius + settings.radius;
  let x = start.x - feet.x, z = start.z - feet.z;
  const flat = Math.hypot(x, z);
  if (flat < 1e-6) x = 0.15; else if (flat < 0.15) { x *= 0.15 / flat; z *= 0.15 / flat; }   // right above or inside: out to one side
  const y = start.y > high ? start.y - high : end.y < low ? end.y - low : 0, distance = Math.hypot(x, y, z);
  if (distance >= both) return null;
  const normal = new Vector3(x, y, z).divideScalar(distance);
  return {normal, point: new Vector3(feet.x, start.y - Math.max(0, y), feet.z).addScaledVector(normal, settings.radius), depth: both - distance, face: 0, mover: null};
}

// Where an upright capsule touches a triangle: the nearest point, the direction from it, how deep, and how level the triangle
// is (face, 0..1). null: apart. (Octree.triangleCapsuleIntersect gives a point on the axis, and the first edge it finds.)
const _line = new Box3(), _a = new Vector3(), _d = new Vector3();
const face = new Vector3(), on = new Vector3(), at = new Vector3(), side = new Vector3(), toEdge = new Vector3();
function touch({start, end, radius}, triangle) {
  const mover = triangle.mover ?? null;
  triangle.getNormal(face);
  const level = Math.abs(face.y), low = at.subVectors(start, triangle.a).dot(face), high = at.subVectors(end, triangle.a).dot(face);
  if (Math.min(low, high) > radius || Math.max(low, high) < -radius) return null;
  if (low * high < 0) {                                        // the axis goes through: out on the triangle's front
    at.lerpVectors(start, end, low / (low - high));
    if (triangle.containsPoint(at)) return {normal: face.clone(), point: at.clone(), depth: radius - Math.min(low, high), face: level, mover};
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
  return {normal: normal.divideScalar(distance), point, depth: radius - distance, face: level, mover};
}

// ---- The engine's own ground: every mesh of the level as it is now, and the bodies of a physics world. ----

const fail = (code, text) => { const e = new Error(`${code}: ${text}`); e.code = code; throw e; };
const people = new WeakSet(), held = new WeakMap(), shapes = new WeakMap(), solids = new WeakMap(), grounds = new WeakMap();
const _box = new Box3(), _column = new Box3(), _corners = [new Vector3(), new Vector3(), new Vector3()], _m = new Matrix4(), _q = new Quaternion(), _p = new Vector3(), _r = new Vector3(), _u = new Vector3(), one = new Vector3(1, 1, 1), SIDES = [[1, 0, 0], [-1, 0, 0], [0, 1, 0], [0, -1, 0], [0, 0, 1], [0, 0, -1]], none = [];   // a Thing's triangles come from Ground.getCapsuleTriangles

/** The triangles of a geometry, sorted into squares over its two longest sides: made once, however often and wherever it stands. */
class Shape {
  constructor(positions, index, from = 0, count = Infinity) {
    const n = Math.floor((Math.min(index ? index.count : positions.count, from + count) - from) / 3), at = this.at = new Float32Array(n * 9); this.count = n; this.box = new Box3();
    for (let i = 0; i < n * 3; i++) { const k = index ? index.getX(from + i) : from + i; at[i * 3] = positions.getX(k); at[i * 3 + 1] = positions.getY(k); at[i * 3 + 2] = positions.getZ(k); this.box.expandByPoint(_p.fromArray(at, i * 3)); }
    const size = n ? this.box.getSize(new Vector3()).toArray() : [0, 0, 0], thin = size.indexOf(Math.min(...size)); [this.u, this.v] = [0, 1, 2].filter(a => a !== thin);
    const w = size[this.u], h = size[this.v], cell = this.cell = Math.max(Math.sqrt(w * h / Math.max(1, n / 4)), Math.max(w, h) / 512, 1e-6); this.nu = Math.floor(w / cell) + 1; this.nv = Math.floor(h / cell) + 1; this.lu = this.box.min.getComponent(this.u); this.lv = this.box.min.getComponent(this.v);
    const start = this.start = new Uint32Array(this.nu * this.nv + 1); this._each((c) => start[c + 1]++); for (let c = 0; c < this.nu * this.nv; c++) start[c + 1] += start[c];
    const next = start.slice(), items = this.items = new Uint32Array(start[this.nu * this.nv]); this._each((c, t) => { items[next[c]++] = t; }); this.mark = new Uint32Array(n); this.serial = 0;
  }
  _span(low, high, first, n) { return [Math.min(n - 1, Math.max(0, Math.floor((low - first) / this.cell))), Math.min(n - 1, Math.max(0, Math.floor((high - first) / this.cell)))]; }
  _each(call) { const {at, u, v} = this; for (let t = 0; t < this.count; t++) { const o = t * 9, a = this._span(Math.min(at[o + u], at[o + 3 + u], at[o + 6 + u]), Math.max(at[o + u], at[o + 3 + u], at[o + 6 + u]), this.lu, this.nu), b = this._span(Math.min(at[o + v], at[o + 3 + v], at[o + 6 + v]), Math.max(at[o + v], at[o + 3 + v], at[o + 6 + v]), this.lv, this.nv); for (let y = b[0]; y <= b[1]; y++) for (let x = a[0]; x <= a[1]; x++) call(y * this.nu + x, t); } }
  /** Calls with every triangle in the squares under a box of its own space. */
  find(box, call) {
    if (!this.count || !box.intersectsBox(this.box)) return; const s = ++this.serial, a = this._span(box.min.getComponent(this.u), box.max.getComponent(this.u), this.lu, this.nu), b = this._span(box.min.getComponent(this.v), box.max.getComponent(this.v), this.lv, this.nv);
    for (let y = b[0]; y <= b[1]; y++) for (let x = a[0]; x <= a[1]; x++) { const c = y * this.nu + x; for (let i = this.start[c]; i < this.start[c + 1]; i++) { const t = this.items[i]; if (this.mark[t] !== s) { this.mark[t] = s; call(t); } } }
  }
}
function shapeOf(geometry) {
  const p = geometry.attributes.position, i = geometry.index, d = geometry.drawRange, version = p.version ?? p.data?.version;
  let s = shapes.get(geometry);
  if (!s || s.of !== p || s.by !== i || s.version !== version || s.indexVersion !== i?.version ||
      s.from !== d.start || s.drawCount !== d.count || s.positions !== p.count) {
    s = new Shape(p, i, d.start, d.count);
    s.of = p; s.by = i; s.version = version; s.indexVersion = i?.version;
    s.from = d.start; s.drawCount = d.count; s.positions = p.count;
    shapes.set(geometry, s);
  }
  return s;
}
/** A list of triangles [[a, b, c], ...] of [x, y, z] as a Shape. */
const listed = triangles => { const a = triangles.flat(2); return new Shape({count: a.length / 3, getX: i => a[i * 3], getY: i => a[i * 3 + 1], getZ: i => a[i * 3 + 2]}, null); };
const fan = (points, face, out) => { for (let i = 1; i + 1 < face.length; i++) out.push([points[face[0]], points[face[i]], points[face[i + 1]]]); };

/** The shapes of a body of cannon-es, in the body's space. */
function solidOf(body) {
  const made = solids.get(body); if (made && made.n === body.shapes.length && made.first === body.shapes[0]) return made.shape; const out = [];
  body.shapes.forEach((shape, n) => {
    if (shape.collisionResponse === false) return; const list = [], o = body.shapeOffsets[n], q = body.shapeOrientations[n];
    if (shape.halfExtents) { const {x, y, z} = shape.halfExtents, p = [[-x, -y, -z], [x, -y, -z], [x, y, -z], [-x, y, -z], [-x, -y, z], [x, -y, z], [x, y, z], [-x, y, z]]; for (const f of [[3, 2, 1, 0], [4, 5, 6, 7], [5, 4, 0, 1], [2, 3, 7, 6], [0, 4, 7, 3], [1, 2, 6, 5]]) fan(p, f, list); }
    else if (shape.faces && shape.vertices?.[0]?.x !== undefined) { const p = shape.vertices.map(v => [v.x, v.y, v.z]); for (const f of shape.faces) fan(p, f, list); }
    else if (shape.indices && shape.vertices) { const v = shape.vertices, s = shape.scale ?? {x: 1, y: 1, z: 1}; for (let i = 0; i + 2 < shape.indices.length; i += 3) list.push([0, 1, 2].map(k => { const j = shape.indices[i + k] * 3; return [v[j] * s.x, v[j + 1] * s.y, v[j + 2] * s.z]; })); }
    else if (Array.isArray(shape.data?.[0])) { const d = shape.data, e = shape.elementSize; for (let i = 0; i + 1 < d.length; i++) for (let j = 0; j + 1 < d[i].length; j++) { const p = (a, b) => [a * e, b * e, d[a][b]]; list.push([p(i, j), p(i + 1, j), p(i, j + 1)], [p(i + 1, j + 1), p(i, j + 1), p(i + 1, j)]); } }
    else if (typeof shape.radius === 'number') { const r = shape.radius, rows = 8, cols = 14, p = (i, j) => { const a = Math.PI * i / rows, b = 2 * Math.PI * j / cols; return [r * Math.sin(a) * Math.cos(b), r * Math.cos(a), -r * Math.sin(a) * Math.sin(b)]; }; for (let i = 0; i < rows; i++) for (let j = 0; j < cols; j++) { if (i) list.push([p(i, j), p(i + 1, j), p(i, j + 1)]); if (i < rows - 1) list.push([p(i + 1, j), p(i + 1, j + 1), p(i, j + 1)]); } }
    else if (shape.worldNormal || shape.constructor?.name === 'Plane') { const w = 2000; list.push([[-w, -w, 0], [w, -w, 0], [w, w, 0]], [[-w, -w, 0], [w, w, 0], [-w, w, 0]]); }
    else return;
    _q.set(q.x, q.y, q.z, q.w); for (const t of list) out.push(t.map(p => _p.fromArray(p).applyQuaternion(_q).add(o).toArray()));
  });
  const shape = listed(out); solids.set(body, {n: body.shapes.length, first: body.shapes[0], shape}); return shape;
}

/** One mesh (or one of an InstancedMesh, or a body) where it stands now. It is also what Walker calls a mover, once it has moved. */
class Thing {
  constructor(shape, matrix, body = null) { this.shape = shape; this.matrix = matrix.clone(); this.inverse = new Matrix4(); this.box = new Box3(); this.body = body; this.before = null; this.moves = false; this.small = false; this.triangles = none; this._set(); }
  _set() { this.inverse.copy(this.matrix).invert(); this.flip = this.matrix.determinant() < 0; this.box.copy(this.shape.box).applyMatrix4(this.matrix); }
  /** True whenever the cached box has moved. */
  to(matrix) {
    if (this.matrix.equals(matrix)) { this.before = null; return false; }
    this.before = this.moves ? null : this.matrix.clone();
    this.matrix.copy(matrix); this._set(); this.moves = true;
    return true;
  }
  refresh() { }
}

// Index by the roots themselves, in order (including lists made anew by each caller).
// Weak keys at every depth: a permanent first root must not keep temporary levels alive.
function sharedGround(level, physics = null) {
  if (!level.length && !physics) return new Ground(level, null);
  let index = grounds, entry;
  for (const root of level) {
    entry = index.get(root);
    if (!entry) index.set(root, entry = {next: new WeakMap()});
    index = entry.next;
  }
  if (!physics) return entry.ground ??= new Ground(level, null);
  const worlds = entry ? (entry.worlds ??= new WeakMap()) : physicsOnly;
  if (!worlds.has(physics)) worlds.set(physics, new Ground(level, physics));
  return worlds.get(physics);
}
const physicsOnly = new WeakMap();

// A reader excludes just its own meshes. Never borrow Ground.who: a Character
// or its camera may still be using that cache.
class Footing {
  constructor(level, model) {
    this.world = sharedGround(level);
    this.model = model;
    (this.world._models ??= new WeakSet()).add(model);
    // If a mesh already in the scene becomes a model during a step, identify
    // its parts before its first ray (including a BatchedMesh of its own).
    for (let o = model; o; o = o.parent) if (level.includes(o)) {
      this.world.turn.clear();
      this.world._plain?.turn.clear();
      break;
    }
  }
  look(actor) {
    // Character.ignore used to apply only to Characters sharing their world.
    const w = this.world;
    if (w.ignored.size) {
      this.world = w._plain ??= new Ground(w.level, null);
      this.world._models = w._models;
    }
    this.world.look(this);
    if (this._contacts && actor?.steps) for (const f of actor.steps.feet) {
      this._follow(f.thing);
      this._follow(f.toThing);
    }
  }
  // A box on a peer may move again later in this step. If it disappears
  // before our next update, a planted foot must keep the last pose it saw.
  _follow(contact) {
    const t = contact?.part;
    if (t && this.world.things.get(t.source)?.list[t.slot] === t && !this._self?.has(t.source)) {
      contact.matrix.copy(t.matrix);
      contact.inverse.copy(t.inverse);
    }
  }
  ray(from, to, skip, bodies) {
    const hit = this.world.ray(from, to, skip, bodies, this);
    if (hit && this.world._attached?.has(hit.thing.source)) {
      const t = hit.thing, contacts = this._contacts ??= new WeakMap();
      let contact = contacts.get(t);
      if (!contact) {
        contact = {part: t, source: t.source, matrix: new Matrix4(), inverse: new Matrix4()};
        contacts.set(t, contact);
      }
      this._follow(contact);
      hit.thing = contact;
    }
    return hit;
  }
}
Footing.prototype[Symbol.for('engine.part')] = true;

// Small horizontal cells for short vertical foot rays. Centres set the
// resolution so that a broad floor under many objects doesn't dominate.
// Insert in list order for equal-height hits. Reuse until something moves.
class FootCells {
  constructor(list) {
    _box.makeEmpty();
    for (const t of list) _box.expandByPoint(t.box.getCenter(_p));
    const span = _box.getSize(_p);
    this.x0 = _box.min.x; this.z0 = _box.min.z;
    this.nx = span.x > 4 * span.z ? 32 : span.z > 4 * span.x ? 1 : 16;
    this.nz = this.nx === 1 ? 32 : this.nx === 32 ? 1 : 16;
    this.sx = this.nx / Math.max(1e-6, span.x);
    this.sz = this.nz / Math.max(1e-6, span.z);
    this.cells = [];
    // Overlapping large slabs are cheaper to scan. Bound the index size.
    let left = 16 * list.length;
    for (const t of list) {
      // Overlap the cell edges by more than the ray box width. A foot
      // exactly on a boundary can still use one cell.
      const {min, max} = t.box, x0 = this.x(min.x - .001), x1 = this.x(max.x), z0 = this.z(min.z - .001), z1 = this.z(max.z);
      left -= (x1 - x0 + 1) * (z1 - z0 + 1);
      if (left < 0) { this.cells = null; return; }
      for (let z = z0; z <= z1; z++) for (let x = x0; x <= x1; x++) (this.cells[z * this.nx + x] ??= []).push(t);
    }
  }
  x(v) { return Math.min(this.nx - 1, Math.max(0, Math.floor((v - this.x0) * this.sx))); }
  z(v) { return Math.min(this.nz - 1, Math.max(0, Math.floor((v - this.z0) * this.sz))); }
  find(box, list) {
    if (!this.cells) return list;
    const x = this.x(box.min.x), z = this.z(box.min.z);
    if (box.max.x - box.min.x > .0005 || box.max.z - box.min.z > .0005) return list;
    return this.cells[z * this.nx + x] ?? none;
  }
}

export class Ground {
  static forFeet(level, model) { return new Footing(level, model); }
  constructor(level, physics) { this.level = level; this.physics = physics; this.things = new Map(); this.movers = []; this.turn = new Set(); this.list = []; this.ignored = new Set(); this.round = 0; this.climbs = 0; this.waters = []; this.sea = null; this.streams = []; }
  /** A repeat starts the next simulation step, even for many steps in one animation callback.
   * Also end the round between callbacks: next frame may have entirely different participants. */
  look(who) {
    if (!this.turn.size || this.turn.has(who)) {
      if (!this._queued) {
        this._queued = true;
        queueMicrotask(() => { this.turn.clear(); this._queued = false; });
      }
      this.turn.clear();
      this._scan();
    } else if (this._posed) this._refreshModel(this._posed);
    this.turn.add(who);
    this._posed = null;
    if (who instanceof Footing) this._posed = who._self = this._parts?.get(who.model);
    if (this._batches) for (const o of this._batches) if (!this._posed?.has(o)) {
      fail('CHARACTER_LEVEL', `'${o.name}': a BatchedMesh cannot be walked on. Give plain meshes or an InstancedMesh, or set userData.solid = false`);
    }
  }
  _move(t, matrix) {
    const first = !t.moves;
    if (!t.to(matrix)) return;
    this._footCells = null;
    if (first) this.movers.push(t);
  }
  // A model made of boxes can carry somebody else. Its owner just wrote the pose.
  // Only refresh those meshes, never the whole level or a skinned skeleton.
  _refreshModel(parts) {
    for (const o of parts) {
      const of = this.things.get(o);
      if (!of) continue;
      o.updateWorldMatrix(true, false);
      for (let i = 0; i < of.list.length; i++) {
        const t = of.list[i];
        if (o.isInstancedMesh) o.getMatrixAt(i, _m);
        this._move(t, o.isInstancedMesh ? _m.premultiply(o.matrixWorld) : o.matrixWorld);
      }
      if (o.isInstancedMesh) of.at.copy(o.matrixWorld);
    }
  }
  _scan() {
    this.round++; this.climbs = 0; this.waters.length = 0; let changed = false, climb = null;
    this._parts = this._attached = this._batches = null;
    const owners = [];
    const remember = o => {
      (this._attached ??= new Set()).add(o);
      for (const model of owners) {
        const all = this._parts ??= new WeakMap();
        if (!all.has(model)) all.set(model, new Set());
        all.get(model).add(o);
      }
    };
    const see = (key, i, shape, matrix, body) => {
      let of = this.things.get(key);
      if (!of) this.things.set(key, of = {round: 0, list: []});
      of.round = this.round;
      let t = of.list[i];
      if (!t || t.shape !== shape) {
        t = of.list[i] = new Thing(shape, matrix, body);
        t.source = key;
        t.slot = i;
        changed = true;
        if (body) { t.moves = true; this.movers.push(t); }
      } else this._move(t, matrix);
      t.climb = climb;
      return t;
    };
    const mesh = o => {
      if (owners.length) remember(o);
      // Unsupported unless this mesh is part of the reader itself.
      if (o.isBatchedMesh) { (this._batches ??= []).push(o); return; }
      const shape = shapeOf(o.geometry);
      if (!o.isInstancedMesh) { see(o, 0, shape, o.matrixWorld, null); return; }
      const stamp = `${o.instanceMatrix.version},${o.count}`, of = this.things.get(o);
      if (of && of.stamp === stamp && of.at.equals(o.matrixWorld) && of.list[0]?.shape === shape && of.list[0].climb === climb) {
        of.round = this.round;
        return;
      }
      for (let i = 0; i < o.count; i++) {
        o.getMatrixAt(i, _m);
        see(o, i, shape, _m.premultiply(o.matrixWorld), null);
      }
      const now = this.things.get(o);
      if (!now) return;
      if (now.list.length > o.count) { now.list.length = o.count; changed = true; }
      now.stamp = stamp;
      now.at = o.matrixWorld.clone();
    };
    const go = (o, seen, way) => {
      if (o.visible && (o.isOcean || o.isRiver || o.userData.water)) { this.waters.push(o); o.updateWorldMatrix(false, false); return; } if (o.userData.climb !== undefined) way = o.userData.climb ? o : null; climb = way; if (way) this.climbs++;
      if (!o.visible || people.has(o) || this.ignored.has(o) || o.userData.solid === false) return; seen = o.userData.sight ?? seen; o.updateWorldMatrix(false, false);
      const model = this._models?.has(o);
      if (model) owners.push(o);
      if (o.isMesh && !o.isSkinnedMesh && (seen !== false || o.userData.solid === true) && o.geometry.attributes.position && !this._pictured(o)) mesh(o);
      if (o.isTerrain && seen !== false) { if (owners.length) remember(o); see(o, 0, o.solid, o.matrixWorld, null); } // terrain.js: triangles made when they are asked for
      for (const c of o.children) go(c, seen, way);
      if (model) owners.pop();
    };
    for (const s of this.level) { s.parent?.updateWorldMatrix(true, false); let way = null; for (let o = s.parent; o && !way; o = o.parent) if (o.userData.climb !== undefined) { way = o.userData.climb ? o : null; break; } go(s, undefined, way); }
    climb = null; if (this.round % 30 === 1 && this.level.length) { let top = this.level[0]; while (top.parent) top = top.parent; this.sea = null; this.streams = []; top.traverse(o => { if (o.isOcean) this.sea ??= o; if (o.isRiver) this.streams.push(o); }); } for (const r of this.streams) if (r.visible && r.parent && !this.waters.includes(r)) this.waters.push(r); if (this.sea?.visible && this.sea.parent && !this.waters.includes(this.sea)) this.waters.push(this.sea); // a sea beside the level
    if (this.physics) for (const b of this.physics.bodies) {
      if (b.collisionResponse === false || b.isTrigger || !b.shapes.length || this.ignored.has(b)) continue; const shape = solidOf(b), dynamic = b.type === 1 && b.mass > 0; _m.compose(_p.copy(b.position), _q.set(b.quaternion.x, b.quaternion.y, b.quaternion.z, b.quaternion.w), one); const t = see(b, 0, shape, _m, dynamic ? b : null);
      if (dynamic) { const s = shape.box.getSize(_r); t.small = Math.max(s.x, s.y, s.z) <= .45; }
    }
    for (const [key, of] of this.things) if (of.round !== this.round) { this.things.delete(key); changed = true; }
    if (changed || this._parts) this._footCells = null;
    if (changed) { this.list = [...this.things.values()].flatMap(of => of.list); const there = new Set(this.list); this.movers = this.movers.filter(m => there.has(m)); }
  }
  /** Whether a mesh is only the picture of a body: then the body counts. */
  _pictured(o) {
    if (!this.physics) return false; const was = (this._pictures ??= new WeakMap()).get(o); if (was && this.physics.bodies.includes(was)) return true; const e = o.matrixWorld.elements; if (was === null && this._still?.get(o) === e[12] + e[13] * 7 + e[14] * 31) return false; (this._still ??= new WeakMap()).set(o, e[12] + e[13] * 7 + e[14] * 31);
    for (const b of this.physics.bodies) if (b.type === 1 && Math.abs(b.position.x - e[12]) + Math.abs(b.position.y - e[13]) + Math.abs(b.position.z - e[14]) < 1e-3) { this._pictures.set(o, b); return true; } this._pictures.set(o, null); return false;
  }
  get lowest() { let y = Infinity; for (const t of this.list) if (t.shape.count && t.box.min.y > -1500) y = Math.min(y, t.box.min.y); return y; }
  /** The way up (a normal) of what is right under the middle of a thing, or null. */
  under(thing) {
    const x = (thing.box.min.x + thing.box.max.x) / 2, z = (thing.box.min.z + thing.box.max.z) / 2, y = thing.box.min.y; _column.min.set(x - 1e-3, y - .15, z - 1e-3); _column.max.set(x + 1e-3, y + .1, z + 1e-3); let found = null;
    for (const t of this.list) { if (found) break; if (t === thing || !t.box.intersectsBox(_column)) continue; const at = t.shape.at; t.shape.find(_box.copy(_column).applyMatrix4(t.inverse), n => { if (found) return; const [a, b, c] = _corners; a.fromArray(at, n * 9).applyMatrix4(t.matrix); b.fromArray(at, n * 9 + 3).applyMatrix4(t.matrix); c.fromArray(at, n * 9 + 6).applyMatrix4(t.matrix);
      const d = (b.z - c.z) * (a.x - c.x) + (c.x - b.x) * (a.z - c.z); if (Math.abs(d) < 1e-9) return; const u = ((b.z - c.z) * (x - c.x) + (c.x - b.x) * (z - c.z)) / d, v = ((c.z - a.z) * (x - c.x) + (a.x - c.x) * (z - c.z)) / d, w = 1 - u - v, h = u * a.y + v * b.y + w * c.y; if (u >= -1e-6 && v >= -1e-6 && w >= -1e-6 && h > y - .15 && h < y + .1) { found = b.sub(a).cross(c.sub(a)).normalize(); if (found.y < 0) found.negate(); } }); }
    return found;
  }
  /** The first thing between two points: {t, y (of its surface), up (0..1, how level it is), n (its normal), thing}, or null. Bodies that can be moved count only with `bodies`, small ones never. */
  ray(from, to, skip = null, bodies = false, feet = null) {
    let best = null, fraction = 2;
    _line.makeEmpty().expandByPoint(from).expandByPoint(to).expandByScalar(1e-4);
    for (const t of feet ? this._underFeet(_line) : this._around(_line)) {
      if (feet?._self?.has(t.source)) continue;
      if ((t.body && (!bodies || t.small)) || (skip && t.climb === skip) || !t.box.intersectsBox(_line)) continue;
      const at = t.shape.at;
      _a.copy(from).applyMatrix4(t.inverse);
      _d.copy(to).applyMatrix4(t.inverse).sub(_a);
      // Same two cross products and dot products as the general ray.
      // Read the three corners once. Only the closest hit needs a world normal.
      const dx = _d.x, dy = _d.y, dz = _d.z;
      t.shape.find(_box.makeEmpty().expandByPoint(_a).expandByPoint(_p.copy(_a).add(_d)).expandByScalar(1e-4), n => {
        const o = n * 9, x = at[o], y = at[o + 1], z = at[o + 2];
        const ax = at[o + 3] - x, ay = at[o + 4] - y, az = at[o + 5] - z;
        const bx = at[o + 6] - x, by = at[o + 7] - y, bz = at[o + 8] - z;
        const nx = dy * bz - dz * by, ny = dz * bx - dx * bz, nz = dx * by - dy * bx;
        const det = ax * nx + ay * ny + az * nz;
        if (Math.abs(det) < 1e-12) return;
        const sx = _a.x - x, sy = _a.y - y, sz = _a.z - z;
        const u = (sx * nx + sy * ny + sz * nz) / det;
        if (u < -1e-6 || u > 1 + 1e-6) return;
        const cx = sy * az - sz * ay, cy = sz * ax - sx * az, cz = sx * ay - sy * ax;
        const v = (dx * cx + dy * cy + dz * cz) / det, k = (bx * cx + by * cy + bz * cz) / det;
        if (v < -1e-6 || u + v > 1 + 1e-6 || k < 0 || k > 1 || k >= fraction) return;
        best = t; fraction = k;
        // Terrain recycles its triangle storage during find().
        for (let i = 0; i < 3; i++) _corners[i].fromArray(at, o + i * 3);
      });
    }
    if (!best) return null;
    for (let i = 0; i < 3; i++) _corners[i].applyMatrix4(best.matrix);
    const [a, b, c] = _corners, flip = best.flip ? -1 : 1;
    b.sub(a).cross(c.sub(a)).normalize();
    return {t: fraction, y: from.y + (to.y - from.y) * fraction, up: flip * b.y, n: b.clone().multiplyScalar(flip), thing: best};
  }
  /** How high the water stands over a place, -Infinity: there is none. y: of the feet. */
  water(x, z, y) {
    let high = -Infinity;
    for (const w of this.waters) {
      if (w.isOcean || w.isRiver) { if (w.depthAt(x, z) > 0) high = Math.max(high, w.heightAt(x, z)); continue; }
      if (!w.isMesh) { w.updateWorldMatrix(true, true); _box.setFromObject(w); } else { w.geometry.boundingBox ?? w.geometry.computeBoundingBox(); _box.copy(w.geometry.boundingBox).applyMatrix4(w.matrixWorld); }
      if (x < _box.min.x || x > _box.max.x || z < _box.min.z || z > _box.max.z) continue; if (_box.max.y - _box.min.y > .05 && y < _box.min.y - .3) continue; high = Math.max(high, _box.max.y); // a flat one has no bottom but the floor, a box ends below
    }
    return high;
  }
  _underFeet(box) {
    // Meshes attached to a model can still move within the round.
    if (this._parts || this.list.length < 64 || (!this._footCells && this.turn.size < 2)) return this.list;
    return (this._footCells ??= new FootCells(this.list)).find(box, this.list);
  }
  /** The things that may touch a box: looked for once in a frame round the character that asks. */
  _around(box) {
    const w = this.who; if (!w) return this.list; if (w._seenAt === this.round && w._wide.containsBox(box)) return w._some; w._seenAt = this.round; w._wide.copy(box).expandByScalar(1.5); w._some.length = 0; for (const t of this.list) if (t.box.intersectsBox(w._wide)) w._some.push(t); return w._some;
  }
  /** As Octree has it: the triangles near a capsule, here from the store of the character that asks. */
  getCapsuleTriangles(capsule, out) {
    const {who} = this, near = who._reach.makeEmpty().expandByPoint(capsule.start).expandByPoint(capsule.end).expandByScalar(capsule.radius); who._small.length = 0;
    for (const t of this._around(near)) {
      if (!t.box.intersectsBox(near)) continue; const e = t.matrix.elements, at = t.shape.at, to = t.small ? who._small : out;
      t.shape.find(_box.copy(near).applyMatrix4(t.inverse), n => {
        const tri = who._pool[who._used] ??= new Triangle(), o = n * 9; for (let k = 0; k < 3; k++) { const x = at[o + k * 3], y = at[o + k * 3 + 1], z = at[o + k * 3 + 2]; (k === 0 ? tri.a : (k === 1) !== t.flip ? tri.b : tri.c).set(e[0] * x + e[4] * y + e[8] * z + e[12], e[1] * x + e[5] * y + e[9] * z + e[13], e[2] * x + e[6] * y + e[10] * z + e[14]); }
        const {a, b, c} = tri; if (Math.max(a.x, b.x, c.x) < near.min.x || Math.min(a.x, b.x, c.x) > near.max.x || Math.max(a.y, b.y, c.y) < near.min.y || Math.min(a.y, b.y, c.y) > near.max.y || Math.max(a.z, b.z, c.z) < near.min.z || Math.min(a.z, b.z, c.z) > near.max.z || tri.getArea() < 1e-10) return;
        tri.mover = t; who._used++; to.push(tri);
      });
    }
  }
}

const OPTIONS = {level: null, physics: null, others: null, ignore: [], mass: 70, strength: 500, turn: 12, facing: 0, ledges: true, water: null, climbSpeed: 1.6, swimSpeed: 2, crouchSpeed: 1.5, crouchHeight: null, ...defaults, height: null, radius: null, respawnBelow: null};
const bodySpeed = (b, at, out) => { const w = b.angularVelocity, x = at.x - b.position.x, y = at.y - b.position.y, z = at.z - b.position.z; return out.set(b.velocity.x + w.y * z - w.z * y, b.velocity.y + w.z * x - w.x * z, b.velocity.z + w.x * y - w.y * x); };

/**
 * object: the model; its place is where it starts. Events besides jump, land, crushed: 'hit' {body, speed}, when something thrown or falling meets it.
 * After update(): object is placed and turned; values {speed, x, z, grounded, up, landed, pushing, holding} for an Animator; `on`: whether what he stands on moves or has moved.
 */
export class Character extends Walker {
  constructor(object, options = {}) {
    if (!object?.isObject3D) fail('CHARACTER_MODEL', 'needs the model, e.g. gltf.scene'); if (options === null || typeof options !== 'object') fail('CHARACTER_SETTING', 'needs an object with settings'); for (const k in options) if (!(k in OPTIONS)) fail('CHARACTER_SETTING', `there is no '${k}'. There are: ${Object.keys(OPTIONS).join(', ')}`);
    const o = {...OPTIONS, ...options}, level = o.level === null ? [] : [o.level].flat(); for (const s of level) if (!s?.isObject3D) fail('CHARACTER_LEVEL', 'level needs an Object3D (a mesh, a group, the scene) or a list of them'); if (!level.length && !o.physics) fail('CHARACTER_LEVEL', 'nothing to stand on: give {level: group}, or {physics: world}'); if (o.physics && !Array.isArray(o.physics.bodies)) fail('CHARACTER_SETTING', 'physics needs a World of cannon-es');
    if (typeof o.ledges !== 'boolean') fail('CHARACTER_SETTING', 'ledges is true or false'); if (o.water !== null && typeof o.water !== 'number' && typeof o.water !== 'function') fail('CHARACTER_SETTING', 'water is a height, or (x, z) => height. An Ocean and meshes with userData.water = true are found without it');
    for (const k in OPTIONS) if (k !== 'water' && (k in defaults || k === 'crouchHeight' || typeof OPTIONS[k] === 'number') && !Number.isFinite(o[k]) && !(o[k] === null && OPTIONS[k] === null)) fail('CHARACTER_SETTING', `${k} is a number, not ${o[k]}`);
    object.updateWorldMatrix(true, false); object.updateMatrixWorld(true); /* with the skins, which updateWorldMatrix leaves out */ const box = new Box3().setFromObject(object, true), at = object.getWorldPosition(new Vector3()), tall = box.isEmpty() ? 0 : box.max.y - box.min.y;
    o.height ??= tall > .1 ? tall : defaults.height; o.radius ??= o.height * .2; if (o.height < 2 * o.radius) o.radius = o.height / 2; o.crouchHeight = Math.min(o.height, Math.max(2 * o.radius, o.crouchHeight ?? o.height * .6)); if (o.others !== null && !Array.isArray(o.others)) fail('CHARACTER_SETTING', 'others is a list of Characters');
    const below = tall && at.y - box.min.y > .2 * o.height ? at.y - box.min.y : 0; // a model whose origin is its middle
    const ground = level.length > 1 && [o.ignore].flat().length ? new Ground(level, o.physics) : sharedGround(level, o.physics);
    super(ground, at.clone().setY(at.y - below), {...o}); people.add(object); for (const x of [o.ignore].flat()) ground.ignored.add(x); this.object = object; this.below = below; this.heading = 2 * Math.atan2(object.quaternion.y, object.quaternion.w) - o.facing;
    this._pool = []; this._used = 0; this._small = []; this._reach = new Box3(); this._wide = new Box3(); this._some = []; this._seenAt = -1; this._hold = null; this._clock = 0; this._press = -1; this._pushed = new WeakMap(); this._hits = new WeakMap(); this._tall = o.height; this._mode = null; this._free = 0; this._down = false; this._wet = 0; this.crouching = false; this.values = {speed: 0, x: 0, z: 0, grounded: false, up: 0, landed: false, pushing: false, holding: false, crouching: false, climbing: false, hanging: false, mounting: false, swimming: false, under: false}; if (o.others) this.others = o.others;
    // A previous reader may have seen this model or a newly ignored platform.
    ground.turn.clear(); ground.look(this); ground.turn.clear(); this._stand(); this.settings.respawnBelow = o.respawnBelow ?? Math.min(ground.lowest, at.y) - 20;
    this.addEventListener('land', ({fall}) => { if (fall > .3) this.values.landed = true; });
  }
  get on() { return this.grounded && !!this.ride?.moves; }
  get holding() { return this._hold?.body ?? null; }
  /** What he does instead of walking: 'climb', 'hang', 'mount' (up over an edge), 'swim', or null. */
  get doing() { return this._mode?.kind ?? null; }

  collect(p, move) { this.world.who = this; this._used = 0; super.collect(p, move); }

  /** seconds; {x, z}: the way to go over the ground, length 0..1; run; motion: this frame's way instead (anim.motion). */
  update(seconds, input = {}) {
    const {x = 0, z = 0, run = false, crouch = false, motion = null} = input ?? {}; if (!Number.isFinite(seconds) || seconds < 0) fail('CHARACTER_INPUT', `update(seconds, {x, z}): seconds is ${seconds}`); if (!Number.isFinite(x) || !Number.isFinite(z)) fail('CHARACTER_INPUT', `update(seconds, {x, z}): x is ${x}, z is ${z}`);
    this.world.look(this); this.movers = this.world.movers; this.values.landed = false; const s = this.settings, h = this._hold, away = motion && seconds > 0 && (motion.x || motion.z) ? {x: motion.x / seconds / s.walkSpeed, z: motion.z / seconds / s.walkSpeed} : null; this._exact = !!away;
    if (h && !this.world.physics.bodies.includes(h.body)) this.letGo();
    this.world.who = this; this._down = !!crouch; this._crouch(); const s_ = this._pace();
    if (away) { const l = Math.hypot(away.x, away.z), w = s.walkSpeed; if (l > 1) s.walkSpeed = w * l; try { super.update(seconds, {x: l > 1 ? away.x / l : away.x, z: l > 1 ? away.z / l : away.z}); } finally { s.walkSpeed = w; } } else if (this._hold || s_ !== 1) { const w = s.walkSpeed, f = s.runSpeed; s.walkSpeed = this._hold ? w * .55 : this.crouching ? s.crouchSpeed * s_ : w * s_; s.runSpeed = f * s_; try { super.update(seconds, {x, z, run: run && !this._hold && !this.crouching}); } finally { s.walkSpeed = w; s.runSpeed = f; } } else super.update(seconds, {x, z, run});
    const v = this.velocity, flat = this.grounded ? v : _r.set(v.x - this.drift.x, v.y, v.z - this.drift.z), speed = Math.hypot(flat.x, flat.z), wish = Math.hypot(x, z); this.heading += this.turned;
    const m = this._mode; if (m?.n) { const d = Math.atan2(-m.n.x, -m.n.z) - this.heading; this.heading += Math.atan2(Math.sin(d), Math.cos(d)) * (1 - Math.exp(-14 * seconds)); }
    else if (!this._hold && s.turn > 0 && (wish > .05 || away) && speed > .15) { const d = Math.atan2(x || away?.x || 0, z || away?.z || 0) - this.heading; this.heading += Math.atan2(Math.sin(d), Math.cos(d)) * (1 - Math.exp(-s.turn * seconds)); }
    const sin = Math.sin(this.heading), cos = Math.cos(this.heading); Object.assign(this.values, {speed: speed < .02 ? 0 : speed, x: flat.x * cos - flat.z * sin, z: flat.x * sin + flat.z * cos, grounded: this.grounded, up: this.grounded ? 0 : v.y, pushing: this._clock < this._press, holding: !!this._hold, crouching: this.crouching, climbing: m?.kind === 'climb', hanging: m?.kind === 'hang', mounting: m?.kind === 'mount', swimming: m?.kind === 'swim', under: m?.kind === 'swim' && this._wet > this._tall * 1.1});
    this._draw(); return this;
  }
  /** On the floor at once, if there is one under the feet. */
  _stand() { this.collect(this.feet, 0); const y = this.support(this.feet); if (typeof y === 'number') { this.feet.y = this.peak = y; this.previous.copy(this.feet); this.position.copy(this.feet); this.grounded = true; } }
  _draw() { const o = this.object; o.position.copy(this.position); o.position.y += this.below; if (o.parent) { o.parent.updateWorldMatrix(true, false); o.parent.worldToLocal(o.position); } o.rotation.set(0, this.heading + this.settings.facing, 0); }
  teleport(position, heading) { super.teleport(position); this._hold = null; this._mode = null; if (this.crouching) { this.settings.height = this._tall; this.crouching = false; } if (heading !== undefined) this.heading = heading; if (this.object) { this._stand(); this._draw(); } }

  /** Takes hold of what stands in front and can be moved: it is pulled and pushed then, slowly. Returns its body, or null. */
  grab(reach = .5) {
    if (!this.world.physics || !this.grounded || this._hold) return this.holding; const s = this.settings, fx = Math.sin(this.heading), fz = Math.cos(this.heading); this.collect(this.feet, reach / 2 + .1); this.place(this.feet, this.feet.y + .02); this.capsule.radius += reach; let best = null;
    for (const t of [...this.near, ...this._small]) if (t.mover?.body && t.mover !== this.ride) { const c = touch(this.capsule, t); if (c && -c.normal.x * fx - c.normal.z * fz > .6 && (!best || c.depth > best.c.depth)) best = {c, thing: t.mover}; } this.near.length = 0; if (!best) return null;
    const b = best.thing.body, m = best.thing.box; if (b.mass * 2 > s.strength / 1.5) return null; this._hold = {body: b, thing: best.thing, x: b.position.x - this.feet.x, z: b.position.z - this.feet.z}; const n = best.c.normal; if (Math.hypot(n.x, n.z) > .2) this.heading = Math.atan2(-n.x, -n.z); return b;
  }
  /**
   * Brings a body to a speed over the floor with at most a force; what friction took in the last step of the world is given back. With floor under its middle the thing stays level meanwhile; past an edge it tips.
   * cannon-es itself (a browser build) forgets the time step in the limit of its friction: about 60 times too strong, so a pushed box stands still or rolls over. It gets no friction with the floor while it is pushed. The engine's physics has no narrowphase to change and needs none of that.
   */
  _drive(b, thing, tx, tz, most, ox, oz, over = 0) {
    const world = this.world.physics, was = this._pushed.get(thing), known = was && was.time > this._clock - 3.5 * STEP, V = b.position.constructor; if (known && was.step === world.stepnumber) return; // the world has not moved since
    let lx = known ? was.vx - b.velocity.x : 0, lz = known ? was.vz - b.velocity.z : 0, stuck = known ? was.stuck : 0; const lost = Math.hypot(lx, lz), k = lost > 1e-6 ? Math.max(0, Math.min(4, lost - over)) / lost : 0; if (lost > 3.8) stuck++; else if (stuck < 20) stuck = 0; if (stuck > 20) { stuck = stuck > 50 ? 0 : stuck + 1; lx = lz = 0; } else { lx *= k; lz *= k; }
    let jx = (tx - b.velocity.x) * b.mass, jz = (tz - b.velocity.z) * b.mass; const j = Math.hypot(jx, jz), q = j > most ? most / j : 1; b.wakeUp?.(); b.applyImpulse(new V(jx * q, 0, jz * q), new V(ox, 0, oz)); if (lx || lz) b.applyImpulse(new V(lx * b.mass, 0, lz * b.mass), new V(0, 0, 0)); // friction took it all round: given back in the middle
    this._flat(b, thing);
    this._pushed.set(thing, {vx: b.velocity.x, vz: b.velocity.z, time: this._clock, step: world.stepnumber, stuck});
  }
  _flat(b, thing) {
    const w = b.angularVelocity, up = this.world.under(thing); w.y *= .8; if (!up) return; _q.set(b.quaternion.x, b.quaternion.y, b.quaternion.z, b.quaternion.w); let best = .93, axis = -1, tilt = null; SIDES.forEach(([x, y, z], i) => { _r.set(x, y, z).applyQuaternion(_q); const d = _r.dot(up); if (d > best) { best = d; axis = i >> 1; tilt = (tilt ?? _u).copy(_r).cross(up); } });
    if (!tilt) return; w.x = tilt.x * 12; w.z = tilt.z * 12; const world = this.world.physics; let list = held.get(world); if (!list) { held.set(world, list = new Map()); world.addEventListener('postStep', () => { for (const [body, was] of list) if (--was.steps <= 0) { list.delete(body); body.invInertia.set(...was.inertia); body.updateInertiaWorld?.(true); } });
      const n = world.narrowphase, rub = n?.createFrictionEquationsFromContact; if (rub) n.createFrictionEquationsFromContact = function (c, out) { return (list.has(c.bi) && c.bj.type !== 1) || (list.has(c.bj) && c.bi.type !== 1) ? false : rub.call(this, c, out); }; }
    const I = b.invInertia, was = list.get(b); if (was) { was.steps = 5; return; } list.set(b, {steps: 5, inertia: [I.x, I.y, I.z]}); if (axis !== 0) I.x = 0; if (axis !== 1) I.y = 0; if (axis !== 2) I.z = 0; b.updateInertiaWorld?.(true);
  }
  letGo() { this._hold = null; return this; }

  // ---- Low, up, along an edge and through water. Each kind of going has its own step instead of Walker's. ----

  /** Low while it is wished, and as long as there is no room to stand up. */
  _crouch() {
    const s = this.settings, want = this._down && !this._mode && !this._hold; if (want === this.crouching) return; if (want) { this.crouching = true; s.height = s.crouchHeight; return; }
    s.height = this._tall; this.collect(this.feet, .05); if (this.blocked(this.feet, this.feet.y + .02)) s.height = s.crouchHeight; else this.crouching = false;
  }
  /** Part of the usual speed: slower while crouching and in water to the hips. 1: as usual. */
  _pace() { const deep = this.grounded ? this._wet / this._tall : 0, wade = deep > .25 ? Math.max(.4, 1 - 1.1 * (deep - .25)) : 1; return this.crouching ? Math.min(wade, .999) : wade; }
  _depth() { const p = this.feet, w = this.settings.water; let high = this.world.waters.length ? this.world.water(p.x, p.z, p.y) : -Infinity; if (w !== null) { const h = typeof w === 'number' ? w : w(p.x, p.z); if (Number.isFinite(h)) high = Math.max(high, h); } return this._wet = Math.max(0, high - p.y); }

  _enter(kind, more, event) {
    this._hold = null; this._mode = {kind, ...more}; this.velocity.set(0, 0, 0); this.drift.set(0, 0, 0); this.ground.set(0, 0, 0); this.grounded = this.rising = false; this.ride = null; this.sinceJump = this.sinceGround = Infinity; this.peak = this.feet.y; if (this.crouching && kind !== 'mount') { this.crouching = false; this.settings.height = this._tall; }
    if (event) this.events.push({type: kind, ...event});
  }
  /** Off it, with a speed besides that of what he held on to. */
  _off(x = 0, y = 0, z = 0) { const t = this._mode?.thing; this._mode = null; this.velocity.set(x, y, z); if (t) { this.speedOf(t, this.feet, speed); this.velocity.add(speed); this.drift.copy(speed).setY(0); } this.grounded = false; this.peak = this.feet.y; this._free = this._clock + .35; this.sinceJump = this.sinceGround = Infinity; }
  _land() { this._mode = null; this.velocity.set(0, 0, 0); this._stand(); this._free = this._clock + .1; if (!this.grounded) this._off(); this.safeTime = 0; }

  follow(seconds) {
    super.follow(seconds); const m = this._mode, seen = m?.thing && this.seen.get(m.thing); if (!seen?.moved) return;
    for (const v of [this.feet, this.previous, m.from, m.to]) v?.applyMatrix4(seen.move); if (m.edge !== undefined) m.edge = _p.set(this.feet.x, m.edge, this.feet.z).applyMatrix4(seen.move).y; const e = seen.move.elements; if (m.n) m.n.transformDirection(seen.move).setY(0).normalize(); this.turned = Math.atan2(e[8], e[10]);
  }

  step(x, z, run) {
    this.world.who = this; const m = this._mode, s = this.settings, wet = this.world.waters.length || s.water !== null ? this._depth() : this._wet = 0;
    if (m) { this._clock += STEP; const y = this.feet.y; this['_' + m.kind](x, z, run); if (this._mode && m.kind !== 'swim') { this.velocity.subVectors(this.feet, this.previous).divideScalar(STEP); } if (this.feet.y < s.respawnBelow) this.teleport(this.safe[0]); return; }
    if (wet > this._tall * .8) { const {x: vx, y: vy, z: vz} = this.velocity, down = this.grounded ? 0 : -vy; this._enter('swim', {}, {speed: Math.max(0, down)}); this.velocity.set(vx, vy, vz); return this._swim(x, z, run); }
    const was = this.grounded, places = this.safe; super.step(x, z, run); if (this.safe === places || was || this.grounded) this._seek(x, z, run, was);
  }

  /** The nearest steep face within reach, as {n: the level way from it to him, gap, face, thing}; only what can be climbed, or anything that stands. */
  _face(p, more, climb, y = p.y, low = null) {
    this.place(p, y); const c = this.capsule; if (low !== null) c.start.y = c.end.y = low; c.radius += more; let best = null;
    for (const t of this.near) { const m = t.mover; if (!m || m.body || (climb && !m.climb)) continue; const f = touch(c, t); if (!f || Math.abs(f.normal.y) > .6 || (best && f.depth < best.depth - 1e-4)) continue; t.getNormal(face); f.straight = Math.abs(face.dot(f.normal)); if (!best || f.depth > best.depth + 1e-4 || f.straight > best.straight) { f.wall = face.clone().multiplyScalar(face.dot(f.normal) < 0 ? -1 : 1); best = f; } } // the front of a rung, not its top
    if (!best) return null; const flat = Math.hypot(best.normal.x, best.normal.z), n = new Vector3(best.normal.x / flat, 0, best.normal.z / flat); return {n, gap: (c.radius - best.depth) * flat - this.settings.radius, face: best.straight, wall: Math.abs(best.wall.y) < .8 ? best.wall.setY(0).normalize() : n, thing: best.mover};
  }
  /** Whether he fits with his feet at y. skip: something that can be climbed does not count. */
  _fits(p, y, skip = false) { this.place(p, y); return !this.near.some(t => !(skip && t.mover?.climb) && touch(this.capsule, t)?.depth > TOUCH) && !this.beside.some(o => meet(this.capsule, o)?.depth > TOUCH); }

  /** An edge ahead (against n) between two heights over the feet, with a place to stand behind it: {y, to, low, thing}. */
  _edge(p, n, low, high) {
    const g = this.world, r = this.settings.radius, slope = this.walkable(), from = new Vector3(), to = new Vector3();
    for (const d of [.06, .16, .3, .5]) {
      from.set(p.x - n.x * (r + d), p.y + high, p.z - n.z * (r + d)); to.copy(from).setY(p.y + low); const top = g.ray(from, to); if (!top || top.up < slope) continue;
      const y = top.y; from.set(p.x, y + .1, p.z); to.y = y + .1; if (g.ray(from, to, this._mode?.climb ?? null)) continue; // a wall that goes on up
      const s = this.settings, was = s.height; for (const tall of [this._tall, s.crouchHeight]) { s.height = tall; for (const e of [.12, .3, .5, .75]) {
        to.set(p.x - n.x * (r + d + e), y + .35, p.z - n.z * (r + d + e)); from.copy(to).setY(y - .35); const floor = g.ray(to, from); if (!floor || floor.up < slope) continue; to.y = floor.y; this.collect(to, .1); if (!this._fits(to, to.y + .02)) continue; // behind a ladder that stands out over the floor
        this.collect(p, .1); const rise = Math.max(y, to.y) + .02, mid = _u.set(p.x, 0, p.z); let clear = true; s.height = s.crouchHeight; this.collect(mid.setY(rise), .1); clear = this._fits(mid, rise, true); s.height = was; if (clear) return {y, to: to.clone(), low: tall !== this._tall, thing: top.thing};
      } } s.height = was;
    }
    return null;
  }
  /** Up over the edge (or down over it, on to a ladder: then with `then`). */
  _go(edge, n, then = null) {
    const high = edge.to.y - this.feet.y, seconds = Math.min(1.1, .3 + Math.abs(high) * .35); this._enter('mount', {n: n.clone(), from: this.feet.clone(), to: edge.to.clone(), low: edge.low, thing: edge.thing, time: 0, seconds, then}, {seconds, height: high}); return true;
  }
  _mount() {
    const m = this._mode, k = Math.min(1, (m.time += STEP) / m.seconds), ease = t => { t = Math.min(1, Math.max(0, t)); return t * t * (3 - 2 * t); }, up = m.to.y >= m.from.y, a = up ? ease(k / .7) : ease((k - .3) / .7), b = up ? ease((k - .45) / .55) : ease(k / .6);
    this.feet.set(m.from.x + (m.to.x - m.from.x) * b, m.from.y + (m.to.y - m.from.y) * a, m.from.z + (m.to.z - m.from.z) * b); if (k < 1) return;
    if (m.then) { this._enter('climb', m.then); return; } if (m.low) { this.crouching = true; this.settings.height = this.settings.crouchHeight; } this._land();
  }

  /** After a step on foot or in the air: is there something to take hold of? */
  _seek(x, z, run, was) {
    const l = Math.hypot(x, z), g = this.world, s = this.settings; if (l < .3 || this._clock < this._free || this._hold || this._exact) return; const wx = x / l, wz = z / l, p = this.feet;
    if (g.climbs) {
      this.collect(p, .1); let f = this._face(p, .1, true);
      if (f && -(f.n.x * wx + f.n.z * wz) > .6 && f.face > .85) {
        const all = this._whole(f.thing); if (this.grounded && all.min.y < p.y - 1 && all.max.y < p.y + this._tall * 1.25) { if (this._over(f)) return; }
        else { this._enter('climb', {n: f.n, thing: f.thing, climb: f.thing.climb}, {}); return; }
      }
      if (was && !this.grounded && !run && this.velocity.y <= 0) { // walked off, with a ladder below the edge
        const q = p.clone(); q.y -= this._tall * .92; this.collect(q, .5); f = this._face(q, .5, true); if (f) { q.y += Math.min(s.radius, Math.max(0, this._whole(f.thing).max.y - p.y)); this.collect(q, .5); f = this._face(q, .5, true); } if (f && f.n.x * wx + f.n.z * wz > .5) { q.addScaledVector(f.n, .02 - f.gap); if (this._fits(q, q.y, true)) { this._go({to: q, thing: f.thing}, f.n, {n: f.n, thing: f.thing, climb: f.thing.climb}); return; } }
      }
    }
    if (!s.ledges || this.grounded || this.crouching || this.velocity.y > 2.5) return; this._catch(wx, wz, .3);
  }
  _catch(wx, wz, low) {
    const p = this.feet, h = this._tall; this.collect(p, .1); const f = this._face(p, .12, false); if (!f || -(f.n.x * wx + f.n.z * wz) < .5) return false; const e = this._edge(p, f.n, h * low, h * 1.2); if (!e) return false;
    const hang = p.clone().addScaledVector(f.n, .02 - f.gap).setY(e.y - h * 1.15); this.collect(hang, .1); if (e.y - p.y < h * .8 || !this._fits(hang, hang.y)) return this._go(e, f.n); this._enter('hang', {n: f.n, thing: e.thing, edge: e.y, to: hang, push: 0, away: 0}, {}); return true;
  }
  _whole(thing) { const box = new Box3(); for (const t of this.world.list) if (t.climb === thing.climb) box.union(t.box); return box; }
  /** At the upper end of a ladder that stands out over the floor: round it and on to its other side. */
  _over(f) {
    const r = this.settings.radius, q = new Vector3(), y = this.feet.y - this._tall * .92;
    for (let d = 2 * r; d < 2 * r + 1; d += .1) { q.set(this.feet.x - f.n.x * d, y, this.feet.z - f.n.z * d); this.collect(q, .3); const b = this._face(q, .3, true); if (!b || b.n.dot(f.n) > -.8) continue; q.addScaledVector(b.n, .02 - b.gap); if (this._fits(q, y, true)) return this._go({to: q, thing: b.thing}, b.n, {n: b.n, thing: b.thing, climb: b.thing.climb}); }
    return false;
  }

  _climb(x, z, run) {
    const m = this._mode, s = this.settings, n = m.n, p = this.feet, h = this._tall, l = Math.max(1, Math.hypot(x, z)), into = -(x * n.x + z * n.z) / l, side = (x * n.z - z * n.x) / l, v = s.climbSpeed * (run ? 1.6 : 1) * STEP;
    if (this.sinceJump < 1) { this._off(n.x * s.walkSpeed, Math.sqrt(s.gravity * s.jumpHeight), n.z * s.walkSpeed); this.events.push({type: 'jump'}); return; } if (this._down) { this._off(); return; }
    let up = Math.abs(into) > Math.max(.3, Math.abs(side) * .5) ? into * v : 0, along = Math.abs(side) > .3 ? side * v * .7 : 0; const q = new Vector3();
    if (up < 0) { const floor = this.world.ray(q.set(p.x, p.y + .3, p.z), _u.set(p.x, p.y + up - .02, p.z).clone()); if (floor && floor.up >= this.walkable()) { p.y = floor.y; this._land(); return; } }
    const at = (dy, ds) => {
      q.set(p.x + n.z * ds, p.y + dy, p.z - n.x * ds); this.collect(q, .3); const f = this._face(q, .3, true); if (!f || f.n.dot(n) < .8 || f.face < (ds ? .9 : .6)) return null; q.addScaledVector(f.n, .02 - f.gap); if (!this._fits(q, q.y, true)) return null;
      return this._face(q, .3, true, q.y, q.y + h * .95) || dy < 0 ? f : null; // hands need something, too
    };
    let f = null; for (const [a, b] of [[up, along], [up, 0], [0, along], [0, 0]]) { if ((f = at(a, b))) break; if (up > 0 && a > 0 && b === 0) { const e = this._edge(p, n, -.1, h * 1.05); if (e) { this._go(e, n); return; } } }
    if (!f) { this.collect(p, .3); f = this._face(p, .35, true); if (!f || (up < 0 && !this._face(p, .3, true, p.y, p.y + h * .9))) { this._off(); return; } if (up < 0) { p.y += up; } return; }
    p.copy(q); m.thing = f.thing; m.climb = f.thing.climb; m.n.lerp(f.wall, .3).setY(0).normalize();
  }

  _hang(x, z) {
    const m = this._mode, s = this.settings, n = m.n, p = this.feet, h = this._tall, into = -(x * n.x + z * n.z), side = x * n.z - z * n.x; if (this._down) { this._off(); return; }
    const jump = this.sinceJump < 1; this.sinceJump = Infinity; if (jump && into < -.3) { this._off(n.x * s.walkSpeed * 1.3, Math.sqrt(2 * s.gravity * s.jumpHeight * .7), n.z * s.walkSpeed * 1.3); this.events.push({type: 'jump'}); return; }
    m.to.y = m.edge - h * 1.15; p.lerp(m.to, .3); m.push = into > .5 ? m.push + STEP : 0; m.away = into < -.5 ? m.away + STEP : 0; if (m.away > .2) { this._off(); return; }
    if (jump || m.push > .3) { const e = this._edge(m.to, n, h * .9, h * 1.3); if (e) { this._go(e, n); return; } m.push = 0; }
    if (Math.abs(side) > .3 || !m.thing.shape) { const q = m.to.clone(); q.x += n.z * side * STEP * .8; q.z -= n.x * side * STEP * .8; this.collect(q, .2); const f = this._face(q, .2, false); if (f && f.n.dot(n) > .9 && f.face > .9) { q.addScaledVector(f.n, .02 - f.gap); const e = this._edge(q, f.n, h * 1.05, h * 1.25); const hand = _u.set(q.x - f.n.x * (s.radius + .1) + n.z * Math.sign(side) * .2, e?.y + .1, q.z - f.n.z * (s.radius + .1) - n.x * Math.sign(side) * .2).clone(); if (e && this._fits(q, q.y) && this.world.ray(hand, hand.clone().setY(e.y - .1))) { p.add(_p.subVectors(q, m.to)); m.to.copy(q); m.edge = e.y; m.n.copy(f.n); m.thing = e.thing; } } return; }
    if ((m.look = (m.look ?? 0) + 1) % 12 === 0) { const r = s.radius, a = new Vector3(m.to.x - n.x * (r + .1), m.edge + .1, m.to.z - n.z * (r + .1)), b = a.clone().setY(m.edge - .15); if (!this.world.ray(a, b) && !this.world.ray(a.addScaledVector(n, -.2), b.addScaledVector(n, -.2))) this._off(); } // the edge has gone
  }

  _swim(x, z, run) {
    const s = this.settings, v = this.velocity, p = this.feet, h = this._tall, l = Math.max(1, Math.hypot(x, z)), fast = s.swimSpeed * (run ? 1.6 : 1), over = this._wet - h * .8, k = 1 - Math.exp(-4 * STEP);
    v.x += (x / l * fast - v.x) * k; v.z += (z / l * fast - v.z) * k; const near = over < .15, jump = this.sinceJump < 1; this.sinceJump = Infinity;
    if (jump && near) { this._off(v.x, Math.sqrt(2 * s.gravity * .45), v.z); this._free = 0; this.events.push({type: 'jump'}); super.step(x, z, run); return; }
    if (this._down) v.y += (-fast * .8 - v.y) * k; else if (v.y < -1 && over < 2) v.y *= Math.exp(-5 * STEP); else { const want = over > .4 ? (this.held ? fast : 1) : over * 5; v.y += (want - v.y) * (1 - Math.exp(-9 * STEP)); }
    const g = s.gravity, most = s.maxFallSpeed, events = this.events.length, {x: vx, y: vy, z: vz} = v, parts = Math.ceil(v.length() * STEP / (s.radius / 2)) || 1; this.left = 1; s.gravity = 0; s.maxFallSpeed = 1e3; try { for (let i = 0; i < parts && !this.grounded; i++) this.fly(STEP / parts); } finally { s.gravity = g; s.maxFallSpeed = most; }
    const wet = this._depth(); if (this.grounded) { this.events.length = events; if (wet < h * .74) { this._mode = null; this.events.push({type: 'shore'}); return; } this.grounded = false; this.ride = null; v.set(vx, Math.max(0, vy), vz); }
    if (wet < h * .5) { this._off(v.x, v.y, v.z); return; } this.peak = p.y; // out of the water: it ends here
    if (s.ledges && Math.hypot(x, z) > .3 && near && this._clock > this._free) { const w = Math.hypot(x, z); this._catch(x / w, z / w, .75); }
  }

  /** What Walker calls in each step, before it moves: give way to and push what has a weight. */
  meetBodies() {
    const s = this.settings, v = this.velocity, dt = STEP, world = this.world.physics; this._clock += dt; if (this._exact && this.grounded) { v.x = this.wishX - this.ground.x; v.z = this.wishZ - this.ground.z; } if (!world) return;
    const p = this.feet, vx = v.x + (this.grounded ? this.ground.x : 0), vz = v.z + (this.grounded ? this.ground.z : 0), most = s.strength * dt, h = this._hold, wide = .02 + Math.min(.15, Math.hypot(vx, vz) * dt * 1.25); this.collect(p, wide); // what is pushed has gone on for a step already
    if (h) {
      const b = h.body, ex = p.x + h.x - b.position.x, ez = p.z + h.z - b.position.z, off = Math.hypot(ex, ez); if (off > .6 || !this.grounded) this._hold = null;
      else { this._drive(b, h.thing, vx + ex * 8, vz + ez * 8, most * 2, 0, 0);
        if (off > .06) { const nx = ex / off, nz = ez / off, away = v.x * nx + v.z * nz; if (away > 0) { const slow = Math.min(1, (off - .06) / .15) * away; v.x -= nx * slow; v.z -= nz * slow; } } }
    }
    const ride = this.grounded && this.ride?.body; if (ride) { const g = Math.min(s.mass, ride.mass * 10) * Math.abs(world.gravity.y) * dt; ride.applyImpulse(new ride.position.constructor(0, -g, 0), new ride.position.constructor(p.x - ride.position.x, 0, p.z - ride.position.z)); }
    this.place(p, p.y + .02); this.capsule.radius += wide; const met = new Map(); for (const list of [this.near, this._small]) for (const t of list) { const m = t.mover; if (!m?.body || m === h?.thing || (m === this.ride && this.grounded)) continue; const c = touch(this.capsule, t); if (c && !(met.get(m)?.depth >= c.depth)) met.set(m, c); }
    for (const [m, c] of met) {
      const b = m.body, n = c.normal, flat = Math.hypot(n.x, n.z), to = bodySpeed(b, c.point, _p), towards = to.dot(n), mine = vx * n.x + vz * n.z + (this.grounded ? 0 : v.y * n.y), V = b.position.constructor;
      if (towards > .3 && towards > mine + .3) { // it comes at us
        const j = (towards - mine) / (1 / b.mass + 1 / s.mass); b.wakeUp?.(); b.applyImpulse(new V(-n.x * j, -n.y * j, -n.z * j), new V(c.point.x - b.position.x, c.point.y - b.position.y, c.point.z - b.position.z)); v.x += n.x * j / s.mass; v.z += n.z * j / s.mass; if (!this.grounded) v.y += n.y * j / s.mass; if (towards - mine > 1.5 && !(this._hits.get(m) > this._clock - .4)) { this._hits.set(m, this._clock); this.events.push({type: 'hit', body: b, speed: towards - mine}); } continue;
      }
      if (n.y < -.5 || flat < .2) { if (c.depth > wide + .005 && n.y < 0) { b.wakeUp?.(); b.applyImpulse(new V(0, b.mass * Math.abs(world.gravity.y) * dt, 0), new V(0, 0, 0)); } continue; } // it lies on the head: borne, and it slides off
      const hx = -n.x / flat, hz = -n.z / flat, rx = c.point.x - b.position.x, rz = c.point.z - b.position.z, turn = m.small ? 0 : b.angularVelocity.y, has = (b.velocity.x + turn * rz) * hx + (b.velocity.z - turn * rx) * hz, want = Math.max(0, this.wishX * hx + this.wishZ * hz) * (m.small ? 1.3 : 1 / (1 + b.mass * 10 / s.strength)); if (want <= 0) continue; if (!m.small && want > .2) this._press = this._clock + .15; if (b.mass > s.strength / 4) continue;
      const target = m.small ? want : Math.min(want, Math.max(vx * hx + vz * hz, .3)), ox = rx * .5, oz = rz * .5; // where he touches it: off its middle it turns, two of them keep it straight
      if (m.small) { if (has < target) { b.wakeUp?.(); const j = Math.min((target - has) * b.mass, most); b.applyImpulse(new V(hx * j, 0, hz * j), new V(ox, 0, oz)); } } else if (has < target + .5) { const lever = oz * hx - ox * hz, I = b.invInertia, more = Math.max(0, target - has) / (1 + lever * lever * Math.max(I.x, I.y, I.z) * b.mass); this._drive(b, m, b.velocity.x + hx * more, b.velocity.z + hz * more, most, ox, oz, Math.max(0, has - target)); }
    }
  }
}
Walker.prototype[Symbol.for('engine.part')] = true; Ground.prototype[Symbol.for('engine.part')] = true; // not things a saved game keeps
