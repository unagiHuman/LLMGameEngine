// A worker of js/engine/bounce.js in a browser: looks at points of the grid with a copy of the scene, tells the other workers what it has found, and gives the page the texels.
// The page says what has changed. The numbers are those of the page's own thread and of the exe, bit by bit.
import {SLOTS, BASE, PATCHES, PASS, BounceSolve, FACES, FOUND, POINT, SPOTS} from './bounce-solve.js';
const s = new BounceSolve(), others = [], jobs = [], found = new Map(), f32 = new Float32Array(1), bits = new Uint32Array(f32.buffer), TEXELS = SPOTS * 2 + FACES * 3; let open = [];
/** As DataUtils.toHalfFloat of three.js: cut off, not rounded. */
function half(v) { f32[0] = Math.min(65000, Math.max(-65000, v)); const b = bits[0], sign = b >>> 16 & 0x8000, e = (b >>> 23 & 0xff) - 127, rest = b & 0x7fffff; return sign | (e < -24 ? 0 : e < -14 ? (0x400 >> -e - 14) + (rest >> -e - 1) : (e + 15 << 10) + (rest >> 13)); }
/** What a worker has found in a batch; only when all of a batch is there does the next one begin. */
function heard({turn, many, list, Z}) { let g = found.get(turn); if (!g) found.set(turn, g = {many, parts: []}); g.parts.push([list, Z]); go(); }
function go() {
  while (jobs.length) {
    for (const t of open) { const g = found.get(t); if (!g || g.parts.length < g.many) return; } for (const t of open) { for (const [list, Z] of found.get(t).parts) s.down(list, Z); found.delete(t); } open = [];
    const m = jobs.shift(); if (m.scene) Object.assign(s, m.scene); if (m.light) { s.L = m.light.L; s.lights = m.light.lights; s.Y.set(m.light.Y); } if (m.points) s.grid(m.points, 0); if (m.all) Object.assign(s, m.all); if (m.O) s.O = m.O; if (m.F) s.F = m.F; open.push(m.turn);
    s.S.set(m.S); const n = m.list?.length ?? 0; if (!n) continue; if (s.batch.length < n) { s.batch = new Int32Array(n); s.Z = new Float64Array(n * FOUND); } s.batch.set(m.list); for (let k = 0; k < n; k++) s.look(k);
    const Z = s.Z.slice(0, n * FOUND), news = {turn: m.turn, many: m.many, list: m.list, Z}, H = m.show ? new Uint16Array(n * TEXELS) : null, O = new Float64Array(n * POINT), F = s.S[PATCHES] && s.S[PASS] >= 0 ? new Float64Array(n * SLOTS * 4) : null; for (const p of others) p.postMessage(news);
    for (let k = 0; k < n; k++) { const z = k * FOUND, h = k * TEXELS; if (F) for (let i = 0; i < SLOTS * 4; i++) F[k * SLOTS * 4 + i] = Z[z + BASE + i]; if (H) { for (let i = 0; i < SPOTS * 2; i++) H[h + i] = half(Z[z + FACES * 3 + i]); for (let i = 0; i < FACES * 3; i++) H[h + SPOTS * 2 + i] = half(Z[z + i]); } for (let i = 0; i < POINT; i++) O[k * POINT + i] = Z[z + TEXELS + i]; }
    postMessage({turn: m.turn, part: m.part, H, O, F}, [O, H, F].filter(Boolean).map(a => a.buffer)); let g = found.get(m.turn); if (!g) found.set(m.turn, g = {many: m.many, parts: []}); g.parts.push([m.list, Z]);
  }
}
globalThis.onmessage = ({data: m, ports}) => { if (m.table) { for (const k in m.table) s[k].set(m.table[k]); for (const p of ports) { p.onmessage = e => heard(e.data); others.push(p); } } else { jobs.push(m); go(); } };
