// Character movement: walking, running, jumping, slopes, steps, sliding along walls, moving platforms and doors, other characters.
// Plain three.js: no page, no renderer.
//   const world = new LevelOctree().fromGraphNode(levelGroup);      the part of the level that never moves
//   const character = new Character(world, new THREE.Vector3(0, 0, 0));
//   character.movers = [new Mover(liftMesh)];   character.others = everyone;
//   each frame: liftMesh.position.y = ...;   character.update(seconds, {x, z, run});   mesh.position.copy(character.position);
import {Box3, EventDispatcher, Matrix4, Triangle, Vector3} from 'three';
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
export class Character extends EventDispatcher {
  constructor(world, position = new Vector3(), settings = {}) {
    super();
    this.world = world;
    this.movers = [];                  // Mover[]
    this.others = [];                  // Character[]: not walked through. May hold this one too: one list for everybody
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
      if (!seen) { this.seen.set(mover, {last: mover.matrix.clone(), move: new Matrix4(), moved: false}); continue; }
      seen.moved = !seen.last.equals(mover.matrix);
      if (!seen.moved) continue;
      seen.move.copy(seen.last).invert().premultiply(mover.matrix);
      seen.last.copy(mover.matrix);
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
    const dx = x * speed + drift.x - v.x, dz = z * speed + drift.z - v.z, change = Math.hypot(dx, dz);
    const most = (this.grounded ? s.acceleration : s.airControl) * STEP, part = change > most ? most / change : 1;
    v.x += dx * part; v.z += dz * part;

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
    if (this.grounded && !this.ride && this.feet.y === this.floorAt && this.safeTime > 0.5) {
      this.safe = [this.safe[1], this.feet.clone()]; this.safeTime = 0;
    }
    if (this.feet.y < s.respawnBelow) this.teleport(this.safe[0]);
  }

  // Still deep in something after the move, with a mover near: there is no way out.
  squeeze() {
    if (!this.near.some(triangle => triangle.mover)) { this.squeezed = 0; return; }
    this.place(this.feet, this.feet.y);
    this.squeezed = this.near.some(triangle => touch(this.capsule, triangle)?.depth > 0.06) ? this.squeezed + STEP : 0;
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
      const into = v.x * wall.x + v.z * wall.z;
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
