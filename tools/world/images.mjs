// The colours of a picture, small: for the far shapes of split.mjs. PNG and JPEG (its first, coarse part); others: null.
import zlib from 'node:zlib';
const SMALL = 64, linear = Array.from({length: 256}, (_, i) => { const c = i / 255; return c <= .04045 ? c / 12.92 : ((c + .055) / 1.055) ** 2.4; });
// at(x, y) => [r, g, b, a] 0..255; the result: linear colours averaged into at most 64 x 64, and the average of all that is not see-through.
function reduce(w, h, at) {
  const W = Math.min(SMALL, w), H = Math.min(SMALL, h), sum = new Float64Array(W * H * 5), all = [0, 0, 0, 0];
  for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) { const [r, g, b, a] = at(x, y), k = 5 * (Math.floor(y * H / h) * W + Math.floor(x * W / w)), f = a / 255; sum[k] += linear[r] * f; sum[k + 1] += linear[g] * f; sum[k + 2] += linear[b] * f; sum[k + 3] += f; sum[k + 4]++; all[0] += linear[r] * f; all[1] += linear[g] * f; all[2] += linear[b] * f; all[3] += f; }
  const mean = all[3] > 0 ? all.slice(0, 3).map(v => v / all[3]) : [1, 1, 1];
  return {mean, sample(u, v) { const x = Math.min(W - 1, Math.floor((u - Math.floor(u)) * W)), y = Math.min(H - 1, Math.floor((v - Math.floor(v)) * H)), k = 5 * (y * W + x), f = sum[k + 3]; return f > .3 * sum[k + 4] ? [sum[k] / f, sum[k + 1] / f, sum[k + 2] / f] : mean; }};
}
function png(b) {
  let p = 8, w, h, bits, type, laced, palette, clear; const parts = [];
  while (p < b.length) { const n = b.readUInt32BE(p), kind = b.toString('latin1', p + 4, p + 8), d = b.subarray(p + 8, p + 8 + n); p += 12 + n; if (kind === 'IHDR') { w = d.readUInt32BE(0); h = d.readUInt32BE(4); bits = d[8]; type = d[9]; laced = d[12]; } else if (kind === 'PLTE') palette = d; else if (kind === 'tRNS') clear = d; else if (kind === 'IDAT') parts.push(d); else if (kind === 'IEND') break; }
  if (laced) return null; const n = {0: 1, 2: 3, 3: 1, 4: 2, 6: 4}[type], row = Math.ceil(w * n * bits / 8), step = Math.max(1, n * bits >> 3), raw = zlib.inflateSync(Buffer.concat(parts)), out = Buffer.alloc(row * h);
  for (let y = 0, s = 0; y < h; y++) { const f = raw[s++], at = y * row; for (let i = 0; i < row; i++) { const a = i >= step ? out[at + i - step] : 0, u = y ? out[at + i - row] : 0, c = y && i >= step ? out[at + i - row - step] : 0; let add = 0; if (f === 1) add = a; else if (f === 2) add = u; else if (f === 3) add = a + u >> 1; else if (f === 4) { const q = a + u - c, pa = Math.abs(q - a), pb = Math.abs(q - u), pc = Math.abs(q - c); add = pa <= pb && pa <= pc ? a : pb <= pc ? u : c; } out[at + i] = raw[s++] + add; } }
  const get = (x, y, k) => { const i = x * n + k; if (bits === 8) return out[y * row + i]; if (bits === 16) return out[y * row + 2 * i]; const per = 8 / bits, v = out[y * row + Math.floor(i / per)] >> 8 - bits * (i % per + 1) & (1 << bits) - 1; return type === 3 ? v : v * 255 / ((1 << bits) - 1); };
  return reduce(w, h, (x, y) => { if (type === 3) { const i = get(x, y, 0); return [palette[3 * i], palette[3 * i + 1], palette[3 * i + 2], clear?.[i] ?? 255]; } if (n < 3) { const g = Math.round(get(x, y, 0)); return [g, g, g, n === 2 ? get(x, y, 1) : 255]; } return [get(x, y, 0), get(x, y, 1), get(x, y, 2), n === 4 ? get(x, y, 3) : 255]; });
}
// Of a JPEG only the mean of each block of 8 x 8.
function jpeg(b) {
  const quant = [], tables = {}; let p = 2, frame = null, restart = 0, adobe = -1;
  while (p < b.length) {
    if (b[p] !== 0xff) { p++; continue; } const m = b[p + 1]; if (m === 0xff || m === 0 || m >= 0xd0 && m <= 0xd8) { p += m === 0xff ? 1 : 2; continue; } if (m === 0xd9) break; const n = b.readUInt16BE(p + 2), d = b.subarray(p + 4, p + 2 + n); p += 2 + n;
    if (m === 0xdb) for (let i = 0; i < d.length;) { const wide = d[i] >> 4, id = d[i] & 15; quant[id] = wide ? d.readUInt16BE(i + 1) : d[i + 1]; i += 1 + (wide ? 128 : 64); }
    else if (m === 0xc4) for (let i = 0; i < d.length;) { const id = d[i], counts = d.subarray(i + 1, i + 17); let code = 0, k = i + 17; const t = new Map(); for (let l = 1; l <= 16; l++) { for (let c = 0; c < counts[l - 1]; c++) t.set(code++ | 1 << l, d[k++]); code <<= 1; } tables[id] = t; i = k; }
    else if (m === 0xdd) restart = d.readUInt16BE(0); else if (m === 0xee && d.toString('latin1', 0, 5) === 'Adobe') adobe = d[11];
    else if (m === 0xc0 || m === 0xc1 || m === 0xc2) { frame = {h: d.readUInt16BE(1), w: d.readUInt16BE(3), progressive: m === 0xc2, parts: []}; for (let i = 0; i < d[5]; i++) frame.parts.push({id: d[6 + 3 * i], h: d[7 + 3 * i] >> 4, v: d[7 + 3 * i] & 15, q: d[8 + 3 * i]}); }
    else if (m === 0xda) {
      if (!frame) return null; const parts = Array.from({length: d[0]}, (_, i) => Object.assign(frame.parts.find(c => c.id === d[1 + 2 * i]), {dc: d[2 + 2 * i] >> 4, ac: d[2 + 2 * i] & 15})), low = frame.progressive ? d[d.length - 1] & 15 : 0; if (frame.progressive && (d[d.length - 3] > 0 || d[d.length - 1] >> 4)) continue; // finer detail
      const all = frame.parts, H = Math.max(...all.map(c => c.h)), V = Math.max(...all.map(c => c.v)), alone = parts.length === 1, one = parts[0], mw = alone ? Math.ceil(Math.ceil(frame.w * one.h / H) / 8) : Math.ceil(frame.w / (8 * H)), mh = alone ? Math.ceil(Math.ceil(frame.h * one.v / V) / 8) : Math.ceil(frame.h / (8 * V)); for (const c of parts) { c.w = Math.ceil(frame.w / (8 * H)) * c.h; c.data = new Float32Array(c.w * Math.ceil(frame.h / (8 * V)) * c.v); c.last = 0; }
      let acc = 0, have = 0; const bit = () => { if (!have) { acc = b[p++] ?? 0; if (acc === 0xff) { if (b[p] === 0) p++; else { p--; acc = 0; } } have = 8; } return acc >> --have & 1; }, bits = n => { let v = 0; while (n--) v = v << 1 | bit(); return v; }, code = t => { let c = 1; for (let l = 0; l < 16; l++) { c = c << 1 | bit(); const v = t.get(c); if (v !== undefined) return v; } throw Error('jpeg'); };
      for (let k = 0; k < mw * mh; k++) {
        if (restart && k && k % restart === 0) { have = 0; while (p < b.length && !(b[p] === 0xff && b[p + 1] >= 0xd0 && b[p + 1] <= 0xd7)) p++; p += 2; for (const c of parts) c.last = 0; }
        for (const c of parts) for (let v = 0; v < (alone ? 1 : c.v); v++) for (let h = 0; h < (alone ? 1 : c.h); h++) { const s = code(tables[c.dc]); let diff = s ? bits(s) : 0; if (s && diff < 1 << s - 1) diff -= (1 << s) - 1; c.last += diff; c.data[(Math.floor(k / mw) * (alone ? 1 : c.v) + v) * c.w + k % mw * (alone ? 1 : c.h) + h] = c.last * (1 << low) * quant[c.q] / 8 + 128; if (!frame.progressive) for (let i = 1; i < 64; i++) { const rs = code(tables[16 | c.ac]), r = rs >> 4, n = rs & 15; if (!n) { if (r < 15) break; i += 15; continue; } i += r; bits(n); } }
      }
      if (all.some(c => !c.data)) continue; // colours apart: the next ones follow
      const fix = v => Math.max(0, Math.min(255, Math.round(v))), W = Math.ceil(frame.w / 8), Hh = Math.ceil(frame.h / 8), of = (c, x, y) => c.data[Math.floor(y * c.v / V) * c.w + Math.floor(x * c.h / H)];
      return reduce(W, Hh, (x, y) => { const [a, cb, cr, k] = all.map(c => of(c, x, y)); if (all.length === 1) return [fix(a), fix(a), fix(a), 255]; if (k !== undefined) return [fix(a * k / 255), fix(cb * k / 255), fix(cr * k / 255), 255]; return adobe === 0 ? [fix(a), fix(cb), fix(cr), 255] : [fix(a + 1.402 * (cr - 128)), fix(a - .344136 * (cb - 128) - .714136 * (cr - 128)), fix(a + 1.772 * (cb - 128)), 255]; });
    }
  }
  return null;
}
export function colours(bytes) { try { return bytes[0] === 0x89 ? png(bytes) : bytes[0] === 0xff && bytes[1] === 0xd8 ? jpeg(bytes) : null; } catch { return null; } }
