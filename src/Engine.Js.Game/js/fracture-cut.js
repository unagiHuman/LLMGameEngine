// Cuts a mesh into closed pieces, for js/engine/fracture.js. Any mesh: hollow, with holes, of several parts; what is only a skin (a plane, a vase made by LatheGeometry) gets a thickness first.
// A solid is a list of flat faces, a face a bag of directed edges between numbered points. A cut makes one new point on every edge it crosses, and the edges of the cut face are those of the
// others turned round: so every piece is closed again whatever the rounding does, and no point is compared with another.
import {Matrix3, Matrix4, Quaternion, ShapeUtils, Vector2, Vector3} from 'three';

const fail = (code, text) => { throw Object.assign(Error(`${code}: ${text}`), {code}); };
/** The same numbers each time. */
export function dice(seed) { let s = seed >>> 0; return () => { s = s + 0x6d2b79f5 >>> 0; let t = Math.imul(s ^ s >>> 15, 1 | s); t = t + Math.imul(t ^ t >>> 7, 61 | t) ^ t; return ((t ^ t >>> 14) >>> 0) / 4294967296; }; }
const V = () => new Vector3(), _a = V(), _b = V(), _c = V(), _p = V(), _q = new Quaternion(), _s = V();

/** Where the thing is, without its scale: the pieces have the size they have in the world. */
export function frameOf(object, out = new Matrix4()) { object.updateWorldMatrix(true, false); object.matrixWorld.decompose(_p, _q, _s); return out.compose(_p, _q, _s.set(1, 1, 1)); }
export function meshesOf(object) {
  const list = []; const go = o => { if (!o.visible && o !== object) return; if (o.isMesh) { if (o.isSkinnedMesh || o.isInstancedMesh || o.isBatchedMesh) fail('FRACTURE_MESH', `${o.type} '${o.name}' cannot be broken; give a plain Mesh, or a group of them`); if (o.geometry.attributes.position) list.push(o); } for (const c of o.children) go(c); }; go(object);
  if (!list.length) fail('FRACTURE_MESH', 'there is no Mesh in it'); return list;
}

/** The meshes as one solid, in metres: {at: [x, y, z ...], faces: [{e: edges, n: normal, src, mat}], tris, attributes, materials, size}. */
export function solidOf(object, thick = null) {
  const meshes = meshesOf(object), back = frameOf(object).invert(), materials = [], names = Object.keys(meshes[0].geometry.attributes).filter(n => n !== 'position' && !/^(morph|skin)/.test(n) && meshes.every(m => m.geometry.attributes[n]?.itemSize === meshes[0].geometry.attributes[n].itemSize)); if (!names.includes('normal')) names.push('normal');
  const kinds = names.map(name => ({name, size: name === 'normal' ? 3 : meshes[0].geometry.attributes[name].itemSize})), width = kinds.reduce((s, k) => s + k.size, 0), at = [], tris = [], m = new Matrix4(), flat = new Matrix3(), lo = V().setScalar(Infinity), hi = V().setScalar(-Infinity);
  const raw = []; for (const o of meshes) {
    o.updateWorldMatrix(true, false); m.multiplyMatrices(back, o.matrixWorld); flat.getNormalMatrix(m); const g = o.geometry, pos = g.attributes.position, index = g.index, flip = m.determinant() < 0, list = Array.isArray(o.material) ? o.material : [o.material], from = Math.max(0, g.drawRange.start), to = Math.min((index ?? pos).count, from + g.drawRange.count), own = list.map(x => { let i = materials.indexOf(x); if (i < 0) i = materials.push(x) - 1; return i; });
    const groups = Array.isArray(o.material) && g.groups.length ? g.groups : [{start: 0, count: Infinity, materialIndex: 0}];
    for (const {start, count, materialIndex} of groups) for (let i = Math.max(from, start); i + 2 < Math.min(to, start + count); i += 3) {
      const t = {p: [], d: new Float32Array(3 * width), mat: own[materialIndex] ?? own[0]}; for (let k = 0; k < 3; k++) { const n = flip ? 2 - k : k, v = index ? index.getX(i + n) : i + n, p = V().fromBufferAttribute(pos, v).applyMatrix4(m); if (![p.x, p.y, p.z].every(Number.isFinite)) fail('FRACTURE_MESH', `a point of '${o.name}' is not a number`); lo.min(p); hi.max(p); t.p.push(p); }
      const n = V().subVectors(t.p[1], t.p[0]).cross(_a.subVectors(t.p[2], t.p[0])); t.area = n.length() / 2; if (!(t.area > 0)) continue; t.n = n.normalize();
      for (let k = 0; k < 3; k++) { const c = flip ? 2 - k : k, v = index ? index.getX(i + c) : i + c; let w = k * width; for (const {name, size} of kinds) { const a = g.attributes[name]; if (name === 'normal') { if (a) _b.fromBufferAttribute(a, v).applyMatrix3(flat).normalize(); else _b.copy(t.n); _b.toArray(t.d, w); } else for (let j = 0; j < size; j++) t.d[w + j] = a.getComponent(v, j); if (name === 'tangent') { _b.fromArray(t.d, w).transformDirection(m).toArray(t.d, w); } w += size; } } raw.push(t);
    }
  }
  if (!raw.length) fail('FRACTURE_MESH', 'it has no triangles'); const size = hi.clone().sub(lo), most = Math.max(size.x, size.y, size.z), grid = 2e5 / most, ids = new Map(); const id = p => { const k = `${Math.round((p.x - lo.x) * grid)} ${Math.round((p.y - lo.y) * grid)} ${Math.round((p.z - lo.z) * grid)}`; let i = ids.get(k); if (i === undefined) { ids.set(k, i = at.length / 3); at.push(p.x, p.y, p.z); } return i; };
  // Which triangles hang together, and which of these skins are closed.
  for (const t of raw) { t.i = t.p.map(id); if (t.i[0] !== t.i[1] && t.i[1] !== t.i[2] && t.i[2] !== t.i[0]) tris.push(t); } const up = Array.from({length: at.length / 3}, (_, i) => i), root = i => { while (up[i] !== i) i = up[i] = up[up[i]]; return i; }; for (const {i} of tris) { up[root(i[0])] = root(i[1]); up[root(i[1])] = root(i[2]); }
  const N = at.length / 3, edges = new Map(), open = new Set(); for (const {i} of tris) for (let k = 0; k < 3; k++) { const a = i[k], b = i[(k + 1) % 3], key = a < b ? a * N + b : b * N + a; edges.set(key, (edges.get(key) ?? 0) + (a < b ? 1 : -1)); } for (const [key, sum] of edges) if (sum) open.add(root(Math.floor(key / N)));
  const faces = tris.map(t => ({e: [t.i[0], t.i[1], t.i[1], t.i[2], t.i[2], t.i[0]], n: t.n, src: t, mat: t.mat, part: root(t.i[0])}));
  if (open.size) {
    const wall = thick ?? Math.min(.02 * most, .03), out = new Map(), twin = new Map(); for (const t of tris) if (open.has(root(t.i[0]))) for (const i of t.i) { if (!out.has(i)) out.set(i, V()); out.get(i).addScaledVector(t.n, t.area); }
    for (const [i, n] of out) { if (n.lengthSq() < 1e-24) n.set(0, 1, 0); n.normalize(); twin.set(i, at.length / 3); at.push(at[3 * i] - n.x * wall, at[3 * i + 1] - n.y * wall, at[3 * i + 2] - n.z * wall); }
    const point = i => V().fromArray(at, 3 * i), side = (a, b, c, part) => { const pa = point(a), n = point(b).sub(pa).cross(point(c).sub(pa)); if (n.lengthSq() < 1e-30) n.set(0, 1, 0); faces.push({e: [a, b, b, c, c, a], n: n.normalize(), src: null, mat: -1, part}); };
    for (const t of tris) { const part = root(t.i[0]); if (!open.has(part)) continue; const [a, b, c] = t.i, i = [twin.get(a), twin.get(c), twin.get(b)], d = new Float32Array(3 * width); [0, 2, 1].forEach((from, k) => { let w = 0; for (const {name, size} of kinds) { for (let j = 0; j < size; j++) d[k * width + w + j] = t.d[from * width + w + j] * (name === 'normal' ? -1 : 1); w += size; } }); const p = i.map(point), src = {p, d, n: t.n.clone().negate(), mat: t.mat}; faces.push({e: [i[0], i[1], i[1], i[2], i[2], i[0]], n: src.n, src, mat: t.mat, part}); }
    for (const [key, sum] of edges) if (sum) { let a = Math.floor(key / N), b = key % N; const part = root(a); if (sum < 0) [a, b] = [b, a]; for (let k = 0; k < Math.abs(sum); k++) { side(b, a, twin.get(a), part); side(b, twin.get(a), twin.get(b), part); } }
  }
  // How large the picture is on it, so that the cut faces show it as large.
  let picture = 1; const uv = kinds.findIndex(k => k.name === 'uv'); if (uv >= 0) { const w = kinds.slice(0, uv).reduce((s, k) => s + k.size, 0); let area = 0, drawn = 0; for (const {d, area: a} of tris) { area += a; drawn += Math.abs((d[width + w] - d[w]) * (d[2 * width + w + 1] - d[w + 1]) - (d[2 * width + w] - d[w]) * (d[width + w + 1] - d[w + 1])) / 2; } picture = Math.sqrt(drawn / area) || 1; }
  lo.setScalar(Infinity); hi.setScalar(-Infinity); for (let i = 0; i < at.length; i += 3) { _a.fromArray(at, i); lo.min(_a); hi.max(_a); }
  return {at, faces, tris, kinds, width, materials, picture, lo, hi, size: hi.clone().sub(lo), open: open.size > 0};
}

/** Points within the solid, spread evenly as `across` measures (a scale for each axis). */
export function seedsOf(solid, count, random, across) {
  const {faces, at} = solid, sums = [], tri = f => [f.e[0], f.e[1], f.e[3]].map(i => V().fromArray(at, 3 * i)), list = faces.map(tri); let sum = 0; for (const [a, b, c] of list) sums.push(sum += _a.subVectors(b, a).cross(_b.subVectors(c, a)).length() / 2); const seeds = [];
  const one = () => {
    const want = random() * sum; let lo = 0, hi = sums.length - 1; while (lo < hi) { const m = lo + hi >> 1; if (sums[m] < want) lo = m + 1; else hi = m; } let u = random(), w = random(); if (u + w > 1) { u = 1 - u; w = 1 - w; } const [a, b, c] = list[lo], n = faces[lo].n, p = a.clone().addScaledVector(_a.subVectors(b, a), u).addScaledVector(_b.subVectors(c, a), w);
    // straight in from there, to somewhere before the other side
    let far = Infinity; for (let i = 0; i < list.length; i++) { const f = faces[i].n, d = f.dot(n); if (d > -1e-3 || i === lo) continue; const [q, r, s] = list[i], t = _p.subVectors(p, q).dot(f) / d; if (t <= 1e-9 || t >= far) continue; _c.copy(p).addScaledVector(n, -t); if (_a.subVectors(r, q).cross(_b.subVectors(_c, q)).dot(f) >= 0 && _a.subVectors(s, r).cross(_b.subVectors(_c, r)).dot(f) >= 0 && _a.subVectors(q, s).cross(_b.subVectors(_c, s)).dot(f) >= 0) far = t; }
    return Number.isFinite(far) ? p.addScaledVector(n, -far * (.05 + .9 * random())) : p;
  };
  while (seeds.length < count) { let best = null, most = -1; for (let k = 0; k < (seeds.length ? 5 : 1); k++) { const p = one(); let least = Infinity; for (const s of seeds) least = Math.min(least, _a.subVectors(p, s).multiply(across).lengthSq()); if (least > most) { most = least; best = p; } } seeds.push(best); }
  return seeds;
}

/** The solid as pieces, one or more round each seed: {faces, at, part of which seed, next: the pieces it touches}. */
export function cut(solid, seeds, across) {
  const {at} = solid, base = at.length, pieces = [], side = [], round = seeds.map(s => s.clone().multiply(across)), stretch = across.clone().multiply(across), n = V();
  seeds.forEach((seed, number) => {
    at.length = base; let faces = solid.faces; const order = round.map((r, i) => ({i, d: r.distanceTo(round[number])})).filter(o => o.i !== number && o.d > 1e-9).sort((a, b) => a.d - b.d || a.i - b.i); let far = Infinity;
    for (const {i, d} of order) {
      if (d / 2 > far) break; n.subVectors(seeds[i], seed).multiply(stretch).normalize(); const w = n.dot(_a.addVectors(seeds[i], seed).multiplyScalar(.5)), next = halve(at, faces, n, w, side, i); if (next !== faces) { faces = next; far = 0; if (!faces.length) break; for (const f of faces) for (let k = 0; k < f.e.length; k += 2) { const o = 3 * f.e[k]; far = Math.max(far, _a.set(at[o], at[o + 1], at[o + 2]).multiply(across).distanceToSquared(round[number])); } far = Math.sqrt(far); }
    }
    if (faces.length) for (const own of apart(at, faces)) pieces.push({seed: number, faces: own, at: compact(at, own)});
  });
  at.length = base; return pieces;
}
/** What lies behind the plane n x = w. The same list when nothing is cut away. */
function halve(at, faces, n, w, side, other) {
  const count = at.length / 3, nx = n.x, ny = n.y, nz = n.z; let any = false; for (const f of faces) for (let k = 0; k < f.e.length; k += 2) { const i = f.e[k], s = nx * at[3 * i] + ny * at[3 * i + 1] + nz * at[3 * i + 2] - w; side[i] = s; if (s >= 0) any = true; } if (!any) return faces;
  const made = new Map(), out = [], lid = [], cross = (a, b) => { if (a > b) { const t = a; a = b; b = t; } const key = a * count + b; let i = made.get(key); if (i === undefined) { made.set(key, i = at.length / 3); const t = side[a] / (side[a] - side[b]); for (let k = 0; k < 3; k++) at.push(at[3 * a + k] + (at[3 * b + k] - at[3 * a + k]) * t); } return i; };
  for (const f of faces) {
    let inside = 0; const {e} = f; for (let k = 0; k < e.length; k += 2) if (side[e[k]] < 0) inside++; if (inside * 2 === e.length) { out.push(f); continue; } if (!inside) continue;
    const kept = [], leave = [], enter = []; for (let k = 0; k < e.length; k += 2) { const a = e[k], b = e[k + 1], ia = side[a] < 0, ib = side[b] < 0; if (ia && ib) kept.push(a, b); else if (ia) { const c = cross(a, b); kept.push(a, c); leave.push(c); } else if (ib) { const c = cross(a, b); kept.push(c, b); enter.push(c); } }
    if (leave.length > 1) { const x = f.n.y * nz - f.n.z * ny, y = f.n.z * nx - f.n.x * nz, z = f.n.x * ny - f.n.y * nx, along = i => x * at[3 * i] + y * at[3 * i + 1] + z * at[3 * i + 2], sort = (p, q) => along(p) - along(q); leave.sort(sort); enter.sort(sort); }
    for (let k = 0; k < leave.length; k++) { kept.push(leave[k], enter[k]); lid.push(enter[k], leave[k]); } out.push({...f, e: kept});
  }
  if (lid.length) out.push({e: lid, n: n.clone(), src: null, mat: -1, to: other}); return out;
}
/** The parts of a cell that do not hang together: the two walls of a cup, the legs of a chair. */
function apart(at, faces) {
  const up = new Map(), root = i => { let r = i; while (up.get(r) !== r) r = up.get(r); while (up.get(i) !== r) { const n = up.get(i); up.set(i, r); i = n; } return r; }; for (const {e} of faces) for (const i of e) if (!up.has(i)) up.set(i, i); for (const {e} of faces) for (let k = 0; k < e.length; k += 2) up.set(root(e[k]), root(e[k + 1]));
  // One face may have several outlines, of one part (a hole) or of two: its own edges go to their own.
  const parts = new Map(); for (const f of faces) { const own = new Map(); for (let k = 0; k < f.e.length; k += 2) { const r = root(f.e[k]); (own.get(r) ?? own.set(r, []).get(r)).push(f.e[k], f.e[k + 1]); } for (const [r, e] of own) (parts.get(r) ?? parts.set(r, []).get(r)).push(own.size > 1 ? {...f, e} : f); } if (parts.size === 1) return [faces];
  const list = [...parts.values()].map(own => { const box = [Infinity, Infinity, Infinity, -Infinity, -Infinity, -Infinity]; for (const {e} of own) for (const i of e) for (let k = 0; k < 3; k++) { box[k] = Math.min(box[k], at[3 * i + k]); box[k + 3] = Math.max(box[k + 3], at[3 * i + k]); } return {own, box}; });
  for (let i = 0; i < list.length; i++) for (let k = i + 1; k < list.length; k++) { const a = list[i].box, b = list[k].box; if (a[0] > b[3] || b[0] > a[3] || a[1] > b[4] || b[1] > a[4] || a[2] > b[5] || b[2] > a[5]) continue; for (let j = 0; j < 3; j++) { a[j] = Math.min(a[j], b[j]); a[j + 3] = Math.max(a[j + 3], b[j + 3]); } list[i].own.push(...list[k].own); list.splice(k, 1); i = -1; break; }
  return list.map(l => l.own);
}
function compact(at, faces) { const ids = new Map(), out = []; for (const f of faces) for (const i of f.e) if (!ids.has(i)) { ids.set(i, out.length / 3); out.push(at[3 * i], at[3 * i + 1], at[3 * i + 2]); } for (const f of faces) f.i = f.e.map(i => ids.get(i)); faces.forEach((f, k) => { faces[k] = {n: f.n, src: f.src, mat: f.mat, to: f.to, e: f.i}; }); return out; }

const _u = V(), _w = V();
/** The triangles of a face: three numbers of points each. */
export function triangles(at, {e, n, src}) {
  const next = new Map(), loops = []; for (let k = 0; k < e.length; k += 2) (next.get(e[k]) ?? next.set(e[k], []).get(e[k])).push(e[k + 1]);
  for (const from of next.keys()) while (next.get(from)?.length) { const loop = []; let i = from; do { loop.push(i); i = next.get(i)?.pop(); } while (i !== undefined && i !== from && loop.length < e.length); if (loop.length > 2) loops.push(loop); }
  const out = []; if (src) { for (const l of loops) for (let k = 1; k + 1 < l.length; k++) out.push(l[0], l[k], l[k + 1]); return out; }
  _u.set(Math.abs(n.x) < .7 ? 1 : 0, Math.abs(n.x) < .7 ? 0 : 1, 0).cross(n).normalize(); _w.crossVectors(n, _u); const flat = loops.map(l => { const p = l.map(i => new Vector2(_u.x * at[3 * i] + _u.y * at[3 * i + 1] + _u.z * at[3 * i + 2], _w.x * at[3 * i] + _w.y * at[3 * i + 1] + _w.z * at[3 * i + 2])); return {l, p, area: ShapeUtils.area(p), holes: []}; }), outer = flat.filter(f => f.area > 0);
  for (const h of flat) if (h.area < 0) { let best = null; for (const o of outer) if (o.area > -h.area && (!best || o.area < best.area) && within(h.p[0], o.p)) best = o; best?.holes.push(h); }
  for (const o of outer) { const all = [...o.l, ...o.holes.flatMap(h => h.l)], p = [...o.p, ...o.holes.flatMap(h => h.p)]; for (const [a, b, c] of ShapeUtils.triangulateShape(o.p.slice(), o.holes.map(h => h.p.slice()))) { const turn = (p[b].x - p[a].x) * (p[c].y - p[a].y) - (p[c].x - p[a].x) * (p[b].y - p[a].y); if (turn > 0) out.push(all[a], all[b], all[c]); else out.push(all[a], all[c], all[b]); } }
  return out;
}
const within = (q, p) => { let inside = false; for (let i = 0, k = p.length - 1; i < p.length; k = i++) if (p[i].y > q.y !== p[k].y > q.y && q.x < (p[k].x - p[i].x) * (q.y - p[i].y) / (p[k].y - p[i].y) + p[i].x) inside = !inside; return inside; };

/** What a point of a face looks like: its attributes into `out` from o on. */
export function look(solid, f, x, y, z, out, o) {
  const {kinds, width, picture} = solid; if (f.src) {
    const {p: [a, b, c], d} = f.src; _a.subVectors(b, a); _b.subVectors(c, a); _c.set(x - a.x, y - a.y, z - a.z); const aa = _a.dot(_a), ab = _a.dot(_b), bb = _b.dot(_b), ca = _c.dot(_a), cb = _c.dot(_b), den = aa * bb - ab * ab, v = Math.min(1, Math.max(0, (bb * ca - ab * cb) / den)), w = Math.min(1 - v, Math.max(0, (aa * cb - ab * ca) / den)), u = 1 - v - w;
    for (let k = 0; k < width; k++) out[o + k] = d[k] * u + d[width + k] * v + d[2 * width + k] * w; return;
  }
  const {n} = f; _u.set(Math.abs(n.x) < .7 ? 1 : 0, Math.abs(n.x) < .7 ? 0 : 1, 0).cross(n).normalize(); _w.crossVectors(n, _u);
  for (const {name, size} of kinds) { if (name === 'normal') n.toArray(out, o); else if (name.startsWith('uv')) { out[o] = (_u.x * x + _u.y * y + _u.z * z) * picture; out[o + 1] = (_w.x * x + _w.y * y + _w.z * z) * picture; } else if (name === 'tangent') { _u.toArray(out, o); out[o + 3] = 1; } else for (let k = 0; k < size; k++) out[o + k] = name === 'color' ? 1 : 0; o += size; }
}
