// Where characters can walk, the way there, and many of them at once without walking into each other.
//
//   import {NavMesh, Crowd} from '../js/engine/navigation.js';
//   const nav = new NavMesh(level, {radius: .35, height: 1.8});      // level: the meshes of ground, walls, stairs
//   const path = nav.findPath(from, to);                             // {points: Vector3[], complete, length} or null
//   const crowd = new Crowd(nav), guard = crowd.add(position, {speed: 3});
//   guard.follow(player);   each frame: crowd.update(seconds); mesh.position.copy(guard.position); mesh.rotation.y = guard.heading;
//
// The triangles are put into a grid of cells; what is flat enough, high enough and far enough from walls and edges becomes rectangles,
// one above the other where there are bridges and floors. Plain JavaScript: the same steps and results in a browser.
// Docs: spec/js-navigation-v1.md.
import {BufferAttribute, BufferGeometry, DoubleSide, BackSide, Box3, LineBasicMaterial, LineSegments, Matrix4, Vector3} from 'three';

const TILE = 32, EPS = 1e-4, SIDES = [[1, 0], [0, 1], [-1, 0], [0, -1]]; // +x +z -x -z
const fail = (code, text) => { throw Error(`${code}: ${text}`); };
const clamp = (v, a, b) => v < a ? a : v > b ? b : v, keyOf = (x, z) => x * 67108864 + z;

// Over 0: c is to the right of a -> b, seen from above with x to the right and z down.
const turn = (ax, az, bx, bz, cx, cz) => (bx - ax) * (cz - az) - (bz - az) * (cx - ax);
// Where the line from a through b passes an opening.
const across = (ax, az, bx, bz, l) => { if (l.side & 1) { const x = bz === az ? bx : ax + (l.at - az) / (bz - az) * (bx - ax); return [clamp(x, l.lo, l.hi), l.at]; } const z = bx === ax ? bz : az + (l.at - ax) / (bx - ax) * (bz - az); return [l.at, clamp(z, l.lo, l.hi)]; };

/** The least first; entries are {f}. */
class Heap {
  constructor() { this.a = []; }
  get size() { return this.a.length; }
  push(e) { const a = this.a; let i = a.length; a.push(e); while (i > 0) { const p = i - 1 >> 1; if (a[p].f <= e.f) break; a[i] = a[p]; i = p; } a[i] = e; }
  pop() {
    const a = this.a, top = a[0], e = a.pop(), n = a.length; if (n === 0) return top; let i = 0;
    for (;;) { let k = 2 * i + 1; if (k >= n) break; if (k + 1 < n && a[k + 1].f < a[k].f) k++; if (a[k].f >= e.f) break; a[i] = a[k]; i = k; }
    a[i] = e; return top;
  }
}

// ---------------------------------------------------------------- the triangles of an object, in the world
function trianglesOf(object) {
  let out = new Float64Array(0), flags = out, filled = 0; const a = new Vector3(), b = new Vector3(), c = new Vector3(), n = new Vector3(), m = new Matrix4(), box = new Box3();
  object.updateWorldMatrix(true, true);
  const visit = (o, block) => {
    const how = o.userData.navigation; if (how === false) return; block ||= how === 'block';
    if (o.isTerrain) { if (o.cells > 400) fail('JS_NAV_OBJECT', `'${o.name}': a land of ${o.cells} x ${o.cells} squares is too fine for one NavMesh. Give the part where they walk: land.part(x, z, size), at most ${Math.floor(400 * o.spacing)} m`); const e = o.matrixWorld.elements; visit(o.part(e[12], e[14]), block); return; }
    if (o.isMesh && o.geometry.attributes.position) {
      if (o.isSkinnedMesh || o.isBatchedMesh) fail('JS_NAV_OBJECT', `'${o.name}': a SkinnedMesh or BatchedMesh cannot be ground or wall; set userData.navigation = false, or give a simple Mesh`);
      const g = o.geometry, p = g.attributes.position, index = g.index, end = Math.min((index ?? p).count, g.drawRange.start + g.drawRange.count), many = Array.isArray(o.material);
      { const room = filled + Math.max(0, Math.ceil((end - g.drawRange.start) / 3)) * (o.isInstancedMesh ? o.count : 1); if (room * 9 > out.length) { const more = Math.max(room, Math.min(2 * filled, filled + 1e5)), now = new Float64Array(9 * more), then = new Float64Array(2 * more); now.set(out.subarray(0, 9 * filled)); then.set(flags.subarray(0, 2 * filled)); out = now; flags = then; } }
      for (let k = 0, count = o.isInstancedMesh ? o.count : 1; k < count; k++) {
        if (o.isInstancedMesh) { o.getMatrixAt(k, m); m.premultiply(o.matrixWorld); } else m.copy(o.matrixWorld);
        const flip = m.determinant() < 0 ? -1 : 1;
        for (let i = g.drawRange.start; i + 2 < end; i += 3) {
          a.fromBufferAttribute(p, index ? index.getX(i) : i).applyMatrix4(m); b.fromBufferAttribute(p, index ? index.getX(i + 1) : i + 1).applyMatrix4(m); c.fromBufferAttribute(p, index ? index.getX(i + 2) : i + 2).applyMatrix4(m);
          const ux = b.x - a.x, uy = b.y - a.y, uz = b.z - a.z, vx = c.x - a.x, vy = c.y - a.y, vz = c.z - a.z; n.set(uy * vz - uz * vy, uz * vx - ux * vz, ux * vy - uy * vx);
          const l = n.length(); if (!(l > 0) || !Number.isFinite(l)) continue;
          const material = many ? o.material[g.groups.find(q => i >= q.start && i < q.start + q.count)?.materialIndex ?? 0] : o.material, side = material?.side;
          let ny = flip * n.y / l, single = 1; if (side === BackSide) ny = -ny; else if (side === DoubleSide) { ny = Math.abs(ny); single = 0; }
          { const k = 9 * filled; out[k] = a.x; out[k + 1] = a.y; out[k + 2] = a.z; out[k + 3] = b.x; out[k + 4] = b.y; out[k + 5] = b.z; out[k + 6] = c.x; out[k + 7] = c.y; out[k + 8] = c.z; flags[2 * filled] = block ? 0 : ny; flags[2 * filled + 1] = single && ny > EPS ? 1 : 0; filled++; }
          box.expandByPoint(a); box.expandByPoint(b); box.expandByPoint(c);
        }
      }
    }
    for (const child of o.children) visit(child, block);
  };
  visit(object, false); return 9 * filled === out.length ? {points: out, flags, box} : {points: out.slice(0, 9 * filled), flags: flags.slice(0, 2 * filled), box};
}

// A convex polygon (x, y, z ...) cut at v = at on one axis; the part where sign * (v - at) >= 0. Returns the number of points.
function cut(from, n, to, axis, at, sign) {
  let out = 0;
  for (let i = 0; i < n; i++) {
    const p = 3 * i, q = 3 * ((i + 1) % n), d = sign * (from[p + axis] - at), e = sign * (from[q + axis] - at);
    if (d >= 0) { to[out++] = from[p]; to[out++] = from[p + 1]; to[out++] = from[p + 2]; }
    if (d > 0 && e < 0 || d < 0 && e > 0) { const t = d / (d - e); for (let k = 0; k < 3; k++) to[out++] = k === axis ? at : from[p + k] + t * (from[q + k] - from[p + k]); }
  }
  return out / 3;
}

/** A piece of floor: cells x0..x1, z0..z1 (x1, z1 not included) of one height layer. Walking straight inside it is always possible. */
class Area {
  constructor(tile, x0, z0, x1, z1, cell) { this.tile = tile; this.x0 = x0; this.z0 = z0; this.x1 = x1; this.z1 = z1; this.left = x0 * cell; this.back = z0 * cell; this.right = x1 * cell; this.front = z1 * cell; this.y = 0; this.links = []; this.out = []; this.dead = false; this.island = 0; this.stamp = 0; this.f = 0; this.g = 0; this.cx = 0; this.cz = 0; this.lx = 0; this.lz = 0; this.rx = 0; this.rz = 0; this.from = null; this.link = null; }
}

export const defaults = {
  radius: .35, height: 1.8,   // m, of who walks: this far from walls and edges, this much room above
  maxSlope: 45, stepHeight: .3, // degrees, m
  cell: null,                 // m, of the grid; null: a third of the radius. Larger: faster to build, coarser
};

export class NavMesh {
  /** @param level an Object3D or a list: what is walked on and what is in the way. userData.navigation = false leaves an object out, 'block' makes it only an obstacle. */
  constructor(level = [], settings = {}) {
    for (const k in settings) if (!(k in defaults)) fail('JS_NAV_SETTING', `there is no '${k}'; there are ${Object.keys(defaults).join(', ')}`);
    const s = this.settings = {...defaults, ...settings}, slope = Math.tan(s.maxSlope * Math.PI / 180);
    if (!(s.radius > 0 && s.height > 0 && s.stepHeight >= 0 && s.maxSlope >= 0 && s.maxSlope < 90)) fail('JS_NAV_SETTING', 'radius and height must be over 0, maxSlope from 0 to under 90');
    if (s.height < 2 * s.stepHeight) fail('JS_NAV_SETTING', 'height must be at least twice stepHeight');
    const most = slope > 0 ? Math.max(s.stepHeight, .01) / slope : Infinity; s.cell ??= Math.min(s.radius / 3, most);
    if (!(s.cell > 0) || s.cell > most * 1.0001) fail('JS_NAV_CELL', `cell ${s.cell} is too large: at most stepHeight / tan(maxSlope) = ${most.toFixed(3)}, or slopes and steps cannot be told apart`);
    this.cell = s.cell; this.tiles = new Map(); this.sources = new Map(); this.byTile = new Map(); this.jumps = []; this.stamp = 0; this.islands = false;
    /** Goes up when the floor changes. */
    this.version = 0; this.epoch = 0; this.pending = new Set(); this.stats = {triangles: 0, tiles: 0, areas: 0, ms: 0};
    this.add(...[level].flat());
  }

  /** More of the level, or something put in the way (a crate, a closed door). Only the floor around it is made again. */
  add(...objects) { const dirty = new Set(); for (const o of objects) { if (!o?.isObject3D) fail('JS_NAV_OBJECT', 'needs an Object3D'); if (this.sources.has(o)) this._take(o, dirty); this._put(o, dirty); } this.epoch++; this._build(dirty); return this; }
  /** After an object given before has moved, or changed its shape. */
  refresh(...objects) { return this.add(...objects); }
  remove(...objects) { const dirty = new Set(); for (const o of objects) if (this.sources.has(o)) this._take(o, dirty); this.epoch++; this._build(dirty); return this; }
  /** As add and remove, but the floor is made by the next calls of work(ms), a part each time (world.js does that). Only who walks there looks for another way. */
  addLater(...objects) { for (const o of objects) { if (this.sources.has(o)) this._take(o, this.pending); this._put(o, this.pending); } return this; }
  removeLater(...objects) { for (const o of objects) if (this.sources.has(o)) this._take(o, this.pending); return this; }
  /** Makes floor for about `ms`; true when there is no more to do. */
  work(ms = 2) { if (this.pending.size) this._build(this.pending, performance.now() + ms); return !this.pending.size; }

  /** A way that is not walked: a jump over a gap, a drop from a wall, a ladder. both: also back. cost: in m, instead of the distance.
   * Agents of a Crowd go straight across it and have it in `agent.link` meanwhile. */
  link(from, to, {both = false, cost = null, name = ''} = {}) {
    const jump = {from: new Vector3().copy(from), to: new Vector3().copy(to), both, cost: cost ?? from.distanceTo(to), name}; this.jumps.push(jump); this._bind(); this.version++; this.epoch++; return jump;
  }
  unlink(jump) { const k = this.jumps.indexOf(jump); if (k >= 0) { this._loose(jump); this.jumps.splice(k, 1); this._bind(); this.version++; this.epoch++; } }

  _around(box, call) { const r = this.settings.radius + 2 * this.cell, s = TILE * this.cell; if (box.isEmpty()) return; for (let x = Math.floor((box.min.x - r) / s); x <= Math.floor((box.max.x + r) / s); x++) for (let z = Math.floor((box.min.z - r) / s); z <= Math.floor((box.max.z + r) / s); z++) call(x, z); }
  _put(object, dirty) {
    const t = trianglesOf(object), r = this.settings.radius + 2 * this.cell, s = TILE * this.cell, p = t.points, {min, max} = t.box, tiles = t.box.isEmpty() ? 0 : (max.x - min.x) / s * ((max.z - min.z) / s);
    if (tiles > 4e5) fail('JS_NAV_SIZE', `'${object.name}' covers ${Math.round(tiles * TILE * TILE / 1e6)} million cells; use a larger cell, or leave far ground out`);
    this.sources.set(object, t); this.stats.triangles += t.flags.length / 2; t.tiles = new Map();
    for (let i = 0; i < p.length; i += 9) {
      const x0 = Math.floor((Math.min(p[i], p[i + 3], p[i + 6]) - r) / s), x1 = Math.floor((Math.max(p[i], p[i + 3], p[i + 6]) + r) / s), z0 = Math.floor((Math.min(p[i + 2], p[i + 5], p[i + 8]) - r) / s), z1 = Math.floor((Math.max(p[i + 2], p[i + 5], p[i + 8]) + r) / s);
      for (let x = x0; x <= x1; x++) for (let z = z0; z <= z1; z++) { const k = keyOf(x, z); let list = t.tiles.get(k); if (!list) { t.tiles.set(k, list = []); dirty.add(k); let all = this.byTile.get(k); if (!all) this.byTile.set(k, all = {x, z, sources: new Set()}); all.sources.add(t); } list.push(i); }
    }
  }
  _take(object, dirty) { const t = this.sources.get(object); this.sources.delete(object); this.stats.triangles -= t.flags.length / 2; for (const k of t.tiles.keys()) { this.byTile.get(k).sources.delete(t); dirty.add(k); } }

  _build(dirty, until = Infinity) {
    if (!dirty.size) return; const start = performance.now(), relink = new Map();
    for (const k of dirty) {
      if (until < Infinity && relink.size && performance.now() > until) break; dirty.delete(k); this.pending.delete(k);
      const at = this.byTile.get(k); if (!at) continue; const {x, z, sources} = at, old = this.tiles.get(k); if (old) for (const a of old.areas) a.dead = true;
      const tile = sources.size ? this._tile(x, z, k, sources) : null; if (tile) this.tiles.set(k, tile); else this.tiles.delete(k); if (!sources.size) this.byTile.delete(k);
      for (const [dx, dz] of [[0, 0], ...SIDES]) relink.set(keyOf(x + dx, z + dz), 1);
    }
    for (const k of relink.keys()) { const t = this.tiles.get(k); if (t) this._join(t); }
    this._bind(); this.version++; let areas = 0; for (const t of this.tiles.values()) areas += t.areas.length; Object.assign(this.stats, {tiles: this.tiles.size, areas, ms: performance.now() - start});
  }

  // One square of TILE x TILE cells, with a border as wide as the radius around it.
  _tile(tx, tz, key, sources) {
    const {radius, height, stepHeight, maxSlope} = this.settings, c = this.cell, b = Math.ceil(radius / c) + 1, n = TILE + 2 * b, gx = tx * TILE - b, gz = tz * TILE - b, flat = Math.cos(maxSlope * Math.PI / 180) - 1e-6;
    const w = this.work ??= {}; if (w.n !== n) Object.assign(w, {n, head: new Int32Array(n * n), lo: [], hi: [], base: [], back: [], next: [], wx0: [], wx1: [], wz0: [], wz1: [], p: new Float64Array(48), q: new Float64Array(48), r: new Float64Array(48)});
    const {head, lo, hi, base, back, next, wx0, wx1, wz0, wz1, p, q, r} = w; head.fill(-1); let used = 0;
    // What is solid in each column: from lo to hi; base: the highest floor in it; back: seen from below it is the inside of something;
    // wx0..wz1: where in the cell its walls are, as far as is known.
    const put = (col, a, z, floor, inside, X0, X1, Z0, Z1) => {
      let prev = -1, s = head[col];
      while (s >= 0 && hi[s] < a - .01) { prev = s; s = next[s]; }
      while (s >= 0 && lo[s] <= z + .01) { if (lo[s] < a) { a = lo[s]; inside = back[s]; } if (hi[s] > z) z = hi[s]; if (base[s] > floor) floor = base[s]; if (wx0[s] < X0) X0 = wx0[s]; if (wx1[s] > X1) X1 = wx1[s]; if (wz0[s] < Z0) Z0 = wz0[s]; if (wz1[s] > Z1) Z1 = wz1[s]; s = next[s]; }
      const i = used++; lo[i] = a; hi[i] = z; base[i] = floor; back[i] = inside; next[i] = s; wx0[i] = X0; wx1[i] = X1; wz0[i] = Z0; wz1[i] = Z1; if (prev < 0) head[col] = i; else next[prev] = i;
    };
    for (const {points, flags, tiles} of sources) for (const i of tiles.get(key)) {
      const ny = flags[2 * (i / 9)], inside = flags[2 * (i / 9) + 1], ax = points[i], ay = points[i + 1], az = points[i + 2], ux = points[i + 3] - ax, uy = points[i + 4] - ay, uz = points[i + 5] - az, vx = points[i + 6] - ax, vy = points[i + 7] - ay, vz = points[i + 8] - az;
      const Nx = uy * vz - uz * vy, Ny = uz * vx - ux * vz, Nz = ux * vy - uy * vx, upright = Math.abs(Ny) < .05 * Math.sqrt(Nx * Nx + Ny * Ny + Nz * Nz), sx = upright ? 0 : -Nx / Ny, sz = upright ? 0 : -Nz / Ny, spread = (Math.abs(sx) + Math.abs(sz)) * c / 2;
      const z0 = Math.max(0, Math.floor(Math.min(az, az + uz, az + vz) / c) - gz), z1 = Math.min(n - 1, Math.floor(Math.max(az, az + uz, az + vz) / c) - gz);
      for (let z = z0; z <= z1; z++) {
        for (let k = 0; k < 9; k++) p[k] = points[i + k]; let m = cut(p, 3, q, 2, (gz + z) * c, 1); if (m < 1) continue; m = cut(q, m, p, 2, (gz + z + 1) * c, -1); if (m < 1) continue;
        let left = Infinity, right = -Infinity, low = Infinity, high = -Infinity, rear = Infinity, fore = -Infinity; for (let k = 0; k < m; k++) { const x = p[3 * k], y = p[3 * k + 1], v = p[3 * k + 2]; if (v < rear) rear = v; if (v > fore) fore = v; if (x < left) left = x; if (x > right) right = x; if (y < low) low = y; if (y > high) high = y; }
        if (!upright && (fore - rear) < 1e-6 * c) continue; // it only touches the row
        const x0 = Math.max(0, Math.floor(left / c + (upright ? 0 : 1e-6)) - gx), x1 = Math.min(n - 1, (upright ? Math.floor(right / c) : Math.ceil(right / c - 1e-6) - 1) - gx);
        for (let x = x0; x <= x1; x++) {
          if (upright) { let k = cut(p, m, q, 0, (gx + x) * c, 1); k = k ? cut(q, k, r, 0, (gx + x + 1) * c, -1) : 0; if (!k) continue; let a = Infinity, e = -Infinity, X0 = Infinity, X1 = -Infinity, Z0 = Infinity, Z1 = -Infinity; for (let j = 0; j < k; j++) { const u = r[3 * j], y = r[3 * j + 1], v = r[3 * j + 2]; if (y < a) a = y; if (y > e) e = y; if (u < X0) X0 = u; if (u > X1) X1 = u; if (v < Z0) Z0 = v; if (v > Z1) Z1 = v; } put(z * n + x, a, e, -Infinity, inside, X0 / c - gx, X1 / c - gx, Z0 / c - gz, Z1 / c - gz); }
          else { const y = ay + sx * ((gx + x + .5) * c - ax) + sz * ((gz + z + .5) * c - az), a = clamp(y - spread, low, high), e = clamp(y + spread, low, high); if (ny >= flat) put(z * n + x, a, e, clamp(y, low, high), inside, Infinity, -Infinity, Infinity, -Infinity); else put(z * n + x, a, e, -Infinity, inside, Math.max(x, left / c - gx), Math.min(x + 1, right / c - gx), rear / c - gz, fore / c - gz); }
        }
      }
    }
    // The floors: high enough, and not the inside of a closed shape.
    const start = new Int32Array(n * n + 1), Y = [], top = []; let count = 0;
    for (let col = 0; col < n * n; col++) { start[col] = count; for (let s = head[col]; s >= 0; s = next[s]) { const up = next[s], ceiling = up < 0 ? Infinity : lo[up]; if (hi[s] - base[s] > stepHeight + EPS || ceiling - hi[s] < height || up >= 0 && back[up]) continue; Y.push(base[s]); top.push(ceiling); count++; } } start[n * n] = count;
    if (!count) return null;
    const meets = (y, t, col) => { for (let s = start[col]; s < start[col + 1]; s++) if (Math.abs(Y[s] - y) <= stepHeight + EPS && Math.min(t, top[s]) - Math.max(y, Y[s]) >= height - stepHeight) return s; return -1; };
    // What stops a floor of height y at a column: the walls in the way, or the whole cell (an edge).
    const stopAt = (y, u, v) => { let X0 = Infinity, X1 = -Infinity, Z0 = Infinity, Z1 = -Infinity; for (let s = head[v * n + u]; s >= 0; s = next[s]) if (hi[s] > y + stepHeight + EPS && lo[s] < y + height) { if (!(wx0[s] <= wx1[s])) return stops.push(u, u + 1, v, v + 1) - 4; X0 = Math.min(X0, wx0[s]); X1 = Math.max(X1, wx1[s]); Z0 = Math.min(Z0, wz0[s]); Z1 = Math.max(Z1, wz1[s]); } return X0 <= X1 ? stops.push(X0, X1, Z0, Z1) - 4 : stops.push(u, u + 1, v, v + 1) - 4; };
    const away = (k, x, z) => { const u = x + .5, v = z + .5, dx = u - clamp(u, stops[k], stops[k + 1]), dz = v - clamp(v, stops[k + 2], stops[k + 3]); return dx * dx + dz * dz; };
    const near = new Int32Array(4 * count).fill(-1), stop = new Int32Array(count), stops = [], far = new Float64Array(count).fill(Infinity), queue = [], limit = (radius / c) ** 2 - EPS, X = new Int16Array(count), Z = new Int16Array(count);
    for (let z = 0; z < n; z++) for (let x = 0; x < n; x++) for (let s = start[z * n + x]; s < start[z * n + x + 1]; s++) {
      X[s] = x; Z[s] = z;
      for (let d = 0; d < 4; d++) { const u = x + SIDES[d][0], v = z + SIDES[d][1]; if (u < 0 || v < 0 || u >= n || v >= n) continue; const o = meets(Y[s], top[s], v * n + u); near[4 * s + d] = o; if (o < 0) { const k = stopAt(Y[s], u, v), f = away(k, x, z); if (f < far[s]) { far[s] = f; stop[s] = k; queue.push(s); } } }
    }
    // How far each floor is from what stops it, up to the radius.
    for (let i = 0; i < queue.length; i++) { const s = queue[i]; for (let k = 0; k < 8; k++) { let o = near[4 * s + (k & 3)]; if (o >= 0 && k > 3) o = near[4 * o + (k + 1 & 3)]; if (o < 0) continue; const d = away(stop[s], X[o], Z[o]); if (d < far[o] && d < limit) { far[o] = d; stop[o] = stop[s]; queue.push(o); } } }
    const keep = s => s >= 0 && far[s] >= limit, tile = {key, x: tx, z: tz, start: new Int32Array(TILE * TILE + 1), y: null, top: null, area: [], areas: []}, y = [], ceilings = [], id = new Int32Array(count).fill(-1);
    for (let z = 0; z < TILE; z++) for (let x = 0; x < TILE; x++) { tile.start[z * TILE + x] = y.length; const col = (z + b) * n + x + b; for (let s = start[col]; s < start[col + 1]; s++) if (keep(s)) { id[s] = y.length; y.push(Y[s]); ceilings.push(top[s]); } } tile.start[TILE * TILE] = y.length;
    if (!y.length) return null; tile.y = Float32Array.from(y); tile.top = Float32Array.from(ceilings);
    // Rectangles: from each free cell as far as it goes, to both sides in turn.
    const free = s => s >= 0 && id[s] >= 0 && !tile.area[id[s]], e = b + TILE;
    for (let z = b; z < e; z++) for (let x = b; x < e; x++) for (let s = start[z * n + x]; s < start[z * n + x + 1]; s++) {
      if (!free(s)) continue; let rows = [[s]], wide = true, deep = true;
      while (wide || deep) {
        if (wide) { const more = []; if (x + rows[0].length < e) for (const row of rows) { const o = near[4 * row.at(-1)]; if (!free(o) || more.length && near[4 * more.at(-1) + 1] !== o) break; more.push(o); } if (more.length === rows.length) rows.forEach((row, i) => row.push(more[i])); else wide = false; }
        if (deep) { const more = []; if (z + rows.length < e) for (const t of rows.at(-1)) { const o = near[4 * t + 1]; if (!free(o) || more.length && near[4 * more.at(-1)] !== o) break; more.push(o); } if (more.length === rows[0].length) rows.push(more); else deep = false; }
      }
      const a = new Area(tile, gx + x, gz + z, gx + x + rows[0].length, gz + z + rows.length, c); let sum = 0; for (const row of rows) for (const t of row) { tile.area[id[t]] = a; sum += Y[t]; } a.y = sum / (rows.length * rows[0].length); tile.areas.push(a);
    }
    return tile;
  }

  // The floor of the cell (x, z) that goes on from height y: its number in the tile, or -1.
  _cell(tile, x, z, y, top) { const col = (z - tile.z * TILE) * TILE + x - tile.x * TILE, {stepHeight, height} = this.settings; for (let s = tile.start[col]; s < tile.start[col + 1]; s++) if (Math.abs(tile.y[s] - y) <= stepHeight + EPS && Math.min(top, tile.top[s]) - Math.max(y, tile.y[s]) >= height - stepHeight) return s; return -1; }
  _own(a, x, z) { const t = a.tile, col = (z - t.z * TILE) * TILE + x - t.x * TILE; for (let s = t.start[col]; s < t.start[col + 1]; s++) if (t.area[s] === a) return s; return -1; }
  // The openings from each area to the next ones.
  _join(tile) {
    this.islands = false; const c = this.cell;
    for (const a of tile.areas) {
      a.links = [];
      for (let d = 0; d < 4; d++) {
        const along = d & 1 ? 0 : 2, from = along ? a.z0 : a.x0, to = along ? a.z1 : a.x1, edge = d === 0 ? a.x1 : d === 1 ? a.z1 : d === 2 ? a.x0 : a.z0, inner = d < 2 ? edge - 1 : edge, outer = d < 2 ? edge : edge - 1; let open = null;
        const other = this.tiles.get(along ? keyOf(outer >> 5, tile.z) : keyOf(tile.x, outer >> 5)); if (!other) continue;
        for (let k = from; k < to; k++) { const s = along ? this._own(a, inner, k) : this._own(a, k, inner), o = along ? this._cell(other, outer, k, tile.y[s], tile.top[s]) : this._cell(other, k, outer, tile.y[s], tile.top[s]), next = o < 0 ? null : other.area[o]; if (open && open.to === next) open.hi = (k + 1) * c; else { open = null; if (next) a.links.push(open = {to: next, side: d, at: edge * c, lo: k * c, hi: (k + 1) * c}); } }
      }
    }
  }
  _loose(j) { for (const a of j.areas ?? []) a.out = a.out.filter(l => l.jump !== j); }
  _bind() {
    for (const j of this.jumps) this._loose(j);
    for (const j of this.jumps) { const a = this._near(j.from, 1.5), b = this._near(j.to, 1.5); j.areas = []; if (!a || !b) continue; j.areas.push(a.area, b.area); const add = (p, q, back) => { const l = {jump: j, back, from: p.area, to: q.area, ax: p.x, ay: p.y, az: p.z, bx: q.x, by: q.y, bz: q.z, cost: j.cost}; p.area.out.push(l); }; add(a, b, false); if (j.both) add(b, a, true); }
    this.islands = false;
  }
  // Which areas hang together (a one-way link counts only for the search itself).
  _connect() {
    if (this.islands) return; this.islands = true; let n = 0; for (const t of this.tiles.values()) for (const a of t.areas) a.island = 0;
    for (const t of this.tiles.values()) for (const first of t.areas) { if (first.island) continue; const list = [first]; first.island = ++n; while (list.length) { const a = list.pop(); for (const l of a.links) if (!l.to.island) { l.to.island = n; list.push(l.to); } } }
  }

  /** The height of the floor at a place of an area, even between the middles of the cells around it, also those of other areas. */
  _height(a, x, z) {
    const c = this.cell, u = x / c, v = z / c, i = clamp(Math.floor(u), a.x0, a.x1 - 1), k = clamp(Math.floor(v), a.z0, a.z1 - 1), t = a.tile, s = this._own(a, i, k), y = t.y[s], top = t.top[s], di = u - i < .5 ? -1 : 1, dk = v - k < .5 ? -1 : 1, f = clamp(Math.abs(u - i - .5), 0, .5), g = clamp(Math.abs(v - k - .5), 0, .5);
    const side = f > 0 ? this._level(i + di, k, y, top) : y, ahead = g > 0 ? this._level(i, k + dk, y, top) : y; if (!(f > 0 && g > 0)) return y + f * (side - y) + g * (ahead - y);
    return (y * (1 - f) + side * f) * (1 - g) + (ahead * (1 - f) + this._level(i + di, k + dk, side === y ? ahead : side, top) * f) * g;
  }
  _level(x, z, y, top) { const t = this.tiles.get(keyOf(x >> 5, z >> 5)), s = t ? this._cell(t, x, z, y, top) : -1; return s < 0 ? y : t.y[s]; }
  // The floor nearest to a place: {area, x, y, z}.
  _near(p, reach) {
    const c = this.cell, s = TILE * c; let best = reach * reach + EPS, found = null;
    for (let x = Math.floor((p.x - reach) / s); x <= Math.floor((p.x + reach) / s); x++) for (let z = Math.floor((p.z - reach) / s); z <= Math.floor((p.z + reach) / s); z++) for (const a of this.tiles.get(keyOf(x, z))?.areas ?? []) {
      const u = clamp(p.x, a.left, a.right), v = clamp(p.z, a.back, a.front), d = (u - p.x) ** 2 + (v - p.z) ** 2; if (d >= best) continue; const y = this._height(a, u, v), e = d + (y - p.y) ** 2; if (e < best) { best = e; found = {area: a, x: u, y, z: v}; }
    }
    return found;
  }
  _tiles(p, reach) { const s = TILE * this.cell, out = []; for (let x = Math.floor((p.x - reach) / s); x <= Math.floor((p.x + reach) / s); x++) for (let z = Math.floor((p.z - reach) / s); z <= Math.floor((p.z + reach) / s); z++) { const t = this.tiles.get(keyOf(x, z)); if (t) out.push(t); } return out; }
  /** The nearest place to stand on, at most `reach` m away, or null. */
  nearest(point, reach = 2) { const n = this._near(point, reach); return n && new Vector3(n.x, n.y, n.z); }

  // From (x, z) in area a towards (tx, tz): to = {area, x, z, blocked}. slide: along walls instead of stopping.
  _walk(a, x, z, tx, tz, slide, to) {
    to.blocked = false;
    for (let n = 0; n < 4096; n++) {
      const dx = tx - x, dz = tz - z, u = dx > 0 ? (a.right - x) / dx : dx < 0 ? (a.left - x) / dx : Infinity, v = dz > 0 ? (a.front - z) / dz : dz < 0 ? (a.back - z) / dz : Infinity, t = Math.max(0, Math.min(u, v));
      if (t >= 1) { to.area = a; to.x = tx; to.z = tz; return !to.blocked; }
      // At a corner of the area either side may be the open one.
      const corner = Math.abs(u - v) * (Math.abs(dx) + Math.abs(dz)) < EPS, sx = dx > 0 ? 0 : 2, sz = dz > 0 ? 1 : 3, side = u <= v ? sx : sz; x += t * dx; z += t * dz; let next = null;
      for (const l of a.links) { if (l.side !== side && !(corner && (l.side === sx || l.side === sz))) continue; const at = l.side & 1 ? x : z; if (at >= l.lo - EPS && at <= l.hi + EPS) { next = l; if (l.side === side) break; } }
      if (next) { a = next.to; if (next.side & 1) { z = next.at; x = clamp(x, a.left, a.right); } else { x = next.at; z = clamp(z, a.back, a.front); } continue; }
      // Along the very edge of the area: the one beside it may go on where this one ends.
      const flat = side & 1, p = flat ? x : z, q = flat ? z : x, more = b => side === 0 ? b.right > q + EPS : side === 1 ? b.front > q + EPS : side === 2 ? b.left < q - EPS : b.back < q - EPS;
      for (const l of a.links) if ((l.side & 1) !== flat && Math.abs(l.at - p) < EPS && q >= l.lo - EPS && q <= l.hi + EPS && more(l.to)) { next = l; break; }
      if (next) { a = next.to; if (flat) x = next.at; else z = next.at; continue; }
      to.blocked = true; if (!slide) break; if (side & 1) tz = z = side === 1 ? a.front : a.back; else tx = x = side === 0 ? a.right : a.left;
    }
    to.area = a; to.x = x; to.z = z; return false;
  }
  /** Moves a position by (x, z) m over the floor: along walls, up stairs, not over an edge. For a player without a character controller. */
  slide(position, x, z) { const a = this._near(position, 1), at = {}; if (!a) return position; this._walk(a.area, a.x, a.z, a.x + x, a.z + z, true, at); return position.set(at.x, this._height(at.area, at.x, at.z), at.z); }
  /** Whether one can walk straight from one place to the other. */
  clear(from, to) { const a = this._near(from, 1), b = this._near(to, 1), at = {}; return !!a && !!b && this._walk(a.area, a.x, a.z, b.x, b.z, false, at) && Math.abs(this._height(at.area, b.x, b.z) - b.y) < this.settings.height / 2; }

  // The areas from start to goal: [{area, link}] with the link that leads into each. Each area keeps the last corner of the way to it (cx, cz; g: the
  // distance up to there) and what can be seen from that corner through the openings since (left l, right r), so that lengths are those of tight lines.
  // f never gets less on the way: no area can come after itself.
  _search(start, goal) {
    const stamp = ++this.stamp, open = new Heap(), G = goal.area, first = start.area, h = (x, z) => Math.sqrt((x - goal.x) ** 2 + (z - goal.z) ** 2); let end = null; this.expanded = 0;
    const reach = (a, f, g, cx, cz, lx, lz, rx, rz, from, link) => { if (a.stamp === stamp && a.f <= f + EPS) return; a.stamp = stamp; a.f = f; a.g = g; a.cx = cx; a.cz = cz; a.lx = lx; a.lz = lz; a.rx = rx; a.rz = rz; a.from = from; a.link = link; open.push({f, a}); };
    reach(first, h(start.x, start.z), 0, start.x, start.z, start.x, start.z, start.x, start.z, null, null);
    while (open.size) {
      const {a, f} = open.pop(); if (f > a.f) continue; this.expanded++; if (a === G) { end = a; break; }
      for (const l of a.links) {
        if (l.to === a.from) continue; const s = l.side, u = s === 0 || s === 3 ? l.lo : l.hi, v = s === 0 || s === 3 ? l.hi : l.lo; let {cx, cz, lx, lz, rx, rz, g} = a, x0 = s & 1 ? u : l.at, z0 = s & 1 ? l.at : u, x1 = s & 1 ? v : l.at, z1 = s & 1 ? l.at : v;
        if (lx !== cx || lz !== cz || rx !== cx || rz !== cz) { // narrow the view to the new opening, or go around the corner that hides it
          if (turn(cx, cz, lx, lz, x1, z1) < 0) { g += Math.sqrt((lx - cx) ** 2 + (lz - cz) ** 2); cx = lx; cz = lz; } else if (turn(cx, cz, rx, rz, x0, z0) > 0) { g += Math.sqrt((rx - cx) ** 2 + (rz - cz) ** 2); cx = rx; cz = rz; }
          else { if (turn(cx, cz, lx, lz, x0, z0) < 0) [x0, z0] = across(cx, cz, lx, lz, l); if (turn(cx, cz, rx, rz, x1, z1) > 0) [x1, z1] = across(cx, cz, rx, rz, l); }
        }
        // Where the line to the goal would pass it.
        const p = s & 1 ? cz : cx, q = s & 1 ? goal.z : goal.x, m = s & 1 ? cx : cz, k = s & 1 ? goal.x : goal.z, t = q !== p ? (l.at - p) / (q - p) : 0, lo = s & 1 ? Math.min(x0, x1) : Math.min(z0, z1), hi = s & 1 ? Math.max(x0, x1) : Math.max(z0, z1), w = clamp(t > 0 && t < 1 ? m + t * (k - m) : m, lo, hi), x = s & 1 ? w : l.at, z = s & 1 ? l.at : w;
        reach(l.to, Math.max(f, g + Math.sqrt((x - cx) ** 2 + (z - cz) ** 2) + h(x, z)), g, cx, cz, x0, z0, x1, z1, a, l);
      }
      for (const l of a.out) { const g = a.g + Math.sqrt((l.ax - a.cx) ** 2 + (l.az - a.cz) ** 2) + l.cost; reach(l.to, Math.max(f, g + h(l.bx, l.bz)), g, l.bx, l.bz, l.bx, l.bz, l.bx, l.bz, a, l); }
    }
    if (!end) return null; const way = []; for (let a = end; a; a = a.from) way.push({area: a, link: a.link}); return way.reverse();
  }
  // Corners of the shortest line through the openings: {x, z, area, link}.
  _corners(way, start, goal) {
    const out = []; let from = {x: start.x, z: start.z, area: start.area}, i = 1;
    for (;;) {
      let j = i; while (j < way.length && !way[j].link.jump) j++;
      const jump = way[j]?.link, end = jump ? {x: jump.ax, z: jump.az, area: way[j - 1].area} : {x: goal.x, z: goal.z, area: goal.area};
      this._funnel(way, i, j, from, end, out); out.push({...end, link: jump ?? null}); if (!jump) return out; from = {x: jump.bx, z: jump.bz, area: way[j].area}; out.push({...from, link: null}); i = j + 1;
    }
  }
  _funnel(way, i, j, from, end, out) {
    const gate = k => { if (k === j) return [end.x, end.z, end.x, end.z]; const l = way[k].link; return l.side === 0 ? [l.at, l.lo, l.at, l.hi] : l.side === 1 ? [l.hi, l.at, l.lo, l.at] : l.side === 2 ? [l.at, l.hi, l.at, l.lo] : [l.lo, l.at, l.hi, l.at]; }; // left x, z, right x, z
    let x = from.x, z = from.z, lx = x, lz = z, rx = x, rz = z, li = i - 1, ri = i - 1;
    for (let k = i; k <= j; k++) {
      const [a, b, c, d] = gate(k);
      if (turn(x, z, rx, rz, c, d) <= 0) { if (x === rx && z === rz || x === lx && z === lz || turn(x, z, lx, lz, c, d) > 0) { rx = c; rz = d; ri = k; } else { x = lx; z = lz; out.push({x, z, area: way[Math.min(li, j - 1)].area, link: null}); k = li; lx = rx = x; lz = rz = z; ri = li; continue; } }
      if (turn(x, z, lx, lz, a, b) >= 0) { if (x === lx && z === lz || x === rx && z === rz || turn(x, z, rx, rz, a, b) < 0) { lx = a; lz = b; li = k; } else { x = rx; z = rz; out.push({x, z, area: way[Math.min(ri, j - 1)].area, link: null}); k = ri; lx = rx = x; lz = rz = z; li = ri; continue; } }
    }
  }
  // Leaves out corners that can be passed by.
  _shorten(start, corners) {
    const out = [], at = {}; let from = start;
    for (let i = 0; i < corners.length; i++) { const p = corners[i]; if (Math.abs(p.x - from.x) + Math.abs(p.z - from.z) < 1e-6 && !p.link && i < corners.length - 1) continue; const n = corners[i + 1]; if (!p.link && n && !(i > 0 && corners[i - 1].link) && this._walk(from.area, from.x, from.z, n.x, n.z, false, at) && at.area === n.area) continue; out.push(p); from = p; }
    return out;
  }
  _route(start, goal) {
    this._connect(); let complete = true;
    if (start.area.island !== goal.area.island && !this.jumps.length) { complete = false; goal = this._closest(start.area.island, goal); }
    let way = this._search(start, goal); if (!way) { complete = false; goal = this._closest(start.area.island, goal); way = this._search(start, goal); }
    return {corners: this._shorten(start, this._corners(way, start, goal)), complete, goal, way};
  }
  _closest(island, p) { let best = Infinity, found = null; for (const t of this.tiles.values()) for (const a of t.areas) { if (a.island !== island) continue; const x = clamp(p.x, a.left, a.right), z = clamp(p.z, a.back, a.front), d = (x - p.x) ** 2 + (z - p.z) ** 2 + (a.y - p.y) ** 2; if (d < best) { best = d; found = {area: a, x, z}; } } found.y = this._height(found.area, found.x, found.z); return found; }

  /** The way from one place to another: {points: Vector3[] with both ends, complete, length}; complete false: it ends at the nearest place that can be reached.
   * null: one of them is more than `reach` m from any floor. */
  findPath(from, to, {reach = 2} = {}) {
    const a = this._near(from, reach), b = this._near(to, reach); if (!a || !b) return null;
    const {corners, complete} = this._route(a, b), points = [new Vector3(a.x, a.y, a.z)], links = []; let length = 0;
    for (const p of corners) { const v = new Vector3(p.x, this._height(p.area, p.x, p.z), p.z); length += Math.sqrt((v.x - points.at(-1).x) ** 2 + (v.z - points.at(-1).z) ** 2); if (p.link) links.push({index: points.length, link: p.link.jump}); points.push(v); }
    return {points, complete, length, links};
  }
  /** A place on the floor, evenly spread; random: a function like Math.random. near and within: at most so far from there, and in reach of it. */
  random(random = Math.random, {near = null, within = 20} = {}) {
    const list = []; let sum = 0, at = null; if (near) { at = this._near(near, 2); if (!at) return null; this._connect(); }
    for (const t of this.tiles.values()) for (const a of t.areas) { if (at && (a.island !== at.area.island || (clamp(at.x, a.left, a.right) - at.x) ** 2 + (clamp(at.z, a.back, a.front) - at.z) ** 2 > within * within)) continue; sum += (a.x1 - a.x0) * (a.z1 - a.z0); list.push(sum, a); }
    if (!list.length) return null;
    for (let n = 0; ; n++) { const r = random() * sum; let lo = 0, hi = list.length / 2 - 1; while (lo < hi) { const m = lo + hi >> 1; if (list[2 * m] <= r) lo = m + 1; else hi = m; } const a = list[2 * lo + 1], x = a.left + random() * (a.right - a.left), z = a.back + random() * (a.front - a.back); if (at && n < 50 && (x - at.x) ** 2 + (z - at.z) ** 2 > within * within) continue; return new Vector3(x, this._height(a, x, z), z); }
  }
}

/** The floor as lines, to look at. update() after a change. */
export class NavMeshHelper extends LineSegments {
  constructor(nav, color = 0x18e0ff) { super(new BufferGeometry(), new LineBasicMaterial({color})); this.nav = nav; this.userData.navigation = false; this.update(); }
  update() {
    const p = [], {nav} = this, line = (a, x0, z0, x1, z1) => { const n = Math.max(1, Math.ceil((Math.abs(x1 - x0) + Math.abs(z1 - z0)) / (4 * nav.cell))); for (let i = 0; i < n; i++) for (const t of [i / n, (i + 1) / n]) { const x = x0 + t * (x1 - x0), z = z0 + t * (z1 - z0); p.push(x, nav._height(a, x, z) + .04, z); } };
    for (const t of nav.tiles.values()) for (const a of t.areas) { line(a, a.left, a.back, a.right, a.back); line(a, a.right, a.back, a.right, a.front); line(a, a.right, a.front, a.left, a.front); line(a, a.left, a.front, a.left, a.back); }
    for (const j of nav.jumps) p.push(...j.from.toArray(), ...j.to.toArray());
    this.geometry.dispose(); this.geometry = new BufferGeometry().setAttribute('position', new BufferAttribute(Float32Array.from(p), 3)); return this;
  }
}

// ---------------------------------------------------------------- many at once
export const agentDefaults = {
  speed: 3, acceleration: 12, // m/s, m/s^2
  radius: null,               // m, to the others; null: that of the floor
  stop: .15,                  // m: near enough to the goal
  look: 1.5,                  // s: how far ahead it gives way to others
};

/** One of a Crowd. position, velocity, heading (radians: rotation.y of a model that looks along +z) are to be read. */
export class Agent {
  constructor(crowd, position, settings) {
    for (const k in settings) if (!(k in agentDefaults) && k !== 'steer' && k !== 'body') fail('JS_NAV_AGENT', `there is no '${k}'; there are ${Object.keys(agentDefaults).join(', ')}, steer, body`);
    Object.assign(this, agentDefaults, settings); this.radius ??= crowd.nav.settings.radius; this.crowd = crowd;
    /** steer: only `wish` is worked out ({x, z}, 0..1 of the speed), something else moves it. body: it goes its own way and the others give way. Both: set position each frame. */
    this.steer = !!settings.steer; this.body = !!settings.body;
    this.position = new Vector3().copy(position); this.velocity = new Vector3(); this.heading = 0; this.wish = {x: 0, z: 0};
    /** 'idle', 'moving', 'arrived' (as near as it can get), 'waiting' for its way. complete: whether the goal itself can be reached. link: the jump it is on. */
    this.state = 'idle'; this.complete = true; this.link = null; this.goal = null; this.target = null; this.corners = null; this.at = 0; this.area = null;
    /** Where it looks while it walks: something with x and z (a position), or null: where it goes. */
    this.facing = null;
    this.wx = 0; this.wz = 0; this.nx = 0; this.nz = 0; this.px = position.x; this.pz = position.z; this.asked = false; this.aim = new Vector3(); this.seen = this.known = -1; this.way = []; this.again = 0; this.wait = 0; this.stuck = 0; this.slow = 0; this.near = 0; this.hx = this.hz = null; this.distance = Infinity;
    this._place();
  }
  /** Goes to a place. */
  goTo(point) { this.target = null; (this.goal ??= new Vector3()).copy(point); this._ask(); return this; }
  /** Goes after something with a position (a mesh, another Agent, a Character), and stays `distance` m from it. */
  follow(target, distance = 1) { if (!target?.position) fail('JS_NAV_TARGET', 'follow needs an object with a position'); this.target = target; this.keep = distance; (this.goal ??= new Vector3()).copy(target.position); this._ask(); return this; }
  /** Stays where it is. */
  halt() { this.target = this.goal = this.corners = null; this.asked = false; this.state = 'idle'; return this; }
  /** For a saved game (save.js): where it is and where it goes; whom it follows has to be kept too (a Brain finds its own way back). */
  toJSON() { return {position: this.position.clone(), heading: this.heading, speed: this.speed, goal: this.goal?.clone() ?? null, target: this.target?.[Symbol.for('engine.part')] ? null : this.target, keep: this.keep ?? 1}; }
  fromJSON(saved) { this.halt(); this.teleport(saved.position); this.px = this.position.x; this.pz = this.position.z; this.heading = saved.heading; this.speed = saved.speed; if (saved.target) this.follow(saved.target, saved.keep); else if (saved.goal) this.goTo(saved.goal); return this; }
  /** Put somewhere else at once. */
  teleport(point) { this.position.copy(point); this.velocity.set(0, 0, 0); this.wx = this.wz = 0; this.link = null; this._place(); if (this.goal) this._ask(); return this; }
  _place() { const n = this.crowd.nav._near(this.position, 2); this.area = n?.area ?? null; if (n && !this.steer && !this.body) this.position.set(n.x, n.y, n.z); }
  _ask() { this.asked = true; if (this.state !== 'moving') this.state = 'waiting'; this.stuck = 0; }
}

const at = {area: null, x: 0, z: 0, blocked: false};
export class Crowd {
  /** @param settings searches: how much may be searched in one update (areas); the rest of the agents wait for the next. */
  constructor(nav, {searches = 1500} = {}) { this.nav = nav; this.searches = searches; this.agents = []; this.turn = 0; this.grid = new Map(); this.there = new Map(); this.lines = new Float64Array(4 * 64); this.extra = new Float64Array(4 * 64); this.out = [0, 0]; this.stats = {paths: 0, waiting: 0, ms: 0}; }
  add(position, settings = {}) { const a = new Agent(this, position, settings); this.agents.push(a); return a; }
  remove(agent) { const k = this.agents.indexOf(agent); if (k >= 0) this.agents.splice(k, 1); }

  update(seconds) {
    const start = performance.now(), dt = Math.min(seconds, .1), {agents, nav} = this; this.turn++; if (!(dt > 0)) return;
    for (const a of agents) {
      if (a.body || a.steer) { if (a.body) { a.velocity.set((a.position.x - a.px) / dt, 0, (a.position.z - a.pz) / dt); if (a.velocity.lengthSq() > 400) a.velocity.set(0, 0, 0); } a.px = a.position.x; a.pz = a.position.z; if (a.steer) this._track(a); }
      else if (!a.area || a.area.dead) a._place();
      if (a.target) { const t = a.target.position, d = (t.x - a.goal.x) ** 2 + (t.y - a.goal.y) ** 2 + (t.z - a.goal.z) ** 2, far = (a.position.x - t.x) ** 2 + (a.position.z - t.z) ** 2; if (d > .01 && d > far * .01 && a.wait <= 0) { a.goal.copy(t); a._ask(); a.wait = .15; } a.wait -= dt; }
      if (a.goal && !a.asked) { // the floor changed: everybody looks again, or (work) who walks there, and now and then who could not get there
        if (a.seen !== nav.epoch) a._ask(); else if (a.known !== nav.version) { if (a.complete ? a.way.some(w => w.area.dead) : (a.again -= dt) <= 0) a._ask(); else if (a.complete) a.known = nav.version; }
      }
    }
    this._paths(); this._sort(); const there = this.there; there.clear(); // how many have settled at each place
    for (const a of agents) if (a.state === 'arrived' && a.goal) { a.spot = keyOf(Math.round(a.goal.x), Math.round(a.goal.z)); there.set(a.spot, (there.get(a.spot) ?? 0) + 1); }
    for (const a of agents) if (!a.body) this._want(a, dt);
    for (const a of agents) if (!a.body) this._avoid(a, dt);
    for (const a of agents) if (!a.body) this._go(a, dt);
    this._part(); this.stats.ms = performance.now() - start;
  }
  _track(a) { const n = this.nav, y = a.position.y; if (a.area && !a.area.dead) { n._walk(a.area, clamp(a.wx0 ?? a.position.x, a.area.left, a.area.right), clamp(a.wz0 ?? a.position.z, a.area.back, a.area.front), a.position.x, a.position.z, true, at); if (Math.abs(at.x - a.position.x) + Math.abs(at.z - a.position.z) < n.settings.radius && Math.abs(n._height(at.area, at.x, at.z) - y) < n.settings.height / 2) { a.area = at.area; a.wx0 = at.x; a.wz0 = at.z; return; } } const f = n._near(a.position, 2); a.area = f?.area ?? null; a.wx0 = f?.x; a.wz0 = f?.z; }
  // Ways for those who ask, some each time, the longest waiting first.
  _paths() {
    const {nav, agents, stats} = this; let left = this.searches, waiting = 0; stats.paths = 0; const n = agents.length; this.first ??= 0; let last = this.first;
    for (let i = 0; i < n; i++) {
      const k = (this.first + i) % n, a = agents[k]; if (!a.asked) continue; if (left <= 0) { if (!waiting++) last = k; continue; }
      const from = a.steer && a.area ? nav._near(a.position, 2) : a.area && !a.area.dead ? {area: a.area, x: a.position.x, y: a.position.y, z: a.position.z} : null, to = nav._near(a.goal, 2) ?? nav._near(a.goal, 8); a.asked = false; a.seen = nav.epoch; a.known = nav.version; a.again = 1;
      if (!from || !to) { a.corners = null; a.complete = false; a.state = 'arrived'; continue; }
      const r = nav._route(from, to); left -= nav.expanded + 10; stats.paths++; a.corners = r.corners; a.way = r.way; a.complete = r.complete && (to.x - a.goal.x) ** 2 + (to.z - a.goal.z) ** 2 < 1; a.at = 0; a.hx = null; if (a.state !== 'arrived' || Math.sqrt((r.goal.x - a.position.x) ** 2 + (r.goal.z - a.position.z) ** 2) > this._end(a) + .3) a.state = 'moving';
    }
    if (waiting) this.first = last; stats.waiting = waiting;
  }
  _sort() { const g = this.grid; g.clear(); let size = 1; for (const a of this.agents) size = Math.max(size, 2 * a.radius); this.size = size = Math.max(size, 2); for (const a of this.agents) { const k = keyOf(Math.floor(a.position.x / size), Math.floor(a.position.z / size)), list = g.get(k); if (list) list.push(a); else g.set(k, [a]); } }
  _end(a) { return a.target && a.complete ? Math.max(a.stop, a.keep) : a.stop; }

  // The speed it would like: to the next corner.
  _want(a, dt) {
    const {nav} = this, p = a.position; let x = 0, z = 0;
    if (a.link) { const l = a.link, dx = l.x - p.x, dz = l.z - p.z, d = Math.sqrt(dx * dx + dz * dz); a.nx = d > 0 ? dx / d * a.speed : 0; a.nz = d > 0 ? dz / d * a.speed : 0; return; }
    if (a.state === 'moving' && a.corners && a.area) {
      const c = a.corners; let q = c[a.at], d = Math.sqrt((q.x - p.x) ** 2 + (q.z - p.z) ** 2);
      const sx = a.steer ? a.wx0 : p.x, sz = a.steer ? a.wz0 : p.z, look = (this.turn + a.at) % 4 === 0;
      while (a.at < c.length - 1) { // on to the next corner as soon as it can be walked to
        const n = c[a.at + 1]; if (q.link) { if (d < Math.max(.12, a.speed * dt)) { if (a.steer) { a.at++; } else { a.link = {jump: q.link.jump, back: q.link.back, x: n.x, z: n.z, y0: p.y, y1: nav._height(n.area, n.x, n.z), x0: p.x, z0: p.z, area: n.area}; a.at++; } } break; }
        if (d < (a.steer ? .05 : .002) || (look || d < 2 * a.speed * dt) && nav._walk(a.area, sx, sz, n.x, n.z, false, at)) { a.at++; q = n; d = Math.sqrt((q.x - p.x) ** 2 + (q.z - p.z) ** 2); } else break;
      } // quite to a corner that cannot be cut: a few cm beside it the edge of a gate still holds it
      if (look && a.at === (a.last ?? -1)) { if (d > a.distance - .02 * a.speed) a.stuck++; else { a.stuck = Math.max(0, a.stuck - 1); } } if (look) { a.last = a.at; a.distance = d; }
      if (a.stuck > 8) { a.stuck = 0; if (!nav._walk(a.area, sx, sz, q.x, q.z, false, at)) a._ask(); }
      a.near = d; const last = a.at === c.length - 1, end = this._end(a), reach = a.target && a.complete ? Math.sqrt((a.target.position.x - p.x) ** 2 + (a.target.position.z - p.z) ** 2) : d;
      if (last && reach <= end) { a.state = 'arrived'; } else { const v = last ? Math.min(a.speed, Math.sqrt(2 * a.acceleration * .5 * Math.max(0, reach - end)) + .1) : a.steer || q.link ? a.speed : Math.min(a.speed, d / dt); if (d > 1e-6) { x = (q.x - p.x) / d * v; z = (q.z - p.z) / d * v; } }
    } else if (a.state === 'arrived' && a.goal && a.corners) { // pushed away from where it settled: back again
      if (a.hx === null) { a.hx = p.x; a.hz = p.z; } else if ((p.x - a.hx) ** 2 + (p.z - a.hz) ** 2 > (.8 * Math.max(.5, a.radius)) ** 2) a._ask();
    }
    if (a.state !== 'arrived') a.hx = null;
    const m = a.acceleration * dt, ux = x - a.wx, uz = z - a.wz, u = Math.sqrt(ux * ux + uz * uz); if (u > m) { a.wx += ux / u * m; a.wz += uz / u * m; } else { a.wx = x; a.wz = z; }
  }

  // The nearest speed to the wanted one that meets nobody within `look` seconds; each of two gives way by half.
  _avoid(a, dt) {
    if (a.link) return; const p = a.position, size = this.size, range = Math.min(2 * size, 2 * a.radius + a.look * a.speed), n = Math.ceil(range / size), cx = Math.floor(p.x / size), cz = Math.floor(p.z / size), found = this.found ??= [], {lines, nav} = this; let count = 0, touches = false;
    for (let i = -n; i <= n; i++) for (let k = -n; k <= n; k++) { const list = this.grid.get(keyOf(cx + i, cz + k)); if (list) for (const b of list) {
      if (b === a || b.link || Math.abs(b.position.y - p.y) > nav.settings.height) continue; const dx = b.position.x - p.x, dz = b.position.z - p.z, d = dx * dx + dz * dz; if (d > range * range) continue;
      // Standing next to somebody who has arrived at the same place: this is as near as it gets.
      if (a.state === 'moving' && b.state === 'arrived' && a.goal && b.goal && d < (a.radius + b.radius + (a.slow > .5 ? .5 : .12)) ** 2 && (a.goal.x - b.goal.x) ** 2 + (a.goal.z - b.goal.z) ** 2 < .25 && (a.slow > 1 || dx * (a.goal.x - p.x) + dz * (a.goal.z - p.z) > 0) && a.at === a.corners.length - 1
        && (p.x - a.goal.x) ** 2 + (p.z - a.goal.z) ** 2 < (this._end(a) + 1 + 1.6 * a.radius * Math.sqrt(1 + (this.there.get(b.spot) ?? 0))) ** 2) touches = true;
      let j = count < 10 ? count++ : 10; if (j === 10) { if (d >= found[9].d) continue; j = 9; } while (j > 0 && found[j - 1].d > d) { found[j] = {...found[j - 1]}; j--; } found[j] = {b, d, dx, dz};
    } }
    if (touches) a.state = 'arrived';
    let m = 0; const vx = a.velocity.x, vz = a.velocity.z;
    for (let i = 0; i < count; i++) { // a half plane for each: lines hold a point and a direction; allowed is its left
      const {b, d, dx, dz} = found[i], r = a.radius + b.radius, inv = 1 / a.look; let ux, uz, ex, ez;
      // Who has arrived steps aside for one who wants to get past (not for one who comes to the same place).
      const other = !a.goal || !b.goal || (a.goal.x - b.goal.x) ** 2 + (a.goal.z - b.goal.z) ** 2 > .25, aside = other && a.state === 'arrived' && b.state === 'moving', past = other && b.state === 'arrived' && a.state === 'moving' && b.corners;
      const rx = vx - (aside ? b.wx : b.velocity.x), rz = vz - (aside ? b.wz : b.velocity.z);
      if (d > r * r) {
        const wx = rx - inv * dx, wz = rz - inv * dz, w2 = wx * wx + wz * wz, dot = wx * dx + wz * dz;
        if (dot < 0 && dot * dot > r * r * w2) { const w = Math.sqrt(w2), ox = wx / w, oz = wz / w; ex = oz; ez = -ox; ux = (r * inv - w) * ox; uz = (r * inv - w) * oz; }
        else { const leg = Math.sqrt(d - r * r); if (dx * wz - dz * wx > 0) { ex = (dx * leg - dz * r) / d; ez = (dx * r + dz * leg) / d; } else { ex = -(dx * leg + dz * r) / d; ez = -(-dx * r + dz * leg) / d; } const k = rx * ex + rz * ez; ux = k * ex - rx; uz = k * ez - rz; }
      } else { const s = 1 / Math.max(dt, .05), wx = rx - s * dx, wz = rz - s * dz, w = Math.sqrt(wx * wx + wz * wz) || 1e-6, ox = wx / w, oz = wz / w; ex = oz; ez = -ox; ux = (r * s - w) * ox; uz = (r * s - w) * oz; }
      // At a crowded door the nearest goes first.
      const share = b.body || b.state === 'idle' || aside ? 1 : past ? .2 : a.slow > .5 && b.slow > .5 && b.state === 'moving' && Math.abs(a.near - b.near) > .1 ? a.near < b.near ? .1 : .9 : .5; lines[4 * m] = vx + share * ux; lines[4 * m + 1] = vz + share * uz; lines[4 * m + 2] = ex; lines[4 * m + 3] = ez; m++;
    }
    // Two who come straight at each other would both stand still: everyone leans a little to its right.
    const lean = m ? .06 : 0, tx = a.wx - lean * a.wz, tz = a.wz + lean * a.wx, out = this.out, k = solve(lines, m, a.speed * 1.05, tx, tz, false, out); if (k < m) relax(lines, m, k, a.speed * 1.05, out, this.extra); a.nx = out[0]; a.nz = out[1];
  }

  _go(a, dt) {
    const {nav} = this, p = a.position, w = a.wish, f = a.facing; if (f && !a.link) { let t = Math.atan2(f.x - p.x, f.z - p.z) - a.heading; t -= 2 * Math.PI * Math.round(t / (2 * Math.PI)); a.heading += t * Math.min(1, 10 * dt); }
    if (a.link) { const l = a.link, all = Math.sqrt((l.x - l.x0) ** 2 + (l.z - l.z0) ** 2), d = Math.sqrt((l.x - p.x) ** 2 + (l.z - p.z) ** 2), s = a.speed * dt; a.velocity.set(a.nx, 0, a.nz); a.heading = d > 0 ? Math.atan2(a.nx, a.nz) : a.heading; l.t = Math.min(1, (l.t ?? 0) + s / Math.max(all, .5 * a.speed)); p.set(l.x0 + l.t * (l.x - l.x0), l.y0 + l.t * (l.y1 - l.y0) + (Math.max(0, l.y1 - l.y0) * .6 + .5) * 4 * l.t * (1 - l.t) * (l.jump.name === 'ladder' ? 0 : 1), l.z0 + l.t * (l.z - l.z0)); if (l.t >= 1) { p.set(l.x, l.y1, l.z); a.area = l.area; a.link = null; } return; }
    if (a.steer) { a.velocity.set(a.nx, 0, a.nz); w.x = a.nx / a.speed; w.z = a.nz / a.speed; return; }
    if (!a.area) { a.velocity.set(0, 0, 0); return; }
    if (a.nx * a.nx + a.nz * a.nz < 1e-6) { a.velocity.set(0, 0, 0); return; }
    nav._walk(a.area, p.x, p.z, p.x + a.nx * dt, p.z + a.nz * dt, true, at); a.velocity.set((at.x - p.x) / dt, 0, (at.z - p.z) / dt); a.area = at.area; p.set(at.x, nav._height(at.area, at.x, at.z), at.z);
    const v = a.velocity.length(); a.slow = v < .2 * a.speed ? a.slow + dt : 0; if (v > .15 * a.speed && !f) { let t = Math.atan2(a.velocity.x, a.velocity.z) - a.heading; t -= 2 * Math.PI * Math.round(t / (2 * Math.PI)); a.heading += t * Math.min(1, 10 * dt); }
  }
  // Who stands in another is pushed out.
  _part() {
    const {nav} = this; for (const a of this.agents) {
      if (a.body || a.steer || a.link || !a.area) continue; const p = a.position, cx = Math.floor(p.x / this.size), cz = Math.floor(p.z / this.size); let x = 0, z = 0;
      for (let i = -1; i <= 1; i++) for (let k = -1; k <= 1; k++) { const list = this.grid.get(keyOf(cx + i, cz + k)); if (list) for (const b of list) { if (b === a || b.link || Math.abs(b.position.y - p.y) > nav.settings.height) continue; const dx = p.x - b.position.x, dz = p.z - b.position.z, r = a.radius + b.radius - .02, d = dx * dx + dz * dz; if (d >= r * r) continue; const e = Math.sqrt(d); if (e < 1e-4) { x += .01 * (this.agents.indexOf(a) % 3 - 1); z += .01; continue; } const s = (r - e) / e * (b.body || b.steer ? .8 : .4); x += dx * s; z += dz * s; } }
      if (x || z) { const l = Math.sqrt(x * x + z * z), s = Math.min(1, .1 / l); nav._walk(a.area, p.x, p.z, p.x + s * x, p.z + s * z, true, at); a.area = at.area; p.set(at.x, nav._height(at.area, at.x, at.z), at.z); }
    }
  }
}

// The point nearest to (tx, tz) - or farthest along it (far) - left of all lines and at most `max` long; returns the number of lines it holds to.
function solve(lines, n, max, tx, tz, far, out) {
  const l = Math.sqrt(tx * tx + tz * tz); if (far || l > max) { out[0] = l > 0 ? tx / l * max : 0; out[1] = l > 0 ? tz / l * max : 0; } else { out[0] = tx; out[1] = tz; }
  for (let i = 0; i < n; i++) {
    const px = lines[4 * i], pz = lines[4 * i + 1], dx = lines[4 * i + 2], dz = lines[4 * i + 3]; if (dx * (pz - out[1]) - dz * (px - out[0]) <= 0) continue;
    const ox = out[0], oz = out[1], dot = px * dx + pz * dz, disc = dot * dot + max * max - px * px - pz * pz; if (disc < 0) return i; const s = Math.sqrt(disc); let lo = -dot - s, hi = -dot + s, bad = false;
    for (let k = 0; k < i; k++) { const qx = lines[4 * k], qz = lines[4 * k + 1], ex = lines[4 * k + 2], ez = lines[4 * k + 3], den = dx * ez - dz * ex, num = ex * (pz - qz) - ez * (px - qx); if (Math.abs(den) <= 1e-5) { if (num < 0) { bad = true; break; } continue; } const t = num / den; if (den >= 0) hi = Math.min(hi, t); else lo = Math.max(lo, t); if (lo > hi) { bad = true; break; } }
    if (bad) { out[0] = ox; out[1] = oz; return i; }
    const t = far ? tx * dx + tz * dz > 0 ? hi : lo : clamp(dx * (tx - px) + dz * (tz - pz), lo, hi); out[0] = px + t * dx; out[1] = pz + t * dz;
  }
  return n;
}
// No speed holds to all: the one that breaks the worst line the least.
function relax(lines, n, from, max, out, extra) {
  let worst = 0;
  for (let i = from; i < n; i++) {
    const px = lines[4 * i], pz = lines[4 * i + 1], dx = lines[4 * i + 2], dz = lines[4 * i + 3]; if (dx * (pz - out[1]) - dz * (px - out[0]) <= worst) continue; let m = 0;
    for (let k = 0; k < i; k++) { const qx = lines[4 * k], qz = lines[4 * k + 1], ex = lines[4 * k + 2], ez = lines[4 * k + 3], det = dx * ez - dz * ex; let x, z; if (Math.abs(det) <= 1e-5) { if (dx * ex + dz * ez > 0) continue; x = .5 * (px + qx); z = .5 * (pz + qz); } else { const t = (ex * (pz - qz) - ez * (px - qx)) / det; x = px + t * dx; z = pz + t * dz; } const ux = ex - dx, uz = ez - dz, u = Math.sqrt(ux * ux + uz * uz); if (u < 1e-9) continue; extra[4 * m] = x; extra[4 * m + 1] = z; extra[4 * m + 2] = ux / u; extra[4 * m + 3] = uz / u; m++; }
    const ox = out[0], oz = out[1]; if (solve(extra, m, max, -dz, dx, true, out) < m) { out[0] = ox; out[1] = oz; } worst = dx * (pz - out[1]) - dz * (px - out[0]);
  }
}

// save.js: made by the game's code, not by a saved game.
for (const c of [NavMesh, Crowd]) c.prototype[Symbol.for('engine.part')] = true;
