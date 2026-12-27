// The camera behind somebody: it follows, is turned with mouse, finger or gamepad, never stands in a wall and keeps the body in sight.
//   import {FollowCamera} from '../js/engine/follow.js';
//   const follow = new FollowCamera(camera, hero, {element: renderer.domElement});   // hero: a Character. Anything else that moves: {level} too
//   each frame:   hero.update(seconds, {...follow.way(right, ahead), run});   follow.update(seconds);   // then Shake, Cutscene, render
//   follow.aim = true;   follow.look(100).point;   follow.lock(enemy);
// Plain three.js: it writes camera.position, camera.quaternion and, while aiming, camera.fov.
import {Box3, MathUtils, Raycaster, Vector3} from 'three';
import {Character, Ground} from './character.js';

const fail = (code, text) => { const e = new Error(`${code}: ${text}`); e.code = code; throw e; };
const {clamp, lerp} = MathUtils, near = (dt, time) => 1 - Math.exp(-dt / time), wrap = a => Math.atan2(Math.sin(a), Math.cos(a)), UP = new Vector3(0, 1, 0);
const _a = new Vector3(), _b = new Vector3(), _q = new Vector3(), _back = new Vector3(), _right = new Vector3(), _up = new Vector3(), _cam = new Vector3(), _feet = new Vector3(), _far = new Vector3(), _next = new Vector3(), _from = new Vector3(), _start = new Vector3(), _way = new Vector3(), _u = new Vector3(), _w = new Vector3(), _ray = new Raycaster();
const OPTIONS = {element: null, level: null, physics: null, distance: null, nearest: null, farthest: null, height: null, shoulder: 0, aimDistance: null, aimShoulder: null, aimFov: null, up: -.6, down: 1.3, speed: 1, invert: false, lock: true, stick: .45, behind: 1.2, hide: true};
const LENGTHS = ['distance', 'nearest', 'farthest', 'height', 'aimDistance'], NUMBERS = ['shoulder', 'aimShoulder', 'aimFov', 'up', 'down', 'speed', 'stick', 'behind'];

export class FollowCamera {
  /**
   * camera: a PerspectiveCamera. target: a Character, or an Object3D that something else moves (a car, a ball), then with level: what the camera must not go through.
   * element: usually renderer.domElement, for mouse, wheel and fingers; without it only the gamepad and turn(). distance, height (of the place looked at, over the feet), shoulder (to the right): metres, by default from the size of the target.
   */
  constructor(camera, target, options = {}) {
    if (!camera?.isPerspectiveCamera) fail('FOLLOW_CAMERA', 'the first argument is a PerspectiveCamera: new FollowCamera(camera, hero, {element: renderer.domElement})');
    if (options?.addEventListener && !Object.hasOwn(options, 'element')) fail('FOLLOW_SETTING', 'give the canvas by name: {element: renderer.domElement}'); if (options === null || typeof options !== 'object') fail('FOLLOW_SETTING', 'needs an object with settings');
    for (const k in options) if (!(k in OPTIONS)) fail('FOLLOW_SETTING', `there is no '${k}'. There are: ${Object.keys(OPTIONS).join(', ')}`); const o = {...OPTIONS, ...options};
    for (const k of [...LENGTHS, ...NUMBERS]) if (o[k] !== null && (!Number.isFinite(o[k]) || (LENGTHS.includes(k) && o[k] < 0))) fail('FOLLOW_SETTING', `${k} is a number${LENGTHS.includes(k) ? ' from 0' : ''}, not ${o[k]}`); if (o.up > o.down) fail('FOLLOW_SETTING', 'up is the lowest place of the camera (radians, below 0: it looks up) and must be less than down');
    if (o.element !== null && !o.element?.addEventListener) fail('FOLLOW_SETTING', 'element is an element of the page: renderer.domElement');
    this.camera = camera; this.character = target instanceof Character ? target : null; this.object = this.character?.object ?? target; if (!this.object?.isObject3D) fail('FOLLOW_TARGET', 'the second argument is a Character or an Object3D');
    this.world = this.character?.world ?? null; if (!this.world && (o.level !== null || o.physics)) { const level = o.level === null ? [] : [o.level].flat(); if (!level.every(l => l?.isObject3D)) fail('FOLLOW_LEVEL', 'level is a group, a mesh, the scene, or a list of them'); this.world = new Ground(level, o.physics); this.world.ignored.add(this.object); if (o.physics) this._own = true; } else if (this.character && o.level !== null) fail('FOLLOW_LEVEL', 'a Character has its level already: leave level out');
    if (this.character) this.tall = this.character._tall; else { this.object.updateWorldMatrix(true, true); const box = new Box3().setFromObject(this.object), size = box.getSize(_a); this.tall = box.isEmpty() ? 1.7 : Math.max(size.y, Math.max(size.x, size.z) * .6); this._mid = box.isEmpty() ? 0 : box.min.y - this.object.getWorldPosition(_b).y; }
    const s = this.scale = this.tall / 1.7;
    /** All of these can be changed at any time; the camera goes there smoothly. */
    this.distance = o.distance ?? 4.2 * s; this.nearest = o.nearest ?? Math.min(this.distance, 1.6 * s); this.farthest = o.farthest ?? Math.max(this.distance, 8 * s); this.height = o.height ?? .86 * this.tall; this.shoulder = o.shoulder; this.aimDistance = o.aimDistance ?? Math.min(this.distance, 1.9 * s); this.aimShoulder = o.aimShoulder ?? .5 * s; this.fov = camera.fov; this.aimFov = o.aimFov ?? camera.fov * .75;
    this.up = o.up; this.down = o.down; this.speed = o.speed; this.invert = !!o.invert; this.stick = o.stick; this.behind = o.behind; this.hide = !!o.hide;
    /** true while the player aims: nearer, over the shoulder; a Character then keeps its face to where the camera looks. */
    this.aim = false; /** false: no input is taken (a menu); it follows all the same. */ this.enabled = true; this.element = null; this.locked = null;
    this.pitch = .3; this.yaw = 0; this.aiming = 0; this.room = this.distance; this.at = new Vector3(); this._was = new Vector3(); this._goes = new Vector3(); this._side = this._beside = this.shoulder; this._far = this._long = this.distance; this._dip = this._spin = this._yaw = 0; this._high = this.height; this._mouse = false; this._turn = null; this._hidden = new Map(); this._seenAt = -1; this._wide = new Box3(); this._some = []; this._undo = [];
    if (o.element) this._listen(o.element, !!o.lock); this.cut();
  }
  /** Which way the camera looks over the ground, as hero.heading. */
  get heading() { return wrap(this.yaw + Math.PI); }
  /** Keys or a stick, as the camera sees it, to a way over the ground {x, z} no longer than 1: hero.update(seconds, {...follow.way(right, ahead)}). */
  way(right, ahead) { if (!Number.isFinite(right) || !Number.isFinite(ahead)) fail('FOLLOW_INPUT', `way(right, ahead) needs two numbers from -1 to 1, not ${right}, ${ahead}`); const l = Math.max(1, Math.hypot(right, ahead)), s = Math.sin(this.yaw) / l, c = Math.cos(this.yaw) / l; return {x: right * c - ahead * s, z: -right * s - ahead * c}; }
  /** Radians to the right and down, for input of your own. */
  turn(right, down) { if (!Number.isFinite(right) || !Number.isFinite(down)) fail('FOLLOW_INPUT', `turn(right, down) needs two numbers (radians), not ${right}, ${down}`); this.yaw = wrap(this.yaw - right); this.pitch = clamp(this.pitch + down, this.up, this.down); return this; }
  /** At once behind the target (after a jump to another place; a jump of more than 3 m is noticed without it). heading: where to look instead of where he looks. */
  cut(heading = null, pitch = this.pitch) { if (heading === null) { if (this.character) heading = this.character.heading; else { const e = (this.object.updateWorldMatrix(true, false), this.object.matrixWorld.elements); heading = Math.atan2(e[8], e[10]); } } if (!Number.isFinite(heading) || !Number.isFinite(pitch)) fail('FOLLOW_INPUT', 'cut(heading, pitch) needs numbers (radians)'); this.yaw = wrap(heading + Math.PI); this.pitch = clamp(pitch, this.up, this.down); this._fresh = true; return this.update(0); }
  /** The camera turns so that this Object3D stays in the picture, and a Character faces it. null: free again. */
  lock(object) { if (object !== null && !object?.isObject3D) fail('FOLLOW_TARGET', 'lock() needs an Object3D, or null to be free again'); this.locked = object; return this; }
  /**
   * What the middle of the picture points at, for bullets and marks: {point, distance, object, hit}. far: metres. objects: people and other things that can be hit besides the level.
   * Shoot from the hand to `point`, not along the camera: that is what the player sees under the cross.
   */
  look(far = 100, objects = []) {
    if (!Number.isFinite(far) || far <= 0) fail('FOLLOW_INPUT', `look(far): far is a number over 0, not ${far}`); const c = this.camera; c.updateWorldMatrix(true, false); const from = new Vector3().setFromMatrixPosition(c.matrixWorld), way = c.getWorldDirection(new Vector3()), skip = Math.max(0, _a.copy(this.at).sub(from).dot(way)); from.addScaledVector(way, skip); // not what is between the camera and the body
    const point = from.clone().addScaledVector(way, far), hit = this.world && this._with(() => this.world.ray(from, point, null, true)); let distance = hit ? hit.t * far : far, object = null; if (objects.length) { _ray.set(from, way); _ray.near = 0; _ray.far = distance; _ray.camera = c; const h = _ray.intersectObjects(objects, true)[0]; if (h) { distance = h.distance; object = h.object; } }
    return {point: from.addScaledVector(way, distance), distance: distance + skip, object, hit: !!(hit || object)};
  }
  /** After the target has moved, before Shake, Cutscene and the picture. */
  update(seconds) {
    if (!Number.isFinite(seconds) || seconds < 0) fail('FOLLOW_INPUT', `update(seconds): seconds is a number from 0, not ${seconds}`); const dt = Math.min(seconds, .1), hero = this.character, s = this.scale, c = this.camera; if (this.enabled) this._pad(dt); if (this.locked && !this.locked.parent) this.locked = null;
    if (this.world && !hero) { this.world.look(this); } const feet = hero ? _feet.copy(hero.position) : this.object.getWorldPosition(_feet); if (!hero) feet.y += this._mid;
    const fresh = this._fresh || feet.distanceTo(this._was) > 3 * s + 60 * dt * s; this._fresh = false; if (fresh) { this.at.copy(feet); this._goes.set(0, 0, 0); } else if (dt > 0) this._goes.lerp(_a.copy(feet).sub(this._was).divideScalar(dt), near(dt, .1)); this._was.copy(feet);
    // Steps do not shake the picture; a long fall does not leave it behind.
    this.at.x = feet.x; this.at.z = feet.z; this.at.y = clamp(lerp(this.at.y, feet.y, near(dt, .07)), feet.y - .6 * s, feet.y + .6 * s);
    const aim = this.aim && !(hero?.doing), k = fresh ? 1 : near(dt, .09); this.aiming = lerp(this.aiming, aim ? 1 : 0, k); if (this.aiming < 1e-4) this.aiming = 0; const a = this.aiming;
    const low = hero ? hero.settings.height / this.tall : 1; this._high = lerp(this._high, this.height * low, k); const hand = Math.sign(this.shoulder) || Math.sign(this.aimShoulder) || 1; this._beside = lerp(this._beside, this.locked ? hand * Math.max(.5 * s, Math.abs(this.shoulder)) : this.shoulder, fresh ? 1 : near(dt, .15)); this._long = lerp(this._long, this.distance, k); this._side = lerp(this._beside, Math.abs(this.aimShoulder) * hand, a); this._far = lerp(this._long, Math.min(this.distance, this.aimDistance), a);
    this._steer(dt, aim); this._aim(this.pitch); if (fresh) this._spin = 0; else if (dt > 0) this._spin = lerp(this._spin, wrap(this.yaw - this._yaw) / dt, near(dt, .08)); this._yaw = this.yaw;
    // The place looked at: over the shoulder, as far as there is room beside him.
    const eye = _q.copy(this.at); eye.y += this._high; const first = this._far < .05 * s; if (first) { this._side = 0; eye.y = this.at.y + .93 * this.tall * low; }
    this._with(() => {
      const skin = this._skin = Math.max(.12 * s, 1.3 * c.near * Math.hypot(1, Math.tan(c.fov * Math.PI / 360) * Math.hypot(1, c.aspect))); if (this._side) { const d = Math.sign(this._side), hit = this._ray(eye, _a.copy(eye).addScaledVector(_right, this._side + d * skin)); eye.addScaledVector(_right, hit ? d * Math.max(0, hit.t * (Math.abs(this._side) + skin) - skin) : this._side); }
      // Where he will be in a moment, and how the view will have turned: what comes in the way there is met slowly.
      let dip = 0, soon = Infinity; if (!first && this.world) {
        dip = this._duck(eye, this.yaw); if (!fresh && (this._goes.lengthSq() > .01 * s * s || Math.abs(this._spin) > .05)) for (const t of [.12, .24, .36]) {
          const to = _next.copy(eye).addScaledVector(this._goes, t), h = this._ray(eye, to); if (h) to.copy(eye).addScaledVector(this._goes, t * h.t * .8); const yaw = this.yaw + clamp(this._spin * t, -.8, .8), d = this._duck(to, yaw); dip = Math.max(dip, d); this._aim(Math.max(Math.min(this.pitch, .06), this.pitch - Math.max(d, this._dip)), yaw); soon = Math.min(soon, this._room(to, this._far)[0] + .5 * s * t);
        }
        this._dip = fresh ? dip : lerp(this._dip, dip, near(dt, dip > this._dip ? .1 : .35)); this._aim(this.pitch - Math.min(this._dip, Math.max(0, this.pitch - .06)));
      }
      const [hard, want] = first ? [0, 0] : this._room(eye, this._far), go = Math.min(want, Math.max(soon, Math.min(want, 1 * s))); this.room = fresh ? want : Math.min(hard, lerp(this.room, go, near(dt, go < this.room ? .09 : .35)));
      for (let i = 0; i < 8 && this.room > 0 && this._cut(eye); i++) this.room = Math.max(0, this.room - .6 * skin);
      _cam.copy(eye).addScaledVector(_back, this.room); this._wet(eye, s);
    });
    if (c.parent) { c.parent.updateWorldMatrix(true, false); c.parent.worldToLocal(c.position.copy(_cam)); } else c.position.copy(_cam); c.up.copy(UP); if (this.room < 1e-3) _a.copy(_cam).sub(_back); else _a.copy(eye); c.lookAt(_a);
    const fov = lerp(this.fov, this.aimFov, a); if (a > 0 || this._zoomed) { if (Math.abs(c.fov - fov) > 1e-6) { c.fov = fov; c.updateProjectionMatrix(); } this._zoomed = a > 0; }
    this._vanish(feet, s); return this;
  }
  dispose() { for (const f of this._undo.splice(0)) f(); this._face(false); this._show(); this.element = null; if (this._zoomed) { this.camera.fov = this.fov; this.camera.updateProjectionMatrix(); this._zoomed = false; } }

  // -------------------------------------------------------------- turning
  _steer(dt, aim) {
    const hero = this.character, v = this._goes, speed = Math.hypot(v.x, v.z), face = (aim || this.locked) && !(hero?.doing) && !hero?.holding; let to = this.heading;
    if (this.locked) { this.locked.getWorldPosition(_a).sub(this.at); if (Math.hypot(_a.x, _a.z) > .3 * this.scale) { to = Math.atan2(_a.x, _a.z); this.yaw = wrap(this.yaw + wrap(to + Math.PI + (aim ? 0 : .13 * Math.sign(this._beside)) - this.yaw) * near(dt, .14)); this.pitch = lerp(this.pitch, clamp(.24 - Math.atan2(_a.y, Math.hypot(_a.x, _a.z)) * .6, this.up, this.down), near(dt, .25)); } }
    else if (this.behind > 0 && !this._mouse && !aim) { // slowly behind him, not when he comes towards the camera; a mouse does it better itself
      const doing = hero?.doing, wall = doing === 'climb' || doing === 'hang' || doing === 'mount', go = wall ? hero.heading : speed > .3 * this.scale ? Math.atan2(v.x, v.z) : null; if (go !== null) { const off = wrap(go + Math.PI - this.yaw); this.yaw = wrap(this.yaw + (wall ? off * near(dt, .5 / this.behind) : Math.sin(off) * this.behind * Math.min(1, speed / (3 * this.scale)) * dt)); }
    }
    this._face(!!hero && face); if (hero && face) hero.heading = wrap(hero.heading + wrap(to - hero.heading) * near(dt, .06));
  }
  /** While he faces where the camera looks he does not turn to where he walks. */
  _face(on) { const s = this.character?.settings; if (!s) return; if (on && this._turn === null) { this._turn = s.turn; s.turn = 0; } else if (!on && this._turn !== null) { s.turn = this._turn; this._turn = null; } }

  // -------------------------------------------------------------- walls
  _with(call) { const w = this.world; if (!w) return call(); const was = w.who; w.who = this; try { return call(); } finally { w.who = was; } }
  _ray(from, to) { return this.world?.ray(from, to, null, true) ?? null; }
  /** How far from a place towards another the first thing is that hides something; Infinity: none. What is thin (a post, a rail, a rung: free on both sides of it, or over and under it) does not count. */
  _wall(from, to) {
    const way = _way.copy(to).sub(from), long = way.length(), s = this.scale; if (long < 1e-6) return Infinity; way.divideScalar(long); let gone = 0;
    for (let i = 0; i < 6; i++) {
      const h = this._ray(_start.copy(from).addScaledVector(way, gone), to); if (!h) return Infinity; const at = gone + h.t * (long - gone), free = (axis, by) => !this._ray(_u.copy(from).addScaledVector(way, Math.max(0, at - .3 * s)).addScaledVector(axis, by * s), _w.copy(from).addScaledVector(way, Math.min(long, at + .3 * s)).addScaledVector(axis, by * s));
      const ends = axis => { _u.copy(from).addScaledVector(way, at + .02 * s).addScaledVector(axis, -.3 * s); _w.copy(_u).addScaledVector(axis, .6 * s); const p = this._ray(_u, _w), q = this._ray(_w, _u); return !p || !q || 1 - q.t - p.t > 1e-4; }; // two sides, not one with the inside of a thick thing behind it
      if (!((free(_right, .3) && free(_right, -.3) && ends(_right)) || (free(_up, .3) && free(_up, -.3) && ends(_up)))) return at; gone = at + .02 * s; if (gone >= long) return Infinity;
    }
    return Infinity;
  }
  /** [as far as it can be at all, as far as it should be]. What is thin may stand between; a wall and its corner may not. */
  _room(eye, far) {
    if (!this.world) return [far, far]; const s = this.scale, skin = this._skin, cam = _b, over = skin + .05 * s; let hard = far;
    const d = this._wall(eye, _far.copy(eye).addScaledVector(_back, far + over)); if (d < Infinity) hard = Math.max(0, d - over);
    // Its own corners must not cut into anything where it stands.
    for (let i = 0; i < 4 && hard > 0; i++) { const x = i & 1 ? 1 : -1, y = i & 2 ? 1 : -1; cam.copy(eye).addScaledVector(_back, hard); _a.copy(cam).addScaledVector(_right, x * skin * .8).addScaledVector(_up, y * skin * .6); const h = this._ray(_cam.copy(eye).addScaledVector(_right, x * skin * .2).addScaledVector(_up, y * skin * .2), _a); if (h && (h.t * hard > hard - 4 * over || this._ray(cam, _a))) hard = Math.max(0, h.t * hard - .02 * s); }
    // Half hidden by a corner: nearer, until both shoulders are seen (a low wall may hide the legs); not nearer than 1.5 m, there the head is enough.
    const least = Math.min(hard, 1.5 * s), sees = (right, up) => this._wall(_from.copy(eye).addScaledVector(_right, right * s).addScaledVector(UP, up * s), cam) === Infinity, good = d => { cam.copy(eye).addScaledVector(_back, d); return sees(-.22, -.25) && sees(.22, -.25) && sees(0, .2); };
    if (hard <= least || good(hard)) return [hard, hard]; let lo = least, hi = hard; for (let i = 0; i < 6; i++) { const m = (lo + hi) / 2; if (good(m)) lo = m; else hi = m; } return [hard, lo];
  }
  /** Whether something reaches between the camera and the picture's corners there (the top of a wall just under it). */
  _cut(eye) {
    if (!this.world) return false; const c = this.camera, n = c.near * 1.05, y = n * Math.tan(c.fov * Math.PI / 360) / c.zoom, x = y * c.aspect; _cam.copy(eye).addScaledVector(_back, this.room); for (let i = 0; i < 4; i++) if (this._ray(_cam, _a.copy(_cam).addScaledVector(_back, -n).addScaledVector(_right, i & 1 ? x : -x).addScaledVector(_up, i & 2 ? y : -y))) return true; return false;
  }
  _aim(pitch, yaw = this.yaw) { const flat = Math.cos(pitch); _right.set(Math.cos(yaw), 0, -Math.sin(yaw)); _back.set(Math.sin(yaw) * flat, Math.sin(pitch), Math.cos(yaw) * flat); _up.crossVectors(_back, _right); }
  /** Under a roof the camera goes lower rather than nearer, as little as is needed. */
  _duck(eye, yaw) {
    this._aim(this.pitch, yaw); const least = Math.min(this.pitch, .06); if (this.pitch <= least) return 0; const roof = this._ray(eye, _far.copy(eye).addScaledVector(_back, this._far + this._skin)) ?? this._ray(_a.copy(eye).addScaledVector(UP, .22 * this.scale), _far); if (!(roof?.n.y < -.3)) return 0;
    let dip = 0, best = this._room(eye, this._far)[1]; for (let p = this.pitch - .08; best < .85 * this._far; p -= .08) { const q = Math.max(least, p); this._aim(q, yaw); const d = this._room(eye, this._far)[1]; if (d > best + .05 * this.scale) { best = d; dip = this.pitch - q; } if (q === least) break; } return dip;
  }
  /** Above the water with him, or under it with him: never half in it. */
  _wet(eye, s) {
    const w = this.world; if (!w?.waters.length) return; const h = w.water(_cam.x, _cam.z, _cam.y); if (h === -Infinity) return; const m = Math.max(.15 * s, this._skin * 1.2), hero = this.character, under = hero ? !!hero.values.under : eye.y < h;
    if (under) { if (_cam.y > h - m) _cam.y = h - m; if (eye.y > h - m) eye.y = Math.min(eye.y, h - m * .5); } else { if (_cam.y < h + m) _cam.y = h + m; if (eye.y < h + m) eye.y = h + m * .5; }
  }

  // -------------------------------------------------------------- too near to be seen
  /** With the camera in or right behind his head only his shadow (and his mirror image) stays. */
  _vanish(feet, s) {
    const hero = this.character, tall = hero ? hero.settings.height : this.tall, r = (hero ? hero.settings.radius : .3 * s) + this.camera.near, y = clamp(_cam.y, feet.y + r, Math.max(feet.y + r, feet.y + tall - r * .5)), on = this.hide && Math.hypot(_cam.x - feet.x, _cam.y - y, _cam.z - feet.z) < r + .12 * s;
    if (!on) { this._show(); return; } const camera = this.camera;
    this.object.traverse(o => { if (!o.material || this._hidden.has(o)) return; const before = o.onBeforeRender, after = o.onAfterRender, own = [Object.hasOwn(o, 'onBeforeRender'), Object.hasOwn(o, 'onAfterRender')], was = {on: false, color: true, depth: true};
      const a = function (r, scene, c, g, m, group) { before.call(this, r, scene, c, g, m, group); if (c === camera && m) { was.on = true; was.color = m.colorWrite; was.depth = m.depthWrite; m.colorWrite = m.depthWrite = false; } }, b = function (r, scene, c, g, m, group) { if (was.on) { m.colorWrite = was.color; m.depthWrite = was.depth; was.on = false; } after.call(this, r, scene, c, g, m, group); };
      o.onBeforeRender = a; o.onAfterRender = b; this._hidden.set(o, () => { if (o.onBeforeRender === a) { if (own[0]) o.onBeforeRender = before; else delete o.onBeforeRender; } if (o.onAfterRender === b) { if (own[1]) o.onAfterRender = after; else delete o.onAfterRender; } }); });
  }
  _show() { if (this._hidden.size) { for (const back of this._hidden.values()) back(); this._hidden.clear(); } }

  // -------------------------------------------------------------- mouse, wheel, fingers, gamepad
  _by(x, y, mouse) { if (!this.enabled) return; if (mouse) this._mouse = true; const zoom = Math.tan(this.camera.fov * Math.PI / 360) / Math.tan(this.fov * Math.PI / 360) * this.speed; this.turn(x * zoom, y * zoom * (this.invert ? -1 : 1)); }
  _listen(element, lock) {
    this.element = element; const page = element.ownerDocument ?? document, on = (o, type, call, options) => { o.addEventListener(type, call, options); this._undo.push(() => o.removeEventListener(type, call, options)); }; let held = false, finger = null, last = '';
    if (element.style) { const was = element.style.touchAction; element.style.touchAction = 'none'; this._undo.push(() => { element.style.touchAction = was; }); }
    on(element, 'pointerdown', e => { last = e.pointerType; if (e.pointerType !== 'touch') { held = true; return; } const box = element.getBoundingClientRect(); if (!finger && (e.clientX - box.left) / box.width >= this.stick) finger = {id: e.pointerId, x: e.clientX, y: e.clientY}; });
    on(element, 'click', async () => { if (!lock || !this.enabled || last === 'touch' || page.pointerLockElement) return; try { await element.requestPointerLock?.(); } catch { /* refused in some frames of other sites: a held button turns the view */ } });
    on(page, 'mousemove', e => { if (page.pointerLockElement === element || (held && e.buttons)) this._by(e.movementX * .0025, e.movementY * .0025, true); });
    on(page, 'pointermove', e => { if (finger?.id !== e.pointerId) return; const x = e.clientX - finger.x, y = e.clientY - finger.y; finger.x = e.clientX; finger.y = e.clientY; this._by(x * .006, y * .006, false); });
    for (const type of ['pointerup', 'pointercancel']) on(page, type, e => { if (finger?.id === e.pointerId) finger = null; if (e.pointerType !== 'touch') held = false; });
    on(page.defaultView ?? globalThis, 'blur', () => { finger = null; held = false; });
    on(element, 'wheel', e => { if (!this.enabled || !this.distance) return; e.preventDefault(); this.distance = clamp(this.distance * Math.exp(clamp(e.deltaY * (e.deltaMode === 1 ? 33 : 1), -300, 300) * .001), this.nearest, this.farthest); }, {passive: false});
  }
  _pad(dt) {
    let pad = null; try { pad = [...globalThis.navigator?.getGamepads?.() ?? []].find(p => p?.mapping === 'standard' && p.axes.length >= 4); } catch { /* refused in a frame of another site */ } if (!pad) return;
    const [, , x, y] = pad.axes, l = Math.hypot(x, y); if (l < .15) return; const k = Math.min(1, (l - .15) / .8) ** 1.6 / l; this._mouse = false; this._by(x * k * 3.2 * dt, y * k * 2.2 * dt, false);
  }
}
