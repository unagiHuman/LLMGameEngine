// element.animate() (Web Animations): the keyframes and times of animations a script makes. ui.js puts the values over the
// styles (the way of @keyframes) and calls step() once a frame.
const kebab = p => p.startsWith('--') ? p : p === 'cssFloat' ? 'float' : p === 'cssOffset' ? 'offset' : p.replace(/[A-Z]/g, c => '-' + c.toLowerCase());
const wrong = what => new TypeError('animate: ' + what);

// env: now() (the frame's time, ms), easing(text) -> function or null, note(what), short(property) (a shorthand).
export function animations(env, Target) {
  const of = new WeakMap(); // element (or pseudo-element) -> its animations, oldest first
  const waiting = new Set(); // what step() has to look at: not started yet, or going to end
  let lists = 0;
  const news = []; // events for the end of the frame
  const ease = text => { const f = env.easing(String(text)); if (!f) throw wrong(`'${text}' is not a valid easing`); return f; };

  // The two forms, [{prop: value, offset, easing}, ...] and {prop: [values], offset: [...], easing: [...]}, as frames in order.
  function read(from) {
    let frames = [];
    const add = (f, p, v) => { p = kebab(p); if (v !== undefined && v !== null) f.values.set(p, String(v)); };
    const additive = v => { if (v != null && v !== 'replace' && v !== 'auto') env.note(`animate(): composite '${v}' (replaces the value)`); };
    if (from == null) return frames;
    if (typeof from !== 'object') throw wrong('the keyframes are not an object');
    if (typeof from[Symbol.iterator] === 'function') for (const k of from) {
      if (k != null && typeof k !== 'object') throw wrong('a keyframe is not an object');
      const f = {offset: k?.offset ?? null, easing: k?.easing ?? 'linear', values: new Map()}; additive(k?.composite);
      for (const p in k ?? {}) if (p !== 'offset' && p !== 'easing' && p !== 'composite') add(f, p, k[p]);
      frames.push(f);
    } else {
      const list = v => Array.isArray(v) ? v : v == null ? [] : [v], at = new Map();
      for (const p in from) if (p !== 'offset' && p !== 'easing' && p !== 'composite') list(from[p]).forEach((v, i, l) => {
        const offset = l.length > 1 ? i / (l.length - 1) : 1; if (!at.has(offset)) at.set(offset, {offset, easing: 'linear', values: new Map()}); add(at.get(offset), p, v); });
      frames = [...at.values()].sort((a, b) => a.offset - b.offset); list(from.composite).forEach(additive);
      const o = list(from.offset), e = list(from.easing); frames.forEach((f, i) => { if (i < o.length) f.offset = o[i]; if (e.length) f.easing = e[i % e.length]; });
    }
    let last = 0; for (const f of frames) if (f.offset != null) { f.offset = +f.offset; if (!(f.offset >= 0 && f.offset <= 1)) throw wrong('an offset is not between 0 and 1'); if (f.offset < last) throw wrong('the offsets are not in order'); last = f.offset; }
    // Offsets that are not given lie evenly between their neighbours.
    for (const f of frames) f.computed = f.offset;
    if (frames.length) { frames.at(-1).computed ??= 1; if (frames.length > 1) frames[0].computed ??= 0; }
    for (let i = 0; i < frames.length; i++) if (frames[i].computed == null) { let j = i; while (frames[j].computed == null) j++; const a = frames[i - 1].computed, n = j - i + 1; for (let k = i; k < j; k++) frames[k].computed = a + (frames[j].computed - a) * (k - i + 1) / n; }
    for (const f of frames) ease(f.easing);
    return frames;
  }

  const TIMING = {delay: 0, endDelay: 0, fill: 'auto', iterationStart: 0, iterations: 1, duration: 'auto', direction: 'normal', easing: 'linear'};
  function timing(old, o) {
    const t = {...old}; for (const k in TIMING) if (o?.[k] !== undefined) t[k] = o[k];
    for (const k of ['delay', 'endDelay', 'iterationStart', 'iterations']) t[k] = +t[k];
    if (t.duration !== 'auto') { if (typeof t.duration === 'string') throw wrong(`the duration '${t.duration}' is not a number of milliseconds`); t.duration = +t.duration; if (!(t.duration >= 0)) throw wrong('the duration is not 0 or more'); }
    if (!Number.isFinite(t.delay) || !Number.isFinite(t.endDelay)) throw wrong('a delay is not a number');
    if (!(t.iterations >= 0)) throw wrong('iterations is not 0 or more'); if (!(t.iterationStart >= 0 && t.iterationStart < Infinity)) throw wrong('iterationStart is not 0 or more');
    if (!['none', 'forwards', 'backwards', 'both', 'auto'].includes(t.fill)) throw wrong(`the fill '${t.fill}'`);
    if (!['normal', 'reverse', 'alternate', 'alternate-reverse'].includes(t.direction)) throw wrong(`the direction '${t.direction}'`);
    ease(t.easing); return t;
  }

  class KeyframeEffect {
    constructor(target, frames, options) {
      if (target instanceof KeyframeEffect) { this.target = target.target; this.pseudoElement = target.pseudoElement; this._timing = {...target._timing}; this._frames = target._frames; }
      else { const o = typeof options === 'object' ? options : {duration: options}; this.target = target; this.pseudoElement = o?.pseudoElement ?? null; this._timing = timing(TIMING, o); this._frames = read(frames); if (o?.composite) read([{composite: o.composite}]); }
      this.composite = 'replace'; this._animation = null; this._decls();
    }
    // For ui.js: like the rules of one @keyframes; shorthands first, so that a longhand beside one wins.
    _decls() { this._rule = {scripted: true, frames: this._frames.map(f => ({offset: f.computed, ease: f.easing, decls: [...f.values].map(([prop, value]) => ({prop, value})).sort((a, b) => env.short(b.prop) - env.short(a.prop))}))}; this._props = new Set(this._frames.flatMap(f => [...f.values.keys()])); }
    getKeyframes() { return this._frames.map(f => ({offset: f.offset, computedOffset: f.computed, easing: f.easing, composite: 'auto', ...Object.fromEntries([...f.values].map(([p, v]) => [p.startsWith('--') ? p : p.replace(/-([a-z])/g, (m, c) => c.toUpperCase()), v]))})); }
    setKeyframes(frames) { this._frames = read(frames); this._decls(); }
    getTiming() { return {...this._timing}; }
    updateTiming(o) { this._timing = timing(this._timing, o); this._animation?._changed(); }
    get _active() { const t = this._timing, d = t.duration === 'auto' ? 0 : t.duration; return d === 0 || t.iterations === 0 ? 0 : d * t.iterations; }
    get _end() { const t = this._timing; return Math.max(0, t.delay + this._active + t.endDelay); }
    // The place in the keyframes at a time (null: no effect then) and the number of the round.
    _at(time, rate) {
      const t = this._timing, d = t.duration === 'auto' ? 0 : t.duration, active = this._active, none = {progress: null, round: null}; if (time == null) return none;
      const first = Math.max(0, Math.min(t.delay, this._end)), last = Math.max(0, Math.min(t.delay + active, this._end)), before = time < first || rate < 0 && time === first, after = !before && (time > last || rate >= 0 && time === last);
      if (before && t.fill !== 'backwards' && t.fill !== 'both' || after && t.fill !== 'forwards' && t.fill !== 'both') return none;
      const gone = before ? 0 : Math.max(0, Math.min(active, time - t.delay)), all = (d === 0 ? before ? 0 : t.iterations : gone / d) + t.iterationStart;
      let part = all === Infinity ? t.iterationStart % 1 : all % 1; if (part === 0 && !before && gone === active && t.iterations !== 0) part = 1;
      const round = after && t.iterations === Infinity ? Infinity : part === 1 ? Math.floor(all) - 1 : Math.floor(all);
      const odd = round !== Infinity && round % 2 === 1, back = t.direction === 'reverse' || t.direction === (odd ? 'alternate' : 'alternate-reverse');
      return {progress: ease(t.easing)(back ? 1 - part : part), round};
    }
    getComputedTiming() {
      const t = this._timing, time = this._animation?.currentTime ?? null, {progress, round} = this._at(time, this._animation?.playbackRate ?? 1);
      return {...t, fill: t.fill === 'auto' ? 'none' : t.fill, duration: t.duration === 'auto' ? 0 : t.duration, activeDuration: this._active, endTime: this._end, localTime: time, progress, currentIteration: round};
    }
  }

  // Its time is held (paused, waiting for the first frame, ended) or runs from start with the frame's clock.
  class Animation extends Target {
    constructor(effect = null) {
      super(); this.id = ''; this.onfinish = this.oncancel = this.onremove = null; this.timeline = globalThis.document?.timeline ?? null; this.replaceState = 'active';
      this._effect = null; this._hold = null; this._start = null; this._rate = 1; this._pending = null; this._told = false; this._promise(); this.effect = effect;
    }
    _promise() { this.finished = new Promise((ok, no) => { this._ok = () => ok(this); this._no = no; }); this.finished.catch(() => { }); this._settled = false; }
    get ready() { return Promise.resolve(this); }
    get pending() { return this._pending !== null; }
    get effect() { return this._effect; }
    set effect(e) {
      if (e === this._effect) return; const old = this._effect; if (old) { old._animation = null; this._drop(old); }
      if (e?._animation) e._animation.effect = null; this._effect = e; if (e) e._animation = this; this._changed();
    }
    get _end() { return this._effect?._end ?? 0; }
    _key() { const e = this._effect; return !e?.target ? null : e.pseudoElement ? env.pseudo(e.target, e.pseudoElement) : e.target; }
    _drop(effect = this._effect) { for (const k of effect?.target ? [effect.target, ...env.pseudosOf(effect.target)] : []) { const l = of.get(k), i = l?.indexOf(this) ?? -1; if (i >= 0) l.splice(i, 1); if (l && !l.length && of.delete(k)) lists--; } }
    get currentTime() { return this._hold ?? (this._start === null ? null : (env.now() - this._start) * this._rate); }
    set currentTime(v) {
      if (v == null) { if (this.currentTime !== null) throw wrong('currentTime cannot be set to null'); return; }
      v = +v; if (this._pending === 'pause' || this._pending === null && this._start === null || this._rate === 0) { this._hold = v; if (this._pending === 'pause') this._pending = null; }
      else if (this._pending) this._hold = v; else { this._hold = null; this._start = env.now() - v / this._rate; }
      this._told = false; this._changed(true);
    }
    get startTime() { return this._pending ? null : this._start; }
    set startTime(v) { const t = this.currentTime; this._pending = null; this._start = v == null ? null : +v; this._hold = v == null ? t : null; this._told = false; this._changed(true); }
    get playbackRate() { return this._rate; }
    set playbackRate(v) { v = +v; if (!Number.isFinite(v)) throw wrong('the playbackRate is not a number'); const t = this.currentTime; this._rate = v; if (t !== null) this.currentTime = t; }
    updatePlaybackRate(v) { this.playbackRate = v; }
    get _over() { const t = this.currentTime; return t !== null && (this._rate > 0 && t >= this._end || this._rate < 0 && t <= 0); }
    get playState() { return this.currentTime === null && !this._pending ? 'idle' : this._pending === 'pause' || this._start === null && !this._pending ? 'paused' : this._over ? 'finished' : 'running'; }
    play() {
      const t = this.currentTime;
      if (this._rate >= 0 && (t === null || t < 0 || t >= this._end)) this._hold = 0;
      else if (this._rate < 0 && (t === null || t <= 0 || t > this._end)) { if (this._end === Infinity) throw new DOMException('An animation without an end cannot start from it', 'InvalidStateError'); this._hold = this._end; }
      else if (this._hold === null) { if (!this._pending) return; } // it runs already
      this._pending = 'play'; this._told = false; if (this._settled) this._promise(); this._changed();
    }
    pause() {
      const t = this.currentTime; if (this.playState === 'paused') return;
      if (t === null && this._rate < 0 && this._end === Infinity) throw new DOMException('An animation without an end cannot start from it', 'InvalidStateError');
      this._hold = t ?? (this._rate >= 0 ? 0 : this._end); this._start = null; this._pending = null; if (this._settled) this._promise(); this._changed();
    }
    reverse() { const old = this._rate; this.playbackRate = -old; try { this.play(); } catch (e) { this.playbackRate = old; throw e; } }
    finish() {
      if (this._rate === 0 || this._rate > 0 && this._end === Infinity) throw new DOMException('An animation without an end cannot be finished', 'InvalidStateError');
      const to = this._rate > 0 ? this._end : 0; this._pending = null; this._hold = to; this._start = env.now() - to / this._rate; this._changed(); this._ended();
    }
    cancel() {
      if (this.playState !== 'idle') { if (!this._settled) this._no(new DOMException('The user aborted a request.', 'AbortError')); this._promise(); news.push([this, 'cancel', null]); }
      this._hold = this._start = this._pending = null; this._told = false; waiting.delete(this); this._drop();
    }
    persist() { this.replaceState = 'persisted'; this._changed(); }
    commitStyles() { const e = this._effect; if (e?.target) env.commit(e.target, e._props); }
    // Kept with its element while it has, or will have, an effect.
    _changed(moved = false) {
      const k = this._key(); if (this.playState === 'idle') return;
      if (this._start !== null && !this._pending && (moved || this._hold !== null) && !this._over && this._rate !== 0) { if (this._hold !== null) this._start = env.now() - this._hold / this._rate; this._hold = null; this._told = false; if (this._settled) this._promise(); }
      if (k && this.replaceState !== 'removed') { let l = of.get(k); if (!l) { of.set(k, l = []); lists++; } if (!l.includes(this)) { l.push(this); l.sort((a, b) => a._n - b._n); } }
      if (this._settled && this._over) this._told = true;
      if (this._pending || this._start !== null) waiting.add(this);
    }
    _ended() {
      if (this._told) return; this._told = true; this._settled = true; waiting.delete(this); this._ok(); news.push([this, 'finish', this.currentTime]);
      const k = this._key(), l = k && of.get(k), t = this._effect?._timing; if (!l) return;
      if (this._effect._at(this.currentTime, this._rate).progress === null && !(t.endDelay < 0)) { this._drop(); return; }
      // Ended ones that later ended ones cover entirely are dropped, as browsers do: else fill: 'forwards' would pile up.
      const seen = new Set(); for (const a of [...l].reverse()) { if (a.playState !== 'finished') continue; if (a.replaceState === 'active' && a._effect._props.size && [...a._effect._props].every(p => seen.has(p))) { a.replaceState = 'removed'; a._drop(); news.push([a, 'remove', a.currentTime]); } else for (const p of a._effect._props) seen.add(p); }
    }
  }
  let count = 0; const init = Animation.prototype._promise; Animation.prototype._promise = function () { this._n ??= count++; init.call(this); };

  function step() {
    const now = env.now();
    for (const a of waiting) {
      if (a._start === null && !a._pending) { waiting.delete(a); continue; } // paused
      if (a._pending) { a._pending = null; a._start = a._rate === 0 ? now : now - (a._hold ?? 0) / a._rate; if (a._rate !== 0) a._hold = null; }
      if (a._over) { a._hold = a._rate > 0 ? a._end : 0; a._ended(); } else if (a._end === Infinity || a._rate === 0) waiting.delete(a); // nothing to wait for
    }
  }
  return {
    KeyframeEffect, Animation, step, news, any: () => lists > 0,
    on: k => of.get(k),
    animate(el, frames, options) { const a = new Animation(new KeyframeEffect(el, frames, options)); if (typeof options === 'object' && options?.id) a.id = String(options.id); a.play(); return a; },
    // What there is to see of an element's animations now: [{rule, part}], the strongest last.
    parts(k) { const l = of.get(k), out = []; if (l) for (const a of l) { const p = a._effect._at(a.currentTime, a._rate).progress; if (p !== null) out.push({rule: a._effect._rule, part: p}); } return out; },
    listed: k => (of.get(k) ?? []).filter(a => a.playState !== 'finished' || a._effect._at(a.currentTime, a._rate).progress !== null),
  };
}
