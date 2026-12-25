// Engine.Js.Game: the values of clip-path. A shape is [name, its arguments...] with the box it is measured in: inset, circle and
// ellipse end as a round box (ui.js clips with it like overflow does), polygon and path as a path that is drawn as a mask.
const BOXES = /^(border|padding|content|margin|fill|stroke|view)-box$/;

// t: words, splitTop, len(v, base, font size), placeOf (a position as [x, y]), note, betweenLengths(a, b, t, style).
export function clipper(t) {
  const parsed = new Map();
  const list = v => t.words(v), inset = a => { const at = a.findIndex(w => /^round$/i.test(w)), q = at < 0 ? a : a.slice(0, at), [w = '0px', x = w, y = w, z = x] = q; return [w, x, y, z, at < 0 ? '0px' : a.slice(at + 1).join(' ')]; };
  function shape(name, inside) {
    const a = list(inside.replace(/,/g, ' ')), at = a.findIndex(w => /^at$/i.test(w)), sizes = at < 0 ? a : a.slice(0, at), centre = () => t.placeOf(at < 0 ? 'center' : a.slice(at + 1).join(' '));
    switch (name) {
      case 'inset': return ['inset', ...inset(a)];
      case 'rect': { const [w, x, y, z, r] = inset(a); return ['inset', w === 'auto' ? '0px' : w, x === 'auto' ? '0px' : `calc(100% - ${x})`, y === 'auto' ? '0px' : `calc(100% - ${y})`, z === 'auto' ? '0px' : z, r]; }
      case 'xywh': { const at = a.findIndex(w => /^round$/i.test(w)), [x, y, w, h] = a; if (h == null) return null; return ['inset', y, `calc(100% - ${x} - ${w})`, `calc(100% - ${y} - ${h})`, x, at < 0 ? '0px' : a.slice(at + 1).join(' ')]; }
      case 'circle': return sizes.length > 1 ? null : ['circle', sizes[0] ?? 'closest-side', ...centre()];
      case 'ellipse': return sizes.length === 1 || sizes.length > 2 ? null : ['ellipse', sizes[0] ?? 'closest-side', sizes[1] ?? 'closest-side', ...centre()];
      case 'polygon': case 'path': {
        const parts = t.splitTop(inside), odd = /^(evenodd|nonzero)$/i.test(parts[0] ?? '') ? parts.shift().toLowerCase() === 'evenodd' : false;
        if (name === 'path') { const d = /^(["'])([\s\S]*)\1$/.exec(parts.join(',').trim()); return d ? ['path', odd, d[2]] : null; }
        const points = parts.map(list); return points.length && points.every(p => p.length === 2) ? ['polygon', odd, ...points.flat()] : null;
      }
    }
    return null;
  }
  // {shape, box} or {url}; null: no clip.
  function parse(v) {
    if (!v || v === 'none') return null;
    let r = parsed.get(v); if (r !== undefined) return r;
    if (parsed.size > 2000) parsed.clear();
    r = null; const u = /^url\(\s*["']?#([^"')]+)["']?\s*\)$/i.exec(v.trim());
    if (u) r = {url: u[1]};
    else {
      let box = 'border-box', what = null, bad = false;
      for (const w of list(v)) { const m = /^([a-z]+)\(([\s\S]*)\)$/i.exec(w); if (m && !what) { what = shape(m[1].toLowerCase(), m[2]); bad ||= !what; } else if (BOXES.test(w)) box = w; else bad = true; }
      if (bad) t.note('JS_UI_CSS_UNSUPPORTED', 'clip-path: ' + v.slice(0, 80) + ' (not applied)'); else r = {shape: what ?? ['inset', '0px', '0px', '0px', '0px', '0px'], box, own: !what};
    }
    parsed.set(v, r); return r;
  }
  // The shape in the box [x, y, w, h]: {box, radius} (radius: the value of border-radius, or [rx, ry]), or {geo, odd} for svg.js.
  function place([name, ...a], [x, y, w, h], fs) {
    const across = v => t.len(v, w, fs) ?? 0, down = v => t.len(v, h, fs) ?? 0;
    if (name === 'inset') {
      let [p, q, r, s] = [down(a[0]), across(a[1]), down(a[2]), across(a[3])];
      if (p + r > h && p + r > 0) { const f = h / (p + r); p *= f; r *= f; } if (q + s > w && q + s > 0) { const f = w / (q + s); q *= f; s *= f; }
      return {box: [x + s, y + p, Math.max(0, w - q - s), Math.max(0, h - p - r)], radius: a[4]};
    }
    if (name === 'circle' || name === 'ellipse') {
      const round = name === 'circle', cx = across(a[round ? 1 : 2]), cy = down(a[round ? 2 : 3]), side = [Math.abs(cx), Math.abs(w - cx), Math.abs(cy), Math.abs(h - cy)];
      const size = (v, k, base) => v === 'closest-side' ? Math.min(...(round ? side : side.slice(k, k + 2))) : v === 'farthest-side' ? Math.max(...(round ? side : side.slice(k, k + 2))) : Math.max(0, t.len(v, base, fs) ?? 0);
      const rx = size(a[0], 0, round ? Math.sqrt((w * w + h * h) / 2) : w), ry = round ? rx : size(a[1], 2, h);
      return {box: [x + cx - rx, y + cy - ry, 2 * rx, 2 * ry], radius: [rx, ry]};
    }
    if (name === 'path') return {geo: ['d', a[1]], at: [x, y], odd: a[0]};
    const p = []; for (let k = 1; k < a.length; k += 2) p.push(across(a[k]), down(a[k + 1])); return {geo: ['poly', p.join(' '), 1], at: [x, y], odd: a[0]};
  }
  const NUMBER = /[-+]?(?:\d+\.?\d*|\.\d+)(?:e[-+]?\d+)?/gi;
  // The value between two of the same kind, else undefined.
  function between(a, b, f, s) {
    const p = parse(a), q = parse(b); if (!p?.shape || !q?.shape || p.box !== q.box || p.own !== q.own || p.shape[0] !== q.shape[0] || p.shape.length !== q.shape.length) return undefined;
    const [name, ...u] = p.shape, v = q.shape.slice(1), box = p.box === 'border-box' ? '' : ' ' + p.box, mix = (x, y) => x === y ? x : t.betweenLengths(x, y, f, s);
    if (name === 'path') { if (u[0] !== v[0] || u[1].replace(NUMBER, '0') !== v[1].replace(NUMBER, '0')) return undefined; const n = v[1].match(NUMBER) ?? []; let k = 0; return `path(${u[0] ? 'evenodd, ' : ''}"${u[1].replace(NUMBER, x => ' ' + +(+x + (n[k++] - x) * f).toFixed(4))}")${box}`; }
    if (name === 'polygon') { if (u[0] !== v[0]) return undefined; const l = u.slice(1).map((x, k) => mix(x, v[k + 1])), out = []; for (let k = 0; k < l.length; k += 2) out.push(l[k] + ' ' + l[k + 1]); return `polygon(${u[0] ? 'evenodd, ' : ''}${out.join(', ')})${box}`; }
    if (name === 'inset') {
      let radius = u[4]; if (u[4] !== v[4]) { const split = r => { const [c, d = c] = r.split(/\s*\/\s*/); return [c, d].map(o => { const [w, x = w, y = w, z = x] = list(o); return [w, x, y, z]; }); }, c = split(u[4]), d = split(v[4]); radius = c.map((o, i) => o.map((x, k) => mix(x, d[i][k])).join(' ')).join(' / '); }
      return `inset(${u.slice(0, 4).map((x, k) => mix(x, v[k])).join(' ')} round ${radius})${box}`;
    }
    const n = name === 'circle' ? 1 : 2; if (u.slice(0, n).some((x, k) => x !== v[k] && (/side/.test(x) || /side/.test(v[k])))) return undefined;
    return `${name}(${u.slice(0, n).map((x, k) => mix(x, v[k])).join(' ')} at ${u.slice(n).map((x, k) => 'left ' + mix(x, v[n + k])).map((x, k) => k ? x.replace('left', 'top') : x).join(' ')})${box}`;
  }
  return {parse, place, between};
}
