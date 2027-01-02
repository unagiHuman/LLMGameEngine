// How sticks, stones and a cut of meat stand, lean, slip and fall. There are no recipes here: only weight, touch,
// friction, vines that slip under too much load, and earth that gives way. Position based, in many small steps.
// Metres, kilograms, seconds. The earth is y = 0.
type Grain = { x: Vec; q: Vec; v: Vec; w: number; rest?: Vec };
/** A place on a rod, 0..1 from its foot; on a stone or the meat both ends are the same grain. */
type Hold = { rod: FreeRod; s: number };
type FreeKind = 'stick' | 'fork' | 'stone' | 'meat';

class FreeRod {
  constructor(readonly body: FreeBody, readonly a: Grain, readonly b: Grain, public r: number, public long: number) {}
  /** A long cut of meat never turns, it only moves: from its grain to the two ends of its thick part. */
  span?: [Vec, Vec];
  static ends(r: FreeRod): [Vec, Vec] { return r.span ? [add(r.a.x, r.span[0]), add(r.b.x, r.span[1])] : [r.a.x, r.b.x]; }
  /** Where it touches, which for a long cut is not at its grain. */
  skin(s: number): Vec { return this.span ? blend(...FreeRod.ends(this), s) : this.at(s); }
  at(s: number): Vec { return blend(this.a.x, this.b.x, s); }
  moved(s: number): Vec { return sub(this.at(s), this.before(s)); }
  before(s: number): Vec { return blend(this.a.q, this.b.q, s); }
  ease(s: number) { return this.a === this.b ? this.a.w : (1 - s) ** 2 * this.a.w + s * s * this.b.w; }
  push(s: number, n: Vec, by: number) {
    const { a, b } = this, p = this.a === this.b ? by * a.w : by * (1 - s) * a.w, q = this.a === this.b ? 0 : by * s * b.w;
    for (let k = 0; k < 3; k++) { a.x[k] += n[k] * p; if (q) b.x[k] += n[k] * q; }
  }
  /** Moves it without giving it speed. */
  shift(s: number, n: Vec, by: number) {
    if (!by) return;
    const { a, b } = this, p = a === b ? by * a.w : by * (1 - s) * a.w, q = a === b ? 0 : by * s * b.w;
    for (let k = 0; k < 3; k++) { a.x[k] += n[k] * p; a.q[k] += n[k] * p; if (q) { b.x[k] += n[k] * q; b.q[k] += n[k] * q; } }
  }
  get way(): Vec { return unit(sub(this.b.x, this.a.x)); }
}

class FreeBody {
  readonly grains: Grain[] = [];
  readonly rods: FreeRod[] = [];
  /** How pointed the two ends are, 0..1. */
  sharp: [number, number] = [0, 0];
  /** Driven into the earth: which end, how deep, and where it enters. */
  plant?: { end: 0 | 1; depth: number; tip: Vec; top: Vec; load: number };
  /** The meat hangs on this. */
  string?: { on: Hold; long: number; tip?: boolean };
  cooked = 0;
  /** From the middle down to where it lies on the earth. */
  tall: number;
  /** From the middle of a cut to the knot of the vine about it, right above its weight. */
  knot: Vec = [0, 0, 0];
  constructor(readonly id: string, readonly kind: FreeKind, readonly long: number, readonly r: number, readonly seed: number) { this.tall = r; if (kind === 'meat') this.knot = [0, r * 1.15, 0]; }
  get rod() { return this.rods[0]; }
  get mass() { return this.grains.reduce((m, g) => m + (g.w ? 1 / g.w : 0), 0); }
}

type Lash = { a: Hold; b: Hold; wraps: number; gap: number; brace: { s: number; t: number; far: number }[] };
type Grasp = { on: Hold; to: Vec; strong: number; force: number };

class FreeWorld {
  /** Always steps of the same length, or a slow machine would have weaker stands than a fast one. */
  private steps = 12;
  private static readonly part = .0004; // overlapping things part this much in a step, never with a jump
  bodies: FreeBody[] = [];
  lashes: Lash[] = [];
  grasps: Grasp[] = [];
  /** Things that never move, such as the stones of the hearth: middle and radius. */
  fixed: { at: Vec; r: number }[] = [];
  /** What is in the hand passes by other things instead of knocking them over. */
  ghost?: FreeBody;
  /** x and z of its near edges, and its height. */
  rock: Vec = [-Infinity, 0, 0];
  still = 0; // seconds without motion
  /** How hard things met since it was last asked, for the sound. */
  bump = 0;

  // ---- making things ----
  private grain(x: Vec, kg: number): Grain { return { x: [...x], q: [...x], v: [0, 0, 0], w: 1 / kg }; }
  stick(id: string, foot: Vec, way: Vec, long: number, r: number, seed = 1) {
    const b = new FreeBody(id, 'stick', long, r, seed), kg = 620 * Math.PI * r * r * long, u = unit(way);
    b.grains.push(this.grain(foot, kg / 2), this.grain(add(foot, times(u, long)), kg / 2));
    b.rods.push(new FreeRod(b, b.grains[0], b.grains[1], r, long));
    return this.add(b);
  }
  /** A post with two prongs, as craftParts.stake draws it. */
  fork(id: string, foot: Vec, way: Vec, flat: Vec, seed = 3) {
    const b = new FreeBody(id, 'fork', .433, .022, seed), u = unit(way), z = unit(sub(flat, times(u, dot(flat, u)))), x = cross(u, z);
    const on = (y: number, s: number, f = 0) => add(foot, add(times(u, y), add(times(z, s), times(x, f))));
    b.grains.push(this.grain(foot, .20), this.grain(on(.433, 0), .22), this.grain(on(.520, -.046, .004), .05), this.grain(on(.536, .046, .004), .05));
    const [f, n, p, q] = b.grains, rod = (a: Grain, c: Grain, r: number) => b.rods.push(new FreeRod(b, a, c, r, Math.hypot(...sub(a.x, c.x))));
    rod(f, n, .021); rod(n, p, .012); rod(n, q, .012);
    for (const [a, c] of [[f, p], [f, q], [p, q]]) this.ties.push({ a, b: c, far: Math.hypot(...sub(a.x, c.x)) });
    return this.add(b);
  }
  ball(id: string, kind: 'stone' | 'meat', at: Vec, r: number, kg: number, seed = 1) {
    const b = new FreeBody(id, kind, 0, r, seed), g = this.grain(at, kg);
    b.grains.push(g); b.rods.push(new FreeRod(b, g, g, r, 0));
    return this.add(b);
  }
  private add(b: FreeBody) { this.bodies.push(b); this.wake(); return b; }
  private ties: { a: Grain; b: Grain; far: number }[] = [];
  wake() { this.still = 0; }

  // ---- what hands do ----
  /** The nearest places of two rods. */
  static nearest(a: FreeRod, b: FreeRod): { s: number; t: number; far: number } {
    const [p, pp] = FreeRod.ends(a), [q, qq] = FreeRod.ends(b), u = sub(pp, p), v = sub(qq, q), w = sub(p, q);
    const uu = dot(u, u), vv = dot(v, v), uv = dot(u, v), uw = dot(u, w), vw = dot(v, w), d = uu * vv - uv * uv;
    let s = uu < 1e-9 ? 0 : d > 1e-7 * uu * vv ? clamp01((uv * vw - vv * uw) / d) : .5, t = vv < 1e-9 ? 0 : clamp01((uv * s + vw) / vv);
    if (uu > 1e-9) s = clamp01((uv * t - uw) / uu);
    if (vv > 1e-9) t = clamp01((uv * s + vw) / vv);
    return { s, t, far: Math.hypot(...sub(add(p, times(u, s)), add(q, times(v, t)))) };
  }
  lashed(a: FreeRod, b: FreeRod) { return this.lashes.find(l => l.a.rod === a && l.b.rod === b || l.a.rod === b && l.b.rod === a); }
  /** Winds a vine about two rods where they meet; a second vine makes it firmer. */
  lash(a: Hold, b: Hold, wraps: number) {
    const had = this.lashed(a.rod, b.rod);
    this.wake();
    if (had) { had.wraps = Math.min(7, had.wraps + wraps); return had; }
    const arm = .075, brace: Lash['brace'] = [];
    for (const i of [-1, 1]) for (const j of [-1, 1]) {
      const s = a.s + i * arm / a.rod.long, t = b.s + j * arm / b.rod.long;
      brace.push({ s, t, far: Math.hypot(...sub(a.rod.at(s), b.rod.at(t))) });
    }
    const l: Lash = { a, b, wraps: Math.min(7, wraps), gap: Math.hypot(...sub(a.rod.at(a.s), b.rod.at(b.s))), brace };
    this.lashes.push(l);
    return l;
  }
  unlash(l: Lash) { this.lashes = this.lashes.filter(o => o !== l); this.wake(); }
  /** A blow along an upright stick. A point goes in far more easily than a blunt end. Returns how far it went in. */
  drive(b: FreeBody, hard: number) {
    const end = b.kind === 'fork' || b.grains[0].x[1] <= b.grains[1].x[1] ? 0 : 1, foot = b.grains[end], up = b.rod.way, lean = Math.abs(up[1]);
    this.wake();
    if (!b.plant && foot.x[1] > b.r + .03 || lean < .45) return 0;
    const way: Vec = times(up, end ? 1 : -1), deep = b.plant?.depth ?? 0, more = hard * (.004 + .034 * b.sharp[end]) * Math.max(.12, 1 - deep / .15);
    const top = b.plant?.top ?? ([foot.x[0], 0, foot.x[2]] as Vec), depth = Math.min(.15, deep + more), tip = add(top, times(way, depth));
    b.plant = { end, depth, tip, top, load: 0 };
    for (const g of b.grains) g.x = add(g.x, times(way, more));
    return depth - deep;
  }
  pull(b: FreeBody) { b.plant = undefined; this.wake(); }
  /** Cuts a stick in two at `s`. */
  part(b: FreeBody, s: number) {
    const at = b.rod.at(s), way = b.rod.way, [p, q] = [b.grains[0].x, b.grains[1].x], make = (name: string, from: Vec, long: number, seed: number) => this.stick(name, from, way, long, b.r, seed);
    const low = make(b.id + 'a', p, b.long * s - .003, b.seed), high = make(b.id + 'b', add(at, times(way, .003)), Math.hypot(...sub(q, at)) - .003, b.seed + 5);
    low.sharp = [b.sharp[0], 0]; high.sharp = [0, b.sharp[1]];
    if (b.plant) (b.plant.end ? high : low).plant = b.plant;
    const move = (h: Hold) => { if (h.rod !== b.rod) return; const d = h.s * b.long, up = h.s > s; h.rod = (up ? high : low).rod; h.s = clamp01(up ? (d - b.long * s) / high.long : d / low.long); };
    for (const l of this.lashes) { const was = [l.a.s, l.b.s], mine = l.a.rod === b.rod ? 's' : l.b.rod === b.rod ? 't' : ''; move(l.a); move(l.b); if (mine) for (const e of l.brace) { const h = mine === 's' ? l.a : l.b, old = mine === 's' ? was[0] : was[1]; e[mine] = h.s + (e[mine] - old) * b.long / h.rod.long; } }
    for (const o of this.bodies) if (o.string) move(o.string.on);
    this.bodies = this.bodies.filter(o => o !== b);
    this.grasps = this.grasps.filter(g => g.on.rod !== b.rod);
    return [low, high];
  }

  // ---- time ----
  advance(dt: number) {
    if (dt < .001 || this.still > .7 && !this.grasps.length) return;
    this.steps = Math.max(1, Math.round(Math.min(.050, dt) * 720));
    const h = Math.min(.050, dt) / this.steps;
    for (const g of this.grasps) g.force = 0;
    const pairs = this.pairs();
    for (let n = 0; n < this.steps; n++) this.step(h, pairs);
    // At rest is what has not gone anywhere for a while; a fine tremble does not count.
    let far = 0;
    for (const b of this.bodies) for (const g of b.grains) far = Math.max(far, g.rest ? Math.hypot(...sub(g.x, g.rest)) : 1);
    if (far > .0025) { this.still = 0; for (const b of this.bodies) for (const g of b.grains) g.rest = [...g.x]; } else this.still += dt;
    if (this.still > .7) for (const b of this.bodies) for (const g of b.grains) g.v = [0, 0, 0];
  }

  private pairs() {
    const rods = this.bodies.flatMap(b => b.rods), out: [FreeRod, FreeRod][] = [];
    for (let i = 0; i < rods.length; i++) for (let j = i + 1; j < rods.length; j++) {
      const a = rods[i], b = rods[j];
      if (a.body === b.body || a.body === this.ghost || b.body === this.ghost || a.body.string?.on.rod.body === b.body || b.body.string?.on.rod.body === a.body || this.lashed(a, b)) continue;
      const long = (r: FreeRod) => r.span ? Math.hypot(...sub(r.span[1], r.span[0])) : r.long;
      if (Math.hypot(...sub(a.skin(.5), b.skin(.5))) < (long(a) + long(b)) / 2 + a.r + b.r + .05) out.push([a, b]);
    }
    return out;
  }

  private step(h: number, pairs: [FreeRod, FreeRod][]) {
    const slow = Math.exp(-1.1 * h);
    for (const b of this.bodies) for (const g of b.grains) {
      g.v[1] -= 9.81 * h;
      const fast = Math.hypot(...g.v), k = slow * (fast > 5 ? 5 / fast : 1);
      for (let n = 0; n < 3; n++) { g.v[n] *= k; g.q[n] = g.x[n]; g.x[n] += g.v[n] * h; }
    }
    for (const g of this.grasps) {
      const d = sub(g.to, g.on.rod.at(g.on.s)), far = Math.hypot(...d), give = 1 / (2600 * h * h);
      if (far < 1e-6) continue;
      const by = Math.min(far / (g.on.rod.ease(g.on.s) + give), g.strong * h * h);
      g.on.rod.push(g.on.s, times(d, 1 / far), by);
      g.force += by / (h * h) / this.steps;
    }
    for (const l of this.lashes) this.bind(l, h);
    // Light wood that carries a heavy cut needs its contacts met several times over, or the bar is pressed out of its fork.
    const load = this.bodies.reduce((m, b) => Math.max(m, b.string ? b.mass : 0), 0);
    this.rounds = load < .8 ? 1 : load < 3 ? 4 : 8;
    for (let n = 0; n < this.rounds; n++) {
      for (const b of this.bodies) for (const r of b.rods) if (r.a !== r.b) this.keep(r.a, r.b, r.long);
      for (const t of this.ties) this.keep(t.a, t.b, t.far);
      for (const b of this.bodies) if (b.string) {
        const o = b.string.on, d = sub(o.rod.at(o.s), b.string.tip ? b.grains[0].x : add(b.grains[0].x, b.knot)), far = Math.hypot(...d);
        if (far > b.string.long) { const n = times(d, 1 / far), by = (far - b.string.long) / (b.grains[0].w + o.rod.ease(o.s)); b.rod.push(0, n, by); o.rod.push(o.s, n, -by); }
      }
      for (const [a, b] of pairs) this.touch(a, b);
      for (const b of this.bodies) for (const f of this.fixed) for (const r of b.rods) this.rest(r, f);
    }
    for (const b of this.bodies) {
      b.grains.forEach((g, n) => { if (!(b.plant && b.plant.end === n)) this.ground(b, g, n); });
      if (b.plant) this.hole(b, h);
    }
    for (const b of this.bodies) for (const g of b.grains) for (let n = 0; n < 3; n++) g.v[n] = (g.x[n] - g.q[n]) / h;
    for (const l of this.lashes) this.calm(l, h);
  }
  /** A cord also rubs, so nothing swings about its lashing for long. */
  private calm(l: Lash, h: number) {
    const a = l.a.rod, b = l.b.rod, speed = (r: FreeRod, s: number) => blend(r.a.v, r.b.v, s);
    for (const e of l.brace) {
      const m = sub(speed(a, e.s), speed(b, e.t)), fast = Math.hypot(...m);
      if (fast < 1e-6) continue;
      const by = Math.min(.25 * fast / (a.ease(e.s) + b.ease(e.t)), 4 * l.wraps * h) / fast;
      for (let k = 0; k < 3; k++) { a.a.v[k] -= m[k] * by * (1 - e.s) * a.a.w; a.b.v[k] -= m[k] * by * e.s * a.b.w; b.a.v[k] += m[k] * by * (1 - e.t) * b.a.w; b.b.v[k] += m[k] * by * e.t * b.b.w; }
    }
  }

  private keep(a: Grain, b: Grain, far: number) {
    const d = sub(b.x, a.x), now = Math.hypot(...d), by = (now - far) / (now * (a.w + b.w));
    for (let k = 0; k < 3; k++) { a.x[k] += d[k] * by * a.w; b.x[k] -= d[k] * by * b.w; }
  }
  private bind(l: Lash, h: number) {
    const a = l.a.rod, b = l.b.rod;
    l.gap += ((a.r + b.r) * .96 - l.gap) * (1 - Math.exp(-7 * h));
    { const d = sub(b.at(l.b.s), a.at(l.a.s)), far = Math.hypot(...d);
      if (far > 1e-6) { const n = times(d, 1 / far), by = (far - l.gap) / (a.ease(l.a.s) + b.ease(l.b.s)); a.push(l.a.s, n, by); b.push(l.b.s, n, -by); } }
    // The turning of the two against each other. The vine holds only so much; beyond that it slips and stays as it then is.
    const most = 7 * l.wraps * h * h;
    for (const e of l.brace) {
      const d = sub(b.at(e.t), a.at(e.s)), far = Math.hypot(...d);
      if (far < 1e-6) continue;
      const n = times(d, 1 / far), want = (far - e.far) / (a.ease(e.s) + b.ease(e.t) + 1 / (30000 * h * h)), by = Math.max(-most, Math.min(most, want));
      a.push(e.s, n, by); b.push(e.t, n, -by);
      if (by !== want) e.far += (far - e.far) * Math.min(1, 9 * h);
    }
  }
  /** What is left of the sliding after friction, for two places that press on each other by `deep`. */
  private rub(a: Hold, b: Hold | undefined, n: Vec, deep: number, grip: number) {
    let m = sub(a.rod.at(a.s), a.rod.before(a.s));
    if (b) m = sub(m, sub(b.rod.at(b.s), b.rod.before(b.s)));
    m = sub(m, times(n, dot(m, n)));
    const far = Math.hypot(...m);
    if (far < 1e-9) return;
    const by = Math.min(far, grip * deep) / (a.rod.ease(a.s) + (b ? b.rod.ease(b.s) : 0)), u = times(m, 1 / far);
    a.rod.push(a.s, u, -by); b?.rod.push(b.s, u, by);
  }
  /** How far to part two things. What they came into each other just now is stopped. What was there before is only moved apart a little, without speed, or they would jump. */
  private parted(deep: number, away: number) { const old = Math.max(0, Math.min(deep, deep + away)); return { now: deep - old, old: this.first ? Math.min(old, FreeWorld.part) : 0 }; }
  private first = true;
  private rounds = 1;
  private touch(a: FreeRod, b: FreeRod) {
    const { s, t, far } = FreeWorld.nearest(a, b), deep = a.r + b.r - far;
    if (deep <= 0 || far < 1e-6) return;
    const n = times(sub(a.skin(s), b.skin(t)), 1 / far), { now, old } = this.parted(deep, dot(n, sub(a.moved(s), b.moved(t)))), ease = a.ease(s) + b.ease(t), by = now / ease;
    this.hear(a, s, n);
    a.push(s, n, by); b.push(t, n, -by); a.shift(s, n, old / ease); b.shift(t, n, -old / ease);
    this.rub({ rod: a, s }, { rod: b, s: t }, n, now + old, .65);
  }
  private rest(r: FreeRod, f: { at: Vec; r: number }) {
    const [p, q] = FreeRod.ends(r), way = sub(q, p), s = dot(way, way) < 1e-9 ? 0 : clamp01(dot(sub(f.at, p), way) / dot(way, way)), d = sub(r.skin(s), f.at), far = Math.hypot(...d), deep = r.r + f.r - far;
    if (deep <= 0 || far < 1e-6) return;
    const n = times(d, 1 / far), { now, old } = this.parted(deep, dot(n, r.moved(s)));
    r.push(s, n, now / r.ease(s)); r.shift(s, n, old / r.ease(s));
    this.rub({ rod: r, s }, undefined, n, now + old, .7);
  }
  private ground(b: FreeBody, g: Grain, n: number) {
    const r = b.kind === 'fork' ? [.018, .020, .012, .012][n] : b.tall, deep = r - g.x[1];
    // The slab of rock beside the yard.
    const [wx, wz, high] = this.rock;
    if (g.x[0] < wx && g.x[2] > wz && g.x[1] < high) { const k = wx - g.x[0] < g.x[2] - wz ? 0 : 2, by = Math.min(.002, k ? g.x[2] - wz : wx - g.x[0]) * (k ? -1 : 1); g.x[k] += by; if (by * g.v[k] > 0) g.q[k] += by; }
    if (deep <= 0) return;
    if (g.v[1] < -.35) this.bump = Math.max(this.bump, -g.v[1] * Math.min(1, b.mass));
    { const before = clamp01((r - g.q[1]) / deep) * deep, by = deep - before + Math.min(before, .002); g.x[1] += by; g.q[1] += Math.min(before, .002); } // what was under the earth already comes up without a jump
    const x = g.x[0] - g.q[0], z = g.x[2] - g.q[2], far = Math.hypot(x, z);
    if (far < 1e-9) return;
    // A point bites into the earth, a blunt end or a lying stick slides.
    const grip = .62 + (n < 2 && b.kind !== 'stone' ? 1.1 * b.sharp[n as 0 | 1] : .3), keep = Math.min(1, grip * deep / far);
    g.x[0] -= x * keep; g.x[2] -= z * keep;
  }
  private hole(b: FreeBody, h: number) {
    const p = b.plant!, foot = b.grains[p.end], s = p.end ? 1 - p.depth / b.long : p.depth / b.long;
    foot.x = [...p.tip];
    if (b.kind === 'fork') { // the earth also keeps it from turning about itself
      const [, , u, v] = b.grains, t = unit(cross(b.rod.way, sub(v.x, u.x))), by = (dot(sub(v.x, v.q), t) - dot(sub(u.x, u.q), t)) / 2, held = Math.sign(by) * Math.min(Math.abs(by), .004 * p.depth);
      v.x = add(v.x, times(t, -held)); u.x = add(u.x, times(t, held));
    }
    const d = sub(p.top, b.rod.at(s)), far = Math.hypot(...d);
    if (far < 1e-7) return;
    const other = b.grains[1 - p.end], k = p.end ? 1 - s : s, ease = Math.max(1e-6, k * k * other.w), most = 30000 * p.depth * p.depth * h * h, want = far / ease, by = Math.min(want, most);
    const u = times(d, by * k * other.w / far);
    other.x = add(other.x, u);
    p.load += (Math.min(3, want / most) - p.load) * (1 - Math.exp(-h / .16));
    if (p.load > 1) { // the earth gives way
      p.top = sub(p.top, times(d, Math.min(1, 6 * h)));
      p.top[1] = 0;
      const lean = Math.abs(sub(other.x, foot.x)[1]) / Math.hypot(...sub(other.x, foot.x));
      if (lean < .55) this.pull(b);
    }
  }
  private hear(a: FreeRod, s: number, n: Vec) {
    const v = Math.abs(dot(blend(a.a.v, a.b.v, s), n));
    if (v > .45) this.bump = Math.max(this.bump, v * Math.min(1, a.body.mass) * .8);
  }
  /** Height of the highest place where the body rests on another one, or 0. */
  lying(b: FreeBody) { return b.grains.every(g => g.x[1] < b.r + .035); }
}
