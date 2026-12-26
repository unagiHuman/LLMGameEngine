// A cutscene: camera shots, movements, animation, lines of text, voices and sounds in the order of time. It can be skipped, paused and looked at from any moment.
//
//   import {Cutscene} from '../js/engine/cutscene.js';
//   const intro = new Cutscene(camera, {bars: .1, hide: ['#hud']});
//   intro.shot({from: [0, 6, 14], to: [0, 2, 6], look: gate, duration: 4})
//        .to(gate.position, {y: 4, duration: 2, ease: 'power2.inOut'}, '<1')        // as in GSAP: 1 s after the shot began
//        .act(elderMixer, wave, {fade: .3})
//        .say('長老', 'よく来たな。', {voice}, '<')
//        .back({duration: 1});                                                      // to the game's own view
//   await intro.play();                                                             // {skipped}
//   each frame, after the game's camera and mixers: intro.update(seconds);
//
// What a moment looks like depends on its time alone: the frame rate, and skipping, make no difference to what is left at the end.
// Plain JavaScript: the same steps and results in a browser. Docs: spec/js-cutscene-v1.md.
import {AnimationClip, AnimationMixer, CatmullRomCurve3, Color, Euler, Matrix4, Quaternion, Vector3} from 'three';

const fail = (code, text) => { throw Object.assign(Error(`${code}: ${text}`), {code}); };
const clamp = v => v < 0 ? 0 : v > 1 ? 1 : v, smooth = k => k * k * (3 - 2 * k), EPS = 1e-9, LONGEST = .5, finite = (v, what) => typeof v === 'number' && Number.isFinite(v) ? v : fail('CUTSCENE_NUMBER', `${what} is ${v}, not a number`);

// ---------------------------------------------------------------- how a movement begins and ends: the names of GSAP
const outOf = {
  power1: k => 1 - (1 - k) ** 2, power2: k => 1 - (1 - k) ** 3, power3: k => 1 - (1 - k) ** 4, power4: k => 1 - (1 - k) ** 5, sine: k => Math.sin(k * Math.PI / 2), expo: k => k >= 1 ? 1 : 1 - 2 ** (-10 * k),
  circ: k => Math.sqrt(1 - (1 - k) ** 2), back: k => 1 + 2.70158 * (k - 1) ** 3 + 1.70158 * (k - 1) ** 2, elastic: k => k <= 0 ? 0 : k >= 1 ? 1 : 2 ** (-10 * k) * Math.sin((k - .075) * 2 * Math.PI / .3) + 1,
  bounce: k => k < 1 / 2.75 ? 7.5625 * k * k : k < 2 / 2.75 ? 7.5625 * (k - 1.5 / 2.75) ** 2 + .75 : k < 2.5 / 2.75 ? 7.5625 * (k - 2.25 / 2.75) ** 2 + .9375 : 7.5625 * (k - 2.625 / 2.75) ** 2 + .984375,
};
function easeOf(ease) {
  if (typeof ease === 'function') return ease; if (ease === 'none' || ease === 'linear') return k => k;
  const [, name, way = 'out'] = /^(\w+?)(?:\.(in|out|inOut))?$/.exec(ease) ?? [], out = Object.hasOwn(outOf, name) ? outOf[name] : fail('CUTSCENE_EASE', `'${ease}' is not known. There are none, ${Object.keys(outOf).join(', ')} with .in, .out or .inOut, or a function from 0..1 to 0..1`);
  return way === 'out' ? out : way === 'in' ? k => 1 - out(1 - k) : k => k < .5 ? (1 - out(1 - 2 * k)) / 2 : (1 + out(2 * k - 1)) / 2;
}

// ---------------------------------------------------------------- settings and places
/** The settings with their defaults. A name that is not among them is a mistake. */
function settings(given, defaults, what) {
  for (const k in given) if (!Object.hasOwn(defaults, k)) fail('CUTSCENE_SETTING', `${what} has no '${k}'. It has ${Object.keys(defaults).join(', ')}`);
  const s = {...defaults, ...given}; if (s.duration !== undefined && !(finite(s.duration, `${what}: duration`) >= 0)) fail('CUTSCENE_NUMBER', `${what}: duration is ${s.duration}`); return s;
}
const isPoint = p => Array.isArray(p) ? p.length === 3 && p.every(Number.isFinite) : !!p && Number.isFinite(p.x) && Number.isFinite(p.y) && Number.isFinite(p.z);
const checkPlace = (p, what) => p === undefined || typeof p === 'function' || p?.isObject3D || isPoint(p) ? p : fail('CUTSCENE_PLACE', `${what} needs [x, y, z], a Vector3, an Object3D or a function that returns one`);
const _m = new Matrix4(), _p = new Vector3(), _q = new Quaternion(), _s = new Vector3(), _one = new Vector3(1, 1, 1);
/** Where a place is now, in the world. Numbers are seen from `on` when there is one (its place and direction, not its size). */
function placeOf(place, on, out) {
  if (typeof place === 'function') place = place();
  if (place?.isObject3D) { place.updateWorldMatrix(true, false); return out.setFromMatrixPosition(place.matrixWorld); }
  if (Array.isArray(place)) out.fromArray(place); else if (isPoint(place)) out.set(place.x, place.y, place.z); else fail('CUTSCENE_PLACE', 'a function of a shot did not return a place');
  if (on) { on.updateWorldMatrix(true, false); on.matrixWorld.decompose(_p, _q, _s); out.applyMatrix4(_m.compose(_p, _q, _one)); }
  return out;
}
const pointOf = p => Array.isArray(p) ? new Vector3().fromArray(p) : new Vector3(p.x, p.y, p.z);

// ---------------------------------------------------------------- values that change
const PARTS = {Vector2: 'xy', Vector3: 'xyz', Vector4: 'xyzw', Euler: 'xyz', Color: 'rgb'};
const kindOf = v => typeof v === 'number' ? 'number' : v?.isColor ? 'Color' : v?.isVector2 ? 'Vector2' : v?.isVector3 ? 'Vector3' : v?.isVector4 ? 'Vector4' : v?.isEuler ? 'Euler' : v?.isQuaternion ? 'Quaternion' : null;
/** What `value` asks for as a list of [part, number or '+=1'], or a Quaternion. */
function wanted(kind, value, what) {
  const bad = () => fail('CUTSCENE_VALUE', `${what} is a ${kind}, which cannot go to ${typeof value === 'object' ? JSON.stringify(value) : String(value)}`), good = v => Number.isFinite(v) || typeof v === 'string' && /^[+-]=\d*\.?\d+$/.test(v);
  if (kind === 'number') return good(value) ? value : bad();
  if (kind === 'Quaternion') return value?.isQuaternion ? value.clone() : value?.isEuler ? new Quaternion().setFromEuler(value) : Array.isArray(value) && value.length === 4 && value.every(Number.isFinite) ? new Quaternion().fromArray(value) : bad();
  const parts = [...PARTS[kind]]; if (kind === 'Color' && !Array.isArray(value)) { if (value?.isColor || typeof value === 'number' || typeof value === 'string') value = new Color(value); else return bad(); }
  if (Array.isArray(value)) return value.length === parts.length && value.every(good) ? parts.map((p, i) => [p, value[i]]) : bad();
  if (!value || typeof value !== 'object') return bad(); const list = parts.filter(p => value[p] !== undefined).map(p => [p, value[p]]);
  return list.length && list.every(([, v]) => good(v)) && (kindOf(value) || Object.keys(value).every(k => parts.includes(k))) ? list : bad();
}
const goal = (from, v) => typeof v !== 'string' ? v : v[0] === '+' ? from + Number(v.slice(2)) : from - Number(v.slice(2));

// ---------------------------------------------------------------- the time a line needs to be read
const readingTime = text => { let s = .7; for (const c of text) s += c.codePointAt(0) > 0x2e80 ? 1 / 7 : 1 / 15; return Math.max(1.5, s); };

const isMedia = a => typeof a?.pause === 'function' && 'currentTime' in a;
const lengthOf = a => a.duration > 0 && Number.isFinite(a.duration) ? a.duration : a.buffer ? (a.buffer.duration - (a.offset ?? 0)) / (a.playbackRate || 1) : undefined;

export class Cutscene {
  /**
   * @param camera the game's camera
   * @param options bars: black bars above and below, as a part of the height (.1). hide: elements or selectors that are not seen meanwhile. stay: at the end the last view, the bars and a fade stay until clear().
   *   text: false for no text, or a function that shows a line itself: it gets {who, text, wait}, and null when the line is over.
   */
  constructor(camera, options = {}) {
    if (!camera?.isCamera) fail('CUTSCENE_CAMERA', 'the first argument is the camera'); this.camera = camera; const o = settings(options, {bars: 0, hide: [], stay: false, text: true}, 'a Cutscene');
    this.bars = o.bars === true ? .1 : o.bars || 0; this.stay = o.stay; this.hidden = [].concat(o.hide); this.text = o.text;
    /** Seconds since the beginning; the playing speed; the length. */
    this.time = 0; this.speed = 1; this.duration = 0; this.playing = false; this.paused = false;
    this._items = []; this._labels = new Map(); this._last = {at: 0, end: 0}; this._sorted = null; this._updates = 0; this._promise = null; this._view = null; this._reset();
  }

  // -------------------------------------------------------------- what happens. The last argument says when, as in GSAP: a second, '<' '>' (start, end of the one before), '+=1' after everything so far, a label; '<1', 'door-=.5'
  _when(at) {
    if (at === undefined || at === null) return this.duration; if (typeof at === 'number') return Math.max(0, finite(at, 'a time'));
    const [, mark, , sign, by] = /^([<>])((?:([+-])=?)?(\d*\.?\d+))?$/.exec(at) ?? [], [, name, sign2, by2] = mark ? [] : /^(.*?)(?:([+-])=(\d*\.?\d+))?$/.exec(at);
    const from = mark === '<' ? this._last.at : mark === '>' ? this._last.end : name === '' && by2 ? this.duration : this._labels.get(name) ?? fail('CUTSCENE_LABEL', `'${at}' is not a time, and there is no label '${name}' yet`), n = Number(by ?? by2 ?? 0);
    return Math.max(0, finite((sign ?? sign2) === '-' ? from - n : from + n, `'${at}'`));
  }
  _add(item, at, length, {counts = true} = {}) {
    if (this.playing) fail('CUTSCENE_PLAYING', 'a scene that plays cannot be changed'); if (at !== undefined && at !== null && typeof at !== 'number' && typeof at !== 'string') fail('CUTSCENE_TIME', 'the last argument is a time: 2, \'<\', \'+=1\' or a label');
    item.at = this._when(at); item.end = item.at + length; item.order = this._items.length; this._items.push(item); this._last = item; this._sorted = null; if (counts) this.duration = Math.max(this.duration, item.end); return this;
  }
  /** A name for a moment. */
  label(name, at) { if (!/^[^<>+=\d-][^=]*$/.test(name) || /[+-]$/.test(name)) fail('CUTSCENE_LABEL', `'${name}' cannot be a label`); this._labels.set(name, this._when(at)); return this; }
  /** Nothing new for some seconds. */
  wait(seconds) { this.duration += finite(seconds, 'wait'); return this; }

  /** Changes values: `to(door.position, {y: 3, duration: 1, ease: 'power2.inOut'}, at)`. The target is an object or a list; a value may be a number, '+=1', or for vectors, rotations and colours an array, one of the same kind, or {y: 3}. */
  to(target, values, at) { return this._change(target, null, values, at); }
  /** The same with the values it begins with. */
  fromTo(target, from, values, at) { return this._change(target, from, values, at); }
  /** Sets values at once, of any kind: `set(ghost, {visible: true})`. */
  set(target, values, at) { return this._change(target, null, {...values, duration: 0}, at, true); }
  _change(target, from, {duration = .5, ease = 'power1.out', ...values}, at, any = false) {
    settings({duration}, {duration}, 'to()'); const list = []; ease = easeOf(ease);
    for (const t of Array.isArray(target) ? target : [target]) {
      if (!t || typeof t !== 'object') fail('CUTSCENE_TARGET', `the first argument is the object to change, not ${t}`); if (t === this.camera || t === this.camera.position || t === this.camera.quaternion || t === this.camera.rotation) fail('CUTSCENE_CAMERA', 'the camera is moved with shot()');
      const change = (o, key, value, first) => {
        const what = `'${key}'`; if (!(key in o)) fail('CUTSCENE_VALUE', `there is no ${what} in ${o.type ?? o.constructor?.name ?? 'the target'}${key.startsWith('on') ? '; a function is run with call()' : ''}`); const kind = kindOf(o[key]);
        if (!kind && !any) { if (o[key] && typeof o[key] === 'object' && value && Object.getPrototypeOf(value) === Object.prototype) { for (const k in value) change(o[key], k, value[k], first?.[k]); return; } fail('CUTSCENE_VALUE', `${what} is not a number, a vector or a colour: use set()`); }
        const like = kind && (kind === 'number' ? Number.isFinite(value) || typeof value === 'string' : value !== null && typeof value === 'object' || kind === 'Color');
        list.push(kind && (like || !any) ? {o, key, kind, value: wanted(kind, value, what), first: first === undefined ? null : wanted(kind, first, what)} : {o, key, kind: null, value});
      };
      for (const key in values) change(t, key, values[key], from?.[key]);
    }
    return this._add({kind: 'to', list, ease}, at, duration);
  }
  /** Moves an Object3D from where it is through the points, looking (+z) where it goes. */
  along(object, points, options = {}, at) {
    if (!object?.isObject3D) fail('CUTSCENE_TARGET', 'along() needs an Object3D'); if (!Array.isArray(points) || !points.length || !points.every(isPoint)) fail('CUTSCENE_PLACE', 'along() needs a list of points'); const o = settings(options, {duration: 2, ease: 'none', turn: true}, 'along()');
    return this._add({kind: 'along', object, points: points.map(pointOf), ease: easeOf(o.ease), turn: o.turn}, at, o.duration);
  }
  /**
   * What the camera sees from here on. from, to: places (path: more than two). look, lookTo: places. fov, fovTo: degrees. roll: radians. shake: metres. blend: seconds from the view before, instead of a cut.
   * on: an Object3D the numbers are seen from; the shot goes with it. What is left out stays as it was.
   */
  shot(options = {}, at) {
    const o = settings(options, {duration: 3, from: undefined, to: undefined, path: undefined, look: undefined, lookTo: undefined, fov: undefined, fovTo: undefined, roll: 0, shake: 0, blend: 0, on: null, ease: 'sine.inOut'}, 'a shot');
    for (const k of ['from', 'to', 'look', 'lookTo']) checkPlace(o[k], `a shot's ${k}`); if (o.lookTo !== undefined && o.look === undefined) fail('CUTSCENE_SETTING', 'lookTo needs look'); if (o.on && !o.on.isObject3D) fail('CUTSCENE_PLACE', "a shot's on needs an Object3D");
    if (o.path && (o.from !== undefined || o.to !== undefined)) fail('CUTSCENE_SETTING', 'a shot has either path or from and to'); if (o.path && !(Array.isArray(o.path) && o.path.length > 1 && o.path.every(isPoint))) fail('CUTSCENE_PLACE', "a shot's path needs two or more points");
    if ((o.fov !== undefined || o.fovTo !== undefined) && !this.camera.isPerspectiveCamera) fail('CUTSCENE_SETTING', 'only a PerspectiveCamera has fov'); for (const k of ['fov', 'fovTo', 'roll', 'shake', 'blend']) if (o[k] !== undefined) finite(o[k], `a shot's ${k}`);
    return this._add({kind: 'shot', ...o, curve: o.path ? new CatmullRomCurve3(o.path.map(pointOf), false, 'centripetal') : null, ease: easeOf(o.ease)}, at, o.duration);
  }
  /** Back to the game's own view, which may move meanwhile. */
  back(options = {}, at) { const o = settings(options, {duration: 1}, 'back()'); return this._add({kind: 'shot', game: true, blend: o.duration}, at, o.duration); }

  /**
   * Plays a clip on a mixer (or on an Object3D that has none) over what the game plays there, and goes back to that.
   * fade: seconds in and out. duration: of the whole; longer than the clip needs loop. from: seconds into the clip. hold: the last pose stays until the scene is over.
   */
  act(mixer, clip, options = {}, at) {
    if (mixer?.isObject3D) { const root = mixer; this._mixers ??= new Map(); if (!this._mixers.has(root)) this._mixers.set(root, new AnimationMixer(root)); mixer = this._mixers.get(root); }
    if (typeof mixer?.clipAction !== 'function') fail('CUTSCENE_TARGET', 'act() needs an AnimationMixer or an Object3D'); if (typeof clip === 'string') clip = AnimationClip.findByName(mixer.getRoot(), clip) ?? clip; if (!Array.isArray(clip?.tracks)) fail('CUTSCENE_CLIP', `act() needs an AnimationClip, not ${clip}`);
    const o = settings(options, {duration: undefined, loop: false, speed: 1, fade: .25, from: 0, hold: false, weight: 1}, 'act()'), length = o.duration ?? Math.max(0, (clip.duration - o.from) / o.speed);
    return this._add({kind: 'act', mixer, clip, loop: o.loop, speed: o.speed, fade: Math.min(o.fade, length / 2), from: o.from, hold: o.hold, weight: o.weight, action: null}, at, length);
  }
  /** A line of text: `say('who', 'text', {voice, duration, wait}, at)` or `say('text', {…}, at)`. It stays as long as the voice, or as it takes to read. wait: the scene waits there for next(). */
  say(who, text, options, at) {
    if (typeof text !== 'string' || options === undefined && /^([<>]|[+-]=)[\d.+=-]*$/.test(text)) [who, text, options, at] = ['', who, text, options]; if (typeof options === 'string' || typeof options === 'number') [options, at] = [{}, options]; if (typeof text !== 'string') fail('CUTSCENE_TEXT', 'say() needs a text');
    const o = settings(options ?? {}, {voice: null, duration: undefined, wait: false}, 'say()'); if (o.voice) this._isSound(o.voice); const length = o.duration ?? (o.voice ? lengthOf(o.voice) ?? fail('CUTSCENE_SOUND', `the voice of '${text}' is not loaded yet: load it before, or give a duration`) : readingTime(text));
    this._add({kind: 'say', who: who ?? '', text, wait: o.wait}, at, length); if (o.voice) { const line = this._last; this._add({kind: 'sound', sound: o.voice, volume: null, fade: 0, whole: true, line}, line.at, length, {counts: false}); this._last = line; } return this;
  }
  _isSound(sound) { if (!(typeof sound?.setVolume === 'function' && typeof sound.play === 'function') && !isMedia(sound)) fail('CUTSCENE_SOUND', 'a sound is a THREE.Audio, a PositionalAudio, or an <audio> or <video> element'); }
  /** A sound or a piece of music. It does not make the scene longer: at the end it fades out. */
  sound(sound, options = {}, at) {
    this._isSound(sound); const o = settings(options, {duration: undefined, volume: null, fade: .5}, 'sound()'), length = o.duration ?? (sound.loop ? Infinity : lengthOf(sound) ?? Infinity); return this._add({kind: 'sound', sound, volume: o.volume, fade: o.fade, whole: o.duration === undefined}, at, length, {counts: false});
  }
  /** Runs a function. When the scene is skipped it runs too, with {skipped: true}. */
  call(run, at, more) { if (typeof run !== 'function') fail('CUTSCENE_CALL', 'call() needs a function'); let params = null; if (at === null || Array.isArray(at)) [params, at] = [at, more]; return this._add({kind: 'call', run, params}, at, 0); }
  /** The picture goes to a colour, and comes back from it. */
  fadeOut(options = {}, at) { return this._fade(1, options, at); }
  fadeIn(options = {}, at) { return this._fade(0, options, at); }
  _fade(to, options, at) { if (typeof options === 'number') options = {duration: options}; const o = settings(options, {duration: 1, color: undefined}, to ? 'fadeOut()' : 'fadeIn()'); return this._add({kind: 'fade', to, color: o.color}, at, o.duration); }

  // -------------------------------------------------------------- playing
  /** From the beginning. The promise is kept when the scene is over: {skipped}. */
  play() {
    if (this.playing) { this.resume(); return this._promise; } this._begin(); this.paused = false; const from = this._updates;
    setTimeout(() => { if (this.playing && !this.paused && this._updates === from) console.error('CUTSCENE_UPDATE: the scene plays, but update(seconds) is not called each frame'); }, 2000); return this._promise;
  }
  _begin() {
    this.clear(); this._reset(); this.playing = true; this._skipped = false; this._seen = null; this._sorted ??= [...this._items].sort((a, b) => a.at - b.at || a.order - b.order); this._promise = new Promise(done => { this._done = done; });
    for (const i of this._items) if (i.kind === 'sound' && !isMedia(i.sound) && !i.sound.buffer && i.sound.hasPlaybackControl !== false) console.error('CUTSCENE_SOUND: a sound of the scene is not loaded and will not be heard');
    this._view = this._read({}); this._written = null; this._elements = this.hidden.flatMap(h => typeof h === 'string' ? [...document.querySelectorAll(h)] : [h]).map(e => [e, e.style.visibility]); for (const [e] of this._elements) e.style.visibility = 'hidden';
  }
  _reset() { this.time = 0; this._next = 0; this._clock = 0; this._running = []; this._undo = []; this._shots = []; this._acts = []; this._sounds = new Set(); this._lines = []; this._passed = new Set(); this._black = {value: 0, from: 0, item: null, color: '#000'}; }
  /** Each frame, after the game's own camera and mixers, before the picture is drawn. */
  update(seconds) {
    this._updates++; if (!this.playing) return this; finite(seconds, 'update()'); const now = performance.now(), late = now - (this._seen ?? now) > 1000; this._seen = now; this._look();
    if (!this.paused) { const dt = Math.min(Math.max(seconds, 0), LONGEST) * this.speed; this._clock += dt; this._advance(this.time + dt); if (late) this._reseat(); }
    if (!this.playing) return this; if (this.time >= this.duration - EPS && !this.paused && !this._held()) this._finish(); else this._show(); return this;
  }
  pause() { if (this.playing && !this.paused) { this.paused = true; for (const s of this._sounds) this._silence(s, true); } return this; }
  resume() { if (this.playing && this.paused) { this.paused = false; this._reseat(); } return this; }
  /** To the end at once. Everything that would have happened has happened then. */
  skip() { if (this.playing) { this._skipped = true; if (!this._busy) { this._look(); this._advance(this.duration); if (this.playing) this._finish(); } } return this; }
  /** Ends the line that is shown and goes on behind it. False when there is none. */
  next() { const line = this._line(); if (!this.playing || !line || this._busy) return false; this._look(); for (const s of this._sounds) if (s.line === line) this._silence(s, false); this._advance(line.end, true); this._passed.add(line); this._reseat(false); return true; }
  /** Shows the scene as it is at a time; while it is being made. Functions run (again) on the way. */
  seek(time) {
    if (typeof time === 'string') time = this._when(time); finite(time, 'seek()'); if (this._busy) fail('CUTSCENE_PLAYING', 'a function of the scene cannot seek'); if (!this.playing) { this._begin(); this.paused = true; } this._look(); for (const s of this._sounds) this._silence(s, time >= this.time - EPS);
    if (time < this.time - EPS) { for (const u of this._undo.reverse()) u(); this._letGo(); const {_view: v} = this; this._reset(); this._view = v; } time = Math.min(Math.max(time, 0), this.duration); this._clock += time - this.time; this._advance(time, true); for (const s of this._sounds) s.began = null;
    if (this.playing) { this._reseat(); this._show(); } return this;
  }

  _held() { return !this._skipped && this._lines.find(l => l.wait && !this._passed.has(l) && this.time >= l.end - EPS); }
  _line() { return this._lines.findLast(l => !this._passed.has(l) && (l.wait || this.time < l.end - EPS)); }
  /** Goes to a time, event by event, so that each finds the others exactly where they are at its moment. */
  _advance(to, over = false) {
    this._busy = true; try {
      for (;;) {
        if (this._skipped) to = this.duration; const hold = this._skipped || over ? null : this._lines.filter(l => l.wait && !this._passed.has(l)).reduce((a, l) => Math.min(a, l.end), Infinity), until = Math.min(to, this.duration, hold ?? Infinity), item = this._sorted[this._next];
        if (!item || item.at > until + EPS || hold !== null && item.at > hold - EPS) { this._move(Math.max(this.time, until)); break; }
        this._move(Math.max(this.time, item.at)); this._next++; this._start(item, over || this._skipped); if (this.paused && !this._skipped && !over || !this.playing) break;
      }
    } finally { this._busy = false; }
    if (over) for (const l of this._lines) if (l.wait && this.time >= l.end - EPS) this._passed.add(l);
  }
  _move(t) {
    for (;;) { // also stops where a movement ends: from there on another one of the same value has it for itself
      const now = this._running.reduce((a, i) => Math.min(a, i.end), t); this.time = now; for (const i of this._running) { const k = clamp((now - i.at) / (i.end - i.at)); i.set(i.end <= now + EPS ? 1 : k); }
      if (this._running.some(i => i.end <= now + EPS)) this._running = this._running.filter(i => i.end > now + EPS); if (now >= t) break;
    }
    for (const s of this._sounds) if (!s.whole && t >= s.end - EPS) this._silence(s, false);
  }
  _start(item, quick) {
    if (item.kind === 'call') { if (item.params) item.run(...item.params); else item.run({skipped: quick}); }
    else if (item.kind === 'to') { const sets = item.list.map(c => this._changer(c)); this._run(item, k => { const e = k === 1 ? 1 : item.ease(k); for (const s of sets) s(e); }); }
    else if (item.kind === 'along') this._run(item, this._walker(item));
    else if (item.kind === 'shot') { const before = this._pose(this._shots.length - 1, {}); this._shots.push({item, before}); }
    else if (item.kind === 'act') { item.action ??= item.mixer.clipAction(item.clip.clone()); this._acts.push({item, began: null}); }
    else if (item.kind === 'say') this._lines.push(item);
    else if (item.kind === 'fade') { const b = this._black, from = b.value; if (item.color !== undefined) b.color = item.color; this._run(item, k => { b.value = from + (item.to - from) * k; }); }
    else if (item.kind === 'sound' && !this._skipped && item.end > item.at) { item.began = null; this._sounds.add(item); if (!quick && !this.paused) { item.began = this._clock; this._sing(item, 0); } }
  }
  _run(item, set) { const r = {at: item.at, end: item.end, set}; set(item.end - item.at > EPS ? 0 : 1); if (item.end - item.at > EPS) this._running.push(r); }
  _changer({o, key, kind, value, first}) {
    const now = o[key]; if (kind === null) { this._undo.push(() => { o[key] = now; }); return () => { o[key] = value; }; }
    if (kind === 'number') { this._undo.push(() => { o[key] = now; }); const a = first === null ? now : goal(now, first), b = goal(a, value); return k => { o[key] = k === 1 ? b : a + (b - a) * k; }; }
    const was = now.clone(); this._undo.push(() => { o[key].copy(was); }); if (kind === 'Quaternion') { const a = first ?? was; return k => { if (k === 1) o[key].copy(value); else o[key].slerpQuaternions(a, value, k); }; }
    const parts = value.map(([p, v]) => { const f = first?.find(x => x[0] === p), a = f ? goal(was[p], f[1]) : was[p]; return [p, a, goal(a, v)]; }), fixed = first?.filter(([p]) => !parts.some(x => x[0] === p)) ?? [];
    return k => { const v = o[key]; for (const [p, b] of fixed) v[p] = goal(was[p], b); for (const [p, a, b] of parts) v[p] = k === 1 ? b : a + (b - a) * k; };
  }
  _walker({object, points, ease, turn, at, end}) {
    const place = object.position.clone(), way = object.quaternion.clone(), list = [place.clone(), ...points]; this._undo.push(() => { object.position.copy(place); object.quaternion.copy(way); }); while (list.length > 1 && list[0].distanceToSquared(list[1]) < 1e-8) list.splice(1, 1);
    if (list.length === 1) return () => { }; const curve = new CatmullRomCurve3(list, false, 'centripetal'), d = new Vector3(), up = new Vector3(0, 1, 0), q = new Quaternion(), last = list.at(-1), turning = Math.min(.3, end - at) / (end - at || 1);
    return k => { const e = clamp(k === 1 ? 1 : ease(k)); if (e === 1) object.position.copy(last); else curve.getPointAt(e, object.position); if (!turn) return; curve.getTangentAt(e, d); if (d.x * d.x + d.z * d.z > 1e-8) { q.setFromAxisAngle(up, Math.atan2(d.x, d.z)); object.quaternion.slerpQuaternions(way, q, smooth(clamp(k / turning))); } };
  }

  // -------------------------------------------------------------- the camera
  _read(v) { const c = this.camera; v.position = c.position.clone(); v.quaternion = c.quaternion.clone(); v.fov = c.fov; return v; }
  /** The view the game wants: what is in the camera, but for what this scene wrote there. A game may set only the place each frame. */
  _look() { const c = this.camera, w = this._written, v = this._view; if (!w) { this._view = this._read({}); return; } if (!c.position.equals(w.position)) v.position = c.position.clone(); if (!c.quaternion.equals(w.quaternion)) v.quaternion = c.quaternion.clone(); if (c.fov !== w.fov) v.fov = c.fov; }
  _game() { const v = this._view, c = this.camera, p = v.position.clone(), q = v.quaternion.clone(); if (c.parent) { c.parent.updateWorldMatrix(true, false); c.parent.matrixWorld.decompose(_p, _q, _s); p.applyMatrix4(c.parent.matrixWorld); q.premultiply(_q); } return {position: p, quaternion: q, fov: v.fov}; }
  /** The view of the shot n now, in the world. */
  _pose(n) {
    if (n < 0) return this._game(); const {item: s, before} = this._shots[n], k = s.end - s.at > EPS ? clamp((this.time - s.at) / (s.end - s.at)) : 1, e = s.game ? 0 : k === 1 ? 1 : s.ease(k); let v;
    if (s.game) v = this._game(); else {
      v = {position: new Vector3(), quaternion: before.quaternion.clone(), fov: s.fov ?? before.fov}; if (s.fovTo !== undefined) v.fov += (s.fovTo - v.fov) * e;
      if (s.curve) { s.curve.getPointAt(clamp(e), v.position); placeOf(v.position.clone(), s.on, v.position); } else { if (s.from === undefined) v.position.copy(before.position); else placeOf(s.from, s.on, v.position); if (s.to !== undefined) v.position.lerp(placeOf(s.to, s.on, new Vector3()), e); }
      if (s.look !== undefined) { const at = placeOf(s.look, s.on, new Vector3()); if (s.lookTo !== undefined) at.lerp(placeOf(s.lookTo, s.on, new Vector3()), e); if (at.distanceToSquared(v.position) > 1e-12) v.quaternion.setFromRotationMatrix(_m.lookAt(v.position, at, this.camera.up)); }
      if (s.roll) v.quaternion.multiply(_q.setFromAxisAngle(_s.set(0, 0, 1), s.roll));
      if (s.shake) { const t = this._clock * 2 * Math.PI; v.position.add(_p.set(Math.sin(t * 7.1) + Math.sin(t * 11.3 + 1), Math.sin(t * 8.7 + 2) + Math.sin(t * 13.9), 0).multiplyScalar(s.shake / 2).applyQuaternion(v.quaternion)); }
    }
    const w = s.blend > EPS ? clamp((this.time - s.at) / s.blend) : 1; if (w >= 1) return v; const a = this._pose(n - 1), b = smooth(w); return {position: a.position.lerp(v.position, b), quaternion: a.quaternion.slerp(v.quaternion, b), fov: a.fov + (v.fov - a.fov) * b};
  }
  _write(v, local) {
    const c = this.camera; if (!local && c.parent) { c.parent.updateWorldMatrix(true, false); c.parent.matrixWorld.decompose(_p, _q, _s); v.position.applyMatrix4(_m.copy(c.parent.matrixWorld).invert()); v.quaternion.premultiply(_q.invert()); }
    c.position.copy(v.position); c.quaternion.copy(v.quaternion); if (c.isPerspectiveCamera && c.fov !== v.fov) { c.fov = v.fov; c.updateProjectionMatrix(); } this._written = this._read({});
  }

  // -------------------------------------------------------------- what is seen now
  _show() {
    if (this._shots.length) { const n = this._shots.length - 1, s = this._shots[n].item; if (s.game && this.time >= s.end - EPS) this._write({...this._view, position: this._view.position.clone(), quaternion: this._view.quaternion.clone()}, true); else this._write(this._pose(n)); }
    else if (this._written) this._write({...this._view}, true); // looked at again from before the first shot
    this._pretend(); this._paint();
  }
  /** The clips of the scene over those of the game: the game's actions are only made lighter while the mixer works, and have their own weights again after it. */
  _pretend() {
    const mixers = new Map(); for (const a of this._acts) { const l = mixers.get(a.item.mixer); if (l) l.push(a); else mixers.set(a.item.mixer, [a]); }
    for (const [mixer, acts] of mixers) {
      let rest = 1; const weights = []; for (let n = acts.length - 1; n >= 0; n--) {
        const {item: i} = acts[n], next = acts[n + 1]?.item, t = this.time, covered = next && next.at <= i.end + EPS, began = acts[n].began ??= this._clock - (t - i.at);
        const out = i.hold || t < i.end - i.fade ? 1 : covered ? Number(t < Math.max(i.end, next.at + next.fade)) : t >= i.end - EPS ? 0 : (i.end - t) / i.fade, w = i.weight * smooth(clamp(out)) * (i.fade > EPS ? smooth(clamp((t - i.at) / i.fade)) : 1), a = i.action, length = i.clip.duration;
        let at = i.from + (i.loop ? this._clock - began : Math.min(t, i.end) - i.at) * i.speed; at = i.loop && length > 0 ? (at % length + length) % length : Math.min(Math.max(at, 0), length); a.play(); a.enabled = true; a.paused = false; a.timeScale = 0; a.time = at; weights.push([a, w * rest]); rest *= 1 - w;
      }
      const own = new Set(weights.map(x => x[0])), game = (mixer._actions ?? []).slice(0, mixer._nActiveActions).filter(a => !own.has(a)).map(a => [a, a.weight]); for (const [a, w] of weights) a.weight = w; for (const [a, w] of game) a.weight = w * rest;
      mixer.update(0); for (const [a, w] of game) a.weight = w; for (const [a] of weights) a.weight = 0;
    }
  }
  _paint() {
    if (typeof document === 'undefined') return; const line = this._line(), shown = this._shown; const el = (css, parent) => { const e = document.createElement('div'); e.style.cssText = css; parent.append(e); return e; };
    if (line !== shown) { this._shown = line; if (typeof this.text === 'function') this.text(line ? {who: line.who, text: line.text, wait: line.wait} : null); }
    const words = this.text === true && line, black = this._black.value, k = this.bars * smooth(clamp(Math.min(this.time, this.stay ? Infinity : this.duration - this.time) / .5)); if (!this._root) { if (!words && !black && !k) return; const r = this._root = el('position:fixed;left:0;top:0;right:0;bottom:0;pointer-events:none;z-index:1000;overflow:hidden', document.body); r.className = 'cutscene'; const bar = 'position:absolute;left:0;right:0;background:#000;height:0;';
      this._parts = {top: el(bar + 'top:0', r), bottom: el(bar + 'bottom:0', r), black: el('position:absolute;left:0;top:0;right:0;bottom:0;opacity:0', r), text: el('position:absolute;left:10%;right:10%;bottom:12%;text-align:center;color:#fff;font-size:24px;line-height:1.5;white-space:pre-line;text-shadow:0 1px 3px #000,0 0 8px #000', r)}; this._parts.text.className = 'cutscene-text'; this._drawn = {}; }
    const p = this._parts, d = this._drawn, put = (key, value, set) => { if (d[key] !== value) { d[key] = value; set(value); } }; put('bars', (k * 100).toFixed(2) + '%', v => { p.top.style.height = p.bottom.style.height = v; }); put('black', black.toFixed(3), v => { p.black.style.opacity = v; }); put('color', this._black.color, v => { p.black.style.background = v; });
    put('line', words || null, l => { p.text.replaceChildren(); if (l) { if (l.who) { const w = el('font-size:75%;opacity:.8', p.text); w.className = 'cutscene-who'; w.textContent = l.who; } const t = el('', p.text); t.textContent = l.text; } });
  }

  // -------------------------------------------------------------- sounds
  _sing(s, into) {
    const a = s.sound; s.on = true; if (s.was === undefined) { const f = s.fading; s.fading = null; if (f && a.context.currentTime < f[0]) { a.gain.gain.cancelScheduledValues(a.context.currentTime); a.setVolume(f[1]); s.was = f[1]; } else s.was = a.getVolume ? a.getVolume() : a.volume; } if (s.volume !== null) { if (a.setVolume) a.setVolume(s.volume); else a.volume = s.volume; } if (isMedia(a)) { if (!a.loop && into >= a.duration) return; a.currentTime = a.loop && a.duration > 0 ? into % a.duration : into; Promise.resolve(a.play()).catch(e => console.error(`CUTSCENE_SOUND: ${e.message}`)); return; }
    if (!a.buffer || a.hasPlaybackControl === false) return; if (a.isPlaying) a.stop(); const o = a.offset; let at = o + into * (a.playbackRate || 1); if (a.loop) at %= a.buffer.duration; if (at >= a.buffer.duration) return; a.offset = at; try { a.play(); } finally { a.offset = o; }
  }
  /** Stops a sound; `keep`: only until it goes on. */
  _silence(s, keep) {
    const a = s.sound, playing = s.on && (isMedia(a) || a.isPlaying); s.on = false; if (isMedia(a)) { if (playing) a.pause(); } if (keep) { if (playing && !isMedia(a)) a.stop(); return; }
    this._sounds.delete(s); if (s.was === undefined) return; const was = s.was, g = a.gain?.gain; s.was = undefined; if (isMedia(a)) { a.volume = was; return; } if (!playing || !g?.linearRampToValueAtTime) { if (playing) a.stop(); a.setVolume(was); return; }
    const now = a.context.currentTime, fade = Math.max(s.fade, .05); g.cancelScheduledValues(now); g.setValueAtTime(g.value, now); g.linearRampToValueAtTime(0, now + fade); a.stop(fade); g.setValueAtTime(was, now + fade + .02); s.fading = [now + fade + .02, was];
  }
  /** Lets sounds play that should: those that wait, or `all` anew from where they should be, after a pause, a seek or a time in the background. */
  _reseat(all = true) {
    if (this.paused) return; for (const s of this._sounds) { if (s.on) { if (!all) continue; this._silence(s, true); } s.began ??= this._clock - (this.time - s.at); this._sing(s, this._clock - s.began); }
  }

  // -------------------------------------------------------------- the end
  _letGo() { const mixers = new Set(); for (const {item: i} of this._acts) if (i.action) { i.action.stop(); i.mixer.uncacheClip(i.action.getClip()); i.action = null; mixers.add(i.mixer); } for (const m of mixers) m.update(0); this._acts = []; }
  _finish() {
    for (const s of this._sounds) this._silence(s, false); this.playing = false; this.paused = false; const holds = this.stay; if (holds) this._show(); else this.clear(); this._shown = null; if (typeof this.text === 'function') this.text(null); else if (this._parts) { this._parts.text.replaceChildren(); this._drawn.line = null; }
    for (const [e, v] of this._elements) e.style.visibility = v; const done = this._done; this._done = null; done({skipped: this._skipped});
  }
  /** After a scene with `stay`: gives the camera and the actors back to the game and takes the bars and the fade away. */
  clear() {
    if (this.playing) fail('CUTSCENE_PLAYING', 'the scene still plays: skip() ends it'); this._letGo(); if (this._shots.length) { this._look(); this._write({...this._view}, true); this._shots = []; } this._written = null;
    this._root?.remove(); this._root = this._parts = null; return this;
  }
}
Cutscene.prototype[Symbol.for('engine.part')] = true; // not a part of a saved game
