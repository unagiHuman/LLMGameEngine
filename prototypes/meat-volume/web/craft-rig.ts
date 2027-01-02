// What is built over the fire by hand: two forked posts driven into the ground with a pole laid across them, or a
// tripod bound at its head. Places and sizes are those of MeatPoleShape.cs and MeatMakeView.cs (Tripod), so that
// nothing jumps when the game takes it over. Metres from the middle of the clearing.
type RigStep = 'yard' | 'sharpen' | 'drive' | 'lash' | 'bundle' | 'spread';
type RigKind = 'none' | 'pole' | 'tripod';
type Axes = [Vec, Vec, Vec];
type Lesson = { what: string; path: (t: number) => [Vec, boolean] };
/** What the yard lends to the work on the rig. */
interface RigBench {
  ground(x: number, y: number, high?: number): Vec;
  onScreen(p: Vec): [number, number];
  rubbed(amount: number, tone: number): void;
  knock(tone: number, long?: number, loud?: number): void;
  speak(text: string): void;
  learnt(what: string): void;
  chip(at: Vec): void;
  draw(id: string, level: number, make: () => MeshUpload, at: Vec, axes: Axes, chosen?: boolean, shadow?: boolean): void;
}

class RigPart {
  at: Vec; way: Vec; to: Vec; toWay: Vec;
  sharp = 0; post = -1; depth = 0; tie = 0;
  constructor(readonly id: string, readonly kind: 'stake' | 'bar' | 'leg' | 'vine' | 'knife' | 'maul', readonly home: Vec, readonly rest: Vec, readonly long: number, readonly from = 0) {
    this.at = [...home]; this.to = [...home]; this.way = [...rest]; this.toWay = [...rest];
  }
  go(at: Vec, way: Vec = this.rest) { this.to = at; this.toWay = way; }
  goHome() { this.go(this.home); }
}

class CraftRig {
  static readonly post = .805;
  static readonly line = -.20;
  static readonly high = .385;
  static readonly under = .10; // how deep a post goes
  static readonly neck = .333;
  static readonly reach = .215;
  static readonly knot = .36;
  private static readonly work: Vec = [0, 0, .30];
  private static readonly leg = Math.hypot(CraftRig.reach, CraftRig.knot);
  private static readonly head: Vec = [.17, .030, .30];

  step: RigStep = 'yard';
  since = 0;
  private parts: RigPart[] = [];
  private current = 0; // the post that is worked on
  private bound = 0; // the head of the tripod
  private open = -1; // its feet, 0..1, or -1 while it lies
  private laid = false;
  private held?: { part: RigPart; off: Vec };
  private last?: { x: number; y: number; at: Vec; angle?: number; fall: number; moved: number };
  private swing = 0; // the stone, 0 resting on the post, 1 lifted
  private strokes = 0;

  constructor(private readonly bench: RigBench) { this.reset(); }

  reset() {
    const flat: Vec = [1, 0, 0], up: Vec = [0, 1, 0];
    this.parts = [
      new RigPart('stake0', 'stake', [.36, .026, .17], flat, .53), new RigPart('stake1', 'stake', [.40, .026, .29], flat, .53),
      new RigPart('bar', 'bar', [.20, .012, -.60], flat, .91, -.91),
      new RigPart('leg0', 'leg', [.54, .012, -.13], flat, .46), new RigPart('leg1', 'leg', [.56, .012, -.085], flat, .46), new RigPart('leg2', 'leg', [.53, .012, -.04], flat, .46),
      new RigPart('vine0', 'vine', [.02, .016, .48], up, .04), new RigPart('vine1', 'vine', [.16, .016, .49], up, .04),
      new RigPart('knife', 'knife', [.42, .022, .46], flat, 0, -.2), new RigPart('maul', 'maul', [-.14, .018, .50], up, .03),
    ];
    this.step = 'yard'; this.since = 0; this.bound = 0; this.open = -1; this.laid = false; this.held = this.last = undefined;
  }

  get done(): RigKind { return this.laid && this.stakes.every(s => s.tie >= 1) ? 'pole' : this.open >= 1 ? 'tripod' : 'none'; }
  get under() { return this.started; }
  get busy() { return this.step !== 'yard'; }
  get carries() { return !!this.held; }
  private get stakes() { return this.parts.filter(p => p.kind === 'stake'); }
  private get legs() { return this.parts.filter(p => p.kind === 'leg'); }
  private part(id: string) { return this.parts.find(p => p.id === id)!; }
  private static foot(post: number, high = 0): Vec { return [(post * 2 - 1) * CraftRig.post, high, CraftRig.line]; }
  private get active() { return this.stakes.find(s => s.post === this.current)!; }
  private get carving() { return this.stakes[this.current]; }
  private get started() { return this.stakes.some(s => s.post >= 0) || this.laid ? 'pole' : this.bound > 0 ? 'tripod' : 'none'; }

  /** The next useful thing. Advice only: everything may be done in another order. */
  private get next(): 'sharpen' | 'post' | 'drive' | 'lash' | 'bar' | 'raise' | 'bundle' | '' {
    if (this.done !== 'none') return '';
    if (this.started === 'tripod') return this.bound < 1 ? 'bundle' : 'raise';
    const s = this.stakes;
    if (s.some(p => p.post >= 0 && p.depth < 1)) return 'drive';
    if (s.some(p => p.post >= 0 && p.tie < 1)) return 'lash';
    if (s.some(p => p.sharp >= 1 && p.post < 0)) return 'post';
    if (s.some(p => p.sharp < 1)) return 'sharpen';
    return 'bar';
  }

  // ---- the hand ----
  /** What may not be begun beside other things, or ''. Set by the yard. */
  blocked: () => string = () => '';
  /** The way the yard names while nothing is begun: 0 the pole, 1 the tripod, -1 neither. */
  offer = -1;
  private pick(x: number, y: number): RigPart | undefined {
    let best: RigPart | undefined, least = .036;
    for (const p of this.parts) {
      if (p.kind === 'bar' && this.laid || p.kind === 'vine' && this.spent(p)) continue;
      const a = this.bench.onScreen(add(p.at, times(p.way, p.from))), b = this.bench.onScreen(add(p.at, times(p.way, p.long)));
      const u: [number, number] = [b[0] - a[0], (b[1] - a[1]) * 9 / 16], v = [x - a[0], (y - a[1]) * 9 / 16], t = clamp01((u[0] * v[0] + u[1] * v[1]) / Math.max(1e-6, u[0] ** 2 + u[1] ** 2));
      const d = Math.hypot(v[0] - u[0] * t, v[1] - u[1] * t) - (p.kind === 'vine' || p.kind === 'maul' ? .012 : 0);
      if (d < least) { least = d; best = p; }
    }
    return best;
  }
  reaches(x: number, y: number) { return !!this.pick(x, y); }
  private spent(vine: RigPart) { return this.stakes.filter(s => s.tie > 0).length + +(this.bound > 0) > +(vine.id === 'vine1'); }

  down(x: number, y: number) {
    const at = this.bench.ground(x, y);
    this.last = { x, y, at, fall: 0, moved: 0 };
    if (this.step !== 'yard') return;
    const part = this.pick(x, y);
    if (part) this.held = { part, off: sub(part.at, at) };
  }

  move(x: number, y: number) {
    const l = this.last, b = this.bench;
    if (!l) return;
    const at = b.ground(x, y), far = Math.hypot(at[0] - l.at[0], at[2] - l.at[2]), across = Math.hypot(x - l.x, (y - l.y) * 9 / 16);
    l.moved += across;
    if (this.held && l.moved > .006) {
      const p = this.held.part, post = p.kind === 'stake' && p.sharp >= 1 ? this.nearPost(at) : -1;
      if (p.kind === 'stake' && p.post >= 0) { /* it stands in the ground */ }
      else if (post >= 0) p.go(CraftRig.foot(post, .02), [0, 1, 0]);
      else {
        const to = add(at, this.held.off);
        p.go([Math.max(-.9, Math.min(1.2, to[0])), .06, Math.max(-.8, Math.min(.62, to[2]))]);
      }
    } else if (this.step === 'sharpen') {
      const s = this.carving;
      if (Math.abs(at[2] - CraftRig.work[2]) < .10 && Math.abs(at[0] + .12) < .22 && s.sharp < 1) {
        s.sharp = Math.min(1, s.sharp + far / .85);
        b.rubbed(far * 2.2, 2300);
        this.strokes += far;
        if (this.strokes > .05) { this.strokes = 0; b.chip([-.17, .03, CraftRig.work[2] + .02]); }
        if (s.sharp >= 1) this.finish('sharpen', 'とがった。火の横へ運んで立てよう');
      }
    } else if (this.step === 'drive') {
      const s = this.active;
      l.fall = y > l.y ? l.fall + y - l.y : Math.min(0, l.fall + 2 * (l.y - y));
      this.swing = clamp01(1 - Math.max(0, l.fall) / .09);
      if (l.fall > .09 && s.depth < 1) {
        l.fall = -.10; // lift it again for the next blow
        s.depth = Math.min(1, s.depth + .26);
        b.knock(330 - 70 * s.depth, .16, .9);
        if (s.depth >= 1) this.finish('drive', 'しっかり立った');
      }
    } else if (this.step === 'lash' || this.step === 'bundle') {
      const [cx, cy] = b.onScreen(this.step === 'lash' ? CraftRig.foot(this.current, CraftRig.neck) : CraftRig.head), dx = x - cx, dy = (y - cy) * 9 / 16;
      const angle = Math.hypot(dx, dy) > .018 ? Math.atan2(dy, dx) : undefined;
      if (angle !== undefined && l.angle !== undefined) {
        const turn = Math.min(.7, Math.abs(Math.atan2(Math.sin(angle - l.angle), Math.cos(angle - l.angle)))) / (TAU * 3);
        b.rubbed(turn * 1.1, 1500);
        if (this.step === 'lash') { const s = this.active; s.tie = Math.min(1, s.tie + turn); if (s.tie >= 1) { b.knock(900, .09, .4); this.finish('lash', '蔓で締まった。もう裂けない'); } }
        else { this.bound = Math.min(1, this.bound + turn); if (this.bound >= 1) { b.knock(900, .09, .4); this.finish('bundle', '頭が束ねられた。火の上に立てよう'); } }
      }
      l.angle = angle;
    } else if (this.step === 'spread') {
      this.open = Math.min(1, this.open + across / .45);
      b.rubbed(across * .5, 700);
      if (this.open >= 1) { b.knock(260, .2, .7); this.finish('spread', '三脚が立った。小さな肉を吊るせる'); }
    }
    Object.assign(l, { x, y, at });
  }

  up(cancelled: boolean) {
    const l = this.last, held = this.held;
    this.last = this.held = undefined;
    this.swing = 0;
    if (!held || !l) return;
    const p = held.part, tap = l.moved < .012;
    if (!cancelled) this.use(p, tap, l.at);
    if (!this.busy) this.tidy();
  }

  private nearPost(at: Vec) {
    if (at[2] > .35) return -1;
    const side = at[0] < -.38 ? 0 : at[0] > .42 && at[2] < .02 ? 1 : -1;
    return side < 0 || this.stakes.some(s => s.post === side) ? -1 : side;
  }

  private use(p: RigPart, tap: boolean, at: Vec) {
    const b = this.bench, s = this.stakes;
    if (this.done !== 'none') return b.speak('もうできている。「台をほどく」で作り直せる');
    const no = this.blocked();
    if (no) return b.speak(no);
    const poleSide = p.kind === 'stake' || p.kind === 'bar' || p.kind === 'maul';
    if (poleSide && this.started === 'tripod' || p.kind === 'leg' && this.started === 'pole') return b.speak('先に、作りかけの台を「台をほどく」で戻そう');
    const nearWork = Math.hypot(at[0] - CraftRig.work[0], at[2] - CraftRig.work[2]) < .24;
    if (p.kind === 'stake') {
      if (p.post >= 0) { this.current = p.post; return p.depth < 1 ? this.go('drive') : p.tie < 1 ? this.go('lash') : undefined; }
      if (p.sharp < 1) { if (tap || nearWork || this.nearPost(at) >= 0) { this.current = s.indexOf(p); this.go('sharpen'); } return; }
      const post = tap ? [1, 0].find(n => !s.some(q => q.post === n)) ?? -1 : this.nearPost(at);
      if (post < 0) return;
      p.post = this.current = post;
      b.knock(500, .08, .4);
      b.learnt('post');
      this.go('drive');
    } else if (p.kind === 'knife') {
      const n = s.findIndex(q => q.sharp < 1);
      if (n >= 0 && this.started !== 'tripod') { this.current = n; this.go('sharpen'); } else b.speak('もう、2 本ともとがっている');
    } else if (p.kind === 'maul') {
      const q = s.find(o => o.post >= 0 && o.depth < 1);
      if (q) { this.current = q.post; this.go('drive'); } else b.speak('二股の棒を立てたら、これで打ち込む');
    } else if (p.kind === 'vine') {
      const posts = s.filter(o => o.depth >= 1 && o.tie < 1), legs = Math.hypot(at[0] - .76, at[2] + .08) < .26;
      if (posts.length) { const q = tap ? posts[0] : posts.reduce((m, o) => Math.abs(o.at[0] - at[0]) < Math.abs(m.at[0] - at[0]) ? o : m); this.current = q.post; this.go('lash'); }
      else if (this.started !== 'pole' && this.bound < 1 && (tap || legs || nearWork)) this.go('bundle');
      else if (this.started === 'pole') b.speak('二股の棒を地面に打ち込んだら、首を縛れる');
    } else if (p.kind === 'leg') {
      if (this.bound < 1) { if (tap || nearWork) this.go('bundle'); }
      else if (tap || Math.hypot(at[0], at[2]) < .30) { this.open = Math.max(0, this.open); b.learnt('raise'); this.go('spread'); }
    } else if (p.kind === 'bar') {
      if (!tap && (at[2] > .35 || Math.abs(at[0]) > 1)) return;
      if (s.some(o => o.depth < 1)) return b.speak('先に、二股の棒を 2 本とも立てよう');
      if (s.some(o => o.tie < 1)) return b.speak('先に、二股の首を蔓で縛ろう');
      this.laid = true;
      b.knock(620, .14, .8); b.learnt('bar');
      b.speak('竿が渡った。鹿を丸ごとくくれる');
    }
  }

  private go(step: RigStep) {
    this.step = step; this.since = 0; this.strokes = 0;
    const w = CraftRig.work;
    if (step === 'sharpen') this.carving.go([w[0] - .20, .030, w[2]]);
    if (step === 'bundle') this.legs.forEach((p, n) => p.go([w[0] - .25, .012 + (n === 1 ? .019 : 0), w[2] + (n - 1) * .0115]));
  }
  private finish(what: string, text: string) { this.bench.learnt(what); this.bench.speak(text); this.step = 'yard'; this.since = 0; this.tidy(); }
  stop() { this.step = 'yard'; this.since = 0; this.held = this.last = undefined; this.tidy(); }

  private tidy() {
    for (const p of this.parts) {
      if (p.kind === 'stake' && p.post >= 0) continue;
      if (p.kind === 'leg' && this.bound >= 1) { const n = this.legs.indexOf(p); p.go([-.24, .012 + (n === 1 ? .019 : 0), .28 + (n - 1) * .0115]); continue; }
      p.goHome();
    }
  }

  advance(dt: number) {
    this.since += dt;
    const middle: Vec = [0, CraftRig.knot, 0];
    for (const p of this.parts) {
      if (p.kind === 'stake' && p.post >= 0) p.go(CraftRig.foot(p.post, .012 - (CraftRig.under + .012) * p.depth), unit([.05 * (1 - p.depth) * (p.post * 2 - 1), 1, .03 * (1 - p.depth)]));
      if (p.kind === 'bar' && this.laid) p.go([0, CraftRig.high, CraftRig.line]);
      if (p.kind === 'leg' && this.open >= 0) {
        const a = this.legs.indexOf(p) * TAU / 3 - Math.PI / 2, r = .028 + (CraftRig.reach - .028) * ease(this.open), high = Math.sqrt(CraftRig.leg ** 2 - r * r), foot: Vec = [Math.cos(a) * r, 0, Math.sin(a) * r];
        middle[1] = high;
        p.go(foot, unit(sub(middle, foot)));
      }
      const quick = 1 - Math.exp(-dt * (this.held?.part === p ? 28 : 10));
      p.at = blend(p.at, add(p.to, [0, this.held?.part === p ? 0 : .16 * Math.min(.6, Math.hypot(p.to[0] - p.at[0], p.to[2] - p.at[2])), 0]), quick);
      p.way = unit(add(blend(p.way, p.toWay, quick), [1e-5, 0, 0]));
    }
  }

  // ---- words, eye and the hand that shows how ----
  caption(): string {
    switch (this.step) {
      case 'sharpen': return 'ナイフを先へ滑らせて、棒をとがらせる';
      case 'drive': return '上から下へ打って、地面に刺す';
      case 'lash': return '首のまわりを回して、蔓で縛る';
      case 'bundle': return '頭のまわりを回して、3 本を束ねる';
      case 'spread': return '外へ引いて、足を開く';
    }
    switch (this.next) {
      case 'sharpen': return this.stakes.some(s => s.sharp >= 1 || s.post >= 0) ? 'もう 1 本の二股の棒も、とがらせる' : '二股の棒で竿の台、細い 3 本で三脚が作れる';
      case 'post': return 'とがった棒を、火の横へ運ぶ';
      case 'drive': return '石で、棒を地面に打ち込む';
      case 'lash': return '蔓を取って、二股の首を縛る';
      case 'bar': return '奥の長い棒を、二股に渡す';
      case 'bundle': return '蔓で、3 本の頭を縛る';
      case 'raise': return '束ねた棒を、火の上へ運ぶ';
    }
    return this.done === 'pole' ? '竿ができた。鹿を丸ごと焼ける' : '三脚ができた。小さな肉を吊るせる';
  }

  aim(at: (yaw: number, pitch: number, far: number, x: number, y: number, z: number) => Look): Look {
    const side = this.current * 2 - 1, post = CraftRig.post * side;
    switch (this.step) {
      case 'sharpen': return at(.10, .74, .66, -.08, .02, .30);
      case 'drive': return at(-.35 * side, .30, 1.15, post, .26, CraftRig.line);
      case 'lash': return at(-.30 * side, .62, .62, post, .31, CraftRig.line);
      case 'bundle': return at(.10, .80, .55, .10, .02, .30);
      case 'spread': return at(.12, .40, 1.25, 0, .17, 0);
    }
    return at(-.15, .50, 2.3, .03, .10, -.01); // clear of the trees
  }

  lesson(): Lesson | undefined {
    const w = CraftRig.work, drag = (a: Vec, b: Vec) => (t: number): [Vec, boolean] => { const u = ease((t - .15) / .6); return [add(blend(a, b, u), [0, .06 * Math.sin(Math.PI * u), 0]), t > .1 && t < .82]; };
    const round = (c: Vec, r: number) => (t: number): [Vec, boolean] => [[c[0] + r * Math.cos(t * TAU * 2), c[1], c[2] + r * Math.sin(t * TAU * 2)], true];
    switch (this.step) {
      case 'sharpen': return { what: 'sharpen', path: t => { const u = t * 2 % 1; return [[w[0] + .02 - .21 * ease(u / .7), .04, w[2]], u < .74]; } };
      case 'drive': return { what: 'drive', path: t => { const u = t * 2 % 1, f = CraftRig.foot(this.current); return [[f[0], .60 - .22 * ease((u - .2) / .35), f[2]], u > .15 && u < .7]; } };
      case 'lash': return { what: 'lash', path: round(CraftRig.foot(this.current, CraftRig.neck), .055) };
      case 'bundle': return { what: 'bundle', path: round(CraftRig.head, .05) };
      case 'spread': return { what: 'spread', path: t => { const u = ease(t * 2 % 1 / .7); return [[.03 + .22 * u, .03, .02 + .10 * u], t * 2 % 1 < .74]; } };
    }
    if (this.offer === 1) return { what: 'bundle-take', path: drag(this.part('vine0').at, add(this.part('leg1').at, [.23, 0, 0])) };
    const middle = (p: RigPart): Vec => add(p.at, times(p.way, (p.from + p.long) / 2));
    switch (this.next) {
      case 'sharpen': { const s = this.stakes.find(p => p.sharp < 1)!; return { what: 'sharpen-take', path: drag(middle(s), w) }; }
      case 'post': { const s = this.stakes.find(p => p.sharp >= 1 && p.post < 0)!, n = [1, 0].find(m => !this.stakes.some(q => q.post === m))!; return { what: 'post', path: drag(middle(s), CraftRig.foot(n, .05)) }; }
      case 'drive': return { what: 'drive-take', path: drag(this.part('maul').at, CraftRig.foot(this.stakes.find(p => p.post >= 0 && p.depth < 1)!.post, .3)) };
      case 'lash': return { what: 'lash-take', path: drag(this.parts.find(p => p.kind === 'vine' && !this.spent(p))?.at ?? w, CraftRig.foot(this.stakes.find(p => p.post >= 0 && p.tie < 1)!.post, .3)) };
      case 'bar': return { what: 'bar', path: drag(this.part('bar').at, [0, CraftRig.high, CraftRig.line]) };
      case 'bundle': return { what: 'bundle-take', path: drag(this.part('vine0').at, middle(this.part('leg1'))) };
      case 'raise': return { what: 'raise', path: drag(middle(this.part('leg1')), [0, .05, 0]) };
    }
    return undefined;
  }

  // ---- the picture ----
  private static axes(way: Vec, hint: Vec = [0, 0, 1]): Axes { const z = unit(sub(hint, times(way, dot(hint, way)))); return [cross(way, z), way, z]; }

  paint() {
    const b = this.bench, next = this.next, yard = this.step === 'yard' && !this.held, level: Axes = [[1, 0, 0], [0, 1, 0], [0, 0, 1]];
    for (const p of this.parts) {
      let at = p.at, axes = CraftRig.axes(p.way);
      const wanted = yard && (p.kind === 'stake' && (next === 'sharpen' && p.sharp < 1 || next === 'post' && p.post < 0 && p.sharp >= 1) || p.kind === 'maul' && next === 'drive' || p.kind === 'bar' && next === 'bar'
        || p.kind === 'vine' && (next === 'lash' || next === 'bundle') || p.kind === 'leg' && (next === 'raise' || next === 'bundle' || this.offer === 1)) && !(this.offer > 0 && p.kind === 'stake') && !(this.offer >= 0 && p.kind === 'leg' && this.offer !== 1);
      if (p.kind === 'stake') {
        const tip = Math.round(p.sharp * 6);
        b.draw(p.id, tip, () => craftParts.stake(tip / 6, p.id === 'stake0' ? 3 : 8), at, axes, wanted);
        if (p.post >= 0 && p.tie > 0) { const n = Math.ceil(p.tie * 24); b.draw(p.id + 'tie', n, () => craftParts.lash(n / 24 * 4.5, .0245), add(at, times(p.way, CraftRig.under + CraftRig.neck - .030)), axes); }
      } else if (p.kind === 'leg') {
        b.draw(p.id, 0, () => craftParts.pole(p.long, .0095, p.id.charCodeAt(3)), at, axes, wanted);
      } else if (p.kind === 'bar') b.draw(p.id, 0, craftParts.spit, add(at, times(p.way, p.from)), axes, wanted);
      else if (p.kind === 'vine') {
        const mine = (this.step === 'lash' || this.step === 'bundle') && this.parts.find(o => o.kind === 'vine' && !this.spent(o)) === p;
        if (!this.spent(p) && !mine) b.draw(p.id, 0, () => craftParts.coilOfVine(p.id.charCodeAt(4)), at, level, wanted);
      } else if (p.kind === 'knife') {
        if (this.step === 'sharpen') {
          const x = this.last ? Math.max(-.20, Math.min(.0, this.last.at[0])) : -.03;
          at = [x, .050, CraftRig.work[2] + .012]; axes = [[.28, .10, -.95], [-.80, .55, -.18], [.53, .82, .24]].map(v => unit(v as Vec)) as Axes;
        } else axes = [unit([.96, 0, .27]), [0, .12, -.99], [0, .99, .12]];
        b.draw(p.id, 0, craftParts.knife, at, axes, wanted);
      } else {
        if (this.step === 'drive') { const s = this.active; at = add(add(s.at, times(s.way, .535)), [0, .030 + .15 * (this.last ? this.swing : .6), .03]); axes = level; }
        b.draw(p.id, 0, craftParts.maul, at, axes, wanted);
      }
    }
    if (this.bound > 0 && this.legs.length) {
      const n = Math.ceil(this.bound * 24), leg = this.part('leg1'), at = this.open >= 0 ? [0, leg.at[1] + leg.way[1] * CraftRig.leg - .008, 0] as Vec : add(leg.at, [CraftRig.leg - .010, -.012, 0]);
      b.draw('headtie', n, () => craftParts.lash(n / 24 * 4.5, .0225), at, this.open >= 0 ? level : CraftRig.axes([1, 0, 0]));
    }
    // The loose end follows the hand round the place that is bound.
    if ((this.step === 'lash' || this.step === 'bundle') && this.last) {
      const c = this.step === 'lash' ? CraftRig.foot(this.current, CraftRig.neck) : CraftRig.head, g = b.ground(this.last.x, this.last.y, c[1]), d = sub(g, c), far = Math.hypot(...d);
      if (far > .02) { const way = times(d, Math.min(.16, far) / far), side = unit(cross([0, 1, 0], way)); b.draw('end', 0, () => craftParts.cord([0, 0, 0], [1, 0, 0], .0030), c, [way, unit(cross(way, side)), side]); }
    }
    const h = this.held?.part, spot = (at: Vec) => b.draw('spot' + at.map(v => v.toFixed(2)), 0, () => craftParts.ring(.06), at, level, false, false);
    if (h?.kind === 'stake' && h.sharp >= 1 && h.post < 0) { for (const n of [0, 1]) if (!this.stakes.some(s => s.post === n)) spot(CraftRig.foot(n, .006)); }
    else if (h?.kind === 'leg' && this.bound >= 1) spot([0, .10, 0]);
    else if (h && h.kind !== 'bar' && h.kind !== 'maul' && !(h.kind === 'vine' && this.stakes.some(s => s.depth >= 1)) && !(h.kind === 'stake' && h.post >= 0)) spot([CraftRig.work[0], .006, CraftRig.work[2]]);
  }
}
