// Elements that scroll (overflow: auto, scroll, and hidden from a script): how far each is scrolled, its bars, what the wheel, the bars,
// a finger, the keys and the page do to them, and the scroll and scrollend events. ui.js lays the page out as if nothing were scrolled and
// asks here how far to move what is in each box. Sizes, steps and times are those of Chrome on Windows.
const LINE = 40, PAGE = .875, GREY = [139, 139, 139, 1], DARK = [99, 99, 99, 1], TRACK = [252, 252, 252, 1], SLOP = 8;
const page = el => el.localName === 'body' || el.localName === 'html';

export function scroller(env) {
  const {document, note, len, color, easing, touched, contains} = env;
  const states = new Map(); // element -> {x, y: how far; v, h: whether overflow: auto shows a bar; told: what the page was told; run, fling}
  const stateOf = el => { let st = states.get(el); if (!st) states.set(el, st = {x: 0, y: 0, v: false, h: false, told: [0, 0], run: null, fling: null, busy: false}); return st; };
  const soft = easing('ease-in-out'), late = easing('cubic-bezier(0, 0, .58, 1)'), smooth = easing('cubic-bezier(.4, 0, 0, 1)');
  let press = null, pan = null, over = null, pressed = null, latch = null, moved = false, clock = 0;

  // ---------- the room of the bars ----------
  // The bars the page draws itself (::-webkit-scrollbar); scrollbar-width and scrollbar-color win over them, as in Chrome.
  const custom = s => s.bars?.bar && (s['scrollbar-width'] ?? 'auto') === 'auto' && (s['scrollbar-color'] ?? 'auto') === 'auto' ? s.bars : null;
  function thick(s) {
    const w = s['scrollbar-width']; if (w === 'none') return [0, 0]; if (w === 'thin') return [10, 10];
    const c = custom(s); if (!c) return [15, 15]; if (c.bar.display === 'none') return [0, 0];
    const fs = c.bar['font-size']; return [Math.round(len(c.bar.width, 0, fs) ?? 15), Math.round(len(c.bar.height, 0, fs) ?? 15)];
  }
  // b.sb: [the width of the bar at the right, the height of the one at the bottom] of a box that can scroll, taken from what is in it.
  function room(b) {
    b.sb = null; const s = b.s, x = s['overflow-x'], y = s['overflow-y'];
    if (!x || x === 'visible' || x === 'clip' || !y || b.anon || b.part || b.replaced || b.field || b.el.pseudo || b.display === 'inline' || page(b.el)) return;
    b.sb = [0, 0]; if (x === 'hidden' && y === 'hidden' && !s['scrollbar-gutter']) return;
    const st = states.get(b.el), t = thick(s), g = s['scrollbar-gutter'] ?? ''; if (/both-edges/.test(g)) note('JS_UI_CSS_UNSUPPORTED', 'scrollbar-gutter: both-edges (room at the end only)');
    if (y === 'scroll' || y === 'auto' && st?.v || /stable/.test(g)) b.sb[0] = t[0]; if (x === 'scroll' || x === 'auto' && st?.h) b.sb[1] = t[1];
    b.pd[1] += b.sb[0]; b.pd[2] += b.sb[1];
  }
  const view = (b, i) => Math.max(0, i ? b.h - b.bd[0] - b.bd[2] - b.sb[1] : b.w - b.bd[1] - b.bd[3] - b.sb[0]);
  const far = (b, i) => { b.ext ??= []; return b.ext[i] ??= Math.max(view(b, i), env.extent(b, i)); };
  const most = (b, i) => Math.max(0, Math.round(far(b, i)) - Math.round(view(b, i)));
  // After a layout: the bars that overflow: auto needs now. True: other ones than it was laid out with.
  function settle(placed, first) {
    let other = false; if (first) for (const st of states.values()) st.grew = null;
    for (const b of placed) if (b.sb && b.x != null) for (const [i, k, p] of [[1, 'v', 'overflow-y'], [0, 'h', 'overflow-x']]) if (b.s[p] === 'auto') {
      const had = states.get(b.el)?.[k] ?? false, need = most(b, i) > 0; if (had === need) continue; const st = stateOf(b.el); st.grew ??= {};
      if (!need && st.grew[k]) continue; if (need) st.grew[k] = true; st[k] = need; if (thick(b.s)[1 - i]) other = true;
    }
    return other;
  }
  // Moves what is in the scrolled boxes from where the last call left it; how far is kept within what there is.
  function apply(placed) {
    for (const [el] of states) if (!el.isConnected) states.delete(el);
    for (const b of placed) if (b.sb && b.x != null) {
      const st = states.get(b.el), was = b.off ?? [0, 0]; if (!st || !st.x && !st.y && !was[0] && !was[1]) continue; const step = 1 / (env.ratio() || 1);
      for (const [i, k] of [[0, 'x'], [1, 'y']]) st[k] = Math.max(0, Math.min(most(b, i), Math.round(st[k] / step) * step));
      far(b, 0); far(b, 1); b.off = [st.x, st.y]; if (st.x !== was[0] || st.y !== was[1]) env.roll(b, was[0] - st.x, was[1] - st.y);
    }
  }

  // ---------- moving ----------
  const boxOf = el => { const b = env.box(el); return b?.sb && b.x != null ? b : null; };
  const aim = st => st.run ? st.run.to : [st.x, st.y];
  const within = (b, x, y) => [Math.max(0, Math.min(most(b, 0), x)), Math.max(0, Math.min(most(b, 1), y))];
  function jump(st, x, y) { const step = 1 / (env.ratio() || 1); x = Math.round(x / step) * step; y = Math.round(y / step) * step; if (st.x === x && st.y === y) return; st.x = x; st.y = y; touched(); }
  // how: null at once, else the time in ms and its curve.
  function go(b, x, y, how) {
    const st = stateOf(b.el), to = within(b, x, y); st.fling = null;
    if (!how) { st.run = null; jump(st, ...to); return [st.x, st.y]; }
    if (to[0] === st.x && to[1] === st.y) { st.run = null; return to; } st.run = {from: [st.x, st.y], to, t: null, ms: how[0], ease: how[1]}; return to;
  }
  // By the user: a short glide, which goes on without a new start when it is under way.
  function by(b, dx, dy) { const st = stateOf(b.el), [x, y] = aim(st); go(b, x + dx, y + dy, [150, st.run ? late : soft]); }
  const gliding = (b, how) => how === 'smooth' || how !== 'instant' && b.s['scroll-behavior'] === 'smooth';
  function send(b, x, y, behavior) {
    const st = stateOf(b.el), to = within(b, x, y); return go(b, x, y, gliding(b, behavior) ? [Math.min(720, Math.sqrt(Math.max(Math.abs(to[0] - st.x), Math.abs(to[1] - st.y))) / .06), smooth] : null);
  }
  // Before the frame's animation callbacks: what glides moves on, and the page hears of it.
  function step(t) {
    clock = t; if (press?.again) { press.next ??= t + 250; if (t >= press.next) { press.next = t + 50; press.again(); } press.stop(); }
    for (const [el, st] of [...states]) {
      if (st.run) { const r = st.run, k = Math.min(1, (t - (r.t ??= t)) / r.ms), e = k < 1 ? r.ease(k) : 1; jump(st, r.from[0] + (r.to[0] - r.from[0]) * e, r.from[1] + (r.to[1] - r.from[1]) * e); if (k >= 1) st.run = null; }
      else if (st.fling) {
        const f = st.fling, dt = Math.min(50, t - (f.t ?? t - 16)), b = boxOf(el); f.t = t; f.at ??= [st.x, st.y]; const x = f.at[0] + f.v[0] * dt, y = f.at[1] + f.v[1] * dt, to = b ? within(b, x, y) : [st.x, st.y];
        jump(st, ...to); f.at = to; f.v = f.v.map((v, i) => to[i] === [x, y][i] ? v * Math.exp(-dt / 325) : 0); if (Math.hypot(...f.v) < .02) st.fling = null;
      }
      if (!el.isConnected) continue; const tell = type => el.dispatchEvent(d => d.makeEvent(type, {bubbles: false, cancelable: false}));
      if (st.x !== st.told[0] || st.y !== st.told[1]) { st.told = [st.x, st.y]; st.busy = moved = true; tell('scroll'); }
      if (st.busy && !st.run && !st.fling && press?.el !== el && pan?.el !== el) { st.busy = false; tell('scrollend'); }
    }
  }

  // ---------- which one ----------
  const canGo = (b, i, d) => { if (!d) return false; const v = aim(states.get(b.el) ?? {x: 0, y: 0})[i]; return d < 0 ? v > 0 : v < most(b, i); };
  const byUser = (b, i) => /^(auto|scroll)$/.test(b.s[i ? 'overflow-y' : 'overflow-x']);
  // The nearest box around el that the user can move this way; stops where overscroll-behavior does, or touch-action (for a finger).
  function find(el, dx, dy, finger) {
    for (let a = el; a?.nodeType === 1 && !page(a); a = a.parentElement) {
      if (finger) { const t = env.style(a)?.['touch-action'] ?? 'auto'; if (t !== 'auto' && !/manipulation/.test(t) && !(dy ? /pan-(y|up|down)/ : /pan-(x|left|right)/).test(t)) return null; }
      const b = boxOf(a); if (!b) { if (env.box(a)?.pos === 'fixed') return null; continue; }
      if (byUser(b, 0) && canGo(b, 0, dx) || byUser(b, 1) && canGo(b, 1, dy)) return b;
      if ((byUser(b, 0) || byUser(b, 1)) && /contain|none/.test(b.s[dy ? 'overscroll-behavior-y' : 'overscroll-behavior-x'] ?? '') || b.pos === 'fixed') return null;
    }
    return null;
  }
  function wheel(el, p, ev) {
    if (ev.ctrlKey) return false; let dx = p.deltaX ?? 0, dy = p.deltaY ?? 0; if (ev.shiftKey && !dx) [dx, dy] = [dy, 0];
    // While the wheel turns, the box it began with keeps it.
    let b = latch && clock - latch.t < 200 && latch.el.isConnected && contains(latch.el, el) ? boxOf(latch.el) : null; b ??= find(el, dx, dy); if (!b) return false;
    latch = {el: b.el, t: clock}; by(b, byUser(b, 0) ? dx : 0, byUser(b, 1) ? dy : 0); return true;
  }
  function key(ev) {
    if (ev.ctrlKey || ev.altKey || ev.metaKey || ev.isComposing) return; const el = document.activeElement, t = el?.localName, k = ev.key;
    if (t === 'textarea' || t === 'select' || el?.isContentEditable || t === 'input' && !/^(checkbox|radio|button|submit|reset)$/.test(el.type) || k === ' ' && /^(button|input|summary)$/.test(t)) return;
    const down = {ArrowDown: 1, PageDown: 1, End: 1, ' ': ev.shiftKey ? -1 : 1, ArrowUp: -1, PageUp: -1, Home: -1}[k], side = {ArrowRight: 1, ArrowLeft: -1}[k]; if (!down && !side) return;
    const from = el && el !== document.body ? el : pressed?.isConnected ? pressed : null, b = from && find(from, side ?? 0, down ?? 0); if (!b) return;
    if (k === 'Home' || k === 'End') { const st = stateOf(b.el); go(b, aim(st)[0], k === 'Home' ? 0 : most(b, 1), [150, soft]); } else by(b, (side ?? 0) * LINE, (down ?? 0) * (/^Arrow/.test(k) ? LINE : Math.floor(view(b, 1) * PAGE)));
  }

  // ---------- the bars ----------
  // One bar (i: 0 the one at the bottom, 1 the one at the right): its place, the track between the arrows and the thumb in it; null: none shows.
  function bar(b, i) {
    const s = b.s, how = s[i ? 'overflow-y' : 'overflow-x'], t = b.sb[1 - i]; if (!t || !(how === 'scroll' || how === 'auto' && states.get(b.el)?.[i ? 'v' : 'h'])) return null;
    const c = custom(s), x = b.x + b.bd[3], y = b.y + b.bd[0], w = view(b, 0), h = view(b, 1), r = i ? [x + w, y, t, h] : [x, y + h, w, t], a = c ? 0 : t < 15 ? 12 : 18, long = Math.max(0, r[2 + i] - 2 * a), room = most(b, i);
    const small = c ? Math.max(15, len(c.thumb?.[i ? 'min-height' : 'min-width'], long, 16) ?? 0) : 17, size = room ? Math.max(small, Math.round(long * view(b, i) / Math.max(1, far(b, i)))) : 0, thumb = size && size <= long ? size : 0;
    const at = r[i] + a + (thumb ? Math.round((long - thumb) * (states.get(b.el)?.[i ? 'y' : 'x'] ?? 0) / room) : 0); return {i, r, a, t, c, from: r[i] + a, long, at, thumb, room};
  }
  function paint(b, list, clip, o, {fill, sign, box}) {
    const on = part => (press?.el === b.el ? press : over?.el === b.el && !press ? over : null)?.part === part, bars = [bar(b, 0), bar(b, 1)];
    for (const q of bars) if (q) {
      const {i, r, a, t, c} = q, named = part => on(i + part);
      if (c) {
        for (const p of [c.bar, c.track]) if (p) box(p, r); const held = press?.el === b.el && press.part === i + 'thumb', p = held && c.held || named('thumb') && c.hover || c.thumb;
        if (p && q.thumb) box(p, i ? [r[0], q.at, t, q.thumb] : [q.at, r[1], q.thumb, t]); continue;
      }
      const two = colours(b.s), lit = part => two ? two[0] : named(part) ? DARK : GREY, back = two ? two[1] : TRACK, thin = t < 15, e = thin ? 2 : 3, w = t - 2 * e;
      fill(...r, back); if (q.thumb) i ? fill(r[0] + e, q.at, w, q.thumb, lit('thumb'), w / 2) : fill(q.at, r[1] + e, q.thumb, w, lit('thumb'), w / 2);
      if (r[2 + i] < 2 * a) continue; const h = thin ? 4.6 : 7, near = thin ? 2.7 : i ? 5 : 4.6, end = r[i] + r[2 + i] - near - h + (i && !thin ? 1 : 0);
      if (i) { sign('up', r[0] + e, r[1] + near, w, h, lit('less')); sign('down', r[0] + e, end, w, h, lit('more')); } else { sign('left', r[0] + near, r[1] + e, h, w, lit('less')); sign('right', end, r[1] + e, h, w, lit('more')); }
    }
    if (bars[0] && bars[1]) { const r = [bars[1].r[0], bars[0].r[1], b.sb[0], b.sb[1]], c = bars[0].c; if (!c) fill(...r, colours(b.s)?.[1] ?? TRACK); else if (c.corner) box(c.corner, r); else fill(...r, [255, 255, 255, 1]); }
  }
  const colours = s => { const v = s['scrollbar-color']; if (!v || v === 'auto') return null; const l = env.words(v).map(c => color(c, s.color)); return l[0] && l[1] ? l : null; };
  // What of the bars of el is at a point (in the space of the box).
  function part(b, x, y) {
    for (const i of [1, 0]) {
      const q = bar(b, i); if (!q || x < q.r[0] || y < q.r[1] || x >= q.r[0] + q.r[2] || y >= q.r[1] + q.r[3]) continue; const v = i ? y : x;
      return {el: b.el, i, q, v, part: i + (v < q.from ? 'less' : v >= q.from + q.long ? 'more' : !q.thumb || v < q.at ? 'before' : v < q.at + q.thumb ? 'thumb' : 'after')};
    }
    return null;
  }
  const point = (b, p) => env.back(b.m, p.clientX, p.clientY);
  const at = (el, p) => { const b = boxOf(el); return b && (b.sb[0] || b.sb[1]) ? part(b, ...point(b, p)) : null; };
  function hold(el, p) {
    const h = at(el, p); if (!h) return false; const {i, part: what} = h, id = p.pointerId ?? 1, name = what.slice(1); press = {el, id, part: what}; touched(); if (!h.q.room) return true;
    const move = d => { const b = boxOf(el); if (b) by(b, i ? 0 : d, i ? d : 0); };
    if (name === 'thumb') { const st = stateOf(el); st.run = st.fling = null; Object.assign(press, {i, v: h.v, from: st[i ? 'y' : 'x']}); return true; }
    press.point = [p.clientX, p.clientY];
    // On an arrow a line, beside the thumb a page until the thumb is there; again while it is held.
    press.again = () => {
      const b = boxOf(el); if (!b) return; if (name === 'less' || name === 'more') { move(name === 'less' ? -LINE : LINE); return; }
      const now = part(b, ...env.back(b.m, ...press.point)); if (now?.part === what) move((name === 'before' ? -1 : 1) * Math.floor(view(b, i) * PAGE));
    };
    // The thumb that comes under the pointer stops there.
    press.stop = () => { const b = boxOf(el), st = states.get(el); if (st?.run && (name === 'before' || name === 'after') && b && part(b, ...env.back(b.m, ...press.point))?.part === i + 'thumb') { st.run = null; touched(); } };
    press.again(); return true;
  }
  function pull(p) {
    if (press.v == null) { press.point = [p.clientX, p.clientY]; return; } const b = boxOf(press.el), q = b && bar(b, press.i); if (!q?.thumb) return;
    const [x, y] = point(b, p), i = press.i, aside = i ? [x - q.r[0], x - q.r[0] - q.t] : [y - q.r[1], y - q.r[1] - q.t], along = i ? y : x, off = aside[0] < -8 * q.t || aside[1] > 8 * q.t || along < q.r[i] - 3 * q.t || along > q.r[i] + q.r[2 + i] + 3 * q.t;
    const v = off ? press.from : press.from + (along - press.v) * q.room / Math.max(1, q.long - q.thumb), st = stateOf(b.el); go(b, i ? st.x : v, i ? v : st.y);
  }

  // ---------- pointers ----------
  // Before the page gets an event. true: the page does not get it; 'cancel': it gets a pointercancel, for the finger scrolls from now on.
  function intercept(type, p, now) {
    const id = p.pointerId ?? 1; if (press?.id === id && type === 'pointermove') { pull(p); return true; }
    if (pan?.id !== id) return false; if (type === 'pointerup' || type === 'pointercancel') {
      const {el, trail} = pan, going = !!el; pan = null; if (!going) return false; const a = trail.find(q => now - q[2] < 100) ?? trail.at(-1), z = trail.at(-1), dt = z[2] - a[2], st = stateOf(el);
      if (type === 'pointerup' && dt > 0 && now - z[2] < 60) { const v = [(a[0] - z[0]) / dt, (a[1] - z[1]) / dt].map(k => Math.max(-6, Math.min(6, k))); if (Math.hypot(...v) > .1) st.fling = {v, t: null}; } return true;
    }
    if (type !== 'pointermove') return false; let news = false;
    if (!pan.el) {
      const dx = pan.x - p.clientX, dy = pan.y - p.clientY; if (Math.hypot(dx, dy) < SLOP) return false; const up = Math.abs(dy) >= Math.abs(dx), b = pan.target.isConnected && find(pan.target, up ? 0 : dx, up ? dy : 0, true);
      if (!b) { pan = null; return false; } pan.el = b.el; pan.trail = [[pan.x, pan.y, now]]; news = true;
    }
    const l = pan.trail, [x, y] = l.at(-1), b = boxOf(pan.el); l.push([p.clientX, p.clientY, now]); if (l.length > 40) l.shift();
    if (b) { const st = stateOf(pan.el); go(b, byUser(b, 0) ? st.x + x - p.clientX : st.x, byUser(b, 1) ? st.y + y - p.clientY : st.y); } return news ? 'cancel' : true;
  }
  function touch(target, p) { if (pan) return; for (const st of states.values()) st.fling = null; pan = {id: p.pointerId ?? 1, x: p.clientX, y: p.clientY, target, el: null}; }

  // ---------- the page ----------
  // Shows el, whose place is r (as laid out now), in every box around it that scrolls. how: per axis start, center, end, nearest or needed.
  function reveal(el, r, [inlineWay, blockWay], behavior) {
    const s = env.style(el), fs = s['font-size'], own = n => len(s['scroll-margin-' + n], 0, fs) ?? 0; r = [r[0] - own('left'), r[1] - own('top'), r[2] + own('left') + own('right'), r[3] + own('top') + own('bottom')];
    if (env.box(el)?.pos === 'fixed') return;
    for (let a = el.parentElement; a && !page(a); a = a.parentElement) {
      const any = env.box(a), b = boxOf(a);
      if (b) {
        const st = states.get(a) ?? {x: 0, y: 0}, pad = (n, i) => len(b.s['scroll-padding-' + n], view(b, i), b.s['font-size']) ?? 0, to = [st.x, st.y];
        for (const [i, way, n, f] of [[0, inlineWay, 'left', 'right'], [1, blockWay, 'top', 'bottom']]) {
          const p0 = (i ? b.y + b.bd[0] : b.x + b.bd[3]) + pad(n, i), p1 = (i ? b.y + b.bd[0] : b.x + b.bd[3]) + view(b, i) - pad(f, i), lo = r[i], hi = lo + r[2 + i], wide = hi - lo > p1 - p0;
          const seen = lo >= p0 && hi <= p1, w = way !== 'needed' ? way : seen ? null : hi <= p0 || lo >= p1 ? 'center' : 'nearest';
          to[i] += w === 'start' ? lo - p0 : w === 'end' ? hi - p1 : w === 'center' ? (lo + hi - p0 - p1) / 2 : w === 'nearest' && !(lo <= p0 && hi >= p1) && !seen ? (lo < p0) === !wide ? lo - p0 : hi - p1 : 0;
        }
        const from = [st.x, st.y], end = send(b, ...to, behavior); r = [r[0] - end[0] + from[0], r[1] - end[1] + from[1], r[2], r[3]];
      }
      if (any?.pos === 'fixed') return;
    }
  }
  return {
    room, settle, apply, paint, step, wheel, key, intercept, touch, hold, reveal, far, view, holds: el => !!boxOf(el),
    offset: el => { const b = boxOf(el), st = b && states.get(el); return st ? [st.x, st.y] : [0, 0]; }, to(el, x, y, behavior) { const b = boxOf(el); if (b) send(b, x, y, behavior); },
    release(p) { if (press?.id === (p.pointerId ?? 1)) { press = null; touched(); } }, busy: () => !!press, pressedOn(el) { pressed = el; },
    point(el, p) { const h = el && p.pointerType !== 'touch' ? at(el, p) : null; if (over?.el !== h?.el || over?.part !== h?.part) touched(); over = h && {el, part: h.part}; }, leave() { if (over) touched(); over = null; },
    // Whether something scrolled since it was asked last: what is under the pointer may be another element.
    moved() { const m = moved; moved = false; return m; },
  };
}
