// One body for all human models: which bone is the left upper arm, whatever it is called and however the model was built, and
// clips made for one model played by another. Plain three.js.
//   const anim = new Animator(hero.scene, [...hero.animations, soldier], {move: {Idle: 0, Walk: 1.6}});    // soldier: the whole file, as the loader gave it
// or by hand:  import {retarget, Human} from '../js/engine/human.js';   const clips = retarget(soldier, hero.scene);
// How: every bone is read as a turn away from one common pose (standing upright, arms out to the sides, legs straight down). Models that
// rest with hanging arms, that look the other way or lie on their back in their file are brought to it first. Then feet go where feet were.
import {AnimationClip, AnimationMixer, Matrix4, Object3D, PropertyBinding, Quaternion, QuaternionKeyframeTrack, Vector3, VectorKeyframeTrack} from 'three';

const fail = (code, text) => { const e = new Error(`${code}: ${text}`); e.code = code; throw e; };
const X = new Vector3(1, 0, 0), Y = new Vector3(0, 1, 0), Z = new Vector3(0, 0, 1), _a = new Vector3(), _b = new Vector3(), _c = new Vector3(), _d = new Vector3(), _n = new Vector3(), _q = new Quaternion(), _r = new Quaternion(), _m = new Matrix4();
const SIDES = ['left', 'right'], FINGERS = ['Thumb', 'Index', 'Middle', 'Ring', 'Little'], LIMBS = ['Shoulder', 'UpperArm', 'LowerArm', 'Hand', 'UpperLeg', 'LowerLeg', 'Foot', 'Toes'];
/** The names of the parts: hips, spine (a list), chest, neck (a list), head, leftUpperArm ... rightToes, leftIndex1 ... */
export const PARTS = ['hips', 'spine', 'chest', 'neck', 'head', ...SIDES.flatMap(s => [...LIMBS.map(l => s + l), ...FINGERS.flatMap(f => [1, 2, 3].map(n => s + f + n))])];

// ---- Names, as Mixamo, Unreal, VRM, Rigify, 3ds Max, Daz, motion capture files and people write them ----
const plain = name => name.replace(/^.*[:|]/, '').replace(/^mixamorig\d*_?/i, '').replace(/^(J_Bip|J_Sec|CC_Base|Bip0*\d*|DEF|ORG|MCH|b|jnt|bn|bone|skeleton|skel)[_. -]+(?=.)/i, '');
function sideOf(name) {
  const n = plain(name); if (/left|左/i.test(n)) return 'left'; if (/right|右/i.test(n)) return 'right';
  if (/^l[_. -]|[_. -]l([_. -]|\d*$)|^l(?=[A-Z])|[a-z0-9]L(\d|_|$)/.test(n) || /[_. -]L([_. -]|\d*$)|^L[_. -]/.test(n)) return 'left';
  if (/^r[_. -]|[_. -]r([_. -]|\d*$)|^r(?=[A-Z])|[a-z0-9]R(\d|_|$)/.test(n) || /[_. -]R([_. -]|\d*$)|^R[_. -]/.test(n)) return 'right'; return null;
}
const extra = name => { const n = plain(name); return /twist|roll|pole|target|helper|nub|捩|ＩＫ/i.test(n) || /(^|[_. -])ik([_. -]|$)|IK/.test(n) || /[_. -]end$|End$/.test(n); };
const KINDS = [['finger', /thumb|index|pinky|little|(middle|mid|ring)(?!dle)|finger|親指|人指|中指|薬指|小指/i], ['Toes', /toe|ball|つま先/i], ['Foot', /foot|ankle|足首/i], ['Hand', /hand|wrist|手首/i], ['LowerArm', /fore_?arm|low(er)?_?arm|arm_?low(er)?|elbow|ひじ|肘/i], ['UpperArm', /up(per)?_?arm|arm_?up(per)?|shldr/i],
  ['Shoulder', /clavicle|collar/i], ['LowerLeg', /calf|shin|low(er)?_?leg|leg_?low(er)?|knee|ひざ|膝/i], ['UpperLeg', /thigh|up(per)?_?leg|leg_?up(per)?/i], ['head', /head|頭/i], ['neck', /neck|首/i], ['hips', /pelvis|hips?$/i]];
const kindOf = name => { const n = plain(name); for (const [kind, test] of KINDS) if (test.test(n)) return kind; return null; };

/** The model as its file has it at rest: where each bone is and how it is turned, in the space of `root`. The skin's own pose, if the bones were left in another. */
function atRest(root) {
  const nodes = [], place = new Map(), now = new Map(); root.traverse(o => { nodes.push(o); now.set(o, o === root ? new Matrix4() : new Matrix4().multiplyMatrices(now.get(o.parent), _m.compose(o.position, o.quaternion, o.scale))); });
  const bind = new Map(); root.traverse(m => { if (!m.isSkinnedMesh || !m.skeleton) return; const {bones, boneInverses} = m.skeleton, depth = b => { let n = 0; for (let o = b; o && o !== root; o = o.parent) n++; return n; }; let top = -1; bones.forEach((b, i) => { if (now.has(b) && boneInverses[i] && (top < 0 || depth(b) < depth(bones[top]))) top = i; }); if (top < 0) return; const common = new Matrix4().multiplyMatrices(now.get(bones[top]), boneInverses[top]); bones.forEach((b, i) => { if (now.has(b) && boneInverses[i] && !bind.has(b)) bind.set(b, new Matrix4().copy(boneInverses[i]).invert().premultiply(common)); }); });
  const s = new Vector3(); for (const o of nodes) { let m = bind.get(o); if (!m) m = o === root ? new Matrix4() : new Matrix4().multiplyMatrices(place.get(o.parent).m, _m.compose(o.position, o.quaternion, o.scale)); const at = new Vector3(), turn = new Quaternion(); m.decompose(at, turn, s); place.set(o, {m, at, turn}); }
  return {nodes, place, now};
}

/** The human body in a model. bones: {leftHand: 'Hand_L', ...} says what cannot be found. */
export class Human {
  constructor(root, {bones: given = {}} = {}) {
    if (!root?.isObject3D) fail('HUMAN_MODEL', 'needs a model, e.g. gltf.scene'); this.root = root; const rest = this._rest = atRest(root), at = o => rest.place.get(o).at; let bones = rest.nodes.filter(o => o.isBone); if (!bones.length) bones = rest.nodes.filter(o => o !== root && !o.isMesh && !o.isLight && !o.isCamera);
    const all = new Set(bones), path = b => { const list = []; for (let o = b; o && o !== root; o = o.parent) if (all.has(o)) list.unshift(o); return list; }, under = (b, a) => { for (let o = b; o; o = o.parent) if (o === a) return true; return false; };
    const names = () => bones.slice(0, 60).map(b => b.name).join(', '), map = this.bones = {}; this.extras = new Map();
    for (const [part, name] of Object.entries(given)) { if (!PARTS.includes(part)) fail('HUMAN_BONES', `bones has no '${part}'. There are: ${PARTS.filter(p => !/[123]$/.test(p)).join(', ')}, leftThumb1 ...`); const find = n => (n?.isObject3D ? n : root.getObjectByName(String(n)) ?? root.getObjectByName(PropertyBinding.sanitizeNodeName(String(n)))) ?? fail('HUMAN_BONES', `there is no bone '${n}' for '${part}'. Bones: ${names()}`); map[part] = part === 'spine' || part === 'neck' ? [name].flat().map(find) : find(name); }
    // Ends of the limbs by their names; the joints before them are then the two before the end, whatever they are called.
    const info = new Map(bones.map(b => [b, {kind: extra(b.name) ? 'extra' : kindOf(b.name), side: sideOf(b.name)}])), named = (kind, side) => bones.filter(b => info.get(b).kind === kind && (!side || info.get(b).side === side));
    const size = (() => { let lo = Infinity, hi = -Infinity; for (const b of bones) for (const v of at(b).toArray()) { lo = Math.min(lo, v); hi = Math.max(hi, v); } return hi - lo; })() || 1, long = (a, b) => at(a).distanceTo(at(b));
    const joints = end => path(end).filter(b => info.get(b).kind !== 'extra' && b !== end);
    for (const side of SIDES) {
      const foot = map[side + 'Foot'] ?? named('Foot', side)[0], upper = map[side + 'UpperLeg'] ?? named('UpperLeg', side)[0], lower = map[side + 'LowerLeg'] ?? named('LowerLeg', side)[0];
      if (foot) { const line = joints(foot), l = lower && under(foot, lower) ? lower : !lower && long(line.at(-1) ?? foot, foot) > .05 * size ? line.at(-1) : lower; map[side + 'Foot'] = foot; if (l) { map[side + 'LowerLeg'] = l; map[side + 'UpperLeg'] = upper ?? joints(l).at(-1); } } else if (upper && lower) { map[side + 'UpperLeg'] = upper; map[side + 'LowerLeg'] = lower; }
      const hands = map[side + 'Hand'] ? [map[side + 'Hand']] : named('Hand', side), palms = hands.length ? [] : bones.filter(b => info.get(b).side === side && /palm|metacarp/i.test(b.name) && !/palm|metacarp/i.test(b.parent?.name ?? '')), hand = hands[0] ?? palms[0]; if (!hand) continue;
      const line = joints(hand), la = map[side + 'LowerArm'] ?? named('LowerArm', side).find(b => line.includes(b)) ?? line.at(-1), rest = line.slice(0, line.indexOf(la)); map[side + 'Hand'] = hand; if (palms.length > 1) this.extras.set(side + 'Hand', palms.slice(1)); if (!la || !rest.length) continue; map[side + 'LowerArm'] = la; map[side + 'UpperArm'] ??= named('UpperArm', side).find(b => rest.includes(b)) ?? rest.at(-1);
    }
    if (!map.leftUpperLeg || !map.rightUpperLeg || !map.leftUpperArm || !map.rightUpperArm) this._byForm(bones, at, info, path, map);
    // Where the ways to the limbs part are the hips and the chest.
    const common = list => { const ways = list.filter(Boolean).map(path); let n = -1; while (ways.length && ways.every(w => w[n + 1] && w[n + 1] === ways[0][n + 1])) n++; return ways[0]?.[n] ?? null; };
    map.head ??= named('head').sort((a, b) => path(a).length - path(b).length)[0]; if (!map.head) { // the end of the back above the arms, whatever it is called
      let o = common([map.leftUpperArm, map.rightUpperArm]); const limb = new Set(['leftUpperArm', 'rightUpperArm', 'leftUpperLeg', 'rightUpperLeg'].flatMap(p => map[p] ? path(map[p]) : [])), end = o; while (o) { const next = o.children.filter(c => all.has(c) && !limb.has(c) && info.get(c).kind !== 'extra' && !info.get(c).side && at(c).y > at(o).y).sort((a, b) => at(b).y - at(a).y)[0]; if (!next) break; o = next; } if (o && o !== end) map.head = o;
    }
    const missing = ['leftUpperLeg', 'leftLowerLeg', 'rightUpperLeg', 'rightLowerLeg', 'head'].filter(p => !map[p]);
    if (missing.length) fail('HUMAN_BONES', `no ${missing.join(', ')} to be found in this model. Name them: bones: {${missing[0]}: '...'}. Bones: ${names()}`);
    const arms = [map.leftUpperArm, map.rightUpperArm].filter(Boolean); map.hips ??= common([map.leftUpperLeg, map.rightUpperLeg, map.head]) ?? fail('HUMAN_BONES', `the legs and the head hang on no common bone: name the hips, bones: {hips: '...'}. Bones: ${names()}`); if (map.hips === map.leftUpperLeg || map.hips === map.head) fail('HUMAN_BONES', `the legs do not hang on the hips here: bones: {hips: '...'}. Bones: ${names()}`);
    const up = path(map.head), from = up.indexOf(map.hips); map.chest ??= arms.length ? common([...arms, map.head]) : up.filter((b, i) => i > from && info.get(b).kind !== 'neck' && b !== map.head).at(-1); if (map.chest === map.hips) map.chest = undefined;
    const c = up.indexOf(map.chest ?? map.hips); map.spine ??= up.slice(from + 1, c).filter(b => info.get(b).kind !== 'extra'); map.neck ??= up.slice(c + 1, -1).filter(b => info.get(b).kind !== 'extra');
    for (const side of SIDES) {
      const ua = map[side + 'UpperArm']; if (ua) { const line = path(ua), i = line.indexOf(map.chest ?? map.hips), s = line.slice(i + 1, -1).filter(b => info.get(b).kind !== 'extra').at(-1); if (s) map[side + 'Shoulder'] ??= s; }
      const foot = map[side + 'Foot']; if (foot) map[side + 'Toes'] ??= named('Toes', side).filter(b => under(b, foot)).sort((a, b) => path(a).length - path(b).length)[0];
      const top = map[side + 'LowerArm']; if (top) for (const f of FINGERS) { const test = {Thumb: /thumb|親指/i, Index: /index|人指/i, Middle: /mid(dle)?|中指/i, Ring: /ring|薬指/i, Little: /little|pinky|小指/i}[f], list = bones.filter(b => under(b, top) && test.test(plain(b.name)) && info.get(b).kind === 'finger' && !/metacarp/i.test(b.name)).sort((a, b) => path(a).length - path(b).length); for (let i = 0; i < 3 && list[i]; i++) if (i === 0 || under(list[i], list[i - 1])) map[side + f + (i + 1)] ??= list[i]; }
    }
    for (const k in map) if (map[k] === undefined || map[k] === null) delete map[k];
    // How it stands: up, its left, the front.
    const mid = _a.addVectors(at(map.leftLowerLeg), at(map.rightLowerLeg)).multiplyScalar(.5), axis = (v, near) => { let best = null, most = -1; for (const e of [X, Y, Z]) { const d = v.dot(e); if (Math.abs(d) > most) { most = Math.abs(d); best = e.clone().multiplyScalar(Math.sign(d) || 1); } } return most > near * v.length() ? best : null; };
    const tall = _b.copy(at(map.head)).sub(mid); this.up = axis(tall, .7) ?? tall.clone().normalize(); const left = _c.copy(at(map.leftUpperLeg)).sub(at(map.rightUpperLeg)); left.addScaledVector(this.up, -left.dot(this.up)); this.left = axis(left, .985) ?? left.clone().normalize(); this.front = new Vector3().crossVectors(this.left, this.up).normalize();
    this.frame = new Quaternion().setFromRotationMatrix(_m.makeBasis(this.left, this.up, this.front)); this._back = this.frame.clone().invert(); this._common(at);
  }

  /** Without names that say anything: legs are what reaches the floor, arms branch off below the head. */
  _byForm(bones, at, info, path, map) {
    let low = Infinity, high = -Infinity; for (const b of bones) { low = Math.min(low, at(b).y); high = Math.max(high, at(b).y); } const tall = high - low, leaf = b => !b.children.some(c => bones.includes(c)); if (!(tall > 0)) return;
    const long = line => { let best = null; for (let i = 0; i + 2 < line.length; i++) { const p = at(line[i]).distanceTo(at(line[i + 1])), q = at(line[i + 1]).distanceTo(at(line[i + 2])); if (Math.min(p, q) > .35 * Math.max(p, q) && (!best || p + q > best.sum * 1.02)) best = {sum: p + q, chain: line.slice(i, i + 3)}; } return best?.chain; };
    const feet = bones.filter(b => leaf(b) && at(b).y < low + .14 * tall), top = map.head ?? bones.filter(leaf).sort((a, b) => at(b).y - at(a).y)[0]; if (feet.length < 2 || !top || feet.includes(top)) return; const up = path(top), ways = feet.map(path); let n = 0; while (up[n + 1] && ways.every(w => w[n + 1] === up[n + 1])) n++;
    const spine = up.slice(n + 1), reach = b => { let far = 0; b.traverse(c => { if (bones.includes(c)) far = Math.max(far, at(c).distanceTo(at(b))); }); return far; }; if (!spine.length || ways.some(w => w.includes(spine[0]))) return; map.head ??= top;
    const legs = ways.map(w => long(w.slice(n + 1))).filter(Boolean), arms = []; for (const s of spine) for (const c of s.children) if (bones.includes(c) && !spine.includes(c) && reach(c) > .15 * tall) { let end = c; c.traverse(b => { if (bones.includes(b) && leaf(b) && at(b).distanceTo(at(c)) > at(end).distanceTo(at(c))) end = b; }); const line = path(end), chain = long(line.slice(line.indexOf(c))); if (chain) arms.push(chain); }
    for (const [list, a, b, c] of [[legs, 'UpperLeg', 'LowerLeg', 'Foot'], [arms, 'UpperArm', 'LowerArm', 'Hand']]) { const said = l => l.map(x => info.get(x)?.side).find(Boolean), side = l => said(l) ?? (at(l[1]).x > 0 ? 'left' : 'right'); for (const l of list) { const s = side(l); if (map[s + a] && map[s + b]) continue; map[s + a] = l[0]; map[s + b] = l[1]; map[s + c] ??= l[2]; } }
  }

  /** What each bone has to be turned by to stand in the common pose; lengths. */
  _common(at) {
    const map = this.bones, turn = o => this._rest.place.get(o).turn, here = this._at = o => at(o).clone().applyQuaternion(this._back), fix = {}, bend = (part, from, to, want, before) => { const d = _d.copy(here(to)).sub(here(from)); if (d.lengthSq() < 1e-12) return fix[part] = before.clone(); d.normalize().applyQuaternion(before); return fix[part] = new Quaternion().setFromUnitVectors(d, want).multiply(before); }, none = new Quaternion();
    // What a bone is in the common pose, in the common frame: canonical[bone].
    this.canonical = new Map(); const keep = (bone, k) => this.canonical.set(bone, new Quaternion().copy(k).multiply(this._back).multiply(turn(bone)));
    for (const p of ['hips', 'chest', 'head']) if (map[p]) keep(map[p], none); for (const b of [...map.spine, ...map.neck]) keep(b, none);
    this.sides = {}; let low = Infinity; for (const b of this._rest.nodes) if (b.isBone) low = Math.min(low, here(b).y); const tall = here(map.head).y - low; this.floor = Math.abs(low) < .15 * tall ? Math.min(0, low) : low;
    for (const side of SIDES) {
      const s = side === 'left' ? 1 : -1, out = new Vector3(s, 0, 0), down = new Vector3(0, -1, 0), g = n => map[side + n], me = this.sides[side] = {};
      if (g('Shoulder')) keep(g('Shoulder'), none);
      if (g('UpperArm') && g('LowerArm')) { const u = bend('u', g('UpperArm'), g('LowerArm'), out, none); keep(g('UpperArm'), u); const l = g('Hand') ? bend('l', g('LowerArm'), g('Hand'), out, u) : u; keep(g('LowerArm'), l); if (g('Hand')) { const f = g('Middle1') ?? g('Index1'), h = f && !this.extras.has(side + 'Hand') ? bend('h', g('Hand'), f, out, l) : l; for (const b of [g('Hand'), ...this.extras.get(side + 'Hand') ?? []]) keep(b, h); for (const finger of FINGERS) for (let i = 1; i < 4; i++) { const b = g(finger + i); if (!b) break; const next = g(finger + (i + 1)) ?? b.children.find(c => at(c) && !c.isMesh); keep(b, finger === 'Thumb' || !next ? h : bend('f', b, next, out, h)); } } }
      const foot = g('Foot'), end = foot ?? g('LowerLeg').children.find(c => !c.isMesh); me.hip = here(g('UpperLeg')); me.knee = here(g('LowerLeg')); me.ankle = end ? here(end) : me.knee.clone().add(me.knee).sub(me.hip);
      const e = {}; e.u = new Quaternion().setFromUnitVectors(_a.copy(me.knee).sub(me.hip).normalize(), down); e.l = new Quaternion().setFromUnitVectors(_b.copy(me.ankle).sub(me.knee).normalize().applyQuaternion(e.u), down).multiply(e.u); keep(g('UpperLeg'), e.u); keep(g('LowerLeg'), e.l); if (foot) { keep(foot, none); if (g('Toes')) keep(g('Toes'), none); }
      me.upper = me.hip.distanceTo(me.knee); me.lower = me.knee.distanceTo(me.ankle); me.loose = !!foot && (() => { for (let o = foot.parent; o; o = o.parent) if (o === g('LowerLeg')) return false; return true; })();
    }
    const {left: l, right: r} = this.sides; this.leg = (l.upper + l.lower + r.upper + r.lower) / 2; this.height = here(map.head).y - this.floor; this.middle = here(map.hips); this.socket = l.hip.clone().add(r.hip).multiplyScalar(.5).sub(this.middle);
    const share = list => { let sum = 0; const out = list.map((b, i) => i ? sum += here(b).distanceTo(here(list[i - 1])) : 0); return out.map((v, i) => sum > 0 ? v / sum : list.length > 1 ? i / (list.length - 1) : 0); }, back = [map.hips, ...map.spine, ...map.chest ? [map.chest] : []], nape = [map.chest ?? map.hips, ...map.neck, map.head]; this.lines = [{bones: back, at: share(back)}, {bones: nape, at: share(nape)}];
    this.key = this._rest.nodes.filter(o => o !== this.root).map(o => `${o.name}<${o.parent.name} ${[...o.position.toArray(), ...o.quaternion.toArray(), ...o.scale.toArray()].map(v => v.toFixed(5)).join(' ')}`).join('\n') + PARTS.map(p => [map[p]].flat().map(b => b?.name).join('+')).join();
  }
}

/** A copy of the bones alone, to play a clip on without anybody seeing it. */
function copyOf(root) { const twin = new Map(), copy = o => { const c = new Object3D(); c.name = o.name; if (o !== root) { c.position.copy(o.position); c.quaternion.copy(o.quaternion); c.scale.copy(o.scale); } twin.set(o, c); for (const k of o.children) c.add(copy(k)); return c; }; return {root: copy(root), twin}; }

/** One clip of `a` for `b`; mirrored: left and right changed about. */
function convert(clip, a, b, mirrored = false) {
  const other = p => !mirrored ? p : p.startsWith('left') ? 'right' + p.slice(4) : p.startsWith('right') ? 'left' + p.slice(5) : p, flip = q => mirrored ? q.set(q.x, -q.y, -q.z, q.w) : q, over = v => { if (mirrored) v.x = -v.x; return v; };
  const actor = copyOf(a.root), known = t => { try { const n = PropertyBinding.parseTrackName(t.name); return ['position', 'quaternion', 'scale'].includes(n.propertyName) ? n.nodeName || n.objectIndex || '' : null; } catch { return null; } };
  const tracks = []; for (const t of clip.tracks) { const n = known(t); if (n === null) continue; const node = PropertyBinding.findNode(actor.root, n); if (!node || node === actor.root) continue; const copy = t.clone(); tracks.push(copy); } if (!tracks.length) fail('HUMAN_CLIP', `the clip '${clip.name}' moves nothing in the model it came with`);
  const mixer = new AnimationMixer(actor.root), action = mixer.clipAction(new AnimationClip(clip.name, clip.duration, tracks)); action.play(); action.timeScale = 0;
  // The moments of the clip itself (they are not always evenly spread), and more between them where they are far apart.
  const stamps = []; for (const t of [0, clip.duration, ...tracks.flatMap(t => [...t.times])].filter(t => t >= 0 && t <= clip.duration).sort((x, y) => x - y)) { const before = stamps.at(-1); if (before === undefined) { stamps.push(t); continue; } if (t - before < 1 / 121) { if (t === clip.duration && stamps.length > 1) stamps[stamps.length - 1] = t; else if (t === clip.duration && t > before) stamps.push(t); continue; } const n = Math.ceil((t - before) * 29); for (let k = 1; k < n; k++) stamps.push(before + (t - before) * k / n); stamps.push(t); }
  const times = new Float32Array(stamps), frames = times.length - 1;
  const ratio = b.leg / a.leg, A = a.bones, B = b.bones, pose = new Map(), order = b._rest.nodes, want = new Map(), out = new Map(), hold = (bone, by) => { if (bone) want.set(bone, by); }, turned = bone => pose.get(bone);
  // Which bone of b follows which of a.
  const pairs = []; const pair = p => { const q = other(p); if (A[q] && B[p]) for (const bone of [B[p], ...b.extras.get(p) ?? []]) pairs.push([A[q], bone]); }; pair('hips'); for (const s of SIDES) { for (const l of LIMBS) pair(s + l); for (const f of FINGERS) for (let i = 1; i < 4; i++) pair(s + f + i); }
  const blends = []; b.lines.forEach((line, n) => line.bones.forEach((bone, i) => { if (i === 0) return; const from = a.lines[n], t = line.at[i]; let k = 0; while (k < from.at.length - 2 && from.at[k + 1] < t) k++; const k2 = Math.min(k + 1, from.bones.length - 1), span = from.at[k2] - from.at[k]; blends.push([from.bones[k], from.bones[k2], span > 0 ? Math.min(1, Math.max(0, (t - from.at[k]) / span)) : 1, bone]); }));
  for (const [, bone] of pairs) out.set(bone, {turn: new Float32Array(4 * (frames + 1))}); for (const x of blends) out.set(x[3], {turn: new Float32Array(4 * (frames + 1))}); out.get(B.hips).place = new Float32Array(3 * (frames + 1)); for (const s of SIDES) if (b.sides[s].loose) out.get(B[s + 'Foot'])?.turn && (out.get(B[s + 'Foot']).place = new Float32Array(3 * (frames + 1)));
  const inA = (bone, v) => over(v.setFromMatrixPosition(actor.twin.get(bone).matrixWorld).applyQuaternion(a._back)), needed = new Set([...pairs.map(p => p[0]), ...blends.flatMap(x => [x[0], x[1]])]), sources = [...needed].map(bone => ({bone, node: actor.twin.get(bone), free: a.canonical.get(bone).clone().invert(), q: new Quaternion()})); for (const s of sources) pose.set(s.bone, s.q);
  const world = new Map(order.map(o => [o, {q: new Quaternion(), p: new Vector3(), s: new Vector3(1, 1, 1)}])), dead = new Vector3(), lift = {left: new Vector3(), right: new Vector3()}, legA = {}; for (const s of SIDES) legA[s] = {end: A[s + 'Foot'] ?? null};
  // a turn away from the common pose, in the common frame -> the bone's turn in the space of b's root
  const turnOf = (bone, by, q) => q.copy(b.frame).multiply(by).multiply(b.canonical.get(bone)), solve = (o, q, p) => { const w = world.get(o), up = world.get(o.parent); w.q.copy(q ?? _q.copy(up.q).multiply(o.quaternion)); w.p.copy(p ?? _c.copy(o.position).multiply(up.s).applyQuaternion(up.q).add(up.p)); w.s.copy(up.s).multiply(o.scale); };
  const goals = new Map([...out.keys()].map(k => [k, new Quaternion()])), last = new Map(), hips = new Vector3(), ankles = {left: new Vector3(), right: new Vector3()}, hipsGoal = new Vector3();
  const walk = () => { for (const o of order) { if (o === b.root) continue; const g = goals.get(o); solve(o, g ?? null, o === B.hips ? hipsGoal : null); } };
  for (let f = 0; f <= frames; f++) {
    action.time = times[f]; mixer.update(0); actor.root.updateMatrixWorld(true);
    for (const s of sources) { s.node.matrixWorld.decompose(_a, _q, _b); flip(s.q.copy(a._back).multiply(_q).multiply(s.free)); }
    for (const [from, to] of pairs) turnOf(to, turned(from), goals.get(to)); for (const [p, q, t, to] of blends) turnOf(to, _r.copy(turned(p)).slerp(turned(q), t), goals.get(to));
    // The hips as high over the ankles, and the way as long, as the legs are.
    const by = turned(A.hips), sole = (a.sides.left.ankle.y + a.sides.right.ankle.y) / 2 - a.floor, soleB = (b.sides.left.ankle.y + b.sides.right.ankle.y) / 2 - b.floor; inA(A.hips, hips); hips.y -= a.floor + sole; hips.multiplyScalar(ratio).add(over(_a.copy(a.socket)).multiplyScalar(ratio).sub(b.socket).applyQuaternion(by)); hips.y += b.floor + soleB; hipsGoal.copy(hips).applyQuaternion(b.frame); walk();
    for (const side of SIDES) { // two joints to the place where the ankle was
      const from = other(side), sa = a.sides[from], sb = b.sides[side], U = B[side + 'UpperLeg'], L = B[side + 'LowerLeg'], F = B[side + 'Foot'], goal = ankles[side]; if (A[from + 'Foot'] && !sa.loose) inA(A[from + 'Foot'], goal); else { over(goal.copy(sa.ankle).sub(sa.knee).applyQuaternion(_q.copy(a._back).multiply(actor.twin.get(A[from + 'LowerLeg']).getWorldQuaternion(_r)).multiply(_r.copy(a._rest.place.get(A[from + 'LowerLeg']).turn).invert()).multiply(a.frame))).add(inA(A[from + 'LowerLeg'], _a)); }
      goal.y -= a.floor + (sa.ankle.y - a.floor); goal.multiplyScalar(ratio); goal.y += sb.ankle.y; goal.add(_a.set(sb.hip.x - b.middle.x - b.socket.x - ratio * (mirrored ? -1 : 1) * (sa.hip.x - a.middle.x - a.socket.x), 0, 0).applyQuaternion(by)); goal.applyQuaternion(b.frame);
      const top = world.get(U).p, knee = world.get(L).p, l1 = top.distanceTo(knee), l2 = sb.lower, d = _d.copy(goal).sub(top), far = Math.min(d.length(), (l1 + l2) * .9995); if (far < 1e-6) continue; d.normalize(); const was = _a.copy(knee).sub(top).normalize(), x = Math.min(1, Math.max(-1, (l1 * l1 + far * far - l2 * l2) / (2 * l1 * far)));
      // The knee stays on the side it was on: the bend it has, or else the front of the shin.
      const shin = _b.copy(sb.ankle).sub(sb.knee).applyQuaternion(b.frame).applyQuaternion(_q.copy(goals.get(L)).multiply(_r.copy(b._rest.place.get(L).turn).invert())).normalize(), pole = _n.copy(was).sub(shin); pole.addScaledVector(d, -pole.dot(d)); if (pole.length() < .06) pole.add(_c.copy(b.front).applyQuaternion(_q.copy(goals.get(L)).multiply(_r.copy(b._rest.place.get(L).turn).invert())).multiplyScalar(.12)).addScaledVector(d, -pole.dot(d)); pole.normalize();
      const now = _c.copy(d).multiplyScalar(x).addScaledVector(pole, Math.sqrt(1 - x * x)); goals.get(U).premultiply(_q.setFromUnitVectors(was, now)); const end = _a.copy(d).multiplyScalar(far).addScaledVector(now, -l1).normalize(); goals.get(L).premultiply(_q.setFromUnitVectors(shin, end)); if (sb.loose && F && out.has(F)) lift[side].copy(top).addScaledVector(d, far);
    }
    walk();
    for (const [o, data] of out) { const up = world.get(o.parent), q = _q.copy(up.q).invert().multiply(goals.get(o)).normalize(), before = last.get(o); if (before && before.dot(q) < 0) q.set(-q.x, -q.y, -q.z, -q.w); if (before) before.copy(q); else last.set(o, q.clone()); q.toArray(data.turn, f * 4); if (data.place) { const p = _a.copy(o === B.hips ? hipsGoal : lift[o === B.leftFoot ? 'left' : 'right']).sub(up.p).applyQuaternion(_r.copy(up.q).invert()).divide(up.s); p.toArray(data.place, f * 3); } }
  }
  mixer.stopAllAction(); const made = [], nameOf = o => b.root.getObjectByName(o.name) === o ? o.name : o.uuid, still = (v, n) => { for (let i = n; i < v.length; i++) if (Math.abs(v[i] - v[i % n]) > 1e-6) return false; return true; }, add = (Track, name, v, n) => made.push(still(v, n) ? new Track(name, [0], [...v.slice(0, n)]) : new Track(name, times, v));
  for (const [o, data] of out) { add(QuaternionKeyframeTrack, nameOf(o) + '.quaternion', data.turn, 4); if (data.place) add(VectorKeyframeTrack, nameOf(o) + '.position', data.place, 3); } return new AnimationClip(clip.name, clip.duration, made);
}

/** What a loader gave: {scene, animations}, a model with .animations (FBXLoader), {skeleton, clip} (BVHLoader). Else null. */
export function fileOf(o) {
  if (o?.scene?.isObject3D && Array.isArray(o.animations)) return {root: o.scene, clips: o.animations}; if (o?.isObject3D && Array.isArray(o.animations)) return {root: o, clips: o.animations};
  if (o?.skeleton?.bones?.length && o.clip?.tracks) { let top = o.skeleton.bones[0]; if (!top.parent) { top = new Object3D(); top.add(o.skeleton.bones[0]); } else top = top.parent; return {root: top, clips: [o.clip]}; } return null;
}
const humans = new WeakMap(), done = new WeakMap(), figure = (root, bones) => { if (bones) return new Human(root, {bones}); let h = humans.get(root); if (!h) humans.set(root, h = new Human(root)); return h; };
/**
 * The clips of one file, for another model. from: what the loader gave ({scene, animations}); to: the model.
 * bones: {from: {leftHand: 'name'}, to: {...}} where a bone cannot be found. The same clip for the same kind of model is made once.
 */
export function retarget(from, to, {bones = {}} = {}) {
  const file = fileOf(from) ?? fail('HUMAN_FILE', 'needs the file the clips came in, as the loader gave it ({scene, animations}): without its model nobody knows how it stands'); if (!file.clips.length) fail('HUMAN_CLIP', 'there is no clip in this file'); to = to?.scene ?? to; if (!to?.isObject3D) fail('HUMAN_MODEL', 'the second argument is the model that is to move, e.g. gltf.scene'); if (file.root === to) return [...file.clips];
  for (const k in bones) if (k !== 'from' && k !== 'to') fail('HUMAN_BONES', `bones is {from: {...}, to: {...}}, not '${k}'`); const a = figure(file.root, bones.from), b = figure(to, bones.to);
  return file.clips.map(clip => { let made = done.get(clip); if (!made) done.set(clip, made = new Map()); const key = a.key + '\n>\n' + b.key; if (!made.has(key)) made.set(key, convert(clip, a, b)); return made.get(key); });
}
/** The same clip with left and right changed about, for the model it is made for. */
export function mirror(clip, model, name = clip?.name) {
  if (!clip?.tracks) fail('HUMAN_CLIP', `mirror() needs an AnimationClip, not ${clip}`); model = model?.scene ?? model; if (!model?.isObject3D) fail('HUMAN_MODEL', 'mirror(clip, model): the model the clip moves, e.g. gltf.scene');
  const h = figure(model); let made = done.get(clip); if (!made) done.set(clip, made = new Map()); const key = 'mirror\n' + h.key; if (!made.has(key)) made.set(key, convert(clip, h, h, true)); const m = made.get(key); if (name === m.name) return m; const named = m.clone(); named.name = name; return named;
}

// ---- Several that change bones one after the other in a frame: first a clip, then Body, then Limbs ----
// A mixer writes a bone only when its clip's value changes. So before the next frame's changes everybody gets back what was there before their own.
// entry: {bone, turn, place, madeTurn, madePlace}, one for each who changes a bone.
const changes = new WeakMap(), writers = Symbol();
// A function, a custom world update, or a target attached to this actor
// may inspect rotations between undo and the next pose. Check every step
// because a held object can move from one model to another.
export function independentTarget(model, target) {
  if (!target || target.isVector3) return true;
  if (typeof target === 'function') return false;
  for (let n = target; n; n = n.parent) {
    if (n === model || n.updateWorldMatrix !== Object3D.prototype.updateWorldMatrix || n.updateMatrix !== Object3D.prototype.updateMatrix) return false;
  }
  return true;
}
/** Unwind this writer and those after it, preserving external edits. */
export function undo(entry, replaceTurn = false) {
  const {bone} = entry, list = entry[writers] ?? changes.get(bone);
  if (replaceTurn && list?.length === 1 && list[0] === entry) {
    // The pose solver takes its input directly from entry.turn, then
    // replaces the rotation before returning. No intermediate Euler update.
    list.pop();
    if (!entry.madeTurn || !bone.quaternion.equals(entry.madeTurn)) entry.turn.copy(bone.quaternion);
    if (entry.madePlace && bone.position.equals(entry.madePlace)) bone.position.copy(entry.place);
  } else {
    const i = list ? list.indexOf(entry) : -1;
    if (i >= 0) {
      for (let k = list.length - 1; k >= i; k--) {
        const e = list[k];
        if (e.madeTurn && bone.quaternion.equals(e.madeTurn)) bone.quaternion.copy(e.turn);
        if (e.madePlace && bone.position.equals(e.madePlace)) bone.position.copy(e.place);
      }
      list.length = i;
    }
    entry.turn.copy(bone.quaternion);
  }
  entry.place.copy(bone.position);
  entry.madeTurn = entry.madePlace = null;
}
/** After the change. */
export function did(entry) {
  const {bone} = entry;
  if (!bone.quaternion.equals(entry.turn)) entry.madeTurn = (entry._turn ??= new Quaternion()).copy(bone.quaternion);
  if (!bone.position.equals(entry.place)) entry.madePlace = (entry._place ??= new Vector3()).copy(bone.position);
  if (entry.madeTurn || entry.madePlace) {
    let list = entry[writers] ?? changes.get(bone);
    if (!list) changes.set(bone, list = []);
    entry[writers] = list;
    if (!list.length || !list.includes(entry)) list.push(entry);
  }
}
/** Models whose feet are put on the ground by Body: Limbs then leaves them alone. */
export const walking = new WeakSet();
/** The body in a model, found once. */
export const humanOf = (root, bones) => figure(root, bones);
Human.prototype[Symbol.for('engine.part')] = true;
