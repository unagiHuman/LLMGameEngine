// Enemies that see, hear, and decide what to do: patrol, look into a noise, chase, attack, search, flee.
//
//   import {Brains, SightHelper} from '../js/engine/brain.js';
//   const brains = new Brains(level, crowd);                         // level: what hides (walls, crates); crowd: that of navigation.js
//   const hero = brains.watch(player, {height: 1.7});                // player: anything with a position
//   const guard = brains.add(crowd.add(position, {speed: 4}), {patrol: [a, b, c]});
//   guard.onAttack = () => player.hurt(10);
//   each frame: hero.noise = running ? 7 : 0; brains.update(seconds); crowd.update(seconds);
//
// guard.state is 'patrol', 'suspicious', 'chase', 'attack', 'search' or 'flee'; guard.states takes more. guard.awareness goes from 0 to 1.
// Plain JavaScript: the same steps and results in a browser. Docs: spec/js-brain-v1.md.
import {BufferAttribute, BufferGeometry, Color, DoubleSide, Matrix4, Mesh, MeshBasicMaterial, Vector3} from 'three';

const fail = (code, text) => { throw Error(`${code}: ${text}`); };
const clamp = (v, a, b) => v < a ? a : v > b ? b : v, TURN = 2 * Math.PI, turned = a => a - TURN * Math.round(a / TURN);
const flat = (a, b) => Math.sqrt((a.x - b.x) ** 2 + (a.z - b.z) ** 2), whole = (a, b) => Math.sqrt((a.x - b.x) ** 2 + (a.y - b.y) ** 2 + (a.z - b.z) ** 2);

// ---------------------------------------------------------------- what is in the way
/** Boxes (6 numbers each) in a tree: a node has two nodes from `next` on, or `count` boxes of `order` from there on. */
function treeOf(boxes) {
  const n = boxes.length / 6, order = Int32Array.from({length: n}, (_, i) => i), box = [], next = [], count = [], todo = [[0, 0, n]]; box.length = 6; next.push(0); count.push(0);
  while (todo.length) {
    const [node, from, to] = todo.pop(), b = [Infinity, Infinity, Infinity, -Infinity, -Infinity, -Infinity], c = [Infinity, Infinity, Infinity, -Infinity, -Infinity, -Infinity];
    for (let i = from; i < to; i++) { const k = 6 * order[i]; for (let e = 0; e < 3; e++) { const lo = boxes[k + e], hi = boxes[k + 3 + e], m = lo + hi; if (lo < b[e]) b[e] = lo; if (hi > b[3 + e]) b[3 + e] = hi; if (m < c[e]) c[e] = m; if (m > c[3 + e]) c[3 + e] = m; } }
    for (let e = 0; e < 6; e++) box[6 * node + e] = b[e];
    let axis = 0; for (let e = 1; e < 3; e++) if (c[3 + e] - c[e] > c[3 + axis] - c[axis]) axis = e;
    if (to - from <= 4 || !(c[3 + axis] > c[axis])) { next[node] = from; count[node] = to - from; continue; }
    const at = (c[axis] + c[3 + axis]) / 2; let i = from, j = to - 1;
    while (i <= j) { const k = 6 * order[i] + axis; if (boxes[k] + boxes[k + 3] < at) i++; else { const o = order[i]; order[i] = order[j]; order[j--] = o; } }
    if (i === from || i === to) i = from + to >> 1;
    const l = next.length; next[node] = l; count[node] = 0; next.push(0, 0); count.push(0, 0); todo.push([l, from, i], [l + 1, i, to]);
  }
  return {box: Float64Array.from(box), next: Int32Array.from(next), count: Int32Array.from(count), order, n};
}
/** Calls leaf(i, max) for the boxes the line from o along d meets before `max`; leaf returns the new max. 0 or less ends it. */
function along(t, ox, oy, oz, dx, dy, dz, max, leaf) {
  if (!t.n) return max; const ix = 1 / (dx || 1e-30), iy = 1 / (dy || 1e-30), iz = 1 / (dz || 1e-30), stack = [0], {box, next, count, order} = t;
  while (stack.length) {
    const node = stack.pop(), k = 6 * node, ax = (box[k] - ox) * ix, bx = (box[k + 3] - ox) * ix, ay = (box[k + 1] - oy) * iy, by = (box[k + 4] - oy) * iy, az = (box[k + 2] - oz) * iz, bz = (box[k + 5] - oz) * iz;
    if (Math.min(Math.max(ax, bx), Math.max(ay, by), Math.max(az, bz), max) < Math.max(Math.min(ax, bx), Math.min(ay, by), Math.min(az, bz), 0) - 1e-9) continue;
    if (!count[node]) { stack.push(next[node], next[node] + 1); continue; }
    for (let i = next[node], end = i + count[node]; i < end; i++) { max = leaf(order[i], max); if (max <= 0) return 0; }
  }
  return max;
}

const seeThrough = m => !!m && (m.transparent && m.opacity < 1 || m.transmission > 0 || m.colorWrite === false);

/** What hides: the meshes of a level. `blocked(a, b)`: whether something is between two places. */
export class Sight {
  /** @param level an Object3D or a list. See-through materials do not hide; userData.sight = false (or true) on a mesh or a group decides instead. */
  constructor(level = []) { this.meshes = new Map(); this.shapes = new WeakMap(); this.top = null; this.list = []; this.rays = 0; this.add(...[].concat(level)); }
  /** More of the level; also after something in it has moved (a door). A SkinnedMesh never hides. */
  add(...objects) {
    for (const object of objects) {
      if (!object?.isObject3D) fail('JS_BRAIN_LEVEL', 'needs an Object3D'); object.updateWorldMatrix(true, true);
      let how; for (let o = object; o && how === undefined; o = o.parent) how = o.userData.sight;
      const visit = (o, how) => { how = o.userData.sight ?? how; this.meshes.delete(o); if (o.isMesh && !o.isSkinnedMesh && how !== false && o.geometry.attributes.position) { if (o.isBatchedMesh) fail('JS_BRAIN_LEVEL', `'${o.name}': a BatchedMesh cannot hide; set userData.sight = false, or give a simple Mesh`); const list = this._mesh(o, how === true); if (list.length) this.meshes.set(o, list); } for (const c of o.children) visit(c, how); };
      visit(object, how);
    }
    this.top = null; return this;
  }
  refresh(...objects) { return this.add(...objects); }
  remove(...objects) { for (const o of objects) o.traverse(e => this.meshes.delete(e)); this.top = null; return this; }

  _shape(o, all) { // the triangles in the mesh's own space, once for each geometry
    const g = o.geometry, many = Array.isArray(o.material); if (!all && (many ? o.material.every(seeThrough) : seeThrough(o.material))) return null;
    const key = many && !all ? o.material.map(m => seeThrough(m) ? 0 : 1).join('') : ''; let by = this.shapes.get(g); if (!by) this.shapes.set(g, by = new Map());
    const p = g.attributes.position, stamp = `${p.version ?? p.data?.version} ${g.index?.version} ${p.count} ${g.drawRange.start} ${g.drawRange.count}`, old = by.get(key); if (old?.stamp === stamp) return old;
    const index = g.index, end = Math.min((index ?? p).count, g.drawRange.start + g.drawRange.count), out = new ((p.data ?? p).array instanceof Float32Array ? Float32Array : Float64Array)(3 * Math.max(0, end - g.drawRange.start)), boxes = [], v = new Vector3();
    let filled = 0; for (let i = g.drawRange.start; i + 2 < end; i += 3) {
      if (key && key[g.groups.find(q => i >= q.start && i < q.start + q.count)?.materialIndex ?? 0] === '0') continue; const b = [Infinity, Infinity, Infinity, -Infinity, -Infinity, -Infinity];
      for (let e = 0; e < 3; e++) { v.fromBufferAttribute(p, index ? index.getX(i + e) : i + e); out[filled++] = v.x; out[filled++] = v.y; out[filled++] = v.z; b[0] = Math.min(b[0], v.x); b[1] = Math.min(b[1], v.y); b[2] = Math.min(b[2], v.z); b[3] = Math.max(b[3], v.x); b[4] = Math.max(b[4], v.y); b[5] = Math.max(b[5], v.z); }
      boxes.push(...b);
    }
    const s = {stamp, points: filled < out.length ? out.slice(0, filled) : out, tree: treeOf(boxes)}; by.set(key, s); return s;
  }
  _mesh(o, all) {
    const shape = this._shape(o, all), out = []; if (!shape?.tree.n) return out; const b = shape.tree.box, m = new Matrix4();
    for (let k = 0, n = o.isInstancedMesh ? o.count : 1; k < n; k++) {
      if (o.isInstancedMesh) { o.getMatrixAt(k, m); m.premultiply(o.matrixWorld); } else m.copy(o.matrixWorld); if (!(Math.abs(m.determinant()) > 1e-18)) continue;
      const e = m.elements, box = []; for (let i = 0; i < 3; i++) { let lo = e[12 + i], hi = lo; for (let j = 0; j < 3; j++) { const p = e[4 * j + i] * b[j], q = e[4 * j + i] * b[3 + j]; lo += Math.min(p, q); hi += Math.max(p, q); } box[i] = lo; box[3 + i] = hi; }
      out.push({shape, box, back: m.clone().invert().elements});
    }
    return out;
  }
  _cast(ox, oy, oz, dx, dy, dz, any) {
    if (!this.top) { this.list = [...this.meshes.values()].flat(); this.top = treeOf(this.list.flatMap(e => e.box)); } this.rays++; const {list} = this;
    return along(this.top, ox, oy, oz, dx, dy, dz, 1, (k, max) => {
      const {shape, back: m} = list[k], p = shape.points, x = m[0] * ox + m[4] * oy + m[8] * oz + m[12], y = m[1] * ox + m[5] * oy + m[9] * oz + m[13], z = m[2] * ox + m[6] * oy + m[10] * oz + m[14], a = m[0] * dx + m[4] * dy + m[8] * dz, b = m[1] * dx + m[5] * dy + m[9] * dz, c = m[2] * dx + m[6] * dy + m[10] * dz;
      return along(shape.tree, x, y, z, a, b, c, max, (i, max) => {
        i *= 9; const ux = p[i + 3] - p[i], uy = p[i + 4] - p[i + 1], uz = p[i + 5] - p[i + 2], vx = p[i + 6] - p[i], vy = p[i + 7] - p[i + 1], vz = p[i + 8] - p[i + 2], qx = b * vz - c * vy, qy = c * vx - a * vz, qz = a * vy - b * vx, det = ux * qx + uy * qy + uz * qz; if (det === 0) return max;
        const inv = 1 / det, sx = x - p[i], sy = y - p[i + 1], sz = z - p[i + 2], u = (sx * qx + sy * qy + sz * qz) * inv; if (!(u >= -1e-9 && u <= 1 + 1e-9)) return max;
        const rx = sy * uz - sz * uy, ry = sz * ux - sx * uz, rz = sx * uy - sy * ux, v = (a * rx + b * ry + c * rz) * inv; if (!(v >= -1e-9 && u + v <= 1 + 1e-9)) return max;
        const t = (vx * rx + vy * ry + vz * rz) * inv; return t > 1e-6 && t < max ? any ? 0 : t : max;
      });
    });
  }
  /** Whether something is between two places. */
  blocked(a, b) { return this._cast(a.x, a.y, a.z, b.x - a.x, b.y - a.y, b.z - a.z, true) < 1; }
  /** How far one sees from a place along a direction, at most `far` m. */
  reach(from, direction, far) { const l = far / (direction.length() || 1); return far * this._cast(from.x, from.y, from.z, direction.x * l, direction.y * l, direction.z * l, false); }
}

// ---------------------------------------------------------------- somebody who can be noticed
export const watchedDefaults = {
  height: 1.7, radius: .3, // m; a lower height when crouching
  visible: 1,              // 0..1: less in the dark, in high grass, in disguise; 0: never seen
  noise: 0,                // m: how far its steps are heard now
  team: '',                // a Brain of the same team does not mind it
  active: true,            // false: gone (dead, in a vehicle)
};
export class Watched {
  constructor(object, settings) { for (const k in settings) if (!(k in watchedDefaults)) fail('JS_BRAIN_SETTING', `watch has no '${k}'; there are ${Object.keys(watchedDefaults).join(', ')}`); Object.assign(this, watchedDefaults, settings); this.object = object; }
  get position() { return this.object.position; }
}

// ---------------------------------------------------------------- one that thinks
export const brainDefaults = {
  team: 'enemy',
  sight: 18, angle: 110, near: 1.5, eye: 1.6, // m, degrees; near: noticed there from any side; eye: m over the feet
  notice: 1.5,             // s to be sure of somebody in full view at the end of its sight; five times faster close by
  hearing: 1, muffled: .5, // how well it hears; what is left of a noise with a wall between
  forget: 5,               // s until it has calmed down
  memory: 1,               // s it still knows where somebody is who has just gone out of sight
  patrol: [],              // places, one after the other; each may have wait (s) and heading. None: it stays at its post
  wait: 1.5, back: false,  // s at each place; back: the same way back instead of round
  walk: 1.5, hurry: 2.4,   // m/s on patrol, and when looking for somebody; the chase has the agent's own speed
  attack: 1.4, before: .35, every: 1.1, // m; s from the start of a blow to its hit; s from blow to blow. attack 0: never
  search: 14, around: 9,   // s and m to look for somebody it has lost
  call: 0,                 // m: how far its shout brings others of its team when it begins a chase
  flee: false,             // true, or brain => boolean: runs away and hides instead
  turn: 5,                 // radians per s when it stands
};
const EVERY = .1; // s between two looks

export class Brain {
  constructor(brains, agent, settings) {
    for (const k in settings) if (!(k in brainDefaults) && k !== 'states') fail('JS_BRAIN_SETTING', `there is no '${k}'; there are ${Object.keys(brainDefaults).join(', ')}, states`);
    if (!agent?.goTo) fail('JS_BRAIN_AGENT', 'needs an agent of a Crowd (navigation.js): brains.add(crowd.add(position), ...)');
    Object.assign(this, brainDefaults, settings); this.brains = brains; this.agent = agent; this.fast = agent.speed;
    /** Each state: {enter(brain), update(brain, seconds) -> the name of the next state or nothing, leave(brain)}. One given here replaces one of the same name. */
    this.states = {...behaviours, ...settings.states};
    /** What it knows. target: who it minds most (a Watched) or null; sees: whether it sees that one now; last: where that one was last known to be; interest: a place to look into. */
    this.awareness = 0; this.target = null; this.sees = false; this.last = new Vector3(); this.way = new Vector3(); this.interest = null; this.sure = false;
    this.known = new Map(); this.post = agent.position.clone(); this.facing = agent.heading; this.index = 0; this.step = 1; this.alarmed = 0; this.hit = 0;
    /** Kept by the states for themselves, emptied at each change; numbers, places and texts only (they are saved). time: s in this state. */
    this.data = {}; this.time = 0; this.state = ''; this.since = (brains.list.length * 7 % 6) / 60;
    /** onChange(state, before); onAttack(target): a blow has hit. */
    this.onChange = null; this.onAttack = null;
  }
  get position() { return this.agent.position; }
  get heading() { return this.agent.heading; }

  /** To another state at once. */
  go(state) {
    const s = this.states[state], before = this.state; if (!s) fail('JS_BRAIN_STATE', `there is no state '${state}'; there are ${Object.keys(this.states).join(', ')}`); if (state === before) return this;
    this.states[before]?.leave?.(this); this.state = state; this.time = 0; this.data = {}; s.enter?.(this); if (this.state === state) this.onChange?.(state, before); return this;
  }
  /** What its senses call for: 'flee', 'chase', 'suspicious', or null. The states that come with it return this. */
  react() { if (this.sure || this.awareness >= .35 && this.sees) { const flee = typeof this.flee === 'function' ? this.flee(this) : this.flee; if (flee) return 'flee'; } return this.sure ? 'chase' : this.interest ? 'suspicious' : null; }

  /** Walks to a place. */
  walkTo(point, speed = this.walk) { this.agent.speed = speed; const g = this.data.goal; if (g && g[0] === point.x && g[1] === point.y && g[2] === point.z && !this.agent.target) return this; this.data.goal = [point.x, point.y, point.z]; this.agent.goTo(point); return this; }
  /** Whether it is as near as it gets to where it was sent. */
  get there() { return this.agent.state === 'arrived' || this.agent.state === 'idle'; }
  stand() { delete this.data.goal; this.agent.halt(); return this; }
  /** Turns to a direction or a place while it stands; true when it looks there. */
  face(to, dt) { const h = typeof to === 'number' ? to : Math.atan2(to.x - this.position.x, to.z - this.position.z), d = turned(h - this.agent.heading), m = this.turn * dt; this.agent.heading += clamp(d, -m, m); return Math.abs(d) <= m + .02; }
  /** Looks left and right of a direction. */
  lookAround(heading, dt) { this.face(heading + 1.1 * Math.sin(this.time * 1.8), dt); }
  /** Whether it sees a place now: near enough, in front of it, nothing between. */
  canSee(point) { const e = this._eye(); return whole(e, point) <= this.sight && this._angle(point) <= this.angle / 360 * Math.PI && !this.brains.sight.blocked(e, point); }
  _eye() { return eye.set(this.position.x, this.position.y + this.eye, this.position.z); }
  _angle(p) { return Math.abs(turned(Math.atan2(p.x - this.position.x, p.z - this.position.z) - this.agent.heading)); }

  /** How much of somebody it sees: 0..1, from five places on the body; less at the edge of its view. */
  look(w) {
    const p = w.position, d = flat(p, this.position), a = this._angle(p), half = this.angle / 360 * Math.PI, close = d < this.near && Math.abs(p.y - this.position.y) < w.height; if (!w.active || w.visible <= 0 || !close && (d > this.sight || a > half)) return 0;
    const e = this._eye(), sx = d > 0 ? (p.z - e.z) / d * w.radius * .9 : 0, sz = d > 0 ? -(p.x - e.x) / d * w.radius * .9 : 0; let n = 0;
    for (const [h, s] of BODY) { place.set(p.x + s * sx, p.y + h * w.height, p.z + s * sz); if (whole(e, place) <= Math.max(this.sight, this.near + 2) && !this.brains.sight.blocked(e, place)) n++; }
    return n / BODY.length * w.visible * (!close && a > .7 * half ? .5 : 1);
  }

  _sense(dt) {
    const {brains} = this; let best = null; this.alarmed = Math.max(0, this.alarmed - dt);
    for (const w of brains.watched) {
      if (w.team === this.team) continue; let k = this.known.get(w); if (!w.active) { this.known.delete(w); continue; } const seen = this.look(w), d = whole(w.position, this.position);
      if (seen > 0) {
        if (!k) this.known.set(w, k = {aware: 0, sees: false, last: w.position.clone(), way: new Vector3(), ago: 0}); if (k.sees) k.way.subVectors(w.position, k.last).divideScalar(dt); else k.way.set(0, 0, 0);
        k.last.copy(w.position); k.sees = true; k.ago = 0; k.aware = d < this.near ? 1 : Math.min(1, k.aware + dt * seen * (1 + 4 * Math.max(0, 1 - d / this.sight)) * (this.alarmed > 0 ? 2 : 1) / this.notice);
      } else if (k) { k.sees = false; k.ago += dt; if (k.aware >= 1 && k.ago <= this.memory) k.last.copy(w.position); else if (this.state !== 'chase' && this.state !== 'search' && (k.aware -= dt / this.forget) <= 0) { this.known.delete(w); continue; } }
      if (w.noise > 0) this._hear(w.position, w.noise, w);
      if (k && (!best || k.sees > best.k.sees || k.sees === best.k.sees && (k.aware > best.k.aware || k.aware === best.k.aware && d < best.d))) best = {w, k, d};
    }
    if (best) { const {w, k} = best; this.target = w; this.sees = k.sees; this.awareness = k.aware; this.last.copy(k.last); this.way.copy(k.way); if (k.aware >= 1) { this.sure = true; this.alarmed = 20; } else if (!k.sees && this.state !== 'chase' && this.state !== 'search') this.sure = false; if (k.sees && k.aware >= .35) (this.interest ??= new Vector3()).copy(k.last); }
    else { this.target = null; this.sees = this.sure = false; this.awareness = 0; }
  }
  /** A noise reaches it: it gets to know the place, not who it was. */
  _hear(point, radius, by) {
    if (by && (by.team === this.team || by === this)) return false; let r = radius * this.hearing; const d = whole(point, this.position); if (d > r) return false;
    ear.set(point.x, point.y + .5, point.z); if (this.brains.sight.blocked(this._eye(), ear)) r *= this.muffled; if (d > r) return false; if (this.sees && this.awareness >= .35) return true;
    (this.interest ??= new Vector3()).copy(point); this.data.fresh = true; if (by && this.known.has(by)) this.known.get(by).last.copy(point); this.last.copy(point); return true;
  }
  /** Tells it where somebody is (a shout, an alarm, a camera): it goes there as if it had just lost sight of them. */
  tell(watched, point = watched.position) { if (this.team === watched.team || !watched.active) return this; let k = this.known.get(watched); if (k?.sees) return this; if (!k) this.known.set(watched, k = {aware: 1, sees: false, last: new Vector3(), way: new Vector3(), ago: 0}); k.aware = 1; k.ago = this.memory + 1; k.last.copy(point); this.target = watched; this.last.copy(point); this.awareness = 1; this.sure = true; this.alarmed = 20; return this; }
  /** Forgets everybody. */
  calm() { this.known.clear(); this.target = this.interest = null; this.awareness = 0; this.sees = this.sure = false; return this; }

  _update(dt) {
    this.since += dt; if (this.since >= EVERY - 1e-6) { this._sense(this.since); this.since = 0; } this.time += dt; this.hit = Math.max(0, this.hit - dt);
    const next = this.states[this.state].update?.(this, dt); if (next && next !== this.state) this.go(next);
  }

  // A place near `middle` (out of sight from here, and not where another is looking) that has not been looked at, or null.
  _spot(middle, within) {
    const {brains} = this, been = this.data.been ??= []; let best = null, most = -Infinity;
    for (let i = 0; i < 8; i++) {
      const p = brains.crowd.nav.random(() => brains.random(), {near: middle, within}); if (!p) return null; let score = -flat(p, middle) / within - .4 * flat(p, this.position) / within + .6 * ((p.x - middle.x) * this.way.x + (p.z - middle.z) * this.way.z) / (within * (this.way.length() || 1));
      if (brains.sight.blocked(this._eye(), ear.set(p.x, p.y + .8, p.z))) score += 1; for (let k = 0; k < been.length; k += 2) if ((been[k] - p.x) ** 2 + (been[k + 1] - p.z) ** 2 < 9) score -= 2;
      for (const b of brains.list) if (b !== this && b.data.goal && b.state === 'search' && (b.data.goal[0] - p.x) ** 2 + (b.data.goal[2] - p.z) ** 2 < 16) score -= 1.5;
      if (score > most) { most = score; best = p; }
    }
    been.push(best.x, best.z); return best;
  }
  // A place to hide: out of sight of `from`, away from it, and not past it.
  _hide(from) {
    const {brains} = this, e = {x: from.x, y: from.y + 1.5, z: from.z}, now = flat(from, this.position); let best = null, most = -Infinity;
    for (let i = 0; i < 14; i++) {
      const p = brains.crowd.nav.random(() => brains.random(), {near: this.position, within: 22}); if (!p) return null; const d = flat(p, from), w = flat(p, this.position), past = w > 0 && now > 0 ? ((p.x - this.position.x) * (from.x - this.position.x) + (p.z - this.position.z) * (from.z - this.position.z)) / (w * now) : 0;
      const score = Math.min(d, 25) - .3 * w - 12 * Math.max(0, past) + (brains.sight.blocked(e, ear.set(p.x, p.y + 1, p.z)) ? 10 : 0); if (score > most) { most = score; best = p; }
    }
    return best;
  }
}
const eye = new Vector3(), ear = new Vector3(), place = new Vector3(), BODY = [[.93, 0], [.6, 0], [.2, 0], [.65, 1], [.65, -1]];
const strike = b => b.attack > 0 && b.sees && whole(b.position, b.target.position) <= b.attack;

/** The states that come with every Brain; use or replace them: {states: {search: {...}}}. */
export const behaviours = {
  patrol: { // from place to place, or at its post
    enter(b) { b.interest = null; },
    update(b, dt) {
      const r = b.react(); if (r) return r; const {data: d, patrol: way} = b;
      if (!way.length) { if (flat(b.position, b.post) > .6 && !d.home) b.walkTo(b.post); else if (b.there) { d.home = 1; b.face(b.facing, dt); } if (d.home && flat(b.position, b.post) > 1.5) delete d.home; return; }
      const p = way[b.index %= way.length]; if (!d.wait) { b.walkTo(p); if (b.there && b.time > .2) d.wait = b.time; return; }
      if (b.time - d.wait < (p.wait ?? b.wait)) { b.lookAround(p.heading ?? (d.heading ??= b.heading), dt); return; }
      delete d.wait; delete d.heading; if (way.length > 1) { if (b.back && (b.index + b.step < 0 || b.index + b.step >= way.length)) b.step = -b.step; b.index = (b.index + b.step + way.length) % way.length; }
    },
  },
  suspicious: { // something was there: looks, goes to see, looks around
    enter(b) { b.stand(); },
    update(b, dt) {
      const r = b.react(); if (r && r !== 'suspicious') return r; const {data: d} = b; if (!b.interest) return 'patrol';
      if (d.fresh || b.sees) { delete d.fresh; delete d.at; } if (b.time < .7) { b.face(b.interest, dt); d.heading = b.heading; return; }
      if (!d.at) { b.walkTo(b.interest, b.walk * 1.2); if (b.there && b.time > .9 || flat(b.position, b.interest) < .6) { d.at = b.time; d.heading = b.heading; b.stand(); } return; }
      b.lookAround(d.heading, dt); if (b.time - d.at > 2.5) { b.interest = null; return 'patrol'; }
    },
  },
  chase: {
    enter(b) { b.interest = null; if (b.call > 0) for (const o of b.brains.list) if (o !== b && o.team === b.team && whole(o.position, b.position) <= b.call) o.tell(b.target, b.last); },
    update(b) {
      const r = b.react(); if (r === 'flee') return r; if (!b.target) return 'patrol'; if (strike(b)) return 'attack'; const k = b.known.get(b.target), {agent, data: d} = b;
      if (b.sees || k.ago <= b.memory) { agent.speed = b.fast; if (agent.target !== b.target) { delete d.goal; agent.follow(b.target, Math.max(.3, Math.min(b.attack * .8, 1.2))); } return; }
      if (!d.lost) { d.lost = 1; b.walkTo(place.copy(b.last).addScaledVector(b.way, .5), b.fast); return; } b.walkTo(d.goal ? place.fromArray(d.goal) : b.last, b.fast); if (b.there) return 'search';
    },
    leave(b) { if (b.agent.target) b.agent.halt(); b.agent.speed = b.walk; },
  },
  attack: { // a blow has a start, when it can still be dodged, and a hit
    enter(b) { b.stand(); },
    update(b, dt) {
      const r = b.react(); if (r === 'flee') return r; const {data: d, target: t} = b; if (!t) return 'patrol'; b.face(t.position, dt);
      if (d.blow === undefined) { if (!strike(b) && (!b.sees || whole(b.position, t.position) > b.attack * 1.15)) return 'chase'; if (b.hit <= 0 && b.face(t.position, dt)) { d.blow = b.time; b.hit = b.every; } return; }
      if (b.time - d.blow >= b.before) { delete d.blow; if (b.sees && whole(b.position, t.position) <= b.attack * 1.25) b.onAttack?.(t); }
    },
  },
  search: { // where it lost somebody, then behind the things around
    enter(b) { b.interest = null; b.stand(); b.data.from = b.last.toArray(); b.data.look = 0; b.data.heading = b.heading; },
    update(b, dt) {
      if (b.sees && b.awareness >= 1) return b.react(); const {data: d} = b; if (b.time > b.search) { b.known.clear(); b.sure = false; b.awareness = 0; b.target = null; return 'patrol'; }
      if (b.interest) { d.from = b.interest.toArray(); b.interest = null; d.been = []; b.walkTo(place.fromArray(d.from), b.hurry); d.look = -1; }
      if (d.look >= 0) { b.lookAround(d.heading, dt); if (b.time - d.look < 1.6) return; if (!b.brains._may()) return; const p = b._spot(place.fromArray(d.from).clone(), b.around); if (!p) { d.look = b.time; return; } d.look = -1; b.walkTo(p, b.hurry); return; }
      if (b.there) { d.look = b.time; d.heading = b.heading; }
    },
  },
  flee: {
    enter(b) { b.interest = null; },
    update(b, dt) {
      const {data: d} = b, k = b.target && b.known.get(b.target); if (!k) return 'patrol'; const danger = b.sees || flat(b.last, b.position) < 5;
      if (d.goal && !b.there) { d.calm = b.time; return; } if (d.goal && !danger) { b.face(b.last, dt); if (b.time - (d.calm ?? 0) > b.forget) { b.calm(); return 'patrol'; } return; }
      if (d.next > b.time || !b.brains._may()) return; const p = b._hide(b.last); d.next = b.time + .5; if (p) { delete d.goal; b.walkTo(p, b.fast); d.calm = b.time; }
    },
  },
};

// ---------------------------------------------------------------- all of them
export class Brains {
  /** @param level what hides: an Object3D, a list, or a Sight. @param crowd the Crowd (navigation.js) the agents are in. */
  constructor(level, crowd, {seed = 1} = {}) { if (!crowd?.nav) fail('JS_BRAIN_CROWD', 'needs a Crowd of navigation.js: new Brains(level, new Crowd(nav))'); this.sight = level instanceof Sight ? level : new Sight(level); this.crowd = crowd; this.watched = []; this.list = []; this.seed = seed; this.stats = {ms: 0, rays: 0}; this.choices = 0; }
  /** Somebody who can be seen and heard: any object with a position. Set height, noise, visible, active of what it returns as they change. */
  watch(object, settings = {}) { if (!object?.position) fail('JS_BRAIN_TARGET', 'watch needs an object with a position'); const w = new Watched(object, settings); this.watched.push(w); return w; }
  unwatch(watched) { const k = this.watched.indexOf(watched); if (k >= 0) this.watched.splice(k, 1); for (const b of this.list) { b.known.delete(watched); if (b.target === watched) { b.target = null; b.sees = b.sure = false; b.awareness = 0; } } }
  add(agent, settings = {}) { const b = new Brain(this, agent, settings); this.list.push(b); b.go('patrol'); return b; }
  /** The agent stays in the crowd: crowd.remove(brain.agent). */
  remove(brain) { const k = this.list.indexOf(brain); if (k >= 0) this.list.splice(k, 1); }
  /** A noise at a place, heard up to `radius` m away (half as far through a wall). by: the Watched or Brain who made it. Returns who heard it. */
  noise(point, radius, by = null) { return this.list.filter(b => b._hear(point, radius, by)); }
  /** Before crowd.update. */
  update(seconds) { const start = performance.now(), dt = Math.min(seconds, .1), rays = this.sight.rays; if (!(dt > 0)) return; this.choices = 0; for (const b of [...this.list]) b._update(dt); this.stats.rays = this.sight.rays - rays; this.stats.ms = performance.now() - start; }
  _may() { return this.choices++ < 2; } // places to search or hide are chosen by two of them at a time
  random() { this.seed = (Math.imul(this.seed, 1664525) + 1013904223) >>> 0; let t = this.seed; t = Math.imul(t ^ t >>> 15, 0x2c1b3c6d); t = Math.imul(t ^ t >>> 12, 0x297a2d39); return ((t ^ t >>> 15) >>> 0) / 4294967296; }

  /** For a saved game: what everybody knows and does. The same agents and watched have to be added in the same order before fromJSON. */
  toJSON() {
    const v = p => p && p.toArray(); return {engineBrains: 1, seed: this.seed, brains: this.list.map(b => ({at: v(b.position), heading: b.heading, state: b.state, time: b.time, since: b.since, data: structuredClone(b.data), index: b.index, step: b.step, alarmed: b.alarmed, hit: b.hit, sure: b.sure, sees: b.sees, awareness: b.awareness, target: this.watched.indexOf(b.target), last: v(b.last), way: v(b.way), interest: v(b.interest),
      known: [...b.known].map(([w, k]) => ({who: this.watched.indexOf(w), aware: k.aware, sees: k.sees, last: v(k.last), way: v(k.way), ago: k.ago}))}))};
  }
  fromJSON(saved) {
    if (typeof saved === 'string') saved = JSON.parse(saved); if (saved?.engineBrains !== 1 || saved.brains?.length !== this.list.length) fail('JS_BRAIN_SAVE', saved?.engineBrains === 1 ? `saved with ${saved.brains?.length} brains, there are ${this.list.length}` : 'is not saved brains');
    const bad = saved.brains.find((s, i) => !this.list[i].states[s.state] || s.target >= this.watched.length || s.known.some(k => !this.watched[k.who])); if (bad) fail('JS_BRAIN_SAVE', `needs the state '${bad.state}' and the watched that were there`); const v = p => p ? new Vector3().fromArray(p) : null; this.seed = saved.seed;
    saved.brains.forEach((s, i) => {
      const b = this.list[i]; b.agent.halt(); b.agent.teleport(v(s.at)); b.agent.heading = s.heading; b.known = new Map(s.known.map(k => [this.watched[k.who], {aware: k.aware, sees: k.sees, last: v(k.last), way: v(k.way), ago: k.ago}]));
      b.data = structuredClone(s.data); for (const k of ['state', 'time', 'since', 'index', 'step', 'alarmed', 'hit', 'sure', 'sees', 'awareness']) b[k] = s[k]; b.target = this.watched[s.target] ?? null; b.last = v(s.last); b.way = v(s.way); b.interest = v(s.interest);
      const g = b.data.goal; if (g) { delete b.data.goal; b.walkTo(v(g), b.state === 'chase' || b.state === 'flee' ? b.fast : b.state === 'search' ? b.hurry : b.walk); }
    }); return this;
  }
}

/** What a Brain sees, on the floor: green, yellow, red. Add it to the scene and call update() each frame. height: m over the feet at which walls count. */
export class SightHelper extends Mesh {
  constructor(brain, {rays = 64, height = 1, opacity = .3} = {}) {
    const g = new BufferGeometry(), index = []; for (let i = 0; i < rays; i++) index.push(0, i + 1, i + 2); g.setAttribute('position', new BufferAttribute(new Float32Array(3 * (rays + 2)), 3)); g.setIndex(index);
    super(g, new MeshBasicMaterial({transparent: true, opacity, depthWrite: false, side: DoubleSide})); this.brain = brain; this.rays = rays; this.height = height; this.frustumCulled = false; this.renderOrder = 1; this.userData.navigation = this.userData.sight = false; this.colours = {calm: new Color(0x35d07a), wary: new Color(0xffc21f), sure: new Color(0xff3b28)}; this.update();
  }
  update() {
    const {brain: b, rays} = this, p = this.geometry.attributes.position, half = b.angle / 360 * Math.PI, d = new Vector3(), from = new Vector3(b.position.x, b.position.y + this.height, b.position.z); this.position.set(b.position.x, b.position.y + .06, b.position.z);
    for (let i = 0; i <= rays; i++) { const a = b.heading - half + 2 * half * i / rays; d.set(Math.sin(a), 0, Math.cos(a)); const r = b.brains.sight.reach(from, d, b.sight); p.setXYZ(i + 1, d.x * r, 0, d.z * r); } p.needsUpdate = true;
    this.material.color.copy(b.sure ? this.colours.sure : b.interest || b.state === 'search' || b.awareness > .05 ? this.colours.wary : this.colours.calm); return this;
  }
}

// save.js: a Brain is saved with its Brains; the rest is made by the game's code.
for (const c of [Sight, Watched, Brain]) c.prototype[Symbol.for('engine.part')] = true;
