// What is built of stone and earth by hand: a flat stone across the ring with a second one behind it, or a pit
// beside the fire where a cut steams in leaves under the earth. Places and sizes are those of WebCampfire.cs,
// so that nothing jumps when the game takes it over. Metres from the middle of the clearing.
type OvenStep = 'yard' | 'raise' | 'dig' | 'rake' | 'wrap' | 'cover' | 'clear' | 'open';
type OvenKind = 'none' | 'hearth' | 'pit';

/** Earth about the pit: what was taken out and what was thrown back, on a fine grid. */
class EarthField {
  static readonly cells = 44;
  static readonly step = .010;
  readonly cut = new Float32Array((EarthField.cells + 1) ** 2);
  readonly fill = new Float32Array(this.cut.length);
  version = 0;
  private food: Vec = [.06, .03, .04];
  private top = 0;

  static depth(r2: number) { return .075 * clamp01((.015625 - r2) / .007); }
  /** How high the finished mound stands over the level ground. */
  private mound(x: number, z: number) {
    const d = Math.max(0, Math.hypot(Math.max(0, Math.abs(x) - this.food[0]), Math.max(0, Math.abs(z) - this.food[2])) - .012);
    return Math.max(0, (Math.max(.022, this.top + .020) + .004) * Math.exp(-((d / .075) ** 2)) - .004);
  }
  holds(food: Vec, bottom: number) { this.food = food; this.top = bottom + 2 * food[1]; }
  ground(x: number, z: number) { return -EarthField.depth(x * x + z * z); }

  /** Works the earth under a round brush. `goal` 1 digs, 2 throws earth on, 3 wipes it off. Returns the share that is done. */
  work(x: number, z: number, amount: number, goal: 1 | 2 | 3, wide = .056) {
    const { cells, step } = EarthField, half = cells / 2;
    let done = 0, all = 0;
    for (let j = 0, n = 0; j <= cells; j++) for (let k = 0; k <= cells; k++, n++) {
      const px = (k - half) * step, pz = (j - half) * step, near = 1 - ((px - x) ** 2 + (pz - z) ** 2) / (wide * wide);
      const most = goal === 1 ? EarthField.depth(px * px + pz * pz) : this.full(px, pz);
      if (most <= 0) continue;
      if (near > 0) {
        const by = amount * near * (.7 + .6 * spot(px * 60, pz * 60, goal));
        if (goal === 1) this.cut[n] = Math.min(most, this.cut[n] + by);
        else if (goal === 2) this.fill[n] = Math.min(most, this.fill[n] + by * 1.8);
        else this.fill[n] = Math.max(0, this.fill[n] - by * 1.8);
      }
      all += most;
      done += goal === 1 ? this.cut[n] : goal === 2 ? this.fill[n] : most - this.fill[n];
    }
    this.version++;
    return all ? done / all : 1;
  }
  private full(x: number, z: number) { return EarthField.depth(x * x + z * z) + this.mound(x, z); }
  /** Brings everything to its end. */
  finish(goal: 1 | 2 | 3) { for (let n = 0; n < 60; n++) this.work(0, 0, .02, goal, 9); }
  reset() { this.cut.fill(0); this.fill.fill(0); this.version++; }

  mesh() {
    const { cells, step } = EarthField, half = cells / 2, wide = cells + 1, s = new CraftShape();
    const high = (k: number, j: number) => {
      if (k < 0 || j < 0 || k > cells || j > cells) return 0;
      const n = j * wide + k, loose = this.cut[n] + this.fill[n];
      return this.fill[n] - this.cut[n] + (loose > .0005 ? .0045 * (spot(k * .9, j * .9, 3) - .5) + .003 * (spot(k * 2.3, j * 2.3, 8) - .5) : 0);
    };
    // Three rows beyond the worked ground sink away under the clearing, so that the rim has no cut edge.
    const worked = (k: number, j: number) => { const x = (k - half) * step, z = (j - half) * step; return Math.hypot(x, z) < .134 || this.fill[j * wide + k] > .001; };
    const on = new Uint8Array(wide * wide);
    for (let j = 0, n = 0; j < wide; j++) for (let k = 0; k < wide; k++, n++) {
      let off = 9;
      for (let b = -3; b <= 3; b++) for (let a = -3; a <= 3; a++) if (k + a >= 0 && j + b >= 0 && k + a < wide && j + b < wide && worked(k + a, j + b)) off = Math.min(off, Math.hypot(a, b));
      on[n] = +(off < 3.2);
      const y = high(k, j), damp = clamp01(this.cut[n] / .06) * (1 - clamp01(this.fill[n] / .03)), brink = off ? .0018 - .0022 * off + .0042 * (spot(k * .8, j * .8, 5) - .5) : .0006;
      s.point([(k - half) * step, y + brink, (j - half) * step], unit([high(k - 1, j) - high(k + 1, j), 2 * step, high(k, j - 1) - high(k, j + 1)]), Stuff.Soil, damp, 0);
    }
    for (let j = 0; j < cells; j++) for (let k = 0; k < cells; k++) {
      const a = j * wide + k, b = a + wide;
      if (on[a] && on[a + 1] && on[b] && on[b + 1]) s.i.push(a, b, b + 1, a, b + 1, a + 1);
    }
    if (!s.i.length) s.i.push(0, 0, 0);
    return s.upload();
  }
}

class OvenPart {
  at: Vec; to: Vec; turn: number; toTurn: number; lean: number; toLean: number;
  used = false;
  constructor(readonly id: string, readonly kind: 'slab' | 'spade' | 'leaves', readonly home: Vec, readonly rest: number, readonly near: number) {
    this.at = [...home]; this.to = [...home]; this.turn = this.toTurn = rest; this.lean = this.toLean = 0;
  }
  goHome() { this.to = this.home; this.toTurn = this.rest; this.toLean = 0; }
}

class CraftOven {
  static readonly pit: Vec = [-.245, 0, 0];
  static readonly heap: Vec = [-.29, 0, -.41];
  static readonly deck = .080;

  step: OvenStep = 'yard';
  since = 0;
  /** How far the second stone stands up. */
  wall = 0;
  roof = false;
  readonly earth = new EarthField();
  private parts: OvenPart[] = [];
  private dug = 0;
  private embers = 0;
  private folds = [0, 0, 0, 0]; // left, right, back, front
  private fold = -1;
  private buried = 0;
  private half: Vec = [.06, .03, .04];
  private bottom = -.04;
  private held?: { part: OvenPart; off: Vec };
  private last?: { x: number; y: number; at: Vec; moved: number };
  private crumbs = 0;
  private sweep: Vec = [0, 0, 0];

  constructor(private readonly bench: RigBench, private readonly act: {
    crumb(at: Vec, way: Vec, glowing?: boolean): void; steam(at: Vec): void; finished(what: 'buried' | 'opened'): void; pitBegins(): void;
  }) { this.reset(); }

  reset() {
    this.parts = [
      new OvenPart('slab0', 'slab', [.44, .016, -.37], .22, .15), new OvenPart('slab1', 'slab', [.80, .016, -.33], -.14, .15),
      new OvenPart('spade', 'spade', [.00, .016, -.49], .04, .24), new OvenPart('leaves', 'leaves', [-.30, .004, .42], .2, .10),
    ];
    this.step = 'yard'; this.since = this.wall = this.dug = this.embers = this.buried = 0;
    this.roof = false; this.folds = [0, 0, 0, 0]; this.fold = -1;
    this.earth.reset(); this.held = this.last = undefined;
  }

  get done(): OvenKind { return this.embers >= 1 ? 'pit' : this.roof ? 'hearth' : 'none'; }
  get begun(): OvenKind { return this.dug > 0 || this.step === 'dig' ? 'pit' : this.roof || this.wall > 0 ? 'hearth' : 'none'; }
  get busy() { return this.step !== 'yard'; }
  get carries() { return !!this.held; }
  /** The work at a pit that the game already has. */
  get serving() { return ['wrap', 'cover', 'clear', 'open'].includes(this.step); }
  private part(id: string) { return this.parts.find(p => p.id === id)!; }

  /** A cut lies in the pit. */
  wrap(half: Vec, bottom: number) {
    this.half = half; this.bottom = bottom; this.folds = [0, 0, 0, 0]; this.buried = 0;
    this.earth.fill.fill(0); this.earth.holds(half, bottom); this.earth.version++;
    this.part('leaves').used = true;
    this.go('wrap');
  }
  unearth(half: Vec, bottom: number) {
    this.half = half; this.bottom = bottom; this.folds = [1, 1, 1, 1]; this.buried = 1;
    this.earth.holds(half, bottom); this.earth.finish(2);
    this.go('clear');
  }

  private go(step: OvenStep) { this.step = step; this.since = 0; this.fold = -1; }
  stop() { if (this.step === 'raise' && this.wall < 1) { this.wall = 0; const s = this.part('slab1'); s.used = false; s.goHome(); } this.step = 'yard'; this.since = 0; this.held = this.last = undefined; this.tidy(); }
  private tidy() { for (const p of this.parts) if (!p.used) p.goHome(); }
  private finish(what: string, text: string) { this.bench.learnt(what); this.bench.speak(text); this.step = 'yard'; this.since = 0; this.tidy(); }

  // ---- the hand ----
  private pick(x: number, y: number) {
    let best: OvenPart | undefined, least = 1;
    for (const p of this.parts) {
      if (p.used || p.kind === 'leaves' && this.begun !== 'none') continue;
      const [a, b] = this.bench.onScreen(p.at), [c] = this.bench.onScreen(add(p.at, [p.near, 0, 0]));
      let d = Math.hypot(x - a, (y - b) * 9 / 16 * 1.25) / Math.max(.03, Math.abs(c - a));
      if (p.kind === 'spade') { // a long thing: how far from its line
        const way: Vec = [.21 * Math.cos(p.rest), 0, -.21 * Math.sin(p.rest)], [e, f] = this.bench.onScreen(sub(p.at, way)), [g, h] = this.bench.onScreen(add(p.at, way));
        const ux = g - e, uy = (h - f) * 9 / 16, vx = x - e, vy = (y - f) * 9 / 16, t = clamp01((ux * vx + uy * vy) / Math.max(1e-6, ux * ux + uy * uy));
        d = Math.hypot(vx - ux * t, vy - uy * t) / .026;
      }
      if (d < least) { least = d; best = p; }
    }
    return best;
  }

  /** True when the hand took something of these things. */
  down(x: number, y: number) {
    const at = this.bench.ground(x, y);
    this.last = { x, y, at, moved: 0 };
    if (this.step === 'wrap' || this.step === 'open') {
      let least = .13;
      this.fold = -1;
      this.folds.forEach((t, n) => {
        if (this.step === 'wrap' && t >= 1) return;
        const [a, b] = this.bench.onScreen(this.tip(n, t)), d = Math.hypot(x - a, (y - b) * 9 / 16);
        if (d < least) { least = d; this.fold = n; }
      });
      return true;
    }
    if (this.step !== 'yard') return true;
    const part = this.pick(x, y);
    if (part) this.held = { part, off: sub(part.at, at) }; else this.last = undefined;
    return !!part;
  }

  move(x: number, y: number) {
    const l = this.last, b = this.bench;
    if (!l) return;
    const at = b.ground(x, y), far = Math.hypot(at[0] - l.at[0], at[2] - l.at[2]), across = Math.hypot(x - l.x, (y - l.y) * 9 / 16), p = sub(at, CraftOven.pit);
    const inside = Math.hypot(p[0], p[2]) < .21;
    l.moved += across;
    this.sweep = at;
    if (this.held && l.moved > .006) {
      const q = this.held.part, to = add(at, this.held.off);
      q.to = [Math.max(-.95, Math.min(.5, to[0])), q.kind === 'slab' ? .13 : .06, Math.max(-.6, Math.min(.60, to[2]))];
      if (q.kind === 'slab') q.toTurn = Math.hypot(to[0], to[2]) < .40 ? 0 : q.rest;
    } else if (this.step === 'raise') {
      this.wall = clamp01(Math.max(this.wall, .12) + (l.y - y) / .22);
      if (this.wall >= 1) { b.knock(420, .16, .7); this.part('slab1').toLean = 1; this.finish('raise-stone', '奥の石が立った。火の熱をはね返す'); }
    } else if (this.step === 'dig' && inside) {
      b.rubbed(far * 1.5, 620);
      this.loose(far, at, [CraftOven.heap[0] - at[0], 0, CraftOven.heap[2] - at[2]]);
      this.strokes(l.at, at, (x1, z1, part) => { this.dug = this.earth.work(x1, z1, part * .60, 1); });
      if (this.dug > .80) { this.earth.finish(1); this.dug = 1; b.knock(180, .25, .6); b.learnt('dig'); b.speak('穴が掘れた。次は炭'); this.go('rake'); }
    } else if (this.step === 'rake') {
      const left = l.at[0] - at[0];
      if (left > 0 && at[0] < .16 && at[0] > -.34 && Math.abs(at[2]) < .16) {
        this.embers = Math.min(1, this.embers + left / .78);
        b.rubbed(left * 2, 1300);
        this.loose(left * 1.3, at, [-.5, 0, 0], true);
        if (this.embers >= 1) this.finish('rake', '炭の入った穴ができた。肉を葉で包んで蒸せる');
      }
    } else if (this.step === 'wrap' && this.fold >= 0) {
      const way = this.out(this.fold), pull = -(way[0] * (at[0] - l.at[0]) + way[2] * (at[2] - l.at[2])) + Math.max(0, l.y - y) * .10;
      const was = this.folds[this.fold], now = clamp01(was + pull / .15);
      this.folds[this.fold] = now;
      b.rubbed(Math.abs(now - was) * .12, 3400);
      if (now >= 1) this.folded();
    } else if (this.step === 'cover' || this.step === 'clear') {
      const clear = this.step === 'clear';
      if (inside || clear && Math.hypot(p[0], p[2]) < .26) {
        b.rubbed(far * 1.3, 760);
        this.loose(far * (clear ? 1 : 1.6), clear ? at : add(at, [0, .10, 0]), clear ? [CraftOven.heap[0] - at[0], 0, CraftOven.heap[2] - at[2]] : [0, -1, 0]);
        this.strokes(l.at, at, (x1, z1, part) => { const t = this.earth.work(x1, z1, part * .75, clear ? 3 : 2, .064); this.buried = clear ? 1 - t : t; });
        if (!clear && this.buried > .82) { this.earth.finish(2); this.buried = 1; b.knock(150, .3, .8); b.learnt('cover'); b.speak('埋まった。中で蒸し焼きになる'); this.step = 'yard'; this.act.finished('buried'); }
        if (clear && this.buried < .18) { this.earth.finish(3); this.buried = 0; b.learnt('clear'); this.go('open'); }
      }
    } else if (this.step === 'open' && this.fold >= 0 && l.moved > .03) this.opened();
    Object.assign(l, { x, y, at });
  }
  private strokes(a: Vec, b: Vec, act: (x: number, z: number, part: number) => void) {
    const far = Math.hypot(b[0] - a[0], b[2] - a[2]), n = Math.min(12, Math.ceil(far / .02));
    for (let k = 1; k <= n; k++) { const q = sub(blend(a, b, k / n), CraftOven.pit); act(q[0], q[2], Math.min(far, .30) / n); }
  }
  private loose(far: number, at: Vec, way: Vec, glowing = false) {
    this.crumbs += far;
    for (; this.crumbs > .035; this.crumbs -= .035) this.act.crumb(at, way, glowing);
  }
  private folded() {
    this.folds[this.fold] = 1;
    this.fold = -1;
    this.bench.knock(2600, .06, .18);
    if (this.folds.every(t => t >= 1)) { this.bench.knock(900, .09, .4); this.bench.learnt('wrap'); this.bench.speak('葉で包んだ。土で埋めよう'); this.go('cover'); }
  }
  private opened() {
    if (this.step !== 'open') return;
    this.step = 'yard'; this.since = 0;
    for (let n = 0; n < 9; n++) this.act.steam(add(CraftOven.pit, [.10 * (Math.random() - .5), this.bottom + 2 * this.half[1], .08 * (Math.random() - .5)]));
    this.opening = .001;
    this.bench.learnt('open'); this.bench.speak('湯気が上がった');
    this.act.finished('opened');
  }
  private opening = 0;

  up(cancelled: boolean) {
    const l = this.last, held = this.held;
    this.last = this.held = undefined;
    if (!l || cancelled) { if (!this.busy) this.tidy(); return; }
    if (this.step === 'wrap' && this.fold >= 0) { if (l.moved < .012 || this.folds[this.fold] > .5) this.folded(); else this.folds[this.fold] = 0; this.fold = -1; return; }
    if (this.step === 'open' && this.fold >= 0) return this.opened();
    if (!held) return;
    this.use(held.part, l.moved < .012);
    if (!this.busy) this.tidy();
  }

  /** What may not be begun beside the other things, or ''. Set by the yard. */
  blocked: () => string = () => '';
  private use(p: OvenPart, tap: boolean) {
    const b = this.bench, near = Math.hypot(p.to[0], p.to[2]) < .32, atPit = Math.hypot(p.to[0] - CraftOven.pit[0], p.to[2] - CraftOven.pit[2]) < .30;
    if (p.kind === 'leaves') return b.speak('大きな葉は、肉を包む時に使う');
    if (!tap && !(p.kind === 'slab' ? near : near || atPit)) return;
    const no = this.blocked();
    if (no) return b.speak(no);
    if (p.kind === 'slab') {
      if (this.begun === 'pit') return b.speak('先に、穴を「元に戻す」で埋めよう');
      if (!this.roof) {
        p.used = this.roof = true; p.to = [0, CraftOven.deck + .016, 0]; p.toTurn = 0;
        b.knock(1300, .10, .8); b.learnt('roof'); b.speak('平たい石が渡った。熱くなれば、上で肉が焼ける');
      } else {
        p.used = true; p.to = [0, .016, -.222]; p.toTurn = 0;
        b.knock(900, .08, .5); b.learnt('wall'); this.go('raise');
      }
    } else {
      if (this.begun === 'hearth') return b.speak('先に、かまどを「元に戻す」で崩そう');
      if (this.done === 'pit') return b.speak('穴はもうできている');
      b.learnt('dig-take');
      if (this.dug < 1) this.act.pitBegins();
      this.go(this.dug < 1 ? 'dig' : 'rake');
    }
  }

  advance(dt: number) {
    this.since += dt;
    if (this.opening) this.opening = Math.min(1, this.opening + dt / .5);
    for (const p of this.parts) {
      const mine = this.held?.part === p, quick = 1 - Math.exp(-dt * (mine ? 22 : 9)), lift = mine ? 0 : .22 * Math.min(.6, Math.hypot(p.to[0] - p.at[0], p.to[2] - p.at[2]));
      p.at = blend(p.at, add(p.to, [0, lift, 0]), quick);
      p.turn += (p.toTurn - p.turn) * quick;
    }
  }

  // ---- words, eye and the hand that shows how ----
  private get next(): 'wall' | 'dig' | 'rake' | '' { return this.begun === 'hearth' ? this.wall < 1 ? 'wall' : '' : this.begun === 'pit' ? this.dug < 1 ? 'dig' : this.embers < 1 ? 'rake' : '' : ''; }
  /** The yard names one of the ways at a time while nothing is begun: 2 the stone, 3 the pit. */
  offer = -1;
  longLeaf = false;

  caption(): string {
    switch (this.step) {
      case 'raise': return '下から上へ引いて、石を起こす';
      case 'dig': return '掘り棒で何度もなぞって、穴を掘る';
      case 'rake': return '火から穴へ、燃えた炭をかき寄せる';
      case 'wrap': return '葉の先をつまんで、肉にかぶせる';
      case 'cover': return '何度もなぞって、土をかぶせる';
      case 'clear': return 'なぞって、土をどける';
      case 'open': return '葉をつまんで、開く';
    }
    switch (this.next) {
      case 'wall': return 'このままでも焼ける。もう 1 枚を奥に立てると、熱が逃げない';
      case 'dig': return '掘り棒で、穴の続きを掘る';
      case 'rake': return '掘り棒で、炭を穴へ寄せる';
    }
    return this.done === 'pit' ? '肉を取ってきて、葉で包もう' : 'かまどができた。肉を石の上で焼ける';
  }

  aim(at: (yaw: number, pitch: number, far: number, x: number, y: number, z: number) => Look): Look | undefined {
    const [x] = CraftOven.pit;
    switch (this.step) {
      case 'raise': return at(.16, .46, 1.10, 0, .07, -.10);
      case 'dig': return at(-.10, .92, .92, x - .02, 0, -.03);
      case 'rake': return at(-.10, .86, 1.00, x + .12, 0, -.01);
      case 'wrap': case 'open': return at(-.12, .84, .74, x, .01, .01);
      case 'cover': case 'clear': return at(-.14, .74, .92, x, .02, -.03);
    }
    return undefined;
  }

  lesson(): Lesson | undefined {
    const drag = (a: Vec, b: Vec) => (t: number): [Vec, boolean] => { const u = ease((t - .15) / .6); return [add(blend(a, b, u), [0, .06 * Math.sin(Math.PI * u), 0]), t > .1 && t < .82]; };
    const pit = CraftOven.pit, sweep = (t: number): [Vec, boolean] => [add(pit, [.075 * Math.cos(t * TAU * 2), .01, .060 * Math.sin(t * TAU * 2 + .6) + .02 * Math.sin(t * TAU * 4)]), true];
    switch (this.step) {
      case 'raise': return { what: 'raise-stone', path: t => { const u = ease(t * 2 % 1 / .7); return [[0, .02 + .17 * u, -.20], t * 2 % 1 < .74]; } };
      case 'dig': return { what: 'dig', path: sweep };
      case 'rake': return { what: 'rake', path: t => { const u = t * 2 % 1; return [[.06 - .28 * ease(u / .7), .02, .01], u < .74]; } };
      case 'wrap': { const n = this.folds.findIndex(f => f < 1); return n < 0 ? undefined : { what: 'wrap', path: drag(this.tip(n, 0), add(pit, [0, this.bottom + 2 * this.half[1], 0])) }; }
      case 'cover': return { what: 'cover', path: sweep };
      case 'clear': return { what: 'clear', path: sweep };
      case 'open': return { what: 'open', path: t => { const u = ease(t * 2 % 1 / .7), a = add(pit, [0, this.bottom + 2 * this.half[1], .01]); return [blend(a, add(a, [.14, 0, .05]), u), t * 2 % 1 < .74]; } };
    }
    switch (this.next) {
      case 'wall': return { what: 'wall', path: drag(this.part('slab1').at, [0, .04, -.22]) };
      case 'dig': case 'rake': return { what: 'dig-take', path: drag(this.part('spade').at, pit) };
    }
    if (this.offer === 2) return { what: 'roof', path: drag(this.part('slab0').at, [0, .10, 0]) };
    if (this.offer === 3) return { what: 'dig-take', path: drag(this.part('spade').at, pit) };
    return undefined;
  }

  // ---- the leaves about the cut ----
  private out(n: number): Vec { return [[-1, 0, 0], [1, 0, 0], [0, 0, -1], [0, 0, 1]][n] as Vec; }
  private course(n: number, t: number, count: number): Vec[] {
    const way = this.out(n), reach = (n < 2 ? this.half[0] : this.half[2]) + .007, tall = 2 * this.half[1] + .006, whole = reach + tall + reach + .045;
    const list: Vec[] = [];
    let r = 0, y = this.bottom - .002, turn = 0;
    const ds = whole / (count - 1), soft = (s: number, at: number) => { const u = clamp01((s - at + .012) / .024); return u * u * (3 - 2 * u); };
    for (let k = 0; k < count; k++) {
      const s = k * ds;
      list.push([way[0] * r, y, way[2] * r]);
      // It follows the bank of the pit while it lies open, and bends up and over while it is folded.
      const lies = Math.atan2(this.earth.ground(r + .012, 0) + .004 - Math.min(y, .004), .012), a = clamp01(t * 1.6), b = clamp01(t * 2.2 - 1.2);
      turn = s < reach - .006 ? 0 : lerp(Math.max(0, lies), Math.PI / 2 * soft(s, reach) * a + Math.PI / 2 * soft(s, reach + tall) * b, clamp01(t * 4));
      r += Math.cos(turn) * ds; y += Math.sin(turn) * ds;
      if (t < .25) y = Math.max(y, this.earth.ground(r, 0) + .003);
    }
    return list;
  }
  private tip(n: number, t: number): Vec { const c = this.course(n, t, 22); return add(CraftOven.pit, c[16]); }
  private flap(n: number, t: number) {
    const s = new CraftShape(), count = 22, line = this.course(n, t, count), way = this.out(n), side: Vec = [-way[2], 0, way[0]], across = 8;
    const wide = Math.max(.046, (n < 2 ? this.half[2] : this.half[0]) + .018), layer = .0016 * (n + 1) * clamp01(t * 3);
    const at = (k: number, u: number): Vec => {
      const f = k / (count - 1), w = wide * Math.min(1, 1.16 * Math.sqrt(Math.max(0, 1 - f ** 3.2))) * (1 + .03 * Math.sin(k * 2.1 + n));
      const a = line[Math.max(0, k - 1)], b = line[Math.min(count - 1, k + 1)], d = unit(sub(b, a)), up = unit(cross(side, d)), lift = dot(up, [0, 1, 0]) < 0 && t < .2 ? -1 : 1;
      const droop = -.016 * t * u * u * clamp01((f - .30) * 3) + .010 * (1 - t) * u * u + .0016 * Math.sin(f * 40 + 5 * Math.abs(u));
      return add(add(line[k], times(side, u * w)), times(up, (layer + .0014 * (1 - Math.abs(u)) + droop) * -lift));
    };
    for (let k = 0; k < count; k++) for (let j = 0; j <= across; j++) {
      const u = j / across * 2 - 1, p = at(k, u), e = .02;
      const nn = unit(cross(sub(at(k, Math.min(1, u + e)), at(k, Math.max(-1, u - e))), sub(at(Math.min(count - 1, k + 1), u), at(Math.max(0, k - 1), u))));
      s.point(p, Number.isFinite(nn[0]) ? nn : [0, 1, 0], Stuff.Leaf, .5 + .5 * u, k / (count - 1), 0, [k / count * .3, .01 * n, u * .06]);
    }
    for (let k = 0; k < count - 1; k++) for (let j = 0; j < across; j++) { const a = k * (across + 1) + j, b = a + across + 1; s.i.push(a, b, b + 1, a, b + 1, a + 1); }
    return s.upload();
  }

  // ---- the picture ----
  paint() {
    const b = this.bench, flat: Axes = [[1, 0, 0], [0, 1, 0], [0, 0, 1]], yard = this.step === 'yard' && !this.held, next = this.next, pit = CraftOven.pit;
    for (const p of this.parts) {
      const c = Math.cos(p.turn), s = Math.sin(p.turn);
      let at = p.at, axes: Axes = [[c, 0, -s], [0, 1, 0], [s, 0, c]];
      const wanted = yard && (p.id === 'slab0' && this.offer === 2 && !this.roof || p.id === 'slab1' && (next === 'wall' && !p.used || this.offer === 2) || p.kind === 'spade' && (next === 'dig' || next === 'rake' || this.offer === 3));
      if (p.kind === 'leaves') { if (!p.used) b.draw(p.id, 0, () => woodParts.green(this.longLeaf), at, axes, false); continue; }
      if (p.kind === 'slab') {
        if (p.id === 'slab1' && p.used) {
          const a = this.wall * Math.PI / 2 * .985, up = Math.sin(a), on = Math.cos(a);
          at = [p.at[0], p.at[1] - .016 + .016 * on + .09 * up, p.at[2] + .09 * (on - 1) * .5]; axes = [[1, 0, 0], [0, on, up], [0, -up, on]];
        }
        b.draw(p.id, 0, () => craftParts.slab(p.id === 'slab0' ? 5 : 9), at, axes, wanted);
      } else {
        if (this.step === 'dig' || this.step === 'rake') {
          const g = this.last ? this.sweep : add(pit, [.05 * Math.sin(this.since * 1.2), 0, .03]), q = sub(g, pit);
          at = [g[0], this.step === 'dig' ? Math.max(-.07, this.earth.ground(q[0], q[2]) * this.dug) + .004 : .012, g[2]];
          const way = unit([.30, .80, .42]), z = unit(sub([0, 0, 1], times(way, way[2])));
          b.draw(p.id, 0, craftParts.spade, at, [cross(way, z), way, z], false);
          continue;
        }
        b.draw(p.id, 0, craftParts.spade, add(at, [-.31, 0, 0]), [[0, -1, 0], [1, 0, 0], [0, 0, 1]], wanted);
      }
    }
    if (this.dug > 0) {
      b.draw('pit', this.earth.version, () => this.earth.mesh(), pit, flat);
      const heap = Math.round((this.dug * (1 - .9 * this.buried)) * 12) / 12;
      if (heap > 0) b.draw('heap', heap, () => craftParts.heap(heap), CraftOven.heap, flat);
    }
    const coals = Math.ceil(this.embers * 7);
    if (coals && this.buried < .6) b.draw('embers', coals, () => craftParts.embers(coals / 7), add(pit, [0, -.073, 0]), flat, false, false);
    if (this.serving || this.opening && this.opening < 1) for (let n = 0; n < 4; n++) {
      const t = Math.round((this.opening ? 1 - this.opening : this.folds[n]) * 30) / 30;
      if (this.buried < .9) b.draw('flap' + n, t * 1000 + Math.round(this.half[0] * 1e5), () => this.flap(n, t), pit, flat, this.step === 'wrap' && this.fold < 0 && t < 1);
    }
    const h = this.held?.part, ring = (at: Vec, wide = 1) => b.draw('goal', wide, () => craftParts.ring(.11 * wide), at, flat, false, false);
    if (h?.kind === 'slab' && !this.blocked() && this.begun !== 'pit') ring(this.roof ? [0, .006, -.222] : [0, CraftOven.deck + .004, 0]);
    else if (h?.kind === 'spade' && this.begun !== 'hearth' || this.step === 'dig' && this.dug < .15) ring(add(pit, [0, .006, 0]), 1.14);
  }
}
