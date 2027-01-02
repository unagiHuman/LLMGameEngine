// Shapes of the things that lie in the yard. Every vertex keeps its place in the thing itself (colour, offset by
// .5 m), so that bark and grain stay on it while it is carried. Alpha is heat: scorched from .05, glowing above .4.
const enum Stuff { Bark, Pale, Stone, Dead, Fibre, Soot, Steel, Green, Mark, Soil, Leaf, Flint, Brass, Felt, Pole, Meat }
type Row = [number, number, number];
const craftRandom = (seed: number) => () => { // mulberry32
  seed = seed + 0x6D2B79F5 | 0;
  let t = Math.imul(seed ^ seed >>> 15, 1 | seed);
  t = t + Math.imul(t ^ t >>> 7, 61 | t) ^ t;
  return ((t ^ t >>> 14) >>> 0) / 4294967296;
};

class CraftShape {
  readonly v: number[] = [];
  readonly c: number[] = [];
  readonly i: number[] = [];

  point(p: Vec, n: Vec, kind: Stuff, run: number, along: number, heat = 0, own: Vec = p) {
    this.v.push(p[0], p[1], p[2], n[0], n[1], n[2], kind + .02 + .94 * run, along);
    this.c.push(own[0] + .5, own[1] + .5, own[2] + .5, heat);
    return this.v.length / 8 - 1;
  }

  /** A tube along points. Radii may differ per point; `flat` squeezes it upright. */
  rod(path: Vec[], radii: (n: number) => number, sides: number, kind: Stuff, { flat = 1, rough = 0, cap = Stuff.Pale, seed = 1, heat = 0 } = {}) {
    const r = craftRandom(seed), first = this.v.length / 8, lumps = Array.from({ length: sides }, () => 1 + rough * (r() - .5));
    let side: Vec | undefined, along = 0;
    path.forEach((p, n) => {
      const way = unit(sub(path[Math.min(path.length - 1, n + 1)], path[Math.max(0, n - 1)]));
      side = unit(side ? sub(side, times(way, dot(side, way))) : cross(way, Math.abs(way[1]) < .9 ? [0, 1, 0] : [1, 0, 0]));
      const up = cross(side, way);
      if (n) along += Math.hypot(...sub(p, path[n - 1]));
      for (let k = 0; k <= sides; k++) {
        const a = TAU * k / sides, s = Math.sin(a), c = Math.cos(a), w = radii(n / (path.length - 1)) * lumps[k % sides] * (1 + rough * .5 * (Math.sin(n * 2.1 + k * 3) * .5));
        const o = add(times(side, c), times(up, s)), at: Vec = [p[0] + o[0] * w, p[1] + o[1] * w * flat, p[2] + o[2] * w];
        this.point(at, o, kind, k / sides, along, heat);
      }
    });
    for (let n = 0; n < path.length - 1; n++) for (let k = 0; k < sides; k++) {
      const a = first + n * (sides + 1) + k, b = a + sides + 1;
      this.i.push(a, b, b + 1, a, b + 1, a + 1);
    }
    if (cap >= 0) for (const end of [0, path.length - 1]) {
      const from = first + end * (sides + 1), n = unit(sub(path[end], path[end ? end - 1 : 1]));
      const middle = this.point(path[end], n, cap, 0, 0, heat), edge: number[] = [];
      for (let k = 0; k <= sides; k++) edge.push(this.point(this.v.slice((from + k) * 8, (from + k) * 8 + 3) as Vec, n, cap, .5, 0, heat));
      for (let k = 0; k < sides; k++) this.i.push(middle, edge[k], edge[k + 1]);
    }
    return this;
  }

  /** A weathered lump: broad knocked-off faces with rounded edges. */
  stone(at: Vec, half: Vec, seed: number, kind = Stuff.Stone, heat = 0, fine = 1, worn = 0) {
    const r = craftRandom(seed), across = Math.round(28 * fine), rows = Math.round(16 * fine), first = this.v.length / 8;
    const cuts = Array.from({ length: 11 }, () => ({ n: unit([r() - .5, (r() - .5) * .9, r() - .5]), d: .70 + .24 * r() + worn }));
    const surface = (a: number, b: number): Vec => {
      const o: Vec = [Math.cos(a) * Math.sin(b), Math.cos(b), Math.sin(a) * Math.sin(b)];
      let low = 1;
      for (const cut of cuts) { const t = dot(o, cut.n); if (t > .05) { const d = cut.d / t, h = Math.max(.09 - Math.abs(low - d), 0) / .09; low = Math.min(low, d) - h * h * .09 * .25; } }
      low *= 1 + .05 * (spot(o[0] * 3 + seed, o[1] * 3, o[2] * 3) - .5);
      return [at[0] + o[0] * half[0] * low, at[1] + o[1] * half[1] * low, at[2] + o[2] * half[2] * low];
    };
    for (let j = 0; j <= rows; j++) for (let k = 0; k <= across; k++) {
      const a = TAU * k / across, b = Math.PI * Math.min(.998, Math.max(.002, j / rows)), p = surface(a, b);
      const n = unit(cross(sub(surface(a, b + .03), p), sub(surface(a + .03, b), p)));
      this.point(p, dot(n, sub(p, at)) < 0 ? times(n, -1) : n, kind, .5, 0, heat);
    }
    for (let j = 0; j < rows; j++) for (let k = 0; k < across; k++) {
      const a = first + j * (across + 1) + k, b = a + across + 1;
      this.i.push(a, b, b + 1, a, b + 1, a + 1);
    }
    return this;
  }

  box(lo: Vec, hi: Vec, kind: Stuff, heat = 0) {
    const p = (n: number): Vec => [n & 1 ? hi[0] : lo[0], n & 2 ? hi[1] : lo[1], n & 4 ? hi[2] : lo[2]];
    const faces: [number, number, number, number, Vec][] = [[0, 2, 3, 1, [0, 0, -1]], [4, 5, 7, 6, [0, 0, 1]], [0, 1, 5, 4, [0, -1, 0]], [2, 6, 7, 3, [0, 1, 0]], [0, 4, 6, 2, [-1, 0, 0]], [1, 3, 7, 5, [1, 0, 0]]];
    for (const [a, b, c, d, n] of faces) {
      const q = [a, b, c, d].map(m => this.point(p(m), n, kind, .5, 0, heat));
      this.i.push(q[0], q[1], q[2], q[0], q[2], q[3]);
    }
    return this;
  }

  /** One fallen leaf, curled at its rim. */
  leaf(at: Vec, turn: number, long: number, wide: number, curl: number, tint: number, kind = Stuff.Dead, lean = 0) {
    const first = this.v.length / 8, c = Math.cos(turn), s = Math.sin(turn), on = (t: number, u: number): Vec => {
      const w = wide * Math.sin(Math.PI * t ** .8) * (1 + .10 * Math.sin(t * 34)), x = (t - .5) * long, z = u * w;
      const y = curl * (u * u * w * .7 + (t - .5) ** 2 * long * .7) + lean * x;
      return [at[0] + x * c - z * s, at[1] + y, at[2] + x * s + z * c];
    };
    for (let j = 0; j <= 7; j++) for (let k = -2; k <= 2; k++) {
      const p = on(j / 7, k / 2), n = unit(cross(sub(on(j / 7, k / 2 + .1), on(j / 7, k / 2 - .1)), sub(on(j / 7 + .05, k / 2), on(j / 7 - .05, k / 2))));
      this.point(p, Number.isFinite(n[0]) ? (n[1] < 0 ? times(n, -1) : n) : [0, 1, 0], kind, tint, j / 7 * 4 + Math.abs(k) / 2);
    }
    for (let j = 0; j < 7; j++) for (let k = 0; k < 4; k++) {
      const a = first + j * 5 + k;
      this.i.push(a, a + 5, a + 6, a, a + 6, a + 1);
    }
    return this;
  }

  upload(): MeshUpload {
    return { vertexCapacity: this.v.length / 8, vertices: new Float32Array(this.v), indices: new Uint32Array(this.i), colors: new Float32Array(this.c), tinted: true };
  }
}

/** Many thin threads whose course changes: the nest and the cord. Only places and normals are worked out again. */
class CraftThreads {
  readonly upload: MeshUpload;
  private readonly start: Float32Array;

  constructor(private readonly count: number, private readonly steps: number, private readonly wide: (n: number, work: number) => number,
              private readonly course: (thread: number, t: number, work: number) => Vec, readonly kind = Stuff.Fibre) {
    const many = count * (steps + 1) * 3, indices = new Uint32Array(count * steps * 18);
    this.start = new Float32Array(many);
    for (let n = 0, at = 0; n < count; n++) for (let k = 0; k < steps; k++) for (let q = 0; q < 3; q++) {
      const a = (n * (steps + 1) + k) * 3, i = a + q, j = a + (q + 1) % 3;
      indices.set([i, j, j + 3, i, j + 3, i + 3], at);
      at += 6;
    }
    this.upload = { vertexCapacity: many, vertices: new Float32Array(many * 8), colors: new Float32Array(many * 4), indices, tinted: true };
    for (let n = 0; n < count; n++) for (let k = 0; k <= steps; k++) {
      const p = course(n, k / steps, 1), at = (n * (steps + 1) + k) * 3;
      for (let q = 0; q < 3; q++) this.upload.colors!.set([.5 + p[0] + .002 * n % .01, .5 + p[1], .5 + p[2], 0], (at + q) * 4);
    }
    this.shape(0);
  }

  shape(work: number) {
    const { vertices } = this.upload;
    let at = 0;
    for (let n = 0; n < this.count; n++) {
      const w = this.wide(n, work);
      let p = this.course(n, 0, work);
      for (let k = 0; k <= this.steps; k++) {
        const t = k / this.steps, next = this.course(n, t + 1 / this.steps, work), way = unit(sub(next, p));
        const side = unit(cross(way, Math.abs(way[1]) < .95 ? [0, 1, 0] : [1, 0, 0])), up = cross(side, way);
        for (let q = 0; q < 3; q++) {
          const a = q * TAU / 3, o = add(times(side, Math.cos(a)), times(up, Math.sin(a)));
          vertices.set([p[0] + o[0] * w, p[1] + o[1] * w, p[2] + o[2] * w, o[0], o[1], o[2], this.kind + .1 + .8 * (n * .618 % 1), t * .2], at);
          at += 8;
        }
        p = next;
      }
    }
  }

  /** Heat spreads from the middle outward. */
  heat(level: number) {
    const colors = this.upload.colors!;
    for (let i = 0; i < colors.length; i += 4) {
      const d = Math.hypot(colors[i] - .5, colors[i + 2] - .5) / .05;
      colors[i + 3] = level <= 0 ? 0 : Math.max(0, Math.min(1, 1.5 * level - d * .95));
    }
  }
}

const r16 = (n: number) => { const t = Math.sin(n * 91.7 + 3) * 43758.5453; return t - Math.floor(t); };
const craftParts = {
  stone(n: number, worn = 0, small = false) { const w = [.056, .048, .062][(n + +small) % 3]; return new CraftShape().stone([0, .036, 0], [w * 1.08, .042, w], 11 + n, Stuff.Stone, 0, 1, worn).upload(); },

  /** A handful of thin dry twigs, side by side or, in the hearth, leaned together. */
  twigs(seed: number, leaned: boolean, kind = Stuff.Bark) {
    const s = new CraftShape(), r = craftRandom(seed);
    for (let n = 0; n < 13; n++) {
      const thick = .0028 + .0030 * r(), long = .17 + .07 * r();
      let from: Vec, to: Vec;
      if (leaned) {
        const a = TAU * (n + seed * .37) / 13 + .5 * r();
        from = [Math.cos(a) * (.085 + .02 * r()), .004, Math.sin(a) * (.085 + .02 * r())];
        to = [-Math.cos(a) * .012 + .016 * (r() - .5), .105 + .035 * r(), -Math.sin(a) * .012 + .016 * (r() - .5)];
      } else {
        const z = (n % 6 - 2.5) * .0125 + .004 * r(), y = .004 + .008 * Math.floor(n / 6);
        from = [-long / 2, y, z + .018 * (r() - .5)]; to = [long / 2, y + .004 * r(), z + .018 * (r() - .5)];
      }
      const bend: Vec = [.010 * (r() - .5), .008 * (r() - .5), .010 * (r() - .5)];
      s.rod(Array.from({ length: 7 }, (_, k) => add(blend(from, to, k / 6), times(bend, Math.sin(k / 6 * Math.PI) + .4 * Math.sin(k * 2.3)))), t => thick * (1 - .45 * t), 6, kind, { rough: .25, seed: n + 1 });
      if (n % 3 === 0) { // a side shoot
        const at = blend(from, to, .55), way = unit(sub(to, from)), out = unit(cross(way, [r() - .5, 1, r() - .5]));
        s.rod([at, add(at, add(times(way, .025), times(out, .014))), add(at, add(times(way, .05), times(out, .034)))], t => thick * .6 * (1 - .5 * t), 5, kind, { rough: .2, seed: n + 30 });
      }
    }
    return s.upload();
  },

  /** Split firewood: bark on the back, pale faces. */
  wood(seed: number) {
    const s = new CraftShape(), r = craftRandom(seed), long = .23 + .03 * r(), rad = .024 + .004 * r();
    const ring: [number, number, Stuff][] = [[0, .012, Stuff.Pale]];
    for (let k = 0; k <= 6; k++) { const a = Math.PI * (.95 + 1.10 * k / 6 - .05); ring.push([Math.cos(a) * rad * 1.1, Math.sin(a) * rad + rad * .98, Stuff.Bark]); }
    const all = 9, at = (t: number, n: number): Vec => {
      const [z, y] = ring[n % ring.length], w = 1 + .07 * Math.sin(t * 9 + n * 2 + seed);
      return [(t - .5) * long, y * w + .003 * Math.sin(t * 5 + seed), z * w];
    };
    for (let n = 0; n < ring.length; n++) {
      const kind = n === 0 || n === ring.length - 1 ? Stuff.Pale : Stuff.Bark, first = s.v.length / 8;
      for (let k = 0; k < all; k++) for (const m of [n, n + 1]) {
        const p = at(k / (all - 1), m), a = at(.5, n), b = at(.5, n + 1), flat = unit([0, b[2] - a[2], a[1] - b[1]] as Vec);
        const round = unit([0, p[1] - rad, p[2]] as Vec);
        s.point(p, kind === Stuff.Pale ? (flat[1] < 0 ? times(flat, -1) : flat) : round, kind, (m % ring.length) / ring.length, k / (all - 1) * long);
      }
      for (let k = 0; k < all - 1; k++) { const q = first + k * 2; s.i.push(q, q + 2, q + 3, q, q + 3, q + 1); }
    }
    for (const t of [0, 1]) {
      const middle = s.point([(t - .5) * long, rad * .9, 0], [t * 2 - 1, 0, 0], Stuff.Pale, .2, 0), edge = ring.map((_, n) => s.point(at(t, n), [t * 2 - 1, 0, 0], Stuff.Pale, .6, 0));
      edge.forEach((e, n) => s.i.push(middle, e, edge[(n + 1) % edge.length]));
    }
    return s.upload();
  },

  /** Half of a short log, standing; the flat side looks along +x. */
  half(seed: number) {
    const s = new CraftShape(), high = .21, rad = .034, rows = 8, around = 10;
    const at = (v: number, a: number): Vec => [-Math.sin(a) * rad * (1 + .04 * Math.sin(v * 7 + a * 5 + seed)), v * high, -Math.cos(a) * rad * (1 + .03 * Math.sin(v * 5 + seed))];
    for (let j = 0; j <= rows; j++) for (let k = 0; k <= around; k++) { const a = Math.PI * k / around; s.point(at(j / rows, a), [-Math.sin(a), 0, -Math.cos(a)], Stuff.Bark, k / around * .5, j / rows * high); }
    for (let j = 0; j < rows; j++) for (let k = 0; k < around; k++) { const a = j * (around + 1) + k, b = a + around + 1; s.i.push(a, b, b + 1, a, b + 1, a + 1); }
    const q = [[0, 0], [0, Math.PI], [1, Math.PI], [1, 0]].map(([v, a]) => s.point([0, v * high, at(v, a)[2]], [1, 0, 0], Stuff.Pale, .5, 0));
    s.i.push(q[0], q[1], q[2], q[0], q[2], q[3]);
    for (const v of [0, 1]) { const m = s.point([0, v * high, 0], [0, v * 2 - 1, 0], Stuff.Pale, .2, 0); const e = Array.from({ length: around + 1 }, (_, k) => s.point(at(v, Math.PI * k / around), [0, v * 2 - 1, 0], Stuff.Pale, .6, 0)); for (let k = 0; k < around; k++) s.i.push(m, e[k], e[k + 1]); }
    return s.upload();
  },

  /** The board: the notch grows from the front edge to the hollow. */
  board(notch: number, hollow: boolean) {
    const s = new CraftShape(), top = .016, cut = .020 - .016 * notch;
    s.box([-.105, 0, -.022], [-.0045, top, .020], Stuff.Pale); s.box([.0045, 0, -.022], [.115, top, .020], Stuff.Pale);
    s.box([-.0045, 0, -.022], [.0045, top, cut], Stuff.Pale);
    for (const [x, heat] of [[0, hollow ? .30 : .10]]) s.rod([[x, top + .0003, 0], [x, top + .0006, 0]], () => .0095, 18, Stuff.Pale, { heat, cap: Stuff.Pale });
    return s.upload();
  },

  spindle: () => new CraftShape().rod(Array.from({ length: 8 }, (_, k): Vec => [0, .155 * k / 7, 0]), t => .0085 * (t > .93 ? .72 : 1), 10, Stuff.Pale, { rough: .10 })
    .rod([[0, -.001, 0], [0, .012, 0]], t => .0082 + .0008 * t, 10, Stuff.Pale, { heat: .30 }).upload(),
  press: () => new CraftShape().stone([0, .014, 0], [.036, .017, .028], 77).upload(),
  /** What the bow is made of: a bent young branch with a few stubs. */
  bow() {
    const s = new CraftShape(), on = (t: number): Vec => [(t - .5) * .49, .006 * Math.sin(t * 7), .034 + .058 * Math.sin(Math.PI * t) + .004 * Math.sin(t * 15)];
    s.rod(Array.from({ length: 22 }, (_, k) => on(k / 21)), t => .0072 * (1.12 - .24 * t), 9, Stuff.Green, { rough: .14 });
    for (const [t, w] of [[.28, 1], [.61, -1], [.83, 1]]) { const p = on(t); s.rod([p, [p[0] + .006, p[1] + .004 * w, p[2] + .016]], () => .0036, 6, Stuff.Green); }
    return s.upload();
  },
  cord: (from: Vec, to: Vec, thick = .0016) => new CraftShape().rod([from, to], () => thick, 6, Stuff.Fibre, { cap: Stuff.Fibre }).upload(),
  coil: () => new CraftShape().rod(Array.from({ length: 41 }, (_, n): Vec => { const w = n * TAU * 1.5 / 40; return [Math.sin(w) * .0097, -.0035 + .007 * n / 40, Math.cos(w) * .0097]; }), () => .0015, 5, Stuff.Fibre, { cap: Stuff.Fibre }).upload(),
  /** A forked post, its foot at the origin. Whittling lays the wood bare and draws it to a point. */
  stake(sharp: number, seed: number) {
    const s = new CraftShape(), neck = .433, bare = .012 + .118 * sharp, on = (y: number): Vec => [.006 * Math.sin(y * 13 + seed) * y / neck, y, .006 * Math.sin(y * 9 + seed * 2)];
    const wide = (y: number) => .0255 - .006 * y / neck, tip = (y: number) => wide(y) * (sharp > 0 ? 1 - sharp * .88 * Math.max(0, 1 - y / bare) ** .9 : 1);
    s.rod(Array.from({ length: 6 }, (_, k) => on(bare * k / 5)), t => tip(t * bare), 9, Stuff.Pale, { rough: .05 + .16 * sharp, seed });
    s.rod(Array.from({ length: 12 }, (_, k) => on(bare + (neck - bare) * k / 11)), t => wide(bare + (neck - bare) * t), 12, Stuff.Pole, { rough: .12, seed: seed + 1 });
    for (const side of [-1, 1]) s.rod([on(neck - .014), [0, neck + .018, side * .018], [0, neck + .052, side * .036], [side * .004, neck + .097 + side * .008, side * .047]], t => .0165 * (1 - .32 * t), 10, Stuff.Pole, { rough: .12, seed: seed + 4 + side });
    return s.upload();
  },
  /** A straight thin pole along y. */
  pole(long: number, thick: number, seed: number) {
    const s = new CraftShape();
    return s.rod(Array.from({ length: 12 }, (_, k): Vec => [.004 * Math.sin(k * .9 + seed), long * k / 11, .004 * Math.sin(k * .7 + seed * 2)]), t => thick * (1.12 - .24 * t), 9, Stuff.Pole, { rough: .14, seed }).upload();
  },
  /** The long pole for the forks, peeled, with a peg to turn it. Along y from its far end. */
  spit: () => new CraftShape().rod(Array.from({ length: 24 }, (_, k): Vec => [.0025 * Math.sin(k * .8), 1.82 * k / 23, .0025 * Math.sin(k * 1.1)]), t => .0112 * (t < .05 ? .25 + 15 * t : 1), 10, Stuff.Pale, { rough: .08 })
    .rod([[0, 1.789, -.095], [0, 1.789, 0], [0, 1.789, .095]], t => .0105 + .002 * Math.abs(2 * t - 1), 9, Stuff.Pale, { rough: .08, seed: 4 }).upload(),
  /** Vine wound about a post that stands along y. */
  lash: (turns: number, wide: number) => new CraftShape().rod(Array.from({ length: Math.max(3, Math.ceil(turns * 16)) + 1 }, (_, n, ): Vec => {
    const t = n / Math.max(3, Math.ceil(turns * 16)) * turns, a = t * TAU, r = wide + .0016 * Math.sin(t * 5); return [Math.sin(a) * r, .0065 * t + .0015 * Math.sin(a), Math.cos(a) * r];
  }), () => .0032, 6, Stuff.Green, { cap: Stuff.Green }).upload(),
  /** A rolled-up vine with a few leaves left on it. */
  coilOfVine(seed: number) {
    const s = new CraftShape(), r = craftRandom(seed), lot = Array.from({ length: 9 }, () => [r(), r(), r()]);
    s.rod(Array.from({ length: 121 }, (_, n): Vec => {
      const t = n / 120 * 6, a = t * TAU, q = lot[Math.floor(t) % 9], w = .046 + .010 * (q[0] - .5) + .004 * Math.sin(a * 3 + t);
      return [Math.cos(a) * w * 1.1, .002 + .0030 * t + .005 * Math.sin(a + 5 * q[1]), Math.sin(a) * w];
    }), () => .0034, 6, Stuff.Green, { cap: Stuff.Green });
    return s.upload();
  },
  maul: () => new CraftShape().stone([0, .024, 0], [.055, .030, .040], 91).upload(),
  tray: () => new CraftShape().leaf([.020, .002, .030], .9, .11, .030, .25, .35, Stuff.Dead).upload(),
  /** The dark dust in the notch; its middle glows first. */
  dust(glow: number) {
    const s = new CraftShape(), r = craftRandom(9);
    for (let n = 0; n < 90; n++) { const a = TAU * r(), d = Math.sqrt(r()), h = r() * (1 - d); s.stone([Math.cos(a) * d * .0085, h * .0075, Math.sin(a) * d * .0085], [.0013, .0011, .0013], n, Stuff.Soot, Math.max(.30, glow * (1.05 - .6 * d)), .3); }
    return s.upload();
  },
  knife() {
    const s = new CraftShape(); // along +x, the edge down; the tip at the origin
    const rows = 12, first = 0, back = .0022;
    for (let k = 0; k <= rows; k++) {
      const t = k / rows, x = -.105 * t, high = .021 * Math.sin(Math.min(1, t * 2.6 + .05) * Math.PI / 2);
      for (const [y, z, nz] of [[0, 0, 1], [high, back, 1], [high, -back, -1], [0, 0, -1]]) s.point([x, y, z], unit([0, -.1, nz]), Stuff.Steel, y > 0 ? .9 : .05, x);
    }
    for (let k = 0; k < rows; k++) for (const q of [0, 1, 2]) { const a = first + k * 4 + q; s.i.push(a, a + 4, a + 5, a, a + 5, a + 1); }
    s.rod([[-.102, .012, 0], [-.120, .0115, 0], [-.150, .012, 0], [-.185, .010, 0], [-.212, .008, 0]], t => .0105 + .0035 * Math.sin(t * Math.PI), 12, Stuff.Pole, { flat: 1.25, cap: Stuff.Pole });
    return s.upload();
  },
  chip(seed: number) {
    const r = craftRandom(seed), bend = 30 + 40 * r();
    return new CraftShape().rod(Array.from({ length: 8 }, (_, k): Vec => [.016 * k / 7 * .8, .003 * Math.sin(k / 7 * bend / 15), .004 * Math.cos(k / 7 * 5)]), t => .0022 * (1 - .5 * t), 4, Stuff.Pale, { flat: .25 }).upload();
  },
  /** A sheet of bark that the tools lie on. */
  sheet() {
    const s = new CraftShape(), n = 24, m = 8;
    const at = (a: number, b: number): Vec => [(a - .5) * .86 * (1 + .03 * Math.sin(b * 9)), .004 + .010 * (2 * b - 1) ** 4 + .003 * Math.sin(a * 17) * b, (b - .5) * .19 * (1 + .09 * Math.sin(a * 11) + .05 * Math.sin(a * 29))];
    for (let j = 0; j <= m; j++) for (let k = 0; k <= n; k++) s.point(at(k / n, j / m), unit([0, 1, -.25 * (2 * j / m - 1) ** 3]), Stuff.Bark, j / m, k / n * .9);
    for (let j = 0; j < m; j++) for (let k = 0; k < n; k++) { const a = j * (n + 1) + k, b = a + n + 1; s.i.push(a, b, b + 1, a, b + 1, a + 1); }
    return s.upload();
  },
  /** A split slab of stone, lying, its middle at the origin. */
  slab(seed: number) {
    const s = new CraftShape(), r = craftRandom(seed), n = 30, lot = Array.from({ length: n }, () => r());
    const edge = (k: number): [number, number] => { const a = TAU * k / n, c = Math.cos(a), q = Math.sin(a), w = .955 + .045 * lot[k % n]; return [Math.sign(c) * Math.abs(c) ** .42 * .160 * w, Math.sign(q) * Math.abs(q) ** .42 * .090 * w]; };
    const rings: [number, number][] = [[.955, -.016], [1, -.010], [.985, -.001], [1, .007], [.965, .0145]];
    const ring = (w: number, y: number, k: number): Vec => { const [x, z] = edge(k); return [x * w, y + .0016 * (lot[(k * 7 + 3) % n] - .5), z * w]; };
    for (let m = 0; m < rings.length - 1; m++) for (let k = 0; k < n; k++) {
      const q = [ring(...rings[m], k), ring(...rings[m], k + 1), ring(...rings[m + 1], k + 1), ring(...rings[m + 1], k)], f = unit(cross(sub(q[3], q[0]), sub(q[1], q[0]))), o = dot(f, [q[0][0], 0, q[0][2]]) < 0 ? times(f, -1) : f;
      const a = q.map(p => s.point(p, o, Stuff.Stone, .5, 0));
      s.i.push(a[0], a[1], a[2], a[0], a[2], a[3]);
    }
    for (const up of [1, -1]) {
      const [w, y] = rings[up > 0 ? rings.length - 1 : 0], grid = 5, first = s.v.length / 8;
      for (let j = 0; j <= grid; j++) for (let k = 0; k < n; k++) { const t = j / grid, p = ring(w * (1 - t * .999), y, k); p[1] += up * .0022 * t * spot(p[0] * 26 + seed, p[2] * 26, up); s.point(p, unit([.10 * (spot(p[0] * 30, p[2] * 30, 2) - .5), up, .10 * (spot(p[0] * 30, p[2] * 30, 7) - .5)]), Stuff.Stone, .5, 0); }
      for (let j = 0; j < grid; j++) for (let k = 0; k < n; k++) { const a = first + j * n + k, b = first + j * n + (k + 1) % n; s.i.push(a, b, b + n, a, b + n, a + n); }
    }
    return s.upload();
  },
  /** A stout stick with a flat-cut end, standing on it. */
  spade() {
    const s = new CraftShape();
    s.rod([[0, 0, 0], [0, .05, 0], [0, .10, 0], [0, .125, 0]], t => .0135 + .006 * Math.sin(t * 3), 10, Stuff.Pale, { flat: .30, rough: .10 });
    return s.rod(Array.from({ length: 12 }, (_, k): Vec => [.005 * Math.sin(k * .8), .115 + .50 * k / 11, .004 * Math.sin(k * .6 + 1)]), t => .0150 * (1.05 - .15 * t), 11, Stuff.Pole, { rough: .14, seed: 6 }).upload();
  },
  /** Broad green leaves, laid one on the other. */
  bigLeaves() {
    const s = new CraftShape(), r = craftRandom(31);
    for (let n = 0; n < 5; n++) s.leaf([.02 * (r() - .5), .006 + .007 * n, .03 * (r() - .5)], .30 * (r() - .5) + .15 * n, .25, .070, .5, .4 + .3 * r(), Stuff.Leaf);
    return s.upload();
  },
  /** The earth that came out of the pit. */
  heap(much: number) {
    const s = new CraftShape(), n = 26, wide = .105 * Math.cbrt(much), high = .050 * Math.cbrt(much);
    const y = (x: number, z: number) => { const d = Math.hypot(x, z * 1.12) / wide * (1 + .24 * (spot(x * 40, z * 40, 2) - .5)); return high * Math.max(0, 1 - d * d) ** .9 + (d < 1.05 ? .007 * (spot(x * 110, z * 110, 4) - .5) : 0) - .003; };
    for (let j = 0; j <= n; j++) for (let k = 0; k <= n; k++) { const x = (k / n - .5) * 2.3 * wide, z = (j / n - .5) * 2.2 * wide, e = .004; s.point([x, y(x, z), z], unit([y(x - e, z) - y(x + e, z), 2 * e, y(x, z - e) - y(x, z + e)]), Stuff.Soil, .45, 0); }
    for (let j = 0; j < n; j++) for (let k = 0; k < n; k++) { const a = j * (n + 1) + k, b = a + n + 1; s.i.push(a, b, b + 1, a, b + 1, a + 1); }
    for (let k = 0; k < 16; k++) { const a = TAU * r16(k), d = wide * (.75 + .6 * r16(k + 40)), q = .003 + .005 * r16(k + 80); s.stone([Math.cos(a) * d, q * .5, Math.sin(a) * d], [q, q * .8, q], k, Stuff.Soil, 0, .35); }
    return s.upload();
  },
  clod: () => new CraftShape().stone([0, .004, 0], [.0065, .005, .006], 3, Stuff.Soil, 0, .4).upload(),
  spark: () => new CraftShape().stone([0, .005, 0], [.0045, .0035, .004], 3, Stuff.Soot, .60, .4).upload(),
  /** Glowing lumps of burnt wood on the floor of the pit. */
  embers(much: number) {
    const s = new CraftShape(), r = craftRandom(12);
    for (let n = 0; n < 54 * much; n++) { const a = TAU * r(), d = .090 * Math.sqrt(r()), q = .010 + .011 * r(); s.stone([Math.cos(a) * d, .007 + .020 * r() * (1 - (d / .1) ** 2), Math.sin(a) * d], [q * (1 + .8 * r()), q * .7, q], n + 2, Stuff.Soot, .26 + .36 * r() * r(), .45); }
    return s.upload();
  },
  /** The bare earth of the clearing, seamless with the forest floor about it. Under the pit it gives way. */
  earth(pit = false) {
    const s = new CraftShape(), n = pit ? 60 : 12, skip = (x: number, z: number) => pit && Math.hypot(x / 1.03 + .245 / 1.03, z / 1.03) < .118 ? -.10 : 0;
    for (let j = 0; j <= n; j++) for (let k = 0; k <= n; k++) { const x = (k / n - .5) * .768, z = (j / n - .5) * .64; s.v.push(x, skip(x, z), z, 0, 1, 0, 3, 0); s.c.push(0, 0, 0, 1); }
    for (let j = 0; j < n; j++) for (let k = 0; k < n; k++) { const a = j * (n + 1) + k, b = a + n + 1; s.i.push(a, b, b + 1, a, b + 1, a + 1); }
    return s.upload();
  },
  ring: (r: number) => { const s = new CraftShape(); for (let k = 0; k <= 32; k++) for (const w of [r, r - .006]) s.point([Math.cos(TAU * k / 32) * w, 0, Math.sin(TAU * k / 32) * w], [0, 1, 0], Stuff.Mark, .5, 0); for (let k = 0; k < 32; k++) s.i.push(2 * k, 2 * k + 2, 2 * k + 3, 2 * k, 2 * k + 3, 2 * k + 1); return s.upload(); },

  nest() {
    const r = craftRandom(4), lots = Array.from({ length: 420 }, () => ({ ring: r() ** .7, a: TAU * r(), turn: (.5 + r()) * (r() < .5 ? -1 : 1), rise: .018 * (r() - .5), tilt: .020 * (r() - .5), stray: r() < .2 ? .006 + .016 * r() : 0, wide: .0003 + .0005 * r(), x: .05 * (r() - .5), y: r(), z: r() - .5 }));
    return new CraftThreads(lots.length, 6, (n, work) => lots[n].wide * (1 + 2.6 * (1 - clamp01(work * 1.7 - .7 * lots[n].y))), (n, t, work) => {
      const q = lots[n], g = q.a + q.turn * (t - .5), d = .010 + .036 * q.ring + q.stray * t * t;
      const wound: Vec = [Math.cos(g) * d, .012 + .030 * q.ring * q.ring + q.rise + q.tilt * (t - .5) * 2 + q.stray * .3 * t, Math.sin(g) * d];
      // Strips of inner bark lie side by side before they are rubbed apart.
      const strip = Math.floor((q.z + .5) * 5), flat: Vec = [(t - .5) * .22 + q.x, .003 + .004 * q.y + .003 * Math.sin(t * 5 + strip), (strip - 2) * .013 + (q.z * 5 + 2.5 - strip - .5) * .010 + .004 * Math.sin(t * 4 + strip * 2)];
      const own = clamp01(work * 1.7 - .7 * q.y);
      return blend(flat, wound, own * own * (3 - 2 * own));
    });
  },

  twine() { // two strands laid round each other up to where the hands are
    const r = craftRandom(8), lots = Array.from({ length: 22 }, () => ({ a: TAU * r(), d: Math.sqrt(r()), off: r() }));
    return new CraftThreads(lots.length, 70, () => .00055, (n, t, work) => {
      const q = lots[n], x = (t - .5) * .42, done = work * 1.02, open = Math.max(0, t - done), loose = 1 - Math.exp(-open * 16);
      const lay = Math.min(t, done) * 92, half = n % 2 * Math.PI, twist = q.a + Math.min(t, done) * 60;
      const tight: Vec = [x, .004 + .0011 * Math.cos(lay + half) + .0007 * q.d * Math.cos(twist), .0011 * Math.sin(lay + half) + .0007 * q.d * Math.sin(twist)];
      const wide: Vec = [x, .004 + .005 * q.off, q.d * Math.cos(q.a) * .016 + .004 * Math.sin(t * 9 + q.a)];
      return blend(tight, wide, loose);
    });
  },
};
