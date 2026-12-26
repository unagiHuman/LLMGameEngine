// ResizeObserver and IntersectionObserver for a page (page.js), which runs them each frame after its requestAnimationFrame callbacks
// and before the frame is drawn, so what a callback resizes or draws is in that frame.
// env: layout(time) lays the page out, box(el) -> {x, y, width, height (content), outerWidth, outerHeight (border), left, top (padding)} or
// null, rect(el) -> its rectangle in the window, clips(el, root) -> the rectangles that cut it, up to root, ratio(), report(error).
export function observers(env) {
  const resizers = new Set(), viewers = new Set();
  const callable = (fn, name) => { if (typeof fn !== 'function') throw new TypeError(`Failed to construct '${name}': parameter 1 is not of type 'Function'.`); return fn; };
  const element = (el, name, method = 'observe') => { if (el?.nodeType !== 1) throw new TypeError(`Failed to execute '${method}' on '${name}': parameter 1 is not of type 'Element'.`); return el; };
  const call = (o, list) => { try { o._fn.call(o, list, o); } catch (e) { env.report(e); } };
  const rectangle = (x, y, width, height) => ({x, y, width, height, top: y, left: x, right: x + width, bottom: y + height, toJSON() { const {toJSON, ...r} = this; return r; }});
  const depth = el => { let n = 0; for (; el; el = el.parentNode) n++; return n; };
  const NONE = {x: 0, y: 0, width: 0, height: 0, outerWidth: 0, outerHeight: 0, left: 0, top: 0};
  const BOXES = {'content-box': (b, k) => [b.width, b.height], 'border-box': (b, k) => [b.outerWidth, b.outerHeight],
    'device-pixel-content-box': (b, k) => [Math.round((b.x + b.width) * k) - Math.round(b.x * k), Math.round((b.y + b.height) * k) - Math.round(b.y * k)]};

  class ResizeObserverEntry { }
  class ResizeObserver {
    constructor(fn) { this._fn = callable(fn, 'ResizeObserver'); this._seen = new Map(); }
    observe(el, options = {}) {
      element(el, 'ResizeObserver'); const box = options.box ?? 'content-box';
      if (!Object.hasOwn(BOXES, box)) throw new TypeError(`Failed to execute 'observe' on 'ResizeObserver': The provided value '${box}' is not a valid enum value of type ResizeObserverBoxOptions.`);
      if (this._seen.get(el)?.box === box) return;
      this._seen.delete(el); this._seen.set(el, {box, size: null}); resizers.add(this);
    }
    unobserve(el) { this._seen.delete(element(el, 'ResizeObserver', 'unobserve')); if (!this._seen.size) resizers.delete(this); }
    disconnect() { this._seen.clear(); resizers.delete(this); }
  }
  // The changed ones deeper in the tree than those of the round before, then what their callbacks changed, as browsers do.
  function resized(time) {
    const k = env.ratio();
    for (let above = 0, again = false; ; again = true) {
      if (again) env.layout(time);
      const news = []; let least = Infinity, left = false;
      for (const o of resizers) {
        const entries = [];
        for (const [el, seen] of o._seen) {
          const b = env.box(el) ?? NONE, size = BOXES[seen.box](b, k);
          if (seen.size && seen.size[0] === size[0] && seen.size[1] === size[1]) continue;
          const d = depth(el); if (d <= above) { left = true; continue; }
          least = Math.min(least, d); seen.size = size;
          const sizes = how => { const [inlineSize, blockSize] = BOXES[how](b, k); return [{inlineSize, blockSize}]; };
          entries.push(Object.assign(new ResizeObserverEntry(), {target: el, contentRect: rectangle(b.left, b.top, b.width, b.height), borderBoxSize: sizes('border-box'), contentBoxSize: sizes('content-box'), devicePixelContentBoxSize: sizes('device-pixel-content-box')}));
        }
        if (entries.length) news.push([o, entries]);
      }
      if (!news.length) { if (left) env.report(new Error('ResizeObserver loop completed with undelivered notifications.')); return again; }
      above = least; for (const [o, entries] of news) call(o, entries);
    }
  }

  // "10px 5% ..." -> [[value, unit] x 4]
  const margins = text => {
    const l = String(text ?? '0px').trim().split(/\s+/).filter(Boolean).map(v => { const m = /^([+-]?(?:\d+\.?\d*|\.\d+))(px|%)$/.exec(v) ?? (/^[+-]?0+$/.test(v) ? [0, 0, 'px'] : null); if (!m) throw new DOMException("Failed to construct 'IntersectionObserver': rootMargin must be specified in pixels or percent.", 'SyntaxError'); return [+m[1], m[2]]; });
    if (l.length > 4) throw new DOMException("Failed to construct 'IntersectionObserver': Extra text found at the end of rootMargin.", 'SyntaxError');
    const [a = [0, 'px'], b = a, c = a, d = b] = l; return [a, b, c, d];
  };
  const cut = (a, b) => { const x = Math.max(a.left, b.left), y = Math.max(a.top, b.top), r = Math.min(a.right, b.right), d = Math.min(a.bottom, b.bottom); return r < x || d < y ? null : rectangle(x, y, r - x, d - y); };
  class IntersectionObserverEntry { }
  class IntersectionObserver {
    constructor(fn, options = {}) {
      this._fn = callable(fn, 'IntersectionObserver'); this._seen = new Map(); this._records = []; this.root = options.root ?? null;
      if (this.root && this.root.nodeType !== 1 && this.root.nodeType !== 9) throw new TypeError("Failed to construct 'IntersectionObserver': member root is not of type '(Document or Element)'.");
      this._margins = margins(options.rootMargin); this.rootMargin = this._margins.map(m => m.join('')).join(' ');
      const t = [options.threshold ?? 0].flat().map(Number).sort((a, b) => a - b);
      if (t.some(v => !(v >= 0 && v <= 1))) throw new RangeError("Failed to construct 'IntersectionObserver': Threshold values must be numbers between 0 and 1");
      this.thresholds = t.length ? t : [0];
    }
    observe(el) { element(el, 'IntersectionObserver'); if (!this._seen.has(el)) { this._seen.set(el, null); viewers.add(this); } }
    unobserve(el) { this._seen.delete(element(el, 'IntersectionObserver', 'unobserve')); if (!this._seen.size) viewers.delete(this); }
    disconnect() { this._seen.clear(); this._records = []; viewers.delete(this); }
    takeRecords() { return this._records.splice(0); }
  }
  function viewed(time) {
    for (const o of viewers) {
      const inner = o.root?.nodeType === 1 ? o.root : null, r = env.rootRect(inner), at = ([v, unit], whole) => unit === '%' ? v / 100 * whole : v, m = o._margins;
      const root = rectangle(r.left - at(m[3], r.width), r.top - at(m[0], r.height), r.width + at(m[1], r.width) + at(m[3], r.width), r.height + at(m[0], r.height) + at(m[2], r.height));
      for (const [el, before] of o._seen) {
        const q = env.rect(el), box = q ? rectangle(q.left, q.top, q.width, q.height) : rectangle(0, 0, 0, 0);
        let part = q && el !== inner && (!inner || inner.contains(el)) ? box : null;
        if (part) for (const c of env.clips(el, inner)) if (!(part = cut(part, c))) break;
        part &&= cut(part, root);
        const on = !!part, area = box.width * box.height, ratio = !on ? 0 : area ? Math.min(1, part.width * part.height / area) : 1;
        const step = on ? o.thresholds.filter(t => t <= ratio).length : 0; // 0 and touching: below the first threshold
        const shows = on && step > 0; if (before && before[0] === step && before[1] === shows) continue;
        o._seen.set(el, [step, shows]);
        o._records.push(Object.assign(new IntersectionObserverEntry(), {time, target: el, rootBounds: q ? root : rectangle(0, 0, 0, 0), boundingClientRect: box, intersectionRect: part ?? rectangle(0, 0, 0, 0), isIntersecting: shows, isVisible: false, intersectionRatio: ratio}));
      }
    }
    for (const o of [...viewers]) if (o._records.length) call(o, o.takeRecords());
  }
  return {
    ResizeObserver, ResizeObserverEntry, IntersectionObserver, IntersectionObserverEntry,
    run(time) { if (!resizers.size && !viewers.size) return; env.layout(time); if (resizers.size) resized(time); if (viewers.size) viewed(time); },
  };
}
