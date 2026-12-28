// The clips of a model, joined: standing, walking and running by speed with the feet in step, states that follow the game,
// a blow or a wave over them with the whole body or only a part of it, moments in a clip, clips that travel. Plain three.js.
//   import {Animator} from '../js/engine/animator.js';
//   const anim = new Animator(gltf.scene, gltf.animations, {move: {Idle: 0, Walk: 1.6, Run: 5}});   // the speed each is made for
//   each frame: anim.update(seconds, {speed});
//   anim.play('Punch', {part: 'upper'});   anim.on('Punch', .25, () => hit());
// Underneath is an AnimationMixer (anim.mixer): cutscenes, ragdolls, cloth work on it as on any other.
import {AnimationClip, AnimationMixer, AnimationUtils, Matrix4, Object3D, PropertyBinding, Quaternion, Vector3} from 'three';
import {fileOf, mirror, retarget} from './human.js';

const fail = (code, text) => { const e = new Error(`${code}: ${text}`); e.code = code; throw e; };
const known = (given, defaults, what) => {
  if (given === null || typeof given !== 'object' || Array.isArray(given)) fail('ANIMATOR_SETTING', `${what} needs an object with settings, not ${given}`);
  for (const k in given) if (!(k in defaults)) fail('ANIMATOR_SETTING', `${what} has no '${k}'. It has: ${Object.keys(defaults).join(', ')}`);
  return {...defaults, ...given};
};
const number = (v, what, low = 0) => { if (!Number.isFinite(v) || v < low) fail('ANIMATOR_SETTING', `${what} is a number from ${low}, not ${v}`); return v; };
const smooth = t => t <= 0 ? 0 : t >= 1 ? 1 : t * t * (3 - 2 * t), clamp = (v, a, b) => Math.min(b, Math.max(a, v)), wrap = (v, n) => ((v % n) + n) % n;
const SAMPLES = 48, FINE = SAMPLES * 4, _m = new Matrix4(), _v = new Vector3(), _q = new Quaternion(), _s = new Vector3();
const target = name => { try { return PropertyBinding.parseTrackName(name); } catch { return {nodeName: '', propertyName: ''}; } };

// ---- What a model is made of: which bones are legs, arms, the head. Found from where they are, not from their names. ----
export class Figure {
  constructor(root) {
    root.updateWorldMatrix(true, true); this.root = root; const inverse = new Matrix4().copy(root.matrixWorld).invert();
    this.bones = []; root.traverse(o => { if (o.isBone) this.bones.push(o); });
    this.at = new Map(this.bones.map(b => [b, new Vector3().setFromMatrixPosition(_m.multiplyMatrices(inverse, b.matrixWorld))]));
    let low = Infinity, high = -Infinity; for (const p of this.at.values()) { low = Math.min(low, p.y); high = Math.max(high, p.y); }
    this.height = this.bones.length ? high - low : 0; const leaf = b => !b.children.some(c => c.isBone);
    this.feet = this.height > 0 ? this.bones.filter(b => leaf(b) && this.at.get(b).y < low + .14 * this.height) : [];
    this.top = this.bones.filter(leaf).sort((a, b) => this.at.get(b).y - this.at.get(a).y)[0];
  }
  _path(b) { const list = []; for (let o = b; o && o !== this.root.parent; o = o.parent) list.unshift(o); return list; }
  /** The bones from the hips' first bone of the back up to the head, and what branches off there. */
  _trunk(what) {
    const no = why => fail('ANIMATOR_PART', `'${what}' is not to be found in this model (${why}): give the bone it begins at, e.g. {part: 'Spine'}. Bones: ${this.bones.slice(0, 40).map(b => b.name).join(', ')}`);
    if (this.feet.length < 2 || !this.top || this.feet.includes(this.top)) no('no legs and head to tell apart');
    const up = this._path(this.top), paths = this.feet.map(f => this._path(f)); let n = 0; while (up[n + 1] && paths.every(p => p[n + 1] === up[n + 1])) n++;
    const spine = up.slice(n + 1), under = b => paths.some(p => p.includes(b)); if (!spine.length || under(spine[0])) no('front legs, too, are above its hips');
    // Arms leave the back below the head: the last bone with a long branch is the chest.
    const reach = b => { let far = 0; b.traverse(c => { if (this.at.has(c)) far = Math.max(far, this.at.get(c).distanceTo(this.at.get(b))); }); return far; };
    const arms = []; let chest = 0; spine.forEach((b, i) => { for (const c of b.children) if (c.isBone && c !== spine[i + 1] && reach(c) > .15 * this.height) { arms.push(c); chest = i; } });
    return {spine, arms, chest, no};
  }
  part(name) {
    const t = this._trunk(name); if (name === 'upper') return {in: [t.spine[0]]}; if (name === 'lower') return {out: [t.spine[0]]};
    if (name === 'head') return t.spine[t.chest + 1] ? {in: [t.spine[t.chest + 1]]} : t.no('no neck above the arms');
    const left = name === 'leftArm', named = n => /left/i.test(n) || /(^|[_. :-])l([_. -]|$)/i.test(n) || /[a-z0-9]L($|[_.])/.test(n) ? 1 : /right/i.test(n) || /(^|[_. :-])r([_. -]|$)/i.test(n) || /[a-z0-9]R($|[_.])/.test(n) ? -1 : 0;
    const side = b => { let s = 0; b.traverse(c => { s ||= named(c.name); }); return s || Math.sign(this.at.get(b).x); }; // glTF: a model looks along +z, its left is +x
    const list = t.arms.filter(b => side(b) === (left ? 1 : -1)); return list.length ? {in: list} : t.no('no such arm');
  }
}
const PARTS = ['upper', 'lower', 'head', 'leftArm', 'rightArm'];

// ---- What a clip does: how far its feet carry it, when they stand, how often it goes round, whether it travels. ----
const facts = new WeakMap(); // by clip: figures made from one file share it
function skeleton(o) { const c = new Object3D(); c.name = o.name; c.position.copy(o.position); c.quaternion.copy(o.quaternion); c.scale.copy(o.scale); for (const k of o.children) c.add(skeleton(k)); return c; }
/** From the parent of a node to the model's own space, at rest. */
const toModel = (root, node) => { const m = new Matrix4(); for (let o = node.parent; o && o !== root; o = o.parent) m.premultiply(_m.compose(o.position, o.quaternion, o.scale)); return m; };

function travels(clip, root, height) {
  const known = facts.get(clip) ?? {}; if ('travel' in known) return known.travel; facts.set(clip, known); known.travel = null;
  let best = null; for (const track of clip.tracks) {
    const t = target(track.name); if (t.propertyName !== 'position' || track.values.length < 6) continue; const node = PropertyBinding.findNode(root, t.nodeName); if (!node || node === root) continue;
    let depth = 0; for (let o = node; o && o !== root; o = o.parent) depth++; if (best && best.depth <= depth) continue;
    const n = track.getValueSize(), cubic = track.values.length / track.times.length > 3, m = toModel(root, node), q = new Matrix4().extractRotation(m), last = track.times.length - 1, value = i => new Vector3().fromArray(track.values, cubic ? i * 9 + 3 : i * n).applyMatrix4(m), first = value(0);
    const moved = value(last).sub(first).setY(0); let far = 0; for (let i = 1; i <= last; i++) far = Math.max(far, value(i).sub(first).setY(0).length());
    if (moved.length() > .12 * (height || Infinity)) best = {depth, track, cubic, moved, far, inverse: m.clone().invert(), first, m, q};
  }
  return known.travel = best;
}
/** The clip without its way over the ground: `loop` leaves what goes back and forth, else nothing sideways is left. */
function inPlace(clip, travel, loop) {
  const copy = clip.clone(), track = copy.tracks[clip.tracks.indexOf(travel.track)], linear = travel.inverse.clone().setPosition(0, 0, 0), v = track.values, end = track.times[track.times.length - 1], start = track.times[0];
  for (let i = 0; i < track.times.length; i++) {
    const at = travel.cubic ? i * 9 + 3 : i * 3, share = (track.times[i] - start) / (end - start || 1);
    if (loop) _v.copy(travel.moved).multiplyScalar(share); else _v.fromArray(v, at).applyMatrix4(travel.m).sub(travel.first).setY(0);
    _v.applyMatrix4(linear); v[at] -= _v.x; v[at + 1] -= _v.y; v[at + 2] -= _v.z;
    if (travel.cubic) for (const k of [-3, 3]) { _s.fromArray(v, at + k); if (loop) _s.sub(_q0.copy(travel.moved).divideScalar(end - start || 1).applyMatrix4(linear)); else { _s.applyMatrix4(_m.copy(travel.m).setPosition(0, 0, 0)); _s.x = _s.z = 0; _s.applyMatrix4(linear); } _s.toArray(v, at + k); }
  }
  return copy;
}
const _q0 = new Vector3();

/** One round of a walk: {rounds in the clip, stride: units of the model per round, feet: their ways, for keeping step}. */
function gait(clip, root, figure) {
  const mine = facts.get(clip) ?? {}; if (mine.gait) return mine.gait; facts.set(clip, mine);
  const out = mine.gait = {rounds: 1, stride: 0, feet: null}; if (figure.feet.length < 2 || !(clip.duration > 0)) return out;
  const travel = travels(clip, root, figure.height), copy = skeleton(root); copy.position.set(0, 0, 0); copy.quaternion.identity(); copy.scale.set(1, 1, 1);
  const still = new AnimationClip('', clip.duration, (travel ? inPlace(clip, travel, true) : clip).tracks.filter(t => ['position', 'quaternion', 'scale'].includes(target(t.name).propertyName) && PropertyBinding.findNode(root, target(t.name).nodeName) !== root));
  const mixer = new AnimationMixer(copy), action = mixer.clipAction(still).play(), feet = figure.feet.map(f => PropertyBinding.findNode(copy, f.name)).filter(Boolean), at = feet.map(() => []); action.timeScale = 0;
  for (let i = 0; i < FINE; i++) { action.time = clip.duration * i / FINE; mixer.update(0); copy.updateMatrixWorld(true); feet.forEach((f, n) => at[n].push(new Vector3().setFromMatrixPosition(f.matrixWorld))); }
  const ways = at.map(fine => { const list = fine.filter((_, i) => i % 4 === 0); const mean = new Vector3(); for (const p of list) mean.addScaledVector(p, 1 / SAMPLES); return list.map(p => p.clone().sub(mean)); });
  let all = 0; for (const w of ways) for (const p of w) all += p.lengthSq(); if (all < 1e-10 * figure.height ** 2) return out; out.feet = ways;
  for (const n of [4, 3, 2]) { let differs = 0; for (const w of ways) for (let i = 0; i < SAMPLES; i++) differs += w[i].distanceToSquared(w[(i + SAMPLES / n) % SAMPLES]); if (differs < .1 * all) { out.rounds = n; break; } }
  if (travel) { out.stride = travel.moved.length() / out.rounds; return out; }
  // The foot that stands goes back as fast as the body goes on.
  const speeds = []; for (const list of at) {
    const heights = list.map(p => p.y), low = Math.min(...heights), up = Math.max(...heights) - low; if (up < .01 * figure.height) continue; const dt = clip.duration / FINE, here = [];
    for (let i = 0; i < FINE; i++) if (heights[i] < low + .12 * up) { const a = list[wrap(i - 1, FINE)], b = list[(i + 1) % FINE]; here.push(Math.hypot(b.x - a.x, b.z - a.z) / (2 * dt)); }
    here.sort((a, b) => a - b); if (here.length) speeds.push(here[here.length >> 1]);
  }
  if (speeds.length > 1) out.stride = speeds.reduce((a, b) => a + b) / speeds.length * clip.duration / out.rounds; return out;
}
/** How much later in its round a clip has the feet where another has them, 0..1. */
function step(a, b) {
  if (!a.feet || !b.feet || a.feet.length !== b.feet.length) return 0; let best = -Infinity, at = 0; const one = SAMPLES / b.rounds;
  for (let s = 0; s < one; s++) { let sum = 0; for (let f = 0; f < a.feet.length; f++) for (let i = 0; i < SAMPLES; i++) { const p = a.feet[f][Math.round(i / a.rounds) % SAMPLES], q = b.feet[f][Math.round(i / b.rounds + s) % SAMPLES]; sum += p.x * q.x + 3 * p.y * q.y + p.z * q.z; } if (sum > best + 1e-9) { best = sum; at = s; } }
  return at / one;
}

// ---- Something that plays: one clip, or several by a value. ----
class Play {
  constructor(anim, name, o) { this.animator = anim; this.name = name; Object.assign(this, o); this.time = 0; this.amount = o.weight; this.weight = 0; this._in = 0; this._out = null; this._over = null; this.ended = false; }
  /** Still to be seen, and not on its way out. */
  get playing() { return this._out === null && !this._over && this.animator._stack.includes(this); }
  get progress() { return this.length ? clamp(this.time / this.length, 0, 1) : 1; }
  /** Goes back to what is under it, in `fade` seconds. */
  stop(fade = this.fade) { number(fade, 'fade'); if (this._last && this._out > 0) this._last = false; if (this._out === null) { this._out = 0; this._outTime = fade; this._from = this._in; } return this; }
}

const STATE = {clip: undefined, blend: undefined, by: undefined, when: undefined, fade: .2, speed: 1, once: false, whole: false, motion: false, smooth: .1, mirror: false};
const PLAY = {part: undefined, fade: .15, speed: 1, loop: false, hold: false, weight: 1, add: false, motion: false, from: 0, end: undefined, mirror: false};

export class Animator {
  /**
   * object: the model; clips: its animations, and with them whole files of other human models, whose clips are made to fit. move: {clip: speed it is made for} or {clip: [x, z]}, the state when no other is wanted.
   * states: {name: 'clip' | {clip | blend, by, when, once, whole, fade, speed, motion, smooth}}: the first whose `when(values)` holds is played. speed: a number, or values => number (0 stands still, below 0 goes back).
   */
  constructor(object, clips, options = {}) {
    if (!object?.isObject3D) fail('ANIMATOR_TARGET', 'needs the model, e.g. gltf.scene'); if (clips && !Array.isArray(clips)) clips = [clips]; if (!clips?.length) fail('ANIMATOR_CLIP', 'needs the clips of the model, e.g. gltf.animations: there are none');
    clips = clips.flat().flatMap(c => c?.tracks ? c : fileOf(c) ? retarget(c, object) : fail('ANIMATOR_CLIP', `the clips are AnimationClips, or whole files of other models as their loader gave them, not ${c}`)); // another body's clips, made to fit
    const have = new Map(); object.traverse(n => { have.set(n.name, n); have.set(n.uuid, n); }); const foreign = clips.filter(c => c.tracks.length && !c.tracks.some(t => { const n = target(t.name); return !n.nodeName || have.has(n.nodeName); })); if (foreign.length) fail('ANIMATOR_FOREIGN', `${foreign.map(c => `'${c.name}'`).join(', ')}: made for another model, nothing here has these names (${target(foreign[0].tracks[0].name).nodeName}, ...). Give the whole file instead of its animations: [...gltf.animations, other], not other.animations`);
    const o = known(options, {move: undefined, states: {}, fade: undefined}, 'new Animator()'); if (o.fade !== undefined) number(o.fade, 'fade');
    this.object = object; this.mixer = new AnimationMixer(object); this.clips = clips; this.values = {}; this.motion = new Vector3(); this.state = null;
    this._stack = []; this._voices = new Map(); this._events = []; this._parts = new Map(); this._states = new Map(); this._warned = new Set(); this._rest = null; this._fired = []; this._new = [];
    this._groups = [new Set(clips.flatMap(c => c.tracks.map(t => t.name)))]; // tracks that always go together
    const states = {...o.states}; if (o.move !== undefined) { if ('move' in states) fail('ANIMATOR_STATE', "'move' is there twice: as an option and in states"); states.move = {blend: o.move}; }
    for (const [name, given] of Object.entries(states)) {
      const s = known(typeof given === 'string' ? {clip: given} : given, STATE, `the state '${name}'`); s.name = name; if (given.fade === undefined && o.fade !== undefined) s.fade = o.fade; number(s.fade, 'fade'); number(s.smooth, 'smooth');
      if (!!s.clip === !!s.blend) fail('ANIMATOR_STATE', `the state '${name}' needs either a clip or a blend`); if (s.when !== undefined && typeof s.when !== 'function') fail('ANIMATOR_STATE', `when of '${name}' is a function of the values, e.g. v => !v.grounded`);
      if (s.whole) s.once = true; if (s.clip) s.clip = this._sided(this.clip(s.clip), s.mirror); else if (s.mirror) fail('ANIMATOR_STATE', `mirror in '${name}' is for a clip, not for a blend: give the blend clips made by mirror() of human.js`); else this._blend(s); if (!s.when) this._rest ??= name; this._states.set(name, s);
    }
    if (this._states.size && this._rest === null) fail('ANIMATOR_STATE', 'every state has a `when`: one without it is needed for when none of them holds');
  }

  /** A clip by its name: as written, or else without regard to capitals and to what Blender puts before a |. */
  clip(name) {
    if (name?.tracks) { if (!this.clips.includes(name)) { this.clips = [...this.clips, name]; const have = new Set(this._groups.flatMap(g => [...g])), more = name.tracks.map(t => t.name).filter(n => !have.has(n)); if (more.length) { this._groups.push(new Set(more)); this._parts.clear(); } } return name; }
    const plain = s => String(s).toLowerCase().replace(/^.*\|/, ''); const c = this.clips.find(c => c.name === name) ?? this.clips.find(c => plain(c.name) === plain(name));
    return c ?? fail('ANIMATOR_CLIP', `there is no clip '${name}'. There are: ${this.clips.map(c => `'${c.name}'`).join(', ')}`);
  }
  /** The clip itself, or with left and right changed about. */
  _sided(clip, mirrored) { if (!mirrored) return clip; const m = this.clip(mirror(clip, this.object)); this._sides ??= new Map(); this._sides.set(m, clip); return m; }
  get _figure() { return this._body ??= new Figure(this.object); }

  _blend(s) {
    if (typeof s.blend !== 'object' || Array.isArray(s.blend)) fail('ANIMATOR_STATE', `the blend of '${s.name}' is {clip: value}, e.g. {Idle: 0, Walk: 1.6, Run: 5}`);
    const list = Object.entries(s.blend).map(([name, at]) => ({clip: this.clip(name), at: Array.isArray(at) ? at : [at]})); const size = list[0]?.at.length;
    if (!list.length || list.some(e => e.at.length !== size || !e.at.every(Number.isFinite)) || size > 2) fail('ANIMATOR_STATE', `the values in the blend of '${s.name}' are all numbers, or all pairs like [0, 1.6]`);
    if (size === 1) list.sort((a, b) => a.at[0] - b.at[0]); if (list.some((e, i) => list.some((f, j) => j < i && e.at.every((v, n) => v === f.at[n])))) fail('ANIMATOR_STATE', `two clips in the blend of '${s.name}' have the same value`);
    s.by ??= size === 1 ? 'speed' : ['x', 'z']; s.by = [s.by].flat(); if (s.by.length !== size) fail('ANIMATOR_STATE', `the blend of '${s.name}' needs ${size} name(s) in by`);
    let first = null; for (const e of list) {
      e.pace = Math.hypot(...e.at); e.steps = e.pace > 0; e.shift = 0; if (!e.steps) continue; const g = gait(e.clip, this.object, this._figure); e.rounds = g.rounds; e.stride = g.stride; if (first) e.shift = step(first, g); else first = g;
      travels(e.clip, this.object, this._figure.height);
    }
    s.list = list; s.size = size;
  }

  _part(part) {
    if (part === undefined) return null; const key = part?.isObject3D ? part.uuid : Array.isArray(part) ? part.map(p => p?.uuid ?? p).join('\n') : part; let set = this._parts.get(key); if (set) return set;
    let found; if (PARTS.includes(part)) found = this._figure.part(part); else found = {in: [part].flat().map(p => p?.isObject3D ? p : this.object.getObjectByName(String(p)) ?? this.object.getObjectByName(PropertyBinding.sanitizeNodeName(String(p))) ?? fail('ANIMATOR_PART', `there is no part or bone '${p}'. Parts: ${PARTS.join(', ')}. Bones: ${this._figure.bones.slice(0, 40).map(b => b.name).join(', ')}`))};
    const under = new Set(); for (const b of found.in ?? found.out) b.traverse(c => under.add(c)); const names = [...new Set(this.clips.flatMap(c => c.tracks.map(t => t.name)))];
    set = {has: name => { const node = PropertyBinding.findNode(this.object, target(name).nodeName); return !!node && under.has(node) === !!found.in; }}; set = new Set(names.filter(set.has)); this._parts.set(key, set); return set;
  }
  /** From now on these tracks have weights of their own. */
  _split(set) {
    const out = []; let changed = false; for (const g of this._groups) { const a = new Set(), b = new Set(); for (const n of g) (set.has(n) ? a : b).add(n); if (a.size && b.size) { out.push(a, b); changed = true; } else out.push(g); }
    if (!changed) return; this._groups = out; for (const list of this._voices.values()) for (const voice of list) { for (const a of voice.actions) if (a) { a.stop(); this.mixer.uncacheAction(a.getClip()); } voice.actions = []; }
  }

  /** A voice plays one clip at one time. The same clip twice (a blow into a blow) needs two. */
  _voice(clip, kind) {
    const key = clip.uuid + kind; let list = this._voices.get(key); if (!list) this._voices.set(key, list = []); let voice = list.find(v => !v.used);
    if (!voice) { const mine = facts.get(clip) ?? {}; facts.set(clip, mine); const travel = kind === 'plain' || kind === 'add' ? null : mine.travel; let source = clip; if (travel) source = mine[kind] ??= inPlace(clip, travel, kind === 'loop'); if (kind === 'add') source = mine.add ??= AnimationUtils.makeClipAdditive(clip.clone()); list.push(voice = {source, clip, actions: [], used: false, kind}); }
    voice.used = true; voice.weights = []; return voice;
  }
  _action(voice, g) {
    let a = voice.actions[g]; if (a !== undefined) return a; const group = this._groups[g], tracks = voice.source.tracks.filter(t => group.has(t.name)); if (!tracks.length) return voice.actions[g] = null;
    const clip = new AnimationClip(voice.clip.name, voice.source.duration, tracks, voice.source.blendMode); a = this.mixer.clipAction(clip); a.timeScale = 0; a.play(); return voice.actions[g] = a;
  }

  /** Plays a clip once over what the body does. {part: 'upper' | 'lower' | 'head' | 'leftArm' | 'rightArm' | bone, fade, speed, loop, hold, weight, add, motion, from, end, mirror: left and right changed about} */
  play(name, options = {}) {
    const o = known(options, PLAY, 'play()'), clip = this._sided(this.clip(name), o.mirror); number(o.fade, 'fade'); number(o.speed, 'speed', 1e-6); number(o.weight, 'weight'); number(o.from, 'from'); if (o.end !== undefined && typeof o.end !== 'function') fail('ANIMATOR_SETTING', 'end is a function');
    const part = this._part(o.part), covers = new Set(clip.tracks.map(t => t.name).filter(n => !part || part.has(n))); if (!covers.size) fail('ANIMATOR_PART', `the clip '${clip.name}' does not move anything in that part`);
    const travel = travels(clip, this.object, this._figure.height); if (o.motion && !travel) fail('ANIMATOR_MOTION', `motion: the clip '${clip.name}' stays on the spot`);
    if (travel && !o.motion && !part && !o.loop && !this._warned.has(clip)) { this._warned.add(clip); console.warn(`ANIMATOR_TRAVELS: '${clip.name}' goes ${(travel.moved.length() * this._scale()).toFixed(2)} away and then back at once. With {motion: true}, move the character by anim.motion instead.`); }
    this._new.push(covers); const p = new Play(this, clip.name, o); p.covers = covers; p.length = clip.duration; p.time = o.from; p.fade = o.loop || o.hold ? o.fade : Math.min(o.fade, clip.duration / o.speed * .4); p.layer = true;
    p.voices = [{clip, share: 1, voice: this._voice(clip, o.add ? 'add' : o.motion ? o.loop ? 'loop' : 'once' : travel && o.loop ? 'loop' : 'plain')}];
    if (!o.add) for (const q of this._stack) if (q.layer && !q.add && !q._over && [...q.covers].every(n => covers.has(n))) q._over = p; // it takes the place of what the same part did
    this._stack.push(p); return p;
  }
  /** Lets go of everything played over the states, or of what plays this clip. */
  stop(name, fade) { const n = name === undefined ? null : this.clip(name).name; for (const p of this._stack) if (p.layer && (n === null || p.name === n)) { p._over = null; p.stop(fade); } return this; }
  /** Of the states without `when`, the one to be in. */
  go(name) { const s = this._states.get(name) ?? fail('ANIMATOR_STATE', `there is no state '${name}'. There are: ${[...this._states.keys()].join(', ')}`); if (s.when) fail('ANIMATOR_STATE', `'${name}' has a \`when\`, which decides`); this._rest = name; return this; }
  /** Calls back when a clip passes a moment (seconds, or 'end'), whoever plays it. Returns what takes that back. */
  on(name, at, call) { const clip = this.clip(name); if (typeof call !== 'function') fail('ANIMATOR_SETTING', 'on() needs a function'); if (at !== 'end') { number(at, 'the moment'); if (at > clip.duration) fail('ANIMATOR_SETTING', `'${clip.name}' is only ${clip.duration.toFixed(2)} s long, not ${at}`); } const e = {clip, at: at === 'end' ? clip.duration : at, call}; this._events.push(e); return () => { this._events = this._events.filter(x => x !== e); }; }
  /** The speed over the ground a clip's feet show, in the units of the scene; 0 if that cannot be seen. */
  speedOf(name) { const clip = this.clip(name), g = gait(clip, this.object, this._figure); return g.stride * g.rounds / clip.duration * this._scale(); }

  _scale() { const o = this.object; o.updateWorldMatrix(true, false); const e = o.matrixWorld.elements; return Math.hypot(e[8], e[9], e[10]); }
  _value(name, state) { const v = this.values[name]; if (!Number.isFinite(v)) fail('ANIMATOR_VALUE', `update(seconds, {${name}}) is needed for '${state}': ${name} is ${v}`); return v; }

  _enter(s) {
    const p = new Play(this, s.name, {fade: this._stack.some(q => !q.layer) ? s.fade : 0, speed: typeof s.speed === 'function' ? 1 : s.speed, loop: !s.once, hold: true, motion: s.motion, weight: 1, add: false}); p.state = s; p.length = s.clip ? s.clip.duration : 0; p.round = 0;
    if (s.clip) { const travel = travels(s.clip, this.object, this._figure.height); if (s.motion && !travel) fail('ANIMATOR_MOTION', `motion: the clip '${s.clip.name}' stays on the spot`); p.voices = [{clip: s.clip, share: 1, voice: this._voice(s.clip, travel ? s.once ? s.motion ? 'once' : 'plain' : 'loop' : 'plain')}]; }
    else { p.voices = s.list.map((e, i) => ({clip: e.clip, share: 0, entry: e, voice: this._voice(e.clip, 'loop'), i})); p.at = null; }
    let n = this._stack.findIndex(q => q.layer); if (n < 0) n = this._stack.length; this._stack.splice(n, 0, p); this._now = p; this.state = s.name;
  }

  /** The shares of the clips at a value: neighbours on a line; in a plane every clip as far as no other is nearer. */
  _shares(s, at, out) {
    const list = s.list, n = list.length; out.fill(0); if (n === 1) { out[0] = 1; return; }
    if (s.size === 1) { const v = at[0]; if (v <= list[0].at[0]) { out[0] = 1; return; } for (let i = 1; i < n; i++) if (v <= list[i].at[0]) { const a = list[i - 1].at[0], t = (v - a) / (list[i].at[0] - a); out[i] = t; out[i - 1] = 1 - t; return; } out[n - 1] = 1; return; }
    let sum = 0; for (let i = 0; i < n; i++) { let h = 1; for (let j = 0; j < n; j++) if (j !== i) { const dx = list[j].at[0] - list[i].at[0], dz = list[j].at[1] - list[i].at[1]; h = Math.min(h, 1 - ((at[0] - list[i].at[0]) * dx + (at[1] - list[i].at[1]) * dz) / (dx * dx + dz * dz)); } sum += out[i] = Math.max(0, h); }
    if (sum > 0) for (let i = 0; i < n; i++) out[i] /= sum; else out[0] = 1;
  }

  _advance(p, dt) {
    if (p.state && p === this._now && typeof p.state.speed === 'function') { p.speed = p.state.speed(this.values); if (!Number.isFinite(p.speed)) fail('ANIMATOR_VALUE', `the speed of '${p.state.name}' gave ${p.speed}`); if (p.time < 0 && !p.loop) p.time = 0; }
    const s = p.state, fires = (p._out === null || p._last) && !p._over && (p.layer || p === this._now), before = p.time; p._leads = fires;
    if (s?.list) {
      const want = s.by.map(name => this._value(name, s.name)); p.shares ??= new Array(s.list.length).fill(0);
      if (!p.at || !s.smooth) p.at = want; else { const k = 1 - Math.exp(-dt / s.smooth); p.at = p.at.map((v, i) => v + (want[i] - v) * k); }
      this._shares(s, p.at, p.shares); const real = Math.hypot(...want) * p.speed, scale = this._scale(); let stride = 0, all = 0, natural = 0;
      for (const v of p.voices) { const e = v.entry; v.share = p.shares[v.i]; if (!e.steps) continue; const round = v.clip.duration / e.rounds; stride += v.share * (e.stride ? e.stride * scale : e.pace * round); natural += v.share / round; all += v.share; }
      // Half standing, half walking makes steps half as long: then twice as many, and the feet do not slide.
      const rate = all > 1e-6 && stride > 1e-9 ? Math.min(real / stride, 3 * natural / all) : 0, was = p.round; p.round += rate * dt; p.time += dt * p.speed;
      for (const v of p.voices) { const e = v.entry, d = v.clip.duration; if (e.steps) { v.from = (was + e.shift) / e.rounds * d; v.to = (p.round + e.shift) / e.rounds * d; } else { v.from = before; v.to = p.time; } v.loop = true; }
    } else { p.time += dt * p.speed; const v = p.voices[0]; v.from = before; v.to = p.loop ? p.time : Math.min(p.time, p.length); v.loop = p.loop; }
    let first = p.voices[0]; for (const v of p.voices) if (v.share > first.share) first = v;
    if (fires) for (const e of this._events) if (e.clip === first.clip || e.clip === this._sides?.get(first.clip)) { const {from, to} = first, d = first.clip.duration; if (!first.loop) { if ((e.at > from || (e.at === 0 && from === 0)) && e.at <= to && to > from) this._fired.push(e.call); } else if (d > 0 && to > from) for (let n = Math.floor((to - e.at) / d) - Math.floor((from - e.at) / d); n > 0; n--) this._fired.push(e.call); }
    if (!p.loop && !p.ended && p.time >= p.length) { p.ended = true; if (p.layer && fires && p.end) this._fired.push(() => p.end(p)); }
  }

  /** Each frame: seconds, and what the states and blends go by, e.g. {speed, grounded}. Values that are not given stay as they were. */
  update(seconds, values) {
    number(seconds, 'seconds'); if (values !== undefined) { if (values === null || typeof values !== 'object') fail('ANIMATOR_VALUE', `update(seconds, {speed}) needs an object, not ${values}`); Object.assign(this.values, values); }
    this.motion.set(0, 0, 0); for (const set of this._new) this._split(set); this._new.length = 0; // here, not in play(): a picture drawn in between would show the model at rest
    if (this._states.size) {
      let want = null; for (const s of this._states.values()) if (s.when && s.when(this.values)) { want = s; break; } want ??= this._states.get(this._rest);
      const now = this._now?.state; if (now !== want) { const order = [...this._states.keys()], keeps = now?.whole && !this._now.ended && !(want.when && order.indexOf(want.name) < order.indexOf(now.name)); if (!keeps) this._enter(want); }
    }
    const stack = this._stack; for (const p of stack) {
      this._advance(p, seconds);
      if (p._over) { const o = p._over; if (o._out !== null && o._from < 1) { p._over = null; p.stop(o._outTime); } }
      if (p.layer && !p.hold && !p.loop && p._out === null && p.time >= p.length - p.fade * p.speed - 1e-9) p._last = true, p.stop(Math.max(0, (p.length - p.time) / p.speed));
      if (p._out !== null) { p._out += seconds; p._in = p._outTime > 0 ? p._from * (1 - p._out / p._outTime) : 0; } else p._in = p.fade > 0 ? Math.min(1, p._in + seconds / p.fade) : 1;
      p.weight = smooth(p._in) * (p.add ? p.amount : Math.min(1, p.amount));
    }
    // From the top down: what is over a track leaves the rest of it to what is under it.
    const groups = this._groups; const rest = this._left ??= []; rest.length = groups.length; rest.fill(1); let gone = 0;
    for (let i = stack.length - 1; i >= 0; i--) {
      const p = stack[i];
      for (let g = 0; g < groups.length; g++) { const has = !p.layer || p.covers.has(groups[g].values().next().value); const w = has ? p.weight : 0, mine = p.add ? w : w * rest[g]; if (!p.add) rest[g] *= 1 - w; for (const v of p.voices) v.voice.weights[g] = mine * v.share; }
      if ((p._out !== null && p._in <= 0 && (p.ended || !p._last)) || (p._over && p._over._in >= 1) || (!p.layer && p !== this._now && this._now._in >= 1)) { p._gone = true; gone++; }
      if (p.motion && p._leads) for (const v of p.voices) if (v.voice.kind !== 'plain') this._way(v, v.share); // the whole way, also while it fades
    }
    for (const list of this._voices.values()) for (const voice of list) {
      if (!voice.used) continue; for (let g = 0; g < groups.length; g++) { const w = voice.weights[g] ?? 0, a = w > 0 ? this._action(voice, g) : voice.actions[g]; if (a) a.setEffectiveWeight(w); }
    }
    for (const p of stack) for (const v of p.voices) { const d = v.clip.duration, t = d > 0 ? v.loop ? wrap(v.to, d) : clamp(v.to, 0, d) : 0; for (const a of v.voice.actions) if (a) a.time = t; }
    this.mixer.update(seconds);
    if (gone) { for (const p of stack) if (p._gone) for (const v of p.voices) { v.voice.used = false; for (const a of v.voice.actions) if (a) a.setEffectiveWeight(0); } this._stack = stack.filter(p => !p._gone); for (const p of this._stack) if (p._over?._gone) p._over = null; }
    if (this._fired.length) { const calls = this._fired; this._fired = []; for (const call of calls) call(); }
    return this;
  }

  /** What a clip would have gone by itself in this frame, for the character: in the space the model's position is in. */
  _way(v, share) {
    const travel = facts.get(v.clip)?.travel; if (!travel) return; const d = v.clip.duration;
    if (v.voice.kind === 'loop') _v.copy(travel.moved).multiplyScalar((v.to - v.from) / d);
    else { const at = t => { const curve = travel.curve ??= travel.track.createInterpolant(); return _s.fromArray(curve.evaluate(t)).applyMatrix4(travel.m); }; _v.copy(at(v.to)); _v.sub(at(v.from)); _v.y = 0; }
    this.motion.addScaledVector(_v.multiply(this.object.scale).applyQuaternion(this.object.quaternion), share);
  }

  dispose() { this.mixer.stopAllAction(); this.mixer.uncacheRoot(this.object); this._stack = []; this._voices.clear(); this._events = []; this._now = null; this.state = null; }
}
Animator.prototype[Symbol.for('engine.part')] = true; Play.prototype[Symbol.for('engine.part')] = true; // not things a saved game keeps
