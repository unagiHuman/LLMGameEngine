// Taking cover, for brain.js: brains.add(agent, {attack: 14, cover: true}). The places are found by itself: where the floor of navigation.js ends at
// something that hides (what `level` of the Brains says). Not to be imported by a game. Docs: spec/js-brain-v1.md.
import {Vector3} from 'three';

const SIDE = [[1, 0], [0, 1], [-1, 0], [0, -1]], STEP = .5, HIGH = .8, REACH = 16, TRIED = 12, clamp = (v, a, b) => v < a ? a : v > b ? b : v;
const far = (x, z, ox, oz) => Math.sqrt((x - ox) ** 2 + (z - oz) ** 2), eye = new Vector3(), other = new Vector3(), goal = new Vector3(), end = {};

/** The places beside something at least HIGH m high, kept for each tile of the floor until that is made again. */
export class Covers {
  constructor(brains) { this.brains = brains; this.kept = new WeakMap(); this.left = 0; }
  _of(tile) {
    const first = tile.areas[0]?.links, old = this.kept.get(tile); if (old && old.first === first) return old.list; if (this.left <= 0) return null; this.left--;
    const list = [], {nav} = this.brains.crowd, long = 1.5 * nav.settings.radius + .3;
    for (const area of tile.areas) for (let d = 0; d < 4; d++) {
      const flat = d & 1, lo = flat ? area.left : area.back, hi = flat ? area.right : area.front, at = [area.right, area.front, area.left, area.back][d], [nx, nz] = SIDE[d], n = Math.max(1, Math.ceil((hi - lo) / STEP));
      for (let i = 0; i <= n; i++) {
        const p = lo + (hi - lo) * (n === 1 && i === 1 ? 1 : i / n), x = flat ? p : at, z = flat ? at : p; if (area.links.some(l => l.side === d && p >= l.lo - 1e-4 && p <= l.hi + 1e-4) || list.some(c => c.nx === nx && c.nz === nz && Math.abs(c.x - x) < .3 && Math.abs(c.z - z) < .3)) continue;
        const y = nav._height(area, x, z); eye.set(x, y + HIGH, z); if (this.brains.sight.blocked(eye, other.set(x + nx * long, y + HIGH, z + nz * long))) list.push({x, y, z, nx, nz, area});
      }
    }
    this.kept.set(tile, {first, list}); return list;
  }
  /** Those at most `reach` m from a place; null: not all of them are known yet. */
  near(p, reach) { const out = []; let all = true; for (const tile of this.brains.crowd.nav._tiles(p, reach)) { const list = this._of(tile); if (!list) all = false; else for (const c of list) if ((c.x - p.x) ** 2 + (c.z - p.z) ** 2 <= reach * reach) out.push(c); } return all ? out : null; }

  // Whether a body at (x, y, z) is hidden up to `high` from an eye at (ox, oy, oz).
  _hidden(x, y, z, high, o) { const d = far(x, z, o.x, o.z) || 1, sx = (z - o.z) / d * .27, sz = -(x - o.x) / d * .27, {sight} = this.brains; for (const k of [0, 1, -1]) if (!sight.blocked(o, other.set(x + k * sx, y + high, z + k * sz))) return false; return true; }
  /** How b would use a place against somebody at t: {spot, low, peek} or null. */
  use(b, c, t) {
    const {sight, crowd: {nav}} = this.brains, h = b.target.height, o = eye.set(t.x, t.y + .93 * h, t.z), stand = b.eye + .1; if (!this._hidden(c.x, c.y, c.z, b.crouch, o)) return null;
    const sees = (x, y, z) => !sight.blocked(o, other.set(x, y + b.eye, z)); if (sees(c.x, c.y, c.z)) return {spot: [c.x, c.y, c.z], low: 1, peek: null};
    const low = this._hidden(c.x, c.y, c.z, stand, o) ? 0 : 1, ux = -c.nz, uz = c.nx;
    for (const s of [.5, -.5, .8, -.8, 1.15, -1.15]) { const x = c.x + ux * s, z = c.z + uz * s; if (!nav._walk(c.area, c.x, c.z, x, z, false, end)) continue; const y = nav._height(end.area, x, z); const near = s - Math.sign(s) * .18; if (sees(x, y, z) && sees(c.x + ux * near, y, c.z + uz * near)) return {spot: [c.x, c.y, c.z], low, peek: [x, y, z]}; } // an agent stops a little before its goal
    return null;
  }
  /** The best place for b now; null: none, undefined: not known yet. */
  pick(b, t) {
    const all = this.near(b.position, REACH), {data: d, position: p} = b, {nav} = this.brains.crowd; if (!all) return undefined; nav._connect(); const home = b.agent.area?.island, found = [], want = Math.max(Math.min(5, .5 * b.attack), b.attack * (.65 - .1 * (d.moves ?? 0))), been = d.been ?? [];
    const mates = this.brains.list.filter(o => o !== b && o.data.spot), whole = far(p.x, p.z, t.x, t.z) || 1;
    for (const c of all) {
      const l = far(c.x, c.z, t.x, t.z) || 1, w = far(c.x, c.z, p.x, p.z), nx = (t.x - c.x) / l, nz = (t.z - c.z) / l; if (l > .95 * b.attack || l < Math.min(3, .3 * b.attack) || c.nx * nx + c.nz * nz < .3 || home && c.area.island !== home) continue;
      let s = -.35 * Math.abs(l - want) - .8 * w; if (w > 0) { const k = clamp(((t.x - p.x) * (c.x - p.x) + (t.z - p.z) * (c.z - p.z)) / (w * w), 0, 1), near = far(p.x + k * (c.x - p.x), p.z + k * (c.z - p.z), t.x, t.z); if (near < Math.min(3, .6 * whole)) s -= 10; }
      let taken = false; for (const o of mates) { const [x, , z] = o.data.spot; if ((x - c.x) ** 2 + (z - c.z) ** 2 < 1.7) { taken = true; break; } if (o.team === b.team && o.target === b.target) { const m = far(x, z, t.x, t.z) || 1; s -= 4 * Math.max(0, ((x - t.x) * -nx + (z - t.z) * -nz) / m - .8) / .2; } } if (taken) continue; // from another side than the others
      for (let i = 0; i < been.length; i += 2) if ((been[i] - c.x) ** 2 + (been[i + 1] - c.z) ** 2 < 2.3) s -= 7; found.push({c, s});
    }
    found.sort((a, b) => b.s - a.s); const from = d.tried ?? 0; for (const {c} of found.slice(from, from + TRIED)) { const u = this.use(b, c, t); if (u) { delete d.tried; return u; } }
    if (from + TRIED < found.length) { d.tried = from + TRIED; return undefined; } delete d.tried; return null;
  }
}

const cell = b => b.squad?.members ?? [b], out = b => b.state === 'cover' && (b.data.phase === 'out' || b.data.phase === 'shoot' && !!b.data.spot), moves = b => b.state === 'cover' && (b.data.phase === 'find' || b.data.phase === 'run');
const count = (list, f, but) => { let n = 0; for (const o of list) if (o !== but && f(o)) n++; return n; };
/** Whether one of its own stands in the line of fire. */
const inWay = (b, t) => {
  const p = b.position, dx = t.x - p.x, dy = t.y - p.y, dz = t.z - p.z, l = dx * dx + dz * dz || 1;
  return b.brains.list.some(o => { if (o === b || o.team !== b.team) return false; const x = o.position.x - p.x, z = o.position.z - p.z, k = (x * dx + z * dz) / l; return k > 0 && k < 1 && (x - k * dx) ** 2 + (z - k * dz) ** 2 < .2 && Math.abs(o.position.y - p.y - k * dy) < 1.5; });
};
const phase = (b, name) => { const {data: d} = b; d.phase = name; d.at = b.time; delete d.aim; b.agent.facing = null; };

/** The state of a Brain with `cover`: finds a place, hides, comes out to shoot, goes on to another place. */
export const cover = {
  enter(b) { b.interest = null; b.stand(); Object.assign(b.data, {phase: 'find', at: 0, low: 0, peeks: 0, moves: 0, blind: 0, none: 0, stay: 2}); },
  update(b, dt) {
    if (b.react() === 'flee') return 'flee'; const {data: d, target: t, brains, last} = b, k = t && b.known.get(t); if (!k) return 'patrol';
    const since = b.time - d.at, close = b.sees && far(b.position.x, b.position.z, last.x, last.z) < 2.5, random = () => brains.random(), group = cell(b), few = () => count(group, moves, b) < Math.max(1, Math.floor(group.length / 2));
    const drop = () => { if (d.spot) { (d.been ??= []).push(d.spot[0], d.spot[2]); if (d.been.length > 4) d.been.splice(0, 2); } delete d.spot; delete d.peek; }, search = () => { drop(); d.low = 0; delete d.goal; phase(b, 'find'); };
    if (d.phase === 'find') {
      b.face(last, dt); if (d.next > b.time || !brains._may()) return; const u = brains.covers.pick(b, last); if (u === undefined) return;
      if (u) { d.spot = u.spot; d.hide = u.low; if (u.peek) d.peek = u.peek; d.none = 0; d.moves++; d.peeks = d.blind = 0; d.stay = 2 + Math.floor(3 * random()); phase(b, 'run'); b.walkTo(goal.fromArray(u.spot), b.fast); return; }
      d.none++; d.next = b.time + .6; if (!b.sees && k.ago > b.memory || far(b.position.x, b.position.z, last.x, last.z) > b.attack) { b.bare = 1.5; return 'chase'; } phase(b, 'shoot'); return; // nothing to hide behind: from where it stands
    }
    if (d.phase === 'run') {
      if (close) { drop(); b.stand(); phase(b, 'shoot'); return; }
      if (since > 10 || b.there && since > .1) { if (far(b.position.x, b.position.z, d.spot[0], d.spot[2]) > .5) { search(); return; } b.stand(); phase(b, 'hide'); d.until = b.time + .3 + .5 * random(); d.low = d.hide; return; }
      if (since > (d.check ?? .4)) { d.check = since + .4; eye.set(last.x, last.y + .93 * t.height, last.z); if (!brains.covers._hidden(d.spot[0], d.spot[1], d.spot[2], b.crouch, eye)) { delete d.check; search(); } } return;
    }
    if (d.phase === 'hide') {
      b.face(last, dt); d.low = d.hide; if (b.sees && since > .35) { if ((d.open = (d.open ?? 0) + dt) > .25) { delete d.open; if (close) { drop(); phase(b, 'shoot'); d.low = 0; } else search(); return; } } else delete d.open; // somebody has come round it
      // Nothing to be seen from here: another place while a mate sees the target, else after it.
      if (d.blind > 1) { if (k.ago > b.memory) return 'chase'; if (few()) { search(); return; } } if (b.time < d.until || b.pressed > 0) return;
      if (d.peeks >= d.stay && few()) { search(); return; }
      if (!b.squad || count(group, out, b) < b.squad.attackers) { d.low = 0; phase(b, 'out'); if (d.peek) b.walkTo(goal.fromArray(d.peek), b.hurry); } return;
    }
    if (d.phase === 'out') { b.agent.facing = last; if (d.peek ? b.there && since > .1 || since > 2 : b.low < .1) { b.stand(); phase(b, 'shoot'); } else if (!d.peek) b.face(last, dt); if (b.pressed > 0) back(b); return; }
    if (d.phase === 'shoot') {
      const faces = b.face(last, dt), sees = b.sees && b.low < .3 && far(b.position.x, b.position.z, last.x, last.z) <= 1.05 * b.attack; if (d.spot && b.pressed > 0) { back(b); return; } if (sees) { d.blind = 0; d.look = b.time; } else delete d.aim;
      if (!sees && b.time - Math.max(d.at, d.look ?? 0) > 1.4) { delete d.shots; delete d.look; if (!d.spot) { b.bare = 1.5; return 'chase'; } d.blind++; back(b); return; }
      if (!sees || !faces || b.hit > 0) return; d.aim ??= b.time; if (d.shots === undefined && b.time - d.aim < b.before || inWay(b, last)) return;
      d.shots = (d.shots ?? 0) + 1; b.hit = b.every; b.onAttack?.(t); if (d.phase !== 'shoot' || d.shots < b.burst) return; delete d.shots; delete d.look; if (d.spot) back(b); else { d.next = 0; search(); } return;
    }
    if (b.there && since > .1 || since > 2) { b.stand(); phase(b, 'hide'); d.peeks++; d.until = b.time + .7 + 1.1 * random(); } // back
    else if (!d.peek) b.face(last, dt);
  },
  leave(b) { b.agent.facing = null; b.agent.halt(); b.agent.speed = b.walk; },
};
const back = b => { const {data: d} = b; delete d.shots; phase(b, 'back'); d.low = d.hide; if (d.peek) { b.agent.facing = b.last; b.walkTo(goal.fromArray(d.spot), b.fast); } };
