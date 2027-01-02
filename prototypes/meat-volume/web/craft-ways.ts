// The other ways to an ember: a stalk rolled between the hands, flint on pyrite, and a lens in the evening sun.
// The last two light a pad of dry fungus, which then goes into the nest. Numbers are chosen for play, not measured.
type FireWay = 'bow' | 'hand' | 'stone' | 'lens';

/** Sparks that fall on the pad. Only those that land there count. */
class SparkBed {
  static readonly wide = .030;
  static readonly strikeAt: Vec = [-.018, .083, -.034]; // of the pyrite, from the pad
  caught = 0;
  flash = 0;
  missed = 0; // blows in a row that lit nothing
  spots: [number, number][] = [];
  sparks: { at: Vec; way: Vec; age: number }[] = [];

  /** One glancing blow. `fast` in screen heights a second, `aside` how far it slants. */
  strike(fast: number, aside: number) {
    const r = Math.random, many = Math.max(0, Math.min(10, Math.round(7 * (fast - .35))));
    this.flash = many / 10;
    this.missed++;
    for (let n = 0; n < many; n++)
      this.sparks.push({ at: add(SparkBed.strikeAt, [.024, -.010, .010 + .008 * (r() - .5)]), way: [aside * .9 - .06 + .42 * (r() - .5), -.30 - .25 * r(), .22 + .36 * (r() - .5)], age: 0 });
    return many;
  }

  advance(dt: number) {
    this.flash *= Math.exp(-dt / .05);
    for (const s of this.sparks) {
      s.age += dt; s.way[1] -= 3 * dt; s.at = add(s.at, times(s.way, dt));
      if (s.at[1] > .012 || s.way[1] > 0) continue;
      if (Math.hypot(s.at[0], s.at[2]) < SparkBed.wide) {
        this.caught = Math.min(1, this.caught + .024);
        this.missed = 0;
        this.spots.push([s.at[0], s.at[2]]);
        if (this.spots.length > 9) this.spots.shift();
        s.age = 9;
      } else if (s.at[1] <= .004) { if (s.age < .5) s.age = .5; s.way = [s.way[0] * .5, .25, s.way[2] * .5]; } // it bounces off the earth and goes out
    }
    this.sparks = this.sparks.filter(s => s.age < .68);
  }
}

/** A hand lens. The spot is smallest where the lens stands at its focal length from the pad. */
class SunLens {
  static readonly focus = .12;
  static readonly wide = .032;
  high = .055; x = .014; heat = 14; burnt: Vec = [0, 0, 0]; held = false;
  get spot() { return .0022 + SunLens.wide * Math.abs(1 - this.high / SunLens.focus); }
  get strong() { return Math.min(1, (.0058 / this.spot) ** 2); }

  advance(dt: number, ember: number) {
    const on = this.held && Math.abs(this.x) < SparkBed.wide, far = Math.abs(this.x - this.burnt[0]);
    if (on && far > .004) { this.burnt = [this.x, 0, 0]; this.heat = 14 + (this.heat - 14) * .5; }
    this.heat += ((on ? 14 + 620 * this.strong : 14) - this.heat) * (1 - Math.exp(-dt / 1.5));
    return Math.max(0, Math.min(1, ember + (this.heat > 380 ? .42 : -.25) * dt));
  }
}

const wayParts = {
  /** A straight dry stalk with its joints, standing. */
  stalk() {
    const s = new CraftShape(), high = .40;
    s.rod(Array.from({ length: 22 }, (_, k): Vec => [.0022 * Math.sin(k * .5), high * k / 21, .0018 * Math.sin(k * .37 + 1)]), t => .0062 * (1.05 - .25 * t) * (1 + .16 * Math.exp(-((((t * 5) % 1 - .5) / .06) ** 2))), 10, Stuff.Green, { rough: .08 });
    for (const [y, a] of [[.20, .4], [.28, 2.6]]) s.rod([[0, y, 0], [.012 * Math.cos(a), y + .008, .012 * Math.sin(a)]], () => .0026, 6, Stuff.Green);
    return s.rod([[0, -.001, 0], [0, .010, 0]], () => .0064, 10, Stuff.Pale, { heat: .30 }).upload();
  },
  flint: () => new CraftShape().stone([0, 0, 0], [.021, .036, .014], 41, Stuff.Flint).upload(),
  /** A lump grown together from cubes. */
  pyrite() {
    const s = new CraftShape().stone([0, -.004, 0], [.024, .017, .021], 58, Stuff.Brass), r = craftRandom(19);
    for (let n = 0; n < 13; n++) {
      const a = TAU * n * .382, up = .95 - 1.3 * n / 13, out = Math.sqrt(Math.max(.1, 1 - up * up)), h = .0055 + .0055 * r(), first = s.v.length / 8;
      const p: Vec = [Math.cos(a) * out * .018, up * .014, Math.sin(a) * out * .016], x = unit([r() - .5, r() - .5, r() - .5]), y = unit(cross(x, [r() - .5, r(), r() - .5])), z = cross(x, y);
      s.box([-h, -h, -h], [h, h, h], Stuff.Brass);
      for (let i = first; i < s.v.length / 8; i++) { // each cube stands its own way
        const on = (k: number): Vec => add(add(times(x, s.v[k]), times(y, s.v[k + 1])), times(z, s.v[k + 2])), q = add(on(i * 8), p), m = on(i * 8 + 3);
        for (let k = 0; k < 3; k++) { s.v[i * 8 + k] = q[k]; s.v[i * 8 + 3 + k] = m[k]; s.c[i * 4 + k] = q[k] + .5; }
      }
    }
    return s.upload();
  },
  /** The stone that the pyrite rests on. */
  rest: () => new CraftShape().stone([0, .030, 0], [.040, .038, .032], 23).upload(),
  rim() {
    const s = new CraftShape(), w = SunLens.wide;
    s.rod(Array.from({ length: 41 }, (_, k): Vec => [w * Math.cos(TAU * k / 40), 0, w * Math.sin(TAU * k / 40)]), () => .0026, 8, Stuff.Brass, { cap: -1 as Stuff });
    return s.rod([[w, 0, 0], [w + .012, 0, 0], [w + .020, 0, 0], [w + .075, 0, 0], [w + .080, 0, 0]], t => t < .3 ? .0030 : t > .95 ? .0045 : .0062, 9, Stuff.Pale).upload();
  },
  /** A flat pad of soft fungus; `heat` tells how hot it is at a place. */
  pad(heat: (x: number, z: number) => number) {
    const s = new CraftShape(), rows = 18, around = 48, w = SparkBed.wide * 1.12;
    const on = (j: number, k: number): Vec => {
      const t = Math.min(1, j / 15), a = TAU * k / around, out = w * t * (1 + .09 * Math.sin(a * 3 + 1) + .05 * Math.sin(a * 7)), x = Math.cos(a) * out, z = Math.sin(a) * out;
      return [x, j > 15 ? .0085 * (1 - (j - 15) / 3) : .0115 - .003 * t ** 6 + .0016 * (spot(x * 90, z * 90, 4) - .5), z];
    };
    for (let j = 0; j <= rows; j++) for (let k = 0; k <= around; k++) {
      const p = on(j, k), a = TAU * k / around, n: Vec = j > 14 ? unit([Math.cos(a), j > 15 ? .1 : .8, Math.sin(a)]) : [0, 1, 0];
      s.point(p, n, Stuff.Felt, .5, 0, j > 15 ? 0 : heat(p[0], p[2]));
    }
    for (let j = 0; j < rows; j++) for (let k = 0; k < around; k++) { const a = j * (around + 1) + k, b = a + around + 1; s.i.push(a, a + 1, b + 1, a, b + 1, b); }
    return s.upload();
  },
};
