// A yard without recipes: sticks, vines, a knife and stones, and three cuts that want to hang over the fire.
// Every tool works on everything it touches. What stands is decided by free-body.ts alone.
type FreeBench = {
  ray: (x: number, y: number) => { from: Vec; way: Vec }; onScreen: (p: Vec) => [number, number];
  knock: (tone: number, long: number, loud: number) => void; rubbed: (amount: number, tone: number) => void;
  chip: (at: Vec) => void; steam: (at: Vec) => void; draw: RigBench['draw'];
};
type FreeTool = { id: string; kind: 'knife' | 'vine'; at: Vec; to: Vec; spent: boolean };
type Spot = { a: FreeRod; b: FreeRod; s: number; t: number; at: Vec };

const freeParts = {
  /** A cut stick along y; each end is drawn to a point as far as it was whittled. */
  stick(long: number, r: number, seed: number, foot: number, top: number) {
    const s = new CraftShape(), on = (y: number): Vec => [.0035 * Math.sin(y * 9 + seed) * Math.sin(Math.PI * y / long), y, .0035 * Math.sin(y * 7 + seed * 2) * Math.sin(Math.PI * y / long)];
    const wide = (y: number) => r * (1.10 - .20 * y / long), bare = (sharp: number) => sharp > 0 ? .012 + .085 * sharp : 0, lo = bare(foot), hi = long - bare(top);
    s.rod(Array.from({ length: 14 }, (_, k) => on(lo + (hi - lo) * k / 13)), t => wide(lo + (hi - lo) * t), 10, Stuff.Pole, { rough: .13, seed });
    for (const [from, to, sharp] of [[lo, 0, foot], [hi, long, top]] as const) if (sharp > 0)
      s.rod(Array.from({ length: 6 }, (_, k) => on(from + (to - from) * k / 5)), t => wide(from) * (1 - sharp * .90 * t ** 1.1), 8, Stuff.Pale, { rough: .05 + .14 * sharp, seed: seed + 2 });
    for (const t of [.31, .58, .77]) { const p = on(long * t), a = seed * 2 + t * 17; s.rod([p, add(p, [Math.cos(a) * r * 1.7, r * .8, Math.sin(a) * r * 1.7])], () => r * .34, 6, Stuff.Pole); }
    return s.upload();
  },
  /** Vine wound about two sticks: turns about y, narrow along z, where the sticks press on each other along x. */
  wrap(turns: number, deep: number, wide: number) {
    const n = Math.ceil(turns * 18);
    return new CraftShape().rod(Array.from({ length: n + 1 }, (_, k): Vec => { const t = k / n * turns, a = t * TAU; return [Math.cos(a) * (deep + .0016 * Math.sin(t * 5)), .0056 * (t - turns / 2) + .0016 * Math.sin(a), Math.sin(a) * wide]; }), () => .0030, 6, Stuff.Green, { cap: Stuff.Green }).upload();
  },
  /** A cut of meat, `done` 0..1: red, then brown, then charred. */
  meat(r: number, seed: number, done: number) {
    // A thick slice with soft corners, not a ball.
    const s = new CraftShape().stone([0, 0, 0], [r * 1.02, r * 1.32, r * .66], 40 + seed * 7, Stuff.Meat, 0, 1.3, .02);
    for (let n = 0; n < s.v.length; n += 8) s.v[n + 6] = Stuff.Meat + .02 + .94 * clamp01(done + .10 * Math.sin(n * .013 + seed));
    return s.upload();
  },
  /** Two vines about a cut that come together above its weight. */
  sling(knot: Vec, loops: Loop[]) {
    const s = new CraftShape(), round = (v: number) => Math.sign(v) * Math.abs(v) ** .75;
    for (const l of loops) {
      const y = (l.low + l.high) / 2, z = (l.back + l.front) / 2, a = (l.front - l.back) / 2 + .001, b = (l.high - l.low) / 2 + .001;
      s.rod([knot, ...Array.from({ length: 15 }, (_, n): Vec => { const t = .45 + (TAU - .9) * n / 14; return [l.x, y + b * round(Math.cos(t)), z + a * round(Math.sin(t))]; }), knot], () => .0030, 6, Stuff.Green, { cap: Stuff.Green });
    }
    s.rod([add(knot, [-.006, -.004, 0]), knot, add(knot, [.006, .004, 0])], () => .007, 8, Stuff.Green, { cap: Stuff.Green });
    return s.upload();
  },
  saw: (r: number) => new CraftShape().rod([[0, -.005, 0], [0, 0, 0], [0, .005, 0]], t => r * (1.10 - .5 * (1 - Math.abs(2 * t - 1))), 10, Stuff.Pale, { rough: .2, cap: -1 as Stuff }).upload(),
};

/** A vine about a cut, measured from the middle of the cut. */
type Loop = { x: number; low: number; high: number; back: number; front: number };

class FreeCraft {
  world = new FreeWorld();
  /** Winding turns to the right of the eye, its height, and how far it stands. */
  eye = { yaw: .10, pitch: .55, far: 2.45 };
  private tools: FreeTool[] = [];
  private hand?: { body: FreeBody; s: number; how: 'carry' | 'swing'; from: Vec[]; off: Vec; pivot: Vec; end: 0 | 1; low: boolean; back: boolean; moved: boolean; spun: number };
  /** What was touched last. Its handles and buttons show, see craft-guide.ts. */
  chosen?: FreeBody;
  /** What the lesson speaks of. */
  shine?: FreeBody;
  aimAt?: Vec;
  /** Something that runs by itself after a button: raising, whittling, a blow, a lashing. */
  private job?: { t: number; long: number; go: (t: number) => void };
  private live = false; // a finger or the mouse is down
  private fingers = false;
  private hung = false; // it was taken while it hung
  private way = 0; // how far the finger has gone
  private spot = { x: 0, y: 0 };
  private spinning = 0;
  /** How far the eye has gone about, and how far things were turned. */
  looked = 0;
  turned = 0;
  /** What happens when the hand lets go. */
  private will = '';
  private tool?: FreeTool;
  private turning = false;
  private last = { x: 0, y: 0, at: 0 };
  /** What the other hand keeps from falling. */
  left?: FreeBody;
  private blow?: { on: FreeBody; lift: number; armed: boolean };
  private caught?: { spot: Spot; angle?: number; turned: number; lash?: Lash };
  private cutting?: { rod: FreeRod; s: number; done: number };
  private sawn?: { what: Lash | FreeBody; done: number };
  private through = false; // one cut for every time the knife is taken
  private hang?: Hold;
  private line = 0; // how long the vine is
  private near?: { rod: FreeRod; s: number };
  private corded = new Set<FreeBody>();
  touched = false; // something has been taken up
  private clock = 0;
  private asked = 0;
  private told = -1;
  private tip = '';

  constructor(private readonly bench: FreeBench, private readonly samples = false) { this.reset(); }

  reset() {
    const w = this.world = new FreeWorld(), lie = (id: string, x: number, z: number, yaw: number, long: number, r: number, seed: number) =>
      w.stick(id, [x, r, z], [Math.cos(yaw), 0, Math.sin(yaw)], long, r, seed);
    this.game = undefined; this.touched = this.live = false; this.chosen = this.shine = this.aimAt = this.job = undefined; this.spinning = 0; this.will = ''; this.corded = new Set(); this.hand = this.tool = this.left = this.caught = this.cutting = this.hang = undefined;
    lie('s0', -.20, .33, .03, .98, .0115, 1); lie('s1', -.18, .39, -.02, .98, .0110, 2);
    lie('s2', -.52, -.36, .05, .76, .0105, 3); lie('s3', -.56, -.43, .00, .76, .0100, 4); lie('s4', -.50, -.51, -.04, .76, .0105, 5);
    lie('s5', .30, -.36, .10, .56, .0090, 6); lie('s6', .28, -.44, .02, .56, .0088, 7);
    w.fork('f0', [.30, .021, .23], [1, 0, .06], [0, 0, 1], 3); w.fork('f1', [.34, .021, .12], [1, 0, -.05], [0, 0, 1], 8);
    w.ball('r0', 'stone', [.64, .034, .47], .034, 1.1, 5); w.ball('r1', 'stone', [.75, .030, .43], .030, .8, 9);
    if (this.samples) { w.ball('m0', 'meat', [.30, .035, .56], .032, .45, 1); w.ball('m1', 'meat', [.40, .042, .57], .040, .85, 2); w.ball('m2', 'meat', [.50, .030, .56], .027, .28, 3); }
    w.rock = [-.44, -.02, .14];
    for (let n = 0; n < 6; n++) { const a = TAU * (n + .5) / 6; w.fixed.push({ at: [.15 * Math.cos(a), .034, .15 * Math.sin(a)], r: .042 }); }
    const put = (id: string, kind: FreeTool['kind'], at: Vec) => ({ id, kind, at: [...at] as Vec, to: [...at] as Vec, spent: false });
    this.tools = [put('knife', 'knife', [.06, .014, .51]), ...Array.from({ length: 7 }, (_, n) => put('v' + n, 'vine', [-.31 + .012 * Math.sin(n * 2.4), .002 + .013 * n, .25 + .012 * Math.cos(n * 2.4)]))];
  }

  // ---- the cut that the player took from the deer ----
  /** The game draws it. Here are its place, its half size and its weight. */
  game?: { body: FreeBody; half: Vec; told: Vec; loops: Loop[] };
  /** The game laid a cut beside the fire, or took it away again. */
  bring(half?: Vec, kg = 1) {
    const w = this.world;
    if (this.game) { const b = this.game.body; if (this.hand?.body === b) { this.hand = this.hang = undefined; w.grasps = []; w.ghost = undefined; } w.bodies = w.bodies.filter(o => o !== b); this.corded.delete(b); this.game = undefined; w.wake(); }
    if (!half) return;
    const at: Vec = [.30, half[1], .50], b = w.ball('cut', 'meat', at, Math.cbrt(half[0] * half[1] * half[2]), Math.max(.05, kg), 1);
    b.tall = half[1]; b.knot = [0, half[1] * 1.15, 0];
    this.corded.add(b); // it comes with a vine about it
    this.chosen = b;
    this.game = { body: b, half, told: at, loops: [-.45, .45].map(k => ({ x: k * half[0], low: -half[1], high: half[1], back: -half[2], front: half[2] })) };
  }
  /** Where the vines go about it: 10 and 11 the two girths, then 12 where along it they are, and its middle of weight. */
  shape(what: number, [a, b, c]: Vec, d: number) {
    const g = this.game; if (!g) return;
    if (what < 12) { Object.assign(g.loops[what - 10], { low: a, high: b, back: c, front: d }); return; }
    const [p, q] = g.loops, o = g.body; p.x = a; q.x = b;
    o.knot = [c, Math.max(p.high, q.high) + .03, d];
    o.rod.r = .42 * Math.min(Math.max(p.high - p.low, q.high - q.low), Math.max(p.front - p.back, q.front - q.back));
    o.rod.span = [p, q].map((l): Vec => [l.x + .5 * (l.x - .5 * (a + b)), (l.low + l.high) / 2, (l.back + l.front) / 2]) as [Vec, Vec];
  }
  /** Where the game should draw and heat the cut, when that has changed. */
  get moved(): Vec | undefined {
    const g = this.game, at = g?.body.grains[0].x;
    if (!g || !at || Math.hypot(...sub(at, g.told)) < .0015) return;
    return g.told = [...at];
  }
  /** The real cut is on the stand, and no hand holds it. */
  get loaded() { return !!this.game?.body.string && this.hand?.body !== this.game.body; }
  get stands() { return this.world.bodies.some(b => (b.kind === 'stick' || b.kind === 'fork') && !this.world.lying(b)); }
  /** The shortest vine from the knot above a cut to the stick, so that nothing of the cut stands above it. */
  private short(b: FreeBody, on: FreeRod) { return on.r + Math.max(.035, b.tall - b.knot[1] + .012); }

  // ---- looking for what lies under the finger ----
  private gap(x: number, y: number, p: Vec) { const [a, b] = this.bench.onScreen(p); return Math.hypot(x - a, (y - b) * 9 / 16); }
  /** The place on a rod that is closest to the finger on the picture. */
  private along(x: number, y: number, r: FreeRod) {
    const [a, b] = this.bench.onScreen(r.a.x); if (r.a === r.b) return { s: 0, far: this.gap(x, y, r.a.x) };
    const [c, d] = this.bench.onScreen(r.b.x), u = c - a, v = (d - b) * 9 / 16, p = x - a, q = (y - b) * 9 / 16, s = clamp01((p * u + q * v) / (u * u + v * v + 1e-9));
    return { s, far: Math.hypot(p - u * s, q - v * s) };
  }
  private nearest(x: number, y: number, reach: number, kinds: FreeKind[], not?: FreeBody) {
    let best: { body: FreeBody; rod: FreeRod; s: number } | undefined, least = reach;
    const { from } = this.bench.ray(x, y); // of two under the finger the nearer one counts, but a stone that shows beside a post is meant: the post can be taken anywhere else
    for (const body of this.world.bodies) if (body !== not && kinds.includes(body.kind)) for (const rod of body.rods) {
      const { s, far } = this.along(x, y, rod), [m] = this.bench.onScreen(rod.at(s)), [n] = this.bench.onScreen(add(rod.at(s), [rod.r, 0, 0]));
      const own = Math.max(0, far - Math.abs(n - m)) + (body.kind === 'stick' || body.kind === 'fork' ? .002 : body.kind === 'stone' && far < Math.abs(n - m) ? -.012 : 0) + .006 * (Math.hypot(...sub(rod.at(s), from)) - 1);
      if (own < least) { least = own; best = { body, rod, s }; }
    }
    return best && { ...best, far: least };
  }
  /** Where sticks touch and a vine could hold them. */
  private spots(): Spot[] {
    const rods = this.world.bodies.filter(b => b.kind === 'stick' || b.kind === 'fork').flatMap(b => b.rods), out: Spot[] = [];
    for (let i = 0; i < rods.length; i++) for (let j = i + 1; j < rods.length; j++) {
      const a = rods[i], b = rods[j];
      if (a.body === b.body) continue;
      const { s, t, far } = FreeWorld.nearest(a, b);
      if (far < a.r + b.r + .016) out.push({ a, b, s, t, at: blend(a.at(s), b.at(t), .5) });
    }
    return out;
  }
  private level(x: number, y: number, high: number): Vec {
    const { from, way } = this.bench.ray(x, y), t = (high - from[1]) / Math.min(-.04, way[1]), p = add(from, times(way, Math.max(0, Math.min(6, t)))), far = Math.hypot(p[0], p[2]), k = Math.min(1, .95 / far);
    return [p[0] * k, high, p[2] * k];
  }

  // ---- the hand ----
  /** The ends of what is chosen that can be raised or swung about, on the picture. */
  get grips(): { end: 0 | 1; at: [number, number] }[] {
    const b = this.chosen;
    if (!b || this.round(b) || this.hand || this.tool || this.job) return [];
    return ([0, 1] as const).filter(end => b.plant?.end !== end && !(b.kind === 'fork' && !end && b.rod.way[1] > .6)).map(end => ({ end, at: this.bench.onScreen(b.grains[end].x) }));
  }
  private round(b: FreeBody) { return b.grains.length === 1; }
  private seize(b: FreeBody, s: number, how: 'carry' | 'swing', x: number, y: number) {
    const main = b.rod, end: 0 | 1 = s > .5 ? 1 : 0, at = main.at(s), pivot = main.at(end ? 0 : 1);
    if (b === this.left) this.letGo();
    this.hand = { body: b, s, how, from: b.grains.map(g => [...g.x] as Vec), off: [0, 0, 0], pivot, end, low: pivot[1] < b.r + .05 || b.plant?.end === 1 - end, back: false, moved: false, spun: 0 };
    { const { from } = this.bench.ray(x, y), d = sub(at, pivot), e = sub(from, pivot); this.hand.back = d[0] * e[0] + d[2] * e[2] < -.06 * Math.hypot(e[0], e[2]); }
    { const g = this.level(x, y, at[1]); this.hand.off = sub(at, g); }
    this.touched = true;
    return this.hand;
  }

  down(x: number, y: number, fingers = false) {
    if (this.job) return;
    if (this.spinning) this.spin(0);
    this.live = true; this.fingers = fingers; this.hung = false; this.way = 0;
    this.last = { x, y, at: this.clock }; this.spot = { x, y };
    this.tip = '';
    for (const { end, at: [a, b] } of this.grips) {
      const body = this.chosen!, [c, d] = this.bench.onScreen(body.rod.at(.5)), half = Math.hypot(a - c, (b - d) * 9 / 16);
      if (Math.hypot(x - a, (y - b) * 9 / 16) > Math.min(fingers ? .050 : .036, .62 * half)) continue;
      const s = this.along(x, y, body.rod).s;
      this.seize(body, end ? Math.max(.86, s) : Math.min(.14, s), 'swing', x, y);
      this.bench.knock(800, .04, .2);
      return;
    }
    let tool: FreeTool | undefined, least = fingers ? .046 : .034;
    for (const t of this.tools) if (!t.spent) for (const o of t.kind === 'knife' ? [0, -.06, -.12, -.18] : [0]) {
      const far = this.gap(x, y, add(t.at, [o, .01, 0])) - (t.kind === 'vine' ? .012 : 0);
      if (far < least) { least = far; tool = t; }
    }
    const got = this.nearest(x, y, fingers ? .042 : .026, ['stick', 'fork', 'stone', 'meat']);
    if (tool && (!got || least < got.far + .004)) { this.touched = true; this.chosen = undefined; this.tool = tool; this.bench.knock(tool.kind === 'knife' ? 2100 : 700, .05, .25); return; }
    if (!got) { this.turning = true; return; }
    const { body, rod } = got, round = this.round(body);
    this.chosen = body;
    this.seize(body, rod === body.rod ? got.s : 1, 'carry', x, y); // wherever it is taken, it goes along
    if (body.string && !body.string.tip) { this.hang = body.string.on; this.line = body.string.long; this.hung = true; }
    this.bench.knock(round ? 500 : 800, .04, .2);
  }

  move(x: number, y: number) {
    if (!this.live) return;
    const dx = x - this.last.x, dy = y - this.last.y, dt = Math.max(.004, this.clock - this.last.at);
    this.last = { x, y, at: this.clock };
    this.way += Math.hypot(dx, dy * 9 / 16);
    if (this.turning) { const e = this.eye, was = e.pitch; e.yaw -= dx * 4.2; e.pitch = Math.max(.10, Math.min(1.25, e.pitch + dy * 2.2)); this.looked += Math.abs(dx * 4.2) + Math.abs(e.pitch - was); return; }
    if (this.hand && this.way < (this.fingers ? .012 : .004)) return; // a touch only chooses
    // A finger covers what it holds, so the thing rises a little above it.
    const up = this.fingers && !this.hung && this.hand?.how !== 'swing' ? Math.min(.085, this.way * .8) : 0, was = this.spot;
    this.spot = { x, y: y - up };
    if (this.tool) this.tool.kind === 'knife' ? this.cut(x, y - up, was) : this.wind(x, y - up);
    else if (this.hand) { this.hand.moved = true; this.drag(dt); }
  }
  private drag(dt = .016) {
    const { x, y } = this.spot, h = this.hand!;
    this.will = '';
    h.body.kind === 'stone' ? this.pound(x, y, dt) : h.how === 'swing' ? this.swing(x, y) : this.carry(x, y);
  }

  /** What the hand holds can be turned with a second finger, the wheel or the buttons. */
  get turns() { const h = this.hand; return !!h && h.how === 'carry' && !this.round(h.body) && !this.job; }
  /** Something chosen that lies free can be turned where it is. */
  get canSpin() { const b = this.chosen; return this.turns || !!b && !this.hand && !this.job && !this.round(b) && !b.plant && !this.tied(b) && Math.abs(b.rod.way[1]) < .5; }
  twist(by: number) {
    const h = this.hand;
    if (!h || !this.turns) return;
    const m = blend(h.from[0], h.from[1], h.s), c = Math.cos(by), s = Math.sin(by);
    h.from = h.from.map((p): Vec => { const a = p[0] - m[0], b = p[2] - m[2]; return [m[0] + c * a - s * b, p[1], m[2] + s * a + c * b]; });
    h.moved = true; h.spun += Math.abs(by); this.turned += Math.abs(by);
    this.drag();
  }
  /** A turning button is held: -1 or 1, 0 when it is let go. */
  spin(way: number) {
    if (way && !this.hand && this.canSpin) {
      const b = this.chosen!, at = b.rod.at(.5), [x, y] = this.bench.onScreen([at[0], this.aloft(b, .5, b.rod.way), at[2]]);
      this.spot = { x, y };
      const h = this.seize(b, .5, 'carry', x, y); h.off = [0, 0, 0];
    }
    const own = this.spinning && !this.live;
    this.spinning = way && this.turns ? way : 0;
    if (!this.spinning && own) this.release();
  }

  /** Two fingers or the wheel: nearer or farther. */
  zoom(by: number) { this.eye.far = Math.max(.75, Math.min(3.0, this.eye.far * by)); }

  up(cancelled = false) {
    if (!this.live) return;
    this.live = false;
    if (this.turning && !cancelled && this.way < .008) this.chosen = undefined; // a touch on nothing
    this.release(cancelled);
  }
  private release(cancelled = false) {
    const h = this.hand, t = this.tool, w = this.world;
    this.turning = this.through = false; this.will = '';
    if (t) {
      const c = this.caught;
      if (!cancelled && c) { if (!c.lash) this.tie(c.spot, 2); this.spend(t); if (c.spot.a.body === this.left || c.spot.b.body === this.left) this.letGo(); }
      else if (t.kind === 'vine' && !cancelled && this.near?.rod.body.kind === 'meat') { this.corded.add(this.near.rod.body); this.spend(t); this.bench.knock(600, .10, .4); }
      t.to = [t.to[0], .004, t.to[2] + (this.near && t.kind === 'knife' ? .06 : 0)]; // beside the work, not on it
    }
    // What the hand lets go of stands where the hand had brought it, without the last of its swing.
    if (h && h.moved) for (const g of w.grasps) if (g.on.rod.body === h.body && Math.hypot(...sub(g.to, g.on.rod.at(g.on.s))) < (this.tied(h.body) ? .05 : 1.5)) { const o = g.on.s ? g.on.rod.b : g.on.rod.a; o.x = [...g.to]; o.v = [0, 0, 0]; }
    w.grasps = this.left ? w.grasps.filter(g => g.on.rod.body === this.left) : [];
    w.ghost = undefined;
    if (h && h.moved) {
      const b = h.body;
      if (this.hang && b.kind === 'meat') {
        const on = this.hang, tip = !this.line;
        b.string = { on, long: tip ? .004 : this.line, tip };
        { const g = b.grains[0], to = sub(on.rod.at(on.s), [0, b.string.long, 0]); g.x = tip ? to : sub(to, b.knot); g.v = [0, 0, 0]; } // it hangs still, the cord does not have to jerk it there
        this.bench.knock(tip ? 420 : 700, .08, .4);
        if (on.rod.body === this.left) this.letGo(); // now it has to hold by itself
      } else if (b.kind === 'stick' || b.kind === 'fork') {
        const way = b.rod.way, foot = b.grains[way[1] > 0 ? 0 : 1];
        if (!b.plant && Math.abs(way[1]) > .5 && foot.x[1] < b.r + .035 && !(b.kind === 'fork' && way[1] < 0)) this.press(b);
        if (this.leans(b)) this.keep(b);
      }
    }
    this.hand = this.tool = this.hang = this.near = this.blow = this.caught = this.sawn = undefined;
    if (!this.cutting || this.cutting.done < .02) this.cutting = undefined;
    w.wake();
  }
  private spend(t: FreeTool) { t.spent = true; }
  private letGo() { this.left = undefined; this.world.grasps = []; this.world.wake(); }
  private keep(b: FreeBody) {
    this.left = b;
    this.world.grasps = this.world.grasps.filter(g => g.on.rod.body !== b);
    b.grains.forEach((g, n) => this.world.grasps.push({ on: this.hold(b, n), to: [...g.x], strong: 26, force: 0 }));
  }
  /** It touches another stick up in the air, so a hand may want to stay on it. */
  private leans(b: FreeBody) {
    return this.spots().some(p => (p.a.body === b || p.b.body === b) && p.at[1] > .07 && !this.world.lashed(p.a, p.b)) && !this.cradled(b);
  }
  private cradled(b: FreeBody) { return b.kind === 'stick' && this.cradles(b).filter(c => { const r = b.rod, u = sub(r.b.x, r.a.x), s = clamp01(dot(sub(c, r.a.x), u) / dot(u, u)); return Math.hypot(...sub(r.at(s), c)) < .03; }).length > 1; }
  private hold(b: FreeBody, n: number): Hold { const rod = b.rods.find(r => r.a === b.grains[n] || r.b === b.grains[n])!; return { rod, s: rod.a === b.grains[n] ? 0 : 1 }; }
  private press(b: FreeBody) {
    const end = b.rod.way[1] > 0 ? 0 : 1;
    // As deep as it takes to hold its own weight where it leans now.
    const foot = b.grains[end].x, turn = 9.81 * Math.hypot(...[0, 2].map(k => b.grains.reduce((sum, g) => sum + (g.x[k] - foot[k]) / g.w, 0)));
    const want = Math.max(.028, Math.min(.055, Math.cbrt(1.8 * turn / 30000))) + .020 * b.sharp[end];
    for (let n = 0; n < 24 && (b.plant?.depth ?? 0) < want; n++) this.world.drive(b, Math.min(1, .5 * (want - (b.plant?.depth ?? 0)) / (.004 + .034 * b.sharp[end]) + .1));
    this.bench.knock(260, .09, .45);
  }

  /** Where the body should be: every grain keeps its place relative to the foot while the whole turns to `way`. */
  private reach(foot: Vec, way: Vec) {
    const h = this.hand!, b = h.body, w = this.world;
    w.ghost = b;
    w.grasps = this.left && this.left !== b ? w.grasps.filter(g => g.on.rod.body === this.left) : [];
    const was = h.from.length > 1 ? unit(sub(h.from[1], h.from[0])) : [0, 1, 0] as Vec, axis = cross(was, way), sin = Math.hypot(...axis), cos = dot(was, way), u = sin > 1e-6 ? times(axis, 1 / sin) : [0, 1, 0] as Vec;
    const turn = (p: Vec) => add(add(times(p, cos), times(cross(u, p), sin)), times(u, dot(u, p) * (1 - cos)));
    const strong = this.tied(b) ? 90 : 160;
    const aims = h.from.map(p => add(foot, turn(sub(p, h.from[0]))));
    if (b.kind === 'fork' && way[1] > .6) { // the hand turns it about itself, so that a bar to the other fork, or else from left to right, lies between the prongs
      const o = w.bodies.find(o => o !== b && o.kind === 'fork' && o.rod.way[1] > .6), d = o ? sub(o.grains[1].x, aims[1]) : [1, 0, 0] as Vec, bar: Vec = Math.hypot(d[0], d[2]) > .12 ? [d[0], 0, d[2]] : [1, 0, 0];
      let side = unit(cross(bar, way)); const now = sub(aims[3], aims[2]); if (dot(side, now) < 0) side = times(side, -1);
      const mid = blend(aims[2], aims[3], .5), high = dot(sub(mid, aims[1]), way), half = Math.hypot(...sub(aims[3], aims[2])) / 2;
      [aims[2], aims[3]] = [-half, half].map(k => add(aims[1], add(times(way, high), times(side, k))));
    }
    b.grains.forEach((_, n) => w.grasps.push({ on: this.hold(b, n), to: aims[n], strong: strong * (n > 1 ? .2 : 1), force: 0 }));
    w.wake();
  }
  private tied(b: FreeBody) { return this.world.lashes.some(l => l.a.rod.body === b || l.b.rod.body === b); }

  /** One end is taken, the other stays where it is. */
  private swing(x: number, y: number) {
    const h = this.hand!, b = h.body, long = b.rod.long, arm = Math.max(.1, (h.end ? h.s : 1 - h.s) * long), { from, way } = this.bench.ray(x, y);
    let pivot: Vec = h.low && b.plant ? b.grains[1 - h.end].x : h.pivot, to: Vec;
    if (!h.low) { // the head is up in the air already: this foot goes where the finger points on the earth
      const g = this.level(x, y, b.r), d = [g[0] - pivot[0], 0, g[2] - pivot[2]] as Vec, far = Math.hypot(...d), high = pivot[1] - b.r, most = high < arm ? Math.sqrt(arm * arm - high * high) : 0;
      to = add([pivot[0], 0, pivot[2]], far > 1e-5 ? times(d, most / far) : [0, 0, 0]); to[1] = most ? b.r : pivot[1] - arm;
      if (far < most) { const up = Math.sqrt(arm * arm - far * far); to = [g[0], b.r, g[2]]; pivot = [pivot[0], b.r + up, pivot[2]]; }
    } else {
      // The finger looks along a line that meets the ball about the foot twice. The near one counts, but never a lean
      // away from the eye: pulled up as far as it goes, a stick simply stands. One that lies pointing away stays there until then.
      const u = unit(way), m = sub(pivot, from), along = dot(m, u), side = dot(m, m) - along * along, inside = arm * arm - side, here = unit([-m[0], 0, -m[2]]);
      const hit = (sign: number) => add(from, times(u, along + sign * Math.sqrt(Math.max(0, inside)))), t = dot(m, here) / dot(u, here), plane = add(from, times(u, t));
      if (h.back && (inside <= 0 || dot(sub(hit(1), pivot), here) > 0)) h.back = false;
      to = h.back ? hit(1) : inside > 0 && dot(sub(hit(-1), pivot), here) > 0 ? hit(-1) : plane;
      if (to[1] < b.r) to = this.level(x, y, b.r); // the near side of the ball lies under the earth
      let d = sub(to, pivot);
      if (d[1] < 0) d[1] = 0;
      d = unit(d);
      if (d[1] > .985) d = [0, 1, 0]; // about upright is upright
      if (b.plant && inside < 0 && Math.sqrt(side) > arm + .10) { this.world.pull(b); this.bench.knock(240, .10, .5); h.how = 'carry'; h.from = b.grains.map(g => [...g.x] as Vec); return this.carry(x, y); }
      to = add(pivot, times(this.onto(b, pivot, x, y) ?? this.meet(b, pivot, d, arm), arm));
    }
    const d = unit(sub(to, pivot)), rise = Math.abs(d[1]);
    this.will = !h.low ? '足を動かして、傾きを変える' : rise > .5 ? '離すと、ここに立つ' : '上へ引くと、起き上がる';
    const foot = h.end ? pivot : add(pivot, times(d, long));
    this.reach(foot, h.end ? d : times(d, -1));
  }
  /** Pointing at another stick up in the air means: lean on it there, however far behind or before it is. */
  private onto(b: FreeBody, pivot: Vec, x: number, y: number): Vec | undefined {
    let best: Vec | undefined, least = .030;
    for (const o of this.world.bodies) if (o !== b && (o.kind === 'stick' || o.kind === 'fork') && !this.world.lying(o)) for (const r of o.rods) {
      const { s, far } = this.along(x, y, r);
      if (far > least || r.at(s)[1] < .12 || this.world.lashed(b.rod, r)) continue;
      // Too short to reach that high: it leans on the other one as high as it can.
      let p = r.at(s), d = sub(p, pivot), long = Math.hypot(...d);
      const down = r.way[1] > 0 ? -.02 : .02;
      for (let n = 1; long > b.long - .012 && s + n * down > 0 && s + n * down < 1; n++) { p = r.at(s + n * down); d = sub(p, pivot); long = Math.hypot(...d); }
      if (long > b.long || long < .3 * b.long || d[1] < .3 * long) continue;
      // Beside it, on the side the stick comes from.
      let n = cross(d, r.way); n = Math.hypot(...n) < .01 * long ? [0, 0, 1] : unit(n);
      const was = sub(blend(b.grains[0].x, b.grains[1].x, .5), p);
      least = far; best = unit(add(d, times(n, (dot(n, was) < 0 ? -1 : 1) * (b.r + r.r + .001))));
    }
    return best;
  }
  /** A stick that comes close to another one comes to lean on it. */
  private meet(b: FreeBody, pivot: Vec, way: Vec, arm: number): Vec {
    let best: Vec | undefined, least = .055;
    const long = b.rod.long, tip = add(pivot, times(way, long));
    for (const o of this.world.bodies) if (o !== b && (o.kind === 'stick' || o.kind === 'fork') && !this.world.lying(o)) for (const r of o.rods) {
      if (this.world.lashed(b.rod, r)) return way;
      const me = { a: { x: pivot }, b: { x: tip } } as FreeRod, { s, t, far } = FreeWorld.nearest(me, r), touch = b.r + r.r + .001, p = r.at(t);
      if (s * long < .15 || p[1] < .08 || far - touch > least || far < 1e-5) continue;
      least = Math.max(0, far - touch);
      const q = blend(pivot, tip, s), n = times(sub(q, p), 1 / far);
      best = unit(sub(add(p, times(n, touch)), pivot));
    }
    return best ?? way;
  }

  /** Places that would cradle a stick laid across them: forks, and the upper corner of two tied sticks. */
  private cradles(not: FreeBody): Vec[] {
    const out: Vec[] = [];
    for (const b of this.world.bodies) if (b.kind === 'fork' && b !== not && b.rod.way[1] > .6) out.push(add(b.grains[1].x, times(b.rod.way, (.012 + not.r) / .468)));
    for (const l of this.world.lashes) {
      const a = l.a.rod, b = l.b.rod, high = (h: Hold) => (h.rod.way[1] > 0 ? 1 - h.s : h.s) * h.rod.long;
      if (a.body === not || b.body === not || Math.abs(a.way[1]) < .5 || Math.abs(b.way[1]) < .5 || Math.min(high(l.a), high(l.b)) < .025) continue;
      out.push(add(blend(a.at(l.a.s), b.at(l.b.s), .5), [0, a.r + not.r + .008, 0]));
    }
    return out;
  }

  /** How high a stick is carried over the earth, at the place where the hand has it. */
  private aloft(b: FreeBody, s: number, way: Vec) {
    const low = Math.min(s * b.long * way[1], (s - 1) * b.long * way[1]) * -1;
    return Math.abs(way[1]) > .6 ? Math.max(s * way[1], (s - 1) * way[1]) * b.long + b.r : Math.max(b.r + .045, -low + b.r + .02);
  }

  private carry(x: number, y: number) {
    const h = this.hand!, b = h.body, round = b.grains.length === 1, grabbed = round ? h.from[0] : blend(h.from[0], h.from[1], h.s);
    if (b.plant) { if (Math.hypot(...sub(this.level(x, y, grabbed[1]), sub(grabbed, h.off))) < .05) return; this.world.pull(b); this.bench.knock(240, .10, .5); }
    if (b.string) { b.string = undefined; }
    const before = this.line ? this.hang : undefined;
    this.hang = undefined; this.line = 0;
    const go = (to: Vec, way?: Vec) => { const w = way ?? (round ? [0, 1, 0] as Vec : unit(sub(h.from[1], h.from[0]))); this.reach(round ? to : sub(to, times(w, h.s * b.long)), w); };
    // Carried upright it is held straight up.
    const upright = (up: number) => { this.will = '離すと、ここに立つ'; const high = (up > 0 ? h.s : 1 - h.s) * b.long + b.r, g = this.level(x, y, high); go([g[0], high, g[2]], [0, up, 0]); };
    if (b.kind === 'meat') {
      if (before) { // pulled down on its vine it comes nearer to the fire
        const p = before.rod.at(before.s), least = this.short(b, before.rod), [a, c] = this.bench.onScreen(p), [, d] = this.bench.onScreen(sub(p, [0, .1, 0])), down = (y - c) / Math.max(.01, d - c) * .1, most = Math.min(.60, p[1] - b.knot[1] - b.tall - .06);
        if (Math.abs(x - a) < (this.fingers ? .08 : .05) && down > -.06 && down < .75 && most > least) { this.will = '上下に動かすと、火との近さが変わる'; this.hang = before; this.line = Math.max(least, Math.min(most, down - b.knot[1])); return go(sub(p, add(b.knot, [0, this.line - .001, 0]))); }
      }
      const tied = this.corded.has(b), on = this.nearest(x, y, .05, ['stick', 'fork'], b);
      if (on && on.rod.at(on.s)[1] > .12 && on.rod === on.body.rod) {
        const end: 0 | 1 = on.s > .5 ? 1 : 0, tip = on.body.kind === 'stick' && on.body.sharp[end] > .55 && Math.min(on.s, 1 - on.s) * on.rod.long < .12 && on.body.plant?.end !== end;
        if (tip) { this.will = '離すと、刺さる'; const in_ = Math.max(.05, b.r * .9) / on.rod.long; this.hang = { rod: on.rod, s: end ? 1 - in_ : in_ }; return go(on.rod.at(this.hang.s)); }
        if (tied) { this.will = '離すと、吊るせる'; this.hang = { rod: on.rod, s: Math.max(.02, Math.min(.98, on.s)) }; this.line = this.short(b, on.rod); return go(sub(on.rod.at(this.hang.s), add(b.knot, [0, this.line - .001, 0]))); }
      }
      const g = this.level(x, y, b.tall + .03); return go([g[0], b.tall + .03, g[2]]);
    }
    const way = unit(sub(h.from[1], h.from[0])), long = b.long;
    if (Math.abs(way[1]) < .6) {
      // Over what could carry it?
      let found: { at: Vec; s: number; far: number }[] = [];
      for (const c of this.cradles(b)) {
        const g = this.level(x, y, c[1]), d = sub(c, g), run = dot(d, way), s = h.s + run / long, far = Math.hypot(...sub(d, times(way, run)));
        if (far < .18 && s > .02 && s < .98) found.push({ at: c, s, far });
      }
      found = found.sort((a, c) => a.far - c.far).slice(0, 2);
      if (found.length < 2 || Math.abs(found[0].s - found[1].s) * long <= .10) found = found.filter(c => c.far < .10).slice(0, 1); // two at once draw it from farther away
      const up = (p: Vec) => add(p, [0, .002, 0]);
      if (found.length === 2 && Math.abs(found[0].s - found[1].s) * long > .10) {
        this.will = '離すと、二か所にのる';
        const [p, q] = found[0].s < found[1].s ? found : [found[1], found[0]], w = unit(sub(q.at, p.at));
        return go(up(add(p.at, times(w, (h.s - p.s) * long))), w);
      }
      if (found.length) this.will = '離すと、片側だけのる';
      if (found.length) return go(up(sub(found[0].at, times(way, (found[0].s - h.s) * long))));
      // Against something that stands?
      const post = this.nearest(x, y, .022, ['stick', 'fork'], b);
      if (post && !this.world.lying(post.body) && Math.abs(post.rod.way[1]) > .5) {
        const p = post.rod.at(post.s), { from } = this.bench.ray(x, y), level = unit([way[0], 0, way[2]]);
        if (p[1] > .07) { this.will = '離すと、手で支える。「蔓でくくる」で止まる'; let n = cross(level, post.rod.way); n = unit(dot(n, sub(from, p)) < 0 ? times(n, -1) : n); return go(add(p, times(n, post.rod.r + b.r + .001)), level); }
      }
    }
    if (Math.abs(way[1]) > (this.tied(b) ? .96 : .86)) return upright(Math.sign(way[1])); // one that only leaned a little is straightened
    // Otherwise a little above the earth.
    const high = this.aloft(b, h.s, way);
    const g = this.level(x, y, high);
    go([g[0] + h.off[0] * .999, high, g[2] + h.off[2]]);
  }

  /** A stone in the hand. Brought down on the head of something upright it drives it into the earth. */
  private pound(x: number, y: number, dt: number) {
    const h = this.hand!, b = h.body, go = (to: Vec) => this.reach(to, [0, 1, 0]);
    let on: FreeBody | undefined, top: Vec = [0, 0, 0], least = .050, high = 0;
    for (const o of this.world.bodies) if ((o.kind === 'stick' || o.kind === 'fork') && Math.abs(o.rod.way[1]) > .55 && !this.world.lying(o)) {
      const head = o.kind === 'fork' ? add(o.grains[1].x, times(o.rod.way, .105)) : o.grains[o.rod.way[1] > 0 ? 1 : 0].x, [a, c] = this.bench.onScreen(head), [, d] = this.bench.onScreen(add(head, [0, .1, 0]));
      const lift = (c - y) / Math.max(.01, c - d) * .1, far = Math.abs(x - a) * (o === this.blow?.on ? .5 : 1);
      if (far < least && lift > -.10 && lift < .32) { least = far; on = o; top = head; high = Math.max(0, lift); }
    }
    this.will = on ? '上げて、下ろすと、打ち込める' : '立てた棒の頭の上へ';
    if (!on) { this.blow = undefined; const g = this.level(x, y, b.r + .05); return go([g[0], b.r + .05, g[2]]); }
    const was = this.blow?.on === on ? this.blow : { on, lift: high, armed: high > .03 };
    if (high > .03) was.armed = true;
    if (was.armed && high < .012) {
      const hard = Math.max(.35, Math.min(1, (was.lift - high) / dt / 1.2)), deep = this.world.drive(on, hard);
      was.armed = false;
      this.bench.knock(deep > .006 ? 340 : 620, .09, .5 + .3 * hard);
    }
    was.lift = high; this.blow = was;
    go(add(top, [0, high + b.r + .004, 0]));
  }

  /** The knife: along an end it makes a point, across it cuts through, and it cuts any vine. */
  private cut(x: number, y: number, was: { x: number; y: number }) {
    const k = this.tool!, w = this.world, g = this.level(x, y, .05), before = this.near;
    k.to = g;
    this.near = undefined;
    const way = Math.hypot(x - was.x, (y - was.y) * 9 / 16);
    let vine: Lash | FreeBody | undefined, least = .020;
    for (const l of w.lashes) { const d = this.gap(x, y, l.a.rod.at(l.a.s)); if (d < least) { least = d; vine = l; } }
    for (const b of w.bodies) if (b.string && !b.string.tip) { const d = this.gap(x, y, blend(b.string.on.rod.at(b.string.on.s), add(b.grains[0].x, b.knot), .5)); if (d < least) { least = d; vine = b; } }
    if (vine) {
      if (this.sawn?.what !== vine) this.sawn = { what: vine, done: 0 };
      this.sawn.done += way / .10;
      k.to = vine instanceof FreeBody ? blend(vine.string!.on.rod.at(vine.string!.on.s), add(vine.grains[0].x, vine.knot), .5) : vine.a.rod.at(vine.a.s);
      this.bench.rubbed(way * .6, 1800);
      if (this.sawn.done >= 1) {
        if (vine instanceof FreeBody) { vine.string = undefined; w.wake(); } else this.loose(vine, k.to);
        this.sawn = undefined; this.bench.knock(1500, .05, .5);
      }
      return;
    }
    this.sawn = undefined;
    let on = this.nearest(x, y, .030, ['stick', 'fork']);
    if (before && this.cutting?.rod === before.rod && this.cutting.done > .12) { const { s, far } = this.along(x, y, before.rod); if (far < .050) on = { body: before.rod.body, rod: before.rod, s, far }; } // it stays on the stick it works on
    if (!on || on.rod !== on.body.rod) return;
    const { body: b, rod, s } = on, long = rod.long, at = rod.at(s);
    k.to = at; this.near = { rod, s };
    if (before?.rod !== rod) { this.steady(b); return; }
    const along = Math.abs(s - before.s) * long, [p, q] = this.bench.onScreen(at), [u, v] = this.bench.onScreen(add(at, times(rod.way, .05))), m = Math.hypot(u - p, (v - q) * 9 / 16) / .05;
    const across = Math.sqrt(Math.max(0, (way / Math.max(.2, m)) ** 2 - along * along)), end: 0 | 1 = s > .5 ? 1 : 0, off = Math.min(s, 1 - s) * long;
    if (along > across && off < .17 && b.plant?.end !== end && !(b.kind === 'fork' && end)) {
      const was = b.sharp[end];
      b.sharp[end] = Math.min(1, was + along / .62);
      if (b.sharp[end] !== was) { this.bench.rubbed(along * 1.6, 1500 + 700 * Math.random()); if (Math.random() < along * 30) this.bench.chip(at); }
    } else if (across > along && b.kind === 'stick' && off > .05 && !this.through) {
      const c = this.cutting?.rod === rod && Math.abs(this.cutting.s - s) * long < .05 ? this.cutting : { rod, s, done: 0 };
      this.cutting = c; k.to = rod.at(c.s);
      c.done += across / .55;
      this.bench.rubbed(across * 1.2, 1000); if (Math.random() < across * 20) this.bench.chip(at);
      if (c.done >= 1) { if (this.left === b) this.letGo(); w.part(b, c.s); this.through = true; this.cutting = this.near = undefined; this.bench.knock(900, .10, .7); w.grasps = w.grasps.filter(o => w.bodies.includes(o.on.rod.body)); }
    } else this.bench.rubbed(along * .5, 1300);
  }
  private loose(l: Lash, at: Vec) {
    const back = this.tools.find(t => t.spent);
    this.world.unlash(l);
    if (back) { back.spent = false; back.at = [...at]; back.to = [at[0] + .05, .003, at[2] + .05]; }
  }
  /** The other hand keeps a stick still while it is worked on. */
  private steady(b: FreeBody) {
    if (this.left === b) return;
    this.world.grasps = this.left ? this.world.grasps.filter(g => g.on.rod.body === this.left) : [];
    b.grains.forEach((g, n) => this.world.grasps.push({ on: this.hold(b, n), to: [...g.x], strong: 30, force: 0 }));
  }

  /** The vine catches where sticks touch. Going round winds it tighter. */
  private wind(x: number, y: number) {
    const v = this.tool!;
    if (this.caught && !this.caught.lash && this.gap(x, y, this.middle(this.caught.spot)) > .16) this.caught = undefined; // pulled away again
    const c = this.caught;
    v.to = this.level(x, y, .04);
    this.near = undefined;
    if (c) {
      const at = this.middle(c.spot), [a, b] = this.bench.onScreen(at), p = x - a, q = (y - b) * 9 / 16, far = Math.hypot(p, q);
      v.to = at;
      if (far > .006) {
        const angle = Math.atan2(q, p);
        if (c.angle !== undefined) { let d = angle - c.angle; if (d > Math.PI) d -= TAU; if (d < -Math.PI) d += TAU; c.turned += d; this.bench.rubbed(Math.abs(d) * .02, 800); }
        c.angle = angle;
        const turns = Math.floor(Math.abs(c.turned) / TAU);
        if (turns >= 1 && !c.lash) { c.lash = this.tie(c.spot, 2); c.turned -= Math.sign(c.turned) * TAU; }
        else if (turns >= 1 && c.lash && c.lash.wraps < 7) { c.turned -= Math.sign(c.turned) * TAU; c.lash.wraps++; this.bench.knock(560 + 60 * c.lash.wraps, .07, .35); }
      }
      return;
    }
    let least = .045;
    for (const s of this.spots()) { const d = this.gap(x, y, s.at) + (this.world.lashed(s.a, s.b) ? .015 : 0); if (d < least) { least = d; this.caught = { spot: s, turned: 0 }; } }
    if (this.caught) { this.bench.knock(900, .04, .25); return; }
    const m = this.nearest(x, y, .03, ['meat']);
    if (m && !this.corded.has(m.body) && !m.body.string) { this.near = { rod: m.rod, s: 0 }; v.to = [...m.body.grains[0].x]; }
  }
  private middle(p: Spot) { return blend(p.a.at(p.s), p.b.at(p.t), .5); }
  private tie(p: Spot, wraps: number) { this.bench.knock(520, .10, .45); return this.world.lash({ rod: p.a, s: p.s }, { rod: p.b, s: p.t }, wraps); }

  // ---- time ----
  advance(dt: number) {
    const w = this.world;
    this.clock += dt; this.asked = Math.max(0, this.asked - dt);
    if (this.chosen && !w.bodies.includes(this.chosen)) this.chosen = undefined;
    if (this.spinning) this.twist(this.spinning * Math.min(.05, dt) * 1.5);
    const job = this.job;
    if (job) { job.t += Math.min(.05, dt); job.go(Math.min(1, job.t / job.long)); if (job.t >= job.long) { this.job = undefined; this.release(); } }
    if (this.hand || this.tool) w.wake();
    w.advance(dt);
    if (w.bump > .30) this.bench.knock(300 + 260 * Math.random(), .10, Math.min(.8, w.bump * .5));
    w.bump = 0;
    for (const t of this.tools) t.at = blend(t.at, t.to, 1 - Math.exp(-dt * (this.tool === t ? 32 : 12)));
    for (const b of w.bodies) if (b.kind === 'meat') {
      const [x, y, z] = b.grains[0].x, side = Math.hypot(x, z), hot = Math.exp(-((side / .15) ** 2)) * (y < .10 ? 1.6 : Math.exp(-(y - .10) / .34));
      if (hot > .10) { b.cooked = Math.min(1.25, b.cooked + dt * hot / 18); if (Math.random() < dt * 5 * hot) this.bench.steam(add(b.grains[0].x, [0, b.r, 0])); this.bench.rubbed(dt * .10 * hot, 3600); }
    }
  }
  /** Cuts that hang over the fire, off the ground. */
  get hanging() { return this.world.bodies.filter(b => b.string && b.grains[0].x[1] > .10 && Math.hypot(b.grains[0].x[0], b.grains[0].x[2]) < .16).length; }

  // ---- what the buttons beside the chosen thing do; the same can be done by hand ----
  private run(long: number, go: (t: number) => void) { this.touched = true; this.tip = ''; this.asked = 0; this.job = { t: 0, long, go }; }
  get busy() { return !!this.job; }
  get holds() { return !!this.hand || !!this.tool; }
  private upright(b: FreeBody) { return Math.abs(b.rod.way[1]) > .96; }
  private mine(l: Lash, b: FreeBody) { return l.a.rod.body === b || l.b.rod.body === b; }
  private get cord() { return this.tools.filter(t => t.kind === 'vine' && !t.spent).at(-1); }
  /** Which end the knife would work on. The one that goes into the earth comes first. */
  private bluntEnd(b: FreeBody): 0 | 1 | undefined { return ([0, 1] as const).find(e => b.sharp[e] < .95 && b.plant?.end !== e && !(b.kind === 'fork' && e)); }
  /** Turns it about its middle until it stands, or lies. */
  private turnTo(b: FreeBody, up: boolean) {
    const way = b.rod.way, mid = b.rod.at(.5), head: 0 | 1 = b.kind === 'fork' || b.sharp[0] >= b.sharp[1] ? 1 : 0, sign = head ? 1 : -1, high = this.upright(b) || way[1] > .2 ? Math.sign(way[1]) : sign;
    const goal: Vec = up ? [0, high, 0] : [Math.sign(way[0]) || 1, 0, .05], end = up ? .5 * b.long + b.r : b.r + .004;
    if (b.plant) this.world.pull(b);
    this.seize(b, .5, 'carry', .5, .5).moved = true;
    this.bench.knock(600, .06, .25);
    this.run(.55, t => { const e = t * t * (3 - 2 * t), d = unit(blend(way, unit(goal), e)), m: Vec = [mid[0], Math.max(mid[1] + (end - mid[1]) * e, .5 * b.long * Math.abs(d[1]) + b.r), mid[2]]; this.reach(sub(m, times(d, .5 * b.long)), d); });
  }
  private whittle(b: FreeBody, end: 0 | 1) {
    const k = this.tools.find(t => t.kind === 'knife')!, was = b.sharp[end];
    this.tool = k; this.steady(b);
    this.run(.4 + 1.0 * (1 - was), t => {
      const d = (.015 + .13 * (.5 + .5 * Math.cos(t * 26))) / b.long, s = end ? 1 - d : d;
      k.to = b.rod.at(s); this.near = { rod: b.rod, s };
      b.sharp[end] = was + (1 - was) * t;
      this.bench.rubbed(.012, 1500 + 700 * Math.random()); if (Math.random() < .25) this.bench.chip(k.to);
    });
  }
  private hammer(b: FreeBody) {
    const near = (o: FreeBody) => Math.hypot(...sub(o.grains[0].x, b.grains[0].x)), stone = this.world.bodies.filter(o => o.kind === 'stone').sort((p, q) => near(p) - near(q))[0], from = [...stone.grains[0].x] as Vec;
    this.seize(stone, 1, 'carry', .5, .5).moved = true;
    const top = () => b.kind === 'fork' ? add(b.grains[1].x, times(b.rod.way, .105)) : b.grains[b.rod.way[1] > 0 ? 1 : 0].x, high = stone.r + .004;
    const side: Vec = [b.grains[0].x[0] + .13, stone.r + .004, b.grains[0].x[2] + .12];
    let hit = false;
    this.run(.95, t => {
      const head = top(), over = add(head, [0, high + .15, 0]), down = add(head, [0, high, 0]);
      if (t < .45) { const e = t / .45; return this.reach(add(blend(from, over, e), [0, .08 * Math.sin(Math.PI * e), 0]), [0, 1, 0]); }
      if (t < .60) return this.reach(blend(over, down, ((t - .45) / .15) ** 2), [0, 1, 0]);
      if (!hit) { hit = true; const deep = this.world.drive(b, 1); this.bench.knock(deep > .006 ? 340 : 620, .09, .8); }
      const e = (t - .60) / .40; this.reach(add(blend(down, side, e), [0, .10 * Math.sin(Math.PI * e), 0]), [0, 1, 0]);
    });
  }
  private bindUp(spot: Spot) {
    const v = this.cord!, had = this.world.lashed(spot.a, spot.b), base = had?.wraps ?? 0, most = Math.min(7, base + 4);
    this.tool = v; this.caught = { spot, turned: 0, lash: had };
    this.run(1.1, t => {
      const at = this.middle(spot), a = t * 4 * TAU, c = this.caught!, want = Math.min(most, base + Math.floor(t * 5));
      v.to = add(at, [.035 * Math.cos(a), 0, .035 * Math.sin(a)]); this.bench.rubbed(.008, 800);
      if (want >= base + 1 && !c.lash) c.lash = this.tie(spot, 1);
      if (c.lash && c.lash.wraps < want) { c.lash.wraps = want; this.bench.knock(560 + 60 * want, .07, .35); }
    });
  }
  get name() { const b = this.chosen; return !b ? '' : b.kind === 'fork' ? '二又の棒' : b.kind === 'stone' ? '石' : b.kind === 'meat' ? '肉' : b.long > .9 ? '長い棒' : b.long > .6 ? '中くらいの棒' : '短い棒'; }
  get actions(): { text: string; act: () => void }[] {
    const b = this.chosen, w = this.world, out: { text: string; act: () => void }[] = [];
    if (!b || this.job || this.hand || this.tool) return out;
    if (b.kind === 'meat') {
      const o = b.string;
      if (o && !o.tip) {
        const least = this.short(b, o.on.rod), most = Math.min(.60, o.on.rod.at(o.on.s)[1] - b.knot[1] - b.tall - .06), to = (long: number) => { const was = o.long; o.long = Math.max(least, Math.min(most, long)); b.grains[0].x[1] += was - o.long; b.grains[0].q = [...b.grains[0].x]; w.wake(); this.bench.knock(500, .06, .3); };
        if (o.long < most - .005) out.push({ text: '火に近づける', act: () => to(o.long + .05) });
        if (o.long > least + .005) out.push({ text: '火から離す', act: () => to(o.long - .05) });
      } else if (!o && !this.corded.has(b) && this.cord) out.push({ text: '蔓をかける', act: () => { this.corded.add(b); this.spend(this.cord!); this.bench.knock(600, .10, .4); } });
      return out;
    }
    if (b.kind === 'stone') return out;
    const tied = this.tied(b), spots = this.spots().filter(s => (s.a.body === b || s.b.body === b) && s.at[1] > .05), open = spots.find(s => !w.lashed(s.a, s.b)), loose = spots.find(s => (w.lashed(s.a, s.b)?.wraps ?? 7) < 7), blunt = this.bluntEnd(b);
    if (open && this.cord) out.push({ text: '蔓でくくる', act: () => this.bindUp(open) });
    else if (loose && this.cord) out.push({ text: 'もっときつく', act: () => this.bindUp(loose) });
    if (!tied && !open) {
      if (!this.upright(b) && !this.cradled(b)) out.push({ text: '立てる', act: () => this.turnTo(b, true) });
      else if (this.upright(b)) out.push({ text: '寝かせる', act: () => this.turnTo(b, false) });
    }
    if (b.plant && Math.abs(b.rod.way[1]) > .55 && b.plant.depth < .12 && w.bodies.some(o => o.kind === 'stone')) out.push({ text: '石で打ち込む', act: () => this.hammer(b) });
    if (blunt !== undefined && !(b.plant && b.kind === 'fork') && (!tied || b.plant)) out.push({ text: b.sharp[1 - blunt] >= .95 ? '反対側もとがらせる' : '先をとがらせる', act: () => this.whittle(b, blunt) });
    if (tied) out.push({ text: '蔓をほどく', act: () => { for (const l of w.lashes.filter(l => this.mine(l, b))) this.loose(l, l.a.rod.at(l.a.s)); this.touched = true; this.bench.knock(1500, .05, .5); } });
    return out.slice(0, 4);
  }

  // ---- help, only when it is asked for ----
  help() {
    const w = this.world, sticks = w.bodies.filter(b => b.kind === 'stick' || b.kind === 'fork'), up = sticks.filter(b => !w.lying(b)), cords = w.bodies.some(b => this.corded.has(b)), can = [
      !this.chosen && '触った物が光って、できることが右に出る',
      !up.length && '棒を選んで「立てる」を押すと、その場に立つ。つかめば、どこへでも運べる',
      '両端の丸い持ち手をつかむと、起こしたり、傾けたりできる',
      '「回す」を押し続けると、向きが変わる。' + (this.fingers ? 'つかんだまま、もう 1 本の指でひねってもよい' : 'つかんだまま、ホイールを回してもよい'),
      up.length > 0 && !sticks.some(b => b.sharp[0] > .5 || b.sharp[1] > .5) && '「先をとがらせる」と、土に深く刺さって倒れにくい',
      up.some(b => b.plant) && !up.some(b => (b.plant?.depth ?? 0) > .07) && '立てた棒は「石で打ち込む」と、深く入る。とがった棒ほどよく入る',
      this.spots().some(s => s.at[1] > .05 && !w.lashed(s.a, s.b)) && '触れ合った棒を選んで「蔓でくくる」と、止まる',
      this.samples && !this.hanging && !cords && '蔓を肉にかけると、棒に吊るせる。とがった棒の先なら、そのまま刺せる',
      cords && !this.hanging && '蔓をかけた肉は、棒の上まで運ぶと吊るせる',
      w.bodies.some(b => b.string && !b.string.tip) && '吊るした肉は、下へ引くか「火に近づける」で、火に近づく',
      'ナイフを持って棒を横切るようにこすると、切り分けられる。蔓も切れる',
      '何もない所をなぞると、まわりを見渡せる。' + (this.fingers ? '2 本の指で広げると近づく' : 'ホイールで近づく'),
    ].filter((t): t is string => !!t);
    this.told = (this.told + 1) % can.length;
    this.tip = can[this.told]; this.asked = 7;
  }
  get caption() {
    if (this.asked > 0) return this.tip;
    if (this.hand && !this.job && !this.spinning) return this.will;
    return this.tool && !this.job ? this.tool.kind === 'knife' ? '棒に沿って動かすと、とがる。横切ると、切れる' : '棒どうしが触れた所か、肉の上へ' : '';
  }

  // ---- what the lesson looks at ----
  /** The two long sticks lie askew, so that there is something to turn. */
  askew() {
    for (const id of ['s0', 's1']) { const b = this.world.bodies.find(b => b.id === id); if (!b) continue; const m = b.rod.at(.5), k = id === 's0' ? 0 : .06, c: Vec = [-.16 - k * .56, m[1], .36 + k * .83]; [-.5, .5].forEach((s, n) => { const g = b.grains[n]; g.x = add(c, times([.825, 0, .565], s * b.long)); g.q = [...g.x]; g.v = [0, 0, 0]; }); }
    this.world.wake();
  }
  look(b: FreeBody) { return { lying: this.world.lying(b), upright: this.upright(b) && !this.world.lying(b), cradled: this.cradled(b), tied: this.tied(b) }; }
  ties(a: FreeBody, b: FreeBody) { return this.world.lashes.some(l => this.mine(l, a) && this.mine(l, b)); }
  cradleOf(b: FreeBody): Vec { return add(b.grains[1].x, times(b.rod.way, .03)); }

  aim(at: (yaw: number, pitch: number, far: number, x: number, y: number, z: number) => Look): Look { const e = this.eye; return at(e.yaw, e.pitch, e.far, .03, .21, .03); }

  // ---- the picture ----
  private rope(id: string, on: Hold, from: Vec) {
    const p = on.rod.at(on.s), way = sub(p, from), side = unit(cross([.3, .1, 1], way));
    this.bench.draw(id + 'line', 0, () => craftParts.cord([0, 0, 0], [1, 0, 0], .0038), from, [way, unit(cross(way, side)), side]);
    this.bench.draw(id + 'loop', Math.round(on.rod.r * 1e4), () => craftParts.lash(2, on.rod.r + .003), sub(p, times(on.rod.way, .006)), FreeCraft.axes(on.rod.way, [0, 0, 1]));
  }
  private static axes(way: Vec, hint: Vec): Axes { let z = sub(hint, times(way, dot(hint, way))); z = Math.hypot(...z) < .01 ? unit(cross(way, [1, .2, .1])) : unit(z); return [cross(way, z), way, z]; }
  paint() {
    const b = this.bench, w = this.world, flat: Axes = [[1, 0, 0], [0, 1, 0], [0, 0, 1]], held = this.hand?.body, lit = (o: FreeBody) => o === held || o === this.chosen || o === this.shine;
    for (const o of w.bodies) {
      const at = o.grains[0].x;
      if (o.kind === 'stone') { b.draw(o.id, 0, () => new CraftShape().stone([0, 0, 0], [o.r * 1.25, o.r, o.r * 1.1], 90 + o.seed).upload(), at, flat, lit(o)); continue; }
      if (o === this.game?.body) {
        const h = this.game.half, on = o.string ?? (o === held && this.hang ? { on: this.hang, tip: !this.line } : undefined), level: Axes = flat;
        if (on?.tip) continue;
        b.draw('sling', Math.round(1e5 * (h[0] + o.knot[0] * 7 + o.knot[1] * 31 + this.game.loops[0].x * 3)), () => freeParts.sling(o.knot, this.game!.loops), at, level);
        if (on) this.rope(o.id, on.on, add(at, o.knot));
        continue;
      }
      if (o.kind === 'meat') {
        const done = Math.round(Math.min(1, o.cooked) * 14);
        b.draw(o.id, done, () => freeParts.meat(o.r, o.seed, done / 14), at, flat, lit(o));
        if (this.corded.has(o)) b.draw(o.id + 'cord', 0, () => freeParts.wrap(2, o.r * .99, o.r * .90), at, FreeCraft.axes([1, 0, 0], [0, 0, 1]));
        const on = o.string?.on ?? (o === held ? this.hang : undefined);
        if (on && !o.string?.tip && this.corded.has(o)) this.rope(o.id, on, add(at, [0, o.r * 1.1, 0]));
        continue;
      }
      const way = o.rod.way, tip = o.sharp.map(s => Math.round(s * 6)), chosen = lit(o);
      if (o.kind === 'fork') b.draw(o.id, tip[0], () => craftParts.stake(tip[0] / 6, o.seed), at, FreeCraft.axes(way, sub(o.grains[3].x, o.grains[2].x)), chosen);
      else b.draw(o.id, tip[0] * 7 + tip[1], () => freeParts.stick(o.long, o.r, o.seed, tip[0] / 6, tip[1] / 6), at, FreeCraft.axes(way, [.13, .2, 1]), chosen);
    }
    if (this.cutting) { const c = this.cutting; b.draw('saw', 0, () => freeParts.saw(.0110), c.rod.at(c.s), FreeCraft.axes(c.rod.way, [0, 0, 1])); }
    w.lashes.forEach(l => {
      const p = l.a.rod, q = l.b.rod, m = p.way, k = dot(m, q.way) < 0 ? times(q.way, -1) : q.way, at = blend(p.at(l.a.s), q.at(l.b.s), .5), u = unit(add(m, k)), side = unit(cross(m, Math.abs(dot(m, k)) > .995 ? [0, 1, .1] : k)), id = 'tie' + p.body.id + q.body.id;
      const make = () => freeParts.wrap(.6 + l.wraps * .8, (p.r + q.r) + .003, Math.max(p.r, q.r) * 1.4 + .003);
      b.draw(id, l.wraps, make, at, [side, u, cross(side, u)]);
      if (Math.abs(dot(m, k)) < .85) { const v = cross(side, u); b.draw(id + 'x', l.wraps, make, at, [side, v, cross(side, v)]); }
    });
    for (const t of this.tools) if (!t.spent) {
      if (t.kind === 'vine') b.draw(t.id, 0, () => craftParts.coilOfVine(t.id.charCodeAt(1)), t.at, flat, t === this.tool);
      else {
        const on = this.near?.rod, axes: Axes = this.tool !== t ? [unit([.96, 0, .27]), [0, .12, -.99], [0, .99, .12]] : on || this.sawn ? [unit([.28, .30, -.91]), [0, 0, 0], [0, 0, 0]] : [unit([.9, .2, .3]), [0, 0, 0], [0, 0, 0]];
        if (this.tool === t) { const { from } = b.ray(.5, .5), away = unit(sub(t.at, from)); axes[0] = unit(add(cross(away, [0, 1, 0]), times(away, .5))); axes[0] = times(axes[0], -1); axes[2] = unit(cross(axes[0], [0, 1, 0])); axes[1] = cross(axes[2], axes[0]); }
        b.draw(t.id, 0, craftParts.knife, this.tool === t ? add(t.at, [0, on ? on.r * .7 : 0, 0]) : t.at, axes, false);
      }
    }
    // With a vine in the hand, the places it could hold shine softly.
    const mark = (at: Vec, r: number) => b.draw('mark' + Math.round(r * 1000), 0, () => craftParts.ring(r), at, flat, false, false);
    if (this.tool?.kind === 'vine') for (const s of this.spots()) if (!w.lashed(s.a, s.b)) mark(s.at, this.caught?.spot.a === s.a && this.caught.spot.b === s.b ? .034 : .026);
    if (this.near && this.tool?.kind === 'vine') mark(this.near.rod.a.x, .060);
    // An end in the hand: the ring shows what stays where it is. It doubles once the stick would stand there.
    const h = this.hand;
    if (h?.how === 'swing' && h.low) { const foot = h.body.grains[1 - h.end].x, at: Vec = [foot[0], .006, foot[2]], up = h.end ? h.body.rod.way[1] : -h.body.rod.way[1]; mark(at, .036); if (up > .5 && !(h.body.kind === 'fork' && !h.end)) mark(at, .056); }
    if (h?.how === 'carry' && !this.hang && !this.job && h.moved && h.body.kind !== 'stone') { const [x, , z] = this.round(h.body) ? h.body.grains[0].x : h.body.plant || this.upright(h.body) ? h.body.grains[h.body.rod.way[1] > 0 ? 0 : 1].x : h.body.rod.at(h.s); mark([x, .006, z], .044); }
    if (this.aimAt) mark(this.aimAt, .075);
    if (this.hang) mark(this.hang.rod.at(this.hang.s), .026);
  }
}
