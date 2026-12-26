// node bake.mjs fire|smoke|explosion <out.json> [--wide 1] [--tall 1] [--wind 0] [--wild 1] [--seed 1] [--draft] [--look sheet.png] [--threads n]
// Computes a fire, a rising smoke or an explosion as a fluid in three dimensions and films it from the side: out.png holds the pictures, out.json says how to play them (js/engine/film.js).
// Red: heat (its square root). Green: how much the smoke hides. Blue: how much light from above reaches the smoke. Docs: spec/js-effect-film-v1.md.
import {Worker, isMainThread, workerData, parentPort} from 'node:worker_threads'; import fs from 'node:fs'; import os from 'node:os'; import path from 'node:path'; import zlib from 'node:zlib';
const KINDS = {
  //         cells across, up, deep; pictures, of them blended from the end into the start; seconds before the first
  fire: {nx: 96, ny: 136, nz: 80, count: 128, over: 14, warm: 1.1, columns: 16, loop: true, lift: 13, mix: 5e-4, curl: 1, swell: 1.2, gust: .25, burn: 1.2, radius: .27, patches: 11, inflow: .5},
  smoke: {nx: 76, ny: 128, nz: 64, cell: 1 / 64, count: 128, over: 40, warm: 2.6, columns: 16, every: 2, loop: true, lift: 11, mix: 1e-4, curl: .5, swell: 0, gust: .12, burn: .12, radius: .05, patches: 4, inflow: .8},
  explosion: {nx: 120, ny: 112, nz: 104, count: 96, over: 0, warm: 0, columns: 12, loop: false, lift: 9, mix: 2e-4, curl: 2, swell: 30, gust: 0, burn: .45, radius: .16, patches: 9, inflow: 0}};
const SMOKE = 'smoke', BOOM = 'explosion';
function settings() {
  const say = t => { console.error('EFFECT_BAKE: ' + t); process.exit(1); }, [kind, out, ...rest] = process.argv.slice(2), o = {wide: 1, tall: 1, wind: 0, wild: 1, seed: 1, threads: Math.max(1, Math.min(16, os.availableParallelism() - 2))}, limits = {wide: [.4, 1.5], tall: [.4, 1.6], wind: [-1, 1], wild: [0, 2], seed: [0, 1e6], threads: [1, 64]};
  if (!KINDS[kind]) say(`the first word is one of ${Object.keys(KINDS).join(', ')}`); if (!out?.endsWith('.json')) say('then the file to write, ending in .json');
  for (let i = 0; i < rest.length; i++) { const k = rest[i].slice(2); if (k === 'draft') o.draft = true; else if (k === 'look') o.look = rest[++i]; else if (rest[i].startsWith('--') && limits[k]) { const v = Number(rest[++i]); if (!(v >= limits[k][0] && v <= limits[k][1])) say(`${k} is from ${limits[k].join(' to ')}`); o[k] = v; } else say(`there is no ${rest[i]}. There are --${Object.keys(limits).join(', --')}, --draft, --look`); }
  const b = KINDS[kind], P = {every: 1, scale: 2, cell: 1 / 80, fps: 60, ...b, ...o, kind, out};
  P.radius *= o.wide; P.patches = Math.max(3, Math.round(b.patches * o.wide)); P.burn /= o.tall ** 1.5; P.curl *= o.wild; P.gust *= o.wild; if (kind === 'smoke') { P.lift *= o.tall; P.curl = b.curl * (.6 + .4 * o.wild); P.gust = b.gust * (.4 + .6 * o.wild); }
  if (o.draft) { for (const k of ['nx', 'ny', 'nz']) P[k] /= 2; P.cell *= 2; P.every *= 2; P.count /= 2; P.columns /= 2; P.over = Math.round(P.over / 2); if (kind === BOOM) P.columns = 8; }
  P.frames = P.count + P.over; return P;
}
const P = isMainThread ? settings() : workerData.P, {nx, ny, nz} = P, h = P.cell, N = nx * ny * nz, dt = 1 / P.fps, T = P.threads, W = nx * P.scale, H = ny * P.scale, NAMES = ['u', 'v', 'w', 'z', 's', 'u1', 'v1', 'w1', 'z1', 's1', 'p', 'd', 'h1'], SMOKY = P.kind !== 'fire', STOICH = .16;
const mem = isMainThread ? {f: NAMES.map(() => new SharedArrayBuffer(N * 4)), sync: new SharedArrayBuffer(64), img: new SharedArrayBuffer(W * H * 12)} : workerData.mem;
const F = Object.fromEntries(NAMES.map((n, i) => [n, new Float32Array(mem.f[i])])), sync = new Int32Array(mem.sync), img = new Float32Array(mem.img), sy = nx, sz = nx * ny;
// All workers meet here.
const wait = () => { const g = Atomics.load(sync, 1); if (Atomics.add(sync, 0, 1) === T - 1) { Atomics.store(sync, 0, 0); Atomics.add(sync, 1, 1); Atomics.notify(sync, 1); } else while (Atomics.load(sync, 1) === g) Atomics.wait(sync, 1, g); };
let lo = 0, hi = 0;
/** f between its cells, at cell coordinates; lo and hi: the least and most around. */
function at(f, x, y, z) {
  x = x < 0 ? 0 : x > nx - 1.001 ? nx - 1.001 : x; y = y < 0 ? 0 : y > ny - 1.001 ? ny - 1.001 : y; z = z < 0 ? 0 : z > nz - 1.001 ? nz - 1.001 : z;
  const i = x | 0, j = y | 0, k = z | 0, a = x - i, b = y - j, c = z - k, o = i + nx * (j + ny * k), p0 = f[o], p1 = f[o + 1], p2 = f[o + sy], p3 = f[o + sy + 1], p4 = f[o + sz], p5 = f[o + sz + 1], p6 = f[o + sz + sy], p7 = f[o + sz + sy + 1];
  lo = Math.min(p0, p1, p2, p3, p4, p5, p6, p7); hi = Math.max(p0, p1, p2, p3, p4, p5, p6, p7);
  const q0 = p0 + (p1 - p0) * a, q1 = p2 + (p3 - p2) * a, q2 = p4 + (p5 - p4) * a, q3 = p6 + (p7 - p6) * a, r0 = q0 + (q1 - q0) * b; return r0 + (q2 + (q3 - q2) * b - r0) * c;
}
/** Carries `from` along the flow (MacCormack, held within its neighbours). u lies on the face x-1/2, v on y-1/2, w on z-1/2; (ox, oy, oz): where `from` lies. */
function carry(from, half, to, ox, oy, oz, z0, z1) {
  const g = dt / h, {u, v, w} = F;
  for (let k = z0; k < z1; k++) for (let j = 0; j < ny; j++) for (let i = 0; i < nx; i++) {
    const x = i - ox, y = j - oy, z = k - oz, q = half ? -g : g, mx = x - at(u, x + .5, y, z) * q * .5, my = y - at(v, x, y + .5, z) * q * .5, mz = z - at(w, x, y, z + .5) * q * .5;
    const X = i - q * at(u, mx + .5, my, mz), Y = j - q * at(v, mx, my + .5, mz), Z = k - q * at(w, mx, my, mz + .5), o = i + nx * (j + ny * k);
    if (!half) to[o] = at(from, X, Y, Z); else { const back = at(half, X, Y, Z); at(from, 2 * i - X, 2 * j - Y, 2 * k - Z); const r = half[o] + .5 * (from[o] - back); to[o] = r < lo ? lo : r > hi ? hi : r; }
  }
}
const random = (() => { let s = P.seed * 7919 + 17 | 0; return () => { s = s + 0x6d2b79f5 | 0; let t = Math.imul(s ^ s >>> 15, 1 | s); t = t + Math.imul(t ^ t >>> 7, 61 | t) ^ t; return ((t ^ t >>> 14) >>> 0) / 4294967296; }; })();
// Where it burns or smokes: some spots, each with its own beat. An explosion: some balls close together.
const middle = nx * h * (.5 - .22 * P.wind), spots = Array.from({length: P.patches}, (_, i) => { const a = i * 2.4 + random(), r = P.radius * Math.sqrt((i + .3) / P.patches) * (P.kind === BOOM ? .8 : 1); return {x: middle + Math.cos(a) * r, z: nz * h / 2 + Math.sin(a) * r * .8, y: P.radius * (.9 + .9 * random()), r: P.kind === BOOM ? P.radius * (.4 + .35 * random()) : P.kind === SMOKE ? .04 + .02 * random() : .045 + .05 * random(), f: 1.2 + 2.6 * random(), q: random() * 6.3, up: .7 + .6 * random()}; });
const heat = z => P.kind !== 'fire' ? Math.min(1.2, z) : z < STOICH ? z / STOICH : 1 - .55 * Math.min(1, (z - STOICH) / (1 - STOICH) * 1.4);
/** The light of a cell: a fire shines where its gas has met enough air, an explosion where it is hot. */
const glow = z => { if (P.kind === SMOKE) return 0; if (P.kind === BOOM) { const e = Math.max(0, z - .22) / .7; return 2.2 * e * e; } const a = (z / STOICH - .72) / .5; if (a <= 0) return 0; const e = a < 1 ? a * a * (3 - 2 * a) : 1, t = heat(z), q = t * t; return e * q * q * t; };
function work(id) {
  const z0 = Math.floor(nz * id / T), z1 = Math.floor(nz * (id + 1) / T), {u, v, w, z, s, u1, v1, w1, z1: zz, s1, p, d, h1} = F, before = Math.round(P.warm * P.fps), steps = before + P.frames * P.every, inner = f => { for (let k = Math.max(2, z0); k < Math.min(nz - 2, z1); k++) for (let j = 2; j < ny - 2; j++) for (let i = 2; i < nx - 2; i++) f(i + nx * (j + ny * k)); };
  const curlOf = (a, sa, b, sb, o) => (a[o + sa] - a[o - sa] - b[o + sb] + b[o - sb]) * .5; let frame = 0;
  if (P.kind === BOOM) for (let k = z0; k < z1; k++) for (let j = 0; j < ny; j++) for (let i = 0; i < nx; i++) { let a = 0; const x = (i + .5) * h, y = (j + .5) * h, q = (k + .5) * h; for (const b of spots) a = Math.max(a, Math.min(1, (b.r - Math.hypot(x - b.x, y - b.y, q - b.z)) / .03)); const o = i + nx * (j + ny * k); z[o] = a * (1.1 + .25 * Math.sin(x * 60) * Math.sin(y * 53 + 1) * Math.sin(q * 57 + 2)); s[o] = a; u[o] = a * Math.sin(y * 41 + q * 23) * 1.2; v[o] = a * Math.sin(x * 37 + q * 29) * 1.2; w[o] = a * Math.sin(x * 31 + y * 43) * 1.2; }
  wait();
  const film = () => {
    if (SMOKY) for (let k = z0; k < z1; k++) for (let i = 0; i < nx; i++) { let above = 0; for (let j = ny - 1; j >= 0; j--) { const o = i + nx * (j + ny * k); above += s[o] * h; h1[o] = Math.exp(-above * (P.kind === BOOM ? 9 : 14)); } }
    wait(); const y0 = Math.floor(H * id / T), y1 = Math.floor(H * (id + 1) / T), part = 1 / P.scale, ds = h * .5, hide = P.kind === BOOM ? 34 : 30;
    for (let y = y0; y < y1; y++) for (let x = 0; x < W; x++) {
      let light = 0, dark = 1, smoke = 0, lit = 0; const X = (x + .5) * part - .5, Y = (y + .5) * part - .5;
      for (let k = nz - 1 - (x * 7 + y * 13) % 16 / 32; k > 0; k -= .5) {
        const c = at(z, X, Y, k); if (c > .05) { const g = glow(c) * 9 * ds; light += g * dark; if (!SMOKY) dark *= 1 - Math.min(.5, .12 * g); }
        if (SMOKY) { const c2 = at(s, X, Y, k); if (c2 > .003) { const a = dark * (1 - Math.exp(-c2 * hide * ds * (P.kind === BOOM ? 1 - .75 * Math.min(1, Math.max(0, (c - .25) * 2)) : 1))); smoke += a; lit += a * at(h1, X, Y, k); dark -= a; } if (dark < .01) break; }
      }
      const o = ((H - 1 - y) * W + x) * 3; img[o] = light; img[o + 1] = smoke; img[o + 2] = smoke > .001 ? lit / smoke : 0;
    }
    wait(); if (id === 0) parentPort.postMessage(frame); frame++; wait(); if (id === 0) Atomics.wait(sync, 2, frame - 1); wait();
  };
  if (P.kind === BOOM) film();
  for (let n = 0; frame < P.frames; n++) {
    const t = n * dt;
    for (const [f, g, a, b, c] of [[z, zz, 0, 0, 0], ...(SMOKY ? [[s, s1, 0, 0, 0]] : []), [u, u1, .5, 0, 0], [v, v1, 0, .5, 0], [w, w1, 0, 0, .5]]) { carry(f, null, h1, a, b, c, z0, z1); wait(); carry(f, h1, g, a, b, c, z0, z1); wait(); }
    // Mixing (by molecules, and by eddies smaller than a cell), burning out or cooling, lift, new gas.
    const m = P.mix * dt / h / h, e = (SMOKY ? .012 : .03) * dt / h, out = Math.exp(-P.burn * dt), thin = Math.exp(-(P.kind === SMOKE ? .18 : .25) * dt), air = (P.kind === SMOKE ? .6 : 1.7) * P.wind;
    for (let k = z0; k < z1; k++) for (let j = 0; j < ny; j++) { const y = (j + .5) * h, blow = air * Math.min(1, .3 + y); for (let i = 0; i < nx; i++) {
      const o = i + nx * (j + ny * k); if (i === 0 || i === nx - 1 || k === 0 || k === nz - 1 || j === ny - 1) { z[o] = s[o] = 0; u[o] = blow + (u1[o] - blow) * .9; v[o] = v1[o]; w[o] = w1[o] * .9; continue; }
      const down = j ? sy : 0, lap = f => f[o - 1] + f[o + 1] + f[o - down] + f[o + sy] + f[o - sz] + f[o + sz] - 6 * f[o];
      const q = Math.min(.15, m + e * (Math.abs(v1[o + 1] - v1[o - 1]) + Math.abs(v1[o + sz] - v1[o - sz]) + Math.abs(u1[o + sy] - u1[o - down]) + Math.abs(w1[o + sy] - w1[o - down])));
      let c = (zz[o] + q * lap(zz)) * out, c2 = SMOKY ? (s1[o] + q * lap(s1)) * thin : 0; u[o] = u1[o] + q * lap(u1); w[o] = w1[o] + q * lap(w1);
      v[o] = j ? v1[o] + q * lap(v1) + dt * P.lift * heat(.5 * (Math.max(0, c) + Math.max(0, zz[o - sy]))) : 0;
      if (j < 3 && P.kind !== BOOM) for (const b of spots) { const a = (b.r - Math.hypot((i + .5) * h - b.x - .015 * Math.sin(t * b.f + b.q), (k + .5) * h - b.z)) / .02; if (a > 0) { const on = Math.min(1, a) * (.72 + .28 * Math.sin(t * b.f * 2.1 + b.q)); c = Math.max(c, on); c2 = Math.max(c2, on); if (j) v[o] = Math.max(v[o], P.inflow * b.up * on); } }
      if (P.gust) { u[o] += dt * P.gust * y * (Math.sin(t * 2.1 + y * 4) + .6 * Math.sin(t * 5.3 + y * 9 + k * h * 7)); w[o] += dt * P.gust * y * Math.sin(t * 2.7 + y * 5 + i * h * 8); } if (blow) u[o] += dt * 1.5 * (blow - u[o]) * (1 - Math.min(1, c * 3));
      z[o] = c; s[o] = SMOKY ? c2 : 0;
    } }
    wait();
    if (P.curl) { // gives back the small eddies that the cells lose (vorticity confinement); h1: how strongly it turns
      for (let k = Math.max(1, z0); k < Math.min(nz - 1, z1); k++) for (let j = 1; j < ny - 1; j++) for (let i = 1; i < nx - 1; i++) { const o = i + nx * (j + ny * k); h1[o] = Math.hypot(curlOf(w, sy, v, sz, o), curlOf(u, sz, w, 1, o), curlOf(v, 1, u, sy, o)); }
      wait(); const f = SMOKY ? s : z, q = dt * P.curl / h;
      inner(o => { if (f[o] < .01) { u1[o] = v1[o] = w1[o] = 0; return; } let a = h1[o + 1] - h1[o - 1], b = h1[o + sy] - h1[o - sy], c = h1[o + sz] - h1[o - sz]; const l = q / (Math.hypot(a, b, c) + 1e-5), X = curlOf(w, sy, v, sz, o), Y = curlOf(u, sz, w, 1, o), Z = curlOf(v, 1, u, sy, o); a *= l; b *= l; c *= l; u1[o] = b * Z - c * Y; v1[o] = c * X - a * Z; w1[o] = a * Y - b * X; });
      wait(); inner(o => { u[o] += u1[o]; v[o] += v1[o]; w[o] += w1[o]; }); wait();
    }
    // Hot gas swells: a flame where it burns, an explosion at its start. Then the pressure that leaves no other gain or loss; it is 0 in the open air around.
    const bang = P.kind === BOOM ? P.swell * Math.max(0, 1 - t / .14) : 0;
    for (let k = z0; k < z1; k++) for (let j = 0; j < ny; j++) for (let i = 0; i < nx; i++) { const o = i + nx * (j + ny * k), c = z[o]; d[o] = (i < nx - 1 ? u[o + 1] : u[o]) - u[o] + (j < ny - 1 ? v[o + sy] : v[o]) - (j ? v[o] : 0) + (k < nz - 1 ? w[o + sz] : w[o]) - w[o] - (bang ? bang * h * Math.min(1, c) : !SMOKY && c > STOICH * .5 && c < STOICH * 2.5 ? P.swell * h : 0); }
    wait();
    for (let r = 0; r < 72; r++) {
      for (let k = z0; k < z1; k++) for (let j = 0; j < ny; j++) for (let i = (j + k + r) & 1; i < nx; i += 2) { const o = i + nx * (j + ny * k), a = (i ? p[o - 1] : 0) + (i < nx - 1 ? p[o + 1] : 0) + (j ? p[o - sy] : 0) + (j < ny - 1 ? p[o + sy] : 0) + (k ? p[o - sz] : 0) + (k < nz - 1 ? p[o + sz] : 0); p[o] += 1.75 * ((a - d[o]) / (j ? 6 : 5) - p[o]); }
      wait();
    }
    for (let k = z0; k < z1; k++) for (let j = 0; j < ny; j++) for (let i = 0; i < nx; i++) { const o = i + nx * (j + ny * k); u[o] -= p[o] - (i ? p[o - 1] : 0); w[o] -= p[o] - (k ? p[o - sz] : 0); if (j) v[o] -= p[o] - p[o - sy]; else v[o] = 0; }
    wait(); if (n >= before && (n - before) % P.every === 0) film();
  }
}
function png(file, width, height, channels, data) {
  const raw = Buffer.alloc((width * channels + 1) * height), row = width * channels; // the filter Paeth
  for (let y = 0; y < height; y++) { const o = y * (row + 1); raw[o] = 4; for (let x = 0; x < row; x++) { const i = y * row + x, a = x >= channels ? data[i - channels] : 0, b = y ? data[i - row] : 0, c = y && x >= channels ? data[i - row - channels] : 0, p = a + b - c, pa = Math.abs(p - a), pb = Math.abs(p - b), pc = Math.abs(p - c); raw[o + 1 + x] = data[i] - (pa <= pb && pa <= pc ? a : pb <= pc ? b : c); } }
  const chunk = (name, body) => { const b = Buffer.alloc(12 + body.length); b.writeUInt32BE(body.length, 0); b.write(name, 4, 'latin1'); body.copy(b, 8); b.writeUInt32BE(zlib.crc32(b.subarray(4, 8 + body.length)), 8 + body.length); return b; }, head = Buffer.alloc(13); head.writeUInt32BE(width, 0); head.writeUInt32BE(height, 4); head[8] = 8; head[9] = channels === 1 ? 0 : 2;
  fs.writeFileSync(file, Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk('IHDR', head), chunk('IDAT', zlib.deflateSync(raw, {level: 9})), chunk('IEND', Buffer.alloc(0))]));
}
function finish(pictures) {
  const {count, over, columns} = P, rows = count / columns, channels = SMOKY ? 3 : 1; for (let i = 0; i < over; i++) { const k = (i + .5) / over, a = pictures[i], b = pictures[count + i]; for (let n = 0; n < a.length; n++) a[n] = a[n] * k + b[n] * (1 - k); }
  let top = 1e-3; { const all = []; for (const p of pictures) for (let i = 0; i < p.length; i += 21) if (p[i] > .02) all.push(p[i]); if (all.length) { all.sort((a, b) => a - b); top = all[Math.floor(all.length * .998)]; } }
  const sheet = new Uint8Array(W * columns * H * rows * channels), soft = (x, a) => { x = Math.min(1, Math.max(0, x / a)); return x * x * (3 - 2 * x); }; let edge = 0; const bend = H * .06;
  for (let n = 0; n < count; n++) for (let y = 0; y < H; y++) for (let x = 0; x < W; x++) {
    const from = (y * W + x) * 3, to = ((Math.floor(n / columns) * H + y) * W * columns + n % columns * W + x) * channels, side = Math.min(x, W - 1 - x), p = pictures[n]; if (Math.min(side, y) === 3) edge = Math.max(edge, p[from] / top, p[from + 1]);
    let k = (SMOKY ? soft(side, W * .24) : Math.min(1, side / 6)) * (P.kind === BOOM ? soft(y, H * .22) : Math.min(1, y / 8)) * (P.kind === BOOM ? soft(H - y, H * .05) : soft(H - 1 - y - bend * Math.min(1.5, ((x / W - middle / (nx * h)) * nx * h / (P.radius + .06)) ** 2), bend * 1.6)); /* its foot ends round, not in a line */ if (P.kind === SMOKE) k *= soft(y, H * .55); const late = P.kind === BOOM ? 1 - soft(n - count * .5, count * .48) : 1;
    sheet[to] = Math.round(255 * Math.sqrt(Math.min(1, p[from] / top)) * k); if (channels === 3) { sheet[to + 1] = Math.round(255 * Math.min(1, p[from + 1]) * k * late); sheet[to + 2] = Math.round(255 * Math.min(1, p[from + 2])); }
  }
  const image = P.out.replace(/\.json$/, '.png'); png(image, W * columns, H * rows, channels, sheet);
  fs.writeFileSync(P.out, JSON.stringify({film: 1, kind: P.kind, image: path.basename(image), columns, rows, count, fps: P.fps / P.every, loop: P.loop, width: nx * h, height: ny * h, foot: +(middle / (nx * h)).toFixed(3), wide: P.wide, tall: P.tall, wind: P.wind, wild: P.wild, seed: P.seed}, null, 1) + '\n');
  if (P.look) { // eight moments, as film.js colours them, on dark grey
    const n = 8, half = P.scale === 2 && !P.draft ? 2 : 1, w = W / half, hh = H / half, look = new Uint8Array(w * n * hh * 3), mix = (a, b, k) => a + (b - a) * k, ease = (a, b, x) => soft(x - a, b - a), show = c => { c = Math.max(0, c); c = c * (2.51 * c + .03) / (c * (2.43 * c + .59) + .14); return 255 * Math.min(1, c) ** (1 / 2.2); };
    for (let i = 0; i < n; i++) { const f = Math.floor((P.kind === BOOM ? (i / n) ** 1.4 : i / n) * count); for (let y = 0; y < hh; y++) for (let x = 0; x < w; x++) { const o = ((Math.floor(f / columns) * H + y * half) * W * columns + f % columns * W + x * half) * channels, q = sheet[o] / 255, e = q * q * 1.15, g = channels === 3 ? sheet[o + 1] / 255 : 0, l = channels === 3 ? sheet[o + 2] / 255 : 0, a = Math.min(.88, e * 1.3), k1 = ease(.05, .4, e), k2 = ease(.35, .9, e), b = .2 * e + 3 * e * e;
      [[.75, 1, 1], [.05, .25, .48], [.004, .015, .06]].forEach((c, m) => { look[(y * w * n + i * w + x) * 3 + m] = Math.min(255, show(mix(mix(c[0], c[1], k1), c[2], k2) * b) + (1 - a) * (g * show((P.kind === BOOM ? .16 : .42) * (.25 + .75 * l)) + (1 - g) * [38, 42, 50][m])); }); } }
    fs.mkdirSync(path.dirname(path.resolve(P.look)), {recursive: true}); png(P.look, w * n, hh, 3, look);
  }
  console.log(`EFFECT_FILM ${P.out}: ${count} pictures of ${W}x${H}, ${(count * P.every / P.fps).toFixed(1)} s${P.loop ? ', goes round' : ''}, ${Math.round(fs.statSync(image).size / 1024)} KB`);
  if (edge > .25) console.log('EFFECT_HINT CUT: it reaches the side or the top of the picture and is faded there: less -Tall, -Wide or -Wind');
}
if (!isMainThread) work(workerData.id); else {
  const pictures = [], start = Date.now(), workers = Array.from({length: T}, (_, id) => new Worker(new URL(import.meta.url), {workerData: {id, P, mem}})); let left = T;
  for (const o of workers) { o.on('error', e => { console.error(e); process.exit(1); }); o.on('exit', () => { if (--left) return; finish(pictures); console.log(`${((Date.now() - start) / 1000).toFixed(1)} s`); }); o.on('message', f => { pictures.push(img.slice()); Atomics.store(sync, 2, f + 1); Atomics.notify(sync, 2); }); }
}
